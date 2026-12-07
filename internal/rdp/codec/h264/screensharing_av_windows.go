package h264

import (
	"bytes"
	"encoding/binary"
	"slices"
	"sync"
	"syscall"
	"unsafe"

	"github.com/sagernet/sing/common"
	E "github.com/sagernet/sing/common/exceptions"
	"golang.org/x/sys/windows"
)

const (
	ssavOK           = 0
	ssavNeedMoreData = 1
	ssavCodecH264    = 2
)

type ssavPicture struct {
	luma         *byte
	chroma       *byte
	lumaStride   int32
	chromaStride int32
	width        int32
	height       int32
}

type ssavLibrary struct {
	create  uintptr
	decode  uintptr
	destroy uintptr
}

var loadLibrary = sync.OnceValues(func() (ssavLibrary, error) {
	handle, err := windows.LoadLibraryEx("screensharing_av.dll", 0, windows.LOAD_LIBRARY_SEARCH_DEFAULT_DIRS)
	if err != nil {
		return ssavLibrary{}, E.Cause(err, "h264: load screensharing_av.dll")
	}
	var library ssavLibrary
	for _, symbol := range []struct {
		name    string
		address *uintptr
	}{
		{"ssav_video_decoder_create", &library.create},
		{"ssav_video_decoder_decode_nv12", &library.decode},
		{"ssav_video_decoder_destroy", &library.destroy},
	} {
		*symbol.address, err = windows.GetProcAddress(handle, symbol.name)
		if err != nil {
			return ssavLibrary{}, E.Cause(err, "h264: resolve ", symbol.name)
		}
	}
	return library, nil
})

type videoSession struct {
	decoder      uintptr
	sequenceSets [][]byte
	sample       []byte
}

func Available() bool {
	_, err := loadLibrary()
	return err == nil
}

func (s *videoSession) decode(units [][]byte, width, height int) (picture, bool, error) {
	library, err := loadLibrary()
	if err != nil {
		return picture{}, false, err
	}
	var sequenceSets [][]byte
	s.sample = s.sample[:0]
	for _, unit := range units {
		switch unit[0] & 0x1F {
		case nalAUD, nalFiller:
			continue
		case nalSPS:
			sequenceSets = append(sequenceSets, unit)
		}
		s.sample = binary.BigEndian.AppendUint32(s.sample, uint32(len(unit)))
		s.sample = append(s.sample, unit...)
	}
	if len(sequenceSets) > 0 && !slices.EqualFunc(sequenceSets, s.sequenceSets, bytes.Equal) {
		s.sequenceSets = common.Map(sequenceSets, bytes.Clone)
	}
	err = validateSequenceSets(s.sequenceSets, width, height)
	if err != nil {
		return picture{}, false, err
	}
	if len(s.sample) == 0 {
		return picture{}, false, nil
	}
	if s.decoder == 0 {
		var decoder uintptr
		status, _, _ := syscall.SyscallN(library.create, ssavCodecH264, 0, 0, 0, 0, uintptr(unsafe.Pointer(&decoder)))
		if int32(status) != ssavOK {
			return picture{}, false, E.New("h264: create screensharing_av decoder: status ", int32(status))
		}
		s.decoder = decoder
	}
	var decoded ssavPicture
	status, _, _ := syscall.SyscallN(library.decode, s.decoder, uintptr(unsafe.Pointer(&s.sample[0])), uintptr(len(s.sample)), uintptr(unsafe.Pointer(&decoded)))
	switch int32(status) {
	case ssavOK:
	case ssavNeedMoreData:
		return picture{}, false, nil
	default:
		return picture{}, false, E.New("h264: screensharing_av decode: status ", int32(status))
	}
	pictureWidth, pictureHeight := int(decoded.width), int(decoded.height)
	chromaHeight := (pictureHeight + 1) / 2
	return picture{
		luma:         unsafe.Slice(decoded.luma, int(decoded.lumaStride)*pictureHeight),
		chroma:       unsafe.Slice(decoded.chroma, int(decoded.chromaStride)*chromaHeight),
		lumaStride:   int(decoded.lumaStride),
		chromaStride: int(decoded.chromaStride),
		width:        pictureWidth,
		height:       pictureHeight,
	}, true, nil
}

func (s *videoSession) release() {}

func (s *videoSession) close() {
	if s.decoder == 0 {
		return
	}
	library, _ := loadLibrary()
	syscall.SyscallN(library.destroy, s.decoder)
	s.decoder = 0
}

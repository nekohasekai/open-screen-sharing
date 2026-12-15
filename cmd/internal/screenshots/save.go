package screenshots

import (
	"bytes"
	"encoding/binary"
	"image/png"
	"log"
	"os"
	"path/filepath"
	"runtime"
	"slices"
	"strconv"
	"sync"
	"time"

	E "github.com/sagernet/sing/common/exceptions"
)

type Size struct {
	Width  int
	Height int
}

type Target struct {
	Directory string
	Device    string
	Sizes     func(page Page) []Size
}

func (t Target) path(page Page, locale string) string {
	return filepath.Join(t.Directory, locale, t.Device, page.Name+".png")
}

func (t Target) Remaining(shots []Shot) ([]Shot, error) {
	var remaining []Shot
	for _, planned := range shots {
		var reusable []byte
		var missing []string
		for _, locale := range planned.Locales {
			data, err := os.ReadFile(t.path(planned.Page, locale))
			if err == nil {
				_, err = png.Decode(bytes.NewReader(data))
			}
			if err == nil {
				err = check(data, t.Sizes(planned.Page))
			}
			if err != nil {
				missing = append(missing, locale)
			} else if reusable == nil {
				reusable = data
			}
		}
		if len(missing) == 0 {
			continue
		}
		planned.Locales = missing
		if reusable == nil {
			remaining = append(remaining, planned)
			continue
		}
		err := t.Save(reusable, planned, time.Now())
		if err != nil {
			return nil, err
		}
	}
	return remaining, nil
}

func (t Target) Save(data []byte, shot Shot, start time.Time) error {
	err := check(data, t.Sizes(shot.Page))
	if err != nil {
		return E.Cause(err, "check ", t.Device, " ", shot.Page.Name)
	}
	for _, locale := range shot.Locales {
		path := t.path(shot.Page, locale)
		err = os.MkdirAll(filepath.Dir(path), 0o755)
		if err != nil {
			return err
		}
		err = os.WriteFile(path, data, 0o644)
		if err != nil {
			return err
		}
		log.Printf("%5.1fs %s", time.Since(start).Seconds(), path)
	}
	return nil
}

type Saver struct {
	queue  chan func() error
	group  sync.WaitGroup
	access sync.Mutex
	errors []error
}

func NewSaver() *Saver {
	s := &Saver{queue: make(chan func() error, 64)}
	for range max(2, runtime.NumCPU()) {
		s.group.Go(func() {
			for save := range s.queue {
				err := save()
				if err != nil {
					s.access.Lock()
					s.errors = append(s.errors, err)
					s.access.Unlock()
				}
			}
		})
	}
	return s
}

func (s *Saver) Submit(target Target, shot Shot, data []byte, start time.Time) {
	s.queue <- func() error {
		_, _, alpha, err := pngHeader(data)
		if err != nil || alpha {
			screenshot, err := png.Decode(bytes.NewReader(data))
			if err != nil {
				return E.Cause(err, "decode ", target.Device, " ", shot.Page.Name)
			}
			var opaque bytes.Buffer
			err = (&png.Encoder{CompressionLevel: png.BestSpeed}).Encode(&opaque, screenshot)
			if err != nil {
				return err
			}
			data = opaque.Bytes()
		}
		return target.Save(data, shot, start)
	}
}

func (s *Saver) Wait() []error {
	close(s.queue)
	s.group.Wait()
	return s.errors
}

func check(data []byte, sizes []Size) error {
	width, height, alpha, err := pngHeader(data)
	if err != nil {
		return err
	}
	if alpha {
		return E.New("has an alpha channel")
	}
	if !slices.Contains(sizes, Size{width, height}) {
		return E.New(width, "×", height, " isn't an accepted size")
	}
	return nil
}

func pngHeader(data []byte) (width int, height int, alpha bool, err error) {
	signature := []byte("\x89PNG\r\n\x1a\n")
	if !bytes.HasPrefix(data, signature) {
		return 0, 0, false, E.New("not a PNG")
	}
	for rest := data[len(signature):]; len(rest) >= 12; {
		length := int(binary.BigEndian.Uint32(rest))
		if len(rest) < 12+length {
			return 0, 0, false, E.New("truncated PNG chunk ", strconv.Quote(string(rest[4:8])), ": ", length, " bytes declared, ", len(rest)-12, " present")
		}
		chunk, content := string(rest[4:8]), rest[8:8+length]
		switch chunk {
		case "IHDR":
			if len(content) != 13 {
				return 0, 0, false, E.New("invalid PNG header")
			}
			width = int(binary.BigEndian.Uint32(content))
			height = int(binary.BigEndian.Uint32(content[4:]))
			colorType := content[9]
			alpha = alpha || colorType == 4 || colorType == 6
		case "tRNS":
			alpha = true
		}
		rest = rest[12+length:]
	}
	return width, height, alpha, nil
}

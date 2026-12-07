package rfb

import (
	"net"
	"time"
	"unsafe"

	"golang.org/x/sys/windows"
)

const sioTCPInfo = windows.IOC_INOUT | windows.IOC_VENDOR | 39

type tcpInfoV0 struct {
	State             uint32
	Mss               uint32
	ConnectionTimeMs  uint64
	TimestampsEnabled uint8
	RttUs             uint32
	MinRttUs          uint32
	BytesInFlight     uint32
	Cwnd              uint32
	SndWnd            uint32
	RcvWnd            uint32
	RcvBuf            uint32
	BytesOut          uint64
	BytesIn           uint64
	BytesReordered    uint32
	BytesRetrans      uint32
	FastRetrans       uint32
	DupAcksIn         uint32
	TimeoutEpisodes   uint32
	SynRetrans        uint8
}

func tcpConnectionInfo(conn *net.TCPConn) (ConnectionInfo, bool) {
	raw, err := conn.SyscallConn()
	if err != nil {
		return ConnectionInfo{}, false
	}
	var (
		version  uint32
		info     tcpInfoV0
		returned uint32
	)
	controlErr := raw.Control(func(fd uintptr) {
		err = windows.WSAIoctl(
			windows.Handle(fd),
			sioTCPInfo,
			(*byte)(unsafe.Pointer(&version)),
			uint32(unsafe.Sizeof(version)),
			(*byte)(unsafe.Pointer(&info)),
			uint32(unsafe.Sizeof(info)),
			&returned,
			nil,
			0,
		)
	})
	if controlErr != nil || err != nil {
		return ConnectionInfo{}, false
	}
	return ConnectionInfo{RoundTrip: time.Duration(info.RttUs) * time.Microsecond, ReceivedBytes: info.BytesIn}, true
}

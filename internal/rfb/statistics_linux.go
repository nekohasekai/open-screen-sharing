package rfb

import (
	"net"
	"time"

	"golang.org/x/sys/unix"
)

func tcpStatistics(conn *net.TCPConn) Statistics {
	raw, err := conn.SyscallConn()
	if err != nil {
		return Statistics{}
	}
	var info *unix.TCPInfo
	controlErr := raw.Control(func(fd uintptr) {
		info, err = unix.GetsockoptTCPInfo(int(fd), unix.IPPROTO_TCP, unix.TCP_INFO)
	})
	if controlErr != nil || err != nil {
		return Statistics{}
	}
	return Statistics{RoundTrip: time.Duration(info.Rtt) * time.Microsecond, RoundTripKnown: true, ReceivedBytes: info.Bytes_received}
}

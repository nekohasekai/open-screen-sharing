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
	var info *unix.TCPConnectionInfo
	controlErr := raw.Control(func(fd uintptr) {
		info, err = unix.GetsockoptTCPConnectionInfo(int(fd), unix.IPPROTO_TCP, unix.TCP_CONNECTION_INFO)
	})
	if controlErr != nil || err != nil {
		return Statistics{}
	}
	return Statistics{RoundTrip: time.Duration(info.Srtt) * time.Millisecond, RoundTripKnown: true, ReceivedBytes: info.Rxbytes}
}

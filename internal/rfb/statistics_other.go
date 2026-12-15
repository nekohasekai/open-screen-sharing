//go:build !darwin && !linux && !windows

package rfb

import "net"

func tcpStatistics(*net.TCPConn) Statistics {
	return Statistics{}
}

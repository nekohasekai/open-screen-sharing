//go:build !darwin && !linux && !windows

package rfb

import "net"

func tcpConnectionInfo(*net.TCPConn) (ConnectionInfo, bool) {
	return ConnectionInfo{}, false
}

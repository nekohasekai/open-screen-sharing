//go:build !windows

package media

import (
	"net"
	"syscall"
)

var errPortUnreachable = syscall.ECONNREFUSED

func reportPortUnreachable(*net.UDPConn) error {
	return nil
}

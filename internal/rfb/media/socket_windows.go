package media

import (
	"net"
	"syscall"
	"unsafe"

	"github.com/sagernet/sing/common/control"
)

var errPortUnreachable = syscall.WSAECONNRESET

// net.netFD.init disables SIO_UDP_CONNRESET on every UDP socket after the dialer's Control
// runs, so a connected leg never learns that the remote media port closed
// (https://go.dev/issue/5834).
func reportPortUnreachable(conn *net.UDPConn) error {
	rawConn, err := conn.SyscallConn()
	if err != nil {
		return err
	}
	return control.Raw(rawConn, func(fd uintptr) error {
		enabled := uint32(1)
		var returned uint32
		return syscall.WSAIoctl(syscall.Handle(fd), syscall.SIO_UDP_CONNRESET, (*byte)(unsafe.Pointer(&enabled)), uint32(unsafe.Sizeof(enabled)), nil, 0, &returned, nil, 0)
	})
}

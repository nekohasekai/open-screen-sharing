package libsharing

import (
	"context"
	"net"
	"net/netip"
	"slices"
)

type ownScreenError struct {
	address netip.Addr
}

func (e *ownScreenError) Error() string {
	return e.address.String() + " is an address of this device"
}

func checkOwnScreen(ctx context.Context, host string, port int32) error {
	ownPort := ownScreenPort()
	if ownPort == 0 || port != ownPort {
		return nil
	}
	targets, err := net.DefaultResolver.LookupNetIP(ctx, "ip", host)
	if err != nil {
		return err
	}
	locals, _ := net.InterfaceAddrs()
	for _, target := range targets {
		target = target.WithZone("").Unmap()
		if target.IsLoopback() || target.IsUnspecified() || slices.ContainsFunc(locals, func(local net.Addr) bool {
			prefix, isPrefix := local.(*net.IPNet)
			return isPrefix && prefix.IP.Equal(target.AsSlice())
		}) {
			return &ownScreenError{address: target}
		}
	}
	return nil
}

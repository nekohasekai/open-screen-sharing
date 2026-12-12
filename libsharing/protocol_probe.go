package libsharing

import (
	"context"
	"errors"
	"net"
	"strconv"

	"github.com/nekohasekai/open-screen-sharing/internal/rdp"
)

const (
	defaultRFBPort = 5900
	defaultRDPPort = 3389
)

//ffi:async
func ProbeProtocol(ctx context.Context, host string, port int32, checksOwnScreen bool) (ServerProbe, error) {
	if port != 0 {
		return probeRDP(ctx, host, port, checksOwnScreen, true), ctx.Err()
	}
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	rfbResults, rdpResults := make(chan ServerProbe, 1), make(chan ServerProbe, 1)
	go func() { rfbResults <- probeServer(ctx, host, defaultRFBPort, checksOwnScreen) }()
	go func() { rdpResults <- probeRDP(ctx, host, defaultRDPPort, checksOwnScreen, false) }()
	var rfbResult, rdpResult ServerProbe
	for range 2 {
		select {
		case rfbResult = <-rfbResults:
			if rfbResult.ErrorCode == ErrorNone {
				return rfbResult, ctx.Err()
			}
		case rdpResult = <-rdpResults:
			if rdpResult.ErrorCode == ErrorNone {
				return rdpResult, ctx.Err()
			}
		case <-ctx.Done():
			return ServerProbe{}, ctx.Err()
		}
	}
	for _, code := range []int32{ErrorOwnScreen, ErrorHostNotFound} {
		if rfbResult.ErrorCode == code {
			return rfbResult, ctx.Err()
		}
		if rdpResult.ErrorCode == code {
			return rdpResult, ctx.Err()
		}
	}
	if rfbResult.ErrorCode == ErrorNetwork && rdpResult.ErrorCode != ErrorNetwork {
		return rdpResult, ctx.Err()
	}
	return rfbResult, ctx.Err()
}

func probeRDP(ctx context.Context, host string, port int32, checksOwnScreen, rfbFallback bool) ServerProbe {
	if checksOwnScreen {
		err := checkOwnScreen(ctx, host, port)
		if err != nil {
			return failedProbe(port, err)
		}
	}
	dialHost := resolveDialHost(ctx, host)
	conn, err := new(net.Dialer).DialContext(ctx, "tcp", net.JoinHostPort(dialHost, strconv.Itoa(int(port))))
	if err != nil {
		return failedProbe(port, err)
	}
	defer conn.Close()
	fingerprint, err := rdp.Probe(ctx, conn)
	if rfbFallback && errors.Is(err, rdp.ErrRFBServer) {
		_ = conn.Close()
		return probeServer(ctx, host, port, checksOwnScreen)
	}
	if err != nil {
		return failedProbe(port, err)
	}
	return ServerProbe{Protocol: ProtocolRDP, Port: port, Fingerprint: fingerprint, SupportsAccount: true}
}

func failedProbe(port int32, err error) ServerProbe {
	code, message := classifyError(err)
	return ServerProbe{Protocol: -1, Port: port, ErrorCode: code, ErrorMessage: message}
}

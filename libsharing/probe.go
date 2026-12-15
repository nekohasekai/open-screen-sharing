package libsharing

import (
	"context"
	"errors"
	"net"
	"slices"
	"strconv"

	"github.com/nekohasekai/open-screen-sharing/internal/rdp"
	"github.com/nekohasekai/open-screen-sharing/internal/rfb"
)

const (
	defaultRFBPort = 5900
	defaultRDPPort = 3389
)

type ServerProbe struct {
	Protocol int32
	Port     int32

	Fingerprint string

	SupportsAccount bool

	SupportsRequestControl bool
	SupportsRequestObserve bool

	SupportsVNCPassword bool

	SupportsNoPassword bool

	ErrorCode    int32
	ErrorMessage string
}

//ffi:async
func ProbeServer(ctx context.Context, protocol int32, host string, port int32, checksOwnScreen bool) (ServerProbe, error) {
	return probe(ctx, protocol, host, port, checksOwnScreen), ctx.Err()
}

func probe(ctx context.Context, protocol int32, host string, port int32, checksOwnScreen bool) ServerProbe {
	switch protocol {
	case ProtocolRFB:
		return probeRFB(ctx, host, port, checksOwnScreen)
	case ProtocolRDP:
		return probeRDP(ctx, host, port, checksOwnScreen, false)
	}
	if port != 0 {
		return probeRDP(ctx, host, port, checksOwnScreen, true)
	}
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	rfbResults, rdpResults := make(chan ServerProbe, 1), make(chan ServerProbe, 1)
	go func() { rfbResults <- probeRFB(ctx, host, defaultRFBPort, checksOwnScreen) }()
	go func() { rdpResults <- probeRDP(ctx, host, defaultRDPPort, checksOwnScreen, false) }()
	var rfbResult, rdpResult ServerProbe
	for range 2 {
		select {
		case rfbResult = <-rfbResults:
			if rfbResult.ErrorCode == ErrorNone {
				return rfbResult
			}
		case rdpResult = <-rdpResults:
			if rdpResult.ErrorCode == ErrorNone {
				return rdpResult
			}
		case <-ctx.Done():
			return ServerProbe{}
		}
	}
	for _, code := range []int32{ErrorOwnScreen, ErrorHostNotFound} {
		if rfbResult.ErrorCode == code {
			return rfbResult
		}
		if rdpResult.ErrorCode == code {
			return rdpResult
		}
	}
	if rfbResult.ErrorCode == ErrorNetwork && rdpResult.ErrorCode != ErrorNetwork {
		return rdpResult
	}
	return rfbResult
}

func probeRFB(ctx context.Context, host string, port int32, checksOwnScreen bool) ServerProbe {
	if checksOwnScreen {
		err := checkOwnScreen(ctx, host, port)
		if err != nil {
			return failedProbe(err)
		}
	}
	methods, fingerprint, err := rfb.Probe(ctx, rfb.Options{
		Address: net.JoinHostPort(resolveDialHost(ctx, host), strconv.Itoa(int(port))),
		Logger:  newLogger(),
	})
	if err != nil {
		return failedProbe(err)
	}
	offers := func(preferred []rfb.Method) bool {
		return slices.ContainsFunc(preferred, func(method rfb.Method) bool {
			return slices.Contains(methods, method)
		})
	}
	return ServerProbe{
		Protocol:               ProtocolRFB,
		Port:                   port,
		Fingerprint:            fingerprint,
		SupportsAccount:        offers(rfb.AccountMethods(host)),
		SupportsRequestControl: slices.Contains(methods, rfb.Method{Type: rfb.SecurityAskControl}),
		SupportsRequestObserve: slices.Contains(methods, rfb.Method{Type: rfb.SecurityAskObserve}),
		SupportsVNCPassword:    offers(rfb.PasswordMethods),
		SupportsNoPassword:     offers(rfb.NoPasswordMethods),
	}
}

func probeRDP(ctx context.Context, host string, port int32, checksOwnScreen, rfbFallback bool) ServerProbe {
	if checksOwnScreen {
		err := checkOwnScreen(ctx, host, port)
		if err != nil {
			return failedProbe(err)
		}
	}
	fingerprint, err := rdp.Probe(ctx, net.JoinHostPort(resolveDialHost(ctx, host), strconv.Itoa(int(port))))
	if rfbFallback && errors.Is(err, rdp.ErrRFBServer) {
		return probeRFB(ctx, host, port, false)
	}
	if err != nil {
		return failedProbe(err)
	}
	return ServerProbe{Protocol: ProtocolRDP, Port: port, Fingerprint: fingerprint, SupportsAccount: true}
}

func failedProbe(err error) ServerProbe {
	code, message := classifyError(err)
	return ServerProbe{ErrorCode: code, ErrorMessage: message}
}

type LoginCheck struct {
	SupportsHighPerformance bool

	Fingerprint string

	ErrorCode    int32
	ErrorMessage string
}

//ffi:async
func CheckLogin(ctx context.Context, options *SessionOptions) (LoginCheck, error) {
	var fingerprint string
	seen := func(value string) { fingerprint = value }
	address := net.JoinHostPort(resolveDialHost(ctx, options.Host), strconv.Itoa(int(options.Port)))
	var check LoginCheck
	var err error
	if options.Protocol == ProtocolRDP {
		rdpOptions := rdpOptions(options, seen)
		rdpOptions.Address = address
		err = rdp.CheckLogin(ctx, rdpOptions)
	} else {
		rfbOptions := rfbOptions(options, seen)
		rfbOptions.Address = address
		var info rfb.ServerInfo
		info, err = rfb.CheckLogin(ctx, rfbOptions)
		if err == nil {
			check.SupportsHighPerformance = newServerInfo(info, options.Platform).SupportsHighPerformance
		}
	}
	check.Fingerprint = fingerprint
	check.ErrorCode, check.ErrorMessage = classifyError(err)
	return check, ctx.Err()
}

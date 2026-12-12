package libsharing

import (
	"context"
	"net"
	"slices"
	"strconv"

	"github.com/nekohasekai/open-screen-sharing/internal/rfb"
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
func ProbeServer(ctx context.Context, host string, port int32, checksOwnScreen bool) (ServerProbe, error) {
	return probeServer(ctx, host, port, checksOwnScreen), ctx.Err()
}

//ffi:async
func ProbeRDPServer(ctx context.Context, host string, port int32, checksOwnScreen bool) (ServerProbe, error) {
	return probeRDP(ctx, host, port, checksOwnScreen, false), ctx.Err()
}

func probeServer(ctx context.Context, host string, port int32, checksOwnScreen bool) ServerProbe {
	if checksOwnScreen {
		err := checkOwnScreen(ctx, host, port)
		if err != nil {
			code, message := classifyError(err)
			return ServerProbe{ErrorCode: code, ErrorMessage: message}
		}
	}
	dialHost := resolveDialHost(ctx, host)
	methods, fingerprint, err := rfb.Probe(ctx, rfb.Options{
		Address: net.JoinHostPort(dialHost, strconv.Itoa(int(port))),
		Logger:  newLogger(),
	})
	if err != nil {
		code, message := classifyError(err)
		return ServerProbe{ErrorCode: code, ErrorMessage: message}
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

type LoginCheck struct {
	SupportsHighPerformance bool

	Fingerprint string

	ErrorCode    int32
	ErrorMessage string
}

//ffi:async
func CheckLogin(ctx context.Context, options *SessionOptions) (LoginCheck, error) {
	if options.Protocol == ProtocolRDP {
		fingerprint, err := checkRDPLogin(ctx, options)
		code, message := classifyError(err)
		return LoginCheck{Fingerprint: fingerprint, ErrorCode: code, ErrorMessage: message}, ctx.Err()
	}
	var fingerprint string
	rfbOptions, err := rfbOptions(options, func(seen string) { fingerprint = seen })
	if err != nil {
		code, message := classifyError(err)
		return LoginCheck{ErrorCode: code, ErrorMessage: message}, ctx.Err()
	}
	rfbOptions.Address = net.JoinHostPort(resolveDialHost(ctx, options.Host), strconv.Itoa(int(options.Port)))
	info, err := rfb.CheckLogin(ctx, rfbOptions)
	if err != nil {
		code, message := classifyError(err)
		return LoginCheck{Fingerprint: fingerprint, ErrorCode: code, ErrorMessage: message}, ctx.Err()
	}
	return LoginCheck{SupportsHighPerformance: newServerInfo(info, options.Platform).SupportsHighPerformance, Fingerprint: fingerprint}, ctx.Err()
}

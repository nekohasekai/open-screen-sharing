package libsharing

import (
	"github.com/sagernet/sing/common"

	"github.com/nekohasekai/open-screen-sharing/internal/input"
	"github.com/nekohasekai/open-screen-sharing/internal/rfb"
	"github.com/nekohasekai/open-screen-sharing/internal/rfb/filecopy"
	"github.com/nekohasekai/open-screen-sharing/internal/rfb/media"
)

const (
	ProtocolAutomatic int32 = -1
	ProtocolRFB       int32 = 0
	ProtocolRDP       int32 = 1
)

const (
	PlatformUnknown int32 = 0
	PlatformMac     int32 = 1
	PlatformPC      int32 = 2
)

const (
	LoginAccount int32 = 0

	LoginRequestControl int32 = 1

	LoginRequestObserve int32 = 2

	LoginVNCPassword int32 = 3

	LoginNone int32 = 4
)

const (
	QualityAdaptive int32 = 0
	QualityFull     int32 = 1
	QualityHigh     int32 = 2
	QualityMedium   int32 = 3
	QualityLow      int32 = 4
)

const (
	ModeObserve          int32 = 0
	ModeControl          int32 = 1
	ModeExclusiveControl int32 = 2
)

const (
	DialectApple    int32 = 1
	DialectStandard int32 = 2
	DialectRDP      int32 = 3
)

const (
	KeyboardANSI = int32(rfb.KeyboardANSI)
	KeyboardISO  = int32(rfb.KeyboardISO)
	KeyboardJIS  = int32(rfb.KeyboardJIS)
)

const (
	StateConnecting         int32 = 1
	StateAuthenticating     int32 = 2
	StateWaitingForApproval int32 = 3
	StateChoosingSession    int32 = 4
	StateConnected          int32 = 5
	StateDisconnected       int32 = 6
	StateAwaitingDisplay    int32 = 7
)

const (
	ErrorNone              int32 = 0
	ErrorAuthentication    int32 = 1
	ErrorPermissionDenied  int32 = 2
	ErrorNetwork           int32 = 3
	ErrorProtocol          int32 = 4
	ErrorCancelled         int32 = 5
	ErrorUnsupportedServer int32 = 6

	ErrorUnverifiedServer int32 = 7

	ErrorSessionEnded int32 = 8

	ErrorHostNotFound int32 = 9

	ErrorOwnScreen int32 = 10

	ErrorCertificateChanged int32 = 11

	ErrorTakenOver int32 = 12

	ErrorSessionExpired int32 = 13
)

// After disconnecting all viewers, screensharingd rejects new connections for 480 ticks
// at 60 Hz (macOS 27.3 26C60, DisconnectViewerCallback and the server greeting check).
const SessionExpiredRetryDelaySeconds int32 = 9

const (
	ButtonLeft   = int32(input.ButtonLeft)
	ButtonMiddle = int32(input.ButtonMiddle)
	ButtonRight  = int32(input.ButtonRight)
)

const ClipboardProblemNotRestored = int32(rfb.ClipboardNotRestored)

const (
	SessionChoiceCancel       = int32(rfb.SessionCancel)
	SessionChoiceShareConsole = int32(rfb.SessionShareConsole)
	SessionChoiceOwnSession   = int32(rfb.SessionOwn)
)

const (
	StatusControlAllowed = int32(rfb.StatusControlAllowed)
	StatusObserveOnly    = int32(rfb.StatusObserveOnly)
	StatusPointerHidden  = int32(rfb.StatusPointerHidden)
	StatusPointerShown   = int32(rfb.StatusPointerShown)
)

const AllDisplays int64 = 0
const VirtualDisplayLargestSide = int32(rfb.VirtualDisplayLargestSide)

type SessionOptions struct {
	Protocol int32

	Host     string
	Port     int32
	Username string
	Password string

	TrustedFingerprint string

	AllowUnverifiedLogin bool

	KeyboardLayout int32

	Audio bool

	Microphone bool

	LoginType int32

	Quality int32

	Mode int32

	SharedClipboard bool

	ClientName string

	Platform int32

	DecoderMaxPixelRate int64

	UpdateRate int32

	AwaitVirtualDisplay bool

	KeepAlive bool

	DisableUDP bool

	CacheName string

	CacheDirectory string
}

func NewSessionOptions() *SessionOptions {
	return &SessionOptions{
		Port:            defaultRFBPort,
		LoginType:       LoginAccount,
		Quality:         QualityAdaptive,
		Mode:            ModeControl,
		SharedClipboard: true,
	}
}

type ServerInfo struct {
	Width  int32
	Height int32

	Dialect  int32
	Platform int32

	CursorPixelsPerPoint float64

	ObserveOnly bool

	SupportsDisplaySelection bool
	SupportsVirtualDisplay   bool
	SupportsHighPerformance  bool
	SupportsClipboard        bool
	SupportsClipboardRequest bool
	SupportsKeyboardSource   bool
	SupportsQuality          bool
	SupportsObserve          bool
	SupportsAudio            bool
	SupportsUnicodeText      bool

	SupportsKeyCodes bool

	SupportsFileTransfer bool

	SupportsDragToRemote   bool
	SupportsDragFromRemote bool

	SupportsGestures bool
	SupportsTouch    bool

	SupportsAssistCursor bool

	SupportsMissionControl bool
	SupportsAppWindows     bool
	SupportsShowDesktop    bool
	SupportsLaunchpad      bool
}

func newServerInfo(info rfb.ServerInfo, platform int32) ServerInfo {
	apple := info.Dialect == rfb.DialectApple
	dialect := DialectStandard
	if apple {
		dialect, platform = DialectApple, PlatformMac
	} else if platform == PlatformUnknown {
		platform = PlatformPC
	}
	observeOnly := info.Flags&rfb.ServerFlagObserveOnly != 0
	fileCopy := info.Accepts(filecopy.MessageType) && !observeOnly
	return ServerInfo{
		Width:                    int32(info.Width),
		Height:                   int32(info.Height),
		Dialect:                  dialect,
		Platform:                 platform,
		CursorPixelsPerPoint:     1,
		ObserveOnly:              observeOnly,
		SupportsDisplaySelection: info.Accepts(rfb.ClientMessageSetDisplay),
		SupportsVirtualDisplay:   info.Accepts(rfb.ClientMessageVirtualDisplay),
		SupportsHighPerformance:  info.Accepts(media.ClientMessageMediaStream) && info.Accepts(rfb.ClientMessageVirtualDisplay),
		SupportsClipboard:        !apple || info.Accepts(rfb.ClientMessageAutoPasteboard),
		SupportsClipboardRequest: apple,
		SupportsQuality:          true,
		SupportsObserve:          true,
		SupportsKeyboardSource:   info.Accepts(rfb.ClientMessageKeyboardSource),
		SupportsKeyCodes:         info.Accepts(rfb.ClientMessageEncryptedEvent),
		SupportsFileTransfer:     fileCopy,
		SupportsDragToRemote:     fileCopy && info.Accepts(rfb.ClientMessageDropEvent),
		SupportsDragFromRemote:   fileCopy && info.Accepts(rfb.ClientMessageDropEvent) && info.Accepts(rfb.ClientMessageGetDragInfo),
		SupportsGestures:         info.Accepts(rfb.ClientMessageGesture),
		SupportsAssistCursor:     info.Accepts(rfb.ClientMessageAssistCursor),
	}
}

type Display struct {
	DisplayID int64

	LogicalWidth  int32
	LogicalHeight int32

	IsMain    bool
	IsVirtual bool
}

type DisplayList struct {
	Current          int64
	FramebufferWidth int32
	DesktopWidth     int32

	Displays []Display
}

func newDisplayList(layout *rfb.DisplayLayout) DisplayList {
	list := DisplayList{
		Current:          int64(layout.Current),
		FramebufferWidth: int32(layout.FramebufferWidth),
		DesktopWidth:     int32(layout.DesktopWidth),
		Displays: common.Map(layout.Displays, func(display rfb.Display) Display {
			return Display{
				DisplayID:     int64(display.ID),
				LogicalWidth:  int32(display.Logical.Width),
				LogicalHeight: int32(display.Logical.Height),
				IsMain:        display.Flags&rfb.DisplayFlagMain != 0,
				IsVirtual:     display.Flags&rfb.DisplayFlagVirtual != 0,
			}
		}),
	}
	if layout.Current == rfb.AllDisplays {
		list.Current = AllDisplays
	}
	return list
}

type FramebufferUpdate struct {
	X               int32
	Y               int32
	Width           int32
	Height          int32
	HoldNanoseconds int64
}

type CursorImage struct {
	Width    int32
	Height   int32
	HotspotX int32
	HotspotY int32
	Pixels   []byte
	Invert   []byte
}

type Clipboard struct {
	Items []ClipboardItem
}

type ClipboardItem struct {
	Flavors []ClipboardFlavor
}

type ClipboardFlavor struct {
	Type    string
	Data    []byte
	Promise bool
}

func newClipboard(clipboard *rfb.Clipboard) Clipboard {
	return Clipboard{Items: common.Map(clipboard.Items, func(item rfb.ClipboardItem) ClipboardItem {
		return ClipboardItem{Flavors: common.Map(item.Flavors, func(flavor rfb.ClipboardFlavor) ClipboardFlavor {
			return ClipboardFlavor{Type: flavor.Type, Data: flavor.Data, Promise: flavor.Promise}
		})}
	})}
}

func (c Clipboard) toRFB() *rfb.Clipboard {
	return &rfb.Clipboard{Items: common.Map(c.Items, func(item ClipboardItem) rfb.ClipboardItem {
		return rfb.ClipboardItem{Flavors: common.Map(item.Flavors, func(flavor ClipboardFlavor) rfb.ClipboardFlavor {
			return rfb.ClipboardFlavor{Type: flavor.Type, Data: flavor.Data, Promise: flavor.Promise}
		})}
	})}
}

type Prompt struct {
	PromptID int64

	ConsoleUser        string
	AllowsShareConsole bool
	AllowsOwnSession   bool
}

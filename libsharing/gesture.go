package libsharing

import (
	"github.com/nekohasekai/open-screen-sharing/internal/rfb"
)

const (
	GesturePhaseBegan     = int32(rfb.PhaseBegan)
	GesturePhaseChanged   = int32(rfb.PhaseChanged)
	GesturePhaseEnded     = int32(rfb.PhaseEnded)
	GesturePhaseCancelled = int32(rfb.PhaseCancelled)
	GesturePhaseMayBegin  = int32(rfb.PhaseMayBegin)
)

const (
	SystemCommandMissionControl = int32(rfb.SystemCommandMissionControl)
	SystemCommandAppWindows     = int32(rfb.SystemCommandAppWindows)
	SystemCommandShowDesktop    = int32(rfb.SystemCommandShowDesktop)
	SystemCommandLaunchpad      = int32(rfb.SystemCommandLaunchpad)
)

func (s *Session) SendMagnify(x int32, y int32, magnification float64, phase int32) error {
	client, err := s.connected()
	if err != nil {
		return err
	}
	return client.SendMagnify(int(x), int(y), magnification, rfb.GesturePhase(phase))
}

func (s *Session) SendRotate(x int32, y int32, degrees float64, phase int32) error {
	client, err := s.connected()
	if err != nil {
		return err
	}
	return client.SendRotate(int(x), int(y), degrees, rfb.GesturePhase(phase))
}

func (s *Session) SendScrollPhase(x int32, y int32, deltaX float64, deltaY float64, phase int32) error {
	client, err := s.connected()
	if err != nil {
		return err
	}
	return client.SendScrollPhase(int(x), int(y), deltaX, deltaY, rfb.GesturePhase(phase))
}

func (s *Session) StartScrollMomentum(x int32, y int32, velocityX float64, velocityY float64) error {
	client, err := s.connected()
	if err != nil {
		return err
	}
	return client.StartScrollMomentum(int(x), int(y), velocityX, velocityY)
}

func (s *Session) StopScrollMomentum() {
	client, err := s.connected()
	if err == nil {
		client.StopScrollMomentum()
	}
}

func (s *Session) SendSystemCommand(command int32) error {
	client, err := s.connected()
	if err != nil {
		return err
	}
	return client.SendSystemCommand(rfb.SystemCommand(command))
}

func (s *Session) SetAssistCursor(x int32, y int32, pressed bool) error {
	client, err := s.connected()
	if err != nil {
		return err
	}
	return client.SetAssistCursor(int(x), int(y), rfb.AssistPointerHighlight, pressed)
}

func (s *Session) HideAssistCursor() error {
	client, err := s.connected()
	if err != nil {
		return err
	}
	return client.HideAssistCursor()
}

func (i *ServerInfo) setSystemCommands(commands []rfb.SystemCommand) {
	for _, command := range commands {
		switch command {
		case rfb.SystemCommandMissionControl:
			i.SupportsMissionControl = true
		case rfb.SystemCommandAppWindows:
			i.SupportsAppWindows = true
		case rfb.SystemCommandShowDesktop:
			i.SupportsShowDesktop = true
		case rfb.SystemCommandLaunchpad:
			i.SupportsLaunchpad = true
		}
	}
}

func (e *sessionEvents) SystemCommandsChanged([]rfb.SystemCommand) {
	connected, err := e.session.connectedRemote()
	if err != nil {
		return
	}
	e.session.reportServerInfo(connected)
}

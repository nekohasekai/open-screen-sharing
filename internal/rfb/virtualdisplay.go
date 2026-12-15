package rfb

import (
	"slices"

	E "github.com/sagernet/sing/common/exceptions"

	"github.com/nekohasekai/open-screen-sharing/internal/rfb/media"
)

type virtualDisplayRequest struct {
	width         int
	height        int
	density       float64
	maximumWidth  int
	maximumHeight int
}

// Without an explicit refresh-rate override, Apple's viewer asks
// GetHEVCDecoderMaxSupportedFrameRate and falls back to 60 Hz on failure
// (ScreenSharing 776.27, macOS 27.0.1 26A434, UUID EC0B2C20-F816-3FCE-822D-F9403C09EB50,
// -[SSSession stConfigureVirtualDisplaysWithDimensions:] 0x1cc0d9888..0x1cc0d997c).
func (c *Client) displayConfiguration(request virtualDisplayRequest, hdr bool) []byte {
	refreshRate := 60.0
	rate := c.options.DecoderMaxPixelRate
	pixelWidth := int(float64(request.width) * request.density)
	pixelHeight := int(float64(request.height) * request.density)
	if rate > 0 && !media.Supports60FPS(rate, pixelWidth, pixelHeight) {
		refreshRate = 30
	}
	return virtualDisplayMessage(request.width, request.height, request.density, request.maximumWidth, request.maximumHeight, refreshRate, hdr)
}

func (c *Client) SetVirtualDisplay(width, height int, density float64, maximumWidth, maximumHeight int) error {
	request := virtualDisplayRequest{width: width, height: height, density: density, maximumWidth: maximumWidth, maximumHeight: maximumHeight}
	c.access.Lock()
	defer c.access.Unlock()
	c.virtualDisplay = &request
	return c.reconfigureVirtualDisplayLocked()
}

func (c *Client) SetHDR(enabled bool) error {
	if !c.info.Accepts(ClientMessageVirtualDisplay) {
		return E.New("rfb: HDR needs a Mac that offers virtual displays")
	}
	c.access.Lock()
	defer c.access.Unlock()
	if c.hdr == enabled {
		return nil
	}
	c.hdr = enabled
	return c.reconfigureVirtualDisplayLocked()
}

func (c *Client) reconfigureVirtualDisplayLocked() error {
	if c.virtualDisplay == nil {
		return nil
	}
	return c.sendDisplayChangeLocked(c.displayConfiguration(*c.virtualDisplay, c.hdr), false)
}

type heldDisplayChange struct {
	selection bool
	message   []byte
}

// screensharingd announces the media ports once for each display configuration it handles,
// about 1.4 s after that configuration's reconfigure, so the announcement for one handled
// during an earlier restart can follow that restart's answer. The Agent then replaces a
// running sender on the viewer's offer, and avconferenced fails every send of the new one
// with EHOSTUNREACH until a display configuration releases it (ScreensharingAgent 766.12,
// macOS 27.2.1 26B131, UUID 4095B66E-DC85-344B-874D-12AB31FE99CE, log "stop video sending"
// in SetServerStreamConfiguration; AVConference 2260.15.1, macOS 27.2.1 26B131,
// _VCTransportStreamVTPSendOnePacket "VTP_Send failed with errno=65").
func (c *Client) holdsDisplayChangesLocked() bool {
	return c.preparing || c.media != nil && (c.media.starting || c.media.reconfiguring || c.media.unanswered)
}

func (c *Client) sendDisplayChangeLocked(message []byte, selection bool) error {
	c.heldDisplay = slices.DeleteFunc(c.heldDisplay, func(held heldDisplayChange) bool {
		return held.selection == selection
	})
	if c.holdsDisplayChangesLocked() {
		c.heldDisplay = append(c.heldDisplay, heldDisplayChange{selection: selection, message: message})
		return nil
	}
	// ScreensharingAgent waits up to 90 ticks for the display to reconfigure after a
	// virtual display configuration and sends kCGSDisplayWillReconfigure itself when it
	// does not, so even a configuration that changes nothing releases the media sender
	// (ScreensharingAgent 756.36.5.2, macOS 27.0.1 26A434, UUID DA1CD9BA-97A1-3758-B425-00FA34B428A3,
	// -[SSAgentVirtualDisplay updateDisplayInfo:dynamicResolution:updateDisplayModes:]
	// 0x100003908..0x100003994).
	if !selection && c.media != nil {
		c.media.reconfiguring = true
		c.media.stream.ExpectRestart()
	}
	return c.outbox.Push(message, false)
}

func (c *Client) releaseDisplayChangesLocked() error {
	held := c.heldDisplay
	c.heldDisplay = nil
	for _, change := range held {
		if !change.selection && c.media != nil {
			c.media.reconfiguring = true
			c.media.stream.ExpectRestart()
		}
		err := c.outbox.Push(change.message, false)
		if err != nil {
			return err
		}
	}
	return nil
}

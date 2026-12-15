package media

import "time"

const (
	// AVConference VCPayloadUtils returns 48000 Hz and 480 samples per frame
	// for payload 101, and the RemoteDesktopSystemAudio negotiator settings
	// use 2 channels (AVConference 2235.63.5.2, macOS 27.0.1 26A434, UUID
	// 93D8C8C0-8B9C-3A5E-A47D-01B5FAF73E1B,
	// +[VCPayloadUtils sampleRateForPayload:] 0x1c0eb35c4..0x1c0eb3638,
	// +[VCPayloadUtils codecSamplesPerFrameForPayload:blockSize:sampleRate:] 0x1c0eb38ac..0x1c0eb3908,
	// -[AVCMediaStreamNegotiatorSettingsRemoteDesktopSystemAudio audioChannelCount] 0x1c11b033c;
	// AVConference 2260.14.1, macOS 27.2 26B5101f, UUID
	// EDFB99EF-2F5E-35DD-8E63-089CBD102EFE,
	// +[VCPayloadUtils sampleRateForPayload:] 0x1c052dca4..0x1c052dd18,
	// +[VCPayloadUtils codecSamplesPerFrameForPayload:blockSize:sampleRate:] 0x1c052df8c..0x1c052dfe8,
	// -[AVCMediaStreamNegotiatorSettingsRemoteDesktopSystemAudio audioChannelCount] 0x1c082ca88).
	audioSampleRate      = 48000
	audioChannels        = 2
	audioFramesPerPacket = 480
	audioFormatAACELD    = 0x61616365
)

var audioSpecificConfig = []byte{0xf8, 0xe6, 0x50, 0x00}

func audioMagicCookie(specificConfig []byte) []byte {
	decoderSpecific := append([]byte{0x05, byte(len(specificConfig))}, specificConfig...)
	decoderConfig := []byte{
		0x04, byte(13 + len(decoderSpecific)),
		0x40,
		0x15,
		0x00, 0x18, 0x00,
		0, 0, 0, 0,
		0, 0, 0, 0,
	}
	decoderConfig = append(decoderConfig, decoderSpecific...)
	cookie := []byte{0x03, byte(3 + len(decoderConfig)), 0x00, 0x01, 0x00}
	return append(cookie, decoderConfig...)
}

type audioReceiver struct {
	sink         Sink
	announced    bool
	ssrc         uint32
	haveSequence bool
	next         uint16
	held         map[uint16]rtpPacket
	heldSince    time.Time
	timestamps   timestampExtender
}

const (
	audioReorderWait = 20 * time.Millisecond
	maxHeldAudio     = 32
)

func (r *audioReceiver) push(packet rtpPacket, arrival time.Time) {
	if packet.payloadType != payloadTypeAudio || len(packet.payload) == 0 {
		return
	}
	if r.haveSequence && packet.ssrc != r.ssrc {
		r.skip(arrival, true)
		r.haveSequence = false
		r.timestamps = timestampExtender{}
		r.announced = false
	}
	if !r.announced {
		r.announced = true
		r.sink.AudioFormat(AudioFormat{
			FormatID:            audioFormatAACELD,
			SampleRate:          audioSampleRate,
			Channels:            audioChannels,
			FramesPerPacket:     audioFramesPerPacket,
			AudioSpecificConfig: audioSpecificConfig,
			MagicCookie:         audioMagicCookie(audioSpecificConfig),
		})
	}
	if !r.haveSequence {
		r.haveSequence = true
		r.ssrc = packet.ssrc
		r.next = packet.sequence
		if r.held == nil {
			r.held = make(map[uint16]rtpPacket)
		}
	}
	switch {
	case packet.sequence == r.next:
		packet.payload = append([]byte(nil), packet.payload...)
		r.deliver(packet, 0)
		r.drain(arrival)
	case sequenceNewer(packet.sequence, r.next):
		if _, held := r.held[packet.sequence]; held {
			return
		}
		if len(r.held) == 0 {
			r.heldSince = arrival
		}
		packet.payload = append([]byte(nil), packet.payload...)
		r.held[packet.sequence] = packet
		if len(r.held) > maxHeldAudio {
			r.skip(arrival, false)
		}
	}
}

func (r *audioReceiver) tick(now time.Time) {
	if len(r.held) > 0 && now.Sub(r.heldSince) >= audioReorderWait {
		r.skip(now, false)
	}
}

func (r *audioReceiver) skip(now time.Time, all bool) {
	for len(r.held) > 0 {
		lowest := oldestSequence(r.held)
		held := r.held[lowest]
		delete(r.held, lowest)
		r.deliver(held, int(lowest-r.next))
		r.drain(now)
		if !all {
			return
		}
	}
}

func (r *audioReceiver) drain(now time.Time) {
	for len(r.held) > 0 {
		held, found := r.held[r.next]
		if !found {
			r.heldSince = now
			return
		}
		delete(r.held, r.next)
		r.deliver(held, 0)
	}
}

func (r *audioReceiver) deliver(packet rtpPacket, lost int) {
	r.next = packet.sequence + 1
	r.sink.AudioPacket(AudioPacket{
		Data:      packet.payload,
		Timestamp: r.timestamps.extend(packet.timestamp),
		Lost:      lost,
	})
}

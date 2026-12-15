package libsharing

type Statistics struct {
	RoundTripMilliseconds float64
	RoundTripKnown        bool

	ReceivedBytes int64

	Encoding string

	HighPerformance bool

	UDP             bool
	Packets         int64
	PacketsExpected int64

	VideoLosses int64
}

func (s *Session) Statistics() Statistics {
	var statistics Statistics
	connected, err := s.connectedRemote()
	if err != nil {
		return statistics
	}
	connected.statistics(&statistics)
	return statistics
}

func (r rfbRemote) statistics(statistics *Statistics) {
	clientStatistics := r.Statistics()
	statistics.Encoding = clientStatistics.Encoding
	statistics.ReceivedBytes = int64(clientStatistics.ReceivedBytes)
	statistics.RoundTripMilliseconds = float64(clientStatistics.RoundTrip.Microseconds()) / 1000
	statistics.RoundTripKnown = clientStatistics.RoundTripKnown
	stream := r.MediaStream()
	if stream == nil {
		return
	}
	streamStatistics := stream.Stats()
	statistics.ReceivedBytes += int64(streamStatistics.VideoBytes + streamStatistics.AudioBytes)
	statistics.HighPerformance = true
	statistics.UDP = true
	statistics.Packets = int64(streamStatistics.VideoPackets)
	statistics.PacketsExpected = int64(streamStatistics.VideoPacketsExpected)
	statistics.VideoLosses = int64(streamStatistics.VideoLosses)
}

package rfb

import (
	"net"
	"time"
)

type Statistics struct {
	RoundTrip      time.Duration
	RoundTripKnown bool
	ReceivedBytes  uint64
	Encoding       string
}

func (c *Client) Statistics() Statistics {
	statistics := tcpStatistics(c.conn.(*net.TCPConn))
	if encoding := c.pictureEncoding.Load(); encoding != 0 {
		statistics.Encoding = Encoding(encoding - 1).String()
	}
	return statistics
}

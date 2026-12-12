package libsharing

import (
	"github.com/nekohasekai/open-screen-sharing/internal/rfb"
)

type RemoteDrag struct {
	Image []byte
	Items []RemoteDragItem
}

type RemoteDragItem rfb.RemoteDragItem

func (s *Session) StartDrop(names []string) (int64, error) {
	client, err := s.connected()
	if err != nil {
		return 0, err
	}
	paths := make([]string, 0, len(names))
	for _, name := range names {
		if name != "" {
			paths = append(paths, "/"+name)
		}
	}
	id, err := client.SendDrag(rfb.NewFileClipboard(paths))
	return int64(id), err
}

func (s *Session) CancelDrag(dragID int64) error {
	client, err := s.connected()
	if err != nil {
		return err
	}
	return client.CancelDrag(uint32(dragID))
}

func (s *Session) CancelRemoteDrag() error {
	client, err := s.connected()
	if err != nil {
		return err
	}
	return client.CancelRemoteDrag()
}

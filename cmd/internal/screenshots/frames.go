package screenshots

import (
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"fmt"
	"io/fs"
	"log"
	"os"
	"path/filepath"
	"sync"

	E "github.com/sagernet/sing/common/exceptions"
)

type FrameCache struct {
	Directory  string
	appearance string
	remote     *Remote
	access     sync.Mutex
	frames     map[string]*Frame
	writing    sync.WaitGroup
}

type Frame struct {
	Path string
	done chan struct{}
	err  error
}

func (f *Frame) Wait() error {
	<-f.done
	return f.err
}

func NewFrameCache(appearance string, remote *Remote) (*FrameCache, error) {
	staging := sha256.Sum256([]byte(macDesktop))
	parent, err := filepath.Abs(filepath.Join("build", "screenshots", "frames", appearance))
	if err != nil {
		return nil, err
	}
	directory := filepath.Join(parent, hex.EncodeToString(staging[:8]))
	cached, err := os.ReadDir(parent)
	if err != nil && !errors.Is(err, fs.ErrNotExist) {
		return nil, err
	}
	for _, entry := range cached {
		if entry.Name() == filepath.Base(directory) {
			continue
		}
		err = os.RemoveAll(filepath.Join(parent, entry.Name()))
		if err != nil {
			return nil, err
		}
	}
	err = os.MkdirAll(directory, 0o755)
	if err != nil {
		return nil, err
	}
	return &FrameCache{Directory: directory, appearance: appearance, remote: remote, frames: make(map[string]*Frame)}, nil
}

func (c *FrameCache) Request(name string) (*Frame, error) {
	var width, height, density int
	_, err := fmt.Sscanf(name, "%dx%d@%d", &width, &height, &density)
	if err != nil {
		return nil, E.Cause(err, "parse frame request ", name)
	}
	c.access.Lock()
	defer c.access.Unlock()
	if frame, requested := c.frames[name]; requested {
		return frame, nil
	}
	frame := &Frame{Path: filepath.Join(c.Directory, name+".png"), done: make(chan struct{})}
	c.frames[name] = frame
	if _, err = os.Stat(frame.Path); err == nil {
		close(frame.done)
		return frame, nil
	}
	c.writing.Go(func() {
		defer close(frame.done)
		frame.err = c.capture(frame.Path, width, height, density)
		if frame.err != nil {
			frame.err = E.Cause(frame.err, "capture frame ", name)
		}
	})
	return frame, nil
}

func (c *FrameCache) Wait() {
	c.writing.Wait()
}

func (c *FrameCache) capture(path string, width, height, density int) error {
	if c.remote == nil {
		return E.New("not cached; -mac-vm and -mac-ssh capture frames")
	}
	data, err := c.remote.frame(width, height, density, c.appearance)
	if err != nil {
		return err
	}
	temporary, err := os.CreateTemp(c.Directory, ".frame-*")
	if err != nil {
		return err
	}
	_, err = temporary.Write(data)
	err = E.Errors(err, temporary.Close())
	if err == nil {
		err = os.Rename(temporary.Name(), path)
	}
	if err != nil {
		_ = os.Remove(temporary.Name())
		return err
	}
	log.Print("frame ", path)
	return nil
}

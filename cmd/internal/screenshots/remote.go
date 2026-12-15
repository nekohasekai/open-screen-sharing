package screenshots

import (
	"bufio"
	"bytes"
	"context"
	_ "embed"
	"image/png"
	"os"
	"os/exec"
	"strconv"
	"strings"
	"sync"
	"time"

	E "github.com/sagernet/sing/common/exceptions"
)

//go:embed desktop.js
var macDesktop string

const (
	stagingTimeout = 5 * time.Minute
	remoteDisplay  = "/private/tmp/screenshots-display"
	remoteFrame    = "/private/tmp/screenshots-frame.png"
)

type Remote struct {
	vm        string
	ssh       string
	capturing sync.Mutex
	prepared  bool
	startedVM bool
}

func NewRemote(vm string, ssh string) *Remote {
	return &Remote{vm: vm, ssh: ssh}
}

func (r *Remote) frame(width, height, density int, appearance string) ([]byte, error) {
	if density != 2 {
		return nil, E.New("remote frames are captured at 2 pixels per point, not ", density)
	}
	r.capturing.Lock()
	defer r.capturing.Unlock()
	if !r.prepared {
		err := r.prepare()
		if err != nil {
			return nil, err
		}
		r.prepared = true
	}
	display := exec.Command("ssh", "-o", "BatchMode=yes", r.ssh, remoteDisplay, strconv.Itoa(width), strconv.Itoa(height))
	display.Stderr = os.Stderr
	closing, err := display.StdinPipe()
	if err != nil {
		return nil, err
	}
	replies, err := display.StdoutPipe()
	if err != nil {
		return nil, err
	}
	err = display.Start()
	if err != nil {
		return nil, E.Cause(err, "start the display of ", r.vm)
	}
	defer func() {
		_ = closing.Close()
		_ = display.Wait()
	}()
	reply := bufio.NewScanner(replies)
	if !reply.Scan() {
		return nil, E.New("the display helper of ", r.vm, " exited")
	}
	if reply.Text() != "ok" {
		return nil, E.New(r.vm, ": ", reply.Text())
	}
	ctx, cancel := context.WithTimeout(context.Background(), stagingTimeout)
	defer cancel()
	stage := exec.CommandContext(ctx, "ssh", "-o", "BatchMode=yes", r.ssh, "osascript", "-l", "JavaScript", "-", appearance, remoteFrame)
	stage.Stdin = strings.NewReader(macDesktop)
	stage.Stderr = os.Stderr
	start := time.Now()
	err = stage.Run()
	if err != nil {
		return nil, E.Cause(err, "stage the desktop of ", r.vm)
	}
	LogTime(stage, start)
	frame, err := Output(exec.Command("ssh", "-o", "BatchMode=yes", r.ssh, "cat", remoteFrame))
	if err != nil {
		return nil, err
	}
	config, err := png.DecodeConfig(bytes.NewReader(frame))
	if err != nil {
		return nil, E.Cause(err, "decode the frame of ", r.vm)
	}
	if config.Width != width*density || config.Height != height*density {
		return nil, E.New(r.vm, " shows ", config.Width, "x", config.Height, " pixels instead of ", width*density, "x", height*density)
	}
	return frame, nil
}

func (r *Remote) prepare() error {
	status, err := Output(exec.Command("prlctl", "status", r.vm))
	if err != nil {
		return err
	}
	if !strings.Contains(string(status), "running") {
		err = Run(exec.Command("prlctl", "start", r.vm))
		if err != nil {
			return err
		}
		r.startedVM = true
	}
	for deadline := time.Now().Add(2 * time.Minute); exec.Command("ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=2", r.ssh, "pgrep -x Dock >/dev/null").Run() != nil; time.Sleep(time.Second) {
		if time.Now().After(deadline) {
			return E.New("no logged-in desktop session at ", r.ssh)
		}
	}
	path, err := BuildHelper("display", "macosx", displaySource, "-framework", "AppKit")
	if err != nil {
		return err
	}
	helper, err := os.Open(path)
	if err != nil {
		return err
	}
	defer helper.Close()
	upload := exec.Command("ssh", "-o", "BatchMode=yes", r.ssh, "cat > "+remoteDisplay+" && chmod +x "+remoteDisplay)
	upload.Stdin = helper
	return Run(upload)
}

func (r *Remote) Close() error {
	r.capturing.Lock()
	defer r.capturing.Unlock()
	if !r.startedVM {
		return nil
	}
	r.startedVM = false
	return Run(exec.Command("prlctl", "suspend", r.vm))
}

// CGVirtualDisplay is CoreGraphics SPI. hiDPI = 1 backs every mode with twice its size in pixels.
const displaySource = `
#import <AppKit/AppKit.h>

@interface CGVirtualDisplayDescriptor : NSObject
@property (retain) dispatch_queue_t queue;
@property (retain) NSString *name;
@property uint32_t maxPixelsWide;
@property uint32_t maxPixelsHigh;
@property CGSize sizeInMillimeters;
@property uint32_t productID;
@property uint32_t vendorID;
@property uint32_t serialNum;
@end

@interface CGVirtualDisplayMode : NSObject
- (instancetype)initWithWidth:(NSUInteger)width height:(NSUInteger)height refreshRate:(double)refreshRate;
@end

@interface CGVirtualDisplaySettings : NSObject
@property (retain) NSArray<CGVirtualDisplayMode *> *modes;
@property uint32_t hiDPI;
@end

@interface CGVirtualDisplay : NSObject
- (instancetype)initWithDescriptor:(CGVirtualDisplayDescriptor *)descriptor;
- (BOOL)applySettings:(CGVirtualDisplaySettings *)settings;
@property (readonly) CGDirectDisplayID displayID;
@end

int main(int argc, const char *argv[]) {
    @autoreleasepool {
        if (argc != 3) return 2;
        int width = atoi(argv[1]), height = atoi(argv[2]);
        CGVirtualDisplayDescriptor *descriptor = [CGVirtualDisplayDescriptor new];
        descriptor.queue = dispatch_get_main_queue();
        descriptor.name = @"Screenshots";
        descriptor.maxPixelsWide = width * 2;
        descriptor.maxPixelsHigh = height * 2;
        descriptor.sizeInMillimeters = CGSizeMake(width * 25.4 / 110, height * 25.4 / 110);
        descriptor.productID = 1;
        descriptor.vendorID = 1;
        descriptor.serialNum = arc4random();
        CGVirtualDisplay *display = [[CGVirtualDisplay alloc] initWithDescriptor:descriptor];
        CGVirtualDisplaySettings *settings = [CGVirtualDisplaySettings new];
        settings.hiDPI = 1;
        settings.modes = @[[[CGVirtualDisplayMode alloc] initWithWidth:width height:height refreshRate:60]];
        if (![display applySettings:settings]) {
            puts("cannot create a virtual display");
            return 1;
        }
        while (!CGDisplayIsActive(display.displayID)) usleep(50000);
        CGDirectDisplayID online[16];
        uint32_t count = 0;
        CGGetOnlineDisplayList(16, online, &count);
        CGDisplayConfigRef configuration;
        CGBeginDisplayConfiguration(&configuration);
        CGConfigureDisplayOrigin(configuration, display.displayID, 0, 0);
        for (uint32_t index = 0; index < count; index++) {
            if (online[index] != display.displayID) CGConfigureDisplayOrigin(configuration, online[index], width, 0);
        }
        if (CGCompleteDisplayConfiguration(configuration, kCGConfigureForSession) != kCGErrorSuccess) {
            puts("cannot make the virtual display the main display");
            return 1;
        }
        puts("ok");
        fflush(stdout);
        while (getchar() != EOF);
        return 0;
    }
}
`

package main

import (
	"bufio"
	"bytes"
	"flag"
	"log"
	"maps"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"slices"
	"strconv"
	"strings"
	"time"

	"github.com/sagernet/sing/common"
	E "github.com/sagernet/sing/common/exceptions"

	"github.com/nekohasekai/open-screen-sharing/cmd/internal/screenshots"
)

const (
	androidPackage = "io.nekohasekai.screensharing"
	mainActivity   = androidPackage + "/.app.MainActivity"
	resourcesPath  = "OpenScreenSharingAndroid/src/main/res"
	apkDirectory   = "OpenScreenSharingAndroid/build/outputs/apk/demo"
	appTimeout     = time.Minute
)

var (
	connectionsPage = screenshots.Page{Name: "01-Connections", Localized: true}
	sessionPage     = screenshots.Page{Name: "02-Session"}
)

type androidDevice struct {
	name               string
	width              int
	height             int
	density            int
	sessionRotation    int
	connectionRotation int
}

func (d androidDevice) screen(page screenshots.Page) (int, screenshots.Size) {
	rotation := d.connectionRotation
	if page == sessionPage {
		rotation = d.sessionRotation
	}
	if rotation%2 == 1 {
		return rotation, screenshots.Size{Width: d.height, Height: d.width}
	}
	return rotation, screenshots.Size{Width: d.width, Height: d.height}
}

func (d androidDevice) accepted(page screenshots.Page) []screenshots.Size {
	_, size := d.screen(page)
	return []screenshots.Size{size}
}

var androidDevices = []androidDevice{
	{
		name:               "phone",
		width:              1080,
		height:             2160,
		density:            420,
		sessionRotation:    1,
		connectionRotation: 0,
	},
	{
		name:               "tablet-7",
		width:              1200,
		height:             1920,
		density:            320,
		sessionRotation:    1,
		connectionRotation: 1,
	},
	{
		name:               "tablet-10",
		width:              1600,
		height:             2560,
		density:            320,
		sessionRotation:    1,
		connectionRotation: 1,
	},
}

var adbPath = androidTool("adb", "platform-tools")

type captureJob struct {
	device androidDevice
	target screenshots.Target
	shots  []screenshots.Shot
}

func main() {
	languageNames := flag.String("languages", "", "comma-separated app languages (default: all supported languages)")
	localeNames := flag.String("locales", "", "comma-separated store locales; cannot be combined with -languages")
	deviceNames := flag.String("devices", strings.Join(common.Map(androidDevices, func(device androidDevice) string { return device.name }), ","), "comma-separated devices")
	appearance := flag.String("appearance", "light", "light or dark (dark writes to screenshots/android/dark)")
	skipBuild := flag.Bool("skip-build", false, "use the demo APK as last built")
	resume := flag.Bool("resume", false, "reuse existing valid screenshots")
	serial := flag.String("serial", "", "adb serial of running emulator/device (default: first running emulator, or start -avd)")
	avdName := flag.String("avd", "oss-api37", "AVD name to start headless if no emulator is running")
	macVM := flag.String("mac-vm", "", "Parallels macOS virtual machine whose desktop the session pages show")
	macSSH := flag.String("mac-ssh", "", "SSH destination of the console user of -mac-vm")
	flag.Parse()
	if *appearance != "light" && *appearance != "dark" {
		log.Fatal("-appearance must be light or dark")
	}
	if (*macVM == "") != (*macSSH == "") {
		log.Fatal("-mac-vm and -mac-ssh go together")
	}
	var remote *screenshots.Remote
	if *macVM != "" {
		remote = screenshots.NewRemote(*macVM, *macSSH)
	}
	outputDirectory := filepath.Join("screenshots", "android")
	if *appearance == "dark" {
		outputDirectory = filepath.Join(outputDirectory, "dark")
	}
	languages, err := appLanguages()
	if err != nil {
		log.Fatal(err)
	}
	selected, err := screenshots.SelectLanguages("en", languages, *languageNames, *localeNames)
	if err != nil {
		log.Fatal(err)
	}
	shots := screenshots.PlanShots([]screenshots.Page{connectionsPage, sessionPage}, selected)
	var jobs []captureJob
	for _, name := range common.Uniq(strings.Split(*deviceNames, ",")) {
		index := slices.IndexFunc(androidDevices, func(device androidDevice) bool { return device.name == name })
		if index < 0 {
			log.Fatal("unknown device: ", name)
		}
		device := androidDevices[index]
		target := screenshots.Target{Directory: outputDirectory, Device: device.name, Sizes: device.accepted}
		pending := shots
		if *resume {
			pending, err = target.Remaining(shots)
			if err != nil {
				log.Fatal(err)
			}
		}
		if len(pending) > 0 {
			jobs = append(jobs, captureJob{device, target, pending})
		}
	}
	if len(jobs) == 0 {
		log.Print("all requested Android screenshots are present")
		return
	}
	frames, err := screenshots.NewFrameCache(*appearance, remote)
	if err != nil {
		log.Fatal(err)
	}
	if !*skipBuild {
		err = screenshots.Run(exec.Command("./gradlew", ":OpenScreenSharingAndroid:assembleDemo", "--console=plain", "-q"))
		if err != nil {
			log.Fatal(err)
		}
	}
	err = shoot(jobs, *serial, *avdName, *appearance, remote, frames)
	if err != nil {
		log.Fatal(err)
	}
}

func shoot(jobs []captureJob, serial string, avdName string, appearance string, remote *screenshots.Remote, frames *screenshots.FrameCache) error {
	serial, emulator, err := ensureEmulator(serial, avdName)
	if err != nil {
		return err
	}
	if emulator != nil {
		defer func() {
			_ = adb(serial, "emu", "kill").Run()
			_ = emulator.Wait()
		}()
	}
	apkPath, err := findDemoAPK(serial)
	if err != nil {
		return err
	}
	err = screenshots.Run(adb(serial, "install", "-r", "-t", apkPath))
	if err != nil {
		return err
	}
	err = setUpEmulator(serial, appearance)
	if err != nil {
		return err
	}
	defer restoreEmulator(serial)
	saver := screenshots.NewSaver()
	err = shootPage(serial, jobs, sessionPage, frames, saver)
	if remote != nil {
		closeErr := remote.Close()
		if closeErr != nil {
			log.Print(closeErr)
		}
	}
	if err == nil {
		err = shootPage(serial, jobs, connectionsPage, frames, saver)
	}
	return E.Errors(append([]error{err}, saver.Wait()...)...)
}

func shootPage(serial string, jobs []captureJob, page screenshots.Page, frames *screenshots.FrameCache, saver *screenshots.Saver) error {
	for _, job := range jobs {
		shots := common.Filter(job.shots, func(planned screenshots.Shot) bool { return planned.Page == page })
		if len(shots) == 0 {
			continue
		}
		err := configureDisplay(serial, job.device, page)
		if err != nil {
			return err
		}
		if page == connectionsPage {
			err = takeConnections(serial, job.target, shots, frames, saver)
		} else {
			err = takeScreenshot(serial, job.target, shots[0], frames, saver)
		}
		if err != nil {
			return E.Cause(err, "shoot ", job.device.name, " ", page.Name)
		}
	}
	return nil
}

func appLanguages() ([]string, error) {
	entries, err := os.ReadDir(resourcesPath)
	if err != nil {
		return nil, err
	}
	known := map[string]bool{"en": true}
	for _, entry := range entries {
		qualifier, isValues := strings.CutPrefix(entry.Name(), "values-")
		if !entry.IsDir() || !isValues {
			continue
		}
		if _, err = os.Stat(filepath.Join(resourcesPath, entry.Name(), "strings_translated.xml")); err != nil {
			continue
		}
		if tag, isBCP47 := strings.CutPrefix(qualifier, "b+"); isBCP47 {
			known[strings.ReplaceAll(tag, "+", "-")] = true
		} else {
			known[strings.Replace(qualifier, "-r", "-", 1)] = true
		}
	}
	return slices.Sorted(maps.Keys(known)), nil
}

func androidTool(name string, directory string) string {
	path, err := exec.LookPath(name)
	if err == nil {
		return path
	}
	home, _ := os.UserHomeDir()
	return filepath.Join(home, "Library", "Android", "sdk", directory, name)
}

func adb(serial string, args ...string) *exec.Cmd {
	return exec.Command(adbPath, append([]string{"-s", serial}, args...)...)
}

func runningEmulator() string {
	devices, err := exec.Command(adbPath, "devices").Output()
	if err != nil {
		return ""
	}
	for _, line := range strings.Split(string(devices), "\n") {
		fields := strings.Fields(line)
		if len(fields) == 2 && fields[1] == "device" && strings.HasPrefix(fields[0], "emulator-") {
			return fields[0]
		}
	}
	return ""
}

func ensureEmulator(serial string, avdName string) (string, *exec.Cmd, error) {
	if serial == "" {
		serial = runningEmulator()
	}
	if serial != "" {
		return serial, nil, waitForBoot(serial)
	}
	emulator := exec.Command(androidTool("emulator", "emulator"), "-avd", avdName, "-no-window", "-no-audio", "-no-boot-anim", "-gpu", "host")
	emulator.Stdout = os.Stdout
	emulator.Stderr = os.Stderr
	err := emulator.Start()
	if err != nil {
		return "", nil, E.Cause(err, "start emulator ", avdName)
	}
	for deadline := time.Now().Add(2 * time.Minute); serial == ""; serial = runningEmulator() {
		if time.Now().After(deadline) {
			_ = emulator.Process.Kill()
			return "", nil, E.New("emulator ", avdName, " did not connect via adb")
		}
		time.Sleep(time.Second)
	}
	err = waitForBoot(serial)
	if err != nil {
		_ = emulator.Process.Kill()
		return "", nil, err
	}
	return serial, emulator, nil
}

func waitForBoot(serial string) error {
	for deadline := time.Now().Add(2 * time.Minute); time.Now().Before(deadline); time.Sleep(time.Second) {
		completed, err := adb(serial, "shell", "getprop", "sys.boot_completed").Output()
		if err == nil && strings.TrimSpace(string(completed)) == "1" {
			return nil
		}
	}
	return E.New("emulator ", serial, " did not finish booting")
}

func findDemoAPK(serial string) (string, error) {
	abi, err := screenshots.Output(adb(serial, "shell", "getprop", "ro.product.cpu.abi"))
	if err != nil {
		return "", err
	}
	for _, path := range []string{
		filepath.Join(apkDirectory, "OpenScreenSharing-"+strings.TrimSpace(string(abi))+"-demo.apk"),
		filepath.Join(apkDirectory, "OpenScreenSharing-universal-demo.apk"),
	} {
		if _, err = os.Stat(path); err == nil {
			return path, nil
		}
	}
	matches, _ := filepath.Glob(filepath.Join(apkDirectory, "*.apk"))
	if len(matches) > 0 {
		return matches[0], nil
	}
	return "", E.New("no demo APK found in ", apkDirectory)
}

func setUpEmulator(serial string, appearance string) error {
	night := "no"
	if appearance == "dark" {
		night = "yes"
	}
	for _, args := range [][]string{
		{"shell", "settings", "put", "global", "sysui_demo_allowed", "1"},
		{"shell", "cmd", "statusbar", "send-disable-flag", "notification-icons"},
		{"shell", "settings", "put", "system", "accelerometer_rotation", "0"},
		{"shell", "settings", "put", "global", "window_animation_scale", "0"},
		{"shell", "settings", "put", "global", "transition_animation_scale", "0"},
		{"shell", "settings", "put", "global", "animator_duration_scale", "0"},
		{"shell", "settings", "put", "secure", "immersive_mode_confirmations", "confirmed"},
		{"shell", "cmd", "uimode", "night", night},
		{"shell", "input", "keyevent", "KEYCODE_WAKEUP"},
		{"shell", "wm", "dismiss-keyguard"},
	} {
		err := screenshots.Run(adb(serial, args...))
		if err != nil {
			return err
		}
	}
	return nil
}

func restoreEmulator(serial string) {
	for _, args := range [][]string{
		{"shell", "am", "force-stop", androidPackage},
		{"shell", "wm", "size", "reset"},
		{"shell", "wm", "density", "reset"},
		{"shell", "wm", "fixed-to-user-rotation", "default"},
		{"shell", "wm", "user-rotation", "free"},
		{"shell", "settings", "put", "system", "accelerometer_rotation", "1"},
		{"shell", "settings", "put", "global", "window_animation_scale", "1"},
		{"shell", "settings", "put", "global", "transition_animation_scale", "1"},
		{"shell", "settings", "put", "global", "animator_duration_scale", "1"},
		{"shell", "cmd", "statusbar", "send-disable-flag", "none"},
		{"shell", "am", "broadcast", "-a", "com.android.systemui.demo", "-e", "command", "exit"},
	} {
		_ = adb(serial, args...).Run()
	}
}

func configureDisplay(serial string, device androidDevice, page screenshots.Page) error {
	rotation, size := device.screen(page)
	for _, args := range [][]string{
		{"shell", "am", "force-stop", androidPackage},
		{"shell", "wm", "size", strconv.Itoa(device.width) + "x" + strconv.Itoa(device.height)},
		{"shell", "wm", "density", strconv.Itoa(device.density)},
		{"shell", "wm", "fixed-to-user-rotation", "enabled"},
		{"shell", "wm", "user-rotation", "lock", strconv.Itoa(rotation)},
	} {
		err := screenshots.Run(adb(serial, args...))
		if err != nil {
			return err
		}
	}
	current := "cur=" + strconv.Itoa(size.Width) + "x" + strconv.Itoa(size.Height)
	for deadline := time.Now().Add(5 * time.Second); ; time.Sleep(150 * time.Millisecond) {
		displays, err := adb(serial, "shell", "dumpsys", "window", "displays").Output()
		if err == nil && strings.Contains(string(displays), current) {
			break
		}
		if time.Now().After(deadline) {
			return E.New("display did not settle to ", current)
		}
	}
	// SystemUI adds another demo Wi-Fi icon whenever the density changes inside demo mode;
	// re-entering demo mode rebuilds the icons.
	for _, extras := range [][]string{
		{"command", "exit"},
		{"command", "enter"},
		{"command", "clock", "-e", "hhmm", "0941"},
		{"command", "battery", "-e", "level", "100", "-e", "plugged", "false"},
		{"command", "network", "-e", "wifi", "show", "-e", "level", "4", "-e", "fully", "true", "-e", "mobile", "hide", "-e", "nosim", "hide"},
		{"command", "notifications", "-e", "visible", "false"},
	} {
		err := screenshots.Run(adb(serial, slices.Concat([]string{"shell", "am", "broadcast", "-a", "com.android.systemui.demo", "-e"}, extras)...))
		if err != nil {
			return err
		}
	}
	return nil
}

type demoConnection struct {
	net.Conn
	reader *bufio.Reader
	frames *screenshots.FrameCache
	serial string
	port   string
}

func openDemo(serial string, page screenshots.Page, frames *screenshots.FrameCache) (*demoConnection, error) {
	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return nil, err
	}
	defer listener.Close()
	port := listener.Addr().(*net.TCPAddr).Port
	reverse := "tcp:" + strconv.Itoa(port)
	_ = adb(serial, "shell", "am", "force-stop", androidPackage).Run()
	err = screenshots.Run(adb(serial, "reverse", reverse, reverse))
	if err != nil {
		return nil, err
	}
	err = screenshots.Run(adb(serial, "shell", "am", "start", "-W", "-n", mainActivity,
		"--ez", "demo", "true",
		"--es", "demo_screenshot", page.Name,
		"--ei", "demo_control_port", strconv.Itoa(port),
	))
	var conn net.Conn
	if err == nil {
		_ = listener.(*net.TCPListener).SetDeadline(time.Now().Add(appTimeout))
		conn, err = listener.Accept()
	}
	if err != nil {
		_ = adb(serial, "reverse", "--remove", reverse).Run()
		return nil, err
	}
	return &demoConnection{Conn: conn, reader: bufio.NewReader(conn), frames: frames, serial: serial, port: reverse}, nil
}

func (c *demoConnection) Close() error {
	_ = adb(c.serial, "reverse", "--remove", c.port).Run()
	return c.Conn.Close()
}

func (c *demoConnection) read() (string, error) {
	for {
		_ = c.SetDeadline(time.Now().Add(appTimeout))
		line, err := c.reader.ReadString('\n')
		if err != nil {
			return "", err
		}
		line = strings.TrimSpace(line)
		request, isFrame := strings.CutPrefix(line, "frame ")
		if !isFrame {
			return line, nil
		}
		frame, err := c.frames.Request(request)
		if err != nil {
			return "", err
		}
		err = frame.Wait()
		if err != nil {
			return "", err
		}
		data, err := os.ReadFile(frame.Path)
		if err != nil {
			return "", err
		}
		_ = c.SetDeadline(time.Now().Add(appTimeout))
		_, err = c.Write(append([]byte(strconv.Itoa(len(data))+"\n"), data...))
		if err != nil {
			return "", err
		}
	}
}

func takeScreenshot(serial string, target screenshots.Target, planned screenshots.Shot, frames *screenshots.FrameCache, saver *screenshots.Saver) error {
	start := time.Now()
	demo, err := openDemo(serial, planned.Page, frames)
	if err != nil {
		return err
	}
	defer demo.Close()
	message, err := demo.read()
	if err != nil {
		return err
	}
	if message != "shown "+planned.Page.Name {
		return E.New("unexpected session message: ", message)
	}
	data, err := screencap(serial, true)
	if err != nil {
		return err
	}
	saver.Submit(target, planned, data, start)
	return nil
}

func takeConnections(serial string, target screenshots.Target, shots []screenshots.Shot, frames *screenshots.FrameCache, saver *screenshots.Saver) error {
	demo, err := openDemo(serial, connectionsPage, frames)
	if err != nil {
		return err
	}
	defer demo.Close()
	message, err := demo.read()
	if err != nil {
		return err
	}
	if message != "ready" {
		return E.New("unexpected connections handshake: ", message)
	}
	for index, planned := range shots {
		start := time.Now()
		_ = demo.SetDeadline(time.Now().Add(appTimeout))
		_, err = demo.Write([]byte(planned.Language + "\n"))
		if err != nil {
			return err
		}
		reply, err := demo.read()
		if err != nil {
			return err
		}
		if reply != "ok" {
			return E.New("unexpected reply for ", planned.Language, ": ", reply)
		}
		data, err := screencap(serial, index == 0)
		if err != nil {
			return err
		}
		saver.Submit(target, planned, data, start)
	}
	_ = demo.SetDeadline(time.Now().Add(5 * time.Second))
	_, _ = demo.Write([]byte("quit\n"))
	return nil
}

func screencap(serial string, stable bool) ([]byte, error) {
	var previous []byte
	for range 10 {
		frame, err := adb(serial, "exec-out", "screencap", "-p").Output()
		if err != nil {
			return nil, err
		}
		if !stable || bytes.Equal(frame, previous) {
			return frame, nil
		}
		previous = frame
		time.Sleep(100 * time.Millisecond)
	}
	return previous, nil
}

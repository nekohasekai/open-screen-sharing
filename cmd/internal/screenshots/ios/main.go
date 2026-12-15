package main

import (
	"bufio"
	"bytes"
	"context"
	"encoding/json"
	"flag"
	"fmt"
	"log"
	"maps"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"reflect"
	"slices"
	"strconv"
	"strings"
	"sync"
	"time"

	"github.com/sagernet/sing/common"
	E "github.com/sagernet/sing/common/exceptions"

	"github.com/nekohasekai/open-screen-sharing/cmd/internal/screenshots"
)

const (
	project     = "OpenScreenSharing.xcodeproj"
	scheme      = "OpenScreenSharing"
	derivedData = "build/DerivedData-screenshots"
	catalog     = "OpenScreenSharing/Resources/Localizable.xcstrings"
	bundle      = "io.nekohasekai.screensharing"
	appTimeout  = 2 * time.Minute
)

var (
	connectionsPage = screenshots.Page{Name: "01-Connections", Localized: true}
	sessionPage     = screenshots.Page{Name: "02-Session"}
)

type device struct {
	name        string
	deviceType  string
	displayType string
	display     string
	pose        string
	orientation string
	sizes       []size
	preferences map[string]map[string]any
}

type size struct {
	width  int
	height int
}

func (d device) accepted(screenshots.Page) []screenshots.Size {
	return common.FlatMap(d.sizes, func(size size) []screenshots.Size {
		return []screenshots.Size{{Width: size.width, Height: size.height}, {Width: size.height, Height: size.width}}
	})
}

var devices = []device{
	{
		name:       "iphone",
		deviceType: "com.apple.CoreSimulator.SimDeviceType.iPhone-17-Pro",
		sizes:      []size{{1206, 2622}, {1179, 2556}},
	},
	{
		name:       "iphone-large",
		deviceType: "com.apple.CoreSimulator.SimDeviceType.iPhone-17-Pro-Max",
		sizes:      []size{{1320, 2868}, {1290, 2796}, {1260, 2736}},
	},
	{
		name:       "iphone-faceid-large",
		deviceType: "com.apple.CoreSimulator.SimDeviceType.iPhone-14-Plus",
		sizes:      []size{{1284, 2778}, {1242, 2688}},
	},
	{
		name:       "iphone-faceid-medium",
		deviceType: "com.apple.CoreSimulator.SimDeviceType.iPhone-14",
		sizes:      []size{{1170, 2532}, {1125, 2436}, {1080, 2340}},
	},
	{
		name:        "iphone-home-large",
		deviceType:  "com.apple.CoreSimulator.SimDeviceType.iPhone-SE-3rd-generation",
		displayType: "com.apple.CoreSimulator.SimDeviceType.iPhone-8-Plus",
		sizes:       []size{{1242, 2208}},
	},
	{
		name:       "iphone-home-medium",
		deviceType: "com.apple.CoreSimulator.SimDeviceType.iPhone-SE-3rd-generation",
		sizes:      []size{{750, 1334}},
	},
	{
		name:        "iphone-4",
		deviceType:  "com.apple.CoreSimulator.SimDeviceType.iPhone-SE-3rd-generation",
		displayType: "com.apple.CoreSimulator.SimDeviceType.iPhone-SE",
		sizes:       []size{{640, 1136}},
	},
	{
		name:       "duo-inner",
		deviceType: "com.apple.CoreSimulator.SimDeviceType.iPhone-Duo",
		sizes:      []size{{2007, 2853}},
		pose:       "open",
		display:    "primary-1",
	},
	{
		name:        "ipad",
		deviceType:  "com.apple.CoreSimulator.SimDeviceType.iPad-Pro-13-inch-M5-12GB",
		sizes:       []size{{2064, 2752}, {2048, 2732}},
		orientation: "landscapeLeft",
		preferences: tabletPreferences,
	},
	{
		name:        "ipad-12.9",
		deviceType:  "com.apple.CoreSimulator.SimDeviceType.iPad-Pro-12-9-inch-6th-generation-8GB",
		sizes:       []size{{2048, 2732}},
		orientation: "landscapeLeft",
		preferences: tabletPreferences,
	},
	{
		name:        "ipad-11",
		deviceType:  "com.apple.CoreSimulator.SimDeviceType.iPad-Pro-11-inch-M5-12GB",
		sizes:       []size{{1668, 2420}, {1668, 2388}, {1640, 2360}, {1488, 2266}, {1512, 2316}},
		orientation: "landscapeLeft",
		preferences: tabletPreferences,
	},
	{
		name:        "ipad-10.5",
		deviceType:  "com.apple.CoreSimulator.SimDeviceType.iPad-Air--3rd-generation-",
		sizes:       []size{{1668, 2224}},
		orientation: "landscapeLeft",
		preferences: tabletPreferences,
	},
	{
		name:        "ipad-9.7",
		deviceType:  "com.apple.CoreSimulator.SimDeviceType.iPad-mini--5th-generation-",
		sizes:       []size{{1536, 2048}},
		orientation: "landscapeLeft",
		preferences: tabletPreferences,
	},
}

// Full Screen Apps in Settings › Multitasking & Gestures; windowed apps get a resize grabber and the app name in the status bar.
var tabletPreferences = map[string]map[string]any{
	"com.apple.springboard": {"SBMedusaMultitaskingEnabled": false, "SBChamoisWindowingEnabled": false},
}

var simulatorPreferences = map[string]map[string]any{
	".GlobalPreferences": {"AppleLanguages": []any{"en-US"}, "AppleLocale": "en_US"},
}

var simctl string

type captureJob struct {
	device device
	target screenshots.Target
	shots  []screenshots.Shot
}

func main() {
	languageNames := flag.String("languages", "", "comma-separated app languages (default: all supported languages)")
	localeNames := flag.String("locales", "", "comma-separated App Store locales; cannot be combined with -languages")
	deviceNames := flag.String("devices", strings.Join(common.Map(devices, func(device device) string { return device.name }), ","), "comma-separated devices")
	appearance := flag.String("appearance", "light", "light or dark (dark writes to screenshots/dark)")
	skipBuild := flag.Bool("skip-build", false, "use the apps as last built")
	parallel := flag.Int("parallel", 1, "maximum number of simulators running at once")
	resume := flag.Bool("resume", false, "reuse existing screenshots with valid device dimensions")
	macVM := flag.String("mac-vm", "", "Parallels macOS virtual machine whose desktop the session pages show; captures the frames build/screenshots/frames lacks")
	macSSH := flag.String("mac-ssh", "", "SSH destination of the console user of -mac-vm")
	flag.Parse()
	if *parallel < 1 {
		log.Fatal("-parallel must be positive")
	}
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
	outputDirectory := "screenshots"
	if *appearance == "dark" {
		outputDirectory = filepath.Join(outputDirectory, "dark")
	}
	source, languages, err := appLanguages()
	if err != nil {
		log.Fatal(err)
	}
	selected, err := screenshots.SelectLanguages(source, languages, *languageNames, *localeNames)
	if err != nil {
		log.Fatal(err)
	}
	shots := screenshots.PlanShots([]screenshots.Page{connectionsPage, sessionPage}, selected)
	var jobs []captureJob
	for _, name := range common.Uniq(strings.Split(*deviceNames, ",")) {
		index := slices.IndexFunc(devices, func(device device) bool { return device.name == name })
		if index < 0 {
			log.Fatal("unknown device: ", name)
		}
		device := devices[index]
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
		log.Print("all requested screenshots are present")
		return
	}
	frames, err := screenshots.NewFrameCache(*appearance, remote)
	if err != nil {
		log.Fatal(err)
	}
	simctlPath, err := screenshots.Output(exec.Command("xcrun", "-f", "simctl"))
	if err != nil {
		log.Fatal(err)
	}
	simctl = strings.TrimSpace(string(simctlPath))
	if !*skipBuild {
		err = screenshots.Run(exec.Command("xcodebuild",
			"build", "-quiet",
			"-project", project,
			"-scheme", scheme,
			"-configuration", "Release",
			"-destination", "generic/platform=iOS Simulator",
			"-derivedDataPath", derivedData,
			"ARCHS=$(NATIVE_ARCH_ACTUAL)",
			"ENABLE_CODE_COVERAGE=NO",
			"SWIFT_ACTIVE_COMPILATION_CONDITIONS=DEMO",
		))
		if err != nil {
			log.Fatal(err)
		}
	}
	saver := screenshots.NewSaver()
	runJobs := func(batch []captureJob, concurrency int) []error {
		var taking sync.WaitGroup
		var failing sync.Mutex
		var failures []error
		workers := make(chan struct{}, concurrency)
		for _, job := range batch {
			workers <- struct{}{}
			taking.Go(func() {
				defer func() { <-workers }()
				err := shootDevice(job, *appearance, frames, saver)
				if err != nil {
					failing.Lock()
					failures = append(failures, E.Cause(err, "shoot ", job.device.name))
					failing.Unlock()
				}
			})
		}
		taking.Wait()
		return failures
	}
	isConnections := func(planned screenshots.Shot) bool { return planned.Page == connectionsPage }
	var failures []error
	if remote != nil && slices.ContainsFunc(jobs, func(job captureJob) bool { return !common.All(job.shots, isConnections) }) {
		remoteJobs, laterJobs := jobs, []captureJob(nil)
		if slices.ContainsFunc(jobs, func(job captureJob) bool { return len(common.Filter(job.shots, isConnections)) > 2 }) {
			remoteJobs = nil
			for _, job := range jobs {
				sessions := common.Filter(job.shots, func(planned screenshots.Shot) bool { return !isConnections(planned) })
				if len(sessions) > 0 {
					remoteJobs = append(remoteJobs, captureJob{job.device, job.target, sessions})
				}
				connections := common.Filter(job.shots, isConnections)
				if len(connections) > 0 {
					laterJobs = append(laterJobs, captureJob{job.device, job.target, connections})
				}
			}
		}
		failures = runJobs(remoteJobs, 1)
		frames.Wait()
		err = remote.Close()
		if err != nil {
			log.Print(err)
		}
		if len(failures) == 0 {
			failures = runJobs(laterJobs, *parallel)
		}
	} else {
		failures = runJobs(jobs, *parallel)
	}
	frames.Wait()
	failures = append(failures, saver.Wait()...)
	if len(failures) > 0 {
		for _, failure := range failures {
			log.Print(failure)
		}
		log.Fatal(len(failures), " devices/saves failed")
	}
}

func appLanguages() (string, []string, error) {
	var content struct {
		SourceLanguage string `json:"sourceLanguage"`
		Strings        map[string]struct {
			Localizations map[string]json.RawMessage `json:"localizations"`
		} `json:"strings"`
	}
	data, err := os.ReadFile(catalog)
	if err != nil {
		return "", nil, err
	}
	err = json.Unmarshal(data, &content)
	if err != nil {
		return "", nil, E.Cause(err, "read ", catalog)
	}
	known := map[string]bool{content.SourceLanguage: true}
	for _, entry := range content.Strings {
		for language := range entry.Localizations {
			known[language] = true
		}
	}
	return content.SourceLanguage, slices.Sorted(maps.Keys(known)), nil
}

type simDeviceType struct {
	Identifier string `json:"identifier"`
	BundlePath string `json:"bundlePath"`
}

type simRuntime struct {
	Identifier           string          `json:"identifier"`
	Platform             string          `json:"platform"`
	Version              string          `json:"version"`
	IsAvailable          bool            `json:"isAvailable"`
	SupportedDeviceTypes []simDeviceType `json:"supportedDeviceTypes"`
}

var listRuntimes = sync.OnceValues(func() ([]simRuntime, error) {
	var list struct {
		Runtimes []simRuntime `json:"runtimes"`
	}
	err := decodeOutput(exec.Command(simctl, "list", "runtimes", "--json"), &list)
	if err != nil {
		return nil, err
	}
	return list.Runtimes, nil
})

func latestRuntime(deviceType string) (string, error) {
	runtimes, err := listRuntimes()
	if err != nil {
		return "", err
	}
	var latest string
	var latestVersion []int
	for _, runtime := range runtimes {
		if runtime.Platform != "iOS" || !runtime.IsAvailable || !slices.ContainsFunc(runtime.SupportedDeviceTypes, func(supported simDeviceType) bool {
			return supported.Identifier == deviceType
		}) {
			continue
		}
		var version []int
		for _, part := range strings.Split(runtime.Version, ".") {
			number, err := strconv.Atoi(part)
			if err != nil {
				return "", E.Cause(err, "parse version ", runtime.Version)
			}
			version = append(version, number)
		}
		if slices.Compare(version, latestVersion) > 0 {
			latest = runtime.Identifier
			latestVersion = version
		}
	}
	if latest == "" {
		return "", E.New("no iOS simulator runtime for ", deviceType)
	}
	return latest, nil
}

type simulator struct {
	UDID                 string `json:"udid"`
	Name                 string `json:"name"`
	State                string `json:"state"`
	DeviceTypeIdentifier string `json:"deviceTypeIdentifier"`
	DataPath             string `json:"dataPath"`
}

func findSimulator(profileArgs []string, name string, deviceType string, runtime string) (simulator, bool, error) {
	var list struct {
		Devices map[string][]simulator `json:"devices"`
	}
	err := decodeOutput(exec.Command(simctl, slices.Concat(profileArgs, []string{"list", "devices", "--json"})...), &list)
	if err != nil {
		return simulator{}, false, err
	}
	simulators := list.Devices[runtime]
	index := slices.IndexFunc(simulators, func(existing simulator) bool {
		return existing.Name == name && existing.DeviceTypeIdentifier == deviceType
	})
	if index < 0 {
		return simulator{}, false, nil
	}
	return simulators[index], true, nil
}

func shootDevice(job captureJob, appearance string, frames *screenshots.FrameCache, saver *screenshots.Saver) (err error) {
	booted, profileArgs, err := prepareSimulator(job.device)
	if err != nil {
		return err
	}
	if booted.State == "Shutdown" {
		err = boot(profileArgs, booted.UDID)
		if err != nil {
			_ = exec.Command(simctl, "shutdown", booted.UDID).Run()
			return err
		}
	}
	defer func() {
		err = E.Append(err, screenshots.Run(exec.Command(simctl, "shutdown", booted.UDID)), func(err error) error {
			return E.Cause(err, "shut down ", booted.Name)
		})
	}()
	err = setUpSimulator(job.device, booted.UDID, profileArgs, appearance)
	if err != nil {
		return err
	}
	s := &shooter{device: job.device, udid: booted.UDID, target: job.target, frames: frames, saver: saver}
	var connections []screenshots.Shot
	for _, planned := range job.shots {
		if planned.Page == connectionsPage {
			connections = append(connections, planned)
			continue
		}
		err = s.takeScreenshot(planned)
		if err != nil {
			return E.Cause(err, "take ", planned.Page.Name, " in ", planned.Language)
		}
	}
	if len(connections) > 0 {
		err = s.takeConnections(connections)
		if err != nil {
			return E.Cause(err, "take ", connectionsPage.Name)
		}
	}
	return nil
}

func prepareSimulator(device device) (simulator, []string, error) {
	deviceType, profiles, err := screenshotDeviceType(device)
	if err != nil {
		return simulator{}, nil, err
	}
	runtime, err := latestRuntime(device.deviceType)
	if err != nil {
		return simulator{}, nil, err
	}
	log.Print(device.name, " on ", runtime)
	var profileArgs []string
	if profiles != "" {
		profileArgs = []string{"--profiles", profiles}
	}
	name := "Screenshots " + device.name
	existing, found, err := findSimulator(profileArgs, name, deviceType, runtime)
	if err != nil {
		return simulator{}, nil, err
	}
	if !found {
		_, err = screenshots.Output(exec.Command(simctl, slices.Concat(profileArgs, []string{"create", name, deviceType, runtime})...))
		if err != nil {
			return simulator{}, nil, err
		}
		existing, found, err = findSimulator(profileArgs, name, deviceType, runtime)
		if err != nil {
			return simulator{}, nil, err
		}
		if !found {
			return simulator{}, nil, E.New("the created simulator ", name, " is not listed")
		}
	}
	stale := make(map[string]map[string]any)
	for _, preferences := range []map[string]map[string]any{simulatorPreferences, device.preferences} {
		for file, values := range preferences {
			path := filepath.Join(existing.DataPath, "Library/Preferences", file+".plist")
			content := make(map[string]any)
			if _, err = os.Stat(path); err == nil {
				content, err = readPlist(path)
				if err != nil {
					return simulator{}, nil, err
				}
			}
			for key, value := range values {
				if !reflect.DeepEqual(content[key], value) {
					content[key] = value
					stale[path] = content
				}
			}
		}
	}
	if len(stale) > 0 && existing.State != "Shutdown" {
		err = screenshots.Run(exec.Command(simctl, "shutdown", existing.UDID))
		if err != nil {
			return simulator{}, nil, err
		}
		existing.State = "Shutdown"
	}
	for path, content := range stale {
		err = os.MkdirAll(filepath.Dir(path), 0o755)
		if err != nil {
			return simulator{}, nil, err
		}
		err = writePlist(path, content)
		if err != nil {
			return simulator{}, nil, err
		}
	}
	return existing, profileArgs, nil
}

func setUpSimulator(device device, udid string, profileArgs []string, appearance string) error {
	apps, err := filepath.Glob(filepath.Join(derivedData, "Build/Products/Release-iphonesimulator/*.app"))
	if err != nil {
		return err
	}
	if len(apps) != 1 {
		return E.New("no single iOS app in ", derivedData, "; build it first")
	}
	_, err = screenshots.Output(exec.Command(simctl, slices.Concat(profileArgs, []string{"bootstatus", udid, "-b"})...))
	if err != nil {
		return err
	}
	var group sync.WaitGroup
	var installErr, configureErr error
	group.Go(func() {
		installErr = screenshots.Run(exec.Command(simctl, "install", udid, apps[0]))
	})
	group.Go(func() {
		configureErr = configureSimulator(device, udid, appearance)
	})
	group.Wait()
	return E.Errors(installErr, configureErr)
}

func configureSimulator(device device, udid string, appearance string) error {
	_, err := screenshots.Output(exec.Command(simctl, "ui", udid, "appearance", appearance))
	if err != nil {
		return err
	}
	_, err = screenshots.Output(exec.Command(simctl, "status_bar", udid, "override",
		"--dataNetwork", "wifi",
		"--wifiMode", "active",
		"--wifiBars", "3",
		"--cellularMode", "active",
		"--cellularBars", "4",
		"--batteryState", "charged",
		"--batteryLevel", "100",
		"--time", time.Date(2007, time.January, 9, 9, 41, 0, 0, time.Local).Format("2006-01-02T15:04:05.000Z07:00"),
	))
	if err != nil {
		return err
	}
	if device.pose != "" {
		err = setPose(udid, device.pose)
		if err != nil {
			return err
		}
	}
	if device.orientation != "" {
		return screenshots.Run(exec.Command("xcrun", "devicectl", "--quiet", "device", "orientation", "set", "--device", udid, device.orientation))
	}
	return nil
}

var booting sync.Mutex

// CoreSimulatorService can refuse to boot an installed runtime with "runtime path not found" until it restarts, and
// restarting it shuts down every booted simulator.
func boot(profileArgs []string, udid string) error {
	command := exec.Command(simctl, slices.Concat(profileArgs, []string{"boot", udid})...)
	start := time.Now()
	message, err := command.CombinedOutput()
	if err == nil {
		screenshots.LogTime(command, start)
		return nil
	}
	err = E.Cause(err, "boot ", udid, ": ", strings.TrimSpace(string(message)))
	booting.Lock()
	defer booting.Unlock()
	var list struct {
		Devices map[string][]simulator `json:"devices"`
	}
	listErr := decodeOutput(exec.Command(simctl, "list", "devices", "booted", "--json"), &list)
	if listErr != nil {
		return E.Errors(err, listErr)
	}
	for _, booted := range list.Devices {
		if len(booted) > 0 {
			return E.Cause(err, "shut down ", booted[0].Name, " to let CoreSimulatorService restart")
		}
	}
	log.Print(err, "\nrestarting CoreSimulatorService")
	_ = exec.Command("killall", "com.apple.CoreSimulator.CoreSimulatorService").Run()
	return screenshots.Run(exec.Command(simctl, slices.Concat(profileArgs, []string{"boot", udid})...))
}

type shooter struct {
	device device
	udid   string
	target screenshots.Target
	frames *screenshots.FrameCache
	saver  *screenshots.Saver
}

type demo struct {
	app      *exec.Cmd
	finished chan struct{}
	shown    chan struct{}
	exited   chan struct{}
	failed   chan error
	pending  chan int
}

func (s *shooter) launch(page screenshots.Page, arguments ...string) (*demo, error) {
	app := exec.Command(simctl, slices.Concat([]string{
		"launch", "--console-pty", "--terminate-running-process", s.udid, bundle,
		"-DemoScreenshot", page.Name,
		"-DemoFrames", s.frames.Directory,
		"-Demo", "YES",
	}, arguments)...)
	app.Stderr = os.Stderr
	console, err := app.StdoutPipe()
	if err != nil {
		return nil, err
	}
	err = app.Start()
	if err != nil {
		return nil, E.Cause(err, "launch ", bundle)
	}
	d := &demo{
		app:      app,
		finished: make(chan struct{}),
		shown:    make(chan struct{}),
		exited:   make(chan struct{}),
		failed:   make(chan error, 1),
		pending:  make(chan int),
	}
	go func() {
		defer close(d.exited)
		shown := false
		lines := bufio.NewScanner(console)
		for lines.Scan() {
			line := strings.TrimSpace(lines.Text())
			request, isFrame := strings.CutPrefix(line, "frame ")
			switch {
			case line == page.Name && !shown:
				shown = true
				close(d.shown)
			case isFrame:
				frame, err := s.frames.Request(request)
				if err != nil {
					d.fail(err)
					continue
				}
				d.track(1)
				go func() {
					err := frame.Wait()
					if err != nil {
						d.fail(err)
					}
					d.track(-1)
				}()
			}
		}
	}()
	return d, nil
}

func (d *demo) fail(err error) {
	select {
	case d.failed <- err:
	default:
	}
}

func (d *demo) track(change int) {
	select {
	case d.pending <- change:
	case <-d.finished:
	}
}

func (d *demo) close() {
	close(d.finished)
	_ = d.app.Process.Kill()
	_ = d.app.Wait()
}

func await[T any](d *demo, ready <-chan T, what string) (T, error) {
	var zero T
	idle := time.NewTimer(appTimeout)
	defer idle.Stop()
	for waiting := 0; ; {
		select {
		case value := <-ready:
			return value, nil
		case err := <-d.failed:
			return zero, err
		case <-d.exited:
			return zero, E.New(bundle, " exited before ", what)
		case change := <-d.pending:
			waiting += change
			if waiting == 0 {
				idle.Reset(appTimeout)
			} else {
				idle.Stop()
			}
		case <-idle.C:
			return zero, E.New(bundle, " timed out before ", what)
		}
	}
}

func (s *shooter) capture(stable bool) ([]byte, error) {
	directory, err := filepath.Abs(filepath.Join("build", "screenshots"))
	if err != nil {
		return nil, err
	}
	temporary, err := os.CreateTemp(directory, "screenshot-"+s.udid+"-*.png")
	if err != nil {
		return nil, err
	}
	_ = temporary.Close()
	defer os.Remove(temporary.Name())
	arguments := []string{"io", s.udid, "screenshot", "--type=png", "--mask=ignored"}
	if s.device.display != "" {
		arguments = append(arguments, "--display="+s.device.display)
	}
	arguments = append(arguments, temporary.Name())
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	defer cancel()
	var previous []byte
	for {
		message, err := exec.CommandContext(ctx, simctl, arguments...).CombinedOutput()
		if err != nil {
			return nil, E.Cause(err, "capture the screen: ", strings.TrimSpace(string(message)))
		}
		frame, err := os.ReadFile(temporary.Name())
		if err != nil {
			return nil, err
		}
		if !stable || bytes.Equal(frame, previous) {
			return frame, nil
		}
		previous = frame
	}
}

func (s *shooter) takeScreenshot(planned screenshots.Shot) error {
	start := time.Now()
	app, err := s.launch(planned.Page, "-AppleLanguages", "("+planned.Language+")", "-AppleLocale", planned.Language)
	if err != nil {
		return err
	}
	defer app.close()
	_, err = await(app, app.shown, "showing "+planned.Page.Name)
	if err != nil {
		return err
	}
	data, err := s.capture(true)
	if err != nil {
		return err
	}
	s.saver.Submit(s.target, planned, data, start)
	return nil
}

func (s *shooter) takeConnections(shots []screenshots.Shot) error {
	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		return err
	}
	defer listener.Close()
	port := listener.Addr().(*net.TCPAddr).Port
	app, err := s.launch(connectionsPage, "-DemoControlPort", strconv.Itoa(port))
	if err != nil {
		return err
	}
	defer app.close()
	accepted := make(chan net.Conn)
	go func() {
		conn, err := listener.Accept()
		if err != nil {
			return
		}
		select {
		case accepted <- conn:
		case <-app.finished:
			_ = conn.Close()
		}
	}()
	conn, err := await(app, accepted, "connecting on port "+strconv.Itoa(port))
	if err != nil {
		return err
	}
	defer conn.Close()
	reply := bufio.NewReader(conn)
	for index, planned := range shots {
		start := time.Now()
		_ = conn.SetDeadline(time.Now().Add(appTimeout))
		_, err = fmt.Fprintln(conn, planned.Language)
		if err != nil {
			return E.Cause(err, "request language ", planned.Language)
		}
		line, err := reply.ReadString('\n')
		if err != nil {
			return E.Cause(err, "wait for ", planned.Language)
		}
		if strings.TrimSpace(line) != "ok" {
			return E.New("unexpected batch reply for ", planned.Language, ": ", strings.TrimSpace(line))
		}
		data, err := s.capture(index == 0)
		if err != nil {
			return E.Cause(err, "capture ", planned.Language)
		}
		s.saver.Submit(s.target, planned, data, start)
	}
	_ = conn.SetDeadline(time.Now().Add(5 * time.Second))
	_, _ = fmt.Fprintln(conn, "quit")
	return nil
}

func decodeOutput(command *exec.Cmd, value any) error {
	data, err := screenshots.Output(command)
	if err != nil {
		return err
	}
	err = json.Unmarshal(data, value)
	if err != nil {
		return E.Cause(err, "decode the output of ", strings.Join(command.Args, " "))
	}
	return nil
}

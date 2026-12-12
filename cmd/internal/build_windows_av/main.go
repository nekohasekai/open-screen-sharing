package main

import (
	"crypto/sha256"
	"encoding/hex"
	"flag"
	"io"
	"log"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strconv"
	"strings"

	"github.com/sagernet/sing/common"
	E "github.com/sagernet/sing/common/exceptions"
)

const (
	ffmpegVersion      = "7.1.1"
	ffmpegDirectory    = "ffmpeg-" + ffmpegVersion
	ffmpegArchiveName  = ffmpegDirectory + ".tar.xz"
	ffmpegDownloadURL  = "https://ffmpeg.org/releases/" + ffmpegArchiveName
	ffmpegSHA256       = "733984395e0dbbe5c046abda2dc49a5544e7e0e1e2366bba849222ae9e3a03b1"
	ffmpegSourceRoot   = "build/ffmpeg-src"
	ffmpegBuildRoot    = "build/ffmpeg-build"
	ffmpegInstallRoot  = "build/ffmpeg-install"
	nativeSourceDir    = "OpenScreenSharingWindows/Native"
	patchFileName      = "ffmpeg-low-delay.patch"
	propsFileName      = "ScreensharingAv.props"
	nativeOutputRoot   = "build/screensharing_av-windows"
	extraCompilerFlags = "-O3 -g0 -ffunction-sections -fdata-sections"
)

type targetSpec struct {
	name       string
	ffmpegArch string
	zigTarget  string
	rid        string
}

var supportedTargets = map[string]targetSpec{
	"amd64": {
		name:       "amd64",
		ffmpegArch: "x86_64",
		zigTarget:  "x86_64-windows-gnu",
		rid:        "win-x64",
	},
	"arm64": {
		name:       "arm64",
		ffmpegArch: "aarch64",
		zigTarget:  "aarch64-windows-gnu",
		rid:        "win-arm64",
	},
}

func main() {
	archFlag := flag.String("arch", "amd64,arm64", "comma-separated target architectures (amd64,arm64)")
	rebuildFlag := flag.Bool("rebuild", false, "force rebuilding FFmpeg static libraries")
	flag.Parse()

	err := buildAll(*archFlag, *rebuildFlag)
	if err != nil {
		log.Fatal(err)
	}
}

func buildAll(archList string, forceRebuild bool) error {
	names := common.Uniq(common.Filter(common.Map(strings.Split(archList, ","), strings.TrimSpace), func(value string) bool {
		return value != ""
	}))
	if len(names) == 0 {
		return E.New("no target architecture specified")
	}

	var targets []targetSpec
	for _, name := range names {
		spec, found := supportedTargets[name]
		if !found {
			return E.New("unsupported architecture: ", name)
		}
		targets = append(targets, spec)
	}

	zigPath, err := exec.LookPath("zig")
	if err != nil {
		return E.Cause(err, "locate zig")
	}
	avSourceDir, err := filepath.Abs(filepath.Join(nativeSourceDir, "screensharing_av"))
	if err != nil {
		return err
	}
	absPatchPath := filepath.Join(avSourceDir, patchFileName)
	patchHash, err := fileSHA256(absPatchPath)
	if err != nil {
		return E.Cause(err, "hash ", patchFileName)
	}
	ffmpegSourceDir, err := ensureFFmpegSource(absPatchPath, patchHash)
	if err != nil {
		return err
	}
	absSourceDir, err := filepath.Abs(ffmpegSourceDir)
	if err != nil {
		return err
	}

	for _, target := range targets {
		err = buildTarget(target, zigPath, absSourceDir, avSourceDir, patchHash, forceRebuild)
		if err != nil {
			return E.Cause(err, "build ", target.name)
		}
	}

	propsContent, err := os.ReadFile(filepath.Join(avSourceDir, propsFileName))
	if err != nil {
		return E.Cause(err, "read ", propsFileName)
	}
	err = os.MkdirAll(nativeOutputRoot, 0o755)
	if err != nil {
		return err
	}
	return os.WriteFile(filepath.Join(nativeOutputRoot, propsFileName), propsContent, 0o644)
}

func ensureFFmpegSource(absPatchPath string, patchHash string) (string, error) {
	extractedDir := filepath.Join(ffmpegSourceRoot, ffmpegDirectory)
	stampPath := filepath.Join(extractedDir, ".patch-sha256")
	if stamp, err := os.ReadFile(stampPath); err == nil && string(stamp) == patchHash {
		return extractedDir, nil
	}

	err := os.MkdirAll(ffmpegSourceRoot, 0o755)
	if err != nil {
		return "", err
	}
	archivePath := filepath.Join(ffmpegSourceRoot, ffmpegArchiveName)
	if actual, err := fileSHA256(archivePath); err != nil || actual != ffmpegSHA256 {
		log.Print("downloading ", ffmpegDownloadURL)
		tmpPath := archivePath + ".tmp"
		err = runCommand(exec.Command("curl", "-fsSL", "-o", tmpPath, ffmpegDownloadURL))
		if err != nil {
			_ = os.Remove(tmpPath)
			return "", E.Cause(err, "download ", ffmpegDownloadURL)
		}
		actual, err = fileSHA256(tmpPath)
		if err != nil {
			_ = os.Remove(tmpPath)
			return "", err
		}
		if actual != ffmpegSHA256 {
			_ = os.Remove(tmpPath)
			return "", E.New("SHA-256 mismatch for ", ffmpegArchiveName, ": got ", actual, ", expected ", ffmpegSHA256)
		}
		err = os.Rename(tmpPath, archivePath)
		if err != nil {
			return "", err
		}
	}

	_ = os.RemoveAll(extractedDir)
	log.Print("extracting ", archivePath)
	err = runCommand(exec.Command("tar", "-xf", archivePath, "-C", ffmpegSourceRoot))
	if err != nil {
		return "", E.Cause(err, "extract ", archivePath)
	}
	patchCmd := exec.Command("patch", "-p1", "-i", absPatchPath)
	patchCmd.Dir = extractedDir
	err = runCommand(patchCmd)
	if err != nil {
		return "", E.Cause(err, "apply ", patchFileName)
	}
	err = os.WriteFile(stampPath, []byte(patchHash), 0o644)
	if err != nil {
		return "", err
	}
	return extractedDir, nil
}

func buildTarget(
	target targetSpec,
	zigPath string,
	ffmpegSourceDir string,
	avSourceDir string,
	patchHash string,
	forceRebuild bool,
) error {
	buildDir, err := filepath.Abs(filepath.Join(ffmpegBuildRoot, target.name))
	if err != nil {
		return err
	}
	installDir, err := filepath.Abs(filepath.Join(ffmpegInstallRoot, target.name))
	if err != nil {
		return err
	}
	shimDir := filepath.Join(buildDir, "shim")
	configureArgs := ffmpegConfigureArgs(target, ffmpegSourceDir, shimDir, installDir)
	stamp := strings.Join(append([]string{ffmpegVersion, target.zigTarget, patchHash}, configureArgs...), "\n") + "\n"

	if existing, err := os.ReadFile(filepath.Join(installDir, ".stamp")); !forceRebuild && err == nil && string(existing) == stamp {
		log.Print("reusing cached FFmpeg static libraries for ", target.name)
	} else {
		err = buildFFmpegStatic(target, zigPath, configureArgs, buildDir, shimDir, installDir, stamp)
		if err != nil {
			return err
		}
	}

	outputDir := filepath.Join(nativeOutputRoot, "runtimes", target.rid, "native")
	err = os.MkdirAll(outputDir, 0o755)
	if err != nil {
		return err
	}
	tmpDir := filepath.Join(buildDir, "tmp")
	err = os.MkdirAll(tmpDir, 0o755)
	if err != nil {
		return err
	}

	linkFlags := append([]string{
		"cc",
		"-target", target.zigTarget,
		"-fno-sanitize=undefined",
		"-std=c17",
		"-s",
		"-shared",
		"-Wl,--gc-sections",
	}, strings.Fields(extraCompilerFlags)...)
	linkDLL := func(name, source string, inputs ...string) error {
		outputDLL := filepath.Join(outputDir, name+".dll")
		log.Print("linking ", outputDLL)
		args := append(linkFlags, "-o", outputDLL, source)
		linkCmd := exec.Command(zigPath, append(args, inputs...)...)
		linkCmd.Env = withTempEnv(tmpDir)
		err := runCommand(linkCmd)
		if err != nil {
			return E.Cause(err, "link ", outputDLL)
		}
		base := filepath.Join(outputDir, strings.TrimSuffix(filepath.Base(source), ".c"))
		_ = os.Remove(base + ".lib")
		_ = os.Remove(base + ".pdb")
		return nil
	}
	err = linkDLL("screensharing_av", filepath.Join(avSourceDir, "screensharing_av.c"),
		"-I"+filepath.Join(installDir, "include"),
		"-I"+avSourceDir,
		filepath.Join(installDir, "lib", "libavcodec.a"),
		filepath.Join(installDir, "lib", "libavutil.a"),
		"-lbcrypt",
		"-lm",
	)
	if err != nil {
		return err
	}
	return linkDLL("OpenScreenSharing_wer", filepath.Join(nativeSourceDir, "wer", "wer.c"), "-ldbghelp", "-lpsapi")
}

func ffmpegConfigureArgs(target targetSpec, ffmpegSourceDir string, shimDir string, installDir string) []string {
	ccShim := filepath.Join(shimDir, "cc")
	args := []string{
		filepath.Join(ffmpegSourceDir, "configure"),
		"--prefix=" + installDir,
		"--enable-cross-compile",
		"--target-os=mingw32",
		"--arch=" + target.ffmpegArch,
		"--cc=" + ccShim,
		"--cxx=" + filepath.Join(shimDir, "cxx"),
		"--as=" + ccShim,
		"--ld=" + ccShim,
		"--ar=" + filepath.Join(shimDir, "ar"),
		"--ranlib=" + filepath.Join(shimDir, "ranlib"),
		"--pkg-config=false",
		"--disable-autodetect",
		"--enable-static",
		"--disable-shared",
		"--disable-everything",
		"--disable-programs",
		"--disable-doc",
		"--disable-htmlpages",
		"--disable-manpages",
		"--disable-podpages",
		"--disable-txtpages",
		"--disable-avdevice",
		"--disable-avformat",
		"--disable-avfilter",
		"--disable-swscale",
		"--disable-swresample",
		"--disable-postproc",
		"--disable-network",
		"--disable-stripping",
		"--enable-w32threads",
		"--disable-pthreads",
		"--enable-d3d11va",
		"--enable-decoder=hevc,h264,aac",
		"--enable-hwaccel=hevc_d3d11va,hevc_d3d11va2,h264_d3d11va,h264_d3d11va2",
		"--extra-cflags=" + extraCompilerFlags,
	}
	if target.name == "arm64" {
		return append(args, "--enable-asm", "--enable-neon")
	}
	return args
}

func buildFFmpegStatic(
	target targetSpec,
	zigPath string,
	configureArgs []string,
	buildDir string,
	shimDir string,
	installDir string,
	stamp string,
) error {
	_ = os.RemoveAll(buildDir)
	_ = os.RemoveAll(installDir)
	tmpDir := filepath.Join(buildDir, "tmp")
	for _, dir := range []string{buildDir, shimDir, tmpDir, installDir} {
		err := os.MkdirAll(dir, 0o755)
		if err != nil {
			return err
		}
	}

	quotedZig := "'" + strings.ReplaceAll(zigPath, "'", "'\\''") + "'"
	compilerShim := func(mode string) string {
		return "#!/bin/sh\n" +
			"for arg do\n" +
			"  shift\n" +
			"  case \"$arg\" in\n" +
			"    -Wl,--pic-executable*) ;;\n" +
			"    *) set -- \"$@\" \"$arg\" ;;\n" +
			"  esac\n" +
			"done\n" +
			"exec " + quotedZig + " " + mode + " -target " + target.zigTarget + " -fno-sanitize=undefined \"$@\"\n"
	}
	for name, content := range map[string]string{
		"cc":     compilerShim("cc"),
		"cxx":    compilerShim("c++"),
		"ar":     "#!/bin/sh\nexec " + quotedZig + " ar \"$@\"\n",
		"ranlib": "#!/bin/sh\nexec " + quotedZig + " ranlib \"$@\"\n",
	} {
		err := os.WriteFile(filepath.Join(shimDir, name), []byte(content), 0o755)
		if err != nil {
			return err
		}
	}

	env := withTempEnv(tmpDir)
	log.Print("configuring FFmpeg ", ffmpegVersion, " for ", target.name)
	configureCmd := exec.Command("/bin/sh", configureArgs...)
	configureCmd.Dir = buildDir
	configureCmd.Env = env
	err := runCommand(configureCmd)
	if err != nil {
		return E.Cause(err, "configure FFmpeg")
	}

	jobs := strconv.Itoa(max(1, runtime.NumCPU()))
	log.Print("building FFmpeg static libraries for ", target.name, " (-j", jobs, ")")
	makeBuild := exec.Command("make", "-j"+jobs)
	makeBuild.Dir = buildDir
	makeBuild.Env = env
	err = runCommand(makeBuild)
	if err != nil {
		return E.Cause(err, "compile FFmpeg")
	}

	makeInstall := exec.Command("make", "install")
	makeInstall.Dir = buildDir
	makeInstall.Env = env
	err = runCommand(makeInstall)
	if err != nil {
		return E.Cause(err, "install FFmpeg")
	}
	return os.WriteFile(filepath.Join(installDir, ".stamp"), []byte(stamp), 0o644)
}

func fileSHA256(path string) (string, error) {
	file, err := os.Open(path)
	if err != nil {
		return "", err
	}
	defer file.Close()
	hasher := sha256.New()
	_, err = io.Copy(hasher, file)
	if err != nil {
		return "", err
	}
	return hex.EncodeToString(hasher.Sum(nil)), nil
}

func withTempEnv(tmpDir string) []string {
	filtered := common.Filter(os.Environ(), func(entry string) bool {
		return !strings.HasPrefix(entry, "TMPDIR=") &&
			!strings.HasPrefix(entry, "TMP=") &&
			!strings.HasPrefix(entry, "TEMP=")
	})
	return append(filtered, "TMPDIR="+tmpDir, "TMP="+tmpDir, "TEMP="+tmpDir)
}

func runCommand(command *exec.Cmd) error {
	command.Stdout = os.Stdout
	command.Stderr = os.Stderr
	return command.Run()
}

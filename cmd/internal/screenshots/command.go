package screenshots

import (
	"crypto/sha256"
	"encoding/hex"
	"log"
	"os"
	"os/exec"
	"path/filepath"
	"slices"
	"strings"
	"time"

	E "github.com/sagernet/sing/common/exceptions"
)

func Output(command *exec.Cmd) ([]byte, error) {
	command.Stderr = os.Stderr
	start := time.Now()
	data, err := command.Output()
	if err != nil {
		return nil, E.Cause(err, strings.Join(command.Args, " "))
	}
	LogTime(command, start)
	return data, nil
}

func Run(command *exec.Cmd) error {
	command.Stdout = os.Stdout
	command.Stderr = os.Stderr
	start := time.Now()
	err := command.Run()
	if err != nil {
		return E.Cause(err, strings.Join(command.Args, " "))
	}
	LogTime(command, start)
	return nil
}

func LogTime(command *exec.Cmd, start time.Time) {
	log.Printf("%5.1fs %s", time.Since(start).Seconds(), strings.Join(command.Args, " "))
}

func BuildHelper(name, sdk, source string, flags ...string) (string, error) {
	sdkOutput, err := Output(exec.Command("xcrun", "--sdk", sdk, "--show-sdk-path"))
	if err != nil {
		return "", err
	}
	sdkPath := strings.TrimSpace(string(sdkOutput))
	hash := sha256.Sum256([]byte(sdkPath + "\n" + source))
	path, err := filepath.Abs(filepath.Join("build", "screenshots", name+"-"+hex.EncodeToString(hash[:8])))
	if err != nil {
		return "", err
	}
	if info, err := os.Stat(path); err == nil && info.Mode().IsRegular() && info.Mode()&0o111 != 0 {
		return path, nil
	}
	err = os.MkdirAll(filepath.Dir(path), 0o755)
	if err != nil {
		return "", err
	}
	temporary, err := os.CreateTemp(filepath.Dir(path), "."+name+"-*")
	if err != nil {
		return "", err
	}
	err = temporary.Close()
	if err != nil {
		return "", err
	}
	defer os.Remove(temporary.Name())
	command := exec.Command("xcrun", slices.Concat([]string{"--sdk", sdk, "clang", "-isysroot", sdkPath, "-fobjc-arc"}, flags, []string{"-x", "objective-c", "-", "-o", temporary.Name()})...)
	command.Stdin = strings.NewReader(source)
	err = Run(command)
	if err != nil {
		return "", E.Cause(err, "build the ", name, " helper")
	}
	err = os.Chmod(temporary.Name(), 0o755)
	if err != nil {
		return "", err
	}
	err = os.Rename(temporary.Name(), path)
	if err != nil {
		return "", err
	}
	return path, nil
}

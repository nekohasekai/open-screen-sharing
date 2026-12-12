package libsharing

import (
	"archive/zip"
	"encoding/json"
	"io"
	"os"
	"path/filepath"
	"runtime"
	"runtime/debug"
	"slices"
	"strconv"
	"strings"
	"time"

	E "github.com/sagernet/sing/common/exceptions"
)

const (
	crashReportLimit      = 10
	crashReportTimeLayout = "2006-01-02T15-04-05.000Z"
	crashMetadataFile     = "metadata.json"
)

var (
	crashReportsRoot string
	crashAttachments = []string{"managed.log", "jvm.log", "go.log", "native.log", "native.dmp", "native.plcrash", "native.pb"}
)

type crashMetadata struct {
	AppVersion    string    `json:"appVersion,omitempty"`
	SystemVersion string    `json:"systemVersion,omitempty"`
	OS            string    `json:"os,omitempty"`
	Arch          string    `json:"arch,omitempty"`
	GoVersion     string    `json:"goVersion,omitempty"`
	StartedAt     time.Time `json:"startedAt,omitzero"`
	CrashedAt     time.Time `json:"crashedAt,omitzero"`
}

func (m crashMetadata) save(directory string) error {
	data, err := json.MarshalIndent(m, "", "  ")
	if err != nil {
		return err
	}
	return os.WriteFile(filepath.Join(directory, crashMetadataFile), data, 0o600)
}

func StartCrashReports(root, appVersion, systemVersion string, previousCrashTimeMillis int64) error {
	if runtime.GOOS == "windows" {
		debug.SetTraceback("wer")
	} else {
		debug.SetTraceback("all")
	}
	crashReportsRoot = root
	pending := filepath.Join(root, "pending")
	err := archivePendingCrash(pending, previousCrashTimeMillis)
	if err != nil {
		return E.Cause(err, "libsharing: archive crash report")
	}
	err = os.MkdirAll(pending, 0o700)
	if err != nil {
		return E.Cause(err, "libsharing: create pending crash report")
	}
	metadata := crashMetadata{
		AppVersion:    appVersion,
		SystemVersion: systemVersion,
		OS:            runtime.GOOS,
		Arch:          runtime.GOARCH,
		GoVersion:     runtime.Version(),
		StartedAt:     time.Now().UTC(),
	}
	file, err := os.OpenFile(filepath.Join(pending, "go.log"), os.O_CREATE|os.O_WRONLY|os.O_APPEND, 0o600)
	if err != nil {
		return E.Cause(err, "libsharing: open crash output")
	}
	err = debug.SetCrashOutput(file, debug.CrashOptions{})
	_ = file.Close()
	if err != nil {
		return E.Cause(err, "libsharing: set crash output")
	}
	err = metadata.save(pending)
	if err != nil {
		return E.Cause(err, "libsharing: save crash metadata")
	}
	return nil
}

func crashAttachment(directory, name string) os.FileInfo {
	info, err := os.Lstat(filepath.Join(directory, name))
	if err != nil || !info.Mode().IsRegular() || info.Size() == 0 {
		return nil
	}
	return info
}

func archivePendingCrash(pending string, previousCrashTimeMillis int64) error {
	var crashedAt time.Time
	for _, name := range crashAttachments {
		info := crashAttachment(pending, name)
		if info != nil && info.ModTime().After(crashedAt) {
			crashedAt = info.ModTime().UTC()
		}
	}
	if crashedAt.IsZero() {
		return nil
	}
	if previousCrashTimeMillis > 0 {
		crashedAt = time.UnixMilli(previousCrashTimeMillis).UTC()
	}
	var metadata crashMetadata
	data, err := os.ReadFile(filepath.Join(pending, crashMetadataFile))
	if err == nil {
		_ = json.Unmarshal(data, &metadata)
	}
	metadata.CrashedAt = crashedAt
	err = metadata.save(pending)
	if err != nil {
		return err
	}
	base := filepath.Join(crashReportsRoot, crashedAt.Format(crashReportTimeLayout))
	destination := base
	for suffix := 1; ; suffix++ {
		_, err = os.Lstat(destination)
		if os.IsNotExist(err) {
			break
		}
		if err != nil {
			return err
		}
		destination = base + "-" + strconv.Itoa(suffix)
	}
	err = os.Rename(pending, destination)
	if err != nil {
		return err
	}
	if list, err := ListCrashReports(); err == nil && len(list.reports) > crashReportLimit {
		for _, report := range list.reports[crashReportLimit:] {
			_ = report.Delete()
		}
	}
	return nil
}

type CrashReport struct {
	Name      string
	CrashedAt int64
	IsRead    bool
	HasDump   bool

	directory string
	files     []string
}

type CrashReportList struct {
	reports []*CrashReport
}

func (l *CrashReportList) Len() int32 {
	return int32(len(l.reports))
}

func (l *CrashReportList) Get(index int32) *CrashReport {
	return l.reports[index]
}

func ListCrashReports() (*CrashReportList, error) {
	list := new(CrashReportList)
	if crashReportsRoot == "" {
		return list, nil
	}
	entries, err := os.ReadDir(crashReportsRoot)
	if os.IsNotExist(err) {
		return list, nil
	}
	if err != nil {
		return nil, E.Cause(err, "libsharing: list crash reports")
	}
	slices.Reverse(entries)
	for _, entry := range entries {
		name := entry.Name()
		if !entry.IsDir() || len(name) < len(crashReportTimeLayout) {
			continue
		}
		crashedAt, err := time.Parse(crashReportTimeLayout, name[:len(crashReportTimeLayout)])
		if err != nil {
			continue
		}
		directory := filepath.Join(crashReportsRoot, name)
		if crashAttachment(directory, crashMetadataFile) == nil {
			continue
		}
		_, err = os.Stat(filepath.Join(directory, ".read"))
		report := &CrashReport{
			Name:      name,
			CrashedAt: crashedAt.UnixMilli(),
			IsRead:    err == nil,
			directory: directory,
			files:     []string{crashMetadataFile},
		}
		for _, file := range crashAttachments {
			if crashAttachment(directory, file) != nil {
				report.files = append(report.files, file)
			}
		}
		report.HasDump = slices.Contains(report.files, "native.dmp")
		list.reports = append(list.reports, report)
	}
	return list, nil
}

func DeleteAllCrashReports() error {
	list, err := ListCrashReports()
	if err != nil {
		return err
	}
	for _, report := range list.reports {
		err = E.Errors(err, report.Delete())
	}
	return err
}

func (r *CrashReport) MarkRead() error {
	err := os.WriteFile(filepath.Join(r.directory, ".read"), nil, 0o600)
	if err != nil {
		return E.Cause(err, "libsharing: mark crash report read")
	}
	r.IsRead = true
	return nil
}

func (r *CrashReport) Delete() error {
	return os.RemoveAll(r.directory)
}

func (r *CrashReport) FileCount() int32 {
	return int32(len(r.files))
}

func (r *CrashReport) FileName(index int32) string {
	return r.files[index]
}

func (r *CrashReport) FileIsBinary(index int32) bool {
	name := r.files[index]
	return name != crashMetadataFile && !strings.HasSuffix(name, ".log")
}

func (r *CrashReport) ReadText(index int32) (string, error) {
	if r.FileIsBinary(index) {
		return "", E.New("libsharing: binary crash report file")
	}
	data, err := os.ReadFile(filepath.Join(r.directory, r.files[index]))
	if err != nil {
		return "", E.Cause(err, "libsharing: read crash report")
	}
	return strings.ToValidUTF8(string(data), "\uFFFD"), nil
}

func (r *CrashReport) Export(path string) error {
	file, err := os.OpenFile(path, os.O_WRONLY|os.O_CREATE|os.O_TRUNC, 0o600)
	if err != nil {
		return E.Cause(err, "libsharing: create crash archive")
	}
	writer := zip.NewWriter(file)
	for _, name := range r.files {
		var output io.Writer
		output, err = writer.Create(r.Name + "/" + name)
		if err != nil {
			break
		}
		var source *os.File
		source, err = os.Open(filepath.Join(r.directory, name))
		if err != nil {
			break
		}
		_, err = io.Copy(output, source)
		_ = source.Close()
		if err != nil {
			break
		}
	}
	err = E.Errors(err, writer.Close(), file.Close())
	if err != nil {
		_ = os.Remove(path)
		return E.Cause(err, "libsharing: export crash report")
	}
	return nil
}

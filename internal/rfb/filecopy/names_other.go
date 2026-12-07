//go:build !windows

package filecopy

var errSymlinkPrivilege error

func localNames(path string) string {
	return path
}

func remoteNames(path string) string {
	return path
}

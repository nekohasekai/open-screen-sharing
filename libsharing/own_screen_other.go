//go:build ios || (!darwin && !windows)

package libsharing

func ownScreenPort() int32 {
	return 0
}

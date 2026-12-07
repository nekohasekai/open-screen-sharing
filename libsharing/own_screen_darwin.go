//go:build !ios

package libsharing

import (
	"os"

	"howett.net/plist"
)

// launchd keeps the enabled state of system daemons in this world-readable override file;
// com.apple.screensharing defaults to disabled and is listed as false once Screen Sharing
// is turned on (observed on Mac16,8, macOS 27.2 26B5101f).
func ownScreenPort() int32 {
	content, err := os.ReadFile("/private/var/db/com.apple.xpc.launchd/disabled.plist")
	if err != nil {
		return defaultRFBPort
	}
	var disabled map[string]bool
	_, err = plist.Unmarshal(content, &disabled)
	if err != nil {
		return defaultRFBPort
	}
	value, overridden := disabled["com.apple.screensharing"]
	if !overridden || value {
		return 0
	}
	return defaultRFBPort
}

package libsharing

import (
	"golang.org/x/sys/windows/registry"
)

func ownScreenPort() int32 {
	for _, path := range []string{`SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services`, `SYSTEM\CurrentControlSet\Control\Terminal Server`} {
		denied, err := localMachineInteger(path, "fDenyTSConnections")
		if err == nil {
			if denied != 0 {
				return 0
			}
			break
		}
	}
	port, err := localMachineInteger(`SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp`, "PortNumber")
	if err != nil {
		return defaultRDPPort
	}
	return int32(port)
}

func localMachineInteger(path string, name string) (uint64, error) {
	key, err := registry.OpenKey(registry.LOCAL_MACHINE, path, registry.QUERY_VALUE)
	if err != nil {
		return 0, err
	}
	defer key.Close()
	value, _, err := key.GetIntegerValue(name)
	return value, err
}

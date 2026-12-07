package filecopy

import (
	"strings"
	"syscall"
	"unicode/utf8"
)

var errSymlinkPrivilege error = syscall.ERROR_PRIVILEGE_NOT_HELD

// The SMB client of macOS and the Samba catia module store each character Windows rejects in a
// name, and a trailing space or period, as a Services for Macintosh private-use character.
const sfmCharacters = `"*:<>?\|`

func localNames(path string) string {
	names := strings.Split(path, "/")
	for index, name := range names {
		if name == "" || name == "." || name == ".." {
			continue
		}
		runes := []rune(name)
		for runeIndex, r := range runes {
			if r < 0x20 {
				runes[runeIndex] = 0xF000 + r
			} else if position := strings.IndexRune(sfmCharacters, r); position >= 0 {
				runes[runeIndex] = 0xF020 + rune(position)
			}
		}
		switch runes[len(runes)-1] {
		case ' ':
			runes[len(runes)-1] = 0xF028
		case '.':
			runes[len(runes)-1] = 0xF029
		}
		name = string(runes)
		stem, _, _ := strings.Cut(name, ".")
		if reservedName(stem) {
			name = stem + "_" + name[len(stem):]
		}
		names[index] = name
	}
	return strings.Join(names, "/")
}

func reservedName(stem string) bool {
	upper := strings.ToUpper(stem)
	switch upper {
	case "CON", "PRN", "AUX", "NUL":
		return true
	}
	if len(upper) < 4 || upper[:3] != "COM" && upper[:3] != "LPT" {
		return false
	}
	return utf8.RuneCountInString(upper[3:]) == 1 && strings.Contains("0123456789¹²³", upper[3:])
}

func remoteNames(path string) string {
	return strings.Map(func(r rune) rune {
		switch {
		case r > 0xF000 && r < 0xF020:
			return r - 0xF000
		case r >= 0xF020 && r < 0xF028:
			return rune(sfmCharacters[r-0xF020])
		case r == 0xF028:
			return ' '
		case r == 0xF029:
			return '.'
		default:
			return r
		}
	}, path)
}

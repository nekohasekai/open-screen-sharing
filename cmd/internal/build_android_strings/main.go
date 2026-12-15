package main

import (
	"encoding/xml"
	"io"
	"log"
	"os"
	"path/filepath"
	"strconv"
	"strings"

	"github.com/nekohasekai/open-screen-sharing/cmd/internal/xcstrings"
)

const (
	resourcesPath = "OpenScreenSharingAndroid/src/main/res"
	outputName    = "strings_translated.xml"
)

var catalogPaths = []string{
	"OpenScreenSharing/Resources/Localizable.xcstrings",
	"OpenScreenSharing/Resources/InfoPlist.xcstrings",
	"OpenScreenSharingAndroid/Localizable.xcstrings",
}

var catalogKeys = map[string]string{
	"app_name":        "CFBundleDisplayName",
	"clear_key":       "Clear Key",
	"delete_key":      "Delete Key",
	"model_edit_menu": "Edit Menu",
}

type baseString struct {
	name string
	text string
}

func main() {
	catalog, err := xcstrings.Load(catalogPaths...)
	if err != nil {
		log.Fatal(err)
	}
	base := loadBaseStrings()
	for _, language := range catalog.Languages {
		var output strings.Builder
		output.WriteString("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<resources>\n")
		count := 0
		for _, item := range base {
			key, found := catalogKeys[item.name]
			if !found {
				key, found = catalog.Find(item.text)
				if !found {
					continue
				}
			}
			translated, found := catalog.Translation(key, language)
			if !found {
				continue
			}
			output.WriteString("    <string name=\"")
			output.WriteString(item.name)
			output.WriteString("\">")
			output.WriteString(escape(androidFormat(translated, strings.Contains(item.text, "$"))))
			output.WriteString("</string>\n")
			count++
		}
		output.WriteString("</resources>\n")
		directory := filepath.Join(resourcesPath, "values-"+qualifier(language))
		err = os.MkdirAll(directory, 0o755)
		if err != nil {
			log.Fatal(err)
		}
		err = os.WriteFile(filepath.Join(directory, outputName), []byte(output.String()), 0o644)
		if err != nil {
			log.Fatal(err)
		}
		log.Print(language, ": ", count, "/", len(base))
	}
}

func loadBaseStrings() []baseString {
	paths, err := filepath.Glob(filepath.Join(resourcesPath, "values", "strings*.xml"))
	if err != nil {
		log.Fatal(err)
	}
	var loaded []baseString
	for _, path := range paths {
		file, err := os.Open(path)
		if err != nil {
			log.Fatal(err)
		}
		decoder := xml.NewDecoder(file)
		for {
			token, err := decoder.Token()
			if err == io.EOF {
				break
			}
			if err != nil {
				log.Fatal(path, ": ", err)
			}
			start, isStart := token.(xml.StartElement)
			if !isStart || start.Name.Local != "string" {
				continue
			}
			var element struct {
				Name         string `xml:"name,attr"`
				Translatable string `xml:"translatable,attr"`
				Text         string `xml:",chardata"`
			}
			err = decoder.DecodeElement(&element, &start)
			if err != nil {
				log.Fatal(path, ": ", err)
			}
			if element.Translatable == "false" {
				continue
			}
			loaded = append(loaded, baseString{name: element.Name, text: unescape(element.Text)})
		}
		file.Close()
	}
	return loaded
}

func androidFormat(text string, positional bool) string {
	return xcstrings.ReplaceSpecifiers(text, func(specifier xcstrings.Specifier) string {
		verb := "s"
		switch specifier.Verb {
		case "lld", "ld", "d":
			verb = "d"
		case "f":
			return specifier.Text
		}
		if !positional {
			return "%" + verb
		}
		return "%" + strconv.Itoa(specifier.Index+1) + "$" + verb
	})
}

func unescape(text string) string {
	var output strings.Builder
	text = strings.TrimSpace(text)
	if len(text) >= 2 && text[0] == '"' && text[len(text)-1] == '"' {
		text = text[1 : len(text)-1]
	}
	for index := 0; index < len(text); index++ {
		if text[index] != '\\' || index+1 == len(text) {
			output.WriteByte(text[index])
			continue
		}
		index++
		switch text[index] {
		case 'n':
			output.WriteByte('\n')
		case 't':
			output.WriteByte('\t')
		default:
			output.WriteByte(text[index])
		}
	}
	return output.String()
}

func escape(text string) string {
	replacer := strings.NewReplacer(
		"&", "&amp;",
		"<", "&lt;",
		">", "&gt;",
		"\\", "\\\\",
		"'", "\\'",
		"\"", "\\\"",
		"\n", "\\n",
	)
	escaped := replacer.Replace(text)
	if strings.HasPrefix(escaped, "@") || strings.HasPrefix(escaped, "?") {
		escaped = "\\" + escaped
	}
	return escaped
}

func qualifier(language string) string {
	parts := strings.Split(language, "-")
	switch {
	case len(parts) == 1:
		return parts[0]
	case len(parts) == 2 && len(parts[1]) == 2:
		return parts[0] + "-r" + parts[1]
	default:
		return "b+" + strings.Join(parts, "+")
	}
}

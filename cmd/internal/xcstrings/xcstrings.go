package xcstrings

import (
	"encoding/json"
	"maps"
	"os"
	"regexp"
	"slices"
	"strconv"
	"strings"

	E "github.com/sagernet/sing/common/exceptions"
)

var specifierPattern = regexp.MustCompile(`%(?:(\d+)\$)?(?:\.(\d+))?(@|lld|ld|d|f|s)`)

type Catalog struct {
	SourceLanguage string
	Languages      []string
	sources        map[string]string
	translations   map[string]map[string]string
	exactKeys      map[string]string
	foldedKeys     map[string]string
}

type Specifier struct {
	Text      string
	Index     int
	Precision string
	Verb      string
}

func Load(paths ...string) (*Catalog, error) {
	catalog := &Catalog{
		sources:      make(map[string]string),
		translations: make(map[string]map[string]string),
		exactKeys:    make(map[string]string),
		foldedKeys:   make(map[string]string),
	}
	languages := make(map[string]bool)
	for _, path := range paths {
		content, err := os.ReadFile(path)
		if err != nil {
			return nil, err
		}
		var file struct {
			SourceLanguage string `json:"sourceLanguage"`
			Strings        map[string]struct {
				Localizations map[string]struct {
					StringUnit struct {
						State string `json:"state"`
						Value string `json:"value"`
					} `json:"stringUnit"`
				} `json:"localizations"`
			} `json:"strings"`
		}
		err = json.Unmarshal(content, &file)
		if err != nil {
			return nil, E.Cause(err, "decode ", path)
		}
		if catalog.SourceLanguage == "" {
			catalog.SourceLanguage = file.SourceLanguage
		} else if file.SourceLanguage != catalog.SourceLanguage {
			return nil, E.New(path, ": source language ", file.SourceLanguage, " differs from ", catalog.SourceLanguage)
		}
		for _, key := range slices.Sorted(maps.Keys(file.Strings)) {
			localizations := file.Strings[key].Localizations
			source := key
			if english := localizations[file.SourceLanguage].StringUnit.Value; english != "" {
				source = english
			}
			catalog.sources[key] = source
			canonical := canonicalize(source)
			if _, found := catalog.exactKeys[canonical]; !found || source == key {
				catalog.exactKeys[canonical] = key
			}
			folded := strings.ToLower(canonical)
			if _, found := catalog.foldedKeys[folded]; !found || source == key {
				catalog.foldedKeys[folded] = key
			}
			if catalog.translations[key] == nil {
				catalog.translations[key] = make(map[string]string)
			}
			for language, localization := range localizations {
				if language == file.SourceLanguage || localization.StringUnit.State != "translated" {
					continue
				}
				languages[language] = true
				catalog.translations[key][language] = localization.StringUnit.Value
			}
		}
	}
	catalog.Languages = slices.Sorted(maps.Keys(languages))
	return catalog, nil
}

func (c *Catalog) Source(key string) (string, bool) {
	source, found := c.sources[key]
	return source, found
}

func (c *Catalog) Translation(key string, language string) (string, bool) {
	translated, found := c.translations[key][language]
	return translated, found
}

func (c *Catalog) Find(text string) (string, bool) {
	canonical := canonicalize(text)
	if key, found := c.exactKeys[canonical]; found {
		return key, true
	}
	key, found := c.foldedKeys[strings.ToLower(canonical)]
	return key, found
}

func ReplaceSpecifiers(text string, replace func(Specifier) string) string {
	var output strings.Builder
	last := 0
	next := 0
	for _, match := range specifierPattern.FindAllStringSubmatchIndex(text, -1) {
		specifier := Specifier{Text: text[match[0]:match[1]], Index: next, Verb: text[match[6]:match[7]]}
		if match[2] >= 0 {
			position, _ := strconv.Atoi(text[match[2]:match[3]])
			specifier.Index = position - 1
		} else {
			next++
		}
		if match[4] >= 0 {
			specifier.Precision = text[match[4]:match[5]]
		}
		output.WriteString(text[last:match[0]])
		output.WriteString(replace(specifier))
		last = match[1]
	}
	output.WriteString(text[last:])
	return output.String()
}

func canonicalize(text string) string {
	return ReplaceSpecifiers(text, func(specifier Specifier) string {
		return "{" + strconv.Itoa(specifier.Index) + "}"
	})
}

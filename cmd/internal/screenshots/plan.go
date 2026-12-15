package screenshots

import (
	"maps"
	"slices"
	"strings"

	"github.com/sagernet/sing/common"
	E "github.com/sagernet/sing/common/exceptions"
)

var storeLocales = []string{
	"ar-SA", "bn-BD", "ca", "cs", "da", "de-DE", "el", "en-AU", "en-CA", "en-GB", "en-US", "es-ES", "es-MX", "fi", "fr-CA", "fr-FR", "gu-IN", "he", "hi",
	"hr", "hu", "id", "it", "ja", "kn-IN", "ko", "ml-IN", "mr-IN", "ms", "nl-NL", "no", "or-IN", "pa-IN", "pl", "pt-BR",
	"pt-PT", "ro", "ru", "sk", "sl-SI", "sv", "ta-IN", "te-IN", "th", "tr", "uk", "ur-PK", "vi", "zh-Hans", "zh-Hant",
}

var localeLanguages = map[string]string{
	"es-MX": "es-419",
	"no":    "nb",
}

type Page struct {
	Name      string
	Localized bool
}

type Language struct {
	Name    string
	Locales []string
}

type Shot struct {
	Page     Page
	Language string
	Locales  []string
}

func SelectLanguages(source string, languages []string, languageNames string, localeNames string) ([]Language, error) {
	if languageNames != "" && localeNames != "" {
		return nil, E.New("use either -languages or -locales")
	}
	destinations := make(map[string][]string)
	storeLanguages := make(map[string]string)
	for _, locale := range storeLocales {
		language := localeLanguages[locale]
		if language == "" {
			language = locale
		}
		if !slices.Contains(languages, language) {
			language, _, _ = strings.Cut(language, "-")
		}
		if slices.Contains(languages, language) {
			storeLanguages[locale] = language
			destinations[language] = append(destinations[language], locale)
		}
	}
	for _, language := range languages {
		if len(destinations[language]) == 0 {
			destinations[language] = []string{language}
		}
	}
	if localeNames != "" {
		clear(destinations)
		for _, locale := range common.Uniq(strings.Split(localeNames, ",")) {
			if !slices.Contains(storeLocales, locale) {
				return nil, E.New("unknown store locale: ", locale)
			}
			language := storeLanguages[locale]
			if language == "" {
				return nil, E.New("the app has no language for ", locale)
			}
			destinations[language] = append(destinations[language], locale)
		}
		languages = slices.Sorted(maps.Keys(destinations))
	} else if languageNames != "" {
		languages = common.Uniq(strings.Split(languageNames, ","))
		for _, language := range languages {
			if _, exists := destinations[language]; !exists {
				return nil, E.New("unknown app language: ", language)
			}
		}
	}
	if index := slices.Index(languages, source); index > 0 {
		languages = slices.Insert(slices.Delete(languages, index, index+1), 0, source)
	}
	return common.Map(languages, func(language string) Language {
		return Language{language, destinations[language]}
	}), nil
}

func PlanShots(pages []Page, languages []Language) []Shot {
	var shots []Shot
	for _, page := range pages {
		if page.Localized {
			for _, language := range languages {
				shots = append(shots, Shot{page, language.Name, language.Locales})
			}
		} else {
			shots = append(shots, Shot{page, languages[0].Name, common.FlatMap(languages, func(language Language) []string {
				return language.Locales
			})})
		}
	}
	return shots
}

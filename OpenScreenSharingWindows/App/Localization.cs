using System.Globalization;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;
using Windows.Globalization;
using Windows.System.UserProfile;

namespace Io.Nekohasekai.ScreenSharing.App;

public static class L
{
    private static string[]? _table;

    internal static void Activate(string language) => _table = Table(language);

    public static string Tr(string text) => Lookup(_table, text) ?? text;

    public static string Tr(string text, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Tr(text), args);

    public static string TrDefault(string key, string text) => Lookup(_table, key) ?? text;

    public static string ForLanguage(string language, string text) => Lookup(Table(language), text) ?? text;

    private static string[]? Table(string language) =>
        language == LocalizedStrings.SourceLanguage ? null : LocalizedStrings.Table(language).Split('\0');

    private static string? Lookup(string[]? table, string key)
    {
        if (table is null)
        {
            return null;
        }
        var index = LocalizedStrings.IndexOf(key);
        return index >= 0 && table[index].Length > 0 ? table[index] : null;
    }
}

public static class AppLanguage
{
    private const string PreferenceKey = "appLanguage";

    private static readonly Lazy<(string Code, string Name)[]> SortedAvailable = new(() =>
        LocalizedStrings.Languages
            .Select(code => (Code: code, Name: NativeName(code)))
            .OrderBy(language => language.Name, Comparer<string>.Create(Formatting.CompareNatural))
            .ToArray());

    public static string? Selected { get; private set; }

    public static string Effective { get; private set; } = LocalizedStrings.SourceLanguage;

    public static IReadOnlyList<(string Code, string Name)> Available => SortedAvailable.Value;

    public static FlowDirection FlowDirection =>
        CultureInfo.GetCultureInfo(Effective).TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    internal static void Initialize()
    {
        Selected = Supported(PreferenceStore.Shared.Value(PreferenceKey, ModelJsonContext.Default.String));
        Effective = Resolve(Selected);
        var culture = CultureInfo.GetCultureInfo(Effective);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        L.Activate(Effective);
        _ = Task.Run(() => SortedAvailable.Value);
    }

    public static void Select(string? code)
    {
        Selected = Supported(code);
        if (Selected is null)
        {
            PreferenceStore.Shared.Remove(PreferenceKey);
        }
        else
        {
            PreferenceStore.Shared.Set(PreferenceKey, Selected, ModelJsonContext.Default.String);
        }
    }

    public static string SystemDefaultName(string? selected) => L.ForLanguage(Resolve(selected), "System Default");

    private static string Resolve(string? selected) =>
        Supported(selected)
        ?? GlobalizationPreferences.Languages.Select(Match).FirstOrDefault(code => code is not null)
        ?? LocalizedStrings.SourceLanguage;

    private static string? Supported(string? code) => code is not null && LocalizedStrings.Languages.Contains(code) ? code : null;

    private static string? Match(string preferred)
    {
        var culture = CultureInfo.GetCultureInfo(preferred);
        if (culture.TwoLetterISOLanguageName == "zh")
        {
            var name = culture.Name;
            if (name.EndsWith("-HK", StringComparison.OrdinalIgnoreCase) || name.EndsWith("-MO", StringComparison.OrdinalIgnoreCase))
            {
                return "zh-HK";
            }
            return name.Contains("Hant", StringComparison.OrdinalIgnoreCase) || name.EndsWith("-TW", StringComparison.OrdinalIgnoreCase)
                ? "zh-Hant"
                : "zh-Hans";
        }
        for (var current = culture; current.Name.Length > 0; current = current.Parent)
        {
            if (LocalizedStrings.Languages.FirstOrDefault(code => string.Equals(code, current.Name, StringComparison.OrdinalIgnoreCase)) is { } exact)
            {
                return exact;
            }
        }
        return LocalizedStrings.Languages.FirstOrDefault(code => code.StartsWith(culture.TwoLetterISOLanguageName + "-", StringComparison.OrdinalIgnoreCase));
    }

    private static string NativeName(string code)
    {
        var name = new Language(code).NativeName;
        if (name.Length == 0)
        {
            return code;
        }
        return CultureInfo.GetCultureInfo(code).TextInfo.ToUpper(name[0]) + name[1..];
    }
}

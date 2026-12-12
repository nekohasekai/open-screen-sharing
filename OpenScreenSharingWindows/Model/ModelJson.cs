using System.Text.Json;
using System.Text.Json.Serialization;

namespace Io.Nekohasekai.ScreenSharing.Model;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(bool?))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(List<Guid>))]
[JsonSerializable(typeof(List<SessionCommand>))]
[JsonSerializable(typeof(FloatingToolbarAnchor))]
[JsonSerializable(typeof(ComputerLayout))]
[JsonSerializable(typeof(ComputerLayout?))]
[JsonSerializable(typeof(CursorStyle))]
[JsonSerializable(typeof(IReadOnlyList<StoredEndpoint>))]
[JsonSerializable(typeof(List<QuickInput>))]
[JsonSerializable(typeof(Dictionary<ShortcutAction, KeyShortcut>))]
[JsonSerializable(typeof(List<KeyMapping>))]
[JsonSerializable(typeof(EventModifiers))]
[JsonSerializable(typeof(EventModifiers?))]
[JsonSerializable(typeof(List<EventModifiers>))]
[JsonSerializable(typeof(KeyCombo))]
[JsonSerializable(typeof(MappingTarget))]
public sealed partial class ModelJsonContext : JsonSerializerContext;

public sealed class CamelCaseEnumJsonConverter<TEnum>() : JsonStringEnumConverter<TEnum>(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
    where TEnum : struct, Enum;

public static class CamelCaseEnum
{
    public static string RawValue<TEnum>(this TEnum value)
        where TEnum : struct, Enum =>
        Names<TEnum>.ByValue[value];

    public static TEnum? Parse<TEnum>(string? rawValue)
        where TEnum : struct, Enum =>
        rawValue is not null && Names<TEnum>.ByName.TryGetValue(rawValue, out var value) ? value : null;

    private static class Names<TEnum>
        where TEnum : struct, Enum
    {
        public static readonly Dictionary<TEnum, string> ByValue =
            Enum.GetValues<TEnum>().ToDictionary(value => value, value => JsonNamingPolicy.CamelCase.ConvertName(value.ToString()));

        public static readonly Dictionary<string, TEnum> ByName =
            ByValue.ToDictionary(entry => entry.Value, entry => entry.Key, StringComparer.Ordinal);
    }
}

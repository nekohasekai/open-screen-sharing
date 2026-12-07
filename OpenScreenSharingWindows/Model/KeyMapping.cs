using System.Text.Json;
using System.Text.Json.Serialization;
using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Model;

[JsonConverter(typeof(CamelCaseEnumJsonConverter<MappingTarget>))]
public enum MappingTarget
{
    Apple,
    Pc,
}

public static class MappingTargetExtensions
{
    public static string Title(this MappingTarget target) =>
        target == MappingTarget.Pc
            ? L.Tr("PC Key Mappings")
            : L.Tr("Apple Key Mappings");
}

[JsonConverter(typeof(InputStepJsonConverter))]
public abstract record InputStep
{
    private InputStep()
    {
    }

    public sealed record TextStep(string Text) : InputStep;

    public sealed record KeyStep(KeyCombo Combo, MappingTarget Target) : InputStep;

    public string DisplayName(MappingTarget target) =>
        this switch
        {
            KeyStep key => key.Combo.DisplayName(target),
            TextStep text => "“" + text.Text
                .Replace("\r\n", "↩", StringComparison.Ordinal)
                .Replace('\n', '↩')
                .Replace('\r', '↩')
                .Replace('\t', '⇥') + "”",
            _ => "",
        };
}

public sealed class InputStepJsonConverter : JsonConverter<InputStep>
{
    public override InputStep Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.TryGetProperty("text", out var text))
        {
            return new InputStep.TextStep(text.GetString()!);
        }
        return new InputStep.KeyStep(
            root.GetProperty("key").Deserialize(ModelJsonContext.Default.KeyCombo)!,
            root.GetProperty("target").Deserialize(ModelJsonContext.Default.MappingTarget));
    }

    public override void Write(Utf8JsonWriter writer, InputStep value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        switch (value)
        {
            case InputStep.TextStep textStep:
                writer.WriteString("text", textStep.Text);
                break;
            case InputStep.KeyStep keyStep:
                writer.WritePropertyName("key");
                JsonSerializer.Serialize(writer, keyStep.Combo, ModelJsonContext.Default.KeyCombo);
                writer.WritePropertyName("target");
                JsonSerializer.Serialize(writer, keyStep.Target, ModelJsonContext.Default.MappingTarget);
                break;
        }
        writer.WriteEndObject();
    }
}

public sealed record KeyMapping(Guid Id, KeyShortcut Trigger, IReadOnlyList<InputStep> Steps)
{
    public string DisplayName(MappingTarget target) =>
        string.Join(" ", Steps.Select(step => step.DisplayName(target)));

    public bool Equals(KeyMapping? other) =>
        other is not null &&
        Id == other.Id &&
        Trigger == other.Trigger &&
        Steps.SequenceEqual(other.Steps);

    public override int GetHashCode() => HashCode.Combine(Id, Trigger, Steps.Count);
}

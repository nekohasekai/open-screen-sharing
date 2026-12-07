using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Model;

[JsonConverter(typeof(CursorStyleJsonConverter))]
public abstract record CursorStyle
{
    private CursorStyle()
    {
    }

    public sealed record SystemCursor : CursorStyle;

    public sealed record RemoteCursor : CursorStyle;

    public sealed record ThemeCursor(string Id) : CursorStyle;

    public static CursorStyle System { get; } = new SystemCursor();

    public static CursorStyle Remote { get; } = new RemoteCursor();
}

public sealed class CursorStyleJsonConverter : JsonConverter<CursorStyle>
{
    private const string ThemePrefix = "theme:";

    public override CursorStyle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetString() switch
        {
            "system" => CursorStyle.System,
            "remote" => CursorStyle.Remote,
            { } text when text.StartsWith(ThemePrefix, StringComparison.Ordinal) => new CursorStyle.ThemeCursor(text[ThemePrefix.Length..]),
            var text => throw new JsonException($"Invalid cursor style: {text}"),
        };

    public override void Write(Utf8JsonWriter writer, CursorStyle value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            CursorStyle.RemoteCursor => "remote",
            CursorStyle.ThemeCursor theme => ThemePrefix + theme.Id,
            _ => "system",
        });
}

[JsonConverter(typeof(CamelCaseEnumJsonConverter<ComputerLayout>))]
public enum ComputerLayout
{
    Grid,
    List,
}

public sealed class AppSettings : INotifyPropertyChanged
{
    public static AppSettings Shared { get; } = new();

    private const string ShowsDebugInfoKey = "showsDebugInfo";
    private const string CursorStyleKey = "cursorStyle";
    private const string ComputerLayoutKey = "computerLayout";
    private const string ComputerOrderKey = "computerOrder";
    private const string FloatingToolbarAnchorKey = "floatingToolbarAnchor";

    private bool _showsDebugInfo;
    private CursorStyle _cursorStyle;
    private ComputerLayout _computerLayout;
    private IReadOnlyList<Guid> _computerOrder;
    private FloatingToolbarAnchor _floatingToolbarAnchor;

    public event PropertyChangedEventHandler? PropertyChanged;

    private AppSettings()
    {
        var store = PreferenceStore.Shared;
        var json = ModelJsonContext.Default;
        _showsDebugInfo = store.Value(ShowsDebugInfoKey, json.NullableBoolean) ?? false;
        _cursorStyle = store.Value(CursorStyleKey, json.CursorStyle) ?? CursorStyle.System;
        _computerLayout = store.Value(ComputerLayoutKey, json.NullableComputerLayout) ?? ComputerLayout.Grid;
        _computerOrder = store.Value(ComputerOrderKey, json.ListGuid) ?? [];
        _floatingToolbarAnchor = store.Value(FloatingToolbarAnchorKey, json.FloatingToolbarAnchor) ?? new FloatingToolbarAnchor();
    }

    public bool ShowsDebugInfo
    {
        get => _showsDebugInfo;
        set => SetPersisted(ref _showsDebugInfo, value, ShowsDebugInfoKey, ModelJsonContext.Default.Boolean);
    }

    public CursorStyle CursorStyle
    {
        get => _cursorStyle;
        set => SetPersisted(ref _cursorStyle, value, CursorStyleKey, ModelJsonContext.Default.CursorStyle);
    }

    public ComputerLayout ComputerLayout
    {
        get => _computerLayout;
        set => SetPersisted(ref _computerLayout, value, ComputerLayoutKey, ModelJsonContext.Default.ComputerLayout);
    }

    public FloatingToolbarAnchor FloatingToolbarAnchor
    {
        get => _floatingToolbarAnchor;
        set => SetPersisted(ref _floatingToolbarAnchor, value, FloatingToolbarAnchorKey, ModelJsonContext.Default.FloatingToolbarAnchor);
    }

    public IReadOnlyList<Guid> ComputerOrder
    {
        get => _computerOrder;
        set
        {
            if (_computerOrder.SequenceEqual(value))
            {
                return;
            }
            var copy = value.ToList();
            _computerOrder = copy;
            PreferenceStore.Shared.Set(ComputerOrderKey, copy, ModelJsonContext.Default.ListGuid);
            NotifyChanged();
        }
    }

    private void SetPersisted<T>(ref T field, T value, string key, JsonTypeInfo<T> typeInfo, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }
        field = value;
        PreferenceStore.Shared.Set(key, value, typeInfo);
        NotifyChanged(propertyName);
    }

    private void NotifyChanged([CallerMemberName] string? propertyName = null)
    {
        UiDispatcher.Run(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName)));
    }
}

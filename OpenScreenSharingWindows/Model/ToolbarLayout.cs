using System.ComponentModel;
using System.Text.Json.Serialization;
using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Model;

[JsonConverter(typeof(CamelCaseEnumJsonConverter<SessionCommand>))]
public enum SessionCommand
{
    ZoomMode,
    Scale,
    Displays,
    Quality,
    Resolution,
    Hdr,
    Audio,
    SendAudio,
    NativeTouch,
    Observe,
    PointerLock,
    QuickInput,
    MissionControl,
    AppWindows,
    ShowDesktop,
    Launchpad,
    Clipboard,
    DebugInfo,
}

public enum SessionCommandCategory
{
    View,
    Sound,
    Control,
    Clipboard,
    Debug,
}

public static class SessionCommandCategories
{
    public static SessionCommandCategory Category(this SessionCommand command) =>
        command switch
        {
            SessionCommand.ZoomMode or SessionCommand.Scale or SessionCommand.Displays or
                SessionCommand.Quality or SessionCommand.Resolution or SessionCommand.Hdr => SessionCommandCategory.View,
            SessionCommand.Audio or SessionCommand.SendAudio => SessionCommandCategory.Sound,
            SessionCommand.Clipboard => SessionCommandCategory.Clipboard,
            SessionCommand.DebugInfo => SessionCommandCategory.Debug,
            _ => SessionCommandCategory.Control,
        };

    public static IEnumerable<SessionCommand> Commands(this SessionCommandCategory category) =>
        Enum.GetValues<SessionCommand>().Where(command => command.Category() == category);
}

public sealed record ToolbarPlan(
    IReadOnlyList<SessionCommand> InBar,
    IReadOnlyList<SessionCommand> Overflow);

public sealed class ToolbarLayout : INotifyPropertyChanged
{
    private static readonly SessionCommand[] DefaultBar =
    [
        SessionCommand.Displays,
        SessionCommand.Audio,
        SessionCommand.PointerLock,
        SessionCommand.Clipboard,
    ];

    public static ToolbarLayout Mac { get; } = new("SessionToolbar");

    public static ToolbarLayout Pc { get; } = new("SessionToolbar.PC");

    public static ToolbarLayout ForPlatform(RemotePlatform platform) =>
        platform == RemotePlatform.Pc ? Pc : Mac;

    private readonly string _key;
    private IReadOnlyList<SessionCommand> _bar;

    public event PropertyChangedEventHandler? PropertyChanged;

    private ToolbarLayout(string key)
    {
        _key = key;
        var stored = PreferenceStore.Shared.Value(_key, ModelJsonContext.Default.ListSessionCommand);
        _bar = stored ?? (IReadOnlyList<SessionCommand>)DefaultBar;
        IsCustomized = stored is not null;
    }

    public IReadOnlyList<SessionCommand> Bar => _bar;

    public bool IsCustomized { get; private set; }

    public bool IsDefault => _bar.SequenceEqual(DefaultBar);

    public void Move(int from, int to)
    {
        var bar = _bar.ToList();
        var command = bar[from];
        bar.RemoveAt(from);
        bar.Insert(to, command);
        Save(bar);
    }

    public void Remove(SessionCommand command)
    {
        if (_bar.Contains(command))
        {
            Save(_bar.Where(c => c != command).ToList());
        }
    }

    public void Add(SessionCommand command)
    {
        if (!_bar.Contains(command))
        {
            Save([.. _bar, command]);
        }
    }

    public void Reset()
    {
        _bar = DefaultBar;
        IsCustomized = false;
        PreferenceStore.Shared.Remove(_key);
        NotifyChanged();
    }

    public ToolbarPlan Plan(Func<SessionCommand, bool> isAvailable, int? slots)
    {
        var available = _bar.Where(isAvailable).ToArray();
        var count = Math.Clamp(slots ?? available.Length, 0, available.Length);
        return new ToolbarPlan(available[..count], available[count..]);
    }

    private void Save(List<SessionCommand> bar)
    {
        _bar = bar;
        IsCustomized = true;
        PreferenceStore.Shared.Set(_key, bar, ModelJsonContext.Default.ListSessionCommand);
        NotifyChanged();
    }

    private void NotifyChanged() =>
        UiDispatcher.Post(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)));
}

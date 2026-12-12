using System.ComponentModel;
using System.Text.Json.Serialization;
using Io.Nekohasekai.ScreenSharing.App;
using Windows.Foundation;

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
    public const int MaximumSlots = 8;
    public const double FloatingItemLength = 36.0;
    public const double FloatingItemThickness = 30.0;
    public const double FloatingIconSize = 14.0;
    public const double FloatingItemCornerRadius = 5.0;
    public const double FloatingItemSpacing = 2.0;
    public const double FloatingMargin = 14.0;
    private const double FloatingBarPadding = 7.0;
    private const double FloatingDividerExtent = 5.0;
    private const double FloatingPitch = FloatingItemLength + FloatingItemSpacing;
    private const double FloatingFixedWidth = (2 * FloatingBarPadding) + FloatingDividerExtent + FloatingPitch;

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

    public static double FloatingBarWidth(int commandCount) =>
        Math.Max(180, FloatingFixedWidth + (commandCount * FloatingPitch));

    public static int FloatingSlots(double width) =>
        Math.Clamp((int)Math.Floor((width - (2 * FloatingMargin) - FloatingFixedWidth) / FloatingPitch), 0, MaximumSlots);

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

[JsonConverter(typeof(CamelCaseEnumJsonConverter<FloatingToolbarEdge>))]
public enum FloatingToolbarEdge
{
    Left,
    Right,
    Top,
    Bottom,
}

public static class FloatingToolbarEdges
{
    public static bool IsVertical(this FloatingToolbarEdge edge) =>
        edge is FloatingToolbarEdge.Left or FloatingToolbarEdge.Right;
}

public sealed record FloatingToolbarAnchor(
    FloatingToolbarEdge Edge = FloatingToolbarEdge.Top,
    double Location = 0.5)
{
    private const double HandleLength = 58;
    private const double HandleThickness = 11;

    public Point Center(Size size, Size bar)
    {
        var (cross, start, end) = EdgeGeometry(Edge, size, bar);
        var along = start + (Math.Clamp(Location, 0.0, 1.0) * (end - start));
        return Edge.IsVertical() ? new Point(cross, along) : new Point(along, cross);
    }

    public Rect HandleRect(Size size, Size bar)
    {
        var center = Center(size, bar);
        if (Edge.IsVertical())
        {
            var x = Edge == FloatingToolbarEdge.Left ? 0 : size.Width - HandleThickness;
            return new Rect(x, center.Y - (HandleLength / 2), HandleThickness, HandleLength);
        }
        var y = Edge == FloatingToolbarEdge.Top ? 0 : size.Height - HandleThickness;
        return new Rect(center.X - (HandleLength / 2), y, HandleLength, HandleThickness);
    }

    public static Point ClampCenter(Point center, Size size, Size bar)
    {
        var margin = ToolbarLayout.FloatingMargin;
        return new Point(
            Clamp(center.X, margin + (bar.Width / 2.0), size.Width - margin - (bar.Width / 2.0)),
            Clamp(center.Y, margin + (bar.Height / 2.0), size.Height - margin - (bar.Height / 2.0)));
    }

    public static FloatingToolbarAnchor Snap(Point center, Size size, Size bar) =>
        SnapToEdge(center, size, bar, bar);

    public static FloatingToolbarAnchor SnapHandle(Point point, Size size, Size bar) =>
        SnapToEdge(point, size, bar, default);

    private static FloatingToolbarAnchor SnapToEdge(Point point, Size size, Size bar, Size draggedSize)
    {
        var horizontalGap = Math.Min(point.X, size.Width - point.X) - (draggedSize.Width / 2);
        var verticalGap = Math.Min(point.Y, size.Height - point.Y) - (draggedSize.Height / 2);
        var edge = horizontalGap < verticalGap
            ? point.X < size.Width / 2 ? FloatingToolbarEdge.Left : FloatingToolbarEdge.Right
            : point.Y < size.Height / 2 ? FloatingToolbarEdge.Top : FloatingToolbarEdge.Bottom;
        var (_, start, end) = EdgeGeometry(edge, size, bar);
        var along = edge.IsVertical() ? point.Y : point.X;
        return new FloatingToolbarAnchor(edge, end > start ? Math.Clamp((along - start) / (end - start), 0.0, 1.0) : 0.5);
    }

    private static double Clamp(double value, double low, double high) =>
        low > high ? (low + high) / 2.0 : Math.Clamp(value, low, high);

    private static (double Cross, double Start, double End) EdgeGeometry(FloatingToolbarEdge edge, Size size, Size bar)
    {
        var margin = ToolbarLayout.FloatingMargin;
        var vertical = edge.IsVertical();
        var extent = vertical ? size.Height : size.Width;
        var crossExtent = vertical ? size.Width : size.Height;
        var halfLength = (vertical ? bar.Height : bar.Width) / 2.0;
        var halfThickness = (vertical ? bar.Width : bar.Height) / 2.0;
        var cross = edge is FloatingToolbarEdge.Left or FloatingToolbarEdge.Top
            ? Math.Min(margin + halfThickness, crossExtent / 2.0)
            : Math.Max(crossExtent - margin - halfThickness, crossExtent / 2.0);
        var rawStart = margin + halfLength;
        var rawEnd = extent - margin - halfLength;
        var start = rawStart <= rawEnd ? rawStart : (rawStart + rawEnd) / 2.0;
        var end = rawStart <= rawEnd ? rawEnd : start;
        return (cross, start, end);
    }
}

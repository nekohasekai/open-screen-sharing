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
    public const double FloatingBarEndPadding = 3.0;
    public const double FloatingBarSidePadding = 2.0;
    public const double FloatingBarBorder = 1.0;
    public const double FloatingGripperExtent = 24.0;
    public const double FloatingDividerExtent = 5.0;
    public const double FloatingMargin = 8.0;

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

    public static int FloatingSlots(double edgeLength)
    {
        const double fixedLength =
            (2 * FloatingMargin) +
            (2 * (FloatingBarEndPadding + FloatingBarBorder)) +
            FloatingGripperExtent +
            (3 * FloatingItemLength) +
            (5 * FloatingItemSpacing) +
            (2 * FloatingDividerExtent);
        var free = edgeLength - fixedLength;
        return free > 0 ? Math.Min(MaximumSlots, (int)Math.Floor(free / (FloatingItemLength + FloatingItemSpacing))) : 0;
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
    public Point Center(Size size, Size bar)
    {
        var (cross, start, end) = EdgeGeometry(Edge, size, bar);
        var along = start + (Math.Clamp(Location, 0.0, 1.0) * (end - start));
        return Edge.IsVertical() ? new Point(cross, along) : new Point(along, cross);
    }

    public static Point ClampCenter(Point center, Size size, Size bar)
    {
        var margin = ToolbarLayout.FloatingMargin;
        return new Point(
            Clamp(center.X, margin + (bar.Width / 2.0), size.Width - margin - (bar.Width / 2.0)),
            Clamp(center.Y, margin + (bar.Height / 2.0), size.Height - margin - (bar.Height / 2.0)));
    }

    public static FloatingToolbarAnchor Snap(Point center, Size size, Size bar)
    {
        var length = Math.Max(bar.Width, bar.Height);
        var thickness = Math.Min(bar.Width, bar.Height);
        var best = new FloatingToolbarAnchor();
        var bestDistance = double.PositiveInfinity;
        foreach (var edge in Enum.GetValues<FloatingToolbarEdge>())
        {
            var vertical = edge.IsVertical();
            var (cross, start, end) = EdgeGeometry(edge, size, vertical ? new Size(thickness, length) : new Size(length, thickness));
            var along = Clamp(vertical ? center.Y : center.X, start, end);
            var candidate = vertical ? new Point(cross, along) : new Point(along, cross);
            var distance = double.Hypot(center.X - candidate.X, center.Y - candidate.Y);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                var span = end - start;
                best = new FloatingToolbarAnchor(edge, span > 0 ? Math.Clamp((along - start) / span, 0.0, 1.0) : 0.5);
            }
        }
        return best;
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

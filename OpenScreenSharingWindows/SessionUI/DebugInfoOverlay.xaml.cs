using System.ComponentModel;
using System.Globalization;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Figures = Io.Nekohasekai.ScreenSharing.Session.DebugInfoMonitor.Figures;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed partial class DebugInfoOverlay : UserControl
{
    private const string Missing = "—";
    private const double DropWarning = 1.0;
    private const double LatencyWarning = 100.0;
    private const double LatencySevere = 200.0;
    private const double RemoteWarning = 50.0;
    private const double RemoteSevere = 100.0;
    private const double NetworkWarning = 25.0;
    private const double NetworkSevere = 50.0;
    private const double DeviceWarning = 2000.0 / 60.0;
    private const double DeviceSevere = DebugInfoMonitor.Stutter * 1000.0;
    private const double LossWarning = 0.01;
    private const double LossSevere = 0.05;
    private const double StutterSevere = 10.0;
    private const double TimelineTop = DebugInfoMonitor.Stutter * 4.0;
    private const double TimelineWidth = 190.0;
    private const double TimelineHeight = 36.0;
    private const int TimelineMinutes = DebugInfoMonitor.Spans * DebugInfoMonitor.SpanSeconds / 60;

    private static readonly SolidColorBrush WhiteBrush = new(Colors.White);
    private static readonly SolidColorBrush GreenBrush = new(Color.FromArgb(255, 50, 215, 75));
    private static readonly SolidColorBrush OrangeBrush = new(Color.FromArgb(255, 255, 159, 10));
    private static readonly SolidColorBrush RedBrush = new(Color.FromArgb(255, 255, 69, 58));
    private static readonly SolidColorBrush BlueBrush = new(Color.FromArgb(255, 10, 132, 255));
    private static readonly SolidColorBrush GridLineBrush = new(Color.FromArgb(77, 255, 255, 255));

    private readonly DispatcherQueueTimer _timer;
    private readonly Line[] _gridLines;
    private readonly Polyline _axes = new() { Stroke = WhiteBrush };
    private readonly Rectangle[] _bars;
    private double _pixel;
    private bool _sampling;

    public DebugInfoOverlay()
    {
        InitializeComponent();
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.IsRepeating = true;
        _timer.Tick += (_, _) => Controller?.SampleDebugInfo();

        _gridLines = Enumerable.Range(0, TimelineMinutes).Select(_ => new Line { Stroke = GridLineBrush }).ToArray();
        _bars = Enumerable.Range(0, DebugInfoMonitor.Spans).Select(_ => new Rectangle { Visibility = Visibility.Collapsed }).ToArray();
        foreach (var line in _gridLines)
        {
            TimelineCanvas.Children.Add(line);
        }
        TimelineCanvas.Children.Add(_axes);
        foreach (var bar in _bars)
        {
            TimelineCanvas.Children.Add(bar);
        }
        Loaded += (_, _) =>
        {
            XamlRoot.Changed += OnXamlRootChanged;
            LayoutTimeline();
        };
        Unloaded += (_, _) =>
        {
            if (XamlRoot is { } root)
            {
                root.Changed -= OnXamlRootChanged;
            }
        };
    }

    private SessionController? Controller { get; set; }

    public void Attach(SessionController controller)
    {
        Controller = controller;
        Bindings.Update();
        controller.PropertyChanged += OnControllerPropertyChanged;
        controller.DebugInfo.PropertyChanged += OnDebugInfoChanged;
        AppSettings.Shared.PropertyChanged += OnSettingsChanged;
        UpdateSampling();
    }

    public void Detach()
    {
        if (Controller is not { } controller)
        {
            return;
        }
        StopSampling(controller);
        Bindings.StopTracking();
        controller.PropertyChanged -= OnControllerPropertyChanged;
        controller.DebugInfo.PropertyChanged -= OnDebugInfoChanged;
        AppSettings.Shared.PropertyChanged -= OnSettingsChanged;
        Controller = null;
    }

    public static string Protocol(SessionInfo info, bool isVideo) =>
        info.Dialect == ServerDialect.Rdp ? "RDP" : isVideo ? "Apple VNC" : "VNC";

    public static Brush ProtocolBrush(SessionInfo info, bool isVideo) =>
        info.Dialect != ServerDialect.Apple ? WhiteBrush : isVideo ? GreenBrush : OrangeBrush;

    public static string Codec(SessionInfo info, bool isVideo, Figures? figures) =>
        (isVideo ? info.VideoCodec : figures?.Encoding) ?? Missing;

    public static string ImageSize(Size size) =>
        size.Width > 0 && size.Height > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)size.Width}x{(int)size.Height}")
            : Missing;

    public static string FrameRate(Figures? figures) =>
        figures?.ShownPerSecond is { } fps ? string.Create(CultureInfo.InvariantCulture, $"{fps:F0} fps") : Missing;

    public static Brush FrameRateBrush(bool isVideo, Figures? figures) =>
        isVideo && figures?.ReadyPerSecond - figures?.ShownPerSecond > DropWarning ? OrangeBrush : WhiteBrush;

    public static string RemoteLabel(SessionInfo info) =>
        info.Platform == RemotePlatform.Pc ? "  PC" : "  Mac";

    public static string Latency(Figures? figures) => FormatMilliseconds(TotalLatency(figures));

    public static Brush LatencyBrush(Figures? figures) => Severity(TotalLatency(figures), LatencyWarning, LatencySevere);

    public static string Remote(Figures? figures) => FormatMilliseconds(figures?.RemoteMilliseconds);

    public static Brush RemoteBrush(Figures? figures) => Severity(figures?.RemoteMilliseconds, RemoteWarning, RemoteSevere);

    public static string Network(Figures? figures) => FormatMilliseconds(figures?.NetworkMilliseconds);

    public static Brush NetworkBrush(Figures? figures) => Severity(figures?.NetworkMilliseconds, NetworkWarning, NetworkSevere);

    public static string Device(Figures? figures) => FormatMilliseconds(figures?.DeviceMilliseconds);

    public static Brush DeviceBrush(Figures? figures) => Severity(figures?.DeviceMilliseconds, DeviceWarning, DeviceSevere);

    public static string Bitrate(Figures? figures) =>
        figures?.BitsPerSecond is not { } bps ? Missing
        : bps >= 1_000_000.0 ? string.Create(CultureInfo.InvariantCulture, $"{bps / 1_000_000.0:F1}Mbps")
        : string.Create(CultureInfo.InvariantCulture, $"{bps / 1000.0:F0}kbps");

    public static Visibility LossVisibility(Figures? figures) =>
        figures?.Lossy == true ? Visibility.Visible : Visibility.Collapsed;

    public static string Loss(Figures? figures) =>
        figures?.Loss is { } loss ? string.Create(CultureInfo.InvariantCulture, $"{loss * 100.0:F1}%") : Missing;

    public static Brush LossBrush(Figures? figures) => Severity(figures?.Loss, LossWarning, LossSevere);

    public static string StutterCount(int stutters) => stutters.ToString(CultureInfo.InvariantCulture);

    public static Brush StuttersBrush(int stutters) => Severity(stutters, 1.0, StutterSevere);

    private static double? TotalLatency(Figures? figures) =>
        figures?.RemoteMilliseconds + figures?.NetworkMilliseconds + figures?.DeviceMilliseconds;

    private static string FormatMilliseconds(double? milliseconds) =>
        milliseconds switch
        {
            null => Missing,
            >= 0.0 and < 1.0 => "<1ms",
            { } ms => string.Create(CultureInfo.InvariantCulture, $"{ms:F0}ms"),
        };

    private static Brush Severity(double? value, double warning, double severe) =>
        value >= severe ? RedBrush : value >= warning ? OrangeBrush : WhiteBrush;

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => LayoutTimeline();

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.ShowsDebugInfo))
        {
            UpdateSampling();
        }
    }

    private void OnControllerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "" or nameof(SessionController.Phase))
        {
            UpdateSampling();
        }
    }

    private void OnDebugInfoChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_sampling && Controller is { } controller)
        {
            RedrawTimeline(controller.DebugInfo.Timeline);
        }
    }

    private void UpdateSampling()
    {
        if (Controller is not { } controller)
        {
            return;
        }
        if (!AppSettings.Shared.ShowsDebugInfo || !controller.Phase.IsActive)
        {
            Visibility = Visibility.Collapsed;
            StopSampling(controller);
            return;
        }
        Visibility = Visibility.Visible;
        if (!_sampling)
        {
            _sampling = true;
            controller.DebugInfo.Start();
            controller.SampleDebugInfo();
            _timer.Start();
        }
    }

    private void StopSampling(SessionController controller)
    {
        if (_sampling)
        {
            _sampling = false;
            _timer.Stop();
            controller.DebugInfo.Stop();
        }
    }

    private void LayoutTimeline()
    {
        var pixel = 1.0 / (XamlRoot?.RasterizationScale ?? 1.0);
        if (Math.Abs(pixel - _pixel) < 0.0001)
        {
            return;
        }
        _pixel = pixel;
        for (var minute = 1; minute < TimelineMinutes; minute++)
        {
            var line = _gridLines[minute - 1];
            line.X1 = line.X2 = TimelineWidth * minute / TimelineMinutes;
            line.Y1 = 0;
            line.Y2 = TimelineHeight;
            line.StrokeThickness = pixel;
        }
        var stutter = _gridLines[^1];
        stutter.X1 = 0;
        stutter.X2 = TimelineWidth;
        stutter.Y1 = stutter.Y2 = (TimelineHeight - 1.0) * (1.0 - (DebugInfoMonitor.Stutter / TimelineTop));
        stutter.StrokeThickness = pixel;

        _axes.Points.Clear();
        _axes.Points.Add(new Point(pixel / 2, 0));
        _axes.Points.Add(new Point(pixel / 2, TimelineHeight - (pixel / 2)));
        _axes.Points.Add(new Point(TimelineWidth - (pixel / 2), TimelineHeight - (pixel / 2)));
        _axes.Points.Add(new Point(TimelineWidth - (pixel / 2), 0));
        _axes.StrokeThickness = pixel;

        if (_sampling && Controller is { } controller)
        {
            RedrawTimeline(controller.DebugInfo.Timeline);
        }
    }

    private void RedrawTimeline(IReadOnlyList<DebugInfoMonitor.Span> spans)
    {
        var pixel = _pixel;
        var slotWidth = TimelineWidth / DebugInfoMonitor.Spans;
        for (var slot = 0; slot < _bars.Length; slot++)
        {
            var bar = _bars[slot];
            var index = spans.Count - _bars.Length + slot;
            var span = index >= 0 ? spans[index] : default;
            var lateness = span.Stutters > 0 ? Math.Max(span.Lateness ?? 0, DebugInfoMonitor.Stutter) : span.Lateness;
            if (lateness is not { } late)
            {
                bar.Visibility = Visibility.Collapsed;
                continue;
            }
            var height = Math.Max((TimelineHeight - 1.0) * Math.Min(late / TimelineTop, 1.0), pixel);
            bar.Width = Math.Max(slotWidth - (pixel * 2), pixel);
            bar.Height = height;
            bar.Fill = span.Stutters > 0 ? RedBrush : BlueBrush;
            Canvas.SetLeft(bar, TimelineWidth - ((_bars.Length - slot) * slotWidth) + pixel);
            Canvas.SetTop(bar, TimelineHeight - pixel - height);
            bar.Visibility = Visibility.Visible;
        }
    }
}

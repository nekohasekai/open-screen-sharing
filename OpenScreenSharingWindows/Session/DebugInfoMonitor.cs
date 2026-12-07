using System.ComponentModel;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed class DebugInfoMonitor : INotifyPropertyChanged
{
    public const double Stutter = 0.05;
    public const int Spans = 60;
    public const int SpanSeconds = 5;
    private const int MaxWaiting = 64;

    public sealed record Figures(
        double? ReadyPerSecond,
        double? ShownPerSecond,
        double? BitsPerSecond,
        string? Encoding,
        double? NetworkMilliseconds,
        double? RemoteMilliseconds,
        double? DeviceMilliseconds,
        bool Lossy,
        double? Loss);

    public readonly record struct Span(double? Lateness, int Stutters, int Seconds);

    private readonly record struct ReadyEntry(int Picture, double Arrival, double? Capture, double? Composed);
    private readonly record struct ShownEntry(double Capture, double Presentation);

    private readonly Lock _gate = new();
    private readonly List<ReadyEntry> _waiting = [];
    private readonly List<double> _delays = [];
    private readonly List<double> _remoteDelays = [];
    private readonly List<Span> _timeline = [];

    private volatile bool _isRunning;
    private int _run;
    private double _startedAt;
    private double _windowStart;
    private int? _lastPicture;
    private double? _lastPresentation;
    private ShownEntry? _lastShown;
    private int _ready;
    private int _shown;
    private double? _lateness;
    private int _hitches;
    private double? _remoteMilliseconds;
    private double? _deviceMilliseconds;
    private SessionStatistics? _previous;
    private Figures? _figures;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsRunning => _isRunning;

    public int? PresentationRun
    {
        get
        {
            lock (_gate)
            {
                return _isRunning ? _run : null;
            }
        }
    }

    public Figures? CurrentFigures
    {
        get
        {
            lock (_gate)
            {
                return _figures;
            }
        }
    }

    public IReadOnlyList<Span> Timeline
    {
        get
        {
            lock (_gate)
            {
                return _timeline.ToArray();
            }
        }
    }

    public int Stutters
    {
        get
        {
            lock (_gate)
            {
                return _timeline.Sum(span => span.Stutters);
            }
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            _isRunning = true;
            unchecked
            {
                _run++;
            }
            _startedAt = MonotonicClock.Now;
            _windowStart = _startedAt;
            _figures = null;
            _timeline.Clear();
            _lastPicture = null;
            _lastPresentation = null;
            _lastShown = null;
            _waiting.Clear();
            _ready = 0;
            _shown = 0;
            _delays.Clear();
            _remoteDelays.Clear();
            _lateness = null;
            _hitches = 0;
            _remoteMilliseconds = null;
            _deviceMilliseconds = null;
            _previous = null;
        }
        NotifyChanged();
    }

    public void Stop()
    {
        lock (_gate)
        {
            _isRunning = false;
            unchecked
            {
                _run++;
            }
            _waiting.Clear();
        }
    }

    public void PictureReady(int picture, double arrival, double? capture, double? composed)
    {
        if (!_isRunning)
        {
            return;
        }
        lock (_gate)
        {
            if (!_isRunning)
            {
                return;
            }
            if (_lastPicture is { } last && picture <= last)
            {
                return;
            }
            _ready++;
            if (_waiting.Count == MaxWaiting)
            {
                _waiting.RemoveAt(0);
            }
            _waiting.Add(new ReadyEntry(picture, arrival, capture, composed));
        }
    }

    public void PicturePresented(int picture, double time, int run)
    {
        if (!_isRunning || !double.IsFinite(time) || time <= 0)
        {
            return;
        }
        lock (_gate)
        {
            if (!_isRunning || run != _run || time < _startedAt)
            {
                return;
            }
            if (_lastPicture is { } lastPic && picture <= lastPic)
            {
                return;
            }
            if (_lastPresentation is { } lastPres && time <= lastPres)
            {
                return;
            }
            _lastPicture = picture;
            _lastPresentation = time;
            _shown++;

            ReadyEntry? newest = null;
            var late = 0.0;
            for (var i = 0; i < _waiting.Count;)
            {
                var waited = _waiting[i];
                if (waited.Picture > picture)
                {
                    i++;
                    continue;
                }
                _waiting.RemoveAt(i);
                var delay = Math.Max(0, time - waited.Arrival);
                _delays.Add(delay);
                if (waited.Composed is { } composed)
                {
                    _remoteDelays.Add(Math.Max(0, waited.Arrival - composed));
                }
                late = Math.Max(late, delay);
                newest = waited;
            }

            if (newest is not { } latestReady)
            {
                return;
            }

            if (latestReady.Capture is { } capture)
            {
                var last = _lastShown;
                _lastShown = new ShownEntry(capture, time);
                if (last is null || capture < last.Value.Capture)
                {
                    return;
                }
                late = Math.Max((time - last.Value.Presentation) - (capture - last.Value.Capture), 0);
            }
            else
            {
                _lastShown = null;
            }

            _lateness = Math.Max(_lateness ?? 0, late);
            if (late > Stutter)
            {
                _hitches++;
            }
        }
    }

    public void Sample(SessionStatistics? statistics)
    {
        var now = MonotonicClock.Now;
        lock (_gate)
        {
            var elapsed = now - _windowStart;
            var measured = _previous is not null && elapsed > 0;
            var prev = _previous;
            var ready = _ready;
            var shown = _shown;
            var lateness = _lateness;
            var hitches = _hitches;

            _previous = statistics;
            _windowStart = now;
            _ready = 0;
            _shown = 0;
            _lateness = null;
            _hitches = 0;

            if (statistics is null)
            {
                _delays.Clear();
                _remoteDelays.Clear();
                _figures = null;
            }
            else
            {
                double? bitsPerSecond = null;
                if (measured && prev is not null)
                {
                    var added = statistics.ReceivedBytes >= prev.ReceivedBytes
                        ? statistics.ReceivedBytes - prev.ReceivedBytes
                        : statistics.ReceivedBytes;
                    bitsPerSecond = added * 8.0 / elapsed;
                }

                double? loss = null;
                if (statistics.Packets is { } packets)
                {
                    var expected = packets.Expected;
                    var received = packets.Received;
                    if (prev?.Packets is { } earlier &&
                        expected >= earlier.Expected &&
                        received >= earlier.Received)
                    {
                        expected -= earlier.Expected;
                        received -= earlier.Received;
                    }
                    loss = expected > 0 ? Math.Max(expected - received, 0) / (double)expected : null;
                }

                var losses = 0;
                if (statistics.Video is { } stream &&
                    prev?.Video is { } earlierVideo &&
                    stream.Losses > earlierVideo.Losses)
                {
                    losses = (int)(stream.Losses - earlierVideo.Losses);
                }

                if (_delays.Count > 0)
                {
                    _deviceMilliseconds = _delays.Average() * 1000.0;
                    _delays.Clear();
                }

                if (_remoteDelays.Count > 0)
                {
                    _remoteMilliseconds = _remoteDelays.Average() * 1000.0;
                    _remoteDelays.Clear();
                }

                _figures = new Figures(
                    ReadyPerSecond: measured ? ready / elapsed : null,
                    ShownPerSecond: measured ? shown / elapsed : null,
                    BitsPerSecond: bitsPerSecond,
                    Encoding: statistics.Encoding,
                    NetworkMilliseconds: statistics.RoundTripMilliseconds is { } rtt ? rtt * 0.5 : null,
                    RemoteMilliseconds: _remoteMilliseconds,
                    DeviceMilliseconds: _deviceMilliseconds,
                    Lossy: statistics.Packets is not null,
                    Loss: loss);

                if (measured)
                {
                    if (_timeline.Count == 0 || _timeline[^1].Seconds >= SpanSeconds)
                    {
                        if (_timeline.Count == Spans)
                        {
                            _timeline.RemoveAt(0);
                        }
                        _timeline.Add(new Span(null, 0, 0));
                    }
                    var lastIdx = _timeline.Count - 1;
                    var cur = _timeline[lastIdx];
                    var nextLateness = lateness is { } l
                        ? Math.Max(cur.Lateness ?? 0, l)
                        : cur.Lateness;
                    _timeline[lastIdx] = new Span(
                        nextLateness,
                        cur.Stutters + Math.Max(hitches, losses),
                        cur.Seconds + 1);
                }
            }
        }

        NotifyChanged();
    }

    private void NotifyChanged() =>
        App.UiDispatcher.Post(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)));
}

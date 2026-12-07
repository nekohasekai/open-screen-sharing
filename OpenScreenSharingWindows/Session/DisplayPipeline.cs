using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed record ScreenImage(Framebuffer? Framebuffer, VideoImage[] Strips, int Width, int Height)
{
    public ScreenImage Retain()
    {
        Framebuffer?.Retain();
        foreach (VideoImage strip in Strips)
        {
            strip.Retain();
        }
        return this;
    }

    public void Release()
    {
        Framebuffer?.Release();
        foreach (VideoImage strip in Strips)
        {
            strip.Release();
        }
    }
}

public sealed class DisplayPipeline : IDisposable
{
    public sealed record Snapshot(
        ScreenImage? Image,
        int Width,
        int Height,
        CursorShape? Cursor,
        Point CursorPosition,
        bool CursorVisible,
        int? PictureGeneration,
        int PresentationEpoch)
    {
        public void Release() => Image?.Release();
    }

    private sealed record Held(ScreenImage Image, PictureChange Change);

    private readonly record struct Scheduled(DecodedVideoFrame Frame, double Due, Action<int> Ready);

    private const double PresentationWindow = 2.0;
    private const double PresentationQuantile = 0.9;
    private const double PresentationAllowance = 0.001;
    private const double MaxPresentationSkew = 0.5;
    private const int MaxScheduled = 4;
    private const int MaxVersions = 16;

    private readonly Lock _lock = new();
    private readonly Lock _copyLock = new();

    private readonly List<Framebuffer> _copies = [];
    private readonly Queue<FramebufferVersion> _versions = new();
    private FramebufferVersion? _latestVersion;
    private long _versionNumber;
    private PixelRegion _pendingChange;

    private Framebuffer? _framebuffer;
    private Framebuffer? _presented;
    private bool _framebufferUpdated;
    private bool _framebufferHasPicture;
    private bool _expectsVideo;
    private bool _holdsVideo;
    private bool _waitsForDisplay;
    private Held? _held;
    private VideoImage[] _strips = [];
    private bool _isVideo;
    private int _width;
    private int _height;
    private CursorShape? _cursor;
    private Point _cursorPosition;
    private bool _cursorVisible = true;
    private int _pictureGeneration;
    private int _presentationEpoch;
    private bool _dirty;
    private Action? _wakeHandler;
    private ShownPicture _shown = new(ScreenPicture.None, 0, 0);
    private Action? _shownHandler;
    private bool _schedulesPresentation;
    private readonly List<Scheduled> _scheduled = [];
    private double _consumedThrough;
    private double? _presentationLatency;
    private readonly List<double> _latencySamples = [];
    private double _latencyWindowSince;
    private bool _latencyWarmingUp;

    public void SetWakeHandler(Action? handler)
    {
        lock (_lock)
        {
            _wakeHandler = handler;
        }
    }

    public void SetShownHandler(Action? handler)
    {
        lock (_lock)
        {
            _shownHandler = handler;
        }
    }

    public (int Width, int Height) ScreenSize
    {
        get
        {
            lock (_lock)
            {
                return (_width, _height);
            }
        }
    }

    public ShownPicture CurrentPicture
    {
        get
        {
            lock (_lock)
            {
                return _shown;
            }
        }
    }

    public bool IsCurrentPresentation(int epoch)
    {
        lock (_lock)
        {
            return epoch == _presentationEpoch;
        }
    }

    public bool IsSchedulingPresentation
    {
        get
        {
            lock (_lock)
            {
                return _isVideo && _schedulesPresentation;
            }
        }
    }

    public void HoldPicture()
    {
        Update(() =>
        {
            BeginPresentationLocked(PictureChange.Reconnection);
            _framebufferUpdated = false;
            _framebufferHasPicture = false;
            ClearVideoFrameLocked();
        });
    }

    public void AttachFramebuffer(Framebuffer framebuffer)
    {
        framebuffer.Retain();
        lock (_copyLock)
        {
            Framebuffer? previous = null;
            Update(() =>
            {
                BeginPresentationLocked(PictureChange.Resize);
                previous = _framebuffer;
                _framebuffer = framebuffer;
                _presented?.Release();
                _presented = null;
                _framebufferUpdated = false;
                _framebufferHasPicture = false;
                _isVideo = false;
                ClearVideoFrameLocked();
                _width = framebuffer.Width;
                _height = framebuffer.Height;
            });
            ReleaseCopiesLocked();
            previous?.Release();
        }
    }

    public void BeginVideo()
    {
        Update(() =>
        {
            BeginPresentationLocked(PictureChange.VideoStart);
            _isVideo = true;
            ClearVideoFrameLocked();
        });
    }

    public void EndVideo()
    {
        Update(() =>
        {
            BeginPresentationLocked(PictureChange.Reconnection);
            _isVideo = false;
            ClearVideoFrameLocked();
            _framebufferUpdated = false;
            _framebufferHasPicture = false;
            if (_framebuffer != null)
            {
                _width = _framebuffer.Width;
                _height = _framebuffer.Height;
            }
        });
    }

    public void SetSchedulesPresentation(bool schedules)
    {
        lock (_lock)
        {
            _schedulesPresentation = schedules;
            ResetPresentationLocked();
        }
    }

    public void SetVideoFrame(DecodedVideoFrame frame, Action<int> ready)
    {
        double now = MonotonicClock.Now;
        Action? handler;
        double horizon;
        lock (_lock)
        {
            if (!_isVideo)
            {
                frame.Release();
                return;
            }
            double due = _schedulesPresentation ? PresentationDueLocked(frame.Timing.Capture, now) : now;
            _scheduled.Add(new Scheduled(frame, due, ready));
            handler = _wakeHandler;
            horizon = Math.Max(now, _consumedThrough);
        }
        if (!Promote(horizon))
        {
            handler?.Invoke();
        }
    }

    public int? UpdateFramebuffer(Rect dirty)
    {
        lock (_copyLock)
        {
            _pendingChange = _pendingChange.Union(PixelRegion.Enclosing(dirty));
            Framebuffer? source;
            lock (_lock)
            {
                source = _isVideo ? null : _framebuffer;
            }
            if (source == null)
            {
                return null;
            }

            Framebuffer? spare = _copies.Find(copy => copy.IsUniquelyReferenced);
            if (spare == null)
            {
                spare = new Framebuffer(source.Width, source.Height);
                _copies.Add(spare);
            }
            Framebuffer picture = spare;
            var version = new FramebufferVersion(++_versionNumber, _pendingChange, _latestVersion);
            _pendingChange = default;
            _latestVersion = version;
            _versions.Enqueue(version);
            if (_versions.Count > MaxVersions)
            {
                _versions.Dequeue();
                _versions.Peek().Forget();
            }
            picture.CopyFrom(source, FramebufferVersion.ChangedBetween(picture.Version, version) ?? source.Bounds);
            picture.Version = version;

            int? taken = null;
            Update(() =>
            {
                _presented?.Release();
                _presented = picture.Retain();
                if (_isVideo)
                {
                    return;
                }
                _framebufferUpdated = true;
                if (!_framebufferHasPicture && _expectsVideo)
                {
                    return;
                }
                unchecked { _pictureGeneration++; }
                taken = _pictureGeneration;
                _framebufferHasPicture = true;
            });

            bool keptSpare = false;
            for (int i = _copies.Count - 1; i >= 0; i--)
            {
                Framebuffer copy = _copies[i];
                if (!copy.IsUniquelyReferenced)
                {
                    continue;
                }
                if (keptSpare)
                {
                    copy.Release();
                    _copies.RemoveAt(i);
                }
                keptSpare = true;
            }
            return taken;
        }
    }

    public void SetExpectsVideo(bool expects)
    {
        Update(() =>
        {
            _expectsVideo = expects;
            if (expects || _isVideo || !_framebufferUpdated || _framebufferHasPicture)
            {
                return;
            }
            unchecked { _pictureGeneration++; }
            _framebufferHasPicture = true;
        });
    }

    public void SetHoldsVideo(bool holds)
    {
        Update(() => _holdsVideo = holds);
    }

    public void SetWaitsForDisplay(bool waits)
    {
        Update(() =>
        {
            if (waits)
            {
                HoldLocked(PictureChange.Resize);
            }
            _waitsForDisplay = waits;
        });
    }

    public void SetCursor(CursorShape? cursor)
    {
        Update(() => _cursor = cursor);
    }

    public void SetCursorPosition(Point position, bool visible)
    {
        Update(() =>
        {
            _cursorPosition = position;
            _cursorVisible = visible;
        });
    }

    public Snapshot? Consume(double throughTime)
    {
        Promote(throughTime);
        lock (_lock)
        {
            _consumedThrough = Math.Max(_consumedThrough, throughTime);
            if (!_dirty)
            {
                return null;
            }
            _dirty = false;
            return SnapshotLocked();
        }
    }

    public Snapshot GetSnapshot()
    {
        lock (_lock)
        {
            return SnapshotLocked();
        }
    }

    public Snapshot? GetShownSnapshot()
    {
        lock (_lock)
        {
            return ShownLocked().Picture.Kind == ScreenPictureKind.None ? null : SnapshotLocked();
        }
    }

    public void Dispose()
    {
        lock (_copyLock)
        {
            lock (_lock)
            {
                ResetPresentationLocked();
                _held?.Image.Release();
                _held = null;
                ClearVideoFrameLocked();
                _framebuffer?.Release();
                _framebuffer = null;
                _presented?.Release();
                _presented = null;
                _framebufferUpdated = false;
                _framebufferHasPicture = false;
                _isVideo = false;
                _dirty = false;
                _wakeHandler = null;
                _shownHandler = null;
            }
            ReleaseCopiesLocked();
        }
    }

    private void ReleaseCopiesLocked()
    {
        foreach (Framebuffer copy in _copies)
        {
            copy.Release();
        }
        _copies.Clear();
        _versions.Clear();
        _latestVersion = null;
        _pendingChange = default;
    }

    private void BeginPresentationLocked(PictureChange change)
    {
        unchecked { _presentationEpoch++; }
        ResetPresentationLocked();
        HoldLocked(change);
    }

    private double PresentationDueLocked(double capture, double now)
    {
        double offset = now - capture;
        if (_presentationLatency is double latency && Math.Abs(offset - latency) <= MaxPresentationSkew)
        {
            _latencySamples.Add(offset);
            bool windowEnded = now - _latencyWindowSince >= PresentationWindow;
            if (windowEnded || _latencyWarmingUp)
            {
                _latencySamples.Sort();
                _presentationLatency = _latencySamples[(int)((_latencySamples.Count - 1) * PresentationQuantile)] + PresentationAllowance;
            }
            if (windowEnded)
            {
                _latencySamples.Clear();
                _latencyWindowSince = now;
                _latencyWarmingUp = false;
            }
        }
        else
        {
            _presentationLatency = offset;
            _latencySamples.Clear();
            _latencyWindowSince = now;
            _latencyWarmingUp = true;
        }
        return capture + _presentationLatency.Value;
    }

    private void ResetPresentationLocked()
    {
        foreach (Scheduled scheduled in _scheduled)
        {
            scheduled.Frame.Release();
        }
        _scheduled.Clear();
        _presentationLatency = null;
        _latencySamples.Clear();
    }

    private void ClearVideoFrameLocked()
    {
        foreach (VideoImage strip in _strips)
        {
            strip.Release();
        }
        _strips = [];
    }

    private int DueCountLocked(double time)
    {
        int ready = 0;
        while (ready < _scheduled.Count && _scheduled[ready].Due <= time)
        {
            ready++;
        }
        return Math.Max(ready, _scheduled.Count - MaxScheduled);
    }

    private bool Promote(double time)
    {
        lock (_lock)
        {
            if (DueCountLocked(time) <= 0)
            {
                return false;
            }
        }

        List<(Action<int> Ready, int Picture)> promoted = [];
        Update(() =>
        {
            int count = DueCountLocked(time);
            if (count <= 0)
            {
                return;
            }
            for (int i = 0; i < count; i++)
            {
                unchecked { _pictureGeneration++; }
                promoted.Add((_scheduled[i].Ready, _pictureGeneration));
            }
            DecodedVideoFrame latest = _scheduled[count - 1].Frame;
            for (int i = 0; i < count - 1; i++)
            {
                _scheduled[i].Frame.Release();
            }
            _scheduled.RemoveRange(0, count);
            ClearVideoFrameLocked();
            _strips = latest.Strips;
            _width = latest.Strips[0].Width;
            _height = latest.CanvasHeight;
        });

        foreach (var (ready, picture) in promoted)
        {
            ready(picture);
        }
        return promoted.Count > 0;
    }

    private bool HasPictureLocked =>
        !_waitsForDisplay && (_isVideo ? !_holdsVideo && _strips.Length > 0 : _framebufferHasPicture);

    private ScreenImage CurrentImageLocked() =>
        _isVideo
            ? new ScreenImage(null, _strips, _width, _height).Retain()
            : new ScreenImage(_presented, [], _width, _height).Retain();

    private void HoldLocked(PictureChange change)
    {
        if (!HasPictureLocked)
        {
            return;
        }
        var held = new Held(CurrentImageLocked(), change);
        _held?.Image.Release();
        _held = held;
    }

    private ShownPicture ShownLocked()
    {
        if (HasPictureLocked)
        {
            return new ShownPicture(ScreenPicture.Current, _width, _height);
        }
        if (_held is { } held)
        {
            return new ShownPicture(ScreenPicture.Previous(held.Change), held.Image.Width, held.Image.Height);
        }
        return new ShownPicture(ScreenPicture.None, _width, _height);
    }

    private Snapshot SnapshotLocked()
    {
        if (HasPictureLocked)
        {
            return new Snapshot(CurrentImageLocked(), _width, _height, _cursor, _cursorPosition, _cursorVisible, _pictureGeneration, _presentationEpoch);
        }
        if (_held is { } held)
        {
            return new Snapshot(held.Image.Retain(), held.Image.Width, held.Image.Height, _cursor, _cursorPosition, _cursorVisible, null, _presentationEpoch);
        }
        return new Snapshot(null, _width, _height, _cursor, _cursorPosition, _cursorVisible, null, _presentationEpoch);
    }

    private void Update(Action body)
    {
        Action? wake;
        Action? shownHandler;
        bool wasDirty;
        bool shownChanged;
        lock (_lock)
        {
            body();
            if (HasPictureLocked)
            {
                _held?.Image.Release();
                _held = null;
            }
            wasDirty = _dirty;
            _dirty = true;
            wake = _wakeHandler;
            ShownPicture shown = ShownLocked();
            shownChanged = shown != _shown;
            _shown = shown;
            shownHandler = _shownHandler;
        }
        if (!wasDirty)
        {
            wake?.Invoke();
        }
        if (shownChanged)
        {
            shownHandler?.Invoke();
        }
    }
}

using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private readonly VirtualDisplayRequests _virtualDisplayRequests = new();

    private IReadOnlyList<RemoteDisplay> _displays = [];
    private DisplaySelection _displaySelection = new DisplaySelection.SingleDisplay(1);
    private bool _usesHighPerformance;
    private SessionQuality _quality = SessionQuality.Adaptive;
    private Size _imageSize;
    private ScreenPicture _picture = ScreenPicture.None;
    private bool _isVideo;
    private double _resolutionScale = SessionMemory.DefaultResolutionScale;
    private bool _hdrEnabled;
    private bool _hdrPreference;
    private bool _displaySupportsHdr;
    private ScaleMode _scaleMode = ScaleMode.Fit;
    private bool _isShowingResolution;
    private Size _displayArea;
    private WindowSize? _windowSize;
    private double _displayScale = 1.0;
    private Size _screenSize;
    private int _screenRefreshRate = 60;
    private bool _holdingWindowResize;
    private bool _pendingVirtualDisplayWhileResizing;
    private DisplaySelection? _chosenDisplay;
    private bool _restoresDisplay;
    private bool _highPerformanceStartPending;
    private bool _awaitsVirtualDisplay;
    private bool _awaitsResolutionChange;
    private bool _hasPicture;

    public IReadOnlyList<RemoteDisplay> Displays => _displays;
    public DisplaySelection DisplaySelection => _displaySelection;
    public bool UsesHighPerformance => _usesHighPerformance;
    public SessionQuality Quality => _quality;
    public Size ImageSize => _imageSize;
    public ScreenPicture Picture => _picture;
    public bool HasPicture => _hasPicture;
    public bool IsVideo => _isVideo;
    public double ResolutionScale => _resolutionScale;
    public bool HdrEnabled => _hdrEnabled;
    public WindowSize? RememberedWindowSize => _windowSize;

    public bool DisplaySupportsHdr
    {
        get => _displaySupportsHdr;
        set
        {
            if (_displaySupportsHdr == value)
            {
                return;
            }
            _displaySupportsHdr = value;
            _session?.SetDisplaySupportsHdr(value);
            Notify(nameof(SupportsHdr));
            Notify(nameof(CanUseHdr));
        }
    }

    public ScaleMode ScaleMode
    {
        get => _scaleMode;
        set
        {
            if (_scaleMode == value)
            {
                return;
            }
            _scaleMode = value;
            Notify(nameof(ScaleMode));
        }
    }

    public bool IsShowingResolution
    {
        get => _isShowingResolution;
        set
        {
            if (_isShowingResolution == value)
            {
                return;
            }
            _isShowingResolution = value;
            Notify(nameof(IsShowingResolution));
        }
    }

    public bool WantsVirtualDisplay => _usesHighPerformance || Route.RemoteProtocol == RemoteProtocol.Rdp;
    public bool PictureMatchesWindow => WantsVirtualDisplay && _capabilities.HasFlag(SessionCapabilities.VirtualDisplay);

    public bool SupportsHdr =>
        DecoderCapabilities.Current
            .GetPixelFormats(_networkConfiguration.Chroma, _displaySupportsHdr)
            .HasFlag(DecoderPixelFormats.Yuv444TenBitFullRange);

    public bool CanUseHdr =>
        _usesHighPerformance &&
        _capabilities.HasFlag(SessionCapabilities.HighPerformance) &&
        SupportsHdr;

    private void StartHighPerformanceIfDisplayReady()
    {
        if (!_highPerformanceStartPending ||
            !_usesHighPerformance ||
            _phase is not SessionPhase.ConnectedPhase ||
            !_virtualDisplayRequests.IsIdle)
        {
            return;
        }
        _highPerformanceStartPending = false;
        _session?.StartHighPerformance();
    }

    private void VirtualDisplayDidSettle()
    {
        SetAwaitsVirtualDisplay(false);
        SetAwaitsResolutionChange(false);
        StartHighPerformanceIfDisplayReady();
    }

    private void SetAwaitsVirtualDisplay(bool value)
    {
        if (_awaitsVirtualDisplay == value)
        {
            return;
        }
        _awaitsVirtualDisplay = value;
        Pipeline.SetHoldsVideo(value);
    }

    private void SetAwaitsResolutionChange(bool value)
    {
        if (_awaitsResolutionChange == value)
        {
            return;
        }
        _awaitsResolutionChange = value;
        Pipeline.SetWaitsForDisplay(value);
    }

    internal void HandleScreenChanged(int width, int height, bool video, bool resized)
    {
        _virtualDisplayRequests.FramebufferDidChange(width, height, resized);
        if (_isVideo != video)
        {
            _isVideo = video;
            Notify(nameof(IsVideo));
        }
    }

    private void HandleShownPicture(ScreenPicture picture, int width, int height)
    {
        _picture = picture;
        Notify(nameof(Picture));
        if (picture.Kind == ScreenPictureKind.Current && !_hasPicture)
        {
            _hasPicture = true;
            Notify(nameof(HasPicture));
        }

        var size = new Size(width, height);
        if (size == _imageSize)
        {
            return;
        }
        _imageSize = size;
        Notify(nameof(ImageSize));

        if ((_pointerPosition.X == 0 && _pointerPosition.Y == 0) ||
            _pointerPosition.X >= size.Width ||
            _pointerPosition.Y >= size.Height)
        {
            _pointerPosition = new Point(size.Width * 0.5, size.Height * 0.5);
            Pipeline.SetCursorPosition(_pointerPosition, _remotePointerVisible);
        }
        _screen?.ImageSizeDidChange();
    }

    internal void HandleDisplaysChanged(IReadOnlyList<RemoteDisplay> displays, DisplaySelection selection)
    {
        _displays = displays;
        _displaySelection = selection;
        Notify(nameof(Displays));
        Notify(nameof(DisplaySelection));

        var screen = Pipeline.ScreenSize;
        _virtualDisplayRequests.DisplaysDidChange(displays, screen.Width, screen.Height);

        if (!_restoresDisplay || _chosenDisplay is not { } chosen)
        {
            return;
        }
        _restoresDisplay = false;
        var available = chosen switch
        {
            DisplaySelection.AllDisplays => displays.Count > 1,
            DisplaySelection.SingleDisplay single => displays.Any(d => d.Id == single.Id && !d.IsVirtual),
            _ => false,
        };
        if (available && chosen != selection)
        {
            _displaySelection = chosen;
            Notify(nameof(DisplaySelection));
            _session?.SelectDisplay(chosen);
        }
    }

    internal void FailHighPerformance(MediaFailure failure)
    {
        if (!_usesHighPerformance)
        {
            return;
        }
        var started = _picture.Kind != ScreenPictureKind.None;
        ReleaseAllKeys();
        Teardown();
        Phase = SessionPhase.Failed(new SessionFailure(
            SessionFailureKind.HighPerformance,
            failure.Message,
            MediaKind: failure.Kind,
            MediaStarted: started));
    }

    public void DrawingFailed(Exception? error = null)
    {
        CurrentCredentialPrompt = null;
        ReleaseAllKeys();
        Teardown();
        Phase = SessionPhase.Failed(new SessionFailure(SessionFailureKind.DrawingFailed, error?.Message ?? ""));
    }

    public void SelectDisplay(DisplaySelection selection)
    {
        _displaySelection = selection;
        _chosenDisplay = selection;
        Notify(nameof(DisplaySelection));
        _session?.SelectDisplay(selection);
        RememberState();
    }

    public void SetQuality(SessionQuality newQuality)
    {
        if (newQuality == _quality)
        {
            return;
        }
        _quality = newQuality;
        Notify(nameof(Quality));
        RememberState();
        _session?.SetQuality(newQuality);
    }

    public void SetHdr(bool enabled)
    {
        if (enabled && !CanUseHdr)
        {
            return;
        }
        _hdrPreference = enabled;
        _hdrEnabled = enabled;
        Notify(nameof(HdrEnabled));
        _session?.SetHdr(enabled);
        RememberState();
    }

    internal void VideoDecodingFailed(Exception error, bool hdr)
    {
        if (!hdr || !_hdrEnabled)
        {
            FailHighPerformance(new MediaFailure(MediaFailureKind.Undecodable, error.Message));
            return;
        }
        _hdrPreference = false;
        _hdrEnabled = false;
        Notify(nameof(HdrEnabled));
        _session?.SetHdr(false);
        RememberState();
        CurrentAlert = AlertState.Failure(L.Tr("HDR Turned Off"), error);
    }

    public void SetResolutionScale(double scale)
    {
        var clamped = VirtualDisplayMode.ClampScale(scale);
        if (Math.Abs(clamped - _resolutionScale) < 0.001)
        {
            return;
        }
        _resolutionScale = clamped;
        Notify(nameof(ResolutionScale));
        RememberState();
        RequestVirtualDisplay(holdingPicture: true);
    }

    public void BeginLiveWindowResize()
    {
        _holdingWindowResize = true;
    }

    public void EndLiveWindowResize()
    {
        if (!_holdingWindowResize)
        {
            return;
        }
        _holdingWindowResize = false;
        if (_pendingVirtualDisplayWhileResizing)
        {
            _pendingVirtualDisplayWhileResizing = false;
            RequestVirtualDisplay(holdingPicture: true);
        }
    }

    public void DisplayAreaDidChange(Size area, double scale, Size screen)
    {
        if (area.Width <= 0 || area.Height <= 0)
        {
            return;
        }
        _displayArea = area;
        _displayScale = Math.Max(1.0, scale);
        _screenSize = screen;
        if (_holdingWindowResize)
        {
            _pendingVirtualDisplayWhileResizing = true;
            return;
        }
        RequestVirtualDisplay(holdingPicture: true);
    }

    public void WindowSizeDidChange(WindowSize size)
    {
        if (_windowSize == size || size.Width <= 0 || size.Height <= 0)
        {
            return;
        }
        _windowSize = size;
        RememberState();
    }

    public void ScreenRefreshRateDidChange(int rate)
    {
        if (rate <= 0 || rate == _screenRefreshRate)
        {
            return;
        }
        _screenRefreshRate = rate;
        _session?.SetUpdateRate(rate);
    }

    private void RequestVirtualDisplay(bool holdingPicture = false)
    {
        if ((!_virtualDisplayRequests.IsOpening &&
             (_phase is not SessionPhase.ConnectedPhase || !_capabilities.HasFlag(SessionCapabilities.VirtualDisplay))) ||
            !WantsVirtualDisplay ||
            VirtualDisplayMode.Matching(_displayArea, _displayScale, _resolutionScale) is not { } mode)
        {
            return;
        }
        _virtualDisplayRequests.Request(mode);
        if (holdingPicture && _phase is SessionPhase.ConnectedPhase && !_virtualDisplayRequests.IsIdle)
        {
            SetAwaitsResolutionChange(true);
        }
    }

    public void SetScale(ScaleMode scale) => _screen?.ApplyScale(scale);
}

using System.ComponentModel;
using System.Numerics;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI;
using Microsoft.UI.Composition.Interactions;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed unsafe partial class RemoteScreenControl : UserControl, IInteractionTrackerOwner, IDisposable
{
    private const double MinimumZoom = 0.25;
    private const double PointerMargin = 40.0;
    private const double TouchMargin = 24.0;
    private const double PointsPerLine = 10.0;
    private const double WheelPointsPerZoomDoubling = 100.0;
    private const float TrackerBound = 1e6f;
    private const uint RidInput = 0x10000003u;
    private const uint RimTypeMouse = 0u;
    private const uint RidevRemove = 0x00000001u;
    private const ushort MouseMoveAbsolute = 0x0001;
    private const ushort MouseVirtualDesktop = 0x0002;
    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;
    private const int SmCxDoubleClick = 36;
    private const int SmCyDoubleClick = 37;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;
    private const uint SpiGetWheelScrollLines = 0x0068;
    private const uint SpiGetWheelScrollChars = 0x006C;
    private const uint WheelPageScroll = uint.MaxValue;
    private const nint IdcSizeAll = 32646;

    private static readonly PointerButtons[] MouseButtons = [PointerButtons.Primary, PointerButtons.Secondary, PointerButtons.Middle];

    private enum TrackpadPhase
    {
        Idle,
        Interacting,
        Inertia,
    }

    private sealed record StyledCursor(
        PixelBitmap Source,
        double Scale,
        double BackingScale,
        CursorStyle Style,
        CursorShape Shape,
        NativeCursor? Native) : IDisposable
    {
        public void Dispose() => Native?.Dispose();
    }

    private readonly Dictionary<uint, (long Id, Point Location)> _touchContacts = [];
    private readonly Dictionary<uint, Point> _gestureTouches = [];

    private SessionController _controller = null!;
    private ScreenPresenter _presenter = null!;
    private ScreenDrag _screenDrag = null!;
    private ScreenDrop _screenDrop = null!;
    private InteractionTracker? _tracker;
    private StyledCursor? _remoteCursor;
    private bool _remoteCursorVisible = true;
    private bool _systemShowsRemoteCursor;

    private nint _hwnd;
    private Func<bool> _isWindowActive = static () => false;
    private Func<bool> _canCaptureInput = static () => false;
    private Func<bool> _isWindowMaximized = static () => false;

    private bool _inLiveResize;
    private bool _disposed;

    private double _zoom = 1.0;
    private Point? _viewportCenter;
    private (Size Area, double Scale, Size Screen)? _reportedDisplay;
    private Size? _shapedImageSize;
    private bool _keepsRememberedSize;

    private Point? _systemPointerLocation;
    private PointerButtons _mouseButtons = PointerButtons.None;
    private PointerButtons _clickedButtons = PointerButtons.None;
    private (PointerButtons Button, ulong Time, Point Location, int Count)? _lastClick;
    private Point? _panStart;
    private Point _scrollRemainder;
    private long _lastTouchId;
    private (double Distance, Point Midpoint, bool SentBegan)? _activePinch;

    private TrackpadPhase _trackpadPhase;
    private Vector3 _trackerPosition;
    private float _trackerScale = 1;
    private bool _scrollStarted;
    private bool _scrollUsesPhases;
    private bool _scrollPansView;
    private bool _magnifyStarted;
    private bool _magnifyGoesToMac;

    private bool _locksPointer;
    private bool _isPointerLocked;
    private bool _isPointerReleased;
    private bool _rawInputRegistered;
    private (int X, int Y)? _lastAbsoluteRaw;
    private EventModifiers _releaseChordFlags = EventModifiers.None;
    private bool _releaseChordSpoiled;

    public RemoteScreenControl()
    {
        InitializeComponent();
    }

    public event Action<Size>? RequestWindowAspectResize;

    public ScreenRenderer? Renderer => _presenter.Renderer;

    public nint WindowHandle => _hwnd;

    internal Size ViewSize => new(ActualWidth, ActualHeight);

    internal double DisplayScale => FitScale(ViewSize) * _zoom;

    internal Rect ImageRect => ComputeImageRect(new Rect(0, 0, ActualWidth, ActualHeight));

    private double BackingScale
    {
        get
        {
            var scale = XamlRoot?.RasterizationScale ?? SwapChain.CompositionScaleX;
            return scale > 0 ? scale : 1.0;
        }
    }

    private Size EffectiveImageSize =>
        _controller.ImageSize is { Width: > 0, Height: > 0 } size ? size : new Size(16, 10);

    private double ActualSizeZoom => 1.0 / BackingScale / FitScale(ViewSize);

    private double MaximumZoom => Math.Max(4.0, 8.0 / BackingScale / FitScale(ViewSize));

    private bool MagnifiesRemotely =>
        _controller.SendsGesturesToMac && !_controller.IsZoomModeOn;

    private bool SystemShowsRemoteCursor =>
        _systemPointerLocation is { } location &&
        !_isPointerLocked &&
        !_controller.IsZoomModeOn &&
        _controller.IsControlling &&
        _isWindowActive() &&
        ImageRect.Contains(location);

    private bool ShouldLockPointer =>
        _locksPointer &&
        !_isPointerReleased &&
        _isWindowActive() &&
        _canCaptureInput() &&
        !_disposed &&
        ActualWidth > 0 &&
        ActualHeight > 0;

    public void Attach(
        SessionController controller,
        nint hwnd,
        Func<bool> isWindowActive,
        Func<bool> canCaptureInput,
        Func<bool> isWindowMaximized)
    {
        _controller = controller;
        _hwnd = hwnd;
        _isWindowActive = isWindowActive;
        _canCaptureInput = canCaptureInput;
        _isWindowMaximized = isWindowMaximized;
        _keepsRememberedSize = controller.RememberedWindowSize is not null;
        AutomationProperties.SetName(this, L.Tr("Screen of {0}", controller.Title));

        _screenDrag = new ScreenDrag(controller);
        _screenDrop = new ScreenDrop(this, controller, _screenDrag);
        _presenter = new ScreenPresenter(this, controller, SwapChain);
        controller.AttachScreen(this);

        var visual = ElementCompositionPreview.GetElementVisual(this);
        _tracker = InteractionTracker.CreateWithOwner(visual.Compositor, this);
        _tracker.MinPosition = new Vector3(-TrackerBound);
        _tracker.MaxPosition = new Vector3(TrackerBound);
        _tracker.MinScale = 0.01f;
        _tracker.MaxScale = 100f;
        var source = VisualInteractionSource.Create(visual);
        source.ManipulationRedirectionMode = VisualInteractionSourceRedirectionMode.CapableTouchpadOnly;
        source.PositionXSourceMode = InteractionSourceMode.EnabledWithInertia;
        source.PositionYSourceMode = InteractionSourceMode.EnabledWithInertia;
        source.ScaleSourceMode = InteractionSourceMode.EnabledWithoutInertia;
        _tracker.InteractionSources.Add(source);

        controller.PropertyChanged += OnControllerPropertyChanged;
        AppSettings.Shared.PropertyChanged += OnSettingsPropertyChanged;
        CursorThemeStore.Shared.PropertyChanged += OnCursorThemesChanged;
        CursorThemeStore.Shared.FrameDecoded += InvalidateThemedCursor;
        UpdateAutomationStatus();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        SetPointerLocked(false);
        CancelAllTouches();

        _controller.AttachScreen(null);
        _controller.PropertyChanged -= OnControllerPropertyChanged;
        AppSettings.Shared.PropertyChanged -= OnSettingsPropertyChanged;
        CursorThemeStore.Shared.PropertyChanged -= OnCursorThemesChanged;
        CursorThemeStore.Shared.FrameDecoded -= InvalidateThemedCursor;

        _screenDrop.Dispose();
        _tracker?.Dispose();
        _tracker = null;

        _remoteCursor?.Dispose();
        _remoteCursor = null;

        _presenter.Dispose();
    }

    public void FocusInput()
    {
        if (!_disposed)
        {
            Focus(FocusState.Programmatic);
        }
    }

    public void SetOccluded(bool occluded)
    {
        if (occluded)
        {
            SetPointerLocked(false);
        }
        _presenter.SetOccluded(occluded);
    }

    public void SetLocksPointer(bool locks)
    {
        if (!_controller.IsPointerLockOn)
        {
            _isPointerReleased = false;
        }
        if (_locksPointer == locks && _isPointerLocked == ShouldLockPointer)
        {
            return;
        }
        _locksPointer = locks;
        UpdatePointerLock();
    }

    public void TrackReleaseChord(WinKeyEvent keyEvent)
    {
        var modifiers = keyEvent.Modifiers;
        if (!keyEvent.IsModifier)
        {
            if (keyEvent.IsKeyDown && !modifiers.IsEmpty)
            {
                _releaseChordSpoiled = true;
            }
            return;
        }

        var chord = KeyShortcuts.Shared.PointerRelease;
        var detected = !chord.IsEmpty &&
                       _releaseChordFlags == chord &&
                       modifiers != chord &&
                       chord.Contains(modifiers) &&
                       !_releaseChordSpoiled;
        _releaseChordFlags = modifiers;
        if (modifiers.IsEmpty)
        {
            _releaseChordSpoiled = false;
        }
        else if (detected || !chord.Contains(modifiers))
        {
            _releaseChordSpoiled = true;
        }

        if (detected && _isPointerLocked)
        {
            _isPointerReleased = true;
            UpdatePointerLock();
        }
    }

    public void HandleWindowActivationChanged(bool active)
    {
        _releaseChordFlags = EventModifiers.None;
        _releaseChordSpoiled = false;
        if (active)
        {
            UpdatePointerLock();
            RefreshCursor();
            FocusInput();
            return;
        }

        if (_isPointerLocked)
        {
            _isPointerReleased = true;
        }
        SetPointerLocked(false);
        CancelAllTouches();
        _gestureTouches.Clear();
        EndPinchGesture(cancelled: true);
        EndMagnify(cancelled: true);
        EndScroll(default, cancelled: true);

        _mouseButtons = PointerButtons.None;
        ReleaseClickedButtons();
        _panStart = null;
        _scrollRemainder = default;
        _systemPointerLocation = null;
        _controller.PointerLeftScreen();
        _presenter.SetNeedsRender();
    }

    public void HandleFullScreenChanged()
    {
        _reportedDisplay = null;
        ReportDisplayArea();
        UpdatePointerLock();
        UpdateCursorClipRect();
        _presenter.SetNeedsRender();
    }

    public void NotifyWindowMovedOrMonitorChanged()
    {
        UpdateCursorClipRect();
        OnBackingPropertiesChanged();
    }

    public void NotifyLiveResizeStarted()
    {
        _inLiveResize = true;
    }

    public void NotifyLiveResizeEnded()
    {
        _inLiveResize = false;
        ReportDisplayArea();
    }

    public void ImageSizeDidChange()
    {
        ApplyScale(_controller.ScaleMode);
        ClampCenter();
        ShapeWindowToAspect();
    }

    public void ApplyScale(ScaleMode scale)
    {
        switch (scale)
        {
            case ScaleMode.Fit:
                _zoom = 1.0;
                _viewportCenter = null;
                break;

            case ScaleMode.ActualSize:
                var anchor = _controller.PointerPosition;
                _zoom = ActualSizeZoom;
                _viewportCenter = null;
                var centered = ImagePoint(new Point(ActualWidth * 0.5, ActualHeight * 0.5));
                var displayScale = DisplayScale;
                var image = EffectiveImageSize;
                _viewportCenter = new Point(
                    image.Width * displayScale > ActualWidth ? anchor.X : centered.X,
                    image.Height * displayScale > ActualHeight ? anchor.Y : centered.Y);
                ClampCenter();
                break;
        }

        _controller.ScaleMode = scale;
        _presenter.SetNeedsRender();
    }

    public Point ImagePoint(Point viewPoint)
    {
        var rect = ImageRect;
        var scale = DisplayScale;
        return new Point((viewPoint.X - rect.X) / scale, (viewPoint.Y - rect.Y) / scale);
    }

    public bool TryApplyWin32Cursor()
    {
        if (_isPointerLocked)
        {
            _ = Win32.SetCursor(0);
            return true;
        }
        if (_systemPointerLocation is null)
        {
            return false;
        }

        if (_controller.IsZoomModeOn)
        {
            _ = Win32.SetCursor(Win32.LoadCursorW(0, _panStart is not null ? IdcSizeAll : Win32.IdcHand));
        }
        else if (!SystemShowsRemoteCursor)
        {
            _ = Win32.SetCursor(Win32.LoadCursorW(0, Win32.IdcArrow));
        }
        else if (!_remoteCursorVisible)
        {
            _ = Win32.SetCursor(0);
        }
        else
        {
            _ = Win32.SetCursor(_remoteCursor?.Native?.Handle is { } handle and not 0 ? handle : Win32.LoadCursorW(0, Win32.IdcArrow));
        }
        return true;
    }

    public void HandleRawMouseInput(nint lParam)
    {
        if (!_isPointerLocked || lParam == 0)
        {
            return;
        }

        uint size = 0;
        if (Win32.GetRawInputData(lParam, RidInput, null, ref size, (uint)sizeof(RawInputHeader)) == unchecked((uint)-1) ||
            size < sizeof(RawInputHeader) + sizeof(RawMouse))
        {
            return;
        }

        Span<byte> buffer = size <= 256 ? stackalloc byte[(int)size] : new byte[size];
        fixed (byte* pointer = buffer)
        {
            var copied = Win32.GetRawInputData(lParam, RidInput, pointer, ref size, (uint)sizeof(RawInputHeader));
            if (copied == unchecked((uint)-1) ||
                copied < sizeof(RawInputHeader) + sizeof(RawMouse) ||
                ((RawInputHeader*)pointer)->Type != RimTypeMouse)
            {
                return;
            }

            var mouse = *(RawMouse*)(pointer + sizeof(RawInputHeader));
            double dx;
            double dy;
            if ((mouse.Flags & MouseMoveAbsolute) != 0)
            {
                var virtualDesktop = (mouse.Flags & MouseVirtualDesktop) != 0;
                var spanWidth = Math.Max(1, Win32.GetSystemMetrics(virtualDesktop ? SmCxVirtualScreen : SmCxScreen));
                var spanHeight = Math.Max(1, Win32.GetSystemMetrics(virtualDesktop ? SmCyVirtualScreen : SmCyScreen));
                var x = (int)Math.Round(mouse.LastX / 65535.0 * spanWidth);
                var y = (int)Math.Round(mouse.LastY / 65535.0 * spanHeight);
                var previous = _lastAbsoluteRaw;
                _lastAbsoluteRaw = (x, y);
                if (previous is not { } last)
                {
                    return;
                }
                dx = x - last.X;
                dy = y - last.Y;
            }
            else
            {
                _lastAbsoluteRaw = null;
                dx = mouse.LastX;
                dy = mouse.LastY;
            }
            if (dx == 0 && dy == 0)
            {
                return;
            }

            var backing = BackingScale;
            var delta = ImageDelta(new Point(dx / backing, dy / backing));
            var position = _controller.PointerPosition;
            _controller.MovePointer(new Point(position.X + delta.X, position.Y + delta.Y));
            KeepPointerVisible();
            RecenterLockedSystemCursor();
        }
    }

    internal CursorShape? DrawnCursor(CursorShape? shape, bool visible, double cursorScale)
    {
        var changed = visible != _remoteCursorVisible;
        _remoteCursorVisible = visible;

        if (shape is not null)
        {
            var backingScale = BackingScale;
            var style = AppSettings.Shared.CursorStyle;
            if (_remoteCursor is not { } cached ||
                !ReferenceEquals(shape.Image, cached.Source) ||
                Math.Abs(cursorScale - cached.Scale) > 0.0005 ||
                Math.Abs(backingScale - cached.BackingScale) > 0.0005 ||
                style != cached.Style)
            {
                _remoteCursor?.Dispose();
                var styled = shape.Styled(style, cursorScale, backingScale);
                _remoteCursor = new StyledCursor(
                    Source: shape.Image,
                    Scale: cursorScale,
                    BackingScale: backingScale,
                    Style: style,
                    Shape: styled,
                    Native: NativeCursor.Create(styled, cursorScale * backingScale));
                changed = true;
            }
        }
        else if (_remoteCursor is not null)
        {
            _remoteCursor.Dispose();
            _remoteCursor = null;
            changed = true;
        }

        if (changed)
        {
            RefreshCursor();
        }
        _systemShowsRemoteCursor = SystemShowsRemoteCursor;
        return _systemShowsRemoteCursor ? null : _remoteCursor?.Shape;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        XamlRoot.Changed -= OnXamlRootChanged;
        XamlRoot.Changed += OnXamlRootChanged;
        ReportDisplayArea();
        _presenter.SetNeedsRender();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is not null)
        {
            XamlRoot.Changed -= OnXamlRootChanged;
        }
        SetPointerLocked(false);
        _presenter.Pause();
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => OnBackingPropertiesChanged();

    private void OnCompositionScaleChanged(SwapChainPanel sender, object args) => OnBackingPropertiesChanged();

    private void OnBackingPropertiesChanged()
    {
        InvalidateRemoteCursor();
        ReportDisplayArea();
        RefitViewport();
        _presenter.SetNeedsRender();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        RefitViewport();
        if (!_inLiveResize)
        {
            ReportDisplayArea();
        }
        UpdateCursorClipRect();
        _presenter.SetNeedsRender();
    }

    private void UpdateAutomationStatus() =>
        AutomationProperties.SetItemStatus(this, _controller.Mode == SessionMode.Control ? L.Tr("Controlling") : L.Tr("Observing"));

    private void OnControllerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case "":
            case nameof(SessionController.Mode):
            case nameof(SessionController.IsControlling):
                UpdateAutomationStatus();
                RefreshCursor();
                UpdatePointerLock();
                if (!_controller.TouchesNatively)
                {
                    CancelAllTouches();
                }
                break;

            case nameof(SessionController.IsZoomModeOn):
                if (_controller.IsZoomModeOn)
                {
                    CancelAllTouches();
                }
                _panStart = null;
                RefreshCursor();
                UpdatePointerLock();
                break;

            case nameof(SessionController.TouchesNatively):
                if (!_controller.TouchesNatively)
                {
                    CancelAllTouches();
                }
                break;

            case nameof(SessionController.HdrEnabled):
            case nameof(SessionController.CanUseHdr):
            case nameof(SessionController.ResolutionScale):
            case nameof(SessionController.PictureMatchesWindow):
                _presenter.SetNeedsRender();
                break;

            case nameof(SessionController.RemotePointerVisible):
                _remoteCursorVisible = _controller.RemotePointerVisible;
                RefreshCursor();
                _presenter.SetNeedsRender();
                break;
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.CursorStyle))
        {
            _controller.RefreshCursorStyle();
            InvalidateRemoteCursor();
        }
    }

    private void OnCursorThemesChanged(object? sender, PropertyChangedEventArgs e) => InvalidateThemedCursor();

    private void InvalidateThemedCursor()
    {
        if (AppSettings.Shared.CursorStyle is CursorStyle.ThemeCursor)
        {
            InvalidateRemoteCursor();
        }
    }

    private void InvalidateRemoteCursor()
    {
        _remoteCursor?.Dispose();
        _remoteCursor = null;
        RefreshCursor();
        _presenter.SetNeedsRender();
    }

    private void RefreshCursor()
    {
        if (_systemPointerLocation is null || _isPointerLocked)
        {
            return;
        }
        _ = TryApplyWin32Cursor();
        if (SystemShowsRemoteCursor != _systemShowsRemoteCursor)
        {
            _presenter.SetNeedsRender();
        }
    }

    private void ReportDisplayArea()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var area = ViewSize;
        var scale = BackingScale;
        var monitor = DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_hwnd), DisplayAreaFallback.Nearest).OuterBounds;
        var screen = new Size(monitor.Width / scale, monitor.Height / scale);
        if (_reportedDisplay != (area, scale, screen))
        {
            _reportedDisplay = (area, scale, screen);
            _controller.DisplayAreaDidChange(area, scale, screen);
        }

        if (!_controller.IsFullScreen && !_isWindowMaximized() && !_inLiveResize)
        {
            _controller.WindowSizeDidChange(new WindowSize(area.Width, area.Height));
        }
    }

    private void ShapeWindowToAspect()
    {
        var size = _controller.ImageSize;
        if (size.Width <= 0 ||
            size.Height <= 0 ||
            size == _shapedImageSize ||
            _controller.ScaleMode != ScaleMode.Fit ||
            _controller.PictureMatchesWindow ||
            _controller.IsFullScreen ||
            _isWindowMaximized() ||
            _inLiveResize ||
            ActualWidth <= 0 ||
            ActualHeight <= 0)
        {
            return;
        }

        _shapedImageSize = size;
        if (_keepsRememberedSize)
        {
            _keepsRememberedSize = false;
            return;
        }

        RequestWindowAspectResize?.Invoke(new Size(ActualWidth, ActualWidth * size.Height / size.Width));
    }

    private double FitScale(Size area)
    {
        if (area.Width <= 0 || area.Height <= 0)
        {
            return 1.0;
        }
        var image = EffectiveImageSize;
        var scale = Math.Min(area.Width / image.Width, area.Height / image.Height);
        var devicePixels = scale * BackingScale;
        return devicePixels is >= 1.0 and < 1.01 ? 1.0 / BackingScale : scale;
    }

    private Rect ComputeImageRect(Rect area)
    {
        var image = EffectiveImageSize;
        var scale = FitScale(new Size(area.Width, area.Height)) * _zoom;
        var width = image.Width * scale;
        var height = image.Height * scale;
        var midX = area.X + (area.Width * 0.5);
        var midY = area.Y + (area.Height * 0.5);

        double originX;
        double originY;
        if (_viewportCenter is { } center)
        {
            originX = midX - (center.X * scale);
            originY = midY - (center.Y * scale);
        }
        else
        {
            originX = midX - (width * 0.5);
            originY = midY - (height * 0.5);
        }

        var backing = BackingScale;
        originX = Math.Round(originX * backing) / backing;
        originY = Math.Round(originY * backing) / backing;
        return new Rect(originX, originY, width, height);
    }

    private Point ViewPoint(Point imagePoint)
    {
        var rect = ImageRect;
        var scale = DisplayScale;
        return new Point(rect.X + (imagePoint.X * scale), rect.Y + (imagePoint.Y * scale));
    }

    private Point ImageDelta(Point viewDelta)
    {
        var scale = DisplayScale;
        return new Point(viewDelta.X / scale, viewDelta.Y / scale);
    }

    private void RefitViewport()
    {
        if (_controller.ScaleMode == ScaleMode.ActualSize)
        {
            ApplyScale(ScaleMode.ActualSize);
        }
        ClampCenter();
    }

    private void ClampCenter()
    {
        if (_viewportCenter is not { } center || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var scale = DisplayScale;
        var image = EffectiveImageSize;

        static double ClampAxis(double axisCenter, double imageLength, double viewLength, double axisScale)
        {
            var drawn = imageLength * axisScale;
            var middle = viewLength * 0.5;
            var minOrigin = drawn > viewLength ? viewLength - drawn : 0;
            var maxOrigin = drawn > viewLength ? 0 : viewLength - drawn;
            var origin = Math.Clamp(middle - (axisCenter * axisScale), minOrigin, maxOrigin);
            return (middle - origin) / axisScale;
        }

        _viewportCenter = new Point(
            ClampAxis(center.X, image.Width, ActualWidth, scale),
            ClampAxis(center.Y, image.Height, ActualHeight, scale));
    }

    private void ShiftViewport(Point viewDelta)
    {
        var center = ImagePoint(new Point(ActualWidth * 0.5, ActualHeight * 0.5));
        var delta = ImageDelta(viewDelta);
        _viewportCenter = new Point(center.X + delta.X, center.Y + delta.Y);
        ClampCenter();
        _presenter.SetNeedsRender();
    }

    private void ToggleZoom(Point viewPoint)
    {
        if (_controller.ScaleMode != ScaleMode.Fit)
        {
            ApplyScale(ScaleMode.Fit);
        }
        else
        {
            SetZoom(Math.Max(ActualSizeZoom, 2.0), ImagePoint(viewPoint), viewPoint);
        }
    }

    private void SetZoom(double zoom, Point imageAnchor, Point viewAnchor)
    {
        _zoom = Math.Clamp(zoom, MinimumZoom, MaximumZoom);
        var delta = ImageDelta(new Point((ActualWidth * 0.5) - viewAnchor.X, (ActualHeight * 0.5) - viewAnchor.Y));
        _viewportCenter = new Point(imageAnchor.X + delta.X, imageAnchor.Y + delta.Y);
        ClampCenter();

        _controller.ScaleMode = Math.Abs(_zoom - 1.0) < 0.01
            ? ScaleMode.Fit
            : Math.Abs(_zoom - ActualSizeZoom) < 0.01 ? ScaleMode.ActualSize : ScaleMode.Custom;
        _presenter.SetNeedsRender();
    }

    private void KeepPointerVisible()
    {
        if (_zoom <= 1.01 || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var point = ViewPoint(_controller.PointerPosition);
        var insetX = Math.Min(80.0, ActualWidth * 0.25);
        var insetY = Math.Min(80.0, ActualHeight * 0.25);
        var shiftX = point.X < insetX ? point.X - insetX : point.X > ActualWidth - insetX ? point.X - (ActualWidth - insetX) : 0;
        var shiftY = point.Y < insetY ? point.Y - insetY : point.Y > ActualHeight - insetY ? point.Y - (ActualHeight - insetY) : 0;
        if (shiftX != 0 || shiftY != 0)
        {
            ShiftViewport(new Point(shiftX, shiftY));
        }
    }

    private void UpdatePointerLock() => SetPointerLocked(ShouldLockPointer);

    private void SetPointerLocked(bool locked)
    {
        if (locked == _isPointerLocked)
        {
            return;
        }

        _isPointerLocked = locked;
        _controller.IsPointerLocked = locked;
        _lastAbsoluteRaw = null;

        if (locked)
        {
            if (_systemPointerLocation is { } location && ImageRect.Contains(location))
            {
                _controller.MovePointer(ImagePoint(location));
            }
            _systemPointerLocation = null;
            RegisterRawMouse(true);
            UpdateCursorClipRect();
            RecenterLockedSystemCursor();
            _ = Win32.SetCursor(0);
        }
        else
        {
            RegisterRawMouse(false);
            _ = Win32.ClipCursor(null);
            var target = ViewPoint(_controller.PointerPosition);
            if (new Rect(0, 0, ActualWidth, ActualHeight).Contains(target))
            {
                var point = ScreenPoint(target);
                _ = Win32.SetCursorPos(point.X, point.Y);
                _systemPointerLocation = target;
            }
            RefreshCursor();
            ReleaseClickedButtons();
        }

        _presenter.SetNeedsRender();
    }

    private void RegisterRawMouse(bool enable)
    {
        if (enable == _rawInputRegistered)
        {
            return;
        }

        var device = new RawInputDevice
        {
            UsagePage = 0x01,
            Usage = 0x02,
            Flags = enable ? 0u : RidevRemove,
            Target = enable ? _hwnd : 0,
        };
        if (Win32.RegisterRawInputDevices(in device, 1, (uint)sizeof(RawInputDevice)) || !enable)
        {
            _rawInputRegistered = enable;
        }
    }

    private void UpdateCursorClipRect()
    {
        if (!_isPointerLocked || ScreenBounds() is not { } bounds)
        {
            return;
        }
        var insetX = Math.Min(8, Math.Max(0, (bounds.Right - bounds.Left - 4) / 2));
        var insetY = Math.Min(8, Math.Max(0, (bounds.Bottom - bounds.Top - 4) / 2));
        var clip = new NativeRect
        {
            Left = bounds.Left + insetX,
            Top = bounds.Top + insetY,
            Right = Math.Max(bounds.Left + insetX + 1, bounds.Right - insetX),
            Bottom = Math.Max(bounds.Top + insetY + 1, bounds.Bottom - insetY),
        };
        _ = Win32.ClipCursor(&clip);
    }

    private void RecenterLockedSystemCursor()
    {
        if (!_isPointerLocked || ScreenBounds() is not { } bounds)
        {
            return;
        }
        var centerX = (bounds.Left + bounds.Right) / 2;
        var centerY = (bounds.Top + bounds.Bottom) / 2;
        if (Win32.GetCursorPos(out var current) && (Math.Abs(current.X - centerX) > 24 || Math.Abs(current.Y - centerY) > 24))
        {
            _ = Win32.SetCursorPos(centerX, centerY);
        }
    }

    private NativePoint ScreenPoint(Point viewPoint)
    {
        var root = TransformToVisual(null).TransformPoint(viewPoint);
        var scale = BackingScale;
        var point = new NativePoint { X = (int)Math.Round(root.X * scale), Y = (int)Math.Round(root.Y * scale) };
        _ = Win32.ClientToScreen(_hwnd, ref point);
        return point;
    }

    private NativeRect? ScreenBounds()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0 || XamlRoot is null)
        {
            return null;
        }
        var topLeft = ScreenPoint(new Point(0, 0));
        var bottomRight = ScreenPoint(new Point(ActualWidth, ActualHeight));
        return new NativeRect
        {
            Left = topLeft.X,
            Top = topLeft.Y,
            Right = Math.Max(topLeft.X + 1, bottomRight.X),
            Bottom = Math.Max(topLeft.Y + 1, bottomRight.Y),
        };
    }

    private void ReleaseClickedButtons()
    {
        if (_clickedButtons == PointerButtons.None)
        {
            return;
        }
        var released = _clickedButtons;
        _clickedButtons = PointerButtons.None;
        _controller.Release(released);
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch || _isPointerLocked)
        {
            return;
        }
        _systemPointerLocation = e.GetCurrentPoint(this).Position;
        RefreshCursor();
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            HandleTouchMoved(e);
            return;
        }

        var point = e.GetCurrentPoint(this);
        UpdateMouseButtons(e, point);

        var location = point.Position;
        if (_isPointerLocked)
        {
            return;
        }
        _systemPointerLocation = location;

        if (_clickedButtons == PointerButtons.Primary &&
            !new Rect(0, 0, ActualWidth, ActualHeight).Contains(location) &&
            _controller.TakeRemoteDrag() is { } offer)
        {
            _controller.CancelRemoteDrag();
            _clickedButtons = PointerButtons.None;
            ReleasePointerCapture(e.Pointer);
            var pixelsPerImagePixel = DisplayScale * BackingScale;
            UiDispatcher.Post(() =>
            {
                if (!_disposed)
                {
                    _screenDrag.DragOut(offer, _hwnd, pixelsPerImagePixel);
                }
            });
            e.Handled = true;
            return;
        }

        if (_panStart is { } panOrigin)
        {
            ShiftViewport(new Point(panOrigin.X - location.X, panOrigin.Y - location.Y));
            _panStart = location;
            e.Handled = true;
            return;
        }

        RefreshCursor();
        if (_controller.IsZoomModeOn)
        {
            return;
        }

        if (_clickedButtons != PointerButtons.None || InflateRect(ImageRect, PointerMargin).Contains(location))
        {
            _controller.MovePointer(ImagePoint(location));
        }
        else
        {
            _controller.PointerLeftScreen();
        }
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch || _isPointerLocked)
        {
            return;
        }

        var location = e.GetCurrentPoint(this).Position;

        var movedPointer = false;
        if (_isWindowActive() &&
            _systemPointerLocation is { } previous &&
            _controller.IsControlling &&
            _clickedButtons == PointerButtons.None &&
            _panStart is null &&
            !_controller.IsZoomModeOn)
        {
            var activeRect = InflateRect(ImageRect, PointerMargin);
            if (!new Rect(0, 0, ActualWidth, ActualHeight).Contains(location) &&
                (activeRect.Contains(previous) || activeRect.Contains(location)))
            {
                _controller.MovePointer(ImagePoint(location));
                movedPointer = true;
            }
        }

        _systemPointerLocation = null;
        if (_clickedButtons == PointerButtons.None)
        {
            _controller.PointerLeftScreen();
        }
        if (movedPointer || _systemShowsRemoteCursor)
        {
            _presenter.SetNeedsRender();
        }
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            HandleTouchPressed(e);
            return;
        }
        if (!_releaseChordFlags.IsEmpty)
        {
            _releaseChordSpoiled = true;
        }
        UpdateMouseButtons(e, e.GetCurrentPoint(this));
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            HandleTouchReleased(e);
            return;
        }
        UpdateMouseButtons(e, e.GetCurrentPoint(this));
    }

    private void OnPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Touch)
        {
            _mouseButtons = PointerButtons.None;
        }
        HandlePointerAborted(e);
    }

    private void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_screenDrag.IsDragging)
        {
            HandlePointerAborted(e);
        }
    }

    private void HandlePointerAborted(PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            HandleTouchCanceled(e.Pointer.PointerId);
            return;
        }

        if (_panStart is not null)
        {
            _panStart = null;
            RefreshCursor();
        }
        ReleaseClickedButtons();
    }

    private void UpdateMouseButtons(PointerRoutedEventArgs e, PointerPoint point)
    {
        var properties = point.Properties;
        var buttons = (properties.IsLeftButtonPressed ? PointerButtons.Primary : PointerButtons.None) |
                      (properties.IsRightButtonPressed ? PointerButtons.Secondary : PointerButtons.None) |
                      (properties.IsMiddleButtonPressed ? PointerButtons.Middle : PointerButtons.None);
        var released = _mouseButtons & ~buttons;
        var pressed = buttons & ~_mouseButtons;
        if (released == PointerButtons.None && pressed == PointerButtons.None)
        {
            return;
        }
        _mouseButtons = buttons;

        foreach (var button in MouseButtons)
        {
            if (released.HasFlag(button))
            {
                ButtonReleased(button);
            }
        }
        foreach (var button in MouseButtons)
        {
            if (pressed.HasFlag(button))
            {
                ButtonPressed(button, point);
            }
        }

        if (_clickedButtons != PointerButtons.None || _panStart is not null)
        {
            CapturePointer(e.Pointer);
        }
        else
        {
            ReleasePointerCapture(e.Pointer);
        }
        e.Handled = true;
    }

    private void ButtonReleased(PointerButtons button)
    {
        if (button == PointerButtons.Primary && _panStart is not null)
        {
            _panStart = null;
            RefreshCursor();
        }
        if (!_clickedButtons.HasFlag(button))
        {
            return;
        }
        _clickedButtons &= ~button;
        _controller.Release(button);
    }

    private void ButtonPressed(PointerButtons button, PointerPoint point)
    {
        var location = point.Position;
        var clickCount = ClickCount(button, point);
        _controller.StopScrollMomentum();
        FocusInput();

        if (_isPointerReleased && _locksPointer && ImageRect.Contains(location))
        {
            _isPointerReleased = false;
            UpdatePointerLock();
        }

        if (_controller.IsZoomModeOn && !_isPointerLocked)
        {
            if (button != PointerButtons.Primary)
            {
                return;
            }
            if (clickCount == 2)
            {
                ToggleZoom(location);
            }
            else
            {
                _panStart = location;
                RefreshCursor();
            }
            return;
        }

        if (!_isPointerLocked)
        {
            if (_clickedButtons == PointerButtons.None && !InflateRect(ImageRect, PointerMargin).Contains(location))
            {
                return;
            }
            _controller.MovePointer(ImagePoint(location));
        }
        _clickedButtons |= button;
        _controller.Press(button, clickCount);
    }

    private int ClickCount(PointerButtons button, PointerPoint point)
    {
        var location = point.Position;
        var scale = BackingScale;
        var count = _lastClick is { } last &&
                    last.Button == button &&
                    point.Timestamp - last.Time <= Win32.GetDoubleClickTime() * 1000UL &&
                    Math.Abs(location.X - last.Location.X) * scale <= Win32.GetSystemMetrics(SmCxDoubleClick) / 2.0 &&
                    Math.Abs(location.Y - last.Location.Y) * scale <= Win32.GetSystemMetrics(SmCyDoubleClick) / 2.0
            ? last.Count + 1
            : 1;
        _lastClick = (button, point.Timestamp, location, count);
        return count;
    }

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        var notches = point.Properties.MouseWheelDelta / 120.0;
        if (notches == 0)
        {
            return;
        }
        e.Handled = true;

        uint amount = 3;
        if (point.Properties.IsHorizontalMouseWheel)
        {
            _ = Win32.SystemParametersInfoW(SpiGetWheelScrollChars, 0, &amount, 0);
            if (!_controller.IsZoomModeOn)
            {
                SendScroll(new Point(-notches * amount * PointsPerLine, 0));
            }
            return;
        }

        _ = Win32.SystemParametersInfoW(SpiGetWheelScrollLines, 0, &amount, 0);
        var points = amount == WheelPageScroll ? notches * ActualHeight : notches * amount * PointsPerLine;
        if (_controller.IsZoomModeOn)
        {
            var location = point.Position;
            SetZoom(_zoom * Math.Pow(2.0, points / WheelPointsPerZoomDoubling), ImagePoint(location), location);
            return;
        }
        SendScroll(new Point(0, points));
    }

    private void SendScroll(Point delta)
    {
        _scrollRemainder = new Point(_scrollRemainder.X + delta.X, _scrollRemainder.Y + delta.Y);
        var sendX = Math.Truncate(_scrollRemainder.X);
        var sendY = Math.Truncate(_scrollRemainder.Y);
        if (sendX == 0 && sendY == 0)
        {
            return;
        }
        _scrollRemainder = new Point(_scrollRemainder.X - sendX, _scrollRemainder.Y - sendY);
        _controller.Scroll(ImageDelta(new Point(sendX, sendY)));
    }

    void IInteractionTrackerOwner.InteractingStateEntered(InteractionTracker sender, InteractionTrackerInteractingStateEnteredArgs args)
    {
        _trackerPosition = sender.Position;
        _trackerScale = sender.Scale;
        _trackpadPhase = TrackpadPhase.Interacting;
        _controller.StopScrollMomentum();
        _scrollStarted = false;
        _magnifyStarted = false;
        _scrollUsesPhases = _controller.SendsGesturesToMac;
        _scrollPansView = _controller.IsZoomModeOn;
        _magnifyGoesToMac = MagnifiesRemotely;
        _scrollRemainder = default;
    }

    void IInteractionTrackerOwner.ValuesChanged(InteractionTracker sender, InteractionTrackerValuesChangedArgs args)
    {
        var moved = args.Position - _trackerPosition;
        var ratio = args.Scale / _trackerScale;
        _trackerPosition = args.Position;
        _trackerScale = args.Scale;
        if (_trackpadPhase == TrackpadPhase.Idle || _disposed)
        {
            return;
        }

        if (ratio != 1)
        {
            if (_trackpadPhase == TrackpadPhase.Interacting)
            {
                TrackpadMagnified(ratio - 1);
            }
            return;
        }

        var delta = new Point(-moved.X, -moved.Y);
        if (delta == default)
        {
            return;
        }
        if (_trackpadPhase == TrackpadPhase.Inertia)
        {
            SendScroll(delta);
        }
        else if (_scrollPansView)
        {
            ShiftViewport(new Point(moved.X, moved.Y));
        }
        else if (_scrollUsesPhases)
        {
            _controller.ScrollPhase(ImageDelta(delta), _scrollStarted ? GesturePhase.Changed : GesturePhase.Began);
            _scrollStarted = true;
        }
        else
        {
            SendScroll(delta);
        }
    }

    void IInteractionTrackerOwner.InertiaStateEntered(InteractionTracker sender, InteractionTrackerInertiaStateEnteredArgs args)
    {
        if (_trackpadPhase != TrackpadPhase.Interacting)
        {
            return;
        }
        EndMagnify(cancelled: false);
        var velocity = args.PositionVelocityInPixelsPerSecond;
        EndScroll(new Point(-velocity.X, -velocity.Y), cancelled: false);
        if (!_scrollUsesPhases && !_scrollPansView)
        {
            _trackpadPhase = TrackpadPhase.Inertia;
            return;
        }
        _trackpadPhase = TrackpadPhase.Idle;
        _ = sender.TryUpdatePosition(sender.Position);
    }

    void IInteractionTrackerOwner.IdleStateEntered(InteractionTracker sender, InteractionTrackerIdleStateEnteredArgs args)
    {
        if (_trackpadPhase == TrackpadPhase.Interacting)
        {
            EndMagnify(cancelled: false);
            EndScroll(default, cancelled: false);
        }
        _trackpadPhase = TrackpadPhase.Idle;
        if (sender.Position != Vector3.Zero)
        {
            _ = sender.TryUpdatePosition(Vector3.Zero);
        }
        if (sender.Scale != 1)
        {
            _ = sender.TryUpdateScale(1, Vector3.Zero);
        }
    }

    void IInteractionTrackerOwner.CustomAnimationStateEntered(InteractionTracker sender, InteractionTrackerCustomAnimationStateEnteredArgs args)
    {
    }

    void IInteractionTrackerOwner.RequestIgnored(InteractionTracker sender, InteractionTrackerRequestIgnoredArgs args)
    {
    }

    private void TrackpadMagnified(double magnification)
    {
        if (_magnifyGoesToMac)
        {
            _controller.Magnify(magnification, _magnifyStarted ? GesturePhase.Changed : GesturePhase.Began);
            _magnifyStarted = true;
            return;
        }
        var location = _systemPointerLocation ?? new Point(ActualWidth * 0.5, ActualHeight * 0.5);
        SetZoom(_zoom * (1 + magnification), ImagePoint(location), location);
    }

    private void EndMagnify(bool cancelled)
    {
        if (!_magnifyStarted)
        {
            return;
        }
        _magnifyStarted = false;
        _controller.Magnify(0, cancelled ? GesturePhase.Cancelled : GesturePhase.Ended);
    }

    private void EndScroll(Point velocity, bool cancelled)
    {
        if (!_scrollStarted)
        {
            return;
        }
        _scrollStarted = false;
        _controller.ScrollPhase(default, cancelled ? GesturePhase.Cancelled : GesturePhase.Ended);
        if (!cancelled)
        {
            _controller.StartScrollMomentum(ImageDelta(velocity));
        }
    }

    private void HandleTouchPressed(PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        var location = point.Position;
        var pointerId = e.Pointer.PointerId;

        if (_controller.TouchesNatively && !_controller.IsZoomModeOn)
        {
            if (_touchContacts.ContainsKey(pointerId) || !InflateRect(ImageRect, TouchMargin).Contains(location))
            {
                return;
            }
            var id = ++_lastTouchId;
            var imageLocation = ImagePoint(location);
            _touchContacts[pointerId] = (id, imageLocation);
            CapturePointer(e.Pointer);
            _controller.StopScrollMomentum();
            FocusInput();
            _controller.SendTouches([new RemoteTouch(id, TouchPhase.Began, imageLocation)]);
            e.Handled = true;
            return;
        }

        _gestureTouches[pointerId] = location;
        CapturePointer(e.Pointer);

        if (_gestureTouches.Count == 2)
        {
            ReleaseClickedButtons();
            _panStart = null;
            BeginPinchGesture();
            e.Handled = true;
            return;
        }

        if (_gestureTouches.Count == 1)
        {
            _controller.StopScrollMomentum();
            FocusInput();
            if (_controller.IsZoomModeOn)
            {
                _panStart = location;
            }
            else if (InflateRect(ImageRect, PointerMargin).Contains(location))
            {
                _controller.MovePointer(ImagePoint(location));
                _clickedButtons = PointerButtons.Primary;
                _controller.Press(PointerButtons.Primary, ClickCount(PointerButtons.Primary, point));
            }
            e.Handled = true;
        }
    }

    private void HandleTouchMoved(PointerRoutedEventArgs e)
    {
        var pointerId = e.Pointer.PointerId;
        var location = e.GetCurrentPoint(this).Position;

        if (_touchContacts.TryGetValue(pointerId, out var contact))
        {
            var imageLocation = ImagePoint(location);
            _touchContacts[pointerId] = (contact.Id, imageLocation);
            _controller.SendTouches([new RemoteTouch(contact.Id, TouchPhase.Moved, imageLocation)]);
            e.Handled = true;
            return;
        }

        if (!_gestureTouches.ContainsKey(pointerId))
        {
            return;
        }
        _gestureTouches[pointerId] = location;

        if (_gestureTouches.Count >= 2)
        {
            UpdatePinchGesture();
            e.Handled = true;
        }
        else if (_panStart is { } panOrigin)
        {
            ShiftViewport(new Point(panOrigin.X - location.X, panOrigin.Y - location.Y));
            _panStart = location;
            e.Handled = true;
        }
        else if (_clickedButtons != PointerButtons.None)
        {
            _controller.MovePointer(ImagePoint(location));
            e.Handled = true;
        }
    }

    private void HandleTouchReleased(PointerRoutedEventArgs e)
    {
        var pointerId = e.Pointer.PointerId;
        var location = e.GetCurrentPoint(this).Position;
        ReleasePointerCapture(e.Pointer);

        if (_touchContacts.Remove(pointerId, out var contact))
        {
            _controller.SendTouches([new RemoteTouch(contact.Id, TouchPhase.Ended, ImagePoint(location))]);
            e.Handled = true;
            return;
        }

        if (_gestureTouches.Remove(pointerId))
        {
            GestureTouchEnded(cancelled: false);
            e.Handled = true;
        }
    }

    private void HandleTouchCanceled(uint pointerId)
    {
        if (_touchContacts.Remove(pointerId, out var contact))
        {
            _controller.SendTouches([new RemoteTouch(contact.Id, TouchPhase.Cancelled, contact.Location)]);
        }
        else if (_gestureTouches.Remove(pointerId))
        {
            GestureTouchEnded(cancelled: true);
        }
    }

    private void GestureTouchEnded(bool cancelled)
    {
        if (_gestureTouches.Count < 2)
        {
            EndPinchGesture(cancelled);
        }
        if (_gestureTouches.Count > 0)
        {
            return;
        }
        _panStart = null;
        ReleaseClickedButtons();
    }

    private void CancelAllTouches()
    {
        if (_touchContacts.Count == 0)
        {
            return;
        }
        var cancelled = _touchContacts.Values
            .Select(contact => new RemoteTouch(contact.Id, TouchPhase.Cancelled, contact.Location))
            .ToArray();
        _touchContacts.Clear();
        _controller.SendTouches(cancelled);
    }

    private (double Distance, Point Midpoint)? PinchGeometry()
    {
        var points = _gestureTouches.Values.Take(2).ToArray();
        if (points.Length < 2)
        {
            return null;
        }
        var distance = Math.Max(1.0, double.Hypot(points[1].X - points[0].X, points[1].Y - points[0].Y));
        return (distance, new Point((points[0].X + points[1].X) * 0.5, (points[0].Y + points[1].Y) * 0.5));
    }

    private void BeginPinchGesture()
    {
        if (PinchGeometry() is not { } geometry)
        {
            return;
        }
        var toMac = MagnifiesRemotely;
        if (toMac)
        {
            _controller.MovePointer(ImagePoint(geometry.Midpoint));
            _controller.Magnify(0, GesturePhase.Began);
        }
        _activePinch = (geometry.Distance, geometry.Midpoint, toMac);
    }

    private void UpdatePinchGesture()
    {
        if (_activePinch is not { } previous)
        {
            BeginPinchGesture();
            return;
        }
        if (PinchGeometry() is not { } geometry)
        {
            return;
        }
        var ratio = geometry.Distance / previous.Distance;
        if (previous.SentBegan)
        {
            _controller.Magnify(ratio - 1.0, GesturePhase.Changed);
        }
        else
        {
            SetZoom(_zoom * ratio, ImagePoint(previous.Midpoint), geometry.Midpoint);
        }
        _activePinch = (geometry.Distance, geometry.Midpoint, previous.SentBegan);
    }

    private void EndPinchGesture(bool cancelled)
    {
        if (_activePinch is not { } previous)
        {
            return;
        }
        _activePinch = null;
        if (previous.SentBegan)
        {
            _controller.Magnify(0, cancelled ? GesturePhase.Cancelled : GesturePhase.Ended);
        }
    }

    private static Rect InflateRect(Rect rect, double margin) =>
        rect.IsEmpty ? rect : new Rect(rect.X - margin, rect.Y - margin, rect.Width + (margin * 2.0), rect.Height + (margin * 2.0));
}

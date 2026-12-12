using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed partial class FloatingToolbar : UserControl
{
    private const double DragThreshold = 4;
    private const double HoverSlack = 4;
    private const double StashSeconds = 0.15;
    private const double SnapSeconds = 0.20;
    private static readonly TimeSpan IdleStashDelay = TimeSpan.FromMilliseconds(2200);
    private static readonly TimeSpan LeaveStashDelay = TimeSpan.FromMilliseconds(560);
    private static readonly TimeSpan RevealDelay = TimeSpan.FromMilliseconds(230);

    private readonly DispatcherQueueTimer _stashTimer;
    private readonly DispatcherQueueTimer _revealTimer;
    private SessionController? _controller;
    private ISessionToolbarActions? _actions;
    private bool _isActive;
    private bool _isRenderingHooked;

    private Rect _handleRect;
    private Size _barSize;
    private Point _barCenter;

    private Point? _pointerPosition;
    private bool _arePointerButtonsPressed;
    private bool _isPointerOverBar;
    private bool _isPinned;

    private uint? _pressedPointerId;
    private UIElement? _pressedSurface;
    private Point _pressPosition;
    private Point _pressCenter;
    private Point? _dragCenter;

    private Point? _snapFrom;
    private double _snapStart;

    private bool _isStashed;
    private double _stashProgress;
    private double _stashFrom;
    private double _stashStart;
    private bool _isAnimatingStash;

    public FloatingToolbar()
    {
        InitializeComponent();
        Root.SizeChanged += (_, _) => ApplyLayout();
        BarHost.SizeChanged += (_, _) => ApplyLayout();
        foreach (var surface in new[] { TitleArea, Handle })
        {
            surface.PointerPressed += OnDragPressed;
            surface.PointerMoved += OnDragMoved;
            surface.PointerReleased += OnDragReleased;
            surface.PointerCanceled += OnDragCanceled;
            surface.PointerCaptureLost += OnDragCanceled;
        }
        Commands.Items.CollectionChanged += (_, _) => BarHost.Width = ToolbarLayout.FloatingBarWidth(Commands.Items.Count);
        Commands.FlyoutStateChanged += OnFlyoutStateChanged;

        _stashTimer = DispatcherQueue.CreateTimer();
        _stashTimer.IsRepeating = false;
        _stashTimer.Tick += (_, _) =>
        {
            if (_isActive && !HoldsOpen)
            {
                SetStashed(true);
            }
        };

        _revealTimer = DispatcherQueue.CreateTimer();
        _revealTimer.IsRepeating = false;
        _revealTimer.Interval = RevealDelay;
        _revealTimer.Tick += (_, _) =>
        {
            if (_isActive && _isStashed && !_arePointerButtonsPressed && _pointerPosition is { } position && _handleRect.Contains(position))
            {
                SetStashed(false);
                UpdateHover();
            }
        };
    }

    public event EventHandler? StateChanged;

    public bool PausesPointerLock =>
        _isActive && !_isStashed && (_isPinned || _isPointerOverBar || _dragCenter is not null || Commands.IsFlyoutOpen);

    public int Slots => Commands.Slots;

    private bool HoldsOpen =>
        _isPinned || _isPointerOverBar || _pressedSurface is not null || _snapFrom is not null || Commands.IsFlyoutOpen;

    private Size RootSize => new(Root.ActualWidth, Root.ActualHeight);

    public void Attach(SessionController controller, ISessionToolbarActions actions)
    {
        _controller = controller;
        _actions = actions;
        ComputerName.Text = controller.Title;
        ToolTipService.SetToolTip(TitleArea, controller.Title);
        DeviceIcon.Glyph = new DeviceAppearance(controller.Route.Model ?? "").Glyph;
        Commands.Attach(controller, actions);
        AppSettings.Shared.PropertyChanged += OnSettingsChanged;
    }

    public void Detach()
    {
        _stashTimer.Stop();
        _revealTimer.Stop();
        StopRendering();
        AppSettings.Shared.PropertyChanged -= OnSettingsChanged;
        Commands.Detach();
        _controller = null;
        _actions = null;
    }

    public void Activate()
    {
        _isActive = true;
        _isPinned = false;
        _isStashed = _controller!.IsPointerLockOn;
        _stashProgress = _isStashed ? 1 : 0;
        _isAnimatingStash = false;
        _pointerPosition = null;
        _isPointerOverBar = false;
        BarHost.Width = ToolbarLayout.FloatingBarWidth(Commands.Items.Count);
        BarHost.IsHitTestVisible = !_isStashed;
        IsHitTestVisible = !_controller.IsPointerLocked;
        Visibility = Visibility.Visible;
        ApplyLayout();
        ScheduleStash(IdleStashDelay);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Deactivate()
    {
        _stashTimer.Stop();
        _revealTimer.Stop();
        StopRendering();
        _isActive = false;
        _isStashed = false;
        _stashProgress = 0;
        _isAnimatingStash = false;
        _snapFrom = null;
        EndPress();
        _pointerPosition = null;
        _isPointerOverBar = false;
        Visibility = Visibility.Collapsed;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void HandlePointerMoved(Point position, bool buttonsPressed, bool pointerLocked)
    {
        if (!_isActive)
        {
            return;
        }
        _pointerPosition = pointerLocked ? null : position;
        _arePointerButtonsPressed = buttonsPressed;
        UpdateHover();
    }

    public void HandlePointerExited()
    {
        if (!_isActive)
        {
            return;
        }
        _pointerPosition = null;
        UpdateHover();
    }

    private void UpdateHover()
    {
        if (_pointerPosition is not { } position)
        {
            _revealTimer.Stop();
            SetPointerOverBar(_dragCenter is not null);
            return;
        }
        if (_isStashed)
        {
            if (_arePointerButtonsPressed || !_handleRect.Contains(position))
            {
                _revealTimer.Stop();
            }
            else if (!_revealTimer.IsRunning)
            {
                _revealTimer.Start();
            }
            SetPointerOverBar(false);
            return;
        }
        var bar = new Rect(
            _barCenter.X - (_barSize.Width / 2.0) - HoverSlack,
            _barCenter.Y - (_barSize.Height / 2.0) - HoverSlack,
            _barSize.Width + (2 * HoverSlack),
            _barSize.Height + (2 * HoverSlack));
        SetPointerOverBar(_dragCenter is not null || _handleRect.Contains(position) || bar.Contains(position));
    }

    private void SetPointerOverBar(bool over)
    {
        if (_isPointerOverBar == over)
        {
            return;
        }
        _isPointerOverBar = over;
        if (over)
        {
            _stashTimer.Stop();
        }
        else
        {
            ScheduleStash(LeaveStashDelay);
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ScheduleStash(TimeSpan delay)
    {
        _stashTimer.Stop();
        if (!_isActive || _isStashed || HoldsOpen)
        {
            return;
        }
        _stashTimer.Interval = delay;
        _stashTimer.Start();
    }

    private void SetStashed(bool stashed)
    {
        if (_isStashed == stashed)
        {
            return;
        }
        _isStashed = stashed;
        _stashTimer.Stop();
        _revealTimer.Stop();
        BarHost.IsHitTestVisible = !stashed;
        if (stashed)
        {
            _isPinned = false;
            _isPointerOverBar = false;
        }
        _stashFrom = _stashProgress;
        _stashStart = MonotonicClock.Now;
        _isAnimatingStash = true;
        StartRendering();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dismiss()
    {
        if (_isActive && _pressedSurface is null)
        {
            SetStashed(true);
        }
    }

    private void OnDragPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_isActive || _pressedSurface is not null || sender is not UIElement surface)
        {
            return;
        }
        var point = e.GetCurrentPoint(Root);
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed)
        {
            return;
        }
        if (!surface.CapturePointer(e.Pointer))
        {
            return;
        }
        _pressedSurface = surface;
        _pressedPointerId = e.Pointer.PointerId;
        _pressPosition = point.Position;
        _pressCenter = _barCenter;
        _stashTimer.Stop();
        _revealTimer.Stop();
        e.Handled = true;
    }

    private void OnDragMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedPointerId != e.Pointer.PointerId)
        {
            return;
        }
        var position = e.GetCurrentPoint(Root).Position;
        var dx = position.X - _pressPosition.X;
        var dy = position.Y - _pressPosition.Y;
        var started = _dragCenter is null;
        if (started && double.Hypot(dx, dy) < DragThreshold)
        {
            return;
        }
        var center = ReferenceEquals(_pressedSurface, Handle)
            ? position
            : new Point(_pressCenter.X + dx, _pressCenter.Y + dy);
        _dragCenter = FloatingToolbarAnchor.ClampCenter(center, RootSize, _barSize);
        if (started)
        {
            _snapFrom = null;
            SetStashed(false);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        ApplyLayout();
        e.Handled = true;
    }

    private void OnDragReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedPointerId != e.Pointer.PointerId)
        {
            return;
        }
        var fromHandle = ReferenceEquals(_pressedSurface, Handle);
        var dropCenter = _dragCenter;
        var position = e.GetCurrentPoint(Root).Position;
        EndPress();
        if (dropCenter is { } center)
        {
            _isPinned = true;
            _snapFrom = center;
            _snapStart = MonotonicClock.Now;
            StartRendering();
            AppSettings.Shared.FloatingToolbarAnchor = fromHandle
                ? FloatingToolbarAnchor.SnapHandle(position, RootSize, _barSize)
                : FloatingToolbarAnchor.Snap(center, RootSize, _barSize);
            ApplyLayout();
        }
        else if (fromHandle)
        {
            _isPinned = !_isPinned;
            SetStashed(!_isPinned);
        }
        else
        {
            ScheduleStash(LeaveStashDelay);
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnDragCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedPointerId == e.Pointer.PointerId)
        {
            EndPress();
            ApplyLayout();
            UpdateHover();
            ScheduleStash(LeaveStashDelay);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void EndPress()
    {
        _pressedPointerId = null;
        _dragCenter = null;
        _pressedSurface?.ReleasePointerCaptures();
        _pressedSurface = null;
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.FloatingToolbarAnchor) && _dragCenter is null)
        {
            ApplyLayout();
        }
    }

    private void OnFlyoutStateChanged(object? sender, EventArgs e)
    {
        if (!_isActive)
        {
            return;
        }
        if (Commands.IsFlyoutOpen)
        {
            _stashTimer.Stop();
        }
        else
        {
            UpdateHover();
            ScheduleStash(LeaveStashDelay);
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyLayout()
    {
        var size = RootSize;
        if (!_isActive || size.Width <= 0 || size.Height <= 0)
        {
            return;
        }
        var anchor = AppSettings.Shared.FloatingToolbarAnchor;
        Commands.SetSlots(ToolbarLayout.FloatingSlots(size.Width));
        Commands.FlyoutPlacement = anchor.Edge switch
        {
            FloatingToolbarEdge.Left => FlyoutPlacementMode.Right,
            FloatingToolbarEdge.Right => FlyoutPlacementMode.Left,
            FloatingToolbarEdge.Top => FlyoutPlacementMode.Bottom,
            _ => FlyoutPlacementMode.Top,
        };
        BarHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _barSize = BarHost.DesiredSize;
        var resting = anchor.Center(size, _barSize);
        if (_dragCenter is { } drag)
        {
            _barCenter = drag;
        }
        else if (_snapFrom is { } from)
        {
            var t = EaseOut(Progress(_snapStart, SnapSeconds));
            _barCenter = new Point(from.X + ((resting.X - from.X) * t), from.Y + ((resting.Y - from.Y) * t));
        }
        else
        {
            _barCenter = resting;
        }

        var left = _barCenter.X - (_barSize.Width / 2.0);
        var top = _barCenter.Y - (_barSize.Height / 2.0);
        Canvas.SetLeft(BarHost, left);
        Canvas.SetTop(BarHost, top);

        var offset = 10 * _stashProgress;
        BarHost.Opacity = 1 - _stashProgress;
        BarTranslate.X = anchor.Edge switch
        {
            FloatingToolbarEdge.Left => -offset,
            FloatingToolbarEdge.Right => offset,
            _ => 0,
        };
        BarTranslate.Y = anchor.Edge switch
        {
            FloatingToolbarEdge.Top => -offset,
            FloatingToolbarEdge.Bottom => offset,
            _ => 0,
        };

        _handleRect = anchor.HandleRect(size, _barSize);
        Canvas.SetLeft(Handle, _handleRect.X);
        Canvas.SetTop(Handle, _handleRect.Y);
        Handle.Width = _handleRect.Width;
        Handle.Height = _handleRect.Height;
        Indicator.Width = anchor.Edge.IsVertical() ? 6 : _handleRect.Width;
        Indicator.Height = anchor.Edge.IsVertical() ? _handleRect.Height : 6;
        Indicator.Opacity = _dragCenter is null ? 1 : 0;
    }

    private void StartRendering()
    {
        if (!_isRenderingHooked)
        {
            _isRenderingHooked = true;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    private void StopRendering()
    {
        if (_isRenderingHooked)
        {
            _isRenderingHooked = false;
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    private void OnRendering(object? sender, object e)
    {
        if (_isAnimatingStash)
        {
            var t = Progress(_stashStart, StashSeconds);
            var target = _isStashed ? 1.0 : 0.0;
            _stashProgress = _stashFrom + ((target - _stashFrom) * EaseOut(t));
            _isAnimatingStash = t < 1;
        }
        var snapEnded = _snapFrom is not null && Progress(_snapStart, SnapSeconds) >= 1;
        if (snapEnded)
        {
            _snapFrom = null;
        }
        ApplyLayout();
        if (snapEnded)
        {
            UpdateHover();
            ScheduleStash(IdleStashDelay);
        }
        if (!_isAnimatingStash && _snapFrom is null)
        {
            StopRendering();
        }
    }

    private static double Progress(double start, double seconds) =>
        Math.Clamp((MonotonicClock.Now - start) / seconds, 0.0, 1.0);

    private static double EaseOut(double t) => 1.0 - Math.Pow(1.0 - t, 3);

    private void OnExitFullScreenClick(object sender, RoutedEventArgs e) => _actions?.ExitFullScreen();

    private void OnCloseClick(object sender, RoutedEventArgs e) => _controller?.Close();
}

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
    private const double DragThreshold = 6;
    private const double HoverSlack = 16;
    private const double RevealEdge = 4;
    private const double RevealTolerance = 8;
    private const double IndicatorLength = 80;
    private const double IndicatorThickness = 6;
    private const double IndicatorInset = 4;
    private const double StashSeconds = 0.25;
    private const double SnapSeconds = 0.25;
    private static readonly TimeSpan IdleStashDelay = TimeSpan.FromMilliseconds(2200);
    private static readonly TimeSpan LeaveStashDelay = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan RevealDelay = TimeSpan.FromMilliseconds(220);

    private readonly DispatcherQueueTimer _stashTimer;
    private readonly DispatcherQueueTimer _revealTimer;
    private SessionController? _controller;
    private ISessionToolbarActions? _actions;
    private bool _isActive;
    private bool _isRenderingHooked;

    private FloatingToolbarEdge _edge;
    private Size _barSize;
    private Point _barCenter;

    private Point? _pointerPosition;
    private bool _arePointerButtonsPressed;
    private bool _isPointerOverBar;

    private uint? _pressedPointerId;
    private ButtonBase? _pressedButton;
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
        BarHost.AddHandler(PointerPressedEvent, new PointerEventHandler(OnBarPointerPressed), handledEventsToo: true);
        BarHost.AddHandler(PointerMovedEvent, new PointerEventHandler(OnBarPointerMoved), handledEventsToo: true);
        BarHost.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnBarPointerReleased), handledEventsToo: true);
        BarHost.PointerCanceled += OnBarPointerCanceled;
        BarHost.PointerCaptureLost += OnBarPointerCaptureLost;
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
            if (_isActive && _isStashed && _pointerPosition is { } position && IsInRevealZone(position))
            {
                SetStashed(false);
                UpdateHover();
            }
        };
    }

    public event EventHandler? StateChanged;

    public bool PausesPointerLock =>
        _isActive && !_isStashed && (_isPointerOverBar || _dragCenter is not null || Commands.IsFlyoutOpen);

    public int Slots => Commands.Slots;

    private bool HoldsOpen =>
        _isPointerOverBar || _dragCenter is not null || _snapFrom is not null || Commands.IsFlyoutOpen;

    private Size RootSize => new(Root.ActualWidth, Root.ActualHeight);

    public void Attach(SessionController controller, ISessionToolbarActions actions)
    {
        _controller = controller;
        _actions = actions;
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
        _isStashed = false;
        _stashProgress = 0;
        _isAnimatingStash = false;
        _pointerPosition = null;
        _isPointerOverBar = false;
        StashIndicator.IsHitTestVisible = false;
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
        _pressedPointerId = null;
        _pressedButton = null;
        _dragCenter = null;
        _pointerPosition = null;
        _isPointerOverBar = false;
        BarHost.ReleasePointerCaptures();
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
            if (_arePointerButtonsPressed || !IsInRevealZone(position))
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
        SetPointerOverBar(_dragCenter is not null || bar.Contains(position));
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
        StashIndicator.IsHitTestVisible = stashed;
        _stashFrom = _stashProgress;
        _stashStart = MonotonicClock.Now;
        _isAnimatingStash = true;
        StartRendering();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnStashIndicatorPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_isActive)
        {
            return;
        }
        SetStashed(false);
        ScheduleStash(IdleStashDelay);
        e.Handled = true;
    }

    private void OnBarPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_isActive || _isStashed || _pressedPointerId is not null)
        {
            return;
        }
        var point = e.GetCurrentPoint(Root);
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed)
        {
            return;
        }
        _pressedPointerId = e.Pointer.PointerId;
        _pressPosition = point.Position;
        _pressCenter = _barCenter;
        _pressedButton = null;
        for (var element = e.OriginalSource as DependencyObject;
             element is not null && !ReferenceEquals(element, BarHost);
             element = VisualTreeHelper.GetParent(element))
        {
            if (element is ButtonBase button)
            {
                _pressedButton = button;
                break;
            }
        }
        if (_pressedButton is null)
        {
            BarHost.CapturePointer(e.Pointer);
        }
    }

    private void OnBarPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedPointerId != e.Pointer.PointerId)
        {
            return;
        }
        var position = e.GetCurrentPoint(Root).Position;
        var dx = position.X - _pressPosition.X;
        var dy = position.Y - _pressPosition.Y;
        var started = _dragCenter is null;
        if (started)
        {
            if (double.Hypot(dx, dy) < DragThreshold)
            {
                return;
            }
            _pressedButton?.ReleasePointerCapture(e.Pointer);
            _pressedButton = null;
            BarHost.CapturePointer(e.Pointer);
            _snapFrom = null;
            _stashTimer.Stop();
        }
        _dragCenter = FloatingToolbarAnchor.ClampCenter(new Point(_pressCenter.X + dx, _pressCenter.Y + dy), RootSize, _barSize);
        ApplyLayout();
        if (started)
        {
            UpdateHover();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        e.Handled = true;
    }

    private void OnBarPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedPointerId != e.Pointer.PointerId)
        {
            return;
        }
        if (_dragCenter is not null)
        {
            e.Handled = true;
        }
        EndPress(e.Pointer);
    }

    private void OnBarPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedPointerId == e.Pointer.PointerId)
        {
            EndPress(e.Pointer);
        }
    }

    private void OnBarPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedPointerId == e.Pointer.PointerId && ReferenceEquals(e.OriginalSource, BarHost))
        {
            EndPress(e.Pointer);
        }
    }

    private void EndPress(Pointer pointer)
    {
        var dropCenter = _dragCenter;
        _pressedPointerId = null;
        _pressedButton = null;
        _dragCenter = null;
        BarHost.ReleasePointerCapture(pointer);
        if (dropCenter is not { } center)
        {
            return;
        }
        _snapFrom = center;
        _snapStart = MonotonicClock.Now;
        StartRendering();
        AppSettings.Shared.FloatingToolbarAnchor = FloatingToolbarAnchor.Snap(center, RootSize, _barSize);
        ApplyLayout();
        StateChanged?.Invoke(this, EventArgs.Empty);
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
        if (_dragCenter is null)
        {
            _edge = anchor.Edge;
            ApplyEdge(_edge, size);
        }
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

        var p = _stashProgress;
        BarTranslate.X = _edge switch
        {
            FloatingToolbarEdge.Left => -(left + _barSize.Width) * p,
            FloatingToolbarEdge.Right => (size.Width - left) * p,
            _ => 0,
        };
        BarTranslate.Y = _edge switch
        {
            FloatingToolbarEdge.Top => -(top + _barSize.Height) * p,
            FloatingToolbarEdge.Bottom => (size.Height - top) * p,
            _ => 0,
        };

        var indicator = IndicatorRect(size);
        Canvas.SetLeft(StashIndicator, indicator.X);
        Canvas.SetTop(StashIndicator, indicator.Y);
        StashIndicator.Width = indicator.Width;
        StashIndicator.Height = indicator.Height;
        StashIndicator.Opacity = p;
    }

    private void ApplyEdge(FloatingToolbarEdge edge, Size size)
    {
        var vertical = edge.IsVertical();
        var orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        BarStack.Orientation = orientation;
        Commands.Orientation = orientation;
        SessionCommandBar.OrientDivider(GripperDivider, orientation);
        var end = ToolbarLayout.FloatingBarEndPadding;
        var side = ToolbarLayout.FloatingBarSidePadding;
        BarHost.Padding = vertical ? new Thickness(side, end, side, end) : new Thickness(end, side, end, side);
        foreach (var button in new[] { ExitFullScreenButton, CloseButton })
        {
            button.Width = vertical ? ToolbarLayout.FloatingItemThickness : ToolbarLayout.FloatingItemLength;
            button.Height = vertical ? ToolbarLayout.FloatingItemLength : ToolbarLayout.FloatingItemThickness;
        }
        Gripper.Width = vertical ? ToolbarLayout.FloatingItemThickness : ToolbarLayout.FloatingGripperExtent;
        Gripper.Height = vertical ? ToolbarLayout.FloatingGripperExtent : ToolbarLayout.FloatingItemThickness;
        GripperLines.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        foreach (var line in new[] { GripperLine1, GripperLine2 })
        {
            line.Width = vertical ? 14 : 2;
            line.Height = vertical ? 2 : 14;
        }
        Commands.SetSlots(ToolbarLayout.FloatingSlots(vertical ? size.Height : size.Width));

        Commands.FlyoutPlacement = edge switch
        {
            FloatingToolbarEdge.Left => FlyoutPlacementMode.Right,
            FloatingToolbarEdge.Right => FlyoutPlacementMode.Left,
            FloatingToolbarEdge.Top => FlyoutPlacementMode.Bottom,
            _ => FlyoutPlacementMode.Top,
        };
    }

    private bool IsInRevealZone(Point position)
    {
        var size = RootSize;
        var length = (_edge.IsVertical() ? _barSize.Height : _barSize.Width) + (2 * RevealTolerance);
        var along = (_edge.IsVertical() ? _barCenter.Y : _barCenter.X) - (length / 2.0);
        var edge = _edge switch
        {
            FloatingToolbarEdge.Left => new Rect(0, along, RevealEdge, length),
            FloatingToolbarEdge.Right => new Rect(size.Width - RevealEdge, along, RevealEdge, length),
            FloatingToolbarEdge.Top => new Rect(along, 0, length, RevealEdge),
            _ => new Rect(along, size.Height - RevealEdge, length, RevealEdge),
        };
        return edge.Contains(position) || IndicatorRect(size).Contains(position);
    }

    private Rect IndicatorRect(Size size)
    {
        var vertical = _edge.IsVertical();
        var length = Math.Min(IndicatorLength, vertical ? _barSize.Height : _barSize.Width);
        var along = (vertical ? _barCenter.Y : _barCenter.X) - (length / 2.0);
        return _edge switch
        {
            FloatingToolbarEdge.Left => new Rect(IndicatorInset, along, IndicatorThickness, length),
            FloatingToolbarEdge.Right => new Rect(size.Width - IndicatorInset - IndicatorThickness, along, IndicatorThickness, length),
            FloatingToolbarEdge.Top => new Rect(along, IndicatorInset, length, IndicatorThickness),
            _ => new Rect(along, size.Height - IndicatorInset - IndicatorThickness, length, IndicatorThickness),
        };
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

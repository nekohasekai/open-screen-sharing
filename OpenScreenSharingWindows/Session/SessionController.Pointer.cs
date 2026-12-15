using Io.Nekohasekai.ScreenSharing.Model;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private readonly HashSet<long> _nativeTouchIds = [];

    private bool _isPointerLockOn;
    private bool _isNativeTouchOn = true;
    private bool _isZoomModeOn;
    private bool _isPointerLocked;
    private bool _remotePointerVisible = true;
    private Point _pointerPosition;
    private PointerButtons _pointerButtons = PointerButtons.None;
    private int _clickCount;
    private double _lastPointerMoveTime;
    private bool _reversesScrolling;
    private bool _assistCursorShown;
    private bool _isScrollGliding;

    public Point PointerPosition => _pointerPosition;
    public bool RemotePointerVisible => _remotePointerVisible;

    public bool IsPointerLockOn => _isPointerLockOn;
    public bool IsNativeTouchOn => _isNativeTouchOn;
    public bool IsZoomModeOn => _isZoomModeOn;

    public bool IsPointerLocked
    {
        get => _isPointerLocked;
        set
        {
            if (_isPointerLocked == value)
            {
                return;
            }
            _isPointerLocked = value;
            Notify(nameof(IsPointerLocked));
        }
    }

    public bool CanLockPointer => _mode == SessionMode.Control;
    public bool TouchesNatively => _isNativeTouchOn && _capabilities.HasFlag(SessionCapabilities.Touch) && IsControlling;
    public bool SendsGesturesToMac => _capabilities.HasFlag(SessionCapabilities.Gestures) && IsControlling;

    private double ScrollDirection => _reversesScrolling ? -1.0 : 1.0;

    internal void HandleCursorMovedTo(Point point)
    {
        if (IsControlling && MonotonicClock.Now - _lastPointerMoveTime < 0.3)
        {
            return;
        }
        _pointerPosition = point;
        Pipeline.SetCursorPosition(_pointerPosition, _remotePointerVisible);
    }

    public void SetPointerLock(bool on)
    {
        if (on == _isPointerLockOn)
        {
            return;
        }
        _isPointerLockOn = on;
        Notify(nameof(IsPointerLockOn));
        RememberState();
    }

    public void SetNativeTouch(bool on)
    {
        if (on == _isNativeTouchOn)
        {
            return;
        }
        _isNativeTouchOn = on;
        Notify(nameof(IsNativeTouchOn));
        Notify(nameof(TouchesNatively));
        RememberState();
    }

    public void SetZoomMode(bool on)
    {
        if (on == _isZoomModeOn)
        {
            return;
        }
        _isZoomModeOn = on;
        Notify(nameof(IsZoomModeOn));
    }

    public void MovePointer(Point point)
    {
        var clamped = ClampToImage(point);
        _pointerPosition = clamped;
        _lastPointerMoveTime = MonotonicClock.Now;
        _remotePointerVisible = true;
        Pipeline.SetCursorPosition(clamped, visible: true);
        if (!IsControlling)
        {
            UpdateAssistCursor();
            return;
        }
        SendPointer(_pointerButtons);
    }

    public void SendTouches(IReadOnlyList<RemoteTouch> touches)
    {
        if (touches.Count == 0)
        {
            return;
        }
        var hasBegan = false;
        foreach (var touch in touches)
        {
            if (touch.Phase == TouchPhase.Began)
            {
                hasBegan = true;
                BeginPointerInput();
                _nativeTouchIds.Add(touch.Id);
            }
        }
        // A touch hides the cursor of macOS 27.3, and ScreensharingAgent reports the cursor only on WindowServer's
        // hidden and visible notifications, never its state when a viewer connects, so a cursor that an earlier session
        // hid is never reported hidden (ScreensharingAgent 768.2.15.1, macOS 27.3 26C5035r,
        // UUID 868B12DB-A6D8-3667-80D7-45F925D58C5E, CursorNotificationHandler 0x10002a488..0x10002a49c;
        // screensharingd 768.2.15.1, UUID C204A2B3-CA54-3094-BF76-DD1A007EDF34,
        // daemon_SSDaemon_CursorStateChanged_rpc 0x100008b74..0x100008b8c).
        if (hasBegan && _remotePointerVisible)
        {
            _remotePointerVisible = false;
            Pipeline.SetCursorPosition(_pointerPosition, visible: false);
            Notify(nameof(RemotePointerVisible));
        }

        _session?.SendTouches(touches.Select(touch => touch with { Location = ClampToImage(touch.Location) }).ToArray());

        foreach (var touch in touches)
        {
            if (touch.Phase is TouchPhase.Ended or TouchPhase.Cancelled)
            {
                _nativeTouchIds.Remove(touch.Id);
            }
        }
    }

    public void PointerLeftScreen()
    {
        if (!_assistCursorShown)
        {
            return;
        }
        _assistCursorShown = false;
        _session?.HideAssistCursor();
    }

    private void UpdateAssistCursor()
    {
        var wanted = _capabilities.HasFlag(SessionCapabilities.AssistCursor) &&
                     _mode != SessionMode.Control &&
                     _phase is SessionPhase.Connected;
        if (wanted)
        {
            _assistCursorShown = true;
            _session?.SetAssistCursor((int)_pointerPosition.X, (int)_pointerPosition.Y, _pointerButtons != PointerButtons.None);
        }
        else
        {
            PointerLeftScreen();
        }
    }

    private void SetButtons(PointerButtons buttons)
    {
        if (!buttons.HasFlag(PointerButtons.Primary))
        {
            _remoteDragOffer = null;
        }
        _pointerButtons = buttons;
        if (!IsControlling)
        {
            UpdateAssistCursor();
            return;
        }
        SendPointer(buttons);
    }

    private void SendPointer(PointerButtons buttons)
    {
        if (_holdsPointer)
        {
            return;
        }
        _session?.SendPointer(
            (int)Math.Floor(_pointerPosition.X),
            (int)Math.Floor(_pointerPosition.Y),
            buttons,
            _clickCount);
    }

    public void Press(PointerButtons button, int clickCount)
    {
        _clickCount = clickCount;
        BeginPointerInput();
        SetButtons(_pointerButtons | button);
    }

    public void Release(PointerButtons button)
    {
        SetButtons(_pointerButtons & ~button);
    }

    private void BeginPointerInput()
    {
        if (!IsControlling)
        {
            return;
        }
        if (_pointerButtons != PointerButtons.None || _nativeTouchIds.Count > 0)
        {
            return;
        }
        PrepareModifiersForPointer();
    }

    public void Magnify(double magnification, GesturePhase phase)
    {
        if (!SendsGesturesToMac)
        {
            return;
        }
        _session?.SendMagnify((int)_pointerPosition.X, (int)_pointerPosition.Y, magnification, phase);
    }

    public void ScrollPhase(Point delta, GesturePhase phase)
    {
        if (!SendsGesturesToMac)
        {
            return;
        }
        _isScrollGliding = false;
        _session?.SendScrollPhase((int)_pointerPosition.X, (int)_pointerPosition.Y, delta.X * ScrollDirection, delta.Y * ScrollDirection, phase);
    }

    public void StartScrollMomentum(Point velocity)
    {
        if (!SendsGesturesToMac || double.Hypot(velocity.X, velocity.Y) <= 50.0)
        {
            return;
        }
        _isScrollGliding = true;
        _session?.StartScrollMomentum((int)_pointerPosition.X, (int)_pointerPosition.Y, velocity.X * ScrollDirection, velocity.Y * ScrollDirection);
    }

    public void StopScrollMomentum()
    {
        if (!_isScrollGliding)
        {
            return;
        }
        _isScrollGliding = false;
        _session?.StopScrollMomentum();
    }

    public void Scroll(Point deltaPixels)
    {
        if (!IsControlling)
        {
            return;
        }
        _session?.SendScroll((int)_pointerPosition.X, (int)_pointerPosition.Y, deltaPixels.X * ScrollDirection, deltaPixels.Y * ScrollDirection);
    }

    private Point ClampToImage(Point point)
    {
        if (_imageSize.Width <= 0 || _imageSize.Height <= 0)
        {
            return point;
        }
        return new Point(
            Math.Clamp(point.X, 0, Math.Max(0, _imageSize.Width - 1)),
            Math.Clamp(point.Y, 0, Math.Max(0, _imageSize.Height - 1)));
    }
}

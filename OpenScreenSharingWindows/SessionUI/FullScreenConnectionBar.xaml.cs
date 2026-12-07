using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed partial class FullScreenConnectionBar : UserControl
{
    private const double RevealEdge = 3;
    private const double ConcealSlack = 16;
    private const double FixedContentWidth = 390;
    private static readonly TimeSpan RevealDelay = TimeSpan.FromMilliseconds(220);
    private static readonly TimeSpan ConcealDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan InitialConcealDelay = TimeSpan.FromMilliseconds(1500);

    private readonly DispatcherQueueTimer _revealTimer;
    private readonly DispatcherQueueTimer _concealTimer;
    private ISessionToolbarActions? _actions;
    private bool _isActive;
    private bool _isRevealed;
    private bool _pointerInBar;
    private bool _pointerNearBar;

    public FullScreenConnectionBar()
    {
        InitializeComponent();
        _revealTimer = CreateTimer(RevealDelay, () => Reveal());
        _concealTimer = CreateTimer(ConcealDelay, OnConcealTimerTick);
        Root.SizeChanged += (_, _) => Commands.SetAvailableWidth(Root.ActualWidth - FixedContentWidth);
        Commands.FlyoutStateChanged += OnFlyoutStateChanged;
    }

    public event EventHandler? StateChanged;

    public bool PausesPointerLock => _isActive && _isRevealed && (_pointerInBar || Commands.IsFlyoutOpen);

    public double ObstructionHeight => _isActive && _isRevealed ? BarHost.Padding.Top + Capsule.Height : 0;

    public int Slots => Commands.Slots;

    private SessionController? Controller { get; set; }

    public void Attach(SessionController controller, ISessionToolbarActions actions)
    {
        Controller = controller;
        _actions = actions;
        Bindings.Update();
        Commands.Attach(controller, actions);
    }

    public void Detach()
    {
        _revealTimer.Stop();
        _concealTimer.Stop();
        Bindings.StopTracking();
        Commands.Detach();
        Controller = null;
        _actions = null;
    }

    public void Activate()
    {
        _isActive = true;
        Visibility = Visibility.Visible;
        Reveal(animated: false);
        ScheduleConceal(InitialConcealDelay);
    }

    public void Deactivate()
    {
        _revealTimer.Stop();
        _concealTimer.Stop();
        RevealStoryboard.Stop();
        ConcealStoryboard.Stop();
        _isActive = false;
        _isRevealed = false;
        _pointerInBar = false;
        _pointerNearBar = false;
        Visibility = Visibility.Collapsed;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void HandlePointerMoved(Point position, bool buttonsPressed, bool pointerLocked)
    {
        if (!_isActive)
        {
            return;
        }
        if (pointerLocked)
        {
            _revealTimer.Stop();
            SetPointerInBar(false);
            return;
        }
        if (_isRevealed)
        {
            var bar = new Rect(BarHost.ActualOffset.X, BarHost.ActualOffset.Y, BarHost.ActualWidth, BarHost.ActualHeight);
            SetPointerInBar(bar.Contains(position));
            _pointerNearBar = new Rect(
                bar.X - ConcealSlack,
                bar.Y - ConcealSlack,
                bar.Width + (2 * ConcealSlack),
                bar.Height + (2 * ConcealSlack)).Contains(position);
            if (_pointerNearBar)
            {
                _concealTimer.Stop();
            }
            else if (!_concealTimer.IsRunning)
            {
                ScheduleConceal(ConcealDelay);
            }
            return;
        }
        if (buttonsPressed || position.Y > RevealEdge)
        {
            _revealTimer.Stop();
        }
        else if (!_revealTimer.IsRunning)
        {
            _revealTimer.Start();
        }
    }

    public void HandlePointerExited()
    {
        if (!_isActive)
        {
            return;
        }
        _revealTimer.Stop();
        _pointerNearBar = false;
        SetPointerInBar(false);
        ScheduleConceal(ConcealDelay);
    }

    private DispatcherQueueTimer CreateTimer(TimeSpan interval, Action tick)
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = interval;
        timer.IsRepeating = false;
        timer.Tick += (_, _) => tick();
        return timer;
    }

    private void Reveal(bool animated = true)
    {
        _revealTimer.Stop();
        if (!_isActive || _isRevealed)
        {
            return;
        }
        _isRevealed = true;
        BarHost.IsHitTestVisible = true;
        ConcealStoryboard.Stop();
        RevealStoryboard.Stop();
        BarTranslate.Y = animated ? -BarHost.ActualHeight : 0;
        if (animated)
        {
            RevealStoryboard.Begin();
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Conceal()
    {
        _concealTimer.Stop();
        if (!_isRevealed)
        {
            return;
        }
        _isRevealed = false;
        _pointerInBar = false;
        _pointerNearBar = false;
        BarHost.IsHitTestVisible = false;
        BarTranslate.Y = 0;
        RevealStoryboard.Stop();
        ConcealAnimation.To = -BarHost.ActualHeight;
        ConcealStoryboard.Begin();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ScheduleConceal(TimeSpan delay)
    {
        _concealTimer.Stop();
        if (!_isRevealed)
        {
            return;
        }
        _concealTimer.Interval = delay;
        _concealTimer.Start();
    }

    private void OnConcealTimerTick()
    {
        if (!_isRevealed || _pointerNearBar)
        {
            return;
        }
        if (Commands.IsFlyoutOpen)
        {
            ScheduleConceal(ConcealDelay);
            return;
        }
        Conceal();
    }

    private void SetPointerInBar(bool inBar)
    {
        if (_pointerInBar == inBar)
        {
            return;
        }
        _pointerInBar = inBar;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnFlyoutStateChanged(object? sender, EventArgs e)
    {
        if (!Commands.IsFlyoutOpen && !_pointerNearBar)
        {
            ScheduleConceal(ConcealDelay);
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => _actions?.Minimize();

    private void OnExitFullScreenClick(object sender, RoutedEventArgs e) => _actions?.ExitFullScreen();

    private void OnCloseClick(object sender, RoutedEventArgs e) => Controller?.Close();
}

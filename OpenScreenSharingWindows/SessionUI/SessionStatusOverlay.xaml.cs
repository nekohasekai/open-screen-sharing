using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed partial class SessionStatusOverlay : UserControl
{
    private readonly DispatcherQueueTimer _hintTimer;

    public SessionStatusOverlay()
    {
        InitializeComponent();
        foreach (var element in new UIElement[] { ProgressOverlay, PointerLockHint })
        {
            var compositor = ElementCompositionPreview.GetElementVisual(element).Compositor;
            ElementCompositionPreview.SetImplicitShowAnimation(element, FadeAnimation(compositor, 0, 1));
            ElementCompositionPreview.SetImplicitHideAnimation(element, FadeAnimation(compositor, 1, 0));
        }
        ProgressTitleText.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            if (ProgressTitleText.Text.Length > 0)
            {
                FrameworkElementAutomationPeer.FromElement(ProgressTitleText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        });
        _hintTimer = DispatcherQueue.CreateTimer();
        _hintTimer.Interval = TimeSpan.FromSeconds(3);
        _hintTimer.IsRepeating = false;
        _hintTimer.Tick += (_, _) => PointerLockHint.Visibility = Visibility.Collapsed;
    }

    private SessionController? Controller { get; set; }

    public void Attach(SessionController controller)
    {
        Controller = controller;
        Bindings.Update();
        controller.PropertyChanged += OnControllerPropertyChanged;
    }

    public void Detach()
    {
        _hintTimer.Stop();
        Bindings.StopTracking();
        if (Controller is { } controller)
        {
            controller.PropertyChanged -= OnControllerPropertyChanged;
        }
        Controller = null;
    }

    public void SetPointerLockHintInset(double top) => PointerLockHint.Margin = new Thickness(0, 12 + top, 0, 0);

    public static string ProgressTitle(SessionPhase phase, ScreenPicture picture, bool hasPicture) =>
        phase switch
        {
            SessionPhase.PreparingCursorsPhase => L.Tr("Preparing Remote Cursors…"),
            SessionPhase.IdlePhase or SessionPhase.ConnectingPhase or SessionPhase.AuthenticatingPhase => L.Tr("Connecting…"),
            SessionPhase.ConnectedPhase when picture.Kind == ScreenPictureKind.None => L.Tr("Connecting…"),
            SessionPhase.ReconnectingPhase => L.Tr("Reconnecting…"),
            SessionPhase.ConnectedPhase when picture.Kind == ScreenPictureKind.Previous && !hasPicture => L.Tr("Reconnecting…"),
            SessionPhase.WaitingForPermissionPhase => L.Tr("Waiting for Permission…"),
            SessionPhase.ConnectedPhase when picture.Kind == ScreenPictureKind.Previous => picture.Change switch
            {
                PictureChange.Reconnection => L.Tr("Reconnecting…"),
                PictureChange.Resize => L.Tr("Changing Resolution…"),
                PictureChange.VideoStart => L.Tr("Starting High Performance…"),
                _ => "",
            },
            _ => "",
        };

    public static bool IsProgressing(SessionPhase phase, ScreenPicture picture, bool hasPicture) =>
        ProgressTitle(phase, picture, hasPicture).Length > 0;

    public static Visibility CancelVisibility(SessionPhase phase) =>
        phase is SessionPhase.WaitingForPermissionPhase ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility DropVisibility(DropTarget? target) =>
        target == DropTarget.Desktop ? Visibility.Visible : Visibility.Collapsed;

    private static ScalarKeyFrameAnimation FadeAnimation(Compositor compositor, float from, float to)
    {
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.Target = "Opacity";
        animation.InsertKeyFrame(0, from);
        animation.InsertKeyFrame(1, to);
        animation.Duration = TimeSpan.FromMilliseconds(200);
        return animation;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Controller?.Close();

    private void OnControllerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SessionController.IsPointerLocked))
        {
            return;
        }
        _hintTimer.Stop();
        if (Controller?.IsPointerLocked != true)
        {
            PointerLockHint.Visibility = Visibility.Collapsed;
            return;
        }
        PointerLockHintText.Text = L.Tr("Press {0} to release the pointer", KeyShortcuts.Shared.PointerRelease.LocalDisplayName);
        PointerLockHint.Visibility = Visibility.Visible;
        _hintTimer.Start();
    }
}

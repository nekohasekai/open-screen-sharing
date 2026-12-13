using System.Globalization;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public static class SessionCommands
{
    private const int SmMaximumTouches = 95;

    private static readonly HashSet<string> ControllerDependencies =
    [
        "",
        nameof(SessionController.Info),
        nameof(SessionController.Capabilities),
        nameof(SessionController.Phase),
        nameof(SessionController.Mode),
        nameof(SessionController.IsControlling),
        nameof(SessionController.CanLockPointer),
        nameof(SessionController.Displays),
        nameof(SessionController.UsesHighPerformance),
        nameof(SessionController.PictureMatchesWindow),
        nameof(SessionController.SupportsHdr),
        nameof(SessionController.CanUseHdr),
        nameof(SessionController.HdrEnabled),
        nameof(SessionController.ReceivesAudio),
        nameof(SessionController.SendsAudio),
        nameof(SessionController.IsPointerLockOn),
        nameof(SessionController.IsNativeTouchOn),
        nameof(SessionController.ClipboardSharing),
        nameof(SessionController.IsZoomModeOn),
        nameof(SessionController.ScaleMode),
    ];

    public static bool AffectsCommands(string? controllerProperty) =>
        ControllerDependencies.Contains(controllerProperty ?? "");

    public static string Title(this SessionCommand command) =>
        command switch
        {
            SessionCommand.ZoomMode => L.Tr("Zoom Mode"),
            SessionCommand.Scale => L.Tr("Scaling"),
            SessionCommand.Displays => L.Tr("Displays"),
            SessionCommand.Quality => L.Tr("Quality"),
            SessionCommand.Resolution => L.Tr("Resolution"),
            SessionCommand.Hdr => L.Tr("High Dynamic Range"),
            SessionCommand.Audio => L.Tr("Receive Audio"),
            SessionCommand.SendAudio => L.Tr("Send Audio"),
            SessionCommand.Observe => L.Tr("Observe Mode"),
            SessionCommand.PointerLock => L.Tr("Pointer Lock"),
            SessionCommand.NativeTouch => L.Tr("Native Touch"),
            SessionCommand.QuickInput => L.Tr("Quick Input"),
            SessionCommand.Clipboard => L.Tr("Clipboard"),
            SessionCommand.DebugInfo => L.Tr("Debug Panel"),
            _ => command.SystemCommandOf()!.Value.Title(),
        };

    public static string Glyph(this SessionCommand command) =>
        command switch
        {
            SessionCommand.ZoomMode => AppIcons.ZoomIn,
            SessionCommand.Scale => AppIcons.ArrowMaximizeTopLeftBottomRight,
            SessionCommand.Displays => AppIcons.Desktop,
            SessionCommand.Quality => AppIcons.RectangleLandscapeSparkle,
            SessionCommand.Resolution => AppIcons.ResizeImage,
            SessionCommand.Hdr => AppIcons.BrightnessHigh,
            SessionCommand.Audio => AppIcons.Speaker2,
            SessionCommand.SendAudio => AppIcons.Mic,
            SessionCommand.Observe => AppIcons.Eye,
            SessionCommand.PointerLock => AppIcons.Cursor,
            SessionCommand.NativeTouch => AppIcons.HandPoint,
            SessionCommand.QuickInput => AppIcons.TextT,
            SessionCommand.MissionControl => AppIcons.Board,
            SessionCommand.AppWindows => AppIcons.WindowMultiple,
            SessionCommand.ShowDesktop => AppIcons.DesktopMac,
            SessionCommand.Launchpad => AppIcons.Apps,
            SessionCommand.Clipboard => AppIcons.Clipboard,
            SessionCommand.DebugInfo => AppIcons.DesktopPulse,
            _ => throw new ArgumentOutOfRangeException(nameof(command)),
        };

    public static string Title(this SessionCommandCategory category) =>
        category switch
        {
            SessionCommandCategory.View => L.Tr("View"),
            SessionCommandCategory.Sound => L.Tr("Sound"),
            SessionCommandCategory.Control => L.Tr("Control"),
            SessionCommandCategory.Clipboard => L.Tr("Clipboard"),
            SessionCommandCategory.Debug => L.Tr("Debug"),
            _ => throw new ArgumentOutOfRangeException(nameof(category)),
        };

    public static string Glyph(this SessionCommandCategory category) =>
        category switch
        {
            SessionCommandCategory.View => AppIcons.Desktop,
            SessionCommandCategory.Sound => AppIcons.Speaker2,
            SessionCommandCategory.Control => AppIcons.DesktopCursor,
            SessionCommandCategory.Clipboard => AppIcons.Clipboard,
            SessionCommandCategory.Debug => AppIcons.Bug,
            _ => throw new ArgumentOutOfRangeException(nameof(category)),
        };

    public static SystemCommand? SystemCommandOf(this SessionCommand command) =>
        command switch
        {
            SessionCommand.MissionControl => SystemCommand.MissionControl,
            SessionCommand.AppWindows => SystemCommand.AppWindows,
            SessionCommand.ShowDesktop => SystemCommand.ShowDesktop,
            SessionCommand.Launchpad => SystemCommand.Launchpad,
            _ => null,
        };

    public static SessionCommand? Command(this ShortcutAction action) =>
        action switch
        {
            ShortcutAction.ZoomMode => SessionCommand.ZoomMode,
            ShortcutAction.ActualSize => SessionCommand.Scale,
            ShortcutAction.Hdr => SessionCommand.Hdr,
            ShortcutAction.ReceiveAudio => SessionCommand.Audio,
            ShortcutAction.SendAudio => SessionCommand.SendAudio,
            ShortcutAction.Observe => SessionCommand.Observe,
            ShortcutAction.PointerLock => SessionCommand.PointerLock,
            ShortcutAction.MissionControl => SessionCommand.MissionControl,
            ShortcutAction.AppWindows => SessionCommand.AppWindows,
            ShortcutAction.ShowDesktop => SessionCommand.ShowDesktop,
            ShortcutAction.Launchpad => SessionCommand.Launchpad,
            ShortcutAction.DebugPanel => SessionCommand.DebugInfo,
            _ => null,
        };

    public static bool AppliesTo(this SessionCommand command, RemotePlatform platform) =>
        command switch
        {
            SessionCommand.MissionControl or SessionCommand.AppWindows or
                SessionCommand.ShowDesktop or SessionCommand.Launchpad => platform == RemotePlatform.Mac,
            SessionCommand.NativeTouch => Win32.GetSystemMetrics(SmMaximumTouches) > 0,
            _ => true,
        };

    public static bool IsOffered(this SessionCommand command, SessionController controller)
    {
        if (!command.AppliesTo(controller.Info.Platform))
        {
            return false;
        }
        var capabilities = controller.Capabilities;
        var known = capabilities != SessionCapabilities.None;
        bool Offers(SessionCapabilities capability) => !known || capabilities.HasFlag(capability);

        return command switch
        {
            SessionCommand.ZoomMode or SessionCommand.DebugInfo => true,
            SessionCommand.Scale => !controller.PictureMatchesWindow,
            SessionCommand.Quality => !controller.UsesHighPerformance && Offers(SessionCapabilities.Quality),
            SessionCommand.Audio => controller.UsesHighPerformance || capabilities.HasFlag(SessionCapabilities.Audio),
            SessionCommand.SendAudio => controller.Route.RemoteProtocol == RemoteProtocol.Rdp,
            SessionCommand.Displays => controller.Displays.Count > 1 && !controller.UsesHighPerformance,
            SessionCommand.Resolution => controller.WantsVirtualDisplay && Offers(SessionCapabilities.VirtualDisplay),
            SessionCommand.Hdr => controller.UsesHighPerformance &&
                                  Offers(SessionCapabilities.HighPerformance) &&
                                  controller.SupportsHdr,
            SessionCommand.Observe => Offers(SessionCapabilities.Control) && Offers(SessionCapabilities.Observe),
            SessionCommand.PointerLock or SessionCommand.QuickInput => Offers(SessionCapabilities.Control),
            SessionCommand.NativeTouch => capabilities.HasFlag(SessionCapabilities.Touch),
            SessionCommand.Clipboard => Offers(SessionCapabilities.Clipboard),
            _ => !known || controller.CanPerform(command.SystemCommandOf()!.Value),
        };
    }

    public static bool IsEnabled(this SessionCommand command, SessionController controller) =>
        command switch
        {
            SessionCommand.ZoomMode or SessionCommand.Scale or SessionCommand.Quality or
                SessionCommand.Audio or SessionCommand.SendAudio or SessionCommand.DebugInfo => true,
            SessionCommand.Displays or SessionCommand.Clipboard => controller.Phase is SessionPhase.ConnectedPhase,
            SessionCommand.Hdr => controller.CanUseHdr,
            SessionCommand.Observe => controller.Capabilities.HasFlag(SessionCapabilities.Control),
            SessionCommand.PointerLock => controller.CanLockPointer,
            _ => controller.IsControlling,
        };

    public static bool IsAvailable(this SessionCommand command, SessionController controller) =>
        command.IsOffered(controller) && command.IsEnabled(controller);

    public static bool IsToggle(this SessionCommand command) =>
        command is SessionCommand.ZoomMode or SessionCommand.Hdr or SessionCommand.Audio or SessionCommand.SendAudio or
            SessionCommand.Observe or SessionCommand.PointerLock or SessionCommand.NativeTouch or SessionCommand.DebugInfo;

    public static bool IsSelected(this SessionCommand command, SessionController controller) =>
        command switch
        {
            SessionCommand.ZoomMode => controller.IsZoomModeOn,
            SessionCommand.Hdr => controller.HdrEnabled && controller.CanUseHdr,
            SessionCommand.Audio => controller.ReceivesAudio,
            SessionCommand.SendAudio => controller.SendsAudio,
            SessionCommand.Observe => controller.Mode == SessionMode.Observe,
            SessionCommand.PointerLock => controller.IsPointerLockOn,
            SessionCommand.NativeTouch => controller.IsNativeTouchOn,
            SessionCommand.Clipboard => controller.ClipboardSharing,
            SessionCommand.DebugInfo => AppSettings.Shared.ShowsDebugInfo,
            _ => false,
        };

    public static string Title(this SessionCommand command, SessionController controller) =>
        command != SessionCommand.Scale ? command.Title()
        : controller.ScaleMode == ScaleMode.Fit ? L.Tr("Zoom to Actual Size")
        : L.Tr("Zoom to Fit");

    public static string Glyph(this SessionCommand command, SessionController controller) =>
        command == SessionCommand.Scale && controller.ScaleMode != ScaleMode.Fit ? AppIcons.ArrowFit : command.Glyph();

    public static void Perform(this SessionCommand command, SessionController controller)
    {
        switch (command)
        {
            case SessionCommand.ZoomMode:
                controller.SetZoomMode(!controller.IsZoomModeOn);
                break;
            case SessionCommand.Scale:
                controller.SetScale(controller.ScaleMode == ScaleMode.Fit ? ScaleMode.ActualSize : ScaleMode.Fit);
                break;
            case SessionCommand.Hdr:
                controller.SetHdr(!(controller.HdrEnabled && controller.CanUseHdr));
                break;
            case SessionCommand.Audio:
                controller.SetReceivesAudio(!controller.ReceivesAudio);
                break;
            case SessionCommand.SendAudio:
                controller.SetSendsAudio(!controller.SendsAudio);
                break;
            case SessionCommand.Observe:
                controller.SetMode(controller.Mode == SessionMode.Observe ? SessionMode.Control : SessionMode.Observe);
                break;
            case SessionCommand.PointerLock:
                controller.SetPointerLock(!controller.IsPointerLockOn);
                break;
            case SessionCommand.NativeTouch:
                controller.SetNativeTouch(!controller.IsNativeTouchOn);
                break;
            case SessionCommand.DebugInfo:
                AppSettings.Shared.ShowsDebugInfo = !AppSettings.Shared.ShowsDebugInfo;
                break;
            case SessionCommand.MissionControl or SessionCommand.AppWindows or SessionCommand.ShowDesktop or SessionCommand.Launchpad:
                controller.Perform(command.SystemCommandOf()!.Value);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(command));
        }
    }

    public static bool CanReceiveClipboard(this SessionController controller) =>
        controller.CanSendClipboard() && controller.Capabilities.HasFlag(SessionCapabilities.ClipboardRequest);

    public static bool CanSendClipboard(this SessionController controller) =>
        SessionCommand.Clipboard.IsEnabled(controller) && !controller.ClipboardSharing;

    public static string ResolutionScaleTitle(double scale) =>
        Math.Abs(scale - 1.0) < 0.001
            ? L.Tr("Native")
            : L.Tr("{0}×", scale.ToString("0.##", CultureInfo.CurrentCulture));
}

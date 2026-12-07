using System.Text.Json.Serialization;
using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Model;

public enum SystemCommand
{
    MissionControl,
    AppWindows,
    ShowDesktop,
    Launchpad,
}

public static class SystemCommandExtensions
{
    public static string Title(this SystemCommand command) =>
        command switch
        {
            SystemCommand.MissionControl => L.Tr("Mission Control"),
            SystemCommand.AppWindows => L.Tr("App Windows"),
            SystemCommand.ShowDesktop => L.Tr("Desktop"),
            SystemCommand.Launchpad => L.Tr("Apps"),
            _ => "",
        };

    public static KeyChord? FallbackChord(this SystemCommand command) =>
        command switch
        {
            SystemCommand.MissionControl => new KeyChord(EventModifiers.Control, MacKey.Up),
            SystemCommand.AppWindows => new KeyChord(EventModifiers.Control, MacKey.Down),
            SystemCommand.ShowDesktop => new KeyChord(EventModifiers.None, MacKey.Function(11)),
            _ => null,
        };
}

public enum ShortcutGroup
{
    File,
    Edit,
    View,
    Sound,
    Control,
    Debug,
}

public static class ShortcutGroupExtensions
{
    public static string Title(this ShortcutGroup group) =>
        group switch
        {
            ShortcutGroup.File => L.Tr("File"),
            ShortcutGroup.Edit => L.TrDefault("Edit Menu", "Edit"),
            ShortcutGroup.View => L.Tr("View"),
            ShortcutGroup.Sound => L.Tr("Sound"),
            ShortcutGroup.Control => L.Tr("Control"),
            ShortcutGroup.Debug => L.Tr("Debug"),
            _ => "",
        };

    public static IReadOnlyList<ShortcutAction> Actions(this ShortcutGroup group) =>
        Enum.GetValues<ShortcutAction>().Where(a => a.Group() == group).ToArray();
}

[JsonConverter(typeof(CamelCaseEnumJsonConverter<ShortcutAction>))]
public enum ShortcutAction
{
    NewConnection,
    Disconnect,
    SyncClipboard,
    ReceiveClipboard,
    SendClipboard,
    ViewAsIcons,
    ViewAsList,
    ZoomMode,
    ActualSize,
    Display1,
    Display2,
    Display3,
    Display4,
    Display5,
    Display6,
    Display7,
    Display8,
    AllDisplays,
    AdaptiveQuality,
    FullQuality,
    Hdr,
    CustomizeToolbar,
    ReceiveAudio,
    SendAudio,
    Observe,
    PointerLock,
    MissionControl,
    AppWindows,
    ShowDesktop,
    Launchpad,
    DebugPanel,
}

public static class ShortcutActionExtensions
{
    public static ShortcutGroup Group(this ShortcutAction action) =>
        action switch
        {
            ShortcutAction.NewConnection or ShortcutAction.Disconnect => ShortcutGroup.File,
            ShortcutAction.SyncClipboard or ShortcutAction.ReceiveClipboard or ShortcutAction.SendClipboard => ShortcutGroup.Edit,
            ShortcutAction.ReceiveAudio or ShortcutAction.SendAudio => ShortcutGroup.Sound,
            ShortcutAction.Observe or ShortcutAction.PointerLock or
                ShortcutAction.MissionControl or ShortcutAction.AppWindows or
                ShortcutAction.ShowDesktop or ShortcutAction.Launchpad => ShortcutGroup.Control,
            ShortcutAction.DebugPanel => ShortcutGroup.Debug,
            _ => ShortcutGroup.View,
        };

    public static string Title(this ShortcutAction action) =>
        action switch
        {
            ShortcutAction.NewConnection => L.Tr("New Connection"),
            ShortcutAction.Disconnect => L.Tr("Disconnect"),
            ShortcutAction.SyncClipboard => L.Tr("Sync Clipboard"),
            ShortcutAction.ReceiveClipboard => L.Tr("Receive Clipboard"),
            ShortcutAction.SendClipboard => L.Tr("Send Clipboard"),
            ShortcutAction.ViewAsIcons => L.Tr("View as Icons"),
            ShortcutAction.ViewAsList => L.Tr("View as List"),
            ShortcutAction.ZoomMode => L.Tr("Zoom Mode"),
            ShortcutAction.ActualSize => L.Tr("Zoom to Fit / Actual Size"),
            ShortcutAction.Display1 or ShortcutAction.Display2 or ShortcutAction.Display3 or ShortcutAction.Display4 or
                ShortcutAction.Display5 or ShortcutAction.Display6 or ShortcutAction.Display7 or ShortcutAction.Display8 =>
                L.Tr("Display {0}", (action - ShortcutAction.Display1) + 1),
            ShortcutAction.AllDisplays => L.Tr("All Displays"),
            ShortcutAction.AdaptiveQuality => SessionQuality.Adaptive.Title(),
            ShortcutAction.FullQuality => SessionQuality.Full.Title(),
            ShortcutAction.Hdr => L.Tr("High Dynamic Range"),
            ShortcutAction.CustomizeToolbar => L.Tr("Customize Toolbar"),
            ShortcutAction.ReceiveAudio => L.Tr("Receive Audio"),
            ShortcutAction.SendAudio => L.Tr("Send Audio"),
            ShortcutAction.Observe => L.Tr("Observe Mode"),
            ShortcutAction.PointerLock => L.Tr("Pointer Lock"),
            ShortcutAction.MissionControl => SystemCommand.MissionControl.Title(),
            ShortcutAction.AppWindows => SystemCommand.AppWindows.Title(),
            ShortcutAction.ShowDesktop => SystemCommand.ShowDesktop.Title(),
            ShortcutAction.Launchpad => SystemCommand.Launchpad.Title(),
            ShortcutAction.DebugPanel => L.Tr("Debug Panel"),
            _ => "",
        };
}

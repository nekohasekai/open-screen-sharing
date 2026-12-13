using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Io.Nekohasekai.ScreenSharing.App;

// microsoft/fluentui-system-icons@e4d15eae, Filled subset. The line box matches
// the square em and each left side bearing matches the glyph's original xMin.
public static class AppIcons
{
    public const string Add = "\uF108";
    public const string AddCircle = "\uE005";
    public const string Apps = "\uF132";
    public const string ArrowClockwise = "\uE0AA";
    public const string ArrowDown = "\uF147";
    public const string ArrowDownload = "\uF14F";
    public const string ArrowFit = "\uF14E";
    public const string ArrowImport = "\U000F0397";
    public const string ArrowMaximizeTopLeftBottomRight = "\U000F0B0F";
    public const string ArrowRight = "\uE0EA";
    public const string ArrowSync = "\uE110";
    public const string ArrowUndo = "\uE126";
    public const string ArrowUp = "\uF1B4";
    public const string ArrowUpload = "\uE132";
    public const string Board = "\uE166";
    public const string Branch = "\uF0A6";
    public const string BrightnessHigh = "\uE20A";
    public const string Bug = "\uE219";
    public const string Checkmark = "\uE319";
    public const string CheckmarkCircle = "\uF297";
    public const string ChevronDown = "\uF2A1";
    public const string ChevronRight = "\uF2AE";
    public const string Clipboard = "\uE357";
    public const string Code = "\uF339";
    public const string Cursor = "\U000F0171";
    public const string Delete = "\uE487";
    public const string Desktop = "\uF359";
    public const string DesktopCursor = "\uE497";
    public const string DesktopMac = "\uE4A4";
    public const string DesktopPulse = "\uE4A8";
    public const string DesktopTower = "\U000F0119";
    public const string Dismiss = "\uF367";
    public const string Document = "\uE4E3";
    public const string DocumentError = "\uF38B";
    public const string Edit = "\uF3DB";
    public const string Eye = "\uE5FE";
    public const string FolderOpen = "\uF431";
    public const string FullScreenMinimize = "\uE693";
    public const string Globe = "\uE6BE";
    public const string Grid = "\uE6D0";
    public const string HandPoint = "\U000F0600";
    public const string HardDrive = "\uF0EA";
    public const string Info = "\uF4A9";
    public const string Key = "\uE74E";
    public const string Keyboard = "\uE758";
    public const string Laptop = "\uF4CD";
    public const string List = "\uE787";
    public const string Mic = "\uE806";
    public const string MoreHorizontal = "\uE831";
    public const string Options = "\uF590";
    public const string ReOrderDotsVertical = "\uE9FF";
    public const string RectangleLandscapeSparkle = "\U000F0328";
    public const string ResizeImage = "\uEA1C";
    public const string Save = "\uEA4B";
    public const string Settings = "\uF6B2";
    public const string Speaker2 = "\uEB4A";
    public const string Subtract = "\uEBC8";
    public const string TextT = "\uF565";
    public const string Wifi4 = "\uF8CA";
    public const string WindowMultiple = "\uEE78";
    public const string WindowSettings = "\uEE7D";
    public const string ZoomIn = "\uEE8E";

    internal static FontIcon Create(string glyph) =>
        new()
        {
            FontFamily = (FontFamily)Application.Current.Resources["FilledIconFont"],
            FontSize = 16,
            Glyph = glyph,
        };
}

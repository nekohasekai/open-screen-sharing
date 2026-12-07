using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Io.Nekohasekai.ScreenSharing.Home;

public static class ComputerSymbol
{
    public static Brush? Tint(DeviceAppearance? device) =>
        device?.Color is { } color ? new SolidColorBrush(Color.FromArgb(255, color.R, color.G, color.B)) : null;

    public static Visibility TintedVisibility(DeviceAppearance? device, ComputerAvailability availability) =>
        device?.Color is not null && availability != ComputerAvailability.Unavailable ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility NeutralVisibility(DeviceAppearance? device, ComputerAvailability availability) =>
        device?.Color is not null && availability != ComputerAvailability.Unavailable ? Visibility.Collapsed : Visibility.Visible;

    public static double Opacity(ComputerAvailability availability) =>
        availability == ComputerAvailability.Unavailable ? 0.5 : 1;

    public static Visibility AvailableVisibility(ComputerAvailability availability) =>
        availability == ComputerAvailability.Available ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility UnavailableVisibility(ComputerAvailability availability) =>
        availability == ComputerAvailability.Unavailable ? Visibility.Visible : Visibility.Collapsed;
}

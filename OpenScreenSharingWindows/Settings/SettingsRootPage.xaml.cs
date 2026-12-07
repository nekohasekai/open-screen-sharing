using Io.Nekohasekai.ScreenSharing.App;
using Microsoft.UI.Xaml;
using Windows.System;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class SettingsRootPage : SettingsPage
{
    private static readonly Uri SourceCodeUri = new("https://github.com/nekohasekai/open-screen-sharing");

    public SettingsRootPage()
    {
        InitializeComponent();
        PageHeader.SetTitle(this, L.Tr("Settings"));
    }

    private void OnAppClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(AppSettingsPage));

    private void OnKeyboardClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(KeyboardSettingsPage));

    private void OnQuickInputClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(QuickInputPage));

    private void OnControlClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(ControlSettingsPage));

    private void OnSourceCodeClick(object sender, RoutedEventArgs e) => _ = Launcher.LaunchUriAsync(SourceCodeUri);
}

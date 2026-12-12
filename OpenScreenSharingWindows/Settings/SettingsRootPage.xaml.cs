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

    protected override void OnAttached()
    {
        try
        {
            var unread = CrashReports.List().Count(report => !report.IsRead);
            UnreadReports.Value = unread;
            UnreadReports.Visibility = XamlBind.VisibleIfAny(unread);
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning($"[app] read crash reports: {error.Message}");
            UnreadReports.Visibility = Visibility.Collapsed;
        }
    }

    private void OnAppClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(AppSettingsPage));

    private void OnKeyboardClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(KeyboardSettingsPage));

    private void OnQuickInputClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(QuickInputPage));

    private void OnControlClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(ControlSettingsPage));

    private void OnCrashReportsClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(CrashReportsPage));

    private void OnSourceCodeClick(object sender, RoutedEventArgs e) => _ = Launcher.LaunchUriAsync(SourceCodeUri);
}

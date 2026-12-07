using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class ControlSettingsPage : SettingsPage, INotifyPropertyChanged
{
    public ControlSettingsPage()
    {
        InitializeComponent();
        PageHeader.SetTitle(this, L.Tr("Control"));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string CursorStyleSummary =>
        AppSettings.Shared.CursorStyle switch
        {
            CursorStyle.RemoteCursor => L.Tr("Remote Style"),
            CursorStyle.ThemeCursor theme => CursorThemeStore.Shared.Theme(theme.Id)?.Name ?? "",
            _ => L.Tr("System Style"),
        };

    protected override void OnAttached()
    {
        AppSettings.Shared.PropertyChanged += OnSummarySourceChanged;
        CursorThemeStore.Shared.PropertyChanged += OnSummarySourceChanged;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CursorStyleSummary)));
    }

    protected override void OnDetached()
    {
        AppSettings.Shared.PropertyChanged -= OnSummarySourceChanged;
        CursorThemeStore.Shared.PropertyChanged -= OnSummarySourceChanged;
    }

    private void OnSummarySourceChanged(object? sender, PropertyChangedEventArgs e) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CursorStyleSummary)));

    private void OnCursorStyleClick(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(CursorStylePage));
}

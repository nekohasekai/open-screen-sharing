using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Update;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class LanguageOption(string? code, string name) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string? Code { get; } = code;

    public string Name
    {
        get => name;
        set
        {
            name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }
}

public sealed partial class AppSettingsPage : SettingsPage, INotifyPropertyChanged
{
    private readonly LanguageOption _systemLanguage;
    private long? _cacheSize;

    public AppSettingsPage()
    {
        InitializeComponent();
        PageHeader.SetTitle(this, L.Tr("App"));

        var selected = AppLanguage.Selected;
        _systemLanguage = new LanguageOption(null, AppLanguage.SystemDefaultName(selected));
        List<LanguageOption> languages =
        [
            _systemLanguage,
            .. AppLanguage.Available.Select(language => new LanguageOption(language.Code, language.Name)),
        ];
        LanguageBox.ItemsSource = languages;
        LanguageBox.SelectedItem = languages.Find(option => string.Equals(option.Code, selected, StringComparison.OrdinalIgnoreCase))
                                   ?? _systemLanguage;
        LanguageBox.SelectionChanged += OnLanguageSelectionChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public long? CacheSize
    {
        get => _cacheSize;
        private set
        {
            _cacheSize = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CacheSize)));
        }
    }

    protected override void OnAttached()
    {
        Bindings.Update();
        _ = RefreshCacheSizeAsync();
    }

    protected override void OnDetached() => Bindings.StopTracking();

    public string CacheSizeText(long? size) => size is { } bytes ? Formatting.ByteSize(bytes) : "";

    public Visibility ClearCacheVisibility(long? size) => size > 0 ? Visibility.Visible : Visibility.Collapsed;

    public int TrackIndex(UpdateTrack track) => (int)track;

    public void SetTrackIndex(int index) => UpdateManager.Shared.Track = (UpdateTrack)index;

    public string CheckUpdatesHeader(bool isChecking) => isChecking ? L.Tr("Checking…") : L.Tr("Check for Updates…");

    private void OnLanguageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageBox.SelectedItem is not LanguageOption option ||
            string.Equals(option.Code, AppLanguage.Selected, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        AppLanguage.Select(option.Code);
        _systemLanguage.Name = AppLanguage.SystemDefaultName(option.Code);
        _ = Dialogs.ShowAlertAsync(new AlertState(
            Title: L.Tr("Language Changed"),
            Message: L.Tr("Takes effect after you restart the app."),
            Actions:
            [
                new AlertAction(L.Tr("Later"), AlertRole.Cancel),
                new AlertAction(L.Tr("Restart"), IsDefault: true, Perform: Relaunch),
            ]), XamlRoot);
    }

    private void Relaunch()
    {
        try
        {
            ScreenSharingApp.Current.Relaunch();
        }
        catch (Exception error)
        {
            _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Restart Failed"), error), XamlRoot);
        }
    }

    private async void OnClearCacheClick(object sender, RoutedEventArgs e)
    {
        CacheSize = null;
        try
        {
            await Task.Run(AppDirectory.ClearCaches);
        }
        catch (Exception error)
        {
            _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Clearing Cache Failed"), error), XamlRoot);
        }
        await RefreshCacheSizeAsync();
    }

    private async Task RefreshCacheSizeAsync() => CacheSize = await Task.Run(AppDirectory.CacheSize);

    private void OnSetTokenClick(object sender, RoutedEventArgs e) => _ = Dialogs.ShowAsync(new GitHubTokenDialog(), XamlRoot);

    private void OnCheckUpdatesClick(object sender, RoutedEventArgs e) => _ = UpdateManager.Shared.CheckAsync(manually: true);
}

using System.Text.Json;
using Io.Nekohasekai.ScreenSharing.App;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Navigation;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class CrashMetadataRow(string key, string value)
{
    public string Key { get; } = key;
    public string Value { get; } = value;
}

public sealed partial class CrashReportFilePage : SettingsPage
{
    private CrashReportFile _file = null!;

    public CrashReportFilePage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Disabled;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _file = (CrashReportFile)e.Parameter;
        PageHeader.SetTitle(this, CrashReportPage.FileTitle(_file.Name));
    }

    protected override async void OnAttached()
    {
        try
        {
            var text = await _file.ReadTextAsync();
            if (!IsLoaded)
            {
                return;
            }
            if (_file.Name == "metadata.json")
            {
                using var metadata = JsonDocument.Parse(text);
                Metadata.ItemsSource = metadata.RootElement.EnumerateObject()
                    .Select(entry => new CrashMetadataRow(entry.Name, entry.Value.ToString()))
                    .Where(row => row.Value.Length > 0)
                    .ToList();
                Metadata.Visibility = Visibility.Visible;
            }
            else
            {
                LogText.Text = text;
                Log.Visibility = Visibility.Visible;
            }
        }
        catch (Exception error)
        {
            if (IsLoaded)
            {
                _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Load Failed"), error.Message, onClose: Frame.GoBack), XamlRoot);
            }
        }
        finally
        {
            LoadingFile.IsActive = false;
        }
    }
}

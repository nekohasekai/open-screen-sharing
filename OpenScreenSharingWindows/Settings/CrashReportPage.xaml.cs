using Io.Nekohasekai.ScreenSharing.App;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class CrashReportPage : SettingsPage
{
    private CrashReport _report = null!;

    public CrashReportPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Disabled;
    }

    public static string FileTitle(string name) => name switch
    {
        "metadata.json" => L.Tr("Metadata"),
        "native.log" => L.Tr("Crash Report"),
        "go.log" => L.Tr("Go Crash Log"),
        "managed.log" => L.Tr(".NET Crash Log"),
        _ => name,
    };

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _report = (CrashReport)e.Parameter;
        PageHeader.SetTitle(this, CrashReportsPage.ReportTitle(_report.CrashedAt));
    }

    protected override void OnAttached()
    {
        try
        {
            Files.ItemsSource = _report.Files;
            DumpNotice.Visibility = _report.HasDump ? Visibility.Visible : Visibility.Collapsed;
            if (!_report.IsRead)
            {
                _report.MarkRead();
            }
        }
        catch (Exception error)
        {
            _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Load Failed"), error.Message, onClose: Frame.GoBack), XamlRoot);
        }
    }

    private void OnFileClick(object sender, RoutedEventArgs e) =>
        Frame.Navigate(typeof(CrashReportFilePage), ((SettingsCard)sender).DataContext);

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        SaveButton.IsEnabled = DeleteButton.IsEnabled = false;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
                SuggestedFileName = Path.GetFileNameWithoutExtension(_report.FileName),
            };
            picker.FileTypeChoices.Add("ZIP", new List<string> { ".zip" });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(ScreenSharingApp.Current.MainWindow!));
            if (await picker.PickSaveFileAsync() is { } file)
            {
                SaveIcon.Visibility = Visibility.Collapsed;
                Saving.IsActive = true;
                await _report.ExportAsync(file.Path);
            }
        }
        catch (Exception error)
        {
            _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Save Failed"), error), XamlRoot);
        }
        finally
        {
            Saving.IsActive = false;
            SaveIcon.Visibility = Visibility.Visible;
            SaveButton.IsEnabled = DeleteButton.IsEnabled = true;
        }
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e) => CrashReportsPage.ConfirmDelete(this, _report, Frame.GoBack);
}

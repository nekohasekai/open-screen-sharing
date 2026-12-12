using System.Globalization;
using Io.Nekohasekai.ScreenSharing.App;
using Microsoft.UI.Xaml;
using FontWeight = Windows.UI.Text.FontWeight;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class CrashReportsPage : SettingsPage
{
    public CrashReportsPage()
    {
        InitializeComponent();
        PageHeader.SetTitle(this, L.Tr("Crash Report"));
    }

    public static string ReportTitle(DateTimeOffset date) => date.ToLocalTime().ToString("G", CultureInfo.CurrentCulture);

    public static FontWeight ReportWeight(bool isRead) => isRead ? FontWeights.Normal : FontWeights.SemiBold;

    protected override void OnAttached() => Reload();

    private void Reload()
    {
        try
        {
            var reports = CrashReports.List();
            Reports.ItemsSource = reports;
            MoreButton.Visibility = ReportList.Visibility = XamlBind.VisibleIfAny(reports.Count);
            EmptyState.Visibility = XamlBind.VisibleIfNot(reports.Count > 0);
        }
        catch (Exception error)
        {
            _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Load Failed"), error.Message, onClose: Frame.GoBack), XamlRoot);
        }
    }

    private void OnReportClick(object sender, RoutedEventArgs e) =>
        Frame.Navigate(typeof(CrashReportPage), ((SettingsCard)sender).DataContext);

    private void OnDeleteAllClick(object sender, RoutedEventArgs e) => ConfirmDelete(this, null, Reload);

    internal static void ConfirmDelete(SettingsPage page, CrashReport? report, Action afterDelete)
    {
        var alert = new AlertState(
            report is null ? L.Tr("Delete All?") : L.Tr("Delete “{0}”?", ReportTitle(report.CrashedAt)),
            Actions:
            [
                new AlertAction(report is null ? L.Tr("Delete All") : L.Tr("Delete"), AlertRole.Destructive, Perform: Delete),
                new AlertAction(L.Tr("Cancel"), AlertRole.Cancel, IsDefault: true),
            ]);
        _ = page.Dialogs.ShowAlertAsync(alert, page.XamlRoot);

        void Delete()
        {
            try
            {
                if (report is null)
                {
                    CrashReports.DeleteAll();
                }
                else
                {
                    report.Delete();
                }
                afterDelete();
            }
            catch (Exception error)
            {
                _ = page.Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Delete Failed"), error), page.XamlRoot);
            }
        }
    }
}

using Io.Nekohasekai.ScreenSharing.App;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace Io.Nekohasekai.ScreenSharing.Update;

public sealed partial class UpdateDialog : ContentDialog, IDisposable
{
    private readonly AvailableUpdate _update;

    public UpdateDialog(AvailableUpdate update)
    {
        _update = update;
        InitializeComponent();
        ReleaseNotes.Render(NotesBlock, update.Notes);
        DialogQueue.TrackRootSize(this, size => NotesScroll.MaxHeight = Math.Clamp(size.Height - 300, 80, 360));
    }

    private string DialogTitle =>
        _update.Track == UpdateTrack.Nightly
            ? L.Tr("A New Nightly Build Is Available")
            : L.Tr("A New Release Is Available");

    private string VersionDescription => $"{_update.Version} ({_update.Build})";

    private Visibility ViewReleaseVisibility =>
        _update.Track == UpdateTrack.Stable ? Visibility.Visible : Visibility.Collapsed;

    private Visibility NotesVisibility =>
        string.IsNullOrWhiteSpace(_update.Notes) ? Visibility.Collapsed : Visibility.Visible;

    private bool IsIdle(UpdatePhase phase) => phase == UpdatePhase.Idle;

    private bool IsInstalling(UpdatePhase phase) => phase == UpdatePhase.Installing;

    private Visibility ProgressVisibility(UpdatePhase phase) =>
        phase == UpdatePhase.Idle ? Visibility.Collapsed : Visibility.Visible;

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args) =>
        UpdateButton.Focus(FocusState.Programmatic);

    private void OnViewReleaseClick(object sender, RoutedEventArgs e) => _ = Launcher.LaunchUriAsync(_update.Page);

    private void OnUpdateClick(object sender, RoutedEventArgs e) => _ = InstallAsync();

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogQueue.Close(this);

    private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (!DialogQueue.IsSuspended(this) && UpdateManager.Shared.Phase != UpdatePhase.Idle)
        {
            args.Cancel = true;
        }
    }

    public void Dispose() => Bindings.StopTracking();

    private async Task InstallAsync()
    {
        if (await UpdateManager.Shared.InstallAsync(_update) && UpdateManager.Shared.Phase == UpdatePhase.Idle)
        {
            DialogQueue.Close(this);
        }
    }
}

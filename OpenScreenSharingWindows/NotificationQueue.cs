using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Update;
using Microsoft.UI.Xaml;

namespace Io.Nekohasekai.ScreenSharing;

internal sealed class NotificationQueue(DialogQueue dialogs, FrameworkElement host)
{
    private bool _isClosed;
    private bool _showingAlert;
    private bool _showingUpdateDialog;

    public void Start()
    {
        StorageNotice.Shared.PropertyChanged += OnStorageNoticeChanged;
        UpdateManager.Shared.PropertyChanged += OnUpdateManagerChanged;
        Drain();
    }

    public void Close()
    {
        _isClosed = true;
        StorageNotice.Shared.PropertyChanged -= OnStorageNoticeChanged;
        UpdateManager.Shared.PropertyChanged -= OnUpdateManagerChanged;
    }

    private void OnStorageNoticeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StorageNotice.Alert))
        {
            Drain();
        }
    }

    private void OnUpdateManagerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UpdateManager.Alert) or nameof(UpdateManager.Presented))
        {
            Drain();
        }
    }

    private void Drain()
    {
        if (_isClosed || _showingAlert || host.XamlRoot is null)
        {
            return;
        }

        if (StorageNotice.Shared.Alert is { } storageAlert)
        {
            _showingAlert = true;
            _ = dialogs.ShowAlertAsync(storageAlert, host.XamlRoot, () =>
            {
                _showingAlert = false;
                StorageNotice.Shared.Dismiss();
                Drain();
            });
            return;
        }

        if (UpdateManager.Shared.Alert is { } updateAlert)
        {
            _showingAlert = true;
            UpdateManager.Shared.Alert = null;
            _ = dialogs.ShowAlertAsync(updateAlert, host.XamlRoot, () =>
            {
                _showingAlert = false;
                Drain();
            });
            return;
        }

        if (!_showingUpdateDialog && UpdateManager.Shared.Presented is { } availableUpdate)
        {
            _showingUpdateDialog = true;
            _ = ShowUpdateDialogAsync(availableUpdate);
        }
    }

    private async Task ShowUpdateDialogAsync(AvailableUpdate update)
    {
        try
        {
            await dialogs.ShowAsync(new UpdateDialog(update), host.XamlRoot);
        }
        finally
        {
            if (ReferenceEquals(UpdateManager.Shared.Presented, update))
            {
                UpdateManager.Shared.Presented = null;
            }
            _showingUpdateDialog = false;
            Drain();
        }
    }
}

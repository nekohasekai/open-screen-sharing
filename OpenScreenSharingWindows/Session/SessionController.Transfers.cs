using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private sealed record PendingDownload(
        string Folder,
        TaskCompletionSource<string> Completion,
        CancellationTokenRegistration Cancellation);

    private sealed record FileTransfer(string Name, string? TemporaryPath = null, PendingDownload? Download = null);

    private readonly Dictionary<long, FileTransfer> _transfers = [];

    public bool CanTransferFiles => _capabilities.HasFlag(SessionCapabilities.FileTransfer) && _phase is SessionPhase.ConnectedPhase;

    private void UploadFile(string localPath, string remoteFolder, bool temporary)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(localPath));
        if (_session is not { } session)
        {
            if (temporary)
            {
                AppDirectory.DeleteQuietly(localPath);
            }
            CurrentAlert = new AlertState(L.Tr("File Transfer Failed"), L.Tr("Not connected."));
            return;
        }
        try
        {
            _transfers[session.UploadFile(localPath, remoteFolder)] = new FileTransfer(name, temporary ? localPath : null);
        }
        catch (Exception ex)
        {
            if (temporary)
            {
                AppDirectory.DeleteQuietly(localPath);
            }
            CurrentAlert = AlertState.Failure(L.Tr("File Transfer Failed"), name, ex);
        }
    }

    public Task<string> DownloadFile(RemoteDragItem item, string localFolder, CancellationToken cancellation)
    {
        if (cancellation.IsCancellationRequested)
        {
            return Task.FromCanceled<string>(cancellation);
        }
        if (_session is not { } session)
        {
            CurrentAlert = new AlertState(L.Tr("File Transfer Failed"), L.Tr("Not connected."));
            return Task.FromException<string>(new InvalidOperationException(L.Tr("Not connected.")));
        }
        long id;
        try
        {
            Directory.CreateDirectory(localFolder);
            id = session.DownloadFile(item.Path, localFolder);
        }
        catch (Exception ex)
        {
            CurrentAlert = AlertState.Failure(L.Tr("File Transfer Failed"), item.Name, ex);
            return Task.FromException<string>(ex);
        }
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _transfers[id] = new FileTransfer(
            item.Name,
            Download: new PendingDownload(localFolder, completion, cancellation.Register(() => session.CancelTransfer(id))));
        return completion.Task;
    }

    internal void HandleTransferFinished(long id, string? name, FileTransferError? error)
    {
        if (!_transfers.Remove(id, out var transfer))
        {
            return;
        }
        Settle(transfer, name, error);
        if (error is { Kind: not FileTransferErrorKind.Cancelled })
        {
            CurrentAlert = AlertState.Failure(L.Tr("File Transfer Failed"), string.IsNullOrEmpty(name) ? transfer.Name : name, error);
        }
    }

    private void AbandonTransfers()
    {
        var abandoned = _transfers.Values.ToArray();
        _transfers.Clear();
        var interruption = new FileTransferError(FileTransferErrorKind.Connection);
        foreach (var transfer in abandoned)
        {
            Settle(transfer, null, interruption);
        }
        if (_isClosing || abandoned.Length == 0)
        {
            return;
        }
        var message = abandoned.Length == 1
            ? L.Tr("The connection was interrupted before “{0}” finished.", abandoned[0].Name)
            : L.Tr("The connection was interrupted before these files finished:") + "\n" +
              string.Join('\n', abandoned.Select(transfer => transfer.Name));
        CurrentAlert = new AlertState(L.Tr("File Transfer Failed"), message);
    }

    private static void Settle(FileTransfer transfer, string? name, FileTransferError? error)
    {
        if (transfer.TemporaryPath is { } path)
        {
            AppDirectory.DeleteQuietly(path);
        }
        if (transfer.Download is not { } download)
        {
            return;
        }
        download.Cancellation.Dispose();
        if (error is { Kind: FileTransferErrorKind.Cancelled })
        {
            download.Completion.TrySetCanceled();
        }
        else if (error is not null)
        {
            download.Completion.TrySetException(error);
        }
        else if (!string.IsNullOrEmpty(name))
        {
            download.Completion.TrySetResult(Path.Combine(download.Folder, name));
        }
        else
        {
            download.Completion.TrySetException(new FileNotFoundException());
        }
    }
}

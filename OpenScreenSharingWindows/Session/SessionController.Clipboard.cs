using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private bool _clipboardSharing = true;
    private ClipboardContent? _lastRemoteClipboard;
    private uint _syncedClipboardChangeCount = ClipboardAccess.ChangeCount;
    private bool _reportedClipboardNotRestored;
    private bool _readingClipboard;
    private int _writingClipboard;

    public bool ClipboardSharing => _clipboardSharing;

    internal void HandleClipboardReceived(ClipboardContent content)
    {
        if (Equals(content, _lastRemoteClipboard))
        {
            return;
        }
        _lastRemoteClipboard = content;
        if (content.IsEmpty)
        {
            return;
        }
        _ = Write();

        async Task Write()
        {
            _writingClipboard++;
            try
            {
                if (await ClipboardAccess.WriteAsync(content, _screen?.WindowHandle ?? 0) is { } written)
                {
                    _syncedClipboardChangeCount = written;
                }
            }
            finally
            {
                _writingClipboard--;
            }
        }
    }

    public void SetClipboardSharing(bool enabled)
    {
        _clipboardSharing = enabled;
        Notify(nameof(ClipboardSharing));
        RememberState();
        if (!SendChangedClipboard(_ => _session?.SetClipboardSharing(_clipboardSharing)))
        {
            _session?.SetClipboardSharing(enabled);
        }
    }

    public void SendClipboardToRemote()
    {
        _ = Send();

        async Task Send()
        {
            var (content, changeCount) = await ClipboardAccess.ReadAsync();
            if (!content.IsEmpty)
            {
                SendClipboard(content, changeCount);
            }
        }
    }

    public bool SendChangedClipboard(Action<bool>? completion = null)
    {
        var changeCount = ClipboardAccess.ChangeCount;
        if (!_clipboardSharing ||
            _phase is not SessionPhase.ConnectedPhase ||
            !_capabilities.HasFlag(SessionCapabilities.Clipboard) ||
            _readingClipboard ||
            _writingClipboard > 0 ||
            changeCount == _syncedClipboardChangeCount ||
            ClipboardAccess.IsOwnChange(changeCount))
        {
            return false;
        }
        _ = Send();
        return true;

        async Task Send()
        {
            _readingClipboard = true;
            (ClipboardContent Content, uint ChangeCount) read;
            try
            {
                read = await ClipboardAccess.ReadAsync();
            }
            finally
            {
                _readingClipboard = false;
            }
            if (read.ChangeCount == 0)
            {
                completion?.Invoke(false);
                return;
            }
            if (read.Content.IsEmpty || ClipboardAccess.IsOwnChange(read.ChangeCount))
            {
                _syncedClipboardChangeCount = read.ChangeCount;
                completion?.Invoke(false);
                return;
            }
            completion?.Invoke(_phase is SessionPhase.ConnectedPhase && SendClipboard(read.Content, read.ChangeCount));
        }
    }

    private bool SendClipboard(ClipboardContent content, uint changeCount)
    {
        if (_session is not { } session)
        {
            CurrentAlert = new AlertState(L.Tr("Clipboard Sync Failed"), L.Tr("Not connected."));
            return false;
        }
        try
        {
            session.SendClipboard(content);
            _syncedClipboardChangeCount = changeCount;
            _lastRemoteClipboard = content;
            return true;
        }
        catch (Exception ex)
        {
            CurrentAlert = AlertState.Failure(L.Tr("Clipboard Sync Failed"), ex);
            return false;
        }
    }

    public void GetClipboardFromRemote()
    {
        _lastRemoteClipboard = null;
        if (_session is not { } session)
        {
            CurrentAlert = new AlertState(L.Tr("Clipboard Sync Failed"), L.Tr("Not connected."));
            return;
        }
        try
        {
            session.RequestClipboard();
        }
        catch (Exception ex)
        {
            CurrentAlert = AlertState.Failure(L.Tr("Clipboard Sync Failed"), ex);
        }
    }
}

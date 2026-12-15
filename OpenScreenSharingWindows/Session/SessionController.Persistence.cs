using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private DeviceInfo? _device;

    private void RestoreMemory(SessionMemory memory)
    {
        _quality = memory.Quality;
        _mode = memory.Observes ? SessionMode.Observe : SessionMode.Control;
        _clipboardSharing = memory.SharesClipboard;
        _resolutionScale = memory.ResolutionScale;
        _chosenDisplay = memory.Display;
        _hdrPreference = memory.UsesHdr;
        _receivesAudio = memory.ReceivesAudio;
        _sendsAudio = memory.SendsAudio;
        _windowSize = memory.WindowSize;
        _isPointerLockOn = memory.LocksPointer;
        _isNativeTouchOn = memory.UsesNativeTouch;
        Notify("");
    }

    private SessionMemory CurrentMemory =>
        new(
            Quality: _quality,
            Observes: _mode == SessionMode.Observe,
            SharesClipboard: _clipboardSharing,
            ResolutionScale: _resolutionScale,
            Display: _chosenDisplay,
            UsesHdr: _hdrPreference,
            ReceivesAudio: _receivesAudio,
            SendsAudio: _sendsAudio,
            WindowSize: _windowSize,
            LocksPointer: _isPointerLockOn,
            UsesNativeTouch: _isNativeTouchOn);

    private void RememberState() => SaveToStore(store => store.Remember(CurrentMemory, _computerId));

    private async void CaptureThumbnail()
    {
        if (_phase is not SessionPhase.Connected)
        {
            return;
        }
        var id = _computerId;
        byte[]? thumbnail;
        try
        {
            thumbnail = await ScreenThumbnail.CaptureAsync(Pipeline, _screen?.Renderer);
        }
        catch
        {
            return;
        }
        if (thumbnail is { Length: > 0 })
        {
            SaveToStore(store => store.SetThumbnail(thumbnail, id));
        }
    }

    private void RecordConnection()
    {
        if (_credentials is null)
        {
            return;
        }
        SaveToStore(store =>
        {
            _computerId = store.Record(new ConnectionRecord(
                ComputerId: _computerId,
                Name: Route.Name,
                Address: _activeAddress,
                Username: (_credentials as SessionCredentials.Account)?.Username ?? "",
                Password: _passwordUpdate,
                RemoteProtocol: Route.RemoteProtocol,
                UsesHighPerformance: _usesHighPerformance,
                Memory: CurrentMemory,
                Device: _device));
            _passwordUpdate = PasswordUpdate.Keep;
        });
        SessionActivity.Update(this);
        SaveKeyboardSources();
    }

    private void SaveToStore(Action<ComputerStore> action)
    {
        try
        {
            action(_store);
        }
        catch (Exception ex)
        {
            Alert = AlertState.Failure(L.Tr("Save Failed"), ex);
        }
    }

    internal void HandleDeviceInfo(DeviceInfo device)
    {
        _device = device;
        SaveToStore(store => store.SetDevice(device, _computerId));
    }
}

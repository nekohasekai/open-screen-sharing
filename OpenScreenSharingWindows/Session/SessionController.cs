using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.SessionUI;
using Vortice.Direct3D11;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController : INotifyPropertyChanged
{
    private readonly ComputerStore _store = ComputerStore.Shared;

    private SessionPhase _phase = new SessionPhase.Idle();
    private SessionMode _mode = SessionMode.Control;
    private SessionCapabilities _capabilities = SessionCapabilities.None;
    private SessionInfo _info;
    private bool _isFullScreen;
    private Guid _computerId;
    private AlertState? _alert;
    private bool _isClosing;
    private RemoteScreenControl? _screen;
    private ID3D11Device? _d3d11Device;
    private LibsharingSession? _session;
    private SessionEventSink? _sink;

    public event PropertyChangedEventHandler? PropertyChanged;

    public SessionController(SessionRoute route)
    {
        Route = route;
        _activeAddress = route.Address;
        Title = route.Name;
        _info = new SessionInfo(route.RemoteProtocol, route.KnownPlatform);
        _computerId = route.ComputerId;
        _server = route.Server;
        _device = route.Model is { Length: > 0 } model ? new DeviceInfo(model) : null;
        _usesHighPerformance = route.RemoteProtocol == RemoteProtocol.Vnc && route.UsesHighPerformance;
        _windowSize = _store.Stored(route.ComputerId)?.Memory.WindowSize;

        _virtualDisplayRequests.OnIdle = VirtualDisplayDidSettle;
        Pipeline.SetShownHandler(() =>
        {
            UiDispatcher.Post(() =>
            {
                var shown = Pipeline.CurrentPicture;
                HandleShownPicture(shown.Picture, shown.Width, shown.Height);
            });
        });
    }

    public SessionRoute Route { get; }
    public string Title { get; }
    public DisplayPipeline Pipeline { get; } = new();
    public DebugInfoMonitor DebugInfo { get; } = new();
    public Action OnClose { get; set; } = static () => { };

    public Guid ComputerId => _computerId;

    public SessionPhase Phase
    {
        get => _phase;
        private set
        {
            if (Equals(_phase, value))
            {
                return;
            }
            _phase = value;
            SessionActivity.Update(this);
            Notify(nameof(Phase));
            Notify(nameof(IsControlling));
            Notify(nameof(CanTransferFiles));
        }
    }

    public SessionMode Mode
    {
        get => _mode;
        private set
        {
            if (_mode == value)
            {
                return;
            }
            _mode = value;
            Notify(nameof(Mode));
            Notify(nameof(IsControlling));
            Notify(nameof(CanLockPointer));
        }
    }

    public SessionCapabilities Capabilities => _capabilities;
    public SessionInfo Info => _info;
    public bool IsClosing => _isClosing;

    public bool IsFullScreen
    {
        get => _isFullScreen;
        set
        {
            if (_isFullScreen == value)
            {
                return;
            }
            _isFullScreen = value;
            Notify(nameof(IsFullScreen));
        }
    }

    public AlertState? Alert
    {
        get => _alert;
        set
        {
            if (ReferenceEquals(_alert, value))
            {
                return;
            }
            _alert = value;
            Notify(nameof(Alert));
        }
    }

    public bool IsControlling => _mode == SessionMode.Control && _phase is SessionPhase.Connected;
    public MappingTarget MappingTarget => _info.Platform == RemotePlatform.Pc ? MappingTarget.Pc : MappingTarget.Apple;

    public void AttachScreen(RemoteScreenControl? screen) => _screen = screen;

    public void SetD3D11Device(ID3D11Device device)
    {
        _d3d11Device = device;
        _sink?.SetD3D11Device(device);
    }

    public void WindowDeactivated()
    {
        ReleaseAllKeys();
        StopScrollMomentum();
    }

    public void WindowActivated()
    {
        SyncCapsLockFromSystem();
        SendChangedClipboard();
        SyncLocalInputMethod(force: false);
    }

    internal void HandleModeChanged(SessionMode mode)
    {
        if (mode == SessionMode.Observe)
        {
            ReleaseAllKeys();
        }
        Mode = mode;
        UpdateAssistCursor();
    }

    internal void HandleCapabilitiesChanged(SessionCapabilities capabilities)
    {
        var gained = capabilities & ~_capabilities;
        _capabilities = capabilities;
        Notify(nameof(Capabilities));
        Notify(nameof(CanTransferFiles));
        Notify(nameof(CanUseHdr));
        Notify(nameof(PictureMatchesWindow));
        Notify(nameof(TouchesNatively));

        if (_mode == SessionMode.Observe && !capabilities.HasFlag(SessionCapabilities.Observe))
        {
            Mode = SessionMode.Control;
        }
        if (gained.HasFlag(SessionCapabilities.VirtualDisplay) && _phase is SessionPhase.Connected)
        {
            RequestVirtualDisplay();
        }
    }

    internal void HandleInfoChanged(SessionInfo info)
    {
        if (info.Platform != _info.Platform)
        {
            ReleaseAllKeys();
        }
        _info = info;
        Notify(nameof(Info));
        Notify(nameof(MappingTarget));
    }

    internal void HandleSessionEvent(SessionEvent sessionEvent)
    {
        switch (sessionEvent)
        {
            case SessionEvent.Bell:
                _ = Win32.MessageBeep(Win32.MbOk);
                break;
            case SessionEvent.PointerVisible pointer:
                _remotePointerVisible = pointer.Visible;
                Pipeline.SetCursorPosition(_pointerPosition, pointer.Visible);
                Notify(nameof(RemotePointerVisible));
                break;
            case SessionEvent.ClipboardUnreadable unreadable:
                Alert = AlertState.Failure(L.Tr("Clipboard Sync Failed"), unreadable.Message);
                break;
            case SessionEvent.ClipboardNotRestored notRestored:
                if (!_reportedClipboardNotRestored)
                {
                    _reportedClipboardNotRestored = true;
                    Alert = AlertState.Failure(L.Tr("Clipboard Sync Failed"), notRestored.Message);
                }
                break;
        }
    }

    public void AnswerSessionChoice(SessionChoice choice)
    {
        if (_phase is not SessionPhase.ChoosingSession choosing)
        {
            return;
        }
        Phase = choice == SessionChoice.Cancel ? new SessionPhase.Disconnected() : new SessionPhase.Authenticating();
        _session?.AnswerSessionChoice(choosing.Prompt, choice);
    }

    public void SetMode(SessionMode newMode)
    {
        if (newMode == _mode)
        {
            return;
        }
        if (newMode == SessionMode.Observe)
        {
            ReleaseAllKeys();
        }
        Mode = newMode;
        _session?.SetMode(newMode);
        UpdateAssistCursor();
        RememberState();
    }

    public void SampleDebugInfo()
    {
        DebugInfo.Sample(_phase is SessionPhase.Connected ? _session?.Statistics() : null);
    }

    private void Notify(string propertyName) =>
        UiDispatcher.Run(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName)));
}

internal static class SessionActivity
{
    private static readonly HashSet<SessionController> Open = [];
    private static bool _preventsSleep;

    public static void Update(SessionController controller)
    {
        if (controller.Phase.IsTerminal)
        {
            Open.Remove(controller);
        }
        else
        {
            Open.Add(controller);
        }
        JumpListManager.SetOpenComputers(Open.Select(open => open.ComputerId).ToArray());
        var preventsSleep = Open.Any(open => open.Phase.IsActive);
        if (preventsSleep != _preventsSleep)
        {
            _preventsSleep = preventsSleep;
            _ = Win32.SetThreadExecutionState(preventsSleep
                ? Win32.EsContinuous | Win32.EsSystemRequired | Win32.EsDisplayRequired
                : Win32.EsContinuous);
        }
    }
}

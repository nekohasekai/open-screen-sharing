using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.SessionUI;
using Vortice.Direct3D11;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController : INotifyPropertyChanged
{
    private const uint EsContinuous = 0x80000000u;
    private const uint EsSystemRequired = 0x00000001u;
    private const uint EsDisplayRequired = 0x00000002u;

    private static readonly HashSet<SessionController> Open = [];
    private static bool _preventsSleep;

    private readonly ComputerStore _store = ComputerStore.Shared;

    private SessionPhase _phase = SessionPhase.Idle;
    private SessionMode _mode = SessionMode.Control;
    private SessionCapabilities _capabilities = SessionCapabilities.None;
    private SessionInfo _info;
    private bool _isFullScreen;
    private Guid _computerId;
    private AlertState? _alert;
    private bool _isClosing;
    private RemoteScreenControl? _screen;
    private LibsharingSession? _session;
    private SessionEventSink? _sink;

    public event PropertyChangedEventHandler? PropertyChanged;

    public SessionController(SessionRoute route)
    {
        Route = route;
        _activeAddress = route.Address;
        Title = route.Name;
        _info = new SessionInfo(route.RemoteProtocol, route.KnownPlatform);
        _computerId = route.ComputerID;
        _server = route.Server;
        _device = route.Model is { Length: > 0 } model ? new DeviceInfo(model) : null;
        _usesHighPerformance = route.RemoteProtocol == RemoteProtocol.Vnc && route.UsesHighPerformance;
        _windowSize = _store.Stored(route.ComputerID)?.Memory.WindowSize;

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

    public Guid ComputerID => _computerId;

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
            UpdateOpenSessions();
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
            if (_screen?.WindowHandle is { } hwnd and not 0)
            {
                WinKeyHook.SetFullScreen(hwnd, value);
            }
            Notify(nameof(IsFullScreen));
        }
    }

    public AlertState? CurrentAlert
    {
        get => _alert;
        set
        {
            if (ReferenceEquals(_alert, value))
            {
                return;
            }
            _alert = value;
            Notify(nameof(CurrentAlert));
        }
    }

    public bool IsControlling => _mode.Controls() && _phase is SessionPhase.ConnectedPhase;
    public MappingTarget MappingTarget => _info.Platform == RemotePlatform.Pc ? MappingTarget.Pc : MappingTarget.Apple;

    public void AttachScreen(RemoteScreenControl? screen)
    {
        if (_screen?.WindowHandle is { } previousHwnd and not 0)
        {
            WinKeyHook.SetFullScreen(previousHwnd, false);
        }
        _screen = screen;
        if (_screen?.WindowHandle is { } nextHwnd and not 0)
        {
            WinKeyHook.SetFullScreen(nextHwnd, _isFullScreen);
        }
        _sink?.SetD3D11Device(screen?.Renderer?.Device);
    }

    public void NotifyD3D11DeviceReady(ID3D11Device? device) => _sink?.SetD3D11Device(device);

    private void UpdateOpenSessions()
    {
        if (_phase.IsTerminal)
        {
            Open.Remove(this);
        }
        else
        {
            Open.Add(this);
        }
        JumpListManager.SetOpenComputers(Open.Select(controller => controller._computerId).ToArray());
        var preventsSleep = Open.Any(controller => controller._phase.IsActive);
        if (preventsSleep != _preventsSleep)
        {
            _preventsSleep = preventsSleep;
            _ = Win32.SetThreadExecutionState(preventsSleep
                ? EsContinuous | EsSystemRequired | EsDisplayRequired
                : EsContinuous);
        }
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
        if (gained.HasFlag(SessionCapabilities.VirtualDisplay) && _phase is SessionPhase.ConnectedPhase)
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
            case SessionEvent.BellEvent:
                _ = Win32.MessageBeep(Win32.MbOk);
                break;
            case SessionEvent.PointerVisibleEvent ptr:
                _remotePointerVisible = ptr.Visible;
                Pipeline.SetCursorPosition(_pointerPosition, ptr.Visible);
                Notify(nameof(RemotePointerVisible));
                break;
            case SessionEvent.ClipboardUnreadableEvent unrd:
                CurrentAlert = AlertState.Failure(L.Tr("Clipboard Sync Failed"), unrd.Message);
                break;
            case SessionEvent.ClipboardNotRestoredEvent nrest:
                if (!_reportedClipboardNotRestored)
                {
                    _reportedClipboardNotRestored = true;
                    CurrentAlert = AlertState.Failure(L.Tr("Clipboard Sync Failed"), nrest.Message);
                }
                break;
        }
    }

    public void AnswerSessionChoice(SessionChoice choice)
    {
        if (_phase is not SessionPhase.ChoosingSessionPhase choosing)
        {
            return;
        }
        Phase = choice == SessionChoice.Cancel ? SessionPhase.Disconnected : SessionPhase.Authenticating;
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
        DebugInfo.Sample(_phase is SessionPhase.ConnectedPhase ? _session?.Statistics() : null);
    }

    private void Notify(string propertyName) =>
        UiDispatcher.Run(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName)));
}

using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed partial class SessionController
{
    private const int ReconnectLimit = 6;

    private SessionCredentials? _credentials;
    private bool _keepsAlive;
    private bool _screenVisible = true;
    private bool _localScreensAsleep;
    private bool _hasConnected;
    private MacCursorAssets? _cursorAssets;
    private bool _cursorAssetsAttempted;
    private int _reconnectAttempts;
    private CancellationTokenSource? _reconnectCts;

    public string? LoginName =>
        _credentials?.Username is { Length: > 0 } u ? u : null;

    public void Start()
    {
        if (_session is not null || _probeCts is not null)
        {
            return;
        }
        if (_phase is SessionPhase.FailedPhase { Failure.Kind: SessionFailureKind.DrawingFailed })
        {
            return;
        }

        var stored = _store.Stored(_computerId);
        if (stored is not null)
        {
            RestoreMemory(stored.Memory);
            _device ??= stored.Device;
            _usesHighPerformance = stored.UsesHighPerformance;
            _keyboardSources = stored.KeyboardSources.Select(s => new MacInputSource(s)).ToList();
            _trustedFingerprint = stored.TrustedFingerprint;
            Notify(nameof(UsesHighPerformance));
        }

        _networkConfiguration = stored?.NetworkConfiguration ?? new NetworkConfiguration();
        _username = Route.Username ?? stored?.Username ?? "";
        var savedPassword = stored is not null && stored.Username == _username ? stored.Password : null;
        _passwordUpdate = PasswordUpdate.Keep;
        _remembersPassword = savedPassword is not null;

        if (Route.Credentials is { } credentials)
        {
            ConnectWith(credentials);
        }
        else if (savedPassword is not null)
        {
            ConnectWith(string.IsNullOrEmpty(_username) && Route.RemoteProtocol == RemoteProtocol.Vnc
                ? SessionCredentials.VncPassword(savedPassword)
                : SessionCredentials.Account(_username, savedPassword));
        }
        else
        {
            AskForCredentials(_username);
        }
    }

    private void ConnectWith(SessionCredentials credentials, ComputerEndpoint? resolvedEndpoint = null)
    {
        _credentials = credentials;
        var keepsAlive = false;
        var disablesUdp = false;
        var endpoints = ConfiguredEndpoints();
        if (_store.Computer(_computerId) is { } computer)
        {
            keepsAlive = computer.KeepsAlive;
            disablesUdp = computer.DisablesUDP;
            _reversesScrolling = computer.ReversesScrolling;
        }

        if (resolvedEndpoint is not null)
        {
            OpenSession(resolvedEndpoint, credentials, keepsAlive, disablesUdp);
            return;
        }
        if (endpoints.Count <= 1)
        {
            OpenSession(endpoints[0], credentials, keepsAlive, disablesUdp);
            return;
        }

        _hasPicture = false;
        Notify(nameof(HasPicture));
        Pipeline.HoldPicture();
        if (_phase is not SessionPhase.ReconnectingPhase)
        {
            Phase = SessionPhase.Connecting;
        }

        var trusted = _allowsUnverifiedLogin ? "" : _trustedFingerprint;
        _ = ResolveAsync();

        async Task ResolveAsync()
        {
            switch (await ProbeAsync(token => ServerProber.ResolveRouteAsync(endpoints, Route.RemoteProtocol, trusted, cancellationToken: token)))
            {
                case ProbeResult<ResolvedRoute>.Success ok:
                    _server = ok.Value.Authentication;
                    OpenSession(ok.Value.Endpoint, credentials, keepsAlive, disablesUdp);
                    break;
                case ProbeResult<ResolvedRoute>.Failure err:
                    HandlePhaseChanged(SessionPhase.Failed(err.Error));
                    break;
            }
        }
    }

    private void OpenSession(
        ComputerEndpoint endpoint,
        SessionCredentials credentials,
        bool keepsAlive,
        bool disablesUdp)
    {
        _activeAddress = endpoint.Address;
        _networkConfiguration = endpoint.NetworkConfiguration;
        _hdrEnabled = _hdrPreference && SupportsHdr;
        Notify(nameof(HdrEnabled));
        Notify(nameof(SupportsHdr));
        Notify(nameof(CanUseHdr));

        _highPerformanceStartPending = _usesHighPerformance;
        _hasPicture = false;
        Notify(nameof(HasPicture));
        Pipeline.SetExpectsVideo(_usesHighPerformance);
        Pipeline.SetSchedulesPresentation(_networkConfiguration.SchedulesPresentation);

        var clientName = Route.RemoteProtocol == RemoteProtocol.Rdp || string.IsNullOrEmpty(credentials.Username)
            ? Environment.MachineName
            : credentials.Username;

        var configuration = new SessionConfiguration(
            Address: _activeAddress,
            RemoteProtocol: Route.RemoteProtocol,
            Platform: Route.KnownPlatform,
            TrustedFingerprint: _trustedFingerprint,
            AllowsUnverifiedLogin: _allowsUnverifiedLogin,
            KeyboardLayout: LocalKeyboard.LayoutId,
            ClientName: clientName,
            Credentials: credentials,
            Quality: _quality,
            StartsInObserveMode: _mode == SessionMode.Observe,
            SharesClipboard: _clipboardSharing,
            ReceivesAudio: _receivesAudio,
            SendsAudio: _sendsAudio,
            UpdateRate: _screenRefreshRate,
            AwaitsVirtualDisplay: WantsVirtualDisplay,
            DisplaySupportsHdr: _displaySupportsHdr,
            NetworkConfiguration: _networkConfiguration,
            KeepsAlive: keepsAlive,
            DisablesUDP: disablesUdp,
            CacheName: _computerId.ToString("D").ToUpperInvariant());

        var sink = new SessionEventSink(this, _screen?.Renderer?.Device);
        var session = new LibsharingSession(configuration, sink);
        sink.Session = session;

        _keepsAlive = keepsAlive;
        _session = session;
        _sink = sink;
        session.SetVisible(_screenVisible);
        UpdateRemoteWakefulness();

        var sessionRef = new WeakReference<LibsharingSession>(session);
        _virtualDisplayRequests.Reset(
            widthMultiple: session.DisplayWidthMultiple,
            sizedByConnection: Route.RemoteProtocol == RemoteProtocol.Rdp,
            sender: mode =>
            {
                if (sessionRef.TryGetTarget(out var target))
                {
                    target.SetVirtualDisplay(mode, VirtualDisplayMode.LargestSide(_screenSize, _displayScale));
                }
            });

        _restoresDisplay = _chosenDisplay is not null;
        SetAwaitsResolutionChange(false);
        Pipeline.HoldPicture();
        if (_phase is not SessionPhase.ReconnectingPhase)
        {
            Phase = SessionPhase.Connecting;
        }

        // ScreenSharing configures virtual displays before SetEncodings (ScreenSharing 776.27, macOS 27.0.1 26A434,
        // UUID EC0B2C20-F816-3FCE-822D-F9403C09EB50, -[SSSession stConfigureSession] 0x1cc060514..0x1cc060590).
        if (_hdrEnabled)
        {
            session.SetHdr(true);
        }
        SetAwaitsVirtualDisplay(WantsVirtualDisplay);
        _virtualDisplayRequests.Open();
        RequestVirtualDisplay();
        if (_usesHighPerformance)
        {
            session.StartHighPerformanceWithConnection();
        }
        session.Connect();
    }

    public void Abort()
    {
        if (_isClosing)
        {
            return;
        }
        ReleaseAllKeys();
        _isClosing = true;
        Teardown();
        Pipeline.Dispose();
        Phase = SessionPhase.Disconnected;
    }

    public void Close()
    {
        if (_isClosing)
        {
            return;
        }
        ReleaseAllKeys();
        _session?.Stop();
        Abort();
        OnClose();
    }

    public void Retry()
    {
        Teardown();
        _reconnectAttempts = 0;
        if (_phase is SessionPhase.FailedPhase { Failure: { Kind: SessionFailureKind.AuthenticationFailed } authFailure })
        {
            AskForCredentials(LoginName ?? _username, authFailure);
            return;
        }
        if (_credentials is { } creds)
        {
            ConnectWith(creds);
        }
        else
        {
            Start();
        }
    }

    private void Teardown()
    {
        CaptureThumbnail();
        _assistCursorShown = false;
        _isScrollGliding = false;
        Cancel(ref _reconnectCts);
        Cancel(ref _probeCts);
        _keyboardSourceRequest = null;
        _queuedKeyboardSource = null;
        _keyboardSource = null;
        _previousKeyboardSource = null;
        _secureInput = false;
        _microphoneFormat = null;
        UpdateMicrophone();
        _sink?.Detach();
        SetAwaitsResolutionChange(false);
        Pipeline.HoldPicture();
        _session?.Abort();
        _session = null;
        _sink = null;
        _virtualDisplayRequests.Reset(sender: null);
        SetAwaitsVirtualDisplay(false);
        _holdsPointer = false;
        _remoteDragActive = false;
        _pointerButtons = PointerButtons.None;
        _nativeTouchIds.Clear();
        _remotePointerVisible = true;
        Pipeline.SetCursorPosition(_pointerPosition, visible: true);
        _dragId = null;
        CurrentDropTarget = null;
        _remoteDragOffer = null;
        DiscardPendingDrops();
        AbandonTransfers();
    }

    private static void Cancel(ref CancellationTokenSource? cts)
    {
        cts?.Cancel();
        cts?.Dispose();
        cts = null;
    }

    private async Task<ProbeResult<T>?> ProbeAsync<T>(Func<CancellationToken, Task<ProbeResult<T>>> probe)
    {
        Cancel(ref _probeCts);
        var cts = new CancellationTokenSource();
        _probeCts = cts;
        var result = await probe(cts.Token);
        if (_probeCts != cts)
        {
            return null;
        }
        _probeCts = null;
        cts.Dispose();
        return result;
    }

    public void SetScreenVisible(bool visible)
    {
        if (_screenVisible == visible)
        {
            return;
        }
        _screenVisible = visible;
        _session?.SetVisible(visible);
        UpdateRemoteWakefulness();
    }

    public void SetLocalScreensAsleep(bool asleep)
    {
        if (_localScreensAsleep == asleep)
        {
            return;
        }
        _localScreensAsleep = asleep;
        UpdateRemoteWakefulness();
    }

    private void UpdateRemoteWakefulness()
    {
        _session?.SetKeepsAwake(_keepsAlive || (_screenVisible && !_localScreensAsleep));
    }

    private void ReconnectNow()
    {
        if (_credentials is not { } creds)
        {
            return;
        }
        ReleaseAllKeys();
        Teardown();
        _reconnectAttempts = 0;
        Phase = SessionPhase.Reconnecting(1);
        ConnectWith(creds);
    }

    internal void HandlePhaseChanged(SessionPhase newPhase)
    {
        var reconnecting = _phase is SessionPhase.ReconnectingPhase;
        if (reconnecting && newPhase is SessionPhase.ConnectingPhase or SessionPhase.AuthenticatingPhase)
        {
            return;
        }

        if (newPhase is SessionPhase.FailedPhase { Failure: var failure })
        {
            var unreachable = failure.Kind is SessionFailureKind.Unreachable or SessionFailureKind.HostNotFound;
            var retryable = failure.Kind == SessionFailureKind.ConnectionLost || (reconnecting && unreachable);
            if (retryable && _hasConnected && _reconnectAttempts < ReconnectLimit && _credentials is { } creds)
            {
                _reconnectAttempts++;
                var attempt = _reconnectAttempts;
                ReleaseAllKeys();
                Teardown();
                Phase = SessionPhase.Reconnecting(attempt);

                var cts = new CancellationTokenSource();
                _reconnectCts = cts;
                var delaySeconds = Math.Min(1 << (attempt - 1), 8);

                _ = ReconnectAfterDelayAsync();

                async Task ReconnectAfterDelayAsync()
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    if (_reconnectCts != cts || _phase is not SessionPhase.ReconnectingPhase)
                    {
                        return;
                    }
                    ConnectWith(creds);
                    Phase = SessionPhase.Reconnecting(attempt);
                }
                return;
            }
            if (failure.Kind == SessionFailureKind.AuthenticationFailed &&
                _credentials is SessionCredentials.AccountCredentials or SessionCredentials.VncPasswordCredentials)
            {
                ReleaseAllKeys();
                Teardown();
                _reconnectAttempts = 0;
                AskForCredentials(LoginName ?? _username, failure);
                return;
            }
            if (reconnecting && unreachable)
            {
                newPhase = SessionPhase.Failed(new SessionFailure(SessionFailureKind.ConnectionLost, failure.Message));
            }
        }

        if (newPhase is SessionPhase.ConnectedPhase && PrepareCursorAssets(blocksConnection: true))
        {
            return;
        }

        Phase = newPhase;
        switch (newPhase)
        {
            case SessionPhase.ConnectedPhase:
                _reconnectAttempts = 0;
                if (!_hasConnected || _passwordUpdate.IsPending)
                {
                    _hasConnected = true;
                    RecordConnection();
                }
                if (!string.IsNullOrEmpty(_info.Fingerprint) && _info.Fingerprint != _trustedFingerprint)
                {
                    SaveToStore(store => store.SetTrustedFingerprint(_info.Fingerprint, _computerId));
                    _trustedFingerprint = _info.Fingerprint;
                }
                Pipeline.SetExpectsVideo(_usesHighPerformance);
                var sendsClipboard = SendChangedClipboard(sent =>
                {
                    if (!sent)
                    {
                        _session?.SetClipboardSharing(_clipboardSharing);
                    }
                });
                if (!sendsClipboard)
                {
                    _session?.SetClipboardSharing(_clipboardSharing);
                }
                if (_hdrEnabled)
                {
                    _session?.SetHdr(true);
                }
                var offersVirtualDisplay = _capabilities.HasFlag(SessionCapabilities.VirtualDisplay);
                _virtualDisplayRequests.ConnectionDidOpen(offersVirtualDisplay);
                if (!offersVirtualDisplay)
                {
                    SetAwaitsVirtualDisplay(false);
                }
                RequestVirtualDisplay();
                StartHighPerformanceIfDisplayReady();
                SyncCapsLockFromSystem();
                break;

            case SessionPhase.FailedPhase:
            case SessionPhase.DisconnectedPhase:
                ReleaseAllKeys();
                break;
        }
    }

    private bool PrepareCursorAssets(bool blocksConnection)
    {
        if (AppSettings.Shared.CursorStyle is not CursorStyle.RemoteCursor ||
            _info.Dialect != ServerDialect.Apple ||
            _session is not { } session)
        {
            return false;
        }
        if (_cursorAssets is not null)
        {
            session.SetCursorAssets(_cursorAssets);
            return false;
        }
        if (_cursorAssetsAttempted || !_capabilities.HasFlag(SessionCapabilities.FileTransfer) || !_mode.Controls())
        {
            return false;
        }
        _cursorAssetsAttempted = true;
        if (blocksConnection)
        {
            Phase = SessionPhase.PreparingCursors;
        }

        _ = PrepareCursorAssetsAsync();

        async Task PrepareCursorAssetsAsync()
        {
            var assets = await Task.Run(() =>
            {
                try
                {
                    return new MacCursorAssets(session);
                }
                catch
                {
                    return null;
                }
            });
            CursorAssetsPrepared(session, assets);
        }
        return blocksConnection;
    }

    private void CursorAssetsPrepared(LibsharingSession session, MacCursorAssets? assets)
    {
        if (assets is null && !ReferenceEquals(_session, session))
        {
            _cursorAssetsAttempted = false;
        }
        _cursorAssets = assets;
        if (_phase is SessionPhase.PreparingCursorsPhase)
        {
            HandlePhaseChanged(SessionPhase.Connected);
        }
        else if (_phase is SessionPhase.ConnectedPhase)
        {
            _ = PrepareCursorAssets(blocksConnection: false);
        }
    }

    public void RefreshCursorStyle()
    {
        if (AppSettings.Shared.CursorStyle is CursorStyle.RemoteCursor)
        {
            if (_phase is SessionPhase.ConnectedPhase)
            {
                _ = PrepareCursorAssets(blocksConnection: false);
            }
        }
        else
        {
            _session?.SetCursorAssets(null);
        }
    }
}

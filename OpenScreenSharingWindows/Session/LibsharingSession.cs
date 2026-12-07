using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using Windows.Foundation;
using GoAudioFormat = Io.Nekohasekai.Libsharing.AudioFormat;
using GoAudioPacket = Io.Nekohasekai.Libsharing.AudioPacket;
using GoClipboard = Io.Nekohasekai.Libsharing.Clipboard;
using GoClipboardItem = Io.Nekohasekai.Libsharing.ClipboardItem;
using GoCursorImage = Io.Nekohasekai.Libsharing.CursorImage;
using GoDisplayList = Io.Nekohasekai.Libsharing.DisplayList;
using GoFileTransfer = Io.Nekohasekai.Libsharing.FileTransfer;
using GoFramebufferUpdate = Io.Nekohasekai.Libsharing.FramebufferUpdate;
using GoHighPerformanceOptions = Io.Nekohasekai.Libsharing.HighPerformanceOptions;
using GoLibsharing = Io.Nekohasekai.Libsharing.Libsharing;
using GoPrompt = Io.Nekohasekai.Libsharing.Prompt;
using GoRemoteDrag = Io.Nekohasekai.Libsharing.RemoteDrag;
using GoServerInfo = Io.Nekohasekai.Libsharing.ServerInfo;
using GoSession = Io.Nekohasekai.Libsharing.Session;
using GoSessionHandler = Io.Nekohasekai.Libsharing.ISessionHandler;
using GoTouchFrame = Io.Nekohasekai.Libsharing.TouchFrame;
using GoVideoAccessUnit = Io.Nekohasekai.Libsharing.VideoAccessUnit;
using GoVideoFormat = Io.Nekohasekai.Libsharing.VideoFormat;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed class LibsharingSession
{
    private readonly SessionConfiguration _configuration;
    private readonly SessionEventSink _sink;
    private readonly Handler _handler;
    private readonly Lock _gate = new();
    private readonly Dictionary<long, GoFileTransfer> _transfers = [];
    private volatile GoSession? _session;

    private bool _receivesAudio;
    private bool _displaySupportsHdr;
    private bool _highPerformanceRunning;
    private bool _restartingHighPerformance;
    private bool _supportsHighPerformance;

    internal LibsharingSession(SessionConfiguration configuration, SessionEventSink sink)
    {
        _configuration = configuration;
        _sink = sink;
        _receivesAudio = configuration.ReceivesAudio;
        _displaySupportsHdr = configuration.DisplaySupportsHdr;
        _handler = new Handler(this, sink, configuration)
        {
            ForwardsClipboard = configuration.SharesClipboard,
        };

        using var options = GoLibsharing.NewSessionOptions();
        options.Protocol = configuration.RemoteProtocol.GoValue();
        options.Platform = configuration.Platform.GoValue();
        options.TrustedFingerprint = configuration.TrustedFingerprint;
        options.AllowUnverifiedLogin = configuration.AllowsUnverifiedLogin;
        options.KeyboardLayout = configuration.KeyboardLayout;
        options.Audio = configuration.ReceivesAudio;
        options.Microphone = configuration.SendsAudio;
        options.Host = configuration.Address.Host;
        options.Port = configuration.Address.Port;
        options.Apply(configuration.Credentials, configuration.StartsInObserveMode);
        options.Quality = configuration.Quality.GoValue();
        options.Mode = (configuration.StartsInObserveMode ? SessionMode.Observe : SessionMode.Control).GoValue();
        options.SharedClipboard = configuration.SharesClipboard;
        options.ClientName = configuration.ClientName;
        options.DecoderMaxPixelRate = configuration.NetworkConfiguration.Chroma == ChromaSampling.Yuv444
            ? DecoderCapabilities.Current.FullChromaPixelRate
            : DecoderCapabilities.Current.MaximumPixelRate;
        options.UpdateRate = configuration.UpdateRate;
        options.AwaitVirtualDisplay = configuration.AwaitsVirtualDisplay;
        options.KeepAlive = configuration.KeepsAlive;
        options.DisableUDP = configuration.DisablesUDP;
        options.CacheName = configuration.CacheName;
        options.CacheDirectory = AppDirectory.Caches;

        try
        {
            _session = GoLibsharing.NewSession(options, _handler);
        }
        catch (Exception ex)
        {
            sink.PhaseChanged(SessionPhase.Failed(new SessionFailure(SessionFailureKind.Other, ex.Message)));
            return;
        }
        _handler.Session = new WeakReference<GoSession>(_session);
    }

    public int DisplayWidthMultiple
    {
        get
        {
            try
            {
                return _session is { } session ? Math.Max(1, session.DisplayWidthMultiple()) : 1;
            }
            catch
            {
                return 1;
            }
        }
    }

    private void Call(Action<GoSession> action)
    {
        if (_session is not { } session)
        {
            return;
        }
        try
        {
            action(session);
        }
        catch
        {
        }
    }

    private T Require<T>(Func<GoSession, T> action)
    {
        var session = _session ?? throw new InvalidOperationException(L.Tr("Not connected."));
        try
        {
            return action(session);
        }
        catch (ObjectDisposedException)
        {
            throw new InvalidOperationException(L.Tr("Not connected."));
        }
    }

    private void Require(Action<GoSession> action) =>
        Require(session =>
        {
            action(session);
            return true;
        });

    public void Connect()
    {
        if (_session is not { } session)
        {
            return;
        }
        try
        {
            session.Connect();
        }
        catch (Exception ex)
        {
            _sink.PhaseChanged(SessionPhase.Failed(new SessionFailure(SessionFailureKind.Unreachable, ex.Message)));
        }
    }

    public void Stop()
    {
        Call(static session => session.Disconnect());
        Release();
    }

    public void Abort()
    {
        Call(static session => session.Abort());
        Release();
    }

    private void Release()
    {
        var session = _session;
        _session = null;
        session?.Dispose();
    }

    public void AnswerSessionChoice(SessionChoicePrompt prompt, SessionChoice choice) =>
        Call(session => session.AnswerPrompt(prompt.Id, choice.GoValue()));

    public void SendPointer(int x, int y, PointerButtons buttons, int clickCount) =>
        Call(session => session.SendPointer(x, y, buttons.GoValue(), clickCount));

    public void SendScroll(int x, int y, double deltaX, double deltaY)
    {
        var pointsPerPixel = _handler.PointsPerPixel;
        Call(session => session.SendScroll(x, y, deltaX * pointsPerPixel, deltaY * pointsPerPixel));
    }

    public void SendScrollPhase(int x, int y, double deltaX, double deltaY, GesturePhase phase)
    {
        var pointsPerPixel = _handler.PointsPerPixel;
        Call(session => session.SendScrollPhase(x, y, deltaX * pointsPerPixel, deltaY * pointsPerPixel, phase.GoValue()));
    }

    public void StartScrollMomentum(int x, int y, double velocityX, double velocityY)
    {
        var pointsPerPixel = _handler.PointsPerPixel;
        Call(session => session.StartScrollMomentum(x, y, velocityX * pointsPerPixel, velocityY * pointsPerPixel));
    }

    public void StopScrollMomentum() => Call(static session => session.StopScrollMomentum());

    public void SendMagnify(int x, int y, double magnification, GesturePhase phase) =>
        Call(session => session.SendMagnify(x, y, magnification, phase.GoValue()));

    public void SendTouches(IReadOnlyList<RemoteTouch> touches) =>
        Call(session =>
        {
            using var frame = new GoTouchFrame();
            foreach (var touch in touches)
            {
                frame.Add(
                    touch.Id,
                    touch.Phase.GoValue(),
                    (int)Math.Floor(touch.Location.X),
                    (int)Math.Floor(touch.Location.Y));
            }
            session.SendTouches(frame);
        });

    public void SendKey(MacKey key, MacKeyboardType keyboardType, bool down) =>
        Call(session =>
        {
            if (key.KeyCode is { } keyCode)
            {
                session.SendKeyCode(keyCode, keyboardType.GoValue(), unchecked((int)key.Keysym), down);
            }
            else
            {
                session.SendKey(unchecked((int)key.Keysym), down);
            }
        });

    public void SendText(string text) => Require(session => session.SendText(text));

    public void PasteText(string text) => Require(session => session.PasteText(text));

    public void SelectKeyboardSource(string id) => Call(session => session.SelectKeyboardSource(id));

    public void SendSystemCommand(SystemCommand command) =>
        Call(session => session.SendSystemCommand(command.GoValue()));

    public void SetAssistCursor(int x, int y, bool pressed) =>
        Call(session => session.SetAssistCursor(x, y, pressed));

    public void HideAssistCursor() => Call(static session => session.HideAssistCursor());

    public void SetMode(SessionMode mode) => Call(session => session.SetMode(mode.GoValue()));

    public void SelectDisplay(DisplaySelection selection) =>
        Call(session => session.SelectDisplay(selection.GoValue()));

    public void SetQuality(SessionQuality quality) => Call(session => session.SetQuality(quality.GoValue()));

    public void SetVirtualDisplay(VirtualDisplayMode mode, int largestSide) =>
        Call(session => session.SetVirtualDisplay(mode.Width, mode.Height, mode.Density, largestSide, largestSide));

    public void SetVisible(bool visible) => Call(session => session.SetVisible(visible));

    public void SetKeepsAwake(bool enabled) => Call(session => session.SetKeepsAwake(enabled));

    public void SetHdr(bool enabled) => Call(session => session.SetHDR(enabled));

    public void SetUpdateRate(int rate) => Call(session => session.SetUpdateRate(rate));

    public void RequestKeyframe() => Call(static session => session.RequestKeyframe());

    public void SendMicrophoneAudio(byte[] data) => Call(session => session.SendMicrophoneAudio(data));

    public void SetCursorAssets(MacCursorAssets? assets) => _handler.SetCursorAssets(assets);

    public SessionStatistics? Statistics()
    {
        if (_session is not { } session)
        {
            return null;
        }
        try
        {
            using var stats = session.Statistics();
            if (stats is null)
            {
                return null;
            }
            var encoding = stats.Encoding;
            return new SessionStatistics(
                RoundTripMilliseconds: stats.RoundTripKnown ? stats.RoundTripMilliseconds : null,
                ReceivedBytes: stats.ReceivedBytes,
                Encoding: string.IsNullOrEmpty(encoding) ? null : encoding,
                Packets: stats.UDP ? new PacketStatistics(stats.Packets, stats.PacketsExpected) : null,
                Video: stats.HighPerformance ? new VideoStreamStatistics(stats.VideoLosses) : null);
        }
        catch
        {
            return null;
        }
    }

    public void SetClipboardSharing(bool enabled)
    {
        _handler.ForwardsClipboard = enabled;
        Call(session => session.SetSharedClipboard(enabled));
    }

    public void SendClipboard(ClipboardContent content) =>
        Require(session =>
        {
            using var clipboard = GoLibsharing.NewClipboard();
            var items = new List<GoClipboardItem>(content.Items.Count);
            try
            {
                foreach (var item in content.Items)
                {
                    var clipboardItem = GoLibsharing.NewClipboardItem();
                    items.Add(clipboardItem);
                    foreach (var (type, data) in item)
                    {
                        clipboardItem.AddFlavor(type, data);
                    }
                    clipboard.AddItem(clipboardItem);
                }
                session.SetClipboard(clipboard);
            }
            finally
            {
                foreach (var item in items)
                {
                    item.Dispose();
                }
            }
        });

    public void RequestClipboard()
    {
        _handler.ForceNextClipboard = true;
        try
        {
            Require(static session => session.RequestClipboard());
        }
        catch
        {
            _handler.ForceNextClipboard = false;
            throw;
        }
    }

    public void SetDisplaySupportsHdr(bool supported)
    {
        lock (_gate)
        {
            _displaySupportsHdr = supported;
        }
    }

    public void StartHighPerformance()
    {
        bool supported;
        lock (_gate)
        {
            supported = _supportsHighPerformance;
        }
        if (supported)
        {
            StartHighPerformanceWithConnection();
        }
        else
        {
            _sink.VideoStopped(new MediaFailure(MediaFailureKind.Unsupported));
        }
    }

    public void StartHighPerformanceWithConnection()
    {
        if (_session is not { } session)
        {
            return;
        }
        lock (_gate)
        {
            if (_highPerformanceRunning)
            {
                return;
            }
            _highPerformanceRunning = true;
        }

        GoHighPerformanceOptions options;
        try
        {
            options = BuildHighPerformanceOptions();
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _highPerformanceRunning = false;
            }
            _sink.VideoStopped(new MediaFailure(MediaFailureKind.Undecodable, ex.Message));
            return;
        }

        using (options)
        {
            try
            {
                session.StartHighPerformance(options);
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _highPerformanceRunning = false;
                }
                _sink.VideoStopped(new MediaFailure(MediaFailureKind.Other, ex.Message));
            }
        }
    }

    public void SetReceivesAudio(bool receivesAudio)
    {
        bool running;
        lock (_gate)
        {
            if (receivesAudio == _receivesAudio)
            {
                return;
            }
            _receivesAudio = receivesAudio;
            running = _highPerformanceRunning;
        }
        if (!running || _session is not { } session)
        {
            return;
        }

        GoHighPerformanceOptions options;
        try
        {
            options = BuildHighPerformanceOptions();
        }
        catch
        {
            return;
        }

        lock (_gate)
        {
            _restartingHighPerformance = true;
        }
        using (options)
        {
            try
            {
                session.RestartHighPerformance(options);
            }
            catch
            {
                lock (_gate)
                {
                    _restartingHighPerformance = false;
                }
            }
        }
    }

    private GoHighPerformanceOptions BuildHighPerformanceOptions()
    {
        var capabilities = DecoderCapabilities.Current;
        if (!capabilities.SupportsHEVC && !capabilities.SupportsH264)
        {
            throw new InvalidOperationException(L.Tr("This PC has no decoder for HEVC or H.264."));
        }

        var network = _configuration.NetworkConfiguration;
        var options = GoLibsharing.NewHighPerformanceOptions();
        options.SupportedCodecs = network.Chroma == ChromaSampling.Yuv444 && capabilities.SupportsFullChroma
            ? GoLibsharing.DecoderCodecHEVC
            : (capabilities.SupportsHEVC ? GoLibsharing.DecoderCodecHEVC : 0) |
              (capabilities.SupportsH264 ? GoLibsharing.DecoderCodecH264 : 0);
        lock (_gate)
        {
            options.PixelFormats = (int)capabilities.GetPixelFormats(network.Chroma, _displaySupportsHdr);
            options.Audio = _receivesAudio;
        }
        options.VideoMode = network.UsesCoreDevice
            ? GoLibsharing.VideoModeCoreDevice
            : GoLibsharing.VideoModeRemoteDesktop;
        options.Bands = network.Bands;
        options.MaximumBitrate = network.MaximumBitrate;
        options.ImmediatePlayout = network.SchedulesPresentation;
        return options;
    }

    public long UploadFile(string localPath, string remoteFolder) =>
        Track(Require(session => session.UploadFile(localPath, remoteFolder)));

    public long DownloadFile(string remotePath, string localFolder) =>
        Track(Require(session => session.DownloadFile(remotePath, localFolder)));

    private long Track(GoFileTransfer transfer)
    {
        var id = transfer.TransferID();
        lock (_gate)
        {
            _transfers[id] = transfer;
        }
        return id;
    }

    public void DownloadFiles(IReadOnlyList<string> remotePaths, string localFolder) =>
        Require(session => session.DownloadFiles(string.Join('\n', remotePaths), localFolder));

    public void CancelTransfer(long id)
    {
        GoFileTransfer? transfer;
        lock (_gate)
        {
            _transfers.TryGetValue(id, out transfer);
        }
        try
        {
            transfer?.Cancel();
        }
        catch
        {
        }
    }

    public long StartDrop(IReadOnlyList<string> names) =>
        Require(session => session.StartDrop(string.Join('\n', names)));

    public void CancelDrag(long id) => Call(session => session.CancelDrag(id));

    public void CancelRemoteDrag() => Require(static session => session.CancelRemoteDrag());

    private void Connected(bool supportsHighPerformance)
    {
        lock (_gate)
        {
            _supportsHighPerformance = supportsHighPerformance;
            if (!supportsHighPerformance)
            {
                _highPerformanceRunning = false;
            }
        }
    }

    private void MediaStopped()
    {
        lock (_gate)
        {
            if (_restartingHighPerformance)
            {
                _restartingHighPerformance = false;
            }
            else
            {
                _highPerformanceRunning = false;
            }
        }
    }

    private void TransferFinished(long id)
    {
        GoFileTransfer? transfer;
        lock (_gate)
        {
            _transfers.Remove(id, out transfer);
        }
        transfer?.Dispose();
    }

    private void Disconnected()
    {
        GoFileTransfer[] transfers;
        lock (_gate)
        {
            transfers = [.. _transfers.Values];
            _transfers.Clear();
        }
        foreach (var transfer in transfers)
        {
            transfer.Dispose();
        }
    }

    private sealed class Handler : GoSessionHandler
    {
        private readonly Lock _gate = new();
        private readonly Lock _cursorGate = new();
        private readonly WeakReference<LibsharingSession> _owner;
        private readonly WeakReference<SessionEventSink> _sink;
        private readonly RemoteProtocol _remoteProtocol;

        private Framebuffer? _framebuffer;
        private string? _framebufferFailure;
        private SessionInfo _info;
        private SessionCapabilities _capabilities;
        private bool _clipboardForwarded = true;
        private bool _clipboardForced;
        private double _screenPointsPerPixel = 0.5;
        private MacCursorAssets? _cursorAssets;
        private CachedCursorImage? _lastCursor;

        private sealed record CachedCursorImage(
            int Width,
            int Height,
            int HotspotX,
            int HotspotY,
            byte[] Pixels,
            byte[]? Invert);

        public Handler(LibsharingSession owner, SessionEventSink sink, SessionConfiguration configuration)
        {
            _owner = new WeakReference<LibsharingSession>(owner);
            _sink = new WeakReference<SessionEventSink>(sink);
            _remoteProtocol = configuration.RemoteProtocol;
            _info = new SessionInfo(configuration.RemoteProtocol, configuration.Platform);
        }

        public WeakReference<GoSession>? Session { get; set; }

        public bool ForwardsClipboard
        {
            set
            {
                lock (_gate)
                {
                    _clipboardForwarded = value;
                }
            }
        }

        public bool ForceNextClipboard
        {
            set
            {
                lock (_gate)
                {
                    _clipboardForced = value;
                }
            }
        }

        public double PointsPerPixel
        {
            get
            {
                lock (_gate)
                {
                    return _screenPointsPerPixel;
                }
            }
        }

        private SessionEventSink? Sink() => _sink.TryGetTarget(out var sink) ? sink : null;

        private void UpdateInfo(Func<SessionInfo, SessionInfo> mutate)
        {
            SessionInfo updated;
            lock (_gate)
            {
                _info = mutate(_info);
                updated = _info;
            }
            Sink()?.InfoChanged(updated);
        }

        public void OnStateChanged(int state, int errorCode, string message)
        {
            switch (state)
            {
                case GoLibsharing.StateConnecting:
                    Sink()?.PhaseChanged(SessionPhase.Connecting);
                    break;
                case GoLibsharing.StateAuthenticating:
                    Sink()?.PhaseChanged(SessionPhase.Authenticating);
                    break;
                case GoLibsharing.StateWaitingForApproval:
                    Sink()?.PhaseChanged(SessionPhase.WaitingForPermission);
                    break;
                case GoLibsharing.StateConnected:
                {
                    bool supportsHighPerformance;
                    lock (_gate)
                    {
                        supportsHighPerformance = _capabilities.HasFlag(SessionCapabilities.HighPerformance);
                    }
                    if (_owner.TryGetTarget(out var owner))
                    {
                        owner.Connected(supportsHighPerformance);
                    }
                    Sink()?.PhaseChanged(SessionPhase.Connected);
                    break;
                }
                case GoLibsharing.StateDisconnected:
                {
                    if (_remoteProtocol == RemoteProtocol.Vnc)
                    {
                        AvailabilityProbe.NoteVncSessionClosed();
                    }
                    Framebuffer? framebuffer;
                    string text;
                    bool started;
                    string fingerprint;
                    lock (_gate)
                    {
                        framebuffer = _framebuffer;
                        _framebuffer = null;
                        text = _framebufferFailure ?? message ?? "";
                        started = _info.FramebufferWidth > 0;
                        fingerprint = _info.Fingerprint;
                    }
                    framebuffer?.Release();
                    if (_owner.TryGetTarget(out var owner))
                    {
                        owner.Disconnected();
                    }
                    var failure = LibsharingValues.Failure(errorCode, text, fingerprint, started);
                    Sink()?.PhaseChanged(failure is null ? SessionPhase.Disconnected : SessionPhase.Failed(failure));
                    break;
                }
            }
        }

        public void OnServerInfo(GoServerInfo? serverInfo)
        {
            if (serverInfo is null)
            {
                return;
            }
            using (serverInfo)
            {
                var caps = SessionCapabilities.None;
                if (!serverInfo.ObserveOnly) caps |= SessionCapabilities.Control;
                if (serverInfo.SupportsDisplaySelection) caps |= SessionCapabilities.DisplaySelection;
                if (serverInfo.SupportsClipboard) caps |= SessionCapabilities.Clipboard;
                if (serverInfo.SupportsVirtualDisplay) caps |= SessionCapabilities.VirtualDisplay;
                if (serverInfo.SupportsKeyboardSource) caps |= SessionCapabilities.KeyboardSource;
                if (serverInfo.SupportsKeyCodes) caps |= SessionCapabilities.KeyCodes;
                if (serverInfo.SupportsHighPerformance) caps |= SessionCapabilities.HighPerformance;
                if (serverInfo.SupportsFileTransfer) caps |= SessionCapabilities.FileTransfer;
                if (serverInfo.SupportsDragToRemote) caps |= SessionCapabilities.DragToRemote;
                if (serverInfo.SupportsDragFromRemote) caps |= SessionCapabilities.DragFromRemote;
                if (serverInfo.SupportsGestures) caps |= SessionCapabilities.Gestures;
                if (serverInfo.SupportsAssistCursor) caps |= SessionCapabilities.AssistCursor;
                if (serverInfo.SupportsMissionControl) caps |= SessionCapabilities.MissionControl;
                if (serverInfo.SupportsAppWindows) caps |= SessionCapabilities.AppWindows;
                if (serverInfo.SupportsShowDesktop) caps |= SessionCapabilities.ShowDesktop;
                if (serverInfo.SupportsLaunchpad) caps |= SessionCapabilities.Launchpad;
                if (serverInfo.SupportsQuality) caps |= SessionCapabilities.Quality;
                if (serverInfo.SupportsObserve) caps |= SessionCapabilities.Observe;
                if (serverInfo.SupportsAudio) caps |= SessionCapabilities.Audio;
                if (serverInfo.SupportsClipboardRequest) caps |= SessionCapabilities.ClipboardRequest;
                if (serverInfo.SupportsUnicodeText) caps |= SessionCapabilities.UnicodeText;
                if (serverInfo.SupportsTouch) caps |= SessionCapabilities.Touch;

                lock (_gate)
                {
                    _capabilities = caps;
                }
                Sink()?.CapabilitiesChanged(caps);

                var dialect = serverInfo.Dialect switch
                {
                    GoLibsharing.DialectApple => ServerDialect.Apple,
                    GoLibsharing.DialectRDP => ServerDialect.Rdp,
                    _ => ServerDialect.Standard,
                };
                var platform = serverInfo.Platform == GoLibsharing.PlatformMac ? RemotePlatform.Mac : RemotePlatform.Pc;
                var cursorPixelsPerPoint = Math.Max(serverInfo.CursorPixelsPerPoint, 1.0);
                var width = serverInfo.Width;
                var height = serverInfo.Height;
                UpdateInfo(info => info with
                {
                    Dialect = dialect,
                    Platform = platform,
                    CursorPixelsPerPoint = cursorPixelsPerPoint,
                    FramebufferWidth = width,
                    FramebufferHeight = height,
                });

                if (serverInfo.ObserveOnly)
                {
                    Sink()?.ModeChanged(SessionMode.Observe);
                }
            }
        }

        public void OnServerCertificate(string fingerprint) =>
            UpdateInfo(info => info with { Fingerprint = fingerprint ?? "" });

        public void OnFramebufferResize(int width, int height)
        {
            if (Session is not { } reference || !reference.TryGetTarget(out var session) || Sink() is not { } sink)
            {
                return;
            }

            Framebuffer? attached = null;
            string? failure = null;
            try
            {
                var framebuffer = sink.NeedsFramebuffer(width, height);
                if (framebuffer is null)
                {
                    return;
                }
                attached = framebuffer;
                session.AttachFramebuffer(framebuffer.BaseAddress, width, height, framebuffer.BytesPerRow);
            }
            catch (Exception ex)
            {
                failure = $"attach a {width}x{height} framebuffer: {ex.Message}";
                LibsharingLog.Error(failure);
            }

            Framebuffer? previous;
            lock (_gate)
            {
                previous = _framebuffer;
                _framebuffer = attached;
                _framebufferFailure = failure;
            }
            previous?.Release();

            UpdateInfo(info => info with
            {
                FramebufferWidth = width,
                FramebufferHeight = height,
            });
        }

        public void OnFramebufferUpdate(GoFramebufferUpdate? update)
        {
            if (update is null)
            {
                return;
            }
            using (update)
            {
                var arrival = MonotonicClock.Now - (Math.Max(update.HoldNanoseconds, 0L) / 1_000_000_000.0);
                Sink()?.FramebufferUpdated(new Rect(update.X, update.Y, update.Width, update.Height), arrival);
            }
        }

        public void OnDisplays(GoDisplayList? displays)
        {
            if (displays is null)
            {
                return;
            }
            using (displays)
            {
                var count = displays.Len();
                var currentId = displays.Current;
                var framebufferWidth = displays.FramebufferWidth;
                var desktopWidth = displays.DesktopWidth;

                var items = new List<(long Id, int LogicalWidth, int LogicalHeight, bool IsMain, bool IsVirtual)>(count);
                for (var i = 0; i < count; i++)
                {
                    using var display = displays.Get(i);
                    if (display is not null)
                    {
                        items.Add((display.DisplayID, display.LogicalWidth, display.LogicalHeight, display.IsMain, display.IsVirtual));
                    }
                }

                var selected = items.FirstOrDefault(d => d.Id == currentId);
                var pointsWide = selected.Id == currentId && selected.LogicalWidth > 0 ? selected.LogicalWidth : desktopWidth;
                if (framebufferWidth > 0 && pointsWide > 0)
                {
                    var ratio = (double)pointsWide / framebufferWidth;
                    lock (_gate)
                    {
                        _screenPointsPerPixel = ratio;
                    }
                    UpdateInfo(info => info with { FramebufferPixelsPerCursorPixel = 1.0 / ratio });
                }

                var result = new List<RemoteDisplay>(items.Count);
                var physicalIndex = 0;
                foreach (var d in items)
                {
                    string name;
                    if (d.IsVirtual)
                    {
                        name = L.Tr("Virtual Display");
                    }
                    else if (d.IsMain)
                    {
                        name = L.Tr("Main Display");
                    }
                    else
                    {
                        physicalIndex++;
                        name = L.Tr("Display {0}", physicalIndex + 1);
                    }
                    result.Add(new RemoteDisplay(d.Id, name, d.LogicalWidth, d.LogicalHeight, d.IsMain, d.IsVirtual));
                }

                var sorted = result.OrderBy(display => !display.IsMain).ToList();
                var selection = currentId == GoLibsharing.AllDisplays
                    ? DisplaySelection.All
                    : new DisplaySelection.SingleDisplay(currentId);
                Sink()?.DisplaysChanged(sorted, selection);
            }
        }

        public void SetCursorAssets(MacCursorAssets? assets)
        {
            lock (_cursorGate)
            {
                _cursorAssets = assets;
                if (_lastCursor is { } last)
                {
                    PublishCursorLocked(last);
                }
            }
        }

        public void OnCursorImage(GoCursorImage? cursor)
        {
            CachedCursorImage? snapshot = null;
            if (cursor is not null)
            {
                using (cursor)
                {
                    var width = cursor.Width;
                    var height = cursor.Height;
                    var pixels = cursor.Pixels;
                    if (width > 0 && height > 0 && pixels is not null && pixels.Length >= width * height * 4)
                    {
                        snapshot = new CachedCursorImage(width, height, cursor.HotspotX, cursor.HotspotY, pixels, cursor.Invert);
                    }
                }
            }

            lock (_cursorGate)
            {
                _lastCursor = snapshot;
                PublishCursorLocked(snapshot);
            }
        }

        private void PublishCursorLocked(CachedCursorImage? cursor)
        {
            if (Sink() is not { } sink)
            {
                return;
            }
            if (cursor is null)
            {
                sink.CursorChanged(null);
                return;
            }

            var image = new PixelBitmap(cursor.Width, cursor.Height, cursor.Pixels);
            var fingerprint = StandardCursor.Fingerprint(
                cursor.Width,
                cursor.Height,
                cursor.HotspotX,
                cursor.HotspotY,
                cursor.Pixels);
            PixelBitmap? inversion = null;
            if (cursor.Invert is { } mask && mask.Length == cursor.Width * cursor.Height)
            {
                inversion = new PixelBitmap(cursor.Width, cursor.Height, mask, bytesPerPixel: 1);
            }

            var kind = fingerprint is { } fp ? StandardCursor.FromFingerprint(fp) : null;
            var scale = 1.0;
            if (fingerprint is { } sharpFingerprint && _cursorAssets?.GetImage(sharpFingerprint) is { } sharpImage)
            {
                image = sharpImage;
                scale = MacCursorAssets.Scale;
            }

            sink.CursorChanged(new CursorShape(
                image,
                new Point(cursor.HotspotX, cursor.HotspotY),
                kind,
                inversion,
                scale));
        }

        public void OnCursorPosition(int x, int y) => Sink()?.CursorMoved(x, y);

        public void OnClipboard(GoClipboard? clipboard)
        {
            if (clipboard is null)
            {
                return;
            }
            using (clipboard)
            {
                lock (_gate)
                {
                    var forwarded = _clipboardForwarded || _clipboardForced;
                    _clipboardForced = false;
                    if (!forwarded)
                    {
                        return;
                    }
                }

                var items = new List<IReadOnlyDictionary<string, byte[]>>();
                var itemCount = clipboard.Len();
                for (var i = 0; i < itemCount; i++)
                {
                    using var item = clipboard.Get(i);
                    if (item is null)
                    {
                        continue;
                    }
                    var flavors = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                    var flavorCount = item.Len();
                    for (var f = 0; f < flavorCount; f++)
                    {
                        using var flavor = item.Get(f);
                        if (flavor is null || flavor.Promise || flavor.Data is not { } data)
                        {
                            continue;
                        }
                        flavors[flavor.Type] = data;
                    }
                    if (flavors.Count > 0)
                    {
                        items.Add(flavors);
                    }
                }
                Sink()?.ClipboardReceived(new ClipboardContent(items));
            }
        }

        public void OnKeyboardSource(string sourceID, bool secureInput) =>
            Sink()?.KeyboardSourceChanged(string.IsNullOrEmpty(sourceID) ? null : sourceID, secureInput);

        public void OnPrompt(GoPrompt? prompt)
        {
            if (prompt is null)
            {
                return;
            }
            using (prompt)
            {
                Sink()?.PhaseChanged(SessionPhase.ChoosingSession(new SessionChoicePrompt(
                    prompt.PromptID,
                    prompt.ConsoleUser ?? "",
                    prompt.AllowsShareConsole,
                    prompt.AllowsOwnSession)));
            }
        }

        public void OnStatus(int status)
        {
            if (Sink() is not { } sink)
            {
                return;
            }
            switch (status)
            {
                case GoLibsharing.StatusControlAllowed:
                case GoLibsharing.StatusObserveOnly:
                {
                    var observeOnly = status == GoLibsharing.StatusObserveOnly;
                    SessionCapabilities caps;
                    lock (_gate)
                    {
                        _capabilities = observeOnly
                            ? _capabilities & ~SessionCapabilities.Control
                            : _capabilities | SessionCapabilities.Control;
                        caps = _capabilities;
                    }
                    sink.CapabilitiesChanged(caps);
                    if (observeOnly)
                    {
                        sink.ModeChanged(SessionMode.Observe);
                    }
                    break;
                }
                case GoLibsharing.StatusPointerHidden:
                    sink.EventReceived(SessionEvent.PointerVisible(false));
                    break;
                case GoLibsharing.StatusPointerShown:
                    sink.EventReceived(SessionEvent.PointerVisible(true));
                    break;
            }
        }

        public void OnBell() => Sink()?.EventReceived(SessionEvent.Bell);

        public void OnClipboardProblem(int kind, string message) =>
            Sink()?.EventReceived(kind == GoLibsharing.ClipboardProblemNotRestored
                ? SessionEvent.ClipboardNotRestored(message ?? "")
                : SessionEvent.ClipboardUnreadable(message ?? ""));

        public void OnVideoFormat(GoVideoFormat? format)
        {
            if (format is null)
            {
                return;
            }
            using (format)
            {
                var count = format.Len();
                var parameterSets = new List<byte[]>(count);
                for (var i = 0; i < count; i++)
                {
                    if (format.Get(i) is { } parameterSet)
                    {
                        parameterSets.Add(parameterSet);
                    }
                }

                var h264 = format.Codec == GoLibsharing.CodecH264;
                var isHdr = format.HDR;
                var chroma = format.ChromaFormat == 3 ? "4:4:4" : "4:2:0";
                var summary = $"{(h264 ? "H.264" : "HEVC")} {chroma}{(isHdr ? " HDR" : "")}";

                Sink()?.VideoFormatChanged(new VideoFormat(
                    h264 ? VideoCodec.H264 : VideoCodec.Hevc,
                    parameterSets,
                    Math.Max(1, format.Bands),
                    format.Height,
                    isHdr));
                UpdateInfo(info => info with { VideoCodec = summary });
            }
        }

        public void OnVideoAccessUnit(GoVideoAccessUnit? unit)
        {
            if (unit is null)
            {
                return;
            }
            using (unit)
            {
                if (unit.Data is not { } data || Sink() is not { } sink)
                {
                    return;
                }
                var now = MonotonicClock.Now;
                sink.ReceivedVideo(new VideoAccessUnit(
                    Data: data,
                    IsSync: unit.Sync,
                    PresentationTime: (double)unit.Timestamp / Math.Max(1, unit.ClockRate),
                    Band: unit.Band,
                    Bands: unit.Bands,
                    FrameID: unit.FrameID,
                    FrameEnd: unit.FrameEnd,
                    ChangedBands: unit.ChangedBands,
                    Discontinuity: unit.Discontinuity,
                    Arrival: now - (Math.Max(unit.HoldNanoseconds, 0L) / 1_000_000_000.0),
                    Composed: unit.Composed ? now - (unit.ComposeNanoseconds / 1_000_000_000.0) : null));
            }
        }

        public void OnAudioFormat(GoAudioFormat? format)
        {
            if (format is null)
            {
                return;
            }
            using (format)
            {
                Sink()?.AudioFormatChanged(ToAudioFormat(format));
            }
        }

        public void OnAudioPacket(GoAudioPacket? packet)
        {
            if (packet is null)
            {
                return;
            }
            using (packet)
            {
                if (packet.Data is { } data)
                {
                    Sink()?.ReceivedAudio(new AudioAccessUnit(data, packet.Timestamp, packet.Lost));
                }
            }
        }

        public void OnMicrophone(GoAudioFormat? format)
        {
            AudioFormat? converted = null;
            if (format is not null)
            {
                using (format)
                {
                    converted = ToAudioFormat(format);
                }
            }
            Sink()?.MicrophoneChanged(converted);
        }

        public void OnMediaStopped(int errorCode, string message)
        {
            if (_owner.TryGetTarget(out var owner))
            {
                owner.MediaStopped();
            }
            UpdateInfo(info => info with { VideoCodec = null });
            Sink()?.VideoStopped(LibsharingValues.MediaFailure(errorCode, message));
        }

        public void OnDeviceInfo(string model, string deviceColor, string enclosureColor)
        {
            static string Known(string? value) =>
                string.IsNullOrEmpty(value) || string.Equals(value, "unknown", StringComparison.OrdinalIgnoreCase)
                    ? ""
                    : value;

            var knownModel = Known(model);
            if (string.IsNullOrEmpty(knownModel))
            {
                return;
            }
            var enclosure = Known(enclosureColor);
            Sink()?.DeviceInfoReceived(new DeviceInfo(
                knownModel,
                string.IsNullOrEmpty(enclosure) ? Known(deviceColor) : enclosure));
        }

        public void OnFileTransferProgress(long transferID, long transferred, long total)
        {
        }

        public void OnFileTransferFinished(long transferID, string name, int errorCode, string message)
        {
            if (_owner.TryGetTarget(out var owner))
            {
                owner.TransferFinished(transferID);
            }
            Sink()?.FileTransferFinished(
                transferID,
                string.IsNullOrEmpty(name) ? null : name,
                LibsharingValues.FileTransferError(errorCode, message));
        }

        public void OnDropDestination(long dragID, string path)
        {
            if (!string.IsNullOrEmpty(path))
            {
                Sink()?.DropDestination(dragID, path);
            }
        }

        public void OnRemoteDrag(GoRemoteDrag? drag)
        {
            if (drag is null)
            {
                Sink()?.RemoteDragChanged([], null);
                return;
            }
            using (drag)
            {
                var count = drag.Len();
                var items = new List<RemoteDragItem>(count);
                for (var i = 0; i < count; i++)
                {
                    items.Add(new RemoteDragItem(drag.Path(i) ?? "", drag.IsFolder(i)));
                }
                Sink()?.RemoteDragChanged(items, drag.Image);
            }
        }

        private static AudioFormat ToAudioFormat(GoAudioFormat format) =>
            new(
                FormatID: format.FormatID,
                SampleRate: format.SampleRate,
                Channels: Math.Max(1, format.Channels),
                FramesPerPacket: Math.Max(1, format.FramesPerPacket),
                MagicCookie: format.MagicCookie ?? []);
    }
}

using Io.Nekohasekai.ScreenSharing.Model;
using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

public abstract record SessionPhase
{
    private SessionPhase()
    {
    }

    public sealed record Idle : SessionPhase;
    public sealed record Connecting : SessionPhase;
    public sealed record Authenticating : SessionPhase;
    public sealed record WaitingForPermission : SessionPhase;
    public sealed record ChoosingSession(SessionChoicePrompt Prompt) : SessionPhase;
    public sealed record PreparingCursors : SessionPhase;
    public sealed record Connected : SessionPhase;
    public sealed record Reconnecting(int Attempt) : SessionPhase;
    public sealed record Disconnected : SessionPhase;
    public sealed record Failed(SessionFailure Failure) : SessionPhase;

    public bool IsActive => this is Connected or Reconnecting;

    public bool IsTerminal => this is Disconnected or Failed;
}

public enum SessionFailureKind
{
    AuthenticationFailed,
    PermissionDenied,
    HostNotFound,
    OwnScreen,
    Unreachable,
    ConnectionLost,
    ClosedByServer,
    Unsupported,
    CertificateChanged,
    UnverifiedServer,
    HighPerformance,
    TakenOver,
    DrawingFailed,
    Ended,
    Other,
}

public sealed record SessionFailure(
    SessionFailureKind Kind,
    string Message = "",
    string Fingerprint = "",
    MediaFailureKind MediaKind = MediaFailureKind.Other,
    bool MediaStarted = false,
    int? RetryAfterSeconds = null);

public sealed record SessionChoicePrompt(
    long Id,
    string ConsoleUser,
    bool AllowsShareConsole,
    bool AllowsOwnSession);

public enum SessionChoice
{
    ShareConsole,
    OwnSession,
    Cancel,
}

public enum SessionMode
{
    Control,
    Observe,
}

public sealed record RemoteDisplay(
    long Id,
    string Name,
    int Width,
    int Height,
    bool IsMain,
    bool IsVirtual);

public enum MediaFailureKind
{
    Busy,
    Network,
    Refused,
    Silent,
    Unsupported,
    Undecodable,
    Other,
}

public sealed record MediaFailure(MediaFailureKind Kind, string Message = "");

public abstract record SessionEvent
{
    private SessionEvent()
    {
    }

    public sealed record Bell : SessionEvent;
    public sealed record PointerVisible(bool Visible) : SessionEvent;
    public sealed record ClipboardUnreadable(string Message) : SessionEvent;
    public sealed record ClipboardNotRestored(string Message) : SessionEvent;
}

public sealed class ClipboardContent : IEquatable<ClipboardContent>
{
    public static ClipboardContent Empty { get; } = new([]);

    public IReadOnlyList<IReadOnlyDictionary<string, byte[]>> Items { get; }

    public ClipboardContent(IReadOnlyList<IReadOnlyDictionary<string, byte[]>> items)
    {
        Items = items;
    }

    public bool IsEmpty => Items.Count == 0 || Items.All(item => item.Count == 0);

    public bool Equals(ClipboardContent? other)
    {
        if (other is null)
        {
            return false;
        }
        if (ReferenceEquals(this, other))
        {
            return true;
        }
        if (Items.Count != other.Items.Count)
        {
            return false;
        }
        for (var i = 0; i < Items.Count; i++)
        {
            var left = Items[i];
            var right = other.Items[i];
            if (left.Count != right.Count)
            {
                return false;
            }
            foreach (var (key, leftBytes) in left)
            {
                if (!right.TryGetValue(key, out var rightBytes) ||
                    !leftBytes.AsSpan().SequenceEqual(rightBytes))
                {
                    return false;
                }
            }
        }
        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as ClipboardContent);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Items.Count);
        foreach (var item in Items)
        {
            hash.Add(item.Count);
            foreach (var key in item.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                hash.Add(key, StringComparer.Ordinal);
                hash.Add(item[key].Length);
            }
        }
        return hash.ToHashCode();
    }
}

public enum FileTransferErrorKind
{
    Cancelled,
    NotAllowed,
    NotFound,
    NotWritable,
    DiskFull,
    Permission,
    Local,
    Connection,
    ObserveOnly,
    Unsupported,
    Failed,
}

public sealed class FileTransferError : Exception
{
    public FileTransferErrorKind Kind { get; }

    public FileTransferError(FileTransferErrorKind kind, string message = "")
        : base(message)
    {
        Kind = kind;
    }
}

public sealed record RemoteDragItem(string Path, bool IsFolder)
{
    public string Name
    {
        get
        {
            var trimmed = Path.TrimEnd('/', '\\');
            var slash = trimmed.LastIndexOfAny(['/', '\\']);
            return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
        }
    }
}

[Flags]
public enum PointerButtons : byte
{
    None = 0,
    Primary = 1 << 0,
    Middle = 1 << 1,
    Secondary = 1 << 2,
}

public sealed record SessionConfiguration(
    ComputerAddress Address,
    RemoteProtocol RemoteProtocol,
    RemotePlatform? Platform,
    string TrustedFingerprint,
    bool AllowsUnverifiedLogin,
    int KeyboardLayout,
    string ClientName,
    SessionCredentials Credentials,
    SessionQuality Quality,
    bool StartsInObserveMode,
    bool SharesClipboard,
    bool ReceivesAudio,
    bool SendsAudio,
    int UpdateRate,
    bool AwaitsVirtualDisplay,
    bool DisplaySupportsHdr,
    NetworkConfiguration NetworkConfiguration,
    bool KeepsAlive,
    bool DisablesUdp,
    string CacheName);

public enum ServerDialect
{
    Apple,
    Standard,
    Rdp,
}

public sealed record SessionInfo(
    string? VideoCodec,
    int FramebufferWidth,
    int FramebufferHeight,
    double FramebufferPixelsPerCursorPixel,
    double CursorPixelsPerPoint,
    ServerDialect Dialect,
    RemotePlatform Platform,
    string Fingerprint)
{
    public SessionInfo(RemoteProtocol remoteProtocol, RemotePlatform? platform)
        : this(
            VideoCodec: null,
            FramebufferWidth: 0,
            FramebufferHeight: 0,
            FramebufferPixelsPerCursorPixel: 1.0,
            CursorPixelsPerPoint: 1.0,
            Dialect: remoteProtocol == RemoteProtocol.Rdp ? ServerDialect.Rdp : ServerDialect.Apple,
            Platform: platform ?? (remoteProtocol == RemoteProtocol.Rdp ? RemotePlatform.Pc : RemotePlatform.Mac),
            Fingerprint: "")
    {
    }
}

[Flags]
public enum SessionCapabilities : uint
{
    None = 0,
    Control = 1u << 0,
    HighPerformance = 1u << 2,
    Clipboard = 1u << 3,
    DisplaySelection = 1u << 4,
    VirtualDisplay = 1u << 5,
    FileTransfer = 1u << 6,
    KeyboardSource = 1u << 7,
    Gestures = 1u << 8,
    AssistCursor = 1u << 9,
    MissionControl = 1u << 10,
    AppWindows = 1u << 11,
    ShowDesktop = 1u << 12,
    Launchpad = 1u << 13,
    KeyCodes = 1u << 14,
    DragToRemote = 1u << 15,
    DragFromRemote = 1u << 16,
    Quality = 1u << 17,
    Observe = 1u << 18,
    Audio = 1u << 19,
    ClipboardRequest = 1u << 20,
    UnicodeText = 1u << 21,
    Touch = 1u << 22,
}

public static class SessionCapabilitiesExtensions
{
    public static SessionCapabilities Capability(this SystemCommand command) =>
        command switch
        {
            SystemCommand.MissionControl => SessionCapabilities.MissionControl,
            SystemCommand.AppWindows => SessionCapabilities.AppWindows,
            SystemCommand.ShowDesktop => SessionCapabilities.ShowDesktop,
            SystemCommand.Launchpad => SessionCapabilities.Launchpad,
            _ => SessionCapabilities.None,
        };
}

public enum GesturePhase
{
    MayBegin,
    Began,
    Changed,
    Ended,
    Cancelled,
}

public enum TouchPhase
{
    Began,
    Moved,
    Ended,
    Cancelled,
}

public record struct RemoteTouch(
    long Id,
    TouchPhase Phase,
    Point Location);

public sealed record PacketStatistics(long Received, long Expected);

public sealed record VideoStreamStatistics(long Losses);

public sealed record SessionStatistics(
    double? RoundTripMilliseconds,
    long ReceivedBytes,
    string? Encoding,
    PacketStatistics? Packets,
    VideoStreamStatistics? Video);

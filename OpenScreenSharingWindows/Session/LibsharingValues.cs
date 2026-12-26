using Io.Nekohasekai.ScreenSharing.Model;
using GoLibsharing = Io.Nekohasekai.Libsharing.Libsharing;
using GoServerProbe = Io.Nekohasekai.Libsharing.ServerProbe;
using GoSessionOptions = Io.Nekohasekai.Libsharing.SessionOptions;

namespace Io.Nekohasekai.ScreenSharing.Session;

internal static class LibsharingValues
{
    public static int GoValue(this RemoteProtocol remoteProtocol) =>
        remoteProtocol == RemoteProtocol.Rdp ? GoLibsharing.ProtocolRDP : GoLibsharing.ProtocolRFB;

    public static int GoValue(this RemotePlatform? platform) =>
        platform switch
        {
            RemotePlatform.Mac => GoLibsharing.PlatformMac,
            RemotePlatform.Pc => GoLibsharing.PlatformPC,
            _ => GoLibsharing.PlatformUnknown,
        };

    public static int GoValue(this SessionQuality quality) =>
        quality == SessionQuality.Full ? GoLibsharing.QualityFull : GoLibsharing.QualityAdaptive;

    public static int GoValue(this SessionMode mode) =>
        mode == SessionMode.Observe ? GoLibsharing.ModeObserve : GoLibsharing.ModeControl;

    public static int GoValue(this SessionChoice choice) =>
        choice switch
        {
            SessionChoice.ShareConsole => GoLibsharing.SessionChoiceShareConsole,
            SessionChoice.OwnSession => GoLibsharing.SessionChoiceOwnSession,
            _ => GoLibsharing.SessionChoiceCancel,
        };

    public static long GoValue(this DisplaySelection selection) =>
        selection is DisplaySelection.Display single ? single.Id : GoLibsharing.AllDisplays;

    public static int GoValue(this PointerButtons buttons) =>
        (buttons.HasFlag(PointerButtons.Primary) ? GoLibsharing.ButtonLeft : 0) |
        (buttons.HasFlag(PointerButtons.Middle) ? GoLibsharing.ButtonMiddle : 0) |
        (buttons.HasFlag(PointerButtons.Secondary) ? GoLibsharing.ButtonRight : 0);

    public static int GoValue(this MacKeyboardType type) =>
        type switch
        {
            MacKeyboardType.Iso => GoLibsharing.KeyboardISO,
            MacKeyboardType.Jis => GoLibsharing.KeyboardJIS,
            _ => GoLibsharing.KeyboardANSI,
        };

    public static int GoValue(this SystemCommand command) =>
        command switch
        {
            SystemCommand.MissionControl => GoLibsharing.SystemCommandMissionControl,
            SystemCommand.AppWindows => GoLibsharing.SystemCommandAppWindows,
            SystemCommand.ShowDesktop => GoLibsharing.SystemCommandShowDesktop,
            _ => GoLibsharing.SystemCommandLaunchpad,
        };

    public static int GoValue(this GesturePhase phase) =>
        phase switch
        {
            GesturePhase.MayBegin => GoLibsharing.GesturePhaseMayBegin,
            GesturePhase.Began => GoLibsharing.GesturePhaseBegan,
            GesturePhase.Changed => GoLibsharing.GesturePhaseChanged,
            GesturePhase.Ended => GoLibsharing.GesturePhaseEnded,
            _ => GoLibsharing.GesturePhaseCancelled,
        };

    public static int GoValue(this TouchPhase phase) =>
        phase switch
        {
            TouchPhase.Began => GoLibsharing.TouchPhaseBegan,
            TouchPhase.Moved => GoLibsharing.TouchPhaseMoved,
            TouchPhase.Ended => GoLibsharing.TouchPhaseEnded,
            _ => GoLibsharing.TouchPhaseCancelled,
        };

    public static void Apply(this GoSessionOptions options, SessionCredentials credentials, bool observes)
    {
        options.Username = credentials.Username;
        switch (credentials)
        {
            case SessionCredentials.Account account:
                options.LoginType = GoLibsharing.LoginAccount;
                options.Password = account.Password;
                break;
            case SessionCredentials.VncPassword vnc:
                options.LoginType = GoLibsharing.LoginVNCPassword;
                options.Password = vnc.Password;
                break;
            case SessionCredentials.AskForPermission:
                options.LoginType = observes ? GoLibsharing.LoginRequestObserve : GoLibsharing.LoginRequestControl;
                break;
            default:
                options.LoginType = GoLibsharing.LoginNone;
                break;
        }
    }

    public static ServerAuthentication Authentication(this in GoServerProbe probe) =>
        new(
            Account: probe.SupportsAccount,
            RequestPermission: probe.SupportsRequestControl || probe.SupportsRequestObserve,
            VncPassword: probe.SupportsVNCPassword,
            NoPassword: probe.SupportsNoPassword);

    public static SessionFailure? Failure(int errorCode, string message, string fingerprint, bool started = false)
    {
        if (errorCode == GoLibsharing.ErrorSessionExpired)
        {
            return new SessionFailure(SessionFailureKind.ConnectionLost, message, fingerprint,
                RetryAfterSeconds: GoLibsharing.SessionExpiredRetryDelaySeconds);
        }
        SessionFailureKind? kind = errorCode switch
        {
            GoLibsharing.ErrorNone or GoLibsharing.ErrorCancelled => null,
            GoLibsharing.ErrorAuthentication => SessionFailureKind.AuthenticationFailed,
            GoLibsharing.ErrorPermissionDenied => SessionFailureKind.PermissionDenied,
            GoLibsharing.ErrorHostNotFound => SessionFailureKind.HostNotFound,
            GoLibsharing.ErrorOwnScreen => SessionFailureKind.OwnScreen,
            GoLibsharing.ErrorNetwork => started ? SessionFailureKind.ConnectionLost : SessionFailureKind.Unreachable,
            GoLibsharing.ErrorSessionEnded => SessionFailureKind.ClosedByServer,
            GoLibsharing.ErrorUnsupportedServer => SessionFailureKind.Unsupported,
            GoLibsharing.ErrorCertificateChanged => SessionFailureKind.CertificateChanged,
            GoLibsharing.ErrorUnverifiedServer => SessionFailureKind.UnverifiedServer,
            GoLibsharing.ErrorTakenOver => SessionFailureKind.TakenOver,
            _ => started ? SessionFailureKind.Ended : SessionFailureKind.Other,
        };
        return kind is { } k ? new SessionFailure(k, message, fingerprint) : null;
    }

    public static MediaFailure? MediaFailure(int errorCode, string message)
    {
        MediaFailureKind? kind = errorCode switch
        {
            GoLibsharing.MediaErrorNone => null,
            GoLibsharing.MediaErrorBusy => MediaFailureKind.Busy,
            GoLibsharing.MediaErrorNetwork => MediaFailureKind.Network,
            GoLibsharing.MediaErrorRefused => MediaFailureKind.Refused,
            GoLibsharing.MediaErrorSilent => MediaFailureKind.Silent,
            _ => MediaFailureKind.Other,
        };
        return kind is { } k ? new MediaFailure(k, message) : null;
    }

    public static FileTransferError? FileTransferError(int errorCode, string message)
    {
        FileTransferErrorKind? kind = errorCode switch
        {
            GoLibsharing.FileErrorNone => null,
            GoLibsharing.FileErrorCancelled => FileTransferErrorKind.Cancelled,
            GoLibsharing.FileErrorNotAllowed => FileTransferErrorKind.NotAllowed,
            GoLibsharing.FileErrorNotFound => FileTransferErrorKind.NotFound,
            GoLibsharing.FileErrorNotWritable => FileTransferErrorKind.NotWritable,
            GoLibsharing.FileErrorDiskFull => FileTransferErrorKind.DiskFull,
            GoLibsharing.FileErrorPermission => FileTransferErrorKind.Permission,
            GoLibsharing.FileErrorLocal => FileTransferErrorKind.Local,
            GoLibsharing.FileErrorConnection => FileTransferErrorKind.Connection,
            GoLibsharing.FileErrorObserveOnly => FileTransferErrorKind.ObserveOnly,
            GoLibsharing.FileErrorUnsupported => FileTransferErrorKind.Unsupported,
            _ => FileTransferErrorKind.Failed,
        };
        return kind is { } k ? new FileTransferError(k, message) : null;
    }
}

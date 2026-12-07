using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public static class SessionAlerts
{
    public static (string Title, string? Reason) Presentation(this SessionFailure failure, string name, RemoteProtocol remoteProtocol)
    {
        var failed = L.Tr("Connection Failed");
        var closed = L.Tr("Connection Closed");
        var rdp = remoteProtocol == RemoteProtocol.Rdp;
        string? Known(string reason) => string.IsNullOrEmpty(failure.Message) ? reason : null;

        return failure.Kind switch
        {
            SessionFailureKind.HostNotFound =>
                (failed, Known(L.Tr("Couldn’t find “{0}”.", name))),
            SessionFailureKind.PermissionDenied =>
                (failed, Known(rdp
                    ? L.Tr("This account isn’t allowed to sign in to “{0}” remotely.", name)
                    : L.Tr("“{0}” declined the request to share its screen.", name))),
            SessionFailureKind.AuthenticationFailed =>
                (failed, Known(L.Tr("The user name or password is incorrect."))),
            SessionFailureKind.OwnScreen =>
                (failed, Known(L.Tr("“{0}” is the computer you’re using.", name))),
            SessionFailureKind.Unsupported =>
                (failed, Known(L.Tr("“{0}” offers no sign-in method this app supports.", name))),
            SessionFailureKind.ClosedByServer =>
                (closed, Known(rdp ? L.Tr("“{0}” ended the session.", name) : L.Tr("“{0}” ended screen sharing.", name))),
            SessionFailureKind.TakenOver =>
                (closed, Known(rdp
                    ? L.Tr("Another client took over this connection.")
                    : L.Tr("Another Open Screen Sharing client took over this connection."))),
            SessionFailureKind.ConnectionLost or SessionFailureKind.Ended or SessionFailureKind.DrawingFailed =>
                (closed, null),
            SessionFailureKind.CertificateChanged =>
                (L.Tr("Can’t Verify Identity"), rdp
                    ? L.Tr("“{0}” presented a different certificate than last time. If the computer wasn’t reinstalled and didn’t renew its certificate, another device may be pretending to be it.", name)
                    : L.Tr("“{0}” has a different key than last time. If the Mac wasn’t reinstalled, another device may be pretending to be it.", name)),
            SessionFailureKind.UnverifiedServer =>
                (L.Tr("Can’t Verify Identity"),
                    L.Tr("“{0}” only supports an older sign-in method. If another device is pretending to be it, that device could see your password.", name)),
            SessionFailureKind.HighPerformance => failure.MediaKind switch
            {
                MediaFailureKind.Busy =>
                    (L.Tr("Screen Sharing Busy"),
                        Known(L.Tr("Another device is using Apple VNC. Apple VNC has no built-in way to take over, but if the other device is also running Open Screen Sharing, it can be taken over automatically through an extension protocol."))),
                MediaFailureKind.Unsupported when !failure.MediaStarted =>
                    (failed, Known(L.Tr("“{0}” doesn’t support High Performance.", name))),
                _ => (failure.MediaStarted ? closed : failed, null),
            },
            _ => (failed, null),
        };
    }

    public static string IncorrectCredentialsMessage(bool asksForUsername) =>
        asksForUsername ? L.Tr("The user name or password is incorrect.") : L.Tr("The password is incorrect.");

    public static AlertState Alert(
        this SessionFailure failure,
        string name,
        RemoteProtocol remoteProtocol,
        string? closeLabel = null,
        Action? onClose = null)
    {
        var (title, reason) = failure.Presentation(name, remoteProtocol);
        if (reason is null)
        {
            return AlertState.Failure(title, failure.Message, closeLabel, onClose);
        }
        return new AlertState(
            title,
            reason,
            [new AlertAction(closeLabel ?? L.Tr("OK"), AlertRole.Cancel, IsDefault: true, Perform: onClose)]);
    }

    public static AlertState SessionAlert(this SessionFailure failure, SessionController controller, Action onClose)
    {
        var remoteProtocol = controller.Route.RemoteProtocol;
        Action? connectAnyway = failure.Kind switch
        {
            SessionFailureKind.CertificateChanged => () => controller.TrustCertificate(failure.Fingerprint),
            SessionFailureKind.UnverifiedServer => controller.AllowUnverifiedLogin,
            _ => null,
        };
        if (connectAnyway is null)
        {
            var closeLabel = failure.Kind == SessionFailureKind.TakenOver ? L.Tr("OK") : L.Tr("Close");
            return failure.Alert(controller.Title, remoteProtocol, closeLabel, onClose);
        }
        var (title, reason) = failure.Presentation(controller.Title, remoteProtocol);
        return new AlertState(
            title,
            reason ?? failure.Message,
            [
                new AlertAction(L.Tr("Connect Anyway"), Perform: connectAnyway),
                new AlertAction(L.Tr("Close"), AlertRole.Cancel, IsDefault: true, Perform: onClose),
            ]);
    }

    public static AlertState Alert(this SessionChoicePrompt prompt, SessionController controller, Action onClose)
    {
        var sharesOwnDisplay = controller.LoginName is { Length: > 0 } login &&
                               string.Equals(prompt.ConsoleUser, login, StringComparison.OrdinalIgnoreCase);

        var message = "";
        if (sharesOwnDisplay)
        {
            message = L.Tr("Your account is logged in at “{0}”.", controller.Title);
        }
        else if (!string.IsNullOrEmpty(prompt.ConsoleUser))
        {
            message = L.Tr("“{0}” is logged in at “{1}”.", prompt.ConsoleUser, controller.Title);
        }

        var actions = new List<AlertAction>(3);
        if (prompt.AllowsOwnSession)
        {
            actions.Add(new AlertAction(
                L.Tr("Log In to Your Own Session"),
                IsDefault: true,
                Perform: () => controller.AnswerSessionChoice(SessionChoice.OwnSession)));
        }
        if (prompt.AllowsShareConsole)
        {
            actions.Add(new AlertAction(
                sharesOwnDisplay ? L.Tr("Share the Screen") : L.Tr("Ask to Share Their Screen"),
                IsDefault: !prompt.AllowsOwnSession,
                Perform: () => controller.AnswerSessionChoice(SessionChoice.ShareConsole)));
        }
        actions.Add(new AlertAction(
            L.Tr("Cancel"),
            AlertRole.Cancel,
            Perform: () =>
            {
                controller.AnswerSessionChoice(SessionChoice.Cancel);
                onClose();
            }));

        return new AlertState(L.Tr("Choose Session"), message, actions);
    }
}

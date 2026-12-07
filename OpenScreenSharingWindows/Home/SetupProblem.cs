using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Io.Nekohasekai.ScreenSharing.SessionUI;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed record SetupProblem(string Summary, string Detail = "")
{
    public static SetupProblem From(
        SessionFailure failure,
        string computerName,
        RemoteProtocol remoteProtocol,
        bool asksForUsername)
    {
        if (failure.Kind == SessionFailureKind.AuthenticationFailed)
        {
            return new SetupProblem(SessionAlerts.IncorrectCredentialsMessage(asksForUsername), failure.Message);
        }
        var (_, reason) = failure.Presentation(computerName, remoteProtocol);
        return reason is not null
            ? new SetupProblem(reason)
            : new SetupProblem(L.Tr("Connection failed."), failure.Message);
    }
}

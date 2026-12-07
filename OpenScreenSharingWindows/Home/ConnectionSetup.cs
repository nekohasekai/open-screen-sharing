using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed class ConnectionSetup(RemoteLink? link)
{
    public RemoteLink? Link { get; } = link;

    public SessionLaunchRequest? Launch { get; private set; }

    public void ShowAddresses(SheetDialog sheet, SessionLaunchRequest signedIn)
    {
        var computer = signedIn.Computer;
        var endpoints = computer.Endpoints.ToList();
        sheet.Push(typeof(AddressesPage), new AddressesContext(
            endpoints,
            computer.DisplayName,
            computer.RemoteProtocol,
            computer.UsesHighPerformance,
            computer.TrustedFingerprint,
            signedIn.Credentials,
            Next: () => sheet.Push(typeof(ComputerEditorPage), new ComputerEditorContext(
                computer.WithEndpoints(endpoints),
                Connect: saved => Launch = signedIn with { Computer = saved }))));
    }
}

public sealed record NewComputerDraft(
    string Name,
    string? Model,
    ProbedServer Server,
    string Username = "",
    string Password = "")
{
    public SessionLaunchRequest SignedIn(SessionCredentials credentials, LoginCheckResult check)
    {
        var account = credentials.AccountInfo;
        var computer = new Computer(
            Name,
            Server.Address,
            Server.RemoteProtocol,
            account?.Username ?? "")
            .WithNetworkConfiguration(NetworkConfiguration.DefaultConfiguration(Server.Address.Kind)) with
        {
            Password = account?.Password ?? "",
            Authenticates = account is not null,
            Model = Model ?? "",
            TrustedFingerprint = string.IsNullOrEmpty(check.Fingerprint) ? Server.Fingerprint : check.Fingerprint,
            UsesHighPerformance = check.SupportsHighPerformance,
        };
        return new SessionLaunchRequest(computer, Credentials: credentials, Server: Server.Authentication);
    }
}

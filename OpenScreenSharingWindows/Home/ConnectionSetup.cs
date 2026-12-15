using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed class ConnectionSetup(RemoteLink? link)
{
    public RemoteLink? Link { get; } = link;

    public SessionRoute? Launch { get; private set; }

    public void ShowAddresses(SheetDialog sheet, NewComputerDraft draft, SessionCredentials credentials, LoginCheck check)
    {
        var computer = draft.SignedIn(credentials, check);
        var endpoints = computer.Endpoints.ToList();
        sheet.Push(typeof(AddressesPage), new AddressesContext(
            endpoints,
            computer.DisplayName,
            computer.RemoteProtocol,
            computer.UsesHighPerformance,
            computer.TrustedFingerprint,
            credentials,
            Next: () => sheet.Push(typeof(ComputerEditorPage), new ComputerEditorContext(
                computer.WithEndpoints(endpoints),
                Connect: saved => Launch = new SessionRoute(saved) with { Credentials = credentials, Server = draft.Server.Authentication }))));
    }
}

public sealed record NewComputerDraft(
    string Name,
    string? Model,
    ProbedServer Server,
    string Username = "",
    string Password = "")
{
    public Computer SignedIn(SessionCredentials credentials, LoginCheck check)
    {
        var account = credentials as SessionCredentials.Account;
        return new Computer(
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
    }
}

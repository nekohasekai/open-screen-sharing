using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed record SessionRoute(
    Guid ComputerID,
    string Name,
    ComputerAddress Address,
    RemoteProtocol RemoteProtocol,
    string? Username,
    SessionCredentials? Credentials,
    ServerAuthentication? Server,
    string? Model,
    bool UsesHighPerformance)
{
    public static SessionRoute FromRequest(SessionLaunchRequest request)
    {
        var computer = request.Computer;
        return new SessionRoute(
            ComputerID: computer.Id,
            Name: computer.DisplayName,
            Address: computer.Address,
            RemoteProtocol: computer.RemoteProtocol,
            Username: request.Username ?? (string.IsNullOrEmpty(computer.Username) ? null : computer.Username),
            Credentials: request.Credentials,
            Server: request.Server,
            Model: string.IsNullOrWhiteSpace(computer.Model) ? null : computer.Model.Trim(),
            UsesHighPerformance: computer.UsesHighPerformance);
    }

    public RemotePlatform? KnownPlatform =>
        RemoteProtocol == RemoteProtocol.Rdp
            ? RemotePlatform.Pc
            : UsesHighPerformance ||
              Model?.StartsWith("Mac", StringComparison.Ordinal) == true ||
              Model?.StartsWith("iMac", StringComparison.Ordinal) == true
                ? RemotePlatform.Mac
                : null;
}

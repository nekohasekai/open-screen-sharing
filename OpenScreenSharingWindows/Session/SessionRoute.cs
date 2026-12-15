using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed record SessionRoute(
    Guid ComputerId,
    string Name,
    ComputerAddress Address,
    RemoteProtocol RemoteProtocol,
    string? Username,
    SessionCredentials? Credentials,
    ServerAuthentication? Server,
    string? Model,
    bool UsesHighPerformance)
{
    public SessionRoute(Computer computer)
        : this(
            ComputerId: computer.Id,
            Name: computer.DisplayName,
            Address: computer.Address,
            RemoteProtocol: computer.RemoteProtocol,
            Username: string.IsNullOrEmpty(computer.Username) ? null : computer.Username,
            Credentials: null,
            Server: null,
            Model: string.IsNullOrWhiteSpace(computer.Model) ? null : computer.Model.Trim(),
            UsesHighPerformance: computer.UsesHighPerformance)
    {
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

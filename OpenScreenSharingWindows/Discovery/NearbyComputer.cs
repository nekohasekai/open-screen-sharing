using System.Net;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Discovery;

public sealed record NearbyComputer(
    string Name,
    RemoteProtocol RemoteProtocol,
    string? HostName,
    string? Host,
    int? Port,
    string? Model,
    IReadOnlySet<IPAddress> Addresses)
{
    public string Id => $"{RemoteProtocol}:{Name}";

    public ComputerAddress? Address => Host is not null && Port is { } port ? new ComputerAddress(Host, port) : null;
}

using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class EndpointItem
{
    public EndpointItem(ComputerEndpoint endpoint, RemoteProtocol remoteProtocol, bool usesHighPerformance)
    {
        Endpoint = endpoint;
        Title = endpoint.Address.Description(remoteProtocol.DefaultPort());
        Summary = NetworkSummary(endpoint, usesHighPerformance);
        IsTailscale = endpoint.Address.Kind == AddressKind.Tailscale;
        var isLocal = usesHighPerformance
            ? endpoint.NetworkConfiguration.Quality == NetworkQuality.LocalNetwork
            : endpoint.Address.Kind == AddressKind.PrivateNetwork;
        Glyph = isLocal ? AppIcons.Wifi4 : AppIcons.Globe;
    }

    public ComputerEndpoint Endpoint { get; }

    public string Title { get; }

    public string Summary { get; }

    public bool IsTailscale { get; }

    public string Glyph { get; }

    private static string NetworkSummary(ComputerEndpoint endpoint, bool usesHighPerformance)
    {
        var isTailscale = endpoint.Address.Kind == AddressKind.Tailscale;
        var network = endpoint.NetworkConfiguration;
        if (!usesHighPerformance)
        {
            return endpoint.Address.Kind switch
            {
                AddressKind.PrivateNetwork => L.Tr("Local Network"),
                AddressKind.Tailscale => "Tailscale",
                _ => L.Tr("Internet"),
            };
        }
        string[] parts = network switch
        {
            { Quality: NetworkQuality.LocalNetwork } => [L.Tr("Local Network")],
            { InternetHighDefinition: true } => [L.Tr("High Definition"), L.Tr("{0} Mbps", network.BandwidthMbps)],
            _ => [L.Tr("Internet")],
        };
        if (isTailscale)
        {
            parts = ["Tailscale", .. parts];
        }
        else if (network is { Quality: not NetworkQuality.LocalNetwork, InternetHighDefinition: true })
        {
            parts = [L.Tr("Internet"), .. parts];
        }
        return string.Join(" · ", parts);
    }
}

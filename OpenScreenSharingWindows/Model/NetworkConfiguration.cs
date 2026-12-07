using System.Text.Json.Serialization;

namespace Io.Nekohasekai.ScreenSharing.Model;

[JsonConverter(typeof(CamelCaseEnumJsonConverter<NetworkQuality>))]
public enum NetworkQuality
{
    LocalNetwork,
    // The mode-5 reply sets 6 Mbit/s maximum and 0.333 minimum (observed on iPad17,1, iPadOS 27.2 24B5099f).
    Internet,
}

public enum ChromaSampling
{
    Yuv420,
    Yuv444,
}

public sealed record NetworkConfiguration(
    NetworkQuality Quality = NetworkQuality.LocalNetwork,
    bool InternetHighDefinition = false,
    int InternetBandwidthMbps = NetworkConfiguration.DefaultBandwidthMbps)
{
    public const int MinBandwidthMbps = 5;
    public const int MaxBandwidthMbps = 60;
    public const int DefaultBandwidthMbps = 15;

    public static NetworkConfiguration DefaultConfiguration(AddressKind kind) =>
        kind switch
        {
            AddressKind.PrivateNetwork => new NetworkConfiguration(NetworkQuality.LocalNetwork),
            AddressKind.Tailscale => new NetworkConfiguration(NetworkQuality.Internet, InternetHighDefinition: true, DefaultBandwidthMbps),
            _ => new NetworkConfiguration(NetworkQuality.Internet),
        };

    public bool UsesCoreDevice => Quality == NetworkQuality.Internet && !InternetHighDefinition;

    public int Bands => Quality == NetworkQuality.LocalNetwork ? 4 : 1;

    public bool SchedulesPresentation => Quality == NetworkQuality.LocalNetwork;

    public int BandwidthMbps => Math.Clamp(InternetBandwidthMbps, MinBandwidthMbps, MaxBandwidthMbps);

    public long MaximumBitrate =>
        Quality == NetworkQuality.Internet && InternetHighDefinition ? BandwidthMbps * 1_000_000L : 0L;

    // Mode 5 negotiated 4:2:0 (observed on iPad17,1, iPadOS 27.2 24B5099f).
    public ChromaSampling Chroma => UsesCoreDevice ? ChromaSampling.Yuv420 : ChromaSampling.Yuv444;
}

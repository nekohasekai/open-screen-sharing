using System.Text.Json.Serialization;
using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Model;

public enum RemoteProtocol
{
    Vnc,
    Rdp,
}

public static class RemoteProtocolExtensions
{
    public static int DefaultPort(this RemoteProtocol remoteProtocol) =>
        remoteProtocol switch
        {
            RemoteProtocol.Rdp => 3389,
            _ => ComputerAddress.DefaultPort,
        };
}

public enum SessionQuality
{
    Adaptive,
    Full,
}

public static class SessionQualityExtensions
{
    public static string Title(this SessionQuality quality) =>
        quality switch
        {
            SessionQuality.Full => L.Tr("Full Quality"),
            _ => L.Tr("Adaptive Quality"),
        };
}

public sealed record DeviceInfo(string Model, string EnclosureColor = "");

public abstract record DisplaySelection
{
    private DisplaySelection()
    {
    }

    public sealed record AllDisplays : DisplaySelection;

    public sealed record SingleDisplay(long Id) : DisplaySelection;

    public static DisplaySelection All { get; } = new AllDisplays();
}

public readonly record struct WindowSize(double Width, double Height);

public sealed record SessionMemory(
    SessionQuality Quality = SessionQuality.Adaptive,
    bool Observes = false,
    bool SharesClipboard = true,
    double ResolutionScale = SessionMemory.DefaultResolutionScale,
    DisplaySelection? Display = null,
    bool UsesHDR = false,
    bool ReceivesAudio = true,
    bool SendsAudio = false,
    WindowSize? WindowSize = null,
    bool LocksPointer = false,
    bool UsesNativeTouch = true)
{
    public const double DefaultResolutionScale = 1.0;
}

public sealed record StoredEndpoint
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Host { get; init; } = "";

    public int Port { get; init; } = ComputerAddress.DefaultPort;

    public NetworkQuality Quality { get; init; } = NetworkQuality.LocalNetwork;

    public bool InternetHighDefinition { get; init; }

    public int InternetBandwidthMbps { get; init; } = NetworkConfiguration.DefaultBandwidthMbps;

    [JsonConstructor]
    public StoredEndpoint()
    {
    }

    public StoredEndpoint(ComputerEndpoint endpoint, Guid primaryId)
    {
        Id = endpoint.Id == primaryId ? Guid.NewGuid() : endpoint.Id;
        Host = endpoint.Address.Host;
        Port = endpoint.Address.Port;
        Quality = endpoint.NetworkConfiguration.Quality;
        InternetHighDefinition = endpoint.NetworkConfiguration.InternetHighDefinition;
        InternetBandwidthMbps = endpoint.NetworkConfiguration.InternetBandwidthMbps;
    }

    [JsonIgnore]
    public ComputerEndpoint Endpoint =>
        new(
            Id,
            new ComputerAddress(Host, Port),
            new NetworkConfiguration(Quality, InternetHighDefinition, InternetBandwidthMbps));
}

public sealed record ComputerEndpoint(
    Guid Id,
    ComputerAddress Address,
    NetworkConfiguration NetworkConfiguration);

public sealed record Computer
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public string Host { get; init; } = "";
    public int Port { get; init; } = ComputerAddress.DefaultPort;
    public string Username { get; init; } = "";
    public string Password { get; init; } = "";
    public bool Authenticates { get; init; }
    public string Model { get; init; } = "";
    public string EnclosureColor { get; init; } = "";
    public DateTimeOffset? LastConnected { get; init; }
    public byte[]? Thumbnail { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public bool UsesHighPerformance { get; init; }
    public NetworkQuality NetworkQuality { get; init; } = NetworkQuality.LocalNetwork;
    public bool InternetHighDefinition { get; init; }
    public int InternetBandwidthMbps { get; init; } = NetworkConfiguration.DefaultBandwidthMbps;
    public IReadOnlyList<StoredEndpoint> AdditionalEndpoints { get; init; } = [];
    public RemoteProtocol RemoteProtocol { get; init; } = RemoteProtocol.Vnc;
    public string TrustedFingerprint { get; init; } = "";
    public bool KeepsAlive { get; init; }
    public bool DisablesUDP { get; init; }
    public bool ReversesScrolling { get; init; }
    public SessionQuality Quality { get; init; } = SessionQuality.Adaptive;
    public bool Observes { get; init; }
    public bool SharesClipboard { get; init; } = true;
    public double ResolutionScale { get; init; } = SessionMemory.DefaultResolutionScale;
    public long DisplayID { get; init; } = -1;
    public bool UsesHDR { get; init; }
    public bool ReceivesAudio { get; init; } = true;
    public bool SendsAudio { get; init; }
    public IReadOnlyList<string> KeyboardSources { get; init; } = [];
    public double WindowWidth { get; init; }
    public double WindowHeight { get; init; }
    public bool LocksPointer { get; init; }
    public bool UsesNativeTouch { get; init; } = true;
    internal UndecryptablePassword? UndecryptablePassword { get; init; }

    public Computer()
    {
    }

    public Computer(
        string name,
        ComputerAddress address,
        RemoteProtocol remoteProtocol = RemoteProtocol.Vnc,
        string username = "")
    {
        Name = name;
        Host = address.Host;
        Port = address.Port;
        RemoteProtocol = remoteProtocol;
        Username = username;
    }

    public NetworkConfiguration NetworkConfiguration =>
        new(NetworkQuality, InternetHighDefinition, InternetBandwidthMbps);

    public Computer WithNetworkConfiguration(NetworkConfiguration configuration) =>
        this with
        {
            NetworkQuality = configuration.Quality,
            InternetHighDefinition = configuration.InternetHighDefinition,
            InternetBandwidthMbps = configuration.InternetBandwidthMbps,
        };

    public DisplaySelection? DisplaySelection =>
        DisplayID switch
        {
            0 => DisplaySelection.All,
            >= 1 => new DisplaySelection.SingleDisplay(DisplayID),
            _ => null,
        };

    public ComputerAddress Address => new(Host, Port);

    public IReadOnlyList<ComputerEndpoint> Endpoints
    {
        get
        {
            var list = new List<ComputerEndpoint>(1 + AdditionalEndpoints.Count)
            {
                new(Id, Address, NetworkConfiguration),
            };
            foreach (var extra in AdditionalEndpoints)
            {
                list.Add(extra.Endpoint);
            }
            return list;
        }
    }

    public Computer WithEndpoints(IReadOnlyList<ComputerEndpoint> endpoints)
    {
        if (endpoints.Count == 0)
        {
            return this;
        }
        var first = endpoints[0];
        var extras = new List<StoredEndpoint>(Math.Max(0, endpoints.Count - 1));
        for (var i = 1; i < endpoints.Count; i++)
        {
            extras.Add(new StoredEndpoint(endpoints[i], Id));
        }
        return WithNetworkConfiguration(first.NetworkConfiguration) with
        {
            Host = first.Address.Host,
            Port = first.Address.Port,
            AdditionalEndpoints = extras,
        };
    }

    public string AddressDescription => Address.Description(RemoteProtocol.DefaultPort());

    public string DisplayName => string.IsNullOrEmpty(Name) ? AddressDescription : Name;

    public DeviceAppearance Device => new(Model, EnclosureColor);

    public SessionMemory Memory =>
        new(
            Quality: Quality,
            Observes: Observes,
            SharesClipboard: SharesClipboard,
            ResolutionScale: ResolutionScale,
            Display: DisplaySelection,
            UsesHDR: UsesHDR,
            ReceivesAudio: ReceivesAudio,
            SendsAudio: SendsAudio,
            WindowSize: WindowWidth > 0 && WindowHeight > 0 ? new WindowSize(WindowWidth, WindowHeight) : null,
            LocksPointer: LocksPointer,
            UsesNativeTouch: UsesNativeTouch);

    public Computer Remember(SessionMemory memory) =>
        this with
        {
            Quality = memory.Quality,
            Observes = memory.Observes,
            SharesClipboard = memory.SharesClipboard,
            ResolutionScale = memory.ResolutionScale,
            DisplayID = memory.Display switch
            {
                DisplaySelection.AllDisplays => 0,
                DisplaySelection.SingleDisplay single => single.Id,
                _ => -1,
            },
            UsesHDR = memory.UsesHDR,
            ReceivesAudio = memory.ReceivesAudio,
            SendsAudio = memory.SendsAudio,
            WindowWidth = memory.WindowSize?.Width ?? 0,
            WindowHeight = memory.WindowSize?.Height ?? 0,
            LocksPointer = memory.LocksPointer,
            UsesNativeTouch = memory.UsesNativeTouch,
        };

    public Computer Apply(DeviceInfo device) =>
        this with
        {
            Model = device.Model,
            EnclosureColor = string.IsNullOrEmpty(device.EnclosureColor) ? EnclosureColor : device.EnclosureColor,
        };

    public bool Equals(Computer? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }
        if (other is null)
        {
            return false;
        }
        return Id == other.Id &&
               Name == other.Name &&
               Host == other.Host &&
               Port == other.Port &&
               Username == other.Username &&
               Password == other.Password &&
               Authenticates == other.Authenticates &&
               Model == other.Model &&
               EnclosureColor == other.EnclosureColor &&
               LastConnected == other.LastConnected &&
               CreatedAt == other.CreatedAt &&
               UsesHighPerformance == other.UsesHighPerformance &&
               NetworkQuality == other.NetworkQuality &&
               InternetHighDefinition == other.InternetHighDefinition &&
               InternetBandwidthMbps == other.InternetBandwidthMbps &&
               AdditionalEndpoints.SequenceEqual(other.AdditionalEndpoints) &&
               RemoteProtocol == other.RemoteProtocol &&
               TrustedFingerprint == other.TrustedFingerprint &&
               KeepsAlive == other.KeepsAlive &&
               DisablesUDP == other.DisablesUDP &&
               ReversesScrolling == other.ReversesScrolling &&
               Quality == other.Quality &&
               Observes == other.Observes &&
               SharesClipboard == other.SharesClipboard &&
               ResolutionScale.Equals(other.ResolutionScale) &&
               DisplayID == other.DisplayID &&
               UsesHDR == other.UsesHDR &&
               ReceivesAudio == other.ReceivesAudio &&
               SendsAudio == other.SendsAudio &&
               KeyboardSources.SequenceEqual(other.KeyboardSources) &&
               WindowWidth.Equals(other.WindowWidth) &&
               WindowHeight.Equals(other.WindowHeight) &&
               LocksPointer == other.LocksPointer &&
               UsesNativeTouch == other.UsesNativeTouch &&
               ThumbnailsEqual(Thumbnail, other.Thumbnail);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Id);
        hash.Add(Name);
        hash.Add(Host);
        hash.Add(Port);
        hash.Add(Username);
        hash.Add(Authenticates);
        hash.Add(Model);
        hash.Add(EnclosureColor);
        hash.Add(LastConnected);
        hash.Add(CreatedAt);
        hash.Add(UsesHighPerformance);
        hash.Add(NetworkQuality);
        hash.Add(InternetHighDefinition);
        hash.Add(InternetBandwidthMbps);
        hash.Add(RemoteProtocol);
        hash.Add(TrustedFingerprint);
        hash.Add(Quality);
        hash.Add(Observes);
        hash.Add(SharesClipboard);
        hash.Add(ResolutionScale);
        hash.Add(DisplayID);
        hash.Add(UsesHDR);
        hash.Add(ReceivesAudio);
        hash.Add(SendsAudio);
        hash.Add(LocksPointer);
        hash.Add(UsesNativeTouch);
        return hash.ToHashCode();
    }

    private static bool ThumbnailsEqual(byte[]? left, byte[]? right) =>
        ReferenceEquals(left, right) || (left is not null && right is not null && left.AsSpan().SequenceEqual(right));
}

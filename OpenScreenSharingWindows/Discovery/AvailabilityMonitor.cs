using System.Net;
using System.Net.NetworkInformation;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Discovery;

// With its blacklist enabled, TigerVNC counts banner-only connections until authentication succeeds
// (tigervnc 086c692, common/rfb/Blacklist.cxx:52-89, common/rfb/VNCServerST.cxx:141-161,
// common/rfb/VNCServerST.cxx:741-745).
public sealed class AvailabilityMonitor
{
    private const string PingedServersKey = "availabilityPingedServers";
    private static readonly TimeSpan LocalRefreshInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RemoteRefreshInterval = TimeSpan.FromSeconds(5);

    public static AvailabilityMonitor Shared { get; } = new();

    private readonly Lock _gate = new();
    private readonly Lock _pingedServersGate = new();
    private readonly Dictionary<ComputerAddress, ComputerAvailability> _availability = [];
    private readonly Dictionary<ComputerAddress, CancellationTokenSource> _probes = [];
    private readonly HashSet<string> _pingedServers;

    private Dictionary<ComputerAddress, RemoteProtocol> _servers = [];
    private int _activeClients;

    private AvailabilityMonitor()
    {
        _pingedServers = new HashSet<string>(
            PreferenceStore.Shared.Value(PingedServersKey, ModelJsonContext.Default.ListString) ?? [],
            StringComparer.Ordinal);
        NearbyBrowser.Shared.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        ComputerStore.Shared.ComputersChanged += (_, computers) => Update(computers);
        Update(ComputerStore.Shared.Computers);
    }

    public event EventHandler? Changed;

    public ComputerAvailability AvailabilityOf(Computer computer)
    {
        var hasUnknown = false;
        foreach (var endpoint in computer.Endpoints)
        {
            var availability = computer.RemoteProtocol == RemoteProtocol.Vnc
                ? BrowsedAvailability(endpoint.Address)
                : ComputerAvailability.Unknown;
            if (availability == ComputerAvailability.Unknown)
            {
                lock (_gate)
                {
                    availability = _availability.GetValueOrDefault(endpoint.Address);
                }
            }
            switch (availability)
            {
                case ComputerAvailability.Available:
                    return ComputerAvailability.Available;
                case ComputerAvailability.Unknown:
                    hasUnknown = true;
                    break;
            }
        }
        return hasUnknown ? ComputerAvailability.Unknown : ComputerAvailability.Unavailable;
    }

    public void Start()
    {
        NearbyBrowser.Shared.Start();
        lock (_gate)
        {
            if (++_activeClients != 1)
            {
                return;
            }
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
            foreach (var (address, protocol) in _servers)
            {
                StartProbeLocked(address, protocol);
            }
        }
    }

    public void Stop()
    {
        var cleared = false;
        lock (_gate)
        {
            if (--_activeClients == 0)
            {
                NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
                NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
                foreach (var address in _probes.Keys.ToArray())
                {
                    CancelProbeLocked(address);
                }
                cleared = _availability.Count > 0;
                _availability.Clear();
            }
        }
        NearbyBrowser.Shared.Stop();
        if (cleared)
        {
            UiDispatcher.Post(() => Changed?.Invoke(this, EventArgs.Empty));
        }
    }

    private void Update(IReadOnlyList<Computer> computers)
    {
        var servers = new Dictionary<ComputerAddress, RemoteProtocol>();
        foreach (var computer in computers)
        {
            foreach (var endpoint in computer.Endpoints)
            {
                servers.TryAdd(endpoint.Address, computer.RemoteProtocol);
            }
        }

        var changed = false;
        lock (_gate)
        {
            foreach (var removed in _servers.Keys.Where(address => !servers.ContainsKey(address)).ToArray())
            {
                CancelProbeLocked(removed);
                changed |= _availability.Remove(removed);
            }
            var updated = servers
                .Where(entry => !_servers.TryGetValue(entry.Key, out var existing) || existing != entry.Value)
                .ToArray();
            _servers = servers;
            if (_activeClients > 0)
            {
                foreach (var (address, protocol) in updated)
                {
                    changed |= _availability.Remove(address);
                    StartProbeLocked(address, protocol);
                }
            }
        }
        if (changed)
        {
            UiDispatcher.Post(() => Changed?.Invoke(this, EventArgs.Empty));
        }
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (_activeClients == 0)
            {
                return;
            }
            foreach (var (address, protocol) in _servers)
            {
                StartProbeLocked(address, protocol);
            }
        }
    }

    private void StartProbeLocked(ComputerAddress address, RemoteProtocol protocol)
    {
        CancelProbeLocked(address);
        var cts = new CancellationTokenSource();
        _probes[address] = cts;
        var cancellationToken = cts.Token;
        _ = Task.Run(() => PollAsync(address, protocol, cancellationToken));
    }

    private void CancelProbeLocked(ComputerAddress address)
    {
        if (_probes.Remove(address, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private async Task PollAsync(ComputerAddress address, RemoteProtocol protocol, CancellationToken cancellationToken)
    {
        var interval = address.Kind == AddressKind.PrivateNetwork ? LocalRefreshInterval : RemoteRefreshInterval;
        try
        {
            while (true)
            {
                var result = await CheckAsync(address, protocol, cancellationToken).ConfigureAwait(false);
                bool changed;
                lock (_gate)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                    changed = _availability.GetValueOrDefault(address) != result;
                    if (result == ComputerAvailability.Unknown)
                    {
                        _availability.Remove(address);
                    }
                    else
                    {
                        _availability[address] = result;
                    }
                }
                if (changed)
                {
                    UiDispatcher.Post(() => Changed?.Invoke(this, EventArgs.Empty));
                }
                await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<ComputerAvailability> CheckAsync(ComputerAddress address, RemoteProtocol protocol, CancellationToken cancellationToken)
    {
        if (!NetworkInterface.GetIsNetworkAvailable() &&
            !(NumericAddress.TryParse(address.Host, out var literal) && IPAddress.IsLoopback(literal)) &&
            !string.Equals(address.Host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return ComputerAvailability.Unavailable;
        }

        if (protocol == RemoteProtocol.Rdp)
        {
            var answer = await AvailabilityProbe.CheckAsync(address, RemoteProtocol.Rdp, cancellationToken).ConfigureAwait(false);
            return answer == AvailabilityProbe.Answer.Nothing ? ComputerAvailability.Unavailable : ComputerAvailability.Available;
        }

        if (BrowsedAvailability(address) is not ComputerAvailability.Unknown and var browsed)
        {
            return browsed;
        }
        bool isPinged;
        lock (_pingedServersGate)
        {
            isPinged = _pingedServers.Contains(address.ServerKey);
        }
        if (isPinged)
        {
            return await PingProbe.CheckAsync(address.Host, cancellationToken).ConfigureAwait(false);
        }

        await AvailabilityProbe.WaitAfterVncSessionCloseAsync(cancellationToken).ConfigureAwait(false);
        if (BrowsedAvailability(address) is not ComputerAvailability.Unknown and var browsedAfterWait)
        {
            return browsedAfterWait;
        }

        switch (await AvailabilityProbe.CheckAsync(address, RemoteProtocol.Vnc, cancellationToken).ConfigureAwait(false))
        {
            case AvailabilityProbe.Answer.Mac:
                return ComputerAvailability.Available;
            case AvailabilityProbe.Answer.OtherServer:
                RememberPingedServer(address);
                return ComputerAvailability.Available;
            default:
                return ComputerAvailability.Unavailable;
        }
    }

    private static ComputerAvailability BrowsedAvailability(ComputerAddress address)
    {
        if (NearbyBrowser.Shared.HasCurrentService(address, RemoteProtocol.Vnc))
        {
            return ComputerAvailability.Available;
        }
        return address.IsLocal && NearbyBrowser.Shared.LacksHost(address)
            ? ComputerAvailability.Unavailable
            : ComputerAvailability.Unknown;
    }

    private void RememberPingedServer(ComputerAddress address)
    {
        lock (_pingedServersGate)
        {
            if (_pingedServers.Add(address.ServerKey))
            {
                PreferenceStore.Shared.Set(PingedServersKey, _pingedServers.Order(StringComparer.Ordinal).ToList(), ModelJsonContext.Default.ListString);
            }
        }
    }
}

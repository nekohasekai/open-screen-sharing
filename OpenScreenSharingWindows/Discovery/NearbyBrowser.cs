using System.Collections.Frozen;
using System.Net;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Discovery;

public sealed class NearbyBrowser
{
    public static NearbyBrowser Shared { get; } = new();

    private const string VncServiceName = "_rfb._tcp.local";

    // Windows advertises Delivery Optimization's peer cache on _dosvc._tcp by default, never Remote Desktop
    // (observed on Windows 11 26100 and 26200).
    private const string WindowsServiceName = "_dosvc._tcp.local";
    private const string DeviceInfoServiceName = "_device-info._tcp.local";

    private static readonly TimeSpan SearchPresentationDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ResolveTimeout = TimeSpan.FromSeconds(10);
    private static readonly Comparer<string> NaturalNameComparer = Comparer<string>.Create(Formatting.CompareNatural);

    private readonly Lock _gate = new();
    private readonly Timer _searchTimer;
    private readonly Dictionary<string, WindowsProbe> _windowsProbes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Lookup> _lookups = [];
    private readonly HashSet<RemoteProtocol> _respondedProtocols = [];

    private MulticastDnsClient? _client;
    private int _generation;
    private int _activeClients;
    private long _searchDeadline;
    private bool _changePending;

    private NearbyBrowser()
    {
        _searchTimer = new Timer(_ => OnSearchTimer());
    }

    public event EventHandler? Changed;

    public IReadOnlyList<NearbyComputer> Computers { get; private set; } = [];

    public string? Failure { get; private set; }

    public bool HasSearched { get; private set; }

    public void Start()
    {
        lock (_gate)
        {
            if (++_activeClients != 1)
            {
                return;
            }
            var client = new MulticastDnsClient(OnRecordsChanged);
            _client = client;
            client.Start();
            _generation = client.Generation;
            StartSearchLocked();
            RebuildLocked(client);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (--_activeClients != 0)
            {
                return;
            }
            _searchTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _client!.Dispose();
            _client = null;
            foreach (var probe in _windowsProbes.Values)
            {
                probe.Cancel();
            }
            _windowsProbes.Clear();
            _respondedProtocols.Clear();
            Computers = [];
            Failure = null;
            HasSearched = false;
            NotifyLocked();
        }
    }

    public async Task<ComputerAddress> ResolveAsync(string name, CancellationToken cancellationToken)
    {
        var lookup = new Lookup(DnsName.Service(name, VncServiceName));
        Start();
        try
        {
            lock (_gate)
            {
                _lookups.Add(lookup);
                RebuildLocked(_client!);
            }
            return await lookup.Result.Task.WaitAsync(ResolveTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new MessageError(L.Tr("Couldn’t find “{0}”.", name));
        }
        finally
        {
            lock (_gate)
            {
                _lookups.Remove(lookup);
            }
            Stop();
        }
    }

    public bool HasCurrentService(ComputerAddress address, RemoteProtocol remoteProtocol)
    {
        lock (_gate)
        {
            return IsPresentingLocked(remoteProtocol) && FindComputerLocked(address, remoteProtocol) is not null;
        }
    }

    public NearbyComputer? Computer(ComputerAddress address, RemoteProtocol remoteProtocol)
    {
        lock (_gate)
        {
            return FindComputerLocked(address, remoteProtocol);
        }
    }

    public bool LacksHost(ComputerAddress address)
    {
        lock (_gate)
        {
            return IsPresentingLocked(RemoteProtocol.Vnc) &&
                   !Computers.Any(c => c.RemoteProtocol == RemoteProtocol.Vnc && c.Host is null) &&
                   !Computers.Any(c => Matches(c, address));
        }
    }

    private bool IsPresentingLocked(RemoteProtocol remoteProtocol) =>
        _client is not null && Failure is null && HasSearched && _respondedProtocols.Contains(remoteProtocol);

    private NearbyComputer? FindComputerLocked(ComputerAddress address, RemoteProtocol remoteProtocol) =>
        Computers.FirstOrDefault(c =>
            c.RemoteProtocol == remoteProtocol &&
            (c.Port is null || c.Port == address.Port) &&
            Matches(c, address));

    private void StartSearchLocked()
    {
        _respondedProtocols.Clear();
        if (HasSearched)
        {
            HasSearched = false;
            NotifyLocked();
        }
        _searchDeadline = Environment.TickCount64 + (long)SearchPresentationDelay.TotalMilliseconds;
        _searchTimer.Change(SearchPresentationDelay, Timeout.InfiniteTimeSpan);
    }

    private void OnSearchTimer()
    {
        lock (_gate)
        {
            if (_client is null || HasSearched)
            {
                return;
            }
            var remaining = _searchDeadline - Environment.TickCount64;
            if (remaining > 0)
            {
                _searchTimer.Change(TimeSpan.FromMilliseconds(remaining), Timeout.InfiniteTimeSpan);
                return;
            }
            HasSearched = true;
            NotifyLocked();
        }
    }

    private void OnRecordsChanged(MulticastDnsClient client)
    {
        lock (_gate)
        {
            if (_client == client)
            {
                RebuildLocked(client);
            }
        }
    }

    private void RebuildLocked(MulticastDnsClient client)
    {
        if (client.Generation != _generation)
        {
            _generation = client.Generation;
            StartSearchLocked();
        }
        if (Failure != client.Failure)
        {
            Failure = client.Failure;
            NotifyLocked();
        }

        var snapshot = client.Snapshot();
        var questions = new List<MdnsQuestion>
        {
            new(VncServiceName, MulticastDnsClient.TypePtr),
            new(WindowsServiceName, MulticastDnsClient.TypePtr),
        };
        var macInstances = snapshot.Instances(VncServiceName);
        var windowsInstances = snapshot.Instances(WindowsServiceName);
        if ((macInstances.Count > 0 && _respondedProtocols.Add(RemoteProtocol.Vnc)) |
            (windowsInstances.Count > 0 && _respondedProtocols.Add(RemoteProtocol.Rdp)))
        {
            NotifyLocked();
        }
        var previous = Computers.ToDictionary(c => c.Id);
        var computers = new List<NearbyComputer>();

        ResolvedService? Resolve(string serviceName)
        {
            questions.Add(new MdnsQuestion(serviceName, MulticastDnsClient.TypeSrv));
            var service = snapshot.Resolve(serviceName);
            if (service?.HostName is { } hostName)
            {
                questions.Add(new MdnsQuestion(hostName, MulticastDnsClient.TypeA));
                questions.Add(new MdnsQuestion(hostName, MulticastDnsClient.TypeAaaa));
            }
            return service;
        }

        bool IsOwn(string instance, ResolvedService? service) =>
            IsOwnHostName(instance) ||
            service is { Addresses.Count: > 0 } && service.Addresses.All(address => IPAddress.IsLoopback(address) || client.IsLocal(address));

        void Add(NearbyComputer computer) =>
            computers.Add(previous.TryGetValue(computer.Id, out var existing) && existing.Addresses.SetEquals(computer.Addresses)
                ? computer with { Addresses = existing.Addresses }
                : computer);

        foreach (var instance in macInstances)
        {
            var serviceName = DnsName.Service(instance, VncServiceName);
            // A Mac answered a named _device-info._tcp TXT query with its model while a service browse found nothing
            // (observed on macOS 27.0.1 26A434).
            var deviceInfoName = DnsName.Service(instance, DeviceInfoServiceName);
            questions.Add(new MdnsQuestion(serviceName, MulticastDnsClient.TypeTxt));
            questions.Add(new MdnsQuestion(deviceInfoName, MulticastDnsClient.TypeTxt));
            var service = Resolve(serviceName);
            if (IsOwn(instance, service))
            {
                continue;
            }
            Add(new NearbyComputer(
                instance,
                RemoteProtocol.Vnc,
                service?.HostName,
                service?.Host,
                service?.Port,
                snapshot.Model(serviceName) ?? snapshot.Model(deviceInfoName),
                service?.Addresses ?? FrozenSet<IPAddress>.Empty));
        }

        var probedInstances = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var instance in windowsInstances)
        {
            if (Resolve(DnsName.Service(instance, WindowsServiceName)) is not { } service || IsOwn(instance, service))
            {
                continue;
            }
            probedInstances.Add(instance);
            if (!_windowsProbes.TryGetValue(instance, out var probe) || probe.Host != service.Host)
            {
                probe?.Cancel();
                StartWindowsProbeLocked(instance, service.Host);
                continue;
            }
            if (probe.Reachable)
            {
                Add(new NearbyComputer(
                    instance,
                    RemoteProtocol.Rdp,
                    service.HostName,
                    service.Host,
                    RemoteProtocol.Rdp.DefaultPort(),
                    null,
                    service.Addresses));
            }
        }
        foreach (var removed in _windowsProbes.Keys.Where(name => !probedInstances.Contains(name)).ToArray())
        {
            _windowsProbes.Remove(removed, out var probe);
            probe!.Cancel();
        }

        foreach (var lookup in _lookups)
        {
            if (Resolve(lookup.ServiceName) is { } service)
            {
                lookup.Result.TrySetResult(new ComputerAddress(service.Host, service.Port));
            }
        }

        client.SetQuestions(questions);
        var sorted = computers.OrderBy(c => c.Name, NaturalNameComparer).ToArray();
        if (!Computers.SequenceEqual(sorted))
        {
            Computers = sorted;
            NotifyLocked();
        }
    }

    private void StartWindowsProbeLocked(string name, string host)
    {
        var probe = new WindowsProbe(host);
        _windowsProbes[name] = probe;
        var cancellationToken = probe.Cancellation.Token;
        _ = Task.Run(async () =>
        {
            var answer = await AvailabilityProbe.CheckAsync(
                new ComputerAddress(host, RemoteProtocol.Rdp.DefaultPort()),
                RemoteProtocol.Rdp,
                cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            lock (_gate)
            {
                if (!_windowsProbes.TryGetValue(name, out var current) || current != probe || _client is not { } client)
                {
                    return;
                }
                probe.Reachable = answer != AvailabilityProbe.Answer.Nothing;
                RebuildLocked(client);
            }
        });
    }

    private void NotifyLocked()
    {
        if (_changePending)
        {
            return;
        }
        _changePending = true;
        UiDispatcher.Post(() =>
        {
            lock (_gate)
            {
                _changePending = false;
            }
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    private static bool Matches(NearbyComputer computer, ComputerAddress address)
    {
        var target = NormalizeName(address.Host);
        if (computer.HostName is not null && NormalizeName(computer.HostName) == target)
        {
            return true;
        }
        if (computer.Host is not null && NormalizeName(computer.Host) == target)
        {
            return true;
        }
        if (NumericAddress.TryParse(address.Host, out var ip) &&
            computer.Addresses.Any(item => item.AddressFamily == ip.AddressFamily &&
                                           item.GetAddressBytes().AsSpan().SequenceEqual(ip.GetAddressBytes())))
        {
            return true;
        }
        return NormalizeName(computer.Name) == target || address.BonjourServiceName == computer.Name;
    }

    private static string NormalizeName(string host)
    {
        var value = host.ToLowerInvariant().TrimEnd('.');
        return value.EndsWith(".local", StringComparison.Ordinal) ? value[..^6] : value;
    }

    private static bool IsOwnHostName(string name)
    {
        var normalized = NormalizeName(name);
        return !string.IsNullOrEmpty(normalized) &&
               (normalized == NormalizeName(Environment.MachineName) || normalized == NormalizeName(DeviceModel.Name));
    }

    private sealed class Lookup(string serviceName)
    {
        public string ServiceName => serviceName;

        public TaskCompletionSource<ComputerAddress> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class WindowsProbe(string host)
    {
        public string Host => host;

        public CancellationTokenSource Cancellation { get; } = new();

        public bool Reachable { get; set; }

        public void Cancel()
        {
            Cancellation.Cancel();
            Cancellation.Dispose();
        }
    }
}

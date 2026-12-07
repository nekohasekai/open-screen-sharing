using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Io.Nekohasekai.ScreenSharing.Discovery;

internal readonly record struct MdnsQuestion(string Name, ushort Type);

internal sealed record MdnsRecord(
    string Name,
    ushort Type,
    string? Target = null,
    int Port = 0,
    IPAddress? Address = null,
    string? Model = null);

internal sealed class MulticastDnsClient : IDisposable
{
    public const ushort TypeA = 1;
    public const ushort TypePtr = 12;
    public const ushort TypeTxt = 16;
    public const ushort TypeAaaa = 28;
    public const ushort TypeSrv = 33;

    private const int MdnsPort = 5353;
    private const int MaxPacketSize = 1400;
    private const long InitialQueryInterval = 1000;
    private const long MaxQueryInterval = 60_000;
    private const long CacheFlushGrace = 1000;
    private static readonly IPAddress Group4 = IPAddress.Parse("224.0.0.251");
    private static readonly IPAddress Group6 = IPAddress.Parse("ff02::fb");
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CoalesceDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan NetworkChangeDelay = TimeSpan.FromSeconds(1);

    private static readonly IEqualityComparer<MdnsQuestion> QuestionComparer = EqualityComparer<MdnsQuestion>.Create(
        (left, right) => left.Type == right.Type && string.Equals(left.Name, right.Name, StringComparison.OrdinalIgnoreCase),
        question => HashCode.Combine(question.Type, StringComparer.OrdinalIgnoreCase.GetHashCode(question.Name)));

    private readonly Action<MulticastDnsClient> _changed;
    private readonly Lock _gate = new();
    private readonly Lock _refreshGate = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Timer _refreshTimer;
    private readonly Timer _changeTimer;
    private readonly Dictionary<string, Link> _links = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MdnsCacheEntry> _cache = new(StringComparer.Ordinal);
    private readonly Dictionary<MdnsQuestion, QuestionSchedule> _questions = new(QuestionComparer);
    private HashSet<IPAddress> _localAddresses = [];
    private bool _changePending;
    private bool _disposed;

    public MulticastDnsClient(Action<MulticastDnsClient> changed)
    {
        _changed = changed;
        _refreshTimer = new Timer(_ => RefreshLinks());
        _changeTimer = new Timer(_ =>
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
                _changePending = false;
            }
            _changed(this);
        });
    }

    public string? Failure { get; private set; }

    public int Generation { get; private set; }

    public void Start()
    {
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        _refreshTimer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        _ = TickAsync(_cts.Token);
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        lock (_gate)
        {
            _disposed = true;
            _cts.Cancel();
            _cts.Dispose();
            _refreshTimer.Dispose();
            _changeTimer.Dispose();
            foreach (var link in _links.Values)
            {
                link.Close();
            }
            _links.Clear();
            _cache.Clear();
        }
    }

    public bool IsLocal(IPAddress address)
    {
        lock (_gate)
        {
            return _localAddresses.Contains(address);
        }
    }

    public MdnsSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new MdnsSnapshot(_cache.Values.ToArray());
        }
    }

    public void SetQuestions(IReadOnlyCollection<MdnsQuestion> questions)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            var wanted = new HashSet<MdnsQuestion>(questions, QuestionComparer);
            foreach (var removed in _questions.Keys.Where(question => !wanted.Contains(question)).ToArray())
            {
                _questions.Remove(removed);
            }
            var now = Environment.TickCount64;
            var added = false;
            foreach (var question in wanted)
            {
                if (_questions.TryAdd(question, new QuestionSchedule(now, InitialQueryInterval)))
                {
                    added = true;
                }
            }
            if (added)
            {
                SendDueLocked(now);
            }
        }
    }

    private async Task TickAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TickInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                bool expired;
                lock (_gate)
                {
                    var now = Environment.TickCount64;
                    var stale = _cache.Where(entry => entry.Value.Expires <= now).Select(entry => entry.Key).ToArray();
                    foreach (var key in stale)
                    {
                        _cache.Remove(key);
                    }
                    expired = stale.Length > 0;
                    SendDueLocked(now);
                }
                if (expired)
                {
                    NotifyChanged();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void SendDueLocked(long now)
    {
        var due = new List<MdnsQuestion>();
        foreach (var (question, schedule) in _questions)
        {
            if (schedule.Next > now)
            {
                continue;
            }
            due.Add(question);
            schedule.Next = now + schedule.Interval;
            schedule.Interval = Math.Min(schedule.Interval * 2, MaxQueryInterval);
        }
        if (due.Count == 0)
        {
            return;
        }
        foreach (var packet in BuildQueries(due))
        {
            foreach (var link in _links.Values)
            {
                link.Send(packet);
            }
        }
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _refreshTimer.Change(NetworkChangeDelay, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void RefreshLinks()
    {
        lock (_refreshGate)
        {
            NetworkInterface[] interfaces;
            try
            {
                interfaces = NetworkInterface.GetAllNetworkInterfaces();
            }
            catch (NetworkInformationException error)
            {
                Trace.TraceWarning($"[discovery] list network interfaces: {error.Message}");
                return;
            }
            var localAddresses = new HashSet<IPAddress>();
            var candidates = new Dictionary<string, LinkConfiguration>(StringComparer.Ordinal);
            foreach (var nic in interfaces)
            {
                try
                {
                    localAddresses.UnionWith(nic.GetIPProperties().UnicastAddresses.Select(unicast => unicast.Address));
                    if (IsPhysical(nic) && LinkConfiguration.From(nic) is { } configuration &&
                        (configuration.IPv4 is not null || configuration.IPv6 is not null))
                    {
                        candidates[configuration.Key] = configuration;
                    }
                }
                catch (NetworkInformationException error)
                {
                    Trace.TraceWarning($"[discovery] read network interface {nic.Name}: {error.Message}");
                }
            }

            HashSet<string> existing;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
                existing = _links.Keys.ToHashSet(StringComparer.Ordinal);
            }

            var opened = new List<(string Key, Link Link)>();
            SocketException? failure = null;
            foreach (var (key, configuration) in candidates)
            {
                if (existing.Contains(key))
                {
                    continue;
                }
                var link = new Link(configuration);
                if (link.Open() is { } error)
                {
                    failure = error;
                    continue;
                }
                opened.Add((key, link));
            }

            lock (_gate)
            {
                if (_disposed)
                {
                    foreach (var (_, link) in opened)
                    {
                        link.Close();
                    }
                    return;
                }
                _localAddresses = localAddresses;
                var changed = false;
                foreach (var (key, link) in _links.Where(entry => !candidates.ContainsKey(entry.Key)).ToArray())
                {
                    link.Close();
                    _links.Remove(key);
                    foreach (var stale in _cache.Where(entry => entry.Value.Link == link.Index).Select(entry => entry.Key).ToArray())
                    {
                        _cache.Remove(stale);
                    }
                    changed = true;
                }
                foreach (var (key, link) in opened)
                {
                    _links[key] = link;
                    link.StartReceiving(this, _cts.Token);
                    changed = true;
                }

                Failure = _links.Count == 0 && failure is not null ? failure.Message : null;
                if (changed)
                {
                    Generation++;
                    var now = Environment.TickCount64;
                    foreach (var schedule in _questions.Values)
                    {
                        schedule.Next = now;
                        schedule.Interval = InitialQueryInterval;
                    }
                    SendDueLocked(now);
                }
            }
            NotifyChanged();
        }
    }

    private static bool IsPhysical(NetworkInterface nic) =>
        nic.OperationalStatus == OperationalStatus.Up &&
        nic.SupportsMulticast &&
        nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.Ethernet3Megabit
            or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx
            or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.Wireless80211;

    private void Receive(Link link, ReadOnlySpan<byte> packet, IPAddress sender)
    {
        if (!TryParseResponse(packet, out var records))
        {
            return;
        }
        var changed = false;
        lock (_gate)
        {
            if (_disposed || !_links.ContainsValue(link))
            {
                return;
            }
            var now = Environment.TickCount64;
            foreach (var (record, rdataKey, ttl, flush) in records)
            {
                var resolved = record.Address is { IsIPv6LinkLocal: true } address
                    ? record with { Address = new IPAddress(address.GetAddressBytes(), link.Index) }
                    : record;
                var prefix = $"{link.Index}|{resolved.Type}|{resolved.Name.ToLowerInvariant()}|";
                var key = prefix + rdataKey;
                if (ttl == 0)
                {
                    changed |= _cache.Remove(key);
                    continue;
                }
                if (flush)
                {
                    foreach (var stale in _cache
                                 .Where(entry => entry.Key.StartsWith(prefix, StringComparison.Ordinal) &&
                                                 entry.Key != key &&
                                                 entry.Value.Received < now - CacheFlushGrace)
                                 .Select(entry => entry.Key)
                                 .ToArray())
                    {
                        _cache.Remove(stale);
                        changed = true;
                    }
                }
                changed |= !_cache.TryGetValue(key, out var existing) || existing.Record != resolved || !existing.Sender.Equals(sender);
                _cache[key] = new MdnsCacheEntry(resolved, link.Index, sender, now + ttl * 1000L, now);
            }
        }
        if (changed)
        {
            NotifyChanged();
        }
    }

    private void NotifyChanged()
    {
        lock (_gate)
        {
            if (_changePending || _disposed)
            {
                return;
            }
            _changePending = true;
            _changeTimer.Change(CoalesceDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private static IEnumerable<byte[]> BuildQueries(IReadOnlyList<MdnsQuestion> questions)
    {
        var packet = new List<byte>(MaxPacketSize);
        var count = 0;
        foreach (var question in questions)
        {
            var encoded = EncodeQuestion(question);
            if (count > 0 && packet.Count + encoded.Length > MaxPacketSize)
            {
                yield return Finish(packet, count);
                packet.Clear();
                count = 0;
            }
            if (count == 0)
            {
                packet.AddRange(new byte[12]);
            }
            packet.AddRange(encoded);
            count++;
        }
        if (count > 0)
        {
            yield return Finish(packet, count);
        }

        static byte[] Finish(List<byte> packet, int count)
        {
            var bytes = packet.ToArray();
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4, 2), (ushort)count);
            return bytes;
        }
    }

    private static byte[] EncodeQuestion(MdnsQuestion question)
    {
        var encoded = new List<byte>(64);
        foreach (var label in DnsName.Split(question.Name))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            encoded.Add((byte)Math.Min(bytes.Length, 63));
            encoded.AddRange(bytes.Take(63));
        }
        encoded.Add(0);
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(tail[..2], question.Type);
        BinaryPrimitives.WriteUInt16BigEndian(tail[2..], 1);
        encoded.AddRange(tail);
        return encoded.ToArray();
    }

    private static bool TryParseResponse(
        ReadOnlySpan<byte> packet,
        out List<(MdnsRecord Record, string RdataKey, uint Ttl, bool Flush)> records)
    {
        records = [];
        if (packet.Length < 12 || (BinaryPrimitives.ReadUInt16BigEndian(packet[2..]) & 0x8000) == 0)
        {
            return false;
        }
        var questionCount = BinaryPrimitives.ReadUInt16BigEndian(packet[4..]);
        var recordCount = BinaryPrimitives.ReadUInt16BigEndian(packet[6..]) +
                          BinaryPrimitives.ReadUInt16BigEndian(packet[8..]) +
                          BinaryPrimitives.ReadUInt16BigEndian(packet[10..]);
        var offset = 12;
        for (var i = 0; i < questionCount; i++)
        {
            if (!TryReadName(packet, ref offset, out _) || offset + 4 > packet.Length)
            {
                return false;
            }
            offset += 4;
        }
        for (var i = 0; i < recordCount; i++)
        {
            if (!TryReadName(packet, ref offset, out var name) || offset + 10 > packet.Length)
            {
                return false;
            }
            var type = BinaryPrimitives.ReadUInt16BigEndian(packet[offset..]);
            var flush = (BinaryPrimitives.ReadUInt16BigEndian(packet[(offset + 2)..]) & 0x8000) != 0;
            var ttl = BinaryPrimitives.ReadUInt32BigEndian(packet[(offset + 4)..]);
            var length = BinaryPrimitives.ReadUInt16BigEndian(packet[(offset + 8)..]);
            var start = offset + 10;
            offset = start + length;
            if (offset > packet.Length)
            {
                return false;
            }
            var rdata = packet.Slice(start, length);
            switch (type)
            {
                case TypePtr:
                {
                    var position = start;
                    if (TryReadName(packet, ref position, out var target))
                    {
                        records.Add((new MdnsRecord(name, type, Target: target), target.ToLowerInvariant(), ttl, flush));
                    }
                    break;
                }
                case TypeSrv when length > 6:
                {
                    var port = BinaryPrimitives.ReadUInt16BigEndian(rdata[4..]);
                    var position = start + 6;
                    if (TryReadName(packet, ref position, out var target))
                    {
                        records.Add((new MdnsRecord(name, type, Target: target, Port: port), $"{port}|{target.ToLowerInvariant()}", ttl, flush));
                    }
                    break;
                }
                case TypeTxt:
                    records.Add((new MdnsRecord(name, type, Model: ReadModel(rdata)), Convert.ToHexString(rdata), ttl, flush));
                    break;
                case TypeA when length == 4:
                case TypeAaaa when length == 16:
                {
                    var address = new IPAddress(rdata);
                    records.Add((new MdnsRecord(name, type, Address: address), address.ToString(), ttl, flush));
                    break;
                }
            }
        }
        return true;
    }

    private static string? ReadModel(ReadOnlySpan<byte> rdata)
    {
        var position = 0;
        while (position < rdata.Length)
        {
            var length = rdata[position];
            if (position + 1 + length > rdata.Length)
            {
                return null;
            }
            var entry = Encoding.UTF8.GetString(rdata.Slice(position + 1, length));
            var equals = entry.IndexOf('=');
            if (equals > 0 && entry.AsSpan(0, equals).Equals("model", StringComparison.OrdinalIgnoreCase) && equals + 1 < entry.Length)
            {
                return entry[(equals + 1)..];
            }
            position += 1 + length;
        }
        return null;
    }

    private static bool TryReadName(ReadOnlySpan<byte> packet, ref int offset, out string name)
    {
        var labels = new List<string>();
        var position = offset;
        var end = -1;
        var limit = position;
        name = "";
        while (position < packet.Length)
        {
            var size = packet[position];
            if (size == 0)
            {
                offset = end < 0 ? position + 1 : end;
                name = DnsName.Join(labels);
                return true;
            }
            if ((size & 0xC0) == 0xC0)
            {
                if (position + 1 >= packet.Length)
                {
                    return false;
                }
                if (end < 0)
                {
                    end = position + 2;
                }
                var target = ((size & 0x3F) << 8) | packet[position + 1];
                if (target >= limit)
                {
                    return false;
                }
                limit = target;
                position = target;
                continue;
            }
            if ((size & 0xC0) != 0 || position + 1 + size > packet.Length)
            {
                return false;
            }
            labels.Add(Encoding.UTF8.GetString(packet.Slice(position + 1, size)));
            position += 1 + size;
        }
        return false;
    }

    private sealed class QuestionSchedule(long next, long interval)
    {
        public long Next { get; set; } = next;

        public long Interval { get; set; } = interval;
    }

    private sealed record LinkConfiguration(string Key, string Name, IPAddress? IPv4, IPAddress? IPv6, int Index)
    {
        public static LinkConfiguration From(NetworkInterface nic)
        {
            var properties = nic.GetIPProperties();
            var ipv4 = nic.Supports(NetworkInterfaceComponent.IPv4)
                ? properties.UnicastAddresses.Select(unicast => unicast.Address).FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork)
                : null;
            var ipv6 = nic.Supports(NetworkInterfaceComponent.IPv6)
                ? properties.UnicastAddresses.Select(unicast => unicast.Address).FirstOrDefault(address => address.IsIPv6LinkLocal)
                : null;
            var index = ipv6 is not null ? properties.GetIPv6Properties().Index
                : ipv4 is not null ? properties.GetIPv4Properties().Index
                : 0;
            return new LinkConfiguration($"{nic.Id}|{ipv4}|{ipv6}", nic.Name, ipv4, ipv6, index);
        }
    }

    private sealed class Link(LinkConfiguration configuration)
    {
        private Socket? _ipv4;
        private Socket? _ipv6;

        public int Index => configuration.Index;

        public SocketException? Open()
        {
            SocketException? failure = null;
            if (configuration.IPv4 is { } ipv4)
            {
                try
                {
                    _ipv4 = CreateSocket(AddressFamily.InterNetwork, ipv4, socket =>
                    {
                        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group4, ipv4));
                        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ipv4.GetAddressBytes());
                        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
                    });
                }
                catch (SocketException error)
                {
                    Trace.TraceWarning($"[discovery] open IPv4 mDNS on {configuration.Name}: {error.Message}");
                    failure = error;
                }
            }
            if (configuration.IPv6 is { } ipv6)
            {
                try
                {
                    _ipv6 = CreateSocket(AddressFamily.InterNetworkV6, ipv6, socket =>
                    {
                        socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.AddMembership, new IPv6MulticastOption(Group6, configuration.Index));
                        socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.MulticastInterface, configuration.Index);
                        socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.MulticastTimeToLive, 255);
                    });
                }
                catch (SocketException error)
                {
                    Trace.TraceWarning($"[discovery] open IPv6 mDNS on {configuration.Name}: {error.Message}");
                    failure = error;
                }
            }
            return _ipv4 is null && _ipv6 is null ? failure : null;
        }

        private static Socket CreateSocket(AddressFamily family, IPAddress address, Action<Socket> join)
        {
            var socket = new Socket(family, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                try
                {
                    socket.Bind(new IPEndPoint(address, MdnsPort));
                }
                catch (SocketException)
                {
                    socket.Bind(new IPEndPoint(address, 0));
                }
                join(socket);
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        public void StartReceiving(MulticastDnsClient client, CancellationToken cancellationToken)
        {
            if (_ipv4 is { } ipv4)
            {
                _ = ReceiveAsync(client, ipv4, new IPEndPoint(IPAddress.Any, 0), cancellationToken);
            }
            if (_ipv6 is { } ipv6)
            {
                _ = ReceiveAsync(client, ipv6, new IPEndPoint(IPAddress.IPv6Any, 0), cancellationToken);
            }
        }

        private async Task ReceiveAsync(MulticastDnsClient client, Socket socket, EndPoint any, CancellationToken cancellationToken)
        {
            var buffer = new byte[9000];
            while (!cancellationToken.IsCancellationRequested)
            {
                SocketReceiveFromResult result;
                try
                {
                    result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, cancellationToken).ConfigureAwait(false);
                }
                catch (SocketException error) when (error.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize)
                {
                    continue;
                }
                catch (Exception error)
                {
                    if (!cancellationToken.IsCancellationRequested && error is not ObjectDisposedException)
                    {
                        Trace.TraceWarning($"[discovery] receive mDNS on {configuration.Name}: {error.Message}");
                    }
                    return;
                }
                client.Receive(this, buffer.AsSpan(0, result.ReceivedBytes), ((IPEndPoint)result.RemoteEndPoint).Address);
            }
        }

        public void Send(byte[] packet)
        {
            Send(_ipv4, packet, new IPEndPoint(Group4, MdnsPort));
            Send(_ipv6, packet, new IPEndPoint(new IPAddress(Group6.GetAddressBytes(), configuration.Index), MdnsPort));
        }

        private static void Send(Socket? socket, byte[] packet, IPEndPoint destination)
        {
            if (socket is null)
            {
                return;
            }
            try
            {
                socket.SendTo(packet, destination);
            }
            catch (Exception error) when (error is SocketException or ObjectDisposedException)
            {
                Trace.TraceWarning($"[discovery] send mDNS query to {destination}: {error.Message}");
            }
        }

        public void Close()
        {
            _ipv4?.Dispose();
            _ipv6?.Dispose();
        }
    }
}

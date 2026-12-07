using System.Net;
using System.Net.Sockets;

namespace Io.Nekohasekai.ScreenSharing.Discovery;

internal sealed record MdnsCacheEntry(MdnsRecord Record, int Link, IPAddress Sender, long Expires, long Received);

internal sealed record ResolvedService(string Host, string? HostName, int Port, IReadOnlySet<IPAddress> Addresses);

internal sealed class MdnsSnapshot(IReadOnlyList<MdnsCacheEntry> entries)
{
    private readonly ILookup<string, MdnsCacheEntry> _index =
        entries.ToLookup(entry => Key(entry.Record.Type, entry.Record.Name));

    private static string Key(ushort type, string name) => $"{type}|{name.ToLowerInvariant()}";

    private IEnumerable<MdnsCacheEntry> this[ushort type, string name] => _index[Key(type, name)];

    public IReadOnlyList<string> Instances(string serviceType) =>
        this[MulticastDnsClient.TypePtr, serviceType]
            .Select(entry => DnsName.Instance(entry.Record.Target!, serviceType))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public string? Model(string name) =>
        this[MulticastDnsClient.TypeTxt, name]
            .OrderByDescending(entry => entry.Received)
            .Select(entry => entry.Record.Model)
            .FirstOrDefault(model => !string.IsNullOrEmpty(model));

    public ResolvedService? Resolve(string serviceName)
    {
        if (this[MulticastDnsClient.TypeSrv, serviceName].MaxBy(entry => entry.Received) is not { Record.Target: { } target } service)
        {
            return null;
        }
        var addresses = this[MulticastDnsClient.TypeA, target].Concat(this[MulticastDnsClient.TypeAaaa, target]);
        // Windows advertises _dosvc._tcp with the SRV target localhost.local and every Windows host answers mDNS
        // address queries for it (observed on Windows 11 26100 and 26200).
        if (DnsName.Split(target) is [var first, ..] && first.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            var own = addresses
                .Where(entry => entry.Sender.Equals(service.Sender))
                .Select(entry => entry.Record.Address!)
                .Append(service.Sender)
                .ToHashSet();
            var preferred = own.FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork)
                            ?? own.FirstOrDefault(address => !address.IsIPv6LinkLocal)
                            ?? service.Sender;
            return new ResolvedService(preferred.ToString(), null, service.Record.Port, own);
        }
        return new ResolvedService(target, target, service.Record.Port, addresses.Select(entry => entry.Record.Address!).ToHashSet());
    }
}

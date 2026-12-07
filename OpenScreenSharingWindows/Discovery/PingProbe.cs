using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Discovery;

public static class PingProbe
{
    private const int Attempts = 3;
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(4);
    private static readonly byte[] Payload = Enumerable.Range(8, 56).Select(value => (byte)value).ToArray();

    public static async Task<ComputerAvailability> CheckAsync(string host, CancellationToken cancellationToken)
    {
        IPAddress[] addresses;
        if (NumericAddress.TryParse(host, out var numeric))
        {
            addresses = [numeric];
        }
        else
        {
            try
            {
                addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            }
            catch (SocketException)
            {
                return ComputerAvailability.Unavailable;
            }
            catch
            {
                return ComputerAvailability.Unknown;
            }
        }

        var distinct = addresses.Distinct().ToArray();
        if (distinct.Length == 0)
        {
            return ComputerAvailability.Unavailable;
        }

        var hadDefinitiveFailure = false;
        for (var attempt = 0; attempt < Attempts && !cancellationToken.IsCancellationRequested; attempt++)
        {
            var results = await Task.WhenAll(distinct.Select(address => PingAsync(address, cancellationToken))).ConfigureAwait(false);
            if (results.Contains(ComputerAvailability.Available))
            {
                return ComputerAvailability.Available;
            }
            hadDefinitiveFailure |= results.Contains(ComputerAvailability.Unavailable);
        }
        return hadDefinitiveFailure && !cancellationToken.IsCancellationRequested
            ? ComputerAvailability.Unavailable
            : ComputerAvailability.Unknown;
    }

    private static async Task<ComputerAvailability> PingAsync(IPAddress address, CancellationToken cancellationToken)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(address, AttemptTimeout, Payload, options: null, cancellationToken).ConfigureAwait(false);
            return reply.Status switch
            {
                IPStatus.Success => ComputerAvailability.Available,
                IPStatus.DestinationHostUnreachable or
                    IPStatus.DestinationNetworkUnreachable or
                    IPStatus.DestinationUnreachable => ComputerAvailability.Unavailable,
                _ => ComputerAvailability.Unknown,
            };
        }
        catch (Exception error) when (error is OperationCanceledException or PingException)
        {
            return ComputerAvailability.Unknown;
        }
    }
}

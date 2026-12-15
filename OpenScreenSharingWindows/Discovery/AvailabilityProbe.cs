using System.Net.Sockets;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Discovery;

public static class AvailabilityProbe
{
    public enum Answer
    {
        // Apple's Screen Sharing, which announces RFB 3.889 (screensharingd 756.36.5.2, macOS 27.0.1 26A434,
        // UUID 44908B06-F788-3822-ABC4-2285001F6A8D, sub_10002fcb4 0x10003061c..0x10003062c).
        Mac,
        OtherServer,
        Nothing,
    }

    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(15);
    private const int BannerLength = 12;

    // screensharingd removes an active viewer about 500 to 600 ms after its connection closes. On macOS 27
    // ScreenSharingLiveActivityAgent then ends its Live Activity, takes that end for a request to disconnect
    // every viewer and passes it on; screensharingd closes all connections open at that moment and, if there
    // was any, closes new ones without a greeting for 480 ticks of 1/60 s (ScreenSharingLiveActivityAgent,
    // macOS 27.3 26C5047e, "Handling disconnect all request from Live Activity"; screensharingd 756.36.5.2,
    // macOS 27.0.1 26A434, UUID 44908B06-F788-3822-ABC4-2285001F6A8D, sub_100007ab8 0x100007bdc..0x100007bf4,
    // sub_10002fcb4 0x10002fd14..0x10002fdb0).
    private const long VncSessionCloseDelayMillis = 1500;
    private static long _vncSessionProbeReadyTick;

    public static void NoteVncSessionClosed()
    {
        var ready = Environment.TickCount64 + VncSessionCloseDelayMillis;
        var current = Interlocked.Read(ref _vncSessionProbeReadyTick);
        while (ready > current)
        {
            var observed = Interlocked.CompareExchange(ref _vncSessionProbeReadyTick, ready, current);
            if (observed == current)
            {
                return;
            }
            current = observed;
        }
    }

    public static async Task WaitAfterVncSessionCloseAsync(CancellationToken cancellationToken)
    {
        long remaining;
        while ((remaining = Interlocked.Read(ref _vncSessionProbeReadyTick) - Environment.TickCount64) > 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(remaining), cancellationToken).ConfigureAwait(false);
        }
    }

    public static async Task<Answer> CheckAsync(ComputerAddress address, RemoteProtocol remoteProtocol, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ConnectionTimeout);
        try
        {
            var target = address.BonjourServiceName is { } serviceName
                ? await NearbyBrowser.Shared.ResolveAsync(serviceName, cancellationToken).ConfigureAwait(false)
                : address;
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(target.Host, target.Port, timeout.Token).ConfigureAwait(false);
            if (remoteProtocol == RemoteProtocol.Rdp)
            {
                return Answer.OtherServer;
            }

            var stream = tcp.GetStream();
            var banner = new byte[BannerLength];
            var length = 0;
            int count;
            while (length < BannerLength &&
                   (count = await stream.ReadAsync(banner.AsMemory(length), timeout.Token).ConfigureAwait(false)) > 0)
            {
                length += count;
            }
            var received = banner.AsSpan(0, length);
            if (received.StartsWith("RFB 003.889"u8) || received.StartsWith("RFB 003.888"u8))
            {
                return Answer.Mac;
            }
            return received.StartsWith("RFB "u8) ? Answer.OtherServer : Answer.Nothing;
        }
        catch
        {
            return Answer.Nothing;
        }
    }
}

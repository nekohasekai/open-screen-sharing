using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using GoLibsharing = Io.Nekohasekai.Libsharing.Libsharing;

namespace Io.Nekohasekai.ScreenSharing.Session;

public abstract record ProbeResult<T>
{
    private ProbeResult()
    {
    }

    public sealed record Success(T Value) : ProbeResult<T>;

    public sealed record Failure(SessionFailure Error) : ProbeResult<T>;
}

public readonly record struct ServerAuthentication(
    bool Account,
    bool RequestPermission,
    bool VncPassword,
    bool NoPassword)
{
    public SessionCredentials? OpenCredentials =>
        NoPassword ? new SessionCredentials.NoAuthentication() : null;
}

public sealed record ProbedServer(
    ComputerAddress Address,
    RemoteProtocol RemoteProtocol,
    ServerAuthentication Authentication,
    string Fingerprint);

public sealed record LoginCheck(
    bool SupportsHighPerformance,
    string Fingerprint);

public sealed record ResolvedRoute(
    ComputerEndpoint Endpoint,
    ServerAuthentication Authentication,
    string Fingerprint);

public static class ServerProber
{
    public static Task<ProbeResult<ProbedServer>> ProbeAsync(
        string host,
        int? port,
        RemoteProtocol? remoteProtocol,
        bool checksOwnScreen = false,
        CancellationToken cancellationToken = default) => Catching<ProbedServer>(async () =>
    {
        var probe = await GoLibsharing.ProbeServerAsync(
            remoteProtocol?.GoValue() ?? GoLibsharing.ProtocolAutomatic,
            host,
            port ?? remoteProtocol?.DefaultPort() ?? 0,
            checksOwnScreen,
            cancellationToken).ConfigureAwait(false);
        if (LibsharingValues.Failure(probe.ErrorCode, probe.ErrorMessage, probe.Fingerprint) is { } failure)
        {
            return new ProbeResult<ProbedServer>.Failure(failure);
        }
        return new ProbeResult<ProbedServer>.Success(new ProbedServer(
            Address: new ComputerAddress(host, probe.Port),
            RemoteProtocol: probe.Protocol == GoLibsharing.ProtocolRDP ? RemoteProtocol.Rdp : RemoteProtocol.Vnc,
            Authentication: probe.Authentication(),
            Fingerprint: probe.Fingerprint));
    });

    public static Task<ProbeResult<LoginCheck>> CheckLoginAsync(
        ProbedServer server,
        SessionCredentials credentials,
        bool allowsUnverifiedLogin = false,
        CancellationToken cancellationToken = default) => Catching<LoginCheck>(async () =>
    {
        using var options = GoLibsharing.NewSessionOptions()!;
        options.Protocol = server.RemoteProtocol.GoValue();
        options.Host = server.Address.Host;
        options.Port = server.Address.Port;
        options.TrustedFingerprint = server.Fingerprint;
        options.AllowUnverifiedLogin = allowsUnverifiedLogin;
        options.Apply(credentials, observes: false);

        try
        {
            var check = await GoLibsharing.CheckLoginAsync(options, cancellationToken).ConfigureAwait(false);
            if (LibsharingValues.Failure(check.ErrorCode, check.ErrorMessage, check.Fingerprint) is { } failure)
            {
                return new ProbeResult<LoginCheck>.Failure(failure);
            }
            return new ProbeResult<LoginCheck>.Success(new LoginCheck(
                SupportsHighPerformance: check.SupportsHighPerformance,
                Fingerprint: check.Fingerprint));
        }
        finally
        {
            if (server.RemoteProtocol == RemoteProtocol.Vnc)
            {
                AvailabilityProbe.NoteVncSessionClosed();
            }
        }
    });

    public static Task<ProbeResult<ResolvedRoute>> ResolveRouteAsync(
        IReadOnlyList<ComputerEndpoint> endpoints,
        RemoteProtocol remoteProtocol,
        string trustedFingerprint,
        CancellationToken cancellationToken) => Catching<ResolvedRoute>(async () =>
    {
        var targets = endpoints.Select(endpoint => endpoint.Address.Description(defaultPort: 0)).ToArray();
        var resolved = await GoLibsharing.ResolveRouteAsync(
            remoteProtocol.GoValue(), targets, trustedFingerprint, false, cancellationToken).ConfigureAwait(false);
        var probe = resolved.Probe;
        if (LibsharingValues.Failure(probe.ErrorCode, probe.ErrorMessage, probe.Fingerprint) is { } failure)
        {
            return new ProbeResult<ResolvedRoute>.Failure(failure);
        }
        return new ProbeResult<ResolvedRoute>.Success(new ResolvedRoute(
            Endpoint: endpoints[resolved.Index],
            Authentication: probe.Authentication(),
            Fingerprint: probe.Fingerprint));
    });

    public static async Task<IReadOnlyList<ComputerAddress>> SuggestTailscaleAddressesAsync(
        string name,
        IReadOnlyList<ComputerEndpoint> endpoints,
        RemoteProtocol remoteProtocol,
        string trustedFingerprint,
        string? sshHost,
        SessionCredentials? credentials,
        CancellationToken cancellationToken = default)
    {
        var account = credentials as SessionCredentials.Account;
        var defaultPort = remoteProtocol.DefaultPort();
        var hosts = await GoLibsharing.SuggestTailscaleAddressesAsync(
            remoteProtocol.GoValue(),
            defaultPort,
            name,
            endpoints.Select(endpoint => endpoint.Address.Host).ToArray(),
            trustedFingerprint,
            sshHost ?? "",
            account?.Username ?? "",
            account?.Password ?? "",
            cancellationToken).ConfigureAwait(false);
        return hosts.Select(host => new ComputerAddress(host, defaultPort)).ToArray();
    }

    private static async Task<ProbeResult<T>> Catching<T>(Func<Task<ProbeResult<T>>> probe)
    {
        try
        {
            return await probe().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            return new ProbeResult<T>.Failure(new SessionFailure(SessionFailureKind.Other, error.Message));
        }
    }
}

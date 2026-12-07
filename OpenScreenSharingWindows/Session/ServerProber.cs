using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using GoLibsharing = Io.Nekohasekai.Libsharing.Libsharing;
using GoProbeRequest = Io.Nekohasekai.Libsharing.ProbeRequest;

namespace Io.Nekohasekai.ScreenSharing.Session;

public abstract record ProbeResult<T>
{
    private ProbeResult()
    {
    }

    public sealed record Success(T Value) : ProbeResult<T>;

    public sealed record Failure(SessionFailure Error) : ProbeResult<T>;
}

public sealed record ProbedServer(
    ComputerAddress Address,
    RemoteProtocol RemoteProtocol,
    ServerAuthentication Authentication,
    string Fingerprint);

public sealed record LoginCheckResult(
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
        CancellationToken cancellationToken = default) =>
        RunAsync<ProbeResult<ProbedServer>>(request =>
        {
            request.CheckOwnScreen = checksOwnScreen;
            using var probe = remoteProtocol switch
            {
                RemoteProtocol.Vnc => request.ProbeServer(host, port ?? RemoteProtocol.Vnc.DefaultPort()),
                RemoteProtocol.Rdp => request.ProbeRDPServer(host, port ?? RemoteProtocol.Rdp.DefaultPort()),
                _ => request.ProbeProtocol(host, port ?? 0),
            };
            if (probe is null)
            {
                return new ProbeResult<ProbedServer>.Failure(new SessionFailure(SessionFailureKind.Unreachable));
            }
            if (LibsharingValues.Failure(probe.ErrorCode, probe.ErrorMessage, probe.Fingerprint) is { } failure)
            {
                return new ProbeResult<ProbedServer>.Failure(failure);
            }
            return new ProbeResult<ProbedServer>.Success(new ProbedServer(
                Address: new ComputerAddress(host, probe.Port),
                RemoteProtocol: probe.Protocol == GoLibsharing.ProtocolRDP ? RemoteProtocol.Rdp : RemoteProtocol.Vnc,
                Authentication: probe.Authentication(),
                Fingerprint: probe.Fingerprint ?? ""));
        }, cancellationToken);

    public static Task<ProbeResult<LoginCheckResult>> CheckLoginAsync(
        ProbedServer server,
        SessionCredentials credentials,
        bool allowsUnverifiedLogin = false,
        CancellationToken cancellationToken = default) =>
        RunAsync<ProbeResult<LoginCheckResult>>(request =>
        {
            using var options = GoLibsharing.NewSessionOptions();
            options.Protocol = server.RemoteProtocol.GoValue();
            options.Host = server.Address.Host;
            options.Port = server.Address.Port;
            options.TrustedFingerprint = server.Fingerprint;
            options.AllowUnverifiedLogin = allowsUnverifiedLogin;
            options.Apply(credentials, observes: false);

            using var check = request.CheckLogin(options);
            if (server.RemoteProtocol == RemoteProtocol.Vnc)
            {
                AvailabilityProbe.NoteVncSessionClosed();
            }
            if (check is null)
            {
                return new ProbeResult<LoginCheckResult>.Failure(new SessionFailure(SessionFailureKind.Unreachable));
            }
            if (LibsharingValues.Failure(check.ErrorCode, check.ErrorMessage, check.Fingerprint) is { } failure)
            {
                return new ProbeResult<LoginCheckResult>.Failure(failure);
            }
            return new ProbeResult<LoginCheckResult>.Success(new LoginCheckResult(
                SupportsHighPerformance: check.SupportsHighPerformance,
                Fingerprint: check.Fingerprint ?? ""));
        }, cancellationToken);

    public static Task<ProbeResult<ResolvedRoute>> ResolveRouteAsync(
        IReadOnlyList<ComputerEndpoint> endpoints,
        RemoteProtocol remoteProtocol,
        string trustedFingerprint,
        bool checksOwnScreen = false,
        CancellationToken cancellationToken = default)
    {
        if (endpoints.Count == 0)
        {
            return Task.FromResult<ProbeResult<ResolvedRoute>>(
                new ProbeResult<ResolvedRoute>.Failure(new SessionFailure(SessionFailureKind.HostNotFound)));
        }

        var targets = string.Join('\n', endpoints.Select(endpoint => endpoint.Address.Description(defaultPort: 0)));
        return RunAsync<ProbeResult<ResolvedRoute>>(request =>
        {
            request.CheckOwnScreen = checksOwnScreen;
            using var resolved = request.ResolveRoute(remoteProtocol.GoValue(), targets, trustedFingerprint);
            using var probe = resolved?.Probe;
            if (resolved is null || probe is null)
            {
                return new ProbeResult<ResolvedRoute>.Failure(new SessionFailure(SessionFailureKind.Unreachable));
            }
            if (LibsharingValues.Failure(probe.ErrorCode, probe.ErrorMessage, probe.Fingerprint) is { } failure)
            {
                return new ProbeResult<ResolvedRoute>.Failure(failure);
            }
            if (resolved.Index < 0 || resolved.Index >= endpoints.Count)
            {
                return new ProbeResult<ResolvedRoute>.Failure(new SessionFailure(
                    SessionFailureKind.Other,
                    $"libsharing resolved endpoint {resolved.Index} of {endpoints.Count}"));
            }
            return new ProbeResult<ResolvedRoute>.Success(new ResolvedRoute(
                Endpoint: endpoints[resolved.Index],
                Authentication: probe.Authentication(),
                Fingerprint: probe.Fingerprint ?? ""));
        }, cancellationToken);
    }

    public static Task<IReadOnlyList<ComputerAddress>> SuggestTailscaleAddressesAsync(
        string name,
        IReadOnlyList<ComputerEndpoint> endpoints,
        RemoteProtocol remoteProtocol,
        string trustedFingerprint,
        string? sshHost,
        SessionCredentials? credentials,
        CancellationToken cancellationToken = default)
    {
        var existingHosts = string.Join('\n', endpoints.Select(e => e.Address.Host));
        var account = credentials?.AccountInfo;
        var defaultPort = remoteProtocol.DefaultPort();
        return RunAsync<IReadOnlyList<ComputerAddress>>(request =>
        {
            var raw = request.SuggestTailscaleAddresses(
                remoteProtocol.GoValue(),
                defaultPort,
                name,
                existingHosts,
                trustedFingerprint,
                sshHost ?? "",
                account?.Username ?? "",
                account?.Password ?? "") ?? "";
            return raw
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(host => new ComputerAddress(host, defaultPort))
                .ToArray();
        }, cancellationToken);
    }

    private static async Task<T> RunAsync<T>(Func<GoProbeRequest, T> work, CancellationToken cancellationToken)
    {
        var gate = new Lock();
        var disposed = false;
        var request = GoLibsharing.NewProbeRequest();

        await using var registration = cancellationToken.Register(() =>
        {
            lock (gate)
            {
                if (!disposed)
                {
                    request.Cancel();
                }
            }
        });

        try
        {
            return await Task.Run(() => work(request), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
            {
                disposed = true;
                request.Dispose();
            }
        }
    }
}

import Foundation
import Libsharing

nonisolated struct ServerAuthentication: Codable, Hashable, Sendable {
    var account: Bool
    var requestPermission: Bool
    var vncPassword: Bool
    var noPassword: Bool

    var openCredentials: SessionCredentials? {
        noPassword ? .noAuthentication : nil
    }
}

nonisolated struct ProbedServer: Hashable, Sendable {
    var address: ComputerAddress
    var remoteProtocol: RemoteProtocol
    var authentication: ServerAuthentication
    var fingerprint: String
}

nonisolated struct LoginCheck: Sendable {
    var supportsHighPerformance: Bool
    var fingerprint: String
}

nonisolated struct ResolvedRoute: Sendable {
    var endpoint: ComputerEndpoint
    var authentication: ServerAuthentication
    var fingerprint: String
}

nonisolated private extension ServerProbe {
    var authentication: ServerAuthentication {
        ServerAuthentication(
            account: supportsAccount,
            requestPermission: supportsRequestControl || supportsRequestObserve,
            vncPassword: supportsVNCPassword,
            noPassword: supportsNoPassword
        )
    }
}

nonisolated enum ServerProber {
    static func probe(
        host: String, port: Int?, remoteProtocol: RemoteProtocol?, checksOwnScreen: Bool = false
    ) async -> Result<ProbedServer, SessionFailure> {
        LibsharingLog.installed
        let probe: ServerProbe
        do {
            switch remoteProtocol {
            case .vnc: probe = try await probeServer(host, Int32(port ?? RemoteProtocol.vnc.defaultPort), checksOwnScreen)
            case .rdp: probe = try await probeRDPServer(host, Int32(port ?? RemoteProtocol.rdp.defaultPort), checksOwnScreen)
            case nil: probe = try await probeProtocol(host, Int32(port ?? 0), checksOwnScreen)
            }
        } catch {
            return .failure(SessionFailure(.other, message: error.localizedDescription))
        }
        guard probe.errorCode == ErrorNone else {
            return .failure(failure(code: probe.errorCode, message: probe.errorMessage, fingerprint: probe.fingerprint))
        }
        return .success(
            ProbedServer(
                address: ComputerAddress(host: host, port: Int(probe.port)),
                remoteProtocol: probe.protocol == ProtocolRDP ? .rdp : .vnc,
                authentication: probe.authentication,
                fingerprint: probe.fingerprint
            ))
    }

    static func checkLogin(
        _ server: ProbedServer, credentials: SessionCredentials, allowsUnverifiedLogin: Bool = false
    ) async -> Result<LoginCheck, SessionFailure> {
        LibsharingLog.installed
        let options = newSessionOptions()!
        options.protocol = server.remoteProtocol == .rdp ? ProtocolRDP : ProtocolRFB
        options.host = server.address.host
        options.port = Int32(server.address.port)
        options.trustedFingerprint = server.fingerprint
        options.allowUnverifiedLogin = allowsUnverifiedLogin
        credentials.apply(to: options, observes: false)
        defer {
            if server.remoteProtocol == .vnc {
                AvailabilityProbe.noteVNCSessionClosed()
            }
        }
        do {
            let check = try await Libsharing.checkLogin(options)
            guard check.errorCode == ErrorNone else {
                return .failure(failure(code: check.errorCode, message: check.errorMessage, fingerprint: check.fingerprint))
            }
            return .success(LoginCheck(supportsHighPerformance: check.supportsHighPerformance, fingerprint: check.fingerprint))
        } catch {
            return .failure(SessionFailure(.other, message: error.localizedDescription))
        }
    }

    static func resolveRoute(
        endpoints: [ComputerEndpoint], remoteProtocol: RemoteProtocol, trustedFingerprint: String, checksOwnScreen: Bool = false
    ) async -> Result<ResolvedRoute, SessionFailure> {
        guard !endpoints.isEmpty else { return .failure(SessionFailure(.hostNotFound)) }
        LibsharingLog.installed
        let targets = endpoints.map { endpoint in
            let host = endpoint.address.host.contains(":") ? "[\(endpoint.address.host)]" : endpoint.address.host
            return "\(host):\(endpoint.address.port)"
        }
        let protocolValue = remoteProtocol == .rdp ? ProtocolRDP : ProtocolRFB
        do {
            let resolved = try await Libsharing.resolveRoute(protocolValue, targets, trustedFingerprint, checksOwnScreen)
            let probe = resolved.probe
            guard probe.errorCode == ErrorNone else {
                return .failure(failure(code: probe.errorCode, message: probe.errorMessage, fingerprint: probe.fingerprint))
            }
            return .success(
                ResolvedRoute(
                    endpoint: endpoints[Int(resolved.index)],
                    authentication: probe.authentication,
                    fingerprint: probe.fingerprint
                ))
        } catch {
            return .failure(SessionFailure(.other, message: error.localizedDescription))
        }
    }

    static func suggestTailscaleAddresses(
        name: String,
        endpoints: [ComputerEndpoint],
        remoteProtocol: RemoteProtocol,
        trustedFingerprint: String,
        sshHost: String?,
        credentials: SessionCredentials?
    ) async -> [ComputerAddress] {
        LibsharingLog.installed
        let account = credentials?.account
        let hosts = try? await Libsharing.suggestTailscaleAddresses(
            remoteProtocol == .rdp ? ProtocolRDP : ProtocolRFB,
            Int32(remoteProtocol.defaultPort),
            name,
            endpoints.map(\.address.host),
            trustedFingerprint,
            sshHost ?? "",
            account?.username ?? "",
            account?.password ?? ""
        )
        return (hosts ?? []).map { ComputerAddress(host: $0, port: remoteProtocol.defaultPort) }
    }

    private static func failure(code: Int32, message: String, fingerprint: String) -> SessionFailure {
        switch code {
        case ErrorAuthentication: SessionFailure(.authenticationFailed, message: message)
        case ErrorPermissionDenied: SessionFailure(.permissionDenied, message: message)
        case ErrorHostNotFound: SessionFailure(.hostNotFound, message: message)
        case ErrorOwnScreen: SessionFailure(.ownScreen, message: message)
        case ErrorNetwork: SessionFailure(.unreachable, message: message)
        case ErrorUnsupportedServer: SessionFailure(.unsupported, message: message)
        case ErrorCertificateChanged: SessionFailure(.certificateChanged(fingerprint: fingerprint), message: message)
        case ErrorUnverifiedServer: SessionFailure(.unverifiedServer, message: message)
        default: SessionFailure(.other, message: message)
        }
    }
}

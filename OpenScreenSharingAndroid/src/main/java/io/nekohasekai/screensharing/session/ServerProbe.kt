package io.nekohasekai.screensharing.session

import android.os.Parcelable
import io.nekohasekai.libsharing.ErrorAuthentication
import io.nekohasekai.libsharing.ErrorCertificateChanged
import io.nekohasekai.libsharing.ErrorHostNotFound
import io.nekohasekai.libsharing.ErrorNetwork
import io.nekohasekai.libsharing.ErrorNone
import io.nekohasekai.libsharing.ErrorPermissionDenied
import io.nekohasekai.libsharing.ErrorUnsupportedServer
import io.nekohasekai.libsharing.ErrorUnverifiedServer
import io.nekohasekai.libsharing.LoginAccount
import io.nekohasekai.libsharing.LoginNone
import io.nekohasekai.libsharing.LoginRequestControl
import io.nekohasekai.libsharing.LoginRequestObserve
import io.nekohasekai.libsharing.LoginVNCPassword
import io.nekohasekai.libsharing.ProtocolRDP
import io.nekohasekai.libsharing.ProtocolRFB
import io.nekohasekai.libsharing.ServerProbe
import io.nekohasekai.libsharing.SessionOptions
import io.nekohasekai.libsharing.newSessionOptions
import io.nekohasekai.libsharing.probeProtocol
import io.nekohasekai.libsharing.probeRDPServer
import io.nekohasekai.libsharing.probeServer
import io.nekohasekai.screensharing.discovery.AvailabilityProbe
import io.nekohasekai.screensharing.model.ComputerAddress
import io.nekohasekai.screensharing.model.ComputerEndpoint
import io.nekohasekai.screensharing.model.RemoteProtocol
import kotlinx.parcelize.Parcelize
import kotlinx.serialization.Serializable
import io.nekohasekai.libsharing.checkLogin as checkServerLogin
import io.nekohasekai.libsharing.resolveRoute as resolveServerRoute
import io.nekohasekai.libsharing.suggestTailscaleAddresses as suggestServerAddresses

@Serializable
@Parcelize
data class ServerAuthentication(
    val account: Boolean,
    val requestPermission: Boolean,
    val vncPassword: Boolean,
    val noPassword: Boolean,
) : Parcelable {
    val openCredentials: SessionCredentials? get() = if (noPassword) SessionCredentials.NoAuthentication else null
}

data class ProbedServer(
    val address: ComputerAddress,
    val remoteProtocol: RemoteProtocol,
    val authentication: ServerAuthentication,
    val fingerprint: String,
)

data class LoginCheck(val supportsHighPerformance: Boolean, val fingerprint: String)

data class ResolvedRoute(
    val endpoint: ComputerEndpoint,
    val authentication: ServerAuthentication,
    val fingerprint: String,
)

sealed interface ProbeResult<out T> {
    data class Success<T>(val value: T) : ProbeResult<T>
    data class Failure(val failure: SessionFailure) : ProbeResult<Nothing>
}

internal val RemoteProtocol.libsharingProtocol: Int
    get() = when (this) {
        RemoteProtocol.Vnc -> ProtocolRFB
        RemoteProtocol.Rdp -> ProtocolRDP
    }

private val ServerProbe.authentication: ServerAuthentication
    get() = ServerAuthentication(
        account = supportsAccount,
        requestPermission = supportsRequestControl || supportsRequestObserve,
        vncPassword = supportsVNCPassword,
        noPassword = supportsNoPassword,
    )

object ServerProber {
    init {
        LibsharingLog.installed
    }

    suspend fun probe(host: String, port: Int?, remoteProtocol: RemoteProtocol?): ProbeResult<ProbedServer> {
        val probe = when (remoteProtocol) {
            RemoteProtocol.Vnc -> probeServer(host, port ?: RemoteProtocol.Vnc.defaultPort, checksOwnScreen = false)
            RemoteProtocol.Rdp -> probeRDPServer(host, port ?: RemoteProtocol.Rdp.defaultPort, checksOwnScreen = false)
            null -> probeProtocol(host, port ?: 0, checksOwnScreen = false)
        }
        if (probe.errorCode != ErrorNone) {
            return ProbeResult.Failure(failure(probe.errorCode, probe.errorMessage, probe.fingerprint))
        }
        return ProbeResult.Success(
            ProbedServer(
                address = ComputerAddress(host, probe.port),
                remoteProtocol = if (probe.protocol == ProtocolRDP) RemoteProtocol.Rdp else RemoteProtocol.Vnc,
                authentication = probe.authentication,
                fingerprint = probe.fingerprint,
            ),
        )
    }

    suspend fun checkLogin(
        server: ProbedServer,
        credentials: SessionCredentials,
        allowsUnverifiedLogin: Boolean = false,
    ): ProbeResult<LoginCheck> {
        val check = checkNotNull(newSessionOptions()).use { options ->
            options.protocol = server.remoteProtocol.libsharingProtocol
            options.host = server.address.host
            options.port = server.address.port
            options.trustedFingerprint = server.fingerprint
            options.allowUnverifiedLogin = allowsUnverifiedLogin
            credentials.applyTo(options, observes = false)
            checkServerLogin(options)
        }
        if (server.remoteProtocol == RemoteProtocol.Vnc) {
            AvailabilityProbe.noteVncSessionClosed()
        }
        if (check.errorCode != ErrorNone) {
            return ProbeResult.Failure(failure(check.errorCode, check.errorMessage, check.fingerprint))
        }
        return ProbeResult.Success(LoginCheck(check.supportsHighPerformance, check.fingerprint))
    }

    suspend fun resolveRoute(
        endpoints: List<ComputerEndpoint>,
        remoteProtocol: RemoteProtocol,
        trustedFingerprint: String,
    ): ProbeResult<ResolvedRoute> {
        if (endpoints.isEmpty()) {
            return ProbeResult.Failure(SessionFailure(SessionFailure.Kind.HostNotFound))
        }
        val targets = endpoints.map { endpoint ->
            val host = if (endpoint.address.host.contains(':')) "[${endpoint.address.host}]" else endpoint.address.host
            "$host:${endpoint.address.port}"
        }
        val resolved = resolveServerRoute(remoteProtocol.libsharingProtocol, targets, trustedFingerprint, checksOwnScreen = false)
        val probe = resolved.probe
        if (probe.errorCode != ErrorNone) {
            return ProbeResult.Failure(failure(probe.errorCode, probe.errorMessage, probe.fingerprint))
        }
        return ProbeResult.Success(
            ResolvedRoute(
                endpoint = endpoints[resolved.index],
                authentication = probe.authentication,
                fingerprint = probe.fingerprint,
            ),
        )
    }

    suspend fun suggestTailscaleAddresses(
        name: String,
        endpoints: List<ComputerEndpoint>,
        remoteProtocol: RemoteProtocol,
        trustedFingerprint: String,
        sshHost: String?,
        credentials: SessionCredentials?,
    ): List<ComputerAddress> {
        val account = credentials?.account
        return suggestServerAddresses(
            remoteProtocol.libsharingProtocol,
            remoteProtocol.defaultPort,
            name,
            endpoints.map { it.address.host },
            trustedFingerprint,
            sshHost.orEmpty(),
            account?.username.orEmpty(),
            account?.password.orEmpty(),
        ).map { ComputerAddress(it, remoteProtocol.defaultPort) }
    }

    private fun failure(code: Int, message: String, fingerprint: String): SessionFailure = when (code) {
        ErrorAuthentication -> SessionFailure(SessionFailure.Kind.AuthenticationFailed, message)
        ErrorPermissionDenied -> SessionFailure(SessionFailure.Kind.PermissionDenied, message)
        ErrorHostNotFound -> SessionFailure(SessionFailure.Kind.HostNotFound, message)
        ErrorNetwork -> SessionFailure(SessionFailure.Kind.Unreachable, message)
        ErrorUnsupportedServer -> SessionFailure(SessionFailure.Kind.Unsupported, message)
        ErrorCertificateChanged -> SessionFailure(SessionFailure.Kind.CertificateChanged(fingerprint), message)
        ErrorUnverifiedServer -> SessionFailure(SessionFailure.Kind.UnverifiedServer, message)
        else -> SessionFailure(SessionFailure.Kind.Other, message)
    }
}

fun SessionCredentials.applyTo(options: SessionOptions, observes: Boolean) {
    options.username = username
    when (this) {
        is SessionCredentials.Account -> {
            options.loginType = LoginAccount
            options.password = password
        }
        is SessionCredentials.VncPassword -> {
            options.loginType = LoginVNCPassword
            options.password = password
        }
        is SessionCredentials.AskForPermission -> options.loginType = if (observes) LoginRequestObserve else LoginRequestControl
        SessionCredentials.NoAuthentication -> options.loginType = LoginNone
    }
}

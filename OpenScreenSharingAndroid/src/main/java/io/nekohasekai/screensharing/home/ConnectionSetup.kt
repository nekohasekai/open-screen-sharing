package io.nekohasekai.screensharing.home

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.res.stringResource
import io.nekohasekai.screensharing.R
import io.nekohasekai.screensharing.app.AlertHost
import io.nekohasekai.screensharing.app.AlertState
import io.nekohasekai.screensharing.app.BackButton
import io.nekohasekai.screensharing.app.FormButton
import io.nekohasekai.screensharing.app.PageScaffold
import io.nekohasekai.screensharing.app.slideTransition
import io.nekohasekai.screensharing.discovery.NearbyBrowser
import io.nekohasekai.screensharing.model.Computer
import io.nekohasekai.screensharing.model.ComputerEndpoint
import io.nekohasekai.screensharing.model.NetworkConfiguration
import io.nekohasekai.screensharing.model.RemoteLink
import io.nekohasekai.screensharing.session.LoginCheck
import io.nekohasekai.screensharing.session.ProbeResult
import io.nekohasekai.screensharing.session.ProbedServer
import io.nekohasekai.screensharing.session.ServerAuthentication
import io.nekohasekai.screensharing.session.ServerProber
import io.nekohasekai.screensharing.session.SessionCredentials
import io.nekohasekai.screensharing.session.SessionFailure
import io.nekohasekai.screensharing.session.SessionMemory
import io.nekohasekai.screensharing.session.SessionRoute
import io.nekohasekai.screensharing.sessionui.OtherConnectionSection
import io.nekohasekai.screensharing.sessionui.SetupProblem
import io.nekohasekai.screensharing.sessionui.SignInFields
import io.nekohasekai.screensharing.sessionui.alert
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

data class NewComputer(
    val name: String,
    val model: String?,
    val username: String = "",
    val password: String = "",
    val server: ProbedServer,
) {
    fun signedIn(credentials: SessionCredentials, check: LoginCheck): SignedInComputer {
        val account = credentials.account
        val saved = Computer(name, server.address, server.remoteProtocol, account?.username ?: "").copy(
            password = account?.password ?: "",
            authenticates = account != null,
            model = model ?: "",
            trustedFingerprint = check.fingerprint.ifEmpty { server.fingerprint },
            usesHighPerformance = check.supportsHighPerformance,
            usesNativeTouch = SessionMemory.defaultUsesNativeTouch,
        ).withNetworkConfiguration(NetworkConfiguration.defaultConfiguration(server.address.kind))
        return SignedInComputer(saved, credentials, server.authentication)
    }
}

data class SignedInComputer(
    val computer: Computer,
    val credentials: SessionCredentials,
    val server: ServerAuthentication?,
)

private sealed interface SetupStep {
    data object ConnectTo : SetupStep
    data class SignIn(val computer: NewComputer) : SetupStep
    data class Addresses(val computer: SignedInComputer, val endpoints: List<ComputerEndpoint>, val previous: SetupStep) : SetupStep
    data class Configure(val computer: SignedInComputer, val previous: SetupStep) : SetupStep

    val depth: Int
        get() = when (this) {
            ConnectTo -> 0
            is SignIn -> 1
            is Addresses -> 2
            is Configure -> 3
        }
}

@Composable
fun ConnectionSetupView(link: RemoteLink?, connect: (SessionRoute) -> Unit, dismiss: () -> Unit) {
    var step by remember { mutableStateOf<SetupStep>(SetupStep.ConnectTo) }
    val stateHolder = rememberSaveableStateHolder()
    DisposableEffect(Unit) {
        NearbyBrowser.shared.start()
        onDispose { NearbyBrowser.shared.stop() }
    }
    AnimatedContent(
        targetState = step,
        transitionSpec = { slideTransition(forward = targetState.depth >= initialState.depth) },
        contentKey = { it.depth },
        label = "setup",
    ) { shown ->
        when (shown) {
            SetupStep.ConnectTo -> stateHolder.SaveableStateProvider("connectTo") {
                ConnectToView(
                    link = link,
                    close = dismiss,
                    signIn = { step = SetupStep.SignIn(it) },
                    signedIn = { step = SetupStep.Addresses(it, it.computer.endpoints, SetupStep.ConnectTo) },
                )
            }
            is SetupStep.SignIn -> {
                BackHandler { step = SetupStep.ConnectTo }
                SetupSignInView(
                    computer = shown.computer,
                    next = { signedIn, typed -> step = SetupStep.Addresses(signedIn, signedIn.computer.endpoints, SetupStep.SignIn(typed)) },
                    back = { step = SetupStep.ConnectTo },
                )
            }
            is SetupStep.Addresses -> {
                val back = { step = shown.previous }
                BackHandler(onBack = back)
                AddressesView(
                    endpoints = shown.endpoints,
                    onEndpointsChange = { updated ->
                        step = shown.copy(endpoints = updated)
                    },
                    computerName = shown.computer.computer.displayName,
                    remoteProtocol = shown.computer.computer.remoteProtocol,
                    usesHighPerformance = shown.computer.computer.usesHighPerformance,
                    trustedFingerprint = shown.computer.computer.trustedFingerprint,
                    credentials = shown.computer.credentials,
                    back = back,
                    setupNext = {
                        val updatedComputer = shown.computer.copy(computer = shown.computer.computer.withEndpoints(shown.endpoints))
                        step = SetupStep.Configure(updatedComputer, shown)
                    },
                )
            }
            is SetupStep.Configure -> {
                val back = { step = shown.previous }
                BackHandler(onBack = back)
                ComputerEditor(
                    computer = shown.computer.computer,
                    setup = ComputerEditorSetup(shown.computer.credentials, shown.computer.server, connect, back),
                    dismiss = dismiss,
                )
            }
        }
    }
}

@Composable
private fun SetupSignInView(computer: NewComputer, next: (SignedInComputer, NewComputer) -> Unit, back: () -> Unit) {
    var username by remember { mutableStateOf(computer.username) }
    var password by remember { mutableStateOf(computer.password) }
    var task by remember { mutableStateOf<Job?>(null) }
    var problem by remember { mutableStateOf<SetupProblem?>(null) }
    var alert by remember { mutableStateOf<AlertState?>(null) }
    val scope = rememberCoroutineScope()
    val passwordFocus = remember { FocusRequester() }
    var focusesPassword by remember { mutableIntStateOf(0) }

    val asksForUsername = computer.server.authentication.account
    val trimmedUsername = username.trim()
    val isValid = if (asksForUsername) trimmedUsername.isNotEmpty() else password.isNotEmpty()

    fun attempt(attempted: SessionCredentials, onFailure: (SessionFailure) -> Unit) {
        problem = null
        val typed = computer.copy(username = username, password = password)
        task = scope.launch {
            val result = ServerProber.checkLogin(computer.server, attempted)
            task = null
            when (result) {
                is ProbeResult.Success -> next(computer.signedIn(attempted, result.value), typed)
                is ProbeResult.Failure if result.failure.kind == SessionFailure.Kind.UnverifiedServer ->
                    next(computer.signedIn(attempted, LoginCheck(supportsHighPerformance = false, fingerprint = "")), typed)
                is ProbeResult.Failure -> onFailure(result.failure)
            }
        }
    }

    fun signIn() {
        if (!isValid) return
        val credentials = if (asksForUsername) SessionCredentials.Account(trimmedUsername, password) else SessionCredentials.VncPassword(password)
        attempt(credentials) { failure ->
            problem = SetupProblem(failure, computer.name, computer.server.remoteProtocol, asksForUsername)
            if (failure.kind == SessionFailure.Kind.AuthenticationFailed) focusesPassword++
        }
    }

    fun signInWith(account: SessionCredentials) {
        attempt(account) { failure ->
            alert = failure.alert(computer.name, computer.server.remoteProtocol)
        }
    }

    LaunchedEffect(focusesPassword) {
        if (focusesPassword > 0) passwordFocus.requestFocus()
    }

    PageScaffold(
        title = computer.name,
        navigationIcon = {
            BackButton(onClick = back)
        },
    ) {
        SignInFields(
            computerName = computer.name,
            asksForUsername = asksForUsername,
            username = username,
            onUsernameChange = {
                username = it
                problem = null
            },
            password = password,
            onPasswordChange = {
                password = it
                problem = null
            },
            signingIn = task != null,
            problem = problem,
            signIn = ::signIn,
            passwordFocus = passwordFocus,
        )
        FormButton(stringResource(R.string.home_next), enabled = task == null && isValid, onClick = ::signIn)
        if (asksForUsername) {
            OtherConnectionSection(computerID = null, signIn = ::signInWith, enabled = task == null)
        }
    }
    AlertHost(alert) { alert = null }
}

package io.nekohasekai.screensharing.sessionui

import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import io.nekohasekai.screensharing.R
import io.nekohasekai.screensharing.app.AlertHost
import io.nekohasekai.screensharing.app.AlertState
import io.nekohasekai.screensharing.app.CloseButton
import io.nekohasekai.screensharing.app.FormButton
import io.nekohasekai.screensharing.app.FormDialog
import io.nekohasekai.screensharing.app.ListGroup
import io.nekohasekai.screensharing.app.PageScaffold
import io.nekohasekai.screensharing.app.SectionFooter
import io.nekohasekai.screensharing.app.SwitchRow
import io.nekohasekai.screensharing.session.CredentialPrompt
import io.nekohasekai.screensharing.session.ProbeResult
import io.nekohasekai.screensharing.session.ServerProber
import io.nekohasekai.screensharing.session.SessionCredentials
import io.nekohasekai.screensharing.session.SessionFailure
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

@Composable
fun CredentialsView(
    prompt: CredentialPrompt,
    computerName: String,
    onSubmit: (SessionCredentials, Boolean) -> Unit,
    onCancel: () -> Unit,
) {
    var username by remember { mutableStateOf(prompt.username) }
    var password by remember { mutableStateOf("") }
    var remembers by remember { mutableStateOf(prompt.remembers) }
    var task by remember { mutableStateOf<Job?>(null) }
    var alert by remember { mutableStateOf<AlertState?>(null) }
    val scope = rememberCoroutineScope()

    val asksForUsername = prompt.form is CredentialPrompt.Form.Account
    val allowsRequest = prompt.form == CredentialPrompt.Form.Account(allowsRequest = true)
    val trimmedUsername = username.trim()
    val isValid = if (asksForUsername) trimmedUsername.isNotEmpty() else password.isNotEmpty()

    fun signIn() {
        if (!isValid) return
        val credentials = if (asksForUsername) SessionCredentials.Account(trimmedUsername, password) else SessionCredentials.VncPassword(password)
        onSubmit(credentials, remembers)
    }

    fun signInWith(account: SessionCredentials) {
        task =
            scope.launch {
                val result = ServerProber.checkLogin(prompt.server, account, prompt.allowsUnverifiedLogin)
                task = null
                if (result is ProbeResult.Failure) {
                    val failure = result.failure
                    if (failure.kind !is SessionFailure.Kind.CertificateChanged && failure.kind != SessionFailure.Kind.UnverifiedServer) {
                        alert = failure.alert(computerName, prompt.server.remoteProtocol)
                        return@launch
                    }
                }
                onSubmit(account, remembers)
            }
    }

    FormDialog(onDismissRequest = onCancel) {
        PageScaffold(
            title = computerName,
            navigationIcon = {
                CloseButton(onClick = onCancel, label = stringResource(R.string.cancel))
            },
        ) {
            SignInFields(
                computerName = computerName,
                asksForUsername = asksForUsername,
                username = username,
                onUsernameChange = { username = it },
                password = password,
                onPasswordChange = { password = it },
                signingIn = task != null,
                problem = if (prompt.failed) SetupProblem.wrongCredentials(asksForUsername, prompt.errorMessage) else null,
                signIn = ::signIn,
            )
            FormButton(stringResource(R.string.chrome_sign_in), enabled = task == null && isValid, onClick = ::signIn)
            if (asksForUsername) {
                Spacer(Modifier.height(8.dp))
                ListGroup {
                    SwitchRow(stringResource(R.string.chrome_remember_password), remembers, onCheckedChange = { remembers = it })
                }
            }
            if (prompt.server.authentication.account) {
                OtherConnectionSection(computerID = prompt.computerID, signIn = ::signInWith, enabled = task == null)
            }
            if (allowsRequest) {
                Spacer(Modifier.height(16.dp))
                OutlinedButton(
                    onClick = { onSubmit(SessionCredentials.AskForPermission(trimmedUsername), remembers) },
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp),
                    enabled = task == null,
                ) {
                    Text(stringResource(R.string.chrome_ask_for_permission))
                }
                SectionFooter(stringResource(R.string.chrome_someone_needs_to_accept))
            }
        }
    }
    AlertHost(alert) { alert = null }
}

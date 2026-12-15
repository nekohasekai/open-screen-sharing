package io.nekohasekai.screensharing.sessionui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.unit.dp
import io.nekohasekai.screensharing.App
import io.nekohasekai.screensharing.R
import io.nekohasekai.screensharing.app.FieldModifier
import io.nekohasekai.screensharing.app.InlineProgress
import io.nekohasekai.screensharing.app.PasswordField
import io.nekohasekai.screensharing.model.RemoteProtocol
import io.nekohasekai.screensharing.session.SessionFailure

data class SetupProblem(val summary: String, val error: String = "") {
    companion object {
        fun wrongCredentials(asksForUsername: Boolean, error: String) = SetupProblem(App.instance.getString(if (asksForUsername) R.string.home_wrong_account else R.string.home_wrong_password), error)

        operator fun invoke(failure: SessionFailure, computerName: String, remoteProtocol: RemoteProtocol, asksForUsername: Boolean): SetupProblem {
            if (failure.kind == SessionFailure.Kind.AuthenticationFailed) return wrongCredentials(asksForUsername, failure.message)
            val reason = failure.presentation(computerName, remoteProtocol).second
            return if (reason != null) SetupProblem(reason) else SetupProblem(App.instance.getString(R.string.home_connection_failed), failure.message)
        }
    }
}

@Composable
fun SetupProblemView(problem: SetupProblem, modifier: Modifier = Modifier) {
    Column(modifier, verticalArrangement = Arrangement.spacedBy(4.dp)) {
        Text(problem.summary, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.error)
        if (problem.error.isNotEmpty()) {
            SelectionContainer {
                Text(problem.error, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

@Composable
fun SignInFields(
    computerName: String,
    asksForUsername: Boolean,
    username: String,
    onUsernameChange: (String) -> Unit,
    password: String,
    onPasswordChange: (String) -> Unit,
    signingIn: Boolean,
    problem: SetupProblem?,
    signIn: () -> Unit,
    passwordFocus: FocusRequester = remember { FocusRequester() },
) {
    val usernameFocus = remember { FocusRequester() }
    LaunchedEffect(Unit) {
        withFrameNanos {}
        if (asksForUsername && username.isBlank()) usernameFocus.requestFocus() else passwordFocus.requestFocus()
    }
    if (asksForUsername) {
        OutlinedTextField(
            value = username,
            onValueChange = onUsernameChange,
            modifier = FieldModifier.focusRequester(usernameFocus),
            enabled = !signingIn,
            label = { Text(stringResource(R.string.home_user_name)) },
            keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.None, autoCorrectEnabled = false, imeAction = ImeAction.Next),
            keyboardActions = KeyboardActions(onAny = { passwordFocus.requestFocus() }),
            singleLine = true,
        )
    }
    PasswordField(
        value = password,
        onValueChange = onPasswordChange,
        label = stringResource(R.string.home_password),
        focusRequester = passwordFocus,
        imeAction = ImeAction.Go,
        onImeAction = signIn,
        enabled = !signingIn,
    )
    Column(Modifier.padding(horizontal = 16.dp, vertical = 8.dp)) {
        when {
            signingIn -> InlineProgress(stringResource(R.string.home_signing_in))
            problem != null -> SetupProblemView(problem)
            else -> Text(
                stringResource(if (asksForUsername) R.string.home_sign_in_account else R.string.home_sign_in_password, computerName),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

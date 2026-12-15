package io.nekohasekai.screensharing.settings

import android.content.Intent
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.outlined.BugReport
import androidx.compose.material.icons.outlined.DataObject
import androidx.compose.material.icons.outlined.Delete
import androidx.compose.material.icons.outlined.DeleteSweep
import androidx.compose.material.icons.outlined.Description
import androidx.compose.material.icons.outlined.Save
import androidx.compose.material.icons.outlined.Share
import androidx.compose.material.icons.outlined.Terminal
import androidx.compose.material3.Badge
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.ListItem
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import io.nekohasekai.libsharing.CrashFile
import io.nekohasekai.screensharing.R
import io.nekohasekai.screensharing.app.AlertHost
import io.nekohasekai.screensharing.app.AlertState
import io.nekohasekai.screensharing.app.CrashReports
import io.nekohasekai.screensharing.app.ListGroup
import io.nekohasekai.screensharing.app.PageScaffold
import io.nekohasekai.screensharing.app.SectionHeader
import io.nekohasekai.screensharing.app.StorageNotice
import io.nekohasekai.screensharing.app.groupItemColors
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import java.io.IOException
import java.text.DateFormat
import java.util.Date

@Composable
internal fun crashReports(onFailure: (() -> Unit)? = null): List<CrashReports.Entry>? {
    val resources = LocalResources.current
    LaunchedEffect(Unit) {
        if (CrashReports.reports != null) return@LaunchedEffect
        try {
            CrashReports.load()
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            StorageNotice.report(resources.getString(R.string.model_load_failed), error)
            onFailure?.invoke()
        }
    }
    return CrashReports.reports
}

@Composable
private fun CrashReports.Entry.dateTime(): String {
    val locale = LocalConfiguration.current.locales[0]
    return remember(crashedAt, locale) {
        DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.MEDIUM, locale).format(Date(crashedAt))
    }
}

@Composable
private fun CrashFile.title(): String = when (name) {
    "metadata.json" -> stringResource(R.string.settings_report_metadata)
    "go.log" -> stringResource(R.string.settings_go_crash_log)
    "jvm.log" -> stringResource(R.string.settings_jvm_crash_log)
    "native.log" -> stringResource(R.string.settings_crash_report)
    else -> name
}

@Composable
internal fun CrashReportView(
    name: String?,
    file: String?,
    navigationIcon: @Composable () -> Unit,
    onOpen: (String) -> Unit,
    onClose: () -> Unit,
) {
    val reports = crashReports(onClose) ?: return
    val report = remember(name) { reports.firstOrNull { it.name == name } }
    val attachment = report?.files?.firstOrNull { it.name == file }
    if ((name != null && report == null) || (file != null && attachment == null)) {
        LaunchedEffect(Unit) { onClose() }
        return
    }
    val resources = LocalResources.current
    val scope = rememberCoroutineScope()
    var alert by remember { mutableStateOf<AlertState?>(null) }
    val title = attachment?.title() ?: report?.dateTime() ?: stringResource(R.string.settings_crash_report)

    fun confirmDelete() {
        alert = AlertState(
            title = if (report == null) resources.getString(R.string.settings_confirm_delete_all) else resources.getString(R.string.delete_named, title),
            actions = listOf(
                AlertState.Action(resources.getString(R.string.cancel), AlertState.Role.Cancel) {},
                AlertState.Action(resources.getString(if (report == null) R.string.settings_delete_all else R.string.delete), AlertState.Role.Destructive) {
                    scope.launch {
                        try {
                            if (report == null) {
                                CrashReports.deleteAll()
                            } else {
                                report.delete()
                                onClose()
                            }
                        } catch (error: CancellationException) {
                            throw error
                        } catch (error: Exception) {
                            if (report == null) runCatching { CrashReports.load() }
                            alert = AlertState.failure(resources.getString(R.string.delete_failed), error)
                        }
                    }
                },
            ),
        )
    }

    PageScaffold(
        title = title,
        navigationIcon = navigationIcon,
        scrollable = reports.isNotEmpty(),
        actions = {
            if (report == null && reports.isNotEmpty()) {
                DeleteAllMenu(::confirmDelete)
            } else if (report != null && attachment == null) {
                ReportActions(report, ::confirmDelete) { alert = it }
            }
        },
    ) {
        when {
            report == null -> ReportList(reports, onOpen)
            attachment == null -> ReportFiles(report) { onOpen("${report.name}/$it") }
            else -> ReportText(report, report.files.indexOf(attachment), onClose)
        }
    }
    AlertHost(alert) { alert = null }
}

@Composable
private fun ReportList(reports: List<CrashReports.Entry>, onOpen: (String) -> Unit) {
    if (reports.isEmpty()) {
        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
            Text(stringResource(R.string.settings_no_crash_reports), color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        return
    }
    ListGroup {
        for (report in reports) {
            key(report.name) {
                ListItem(
                    headlineContent = { Text(report.dateTime(), fontWeight = if (report.isRead) FontWeight.Normal else FontWeight.SemiBold) },
                    leadingContent = if (report.isRead) null else ({ Badge(containerColor = MaterialTheme.colorScheme.primary) }),
                    colors = groupItemColors(),
                    modifier = Modifier.clickable { onOpen(report.name) },
                )
            }
        }
    }
}

@Composable
private fun DeleteAllMenu(onDelete: () -> Unit) {
    var expanded by remember { mutableStateOf(false) }
    Box {
        IconButton(onClick = { expanded = true }) {
            Icon(Icons.Filled.MoreVert, contentDescription = stringResource(R.string.settings_more))
        }
        DropdownMenu(expanded = expanded, onDismissRequest = { expanded = false }) {
            DropdownMenuItem(
                text = { Text(stringResource(R.string.settings_delete_all), color = MaterialTheme.colorScheme.error) },
                leadingIcon = { Icon(Icons.Outlined.DeleteSweep, contentDescription = null, tint = MaterialTheme.colorScheme.error) },
                onClick = {
                    expanded = false
                    onDelete()
                },
            )
        }
    }
}

@Composable
private fun ReportFiles(report: CrashReports.Entry, onOpen: (String) -> Unit) {
    val resources = LocalResources.current
    LaunchedEffect(report) {
        try {
            report.markRead()
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            StorageNotice.report(resources.getString(R.string.save_failed), error)
        }
    }
    SectionHeader(stringResource(R.string.settings_report_files))
    ListGroup {
        for (attachment in report.files) {
            val icon = when (attachment.name) {
                "metadata.json" -> Icons.Outlined.DataObject
                "go.log" -> Icons.Outlined.Terminal
                "jvm.log", "native.log" -> Icons.Outlined.BugReport
                else -> Icons.Outlined.Description
            }
            ListItem(
                headlineContent = { Text(attachment.title()) },
                leadingContent = { Icon(icon, contentDescription = null) },
                colors = groupItemColors(),
                modifier = if (attachment.isBinary) Modifier else Modifier.clickable { onOpen(attachment.name) },
            )
        }
    }
}

@Composable
private fun ReportText(report: CrashReports.Entry, index: Int, onClose: () -> Unit) {
    val resources = LocalResources.current
    var metadata by remember(report, index) { mutableStateOf<Map<String, String>?>(null) }
    var log by remember(report, index) { mutableStateOf<String?>(null) }
    LaunchedEffect(report, index) {
        try {
            val content = report.readText(index)
            if (report.files[index].name == "metadata.json") {
                metadata = Json.decodeFromString<Map<String, String>>(content).filterValues { it.isNotBlank() }
            } else {
                log = content
            }
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            StorageNotice.report(resources.getString(R.string.model_load_failed), error)
            onClose()
        }
    }
    metadata?.let { entries ->
        ListGroup {
            for ((key, value) in entries) {
                ListItem(
                    headlineContent = { Text(key) },
                    supportingContent = { SelectionContainer { Text(value) } },
                    colors = groupItemColors(),
                )
            }
        }
    }
    val text = log ?: return
    ListGroup {
        SelectionContainer {
            Text(
                text,
                modifier = Modifier.padding(16.dp),
                style = MaterialTheme.typography.bodySmall,
                fontFamily = FontFamily.Monospace,
            )
        }
    }
}

@Composable
private fun ReportActions(report: CrashReports.Entry, onDelete: () -> Unit, onError: (AlertState) -> Unit) {
    val context = LocalContext.current
    val resources = LocalResources.current
    val scope = rememberCoroutineScope()
    var expanded by remember { mutableStateOf(false) }
    var exporting by remember { mutableStateOf(false) }

    fun export(destination: Uri?) {
        exporting = true
        scope.launch {
            try {
                val file = report.export()
                if (destination == null) {
                    val uri = FileProvider.getUriForFile(context, "${context.packageName}.files", file)
                    val intent = Intent(Intent.ACTION_SEND).apply {
                        type = "application/zip"
                        putExtra(Intent.EXTRA_STREAM, uri)
                        addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                    }
                    context.startActivity(Intent.createChooser(intent, null))
                } else {
                    withContext(Dispatchers.IO) {
                        val output = context.contentResolver.openOutputStream(destination) ?: throw IOException()
                        output.use { file.inputStream().use { input -> input.copyTo(it) } }
                    }
                }
            } catch (error: CancellationException) {
                throw error
            } catch (error: Exception) {
                onError(AlertState.failure(resources.getString(R.string.save_failed), error))
            } finally {
                exporting = false
            }
        }
    }

    val save = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/zip")) { uri ->
        if (uri != null) export(uri)
    }

    Box {
        IconButton(onClick = { expanded = true }, enabled = !exporting) {
            Icon(Icons.Outlined.Share, contentDescription = stringResource(R.string.settings_share))
        }
        DropdownMenu(expanded = expanded, onDismissRequest = { expanded = false }) {
            DropdownMenuItem(
                text = { Text(stringResource(R.string.save)) },
                leadingIcon = { Icon(Icons.Outlined.Save, contentDescription = null) },
                onClick = {
                    expanded = false
                    save.launch(report.fileName)
                },
            )
            DropdownMenuItem(
                text = { Text(stringResource(R.string.settings_share)) },
                leadingIcon = { Icon(Icons.Outlined.Share, contentDescription = null) },
                onClick = {
                    expanded = false
                    export(null)
                },
            )
        }
    }
    IconButton(onClick = onDelete, enabled = !exporting) {
        Icon(Icons.Outlined.Delete, contentDescription = stringResource(R.string.delete), tint = MaterialTheme.colorScheme.error)
    }
}

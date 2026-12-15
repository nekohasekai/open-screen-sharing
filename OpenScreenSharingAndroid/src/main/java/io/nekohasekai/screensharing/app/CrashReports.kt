package io.nekohasekai.screensharing.app

import android.app.ActivityManager
import android.app.ApplicationExitInfo
import android.os.Build
import android.os.Process
import android.util.Log
import androidx.annotation.RequiresApi
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import io.nekohasekai.libsharing.CrashReport
import io.nekohasekai.libsharing.deleteAllCrashReports
import io.nekohasekai.libsharing.listCrashReports
import io.nekohasekai.libsharing.startCrashReports
import io.nekohasekai.screensharing.App
import io.nekohasekai.screensharing.BuildConfig
import io.nekohasekai.screensharing.model.AppDirectory
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File

object CrashReports {
    private const val TAG = "CrashReports"

    fun install() {
        val root = File(App.instance.noBackupFilesDir, "crash_reports")
        val pending = File(root, "pending")
        val pidFile = File(pending, "android.pid")
        val crashTime = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R && pidFile.exists()) {
            runCatching { collectNativeCrash(pidFile) }
                .onFailure { Log.w(TAG, "Read previous process exit", it) }
                .getOrDefault(0L)
        } else {
            0L
        }

        try {
            startCrashReports(
                root.path,
                "${BuildConfig.VERSION_NAME} (${BuildConfig.VERSION_CODE})",
                "Android ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT}), ${Build.MANUFACTURER} ${Build.MODEL}",
                crashTime,
            )
        } catch (error: Exception) {
            Log.w(TAG, "Start crash reporting", error)
            return
        }

        val previous = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, error ->
            runCatching {
                File(pending, "jvm.log").printWriter().use {
                    it.println("FATAL EXCEPTION: ${thread.name}")
                    error.printStackTrace(it)
                }
            }
            previous?.uncaughtException(thread, error)
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            runCatching { pidFile.writeText(Process.myPid().toString()) }
                .onFailure { Log.w(TAG, "Record process ID", it) }
        }
    }

    @RequiresApi(Build.VERSION_CODES.R)
    private fun collectNativeCrash(pidFile: File): Long {
        val pid = pidFile.readText().toIntOrNull() ?: return 0L
        val manager = App.instance.getSystemService(ActivityManager::class.java) ?: return 0L
        val exit = manager.getHistoricalProcessExitReasons(App.instance.packageName, pid, 1).firstOrNull() ?: return 0L
        if (exit.reason != ApplicationExitInfo.REASON_CRASH_NATIVE || exit.timestamp < pidFile.lastModified()) return 0L

        val pending = pidFile.parentFile
        File(pending, "native.log").writeText("Native crash (pid $pid, status ${exit.status})\n${exit.description.orEmpty()}\n")
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            runCatching {
                exit.traceInputStream?.use { trace ->
                    File(pending, "native.pb").outputStream().use { trace.copyTo(it) }
                }
            }.onFailure { Log.w(TAG, "Read native tombstone", it) }
        }
        return exit.timestamp
    }

    var reports by mutableStateOf<List<Entry>?>(null)
        private set

    suspend fun load() {
        reports = withContext(Dispatchers.IO) {
            listCrashReports().map { Entry(checkNotNull(it)) }
        }
    }

    suspend fun deleteAll() {
        withContext(Dispatchers.IO) {
            deleteAllCrashReports()
            File(AppDirectory.caches, "crash_reports").deleteRecursively()
        }
        reports?.forEach { it.close() }
        reports = emptyList()
    }

    class Entry(private val report: CrashReport) : AutoCloseable {
        val name: String = report.name
        val crashedAt = report.crashedAt
        val files = report.files()
        val fileName = "OpenScreenSharing-$name.zip"
        private val archive get() = File(AppDirectory.caches, "crash_reports/$fileName")

        var isRead by mutableStateOf(report.isRead)
            private set

        suspend fun markRead() {
            if (isRead) return
            withContext(Dispatchers.IO) { report.markRead() }
            isRead = true
        }

        suspend fun readText(index: Int): String = withContext(Dispatchers.IO) { report.readText(index) }

        suspend fun delete() {
            withContext(Dispatchers.IO) {
                report.delete()
                archive.delete()
            }
            close()
            reports = reports?.minus(this)
        }

        override fun close() = report.close()

        suspend fun export(): File = withContext(Dispatchers.IO) {
            val file = archive
            file.parentFile?.mkdirs()
            report.export(file.path)
            file
        }
    }
}

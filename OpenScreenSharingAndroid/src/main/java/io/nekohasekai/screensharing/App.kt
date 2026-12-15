package io.nekohasekai.screensharing

import android.app.Application
import io.nekohasekai.libsharing.setLogHandler
import io.nekohasekai.screensharing.app.CrashReports
import io.nekohasekai.screensharing.session.DecoderCapabilities
import io.nekohasekai.screensharing.session.LibsharingLog
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob

class App : Application() {
    override fun onCreate() {
        super.onCreate()
        instance = this
        setLogHandler(LibsharingLog, -4)
        CrashReports.install()
        DecoderCapabilities.prepare()
    }

    companion object {
        lateinit var instance: App
            private set

        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    }
}

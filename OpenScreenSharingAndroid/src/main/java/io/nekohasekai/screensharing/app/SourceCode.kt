package io.nekohasekai.screensharing.app

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import androidx.core.net.toUri
import io.nekohasekai.screensharing.R

fun openSourceCode(context: Context): AlertState? = try {
    context.startActivity(Intent(Intent.ACTION_VIEW, "https://github.com/nekohasekai/open-screen-sharing".toUri()))
    null
} catch (error: ActivityNotFoundException) {
    AlertState.failure(context.getString(R.string.open_link_failed), error)
}

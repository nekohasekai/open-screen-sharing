package io.nekohasekai.screensharing.sessionui

import android.app.Activity
import android.content.Context
import android.content.ContextWrapper

fun Context.findActivity(): Activity {
    var context = this
    while (context !is Activity) context = (context as ContextWrapper).baseContext
    return context
}

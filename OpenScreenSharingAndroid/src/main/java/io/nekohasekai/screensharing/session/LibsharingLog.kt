package io.nekohasekai.screensharing.session

import android.util.Log
import io.nekohasekai.libsharing.LogHandler

object LibsharingLog : LogHandler {
    private const val TAG = "libsharing"

    override fun log(level: Int, message: String) {
        when {
            level < 0 -> Log.d(TAG, message)
            level < 4 -> Log.i(TAG, message)
            level < 8 -> Log.w(TAG, message)
            else -> Log.e(TAG, message)
        }
    }
}

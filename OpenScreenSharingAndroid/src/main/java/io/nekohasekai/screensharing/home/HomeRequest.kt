package io.nekohasekai.screensharing.home

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

object HomeRequest {
    var pendingNewConnection by mutableStateOf(false)
}

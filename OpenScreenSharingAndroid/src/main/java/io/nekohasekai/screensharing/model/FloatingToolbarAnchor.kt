package io.nekohasekai.screensharing.model

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

@Serializable
enum class FloatingToolbarEdge {
    @SerialName("left")
    Left,

    @SerialName("right")
    Right,

    @SerialName("top")
    Top,

    @SerialName("bottom")
    Bottom,
}

@Serializable
data class FloatingToolbarAnchor(
    val edge: FloatingToolbarEdge = FloatingToolbarEdge.Right,
    val location: Double = 0.2,
)

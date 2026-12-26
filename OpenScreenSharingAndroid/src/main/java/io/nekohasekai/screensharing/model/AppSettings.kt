package io.nekohasekai.screensharing.model

import io.nekohasekai.screensharing.App
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.serializer
import java.util.UUID

object AppSettings {
    var showsDebugInfo: Boolean by Persisted("showsDebugInfo", serializer<Boolean>(), false)

    var cursorStyle: CursorStyle by Persisted("cursorStyle", serializer<CursorStyle>(), CursorStyle.System)

    var pinchZooms: Boolean by Persisted("pinchZooms", serializer<Boolean>(), !App.instance.resources.configuration.isTablet)

    var pictureFillsScreen: Boolean by Persisted("pictureFillsScreen", serializer<Boolean>(), true)

    var followsDeviceOrientation: Boolean by Persisted("followsDeviceOrientation", serializer<Boolean>(), false)

    var usesLaptopModeInPortrait: Boolean by Persisted("usesLaptopModeInPortrait", serializer<Boolean>(), false)

    var floatingToolbarAnchor: FloatingToolbarAnchor by Persisted("floatingToolbarAnchor", serializer<FloatingToolbarAnchor>(), FloatingToolbarAnchor())

    var computerLayout: ComputerLayout by Persisted("computerLayout", serializer<ComputerLayout>(), ComputerLayout.Grid)

    var computerOrder: List<UUID> by Persisted("computerOrder", ListSerializer(UUIDSerializer), emptyList())

    var seenTutorials: Set<String> by Persisted("seenTutorials", serializer<Set<String>>(), emptySet())
}

@Serializable
sealed interface CursorStyle {
    @Serializable
    @SerialName("system")
    data object System : CursorStyle

    @Serializable
    @SerialName("remote")
    data object Remote : CursorStyle

    @Serializable
    @SerialName("theme")
    data class Theme(val id: String) : CursorStyle
}

@Serializable
enum class ComputerLayout {
    @SerialName("grid")
    Grid,

    @SerialName("list")
    List,
}

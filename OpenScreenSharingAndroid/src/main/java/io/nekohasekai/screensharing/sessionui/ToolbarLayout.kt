package io.nekohasekai.screensharing.sessionui

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import io.nekohasekai.screensharing.model.FloatingToolbarAnchor
import io.nekohasekai.screensharing.model.FloatingToolbarEdge
import io.nekohasekai.screensharing.model.PreferenceStore
import io.nekohasekai.screensharing.session.RemotePlatform
import io.nekohasekai.screensharing.session.SessionController
import kotlin.math.abs
import kotlin.math.floor
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sqrt

class ToolbarLayout private constructor(
    private val platform: RemotePlatform,
    private val key: String,
) {
    val defaultBar: List<SessionCommand> = defaultCommands.filter { it.applies(platform) }

    var bar: List<SessionCommand> by mutableStateOf(this.defaultBar)
        private set
    var isCustomized: Boolean by mutableStateOf(false)
        private set

    init {
        val stored = PreferenceStore.value<List<String>>(key)
        if (stored != null) {
            bar = stored.mapNotNull { SessionCommand.of(it) }
            isCustomized = true
        }
    }

    fun otherCommands(category: SessionCommandCategory): List<SessionCommand> = category.commands.filter { it !in bar && it.applies(platform) }

    val isDefault: Boolean get() = bar == defaultBar

    fun move(
        fromOffsets: Collection<Int>,
        toOffset: Int,
    ) {
        val moving = fromOffsets.sorted().map { bar[it] }
        val remaining = bar.filterIndexed { index, _ -> index !in fromOffsets }.toMutableList()
        remaining.addAll(toOffset - fromOffsets.count { it < toOffset }, moving)
        bar = remaining
        save()
    }

    fun move(
        command: SessionCommand,
        offset: Int,
    ) {
        val index = bar.indexOf(command)
        val target = index + offset
        bar =
            bar.toMutableList().apply {
                this[index] = bar[target]
                this[target] = command
            }
        save()
    }

    fun remove(command: SessionCommand) {
        bar = bar.filter { it != command }
        save()
    }

    fun add(command: SessionCommand) {
        bar = bar + command
        save()
    }

    fun reset() {
        bar = defaultBar
        isCustomized = false
        PreferenceStore.remove(key)
    }

    fun plan(
        controller: SessionController,
        slots: Int?,
    ): ToolbarPlan {
        val offered = bar.filter {
            val inInputBar = controller.hasInputArea && (it == SessionCommand.Keyboard || it == SessionCommand.QuickInput)
            !inInputBar && it.isOffered(controller) && it.isEnabled(controller)
        }
        val count = min(max(slots ?: offered.size, 0), offered.size)
        return ToolbarPlan(inBar = offered.take(count), overflow = offered.drop(count))
    }

    private fun save() {
        isCustomized = true
        PreferenceStore.set(key, bar.map { it.rawValue })
    }

    companion object {
        private val defaultCommands =
            listOf(SessionCommand.Displays, SessionCommand.Audio, SessionCommand.PointerLock, SessionCommand.Keyboard, SessionCommand.Clipboard)
        private val mac = ToolbarLayout(RemotePlatform.Mac, "SessionToolbar")
        private val pc = ToolbarLayout(RemotePlatform.Pc, "SessionToolbar.PC")

        fun layout(controller: SessionController): ToolbarLayout = when (controller.info.platform) {
            RemotePlatform.Mac -> mac
            RemotePlatform.Pc -> pc
        }

        private const val MAXIMUM_SLOTS = 8

        fun capsuleSlots(
            width: Dp,
            itemWidth: Dp,
        ): Int {
            val fixed = itemWidth * 2 + capsuleGroupSpacing * 2 + capsuleGroupPadding * 2 + capsuleMargin * 2
            return slots(width - fixed, itemWidth)
        }

        fun floatingSlots(
            length: Dp,
            itemWidth: Dp,
            closes: Boolean,
        ): Int {
            val fixed = capsuleGroupPadding * 2 + itemWidth + (if (closes) itemWidth + capsuleGroupSpacing else 0.dp) + capsuleGroupSpacing
            return slots(length - fixed, itemWidth)
        }

        private fun slots(
            width: Dp,
            itemWidth: Dp,
        ): Int {
            if (width <= 0.dp) return 0
            return min(MAXIMUM_SLOTS, floor(width / itemWidth).toInt())
        }

        val itemSize = 48.dp
        val stashVisibleThickness = 22.dp
        val stashCornerRadius = 11.dp
        val stashHitThickness = 30.dp
        val capsuleGroupSpacing = 8.dp
        val capsuleGroupPadding = 4.dp
        val capsuleMargin = 16.dp
        val floatingMargin = 8.dp
        val dockClearance = 4.dp
        val dockMargin = 16.dp
    }
}

data class ToolbarPlan(
    val inBar: List<SessionCommand>,
    val overflow: List<SessionCommand>,
)

private class EdgeGeometry(
    val cross: Float,
    val start: Float,
    val end: Float,
    val segments: List<Pair<Float, Float>>,
)

fun FloatingToolbarAnchor.point(
    width: Float,
    height: Float,
    ballSize: Float,
    margin: Float,
    clearance: Float,
    obstructions: ScreenObstructions,
): Offset {
    val geometry = edgeGeometry(edge, width, height, ballSize, margin, clearance, obstructions)
    val t = FloatingToolbarGeometry.clamp(location.toFloat(), 0f, 1f)
    val raw = geometry.start + t * (geometry.end - geometry.start)
    val along = clampToSegments(raw, geometry.segments, (geometry.start + geometry.end) / 2f)
    return when (edge) {
        FloatingToolbarEdge.Left, FloatingToolbarEdge.Right -> Offset(geometry.cross, along)
        FloatingToolbarEdge.Top, FloatingToolbarEdge.Bottom -> Offset(along, geometry.cross)
    }
}

fun FloatingToolbarAnchor.stashedAlong(
    ballCenter: Offset,
    width: Float,
    height: Float,
    length: Float,
    thickness: Float,
    margin: Float,
    clearance: Float,
    obstructions: ScreenObstructions,
): Float? {
    val half = length / 2f
    val rawStart: Float
    val rawEnd: Float
    val input: Float
    when (edge) {
        FloatingToolbarEdge.Left -> {
            rawStart = max(margin + half, if (obstructions.topLeft > 0f) obstructions.topLeft + half else 0f)
            rawEnd = height - max(margin + half, if (obstructions.bottomLeft > 0f) obstructions.bottomLeft + half else 0f)
            input = ballCenter.y
        }
        FloatingToolbarEdge.Right -> {
            rawStart = max(margin + half, if (obstructions.topRight > 0f) obstructions.topRight + half else 0f)
            rawEnd = height - max(margin + half, if (obstructions.bottomRight > 0f) obstructions.bottomRight + half else 0f)
            input = ballCenter.y
        }
        FloatingToolbarEdge.Top -> {
            rawStart = max(margin + half, if (obstructions.topLeft > 0f) obstructions.topLeft + half else 0f)
            rawEnd = width - max(margin + half, if (obstructions.topRight > 0f) obstructions.topRight + half else 0f)
            input = ballCenter.x
        }
        FloatingToolbarEdge.Bottom -> {
            rawStart = max(margin + half, if (obstructions.bottomLeft > 0f) obstructions.bottomLeft + half else 0f)
            rawEnd = width - max(margin + half, if (obstructions.bottomRight > 0f) obstructions.bottomRight + half else 0f)
            input = ballCenter.x
        }
    }
    if (rawStart > rawEnd) return null
    var segments = listOf(rawStart to rawEnd)
    val reach = thickness + clearance
    for (occlusion in obstructions.occlusions) {
        when {
            edge == FloatingToolbarEdge.Left && occlusion.left < reach ->
                segments = subtractInterval(occlusion.top - clearance - half, occlusion.bottom + clearance + half, segments)
            edge == FloatingToolbarEdge.Right && occlusion.right > width - reach ->
                segments = subtractInterval(occlusion.top - clearance - half, occlusion.bottom + clearance + half, segments)
            edge == FloatingToolbarEdge.Top && occlusion.top < reach ->
                segments = subtractInterval(occlusion.left - clearance - half, occlusion.right + clearance + half, segments)
            edge == FloatingToolbarEdge.Bottom && occlusion.bottom > height - reach ->
                segments = subtractInterval(occlusion.left - clearance - half, occlusion.right + clearance + half, segments)
        }
    }
    if (segments.isEmpty()) return null
    return clampToSegments(input, segments, (rawStart + rawEnd) / 2f)
}

object FloatingToolbarGeometry {
    fun clamp(
        value: Float,
        low: Float,
        high: Float,
    ): Float = if (low > high) (low + high) / 2f else value.coerceIn(low, high)

    fun clampBall(
        point: Offset,
        width: Float,
        height: Float,
        ballSize: Float,
        margin: Float,
        clearance: Float,
        obstructions: ScreenObstructions,
    ): Offset {
        val half = ballSize / 2f
        val minX = min(margin + half, width / 2f)
        val maxX = max(width - margin - half, width / 2f)
        val minY = min(margin + half, height / 2f)
        val maxY = max(height - margin - half, height / 2f)
        var x = clamp(point.x, minX, maxX)
        var y = clamp(point.y, minY, maxY)
        if (obstructions.topLeft > 0f && x < obstructions.topLeft && y < obstructions.topLeft) {
            if (obstructions.topLeft - x >= obstructions.topLeft - y) {
                y = max(y, min(maxY, cornerSpanInset(obstructions.topLeft, x, half, margin, clearance)))
            } else {
                x = max(x, min(maxX, cornerSpanInset(obstructions.topLeft, y, half, margin, clearance)))
            }
        }
        if (obstructions.topRight > 0f && width - x < obstructions.topRight && y < obstructions.topRight) {
            val rx = width - x
            if (obstructions.topRight - rx >= obstructions.topRight - y) {
                y = max(y, min(maxY, cornerSpanInset(obstructions.topRight, rx, half, margin, clearance)))
            } else {
                x = min(x, max(minX, width - cornerSpanInset(obstructions.topRight, y, half, margin, clearance)))
            }
        }
        if (obstructions.bottomLeft > 0f && x < obstructions.bottomLeft && height - y < obstructions.bottomLeft) {
            val by = height - y
            if (obstructions.bottomLeft - x >= obstructions.bottomLeft - by) {
                y = min(y, max(minY, height - cornerSpanInset(obstructions.bottomLeft, x, half, margin, clearance)))
            } else {
                x = max(x, min(maxX, cornerSpanInset(obstructions.bottomLeft, by, half, margin, clearance)))
            }
        }
        if (obstructions.bottomRight > 0f && width - x < obstructions.bottomRight && height - y < obstructions.bottomRight) {
            val rx = width - x
            val by = height - y
            if (obstructions.bottomRight - rx >= obstructions.bottomRight - by) {
                y = min(y, max(minY, height - cornerSpanInset(obstructions.bottomRight, rx, half, margin, clearance)))
            } else {
                x = min(x, max(minX, width - cornerSpanInset(obstructions.bottomRight, by, half, margin, clearance)))
            }
        }
        for (occlusion in obstructions.occlusions) {
            val left = occlusion.left - clearance - half
            val right = occlusion.right + clearance + half
            val top = occlusion.top - clearance - half
            val bottom = occlusion.bottom + clearance + half
            if (x > left && x < right && y > top && y < bottom) {
                val escapes = buildList {
                    if (left >= minX) add(Offset(left, y) to (x - left))
                    if (right <= maxX) add(Offset(right, y) to (right - x))
                    if (top >= minY) add(Offset(x, top) to (y - top))
                    if (bottom <= maxY) add(Offset(x, bottom) to (bottom - y))
                }
                escapes.minByOrNull { it.second }?.let { (escaped, _) ->
                    x = escaped.x
                    y = escaped.y
                }
            }
        }
        return Offset(x, y)
    }

    fun snap(
        point: Offset,
        width: Float,
        height: Float,
        ballSize: Float,
        margin: Float,
        clearance: Float,
        obstructions: ScreenObstructions,
    ): FloatingToolbarAnchor {
        val clamped = clampBall(point, width, height, ballSize, margin, clearance, obstructions)
        var bestAnchor = FloatingToolbarAnchor()
        var bestDistance = Float.MAX_VALUE
        for (edge in FloatingToolbarEdge.entries) {
            val geometry = edgeGeometry(edge, width, height, ballSize, margin, clearance, obstructions)
            val inputAlong = if (edge == FloatingToolbarEdge.Left || edge == FloatingToolbarEdge.Right) clamped.y else clamped.x
            val snappedAlong = clampToSegments(inputAlong, geometry.segments, (geometry.start + geometry.end) / 2f)
            val candidate =
                if (edge == FloatingToolbarEdge.Left || edge == FloatingToolbarEdge.Right) {
                    Offset(geometry.cross, snappedAlong)
                } else {
                    Offset(snappedAlong, geometry.cross)
                }
            val distance = hypot(clamped.x - candidate.x, clamped.y - candidate.y)
            if (distance < bestDistance) {
                bestDistance = distance
                val span = geometry.end - geometry.start
                val location = if (span > 0f) clamp((snappedAlong - geometry.start) / span, 0f, 1f).toDouble() else 0.5
                bestAnchor = FloatingToolbarAnchor(edge, location)
            }
        }
        return bestAnchor
    }

    fun localObstructions(
        obstructions: ScreenObstructions,
        density: Float,
        insetLeftPx: Int,
        insetTopPx: Int,
        insetRightPx: Int,
        insetBottomPx: Int,
    ): ScreenObstructions {
        val dx = -insetLeftPx.toFloat()
        val dy = -insetTopPx.toFloat()
        return ScreenObstructions(
            occlusions =
            obstructions.occlusions.map {
                Rect(
                    (it.left + dx) / density,
                    (it.top + dy) / density,
                    (it.right + dx) / density,
                    (it.bottom + dy) / density,
                )
            },
            topLeft = if (insetLeftPx == 0 && insetTopPx == 0) obstructions.topLeft / density else 0f,
            topRight = if (insetRightPx == 0 && insetTopPx == 0) obstructions.topRight / density else 0f,
            bottomLeft = if (insetLeftPx == 0 && insetBottomPx == 0) obstructions.bottomLeft / density else 0f,
            bottomRight = if (insetRightPx == 0 && insetBottomPx == 0) obstructions.bottomRight / density else 0f,
        )
    }
}

private fun cornerSpanInset(
    radius: Float,
    crossOffset: Float,
    ballRadius: Float,
    margin: Float,
    clearance: Float,
): Float {
    val base = margin + ballRadius
    if (radius <= crossOffset) return base
    val dx = radius - crossOffset
    val limit = radius - ballRadius - clearance
    if (limit <= dx) return max(base, radius)
    return max(base, radius - sqrt(limit * limit - dx * dx))
}

private fun subtractInterval(
    cutLow: Float,
    cutHigh: Float,
    segments: List<Pair<Float, Float>>,
): List<Pair<Float, Float>> {
    if (cutLow >= cutHigh) return segments
    val result = ArrayList<Pair<Float, Float>>(segments.size + 1)
    for ((low, high) in segments) {
        if (cutHigh <= low || cutLow >= high) {
            result.add(low to high)
        } else {
            if (cutLow > low) result.add(low to cutLow)
            if (cutHigh < high) result.add(cutHigh to high)
        }
    }
    return result
}

private fun clampToSegments(
    value: Float,
    segments: List<Pair<Float, Float>>,
    fallback: Float,
): Float {
    if (segments.isEmpty()) return fallback
    for ((low, high) in segments) {
        if (value in low..high) return value
    }
    var best = segments[0].first
    var bestDistance = abs(value - best)
    for ((low, high) in segments) {
        for (candidate in listOf(low, high)) {
            val distance = abs(value - candidate)
            if (distance < bestDistance) {
                bestDistance = distance
                best = candidate
            }
        }
    }
    return best
}

private fun edgeGeometry(
    edge: FloatingToolbarEdge,
    width: Float,
    height: Float,
    ballSize: Float,
    margin: Float,
    clearance: Float,
    obstructions: ScreenObstructions,
): EdgeGeometry {
    val half = ballSize / 2f
    val cross: Float
    val rawStart: Float
    val rawEnd: Float
    when (edge) {
        FloatingToolbarEdge.Left -> {
            cross = min(margin + half, width / 2f)
            rawStart = cornerSpanInset(obstructions.topLeft, cross, half, margin, clearance)
            rawEnd = height - cornerSpanInset(obstructions.bottomLeft, cross, half, margin, clearance)
        }
        FloatingToolbarEdge.Right -> {
            cross = max(width - margin - half, width / 2f)
            val offset = width - cross
            rawStart = cornerSpanInset(obstructions.topRight, offset, half, margin, clearance)
            rawEnd = height - cornerSpanInset(obstructions.bottomRight, offset, half, margin, clearance)
        }
        FloatingToolbarEdge.Top -> {
            cross = min(margin + half, height / 2f)
            rawStart = cornerSpanInset(obstructions.topLeft, cross, half, margin, clearance)
            rawEnd = width - cornerSpanInset(obstructions.topRight, cross, half, margin, clearance)
        }
        FloatingToolbarEdge.Bottom -> {
            cross = max(height - margin - half, height / 2f)
            val offset = height - cross
            rawStart = cornerSpanInset(obstructions.bottomLeft, offset, half, margin, clearance)
            rawEnd = width - cornerSpanInset(obstructions.bottomRight, offset, half, margin, clearance)
        }
    }
    val start = if (rawStart <= rawEnd) rawStart else (rawStart + rawEnd) / 2f
    val end = if (rawStart <= rawEnd) rawEnd else start
    var segments = listOf(start to end)
    for (occlusion in obstructions.occlusions) {
        when (edge) {
            FloatingToolbarEdge.Left, FloatingToolbarEdge.Right -> {
                if (occlusion.right + clearance - 0.01f > cross - half && occlusion.left - clearance + 0.01f < cross + half) {
                    segments = subtractInterval(occlusion.top - clearance - half, occlusion.bottom + clearance + half, segments)
                }
            }
            FloatingToolbarEdge.Top, FloatingToolbarEdge.Bottom -> {
                if (occlusion.bottom + clearance - 0.01f > cross - half && occlusion.top - clearance + 0.01f < cross + half) {
                    segments = subtractInterval(occlusion.left - clearance - half, occlusion.right + clearance + half, segments)
                }
            }
        }
    }
    return EdgeGeometry(cross, start, end, segments)
}

enum class FloatingToolbarDirection {
    Left,
    Right,
    Up,
    Down,
    ;

    val vertical: Boolean get() = this == Up || this == Down
}

data class FloatingToolbarPlacement(
    val ballCenter: Offset,
    val direction: FloatingToolbarDirection,
    val slots: Int,
) {
    companion object {
        fun of(
            width: Dp,
            height: Dp,
            anchor: FloatingToolbarAnchor,
            itemWidth: Dp,
            closes: Boolean,
            obstructions: ScreenObstructions,
        ): FloatingToolbarPlacement {
            val ballMargin = (ToolbarLayout.floatingMargin + ToolbarLayout.capsuleGroupPadding).value
            val clearance = ToolbarLayout.dockClearance.value
            val gap = ToolbarLayout.capsuleGroupSpacing.value
            val w = width.value
            val h = height.value
            val center = anchor.point(w, h, itemWidth.value, ballMargin, clearance, obstructions)
            val half = itemWidth.value / 2f
            val barHalf = half + ToolbarLayout.capsuleGroupPadding.value

            fun space(direction: FloatingToolbarDirection): Pair<Dp, Boolean> {
                val occlusions = obstructions.occlusions
                val frame = when (direction) {
                    FloatingToolbarDirection.Right -> {
                        DirectionFrame(center.x, center.y, w, h, obstructions.topRight, obstructions.bottomRight, occlusions)
                    }
                    FloatingToolbarDirection.Left -> {
                        DirectionFrame(w - center.x, center.y, w, h, obstructions.topLeft, obstructions.bottomLeft, occlusions.map { Rect(w - it.right, it.top, w - it.left, it.bottom) })
                    }
                    FloatingToolbarDirection.Down -> {
                        DirectionFrame(center.y, center.x, h, w, obstructions.bottomLeft, obstructions.bottomRight, occlusions.map { Rect(it.top, it.left, it.bottom, it.right) })
                    }
                    FloatingToolbarDirection.Up -> {
                        DirectionFrame(h - center.y, center.x, h, w, obstructions.topLeft, obstructions.topRight, occlusions.map { Rect(h - it.bottom, it.left, h - it.top, it.right) })
                    }
                }
                val start = frame.along + half + gap
                var maxCenter = frame.length - ballMargin - half
                if (frame.cross < frame.lowCorner) {
                    maxCenter = min(maxCenter, frame.length - cornerSpanInset(frame.lowCorner, frame.cross, half, ballMargin, clearance))
                }
                if (frame.crossLength - frame.cross < frame.highCorner) {
                    maxCenter = min(maxCenter, frame.length - cornerSpanInset(frame.highCorner, frame.crossLength - frame.cross, half, ballMargin, clearance))
                }
                val unoccluded = maxCenter + barHalf
                var limit = unoccluded
                for (occlusion in frame.occlusions) {
                    if (occlusion.bottom + clearance - 0.01f > frame.cross - barHalf &&
                        occlusion.top - clearance + 0.01f < frame.cross + barHalf &&
                        occlusion.right > frame.along
                    ) {
                        limit = min(limit, occlusion.left - clearance)
                    }
                }
                return max(0f, limit - start).dp to (limit < unoccluded - 0.5f)
            }

            val primary = when (anchor.edge) {
                FloatingToolbarEdge.Left, FloatingToolbarEdge.Right -> if (center.y <= h / 2f) FloatingToolbarDirection.Down else FloatingToolbarDirection.Up
                FloatingToolbarEdge.Top, FloatingToolbarEdge.Bottom -> if (center.x <= w / 2f) FloatingToolbarDirection.Right else FloatingToolbarDirection.Left
            }
            val (primarySpace, primaryOccluded) = space(primary)
            val chosen = if (!primaryOccluded) {
                primary
            } else {
                val opposite = when (primary) {
                    FloatingToolbarDirection.Left -> FloatingToolbarDirection.Right
                    FloatingToolbarDirection.Right -> FloatingToolbarDirection.Left
                    FloatingToolbarDirection.Up -> FloatingToolbarDirection.Down
                    FloatingToolbarDirection.Down -> FloatingToolbarDirection.Up
                }
                val inward = when (anchor.edge) {
                    FloatingToolbarEdge.Left -> FloatingToolbarDirection.Right
                    FloatingToolbarEdge.Right -> FloatingToolbarDirection.Left
                    FloatingToolbarEdge.Top -> FloatingToolbarDirection.Down
                    FloatingToolbarEdge.Bottom -> FloatingToolbarDirection.Up
                }
                val oppositeSpace = space(opposite).first
                val bestAlong = if (oppositeSpace > primarySpace) opposite else primary
                val bestAlongSpace = maxOf(oppositeSpace, primarySpace)
                if (ToolbarLayout.floatingSlots(bestAlongSpace, itemWidth, closes) > 0 || space(inward).first <= bestAlongSpace) bestAlong else inward
            }
            return FloatingToolbarPlacement(
                ballCenter = center,
                direction = chosen,
                slots = ToolbarLayout.floatingSlots(space(chosen).first, itemWidth, closes),
            )
        }
    }
}

private class DirectionFrame(
    val along: Float,
    val cross: Float,
    val length: Float,
    val crossLength: Float,
    val lowCorner: Float,
    val highCorner: Float,
    val occlusions: List<Rect>,
)

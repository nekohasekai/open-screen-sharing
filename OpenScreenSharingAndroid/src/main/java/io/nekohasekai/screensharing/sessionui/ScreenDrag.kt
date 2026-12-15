package io.nekohasekai.screensharing.sessionui

import android.content.ClipData
import android.content.ClipDescription
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Point
import android.os.SystemClock
import android.view.DragEvent
import android.view.View
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.core.content.ContextCompat
import io.nekohasekai.screensharing.R
import io.nekohasekai.screensharing.session.PointerButtons
import io.nekohasekai.screensharing.session.RemoteDragOffer
import io.nekohasekai.screensharing.session.SessionController
import java.io.File
import java.util.UUID
import kotlin.math.max
import kotlin.math.roundToInt

class ScreenDrag(
    private val view: RemoteScreenView,
    private val controller: SessionController,
    private val input: ScreenInput,
) {
    data class TouchKey(val downTime: Long, val pointerId: Int)

    private class Drag(val offer: RemoteDragOffer, val folder: File)

    private var attemptedTouch: TouchKey? = null
    var takenTouch: TouchKey? = null
        private set
    private var drag: Drag? = null
    private var relative = false
    private var last: Pair<Offset, Long>? = null
    private var isOverMac = true
    private var droppedOnMac = false

    val isDragging: Boolean get() = drag != null

    fun begin(
        touch: TouchKey,
        location: Offset,
        relative: Boolean,
    ) {
        if (controller.remoteDragOffer == null || drag != null || touch == attemptedTouch) return
        attemptedTouch = touch
        this.relative = relative
        last = location to SystemClock.uptimeMillis()
        val offer = controller.takeRemoteDrag() ?: return
        val folder = File(RemoteFileProvider.dragsFolder, UUID.randomUUID().toString())
        val offered = RemoteFileProvider.offer(controller, offer.items, folder)
        val description = ClipDescription(offered.first().name, offered.map { it.mimeType }.distinct().toTypedArray())
        val clip = ClipData(description, ClipData.Item(offered.first().uri))
        for (item in offered.drop(1)) clip.addItem(ClipData.Item(item.uri))
        val drag = Drag(offer, folder)
        this.drag = drag
        takenTouch = touch
        isOverMac = true
        droppedOnMac = false
        if (view.startDragAndDrop(clip, Preview(drag), drag, View.DRAG_FLAG_GLOBAL or View.DRAG_FLAG_GLOBAL_URI_READ)) return
        RemoteFileProvider.discard(folder)
        finish()
    }

    fun onDragEvent(event: DragEvent): Boolean {
        val drag = drag?.takeIf { it === event.localState } ?: return false
        when (event.action) {
            DragEvent.ACTION_DRAG_LOCATION -> moved(drag, Offset(event.x, event.y))
            DragEvent.ACTION_DRAG_EXITED -> {
                last = null
                setOverMac(drag, false)
            }
            DragEvent.ACTION_DROP -> {
                moved(drag, Offset(event.x, event.y))
                if (!isOverMac) return false
                droppedOnMac = true
                controller.release(PointerButtons.Primary)
            }
            DragEvent.ACTION_DRAG_ENDED -> {
                if (!droppedOnMac) controller.cancelRemoteDrag()
                if (droppedOnMac || !event.result) RemoteFileProvider.discard(drag.folder)
                finish()
            }
        }
        return true
    }

    private fun finish() {
        drag = null
        takenTouch = null
        last = null
    }

    private fun moved(drag: Drag, location: Offset) {
        val now = SystemClock.uptimeMillis()
        val surface = view.surface
        if (relative) {
            last?.let { (previous, time) ->
                val delta = location - previous
                input.movePointer(delta, delta.getDistance() / max((now - time) / 1000f, 0.001f))
            }
            setOverMac(drag, true)
        } else if (surface.imageRect.intersect(Rect(0f, 0f, view.width.toFloat(), view.height.toFloat())).contains(location)) {
            controller.movePointer(surface.imagePoint(location))
            setOverMac(drag, true)
        } else {
            setOverMac(drag, false)
        }
        last = location to now
    }

    private fun setOverMac(drag: Drag, over: Boolean) {
        if (over == isOverMac) return
        isOverMac = over
        view.updateDragShadow(Preview(drag))
    }

    private inner class Preview(drag: Drag) : View.DragShadowBuilder() {
        private val image = drag.offer.image
        private val icon = if (image != null) {
            null
        } else {
            ContextCompat.getDrawable(
                this@ScreenDrag.view.context,
                if (drag.offer.items.first().isFolder) R.drawable.input_drag_folder else R.drawable.input_drag_file,
            )
        }
        private val width: Int
        private val height: Int

        init {
            if (image != null) {
                val scale = this@ScreenDrag.view.surface.displayScale
                width = max(1, (image.width * scale).roundToInt())
                height = max(1, (image.height * scale).roundToInt())
            } else {
                width = (ICON_SIZE * this@ScreenDrag.view.resources.displayMetrics.density).roundToInt()
                height = width
            }
        }

        override fun onProvideShadowMetrics(outShadowSize: Point, outShadowTouchPoint: Point) {
            outShadowSize.set(width, height)
            outShadowTouchPoint.set(width / 2, height / 2)
        }

        override fun onDrawShadow(canvas: Canvas) {
            if (isOverMac) return
            if (image != null) {
                canvas.drawBitmap(image, null, android.graphics.Rect(0, 0, width, height), Paint(Paint.FILTER_BITMAP_FLAG))
            } else if (icon != null) {
                icon.setBounds(0, 0, width, height)
                icon.draw(canvas)
            }
        }
    }

    private companion object {
        const val ICON_SIZE = 48f
    }
}

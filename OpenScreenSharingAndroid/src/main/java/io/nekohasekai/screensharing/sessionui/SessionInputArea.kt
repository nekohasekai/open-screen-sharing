package io.nekohasekai.screensharing.sessionui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraintsScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.adaptive.currentWindowAdaptiveInfo
import androidx.compose.runtime.Composable
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.input.pointer.pointerInteropFilter
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.onLongClick
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import io.nekohasekai.screensharing.R
import io.nekohasekai.screensharing.model.AppSettings
import io.nekohasekai.screensharing.session.PointerButtons
import io.nekohasekai.screensharing.session.SessionController

data class SessionInputLayout(
    val screenHeight: Dp,
    val inputTop: Dp = screenHeight,
    val showsToolbar: Boolean = true,
)

@Composable
fun BoxWithConstraintsScope.sessionInputLayout(controller: SessionController, keyInput: KeyInputProxy?): SessionInputLayout? {
    if (!AppSettings.followsDeviceOrientation || !AppSettings.usesLaptopModeInPortrait || maxHeight <= maxWidth || !controller.mode.controls) return null
    val density = LocalDensity.current
    val keyboard = with(density) { (keyInput?.onScreenKeyboardHeight ?: 0).toDp() }
    val hinge = currentWindowAdaptiveInfo().windowPosture.hingeList.firstOrNull { it.isSeparating || it.isOccluding }
    if (hinge != null) {
        if (hinge.isVertical) return null
        val top = with(density) { hinge.bounds.top.toDp() }
        val bottom = with(density) { hinge.bounds.bottom.toDp() }
        if (keyboard == 0.dp) return SessionInputLayout(top, bottom)
        val keyboardTop = maxHeight - keyboard
        if (keyboardTop - bottom >= KEYBOARD_ACCESSORY_HEIGHT) return SessionInputLayout(top, bottom, showsToolbar = false)
        val height = minOf(top, keyboardTop) - KEYBOARD_ACCESSORY_HEIGHT
        return if (height > 0.dp) SessionInputLayout(height, showsToolbar = false) else null
    }
    var screenHeight by remember(maxWidth, maxHeight) { mutableStateOf(maxHeight / 2) }
    if (keyboard == 0.dp) return SessionInputLayout(screenHeight)
    val height = maxHeight - keyboard - KEYBOARD_ACCESSORY_HEIGHT * 2
    if (height <= 0.dp) return null
    SideEffect { screenHeight = height }
    return SessionInputLayout(height)
}

@OptIn(ExperimentalComposeUiApi::class, ExperimentalMaterial3Api::class)
@Composable
fun SessionInputArea(
    controller: SessionController,
    view: RemoteScreenView?,
    layout: SessionInputLayout,
    plan: ToolbarPlan,
    closesToolbar: Boolean,
) {
    Column(
        Modifier
            .fillMaxSize()
            .padding(top = layout.inputTop)
            .background(MaterialTheme.colorScheme.surfaceContainer)
            .windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Bottom + WindowInsetsSides.Horizontal)),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        if (layout.showsToolbar) {
            Box(Modifier.height(KEYBOARD_ACCESSORY_HEIGHT), contentAlignment = Alignment.Center) {
                SessionCommandBar(controller, plan, closesToolbar, controller::close)
            }
        }
        if (controller.isControlling || controller.isKeyboardVisible) {
            KeyboardAccessoryBar(controller)
        }
        if (controller.isControlling && view != null && view.keyInput.onScreenKeyboardHeight == 0) {
            val click = stringResource(R.string.screen_click)
            val rightClick = stringResource(R.string.screen_right_click)
            Box(
                Modifier
                    .fillMaxSize()
                    .padding(start = 12.dp, end = 12.dp, top = 4.dp, bottom = 12.dp)
                    .border(1.dp, MaterialTheme.colorScheme.outlineVariant, RoundedCornerShape(28.dp))
                    .semantics {
                        onClick(click) {
                            controller.click(PointerButtons.Primary)
                            true
                        }
                        onLongClick(rightClick) {
                            controller.click(PointerButtons.Secondary)
                            true
                        }
                    }.pointerInteropFilter { view.input.onTouchEvent(it, onTrackpad = true) },
            )
        }
    }
}

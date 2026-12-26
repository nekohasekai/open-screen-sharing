package io.nekohasekai.screensharing.sessionui

import android.widget.Toast
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.absoluteOffset
import androidx.compose.foundation.layout.add
import androidx.compose.foundation.layout.captionBar
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBars
import androidx.compose.foundation.layout.systemGestures
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.systemGestureExclusion
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.UploadFile
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.AbsoluteAlignment
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.boundsInWindow
import androidx.compose.ui.layout.layout
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntRect
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import io.nekohasekai.screensharing.R
import io.nekohasekai.screensharing.app.AlertHost
import io.nekohasekai.screensharing.app.AppTheme
import io.nekohasekai.screensharing.app.FormDialog
import io.nekohasekai.screensharing.model.AppSettings
import io.nekohasekai.screensharing.session.ScreenPicture
import io.nekohasekai.screensharing.session.SessionController
import io.nekohasekai.screensharing.settings.QuickInputView
import kotlinx.coroutines.flow.drop
import kotlin.math.min
import kotlin.math.roundToInt

@Composable
fun SessionScreen(
    controller: SessionController,
    onView: (RemoteScreenView) -> Unit = {},
) {
    val density = LocalDensity.current
    val layoutDirection = LocalLayoutDirection.current
    var screenView by remember { mutableStateOf<RemoteScreenView?>(null) }

    BoxWithConstraints(
        Modifier
            .fillMaxSize()
            .background(Color.Black),
    ) {
        val inputLayout = sessionInputLayout(controller, screenView?.keyInput)
        val screenHeight = inputLayout?.screenHeight ?: maxHeight
        val inputToolbar = inputLayout?.showsToolbar == true
        val itemSize = ToolbarLayout.itemSize
        val obstructions = screenView?.obstructions ?: ScreenObstructions()
        val dock =
            if (inputToolbar || controller.pictureMatchesWindow) {
                null
            } else {
                with(density) { ToolbarDock.of(screenView?.letterbox, ToolbarDock.barThickness.toPx(), ToolbarLayout.dockClearance.toPx()) }
            }
        val safeInsets = WindowInsets.systemBars.union(WindowInsets.displayCutout)
        val floatingInsets =
            WindowInsets.systemBars
                .union(WindowInsets.captionBar)
                .union(WindowInsets.ime)
                .add(WindowInsets(bottom = if (inputLayout == null && controller.isKeyboardVisible) KEYBOARD_ACCESSORY_HEIGHT else 0.dp))
                .union(WindowInsets(bottom = maxHeight - screenHeight))
        val closesToolbar = WindowInsets.captionBar.getTop(density) == 0
        val placement: FloatingToolbarPlacement?
        val toolbarSlots: Int
        if (inputToolbar) {
            placement = null
            val insets = safeInsets.getLeft(density, layoutDirection) + safeInsets.getRight(density, layoutDirection)
            toolbarSlots = ToolbarLayout.capsuleSlots(maxWidth - with(density) { insets.toDp() }, itemSize)
        } else if (dock != null) {
            placement = null
            toolbarSlots = ToolbarLayout.capsuleSlots(with(density) { dock.length.toDp() }, itemSize)
        } else {
            val insetLeft = floatingInsets.getLeft(density, layoutDirection)
            val insetTop = floatingInsets.getTop(density)
            val insetRight = floatingInsets.getRight(density, layoutDirection)
            val insetBottom = floatingInsets.getBottom(density)
            placement =
                FloatingToolbarPlacement.of(
                    width = with(density) { (constraints.maxWidth - insetLeft - insetRight).toDp() },
                    height = with(density) { (constraints.maxHeight - insetTop - insetBottom).toDp() },
                    anchor = AppSettings.floatingToolbarAnchor,
                    itemWidth = itemSize,
                    closes = closesToolbar,
                    obstructions =
                    FloatingToolbarGeometry.localObstructions(
                        obstructions = obstructions,
                        density = density.density,
                        insetLeftPx = insetLeft,
                        insetTopPx = insetTop,
                        insetRightPx = insetRight,
                        insetBottomPx = insetBottom,
                    ),
                )
            toolbarSlots = placement.slots
        }
        val plan = ToolbarLayout.layout(controller).plan(controller, toolbarSlots)
        val pointerLockAvailable = SessionCommand.PointerLock.isOffered(controller) && controller.canLockPointer
        val docked = inputToolbar || dock != null
        SideEffect {
            controller.hasInputArea = inputLayout != null
            controller.isToolbarDocked = docked
        }
        val pointerLockPaused =
            (controller.isToolbarVisible && !docked) || controller.isZoomModeOn || !controller.isControlling ||
                controller.isKeyboardVisible || controller.picture == ScreenPicture.None || controller.isShowingResolution ||
                controller.isCustomizingToolbar || controller.isEditingQuickInputs || controller.credentialPrompt != null ||
                controller.alert != null
        val locksPointer =
            controller.isPointerLockOn && pointerLockAvailable && !pointerLockPaused && controller.pointerLockCanResume &&
                (!docked || controller.isSystemPointerOverPicture)

        val available by rememberUpdatedState(pointerLockAvailable)
        val paused by rememberUpdatedState(pointerLockPaused)
        LaunchedEffect(controller) {
            snapshotFlow { available }.drop(1).collect { controller.pointerLockAvailabilityDidChange(it) }
        }
        LaunchedEffect(controller) {
            snapshotFlow { paused }.drop(1).collect { if (!it && !controller.pointerLockCanResume) controller.setPointerLock(false) }
        }
        LaunchedEffect(screenView, locksPointer) {
            screenView?.input?.setLocksPointer(locksPointer)
        }
        val resolutionAvailable = SessionCommand.Resolution.isOffered(controller) && SessionCommand.Resolution.isEnabled(controller)
        LaunchedEffect(resolutionAvailable) {
            if (!resolutionAvailable) controller.isShowingResolution = false
        }

        Box(Modifier.fillMaxWidth().height(screenHeight)) {
            RemoteScreen(controller, Modifier.fillMaxSize()) { view ->
                screenView = view
                onView(view)
            }
            if (controller.dropTarget == SessionController.DropTarget.Desktop) {
                DesktopDropHighlight()
            }
            AppTheme(darkTheme = true) {
                SessionStatusOverlay(controller, controller::close)
            }
        }

        if (AppSettings.showsDebugInfo && controller.phase.isActive) {
            val debugObstructions = screenView?.debugInfoObstructions
            DebugInfoView(
                controller,
                Modifier.layout { measurable, constraints ->
                    val placeable = measurable.measure(constraints.copy(minWidth = 0, minHeight = 0))
                    val rtl = layoutDirection == LayoutDirection.Rtl
                    val inset = debugObstructions?.topCornerInset(
                        left = rtl,
                        area = Rect(0f, 0f, constraints.maxWidth.toFloat(), constraints.maxHeight.toFloat()),
                        size = Size(placeable.width.toFloat(), placeable.height.toFloat()),
                    )?.roundToInt()
                    val margin = 8.dp.roundToPx()
                    val top = inset ?: (safeInsets.getTop(this) + margin)
                    val end = inset ?: ((if (rtl) safeInsets.getLeft(this, layoutDirection) else safeInsets.getRight(this, layoutDirection)) + margin)
                    layout(constraints.maxWidth, constraints.maxHeight) {
                        placeable.place(if (rtl) end else constraints.maxWidth - end - placeable.width, top)
                    }
                },
            )
        }
        if (controller.isControlling) {
            val gestures = WindowInsets.systemGestures
            val left = gestures.getLeft(density, LayoutDirection.Ltr)
            val right = gestures.getRight(density, LayoutDirection.Ltr)
            val screenPixels = with(density) { screenHeight.roundToPx() }
            val height = min(screenPixels, with(density) { MAXIMUM_GESTURE_EXCLUSION.roundToPx() })
            val top = (screenPixels - height) / 2
            val pictureLeft =
                screenView?.letterbox
                    ?.left
                    ?.takeIf { it.width > 0 }
                    ?.right ?: 0f
            if (left > 0 && pictureLeft < left) {
                GestureExclusion(IntRect(0, top, left, top + height))
            }
            if (right > 0 && pictureLeft < right) {
                GestureExclusion(IntRect(constraints.maxWidth - right, top, constraints.maxWidth, top + height))
            }
        }
        if (dock != null) {
            DockedToolbar(controller, plan, dock, closesToolbar, controller::close)
        }
        if (placement != null) {
            FloatingToolbar(controller, plan, placement, floatingInsets, obstructions, closesToolbar, controller::close)
        }
        if (inputLayout != null) {
            AppTheme(darkTheme = true) {
                SessionInputArea(controller, screenView, inputLayout, plan, closesToolbar)
            }
        } else if (controller.isKeyboardVisible) {
            val view = screenView
            DisposableEffect(view) {
                onDispose { view?.accessoryBarWindowTop = null }
            }
            KeyboardAccessoryBar(
                controller,
                Modifier
                    .align(Alignment.BottomCenter)
                    .windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Bottom + WindowInsetsSides.Horizontal))
                    .onGloballyPositioned { view?.accessoryBarWindowTop = it.boundsInWindow().top },
            )
        }

        if (controller.isCustomizingToolbar) {
            CustomizeToolbarView(controller, toolbarSlots) { controller.isCustomizingToolbar = false }
        }
    }

    if (controller.isEditingQuickInputs) {
        FormDialog(onDismissRequest = { controller.isEditingQuickInputs = false }) {
            QuickInputView(onClose = { controller.isEditingQuickInputs = false })
        }
    }
    if (controller.isShowingResolution) {
        ResolutionPanel(controller) { controller.isShowingResolution = false }
    }
    AlertHost(controller.alert) { controller.alert = null }
    val context = LocalContext.current
    val notice = controller.notice
    var toast by remember { mutableStateOf<Toast?>(null) }
    LaunchedEffect(notice) {
        if (notice == null) return@LaunchedEffect
        controller.notice = null
        toast?.cancel()
        toast = Toast.makeText(context, notice.message, Toast.LENGTH_SHORT).apply { show() }
    }
    controller.credentialPrompt?.let { prompt ->
        key(prompt.id) {
            CredentialsView(
                prompt = prompt,
                computerName = controller.title,
                onSubmit = { credentials, remembers -> controller.submitCredentials(credentials, remembers) },
                onCancel = controller::cancelCredentials,
            )
        }
    }
}

@Composable
private fun DesktopDropHighlight() {
    Box(
        Modifier
            .fillMaxSize()
            .border(4.dp, MaterialTheme.colorScheme.primary, RoundedCornerShape(24.dp)),
        contentAlignment = Alignment.Center,
    ) {
        Surface(shape = CircleShape, color = MaterialTheme.colorScheme.primaryContainer, shadowElevation = 3.dp) {
            Row(
                Modifier.padding(horizontal = 20.dp, vertical = 14.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(Icons.Outlined.UploadFile, contentDescription = null)
                Text(stringResource(R.string.chrome_send_to_desktop), style = MaterialTheme.typography.titleMedium)
            }
        }
    }
}

@Composable
private fun BoxScope.GestureExclusion(rect: IntRect) {
    val density = LocalDensity.current
    Box(
        Modifier
            .align(AbsoluteAlignment.TopLeft)
            .absoluteOffset { IntOffset(rect.left, rect.top) }
            .size(with(density) { DpSize(rect.width.toDp(), rect.height.toDp()) })
            .systemGestureExclusion(),
    )
}

private val MAXIMUM_GESTURE_EXCLUSION = 200.dp

package io.nekohasekai.screensharing.app

import io.nekohasekai.screensharing.model.AppSettings
import io.nekohasekai.screensharing.model.SessionQuality
import io.nekohasekai.screensharing.model.ShortcutAction
import io.nekohasekai.screensharing.session.DisplaySelection
import io.nekohasekai.screensharing.session.RemotePlatform
import io.nekohasekai.screensharing.session.ScaleMode
import io.nekohasekai.screensharing.session.SessionController
import io.nekohasekai.screensharing.session.SessionMode
import io.nekohasekai.screensharing.session.SessionPhase
import io.nekohasekai.screensharing.session.SystemCommand
import io.nekohasekai.screensharing.sessionui.SessionCommand
import io.nekohasekai.screensharing.sessionui.showsDisplayPicker

object AppCommands {
    fun isAvailable(
        action: ShortcutAction,
        controller: SessionController,
    ): Boolean {
        val connected = controller.phase == SessionPhase.Connected
        return when (action) {
            ShortcutAction.NewConnection -> {
                false
            }
            ShortcutAction.Disconnect, ShortcutAction.SyncClipboard, ShortcutAction.ZoomMode, ShortcutAction.CustomizeToolbar,
            ShortcutAction.DebugPanel,
            -> {
                true
            }
            ShortcutAction.ReceiveClipboard, ShortcutAction.SendClipboard -> {
                connected && !controller.clipboardSharing
            }
            ShortcutAction.ActualSize -> {
                !controller.pictureMatchesWindow
            }
            ShortcutAction.Display1, ShortcutAction.Display2, ShortcutAction.Display3, ShortcutAction.Display4,
            ShortcutAction.Display5, ShortcutAction.Display6, ShortcutAction.Display7, ShortcutAction.Display8,
            -> {
                controller.showsDisplayPicker && connected && ShortcutAction.displays.indexOf(action) < controller.displays.size
            }
            ShortcutAction.AllDisplays -> {
                controller.showsDisplayPicker && connected
            }
            ShortcutAction.AdaptiveQuality, ShortcutAction.FullQuality -> {
                SessionCommand.Quality.isOffered(controller)
            }
            ShortcutAction.Hdr -> {
                controller.canUseHDR
            }
            ShortcutAction.Toolbar -> {
                !controller.isToolbarDocked
            }
            ShortcutAction.ReceiveAudio -> {
                SessionCommand.Audio.isOffered(controller)
            }
            ShortcutAction.SendAudio -> {
                SessionCommand.SendAudio.isOffered(controller)
            }
            ShortcutAction.Observe -> {
                SessionCommand.Observe.isOffered(controller) && SessionCommand.Observe.isEnabled(controller)
            }
            ShortcutAction.PointerLock -> {
                SessionCommand.PointerLock.isOffered(controller) && controller.canLockPointer
            }
            ShortcutAction.Keyboard -> {
                controller.isControlling
            }
            ShortcutAction.MissionControl, ShortcutAction.AppWindows, ShortcutAction.ShowDesktop, ShortcutAction.Launchpad -> {
                controller.info.platform == RemotePlatform.Mac && controller.isControlling && controller.canPerform(systemCommand(action))
            }
        }
    }

    fun perform(
        action: ShortcutAction,
        controller: SessionController,
    ) {
        when (action) {
            ShortcutAction.NewConnection -> {
                Unit
            }
            ShortcutAction.Disconnect -> {
                controller.close()
            }
            ShortcutAction.SyncClipboard -> {
                controller.setClipboardSharing(!controller.clipboardSharing)
            }
            ShortcutAction.ReceiveClipboard -> {
                controller.getClipboardFromRemote()
            }
            ShortcutAction.SendClipboard -> {
                controller.sendClipboardToRemote()
            }
            ShortcutAction.ZoomMode -> {
                controller.isZoomModeOn = !controller.isZoomModeOn
            }
            ShortcutAction.ActualSize -> {
                controller.setScale(if (controller.scaleMode == ScaleMode.Fit) ScaleMode.ActualSize else ScaleMode.Fit)
            }
            ShortcutAction.Display1, ShortcutAction.Display2, ShortcutAction.Display3, ShortcutAction.Display4,
            ShortcutAction.Display5, ShortcutAction.Display6, ShortcutAction.Display7, ShortcutAction.Display8,
            -> {
                controller.displays.getOrNull(ShortcutAction.displays.indexOf(action))?.let { controller.selectDisplay(DisplaySelection.Display(it.id)) }
            }
            ShortcutAction.AllDisplays -> {
                controller.selectDisplay(DisplaySelection.All)
            }
            ShortcutAction.AdaptiveQuality -> {
                controller.setQuality(SessionQuality.Adaptive)
            }
            ShortcutAction.FullQuality -> {
                controller.setQuality(SessionQuality.Full)
            }
            ShortcutAction.Hdr -> {
                controller.setHDR(!controller.hdrEnabled)
            }
            ShortcutAction.Toolbar -> {
                controller.toggleToolbar()
            }
            ShortcutAction.CustomizeToolbar -> {
                controller.isCustomizingToolbar = true
            }
            ShortcutAction.ReceiveAudio -> {
                controller.setReceivesAudio(!controller.receivesAudio)
            }
            ShortcutAction.SendAudio -> {
                controller.setSendsAudio(!controller.sendsAudio)
            }
            ShortcutAction.Observe -> {
                controller.setMode(if (controller.mode == SessionMode.Observe) SessionMode.Control else SessionMode.Observe)
            }
            ShortcutAction.PointerLock -> {
                controller.setPointerLock(!controller.isPointerLockOn)
            }
            ShortcutAction.Keyboard -> {
                controller.toggleKeyboard()
            }
            ShortcutAction.MissionControl, ShortcutAction.AppWindows, ShortcutAction.ShowDesktop, ShortcutAction.Launchpad -> {
                controller.perform(systemCommand(action))
            }
            ShortcutAction.DebugPanel -> {
                AppSettings.showsDebugInfo = !AppSettings.showsDebugInfo
            }
        }
    }

    private fun systemCommand(action: ShortcutAction): SystemCommand = SystemCommand.entries.first { ShortcutAction.system(it) == action }
}

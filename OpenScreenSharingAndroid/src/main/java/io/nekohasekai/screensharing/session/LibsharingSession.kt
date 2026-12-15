package io.nekohasekai.screensharing.session

import android.graphics.Bitmap
import android.util.Log
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import io.nekohasekai.libsharing.AllDisplays
import io.nekohasekai.libsharing.AudioPacket
import io.nekohasekai.libsharing.ButtonLeft
import io.nekohasekai.libsharing.ButtonMiddle
import io.nekohasekai.libsharing.ButtonRight
import io.nekohasekai.libsharing.ClipboardFlavor
import io.nekohasekai.libsharing.ClipboardItem
import io.nekohasekai.libsharing.ClipboardProblemNotRestored
import io.nekohasekai.libsharing.CodecH264
import io.nekohasekai.libsharing.CursorImage
import io.nekohasekai.libsharing.DecoderCodecH264
import io.nekohasekai.libsharing.DecoderCodecHEVC
import io.nekohasekai.libsharing.DialectApple
import io.nekohasekai.libsharing.DialectRDP
import io.nekohasekai.libsharing.DisplayList
import io.nekohasekai.libsharing.ErrorCancelled
import io.nekohasekai.libsharing.ErrorNone
import io.nekohasekai.libsharing.FileErrorCancelled
import io.nekohasekai.libsharing.FileErrorConnection
import io.nekohasekai.libsharing.FileErrorDiskFull
import io.nekohasekai.libsharing.FileErrorLocal
import io.nekohasekai.libsharing.FileErrorNone
import io.nekohasekai.libsharing.FileErrorNotAllowed
import io.nekohasekai.libsharing.FileErrorNotFound
import io.nekohasekai.libsharing.FileErrorNotWritable
import io.nekohasekai.libsharing.FileErrorObserveOnly
import io.nekohasekai.libsharing.FileErrorPermission
import io.nekohasekai.libsharing.FileErrorUnsupported
import io.nekohasekai.libsharing.FramebufferUpdate
import io.nekohasekai.libsharing.GesturePhaseBegan
import io.nekohasekai.libsharing.GesturePhaseCancelled
import io.nekohasekai.libsharing.GesturePhaseChanged
import io.nekohasekai.libsharing.GesturePhaseEnded
import io.nekohasekai.libsharing.GesturePhaseMayBegin
import io.nekohasekai.libsharing.KeyboardANSI
import io.nekohasekai.libsharing.KeyboardISO
import io.nekohasekai.libsharing.KeyboardJIS
import io.nekohasekai.libsharing.MediaErrorBusy
import io.nekohasekai.libsharing.MediaErrorNetwork
import io.nekohasekai.libsharing.MediaErrorNone
import io.nekohasekai.libsharing.MediaErrorRefused
import io.nekohasekai.libsharing.MediaErrorSilent
import io.nekohasekai.libsharing.ModeControl
import io.nekohasekai.libsharing.ModeObserve
import io.nekohasekai.libsharing.PlatformMac
import io.nekohasekai.libsharing.PlatformPC
import io.nekohasekai.libsharing.PlatformUnknown
import io.nekohasekai.libsharing.Prompt
import io.nekohasekai.libsharing.QualityAdaptive
import io.nekohasekai.libsharing.QualityFull
import io.nekohasekai.libsharing.RemoteDrag
import io.nekohasekai.libsharing.ServerInfo
import io.nekohasekai.libsharing.Session
import io.nekohasekai.libsharing.SessionChoiceCancel
import io.nekohasekai.libsharing.SessionChoiceOwnSession
import io.nekohasekai.libsharing.SessionChoiceShareConsole
import io.nekohasekai.libsharing.SessionHandler
import io.nekohasekai.libsharing.StateAuthenticating
import io.nekohasekai.libsharing.StateAwaitingDisplay
import io.nekohasekai.libsharing.StateChoosingSession
import io.nekohasekai.libsharing.StateConnected
import io.nekohasekai.libsharing.StateConnecting
import io.nekohasekai.libsharing.StateDisconnected
import io.nekohasekai.libsharing.StateWaitingForApproval
import io.nekohasekai.libsharing.StatusControlAllowed
import io.nekohasekai.libsharing.StatusObserveOnly
import io.nekohasekai.libsharing.StatusPointerHidden
import io.nekohasekai.libsharing.StatusPointerShown
import io.nekohasekai.libsharing.SystemCommandAppWindows
import io.nekohasekai.libsharing.SystemCommandLaunchpad
import io.nekohasekai.libsharing.SystemCommandMissionControl
import io.nekohasekai.libsharing.SystemCommandShowDesktop
import io.nekohasekai.libsharing.Touch
import io.nekohasekai.libsharing.TouchPhaseBegan
import io.nekohasekai.libsharing.TouchPhaseCancelled
import io.nekohasekai.libsharing.TouchPhaseEnded
import io.nekohasekai.libsharing.TouchPhaseMoved
import io.nekohasekai.libsharing.VideoModeCoreDevice
import io.nekohasekai.libsharing.VideoModeRemoteDesktop
import io.nekohasekai.libsharing.newHighPerformanceOptions
import io.nekohasekai.libsharing.newSession
import io.nekohasekai.libsharing.newSessionOptions
import io.nekohasekai.screensharing.App
import io.nekohasekai.screensharing.R
import io.nekohasekai.screensharing.app.MessageError
import io.nekohasekai.screensharing.discovery.AvailabilityProbe
import io.nekohasekai.screensharing.model.AppDirectory
import io.nekohasekai.screensharing.model.ChromaSampling
import io.nekohasekai.screensharing.model.RemoteProtocol
import io.nekohasekai.screensharing.model.SessionQuality
import java.io.File
import java.lang.ref.WeakReference
import java.nio.ByteBuffer
import kotlin.math.floor
import kotlin.math.max
import io.nekohasekai.libsharing.AudioFormat as LibsharingAudioFormat
import io.nekohasekai.libsharing.Clipboard as LibsharingClipboard
import io.nekohasekai.libsharing.VideoAccessUnit as LibsharingVideoAccessUnit
import io.nekohasekai.libsharing.VideoFormat as LibsharingVideoFormat

class LibsharingRemoteSession(private val configuration: SessionConfiguration, delegate: SessionEventSink) : RemoteSession {
    @Volatile
    private var session: Session?
    private val handler = LibsharingHandler(delegate, configuration.remoteProtocol, configuration.platform)
    private val delegate = WeakReference(delegate)

    @Volatile
    private var receivesAudio = configuration.receivesAudio

    init {
        handler.forwardsClipboard = configuration.sharesClipboard
        session = try {
            makeSession()
        } catch (error: Exception) {
            delegate.sessionPhaseChanged(SessionPhase.Failed(SessionFailure(SessionFailure.Kind.Other, error.message ?: "libsharing returned no session")))
            null
        }
        handler.session = WeakReference(session)
    }

    private fun makeSession(): Session? = checkNotNull(newSessionOptions()).use { options ->
        options.protocol = configuration.remoteProtocol.libsharingProtocol
        options.platform = when (configuration.platform) {
            RemotePlatform.Mac -> PlatformMac
            RemotePlatform.Pc -> PlatformPC
            null -> PlatformUnknown
        }
        options.trustedFingerprint = configuration.trustedFingerprint
        options.allowUnverifiedLogin = configuration.allowsUnverifiedLogin
        options.audio = configuration.receivesAudio
        options.microphone = configuration.sendsAudio
        options.host = configuration.address.host
        options.port = configuration.address.port
        configuration.credentials.applyTo(options, observes = configuration.startsInObserveMode)
        options.quality = quality(configuration.quality)
        options.mode = if (configuration.startsInObserveMode) ModeObserve else ModeControl
        options.sharedClipboard = configuration.sharesClipboard
        options.clientName = configuration.clientName
        options.decoderMaxPixelRate = DecoderCapabilities.current.maximumPixelRate
        options.updateRate = configuration.updateRate
        options.awaitVirtualDisplay = configuration.awaitsVirtualDisplay
        options.keepAlive = configuration.keepsAlive
        options.disableUDP = configuration.disablesUDP
        options.cacheName = configuration.cacheName
        options.cacheDirectory = AppDirectory.caches.path
        newSession(options, handler)
    }

    override fun connect() {
        session?.connect()
    }

    override fun stop() = closeSession(Session::disconnect)

    override fun abort() = closeSession(Session::abort)

    private inline fun closeSession(end: (Session) -> Unit) {
        val current = session ?: return
        session = null
        handler.session.clear()
        current.use(end)
    }

    private val connectedSession: Session
        get() = session ?: throw MessageError("not connected")

    private inline fun bestEffort(body: (Session) -> Unit) {
        val session = session ?: return
        try {
            body(session)
        } catch (_: Exception) {
        }
    }

    override fun answerSessionChoice(prompt: SessionChoicePrompt, choice: SessionChoice) {
        val answer = when (choice) {
            SessionChoice.ShareConsole -> SessionChoiceShareConsole
            SessionChoice.OwnSession -> SessionChoiceOwnSession
            SessionChoice.Cancel -> SessionChoiceCancel
        }
        bestEffort { it.answerPrompt(prompt.id, answer) }
    }

    override fun sendPointer(x: Int, y: Int, buttons: PointerButtons, clickCount: Int) {
        var mask = 0
        if (PointerButtons.Primary in buttons) mask = mask or ButtonLeft
        if (PointerButtons.Middle in buttons) mask = mask or ButtonMiddle
        if (PointerButtons.Secondary in buttons) mask = mask or ButtonRight
        bestEffort { it.sendPointer(x, y, mask, clickCount) }
    }

    override fun sendScroll(x: Int, y: Int, deltaX: Double, deltaY: Double) {
        val pointsPerPixel = handler.pointsPerPixel
        bestEffort { it.sendScroll(x, y, deltaX * pointsPerPixel, deltaY * pointsPerPixel) }
    }

    override fun sendTouches(touches: List<RemoteTouch>) {
        val frame = touches.map { touch ->
            val phase = when (touch.phase) {
                TouchPhase.Began -> TouchPhaseBegan
                TouchPhase.Moved -> TouchPhaseMoved
                TouchPhase.Ended -> TouchPhaseEnded
                TouchPhase.Cancelled -> TouchPhaseCancelled
            }
            Touch(touch.id, phase, floor(touch.location.x).toInt(), floor(touch.location.y).toInt())
        }
        bestEffort { it.sendTouches(frame) }
    }

    override fun sendKey(key: MacKey, keyboardType: MacKeyboardType, down: Boolean) {
        val keyCode = key.keyCode
        if (keyCode == null) {
            bestEffort { it.sendKey(key.keysym, down) }
            return
        }
        val type = when (keyboardType) {
            MacKeyboardType.Ansi -> KeyboardANSI
            MacKeyboardType.Iso -> KeyboardISO
            MacKeyboardType.Jis -> KeyboardJIS
        }
        bestEffort { it.sendKeyCode(keyCode, type, key.keysym, down) }
    }

    override fun sendText(text: String) {
        connectedSession.sendText(text)
    }

    override fun pasteText(text: String) {
        connectedSession.pasteText(text)
    }

    override fun selectKeyboardSource(id: String) {
        bestEffort { it.selectKeyboardSource(id) }
    }

    override fun sendMagnify(x: Int, y: Int, magnification: Double, phase: GesturePhase) {
        bestEffort { it.sendMagnify(x, y, magnification, phaseValue(phase)) }
    }

    override fun sendRotate(x: Int, y: Int, degrees: Double, phase: GesturePhase) {
        bestEffort { it.sendRotate(x, y, degrees, phaseValue(phase)) }
    }

    override fun sendScrollPhase(x: Int, y: Int, deltaX: Double, deltaY: Double, phase: GesturePhase) {
        val pointsPerPixel = handler.pointsPerPixel
        bestEffort { it.sendScrollPhase(x, y, deltaX * pointsPerPixel, deltaY * pointsPerPixel, phaseValue(phase)) }
    }

    override fun startScrollMomentum(x: Int, y: Int, velocityX: Double, velocityY: Double) {
        val pointsPerPixel = handler.pointsPerPixel
        bestEffort { it.startScrollMomentum(x, y, velocityX * pointsPerPixel, velocityY * pointsPerPixel) }
    }

    override fun stopScrollMomentum() {
        bestEffort { it.stopScrollMomentum() }
    }

    override fun sendSystemCommand(command: SystemCommand) {
        val value = when (command) {
            SystemCommand.MissionControl -> SystemCommandMissionControl
            SystemCommand.AppWindows -> SystemCommandAppWindows
            SystemCommand.ShowDesktop -> SystemCommandShowDesktop
            SystemCommand.Launchpad -> SystemCommandLaunchpad
        }
        bestEffort { it.sendSystemCommand(value) }
    }

    override fun setAssistCursor(x: Int, y: Int, pressed: Boolean) {
        bestEffort { it.setAssistCursor(x, y, pressed) }
    }

    override fun hideAssistCursor() {
        bestEffort { it.hideAssistCursor() }
    }

    override fun setMode(mode: SessionMode) {
        val value = when (mode) {
            SessionMode.Control -> ModeControl
            SessionMode.Observe -> ModeObserve
        }
        bestEffort { it.setMode(value) }
    }

    override fun selectDisplay(selection: DisplaySelection) {
        val id = when (selection) {
            DisplaySelection.All -> AllDisplays
            is DisplaySelection.Display -> selection.id
        }
        bestEffort { it.selectDisplay(id) }
    }

    override fun setQuality(quality: SessionQuality) {
        bestEffort { it.setQuality(quality(quality)) }
    }

    override fun startHighPerformance() {
        val session = session ?: return
        val decoders = DecoderCapabilities.current
        if (!decoders.supportsHEVC && !decoders.supportsH264) {
            delegate.get()?.sessionVideoStopped(MediaFailure(MediaFailure.Kind.Undecodable, "this device has no hardware decoder for HEVC or H.264"))
            return
        }
        if (!handler.beginHighPerformance()) return
        val network = configuration.networkConfiguration
        try {
            checkNotNull(newHighPerformanceOptions()).use { options ->
                options.supportedCodecs = if (network.chroma == ChromaSampling.Yuv444 && decoders.supportsFullChroma) {
                    DecoderCodecHEVC
                } else {
                    (if (decoders.supportsHEVC) DecoderCodecHEVC else 0) or (if (decoders.supportsH264) DecoderCodecH264 else 0)
                }
                options.pixelFormats = network.chroma.pixelFormats(decoders.pixelFormats)
                options.audio = receivesAudio
                options.videoMode = if (network.usesCoreDevice) VideoModeCoreDevice else VideoModeRemoteDesktop
                options.bands = network.bands
                options.maximumBitrate = network.maximumBitrate
                options.immediatePlayout = network.schedulesPresentation
                session.startHighPerformance(options)
            }
        } catch (error: Exception) {
            handler.highPerformanceFailed(MediaFailure(MediaFailure.Kind.Other, error.message.orEmpty()))
        }
    }

    override fun uploadFile(localFile: File, remoteFolder: String): Long = connectedSession.uploadFile(localFile.path, remoteFolder)

    override fun downloadFile(remotePath: String, localFolder: File): Long = connectedSession.downloadFile(remotePath, localFolder.path)

    override fun downloadFiles(remotePaths: List<String>, localFolder: File) {
        connectedSession.downloadFiles(remotePaths, localFolder.path)
    }

    override fun setCursorAssets(assets: MacCursorAssets?) {
        handler.setCursorAssets(assets)
    }

    override fun startDrop(names: List<String>): Long = connectedSession.startDrop(names)

    override fun cancelDrag(id: Long) {
        bestEffort { it.cancelDrag(id) }
    }

    override fun cancelRemoteDrag() {
        connectedSession.cancelRemoteDrag()
    }

    override fun cancelTransfer(id: Long) {
        bestEffort { it.cancelTransfer(id) }
    }

    override fun setReceivesAudio(receivesAudio: Boolean) {
        this.receivesAudio = receivesAudio
    }

    override fun sendMicrophoneAudio(data: ByteArray) {
        bestEffort { it.sendMicrophoneAudio(data) }
    }

    override fun requestRefresh() {
        bestEffort { it.requestRefresh() }
    }

    override fun requestKeyframe() {
        bestEffort { it.requestKeyframe() }
    }

    override fun statistics(): SessionStatistics? {
        val statistics = session?.statistics() ?: return null
        return SessionStatistics(
            roundTripMilliseconds = statistics.roundTripMilliseconds.takeIf { statistics.roundTripKnown },
            receivedBytes = statistics.receivedBytes,
            encoding = statistics.encoding.takeIf { it.isNotEmpty() },
            packets = if (statistics.udp) PacketStatistics(statistics.packets, statistics.packetsExpected) else null,
            video = if (statistics.highPerformance) VideoStreamStatistics(statistics.videoLosses) else null,
        )
    }

    override val displayWidthMultiple: Int
        get() = session?.displayWidthMultiple() ?: 1

    override fun setVirtualDisplay(mode: VirtualDisplayMode, largestSide: Int) {
        bestEffort { it.setVirtualDisplay(mode.width, mode.height, mode.density.toDouble(), largestSide, largestSide) }
    }

    override fun setVisible(visible: Boolean) {
        bestEffort { it.setVisible(visible) }
    }

    override fun setKeepsAwake(enabled: Boolean) {
        bestEffort { it.setKeepsAwake(enabled) }
    }

    override fun setHDR(enabled: Boolean) {
        bestEffort { it.setHDR(enabled) }
    }

    override fun setUpdateRate(rate: Int) {
        bestEffort { it.setUpdateRate(rate) }
    }

    override fun setClipboardSharing(enabled: Boolean) {
        handler.forwardsClipboard = enabled
        bestEffort { it.setSharedClipboard(enabled) }
    }

    override fun sendClipboard(content: ClipboardContent, pasting: Boolean) {
        val session = connectedSession
        val items = content.map { item ->
            ClipboardItem(item.map { (type, data) -> ClipboardFlavor(type, data, promise = false) })
        }
        val clipboard = LibsharingClipboard(items)
        if (pasting) {
            session.pasteClipboard(clipboard)
        } else {
            session.setClipboard(clipboard)
        }
    }

    override fun requestClipboard() {
        val session = connectedSession
        handler.forceNextClipboard = true
        try {
            session.requestClipboard()
        } catch (error: Exception) {
            handler.forceNextClipboard = false
            throw error
        }
    }

    private companion object {
        fun phaseValue(phase: GesturePhase): Int = when (phase) {
            GesturePhase.MayBegin -> GesturePhaseMayBegin
            GesturePhase.Began -> GesturePhaseBegan
            GesturePhase.Changed -> GesturePhaseChanged
            GesturePhase.Ended -> GesturePhaseEnded
            GesturePhase.Cancelled -> GesturePhaseCancelled
        }

        fun quality(quality: SessionQuality): Int = when (quality) {
            SessionQuality.Adaptive -> QualityAdaptive
            SessionQuality.Full -> QualityFull
        }
    }
}

private class LibsharingHandler(
    delegate: SessionEventSink,
    private val remoteProtocol: RemoteProtocol,
    platform: RemotePlatform?,
) : SessionHandler {
    private val lock = Any()
    private val delegate = WeakReference(delegate)

    @Volatile
    var session: WeakReference<Session?> = WeakReference(null)
    private var framebuffer: Framebuffer? = null
    private var framebufferFailure: String? = null
    private var info = SessionInfo.of(remoteProtocol, platform)
    private var capabilities = SessionCapabilities.None
    private var clipboardForwarded = true
    private var clipboardForced = false
    private var screenPointsPerPixel = 0.5
    private var serverSupportsHighPerformance: Boolean? = null
    private var highPerformanceRunning = false

    private val cursorLock = Any()
    private var cursorAssets: MacCursorAssets? = null
    private var lastCursor: CursorShape? = null
    private var cursorFingerprint: Long? = null

    private val sink: SessionEventSink? get() = delegate.get()

    var forwardsClipboard: Boolean
        get() = synchronized(lock) { clipboardForwarded }
        set(value) = synchronized(lock) { clipboardForwarded = value }

    var forceNextClipboard: Boolean
        get() = synchronized(lock) { clipboardForced }
        set(value) = synchronized(lock) { clipboardForced = value }

    val pointsPerPixel: Double
        get() = synchronized(lock) { screenPointsPerPixel }

    fun beginHighPerformance(): Boolean {
        val supported = synchronized(lock) {
            if (serverSupportsHighPerformance == false) return@synchronized false
            if (highPerformanceRunning) return false
            highPerformanceRunning = true
            true
        }
        if (!supported) sink?.sessionVideoStopped(MediaFailure(MediaFailure.Kind.Unsupported))
        return supported
    }

    fun highPerformanceFailed(failure: MediaFailure) {
        synchronized(lock) { highPerformanceRunning = false }
        sink?.sessionVideoStopped(failure)
    }

    private fun updateInfo(body: (SessionInfo) -> SessionInfo) {
        synchronized(lock) {
            info = body(info)
            sink?.sessionInfoChanged(info)
        }
    }

    override fun onStateChanged(state: Int, errorCode: Int, message: String) {
        if (state == StateDisconnected) {
            synchronized(lock) { framebuffer.also { framebuffer = null } }?.release()
            if (remoteProtocol == RemoteProtocol.Vnc) AvailabilityProbe.noteVncSessionClosed()
        }
        val delegate = sink ?: return
        when (state) {
            StateConnecting -> delegate.sessionPhaseChanged(SessionPhase.Connecting)
            StateAuthenticating -> delegate.sessionPhaseChanged(SessionPhase.Authenticating)
            StateWaitingForApproval -> delegate.sessionPhaseChanged(SessionPhase.WaitingForPermission)
            StateChoosingSession -> Unit
            StateAwaitingDisplay -> delegate.sessionAwaitsDisplay()
            StateConnected -> delegate.sessionPhaseChanged(SessionPhase.Connected)
            StateDisconnected -> {
                if (errorCode == ErrorNone || errorCode == ErrorCancelled) {
                    delegate.sessionPhaseChanged(SessionPhase.Disconnected)
                    return
                }
                val (attachFailure, current) = synchronized(lock) { framebufferFailure to info }
                val failure = libsharingFailure(errorCode, attachFailure ?: message, current.fingerprint, started = current.framebufferWidth > 0)
                delegate.sessionPhaseChanged(SessionPhase.Failed(failure))
            }
        }
    }

    override fun onServerInfo(info: ServerInfo) {
        var capabilities = SessionCapabilities.None
        if (!info.observeOnly) capabilities += SessionCapabilities.Control
        if (info.supportsDisplaySelection) capabilities += SessionCapabilities.DisplaySelection
        if (info.supportsClipboard) capabilities += SessionCapabilities.Clipboard
        if (info.supportsVirtualDisplay) capabilities += SessionCapabilities.VirtualDisplay
        if (info.supportsKeyboardSource) capabilities += SessionCapabilities.KeyboardSource
        if (info.supportsKeyCodes) capabilities += SessionCapabilities.KeyCodes
        if (info.supportsHighPerformance) capabilities += SessionCapabilities.HighPerformance
        if (info.supportsFileTransfer) capabilities += SessionCapabilities.FileTransfer
        if (info.supportsDragToRemote) capabilities += SessionCapabilities.DragToRemote
        if (info.supportsDragFromRemote) capabilities += SessionCapabilities.DragFromRemote
        if (info.supportsGestures) capabilities += SessionCapabilities.Gestures
        if (info.supportsAssistCursor) capabilities += SessionCapabilities.AssistCursor
        if (info.supportsMissionControl) capabilities += SessionCapabilities.MissionControl
        if (info.supportsAppWindows) capabilities += SessionCapabilities.AppWindows
        if (info.supportsShowDesktop) capabilities += SessionCapabilities.ShowDesktop
        if (info.supportsLaunchpad) capabilities += SessionCapabilities.Launchpad
        if (info.supportsQuality) capabilities += SessionCapabilities.Quality
        if (info.supportsObserve) capabilities += SessionCapabilities.Observe
        if (info.supportsAudio) capabilities += SessionCapabilities.Audio
        if (info.supportsClipboardRequest) capabilities += SessionCapabilities.ClipboardRequest
        if (info.supportsUnicodeText) capabilities += SessionCapabilities.UnicodeText
        if (info.supportsTouch) capabilities += SessionCapabilities.Touch
        synchronized(lock) {
            this.capabilities = capabilities
            serverSupportsHighPerformance = info.supportsHighPerformance
        }
        sink?.sessionCapabilitiesChanged(capabilities)
        updateInfo {
            it.copy(
                dialect = when (info.dialect) {
                    DialectApple -> ServerDialect.Apple
                    DialectRDP -> ServerDialect.Rdp
                    else -> ServerDialect.Standard
                },
                platform = if (info.platform == PlatformMac) RemotePlatform.Mac else RemotePlatform.Pc,
                cursorPixelsPerPoint = max(info.cursorPixelsPerPoint, 1.0),
                framebufferWidth = info.width,
                framebufferHeight = info.height,
            )
        }
        if (info.observeOnly) {
            sink?.sessionModeChanged(SessionMode.Observe)
        }
    }

    override fun onServerCertificate(fingerprint: String) {
        updateInfo { it.copy(fingerprint = fingerprint) }
    }

    override fun onFramebufferResize(width: Int, height: Int) {
        val session = session.get() ?: return
        val delegate = sink ?: return
        var created: Framebuffer? = null
        val thrown = try {
            created = delegate.sessionNeedsFramebuffer(width, height) ?: return
            session.attachFramebuffer(created.baseAddress, width, height, created.bytesPerRow)
            null
        } catch (error: Exception) {
            error
        } catch (error: OutOfMemoryError) {
            error
        }
        val failure = thrown?.let { "attach a ${width}x$height framebuffer: ${it.message.orEmpty()}" }
        if (failure != null) Log.e(TAG, failure)
        val released = synchronized(lock) {
            framebufferFailure = failure
            if (failure == null) framebuffer.also { framebuffer = created } else created
        }
        released?.release()
        updateInfo { it.copy(framebufferWidth = width, framebufferHeight = height) }
    }

    override fun onFramebufferUpdate(update: FramebufferUpdate) {
        sink?.sessionFramebufferUpdated(
            Rect(update.x.toFloat(), update.y.toFloat(), (update.x + update.width).toFloat(), (update.y + update.height).toFloat()),
            System.nanoTime() - max(update.holdNanoseconds, 0L),
        )
    }

    override fun onDisplays(displays: DisplayList) {
        val selected = displays.displays.firstOrNull { it.displayID == displays.current }
        val pointsWide = selected?.logicalWidth ?: displays.desktopWidth
        if (displays.framebufferWidth > 0 && pointsWide > 0) {
            val ratio = pointsWide.toDouble() / displays.framebufferWidth.toDouble()
            synchronized(lock) { screenPointsPerPixel = ratio }
            updateInfo { it.copy(framebufferPixelsPerCursorPixel = 1 / ratio) }
        }
        val context = App.instance
        var physicalIndex = 0
        val result = displays.displays.map { display ->
            val name = when {
                display.isVirtual -> context.getString(R.string.bridge_virtual_display)
                display.isMain -> context.getString(R.string.bridge_main_display)
                else -> {
                    physicalIndex += 1
                    context.getString(R.string.display_number, physicalIndex + 1)
                }
            }
            RemoteDisplay(
                id = display.displayID,
                name = name,
                width = display.logicalWidth,
                height = display.logicalHeight,
                isMain = display.isMain,
                isVirtual = display.isVirtual,
            )
        }.sortedByDescending { it.isMain }
        val selection = if (displays.current == AllDisplays) DisplaySelection.All else DisplaySelection.Display(displays.current)
        sink?.sessionDisplaysChanged(result, selection)
    }

    fun setCursorAssets(assets: MacCursorAssets?) {
        synchronized(cursorLock) {
            cursorAssets = assets
            if (lastCursor != null) publishCursor()
        }
    }

    private fun publishCursor() {
        val sharp = cursorFingerprint?.let { cursorAssets?.image(it) }
        val shape = if (sharp == null) lastCursor else lastCursor?.copy(image = sharp, scale = MacCursorAssets.SCALE)
        sink?.sessionCursorChanged(shape)
    }

    override fun onCursorImage(cursor: CursorImage?) {
        synchronized(cursorLock) {
            cursorFingerprint = null
            lastCursor = cursor?.use { image ->
                val width = image.width
                val height = image.height
                val pixels = image.pixels
                if (width == 0 || height == 0) return@use null
                val hotspotX = image.hotspotX
                val hotspotY = image.hotspotY
                val fingerprint = StandardCursor.fingerprint(width, height, hotspotX, hotspotY, pixels)
                cursorFingerprint = fingerprint
                for (offset in 0 until width * height * 4 step 4) {
                    val blue = pixels[offset]
                    pixels[offset] = pixels[offset + 2]
                    pixels[offset + 2] = blue
                }
                val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
                bitmap.copyPixelsFromBuffer(rowAligned(pixels, width * 4, height, bitmap.rowBytes))
                val mask = image.invert
                val inversion = if (mask.isNotEmpty()) {
                    Bitmap.createBitmap(width, height, Bitmap.Config.ALPHA_8).also {
                        it.copyPixelsFromBuffer(rowAligned(mask, width, height, it.rowBytes))
                    }
                } else {
                    null
                }
                CursorShape(
                    image = bitmap,
                    hotspot = Offset(hotspotX.toFloat(), hotspotY.toFloat()),
                    kind = StandardCursor.of(fingerprint),
                    inversion = inversion,
                )
            }
            publishCursor()
        }
    }

    override fun onCursorPosition(x: Int, y: Int) {
        sink?.sessionCursorMoved(x, y)
    }

    override fun onClipboard(clipboard: LibsharingClipboard) {
        val forwarded = synchronized(lock) {
            val forwarded = clipboardForwarded || clipboardForced
            clipboardForced = false
            forwarded
        }
        if (!forwarded) return
        val content = clipboard.items.mapNotNull { item ->
            buildMap {
                for (flavor in item.flavors) {
                    if (!flavor.promise) put(flavor.type, flavor.data)
                }
            }.takeIf { it.isNotEmpty() }
        }
        sink?.sessionClipboardReceived(content)
    }

    override fun onKeyboardSource(sourceID: String, secureInput: Boolean) {
        sink?.sessionKeyboardSourceChanged(sourceID, secureInput)
    }

    override fun onPrompt(prompt: Prompt) {
        sink?.sessionPhaseChanged(
            SessionPhase.ChoosingSession(
                SessionChoicePrompt(
                    id = prompt.promptID,
                    consoleUser = prompt.consoleUser,
                    allowsShareConsole = prompt.allowsShareConsole,
                    allowsOwnSession = prompt.allowsOwnSession,
                ),
            ),
        )
    }

    override fun onStatus(status: Int) {
        when (status) {
            StatusControlAllowed -> {
                val capabilities = synchronized(lock) {
                    capabilities += SessionCapabilities.Control
                    capabilities
                }
                sink?.sessionCapabilitiesChanged(capabilities)
            }
            StatusObserveOnly -> {
                val capabilities = synchronized(lock) {
                    capabilities -= SessionCapabilities.Control
                    capabilities
                }
                sink?.sessionCapabilitiesChanged(capabilities)
                sink?.sessionModeChanged(SessionMode.Observe)
            }
            StatusPointerHidden -> sink?.sessionEvent(SessionEvent.PointerVisible(false))
            StatusPointerShown -> sink?.sessionEvent(SessionEvent.PointerVisible(true))
        }
    }

    override fun onBell() {
        sink?.sessionEvent(SessionEvent.Bell)
    }

    override fun onClipboardProblem(kind: Int, message: String) {
        if (kind == ClipboardProblemNotRestored) {
            sink?.sessionEvent(SessionEvent.ClipboardNotRestored(message))
        } else {
            sink?.sessionEvent(SessionEvent.ClipboardUnreadable(message))
        }
    }

    override fun onVideoFormat(format: LibsharingVideoFormat) {
        val hdr = format.hdr
        sink?.sessionVideoFormatChanged(
            VideoFormat(
                codec = if (format.codec == CodecH264) VideoCodec.H264 else VideoCodec.Hevc,
                parameterSets = format.parameterSets,
                bands = max(1, format.bands),
                canvasHeight = format.height,
                isHDR = hdr,
            ),
        )
        val codec = if (format.codec == CodecH264) "H.264" else "HEVC"
        val chroma = if (format.chromaFormat == 3) "4:4:4" else "4:2:0"
        updateInfo { it.copy(videoCodec = if (hdr) "$codec $chroma HDR" else "$codec $chroma") }
    }

    override fun onVideoAccessUnit(unit: LibsharingVideoAccessUnit) {
        val now = System.nanoTime()
        val clockRate = max(1, unit.clockRate).toLong()
        val timestamp = unit.timestamp
        sink?.sessionReceivedVideo(
            VideoAccessUnit(
                data = unit.data,
                isSync = unit.sync,
                presentationTimeNanos = timestamp / clockRate * 1_000_000_000L + timestamp % clockRate * 1_000_000_000L / clockRate,
                band = unit.band,
                bands = unit.bands,
                frameID = unit.frameID,
                frameEnd = unit.frameEnd,
                changedBands = unit.changedBands,
                discontinuity = unit.discontinuity,
                arrivalNanos = now - max(unit.holdNanoseconds, 0L),
                composedNanos = if (unit.composed) now - unit.composeNanoseconds else null,
            ),
        )
    }

    override fun onAudioFormat(format: LibsharingAudioFormat) {
        sink?.sessionAudioFormatChanged(audioFormat(format))
    }

    override fun onAudioPacket(packet: AudioPacket) {
        sink?.sessionReceivedAudio(AudioAccessUnit(packet.data, packet.timestamp, packet.lost))
    }

    override fun onMicrophoneOpened(format: LibsharingAudioFormat) {
        sink?.sessionMicrophoneChanged(audioFormat(format))
    }

    override fun onMicrophoneClosed() {
        sink?.sessionMicrophoneChanged(null)
    }

    override fun onMediaStopped(errorCode: Int, message: String) {
        synchronized(lock) { highPerformanceRunning = false }
        updateInfo { it.copy(videoCodec = null) }
        val kind = when (errorCode) {
            MediaErrorNone -> null
            MediaErrorBusy -> MediaFailure.Kind.Busy
            MediaErrorNetwork -> MediaFailure.Kind.Network
            MediaErrorRefused -> MediaFailure.Kind.Refused
            MediaErrorSilent -> MediaFailure.Kind.Silent
            else -> MediaFailure.Kind.Other
        }
        sink?.sessionVideoStopped(kind?.let { MediaFailure(it, message) })
    }

    override fun onDeviceInfo(model: String, deviceColor: String, enclosureColor: String) {
        fun known(value: String) = if (value.equals("unknown", ignoreCase = true)) "" else value
        val knownModel = known(model)
        if (knownModel.isEmpty()) return
        val color = known(enclosureColor).ifEmpty { known(deviceColor) }
        sink?.sessionDeviceInfo(DeviceInfo(knownModel, color))
    }

    override fun onFileTransferProgress(transferID: Long, transferred: Long, total: Long) {
        sink?.sessionFileTransferProgress(transferID, transferred, total)
    }

    override fun onFileTransferFinished(transferID: Long, name: String, errorCode: Int, message: String) {
        val kind = when (errorCode) {
            FileErrorNone -> null
            FileErrorCancelled -> FileTransferError.Kind.Cancelled
            FileErrorNotAllowed -> FileTransferError.Kind.NotAllowed
            FileErrorNotFound -> FileTransferError.Kind.NotFound
            FileErrorNotWritable -> FileTransferError.Kind.NotWritable
            FileErrorDiskFull -> FileTransferError.Kind.DiskFull
            FileErrorPermission -> FileTransferError.Kind.Permission
            FileErrorLocal -> FileTransferError.Kind.Local
            FileErrorConnection -> FileTransferError.Kind.Connection
            FileErrorObserveOnly -> FileTransferError.Kind.ObserveOnly
            FileErrorUnsupported -> FileTransferError.Kind.Unsupported
            else -> FileTransferError.Kind.Failed
        }
        sink?.sessionFileTransferFinished(transferID, name, kind?.let { FileTransferError(it, message) })
    }

    override fun onDropDestination(dragID: Long, path: String) {
        sink?.sessionDropDestination(dragID, path)
    }

    override fun onRemoteDrag(drag: RemoteDrag?) {
        if (drag == null) {
            sink?.sessionRemoteDragChanged(emptyList(), null)
            return
        }
        drag.use {
            val items = it.items.map { item -> RemoteDragItem(item.path, item.folder) }
            sink?.sessionRemoteDragChanged(items, it.image.takeIf { image -> image.isNotEmpty() })
        }
    }

    private companion object {
        const val TAG = "LibsharingSession"

        fun rowAligned(bytes: ByteArray, bytesPerRow: Int, height: Int, rowBytes: Int): ByteBuffer {
            if (rowBytes == bytesPerRow) return ByteBuffer.wrap(bytes, 0, bytesPerRow * height)
            val buffer = ByteBuffer.allocate(rowBytes * height)
            for (row in 0 until height) {
                buffer.position(row * rowBytes)
                buffer.put(bytes, row * bytesPerRow, bytesPerRow)
            }
            buffer.rewind()
            return buffer
        }
    }
}

private fun audioFormat(format: LibsharingAudioFormat): AudioFormat = AudioFormat(
    formatID = format.formatID and 0xFFFFFFFFL,
    sampleRate = format.sampleRate.toDouble(),
    channels = max(1, format.channels),
    framesPerPacket = max(1, format.framesPerPacket),
    magicCookie = format.magicCookie,
)

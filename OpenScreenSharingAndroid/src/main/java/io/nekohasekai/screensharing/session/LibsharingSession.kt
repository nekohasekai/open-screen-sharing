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
import io.nekohasekai.libsharing.ErrorAuthentication
import io.nekohasekai.libsharing.ErrorCancelled
import io.nekohasekai.libsharing.ErrorCertificateChanged
import io.nekohasekai.libsharing.ErrorHostNotFound
import io.nekohasekai.libsharing.ErrorNetwork
import io.nekohasekai.libsharing.ErrorNone
import io.nekohasekai.libsharing.ErrorPermissionDenied
import io.nekohasekai.libsharing.ErrorSessionEnded
import io.nekohasekai.libsharing.ErrorTakenOver
import io.nekohasekai.libsharing.ErrorUnsupportedServer
import io.nekohasekai.libsharing.ErrorUnverifiedServer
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
import io.nekohasekai.libsharing.HighPerformanceOptions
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
    private val lock = Any()

    @Volatile
    private var session: Session?
    private val handler: LibsharingHandler
    private var receivesAudio: Boolean
    private var highPerformanceRunning = false
    private var restartingHighPerformance = false
    private var supportsHighPerformance = false
    private val delegate = WeakReference(delegate)

    init {
        LibsharingLog.installed
        receivesAudio = configuration.receivesAudio
        handler = LibsharingHandler(delegate, configuration.remoteProtocol, configuration.platform)
        handler.forwardsClipboard = configuration.sharesClipboard
        session = try {
            makeSession()
        } catch (error: Exception) {
            delegate.sessionPhaseChanged(SessionPhase.Failed(SessionFailure(SessionFailure.Kind.Other, error.message ?: "libsharing returned no session")))
            null
        }
        handler.session = WeakReference(session)
        val owner = WeakReference(this)
        handler.connected = { supportsHighPerformance -> owner.get()?.connected(supportsHighPerformance) }
        handler.mediaStopped = {
            owner.get()?.let { self ->
                synchronized(self.lock) {
                    if (self.restartingHighPerformance) {
                        self.restartingHighPerformance = false
                    } else {
                        self.highPerformanceRunning = false
                    }
                }
            }
        }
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
        options.keyboardLayout = configuration.keyboardLayout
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
        try {
            session?.connect()
        } catch (error: Exception) {
            delegate.get()?.sessionPhaseChanged(SessionPhase.Failed(SessionFailure(SessionFailure.Kind.Unreachable, error.message.orEmpty())))
        }
    }

    override fun stop() = closeSession(Session::disconnect)

    override fun abort() = closeSession(Session::abort)

    private inline fun closeSession(end: (Session) -> Unit) {
        val current = session ?: return
        session = null
        handler.session.clear()
        if (configuration.remoteProtocol == RemoteProtocol.Vnc) {
            AvailabilityProbe.noteVncSessionClosed()
        }
        current.use(end)
    }

    override fun answerSessionChoice(prompt: SessionChoicePrompt, choice: SessionChoice) {
        val answer = when (choice) {
            SessionChoice.ShareConsole -> SessionChoiceShareConsole
            SessionChoice.OwnSession -> SessionChoiceOwnSession
            SessionChoice.Cancel -> SessionChoiceCancel
        }
        runCatching { session?.answerPrompt(prompt.id, answer) }
    }

    override fun sendPointer(x: Int, y: Int, buttons: PointerButtons, clickCount: Int) {
        var mask = 0
        if (PointerButtons.Primary in buttons) mask = mask or ButtonLeft
        if (PointerButtons.Middle in buttons) mask = mask or ButtonMiddle
        if (PointerButtons.Secondary in buttons) mask = mask or ButtonRight
        runCatching { session?.sendPointer(x, y, mask, clickCount) }
    }

    override fun sendScroll(x: Int, y: Int, deltaX: Double, deltaY: Double) {
        val pointsPerPixel = handler.pointsPerPixel
        runCatching { session?.sendScroll(x, y, deltaX * pointsPerPixel, deltaY * pointsPerPixel) }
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
        runCatching { session?.sendTouches(frame) }
    }

    override fun sendKey(key: MacKey, keyboardType: MacKeyboardType, down: Boolean) {
        val keyCode = key.keyCode
        if (keyCode == null) {
            runCatching { session?.sendKey(key.keysym, down) }
            return
        }
        val type = when (keyboardType) {
            MacKeyboardType.Ansi -> KeyboardANSI
            MacKeyboardType.Iso -> KeyboardISO
            MacKeyboardType.Jis -> KeyboardJIS
        }
        runCatching { session?.sendKeyCode(keyCode, type, key.keysym, down) }
    }

    override fun sendText(text: String) {
        session?.sendText(text)
    }

    override fun pasteText(text: String) {
        session?.pasteText(text)
    }

    override fun selectKeyboardSource(id: String) {
        runCatching { session?.selectKeyboardSource(id) }
    }

    override fun sendMagnify(x: Int, y: Int, magnification: Double, phase: GesturePhase) {
        runCatching { session?.sendMagnify(x, y, magnification, phaseValue(phase)) }
    }

    override fun sendRotate(x: Int, y: Int, degrees: Double, phase: GesturePhase) {
        runCatching { session?.sendRotate(x, y, degrees, phaseValue(phase)) }
    }

    override fun sendScrollPhase(x: Int, y: Int, deltaX: Double, deltaY: Double, phase: GesturePhase) {
        val pointsPerPixel = handler.pointsPerPixel
        runCatching { session?.sendScrollPhase(x, y, deltaX * pointsPerPixel, deltaY * pointsPerPixel, phaseValue(phase)) }
    }

    override fun startScrollMomentum(x: Int, y: Int, velocityX: Double, velocityY: Double) {
        val pointsPerPixel = handler.pointsPerPixel
        runCatching { session?.startScrollMomentum(x, y, velocityX * pointsPerPixel, velocityY * pointsPerPixel) }
    }

    override fun stopScrollMomentum() {
        session?.stopScrollMomentum()
    }

    override fun sendSystemCommand(command: SystemCommand) {
        val value = when (command) {
            SystemCommand.MissionControl -> SystemCommandMissionControl
            SystemCommand.AppWindows -> SystemCommandAppWindows
            SystemCommand.ShowDesktop -> SystemCommandShowDesktop
            SystemCommand.Launchpad -> SystemCommandLaunchpad
        }
        runCatching { session?.sendSystemCommand(value) }
    }

    override fun setAssistCursor(x: Int, y: Int, pressed: Boolean) {
        runCatching { session?.setAssistCursor(x, y, pressed) }
    }

    override fun hideAssistCursor() {
        runCatching { session?.hideAssistCursor() }
    }

    override fun setMode(mode: SessionMode) {
        val value = when (mode) {
            SessionMode.Control -> ModeControl
            SessionMode.Observe -> ModeObserve
        }
        runCatching { session?.setMode(value) }
    }

    override fun selectDisplay(selection: DisplaySelection) {
        val id = when (selection) {
            DisplaySelection.All -> AllDisplays
            is DisplaySelection.Display -> selection.id
        }
        runCatching { session?.selectDisplay(id) }
    }

    override fun setQuality(quality: SessionQuality) {
        runCatching { session?.setQuality(quality(quality)) }
    }

    override fun startHighPerformance() {
        val supported = synchronized(lock) { supportsHighPerformance }
        if (supported) {
            startHighPerformanceWithConnection()
        } else {
            handler.reportMediaFailure(MediaFailure(MediaFailure.Kind.Unsupported))
        }
    }

    private fun connected(supportsHighPerformance: Boolean) {
        synchronized(lock) {
            this.supportsHighPerformance = supportsHighPerformance
            if (!supportsHighPerformance) {
                highPerformanceRunning = false
            }
        }
    }

    override fun startHighPerformanceWithConnection() {
        val session = session ?: return
        synchronized(lock) {
            if (highPerformanceRunning) return
            highPerformanceRunning = true
        }
        val options = try {
            highPerformanceOptions()
        } catch (error: Exception) {
            synchronized(lock) { highPerformanceRunning = false }
            handler.reportMediaFailure(MediaFailure(MediaFailure.Kind.Undecodable, error.message.orEmpty()))
            return
        }
        try {
            options.use { session.startHighPerformance(it) }
        } catch (error: Exception) {
            synchronized(lock) { highPerformanceRunning = false }
            handler.reportMediaFailure(MediaFailure(MediaFailure.Kind.Other, error.message.orEmpty()))
        }
    }

    private fun highPerformanceOptions(): HighPerformanceOptions {
        val capabilities = DecoderCapabilities.current
        if (!capabilities.supportsHEVC && !capabilities.supportsH264) throw MessageError("this device has no hardware decoder for HEVC or H.264")
        val options = checkNotNull(newHighPerformanceOptions())
        options.supportedCodecs = (if (capabilities.supportsHEVC) DecoderCodecHEVC else 0) or
            (if (capabilities.supportsH264) DecoderCodecH264 else 0)
        val network = configuration.networkConfiguration
        options.pixelFormats = network.chroma.pixelFormats(capabilities.pixelFormats)
        if (network.chroma == ChromaSampling.Yuv444 && capabilities.supportsFullChroma) {
            options.supportedCodecs = DecoderCodecHEVC
        }
        options.audio = synchronized(lock) { receivesAudio }
        options.videoMode = if (network.usesCoreDevice) VideoModeCoreDevice else VideoModeRemoteDesktop
        options.bands = network.bands
        options.maximumBitrate = network.maximumBitrate
        options.immediatePlayout = network.schedulesPresentation
        return options
    }

    override fun uploadFile(localFile: File, remoteFolder: String): Long {
        val session = session ?: throw MessageError("not connected")
        return session.uploadFile(localFile.path, remoteFolder)
    }

    override fun downloadFile(remotePath: String, localFolder: File): Long {
        val session = session ?: throw MessageError("not connected")
        return session.downloadFile(remotePath, localFolder.path)
    }

    override fun downloadFiles(remotePaths: List<String>, localFolder: File) {
        val session = session ?: throw MessageError("not connected")
        session.downloadFiles(remotePaths, localFolder.path)
    }

    override fun setCursorAssets(assets: MacCursorAssets?) {
        handler.setCursorAssets(assets)
    }

    override fun startDrop(names: List<String>): Long {
        val session = session ?: throw MessageError("not connected")
        return session.startDrop(names)
    }

    override fun cancelDrag(id: Long) {
        runCatching { session?.cancelDrag(id) }
    }

    override fun cancelRemoteDrag() {
        val session = session ?: throw MessageError("not connected")
        session.cancelRemoteDrag()
    }

    override fun cancelTransfer(id: Long) {
        session?.cancelTransfer(id)
    }

    override fun setReceivesAudio(receivesAudio: Boolean) {
        val changed: Boolean
        val running: Boolean
        synchronized(lock) {
            changed = receivesAudio != this.receivesAudio
            this.receivesAudio = receivesAudio
            running = highPerformanceRunning
        }
        val session = session
        if (!changed || !running || session == null) return
        val options = try {
            highPerformanceOptions()
        } catch (_: Exception) {
            return
        }
        synchronized(lock) { restartingHighPerformance = true }
        try {
            options.use { session.restartHighPerformance(it) }
        } catch (_: Exception) {
            synchronized(lock) { restartingHighPerformance = false }
        }
    }

    override fun sendMicrophoneAudio(data: ByteArray) {
        runCatching { session?.sendMicrophoneAudio(data) }
    }

    override fun requestRefresh() {
        runCatching { session?.requestRefresh() }
    }

    override fun requestKeyframe() {
        runCatching { session?.requestKeyframe() }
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
        runCatching { session?.setVirtualDisplay(mode.width, mode.height, mode.density.toDouble(), largestSide, largestSide) }
    }

    override fun setVisible(visible: Boolean) {
        runCatching { session?.setVisible(visible) }
    }

    override fun setKeepsAwake(enabled: Boolean) {
        runCatching { session?.setKeepsAwake(enabled) }
    }

    override fun setHDR(enabled: Boolean) {
        runCatching { session?.setHDR(enabled) }
    }

    override fun setUpdateRate(rate: Int) {
        runCatching { session?.setUpdateRate(rate) }
    }

    override fun setClipboardSharing(enabled: Boolean) {
        handler.forwardsClipboard = enabled
        runCatching { session?.setSharedClipboard(enabled) }
    }

    override fun sendClipboard(content: ClipboardContent, pasting: Boolean) {
        val session = session ?: throw MessageError("not connected")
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
        val session = session ?: throw MessageError("not connected")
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

    @Volatile
    var connected: ((Boolean) -> Unit)? = null

    @Volatile
    var mediaStopped: (() -> Unit)? = null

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
            StateConnected -> {
                connected?.invoke(synchronized(lock) { SessionCapabilities.HighPerformance in capabilities })
                delegate.sessionPhaseChanged(SessionPhase.Connected)
            }
            StateDisconnected -> {
                val text = synchronized(lock) { framebufferFailure } ?: message
                val kind = when (errorCode) {
                    ErrorNone, ErrorCancelled -> null
                    ErrorAuthentication -> SessionFailure.Kind.AuthenticationFailed
                    ErrorPermissionDenied -> SessionFailure.Kind.PermissionDenied
                    ErrorHostNotFound -> SessionFailure.Kind.HostNotFound
                    ErrorNetwork -> {
                        val started = synchronized(lock) { info.framebufferWidth > 0 }
                        if (started) SessionFailure.Kind.ConnectionLost else SessionFailure.Kind.Unreachable
                    }
                    ErrorSessionEnded -> SessionFailure.Kind.ClosedByServer
                    ErrorUnsupportedServer -> SessionFailure.Kind.Unsupported
                    ErrorCertificateChanged -> SessionFailure.Kind.CertificateChanged(synchronized(lock) { info.fingerprint })
                    ErrorUnverifiedServer -> SessionFailure.Kind.UnverifiedServer
                    ErrorTakenOver -> SessionFailure.Kind.TakenOver
                    else -> {
                        val started = synchronized(lock) { info.framebufferWidth > 0 }
                        if (started) SessionFailure.Kind.Ended else SessionFailure.Kind.Other
                    }
                }
                delegate.sessionPhaseChanged(if (kind == null) SessionPhase.Disconnected else SessionPhase.Failed(SessionFailure(kind, text)))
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
        synchronized(lock) { this.capabilities = capabilities }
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
                    context.getString(R.string.bridge_display_number, physicalIndex + 1)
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
                if (width <= 0 || height <= 0 || pixels.size < width * height * 4) return@use null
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
                val inversion = if (mask.size == width * height) {
                    Bitmap.createBitmap(width, height, Bitmap.Config.ALPHA_8).also {
                        it.copyPixelsFromBuffer(rowAligned(mask, width, height, it.rowBytes))
                    }
                } else {
                    null
                }
                CursorShape(
                    image = bitmap,
                    hotspot = Offset(hotspotX.toFloat(), hotspotY.toFloat()),
                    kind = fingerprint?.let { StandardCursor.of(it) },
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
        mediaStopped?.invoke()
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

    fun reportMediaFailure(failure: MediaFailure) {
        sink?.sessionVideoStopped(failure)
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

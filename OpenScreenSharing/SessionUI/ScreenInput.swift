#if os(iOS)
import SwiftUI
import UIKit
import UIKit.UIGestureRecognizerSubclass

final class ScreenInput: NSObject, UIGestureRecognizerDelegate, UIPointerInteractionDelegate {
    private static let tapSlop: CGFloat = 10
    private static let tapDuration: TimeInterval = 0.35
    private static let multiClickInterval: TimeInterval = 0.5
    private static let pressHold: TimeInterval = 0.3
    private static let pressIndicatorDelay: TimeInterval = 0.15
    private static let mouseCountsPerPoint: CGFloat = 2
    private static let touchMargin: CGFloat = 24
    private static let doubleTapDistance: CGFloat = 40
    private static let wheelPointsPerZoomDoubling: CGFloat = 100
    // Height of the I-beam of macOS 27.0.1 26A434, SkyLight CursorAsset IBeam and IBeamS.
    private static let iBeamPoints: CGFloat = 18

    private unowned let view: RemoteScreenUIView
    private unowned let controller: SessionController

    private var pointerInteraction: UIPointerInteraction!
    private var drag: ScreenDrag!
    private var drop: ScreenDrop!
    private var secondaryTapGesture: UITapGestureRecognizer?
    private var twoFingerPanGesture: UIPanGestureRecognizer?
    private var threeFingerSwipeGesture: ThreeFingerSwipeRecognizer!
    private var pinchGesture: UIPinchGestureRecognizer!
    private var rotationGesture: UIRotationGestureRecognizer!

    private var fingers: Set<UITouch> = []
    private var finger: Finger? {
        didSet {
            if finger == nil { view.pressIndicator.dismiss() }
        }
    }
    private var holdTask: Task<Void, Never>?
    private var ignoredTouches: Set<UITouch> = []
    private var nativeTouches: [UITouch: Int64] = [:]
    private var nativeTap: (start: CGPoint, time: TimeInterval)?
    private var nextNativeTouchID: Int64 = 0

    private var pointerTouches: Set<UITouch> = []
    private var lockedButtons: PointerButtons = []
    private var handleTouch: UITouch?
    private let systemPointerHover = UIHoverGestureRecognizer()
    private let windowTouches = TouchObserver(target: nil, action: nil)
    private var systemPointerLocation: CGPoint?
    private var suppressedHoverLocation: CGPoint?
    private var systemPointerOverPicture = false {
        didSet {
            if systemPointerOverPicture != oldValue { view.setNeedsRender() }
        }
    }
    private var pointerCursor: StandardCursor?
    private var pointerBeamLength: CGFloat = 0
    private var localPointerImage: (cursor: StandardCursor, beamLength: CGFloat, displayScale: CGFloat, image: CGImage, hotspot: CGPoint)?
    private var lastLockedMoveTime: TimeInterval = 0
    private var lockedMouseSpeed: CGFloat = 0

    private var twoFingerPan = ScrollPan()
    private var hardwareScroll = ScrollPan()
    private var wheelScroll = ScrollStream()
    private var wheelZoomsView = false
    private var wheelTranslation = CGPoint.zero

    private var zoomTouches: [UITouch: CGPoint] = [:]
    private var zoomTap: (start: CGPoint, time: TimeInterval, travel: CGFloat)?
    private var lastZoomTap: (location: CGPoint, time: TimeInterval)?

    private var pinchGoesToMac = false
    private var macPinchStarted = false
    private var previousPinchScale: CGFloat = 1
    private var pinchStartZoom: CGFloat = 1
    private var pinchLocation = CGPoint.zero
    private var pinchAnchor = CGPoint.zero
    private var macRotationStarted = false
    private var previousRotation: CGFloat = 0

    init(view: RemoteScreenUIView, controller: SessionController) {
        self.view = view
        self.controller = controller
        super.init()
        installGestures(on: view)
        drag = ScreenDrag(view: view, controller: controller, input: self)
        drop = ScreenDrop(view: view, controller: controller, drag: drag)
        pointerInteraction = UIPointerInteraction(delegate: self)
        view.addInteraction(pointerInteraction)
        PointerLock.addReceiver(self)
        NotificationCenter.default.addObserver(
            self, selector: #selector(pointerLockDidChange(_:)), name: UIPointerLockState.didChangeNotification, object: nil)
        systemPointerHover.addTarget(self, action: #selector(trackSystemPointer(_:)))
        systemPointerHover.delegate = self
        windowTouches.touchBegan = { [weak self] touch in self?.windowTouchBegan(touch) }
    }

    func windowDidChange() {
        for recognizer in [systemPointerHover, windowTouches] {
            recognizer.view?.removeGestureRecognizer(recognizer)
            view.window?.addGestureRecognizer(recognizer)
        }
    }


    func installGestures(on surface: UIView) {
        let secondaryTapGesture = UITapGestureRecognizer(target: self, action: #selector(handleSecondaryTap(_:)))
        secondaryTapGesture.numberOfTouchesRequired = 2
        secondaryTapGesture.allowedTouchTypes = [NSNumber(value: UITouch.TouchType.direct.rawValue)]

        let twoFingerPanGesture = UIPanGestureRecognizer(target: self, action: #selector(handleTwoFingerPan(_:)))
        twoFingerPanGesture.minimumNumberOfTouches = 2
        twoFingerPanGesture.maximumNumberOfTouches = 2
        twoFingerPanGesture.allowedTouchTypes = [NSNumber(value: UITouch.TouchType.direct.rawValue)]

        var recognizers: [UIGestureRecognizer] = [secondaryTapGesture, twoFingerPanGesture]
        if surface === view {
            self.secondaryTapGesture = secondaryTapGesture
            self.twoFingerPanGesture = twoFingerPanGesture

            threeFingerSwipeGesture = ThreeFingerSwipeRecognizer(target: self, action: #selector(handleThreeFingerSwipe(_:)))
            threeFingerSwipeGesture.onCapture = { [weak self] in self?.beginThreeFingerSwipe() }
            threeFingerSwipeGesture.onReset = { [weak self] in self?.setThreeFingerCompetitorsEnabled(true) }

            pinchGesture = UIPinchGestureRecognizer(target: self, action: #selector(handlePinch(_:)))
            rotationGesture = UIRotationGestureRecognizer(target: self, action: #selector(handleRotation(_:)))

            let scrollGesture = UIPanGestureRecognizer(target: self, action: #selector(handleHardwareScroll(_:)))
            scrollGesture.allowedScrollTypesMask = .continuous
            scrollGesture.allowedTouchTypes = []

            let wheelGesture = UIPanGestureRecognizer(target: self, action: #selector(handleWheel(_:)))
            wheelGesture.allowedScrollTypesMask = .discrete
            wheelGesture.allowedTouchTypes = []

            let hoverGesture = UIHoverGestureRecognizer(target: self, action: #selector(handleHover(_:)))

            recognizers += [threeFingerSwipeGesture, pinchGesture, rotationGesture, scrollGesture, wheelGesture, hoverGesture]
        }
        for recognizer in recognizers {
            recognizer.delegate = self
            recognizer.delaysTouchesEnded = false
            surface.addGestureRecognizer(recognizer)
        }
    }

    func gestureRecognizer(_ gestureRecognizer: UIGestureRecognizer, shouldRecognizeSimultaneouslyWith other: UIGestureRecognizer) -> Bool {
        if gestureRecognizer === systemPointerHover || other === systemPointerHover { return true }
        // Let the third contact take over even if a two-finger gesture has already begun.
        // The capture callback cancels those competitors before any command is sent.
        if gestureRecognizer === threeFingerSwipeGesture || other === threeFingerSwipeGesture { return true }
        let transforms: Set<UIGestureRecognizer> = [pinchGesture, rotationGesture]
        return transforms.contains(gestureRecognizer) && transforms.contains(other)
    }

    func gestureRecognizerShouldBegin(_ gestureRecognizer: UIGestureRecognizer) -> Bool {
        if gestureRecognizer === threeFingerSwipeGesture {
            return controller.canUseThreeFingerSwipes && !drag.isDragging
                && view.imageRect.contains(threeFingerSwipeGesture.startLocation)
        }
        if !(gestureRecognizer is UIHoverGestureRecognizer), threeFingerSwipeGesture.isCapturing || !ignoredTouches.isEmpty {
            return false
        }
        if drag.isDragging, !(gestureRecognizer is UIHoverGestureRecognizer) {
            return false
        }
        let touchesScreen = gestureRecognizer.view === view && gestureRecognizer.numberOfTouches > 0
        if controller.isZoomModeOn, touchesScreen || gestureRecognizer === rotationGesture {
            return false
        }
        if touchesScreen, controller.touchesNatively || !nativeTouches.isEmpty {
            return false
        }
        if gestureRecognizer === pinchGesture || gestureRecognizer === rotationGesture, gestureRecognizer.numberOfTouches > 0,
            !AppSettings.shared.pinchZooms
        {
            return controller.sendsGesturesToMac
        }
        if gestureRecognizer === rotationGesture {
            return gestureRecognizer.numberOfTouches == 0 && controller.sendsGesturesToMac
        }
        if gestureRecognizer is UITapGestureRecognizer {
            return controller.isControlling
        }
        if let pan = gestureRecognizer as? UIPanGestureRecognizer {
            return pan.numberOfTouches <= pan.maximumNumberOfTouches
        }
        return true
    }


    func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?, onTrackpad: Bool = false) {
        guard !drag.isDragging else { return }
        controller.stopScrollMomentum()
        view.takeKeyFocus()
        // UIKit may omit terminal callbacks after a scene/window transition. Keep only
        // suppressed contacts still present in this event, so a fresh sequence can start.
        let activeTouches = (event?.allTouches ?? touches).filter { $0.phase != .ended && $0.phase != .cancelled }
        ignoredTouches.formIntersection(activeTouches)
        if threeFingerSwipeGesture.isCapturing {
            ignoredTouches.formUnion(touches)
            return
        }
        if onTrackpad {
            if let tap = view.lastNativeTap { controller.movePointer(to: tap) }
            for touch in touches {
                if !ignoredTouches.isEmpty {
                    ignoredTouches.insert(touch)
                    continue
                }
                fingerBegan(touch)
            }
            return
        }
        var began: [RemoteTouch] = []
        for touch in touches {
            if !ignoredTouches.isEmpty {
                ignoredTouches.insert(touch)
                continue
            }
            switch touch.type {
            case .indirectPointer where isPointerLocked:
                break
            case _ where controller.isZoomModeOn:
                zoomTouchBegan(touch)
            case .direct, .pencil:
                if handleTouch == nil, isPointerLocked, controller.toolbarHandleFrame?.contains(touch.location(in: nil)) == true {
                    handleTouch = touch
                } else if controller.touchesNatively {
                    guard view.imageRect.insetBy(dx: -Self.touchMargin, dy: -Self.touchMargin).contains(touch.location(in: view)) else { break }
                    nextNativeTouchID += 1
                    nativeTouches[touch] = nextNativeTouchID
                    began.append(nativeTouch(touch, phase: .began))
                } else {
                    fingerBegan(touch)
                }
            case .indirectPointer: pointerBegan(touch, event: event)
            default: break
            }
        }
        controller.sendTouches(began)
    }

    func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent?) {
        let touches = touches.subtracting(ignoredTouches)
        zoomTouchesMoved(touches)
        controller.sendTouches(touches.filter { nativeTouches[$0] != nil }.map { nativeTouch($0, phase: .moved) })
        for touch in touches where zoomTouches[touch] == nil && nativeTouches[touch] == nil {
            switch touch.type {
            case .direct, .pencil: fingerMoved(touch)
            case .indirectPointer: pointerMoved(touch, event: event)
            default: break
            }
        }
    }

    func touchesEnded(_ touches: Set<UITouch>, cancelled: Bool) {
        let active = touches.subtracting(ignoredTouches)
        ignoredTouches.subtract(touches)
        let touches = active
        let native = touches.filter { nativeTouches[$0] != nil }
        liftNativeTouches(native, phase: cancelled ? .cancelled : .ended)
        for touch in touches.subtracting(native) {
            if cancelled, touch === drag.takenTouch {
                fingers.remove(touch)
                pointerTouches.remove(touch)
                if touch === finger?.touch { finger = nil }
                continue
            }
            if zoomTouches[touch] != nil {
                zoomTouchEnded(touch, cancelled: cancelled)
                continue
            }
            switch touch.type {
            case .direct, .pencil:
                if touch === handleTouch {
                    handleTouch = nil
                    if !cancelled, controller.toolbarHandleFrame?.contains(touch.location(in: nil)) == true { controller.tapToolbarHandle() }
                } else {
                    fingerEnded(touch, cancelled: cancelled)
                }
            case .indirectPointer: pointerEnded(touch)
            default: break
            }
        }
    }


    private func nativeTouch(_ touch: UITouch, phase: TouchPhase) -> RemoteTouch {
        let location = touch.location(in: view)
        if phase == .began {
            nativeTap = nativeTouches.count == 1 ? (location, touch.timestamp) : nil
        } else if let tap = nativeTap,
            touch.timestamp - tap.time > Self.tapDuration || hypot(location.x - tap.start.x, location.y - tap.start.y) > Self.tapSlop
        {
            nativeTap = nil
        }
        return RemoteTouch(id: nativeTouches[touch] ?? 0, phase: phase, location: view.imagePoint(for: location))
    }

    private func liftNativeTouches(_ touches: Set<UITouch>, phase: TouchPhase) {
        guard !touches.isEmpty else { return }
        let lifted = touches.map { nativeTouch($0, phase: phase) }
        controller.sendTouches(lifted)
        for touch in touches { nativeTouches[touch] = nil }
        if phase == .ended, nativeTap != nil, controller.touchesNatively, let tap = lifted.first {
            view.lastNativeTap = tap.location
        }
        nativeTap = nil
    }


    private func zoomTouchBegan(_ touch: UITouch) {
        let location = touch.location(in: view)
        zoomTouches[touch] = location
        zoomTap = zoomTouches.count == 1 ? (location, touch.timestamp, 0) : nil
    }

    private func zoomTouchesMoved(_ touches: Set<UITouch>) {
        let previous = zoomTouches
        var current = previous
        for touch in touches where previous[touch] != nil {
            current[touch] = touch.location(in: view)
        }
        guard current != previous else { return }
        zoomTouches = current
        if let tap = zoomTap, let location = current.values.first {
            zoomTap?.travel = max(tap.travel, hypot(location.x - tap.start.x, location.y - tap.start.y))
        }
        let from = Self.centroid(of: previous.values)
        let to = Self.centroid(of: current.values)
        var factor: CGFloat = 1
        if current.count > 1 {
            let spreadBefore = Self.spread(of: previous.values, around: from)
            let spreadAfter = Self.spread(of: current.values, around: to)
            if spreadBefore > 0 { factor = spreadAfter / spreadBefore }
        }
        view.setZoom(view.zoom * factor, keeping: view.imagePoint(for: from), at: to)
    }

    private func zoomTouchEnded(_ touch: UITouch, cancelled: Bool) {
        zoomTouches[touch] = nil
        guard zoomTouches.isEmpty else { return }
        let tap = zoomTap
        zoomTap = nil
        guard !cancelled, let tap, tap.travel <= Self.tapSlop, touch.timestamp - tap.time <= Self.tapDuration else {
            lastZoomTap = nil
            return
        }
        let location = touch.location(in: view)
        if let last = lastZoomTap, touch.timestamp - last.time <= Self.multiClickInterval,
            hypot(location.x - last.location.x, location.y - last.location.y) <= Self.doubleTapDistance
        {
            lastZoomTap = nil
            view.toggleZoom(at: location)
        } else {
            lastZoomTap = (location, touch.timestamp)
        }
    }

    private static func centroid(of points: some Collection<CGPoint>) -> CGPoint {
        let count = CGFloat(points.count)
        return CGPoint(x: points.reduce(0) { $0 + $1.x } / count, y: points.reduce(0) { $0 + $1.y } / count)
    }

    private static func spread(of points: some Collection<CGPoint>, around center: CGPoint) -> CGFloat {
        points.reduce(0) { $0 + hypot($1.x - center.x, $1.y - center.y) } / CGFloat(points.count)
    }


    private final class Finger {
        enum Phase {
            case pending
            case pointing
            case dragging
        }

        let touch: UITouch
        let start: CGPoint
        let startTime: TimeInterval
        let startPointer: CGPoint
        var last: CGPoint
        var phase = Phase.pending
        var travel: CGFloat = 0
        private var samples: [(point: CGPoint, time: TimeInterval)]

        init(touch: UITouch, location: CGPoint, pointer: CGPoint) {
            self.touch = touch
            start = location
            startTime = touch.timestamp
            startPointer = pointer
            last = location
            samples = [(location, touch.timestamp)]
        }

        func record(_ location: CGPoint, at time: TimeInterval) {
            travel = max(travel, hypot(location.x - start.x, location.y - start.y))
            last = location
            samples.append((location, time))
            samples.removeAll { time - $0.time > 0.1 }
        }

        func velocity(at time: TimeInterval) -> CGPoint {
            guard let first = samples.first, let last = samples.last, time - last.time < 0.05, last.time - first.time > 0.008 else { return .zero }
            let interval = last.time - first.time
            return CGPoint(x: (last.point.x - first.point.x) / interval, y: (last.point.y - first.point.y) / interval)
        }

        func isTap(endedAt time: TimeInterval) -> Bool {
            travel <= ScreenInput.tapSlop && time - startTime <= ScreenInput.tapDuration
        }
    }

    private func fingerBegan(_ touch: UITouch) {
        fingers.insert(touch)
        guard fingers.count == 1 else {
            if let finger { end(finger, liftedAt: nil) }
            return
        }
        let next = Finger(touch: touch, location: touch.location(in: view), pointer: controller.pointerPosition)
        finger = next
        guard controller.isControlling else { return }
        view.pressIndicator.beginHold(delay: Self.pressIndicatorDelay, duration: Self.pressHold - Self.pressIndicatorDelay)
        holdTask = Task { [weak self] in
            try? await Task.sleep(seconds: Self.pressHold)
            guard !Task.isCancelled, let self, self.finger === next, next.phase == .pending else { return }
            self.beginDrag(next)
        }
    }

    private func fingerMoved(_ touch: UITouch) {
        guard let finger, finger.touch === touch else { return }
        let location = touch.location(in: view)
        let delta = CGPoint(x: location.x - finger.last.x, y: location.y - finger.last.y)
        finger.record(location, at: touch.timestamp)
        if finger.phase == .pending, finger.travel > Self.tapSlop {
            finger.phase = .pointing
            view.pressIndicator.dismiss()
        }
        let velocity = finger.velocity(at: touch.timestamp)
        movePointer(by: delta, speed: hypot(velocity.x, velocity.y))
        if finger.phase == .dragging { drag.begin(with: touch, relative: true) }
    }

    private func fingerEnded(_ touch: UITouch, cancelled: Bool) {
        fingers.remove(touch)
        guard let finger, finger.touch === touch else { return }
        end(finger, liftedAt: cancelled ? nil : touch.timestamp)
    }

    private func end(_ finger: Finger, liftedAt time: TimeInterval?) {
        self.finger = nil
        holdTask?.cancel()
        holdTask = nil
        switch finger.phase {
        case .pending:
            guard let time, finger.isTap(endedAt: time), controller.isControlling else { break }
            controller.movePointer(to: finger.startPointer)
            controller.click(.primary)
        case .pointing:
            break
        case .dragging:
            controller.release(.primary)
        }
    }

    private func beginDrag(_ finger: Finger) {
        holdTask?.cancel()
        holdTask = nil
        finger.phase = .dragging
        controller.press(.primary, clickCount: 1)
        view.pressIndicator.press()
        if #available(iOS 17.5, *) {
            UIImpactFeedbackGenerator(style: .light).impactOccurred(at: finger.last)
        } else {
            UIImpactFeedbackGenerator(style: .light).impactOccurred()
        }
    }

    func movePointer(by delta: CGPoint, speed: CGFloat) {
        let gain = 1.2 + min(speed / 1200, 1.8)
        let scale = view.displayScale
        guard scale > 0 else { return }
        controller.movePointer(
            to: CGPoint(
                x: controller.pointerPosition.x + delta.x * gain / scale,
                y: controller.pointerPosition.y + delta.y * gain / scale
            ))
        view.keepPointerVisible()
    }


    private func setThreeFingerCompetitorsEnabled(_ enabled: Bool) {
        for gesture in [secondaryTapGesture, twoFingerPanGesture, pinchGesture, rotationGesture] {
            gesture?.isEnabled = enabled
        }
    }

    private func beginThreeFingerSwipe() {
        holdTask?.cancel()
        holdTask = nil
        if let finger { end(finger, liftedAt: nil) }
        ignoredTouches.formUnion(fingers)
        fingers.removeAll()
        ignoredTouches.formUnion(nativeTouches.keys)
        liftNativeTouches(Set(nativeTouches.keys), phase: .cancelled)
        twoFingerPan.stream.end(velocity: .zero, cancelled: true, scale: view.displayScale, on: controller)
        controller.stopScrollMomentum()
        view.pressIndicator.dismiss()
        setThreeFingerCompetitorsEnabled(false)
    }

    @objc private func handleThreeFingerSwipe(_ gesture: ThreeFingerSwipeRecognizer) {
        guard gesture.state == .ended, let direction = gesture.direction else { return }
        controller.performThreeFingerSwipe(direction)
    }

    @objc private func handleSecondaryTap(_ gesture: UITapGestureRecognizer) {
        controller.click(.secondary)
    }

    @objc private func handleTwoFingerPan(_ gesture: UIPanGestureRecognizer) {
        handleScrollPan(gesture, &twoFingerPan, pansView: !controller.isControlling, scrollsOnBegin: false)
    }

    @objc private func handleHardwareScroll(_ gesture: UIPanGestureRecognizer) {
        handleScrollPan(gesture, &hardwareScroll, pansView: controller.isZoomModeOn, scrollsOnBegin: true)
    }

    private func handleScrollPan(_ gesture: UIPanGestureRecognizer, _ pan: inout ScrollPan, pansView: Bool, scrollsOnBegin: Bool) {
        let translation = gesture.translation(in: view)
        switch gesture.state {
        case .began, .changed:
            if gesture.state == .began {
                pan = ScrollPan(pansView: pansView, stream: ScrollStream(usesPhases: controller.sendsGesturesToMac))
                guard scrollsOnBegin else { return }
            }
            let delta = CGPoint(x: translation.x - pan.translation.x, y: translation.y - pan.translation.y)
            pan.translation = translation
            if pan.pansView {
                view.panViewport(by: delta)
            } else {
                pan.stream.scroll(by: delta, scale: view.displayScale, on: controller)
            }
        case .ended:
            pan.stream.end(velocity: gesture.velocity(in: view), cancelled: false, scale: view.displayScale, on: controller)
        default:
            pan.stream.end(velocity: .zero, cancelled: true, scale: view.displayScale, on: controller)
        }
    }

    @objc private func handlePinch(_ gesture: UIPinchGestureRecognizer) {
        if gesture.state == .began {
            pinchGoesToMac =
                controller.sendsGesturesToMac && !controller.isZoomModeOn
                && (gesture.numberOfTouches == 0 || !AppSettings.shared.pinchZooms)
        }
        if pinchGoesToMac {
            handleMacPinch(gesture)
            return
        }
        switch gesture.state {
        case .began:
            pinchStartZoom = view.zoom / gesture.scale
            pinchLocation = gesture.location(in: view)
            pinchAnchor = view.imagePoint(for: pinchLocation)
        case .changed:
            let zoom = pinchStartZoom * gesture.scale
            if zoom > 1 {
                view.setZoom(zoom, keeping: pinchAnchor, at: pinchLocation)
            } else if view.zoom != 1 {
                view.applyScale(.fit)
                pinchAnchor = view.imagePoint(for: pinchLocation)
            }
        default:
            break
        }
    }

    private func handleMacPinch(_ gesture: UIPinchGestureRecognizer) {
        switch gesture.state {
        case .began:
            macPinchStarted = false
            previousPinchScale = 1
        case .changed:
            if !macPinchStarted {
                macPinchStarted = true
                controller.magnify(by: gesture.scale - 1, phase: .began)
            } else {
                controller.magnify(by: gesture.scale / previousPinchScale - 1, phase: .changed)
            }
            previousPinchScale = gesture.scale
        default:
            if macPinchStarted {
                controller.magnify(by: 0, phase: gesture.state == .ended ? .ended : .cancelled)
            }
            macPinchStarted = false
        }
    }

    @objc private func handleRotation(_ gesture: UIRotationGestureRecognizer) {
        switch gesture.state {
        case .began:
            macRotationStarted = false
            previousRotation = 0
        case .changed:
            let phase: GesturePhase
            if !macRotationStarted {
                guard abs(gesture.rotation) > 0.08 else { return }
                macRotationStarted = true
                phase = .began
            } else {
                phase = .changed
            }
            controller.rotate(degrees: -(gesture.rotation - previousRotation) * 180 / .pi, phase: phase)
            previousRotation = gesture.rotation
        default:
            if macRotationStarted {
                controller.rotate(degrees: 0, phase: gesture.state == .ended ? .ended : .cancelled)
            }
            macRotationStarted = false
        }
    }


    @objc private func handleWheel(_ gesture: UIPanGestureRecognizer) {
        let translation = gesture.translation(in: view)
        switch gesture.state {
        case .began:
            wheelTranslation = .zero
            wheelScroll = ScrollStream()
            wheelZoomsView = controller.isZoomModeOn
        case .changed:
            let delta = CGPoint(x: translation.x - wheelTranslation.x, y: translation.y - wheelTranslation.y)
            wheelTranslation = translation
            if wheelZoomsView {
                let location = gesture.location(in: view)
                let factor = pow(2, delta.y / Self.wheelPointsPerZoomDoubling)
                view.setZoom(view.zoom * factor, keeping: view.imagePoint(for: location), at: location)
            } else {
                wheelScroll.scroll(by: delta, scale: view.displayScale, on: controller)
            }
        default:
            break
        }
    }

    @objc private func handleHover(_ gesture: UIHoverGestureRecognizer) {
        guard !isPointerLocked, !controller.isZoomModeOn else { return }
        switch gesture.state {
        case .began, .changed:
            guard !isSuppressedHover(gesture) else { return }
            let location = gesture.location(in: view)
            if view.imageRect.insetBy(dx: -40, dy: -40).contains(location) {
                controller.movePointer(to: view.imagePoint(for: location))
            }
        default:
            controller.pointerLeftScreen()
        }
    }


    private func pointerBegan(_ touch: UITouch, event: UIEvent?) {
        pointerTouches.insert(touch)
        controller.movePointer(to: view.imagePoint(for: touch.location(in: view)))
        controller.setPressedButtons(buttons(from: event))
    }

    private func pointerMoved(_ touch: UITouch, event: UIEvent?) {
        guard pointerTouches.contains(touch) else { return }
        controller.movePointer(to: view.imagePoint(for: touch.location(in: view)))
        let buttons = buttons(from: event)
        if buttons != controller.pointerButtons {
            controller.setPressedButtons(buttons)
        }
        drag.begin(with: touch, relative: false)
    }

    private func pointerEnded(_ touch: UITouch) {
        guard pointerTouches.remove(touch) != nil, pointerTouches.isEmpty else { return }
        controller.setPressedButtons([])
    }

    private func buttons(from event: UIEvent?) -> PointerButtons {
        guard let mask = event?.buttonMask else { return .primary }
        var buttons: PointerButtons = []
        if mask.contains(.primary) { buttons.insert(.primary) }
        if mask.contains(.secondary) { buttons.insert(.secondary) }
        if mask.contains(.button(3)) { buttons.insert(.middle) }
        return buttons.isEmpty ? .primary : buttons
    }


    private var isPointerLocked: Bool {
        !controller.sceneInBackground && PointerLock.isLocked(view.window?.windowScene)
    }

    func lockedMouseMoved(by counts: CGPoint) {
        guard isPointerLocked, counts.x.isFinite, counts.y.isFinite else { return }
        let delta = CGPoint(x: counts.x / Self.mouseCountsPerPoint, y: counts.y / Self.mouseCountsPerPoint)
        let now = CACurrentMediaTime()
        let interval = min(max(now - lastLockedMoveTime, 0.001), 0.1)
        lastLockedMoveTime = now
        lockedMouseSpeed += (hypot(delta.x, delta.y) / interval - lockedMouseSpeed) * min(1, interval / 0.05)
        movePointer(by: delta, speed: lockedMouseSpeed)
    }

    func lockedMouseButton(_ button: PointerButtons, pressed: Bool) {
        guard isPointerLocked else { return }
        if pressed {
            controller.stopScrollMomentum()
            view.takeKeyFocus()
            lockedButtons.insert(button)
            controller.press(button)
        } else if lockedButtons.remove(button) != nil {
            controller.release(button)
        }
    }

    @objc private func pointerLockDidChange(_ notification: Notification) {
        guard let scene = notification.userInfo?[UIPointerLockState.sceneUserInfoKey] as? UIScene,
            scene === view.window?.windowScene
        else { return }
        lockedMouseSpeed = 0
        controller.isPointerLocked = isPointerLocked
        let held = lockedButtons
        lockedButtons = []
        if !pointerTouches.isEmpty {
            pointerTouches.removeAll()
            controller.setPressedButtons([])
        } else if !held.isEmpty {
            controller.release(held)
        }
        if isPointerLocked {
            controller.updateSystemPointerHover(nil)
            if let systemPointerLocation {
                self.systemPointerLocation = nil
                controller.movePointer(to: view.imagePoint(for: view.convert(systemPointerLocation, from: nil)))
                view.keepPointerVisible()
            }
        }
        pointerInteraction.invalidate()
    }

    private func isSuppressedHover(_ gesture: UIHoverGestureRecognizer) -> Bool {
        if #available(iOS 16.1, *), gesture.zOffset > 0 {
            suppressedHoverLocation = nil
            return false
        }
        let location = gesture.location(in: nil)
        if let suppressedHoverLocation,
            hypot(location.x - suppressedHoverLocation.x, location.y - suppressedHoverLocation.y) < 1
        {
            return true
        }
        suppressedHoverLocation = nil
        return false
    }

    @objc private func trackSystemPointer(_ gesture: UIHoverGestureRecognizer) {
        guard !isPointerLocked else {
            controller.updateSystemPointerHover(nil)
            return
        }
        switch gesture.state {
        case .began, .changed:
            guard !isSuppressedHover(gesture) else { return }
            let location = gesture.location(in: nil)
            systemPointerLocation = location
            controller.lastSystemPointerLocation = location
            let overPicture = view.imageRect.contains(gesture.location(in: view))
            controller.isSystemPointerOverPicture = overPicture
            var fromPointer = true
            if #available(iOS 16.1, *) { fromPointer = gesture.zOffset == 0 }
            systemPointerOverPicture = overPicture && fromPointer
            controller.updateSystemPointerHover(fromPointer ? location : nil)
        default:
            controller.updateSystemPointerHover(nil)
        }
    }

    private func windowTouchBegan(_ touch: UITouch) {
        if touch.type != .indirectPointer {
            if let location = systemPointerLocation ?? controller.lastSystemPointerLocation {
                suppressedHoverLocation = location
            }
            if systemPointerOverPicture, controller.touchesNatively {
                controller.hidePointerForTouch()
            }
            systemPointerLocation = nil
            systemPointerOverPicture = false
            controller.updateSystemPointerHover(nil)
        } else {
            suppressedHoverLocation = nil
            if !isPointerLocked {
                systemPointerLocation = touch.location(in: nil)
                controller.lastSystemPointerLocation = systemPointerLocation
            }
        }
    }

    func pointerInteraction(_ interaction: UIPointerInteraction, regionFor request: UIPointerRegionRequest, defaultRegion: UIPointerRegion) -> UIPointerRegion? {
        guard view.imageRect.contains(request.location) else { return nil }
        return UIPointerRegion(rect: view.imageRect, identifier: (controller.isZoomModeOn ? "zoom" : "screen") as NSString)
    }

    func pointerInteraction(_ interaction: UIPointerInteraction, styleFor region: UIPointerRegion) -> UIPointerStyle? {
        guard (region.identifier as? NSString) == "screen", controller.isControlling else { return nil }
        guard let pointerCursor else { return .hidden() }
        return PointerShape.style(for: pointerCursor, beamLength: pointerBeamLength)
    }

    func showsCursorAsPointer(_ shape: CursorShape?, visible: Bool, scale: CGFloat) -> Bool {
        let cursor = visible && AppSettings.shared.cursorStyle == .system ? shape?.kind : nil
        let beamLength = Self.iBeamPoints * scale * controller.info.cursorPixelsPerPoint
        if cursor != pointerCursor || (cursor == .iBeam || cursor == .verticalIBeam) && beamLength != pointerBeamLength {
            pointerCursor = cursor
            pointerBeamLength = beamLength
            pointerInteraction.invalidate()
        }
        return pointerCursor != nil && systemPointerOverPicture && !isPointerLocked && controller.isControlling
            && !controller.isZoomModeOn
    }

    func localPointer(for shape: CursorShape?, scale: CGFloat) -> CursorShape? {
        guard let shape, scale > 0 else { return nil }
        let displayScale = view.traitCollection.displayScale
        if case .theme(let id) = AppSettings.shared.cursorStyle {
            guard let kind = shape.kind, let drawn = CursorThemeStore.shared.theme(id: id)?.image(for: kind, scale: displayScale) else {
                return nil
            }
            return CursorShape(
                image: drawn.image, hotspot: CGPoint(x: drawn.hotspot.x / scale, y: drawn.hotspot.y / scale), kind: kind,
                scale: drawn.scale * scale)
        }
        guard let pointerCursor else { return nil }
        if localPointerImage?.cursor != pointerCursor || localPointerImage?.beamLength != pointerBeamLength
            || localPointerImage?.displayScale != displayScale
        {
            guard let drawn = PointerShape.mask(for: pointerCursor, beamLength: pointerBeamLength, scale: displayScale) else { return nil }
            localPointerImage = (pointerCursor, pointerBeamLength, displayScale, drawn.image, drawn.hotspot)
        }
        guard let localPointerImage else { return nil }
        return CursorShape(
            image: localPointerImage.image, hotspot: CGPoint(x: localPointerImage.hotspot.x / scale, y: localPointerImage.hotspot.y / scale),
            kind: shape.kind, scale: displayScale * scale,
            material: CursorMaterial(
                isDarkInterface: view.traitCollection.userInterfaceStyle == .dark,
                increasesContrast: UIAccessibility.isDarkerSystemColorsEnabled))
    }


    func accessibilityActions() -> [UIAccessibilityCustomAction] {
        [
            UIAccessibilityCustomAction(name: String(localized: "Click")) { [weak self] _ in
                self?.controller.click(.primary)
                return self?.controller.isControlling ?? false
            },
            UIAccessibilityCustomAction(name: String(localized: "Right-Click")) { [weak self] _ in
                self?.controller.click(.secondary)
                return self?.controller.isControlling ?? false
            },
            UIAccessibilityCustomAction(name: String(localized: "Show or Hide Keyboard")) { [weak self] _ in
                self?.controller.toggleKeyboard()
                return true
            },
        ]
    }
}

private final class TouchObserver: UIGestureRecognizer {
    var touchBegan: (UITouch) -> Void = { _ in }

    override init(target: Any?, action: Selector?) {
        super.init(target: target, action: action)
        cancelsTouchesInView = false
        delaysTouchesEnded = false
    }

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent) {
        touches.forEach(touchBegan)
        state = .failed
    }
}

private struct ScrollPan {
    var translation = CGPoint.zero
    var pansView = false
    var stream = ScrollStream()
}
#endif

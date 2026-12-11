#if os(iOS)
import UIKit

final class ScreenWindowTracker {
    private unowned let view: UIView
    private let report: (_ area: CGSize, _ scale: CGFloat, _ screen: CGSize) -> Void
    private weak var scene: UIWindowScene?
    private var geometryObservation: NSKeyValueObservation?
    private var reportTask: Task<Void, Never>?
    private var reportedArea: CGSize?
    private var reportedScale: CGFloat?
    private var matchesWindow = false
    private(set) var fillsScreen = false
    private(set) var obstructions = ScreenObstructions()
    private var replacedMinimumSize: CGSize?
    private var followsDeviceOrientation = false
    private var preferredOrientation: UIInterfaceOrientationMask?
    private var awaitsRotation = false
    private var tracksLandscapeTurns = false {
        didSet {
            guard tracksLandscapeTurns != oldValue else { return }
            let name = UIDevice.orientationDidChangeNotification
            if tracksLandscapeTurns {
                UIDevice.current.beginGeneratingDeviceOrientationNotifications()
                NotificationCenter.default.addObserver(self, selector: #selector(deviceDidTurn), name: name, object: nil)
            } else {
                NotificationCenter.default.removeObserver(self, name: name, object: nil)
                UIDevice.current.endGeneratingDeviceOrientationNotifications()
                landscapeSide = nil
            }
        }
    }
    private var landscapeSide: UIInterfaceOrientationMask?

    init(view: UIView, report: @escaping (_ area: CGSize, _ scale: CGFloat, _ screen: CGSize) -> Void) {
        self.view = view
        self.report = report
        if #available(iOS 26, *) {
            view.cornerConfiguration = .corners(radius: .containerConcentric())
        }
    }

    var screenArea: CGRect? {
        guard let window = view.window else { return nil }
        var area = window.bounds
        if !fillsScreen {
            var insets = UIEdgeInsets.zero
            if view.traitCollection.userInterfaceIdiom == .phone {
                let safeArea = window.safeAreaInsets
                switch window.windowScene?.interfaceOrientationCompat {
                case .landscapeLeft, .landscapeRight:
                    insets.left = safeArea.left
                    insets.right = safeArea.right
                    for occlusion in obstructions.occlusions {
                        let rect = window.convert(occlusion, from: view)
                        if rect.midX < area.midX {
                            insets.left = max(insets.left, rect.maxX - area.minX)
                        } else {
                            insets.right = max(insets.right, area.maxX - rect.minX)
                        }
                    }
                case .portraitUpsideDown:
                    insets.bottom = safeArea.bottom
                    for occlusion in obstructions.occlusions {
                        let rect = window.convert(occlusion, from: view)
                        if rect.midY >= area.midY {
                            insets.bottom = max(insets.bottom, area.maxY - rect.minY)
                        }
                    }
                default:
                    insets.top = safeArea.top
                    for occlusion in obstructions.occlusions {
                        let rect = window.convert(occlusion, from: view)
                        if rect.midY < area.midY {
                            insets.top = max(insets.top, rect.maxY - area.minY)
                        }
                    }
                }
            }
            area = area.inset(by: obstructions.clearingCorners(insets))
        }
        let visible = view.convert(area, from: window).intersection(view.bounds)
        return visible.isNull || visible.isEmpty ? nil : visible
    }

    func windowDidChange() {
        let newScene = view.window?.windowScene
        if newScene !== scene {
            detach()
            scene = newScene
            if let newScene {
                if #available(iOS 16, *) {
                    geometryObservation = newScene.observe(\.effectiveGeometry) { [weak self] _, _ in
                        MainActor.assumeIsolated { self?.geometryDidChange() }
                    }
                }
                applySizeRestriction()
            }
        }
        geometryDidChange()
    }

    func geometryDidChange() {
        let previousObstructions = obstructions
        let shape = scene.flatMap { DisplayShape(screen: $0.screen, orientation: $0.interfaceOrientationCompat) }
        var occlusions: [CGRect] = []
        if let scene, let cutout = shape?.cutout {
            occlusions = [view.convert(cutout, from: scene.screen.coordinateSpace)]
        }
        if #available(iOS 26, *) {
            obstructions = ScreenObstructions(
                occlusions: occlusions,
                topLeft: view.effectiveRadius(corner: .topLeft),
                topRight: view.effectiveRadius(corner: .topRight),
                bottomLeft: view.effectiveRadius(corner: .bottomLeft),
                bottomRight: view.effectiveRadius(corner: .bottomRight)
            )
        } else {
            let radius = windowCoversScreen ? shape?.cornerRadius ?? 0 : 0
            obstructions = ScreenObstructions(
                occlusions: occlusions, topLeft: radius, topRight: radius, bottomLeft: radius, bottomRight: radius)
        }
        if obstructions != previousObstructions {
            view.setNeedsLayout()
        }
        guard let scene, let area = screenArea?.size, area.width > 0, area.height > 0 else { return }
        updateOrientation(scene)
        let awaitsOrientation =
            view.traitCollection.userInterfaceIdiom == .phone && !followsDeviceOrientation && matchesWindow && preferredOrientation == nil
        guard !awaitsRotation, !awaitsOrientation, !scene.isInteractivelyResizingCompat else {
            reportTask?.cancel()
            reportTask = nil
            return
        }
        guard reportTask == nil else { return }
        reportTask = Task { [weak self] in
            guard let self, !Task.isCancelled else { return }
            self.reportTask = nil
            self.reportArea()
        }
    }

    func setFollowsDeviceOrientation(_ follows: Bool) {
        guard follows != followsDeviceOrientation else { return }
        followsDeviceOrientation = follows
        geometryDidChange()
    }

    func setPreferredOrientation(_ orientation: UIInterfaceOrientationMask?) {
        guard orientation != preferredOrientation else { return }
        preferredOrientation = orientation
        geometryDidChange()
    }

    func setFillsScreen(_ fills: Bool) {
        guard fills != fillsScreen else { return }
        fillsScreen = fills
        view.setNeedsLayout()
    }

    func setMatchesWindow(_ matches: Bool) {
        guard matches != matchesWindow else { return }
        matchesWindow = matches
        applySizeRestriction()
        geometryDidChange()
    }

    func detach() {
        geometryObservation = nil
        reportTask?.cancel()
        reportTask = nil
        reportedArea = nil
        reportedScale = nil
        awaitsRotation = false
        tracksLandscapeTurns = false
        guard let scene else { return }
        if let replacedMinimumSize {
            scene.sizeRestrictions?.minimumSize = replacedMinimumSize
            self.replacedMinimumSize = nil
        }
        SessionOrientation.update(scene, to: nil)
        self.scene = nil
    }

    private func reportArea() {
        guard let scene, !scene.isInteractivelyResizingCompat, let area = screenArea?.size else { return }
        let scale = view.traitCollection.displayScale
        guard area != reportedArea || scale != reportedScale else { return }
        reportedArea = area
        reportedScale = scale
        report(area, scale, scene.screen.bounds.size)
    }

    private func applySizeRestriction() {
        guard let restrictions = scene?.sizeRestrictions else { return }
        if matchesWindow {
            if replacedMinimumSize == nil {
                replacedMinimumSize = restrictions.minimumSize
            }
            restrictions.minimumSize = VirtualDisplayMode.minimumWindowPoints
        } else if let replacedMinimumSize {
            restrictions.minimumSize = replacedMinimumSize
            self.replacedMinimumSize = nil
        }
    }

    private var windowCoversScreen: Bool {
        guard let window = view.window, let screen = window.windowScene?.screen.bounds.size else { return false }
        let size = window.bounds.size
        return (abs(size.width - screen.width) < 1 && abs(size.height - screen.height) < 1)
            || (abs(size.width - screen.height) < 1 && abs(size.height - screen.width) < 1)
    }

    // The Duo's inner display is rotated 90° relative to UIDevice
    // (-[SBWindowScene systemSpaceOrientationForDeviceOrientation:], iOS 27.3 24C65).
    @objc private func deviceDidTurn() {
        switch UIDevice.current.orientation {
        case .portrait: landscapeSide = .landscapeLeft
        case .portraitUpsideDown: landscapeSide = .landscapeRight
        default: return
        }
        geometryDidChange()
    }

    private func updateOrientation(_ scene: UIWindowScene) {
        let orientation: UIInterfaceOrientationMask?
        if view.traitCollection.userInterfaceIdiom == .phone {
            tracksLandscapeTurns = scene.isDuoInnerDisplay && !followsDeviceOrientation && preferredOrientation == .landscape
            orientation = followsDeviceOrientation ? nil : landscapeSide ?? preferredOrientation
        } else {
            orientation = windowCoversScreen ? .landscape : nil
        }
        let requested = SessionOrientation.update(scene, to: orientation) { [weak self] in
            self?.rotationRefused(in: scene)
        }
        let current = UIInterfaceOrientationMask(rawValue: 1 << scene.interfaceOrientationCompat.rawValue)
        awaitsRotation = (requested || awaitsRotation) && orientation.map { !$0.contains(current) } ?? false
    }

    private func rotationRefused(in scene: UIWindowScene) {
        guard awaitsRotation, scene === self.scene else { return }
        var responder = view.next
        while let current = responder, !(current is UIViewController) {
            responder = current.next
        }
        if #available(iOS 16, *), let transition = (responder as? UIViewController)?.transitionCoordinator,
            transition.animate(alongsideTransition: nil, completion: { [weak self] _ in
                guard let self, self.awaitsRotation, scene === self.scene else { return }
                SessionOrientation.request(scene) { [weak self] in
                    self?.rotationRefused(in: scene)
                }
            })
        {
            return
        }
        awaitsRotation = false
        geometryDidChange()
    }
}

final class SessionOrientation {
    private static let holds = NSMapTable<UIWindowScene, SessionOrientation>.weakToStrongObjects()
    private let supported: UIInterfaceOrientationMask
    private let requestMask: UIInterfaceOrientationMask?
    private let prefersLock: Bool

    static func supportedOrientations(for scene: UIWindowScene?) -> UIInterfaceOrientationMask {
        guard let scene else { return .all }
        if let hold = holds.object(forKey: scene) { return hold.supported }
        // On iOS 27.1–27.3, -[UIApplication _supportedInterfaceOrientationsForWindow:] strips upside-down
        // from .all on iPhone. With no app mask, -[UIViewController __supportedInterfaceOrientations] uses
        // the hosting controller's own four orientations on the Duo inner display.
        if #unavailable(iOS 27.4), scene.isDuoInnerDisplay { return [] }
        return .all
    }

    static func prefersLock(in scene: UIWindowScene?) -> Bool {
        scene.flatMap { holds.object(forKey: $0) }?.prefersLock ?? false
    }

    // SpringBoard keeps the iPhone Duo inner display following the device for an app whose orientations cover one axis
    // and letterboxes the scene instead, while the app sees a normal rotation
    // (-[SBApplication modernAppShouldLockOrientationOnDisplayIdentity:supportedInterfaceOrientations:]).
    private init(_ scene: UIWindowScene, orientation: UIInterfaceOrientationMask) {
        let onInnerDisplay = scene.isDuoInnerDisplay
        supported = onInnerDisplay ? .all : orientation
        let current = UIInterfaceOrientationMask(rawValue: 1 << scene.interfaceOrientationCompat.rawValue)
        prefersLock = onInnerDisplay && orientation.contains(current)
        if #available(iOS 26, *), onInnerDisplay, prefersLock || scene.effectiveGeometry.isInterfaceOrientationLocked {
            requestMask = nil
        } else {
            requestMask = orientation
        }
    }

    @discardableResult
    static func update(
        _ scene: UIWindowScene, to orientation: UIInterfaceOrientationMask?, refused: @escaping @MainActor @Sendable () -> Void = {}
    ) -> Bool {
        let previous = holds.object(forKey: scene)
        let hold = orientation.map { SessionOrientation(scene, orientation: $0) }
        let supportedChanged = previous?.supported != hold?.supported
        let lockChanged = (previous?.prefersLock ?? false) != (hold?.prefersLock ?? false)
        guard supportedChanged || lockChanged || previous?.requestMask != hold?.requestMask else { return false }
        if let hold {
            holds.setObject(hold, forKey: scene)
        } else {
            holds.removeObject(forKey: scene)
        }
        guard #available(iOS 16, *) else {
            UIViewController.attemptRotationToDeviceOrientation()
            return false
        }
        for window in scene.windows {
            var controller = window.rootViewController
            while let current = controller {
                if supportedChanged {
                    current.setNeedsUpdateOfSupportedInterfaceOrientations()
                }
                if #available(iOS 26, *), lockChanged {
                    current.setNeedsUpdateOfPrefersInterfaceOrientationLocked()
                }
                controller = current.presentedViewController
            }
        }
        if let hold, hold.requestMask == nil { return !hold.prefersLock }
        request(scene, refused: refused)
        return true
    }

    @available(iOS 16, *)
    static func request(_ scene: UIWindowScene, refused: @escaping @MainActor @Sendable () -> Void) {
        // SpringBoard stores the requested mask and holds the scene to it until the device turns to another orientation
        // (-[SBTraitsSceneOrientationRequestsAssistant checkValidityAgainstUpdateReasons:]).
        let orientation = holds.object(forKey: scene)?.requestMask ?? .all
        scene.requestGeometryUpdate(.iOS(interfaceOrientations: orientation)) { _ in
            Task { @MainActor in refused() }
        }
    }
}

extension UIWindowScene {
    // Duo uses 466×678 and 669×951 point canvases. The inner panel's native pixel size can differ from the canvas at 3x.
    fileprivate var isDuoInnerDisplay: Bool {
        guard DeviceModel.identifier == "iPhone19,4" else { return false }
        let size = screen.bounds.size
        return min(size.width, size.height) >= 600
    }

    fileprivate var interfaceOrientationCompat: UIInterfaceOrientation {
        if #available(iOS 16, *) {
            effectiveGeometry.interfaceOrientation
        } else {
            interfaceOrientation
        }
    }

    fileprivate var isInteractivelyResizingCompat: Bool {
        if #available(iOS 26, *) {
            effectiveGeometry.isInteractivelyResizing
        } else {
            false
        }
    }
}

final class AppDelegate: NSObject, UIApplicationDelegate {
    func application(_ application: UIApplication, supportedInterfaceOrientationsFor window: UIWindow?) -> UIInterfaceOrientationMask {
        SessionOrientation.supportedOrientations(for: window?.windowScene)
    }
}
#endif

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
        guard let scene, !scene.isInteractivelyResizingCompat else {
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
        guard let scene else { return }
        if let replacedMinimumSize {
            scene.sizeRestrictions?.minimumSize = replacedMinimumSize
            self.replacedMinimumSize = nil
        }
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
        // On iOS 27.1–27.3, -[UIApplication _supportedInterfaceOrientationsForWindow:] strips upside-down
        // from .all on iPhone. With no app mask, -[UIViewController __supportedInterfaceOrientations] uses
        // the hosting controller's own four orientations on the Duo inner display.
        if #unavailable(iOS 27.4), window?.windowScene?.isDuoInnerDisplay == true { return [] }
        return .all
    }
}
#endif

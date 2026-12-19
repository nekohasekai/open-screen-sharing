import CoreGraphics
import Foundation

/// Discrete intent: one action after lifting, rather than an interactive Mac animation.
nonisolated struct ThreeFingerSwipe {
    enum Action: Equatable {
        case previousDesktop, nextDesktop, missionControl, appWindows
    }

    enum Direction: CaseIterable {
        case left, right, up, down

        var action: Action {
            switch self {
            // Match a Mac trackpad: swiping content left reveals the desktop on the right.
            case .left: .nextDesktop
            case .right: .previousDesktop
            case .up: .missionControl
            case .down: .appWindows
            }
        }
    }

    private var origin: CGPoint?
    private var position = CGPoint.zero

    mutating func begin(at point: CGPoint) {
        origin = point
        position = point
    }

    mutating func move(to point: CGPoint) {
        guard origin != nil else { return }
        position = point
    }

    mutating func end() -> Direction? {
        guard let origin else { return nil }
        self.origin = nil
        let x = position.x - origin.x
        let y = position.y - origin.y
        // Use points on the iPad, independent of remote resolution and picture zoom.
        let minimumDistance: CGFloat = 60
        let axisDominance: CGFloat = 1.5
        if abs(x) >= minimumDistance, abs(x) >= abs(y) * axisDominance {
            return x < 0 ? .left : .right
        }
        if abs(y) >= minimumDistance, abs(y) >= abs(x) * axisDominance {
            return y < 0 ? .up : .down
        }
        return nil
    }

    mutating func cancel() { origin = nil }
}

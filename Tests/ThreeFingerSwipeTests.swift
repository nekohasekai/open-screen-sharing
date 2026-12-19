import CoreGraphics
import Foundation

@main
struct ThreeFingerSwipeTests {
    static func main() {
        let origin = CGPoint(x: 300, y: 300)
        expect(swipe(from: origin, to: CGPoint(x: 240, y: 300)), .left, "left threshold")
        expect(swipe(from: origin, to: CGPoint(x: 360, y: 300)), .right, "right threshold")
        expect(swipe(from: origin, to: CGPoint(x: 300, y: 240)), .up, "up threshold")
        expect(swipe(from: origin, to: CGPoint(x: 300, y: 360)), .down, "down threshold")
        expect(swipe(from: origin, to: CGPoint(x: 241, y: 300)), nil, "short horizontal swipe")
        expect(swipe(from: origin, to: CGPoint(x: 300, y: 241)), nil, "short vertical swipe")
        expect(swipe(from: origin, to: CGPoint(x: 360, y: 360)), nil, "diagonal swipe")
        expect(swipe(from: origin, to: CGPoint(x: 375, y: 350)), .right, "1.5:1 horizontal dominance")
        expect(swipe(from: origin, to: CGPoint(x: 374, y: 350)), nil, "below dominance")
        expect(swipe(from: origin, to: CGPoint(x: 350, y: 375)), .down, "1.5:1 vertical dominance")
        expect(swipe(from: origin, to: CGPoint(x: 350, y: 374)), nil, "below vertical dominance")

        var cancelled = ThreeFingerSwipe()
        cancelled.begin(at: origin)
        cancelled.move(to: CGPoint(x: 200, y: 300))
        cancelled.cancel()
        expect(cancelled.end(), nil, "cancelled swipe")

        var returned = ThreeFingerSwipe()
        returned.begin(at: origin)
        returned.move(to: CGPoint(x: 200, y: 300))
        returned.move(to: CGPoint(x: 280, y: 300))
        expect(returned.end(), nil, "pulled back below threshold")
        expect(returned.end(), nil, "second lift is ignored")

        expect(ThreeFingerSwipe.Direction.left.action, .nextDesktop, "left swipe reveals right desktop")
        expect(ThreeFingerSwipe.Direction.right.action, .previousDesktop, "right swipe reveals left desktop")
        expect(ThreeFingerSwipe.Direction.up.action, .missionControl, "up swipe opens Mission Control")
        expect(ThreeFingerSwipe.Direction.down.action, .appWindows, "down swipe shows app windows")
        print("Three-finger swipe checks passed")
    }

    private static func swipe(from start: CGPoint, to end: CGPoint) -> ThreeFingerSwipe.Direction? {
        var gesture = ThreeFingerSwipe()
        gesture.begin(at: start)
        gesture.move(to: end)
        return gesture.end()
    }

    private static func expect<T: Equatable>(_ actual: T, _ expected: T, _ name: String) {
        precondition(actual == expected, "\(name): got \(actual), expected \(expected)")
    }
}

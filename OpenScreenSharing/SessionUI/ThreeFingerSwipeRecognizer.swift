#if os(iOS)
import UIKit
import UIKit.UIGestureRecognizerSubclass

/// Claims three direct contacts before movement, so two-finger scrolling cannot
/// prevent a later third finger from turning the sequence into a desktop gesture.
final class ThreeFingerSwipeRecognizer: UIGestureRecognizer {
    private var contacts: Set<UITouch> = []
    private var swipe = ThreeFingerSwipe()
    private var hasLiftedContact = false
    private var rejected = false
    private(set) var direction: ThreeFingerSwipe.Direction?
    private(set) var isCapturing = false
    private(set) var startLocation = CGPoint.zero
    var onCapture: (() -> Void)?
    var onReset: (() -> Void)?

    override init(target: Any?, action: Selector?) {
        super.init(target: target, action: action)
        allowedTouchTypes = [NSNumber(value: UITouch.TouchType.direct.rawValue)]
        delaysTouchesBegan = false
        delaysTouchesEnded = false
        cancelsTouchesInView = true
    }

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent) {
        contacts.formUnion(touches)
        if isCapturing {
            // A fourth contact, or replacing a lifted contact, invalidates this sequence.
            rejected = true
            direction = nil
            swipe.cancel()
            return
        }
        guard contacts.count <= 3 else {
            state = .failed
            return
        }
        guard contacts.count == 3, !isCapturing else { return }
        startLocation = center()
        swipe.begin(at: startLocation)
        state = .began
        guard state == .began else { return }
        isCapturing = true
        onCapture?()
    }

    override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent) {
        guard isCapturing, !hasLiftedContact, !rejected, contacts.count == 3, state == .began || state == .changed else { return }
        swipe.move(to: center())
        state = .changed
    }

    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent) {
        if isCapturing, state == .began || state == .changed {
            if !hasLiftedContact, !rejected {
                swipe.move(to: center())
                direction = swipe.end()
                hasLiftedContact = true
            }
            contacts.subtract(touches)
            // Keep competing recognizers disabled until every finger has lifted.
            if contacts.isEmpty { state = rejected ? .cancelled : .ended }
        } else {
            contacts.subtract(touches)
            if state == .possible { state = .failed }
        }
    }

    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent) {
        swipe.cancel()
        if state == .began || state == .changed {
            state = .cancelled
        } else if state == .possible {
            state = .failed
        }
        contacts.subtract(touches)
    }

    override func reset() {
        super.reset()
        contacts.removeAll()
        swipe.cancel()
        direction = nil
        isCapturing = false
        hasLiftedContact = false
        rejected = false
        onReset?()
    }

    private func center() -> CGPoint {
        guard let view, !contacts.isEmpty else { return .zero }
        let sum = contacts.reduce(CGPoint.zero) { result, touch in
            let point = touch.location(in: view)
            return CGPoint(x: result.x + point.x, y: result.y + point.y)
        }
        return CGPoint(x: sum.x / CGFloat(contacts.count), y: sum.y / CGFloat(contacts.count))
    }
}
#endif

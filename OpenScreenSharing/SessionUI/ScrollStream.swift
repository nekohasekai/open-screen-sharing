import CoreGraphics

struct ScrollStream {
    var usesPhases = false
    private var started = false
    private var remainder = CGPoint.zero

    init(usesPhases: Bool = false) {
        self.usesPhases = usesPhases
    }

    mutating func scroll(by delta: CGPoint, scale: CGFloat, on controller: SessionController) {
        if usesPhases {
            controller.scroll(byPixels: CGPoint(x: delta.x / scale, y: delta.y / scale), phase: started ? .changed : .began)
            started = true
            return
        }
        remainder.x += delta.x
        remainder.y += delta.y
        let sendX = remainder.x.rounded(.towardZero)
        let sendY = remainder.y.rounded(.towardZero)
        guard sendX != 0 || sendY != 0 else { return }
        remainder.x -= sendX
        remainder.y -= sendY
        controller.scroll(byPixels: CGPoint(x: sendX / scale, y: sendY / scale))
    }

    mutating func end(velocity: CGPoint, cancelled: Bool, scale: CGFloat, on controller: SessionController) {
        guard started else { return }
        started = false
        controller.scroll(byPixels: .zero, phase: cancelled ? .cancelled : .ended)
        if !cancelled {
            controller.startScrollMomentum(pixelsPerSecond: CGPoint(x: velocity.x / scale, y: velocity.y / scale))
        }
    }
}

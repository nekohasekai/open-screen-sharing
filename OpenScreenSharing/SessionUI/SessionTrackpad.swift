#if os(iOS)
import SwiftUI
import UIKit

struct SessionTrackpad: UIViewRepresentable {
    let controller: SessionController

    func makeUIView(context: Context) -> Surface {
        let surface = Surface()
        surface.isMultipleTouchEnabled = true
        surface.isAccessibilityElement = true
        surface.accessibilityIdentifier = "SessionTrackpad"
        surface.accessibilityLabel = UIImage(systemName: "rectangle.and.hand.point.up.left")?.accessibilityLabel
        surface.accessibilityTraits = .allowsDirectInteraction
        return surface
    }

    func updateUIView(_ surface: Surface, context: Context) {
        surface.controller = controller
        surface.bindInput()
    }

    final class Surface: UIView {
        weak var controller: SessionController?
        private weak var input: ScreenInput?

        override func layoutSubviews() {
            super.layoutSubviews()
            bindInput()
        }

        func bindInput() {
            let current = controller?.screen?.input
            guard input !== current else { return }
            input = current
            gestureRecognizers = nil
            input?.installGestures(on: self)
            accessibilityCustomActions = input?.accessibilityActions()
        }

        private func forward(_ touches: Set<UITouch>, _ action: (ScreenInput, Set<UITouch>) -> Void) {
            guard let input else { return }
            let fingers = touches.filter { $0.type == .direct || $0.type == .pencil }
            if !fingers.isEmpty { action(input, fingers) }
        }

        override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?) {
            forward(touches) { $0.touchesBegan($1, with: event, onTrackpad: true) }
        }

        override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent?) {
            forward(touches) { $0.touchesMoved($1, with: event) }
        }

        override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent?) {
            forward(touches) { $0.touchesEnded($1, cancelled: false) }
        }

        override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent?) {
            forward(touches) { $0.touchesEnded($1, cancelled: true) }
        }
    }
}
#endif

#if os(iOS) && DEBUG
import SwiftUI
import UIKit

struct DuoKeyboard: UIViewControllerRepresentable {
    static func keyAreaHeight(for width: CGFloat) -> CGFloat {
        let keyPitch = max(54, width / 10)
        return (4 * keyPitch).rounded()
    }

    // On 24C65 UIInputWindowControllerHostingItem.updateKeyboardHeightIfNeeded pins a
    // horizontal division's remote keyboard to 445 pt. UIKeyboardViewController can
    // instead lay out the system keys in its own bounds with a separate candidate view.
    static let availableType: UIViewController.Type? = {
        guard let type = NSClassFromString("UIKeyboardViewController") as? UIViewController.Type,
              type.instancesRespond(to: NSSelectorFromString("setTextInputView:")),
              type.instancesRespond(to: NSSelectorFromString("setResizable:")),
              type.instancesRespond(to: NSSelectorFromString("inputAssistantViewController")),
              let assistant = NSClassFromString("UISystemInputAssistantViewController") as? UIViewController.Type,
              assistant.instancesRespond(to: updateCandidates)
        else { return nil }
        return type
    }()

    // Switching to Pinyin can leave the English prediction controller installed
    // even when the input method has already generated candidates.
    private static let updateCandidates = NSSelectorFromString("automaticallySetCenterViewControllerBasedOnInputDelegate:")

    let keyboardType: UIViewController.Type
    let input: KeyInputProxy
    let composing: Bool

    func makeUIViewController(context: Context) -> Controller {
        let keyboard = keyboardType.init()
        keyboard.setValue(input, forKey: "textInputView")
        keyboard.setValue(true, forKey: "resizable")
        return Controller(keyboard: keyboard, input: input)
    }

    func updateUIViewController(_ controller: Controller, context: Context) {
        controller.setComposing(composing)
    }

    final class Controller: UIViewController {
        private let keyboard: UIViewController
        private let assistant: UIViewController
        private let input: KeyInputProxy
        private let attachment = Attachment()

        init(keyboard: UIViewController, input: KeyInputProxy) {
            self.keyboard = keyboard
            self.input = input
            assistant = keyboard.value(forKey: "inputAssistantViewController") as! UIViewController
            super.init(nibName: nil, bundle: nil)
        }

        required init?(coder: NSCoder) {
            fatalError()
        }

        override func viewDidLoad() {
            super.viewDidLoad()
            for child in [keyboard, assistant] {
                addChild(child)
                view.addSubview(child.view)
                child.didMove(toParent: self)
            }
            keyboard.view.backgroundColor = .clear
            keyboard.view.clipsToBounds = true
        }

        override func viewDidAppear(_ animated: Bool) {
            super.viewDidAppear(animated)
            attachment.owner = self
            attachment.isHidden = true
            let center = NotificationCenter.default
            center.addObserver(self, selector: #selector(checkAttachment), name: UIScene.didActivateNotification, object: view.window?.windowScene)
            center.addObserver(self, selector: #selector(checkAttachment), name: UIWindow.didBecomeKeyNotification, object: view.window)
            restoreKeyboard()
        }

        override func viewWillDisappear(_ animated: Bool) {
            attachment.owner = nil
            attachment.removeFromSuperview()
            NotificationCenter.default.removeObserver(self, name: UIScene.didActivateNotification, object: nil)
            NotificationCenter.default.removeObserver(self, name: UIWindow.didBecomeKeyNotification, object: nil)
            super.viewWillDisappear(animated)
        }

        // On 24C65 UIKeyboard._deactivateForBackgrounding leaves a snapshot and can
        // keep isActive true. Only activate (not activateIfNeeded) reattaches UIKeyboardImpl.
        private final class Attachment: UIView {
            weak var owner: Controller?

            override func didMoveToWindow() {
                super.didMoveToWindow()
                if window == nil { owner?.checkAttachment() }
            }
        }

        @objc private func checkAttachment() {
            DispatchQueue.main.async { [weak self] in self?.restoreKeyboard() }
        }

        private func restoreKeyboard() {
            guard attachment.owner != nil, attachment.window == nil,
                  let window = viewIfLoaded?.window, window.isKeyWindow, window.windowScene?.activationState == .foregroundActive,
                  input.window === window, input.isFirstResponder,
                  keyboard.responds(to: NSSelectorFromString("keyboard")),
                  let keys = keyboard.value(forKey: "keyboard") as? UIView,
                  let implementation = NSClassFromString("UIKeyboardImpl")
            else { return }
            var liveKeyboard: UIView? { keys.subviews.first { $0.isKind(of: implementation) } }
            let activate = NSSelectorFromString("activate")
            if liveKeyboard == nil, keys.responds(to: activate) {
                _ = keys.perform(activate)
            }
            guard let live = liveKeyboard else { return }
            if live.responds(to: NSSelectorFromString("delegate")), live.responds(to: NSSelectorFromString("setDelegate:")),
               (live.value(forKey: "delegate") as? UIResponder) !== input
            {
                live.setValue(input, forKey: "delegate")
            }
            live.addSubview(attachment)
        }

        override func viewDidLayoutSubviews() {
            super.viewDidLayoutSubviews()
            let height = KeyboardAccessoryBar.height
            let bottom = view.window?.safeAreaInsets.bottom ?? 0
            keyboard.view.frame = view.bounds.inset(by: UIEdgeInsets(top: height, left: 0, bottom: bottom, right: 0))
            assistant.view.frame = CGRect(x: 0, y: 4, width: view.bounds.width - 64, height: height - 8)
        }

        func setComposing(_ composing: Bool) {
            assistant.view.isHidden = !composing
            guard composing else { return }
            _ = assistant.perform(DuoKeyboard.updateCandidates, with: input)
        }
    }
}
#endif

#if os(iOS)
import GameController
import SwiftUI
import UIKit

enum SoftwareKeyboard {
    case standard, withCandidates
}

final class KeyInputProxy: UIView, UITextInput {
    private static let onScreenKeysHeight: CGFloat = 100

    // UIKit reports the Voice Command key (consumer usage 0xCF) as this press type, without a key; the key starts dictation
    // and a Globe tap shows the input switcher only while a key input delegate exists, and the Globe key's key code is its raw
    // usage (UIKitCore 9127.1.13, iPadOS 27.2 24B5110a, UUID 56EB6C8F-D489-378F-AABA-81975A6D213E,
    // _UIEventHIDPressTypeForKeyboardHIDEvent 0x184d59e50, -[UIDictationController handleHardwareKeyboardGesture] 0x185751be8,
    // -[_UIKeyboardStateManager handleKeyCommand:repeatOkay:beforePublicKeyCommands:] 0x1851fc5d0,
    // -[UIPhysicalKeyboardEvent _keyCode] 0x185678f60, -[UIApplication startDictation:] 0x185a0ba28). The emoji keyboard's
    // input mode reports "emoji" as its primary language.
    static let dictationPressType = 504
    static let globeKeyCodes: Set<Int> = [0x03, 0x29D]
    private static let startDictationAction = NSSelectorFromString("startDictation:")

    private enum SystemInput {
        case dictation, dictationEnding, globe
    }

    weak var controller: SessionController?
    weak var screen: RemoteScreenUIView?
    private let isSystemInput: Bool
    private var systemInput: SystemInput?
    private var systemInputEnd: DispatchWorkItem?
    private var acceptsFocus = false
    private var pendingTypedText: DispatchWorkItem?
    private var accessoryHost: UIHostingController<KeyboardAccessoryBar>?
    private(set) var portraitKeyboardSize = CGSize.zero

    var autocorrectionType: UITextAutocorrectionType = .no
    var autocapitalizationType: UITextAutocapitalizationType = .none
    var spellCheckingType: UITextSpellCheckingType = .no
    var smartQuotesType: UITextSmartQuotesType = .no
    var smartDashesType: UITextSmartDashesType = .no
    var smartInsertDeleteType: UITextSmartInsertDeleteType = .no
    var keyboardType: UIKeyboardType = .default

    @available(iOS 17, *)
    var inlinePredictionType: UITextInlinePredictionType {
        get { .no }
        set {}
    }

    @available(iOS 18, *)
    var writingToolsBehavior: UIWritingToolsBehavior {
        get { .none }
        set {}
    }


    init(systemInput: Bool = false) {
        isSystemInput = systemInput
        super.init(frame: CGRect(x: 0, y: 0, width: 1, height: 1))
        NotificationCenter.default.addObserver(self, selector: #selector(inputModeDidChange), name: UITextInputMode.currentInputModeDidChangeNotification, object: nil)
        if systemInput {
            inputAssistantItem.leadingBarButtonGroups = []
            inputAssistantItem.trailingBarButtonGroups = []
            return
        }
        isAccessibilityElement = true
        accessibilityLabel = String(localized: "Keyboard Input for Mac")
        accessibilityTraits = .allowsDirectInteraction
        NotificationCenter.default.addObserver(self, selector: #selector(keyboardWillChangeFrame(_:)), name: UIResponder.keyboardWillChangeFrameNotification, object: nil)
        NotificationCenter.default.addObserver(self, selector: #selector(hardwareKeyboardDidDisconnect), name: .GCKeyboardDidDisconnect, object: nil)
    }

    func beginSystemInput() -> Bool {
        acceptsFocus = true
        if !becomeFirstResponder() { acceptsFocus = false }
        return isFirstResponder
    }

    func startDictation() {
        guard isSystemInput, isFirstResponder else { return }
        systemInput = .dictation
        UIApplication.shared.perform(Self.startDictationAction, with: nil)
    }

    func awaitGlobe() {
        guard isSystemInput, isFirstResponder else { return }
        systemInput = .globe
    }

    @objc private func inputModeDidChange() {
        guard isFirstResponder else { return }
        if case .globe = systemInput, textInputMode?.primaryLanguage != "emoji" {
            screen?.endSystemInput()
        } else if !isSystemInput, controller?.softwareKeyboard != nil {
            controller?.softwareKeyboard = keyboardLayout
        }
    }

    private var keyboardLayout: SoftwareKeyboard {
        // On Duo (24C65) the keyboard guide and frame notifications both end at the fold.
        // Switching between English and Pinyin changes only the input mode, not that frame.
        let language = textInputMode?.primaryLanguage?.split(separator: "-").first
        return language == "en" ? .standard : .withCandidates
    }

    private func endSystemInputSoon() {
        systemInputEnd?.cancel()
        let end = DispatchWorkItem { [weak self] in self?.screen?.endSystemInput() }
        systemInputEnd = end
        DispatchQueue.main.asyncAfter(deadline: .now() + 1, execute: end)
    }

    func dictationRecordingDidEnd() {
        systemInput = .dictationEnding
        endSystemInputSoon()
    }

    func dictationRecognitionFailed() {
        systemInput = .dictationEnding
        endSystemInputSoon()
    }

    override func gestureRecognizerShouldBegin(_ gestureRecognizer: UIGestureRecognizer) -> Bool {
        if !isSystemInput, gestureRecognizer.allowedPressTypes.contains(NSNumber(value: Self.dictationPressType)) {
            return false
        }
        return super.gestureRecognizerShouldBegin(gestureRecognizer)
    }

    @objc private func keyboardWillChangeFrame(_ notification: Notification) {
        guard isFirstResponder, let controller, let window, let screen = window.windowScene?.screen,
              let frame = notification.userInfo?[UIResponder.keyboardFrameEndUserInfoKey] as? CGRect
        else { return }
        let barHeight = accessoryHost?.view.bounds.height ?? 0
        let isUp = frame.intersection(screen.bounds).height > barHeight + Self.onScreenKeysHeight
        if isUp, controller.softwareKeyboard == nil {
            controller.setUsesHardwareKeyboard(false)
            updateKeyboardType()
        }
        controller.softwareKeyboard = isUp ? keyboardLayout : nil
        let localFrame = window.convert(frame, from: screen.coordinateSpace)
        let dockedHeight = isUp && localFrame.maxY >= window.bounds.maxY ? localFrame.intersection(window.bounds).height : 0
        if dockedHeight > 0, controller.hasInputArea, controller.sessionGeometry.division == nil {
            portraitKeyboardSize = CGSize(width: window.bounds.width, height: dockedHeight)
        }
        controller.softwareKeyboardHeight = dockedHeight
    }

    @objc private func hardwareKeyboardDidDisconnect() {
        controller?.setUsesHardwareKeyboard(false)
        updateKeyboardType()
    }

    private func updateKeyboardType() {
        let type: UIKeyboardType = !isSystemInput && controller?.usesHardwareKeyboard == true ? .asciiCapable : .default
        guard type != keyboardType else { return }
        keyboardType = type
        if isFirstResponder { reloadInputViews() }
    }

    required init?(coder: NSCoder) {
        fatalError()
    }

    override var canBecomeFirstResponder: Bool { !isSystemInput || acceptsFocus }

    override var editingInteractionConfiguration: UIEditingInteractionConfiguration { .none }

    #if DEBUG
    private lazy var emptyInputView = UIView(frame: .zero)

    var embeddedKeyboardType: UIViewController.Type? {
        !isSystemInput && DeviceModel.isDuo && GCKeyboard.coalesced == nil ? DuoKeyboard.availableType : nil
    }

    override var inputView: UIView? {
        screen?.hasInputArea == true && embeddedKeyboardType != nil ? emptyInputView : nil
    }
    #endif

    override var inputAccessoryView: UIView? {
        guard !isSystemInput, !KeyboardAccessoryBar.showsInSession, screen?.hasInputArea != true, let controller else { return nil }
        if let accessoryHost { return accessoryHost.view }
        let host = UIHostingController(rootView: KeyboardAccessoryBar(controller: controller))
        if #available(iOS 16, *) {
            host.sizingOptions = .intrinsicContentSize
        }
        host.view.backgroundColor = .clear
        host.view.autoresizingMask = [.flexibleHeight]
        host.view.translatesAutoresizingMaskIntoConstraints = true
        host.view.frame = CGRect(x: 0, y: 0, width: 320, height: KeyboardAccessoryBar.height)
        accessoryHost = host
        return host.view
    }


    private var composition = TypedComposition() {
        didSet {
            #if DEBUG
            if !isSystemInput, (oldValue.markedRange == nil) != (composition.markedRange == nil) {
                controller?.isComposing = composition.markedRange != nil
            }
            #endif
        }
    }

    weak var inputDelegate: UITextInputDelegate?
    var markedTextStyle: [NSAttributedString.Key: Any]?

    var tokenizer: UITextInputTokenizer {
        UITextInputStringTokenizer(textInput: self)
    }

    var hasText: Bool { true }

    func insertText(_ text: String) {
        let range = composition.markedRange ?? composition.selection
        composition.replaceCharacters(in: range, with: text)
        composition.markedRange = nil
        composition.selection = NSRange(location: range.location + (text as NSString).length, length: 0)
        compositionDidChange()
    }

    func deleteBackward() {
        var deleted = composition.selection
        if deleted.length == 0 {
            guard deleted.location > 0 else {
                if composition.markedRange == nil, controller?.replaceText(deleting: composition.typed.count + 1, with: composition.typed) != true {
                    composition.dropTyped()
                }
                return
            }
            deleted = (composition.text as NSString).rangeOfComposedCharacterSequence(at: deleted.location - 1)
        }
        if let marked = composition.markedRange {
            deleted = NSIntersectionRange(deleted, marked)
            guard deleted.length > 0 else { return }
            composition.markedRange = marked.length > deleted.length ? NSRange(location: marked.location, length: marked.length - deleted.length) : nil
        }
        composition.replaceCharacters(in: deleted, with: "")
        composition.selection = NSRange(location: deleted.location, length: 0)
        compositionDidChange()
    }

    func setMarkedText(_ markedText: String?, selectedRange: NSRange) {
        let text = markedText ?? ""
        let range = composition.markedRange ?? composition.selection
        let length = (text as NSString).length
        composition.replaceCharacters(in: range, with: text)
        composition.markedRange = length > 0 ? NSRange(location: range.location, length: length) : nil
        let location = min(max(selectedRange.location, 0), length)
        composition.selection = NSRange(location: range.location + location, length: min(max(selectedRange.length, 0), length - location))
        compositionDidChange()
    }

    func unmarkText() {
        guard composition.markedRange != nil else { return }
        composition.markedRange = nil
        compositionDidChange()
    }

    func replace(_ range: UITextRange, withText text: String) {
        guard let range = nsRange(range) else { return }
        if composition.markedRange == nil, composition.selection == NSRange(location: NSMaxRange(range), length: 0),
           composition.substring(with: range) == " ", text == "." || text == "。" {
            return
        }
        let length = (text as NSString).length
        composition.replaceCharacters(in: range, with: text)
        composition.markedRange = nil
        if NSMaxRange(range) <= composition.selection.location {
            composition.selection.location += length - range.length
        } else if range.location < NSMaxRange(composition.selection) {
            composition.selection = NSRange(location: range.location + length, length: 0)
        }
        compositionDidChange()
    }

    private func compositionDidChange() {
        if case .dictationEnding = systemInput {
            endSystemInputSoon()
        }
        guard isSystemInput else {
            sendTypedText()
            return
        }
        pendingTypedText?.cancel()
        let send = DispatchWorkItem { [weak self] in self?.sendTypedText() }
        pendingTypedText = send
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.1, execute: send)
    }

    private func sendTypedText() {
        pendingTypedText = nil
        if let edit = composition.takeEdit(), controller?.replaceText(deleting: edit.deleting, with: edit.inserting) != true {
            composition.dropTyped()
        }
    }

    func forgetTypedText() {
        guard !composition.typed.isEmpty else { return }
        guard composition.markedRange == nil else {
            composition.dropTyped()
            return
        }
        inputDelegate?.selectionWillChange(self)
        inputDelegate?.textWillChange(self)
        composition.dropTyped()
        inputDelegate?.textDidChange(self)
        inputDelegate?.selectionDidChange(self)
    }

    func text(in range: UITextRange) -> String? {
        nsRange(range).map { composition.substring(with: $0) }
    }

    var markedTextRange: UITextRange? {
        composition.markedRange.map(ComposingTextRange.init)
    }

    var selectedTextRange: UITextRange? {
        get { ComposingTextRange(composition.selection) }
        set { if let range = newValue.flatMap(nsRange) { composition.selection = range } }
    }

    var beginningOfDocument: UITextPosition { ComposingTextPosition(0) }

    var endOfDocument: UITextPosition { ComposingTextPosition(composition.length) }

    func textRange(from fromPosition: UITextPosition, to toPosition: UITextPosition) -> UITextRange? {
        guard let from = fromPosition as? ComposingTextPosition, let to = toPosition as? ComposingTextPosition else { return nil }
        return ComposingTextRange(NSRange(location: min(from.offset, to.offset), length: abs(to.offset - from.offset)))
    }

    func position(from position: UITextPosition, offset: Int) -> UITextPosition? {
        guard let position = position as? ComposingTextPosition else { return nil }
        let offset = position.offset + offset
        return (0...composition.length).contains(offset) ? ComposingTextPosition(offset) : nil
    }

    func position(from position: UITextPosition, in direction: UITextLayoutDirection, offset: Int) -> UITextPosition? {
        switch direction {
        case .left, .up: self.position(from: position, offset: -offset)
        default: self.position(from: position, offset: offset)
        }
    }

    func compare(_ position: UITextPosition, to other: UITextPosition) -> ComparisonResult {
        let offset = offset(from: other, to: position)
        return offset < 0 ? .orderedAscending : offset > 0 ? .orderedDescending : .orderedSame
    }

    func offset(from: UITextPosition, to toPosition: UITextPosition) -> Int {
        guard let from = from as? ComposingTextPosition, let to = toPosition as? ComposingTextPosition else { return 0 }
        return to.offset - from.offset
    }

    func position(within range: UITextRange, farthestIn direction: UITextLayoutDirection) -> UITextPosition? {
        switch direction {
        case .left, .up: range.start
        default: range.end
        }
    }

    func characterRange(byExtending position: UITextPosition, in direction: UITextLayoutDirection) -> UITextRange? {
        switch direction {
        case .left, .up: textRange(from: beginningOfDocument, to: position)
        default: textRange(from: position, to: endOfDocument)
        }
    }

    func baseWritingDirection(for position: UITextPosition, in direction: UITextStorageDirection) -> NSWritingDirection {
        .natural
    }

    func setBaseWritingDirection(_ writingDirection: NSWritingDirection, for range: UITextRange) {}


    func firstRect(for range: UITextRange) -> CGRect {
        caretRect
    }

    func caretRect(for position: UITextPosition) -> CGRect {
        caretRect
    }

    func selectionRects(for range: UITextRange) -> [UITextSelectionRect] {
        []
    }

    func closestPosition(to point: CGPoint) -> UITextPosition? {
        endOfDocument
    }

    func closestPosition(to point: CGPoint, within range: UITextRange) -> UITextPosition? {
        range.end
    }

    func characterRange(at point: CGPoint) -> UITextRange? {
        nil
    }

    private var caretRect: CGRect {
        guard let screen, controller != nil else { return .zero }
        let point = screen.convert(screen.viewPoint(for: screen.textInputPosition), to: self)
        let height = UIFont.preferredFont(forTextStyle: .body).lineHeight
        return CGRect(x: point.x, y: point.y - height / 2, width: 2, height: height)
    }

    private func nsRange(_ range: UITextRange) -> NSRange? {
        guard let range = range as? ComposingTextRange else { return nil }
        return composition.clamped(range.range)
    }

    override func pressesBegan(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        let unhandled = screen?.handlePresses(presses, phase: .began) ?? presses
        updateKeyboardType()
        if !unhandled.isEmpty {
            super.pressesBegan(unhandled, with: event)
        }
    }

    override func pressesEnded(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        let unhandled = screen?.handlePresses(presses, phase: .ended) ?? presses
        if !unhandled.isEmpty {
            super.pressesEnded(unhandled, with: event)
        }
    }

    override func pressesCancelled(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        let unhandled = screen?.handlePresses(presses, phase: .cancelled) ?? presses
        if !unhandled.isEmpty {
            super.pressesCancelled(unhandled, with: event)
        }
    }


    override func becomeFirstResponder() -> Bool {
        updateKeyboardType()
        let became = super.becomeFirstResponder()
        if became, !isSystemInput {
            controller?.isKeyboardVisible = true
        }
        return became
    }

    override func resignFirstResponder() -> Bool {
        if let pendingTypedText {
            pendingTypedText.cancel()
            sendTypedText()
        }
        let resigned = super.resignFirstResponder()
        if resigned {
            acceptsFocus = false
            composition.dropTyped()
            if isSystemInput {
                systemInput = nil
                systemInputEnd?.cancel()
                systemInputEnd = nil
            } else {
                controller?.softwareKeyboard = nil
                controller?.softwareKeyboardHeight = 0
                controller?.isKeyboardVisible = false
            }
        }
        return resigned
    }

    override func canPerformAction(_ action: Selector, withSender sender: Any?) -> Bool {
        screen?.canPerformAction(action, withSender: sender) ?? false
    }

    override func paste(_ sender: Any?) {
        controller?.pasteFromDevice()
    }

    override func target(forAction action: Selector, withSender sender: Any?) -> Any? {
        if action == #selector(paste(_:)) {
            return canPerformAction(action, withSender: sender) ? self : nil
        }
        return controller?.isControlling == true && action != RemoteScreenUIView.mainMenuShortcut ? nil : super.target(forAction: action, withSender: sender)
    }
}

private final class ComposingTextPosition: UITextPosition {
    let offset: Int

    init(_ offset: Int) {
        self.offset = offset
    }
}

private final class ComposingTextRange: UITextRange {
    let range: NSRange

    init(_ range: NSRange) {
        self.range = range
    }

    override var start: UITextPosition { ComposingTextPosition(range.location) }
    override var end: UITextPosition { ComposingTextPosition(NSMaxRange(range)) }
    override var isEmpty: Bool { range.length == 0 }
}
#endif

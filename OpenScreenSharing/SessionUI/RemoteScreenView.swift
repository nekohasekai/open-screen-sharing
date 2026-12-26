#if os(iOS)
import SwiftUI
import UIKit

struct RemoteScreenView: UIViewRepresentable {
    let controller: SessionController
    let hasInputArea: Bool
    let matchesWindow: Bool
    let followsDeviceOrientation: Bool
    let preferredOrientation: UIInterfaceOrientationMask?
    let fillsScreen: Bool
    let mode: SessionMode

    init(controller: SessionController) {
        self.controller = controller
        hasInputArea = controller.hasInputArea
        matchesWindow = controller.wantsVirtualDisplay
        followsDeviceOrientation = AppSettings.shared.followsDeviceOrientation
        preferredOrientation = controller.preferredOrientation
        fillsScreen = AppSettings.shared.pictureFillsScreen
        mode = controller.mode
    }

    func makeUIView(context: Context) -> RemoteScreenUIView {
        RemoteScreenUIView(controller: controller)
    }

    func updateUIView(_ view: RemoteScreenUIView, context: Context) {
        view.hasInputArea = hasInputArea
        view.windowTracker.configure(
            matchesWindow: matchesWindow, followsDeviceOrientation: followsDeviceOrientation, preferredOrientation: preferredOrientation)
        view.windowTracker.setFillsScreen(fillsScreen)
        view.accessibilityValue = String(localized: mode == .control ? "Controlling" : "Observing")
    }
}

// UIHostingController takes its interface orientation lock preference from its last child view controller
// (SwiftUI's override of childViewControllerForInterfaceOrientationLock).
@available(iOS 26, *)
struct SessionOrientationLock: UIViewControllerRepresentable {
    func makeUIViewController(context: Context) -> Controller {
        Controller()
    }

    func updateUIViewController(_ controller: Controller, context: Context) {}

    final class Controller: UIViewController {
        private var isTransitioning = false

        override var prefersInterfaceOrientationLocked: Bool {
            !isTransitioning && SessionOrientation.prefersLock(in: viewIfLoaded?.window?.windowScene)
        }

        override func viewDidAppear(_ animated: Bool) {
            super.viewDidAppear(animated)
            setNeedsUpdateOfPrefersInterfaceOrientationLocked()
        }

        override func viewWillTransition(to size: CGSize, with coordinator: UIViewControllerTransitionCoordinator) {
            super.viewWillTransition(to: size, with: coordinator)
            isTransitioning = coordinator.animate(alongsideTransition: nil) { [weak self] _ in
                self?.isTransitioning = false
                self?.setNeedsUpdateOfPrefersInterfaceOrientationLocked()
            }
        }
    }
}

final class RemoteScreenUIView: UIView, RemoteScreen {
    override class var layerClass: AnyClass { CAMetalLayer.self }

    private unowned let controller: SessionController
    private var presenter: ScreenPresenter!
    let keyInput = KeyInputProxy()
    let pressIndicator = PressIndicatorView()
    private let loupe = PointerLoupeView()
    private let systemInput = KeyInputProxy(systemInput: true)
    private var systemInputReturnsToKeyboard = false
    private var dictationPress: UIPress?
    private(set) var input: ScreenInput!
    private(set) var windowTracker: ScreenWindowTracker!

    private var viewportState = ScreenViewport.State()
    private var keyboardTop: CGFloat?
    var lastNativeTap: CGPoint?
    fileprivate(set) var hasInputArea = false {
        didSet {
            if oldValue != hasInputArea, keyInput.isFirstResponder {
                keyInput.reloadInputViews()
            }
        }
    }

    private var metalLayer: CAMetalLayer { layer as! CAMetalLayer }

    init(controller: SessionController) {
        self.controller = controller
        super.init(frame: .zero)
        backgroundColor = .black
        isMultipleTouchEnabled = true
        presenter = ScreenPresenter(screen: self, controller: controller, layer: metalLayer)
        controller.screen = self
        for proxy in [keyInput, systemInput] {
            proxy.controller = controller
            proxy.screen = self
            addSubview(proxy)
        }
        if #available(iOS 17, *) {
            keyboardLayoutGuide.usesBottomSafeArea = false
        }
        let keyboardTracker = UIView()
        keyboardTracker.isHidden = true
        keyboardTracker.translatesAutoresizingMaskIntoConstraints = false
        addSubview(keyboardTracker)
        NSLayoutConstraint.activate([
            keyboardTracker.leadingAnchor.constraint(equalTo: leadingAnchor),
            keyboardTracker.widthAnchor.constraint(equalToConstant: 1),
            keyboardTracker.heightAnchor.constraint(equalToConstant: 1),
            keyboardTracker.bottomAnchor.constraint(equalTo: keyboardLayoutGuide.topAnchor),
        ])
        addSubview(pressIndicator)
        addSubview(loupe)
        isAccessibilityElement = true
        accessibilityLabel = String(localized: "Screen of \(controller.title)")
        accessibilityTraits = .allowsDirectInteraction
        input = ScreenInput(view: self, controller: controller)
        windowTracker = ScreenWindowTracker(view: self) { [weak self] area, scale in
            self?.controller.displayAreaDidChange(area, scale: scale)
        }
        accessibilityCustomActions = input.accessibilityActions()
        NotificationCenter.default.addObserver(self, selector: #selector(sceneWillDeactivate(_:)), name: UIScene.willDeactivateNotification, object: nil)
    }

    required init?(coder: NSCoder) {
        fatalError()
    }

    override func didMoveToWindow() {
        super.didMoveToWindow()
        if let window {
            window.windowScene?.title = controller.title
            if #available(iOS 16, *) {
                controller.displaySupportsHDR = (window.windowScene?.screen.potentialEDRHeadroom ?? 1) > 1
            }
            presenter.start(CADisplayLink.init(target:selector:))
            presenter.setRefreshRate(window.windowScene?.screen.maximumFramesPerSecond ?? 0)
            DispatchQueue.main.async { [weak self] in
                self?.takeKeyFocus()
            }
        } else {
            presenter.stop()
            controller.releaseAllKeys()
        }
        windowTracker.windowDidChange()
        input.windowDidChange()
    }

    override func layoutSubviews() {
        super.layoutSubviews()
        let scale = window?.screen.scale ?? traitCollection.displayScale
        contentScaleFactor = scale
        metalLayer.contentsScale = scale
        metalLayer.drawableSize = CGSize(width: bounds.width * scale, height: bounds.height * scale)
        presenter.setRefreshRate(window?.windowScene?.screen.maximumFramesPerSecond ?? 0)
        windowTracker.geometryDidChange()
        if controller.scaleMode == .actualSize {
            applyScale(.actualSize)
        }
        viewport.clampCenter()
        let top = coveredKeyboardTop
        if top != keyboardTop {
            keyboardTop = top
            viewportState.lift = 0
            liftAboveKeyboard()
        }
        setNeedsRender()
    }

    override func safeAreaInsetsDidChange() {
        super.safeAreaInsetsDidChange()
        windowTracker.geometryDidChange()
        setNeedsRender()
    }


    var isOccluded: Bool {
        controller.sceneInBackground
    }

    func drawnCursor(_ shape: CursorShape?, visible: Bool, scale: CGFloat) -> (shape: CursorShape, shownBySystem: Bool)? {
        let shownBySystem = input.showsCursorAsPointer(shape, visible: visible, scale: scale)
        guard let cursor = input.localPointer(for: shape, scale: scale) ?? shape else { return nil }
        return (cursor, shownBySystem)
    }

    func cursorDidRender(in rect: CGRect?) {
        pressIndicator.center = rect.map { CGPoint(x: $0.midX, y: $0.midY) } ?? viewPoint(for: controller.pointerPosition)
    }

    func loupe(for icon: CGRect?) -> LoupeSpot? {
        guard windowTracker.fillsScreen, let icon, bounds.intersects(icon),
            let spot = windowTracker.obstructions.loupe(for: icon, in: bounds)
        else {
            loupe.isHidden = true
            return nil
        }
        let aligned = spot.pixelAligned(scale: contentScaleFactor)
        loupe.show(content: aligned.frame)
        return aligned
    }

    func backgroundStateDidChange() {
        if controller.sceneInBackground {
            presenter.pause()
        } else {
            setNeedsRender()
        }
    }

    func setNeedsRender() {
        controller.letterbox = measureLetterbox()
        var obstructions = windowTracker.obstructions
        obstructions.areaHeight = bounds.height
        if controller.screenObstructions != obstructions {
            controller.screenObstructions = obstructions
        }
        controller.debugInfoInset =
            windowTracker.fillsScreen
            ? windowTracker.obstructions.topCornerInset(left: effectiveUserInterfaceLayoutDirection == .rightToLeft, in: bounds) : nil
        presenter.setNeedsRender()
    }

    private func measureLetterbox() -> Letterbox? {
        guard window != nil, controller.imageSize.width > 0, controller.imageSize.height > 0 else { return nil }
        let picture = imageRect
        let column: CGRect
        let row: UIEdgeInsets
        if #available(iOS 26, *) {
            column = bounds.inset(by: edgeInsets(for: .safeArea(cornerAdaptation: .vertical)))
            row = edgeInsets(for: .safeArea(cornerAdaptation: .horizontal))
        } else {
            column = bounds.inset(by: safeAreaInsets)
            row = safeAreaInsets
        }
        let side = max(column.minX - bounds.minX, bounds.maxX - column.maxX)
        let cornerSide = max(row.left, row.right)
        let bottom = min(column.maxY, keyboardTop ?? column.maxY)
        return Letterbox(
            left: CGRect(x: column.minX, y: column.minY, width: max(0, picture.minX - column.minX), height: max(0, bottom - column.minY)),
            top: CGRect(x: side, y: column.minY, width: max(0, bounds.width - 2 * side), height: max(0, picture.minY - column.minY)),
            topBetweenCorners: CGRect(
                x: cornerSide, y: row.top, width: max(0, bounds.width - 2 * cornerSide), height: max(0, picture.minY - row.top))
        )
    }

    func imageSizeDidChange() {
        lastNativeTap = nil
        if controller.scaleMode == .actualSize {
            applyScale(.actualSize)
        } else if controller.scaleMode == .fit {
            viewport.fit()
        }
        viewport.clampCenter()
        liftAboveKeyboard()
        setNeedsRender()
    }


    private var viewport: ScreenViewport {
        get {
            ScreenViewport(
                state: viewportState, imageSize: controller.imageSize, bounds: bounds, fitArea: fitArea, pixelScale: contentScaleFactor)
        }
        set { viewportState = newValue.state }
    }

    private var fitArea: CGRect {
        windowTracker.screenArea ?? bounds
    }

    private var coveredKeyboardTop: CGFloat? {
        guard keyInput.isFirstResponder, !hasInputArea else { return nil }
        var top = keyboardLayoutGuide.layoutFrame.minY
        if KeyboardAccessoryBar.showsInSession {
            top = min(top, safeAreaLayoutGuide.layoutFrame.maxY) - KeyboardAccessoryBar.height
        }
        let area = fitArea
        return top > area.minY && top < area.maxY ? top : nil
    }

    var textInputPosition: CGPoint {
        lastNativeTap ?? controller.pointerPosition
    }

    private func liftAboveKeyboard() {
        guard let keyboardTop else {
            viewportState.lift = 0
            return
        }
        let margin: CGFloat = 48
        let rect = imageRect
        let inputY = rect.minY + textInputPosition.y * displayScale
        let highest = max(0, rect.maxY + viewportState.lift - keyboardTop)
        var lift = viewportState.lift
        if inputY > keyboardTop - margin {
            lift += inputY - (keyboardTop - margin)
        } else if inputY < fitArea.minY + margin {
            lift += inputY - (fitArea.minY + margin)
        }
        viewportState.lift = min(max(lift, 0), highest)
    }

    var zoom: CGFloat {
        viewportState.zoom
    }

    var displayScale: CGFloat {
        viewport.displayScale
    }

    var imageRect: CGRect {
        viewport.imageRect
    }

    func imagePoint(for viewPoint: CGPoint) -> CGPoint {
        viewport.imagePoint(for: viewPoint)
    }

    func viewPoint(for imagePoint: CGPoint) -> CGPoint {
        viewport.viewPoint(for: imagePoint)
    }

    func applyScale(_ scale: ScaleMode) {
        switch scale {
        case .fit: viewport.fit()
        case .actualSize: viewport.zoomToActualSize(keeping: controller.pointerPosition)
        case .custom: break
        }
        controller.scaleMode = scale
        liftAboveKeyboard()
        setNeedsRender()
    }

    func toggleZoom(at viewPoint: CGPoint) {
        if controller.scaleMode != .fit {
            applyScale(.fit)
        } else {
            viewport.zoomIn(at: viewPoint)
            zoomDidChange()
        }
    }

    func setZoom(_ zoom: CGFloat, keeping imageAnchor: CGPoint, at viewAnchor: CGPoint) {
        viewport.setZoom(zoom, keeping: imageAnchor, at: viewAnchor)
        zoomDidChange()
    }

    private func zoomDidChange() {
        controller.scaleMode = viewport.scaleMode
        liftAboveKeyboard()
        setNeedsRender()
    }

    func keepPointerVisible() {
        let lift = viewportState.lift
        let revealed = viewport.reveal(controller.pointerPosition)
        if keyboardTop != nil { liftAboveKeyboard() }
        if revealed || lift != viewportState.lift {
            setNeedsRender()
        }
    }

    func panViewport(by delta: CGPoint) {
        viewport.pan(by: delta)
        setNeedsRender()
    }

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?) {
        input.touchesBegan(touches, with: event)
    }

    override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent?) {
        input.touchesMoved(touches, with: event)
    }

    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent?) {
        input.touchesEnded(touches, cancelled: false)
    }

    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent?) {
        input.touchesEnded(touches, cancelled: true)
    }

    override func accessibilityPerformMagicTap() -> Bool {
        controller.toggleKeyboard()
        return true
    }


    override var canBecomeFirstResponder: Bool { true }

    override var editingInteractionConfiguration: UIEditingInteractionConfiguration { .none }

    func takeKeyFocus() {
        guard window != nil, !isFirstResponder, !keyInput.isFirstResponder else { return }
        if systemInput.isFirstResponder {
            endSystemInput()
        } else {
            becomeFirstResponder()
        }
    }

    func setKeyboardVisible(_ visible: Bool) {
        guard window != nil else { return }
        if visible {
            guard !keyInput.isFirstResponder, !keyInput.becomeFirstResponder() else { return }
            DispatchQueue.main.async { [weak self] in
                guard let self, self.window != nil, !self.keyInput.isFirstResponder else { return }
                self.keyInput.becomeFirstResponder()
            }
        } else if keyInput.isFirstResponder, !becomeFirstResponder() {
            keyInput.resignFirstResponder()
        }
    }

    func forgetTypedText() {
        keyInput.forgetTypedText()
        systemInput.forgetTypedText()
    }

    private func beginSystemInput() -> Bool {
        guard window != nil, !systemInput.isFirstResponder else { return false }
        systemInputReturnsToKeyboard = keyInput.isFirstResponder
        systemInput.frame = CGRect(origin: viewPoint(for: textInputPosition), size: CGSize(width: 1, height: 1))
        return systemInput.beginSystemInput()
    }

    func endSystemInput() {
        guard systemInput.isFirstResponder else { return }
        let returned = systemInputReturnsToKeyboard ? keyInput.becomeFirstResponder() : becomeFirstResponder()
        if !returned {
            systemInput.resignFirstResponder()
        }
    }

    override func resignFirstResponder() -> Bool {
        let resigned = super.resignFirstResponder()
        if resigned, !keyInput.isFirstResponder, !systemInput.isFirstResponder {
            controller.releaseAllKeys()
        }
        return resigned
    }

    @objc private func sceneWillDeactivate(_ notification: Notification) {
        guard let scene = notification.object as? UIScene, scene === window?.windowScene else { return }
        controller.releaseAllKeys()
    }

    // UIKit performs main menu key commands through this action, which then sends each command's own action.
    static let mainMenuShortcut = NSSelectorFromString("_performMainMenuShortcutKeyCommand:")

    override var keyCommands: [UIKeyCommand]? { KeyShortcuts.shared.passthroughKeyCommands(includingAssigned: false) }

    override func pressesBegan(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        let unhandled = handlePresses(presses, phase: .began)
        if !unhandled.isEmpty {
            super.pressesBegan(unhandled, with: event)
        }
    }

    override func pressesEnded(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        let unhandled = handlePresses(presses, phase: .ended)
        if !unhandled.isEmpty {
            super.pressesEnded(unhandled, with: event)
        }
    }

    override func pressesCancelled(_ presses: Set<UIPress>, with event: UIPressesEvent?) {
        let unhandled = handlePresses(presses, phase: .cancelled)
        if !unhandled.isEmpty {
            super.pressesCancelled(unhandled, with: event)
        }
    }

    func handlePresses(_ presses: Set<UIPress>, phase: UIPress.Phase) -> Set<UIPress> {
        let down = phase == .began
        return presses.filter { press in
            if let dictationPress, press == dictationPress {
                guard !down else { return false }
                self.dictationPress = nil
                if phase == .ended {
                    DispatchQueue.main.async { self.systemInput.startDictation() }
                }
                return false
            }
            let isGlobe = press.key.map { KeyInputProxy.globeKeyCodes.contains($0.keyCode.rawValue) } ?? false
            if down, controller.isControlling, !systemInput.isFirstResponder {
                if press.type.rawValue == KeyInputProxy.dictationPressType {
                    if beginSystemInput() { dictationPress = press }
                    return false
                }
                if isGlobe {
                    if beginSystemInput() { systemInput.awaitGlobe() }
                    return false
                }
            }
            guard let key = press.key else { return true }
            if down, systemInput.isFirstResponder, !isGlobe, ModifierKey(keysym: Keysym.special(for: key.keyCode) ?? 0) == nil,
                key.keyCode != .keyboardCapsLock
            {
                endSystemInput()
            }
            return !controller.handlePress(key, down: down)
        }
    }

    override func canPerformAction(_ action: Selector, withSender sender: Any?) -> Bool {
        guard action == #selector(paste(_:)) else { return false }
        let pasteboard = UIPasteboard.general
        return (controller.canPasteText && pasteboard.hasStrings) || (controller.canPasteImages && pasteboard.hasImages)
    }

    override func paste(_ sender: Any?) {
        controller.pasteFromDevice()
    }

    override func target(forAction action: Selector, withSender sender: Any?) -> Any? {
        if action == #selector(paste(_:)) {
            return canPerformAction(action, withSender: sender) ? self : nil
        }
        return controller.isControlling && action != Self.mainMenuShortcut ? nil : super.target(forAction: action, withSender: sender)
    }
}
#endif

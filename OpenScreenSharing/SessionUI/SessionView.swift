import Perception
import SwiftUI

struct SessionView: View {
    #if os(macOS)
    @SwiftUI.Bindable private var controller: SessionController
    #else
    @Perception.Bindable private var controller: SessionController
    #endif
    private let settings = AppSettings.shared
    private let hasOwnWindow: Bool
    private let isSelectedTab: Bool?
    private let onClose: () -> Void
    @ScaledMetric(relativeTo: .body) private var toolbarItemWidth = ToolbarLayout.itemSize

    private var dock: ToolbarDock? {
        controller.pictureMatchesWindow || isSelectedTab != nil
            ? nil : ToolbarDock(letterbox: controller.letterbox, itemWidth: toolbarItemWidth)
    }
    #if os(iOS)
    @Environment(\.scenePhase) private var scenePhase
    @State private var tabBarWidth: CGFloat = 0
    @State private var toolbarArea = CGSize.zero

    private var isActive: Bool { isSelectedTab != false }

    private var closesToolbar: Bool { controller.isFullScreen || !hasOwnWindow }

    private var showsInputToolbar: Bool {
        guard controller.hasInputArea, isSelectedTab == nil else { return false }
        if controller.sessionGeometry.horizontalFold == nil { return true }
        #if DEBUG
        if controller.screen?.keyInput.embeddedKeyboardType != nil { return true }
        #endif
        return controller.softwareKeyboard == nil
    }

    private var isToolbarDocked: Bool { showsInputToolbar || dock != nil || isSelectedTab != nil }

    private var toolbarSlots: Int {
        if isSelectedTab != nil {
            return ToolbarLayout.tabBarSlots(width: tabBarWidth, itemWidth: toolbarItemWidth)
        }
        if showsInputToolbar {
            return ToolbarLayout.accessorySlots(width: controller.sessionGeometry.size.width)
        }
        if let dock {
            return ToolbarLayout.capsuleSlots(width: dock.length, itemWidth: toolbarItemWidth)
        }
        return FloatingToolbarPlacement(
            size: toolbarArea,
            anchor: settings.floatingToolbarAnchor,
            itemWidth: toolbarItemWidth,
            closes: closesToolbar,
            obstructions: controller.isFullScreen ? controller.screenObstructions : ScreenObstructions()
        ).slots
    }

    private var locksPointer: Bool {
        isActive && controller.isPointerLockOn && pointerLockAvailable && !pointerLockPaused && controller.pointerLockCanResume
            && (!isToolbarDocked || controller.isSystemPointerOverPicture)
    }
    #else
    @State private var showsPointerLockHint = false
    @State private var toolbarArea = CGSize.zero

    private var locksPointer: Bool {
        controller.isPointerLockOn && pointerLockAvailable && !pointerLockPaused
    }

    private var minimumWindowSize: CGSize {
        controller.pictureMatchesWindow ? VirtualDisplayMode.minimumWindowPoints : CGSize(width: 320, height: 200)
    }
    #endif

    private var pointerLockAvailable: Bool {
        SessionCommand.pointerLock.isOffered(by: controller) && controller.canLockPointer
    }

    private var pointerLockPaused: Bool {
        (controller.isToolbarVisible && !controller.isToolbarDocked) || controller.isZoomModeOn || !controller.isControlling
            || controller.isKeyboardVisible
            || controller.picture == .none
            || controller.isShowingResolution
            || controller.isCustomizingToolbar || controller.isEditingQuickInputs
            || controller.credentialPrompt != nil || controller.alert != nil
    }

    private var colorScheme: ColorScheme? {
        controller.picture == .none ? .dark : nil
    }

    init(controller: SessionController, hasOwnWindow: Bool = true, isSelectedTab: Bool? = nil, onClose: @escaping () -> Void) {
        self.controller = controller
        self.hasOwnWindow = hasOwnWindow
        self.isSelectedTab = isSelectedTab
        self.onClose = onClose
    }

    #if os(iOS)
    private var showsKeyboardBar: Bool {
        !controller.hasInputArea && KeyboardAccessoryBar.showsInSession && controller.isKeyboardVisible
    }

    private var sessionSurface: some View {
        let split = inputLayout
        let inputToolbar = showsInputToolbar
        let plan = ToolbarLayout.layout(for: controller).plan(for: controller, slots: toolbarSlots, excluding: controller.inputBarCommands)
        return Color.black
            .ignoresSafeArea()
            .overlay(alignment: .top) {
                screen
                    .ignoresSafeArea(split == nil ? .all : [])
                    .overlay(alignment: .topTrailing) {
                        if settings.showsDebugInfo, controller.phase.isActive {
                            let inset = controller.debugInfoInset
                            DebugInfoView(controller: controller)
                                .padding(EdgeInsets(top: inset ?? 8, leading: 8, bottom: 8, trailing: inset ?? 8))
                                .ignoresSafeArea(edges: inset == nil ? [] : [.top, .trailing])
                                .allowsHitTesting(false)
                        }
                    }
                    .overlay {
                        if isSelectedTab == nil, !inputToolbar {
                            FloatingToolbar(controller: controller, plan: plan, dock: dock, closes: closesToolbar, onClose: controller.close)
                                .onGeometryChangeCompat(for: CGSize.self) { $0.size } action: { toolbarArea = $0 }
                                .ignoresSafeArea(
                                    controller.isFullScreen && split == nil ? .container : [],
                                    edges: showsKeyboardBar ? [.top, .horizontal] : .all
                                )
                        }
                    }
                    .frame(height: split?.screenHeight)
            }
            .overlay(alignment: .top) {
                if let split {
                    lowerScreen(toolbar: inputToolbar ? plan : nil, topInset: split.inputInset)
                        .padding(.top, split.screenHeight)
                }
            }
            .ignoresSafeArea(split == nil ? [] : .all)
            .background {
                FullScreenReader(isFullScreen: $controller.isFullScreen)
                    .onGeometryChangeCompat(for: SessionGeometry.self) { proxy in
                        var geometry = SessionGeometry(size: proxy.size)
                        if #available(iOS 27.1, *) {
                            geometry.division = proxy.reservedRegions(kind: .division).first?.frame
                        }
                        return geometry
                    } action: { controller.sessionGeometry = $0 }
                    .ignoresSafeArea()
            }
    }

    private var inputLayout: (screenHeight: CGFloat, inputInset: CGFloat)? {
        guard controller.hasInputArea else { return nil }
        let geometry = controller.sessionGeometry
        let rowInset = (KeyboardAccessoryBar.height - ToolbarLayout.itemSize) / 2
        if let fold = geometry.horizontalFold {
            if !showsInputToolbar, controller.softwareKeyboard == .withCandidates {
                return (fold.midY, 0)
            }
            return (fold.maxY - rowInset, rowInset)
        }
        let rows: CGFloat = showsInputToolbar ? 2 : 1
        let screenHeight = geometry.size.height - inputHeight(for: geometry.size.width) - rows * KeyboardAccessoryBar.height - rowInset
        return (max(0, screenHeight), rowInset)
    }

    private func inputHeight(for width: CGFloat) -> CGFloat {
        if controller.softwareKeyboardHeight > 0 { return controller.softwareKeyboardHeight }
        let input = controller.screen?.keyInput
        #if DEBUG
        if let input, input.embeddedKeyboardType != nil {
            return DuoKeyboard.keyAreaHeight(for: width) + (input.window?.safeAreaInsets.bottom ?? 0)
        }
        #endif
        if let size = input?.portraitKeyboardSize, size.width == width { return size.height }
        // Before the first keyboard frame, use the 11-inch iPad's 340 pt docked keyboard at 834 pt wide.
        return UIDevice.current.userInterfaceIdiom == .pad ? (width * 340 / 834).rounded() : 291
    }

    private func lowerScreen(toolbar: ToolbarPlan?, topInset: CGFloat) -> some View {
        let onClose: (() -> Void)? = closesToolbar ? { controller.close() } : nil
        return VStack(spacing: 0) {
            if let toolbar {
                SessionCommandBar(controller: controller, plan: toolbar, style: .accessory, onClose: onClose)
                    .dynamicTypeSize(...DynamicTypeSize.accessibility1)
                    .padding(.horizontal, ToolbarLayout.accessoryMargin)
                    .frame(height: KeyboardAccessoryBar.height)
            }
            lowerInput(keyboard: controller.softwareKeyboard)
        }
        .padding(.top, topInset)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background(Color(uiColor: .secondarySystemBackground))
        .environment(\.colorScheme, .dark)
    }

    @ViewBuilder private func lowerInput(keyboard: SoftwareKeyboard?) -> some View {
        #if DEBUG
        if controller.isKeyboardVisible, let input = controller.screen?.keyInput, let keyboardType = input.embeddedKeyboardType {
            let composing = controller.isComposing
            DuoKeyboard(keyboardType: keyboardType, input: input, composing: composing)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .overlay(alignment: .top) {
                    KeyboardAccessoryBar(controller: controller, divided: true, showsCandidates: composing, embedded: true)
                }
        } else {
            systemInputArea(keyboard: keyboard)
        }
        #else
        systemInputArea(keyboard: keyboard)
        #endif
    }

    private func systemInputArea(keyboard: SoftwareKeyboard?) -> some View {
        let folded = controller.sessionGeometry.horizontalFold != nil
        let compact = folded && keyboard == .withCandidates
        return VStack(spacing: 6) {
            if controller.isControlling || controller.isKeyboardVisible {
                KeyboardAccessoryBar(controller: controller, divided: true, compact: compact)
            }
            if keyboard == nil || !folded && controller.softwareKeyboardHeight == 0 {
                trackpad
            }
        }
    }

    private var trackpad: some View {
        SessionTrackpad(controller: controller)
            .background {
                RoundedRectangle(cornerRadius: 32, style: .continuous)
                    .strokeBorder(.white.opacity(0.12))
            }
            .padding(.horizontal, 10)
            .padding(.bottom, 10)
    }

    var body: some View {
        WithPerceptionTracking {
            sessionSurface
                .onGeometryChangeCompat(for: CGFloat.self) { proxy in
                    proxy.size.width - proxy.safeAreaInsets.leading - proxy.safeAreaInsets.trailing
                } action: { width in
                    tabBarWidth = width
                }
                .safeAreaInset(edge: .bottom, spacing: 0) {
                    if showsKeyboardBar {
                        KeyboardAccessoryBar(controller: controller)
                    }
                }
                .preferredColorScheme(isActive ? colorScheme : nil)
                .statusBarHidden(controller.isFullScreen)
                .persistentSystemOverlaysCompat(controller.isFullScreen ? .hidden : .automatic)
                .defersSystemGesturesCompat(on: isActive && controller.isControlling ? .all : [])
                .background { PointerLockRequest(locked: locksPointer) }
                .onChangeCompat(of: controller.touchesNatively) {
                    controller.updatePointerForTouchMode()
                }
                .onChangeCompat(of: pointerLockAvailable) { available in
                    controller.pointerLockAvailabilityDidChange(available)
                }
                .onChangeCompat(of: pointerLockPaused) { paused in
                    if !paused, !controller.pointerLockCanResume { controller.setPointerLock(false) }
                }
                .background {
                    if isActive {
                        Color.clear.focusedSceneValue(\.sessionController, controller)
                    }
                }
                .sheet(isPresented: $controller.isCustomizingToolbar) {
                    WithPerceptionTracking {
                        CustomizeToolbarView(controller: controller, slots: toolbarSlots, excluding: controller.inputBarCommands)
                    }
                }
                .sheet(isPresented: $controller.isEditingQuickInputs) {
                    NavigationStackCompat {
                        QuickInputView()
                            .toolbar {
                                ToolbarItem(placement: .cancellationAction) {
                                    CloseButton { controller.isEditingQuickInputs = false }
                                }
                            }
                    }
                }
                .alert($controller.alert)
                .sheet(
                    item: Binding(
                        get: { controller.credentialPrompt },
                        set: { prompt in
                            if prompt == nil, controller.credentialPrompt != nil {
                                controller.cancelCredentials()
                            }
                        })
                ) { prompt in
                    WithPerceptionTracking {
                        CredentialsView(prompt: prompt, computerName: controller.title) { credentials, remember in
                            controller.submitCredentials(credentials, remember: remember)
                        } onCancel: {
                            controller.cancelCredentials()
                        }
                    }
                }
                .onAppear {
                    controller.onClose = onClose
                    controller.start()
                }
                .onDisappear {
                    controller.abort()
                }
                .onReceive(NotificationCenter.default.publisher(for: UIApplication.willTerminateNotification)) { _ in
                    controller.abort()
                }
                .onChangeCompat(of: isToolbarDocked, initial: true) { docked in
                    controller.isToolbarDocked = docked
                }
                .onChangeCompat(of: isSelectedTab) { isSelected in
                    if isSelected == false {
                        controller.sceneDidEnterBackground()
                    } else {
                        controller.sceneDidBecomeActive()
                        controller.screen?.takeKeyFocus()
                    }
                }
                .onChangeCompat(of: scenePhase) { phase in
                    guard isActive else { return }
                    switch phase {
                    case .background: controller.sceneDidEnterBackground()
                    case .inactive: ClipboardAccess.shared.sceneDidBecomeInactive()
                    case .active: controller.sceneDidBecomeActive()
                    @unknown default: break
                    }
                }
        }
    }
    #else
    var body: some View {
        let dock = controller.isFullScreen ? nil : self.dock
        let dockSlots = dock.map { ToolbarLayout.capsuleSlots(width: $0.length, itemWidth: toolbarItemWidth) }
        let plan = ToolbarLayout.layout(for: controller).plan(for: controller, slots: dockSlots)
        let placement = controller.isFullScreen
            ? MacSessionPanelPlacement(
                size: toolbarArea,
                anchor: settings.floatingToolbarAnchor,
                commandCount: plan.inBar.count,
                obstructions: controller.screenObstructions
            ) : nil
        screen
            .background(Color.black)
            .overlay(alignment: .topTrailing) {
                if settings.showsDebugInfo, controller.phase.isActive {
                    DebugInfoView(controller: controller)
                        .padding(8)
                        .allowsHitTesting(false)
                }
            }
            .overlay {
                if let placement {
                    MacSessionPanel(controller: controller, commands: plan.inBar, placement: placement, size: toolbarArea)
                        .onGeometryChangeCompat(for: CGSize.self) { $0.size } action: { toolbarArea = $0 }
                        .ignoresSafeArea()
                } else if let dock {
                    FloatingToolbar(controller: controller, plan: plan, dock: dock, closes: false, onClose: controller.close)
                }
            }
            .onChangeCompat(of: dock != nil, initial: true) { docked in
                controller.isToolbarDocked = docked
            }
            .overlay(alignment: .top) {
                if showsPointerLockHint {
                    Text("Press \(EventModifiers(KeyShortcuts.shared.pointerRelease).symbols) to release the pointer")
                        .font(.callout)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 8)
                        .background(.regularMaterial, in: Capsule())
                        .padding(.top, 12)
                        .allowsHitTesting(false)
                        .transition(.opacity)
                }
            }
            .frame(minWidth: minimumWindowSize.width, minHeight: minimumWindowSize.height)
            .navigationTitle(controller.title)
            .navigationSubtitle(controller.mode == .observe ? String(localized: "Observing") : "")
            .toolbar {
                if dock == nil {
                    SessionWindowToolbar(controller: controller, commands: plan.inBar)
                }
            }
            .sheet(isPresented: $controller.isCustomizingToolbar) {
                CustomizeToolbarView(controller: controller, slots: placement?.slots ?? dockSlots)
            }
            .preferredColorScheme(colorScheme)
            .onChange(of: locksPointer, initial: true) { _, locks in
                controller.screen?.setLocksPointer(locks)
            }
            .task(id: controller.isPointerLocked) {
                guard controller.isPointerLocked else {
                    showsPointerLockHint = false
                    return
                }
                withAnimation { showsPointerLockHint = true }
                do {
                    try await Task.sleep(seconds: 3)
                } catch { return }
                withAnimation { showsPointerLockHint = false }
            }
            .focusedSceneValue(\.sessionController, controller)
            .alert($controller.alert)
            .sheet(
                item: Binding(
                    get: { controller.credentialPrompt },
                    set: { prompt in
                        if prompt == nil, controller.credentialPrompt != nil {
                            controller.cancelCredentials()
                        }
                    })
            ) { prompt in
                CredentialsView(prompt: prompt, computerName: controller.title) { credentials, remember in
                    controller.submitCredentials(credentials, remember: remember)
                } onCancel: {
                    controller.cancelCredentials()
                }
            }
            .onAppear {
                controller.onClose = onClose
                controller.start()
            }
            .onDisappear {
                controller.abort()
            }
            .onReceive(NotificationCenter.default.publisher(for: NSApplication.willTerminateNotification)) { _ in
                controller.abort()
            }
    }
    #endif

    private var screen: some View {
        ZStack {
            RemoteScreenView(controller: controller)
            if controller.dropTarget == .desktop {
                RoundedRectangle(cornerRadius: 24)
                    .strokeBorder(Color.accentColor, lineWidth: 4)
                    .overlay {
                        Label("Send to Desktop", systemImage: "arrow.up.doc")
                            .font(.headline)
                            .padding(.horizontal, 20)
                            .padding(.vertical, 14)
                            .glassEffectCompat(in: Capsule())
                    }
                    .allowsHitTesting(false)
            }
            SessionStatusOverlay(controller: controller, onClose: controller.close)
                .environment(\.colorScheme, .dark)
        }
    }
}

#if os(iOS)
nonisolated struct SessionGeometry: Equatable {
    var size: CGSize = .zero
    var division: CGRect?

    var horizontalFold: CGRect? {
        guard let division, division.width >= division.height, division.minY > 0, division.maxY < size.height else { return nil }
        return division
    }
}

private struct FullScreenReader: UIViewRepresentable {
    @Binding var isFullScreen: Bool

    func makeUIView(context: Context) -> ReaderView {
        ReaderView()
    }

    func updateUIView(_ view: ReaderView, context: Context) {
        view.onChange = { value in
            if isFullScreen != value {
                isFullScreen = value
            }
        }
        view.report()
    }

    final class ReaderView: UIView {
        var onChange: ((Bool) -> Void)?

        override init(frame: CGRect) {
            super.init(frame: frame)
            isUserInteractionEnabled = false
        }

        required init?(coder: NSCoder) {
            fatalError()
        }

        override func didMoveToWindow() {
            super.didMoveToWindow()
            report()
        }

        override func layoutSubviews() {
            super.layoutSubviews()
            report()
        }

        func report() {
            guard let window, let screen = window.windowScene?.screen else { return }
            let windowSize = window.bounds.size
            let screenSize = screen.bounds.size
            func fills(_ width: CGFloat, _ height: CGFloat) -> Bool {
                windowSize.width >= width - 1 && windowSize.height >= height - 1
            }
            let value =
                traitCollection.userInterfaceIdiom == .phone || fills(screenSize.width, screenSize.height)
                || fills(screenSize.height, screenSize.width)
            DispatchQueue.main.async { [weak self] in
                self?.onChange?(value)
            }
        }
    }
}
#else
private struct SessionWindowToolbar: ToolbarContent {
    let controller: SessionController
    let commands: [SessionCommand]

    var body: some ToolbarContent {
        ForEach(commands) { command in
            ToolbarItem {
                SessionCommandView(command: command, controller: controller, style: .windowToolbarItem)
                    .help(String(localized: command.title))
            }
        }
        ToolbarItem {
            Button {
                controller.isCustomizingToolbar = true
            } label: {
                Label("Customize Toolbar…", systemImage: "slider.horizontal.3")
            }
            .help("Customize Toolbar")
        }
    }
}
#endif

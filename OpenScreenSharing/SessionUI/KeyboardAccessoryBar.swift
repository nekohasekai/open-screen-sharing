#if os(iOS)
import Perception
import SwiftUI
import UniformTypeIdentifiers

struct KeyboardAccessoryBar: View {
    // On iPhone Duo, UITextEffectsWindow can keep its portrait bounds after the session rotates.
    // iPad's floating keyboard carries its own accessory with it.
    static var showsInSession: Bool { UIDevice.current.userInterfaceIdiom == .phone }
    static let height: CGFloat = 56

    let controller: SessionController
    var divided = false
    var compact = false
    var showsCandidates = false
    var embedded = false

    private var barHeight: CGFloat { compact ? 30 : Self.height }
    private var keyHeight: CGFloat { compact ? 28 : ToolbarLayout.itemSize }

    var body: some View {
        WithPerceptionTracking {
            let gap: CGFloat = divided ? ToolbarLayout.capsuleGroupSpacing : 10
            HStack(spacing: 0) {
                if #available(iOS 16, *), embedded, !showsCandidates, controller.canPasteImages {
                    PhotoPasteButton(controller: controller)
                }
                ScrollView(.horizontal, showsIndicators: false) {
                    GlassEffectContainerCompat(spacing: gap) {
                        HStack(spacing: gap) {
                            group {
                                key("Escape", text: "esc", key: .escape)
                                if !controller.usesHardwareKeyboard {
                                    key("Tab", systemImage: "arrow.right.to.line") { controller.typeKey(.tab) }
                                }
                                ForEach(controller.info.platform == .pc ? ModifierKey.pcOrder : ModifierKey.allCases, id: \.self) { modifier in
                                    ModifierKeyButton(controller: controller, modifier: modifier, height: keyHeight)
                                }
                            }
                            if !controller.usesHardwareKeyboard {
                                group {
                                    key("Left Arrow", systemImage: "arrowtriangle.left.fill") { controller.typeKey(.left) }
                                    key("Up Arrow", systemImage: "arrowtriangle.up.fill") { controller.typeKey(.up) }
                                    key("Down Arrow", systemImage: "arrowtriangle.down.fill") { controller.typeKey(.down) }
                                    key("Right Arrow", systemImage: "arrowtriangle.right.fill") { controller.typeKey(.right) }
                                }
                            }
                            group {
                                menu("Function Keys", systemImage: "fn") { FunctionKeyItems(controller: controller) }
                                menu("Quick Input", systemImage: "text.insert") { QuickInputItems(controller: controller) }
                            }
                            if !divided, Self.showsInSession {
                                group {
                                    key("Hide Keyboard", systemImage: "keyboard.chevron.compact.down") {
                                        controller.setKeyboardVisible(false)
                                    }
                                }
                            }
                        }
                        .padding(.horizontal, ToolbarLayout.accessoryMargin - (divided ? ToolbarLayout.capsuleGroupPadding : 0))
                        .padding(.vertical, (barHeight - keyHeight) / 2)
                    }
                }
                .opacity(showsCandidates ? 0 : 1)
                .allowsHitTesting(!showsCandidates)
                .accessibilityHidden(showsCandidates)
                if divided {
                    let visible = controller.isKeyboardVisible
                    key(visible ? "Hide Keyboard" : "Show Keyboard", systemImage: visible ? "keyboard.chevron.compact.down" : "keyboard") {
                        controller.toggleKeyboard()
                    }
                    .glassEffectCompat(in: Capsule())
                    .padding(.trailing, ToolbarLayout.accessoryMargin)
                }
            }
            .labelStyle(.iconOnly)
            .buttonStyle(.plain)
            .font(.body.weight(.medium))
            .dynamicTypeSize(...DynamicTypeSize.accessibility1)
            .frame(height: barHeight)
        }
    }

    private func group(@ViewBuilder content: () -> some View) -> some View {
        HStack(spacing: ToolbarLayout.accessoryItemSpacing) {
            content()
        }
        .padding(.horizontal, divided ? ToolbarLayout.capsuleGroupPadding : 6)
        .glassEffectCompat(in: Capsule())
    }

    private func key(_ title: String.LocalizationValue, systemImage: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Label(String(localized: title), systemImage: systemImage)
                .frame(width: ToolbarLayout.itemSize, height: keyHeight)
                .contentShape(Rectangle())
        }
        .contentShape(.hoverEffect, Circle())
        .hoverEffect()
        .accessibilityShowsLargeContentViewer()
    }

    private func key(_ title: String.LocalizationValue, text: String, key: MacKey) -> some View {
        Button {
            controller.typeKey(key)
        } label: {
            Text(verbatim: text)
                .font(.subheadline.weight(.semibold))
                .frame(width: ToolbarLayout.itemSize, height: keyHeight)
                .contentShape(Rectangle())
        }
        .accessibilityLabel(Text(String(localized: title)))
        .contentShape(.hoverEffect, Circle())
        .hoverEffect()
        .accessibilityShowsLargeContentViewer()
    }

    private func menu(_ title: String.LocalizationValue, systemImage: String, @ViewBuilder items: () -> some View) -> some View {
        Menu {
            items()
        } label: {
            Label(String(localized: title), systemImage: systemImage)
                .frame(width: ToolbarLayout.itemSize, height: keyHeight)
                .contentShape(Rectangle())
        }
        .contentShape(.hoverEffect, Circle())
        .hoverEffect()
        .accessibilityShowsLargeContentViewer()
    }
}

@available(iOS 16, *)
private struct PhotoPasteButton: View {
    let controller: SessionController
    @Environment(\.scenePhase) private var scenePhase
    @State private var hasImage = false
    @State private var pastedChangeCount: Int?

    var body: some View {
        HStack(spacing: 0) {
            if hasImage {
                HStack(spacing: 4) {
                    Image(systemName: "photo")
                        .padding(.leading, 10)
                    PasteButton(payloadType: Photo.self) { photos in
                        guard !photos.isEmpty else { return }
                        controller.pasteFromDevice(photos.map { [UTType.png.identifier: $0.png] })
                        pastedChangeCount = ClipboardAccess.changeCount
                        hasImage = false
                    }
                    .labelStyle(.titleOnly)
                    .buttonStyle(.borderedProminent)
                    .buttonBorderShape(.capsule)
                }
                .padding(.trailing, 4)
                .frame(height: ToolbarLayout.itemSize)
                .glassEffectCompat(in: Capsule())
                .padding(.leading, ToolbarLayout.accessoryMargin)
            }
        }
        .onChangeCompat(of: scenePhase, initial: true) { phase in
            if phase == .active { refresh() }
        }
        .onReceive(NotificationCenter.default.publisher(for: UIPasteboard.changedNotification)) { _ in refresh() }
        .onReceive(NotificationCenter.default.publisher(for: UIApplication.userDidTakeScreenshotNotification)) { _ in refresh() }
    }

    private func refresh() {
        let board = UIPasteboard.general
        hasImage = board.changeCount != pastedChangeCount && board.hasImages
    }

    private nonisolated struct Photo: Transferable {
        let png: Data

        static var transferRepresentation: some TransferRepresentation {
            DataRepresentation(importedContentType: .png) { Photo(png: $0) }
            DataRepresentation(importedContentType: .image) { data in
                guard let png = UIImage(data: data)?.pngData() else { throw CocoaError(.fileReadCorruptFile) }
                return Photo(png: png)
            }
        }
    }
}

struct ModifierKeyButton: View {
    private static let holdDelay: TimeInterval = 0.3
    private static let doubleTapInterval: TimeInterval = 0.35

    let controller: SessionController
    let modifier: ModifierKey
    let height: CGFloat

    @GestureState private var isTouching = false
    @State private var isHolding = false
    @State private var moved = false
    @State private var holdTask: Task<Void, Never>?
    @State private var lastTap: TimeInterval?

    private var isLocked: Bool { controller.lockedModifiers.contains(modifier) }
    private var isActive: Bool {
        isLocked || controller.pressedModifiers.contains(modifier) || controller.stickyModifiers.contains(modifier)
    }

    private var pcLabel: (text: String, title: String.LocalizationValue)? {
        guard controller.info.platform == .pc else { return nil }
        return modifier.pcLabel
    }

    private var face: some View {
        Group {
            if let pcLabel {
                Text(verbatim: pcLabel.text)
                    .font(.subheadline.weight(.semibold))
            } else {
                Label(String(localized: modifier.title), systemImage: modifier.systemImage)
            }
        }
        .frame(width: ToolbarLayout.itemSize, height: height)
        .foregroundStyle(isActive ? Color.white : Color.primary)
        .background {
            if isActive {
                Capsule().fill(Color.accentColor).padding(3)
            }
        }
        .overlay(alignment: .bottom) {
            if isLocked {
                Capsule().fill(Color.white).frame(width: 12, height: 3).padding(.bottom, height < ToolbarLayout.itemSize ? 2 : 9)
            }
        }
        .contentShape(Capsule())
        .opacity(controller.isControlling ? 1 : 0.4)
    }

    var body: some View {
        WithPerceptionTracking {
            face
                .simultaneousGesture(
                    DragGesture(minimumDistance: 0)
                        .updating($isTouching) { _, state, _ in state = true }
                        .onChanged { value in
                            if hypot(value.translation.width, value.translation.height) > 10 {
                                moved = true
                            }
                        }
                        .onEnded { _ in
                            guard !isHolding, !moved else { return }
                            tapped()
                        }
                )
                .onChangeCompat(of: isTouching) { touching in
                    touching ? touchBegan() : touchEnded()
                }
                .allowsHitTesting(controller.isControlling)
                .selectionFeedbackCompat(trigger: isActive)
                .contentShape(.hoverEffect, Circle())
                .hoverEffect()
                .accessibilityElement(children: .ignore)
                .accessibilityLabel(Text(String(localized: pcLabel?.title ?? modifier.title)))
                .accessibilityValue(Text(String(localized: accessibilityValue)))
                .accessibilityAddTraits(.isButton)
                .accessibilityAddTraits(isActive ? AccessibilityTraits.isSelected : [])
                .accessibilityHint(Text("Applies to the next key or click."))
                .accessibilityAction { controller.toggleSticky(modifier) }
                .accessibilityAction(named: Text(isLocked ? "Unlock" : "Lock")) { controller.setModifier(modifier, locked: !isLocked) }
                .accessibilityShowsLargeContentViewer {
                    Label(String(localized: modifier.title), systemImage: modifier.systemImage)
                }
                .disabled(!controller.isControlling)
        }
    }

    private var accessibilityValue: String.LocalizationValue {
        if isLocked { return "Locked" }
        if isActive { return "On" }
        return "Off"
    }

    private func touchBegan() {
        moved = false
        holdTask = Task {
            try? await Task.sleep(seconds: Self.holdDelay)
            guard !Task.isCancelled, !moved else { return }
            isHolding = true
            controller.setModifier(modifier, pressed: true)
        }
    }

    private func touchEnded() {
        holdTask?.cancel()
        holdTask = nil
        guard isHolding else { return }
        isHolding = false
        controller.setModifier(modifier, pressed: false)
    }

    private func tapped() {
        let now = ProcessInfo.processInfo.systemUptime
        if isLocked {
            controller.setModifier(modifier, locked: false)
        } else if let lastTap, now - lastTap < Self.doubleTapInterval, controller.stickyModifiers.contains(modifier) {
            controller.setModifier(modifier, locked: true)
        } else {
            controller.toggleSticky(modifier)
        }
        lastTap = now
    }
}
#endif

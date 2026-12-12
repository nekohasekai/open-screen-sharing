#if os(macOS)
import AppKit
import SwiftUI

struct MacSessionPanel: View {
    let controller: SessionController
    let commands: [SessionCommand]
    let placement: MacSessionPanelPlacement
    let size: CGSize

    @Environment(\.layoutDirection) private var layoutDirection
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @GestureState private var dragCenter: CGPoint?
    @State private var overHandle = false
    @State private var overPanel = false
    @State private var trackingMenu = false
    @State private var pinned = false
    @State private var introductory = true

    private static let coordinateSpace = "macSessionPanel"

    private var canDismiss: Bool {
        controller.isToolbarVisible && !pinned && !overHandle && !overPanel && dragCenter == nil
            && !trackingMenu && !controller.isShowingResolution && !controller.isCustomizingToolbar
    }

    var body: some View {
        let handle = placement.handleFrame
        let panel = placement.panelFrame
        let vertical = handle.height > handle.width
        ZStack(alignment: .topLeading) {
            if controller.isToolbarVisible || dragCenter != nil {
                VStack(spacing: 4) {
                    HStack(spacing: 2) {
                        HStack(spacing: 7) {
                            Image(systemName: DeviceAppearance(model: controller.route.model ?? "").systemImage)
                                .foregroundStyle(.secondary)
                                .accessibilityHidden(true)
                            Text(controller.title)
                                .lineLimit(1)
                                .truncationMode(.middle)
                        }
                        .font(.body.weight(.semibold))
                        .padding(.leading, 5)
                        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
                        .contentShape(Rectangle())
                        .help(controller.title)
                        .gesture(drag(fromHandle: false))
                        .onHover { ($0 ? NSCursor.openHand : .arrow).set() }
                        PanelWindowButtons(controller: controller)
                    }
                    .frame(height: 26)
                    PanelCommands(controller: controller, commands: commands.prefix(placement.slots))
                }
                .buttonStyle(.plain)
                .environment(\.layoutDirection, layoutDirection)
                .padding(.horizontal, 7)
                .padding(.top, 5)
                .padding(.bottom, 7)
                .frame(width: panel.width, height: panel.height)
                .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                .overlay {
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .strokeBorder(.primary.opacity(0.16), lineWidth: 0.7)
                        .allowsHitTesting(false)
                }
                .shadow(color: .black.opacity(0.21), radius: 10, y: 4)
                .contentShape(Rectangle())
                .onHover {
                    overPanel = $0
                    if $0 { introductory = false }
                }
                .position(x: dragCenter?.x ?? panel.midX, y: dragCenter?.y ?? panel.midY)
                .transition(reduceMotion ? .opacity : .scale(scale: 0.97).combined(with: .opacity))
            }

            Button {
                pinned = !pinned
                controller.isToolbarVisible = pinned
            } label: {
                Capsule()
                    .fill(.white)
                    .overlay { Capsule().stroke(.black.opacity(0.27), lineWidth: 0.75) }
                    .shadow(color: .black.opacity(0.27), radius: 2, y: 1)
                    .frame(width: vertical ? 4 : handle.width, height: vertical ? handle.height : 4)
                    .frame(width: handle.width, height: handle.height)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(Text(pinned ? "Hide Toolbar" : "Show Toolbar"))
            .highPriorityGesture(drag(fromHandle: true))
            .onHover { hovering in
                overHandle = hovering && NSEvent.pressedMouseButtons == 0
                if hovering { introductory = false }
                (hovering ? NSCursor.openHand : .arrow).set()
            }
            .opacity(dragCenter == nil ? 1 : 0)
            .position(x: handle.midX, y: handle.midY)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .coordinateSpace(name: Self.coordinateSpace)
        .environment(\.layoutDirection, .leftToRight)
        .allowsHitTesting(!controller.isPointerLocked)
        .animation(.easeOut(duration: 0.15), value: controller.isToolbarVisible)
        .onAppear {
            if !controller.isPointerLockOn { controller.isToolbarVisible = true }
        }
        .onDisappear { controller.isToolbarVisible = false }
        .onChange(of: controller.isToolbarVisible) { _, visible in
            if !visible {
                pinned = false
                introductory = false
                overPanel = false
            }
        }
        .task(id: overHandle) {
            guard overHandle, !controller.isToolbarVisible, !controller.isPointerLocked else { return }
            do {
                try await Task.sleep(for: .milliseconds(230))
            } catch { return }
            guard NSEvent.pressedMouseButtons == 0, dragCenter == nil, !controller.isPointerLocked else { return }
            controller.isToolbarVisible = true
        }
        .task(id: canDismiss) {
            guard canDismiss else { return }
            do {
                try await Task.sleep(for: .milliseconds(introductory ? 2200 : 560))
            } catch { return }
            controller.isToolbarVisible = false
        }
        .onReceive(NotificationCenter.default.publisher(for: NSMenu.didBeginTrackingNotification)) { _ in
            trackingMenu = true
        }
        .onReceive(NotificationCenter.default.publisher(for: NSMenu.didEndTrackingNotification)) { _ in
            trackingMenu = false
        }
    }

    private func drag(fromHandle: Bool) -> some Gesture {
        let frame = placement.panelFrame
        func center(for value: DragGesture.Value) -> CGPoint {
            let x = fromHandle ? value.location.x : frame.midX + value.translation.width
            let y = fromHandle ? value.location.y : frame.midY + value.translation.height
            return CGPoint(
                x: FloatingToolbarAnchor.clamp(x, frame.width / 2, size.width - frame.width / 2),
                y: FloatingToolbarAnchor.clamp(y, frame.height / 2, size.height - frame.height / 2)
            )
        }
        return DragGesture(minimumDistance: 4, coordinateSpace: .named(Self.coordinateSpace))
            .updating($dragCenter) { value, position, _ in
                position = center(for: value)
                NSCursor.closedHand.set()
            }
            .onEnded { value in
                let anchor = MacSessionPanelPlacement.snap(
                    point: fromHandle ? value.location : center(for: value),
                    in: size,
                    obstructions: controller.screenObstructions,
                    panelSize: fromHandle ? .zero : frame.size
                )
                withAnimation(reduceMotion ? nil : .smooth(duration: 0.2)) {
                    AppSettings.shared.floatingToolbarAnchor = anchor
                    controller.isToolbarVisible = true
                    pinned = true
                }
                NSCursor.arrow.set()
            }
    }
}

private struct PanelWindowButtons: View {
    let controller: SessionController
    @State private var overClose = false

    private var exitSymbol: String {
        if #available(macOS 15, *) {
            "arrow.down.right.and.arrow.up.left.rectangle"
        } else {
            "arrow.down.right.and.arrow.up.left.square"
        }
    }

    var body: some View {
        Button {
            controller.screen?.exitFullScreen()
        } label: {
            Label("Exit Full Screen", systemImage: exitSymbol)
                .labelStyle(.iconOnly)
                .frame(width: 25, height: 24)
                .contentShape(Rectangle())
        }
        .modifier(PanelHover())
        .help("Exit Full Screen")
        Button(role: .closeCompat, action: controller.close) {
            Label("Disconnect", systemImage: "xmark")
                .labelStyle(.iconOnly)
                .font(.callout.weight(.medium))
                .frame(width: 25, height: 24)
                .foregroundStyle(overClose ? Color.white : .primary)
                .background(overClose ? Color.red : .clear, in: SessionBarStyle.flatItemShape)
                .contentShape(Rectangle())
        }
        .onHover { overClose = $0 }
        .help("Disconnect")
    }
}

private struct PanelCommands: View {
    let controller: SessionController
    let commands: ArraySlice<SessionCommand>

    var body: some View {
        HStack(spacing: 0) {
            ForEach(commands) { command in
                SessionCommandView(command: command, controller: controller, style: .barItem)
                    .modifier(PanelHover())
                    .help(String(localized: command.title))
                    .frame(maxWidth: .infinity)
            }
            if commands.isEmpty {
                Spacer()
            } else {
                Divider().frame(height: 18).padding(.horizontal, 4)
            }
            Menu {
                SessionMoreMenuContent(controller: controller)
            } label: {
                Label("More", systemImage: "ellipsis")
            }
            .modifier(PanelHover())
            .help("More")
        }
        .frame(height: 30)
        .environment(\.sessionBarStyle, .flat)
        .menuStyle(.button)
        .menuIndicator(.hidden)
        .menuOrderFixedCompat()
        .font(.system(size: 14, weight: .medium))
        .labelStyle(PanelLabelStyle())
    }

    private struct PanelLabelStyle: LabelStyle {
        func makeBody(configuration: Configuration) -> some View {
            Label(configuration)
                .labelStyle(.iconOnly)
                .frame(width: 35, height: 30)
                .contentShape(Rectangle())
        }
    }
}

private struct PanelHover: ViewModifier {
    @State private var hovered = false

    func body(content: Content) -> some View {
        content
            .background(hovered ? Color.primary.opacity(0.09) : .clear, in: SessionBarStyle.flatItemShape)
            .onHover { hovered = $0 }
    }
}
#endif

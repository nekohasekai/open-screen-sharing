import Perception
import SwiftUI

struct ScaleButton: View {
    let controller: SessionController

    var body: some View {
        WithPerceptionTracking {
            if controller.scaleMode == .fit {
                Button { controller.setScale(.actualSize) } label: { Label("Zoom to Actual Size", systemImage: "arrow.up.left.and.arrow.down.right") }
            } else {
                Button { controller.setScale(.fit) } label: { Label("Zoom to Fit", systemImage: "arrow.down.right.and.arrow.up.left") }
            }
        }
    }
}

struct DisplayPicker: View {
    let controller: SessionController
    var inOwnMenu = false

    var body: some View {
        WithPerceptionTracking {
            Picker(selection: Binding(get: { controller.displaySelection }, set: { controller.selectDisplay($0) })) {
                ForEach(controller.displays) { display in
                    Text(display.name).tag(DisplaySelection.display(display.id))
                }
                Text(inOwnMenu ? "All" : "All Displays").tag(DisplaySelection.all)
            } label: {
                Label("Displays", systemImage: SessionCommand.displays.systemImage)
            }
        }
    }
}

extension SessionQuality {
    var title: String.LocalizationValue {
        switch self {
        case .adaptive: "Adaptive Quality"
        case .full: "Full Quality"
        }
    }

    var shortTitle: String.LocalizationValue {
        switch self {
        case .adaptive: "Adaptive"
        case .full: "Full"
        }
    }
}

struct QualityPicker: View {
    let controller: SessionController
    var inOwnMenu = false

    var body: some View {
        WithPerceptionTracking {
            Picker(selection: Binding(get: { controller.quality }, set: { controller.setQuality($0) })) {
                ForEach(SessionQuality.allCases) { quality in
                    Text(String(localized: inOwnMenu ? quality.shortTitle : quality.title)).tag(quality)
                }
            } label: {
                Label("Quality", systemImage: SessionCommand.quality.systemImage)
            }
        }
    }
}

private extension VirtualDisplayResolutions.Option {
    var title: String {
        let value = percent.formatted(.percent)
        return percent == 100 ? String(localized: "Native \(value)") : value
    }
}

struct ResolutionOptions: View {
    let controller: SessionController

    var body: some View {
        WithPerceptionTracking {
            if let resolutions = controller.resolutions {
                ForEach(resolutions.options.indices, id: \.self) { index in
                    Toggle(
                        resolutions.options[index].title,
                        isOn: Binding(get: { index == resolutions.selectedIndex }, set: { _ in controller.selectResolution(at: index) }))
                }
            }
        }
    }
}

struct ResolutionPanel: View {
    let controller: SessionController

    @State private var draggedIndex: Int?

    var body: some View {
        WithPerceptionTracking {
            if let resolutions = controller.resolutions {
                let lastIndex = resolutions.options.count - 1
                let index = min(draggedIndex ?? resolutions.selectedIndex, lastIndex)
                let title = resolutions.options[index].title
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Text("Resolution")
                        Spacer()
                        Text(verbatim: title)
                            .monospacedDigit()
                            .foregroundStyle(.secondary)
                    }
                    Slider(
                        value: Binding(
                            get: { Double(index) },
                            set: { value in
                                if draggedIndex != nil {
                                    draggedIndex = Int(value)
                                } else {
                                    controller.selectResolution(at: Int(value))
                                }
                            }),
                        in: 0...Double(max(lastIndex, 1)),
                        step: 1
                    ) {
                        Text("Resolution")
                    } onEditingChanged: { editing in
                        if editing {
                            draggedIndex = resolutions.selectedIndex
                        } else if let draggedIndex {
                            self.draggedIndex = nil
                            controller.selectResolution(at: min(draggedIndex, lastIndex))
                        }
                    }
                    .labelsHidden()
                    .accessibilityValue(Text(verbatim: title))
                    HStack {
                        Button("Larger Text") { controller.selectResolution(at: 0) }
                        Spacer()
                        Button("More Space") { controller.selectResolution(at: lastIndex) }
                    }
                    .buttonStyle(.plain)
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                }
                .disabled(lastIndex == 0)
                .font(.body)
                .padding()
                .frame(width: 340)
            }
        }
    }
}

extension View {
    func resolutionPopover(controller: SessionController, isPresented: Binding<Bool>) -> some View {
        popover(isPresented: isPresented) {
            ResolutionPanel(controller: controller)
                .popoverOnCompact()
        }
        .onDisappear { controller.isShowingResolution = false }
    }
}

struct ClipboardMenuItems: View {
    let controller: SessionController

    var body: some View {
        WithPerceptionTracking {
            Toggle(isOn: Binding(get: { controller.clipboardSharing }, set: { controller.setClipboardSharing($0) })) { Label("Sync Clipboard", systemImage: "arrow.up.arrow.down") }
            Section {
                Button { controller.getClipboardFromMac() } label: { Label("Receive Clipboard", systemImage: "doc.on.clipboard") }
                    .disabled(!controller.capabilities.contains(.clipboardRequest))
                Button { controller.sendClipboardToMac() } label: { Label("Send Clipboard", systemImage: "arrow.up.doc.on.clipboard") }
            }
            .disabled(controller.clipboardSharing)
        }
    }
}

struct QuickInputItems: View {
    let controller: SessionController

    private let inputs = QuickInputs.shared
    #if os(macOS)
    @Environment(\.openWindow) private var openWindow
    #endif

    var body: some View {
        WithPerceptionTracking {
            let target = controller.mappingTarget
            Section {
                ForEach(inputs.inputs.filter { !$0.steps(for: target).isEmpty }) { input in
                    Button {
                        controller.perform(input)
                    } label: {
                        Text(verbatim: input.name)
                    }
                }
            }
            Button("Edit…") {
                #if os(macOS)
                HomeRequest.shared.pending = .settings
                openWindow(id: "home")
                #else
                controller.isEditingQuickInputs = true
                #endif
            }
        }
    }
}

#if os(iOS)
struct FunctionKeyItems: View {
    let controller: SessionController

    var body: some View {
        WithPerceptionTracking {
            ForEach(KeyShortcut.KeyGroup.functionKeys.keys(for: controller.mappingTarget)) { key in
                WithPerceptionTracking {
                    if let output = key.output {
                        Button {
                            controller.typeKey(output)
                        } label: {
                            Text(verbatim: key.label(for: controller.mappingTarget))
                        }
                    }
                }
            }
        }
    }
}
#endif

extension SystemCommand {
    var title: String.LocalizationValue {
        switch self {
        case .missionControl: "Mission Control"
        case .appWindows: "App Windows"
        case .showDesktop: "Desktop"
        case .launchpad: "Apps"
        }
    }

    var systemImage: String {
        switch self {
        case .missionControl: "rectangle.3.group"
        case .appWindows: "rectangle.stack"
        case .showDesktop: "menubar.dock.rectangle"
        case .launchpad: "square.grid.3x3"
        }
    }
}

struct SessionMoreMenuContent: View {
    let controller: SessionController

    var body: some View {
        ForEach(SessionCommandCategory.allCases) { category in
            WithPerceptionTracking {
                let commands = category.commands.filter { $0.isOffered(by: controller) }
                if !commands.isEmpty {
                    Menu {
                        if category == .control {
                            let local: [SessionCommand] = [.observe, .pointerLock, .nativeTouch, .keyboard]
                            Section {
                                items(commands.filter { local.contains($0) })
                            }
                            Section {
                                items(commands.filter { $0 == .quickInput })
                            }
                            Section {
                                items(commands.filter { !local.contains($0) && $0 != .quickInput })
                            }
                        } else {
                            items(commands)
                        }
                    } label: {
                        Label(String(localized: category.title), systemImage: category.systemImage)
                    }
                }
            }
        }
        Section {
            CustomizeToolbarButton(controller: controller)
        }
    }

    private func items(_ commands: [SessionCommand]) -> some View {
        ForEach(commands) { command in
            SessionCommandView(command: command, controller: controller)
        }
    }
}

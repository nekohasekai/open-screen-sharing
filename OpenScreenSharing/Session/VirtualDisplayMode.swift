import CoreGraphics
import Foundation
import Libsharing

nonisolated struct VirtualDisplayMode: Hashable, Sendable {
    var width: Int
    var height: Int
    var density: Int

    var pixelWidth: Int { width * density }
    var pixelHeight: Int { height * density }

    static let minimumLongSide: CGFloat = 800
    static let minimumShortSide: CGFloat = 525

    static let minimumWindowPoints = CGSize(width: minimumLongSide * 0.75, height: minimumShortSide * 0.75)

    static let defaultResolutionScale: Double = 1

    func aligned(toWidthMultiple multiple: Int) -> VirtualDisplayMode {
        var mode = self
        while mode.pixelWidth % multiple != 0 {
            mode.width -= 1
        }
        return mode
    }

    // VideoProcessing's screen encoder (M2, 26C60 and M4 Pro, 26D5036g) divides the height
    // before aligning each band to 16 pixels. A single band accepts HEVC Level 6 MaxLumaPs,
    // while each band of a split frame accepts Level 5 MaxLumaPs.
    func fitsHEVCEncoder(bands: Int) -> Bool {
        let width = (pixelWidth + 15) & ~15
        let height = (pixelHeight / bands + 15) & ~15
        return width * height <= (bands == 1 ? 35_651_584 : 8_912_896)
    }
}

nonisolated struct VirtualDisplayResolutions: Equatable {
    struct Option: Equatable {
        let mode: VirtualDisplayMode
        let scale: Double
        let percent: Int
    }

    let options: [Option]
    let selectedIndex: Int

    var selected: Option { options[selectedIndex] }

    init?(area: CGSize, screenScale: CGFloat, remoteProtocol: RemoteProtocol, widthMultiple: Int, hevcBands: Int?, preferredScale: Double) {
        guard area.width >= 1, area.height >= 1 else { return nil }
        // ScreenSharing requests two pixels per point (776.27, macOS 27.0.1 26A434,
        // UUID EC0B2C20-F816-3FCE-822D-F9403C09EB50, -[SSSessionView setDynamicSize:] 0x1cc0a3788..0x1cc0a37f0).
        let density = screenScale >= 2 ? 2 : 1
        let longSide = max(area.width, area.height)
        let shortSide = min(area.width, area.height)
        let baseline = max(1, VirtualDisplayMode.minimumLongSide / longSide, VirtualDisplayMode.minimumShortSide / shortSide)
        func makeMode(at scale: Double) -> VirtualDisplayMode {
            VirtualDisplayMode(
                width: Int(area.width * scale + 0.001),
                height: Int(area.height * scale + 0.001),
                density: density
            ).aligned(toWidthMultiple: widthMultiple)
        }

        var maximum: Double
        switch remoteProtocol {
        case .vnc:
            maximum = Double(VirtualDisplayLargestSide) / Double(density) / longSide
            if let hevcBands, !makeMode(at: maximum).fitsHEVCEncoder(bands: hevcBands) {
                var lower = 0.0
                var upper = maximum
                while (upper - lower) * longSide > 0.001 {
                    let scale = (lower + upper) / 2
                    if makeMode(at: scale).fitsHEVCEncoder(bands: hevcBands) {
                        lower = scale
                    } else {
                        upper = scale
                    }
                }
                maximum = lower
            }
        case .rdp:
            let pixelLimit = min(8192 / longSide, sqrt(33_554_432 / (longSide * shortSide)))
            maximum = min(max(baseline, 2), pixelLimit / Double(density))
        }
        let minimum = min(baseline, maximum)
        let maximumPercent = Int((maximum / minimum * 100).nextUp)
        let step = maximumPercent < 105 ? 1 : 5
        var options: [Option] = []
        for percent in stride(from: 100, through: maximumPercent, by: step) {
            let scale = minimum * Double(percent) / 100
            let mode = makeMode(at: scale)
            if mode != options.last?.mode {
                options.append(Option(mode: mode, scale: scale, percent: percent))
            }
        }
        self.options = options
        selectedIndex = options.indices.min {
            abs(options[$0].scale - preferredScale) < abs(options[$1].scale - preferredScale)
        }!
    }
}

@MainActor
final class VirtualDisplayRequests {
    private var send: ((VirtualDisplayMode) -> Void)?
    private var sizedByConnection = false
    private var framebufferSize: CGSize?
    private var sent: VirtualDisplayMode?
    private var awaitsAnswer = false
    private(set) var isOpening = false
    var onIdle: (() -> Void)?

    var isIdle: Bool { !awaitsAnswer && !isOpening }

    func reset(sizedByConnection: Bool = false, sender: ((VirtualDisplayMode) -> Void)?) {
        send = sender
        self.sizedByConnection = sizedByConnection
        framebufferSize = nil
        sent = nil
        awaitsAnswer = false
        isOpening = false
    }

    func open() {
        isOpening = true
    }

    func connectionDidOpen(offersVirtualDisplay: Bool) {
        guard isOpening else { return }
        isOpening = false
        if sizedByConnection, let sent, framebufferSize == CGSize(width: sent.pixelWidth, height: sent.pixelHeight) {
            answered()
        } else if !offersVirtualDisplay {
            awaitsAnswer = false
            sent = nil
            reportIdle()
        } else {
            reportIdle()
        }
    }

    func request(_ mode: VirtualDisplayMode) {
        guard mode != sent, let send else { return }
        sent = mode
        awaitsAnswer = true
        send(mode)
    }

    func framebufferDidChange(width: Int, height: Int, resized: Bool) {
        let size = CGSize(width: width, height: height)
        let previous = framebufferSize
        if resized {
            framebufferSize = size
        }
        guard awaitsAnswer, let sent else { return }
        if sent.pixelWidth == width && sent.pixelHeight == height || resized && previous != nil && previous != size {
            answered()
        }
    }

    func displaysDidChange(_ displays: [RemoteDisplay], framebufferWidth: Int, framebufferHeight: Int) {
        guard awaitsAnswer, let sent, sent.pixelWidth == framebufferWidth, sent.pixelHeight == framebufferHeight,
            displays.contains(where: { $0.isVirtual && $0.width == sent.width && $0.height == sent.height })
        else { return }
        answered()
    }

    private func answered() {
        awaitsAnswer = false
        reportIdle()
    }

    private func reportIdle() {
        if isIdle { onIdle?() }
    }
}

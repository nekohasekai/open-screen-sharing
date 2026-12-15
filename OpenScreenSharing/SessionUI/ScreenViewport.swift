import CoreGraphics

struct ScreenViewport {
    struct State {
        var zoom: CGFloat = 1
        var center: CGPoint?
        var lift: CGFloat = 0
    }

    private static let minimumZoom: CGFloat = 0.25

    var state: State
    private let imageSize: CGSize
    private let bounds: CGRect
    private let fitArea: CGRect
    private let pixelScale: CGFloat

    init(state: State, imageSize: CGSize, bounds: CGRect, fitArea: CGRect? = nil, pixelScale: CGFloat) {
        self.state = state
        self.imageSize = imageSize.width > 0 && imageSize.height > 0 ? imageSize : CGSize(width: 16, height: 10)
        self.bounds = bounds
        self.fitArea = fitArea ?? bounds
        self.pixelScale = pixelScale
    }

    private var fitScale: CGFloat {
        let scale = min(fitArea.width / imageSize.width, fitArea.height / imageSize.height)
        let devicePixels = scale * pixelScale
        return devicePixels >= 1 && devicePixels < 1.01 ? 1 / pixelScale : scale
    }

    var displayScale: CGFloat {
        fitScale * state.zoom
    }

    private var maximumZoom: CGFloat {
        max(4, (8 / pixelScale) / max(fitScale, 0.0001))
    }

    private var actualSizeZoom: CGFloat {
        (1 / pixelScale) / max(fitScale, 0.0001)
    }

    var scaleMode: ScaleMode {
        abs(state.zoom - 1) < 0.01 ? .fit : (abs(state.zoom - actualSizeZoom) < 0.01 ? .actualSize : .custom)
    }

    var imageRect: CGRect {
        let scale = displayScale
        let size = CGSize(width: imageSize.width * scale, height: imageSize.height * scale)
        var origin = CGPoint(x: fitArea.midX - size.width / 2, y: fitArea.midY - size.height / 2)
        if let center = state.center {
            origin = CGPoint(x: bounds.midX - center.x * scale, y: bounds.midY - center.y * scale)
        }
        origin.y -= state.lift
        origin.x = (origin.x * pixelScale).rounded() / pixelScale
        origin.y = (origin.y * pixelScale).rounded() / pixelScale
        return CGRect(origin: origin, size: size)
    }

    private var currentCenter: CGPoint {
        let rect = imageRect.offsetBy(dx: 0, dy: state.lift)
        let scale = displayScale
        return CGPoint(x: (bounds.midX - rect.minX) / scale, y: (bounds.midY - rect.minY) / scale)
    }

    func imagePoint(for viewPoint: CGPoint) -> CGPoint {
        let rect = imageRect
        let scale = displayScale
        return CGPoint(x: (viewPoint.x - rect.minX) / scale, y: (viewPoint.y - rect.minY) / scale)
    }

    func viewPoint(for imagePoint: CGPoint) -> CGPoint {
        let rect = imageRect
        let scale = displayScale
        return CGPoint(x: rect.minX + imagePoint.x * scale, y: rect.minY + imagePoint.y * scale)
    }

    mutating func fit() {
        state.zoom = 1
        state.center = nil
    }

    mutating func zoomToActualSize(keeping anchor: CGPoint) {
        state.zoom = max(actualSizeZoom, 0.0001)
        state.center = nil
        let centered = currentCenter
        let scale = displayScale
        state.center = CGPoint(
            x: imageSize.width * scale > bounds.width ? anchor.x : centered.x,
            y: imageSize.height * scale > bounds.height ? anchor.y : centered.y
        )
        clampCenter()
    }

    mutating func zoomIn(at viewPoint: CGPoint) {
        setZoom(max(actualSizeZoom, 2), keeping: imagePoint(for: viewPoint), at: viewPoint)
    }

    mutating func setZoom(_ zoom: CGFloat, keeping imageAnchor: CGPoint, at viewAnchor: CGPoint) {
        state.zoom = min(max(zoom, Self.minimumZoom), maximumZoom)
        let scale = displayScale
        state.center = CGPoint(
            x: imageAnchor.x + (bounds.midX - viewAnchor.x) / scale,
            y: imageAnchor.y + (bounds.midY - viewAnchor.y - state.lift) / scale
        )
        clampCenter()
    }

    mutating func reveal(_ imagePoint: CGPoint) -> Bool {
        guard state.zoom > 1.01 else { return false }
        let point = viewPoint(for: imagePoint)
        let inset = bounds.insetBy(dx: min(80, bounds.width / 4), dy: min(80, bounds.height / 4))
        var shift = CGPoint.zero
        if point.x < inset.minX { shift.x = point.x - inset.minX } else if point.x > inset.maxX { shift.x = point.x - inset.maxX }
        if point.y < inset.minY { shift.y = point.y - inset.minY } else if point.y > inset.maxY { shift.y = point.y - inset.maxY }
        guard shift != .zero else { return false }
        let scale = displayScale
        let current = currentCenter
        state.center = CGPoint(x: current.x + shift.x / scale, y: current.y + shift.y / scale)
        clampCenter()
        return true
    }

    mutating func pan(by delta: CGPoint) {
        let scale = displayScale
        let current = currentCenter
        state.center = CGPoint(x: current.x - delta.x / scale, y: current.y - delta.y / scale)
        clampCenter()
    }

    mutating func clampCenter() {
        guard let center = state.center else { return }
        let scale = displayScale
        func clamp(_ center: CGFloat, image: CGFloat, area: ClosedRange<CGFloat>, bounds: ClosedRange<CGFloat>) -> CGFloat {
            let size = image * scale
            let middle = (bounds.lowerBound + bounds.upperBound) / 2
            let origins: ClosedRange<CGFloat>
            if size > bounds.upperBound - bounds.lowerBound {
                origins = (bounds.upperBound - size)...bounds.lowerBound
            } else if size > area.upperBound - area.lowerBound {
                let centered = (area.lowerBound + area.upperBound - size) / 2
                origins = centered...centered
            } else {
                origins = area.lowerBound...(area.upperBound - size)
            }
            let origin = min(max(middle - center * scale, origins.lowerBound), origins.upperBound)
            return (middle - origin) / scale
        }
        state.center = CGPoint(
            x: clamp(center.x, image: imageSize.width, area: fitArea.minX...fitArea.maxX, bounds: bounds.minX...bounds.maxX),
            y: clamp(center.y, image: imageSize.height, area: fitArea.minY...fitArea.maxY, bounds: bounds.minY...bounds.maxY)
        )
    }
}

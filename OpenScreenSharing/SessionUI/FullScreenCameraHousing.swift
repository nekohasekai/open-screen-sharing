#if os(macOS)
import AppKit
import ObjectiveC

enum FullScreenCameraHousing {
    // In a full screen space on a display with a camera housing, WindowServer keeps its opaque Menubar window across the
    // housing row at NSMainMenuWindowLevel even while the menu bar is hidden, with or without
    // NSApplicationPresentationHideMenuBar, and MenuBarAgent's window sits one level above it. With the row no longer
    // reserved, AppKit leaves NSToolbarFullScreenWindow at zero alpha right below the row where it still takes clicks,
    // and sheet presentation increments _forceWindowVisibleCounter to reveal it even under .alwaysHidden
    // (AppKit 2775.30.113, macOS 27.3 26C5056a, -[_NSFullScreenMenuBarCompanionController windowDidChangeSheetNotification:]
    // 0x18aaf3164, -[_NSFullScreenMenuBarCompanionController updateWindowAlpha] 0x18aadf3ec..0x18aadf4f8).
    static let windowLevel = NSWindow.Level(rawValue: NSWindow.Level.mainMenu.rawValue + 2)

    // AppKit keeps a full screen window out of the camera housing row whenever the window's content controller answers
    // YES here: -[_NSFullScreenSpace tileContentRectForTileRect:] (0x18b180974) subtracts _revealedMenuBarHeight from
    // the tile, and reshapeContentForTileFrame: lays out the window from that rect. Without
    // NSApplicationPresentationAutoHideMenuBar, reservesSpaceForMenuBarInFullScreen (0x18afa47e8) delegates directly to
    // -[_NSFullScreenSpace alwaysReservesSpaceForMenuBarInFullScreen] (0x18b1812e8), which answers YES on displays with
    // a camera housing (AppKit 2775.30.113, macOS 27.3 26C5056a).
    private static let contentControllerSelector = NSSelectorFromString("_fullScreenContentController")
    private static var isInstalled = false
    private static var isCompanionInstalled = false

    static var isAvailable: Bool {
        isInstalled
            && NSScreen.screens.contains {
                $0.safeAreaInsets.top > 0 && $0.auxiliaryTopLeftArea != nil && $0.auxiliaryTopRightArea != nil
            }
    }

    static func install() {
        let reservesSpaceSelector = NSSelectorFromString("reservesSpaceForMenuBarInFullScreen")
        let contentType: AnyClass? = NSClassFromString("_NSFullScreenContentController")
        if !isInstalled, let contentType,
            let method = class_getInstanceMethod(contentType, reservesSpaceSelector),
            class_getInstanceMethod(contentType, NSSelectorFromString("window")) != nil
        {
            typealias Getter = @convention(c) (NSObject, Selector) -> Bool
            let original = unsafeBitCast(method_getImplementation(method), to: Getter.self)
            let getter: @convention(block) (NSObject) -> Bool = { controller in
                guard original(controller, reservesSpaceSelector) else { return false }
                return !RemoteScreenNSView.fillsCameraHousing(controller.value(forKey: "window") as? NSWindow)
            }
            method_setImplementation(method, imp_implementationWithBlock(getter))
            isInstalled = true
        }
        let updateAlphaSelector = NSSelectorFromString("updateWindowAlpha")
        if !isCompanionInstalled, let contentType,
            let companionType = NSClassFromString("_NSFullScreenMenuBarCompanionController"),
            let method = class_getInstanceMethod(companionType, updateAlphaSelector),
            ["window", "menuBarCompanionController"].allSatisfy({
                class_getInstanceMethod(contentType, NSSelectorFromString($0)) != nil
            }),
            ["contentController", "toolbarWindow"].allSatisfy({
                class_getInstanceMethod(companionType, NSSelectorFromString($0)) != nil
            })
        {
            typealias Updater = @convention(c) (NSObject, Selector) -> Void
            let original = unsafeBitCast(method_getImplementation(method), to: Updater.self)
            let updater: @convention(block) (NSObject) -> Void = { companion in
                original(companion, updateAlphaSelector)
                guard let controller = companion.value(forKey: "contentController") as? NSObject,
                    let window = controller.value(forKey: "window") as? NSWindow
                else { return }
                RemoteScreenNSView.fullScreenToolbarDidChange(window)
            }
            method_setImplementation(method, imp_implementationWithBlock(updater))
            isCompanionInstalled = true
        }
    }

    static func toolbarWindow(for window: NSWindow) -> NSWindow? {
        guard isCompanionInstalled, window.styleMask.contains(.fullScreen),
            window.responds(to: contentControllerSelector),
            let controller = window.perform(contentControllerSelector)?.takeUnretainedValue() as? NSObject,
            let companion = controller.value(forKey: "menuBarCompanionController") as? NSObject
        else { return nil }
        return companion.value(forKey: "toolbarWindow") as? NSWindow
    }

    static func update(_ window: NSWindow) {
        let spaceSelector = NSSelectorFromString("space")
        guard isInstalled, window.styleMask.contains(.fullScreen), window.responds(to: contentControllerSelector),
            let controller = window.perform(contentControllerSelector)?.takeUnretainedValue() as? NSObject,
            controller.responds(to: spaceSelector),
            let space = controller.perform(spaceSelector)?.takeUnretainedValue() as? NSObject
        else { return }
        let updateTile = NSSelectorFromString("updateTileShapeAndReshapeContents")
        if space.responds(to: updateTile) {
            _ = space.perform(updateTile)
        }
        let companionSelector = NSSelectorFromString("menuBarCompanionController")
        if controller.responds(to: companionSelector),
            let companion = controller.perform(companionSelector)?.takeUnretainedValue() as? NSObject
        {
            for name in ["_updateMenubarCompanionWindowAutohideHeightAndPosition", "updateContentViewForReveal"] {
                let selector = NSSelectorFromString(name)
                if companion.responds(to: selector) {
                    _ = companion.perform(selector)
                }
            }
        }
    }

    static func housing(coveredBy window: NSWindow) -> CGRect? {
        guard isInstalled, RemoteScreenNSView.fillsCameraHousing(window), let screen = window.screen,
            let left = screen.auxiliaryTopLeftArea, let right = screen.auxiliaryTopRightArea,
            right.minX > left.maxX
        else { return nil }
        let height = screen.safeAreaInsets.top
        guard height > 0 else { return nil }
        let housing = CGRect(x: left.maxX, y: screen.frame.maxY - height, width: right.minX - left.maxX, height: height)
        return window.frame.insetBy(dx: -1, dy: -1).contains(housing) ? housing : nil
    }
}
#endif

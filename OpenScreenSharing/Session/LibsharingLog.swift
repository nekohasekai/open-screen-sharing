import Foundation
import Libsharing
import os

nonisolated final class LibsharingLog: LogHandler {
    static let logger = Logger(subsystem: Bundle.main.bundleIdentifier ?? "OpenScreenSharing", category: "libsharing")

    static func install() {
        setLogHandler(LibsharingLog(), -4)
    }

    func log(_ level: Int32, _ message: String) {
        switch level {
        case ..<0: Self.logger.debug("\(message, privacy: .public)")
        case ..<4: Self.logger.info("\(message, privacy: .public)")
        case ..<8: Self.logger.warning("\(message, privacy: .public)")
        default: Self.logger.error("\(message, privacy: .public)")
        }
    }
}

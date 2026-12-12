import CrashReporter
import Foundation
import Libsharing
import os

enum CrashReporting {
    private static let logger = Logger(subsystem: Bundle.main.bundleIdentifier ?? "OpenScreenSharing", category: "crash")
    private static var reporter: PLCrashReporter?

    static func install() {
        #if os(iOS)
        let parent = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        #else
        let parent = AppDirectory.group
        #endif
        var root = parent.appendingPathComponent("crash_reports", isDirectory: true)
        let configuration = PLCrashReporterConfig(signalHandlerType: .BSD, symbolicationStrategy: [], basePath: root.path)
        reporter = PLCrashReporter(configuration: configuration)
        var crashTime: Int64 = 0
        if let reporter, reporter.hasPendingCrashReport() {
            do {
                let pending = root.appendingPathComponent("pending", isDirectory: true)
                try FileManager.default.createDirectory(at: pending, withIntermediateDirectories: true)
                let data = try reporter.loadPendingCrashReportDataAndReturnError()
                try data.write(to: pending.appendingPathComponent("native.plcrash"), options: .atomic)
                reporter.purgePendingCrashReport()
                let report = try PLCrashReport(data: data)
                if let date = report.systemInfo.timestamp {
                    crashTime = Int64(date.timeIntervalSince1970 * 1000)
                }
                if let text = PLCrashReportTextFormatter.stringValue(for: report, with: PLCrashReportTextFormatiOS) {
                    try text.write(to: pending.appendingPathComponent("native.log"), atomically: true, encoding: .utf8)
                }
            } catch {
                logger.error("import native crash report: \(error, privacy: .public)")
            }
        }

        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? ""
        let build = Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? ""
        var error: NSError?
        LibsharingStartCrashReports(root.path, "\(version) (\(build))", ProcessInfo.processInfo.operatingSystemVersionString, crashTime, &error)
        if let error {
            logger.error("start crash reports: \(error, privacy: .public)")
        }
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        try? root.setResourceValues(values)

        guard let reporter else { return }
        LibsharingPrepareCrashSignalHandlers()
        do {
            try reporter.enableAndReturnError()
            LibsharingReinstallCrashSignalHandlers()
        } catch {
            logger.error("enable native crash reports: \(error, privacy: .public)")
        }
    }
}

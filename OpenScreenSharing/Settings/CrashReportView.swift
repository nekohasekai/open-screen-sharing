import Libsharing
import SwiftUI
#if os(macOS)
import CoreTransferable
import UniformTypeIdentifiers
#else
import UIKit
#endif

struct CrashReportSection: View {
    @State private var unreadCount = 0

    var body: some View {
        Section("Debug") {
            NavigationLink {
                CrashReportListView()
            } label: {
                Label("Crash Report", systemImage: "ladybug.fill")
                    .badge(unreadCount)
            }
            .task {
                unreadCount = await Task.detached(priority: .utility) {
                    (try? CrashReportEntry.list().filter { !$0.source.isRead }.count) ?? 0
                }.value
            }
        }
    }
}

nonisolated private struct CrashReportEntry: Identifiable, @unchecked Sendable {
    let source: LibsharingCrashReport

    var id: String { source.name }
    var date: Date { Date(timeIntervalSince1970: Double(source.crashedAt) / 1000) }
    var fileName: String { "OpenScreenSharing-\(id).zip" }

    static func list() throws -> [Self] {
        var error: NSError?
        let reports = LibsharingListCrashReports(&error)
        if let error { throw error }
        guard let reports else { return [] }
        return (0..<reports.len()).compactMap { reports.get($0).map(Self.init) }
    }

    func archive() throws -> URL {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let url = directory.appendingPathComponent(fileName)
        do {
            try source.export(url.path)
            return url
        } catch {
            try? FileManager.default.removeItem(at: directory)
            throw error
        }
    }
}

private struct CrashReportListView: View {
    @Environment(\.dismiss) private var dismiss
    @State private var reports: [CrashReportEntry]?
    @State private var alert: AlertState?
    @State private var confirmingDeleteAll = false

    var body: some View {
        Form {
            if let reports {
                ForEach(reports) { report in
                    NavigationLink {
                        CrashReportDetailView(report: report)
                    } label: {
                        HStack(spacing: 8) {
                            Circle()
                                .fill(report.source.isRead ? Color.clear : Color.blue)
                                .frame(width: 10, height: 10)
                            Text(report.date, format: .dateTime.year().month().day().hour().minute().second())
                                .fontWeight(report.source.isRead ? .regular : .semibold)
                        }
                    }
                }
            }
        }
        #if os(macOS)
        .formStyle(.grouped)
        .unboundedFormWidth()
        #else
        .navigationBarTitleDisplayMode(.inline)
        #endif
        .navigationTitle("Crash Report")
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                if let reports, !reports.isEmpty {
                    Menu {
                        Button(role: .destructive) {
                            confirmingDeleteAll = true
                        } label: {
                            Label("Delete All", systemImage: "trash")
                        }
                    } label: {
                        Label("More", systemImage: "ellipsis.circle")
                    }
                    .confirmationDialog("Delete All?", isPresented: $confirmingDeleteAll, titleVisibility: .visible) {
                        Button("Delete All", role: .destructive) {
                            Task { await deleteAll() }
                        }
                    }
                }
            }
        }
        .overlay {
            if let reports {
                if reports.isEmpty {
                    ContentUnavailableViewCompat {
                        Label("No Crash Reports", systemImage: "ladybug.fill")
                    } description: {
                        EmptyView()
                    }
                }
            } else {
                ProgressView()
            }
        }
        .alert($alert)
        .task { await loadReports() }
    }

    private func loadReports() async {
        do {
            reports = try await Task.detached(priority: .userInitiated) { try CrashReportEntry.list() }.value
        } catch {
            alert = AlertState(String(localized: "Load Failed"), errorMessage: error.localizedDescription) { dismiss() }
        }
    }

    private func deleteAll() async {
        do {
            try await Task.detached(priority: .userInitiated) {
                var error: NSError?
                LibsharingDeleteAllCrashReports(&error)
                if let error { throw error }
            }.value
            reports = []
        } catch {
            await loadReports()
            alert = AlertState(String(localized: "Delete Failed"), error: error)
        }
    }
}

private struct CrashReportDetailView: View {
    let report: CrashReportEntry
    @Environment(\.dismiss) private var dismiss
    @Environment(\.locale) private var locale
    @State private var alert: AlertState?
    @State private var confirmingDelete = false
    #if os(macOS)
    @State private var isSaving = false
    #else
    @State private var shareSheet: CrashReportShareSheet?
    @State private var isPreparingShare = false
    #endif

    var body: some View {
        let title = report.date.formatted(.dateTime.year().month().day().hour().minute().second().locale(locale))
        Form {
            Section("Files") {
                ForEach(0..<report.source.fileCount(), id: \.self) { index in
                    let name = report.source.fileName(index)
                    if report.source.fileIsBinary(index) {
                        Text(verbatim: name)
                    } else {
                        let displayName = displayName(for: name)
                        NavigationLink {
                            CrashReportFileView(report: report, index: index, title: displayName)
                        } label: {
                            Text(displayName)
                        }
                    }
                }
            }
        }
        .navigationTitle(title)
        #if os(macOS)
        .formStyle(.grouped)
        .unboundedFormWidth()
        .fileExporter(isPresented: $isSaving, item: report, contentTypes: [.zip], defaultFilename: report.fileName) { result in
            if case .failure(let error) = result {
                alert = AlertState(String(localized: "Save Failed"), error: error)
            }
        }
        #else
        .navigationBarTitleDisplayMode(.inline)
        .sheet(item: $shareSheet) { sheet in
            sheet.onDisappear { try? FileManager.default.removeItem(at: sheet.url.deletingLastPathComponent()) }
        }
        #endif
        .toolbar {
            #if os(macOS)
            Button {
                isSaving = true
            } label: {
                Label("Save", systemImage: "square.and.arrow.down")
            }
            ShareLink(item: report, preview: SharePreview(report.fileName)) {
                Label("Share", systemImage: "square.and.arrow.up")
            }
            #else
            Button {
                Task { await share() }
            } label: {
                Label("Share", systemImage: "square.and.arrow.up")
            }
            .disabled(isPreparingShare)
            #endif
            Button(role: .destructive) {
                confirmingDelete = true
            } label: {
                Label("Delete", systemImage: "trash")
            }
            .confirmationDialog("Delete “\(title)”?", isPresented: $confirmingDelete, titleVisibility: .visible) {
                Button("Delete", role: .destructive) {
                    do {
                        try report.source.delete()
                        dismiss()
                    } catch {
                        alert = AlertState(String(localized: "Delete Failed"), error: error)
                    }
                }
            }
        }
        .alert($alert)
        .onAppear {
            guard !report.source.isRead else { return }
            do {
                try report.source.markRead()
            } catch {
                alert = AlertState(String(localized: "Load Failed"), error: error)
            }
        }
    }

    private func displayName(for name: String) -> String {
        switch name {
        case "metadata.json": String(localized: "Metadata")
        case "go.log": String(localized: "Go Crash Log")
        case "native.log": String(localized: "Crash Report")
        default: name
        }
    }

    #if os(iOS)
    private func share() async {
        isPreparingShare = true
        defer { isPreparingShare = false }
        do {
            let archive = try await Task.detached(priority: .userInitiated) { [report] in try report.archive() }.value
            shareSheet = CrashReportShareSheet(url: archive)
        } catch {
            alert = AlertState(String(localized: "Save Failed"), error: error)
        }
    }
    #endif
}

private struct CrashReportFileView: View {
    private enum Contents {
        case metadata([(key: String, value: String)])
        case log(String)
    }

    let report: CrashReportEntry
    let index: Int32
    let title: String
    @Environment(\.dismiss) private var dismiss
    @State private var contents: Contents?
    @State private var alert: AlertState?

    var body: some View {
        Group {
            switch contents {
            case .metadata(let entries):
                Form {
                    ForEach(entries, id: \.key) { entry in
                        LabeledContentCompat {
                            Text(verbatim: entry.value)
                                .multilineTextAlignment(.trailing)
                                .textSelection(.enabled)
                        } label: {
                            Text(verbatim: entry.key)
                        }
                    }
                }
                #if os(macOS)
                .formStyle(.grouped)
                .unboundedFormWidth()
                #endif
            case .log(let text):
                ScrollView {
                    Text(verbatim: text)
                        .font(.system(.caption, design: .monospaced))
                        .textSelection(.enabled)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding()
                }
            case nil:
                ProgressView()
            }
        }
        .navigationTitle(title)
        #if os(iOS)
        .navigationBarTitleDisplayMode(.inline)
        #endif
        .alert($alert)
        .task {
            do {
                let text = try await Task.detached(priority: .userInitiated) { [report, index] in
                    var error: NSError?
                    let contents = report.source.readText(index, error: &error)
                    if let error { throw error }
                    return contents
                }.value
                if report.source.fileName(index) == "metadata.json" {
                    let fields = try JSONDecoder().decode([String: String].self, from: Data(text.utf8))
                    let keys = ["appVersion", "systemVersion", "os", "arch", "goVersion", "startedAt", "crashedAt"]
                    let otherKeys = fields.keys.filter { !keys.contains($0) }.sorted()
                    contents = .metadata((keys + otherKeys).compactMap { key in
                        guard let value = fields[key], !value.isEmpty else { return nil }
                        return (key, value)
                    })
                } else {
                    contents = .log(text)
                }
            } catch {
                alert = AlertState(String(localized: "Load Failed"), errorMessage: error.localizedDescription) { dismiss() }
            }
        }
    }
}

#if os(macOS)
nonisolated extension CrashReportEntry: Transferable {
    static var transferRepresentation: some TransferRepresentation {
        DataRepresentation(exportedContentType: .zip) { report in
            let url = try report.archive()
            defer { try? FileManager.default.removeItem(at: url.deletingLastPathComponent()) }
            return try Data(contentsOf: url)
        }
        .suggestedFileName { $0.fileName }
    }
}
#else
private struct CrashReportShareSheet: UIViewControllerRepresentable, Identifiable {
    let url: URL
    var id: URL { url }

    func makeUIViewController(context: Context) -> UIActivityViewController {
        UIActivityViewController(activityItems: [url], applicationActivities: nil)
    }

    func updateUIViewController(_ controller: UIActivityViewController, context: Context) {}
}
#endif

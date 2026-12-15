import Foundation
import GRDB

nonisolated struct StoredEndpoint: Codable, Hashable, Sendable {
    var id: UUID
    var host: String
    var port: Int
    var quality: NetworkQuality
    var internetHighDefinition: Bool
    var internetBandwidthMbps: Int

    var endpoint: ComputerEndpoint {
        ComputerEndpoint(
            id: id,
            address: ComputerAddress(host: host, port: port),
            networkConfiguration: NetworkConfiguration(
                quality: quality,
                internetHighDefinition: internetHighDefinition,
                internetBandwidthMbps: internetBandwidthMbps
            )
        )
    }

    init(_ endpoint: ComputerEndpoint, primaryID: UUID) {
        id = endpoint.id == primaryID ? UUID() : endpoint.id
        host = endpoint.address.host
        port = endpoint.address.port
        quality = endpoint.networkConfiguration.quality
        internetHighDefinition = endpoint.networkConfiguration.internetHighDefinition
        internetBandwidthMbps = endpoint.networkConfiguration.internetBandwidthMbps
    }

    private enum CodingKeys: String, CodingKey {
        case id, host, port, quality, internetHighDefinition, internetBandwidthMbps
    }

    init(from decoder: any Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decodeIfPresent(UUID.self, forKey: .id) ?? UUID()
        host = try container.decode(String.self, forKey: .host)
        port = try container.decode(Int.self, forKey: .port)
        quality = try container.decode(NetworkQuality.self, forKey: .quality)
        internetHighDefinition = try container.decode(Bool.self, forKey: .internetHighDefinition)
        internetBandwidthMbps = try container.decode(Int.self, forKey: .internetBandwidthMbps)
    }
}

nonisolated struct ComputerEndpoint: Codable, Identifiable, Hashable, Sendable {
    var id = UUID()
    var address: ComputerAddress
    var networkConfiguration: NetworkConfiguration
}

nonisolated struct Computer: Codable, Identifiable, Hashable, FetchableRecord, PersistableRecord {
    static let databaseTableName = "computers"

    var id = UUID()
    var name = ""
    var host = ""
    var port = RemoteProtocol.vnc.defaultPort
    var username = ""
    var password = ""
    var authenticates = false
    var model = ""
    var enclosureColor = ""
    var lastConnected: Date?
    var thumbnail: Data?
    var createdAt = Date()
    var usesHighPerformance = false
    var networkQuality = NetworkQuality.localNetwork
    var internetHighDefinition = false
    var internetBandwidthMbps = NetworkConfiguration.defaultBandwidthMbps
    var additionalEndpoints: [StoredEndpoint] = []
    var remoteProtocol = RemoteProtocol.vnc
    var trustedFingerprint = ""
    var keepsAlive = false
    var disablesUDP = false
    var reversesScrolling = false

    var quality = SessionQuality.adaptive
    var observes = false
    var sharesClipboard = true
    var resolutionScale = VirtualDisplayMode.defaultResolutionScale
    var displayID: Int64 = -1
    var usesHDR = false
    var receivesAudio = true
    var sendsAudio = false
    var keyboardSources: [String] = []
    var windowWidth: Double = 0
    var windowHeight: Double = 0
    var locksPointer = false
    var usesNativeTouch = true

    init(name: String, address: ComputerAddress, remoteProtocol: RemoteProtocol = .vnc, username: String = "") {
        self.name = name
        host = address.host
        port = address.port
        self.remoteProtocol = remoteProtocol
        self.username = username
    }

    var networkConfiguration: NetworkConfiguration {
        get {
            NetworkConfiguration(
                quality: networkQuality,
                internetHighDefinition: internetHighDefinition,
                internetBandwidthMbps: internetBandwidthMbps
            )
        }
        set {
            networkQuality = newValue.quality
            internetHighDefinition = newValue.internetHighDefinition
            internetBandwidthMbps = newValue.internetBandwidthMbps
        }
    }

    var displaySelection: DisplaySelection? {
        get {
            switch displayID {
            case 0: .all
            case 1...: .display(displayID)
            default: nil
            }
        }
        set {
            switch newValue {
            case .all: displayID = 0
            case .display(let id): displayID = id
            case nil: displayID = -1
            }
        }
    }

    var address: ComputerAddress {
        get { ComputerAddress(host: host, port: port) }
        set {
            host = newValue.host
            port = newValue.port
        }
    }

    var endpoints: [ComputerEndpoint] {
        get {
            [ComputerEndpoint(id: id, address: address, networkConfiguration: networkConfiguration)] + additionalEndpoints.map(\.endpoint)
        }
        set {
            guard let first = newValue.first else { return }
            address = first.address
            networkConfiguration = first.networkConfiguration
            let primaryID = id
            additionalEndpoints = newValue.dropFirst().map { StoredEndpoint($0, primaryID: primaryID) }
        }
    }

    var addressDescription: String {
        address.description(defaultPort: remoteProtocol.defaultPort)
    }

    var displayName: String {
        name.isEmpty ? addressDescription : name
    }

    var device: DeviceAppearance {
        DeviceAppearance(model: model, enclosureColor: enclosureColor)
    }

    var memory: SessionMemory {
        SessionMemory(
            quality: quality,
            observes: observes,
            sharesClipboard: sharesClipboard,
            resolutionScale: resolutionScale,
            display: displaySelection,
            usesHDR: usesHDR,
            receivesAudio: receivesAudio,
            sendsAudio: sendsAudio,
            windowSize: windowWidth > 0 && windowHeight > 0 ? CGSize(width: windowWidth, height: windowHeight) : nil,
            locksPointer: locksPointer,
            usesNativeTouch: usesNativeTouch
        )
    }

    mutating func remember(_ memory: SessionMemory) {
        quality = memory.quality
        observes = memory.observes
        sharesClipboard = memory.sharesClipboard
        resolutionScale = memory.resolutionScale
        displaySelection = memory.display
        usesHDR = memory.usesHDR
        receivesAudio = memory.receivesAudio
        sendsAudio = memory.sendsAudio
        windowWidth = memory.windowSize.map { Double($0.width) } ?? 0
        windowHeight = memory.windowSize.map { Double($0.height) } ?? 0
        locksPointer = memory.locksPointer
        usesNativeTouch = memory.usesNativeTouch
    }

    mutating func apply(_ device: DeviceInfo) {
        model = device.model
        if !device.enclosureColor.isEmpty {
            enclosureColor = device.enclosureColor
        }
    }
}

nonisolated enum RemoteProtocol: String, Codable, Sendable {
    case vnc
    case rdp

    var defaultPort: Int {
        switch self {
        case .vnc: 5900
        case .rdp: 3389
        }
    }
}

nonisolated enum SessionQuality: String, Codable, CaseIterable, Identifiable, Sendable {
    case adaptive
    case full

    var id: Self { self }
}

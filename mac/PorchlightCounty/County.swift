import SwiftUI

/// `GET /mp/traffic/county`, the static part of the map: every town, its streets and its buildings.
/// Only the fields this app shows are decoded; the rest of the answer is ignored.
/// See https://porchlight.joebad.com/docs/api/county
struct CountyMap: Decodable {
    var towns: [Town]
    var sim: Bool?
}

struct Town: Decodable, Identifiable, Hashable {
    var key: String
    var name: String
    var width: Double
    var height: Double
    var `private`: Bool
    /// `[kind, width, x0, y0, x1, y1, …]` each, in the town's frame. `null` until the sim has made the town.
    var roads: [[Double]]?
    var zoning: Zoning?
    /// `[zone, x0, y0, x1, y1, homes, jobs, kind]` each, in the town's frame.
    var buildings: [[Double]]?

    var id: String { key }

    static func == (a: Town, b: Town) -> Bool { a.key == b.key }
    func hash(into hasher: inout Hasher) { hasher.combine(key) }

    /// How many of the town's buildings are in each zone.
    func count(of zone: Zone) -> Int {
        (buildings ?? []).count { Int($0.first ?? -1) == zone.rawValue }
    }
}

struct Zoning: Decodable {
    var homes: Int
    var residents: Int
    var workers: Int
    var jobs: Int
}

/// A building's zone (`Zoning.Zone`, in order), with Manage's colors.
enum Zone: Int, CaseIterable, Identifiable {
    case residential, mixedUse, retail, office, industrial, civic

    var id: Int { rawValue }

    var label: String {
        switch self {
        case .residential: "Homes"
        case .mixedUse: "Mixed"
        case .retail: "Retail"
        case .office: "Office"
        case .industrial: "Industry"
        case .civic: "Civic"
        }
    }

    var symbol: String {
        switch self {
        case .residential: "house.fill"
        case .mixedUse: "building.2.fill"
        case .retail: "bag.fill"
        case .office: "briefcase.fill"
        case .industrial: "gearshape.2.fill"
        case .civic: "building.columns.fill"
        }
    }

    var color: Color {
        switch self {
        case .residential: Color(hex: 0xD9B44A)
        case .mixedUse: Color(hex: 0xE8833A)
        case .retail: Color(hex: 0xE2525C)
        case .office: Color(hex: 0xC85FB4)
        case .industrial: Color(hex: 0x8F78E0)
        case .civic: Color(hex: 0x4A9EE0)
        }
    }
}

extension Color {
    init(hex: UInt32) {
        self.init(red: Double(hex >> 16 & 0xFF) / 255, green: Double(hex >> 8 & 0xFF) / 255, blue: Double(hex & 0xFF) / 255)
    }
}

/// Where the county comes from: a Porchlight server, or the copy bundled with the app.
enum CountySource {
    /// A server's origin (`https://porchlight.joebad.com`) and a signed-in session's `pl_session` cookie.
    case server(URL, cookie: String)
    /// `SampleCounty.json`: the towns that come with the game, as the dev server answered for them.
    case sample

    /// `PORCHLIGHT_ORIGIN` and `PORCHLIGHT_COOKIE` from the environment (the Unity editor reads the same pair);
    /// without them, the sample.
    static var fromEnvironment: CountySource {
        let env = ProcessInfo.processInfo.environment
        if let origin = env["PORCHLIGHT_ORIGIN"].flatMap(URL.init(string:)), let cookie = env["PORCHLIGHT_COOKIE"], !cookie.isEmpty {
            return .server(origin, cookie: cookie.hasPrefix("pl_session=") ? cookie : "pl_session=\(cookie)")
        }
        return .sample
    }

    var label: String {
        switch self {
        case .server(let url, _): url.host() ?? url.absoluteString
        case .sample: "Sample county"
        }
    }

    func fetch() async throws -> CountyMap {
        switch self {
        case .sample:
            // A beat, so pulling to refresh looks like what it is.
            try await Task.sleep(for: .milliseconds(600 * Presentation.slow))
            guard let url = Bundle.main.url(forResource: "SampleCounty", withExtension: "json") else { throw CountyError.noSample }
            return try JSONDecoder().decode(CountyMap.self, from: Data(contentsOf: url))

        case .server(let origin, let cookie):
            // One GET with the session cookie. No Origin header, so the server's origin check passes, as it does for a
            // same-origin GET from a browser.
            var request = URLRequest(url: origin.appending(path: "mp/traffic/county"))
            request.setValue(cookie, forHTTPHeaderField: "Cookie")
            request.setValue("application/json", forHTTPHeaderField: "Accept")
            request.cachePolicy = .reloadIgnoringLocalCacheData
            let (data, response) = try await URLSession.shared.data(for: request)
            let status = (response as? HTTPURLResponse)?.statusCode ?? 0
            guard status == 200 else { throw CountyError.status(status) }
            return try JSONDecoder().decode(CountyMap.self, from: data)
        }
    }
}

enum CountyError: LocalizedError {
    case noSample
    case status(Int)

    var errorDescription: String? {
        switch self {
        case .noSample: "The sample county is missing from the app."
        case .status(401): "Not signed in."
        case .status(403): "The server turned this account away."
        case .status(503): "The server is starting up. Try again in a moment."
        case .status(let code): "The server answered \(code)."
        }
    }
}

/// The app's one piece of state: where the county comes from, the county, and whether it's loading.
@Observable
final class CountyStore {
    let account = Account()
    /// Looking around with the bundled county, without signing in.
    var browsingSample = false
    private(set) var county: CountyMap?
    private(set) var error: String?
    private(set) var loading = false

    /// The scheme's `PORCHLIGHT_ORIGIN` and `PORCHLIGHT_COOKIE`, for development; the sample for the HIG tour.
    private let fixed: CountySource? = {
        if ProcessInfo.processInfo.environment["HIGDEMO_LOG"] != nil { return .sample }
        if case .server = CountySource.fromEnvironment { return CountySource.fromEnvironment }
        return nil
    }()

    /// Whether the county comes from the scheme or the tour, not from signing in.
    var isFixed: Bool { fixed != nil }

    /// Where the county comes from now; nil when nobody's signed in (the app shows its sign-in screen).
    var source: CountySource? {
        if let fixed { return fixed }
        if let cookie = account.cookie { return .server(account.server.url, cookie: cookie) }
        return browsingSample ? .sample : nil
    }

    func load() async {
        guard let source else { county = nil; return }
        loading = true
        defer { loading = false }
        do {
            county = try await source.fetch()
            error = nil
        } catch CountyError.status(401) where fixed == nil {
            // The session has ended: back to the sign-in screen, saying why.
            account.signOut()
            county = nil
            error = "Your session ended. Please sign in again."
        } catch {
            self.error = error.localizedDescription
        }
    }

    /// The server said the session has ended: back to the sign-in screen, saying why.
    func sessionEnded() {
        guard fixed == nil else { return }
        account.signOut()
        browsingSample = false
        county = nil
        error = "Your session ended. Please sign in again."
    }

    /// The minds service for where the county comes from: the server's, or the sample town.
    func mindsService() -> any MindsService {
        if case .server(let origin, let cookie) = source { return LiveMinds(origin: origin, cookie: cookie) }
        return SampleMinds()
    }

    /// Changes when the session (or the sample) does, so the app's state starts afresh.
    var sessionKey: String {
        switch source {
        case .server(let origin, let cookie): "\(origin.absoluteString)|\(cookie)"
        case .sample: "sample"
        case nil: "none"
        }
    }

    func signOut() {
        account.signOut()
        browsingSample = false
        county = nil
        error = nil
    }
}

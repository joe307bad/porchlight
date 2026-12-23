import AuthenticationServices
import CryptoKit
import Foundation
import Security
import StoreKit
import SwiftUI

/// A Porchlight server the app can sign in to.
struct Server: Hashable, Identifiable {
    var name: String
    var url: URL
    var id: URL { url }

    static let production = Server(name: "Porchlight", url: URL(string: "https://porchlight.joebad.com")!)
    /// The dev server on the tailnet: the device needs Tailscale to reach it.
    static let dev = Server(name: "jbhs (dev)", url: URL(string: "https://jbhs.tail0d2644.ts.net:8443")!)
    static let presets = [production, dev]

    /// One of the presets by its URL, or another server, named by its host.
    init(url: URL) {
        self = Self.presets.first { $0.url == url } ?? Server(name: url.host() ?? url.absoluteString, url: url)
    }

    init(name: String, url: URL) {
        self.name = name
        self.url = url
    }
}

/// Which servers this build may sign in to. An App Store build signs in to production and offers nothing else.
/// A TestFlight or Xcode build can choose: it's compiled with `PORCHLIGHT_SERVER_CHOICE` (Debug always, and the
/// TestFlight workflow's testflight channel). In case one of those builds ever reaches the App Store anyway, the
/// App Store's own word on where the app came from turns the choice off too.
enum Channel {
    static var mayChooseServer: Bool {
        get async {
            #if PORCHLIGHT_SERVER_CHOICE
            #if DEBUG
            return true
            #else
            if let result = try? await AppTransaction.shared {
                switch result {
                case .verified(let t), .unverified(let t, _):
                    if t.environment == .production { return false }
                }
            }
            return true
            #endif
            #else
            return false
            #endif
        }
    }
}

/// Who's signed in, to which server: the session lives in the Keychain, one per server.
@Observable
final class Account {
    private(set) var server: Server
    private(set) var session: String?
    private(set) var name: String?
    /// Whether this build shows the server choice (see `Channel`).
    private(set) var mayChooseServer = false

    private static let serverKey = "server"

    init() {
        #if PORCHLIGHT_SERVER_CHOICE
        let saved = UserDefaults.standard.url(forKey: Self.serverKey)
        server = saved.map(Server.init(url:)) ?? .production
        #else
        server = .production
        #endif
        session = Keychain.read(server.url.absoluteString)
        name = UserDefaults.standard.string(forKey: "name:\(server.url.absoluteString)")
    }

    /// The `Cookie` header for `/mp`, once signed in.
    var cookie: String? { session.map { "pl_session=\($0)" } }

    /// Settles whether the server can be chosen. Without the choice, it's production, whatever was saved.
    func settleChannel() async {
        mayChooseServer = await Channel.mayChooseServer
        if !mayChooseServer && server != .production { use(.production) }
    }

    /// Switch servers: each keeps its own sign-in.
    func use(_ server: Server) {
        guard server != self.server else { return }
        self.server = server
        UserDefaults.standard.set(server.url, forKey: Self.serverKey)
        session = Keychain.read(server.url.absoluteString)
        name = UserDefaults.standard.string(forKey: "name:\(server.url.absoluteString)")
    }

    /// Signs in through the system's web sign-in sheet, as the desktop app does through its browser: the server
    /// sends the sheet back to `porchlight-county://auth` with a one-time code, which only this app's PKCE verifier
    /// can trade for the session (server/src/app.ts, native=app).
    func signIn(with web: WebAuthenticationSession) async throws {
        let verifier = Data((0..<32).map { _ in UInt8.random(in: .min ... .max) }).base64URL
        let challenge = Data(SHA256.hash(data: Data(verifier.utf8))).base64URL
        var login = URLComponents(url: server.url.appending(path: "auth/login"), resolvingAgainstBaseURL: false)!
        login.queryItems = [URLQueryItem(name: "native", value: "app"), URLQueryItem(name: "challenge", value: challenge)]

        let back = try await web.authenticate(using: login.url!, callback: .customScheme("porchlight-county"),
                                              additionalHeaderFields: [:])
        let items = URLComponents(url: back, resolvingAgainstBaseURL: false)?.queryItems ?? []
        if let error = items.first(where: { $0.name == "error" })?.value { throw SignInError.refused(error) }
        guard let code = items.first(where: { $0.name == "code" })?.value else { throw SignInError.interrupted }

        var trade = URLRequest(url: server.url.appending(path: "auth/native"))
        trade.httpMethod = "POST"
        trade.setValue("application/json", forHTTPHeaderField: "Content-Type")
        trade.httpBody = try JSONEncoder().encode(["code": code, "verifier": verifier])
        let (data, response) = try await URLSession.shared.data(for: trade)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw SignInError.interrupted }

        struct Answer: Decodable { var session: String; var name: String }
        let answer = try JSONDecoder().decode(Answer.self, from: data)
        Keychain.write(server.url.absoluteString, answer.session)
        UserDefaults.standard.set(answer.name, forKey: "name:\(server.url.absoluteString)")
        session = answer.session
        name = answer.name
    }

    /// Forgets this server's session (the server's own session ends with Keycloak's).
    func signOut() {
        Keychain.delete(server.url.absoluteString)
        UserDefaults.standard.removeObject(forKey: "name:\(server.url.absoluteString)")
        session = nil
        name = nil
    }
}

enum SignInError: LocalizedError {
    case refused(String)
    case interrupted

    var errorDescription: String? {
        switch self {
        case .refused(let why): why
        case .interrupted: "Sign-in was interrupted. Please try again."
        }
    }
}

extension Data {
    /// Base64url without padding (RFC 4648 §5), as PKCE wants.
    var base64URL: String {
        base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
    }
}

/// The session, one generic password per server, readable only on this device once it's been unlocked.
enum Keychain {
    private static let service = "com.joebad.porchlight.county.session"

    private static func query(_ account: String) -> [String: Any] {
        [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: account]
    }

    static func read(_ account: String) -> String? {
        var q = query(account)
        q[kSecReturnData as String] = true
        q[kSecMatchLimit as String] = kSecMatchLimitOne
        var out: CFTypeRef?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let data = out as? Data else { return nil }
        return String(data: data, encoding: .utf8)
    }

    static func write(_ account: String, _ value: String) {
        delete(account)
        var q = query(account)
        q[kSecValueData as String] = Data(value.utf8)
        q[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        SecItemAdd(q as CFDictionary, nil)
    }

    static func delete(_ account: String) {
        SecItemDelete(query(account) as CFDictionary)
    }
}

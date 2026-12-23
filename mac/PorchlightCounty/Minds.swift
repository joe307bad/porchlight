import Foundation

// The extraction game's half of the server: every route under /mp/minds (docs/extraction-contract.md), its types, and
// the two ways of answering them: the server itself (`LiveMinds`), and a small town that comes with the app
// (`SampleMinds`), for looking around without signing in and for the HIG tour.

// MARK: The contract's types

struct Pronouns: Codable, Hashable {
    var subject: String
    var object: String
    var possessive: String

    static let they = Pronouns(subject: "they", object: "them", possessive: "their")
}

struct Work: Codable, Hashable {
    var place: String
    var kind: String?
    /// Dollars a year.
    var pay: Int?
}

/// `GET /mp/minds/towns`: a town this account may enter whose life the server runs.
struct MindsTown: Codable, Hashable, Identifiable {
    var key: String
    var name: String
    var people: Int
    var awake: Int
    var running: Bool

    var id: String { key }
}

struct TownsAnswer: Codable {
    var towns: [MindsTown]
}

/// One step of a person's day, on their card.
struct DayStep: Codable, Hashable {
    var clock: String
    var what: String
    var done: Bool
}

/// A townsperson, as the sim knows them.
struct Person: Codable, Hashable, Identifiable {
    var town: String
    var id: Int
    var name: String
    var first: String
    var gender: String
    var pronouns: Pronouns?
    var age: Int
    var role: String
    var household: String?
    var householdKind: String?
    var work: Work?
    var money: Int?
    var moneyDays: Int?
    var doing: String?
    var at: [Double]?
    var taken: Bool
    var mine: Bool
    var extractable: Bool
    var whyNot: String?
    /// Only from `GET /mp/minds/people/<id>`.
    var today: [DayStep]?

    var genderWord: String { Gender(rawValue: gender)?.label ?? gender.capitalized }
    var moneyBand: MoneyBand? { moneyDays.map(MoneyBand.init(days:)) }

    /// "Bookseller at Mill Street Books", "Retired", "No job"…
    var workLine: String {
        if let work { return work.kind.map { "\($0), \(work.place)" } ?? work.place }
        switch role {
        case "retiree": return "Retired"
        case "child": return "A child"
        default: return householdKind == "retired" ? "Retired" : "No job"
        }
    }
}

struct PeoplePage: Codable {
    var total: Int
    var offset: Int
    var next: Int?
    var people: [Person]
}

struct Happiness: Codable, Hashable {
    struct Part: Codable, Hashable, Identifiable {
        var key: String
        var label: String
        var score: Int
        var note: String?
        var id: String { key }
    }

    var score: Int
    var band: String
    var parts: [Part]
}

struct Proofs: Codable, Hashable {
    var given: Int
    var needed: Int
}

/// Someone you've extracted.
struct Partner: Codable, Hashable, Identifiable {
    var id: String
    var town: String
    var townName: String?
    var person: Int
    var name: String
    var first: String
    var gender: String?
    var pronouns: Pronouns?
    var age: Int?
    /// `told` (still being shown the truth) or `awake`.
    var stage: String
    var proofs: Proofs?
    /// `security`, `money`, `time` or `people`, once awake and agreed.
    var goal: String?
    var trust: Int
    var money: Int?
    var moneyDays: Int?
    var pay: Int?
    var work: Work?
    var happiness: Happiness?
    var doing: String?
    var clock: String?
    var at: [Double]?
    var since: String?
    var model: String?
    /// Seconds until another plan can be approved.
    var cooldown: Int?

    var isAwake: Bool { stage == "awake" }
    /// The first conversation is still going: not yet awake, or awake but with no goal agreed.
    var inRevelation: Bool { !isAwake || goal == nil }
    var moneyBand: MoneyBand? { moneyDays.map(MoneyBand.init(days:)) }
    var goalLabel: String? { goal.flatMap { Goal(rawValue: $0)?.label } }
}

struct PartnersAnswer: Codable {
    var limit: Int
    var partners: [Partner]
}

struct PartnerAnswer: Codable {
    var partner: Partner
}

struct ExtractAnswer: Codable {
    var partner: Partner
    var messages: [Message]
}

struct ConversationAnswer: Codable {
    var messages: [Message]
    var partner: Partner
}

/// A card's answer: what followed, the card as it now stands, and the partner.
struct CardAnswer: Codable {
    var messages: [Message]
    var card: Card?
    var partner: Partner
}

/// Why they said something: a fact from the sim (`how: "sim"`), or what they remember.
struct Fact: Codable, Hashable {
    var says: String
    var how: String?
}

struct Choice: Codable, Hashable, Identifiable {
    var id: String
    var label: String
}

struct Effect: Codable, Hashable {
    var label: String
    var value: String
    var good: Bool
}

/// A plan to approve: what they'd do, and what the sim expects from it.
struct Card: Codable, Hashable, Identifiable {
    var id: String
    var act: String
    var title: String
    var detail: String?
    var effects: [Effect]
    /// `open`, `done`, `declined` or `refused`.
    var state: String
    var reason: String?

    var symbol: String {
        switch act {
        case "go_home": "house"
        case "go_to": "figure.walk"
        case "skip_next": "forward"
        case "extra_hours": "clock.badge.plus"
        case "normal_hours": "clock"
        case "change_job": "briefcase"
        case "ask_raise": "chart.line.uptrend.xyaxis"
        case "save_more": "banknote"
        case "spend_normally": "cart"
        default: "lightbulb"
        }
    }
}

struct Message: Codable, Hashable, Identifiable {
    var id: String
    /// `you`, `them`, or `town` (the sim reporting something).
    var from: String
    var text: String
    var at: String?
    var clock: String?
    var facts: [Fact]?
    var card: Card?
    var choices: [Choice]?
}

/// `GET /mp/minds/awake`: bands only, never figures.
struct AwakeEntry: Codable, Hashable {
    var name: String
    var doing: String?
    var player: String?
    var money: String?
    var happiness: String?
    var mine: Bool
}

struct AwakeAnswer: Codable {
    var awake: [AwakeEntry]
}

// MARK: Words for the contract's values

enum Gender: String, CaseIterable, Identifiable {
    case woman, man, nonbinary
    var id: String { rawValue }
    var label: String {
        switch self {
        case .woman: "Woman"
        case .man: "Man"
        case .nonbinary: "Non-binary"
        }
    }
}

enum AgeBand: String, CaseIterable, Identifiable {
    case twenties = "20-29", thirties = "30-39", forties = "40-49", fifties = "50-64", retired = "65-"
    var id: String { rawValue }
    var label: String {
        switch self {
        case .twenties: "20–29"
        case .thirties: "30–39"
        case .forties: "40–49"
        case .fifties: "50–64"
        case .retired: "65 and over"
        }
    }

    func contains(_ age: Int) -> Bool {
        let parts = rawValue.split(separator: "-", omittingEmptySubsequences: false).map { Int($0) }
        let low = parts.first.flatMap { $0 } ?? 0
        let high = parts.count > 1 ? (parts[1] ?? Int.max) : Int.max
        return age >= low && age <= high
    }
}

enum HouseholdKind: String, CaseIterable, Identifiable {
    case alone, couple, family, sharers, retired
    var id: String { rawValue }
    var label: String {
        switch self {
        case .alone: "Lives alone"
        case .couple: "A couple"
        case .family: "A family"
        case .sharers: "Shares a home"
        case .retired: "Retired household"
        }
    }
}

enum WorkKind: String, CaseIterable, Identifiable {
    case working, home, none, retired, student
    var id: String { rawValue }
    var label: String {
        switch self {
        case .working: "Working"
        case .home: "Works from home"
        case .none: "No job"
        case .retired: "Retired"
        case .student: "Student"
        }
    }
}

enum MoneyBand: String, CaseIterable, Identifiable {
    case short, ok, comfortable
    var id: String { rawValue }

    init(days: Int) {
        self = days < 14 ? .short : days <= 60 ? .ok : .comfortable
    }

    var label: String {
        switch self {
        case .short: "Short of money"
        case .ok: "Getting by"
        case .comfortable: "Comfortable"
        }
    }

    var shortLabel: String {
        switch self {
        case .short: "Short"
        case .ok: "OK"
        case .comfortable: "Comfortable"
        }
    }

    var symbol: String {
        switch self {
        case .short: "exclamationmark.triangle"
        case .ok: "equal.circle"
        case .comfortable: "checkmark.seal"
        }
    }
}

enum SortOrder: String, CaseIterable, Identifiable {
    case name, age, pay, money
    var id: String { rawValue }
    var label: String {
        switch self {
        case .name: "Name"
        case .age: "Age"
        case .pay: "Pay"
        case .money: "Savings"
        }
    }
}

enum Goal: String, CaseIterable {
    case security, money, time, people
    var label: String {
        switch self {
        case .security: "Security for the household"
        case .money: "More money"
        case .time: "More free time"
        case .people: "More time with people"
        }
    }
}

// MARK: Searching

/// The filters of `GET /mp/minds/people`, all optional and combined.
struct PeopleFilters: Hashable {
    var gender: Gender?
    var age: AgeBand?
    var household: HouseholdKind?
    var work: WorkKind?
    var money: MoneyBand?
    var sort: SortOrder = .name

    var isEmpty: Bool { gender == nil && age == nil && household == nil && work == nil && money == nil }

    /// Each filter as a token in the search field.
    var tokens: [FilterToken] {
        var out: [FilterToken] = []
        if let gender { out.append(.gender(gender)) }
        if let age { out.append(.age(age)) }
        if let household { out.append(.household(household)) }
        if let work { out.append(.work(work)) }
        if let money { out.append(.money(money)) }
        return out
    }

    /// The filters left once tokens are removed from the field (or added from its suggestions).
    func with(tokens: [FilterToken]) -> PeopleFilters {
        var f = PeopleFilters(sort: sort)
        for token in tokens {
            switch token {
            case .gender(let v): f.gender = v
            case .age(let v): f.age = v
            case .household(let v): f.household = v
            case .work(let v): f.work = v
            case .money(let v): f.money = v
            }
        }
        return f
    }
}

enum FilterToken: Hashable, Identifiable {
    case gender(Gender)
    case age(AgeBand)
    case household(HouseholdKind)
    case work(WorkKind)
    case money(MoneyBand)

    var id: String {
        switch self {
        case .gender(let v): "gender:\(v.rawValue)"
        case .age(let v): "age:\(v.rawValue)"
        case .household(let v): "household:\(v.rawValue)"
        case .work(let v): "work:\(v.rawValue)"
        case .money(let v): "money:\(v.rawValue)"
        }
    }

    var label: String {
        switch self {
        case .gender(let v): v.label
        case .age(let v): v.label
        case .household(let v): v.label
        case .work(let v): v.label
        case .money(let v): v.label
        }
    }

    var symbol: String {
        switch self {
        case .gender: "person"
        case .age: "calendar"
        case .household: "house"
        case .work: "briefcase"
        case .money: "banknote"
        }
    }
}

struct PeopleQuery: Hashable {
    var town: String
    var text: String = ""
    var filters = PeopleFilters()
    var offset = 0
}

// MARK: Errors

/// The server's `{ "error": "Words for a person.", "code"?: "short_code" }`, with its status.
struct MindsError: LocalizedError {
    var status: Int
    var message: String
    var code: String?
    var retryAfter: Int?

    var errorDescription: String? { message }

    static func words(for status: Int) -> String {
        switch status {
        case 401: "Not signed in."
        case 403: "That isn't allowed."
        case 404: "They aren't there any more."
        case 409: "Someone else got there first."
        case 429: "One thing at a time. Try again in a moment."
        case 503: "The town isn't running right now. Try again in a moment."
        default: "The server answered \(status)."
        }
    }
}

// MARK: The service

/// Every route under `/mp/minds`. The app talks to this and never to the network directly, so the sample town can
/// stand in for the server.
protocol MindsService: AnyObject {
    /// Whether this is the bundled sample (no server, no other players).
    var isSample: Bool { get }
    func towns() async throws -> [MindsTown]
    func people(_ query: PeopleQuery) async throws -> PeoplePage
    func person(_ id: Int, town: String) async throws -> Person
    func partners() async throws -> PartnersAnswer
    func partner(_ id: String) async throws -> Partner
    func extract(_ person: Int, town: String) async throws -> ExtractAnswer
    func release(_ id: String) async throws
    func messages(_ partner: String) async throws -> ConversationAnswer
    func send(_ partner: String, text: String?, choice: String?) async throws -> ConversationAnswer
    func decide(_ partner: String, card: String, approve: Bool) async throws -> CardAnswer
    func awake(town: String) async throws -> [AwakeEntry]
}

/// The server: JSON with the `pl_session` cookie and no `Origin` header, as every `/mp` route wants.
final class LiveMinds: MindsService {
    let origin: URL
    let cookie: String
    var isSample: Bool { false }

    init(origin: URL, cookie: String) {
        self.origin = origin
        self.cookie = cookie
    }

    func towns() async throws -> [MindsTown] {
        let answer: TownsAnswer = try await call("GET", "towns")
        return answer.towns
    }

    func people(_ q: PeopleQuery) async throws -> PeoplePage {
        var query: [(String, String)] = [("town", q.town)]
        let text = q.text.trimmingCharacters(in: .whitespaces)
        if !text.isEmpty { query.append(("q", text)) }
        if let v = q.filters.gender { query.append(("gender", v.rawValue)) }
        if let v = q.filters.age { query.append(("age", v.rawValue)) }
        if let v = q.filters.household { query.append(("household", v.rawValue)) }
        if let v = q.filters.work { query.append(("work", v.rawValue)) }
        if let v = q.filters.money { query.append(("money", v.rawValue)) }
        if q.filters.sort != .name { query.append(("sort", q.filters.sort.rawValue)) }
        if q.offset > 0 { query.append(("offset", String(q.offset))) }
        return try await call("GET", "people", query: query)
    }

    func person(_ id: Int, town: String) async throws -> Person {
        try await call("GET", "people/\(id)", query: [("town", town)])
    }

    func partners() async throws -> PartnersAnswer {
        try await call("GET", "partners")
    }

    func partner(_ id: String) async throws -> Partner {
        let answer: PartnerAnswer = try await call("GET", "partners/\(id)")
        return answer.partner
    }

    func extract(_ person: Int, town: String) async throws -> ExtractAnswer {
        struct Body: Encodable { var town: String; var person: Int }
        return try await call("POST", "partners", body: Body(town: town, person: person))
    }

    func release(_ id: String) async throws {
        let _: Empty = try await call("DELETE", "partners/\(id)")
    }

    func messages(_ partner: String) async throws -> ConversationAnswer {
        try await call("GET", "partners/\(partner)/messages")
    }

    func send(_ partner: String, text: String?, choice: String?) async throws -> ConversationAnswer {
        struct Body: Encodable { var text: String?; var choice: String? }
        return try await call("POST", "partners/\(partner)/messages", body: Body(text: text, choice: choice))
    }

    func decide(_ partner: String, card: String, approve: Bool) async throws -> CardAnswer {
        struct Body: Encodable { var approve: Bool }
        return try await call("POST", "partners/\(partner)/cards/\(card)", body: Body(approve: approve))
    }

    func awake(town: String) async throws -> [AwakeEntry] {
        let answer: AwakeAnswer = try await call("GET", "awake", query: [("town", town)])
        return answer.awake
    }

    // MARK: The one request

    private struct Empty: Decodable {}
    /// The server's error body.
    private struct Problem: Decodable { var error: String?; var code: String?; var retryAfter: Int? }
    private struct NoBody: Encodable {}

    private func call<T: Decodable>(_ method: String, _ path: String, query: [(String, String)] = []) async throws -> T {
        try await call(method, path, query: query, body: Optional<NoBody>.none)
    }

    private func call<T: Decodable, B: Encodable>(_ method: String, _ path: String, query: [(String, String)] = [],
                                                  body: B?) async throws -> T {
        var components = URLComponents(url: origin.appending(path: "mp/minds/\(path)"), resolvingAgainstBaseURL: false)!
        if !query.isEmpty {
            // Town keys are `seed=…&width=…`: every value is escaped strictly, so its `=`, `&` and `+` stay its own.
            components.percentEncodedQuery = query.map { "\($0.0)=\(Self.escape($0.1))" }.joined(separator: "&")
        }
        var request = URLRequest(url: components.url!)
        request.httpMethod = method
        request.setValue(cookie, forHTTPHeaderField: "Cookie")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.cachePolicy = .reloadIgnoringLocalCacheData
        // The model can take a while to answer.
        request.timeoutInterval = 90
        if let body {
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            request.httpBody = try JSONEncoder().encode(body)
        }

        let (data, response) = try await URLSession.shared.data(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        guard (200..<300).contains(status) else {
            let problem = try? JSONDecoder().decode(Problem.self, from: data)
            throw MindsError(status: status, message: problem?.error ?? MindsError.words(for: status),
                             code: problem?.code, retryAfter: problem?.retryAfter)
        }
        if T.self == Empty.self, let empty = Empty() as? T { return empty }
        return try JSONDecoder().decode(T.self, from: data)
    }

    private static let unreserved = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")

    private static func escape(_ value: String) -> String {
        value.addingPercentEncoding(withAllowedCharacters: unreserved) ?? value
    }
}

import Foundation

/// A small town that comes with the app and answers as the server would: a dozen of Lanternport's people, and a
/// narrator that carries out a handful of commands ("go to the store", "go for a walk", "work longer hours"…). It's what "Look Around First" and the HIG tour
/// play with, so neither needs a server. Nothing here is the sim: the figures are written by hand.
final class SampleMinds: MindsService {
    var isSample: Bool { true }

    static let townKey = "seed=lanternport&width=224&height=192&waterFraction=0.18&riverCount=1&townRadius=0.45&roadDensity=0.95&buildingDensity=0.9&innerCity=0.6&towerFloors=12"
    static let townName = "Lanternport"

    private var people: [Person]
    private var partnersByID: [String: Partner] = [:]
    private var order: [String] = []
    private var conversations: [String: [Message]] = [:]
    private var counter = 0
    private var minutes = 12 * 60 + 4

    init() {
        people = Self.makePeople()
    }

    // MARK: The routes

    func towns() async throws -> [MindsTown] {
        try await beat(0.3)
        let possessed = 1 + partnersByID.count
        return [
            MindsTown(key: Self.townKey, name: Self.townName, people: people.count, possessed: possessed, running: true),
            MindsTown(key: "seed=juniper-falls", name: "Juniper Falls", people: 325, possessed: 0, running: false),
        ]
    }

    func people(_ q: PeopleQuery) async throws -> PeoplePage {
        try await beat(0.25)
        guard q.town == Self.townKey else { throw notRunning }
        let f = q.filters
        let text = q.text.trimmingCharacters(in: .whitespaces)
        var found = people.map(current).filter { p in
            (text.isEmpty || p.name.localizedCaseInsensitiveContains(text))
                && (f.gender == nil || p.gender == f.gender?.rawValue)
                && (f.age == nil || f.age!.contains(p.age))
                && (f.household == nil || p.householdKind == f.household?.rawValue)
                && (f.work == nil || Self.workKind(p) == f.work)
                && (f.money == nil || p.moneyBand == f.money)
        }
        switch f.sort {
        case .name: found.sort { $0.name < $1.name }
        case .age: found.sort { $0.age < $1.age }
        case .pay: found.sort { ($0.work?.pay ?? 0) > ($1.work?.pay ?? 0) }
        case .money: found.sort { ($0.money ?? 0) > ($1.money ?? 0) }
        }
        let page = Array(found.dropFirst(q.offset).prefix(50))
        let next = q.offset + 50 < found.count ? q.offset + 50 : nil
        return PeoplePage(total: found.count, offset: q.offset, next: next, people: page)
    }

    func person(_ id: Int, town: String) async throws -> Person {
        try await beat(0.3)
        guard var p = people.first(where: { $0.id == id }).map(current) else { throw noSuchPerson }
        p.today = Self.today(for: p)
        return p
    }

    func partners() async throws -> PartnersAnswer {
        try await beat(0.3)
        return PartnersAnswer(limit: 3, partners: order.compactMap { partnersByID[$0] })
    }

    func partner(_ id: String) async throws -> Partner {
        try await beat(0.2)
        guard let p = partnersByID[id] else { throw noSuchPerson }
        return p
    }

    func possess(_ id: Int, town: String) async throws -> PossessAnswer {
        try await beat(1.0)
        guard let person = people.first(where: { $0.id == id }).map(current) else { throw noSuchPerson }
        if person.role == "child" {
            throw MindsError(status: 403, message: "Children can't be possessed.", code: "child")
        }
        if person.taken || person.mine {
            throw MindsError(status: 409, message: "\(person.first) is already possessed.", code: "taken")
        }
        if partnersByID.count >= 3 {
            throw MindsError(status: 409, message: "You already possess three people. Let one go to possess someone new.", code: "limit")
        }
        let partner = Self.partner(from: person)
        partnersByID[partner.id] = partner
        order.append(partner.id)
        let opening = [
            message("You are \(person.name), \(person.age). \(person.doing ?? "You're out and about."). The air smells of the harbour, and your purse feels light.",
                    facts: [Fact(says: person.doing ?? "Out and about", how: "sim"),
                            Fact(says: "Household money: \(dollars(person.money ?? 0)), \(person.moneyDays ?? 0) days of income", how: "sim")],
                    choices: choices),
        ]
        conversations[partner.id] = opening
        return PossessAnswer(partner: partner, messages: opening)
    }

    func release(_ id: String) async throws {
        try await beat(0.4)
        partnersByID[id] = nil
        order.removeAll { $0 == id }
        conversations[id] = nil
    }

    func messages(_ id: String) async throws -> ConversationAnswer {
        try await beat(0.2)
        guard let partner = partnersByID[id] else { throw noSuchPerson }
        return ConversationAnswer(messages: conversations[id] ?? [], partner: partner)
    }

    func send(_ id: String, text: String?, choice: String?) async throws -> ConversationAnswer {
        guard var partner = partnersByID[id] else { throw noSuchPerson }
        // The narrator's second or two, so "it's coming" shows.
        try await beat(1.0)
        let label = choice.flatMap { c in conversations[id]?.last?.choices?.first(where: { $0.id == c })?.label }
        let mine = message("you", label ?? text ?? "", from: "you")
        let reply = narrate(&partner, command: choice ?? text ?? "")
        partnersByID[id] = partner
        conversations[id, default: []].append(mine)
        conversations[id, default: []].append(reply)
        return ConversationAnswer(messages: [mine, reply], partner: partner)
    }

    func others(town: String) async throws -> [OtherEntry] {
        try await beat(0.3)
        guard town == Self.townKey else { return [] }
        var list = [OtherEntry(name: "Wren Okafor", doing: "Opening the bakery", player: "Rosa",
                               money: "Comfortable", happiness: "Content", mine: false, at: [96, 70])]
        for id in order {
            guard let p = partnersByID[id] else { continue }
            list.append(OtherEntry(name: p.name, doing: p.doing, player: "You", money: p.moneyBand?.shortLabel ?? "",
                                   happiness: p.happiness?.band, mine: true, at: p.at))
        }
        return list
    }

    // MARK: The narrator

    /// What a typed line or a picked suggestion does: a command the sim carries out at once (or can't), or a question.
    private func narrate(_ partner: inout Partner, command: String) -> Message {
        let said = command.lowercased()
        let place = partner.work?.place ?? "work"
        func has(_ words: String...) -> Bool { words.contains { said.contains($0) } }

        if has("look") {
            return message("You look around. Quay Street is busy: gulls on the railings, a queue outside Okafor's Bakery, Rosa's Café across the road with its chalkboard out.",
                           facts: [Fact(says: "Shops near you: Rosa's Café (4 minutes), Okafor's Bakery (6 minutes)", how: "sim"),
                                   Fact(says: "Wren Okafor is possessed by Rosa", how: "sim")],
                           choices: choices)
        }
        if has("store", "shop", "rosa", "café", "cafe", "do:go_to") {
            partner.doing = "Walking to Rosa's Café"
            nudge(&partner, "money", 1)
            return message("You pull on your coat and head for Rosa's Café, four minutes away. It's the cheapest near home.",
                           facts: [Fact(says: "Rosa's Café: 6% cheaper than most shops in town", how: "sim")],
                           did: Did(act: "go_to", place: 3, label: "Go to Rosa's Café", ok: true, what: "Off to Rosa's Café."),
                           choices: choices)
        }
        if has("walk", "outside", "do:walk") {
            partner.doing = "Out for a walk by the river"
            nudge(&partner, "mood", 4)
            return message("You step outside and take the river path. The wind's up, and it's good to be out.",
                           did: Did(act: "walk", place: nil, label: "Go for a walk", ok: true, what: "Out for a walk."),
                           choices: choices)
        }
        if has("home", "back", "do:go_home") {
            partner.doing = "Walking home"
            nudge(&partner, "time", 3)
            return message("You turn for home. The kettle's waiting.",
                           did: Did(act: "go_home", place: nil, label: "Go home", ok: true, what: "Heading home."),
                           choices: choices)
        }
        if has("raise") {
            return message("You ask at \(place) about a raise. The manager winces: it's been a slow month.",
                           facts: [Fact(says: "\(place): takings down 8% this month", how: "sim")],
                           did: Did(act: "ask_raise", place: nil, label: "Ask for a raise", ok: false,
                                    what: "Business at \(place) has been slow this month."),
                           choices: choices)
        }
        if has("longer", "hours", "more work") {
            let more = (partner.pay ?? 30000) / 4
            partner.pay = (partner.pay ?? 0) + more
            partner.work?.pay = partner.pay
            nudge(&partner, "money", 9, note: "\(dollars(partner.pay ?? 0)) a year")
            nudge(&partner, "time", -8, note: "10 more hours at work each week")
            return message("You tell \(place) you'll take the extra shifts. More pay, fewer evenings.",
                           facts: [Fact(says: "Pay at \(place): now \(dollars(partner.pay ?? 0)) a year", how: "sim")],
                           did: Did(act: "extra_hours", place: nil, label: "Work longer hours", ok: true,
                                    what: "Ten more hours a week, a quarter more pay."),
                           choices: choices)
        }
        if has("job") {
            return message("You look at the job board in the library. Nobody in Lanternport is hiring this week.",
                           did: Did(act: "change_job", place: nil, label: "Find a better job", ok: false,
                                    what: "Nobody's hiring right now."),
                           choices: choices)
        }
        if has("save") {
            nudge(&partner, "security", 5)
            return message("You put the café money in the jar. The household will spend a fifth less for a while.",
                           did: Did(act: "save_more", place: nil, label: "Save more", ok: true, what: "Spending a fifth less."),
                           choices: choices)
        }
        if has("money", "afford", "savings") {
            return message("You've \(dollars(partner.money ?? 0)) put by: about \(partner.moneyDays ?? 0) days if the pay stopped.",
                           facts: [Fact(says: "Household money: \(dollars(partner.money ?? 0))", how: "sim")],
                           choices: choices)
        }
        return message("You think about that, but nothing comes of it. Try telling yourself what to do: go somewhere, work, save.",
                       choices: choices)
    }

    private func nudge(_ partner: inout Partner, _ key: String, _ by: Int, note: String? = nil) {
        guard var happiness = partner.happiness else { return }
        if let k = happiness.parts.firstIndex(where: { $0.key == key }) {
            happiness.parts[k].score = max(0, min(100, happiness.parts[k].score + by))
            if let note { happiness.parts[k].note = note }
        }
        happiness.score = happiness.parts.isEmpty ? happiness.score
            : happiness.parts.map(\.score).reduce(0, +) / happiness.parts.count
        happiness.band = Self.band(happiness.score)
        partner.happiness = happiness
    }

    // MARK: Pieces

    private var choices: [Choice] {
        [Choice(id: "do:go_to:3", label: "Go to Rosa's Café"),
         Choice(id: "do:walk", label: "Go for a walk"),
         Choice(id: "look", label: "Look around")]
    }

    private func message(_ text: String, from: String = "narrator", facts: [Fact] = [], did: Did? = nil,
                         choices: [Choice]? = nil) -> Message {
        counter += 1
        minutes += 1
        return Message(id: "m_\(counter)", from: from, text: text, at: ISO8601DateFormatter().string(from: .now),
                       clock: Self.clock(minutes), facts: facts, did: did, choices: choices)
    }

    /// A person as they are now: whether they're one of yours.
    private func current(_ p: Person) -> Person {
        var p = p
        if partnersByID.values.contains(where: { $0.person == p.id }) {
            p.mine = true
            p.possessable = false
            p.whyNot = "Already yours"
        }
        return p
    }

    private func beat(_ seconds: Double) async throws {
        try await Task.sleep(for: .milliseconds(Int(seconds * 1000 * Presentation.slow)))
    }

    private var notRunning: MindsError {
        MindsError(status: 503, message: "Juniper Falls isn't running right now.", code: "not_running")
    }

    private var noSuchPerson: MindsError {
        MindsError(status: 404, message: "They aren't there any more.", code: nil)
    }

    private static func clock(_ minutes: Int) -> String {
        let h = minutes / 60 % 24, m = minutes % 60
        return String(format: "%d:%02d %@", h % 12 == 0 ? 12 : h % 12, m, h < 12 ? "AM" : "PM")
    }

    private static func band(_ score: Int) -> String {
        score >= 75 ? "Thriving" : score >= 60 ? "Content" : score >= 40 ? "Getting by" : "Struggling"
    }

    private static func workKind(_ p: Person) -> WorkKind {
        if p.role == "retiree" { return .retired }
        if p.role == "child" { return .student }
        guard let work = p.work else { return .none }
        return work.place == "Home" ? .home : .working
    }

    private static func today(for p: Person) -> [DayStep] {
        if let work = p.work, work.place != "Home" {
            return [DayStep(clock: "7:42 am", what: "Off to work at \(work.place)", done: true),
                    DayStep(clock: "12:10 pm", what: "Lunch at Rosa's Café", done: false),
                    DayStep(clock: "5:30 pm", what: "Home", done: false),
                    DayStep(clock: "7:15 pm", what: "To the Lantern Arms", done: false)]
        }
        return [DayStep(clock: "9:30 am", what: "To the market on Quay Street", done: true),
                DayStep(clock: "1:00 pm", what: "A walk by the river", done: false),
                DayStep(clock: "6:00 pm", what: "Home for supper", done: false)]
    }

    private static func partner(from p: Person) -> Partner {
        let moneyScore = min(90, max(20, (p.work?.pay ?? 15000) / 900))
        let security = min(95, max(10, (p.moneyDays ?? 10) * 1))
        let parts = [
            Happiness.Part(key: "money", label: "Money", score: moneyScore,
                           note: p.work?.pay.map { "\(dollars($0)) a year" } ?? "No pay"),
            Happiness.Part(key: "security", label: "Security", score: security, note: "\(p.moneyDays ?? 0) days put by"),
            Happiness.Part(key: "work", label: "Work", score: p.work == nil ? 35 : 64, note: p.work?.place ?? "No job"),
            Happiness.Part(key: "time", label: "Time", score: 58, note: "About 4 free hours a day"),
            Happiness.Part(key: "people", label: "People", score: 61, note: p.household),
            Happiness.Part(key: "mood", label: "Mood", score: 55, note: "A bit tired"),
        ]
        let score = parts.map(\.score).reduce(0, +) / parts.count
        return Partner(id: UUID().uuidString.lowercased(), town: SampleMinds.townKey, townName: SampleMinds.townName,
                       person: p.id, name: p.name, first: p.first, gender: p.gender, pronouns: p.pronouns, age: p.age,
                       stage: "possessed",
                       money: p.money, moneyDays: p.moneyDays, pay: p.work?.pay, work: p.work,
                       happiness: Happiness(score: score, band: band(score), parts: parts),
                       doing: p.doing, clock: "12:04 PM", at: p.at,
                       since: ISO8601DateFormatter().string(from: .now), model: nil)
    }

    // MARK: The town's people

    private static func makePeople() -> [Person] {
        let she = Pronouns(subject: "she", object: "her", possessive: "her")
        let he = Pronouns(subject: "he", object: "him", possessive: "his")
        func p(_ id: Int, _ name: String, _ gender: String, _ age: Int, role: String = "adult",
               _ household: String, _ kind: String, work: Work?, money: Int, days: Int, doing: String,
               taken: Bool = false) -> Person {
            let pronouns = gender == "woman" ? she : gender == "man" ? he : .they
            let child = role == "child"
            return Person(town: townKey, id: id, name: name, first: String(name.split(separator: " ").first ?? ""),
                          gender: gender, pronouns: pronouns, age: age, role: role, household: household,
                          householdKind: kind, work: work, money: money, moneyDays: days, doing: doing,
                          at: [Double(40 + id * 7 % 140), Double(30 + id * 13 % 130)], taken: taken, mine: false,
                          possessable: !child && !taken,
                          whyNot: child ? "Children can't be possessed" : taken ? "Possessed by Rosa" : nil, today: nil)
        }
        return [
            p(417, "Nora Pell", "woman", 34, "Lives with a partner and two children", "family",
              work: Work(place: "Mill Street Books", kind: "Shop", pay: 37310), money: 4812, days: 31,
              doing: "Walking to Rosa's Café for lunch"),
            p(102, "Arlo Finch", "man", 27, "Lives alone", "alone",
              work: Work(place: "Harbour Fish Co.", kind: "Workshop", pay: 31200), money: 640, days: 7,
              doing: "Gutting the morning's catch"),
            p(233, "Sam Okoro", "nonbinary", 41, "Shares a flat with two friends", "sharers",
              work: Work(place: "Home", kind: "Works from home", pay: 52400), money: 9100, days: 63,
              doing: "On a call at the kitchen table"),
            p(318, "Edith Marsh", "woman", 71, role: "retiree", "Lives with her husband", "retired",
              work: nil, money: 22300, days: 180, doing: "Feeding the ducks by the quay"),
            p(359, "Theo Brand", "man", 38, "Lives with his wife", "couple",
              work: Work(place: "Lanternport School", kind: "School", pay: 44800), money: 3100, days: 25,
              doing: "Teaching year five"),
            p(377, "Maya Ruiz", "woman", 29, "Lives alone", "alone",
              work: Work(place: "Rosa's Café", kind: "Shop", pay: 26500), money: 410, days: 6,
              doing: "Serving the lunch rush"),
            p(401, "Iris Kade", "woman", 45, "Lives with her two children", "family",
              work: nil, money: 900, days: 11, doing: "Looking at the job board in the library"),
            p(455, "Wren Okafor", "woman", 36, "Lives with her partner", "couple",
              work: Work(place: "Okafor's Bakery", kind: "Shop", pay: 48000), money: 12800, days: 97,
              doing: "Opening the bakery", taken: true),
            p(488, "Felix Hart", "man", 52, "Lives with his partner and a teenager", "family",
              work: Work(place: "Quayside Offices", kind: "Office", pay: 61200), money: 15400, days: 92,
              doing: "In a meeting"),
            p(512, "Juno Pell", "woman", 9, role: "child", "Lives with her parents and her brother", "family",
              work: nil, money: 4812, days: 31, doing: "At school"),
            p(540, "Ravi Shah", "man", 23, "Shares a house with three others", "sharers",
              work: Work(place: "Lantern Hardware", kind: "Shop", pay: 24900), money: 220, days: 3,
              doing: "Stacking paint tins"),
            p(566, "Lena Voss", "woman", 58, "Lives alone", "alone",
              work: Work(place: "Lanternport Clinic", kind: "Civic", pay: 57300), money: 7700, days: 49,
              doing: "Seeing her two o'clock"),
        ]
    }
}

/// "$4,812": whole dollars, in the user's locale's way of grouping.
func dollars(_ value: Int) -> String {
    value.formatted(.currency(code: "USD").precision(.fractionLength(0)))
}

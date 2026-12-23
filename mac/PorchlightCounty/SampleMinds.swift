import Foundation

/// A small town that comes with the app and answers as the server would: a dozen of Lanternport's people, a canned
/// revelation with proofs and goals, and canned replies and cards. It's what "Look Around First" and the HIG tour
/// play with, so neither needs a server. Nothing here is the sim: the figures are written by hand.
final class SampleMinds: MindsService {
    var isSample: Bool { true }

    static let townKey = "seed=lanternport&width=224&height=192&waterFraction=0.18&riverCount=1&townRadius=0.45&roadDensity=0.95&buildingDensity=0.9&innerCity=0.6&towerFloors=12"
    static let townName = "Lanternport"

    private var people: [Person]
    private var partnersByID: [String: Partner] = [:]
    private var order: [String] = []
    private var conversations: [String: [Message]] = [:]
    private var proofsGiven: [String: [String]] = [:]
    private var cooldownUntil: [String: Date] = [:]
    private var counter = 0
    private var minutes = 12 * 60 + 4

    init() {
        people = Self.makePeople()
    }

    // MARK: The routes

    func towns() async throws -> [MindsTown] {
        try await beat(0.3)
        let awake = 1 + partnersByID.count
        return [
            MindsTown(key: Self.townKey, name: Self.townName, people: people.count, awake: awake, running: true),
            MindsTown(key: "seed=juniper-falls", name: "Juniper Falls", people: 325, awake: 0, running: false),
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
        guard var p = partnersByID[id] else { throw noSuchPerson }
        p.cooldown = max(0, Int((cooldownUntil[id]?.timeIntervalSinceNow ?? 0).rounded(.up)))
        return p
    }

    func extract(_ id: Int, town: String) async throws -> ExtractAnswer {
        try await beat(1.0)
        guard let person = people.first(where: { $0.id == id }).map(current) else { throw noSuchPerson }
        if person.role == "child" {
            throw MindsError(status: 403, message: "Children can't be woken.", code: "child")
        }
        if person.taken || person.mine {
            throw MindsError(status: 409, message: "\(person.first) is already awake with someone.", code: "taken")
        }
        if partnersByID.count >= 3 {
            throw MindsError(status: 409, message: "You already have three partners. Release one to wake someone new.", code: "limit")
        }
        let partner = Self.partner(from: person)
        partnersByID[partner.id] = partner
        order.append(partner.id)
        let opening = [
            message("town", "You've reached \(person.first). \(person.doing ?? "They're out and about.")"),
            message("them", "Oh! Sorry, were you talking to me? I'm in a bit of a hurry.",
                    facts: [Fact(says: person.doing ?? "Out and about", how: "sim")],
                    choices: proofChoices(for: person, given: [])),
        ]
        conversations[partner.id] = opening
        return ExtractAnswer(partner: partner, messages: opening)
    }

    func release(_ id: String) async throws {
        try await beat(0.4)
        partnersByID[id] = nil
        order.removeAll { $0 == id }
        conversations[id] = nil
        proofsGiven[id] = nil
    }

    func messages(_ id: String) async throws -> ConversationAnswer {
        try await beat(0.2)
        guard let partner = partnersByID[id] else { throw noSuchPerson }
        return ConversationAnswer(messages: conversations[id] ?? [], partner: partner)
    }

    func send(_ id: String, text: String?, choice: String?) async throws -> ConversationAnswer {
        guard var partner = partnersByID[id], let person = people.first(where: { $0.id == partner.person }) else {
            throw noSuchPerson
        }
        // The model's few seconds, so the typing indicator shows.
        try await beat(1.4)
        let label = choice.flatMap { c in conversations[id]?.last?.choices?.first(where: { $0.id == c })?.label }
        let mine = message("you", label ?? text ?? "")
        var replies: [Message] = []

        if !partner.isAwake {
            replies = revelation(&partner, person: person, choice: choice)
        } else if partner.goal == nil {
            replies = agreeGoal(&partner, choice: choice, text: text)
        } else {
            replies = conversation(&partner, person: person, choice: choice, text: text ?? label ?? "")
        }
        partnersByID[id] = partner
        conversations[id, default: []].append(mine)
        conversations[id, default: []].append(contentsOf: replies)
        return ConversationAnswer(messages: [mine] + replies, partner: partner)
    }

    func decide(_ id: String, card cardID: String, approve: Bool) async throws -> CardAnswer {
        guard var partner = partnersByID[id], var list = conversations[id],
              let k = list.firstIndex(where: { $0.card?.id == cardID }), var card = list[k].card else { throw noSuchPerson }
        try await beat(1.0)
        guard card.state == "open" else {
            return CardAnswer(messages: [], card: card, partner: partner)
        }
        if approve, let until = cooldownUntil[id], until > .now {
            let left = Int(until.timeIntervalSinceNow.rounded(.up))
            throw MindsError(status: 429, message: "One plan at a time: \(partner.first) can take on another in \(left) seconds.",
                             code: "cooldown", retryAfter: left)
        }
        var replies: [Message] = []
        if approve {
            card.state = "done"
            apply(card, to: &partner)
            partner.trust = min(100, partner.trust + 6)
            cooldownUntil[id] = .now.addingTimeInterval(120)
            partner.cooldown = 120
            replies.append(message("town", Self.townLine(for: card, partner: partner)))
            replies.append(message("them", "Done. I'll tell you how it goes.",
                                   choices: askChoices))
        } else {
            card.state = "declined"
            replies.append(message("them", "Fair enough. We'll think of something else.", choices: askChoices))
        }
        list[k].card = card
        list.append(contentsOf: replies)
        conversations[id] = list
        partnersByID[id] = partner
        return CardAnswer(messages: replies, card: card, partner: partner)
    }

    func awake(town: String) async throws -> [AwakeEntry] {
        try await beat(0.3)
        guard town == Self.townKey else { return [] }
        var list = [AwakeEntry(name: "Wren Okafor", doing: "Opening the bakery", player: "Rosa",
                               money: "Comfortable", happiness: "Content", mine: false)]
        for id in order {
            guard let p = partnersByID[id] else { continue }
            list.append(AwakeEntry(name: p.name, doing: p.doing, player: "You", money: p.moneyBand?.shortLabel ?? "",
                                   happiness: p.happiness?.band, mine: true))
        }
        return list
    }

    // MARK: The revelation

    private func revelation(_ partner: inout Partner, person: Person, choice: String?) -> [Message] {
        guard let choice, choice.hasPrefix("proof:") else {
            return [message("them", "That's the sort of thing anyone could say. If you know me, tell me something only I'd know.",
                            choices: proofChoices(for: person, given: given(partner.id)))]
        }
        var proofs = partner.proofs ?? Proofs(given: 0, needed: 2)
        proofsGiven[partner.id, default: []].append(choice)
        proofs.given += 1
        partner.proofs = proofs
        partner.trust = min(100, partner.trust + 10)
        let fact = Self.proofFact(choice, person: person)
        if proofs.given < proofs.needed {
            return [message("them", "How could you know that? Lucky guess. Go on, then: what else?",
                            facts: [Fact(says: fact, how: "sim")],
                            choices: proofChoices(for: person, given: given(partner.id)))]
        }
        partner.stage = "awake"
        return [
            message("them", "Nobody knows that. Not even me, not to the minute… So the town isn't real. And you can see all of it.",
                    facts: [Fact(says: fact, how: "sim")]),
            message("them", "All right. If you can see more than I can, help me. What should we go after?",
                    choices: [
                        Choice(id: "goal:security", label: "Security for your household"),
                        Choice(id: "goal:money", label: "More money"),
                        Choice(id: "goal:time", label: "More free time"),
                        Choice(id: "goal:people", label: "More time with the people you love"),
                    ]),
        ]
    }

    private func agreeGoal(_ partner: inout Partner, choice: String?, text: String?) -> [Message] {
        guard let choice, choice.hasPrefix("goal:"), let goal = Goal(rawValue: String(choice.dropFirst(5))) else {
            return [message("them", "Pick one to start with. We can change it later.",
                            choices: conversations[partner.id]?.last?.choices)]
        }
        partner.goal = goal.rawValue
        let line: String = switch goal {
        case .security: "Security. Yes. I'd sleep better knowing we could last a few months."
        case .money: "Money, then. Let's see what's out there."
        case .time: "Time. I'd like an evening that's mine."
        case .people: "People. I've let a lot of friends drift."
        }
        return [message("them", line + " Ask me anything, or what I'd do.", choices: askChoices)]
    }

    // MARK: Working together

    private func conversation(_ partner: inout Partner, person: Person, choice: String?, text: String) -> [Message] {
        let lower = text.lowercased()
        if choice == "ask:plans" || ["earn", "hours", "more", "pay", "raise"].contains(where: { lower.contains($0) }) {
            return [message("them", "I could ask \(partner.work?.place ?? "work") for more hours. It'd cost me my evenings, though.",
                            facts: [Fact(says: "Pay at \(partner.work?.place ?? "work"): \(dollars(partner.pay ?? 0)) a year", how: "sim"),
                                    Fact(says: "\(partner.moneyDays ?? 0) days of income put by", how: "sim")],
                            card: card(.extraHours, partner: partner))]
        }
        if choice == "ask:money" || lower.contains("save") {
            return [message("them", "We've \(dollars(partner.money ?? 0)) put by. That's about \(partner.moneyDays ?? 0) days if the pay stopped.",
                            facts: [Fact(says: "Household money: \(dollars(partner.money ?? 0))", how: "sim")],
                            card: card(.saveMore, partner: partner))]
        }
        if choice == "ask:day" || lower.contains("day") || lower.contains("today") {
            let steps = Self.today(for: person)
            let next = steps.first { !$0.done }
            return [message("them", next.map { "Next I'm \($0.what.lowercased()) at \($0.clock)." } ?? "Nothing else planned today.",
                            facts: steps.map { Fact(says: "\($0.clock): \($0.what)", how: "sim") },
                            choices: askChoices)]
        }
        if lower.contains("home") {
            return [message("them", "I could head home now.", card: card(.goHome, partner: partner))]
        }
        return [message("them", "I'm not sure I can do that. Ask me what I'd do, and I'll tell you what's possible.",
                        choices: askChoices)]
    }

    private enum CardKind { case extraHours, saveMore, goHome }

    private func card(_ kind: CardKind, partner: Partner) -> Card {
        counter += 1
        let place = partner.work?.place ?? "work"
        switch kind {
        case .extraHours:
            let more = (partner.pay ?? 30000) / 4
            return Card(id: "c_\(counter)", act: "extra_hours", title: "Work longer hours",
                        detail: "Ask \(place) for 10 more hours a week.",
                        effects: [Effect(label: "Pay", value: "+\(dollars(more)) a year", good: true),
                                  Effect(label: "Free time", value: "−10 hours a week", good: false)],
                        state: "open", reason: nil)
        case .saveMore:
            return Card(id: "c_\(counter)", act: "save_more", title: "Save more",
                        detail: "Cook at home and skip the café for a while.",
                        effects: [Effect(label: "Savings", value: "+$60 a week", good: true),
                                  Effect(label: "Mood", value: "A little lower", good: false)],
                        state: "open", reason: nil)
        case .goHome:
            return Card(id: "c_\(counter)", act: "go_home", title: "Go home",
                        detail: "Head home now and skip the rest of today's errands.",
                        effects: [Effect(label: "Free time", value: "+2 hours today", good: true),
                                  Effect(label: "Errands", value: "Left for tomorrow", good: false)],
                        state: "open", reason: nil)
        }
    }

    private func apply(_ card: Card, to partner: inout Partner) {
        guard var happiness = partner.happiness else { return }
        func nudge(_ key: String, _ by: Int, note: String? = nil) {
            if let k = happiness.parts.firstIndex(where: { $0.key == key }) {
                happiness.parts[k].score = max(0, min(100, happiness.parts[k].score + by))
                if let note { happiness.parts[k].note = note }
            }
        }
        switch card.act {
        case "extra_hours":
            let more = (partner.pay ?? 30000) / 4
            partner.pay = (partner.pay ?? 0) + more
            partner.work?.pay = partner.pay
            nudge("money", 9, note: "\(dollars(partner.pay ?? 0)) a year")
            nudge("time", -8, note: "10 more hours at work each week")
            partner.doing = "Asking \(partner.work?.place ?? "work") about more hours"
        case "save_more":
            nudge("security", 5)
            nudge("mood", -2)
        case "go_home":
            nudge("time", 4)
            partner.doing = "Walking home"
        default: break
        }
        happiness.score = happiness.parts.isEmpty ? happiness.score
            : happiness.parts.map(\.score).reduce(0, +) / happiness.parts.count
        happiness.band = Self.band(happiness.score)
        partner.happiness = happiness
    }

    // MARK: Pieces

    private var askChoices: [Choice] {
        [Choice(id: "ask:plans", label: "What would you do?"),
         Choice(id: "ask:money", label: "How's the money?"),
         Choice(id: "ask:day", label: "What's your day like?")]
    }

    private func given(_ partner: String) -> [String] { proofsGiven[partner] ?? [] }

    private func proofChoices(for person: Person, given: [String]) -> [Choice] {
        let all = [
            Choice(id: "proof:leave", label: "You leave home at 7:42 every weekday."),
            Choice(id: "proof:money", label: "Your household has \(dollars(person.money ?? 0)) put by."),
            Choice(id: "proof:neighbour", label: "Your neighbour just came round the corner with a dog."),
        ]
        let left = all.filter { !given.contains($0.id) }
        return left.isEmpty ? all : left
    }

    private static func proofFact(_ choice: String, person: Person) -> String {
        switch choice {
        case "proof:leave": "Leaves home at 7:42 am on weekdays"
        case "proof:money": "Household money: \(dollars(person.money ?? 0))"
        default: "Ines Marlow turned onto Quay Street at 12:03 pm with her dog"
        }
    }

    private func message(_ from: String, _ text: String, facts: [Fact] = [], card: Card? = nil,
                         choices: [Choice]? = nil) -> Message {
        counter += 1
        minutes += 1
        let clock = Self.clock(minutes)
        return Message(id: "m_\(counter)", from: from, text: text, at: ISO8601DateFormatter().string(from: .now),
                       clock: clock, facts: facts, card: card, choices: choices)
    }

    /// A person as they are now: whether they're one of yours.
    private func current(_ p: Person) -> Person {
        var p = p
        if partnersByID.values.contains(where: { $0.person == p.id }) {
            p.mine = true
            p.extractable = false
            p.whyNot = "Already your partner"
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
        return String(format: "%d:%02d %@", h % 12 == 0 ? 12 : h % 12, m, h < 12 ? "am" : "pm")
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

    private static func townLine(for card: Card, partner: Partner) -> String {
        switch card.act {
        case "extra_hours": "\(partner.first) asked \(partner.work?.place ?? "work") for 10 more hours a week. They said yes."
        case "save_more": "\(partner.first) put the café money in the jar."
        case "go_home": "\(partner.first) set off for home."
        default: "\(partner.first) did as you agreed."
        }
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
                       stage: "told", proofs: Proofs(given: 0, needed: 2), goal: nil, trust: 30,
                       money: p.money, moneyDays: p.moneyDays, pay: p.work?.pay, work: p.work,
                       happiness: Happiness(score: score, band: band(score), parts: parts),
                       doing: p.doing, clock: "12:04 pm", at: p.at,
                       since: ISO8601DateFormatter().string(from: .now), model: nil, cooldown: 0)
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
                          extractable: !child && !taken,
                          whyNot: child ? "Children can't be woken" : taken ? "Awake with Rosa" : nil, today: nil)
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

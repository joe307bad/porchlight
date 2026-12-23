import SwiftUI

/// The iPhone's tabs.
enum MainTab: Hashable {
    case partners, people, awake, county
}

/// The sidebar's rows on an iPad and a Mac.
enum SidebarItem: Hashable {
    case partner(String)
    case people, awake, county
}

/// The extraction game's state: the towns, your partners, each conversation, and where the app is showing. One per
/// signed-in session (or the sample), made fresh when that changes.
@Observable
final class MindsStore {
    let service: any MindsService
    /// Called when the server says the session has ended.
    private let signedOut: () -> Void

    private(set) var towns: [MindsTown] = []
    private(set) var limit = 3
    private(set) var partners: [Partner] = []
    private(set) var loadedPartners = false
    private(set) var conversations: [String: [Message]] = [:]
    /// Partners whose message (or card) is with the server now.
    private(set) var busy: Set<String> = []
    var error: String?

    /// The town People and Awake show.
    var townKey: String?

    // Where the app is.
    var tab: MainTab = .partners
    var partnersPath: [String] = []
    var sidebar: SidebarItem? = .people
    /// The partner whose first conversation is open full screen.
    var revelation: String?
    /// Set as a person's card closes after waking them: the revelation opens once the card has gone.
    var pendingRevelation: String?

    init(service: any MindsService, signedOut: @escaping () -> Void) {
        self.service = service
        self.signedOut = signedOut
    }

    var town: MindsTown? { towns.first { $0.key == townKey } }
    var slotsLeft: Int { max(0, limit - partners.count) }

    func partner(_ id: String) -> Partner? { partners.first { $0.id == id } }

    // MARK: Going places

    func show(partner id: String) {
        tab = .partners
        partnersPath = [id]
        sidebar = .partner(id)
    }

    func showPeople() {
        tab = .people
        sidebar = .people
    }

    /// The k-th partner (⌘1 to ⌘3).
    func show(slot k: Int) {
        guard partners.indices.contains(k) else { return }
        show(partner: partners[k].id)
    }

    // MARK: Loading

    func refresh() async {
        await loadTowns()
        await loadPartners()
    }

    func loadTowns() async {
        do {
            towns = try await service.towns()
            if townKey == nil || town == nil {
                townKey = (towns.first { $0.running } ?? towns.first)?.key
            }
        } catch {
            handle(error)
        }
    }

    func loadPartners() async {
        do {
            let answer = try await service.partners()
            limit = answer.limit
            partners = answer.partners
            partners.forEach(noteCooldown)
            loadedPartners = true
            if case .some(.partner(let id)) = sidebar, partner(id) == nil { sidebar = .people }
            if sidebar == .people, let first = partners.first, !loadedSidebarOnce { sidebar = .partner(first.id) }
            loadedSidebarOnce = true
        } catch {
            handle(error)
        }
    }

    private var loadedSidebarOnce = false

    /// The conversation as the server has it. `quietly`: a background refresh, which says nothing if it fails.
    func loadConversation(_ id: String, quietly: Bool = false) async {
        do {
            let answer = try await service.messages(id)
            // Keep anything sent meanwhile.
            if !busy.contains(id) {
                let known = Set((conversations[id] ?? []).map(\.id))
                conversations[id] = answer.messages
                if !known.isEmpty { announce(answer.messages.filter { !known.contains($0.id) }) }
            }
            update(answer.partner)
        } catch {
            if !quietly { handle(error) } else if let e = error as? MindsError, e.status == 401 { handle(error) }
        }
    }

    func refreshPartner(_ id: String) async {
        do {
            update(try await service.partner(id))
        } catch {
            handle(error)
        }
    }

    // MARK: Acting

    /// Wakes them. Throws the server's refusal (409 `limit`, `taken`, 403 `child`…) for the card to explain.
    func extract(_ person: Person) async throws -> Partner {
        let answer = try await service.extract(person.id, town: person.town)
        if let k = partners.firstIndex(where: { $0.id == answer.partner.id }) {
            partners[k] = answer.partner
        } else {
            partners.append(answer.partner)
        }
        conversations[answer.partner.id] = answer.messages
        announce(answer.messages)
        return answer.partner
    }

    func release(_ id: String) async {
        do {
            try await service.release(id)
            partners.removeAll { $0.id == id }
            conversations[id] = nil
            partnersPath.removeAll { $0 == id }
            if sidebar == .partner(id) { sidebar = .people }
            if revelation == id { revelation = nil }
        } catch {
            handle(error)
        }
    }

    /// Sends what you typed, or a suggested reply. Your words show at once; the answer replaces them with the
    /// server's copy and adds the reply.
    @discardableResult
    func send(_ id: String, text: String? = nil, choice: Choice? = nil) async -> Bool {
        guard !busy.contains(id) else { return false }
        busy.insert(id)
        defer { busy.remove(id) }
        let draft = Message(id: "draft-\(UUID().uuidString)", from: "you", text: choice?.label ?? text ?? "",
                            at: nil, clock: nil, facts: nil, card: nil, choices: nil)
        let before = conversations[id] ?? []
        // The suggestions go once one is used (or something typed instead).
        conversations[id] = clearingChoices(before) + [draft]
        do {
            let answer = try await service.send(id, text: choice == nil ? text : nil, choice: choice?.id)
            conversations[id] = clearingChoices(before) + answer.messages
            update(answer.partner)
            announce(answer.messages.filter { $0.from != "you" })
            return true
        } catch {
            conversations[id] = before
            handle(error)
            return false
        }
    }

    func decide(_ id: String, card: Card, approve: Bool) async {
        guard !busy.contains(id) else { return }
        if await decided(id, card: card, approve: approve) == false {
            // The answer didn't include the card as it is now: read the conversation again.
            await loadConversation(id)
        }
    }

    /// Whether the answer said what became of the card (nil when it failed).
    private func decided(_ id: String, card: Card, approve: Bool) async -> Bool? {
        busy.insert(id)
        defer { busy.remove(id) }
        do {
            let answer = try await service.decide(id, card: card.id, approve: approve)
            var list = conversations[id] ?? []
            // The card as it now stands, in the message that carried it.
            let now = answer.card ?? answer.messages.compactMap(\.card).first(where: { $0.id == card.id })
            if let now, let k = list.firstIndex(where: { $0.card?.id == card.id }) { list[k].card = now }
            for message in answer.messages {
                if let k = list.firstIndex(where: { $0.id == message.id }) {
                    list[k] = message
                } else {
                    list = clearingChoices(list) + [message]
                }
            }
            conversations[id] = list
            update(answer.partner)
            announce(answer.messages.filter { $0.from != "you" && $0.card?.id != card.id })
            return now != nil
        } catch let e as MindsError where e.code == "cooldown" {
            cooldownUntil[id] = .now.addingTimeInterval(Double(e.retryAfter ?? 60))
            error = e.message
            return true
        } catch {
            handle(error)
            return nil
        }
    }

    /// When the partner can next take on a plan (from `partner.cooldown`, or a 429's `retryAfter`).
    private(set) var cooldownUntil: [String: Date] = [:]

    // MARK: Pieces

    private func clearingChoices(_ list: [Message]) -> [Message] {
        list.map { var m = $0; m.choices = nil; return m }
    }

    private func update(_ partner: Partner) {
        if let k = partners.firstIndex(where: { $0.id == partner.id }) { partners[k] = partner }
        noteCooldown(partner)
    }

    private func noteCooldown(_ partner: Partner) {
        if let seconds = partner.cooldown {
            cooldownUntil[partner.id] = seconds > 0 ? .now.addingTimeInterval(Double(seconds)) : nil
        }
    }

    /// Says new messages aloud with VoiceOver.
    private func announce(_ messages: [Message]) {
        for message in messages where message.from != "you" {
            let speaker = partners.first(where: { conversations[$0.id]?.contains(message) == true })?.first ?? "They"
            let who = message.from == "town" ? "" : "\(speaker) says: "
            AccessibilityNotification.Announcement(who + message.text).post()
        }
    }

    private func handle(_ error: any Error) {
        if let e = error as? MindsError, e.status == 401, !service.isSample {
            signedOut()
            return
        }
        if error is CancellationError { return }
        if let e = error as? URLError, e.code == .cancelled { return }
        self.error = error.localizedDescription
    }
}

/// The store, for menu commands (⌘1 to ⌘3, ⌘R) in the focused window.
nonisolated struct MindsFocusKey: FocusedValueKey {
    typealias Value = MindsStore
}

extension FocusedValues {
    var minds: MindsStore? {
        get { self[MindsFocusKey.self] }
        set { self[MindsFocusKey.self] = newValue }
    }
}

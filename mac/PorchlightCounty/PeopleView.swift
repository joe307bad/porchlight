import SwiftUI

/// Finding someone: the town's people, searched by name on the server, narrowed by filters that show as tokens in
/// the search field, 50 at a time.
struct PeopleView: View {
    @Environment(MindsStore.self) private var minds
    @State private var text = ""
    @State private var filters = PeopleFilters()
    @State private var people: [Person] = []
    @State private var total: Int?
    @State private var next: Int?
    @State private var failure: MindsError?
    @State private var showingFilters = false
    @State private var chosen: Person?
    /// Set when someone's been possessed from their sheet: once the sheet has gone, their chat opens.
    @State private var possessed: String?

    private var query: PeopleQuery? {
        minds.townKey.map { PeopleQuery(town: $0, text: text, filters: filters) }
    }

    private var suggestions: [FilterToken] {
        let all: [FilterToken] = Gender.allCases.map(FilterToken.gender) + [.money(.short), .work(.working), .work(.retired),
                                                                           .household(.alone), .household(.family)]
        let chosen = Set(filters.tokens.map(\.id))
        return all.filter { !chosen.contains($0.id) }
    }

    var body: some View {
        List {
            if let total, total > 0 {
                Section {
                    ForEach(people) { person in
                        Button {
                            chosen = person
                        } label: {
                            PersonRow(person: person)
                        }
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("person-\(person.first)")
                        .accessibilityHint("Shows what the sim knows about \(person.pronouns?.object ?? "them")")
                    }
                    if next != nil {
                        ProgressView()
                            .frame(maxWidth: .infinity)
                            .task { await loadMore() }
                    }
                } header: {
                    Text(total == 1 ? "1 person" : "\(total.formatted()) people")
                }
            }
        }
        .overlay { placeholder }
        .navigationTitle(minds.town?.name ?? "People")
        .searchable(text: $text,
                    tokens: Binding(get: { filters.tokens }, set: { filters = filters.with(tokens: $0) }),
                    suggestedTokens: .constant(suggestions),
                    prompt: "Name") { token in
            Label(token.label, systemImage: token.symbol)
        }
        .task(id: query) { await reload(debounce: true) }
        .refreshable { await reload(debounce: false) }
        .toolbar {
            ToolbarItem {
                Button("Filter", systemImage: filters.isEmpty ? "line.3.horizontal.decrease.circle"
                                                              : "line.3.horizontal.decrease.circle.fill") {
                    showingFilters = true
                }
                .accessibilityIdentifier("filter")
                .accessibilityValue(filters.isEmpty ? "None" : filters.tokens.map(\.label).joined(separator: ", "))
                .disabled(minds.townKey == nil)
            }
            if minds.towns.count > 1 {
                ToolbarItem { TownMenu() }
            }
        }
        .sheet(isPresented: $showingFilters) {
            if let town = minds.townKey {
                FilterSheet(filters: $filters, town: town, text: text)
            }
        }
        .sheet(item: $chosen, onDismiss: openChat) { person in
            PersonCard(person: person) { partner in
                possessed = partner.id
                chosen = nil
            }
        }
    }

    @ViewBuilder private var placeholder: some View {
        if minds.townKey == nil {
            if minds.towns.isEmpty {
                ContentUnavailableView {
                    Label("No towns yet", systemImage: "building.2")
                } description: {
                    Text("There's no town here whose life the server runs.")
                } actions: {
                    Button("Try Again") { Task { await minds.loadTowns() } }
                }
            }
        } else if let town = minds.town, !town.running {
            ContentUnavailableView {
                Label("\(town.name) is asleep", systemImage: "moon.zzz")
            } description: {
                Text("The server isn't running this town right now. Choose another, or try again later.")
            }
        } else if let failure {
            ContentUnavailableView {
                Label("Couldn't search the town", systemImage: "wifi.exclamationmark")
            } description: {
                Text(failure.message)
            } actions: {
                Button("Try Again") { Task { await reload(debounce: false) } }
            }
        } else if total == 0 {
            if !text.trimmingCharacters(in: .whitespaces).isEmpty {
                ContentUnavailableView.search(text: text)
            } else {
                ContentUnavailableView {
                    Label("No one matches", systemImage: "magnifyingglass")
                } description: {
                    Text("Nobody in \(minds.town?.name ?? "town") matches all of these filters.")
                } actions: {
                    Button("Clear Filters") { filters = PeopleFilters(sort: filters.sort) }
                }
            }
        } else if total == nil {
            ProgressView()
        }
    }

    private func reload(debounce: Bool) async {
        guard let query else { return }
        if let town = minds.town, !town.running { total = nil; people = []; return }
        if debounce && total != nil {
            // Typing: wait for a pause before asking.
            try? await Task.sleep(for: .milliseconds(300))
            if Task.isCancelled { return }
        }
        do {
            let page = try await minds.service.people(query)
            people = page.people
            total = page.total
            next = page.next
            failure = nil
        } catch let e as MindsError {
            failure = e
        } catch is CancellationError {
        } catch let e as URLError where e.code == .cancelled {
        } catch {
            failure = MindsError(status: 0, message: error.localizedDescription)
        }
    }

    private func loadMore() async {
        guard var query, let next else { return }
        query.offset = next
        do {
            let page = try await minds.service.people(query)
            let seen = Set(people.map(\.id))
            people += page.people.filter { !seen.contains($0.id) }
            self.next = page.next
            total = page.total
        } catch {
            self.next = nil
        }
    }

    /// Their chat, starting with the narrator's first line, once the sheet is out of the way.
    private func openChat() {
        guard let id = possessed else { return }
        possessed = nil
        minds.show(partner: id)
    }
}

struct PersonRow: View {
    let person: Person

    private var available: Bool { person.possessable || person.mine }

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: person.mine ? "person.crop.circle.badge.checkmark" : "person.crop.circle")
                .font(.title2)
                .foregroundStyle(available ? AnyShapeStyle(.tint) : AnyShapeStyle(.secondary))
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text(person.name).font(.headline)
                Text("\(person.age) · \(person.genderWord) · \(person.workLine)")
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                if let why = person.whyNot {
                    Label(why, systemImage: person.mine ? "checkmark.circle" : "nosign")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
            Spacer(minLength: 8)
            if let band = person.moneyBand {
                Label(band.shortLabel, systemImage: band.symbol)
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
        .opacity(available ? 1 : 0.55)
        .contentShape(.rect)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel([person.name, "\(person.age)", person.genderWord, person.workLine,
                             person.moneyBand?.label, person.whyNot].compactMap { $0 }.joined(separator: ", "))
    }
}

/// The filters, in a form on a sheet, with how many people match as you change them.
struct FilterSheet: View {
    @Binding var filters: PeopleFilters
    let town: String
    let text: String
    @Environment(MindsStore.self) private var minds
    @Environment(\.dismiss) private var dismiss
    @State private var draft = PeopleFilters()
    @State private var count: Int?
    @State private var started = false

    var body: some View {
        NavigationStack {
            Form {
                Section("Gender") {
                    Picker("Gender", selection: $draft.gender) {
                        Text("Anyone").tag(Gender?.none)
                        ForEach(Gender.allCases) { Text($0.label).tag(Optional($0)) }
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                }
                Section("Who") {
                    Picker("Age", selection: $draft.age) {
                        Text("Any age").tag(AgeBand?.none)
                        ForEach(AgeBand.allCases) { Text($0.label).tag(Optional($0)) }
                    }
                    Picker("Household", selection: $draft.household) {
                        Text("Any household").tag(HouseholdKind?.none)
                        ForEach(HouseholdKind.allCases) { Text($0.label).tag(Optional($0)) }
                    }
                }
                Section("Work and money") {
                    Picker("Work", selection: $draft.work) {
                        Text("Any").tag(WorkKind?.none)
                        ForEach(WorkKind.allCases) { Text($0.label).tag(Optional($0)) }
                    }
                    Picker("Money", selection: $draft.money) {
                        Text("Any").tag(MoneyBand?.none)
                        ForEach(MoneyBand.allCases) { Text($0.label).tag(Optional($0)) }
                    }
                }
                Section {
                    Picker("Sort by", selection: $draft.sort) {
                        ForEach(SortOrder.allCases) { Text($0.label).tag($0) }
                    }
                } footer: {
                    Text(countSentence)
                        .accessibilityIdentifier("filter-count")
                        .contentTransition(.numericText())
                }
            }
            .formStyle(.grouped)
            .navigationTitle("Filter")
            #if os(iOS)
            .navigationBarTitleDisplayMode(.inline)
            #endif
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Reset") { draft = PeopleFilters() }
                        .disabled(draft == PeopleFilters())
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button(showLabel) {
                        filters = draft
                        dismiss()
                    }
                    .accessibilityIdentifier("show-results")
                }
            }
        }
        .presentationDetents([.medium, .large])
        #if os(macOS)
        .frame(minWidth: 380, minHeight: 460)
        #endif
        .onAppear {
            if !started { draft = filters; started = true }
        }
        .task(id: draft) {
            try? await Task.sleep(for: .milliseconds(200))
            if Task.isCancelled { return }
            count = try? await minds.service.people(PeopleQuery(town: town, text: text, filters: draft)).total
        }
    }

    private var showLabel: String {
        guard let count else { return "Show" }
        return count == 1 ? "Show 1 Person" : "Show \(count) People"
    }

    private var countSentence: String {
        guard let count else { return "Counting…" }
        let town = minds.town?.name ?? "town"
        return count == 0 ? "Nobody in \(town) matches." : count == 1 ? "1 person in \(town) matches." : "\(count) people in \(town) match."
    }
}

/// A person's sheet: what the sim knows about them, and the way to possess them.
struct PersonCard: View {
    let person: Person
    let possessed: (Partner) -> Void
    @Environment(MindsStore.self) private var minds
    @Environment(\.dismiss) private var dismiss
    @State private var detail: Person?
    @State private var possessing = false
    @State private var refusal: MindsError?
    @State private var releasing: Partner?

    private var shown: Person { detail ?? person }
    private var full: Bool { refusal?.code == "limit" || (minds.slotsLeft == 0 && !shown.mine) }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(shown.name).font(.title2.bold())
                        Text(identityLine).foregroundStyle(.secondary)
                    }
                    .accessibilityElement(children: .combine)
                    if let doing = shown.doing {
                        Label(doing, systemImage: "figure.walk")
                    }
                }
                if let household = shown.household {
                    Section("Home") { Label(household, systemImage: "house") }
                }
                Section("Work") {
                    if let work = shown.work {
                        LabeledContent(work.place, value: work.kind ?? "")
                        if let pay = work.pay { LabeledContent("Pay", value: "\(dollars(pay)) a year") }
                    } else {
                        Text(shown.workLine)
                    }
                }
                if let money = shown.money {
                    Section("Money") {
                        LabeledContent("Household money", value: dollars(money))
                        if let days = shown.moneyDays {
                            LabeledContent("Would last", value: days == 1 ? "1 day of income" : "\(days) days of income")
                        }
                        if let band = shown.moneyBand {
                            Label(band.label, systemImage: band.symbol)
                        }
                    }
                }
                if let today = shown.today, !today.isEmpty {
                    Section("Today") {
                        ForEach(today, id: \.self) { step in
                            Label {
                                HStack {
                                    Text(step.what)
                                    Spacer()
                                    Text(step.clock).foregroundStyle(.secondary).monospacedDigit()
                                }
                            } icon: {
                                Image(systemName: step.done ? "checkmark.circle.fill" : "circle")
                                    .foregroundStyle(step.done ? Color.green : Color.secondary)
                            }
                            .accessibilityElement(children: .combine)
                            .accessibilityValue(step.done ? "Done" : "Still to come")
                        }
                    }
                }
                if full {
                    Section {
                        Text("You can possess \(minds.limit) people at once. Let one go, and they carry on with their money and job as they are.")
                        ForEach(minds.partners) { partner in
                            HStack {
                                VStack(alignment: .leading) {
                                    Text(partner.name)
                                    Text(partner.doing ?? "").font(.caption).foregroundStyle(.secondary)
                                }
                                Spacer()
                                Button("Let Go", role: .destructive) { releasing = partner }
                                    .buttonStyle(.bordered)
                                    .accessibilityLabel("Let \(partner.name) go")
                            }
                        }
                    } header: {
                        Text("Your slots are full")
                    }
                } else if let refusal {
                    Section {
                        Label(refusal.message, systemImage: "exclamationmark.circle")
                    }
                }
            }
            .formStyle(.grouped)
            .navigationTitle(shown.first)
            #if os(iOS)
            .navigationBarTitleDisplayMode(.inline)
            #endif
            .safeAreaInset(edge: .bottom) { possessBar }
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Done", systemImage: "xmark") { dismiss() }
                        .accessibilityIdentifier("done")
                }
            }
            .confirmationDialog("Let \(releasing?.first ?? "them") go?", isPresented: Binding(
                get: { releasing != nil }, set: { if !$0 { releasing = nil } }), titleVisibility: .visible, presenting: releasing) { partner in
                Button("Let \(partner.first) Go", role: .destructive) {
                    Task {
                        await minds.release(partner.id)
                        refusal = nil
                    }
                }
            } message: { partner in
                Text("You stop possessing \(partner.first). You can't undo this.")
            }
        }
        .presentationDetents([.medium, .large])
        #if os(macOS)
        .frame(minWidth: 400, minHeight: 520)
        #endif
        .task {
            // As the card opens (the server reads ahead from this call), not only when it's needed.
            if let d = try? await minds.service.person(person.id, town: person.town) { detail = d }
        }
    }

    private var identityLine: String {
        var parts = ["\(shown.age)", shown.genderWord]
        if let p = shown.pronouns { parts.append("\(p.subject)/\(p.object)") }
        return parts.joined(separator: " · ")
    }

    private var slotLine: String {
        if shown.mine { return "You already possess \(shown.first)." }
        if let why = shown.whyNot, !shown.possessable { return why }
        if full { return "Let someone go to free a slot." }
        let left = minds.slotsLeft - 1
        return left == 1 ? "You'll have 1 slot left." : left == 0 ? "That fills your last slot." : "You'll have \(left) slots left."
    }

    private var possessBar: some View {
        VStack(spacing: 6) {
            Button {
                Task { await possess() }
            } label: {
                Group {
                    if possessing { ProgressView() } else { Text("Possess \(shown.first)") }
                }
                .frame(maxWidth: .infinity)
            }
            .buttonStyle(.glassProminent)
            .controlSize(.large)
            .disabled(!shown.possessable || possessing || full)
            .accessibilityIdentifier("possess")
            .accessibilityHint("You take over \(shown.first)'s life and tell \(shown.pronouns?.object ?? "them") what to do.")
            Text(slotLine)
                .font(.footnote)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
        }
        .padding(.horizontal)
        .padding(.bottom, 8)
    }

    private func possess() async {
        possessing = true
        defer { possessing = false }
        do {
            let partner = try await minds.possess(shown)
            possessed(partner)
        } catch let e as MindsError {
            refusal = e
            if e.code == "limit" || e.code == "taken" { await minds.loadPartners() }
        } catch {
            refusal = MindsError(status: 0, message: error.localizedDescription)
        }
    }
}

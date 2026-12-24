import SwiftUI

/// A partner's conversation: messages in plain bubbles, anchored to the bottom, with their proposals inline. The only
/// Liquid Glass is the bar at the bottom (suggested replies, the text field and send): the glass is for controls,
/// the conversation is content.
struct ChatView: View {
    let partnerID: String
    /// The first conversation, full screen: the proofs' progress at the top instead of the gauges.
    var inRevelation = false
    @Environment(MindsStore.self) private var minds
    @State private var draft = ""
    @State private var showingDetail = false
    @FocusState private var composing: Bool
    /// The suggested replies, put away by the player (they stay away for this chat until asked for again).
    @State private var suggestionsHidden = false

    private var partner: Partner? { minds.partner(partnerID) }
    private var messages: [Message] { minds.conversations[partnerID] ?? [] }
    private var busy: Bool { minds.busy.contains(partnerID) }
    /// The suggestions to show: the choices on the newest message.
    /// None in the chat under the revelation while it's open over it: the suggestions belong to the one in front.
    private var choices: [Choice] {
        if busy || (!inRevelation && minds.revelation == partnerID) { return [] }
        return messages.last?.choices ?? []
    }
    private var first: String { partner?.first ?? "them" }

    var body: some View {
        ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 14) {
                    if let partner, !partner.isAwake, !inRevelation {
                        stillWaking(partner)
                    }
                    ForEach(messages) { message in
                        MessageView(message: message, partnerID: partnerID, name: first)
                            .id(message.id)
                    }
                    if busy {
                        TypingIndicator(name: first).id("typing")
                    }
                }
                .padding(.horizontal)
                .padding(.vertical, 12)
            }
            .defaultScrollAnchor(.bottom)
            .scrollDismissesKeyboard(.interactively)
            // A tap on the conversation puts the keyboard away, as in Messages.
            .simultaneousGesture(TapGesture().onEnded { composing = false }, isEnabled: composing)
            .onChange(of: messages.count) { scrollToEnd(proxy) }
            .onChange(of: busy) { scrollToEnd(proxy) }
            // The details sheet takes the keyboard away, and it doesn't come back with focus on its own.
            .onChange(of: showingDetail) { if showingDetail { composing = false } }
        }
        .safeAreaInset(edge: .top, spacing: 0) {
            if let partner {
                Group {
                    if inRevelation {
                        RevelationHeader(partner: partner)
                    } else {
                        PartnerHeader(partner: partner) { showingDetail = true }
                    }
                }
                .background(.background)
                .overlay(alignment: .bottom) { Divider() }
            }
        }
        .safeAreaInset(edge: .bottom, spacing: 0) { composer }
        .navigationTitle(inRevelation ? "Waking \(first)" : (partner?.name ?? ""))
        #if os(iOS)
        .navigationBarTitleDisplayMode(.inline)
        #endif
        .toolbar {
            if !inRevelation {
                ToolbarItem {
                    Button("Details", systemImage: "info.circle") { showingDetail = true }
                        .accessibilityIdentifier("partner-details")
                }
            }
        }
        .sheet(isPresented: $showingDetail) {
            PartnerDetail(partnerID: partnerID)
        }
        .task(id: partnerID) {
            // Always, as the chat opens: the server starts reading ahead from this call, so replies come quickly.
            await minds.loadConversation(partnerID, quietly: !messages.isEmpty)
            // Their day goes on: where they are and what they're doing, every half minute while the chat is open.
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(30))
                if Task.isCancelled || minds.service.isSample { break }
                if !busy { await minds.loadConversation(partnerID, quietly: true) }
            }
        }
    }

    private func scrollToEnd(_ proxy: ScrollViewProxy) {
        withAnimation(.smooth.paced) {
            if busy {
                proxy.scrollTo("typing", anchor: .bottom)
            } else if let last = messages.last?.id {
                proxy.scrollTo(last, anchor: .bottom)
            }
        }
    }

    private func stillWaking(_ partner: Partner) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Label(wakingLine(partner), systemImage: "sparkles")
                .font(.subheadline.weight(.semibold))
            Text("\(partner.first) doesn't believe you yet. Pick up where you stopped.")
                .font(.subheadline)
                .foregroundStyle(.secondary)
            Button("Continue") { minds.revelation = partner.id }
                .buttonStyle(.bordered)
        }
        .padding()
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(.background.secondary, in: .rect(cornerRadius: 16))
    }

    // MARK: The bar

    private var composer: some View {
        VStack(alignment: .trailing, spacing: 8) {
            if !choices.isEmpty && !suggestionsHidden {
                VStack(alignment: .trailing, spacing: 6) {
                    Button {
                        withAnimation(.smooth.paced) { suggestionsHidden = true }
                    } label: {
                        Label("Hide Suggestions", systemImage: "chevron.down")
                            .font(.footnote.weight(.semibold))
                    }
                    .buttonStyle(.borderless)
                    .foregroundStyle(.secondary)
                    .accessibilityIdentifier("hide-suggestions")
                    ForEach(choices) { choice in
                        Button {
                            Task { await minds.send(partnerID, choice: choice) }
                        } label: {
                            Text(choice.label)
                                .multilineTextAlignment(.trailing)
                        }
                        .buttonStyle(.bordered)
                        .buttonBorderShape(.capsule)
                        .accessibilityIdentifier("choice-\(choice.id)")
                        .accessibilityHint("Sends this reply")
                    }
                }
                .frame(maxWidth: .infinity, alignment: .trailing)
                .transition(.opacity)
            }
            HStack(alignment: .bottom, spacing: 8) {
                if !choices.isEmpty && suggestionsHidden {
                    Button {
                        withAnimation(.smooth.paced) { suggestionsHidden = false }
                    } label: {
                        Image(systemName: "text.bubble")
                            .font(.title2)
                            .frame(minWidth: 44, minHeight: 44)
                    }
                    .buttonStyle(.plain)
                    .foregroundStyle(.tint)
                    .accessibilityLabel("Show Suggestions")
                    .accessibilityIdentifier("show-suggestions")
                }
                TextField(inRevelation ? "Tell \(first) something only they'd know" : "Message \(first)",
                          text: $draft, axis: .vertical)
                    .lineLimit(1...5)
                    .textFieldStyle(.plain)
                    .focused($composing)
                    .padding(.vertical, 8)
                    .padding(.leading, 12)
                    .accessibilityIdentifier("composer")
                    .contentShape(.rect)
                    .onTapGesture { composing = true }
                Button {
                    send()
                } label: {
                    Image(systemName: "arrow.up.circle.fill")
                        .font(.title)
                        .symbolRenderingMode(.hierarchical)
                }
                .buttonStyle(.plain)
                .foregroundStyle(.tint)
                .disabled(draft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || busy)
                .keyboardShortcut(.return, modifiers: .command)
                .accessibilityLabel("Send")
                .accessibilityIdentifier("send")
            }
        }
        .padding(10)
        .glassEffect(.regular, in: .rect(cornerRadius: 24))
        .padding(.horizontal)
        .padding(.bottom, 8)
        .animation(.smooth.paced, value: choices)
        #if os(iOS)
        .toolbar {
            // Done above the keyboard: the plain way to put it away.
            ToolbarItemGroup(placement: .keyboard) {
                Spacer()
                Button("Done") { composing = false }
                    .accessibilityIdentifier("keyboard-done")
            }
        }
        #endif
    }

    private func send() {
        let text = draft.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return }
        draft = ""
        Task {
            if await minds.send(partnerID, text: text) == false, draft.isEmpty { draft = text }
        }
    }
}

// MARK: Messages

struct MessageView: View {
    let message: Message
    let partnerID: String
    let name: String

    private var townLabel: String {
        if let clock = message.clock { return "From the town, at \(clock): \(message.text)" }
        return "From the town: \(message.text)"
    }

    var body: some View {
        switch message.from {
        case "town":
            VStack(spacing: 2) {
                Text(message.text)
                if let clock = message.clock { Text(clock).font(.caption2) }
            }
            .font(.footnote)
            .foregroundStyle(.secondary)
            .multilineTextAlignment(.center)
            .frame(maxWidth: .infinity)
            .padding(.horizontal, 24)
            .accessibilityElement(children: .combine)
            .accessibilityLabel(townLabel)
        case "you":
            HStack {
                Spacer(minLength: 48)
                Text(message.text)
                    .foregroundStyle(.white)
                    .padding(.horizontal, 14)
                    .padding(.vertical, 9)
                    .background(.tint, in: .rect(cornerRadius: 18))
                    .textSelection(.enabled)
            }
            .opacity(message.id.hasPrefix("draft-") ? 0.6 : 1)
            .accessibilityElement(children: .combine)
            .accessibilityLabel("You: \(message.text)")
        default:
            VStack(alignment: .leading, spacing: 6) {
                if !message.text.isEmpty {
                    HStack {
                        Text(message.text)
                            .padding(.horizontal, 14)
                            .padding(.vertical, 9)
                            .background(.fill.tertiary, in: .rect(cornerRadius: 18))
                            .textSelection(.enabled)
                            .accessibilityLabel("\(name): \(message.text)")
                        Spacer(minLength: 48)
                    }
                }
                if let facts = message.facts, !facts.isEmpty {
                    WhyDisclosure(facts: facts)
                        .padding(.leading, 14)
                        .accessibilityIdentifier("why-\(message.id)")
                }
                if let card = message.card {
                    CardView(card: card, partnerID: partnerID, name: name)
                }
            }
        }
    }
}

/// "Why do you say that?": the facts behind a reply, one tap away.
struct WhyDisclosure: View {
    let facts: [Fact]

    var body: some View {
        DisclosureGroup("Why do you say that?") {
            VStack(alignment: .leading, spacing: 6) {
                ForEach(facts, id: \.self) { fact in
                    Label(fact.says, systemImage: fact.how == "sim" ? "checkmark.seal" : "text.bubble")
                        .accessibilityLabel("\(fact.how == "sim" ? "The sim says" : "They remember"): \(fact.says)")
                }
            }
            .padding(.top, 4)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .font(.footnote)
        .foregroundStyle(.secondary)
        .frame(maxWidth: 420, alignment: .leading)
    }
}

/// A proposal: what they'd do, what the sim expects (good and bad, each with a word, never colour alone), and
/// Approve or Not now, or what became of it.
struct CardView: View {
    let card: Card
    let partnerID: String
    let name: String
    @Environment(MindsStore.self) private var minds

    private var busy: Bool { minds.busy.contains(partnerID) }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Label(card.title, systemImage: card.symbol)
                .font(.headline)
            if let detail = card.detail {
                Text(detail).font(.subheadline)
            }
            VStack(alignment: .leading, spacing: 6) {
                ForEach(card.effects, id: \.self) { effect in
                    EffectRow(effect: effect)
                }
            }
            Divider()
            state
        }
        .padding(14)
        .frame(maxWidth: 420, alignment: .leading)
        .background(.background.secondary, in: .rect(cornerRadius: 16))
        .overlay(RoundedRectangle(cornerRadius: 16).strokeBorder(Color.secondary.opacity(0.25)))
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Proposal: \(card.title)")
    }

    @ViewBuilder private var state: some View {
        switch card.state {
        case "open":
            HStack(spacing: 10) {
                TimelineView(.periodic(from: .now, by: 1)) { context in
                    let left = Int((minds.cooldownUntil[partnerID]?.timeIntervalSince(context.date) ?? 0).rounded(.up))
                    Button(left > 0 ? "Approve in \(Duration.seconds(left).formatted(.time(pattern: .minuteSecond)))" : "Approve") {
                        Task { await minds.decide(partnerID, card: card, approve: true) }
                    }
                    .buttonStyle(.borderedProminent)
                    .disabled(left > 0)
                    .monospacedDigit()
                    .accessibilityIdentifier("card-approve")
                    .accessibilityHint(left > 0 ? "One plan at a time: wait \(left) seconds" : "Asks \(name) to do this")
                }
                Button("Not Now") { Task { await minds.decide(partnerID, card: card, approve: false) } }
                    .buttonStyle(.bordered)
                    .accessibilityIdentifier("card-decline")
                if busy { ProgressView().controlSize(.small) }
            }
            .disabled(busy)
        case "done":
            Label("Approved", systemImage: "checkmark.circle.fill")
                .foregroundStyle(.green)
                .font(.subheadline.weight(.semibold))
                .accessibilityIdentifier("card-done")
        case "declined":
            Label("Not now", systemImage: "minus.circle")
                .foregroundStyle(.secondary)
                .font(.subheadline)
        case "refused":
            VStack(alignment: .leading, spacing: 4) {
                Label("\(name) said no", systemImage: "xmark.circle.fill")
                    .foregroundStyle(.orange)
                    .font(.subheadline.weight(.semibold))
                if let reason = card.reason { Text(reason).font(.subheadline).foregroundStyle(.secondary) }
            }
            .accessibilityElement(children: .combine)
        default:
            Text(card.state.capitalized).foregroundStyle(.secondary)
        }
    }
}

struct EffectRow: View {
    let effect: Effect

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 8) {
            Image(systemName: effect.good ? "arrow.up.circle.fill" : "arrow.down.circle.fill")
                .foregroundStyle(effect.good ? Color.green : Color.orange)
            Text(effect.label).font(.subheadline.weight(.semibold))
            Text(effect.value).font(.subheadline)
            Spacer(minLength: 4)
            Text(effect.good ? "Good" : "Cost")
                .font(.caption.weight(.semibold))
                .foregroundStyle(effect.good ? Color.green : Color.orange)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(effect.label): \(effect.value), \(effect.good ? "good" : "a cost")")
    }
}

/// While their reply is on its way (the model can take a few seconds).
struct TypingIndicator: View {
    let name: String

    var body: some View {
        HStack {
            Image(systemName: "ellipsis")
                .font(.title3.weight(.bold))
                .symbolEffect(.variableColor.iterative, isActive: true)
                .foregroundStyle(.secondary)
                .padding(.horizontal, 16)
                .padding(.vertical, 12)
                .background(.fill.tertiary, in: .rect(cornerRadius: 18))
            Spacer()
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(name) is typing")
        .accessibilityIdentifier("typing")
    }
}

// MARK: The top of the chat

/// Where they are and what they're doing, and money and happiness as two small gauges with words. Tapping opens
/// their details.
struct PartnerHeader: View {
    let partner: Partner
    let open: () -> Void

    var body: some View {
        Button(action: open) {
            HStack(spacing: 14) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(partner.doing ?? "Somewhere in town")
                        .font(.subheadline.weight(.semibold))
                        .lineLimit(2)
                    Text([partner.clock, partner.townName].compactMap { $0 }.joined(separator: " · "))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                if let band = partner.moneyBand {
                    SmallGauge(value: Double(min(partner.moneyDays ?? 0, 90)), range: 0...90, symbol: "banknote",
                               word: band.shortLabel, tint: band == .short ? .orange : .green)
                }
                if let happiness = partner.happiness {
                    SmallGauge(value: Double(happiness.score), range: 0...100, symbol: "face.smiling",
                               word: happiness.band, tint: happiness.score >= 60 ? .green : happiness.score >= 40 ? .yellow : .orange)
                }
            }
            .padding(.horizontal)
            .padding(.vertical, 8)
            .contentShape(.rect)
        }
        .buttonStyle(.plain)
        .accessibilityLabel(summary)
        .accessibilityHint("Shows \(partner.first)'s money, happiness, work and trust")
        .accessibilityIdentifier("partner-header")
    }

    private var summary: String {
        var parts = [partner.doing ?? "", partner.clock ?? ""]
        if let band = partner.moneyBand { parts.append("Money: \(band.label)") }
        if let h = partner.happiness { parts.append("Happiness: \(h.score), \(h.band)") }
        return parts.filter { !$0.isEmpty }.joined(separator: ". ")
    }
}

struct SmallGauge: View {
    let value: Double
    let range: ClosedRange<Double>
    let symbol: String
    let word: String
    let tint: Color

    var body: some View {
        VStack(spacing: 2) {
            Gauge(value: value, in: range) {
                EmptyView()
            } currentValueLabel: {
                Image(systemName: symbol)
            }
            .gaugeStyle(.accessoryCircularCapacity)
            .tint(tint)
            .scaleEffect(0.75)
            .frame(width: 44, height: 44)
            Text(word)
                .font(.caption2)
                .foregroundStyle(.secondary)
                .lineLimit(1)
                .fixedSize()
        }
    }
}

/// The revelation's top: how many proofs they've been shown, or that they're awake.
struct RevelationHeader: View {
    let partner: Partner

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            if partner.isAwake {
                Label("\(partner.first) is awake", systemImage: "sun.max.fill")
                    .font(.subheadline.weight(.semibold))
                Text(partner.goal == nil ? "Agree what to go after together." : "Agreed: \(partner.goalLabel ?? "")")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            } else if let proofs = partner.proofs {
                Gauge(value: Double(proofs.given), in: 0...Double(max(1, proofs.needed))) {
                    Text("Show \(partner.first) the truth with things only the sim could know.")
                        .font(.footnote)
                } currentValueLabel: {
                    Text("\(proofs.given) of \(proofs.needed) proofs")
                }
                .gaugeStyle(.linearCapacity)
            }
        }
        .padding(.horizontal)
        .padding(.vertical, 10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .combine)
        .accessibilityIdentifier("revelation-header")
    }
}

// MARK: The revelation

/// The first conversation, full screen: a moment of its own. It closes into the ordinary chat once they're awake and
/// you've agreed what to go after; "Later" leaves it, to pick up where it stopped.
struct RevelationView: View {
    let partnerID: String
    @Environment(MindsStore.self) private var minds
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var shown = false

    private var partner: Partner? { minds.partner(partnerID) }

    var body: some View {
        NavigationStack {
            ChatView(partnerID: partnerID, inRevelation: true)
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) {
                        Button("Later") { minds.revelation = nil }
                            .accessibilityHint("Closes this. The conversation picks up where it stopped.")
                            .accessibilityIdentifier("revelation-later")
                    }
                }
        }
        .opacity(shown ? 1 : 0)
        .onAppear {
            withAnimation(.easeInOut(duration: reduceMotion ? 0.6 : 0.35).paced) { shown = true }
        }
        .errorAlert(minds)
        .task(id: partner?.inRevelation) {
            guard let partner, !partner.inRevelation else { return }
            // A beat to read their answer, then into the ordinary chat.
            try? await Task.sleep(for: .seconds(2.5 * Presentation.slow))
            if !Task.isCancelled { minds.revelation = nil }
        }
    }
}

// MARK: Details

/// A partner's money, happiness, work and trust, and the way to release them.
struct PartnerDetail: View {
    let partnerID: String
    @Environment(MindsStore.self) private var minds
    @Environment(\.dismiss) private var dismiss
    @State private var confirming = false

    var body: some View {
        NavigationStack {
            Group {
                if let partner = minds.partner(partnerID) {
                    form(partner)
                } else {
                    ContentUnavailableView("Released", systemImage: "moon.zzz")
                }
            }
            #if os(iOS)
            .navigationBarTitleDisplayMode(.inline)
            #endif
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Done", systemImage: "checkmark") { dismiss() }
                        .accessibilityIdentifier("done")
                }
            }
        }
        .presentationDetents([.medium, .large])
        #if os(macOS)
        .frame(minWidth: 400, minHeight: 540)
        #endif
    }

    private func form(_ partner: Partner) -> some View {
        Form {
            if let happiness = partner.happiness {
                Section {
                    LabeledContent("Overall", value: "\(happiness.score) · \(happiness.band)")
                    ForEach(happiness.parts) { part in
                        VStack(alignment: .leading, spacing: 4) {
                            Gauge(value: Double(part.score), in: 0...100) {
                                Text(part.label)
                            } currentValueLabel: {
                                Text("\(part.score)")
                            }
                            .gaugeStyle(.linearCapacity)
                            .tint(part.score >= 60 ? Color.green : part.score >= 40 ? Color.yellow : Color.orange)
                            if let note = part.note {
                                Text(note).font(.footnote).foregroundStyle(.secondary)
                            }
                        }
                        .accessibilityElement(children: .combine)
                    }
                } header: {
                    Text("Happiness")
                }
            }
            Section("Money") {
                if let money = partner.money { LabeledContent("Household money", value: dollars(money)) }
                if let days = partner.moneyDays { LabeledContent("Would last", value: "\(days) days of income") }
                if let band = partner.moneyBand { Label(band.label, systemImage: band.symbol) }
                if let pay = partner.pay { LabeledContent("Pay", value: "\(dollars(pay)) a year") }
            }
            Section("Work") {
                if let work = partner.work {
                    LabeledContent(work.place, value: work.kind ?? "")
                } else {
                    Text("No job")
                }
            }
            Section("Together") {
                LabeledContent("Stage", value: partner.isAwake ? "Awake" : wakingLine(partner))
                Gauge(value: Double(partner.trust), in: 0...100) {
                    Text("Trust")
                } currentValueLabel: {
                    Text("\(partner.trust)")
                }
                .gaugeStyle(.linearCapacity)
                LabeledContent("Goal", value: partner.goalLabel ?? "Not agreed yet")
                if let since = partner.since.flatMap({ try? Date($0, strategy: .iso8601) }) {
                    LabeledContent("Since", value: since.formatted(.relative(presentation: .named)))
                }
                LabeledContent("Voice", value: partner.model ?? "Written lines")
            }
            Section {
                Button("Release \(partner.first)", role: .destructive) { confirming = true }
                    .accessibilityIdentifier("release")
            } footer: {
                Text("\(partner.first) goes back to sleep. Their money and job stay as they are.")
            }
        }
        .formStyle(.grouped)
        .navigationTitle(partner.name)
        .confirmationDialog("Release \(partner.first)?", isPresented: $confirming, titleVisibility: .visible) {
            Button("Release \(partner.first)", role: .destructive) {
                Task {
                    await minds.release(partner.id)
                    dismiss()
                }
            }
        } message: {
            Text("\(partner.first) goes back to sleep and keeps only a faint memory of you. You can't undo this.")
        }
    }
}

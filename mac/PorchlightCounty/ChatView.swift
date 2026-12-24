import SwiftUI

/// Playing someone you've possessed: the narrator's lines, anchored to the bottom, each with what the sim did with your
/// command. The only Liquid Glass is the bar at the bottom (suggestions, the text field and send): the glass is for
/// controls, the story is content.
struct ChatView: View {
    let partnerID: String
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
    private var choices: [Choice] { busy ? [] : (messages.last?.choices ?? []) }
    private var first: String { partner?.first ?? "them" }

    var body: some View {
        ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 14) {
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
                PartnerHeader(partner: partner) { showingDetail = true }
                .background(.background)
                .overlay(alignment: .bottom) { Divider() }
            }
        }
        .safeAreaInset(edge: .bottom, spacing: 0) { composer }
        .navigationTitle(partner?.name ?? "")
        #if os(iOS)
        .navigationBarTitleDisplayMode(.inline)
        #endif
        .toolbar {
            ToolbarItem {
                Button("Details", systemImage: "info.circle") { showingDetail = true }
                    .accessibilityIdentifier("partner-details")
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
                        .accessibilityHint("Does this now")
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
                TextField("What do you do, as \(first)?", text: $draft, axis: .vertical)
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

    var body: some View {
        if message.from == "you" {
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
        } else {
            // The narrator tells you your story: narration across the page, not a speech bubble.
            VStack(alignment: .leading, spacing: 8) {
                if let did = message.did {
                    DidLine(did: did)
                }
                if !message.text.isEmpty {
                    Text(message.text)
                        .fontDesign(.serif)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 12)
                        .background(.background.secondary, in: .rect(cornerRadius: 12))
                        .textSelection(.enabled)
                        .accessibilityLabel(message.text)
                }
                if let facts = message.facts, !facts.isEmpty {
                    WhyDisclosure(facts: facts)
                        .padding(.leading, 14)
                        .accessibilityIdentifier("why-\(message.id)")
                }
            }
        }
    }
}

/// What the sim did with a command: a checkmark and what it was, or an exclamation mark and why not.
struct DidLine: View {
    let did: Did

    var body: some View {
        Label {
            Text(did.ok ? did.label : (did.what ?? did.label))
        } icon: {
            Image(systemName: did.ok ? "checkmark.circle.fill" : "exclamationmark.circle.fill")
                .foregroundStyle(did.ok ? Color.green : Color.orange)
        }
        .font(.subheadline.weight(.semibold))
        .foregroundStyle(did.ok ? Color.primary : Color.secondary)
        .padding(.leading, 4)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(did.ok ? "Done: \(did.label)" : "Couldn't \(did.label.lowercased()): \(did.what ?? "")")
        .accessibilityIdentifier(did.ok ? "did-ok" : "did-failed")
    }
}

/// "Why?": the sim's facts behind a line, one tap away.
struct WhyDisclosure: View {
    let facts: [Fact]

    var body: some View {
        DisclosureGroup("Why?") {
            VStack(alignment: .leading, spacing: 6) {
                ForEach(facts, id: \.self) { fact in
                    Label(fact.says, systemImage: "checkmark.seal")
                        .accessibilityLabel("The sim says: \(fact.says)")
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

/// While the narrator's line is on its way (the model can take a second or two).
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
        .accessibilityLabel("The narrator is writing")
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
        .accessibilityHint("Shows \(partner.first)'s money, happiness and work")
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

// MARK: Details

/// The money, happiness and work of someone you possess, and the way to let them go.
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
                    ContentUnavailableView("Let go", systemImage: "person.crop.circle.badge.xmark")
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
            Section("Possessed") {
                if let since = partner.since.flatMap({ try? Date($0, strategy: .iso8601) }) {
                    LabeledContent("Since", value: since.formatted(.relative(presentation: .named)))
                }
                LabeledContent("Narrator", value: partner.model ?? "Written lines")
            }
            Section {
                Button("Let \(partner.first) Go", role: .destructive) { confirming = true }
                    .accessibilityIdentifier("release")
            } footer: {
                Text("\(partner.first) carries on without you. Their money and job stay as they are.")
            }
        }
        .formStyle(.grouped)
        .navigationTitle(partner.name)
        .confirmationDialog("Let \(partner.first) go?", isPresented: $confirming, titleVisibility: .visible) {
            Button("Let \(partner.first) Go", role: .destructive) {
                Task {
                    await minds.release(partner.id)
                    dismiss()
                }
            }
        } message: {
            Text("You stop possessing \(partner.first), and the slot is free. You can't undo this.")
        }
    }
}

import SwiftUI

/// The app once someone's signed in (or looking around): tabs on an iPhone, a sidebar on an iPad and a Mac.
/// The people you've possessed, the town's people, who else is possessed, and the county's map.
struct MainView: View {
    @Environment(CountyStore.self) private var store
    @State private var minds: MindsStore
    #if os(iOS)
    @Environment(\.horizontalSizeClass) private var sizeClass
    #endif

    init(service: any MindsService, signedOut: @escaping () -> Void) {
        _minds = State(initialValue: MindsStore(service: service, signedOut: signedOut))
    }

    private var compact: Bool {
        #if os(iOS)
        sizeClass == .compact
        #else
        false
        #endif
    }

    var body: some View {
        Group {
            if compact { tabs } else { split }
        }
        .environment(minds)
        .focusedSceneValue(\.minds, minds)
        .task { await minds.refresh() }
        .errorAlert(minds)
        .background { slotShortcuts }
    }

    // MARK: iPhone

    private var tabs: some View {
        TabView(selection: $minds.tab) {
            Tab("Possessed", systemImage: "person.fill.viewfinder", value: MainTab.possessed) {
                NavigationStack(path: $minds.partnersPath) {
                    PartnersList()
                        .navigationDestination(for: String.self) { id in ChatView(partnerID: id) }
                }
            }
            Tab("People", systemImage: "person.3", value: MainTab.people) {
                NavigationStack { PeopleView() }
            }
            Tab("Others", systemImage: "person.2", value: MainTab.others) {
                NavigationStack { OthersView() }
            }
            Tab("County", systemImage: "map", value: MainTab.county) {
                CountyView()
            }
        }
    }

    // MARK: iPad and Mac

    private var split: some View {
        NavigationSplitView {
            List(selection: $minds.sidebar) {
                Section("Possessed") {
                    ForEach(minds.partners) { partner in
                        NavigationLink(value: SidebarItem.partner(partner.id)) {
                            PartnerRow(partner: partner)
                        }
                        .accessibilityIdentifier("partner-\(partner.first)")
                    }
                    ForEach(Array(0..<minds.slotsLeft), id: \.self) { _ in
                        Button {
                            minds.showPeople()
                        } label: {
                            Label("Possess Someone", systemImage: "person.crop.circle.badge.plus")
                        }
                        .accessibilityHint("Opens the town's people, to choose someone to possess")
                    }
                }
                Section(minds.town?.name ?? "Town") {
                    NavigationLink(value: SidebarItem.people) { Label("People", systemImage: "person.3") }
                    NavigationLink(value: SidebarItem.others) { Label("Others", systemImage: "person.2") }
                    NavigationLink(value: SidebarItem.county) { Label("County", systemImage: "map") }
                }
            }
            .navigationTitle("Porchlight")
            #if os(macOS)
            .navigationSplitViewColumnWidth(min: 220, ideal: 260)
            #endif
            .toolbar {
                if !store.isFixed {
                    ToolbarItem { AccountMenu() }
                }
            }
        } detail: {
            switch minds.sidebar {
            case .partner(let id):
                NavigationStack { ChatView(partnerID: id) }.id(id)
            case .people:
                NavigationStack { PeopleView() }
            case .others:
                NavigationStack { OthersView() }
            case .county:
                CountyView()
            case nil:
                ContentUnavailableView("Choose something", systemImage: "sidebar.left",
                                       description: Text("The people you possess, the town's people, and the county are in the sidebar."))
            }
        }
    }

    /// ⌘1 to ⌘3 open the people you possess, on an iPad with a keyboard as on a Mac (where the Possessed menu has them too).
    @ViewBuilder private var slotShortcuts: some View {
        #if os(iOS)
        ForEach(0..<3, id: \.self) { k in
            Button("Possessed \(k + 1)") { minds.show(slot: k) }
                .keyboardShortcut(KeyEquivalent(Character(String(k + 1))), modifiers: .command)
                .disabled(!minds.partners.indices.contains(k))
        }
        .opacity(0)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
        #endif
    }
}

/// The people you possess, and a slot for each one free.
struct PartnersList: View {
    @Environment(MindsStore.self) private var minds
    @Environment(CountyStore.self) private var store

    var body: some View {
        List {
            ForEach(minds.partners) { partner in
                NavigationLink(value: partner.id) { PartnerRow(partner: partner) }
                    .accessibilityIdentifier("partner-\(partner.first)")
            }
            if !minds.partners.isEmpty {
                ForEach(Array(0..<minds.slotsLeft), id: \.self) { _ in
                    Section {
                        ContentUnavailableView {
                            Label("A free slot", systemImage: "person.crop.circle.badge.plus")
                        } description: {
                            Text("Possess someone else in town.")
                        } actions: {
                            Button("Possess Someone") { minds.showPeople() }
                        }
                    }
                }
            }
        }
        .overlay {
            if minds.partners.isEmpty {
                if minds.loadedPartners {
                    ContentUnavailableView {
                        Label("Nobody possessed yet", systemImage: "person.fill.viewfinder")
                    } description: {
                        Text("You have \(minds.limit) slots. Choose someone in town and live their life for a while.")
                    } actions: {
                        Button("Possess Someone") { minds.showPeople() }
                            .buttonStyle(.borderedProminent)
                            .accessibilityIdentifier("possess-someone")
                    }
                } else {
                    ProgressView()
                }
            }
        }
        .navigationTitle("Possessed")
        .refreshable { await minds.refresh() }
        .toolbar {
            if !store.isFixed {
                ToolbarItem { AccountMenu() }
            }
        }
    }
}

struct PartnerRow: View {
    let partner: Partner

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: "person.crop.circle.fill")
                .font(.largeTitle)
                .foregroundStyle(.tint)
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text(partner.name).font(.headline)
                Text(partner.doing ?? "").font(.subheadline).foregroundStyle(.secondary).lineLimit(2)
                HStack(spacing: 10) {
                    if let happiness = partner.happiness { Label(happiness.band, systemImage: "face.smiling") }
                    if let band = partner.moneyBand { Label(band.shortLabel, systemImage: band.symbol) }
                }
                .font(.caption)
                .foregroundStyle(.secondary)
            }
        }
        .padding(.vertical, 2)
        .accessibilityElement(children: .combine)
    }
}

// MARK: Errors

extension View {
    /// What went wrong, in the server's words.
    func errorAlert(_ minds: MindsStore, enabled: Bool = true) -> some View {
        alert("Something went wrong",
              isPresented: Binding(get: { enabled && minds.error != nil }, set: { if !$0 { minds.error = nil } })) {
            Button("OK", role: .cancel) {}
        } message: {
            Text(minds.error ?? "")
        }
    }
}

/// The town People and Others show, from the towns this account may enter.
struct TownMenu: View {
    @Environment(MindsStore.self) private var minds

    var body: some View {
        Menu {
            Picker("Town", selection: Binding(get: { minds.townKey }, set: { minds.townKey = $0 })) {
                ForEach(minds.towns) { town in
                    Text(town.running ? town.name : "\(town.name) (not running)").tag(Optional(town.key))
                }
            }
            .pickerStyle(.inline)
        } label: {
            Label("Town", systemImage: "building.2")
        }
        .accessibilityIdentifier("town-menu")
        .accessibilityValue(minds.town?.name ?? "")
    }
}

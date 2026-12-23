import SwiftUI

/// The county's towns, as a list in a navigation stack: choosing one pushes its map, with the system's back button
/// and swipe back. On a Mac and an iPad it's the County section of the app's sidebar.
struct CountyView: View {
    @Environment(CountyStore.self) private var store
    @State private var query = ""

    private var towns: [Town] {
        let all = store.county?.towns ?? []
        return query.isEmpty ? all : all.filter { $0.name.localizedStandardContains(query) }
    }

    var body: some View {
        NavigationStack {
            List(towns) { town in
                NavigationLink(value: town) { TownRow(town: town) }
                    .accessibilityIdentifier("town-\(town.name)")
            }
            .overlay { placeholder }
            .navigationTitle("County")
            .navigationDestination(for: Town.self) { town in TownView(town: town) }
            .searchable(text: $query, prompt: "Towns")
            .refreshable { await store.load() }
            .toolbar {
                ToolbarItem {
                    Button("Refresh", systemImage: "arrow.clockwise") { Task { await store.load() } }
                        .disabled(store.loading)
                }
                if !store.isFixed {
                    ToolbarItem { AccountMenu() }
                }
            }
            .safeAreaInset(edge: .bottom) {
                Label(store.source?.label ?? "", systemImage: store.county?.sim == true ? "dot.radiowaves.left.and.right" : "shippingbox")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .padding(.vertical, 8)
            }
        }
    }

    @ViewBuilder private var placeholder: some View {
        if store.county == nil {
            if let error = store.error {
                ContentUnavailableView {
                    Label("Couldn't load the county", systemImage: "wifi.exclamationmark")
                } description: {
                    Text(error)
                } actions: {
                    Button("Try Again") { Task { await store.load() } }
                }
            } else {
                ProgressView()
            }
        } else if towns.isEmpty {
            ContentUnavailableView.search(text: query)
        }
    }
}

/// Who's signed in, where, and the way out (or in, when looking around with the sample).
struct AccountMenu: View {
    @Environment(CountyStore.self) private var store

    var body: some View {
        Menu {
            if let name = store.account.name {
                Section {
                    Text(name)
                    Text(store.account.server.url.host() ?? store.account.server.name)
                }
                Button("Sign Out", systemImage: "rectangle.portrait.and.arrow.right", role: .destructive) { store.signOut() }
            } else {
                Button("Sign In", systemImage: "person.crop.circle.badge.plus") { store.signOut() }
            }
        } label: {
            Label("Account", systemImage: "person.crop.circle")
        }
        .accessibilityIdentifier("account")
    }
}

struct TownRow: View {
    let town: Town

    var body: some View {
        HStack(spacing: 12) {
            TownMap(town: town, highlight: nil)
                .frame(width: 44, height: 44)
                .clipShape(.rect(cornerRadius: 10))
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text(town.name).font(.headline)
                if let zoning = town.zoning {
                    Text("\(zoning.residents.formatted()) residents")
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                } else {
                    Text("Not made yet").font(.subheadline).foregroundStyle(.secondary)
                }
            }
        }
        .padding(.vertical, 2)
    }
}

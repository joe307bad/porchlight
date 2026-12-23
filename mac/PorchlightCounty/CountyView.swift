import SwiftUI

/// The county's towns in a sidebar and the chosen town beside it. One split view: on a Mac and an iPad both columns
/// show; on an iPhone it collapses into a stack, with the system's back button and swipe back.
struct CountyView: View {
    @Environment(CountyStore.self) private var store
    @State private var selection: Town?
    @State private var query = ""

    private var towns: [Town] {
        let all = store.county?.towns ?? []
        return query.isEmpty ? all : all.filter { $0.name.localizedStandardContains(query) }
    }

    var body: some View {
        NavigationSplitView {
            List(towns, selection: $selection) { town in
                NavigationLink(value: town) { TownRow(town: town) }
                    .accessibilityIdentifier("town-\(town.name)")
            }
            .overlay { placeholder }
            .navigationTitle("County")
            #if os(macOS)
            .navigationSplitViewColumnWidth(min: 220, ideal: 260)
            #endif
            .searchable(text: $query, prompt: "Towns")
            .refreshable { await store.load() }
            .toolbar {
                ToolbarItem {
                    Button("Refresh", systemImage: "arrow.clockwise") { Task { await store.load() } }
                        .disabled(store.loading)
                }
            }
            .safeAreaInset(edge: .bottom) {
                Label(store.source.label, systemImage: store.county?.sim == true ? "dot.radiowaves.left.and.right" : "shippingbox")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .padding(.vertical, 8)
            }
        } detail: {
            if let selection {
                TownView(town: selection)
            } else {
                ContentUnavailableView("Choose a town", systemImage: "map", description: Text("Its streets and buildings appear here."))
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

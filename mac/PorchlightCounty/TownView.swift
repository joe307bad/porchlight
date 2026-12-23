import SwiftUI

/// One town. The map is the content and fills the view, under the bars; the only Liquid Glass is the controls that
/// float above it: the zone filter and the system's own toolbar.
struct TownView: View {
    let town: Town
    @State private var highlight: Zone?
    @State private var showingFigures = false

    var body: some View {
        // The map runs under the bars and the home indicator; the filter keeps to the safe area, over the map.
        ZStack(alignment: .bottom) {
            TownMap(town: town, highlight: highlight)
                .padding(24)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(.background.secondary)
                .ignoresSafeArea()
                .accessibilityElement()
                .accessibilityLabel("Map of \(town.name)")
                .accessibilityValue(highlight.map { "\(town.count(of: $0)) \($0.label.lowercased()) buildings highlighted" } ?? "")
            ZoneFilter(town: town, selection: $highlight)
                .padding(.horizontal)
                .padding(.bottom, 8)
        }
        .navigationTitle(town.name)
        #if os(iOS)
        .navigationBarTitleDisplayMode(.inline)
        #endif
        .toolbar {
            ToolbarItem {
                Button("Figures", systemImage: "info.circle") { showingFigures = true }
                    .accessibilityIdentifier("town-figures")
            }
        }
        .sheet(isPresented: $showingFigures) {
            FiguresSheet(town: town)
        }
        .onChange(of: town) { highlight = nil }
    }
}

/// The town's streets and buildings, scaled to fit, the buildings in their zones' colors. A zone that's highlighted
/// stays in color and the rest go grey.
struct TownMap: View {
    let town: Town
    let highlight: Zone?

    var body: some View {
        Canvas { context, size in
            let scale = min(size.width / town.width, size.height / town.height)
            let origin = CGPoint(x: (size.width - town.width * scale) / 2, y: (size.height - town.height * scale) / 2)
            func at(_ x: Double, _ y: Double) -> CGPoint { CGPoint(x: origin.x + x * scale, y: origin.y + y * scale) }

            for road in town.roads ?? [] where road.count >= 6 {
                var path = Path()
                path.move(to: at(road[2], road[3]))
                for k in stride(from: 4, to: road.count - 1, by: 2) { path.addLine(to: at(road[k], road[k + 1])) }
                let kind = Int(road[0])
                context.stroke(path, with: .color(Color.secondary.opacity(kind == 2 ? 0.35 : 0.6)),
                               style: StrokeStyle(lineWidth: max(0.5, road[1] * scale), lineCap: .round, lineJoin: .round))
            }

            for b in town.buildings ?? [] where b.count >= 5 {
                guard let zone = Zone(rawValue: Int(b[0])) else { continue }
                let rect = CGRect(origin: at(b[1], b[2]), size: CGSize(width: (b[3] - b[1]) * scale, height: (b[4] - b[2]) * scale))
                let lit = highlight == nil || highlight == zone
                context.fill(Path(rect), with: .color(lit ? zone.color : .gray.opacity(0.25)))
            }
        }
        .animation(.smooth.paced, value: highlight)
    }
}

/// A chip for each zone the town has, on one strip of Liquid Glass. Choosing one highlights its buildings; the chosen
/// chip's tint flows between chips as the choice changes. Where every name doesn't fit (an iPhone held upright), the
/// chips are just their symbols, and the chosen one opens out to show its name.
struct ZoneFilter: View {
    let town: Town
    @Binding var selection: Zone?
    @Namespace private var glass

    private var zones: [Zone] { Zone.allCases.filter { town.count(of: $0) > 0 } }

    var body: some View {
        ViewThatFits(in: .horizontal) {
            chips(compact: false)
            chips(compact: true)
        }
        .frame(maxWidth: .infinity)
    }

    private func chips(compact: Bool) -> some View {
        GlassEffectContainer(spacing: 8) {
            HStack(spacing: 8) {
                ForEach(zones) { zone in
                    ZoneChip(zone: zone, on: selection == zone, compact: compact, glass: glass) {
                        withAnimation(.bouncy.paced) { selection = selection == zone ? nil : zone }
                    }
                }
            }
        }
        .fixedSize()
    }
}

struct ZoneChip: View {
    let zone: Zone
    let on: Bool
    let compact: Bool
    let glass: Namespace.ID
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Group {
                if compact && !on {
                    Image(systemName: zone.symbol)
                        .frame(width: 44, height: 44)
                } else {
                    Label(zone.label, systemImage: zone.symbol)
                        .padding(.horizontal, 14)
                        .frame(minHeight: 44)
                }
            }
            .font(.subheadline.weight(.semibold))
            .foregroundStyle(on ? .white : .primary)
            .contentShape(.capsule)
        }
        .buttonStyle(.plain)
        .glassEffect(on ? .regular.tint(zone.color).interactive() : .regular.interactive(), in: .capsule)
        .glassEffectID(zone.id, in: glass)
        .accessibilityLabel(zone.label)
        .accessibilityIdentifier("zone-\(zone.label)")
        .accessibilityAddTraits(on ? .isSelected : [])
        .accessibilityHint("Highlights the town's \(zone.label.lowercased()) buildings")
    }
}

/// The town's figures, in a standard form on a sheet: the system gives it its glass and its detents.
struct FiguresSheet: View {
    let town: Town
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            Form {
                if let zoning = town.zoning {
                    Section("People") {
                        LabeledContent("Residents", value: zoning.residents.formatted())
                        LabeledContent("Workers", value: zoning.workers.formatted())
                    }
                    Section("Places") {
                        LabeledContent("Homes", value: zoning.homes.formatted())
                        LabeledContent("Jobs", value: zoning.jobs.formatted())
                    }
                }
                Section("Buildings") {
                    ForEach(Zone.allCases) { zone in
                        LabeledContent {
                            Text(town.count(of: zone).formatted())
                        } label: {
                            Label {
                                Text(zone.label)
                            } icon: {
                                Image(systemName: zone.symbol).foregroundStyle(zone.color)
                            }
                        }
                    }
                }
            }
            .formStyle(.grouped)
            .navigationTitle(town.name)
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
        .frame(minWidth: 360, minHeight: 420)
        #endif
    }
}

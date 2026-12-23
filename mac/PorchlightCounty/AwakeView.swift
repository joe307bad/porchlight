import SwiftUI

/// Who else is awake in the town: bands only, never figures, and each player by their character's name.
struct AwakeView: View {
    @Environment(MindsStore.self) private var minds
    @State private var entries: [AwakeEntry]?
    @State private var failure: String?

    var body: some View {
        List {
            if let entries {
                ForEach(Array(entries.enumerated()), id: \.offset) { _, entry in
                    AwakeRow(entry: entry)
                }
            }
        }
        .overlay { placeholder }
        .navigationTitle("Awake")
        .task(id: minds.townKey) { await load() }
        .refreshable { await load() }
        .toolbar {
            if minds.towns.count > 1 {
                ToolbarItem { TownMenu() }
            }
        }
    }

    @ViewBuilder private var placeholder: some View {
        if let failure {
            ContentUnavailableView {
                Label("Couldn't see who's awake", systemImage: "wifi.exclamationmark")
            } description: {
                Text(failure)
            } actions: {
                Button("Try Again") { Task { await load() } }
            }
        } else if let entries, entries.isEmpty {
            ContentUnavailableView("Nobody's awake", systemImage: "moon.zzz",
                                   description: Text("No one in \(minds.town?.name ?? "this town") has been woken yet."))
        } else if entries == nil && minds.townKey != nil {
            ProgressView()
        }
    }

    private func load() async {
        guard let town = minds.townKey else { return }
        do {
            entries = try await minds.service.awake(town: town)
            failure = nil
        } catch is CancellationError {
        } catch let e as URLError where e.code == .cancelled {
        } catch {
            failure = error.localizedDescription
        }
    }
}

struct AwakeRow: View {
    let entry: AwakeEntry

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack {
                Text(entry.name).font(.headline)
                if entry.mine {
                    Text("Yours")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(.tint)
                }
            }
            if let doing = entry.doing {
                Text(doing).font(.subheadline).foregroundStyle(.secondary)
            }
            HStack(spacing: 12) {
                if let player = entry.player, !entry.mine { Label(player, systemImage: "person") }
                if let money = entry.money, !money.isEmpty { Label(money, systemImage: "banknote") }
                if let happiness = entry.happiness { Label(happiness, systemImage: "face.smiling") }
            }
            .font(.caption)
            .foregroundStyle(.secondary)
        }
        .padding(.vertical, 2)
        .accessibilityElement(children: .combine)
        .accessibilityLabel(spoken)
    }

    private var spoken: String {
        var parts = [entry.name]
        if entry.mine { parts.append("your partner") } else if let player = entry.player { parts.append("with \(player)") }
        if let doing = entry.doing { parts.append(doing) }
        if let money = entry.money, !money.isEmpty { parts.append("money: \(money)") }
        if let happiness = entry.happiness { parts.append("happiness: \(happiness)") }
        return parts.joined(separator: ", ")
    }
}

import SwiftUI

@main
struct PorchlightCountyApp: App {
    @State private var store = CountyStore()

    var body: some Scene {
        WindowGroup {
            RootView()
                .environment(store)
                #if os(iOS)
                .overlay(alignment: .topLeading) {
                    if DemoMode.log != nil { AppearanceProbe() }
                }
                #endif
                .task {
                    #if os(iOS)
                    DemoMode.start()
                    #endif
                    await store.load()
                }
        }
        #if os(macOS)
        .defaultSize(width: 1100, height: 720)
        #endif
        .commands {
            AppCommands(store: store)
        }
    }
}

/// The menu bar on a Mac (and the keyboard shortcuts list on an iPad): Refresh, and a Possessed menu with ⌘1 to ⌘3.
struct AppCommands: Commands {
    let store: CountyStore
    @FocusedValue(\.minds) private var minds

    var body: some Commands {
        CommandGroup(after: .toolbar) {
            Button("Refresh") {
                Task {
                    await store.load()
                    await minds?.refresh()
                }
            }
            .keyboardShortcut("r")
        }
        CommandMenu("Possessed") {
            ForEach(0..<3, id: \.self) { k in
                Button(minds?.partners.indices.contains(k) == true ? minds?.partners[k].name ?? "" : "Possessed \(k + 1)") {
                    minds?.show(slot: k)
                }
                .keyboardShortcut(KeyEquivalent(Character(String(k + 1))), modifiers: .command)
                .disabled(minds?.partners.indices.contains(k) != true)
            }
            Divider()
            Button("Possess Someone…") { minds?.showPeople() }
                .keyboardShortcut("n", modifiers: [.command, .shift])
                .disabled(minds == nil || minds?.slotsLeft == 0)
        }
    }
}

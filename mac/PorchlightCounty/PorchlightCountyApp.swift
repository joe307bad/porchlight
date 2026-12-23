import SwiftUI

@main
struct PorchlightCountyApp: App {
    @State private var store = CountyStore()

    var body: some Scene {
        WindowGroup {
            CountyView()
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
        .commands {
            CommandGroup(after: .toolbar) {
                Button("Refresh") { Task { await store.load() } }
                    .keyboardShortcut("r")
            }
        }
        #endif
    }
}

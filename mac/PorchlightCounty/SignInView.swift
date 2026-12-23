import AuthenticationServices
import SwiftUI

/// The sign-in screen, or the county once there's something to show.
struct RootView: View {
    @Environment(CountyStore.self) private var store

    var body: some View {
        Group {
            if store.source == nil {
                SignInView()
            } else {
                MainView(service: store.mindsService(), signedOut: { [store] in store.sessionEnded() })
                    .id(store.sessionKey)
            }
        }
        .task { await store.account.settleChannel() }
    }
}

/// One clear way in: Sign In, through the system's sign-in sheet. A TestFlight or Xcode build also has a menu for
/// the server; an App Store build signs in to production and shows no choice at all.
struct SignInView: View {
    @Environment(CountyStore.self) private var store
    @Environment(\.webAuthenticationSession) private var web
    @State private var signingIn = false
    @State private var failure: String?
    @State private var other = ""
    @State private var askingForOther = false

    private var account: Account { store.account }

    var body: some View {
        VStack(spacing: 28) {
            Spacer()
            VStack(spacing: 12) {
                Image(systemName: "house.lodge.fill")
                    .font(.system(size: 56))
                    .foregroundStyle(.tint)
                    .accessibilityHidden(true)
                Text("Porchlight County")
                    .font(.largeTitle.bold())
                Text("Sign in to see your county's towns, live from the server.")
                    .font(.body)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
            }

            if let message = failure ?? store.error {
                Label(message, systemImage: "exclamationmark.circle")
                    .font(.callout)
                    .foregroundStyle(.red)
                    .multilineTextAlignment(.center)
            }

            Spacer()

            VStack(spacing: 12) {
                Button {
                    Task { await signIn() }
                } label: {
                    if signingIn { ProgressView() } else { Text("Sign In").frame(maxWidth: .infinity) }
                }
                .buttonStyle(.glassProminent)
                .controlSize(.large)
                .disabled(signingIn)
                .accessibilityIdentifier("sign-in")

                Button("Look Around First") {
                    store.browsingSample = true
                    Task { await store.load() }
                }
                .buttonStyle(.glass)
                .controlSize(.large)

                if account.mayChooseServer { serverMenu }
            }
            .frame(maxWidth: 360)
        }
        .padding(24)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .alert("Another server", isPresented: $askingForOther) {
            TextField("https://", text: $other)
                .textContentType(.URL)
                #if os(iOS)
                .keyboardType(.URL)
                .textInputAutocapitalization(.never)
                #endif
                .autocorrectionDisabled()
            Button("Use") {
                if let url = URL(string: other.trimmingCharacters(in: .whitespaces)), url.scheme == "https", url.host() != nil {
                    account.use(Server(url: url))
                } else {
                    failure = "That isn't an https:// address."
                }
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("The address of a Porchlight server, such as https://porchlight.joebad.com.")
        }
    }

    /// TestFlight and Xcode builds only: which server to sign in to.
    private var serverMenu: some View {
        Menu {
            Picker("Server", selection: Binding(get: { account.server }, set: { account.use($0) })) {
                ForEach(Server.presets) { server in
                    Text(server.name).tag(server)
                }
                if !Server.presets.contains(account.server) {
                    Text(account.server.name).tag(account.server)
                }
            }
            Button("Other Server…", systemImage: "network") {
                other = ""
                askingForOther = true
            }
        } label: {
            Label("Server: \(account.server.name)", systemImage: "server.rack")
                .font(.footnote)
        }
        .accessibilityIdentifier("server")
        .accessibilityHint("Chooses which Porchlight server to sign in to. Test builds only.")
    }

    private func signIn() async {
        signingIn = true
        failure = nil
        defer { signingIn = false }
        do {
            try await account.signIn(with: web)
            await store.load()
        } catch let error as ASWebAuthenticationSessionError where error.code == .canceledLogin {
            // They closed the sheet: nothing to say.
        } catch {
            failure = error.localizedDescription
        }
    }
}

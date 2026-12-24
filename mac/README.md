# Porchlight County (Apple prototype)

A deliberately tiny SwiftUI app for iPhone, iPad and the Mac: one target, one HTTP request
(`GET /mp/traffic/county`, [docs](https://porchlight.joebad.com/docs/api/county)), and a Liquid Glass interface
over the county's towns. It's a demo of building to Apple's
[Human Interface Guidelines](https://developer.apple.com/design/human-interface-guidelines/designing-for-ios), written
up in the blog post [She just found out her town isn't real](../site/src/content/blog/2026-12-23-she-just-found-out.mdx), which is about the chat this app grows into.

**Needs:** Xcode 26 (iOS 26 and macOS 26 SDKs, for Liquid Glass). No packages, no generated project.

| | |
| --- | --- |
| `PorchlightCounty/County.swift` | The answer's types, the request, and the app's one store. |
| `PorchlightCounty/CountyView.swift` | The county's towns: a list with search and pull to refresh, pushing each town's map. |
| `PorchlightCounty/MainView.swift` | After signing in: tabs on an iPhone (Possessed, People, Others, County), a sidebar on an iPad and a Mac. |
| `PorchlightCounty/Minds.swift` | The possession game's contract (`/mp/minds`, [docs/possession-contract.md](../docs/possession-contract.md)): its types, the `MindsService` protocol, and `LiveMinds`, the server. |
| `PorchlightCounty/SampleMinds.swift` | The sample town that answers as the server would, for Look Around First and the HIG tour. |
| `PorchlightCounty/MindsStore.swift` | The people you possess, their chats, and where the app is showing. |
| `PorchlightCounty/OthersView.swift` | Who else is possessed in the town. |
| `PorchlightCounty/PeopleView.swift` | Finding someone: the searchable list with filter tokens, the filter sheet, and a person's sheet with Possess. |
| `PorchlightCounty/ChatView.swift` | Playing someone: the narrator's lines, what each command did, "Why?", the glass bar with suggestions, the header's gauges, and their details. |
| `PorchlightCounty/Account.swift` | Signing in: the system's sign-in sheet, the server's one-time code, the session in the Keychain, and which servers a build may use. |
| `PorchlightCounty/SignInView.swift` | The sign-in screen, with the server menu in test builds. |
| `PorchlightCounty/TownView.swift` | A town's map (a `Canvas`), the glass zone filter over it, and the figures sheet. |
| `PorchlightCounty/SampleCounty.json` | The towns that come with the game, as the dev server answered for them. |
| `PorchlightCountyUITests/HIGTourTests.swift` | The tour the demo video records; each step names the guideline it shows. |
| `scripts/record-demo.sh` | Runs the tour on a simulator and records an mp4 with touch indicators and captions. |
| `PorchlightCounty/DemoMode.swift` | The presentation mode the tour runs the app in: a dot on each touch, and a sync mark for each caption. |
| `scripts/overlay.py` | Finds each caption's sync mark in the recording and lays the captions under the screen (ffmpeg). |
| `scripts/make-icon.py` | Draws the app icon from Lanternport's map (Pillow); its output is checked in. |
| `scripts/render-overlays.swift` | Draws the captions and the screen's rounded corners as PNGs, in the system font (AppKit). |

## Running it

Open `PorchlightCounty.xcodeproj`, pick an iPhone simulator or **My Mac**, and run. The app opens on its sign-in
screen: **Sign In** opens the system's sign-in sheet on the server's own page (Keycloak, then Google in production),
and **Look Around First** shows the bundled sample county without signing in.

Signing in uses the server's native handoff (`/auth/login?native=app`): the sheet comes back to
`porchlight-county://auth` with a one-time code, and the app trades it, with a PKCE verifier only it knows, for the
session (`POST /auth/native`). The session goes in the Keychain, one per server, and is sent as the `pl_session`
cookie with no `Origin` header, which is what the server's
[two rules for /mp](https://porchlight.joebad.com/docs/signing-in#the-two-rules-for-mp) need.

**Which server.** An App Store build signs in to `https://porchlight.joebad.com` and offers nothing else. A build
compiled with `PORCHLIGHT_SERVER_CHOICE` (every Debug build, and the TestFlight workflow's testflight channel) has a
**Server** menu under the buttons: Porchlight, jbhs (dev) at `https://jbhs.tail0d2644.ts.net:8443` (the device
needs Tailscale), or any other https address. Each server keeps its own sign-in. As a second guard, a build that
StoreKit says came from the App Store hides the menu even if it was compiled with the flag.

For development, the scheme's two environment variables still skip signing in (Product ▸ Scheme ▸ Edit Scheme ▸
Run ▸ Arguments):

- `PORCHLIGHT_ORIGIN`: the server, such as `https://porchlight.joebad.com`
- `PORCHLIGHT_COOKIE`: `pl_session=…`, copied from a signed-in browser (devtools ▸ Application ▸ Cookies)

To run on a real iPhone, choose your team under Signing & Capabilities.

## Possession

Once signed in, the app plays [possession](../docs/possession.md) against the server's `/mp/minds` routes
([contract](../docs/possession-contract.md)): choose a town and someone in it, possess them, and live their life by
telling the narrator what you do ("go to the store", "work longer hours", "find a better job"). The sim carries each
command out at once, or says why it can't, and the chat shows which with a checkmark or an exclamation mark. Up to
three people at once; Others shows who else is possessed, and by whom.

**Look Around First** and the HIG tour use `SampleMinds` instead: a dozen of Lanternport's people, written by hand,
and a narrator that knows a handful of commands. Nothing there reaches a server.

On a Mac (and an iPad with a keyboard), ⌘1 to ⌘3 open the people you possess, ⌘↩ sends, ⌘R refreshes, and ⇧⌘N goes
to the town's people to possess someone.

## The demo video

```sh
brew install ffmpeg
mac/scripts/record-demo.sh            # mac/build/demo/porchlight-county-hig.mp4
DEVICE="iPhone 17 Pro" mac/scripts/record-demo.sh out.mp4
```

The script boots a simulator (the newest iPhone, or `$DEVICE`), sets the 9:41 status bar, builds, and starts
`simctl io recordVideo`. Then it runs `HIGTourTests`, which drives the app the way a person would (nobody possessed yet, the town's
people, a filter, a person's sheet, Possess, "go to the store", a suggestion, the gauges, Others, then a town's map,
the zone filter, Dark Mode and swiping back) and appends each step to
`build/demo/events.jsonl` as it goes; the script switches the simulator to Dark Mode when the tour asks.

The tour launches the app with `HIGDEMO_LOG` set, which turns on its presentation mode (`DemoMode.swift`, iOS only):
it draws a dot on every real touch, and paints a small square in the screen's top-left corner, a new hue for each
caption logged. `overlay.py` finds the frame where each hue first shows, starts that caption there, and rounds the
screen's corners, which hides the square. Captions are timed by these marks rather than the clock because on a busy
Mac (a CI runner) the simulator's frames reach the recorder late, by an amount that drifts.

The video is shot in slow motion. A runner has no GPU, and its simulator draws only 10 to 20 frames a second while
anything moves. So the script sets `HIGDEMO_SLOW` (`$SLOW`, 8 by default; `SLOW=1` on a Mac with a GPU), and the app
runs that many times slower than life: Core Animation's clock on every window, and its own SwiftUI animations
(`Presentation.swift`). The tour stretches its pauses and drags to match and logs the factor. `overlay.py` then speeds
the recording back up as many times, into 60 fps. While the keyboard is up the app runs at full speed, because with
slowed layers XCUITest waits a minute for each key. `overlay.py` also repairs the recorder's timestamps, which
sometimes jump back by many seconds partway through.

CI does the same on every change to `mac/` (`.github/workflows/mac.yml`), and keeps the mp4 as the run's artifact.

## TestFlight

`.github/workflows/testflight.yml` archives the app for iOS (iPhone and iPad) and for macOS, and uploads both builds
to App Store Connect. It runs on every change to `mac/`, on pull requests from this repository as well as on `main`.
Signing is Xcode's automatic signing, driven by an App Store Connect API key: Xcode creates the certificates and
profiles it needs, and nothing is stored here but the key. Without the key the workflow still archives both platforms
unsigned, to check the release build, and uploads nothing.

Setting it up, once:

1. **The key.** In App Store Connect, Users and Access ▸ Integrations ▸ App Store Connect API ▸ Team Keys, generate a
   key with the **Admin** role (automatic signing on CI needs it to create the cloud-managed distribution
   certificate). Download the `.p8` (you can only do so once) and note the Key ID and the Issuer ID.
2. **The secrets.** With your Team ID from developer.apple.com ▸ Account ▸ Membership details:

   ```sh
   gh secret set APPLE_TEAM_ID
   gh secret set APPSTORE_KEY_ID
   gh secret set APPSTORE_ISSUER_ID
   gh secret set APPSTORE_KEY_P8 < AuthKey_XXXXXXXXXX.p8
   ```
3. **The app.** Register the bundle ID `com.joebad.porchlight.county` at developer.apple.com ▸ Identifiers (an
   explicit App ID), then in App Store Connect ▸ Apps ▸ ＋ ▸ New App create the app for **iOS and macOS** with that
   bundle ID. App Store Connect's API can't create apps, so this one step is by hand.
4. **Testers.** In the app's TestFlight tab, add an internal group with yourself in it and turn on automatic
   distribution, so each upload reaches your devices on its own.

**Two channels.** Every push builds the **testflight** channel, whose sign-in screen has the server menu, so you
can test against jbhs. For the App Store, run the workflow by hand with **channel: appstore** (Actions ▸ TestFlight ▸
Run workflow, or `gh workflow run testflight.yml -f channel=appstore`): that build signs in to production only.
Both land in TestFlight; submit only an appstore build for review.

After that each run uploads build `<run>.<attempt>` of version `MARKETING_VERSION`, and TestFlight offers it a few
minutes later, once App Store Connect has processed it. The app declares no encryption beyond HTTPS
(`ITSAppUsesNonExemptEncryption = NO`), so builds don't wait on the export-compliance question. 


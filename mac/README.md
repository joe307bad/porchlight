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
| `PorchlightCounty/CountyView.swift` | The split view: towns in the sidebar, search, pull to refresh. |
| `PorchlightCounty/TownView.swift` | A town's map (a `Canvas`), the glass zone filter over it, and the figures sheet. |
| `PorchlightCounty/SampleCounty.json` | The towns that come with the game, as the dev server answered for them. |
| `PorchlightCountyUITests/HIGTourTests.swift` | The tour the demo video records; each step names the guideline it shows. |
| `scripts/record-demo.sh` | Runs the tour on a simulator and records an mp4 with touch indicators and captions. |
| `PorchlightCounty/DemoMode.swift` | The presentation mode the tour runs the app in: a dot on each touch, and a sync mark for each caption. |
| `scripts/overlay.py` | Finds each caption's sync mark in the recording and lays the captions under the screen (ffmpeg). |
| `scripts/make-icon.py` | Draws the app icon from Lanternport's map (Pillow); its output is checked in. |
| `scripts/render-overlays.swift` | Draws the captions and the screen's rounded corners as PNGs, in the system font (AppKit). |

## Running it

Open `PorchlightCounty.xcodeproj`, pick an iPhone simulator or **My Mac**, and run. With nothing else set it shows
the bundled sample county.

To read a real server, edit the scheme (Product ▸ Scheme ▸ Edit Scheme ▸ Run ▸ Arguments) and turn on the two
environment variables, the same pair the Unity editor reads:

- `PORCHLIGHT_ORIGIN`: the server, such as `https://porchlight.joebad.com`
- `PORCHLIGHT_COOKIE`: `pl_session=…`, copied from a signed-in browser (devtools ▸ Application ▸ Cookies)

The app sends that cookie and no `Origin` header, which is what the server's
[two rules for /mp](https://porchlight.joebad.com/docs/signing-in#the-two-rules-for-mp) need. A shipping app would
sign in with `ASWebAuthenticationSession` instead, which needs the server to accept a callback to the app; that's
out of scope for a prototype.

To run on a real iPhone, choose your team under Signing & Capabilities.

## The demo video

```sh
brew install ffmpeg
mac/scripts/record-demo.sh            # mac/build/demo/porchlight-county-hig.mp4
DEVICE="iPhone 17 Pro" mac/scripts/record-demo.sh out.mp4
```

The script boots a simulator (the newest iPhone, or `$DEVICE`), sets the 9:41 status bar, builds, and starts
`simctl io recordVideo`. Then it runs `HIGTourTests`, which drives the app the way a person would (pull to refresh,
search, open a town, try the zone filter, open the figures, switch to Dark Mode, swipe back) and appends each step to
`build/demo/events.jsonl` as it goes; the script switches the simulator to Dark Mode when the tour asks.

The tour launches the app with `HIGDEMO_LOG` set, which turns on its presentation mode (`DemoMode.swift`, iOS only):
it draws a dot on every real touch, and paints a small square in the screen's top-left corner, a new hue for each
caption logged. `overlay.py` finds the frame where each hue first shows, starts that caption there, and rounds the
screen's corners, which hides the square. Captions are timed by these marks rather than the clock because on a busy
Mac (a CI runner) the simulator's frames reach the recorder late, by an amount that drifts.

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

After that each run uploads build `<run>.<attempt>` of version `MARKETING_VERSION`, and TestFlight offers it a few
minutes later, once App Store Connect has processed it. The app declares no encryption beyond HTTPS
(`ITSAppUsesNonExemptEncryption = NO`), so builds don't wait on the export-compliance question. The TestFlight build
shows the bundled sample county: the server and cookie are only read from Xcode's scheme.


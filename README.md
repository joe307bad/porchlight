# Porchlight

Porchlight is an online multiplayer game set inside a cozy town simulation. Every town is grown from a seed, with its streets, lots, shops and homes, and it lives through a whole simulated day: each resident keeps a routine of work, errands, school and evening walks, and the traffic on every road and junction comes from those trips. Players make a character, move into a house and explore a county of these towns together, on foot, by car or by plane, with [ink](https://github.com/inkle/ink) story missions the server serves as they go.

## Tech stack

| Layer | Tech | Where |
| --- | --- | --- |
| Game client | Unity 6000.6.5f1, C#, URP, Input System, UI Toolkit, TextMeshPro, glTFast | `unity/` |
| Shared game logic | Engine-free C# (town generator, county, traffic, town life, net client, missions) | `unity/Assets/Porchlight/Runtime/Shared` |
| Web build | Unity WebGL + `Porchlight.jslib` | `unity/Assets/Porchlight/Plugins/WebGL` |
| Desktop build | Unity macOS / Windows players, .NET launcher, [Velopack](https://velopack.io) updates | `desktop/` |
| Game + auth server | Node 23.6+ (TypeScript run natively), Express 5, Colyseus 0.17 | `server/` |
| Database | Postgres 17, Drizzle ORM | `server/drizzle`, `infra/dev` |
| Sign-in | Keycloak 26 in front of Google (OIDC, HttpOnly cookie sessions) | `infra/keycloak` |
| Town simulation | .NET 8 worker the server starts, built from the shared C# | `sim/` |
| Missions | ink (inkjs on the server, ink runtime in Unity) | `server/missions`, `unity/Assets/Ink` |
| Manage (admin / live map) | React 19, Vite 7, TypeScript; Playwright browser tests | `manage/` |
| Sim docs + blog | Vite, React, MDX, Tailwind; prerendered static site with an OG image per page | `site/` |
| Tests | `node --test`, .NET `Checks` harness | `server/test`, `manage/test`, `unity/Tools~/Checks` |
| Hosting | One EC2 box, Caddy, Docker Compose, Terraform | `infra/` |
| CI / CD | GitHub Actions (WebGL deploy, desktop releases, missions) | `.github/workflows` |

## Running and debugging the web version

**Needs:** Node 23.6+, Docker (for sign-in and multiplayer), the .NET 8+ SDK (for the server's town sim), and Unity 6000.6.5f1 with WebGL support (to build the game).

```sh
./dev.sh            # Keycloak + Postgres (Docker), the server, Manage, the game at http://localhost:5173/
./dev.sh --build    # rebuild the WebGL game first, even if it looks up to date
```

Sign in as **dev / dev**. `dev.sh` rebuilds the game, Manage and the sim only when their sources are newer than the last build. It can't rebuild the game while the Unity editor has `unity/` open, so close the editor first.

Without Docker there's no sign-in. The game opens in dev mode and you play alone: grow towns from a seed and explore them.

**Debugging:**

- **The game in the browser:** use the browser's devtools console, where Unity's `Debug.Log` output appears. Network → WS shows the `/mp` Colyseus traffic.
- **Faster iteration in the editor:** open `unity/`, open `Assets/Porchlight/Scenes/Boot.unity` and press Play. That gives you breakpoints (Rider / VS Code) without a WebGL build. To play against the local server, set `PORCHLIGHT_ORIGIN=http://localhost:5173`, and set `PORCHLIGHT_COOKIE=pl_session=<value>` with a session cookie copied from a signed-in browser. Without the cookie the editor starts in dev mode.
- **The server:** its logs (and the sim's) print in the `./dev.sh` terminal. It runs under `node --watch`, so server edits restart it. Tests: `npm --prefix server test`.
- **Live state:** Manage, at http://localhost:5173/manage/, shows every car, townsperson and player on the county map. For hot-reloading Manage itself, run `npm --prefix manage run dev`.
- **Sign-in and data:** the Keycloak admin is at http://localhost:8080/ (admin / admin). Postgres is at `localhost:5434`, database `city`, user `game`, password `devpassword`.
- **Logic checks with no Unity:** `dotnet run --project "unity/Tools~/Checks" -- <check>`. The list of checks is in [`unity/README.md`](unity/README.md#checks).

## Running and debugging the native Mac version

**Needs**, on the Mac: Unity 6000.6.5f1 with Mac Build Support, and Node 23.6+. Close the editor on `unity/` before building.

The dev app connects to a dev server, which is your own dev machine (`devbox` here; any name on your tailnet or LAN):

```sh
# on devbox: the server, sign-in and Manage at http://devbox:5173, without the web game
./dev.sh --host devbox --no-game

# on the Mac: pull, build "Porchlight Dev" and open it pointed at devbox (sign in as dev / dev)
export PORCHLIGHT_SERVER=http://devbox:5173     # once, in your shell's profile
desktop/dev-mac.sh
desktop/dev-mac.sh --no-pull                    # build your local changes without pulling
desktop/dev-mac.sh --server http://other:5173   # another server (--server live for production)
desktop/dev-mac.sh --open                       # reopen the last build, no pull or build
```

**Porchlight Dev** is a separate app from the released one. It has its own bundle id, and it keeps its own session and server choice in `~/Library/Application Support/Porchlight/Porchlight Dev`. You can switch its server from the sign-in card or the sidebar's Settings.

**Debugging:**

- **Player log:** `tail -f ~/Library/Logs/Porchlight/Porchlight\ Dev/Player.log`.
- **Build log:** `unity/Logs/build-mac.log`, when a build fails.
- **Server side:** the logs are in the `./dev.sh` terminal on devbox, and Manage is at http://devbox:5173/manage/. Restart `./dev.sh` there after server changes, so the Mac tests current code.
- **Breakpoints:** run the game in the Unity editor on the Mac with `PORCHLIGHT_ORIGIN=http://devbox:5173`, as in the web section above.
- **Headless smoke test:** build macOS (**Porchlight ▸ Build macOS**), then run `PORCHLIGHT_SMOKE=1 unity/Builds/macOS/Porchlight.app/Contents/MacOS/Porchlight -batchmode -logFile -`.
- **Released app:** `desktop/prod-mac.sh` wipes every trace of Porchlight and installs the newest GitHub release, exactly as a player gets it. The released app always plays on the live server. Its updater log is `~/Library/Logs/velopack_Porchlight.log`.

For how desktop releases, the launcher and native sign-in work, see [`desktop/README.md`](desktop/README.md).

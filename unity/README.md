# Porchlight

The game: sign in, make a character, choose a town and a house in it, then walk and drive its streets with everyone else who's there, playing missions for rewards. With no sign-in service it starts blank in dev mode, where you grow towns from a seed, see their blueprints and explore them alone. It's a Unity 6000.6.5f1 project in C#, using URP, the Input System, UI Toolkit, TextMeshPro and glTFast. It builds for the web (WebGL) and is set up for consoles and desktop.

The server is `server/`, Node and Colyseus. It handles sign-in, the characters, the shared town rooms, and the missions: [ink](https://github.com/inkle/ink) stories in `server/missions` that the server compiles and the game plays, so new ones need no new build (see `server/missions/README.md`).

## Layout

| Folder | What's in it |
| --- | --- |
| `Assets/Porchlight/Runtime/Shared` | Engine-free C#: the town generator, the county the towns make (`County/`: where each goes, the highways between them, which room owns which ground, and each road space as a town of its own), the explore simulation (walking, driving, traffic, directions), the town's life (`Life/`: its people's days by the county clock, their cars queueing and parking, the bus; [docs/town-life.md](../docs/town-life.md)), the network client (msgpack, the Colyseus schema decoder, rooms), and missions as they play (`Missions/`, running ink). It builds on plain .NET too, so `Tools~/Checks` can test it without Unity. |
| `Assets/Porchlight/Runtime/Game` | The Unity side. `Rendering`: the 3D town as GameObjects, people, cars, the sky and lights. `UI`: the blueprint, sidebar, overlay, sign-in, character picker and a mission's conversation (UI Toolkit). `App`: the explore view, input, a mission's people and parking spots (`MissionPlay`), driving the county from town to town (`CountyDrive`), and the app itself (`PorchlightApp`). `Net`: multiplayer, accounts, the mission list, and the platform layer. |
| `Assets/Ink` | ink's runtime engine, as it is upstream (MIT), which plays the missions. |
| `Assets/Porchlight/Models` | The Kenney and RG Poly models (glTF), imported by glTFast. |
| `Assets/Porchlight/Editor` | `Setup.cs`, which sets up the project and makes the builds (the **Porchlight** menu, or batch mode). `Library.cs` turns the models into the game's prefabs. |
| `Assets/Porchlight/Resources/Porchlight` | Fonts, the UI's stylesheet (`UI/Porchlight.uss`) and panel settings, and the generated model library. |
| `Assets/Porchlight/Plugins/WebGL` | `Porchlight.jslib`: the browser side of the platform layer (WebSockets, the page's URL, storage, downloads). |
| `Assets/WebGLTemplates/Porchlight` | The page around the WebGL build. |
| `Tools~` | `Checks` (the .NET test harness), `net/server.ts` (a throwaway game server for the network check), `serve.mjs` (serves a build for development), and `check.sh`. |

## How it draws

Everything is Unity's own; there are no custom shaders:

- **Models:** glTFast imports the models. **Porchlight ▸ Set Up Project** runs `Editor/Library.cs`, which turns each model into a prefab with URP Lit materials and records its bounds. For the city kits, it also masks each colour map's window glass so the windows can glow at night, and cuts the tall kits' big panes into a grid of smaller ones. All of this goes in `Assets/Porchlight/Generated` and `Resources/Porchlight/Library.asset`, which are gitignored.
- **Our own models:** the street furniture, park kit, signals, fountain, pond, sheds and the turrets, steeples and cupolas stood on buildings are Blender scripts in `Tools~/streets` and `Tools~/park`, made in the Kenney kits' chunky style and palette. The add-ons that sit on a building use its kit's colour map, so they take its colour variation and their windows glow. What dresses a town with them (front yards, hydrants, lit shop signs, billboards, flags, ponds) is in `Rendering/Streetscape.cs` and `Rendering/Skyline.cs`; see [docs/streetscape.md](../docs/streetscape.md).
- **People:** the characters share one armature. Their clips (`people/animations.glb`) are rebound to it, and an Animator controller blends idle, walk and run by pace, with jump, fall and land in the air.
- **The town:** GameObjects. What never moves is combined with static batching. Procedural parts (ground, roads, walls) are meshes coloured through a palette texture, so they draw with URP Lit like everything else.
- **Light:** a directional sun with URP soft shadows, Trilight ambient, and linear fog for the close-up camera. Clouds by day and twinkling stars by night are particle-material quads on a shell round the camera, drawn first and nearer than the fog (plus flat clouds over the town for the orbit camera). A global volume adds bloom and Neutral tonemapping. At night, bulbs and windows glow, and a few real point lights follow the street lamps nearest the camera.
- **Quality on the web** (`Rendering/RenderQuality.cs`): the web build picks a tier and moves it with the frame rate, judged once a second from the median frame of the last two (two slow judgements under 40 fps drop a tier; eight at 55 or better climb one, not straight back into one that was just too slow). Tier 3 is the look as built (native players keep it); the web starts at 2 (one pixel per CSS pixel, one shadow cascade to 80 tiles); 1 drops HDR and bloom, hard shadows, 2x MSAA, 0.85 of a CSS pixel; 0 has no shadows, MSAA or post at 0.7. On the web the close camera also stops at its fog's end where the fog is the sky's colour. `?PORCHLIGHT_QUALITY=0..3` pins a tier (`auto` turns the moving on natively), `?PORCHLIGHT_SRP_BATCHER=1|0` the SRP batcher. The web player is compiled for speed (IL2CPP Master, OptimizeSpeed, Runtime Speed: `Setup.WebGLSpeed`; not with LTO, whose link ran CI out of memory). Why: [docs/beta-2026-12-15.md](../docs/beta-2026-12-15.md).
- **Memory on the web** (`Rendering/Lean.cs`): the wasm heap (4 GB at most, never given back) holds the managed heap, Unity's memory and every mesh's CPU copy, and the web build collects garbage only between frames, so the tab grows by the most garbage any one frame makes. So on the web a town's traffic is made, begun and caught up a share a frame (`Traffic.Steps`, `TownLife.BeginSteps`, `Traffic.CatchUp`); only rooms near you are furnished; a town's meshes are freed once batched, and its ground, roads and lit signs keep only their GPU copy; and the collector's slice is a share of the frame (12%), not a fixed 3 ms. `?PORCHLIGHT_LEAN_WARM|ROOMS|FREE|COPIES=0|1` turn each off or on, `?PORCHLIGHT_LEAN_GC=<share>` sets the collector's (0: Unity's own), and `?PORCHLIGHT_MEMLOG=<s>` logs what's held every so many seconds (`App/MemoryReport`). Why: [docs/beta-2026-12-18.md](../docs/beta-2026-12-18.md).
- **The frame rate:** the sidebar's foot shows fps over the last half second and the worst frame over the last second ("58 fps · worst 21 ms", and "· quality 2" while the web's tiers are on), on every platform (`App/FrameStats`, `UI/Sidebar`).
- **Showing through buildings:** two URP Render Objects passes. One draws you (and the car you drive) in orange wherever you're hidden. The other draws name tags (TextMeshPro) over everything.

## Driving the county

Signed in, the town on screen is one of the county's (see `infra/README.md`, The county), and you can drive out of any of its gates along the highway to the next town, or take a plane and fly anywhere over the fields, with no loading screen. `CountyDrive` does it:

- **Spaces:** each town, the junction north of Porchlight, each of your empty plots and each highway (one space gate to gate; towns are 120 tiles of countryside apart) is a space with its own tile grid; a road space is built as a town of its own (`County/RoadSpaces`), so walking, driving and drawing take it as they are. You're in one at a time; next to each other they overlap a little (a highway reaches 3 tiles into the town at its end), so the car is on both while it crosses.
- **Building as you go:** road spaces within 240 tiles of you are built, and the nearest towns within 330 (two at most: the one you're in and the next), a few milliseconds a frame. Off the web a town grows on a worker thread; on the web a stage a step. Spaces well behind are let go. What's built when is `County/CountyBuild`, held to it by `Checks build`:
  - a road space and a town are built side by side, each with a job of its own. Built one at a time, the town ahead held up the junction on the web (5 ms a frame at 10 fps is 50 ms of work a second, and a town is seconds of it), so every drive through the north junction was a loading bar (beta, issue #40);
  - road spaces go in the order you'll reach them: the next space from where you'll be in a few seconds, then the one after, those on the way to the town you're heading for first. A road you'll soon be on goes before a town you won't; a side road or a station waits for the town;
  - a town half built is set aside, not thrown away, when another comes nearer, and carries on where it was;
  - a frame's share is 5 ms, or 15% of how long frames are taking if that's more (up to 15 ms), so a slow machine isn't also the one that builds slowest; held at an edge, 28 ms or half a frame (up to 60);
  - the loading bar only comes up once you've been held 0.6 s, so a space a frame or two from ready doesn't flash one. A town's parts (its houses, its rooms) are each still built in one go, so a big town can cost a hitch of a frame or two as it goes up.
- **A town's street life, made ahead:** its traffic (`Traffic`: the road network, router and everyone's day, a quarter of a second for Porchlight) is made and started on a worker thread as the town builds, and its cars, signals and stalls a few a frame (`Rendering/StreetLife`), so crossing into it only hands them over. Made in the frame you crossed, it stalled the game most of a second at Porchlight's edge. Leaving a town keeps them (its cars hidden) for coming back, bound to a fresh traffic made off the main thread (each car slot's model is the same every time). Running the town here (no server sim), a traffic started ahead is caught up to the time now 4 ms of work a frame (`Traffic.CatchUp`). On the web, with no threads, the traffic is still made in one step, while the town builds, not as you cross.
- **Moving in:** over the line into the next space, once it's built, the view moves into it (`ExploreView.SwitchSpace`): you and the car you're driving carry on, in its terms; the space you've left keeps nothing of yours. The space you're in is always at the scene's origin, so every built space shifts by the same amount and nothing on screen moves. If the next space isn't built yet, you wait at its edge. Missions keep you in the town you started them in, and start only in a town.
- **Nothing changes at the line:**
  - the weather carries on into the next space: the drops and flakes in the air, how wet and how grey it is (`Weather.HandOn`);
  - the clouds keep to the world, not the scene (`Sky.Shift`);
  - the street lamps of every built space are lit to the county's one dusk, so a town's lamps are already on as you drive up to it.
- **The countryside:** one ground under the whole county, with holes for the towns. Off a town's map is open country. On foot you can walk anywhere on it that's level: off any space's map, along the railway, and round and between stations, highways and towns (`County/CountyWalk`; a space not built yet you can step 2 tiles into, and you're held there with the loading bar while it's built). Only a station's tracks beside its platform, where a train stands, are closed (`TownModel.TRACKSIDE`); hills stop you where they rise 0.15 tiles. A plane flies low over all of it, lands in a field and taxis on it; its turbo in the air is 22.2 tiles a second, three times its cruise. A car keeps to the map it's on and drives on to the next space only by road. On a highway's stretch it keeps to the verge too, where that stretch draws its own ground. The way shown keeps to the map as well: the minimap and the big map's Town tab show it only as far as the town's edge, and its dots are drawn only on spaces already built.
- **Winding roads and hills:** each highway winds either side of its curve (up to about 40 tiles, an S every 380 or so), still leaving each gate straight. `server/src/county.ts` winds it the same, using only sums and products. Away from the roads and towns the countryside rises into rolling hills, up to 11 tiles high (`County/CountyTerrain`): it's flat for 12 tiles either side of a highway and round every town, junction and plot, then rises over 40 more. A stretch draws its own ground only 10 tiles either side of its road and leaves the rest to the hills. Cars and walkers keep to the flat, and a plane flies over the hills.
- **The County tab:** on the big map (Tab, or LB/RB on a pad), the whole county at a glance: every town named, your own in purple, the highways out of Porchlight to them, the hills shaded, you, and on a trip the way there.
- **Directions across the county:** under your name, a button for each house on the account (yours and your other characters') in this town or any town of the county, your own towns too. The dotted line and the turn-by-turn steps lead you out by the right gate, along each stretch of highway and through the junction, then along the town's streets to the door. Each second, `County/CountyRoute` works out where to head in the space you're in, and the way is kept from space to space. The dotted line runs on along the highways all the way to the town's gate. Its dots are laid back from that far end, so they stay where they are as you drive, and over a hand-over they're drawn again exactly where they were. `Checks county` follows those directions with each space's real streets, from Porchlight and from Lanternport to a house in each of your towns.
- **Rooms:** over into another room's ground (see The county), this tab leaves its room and joins that one, carrying on from where it is; `NetFrame` gives each room positions in its own terms, and shares the room's traffic and townsfolk only while you're in its town (on the road, your traffic is your own).

## Running it

**In the editor:** open `unity/` in Unity 6000.6.5f1. A fresh checkout builds its model library as it opens; run **Porchlight ▸ Set Up Project** to rebuild it. Then open `Assets/Porchlight/Scenes/Boot.unity` and press Play.

Off the web there's no page address and no browser cookies. The game talks to `PORCHLIGHT_ORIGIN`, else the server chosen in its Settings (a dev build of the desktop app's, `-porchlightServer <url>` at launch), else `http://localhost:3017` (the desktop app: the live server). It starts in dev mode unless you hand it a session with `PORCHLIGHT_COOKIE=pl_session=<value>` (copy it from a signed-in browser). The desktop app as released ignores all of these and always plays on the live server (`Shared/Net/ServerChoice.cs`; see desktop/README.md).

**In the browser:** from the repository root, run

```
./dev.sh
```

This starts Keycloak, the database and the server. It builds the game if there's no build yet, and serves it at http://localhost:5173/ (sign in as dev / dev). After changing the game, run `./dev.sh --build`, or **Porchlight ▸ Build WebGL** in the editor.

**Deploys:** pushing to `main` builds the WebGL player in CI and ships it. See `infra/README.md`.

## Checks

```
dotnet run --project "unity/Tools~/Checks" -- towns 60     # towns grow with every invariant checked, and repeat exactly
dotnet run --project "unity/Tools~/Checks" -- plan         # towns planned like real ones: road hierarchy, ring road, eras, transect, neighbourhoods, second centre (docs/city-research.md §1)
dotnet run --project "unity/Tools~/Checks" -- zoning       # every building zoned, towns balanced; shops, services, parks and industry where real towns put them (docs/town-shops.md)
dotnet run --project "unity/Tools~/Checks" -- bridges      # every bridge's walls and parapets stop short of the streets it meets at the water's edge or crosses on its deck
dotnet run --project "unity/Tools~/Checks" -c Release -- design server/towns          # the junction design: lanes, pockets, roundabouts, slip roads; each slip road driven, no sidewalk over a ring or slip
dotnet run --project "unity/Tools~/Checks" -c Release -- junctions server/towns/porchlight.json /tmp/j rings   # PNGs of the designed junctions from above (rings, slips, pockets or all; ZOOM=1 closer)
dotnet run --project "unity/Tools~/Checks" -c Release -- traffic-day server/towns 2   # a whole day of each town's life: nobody stuck, the same twice
dotnet run --project "unity/Tools~/Checks" -c Release -- life server/towns            # the town's life rule by rule (docs/town-life.md §12)
dotnet run --project "unity/Tools~/Checks" -c Release -- calendar server/towns        # weekends, holidays, 180 school days, the school run, market day (docs/town-calendar.md)
dotnet run --project "unity/Tools~/Checks" -c Release -- company server/towns         # townsfolk stopped and led about by a player: held where they're said to be, then back to their day (docs/npc-company.md)
dotnet run --project "unity/Tools~/Checks" -- roam                                   # on foot from every station along the line, past the tracks and over the highway into the fields: nothing in the way but hills, towns and the trackside
dotnet run --project "unity/Tools~/Checks" -- signs server/towns                     # every shop sign on its own front: off the door, flat on the wall or its bracket on it, high enough to walk under, not too big (docs/streetscape.md#signs)
dotnet run --project "unity/Tools~/Checks" -- together                                # hugs, high fives and picnics: the act string, a picnic's seats, where two stand (docs/interactions.md)
dotnet run --project "unity/Tools~/Checks" -c Release -- walks server/towns           # nobody wanders: walks are part of people's days, on foot, there and home again
dotnet run --project "unity/Tools~/Checks" -c Release -- lamps server/towns           # parked cars flagged parked (their lamps off), over the wire too
dotnet run --project "unity/Tools~/Checks" -- sky                                    # no stars by day
dotnet run --project "unity/Tools~/Checks" -- storefronts server/towns               # every shop a name, display and sign of its own; each town's signs coherent
dotnet run --project "unity/Tools~/Checks" -- buildingedits server/towns             # an editor's buildings taken away, changed, named, favourites rematched; slips asked for
dotnet run --project "unity/Tools~/Checks" -- drawnroads server/towns 4              # the land shaped round a drawn street: no lake against it, no puddle, no new rock, graded; its ends joined
dotnet run --project "unity/Tools~/Checks" -- editroads server/towns 3               # an existing road changed: a street curved, cornered, squared off; a main road bent; laid as drawn, the old one gone
dotnet run --project "unity/Tools~/Checks" -- bulbs server/towns 24                  # no two cul-de-sacs' bulbs overlap
dotnet run --project "unity/Tools~/Checks" -- displays                             # shop windows and floors dressed for what each sells; the models' real sizes
dotnet run --project "unity/Tools~/Checks" -- camera                                 # running, the close camera comes round behind you: the side arrows turn you
dotnet run --project "unity/Tools~/Checks" -c Release -- arrival server/towns          # driving into a town hands over its street life made ahead: the same cars, signals and stalls on a fresh traffic, caught up a few ms a frame
dotnet run --project "unity/Tools~/Checks" -- county server/test/county-vectors.json   # the county lays out, drives end to end, and the server's copy agrees
dotnet run --project "unity/Tools~/Checks" -- build                                  # what's built as you drive: through the junction to each of your towns at 10 and 25 fps, never held at a road space long enough for the loading bar

node unity/Tools~/net/server.ts                              # a game server; prints a line of JSON
dotnet run --project "unity/Tools~/Checks" -- net '<that line>'   # two C# clients play it

(cd server && node scripts/mission.ts delivery) > /tmp/delivery.json
dotnet run --project "unity/Tools~/Checks" -- mission /tmp/delivery.json   # a mission plays to its end
dotnet run --project "unity/Tools~/Checks" -- sleigh      # the presents mission's flying: rings, landings, chimneys
```

The Christmas models (Santa on the people's armature, the sleigh and its nine reindeer, the tree and the present) are made in Blender by `Tools~/christmas/christmas.py`; `Tools~/santa-smoke.sh` builds the macOS player and plays the presents mission through headless.

To smoke-test the whole app without a window, build macOS (**Porchlight ▸ Build macOS**) and run it like this:

```
PORCHLIGHT_SMOKE=1 Builds/macOS/Porchlight.app/Contents/MacOS/Porchlight -batchmode -logFile -
```

It grows a town, explores, auto-walks for 8 seconds, goes back to the map, regenerates and quits, logging `smoke:` lines along the way. Leave out `-nographics`: without a GPU, text and instanced drawing throw.

`Tools~/check.sh` compile-checks every assembly with `dotnet`, using the `.csproj` files Unity generates.

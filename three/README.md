# Porchlight in Three.js

A second frontend for Porchlight's county, built from the docs (`site/`, "building a UI on top of the town
simulation") on Three.js, at feature parity with Manage's live view (`manage/`), and held to **60 frames a second in
the browser** above everything else.

It talks to the server exactly as Manage does, through the routes the docs describe, and needs nothing new from it:
the traffic feed (`/mp/traffic/feed`, `/mp/traffic/focus`), the county map (`/mp/traffic/county`), the simulation's
answers (`/mp/sim/*`), directions (`/mp/goto`) and the game's sign-in (`/auth/*`).

```sh
npm --prefix three install
npm --prefix three run dev           # http://127.0.0.1:5175/three/, /auth and /mp proxied to the server on :3017
open 'http://127.0.0.1:5175/three/?mock=1&busy=2'   # no server: a made-up county, ~25,000 things moving
npm --prefix three test              # the feed, the smoothing, the breadcrumbs
npm --prefix three run test:perf     # the frame budget, in headless Chromium (see "Measuring" below)
npm --prefix three run build         # dist/, served at /three/ by ./dev.sh (unity/Tools~/serve.mjs)
```

The dev server rewrites the `Origin` of what it proxies to `APP_URL` (default `http://localhost:5173`), as the docs'
"Serving your own UI" asks, so sign in there first (the session cookie is the server's and shared by port), or run
`./dev.sh` and open `/three/` on its address.

## What keeps it at 60

A frame has 16.7 ms. The page spends about 3 ms of it on the main thread with 25,000 cars and people moving (see
"Measuring"), and leaves the rest to the GPU, which draws the whole county in about 20 draw calls.

| Where the time would go | What this does instead |
| --- | --- |
| Reading the feed (tens of kB, 10 times a second) | A Web Worker reads the stream and puts frames back together; only the positions frame's bytes are handed over (transferred, not copied). The main thread reads each record straight into the World's typed arrays: no objects, no strings per car. |
| Moving 25,000 things smoothly between frames | `World.step` eases every car and person toward where the feed says, carrying them on at their speed between frames, in flat `Float32Array`s (no allocation in the frame). |
| Drawing them | One instanced draw for all the cars, one for all the people, one for trains; each frame the instance buffer (x, y, heading, colour word) is filled by index for only what's in view, and only that much is uploaded. The vertex shader turns and places each, colours it by speed from a palette uniform, fades it when it's out of a player's reach, and never lets it shrink under 2–3 pixels. |
| Drawing the county itself | Built once (`gl/still.ts`): the ground, the streets (ribbons whose width the shader holds to a minimum in pixels, so a lane stays visible far out), the buildings (one merged mesh of boxes), parks, trees (instanced), rail, stations, a handful of meshes in all. The camera moving costs nothing but a uniform. |
| Lamps, stop signs, people indoors | Instanced discs, a colour a layer; refilled from the simulation's answers, indoors only when the towns' life changes (every 5 s). |
| Text | Two 2D canvases over the map: town and street names, park words and congestion numbers are drawn only when the view changes; players' names and rings, the followed one's way ahead and the trains' names each frame, and only while there are any. |
| React | Never in the frame. The panel reads the World four times a second; hover text is throttled to 20 a second. |
| A slow GPU | A governor watches the frame time: held over 18.5 ms for half a second, it draws at a lower resolution (0.6× the screen's pixels at the least); held well under for three seconds, it steps back up. The fps badge (bottom left; click it for more) shows how it's doing. |
| Hidden tab | Nothing drawn (requestAnimationFrame stops); the feed keeps coming, so the map is current the moment it's back. |

The camera is orthographic: a tile is `scale` pixels across, close in or far out, as on Manage's canvas, and
everything Manage measures in pixels (the click radius, the minimum dot size, when street names and lights appear)
means the same here. It looks straight down until tilted: **3D**, shift-drag or the middle button turns and tilts it,
and the buildings stand up.

## On a phone

| Gesture | Does |
| --- | --- |
| One finger | Pan; a tap picks what's under it (a little more forgivingly than a click) and shows its line, as hovering would |
| Press and hold | The spot menu (directions, take them there), as a right-click |
| Pinch | Zoom about the fingers |
| Twist | Turn the map (past a small threshold, so a pinch doesn't wobble it) |
| Two fingers up or down together | Tilt |
| Double-tap | Zoom in |
| **+ / −** (bottom right) | Zoom; the compass under them, once turned or tilted, puts it back north-up and flat |

Under 720 px wide the panel sits under the map and starts folded (Show opens it); on touch screens rows, buttons and
checkboxes are finger-sized.

## Playing

**▶ Play** on the map plays one of the account's characters in the county, as the game does: choose one (or make
one, with a name and one of the game's looks, and give them a home town), and they're in their town's room
(`/mp/matchmake` → the `city` room, docs: reference/player-rooms), at their house or where they last were.

| | |
| --- | --- |
| On foot | Walk, run (3.4 tiles/s), sprint (1.8×, 2.4× with the sprint unlock), jump (about 0.2 tiles, higher held). Buildings are solid; you slide along them. |
| Cars | **G** (or **Drive**) beside a traffic car takes it (`take` "t12") and you drive it: top speed 5.2, boost 3.4× that, the game's steering, braking and reverse. Getting out leaves it parked where you can get back in. Beside a player who's driving, you ride along as their passenger (`ride` = their session). |
| The train | Where a County Loop train stands at a station with its doors open (from 1.5 s after it stops until 3.5 s before it goes), walk in through a door on the platform's side, or **T** (or **Board**) beside one, if the account has All aboard (the `train` unlock), as in the game. Aboard you walk about the carriages, between their walls and benches; you're carried along, the room told where you are in the train (`ride` = "train:g:u:v"), from town to town. At a station walk out through an open door, or **T**, onto the platform. |
| Towns | Crossing onto another room's ground (a town's rectangle, a highway's nearer end, the account's north room for the junction and lone stations: `play/rooms.ts`, the server's `roomAt`) joins that room with `arrive`, as you go; at once aboard the train. |
| The room | Moves at the game's rate (every 33 ms while moving, for 300 ms after, then once a second), `pong` to its `ping`, `correct` obeyed, its close codes told. Traffic and other players come from the feed, as on the map, so the room's own traffic messages aren't decoded. |

Controls: **WASD**/arrows, **Shift** run (boost), **Space** jump (brake), **G** car, **T** train, drag to look round,
the wheel to come in or go out, **Esc** back to the map. On a touch screen: a thumbstick wherever the left thumb lands,
drag on the right half to look round (pinch to come in or go out), and buttons for Run/Boost, Jump/Brake, Drive/Get
out and Board/Get off as they apply.

### Playing with the game

Someone in `/three/` and someone in the Unity game (desktop or its web build) are in the same rooms, see each other,
and do things together:

- **Cars.** Beside a player who's driving, **G** rides along as their passenger (`ride` = their session, anim 5),
  whichever of the two is driving; a traffic car taken (`take` "t12") is gone from everyone's traffic.
- **Trains.** The County Loop is laid out as the game lays it (`play/train.ts`, from Shared/Rail's RailLine,
  Timetable, Carriage and RailRide): each train on its own track 2.5 tiles to the right of the way it goes, each of its
  three carriages the chord between two bogies spaced along that track, an island platform between the tracks at
  each station with its left doors onto it. Aboard, where you are is told in the train's own terms (u 0.25–18.75 along
  it from its back, v 0.75–2.25 across it from its left), exactly as the game tells its own, and each client works out
  where that is from its own copy of the train, so riders are where their train is rather than a move behind it.
  Others aboard (in your room) are drawn on its floor from their tag; the train you're in has its roofs off, so you
  can see in.
- **Departure boards.** Over each end of every platform, a gantry with a screen on both faces says what the game's say
  (Trains.cs StationText, RailBoards.Departures): the station, the county's time, and each train's next call there,
  where it goes on to and when ("1:26", "Due", "Boarding", "Departing"), soonest first, the other line's too at the
  junction. The feed has only each train's position a second; its calls are found where it stands still near a
  station, its pulling in put between samples as if braking evenly (Timetable.BRAKE), which puts every call within a fraction of a second of the
  game's (each stand comes out its whole DWELL), so both boards count down together. Each station's screens are one mesh on one
  canvas, written only near you and only when what it says changes (about 0.03 ms, once a second).

Checked against the game's WebGL build, both in one county: riding along in each other's cars, then boarding
Sunrise together at Porchlight and riding it through Lanternport and Ember Crossing. At a stop, where `/three/` put
the game's player from their tag and where the game itself said they were differed by 0.04 tiles.

### Street level

Playing draws the county as it would stand (`gl/street.ts`, `gl/models.ts`, `gl/env.ts`), not the map's flat look:
a sky with clouds and a low sun, a haze the far towns melt into, farmland and woods between the towns and lawns in
them; streets with pavements (slabs), kerbs, lane markings and zebra crossings at junctions; the railway on ballast and
sleepers, two tracks with an island platform between them at each station (its crossing at the town end, a
shelter, lamps and departure boards on it); houses with pitched roofs, chimneys, front doors facing the street, driveways with a
car on some, brick flats, shop fronts, glass offices, sheds and stone civic buildings, each wall with its windows; the
sun's shadows of every building laid on the ground, and the ground darkened where it meets a wall. Clouds' shadows
drift over everything, and what moves darkens as it passes through a building's shadow. Residential streets have a
grass verge between kerb and pavement with the street trees in it; houses have fascia under the eaves, shutters on
some, a mailbox at the end of the path and a picket fence on some; shops have striped awnings; hydrants stand along
the pavements; tree crowns are lumpy and sway; blades of grass grow on the lawns round the player. Traffic, people,
trains and signals swap to street models: rounded cars with glass, wheels, hubs, plates and tail lamps that light
when they stop, people with shoulders, hands, hair and eyes whose legs and arms swing as they walk, carriages with
windows, signals with three lenses, the lit one glowing.

Out past the towns the land rolls (`gl/terrain.ts`): broad hills with smaller ones over them, lakes in the hollows,
flat wherever anything's built (towns, parks, highways and the railway, eased in over 50 tiles), and mountains rising
past the county's edge, ridge on ridge, with a tree line, bare rock on the steep and snow on the tops. Farmland,
woods and grass are painted by where they are; the haze thins with height, so the peaks stand clear over the valley
mist and turn blue with distance. Farmsteads (a barn, a silo, the farmhouse) sit on the farmland, wind turbines turn
on the higher ground, boulders lie on the slopes and telephone poles carry sagging wires along the highways.

Buildings have their small parts (`gl/walls.ts`): sills and heads at every window, cornices and string courses,
parapets on flat roofs with AC units, vents and water tanks on them, plant rooms and masts on the offices, gutters and
downpipes, hipped roofs on some houses, porches with posts, rails, a lamp and steps (or a door hood), capped chimneys,
bushes along the front; a spire and finial on the church, a portico with columns and a pediment on the civic
buildings, a petrol station's canopy and pumps, roller shutters on sheds and the fire station, and the shops' and
civic buildings' names on signs (`gl/signs.ts`, one canvas atlas). Doors swing: every front door is a leaf hung on
its hinge that opens as someone comes up to it (you, other players or the townspeople) and closes behind them; double
doors open both ways, shops' are glass. Cars come in five bodies (saloon, hatchback, SUV, pickup, van), each with
bevelled panels, a glasshouse with pillars, arches, rims, grille, bumpers, mirrors and handles.

How it stays at 60:

- No textures: every surface's detail (bricks, siding, windows and the room behind them, slabs, asphalt grain,
  crops in rows, leaves) is worked out per pixel from where it is, and fades to its average colour when a pixel covers
  more than the pattern (no shimmer, nothing to download).
- The sun doesn't move, so building shadows are polygons laid on the ground once (overlapping ones drawn once a
  pixel, by depth), and each moving thing carries a soft shadow quad in its own draw call.
- Buildings are merged into 64-tile cells, so whatever's behind the camera or past the haze isn't drawn; trees, firs,
  lamps, hydrants, mailboxes and driveway cars are instanced, refilled each frame with only those near and ahead, and
  past 45 tiles drawn with a lighter model; traffic and townspeople likewise (light models past 45 and 30 tiles, none
  behind the camera). Street ribbons are a mesh a town, so towns behind are skipped, with joints only where a line
  turns: about 0.5–0.65M triangles a frame in town.
- The grass blades are one instanced draw over a 7-tile patch round the camera, on a fixed lattice (so it doesn't
  swim), regrown every 1.6 tiles and shrinking to nothing at its edge; none at the lowest quality.
- The land is one height grid (4 tiles a point) with the sun's shading baked in once, cut into 192-tile chunks
  (those behind and past the haze not drawn); everything in the street reads its height from the same grid on the
  GPU (a two-channel half-float texture), so nothing stores its own. The hills and mountains past the street's far
  plane are a second pass, drawn first with their own camera (out to 6,000 tiles, coarse: every 4th point) before the
  depth is cleared, so the street keeps its depth precision.
- The buildings' small parts would be most of the county's triangles (about 4.5M), so they're made a 48-tile cell at
  a time as you come within 110 tiles, a fraction of a millisecond a frame (less going fast), and let go well behind.
  The choices that depend on what's round a building (its street side, room for a porch) are kept from the first
  pass, so a cell made again is the same.
- Doors are instanced, a layer for each shape, and only those within 0.75 of the detail range are filled; each one's
  swing eases toward open while someone's within reach of it.
- Car bodies are one merged mesh with every variant in it; the vertex shader keeps the one a car's hash picks and
  sends the rest off-screen, so they're still a single draw.
- The instanced layers are refilled only once the camera's moved 0.6 tiles or turned a little.
- Every street shader is compiled when play starts, so nothing stalls the first time it's seen.
- The governor first drops pixels (as on the map); if a GPU is still slow at the fewest, the street draws less (2 to
  0: nearer, in a thicker haze) and climbs back when it can. `?quality=0`–`2` pins it.
- The vignette is CSS over the canvas, not a pass of the GPU's.

### People

You, other players and the townspeople near you are the game's own characters (RG Poly's Cartoon City pack, CC0, in
`unity/Assets/Porchlight/Models/people`), each player as their look. `tools/bake_people.py` bakes them in headless
Blender into `public/people/` (1.45 MB, 0.7 MB gzipped):

- each mesh at half its triangles (1.6–2.1k), coloured per face from the shared atlas (no texture), its four
  strongest bones a vertex, turned to face +x;
- the clips the game plays (idle, walk, run, jump, fall, land) and two fidgets for standing about (a glance at the
  wrist, a look round), sampled 60 times a second as bone matrices in half floats, once for all of them (they share
  one skeleton);
- a check of its own skinning against Blender's on every clip, and each clip's stride.

`gl/people.ts` skins them on the GPU, instanced: one draw a character in view, each instance blending two clips (a
vertex reads 2 × 4 bones of 3 texels). `Gait` holds how each moves, after the game's Avatar: idle, walk and run
blended by pace at the game's points (0.4, 1.7, 2.5 tiles a second), stepped quicker the faster they go (pace over
the clip's natural pace, to the power 0.55, so short legs don't whirr); leaning into a run and banking into turns;
the take-off from its spring and the landing from its touch-down (their clips' first parts are a crouch and still
in the air, and the body's already off the ground or down); stretched leaving the ground and squashed landing by how
hard. Stood still a while, someone now and then fidgets, once through. People are the game's 0.36 tiles tall (sized
by where the head starts); past 30 tiles they're the light boxes, scaled to match.

`blender -b --python tools/render_people.py -- sheet.png character-1-2-2 Idle_A,Walk_A,Runing_A 2` renders contact
sheets of the clips (Cycles on the CPU; side and front) to look them over.

### The map while playing

A round map in the corner turned with the camera (you an arrow, other players dots, N on the rim), wider the faster
you go; tap it or press M for the county, dragged, zoomed about the pointer or a pinch, with towns, stations and
players named (M or Esc closes it; Esc doesn't leave the game while it's open). Both are Canvas 2D drawings of the
county's data, not another WebGL pass: the corner map keeps a north-up picture of the ground round you, redrawn only
when you've gone a fair way, and each frame (at most 30 a second) turns it and adds the marks; the county map draws
the streets again only when it's moved.

**Directions.** A click or tap on the county map (not a drag) sets a waypoint there, as the game's big map does
(ExploreView.SetWaypoint): a blue pin, the way there dotted in blue on both maps and on the ground ahead of you, a
column of light standing on the spot, and a card under the top bar with the next step ("Turn left onto Orchard Lane",
in 120 m, 1.4 km to go), its icon and the one after if it's close behind. The way is found as the game finds it
(StreetRoute, Directions.ForDrive), but over the whole county rather than one town (`play/route.ts`): every town's
streets and the highways joined into one graph (shared points; roads crossing or stopping on another's side split
there; highway ends meeting at the junction, which has no streets, joined across it), searched with main roads counting
for less than side streets, highways less still, and a change of street costing a few tiles, so it reads like a local's
directions rather than a zigzag. Building the graph takes about 30 ms, once, on the first click; finding a way 3–11 ms,
only when it's set or you've been more than 8 tiles off it for 1.5 s (never more than once in 3 s, and not on a
train). Following it is cheap: four times a second, where you are along it, looking only near where you were. You're
there within 1.5 tiles on foot or 5 in a car ("You've reached your waypoint"); × on the card or Clear on the map
clears it. The dots on the ground are one instanced mesh, laid again only when you've gone 3 tiles.

What the game has that this doesn't: interiors (houses are solid here), missions, picnics, hugs and high fives,
planes and boats, the firefighter and Santa, and your own car (as opposed to one taken from the traffic).

## Parity with Manage

| Manage | Here |
| --- | --- |
| Signed out: "Sign in with the same account you play with…"; in the desktop app, "Sign in in the game first…" | Same |
| The county map: ground, private land, town edges, highways, rail and stations, parks (holes, trees, the word "Park"), buildings by land use, streets by kind, roundabouts, town and street names | Same, in WebGL, buildings with height |
| Cars by speed (stopped, crawling, moving, fast), townsfolk, trains with names, all eased between frames | Same |
| Players: dot, heading, host ring, selected ring, names, reach circles, lines between near players, ride ties; everything out of reach faded | Same (players are pillars of their colour, boxes while driving) |
| Traffic lights (amber for the last 3 s) and stop signs from 2 px a tile, for the towns in view | Same |
| Trails | Same (an accumulated texture, faded each frame, cleared when the view moves) |
| Hover: player, car (km/h), townsperson, the simulation's brief line, building (inside), park (m²), town | Same |
| Click: player selects, car/person follows (fresh crumbs), building opens | Same |
| Right-click: "Directions here for X" / "Take X here" for each character playing | Same |
| Panel: status, ⓘ key with layers and kinds (remembered), "No town simulation" warning, breadcrumbs | Same |
| County: towns with population, players (click to follow) | Same |
| Town: Calendar, Congestion (24 hours, slider, most congested streets on the map, click to fit), a section a sort with counts, the simulation's line on each, 40 at a time | Same |
| Someone followed: who, ◎ follow, their car / its driver, household, doing, what's next, their day with places to open; their way ahead and destination on the map | Same |
| A building: name, sign, facts, hours, window, who works and lives there, who's inside | Same |
| Whole county, Back to the game (embedded; Esc), Back to Porchlight (desktop app) | Same |
| Edit (admins): the street editor | Links to Manage's street editor (`/manage/#edit=…&at=x,y`), where the map's looking. The editor is a tool of its own (~3,700 lines) and isn't covered by the docs; it isn't rebuilt here. |

## Files

```
src/
  protocol.ts     the feed's frames (docs: feed/), and a writer for tests and the mock
  feed/worker.ts  the stream, read off the main thread; reconnects as the docs say
  feed/feed.ts    the worker's frames into the World; the towns in view said every 500 ms
  world.ts        every car, person and player, in typed arrays, eased between frames
  api.ts          the server's routes (docs: api/), and ?mock=1
  life.ts         the simulation's answers and how they read
  crumbs.ts       the panel's breadcrumbs
  geo.ts          the county map: what's where, street labels, rail
  mock.ts         a made-up county and its traffic, for working without a server and for the perf test
  gl/still.ts     the county, built once into a few meshes
  gl/materials.ts the shaders: ribbons, instanced things, discs
  gl/layers.ts    instance buffers filled by index; ribbon builder
  gl/view.ts      the map: camera, input, each frame, hit testing, the governor
  play/account.ts the account's characters and towns, and the looks
  play/net.ts     the town's room: join, moves, ping, correct, changing rooms
  play/body.ts    on foot and at the wheel, with the game's numbers, against the buildings
  play/train.ts   the County Loop as the game lays it: tracks, carriages, doors, platforms, walking aboard, departures
  play/rooms.ts   which room's ground a county point is
  play/game.ts    all of it a frame, and the camera behind them
  play/route.ts   directions to a waypoint: the county's streets and highways as one graph, and the steps
  play/controls.ts keys, mouse, thumbstick
  gl/street.ts    playing: the county at street level, built once (ground, streets, rail, buildings, trees)
  gl/models.ts    playing: cars, people, carriages, trees, lamps and signals, and the shader they share
  gl/env.ts       playing: the sun, sky, haze and the GLSL every street material shares (and the ground's height)
  gl/terrain.ts   playing: the land past the towns (hills, lakes, mountains), its look and the far backdrop
  gl/walls.ts     playing: the buildings' geometry builder (walls, roofs, gables, parapets, spires)
  gl/signs.ts     playing: the shop and civic signs, from one canvas atlas
  gl/people.ts    playing: the game's people, skinned on the GPU and instanced, and how each moves (Gait)
  gl/way.ts       playing: the way to your waypoint on the ground, and the column on the spot
  ui/PlayMap.tsx  playing: the corner map and the county map
  ui/             React: the app, the panel, the right-click menu, the fps badge, the character screen and the HUD
tools/
  bake_people.py   headless Blender: the game's people and their clips into public/people/
  render_people.py headless Blender: contact sheets of the clips
test/
  feed.test.ts    the feed and the smoothing
  play.test.ts    the body's speeds and walls, rooms, the train: its track, doors, platform and walls, its boards
  route.test.ts   directions: turns onto the next street, town to town along the highway, how they read
  crumbs.test.ts  Manage's breadcrumb tests, run on this page's crumbs
  perf.mjs        the frame budget, in a real Chromium
```

## Measuring

`npm run test:perf` opens `?mock=1&busy=2` (seven towns at twice the simulation's most slots: about 25,000 things
moving) in Playwright's Chromium and times the page's work in each frame in four views. It holds the main thread to
8 ms a frame at the 95th percentile, half the frame, which leaves the other half to the GPU:

```
ok   county  JS a frame avg 3.30 ms, p95 4.50 ms   23,841 drawn, 17 draw calls
ok   town    JS a frame avg 3.03 ms, p95 5.10 ms    1,139 drawn, 20 draw calls
ok   tilted  JS a frame avg 2.69 ms, p95 3.80 ms    3,179 drawn, 21 draw calls
     trails  JS a frame avg 3.95 ms, p95 ~8 ms     21,524 drawn, 21 draw calls
```

That's on a machine with no GPU, where Chromium draws WebGL in software, so its frames a second there (1–8) are the
software renderer's, not the page's. For the frames a second that count, run it in a real browser on a real GPU,
`HEADED=1 CHROME_PATH=/path/to/chrome npm run test:perf`, or open `?mock=1&busy=2` and read the badge.

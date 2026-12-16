# Trains round the county: research and a plan

How Porchlight could run two trains on a line near the edge of every public town. You'd board at a station, walk about the carriages while it moves, and get off at another town faster than you could drive there. Some townsfolk would live in one town and take the train every day to work in another. The line is laid out from the county, after the towns are grown, so a town never knows where the railway will be.

This is research, not a commitment. Numbers from the code give the file and line (paths are under `unity/Assets/Porchlight/Runtime/` unless they say otherwise). Numbers worked out here, not measured, are marked **(estimate)**; anything to try in the game first is marked **(measure)**. It builds on [highways.md](highways.md) (the county, its spaces and rooms) and [town-life.md](town-life.md) (people, trips, the bus).

---

## 0. What's built

The plan below is the research this started from. What's in the game now, and where it went another way:

**The line** (`Shared/County/CountyRail.cs`, `Shared/Rail/RailLine.cs`). Laid out from the public towns and the highways between them, nothing else, and cached by their keys (about 0.3 s). On a 2-tile grid it marks the ground inside the ring of public towns that's at least 9 tiles off every town and 24 off every ring highway, traces round its edge, and draws that tight like a band (a few hundred rounds of smoothing that may not go back into the kept-out ground, round each town's corners at 24 tiles at least). A station straight is spliced in beside one ring-highway gate of each town (both sides of each gate tried, spread out as far apart as they'll go), and its ends are blended into the band with a Hermite curve, so the platform's dead straight and the tightest bend is about 7 tiles. Porchlight's station is first, so both trains start their laps there.

From Porchlight's west side the line also runs up a 28-tile-wide balloon loop. It goes north beside Porchlight's west side (over the West road), along its north side, and up the west side of the north road to the **North Junction** station, just south of the junction. Its tip is a held half circle (radius 12) so the band can't pull it into a point. Its corners are rounded where it meets the rest of the loop. It's the only part of the County Loop on the private side, and it's still laid out from public things alone (Porchlight, the junction box, the north road), so it's the same in every county. With it the loop is 2,998 tiles (12 km), with four bridges, and passes 7 to 15 tiles off each town. `Checks rail` holds it to all of this: clearances, bends, gaps, level and straight platforms, station ground that's its own town's room, the same line with any private towns, the timetable, and the train beating the car across a town. It writes `server/towns/rail/county-loop.json` for the server and Manage.

**Your own line** (`CountyRail.BuildHome`). The **Home Line** runs round your own towns, from the same layout code (a `Spec` per line). It's kept clear of your private highways' vacant plots and stops at each of your towns. It also runs down the east side of the north road from the junction, turning round just short of the private line, to its own North Junction platform. That platform is 73 tiles across the road from the County Loop's, about 21 s on foot. Every point of it is on the private side. `Checks rail` lays it out for 40 mixes of one to three private towns of random sizes and checks clearances, bends, straight platforms and the walk. A town too narrow for a station off a gate gets its straight further out (16 tiles), so the line comes round the corner first. Its trains are *Hearthside* and *Homeward*, with green and gold stripes. Your own stations are spaces with `line = 1` (`CountyMap.LineOf`, `StationOf`), on the north room's side.

**The change at the junction** (`Timetable.Meet`). Both lines' trains stand 50 s at their North Junction platform, not 22. The Home Line's lap is padded to a whole number of the County Loop's laps (the extra time is spread over its stops). Each Home Line train is then offset (`offset` in the timetable) so it pulls in at the junction at the same moment as the County Loop train going the same way (*Sunrise* with *Hearthside*, *Evening Star* with *Homeward*). Get off one, walk across the road, and the other's doors are open for 45 s. The County Loop's timetable is never changed by it, so it stays the same for everyone. `Checks rail` holds every Home Line stand at the junction to having a County Loop train there too, long enough for the walk.

**The trains** (`Shared/Rail/Timetable.cs`). Two, *Sunrise* clockwise and *Evening Star* anticlockwise, each a pure function of the clock: a speed profile along the line (cruise 40 tiles/s, a bullet train's 160 m/s; held under 11 tiles/s² of lateral acceleration on bends; 2.6 up and 2.8 down), 22 s at each station with the doors open from 1.5 s to 18.5 s. A lap is about 337 s, so a train each way every 5.6 minutes. Lanternport to Juniper Falls is 111.4 s on the Sunrise, against 124.7 s driving at top speed (through Porchlight), and Lanternport to Ember Crossing 27.5 s against 90 s. The balloon up to the junction makes the other way round longer, so `Checks rail` allows a cross-county trip up to a quarter slower than the car. Trips to the next town round can still be slower than the car: the line's for going across the county.

**Stations** (`RoadSpaces.Station`, `Shared/Rail/RailRide.cs`). Each is a space of the county (`SpaceKind.Station`, its town's room; the junction's are the north room's). Nothing is planted on a station's ground (`TownModel.bare`), and a highway's ground isn't planted on a station's forecourt. A paved path (`RoadSpaces.StationPath`) runs from the town's edge beside the highway to the crossing. From the highway's verge (the highway's ground is open grass over to it where the road winds away) you walk onto a forecourt, over a boarded crossing across the near track at the platform's town end, and onto the island platform between the tracks. The tracks beside the platform (within 4.1 tiles of the line, and 2 tiles past each end) are *trackside* (`TownModel.TRACKSIDE`): nobody walks there, so nobody walks through a standing train or in at a door from the track side. Past that, the far side is the countryside's, open grass you can walk on (`County/CountyWalk`, `Checks roam`). The platform's edges are fenced (a `Barrier`) with a gap only at a standing train's open doors. `CountyTerrain` keeps the land flat along the line, and stations leave the countryside's ground under them.

**Riding** (`RailRide`, `Game/App/Trains.cs`). Walk through an open door and you're aboard. From then on you walk in the train's own frame (`Carriage`: three cars, walls, benches, gangways, a door each side twice a car), and each frame the train's place on the line says where that puts you, at the carriage floor's height (up over the bridges too). Out through an open door at a station, once the station's space is built and the view has moved into it, and you're on the platform. Aboard, there's no car, no jumping beside a friend and no fast travel. Joining another player in another town (the Join button) takes you off the train first, wherever it is (`Trains.TakeOff`, also on the county being let go): it once carried you on while their town loaded and on into the next room after you'd arrived, with the camera left behind and an exception every frame (issue #40). Hugs and high fives work aboard ([interactions.md](interactions.md)); picnics don't. You can still jump: the train walks you instead of `Player.Update`, so the view steps the jump's flight on its own (`Player.Fall`). It didn't at first, and a jump aboard hung in the air till you got off (issue #40; `Checks aboard`). Your own train's roof is off, so you can see yourself. Leaving one room's ground for the next aboard, the game moves rooms at once, and a room takes a rider's moves up to 240 tiles past its ground (`TRAIN_TERRITORY_SLACK`, against 16 for everyone else), since a train covers more ground than a car in the moment it takes to change rooms. The prompt says the next stop and when, or which trains are due at the platform and where they're going.

**How it's drawn** (`Game/App/Trains.cs`). Each carriage rides on two bogies 2.3 tiles either side of its middle, each on the rails (`Train.CarPose`), so the carriage is the chord between them. Through a bend its ends swing in along the curve towards the next carriage instead of out across it. The bogies are spaced along the train's own track (`RailLine.TrackDist`, `MiddleAt`), not along the line's middle. Each track runs 2.5 tiles to one side, so through a bend of 6 tiles the inside track's radius is under 4: spaced along the middle, the carriages there were bunched nearly two tiles into each other (and pulled apart on the outside). `Checks rail` holds each gangway's bogies to the straight's 1.65 tiles apart, within a tenth. Up and down the ramps to a bridge each carriage tips as its bogies do (`Train.CarSlope`), and your floor with it, so the rails never come up through it; the carriages' undersides stand clear above the rails. The corners where two carriages meet are cut back 0.6 tiles (clear of each other on a curve as tight as 3 tiles), and dark bellows are stretched across each gap every frame, so the carriages don't cut into each other on the tightest bends. Each end of the train is a bullet train's long nose: a rounded section narrowing and dipping to its tip, with the cab's windscreen high on it, the line's stripe sweeping down its sides and lamps low at the tip. The windows are clear glass between pillars, so you can see in and out. Each door has a frame, a rubber seal on its leading edge, a window, a handle, a step plate, a yellow-edged threshold inside and an amber lamp over it. The leaf slides along the outside of the wall, 0.03 tiles proud of it, with its window in the middle of its thickness, so none of its faces comes near the wall's as it moves. Its stripe and step plate stop short of its ends and its seal runs just past one, so no end of theirs shares a plane with the leaf's. A fully open door used to step a little shut and back open every frame, which shook it; now it eases to where it should be and stays there. Inside are seats with backs and arms, luggage racks, grab rails by the doors, an aisle and a light strip under the roof. The floor and seats cast no shadow of their own, and no two faces are closer than about 0.01 tiles, so nothing flickers. The track is ballast with sloped shoulders, concrete sleepers with rail clips, and rails with a head, web and foot. There's no overhead line. The platforms are open to the sky, with tactile paving inside their yellow edges and lamps down the middle. Everything about the trains (the carriages, you aboard, the doors, the riders) is worked out from one moment a frame (`Trains.Moment`), read once. The carriages are placed after the county's had its turn building, which can take tens of milliseconds, and at 40 tiles a second a fresh reading put them a tile or so from where you'd been placed, a different amount each frame, so the cabin shook about you. The camera's follower (`Explore/Follow`) took anything faster than 40 tiles a second for a jump and eased over it, and the train cruises at 40: frame to frame it flicked between following you and easing, and the whole carriage lurched. It now takes only what's faster than 120 for a jump, and `Checks rail` holds the cruise under half of that. Under all the ground, a field reaches 6,000 tiles past the county, a little lower than anything else (`CountyDrive.Countryside`), so any gap shows grass, not sky. The countryside's ground, its hills, that field and the stand-in fields were all wound facing down, so from above they weren't drawn at all, and the sky showed through wherever no space drew its own ground: all along the railway. They face up now. Past the camera's far plane there's only its background, the sky's colour, so a look skimming the fields out past it saw sky below the horizon. A ring stands round the camera just inside the far plane, from the ground up to the camera's own height, the haze's colour with the fog on and the far fields' green without it (`Sky.Horizon`).

**Boards** (`Shared/Rail/RailBoards.cs`, drawn in `Trains.cs`). A departures board on a gantry over each end of every platform, lettered on both faces in amber: the station, the time, and each train's onward stop and how long till it's in (soonest first; "Boarding" or "Departing" while it stands there). Over each gangway inside the carriages, the train's stops in the order it calls and how long to each ("Now" at the one it's standing at). Worked out from the timetable alone, so every client's say the same; a board near you is said again twice a second, one further off than 160 tiles every 10 s. `Checks rail` holds them to the timetable: both trains on every station's board, every stop once on a train's, the next one first and as far off as the train says.

**Multiplayer.** Not a rail room (the plan's §4.7). Riders stay in the territory rooms as they go (the line's countryside belongs to the nearest town's room, as for a car), and send their world position with `ride: "train:<g>:<u>:<v>"`, where `g` is 0–1 for the County Loop's trains and 2–3 for your own line's (`RailRide.Global`). The room (`server/src/rail.ts`) lets such a move past the speed check if it's within 8 tiles of the County Loop. For your own line's trains, which the server can't lay out because they come from your towns, the move just has to be on the private side. Others' clients put a rider aboard their own copy of the train by that tag, not where the network's late position would put them, stood on its carriage's floor. A picnic bench's easing runs after that for everyone (`Remotes.Seat`), and it used to set their height to the bench's share of it whether or not they were sat, which for anyone stood aboard was 0: drawn on the ground under the train, sunk through its floor (and far below it over a bridge). It now eases from whatever they stand on (`Together.SittingFloor`), and their name tag sits over the floor too. Nothing about the trains is sent: every client works them out from its own clock.

**All aboard** (`server/missions/all-aboard.ink`). With a train in, Enter walks you aboard (`Trains.Walk.cs`), ahead of talking to anyone on the platform. Getting on puts you inside the doorway, and a door shutting with you still on the step brings you in, so the train never carries you along outside its wall. Shorter than the plan: it shows you the way to your town's station (`guide_station`), opens the doors to you (`train_doors`), waits for `@boarded` and `@alighted`, and unlocks `train`. Any stop will do, as long as the train has pulled out of one since you got on (`Trains.Rode`): stepping straight back off where you boarded doesn't count. Until then the doors don't open for you at any station (they open for everyone else on screen). `# travels: yes` keeps the county going round you while it's played. The conductor, the lost ticket and the carriage search aren't built.

**Commuters** (`People.cs`, `Shared/Rail/RailCommuters.cs`, `RailRiders.cs`, drawn in `Game/App/Trains.Riders.cs`). About 12% of each town's employed residents (`RailCommuters.SHARE`) work in another town on their own line and go by train. Public towns only go to public towns on the County Loop. Your own towns only go to your other towns on the Home Line, so nobody crosses between public and private or changes at the junction, and with only one town of your own there are none. Each town's life runs on its own, so the commuters aren't followed from town to town. Each one is a *ticket* instead: (home town, n). It's a pure function of the line's towns and how many commuters each has, and it says where they work, that they work an office week, and two times at their home station's gate (out in the morning, back in the evening). Gate to gate takes `JOURNEY` (20 minutes). The home town's life sends exactly its tickets out through the station's gate on foot at those times (never by car). They're drawn from residents who'd otherwise have worked in their own town, since those working beyond the county's edge still drive out. Tickets are dealt so each town takes in as many as it sends out, never its own, and the jobs the leavers would have had go to the people coming in by train. So a town's traffic, its jobs and its commuters from beyond the gates stay as they were. The work town's life has them come in through its own station's gate `JOURNEY` later, and sends them back out `JOURNEY` before they're due home. Porchlight sends out 270 and takes in 270. Who's on which train comes from the tickets and the timetable (`RailRiders`): on the platform 50 s after the gate, they take whichever train gets them to their work town first, either way round, and get off there. Seats go out in the order people board: each rider takes their own seat (a draw) if it's free, else the next free one, so nobody moves when someone else gets off. A few stand in the aisle. Nothing is sent, so every client draws the same people in the same seats, and the drawing shows them walking over the crossing, waiting on the platform, getting on and off while the doors are open, and sat in the carriages. Only trains and platforms within 70 tiles of you are drawn, with at most 64 pooled figures. The public towns' counts are fixed by seed (`RailCommuters.PUBLIC`), because every town on the line needs them before any of the others is grown, and `Checks rail` fails if they drift from 12% of a town's employed. **Not yet for your own towns' lives:** a private town's life (the sim's `SimTown`) is grown from its key alone. It doesn't know your other towns or which gate its station is by, so your towns' commuters ride the Home Line (each town's count estimated from its size, `RailCommuters.Estimate`) but don't yet walk out of or into those towns. Telling the sim the county would fix that.

**Manage.** The county map draws the County Loop, each station's ground and platform, and both trains moving by the timetable, offsets and all, in the county's tiles so they sit on the track (the county feed carries `towns/rail/county-loop.json`). Your own line is drawn too, with its stations and its two trains (green and gold). The server can't lay it out itself, so the county endpoint asks the sim worker (`sim/src/Program.cs`, ask `home-rail`). The worker compiles the game's own code, so it lays the line out from your county's towns as your game does, times it to the County Loop, and keeps it by your towns. The endpoint sends it as `homeRail`. A timetable's `s` is the train's middle, as the game has it, so Manage draws each train centred there: its 18.5 tiles of carriages and a 2-tile nose at each end. Your marker aboard sits inside it. Each lap and offset goes in the JSON exactly as the game has it, never rounded: a train's place is the clock's seconds since 1970 modulo its lap, about five million laps on, so a lap rounded to the millisecond put Manage's trains minutes away from the game's. Each point also carries its true distance along the line (`at`), so Manage measures along the curve as the game does, not along the chords between points.

**Not built yet:** directions by train (§4.10); your own towns' commuters walking out of and into their towns (they ride the Home Line already); coming back aboard (or on the next platform) after a disconnect; the Trains section in Manage and train entries in a person's day; level-crossing-free piers as `Solids` in the highway's space (the bridges are drawn, the piers aren't solid).

---

## 1. The short version

- **One line, a loop, two trains.** The *County Loop* runs round the inside of the public half wheel, through Porchlight, Lanternport, Ember Crossing and Juniper Falls, keeping just outside each town's edge. It is double track. One train runs clockwise and one anticlockwise, so no trip is more than half the loop, and each station gets a train each way about every 4 minutes **(estimate)**.
- **Laid out from the county, never from a town.** A new `Shared/County/CountyRail` takes the `CountyMap` (boxes, gates, highways) and nothing else. It works out where the line goes, where the stations go and where it crosses highways. Towns are grown exactly as today and never see the line. The line lives in the countryside between their boxes, the same ground the highways and hills use. A TypeScript twin on the server is held to it by test vectors, as `county.ts` is.
- **A station at a gate.** Every town's gates are guaranteed: a level, dry pad at the middle of each edge with a main road to the centre (`Model/Compass.cs:19-48`, `Gen/Terrain.cs:76-110`). So each station is put just outside one of its town's gates, joined to it by a short *station approach*. You walk or drive out of town by that gate and you're on the platform. No street inside a town has to change.
- **Faster than a car across the county.** It cruises at 22 tiles/s against a car's top speed of 5.2 (`Explore/Driving.cs`), and it goes round towns instead of through their streets. Lanternport to Juniper Falls takes about 1½ minutes by train, against about 2 minutes driving at top speed **(estimate, §5)**.
- **Walk about inside while it moves.** The carriages are a little walkable world of their own, in the train's coordinates. Your walking, its collision (`Solids`) and the camera's room view all run unchanged in that frame. Each frame, the train's place on the line turns the frame into world positions. Nothing has to collide with something moving.
- **The doors open only at a stop.** A door is a `Solids.Door` (`Explore/Actors.cs:440-475`) that's open only while the train stands at a platform. Getting out (G / B), fast travel and calling up your car are all refused aboard, with the time to the next stop shown. If you disconnect mid-ride, you come back on the platform of the next stop.
- **A mission unlocks it.** Until you've done *All aboard* (`server/missions/all-aboard.ink`), the doors stay shut to you in normal play: the train still stops, and townsfolk get on and off. The mission is your first ride, with a conductor, a lost ticket and a carriage to search, and the doors stay shut at every stop until you've finished. Finishing it unlocks `train`, and from then the doors open for you at every stop.
- **Commuters by rail.** Today a resident who works out of town drives to a gate and vanishes (`People.cs:153`). With the line, a share of them take the train to a real job in another town on the line. In that town they arrive on a real train as named commuters. Both towns agree on who rides which train from a small commute table baked with the public towns, so no messages pass between sim workers.
- **One room for the trains.** Riders leave the town's room as they step aboard and join `rail:public`, which owns the inside of both trains wherever they are. You never change rooms mid-ride, so the other riders never blink. You join the next town's room when you step off, with today's `arrive`.

```
   Juniper Falls              Porchlight                   Lanternport
   ┌─────────┐    P–W    ┌───────────────┐      P–E      ┌───────────┐
   │         ├═══════════┤               ├═══════════════┤           │
   └───╥─────┘           │               │               └────╥──────┘
       ║                 └───────╥───────┘                    ║
   ┏━━[J]━━━━━━━━━━━━━━━━━━━━━━━[P]━━━━━━━━━━━━━━━━━━━━━━━━━━[L]━━━┓
   ┃   ║                  ┌──────╨──────┐                      ║   ┃
   ┃   ║ S–W rim          │             │             E–S rim  ║   ┃
   ┃   ║                  │    Ember    │                      ║   ┃
   ┗━━━║━━━━━━━━━━━━━━━━━━┥  Crossing   ┝━━[E]━━━━━━━━━━━━━━━━━║━━━┛
       ╚══════════════════┤             ├══════════════════════╝
                          └─────────────┘

   ━━━ the County Loop (double track)    [P] [L] [E] [J] stations, each just outside a gate
   ═══ highways (the loop goes over P–S on a bridge, between Porchlight and Ember Crossing)
```

*(A sketch, not to scale: the line keeps inside the rims and outside every town's box. The routing in §4.3 decides the real shape.)*

---

## 2. What the code does today (the facts this plan rests on)

| Area | Today | Why it matters |
|---|---|---|
| Scale and speeds | 1 tile = 4 m. Walk 3.4 tiles/s, sprint ×1.8 (`Explore/Actors.cs:140-224`). Car top 5.2, boost ×3.4 = 17.7; plane top 7.4 (`Explore/Driving.cs`). | The train has to beat 5.2 end to end to be worth taking. |
| County layout | `CountyMap.Build(PlacedTown[], account)` (`Shared/County/CountyMap.cs:180`) lays out slots of 256 (`SLOT`), gaps of 120 (`GAP`) and 11 highways as winding Béziers, from the town keys alone. Porchlight is 0..256 × 0..256, Lanternport 392,32 224×192, Ember Crossing 0,376 256×256, Juniper Falls −320,48 144×160. | The line can be laid out by the same kind of code, after the boxes and highways exist and before anything is grown. |
| The server's twin | `server/src/county.ts` mirrors it, held by `server/test/county-vectors.json`, which `Checks county` writes (`CountyCheck.cs:657`). | `CountyRail` needs the same treatment: the server has to know the stations and the timetable. |
| Gates | Four per town, at the middle of each edge, on a level pad of at least 10 tiles, with a main road to the centre (`Gen/Site.cs:92-101`, `Gen/Roads.cs:112-162`). Not every gate has a highway: Lanternport's N and E, Ember Crossing's S and Juniper Falls' N and W lead nowhere. | A gate is the one place on a town's edge where a road out is guaranteed. Stations go there. |
| Room around a town | Porchlight and Ember Crossing fill their 256 slots, so there's no ring inside the slot to use. Between slots there's at least `GAP` = 120 tiles. | The line can't count on spare ground inside any town's box. It runs in the countryside. |
| No corridor reserved after growing | The editor's `Skeleton` carries mains, streets, removals and regions (`Model/Skeleton.cs:89-108`), but there's no "keep out" field. Lots keep back from gate roads (`Gen/Lots.cs:155-157`). | Putting track inside a town would mean regrowing it. Keeping the line outside every box avoids that entirely. |
| Terrain between towns | `CountyTerrain` keeps the land level (height 0) within `FLAT` = 12 tiles of every box and highway, then rises over `RAMP` = 40 tiles to hills up to `PEAK` (`Shared/County/CountyTerrain.cs:17-27, 72-119`). `CountyCheck` asserts it's level along every highway. | The line has to be added as a third thing the hills keep clear of, or a hill will rise over the track. |
| Spaces and building | `CountyDrive.Plan` builds road spaces within 240 tiles, towns within 330, at most 2 towns at once, and releases beyond 400. It holds a car at the edge until the next space is built (`Game/App/CountyDrive.cs:311, 366`). Floating origin by `Switch` (`:856`). | A train can't be held at an edge: it runs to a timetable everyone shares. Its path is known in advance, though, so the building can start well ahead. |
| Rooms | Rooms own territories (their town, half of each highway, the nearest countryside: `county.ts:296, 357`). Crossing a line joins the next room with `arrive` (`CountyDrive.cs:1012-1034`, `CityRoom.ts:568-570`). | A ride crosses three or four territories. The rail room avoids a hand-over mid-ride. |
| Movement checks | Client-authoritative. `MAX_SPEED` 18 tiles/s × 1.25, bounds by `owns` (`server/src/multiplayer/movement.ts:13-26, 93`). A passenger skips the speed check and is held within `RIDE_REACH` = 3 tiles of the driver (`CityRoom.ts:92, 1032`). | A rider at 22 tiles/s would fail the speed check. In the rail room, positions are in carriage coordinates, so it doesn't apply. |
| Riding today | `FollowRide` snaps a passenger onto the driver's car every frame and `Halt()`s them (`ExploreView.cs:2276`). In a plane you can't get out until it lands (`RidingAloft`, `:2083-2088`). Nothing parents a player to a moving object. | Walking about a moving cabin is new. The "can't get out" rule has a precedent. |
| Walking and walls | `Player.Update` moves against the tile walk mask and `Solids` rectangles, sliding along walls (`Actors.cs:140-224`). Rooms are in the same world, and their walls are `Solids` (`Game/Rendering/WorldParts.cs:367-371`). The room camera hides the shell and cuts walls (`ExploreView.cs:2865, 3185, 3197`). | All of that can run unchanged in the train's own coordinates. |
| Doors | `Solids.Door` is a solid that can be opened and closed, used for zoo pen gates (`Actors.cs:440-475`). Building doors swing open by themselves within 0.85 tiles (`UpdateDoors`, `ExploreView.cs:2811`). | A train door is a `Solids.Door` whose `open` the timetable sets. |
| Town life | Kinds Worker, Student, AtHome, CommuterIn, Through, Stallholder (`Life/Agents.cs:156-170`). A `Place` is a building or a gate (`Agents.cs:172-182`). Out-of-town jobs are dealt round-robin over the gates (`People.cs:153`). A commuter in is a stranger who appears at a random gate (`People.cs:147-149, 199-204`). Trips to or from a gate must be driven (`People.cs:842-848`). | Commuting by rail needs a new kind of place (a station), a new leg (a train ride), and the two ends of a commute agreed across towns. |
| The bus | One loop a town, out to each gate's first junction. 20-minute headway, 10 s dwell. Riders choose it by the timetable and give up after 45 minutes (`Life/Buses.cs`, town-life.md §8). | The model for a timetabled ride: `Mode.Bus`, `LegKind.Wait` / `Ride`. And the bus already calls near every gate, so it can feed the station. |
| Sim worker | One .NET process for many towns, sharded `id % workers` (`server/src/sim/pool.ts:363-365`), and every town ticks alone (`sim/src/SimTown.cs`). | Two towns must agree on a commuter without talking to each other. |
| Missions | ink stories bound to `IMissionWorld` building blocks (`Shared/Missions/MissionScript.cs:34, 225-275`). `@` waits are polled each frame (`:425-437`). Completion is checked by `played.couldHaveFinished` (`server/src/multiplayer/played.ts:12, 67`). Unlocks are a fixed list (`protocol.ts:101`) kept in `account_unlocks`. A mission ends if you leave the town. | *All aboard* needs a few new building blocks and waits, and has to survive a change of room. |
| Manage | The county feed sends towns, spaces and highway polylines (`server/src/multiplayer/feed.ts`, `manage/src/api.ts:6-32`), drawn in layers (`manage/src/render.ts:738-756`). A person's day lists entries with a `DayPlace` (building, gate or market) (`manage/src/life.ts:351-436`). | The line, the stations, both trains and "Train to Lanternport 07:42" each slot into something that exists. |

---

## 3. What other games and railways do (the parts that apply here)

**Walking in a moving vehicle: simulate in the vehicle's frame.** Games that let you walk about a moving ship or train hold the player's position relative to the vehicle while they're aboard, and turn that into world space only to draw it. Unity's own `CharacterController` doesn't carry you on a moving platform. The common character-controller packages (for example Philippe St-Amand's Kinematic Character Controller) do it by tracking the platform's motion and moving the character with it, then letting it walk on top. Sea of Thieves-style ships and the walkable trains of GTA V and Red Dead Redemption 2 all come down to the same choice: a moving local frame. A car-sized vehicle's interior also has to cope with the vehicle accelerating. Arcade games simply don't let that push you about, and we shouldn't either: you'd stumble every time it braked.

**Stations where the roads already are.** Real towns grow round their station. Ours already exist, so the station has to come to the town. The one sure way in is a gate: the same reasoning that put highways on gates ([highways.md](highways.md) §4.2).

**Grade separation.** Where a railway crosses a busy road, modern practice is a bridge. In the US, a level crossing must give at least 20 seconds' warning before the train arrives (49 CFR 234.225). At 22 tiles/s, that's 440 tiles of track: longer than any spoke between two towns. A bridge removes the barrier, the waiting and the "car on the tracks" case all at once.

**Dwell and headway.** Commuter rail dwells about 30–60 s at busy stations (TCRP Report 165, the *Transit Capacity and Quality of Service Manual*). We dwell 25 s: long enough to walk from the platform to a door, short enough not to feel stuck. A train each way every few minutes is a metro's frequency, which suits a game with a real-time clock: nobody should wait 20 minutes for a ride.

**Compressed distance, honest speed.** The county is already compressed: highways are a few hundred tiles, where real towns would be many kilometres apart ([highways.md](highways.md) §5). The train's acceleration (1.2 tiles/s², about 4.8 m/s²) is several times a real one, for the same reason the cars' are: so that it gets going within the length of a town.

**Mode choice.** Town life already picks the bus when, by the timetable, it beats walking by a fifth (`Buses.cs:272+`). That rule extends to the train. Doubly constrained gravity, which already decides who works where (`Population.cs`, NCHRP 716), can decide how many in each town work in each other town on the line.

---

## 4. Proposed design

### 4.1 What the line is made of

| Piece | What it is | Where it lives |
|---|---|---|
| **The line** | A closed curve of track, double track (one track each way), sampled every 0.75 tiles like a highway, with each point's distance along the loop. | `Shared/County/CountyRail.cs`: `RailLine { points, length, stations, bridges }`. |
| **Stations** | A point on the line (its distance along the loop), an island platform between the two tracks, a small station building with a ticket hall (a `Room`), and the station approach out to its town's gate. | A new kind of space, `Station`, built by `RoadSpaces` like the junction: a little `TownModel` with the approach as a road, the platform and forecourt walkable, and the hall as a building with an interior. |
| **Bridges** | Where the line crosses a highway, the track goes over it on a short bridge with ramps either side. The highway stays at its level, unchanged. | `RailLine.bridges`: each one's highway, where along the highway and where along the line. |
| **Trains** | Two trains of three carriages. Each carriage is 6 × 1.5 tiles **(measure)**, with two doors a side, seats, poles, and gangways through to the next carriage. | `Shared/Rail/Train.cs`: the carriage plan (walk mask, `Solids`, doors, seats), and the train's position as a function of time. |
| **Timetable** | Where each train is at any moment: a pure function of the county clock. | `Shared/Rail/Timetable.cs`: `At(trainId, seconds)` gives the distance along the loop, the speed, whether it's standing at a station, and which one. |

Nothing here is ticked or synced. Every game, the sim and the server work out the same train at the same place from the clock, as town life already does for its whole day (`Life/Clock.cs`).

### 4.2 Laid out from the county, after the towns

The order the user asked for, and the one the code wants:

1. **Grow the towns**, as today. They don't know about the line.
2. **Lay out the county**: `CountyMap.Build` (boxes, gates, highways).
3. **Lay out the line**: `CountyRail.Build(map)`. Its input is only the map: no town model and no generator. So the game and the server can both lay it out from the town keys, before anything is grown, exactly as `CountyMap` is laid out now.
4. **Raise the hills** with `CountyTerrain`, now keeping clear of the line too.

What it reads from the map: the public spaces' boxes, each gate's point and outward direction (`PortPoint`, `CountyMap.cs:255`), which gates have a highway (`SidesOf`, `:162`), and each highway's sampled points. Private towns don't change the public line (§4.9), so the line is the same for everyone.

### 4.3 Where the line goes

The rule has to work for any layout `CountyMap` can make, not just today's four towns. So it routes the line through the countryside rather than drawing it by hand:

1. **Keep-out ground.** Rasterise the public county onto a coarse grid of 2-tile cells. Forbid every public box grown by `RAIL_CLEAR` = 20 tiles, the junction and the private side (north of `PRIVATE_LINE`). Make every highway's `CORRIDOR` (24 tiles) expensive to enter. It can still be *crossed* there, square on, at a cost of `CROSS` = 400 tiles' worth **(estimate)**, which becomes a bridge.
2. **Station candidates.** For each public town and each of its four gates, a point `RAIL_CLEAR` + 8 tiles straight out of the gate. Where the gate has a highway, the point goes beside it on one side or the other, past its corridor. That's up to 8 candidates a town.
3. **Pick a station a town, and the order round the loop.** With four towns, every combination is small enough to try: 8⁴ choices of candidate × 3 orders of the round trip, about 12,000 tries. Each is scored by A\* between consecutive candidates over the keep-out grid (step cost 1, ×1.4 on a diagonal, plus `CROSS` per highway crossed). The lowest total wins. Beyond about six towns, a greedy insertion tour replaces the brute force. For a tie, the more evenly spaced stations win.
4. **Smooth it.** Fit a centripetal Catmull-Rom through the A\* path's corners (as [highways.md](highways.md)'s sources suggest), and check the minimum radius is at least `RAIL_RADIUS` = 60 tiles. Where it isn't, round the corner with an arc and check it's still clear of the keep-out ground. Make each bridge square to its highway for `RAIL_SQUARE` = 16 tiles either side.
5. **Sample** every 0.75 tiles, and record each station's and each bridge's distance along the loop.

With today's county, the expected result is the loop in §1's sketch **(estimate; the routing decides)**:

| Stretch | Runs | Length (estimate) |
|---|---|---|
| Porchlight → Lanternport | along Porchlight's south side, past its SE corner, along Lanternport's south side | ~360 tiles |
| Lanternport → Ember Crossing | inside the E–S rim, keeping off its corridor | ~380 |
| Ember Crossing → Juniper Falls | up Ember Crossing's east side, along its north side (over the P–S highway), then inside the S–W rim | ~665 |
| Juniper Falls → Porchlight | along Juniper Falls' south side, then to Porchlight's SW corner, and along its south side (over P–S again) | ~360 |
| **Loop** | | **~1,760 tiles (7 km)** |

| Station | Gate | Why that one |
|---|---|---|
| Porchlight | S (beside the P–S highway, east side) | Its other gates all face highways away from the loop. |
| Lanternport | S (beside the E–S rim's start) | The W gate's spoke would put the loop between Porchlight and Lanternport twice. |
| Ember Crossing | E (beside the E–S rim's end) | The N gate is only ~70 tiles from Porchlight's station. Spacing breaks the tie. |
| Juniper Falls | S (beside the S–W rim's end) | Nearest the loop. |

Two bridges, both over the P–S highway. Nothing crosses the private side.

Why not round the *outside* of the public towns? That route crosses only the north road, but it's about 3,000 tiles long, and every trip that isn't across the far side of the county is quicker by car. The worked numbers are in §5.

### 4.4 Stations

- **The station approach.** A road space, like a short highway (`RoadSpaces.Build`), from the gate pad straight out to the station forecourt, with a pavement both sides. Where the gate has a highway, the approach turns off it within the gate's `INSET`. In the game it's a slip road off the highway and you can drive it: there's parking on the forecourt (park and ride). The approach is short (about 30 tiles), so it's one space with its station.
- **The forecourt and hall.** A small building with a ticket hall (a `Room`, using `Interiors.cs` as for any building): the departures board, the conductor (when the mission needs one), a bench. The platform is reached through the hall or by a gate beside it.
- **The island platform.** Between the two tracks, so either train can be boarded from one place. 3 tiles wide and as long as the train plus 2 tiles at each end. The edge is a `Solids` wall, except at a standing train's open doors (§4.6).
- **The departures board.** "Clockwise · Lanternport, Ember Crossing · 2 min" / "Anticlockwise · Juniper Falls · 4 min". It reads the timetable, so it's right with no server.
- **Signs.** At the gate, inside the town: "⇄ Station" (`Signs.cs`), and the gate's road is named "Station Road" on the map and in directions.
- **On the map.** The game's county tab and the minimap draw the line and its stations. Directions can include a train leg (§4.10).

### 4.5 The trains and the timetable

| Setting | Value | Note |
|---|---|---|
| Trains | 2: *Sunrise* (clockwise) and *Evening Star* (anticlockwise) | Names are placeholders. |
| Carriages | 3, 6 × 1.5 tiles each **(measure)** | About 20 m by 6 m: wider than real, so two players can pass in the aisle at walking radius 0.1. |
| Cruise | 22 tiles/s (88 m/s) | Above any car, even boosting (17.7). |
| Acceleration / braking | 1.2 / 1.4 tiles/s² | Reaches cruise in 18 s, stops in 16 s. |
| Dwell | 25 s at every station | Doors open for 21 s of it, close 4 s before it leaves. |
| Service | All day and night | The clock is real time. Nobody should be told the trains stop at 1 a.m. |

**The timetable is a pure function.** One lap is the run times between stations plus the dwells: about 250 s, so a train each way every ~4 minutes **(estimate)**. Each train's position is `lapPhase = (secondsSinceCountyEpoch + offset[train]) mod lap`, read along a precomputed profile of accelerate, cruise and brake per stretch. The offsets put both trains at Porchlight at once at 00:00, so they cross there. Everyone (the game, the sim, the server, Manage) computes the same, and nothing about trains needs to be sent.

**The train in the world.** Each frame, every built space near the line draws both trains, from the timetable, at their place on it. It's one skinned or segmented mesh per carriage, posed along the curve. Anyone in the county sees them: from a highway, from a plane, from the platform. On a bridge it passes over the road at height 2 **(measure)**.

### 4.6 Riding: a carriage you can walk about in

**The carriage's frame.** Aboard, your position is held in the train's coordinates (x along the train, y across it). `Player.Update` runs exactly as it does on the ground, against the carriage's walk mask and its `Solids` (seats, poles, partitions, doors). The carriage's layout is fixed, so those are static in its frame, and the collision code needs no changes. The train's acceleration doesn't push you about: arcade rules.

**Drawing it.** The carriages are a GameObject hierarchy under a *train root*, posed every frame from the timetable. Inside, the camera is the room camera (`PlaceChaseInRoom`, `CutWalls`), parented to the train root so it moves with you. The world outside goes by through the windows. Floating origin (`CountyDrive.Switch`) moves the train root along with everything else.

**Getting on and off.** A standing train is still, so stepping through an open door is a simple swap: your platform position (station space) becomes a carriage position, or the reverse. You can't get on or off through a shut door, because it's a `Solids.Door`.

**Doors.** They're open only while the timetable says the train is standing at a platform *and* the doors are open for you:
- you've unlocked `train` (or the mission's ride has opened them);
- the train isn't full (24 players a train, **(estimate)**; townsfolk don't count);
- the mission hasn't held them (§4.8).

Shut doors show why: "Doors open at Lanternport · 0:42", "Unlock the train: talk to the conductor", or "This train's full · next one in 3:10".

**You can't get out until the next stop.**
- **G / B** is refused aboard (the same path as `RidingAloft`), with the prompt "Doors open at Lanternport · 0:42".
- **Fast travel, Join and Home** on the map are greyed out aboard, with the same line.
- **Calling up your car** (`your_car`, `ToggleCar`) does nothing aboard. `CarInReach` sees no cars.
- **Jumping** is allowed (it's fun), but the ceiling is low and the walls hold you.
- **If the connection drops** mid-ride, or you close the game: on coming back you're put on the platform of the station the train reached next after you left. If it's still standing there, you're aboard. The rail room keeps a rider's last carriage position and train id, so it can work this out.

**Building the world ahead.** A train can't be held at the edge of an unbuilt space the way a car is (`CountyDrive.cs:311`): everyone shares its timetable. But its path is known exactly. When you step aboard, `CountyDrive.Plan` is fed the train's position 30 s ahead along the line, not just where you are, so the next town starts building while you're still at the platform. If a space still isn't ready when the train reaches it, nothing breaks: you're not touching the ground. The windows show countryside and fog until it's there **(measure on WebGL)**.

**Sitting down.** Walk up to a free seat and press Space (A on a pad): you sit (`Walker.sit`). Move off it to stand. It's a nicety, and a place the mission can send you.

### 4.7 Multiplayer: the rail room

**Why a room of its own.** A ride crosses three or four territories. Changing rooms at each one (as cars do) would make the other riders blink in and out every 20 s, in an enclosed space where you'd notice. So the trains get one room: `rail:public`, a `CityRoom`-like Colyseus room that owns the inside of both trains.

| | Town room | Rail room |
|---|---|---|
| Positions | town coordinates | `{train, carriage, x, y}` in the carriage's frame |
| Bounds | `owns` (territory) | the carriage's walk area: walls checked against the carriage plan the server also knows |
| Speed | `MAX_SPEED` 18 | walking speeds (sprint × 1.25), in the carriage's frame |
| Seats | 100 players | 24 a train |

**Boarding.** As you step through a door, the client joins `rail:public` with `arrive: {train, carriage, x, y}` and leaves the town's room. The server checks that train is standing at a station by the timetable, and that you were within 3 tiles of one of its doors in the town's room. Eviction lets the same tab hand over, as it does at a highway's midpoint.

**Alighting.** Stepping onto the platform joins that station's room (the station space is in its town's territory) with `arrive` on the platform. The town's room checks it against the timetable in the same way: that train is standing at this station.

**Other riders** are drawn as people, not cars: the same `Remotes` with their own looks and name tags, in the carriage's frame. People outside the train don't see who's aboard in v1. That's a known gap: a passing train looks empty of players. v2 could send each train's riders to the rooms it passes through.

**The server's timetable** is the TypeScript twin of `Timetable.cs`, held to it by `server/test/rail-vectors.json`: train positions at a list of moments.

### 4.8 The mission: *All aboard*

**Before it:** the train stops for you, and you can watch townsfolk get on and off, but its doors stay shut to you. The shut door's prompt says "Unlock the train: talk to the conductor". The station hall has a conductor with a light over their head, and the Journal lists *All aboard* with `# unlocks: train`.

**The story** (`server/missions/all-aboard.ink`; the new building blocks are in **bold**):

1. **Meet the conductor.** `place("hall", "station", "", 0, 400, false)` picks the nearest station. `spawn("hall", …)` puts the conductor in its hall, `guide("hall", "person", …)`, then `@talk hall`. They give you a ticket.
2. **Board.** **`train_doors("you", true)`** opens the next train's doors to you, for this ride only. The objective reads "Board the next train · 1:12", and **`@boarded`** waits until you're aboard.
3. **Doors held.** **`hold_doors(true)`**: from now on the doors stay shut to you at every stop until the story lets go. The train still stops, and townsfolk still get off. The line "We don't open the doors till you've found your feet" tells you why. If the story runs past a stop, you simply ride on round: it's a loop.
4. **Aboard.** A commuter in the third carriage has dropped their ticket. **`spawn_aboard("commuter", …)`** puts someone in a seat. **`drop_aboard("ticket", carriage, …)`** puts a ticket on the floor somewhere else in the train. You walk the carriages to find it (`@picked ticket`) and bring it back (`@talk commuter`). Then you find a free seat (**`@seated`**), and the conductor comes through for your ticket (`@talk conductor`).
5. **Let go.** **`hold_doors(false)`**. The objective reads "Get off at the next stop", **`@arrived`** waits for the train to stand at a station, and you step off onto the platform (**`@alighted`**).
6. **Done.** `unlock("train")`. From now on the doors open for you at every stop.

`# least: 120` is about half a lap plus the walk, so the server won't take it as done too quickly.

**New building blocks and waits** (each added to `IMissionWorld`, `MissionScript`, `MissionPlay`, `unity/Tools~/Checks/MissionCheck.cs`, `server/test/missions.test.ts` and `server/missions/README.md`, as the README asks):

| | What it does |
|---|---|
| `place(role, "station", …)` | A new kind for `place`: a station's hall, so `spawn`, `guide`, `@talk` and `@inside` all work on it unchanged. |
| `train_doors(who, open)` | Opens (or shuts) the doors of the next train at the player's station to the player, whether or not they've unlocked it, for this ride. |
| `hold_doors(on)` | While on, the doors stay shut to the player at every stop. |
| `spawn_aboard(role, name, look)` | Someone sat in the player's train, in a seat chosen by the story's RNG. |
| `drop_aboard(model, carriage)` | Something on the floor of a carriage, to pick up. |
| `@boarded` / `@alighted` | The player has stepped onto / off a train. |
| `@seated` | The player is sitting down aboard. |
| `@arrived` | The player's train is standing at a station. |
| `@picked model` | The player has walked over the dropped thing (it goes in their hands). |

**Surviving the change of room.** Today leaving the town ends a mission (README, "Notes"). A ride leaves the town's room for the rail room, and then joins another town's. So:
- On the client, `MissionPlay` isn't disposed when the room changes because of boarding or alighting, only when it changes for another reason (fast travel, Join). It already runs entirely on the client.
- On the server, the `played` record (start time, distance moved) has to be found from whichever room the mission ends in. It's kept per account, not per room **(check that `played.ts` holds it per process, not per room)**, and the rail room handles `MSG_MISSION_DONE` and `MSG_UNLOCK` with the same check as `CityRoom.ts:405, 419`.
- If the mission fails or is quit aboard, `MissionPlay.Dispose` lets go of the held doors (`hold_doors(false)`) and puts back the normal rule for the player. That way nobody is ever stuck aboard.

**Why this way.** The mission does two jobs. Until it's done, the doors don't open to you in normal play. During it, the doors don't open until you've finished. Both use the same lever: a rule on the doors for one player.

### 4.9 Private towns

Built as two lines (see §0): the County Loop's balloon up to the North junction, and your own Home Line round your towns, timed to meet it there. Riders on your own line stay in your north room, as on foot.

### 4.10 Directions by train

`CountyRoute` (`Shared/County/CountyRoute.cs`) is Dijkstra over spaces and whole highways. Add:
- **stations** as nodes, joined to their town;
- **rail edges** between consecutive stations, costed in seconds by the timetable (the expected wait, half a headway, plus the ride);
- road edges costed in seconds at top speed.

When the train is quicker, `Ahead` reads "Walk to Porchlight station · Take the clockwise train 2 stops to Ember Crossing · Walk to …", and the dotted path runs to the platform. On foot, the train is offered whenever it's quicker. In a car, only when the route leaves the town by more than one other town ("Park at the station?").

### 4.11 Townsfolk who commute by train

**Who.** Today, of a town's workers, `People.cs:118-138` decides how many work out of town, and deals them round-robin over the gates (`:153`). With the line, those working out of town are split:
- **rail commuters** to a named town on the line: a share given by the county commute table below;
- the rest, as now: they drive out of a gate and vanish.

In the town they work in, the same people arrive by train as `CommuterIn`, and walk from the station to a real job.

**The county commute table.** Two towns have to agree on who rides, but their lives are run separately (`SimTown.cs`, possibly in different processes). So the agreement is made once, offline, and committed:

1. `npm run town` (which already regrows the public towns: [highways.md](highways.md) §4.2) also writes `server/towns/rail-commute.json`.
2. For each public town it reads the population's out-of-town workers and surplus jobs (`Population.cs` already computes both).
3. A doubly constrained gravity model between the towns on the line splits them, with friction by the rail trip in minutes (walk + wait + ride + walk): how many from A work in B.
4. Then it lists each commuter: their home town, their person id there (from A's own seeded order of out-of-town workers), their job's building id in B (dealt from B's surplus jobs by the same gravity model within B), and their roster.

Every game, the sim and Manage read that file. Both ends see the same people, with the same names (from A's seed: `Rng("<A seed>::person::<id>")`). `Checks railcommute` regrows each town and asserts the file still matches it.

**Their day.** A rail commuter's plan comes from `RailCommute.Plan(entry, day)`: their roster's working day and the trains they catch. It depends only on the entry, the day and the timetable, so both towns build the same plan.
- **At home in A:** walk to the station gate (`Place.Station`, a new kind beside `Place.Building` and `border`), leaving early enough to catch their train with a few minutes in hand. Board, then they're `Where.OnTrain` (counted like `offMap`, per station) until the evening train brings them back.
- **At work in B:** they appear on the platform as the train stands at B's station, walk the approach and into town to work, and back in the evening.
- **Missing a train.** If A's walk is held up (a crowd at the kerb, a failed leg), they take the next one: 4 minutes later. B's side doesn't know and doesn't need to. The plan's train is canonical, which is the same "put them where they were going" rule town life already uses (`Fail`, `People.cs:1093`).
- **On the train itself.** Each carriage draws the commuters the table says are on that train at that moment, sat in seats chosen by a seeded shuffle. So when you ride the 07:42 clockwise, the woman by the window is a real Porchlight resident on her way to her job in Lanternport, and you can walk up to her for her name tag. The same people ride it every working day.

**Errands by train** (later): visits and shopping trips to another town, using the same mode rule as the bus (the train beats driving by a fifth).

**Mode choice for the rest.** A resident with a job in their own town never takes the train. The line is between towns.

**What Manage shows.**
- **The county map:** the line, the stations, both trains moving by the timetable, and each one's riders (players and townsfolk).
- **A person's day:** "Train to Lanternport · 07:42 clockwise", with the station as its `DayPlace`.
- **A town:** a "Trains" section listing riders leaving and arriving, and in its figures, rail commuters out and in.
- **A station's focus:** the next departures and who's waiting.

### 4.12 Crossings and the land

- **Bridges, not level crossings.** At each crossing the track rises on an embankment to pass 2 tiles **(measure)** over the highway, on a short bridge, and comes back down. At 1 in 40 that's 80 tiles of ramp either side. The highway's space is untouched apart from the bridge piers beside the verge (`Solids`), drawn as part of the bridge. No barriers, no waiting, no cars on the tracks.
- **Hills.** `CountyTerrain` keeps the land level within `FLAT` of the line (another distance source beside boxes and highways, sampled every 3 tiles: `CountyTerrain.cs:89-103`), with the embankments as a raised band at each bridge. `CountyCheck`'s level-along-highways test gets a sibling for the line.
- **Planes.** The overhead wires are left out (no catenary: say it's a diesel), so nothing over the line is in the way of flying.
- **Walking on the line.** The track is outside every space's walk mask, so you can't walk onto it except on the platform. You can't drive onto it either: it's countryside to the car.

---

## 5. The numbers, worked through **(estimate)**

Ride times use the profile in §4.5, with 25 s dwells at stations passed on the way, taking whichever direction is quicker. Drives use the highway lengths in [highways.md](highways.md), crossing Porchlight's 256 tiles of streets where the route goes through it, at top speed (5.2) on highways and 4 on streets, then at boost (17.7, and 6 in town).

| From → to | By train | Driving at top speed | Driving at boost |
|---|---|---|---|
| Porchlight → Lanternport | 33 s | 26 s | 8 s |
| Porchlight → Juniper Falls | 33 s | 34 s | 10 s |
| Lanternport → Ember Crossing | 34 s | 85 s | 25 s |
| Ember Crossing → Juniper Falls | 47 s | 88 s | 26 s |
| Lanternport → Juniper Falls (across the county) | 92 s | 124 s | 60 s |
| Porchlight → Ember Crossing | 93 s | 23 s | 7 s |

Add a walk at each end: about 10 s on the approach (34 tiles at 3.4), the same distance a car covers from the gate. Waiting averages half a headway, about 2 minutes, unless you check the board.

**What this says.**
- **Against a car driven normally, the train wins across the county.** Lanternport to Ember Crossing or Juniper Falls, and Ember Crossing to Juniper Falls, are 1.4 to 2.5 times quicker. That's what *faster than a car to the other side of the map* means for townsfolk, and for a player who isn't racing.
- **A player on boost still wins.** At 17.7 tiles/s, about 3½ times top speed, a boosting car is quicker than anything on rails that stops at stations. Matching it would need a cruise near 40 tiles/s and taking boost away from highway driving. Neither is worth it: the train's case is that it's restful, social and needs no car.
- **Porchlight ↔ Ember Crossing is the train's worst pair.** They're 120 tiles apart by the P–S spoke, but four stretches apart round the loop. The fix, if it matters, is a fifth station at Ember Crossing's N gate (~70 tiles from Porchlight's, over the bridge): walking between the two stations is then quicker than driving. Or accept it: nobody takes a train to the next town along a spoke.
- **Why not the outside loop.** Round the outside of all four towns it's about 3,000 tiles. Then Porchlight ↔ Ember Crossing is 140 s by train, and even across the county the train only ties with a car. The inside loop is the one that earns its keep.

**What to measure:** the time to build each town while the train is running into it on WebGL (§4.6), the carriage size against player and townsfolk models, and frame time with both trains and their riders drawn.

---

## 6. A suggested order

1. **`CountyRail` and its twin.** The routing, stations, bridges and sampling (C#), the TypeScript twin, and `rail-vectors.json`. `Checks rail` asserts:
   - the line is closed, and clear of every box by `RAIL_CLEAR` and of every highway's corridor except at bridges;
   - the bend radius is at least 60, and each bridge is square to its road;
   - each station is within reach of its gate;
   - it's the same line for none to three private towns.
2. **The land and the look.** `CountyTerrain` keeps clear of the line, and there are embankments and bridges, track meshes in the county's chunks and station spaces from `RoadSpaces`. You can walk out of a gate to a platform. Then the timetable, with both trains drawn going round. `CountyCheck` gets level-along-the-line, and you can drive to every station.
3. **Riding.** The carriage frame, doors on the timetable, getting on and off, the room camera aboard, building ahead along the line, and "can't get out until the next stop". `Checks cabin` walks a player round a moving train (held in the carriage at every acceleration, no way out while it's moving, out at the next platform).
4. **The rail room.** `rail:public`, carriage-frame checks, boarding and alighting with `arrive`, reconnecting to the next station, and the 24-a-train limit.
5. ***All aboard.*** The building blocks and waits, the unlock, the mission surviving the change of room, and its tests.
6. **Commuters.** `rail-commute.json` from `npm run town`, `Place.Station`, `RailCommute.Plan`, `Where.OnTrain`, the riders drawn in their seats, and `Checks railcommute`. Then Manage: the line, the trains, the day entries and the town's "Trains" section.
7. **Directions by train,** in `CountyRoute`.
8. **Later.** Errands by train, riders seen through the windows from outside, a fifth station if Porchlight ↔ Ember Crossing needs it, and the north branch for private towns.

---

## 7. Open questions

- **Is the mission the unlock?** This plan reads "until you complete the mission the doors don't open" both ways: in normal play the doors stay shut until you've done the mission, and during it they stay shut until you've finished. If you meant only one of these, the other comes out easily: drop the `train` unlock, or drop `hold_doors`.
- **"2 trains": two trains on one loop, or two lines?** This plan has one loop with a train each way. Two lines (say west–east through Porchlight, and a loop round the rims) would each need their own track, and a train on each would run every 8 minutes or so.
- **Do players need tickets or fares?** There's no money in the game yet. The ticket in the mission is only story.
- **Should the line pass through a town (with a level crossing in its streets) once towns can be regrown with a corridor in their `Skeleton`?** It would be more like a real railway town, but it breaks "towns don't know where the train is". This plan keeps them apart.
- **How big are the carriages?** 6 × 1.5 tiles is a guess that has to suit the player's walk radius (0.1), the camera in a room, and townsfolk seated two by two.
- **What happens when a train is full?** 24 players a train is a guess. Should a full train still let in someone mid-mission?
- **Should people outside see riders** (players' faces at the windows), or is a train from the outside just a train?

## Sources

- Railway level crossings, minimum warning time: 49 CFR 234.225, https://www.ecfr.gov/current/title-49/subtitle-B/chapter-II/part-234/subpart-D/section-234.225
- Dwell times and headways: TCRP Report 165, *Transit Capacity and Quality of Service Manual*, 3rd ed., https://www.trb.org/Main/Blurbs/169437.aspx
- Moving platforms with a kinematic character controller: Unity's `CharacterController` (https://docs.unity3d.com/Manual/class-CharacterController.html) and the Kinematic Character Controller package's documentation of moving platforms
- Gravity models and friction: NCHRP Report 716, *Travel Demand Forecasting*, as already used in [town-life.md](town-life.md) (who works where)
- Routing roads over terrain with A\* and costs: Galin et al. 2010, as cited in [highways.md](highways.md)
- Curve fitting: centripetal Catmull-Rom, https://cemyuksel.com/research/catmullrom_param/

# sim: the towns' traffic and townsfolk, run on the server

Every town in every county has its cars and townsfolk moved on here, ten times a
second, by the game's own code (`unity/Assets/Porchlight/Runtime/Shared`, compiled
in). It doesn't have a copy of that code, so a town here is the one each player's
game builds from the same key: the same cars and people, in the same order, from
the same seeds (`src/SimTown.cs` follows `ExploreView.Populate` step for step).

The game server (`server/src/sim/`) starts this as a child process (or several:
`SIM_WORKERS`, with the towns shared between them). It tells the worker which towns
there are, where the players in each are (the traffic stops for them) and which
cars they've taken. From each tick it keeps every town's latest state, and it never
copies that state for each viewer:

- **A player in a town** gets the whole town when they arrive (about 1 KB). After that
  each tick sends only the cars and people the player's game would have wrong by
  carrying each one on along its heading at its speed (`src/Delta.cs`). That's about
  a fifth of the whole. Nobody hosts any more: the room's `host` is `"server"`, and
  every player's game follows (`WorldSync.ReceiveDelta`). A car carried on toward
  you waits short of you until the server's next word on it. Each delta ends with
  the town's traffic lights: for each signal, its green stage and the milliseconds
  until it ends (3 bytes each). A player's lamps show them (`WorldSync.Showing`) a
  moment behind, like the cars. The game doesn't run the town's life while
  following, and the server's lights change early for waiting cars, so the clock
  alone can't give them.
- **Manage** (`/mp/traffic/feed`) has every town's traffic, whether anyone's in it
  or not. It gets the towns on screen close up ten times a second (it says which:
  `POST /mp/traffic/focus`), and the rest's traffic once a second. While a player
  runs a town instead (see below), Manage shows theirs, since that's what the players see.
- **Anyone** can ask where a car or townsperson is right now, and who it is
  and what it's doing: `GET /mp/sim/where?town=<key>&kind=car|person&i=<n>`.
- **The town's life** (everyone's day, by the county clock: [docs/town-life.md](../docs/town-life.md))
  is run here too. The server keeps each town's latest (its clock, who's indoors where,
  who's off the map at each gate, the day's figures): `GET /mp/sim/life?town=<key>`, and who's
  in one building: `GET /mp/sim/building?town=<key>&i=<n>`. Manage shows both.
- **One car or townsperson in focus** (Manage): why it's doing what it's doing and what's
  next, followed by who it is: `GET /mp/sim/focus?town=<key>&kind=car|person&slot=<n>` (or `&id=<n>`).

If the worker isn't there (no build of it, or `SIM=off`), or it stops, or someone
in the town is on a game too old to follow the server (the game says it can when it
joins: `follows: 1`), the server falls back to how it was before: each town's
players run its traffic (one of them hosts). A worker that stops is restarted, waiting longer each time it keeps
stopping, and towns come back once they're made again.

## The wire (stdin and stdout)

Each frame is a u32 (little-endian) giving the length of what follows, a u8 type,
then the body. Log lines go to stderr.

| In  | Body |
| --- | --- |
| 1 TOWNS   | JSON `[{ id, key }]`: every town to run (the rest stop) |
| 2 PLAYERS | u16 towns, then for each: u32 id, u16 n, n × (f32 x, f32 y), little-endian |
| 3 TAKEN   | JSON `{ id, taken: ["t3", "p12"] }` |
| 4 ASK     | JSON `{ ask, town, kind: "car" \| "person" \| "building" \| "focus-car" \| "focus-person", i, by? }`: about one car slot, person (townsfolk index) or building (zoning's index) now; or Manage's focus on a car or person (its decision tree, queue and way ahead: [docs/town-life.md](../docs/town-life.md) §11), `i` being where it's drawn (`by: "slot"`) or who it is (`by: "id"`) |
| 5 COMPANY | JSON `[{ id, people: [[record, mode, x, y, heading], …] }]`: the townsfolk in the players' company, town by town, held where the players say till they're dropped from it ([docs/npc-company.md](../docs/npc-company.md)). Sent every 100 ms while any town has someone held, once more when none has; a town not listed has nobody held |

| Out | Body |
| --- | --- |
| 1 READY | JSON `{ id, cars, people }` or `{ id, error }` |
| 2 TICK  | f64 time (unix ms), u16 towns, then for each: u32 id, u16 cars, u16 people, the records (7 bytes each, `WorldSync`'s), u32 delta length, delta |
| 3 LOOKS | JSON `{ id, looks }`: the townsfolk added since the town was made (drivers put out of taken cars). The next tick goes out whole. |
| 4 STATS | JSON `{ towns, ticks, avgMs, maxMs }`, once a minute |
| 5 LIFE  | JSON `{ id, clock, time, inside: [[building, n]], offMap, gates, stops, summary }`: each town's life, once a second (`SimTown.Life`) |
| 6 ANSWER | JSON `{ ask, answer }`: to ASK; `answer` is null if there's no such town, car, person or building |

A car or person record whose x and y are both 0xFFFF is an **empty slot**: nobody's
out in it now (`WorldSync.HIDDEN`). The traffic is drawn through a fixed set of
slots, filled as people come out and emptied as they go in.

## Slow ticks

A tick that takes 100 ms or more is logged as it happens, taken apart, for instance:

```
sim: slow tick 412 ms: messages 2 ms, towns made 0 ms, step 405 ms (slowest seed=lanternport&width=2 398 ms), life 3 ms, a full GC
```

- `messages` is what came in from the server (TOWNS, PLAYERS, ASK and so on), with any message
  over 5 ms named.
- `towns made` is towns joining the ticks.
- `step` is every town moved on, naming the slowest town.
- `life` is the once-a-second LIFE messages.
- `a full GC` means a gen-2 collection ran during the tick.

Two asks used to run on the tick's own thread and hold up every town; they don't any more:

- **`home-rail`** (Manage's county map, the first time for a county): laid out on a thread of its
  own, and answered from there. It took 675 ms on the box in beta #3.
- **`ground`** (each room as it opens: the race course and parked cars): worked out once per town
  and kept, since a town's streets don't change while it runs.

## Building, running, measuring

```sh
dotnet build sim/Porchlight.Sim.csproj -c Release   # dev.sh does this when dotnet is installed
dotnet sim/bin/Release/net8.0/porchlight-sim.dll --bench server/towns 10 1.0
```

`--follow server/towns` runs each starter town twice, once as the server does
and once as a player's game following its deltas, and fails if what's drawn
strays from the server's (it's about 0.02 tiles off on average), or if a car or person is
shown on one side and hidden on the other.

The bench makes the starter towns ten times over (40 towns), at the morning rush
(08:15 on a fixed weekday), ticks them all for a minute's worth, and prints the cost of a tick and how much the deltas save. It fails
if a town's tick averages more than the budget (1 ms; here it's about 0.18) or if
the deltas save too little. CI runs it, and also runs the real worker through the
real server (`server/test/sim.test.ts`, `sim-room.test.ts`). CI then publishes the
worker as a self-contained binary for the box (linux-musl-arm64) into `server/sim/`,
where the image picks it up.

`--soak server/towns 40 porchlight` runs the towns (here only Porchlight) flat out from midnight
for 40 hours of town time, as the worker runs them, and after each hour does a full collection and
prints the heap and each town's sizes (the same as the minute's STATS line). It's for finding what
grows. For issue #26 (beta #2's sim slowed through the day and ran out of its 192 MB heap) it showed:

- **No leak.** Porchlight's heap after a full collection goes from 24 MB at night to its peak in the
  evening, and the next day comes back to the same peak, never past it.
- **What the day adds is mostly the trips kept for Manage's day** (`Person.recent`, about 54,000 by
  evening in Porchlight). Kept as whole `Trip`s they were ~17 MB, and the evening's peak was 41 MB.
  Now each is a small `TripMade`, only today's, and the peak is 34 MB. The rest is the day's
  traffic itself.
- **A tick costs what the hour's traffic does**: an hour of town time ran in ~8 s at night and
  ~60 s at midday. So "slower the longer it runs" was the day getting busier (03:36 → 15:20 in
  beta #2), with the GC working hard against a cap that seven towns' afternoon peaks didn't fit in.

Settings (on the server): `SIM=off`, `SIM_COMMAND` (a worker command of your own),
`SIM_WORKERS` (default 1), and .NET's own, such as `DOTNET_GCHeapHardLimit`
(320 MB on the box, and `DOTNET_DbgEnableMiniDump=0`). For tests only, the worker reads `SIM_CLOCK_SHIFT_MS`: its
towns' clock runs that far ahead of the real one. The server's end-to-end tests
set it so their towns are at 10:30 county time whenever CI runs them, since at
night there's hardly a car on the road to test with.

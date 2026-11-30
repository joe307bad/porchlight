# Street editor: the wire between Manage, the server and the draft worker

The formats the street editor's three parts share ([street-editor.md](street-editor.md)):
Manage's edit screen (`manage/src/edit/`), the server (`server/src/multiplayer/edit.ts`) and the
draft worker (`porchlight-sim --draft`, `sim/src/Draft.cs`). Points are `[x, y]` in the town's
tiles (not the county's). Keys are town keys, `rev` included.

## The skeleton

What an editor decided, as `Model/Skeleton.cs` reads and writes it:

```jsonc
{
  "v": 1,
  "center": [128.5, 120.5],                 // the bullseye, or absent
  "mains": [ { "pts": [[x,y], …], "kind": "main", "cls": "arterial" } ],   // every main road once any is edited, else absent
  "streets": [ { "pts": [[x,y], …], "kind": "street", "cls": "local" } ],  // pinned streets
  "removed": [ [[x,y],[x,y]] ],              // generated roads deleted, by their two ends
  "roads": [ { "a": [x,y], "b": [x,y], "cls": "collector", "lanes": 2, "divided": true, "oneWay": false, "locked": true } ],
  "junctions": [ { "at": [x,y], "control": "auto|free|stop|allway|signal|roundabout",
                   "slips": [0, 90] } ],                       // slip roads asked for: the heading (degrees) of the road each leaves
  "buildings": [ { "at": [x,y], "removed": false, "kind": "house|shop|workshop", "trade": "Books",
                   "name": "Joe's Place", "favorite": true } ],  // §14: matched within 1.5 tiles of a building's middle
  "regions": [ { "blocks": [ [[x,y], …], … ], "salt": 123456,             // areas regenerated, in order
                 "want": { "roundabout": false, "park": false, "school": false, "shops": false, "houses": false } } ],
  "parks": [[x,y]]                           // the town's extra parks' middles, kept green (set by the worker with the first region)
}
```

`center` is the **downtown**: moving it gathers the core, the zones, the shops and the tall buildings
round it, but the town's circle, gates and main roads stay. `mains`, `removed` and `roads` are read for
older drafts and revisions, but the edit screen no longer makes them, and it may leave out any of the lists.
`streets` (a road drawn between two junctions), `junctions` and `buildings` are made by its tools
(street-editor.md §14).

What the edit screen does (street-editor.md §13):

- **Regenerate:** adds a region of the picked blocks' outlines (`town.blocks[i].poly`), a new random
  salt and the boxes ticked. Undo takes it off again.
- **The bullseye:** `center`, held within 0.7 × `townRadius` of `town.center`.
- **After every plan:** the answer's `skeleton` replaces the draft's (it is what the worker settled on),
  and the blocks whose middles are inside the area just regenerated are picked again.

The rules the edit screen used for drags (no longer made):

- **A main road changed** (a junction or bend of one dragged, one drawn or deleted): `mains` becomes every
  main road in the town as it's drawn now, with the change made. From then on main-road edits change
  `mains`. Gates (the four road ends at the map's edges) never move.
- **A street changed:** each street touched goes into `streets` with its new points, and its old ends
  into `removed`. A pinned street that's changed again just changes in `streets`.
- **A junction moved** moves the ends of every road that meets there (main roads and streets alike).
- **The bullseye:** `center`. With `mains` absent, the main roads are routed to it again; either way
  the zones, land value, the high street and the shops arrange themselves round it.
- **Deleted:** a pinned street leaves `streets`; a generated one's ends go into `removed`; a main road
  leaves `mains`.
- **Side panel:** class, lanes, divided, one way and lock go in `roads` (matched by the road's two
  ends within a tile); a junction's control in `junctions` (within 1.5 tiles).

## The draft worker

`dotnet sim/bin/Release/net8.0/porchlight-sim.dll --draft`: one JSON request a line on stdin, one
answer a line on stdout, each with the request's `id`. Logs on stderr. It keeps each key's terrain
(the stages before the roads) so a re-plan starts at the roads.

| Op | Request | Answer |
| --- | --- | --- |
| `plan` | `{ id, op: "plan", key, skeleton, base?: { key, skeleton }, full?: bool }` | `{ id, ok: true, ms, town, skeleton, regions, problems, changes }` |
| `day` | `{ id, op: "day", key, skeleton }` | `{ id, ok: true, ms, day }` |
| `houses` | `{ id, op: "houses", key, skeleton }` | `{ id, ok: true, houses: [[x, y], …] }` |

Any op can answer `{ id, ok: false, error }`. `full: true` grows the town from scratch with every
stage's checks (what Commit runs), the skeleton as given; otherwise from the cached terrain, checks on too,
and **settled**:
- If a stage's rule breaks, or the newest region lacks what it wanted, that region is tried with other
  salts, up to 5 tries.
- If nothing keeps the rules, the region is left out.
- A downtown that breaks a rule is pulled towards the centre.
- The first region sets `parks`.

The answer's `skeleton` is what it settled on. Its `regions` is `[{ index, ok, text }]`, saying whether
each region has what it wanted (`text`, for example "No room for a roundabout there"). The cache holds
each key's model through the main roads (`roads`), whatever the bullseye: a cached model has its
`downtown` set again from the skeleton's `center`. A skeleton with its own `mains` is cached by those too.
A `day` is kept by key and skeleton (a day is over a minute's work in Porchlight). The server sends `day`
to a second worker of its own, so a day never holds up a `plan`.

**`town`**

```jsonc
{
  "width": 256, "height": 256, "center": [x,y], "downtown": [x,y], "secondCentre": [x,y] | null, "townRadius": 128,
  "gates": [[x,y]],
  "water": "<base64: one bit a tile, row by row, lowest bit first>",
  "nodes": [ { "id": 0, "at": [x,y], "legs": 3, "gate": false } ],
  "roads": [ {   // pts: the road graph's own points (not the drawn, smoothed line), so sent back in a skeleton they lay the road where it is
      "id": 0, "from": 0, "to": 1, "kind": "main|street|path", "cls": "arterial|collector|local",
      "pts": [[x,y], …], "name": "Elm Street", "width": 2,
      "design": { "lanes": [1, 1], "width": 2, "divided": false,
                  "pockets": [ { "atTo": true, "left": true, "length": 4.8 } ],
                  "flow": [420, 380], "vc": 0.62, "relief": false, "locked": false } | null
  } ],
  "junctions": [ { "node": 3, "at": [x,y], "form": "plain|roundabout", "radius": 0,
                   "control": "free|stop|allway|signal|yield|auto", "protectedLeft": false,
                   "slips": [ [[x,y], …] ], "entering": 1200,
                   "legs": [ { "road": 7, "heading": -90.0, "name": "Elm Street" } ],      // its roads out, by heading (degrees, y south)
                   "asked": { "control": "roundabout", "slips": [0] } | null } ],        // the skeleton's word on it
  "blocks": [ { "id": 0, "poly": [[x,y], …], "transect": 4, "era": "core|garden|postwar", "park": false } ],
  "buildings": [ { "id": 0, "kind": "house|shop|workshop|church|hall|school|supermarket|petrol|fire|clinic", "poly": [[x,y], …], "floors": 2,
                   "at": [x,y], "everyday": true,                                   // its middle; may an editor change it
                   "name": "Maple Books", "trade": "Books", "what": "Bookshop",    // a business's (Explore/Storefronts.cs)
                   "named": false, "favorite": false } ],                          // an editor's name; an editor's favourite
  "notes": [ { "at": [x,y], "text": "Elm Street is still over capacity (1.2)" } ],
  "stats": { "houses": 1789, "people": 4473, "shops": 120, "buildings": 2171, "roads": 502, "junctions": 307,
             "roundabouts": 2, "pockets": 14, "signals": 7, "ms": { "roads": 40, "streets": 120 } }
}
```

**`problems`**: `[{ level: "error" | "warning", text, at: [x,y] | null }]`. Errors stop Commit. An error
is a stage's own check that settling couldn't put right (`at: null`), which is rare: settling leaves out
whatever broke it. Warnings: a region without what it wanted (as in `regions`), and a fall in the town's
population ("Population down by 40 (1,210 → 1,170)", `at: null`). The
junction gap and angle checks, the design's notes and the over-capacity and pinned-point warnings are gone
(street-editor.md §13). With no design yet (`model.design` null), roads have `design: null`, junctions
`form: "plain"` and the skeleton's own control for them (else `"auto"`), and the roundabout, pocket and
signal counts are 0.

**`changes`** (when `base` is given): `{ population: [before, after], shops: [before, after],
roadsAdded, roadsRemoved, roundabouts: [before, after], signals: [before, after] }`.

**`day`**: `{ trips, meanCarMin, p90CarMin, meanWalkMin, failed, gaveUp,
worst: [{ at, delayS, control }], pockets: [{ at, storage, worstQueue }] }`. While it runs, the worker
writes progress lines with the request's id and no `ok`: `{ id, progress: { stage, done } }` (`done`
0..1): "Growing the town", "Laying out its streets and lots", "Moving everyone in", "Living the day:
7:30 AM" each simulated half hour, then "Counting the trips and the hold-ups". A day already run (the
same key and skeleton) is answered at once, with none. `worst`: the ten junctions
with the most car delay in all, `delayS` their mean wait. `p90CarMin` is from each drive's time, watched
minute by minute. `pockets` is `[]` until the road network's lanes say which are pockets.

## The server

Signed-in, by the session cookie, as the rest of `/mp`. Only **admins** edit streets
(`server/src/admins.ts`: the addresses in `ADMIN_EMAILS`; `infra/README.md#admins`), any town they
can enter. Every `/mp/edit/` route answers 403 to anyone else; `/mp/towns/skeleton` is anyone's (the
game grows edited towns with it). `EDITORS` is gone.

| Call | Body or query | Answer |
| --- | --- | --- |
| `GET /mp/towns/skeleton` | `?key=` | `{ key, rev, skeleton }`; 404 if that key has no skeleton |
| `GET /mp/edit/towns` | | `[{ key, name, rev, mine, editable }]` |
| `GET /mp/edit/draft` | `?town=<key>` | `{ town, baseRev, skeleton, commands, updatedAt, stale, current: { rev, skeleton } }` (a new draft from the current revision if there's none) |
| `PUT /mp/edit/draft` | `{ town, baseRev, skeleton, commands }` | `{ updatedAt }` |
| `DELETE /mp/edit/draft` | `?town=<key>` | `{}` |
| `POST /mp/edit/plan` | `{ town, skeleton, seq }` | the worker's `plan` answer (base: the current revision), plus `seq`; `{ ok: false, error: "superseded", seq }` if a newer plan from the same editor for the same town came while it waited |
| `POST /mp/edit/day` | `{ town, skeleton }` | `{ draft: day, live: day }` |
| `GET /mp/edit/day/progress` | `?town=<key>` | `{ running: false }`, or while this editor's day runs `{ running: true, seconds, draft, live }`, each run's latest `{ stage, done }` (null: waiting its turn) |
| `POST /mp/edit/commit` | `{ town, skeleton, message }` | `{ key, rev, rehoused, players }` (households moved; characters playing there now); 409 `{ problems }` if it has errors, 409 `{ error }` if a commit's under way or the town changed since; 400 if the worker can't grow it |
| `GET /mp/edit/history` | `?town=<key>` | `[{ rev, message, by, at }]` |

`town` is any revision's key of the town (it's found by its key without `rev`). `GET /mp/edit/draft`
keeps the new draft it makes.

**Tables:** `town_revisions (id, town_id, rev, key, skeleton jsonb, houses jsonb, committed_by, message,
committed_at; unique town_id + rev)`: `key` is that revision's whole key (what `/mp/towns/skeleton` and the
simulation look it up by), `houses` its house tiles from the worker (what a character may claim in it,
as a starter town's file says for revision 0). `town_drafts (id, town_id, author, base_rev, skeleton jsonb,
commands jsonb, updated_at; unique town_id + author)`. `notices (id, character_id, text, created_at)`:
told to the character as `notice { text }` when they next join a room, then deleted.

**Commit**, in order: the worker's `plan` with `full: true` (409 on errors) and `houses`; in one
transaction with the town's row locked: the revision row, `towns.key` set to the key with
`rev=N+1`, households whose house tile is no longer a house moved to the nearest free house (a
household together), each told by a notice; then the old room broadcasts `town-rebuilding`
`{ name, by, seconds: 10, key }` (and takes nobody new), and after 10 s saves everyone, carries where
each stood over to the new key, and closes each connection with code **4103** (`CLOSE_TOWN_REBUILT`;
4100 is already `CLOSE_SIGNED_IN_ELSEWHERE`), reason `rev=N` (a close reason holds 123 bytes, and a key is
longer: the whole key came in `town-rebuilding`). The sim worker is sent the new key and its skeleton in
TOWNS (`[{ id, key, skeleton }]`), and drops the old.

**Starting up:** a town that comes with the game and has been edited is never put back as its file has
it: with the file's key unchanged it stays as it is; if the file's key changed, the new key takes the
edit's `rev` and skeleton (and its households are rehoused into the file's houses, as for any regenerated
starter town).

Then, in the background, every edited town's houses are asked of the worker again (`settleEditedTowns`,
edit.ts): a revision keeps the houses the worker found when it was committed, but the game grows the town
with the generator it was built with, so once the generator changes the two can differ and a house the
game offers is turned down ("There's no house there."). Where the worker's list now differs, the revision
takes it, and households whose house is gone move as a commit moves them (each told by a notice).

**The game:** before growing a town whose key has `rev` above 0 it fetches `/mp/towns/skeleton`
and puts it in `Skeletons`. On `town-rebuilding` it shows a banner; on close code 4103 it grows the
town from the new key and joins its room, where it stood if that's still open ground, else at the
nearest street, else at its door.

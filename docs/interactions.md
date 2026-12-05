# Hugs, high fives and picnics

What players do together (issue #11). A hug or a high five takes two players, and the second one always has to agree. A townsperson who has stopped to chat with you agrees without being asked. A picnic takes one press to lay out and sit down at, and anyone can come and sit at it.

## Playing it

| | Keys | Controller |
| --- | --- | --- |
| Ask for a hug, or hug back | H | X |
| Ask for a high five, or high five back | 5 | Y |
| Lay a picnic and sit at it, sit at someone's, or get up | P | B, with no car in reach |
| Get up from a picnic | P, G, a jump, or walk off | B, A, or the stick |

- **Asking.** Stand near another player (within `Together.REACH`, 1.2 tiles) and face them. The prompt says "H to hug · 5 to high five Sam". Press one, and they're asked: "Sam asks for a hug · H to hug back". If they press the same key, you both do it. If they press nothing within 10 s (`ASK_MS`) or walk off, the ask lapses and you're told "Sam didn't take you up on a hug". If you both ask each other for the same thing, that counts as a yes from both.
- **Doing it.** Each of you steps in to `Together.HUG_GAP` (0.08 tiles, middle to middle) for a hug or `FIVE_GAP` (0.17) for a high five, and turns to face the other. You're held there for `HUG_S` (3 s) or `FIVE_S` (1.6 s), and your input is ignored, including jumps. Walking out of a hug ends it for both of you. When it's over, each of you steps back a little (`STEP_BACK`, 0.1 tiles), and a townsperson steps back from you too; pushing to walk cuts the step short. While you're posed together, the other person is on the companion layer (as a mission's people are), so your orange x-ray isn't painted over them while they're pressed against you.
- **Townsfolk.** Someone stopped to chat with you, or following you ([npc-company.md](npc-company.md)), hugs you or high-fives you straight away, with no asking. A follower can be anywhere about you (they walk behind you): you turn to them, and they stop and face you for it.
- **Picnics.** Press P on open ground that's off the streets and their sidewalks. A picnic table, with a checked blanket under it and a pie and bowls on it, is laid out in front of you, and you're sat at it facing the table. Anyone can walk up and press P to sit at the nearest free seat. Getting up leaves the picnic to the others, and when the last person gets up it's packed away. While you stand still somewhere a picnic would fit, the prompt says "Press P for a picnic".
- **Aboard a train.** Two players stood in the same train can hug and high five as anywhere else (issue #40). Neither steps over to the other in the world's terms: the train keeps carrying you each frame, stood still in its carriage, and you don't step back afterwards. There are no picnics aboard ("No picnics aboard the train"), since a picnic stays where it's laid and the train would be gone from it. Someone aboard is on foot: their `ride` is the train's tag (`train:<g>:<u>:<v>`), not a driver's session.
- **Animals** have no arms to hug with, so they only turn to face the other person.

## The room (server/src/multiplayer/interact.ts)

Each player's `act` in the room's state says what they're doing with someone, or is `''`:

| `act` | |
| --- | --- |
| `hug,<session>` / `five,<session>` | with another player; both have it, each naming the other |
| `hug,#<record>` / `five,#<record>` | with a townsperson in their company (the town's record, as in `company`) |
| `sit,<picnic>,<seat>` | sat at a picnic (a key of `CityState.picnics`), in seat 0-3 |

`CityState.picnics` holds each picnic's `x`, `z` and `yaw`, and `by`: the name of the player who laid it. Who sits where lives on each player's `act`, so a picnic itself is only a place.

| Message | | The room checks |
| --- | --- | --- |
| `ask { to, kind }` | client → room; the room sends `asked { from, name, kind }` to `to` | both on foot (stood aboard a train counts), here, doing nothing, within `GESTURE_REACH` (2.5 tiles, the game's reach plus lag); at most one ask a second from each player. Two aboard the same train are measured in its carriages (their ride tags' `u`, `v`), not in the world: each one's position lags the train by their own round trip, at 40 tiles a second |
| `answer { from, kind, yes }` | client → room; the room sends `answered { by, name, kind, yes }` to the asker | the ask is open and is to this player; on a yes, both are still free and near |
| `act { kind, record }` | a hug or high five with a townsperson | the record is in the player's `company` |
| `picnic { x, z, yaw }` | lay a picnic and sit at seat 0 | not aboard a train, within `PICNIC_REACH` of the player, in the town, at least `PICNIC_APART` (1.2 tiles) from any other picnic, and no more than `MAX_PICNICS` (40) in the town |
| `sit { picnic, seat }` | sit at a free seat | the picnic exists, the seat's free, and the player is within reach |
| `stand {}` | get up | |

The room clears a hug after `GESTURE_MS` (`hug` 3000, `five` 1600), for both players at the same moment. It also ends one early if a player gets into a car, drops, leaves, is teleported, or moves more than `GESTURE_BREAK` (4 tiles) from their partner. A sitter who moves more than `PICNIC_LEAVE` (3 tiles) from their picnic, or gets into a car, gets up. An open ask lapses after `ASK_MS`, or when either player leaves, and the asker is told no. On every tick, any picnic with nobody sat at it is packed away.

Where a picnic goes is the game's call, as positions always are. The game checks the spot is open ground clear of anything solid and off the streets (below), and the room checks only that it's beside the player and clear of other picnics.

## The game

- **`Explore/Together.cs`** (shared, pure) holds `Act` (the string, read and written), the gaps and lengths, `Together.Stance` (where you stand to face someone), and `Picnics`: the seats of the park kit's picnic table (`props/picnic-table`, 1.8 m long, benches 0.48 m up, at 4 m a tile). Seats 0 and 1 are on the front bench and 2 and 3 on the back, each facing the table. `Picnics.LaidBy` places the table so that seat 0 is exactly where you stood, facing the way you faced.
- **`ExploreView.Together.cs`** handles the keys, the pad and the prompt line. It holds you in place while you sit or hug, steps you in to face your partner, and lays, joins and leaves picnics. Online, it follows what the room says about you. When you sit, stand, lay a picnic or hug a townsperson, it acts on your press straight away and keeps that guess for up to `OPTIMISTIC` (1.5 s), or until the room's `act` for you changes. Offline, it decides everything itself, with only your own picnic and townsfolk to do things with.
- **A picnic's spot.** Every point of `Picnics.Footprint` (the table's corners, its middle and its four seats) must be `Player.Standable` on the open-ground mask, and must be further than `Layout.SIDEWALK` from the kerb line (`Kerbs.Edge`), so off both the carriageway and the sidewalk. You must be outdoors (not in a room), and the table at least `Picnics.APART` from any other picnic.
- **Poses** are bone poses applied over the Animator in `LateUpdate`, as `ArmWave` and `SeatPose` are. `Rendering/Gesture.cs` does the hug: arms flung wide, then wrapped round the other person (the left over their shoulder, the right round their middle, forearms in behind their back), with a lean and a slow sway. Each hugger's body is shifted to their own left and their head turned and tipped aside, so the kit's big heads pass each other onto the other's shoulder instead of meeting face to face. It also does the high five: the upper arm goes out to the side with the elbow bent square and the forearm up, then the forearm swings in so the hand meets the other's halfway between them, as high over the elbow as it reaches. Both use the hand on the same side of the pair (one left, one right), worked out the same way from either end, so the hands meet. Sitting uses `SeatPose`, with the bench top as the walker's `floor`.
- **Other players** (`Rendering/Remotes.cs`) are posed from their `act`. A sitter eases onto the seat from where they stood. The seat comes from the picnic's spot, so it's the same on every screen. A hugger turns to you, to another player, or to the townsperson they're with. Townsfolk in anyone's hug are posed by `PoseTogether`.
- **Picnics** are drawn by `Rendering/PicnicViews.cs`: the blanket is built as checks with `MeshBuilder`, the table is the park kit's model, and the food is the Thanksgiving kit's pie and bowls (`Catalog.FEAST`).

## Checks

```sh
npm --prefix server test                                 # server/test/interact.test.ts: ask and yes, no, too far, at the wheel, both asking, walking off mid-hug, townsfolk only in your company, picnics laid, seats taken and freed, the last one up, leaving
dotnet run --project "unity/Tools~/Checks" -- together   # the act string, a picnic's seats, where two stand
```

## Not yet

- A park's own picnic tables can't be sat at yet. Only a picnic you lay out can.
- Manage's live map doesn't show who's hugging or picnicking: the feed's player record has no `act`.
- There's no sound or sparkle when the hands meet in a high five. `Avatar.Clapped` marks the frame they do, for when there is.

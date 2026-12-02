# Townsfolk in your company

Walk up to someone out on foot and they stop and look at you. Jump to ask them along and they follow you about. Jump while facing them to send them off. This covers the town's people out on foot, every one of them on their way somewhere with a day of their own ([town-life.md](town-life.md)); a stroll is a Walk in someone's day. It also covers what everyone else in the town sees.

## On your screen (ExploreView.Company.cs)

- **Stopping.** The nearest free townsperson within `NOTICE` (1 tile) stops and turns to you. "Free" means not sent off lately (`aloof`), not out of sight, and not in another player's company. They stay stopped while you stay within `NOTICE_KEEP` (1.8 tiles), so stepping back doesn't let them go.
- **Patience.** Left standing for `PATIENCE` (30 s) without being asked along, they turn away and get on with their day. They won't stop for you again for `IMPATIENT` (20 s).
- **Following.** Asked along, they wave, then walk the way you walked (as before). You keep one follower at a time. Asking someone new along sends the last one off.
- **Letting go.** Walking off from someone stopped, sending a follower off, or a follower being taken by someone else lets them go. They walk back to their day (below).
- **Name tag.** Someone in a company says so: "Stopped to chat with you", "Following you", "Chatting with Sam", "Following Sam".

## Their day, held and resumed (Life/Interrupt.cs)

`TownLife.Hold(slot, at, following)` puts whoever's drawn in that person slot on hold where they stand:

- their walk is given up (out of any crowd at the kerb and off any sidewalk count), as is any queue for the bus or browsing at the market;
- nothing of theirs runs, and `PersonPoint` draws them at `standing`, which each later `Hold` moves;
- a trip that comes due meanwhile waits (`delayed`), as it does for anyone still on their last trip.

Only someone out on foot has a person slot: walking, waiting to cross, at a bus stop, or at the market. So that's who can be held. Holding again while held only moves them, and doesn't count as another interruption.

`TownLife.Release(slot, at)` sends them back to their day from `at`, on foot:

| Held while | Let go, they |
| --- | --- |
| walking a leg | walk on from `at` to where that leg went: their car (where it's parked now), the bus stop, or the door |
| waiting at a bus stop | walk back to the stop (a walk leg put in before the wait), then wait again |
| browsing the market | walk back to the market and browse again |
| any of these, with a trip come due | set off on it from `at` (StartTrip's origin is where they stand) |

While held, `DoingOf` says "Stopped to chat" or "Following someone", and Manage's hover adds where they were off to.

## In Manage: their history and what's next

Each hold is kept on the person as an `Encounter` (`Person.met`, the last 6). It records when they were stopped and let go, what they were doing (the trip's purpose, or "At the market"), and how long they spent stood chatting and how long following. Switching between the two adds the time so far to one side or the other (`Accrue`), so one encounter can be "Stopped to chat with a player 2 min, then followed them 5 min".

`FocusPerson` shows it in four places:

- **Next steps** (`queue`): while held, the first, current step is the encounter so far. The trip's legs follow with no times, marked "Then:", because they wait for the player.
- **The day** (`day.entries`): each of today's encounters goes in with status `met`, among the trips by start time. Its note says what it interrupted and when they were let go. The entries are sorted: past trips and encounters, the one under way, then what's planned.
- **What decides what's next** (`day.decides`): while held, it starts with "A player has them …".
- **`met`**: the raw list, in seconds, for anything that wants the numbers.

Manage's focus panel shows a car's next few steps (its turns and stops; a person's are their day's, so not listed twice), then **Their day**: all of it, in the order it happens, under **Today** and **Tomorrow** headings. It starts where the day began (⌂ at home), then every trip planned today: made (✓, with when they got there) or failed (✗), the times a player stopped them (◆), what's under way (▶), and what's still to come (→ next, · later); then tomorrow's plan. Today's and tomorrow's plans are drawn up afresh for the view (`TownLife.PlanOf`, the same plan `PlanDay` makes, without touching the one being followed), so the day is whole even when the town's records start part way through it (a restart) and after the plan has moved on to tomorrow's. Each trip made is matched to its planned trip by purpose and destination (`Focus.Day`; only today's trips are kept, at most 16, `RECENT`); a trip planned earlier with no record was made before the records began, and shows as made. Each place in it is named (a shop or civic building by its name) and opens that building (`dayLines` in `manage/src/life.ts`).

## Everyone else's screen

The player's game walks its company. Everyone else sees them through the town's usual stream:

1. **The game** sends `company` (`{ c }`, [Explore/Company.cs](../unity/Assets/Porchlight/Runtime/Shared/Explore/Company.cs)) every 100 ms while it has anyone, and once more with `""` when it has nobody. The string is `record,mode,x,z,heading;…`. A record is the person's place in the town's townsfolk (WorldSync's order: the life's person slots, then drivers put out of cars). The modes are 1 stopped, 2 following and 3 aboard (following you in a car, out of sight). Positions are in the room's tiles, to a hundredth.
2. **The room** ([company.ts](../server/src/multiplayer/company.ts)) checks it like a move. At most 4 entries. Each one is in the town and within `COMPANY_REACH` (8 tiles) of the player. Someone aboard is put at the player. A *new* claim has to be within `COMPANY_CLAIM_REACH` (3 tiles) of where the town's latest records have that person, so you only stop someone you're by. The first player to claim someone keeps them. The result goes on the player as `Player.company`, which everyone near sees. If a player says nothing for `COMPANY_STALE_MS` (3 s), the room lets their company go.
3. **The server's town** gets every room's company for the town ten times a second (sim `IN 5 COMPANY`, [sim/README.md](../sim/README.md)). `HeldPeople` holds each person where their player says. They're held in the life too. The records sent to every game carry those positions. Dropped from the list, a person is let go from their last position. A town's life that starts again holds them again on the next tick.
4. **Other games** draw them from the server's records as usual. They leave alone anyone in another player's company: those people can't be stopped, and the tag says whose they are. If your game finds someone it has is in another player's company, it lets them go.

**Where a player hosts** (no sim worker, or an older game in the room), the host's game does step 3 for everyone else's company. It reads each `Player.company`, eases each person there, and holds them in its own town's life. The world it sends carries them. When it stops hosting, it lets them go.

## Checks

- `dotnet run --project "unity/Tools~/Checks" -c Release -- company` covers the wire string. On each starter town at the morning rush it also checks: people held for an hour and a half stand still with their trip waiting; asked along, they're wherever they're said to be; after ten minutes following, Manage's focus puts the encounter first and the trip after, and once they're let go, the day lists "chatted 1 h 30 min, then followed 10 min" between the trip it interrupted and what's still to come; let go, they set off from there and finish the trip they were on. Someone held at a bus stop walks back to it. `HeldPeople` over the game's Traffic keeps a walker where a player says, then lets them walk on.
- `server/test/company.test.ts` tests the room's checks.
- `manage/test/focus.test.ts` checks how the day list is trimmed and marked.
- `room.test.ts` checks that a player's company is on them for everyone, and that the first to stop someone keeps them.
- `sim-room.test.ts` runs the real worker. With the town's clock set to a weekday's morning rush, one player leads someone out walking a tile and a half. Another player's stream shows them stopped, following, and held. Let go, they walk on from where they were left.

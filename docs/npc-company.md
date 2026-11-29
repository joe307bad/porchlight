# Townsfolk in your company

Walk up to someone out on foot and they stop and look at you. Jump to ask them along and they follow you about. Jump while facing them to send them off. This covers the wanderers (who just stroll) and the town's people on their way somewhere (who have a day: [town-life.md](town-life.md)). It also covers what everyone else in the town sees.

## On your screen (ExploreView.Company.cs)

- **Stopping.** The nearest free townsperson within `NOTICE` (1 tile) stops and turns to you. "Free" means not sent off lately (`aloof`), not out of sight, and not in another player's company. They stay stopped while you stay within `NOTICE_KEEP` (1.8 tiles), so stepping back doesn't let them go.
- **Patience.** Left standing for `PATIENCE` (30 s) without being asked along, they turn away and get on with their day. They won't stop for you again for `IMPATIENT` (20 s).
- **Following.** Asked along, they wave, then walk the way you walked (as before). You keep one follower at a time. Asking someone new along sends the last one off.
- **Letting go.** Walking off from someone stopped, sending a follower off, or a follower being taken by someone else lets them go. A wanderer strolls on from where they are. One of the town's people walks back to their day (below).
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

## Everyone else's screen

The player's game walks its company. Everyone else sees them through the town's usual stream:

1. **The game** sends `company` (`{ c }`, [Explore/Company.cs](../unity/Assets/Porchlight/Runtime/Shared/Explore/Company.cs)) every 100 ms while it has anyone, and once more with `""` when it has nobody. The string is `record,mode,x,z,heading;…`. A record is the person's place in the town's townsfolk (WorldSync's order: wanderers, then the life's person slots, then drivers put out of cars). The modes are 1 stopped, 2 following and 3 aboard (following you in a car, out of sight). Positions are in the room's tiles, to a hundredth.
2. **The room** ([company.ts](../server/src/multiplayer/company.ts)) checks it like a move. At most 4 entries. Each one is in the town and within `COMPANY_REACH` (8 tiles) of the player. Someone aboard is put at the player. A *new* claim has to be within `COMPANY_CLAIM_REACH` (3 tiles) of where the town's latest records have that person, so you only stop someone you're by. The first player to claim someone keeps them. The result goes on the player as `Player.company`, which everyone near sees. If a player says nothing for `COMPANY_STALE_MS` (3 s), the room lets their company go.
3. **The server's town** gets every room's company for the town ten times a second (sim `IN 5 COMPANY`, [sim/README.md](../sim/README.md)). `HeldPeople` holds each person where their player says. A wanderer stops strolling. One of the town's people is held in the life too. The records sent to every game carry those positions. Dropped from the list, a person is let go from their last position. A town's life that starts again holds them again on the next tick.
4. **Other games** draw them from the server's records as usual. They leave alone anyone in another player's company: those people can't be stopped, and the tag says whose they are. If your game finds someone it has is in another player's company, it lets them go.

**Where a player hosts** (no sim worker, or an older game in the room), the host's game does step 3 for everyone else's company. It reads each `Player.company`, eases each person there, and holds them in its own town's life. The world it sends carries them. When it stops hosting, it lets them go.

## Checks

- `dotnet run --project "unity/Tools~/Checks" -c Release -- company` covers the wire string. On each starter town at the morning rush it also checks: people held for an hour and a half stand still with their trip waiting; asked along, they're wherever they're said to be; let go, they set off from there and finish the trip they were on. Someone held at a bus stop walks back to it. `HeldPeople` over the game's Traffic keeps a walker where a player says, then lets them walk on.
- `server/test/company.test.ts` tests the room's checks.
- `room.test.ts` checks that a player's company is on them for everyone, and that the first to stop someone keeps them.
- `sim-room.test.ts` runs the real worker. One player leads a wanderer a tile and a half. Another player's stream shows them stopped, following, and held. Let go, they stroll on from where they were left.

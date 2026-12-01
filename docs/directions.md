# Directions in town

The game's directions to somewhere in a town — guiding you to a door, finding
another player, the last stretch of a trip, and chasing cars — come from
`Shared/Explore/StreetRoute.cs` (`StreetRoute.Between`), read out as steps by
`Directions.ForDrive`.

## The way a local would give it

The plain shortest way over a grid of streets zigzags: a dozen ways are about
equally short, and the shortest is often a staircase, one block over, one
block down. Directions read like that are hard to follow. So the search
prefers the main roads and going straight on, and gives up only a little
distance for it.

It is Dijkstra over **(road, the end you've driven to)** states rather than
over junctions, so each turn at a junction can be costed by how sharp it is:

| Cost | Value | Effect |
|---|---|---|
| A tile on a local street | 1 | |
| A tile on a collector (`RoadClass.Collector`) | 0.85 | The streets that gather a neighbourhood are preferred to the ones through it. |
| A tile on an arterial (`RoadClass.Arterial`) | 0.7 | The main roads through town are preferred most. |
| A turn | `TURN_COST` (10 tiles) × (1 − cos θ) / 2 | Straight on is free, a right angle costs 5 tiles (20 m), a U-turn 10. |

Turning round is allowed only at a dead end. Joining the street you start on
and the street you end on costs no turn: you're on foot or just setting off.
`StreetRoute.Between(…, shortest: true)` gives the plain shortest way, for
comparison.

The sidewalk planner for auto walk (`Explore/Walking.cs`) already costs turns
the same way. Auto drive's own wander (`AutoDrive.Plan` in
`Explore/Driving.cs`) is still the plain shortest way to a random far junction.

## Checked

`dotnet run --project "unity/Tools~/Checks" -- routes [server/towns] [pairs]`
routes 300 random pairs in each starter town both ways, and checks that the
directions take no more turns and use the main roads no less than the shortest
way does. It also checks that they go at most 12% further on average, and no
single route more than 60% further. As built:

| Town | Turns (shortest way) | On main roads (shortest way) | Further on average | Worst |
|---|---|---|---|---|
| Ember Crossing | 3.5 (5.5) | 67% (45%) | 2.7% | 29% |
| Juniper Falls | 2.4 (3.1) | 70% (65%) | 1.4% | 14% |
| Lanternport | 3.1 (4.0) | 82% (76%) | 1.1% | 16% |
| Porchlight | 3.1 (5.2) | 67% (44%) | 1.9% | 23% |

`Checks chase` and `Checks county` use the same search and still pass. A route
is planned in under 5 ms.

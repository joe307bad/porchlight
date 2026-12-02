# title: All aboard
# summary: The County Loop runs round the inside of the county, past a station at every town, two trains on it, one each way. Walk out to this town's station, get on, ride to any other stop and get off. Until you have, the doors won't open for you.
# unlocks: train
# least: 30
# travels: yes

// Everything this mission is lives in this file: the way to the station, the
// doors opening for you, a ride to another stop and what it earns. The
// railway itself (its line round the county, its stations and the two trains'
// timetable) is the game's, laid out from the county (docs/trains.md); this
// story only says when its doors are open to you. `# travels: yes`: it takes
// you out of town, so the county goes on round you while it's played.
EXTERNAL objective(text)
EXTERNAL hint(when, role, text)
EXTERNAL clear_hints()
EXTERNAL guide(role, to, label)
EXTERNAL guide_station(label)
EXTERNAL train_doors(open)
EXTERNAL train_name()
EXTERNAL unlock(what)

VAR station = ""
VAR train = ""

~ station = guide_station("")
Have you seen the trains? The County Loop runs right round the county, just outside every town.
Two of them go round it all day, the Sunrise one way and the Evening Star the other, and they're quicker than any car to the far side of the map.
The doors only open for regulars. Ride it once and you're one.
~ train_doors(true)
-> to_the_station

=== to_the_station ===
~ objective("Walk to {station}")
~ clear_hints()
~ hint("always", "", "Out through the gate and along the road: the station's beside it. Over the crossing to the platform.")
+ [@boarded] -> aboard

=== aboard ===
~ train = train_name()
~ guide("", "", "")
~ objective("Ride to another stop")
~ clear_hints()
~ hint("always", "", "Walk about if you like. The doors open at every stop: out through one at any of them to get off.")
You're aboard the {train}. Mind the doors.
+ [@alighted] -> off

=== off ===
~ objective("")
~ clear_hints()
~ unlock("train")
That's the County Loop. The doors open for you now, at every station, whenever a train's in.
-> END

// Stand-ins so the story plays in Inky (the game has the real ones).
=== function objective(text) ===
~ return
=== function hint(when, role, text) ===
~ return
=== function clear_hints() ===
~ return
=== function guide(role, to, label) ===
~ return
=== function guide_station(label) ===
~ return "Porchlight station"
=== function train_doors(open) ===
~ return
=== function train_name() ===
~ return "Sunrise"
=== function unlock(what) ===
~ return

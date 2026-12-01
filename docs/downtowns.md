# Downtowns: bigger centres, apartment buildings, one household a home

**Status: phases 0–4 built** (PR #36). Phase 5, raising workers towards a
real town's, is still to come.

Every town in the game was overcrowded. Its households were a normal size, but
each house held three or four of them. This doesn't make the towns emptier.
It moves the people into a bigger, taller downtown of apartment buildings, so
a home holds one household, the centre looks like a city, and players can
live in flats.

§1 is the town as it was; §2 the targets; §3 and §4 what was built; §7 how it
came out.

## 1. Where things stood

### The overcrowding

`TownLife.CROWD = 3` (`Life/People.cs`) fills every building with three times
zoning's 2.5 people a home. It fills household by household
(`Life/Population.cs`), from a Census mix that averages about 2.3 people. So
households come out the right size, but each home holds about three and a
half of them. The starter towns, as the generator makes them today (the keys
in `server/towns/`):

| Town | Homes | Households | Residents | People a household | Households a home | People a home | A single-family house (avg / max) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| Porchlight | 1,879 | 6,826 | 15,567 | 2.28 | 3.63 | 8.28 | 8.5 / 12 |
| Ember Crossing | 1,899 | 6,615 | 15,033 | 2.27 | 3.48 | 7.92 | 8.4 / 12 |
| Lanternport | 437 | 1,515 | 3,509 | 2.32 | 3.47 | 8.03 | 8.5 / 12 |
| Juniper Falls | 130 | 474 | 1,060 | 2.24 | 3.65 | 8.15 | 8.5 / 11 |

CROWD was added so the streets looked lived in without heavier rush hours
(the extra people are all at home in the day; see
[town-life.md](town-life.md)). It works, but the homes it fills are
impossible ones.

### Where people live

The homes are mostly in the suburbs, because the centre is offices.
Zoning's `Balance` (`Explore/Zoning.cs`) turns towers into flats only until
the town reaches 1.2 jobs a home, and then it stops. So the number of homes,
and therefore the size of the town, is capped by its office space. Porchlight
by transect zone:

| Zone | Buildings with homes | Homes | Residents | Share | Floors (avg / max) | Footprint (avg tiles) |
| --- | ---: | ---: | ---: | ---: | --- | ---: |
| T4, houses (one home) | 1,314 | 1,314 | 11,130 | 72% | 1.5 / 5 | 6 |
| T4, flats | 57 | 191 | 1,479 | 9% | 2.8 / 6 | 11 |
| T5, houses | 92 | 92 | 783 | 5% | 1.7 / 5 | 6 |
| T5, flats | 48 | 264 | 2,023 | 13% | 5.0 / 7 | 8 |
| T6, houses | 18 | 18 | 152 | 1% | 1.8 / 2 | 6 |
| T5 + T6 offices | 64 | (1,770 jobs) | | | 8.2 / 13 | |

There are three things to notice:

- **The downtown is small.** Every starter town uses the default
  `downtown = 0.3`. On Porchlight's 128-tile radius that's a T5 circle 38
  tiles across the radius, about 300 m wide, with T6 half of that.
- **Buildings are small.** Footprints average 6–14 tiles (100–220 m²), because
  lots are cut narrower towards the middle (`TownPlan.Rules`'s `lotScale`) and
  `maxBuildingSize` is 7.
- **Only offices grow tall.** `Layout` raises `HouseStyle.Office` towards
  `towerFloors`. Homes keep the floors the generator gave the building, so no
  flat block is over 7 floors, even where towers reach 13.

## 2. What we want

- **About the same number of people,** concentrated: Porchlight and Ember
  Crossing stay at about 15,000 each.
- **One household a home.** A house holds one household of about 2.6 people.
  A flat holds about 1.9, since flats skew towards people living alone and
  couples. (These are approximate US figures by building type; check them
  against ACS table B25033, population by units in structure, before tuning.)
- **Most residents downtown.** At least half of a big town's residents live
  in T5/T6 apartment buildings.
- **A skyline that's mostly homes:** apartment towers in the core, mid-rise
  blocks round it, offices among them, and shops along the street.
- **Rush hour no heavier than today** in the first version. Tripling workers
  and jobs has already been tried, and Porchlight and Ember Crossing wedged
  ([town-life.md](town-life.md)).

### The arithmetic, for Porchlight

- Houses: about 1,420 single-home buildings × 2.6 people ≈ 3,700 people.
- That leaves about 11,800 people for flats, at 1.9 each ≈ 6,200 flats.
  There are about 450 today.
- Floor space: 6,200 flats × 100 m² (zoning's `FLAT_M2`, gross) ≈ 620,000 m²,
  plus today's ~65,000 m² of offices.
- Land: with `downtown = 0.45`, the T5 circle is 58 tiles in radius, about
  10,500 tiles or 170,000 m². At half of that built on, that's about
  85,000 m² of footprint, so an average of about 8 floors. That works out as
  12–20 floors in the T6 core and 5–8 in T5.

So it fits, but only if the downtown is wider, the buildings are bigger, and
apartment buildings are as tall as office towers.

## 3. What was built

The plan was drafted in phases; they went in together, and where the build
departed from the draft it says so.

### Phase 0: measure it

- **The `households` check** (`Checks households [towns]`,
  `Tools~/Checks/HouseholdsCheck.cs`) prints each town's people a household,
  households a home, people a house and a flat, the share downtown, and
  buildings by zone (floors, footprints, offices). It fails a town whose homes
  hold more than one household, whose households average outside 2.0–2.6, or,
  for the big three, whose population has moved more than a tenth from what
  it was (`BEFORE`) or whose residents aren't at least half downtown.
- **Manage** shows people a home (`landUse().peoplePerHome`) and balances
  against the new jobs a home.

### Phase 1: a bigger downtown with bigger lots

- **Wider, taller centres,** by the starter towns' keys (`server/towns/`,
  `County/CountyMap.cs`): Porchlight `downtown=0.5`, Ember Crossing 0.55,
  Lanternport 0.7, and `towerFloors` 30, 30 and 20. `towerFloors`' slider
  now goes to 40. Juniper Falls is unchanged.
- **Bigger lots and buildings in T5/T6.** Instead of the draft's perimeter
  blocks, each transect rule gets a floor for its lots and a ceiling for its
  buildings (`TownPlan.TransectRule.lotLeast`, `buildingSide`): T6 64 tiles
  and 10 a side, T5 40 and 8. `Lots` cuts no lot in the centre smaller than
  that, and `Buildings` lets a building fill it. Outside T5 lots still get
  smaller towards the middle; inside they get bigger (the `plan` check holds
  both).
- **The street grid stays.** Only lots and buildings change.

### Phase 2: apartment buildings

- **`HouseStyle.Apartment`** (`Explore/Layout.cs`): a House-style building in
  T5/T6 with at least `APARTMENT_TILES` (12) tiles, and any tower zoning
  makes residential (`Layout.Flats`, after zoning). Zoning starts it as
  residential.
- **Heights** (`TownPlan.TowerFloors`, used by offices and apartments alike):
  the building's own floors plus two, plus up to `towerFloors − 5` more by
  how near the middle it is (`TownPlan.FromCentre`: 0 at the centre, 1 at
  T5's edge; a second centre counts as at least halfway out), varied by a
  hash so the skyline isn't a cone.
- **The look** (Unity, `Rendering/`): an apartment of nine floors or more is
  drawn from the tower models, a lower one from the taller brick blocks
  (`Catalog.KindModels`), with its own floor colour and no shop sign.
  `Skyline.AddBalconies` puts a balcony on each bay of a brick block's
  front, on every floor above the ground: one box each, in one mesh for the
  town, set against the model's own street face (a stretched model needn't
  fill its lot), so homes read apart from offices without much to draw. Tower
  models get none: their setbacks left them floating.
- **Planes** cruise at 42 tiles (`Driving.CRUISE_HEIGHT`, was 20), over the
  tallest tower `towerFloors` allows (40 floors, about 38 tiles), and the
  server allows 48 (`movement.ts` `MAX_HEIGHT`, was 24). A plane rides up
  over a roof it meets, so over a 30-floor tower it passed 24 and the server
  kicked it for being out of bounds. Mixed-use towers and lobby
  doors are left for later.

### Phase 3: zoning counts the flats

- **Apartments are filled at `FLAT_M2`** like any residential floor space.
- **Jobs balance against the workers who go out** rather than all of them:
  `Zoning.WORKERS_A_HOME = JOBS_PER_HOME = 1.2 ÷ 3.6`, about a third of a job
  a home, so the centre isn't all turned to offices and rush hour stays the
  rush the roads were laid out for (see phase 4). The 0.75–1.5 band is scaled
  the same way. Only big towns are held to it: a village has no towers to
  turn, and its school and shops take more workers than its houses send out.
- **Parks** are 2.5 acres a thousand people (`Land.PARK_ACRES`; it was 4),
  at 2.3 people a home. At 4, counted against the real population, parks
  took half the houses in the big towns.
- **Shops** (`Retail.Households`) count the centre's flats as they'll be
  drawn (`CENTRE_FLATS`), so corner shops and supermarkets follow the people.

### Phase 4: one household a home

- **`CROWD` is gone.** `MakePeople` draws one household for each home.
- **The mix depends on the building** (`Life/Population.cs`): a house's
  (`HOUSE_MIX`, about 2.7 people) leans to families, a flat's (`FLAT_MIX`,
  about 2.0) to people alone and couples; together near the Census's 2.3. The
  `population` check holds each town to what its own split of houses and
  flats should give (`TownLife.MixOf`).
- **Workers are held at today's numbers:** `WORKERS_A_HOME` a home, the same
  count as before over a home that held 3.6 households. The rest work from
  home or have no job to go to.
- **Cars:** at most two a house and 0.6 a flat on average (`CARS_A_HOME`,
  `CARS_A_FLAT`), which keeps the town's cars near what they were. Car parks
  for the centre are left for phase 5.
- **Walkers drawn at once** go from 7% of the town to 10%
  (`TownLife.PersonSlotsFor`): with most people in the centre, more of them
  are on its pavements at once.
- **A car crawling over a kink in its lane** no longer swings round on the
  spot (`Traffic.Pose`'s `SWING`, 2 rad/s at most): the taller centre's
  traffic found it.

### Phase 5: let the centre work (still to do)

This is where workers rise towards a realistic number, in steps. Each step is
judged by the traffic checks (congestion at the town's worst junctions at
08:00 and 17:00). The levers, roughly in order:

- **Walk to work.** Downtown residents working downtown walk, because the
  gravity model already places jobs near homes.
- **Buses.** More frequent buses on the arterials into the centre.
- **Working from home.** About an eighth of US workers worked from home in
  2023, per the ACS.
- **Car parks** for the centre's flats, off the kerb.
- **The train** ([trains.md](trains.md), PR #35) for those working in another
  town.

The aim is the plan's real ~1.2 workers a household, without wedging Porchlight
or Ember Crossing. If a step wedges, it waits for the next lever.

## 4. Players

- **Players live in flats.** A player's home is a building tile and a flat
  number: 0 for a house, 1 up for a block's flats. A block has a flat for
  each of zoning's homes (the `zoning` check holds them equal).
- **The server** (`server/src/multiplayer/`): `homes` gains a `flat` column,
  unique with the town and tile (migration `0008_flats`). A town revision's
  house list is `[x, y]` for a house and `[x, y, flats]` for a block
  (`HouseEntry`), written by the Checks' `towns` mode and the sim's `houses`
  op from `Homes.Listed`. `PUT /mp/characters/:id/home` takes `{x, y, flat}`;
  a flat that isn't there is refused ("There's no such flat there."), and so
  is one someone else lives in.
- **Rehousing.** When a town's houses change, everyone whose home is still
  there stays; the rest move to the nearest free home, house or flat (ties
  north, then west, then the lowest flat), with a notice naming the flat.
  The starter towns' layouts changed with this, so their players were
  rehoused this way.
- **The game** (`UI/FrontDoor.cs` `HousePicker`): free houses show green and
  blocks with a flat free blue. Choosing a block takes its lowest free flat,
  or your own if it has room; its status says how many of its flats are
  free. A character lives in "flat N", directions go to the block's door, and
  a town that has lost your flat asks you to choose another home.
- **Interiors.** A flat uses its building's door and rooms for now; its own
  interior and a lift come with the home-building research (PR #7).

## 5. Risks

- **Rush hour.** This is the biggest risk, and it's why phase 4 holds workers
  at today's numbers and phase 5 raises them in measured steps. Cars are
  capped near today's, but a busier centre still makes Ember Crossing's
  trips slower (see §7).
- **Drawing cost.** A skyline of 20–30-floor towers is more geometry in
  WebGL. The towers are the same stock models stretched taller, and the
  balconies one mesh; walkers drawn rise to 10% of the town.
- **Box size.** The sim's cost follows people, not floors, so it shouldn't
  grow: the number of people stays about the same. The 2 GB box is
  re-measured after phase 4 all the same.
- **The second centre.** Big towns' second centres are T5 at most. They get
  mid-rise apartments too, and their towers stay half as tall.

## 6. Decisions

- **Population:** held. Porchlight, Ember Crossing and Lanternport stay
  within a tenth of what they had (the `households` check holds them to it).
  Juniper Falls, a village of houses, shrinks to a household a house.
- **Height:** as many floors as the centre needs to house the town: 30 in
  Porchlight's and Ember Crossing's cores, 20 in Lanternport's.
- **Player flats:** in the first version, and in every town.

## 7. How it came out

The starter towns, from the `households` check:

| Town | Homes | Residents (before) | People a household | Households a home | People a house / flat | Downtown (T5/T6) |
| --- | ---: | ---: | ---: | ---: | --- | ---: |
| Porchlight | 7,240 | 14,894 (15,567) | 2.06 | 1.00 | 2.7 / 2.0 | 87% |
| Ember Crossing | 7,338 | 14,932 (15,033) | 2.03 | 1.00 | 2.7 / 2.0 | 91% |
| Lanternport | 1,734 | 3,520 (3,509) | 2.03 | 1.00 | 3.1 / 2.0 | 94% |
| Juniper Falls | 145 | 318 (1,060) | 2.19 | 1.00 | 2.6 / 1.8 | 19% |

Porchlight by zone:

| Zone | Buildings | Homes | Residents | Share | Floors (avg / max) | Footprint (avg tiles) |
| --- | ---: | ---: | ---: | ---: | --- | ---: |
| T4, houses | 561 | 561 | 1,495 | 10% | 1.5 / 3 | 7 |
| T4, flats | 33 | 221 | 425 | 3% | 3.3 / 5 | 14 |
| T5, houses | 40 | 40 | 109 | 1% | 1.6 / 3 | 7 |
| T5, flats | 206 | 4,478 | 8,976 | 60% | 7.6 / 16 | 18 |
| T6, flats | 26 | 1,940 | 3,889 | 26% | 15.6 / 22 | 30 |
| T6, offices | 6 | (1,950 jobs) | | | 19.5 / 26 | |

Households average a little over 2, under the national 2.3, because nine in
ten live in flats, as in a real city centre. The suburbs are smaller: the
wider downtown took in what was T4.

Traffic (`traffic-day`): Ember Crossing has 5,545 cars (4,831 before). Its
centre is busier, though: at the peak 687 cars are on the road (405 before),
and a drive takes 14.4 minutes on average (9.9). More of its people walk,
and they wait longer at crossings, so its walkers peak at 9% of the town (6%
before). Porchlight peaks at 540 cars and 7% walking. Both pass, and phase 5
is where the centre's traffic gets its own levers.

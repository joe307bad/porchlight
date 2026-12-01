# Downtowns: bigger centres, apartment buildings, one household a home

**Status: a plan.** Nothing here is built yet.

Every town in the game is overcrowded. Its households are a normal size, but
each house holds three or four of them. The plan below doesn't make the towns
emptier. It moves the people into a bigger, taller downtown of apartment
buildings, so a house holds one household and the centre looks like a city.

## 1. Where things stand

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

## 3. The plan

Each phase is one PR, judged by a Checks mode before it merges.

### Phase 0: measure it

- **A `households` check** (`Checks households [towns]`), from the report
  behind the tables above. For each town it prints:
  - people a household;
  - households a home;
  - people a home, for houses and for flats;
  - the share of residents in each transect zone;
  - floors and footprints by zone.

  It fails a town that's outside the targets in §2. It fails today, by design,
  and each phase moves it towards passing.
- **Manage's town panel** shows people a home and the share of residents
  downtown, beside its homes and jobs.

### Phase 1: a bigger downtown with bigger lots (generator)

- **Wider centres.** The big starter towns' keys get `downtown=0.45`
  (Lanternport 0.4; Juniper Falls stays a village). `TownPlan.Zone` already
  makes the inner half of that T6, so the core grows with it.
- **Bigger lots in T5/T6.** Today `lotScale` gets smaller towards the middle
  (0.7 in T5, 0.45 in T6), which suits rowhouses but not apartment blocks. In
  T5/T6 we'd cut perimeter blocks instead: buildings round the edge of a block
  with a courtyard in the middle, cut into a few deep lots (about a quarter of
  a core block each, so about 8 × 10 tiles). `maxBuildingSize` gets a
  per-zone figure, so a T6 building can fill its lot.
- **The street grid stays.** Blocks, streets and the ring road don't move. Only
  lots and buildings inside T5/T6 change, so road maps, the street editor's
  skeletons and the traffic network are untouched outside the centre.

### Phase 2: apartment buildings (layout and art)

- **A new `HouseStyle.Apartment`.** It's for a residential building in T5/T6
  with more than one home.
- **Heights.** Apartments rise towards `towerFloors` by the same skyline rule
  as offices, from the centre outwards: 5–8 floors in T5 and up to
  `towerFloors` in T6. `towerFloors`'s slider goes from 16 to 24, and
  Porchlight and Ember Crossing take 20.
- **Mixed-use towers.** In the T6 core some towers have shops on the ground
  floor, offices on a few floors, and flats above. Zoning already has the
  per-floor arithmetic for mixed use.
- **The look.** The Unity side needs its own apartment block: balconies, a
  repeated window rhythm, and a lobby door on the street, so homes can be told
  apart from offices at a glance. The detail drops off with distance, because
  WebGL has to draw a much taller skyline.

### Phase 3: zoning counts the flats (zoning)

- **Apartments are filled at `FLAT_M2`,** as residential and mixed-use upper
  floors are today.
- **Balance jobs against workers, not homes.** With six times the flats,
  balancing to 1.2 jobs a home would turn the whole centre into offices.
  Zoning balances the town's jobs to its workers instead (next phase). Towers
  become flats or offices to fit that, using the same bid-rent order
  (furthest from the middle become homes first).

### Phase 4: one household a home (town life)

- **Retire `CROWD`.** Each home gets one household.
- **The mix depends on the building.** A house draws from a mix weighted
  towards families. A flat draws from one weighted towards people alone,
  couples and sharers. The town's overall mix stays near the Census figures,
  and the `population` check keeps holding it to about 2.3 people and 29%
  alone.
- **Workers stay at today's numbers at first.** Each building's workers are
  set from a town-wide total equal to today's plan (1.2 × today's homes), not
  1.2 × its new homes. That shares the same rush hour over more people, so
  roads and junctions see what they see now. Raising workers comes in
  phase 5, once there's capacity to carry them.
- **Cars.** A flat gets at most one car (`CARS_A_HOME` per building type), and
  downtown residents park in car parks rather than at the kerb. In the
  centre, walking and the bus are more likely than driving: commutes there are
  short, and the existing 240 m walking threshold and buses already cover
  them.

### Phase 5: let the centre work (traffic)

This is where workers rise towards a realistic number, in steps. Each step is
judged by the traffic checks (congestion at the town's worst junctions at
08:00 and 17:00). The levers, roughly in order:

- **Walk to work.** Downtown residents working downtown walk, because the
  gravity model already places jobs near homes. A bigger, denser centre makes
  that common rather than rare.
- **Buses.** More frequent buses on the arterials into the centre.
- **Working from home.** About an eighth of US workers worked from home in
  2023, per the ACS, so a share of each building's workers don't commute at
  all.
- **The train** ([trains.md](trains.md), PR #35) for those working in another
  town.

The aim is the plan's real ~1.2 workers a household, without wedging Porchlight
or Ember Crossing. If a step wedges, it waits for the next lever.

## 4. Players and live towns

- **Players keep their houses.** Players only live in houses, and they still
  only live in houses. A house's tile keeps its home wherever the generator
  still builds a house there. Phase 1 changes lots only in T5/T6, where
  Porchlight has 110 houses.
- **Rehousing.** Phase 1 changes the starter towns' generation, so it bumps
  their `layout`. The server already rehouses everyone whose house is gone to
  the nearest free one, with a notice (`moveHouseholds`). Edited towns follow
  the generator the same way.
- **Players' own towns** keep their keys. They change only where the
  generator does, which is the bigger lots and apartment buildings inside
  their downtown. The new `downtown` and `towerFloors` defaults apply to new
  towns.
- **Flats for players** are left for later, with the home-building research
  in PR #7. A flat would need its own interior and a lift, and players' homes
  are keyed by a building tile, which a flat shares with dozens of others.

## 5. Risks

- **Rush hour.** This is the biggest risk, and it's why phase 4 holds workers
  at today's numbers and phase 5 raises them in measured steps.
- **Drawing cost.** A skyline of 15–20-floor towers is far more geometry in
  WebGL. The apartment block needs levels of detail from the start.
- **Box size.** The sim's cost follows people, not floors, so it shouldn't
  grow: the number of people stays about the same. The 2 GB box is
  re-measured after phase 4 all the same.
- **The second centre.** Big towns' second centres are T5 at most. They get
  mid-rise apartments too, and their towers stay half as tall.

## 6. Open questions

- **Population:** hold Porchlight at about 15,000, or let the bigger downtown
  take it to 20,000 or more?
- **Height:** is 20 floors right for Porchlight's core, or should it go
  higher?
- **Player flats:** do players get to live in flats in the first version, or
  later?

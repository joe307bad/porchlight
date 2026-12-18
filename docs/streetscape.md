# The streetscape: our models in Kenney's style, and what dresses a street

The towns are built from Kenney's kits: the suburban, commercial and industrial
buildings, the cars, the people and the nature props. The pieces we made
ourselves used to look different from the kits. The traffic signals, stop
signs, street lights, park benches and playgrounds were thin and detailed, and
the fountain, sheds and street-sign posts were plain Unity primitives. This
work redoes all of those in the kits' style. It also adds a layer of
"dressing" that makes a walk down a street worth taking: fenced and hedged
front yards, paths and mailboxes, shrubs, hydrants, lit shop signs, rooftop
billboards, flags, steeples, turrets, cupolas, ponds, and a bigger fountain.

## The style

Kenney's models are chunky: big bevelled boxes, few sides to anything round,
flat shading, and a small palette of slates, creams, oranges, a green, a blue
and a yellow. `unity/Tools~/streets/kenney.py` holds that palette (sampled from
the kits' colour maps) and the shape helpers every one of our scripts now uses:

| Helper | What it makes |
|---|---|
| `chunk` | a box with chamfered edges |
| `drum` | a few-sided cylinder or tapered cone, optionally chamfered |
| `spire` | a pointed roof on any number of sides |
| `slab_roof` | a gable roof with thickness and overhang |
| `wedge`, `ring`, `blob`, `rod` | wedges, rims, low-poly lumps (bushes, water), thin bars |

Each script builds its models in metres, Blender z-up, front towards -y (which
glTFast turns into Unity +z) and exports a GLB with a `.meta` beside it:

| Script | Models |
|---|---|
| `streets/signals.py` | traffic signal, stop sign, street light (the anchor points `Signage.cs` and the lamps use are unchanged) |
| `park/park.py` | bench, bin, picnic table, swings, see-saw, slide, climbing frame (the animated node names and pivots are unchanged) |
| `streets/furniture.py` | hydrant, three mailboxes, picket fence, iron railing, brick and sandstone walls, hedge, flowering hedge, flower box, flagpole, sign bracket, billboard, rooftop air conditioner, fountain, pond |
| `streets/architecture.py` | turret shaft and cap, steeple shaft and belfry-with-spire, cupola, two sheds |

Run any of them with `blender -b -P unity/Tools~/streets/<script>.py`.
`furniture.py` also takes model names after `--` to build only those.

### Kit-textured add-ons

The turrets, steeples, cupolas and sheds have to match the building they're
on, and buildings are recoloured by kit variation (a house's roof might be
blue, peach or charcoal, and its walls tan, brick or slate). So these models
aren't flat-coloured. Like Kenney's own, they are UV-mapped onto swatches of
their kit's colour map and point at the kit's external
`Textures/colormap.png`. Each one is saved beside the kit's models as
`<kit>/pl-*.glb`.

`kenney.KIT_SWATCHES` names the swatches: ROOF, WALL and ACCENT, which change
with the variation, and GLASS, the kit's window blue. The library
(`Editor/Library.cs`) then treats a `pl-` model like any other model in that
kit:

- `Materials.ForModel` recolours it by variation.
- `SplitWindows` cuts out its glass so the windows glow at night.

It is not given a ground floor (`Buildings.Open`), since it has no rooms.

## Roofs: `RoofHeights.cs`

To stand things on a roof, we need to know how high the roof is at each point.
Reading meshes back at runtime is slow on the web, and impossible for
static-batched ones. Instead, `unity/Tools~/streets/roofs.py` imports each
Kenney building, casts a ray down on a 9×9 grid over its footprint, and writes
`Rendering/RoofHeights.cs`, holding each cell's height as a percentage of the
model's height.

- `At(model, u, v, reach)` gives the height at (u, v), where u runs across the
  model and v runs front to back.
- `FlatAt(model, u, v, reach)` says whether every cell within `reach` is about
  the same height: a flat roof you can stand something on.

Run `roofs.py` again after changing a building model.

## What dresses a town

All of the dressing is built at the end of `TownWorld.Build`, after the street
signs (the build step is called "dressing").

**Determinism.** It never draws from the town's own random stream
(`{seed}::iso`). A building's choices come from `Layout.Hash` of its building
id, and the few small random ones (where a shrub goes, how a lily turns) come
from a stream of their own, `{seed}::dress`. So every tree, lamp and parked car
stands exactly where it did before. The only change to the earlier steps is
that the parks' ponds are planned before the trees (`PlanPonds`, no random
numbers). A pond's tiles go into `parkClear`, so `AddTrees` draws the same
numbers there but doesn't show what it would have planted.

**None of it is solid.** It adds nothing to `Solids`, so walking, driving and
the sim are unchanged.

### Streets and yards (`Rendering/Streetscape.cs`)

**Front yards.** For each house we walk out from its front row of tiles to the
last yard tile before a street. That yard's street-side edges, cut back clear
of the sidewalk by `Kerbs.ClearOf`, are what we edge. `Layout` never fences an
edge that borders a street, so nothing doubles up.

- **Edging.** By a hash of the house, the edge is a picket fence, a hedge, a
  flowering hedge, a brick or sandstone wall, an iron railing, a row of flower
  boxes, or nothing: an open lawn, about one house in seven. Each piece is
  stretched to its run of the edge and stood just inside the yard.
- **Gaps.** The edging is broken at each front door's path (doors come from
  the house's rooms).
- **Paths.** Kenney's stepping stones lead from the house front to the gap.
- **Mailboxes.** Most houses get one, standing in the gap beside the path.
- **Foundation planting.** About seven houses in ten get Kenney shrubs, with
  flowers here and there, along their front. These are kept off the paths and
  out of anything that isn't yard.

**Hydrants** stand on the kerb side of the sidewalks, about every 17 tiles
where the hash allows. They're kept off roads, water and buildings, and away
from the lamps and each other.

**Ponds.** A park gets one pond for about every 220 tiles of open green, each
in the middle of a five-by-five patch with no park kit, water or road, and at
least 12 tiles from the next. Each has the pond model (a stone kerb and glossy
water), Kenney lily pads, reeds round its edge, and a jet in the middle.

**Fountain.** The plaza fountain is now the fountain model: a wide basin and
three tiers, about twice the old one's size. It has a jet from its top and
water spilling over its middle bowl. It still sits on the well tile, inside
the ring of market stalls.

**Sheds.** Sheds are the two shed models (a gable shed and a gambrel barn) in
a random colour variation. They're picked, turned and coloured by their tile,
and still hang under a `sheds` object so the snow finds them. Their turn
still draws from the town's stream, as the old sheds' did.

### Buildings (`Rendering/Skyline.cs`)

Each building piece is recorded as it's placed (`Placed`: its house, model,
shell, stretch, colour variation, and where it is in a split frontage). Its
dressing hangs in a child of its shell named `dressing`, which undoes the
shell's stretch. As a result:

- the dressing hides with the shell when you go inside;
- snow settles on it with the roof (the survey finds it under the shell);
- `RoofOf`, the roof height a fire's flames start from, skips it.

| Feature | Where it goes, and how |
|---|---|
| **Steeples** | Every church gets one at a front corner. The shaft rises to just over the roof, then the belfry: pointed arches, a clock on each face, pinnacles and a spire. |
| **Turrets** | About one two-storey house in five gets a turret on a front corner, only at the outer end of a row of houses. It takes the house's colour variation, so the cap's cone matches its roof. |
| **Cupolas** | Halls (town halls, schools, fire stations, clinics) get one in the middle of their roof, at the roof's real height there. |
| **Roof kit** | Placed on the cells of a non-house roof that are flat all round. Some tall buildings get a billboard over the middle, facing the street. Workshops sometimes get one of Kenney's tanks. Up to three air conditioners go on top, never on each other. |
| **Billboards** | Most advertise one of the town's own shops in that shop's style, with a slogan under its name, framed plain, in bulbs, in neon or in wood. The rest are lit panels with one of the town's lines, e.g. "FRESH PIE DAILY". |
| **Shop signs** | Nearly every shop, and the civic buildings, has one, in the shop's own style (see [Signs](#signs)): hung from an iron bracket over the sidewalk, lit on both faces, or a fascia board flat across the front over the door. |
| **Flags** | Halls, schools and fire stations (and some clinics and supermarkets) fly one: on a pole in front when there's yard there, else on the roof. |

The billboard and sign panels are built in one `MeshBuilder` through the
town's palette, with each panel's colour as its glow. This way they light up
with the windows at night (`Materials.WindowGlow`). The text is TextMeshPro,
like the street signs.

### Signs

Each shop has an identity (`Shared/Explore/Storefronts.cs`, worked out from the town's seed and
the building, so every player's game, the server and Manage agree):

- **A trade and a name.** It sells something (bakery, café, boutique, electronics, gallery, bistro,
  and about thirty more, weighted so clothes, food and cafés are commonest). Its name is made
  from that: "Brekke's Bakery", "The Copper Café", "Hahn & Lowe", "Maple Books", "Wilma's",
  "Ortiz Hardware Works". The owner's surname comes from the townsfolk's name lists. The few words
  that fit a small sign are the name, or its telling part.
- **A window display.** Clothes, food, electronics, art, books, a restaurant's, or general wares,
  from its trade.
- **A sign style.** One of eight board shapes (rectangle, rounded, arched, notched, oval,
  swallowtail banner, shield, pill), six edges (plain, inset border, double line, drop shadow,
  scalloped, a marquee of bulbs that glow at night), a face, a board colour with an ink picked to
  read on it (3:1 contrast or better), and a mount (bracket or fascia).

**Where a sign goes** (`Shared/Explore/SignLayout.cs`, drawn by `Rendering/Skyline.cs`). Signs are laid out
against the building's real front, not its bounding box, so they sit on the wall and clear of the door
you walk in by (beta, 15 December 2026: under the old rules 607 of 2,068 front signs came down over a
door and 387 fascias floated off the wall).

- **The fronts are baked.** `Tools~/streets/facades.py` (numpy only, no Blender) reads each shop, tower and
  works model and casts rays into its front: 24 columns across, a row every 0.04 of its height up to 1.2. It
  records how far back the wall is at each point, and the front doors by the same rules as
  `Editor/Buildings.cs`. That's `Shared/Explore/Facades.cs`: one character per cell, `chr(35 + steps)` in
  90ths of the model's depth, `~` for no wall. Run it again after changing a building model, as with
  `roofs.py`. In the game, `FacadeOf` adds the room's own front doors and windows on top.
- **A fascia** sits on the widest stretch of wall at one depth, with 0.08-tile margins, up to 85% of the
  front and 2.6 tiles wide. It's 0.14 to 0.36 tiles tall and no taller than 0.45 of its width. Its bottom
  is at least 0.05 over the highest door head (and over the ground-floor windows where there's room), and
  its top no more than 0.36 over the storey line. At least 60% of it is on the wall, 0.015 in front of the
  most forward part. The words shrink to fit the board (TextMeshPro's auto-size); the board is never sized
  to the words.
- **A bracket sign** is the bracket model scaled evenly by `min(0.42, 0.3 × width / 0.86)`. Its plate's front
  is on the wall, embedded about 0.025 into it, with 60% of the plate on the wall. Its lowest point is at
  least `max(0.45, door head + 0.05)` up (a person is 0.36 tall). It's never within 0.06 of a door
  sideways, and nothing over it (an awning, a ledge) sticks out past the plate. It tries its end of the
  front, then the other end, then steps inward, lowest first.
- **On the roof:** a one-storey shop that isn't an office has its board on the roof. It's up to 85% of the
  front, 2.4 wide and 0.3 tall, 0.12 behind the front wall's top and 0.02 above the roof. Air conditioners
  and tanks keep off the cells under it.
- **If the shop's style doesn't fit** its front, the other mount is tried, then none. No front in the
  checked towns ends up without one.
- A rooftop billboard is twice its model's size (`BILLBOARD_SCALE` 0.4), no wider than the building's front.

`Checks signs server/towns` lays out every front of the four starter towns and three grown ones, each
piece with its likeliest models and both mounts. It holds every sign inside its own front and off its
door, fascias flat on the wall, bracket plates on it and high enough to walk under, and sizes in bounds.
It can't see glass, so the windows rule is only met in the game; that rule only ever gives way.

To keep a town's signs coherent, the town picks a palette family (heritage, seaside pastel or
neon) and five faces: always Inter, one script, and three more. Each trade leans towards the
faces that suit it, so a bakery leans to a script and a hardware store to a slab. A neon town
favours bulbs and double lines, and a heritage one borders and shadows. A street reads like one
place with many owners.

The faces are in `Resources/Porchlight/Fonts`. Besides the game's own Inter and Times New Normal,
there are Bebas Neue, Lobster, Pacifico, Abril Fatface, Righteous, Rye, Bungee and Alfa Slab One
(Google Fonts, SIL Open Font License, each licence beside it in `Signs/`). The game makes each
into a dynamic TextMeshPro font the first time a sign wants it (`Rendering/SignBoards.cs`). The
board, its edge and its bulbs are a fan of the lit sign mesh. `Checks storefronts` covers all of
this.

### Shop windows and floors

A shop's ground-floor room (`Interiors.FurnishRoom`, given the shop's `Storefront.display`) is dressed
for what it sells. Props facing the street stand just inside the glass, spread along the front either
side of the door. What the shop sells lines the side walls behind the window, and shelves stand behind
the counter. A restaurant also gets café tables between the window and the counter.

| Display | In the window | Inside |
| --- | --- | --- |
| Clothes | mannequins, a clothes rack | racks, mannequins |
| Food | a cake under glass, a bread shelf, produce crates | bread, crates, a goods shelf |
| Electronics | a wall of screens, a gadget table | gadget tables, screens |
| Art | easels, a sculpture on a plinth | plinths, easels |
| Books | book tables | a book table; bookcases behind the counter |
| Restaurant | an A-frame menu board, a café table | café tables |
| General | a goods shelf, produce crates | goods shelves |

The 13 models (`Models/furniture/display*.glb`) come from `unity/Tools~/storefronts/displays.py`. Run it with
`blender --background --python unity/Tools~/storefronts/displays.py` to make them again. They are sized
like the furniture kit's pieces, face +z, and use flat colours with no textures. A shop with no display
(a supermarket, a petrol station) is furnished as before. `Checks displays` furnishes shop rooms of every
size and facing for every display, using each model's real size read from its `.glb`. It checks that the
window is dressed and faces the street, that the goods stand inside, that a restaurant has its tables,
and that nothing overlaps or leaves the room.

### Flags (`Rendering/Flags.cs`)

A flag is a 10×6 grid of quads on both faces, painted through the palette in
one of six made-up designs: bands, a cross, a diagonal, a striped one with a
canton, and a porchlight on blue.

- **Designs.** The town hall flies the town's design (from its seed), and
  other buildings sometimes fly their own.
- **Wind.** Every flag in a town flies the same way, within a few degrees.
- **Animation.** Each frame, `ExploreView.AnimateDayNight` calls
  `Flags.Wave`. It moves the cloth's corners in a travelling wave that grows
  towards the fly end, faster and wider as the sky clouds over, and droops in
  still air.
- **Cost.** A town has at most a few dozen flags of 480 corners each, so this
  is cheap on the CPU. The meshes are tracked by `MeshBuilder.Track`, so
  they're freed with the town.

## Night: lamps and stars

- **Parked cars are dark.** A car's head- and tail-lamps glow with the dusk only while it's driven. The town's life
  marks a car in its spot (kerb, driveway, car park) as parked (`TrafficCar.parked`, set in `Traffic.Pose`). A game
  following the server's town reads it from the wire: the lowest bit of a car record's heading (`WorldSync.EncodeCars`).
  That costs a hundredth of a degree, and an older game reads no more than that. The server resends a car whose flag
  changed (`sim/src/Delta.cs`). A player's own cars light up only while they drive them; other players' parked cars
  stay dark. `Checks lamps` tests the flag against the life and over the wire in every starter town.
- **No stars by day.** The stars' level is `Numbers.Edge(0.6, 0.95, dusk)`, which is GLSL's smoothstep. Unity's
  `Mathf.SmoothStep(a, b, t)` eases *between* a and b, so `SmoothStep(0.6, 0.95, 0)` is 0.6, and that kept the stars
  out at 60% all day. The clouds' sunset tint had the same slip. `Checks sky` tests it.

## The ground's colours

`TownWorld.C` (in `Rendering/World.cs`) is a little brighter and cooler than
it was, closer to the kits' slates and creams: the grass, lawn, sand, plaza
paving, sidewalks, kerbs, asphalt and water. The roads, kerbs and sidewalks
read as the same family as the buildings and props on them.

## Adding to it

- **A new prop model:**
  1. Add a function to `furniture.py` and run it.
  2. Name the model in `Catalog` and add it to `Catalog.DRESSING`, so the
     library builds it.
  3. Place it from `Streetscape.cs` or `Skyline.cs`, drawing only from
     `Layout.Hash` or the `dress` stream.
- **A new add-on that should take a building's colours:** build it in
  `architecture.py` with `knode` and `Swatch`, and export it with
  `export_kit` as `<kit>/pl-<name>`.
- **Something to stand on roofs:** use `RoofHeights` and `OnModel`, and hang
  it with `Dress`.

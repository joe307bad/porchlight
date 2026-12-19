#if (UNITY_WEBGL && !UNITY_EDITOR) || PORCHLIGHT_NO_THREADS
// No threads: the web build, or a desktop player built to run as the web build does (Setup: PORCHLIGHT_NO_THREADS=1).
#define NO_THREADS
#endif
// The 3D town for a TownModel, built as GameObjects from its layout: tiled
// ground with sunken rivers, roads with sidewalks and kerbs, stone bridges,
// Kenney houses, shops and towers fitted to every blueprint footprint (long
// street fronts split into rows), their doors opening onto furnished rooms
// behind see-through windows, fenced yards with sheds and vegetable beds, trees,
// street lamps, street name signs, parked cars and the plaza fountain, and
// (WorldPorts) the airport and the docks, and (WorldZoo) the zoo.
// One-of-a-kind geometry is combined by static batching; the many copies of
// the same models are drawn with GPU instancing. The
// map's (x, y) is Coords.Map's (x, -z).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Model;
using UnityEngine;
using UnityEngine.Rendering;
using Grid = Porchlight.Core.Grid;
using Rect = Porchlight.Explore.Rect;

namespace Porchlight.Rendering
{
    public sealed class Lamp
    {
        public double x, y, h, phase;
        public bool faulty;
        /// <summary>The bulb, which glows at night, and the pool of light it throws on the ground.</summary>
        public Renderer bulb, pool;
    }

    public sealed class DoorState
    {
        /// <summary>The room it opens into, and the middle of its doorway.</summary>
        public int room;
        public Vec2 at;
        /// <summary>How far open, 0..1.</summary>
        public double open;
        /// <summary>What it turns on (its hinge, or a garage door's top edge): shut, about which axis, and how far (degrees) open.</summary>
        public Transform pivot;
        public Quaternion shut;
        public Vector3 axis;
        public float turn;
    }

    public struct ParkedPose
    {
        public double x, y, heading;
        public int model;
    }

    public sealed partial class TownWorld
    {
        public const double WATER_Y = -0.14;
        /// <summary>How high the streets' carriageways are: a kerb below the sidewalks and everything else (Kerbs).</summary>
        public const double ROAD_Y = -Kerbs.HEIGHT;
        /// <summary>How far over the sidewalk its kerb stone's top, its edging and its slabs' joints are drawn.</summary>
        const double PAVING_LIFT = 0.004;
        const double BED_Y = -0.45;
        const double SLAB = 1.6;
        const double LAMP_SPACING = 7;
        const double FLOOR_H = 0.95;
        public const double CAR_LENGTH = 1.05;
        /// <summary>How far doors open (degrees): just short of square, clear of the wall beside them.</summary>
        const float DOOR_SWING = 86;
        const float DOOR_LIFT = 85;
        const double LAMP_HEIGHT = 0.95;
        const double LAMP_REACH = 0.3;
        /// <summary>Tiles a metre of the street light model (4.75 m tall, reaching 1.5 m), as Signage draws the signals: LAMP_HEIGHT and LAMP_REACH.</summary>
        const float LAMP_SCALE = 0.2f;
        /// <summary>How far a lamp's post stands clear of any street's edge (the kerb's own width).</summary>
        const double LAMP_CLEAR = 0.05;
        static readonly double BUILDING_TURN = Math.PI;

        static class C
        {
            // Brighter and a touch cooler than they were, near the Kenney kits' own colours (their slates and creams),
            // so the ground sits with the buildings and props on it rather than under them (docs/streetscape.md).
            public const int grass = 0x84c661, lawn = 0x95d26b, sand = 0xf0dba0, rock = 0x9a9aa6, soil = 0x8a5f3c, paving = 0xc9c3b4;
            public const int plazaA = 0xf0e0c4, plazaB = 0xdcc8a8, bed = 0x6f8a86, bank = 0x8f7656, slab = 0x6b5238, asphalt = 0x5f6370;
            public const int kerb = 0xeceef4, joint = 0xa9a9b8, crack = 0x868a99;
            public const int sidewalk = 0xdedbd0, curb = 0xa8adc0, lane = 0xfff0c8, parking = 0x6a6e7c, driveway = 0xc4c1b8, path = 0xdcb07a, stone = 0xa7a8b4, stoneShade = 0x7f8090;
            public const int lampPost = 0x3b3f47, water = 0x58a6dc;
        }

        const int GLASS = 0x8fb8e8;

        public readonly GameObject root;
        /// <summary>
        /// What never moves and is one of a kind (ground, roads, the
        /// building shells): combined by static batching once built.
        /// </summary>
        readonly Transform still;
        /// <summary>
        /// Copies of the same models (trees, crops, fences, lamps, parked cars): drawn
        /// with GPU instancing, which shares one copy of each mesh. Static batching
        /// them would copy every one's geometry, more than a big town fits in memory.
        /// </summary>
        readonly Transform props;
        public readonly TownModel model;
        public readonly IsoLayout layout;
        public SidewalkNetwork sidewalks => layout.sidewalks;
        /// <summary>Where the carriageways lie a kerb down, and how high the ground is anywhere (Ground).</summary>
        public readonly Kerbs kerbs;
        public readonly StreetNames names;
        public List<Signpost> signs = new List<Signpost>();
        public readonly List<Box> boxes = new List<Box>();
        public readonly List<Lamp> lamps = new List<Lamp>();
        /// <summary>
        /// Windows with a television on behind them: a few of every building's, in
        /// groups that each flicker blue on their own at night.
        /// </summary>
        public readonly List<Renderer> screens = new List<Renderer>();
        public const int SCREEN_GROUPS = 6;
        /// <summary>Roughly one window in this many has the television on.</summary>
        const double SCREEN_SHARE = 1 / 14.0;
        public Vec2 fountainAt;
        public readonly List<Room> rooms = new List<Room>();
        public readonly List<RoomPlan> plans = new List<RoomPlan>();
        public readonly List<DoorState> doors = new List<DoorState>();
        public Solids solids;
        public readonly List<ParkedPose> parked = new List<ParkedPose>();

        readonly ModelLibrary library;
        readonly Palette palette;
        readonly List<GameObject> shells = new List<GameObject>();
        readonly List<Piece> pieces = new List<Piece>();
        /// <summary>The buildings' own walls at walking height, as solids.</summary>
        readonly List<Rect> groundWalls = new List<Rect>();
        readonly List<GameObject> parkedCars = new List<GameObject>();
        readonly Dictionary<int, Interior> interiors = new Dictionary<int, Interior>();

        /// <summary>
        /// In the county (CountyDrive): the countryside goes on past the map's edge, so no slab walls
        /// round it; and a road space draws only its own ground (not the tiles the next one draws).
        /// </summary>
        readonly bool inCounty;

        /// <summary>
        /// What a town's world is built from that needs no engine (its layout, street names and signposts):
        /// worked out on a worker thread where there are threads, so the main one only builds.
        /// </summary>
        public sealed class Prepared
        {
            public IsoLayout layout;
            public StreetNames names;
            public List<Signpost> signs;
            /// <summary>The parks' benches, tables, bins and playgrounds (Explore/Parks.cs); null: worked out as the world's made.</summary>
            public List<ParkPiece> parks;

            /// <summary>The same, a share at a time (for the web, which has no threads: CountyDrive), then `done` with it.</summary>
            public static IEnumerable<string> Steps(TownModel model, Action<Prepared> done)
            {
                IsoLayout layout = null;
                foreach (var part in Layout.BuildSteps(model, l => layout = l)) yield return "layout" + part;
                var names = StreetNaming.Name(model, layout.roads);
                yield return "names";
                List<Signpost> signs = null;
                foreach (var part in Signs.PlanSteps(model, layout, names, s => signs = s)) yield return "signposts" + part;
                List<ParkPiece> parks = null;
                foreach (var part in Parks.PlanSteps(model, layout, p => parks = p)) yield return "parks" + part;
                done(new Prepared { layout = layout, names = names, signs = signs, parks = parks });
            }

            public static Prepared Of(TownModel model)
            {
                var layout = Layout.Build(model);
                var names = StreetNaming.Name(model, layout.roads);
                return new Prepared { layout = layout, names = names, signs = Signs.Plan(model, layout, names), parks = Parks.Plan(model, layout) };
            }
        }

        /// <summary>
        /// `stepwise`: only begun; <see cref="Build"/> does the rest, a part at a time. `inCounty`: no slab round it.
        /// `prepared`: its layout, names and signposts already worked out (Prepared.Of), else they're worked out here.
        /// </summary>
        public TownWorld(TownModel model, ModelLibrary library, bool stepwise = false, bool inCounty = false, Prepared prepared = null)
        {
            this.model = model;
            this.library = library;
            this.inCounty = inCounty;
            palette = new Palette();
            layout = prepared?.layout ?? Layout.Build(model);
            kerbs = layout.kerbs ?? Kerbs.Of(model, layout);
            names = prepared?.names ?? StreetNaming.Name(model, layout.roads);
            plannedSigns = prepared?.signs;
            parkKit = prepared?.parks ?? Parks.Plan(model, layout);
            parkClear = Parks.KeptClear(model, parkKit);
            root = new GameObject("town");
            standing[root.transform] = this;
            still = new GameObject("still").transform;
            still.SetParent(root.transform, false);
            props = new GameObject("props").transform;
            props.SetParent(root.transform, false);
            if (!stepwise) foreach (var _ in Build()) { }
        }

        readonly List<Signpost> plannedSigns;

        /// <summary>The parks' benches, tables, bins and playgrounds (Explore/Parks.cs).</summary>
        public readonly List<ParkPiece> parkKit;
        /// <summary>The tiles no tree, bush or flower is planted in, so the parks' kit stands clear of them (Parks.KeptClear).</summary>
        readonly HashSet<int> parkClear;

        /// <summary>The towns built and not yet let go, by their roots: what's drawn in one finds the ground under it (GroundUnder).</summary>
        static readonly Dictionary<Transform, TownWorld> standing = new Dictionary<Transform, TownWorld>();

        /// <summary>How high this town's ground is at a map point: a kerb down on a carriageway, 0 everywhere else, easing over the kerb.</summary>
        public double Ground(double x, double y) => kerbs.Ground(x, y);

        /// <summary>
        /// How high the ground is at a map point for something drawn under `parent` (in its terms): its town's ground
        /// if `parent` is a town's root or anything under it, else 0 (a portrait, the county's own ground).
        /// </summary>
        public static double GroundUnder(Transform parent, double x, double y)
        {
            for (var t = parent; t != null; t = t.parent)
                if (standing.TryGetValue(t, out var town)) return town.Ground(x, y);
            return 0;
        }

        /// <summary>How long a step of rooms' interiors may run before it stops for the frame.</summary>
        const int ROOMS_MS = 6;
        readonly System.Diagnostics.Stopwatch roomsSince = new System.Diagnostics.Stopwatch();

        /// <summary>Rooms furnished, doors hung and signposts put up between one part and the next: each part a few milliseconds.</summary>
        const int HOUSES_A_PART = 250, ROOMS_A_PART = 16, DOORS_A_PART = 64, SIGNS_A_PART = 12, BATCH_A_PART = 120, BATCH_CORNERS = 24000;
        /// <summary>Rows of tiles planted, sidewalks lit, meshes surveyed for the weather and walls kept clear of doorways, between one part and the next.</summary>
        const int TREE_ROWS_A_PART = 24, LAMP_PATHS_A_PART = 40, SURVEY_A_PART = 400, WALLS_A_PART = 300;

        /// <summary>
        /// A part's name ends in this while it waits on a worker thread: nothing to do this frame but
        /// ask again next (CountyDrive stops building for the frame, rather than spinning on it).
        /// </summary>
        public const string WAITING = "…";

        /// <summary>The town's parts, built in turn: each one's name once it's done.</summary>
        public IEnumerable<string> Build()
        {
            // The town's drawn as it grows (a town ahead, seen from the highway): its details go on their layer as
            // they're made, not only once it's done (Lean.DetailReach), or a town built over minutes is drawn whole.
            var layered = new Dictionary<Transform, int>();
            foreach (var part in Parts())
            {
                if (Lean.DetailReach > 0 && root != null) LayerDetails(layered);
                yield return part;
            }
        }

        /// <summary>The children of the town's groups of details made since last time, on the details' layer.</summary>
        void LayerDetails(Dictionary<Transform, int> layered)
        {
            for (int g = 0; g < root.transform.childCount; g++)
            {
                var group = root.transform.GetChild(g);
                if (!Lean.IsDetail(group.name)) continue;
                layered.TryGetValue(group, out var from);
                int n = group.childCount;
                for (int i = from; i < n; i++) Lean.Layer(group.GetChild(i));
                layered[group] = n;
            }
        }

        IEnumerable<string> Parts()
        {
            var rng = new Rng($"{model.seed}::iso");
            // The ground's tiles worked out off the main thread too, where there are threads (waited for, so
            // the town's random numbers come out in the same order).
            List<MeshBuilder> ground = null;
#if !NO_THREADS
            var laying = Task.Run(() => BuildGround(rng));
            while (!laying.IsCompleted) yield return "ground" + WAITING;
            ground = laying.Result;
#else
            // No threads on the web: a share of the rows a frame (a whole town's ground at once stalled the car).
            foreach (var part in GroundSteps(rng, g => ground = g)) yield return part;
#endif
            // A band of rows a mesh, each made in a step of its own: Porchlight's ground as one mesh (a quarter of
            // a million corners) was a frame of well over 100 ms on the web.
            foreach (var band in ground)
            {
                if (band.Empty) continue;
                band.Build("ground", still);
                yield return "ground";
            }
            AddWater();
            yield return "water";
            // The town's longest part: its streets' shapes worked out off the main thread where there are
            // threads, and only the mesh made here.
            List<MeshBuilder> roads = null;
#if !NO_THREADS
            var drawing = Task.Run(BuildRoads);
            while (!drawing.IsCompleted) yield return "roads" + WAITING;
            roads = drawing.Result;
#else
            foreach (var part in RoadSteps(r => roads = r)) yield return part;
#endif
            // A mesh for each layer, each made in a part of its own (Porchlight's streets as one mesh took a tenth of a second).
            foreach (var layer in roads)
            {
                if (layer.Empty) continue;
                layer.Build("roads", still);
                yield return "roads";
            }
            var sheds = new GameObject("sheds").transform;
            sheds.SetParent(still, false);
            foreach (var part in AddHouses(rng, HOUSES_A_PART)) yield return "houses" + part;
            yield return "houses";
            // Rooms are furnished from a stream of their own, so the rest of the town doesn't move when they change.
            foreach (var part in Furnish(new Rng($"{model.seed}::rooms"), ROOMS_A_PART)) yield return "furnishing" + part;
            AddScreens();
            yield return "screens";
            foreach (var part in AddDoors(DOORS_A_PART)) yield return "doors" + part;
            yield return "rooms";
            const int ROOMS_A_STEP = 32;
            // Where memory is short, only the rooms near you are furnished, as you come near them (ExploreView.ShowInteriors).
            for (int i = 0; i < (Lean.LazyRooms ? 0 : rooms.Count); i++)
            {
                // So many rooms a step, or fewer when they're big ones (a tower's floors of flats): a step's time is
                // what counts, and 32 of Porchlight's were 100 ms at worst.
                if (i % ROOMS_A_STEP == 0) roomsSince.Restart();
                InteriorOf(i);
                if (i % ROOMS_A_STEP == ROOMS_A_STEP - 1 || roomsSince.ElapsedMilliseconds > ROOMS_MS)
                {
                    yield return "interiors" + i / ROOMS_A_STEP;
                    roomsSince.Restart();
                }
            }
            yield return "interiors";
            foreach (var part in AddYards(sheds, rng)) yield return "yards" + (part < 0 ? "" : part.ToString());
            yield return "yards";
            // The parks' ponds kept clear of trees first (they take nothing from the town's stream).
            PlanPonds();
            foreach (var part in AddTrees(rng)) yield return "trees" + part;
            yield return "trees";
            AddPlazaDecor(rng);
            yield return "plazas";
            // The parks' kit takes nothing from the town's random stream (its places are Parks.cs's), so nothing after it moves.
            AddParkKit();
            yield return "parks";
            AddParkedCars();
            yield return "parked";
            AddAirport();
            yield return "airport";
            AddZoo();
            yield return "zoo";
            AddDocks();
            yield return "ports";
            yield return "sheds";
            foreach (var part in AddLamps(rng)) yield return "lamps" + part;
            yield return "places";
            signs = plannedSigns ?? Signs.Plan(model, layout, names);
            yield return "signposts";
            foreach (var part in AddStreetSigns(SIGNS_A_PART)) yield return "signs" + part;
            AddFountain();
            _ = palette.Material;
            yield return "signs";
            // The streets' and skyline's dressing: last, from a stream of its own, so nothing before it moves.
            var dress = new Rng($"{model.seed}::dress");
            foreach (var part in AddFrontYards(dress)) yield return "dressing" + part;
            AddHydrants();
            AddPonds(dress);
            foreach (var part in AddSkyline(dress)) yield return "dressing" + part;
            yield return "dressing";
            foreach (var part in Survey()) yield return "survey" + part;
            yield return "survey";
            // Combined a share at a time (each share its own batches), not the whole town in one frame. Its own
            // meshes noted first: once batched, what draws them shows the batch instead.
            Own();
            yield return "batching-";
            var parts = still.GetComponentsInChildren<MeshFilter>();
            if (!Lean.BatchShells)
            {
                // The buildings drawn as they are (instanced, a copy of each model shared), not copied into batches.
                var inShells = new HashSet<MeshFilter>();
                foreach (var sh in shells) foreach (var f in sh.GetComponentsInChildren<MeshFilter>(true)) inShells.Add(f);
                parts = parts.Where(f => !inShells.Contains(f)).ToArray();
            }
            yield return "batching-";
            // What batching copies: the town's own meshes among them are freed once it's done (Lean.FreeBatched),
            // all but what snow settles on (the sheds' roofs, read back by Weather).
            var sources = new List<Mesh>();
            // A share is so many pieces or so many corners, whichever comes first: combining costs by the corner,
            // and a share of Porchlight's towers (a hundred-odd, many floors each) was over 100 ms a frame.
            var share = new List<MeshFilter>();
            int corners = 0, shares = 0;
            void Combine()
            {
                foreach (var f in share) if (MeshBuilder.Made(f.sharedMesh)) sources.Add(f.sharedMesh);
                StaticBatchingUtility.Combine(share.Select(f => f.gameObject).ToArray(), still.gameObject);
                // The batches it made: the town's own, freed with it.
                foreach (var f in share)
                {
                    var b = f.sharedMesh;
                    if (b != null && b.name.StartsWith("Combined Mesh", StringComparison.Ordinal)) owned.Add(b);
                }
                share.Clear();
                corners = 0;
            }
            foreach (var f in parts)
            {
                var m = f.sharedMesh;
                // One that would fill a batch alone (the ground, the roads) is drawn as it is: batched it's only copied,
                // seconds of a frame for nothing.
                if (m == null || m.vertexCount >= BATCH_CORNERS) continue;
                share.Add(f);
                corners += m.vertexCount;
                if (share.Count < BATCH_A_PART && corners < BATCH_CORNERS) continue;
                Combine();
                yield return "batching" + shares++;
            }
            if (share.Count > 0) Combine();
            yield return "batching";
            if (Lean.FreeBatched && sources.Count > 0)
            {
                var drawn = new HashSet<Mesh>();
                foreach (var f in parts) if (f != null && f.sharedMesh != null) drawn.Add(f.sharedMesh);
                foreach (var r in roofs) drawn.Add(r.mesh);
                foreach (var m in sources)
                {
                    if (m == null || drawn.Contains(m) || !MeshBuilder.Made(m)) continue;
                    owned.Remove(m);
                    MeshBuilder.Free(m);
                }
                // What it measured them by (the survey's list of everything standing) goes too: nothing reads it after.
                tops.Clear();
                tops.TrimExcess();
                yield return "batching";
            }
            // Its details on their own layer, which the close camera draws only so far (Lean.DetailReach): all of them,
            // with whatever was added under one already layered.
            foreach (Transform group in root.transform)
                if (Lean.IsDetail(group.name))
                    foreach (var detailShare in Lean.Detail(group)) yield return "detail";
            // The biggest of the town's own meshes still drawn as they are, their copy in memory let go (on the web, the
            // wasm heap: Bransel's lit signs alone were 53 MB): nothing reads them back or changes them once they're made.
            // Not the roofs (Weather reads those back for snow), nor any with a collider (WorldParts' solids).
            if (Lean.DropCopies)
            {
                var keep = new HashSet<Mesh>();
                foreach (var r in roofs) keep.Add(r.mesh);
                foreach (var c in root.GetComponentsInChildren<MeshCollider>(true)) keep.Add(c.sharedMesh);
                foreach (var f in still.GetComponentsInChildren<MeshFilter>(true))
                {
                    var m = f.sharedMesh;
                    if (m == null || !m.isReadable || keep.Contains(m) || !MeshBuilder.Made(m) || !Lean.Dropped(m.name)) continue;
                    m.UploadMeshData(true);
                }
                yield return "batching";
            }
        }

        /// <summary>Whether room `id` is furnished (its interior built).</summary>
        public bool HasInterior(int id) => interiors.ContainsKey(id);

        /// <summary>
        /// A room's furniture, floor and walls taken down, its meshes freed (Lean.LazyRooms: a room you've left behind).
        /// InteriorOf builds it again, the same, if you come back.
        /// </summary>
        public void ReleaseInterior(int id)
        {
            if (!interiors.TryGetValue(id, out var it)) return;
            interiors.Remove(id);
            christmasTrees.Remove(id);
            if (it.root != null)
                foreach (var f in it.root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var m = f.sharedMesh;
                    if (!MeshBuilder.Made(m)) continue;
                    owned.Remove(m);
                    MeshBuilder.Free(m);
                }
            it.Dispose();
        }

        /// <summary>
        /// The meshes this town made for itself (its ground, roads, walls, floors; its batches), freed with it. A mesh
        /// made at runtime outlives the GameObject drawing it: left, each town driven past held on to hundreds of MB,
        /// and the web build (which can't give memory back, and has 4 GB at most) crashed the tab a few towns on.
        /// Never a model's meshes: those are shared by everything drawing the model.
        /// </summary>
        readonly HashSet<Mesh> owned = new HashSet<Mesh>();

        /// <summary>Notes the town's own meshes, as they are now.</summary>
        void Own()
        {
            if (root == null) return;
            foreach (var f in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var m = f.sharedMesh;
                if (m != null && (MeshBuilder.Made(m) || m.name.StartsWith("Combined Mesh", StringComparison.Ordinal))) owned.Add(m);
            }
        }

        /// <summary>Frees the town's own meshes and its palette (its GameObjects are gone or going).</summary>
        void FreeOwned()
        {
            foreach (var m in owned)
            {
                if (MeshBuilder.Made(m)) MeshBuilder.Free(m);
                else if (m != null) UnityEngine.Object.Destroy(m);
            }
            owned.Clear();
            palette.Dispose();
        }

        /// <summary>The material the ground, roads and sheds are drawn with (the weather wets it).</summary>
        public Material GroundMaterial => palette.Material;

        /// <summary>How high the town reaches over each tile (map y * width + x): where rain and snow land.</summary>
        public float[] surface;

        /// <summary>Everything standing that could hold snow: its mesh, where it is, and its bounds (world).</summary>
        public readonly List<(Mesh mesh, Matrix4x4 at, Bounds bounds)> tops = new List<(Mesh, Matrix4x4, Bounds)>();

        /// <summary>
        /// Of those, the buildings and the sheds: what snow settles on. `building` is which (its
        /// shell, the room's number), so its snow goes with its roof when that's lifted; -1 the sheds.
        /// </summary>
        public readonly List<(Mesh mesh, Matrix4x4 at, Bounds bounds, int building)> roofs = new List<(Mesh, Matrix4x4, Bounds, int)>();

        /// <summary>A building's shell (what's hidden while you're in its room).</summary>
        public Transform ShellOf(int building) => shells[building].transform;

        /// <summary>For the weather: the town's height over each tile, and what stands in it (before batching merges it), a share of its meshes a part.</summary>
        IEnumerable<int> Survey()
        {
            int w = model.width, h = model.height;
            surface = new float[w * h];
            var parked = new HashSet<Transform>();
            foreach (var p in parkedCars) parked.Add(p.transform);
            var buildings = new Dictionary<Transform, int>();
            for (int i = 0; i < shells.Count; i++) buildings[shells[i].transform] = i;
            // In the town's own terms (where its corner is the origin): a space of the county is built off to
            // one side of the one you're in, and is at the origin by the time its weather starts.
            // Asked afresh for each mesh: a space being built moves (with every other) when you drive into the next.
            int seen = 0;
            foreach (var f in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (++seen % SURVEY_A_PART == 0) yield return seen / SURVEY_A_PART - 1;
                if (f == null) continue;
                var origin = root.transform.position;
                var toTown = Matrix4x4.Translate(-origin);
                var r = f.GetComponent<MeshRenderer>();
                if (r == null || f.sharedMesh == null) continue;
                bool isParked = false;
                for (var t = f.transform; t != null && !isParked; t = t.parent) isParked = parked.Contains(t);
                if (isParked) continue; // they drive off
                var b = r.bounds;
                b.center -= origin;
                if (b.max.y < 0.1f) continue; // the ground, roads and water
                tops.Add((f.sharedMesh, toTown * f.transform.localToWorldMatrix, b));
                int owner = -2;
                for (var t = f.transform; t != null && owner == -2; t = t.parent)
                {
                    if (buildings.TryGetValue(t, out int i)) owner = i;
                    else if (t.name == "sheds") owner = -1;
                }
                if (owner != -2) roofs.Add((f.sharedMesh, toTown * f.transform.localToWorldMatrix, b, owner));
                if (b.size.x > 24 || b.size.z > 24) continue; // one mesh for things all over town (the sheds): no single top
                int x0 = Mathf.Max(0, Mathf.FloorToInt(b.min.x)), x1 = Mathf.Min(w - 1, Mathf.FloorToInt(b.max.x));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(-b.max.z)), y1 = Mathf.Min(h - 1, Mathf.FloorToInt(-b.min.z));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int i = y * w + x;
                        if (b.max.y > surface[i]) surface[i] = b.max.y;
                    }
            }
        }

        /// <summary>How much the town holds, by kind (MemoryReport).</summary>
        public string Stats() =>
            $"{model.width}x{model.height}: {rooms.Count} rooms ({interiors.Count} furnished, {plans.Sum(p => p.furniture.Count)} pieces of furniture), {shells.Count} shells, " +
            $"{tops.Count} tops, {roofs.Count} roofs, {lamps.Count} lamps, {screens.Count} screens, {boxes.Count} boxes, {owned.Count} meshes of its own, " +
            $"{root.GetComponentsInChildren<Transform>(true).Length} objects";

        public void SetParkedVisible(int i, bool visible) => Show(parkedCars[i], visible);

        public void SetShellVisible(int room, bool visible)
        {
            Show(shells[room], visible);
        }


        /// <summary>Shown or hidden without moving anything (static-batched objects can't be switched off whole).</summary>
        static void Show(GameObject go, bool visible)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.enabled = visible;
        }

        public void Dispose()
        {
            if (root != null) standing.Remove(root.transform);
            Own();
            foreach (var i in interiors.Values) i.Dispose();
            UnityEngine.Object.Destroy(root);
            FreeOwned();
        }

        /// <summary>
        /// Dispose a share at a time, for a town let go while you play (far off, or the farthest of those built):
        /// taken apart a few hundred pieces a part. A whole town destroyed in one frame stalls it, and so does
        /// switching it off whole.
        /// </summary>
        public IEnumerable<string> DisposeSteps(int perPart = 200)
        {
            if (root == null) yield break;
            standing.Remove(root.transform);
            // Everything under it, walked a share at a time (Porchlight's whole tree in one go, twice over, was over
            // half a second on the web), noting its own meshes as it goes, while there's still something drawing
            // them (rooms furnished since it was built too). Nothing changes under it while it's walked: it's no
            // longer the town on show.
            var all = new List<Transform>();
            var open = new Stack<Transform>();
            open.Push(root.transform);
            int walked = 0;
            while (open.Count > 0)
            {
                var t = open.Pop();
                all.Add(t);
                var f = t.GetComponent<MeshFilter>();
                var m = f != null ? f.sharedMesh : null;
                if (m != null && (MeshBuilder.Made(m) || m.name.StartsWith("Combined Mesh", StringComparison.Ordinal))) owned.Add(m);
                for (int c = 0; c < t.childCount; c++) open.Push(t.GetChild(c));
                if (++walked % (perPart * 2) == 0) yield return "walk";
            }
            yield return "walk";
            // Its meshes first, a share at a time: they're most of what it holds (its ground, roads, walls and floors,
            // and its batches, a copy of everything batched), and the pieces below go only a share a frame, round
            // every space let go. Last, at the web build's 4 frames a second on a train, a town's were held for a
            // minute or more after it was let go, behind those let go before it, and the tab ran out of memory
            // (beta, 15 December). With them gone its ground, streets and batched buildings stop drawing at once (its
            // stand-in field shows instead: CountyDrive), and what still stands a little longer is models'.
            int freed = 0;
            foreach (var m in owned)
            {
                if (MeshBuilder.Made(m)) MeshBuilder.Free(m);
                else if (m != null) UnityEngine.Object.Destroy(m);
                if (++freed % perPart == 0) yield return "meshes";
            }
            owned.Clear();
            yield return "meshes";
            // The rooms a share at a time too: what's destroyed goes at the end of the frame, and Porchlight's
            // every room at once (tens of thousands of pieces of furniture) was a long frame.
            int rooms = 0;
            foreach (var i in interiors.Values)
            {
                i.Dispose();
                if (++rooms % INTERIORS_A_PART == 0) yield return "rooms";
            }
            interiors.Clear();
            yield return "rooms";
            // Deepest first (each after what it hangs from in the walk), so each piece goes before its parent.
            int done = 0;
            for (int k = all.Count - 1; k > 0; k--)
            {
                if (all[k] != null) UnityEngine.Object.Destroy(all[k].gameObject);
                if (++done % perPart == 0) yield return "pieces";
            }
            UnityEngine.Object.Destroy(root);
            yield return "root";
            // Its palette last: a piece still standing drawn with it gone would be drawn in the error colour.
            palette.Dispose();
        }

        /// <summary>Rooms taken apart between one part and the next (each a few dozen pieces).</summary>
        const int INTERIORS_A_PART = 12;

        static int Darker(int c, double k) =>
            (Numbers.RoundInt(((c >> 16) & 255) * k) << 16) | (Numbers.RoundInt(((c >> 8) & 255) * k) << 8) | Numbers.RoundInt((c & 255) * k);

        static V3 v(double x, double h, double y) => new V3(x, h, y);

        static bool IsWaterTerrain(byte t) => Terrain.IsWater(t);

        /// <summary>A Unity primitive mesh (cube, cylinder, sphere) for simple shapes.</summary>
        static GameObject Shape(PrimitiveType type, Transform parent, Vector3 at, Vector3 size, Material material, bool shadows = true, string name = null)
        {
            var go = GameObject.CreatePrimitive(type);
            UnityEngine.Object.Destroy(go.GetComponent<Collider>());
            go.name = name ?? type.ToString().ToLowerInvariant();
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return go;
        }

        // Ground --------------------------------------------------------------------------------

        List<MeshBuilder> BuildGround(Rng rng) => Gen.Stepwise.Drain<List<MeshBuilder>>(done => GroundSteps(rng, done));

        /// <summary>The ground's meshes (a band of rows each), a share of its rows at a time (for the web, with no threads), then `done` with them.</summary>
        IEnumerable<string> GroundSteps(Rng rng, Action<List<MeshBuilder>> done)
        {
            var tiles = model.tiles;
            int w = model.width, h = model.height;
            var bands = new List<MeshBuilder>();
            MeshBuilder b = null;
            bool Wet(int x, int y) => Grid.InBounds(x, y, w, h) && IsWaterTerrain(tiles.terrain[Grid.Index(x, y, w)]);
            int Jitter(int c, double amount)
            {
                double k = 1 - rng.Next() * amount;
                int r = Numbers.RoundInt(((c >> 16) & 255) * k);
                int g = Numbers.RoundInt(((c >> 8) & 255) * (1 - (1 - k) * 0.5));
                int bl = Numbers.RoundInt((c & 255) * k);
                return (r << 16) | (g << 8) | bl;
            }
            // A tile a sidewalk reaches into, cut along the kerbs (Kerbs.Cut): the road a kerb down, the sidewalk
            // with its kerb stone's top and its edging, and `land` beyond; on a bridge (`land` -1), only its
            // sidewalks, up from its deck. False for a tile no sidewalk reaches, to draw whole.
            var pieces = new List<(int band, List<Vec2> poly)>();
            var faces = new List<(Vec2 a, Vec2 b, Vec2 facing, bool outer)>();
            bool Kerbed(int x, int y, int land)
            {
                pieces.Clear();
                faces.Clear();
                if (!kerbs.Cut(x, y, pieces, faces)) return false;
                bool bridge = land < 0;
                foreach (var (band, poly) in pieces)
                {
                    if (band == Kerbs.SIDEWALK) b.Flat(poly, 0, C.sidewalk);
                    else if (bridge) continue;
                    else if (band == Kerbs.ROAD) b.Flat(poly, ROAD_Y, C.asphalt);
                    else b.Flat(poly, 0, land);
                }
                foreach (var (p, q, facing, outer) in faces)
                {
                    // Each strip runs back from its line, away from the way the face looks.
                    double sx = -facing.x * (outer ? Kerbs.EDGING : Kerbs.TOP), sy = -facing.y * (outer ? Kerbs.EDGING : Kerbs.TOP);
                    var strip = new List<Vec2> { p, q, new Vec2(q.x + sx, q.y + sy), new Vec2(p.x + sx, p.y + sy) };
                    var look = new V3(facing.x, 0, facing.y);
                    if (!outer) b.Quad(v(p.x, ROAD_Y, p.y), v(q.x, ROAD_Y, q.y), v(q.x, 0, q.y), v(p.x, 0, p.y), C.kerb, look);
                    else if (bridge) b.Quad(v(p.x, ROAD_Y, p.y), v(q.x, ROAD_Y, q.y), v(q.x, 0, q.y), v(p.x, 0, p.y), C.curb, look);
                    b.Flat(strip, PAVING_LIFT, outer ? C.curb : C.kerb);
                }
                return true;
            }
            // A river's bank along a tile's side, from the ground down to the bed: near a street, a stretch at a
            // time, each from the road's height where it meets a carriageway.
            void Bank(double x0, double y0, double x1, double y1, int color, V3 facing, bool near)
            {
                int n = near ? 4 : 1;
                for (int k = 0; k < n; k++)
                {
                    double ax = x0 + (x1 - x0) * k / n, ay = y0 + (y1 - y0) * k / n;
                    double cx = x0 + (x1 - x0) * (k + 1) / n, cy = y0 + (y1 - y0) * (k + 1) / n;
                    double top = near && kerbs.OnRoad((ax + cx) / 2, (ay + cy) / 2) ? ROAD_Y : 0;
                    b.Quad(v(ax, top, ay), v(cx, top, cy), v(cx, BED_Y, cy), v(ax, BED_Y, ay), color, facing);
                }
            }
            for (int y = 0; y < h; y++)
            {
                if (y % GROUND_ROWS_A_PART == GROUND_ROWS_A_PART - 1) yield return "ground" + y / GROUND_ROWS_A_PART;
                if (y % GROUND_ROWS_A_MESH == 0)
                {
                    b = new MeshBuilder(palette);
                    bands.Add(b);
                }
                for (int x = 0; x < w; x++)
                {
                    int i = Grid.Index(x, y, w);
                    if (model.foreign != null && model.foreign[i] != 0) continue; // the next stretch's to draw
                    byte terrain = tiles.terrain[i];
                    byte overlay = tiles.overlay[i];
                    byte use = layout.use[i];
                    if (IsWaterTerrain(terrain))
                    {
                        b.Rect(x, y, x + 1, y + 1, BED_Y, C.bed);
                        if (overlay == Overlay.BRIDGE) Kerbed(x, y, -1);
                        continue;
                    }
                    int color;
                    if (use == Use.HOUSE || overlay == Overlay.ROAD_MAIN || overlay == Overlay.ROAD_STREET || overlay == Overlay.BRIDGE) color = C.paving;
                    else if (overlay == Overlay.PLAZA) color = (x + y) % 2 != 0 ? C.plazaA : C.plazaB;
                    else if (use == Use.GARDEN || use == Use.COMMUNITY_GARDEN) color = Jitter(C.soil, 0.08);
                    else if (use == Use.DRIVEWAY) color = C.driveway;
                    else if (use == Use.CAR_PARK) color = C.parking;
                    else if (terrain == Terrain.SAND) color = Jitter(C.sand, 0.05);
                    else if (terrain == Terrain.ROCK) color = Jitter(C.rock, 0.08);
                    else if (use == Use.YARD || use == Use.SHED) color = Jitter(C.lawn, 0.05);
                    else color = Jitter(C.grass, 0.08);
                    bool near = Kerbed(x, y, color);
                    if (!near) b.Rect(x, y, x + 1, y + 1, 0, color);
                    int bank = terrain == Terrain.SAND ? C.sand : C.bank;
                    if (Wet(x, y - 1)) Bank(x, y, x + 1, y, bank, new V3(0, 0, -1), near);
                    if (Wet(x, y + 1)) Bank(x, y + 1, x + 1, y + 1, bank, new V3(0, 0, 1), near);
                    if (Wet(x - 1, y)) Bank(x, y, x, y + 1, bank, new V3(-1, 0, 0), near);
                    if (Wet(x + 1, y)) Bank(x + 1, y, x + 1, y + 1, bank, new V3(1, 0, 0), near);
                }
            }
            if (inCounty)
            {
                done(bands); // the countryside carries on
                yield break;
            }
            if (b == null)
            {
                b = new MeshBuilder(palette);
                bands.Add(b);
            }
            b.Quad(v(0, 0, 0), v(w, 0, 0), v(w, -SLAB, 0), v(0, -SLAB, 0), C.slab, new V3(0, 0, -1));
            b.Quad(v(0, 0, h), v(w, 0, h), v(w, -SLAB, h), v(0, -SLAB, h), C.slab, new V3(0, 0, 1));
            b.Quad(v(0, 0, 0), v(0, 0, h), v(0, -SLAB, h), v(0, -SLAB, 0), C.slab, new V3(-1, 0, 0));
            b.Quad(v(w, 0, 0), v(w, 0, h), v(w, -SLAB, h), v(w, -SLAB, 0), C.slab, new V3(1, 0, 0));
            done(bands);
        }

        /// <summary>The water's surface: glossy, so it catches the sky and the sun.</summary>
        void AddWater()
        {
            var tiles = model.tiles;
            int w = model.width, h = model.height;
            var b = new MeshBuilder(palette);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte t = tiles.terrain[Grid.Index(x, y, w)];
                    if (IsWaterTerrain(t)) b.Rect(x, y, x + 1, y + 1, WATER_Y, t == Terrain.WATER_DEEP ? 0x4b86b8 : C.water);
                }
            if (b.Empty) return;
            var go = new GameObject("water");
            go.transform.SetParent(still, false);
            go.AddComponent<MeshFilter>().sharedMesh = b.Build("water");
            var r = go.AddComponent<MeshRenderer>();
            var m = new Material(palette.Material) { name = "water" };
            m.SetFloat("_Smoothness", 0.85f);
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }

        List<MeshBuilder> BuildRoads() => Gen.Stepwise.Drain<List<MeshBuilder>>(RoadSteps);

        /// <summary>Streets dashed between one part and the next (RoadSteps).</summary>
        const int STREETS_A_PART = 64, GROUND_ROWS_A_PART = 16, GROUND_ROWS_A_MESH = 48, PAVING_A_PART = 4000;

        /// <summary>The streets' mesh, a layer at a time (for the web, with no threads), then `done` with it.</summary>
        IEnumerable<string> RoadSteps(Action<List<MeshBuilder>> done)
        {
            // Each layer of the streets in a builder (and so a mesh) of its own.
            var builders = new List<MeshBuilder>();
            MeshBuilder b = null;
            void Next()
            {
                b = new MeshBuilder(palette);
                builders.Add(b);
            }
            Next();
            var streets = layout.roads.Where(r => r.kind != RoadKind.Path).ToList();
            bool InMap(Vec2 p) => p.x > 0.01 && p.y > 0.01 && p.x < model.width - 0.01 && p.y < model.height - 0.01;
            // A cul-de-sac's end widens into its bulb.
            double bulb = Gen.Raster.BulbRadius(model.@params);
            bool Bulb(RoadStroke r, bool atEnd) => layout.bulbs.Exists(q => layout.roads[q.edge] == r && q.atEnd == atEnd);
            var design = model.design != null && model.design.edges.Count == layout.roads.Count ? model.design : null;
            var rings = new List<(Vec2 at, double radius)>();
            var slips = new List<List<Vec2>>();
            if (design != null)
                foreach (var nd in design.nodes)
                {
                    if (nd.form == JunctionForm.Roundabout && nd.radius > 0) rings.Add((model.roads.nodes[nd.node].at, nd.radius));
                    foreach (var sl in nd.slips) if (sl.points.Count > 1) slips.Add(sl.points);
                }
            // A share of the streets at a time (Porchlight's every street in one layer was tens of milliseconds on the web).
            IEnumerable<string> Layer(double y, double extra, int color)
            {
                int laid = 0;
                foreach (var r in streets)
                {
                    if (++laid % STREETS_A_PART == 0) yield return "roads";
                    b.Ribbon(r.points, r.width + extra, y, color);
                    foreach (bool atEnd in new[] { false, true })
                    {
                        var p = atEnd ? r.points[r.points.Count - 1] : r.points[0];
                        if (!InMap(p) || model.IsRoad) continue; // a road space's road carries on into the next
                        if (Bulb(r, atEnd)) b.Disc(p, bulb + extra / 2, y, color, 36);
                        else b.Disc(p, (r.width + extra) / 2, y, color);
                    }
                }
                // The junction design's: a roundabout's ring, a slip road round a corner.
                foreach (var (at, radius) in rings) b.Disc(at, radius + 0.55 + extra / 2, y, color, 48);
                // A slip road has no parking lane: the same width in both layers, its kerbs the ground's (Kerbs.Of).
                foreach (var slip in slips) b.Ribbon(slip, Gen.DesignStage.SLIP_WIDTH, y, color);
            }
            yield return "roads";
            foreach (var br in layout.bridges)
            {
                // A street's bridge carries its road at the road's height, its sidewalks a kerb up on its deck (drawn with the ground).
                double deck = br.kind == RoadKind.Path ? 0.01 : ROAD_Y + 0.01;
                // Its sides stop short of any other street, one meeting it at the water's edge or crossing it on the deck.
                double half = Layout.BridgeHalf(br);
                b.Ribbon(br.points, half * 2, deck, C.stone);
                foreach (var (run, side) in Layout.BridgeSides(br, kerbs))
                {
                    b.Wall(run, side * half, BED_Y, deck, C.stoneShade);
                    b.Parapet(run, side * (half - Layout.PARAPET_INSET), Layout.PARAPET, deck, 0.24, C.stone, C.stoneShade);
                }
            }
            // Out from the middle: the asphalt and a parking lane each side (a shade lighter, edged with a thin
            // line), down in the road a kerb below the sidewalks; the kerbs and sidewalks are the ground's (Kerbs.Cut).
            double park = Layout.PARKING * 2;
            Next();
            foreach (var part in Layer(ROAD_Y + 0.023, park, C.parking)) yield return part;
            yield return "roads";
            Next();
            foreach (var part in Layer(ROAD_Y + 0.026, 0, C.asphalt)) yield return part;
            yield return "roads";
            Next();
            foreach (var r in layout.roads.Where(rd => rd.kind == RoadKind.Path))
            {
                // Up on the land, stopping at a street's kerb rather than running out over the road below.
                foreach (var run in kerbs.OffRoad(r.points, r.width / 2)) b.Ribbon(run, r.width, 0.012, C.path);
                foreach (var p in new[] { r.points[0], r.points[r.points.Count - 1] })
                    if (kerbs.Edge(p.x, p.y) >= r.width / 2) b.Disc(p, r.width / 2, 0.012, C.path);
            }
            // The sidewalks' paving: the joints between their slabs, and a crack here and there.
            int paved = 0;
            foreach (var (from, to, crack) in kerbs.Paving(layout, bulb))
            {
                if (++paved % PAVING_A_PART == 0) yield return "roads";
                b.Ribbon(new[] { from, to }, crack ? Kerbs.CRACK : Kerbs.JOINT, PAVING_LIFT, crack ? C.crack : C.joint);
            }
            // The lines painted on the streets (Shared/Explore/Markings.cs, held to its rules by Checks `marks`): edge
            // lines, centre and lane dashes, pockets and their arrows, kept off every other road's carriageway.
            var marks = new List<Mark>();
            foreach (var step in Markings.PlanSteps(model, layout, marks, STREETS_A_PART)) yield return "roads";
            Next();
            int painted = 0;
            foreach (var mk in marks)
            {
                if (++painted % MARKS_A_PART == 0) yield return "roads";
                b.Ribbon(mk.points, mk.width, ROAD_Y + MarkY(mk.kind), C.lane);
            }
            if (design != null)
            {
                yield return "roads";
                Next();
                foreach (var part in DesignMarks(b, design, streets, rings)) yield return part;
            }
            done(builders);
        }
    
        /// <summary>
        /// The junction design's kerbs (docs/street-editor.md §8): a divided road's median and a roundabout's island, with
        /// the ring's own markings. The lanes' dashes and the pockets are painted with the rest (Markings).
        /// </summary>
        IEnumerable<string> DesignMarks(MeshBuilder b, RoadDesign design, List<RoadStroke> streets, List<(Vec2 at, double radius)> rings)
        {
            const double MEDIAN = Gen.DesignStage.MEDIAN;
            var boxes = Markings.Boxes(layout);
            int laid = 0;
            foreach (var r in streets)
            {
                if (++laid % STREETS_A_PART == 0) yield return "roads";
                int ri = layout.roads.IndexOf(r);
                var ed = design.Edge(ri);
                if (ed == null || !ed.divided) continue;
                double length = Geo.PolylineLength(r.points);
                if (length < 3) continue;
                // Stopping where the lines do: clear of the roads it meets, and of a roundabout's ring.
                double cut0 = Markings.JunctionTrim(layout, ri, false, Math.Max(1.3, Markings.RingTrim(rings, r.points[0])), boxes);
                double cut1 = Markings.JunctionTrim(layout, ri, true, Math.Max(1.3, Markings.RingTrim(rings, r.points[r.points.Count - 1])), boxes);
                if (length - cut0 - cut1 < 0.5) continue;
                var middle = Geo.SubPolyline(r.points, cut0, length - cut1);
                b.Ribbon(middle, MEDIAN, ROAD_Y + 0.031, C.curb);
                b.Ribbon(middle, MEDIAN - 0.14, ROAD_Y + 0.033, C.grass);
            }
            foreach (var (at, radius) in rings)
            {
                b.Disc(at, radius - 0.5, ROAD_Y + 0.031, C.curb, 40);
                b.Disc(at, radius - 0.62, ROAD_Y + 0.033, C.grass, 40);
                RingMarks(b, at, radius, streets);
            }
        }

        /// <summary>The asphalt round a roundabout's island reaches this far past its design radius (RoadSteps' Layer).</summary>
        const double RING_OUT = Markings.RING_OUT;

        /// <summary>How many painted lines go into the mesh between steps.</summary>
        const int MARKS_A_PART = 600;

        /// <summary>How high each kind of line is painted: a pocket's lines and arrows over the dashes over the edge lines.</summary>
        static double MarkY(MarkKind kind) => kind switch
        {
            MarkKind.EdgeLine => 0.028,
            MarkKind.CentreDash => 0.03,
            MarkKind.LaneDash => 0.03,
            MarkKind.PocketLine => 0.031,
            _ => 0.032,
        };

        /// <summary>
        /// A roundabout's own markings, so its lane reads as going round the island: the ring's outer edge, a solid line
        /// broken where each road comes in, a dashed give-way line across each entry, and on a ring wide enough for two
        /// lanes, dashes between them all the way round.
        /// </summary>
        void RingMarks(MeshBuilder b, Vec2 at, double radius, List<RoadStroke> streets)
        {
            double outer = radius + RING_OUT - 0.08;
            // Where the roads come in: each one's bearing from the middle and half the angle its width takes up.
            var gaps = new List<(double angle, double half)>();
            foreach (var r in streets)
            {
                double length = Geo.PolylineLength(r.points);
                foreach (bool atEnd in new[] { false, true })
                {
                    var end = atEnd ? r.points[r.points.Count - 1] : r.points[0];
                    if (Geo.Dist(end, at) > radius + RING_OUT || length < outer + 0.2) continue;
                    // Its bearing from the middle, where it meets the ring's edge.
                    var q = Geo.PolylinePointAt(r.points, atEnd ? length - outer : outer);
                    double half = Math.Asin(Math.Min(0.95, (r.width / 2 + 0.1) / outer));
                    double angle = Math.Atan2(q.y - at.y, q.x - at.x);
                    gaps.Add((angle, half));
                    // Give way: a dashed line across the entry, at the ring's edge.
                    double dx = Math.Cos(angle), dy = Math.Sin(angle);
                    var mid = new Vec2(at.x + dx * (outer + 0.05), at.y + dy * (outer + 0.05));
                    var across = new Vec2(-dy, dx);
                    double w = r.width / 2 - 0.08;
                    for (double s = -w; s + 0.18 <= w; s += 0.36)
                        b.Ribbon(new List<Vec2> { new Vec2(mid.x + across.x * s, mid.y + across.y * s), new Vec2(mid.x + across.x * (s + 0.18), mid.y + across.y * (s + 0.18)) }, 0.07, ROAD_Y + 0.032, C.lane);
                }
            }
            bool InGap(double a)
            {
                foreach (var (angle, half) in gaps)
                {
                    double d = Math.Abs(Math.IEEERemainder(a - angle, 2 * Math.PI));
                    if (d < half) return true;
                }
                return false;
            }
            const int STEPS = 96;
            // The outer edge, unbroken between entries.
            var run = new List<Vec2>();
            for (int k = 0; k <= STEPS; k++)
            {
                double a = 2 * Math.PI * k / STEPS;
                if (InGap(a))
                {
                    if (run.Count > 1) b.Ribbon(run, 0.05, ROAD_Y + 0.031, C.lane);
                    run = new List<Vec2>();
                    continue;
                }
                run.Add(new Vec2(at.x + Math.Cos(a) * outer, at.y + Math.Sin(a) * outer));
            }
            if (run.Count > 1) b.Ribbon(run, 0.05, ROAD_Y + 0.031, C.lane);
            // A ring wide enough for two lanes: dashes between them, all the way round.
            double inner = radius - 0.5;
            if (outer - inner < 2 * Gen.DesignStage.LANE) return;
            double lane = (inner + outer) / 2;
            for (int k = 0; k < STEPS; k += 2)
            {
                double a0 = 2 * Math.PI * k / STEPS, a1 = 2 * Math.PI * (k + 1) / STEPS;
                b.Ribbon(new List<Vec2> { new Vec2(at.x + Math.Cos(a0) * lane, at.y + Math.Sin(a0) * lane), new Vec2(at.x + Math.Cos(a1) * lane, at.y + Math.Sin(a1) * lane) }, 0.05, ROAD_Y + 0.031, C.lane);
            }
        }
}
}

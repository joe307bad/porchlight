// Turns the blueprint into a street scene for the 3D explore view: smoothed
// roads with sidewalks, every building on its footprint facing its street,
// yards with fences, sheds, gardens and driveways, community gardens, parked
// cars (along the parking lane between each road and its sidewalks, and in
// driveways), the cul-de-sacs' round bulbs, the sidewalk network townsfolk walk
// (round each bulb too), and (Ports) the docks and
// the airport. Pure.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Gen;
using Porchlight.Model;

namespace Porchlight.Explore
{
    /// <summary>How a building looks. Apartment: a block of flats in the centre (docs/downtowns.md); appended, so the others keep their numbers.</summary>
    public enum HouseStyle { House, Workshop, Shop, Office, Hall, Church, Apartment }

    public sealed class House
    {
        public int x, y;
        public List<TilePos> tiles;
        public Facing facing;
        public BuildingKind kind;
        public HouseStyle style;
        public int floors;
        public int buildingId;
        public int blockId;
        /// <summary>The flats it holds, each a home of its own (zoning's homes, Layout.Flats); 0 for a house or a building nobody lives in.</summary>
        public int flats;
    }

    public struct Fence
    {
        public int x, y;
        public Facing side;
        /// <summary>How much is cut off each end (tiles): its west or north end, and its east or south (Kerbs.ClearOf, to keep it off a sidewalk).</summary>
        public double cut0, cut1;
    }

    public struct ParkedCar
    {
        public double x, y;
        /// <summary>Direction along the road, radians in world space.</summary>
        public double angle;
        /// <summary>Stable pick for model and colour.</summary>
        public int variant;
        /// <summary>A set model (index into Catalog.CARS) + 1: a boat, a plane, or a car parked just so; 0 for an everyday car picked by variant, either way round.</summary>
        public int vehicle;
    }

    public sealed class RoadStroke
    {
        public RoadKind kind;
        /// <summary>Its functional class (the plan's: arterial, collector, local).</summary>
        public RoadClass cls;
        public int from, to;
        /// <summary>Smoothed centreline, endpoints exactly on the graph nodes.</summary>
        public List<Vec2> points;
        /// <summary>Asphalt width (tiles).</summary>
        public double width;
    }

    public sealed class SidewalkPath
    {
        public List<Vec2> points;
        /// <summary>Which side of its road (+1 left, -1 right of the road's direction).</summary>
        public int side;
        /// <summary>Index of the road (in IsoLayout.roads) this sidewalk runs beside.</summary>
        public int road;
        /// <summary>Cumulative length at each point.</summary>
        public List<double> at;

        public double Length => at[at.Count - 1];
    }

    public sealed class SidewalkNetwork
    {
        public List<SidewalkPath> paths = new List<SidewalkPath>();
        /// <summary>For each path end (path * 2 + 0 start, + 1 end), the other path ends close enough to walk on to.</summary>
        public List<List<int>> links = new List<List<int>>();
        /// <summary>Links that cross a street (the mouth of one, at a junction), keyed by LinkKey(from end, to end).</summary>
        public HashSet<long> crossings = new HashSet<long>();

        public static long LinkKey(int from, int to) => (long)from * 1000003 + to;
    }

    public static class Use
    {
        public const byte NONE = 0;
        public const byte HOUSE = 1;
        public const byte YARD = 2;
        public const byte GARDEN = 3;
        public const byte SHED = 4;
        public const byte COMMUNITY_GARDEN = 5;
        public const byte GREEN = 6;
        public const byte DRIVEWAY = 7;
        /// <summary>The airport's hangars and control tower.</summary>
        public const byte HANGAR = 8;
        /// <summary>A dock's pier, out over the water.</summary>
        public const byte DOCK = 9;
        /// <summary>The zoo's grounds: walked, not driven.</summary>
        public const byte ZOO = 10;
        /// <summary>A car park behind the high street (TownModel.carParks): paved bays, a tile each.</summary>
        public const byte CAR_PARK = 11;
    }

    public struct BlockPlan
    {
        public int blockId;
        public int wanted;
        public int placed;
    }

    public sealed class LayoutBridge
    {
        public RoadKind kind;
        public List<Vec2> points;
        public double width;
    }

    public sealed class IsoLayout
    {
        public List<House> houses;
        public byte[] use;
        public List<Fence> fences;
        public List<BlockPlan> blocks;
        public List<ParkedCar> cars;
        public List<RoadStroke> roads;
        public List<LayoutBridge> bridges;
        public SidewalkNetwork sidewalks;
        /// <summary>The cul-de-sacs' bulbs (Raster.Bulbs; each one's edge is its street's index in roads).</summary>
        public List<Bulb> bulbs = new List<Bulb>();
        /// <summary>A loop round the open water of each lake big enough, for boats to sail (closed: its last point is its first).</summary>
        public List<List<Vec2>> boatLoops = new List<List<Vec2>>();
        /// <summary>Where the carriageways lie a kerb below everything else, and how high the ground is anywhere.</summary>
        public Kerbs kerbs;
    }

    public static class Layout
    {
        /// <summary>Width of the sidewalk along each side of a road (tiles).</summary>
        public const double SIDEWALK = Raster.SIDEWALK_WIDTH;
        /// <summary>Width of the parking lane between each side of a road and its sidewalk (tiles).</summary>
        public const double PARKING = Raster.PARKING_WIDTH;
        /// <summary>Most cars parked along the streets.</summary>
        const int MAX_STREET_PARKED = 400;
        /// <summary>Houses this tall or shorter count as small: they get driveways, and gardens outside the inner city.</summary>
        const int SMALL_FLOORS = 2;
        const int SMOOTHING_PASSES = 3;
        const double CORNER_RADIUS = 0.9;
        /// <summary>How far back from a junction a sidewalk may be cut short at the corner (tiles).</summary>
        const double CORNER_TRIM = 4;
        /// <summary>A link between sidewalks may turn you this far and no further (the cosine: about 115°).</summary>
        const double TURN_BACK = -0.42;
        /// <summary>A link over a street closer to running along it than this (the cosine: about 50°) is slantwise.</summary>
        const double SLANTWISE = 0.64;
        static readonly Facing[] FACINGS = { Facing.N, Facing.E, Facing.S, Facing.W };

        /// <summary>Add a point r either side of every bend, so Chaikin only rounds the corner itself.</summary>
        static List<Vec2> PadCorners(List<Vec2> pts, double r)
        {
            if (pts.Count < 3) return new List<Vec2>(pts);
            var o = new List<Vec2> { pts[0] };
            for (int i = 1; i < pts.Count - 1; i++)
            {
                var prev = pts[i - 1];
                var p = pts[i];
                var next = pts[i + 1];
                double toPrev = Geo.Dist(prev, p);
                double toNext = Geo.Dist(p, next);
                if (toPrev > r * 2) o.Add(new Vec2(p.x + ((prev.x - p.x) * r) / toPrev, p.y + ((prev.y - p.y) * r) / toPrev));
                o.Add(p);
                if (toNext > r * 2) o.Add(new Vec2(p.x + ((next.x - p.x) * r) / toNext, p.y + ((next.y - p.y) * r) / toNext));
            }
            o.Add(pts[pts.Count - 1]);
            return o;
        }

        public static double RoadWidth(RoadKind kind, TownModel model) =>
            kind == RoadKind.Main ? model.@params.mainRoadWidth : kind == RoadKind.Street ? model.@params.streetWidth : 0.5;

        public static IsoLayout Build(TownModel model) => Stepwise.Drain<IsoLayout>(done => BuildSteps(model, done));

        /// <summary>Blocks planned between one share of the work and the next (BuildSteps).</summary>
        const int BLOCKS_A_STEP = 2;

        /// <summary>
        /// The layout a share at a time (for the web, which has no threads and only draws between shares),
        /// then `done` with it: the same layout Build makes all at once.
        /// </summary>
        public static IEnumerable<string> BuildSteps(TownModel model, Action<IsoLayout> done)
        {
            var roads = new List<RoadStroke>();
            foreach (var e in model.roads.edges)
                roads.Add(new RoadStroke
                {
                    kind = e.kind,
                    cls = e.cls,
                    from = e.from,
                    to = e.to,
                    points = Geo.Chaikin(PadCorners(e.points, CORNER_RADIUS), SMOOTHING_PASSES),
                    width = Gen.DesignStage.Width(model, e),
                });
            yield return "/roads";
            var bridges = FindBridges(model, roads);
            yield return "/bridges";
            IsoLayout layout = null;
            foreach (var part in PlanBlocks(model, l => layout = l)) yield return part;
            Flats(model, layout);
            yield return "/blocks";
            layout.cars.AddRange(ParkCars(model, roads, layout.use));
            yield return "/parked";
            layout.roads = roads;
            layout.bridges = bridges;
            layout.bulbs = Raster.Bulbs(model.roads.edges);
            var rings = new List<(int node, Vec2 at, double radius)>();
            if (model.design != null && model.design.edges.Count == roads.Count)
                foreach (var nd in model.design.nodes)
                    if (nd.form == JunctionForm.Roundabout && nd.radius > 0) rings.Add((nd.node, model.roads.nodes[nd.node].at, nd.radius));
            foreach (var part in SidewalkNetworkOf(roads, layout.bulbs, Raster.BulbRadius(model.@params), rings, n => layout.sidewalks = n)) yield return part;
            yield return "/sidewalks";
            Ports.Add(model, layout);
            layout.kerbs = Kerbs.Of(model, layout);
            layout.fences = layout.kerbs.ClearOf(layout.fences);
            done(layout);
        }

        /// <summary>A house in the centre on at least this many tiles (a 5 × 5 m stair and lift core and flats round it) is a block of flats.</summary>
        public const int APARTMENT_TILES = 12;

        /// <summary>
        /// Who can live where, from zoning: every building it gives more than one home has that many flats (a big
        /// house cut into flats as well as a block of them), and the towers its balance turns to homes (bid-rent,
        /// Zoning.Balance) are drawn as blocks of flats, not offices. Zoning reads Apartment as homes and never
        /// rezones it, so planning the town again from this layout gives the same flats.
        /// </summary>
        static void Flats(TownModel model, IsoLayout layout)
        {
            var zoning = Zoning.Plan(model, layout);
            var byId = new Dictionary<int, ZonedBuilding>();
            foreach (var z in zoning.buildings) byId[z.buildingId] = z;
            foreach (var house in layout.houses)
            {
                if (!byId.TryGetValue(house.buildingId, out var z) || z.zone != Zone.Residential) continue;
                if (house.style == HouseStyle.Office) house.style = HouseStyle.Apartment;
                if (z.homes > 1) house.flats = z.homes;
            }
        }

        static IEnumerable<string> PlanBlocks(TownModel model, Action<IsoLayout> done)
        {
            int w = model.width, h = model.height;
            var tiles = model.tiles;
            var use = new byte[w * h];
            var houses = new List<House>();
            var fences = new List<Fence>();
            var plans = new List<BlockPlan>();
            var cars = new List<ParkedCar>();
            var p = model.@params;
            bool Street(int x, int y) =>
                Grid.InBounds(x, y, w, h) && (tiles.overlay[Grid.Index(x, y, w)] == Overlay.ROAD_MAIN || tiles.overlay[Grid.Index(x, y, w)] == Overlay.ROAD_STREET);
            bool Open(int t)
            {
                byte ter = tiles.terrain[t];
                return tiles.overlay[t] == Overlay.NONE && ter != Terrain.WATER_SHALLOW && ter != Terrain.WATER_DEEP;
            }
            var C = model.center;
            // The docks' landings stay open yard or green, to walk out onto the pier.
            var landings = Ports.Landings(model);
            var buildingOnLot = new Dictionary<int, Building>();
            foreach (var b in model.buildings) buildingOnLot[b.lotId] = b;

            var parks = model.ParkBlockSet();
            var carParks = model.CarParkLots();
            int seen = 0;
            foreach (var block in model.blocks)
            {
                if (++seen % BLOCKS_A_STEP == 0) yield return "/blocks";
                var lots = model.lots.FindAll(l => l.blockId == block.id);
                var rule = TownPlan.Rules(block.transect);
                int wanted = 0, placed = 0;
                int builtLots = 0;
                foreach (var l in lots) if (buildingOnLot.ContainsKey(l.id)) builtLots++;
                foreach (var lot in lots)
                {
                    var lotTiles = Parcels.TilesIn(lot.polygon, null, w, h).FindAll(Open);
                    var own = new HashSet<int>(lotTiles);
                    // The urban zones (where buildings stand on the sidewalk) have no gardens, and a park is all green.
                    if (carParks.Contains(lot.id))
                    {
                        // A car park: paved, a few cars in its bays (the town's life parks more there).
                        foreach (int t in lotTiles) use[t] = Use.CAR_PARK;
                        foreach (int t in lotTiles)
                            if (Hash(lot.id * 131 + t, 6) < CAR_PARK_SCENERY)
                                cars.Add(new ParkedCar { x = t % w + 0.5, y = t / w + 0.5, angle = CarParkAngle(model, lot), variant = (int)Math.Floor(Hash(t, 7) * 1000) });
                        continue;
                    }
                    if (!buildingOnLot.TryGetValue(lot.id, out var b))
                    {
                        bool garden = rule.gardens && !parks.Contains(block.id) && builtLots >= 2 && Hash(lot.id, 1) < 0.45 && !lotTiles.Exists(landings.Contains);
                        foreach (int t in lotTiles) use[t] = garden ? Use.COMMUNITY_GARDEN : Use.GREEN;
                        if (garden) foreach (int t in lotTiles) fences.AddRange(FenceAround(t, own, w, h, Street));
                        continue;
                    }
                    wanted++;
                    var footprint = b.tiles.FindAll(t => own.Contains(Grid.Index(t.x, t.y, w)) || Open(Grid.Index(t.x, t.y, w)));
                    if (footprint.Count == 0) continue;
                    placed++;
                    double cx = 0, cy = 0;
                    foreach (var t in footprint)
                    {
                        cx = cx + t.x + 0.5;
                        cy = cy + t.y + 0.5;
                    }
                    double fromCentre = TownPlan.FromCentre(model, new Vec2(cx / footprint.Count, cy / footprint.Count));
                    bool nearCentre = block.transect >= Transect.T5;
                    var style = b.kind == BuildingKind.Shop && nearCentre && b.floors >= 2 ? HouseStyle.Office : StyleOf(b.kind);
                    // A house in the centre with room for a stair and a lift is a block of flats (docs/downtowns.md).
                    if (style == HouseStyle.House && nearCentre && footprint.Count >= APARTMENT_TILES) style = HouseStyle.Apartment;
                    int floors = style == HouseStyle.Office || style == HouseStyle.Apartment ? TownPlan.TowerFloors(p, b, fromCentre) : b.floors;
                    var house = new House { x = footprint[0].x, y = footprint[0].y, tiles = footprint, facing = b.facing, kind = b.kind, style = style, floors = floors, buildingId = b.id, blockId = block.id };
                    houses.Add(house);
                    foreach (var t in footprint) use[Grid.Index(t.x, t.y, w)] = Use.HOUSE;

                    var yard = lotTiles.FindAll(t => use[t] == Use.NONE);
                    foreach (int t in yard) use[t] = Use.YARD;
                    int rndSeed = b.id + 7919;
                    bool small = style == HouseStyle.House && floors <= SMALL_FLOORS;
                    if (small && Hash(rndSeed, 3) < p.driveways)
                    {
                        var drive = Driveway(house, yard, w, h, Street);
                        if (drive != null)
                        {
                            foreach (int t in drive) use[t] = Use.DRIVEWAY;
                            if (drive.Count >= 2 && Hash(rndSeed, 4) < 0.75)
                            {
                                // A car in it, beside the house, nose to the street or the house.
                                var (fx, fy) = Grid.DIRS4[(int)house.facing];
                                double cx2 = ((drive[0] % w) + (drive[1] % w)) / 2.0 + 0.5;
                                double cy2 = (drive[0] / w + drive[1] / w) / 2.0 + 0.5;
                                cars.Add(new ParkedCar { x = cx2, y = cy2, angle = DetMath.Atan2(fy, fx), variant = (int)Math.Floor(Hash(rndSeed, 5) * 1000) });
                            }
                        }
                    }
                    if ((style == HouseStyle.House || style == HouseStyle.Workshop) && yard.Count >= 3)
                    {
                        int far = -1;
                        foreach (int t in yard) if (use[t] == Use.YARD && !landings.Contains(t) && (far < 0 || BackDistance(t, house, w) > BackDistance(far, house, w))) far = t;
                        if (far >= 0 && Hash(rndSeed, 1) < 0.65) use[far] = Use.SHED;
                    }
                    if (small && rule.gardens && Hash(rndSeed, 2) < p.gardens)
                    {
                        // Beds beside and behind the house: yard touching it, never in front.
                        var beds = yard.FindAll(t => use[t] == Use.YARD && !landings.Contains(t) && Touches(t, footprint, w) && FrontDistance(t, house, w) <= 0);
                        Numbers.StableSort(beds, (a, c) => BackDistance(c, house, w) - BackDistance(a, house, w));
                        int count = Math.Max(2, (int)Math.Round(p.gardens * 6));
                        for (int k = 0; k < Math.Min(count, beds.Count); k++) use[beds[k]] = Use.GARDEN;
                    }
                    if (style == HouseStyle.House || style == HouseStyle.Workshop)
                    {
                        var plot = new HashSet<int>(yard);
                        foreach (var t in footprint) plot.Add(Grid.Index(t.x, t.y, w));
                        foreach (int t in yard) if (use[t] != Use.DRIVEWAY) fences.AddRange(FenceAround(t, plot, w, h, Street));
                    }
                }
                foreach (int t in Parcels.TilesIn(block.polygon, block.holes, w, h)) if (Open(t) && use[t] == Use.NONE) use[t] = Use.GREEN;
                plans.Add(new BlockPlan { blockId = block.id, wanted = wanted, placed = placed });
            }
            done(new IsoLayout { houses = houses, use = use, fences = fences, blocks = plans, cars = cars });
        }

        /// <summary>
        /// A strip of yard beside a house, from level with its front out to the
        /// street (on whichever side has room), or null. Ordered from the house out.
        /// </summary>
        static List<int> Driveway(House house, List<int> yard, int w, int h, Func<int, int, bool> street)
        {
            var (fx, fy) = Grid.DIRS4[(int)house.facing];
            int lx = -fy, ly = fx;
            var mine = new HashSet<int>(yard);
            int lo = int.MaxValue, hi = int.MinValue, front = int.MinValue;
            foreach (var t in house.tiles)
            {
                int lat = t.x * lx + t.y * ly;
                lo = Math.Min(lo, lat);
                hi = Math.Max(hi, lat);
                front = Math.Max(front, t.x * fx + t.y * fy);
            }
            List<int> best = null;
            foreach (int lat in new[] { hi + 1, lo - 1 })
            {
                var run = new List<int>();
                bool reaches = false;
                for (int f = front - 1; f <= front + 8; f++)
                {
                    int x = f * fx + lat * lx, y = f * fy + lat * ly;
                    if (!Grid.InBounds(x, y, w, h)) break;
                    if (street(x, y))
                    {
                        reaches = true;
                        break;
                    }
                    int i = Grid.Index(x, y, w);
                    if (!mine.Contains(i))
                    {
                        // Off the lot: fine if the street is just beyond (the kerb's own tile).
                        int nx = x + fx, ny = y + fy;
                        reaches = run.Count > 0 && Grid.InBounds(nx, ny, w, h) && street(nx, ny);
                        break;
                    }
                    run.Add(i);
                }
                if (reaches && run.Count >= 2 && (best == null || run.Count > best.Count)) best = run;
            }
            return best;
        }

        static bool Touches(int t, List<TilePos> footprint, int w)
        {
            int x = t % w, y = t / w;
            foreach (var p in footprint) if (Math.Abs(p.x - x) <= 1 && Math.Abs(p.y - y) <= 1) return true;
            return false;
        }

        /// <summary>How far in front of the house's front a tile is (0 or less: level with it or behind).</summary>
        static double FrontDistance(int t, House house, int w) => -BackDistance(t, house, w);

        /// <summary>A share of a car park's bays the town draws a car in anyway.</summary>
        const double CAR_PARK_SCENERY = 0.25;

        /// <summary>How the cars in a car park stand: square to the street it's entered from.</summary>
        public static double CarParkAngle(TownModel model, Lot lot)
        {
            int e = -1;
            foreach (var c in model.carParks) if (c.lotId == lot.id) e = c.edgeId;
            if (e < 0 || e >= model.roads.edges.Count) return 0;
            var pts = model.roads.edges[e].points;
            var mid = Geo.PolygonCentroid(lot.polygon);
            // The road's direction near the lot, turned a quarter: nose in from the street.
            int k = 0;
            double bestD = double.PositiveInfinity;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                double d = Geo.Dist(mid, new Vec2((pts[i].x + pts[i + 1].x) / 2, (pts[i].y + pts[i + 1].y) / 2));
                if (d < bestD)
                {
                    bestD = d;
                    k = i;
                }
            }
            if (pts.Count < 2) return 0;
            double a = DetMath.Atan2(pts[k + 1].y - pts[k].y, pts[k + 1].x - pts[k].x) + Math.PI / 2;
            // Snapped to the grid: the bays are tiles.
            return Math.Round(a / (Math.PI / 2)) * (Math.PI / 2);
        }

        public static HouseStyle StyleOf(BuildingKind k) => k switch
        {
            BuildingKind.House => HouseStyle.House,
            BuildingKind.Shop => HouseStyle.Shop,
            BuildingKind.Supermarket => HouseStyle.Shop,
            BuildingKind.PetrolStation => HouseStyle.Shop,
            BuildingKind.Workshop => HouseStyle.Workshop,
            BuildingKind.Church => HouseStyle.Church,
            _ => HouseStyle.Hall,
        };

        public static string StyleName(HouseStyle s) => s.ToString().ToLowerInvariant();

        static double BackDistance(int t, House house, int w)
        {
            var (fx, fy) = Grid.DIRS4[(int)house.facing];
            double best = double.PositiveInfinity;
            foreach (var p in house.tiles) best = Math.Min(best, -((t % w) - p.x) * fx - (t / w - p.y) * fy);
            return best;
        }

        /// <summary>How far in from its tile's edge a yard's fence stands.</summary>
        public const double FENCE_INSET = 0.05;

        /// <summary>A fence's line on the map, its west or north end first, what's cut off its ends left off.</summary>
        public static (Vec2 a, Vec2 b) FenceLine(Fence f)
        {
            double lo = f.cut0, hi = 1 - f.cut1;
            return f.side switch
            {
                Facing.N => (new Vec2(f.x + lo, f.y + FENCE_INSET), new Vec2(f.x + hi, f.y + FENCE_INSET)),
                Facing.S => (new Vec2(f.x + lo, f.y + 1 - FENCE_INSET), new Vec2(f.x + hi, f.y + 1 - FENCE_INSET)),
                Facing.W => (new Vec2(f.x + FENCE_INSET, f.y + lo), new Vec2(f.x + FENCE_INSET, f.y + hi)),
                _ => (new Vec2(f.x + 1 - FENCE_INSET, f.y + lo), new Vec2(f.x + 1 - FENCE_INSET, f.y + hi)),
            };
        }

        static List<Fence> FenceAround(int t, HashSet<int> own, int w, int h, Func<int, int, bool> street)
        {
            int x = t % w;
            int y = (t - x) / w;
            var o = new List<Fence>();
            for (int k = 0; k < 4; k++)
            {
                var (dx, dy) = Grid.DIRS4[k];
                int nx = x + dx, ny = y + dy;
                if (own.Contains(Grid.Index(nx, ny, w)) && Grid.InBounds(nx, ny, w, h)) continue;
                if (street(nx, ny)) continue;
                o.Add(new Fence { x = x, y = y, side = FACINGS[k] });
            }
            return o;
        }

        /// <summary>Roads with an end no other road meets (cul-de-sacs and the map-edge stubs).</summary>
        public static HashSet<int> DeadEnds(IReadOnlyList<RoadStroke> roads)
        {
            var degree = new Dictionary<int, int>();
            foreach (var r in roads)
                foreach (int n in new[] { r.from, r.to })
                    degree[n] = (degree.TryGetValue(n, out int d) ? d : 0) + 1;
            var o = new HashSet<int>();
            for (int i = 0; i < roads.Count; i++)
                if (degree[roads[i].from] == 1 || degree[roads[i].to] == 1) o.Add(i);
            return o;
        }

        /// <summary>A small deterministic hash-based random in 0..1.</summary>
        public static double Hash(int seed, int k)
        {
            unchecked
            {
                uint x = ((uint)seed + 0x9e3779b9u) * 0x85ebca6bu ^ ((uint)k + 0x7f4a7c15u) * 0xc2b2ae35u;
                x ^= x >> 15;
                x *= 0x2c1b3c6du;
                x ^= x >> 12;
                return x / 4294967296.0;
            }
        }

        /// <summary>Cars along the parking lanes, now and then, kept clear of driveways, bridges, bends, corners and bulbs.</summary>
        static List<ParkedCar> ParkCars(TownModel model, List<RoadStroke> roads, byte[] use)
        {
            var cars = new List<ParkedCar>();
            int w = model.width;
            var kerb = new KerbRule(roads, Raster.Bulbs(model.roads.edges), Raster.BulbRadius(model.@params));
            bool ByDriveway(Vec2 p)
            {
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = (int)Math.Floor(p.x) + dx, y = (int)Math.Floor(p.y) + dy;
                        if (Grid.InBounds(x, y, w, model.height) && use[Grid.Index(x, y, w)] == Use.DRIVEWAY) return true;
                    }
                return false;
            }
            for (int n = 0; n < roads.Count && cars.Count < MAX_STREET_PARKED; n++)
            {
                var r = roads[n];
                if (r.kind == RoadKind.Path) continue;
                double chance = r.kind == RoadKind.Main ? 0.18 : 0.3;
                int seed = n + 1000;
                double total = 0;
                for (int k2 = 1; k2 < r.points.Count; k2++) total += Geo.Dist(r.points[k2], r.points[k2 - 1]);
                int k = 0;
                for (double s = 2.5; s < total - 2.5; s += 2.6)
                {
                    if (Hash(seed, k++) > chance) continue;
                    var pts = Geo.SubPolyline(r.points, s, s + 0.2);
                    if (pts.Count < 2) continue;
                    var a = pts[0];
                    var b = pts[pts.Count - 1];
                    double len = Geo.Dist(a, b);
                    if (len == 0) len = 1;
                    double tx = (b.x - a.x) / len;
                    double ty = (b.y - a.y) / len;
                    int side = Hash(seed, k++) < 0.5 ? 1 : -1;
                    double off = r.width / 2 + PARKING / 2;
                    var p = new Vec2(a.x + ty * off * side, a.y - tx * off * side);
                    if (IsWaterTile(model, p) || IsWaterTile(model, a) || ByDriveway(p) || !kerb.Clear(n, s, p)) continue;
                    cars.Add(new ParkedCar { x = p.x, y = p.y, angle = DetMath.Atan2(ty, tx), variant = (int)Math.Floor(Hash(seed, k++) * 1000) });
                }
            }
            return cars;
        }

        static bool IsWaterTile(TownModel model, Vec2 p)
        {
            int x = (int)Math.Floor(p.x), y = (int)Math.Floor(p.y);
            if (!Grid.InBounds(x, y, model.width, model.height)) return false;
            return Terrain.IsWater(model.tiles.terrain[Grid.Index(x, y, model.width)]);
        }

        static List<LayoutBridge> FindBridges(TownModel model, List<RoadStroke> roads)
        {
            var o = new List<LayoutBridge>();
            foreach (var r in roads)
            {
                var samples = Geo.SamplePolyline(r.points, 0.2);
                int start = -1;
                for (int k = 0; k <= samples.Count; k++)
                {
                    bool wet = k < samples.Count && IsWaterTile(model, samples[k]);
                    if (wet && start < 0) start = k;
                    if (!wet && start >= 0)
                    {
                        double a = Math.Max(0, Geo.ArcPosition(samples[start], r.points) - 0.6);
                        double b = Geo.ArcPosition(samples[k - 1], r.points) + 0.6;
                        var points = Geo.SubPolyline(r.points, a, b);
                        if (points.Count >= 2) o.Add(new LayoutBridge { kind = r.kind, points = points, width = r.width });
                        start = -1;
                    }
                }
            }
            return o;
        }

        /// <summary>How far a bridge's side walls stand out past its sidewalks, how thick its parapets are, and how far in from the walls their middles (tiles).</summary>
        public const double BRIDGE_MARGIN = 0.25, PARAPET = 0.12, PARAPET_INSET = 0.07;
        /// <summary>The shortest stretch of parapet left standing between two streets it stops short of (tiles).</summary>
        const double SHORTEST_PARAPET = 0.3;

        /// <summary>How far each side wall of a bridge stands from its middle.</summary>
        public static double BridgeHalf(LayoutBridge br) => br.width / 2 + PARKING + SIDEWALK + BRIDGE_MARGIN;

        /// <summary>
        /// The stretches of a bridge's middle line along which each side (+1 left, -1 right) gets its wall and parapet:
        /// all of it, but where a side would stand on another street (its carriageway or sidewalk), as one meeting
        /// it at the water's edge or crossing it on the bridge, which it stops short of instead of walling off.
        /// </summary>
        public static List<(List<Vec2> run, int side)> BridgeSides(LayoutBridge br, Kerbs kerbs)
        {
            const double STEP = 0.1;
            var o = new List<(List<Vec2>, int)>();
            double half = BridgeHalf(br), length = Geo.PolylineLength(br.points);
            int n = Math.Max(1, (int)Math.Ceiling(length / STEP));
            double step = length / n;
            foreach (int side in new[] { 1, -1 })
            {
                int start = -1;
                for (int k = 0; k <= n + 1; k++)
                {
                    bool clear = k <= n && SideClear(br.points, k * step, side, half, kerbs);
                    if (clear && start < 0) start = k;
                    if (clear || start < 0) continue;
                    // A cut end backs off a step, so the wall stops short of the street rather than at its sidewalk's edge.
                    double from = start == 0 ? 0 : (start + 1) * step, to = k == n + 1 ? length : (k - 2) * step;
                    if (to - from >= SHORTEST_PARAPET) o.Add((Geo.SubPolyline(br.points, from, to), side));
                    start = -1;
                }
            }
            return o;
        }

        /// <summary>
        /// Whether a bridge's side, `at` along its middle line, keeps off every street: both faces of its parapet (the
        /// wall's is the outer), offset as OffsetPolyline does. Its own street's sidewalk ends short of the inner face,
        /// so a face nearer a street than a sidewalk reaches is on another's.
        /// </summary>
        static bool SideClear(IReadOnlyList<Vec2> line, double at, int side, double half, Kerbs kerbs)
        {
            double length = Geo.PolylineLength(line);
            var p = Geo.PolylinePointAt(line, at);
            var a = Geo.PolylinePointAt(line, Math.Max(0, at - 0.1));
            var b = Geo.PolylinePointAt(line, Math.Min(length, at + 0.1));
            double tx = b.x - a.x, ty = b.y - a.y, len = Numbers.Hypot(tx, ty);
            if (len < 1e-9) return true;
            tx /= len;
            ty /= len;
            foreach (double d in new[] { half, half - PARAPET_INSET - PARAPET / 2 })
                if (kerbs.Edge(p.x + ty * d * side, p.y - tx * d * side) < Kerbs.REACH) return false;
            return true;
        }

        /// <summary>A polyline shifted sideways by d (positive = left of travel direction in y-down space).</summary>
        public static List<Vec2> OffsetPolyline(IReadOnlyList<Vec2> pts, double d)
        {
            var o = new List<Vec2>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[Math.Max(0, i - 1)];
                var b = pts[Math.Min(pts.Count - 1, i + 1)];
                double tx = b.x - a.x;
                double ty = b.y - a.y;
                double len = Numbers.Hypot(tx, ty);
                if (len == 0 || double.IsNaN(len)) len = 1;
                tx /= len;
                ty /= len;
                o.Add(new Vec2(pts[i].x + ty * d, pts[i].y - tx * d));
            }
            return RemoveLoops(o, Math.Max(2, Math.Abs(d) * 8));
        }

        /// <summary>
        /// Cut out the little loops a polyline ties in itself (shifted to the inside
        /// of a bend tighter than the shift, it crosses back over itself): each runs
        /// from the crossing straight on. Only loops up to `longest` round.
        /// </summary>
        public static List<Vec2> RemoveLoops(List<Vec2> pts, double longest)
        {
            var o = new List<Vec2>(pts);
            for (int i = 0; i + 1 < o.Count; i++)
            {
                double round = 0;
                for (int j = i + 1; j + 1 < o.Count; j++)
                {
                    round += Geo.Dist(o[j - 1], o[j]);
                    if (round > longest) break;
                    if (j < i + 2) continue;
                    var hit = Geo.SegmentIntersection(o[i], o[i + 1], o[j], o[j + 1]);
                    if (hit == null) continue;
                    o.RemoveRange(i + 1, j - i);
                    o.Insert(i + 1, hit.Value.point);
                    break;
                }
            }
            return o;
        }

        /// <summary>
        /// A line offset to the inside of a tight bend crosses itself (a little loop where two main roads run side by
        /// side): cut out at the crossing, so the sidewalk turns the corner there.
        /// </summary>
        static List<Vec2> Unloop(List<Vec2> points)
        {
            for (int i = 0; i + 1 < points.Count; i++)
                // The last crossing with this segment: the whole loop goes, however many turns it took.
                for (int j = points.Count - 2; j >= i + 2; j--)
                {
                    var hit = Geo.SegmentIntersection(points[i], points[i + 1], points[j], points[j + 1]);
                    if (hit == null) continue;
                    var o = new List<Vec2>(points.Count);
                    for (int k = 0; k <= i; k++) o.Add(points[k]);
                    o.Add(hit.Value.point);
                    for (int k = j + 1; k < points.Count; k++) o.Add(points[k]);
                    points = o;
                    break;
                }
            return points;
        }

        static IEnumerable<string> SidewalkNetworkOf(List<RoadStroke> roads, List<Bulb> bulbs, double bulbRadius, List<(int node, Vec2 at, double radius)> rings, Action<SidewalkNetwork> done)
        {
            // Round a roundabout, the sidewalk keeps out past its ring's asphalt as it does beside a street.
            double RoundRing(double radius) => radius + Markings.RING_OUT + SIDEWALK / 2;
            // Where each street's sidewalks meet the sidewalk round a ring: by its node, each (point, road).
            var ringMeets = new Dictionary<int, List<(Vec2 at, int road)>>();
            var net = new SidewalkNetwork();
            // Round a bulb, the sidewalk keeps the distance it keeps beside a street from its asphalt.
            double roundBulb = bulbRadius + PARKING + SIDEWALK / 2;
            Bulb? BulbAt(int road, bool atEnd)
            {
                foreach (var b in bulbs) if (b.edge == road && b.atEnd == atEnd) return b;
                return null;
            }
            // Where each street's sidewalks meet the ring round its bulb, by (road, at its end, side).
            var meets = new Dictionary<(int, bool, int), Vec2>();
            var lines = new List<(List<Vec2> points, int side, int road)>();
            double widest = 0;
            for (int road = 0; road < roads.Count; road++)
            {
                var r = roads[road];
                if (r.kind == RoadKind.Path) continue;
                widest = Math.Max(widest, r.width);
                double d = r.width / 2 + PARKING + SIDEWALK / 2;
                // Inside a bend tighter than the sidewalk is far out, the offset line folds back over the road: what's
                // left of the fold, nearer the road's middle than the sidewalk, goes.
                foreach (int side in new[] { 1, -1 })
                {
                    var line = Unloop(OffsetPolyline(r.points, d * side));
                    var kept = line.FindAll(q => Geo.DistToPolyline(q, r.points) > d - 0.05);
                    lines.Add((kept.Count >= 2 ? kept : line, side, road));
                }
            }
            // Each sidewalk stops at the corner, where it meets the sidewalk of a
            // street joining at that junction, rather than running on into the road.
            for (int i = 0; i < lines.Count; i++)
            {
                if (i % SIDEWALKS_A_STEP == SIDEWALKS_A_STEP - 1) yield return "/sidewalks";
                var (points, side, road) = lines[i];
                var at = ArcPositions(points);
                double length = at[at.Count - 1];
                // Half the road, but on a short one at least as far as the corner itself.
                double reachIn = Math.Min(Math.Max(length / 2, widest + PARKING * 2 + SIDEWALK), CORNER_TRIM);
                double from = 0, to = length;
                for (int j = 0; j < lines.Count; j++)
                {
                    var other = lines[j];
                    if (other.road == road) continue;
                    var ro = roads[other.road];
                    bool atStart = ro.from == roads[road].from || ro.to == roads[road].from;
                    bool atEnd = ro.from == roads[road].to || ro.to == roads[road].to;
                    if (!atStart && !atEnd) continue;
                    for (int k = 0; k + 1 < points.Count; k++)
                    {
                        if (at[k] > reachIn && at[k + 1] < length - reachIn) continue;
                        for (int m = 0; m + 1 < other.points.Count; m++)
                        {
                            var hit = Geo.SegmentIntersection(points[k], points[k + 1], other.points[m], other.points[m + 1]);
                            if (hit == null) continue;
                            double sAt = at[k] + (at[k + 1] - at[k]) * hit.Value.t;
                            if (atStart && sAt <= reachIn) from = Math.Max(from, sAt);
                            if (atEnd && sAt >= length - reachIn) to = Math.Min(to, sAt);
                        }
                    }
                }
                // Into a cul-de-sac, only as far as the sidewalk round its bulb.
                var startBulb = BulbAt(road, false);
                var endBulb = BulbAt(road, true);
                double bulbFrom = startBulb != null ? LeaveCircle(points, at, startBulb.Value.at, roundBulb, false) : 0;
                double bulbTo = endBulb != null ? LeaveCircle(points, at, endBulb.Value.at, roundBulb, true) : length;
                from = Math.Max(from, bulbFrom);
                to = Math.Min(to, bulbTo);
                // Into a roundabout, only as far as the sidewalk round its ring.
                int ringFrom = -1, ringTo = -1;
                foreach (var (node, c, radius) in rings)
                {
                    if (roads[road].from == node) { double f = LeaveCircle(points, at, c, RoundRing(radius), false); if (f >= from) { from = f; ringFrom = node; } }
                    if (roads[road].to == node) { double t = LeaveCircle(points, at, c, RoundRing(radius), true); if (t <= to) { to = t; ringTo = node; } }
                }
                if (to <= from) continue;
                var trimmed = from > 0 || to < length ? Geo.SubPolyline(points, from, to) : points;
                if (trimmed.Count < 2) continue;
                var tat = ArcPositions(trimmed);
                if (!(tat[tat.Count - 1] > 0.5)) continue;
                net.paths.Add(new SidewalkPath { points = trimmed, at = tat, side = side, road = road });
                if (startBulb != null && from == bulbFrom) meets[(road, false, side)] = trimmed[0];
                if (endBulb != null && to == bulbTo) meets[(road, true, side)] = trimmed[trimmed.Count - 1];
                void RingMeet(int node, Vec2 p)
                {
                    if (!ringMeets.TryGetValue(node, out var l)) ringMeets[node] = l = new List<(Vec2, int)>();
                    l.Add((p, road));
                }
                if (ringFrom >= 0) RingMeet(ringFrom, trimmed[0]);
                if (ringTo >= 0) RingMeet(ringTo, trimmed[trimmed.Count - 1]);
            }
            // And the sidewalk round each roundabout: an arc round each corner, from one street's sidewalk to the next
            // street's (the walk over a street's mouth is a crossing, joined below like any other).
            foreach (var (node, c, radius) in rings)
            {
                if (!ringMeets.TryGetValue(node, out var ms) || ms.Count < 2) continue;
                double r = RoundRing(radius);
                var round = ms.ConvertAll(q => (q.at, q.road, angle: DetMath.Atan2(q.at.y - c.y, q.at.x - c.x)));
                round.Sort((a, b) => a.angle != b.angle ? a.angle.CompareTo(b.angle) : a.road.CompareTo(b.road));
                for (int k = 0; k < round.Count; k++)
                {
                    var a = round[k];
                    var b = round[(k + 1) % round.Count];
                    // Between two sidewalks of one street is its mouth, not a corner.
                    if (a.road == b.road) continue;
                    double a0 = a.angle, a1 = b.angle;
                    while (a1 <= a0) a1 += Math.PI * 2;
                    if (a1 - a0 > Math.PI * 1.5) continue;
                    int steps = Math.Max(2, (int)Math.Ceiling((a1 - a0) * r / 0.3));
                    var arc = new List<Vec2> { a.at };
                    for (int q = 1; q < steps; q++)
                    {
                        double t = a0 + (a1 - a0) * q / steps;
                        arc.Add(new Vec2(c.x + DetMath.Cos(t) * r, c.y + DetMath.Sin(t) * r));
                    }
                    arc.Add(b.at);
                    net.paths.Add(new SidewalkPath { points = arc, at = ArcPositions(arc), side = 1, road = a.road });
                }
            }
            // And the sidewalk round each bulb, from one side of its street the long way to the other.
            foreach (var b in bulbs)
            {
                var r = roads[b.edge];
                double length = Geo.PolylineLength(r.points);
                var mouth = Geo.SubPolyline(r.points, b.atEnd ? Math.Max(0, length - roundBulb) : 0, b.atEnd ? length : Math.Min(length, roundBulb));
                var towardStreet = b.atEnd ? mouth[0] : mouth[mouth.Count - 1];
                double street = DetMath.Atan2(towardStreet.y - b.at.y, towardStreet.x - b.at.x);
                // From where the street's sidewalks meet the ring (or would, were the street straight).
                double beside = Math.Min(roundBulb, r.width / 2 + PARKING + SIDEWALK / 2);
                double gap = DetMath.Atan2(beside, Math.Sqrt(roundBulb * roundBulb - beside * beside));
                double AngleOf(int side, double guess)
                {
                    if (!meets.TryGetValue((b.edge, b.atEnd, side), out var q)) return guess;
                    double a = DetMath.Atan2(q.y - b.at.y, q.x - b.at.x);
                    while (a < street) a += Math.PI * 2;
                    while (a >= street + Math.PI * 2) a -= Math.PI * 2;
                    return a;
                }
                // The sidewalk on a street's left (side 1) meets the ring clockwise of the
                // street in y-down space when it leaves the bulb, anticlockwise arriving.
                int first = b.atEnd ? 1 : -1;
                double a0 = AngleOf(first, street + gap);
                double a1 = AngleOf(-first, street + Math.PI * 2 - gap);
                if (!(a1 > a0)) (a0, a1) = (street + gap, street + Math.PI * 2 - gap);
                var ring = new List<Vec2>();
                int steps = Math.Max(8, (int)Math.Ceiling((a1 - a0) * roundBulb / 0.3));
                for (int k = 0; k <= steps; k++)
                {
                    double a = a0 + (a1 - a0) * k / steps;
                    ring.Add(new Vec2(b.at.x + DetMath.Cos(a) * roundBulb, b.at.y + DetMath.Sin(a) * roundBulb));
                }
                // Exactly onto the sidewalks' ends.
                if (meets.TryGetValue((b.edge, b.atEnd, first), out var m0)) ring[0] = m0;
                if (meets.TryGetValue((b.edge, b.atEnd, -first), out var m1)) ring[ring.Count - 1] = m1;
                net.paths.Add(new SidewalkPath { points = ring, at = ArcPositions(ring), side = 1, road = b.edge });
            }
            var ends = new List<Vec2>();
            foreach (var p in net.paths)
            {
                ends.Add(p.points[0]);
                ends.Add(p.points[p.points.Count - 1]);
            }
            // Far enough to cross the mouth of the widest street at a junction.
            double reach = Math.Max(2.6, widest + 2 * PARKING + SIDEWALK + 0.5);
            // Which way you're going arriving at an end, and leaving from one along its sidewalk.
            Vec2 Unit(Vec2 a, Vec2 b)
            {
                double l = Geo.Dist(a, b);
                return l < 1e-9 ? new Vec2(0, 0) : new Vec2((b.x - a.x) / l, (b.y - a.y) / l);
            }
            Vec2 Arriving(int e)
            {
                var pts = net.paths[e >> 1].points;
                return (e & 1) == 0 ? Unit(pts[1], pts[0]) : Unit(pts[pts.Count - 2], pts[pts.Count - 1]);
            }
            Vec2 Leaving(int e) => new Vec2(-Arriving(e).x, -Arriving(e).y);
            // The roads meeting at the junction either end is at.
            int NodeAt(int e)
            {
                var r = roads[net.paths[e >> 1].road];
                return (e & 1) == 0 ? r.from : r.to;
            }
            // The streets (not paths) meeting at each junction, in order.
            var roadsAtNode = new Dictionary<int, List<int>>();
            void Meets(int node, int rd)
            {
                if (!roadsAtNode.TryGetValue(node, out var l)) roadsAtNode[node] = l = new List<int>();
                if (l.Count == 0 || l[l.Count - 1] != rd) l.Add(rd);
            }
            for (int rd = 0; rd < roads.Count; rd++)
            {
                if (roads[rd].kind == RoadKind.Path) continue;
                Meets(roads[rd].from, rd);
                Meets(roads[rd].to, rd);
            }
            List<int> RoadsAt(int a, int b)
            {
                var o = new List<int>();
                if (roadsAtNode.TryGetValue(NodeAt(a), out var la)) o.AddRange(la);
                if (NodeAt(b) != NodeAt(a) && roadsAtNode.TryGetValue(NodeAt(b), out var lb)) foreach (int rd in lb) if (!o.Contains(rd)) o.Add(rd);
                return o;
            }
            double Dot(Vec2 a, Vec2 b) => a.x * b.x + a.y * b.y;
            // The ends by cell (a cell as wide as the reach), so each end looks only at those in the cells round
            // it, in the order it would have come to them going through them all.
            var cells = new Dictionary<(long, long), List<int>>();
            (long, long) CellOf(Vec2 p) => ((long)Math.Floor(p.x / reach), (long)Math.Floor(p.y / reach));
            for (int j = 0; j < ends.Count; j++)
            {
                var c = CellOf(ends[j]);
                if (!cells.TryGetValue(c, out var inCell)) cells[c] = inCell = new List<int>();
                inCell.Add(j);
            }
            var candidates = new List<int>();
            for (int i = 0; i < ends.Count; i++)
            {
                if (i % CORNERS_A_STEP == CORNERS_A_STEP - 1) yield return "/corners";
                var near = new List<int>();
                var arrive = Arriving(i);
                candidates.Clear();
                var (cx, cy) = CellOf(ends[i]);
                for (long dy = -1; dy <= 1; dy++)
                    for (long dx = -1; dx <= 1; dx++)
                        if (cells.TryGetValue((cx + dx, cy + dy), out var inCell)) candidates.AddRange(inCell);
                candidates.Sort();
                foreach (int j in candidates)
                {
                    if (j == i || j >> 1 == i >> 1 || Geo.Dist(ends[i], ends[j]) >= reach) continue;
                    // Round a corner or straight on across a junction, never doubling back.
                    var leave = Leaving(j);
                    if (Dot(arrive, leave) < TURN_BACK) continue;
                    if (Geo.Dist(ends[i], ends[j]) > 0.3 && (Dot(arrive, Unit(ends[i], ends[j])) < TURN_BACK || Dot(Unit(ends[i], ends[j]), leave) < TURN_BACK)) continue;
                    // Over a street only straight across it (the mouth of a side street),
                    // never slantwise along one, from one side of it to the other.
                    bool crosses = false, slantwise = false;
                    foreach (int rd in RoadsAt(i, j))
                    {
                        var pts = roads[rd].points;
                        for (int k = 0; k + 1 < pts.Count; k++)
                        {
                            if (Geo.SegmentIntersection(ends[i], ends[j], pts[k], pts[k + 1]) == null) continue;
                            crosses = true;
                            if (Math.Abs(Dot(Unit(ends[i], ends[j]), Unit(pts[k], pts[k + 1]))) > SLANTWISE) slantwise = true;
                        }
                    }
                    if (slantwise) continue;
                    if (crosses) net.crossings.Add(SidewalkNetwork.LinkKey(i, j));
                    near.Add(j);
                }
                net.links.Add(near);
            }
            done(net);
        }

        /// <summary>Sidewalks trimmed at their corners, and sidewalk ends joined to the ends near them, between one share of the work and the next.</summary>
        const int SIDEWALKS_A_STEP = 24, CORNERS_A_STEP = 400;

        /// <summary>
        /// How far along `points` (from its start, or back from its end) it last
        /// leaves the circle of radius r round c: the arc position there.
        /// </summary>
        static double LeaveCircle(List<Vec2> points, List<double> at, Vec2 c, double r, bool fromEnd)
        {
            int n = points.Count;
            for (int step = 0; step + 1 < n; step++)
            {
                int k = fromEnd ? n - 1 - step : step;
                int k2 = fromEnd ? k - 1 : k + 1;
                var a = points[k];
                var b = points[k2];
                if (Geo.Dist(b, c) < r) continue;
                // Where a (inside, or on the way out) to b crosses the circle.
                double dx = b.x - a.x, dy = b.y - a.y;
                double fx = a.x - c.x, fy = a.y - c.y;
                double qa = dx * dx + dy * dy, qb = 2 * (fx * dx + fy * dy), qc = fx * fx + fy * fy - r * r;
                double t = qa < 1e-12 ? 0 : (-qb + Math.Sqrt(Math.Max(0, qb * qb - 4 * qa * qc))) / (2 * qa);
                t = Math.Max(0, Math.Min(1, t));
                return at[k] + (at[k2] - at[k]) * t;
            }
            return fromEnd ? 0 : at[n - 1];
        }

        static List<double> ArcPositions(List<Vec2> points)
        {
            var at = new List<double> { 0 };
            for (int k = 1; k < points.Count; k++) at.Add(at[k - 1] + Geo.Dist(points[k], points[k - 1]));
            return at;
        }
    }

    /// <summary>
    /// Where a car may stand parked at the kerb: on a straight, clear of every junction's corner and every
    /// cul-de-sac's bulb. Layout's parked cars and the town's kerb spots (RoadNet) both ask it, so a car the town
    /// draws and a car that parks stand only where the other might.
    /// </summary>
    public sealed class KerbRule
    {
        /// <summary>Half a parked car's length (tiles): its nose and tail are kept clear, not only its middle.</summary>
        public const double HALF_CAR = 0.6;
        /// <summary>
        /// How far a parked car keeps back from another road beyond that road's own parking lane and sidewalk: a
        /// crosswalk's width, so no car stands in the corner's curve or across where people cross (tiles).
        /// </summary>
        public const double CORNER_CLEAR = 0.8;
        /// <summary>The road may turn no more than this under a parked car (the cosine between its headings anywhere
        /// from a tile behind the car's middle to a tile ahead: about 18°), or the car's on a bend, its tail or nose
        /// out in the lane.</summary>
        const double STRAIGHT_COS = 0.95;
        /// <summary>How far either side of a car's middle its road's heading is read for a bend (tiles).</summary>
        const double BEND_REACH = 1;
        /// <summary>Half the span a road's way is read across there (tiles).</summary>
        const double WAY_SPAN = 0.3;
        /// <summary>How far apart along the road its way is read for a bend (tiles).</summary>
        const double WAY_STEP = 0.25;

        readonly IReadOnlyList<RoadStroke> roads;
        readonly double[] minX, minY, maxX, maxY, keep;
        readonly IReadOnlyList<Bulb> bulbs;
        readonly double bulbKeep;
        /// <summary>How many roads meet at each node: where only two do, the one's just the other carried on.</summary>
        readonly Dictionary<int, int> degree = new Dictionary<int, int>();

        /// <param name="bulbs">The cul-de-sacs' bulbs (Raster.Bulbs); none if null.</param>
        /// <param name="bulbRadius">A bulb's asphalt's radius (Raster.BulbRadius).</param>
        public KerbRule(IReadOnlyList<RoadStroke> roads, IReadOnlyList<Bulb> bulbs, double bulbRadius)
        {
            this.roads = roads;
            this.bulbs = bulbs ?? new List<Bulb>();
            bulbKeep = bulbRadius + Layout.PARKING + Layout.SIDEWALK + HALF_CAR;
            int n = roads.Count;
            minX = new double[n];
            minY = new double[n];
            maxX = new double[n];
            maxY = new double[n];
            keep = new double[n];
            foreach (var r in roads)
                foreach (int node in new[] { r.from, r.to })
                    degree[node] = (degree.TryGetValue(node, out int d) ? d : 0) + 1;
            for (int i = 0; i < n; i++)
            {
                var r = roads[i];
                // A car's middle keeps this far from the road's line: its asphalt, parking lane and sidewalk (a
                // footpath's just its own width), a crosswalk more, and half the car.
                keep[i] = r.width / 2 + (r.kind == RoadKind.Path ? 0 : Layout.PARKING + Layout.SIDEWALK) + CORNER_CLEAR + HALF_CAR;
                minX[i] = minY[i] = double.PositiveInfinity;
                maxX[i] = maxY[i] = double.NegativeInfinity;
                foreach (var q in r.points)
                {
                    minX[i] = Math.Min(minX[i], q.x - keep[i]);
                    minY[i] = Math.Min(minY[i], q.y - keep[i]);
                    maxX[i] = Math.Max(maxX[i], q.x + keep[i]);
                    maxY[i] = Math.Max(maxY[i], q.y + keep[i]);
                }
            }
        }

        /// <summary>
        /// Whether a car may park at `p`, beside road `road` `s` tiles along it: the road straight under it, and
        /// the car clear of every other road (the junctions it's near, at either end or crossing) and every bulb.
        /// </summary>
        public bool Clear(int road, double s, Vec2 p)
        {
            // The road's way all along the car and a little either side, every pair of them close: a bend, or a
            // jog out and back (the same way either end, swerving between), both fail.
            var pts = roads[road].points;
            int n = (int)Math.Round(2 * BEND_REACH / WAY_STEP);
            var ways = new (double x, double y)[n + 1];
            for (int k = 0; k <= n; k++)
            {
                ways[k] = Way(pts, s - BEND_REACH + k * WAY_STEP);
                for (int j = 0; j < k; j++)
                    if (ways[j].x * ways[k].x + ways[j].y * ways[k].y < STRAIGHT_COS) return false;
            }
            for (int i = 0; i < roads.Count; i++)
            {
                if (i == road || Carries(road, i) || p.x < minX[i] || p.x > maxX[i] || p.y < minY[i] || p.y > maxY[i]) continue;
                if (Geo.DistToPolyline(p, roads[i].points) < keep[i]) return false;
            }
            foreach (var b in bulbs)
                if (Geo.Dist(p, b.at) < bulbKeep) return false;
            return true;
        }

        /// <summary>The road's way (a unit vector) `s` tiles along it, read across a short span; (1, 0) at none.</summary>
        static (double x, double y) Way(IReadOnlyList<Vec2> pts, double s)
        {
            var a = Geo.PolylinePointAt(pts, s - WAY_SPAN);
            var b = Geo.PolylinePointAt(pts, s + WAY_SPAN);
            double x = b.x - a.x, y = b.y - a.y, l = Math.Sqrt(x * x + y * y);
            return l < 1e-9 ? (1, 0) : (x / l, y / l);
        }

        /// <summary>Whether road `o` is road `r` carried on: they meet at a node no third road does (no junction).</summary>
        bool Carries(int r, int o)
        {
            var a = roads[r];
            var b = roads[o];
            foreach (int node in new[] { a.from, a.to })
                if ((node == b.from || node == b.to) && degree[node] == 2) return true;
            return false;
        }
    }
}

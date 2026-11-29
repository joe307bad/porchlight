// What makes walking down a street worth it: each house's front yard edged
// towards the street in its own way (a picket fence, a hedge, a flowering
// hedge, a brick or sandstone wall, an iron railing, a row of flower boxes, or
// left open), a stepping-stone path from its front door to the sidewalk with
// the mailbox beside it, shrubs along the front of the house, fire hydrants
// along the kerbs, the parks' ponds with their lilies and jets, the plaza's
// fountain and the yards' sheds. The models are Tools~/streets/furniture.py's
// and architecture.py's, and Kenney's shrubs, lilies and path stones.
//
// None of it is solid, and none of it draws from the town's own random stream
// (`{seed}::iso`): each house's choices come from Layout.Hash of its building,
// the rest from a stream of its own (`{seed}::dress`), so the trees, lamps and
// everything else stand exactly where they did. See docs/streetscape.md.

using System;
using System.Collections.Generic;
using System.Linq;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Model;
using UnityEngine;
using Grid = Porchlight.Core.Grid;

namespace Porchlight.Rendering
{
    public sealed partial class TownWorld
    {
        /// <summary>A building piece as placed (AddHouses): what it is, where, and how it's turned and stretched.</summary>
        sealed class Placed
        {
            public House house;
            public ModelLibrary.Model model;
            /// <summary>The placed model (Props.Place's holder), and how it was stretched.</summary>
            public GameObject shell;
            public double sx, sy, sz;
            /// <summary>Its shell's, piece's and room's index.</summary>
            public int index;
            public int variation;
            /// <summary>Which of its building's pieces it is, of how many (a long frontage is split into a row).</summary>
            public int k, split;
            /// <summary>Its box's middle (map), its length along the street and its depth back from it (tiles).</summary>
            public Vec2 at;
            public double len, depth;

            /// <summary>Out of its front, towards the street, and along its front (to the right, looking out).</summary>
            public Vec2 Out => Interiors.Outward(house.facing);
            public Vec2 Along => new Vec2(-Out.y, Out.x);

            /// <summary>A map point `lat` along its front from its middle and `fwd` out from its middle.</summary>
            public Vec2 Point(double lat, double fwd) => new Vec2(at.x + Along.x * lat + Out.x * fwd, at.y + Along.y * lat + Out.y * fwd);
        }

        readonly List<Placed> placedPieces = new List<Placed>();

        /// <summary>How tall the front yards' edges stand (tiles a metre: they're made in metres, and stretched to length).</summary>
        const double EDGE_SCALE = 0.3;
        /// <summary>How wide the gap in a front edge is for its path, either side of the door's middle.</summary>
        const double PATH_GAP = 0.2;
        const double PATH_WIDTH = 0.2;
        /// <summary>Tiles a metre of the streets' smaller furniture (a mailbox, a hydrant): a touch over the lamps', so they read.</summary>
        const double FURNITURE_SCALE = 0.22;
        const double HYDRANT_SPACING = 17;
        /// <summary>The plaza fountain's and a pond's size: tiles a metre of their models (furniture.py: FOUNTAIN_SPOUT, POND_WATER).</summary>
        const double FOUNTAIN_SCALE = 0.2, FOUNTAIN_SPOUT = 3.75, POND_SCALE = 0.243, POND_WATER = 0.16;
        /// <summary>Ponds stand this far apart at least, and a park gets one for each so many tiles of green.</summary>
        const double POND_SPACING = 12;
        const int GREEN_A_POND = 220;

        /// <summary>The parks' ponds' middles (PlanPonds), kept clear of trees.</summary>
        readonly List<Vec2> ponds = new List<Vec2>();

        bool IsStreet(int x, int y)
        {
            if (!Grid.InBounds(x, y, model.width, model.height)) return false;
            byte o = model.tiles.overlay[Grid.Index(x, y, model.width)];
            return o == Overlay.ROAD_MAIN || o == Overlay.ROAD_STREET;
        }

        /// <summary>The front doors' middles along a house's frontage (x for a house facing north or south, else y), from its pieces.</summary>
        List<double> FrontDoors(House house, List<Placed> pieces)
        {
            var o = new List<double>();
            foreach (var p in pieces)
                foreach (var d in rooms[p.index].doors) if (d.side == house.facing) o.Add((d.a0 + d.a1) / 2);
            return o;
        }

        /// <summary>
        /// Each house's front yard: its edge along the street, a path from each front door to it, a mailbox, and
        /// shrubs along the front of the house. A share of the houses a part.
        /// </summary>
        IEnumerable<int> AddFrontYards(Rng rng)
        {
            int w = model.width, h = model.height;
            var edges = Catalog.FRONT_EDGES.Select(n => library.Get(n)).ToArray();
            var mailboxes = Catalog.MAILBOXES.Select(n => library.Get(n)).ToArray();
            var path = library.Get(Catalog.FRONT_PATH);
            var shrubs = Catalog.SHRUBS.Select(n => library.Get(n)).ToArray();
            var flowers = Catalog.FLOWERS.Select(n => library.Get(n)).ToArray();
            var claimed = new HashSet<int>();
            // Each house's pieces, in the order they were placed.
            var houses = new List<House>();
            var piecesOf = new Dictionary<House, List<Placed>>();
            foreach (var p in placedPieces)
            {
                if (p.house.style != HouseStyle.House) continue;
                if (!piecesOf.TryGetValue(p.house, out var list)) piecesOf[p.house] = list = new List<Placed>();
                if (list.Count == 0) houses.Add(p.house);
                list.Add(p);
            }
            int n = 0;
            foreach (var house in houses)
            {
                if (++n % 60 == 0) yield return n / 60;
                var facing = house.facing;
                var (fx, fy) = Grid.DIRS4[(int)facing];
                int lx = -fy, ly = fx;
                int front = int.MinValue, lo = int.MaxValue, hi = int.MinValue;
                foreach (var t in house.tiles)
                {
                    front = Math.Max(front, t.x * fx + t.y * fy);
                    int lat = t.x * lx + t.y * ly;
                    lo = Math.Min(lo, lat);
                    hi = Math.Max(hi, lat);
                }
                // The yard's edge along the street: walking out from the front row, the last yard tile before a street.
                var edge = new List<Fence>();
                for (int lat = lo - 2; lat <= hi + 2; lat++)
                {
                    int last = -1;
                    for (int k = 1; k <= 6; k++)
                    {
                        int fc = front + k, x = fc * fx + lat * lx, y = fc * fy + lat * ly;
                        if (!Grid.InBounds(x, y, w, h)) break;
                        int i = Grid.Index(x, y, w);
                        if (layout.use[i] == Use.YARD && !claimed.Contains(i))
                        {
                            last = i;
                            continue;
                        }
                        if (last >= 0 && IsStreet(x, y))
                        {
                            claimed.Add(last);
                            edge.Add(new Fence { x = last % w, y = last / w, side = facing });
                        }
                        break;
                    }
                }
                if (edge.Count == 0) continue;
                bool alongX = facing == Facing.N || facing == Facing.S;
                var outward = Front(facing);
                var mine = piecesOf[house];
                var doors = FrontDoors(house, mine);
                // Which edge: by the house, so it's the same every time (-1: left open, a lawn to the sidewalk).
                double roll = Layout.Hash(house.buildingId, 41);
                int kind = roll < 0.14 ? -1 : roll < 0.34 ? 0 : roll < 0.5 ? 1 : roll < 0.58 ? 2 : roll < 0.68 ? 3 : roll < 0.76 ? 4 : roll < 0.88 ? 5 : 6;
                double line = double.NaN;
                foreach (var fe in kerbs.ClearOf(edge))
                {
                    var (a, b) = Layout.FenceLine(fe);
                    double a0 = alongX ? Math.Min(a.x, b.x) : Math.Min(a.y, b.y), a1 = alongX ? Math.Max(a.x, b.x) : Math.Max(a.y, b.y);
                    double at = alongX ? a.y : a.x;
                    line = at;
                    if (kind < 0) continue;
                    // Broken for each door's path.
                    var runs = new List<(double a0, double a1)> { (a0, a1) };
                    foreach (double c in doors)
                        runs = runs.SelectMany(r => c + PATH_GAP <= r.a0 || c - PATH_GAP >= r.a1
                            ? new[] { r } : new[] { (r.a0, c - PATH_GAP), (c + PATH_GAP, r.a1) }).ToList();
                    foreach (var (r0, r1) in runs)
                    {
                        if (r1 - r0 < 0.12) continue;
                        var m = edges[kind];
                        // Just inside the yard's edge (back off it by half its depth), facing the street.
                        double inset = m.size.z * EDGE_SCALE / 2 + 0.01;
                        Vec2 Pt(double along) => alongX ? new Vec2(along, at - outward.y * inset) : new Vec2(at - outward.x * inset, along);
                        double rot = DetMath.Atan2(outward.x, outward.y);
                        if (m.name == "props/flower-box")
                        {
                            // A row of flower boxes, each its own length, with gaps between.
                            int boxes = (int)Math.Floor((r1 - r0 + 0.08) / 0.5);
                            for (int b2 = 0; b2 < boxes; b2++)
                            {
                                double mid = r0 + (r1 - r0) * (b2 + 0.5) / boxes;
                                double s = 0.42 / m.size.x;
                                var p = Pt(mid);
                                Props.Place(m, props, p.x, p.y, rot, s, s, s);
                            }
                            continue;
                        }
                        var c2 = Pt((r0 + r1) / 2);
                        Props.Place(m, props, c2.x, c2.y, rot, (r1 - r0) / m.size.x, EDGE_SCALE, EDGE_SCALE);
                    }
                }
                if (double.IsNaN(line)) continue;
                // The house's front (its pieces' boxes' front edges), as a distance out along `outward`.
                double facade = double.NegativeInfinity;
                foreach (var p in mine) facade = Math.Max(facade, p.at.x * outward.x + p.at.y * outward.y + p.depth / 2);
                double edgeOut = alongX ? line * outward.y : line * outward.x;
                foreach (double c in doors)
                {
                    // A path of stepping stones from the door out to the edge's gap, and the mailbox beside it.
                    double length = edgeOut - facade + 0.1;
                    if (length < 0.15 || length > 6) continue;
                    double midOut = (facade + edgeOut) / 2;
                    var mid = alongX ? new Vec2(c, midOut * outward.y) : new Vec2(midOut * outward.x, c);
                    double heading = DetMath.Atan2(outward.x, outward.y);
                    Props.Place(path, props, mid.x, mid.y, heading, PATH_WIDTH / path.size.x, 1, length / path.size.z, 0.004, castShadows: false);
                    if (Layout.Hash(house.buildingId, 42) < 0.6)
                    {
                        var box = mailboxes[(int)(Layout.Hash(house.buildingId, 44) * mailboxes.Length)];
                        // In the edge's gap, beside the path, at the sidewalk.
                        double side = Layout.Hash(house.buildingId, 45) < 0.5 ? -1 : 1;
                        double back = edgeOut - 0.07, beside = (PATH_WIDTH / 2 + PATH_GAP) / 2 + 0.01;
                        var at = alongX ? new Vec2(c + side * beside, back * outward.y) : new Vec2(back * outward.x, c + side * beside);
                        Props.Place(box, props, at.x, at.y, heading, FURNITURE_SCALE, FURNITURE_SCALE, FURNITURE_SCALE);
                    }
                }
                // Shrubs along the front of the house, kept off its paths and its driveway, with flowers here and there.
                if (Layout.Hash(house.buildingId, 43) >= 0.72) continue;
                foreach (var p in mine)
                {
                    double outAt = p.depth / 2 + 0.17;
                    if (p.at.x * outward.x + p.at.y * outward.y + outAt > edgeOut - 0.16) continue;
                    double half = p.len / 2 - 0.12;
                    for (double lat = -half; lat <= half + 1e-6; lat += 0.3)
                    {
                        var at = p.Point(lat, outAt);
                        double along = alongX ? at.x : at.y;
                        if (doors.Any(c => Math.Abs(c - along) < PATH_GAP + 0.14)) continue;
                        int tx = (int)Math.Floor(at.x), ty = (int)Math.Floor(at.y);
                        if (!Grid.InBounds(tx, ty, w, h) || layout.use[Grid.Index(tx, ty, w)] != Use.YARD) continue;
                        if (rng.Chance(0.25))
                        {
                            var f = flowers[rng.Int(0, flowers.Length - 1)];
                            for (int k = 0; k < 2; k++) Props.Place(f, props, at.x + rng.Range(-0.08, 0.08), at.y + rng.Range(-0.08, 0.08), rng.Range(0, 6.3), 1.2, 1.2, 1.2, castShadows: false);
                            continue;
                        }
                        var b = shrubs[rng.Int(0, shrubs.Length - 1)];
                        double s = rng.Range(0.22, 0.3) / Math.Max(b.size.x, b.size.z);
                        Props.Place(b, props, at.x, at.y, rng.Range(0, Math.PI * 2), s, s * rng.Range(0.9, 1.25), s, castShadows: false);
                    }
                }
            }
        }

        /// <summary>A fire hydrant on the kerb every so often along each sidewalk, clear of the lamps.</summary>
        void AddHydrants()
        {
            var hydrant = library.Get(Catalog.HYDRANT);
            var placed = new List<Vec2>();
            for (int n = 0; n < layout.sidewalks.paths.Count; n++)
            {
                var path = layout.sidewalks.paths[n];
                double total = path.Length;
                for (double s = 4 + (n % 3) * 3; s < total - 2; s += HYDRANT_SPACING)
                {
                    if (Layout.Hash(n * 131 + (int)s, 61) > 0.55) continue;
                    int k = 1;
                    while (k < path.at.Count - 1 && path.at[k] < s) k++;
                    var a = path.points[k - 1];
                    var b = path.points[k];
                    double f = (s - path.at[k - 1]) / Math.Max(1e-6, path.at[k] - path.at[k - 1]);
                    var on = new Vec2(a.x + (b.x - a.x) * f, a.y + (b.y - a.y) * f);
                    double tl = Math.Max(1e-6, Numbers.Hypot(b.x - a.x, b.y - a.y));
                    var normal = new Vec2((b.y - a.y) / tl * path.side, -(b.x - a.x) / tl * path.side);
                    // On the kerb's side of the sidewalk (the lamps reach out over the road along -normal).
                    var at = new Vec2(on.x - normal.x * (Layout.SIDEWALK / 2 - 0.1), on.y - normal.y * (Layout.SIDEWALK / 2 - 0.1));
                    int tx = (int)Math.Floor(at.x), ty = (int)Math.Floor(at.y);
                    if (!Grid.InBounds(tx, ty, model.width, model.height)) continue;
                    int i = Grid.Index(tx, ty, model.width);
                    if (IsWaterTerrain(model.tiles.terrain[i]) || layout.use[i] == Use.HOUSE) continue;
                    if (OnAnyRoad(at, 0.04) || placed.Any(q => Geo.Dist(q, at) < 6)) continue;
                    if (lamps.Any(l => Math.Abs(l.x - at.x) < 0.9 && Math.Abs(l.y - at.y) < 0.9)) continue;
                    placed.Add(at);
                    Props.Place(hydrant, props, at.x, at.y, DetMath.Atan2(-normal.x, -normal.y), FURNITURE_SCALE, FURNITURE_SCALE, FURNITURE_SCALE);
                }
            }
        }

        /// <summary>
        /// Where the parks' ponds go: the middle of a five-by-five patch of open green (no park kit, no water, no
        /// road), one for each so many tiles of green, far apart. Their tiles are kept clear of trees (parkClear).
        /// </summary>
        void PlanPonds()
        {
            int w = model.width, h = model.height;
            bool Open(int x, int y)
            {
                if (!Grid.InBounds(x, y, w, h)) return false;
                int i = Grid.Index(x, y, w);
                if (model.foreign != null && model.foreign[i] != 0) return false;
                return layout.use[i] == Use.GREEN && model.tiles.overlay[i] == Overlay.NONE && model.tiles.terrain[i] == Terrain.GRASS && !parkClear.Contains(i);
            }
            int green = 0;
            var spots = new List<(int x, int y)>();
            for (int y = 2; y < h - 2; y++)
                for (int x = 2; x < w - 2; x++)
                {
                    if (!Open(x, y)) continue;
                    green++;
                    bool all = true;
                    for (int dy = -2; dy <= 2 && all; dy++)
                        for (int dx = -2; dx <= 2 && all; dx++)
                            all = Open(x + dx, y + dy);
                    if (all) spots.Add((x, y));
                }
            if (spots.Count == 0) return;
            int most = Math.Max(1, green / GREEN_A_POND);
            spots.Sort((a, b) => Layout.Hash(a.y * w + a.x, 47).CompareTo(Layout.Hash(b.y * w + b.x, 47)));
            foreach (var (x, y) in spots)
            {
                var c = new Vec2(x + 0.5, y + 0.5);
                if (ponds.Any(p => Geo.Dist(p, c) < POND_SPACING)) continue;
                ponds.Add(c);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        parkClear.Add(Grid.Index(x + dx, y + dy, w));
                if (ponds.Count >= most) break;
            }
        }

        /// <summary>The parks' ponds: the kerbed water, lily pads on it, reeds round it, and a jet in the middle.</summary>
        void AddPonds(Rng rng)
        {
            if (ponds.Count == 0) return;
            var pond = library.Get(Catalog.POND);
            var lilies = Catalog.LILIES.Select(n => library.Get(n)).ToArray();
            var reeds = new[] { library.Get("nature/grass_large"), library.Get("nature/plant_flatTall"), library.Get("nature/grass_leafsLarge") };
            double water = POND_WATER * POND_SCALE;
            double radius = pond.size.x * POND_SCALE / 2;
            foreach (var c in ponds)
            {
                Props.Place(pond, still, c.x, c.y, 0, POND_SCALE, POND_SCALE, POND_SCALE);
                for (int k = 0; k < 6; k++)
                {
                    double a = rng.Range(0, Math.PI * 2), r = rng.Range(0.35, radius - 0.35);
                    var l = lilies[rng.Int(0, lilies.Length - 1)];
                    double s = rng.Range(0.16, 0.26) / Math.Max(l.size.x, l.size.z);
                    Props.Place(l, props, c.x + Math.Cos(a) * r, c.y + Math.Sin(a) * r, rng.Range(0, 6.3), s, s * 0.5, s, water + 0.002, castShadows: false);
                }
                for (int k = 0; k < 7; k++)
                {
                    double a = k * Math.PI * 2 / 7 + rng.Range(-0.3, 0.3);
                    var m = reeds[rng.Int(0, reeds.Length - 1)];
                    double s = rng.Range(0.3, 0.42) / Math.Max(m.size.x, m.size.z);
                    Props.Place(m, props, c.x + Math.Cos(a) * (radius + 0.12), c.y + Math.Sin(a) * (radius + 0.12), rng.Range(0, 6.3), s, s * 1.3, s, castShadows: false);
                }
                Jet(Coords.Map(c.x, c.y, 0.5 * POND_SCALE), 1.25f, 9, 0.75f, 45, 0.045f);
            }
        }

        /// <summary>A jet of water spraying up from `at` (town terms) and falling back.</summary>
        void Jet(Vector3 at, float speed, float angle, float life, float rate, float size)
        {
            var spray = new GameObject("spray");
            spray.transform.SetParent(root.transform, false);
            spray.transform.localPosition = at;
            spray.transform.localRotation = Quaternion.Euler(-90, 0, 0);
            var ps = spray.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 1;
            main.loop = true;
            main.startLifetime = life;
            main.startSpeed = speed;
            main.startSize = size;
            main.gravityModifier = 0.32f;
            main.maxParticles = 300;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startColor = new Color(0.85f, 0.94f, 1f, 0.85f);
            var emission = ps.emission;
            emission.rateOverTime = rate;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = angle;
            shape.radius = 0.02f;
            spray.GetComponent<ParticleSystemRenderer>().sharedMaterial = Materials.Particles(Color.white);
            ps.Play();
        }

        /// <summary>A shed in a yard (architecture.py's, kit-textured): which of them, its colours and which way it faces, from its tile.</summary>
        void AddShedModel(Transform parent, int x, int y, bool turned)
        {
            int i = Grid.Index(x, y, model.width);
            var m = library.Get(Catalog.SHEDS[Layout.Hash(i, 51) < 0.62 ? 0 : 1]);
            int variation = (int)(Layout.Hash(i, 52) * Catalog.VariationCount(m.name));
            double rot = (turned ? Math.PI / 2 : 0) + (Layout.Hash(i, 53) < 0.5 ? Math.PI : 0);
            double s = 0.74 / Math.Max(m.size.x, m.size.z);
            Props.Place(m, parent, x + 0.5, y + 0.5, rot, s, s, s, variation: variation, windows: true);
        }

        /// <summary>The plaza's fountain (furniture.py's): tiered bowls over a wide basin, the spray from its top and water falling from its middle bowl.</summary>
        void AddFountain()
        {
            var well = model.landmarks.Find(l => l.kind == LandmarkKind.Well);
            if (well == null) return;
            fountainAt = new Vec2(Math.Floor(well.at.x) + 0.5, Math.Floor(well.at.y) + 0.5);
            var m = library.Get(Catalog.FOUNTAIN);
            Props.Place(m, still, fountainAt.x, fountainAt.y, 0, FOUNTAIN_SCALE, FOUNTAIN_SCALE, FOUNTAIN_SCALE);
            Jet(Coords.Map(fountainAt.x, fountainAt.y, FOUNTAIN_SPOUT * FOUNTAIN_SCALE), 1.35f, 16, 0.85f, 80, 0.05f);
            // Water spilling over the middle bowl's lip all round, into the basin.
            var spill = new GameObject("spill");
            spill.transform.SetParent(root.transform, false);
            spill.transform.localPosition = Coords.Map(fountainAt.x, fountainAt.y, 1.95 * FOUNTAIN_SCALE);
            spill.transform.localRotation = Quaternion.Euler(-90, 0, 0);
            var ps = spill.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 1;
            main.loop = true;
            main.startLifetime = 0.45f;
            main.startSpeed = 0.18f;
            main.startSize = 0.04f;
            main.gravityModifier = 0.5f;
            main.maxParticles = 300;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startColor = new Color(0.85f, 0.94f, 1f, 0.7f);
            var emission = ps.emission;
            emission.rateOverTime = 110;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 1.95f * (float)FOUNTAIN_SCALE;
            shape.radiusThickness = 0;
            spill.GetComponent<ParticleSystemRenderer>().sharedMaterial = Materials.Particles(Color.white);
            ps.Play();
        }
    }
}

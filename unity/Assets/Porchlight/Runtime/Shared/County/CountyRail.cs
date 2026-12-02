// Where the County Loop goes (docs/trains.md §4.2-4.3), worked out from the
// county alone: the public towns' boxes and gates and the highways between
// them. No town is grown for it, and no town knows about it: the line keeps
// to the countryside outside every town's box.
//
// The ground inside the ring of public highways (Porchlight to the East city,
// round the rim to the South and West cities, and back) is cut out on a grid,
// less what's within CLEAR_TOWN of a town or CLEAR_ROAD of a highway on that
// ring; a highway across the inside (Porchlight to the South city) isn't kept
// clear, so the line crosses it, on a bridge. The loop is the edge of what's
// left: round the inside of the county, just outside each town, beside its
// highways. Then at one gate of each town (the spread that keeps the stations
// furthest apart) it's made dead straight beside the highway for a platform,
// and its corners are rounded off as wide as the ground allows.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Model;
using Porchlight.Rail;

namespace Porchlight.County
{
    public static class CountyRail
    {
        /// <summary>The grid the ground is cut out on (tiles a cell).</summary>
        const double CELL = 2;
        /// <summary>The line's middle keeps this far from any public town's box (tiles)...</summary>
        public const double CLEAR_TOWN = 9;
        /// <summary>...and this far from the middle of a highway on the ring (tiles): a station's forecourt is between.</summary>
        public const double CLEAR_ROAD = 24;
        /// <summary>
        /// Room before a platform on its town's side (tiles), for the line to turn in off the town's edge, and
        /// straight on past its far end.
        /// </summary>
        public const double RUNOUT_IN = 20, RUNOUT_OUT = 10;
        /// <summary>A station's straight: platform and runouts.</summary>
        public const double STRAIGHT = RailLine.PLATFORM + RUNOUT_IN + RUNOUT_OUT;
        /// <summary>Corners are rounded to this radius where there's room (tiles).</summary>
        const double RADIUS = 60;
        /// <summary>A rounded corner may come this much closer to a town or a ring highway than the line's kept (tiles).</summary>
        const double GIVE = 4;
        /// <summary>Round a town's corner no tighter than this (tiles from the corner).</summary>
        const double CORNER = 24;
        const double SAMPLE = 0.75;
        /// <summary>A station's ground starts this far from its highway's middle (tiles): the highway draws the rest (RoadSpaces.DRAWN), less one to overlap.</summary>
        const double FORECOURT_FROM = CountyTerrain.FLAT - 3;

        static readonly Dictionary<string, RailLine> cache = new Dictionary<string, RailLine>();

        /// <summary>What a line's laid out from: the ground the highways in `roads` close in, its stations' towns, and more.</summary>
        sealed class Spec
        {
            public int index;
            public string name;
            /// <summary>Every box the line keeps clear of (towns, plots, the junction).</summary>
            public List<Space> towns = new List<Space>();
            /// <summary>Those that get a station.</summary>
            public HashSet<int> stops = new HashSet<int>();
            /// <summary>The highways that close the ground in (the ring) and cross it (chords).</summary>
            public List<Highway> roads = new List<Highway>();
            /// <summary>Stations off the ring: beside this highway, at this side of this town (the junction's, on the North road).</summary>
            public List<(Space town, Highway hw, Side side)> extra = new List<(Space, Highway, Side)>();
            /// <summary>
            /// More ground for the line, outside the ring: within tongueWidth / 2 of this path, clear only of the towns and of
            /// tongueRoads (it crosses anything else on a bridge). The County Loop's, up to the North junction.
            /// </summary>
            public List<Vec2> tongue;
            public double tongueWidth;
            /// <summary>How far out past it the line may round the corners where it meets the rest (tiles).</summary>
            public double tongueRound = TONGUE_ROUND;
            public List<Highway> tongueRoads = new List<Highway>();
            /// <summary>
            /// Which end of the junction's straight the line turns round at (the far end of its way up from the rest):
            /// the junction's end (the County Loop's, coming up from Porchlight) or the far end (your own, coming down from the junction).
            /// </summary>
            public bool turnFar;
            /// <summary>Which side of the north road the junction's station is (1 east, -1 west).</summary>
            public int extraEast;
            /// <summary>How much further out from the north road than CLEAR_ROAD the junction's station and the way to it are (tiles).</summary>
            public double extraOut;
            /// <summary>The station both trains start their laps at: this town's.</summary>
            public int first = -1;
            public string key;
        }

        static RailLine Cached(Spec spec, CountyMap map)
        {
            lock (cache)
            {
                if (cache.TryGetValue(spec.key, out var had)) return had;
            }
            RailLine line;
            try { line = Lay(map, spec); }
            catch (Exception) { line = null; }
            lock (cache) cache[spec.key] = line;
            return line;
        }

        /// <summary>The County Loop for this county (the same for every county: it's laid out from the public towns, Porchlight's north road and the junction alone), or null if there's no room for one.</summary>
        public static RailLine Build(CountyMap map)
        {
            var spec = new Spec { index = 0, name = "County Loop" };
            var key = new System.Text.StringBuilder("county|");
            foreach (var s in map.spaces)
                if (s.kind == SpaceKind.Town && !s.isPrivate)
                {
                    spec.towns.Add(s);
                    spec.stops.Add(s.id);
                    key.Append(s.townKey).Append('|').Append(s.x0).Append(',').Append(s.y0).Append(';');
                }
            foreach (var hw in map.highways)
            {
                var a = map.spaces[hw.a.space];
                var b = map.spaces[hw.b.space];
                if (a.kind == SpaceKind.Town && b.kind == SpaceKind.Town && !a.isPrivate && !b.isPrivate) spec.roads.Add(hw);
            }
            var porchlight = spec.towns.Find(t => t.place == Place.Porchlight);
            if (porchlight != null) spec.first = porchlight.id;
            // Up round Porchlight and the north road to the junction, where your own line meets it.
            var j = map.junction;
            var north = j == null || porchlight == null ? null : map.highways.Find(hw =>
                (hw.a.space == porchlight.id && hw.b.space == j.id) || (hw.b.space == porchlight.id && hw.a.space == j.id));
            if (north != null)
            {
                spec.towns.Add(j);
                spec.stops.Add(j.id);
                spec.extra.Add((j, north, hw0Side(north, j.id)));
                spec.tongueRoads.Add(north);
                spec.tongueWidth = TONGUE;
                spec.tongue = Tongue(porchlight, j, north);
                spec.extraEast = -1;
                key.Append("junction|").Append(j.x0).Append(',').Append(j.y0);
            }
            spec.key = key.ToString();
            return Cached(spec, map);
        }

        static Side hw0Side(Highway hw, int space) => hw.a.space == space ? hw.a.side : hw.b.side;

        /// <summary>How wide the County Loop's way up to the junction is (tiles between its two sides).</summary>
        const double TONGUE = 28;
        /// <summary>How far out past its way up the County Loop may round the corners where it meets the rest (tiles).</summary>
        const double TONGUE_ROUND = 45;
        /// <summary>
        /// How much further from the junction than a town's the junction's straight starts (tiles): room for the half circle
        /// round at the top of the way up (TONGUE wide), and its far end still on the junction's half of the north road.
        /// </summary>
        const double JUNCTION_LEAD = 6;
        /// <summary>How much further out from the north road your own line's junction station is than the County Loop's (tiles).</summary>
        const double HOME_OUT = 20;
        /// <summary>How much further from its town a station just round the town's corner starts its straight (tiles).</summary>
        const double CORNER_LEAD = 16;

        /// <summary>
        /// The County Loop's way up to the junction: from the ground inside the ring west of Porchlight, north up its west side
        /// (over the West road), east along its north side, and up beside the north road (its west side) to the junction.
        /// </summary>
        static List<Vec2> Tongue(Space porchlight, Space junction, Highway north)
        {
            double c = CLEAR_TOWN + TONGUE / 2;
            var gate = CountyMap.PortPoint(porchlight, Side.West);
            var path = new List<Vec2>
            {
                new Vec2(porchlight.x0 - c, gate.y + CLEAR_ROAD + 40),
                new Vec2(porchlight.x0 - c, porchlight.y0 - c),
            };
            // Beside the north road (its west side), from Porchlight's north side up to the junction.
            var beside = Beside(north, -1, junction.y0 + junction.height - 2, porchlight.y0 - c);
            beside.Sort((a, b) => b.y.CompareTo(a.y));
            if (beside.Count > 0) path.Add(new Vec2(beside[0].x, porchlight.y0 - c));
            path.AddRange(beside);
            return path;
        }

        /// <summary>
        /// Points beside the north road on one side (1 east, -1 west), a little into its clearance (that cuts the way's
        /// edge), between these two heights.
        /// </summary>
        static List<Vec2> Beside(Highway north, int east, double yTop, double yBottom, double more = 0)
        {
            double off = CLEAR_ROAD + TONGUE / 2 - 3 + more;
            var beside = new List<Vec2>();
            for (int i = 0; i < north.points.Count; i += 4)
            {
                int i0 = Math.Max(0, i - 2), i1 = Math.Min(north.points.Count - 1, i + 2);
                var t = Geo.Sub(north.points[i1], north.points[i0]);
                double l = Numbers.Hypot(t.x, t.y);
                if (l <= 1e-9) continue;
                var n = new Vec2(-t.y / l, t.x / l);
                if (Math.Sign(n.x) != east) n = new Vec2(-n.x, -n.y);
                var p = Geo.Add(north.points[i], Geo.Scale(n, off));
                if (p.y > yBottom || p.y < yTop) continue;
                beside.Add(p);
            }
            return beside;
        }

        /// <summary>
        /// Your own line, round your own towns and the junction (where it meets the County Loop), or null if there's no room
        /// or not enough to stop at (one town of your own, at least). It's all north of the private line, yours alone.
        /// </summary>
        public static RailLine BuildHome(CountyMap map)
        {
            var spec = new Spec { index = 1, name = "Home Line" };
            var key = new System.Text.StringBuilder("home|");
            foreach (var s in map.spaces)
            {
                bool mine = (s.kind == SpaceKind.Town && s.isPrivate) || s.kind == SpaceKind.Vacant || s.kind == SpaceKind.Junction;
                if (!mine) continue;
                spec.towns.Add(s);
                if (s.kind != SpaceKind.Vacant) spec.stops.Add(s.id);
                key.Append(s.kind).Append(':').Append(s.townKey).Append('|').Append(s.x0).Append(',').Append(s.y0).Append(',').Append(s.width).Append(',').Append(s.height).Append(';');
            }
            foreach (var hw in map.highways) if (hw.isPrivate) spec.roads.Add(hw);
            if (map.junction != null) spec.first = map.junction.id;
            // Down from the junction beside the north road (its east side, across it from the County Loop's platform),
            // turning round just short of the private line: the change is over the road.
            var j = map.junction;
            var porchlight = map.spaces.Find(t => t.kind == SpaceKind.Town && t.place == Place.Porchlight);
            var north = j == null || porchlight == null ? null : map.highways.Find(hw =>
                (hw.a.space == porchlight.id && hw.b.space == j.id) || (hw.b.space == porchlight.id && hw.a.space == j.id));
            if (north != null)
            {
                spec.extra.Add((j, north, hw0Side(north, j.id)));
                spec.tongueRoads.Add(north);
                spec.tongueWidth = TONGUE;
                // (Out past the junction's east side, so its way back up runs on straight up beside the junction.)
                spec.extraOut = HOME_OUT;
                spec.tongueRound = 80;
                spec.tongue = Beside(north, 1, j.y0 + j.height - 2, CountyMap.PRIVATE_LINE - 2, HOME_OUT);
                spec.tongue.Sort((a, b) => a.y.CompareTo(b.y));
                spec.turnFar = true;
                spec.extraEast = 1;
            }
            if (!spec.towns.Exists(t => t.kind == SpaceKind.Town)) return null;
            spec.key = key.ToString();
            return Cached(spec, map);
        }

        sealed class Grid2
        {
            public double gx, gy;
            public int nx, ny;
            public int Index(int i, int j) => j * nx + i;
            public Vec2 Centre(int i, int j) => new Vec2(gx + (i + 0.5) * CELL, gy + (j + 0.5) * CELL);
            public (int i, int j) CellOf(Vec2 p) => ((int)Math.Floor((p.x - gx) / CELL), (int)Math.Floor((p.y - gy) / CELL));
            public bool In(int i, int j) => i >= 0 && j >= 0 && i < nx && j < ny;
        }

        sealed class Candidate
        {
            public Space town;
            public Side side;
            public Highway hw;
            public Vec2 gate, d, n;
            /// <summary>The line's middle, and the near edge of the highway, from the gate's line out (tiles, along n).</summary>
            public double lineLat, roadLat;
            /// <summary>How much further out than CLEAR_TOWN its straight starts (tiles): room to turn round at the end of the way up to the junction.</summary>
            public double lead;
            /// <summary>Where it turns round, at the end of a way up: 0 nowhere, 1 at A, 2 at B.</summary>
            public int turn;
            /// <summary>Just round the town's corner from its gate.</summary>
            public bool cornered;
            public Vec2 Mid => Geo.Add(gate, Geo.Add(Geo.Scale(d, CLEAR_TOWN + lead + RUNOUT_IN + RailLine.PLATFORM / 2), Geo.Scale(n, lineLat)));
            public Vec2 A => Geo.Add(gate, Geo.Add(Geo.Scale(d, CLEAR_TOWN + lead), Geo.Scale(n, lineLat)));
            public Vec2 B => Geo.Add(gate, Geo.Add(Geo.Scale(d, CLEAR_TOWN + lead + STRAIGHT), Geo.Scale(n, lineLat)));
        }

        static RailLine Lay(CountyMap map, Spec spec)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool debug = Environment.GetEnvironmentVariable("RAIL_DEBUG") != null;
            void Lap(string what)
            {
                if (debug) Console.WriteLine($"  {what}: {watch.ElapsedMilliseconds} ms");
                watch.Restart();
            }
            var towns = spec.towns;
            var roads = spec.roads;
            if (spec.stops.Count < 2 || roads.Count < 2) return null;

            // The grid, round everything public.
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            foreach (var s in towns)
            {
                minX = Math.Min(minX, s.x0); minY = Math.Min(minY, s.y0);
                maxX = Math.Max(maxX, s.x0 + s.width); maxY = Math.Max(maxY, s.y0 + s.height);
            }
            foreach (var hw in roads)
                foreach (var p in hw.points)
                {
                    minX = Math.Min(minX, p.x); minY = Math.Min(minY, p.y);
                    maxX = Math.Max(maxX, p.x); maxY = Math.Max(maxY, p.y);
                }
            if (spec.tongue != null)
                foreach (var p in spec.tongue)
                {
                    minX = Math.Min(minX, p.x - spec.tongueWidth); minY = Math.Min(minY, p.y - spec.tongueWidth);
                    maxX = Math.Max(maxX, p.x + spec.tongueWidth); maxY = Math.Max(maxY, p.y + spec.tongueWidth);
                }
            const double M = 60;
            var g = new Grid2 { gx = Math.Floor((minX - M) / CELL) * CELL, gy = Math.Floor((minY - M) / CELL) * CELL };
            g.nx = (int)Math.Ceiling((maxX + M - g.gx) / CELL);
            g.ny = (int)Math.Ceiling((maxY + M - g.gy) / CELL);
            int count = g.nx * g.ny;

            Lap("grid");
            // What's walled off: the towns and the highways between them.
            var blocked = new bool[count];
            for (int j = 0; j < g.ny; j++)
                for (int i = 0; i < g.nx; i++)
                {
                    var c = g.Centre(i, j);
                    foreach (var s in towns) if (s.Contains(c.x, c.y)) blocked[g.Index(i, j)] = true;
                }
            foreach (var hw in roads) Stamp(g, hw.points, CELL * 1.2, (k, _) => blocked[k] = true);

            Lap("blocked");
            // Outside: reached from the grid's edge without crossing them.
            var outside = new bool[count];
            var queue = new Queue<int>();
            for (int i = 0; i < g.nx; i++) { Seed(g.Index(i, 0)); Seed(g.Index(i, g.ny - 1)); }
            for (int j = 0; j < g.ny; j++) { Seed(g.Index(0, j)); Seed(g.Index(g.nx - 1, j)); }
            void Seed(int k)
            {
                if (blocked[k] || outside[k]) return;
                outside[k] = true;
                queue.Enqueue(k);
            }
            while (queue.Count > 0)
            {
                int k = queue.Dequeue();
                int i = k % g.nx, j = k / g.nx;
                if (i > 0) Seed(k - 1);
                if (i < g.nx - 1) Seed(k + 1);
                if (j > 0) Seed(k - g.nx);
                if (j < g.ny - 1) Seed(k + g.nx);
            }

            // The County Loop's way up to the junction: inside too.
            var inTongue = new bool[count];
            // (And round it, wider: where the smoothing may round its corners off, over the roads it crosses.)
            var nearTongue = new bool[count];
            if (spec.tongue != null && spec.tongue.Count >= 2)
            {
                var path = Resample(spec.tongue, 0.75, closed: false);
                Stamp(g, path, spec.tongueWidth / 2, (k, _) => inTongue[k] = true);
                Stamp(g, path, spec.tongueWidth / 2 + spec.tongueRound, (k, _) => nearTongue[k] = true);
                for (int k = 0; k < count; k++) if (inTongue[k]) outside[k] = false;
            }

            // A highway with the inside on both sides of it crosses it (a chord): the line goes over it,
            // rather than keeping clear of it. The rest are the ring.
            var ring = new List<Highway>();
            var chords = new List<Highway>();
            foreach (var hw in roads)
            {
                int inside = 0, tried = 0;
                for (int i = 0; i < hw.points.Count; i += 8)
                {
                    double u = hw.at[i] / hw.length;
                    if (u < 0.2 || u > 0.8) continue;
                    int i0 = Math.Max(0, i - 1), i1 = Math.Min(hw.points.Count - 1, i + 1);
                    var t = Geo.Sub(hw.points[i1], hw.points[i0]);
                    double l = Numbers.Hypot(t.x, t.y);
                    if (l <= 0) continue;
                    var nrm = new Vec2(-t.y / l, t.x / l);
                    bool Inner(Vec2 p)
                    {
                        var (ci, cj) = g.CellOf(p);
                        return g.In(ci, cj) && !outside[g.Index(ci, cj)] && !blocked[g.Index(ci, cj)];
                    }
                    tried++;
                    if (Inner(Geo.Add(hw.points[i], Geo.Scale(nrm, 8))) && Inner(Geo.Sub(hw.points[i], Geo.Scale(nrm, 8)))) inside++;
                }
                if (tried > 0 && inside * 2 > tried) chords.Add(hw);
                else ring.Add(hw);
            }

            Lap("outside+chords");
            // How far each cell is from a town and from a ring highway.
            var toTown = new float[count];
            var toRoad = new float[count];
            for (int k = 0; k < count; k++) toRoad[k] = float.PositiveInfinity;
            for (int j = 0; j < g.ny; j++)
                for (int i = 0; i < g.nx; i++)
                {
                    var c = g.Centre(i, j);
                    double best = double.PositiveInfinity;
                    foreach (var s in towns) best = Math.Min(best, CountyMap.DistanceTo(s, c));
                    toTown[g.Index(i, j)] = (float)best;
                }
            foreach (var hw in ring)
                Stamp(g, hw.points, CLEAR_ROAD + 8, (k, d) => { if (d < toRoad[k]) toRoad[k] = (float)d; });
            // On the way up to the junction, clear only of its own roads: it goes over the rest.
            var toTongueRoad = new float[count];
            for (int k = 0; k < count; k++) toTongueRoad[k] = float.PositiveInfinity;
            foreach (var hw in spec.tongueRoads)
                Stamp(g, hw.points, CLEAR_ROAD + 8, (k, d) => { if (d < toTongueRoad[k]) toTongueRoad[k] = (float)d; });
            float RoadDist(int k) => inTongue[k] ? toTongueRoad[k] : toRoad[k];

            Lap("distances");
            // The ground the line goes round the edge of: inside, clear of towns and the ring.
            var mask = new byte[count];
            for (int k = 0; k < count; k++)
                if (!outside[k] && toTown[k] >= CLEAR_TOWN && RoadDist(k) >= CLEAR_ROAD) mask[k] = 1;
            KeepLargest(g, mask);
            var rings = Geo.TraceCellOutlines(mask, g.nx, g.ny);
            if (rings.Count == 0) return null;
            var loop = new List<Vec2>();
            foreach (var p in rings[0]) loop.Add(new Vec2(g.gx + p.x * CELL, g.gy + p.y * CELL));
            // Clockwise on the map (cells on the right, y south), which is the way the first train goes.
            if (Geo.PolygonArea(loop) < 0) loop.Reverse();
            var dense = Resample(loop, BAND, closed: true);

            Lap("trace");
            // A station at one gate of each town: beside a ring highway, between it and the line.
            bool Clear(Vec2 p)
            {
                var (ci, cj) = g.CellOf(p);
                if (!g.In(ci, cj)) return false;
                int k = g.Index(ci, cj);
                return !outside[k] && toTown[k] >= CLEAR_TOWN - CELL && RoadDist(k) >= CLEAR_ROAD - CELL;
            }
            bool Tongue(Vec2 p)
            {
                var (ci, cj) = g.CellOf(p);
                return g.In(ci, cj) && inTongue[g.Index(ci, cj)];
            }
            var byTown = new List<List<Candidate>>();
            foreach (var town in towns)
            {
                if (!spec.stops.Contains(town.id)) continue;
                var list = new List<Candidate>();
                var by = new List<(Highway hw, Side? side, bool extra)>();
                foreach (var hw in ring) by.Add((hw, hw.a.space == town.id ? hw.a.side : hw.b.space == town.id ? hw.b.side : (Side?)null, false));
                foreach (var (et, ehw, es) in spec.extra) if (et.id == town.id) by.Add((ehw, es, true));
                foreach (var (hw, side, extra) in by)
                {
                    if (side == null) continue;
                    var gate = CountyMap.PortPoint(town, side.Value);
                    var d = Compass.Outward(side.Value);
                    foreach (int sgn in new[] { 1, -1 })
                    {
                        var n = new Vec2(-d.y * sgn, d.x * sgn);
                        if (extra && spec.extraEast != 0 && Math.Sign(n.x) != spec.extraEast) continue;
                        // How far the highway strays toward this side along the station's length (it winds a little).
                        double Strays(double lead)
                        {
                            double most = double.NegativeInfinity;
                            foreach (var p in hw.points)
                            {
                                var rel = Geo.Sub(p, gate);
                                double along = Geo.Dot(rel, d);
                                if (along < -1 || along > CLEAR_TOWN + lead + STRAIGHT + 4) continue;
                                most = Math.Max(most, Geo.Dot(rel, n));
                            }
                            return most;
                        }
                        double road = Strays(extra ? JUNCTION_LEAD : 0);
                        if (double.IsNegativeInfinity(road)) continue;
                        var c = new Candidate { town = town, side = side.Value, hw = hw, gate = gate, d = d, n = n, roadLat = road, lineLat = road + CLEAR_ROAD + (extra ? spec.extraOut : 0), lead = extra && !spec.turnFar ? JUNCTION_LEAD : 0, turn = !extra ? 0 : spec.turnFar ? 2 : 1 };
                        // Not just round the town's corner (a narrow town), if there's another way: the line would turn round
                        // it and straight into the platform's.
                        double edge = c.n.x > 0.5 ? town.x0 + town.width - gate.x : c.n.x < -0.5 ? gate.x - town.x0 : c.n.y > 0.5 ? town.y0 + town.height - gate.y : gate.y - town.y0;
                        c.cornered = !extra && Math.Abs(edge - c.lineLat) < CORNER;
                        // (If it must be, its straight starts further out: room to come round the corner first.)
                        if (c.cornered)
                        {
                            c.lead = CORNER_LEAD;
                            c.roadLat = Strays(CORNER_LEAD);
                            c.lineLat = c.roadLat + CLEAR_ROAD;
                        }
                                                // Its ground all on its own town's half of the highway (that town's room's).
                        if (CLEAR_TOWN + c.lead + STRAIGHT + 2 > hw.length / 2) continue;
                        // The whole straight on the ground the line goes round.
                        bool ok = true;
                        // (Only the junction's on the way up to it: a town's station stays on the ring.)
                        for (double a = 0; a <= STRAIGHT && ok; a += 4) ok = Clear(Geo.Add(c.A, Geo.Scale(d, a))) && (extra || !Tongue(Geo.Add(c.A, Geo.Scale(d, a))));
                        if (ok) list.Add(c);
                    }
                }
                // The junction's by the north road if it can be (where the change is), not round the ring.
                if (list.Exists(c => c.turn != 0)) list.RemoveAll(c => c.turn == 0);
                if (list.Exists(c => !c.cornered)) list.RemoveAll(c => c.cornered);
                byTown.Add(list);
            }
            var chosen = Spread(byTown);
            if (chosen.Count < 2) return null;

            Lap("stations");
            // Spliced in: the loop runs dead straight past each platform.
            dense = Splice(dense, chosen, out var straight, out var platform);
            // Smoothed out as far as the ground allows: every point but the platforms' drawn toward its
            // neighbours, again and again, unless that brings it too near a town or a highway.
            bool Room(Vec2 p)
            {
                var (ci, cj) = g.CellOf(p);
                if (!g.In(ci, cj)) return false;
                int k = g.Index(ci, cj);
                return nearTongue[k] ? toTongueRoad[k] >= CLEAR_ROAD - GIVE : !outside[k] && toRoad[k] >= CLEAR_ROAD - GIVE;
            }
            // Kept off the towns: out from each side to CLEAR_TOWN - GIVE, and round each corner wide (CORNER).
            Vec2 Push(Vec2 p)
            {
                double clear = CLEAR_TOWN - GIVE;
                foreach (var t in towns)
                {
                    double x0 = t.x0, y0 = t.y0, x1 = t.x0 + t.width, y1 = t.y0 + t.height;
                    // Far enough off this town to be clear of it and its corners.
                    if (p.x < x0 - CORNER || p.x > x1 + CORNER || p.y < y0 - CORNER || p.y > y1 + CORNER) continue;
                    bool outX = p.x < x0 || p.x > x1, outY = p.y < y0 || p.y > y1;
                    if (outX && outY)
                    {
                        // Beyond a corner: round it wide.
                        double cx = p.x < x0 ? x0 : x1, cy = p.y < y0 ? y0 : y1;
                        double dx = p.x - cx, dy = p.y - cy, d = Numbers.Hypot(dx, dy);
                        if (d < CORNER && d > 1e-9) p = new Vec2(cx + dx / d * CORNER, cy + dy / d * CORNER);
                    }
                    else if (CountyMap.DistanceTo(t, p) < clear)
                    {
                        // Beside a side (or in): out the nearest way.
                        double l = p.x - (x0 - clear), r = x1 + clear - p.x, u = p.y - (y0 - clear), b = y1 + clear - p.y;
                        double m = Math.Min(Math.Min(l, r), Math.Min(u, b));
                        if (m == l) p = new Vec2(x0 - clear, p.y);
                        else if (m == r) p = new Vec2(x1 + clear, p.y);
                        else if (m == u) p = new Vec2(p.x, y0 - clear);
                        else p = new Vec2(p.x, y1 + clear);
                    }
                }
                return p;
            }
            var smooth = BlendEnds(Smooth(dense, straight, Room, Push, SMOOTHING), platform, Room, Push);
            Lap("smooth");
            var line = new RailLine { index = spec.index, name = spec.name, points = Resample(smooth, SAMPLE, closed: true) };
            line.Measure();

            Lap("measure");
            // The stations, in order along the line from Porchlight's (both trains start a lap there).
            var stations = new List<RailStation>();
            foreach (var c in chosen)
            {
                var mid = c.Mid;
                var (s, _) = line.Nearest(mid);
                var far = Geo.Add(c.gate, Geo.Scale(c.d, CLEAR_TOWN + c.lead + STRAIGHT));
                double near = c.roadLat - c.lineLat + FORECOURT_FROM, back = RailLine.TRACK + Carriage.WIDTH / 2 + 1.5;
                // Its ground: from the town's edge out past the straight, from the highway's verge to past the far track.
                var p0 = Geo.Add(c.gate, Geo.Scale(c.n, c.lineLat + near));
                var p1 = Geo.Add(far, Geo.Scale(c.n, c.lineLat + back));
                int x0 = (int)Math.Floor(Math.Min(p0.x, p1.x)), y0 = (int)Math.Floor(Math.Min(p0.y, p1.y));
                int x1 = (int)Math.Ceiling(Math.Max(p0.x, p1.x)), y1 = (int)Math.Ceiling(Math.Max(p0.y, p1.y));
                // Not into the town: its edge is the station's.
                switch (c.side)
                {
                    case Side.North: y1 = Math.Min(y1, c.town.y0); break;
                    case Side.South: y0 = Math.Max(y0, c.town.y0 + c.town.height); break;
                    case Side.East: x0 = Math.Max(x0, c.town.x0 + c.town.width); break;
                    default: x1 = Math.Min(x1, c.town.x0); break;
                }
                bool junction = c.town.kind == SpaceKind.Junction;
                stations.Add(new RailStation
                {
                    name = junction ? "North Junction" : c.town.name, town = junction ? (Place)(-1) : c.town.place, townKey = junction ? null : c.town.townKey,
                    junction = junction, gate = c.side, highway = c.hw.id, gateAt = c.gate,
                    s = s, at = line.PointAt(s), along = line.Along(s), toRoad = new Vec2(-c.n.x, -c.n.y),
                    x0 = x0, y0 = y0, width = x1 - x0, height = y1 - y0,
                });
            }
            stations.Sort((a, b) => a.s.CompareTo(b.s));
            var firstTown = towns.Find(t => t.id == spec.first);
            int first = Math.Max(0, firstTown == null ? -1 : stations.FindIndex(st => firstTown.kind == SpaceKind.Junction ? st.junction : !st.junction && st.town == firstTown.place));
            for (int i = 0; i < stations.Count; i++)
            {
                var st = stations[(first + i) % stations.Count];
                st.id = i;
                line.stations.Add(st);
            }

            Lap("stations2");
            // Bridges: wherever it crosses a highway.
            const int CHUNK = 24;
            var lineBoxes = Boxes(line.points, CHUNK);
            foreach (var hw in map.highways)
            {
                var roadBoxes = Boxes(hw.points, CHUNK);
                for (int a = 0; a < lineBoxes.Count; a++)
                    for (int b = 0; b < roadBoxes.Count; b++)
                    {
                        var la = lineBoxes[a];
                        var rb = roadBoxes[b];
                        if (la.x1 < rb.x0 || rb.x1 < la.x0 || la.y1 < rb.y0 || rb.y1 < la.y0) continue;
                        for (int i = Math.Max(1, a * CHUNK); i <= Math.Min(line.points.Count - 1, (a + 1) * CHUNK); i++)
                            for (int j = Math.Max(1, b * CHUNK); j <= Math.Min(hw.points.Count - 1, (b + 1) * CHUNK); j++)
                            {
                                var hit = Geo.SegmentIntersection(line.points[i - 1], line.points[i], hw.points[j - 1], hw.points[j]);
                                if (hit == null) continue;
                                double s = line.at[i - 1] + (line.at[i] - line.at[i - 1]) * hit.Value.t;
                                if (line.bridges.Exists(x => x.highway == hw.id && Math.Abs(x.s - s) < 5)) continue;
                                line.bridges.Add(new RailBridge { highway = hw.id, s = s, roadS = hw.at[j - 1] + (hw.at[j] - hw.at[j - 1]) * hit.Value.u, at = line.PointAt(s) });
                            }
                    }
            }
            Lap("bridges");
            line.bridges.Sort((a, b) => a.s.CompareTo(b.s));
            return line;
        }

        /// <summary>The bounds of each run of `chunk` segments of a polyline (sharing their end points).</summary>
        static List<Bounds2> Boxes(List<Vec2> pts, int chunk)
        {
            var o = new List<Bounds2>();
            for (int a = 0; a * chunk < pts.Count - 1; a++)
            {
                var b = new Bounds2 { x0 = double.PositiveInfinity, y0 = double.PositiveInfinity, x1 = double.NegativeInfinity, y1 = double.NegativeInfinity };
                for (int i = a * chunk; i <= Math.Min(pts.Count - 1, (a + 1) * chunk); i++)
                {
                    b.x0 = Math.Min(b.x0, pts[i].x); b.y0 = Math.Min(b.y0, pts[i].y);
                    b.x1 = Math.Max(b.x1, pts[i].x); b.y1 = Math.Max(b.y1, pts[i].y);
                }
                o.Add(b);
            }
            return o;
        }

        /// <summary>For every cell within `reach` of the points (tiles), `set(cell, distance)`.</summary>
        static void Stamp(Grid2 g, List<Vec2> pts, double reach, Action<int, double> set)
        {
            int r = (int)Math.Ceiling(reach / CELL) + 1;
            for (int n = 0; n < pts.Count; n++)
            {
                // Every couple of points (they're under a tile apart) and the ends.
                if (n % 2 == 1 && n != pts.Count - 1) continue;
                var p = pts[n];
                var (ci, cj) = g.CellOf(p);
                for (int j = Math.Max(0, cj - r); j <= Math.Min(g.ny - 1, cj + r); j++)
                    for (int i = Math.Max(0, ci - r); i <= Math.Min(g.nx - 1, ci + r); i++)
                    {
                        double d = Geo.Dist(g.Centre(i, j), p);
                        if (d <= reach) set(g.Index(i, j), d);
                    }
            }
        }

        /// <summary>Only the biggest piece of the ground (4-way joined).</summary>
        static void KeepLargest(Grid2 g, byte[] mask)
        {
            var label = new int[mask.Length];
            int best = 0, bestSize = 0, next = 0;
            var stack = new Stack<int>();
            for (int k0 = 0; k0 < mask.Length; k0++)
            {
                if (mask[k0] == 0 || label[k0] != 0) continue;
                next++;
                int size = 0;
                stack.Push(k0);
                label[k0] = next;
                while (stack.Count > 0)
                {
                    int k = stack.Pop();
                    size++;
                    int i = k % g.nx, j = k / g.nx;
                    void Try(int kk)
                    {
                        if (mask[kk] == 0 || label[kk] != 0) return;
                        label[kk] = next;
                        stack.Push(kk);
                    }
                    if (i > 0) Try(k - 1);
                    if (i < g.nx - 1) Try(k + 1);
                    if (j > 0) Try(k - g.nx);
                    if (j < g.ny - 1) Try(k + g.nx);
                }
                if (size > bestSize)
                {
                    bestSize = size;
                    best = next;
                }
            }
            for (int k = 0; k < mask.Length; k++) mask[k] = (byte)(label[k] == best && best != 0 ? 1 : 0);
        }

        /// <summary>One station a town: of every choice, the one that keeps the nearest two stations furthest apart.</summary>
        static List<Candidate> Spread(List<List<Candidate>> byTown)
        {
            var have = byTown.FindAll(l => l.Count > 0);
            var best = new List<Candidate>();
            double bestScore = double.NegativeInfinity;
            var pick = new int[have.Count];
            while (true)
            {
                var set = new List<Candidate>();
                for (int i = 0; i < have.Count; i++) set.Add(have[i][pick[i]]);
                double score = double.PositiveInfinity;
                for (int a = 0; a < set.Count; a++)
                    for (int b = a + 1; b < set.Count; b++)
                        score = Math.Min(score, Geo.Dist(set[a].Mid, set[b].Mid));
                if (score > bestScore + 1e-6)
                {
                    bestScore = score;
                    best = set;
                }
                int t = 0;
                while (t < have.Count && ++pick[t] == have[t].Count) pick[t++] = 0;
                if (t == have.Count) break;
            }
            return best;
        }

        /// <summary>Points about `step` apart along a polyline (a loop if `closed`, the first point not repeated).</summary>
        static List<Vec2> Resample(List<Vec2> pts, double step, bool closed)
        {
            var src = new List<Vec2>(pts);
            if (closed) src.Add(pts[0]);
            double total = Geo.PolylineLength(src);
            int n = Math.Max(3, (int)Math.Ceiling(total / step));
            var o = new List<Vec2>(n);
            int j = 0;
            double acc = 0;
            for (int k = 0; k < n; k++)
            {
                double want = total * k / n;
                while (j < src.Count - 2 && acc + Geo.Dist(src[j], src[j + 1]) < want)
                {
                    acc += Geo.Dist(src[j], src[j + 1]);
                    j++;
                }
                double seg = Geo.Dist(src[j], src[j + 1]);
                o.Add(Geo.Lerp(src[j], src[j + 1], seg > 0 ? (want - acc) / seg : 0));
            }
            return o;
        }

        /// <summary>
        /// The loop with each station's straight put in place of the bit of it nearest: `straight[i]` says the
        /// point is on one (from its start to its end, both included).
        /// </summary>
        static List<Vec2> Splice(List<Vec2> dense, List<Candidate> stations, out List<bool> straight, out List<bool> platform)
        {
            int n = dense.Count;
            int Nearest(Vec2 p)
            {
                int best = 0;
                double bd = double.PositiveInfinity;
                for (int i = 0; i < n; i++)
                {
                    double d = Geo.Dist(dense[i], p);
                    if (d < bd)
                    {
                        bd = d;
                        best = i;
                    }
                }
                return best;
            }
            // Start the loop somewhere well away from every station, so no straight wraps round its end.
            int origin = 0;
            double far = double.NegativeInfinity;
            for (int i = 0; i < n; i += 4)
            {
                double d = double.PositiveInfinity;
                foreach (var c in stations) d = Math.Min(d, Geo.Dist(dense[i], c.Mid));
                if (d > far)
                {
                    far = d;
                    origin = i;
                }
            }
            var rot = new List<Vec2>(n);
            for (int i = 0; i < n; i++) rot.Add(dense[(origin + i) % n]);
            dense = rot;
            var cuts = new List<(int from, int to, List<Vec2> with, Vec2 mid)>();
            var held = new List<List<Vec2>>();
            foreach (var c in stations)
            {
                // The junction's, at the top of the way up to it: the turn round held too (a half circle from the far
                // side over to the straight), or the band, drawn tight, would pull the top of the way up into a point.
                var run = new List<Vec2>();
                var hold = new List<Vec2>();
                if (c.turn == 1)
                {
                    double R = TONGUE / 2 - 2;
                    var centre = Geo.Add(c.A, Geo.Scale(c.n, R));
                    var across = Geo.Add(c.A, Geo.Scale(c.n, 2 * R));
                    run.AddRange(Line(Geo.Add(across, Geo.Scale(c.d, 8)), across));
                    int steps = Math.Max(8, (int)Math.Ceiling(Math.PI * R / BAND));
                    for (int k = 1; k < steps; k++)
                    {
                        double th = Math.PI * k / steps;
                        run.Add(Geo.Add(centre, Geo.Add(Geo.Scale(c.n, R * Math.Cos(th)), Geo.Scale(c.d, -R * Math.Sin(th)))));
                    }
                    hold.AddRange(run);
                }
                run.AddRange(Line(c.A, c.B));
                if (c.turn == 2)
                {
                    // Round at the far end instead, back up the other side.
                    double R = TONGUE / 2 - 2;
                    var centre = Geo.Add(c.B, Geo.Scale(c.n, R));
                    var across = Geo.Add(c.B, Geo.Scale(c.n, 2 * R));
                    int steps = Math.Max(8, (int)Math.Ceiling(Math.PI * R / BAND));
                    for (int k = 1; k < steps; k++)
                    {
                        double th = Math.PI * k / steps;
                        var q = Geo.Add(centre, Geo.Add(Geo.Scale(c.n, -R * Math.Cos(th)), Geo.Scale(c.d, R * Math.Sin(th))));
                        run.Add(q);
                        hold.Add(q);
                    }
                    foreach (var q in Line(across, Geo.Sub(across, Geo.Scale(c.d, 8)))) { run.Add(q); hold.Add(q); }
                }
                held.Add(hold);
                int ia = Nearest(run[0]), ib = Nearest(run[run.Count - 1]);
                List<Vec2> with;
                int from, to;
                if (ia <= ib)
                {
                    from = ia; to = ib;
                    with = run;
                }
                else
                {
                    from = ib; to = ia;
                    with = new List<Vec2>(run);
                    with.Reverse();
                }
                cuts.Add((from, to, with, c.Mid));
            }
            var turns = new HashSet<Vec2>();
            foreach (var h in held) foreach (var q in h) turns.Add(q);
            cuts.Sort((a, b) => a.from.CompareTo(b.from));
            var o = new List<Vec2>();
            straight = new List<bool>();
            platform = new List<bool>();
            int at = 0;
            foreach (var (from, to, with, mid) in cuts)
            {
                if (from < at) continue;
                for (int i = at; i < from; i++) { o.Add(dense[i]); straight.Add(false); platform.Add(false); }
                // The whole straight is held while the band's drawn tight (so it comes in at the runouts' ends),
                // then only the platform (and a little) while its ends are blended in.
                for (int q = 0; q < with.Count; q++)
                {
                    o.Add(with[q]);
                    straight.Add(true);
                    platform.Add(Geo.Dist(with[q], mid) <= RailLine.PLATFORM / 2 + 5 || turns.Contains(with[q]));
                }
                at = to + 1;
            }
            for (int i = at; i < n; i++) { o.Add(dense[i]); straight.Add(false); platform.Add(false); }
            return o;
        }

        static List<Vec2> Line(Vec2 a, Vec2 b)
        {
            int k = Math.Max(1, (int)Math.Ceiling(Geo.Dist(a, b) / BAND));
            var o = new List<Vec2>();
            for (int i = 0; i <= k; i++) o.Add(Geo.Lerp(a, b, (double)i / k));
            return o;
        }

        /// <summary>Rounds of smoothing (each a point's step toward its neighbours).</summary>
        const int SMOOTHING = 700;
        /// <summary>How far apart the band's points are (tiles).</summary>
        const double BAND = 2;

        /// <summary>
        /// The loop drawn tight like a band (each point toward the middle of its neighbours a little, round
        /// after round), but for the points `keep` says (the platforms' straights), and never onto ground
        /// `room` refuses. Corners round off ever wider; straights stay straight.
        /// </summary>
        static List<Vec2> Smooth(List<Vec2> pts, List<bool> keep, Func<Vec2, bool> room, Func<Vec2, Vec2> push, int rounds)
        {
            int n = pts.Count;
            var p = new List<Vec2>(pts);
            for (int r = 0; r < rounds; r++)
            {
                for (int i = 0; i < n; i++)
                {
                    if (keep[i]) continue;
                    var a = p[(i - 2 + n) % n];
                    var b = p[(i - 1 + n) % n];
                    var c = p[(i + 1) % n];
                    var d = p[(i + 2) % n];
                    var target = new Vec2((a.x + 4 * b.x + 4 * c.x + d.x) / 10, (a.y + 4 * b.y + 4 * c.y + d.y) / 10);
                    var moved = push(Geo.Lerp(p[i], target, 0.5));
                    if (room(moved)) p[i] = moved;
                }
                // Now and then evened out along the loop (points bunch up on the outsides of bends), the
                // platforms' points staying where they are.
                if (r % 50 == 49) p = Even(p, keep);
            }
            return p;
        }

        /// <summary>
        /// Where the band meets a platform's straight it can still come in at an angle: there, the last stretch
        /// before it (as long as there's room for) is redrawn as a curve that leaves the straight dead in line.
        /// </summary>
        static List<Vec2> BlendEnds(List<Vec2> p, List<bool> keep, Func<Vec2, bool> room, Func<Vec2, Vec2> push)
        {
            int n = p.Count;
            Vec2 Tangent(int i)
            {
                var a = p[(i - 1 + n) % n];
                var b = p[(i + 1) % n];
                double dx = b.x - a.x, dy = b.y - a.y, l = Numbers.Hypot(dx, dy);
                return l > 0 ? new Vec2(dx / l, dy / l) : new Vec2(1, 0);
            }
            for (int e = 0; e < n; e++)
            {
                // A straight's first point (after a free one), or its last (before one).
                int prev = (e - 1 + n) % n, next = (e + 1) % n;
                int dir = keep[e] && !keep[prev] ? -1 : keep[e] && !keep[next] ? 1 : 0;
                if (dir == 0) continue;
                // Its line, from the kept points.
                var inner = p[(e - dir + n) % n];
                var t = Geo.Sub(p[e], inner);
                double tl = Numbers.Hypot(t.x, t.y);
                if (tl <= 0) continue;
                t = new Vec2(t.x / tl, t.y / tl);
                foreach (int span in new[] { 22, 18, 15, 12, 9, 7, 5 })
                {
                    if (span >= n / 4) continue;
                    int q = ((e + dir * span) % n + n) % n;
                    bool clear = true;
                    for (int k = 1; k < span; k++) if (keep[((e + dir * k) % n + n) % n]) clear = false;
                    if (!clear) continue;
                    var tq = Tangent(q);
                    // Not round a hairpin (the top of the way up to the junction): the band at q heading on much the same way.
                    if (Geo.Dot(t, dir > 0 ? tq : new Vec2(-tq.x, -tq.y)) < -0.5) continue;
                    double d = Geo.Dist(p[e], p[q]);
                    // Hermite from the straight's end (going on along it) to the band at q (going its way).
                    var m0 = Geo.Scale(t, d);
                    var m1 = Geo.Scale(dir > 0 ? tq : new Vec2(-tq.x, -tq.y), d);
                    var curve = new List<Vec2>();
                    bool ok = true;
                    for (int k = 1; k < span && ok; k++)
                    {
                        double u = (double)k / span, u2 = u * u, u3 = u2 * u;
                        double h00 = 2 * u3 - 3 * u2 + 1, h10 = u3 - 2 * u2 + u, h01 = -2 * u3 + 3 * u2, h11 = u3 - u2;
                        var c = new Vec2(h00 * p[e].x + h10 * m0.x + h01 * p[q].x + h11 * m1.x, h00 * p[e].y + h10 * m0.y + h01 * p[q].y + h11 * m1.y);
                        var pushed = push(c);
                        ok = room(c) && Geo.Dist(pushed, c) < 1e-6;
                        curve.Add(c);
                    }
                        if (!ok) continue;
                    for (int k = 1; k < span; k++) p[((e + dir * k) % n + n) % n] = curve[k - 1];
                    break;
                }
            }
            return p;
        }

        /// <summary>The points between each pair of kept ones spread evenly along the way they make, as many as there were.</summary>
        static List<Vec2> Even(List<Vec2> p, List<bool> keep)
        {
            int n = p.Count;
            int first = keep.IndexOf(true);
            if (first < 0) return p;
            var o = new List<Vec2>(p);
            int i = first;
            for (int done = 0; done < n;)
            {
                int j = (i + 1) % n;
                int steps = 1;
                while (!keep[j] && steps < n) { j = (j + 1) % n; steps++; }
                if (steps > 2)
                {
                    var run = new List<Vec2>();
                    for (int k = 0; k <= steps; k++) run.Add(p[(i + k) % n]);
                    double total = Geo.PolylineLength(run);
                    for (int k = 1; k < steps; k++) o[(i + k) % n] = Geo.PolylinePointAt(run, total * k / steps);
                }
                done += steps;
                i = j;
            }
            return o;
        }

        /// <summary>
        /// Each station as a space of its own in the county (SpaceKind.Station): its forecourt and platform
        /// beside its town's gate, built as a little town (RoadSpaces). Only the game adds them: the server's
        /// county (county.ts) has none, and gives their ground to the same town's room by its own rules.
        /// </summary>
        public static void AddSpaces(CountyMap map, RailLine line)
        {
            if (line == null) return;
            foreach (var st in line.stations)
            {
                if (st.space >= 0 && st.space < map.spaces.Count && map.spaces[st.space].kind == SpaceKind.Station && map.spaces[st.space].line == line.index && map.spaces[st.space].station == st.id) continue;
                var s = new Space
                {
                    id = map.spaces.Count, kind = SpaceKind.Station, name = st.junction ? st.name + " (" + line.name + ")" : st.name + " station", place = st.town, townKey = st.townKey,
                    isPrivate = line.index == 1 || st.townKey == null,
                    x0 = st.x0, y0 = st.y0, width = st.width, height = st.height, station = st.id, line = line.index,
                };
                map.spaces.Add(s);
                st.space = s.id;
            }
            if (line.index == 1) map.homeRail = line;
            else map.rail = line;
        }
    }
}

// The county's road spaces as towns of their own (TownModel), so everything
// that drives, walks and draws a town takes them as they are: a stretch of
// highway is a long thin town with one main road and countryside either side,
// the junction a crossroads, and one of your empty slots a plot with the road
// running through it.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Gen;
using Porchlight.Model;

namespace Porchlight.County
{
    public static class RoadSpaces
    {
        /// <summary>How far past its cut a highway's road carries on into the next stretch's ground (tiles).</summary>
        const double OVERLAP = 10;
        /// <summary>A stretch draws (and plants) its ground this far either side of its road (tiles); the countryside the rest.</summary>
        const double DRAWN = CountyTerrain.FLAT - 2;
        /// <summary>A highway's ground is open grass this far out from a station's (towards the road), to walk over to it from the verge.</summary>
        const double FORECOURT_REACH = 10;

        /// <summary>A road space's town: grass, its roads, and which tiles the next stretch draws.</summary>
        public static TownModel Build(CountyMap map, Space s)
        {
            if (s.kind == SpaceKind.Town) throw new ArgumentException("a town grows from its key");
            return Stepwise.Drain<TownModel>(done => BuildSteps(map, s, done));
        }

        /// <summary>Rows of a stretch's tiles sorted (its own, the next stretch's, the countryside's) between one share of the work and the next.</summary>
        const int ROWS_A_STEP = 24;
        /// <summary>Tiles measured from a road (Near) between one share of the work and the next.</summary>
        const int MEASURED_A_STEP = 60000;

        /// <summary>
        /// How far each tile of a space is from a road (world tiles; Infinity past `reach`): each piece of the road
        /// measured only to the tiles within `reach` of it, a share at a time, rather than every tile to the whole
        /// road (a long highway's hundreds of points, at every tile of its space, was a tenth of a second a share
        /// on the web). Within `reach` it's exactly Geo.DistToPolyline. `only`: just the tiles it says.
        /// </summary>
        static IEnumerable<string> Near(Space s, List<Vec2> road, double reach, double[] into, Func<int, bool> only = null)
        {
            for (int i = 0; i < into.Length; i++) into[i] = double.PositiveInfinity;
            int measured = 0;
            int n = road.Count == 1 ? 1 : road.Count - 1;
            for (int k = 0; k < n; k++)
            {
                var a = road[k];
                var b = road.Count == 1 ? a : road[k + 1];
                // The tiles whose middles (x0 + x + 0.5, y0 + y + 0.5) could be within reach of this piece.
                int xa = Math.Max(0, (int)Math.Floor(Math.Min(a.x, b.x) - reach - s.x0 - 0.5));
                int xb = Math.Min(s.width - 1, (int)Math.Ceiling(Math.Max(a.x, b.x) + reach - s.x0 - 0.5));
                int ya = Math.Max(0, (int)Math.Floor(Math.Min(a.y, b.y) - reach - s.y0 - 0.5));
                int yb = Math.Min(s.height - 1, (int)Math.Ceiling(Math.Max(a.y, b.y) + reach - s.y0 - 0.5));
                for (int y = ya; y <= yb; y++)
                    for (int x = xa; x <= xb; x++)
                    {
                        int i = y * s.width + x;
                        if (only != null && !only(i)) continue;
                        var w = s.ToWorld(new Vec2(x + 0.5, y + 0.5));
                        double d = road.Count == 1 ? Geo.Dist(w, a) : Geo.DistToSegment(w, a, b);
                        if (d < into[i]) into[i] = d;
                        if (++measured % MEASURED_A_STEP == 0) yield return "/near";
                    }
            }
            for (int i = 0; i < into.Length; i++) if (into[i] > reach) into[i] = double.PositiveInfinity;
        }

        /// <summary>
        /// A station's ground (Rail.RailLine.stations): its forecourt between the highway's verge and the line, open to walk
        /// on; the tracks and past them the countryside's (the railway's drawn over it, and no one walks there); the island
        /// platform and the crossing over the near track to it open again (its fences, RailRide.PlatformFence, keep you off
        /// the track). Where the highway draws its verge, the highway's.
        /// </summary>
        /// <summary>How far a station's path keeps from its highway's middle (tiles): just off the highway's verge, on the station's ground.</summary>
        public const double PATH_FROM = DRAWN + 2.5;

        /// <summary>
        /// A station's path (its space's own tiles): from its town's edge, beside the highway just off its verge, along to
        /// the foot of the crossing over to the platform. Null if it has none (no line).
        /// </summary>
        public static List<Vec2> StationPath(CountyMap map, Space s)
        {
            var st = map.StationOf(s);
            if (st == null) return null;
            var hw = map.highways[st.highway];
            var foot = Porchlight.Rail.RailRide.CrossingFoot(st);
            int town = Porchlight.Rail.RailRide.TownEnd(st);
            var toTown = Geo.Scale(st.along, town);
            // Over towards the highway until just off its verge, then along beside it to the station's edge at the town.
            // (Stepped, and kept a tile inside the station's ground: the highway may bend away from it.)
            bool Inside(Vec2 p) => p.x >= s.x0 + 0.75 && p.y >= s.y0 + 0.75 && p.x <= s.x0 + s.width - 0.75 && p.y <= s.y0 + s.height - 0.75;
            var beside = foot;
            for (double o = 0.5; o < 60; o += 0.5)
            {
                var p = Geo.Add(foot, Geo.Scale(st.toRoad, o));
                if (!Inside(p) || CountyMap.Nearest(hw, p).dist < PATH_FROM) break;
                beside = p;
            }
            var end = beside;
            for (double t = 0.5; t < 400; t += 0.5)
            {
                var p = Geo.Add(beside, Geo.Scale(toTown, t));
                // Keeping off the highway's verge where it winds nearer.
                var near = CountyMap.Nearest(hw, p);
                if (near.dist < PATH_FROM) p = Geo.Add(p, Geo.Scale(st.toRoad, -(PATH_FROM - near.dist)));
                // To the town's edge (the ground's edge that way): kept inside it every other way.
                double ex = Math.Max(s.x0, Math.Min(s.x0 + s.width, p.x)), ey = Math.Max(s.y0, Math.Min(s.y0 + s.height, p.y));
                bool past = toTown.x > 0.5 ? p.x > s.x0 + s.width : toTown.x < -0.5 ? p.x < s.x0 : toTown.y > 0.5 ? p.y > s.y0 + s.height : p.y < s.y0;
                if (past) { end = new Vec2(ex, ey); break; }
                if (!Inside(p) && !(toTown.x > 0.5 ? p.x > s.x0 + s.width - 0.75 : toTown.x < -0.5 ? p.x < s.x0 + 0.75 : toTown.y > 0.5 ? p.y > s.y0 + s.height - 0.75 : p.y < s.y0 + 0.75)) break;
                end = p;
            }
            var pts = new List<Vec2> { s.ToLocal(end), s.ToLocal(beside), s.ToLocal(foot) };
            // At the town's edge exactly, so it meets the town's ground.
            var e = pts[0];
            pts[0] = new Vec2(Math.Max(0, Math.Min(s.width, e.x)), Math.Max(0, Math.Min(s.height, e.y)));
            if (Geo.Dist(pts[0], pts[1]) < 1) pts.RemoveAt(0);
            return pts.Count >= 2 ? pts : null;
        }

        /// <summary>How far past each end of a platform its tracks are kept clear of walkers (tiles): past a standing train's nose.</summary>
        const double TRACKSIDE_PAST = 2;

        /// <summary>
        /// A station's tracks beside its platform, and a little past its ends (world point): where a train stands, so nobody
        /// walks there. The only way onto the platform is over its crossing, and nobody comes at a standing train from the
        /// tracks (and in through a door from the wrong side). Not the platform or the crossing themselves; past them, and
        /// anywhere else along the line, the tracks are the countryside's grass to walk along.
        /// </summary>
        public static bool BesidePlatform(Porchlight.Rail.RailStation st, Vec2 w)
        {
            var d = Geo.Sub(w, st.at);
            double t = Geo.Dot(d, st.along), l = Geo.Dot(d, new Vec2(-st.along.y, st.along.x)) * Porchlight.Rail.RailRide.NearSide(st);
            double h = Porchlight.Rail.RailLine.PLATFORM / 2;
            if (Math.Abs(t) > h + TRACKSIDE_PAST || Math.Abs(l) > Porchlight.Rail.RailLine.TRACK + 1.6) return false;
            return !OnPlatformGround(st, t, l);
        }

        /// <summary>On a station's platform or its crossing over the near track (t along the platform from its middle, l out towards the forecourt).</summary>
        static bool OnPlatformGround(Porchlight.Rail.RailStation st, double t, double l)
        {
            double h = Porchlight.Rail.RailLine.PLATFORM / 2;
            bool platform = Math.Abs(t) <= h + 0.5 && Math.Abs(l) <= Porchlight.Rail.RailRide.HALF_WIDTH + 1;
            double ct = Porchlight.Rail.RailRide.TownEnd(st) * (h - Porchlight.Rail.RailRide.CROSSING / 2);
            bool crossing = Math.Abs(t - ct) <= Porchlight.Rail.RailRide.CROSSING / 2 + 0.5 && l >= 0 && l <= Porchlight.Rail.RailRide.CROSSING_OUT + 1;
            return platform || crossing;
        }

        static IEnumerable<string> Station(CountyMap map, Space s, TownModel m)
        {
            var line = map.LineOf(s);
            var st = map.StationOf(s);
            m.foreign = new byte[s.width * s.height];
            if (st == null)
            {
                for (int i = 0; i < m.foreign.Length; i++) m.foreign[i] = TownModel.COUNTRYSIDE;
                yield break;
            }
            var hw = map.highways[st.highway];
            // The line's points near the station: the nearest of these is the nearest of all.
            var near = new List<(Vec2 a, Vec2 b, double s0)>();
            for (int i = 1; i < line.points.Count; i++)
            {
                var a = line.points[i - 1];
                if (a.x < s.x0 - 20 || a.y < s.y0 - 20 || a.x > s.x0 + s.width + 20 || a.y > s.y0 + s.height + 20) continue;
                near.Add((a, line.points[i], line.at[i - 1]));
            }
            int nearSide = Porchlight.Rail.RailRide.NearSide(st);
            var right = new Vec2(-st.along.y, st.along.x);
            for (int y = 0; y < s.height; y++)
            {
                if (y % ROWS_A_STEP == ROWS_A_STEP - 1) yield return "/tiles";
                for (int x = 0; x < s.width; x++)
                {
                    int i = y * s.width + x;
                    var w = s.ToWorld(new Vec2(x + 0.5, y + 0.5));
                    if (CountyMap.Nearest(hw, w).dist <= DRAWN)
                    {
                        m.foreign[i] = 1;
                        continue;
                    }
                    // On the platform's straight: along it (t) and out towards the forecourt (l).
                    var d = Geo.Sub(w, st.at);
                    double t = Geo.Dot(d, st.along), l = Geo.Dot(d, right) * nearSide;
                    if (OnPlatformGround(st, t, l)) continue;
                    // Where a train stands: nobody's.
                    if (BesidePlatform(st, w))
                    {
                        m.foreign[i] = TownModel.TRACKSIDE;
                        continue;
                    }
                    // Elsewhere: the tracks, and the far side of them, are the countryside's (its grass to walk, as off any road's verge).
                    double best = double.PositiveInfinity, side = 0;
                    foreach (var (a, b, _) in near)
                    {
                        var c = Geo.ClosestOnSegment(w, a, b);
                        double dist = Geo.Dist(w, c.point);
                        if (dist < best)
                        {
                            best = dist;
                            var dir = Geo.Sub(b, a);
                            side = Geo.Cross(dir, Geo.Sub(w, a));
                        }
                    }
                    // Cross > 0: right of the clockwise way (y south).
                    bool forecourtSide = Math.Sign(side) == nearSide;
                    if (best <= Porchlight.Rail.RailLine.TRACK + 1.6 || !forecourtSide) m.foreign[i] = TownModel.COUNTRYSIDE;
                }
            }
            // Nothing planted on a station's ground: its forecourt, path and platform are always clear.
            m.bare = new bool[s.width * s.height];
            for (int i = 0; i < m.bare.Length; i++) m.bare[i] = true;
            var mid = s.ToLocal(Porchlight.Rail.RailRide.CrossingFoot(st));
            m.center = mid;
            m.downtown = mid;
            m.spawn = mid;
        }

        /// <summary>The same, a share at a time (for the web, which has no threads), then `done` with it.</summary>
        public static IEnumerable<string> BuildSteps(CountyMap map, Space s, Action<TownModel> done)
        {
            if (s.kind == SpaceKind.Town) throw new ArgumentException("a town grows from its key");
            var p = new GenParams { width = s.width, height = s.height, waterFraction = 0, riverCount = 0, townRadius = 0.15 };
            string seed = $"county:{s.kind}:{s.name}:{Numbers.ToFixed(s.s0, 0)}";
            var m = TownModel.CreateEmpty(seed, p);
            m.width = s.width;
            m.height = s.height;
            m.heightmap = new float[s.width * s.height];
            for (int i = 0; i < m.heightmap.Length; i++) m.heightmap[i] = 0.5f;
            m.waterLevel = -1;
            m.townRadius = 0;
            m.roadName = s.name;
            var g = new GraphBuilder();
            int Node(Vec2 at)
            {
                foreach (var n in g.nodes) if (Geo.Dist(n.at, at) < 1e-6) return n.id;
                g.nodes.Add(new RoadNode { id = g.nodes.Count, at = at });
                return g.nodes.Count - 1;
            }
            void Road(List<Vec2> pts)
            {
                int a = Node(pts[0]), b = Node(pts[pts.Count - 1]);
                g.edges.Add(new RoadEdge { id = g.edges.Count, from = a, to = b, kind = RoadKind.Main, points = pts });
            }
            if (s.kind == SpaceKind.Highway)
            {
                var hw = map.highways[s.highway];
                double lo = Math.Max(0, s.s0 - OVERLAP), hi = Math.Min(hw.length, s.s1 + OVERLAP);
                var line = CountyMap.Stretch(hw, lo, hi);
                // Into the spaces at the ends a little way (they overlap there): the road carries straight on in.
                if (lo <= 0)
                {
                    var o = Compass.Outward(hw.a.side);
                    line.Insert(0, new Vec2(line[0].x - o.x * CountyMap.INSET, line[0].y - o.y * CountyMap.INSET));
                }
                if (hi >= hw.length)
                {
                    var o = Compass.Outward(hw.b.side);
                    var e = line[line.Count - 1];
                    line.Add(new Vec2(e.x - o.x * CountyMap.INSET, e.y - o.y * CountyMap.INSET));
                }
                var pts = new List<Vec2>();
                foreach (var q in line)
                {
                    var l = s.ToLocal(q);
                    // Inside the space (the ends at a town's edge sit on its border).
                    pts.Add(new Vec2(Math.Max(0, Math.Min(s.width, l.x)), Math.Max(0, Math.Min(s.height, l.y))));
                }
                pts = Geo.SimplifyRDP(pts, 0.05, (a, b) => true);
                Road(pts);
                m.gates.Add(pts[0]);
                m.gates.Add(pts[pts.Count - 1]);
                m.center = s.ToLocal(CountyMap.PointAt(hw, (s.s0 + s.s1) / 2));
                m.downtown = m.center;
                // Each tile is drawn by the stretch whose road it's nearest (the next one along, or another
                // highway's where two pass close by a small town), and a town, junction or plot draws its own.
                var near = new List<(Space seg, List<Vec2> road)>();
                foreach (var other in map.spaces)
                {
                    if (other.kind != SpaceKind.Highway) continue;
                    bool overlap = other.x0 < s.x0 + s.width && s.x0 < other.x0 + other.width && other.y0 < s.y0 + s.height && s.y0 < other.y0 + other.height;
                    if (overlap) near.Add((other, Geo.SimplifyRDP(CountyMap.Stretch(map.highways[other.highway], other.s0, other.s1), 0.05, (a, b) => true)));
                }
                var ends = new List<Space>();
                foreach (var other in map.spaces)
                {
                    if (other.kind == SpaceKind.Highway) continue;
                    bool overlap = other.x0 < s.x0 + s.width && s.x0 < other.x0 + other.width && other.y0 < s.y0 + s.height && s.y0 < other.y0 + other.height;
                    if (overlap) ends.Add(other);
                }
                // Between the verge and a station's ground (where the road winds away from it): open grass to walk over to it.
                var forecourts = new List<(double x0, double y0, double x1, double y1)>();
                foreach (var e in ends)
                {
                    var est = map.StationOf(e);
                    if (est == null) continue;
                    var to = est.toRoad;
                    double fx0 = e.x0, fy0 = e.y0, fx1 = e.x0 + e.width, fy1 = e.y0 + e.height;
                    if (to.x > 0.5) fx1 += FORECOURT_REACH; else if (to.x < -0.5) fx0 -= FORECOURT_REACH;
                    if (to.y > 0.5) fy1 += FORECOURT_REACH; else if (to.y < -0.5) fy0 -= FORECOURT_REACH;
                    forecourts.Add((fx0, fy0, fx1, fy1));
                }
                // Stations at the ends: their tracks beside the platform are nobody's to walk on this grid either.
                var platforms = new List<Porchlight.Rail.RailStation>();
                foreach (var e in ends)
                {
                    var est = map.StationOf(e);
                    if (est != null) platforms.Add(est);
                }
                bool Trackside(int i)
                {
                    if (platforms.Count == 0) return false;
                    var w = s.ToWorld(new Vec2(i % s.width + 0.5, i / s.width + 0.5));
                    foreach (var est in platforms) if (BesidePlatform(est, w)) return true;
                    return false;
                }
                bool Forecourt(int i)
                {
                    var w = s.ToWorld(new Vec2(i % s.width + 0.5, i / s.width + 0.5));
                    foreach (var (fx0, fy0, fx1, fy1) in forecourts) if (w.x >= fx0 && w.y >= fy0 && w.x <= fx1 && w.y <= fy1) return true;
                    return false;
                }
                var verge = Geo.SimplifyRDP(line, 0.05, (a, b) => true);
                m.foreign = new byte[s.width * s.height];
                // Nothing planted between the road and a station's ground, so the way over to it is always clear.
                if (forecourts.Count > 0)
                {
                    m.bare = new bool[s.width * s.height];
                    for (int i = 0; i < m.bare.Length; i++) m.bare[i] = Forecourt(i);
                }
                int count = s.width * s.height;
                // Whose each tile is: a town's, junction's or plot's at the ends; else the countryside's off the verge.
                var ended = new bool[count];
                for (int y = 0; y < s.height; y++)
                    for (int x = 0; x < s.width; x++)
                    {
                        var w = s.ToWorld(new Vec2(x + 0.5, y + 0.5));
                        foreach (var e in ends) if (e.Contains(w.x, w.y)) ended[y * s.width + x] = true;
                    }
                yield return "/tiles";
                // Off the verge, the countryside's: its hills rise there (CountyTerrain), and no car goes.
                var toVerge = new double[count];
                foreach (var part in Near(s, verge, DRAWN + 1, toVerge, i => !ended[i])) yield return part;
                bool OnVerge(int i) => !ended[i] && toVerge[i] <= DRAWN;
                // On it, the stretch whose road it's nearest. A tile on the verge is within DRAWN + OVERLAP + INSET
                // of this stretch's own road, so the nearest is always within this reach (and so measured exactly).
                List<double[]> toRoad = null;
                if (near.Count > 1)
                {
                    toRoad = new List<double[]>();
                    foreach (var (_, road) in near)
                    {
                        var d = new double[count];
                        foreach (var part in Near(s, road, DRAWN + OVERLAP + CountyMap.INSET + 2, d, OnVerge)) yield return part;
                        toRoad.Add(d);
                    }
                }
                for (int y = 0; y < s.height; y++)
                {
                    if (y % ROWS_A_STEP == ROWS_A_STEP - 1) yield return "/tiles";
                    for (int x = 0; x < s.width; x++)
                    {
                        int i = y * s.width + x;
                        bool theirs = ended[i];
                        if (!theirs && toVerge[i] > DRAWN)
                        {
                            if (forecourts.Count == 0 || !Forecourt(i)) m.foreign[i] = TownModel.COUNTRYSIDE;
                            continue;
                        }
                        if (!theirs && toRoad != null)
                        {
                            Space best = s;
                            double bestD = double.PositiveInfinity;
                            for (int k = 0; k < near.Count; k++)
                            {
                                double d = toRoad[k][i];
                                if (d < bestD - 1e-9)
                                {
                                    bestD = d;
                                    best = near[k].seg;
                                }
                            }
                            theirs = best != s;
                        }
                        if (theirs) m.foreign[i] = Trackside(i) ? TownModel.TRACKSIDE : (byte)1;
                    }
                }
            }
            else if (s.kind == SpaceKind.Station)
            {
                foreach (var part in Station(map, s, m)) yield return part;
                // A path from the town's edge, beside the highway, to the crossing over to the platform.
                var way = StationPath(map, s);
                if (way != null)
                {
                    int a = Node(way[0]), b = Node(way[way.Count - 1]);
                    g.edges.Add(new RoadEdge { id = g.edges.Count, from = a, to = b, kind = RoadKind.Path, points = way });
                }
            }
            else
            {
                // A crossroads (or a bend, or a T) through the middle.
                var mid = new Vec2(s.width / 2 + 0.5, s.height / 2 + 0.5);
                foreach (var side in s.sides)
                {
                    var e = Compass.GateEdge(side, s.width, s.height);
                    Road(new List<Vec2> { e, mid });
                    m.gates.Add(e);
                }
                m.center = mid;
                m.downtown = mid;
            }
            m.roads = RoadGraphOps.Compact(g);
            if (s.kind != SpaceKind.Station) m.spawn = m.center;
            yield return "/roads";
            m = new RasterizeStage().Run(m, Rng.Stage(seed, "rasterize"));
            if (s.kind == SpaceKind.Highway)
            {
                // Paved where it overlaps the next stretch (so the car's on road on both), but each draws,
                // names and lights only its own stretch: the two meet at the cut.
                var hw = map.highways[s.highway];
                var own = new List<Vec2>();
                foreach (var q in CountyMap.Stretch(hw, s.s0, s.s1)) own.Add(s.ToLocal(q));
                own = Geo.SimplifyRDP(own, 0.05, (a, b) => true);
                var trimmed = new GraphBuilder();
                trimmed.nodes.Add(new RoadNode { id = 0, at = own[0] });
                trimmed.nodes.Add(new RoadNode { id = 1, at = own[own.Count - 1] });
                trimmed.edges.Add(new RoadEdge { id = 0, from = 0, to = 1, kind = RoadKind.Main, points = own });
                m.roads = RoadGraphOps.Compact(trimmed);
            }
            done(m);
        }
    }
}

// The land shaped to an editor's drawn streets (Skeleton.streets; docs/street-editor.md §15). The street planner
// keeps its own streets off water and cliffs, but a drawn street goes where it was drawn, so the land gives way:
//
// - Dry under it and a shore past its sidewalks (SHORE): a lake it clips, or runs beside, is pushed back, its new
//   edge a beach. A real crossing (its middle over the lake for CROSSING or more) stays water and is bridged, but
//   its approaches get the same clean banks, so a bridge starts and ends square at the water.
// - A piece of lake the street leaves smaller than MIN_POND is filled: no puddles against a kerb.
// - Graded: a profile of heights along its middle, smoothed and held under maxRoadSlope (GRADE of it), its ends
//   and wherever it meets a main road left at the land's own height. Its middle (BED either side) is set to the
//   profile, leaning a little with the land across it (LEAN).
// - Everything between that and the land as it was (the rest of its width, its embankments, the lake it dries, the
//   puddles it fills) settles to the smoothest ground there is between them: each tile the average of its
//   neighbours, over and over. An embankment is as wide as it needs to be to stay lawn, not rock (BANK_GRADE).
// - Last, its width is gone over for any step steeper than a street may climb.
//
// A main road's ground (not water under it) isn't touched, and rivers are drawn from their own lines, not the
// heightmap: a drawn street crosses one on a bridge, as the generator's do. Only the heightmap changes; the streets
// stage runs this before planning, so everything after (blocks, lots, the tiles the game draws) sees the new land.
// A town with no drawn streets is untouched. Pure: no random numbers. `Checks drawnroads` tests it.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Model;

namespace Porchlight.Gen
{
    public static class Banks
    {
        /// <summary>Dry ground kept between a drawn street's sidewalk and the water (tiles).</summary>
        public const double SHORE = 1.0;
        /// <summary>A drawn street whose middle runs over one lake for this long, or longer, crosses it on a bridge (tiles); shorter, the lake is filled under it.</summary>
        public const double CROSSING = 4.0;
        /// <summary>A piece of lake a drawn street leaves with fewer tiles than this is filled.</summary>
        public const int MIN_POND = 12;
        /// <summary>How high filled ground stands over the water: under the beach's height, so a tile left beside water is sand.</summary>
        const float FILL = 0.01f;
        /// <summary>How finely a street's middle is walked for its crossings (tiles).</summary>
        const double STEP = 0.25;
        /// <summary>The steepest a drawn street is graded to, against maxRoadSlope (a tile's rise to the next).</summary>
        const double GRADE = 0.8;
        /// <summary>An embankment's steepness against rockSlope, and its narrowest and widest (tiles).</summary>
        const double BANK_GRADE = 0.3, BANK_MIN = 4, BANK_MAX = 10;
        /// <summary>How far either side of a drawn street's middle its ground is set to its profile (tiles); out to its edge it settles with the bank, so it can lean with a hillside.</summary>
        const double BED = 1.25;
        /// <summary>How far the bed may lean across, against maxRoadSlope, a tile.</summary>
        const double LEAN = 0.5;
        /// <summary>How many times the free ground settles (enough for an embankment BANK_MAX wide to come smooth).</summary>
        const int SETTLE_PASSES = 200;
        /// <summary>How many times the streets' width is gone over for steps too steep.</summary>
        const int LIMIT_PASSES = 80;
        /// <summary>How many tiles either way the profile is averaged over, and how many times.</summary>
        const int PROFILE_SPAN = 4, PROFILE_PASSES = 3;

        /// <summary>How far from a drawn street's middle the land is dried: its sidewalk's outer edge, and the shore.</summary>
        public static double Reach(SkeletonRoad s, GenParams p) => Raster.RoadReach(s.kind == RoadKind.Path ? RoadKind.Path : RoadKind.Street, p) + SHORE;

        /// <summary>
        /// The heights a drawn street is graded to along its middle, a sample every STEP: the land's (over water, the
        /// nearest dry sample's), averaged, then held to `grade` a tile from each end in turn. Its ends and the samples
        /// on `fixedGround` keep the land's own height.
        /// </summary>
        public static double[] Profile(IReadOnlyList<Vec2> pts, float[] hm, byte[] wet, byte[] fixedGround, int w, int h, double grade, double floor)
        {
            double len = Geo.PolylineLength(pts);
            int n = Math.Max(2, (int)Math.Ceiling(len / STEP) + 1);
            var z = new double[n];
            var dry = new bool[n];
            var anchor = new bool[n];
            for (int k = 0; k < n; k++)
            {
                var at = Geo.PolylinePointAt(pts, Math.Min(len, k * STEP));
                int x = Math.Max(0, Math.Min(w - 1, (int)Math.Floor(at.x))), y = Math.Max(0, Math.Min(h - 1, (int)Math.Floor(at.y)));
                int i = Grid.Index(x, y, w);
                dry[k] = wet[i] == 0;
                z[k] = Math.Max(floor, hm[i]);
                anchor[k] = dry[k] && (k == 0 || k == n - 1 || fixedGround[i] != 0);
            }
            // Over water: the nearest dry sample's height.
            var before = new int[n];
            var after = new int[n];
            for (int k = 0, last = -1; k < n; k++) { if (dry[k]) last = k; before[k] = last; }
            for (int k = n - 1, last = -1; k >= 0; k--) { if (dry[k]) last = k; after[k] = last; }
            var land = (double[])z.Clone();
            for (int k = 0; k < n; k++)
            {
                if (dry[k] || (before[k] < 0 && after[k] < 0)) continue;
                land[k] = z[before[k] < 0 || (after[k] >= 0 && after[k] - k < k - before[k]) ? after[k] : before[k]];
            }
            z = (double[])land.Clone();
            int span = (int)Math.Round(PROFILE_SPAN / STEP);
            for (int pass = 0; pass < PROFILE_PASSES; pass++)
            {
                var next = new double[n];
                for (int k = 0; k < n; k++)
                {
                    if (anchor[k]) { next[k] = land[k]; continue; }
                    double sum = 0;
                    int c = 0;
                    for (int j = Math.Max(0, k - span); j <= Math.Min(n - 1, k + span); j++) { sum += z[j]; c++; }
                    next[k] = sum / c;
                }
                z = next;
            }
            // No steeper than `grade`: forward, then back (the anchors stay; the samples between give way).
            double most = grade * STEP;
            for (int k = 1; k < n; k++) if (!anchor[k]) z[k] = Math.Max(z[k - 1] - most, Math.Min(z[k - 1] + most, z[k]));
            for (int k = n - 2; k >= 0; k--) if (!anchor[k]) z[k] = Math.Max(z[k + 1] - most, Math.Min(z[k + 1] + most, z[k]));
            for (int k = 0; k < n; k++) z[k] = Math.Max(floor, z[k]);
            return z;
        }

        /// <summary>
        /// The stretches (arc positions, from..to) of a drawn street's middle that cross a lake on a bridge: over
        /// lake water for CROSSING or more without a break. Measured on the land as the terrain made it.
        /// </summary>
        public static List<(double from, double to)> Crossings(IReadOnlyList<Vec2> pts, byte[] lake, int w, int h)
        {
            var o = new List<(double, double)>();
            double len = Geo.PolylineLength(pts);
            double start = -1;
            for (double s = 0; ; s += STEP)
            {
                bool last = s >= len;
                var at = Geo.PolylinePointAt(pts, Math.Min(s, len));
                int x = (int)Math.Floor(at.x), y = (int)Math.Floor(at.y);
                bool wet = Grid.InBounds(x, y, w, h) && lake[Grid.Index(x, y, w)] != 0;
                if (wet && start < 0) start = s;
                if ((!wet || last) && start >= 0)
                {
                    double end = wet ? len : s;
                    if (end - start >= CROSSING) o.Add((start, end));
                    start = -1;
                }
                if (last) break;
            }
            return o;
        }

        /// <summary>Where along `pts` (arc length) the point nearest `c` is, and how far off it is.</summary>
        static (double at, double d) Along(Vec2 c, IReadOnlyList<Vec2> pts, double[] cum)
        {
            var hit = Geo.ClosestOnPolyline(c, pts);
            return (cum[hit.seg] + hit.t * Geo.Dist(pts[hit.seg], pts[Math.Min(hit.seg + 1, pts.Count - 1)]), hit.d);
        }

        static double[] Cumulative(IReadOnlyList<Vec2> pts)
        {
            var cum = new double[pts.Count];
            for (int k = 1; k < pts.Count; k++) cum[k] = cum[k - 1] + Geo.Dist(pts[k - 1], pts[k]);
            return cum;
        }

        static bool Bridged(double at, List<(double from, double to)> crossings)
        {
            foreach (var (from, to) in crossings) if (at > from && at < to) return true;
            return false;
        }

        /// <summary>The heightmap with the land shaped round the drawn streets, or null if it needn't change.</summary>
        public static float[] AroundDrawn(TownModel model, IReadOnlyList<SkeletonRoad> streets)
        {
            if (streets == null || streets.Count == 0) return null;
            int w = model.width, h = model.height;
            var p = model.@params;
            var src = model.heightmap;
            float wl = (float)model.waterLevel;
            float dry = wl + FILL;
            var lake = Raster.LakeMask(model);
            var river = Raster.RiverMask(model);
            var wet = new byte[w * h];
            for (int i = 0; i < wet.Length; i++) wet[i] = (byte)(lake[i] | river[i]);
            // The ground under the roads already laid (the main roads) is theirs: never shaped. Looked for only where the
            // drawn streets could shape.
            double near = Raster.RoadHalfWidth(RoadKind.Street, p) + 0.5 + BANK_MAX + 1;
            double ax = double.MaxValue, ay = double.MaxValue, bx = double.MinValue, by = double.MinValue;
            foreach (var s in streets)
                if (s.points != null)
                    foreach (var q in s.points) { ax = Math.Min(ax, q.x); ay = Math.Min(ay, q.y); bx = Math.Max(bx, q.x); by = Math.Max(by, q.y); }
            var fixedGround = new byte[w * h];
            foreach (var e in model.roads?.edges ?? new List<RoadEdge>())
            {
                double r = Raster.RoadHalfWidth(e.kind, p) + 0.5;
                var box = Geo.PolygonBounds(e.points);
                int fx0 = (int)Math.Max(Math.Max(0, Math.Floor(box.x0 - r)), Math.Floor(ax - near)), fx1 = (int)Math.Min(Math.Min(w - 1, Math.Ceiling(box.x1 + r)), Math.Ceiling(bx + near));
                int fy0 = (int)Math.Max(Math.Max(0, Math.Floor(box.y0 - r)), Math.Floor(ay - near)), fy1 = (int)Math.Min(Math.Min(h - 1, Math.Ceiling(box.y1 + r)), Math.Ceiling(by + near));
                for (int y = fy0; y <= fy1; y++)
                    for (int x = fx0; x <= fx1; x++)
                        if (Geo.DistToPolyline(new Vec2(x + 0.5, y + 0.5), e.points) < r) fixedGround[Grid.Index(x, y, w)] = 1;
            }
            var hm = (float[])src.Clone();
            // What each tile is to the shaping: left as it is (0), the road's bed, set to its profile (ROAD), or free to
            // settle between (FREE); and whether it must end up dry (`keepDry`).
            const byte ROAD = 1, FREE = 2;
            var role = new byte[w * h];
            var keepDry = new bool[w * h];
            // Within a drawn street's reach: its puddles are looked for here.
            var corridor = new byte[w * h];
            double roadHalf = Raster.RoadHalfWidth(RoadKind.Street, p) + 0.5;
            // A main road's ground stays, but not water under it (its bridge, where a drawn street meets it at the shore).
            bool Shapeable(int i) => river[i] == 0 && (fixedGround[i] == 0 || lake[i] != 0);
            // Beside a main road's ground: not set to the profile, but settled between the two.
            bool NearFixed(int x, int y)
            {
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (Grid.InBounds(nx, ny, w, h) && fixedGround[Grid.Index(nx, ny, w)] != 0 && lake[Grid.Index(nx, ny, w)] == 0) return true;
                    }
                return false;
            }
            // Under a drawn street's width (not a main road's ground): held under maxRoadSlope tile to tile at the last.
            var strip = new bool[w * h];
            // A road's bed where drawn streets' beds overlap (where they meet): their profiles blended, the nearer counting
            // for more, so there's no step between one street's ground and the next.
            var bedSum = new double[w * h];
            var bedWeight = new double[w * h];

            foreach (var s in streets)
            {
                if (s.points == null || s.points.Count < 2) continue;
                var pts = s.points;
                var cum = Cumulative(pts);
                var crossings = Crossings(pts, lake, w, h);
                double reach = Reach(s, p);
                var z = Profile(pts, src, wet, fixedGround, w, h, p.maxRoadSlope * GRADE, dry);
                double outer = Math.Max(reach, roadHalf + BANK_MAX);
                var box = Geo.PolygonBounds(pts);
                int x0 = Math.Max(0, (int)Math.Floor(box.x0 - outer)), x1 = Math.Min(w - 1, (int)Math.Ceiling(box.x1 + outer));
                int y0 = Math.Max(0, (int)Math.Floor(box.y0 - outer)), y1 = Math.Min(h - 1, (int)Math.Ceiling(box.y1 + outer));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int i = Grid.Index(x, y, w);
                        var (at, d) = Along(new Vec2(x + 0.5, y + 0.5), pts, cum);
                        if (d >= outer) continue;
                        // The tile reaches the dry corridor if any of it is within reach: its middle, less half its diagonal.
                        bool inReach = d - 0.7071 < reach;
                        if (inReach) corridor[i] = 1;
                        if (!Shapeable(i)) continue;
                        bool bridgeWater = lake[i] != 0 && Bridged(at, crossings);
                        if (bridgeWater) continue;
                        if (d <= roadHalf && !(fixedGround[i] != 0 && lake[i] == 0)) strip[i] = true;
                        double zk = z[Math.Max(0, Math.Min(z.Length - 1, (int)Math.Round(at / STEP)))];
                        // Its bed, but not beside a main road's ground: that settles between the two.
                        if (d <= BED && !NearFixed(x, y))
                        {
                            // Leaning with the land across it, half the steepest a road may climb a tile at most (so with the profile along
                            // it, a diagonal step is still under maxRoadSlope).
                            var mid = Geo.PolylinePointAt(pts, at);
                            int mx = Math.Max(0, Math.Min(w - 1, (int)Math.Floor(mid.x))), my = Math.Max(0, Math.Min(h - 1, (int)Math.Floor(mid.y)));
                            double lean = wet[i] != 0 || wet[Grid.Index(mx, my, w)] != 0 ? 0 : src[i] - src[Grid.Index(mx, my, w)];
                            double most = p.maxRoadSlope * LEAN * d;
                            double bed = Math.Max(dry, zk + Math.Max(-most, Math.Min(most, lean)));
                            double weight = 1 / ((d + 0.25) * (d + 0.25));
                            bedSum[i] += bed * weight;
                            bedWeight[i] += weight;
                            role[i] = ROAD;
                            hm[i] = (float)(bedSum[i] / bedWeight[i]);
                            keepDry[i] = true;
                            continue;
                        }
                        // The embankment: as wide as it needs to come back to the land at BANK_GRADE of rockSlope.
                        double bank = Math.Max(BANK_MIN, Math.Min(BANK_MAX, Math.Abs(Math.Max(src[i], wl) - zk) / (p.rockSlope * BANK_GRADE)));
                        bool inBank = d < roadHalf + bank;
                        if (fixedGround[i] != 0 && lake[i] == 0) continue;
                        if (role[i] == ROAD || !(inBank || (inReach && lake[i] != 0))) continue;
                        role[i] = FREE;
                        if (inReach || lake[i] == 0) keepDry[i] = true;
                    }
            }

            // A piece of lake left beside a drawn street too small to be a pond: free to settle, and dry.
            var left = new byte[w * h];
            for (int i = 0; i < left.Length; i++) left[i] = lake[i] != 0 && river[i] == 0 && !keepDry[i] ? (byte)1 : (byte)0;
            var seen = new bool[w * h];
            var queue = new List<int>();
            for (int i0 = 0; i0 < left.Length; i0++)
            {
                if (left[i0] == 0 || seen[i0]) continue;
                queue.Clear();
                queue.Add(i0);
                seen[i0] = true;
                bool touches = false;
                // Flood the whole piece (marking it seen), but only its size up to MIN_POND matters.
                for (int q = 0; q < queue.Count; q++)
                {
                    int i = queue[q];
                    int x = i % w, y = i / w;
                    foreach (var (dx, dy) in Grid.DIRS8)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (!Grid.InBounds(nx, ny, w, h)) continue;
                        int j = Grid.Index(nx, ny, w);
                        if (corridor[j] != 0) touches = true;
                        if ((dx == 0 || dy == 0) && left[j] != 0 && !seen[j])
                        {
                            seen[j] = true;
                            queue.Add(j);
                        }
                    }
                }
                if (!touches || queue.Count >= MIN_POND) continue;
                foreach (int i in queue)
                    if (fixedGround[i] == 0)
                    {
                        role[i] = FREE;
                        keepDry[i] = true;
                    }
            }

            // Settle the free ground: each tile the average of its neighbours, over and over (the smoothest ground between
            // the road's bed and the land as it was). Water a free tile looks across to counts as its surface; one that
            // must be dry stays a little above it.
            var free = new List<int>();
            for (int i = 0; i < role.Length; i++)
                if (role[i] == FREE)
                {
                    free.Add(i);
                    if (keepDry[i] && hm[i] < dry) hm[i] = dry;
                }
            if (free.Count == 0 && Array.IndexOf(role, ROAD) < 0) return null;
            Settle(hm, free, role, keepDry, wet, w, h, wl, dry, SETTLE_PASSES);
            // The streets' width held under the slope a street may climb, tile to tile (the bed's lean and its profile
            // together can come to more on a slant): each step too steep shared out between its two tiles (all of it to
            // the strip's side, against ground that isn't the strip's), over and over. Then the banks settle round it.
            double limit = p.maxRoadSlope * 0.9;
            var stripList = new List<int>();
            for (int i = 0; i < strip.Length; i++) if (strip[i]) stripList.Add(i);
            for (int pass = 0; pass < LIMIT_PASSES; pass++)
            {
                bool any = false;
                foreach (int i in stripList)
                {
                    int x = i % w, y = i / w;
                    foreach (var (dx, dy) in Grid.DIRS4)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (!Grid.InBounds(nx, ny, w, h)) continue;
                        int j = Grid.Index(nx, ny, w);
                        if (river[j] != 0 || hm[j] < wl) continue;
                        double diff = hm[i] - hm[j];
                        if (Math.Abs(diff) <= limit) continue;
                        double over = diff - Math.Sign(diff) * limit;
                        if (strip[j])
                        {
                            hm[i] = (float)Math.Max(dry, hm[i] - over / 2);
                            hm[j] = (float)Math.Max(dry, hm[j] + over / 2);
                        }
                        else hm[i] = (float)Math.Max(dry, hm[i] - over);
                        any = true;
                    }
                }
                if (!any) break;
            }
            var outside = free.FindAll(i => !strip[i]);
            Settle(hm, outside, role, keepDry, wet, w, h, wl, dry, SETTLE_PASSES / 2);
            for (int i = 0; i < hm.Length; i++) if (hm[i] != src[i]) return hm;
            return null;
        }

        /// <summary>Each of `free` the average of its four neighbours, `passes` times (water a tile looks across to counts as its surface; one kept dry stays above it).</summary>
        static void Settle(float[] hm, List<int> free, byte[] role, bool[] keepDry, byte[] wet, int w, int h, float wl, float dry, int passes)
        {
            for (int pass = 0; pass < passes; pass++)
            {
                foreach (int i in free)
                {
                    int x = i % w, y = i / w;
                    double sum = 0;
                    int n = 0;
                    foreach (var (dx, dy) in Grid.DIRS4)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (!Grid.InBounds(nx, ny, w, h)) continue;
                        int j = Grid.Index(nx, ny, w);
                        sum += role[j] == 0 && wet[j] != 0 ? Math.Max(hm[j], wl) : hm[j];
                        n++;
                    }
                    if (n == 0) continue;
                    float v = (float)(sum / n);
                    hm[i] = keepDry[i] ? Math.Max(dry, v) : v;
                }
            }
        }
    }
}

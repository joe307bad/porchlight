// The town's skate park: one of its parks on the outskirts, fenced off, with a
// concrete plaza of ramps on one side and a dirt track on the other. Like the
// parks' own kit (Parks.cs), it's worked out from the town as it stands (its
// model), never by the generator, so the saved towns don't change: the same
// town always has the same skate park, in the game, the server and the checks.
//
// Its yard is the biggest rectangle of grass in the park chosen: of the parks
// whose yard is big enough for the track and the plaza, the one furthest out
// (its yard's middle as a share of the town's radius, up to the edge of town),
// a bigger yard winning a near tie. Its gate is on the side nearest the middle
// of town.
//
// The ramps are ridden by their surface: Surface(x, y) is how high the ground
// is under any point in the yard (0 outside it), and whether it's dirt, worked
// out from each piece's profile. Tools~/skatepark/skatepark.py builds each
// piece's model to the same profile, so what you ride is what you see.
//
// Yard terms: u runs along the yard's long side (0 to length), v across it
// from the gate's side (0) to the back (depth). Each piece stands at a point
// in the map with a heading, its profile running along its own forward (the
// model's +z), from 0 at its run-in edge.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Model;

namespace Porchlight.Explore
{
    /// <summary>A skate park piece (Catalog.SKATEPARK names each one's model, in this order).</summary>
    public enum RampKind
    {
        QuarterPipe, HalfPipe, Kicker, Bank, Funbox, Ledge, Rail,
        StartHill, Rollers, Tabletop, Double, Berm,
        Gate, Sign, Floodlight,
    }

    public struct Ramp
    {
        public RampKind kind;
        /// <summary>Its origin (map tiles): the middle of its run-in edge (a berm's: the middle of its curve).</summary>
        public Vec2 at;
        /// <summary>The way its profile runs, a unit vector in map space (the model's +z).</summary>
        public Vec2 front;

        /// <summary>Its heading as the game turns a model (Coords.Yaw): facing map direction (sin r, cos r).</summary>
        public double Heading => DetMath.Atan2(front.x, front.y);

        /// <summary>A unit vector across it, square to its front (the model's +x).</summary>
        public Vec2 Side => new Vec2(-front.y, front.x);

        /// <summary>A map point in its own terms: across (u, the model's x) and along its profile (v).</summary>
        public (double u, double v) Local(double x, double y)
        {
            double dx = x - at.x, dy = y - at.y;
            var s = Side;
            return (dx * s.x + dy * s.y, dx * front.x + dy * front.y);
        }

        /// <summary>Its own terms back to the map.</summary>
        public Vec2 Map(double u, double v)
        {
            var s = Side;
            return new Vec2(at.x + s.x * u + front.x * v, at.y + s.y * u + front.y * v);
        }
    }

    /// <summary>The skate park: its yard, its gate, and what's in it.</summary>
    public sealed class SkatePark
    {
        /// <summary>The yard's corners (map tiles, a rectangle on the grid).</summary>
        public int x0, y0, x1, y1;
        /// <summary>The park (its block) it's made of.</summary>
        public int blockId;
        /// <summary>The side its gate's on (facing the middle of town).</summary>
        public Facing front;
        /// <summary>The middle of its gate (map tiles), on the fence line, and the way out through it (a unit vector).</summary>
        public Vec2 gate, outward;
        /// <summary>The ramps, the track's pieces, and the gate, sign and lights.</summary>
        public readonly List<Ramp> ramps = new List<Ramp>();
        /// <summary>The dirt track's middle line, a closed loop (map tiles), and the plaza's concrete (a rectangle: x0, y0, x1, y1).</summary>
        public readonly List<Vec2> track = new List<Vec2>();
        public double plazaX0, plazaY0, plazaX1, plazaY1;
        /// <summary>The track's dirt, as rectangles (x0, y0, x1, y1) and the berms' half rings (its Ramp entries).</summary>
        public readonly List<double[]> dirt = new List<double[]>();

        /// <summary>How wide the dirt track is (tiles).</summary>
        public const double TRACK_WIDTH = 1.4;
        /// <summary>A berm's inner and outer radius (tiles): the track's middle runs round at TRACK_RADIUS.</summary>
        public const double BERM_INNER = 1.0, BERM_OUTER = 2.4, TRACK_RADIUS = 1.7;
        /// <summary>How far in from the park's grass the fence stands (tiles), and how far in from the fence anything stands.</summary>
        public const double FENCE_IN = 0.6, KEEP_IN = 0.4;
        /// <summary>The smallest yard (tiles) that holds the track and the plaza side by side: its long side, then its short side.</summary>
        public const int MIN_LENGTH = 17, MIN_DEPTH = 7;
        /// <summary>The track's share of a yard's length (the plaza has the rest), and the shortest track (tiles along the yard).</summary>
        const double TRACK_SHARE = 0.55, MIN_TRACK = 12;
        /// <summary>Clear ground in front of a ramp's run-in edge (tiles), to get up speed at it, and between pieces.</summary>
        const double RUN_UP = 1.4, CLEARANCE = 0.5;
        /// <summary>The gate's opening (tiles).</summary>
        public const double GATE_WIDTH = 1.4;
        /// <summary>A step up you can't ride or walk up (tiles): a wall.</summary>
        public const double STEP = 0.08;

        public int Length => front == Facing.N || front == Facing.S ? x1 - x0 : y1 - y0;
        public int Depth => front == Facing.N || front == Facing.S ? y1 - y0 : x1 - x0;

        public bool Contains(double x, double y) => x >= x0 && x <= x1 && y >= y0 && y <= y1;

        /// <summary>Inside the fence (tiles in from it: `margin`, negative for a little outside).</summary>
        public bool Inside(double x, double y, double margin = 0) =>
            x >= x0 + FENCE_IN + margin && x <= x1 - FENCE_IN - margin && y >= y0 + FENCE_IN + margin && y <= y1 - FENCE_IN - margin;

        /// <summary>Yard terms (u along it, v in from the gate's side) to the map.</summary>
        public Vec2 Yard(double u, double v) => front switch
        {
            Facing.S => new Vec2(x0 + u, y1 - v),
            Facing.N => new Vec2(x1 - u, y0 + v),
            Facing.E => new Vec2(x1 - v, y1 - u),
            _ => new Vec2(x0 + v, y0 + u),
        };

        /// <summary>A direction in yard terms (along u, in along v) to the map.</summary>
        public Vec2 YardDir(double du, double dv)
        {
            var o = Yard(0, 0);
            var p = Yard(du, dv);
            return new Vec2(p.x - o.x, p.y - o.y);
        }

        /// <summary>
        /// The town's skate park, or null if no park's big enough. Needs only the model (Parks.All), so the maps can
        /// draw it before the town's laid out.
        /// </summary>
        public static SkatePark Find(TownModel model)
        {
            int w = model.width;
            SkatePark best = null;
            double bestScore = double.NegativeInfinity;
            foreach (var p in Parks.All(model))
            {
                var r = BiggestRectangle(p.tiles, w);
                if (r == null) continue;
                var (rx0, ry0, rx1, ry1) = r.Value;
                int len = Math.Max(rx1 - rx0, ry1 - ry0), dep = Math.Min(rx1 - rx0, ry1 - ry0);
                if (len < MIN_LENGTH || dep < MIN_DEPTH) continue;
                double mx = (rx0 + rx1) / 2.0, my = (ry0 + ry1) / 2.0;
                double out_ = Numbers.Hypot(mx - model.center.x, my - model.center.y) / Math.Max(1, model.townRadius);
                // Out to the edge of town, and a bigger yard a little better.
                double score = Math.Min(1.1, out_) + 0.002 * len * dep;
                if (score <= bestScore) continue;
                bestScore = score;
                best = new SkatePark { x0 = rx0, y0 = ry0, x1 = rx1, y1 = ry1, blockId = p.blockId };
            }
            if (best == null) return null;
            best.Lay(model);
            return best;
        }

        /// <summary>
        /// The biggest axis-aligned rectangle (by area, then the squarer) made only of these tiles, as tile corners
        /// (x0, y0, x1, y1, the far corners exclusive), or null for none.
        /// </summary>
        public static (int x0, int y0, int x1, int y1)? BiggestRectangle(List<int> tiles, int w)
        {
            if (tiles.Count == 0) return null;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (int t in tiles)
            {
                int x = t % w, y = t / w;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
            int bw = maxX - minX + 1, bh = maxY - minY + 1;
            var on = new bool[bw * bh];
            foreach (int t in tiles) on[(t / w - minY) * bw + (t % w - minX)] = true;
            // Row by row, how many tiles run up from each; the biggest rectangle under that skyline (a stack).
            var height = new int[bw];
            (int x0, int y0, int x1, int y1)? best = null;
            long bestArea = 0;
            int bestMin = 0;
            var stack = new List<int>();
            for (int y = 0; y < bh; y++)
            {
                for (int x = 0; x < bw; x++) height[x] = on[y * bw + x] ? height[x] + 1 : 0;
                stack.Clear();
                for (int x = 0; x <= bw; x++)
                {
                    int hx = x < bw ? height[x] : 0;
                    while (stack.Count > 0 && height[stack[stack.Count - 1]] >= hx)
                    {
                        int top = height[stack[stack.Count - 1]];
                        stack.RemoveAt(stack.Count - 1);
                        int left = stack.Count == 0 ? 0 : stack[stack.Count - 1] + 1;
                        int width = x - left;
                        long area = (long)width * top;
                        int squat = Math.Min(width, top);
                        if (top > 0 && (area > bestArea || area == bestArea && squat > bestMin))
                        {
                            bestArea = area;
                            bestMin = squat;
                            best = (minX + left, minY + y - top + 1, minX + x, minY + y + 1);
                        }
                    }
                    stack.Add(x);
                }
            }
            return best;
        }

        /// <summary>Its gate's side (a long side, onto a road or path, towards the middle of town if both are), and everything in it.</summary>
        void Lay(TownModel model)
        {
            double mx = (x0 + x1) / 2.0, my = (y0 + y1) / 2.0;
            bool wide = x1 - x0 >= y1 - y0;
            var sides = wide ? new[] { Facing.S, Facing.N } : new[] { Facing.E, Facing.W };
            Facing pick = sides[0];
            double bestScore = double.NegativeInfinity;
            foreach (var side in sides)
            {
                front = side;
                var g = Yard(GateU(), 0);
                var o = YardDir(0, -1);
                double toCentre = (model.center.x - mx) * o.x + (model.center.y - my) * o.y;
                double road = RoadOut(model, g, o);
                double score = (road < 0 ? -100 : -road) + (toCentre > 0 ? 1 : 0);
                if (score > bestScore)
                {
                    bestScore = score;
                    pick = side;
                }
            }
            front = pick;
            double L = Length, D = Depth;
            double trackLen = GateU();
            gate = Yard(trackLen, FENCE_IN);
            outward = YardDir(0, -1);
            ramps.Add(new Ramp { kind = RampKind.Gate, at = gate, front = new Vec2(-outward.x, -outward.y) });
            ramps.Add(new Ramp { kind = RampKind.Sign, at = Yard(trackLen + GATE_WIDTH / 2 + 0.9, FENCE_IN - 0.25), front = outward });
            LayTrack(trackLen, D);
            LayPlaza(trackLen, L, D);
            // Floodlights in the corners, just inside the fence, facing in.
            double c = FENCE_IN + 0.2;
            foreach (var (u, v) in new[] { (c, c), (L - c, c), (c, D - c), (L - c, D - c) })
            {
                var at = Yard(u, v);
                var to = Yard(L / 2, D / 2);
                double fx = to.x - at.x, fy = to.y - at.y, n = Numbers.Hypot(fx, fy);
                ramps.Add(new Ramp { kind = RampKind.Floodlight, at = at, front = new Vec2(fx / n, fy / n) });
            }
        }

        /// <summary>Where the gate is along the yard (u): between the track and the plaza.</summary>
        double GateU()
        {
            double L = Length;
            return Math.Min(L - 5, Math.Max(MIN_TRACK, Math.Floor(L * TRACK_SHARE)));
        }

        /// <summary>How far out from `at` along `dir` the nearest road, path or plaza is (tiles, up to 6), or -1 for none.</summary>
        static double RoadOut(TownModel model, Vec2 at, Vec2 dir)
        {
            for (double d = 0.25; d <= 6; d += 0.25)
            {
                int x = (int)Math.Floor(at.x + dir.x * d), y = (int)Math.Floor(at.y + dir.y * d);
                if (!Grid.InBounds(x, y, model.width, model.height)) return -1;
                byte ov = model.tiles.overlay[Grid.Index(x, y, model.width)];
                if (ov == Overlay.ROAD_MAIN || ov == Overlay.ROAD_STREET || ov == Overlay.PATH || ov == Overlay.PLAZA || ov == Overlay.BRIDGE) return d;
            }
            return -1;
        }

        /// <summary>The dirt track: a loop of two straights round two berms, along the yard's first `len` tiles.</summary>
        void LayTrack(double len, double D)
        {
            // The loop's ends are the berms' middles; its two straights run between them, TRACK_RADIUS either side
            // of the loop's line along the yard.
            double cv = D / 2;
            double e0 = FENCE_IN + KEEP_IN + BERM_OUTER, e1 = len - KEEP_IN - BERM_OUTER;
            if (e1 - e0 < 2) e1 = e0 + 2;
            double near = cv - TRACK_RADIUS, far = cv + TRACK_RADIUS;
            var along = YardDir(1, 0);
            var back = YardDir(-1, 0);
            // Berms: one at each end, opening onto the straights.
            ramps.Add(new Ramp { kind = RampKind.Berm, at = Yard(e1, cv), front = along });
            ramps.Add(new Ramp { kind = RampKind.Berm, at = Yard(e0, cv), front = back });
            // The dirt under the straights.
            foreach (double sv in new[] { near, far })
            {
                var a = Yard(e0, sv - TRACK_WIDTH / 2);
                var b = Yard(e1, sv + TRACK_WIDTH / 2);
                dirt.Add(new[] { Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Max(a.x, b.x), Math.Max(a.y, b.y) });
            }
            // The near straight runs along u (the start hill, rollers and the tabletop), the far one back (the double and more rollers).
            double run = e1 - e0;
            var outbound = new List<(RampKind kind, double length)> { (RampKind.StartHill, 3.3), (RampKind.Rollers, 2.1), (RampKind.Tabletop, 2.0), (RampKind.Rollers, 2.1) };
            var inbound = new List<(RampKind kind, double length)> { (RampKind.Double, 2.8), (RampKind.Rollers, 2.1), (RampKind.Tabletop, 2.0) };
            LayStraight(outbound, e0, run, near, along, 1);
            LayStraight(inbound, e1, run, far, back, -1);
            // Its middle line, round the loop (for the maps and a race round it).
            track.Clear();
            for (int i = 0; i <= 8; i++) track.Add(Yard(e0 + run * i / 8, near));
            for (int i = 1; i < 12; i++)
            {
                double a = Math.PI * i / 12;
                track.Add(Yard(e1 + TRACK_RADIUS * Math.Sin(a), cv - TRACK_RADIUS * Math.Cos(a)));
            }
            for (int i = 0; i <= 8; i++) track.Add(Yard(e1 - run * i / 8, far));
            for (int i = 1; i < 12; i++)
            {
                double a = Math.PI * i / 12;
                track.Add(Yard(e0 - TRACK_RADIUS * Math.Sin(a), cv + TRACK_RADIUS * Math.Cos(a)));
            }
        }

        /// <summary>Pieces spread along a straight from `from`, `sign` the way it runs along u, as many as fit with room between.</summary>
        void LayStraight(List<(RampKind kind, double length)> pieces, double from, double run, double v, Vec2 dir, int sign)
        {
            const double GAP = 0.8;
            double used = 0;
            var fit = new List<(RampKind kind, double length)>();
            foreach (var p in pieces)
            {
                if (used + p.length + GAP * (fit.Count + 1) > run) break;
                fit.Add(p);
                used += p.length;
            }
            if (fit.Count == 0) return;
            // The start hill is at the very start of its straight; the rest spread out evenly after it.
            bool hill = fit[0].kind == RampKind.StartHill;
            double gap = (run - used) / (fit.Count + (hill ? 0 : 1));
            double at = hill ? 0 : gap;
            foreach (var p in fit)
            {
                ramps.Add(new Ramp { kind = p.kind, at = Yard(from + sign * at, v), front = dir });
                at += p.length + gap;
            }
        }

        /// <summary>A box in yard terms (u0, v0, u1, v1).</summary>
        struct Box
        {
            public double u0, v0, u1, v1;
            public bool Overlaps(Box o, double gap) => u0 < o.u1 + gap && o.u0 < u1 + gap && v0 < o.v1 + gap && o.v0 < v1 + gap;
        }

        /// <summary>
        /// The concrete plaza, from `from` along u to the yard's end. Each piece in turn where it fits best, clear of
        /// the rest and of the ground in front of each ramp (its run-up): a half pipe (or a quarter pipe) at the
        /// back, a funbox in the middle, a kicker near the gate pointing in, a bank at the far end, then a ledge
        /// and a rail wherever there's room.
        /// </summary>
        void LayPlaza(double from, double L, double D)
        {
            double pu0 = from + KEEP_IN, pu1 = L - FENCE_IN - KEEP_IN;
            double pv0 = FENCE_IN + KEEP_IN, pv1 = D - FENCE_IN - KEEP_IN;
            var a = Yard(pu0, FENCE_IN);
            var b = Yard(L - FENCE_IN, D - FENCE_IN);
            plazaX0 = Math.Min(a.x, b.x);
            plazaY0 = Math.Min(a.y, b.y);
            plazaX1 = Math.Max(a.x, b.x);
            plazaY1 = Math.Max(a.y, b.y);
            var taken = new List<Box>();
            // The way in from the gate stays clear.
            taken.Add(new Box { u0 = from - GATE_WIDTH / 2, v0 = 0, u1 = from + GATE_WIDTH / 2 + 0.4, v1 = FENCE_IN + 1.0 });
            // (kind, the way it faces in yard terms (du, dv), how good a spot is (u, v of its middle, 0..1 shares))
            var wants = new List<(RampKind kind, int du, int dv, Func<double, double, double> score)>
            {
                (RampKind.HalfPipe, 0, 1, (u, v) => v),
                (RampKind.QuarterPipe, 0, 1, (u, v) => v),
                (RampKind.Funbox, 1, 0, (u, v) => -Math.Abs(u - 0.5) - Math.Abs(v - 0.5)),
                (RampKind.Kicker, 0, 1, (u, v) => -v - 0.3 * u),
                (RampKind.Bank, 1, 0, (u, v) => u),
                (RampKind.QuarterPipe, -1, 0, (u, v) => -u),
                (RampKind.Ledge, 0, 1, (u, v) => -v + u),
                (RampKind.Rail, 1, 0, (u, v) => -v),
            };
            bool pipe = false;
            foreach (var (kind, du, dv, score) in wants)
            {
                if (kind == RampKind.QuarterPipe && dv == 1 && pipe) continue;
                var (len, width) = Size(kind);
                Box? best = null;
                double bestScore = double.NegativeInfinity;
                double bu = 0, bv = 0;
                for (double u = pu0; u <= pu1; u += 0.25)
                {
                    for (double v = pv0; v <= pv1; v += 0.25)
                    {
                        // (u, v): the box's low corner; the piece's box and its run-up.
                        double su = du != 0 ? len : width, sv = dv != 0 ? len : width;
                        var box = new Box { u0 = u, v0 = v, u1 = u + su, v1 = v + sv };
                        if (box.u1 > pu1 || box.v1 > pv1) continue;
                        bool ramp = kind != RampKind.Ledge && kind != RampKind.Rail;
                        var run = box;
                        if (ramp)
                        {
                            if (dv == 1) run.v0 -= RUN_UP;
                            if (du == 1) run.u0 -= RUN_UP;
                            if (du == -1) run.u1 += RUN_UP;
                            if (run.v0 < pv0 - KEEP_IN || run.u0 < pu0 - KEEP_IN || run.u1 > pu1 + KEEP_IN) continue;
                        }
                        bool clear = true;
                        foreach (var t in taken)
                            if (run.Overlaps(t, CLEARANCE)) { clear = false; break; }
                        if (!clear) continue;
                        double sc = score((u + su / 2 - pu0) / Math.Max(1, pu1 - pu0), (v + sv / 2 - pv0) / Math.Max(1, pv1 - pv0));
                        if (sc <= bestScore) continue;
                        bestScore = sc;
                        best = run;
                        bu = u;
                        bv = v;
                    }
                }
                if (best == null) continue;
                taken.Add(best.Value);
                if (kind == RampKind.HalfPipe || kind == RampKind.QuarterPipe && dv == 1) pipe = true;
                // Its origin: the middle of its run-in edge.
                double su2 = du != 0 ? len : width, sv2 = dv != 0 ? len : width;
                Vec2 at = du == 1 ? Yard(bu, bv + sv2 / 2) : du == -1 ? Yard(bu + su2, bv + sv2 / 2) : Yard(bu + su2 / 2, bv);
                ramps.Add(new Ramp { kind = kind, at = at, front = YardDir(du, dv) });
            }
        }

        // The surface ------------------------------------------------------------------------------

        /// <summary>How long each piece's profile runs (tiles, along its front) and how wide it is (across).</summary>
        public static (double length, double width) Size(RampKind k) => k switch
        {
            RampKind.QuarterPipe => (0.75, 3.0),
            RampKind.HalfPipe => (2.9, 3.0),
            RampKind.Kicker => (0.6, 0.8),
            RampKind.Bank => (1.6, 2.4),
            RampKind.Funbox => (2.8, 1.6),
            RampKind.Ledge => (2.0, 0.3),
            RampKind.Rail => (2.0, 0.1),
            RampKind.StartHill => (3.3, TRACK_WIDTH),
            RampKind.Rollers => (2.1, TRACK_WIDTH),
            RampKind.Tabletop => (2.0, TRACK_WIDTH),
            RampKind.Double => (2.8, TRACK_WIDTH),
            RampKind.Berm => (BERM_OUTER, 2 * BERM_OUTER),
            _ => (0, 0),
        };

        public static bool IsDirt(RampKind k) => k >= RampKind.StartHill && k <= RampKind.Berm;

        /// <summary>Whether a piece is ridden (has a surface), or only stands there (the gate, sign, lights and the rail).</summary>
        public static bool Ridden(RampKind k) => k != RampKind.Rail && k < RampKind.Gate;

        const double QR = 0.5, Q_LIP_V = 0.4698, Q_LIP_H = 0.3290;

        /// <summary>A quarter pipe's height `v` along it (its arc from 0, then its deck).</summary>
        public static double Quarter(double v) => v <= 0 ? 0 : v < Q_LIP_V ? QR - Math.Sqrt(QR * QR - v * v) : Q_LIP_H;

        /// <summary>A piece's height at (u across, v along) in its own terms, or NaN off it.</summary>
        public static double Profile(RampKind k, double u, double v)
        {
            var (len, width) = Size(k);
            if (k == RampKind.Berm)
            {
                if (v < 0) return double.NaN;
                double r = Numbers.Hypot(u, v);
                if (r < BERM_INNER || r > BERM_OUTER) return double.NaN;
                double t = (r - BERM_INNER) / (BERM_OUTER - BERM_INNER);
                return 0.3 * t * t;
            }
            if (v < 0 || v > len || Math.Abs(u) > width / 2) return double.NaN;
            switch (k)
            {
                case RampKind.QuarterPipe: return Quarter(v);
                case RampKind.HalfPipe: return v <= 0.75 ? Quarter(0.75 - v) : v < 2.15 ? 0 : Quarter(v - 2.15);
                case RampKind.Kicker: return 0.25 * v;
                case RampKind.Bank: return v < 1.0 ? 0.25 * v : 0.25;
                case RampKind.Funbox: return v < 0.8 ? 0.25 * v : v < 2.0 ? 0.2 : Math.Max(0, 0.2 - 0.25 * (v - 2.0));
                case RampKind.Ledge: return 0.1;
                case RampKind.StartHill: return v < 1.0 ? 0.35 * v : v <= 1.8 ? 0.35 : 0.35 * (1 + Math.Cos(Math.PI * (v - 1.8) / 1.5)) / 2;
                case RampKind.Rollers: return 0.035 * (1 - Math.Cos(2 * Math.PI * v / 0.7));
                case RampKind.Tabletop: return v < 0.6 ? 0.3 * v : v < 1.4 ? 0.18 : Math.Max(0, 0.18 - 0.3 * (v - 1.4));
                case RampKind.Double:
                    if (v < 0.5) return 0.32 * v;
                    if (v < 1.0) return 0.16 - 0.32 * (v - 0.5);
                    if (v < 1.8) return 0;
                    if (v < 2.3) return 0.32 * (v - 1.8);
                    return Math.Max(0, 0.16 - 0.32 * (v - 2.3));
            }
            return double.NaN;
        }

        /// <summary>
        /// The ground under (x, y): how high it is (tiles, 0 off every piece) and whether it's the track's dirt.
        /// Off the yard, nothing (0, not dirt).
        /// </summary>
        public (double height, bool dirt) Surface(double x, double y)
        {
            if (!Contains(x, y)) return (0, false);
            double best = 0;
            bool dirtHere = false;
            foreach (var r in ramps)
            {
                if (!Ridden(r.kind)) continue;
                var (u, v) = r.Local(x, y);
                double h = Profile(r.kind, u, v);
                if (double.IsNaN(h)) continue;
                if (h >= best)
                {
                    best = h;
                    dirtHere = IsDirt(r.kind);
                }
                else if (IsDirt(r.kind)) dirtHere = true;
            }
            if (!dirtHere)
                foreach (var d in dirt)
                    if (x >= d[0] && x <= d[2] && y >= d[1] && y <= d[3])
                    {
                        dirtHere = true;
                        break;
                    }
            return (best, dirtHere);
        }

        /// <summary>The fence's posts round the yard, gate left open (map tiles): its runs, each a pair of ends.</summary>
        public List<(Vec2 a, Vec2 b)> FenceRuns()
        {
            double f = FENCE_IN;
            var c = new[] { new Vec2(x0 + f, y0 + f), new Vec2(x1 - f, y0 + f), new Vec2(x1 - f, y1 - f), new Vec2(x0 + f, y1 - f) };
            var o = new List<(Vec2, Vec2)>();
            for (int i = 0; i < 4; i++)
            {
                var a = c[i];
                var b = c[(i + 1) % 4];
                // The gate's side: two runs, either side of the gate.
                double ab = Numbers.Hypot(b.x - a.x, b.y - a.y);
                double ux = (b.x - a.x) / ab, uy = (b.y - a.y) / ab;
                double t = (gate.x - a.x) * ux + (gate.y - a.y) * uy;
                double off = Math.Abs((gate.x - a.x) * -uy + (gate.y - a.y) * ux);
                if (off < 0.05 && t > 0 && t < ab)
                {
                    o.Add((a, new Vec2(a.x + ux * (t - GATE_WIDTH / 2), a.y + uy * (t - GATE_WIDTH / 2))));
                    o.Add((new Vec2(a.x + ux * (t + GATE_WIDTH / 2), a.y + uy * (t + GATE_WIDTH / 2)), b));
                }
                else o.Add((a, b));
            }
            return o;
        }
    }
}

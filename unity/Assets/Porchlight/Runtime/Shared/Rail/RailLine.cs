// The County Loop: a railway round the inside of the public county, just
// outside the edge of every public town, with a station at one gate of each.
// It's laid out from the county (CountyRail.Build), after the towns are grown
// and without them: no town knows where the line is. Two trains go round it,
// one each way, to a timetable that's a function of the clock (Timetable), so
// nothing about them is ticked or sent. See docs/trains.md.
//
// Coordinates are world tiles, as the county's (x east, y south). Distances
// along the line ("s") are tiles from its first point, in the clockwise train's
// direction of travel.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.County;
using Porchlight.Model;

namespace Porchlight.Rail
{
    /// <summary>A station: an island platform between the two tracks, beside a town's gate.</summary>
    public sealed class RailStation
    {
        public int id;
        /// <summary>"Porchlight", "Lanternport"...: its town's name.</summary>
        public string name;
        /// <summary>Its town's place in the county ((Place)(-1) for the North junction's: no town's).</summary>
        public Place town;
        /// <summary>The North junction's, where the two lines meet (its "town" is the junction).</summary>
        public bool junction;
        public string townKey;
        /// <summary>The gate it's beside, the highway out of it, and that gate's point on the town's edge (world).</summary>
        public Side gate;
        public int highway;
        public Vec2 gateAt;
        /// <summary>The platform's middle, along the line (tiles from its start).</summary>
        public double s;
        /// <summary>The platform's middle (world), the way the clockwise train goes there, and which way is the highway (the forecourt's side).</summary>
        public Vec2 at, along, toRoad;
        /// <summary>The station's ground (world tiles): forecourt, platform and both tracks, from the town's edge out.</summary>
        public int x0, y0, width, height;
        /// <summary>The space it's built as, once added to the county (CountyRail.AddSpaces).</summary>
        public int space = -1;

        public bool Contains(double x, double y) => x >= x0 && y >= y0 && x <= x0 + width && y <= y0 + height;
    }

    /// <summary>Where the line goes over a highway.</summary>
    public sealed class RailBridge
    {
        public int highway;
        /// <summary>Along the line, and along the highway (tiles).</summary>
        public double s, roadS;
        public Vec2 at;
    }

    public sealed class RailLine
    {
        /// <summary>0: the County Loop, round the public towns (the same for everyone); 1: your own line, round your towns.</summary>
        public int index;
        /// <summary>"County Loop", or your own line's "Home Line".</summary>
        public string name = "County Loop";
        /// <summary>Each track is this far either side of the line's middle (tiles).</summary>
        public const double TRACK = 2.5;
        /// <summary>A platform's length (tiles): a train and a little either end.</summary>
        public const double PLATFORM = 24;
        /// <summary>A platform's width between the two trains' sides (tiles).</summary>
        public const double PLATFORM_WIDTH = TRACK * 2 - Carriage.WIDTH;
        /// <summary>How high the track goes over a highway (tiles), and how far either side of it it's at that height, then down to the ground over RAMP.</summary>
        public const double BRIDGE_HEIGHT = 1.7, DECK = 7, RAMP = 34;

        /// <summary>The line's middle, a closed loop, points about SAMPLE apart; the last is the first again.</summary>
        public List<Vec2> points = new List<Vec2>();
        /// <summary>Distance along it at each point.</summary>
        public List<double> at = new List<double>();
        /// <summary>How sharply it turns at each point (1 / radius, tiles⁻¹).</summary>
        public List<double> bend = new List<double>();
        public double length;
        public readonly List<RailStation> stations = new List<RailStation>();
        public readonly List<RailBridge> bridges = new List<RailBridge>();

        /// <summary>Any distance along it, brought into [0, length).</summary>
        public double Wrap(double s) => Numbers.Mod(s, length);

        int Index(double s)
        {
            s = Wrap(s);
            int lo = 0, hi = at.Count - 1;
            while (hi - lo > 1)
            {
                int m = (lo + hi) / 2;
                if (at[m] <= s) lo = m; else hi = m;
            }
            return lo;
        }

        /// <summary>The line's middle at `s` (world).</summary>
        public Vec2 PointAt(double s)
        {
            s = Wrap(s);
            int i = Index(s);
            double f = (s - at[i]) / Math.Max(1e-9, at[i + 1] - at[i]);
            return Geo.Lerp(points[i], points[i + 1], f);
        }

        /// <summary>The way the clockwise train goes at `s` (a unit vector), smoothed over a tile or so.</summary>
        public Vec2 Along(double s)
        {
            var a = PointAt(s - 0.8);
            var b = PointAt(s + 0.8);
            double dx = b.x - a.x, dy = b.y - a.y, l = Numbers.Hypot(dx, dy);
            return l > 0 ? new Vec2(dx / l, dy / l) : new Vec2(1, 0);
        }

        /// <summary>Sharpness of the turn at `s` (tiles⁻¹).</summary>
        public double BendAt(double s)
        {
            int i = Index(s);
            return Math.Max(bend[i], bend[i + 1]);
        }

        /// <summary>A point on one of the tracks: `side` +1 to the clockwise train's right (its own track), -1 its left (the other train's).</summary>
        public Vec2 TrackAt(double s, int side)
        {
            var p = PointAt(s);
            var d = Along(s);
            // Right of the way you face, with y south: (-dy, dx).
            return new Vec2(p.x - d.y * TRACK * side, p.y + d.x * TRACK * side);
        }

        // Distance along a track -------------------------------------------------------------------------------------
        //
        // `s` is distance along the line's middle. Each track runs TRACK to one side of it, so through a bend the inner
        // track is shorter and the outer longer: a train's carriages are spaced along their own track (Train.CarPose),
        // or through a tight bend on the inside they'd be bunched into each other, and on the outside pulled apart.

        const double TRACK_STEP = 0.5;
        readonly double[][] trackTables = new double[2][];

        /// <summary>Distance along track `side` at each TRACK_STEP of `s` (worked out once).</summary>
        double[] TrackTable(int side)
        {
            int k = side < 0 ? 0 : 1;
            var t = trackTables[k];
            if (t != null) return t;
            int n = Math.Max(1, (int)Math.Ceiling(length / TRACK_STEP));
            t = new double[n + 1];
            var prev = TrackAt(0, side);
            for (int i = 1; i <= n; i++)
            {
                var p = TrackAt(Math.Min(length, i * TRACK_STEP), side);
                t[i] = t[i - 1] + Geo.Dist(prev, p);
                prev = p;
            }
            return trackTables[k] = t;
        }

        /// <summary>How long track `side` is, all the way round.</summary>
        public double TrackLength(int side)
        {
            var t = TrackTable(side);
            return t[t.Length - 1];
        }

        /// <summary>How far along track `side` the point beside `s` on the middle is.</summary>
        public double TrackDist(double s, int side)
        {
            var t = TrackTable(side);
            s = Wrap(s);
            int i = Math.Min(t.Length - 2, (int)(s / TRACK_STEP));
            double s0 = i * TRACK_STEP, s1 = Math.Min(length, (i + 1) * TRACK_STEP);
            return t[i] + (t[i + 1] - t[i]) * (s1 > s0 ? (s - s0) / (s1 - s0) : 0);
        }

        /// <summary>The middle's `s` beside the point `d` along track `side` (any `d`: it wraps round).</summary>
        public double MiddleAt(double d, int side)
        {
            var t = TrackTable(side);
            double total = t[t.Length - 1];
            d = Numbers.Mod(d, total);
            int lo = 0, hi = t.Length - 1;
            while (hi - lo > 1)
            {
                int m = (lo + hi) / 2;
                if (t[m] <= d) lo = m; else hi = m;
            }
            double s0 = lo * TRACK_STEP, s1 = Math.Min(length, hi * TRACK_STEP);
            return Wrap(s0 + (s1 - s0) * (t[hi] > t[lo] ? (d - t[lo]) / (t[hi] - t[lo]) : 0));
        }

        /// <summary>The track's height at `s` (tiles): up over each highway it crosses, on the ground elsewhere.</summary>
        public double Height(double s)
        {
            double h = 0;
            foreach (var b in bridges)
            {
                double d = Math.Abs(Wrap(s - b.s + length / 2) - length / 2);
                if (d <= DECK) return BRIDGE_HEIGHT;
                if (d < DECK + RAMP)
                {
                    double f = 1 - (d - DECK) / RAMP;
                    h = Math.Max(h, BRIDGE_HEIGHT * f * f * (3 - 2 * f));
                }
            }
            return h;
        }

        /// <summary>The nearest point of the line: how far along it and how far off.</summary>
        public (double s, double dist) Nearest(Vec2 p)
        {
            double best = double.PositiveInfinity, bestS = 0;
            for (int i = 1; i < points.Count; i++)
            {
                var c = Geo.ClosestOnSegment(p, points[i - 1], points[i]);
                double d = Geo.Dist(p, c.point);
                if (d < best)
                {
                    best = d;
                    bestS = at[i - 1] + (at[i] - at[i - 1]) * c.t;
                }
            }
            return (Wrap(bestS), best);
        }

        /// <summary>The station whose platform is at `s` (within half a platform), or null.</summary>
        public RailStation StationAt(double s)
        {
            foreach (var st in stations)
                if (Math.Abs(Wrap(s - st.s + length / 2) - length / 2) <= PLATFORM / 2) return st;
            return null;
        }

        /// <summary>How far from `from` to `to` going the clockwise way (dir +1) or the other (dir -1), in [0, length).</summary>
        public double Ahead(double from, double to, int dir) => Wrap(dir > 0 ? to - from : from - to);

        /// <summary>Works out `at` and `bend` from `points` (closing the loop if it isn't).</summary>
        public void Measure()
        {
            trackTables[0] = trackTables[1] = null;
            if (points.Count > 1 && Geo.Dist(points[0], points[points.Count - 1]) > 1e-9) points.Add(points[0]);
            at.Clear();
            bend.Clear();
            at.Add(0);
            for (int i = 1; i < points.Count; i++) at.Add(at[i - 1] + Geo.Dist(points[i - 1], points[i]));
            length = at[at.Count - 1];
            int n = points.Count - 1;
            for (int i = 0; i <= n; i++)
            {
                // The circle through the points a couple of tiles either side.
                int k = Math.Max(1, (int)Math.Round(2.0 / Math.Max(0.1, length / n)));
                var a = points[((i - k) % n + n) % n];
                var b = points[i % n];
                var c = points[(i + k) % n];
                double ab = Geo.Dist(a, b), bc = Geo.Dist(b, c), ca = Geo.Dist(c, a);
                double cross = Math.Abs(Geo.Cross(Geo.Sub(b, a), Geo.Sub(c, a)));
                bend.Add(ab * bc * ca > 1e-9 ? 2 * cross / (ab * bc * ca) : 0);
            }
        }

        // To and from JSON (server/towns/rail/county-loop.json: what the server and Manage read) ---------------------

        public Dictionary<string, object> ToJson(Timetable timetable)
        {
            var pts = new List<object>();
            // Every fourth point is plenty for the server's checks and Manage's map (3 tiles apart), each with its own
            // distance along the line: the chords between them are shorter than the curve through a bend, so a
            // distance measured along them would fall behind the trains' (`s`) further round the line.
            var along = new List<object>();
            for (int i = 0; i < points.Count; i += 4)
            {
                pts.Add(new List<object> { Numbers.Round(points[i].x * 100) / 100, Numbers.Round(points[i].y * 100) / 100 });
                along.Add(Numbers.Round(at[i] * 100) / 100);
            }
            var last = points[points.Count - 1];
            pts.Add(new List<object> { Numbers.Round(last.x * 100) / 100, Numbers.Round(last.y * 100) / 100 });
            along.Add(Numbers.Round(at[at.Count - 1] * 100) / 100);
            var sts = new List<object>();
            foreach (var st in stations)
                sts.Add(new Dictionary<string, object>
                {
                    ["name"] = st.name, ["town"] = st.townKey, ["junction"] = st.junction, ["gate"] = (double)(int)st.gate, ["s"] = Numbers.Round(st.s * 100) / 100,
                    ["at"] = new List<object> { Numbers.Round(st.at.x * 100) / 100, Numbers.Round(st.at.y * 100) / 100 },
                    ["box"] = new List<object> { (double)st.x0, (double)st.y0, (double)st.width, (double)st.height },
                });
            var brs = new List<object>();
            foreach (var b in bridges) brs.Add(new Dictionary<string, object> { ["highway"] = (double)b.highway, ["s"] = Numbers.Round(b.s * 100) / 100 });
            var o = new Dictionary<string, object>
            {
                ["name"] = name,
                ["length"] = Numbers.Round(length * 100) / 100,
                ["points"] = pts,
                ["at"] = along,
                ["stations"] = sts,
                ["bridges"] = brs,
            };
            if (timetable != null) o["timetable"] = timetable.ToJson();
            return o;
        }
    }
}

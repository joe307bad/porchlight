// Where the two trains are at any moment: a pure function of the clock (real
// time, the same county-wide: Life/TownClock), so every game, the server's sim
// and Manage agree with nothing sent. Each train goes round the loop, one each
// way, stopping DWELL seconds at every station; between stations it speeds up
// at ACCEL, keeps under CRUISE and under what each bend allows (LATERAL), and
// slows at BRAKE to stop at the next platform's middle. Both stand at the first
// station (Porchlight) at the start of every lap of theirs.
//
// Two lines, two trains each: the County Loop round the public towns, and your
// own line round your towns (CountyRail). They meet at the North junction: each
// stands HOLD seconds there, long enough to walk from one platform to the other,
// and your line's trains are timed to the County Loop's (Meet), so each of its
// trains pulls in with one of yours already there and waiting.

using System;
using System.Collections.Generic;
using Porchlight.Core;

namespace Porchlight.Rail
{
    /// <summary>A train at a moment: where, how fast, and whether it's standing at a platform with its doors open.</summary>
    public struct TrainState
    {
        public int train;
        /// <summary>+1 the clockwise train (along s), -1 the other.</summary>
        public int dir;
        /// <summary>The train's middle along the line (tiles).</summary>
        public double s;
        /// <summary>Tiles a second.</summary>
        public double speed;
        /// <summary>The station it's standing at, or -1 while it's moving.</summary>
        public int standing;
        public bool doorsOpen;
        /// <summary>The next station it stops at (the one it's standing at, while it stands), and the seconds till it gets there (0 standing).</summary>
        public int next;
        public double toNext;
        /// <summary>While standing: seconds till it leaves; while moving: till its doors next open.</summary>
        public double untilDoors;
    }

    public sealed class Timetable
    {
        public const int TRAINS = 2;
        /// <summary>Tiles a second (160 m/s, a bullet train's: twice and more a boosted car's 17.7), and tiles a second² either way.</summary>
        public const double CRUISE = 40, ACCEL = 2.6, BRAKE = 2.8;
        /// <summary>How hard it takes a bend (tiles/s²): a bend of radius r is taken at √(LATERAL · r) at most.</summary>
        public const double LATERAL = 11;
        /// <summary>Seconds at each station, and when in that the doors open and close.</summary>
        public const double DWELL = 22, DOORS_OPEN = 1.5, DOORS_CLOSE = DWELL - 3.5;
        /// <summary>How long before it leaves a train's doors shut (s).</summary>
        public const double DOORS_SHUT_BEFORE = DWELL - DOORS_CLOSE;
        /// <summary>
        /// Seconds at the junction, where the two lines meet: both trains stand there together this long at least, so
        /// you can walk from one platform to the other (they're a short walk apart, over the junction) and still catch it.
        /// </summary>
        public const double HOLD = 50;
        /// <summary>The County Loop's trains, and your own line's.</summary>
        public static readonly string[] NAMES = { "Sunrise", "Evening Star" };
        public static readonly string[] HOME_NAMES = { "Hearthside", "Homeward" };
        /// <summary>This line's trains' names.</summary>
        public readonly string[] names;
        /// <summary>Seconds added to the clock for each train (your line's, to meet the County Loop's at the junction: Meet).</summary>
        public readonly double[] offset = new double[TRAINS];
        const double STEP = 0.5;

        sealed class Run
        {
            public int from, to;
            /// <summary>Seconds it stands at `from` before it goes.</summary>
            public double dwell = DWELL;
            /// <summary>Where it starts (s) and how far (along the train's way).</summary>
            public double s0, dist;
            /// <summary>Time and distance along it, every STEP tiles.</summary>
            public readonly List<double> t = new List<double>(), d = new List<double>();
            public double Time => t[t.Count - 1];
        }

        public readonly RailLine line;
        readonly List<Run>[] runs = new List<Run>[TRAINS];
        /// <summary>Each train's lap (seconds).</summary>
        public readonly double[] lap = new double[TRAINS];

        public static int DirOf(int train) => train == 0 ? 1 : -1;

        public Timetable(RailLine line, string[] names = null)
        {
            this.line = line;
            this.names = names ?? (line.index == 1 ? HOME_NAMES : NAMES);
            int n = line.stations.Count;
            for (int k = 0; k < TRAINS; k++)
            {
                int dir = DirOf(k);
                runs[k] = new List<Run>();
                if (n == 0) continue;
                // Stations in the order this train calls at them, from the first.
                var order = new List<int>();
                for (int i = 0; i < n; i++) order.Add(dir > 0 ? i : (n - i) % n);
                for (int i = 0; i < n; i++)
                {
                    var a = line.stations[order[i]];
                    var b = line.stations[order[(i + 1) % n]];
                    double dist = line.Ahead(a.s, b.s, dir);
                    if (n == 1) dist = line.length;
                    var run = Profile(a.id, b.id, a.s, dist, dir);
                    if (a.junction) run.dwell = HOLD;
                    runs[k].Add(run);
                }
                double total = 0;
                foreach (var r in runs[k]) total += r.Time + r.dwell;
                lap[k] = total;
            }
        }

        /// <summary>A run from one platform to the next: as fast as the line and the train allow, stopping dead at the end.</summary>
        Run Profile(int from, int to, double s0, double dist, int dir)
        {
            var r = new Run { from = from, to = to, s0 = s0, dist = dist };
            int m = Math.Max(1, (int)Math.Ceiling(dist / STEP));
            var limit = new double[m + 1];
            for (int i = 0; i <= m; i++)
            {
                double s = s0 + dir * dist * i / m;
                double bend = line.BendAt(s);
                limit[i] = bend > 1e-6 ? Math.Min(CRUISE, Math.Sqrt(LATERAL / bend)) : CRUISE;
            }
            limit[0] = 0;
            limit[m] = 0;
            double h = dist / m;
            // Forward: no faster than speeding up from the stop allows; back: than slowing for what's ahead.
            for (int i = 1; i <= m; i++) limit[i] = Math.Min(limit[i], Math.Sqrt(limit[i - 1] * limit[i - 1] + 2 * ACCEL * h));
            for (int i = m - 1; i >= 0; i--) limit[i] = Math.Min(limit[i], Math.Sqrt(limit[i + 1] * limit[i + 1] + 2 * BRAKE * h));
            double t = 0;
            r.t.Add(0);
            r.d.Add(0);
            for (int i = 1; i <= m; i++)
            {
                double v = (limit[i - 1] + limit[i]) / 2;
                t += h / Math.Max(0.05, v);
                r.t.Add(t);
                r.d.Add(dist * i / m);
            }
            return r;
        }

        /// <summary>Seconds into train `k`'s lap at this moment (ms since 1970).</summary>
        public double Phase(int k, long moment) => lap[k] > 0 ? Numbers.Mod(moment / 1000.0 + offset[k], lap[k]) : 0;

        /// <summary>Train `k`'s name.</summary>
        public string Name(int k) => names[k];

        /// <summary>Seconds into its lap that train `k` pulls in at station `st` (-1: it doesn't).</summary>
        public double ArriveAt(int k, int st)
        {
            double t = 0;
            foreach (var r in runs[k])
            {
                if (r.from == st) return t;
                t += r.dwell + r.Time;
            }
            return -1;
        }

        /// <summary>Seconds train `k` stands at station `st`.</summary>
        public double DwellAt(int k, int st)
        {
            foreach (var r in runs[k]) if (r.from == st) return r.dwell;
            return DWELL;
        }

        /// <summary>
        /// Your own line's trains timed to the County Loop's: each of `home`'s laps made a whole number of `county`'s (the
        /// time it's short spread over its stops, so it waits a little at each), and each of its trains set to pull in at
        /// the junction just as its partner (the same number) on the County Loop does. Both then stand there HOLD seconds or
        /// more together, so whichever you're off, the other's there. The County Loop's own times are never changed (they're
        /// the same for every county: yours aren't).
        /// </summary>
        public static void Meet(Timetable county, Timetable home)
        {
            int ja = county.line.stations.FindIndex(st => st.junction), jb = home.line.stations.FindIndex(st => st.junction);
            if (ja < 0 || jb < 0) return;
            for (int k = 0; k < TRAINS; k++)
            {
                double P = county.lap[k];
                var list = home.runs[k];
                if (P <= 0 || list.Count == 0) continue;
                int laps = Math.Max(1, (int)Math.Ceiling(home.lap[k] / P - 1e-9));
                double period = laps * P, extra = period - home.lap[k];
                foreach (var r in list) r.dwell += extra / list.Count;
                home.lap[k] = period;
                double ta = county.ArriveAt(k, ja), tb = home.ArriveAt(k, jb);
                // Both in at the junction at the same moment: (T + offset) mod lap is each's arrival in its lap.
                home.offset[k] = Numbers.Mod(tb - ta + county.offset[k], period);
            }
        }

        /// <summary>Train `k` at this moment (ms since 1970).</summary>
        public TrainState State(int k, long moment) => StateAt(k, Phase(k, moment));

        /// <summary>Train `k` this many seconds into its lap.</summary>
        public TrainState StateAt(int k, double phase)
        {
            int dir = DirOf(k);
            var o = new TrainState { train = k, dir = dir, standing = -1, next = -1 };
            var list = runs[k];
            if (list.Count == 0) return o;
            double t = phase;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (t < r.dwell)
                {
                    o.s = line.Wrap(r.s0);
                    o.standing = r.from;
                    o.next = r.from;
                    o.doorsOpen = t >= DOORS_OPEN && t < r.dwell - DOORS_SHUT_BEFORE;
                    o.untilDoors = r.dwell - t;
                    return o;
                }
                t -= r.dwell;
                if (t < r.Time)
                {
                    int lo = 0, hi = r.t.Count - 1;
                    while (hi - lo > 1)
                    {
                        int mid = (lo + hi) / 2;
                        if (r.t[mid] <= t) lo = mid; else hi = mid;
                    }
                    double f = (t - r.t[lo]) / Math.Max(1e-9, r.t[hi] - r.t[lo]);
                    double d = r.d[lo] + (r.d[hi] - r.d[lo]) * f;
                    o.s = line.Wrap(r.s0 + dir * d);
                    o.speed = (r.d[hi] - r.d[lo]) / Math.Max(1e-9, r.t[hi] - r.t[lo]);
                    o.next = r.to;
                    o.toNext = r.Time - t;
                    o.untilDoors = o.toNext + DOORS_OPEN;
                    return o;
                }
                t -= r.Time;
            }
            // Only rounding brings it here: back at the first station.
            o.s = line.Wrap(list[0].s0);
            o.standing = list[0].from;
            o.next = list[0].from;
            return o;
        }

        /// <summary>
        /// The next time (ms since 1970, at or after `moment`) train `k` stands at station `st` with its doors
        /// open, and when it leaves (ms). For the departures board and for people catching it.
        /// </summary>
        public (long arrives, long leaves) NextAt(int k, int st, long moment)
        {
            var list = runs[k];
            if (list.Count == 0 || lap[k] <= 0) return (long.MaxValue, long.MaxValue);
            double phase = Phase(k, moment);
            double lapStart = moment / 1000.0 - phase;
            double t = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < list.Count; i++)
                {
                    var r = list[i];
                    double open = lapStart + pass * lap[k] + t + DOORS_OPEN, close = lapStart + pass * lap[k] + t + r.dwell - DOORS_SHUT_BEFORE;
                    if (r.from == st && close * 1000 > moment) return ((long)Math.Round(open * 1000), (long)Math.Round(close * 1000));
                    t += r.dwell + r.Time;
                    if (i == list.Count - 1) t = 0;
                }
            return (long.MaxValue, long.MaxValue);
        }

        /// <summary>Seconds a ride takes from station `a` to station `b` on train `k`, from its doors shutting at `a` to opening at `b` (counting the stops between).</summary>
        public double RideTime(int k, int a, int b)
        {
            var list = runs[k];
            int start = list.FindIndex(r => r.from == a);
            if (start < 0 || a == b) return 0;
            double t = DOORS_SHUT_BEFORE;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[(start + i) % list.Count];
                t += r.Time;
                if (r.to == b) return t + DOORS_OPEN;
                t += list[(start + i + 1) % list.Count].dwell;
            }
            return double.PositiveInfinity;
        }

        /// <summary>The quicker train from `a` to `b`, and its ride (seconds).</summary>
        public (int train, double ride) Quicker(int a, int b)
        {
            int best = 0;
            double bestT = double.PositiveInfinity;
            for (int k = 0; k < TRAINS; k++)
            {
                double t = RideTime(k, a, b);
                if (t < bestT)
                {
                    bestT = t;
                    best = k;
                }
            }
            return (best, bestT);
        }

        /// <summary>
        /// Each train's lap as (seconds, s) every second or so: what the server and Manage read (server/towns/rail/county-loop.json).
        /// Its lap and offset go exactly as they are, never rounded: where a train is comes of the clock's seconds since 1970
        /// modulo the lap, some five million laps on, so a lap a ten-thousandth of a second out puts it minutes out.
        /// </summary>
        public Dictionary<string, object> ToJson()
        {
            var trains = new List<object>();
            for (int k = 0; k < TRAINS; k++)
            {
                var samples = new List<object>();
                for (double t = 0; t < lap[k]; t += 1)
                {
                    var st = StateAt(k, t);
                    samples.Add(Numbers.Round(st.s * 100) / 100);
                }
                trains.Add(new Dictionary<string, object> { ["name"] = names[k], ["dir"] = (double)DirOf(k), ["lap"] = lap[k], ["offset"] = offset[k], ["s"] = samples });
            }
            return new Dictionary<string, object> { ["dwell"] = DWELL, ["trains"] = trains };
        }
    }

    /// <summary>A train's body in the world: each carriage along the curve of its track.</summary>
    public static class Train
    {
        /// <summary>Which track a train runs on: the one on its right (+1 the clockwise train's own; -1 the other's).</summary>
        public static int Side(int dir) => dir;

        /// <summary>Each bogie's distance from its carriage's middle (tiles).</summary>
        public const double BOGIE = 2.3;

        /// <summary>Carriage `c`'s middle (world), the way its front faces (unit), and its height (tiles), for a train at `st`.</summary>
        public static (Vec2 at, Vec2 facing, double height) CarPose(RailLine line, TrainState st, int c)
        {
            // On its two bogies, each on the rails: the carriage is the chord between them, so through a bend its
            // ends swing in towards the next one's along the curve rather than out across it.
            var (sf, sb) = Bogies(line, st, c);
            int side = Side(st.dir);
            var front = line.TrackAt(sf, side);
            var back = line.TrackAt(sb, side);
            double fx = front.x - back.x, fy = front.y - back.y, n = Math.Sqrt(fx * fx + fy * fy);
            var a = line.Along((sf + sb) / 2);
            var f = n > 1e-9 ? new Vec2(fx / n, fy / n) : new Vec2(a.x * st.dir, a.y * st.dir);
            double h = (line.Height(sf) + line.Height(sb)) / 2;
            return (new Vec2((front.x + back.x) / 2, (front.y + back.y) / 2), f, h);
        }

        /// <summary>
        /// Where carriage `c`'s front and back bogies are (the middle's `s` beside each): spaced along the train's own
        /// track, not the middle, so through a bend on the inside track the carriages aren't bunched into each other.
        /// </summary>
        static (double front, double back) Bogies(RailLine line, TrainState st, int c)
        {
            int side = Side(st.dir);
            double mid = Carriage.CarStart(c) + Carriage.LENGTH / 2;
            double t = line.TrackDist(st.s, side) + st.dir * (mid - Carriage.MID_U);
            return (line.MiddleAt(t + st.dir * BOGIE, side), line.MiddleAt(t - st.dir * BOGIE, side));
        }

        /// <summary>How steeply carriage `c` climbs towards its front (rise over run): up or down a ramp to a bridge.</summary>
        public static double CarSlope(RailLine line, TrainState st, int c)
        {
            var (sf, sb) = Bogies(line, st, c);
            return (line.Height(sf) - line.Height(sb)) / (2 * BOGIE);
        }

        /// <summary>A point in the train's terms (u along it from its back, v across from its left) in the world, and its height.</summary>
        public static (Vec2 at, double height) ToWorld(RailLine line, TrainState st, double u, double v)
        {
            int c = Carriage.CarAt(u);
            var (at, f, h) = CarPose(line, st, c);
            double du = u - (Carriage.CarStart(c) + Carriage.LENGTH / 2), dv = v - Carriage.MID_V;
            // Right of the way the carriage faces, with y south: (-f.y, f.x). Higher towards its front up a ramp.
            return (new Vec2(at.x + f.x * du - f.y * dv, at.y + f.y * du + f.x * dv), h + CarSlope(line, st, c) * du);
        }

        /// <summary>A world point in the train's terms (the carriage nearest it): for stepping aboard a standing train.</summary>
        public static Vec2 ToLocal(RailLine line, TrainState st, Vec2 world)
        {
            double bestD = double.PositiveInfinity;
            var best = new Vec2(Carriage.MID_U, Carriage.MID_V);
            for (int c = 0; c < Carriage.CARS; c++)
            {
                var (at, f, _) = CarPose(line, st, c);
                double dx = world.x - at.x, dy = world.y - at.y;
                double du = dx * f.x + dy * f.y, dv = -dx * f.y + dy * f.x;
                double d = Math.Abs(du) - Carriage.LENGTH / 2;
                if (d < bestD)
                {
                    bestD = d;
                    best = new Vec2(Carriage.CarStart(c) + Carriage.LENGTH / 2 + du, Carriage.MID_V + dv);
                }
            }
            return best;
        }

        /// <summary>The way the train faces at u (radians, a walker's heading in the world's terms: 0 along +y).</summary>
        public static double Heading(RailLine line, TrainState st, double u)
        {
            var (_, f, _) = CarPose(line, st, Carriage.CarAt(u));
            return DetMath.Atan2(f.x, f.y);
        }
    }
}

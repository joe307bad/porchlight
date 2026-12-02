// Riding the County Loop: getting on at a station, walking about aboard, and
// getting off at the next. Engine-free (so Checks rail rides it); the game's
// Trains drives it each frame and draws what it says.
//
// On a platform you walk in the station's ground as anywhere else, fenced in
// by its edges (PlatformFence): each edge has a gap at a standing train's door
// once its doors are open for you, and nowhere else. Walk through one and you're
// aboard: from then on you walk in the train's own terms (Carriage: u along it,
// v across it), its walls and doors solid round you, and where that puts you in
// the world is worked out from where the train is (Train.ToWorld). Out through
// an open door, past its step, and you're off, back in the world on the platform.
//
// Its doors open for you only if `allowed` says so: the game's says no until the
// All aboard mission's been done (the "train" unlock), and the mission says when.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Gen;
using Porchlight.Model;

namespace Porchlight.Rail
{
    public sealed class RailRide
    {
        /// <summary>The platform's half width, from the line's middle to either edge (tiles).</summary>
        public const double HALF_WIDTH = RailLine.TRACK - Carriage.WIDTH / 2;
        /// <summary>The crossing over the near track to the platform's town end: how long (along the line) and how far out (to past the near track).</summary>
        public const double CROSSING = 1.6, CROSSING_OUT = RailLine.TRACK + 1.6;
        /// <summary>Within this of an edge (and in front of an open door) and you're through the door, aboard.</summary>
        const double BOARD = 0.12;

        public readonly RailLine line;
        public readonly Timetable timetable;
        /// <summary>The train you're aboard (-1: none), and you, walking in its terms.</summary>
        public int train = -1;
        public readonly Player walker;
        readonly Solids solids;
        readonly List<Solids.Door> doors;
        readonly List<(double u, int side, Rect gap)> doorAt = new List<(double, int, Rect)>();
        readonly byte[] open = Carriage.Open();
        readonly TownModel grid;

        public RailRide(RailLine line, Timetable timetable, string look = "")
        {
            this.line = line;
            this.timetable = timetable;
            (solids, doors) = Carriage.Build();
            doorAt.AddRange(Carriage.Doors());
            grid = TownModel.CreateEmpty("carriage", new GenParams { width = Carriage.GRID_W, height = Carriage.GRID_H });
            grid.width = Carriage.GRID_W;
            grid.height = Carriage.GRID_H;
            walker = new Player(look, Carriage.MID_U, Carriage.MID_V);
        }

        public bool Aboard => train >= 0;

        /// <summary>Its doors are open at a station for you (`allowed`: you may use them now).</summary>
        public static bool DoorsOpen(TrainState st, bool allowed) => allowed && st.standing >= 0 && st.doorsOpen;

        // The platform ------------------------------------------------------------------------------------

        /// <summary>Which end of a station's platform is its town's (+1 the clockwise way along, -1 the other).</summary>
        public static int TownEnd(RailStation st) => Geo.Dot(Geo.Sub(st.gateAt, st.at), st.along) > 0 ? 1 : -1;

        /// <summary>Which track (+1 right of the clockwise way, -1 left) is the forecourt's side of the platform, where the crossing is.</summary>
        public static int NearSide(RailStation st) => Geo.Dot(st.toRoad, new Vec2(-st.along.y, st.along.x)) > 0 ? 1 : -1;

        /// <summary>A point by the platform: `t` along it from its middle (the clockwise way), `l` out from its middle towards the forecourt.</summary>
        public static Vec2 By(RailStation st, double t, double l)
        {
            int near = NearSide(st);
            var right = new Vec2(-st.along.y, st.along.x);
            return new Vec2(st.at.x + st.along.x * t + right.x * l * near, st.at.y + st.along.y * t + right.y * l * near);
        }

        /// <summary>Where along the platform (from its middle) a world point is, and how far out towards the forecourt.</summary>
        static (double t, double l) On(RailStation st, Vec2 w)
        {
            var d = Geo.Sub(w, st.at);
            var right = new Vec2(-st.along.y, st.along.x);
            return (Geo.Dot(d, st.along), Geo.Dot(d, right) * NearSide(st));
        }

        /// <summary>
        /// The gaps (t from the platform's middle, each a door's width) in its edge on the forecourt's side (`l` +1) or the other
        /// (-1) where a train standing at it now has its doors open for you.
        /// </summary>
        public List<(double t0, double t1)> Gaps(RailStation st, int edge, long moment, Func<int, bool> allowed)
        {
            var o = new List<(double, double)>();
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                var ts = timetable.State(k, moment);
                if (ts.standing != st.id || !DoorsOpen(ts, allowed(k))) continue;
                foreach (var (u, side, _) in doorAt)
                {
                    if (side != -1) continue;
                    var (a, _) = Train.ToWorld(line, ts, u - Carriage.DOOR / 2, Carriage.LEFT);
                    var (b, _) = Train.ToWorld(line, ts, u + Carriage.DOOR / 2, Carriage.LEFT);
                    var (ta, la) = On(st, a);
                    var (tb, _) = On(st, b);
                    if (Math.Sign(la) != edge) continue;
                    o.Add((Math.Min(ta, tb), Math.Max(ta, tb)));
                }
            }
            return o;
        }

        /// <summary>
        /// The platform's fences (world tiles, shifted by `-origin`: a space's own terms): both edges, broken at the crossing and at
        /// open doors, its ends, and the crossing's sides out over the near track.
        /// </summary>
        public Barrier PlatformFence(RailStation st, Vec2 origin, long moment, Func<int, bool> allowed)
        {
            var b = new Barrier();
            double h = RailLine.PLATFORM / 2, w = HALF_WIDTH;
            int town = TownEnd(st);
            // The crossing: t from c0 to c1 at the town end.
            double c0 = town > 0 ? h - CROSSING : -h, c1 = town > 0 ? h : -h + CROSSING;
            Vec2 L(Vec2 p) => Geo.Sub(p, origin);
            void Edge(int edge, List<(double t0, double t1)> gaps)
            {
                gaps.Sort((x, y) => x.t0.CompareTo(y.t0));
                double from = -h;
                foreach (var (g0, g1) in gaps)
                {
                    if (g0 > from) b.Add(L(By(st, from, w * edge)), L(By(st, g0, w * edge)));
                    from = Math.Max(from, g1);
                }
                if (from < h) b.Add(L(By(st, from, w * edge)), L(By(st, h, w * edge)));
            }
            var near = Gaps(st, 1, moment, allowed);
            near.Add((c0, c1));
            Edge(1, near);
            Edge(-1, Gaps(st, -1, moment, allowed));
            b.Add(L(By(st, -h, -w)), L(By(st, -h, w)));
            b.Add(L(By(st, h, -w)), L(By(st, h, w)));
            b.Add(L(By(st, c0, w)), L(By(st, c0, CROSSING_OUT)));
            b.Add(L(By(st, c1, w)), L(By(st, c1, CROSSING_OUT)));
            return b;
        }

        /// <summary>The crossing's middle on the forecourt's side (world): where the way onto the platform starts.</summary>
        public static Vec2 CrossingFoot(RailStation st)
        {
            double h = RailLine.PLATFORM / 2;
            int town = TownEnd(st);
            return By(st, town * (h - CROSSING / 2), CROSSING_OUT + 0.6);
        }

        /// <summary>The platform's middle, a little towards the forecourt (world): somewhere to stand on it.</summary>
        public static Vec2 OnPlatform(RailStation st, double t = 0) => By(st, t, 0.4);

        /// <summary>On a station's platform (world point), or its crossing.</summary>
        public static bool OnPlatformAt(RailStation st, Vec2 w)
        {
            var (t, l) = On(st, w);
            return Math.Abs(t) <= RailLine.PLATFORM / 2 + 0.3 && Math.Abs(l) <= HALF_WIDTH + 0.3;
        }

        // Getting on and off ------------------------------------------------------------------------------

        /// <summary>
        /// At a world point on a platform's edge, in front of a door open for you: aboard, standing just inside it (on its step).
        /// True if so.
        /// </summary>
        /// <summary>How far in from the wall (v) you're put getting on, or when the doors shut with you in a doorway.</summary>
        public const double IN_FROM_DOOR = 0.25;

        public bool TryBoard(Vec2 w, long moment, Func<int, bool> allowed)
        {
            if (Aboard) return false;
            foreach (var st in line.stations)
            {
                var (t, l) = On(st, w);
                if (Math.Abs(t) > RailLine.PLATFORM / 2 || Math.Abs(l) < HALF_WIDTH - BOARD || Math.Abs(l) > HALF_WIDTH + 1) continue;
                for (int k = 0; k < Timetable.TRAINS; k++)
                {
                    var ts = timetable.State(k, moment);
                    if (ts.standing != st.id || !DoorsOpen(ts, allowed(k))) continue;
                    var at = Train.ToLocal(line, ts, w);
                    if (Math.Abs(at.y - Carriage.LEFT) > 0.6) continue;
                    foreach (var (u, side, _) in doorAt)
                    {
                        if (side != -1 || Math.Abs(at.x - u) > Carriage.DOOR / 2) continue;
                        // Through the doorway and in, past where its door shuts: never left out on the step.
                        Board(k, new Vec2(u, Carriage.LEFT + IN_FROM_DOOR));
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Aboard train `k` at (u, v) in its terms (getting on; or a mission or reconnect putting you there).</summary>
        public void Board(int k, Vec2 local)
        {
            train = k;
            walker.x = local.x;
            walker.y = local.y;
            walker.Halt();
        }

        /// <summary>Off, wherever you are (a mission taking you off, or leaving the county).</summary>
        public void Leave() => train = -1;

        /// <summary>
        /// A frame aboard: you walk (`dir` the way you push, in the world's terms, its length how hard), with the doors open if
        /// they are for you. Returns where you got off (world), if you stepped out through an open door at a station.
        /// </summary>
        public Vec2? Step(Vec2? dir, double dt, long moment, bool allowed)
        {
            if (!Aboard) return null;
            var ts = timetable.State(train, moment);
            bool doorsOpen = DoorsOpen(ts, allowed);
            for (int i = 0; i < doors.Count; i++) doors[i].open = doorsOpen && doorAt[i].side == -1;
            Vec2? local = null;
            if (dir != null)
            {
                // Into the train's terms: u along the way it faces, v to its right.
                var (_, f, _) = Train.CarPose(line, ts, Carriage.CarAt(walker.x));
                local = new Vec2(dir.Value.x * f.x + dir.Value.y * f.y, -dir.Value.x * f.y + dir.Value.y * f.x);
            }
            walker.Update(local, dt, grid, open, solids);
            // Still out on a step (in a doorway) when the doors shut: in through it, not carried along outside the wall.
            if (!doorsOpen && (walker.y < Carriage.LEFT || walker.y > Carriage.RIGHT))
            {
                int side = walker.y < Carriage.LEFT ? -1 : 1;
                double bestU = walker.x, bestD = double.MaxValue;
                foreach (var (u, s, _) in doorAt)
                    if (s == side && Math.Abs(u - walker.x) < bestD) { bestD = Math.Abs(u - walker.x); bestU = u; }
                walker.x = bestU;
                walker.y = side < 0 ? Carriage.LEFT + IN_FROM_DOOR : Carriage.RIGHT - IN_FROM_DOOR;
            }
            int off = Carriage.SteppedOff(walker.y);
            if (off == 0) return null;
            if (!doorsOpen || off != -1)
            {
                // Not through a door (only an open one lets you that far): back on the step.
                walker.y = off < 0 ? Carriage.LEFT - Carriage.STEPPED_OFF + 0.01 : Carriage.RIGHT + Carriage.STEPPED_OFF - 0.01;
                return null;
            }
            var (w, _) = Train.ToWorld(line, ts, walker.x, walker.y - 0.15);
            train = -1;
            return w;
        }

        /// <summary>Where you are (world), and how high (tiles: the carriage floor's, over a bridge the bridge's).</summary>
        public (Vec2 at, double height) World(long moment)
        {
            var ts = timetable.State(train, moment);
            return Train.ToWorld(line, ts, walker.x, walker.y);
        }

        /// <summary>The way you face in the world's terms (a walker's heading: 0 along +y).</summary>
        public double Heading(long moment)
        {
            var ts = timetable.State(train, moment);
            var (_, f, _) = Train.CarPose(line, ts, Carriage.CarAt(walker.x));
            double su = Math.Sin(walker.heading), sv = Math.Cos(walker.heading);
            double wx = f.x * su - f.y * sv, wy = f.y * su + f.x * sv;
            return DetMath.Atan2(wx, wy);
        }

        /// <summary>What a move says you're riding: "train:<k>:<u>:<v>" (the server holds you to the line, not the speed limit).</summary>
        /// <summary>
        /// What your moves say while you're aboard: "train:g:u:v", g the train across both lines (Global: the County Loop's
        /// 0 and 1, your own line's 2 and 3), (u, v) where you are in it.
        /// </summary>
        public string RideTag() => Aboard ? $"train:{Global(line.index, train)}:{Numbers.ToFixed(walker.x, 2)}:{Numbers.ToFixed(walker.y, 2)}" : "";

        /// <summary>Train `k` of line `index` as one number across both lines (and back: Line, Of).</summary>
        public static int Global(int index, int k) => index * Timetable.TRAINS + k;
        public static int LineOfTrain(int global) => global / Timetable.TRAINS;
        public static int Of(int global) => global % Timetable.TRAINS;
        /// <summary>How many lines there can be (the County Loop, and your own).</summary>
        public const int LINES = 2;

        /// <summary>Someone else's ride tag: which train (Global) and where aboard, or null.</summary>
        public static (int train, Vec2 local)? ParseTag(string ride)
        {
            if (string.IsNullOrEmpty(ride) || !ride.StartsWith("train:")) return null;
            var parts = ride.Split(':');
            if (parts.Length != 4 || !int.TryParse(parts[1], out int k) || k < 0 || k >= LINES * Timetable.TRAINS) return null;
            if (!double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double u)) return null;
            if (!double.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) return null;
            return (k, new Vec2(u, v));
        }
    }
}

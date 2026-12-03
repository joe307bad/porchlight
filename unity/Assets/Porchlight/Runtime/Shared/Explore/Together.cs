// What players do together: hug, high five, and sit down to a picnic
// (docs/interactions.md). The room keeps what each player's doing on them as a
// short string (the Player schema's `act`, server/src/multiplayer/interact.ts):
//
//   "hug,<session>" / "five,<session>"   with another player (each names the other)
//   "hug,#<record>" / "five,#<record>"   with a townsperson in their company
//   "sit,<picnic>,<seat>"                 sat at a picnic, in seat 0-3
//
// Here: reading and writing that string, how near two have to be and how far
// apart they stand, how long each lasts, and a picnic table's seats: where each
// is and which way its sitter faces, from where the table stands. Pure.

using System;
using System.Globalization;
using Porchlight.Core;

namespace Porchlight.Explore
{
    public enum ActKind { None, Hug, Five, Sit }

    /// <summary>What a player's doing with someone (Player.act), read.</summary>
    public struct Act
    {
        public ActKind kind;
        /// <summary>The other player's session (a hug or high five with a player), else null.</summary>
        public string partner;
        /// <summary>The townsperson's record (a hug or high five with one), else -1.</summary>
        public int record;
        /// <summary>The picnic's id and the seat at it (sat at one), else null and -1.</summary>
        public string picnic;
        public int seat;

        public static readonly Act None = new Act { kind = ActKind.None, record = -1, seat = -1 };

        public bool IsGesture => kind == ActKind.Hug || kind == ActKind.Five;

        public static Act Gesture(ActKind kind, string partner) => new Act { kind = kind, partner = partner, record = -1, seat = -1 };
        public static Act WithTownsperson(ActKind kind, int record) => new Act { kind = kind, record = record, seat = -1 };
        public static Act Sit(string picnic, int seat) => new Act { kind = ActKind.Sit, picnic = picnic, seat = seat, record = -1 };

        public static Act Parse(string s)
        {
            if (string.IsNullOrEmpty(s)) return None;
            var f = s.Split(',');
            if ((f[0] == Together.HUG || f[0] == Together.FIVE) && f.Length == 2 && f[1].Length > 0)
            {
                var kind = f[0] == Together.HUG ? ActKind.Hug : ActKind.Five;
                if (f[1][0] != '#') return Gesture(kind, f[1]);
                return int.TryParse(f[1].Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) && r >= 0 ? WithTownsperson(kind, r) : None;
            }
            if (f[0] == Together.SIT && f.Length == 3 && int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int seat) && seat >= 0 && seat < Picnics.SEATS)
                return Sit(f[1], seat);
            return None;
        }

        public override string ToString()
        {
            switch (kind)
            {
                case ActKind.Hug:
                case ActKind.Five:
                    string k = kind == ActKind.Hug ? Together.HUG : Together.FIVE;
                    return record >= 0 ? $"{k},#{record.ToString(CultureInfo.InvariantCulture)}" : $"{k},{partner}";
                case ActKind.Sit:
                    return $"{Together.SIT},{picnic},{seat.ToString(CultureInfo.InvariantCulture)}";
                default:
                    return "";
            }
        }
    }

    public static class Together
    {
        /// <summary>The kinds as the room names them (protocol.ts ACT_*).</summary>
        public const string HUG = "hug", FIVE = "five", SIT = "sit";

        /// <summary>How long a hug and a high five last (s): the room's GESTURE_MS.</summary>
        public const double HUG_S = 3.0, FIVE_S = 1.6;
        /// <summary>How near (tiles) someone has to be for you to ask them (the room allows for lag on top).</summary>
        public const double REACH = 1.2;
        /// <summary>How far apart (tiles, middle to middle) two stand for a hug and for a high five.</summary>
        public const double HUG_GAP = 0.08, FIVE_GAP = 0.17;
        /// <summary>How quickly someone steps over to where they stand for it (share of the way a second).</summary>
        public const double STEP_IN = 6;

        public static string Name(ActKind k) => k == ActKind.Hug ? HUG : k == ActKind.Five ? FIVE : k == ActKind.Sit ? SIT : "";
        public static ActKind KindOf(string name) => name == HUG ? ActKind.Hug : name == FIVE ? ActKind.Five : name == SIT ? ActKind.Sit : ActKind.None;
        public static double Seconds(ActKind k) => k == ActKind.Hug ? HUG_S : k == ActKind.Five ? FIVE_S : 0;
        public static double Gap(ActKind k) => k == ActKind.Hug ? HUG_GAP : FIVE_GAP;

        /// <summary>A hug or high five said in words: "a hug", "a high five".</summary>
        public static string Words(ActKind k) => k == ActKind.Hug ? "a hug" : "a high five";

        /// <summary>
        /// Where you stand for a hug or high five with someone at `them`, from where you are: `gap` away from them,
        /// on your side of them, facing them. (Both step over, each halfway, as each sees the other.)
        /// </summary>
        public static (Vec2 at, double heading) Stance(Vec2 you, Vec2 them, double gap, double headingIfSame)
        {
            double dx = you.x - them.x, dy = you.y - them.y, d = Numbers.Hypot(dx, dy);
            if (d < 1e-6)
            {
                dx = -Math.Sin(headingIfSame);
                dy = -Math.Cos(headingIfSame);
                d = 1;
            }
            dx /= d;
            dy /= d;
            return (new Vec2(them.x + dx * gap, them.y + dy * gap), DetMath.Atan2(-dx, -dy));
        }

        /// <summary>
        /// How high someone's feet are while they sit down on a picnic's bench or get up from it: from the floor they
        /// stand on (0 on the ground, a carriage's floor aboard a train) to the seat's top, by how far sat they are
        /// (`k`, 0 stood to 1 sat, eased). Stood, it's the floor they stand on, whatever seat they last left. Easing
        /// from 0 instead put anyone stood aboard a train on the ground under it, sunk through its floor.
        /// </summary>
        public static double SittingFloor(double standing, double seat, double k) => standing + (seat - standing) * k;
    }

    /// <summary>
    /// A picnic: a park's picnic table (Catalog.PARK_KIT's, its benches joined on) with a blanket under it and food
    /// on it, laid wherever there's room off the streets. A table's `heading` is the way its model's front (+z)
    /// faces, map (sin h, cos h); its length runs across that, a bench along each side.
    /// </summary>
    public static class Picnics
    {
        public const int SEATS = 4;
        /// <summary>The model's metres (Tools~/park/park.py), and so tiles at the town's 4 m a tile.</summary>
        const double M = 1 / Directions.METRES_PER_TILE;
        /// <summary>The table's length and depth across both benches (tiles).</summary>
        public const double LENGTH = 1.8 * M, DEPTH = 1.6 * M;
        /// <summary>How high a bench's top is (tiles): where a sitter's root goes.</summary>
        public const double SEAT_HEIGHT = 0.48 * M;
        /// <summary>A seat's middle: this far along the table from its middle, and this far out from it to the bench.</summary>
        const double ALONG = 0.45 * M, OUT = 0.62 * M;
        /// <summary>How near (tiles) to a free seat you have to be to sit there.</summary>
        public const double SIT_REACH = 0.9;
        /// <summary>Least room between two picnics' middles (tiles): the room's PICNIC_APART.</summary>
        public const double APART = 1.2;

        /// <summary>The way the model's +x lies on the map for a table facing `heading` (Coords.Yaw turns +x to (-cos, sin)).</summary>
        static Vec2 Side(double heading) => new Vec2(-Math.Cos(heading), Math.Sin(heading));
        static Vec2 Front(double heading) => new Vec2(Math.Sin(heading), Math.Cos(heading));

        /// <summary>Seat `k`'s middle, and which way its sitter faces (towards the table). Seats 0 and 1 are on the front bench.</summary>
        public static (Vec2 at, double heading) Seat(Vec2 table, double heading, int k)
        {
            var s = Side(heading);
            var f = Front(heading);
            double along = (k % 2 == 0 ? -1 : 1) * ALONG, out_ = (k < 2 ? 1 : -1) * OUT;
            var at = new Vec2(table.x + s.x * along + f.x * out_, table.y + s.y * along + f.y * out_);
            return (at, k < 2 ? heading + Math.PI : heading);
        }

        /// <summary>
        /// The table laid in front of someone stood at `you` facing `heading`, so that they're sat at seat 0 where they
        /// stand, looking at it: where its middle goes, and which way it faces.
        /// </summary>
        public static (Vec2 table, double heading) LaidBy(Vec2 you, double heading)
        {
            double h = heading + Math.PI;
            var s = Side(h);
            var f = Front(h);
            return (new Vec2(you.x + s.x * ALONG - f.x * OUT, you.y + s.y * ALONG - f.y * OUT), h);
        }

        /// <summary>The points a table there has to have room at: its corners, its middle and its seats.</summary>
        public static Vec2[] Footprint(Vec2 table, double heading)
        {
            var s = Side(heading);
            var f = Front(heading);
            double a = LENGTH / 2, b = DEPTH / 2;
            var o = new Vec2[5 + SEATS];
            o[0] = table;
            int i = 1;
            foreach (var (u, v) in new[] { (a, b), (-a, b), (a, -b), (-a, -b) })
                o[i++] = new Vec2(table.x + s.x * u + f.x * v, table.y + s.y * u + f.y * v);
            for (int k = 0; k < SEATS; k++) o[i++] = Seat(table, heading, k).at;
            return o;
        }

        /// <summary>The free seat nearest `you` within SIT_REACH, or -1 (`taken[k]`: someone's sat in seat k).</summary>
        public static int NearestFree(Vec2 table, double heading, Vec2 you, bool[] taken)
        {
            int best = -1;
            double bestD = SIT_REACH;
            for (int k = 0; k < SEATS; k++)
            {
                if (taken != null && k < taken.Length && taken[k]) continue;
                var at = Seat(table, heading, k).at;
                double d = Numbers.Hypot(at.x - you.x, at.y - you.y);
                if (d < bestD)
                {
                    bestD = d;
                    best = k;
                }
            }
            return best;
        }
    }
}

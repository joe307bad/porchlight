// Who's on which train, and who's waiting on which platform, on a day: worked
// out from the commuters' tickets (RailCommuters) and the line's timetable, a
// pure function of them and the day, so every client sees the same people on
// the same trains in the same seats with nothing sent.
//
// A commuter's on their home platform PLATFORM_WALK after leaving the town by
// its station's gate. They catch whichever train, either way round, gets them
// to their work town's station first. They get off there, and walk off the
// platform and into town (that town's life has them come in through its gate
// at their ticket's time). In the evening it's the same the other way.
// Seats go to riders in the order they board: each takes their own seat (a
// draw) if it's free, else the next free one, and a few stand (or all the rest,
// when it's full). So nobody changes seats when someone else gets off.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Life;

namespace Porchlight.Rail
{
    public sealed class RailRiders
    {
        /// <summary>The share who'd rather stand, seats or not.</summary>
        const double STANDERS = 0.15;

        /// <summary>A commuter's ride, one way.</summary>
        public sealed class Ride
        {
            public Ticket ticket;
            /// <summary>The ride home, not to work.</summary>
            public bool evening;
            /// <summary>Which of the line's trains, and the stations they get on and off at.</summary>
            public int train, from, to;
            /// <summary>On the platform at `from`, stepping aboard, and stepping off at `to` (ms since 1970).</summary>
            public long reach, board, alight;
            /// <summary>Where they wait on the platform: along it from its middle, and out from its middle (RailRide.By).</summary>
            public double waitT, waitL;
            /// <summary>Their seat (Carriage.Seats()), or -1 standing at (standU, standV); the door they use (its u: always the platform side, the train's left).</summary>
            public int seat = -1;
            public double standU, standV, doorU;
            /// <summary>Their look, the same every day: an index the drawing maps to a character.</summary>
            public int look;
        }

        public readonly RailLine line;
        public readonly Timetable timetable;
        public readonly RailCommuters table;
        /// <summary>Each town's station on this line, by seed.</summary>
        public readonly Dictionary<string, int> stationOf = new Dictionary<string, int>();
        static readonly List<(double u, double v, double heading)> seats = Carriage.Seats();
        long cachedDay = long.MinValue;
        List<Ride> cached;

        public RailRiders(RailLine line, Timetable timetable, RailCommuters table)
        {
            this.line = line;
            this.timetable = timetable;
            this.table = table;
            foreach (var st in line.stations)
            {
                if (st.junction || st.townKey == null) continue;
                string seed = TownKey.Parse(st.townKey).seed;
                if (seed != null && !stationOf.ContainsKey(seed)) stationOf[seed] = st.id;
            }
        }

        /// <summary>The seats (shared: Carriage.Seats()).</summary>
        public static List<(double u, double v, double heading)> Seats => seats;

        /// <summary>Every ride on day `day` (DayOf), each train's in the order they board.</summary>
        public List<Ride> Day(long day)
        {
            if (day == cachedDay) return cached;
            var o = new List<Ride>();
            if (RailCommuters.Works(day))
                foreach (var t in table.all)
                {
                    if (!stationOf.TryGetValue(t.home, out int home) || !stationOf.TryGetValue(t.work, out int work) || home == work) continue;
                    var (outAt, backAt) = RailCommuters.Times(t, day);
                    var a = Plan(t, false, home, work, TownClock.At(day, outAt + RailCommuters.PLATFORM_WALK));
                    var b = Plan(t, true, work, home, TownClock.At(day, backAt - RailCommuters.JOURNEY + RailCommuters.PLATFORM_WALK));
                    if (a != null) o.Add(a);
                    if (b != null) o.Add(b);
                }
            o.Sort((x, y) => x.board != y.board ? x.board.CompareTo(y.board) : string.CompareOrdinal(x.ticket.Key, y.ticket.Key) != 0 ? string.CompareOrdinal(x.ticket.Key, y.ticket.Key) : x.evening.CompareTo(y.evening));
            // Seats, in boarding order, each train's own.
            var until = new long[Timetable.TRAINS, seats.Count];
            foreach (var r in o)
            {
                var rng = new Rng($"{r.ticket.Key}::rail-seat::{(r.evening ? 1 : 0)}");
                bool stand = rng.Chance(STANDERS);
                int want = rng.Int(0, seats.Count - 1);
                if (!stand)
                    for (int i = 0; i < seats.Count; i++)
                    {
                        int s = (want + i) % seats.Count;
                        if (until[r.train, s] > r.board) continue;
                        r.seat = s;
                        until[r.train, s] = r.alight;
                        break;
                    }
                double u;
                if (r.seat >= 0) u = seats[r.seat].u;
                else
                {
                    int c = rng.Int(0, Carriage.CARS - 1);
                    r.standU = u = Carriage.CarStart(c) + rng.Range(0.9, Carriage.LENGTH - 0.9);
                    r.standV = Carriage.MID_V + rng.Range(-0.18, 0.18);
                }
                double best = double.PositiveInfinity;
                foreach (var (du, side, _) in Carriage.Doors())
                    if (side < 0 && Math.Abs(du - u) < best)
                    {
                        best = Math.Abs(du - u);
                        r.doorU = du;
                    }
            }
            cachedDay = day;
            return cached = o;
        }

        /// <summary>A ride from station `a` to `b` for someone on `a`'s platform from `reach`: the train that gets them there first.</summary>
        Ride Plan(Ticket t, bool evening, int a, int b, long reach)
        {
            int best = -1;
            long bestArrive = long.MaxValue, open = 0, close = 0;
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                // A few seconds to get to a door.
                var (o, c) = timetable.NextAt(k, a, reach + 4000);
                double ride = timetable.RideTime(k, a, b);
                if (o == long.MaxValue || double.IsInfinity(ride)) continue;
                long arrive = c + (long)(ride * 1000);
                if (arrive < bestArrive)
                {
                    bestArrive = arrive;
                    best = k;
                    open = o;
                    close = c;
                }
            }
            if (best < 0) return null;
            var rng = new Rng($"{t.Key}::rail-ride::{(evening ? 1 : 0)}");
            long board = Math.Max(open + 1500, reach + 6000) + (long)(rng.Next() * 6000);
            board = Math.Min(board, close - 800);
            return new Ride
            {
                ticket = t,
                evening = evening,
                train = best,
                from = a,
                to = b,
                reach = reach,
                board = board,
                alight = bestArrive + 1000 + (long)(rng.Next() * 5000),
                waitT = rng.Range(-9, 9),
                waitL = rng.Range(-1.1, 1.1),
                look = (int)(Rng.HashString(t.Key) & 0x7fffffff),
            };
        }

        /// <summary>The County Loop's riders (its table: the public towns).</summary>
        public static RailRiders County(RailLine line, Timetable timetable) => new RailRiders(line, timetable, RailCommuters.County);
    }
}

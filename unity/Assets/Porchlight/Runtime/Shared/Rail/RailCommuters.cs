// Townsfolk who live in one town and work in another, and go by train. Each
// town's life runs on its own (the sim, each game, the checks), so nothing
// follows a person from one town to the next. Instead every commuter is a
// ticket: (home town, n), a pure function of the towns on the line and how
// many commuters each has. That says where they work, whether they work today,
// and two times at their home station's gate: out in the morning and back in
// the evening. Gate to gate takes JOURNEY. Everyone who runs a town's life agrees
// from that alone. Town A sends its nth commuter out through the station's gate
// at their time. Town B has them come in through its own station's gate JOURNEY
// later, and back out JOURNEY before they're home. Which train they catch, the
// platform they wait on and the seat they take are worked out from the tickets
// and the timetable (RailRiders), never sent. Every client draws the same
// people on the same trains.
//
// No crossing: a line's table holds only that line's towns. The County Loop's
// is the public towns (counts fixed by seed here, and `Checks rail` holds them
// to each town's life). A Home Line's is one account's private towns, so nobody
// ever changes at the junction. A line with one town has no commuters.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Life;

namespace Porchlight.Rail
{
    /// <summary>A commuter by train: the `index`th of `home`'s, working in `work` (towns by seed).</summary>
    public struct Ticket
    {
        public string home, work;
        public int index;
        public string Key => $"{home}::{index}";
    }

    public sealed class RailCommuters
    {
        /// <summary>The share of a town's employed residents who work in another town on its line and go by train.</summary>
        public const double SHARE = 0.12;
        /// <summary>Gate to gate (ms): the walk to the platform, the wait, the ride and the walk in at the other end. Enough for the slowest pair.</summary>
        public const long JOURNEY = 20 * TownClock.MINUTE;
        /// <summary>From a town's station gate onto its platform (ms), or back.</summary>
        public const long PLATFORM_WALK = 50 * TownClock.SECOND;
        /// <summary>Employed residents per square tile of a town's box (the public towns' average): a private town's estimate.</summary>
        public const double EMPLOYED_PER_TILE = 0.026;

        /// <summary>
        /// Each public town's commuters by train (its own life makes exactly this many: People.cs). About SHARE of its employed
        /// residents; `Checks rail` regrows each town and fails if they've drifted.
        /// </summary>
        public static readonly Dictionary<string, int> PUBLIC = new Dictionary<string, int>
        {
            ["porchlight"] = 270,
            ["lanternport"] = 63,
            ["ember-crossing"] = 273,
            ["juniper-falls"] = 19,
        };

        /// <summary>The County Loop's: the public towns.</summary>
        public static readonly RailCommuters County = new RailCommuters(PUBLIC);

        /// <summary>A private town's commuters by its box (it has no fixed count: it's grown per account).</summary>
        public static int Estimate(int width, int height) => (int)Math.Round(SHARE * EMPLOYED_PER_TILE * width * height);

        /// <summary>The towns on this line (seeds, in order) and each's count.</summary>
        public readonly List<(string seed, int count)> towns = new List<(string, int)>();
        readonly Dictionary<string, List<Ticket>> from = new Dictionary<string, List<Ticket>>(), to = new Dictionary<string, List<Ticket>>();
        public readonly List<Ticket> all = new List<Ticket>();

        public RailCommuters(IEnumerable<KeyValuePair<string, int>> counts)
        {
            foreach (var kv in counts) if (kv.Key != null && !towns.Exists(t => t.seed == kv.Key)) towns.Add((kv.Key, Math.Max(0, kv.Value)));
            towns.Sort((a, b) => string.CompareOrdinal(a.seed, b.seed));
            foreach (var (seed, _) in towns)
            {
                from[seed] = new List<Ticket>();
                to[seed] = new List<Ticket>();
            }
            if (towns.Count < 2) return;
            // Where they work: dealt so each town takes in as many as it sends out (its own count), never its own. All
            // the tickets in town order, each town's shuffled, are paired with the same list moved on by the biggest
            // town's count: that lands in another town whenever no town has more than half of them. One that would
            // land at home anyway (two towns, or one that big) goes to another town, the bigger the likelier.
            var list = new List<Ticket>();
            var slots = new List<string>();
            int most = 0;
            foreach (var (seed, count) in towns)
            {
                var mine = new List<int>();
                for (int i = 0; i < count; i++) mine.Add(i);
                new Rng($"{seed}::rail-deal").Shuffle(mine);
                foreach (int i in mine) list.Add(new Ticket { home = seed, index = i });
                for (int i = 0; i < count; i++) slots.Add(seed);
                most = Math.Max(most, count);
            }
            int n = list.Count;
            for (int j = 0; j < n; j++)
            {
                var t = list[j];
                t.work = slots[(j + most) % n];
                if (t.work == t.home)
                {
                    double total = 0;
                    foreach (var o in towns) if (o.seed != t.home) total += Math.Max(1, o.count);
                    double r = new Rng($"{t.home}::rail-work::{t.index}").Next() * total;
                    foreach (var o in towns)
                    {
                        if (o.seed == t.home) continue;
                        t.work = o.seed;
                        r -= Math.Max(1, o.count);
                        if (r < 0) break;
                    }
                }
                list[j] = t;
            }
            list.Sort((a, b) => a.home != b.home ? string.CompareOrdinal(a.home, b.home) : a.index.CompareTo(b.index));
            foreach (var t in list)
            {
                from[t.home].Add(t);
                to[t.work].Add(t);
                all.Add(t);
            }
        }

        /// <summary>The line of these towns (seed to count).</summary>
        public static RailCommuters Of(IEnumerable<(string seed, int count)> list)
        {
            var d = new List<KeyValuePair<string, int>>();
            foreach (var (s, c) in list) d.Add(new KeyValuePair<string, int>(s, c));
            return new RailCommuters(d);
        }

        /// <summary>Those living in `seed` who go by train to work elsewhere, in index order.</summary>
        public List<Ticket> From(string seed) => seed != null && from.TryGetValue(seed, out var l) ? l : new List<Ticket>();

        /// <summary>Those coming by train to work in `seed`.</summary>
        public List<Ticket> To(string seed) => seed != null && to.TryGetValue(seed, out var l) ? l : new List<Ticket>();

        /// <summary>The line `seed`'s on (the County Loop's table, if it's a public town), or null.</summary>
        public static RailCommuters LineOf(string seed) => seed != null && PUBLIC.ContainsKey(seed) ? County : null;

        // --- A commuter's day: the same for both towns -----------------------------------------------------

        /// <summary>Whether they go in on day `day`: Monday to Friday, not a holiday (an office week, both towns' calendars alike).</summary>
        public static bool Works(long day) => TownCalendar.Of("", day, false).officesOpen;

        /// <summary>
        /// Through their home town's station gate (ms since midnight) on their way in, and back through it in the evening.
        /// In at work JOURNEY after the first; out from work JOURNEY before the second.
        /// </summary>
        public static (long outAt, long backAt) Times(Ticket t, long day)
        {
            var own = new Rng($"{t.Key}::rail-times");
            double start = own.Range(6.6, 8.6), length = own.Range(8, 9.5);
            var today = new Rng($"{t.Key}::rail-day::{day}");
            start += today.Range(-0.1, 0.1);
            length += today.Range(-0.15, 0.25);
            long outAt = (long)(start * TownClock.HOUR);
            return (outAt, outAt + 2 * JOURNEY + (long)(length * TownClock.HOUR));
        }
    }
}

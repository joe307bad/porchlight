// What the county builds next as you drive (CountyDrive), and when to show the
// loading bar for it: worked out here, without the engine, so `Checks build`
// can hold it to what it should do.
//
// Two kinds of space get built. A road space (a stretch of highway, the
// junction, an empty plot, a station) is a long thin town with one road on it:
// a few hundred milliseconds of work. A town is seconds of it: Porchlight's
// world alone, and on the web growing a town from its key is many seconds more.
// Built one at a time in a single queue, whichever town came up next held up
// the road under your wheels. On the web at 5-25 frames a second, 5 ms a frame
// of building is only 25-125 ms of work a second, so a town took a minute or
// more of driving, and the junction and the highway past it weren't even begun
// till it was done: driving through the north junction, you waited at its edge
// behind "Loading North junction" every time (beta, issue #40).
//
// So the two kinds are built side by side, each with a job of its own, the
// road's first each frame. Road spaces go in the order you'll get to them: the
// one you're crossing into, then the ones next to the space you're in, those on
// the way to the town you're heading for first, then by how far their road is
// from you (not their box: a winding highway's box takes in ground its road is
// nowhere near). A town half built isn't thrown away because another came a
// little nearer; it waits, and carries on where it was. And the work done a
// frame follows how long frames are taking, so a slow machine isn't also the
// one that builds slowest.

using System;
using System.Collections.Generic;
using Porchlight.Core;

namespace Porchlight.County
{
    /// <summary>How far along a space is: not begun, being built, ready, or failed (not to be tried again yet).</summary>
    public enum BuildState { None, Building, Ready, Failed }

    /// <summary>One frame's plan: what's wanted, what to let go, and the job for each of the two kinds.</summary>
    public sealed class BuildPlan
    {
        public readonly HashSet<int> want = new HashSet<int>();
        /// <summary>Spaces built (or begun) to let go of now.</summary>
        public readonly List<int> letGo = new List<int>();
        /// <summary>The road space to build now (begun, or carried on with); -1: none.</summary>
        public int road = -1;
        /// <summary>The town to build now; -1: none.</summary>
        public int town = -1;
        /// <summary>The road's job is one you'll be on within a hand-over or two (or the one you're held at, or being sent to).</summary>
        public bool roadSoon;
        /// <summary>The town's job is one you'll be in soon: held at its edge, the one you're heading for, or at the end of the road ahead.</summary>
        public bool townSoon;
    }

    public static class CountyBuild
    {
        /// <summary>Road spaces are built this close to you (tiles)...</summary>
        public const double ROAD_REACH = 240;
        /// <summary>...a town once you're this close to its edge: the time it takes to grow and build, at a car's top speed and more.</summary>
        public const double TOWN_REACH = 330;
        /// <summary>A space you've left (or one begun and no longer wanted) is let go this far off: more than it's built from, so nothing comes and goes.</summary>
        public const double RELEASE = 400;
        /// <summary>Towns built at once (they're the big ones): the one you're in and the next.</summary>
        public const int MAX_TOWNS = 2;
        /// <summary>
        /// A town built (or begun) counts as this much nearer (tiles) when choosing the nearest: at the junction
        /// Porchlight and your three towns are all about as far, and which was "nearest" changed as you crossed it,
        /// each change throwing away a town half built to begin another.
        /// </summary>
        public const double TOWN_HOLD = 80;

        /// <summary>Building, each frame, while you drive (ms)...</summary>
        public const double BUDGET_MS = 5;
        /// <summary>...or this share of how long frames are taking, if more (a frame of 100 ms has room for 15 more)...</summary>
        public const double BUDGET_SHARE = 0.15;
        /// <summary>...but never more than this.</summary>
        public const double BUDGET_MAX_MS = 15;
        /// <summary>Held at the edge of a space that isn't ready, there's nothing to keep smooth: more (ms)...</summary>
        public const double WAIT_MS = 28;
        /// <summary>...or this share of a frame, if more...</summary>
        public const double WAIT_SHARE = 0.5;
        /// <summary>...up to this.</summary>
        public const double WAIT_MAX_MS = 60;
        /// <summary>Of a frame's building, the share the road's job gets first when there's a town being built too.</summary>
        public const double ROAD_SHARE = 0.6;
        /// <summary>
        /// The loading bar comes up only once you've been held this long (ms): a road space a frame or two from
        /// ready is done before it would have shown, and a bar flashed up for that read as yet another load.
        /// </summary>
        public const double SHOW_AFTER_MS = 600;

        /// <summary>This frame's building (ms), from how long frames are taking (ms, smoothed); `held`: you're waiting at an edge.</summary>
        public static double Budget(double frameMs, bool held)
        {
            if (!double.IsFinite(frameMs) || frameMs <= 0) frameMs = 1000.0 / 60;
            return held
                ? Math.Min(WAIT_MAX_MS, Math.Max(WAIT_MS, frameMs * WAIT_SHARE))
                : Math.Min(BUDGET_MAX_MS, Math.Max(BUDGET_MS, frameMs * BUDGET_SHARE));
        }

        /// <summary>How far ahead (s) `soon` looks, for Plan: about how long a road space takes to build on a slow machine.</summary>
        public const double SOON_S = 4;

        /// <summary>
        /// A frame's building (ms) shared between the two jobs (BuildPlan's): a road you'll soon be on before a
        /// town you won't (a town to the side, or behind you, can wait the second or two a road takes), and
        /// both shared when both are soon; a side road or a station waits for a town. Whatever one leaves (its
        /// job done, or waiting on a worker thread) the other may have.
        /// </summary>
        public static (double road, double town) Split(double budget, bool roadBusy, bool townBusy, bool roadSoon = true, bool townSoon = false)
        {
            if (!roadBusy) return (0, townBusy ? budget : 0);
            if (!townBusy) return (budget, 0);
            if (!roadSoon) return (0, budget);
            return townSoon ? (budget * ROAD_SHARE, budget * (1 - ROAD_SHARE)) : (budget, 0);
        }

        /// <summary>A road space this many hand-overs ahead or nearer is one you'll soon be on (BuildPlan.roadSoon); a town one more.</summary>
        public const int URGENT_HOPS = 2;

        /// <summary>Show the loading bar, having been held at an edge this long (ms)?</summary>
        public static bool ShowLoading(double heldMs) => heldMs >= SHOW_AFTER_MS;

        /// <summary>
        /// A space ahead needs you to wait for it (the loading bar, if it goes on): you're over the line into it
        /// and it isn't ready. One that's built already is driven straight into.
        /// </summary>
        public static bool Holds(Space active, Space ahead, BuildState state) => ahead != null && ahead != active && state != BuildState.Ready;

        /// <summary>
        /// What to build, from `at` (world tiles) in `active`: `state` says how far along each space is, `head` is
        /// the town you're heading for (null: none), `send` a space you're being sent to, `ahead` one you're over
        /// the line into (both null if not). `soon`: where you'll be in a few seconds at the speed you're going
        /// (null: where you are), so of two roads as far off, the one you're driving towards is built first.
        /// </summary>
        public static BuildPlan Plan(CountyMap map, Space active, Vec2 at, Func<int, BuildState> state, Space head = null, Space send = null, Space ahead = null, Vec2? soon = null)
        {
            var plan = new BuildPlan();
            plan.want.Add(active.id);
            if (ahead == active) ahead = null;
            if (send == active) send = null;
            if (head == active) head = null;
            if (send != null)
            {
                if (send.kind == SpaceKind.Town) head = send;
                else plan.want.Add(send.id);
            }
            if (ahead != null) plan.want.Add(ahead.id);

            bool Has(int id)
            {
                var st = state(id);
                return st == BuildState.Building || st == BuildState.Ready;
            }
            // Towns are chosen nearest first (to where you'll soon be, so not the one behind you), one already
            // built or begun a little nearer than it is.
            double TownRank(Space s) => s == ahead ? -3 : s == head ? -2 : CountyMap.DistanceTo(s, soon ?? at) - (Has(s.id) ? TOWN_HOLD : 0);

            var towns = new List<Space>();
            foreach (var s in map.spaces)
            {
                if (s == active) continue;
                double d = CountyMap.DistanceTo(s, at);
                if (s.kind == SpaceKind.Town)
                {
                    if (s == head || s == ahead || d < TOWN_REACH) towns.Add(s);
                }
                else if (d < ROAD_REACH) plan.want.Add(s.id);
            }
            towns.Sort((a, b) => TownRank(a).CompareTo(TownRank(b)));
            int room = MAX_TOWNS - (active.kind == SpaceKind.Town ? 1 : 0);
            for (int i = 0; i < towns.Count && i < room; i++) plan.want.Add(towns[i].id);

            // Let go of what's well behind, and of towns past MAX_TOWNS (the farthest first).
            int townsBuilt = 0;
            var spare = new List<Space>();
            foreach (var s in map.spaces)
            {
                if (!Has(s.id)) continue;
                if (s.kind == SpaceKind.Town) townsBuilt++;
                if (s == active || plan.want.Contains(s.id)) continue;
                if (CountyMap.DistanceTo(s, at) > RELEASE)
                {
                    plan.letGo.Add(s.id);
                    if (s.kind == SpaceKind.Town) townsBuilt--;
                }
                else if (s.kind == SpaceKind.Town) spare.Add(s);
            }
            spare.Sort((a, b) => CountyMap.DistanceTo(b, at).CompareTo(CountyMap.DistanceTo(a, at)));
            foreach (var s in spare)
            {
                if (townsBuilt <= MAX_TOWNS) break;
                plan.letGo.Add(s.id);
                townsBuilt--;
            }

            // The road's job: the wanted road space not ready yet that you'll get to first. Spaces the fewest
            // hand-overs away first (the next one, then the one after), counted from the space you'll soon be in
            // (leaving Porchlight for the north, the junction before Porchlight's east and west roads), those on
            // the way to the town you're heading for before those that aren't, then the nearest road to where
            // you'll soon be.
            double[] toHead = null;
            var from = soon != null ? map.SpaceAt(soon.Value, active) ?? active : active;
            var hops = Hops(map, from, URGENT_HOPS + 1);
            double bestRoad = double.PositiveInfinity;
            foreach (int id in plan.want)
            {
                var s = map.spaces[id];
                if (s.kind == SpaceKind.Town || s == active) continue;
                var st = state(id);
                if (st == BuildState.Ready || st == BuildState.Failed) continue;
                double rank;
                if (s == ahead) rank = double.NegativeInfinity;
                else if (s == send) rank = -1;
                else
                {
                    if (head != null && toHead == null) toHead = CountyRoute.DistancesTo(map, head);
                    int h = hops.TryGetValue(id, out int k) ? k : URGENT_HOPS + 2;
                    int tier = h * 2 + (OnTheWay(map, s, toHead) ? 0 : 1);
                    rank = tier * 1e5 + Approach(map, s, soon ?? at);
                }
                if (rank < bestRoad)
                {
                    bestRoad = rank;
                    plan.road = id;
                }
            }
            if (plan.road >= 0)
            {
                var r = map.spaces[plan.road];
                plan.roadSoon = r == ahead || r == send || hops.TryGetValue(r.id, out int k) && k <= URGENT_HOPS;
            }

            // The town's job: the wanted town not ready yet that comes first (one you're over the line into, then
            // the one you're heading for, then the nearest).
            Space bestTown = null;
            foreach (var s in towns)
            {
                if (!plan.want.Contains(s.id)) continue;
                var st = state(s.id);
                if (st == BuildState.Ready || st == BuildState.Failed) continue;
                if (bestTown == null || TownRank(s) < TownRank(bestTown)) bestTown = s;
            }
            if (bestTown != null && !Has(bestTown.id) && townsBuilt >= MAX_TOWNS)
            {
                // Room for another town: let go of the farthest one you're not in, unless it's nearer than this one.
                Space farthest = null;
                foreach (var s in map.spaces)
                {
                    if (s.kind != SpaceKind.Town || s == active || s == head || s == ahead || s == bestTown || !Has(s.id) || plan.letGo.Contains(s.id)) continue;
                    if (farthest == null || CountyMap.DistanceTo(s, at) > CountyMap.DistanceTo(farthest, at)) farthest = s;
                }
                bool needed = bestTown == head || bestTown == ahead;
                if (farthest == null || !needed && CountyMap.DistanceTo(farthest, at) < CountyMap.DistanceTo(bestTown, at)) bestTown = null;
                else plan.letGo.Add(farthest.id);
            }
            if (bestTown != null)
            {
                plan.town = bestTown.id;
                // Near by the roads isn't enough: Lanternport is as near as the junction as you leave Porchlight
                // for the north, and it's the junction you'll be in. Near, and coming nearer.
                bool nearing = soon != null && CountyMap.DistanceTo(bestTown, soon.Value) < CountyMap.DistanceTo(bestTown, at) - 1;
                plan.townSoon = bestTown == ahead || bestTown == head || nearing && hops.TryGetValue(bestTown.id, out int k) && k <= URGENT_HOPS + 1;
            }
            return plan;
        }

        /// <summary>How far a space's ground is from you (tiles): for a stretch of highway, its road (its box takes in fields the road never gets near).</summary>
        public static double Approach(CountyMap map, Space s, Vec2 at)
        {
            if (s.kind != SpaceKind.Highway || s.highway < 0 || s.highway >= map.highways.Count) return CountyMap.DistanceTo(s, at);
            var hw = map.highways[s.highway];
            var (along, d) = CountyMap.Nearest(hw, at);
            if (along >= s.s0 && along <= s.s1) return d;
            return Geo.Dist(at, CountyMap.PointAt(hw, along < s.s0 ? s.s0 : s.s1));
        }

        /// <summary>
        /// How many hand-overs from `from` each space is along the roads (the next stretch or stop 1, the one
        /// after 2...), as far as `most`. Stations and spaces past `most` aren't in it.
        /// </summary>
        public static Dictionary<int, int> Hops(CountyMap map, Space from, int most)
        {
            var o = new Dictionary<int, int> { [from.id] = 0 };
            var ring = new List<Space> { from };
            for (int h = 1; h <= most && ring.Count > 0; h++)
            {
                var next = new List<Space>();
                foreach (var s in ring)
                    foreach (var n in map.Neighbours(s))
                    {
                        if (o.ContainsKey(n.id)) continue;
                        o[n.id] = h;
                        next.Add(n);
                    }
                ring = next;
            }
            return o;
        }

        /// <summary>A stretch of highway on a shortest way to the town you're heading for (`toHead`: CountyRoute.DistancesTo it; null: no town).</summary>
        static bool OnTheWay(CountyMap map, Space s, double[] toHead)
        {
            if (toHead == null || s.kind != SpaceKind.Highway || s.highway < 0 || s.highway >= map.highways.Count) return false;
            var hw = map.highways[s.highway];
            double a = toHead[hw.a.space], b = toHead[hw.b.space];
            return double.IsFinite(a) && double.IsFinite(b) && Math.Abs(Math.Abs(a - b) - hw.length) < 1;
        }
    }
}

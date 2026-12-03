// What the county builds as you drive, and when you're held at an edge behind
// the loading bar (Shared/County/CountyBuild, which CountyDrive follows). Beta
// issue #40: on the web, every drive through the north junction was a loading
// bar. This checks the rules one at a time, then drives out of Porchlight
// through the junction to each of your towns the way the web build would, a
// frame at a time at 10 and 25 frames a second, with each space costing about
// what it does there, and checks you're never held at a road space.
//
//   dotnet run --project "unity/Tools~/Checks" -- build
//   BUILD_TRACE=1 ...                                   # and what's planned every half second of each drive

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Porchlight.Core;
using Porchlight.County;

static class BuildCheck
{
    static int failed;

    static void Expect(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) failed++;
    }

    public static int Run()
    {
        failed = 0;
        var map = Map();
        var porchlight = map.towns[Place.Porchlight];
        var junction = map.spaces.First(s => s.kind == SpaceKind.Junction);
        var north = map.spaces.First(s => s.kind == SpaceKind.Highway && Ends(map, s, porchlight, junction));
        var mine2 = map.towns[Place.Mine2];
        var toMine2 = map.spaces.First(s => s.kind == SpaceKind.Highway && Ends(map, s, junction, mine2));
        Console.WriteLine($"county: {map.spaces.Count} spaces; the junction {junction.x0},{junction.y0}; the north road {north.width}x{north.height}");

        Console.WriteLine("budget");
        Expect(CountyBuild.Budget(1000.0 / 60, false) == CountyBuild.BUDGET_MS, "60 fps: 5 ms a frame, as before");
        Expect(Math.Abs(CountyBuild.Budget(100, false) - 15) < 1e-9, "10 fps: 15 ms a frame (three times the work a second, a frame 15% longer)");
        Expect(CountyBuild.Budget(1000, false) == CountyBuild.BUDGET_MAX_MS, "a stalled frame doesn't make the next one longer still");
        Expect(CountyBuild.Budget(1000.0 / 60, true) == CountyBuild.WAIT_MS && CountyBuild.Budget(100, true) == 50, "held at an edge: 28 ms, or half a slow frame");
        Expect(CountyBuild.Budget(double.NaN, false) == CountyBuild.BUDGET_MS, "no frame time yet: 5 ms");
        var split = CountyBuild.Split(10, true, true, true, true);
        Expect(split.road > split.town && split.town > 0 && Math.Abs(split.road + split.town - 10) < 1e-9, "a road and a town both soon: shared, the road's the bigger share, the frame's work no more");
        Expect(CountyBuild.Split(10, true, true, true, false) == (10, 0), "a road soon, a town to the side: the road first");
        Expect(CountyBuild.Split(10, true, true, false, false) == (0, 10), "a side road or a station waits for a town");
        Expect(CountyBuild.Split(10, true, false) == (10, 0) && CountyBuild.Split(10, false, true) == (0, 10), "one building: all of it");

        Console.WriteLine("the loading bar");
        Expect(!CountyBuild.Holds(junction, toMine2, BuildState.Ready), "a space built already: straight in, no bar");
        Expect(CountyBuild.Holds(junction, toMine2, BuildState.Building) && CountyBuild.Holds(junction, toMine2, BuildState.None), "one not ready: held at its edge");
        Expect(!CountyBuild.Holds(junction, junction, BuildState.None) && !CountyBuild.Holds(junction, null, BuildState.None), "the space you're in, or open country: nothing to wait for");
        Expect(!CountyBuild.ShowLoading(CountyBuild.SHOW_AFTER_MS - 1) && CountyBuild.ShowLoading(CountyBuild.SHOW_AFTER_MS), $"held for less than {CountyBuild.SHOW_AFTER_MS:0} ms: no bar flashed up");

        Console.WriteLine("the plan");
        {
            // On the north road, Porchlight behind you, a town of yours being built: the junction is begun all the same.
            var at = Along(map, north, 0.6);
            var states = new Dictionary<int, BuildState> { [porchlight.id] = BuildState.Ready, [north.id] = BuildState.Ready, [mine2.id] = BuildState.Building };
            var plan = CountyBuild.Plan(map, north, at, Of(states), head: mine2);
            Expect(plan.road == junction.id, $"a town being built doesn't hold up the road: the junction's begun ({Name(map, plan.road)})");
            Expect(plan.town == mine2.id, "and the town carries on beside it");
        }
        {
            // Nothing built ahead, on the north road: the junction (next to it) before any other road.
            var at = Along(map, north, 0.5);
            var plan = CountyBuild.Plan(map, north, at, Of(new Dictionary<int, BuildState> { [north.id] = BuildState.Ready }));
            Expect(plan.road == junction.id, $"the space next to yours first: the junction ({Name(map, plan.road)})");
        }
        {
            // In the junction on the way to your second town: its highway first of the three.
            var at = new Vec2(junction.x0 + junction.width / 2.0, junction.y0 + junction.height / 2.0);
            var states = new Dictionary<int, BuildState> { [junction.id] = BuildState.Ready, [north.id] = BuildState.Ready };
            var plan = CountyBuild.Plan(map, junction, at, Of(states), head: mine2);
            Expect(plan.road == toMine2.id, $"on the way to a town: its highway out of the junction first ({Name(map, plan.road)})");
            // ...and with no town in mind, the one you're driving towards.
            var east = map.spaces.First(s => s.kind == SpaceKind.Highway && Ends(map, s, junction, map.towns[Place.Mine3]));
            var going = new Vec2(at.x + 60, at.y);
            plan = CountyBuild.Plan(map, junction, at, Of(states), soon: going);
            Expect(plan.road == east.id, $"no town in mind: the road you're driving towards first ({Name(map, plan.road)})");
        }
        {
            // Over the line into a road space that isn't begun while another is being built: it comes first.
            var at = Along(map, north, 0.98);
            var west = map.spaces.First(s => s.kind == SpaceKind.Highway && Ends(map, s, junction, map.towns[Place.Mine1]));
            var states = new Dictionary<int, BuildState> { [north.id] = BuildState.Ready, [west.id] = BuildState.Building };
            var plan = CountyBuild.Plan(map, north, at, Of(states), ahead: junction);
            Expect(plan.road == junction.id && !plan.letGo.Contains(west.id), "the space you're held at the edge of first; the one begun waits, not thrown away");
        }
        {
            // A town begun isn't thrown away for another that's come a little nearer, only for being left well
            // behind: driving through the junction to each of your towns, none is begun twice; and going round
            // and round inside the junction (where Porchlight and your three are all about as far), none is
            // thrown away at all.
            int twice = 0, aroundJunction = 0;
            void Go(List<Vec2> route, Space start, Dictionary<int, BuildState> states, HashSet<int> begun, ref int dropped)
            {
                var active = start;
                double length = Length(route);
                for (double d = 0; d < length; d += 4)
                {
                    var at = PointAlong(route, d);
                    var s = map.SpaceAt(at, active);
                    if (s != null) active = s;
                    states[active.id] = BuildState.Ready;
                    var plan = CountyBuild.Plan(map, active, at, Of(states), soon: PointAlong(route, Math.Min(length, d + 60)));
                    foreach (int id in plan.letGo)
                    {
                        if (states.TryGetValue(id, out var st) && st == BuildState.Building && map.spaces[id].kind == SpaceKind.Town) dropped++;
                        states.Remove(id);
                    }
                    // Each town is begun (and, here, never finished: the worst case for throwing one away).
                    if (plan.town >= 0 && !states.ContainsKey(plan.town))
                    {
                        if (!begun.Add(plan.town)) twice++;
                        states[plan.town] = BuildState.Building;
                    }
                    if (plan.road >= 0) states[plan.road] = BuildState.Ready;
                }
            }
            foreach (var mine in new[] { Place.Mine1, Place.Mine2, Place.Mine3 })
            {
                int dropped = 0;
                Go(Route(map, porchlight, map.towns[mine]), porchlight, new Dictionary<int, BuildState> { [porchlight.id] = BuildState.Ready }, new HashSet<int>(), ref dropped);
            }
            {
                double cx = junction.x0 + junction.width / 2.0, cy = junction.y0 + junction.height / 2.0, r = junction.width / 2.0 - 4;
                var round = new List<Vec2>();
                for (int lap = 0; lap < 3; lap++)
                    for (int k = 0; k < 36; k++)
                        round.Add(new Vec2(cx + r * Math.Cos(k * Math.PI / 18), cy + r * Math.Sin(k * Math.PI / 18)));
                var states = new Dictionary<int, BuildState> { [porchlight.id] = BuildState.Ready, [junction.id] = BuildState.Ready };
                Go(round, junction, states, new HashSet<int>(), ref aroundJunction);
            }
            Expect(twice == 0, $"through the junction to each of your towns: no town begun, thrown away and begun again ({twice})");
            Expect(aroundJunction == 0, $"round and round in the junction: no town half built thrown away ({aroundJunction})");
        }

        Console.WriteLine("driving out to your towns, a frame at a time as the web build does (each space about what it costs there)");
        foreach (double fps in new[] { 10.0, 25.0 })
            foreach (bool trip in new[] { false, true })
                foreach (var mine in new[] { Place.Mine1, Place.Mine2, Place.Mine3 })
                {
                    var town = map.towns[mine];
                    var now = Drive(map, porchlight, town, fps, trip, false);
                    var old = Drive(map, porchlight, town, fps, trip, true);
                    string label = $"{fps:0} fps, to {town.name}{(trip ? " on a trip" : "")}";
                    Console.WriteLine($"    {label}: held {now.held:0.0} s at {Where(now.at)} (one at a time, as it was: {old.held:0.0} s at {Where(old.at)})");
                    // On a trip the way is known, and the road's always ready. With no way in mind, which of the
                    // junction's three roads you'll take is only known as you turn into one: held a moment at most,
                    // never long enough for the loading bar.
                    if (trip) Expect(now.atRoad < 1e-9, $"{label}: never held at a road space ({now.atRoad:0.00} s)");
                    else Expect(now.longestRoad * 1000 < CountyBuild.SHOW_AFTER_MS, $"{label}: never held at a road space long enough for the loading bar (longest {now.longestRoad:0.0} s)");
                    Expect(old.atRoad > now.atRoad, $"{label}: held at the road less than one at a time ({old.atRoad:0.0} s)");
                }

        Console.WriteLine("rooms along the roads");
        {
            // Driving a highway end to end changes rooms once, at its middle, or not at all (the north room's own):
            // a second change a moment after the first is a room joined and left again straight away.
            var flaps = new List<string>();
            foreach (var hw in map.highways)
            {
                string room = null;
                int changes = 0;
                for (double s = 0; s <= hw.length; s += 0.5)
                {
                    string r = map.RoomAt(CountyMap.PointAt(hw, s));
                    if (room != null && r != room) changes++;
                    room = r;
                }
                if (changes > 1) flaps.Add($"{hw.name} ({changes})");
            }
            Expect(flaps.Count == 0, $"one change of room at most along each highway{(flaps.Count > 0 ? ": " + string.Join(", ", flaps) : "")}");
        }

        Console.WriteLine(failed == 0 ? "build: all ok" : $"build: {failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    static string Where(Dictionary<string, double> at) => at.Count == 0 ? "nothing" : string.Join(", ", at.Select(kv => $"{kv.Key} {kv.Value:0.0} s"));

    /// <summary>The county with three towns of yours (128 square, as a new town is), and the trains' stations, as the game lays it out.</summary>
    static CountyMap Map()
    {
        var towns = CountyCheck.PublicTowns();
        for (int i = 0; i < 3; i++)
            towns.Add(new PlacedTown { place = CountyMap.MineSlot(i), name = "Mine " + (i + 1), key = $"seed=build{i}", width = 128, height = 128 });
        var map = CountyMap.Build(towns, "acct");
        try { CountyRail.AddSpaces(map, CountyRail.Build(map)); } catch (Exception e) { Console.WriteLine("  (no County Loop: " + e.Message + ")"); }
        try { CountyRail.AddSpaces(map, CountyRail.BuildHome(map)); } catch (Exception e) { Console.WriteLine("  (no Home Line: " + e.Message + ")"); }
        return map;
    }

    static bool Ends(CountyMap map, Space s, Space a, Space b)
    {
        var hw = map.highways[s.highway];
        return hw.a.space == a.id && hw.b.space == b.id || hw.a.space == b.id && hw.b.space == a.id;
    }

    static Func<int, BuildState> Of(Dictionary<int, BuildState> states) => id => states.TryGetValue(id, out var s) ? s : BuildState.None;

    static string Name(CountyMap map, int id) => id < 0 ? "nothing" : map.spaces[id].name ?? map.spaces[id].kind.ToString().ToLowerInvariant();

    static Vec2 Along(CountyMap map, Space stretch, double f)
    {
        var hw = map.highways[stretch.highway];
        return CountyMap.PointAt(hw, stretch.s0 + (stretch.s1 - stretch.s0) * f);
    }

    /// <summary>From the middle of `from` out by its gate and along the highways to the middle of `to` (straight across each stop on the way).</summary>
    static List<Vec2> Route(CountyMap map, Space from, Space to)
    {
        var mid = new Vec2(from.x0 + from.width / 2.0, from.y0 + from.height / 2.0);
        var o = new List<Vec2> { mid };
        o.AddRange(CountyRoute.Ahead(map, from, mid, to, 1e9));
        o.Add(new Vec2(to.x0 + to.width / 2.0, to.y0 + to.height / 2.0));
        return o;
    }

    static double Length(List<Vec2> pts)
    {
        double d = 0;
        for (int i = 1; i < pts.Count; i++) d += Geo.Dist(pts[i - 1], pts[i]);
        return d;
    }

    static Vec2 PointAlong(List<Vec2> pts, double d)
    {
        for (int i = 1; i < pts.Count; i++)
        {
            double l = Geo.Dist(pts[i - 1], pts[i]);
            if (d <= l && l > 0) return new Vec2(pts[i - 1].x + (pts[i].x - pts[i - 1].x) * d / l, pts[i - 1].y + (pts[i].y - pts[i - 1].y) * d / l);
            d -= l;
        }
        return pts[pts.Count - 1];
    }

    /// <summary>A boosted car (Vehicle.TOP_SPEED × CAR_BOOST), tiles a second.</summary>
    const double SPEED = 17.7;

    /// <summary>
    /// About what each space costs on the web (ms of work, no threads): a road space a fixed part and more for a
    /// longer road; a town its world (Porchlight's 1.7 s of its 13, by its size) and, the first time, growing it
    /// from its key (the rest). Guesses from the game's logs ("built ... ms of work"), on the slow side.
    /// </summary>
    static double Cost(CountyMap map, Space s, HashSet<int> grown)
    {
        if (s.kind == SpaceKind.Highway) return 150 + 2.0 * (s.s1 - s.s0);
        if (s.kind != SpaceKind.Town) return 300;
        double size = s.width * s.height / (256.0 * 256.0);
        return 1700 * size + (grown.Contains(s.id) ? 0 : 11300 * size);
    }

    /// <summary>
    /// Out of Porchlight's middle and along to `to`'s, a frame at a time at `fps`: each frame what CountyBuild
    /// plans is built (its share of the frame's work, each space costing Cost), the car held at the edge of a
    /// space that isn't ready. `oneAtATime`: as it was, one job at a time, a road waiting on a town, 5 ms a frame.
    /// How long it was held, by where, and how much of that at a road space.
    /// </summary>
    static (double held, double atRoad, double longestRoad, Dictionary<string, double> at) Drive(CountyMap map, Space from, Space to, double fps, bool trip, bool oneAtATime)
    {
        var route = Route(map, from, to);
        double total = Length(route), dt = 1 / fps, frameMs = 1000 / fps;
        var states = new Dictionary<int, BuildState> { [from.id] = BuildState.Ready };
        var work = new Dictionary<int, double>();
        var grown = new HashSet<int> { from.id };
        var active = from;
        double d = 0, held = 0, atRoad = 0, run = 0, longestRoad = 0;
        var at = new Dictionary<string, double>();
        int oneJob = -1;
        for (int frame = 0; frame < 200000 && d < total; frame++)
        {
            var here = PointAlong(route, d);
            var nextAt = PointAlong(route, Math.Min(total, d + SPEED * dt));
            var ahead = map.SpaceAt(nextAt, active);
            var aheadState = ahead != null && states.TryGetValue(ahead.id, out var st0) ? st0 : BuildState.None;
            bool hold = CountyBuild.Holds(active, ahead, aheadState);
            var head = trip ? CountyRoute.NextTown(map, active, here, to) : null;
            var soon = PointAlong(route, Math.Min(total, d + SPEED * CountyBuild.SOON_S));
            var plan = CountyBuild.Plan(map, active, here, Of(states), head, null, hold ? ahead : null, soon);
            if (Environment.GetEnvironmentVariable("BUILD_TRACE") == "1" && !oneAtATime && frame % 5 == 0)
                Console.WriteLine($"      {frame * dt,6:0.0}s {d,6:0} in {Name(map, active.id)}: road {Name(map, plan.road)}, town {Name(map, plan.town)}{(hold ? ", held at " + Name(map, ahead.id) : "")}{(plan.letGo.Count > 0 ? ", let go " + string.Join(", ", plan.letGo.Select(i => Name(map, i) + " " + (states.TryGetValue(i, out var q) ? q : BuildState.None))) : "")}");
            foreach (int id in plan.letGo)
            {
                states.Remove(id);
                work.Remove(id);
                if (oneJob == id) oneJob = -1;
            }
            if (oneAtATime)
            {
                // As it was: one job, finished before the next is begun (unless no longer wanted), the town you're
                // heading for first, else the nearest box; 5 ms a frame, 28 while held.
                if (oneJob >= 0 && !plan.want.Contains(oneJob)) { states.Remove(oneJob); work.Remove(oneJob); oneJob = -1; }
                if (oneJob < 0)
                {
                    double best = double.PositiveInfinity;
                    foreach (int id in plan.want)
                    {
                        if (states.ContainsKey(id)) continue;
                        double r = map.spaces[id] == head ? -1 : CountyMap.DistanceTo(map.spaces[id], here);
                        if (r < best) { best = r; oneJob = id; }
                    }
                }
                if (oneJob >= 0) Work(map, oneJob, hold ? CountyBuild.WAIT_MS : CountyBuild.BUDGET_MS, states, work, grown, ref oneJob);
            }
            else
            {
                double budget = CountyBuild.Budget(frameMs, hold);
                int road = plan.road, town = plan.town;
                if (hold && ahead != null)
                {
                    // Held: all of it to the space you're held at.
                    int a = ahead.id;
                    Work(map, a, budget, states, work, grown, ref a);
                }
                else
                {
                    var (r, t) = CountyBuild.Split(budget, road >= 0, town >= 0, plan.roadSoon, plan.townSoon);
                    double left = 0;
                    if (road >= 0 && r > 0) left = Work(map, road, r, states, work, grown, ref road);
                    if (town >= 0) left = Work(map, town, t + left, states, work, grown, ref town);
                    if (road >= 0 && left > 0) Work(map, road, left, states, work, grown, ref road);
                }
            }
            if (hold)
            {
                held += dt;
                string name = ahead.name ?? ahead.kind.ToString().ToLowerInvariant();
                at[name] = (at.TryGetValue(name, out var h) ? h : 0) + dt;
                if (ahead.kind != SpaceKind.Town)
                {
                    atRoad += dt;
                    run += dt;
                    longestRoad = Math.Max(longestRoad, run);
                }
                continue;
            }
            run = 0;
            d = Math.Min(total, d + SPEED * dt);
            if (ahead != null && ahead != active) active = ahead;
        }
        return (held, atRoad, longestRoad, at);
    }

    /// <summary>`ms` of work on a space: begun if it isn't, ready once its cost is paid. What's left over (ms), if it's done.</summary>
    static double Work(CountyMap map, int id, double ms, Dictionary<int, BuildState> states, Dictionary<int, double> work, HashSet<int> grown, ref int job)
    {
        if (!states.ContainsKey(id)) states[id] = BuildState.Building;
        if (states[id] == BuildState.Ready) { job = -1; return ms; }
        var s = map.spaces[id];
        double done = (work.TryGetValue(id, out var w) ? w : 0) + ms, cost = Cost(map, s, grown);
        work[id] = done;
        if (done < cost) return 0;
        states[id] = BuildState.Ready;
        if (s.kind == SpaceKind.Town) grown.Add(id);
        job = -1;
        return done - cost;
    }
}

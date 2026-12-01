// The County Loop (docs/trains.md): laid out from the county, clear of every
// town and highway it doesn't cross, dead straight and level along every
// platform, the same line whatever towns of your own you have, each station's
// ground its town's room's, and two trains that keep to their timetable and
// beat a car across the county. Writes what the server and Manage read
// (server/towns/rail.json) when given a path: `rail [server/towns/rail.json]`.

using System;
using System.Collections.Generic;
using System.Linq;
using Porchlight.Core;
using Porchlight.County;
using Porchlight.Model;
using Porchlight.Rail;

static class RailCheck
{
    static string N(double v) => Numbers.ToFixed(v, 1);

    public static int Run(string outFile)
    {
        int failed = 0;
        void Fail(string what) { Console.WriteLine("FAIL " + what); failed++; }
        var towns = CountyCheck.PublicTowns();
        var t0 = DateTime.UtcNow;
        var map = CountyMap.Build(towns, "acct");
        var line = CountyRail.Build(map);
        Console.WriteLine($"laid out in {(DateTime.UtcNow - t0).TotalMilliseconds:0} ms");
        if (line == null) { Fail("no line"); return 1; }
        Console.WriteLine($"the loop: {N(line.length)} tiles ({N(line.length * 4 / 1000)} km), {line.points.Count} points, {line.stations.Count} stations, {line.bridges.Count} bridges");

        // Stations: one for each public town, in order along the line.
        var publicTowns = map.spaces.Where(s => s.kind == SpaceKind.Town && !s.isPrivate).ToList();
        foreach (var town in publicTowns)
            if (!line.stations.Any(st => st.townKey == town.townKey)) Fail($"{town.name} has no station");
        if (line.stations.Count > 0 && line.stations[0].town != Place.Porchlight) Fail("the first station isn't Porchlight's");
        foreach (var st in line.stations)
            Console.WriteLine($"  station {st.id} {st.name}: by its {st.gate} gate, {N(st.s)} along, platform at {N(st.at.x)},{N(st.at.y)}, ground {st.x0},{st.y0} {st.width}×{st.height}");
        foreach (var b in line.bridges)
            Console.WriteLine($"  bridge over {map.highways[b.highway].name} at {N(b.s)} along ({N(b.at.x)},{N(b.at.y)})");

        // Clear of every town, of the highways it doesn't cross, and of the private side.
        var crossed = new HashSet<int>(line.bridges.Select(b => b.highway));
        double nearTown = double.PositiveInfinity, nearRoad = double.PositiveInfinity;
        string nearTownAt = "", nearRoadAt = "";
        foreach (var p in line.points)
        {
            if (CountyMap.IsPrivateGround(p)) { Fail($"the line goes onto the private side at {N(p.x)},{N(p.y)}"); break; }
            foreach (var s in publicTowns)
            {
                double d = CountyMap.DistanceTo(s, p);
                if (d < nearTown) { nearTown = d; nearTownAt = $"{s.name} at {N(p.x)},{N(p.y)}"; }
            }
            foreach (var hw in map.highways)
            {
                if (crossed.Contains(hw.id)) continue;
                double d = CountyMap.Nearest(hw, p).dist;
                if (d < nearRoad) { nearRoad = d; nearRoadAt = $"{hw.name} at {N(p.x)},{N(p.y)}"; }
            }
        }
        Console.WriteLine($"nearest a town: {N(nearTown)} tiles ({nearTownAt}); nearest a highway it doesn't cross: {N(nearRoad)} ({nearRoadAt})");
        if (nearTown < CountyRail.CLEAR_TOWN - 5) Fail($"the line comes within {N(nearTown)} of {nearTownAt}");
        if (nearRoad < CountyRail.CLEAR_ROAD - 5) Fail($"the line comes within {N(nearRoad)} of the {nearRoadAt}");
        foreach (var town in publicTowns)
        {
            double d = line.points.Min(p => CountyMap.DistanceTo(town, p));
            Console.WriteLine($"  passes {N(d)} tiles from {town.name}'s edge");
            if (d > 26) Fail($"the line keeps {N(d)} tiles off {town.name}: not near its edge");
        }

        // Bends: the tightest, and how slow they make the train.
        double tightest = line.bend.Max();
        Console.WriteLine($"tightest bend: radius {N(1 / Math.Max(1e-9, tightest))} tiles (taken at {N(Math.Min(Timetable.CRUISE, Math.Sqrt(Timetable.LATERAL / Math.Max(1e-9, tightest))))} tiles/s)");
        for (int i = 0; i < line.bend.Count; i++)
            if (line.bend[i] > 1.0 / 12) Console.WriteLine($"  tight: radius {N(1 / line.bend[i])} at {N(line.at[Math.Min(i, line.at.Count - 1)])} along ({N(line.points[i].x)},{N(line.points[i].y)})");
        if (1 / tightest < 4) Fail($"a bend of radius {N(1 / tightest)}: too tight");
        for (int i = 1; i < line.points.Count; i++)
            if (Geo.Dist(line.points[i - 1], line.points[i]) > 1.2) { Fail($"a gap of {N(Geo.Dist(line.points[i - 1], line.points[i]))} in the line at {N(line.points[i].x)},{N(line.points[i].y)}"); break; }

        // Platforms: straight, level, inside their station's ground, beside its gate, no bridge near.
        foreach (var st in line.stations)
        {
            for (double a = -RailLine.PLATFORM / 2; a <= RailLine.PLATFORM / 2; a += 0.5)
            {
                double s = st.s + a;
                if (line.BendAt(s) > 1e-3) { Fail($"{st.name}'s platform isn't straight ({N(a)} along it, radius {N(1 / line.BendAt(s))})"); break; }
                if (line.Height(s) > 1e-6) { Fail($"{st.name}'s platform isn't on the ground"); break; }
                foreach (int side in new[] { -1, 1 })
                {
                    var q = line.TrackAt(s, side);
                    if (!st.Contains(q.x, q.y)) { Fail($"{st.name}'s track isn't on its ground at {N(q.x)},{N(q.y)}"); a = 99; break; }
                }
            }
            if (Geo.Dist(st.at, st.gateAt) > CountyRail.CLEAR_ROAD + CountyRail.CLEAR_TOWN + CountyRail.STRAIGHT) Fail($"{st.name}'s platform is {N(Geo.Dist(st.at, st.gateAt))} from its gate");
            // Its ground: no other space's (but a highway's verge), no highway's road, and its town's room's.
            foreach (var s in map.spaces)
            {
                if (s.kind == SpaceKind.Highway) continue;
                bool overlap = s.x0 < st.x0 + st.width && st.x0 < s.x0 + s.width && s.y0 < st.y0 + st.height && st.y0 < s.y0 + s.height;
                if (overlap) Fail($"{st.name}'s ground overlaps {s.name}");
            }
            foreach (var hw in map.highways)
                foreach (var p in hw.points)
                    if (p.x > st.x0 + 0.5 && p.x < st.x0 + st.width - 0.5 && p.y > st.y0 + 0.5 && p.y < st.y0 + st.height - 0.5)
                    {
                        Fail($"the {hw.name} runs through {st.name}'s station at {N(p.x)},{N(p.y)}");
                        goto nextStation;
                    }
            for (int y = st.y0; y <= st.y0 + st.height; y += 2)
                for (int x = st.x0; x <= st.x0 + st.width; x += 2)
                {
                    string room = map.RoomAt(new Vec2(x + 0.5, y + 0.5));
                    if (room != st.townKey && !(x + 0.5 > st.x0 + st.width || y + 0.5 > st.y0 + st.height))
                    {
                        Fail($"{st.name}'s ground at {x},{y} is {room}'s room's, not its town's");
                        goto nextStation;
                    }
                }
            nextStation:;
        }
        // Stations as spaces: the town's room's, and you're in it on its platform.
        var withStations = CountyMap.Build(towns, "acct");
        CountyRail.AddSpaces(withStations, line);
        foreach (var st in line.stations)
        {
            var sp = withStations.spaces[st.space];
            if (withStations.RoomOf(sp) != st.townKey) Fail($"{sp.name}'s room isn't its town's");
            var here = withStations.SpaceAt(st.at);
            if (here != sp) Fail($"on {st.name}'s platform you're in {here?.name ?? "nowhere"}, not its station");
        }

        // The same line whatever towns of your own there are.
        foreach (var mine in new[] { 0, 1, 3 })
        {
            var list = new List<PlacedTown>(towns);
            for (int i = 0; i < mine; i++) list.Add(new PlacedTown { place = CountyMap.MineSlot(i), name = "Mine " + i, key = "seed=mine" + i, width = 128, height = 128 });
            var other = CountyRail.Build(CountyMap.Build(list, "acct" + mine));
            if (other == null || Math.Abs(other.length - line.length) > 1e-6 || other.stations.Count != line.stations.Count) Fail($"with {mine} towns of your own, a different line");
        }

        // The timetable: each train round its lap, smoothly, stopping at every station.
        var tt = new Timetable(line);
        for (int k = 0; k < Timetable.TRAINS; k++)
        {
            Console.WriteLine($"{Timetable.NAMES[k]} ({(Timetable.DirOf(k) > 0 ? "clockwise" : "anticlockwise")}): a lap in {N(tt.lap[k])} s, so one every {N(tt.lap[k] / 60)} min each way");
            var stood = new HashSet<int>();
            var last = tt.StateAt(k, 0);
            double fastest = 0;
            for (double t = 0.25; t < tt.lap[k]; t += 0.25)
            {
                var st = tt.StateAt(k, t);
                double moved = Math.Abs(line.Wrap(st.s - last.s + line.length / 2) - line.length / 2);
                if (moved > Timetable.CRUISE * 0.25 + 0.5) { Fail($"{Timetable.NAMES[k]} jumps {N(moved)} tiles at {N(t)} s"); break; }
                if (st.standing >= 0) stood.Add(st.standing);
                fastest = Math.Max(fastest, st.speed);
                if (st.speed > Timetable.CRUISE + 0.01) { Fail($"{Timetable.NAMES[k]} goes {N(st.speed)} tiles/s"); break; }
                last = st;
            }
            if (stood.Count != line.stations.Count) Fail($"{Timetable.NAMES[k]} stands at {stood.Count} of {line.stations.Count} stations");
            Console.WriteLine($"  top speed {N(fastest)} tiles/s");
            var start = tt.StateAt(k, 0);
            if (start.standing != 0) Fail($"{Timetable.NAMES[k]} doesn't start its lap at Porchlight");
            // NextAt agrees with State.
            long now = 1_764_000_000_000;
            foreach (var stn in line.stations)
            {
                var (arr, leave) = tt.NextAt(k, stn.id, now);
                var at = tt.State(k, (arr + leave) / 2);
                if (at.standing != stn.id || !at.doorsOpen) { Fail($"{Timetable.NAMES[k]}'s next call at {stn.name} isn't when it stands there"); break; }
            }
        }

        // Faster than a car across the county: the quicker train, platform to platform, against driving
        // gate to gate at a car's top speed (5.2 tiles/s on the highway, 4 through a town's streets).
        Console.WriteLine("by train (the quicker), against driving at top speed:");
        int slower = 0;
        foreach (var a in line.stations)
            foreach (var b in line.stations)
            {
                if (b.id <= a.id) continue;
                var (k, ride) = tt.Quicker(a.id, b.id);
                var (drive, through) = Drive(map, map.towns[a.town], map.towns[b.town]);
                Console.WriteLine($"  {a.name} → {b.name}: {N(ride)} s on {Timetable.NAMES[k]}; {N(drive)} s by car{(through > 0 ? $" (through {through} town{(through > 1 ? "s" : "")})" : "")}");
                if (through > 0 && ride > drive) slower++;
            }
        if (slower > 0) Fail($"{slower} trips across a town are slower by train than by car");

        if (outFile != null)
        {
            System.IO.File.WriteAllText(outFile, Json.Serialize(line.ToJson(tt)) + "\n");
            Console.WriteLine("wrote " + outFile);
        }
        Console.WriteLine(failed == 0 ? "rail: ok" : $"rail: {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>The quickest drive between two towns' gates by highway (seconds at a car's top speed), and how many towns it goes through.</summary>
    static (double seconds, int through) Drive(CountyMap map, Space from, Space to)
    {
        const double ROAD = 5.2, STREETS = 4;
        var best = new Dictionary<int, (double t, int n)> { [from.id] = (0, 0) };
        var open = new List<int> { from.id };
        while (open.Count > 0)
        {
            open.Sort((x, y) => best[x].t.CompareTo(best[y].t));
            int here = open[0];
            open.RemoveAt(0);
            var (t, n) = best[here];
            foreach (var hw in map.highways)
            {
                int other = hw.a.space == here ? hw.b.space : hw.b.space == here ? hw.a.space : -1;
                if (other < 0 || map.spaces[other].kind != SpaceKind.Town || map.spaces[other].isPrivate) continue;
                // Through the town you're in (not the first): across its streets.
                double cross = here == from.id ? 0 : (map.spaces[here].width + map.spaces[here].height) / 2.0 / STREETS;
                double tt = t + cross + hw.length / ROAD;
                int nn = n + (here == from.id ? 0 : 1);
                if (!best.TryGetValue(other, out var had) || tt < had.t)
                {
                    best[other] = (tt, nn);
                    if (!open.Contains(other)) open.Add(other);
                }
            }
        }
        return best.TryGetValue(to.id, out var r) ? r : (double.PositiveInfinity, 0);
    }
}

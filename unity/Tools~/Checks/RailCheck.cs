// The County Loop (docs/trains.md): laid out from the county, clear of every
// town and highway it doesn't cross, dead straight and level along every
// platform, the same line whatever towns of your own you have, each station's
// ground its town's room's, and two trains that keep to their timetable and
// beat a car across the county. Writes what the server and Manage read
// (server/towns/rail/county-loop.json) when given a path: `rail [server/towns/rail/county-loop.json]`.

using System;
using System.Collections.Generic;
using System.Linq;
using Porchlight.Core;
using Porchlight.County;
using Porchlight.Model;
using Porchlight.Rail;
using Porchlight.Explore;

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
        // RAIL_DUMP=x0,y0,x1,y1: the line's points in that box (to look at a bend).
        var dump = Environment.GetEnvironmentVariable("RAIL_DUMP");
        if (dump != null)
        {
            var b = dump.Split(',').Select(double.Parse).ToArray();
            for (int i = 0; i < line.points.Count; i += 2)
            {
                var p = line.points[i];
                if (p.x >= b[0] && p.y >= b[1] && p.x <= b[2] && p.y <= b[3]) Console.WriteLine($"  pt {N(line.at[i])}: {N(p.x)},{N(p.y)} bend {line.bend[i]:0.000}");
            }
        }
        // RAIL_AT=moment (ms): where each train is then, as the game has it (to hold Manage's map to it).
        if (Environment.GetEnvironmentVariable("RAIL_AT") is string atEnv && long.TryParse(atEnv, out long atMoment))
        {
            var att = new Timetable(line);
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                var ts = att.State(k, atMoment);
                var mid = line.PointAt(ts.s);
                Console.WriteLine($"  at {atMoment}: {att.Name(k)} phase {att.Phase(k, atMoment):0.00} lap {att.lap[k]:0.000} offset {att.offset[k]} s {ts.s:0.00} middle {mid.x:0.00},{mid.y:0.00} standing {ts.standing}");
            }
        }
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
            // Only up to the junction (between it and the private line, beside the north road), where your own line meets it.
            var jn = map.junction;
            bool approach = jn != null && p.y >= jn.y0 + jn.height && Math.Abs(p.x - (jn.x0 + jn.width / 2.0)) < 60;
            if (CountyMap.IsPrivateGround(p) && !approach) { Fail($"the line goes onto the private side at {N(p.x)},{N(p.y)}"); break; }
            foreach (var s in publicTowns.Append(map.junction))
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
        // The camera takes anything faster than Follow.MAX_SPEED for a jump: a train near it shakes the carriage about you.
        if (Timetable.CRUISE * 2 > Porchlight.Explore.Follow.MAX_SPEED) Fail($"the train's cruise ({Timetable.CRUISE}) is too near the camera's jump speed ({Porchlight.Explore.Follow.MAX_SPEED})");
        // Carriages spaced along their own track: through every bend (inside track or out), one's front bogie is as far
        // from the next one's back bogie as on the straight, never bunched up on the inside of a bend or pulled apart outside.
        {
            var ctt = new Timetable(line);
            double want = Carriage.LENGTH + Carriage.GAP - 2 * Train.BOGIE, worst = 0;
            for (int k = 0; k < Timetable.TRAINS; k++)
                for (double ph = 0; ph < ctt.lap[k]; ph += 0.5)
                {
                    var ts = ctt.StateAt(k, ph);
                    for (int c = 0; c + 1 < Carriage.CARS; c++)
                    {
                        var (a0, f0, _) = Train.CarPose(line, ts, c);
                        var (a1, f1, _) = Train.CarPose(line, ts, c + 1);
                        var front = new Vec2(a0.x + f0.x * Train.BOGIE, a0.y + f0.y * Train.BOGIE);
                        var back = new Vec2(a1.x - f1.x * Train.BOGIE, a1.y - f1.y * Train.BOGIE);
                        worst = Math.Max(worst, Math.Abs(Geo.Dist(front, back) - want));
                    }
                }
            Console.WriteLine($"carriages: bogies {N(want)} tiles apart across each gangway, within {worst:0.000}");
            if (worst > 0.1) Fail($"carriages' bogies {worst:0.00} tiles out of place through a bend");
        }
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
                    if (room != (st.townKey ?? map.northRoom) && !(x + 0.5 > st.x0 + st.width || y + 0.5 > st.y0 + st.height))
                    {
                        Fail($"{st.name}'s ground at {x},{y} is {room}'s room's, not its town's");
                        goto nextStation;
                    }
                }
            nextStation:;
        }
        // Stations as spaces: the town's room's, and you're in it on its platform.
        var stationMap = CountyMap.Build(towns, "acct");
        CountyRail.AddSpaces(stationMap, line);
        foreach (var st in line.stations)
        {
            var sp = stationMap.spaces[st.space];
            if (stationMap.RoomOf(sp) != (st.townKey ?? stationMap.northRoom)) Fail($"{sp.name}'s room isn't its town's");
            var here = stationMap.SpaceAt(st.at);
            if (here != sp) Fail($"on {st.name}'s platform you're in {here?.name ?? "nowhere"}, not its station");
        }

        // Clear of every account's own highways (they wind with its towns' sizes; the County Loop is the same for all).
        {
            double worst = double.PositiveInfinity;
            string worstAt = "";
            var rng = new Rng("rail:mine");
            for (int v = 0; v < 24; v++)
            {
                var list = new List<PlacedTown>(towns);
                for (int i = 0; i < 3; i++)
                    if (rng.Chance(0.75)) list.Add(new PlacedTown { place = CountyMap.MineSlot(i), name = "Mine " + i, key = "seed=mine" + i + v, width = 16 * rng.Int(2, 16), height = 16 * rng.Int(2, 16) });
                var vm = CountyMap.Build(list, "acct-v" + v);
                foreach (var hw in vm.highways.Where(h => h.isPrivate))
                    foreach (var p in line.points)
                    {
                        if (p.y > -40) continue;
                        double d = CountyMap.Nearest(hw, p).dist;
                        if (d < worst) { worst = d; worstAt = $"{hw.name} at {N(p.x)},{N(p.y)}"; }
                    }
            }
            Console.WriteLine($"nearest any account's own highway: {N(worst)} tiles ({worstAt})");
            if (worst < 10) Fail($"the County Loop comes within {N(worst)} of {worstAt}");
        }

        // The same line whatever towns of your own there are.
        foreach (var mine in new[] { 0, 1, 3 })
        {
            var list = new List<PlacedTown>(towns);
            for (int i = 0; i < mine; i++) list.Add(new PlacedTown { place = CountyMap.MineSlot(i), name = "Mine " + i, key = "seed=mine" + i, width = 128, height = 128 });
            var otherMap = CountyMap.Build(list, "acct" + mine);
            var other = CountyRail.Build(otherMap);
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
                Space Of(RailStation st) => st.town >= 0 ? map.towns[st.town] : map.junction;
                var (drive, through) = Drive(map, Of(a), Of(b));
                Console.WriteLine($"  {a.name} → {b.name}: {N(ride)} s on {Timetable.NAMES[k]}; {N(drive)} s by car{(through > 0 ? $" (through {through} town{(through > 1 ? "s" : "")})" : "")}");
                // (Within a quarter: the way up to the junction and back, for the change to your own line, makes the
                // loop long the other way round, so a train from one side of the county to the other can lose a little.)
                if (through > 0 && ride > drive * 1.25) slower++;
            }
        if (slower > 0) Fail($"{slower} trips across a town are much slower by train than by car");

        // Station ground: built as a space, walkable from the highway's verge over the crossing to the platform, not on the tracks
        // beside it (where a train stands); past it, and the far side, the countryside's grass (`Checks roam` walks it).
        {
            foreach (var sp in stationMap.spaces.Where(x => x.kind == SpaceKind.Station))
            {
                var st = stationMap.rail.stations[sp.station];
                var t1 = DateTime.UtcNow;
                var m = RoadSpaces.Build(stationMap, sp);
                double ms = (DateTime.UtcNow - t1).TotalMilliseconds;
                bool Walk(int x, int y) => x >= 0 && y >= 0 && x < m.width && y < m.height && m.OnFoot(y * m.width + x);
                (int, int) Tile(Vec2 w) { var l = sp.ToLocal(w); return ((int)Math.Floor(l.x), (int)Math.Floor(l.y)); }
                // From every tile the highway draws (its verge), as far as you can walk.
                var reached = new bool[m.width * m.height];
                var q = new Queue<(int, int)>();
                for (int y = 0; y < m.height; y++)
                    for (int x = 0; x < m.width; x++)
                        if (m.foreign[y * m.width + x] == 1) { reached[y * m.width + x] = true; q.Enqueue((x, y)); }
                int verge = q.Count;
                while (q.Count > 0)
                {
                    var (x, y) = q.Dequeue();
                    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int nx = x + dx, ny = y + dy;
                        if (!Walk(nx, ny) || reached[ny * m.width + nx]) continue;
                        reached[ny * m.width + nx] = true;
                        q.Enqueue((nx, ny));
                    }
                }
                bool Reached(Vec2 w) { var (x, y) = Tile(w); return x >= 0 && y >= 0 && x < m.width && y < m.height && reached[y * m.width + x]; }
                if (verge == 0) Fail($"{st.name}'s station: no highway verge on its ground");
                if (!Reached(RailRide.CrossingFoot(st))) Fail($"{st.name}'s station: can't walk from the highway to its crossing");
                if (!Reached(RailRide.OnPlatform(st))) Fail($"{st.name}'s station: can't walk from the highway to its platform");
                // Nothing planted on it, and a paved path from the town's edge, all on walkable ground, to the crossing.
                if (m.bare == null || m.bare.Any(b => !b)) Fail($"{st.name}'s station: trees could be planted on its ground");
                var path = RoadSpaces.StationPath(stationMap, sp);
                if (path == null) Fail($"{st.name}'s station: no path to it");
                else
                {
                    var town = st.town >= 0 ? stationMap.spaces.First(x => x.kind == SpaceKind.Town && x.place == st.town) : stationMap.junction;
                    var startW = sp.ToWorld(path[0]);
                    double fromTown = CountyMap.DistanceTo(town, startW);
                    int off = 0, pathTiles = 0;
                    for (int k = 1; k < path.Count; k++)
                        for (double u = 0; u <= 1; u += 0.05)
                        {
                            var pl = new Vec2(path[k - 1].x + (path[k].x - path[k - 1].x) * u, path[k - 1].y + (path[k].y - path[k - 1].y) * u);
                            int px = (int)Math.Floor(pl.x), py = (int)Math.Floor(pl.y);
                            pathTiles++;
                            if (!Walk(Math.Min(m.width - 1, Math.Max(0, px)), Math.Min(m.height - 1, Math.Max(0, py)))) off++;
                        }
                    int paved = 0;
                    for (int i = 0; i < m.tiles.overlay.Length; i++) if (m.tiles.overlay[i] == Overlay.PATH) paved++;
                    if (fromTown > 1.5) Fail($"{st.name}'s station: its path starts {fromTown:0.0} tiles from the town's edge");
                    if (off > 0) Fail($"{st.name}'s station: {off} of its path's points are off its ground");
                    if (paved < 10) Fail($"{st.name}'s station: its path's only {paved} tiles paved");
                    Console.WriteLine($"  {st.name}'s path: {paved} tiles paved, from {fromTown:0.0} off the town's edge to the crossing");
                    if (Environment.GetEnvironmentVariable("RAIL_DEBUG") != null) Console.WriteLine($"    box {sp.x0},{sp.y0} {sp.width}x{sp.height} path {string.Join(" ", path.Select(q => sp.ToWorld(q).ToString()))} foot {RailRide.CrossingFoot(st)} toRoad {st.toRoad} along {st.along} hwdist {CountyMap.Nearest(stationMap.highways[st.highway], RailRide.CrossingFoot(st)).dist:0.0}");
                }
                foreach (int side in new[] { -1, 1 })
                {
                    // Beside the platform its edge is fenced (the mask runs out a little way past it): further out, not walkable;
                    // past the platform, the line's walkable (where it's on the station's ground).
                    var by = line.TrackAt(st.s + 6, side);
                    var outward = Geo.Sub(by, line.PointAt(st.s + 6));
                    var (tx, ty) = Tile(Geo.Add(by, Geo.Scale(outward, 0.9 / Math.Max(1e-9, Numbers.Hypot(outward.x, outward.y)))));
                    if (Walk(tx, ty)) Fail($"{st.name}'s station: its track ({side}) is walkable beside the platform");
                    (tx, ty) = Tile(line.TrackAt(st.s + RailLine.PLATFORM, side));
                    if (tx >= 0 && ty >= 0 && tx < m.width && ty < m.height && !Walk(tx, ty)) Fail($"{st.name}'s station: its track ({side}) isn't walkable past the platform");
                }
                // And over from the road in the highway's own grid: from its road to a tile 2 inside the station's ground.
                foreach (var hs in stationMap.spaces.Where(x => x.kind == SpaceKind.Highway && x.highway == st.highway))
                {
                    if (hs.x0 > sp.x0 + sp.width || sp.x0 > hs.x0 + hs.width || hs.y0 > sp.y0 + sp.height || sp.y0 > hs.y0 + hs.height) continue;
                    var hm = RoadSpaces.Build(stationMap, hs);
                    // (Off the verge too, now that the countryside's grass is walked: so on the verge and the forecourt, as before.)
                    bool HWalk(int x, int y) => x >= 0 && y >= 0 && x < hm.width && y < hm.height && hm.foreign[y * hm.width + x] != TownModel.COUNTRYSIDE && hm.OnFoot(y * hm.width + x);
                    var seen = new bool[hm.width * hm.height];
                    var hq = new Queue<(int, int)>();
                    var road = hs.ToLocal(stationMap.highways[st.highway].points.OrderBy(pt => Geo.Dist(pt, st.gateAt)).Skip(12).First());
                    int rx = (int)road.x, ry = (int)road.y;
                    if (HWalk(rx, ry)) { seen[ry * hm.width + rx] = true; hq.Enqueue((rx, ry)); }
                    bool into = false;
                    while (hq.Count > 0 && !into)
                    {
                        var (x, y) = hq.Dequeue();
                        var w = hs.ToWorld(new Vec2(x + 0.5, y + 0.5));
                        if (w.x > sp.x0 + 2 && w.y > sp.y0 + 2 && w.x < sp.x0 + sp.width - 2 && w.y < sp.y0 + sp.height - 2) into = true;
                        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                        {
                            int nx = x + dx, ny = y + dy;
                            if (!HWalk(nx, ny) || seen[ny * hm.width + nx]) continue;
                            seen[ny * hm.width + nx] = true;
                            hq.Enqueue((nx, ny));
                        }
                    }
                    if (!into) Fail($"{st.name}'s station: can't walk to it from {hs.name} ({hs.s0:0}-{hs.s1:0})");
                }
                Console.WriteLine($"  {st.name}'s station built in {ms:0} ms: {verge} tiles of verge; its crossing and platform walkable from them");
            }
        }

        // A ride: on at Lanternport (station 1) through an open door, aboard to Ember Crossing, off there.
        {
            var ride = new RailRide(line, tt);
            var (arrives, _) = tt.NextAt(0, 1, 0);
            long now = arrives + (long)((Timetable.DOORS_OPEN + 2) * 1000);
            var ts = tt.State(0, now);
            if (ts.standing != 1 || !ts.doorsOpen) Fail($"Sunrise isn't standing at Lanternport with its doors open {(now - arrives) / 1000.0} s after it gets in");
            var st1 = line.stations[1];
            int Segments(Func<int, bool> allowed) => ride.PlatformFence(st1, new Vec2(0, 0), now, allowed).Count;
            int shut = Segments(_ => false), opened = Segments(_ => true);
            Console.WriteLine($"  Lanternport's platform fence: {shut} pieces with the doors shut to you, {opened} open");
            if (opened != shut + Carriage.CARS * Carriage.DOORS.Length) Fail("an open train's doors don't each break its platform's edge");
            double u = Carriage.CarStart(1) + Carriage.DOORS[0];
            var (door, _) = Train.ToWorld(line, ts, u, Carriage.LEFT - 0.05);
            if (!RailRide.OnPlatformAt(st1, door)) Fail("a standing train's door isn't on its platform's edge");
            if (ride.TryBoard(door, now, _ => false)) Fail("boarded through a door that isn't open to you");
            if (!ride.TryBoard(door, now, _ => true)) Fail("couldn't board through an open door");
            var (_, f, _) = Train.CarPose(line, ts, 1);
            var inward = new Vec2(-f.y, f.x);
            for (int i = 0; i < 30; i++) { ride.Step(inward, 1 / 30.0, now, true); now += 33; }
            if (!Carriage.Inside(ride.walker.x, ride.walker.y)) Fail($"not inside after walking in ({N(ride.walker.x)},{N(ride.walker.y)})");
            // Off it goes (doors shut first), with you pushing at its side all the way.
            while (tt.State(0, now).standing >= 0) { ride.Step(null, 0.5, now, true); now += 500; }
            var (next, _) = tt.NextAt(0, 2, now);
            bool offEarly = false;
            for (; now < next; now += 500) offEarly |= ride.Step(new Vec2(f.y, -f.x), 0.5, now, true) != null;
            if (offEarly) Fail("got off between stations");
            now = next + (long)((Timetable.DOORS_OPEN + 1) * 1000);
            ts = tt.State(0, now);
            (_, f, _) = Train.CarPose(line, ts, Carriage.CarAt(ride.walker.x));
            var outward = new Vec2(f.y, -f.x);
            // Back to a door (along the train), then out.
            double toDoor = Carriage.CarStart(1) + Carriage.DOORS[0] - ride.walker.x;
            for (int i = 0; i < 60 && Math.Abs(toDoor) > 0.05; i++)
            {
                ride.Step(new Vec2(f.x * Math.Sign(toDoor) * 0.3, f.y * Math.Sign(toDoor) * 0.3), 1 / 30.0, now, false);
                toDoor = Carriage.CarStart(1) + Carriage.DOORS[0] - ride.walker.x;
                now += 33;
            }
            Vec2? off = null;
            for (int i = 0; i < 60 && off == null; i++) { off = ride.Step(outward, 1 / 30.0, now, false); now += 33; }
            if (off != null) Fail("got off through a door that isn't open to you");
            for (int i = 0; i < 60 && off == null; i++) { off = ride.Step(outward, 1 / 30.0, now, true); now += 33; }
            if (off == null) Fail($"couldn't get off at Ember Crossing ({N(ride.walker.x)},{N(ride.walker.y)})");
            else if (!RailRide.OnPlatformAt(line.stations[2], off.Value)) Fail($"got off at {N(off.Value.x)},{N(off.Value.y)}: not Ember Crossing's platform");
            else Console.WriteLine($"  rode Sunrise from Lanternport to Ember Crossing, off at {N(off.Value.x)},{N(off.Value.y)}");
            if (RailRide.ParseTag("train:1:9.12:0.75") is not (1, var tagged) || Math.Abs(tagged.x - 9.12) > 1e-9) Fail("a ride tag doesn't read back");
            // Your own line's trains are 2 and 3 in a tag (RailRide.Global), the County Loop's 0 and 1.
            if (RailRide.ParseTag("train:3:2:1") is not (3, _) || RailRide.LineOfTrain(3) != 1 || RailRide.Of(3) != 1 || RailRide.Global(1, 0) != 2) Fail("your own line's trains aren't 2 and 3 in a ride tag");
            if (RailRide.ParseTag("train:4:2:1") != null) Fail("a ride tag for a train there isn't reads");
        }

        // Your own line (the Home Line): laid out from your towns, wholly on the private side, a station for each and one at
        // the junction; and timed with the County Loop so the change there is straight across, each way.
        {
            var rng = new Rng("rail:home");
            int built = 0;
            int variants = int.TryParse(Environment.GetEnvironmentVariable("RAIL_HOMES"), out var hv) ? hv : 8;
            for (int v = 0; v < variants; v++)
            {
                var list = new List<PlacedTown>(towns);
                int mineCount = 1 + v % 3;
                for (int i = 0; i < mineCount; i++)
                    list.Add(new PlacedTown { place = CountyMap.MineSlot((i + v) % 3), name = "Mine " + i, key = "seed=home" + v + "x" + i, width = 16 * rng.Int(3, 16), height = 16 * rng.Int(3, 16) });
                var hm = CountyMap.Build(list, "acct-h" + v);
                var pub = CountyRail.Build(hm);
                CountyRail.AddSpaces(hm, pub);
                var t1 = DateTime.UtcNow;
                var home = CountyRail.BuildHome(hm);
                string what = $"with {mineCount} of your own ({string.Join(", ", list.Skip(towns.Count).Select(t => $"{t.width}×{t.height}"))})";
                if (home == null) { Fail($"no Home Line {what}"); continue; }
                CountyRail.AddSpaces(hm, home);
                built++;
                var mineTowns = hm.spaces.Where(x => x.kind == SpaceKind.Town && x.isPrivate).ToList();
                Console.WriteLine($"  Home Line {what}: {N(home.length)} tiles, {home.stations.Count} stations, laid out in {(DateTime.UtcNow - t1).TotalMilliseconds:0} ms");
                foreach (var town in mineTowns)
                    if (!home.stations.Any(st => st.townKey == town.townKey)) Fail($"{town.name} has no station on the Home Line {what}");
                var hj = home.stations.FirstOrDefault(st => st.junction);
                if (hj == null) { Fail($"the Home Line has no junction station {what}"); continue; }
                if (home.stations[0] != hj) Fail("the Home Line doesn't start at the junction");
                foreach (var p in home.points)
                    if (!CountyMap.IsPrivateGround(p)) { Fail($"the Home Line leaves the private side at {N(p.x)},{N(p.y)} {what}"); break; }
                double near = double.PositiveInfinity;
                foreach (var p in home.points) foreach (var t in mineTowns) near = Math.Min(near, CountyMap.DistanceTo(t, p));
                if (near < CountyRail.CLEAR_TOWN - 5) Fail($"the Home Line comes within {N(near)} of a town of yours {what}");
                double tight = home.bend.Max();
                if (1 / tight < 4)
                {
                    Fail($"the Home Line bends at radius {N(1 / tight)} {what}");
                    for (int i = 0; i < home.bend.Count; i++)
                        if (home.bend[i] > 0.25) Console.WriteLine($"    tight: radius {N(1 / home.bend[i])} at {N(home.points[i].x)},{N(home.points[i].y)}");
                }
                foreach (var st in home.stations) Console.WriteLine($"    station {st.name}: by its {st.gate} gate, platform at {N(st.at.x)},{N(st.at.y)}");
                if (v == 0 && Environment.GetEnvironmentVariable("RAIL_HOME_DUMP") is string hd)
                {
                    var b = hd.Split(',').Select(double.Parse).ToArray();
                    foreach (var hw in hm.highways)
                        foreach (var q in hw.points)
                            if (q.x >= b[0] - 30 && q.y >= b[1] - 30 && q.x <= b[2] + 30 && q.y <= b[3] + 30) { Console.WriteLine($"  hw {hw.name} private {hw.isPrivate} passes {N(q.x)},{N(q.y)}"); break; }
                    foreach (var br in home.bridges) Console.WriteLine($"  hbridge over {hm.highways[br.highway].name} at {N(br.at.x)},{N(br.at.y)}");
                    Console.WriteLine($"  junction box {hm.junction.x0},{hm.junction.y0} {hm.junction.width}x{hm.junction.height}");
                    for (int i = 0; i < home.points.Count; i += 2)
                    {
                        var p = home.points[i];
                        if (p.x >= b[0] && p.y >= b[1] && p.x <= b[2] && p.y <= b[3]) Console.WriteLine($"  hpt {N(home.at[i])}: {N(p.x)},{N(p.y)} bend {home.bend[i]:0.000}");
                    }
                }
                foreach (var st in home.stations)
                    for (double a = -RailLine.PLATFORM / 2; a <= RailLine.PLATFORM / 2; a += 1)
                        if (home.BendAt(st.s + a) > 1e-3 || home.Height(st.s + a) > 1e-6) { Fail($"{st.name}'s Home Line platform isn't straight and level {what}"); break; }
                // Its stations' ground clear of every other space's.
                foreach (var st in home.stations)
                    foreach (var o in hm.spaces)
                    {
                        if (o.kind == SpaceKind.Highway || o.id == st.space) continue;
                        if (o.x0 < st.x0 + st.width && st.x0 < o.x0 + o.width && o.y0 < st.y0 + st.height && st.y0 < o.y0 + o.height) Fail($"the Home Line's {st.name} station overlaps {o.name} {what}");
                    }
                var pj = pub.stations.First(st => st.junction);
                double walk = Geo.Dist(RailRide.OnPlatform(pj), RailRide.OnPlatform(hj));
                if (v == 0) Console.WriteLine($"  the change at the junction: {N(walk)} tiles platform to platform");
                if (walk > 160) Fail($"{N(walk)} tiles from one junction platform to the other {what}");
                // The change: whenever either line's train stands at the junction, one of the other's stands there with it
                // for long enough to walk across.
                var ptt = new Timetable(pub);
                var htt = new Timetable(home, Timetable.HOME_NAMES);
                Timetable.Meet(ptt, htt);
                double walkTime = walk / 3.4; // (a player's walking pace, tiles/s)
                for (int k = 0; k < Timetable.TRAINS; k++)
                {
                    if (Math.Abs(htt.lap[k] % ptt.lap[k]) > 1e-6 && Math.Abs(htt.lap[k] % ptt.lap[k] - ptt.lap[k]) > 1e-6) Fail($"{htt.Name(k)}'s lap ({N(htt.lap[k])} s) isn't a whole number of {ptt.Name(k)}'s ({N(ptt.lap[k])})");
                    long t0b = 1_764_000_000_000;
                    for (long ms = 0; ms < htt.lap[k] * 1000; ms += 250)
                    {
                        var hs = htt.State(k, t0b + ms);
                        if (hs.standing != hj.id || !hs.doorsOpen) continue;
                        // Doors open at the junction: the County Loop's train with its doors open too, and for long enough to get across.
                        var ps = ptt.State(k, t0b + ms);
                        if (ps.standing != pj.id) { Fail($"{htt.Name(k)} stands at the junction with no {ptt.Name(k)} there {what}"); break; }
                        ms += (long)(hs.untilDoors * 1000);
                    }
                    var pIn = ptt.State(k, t0b);
                    double together = Math.Min(htt.DwellAt(k, hj.id), ptt.DwellAt(k, pj.id)) - Timetable.DOORS_OPEN - Timetable.DOORS_SHUT_BEFORE;
                    if (v == 0) Console.WriteLine($"  {ptt.Name(k)} and {htt.Name(k)}: in together, {N(together)} s with both doors open to walk {N(walk)} tiles (~{N(walkTime)} s); {htt.Name(k)}'s lap {N(htt.lap[k])} s");
                    if (together < walkTime + 10) Fail($"{N(together)} s at the junction for a {N(walkTime)} s walk {what}");
                }
            }
            if (built == 0) Fail("no Home Line laid out");
        }

                // The gates the stations are by, as every town's life has them (RailCommute, by seed), are the line's.
        foreach (var st in line.stations.Where(x => x.townKey != null))
        {
            string seed = Program.ParseKey(st.townKey).seed;
            if (RailCommute.SideOf(seed) != (int)st.gate) Fail($"RailCommute has {st.name}'s station by side {RailCommute.SideOf(seed)}; it's by its {st.gate} gate ({(int)st.gate}): update RailCommute.STATION_SIDES");
        }
        foreach (var seed in RailCommute.STATION_SIDES.Keys)
            if (!line.stations.Any(st => st.townKey != null && Program.ParseKey(st.townKey).seed == seed)) Fail($"RailCommute has a station for {seed}, which the line doesn't");

        // The boards: every station's says both trains, soonest first, never further off than a lap; every carriage's
        // lists every stop once, in the order the train calls, the next one first and as long off as the train says.
        {
            long boardsFrom = 1_800_000_000_000;
            int boardBad = 0;
            for (int i = 0; i < 600 && boardBad < 5; i++)
            {
                long now = boardsFrom + i * 997;
                foreach (var st in line.stations)
                {
                    var d = RailBoards.Departures(line, tt, st.id, now);
                    if (d.Count != Timetable.TRAINS || d.Any(r => r.seconds < 0 || r.seconds > tt.lap.Max() + 1) || d.Zip(d.Skip(1), (a, b) => a.seconds <= b.seconds).Any(ok => !ok))
                    { boardBad++; Fail($"{st.name}'s board at {now}: {string.Join(" | ", d.Select(r => $"{r.name} {r.detail} {r.when}"))}"); }
                }
                for (int k = 0; k < Timetable.TRAINS; k++)
                {
                    var ts = tt.State(k, now);
                    var a = RailBoards.StopsAhead(line, tt, k, now);
                    bool order = a.Zip(a.Skip(1), (x, y) => x.seconds <= y.seconds).All(ok => ok);
                    string first = ts.standing >= 0 ? line.stations[ts.standing].name : line.stations[ts.next].name;
                    // Its next stop's doors open DOORS_OPEN after it stops there: toNext's the run to it.
                    bool soon = ts.standing >= 0 || Math.Abs(a[0].seconds - (ts.toNext + Timetable.DOORS_OPEN)) < 1.5;
                    if (a.Count != line.stations.Count || a.Select(r => r.name).Distinct().Count() != a.Count || !order || a[0].name != first || !soon)
                    { boardBad++; Fail($"the {Timetable.NAMES[k]}'s board at {now} (next {first} in {ts.toNext:0.0} s): {string.Join(" | ", a.Select(r => $"{r.name} {r.when}"))}"); }
                }
            }
            var sample = RailBoards.Departures(line, tt, 0, boardsFrom);
            Console.WriteLine($"  boards: {line.stations[0].name}: {string.Join(" · ", sample.Select(r => $"{r.name} {r.detail} {r.when}"))}");
            Console.WriteLine($"          the {Timetable.NAMES[0]}: {string.Join(" · ", RailBoards.StopsAhead(line, tt, 0, boardsFrom).Select(r => $"{r.name} {r.when}"))}");
        }

        // Commuters by train (Rail.RailCommuters): a share of each public town's employed residents work in another public
        // town and go by train, on foot out through the station's gate (never by car) and in through the other town's.
        // Each town's life makes exactly its tickets, so the two ends agree with nothing passed between them.
        if (Environment.GetEnvironmentVariable("RAIL_LIFE") != "0")
        {
            foreach (var st in line.stations.Where(x => !x.junction))
            {
                var (seed, settings) = Program.ParseKey(st.townKey);
                var model = Porchlight.Gen.Generator.Generate(seed, settings);
                var layout = Porchlight.Explore.Layout.Build(model);
                var zoning = Porchlight.Explore.Zoning.Plan(model, layout);
                var life = new Porchlight.Life.TownLife(model, layout, zoning);
                var outs = life.people.Where(p => p.byTrain && p.kind == Porchlight.Life.PersonKind.Worker).ToList();
                var ins = life.people.Where(p => p.byTrain && p.kind == Porchlight.Life.PersonKind.CommuterIn).ToList();
                int employed = life.people.Count(p => p.kind == Porchlight.Life.PersonKind.Worker && !p.home.border);
                int want = (int)Math.Round(RailCommuters.SHARE * employed);
                var table = RailCommuters.County;
                Console.WriteLine($"  {st.name}: {outs.Count} of its {employed} employed go by train to work in another town (about {want}: {RailCommuters.SHARE:P0}), {ins.Count} come in by train; {model.width * model.height * RailCommuters.EMPLOYED_PER_TILE:0} employed by its box");
                if (!RailCommuters.PUBLIC.TryGetValue(seed, out int fixedCount) || fixedCount != want) Fail($"RailCommuters.PUBLIC[\"{seed}\"] should be {want} ({RailCommuters.SHARE:P0} of {employed} employed)");
                if (ins.Count != outs.Count) Fail($"{st.name}: {ins.Count} come in by train, but {outs.Count} go out");
                if (outs.Count != table.From(seed).Count) Fail($"{st.name}: {outs.Count} go by train, its tickets say {table.From(seed).Count}");
                if (ins.Count != table.To(seed).Count) Fail($"{st.name}: {ins.Count} come in by train, the tickets say {table.To(seed).Count}");
                if (outs.Any(p => p.hasCar || p.car >= 0) || ins.Any(p => p.hasCar || p.car >= 0)) Fail($"{st.name}: someone going by train has a car");
                int gate = outs.Count > 0 ? outs[0].work.id : -1;
                if (outs.Any(p => !p.work.border || p.work.id != gate) || ins.Any(p => !p.home.border || p.home.id != gate)) Fail($"{st.name}: not everyone going by train goes through the station's gate");
                if (outs.Concat(ins).Any(p => !RailCommuters.PUBLIC.ContainsKey(p.railTown) || p.railTown == seed)) Fail($"{st.name}: a commuter by train from or to a town that isn't another public one");
                if (st.town != Place.Porchlight) continue;
                // Porchlight through a working morning: out on foot, and nobody given a car.
                var plain = new Porchlight.Life.TownLife(model, layout, zoning, new Porchlight.Life.LifeOptions { stationSide = -1 });
                if (life.people.Count != plain.people.Count + ins.Count) Fail("a town with a station has other people than its own and those coming in by train");
                long morning = TrafficDay.Morning;
                life.Start(morning);
                life.RunUntil(morning + 4 * Porchlight.Life.TownClock.HOUR);
                int gone = outs.Count(p => p.at.border && p.at.id == gate && p.where == Porchlight.Life.Where.OffMap);
                int arrived = ins.Count(p => !p.at.border);
                int drove = outs.Concat(ins).Count(p => p.car >= 0);
                Console.WriteLine($"  by mid-morning in Porchlight: {gone} of {outs.Count} gone by train, {arrived} of {ins.Count} come in by it, {drove} given a car");
                if (RailCommuters.Works(Porchlight.Life.TownClock.DayOf(morning)))
                {
                    if (gone < outs.Count * 2 / 3) Fail($"only {gone} of {outs.Count} going by train have left by mid-morning");
                    if (arrived < ins.Count * 2 / 3) Fail($"only {arrived} of {ins.Count} coming by train are in by mid-morning");
                }
                if (drove > 0) Fail($"{drove} going by train were given a car");
            }

            // On the trains: every ride's on its own line, between two of its towns, never across public and private.
            var publicSeeds = new HashSet<string>(RailCommuters.PUBLIC.Keys);
            void Rides(string what, RailLine rl, Timetable rt, RailCommuters table, bool isPublic, int expectAtLeast)
            {
                var riders = new RailRiders(rl, rt, table);
                long day = Porchlight.Life.TownClock.DayOf(TrafficDay.Morning);
                while (!RailCommuters.Works(day)) day++;
                var rides = riders.Day(day);
                var ids = new HashSet<int>(rl.stations.Where(x => !x.junction).Select(x => x.id));
                int seated = rides.Count(r => r.seat >= 0), most = 0;
                for (int k = 0; k < Timetable.TRAINS; k++)
                    foreach (var r in rides.Where(r => r.train == k)) most = Math.Max(most, rides.Count(x => x.train == k && x.board <= r.board && x.alight > r.board));
                Console.WriteLine($"  riders on the {what}: {table.all.Count} commuters, {rides.Count} rides a working day ({seated} seated), at most {most} aboard a train at once");
                if (rides.Count < expectAtLeast) Fail($"the {what} has {rides.Count} rides a working day");
                foreach (var r in rides)
                {
                    bool own = ids.Contains(r.from) && ids.Contains(r.to) && r.from != r.to;
                    bool side = publicSeeds.Contains(r.ticket.home) == isPublic && publicSeeds.Contains(r.ticket.work) == isPublic;
                    bool ends = riders.stationOf[r.evening ? r.ticket.work : r.ticket.home] == r.from && riders.stationOf[r.evening ? r.ticket.home : r.ticket.work] == r.to;
                    bool timed = r.reach <= r.board && r.board < r.alight && rt.State(r.train, r.board).standing == r.from && rt.State(r.train, r.alight).standing == r.to;
                    long gateBy = Porchlight.Life.TownClock.At(day, (r.evening ? RailCommuters.Times(r.ticket, day).backAt : RailCommuters.Times(r.ticket, day).outAt + RailCommuters.JOURNEY)) - RailCommuters.PLATFORM_WALK;
                    if (!own || !side || !ends || !timed) { Fail($"a ride on the {what} ({r.ticket.Key} to {r.ticket.work}, {(r.evening ? "evening" : "morning")}: stations {r.from} to {r.to}, own {own}, side {side}, ends {ends}, timed {timed})"); break; }
                    if (isPublic && r.alight > gateBy) { Fail($"{r.ticket.Key} gets off at {Porchlight.Life.TownClock.FormatSeconds(r.alight)}, after their town expects them at {Porchlight.Life.TownClock.FormatSeconds(gateBy)}"); break; }
                }
                // Nobody sits on anybody.
                var sat = rides.Where(r => r.seat >= 0).ToList();
                if (sat.Any(a => sat.Any(b => b != a && b.train == a.train && b.seat == a.seat && b.board < a.alight && a.board < b.alight))) Fail($"two riders in one seat at once on the {what}");
            }
            Rides("County Loop", line, tt, RailCommuters.County, true, 100);
            var hrng = new Rng("rail:riders");
            foreach (int mineCount in new[] { 1, 2, 3 })
            {
                var list = new List<PlacedTown>(towns);
                for (int i = 0; i < mineCount; i++)
                    list.Add(new PlacedTown { place = CountyMap.MineSlot(i), name = "Mine " + i, key = "seed=riders" + mineCount + "x" + i, width = 16 * hrng.Int(6, 14), height = 16 * hrng.Int(6, 14) });
                var hm = CountyMap.Build(list, "acct-r" + mineCount);
                var pub = CountyRail.Build(hm);
                CountyRail.AddSpaces(hm, pub);
                var home = CountyRail.BuildHome(hm);
                if (home == null) { Fail($"no Home Line with {mineCount} of your own"); continue; }
                var htt = new Timetable(home);
                Timetable.Meet(new Timetable(pub), htt);
                var counts = hm.spaces.Where(x => x.kind == SpaceKind.Town && x.isPrivate).Select(x => (Program.ParseKey(x.townKey).seed, RailCommuters.Estimate(x.width, x.height)));
                var table = RailCommuters.Of(counts);
                if (mineCount == 1 && table.all.Count != 0) Fail("one town of your own has commuters by train");
                Rides($"Home Line with {mineCount} of your own", home, htt, table, false, mineCount == 1 ? 0 : 10);
            }
        }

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

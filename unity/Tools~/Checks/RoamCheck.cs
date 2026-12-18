// On foot round the stations (beta, issue #40: "there are spots between the
// train station and the countryside that I hit invisible walls"). From every
// station of both lines, starting at the foot of its crossing, a walker walks
// as the game walks you (Player.Update, each space's own walk mask, the
// platform's fences, and off the map the county's open country: CountyWalk),
// handed from space to space as CountyDrive hands you (CountyMap.SpaceAt):
//   - along the railway both ways from the platform's ends, on the line itself;
//   - out past the far track into the fields, straight and on the slant;
//   - out past the platform's far end;
//   - over the highway beside it and on into the fields past its verge.
// Each walk goes until the ground stops being level (a hill), a town's edge,
// or as far as it's asked. Nothing on the way may stop it: only a hill, or a
// station's tracks where a train stands. Then the same walks with the old
// rules (the countryside closed, each space's map its end), to show they
// were walls.
//
//   dotnet run --project "unity/Tools~/Checks" -- roam

using System;
using System.Collections.Generic;
using System.Linq;
using Porchlight.Core;
using Porchlight.County;
using Porchlight.Explore;
using Porchlight.Gen;
using Porchlight.Model;
using Porchlight.Rail;

static class RoamCheck
{
    /// <summary>How far along the line each way a walk goes (tiles), short of the next station.</summary>
    const double RAIL_WALK = 200;
    /// <summary>How far out into the fields a walk goes at most (tiles).</summary>
    const double FIELD_WALK = 70;
    const double DT = 1.0 / 30;

    sealed class Ground
    {
        public TownModel model;
        public byte[] open;
    }

    static string N(double v) => Numbers.ToFixed(v, 1);
    static string P(Vec2 v) => $"{N(v.x)},{N(v.y)}";

    public static int Run()
    {
        int failed = 0;
        void Fail(string what) { Console.WriteLine("FAIL " + what); failed++; }

        // The public towns and one of your own, so there's a Home Line too, laid out as CountyDrive lays them.
        var towns = CountyCheck.PublicTowns();
        towns.Add(new PlacedTown { place = CountyMap.MineSlot(1), name = "Mine 2", key = "seed=bbbbbbbbbbbb", width = 128, height = 128 });
        var map = CountyMap.Build(towns, "acct");
        CountyRail.AddSpaces(map, CountyRail.Build(map));
        CountyRail.AddSpaces(map, CountyRail.BuildHome(map));
        var terrain = CountyTerrain.Build(map);
        var rides = new Dictionary<RailLine, RailRide>();
        foreach (var l in map.Rails) rides[l] = new RailRide(l, new Timetable(l));

        var grounds = new Dictionary<(int, bool), Ground>();
        Ground GroundOf(Space s, bool legacy)
        {
            if (grounds.TryGetValue((s.id, legacy), out var g)) return g;
            TownModel model;
            if (s.kind == SpaceKind.Town)
            {
                var (seed, p) = Program.ParseKey(s.townKey);
                model = Generator.Generate(seed, p);
            }
            else model = RoadSpaces.Build(map, s);
            var layout = Layout.Build(model);
            var open = Player.WalkMask(model, layout, (x, y) => !terrain.Level(s.x0 + x, s.y0 + y));
            // The old rule: a road space's countryside closed to walkers, as its station's tracks.
            if (legacy && model.foreign != null)
                for (int i = 0; i < open.Length; i++) if (model.foreign[i] >= TownModel.COUNTRYSIDE) open[i] = 0;
            return grounds[(s.id, legacy)] = new Ground { model = model, open = open };
        }

        // Every station's platform, to keep the walks' ends off their tracks.
        var stations = new List<(RailLine line, RailStation st, Space sp)>();
        foreach (var l in map.Rails)
            foreach (var st in l.stations) stations.Add((l, st, map.spaces[st.space]));

        bool Flat(Vec2 q)
        {
            if (!terrain.Level(q.x, q.y)) return false;
            int tx = (int)Math.Floor(q.x), ty = (int)Math.Floor(q.y);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (!terrain.Level(tx + dx + 0.5, ty + dy + 0.5)) return false;
            return true;
        }
        bool InTown(Vec2 q, double margin) => map.spaces.Any(s => (s.kind == SpaceKind.Town || s.kind == SpaceKind.Junction || s.kind == SpaceKind.Vacant) && q.x > s.x0 - margin && q.y > s.y0 - margin && q.x < s.x0 + s.width + margin && q.y < s.y0 + s.height + margin);
        bool Trackside(Vec2 q, double margin)
        {
            foreach (var (_, st, _) in stations)
                for (double a = 0; a < Math.PI * 2; a += Math.PI / 4)
                    if (RoadSpaces.BesidePlatform(st, new Vec2(q.x + Math.Cos(a) * margin, q.y + Math.Sin(a) * margin)) || RoadSpaces.BesidePlatform(st, q)) return true;
            return false;
        }
        // Out from `from` along `dir` while the ground's level, clear of the towns and the stations' tracks: where to walk to, and why it ends there.
        (Vec2 to, string why) Ray(Vec2 from, Vec2 dir, double most)
        {
            var u = Geo.Scale(dir, 1 / Math.Max(1e-9, Numbers.Hypot(dir.x, dir.y)));
            double got = 0;
            string why = $"{N(most)} tiles out";
            for (double r = 0.25; r <= most; r += 0.25)
            {
                var q = Geo.Add(from, Geo.Scale(u, r));
                if (!Flat(q)) { why = "a hill"; break; }
                if (InTown(q, 3)) { why = "a town's edge"; break; }
                if (Trackside(q, 1)) { why = "a station's tracks"; break; }
                got = r;
            }
            return (Geo.Add(from, Geo.Scale(u, Math.Max(0, got - 1))), why);
        }

        // One walk through world waypoints from a station's crossing foot: null if it got there, else where it was stopped and by what.
        int spacesSeen = 0;
        double offMap = 0;
        string Walk(Space start, Vec2 from, List<Vec2> way, bool legacy, out double walked)
        {
            walked = 0;
            spacesSeen = 1;
            offMap = 0;
            var active = start;
            var g = GroundOf(active, legacy);
            var l0 = active.ToLocal(from);
            var p = new Player("roam", l0.x, l0.y);
            bool Beyond(double x, double y) =>
                !legacy && CountyWalk.Open(map, terrain, active, active.ToWorld(new Vec2(x, y)), (s, local) => CountyWalk.MaskSays(GroundOf(s, false).open, s.width, s.height, local));
            Porchlight.Explore.Barrier Fence(Space s)
            {
                var st = map.StationOf(s);
                return st == null ? null : rides[map.LineOf(s)].PlatformFence(st, new Vec2(s.x0, s.y0), 0, k => false);
            }
            p.barrier = Fence(active);
            foreach (var target in way)
            {
                double best = double.PositiveInfinity;
                int still = 0;
                for (int step = 0; ; step++)
                {
                    var at = active.ToWorld(new Vec2(p.x, p.y));
                    double d = Geo.Dist(at, target);
                    if (d < 0.35) break;
                    if (d < best - 0.02) { best = d; still = 0; }
                    else if (++still > 45 || step > 20000)
                    {
                        // Stopped: what's in the way, a step on.
                        var u = Geo.Scale(Geo.Sub(target, at), 1 / d);
                        var next = Geo.Add(at, Geo.Scale(u, 0.35));
                        var nl = active.ToLocal(next);
                        string what;
                        int tx = (int)Math.Floor(nl.x), ty = (int)Math.Floor(nl.y);
                        if (tx >= 0 && ty >= 0 && tx < g.model.width && ty < g.model.height)
                        {
                            int i = ty * g.model.width + tx;
                            what = $"its tile there is {(g.open[i] != 0 ? "open" : "closed")} (foreign {(g.model.foreign == null ? 0 : g.model.foreign[i])}, ground {N(terrain.Height(next.x, next.y))} high)";
                        }
                        else what = $"off its map: {(legacy ? "where only a plane goes" : CountyWalk.Open(map, terrain, active, next, (s, local) => CountyWalk.MaskSays(GroundOf(s, false).open, s.width, s.height, local)) ? "open" : "closed")}, in {string.Join(", ", map.spaces.Where(s => s.Contains(next.x, next.y)).Select(s => s.name ?? s.kind.ToString()).DefaultIfEmpty("no space"))}, ground {N(terrain.Height(next.x, next.y))} high";
                        if (p.barrier != null && p.barrier.Blocks(p.x, p.y, nl.x, nl.y, Player.PLAYER_RADIUS)) what += "; a platform fence";
                        return $"stopped at {P(at)} in {active.name ?? active.kind.ToString()} on the way to {P(target)}, {N(d)} short: {what}";
                    }
                    var push = Geo.Scale(Geo.Sub(target, at), 1 / d);
                    double px = p.x, py = p.y;
                    p.Update(push, DT, g.model, g.open, null, null, legacy ? null : (Func<double, double, bool>)Beyond);
                    walked += Numbers.Hypot(p.x - px, p.y - py);
                    if (p.x < 0 || p.y < 0 || p.x > g.model.width || p.y > g.model.height) offMap += Numbers.Hypot(p.x - px, p.y - py);
                    // Into the next space as CountyDrive hands you over (everything's built here).
                    var w = active.ToWorld(new Vec2(p.x, p.y));
                    var into = map.SpaceAt(w, active);
                    if (into != null && into != active)
                    {
                        active = into;
                        spacesSeen++;
                        g = GroundOf(active, legacy);
                        var l = active.ToLocal(w);
                        p.x = l.x;
                        p.y = l.y;
                        p.barrier = Fence(active);
                        if (!Player.Standable(p.x, p.y, g.open, g.model, null, null, legacy ? null : (Func<double, double, bool>)Beyond))
                            return $"handed over into {active.name ?? active.kind.ToString()} at {P(w)} onto ground it won't let you stand on";
                    }
                }
            }
            return null;
        }

        int walks = 0, legacyStopped = 0;
        string legacyFirst = null;
        double total = 0;
        foreach (var (line, st, sp) in stations)
        {
            double h = RailLine.PLATFORM / 2;
            int town = RailRide.TownEnd(st), away = -town;
            Vec2 By(double t, double l) => RailRide.By(st, t, l);
            var foot = RailRide.CrossingFoot(st);
            var outward = Geo.Sub(By(0, -1), By(0, 0));
            var routes = new List<(string name, List<Vec2> way, string why)>();

            // Along the line from each end of the platform (round its end on the forecourt's side, then onto the line).
            foreach (int dir in new[] { away, town })
            {
                var way = new List<Vec2> { By(dir * (h + 4), 6), By(dir * (h + 4), 0) };
                string why = $"{N(RAIL_WALK)} tiles along";
                for (double k = 4; k <= RAIL_WALK; k += 2)
                {
                    var q = line.PointAt(st.s + dir * (h + 4 + k));
                    if (stations.Any(o => o.st != st && Geo.Dist(o.st.at, q) < 40)) { why = "the next station"; break; }
                    if (InTown(q, 2)) { why = "a town's edge"; break; }
                    way.Add(q);
                }
                routes.Add(($"along the line {(dir == town ? "towards the town" : "away from the town")}", way, why));
            }
            // Past the far track (round the platform's far end), then out into the fields: straight, and on the slant both ways.
            var farSide = By(away * (h + 4), -8);
            foreach (var (label, turn) in new[] { ("straight", 0.0), ("on the slant towards the town", 0.7 * town), ("on the slant away", 0.7 * away) })
            {
                var dir = Geo.Add(outward, Geo.Scale(st.along, turn));
                var (to, why) = Ray(farSide, dir, FIELD_WALK);
                routes.Add(($"out past the far track {label}", new List<Vec2> { By(away * (h + 4), 6), By(away * (h + 4), 0), farSide, to }, why));
            }
            // Out past the platform's far end, along the straight and on.
            {
                var end = By(away * (h + 4), 0);
                var (to, why) = Ray(end, Geo.Scale(st.along, away), FIELD_WALK);
                routes.Add(("out past the platform's end", new List<Vec2> { By(away * (h + 4), 6), end, to }, why));
            }
            // Over the highway beside it and on into the fields on its far side.
            {
                var (to, why) = Ray(foot, st.toRoad, FIELD_WALK);
                routes.Add(("over the highway and on", new List<Vec2> { to }, why));
            }

            Console.WriteLine($"{sp.name} ({line.name}):");
            foreach (var (name, way, why) in routes)
            {
                walks++;
                string error = Walk(sp, foot, way, false, out double walked);
                total += walked;
                if (error != null) Fail($"{sp.name}, {name}: {error}");
                else Console.WriteLine($"  ok {name}: {N(walked)} tiles ({N(offMap)} off the map of the space you're in, {spacesSeen - 1} hand-overs), to {why}");
                if (Walk(sp, foot, way, true, out _) is string old)
                {
                    legacyStopped++;
                    legacyFirst ??= $"{sp.name}, {name}: {old}";
                }
            }
            // The platform's still reached over its crossing; the tracks beside it stay shut (a train stands there), from the
            // line past the platform's end and from the fields past the far track: no coming at a standing train from them.
            double ct = town * (h - RailRide.CROSSING / 2);
            if (Walk(sp, foot, new List<Vec2> { By(ct, 1), By(ct, 0.4), RailRide.OnPlatform(st) }, false, out _) is string e2) Fail($"{sp.name}: can't walk onto the platform: {e2}");
            foreach (int side in new[] { -1, 1 })
            {
                var g = GroundOf(sp, false);
                var l = sp.ToLocal(By(0, side * (RailLine.TRACK + 0.9)));
                if (Player.Standable(l.x, l.y, g.open, g.model)) Fail($"{sp.name}: you can stand on the track ({side}) beside the platform, where a train stands");
                foreach (int end in new[] { away, town })
                {
                    // Round to that end of the platform on that side, onto the track past it (that far, nothing in the way)...
                    var way = side < 0
                        ? new List<Vec2> { By(away * (h + 4), 6), By(away * (h + 4), 0), farSide, By(end * (h + 4), -8) }
                        : new List<Vec2> { By(end * (h + 4), 6) };
                    way.Add(By(end * (h + 4), side * RailLine.TRACK));
                    string ends = end == town ? "town" : "far";
                    if (Walk(sp, foot, way, false, out _) is string e3) { Fail($"{sp.name}: can't get onto the track ({side}) past the platform's {ends} end: {e3}"); continue; }
                    // ...then along it to beside the platform: stopped.
                    way.Add(By(0, side * RailLine.TRACK));
                    if (Walk(sp, foot, way, false, out _) == null)
                        Fail($"{sp.name}: you can walk along the track ({side}) from past the platform's {ends} end to beside it, where a train stands");
                }
            }
        }
        Console.WriteLine($"{walks} walks from {stations.Count} stations, {N(total)} tiles on foot; {(failed == 0 ? "nothing in the way" : $"{failed} stopped")}");
        Console.WriteLine($"with the old rules (a road space's countryside closed, each space's map its end): {legacyStopped} of {walks} stopped{(legacyFirst != null ? $", the first {legacyFirst}" : "")}");
        if (legacyStopped == 0) Fail("the old rules stopped none of these walks: they don't test the walls");
        return failed == 0 ? 0 : 1;
    }
}

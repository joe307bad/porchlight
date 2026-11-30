// An editor's drawn streets and the land round them (Gen/Banks.cs, Gen/Streets.cs; docs/street-editor.md §15), every
// stage checked:
//
//   dotnet run -c Release --project "unity/Tools~/Checks" -- drawnroads [server/towns] [generated count]
//
// In each starter town (and some random ones with lakes), streets are drawn from junction to junction where they
// clip a lake's edge (straight and curved, as Manage's handle bends them) and where they cross one, and a town that
// was drawn on in Manage (a pond beside the road) is grown as it was committed. Each must have:
// - no lake within its sidewalks and shore, except under its bridge where its middle crosses CROSSING or more;
// - no puddle beside it (a piece of lake under MIN_POND);
// - each end met by another street, unless no street's within DRAWN_JOIN;
// - no two cul-de-sacs' bulbs overlapping, anywhere in the town.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Core;
using Porchlight.Gen;
using Porchlight.Life;
using Porchlight.Model;

static class DrawnRoadsCheck
{
    /// <summary>A town drawn on in Manage: a curved street past a pond, which left a puddle and a stub of bridge against it.</summary>
    const string POND_KEY = "seed=g3gyzs&width=256&height=256&waterFraction=0.1&townRadius=0.5&roadDensity=1&buildingDensity=1&rev=1";
    static readonly double[][][] POND_STREETS =
    {
        new[] { new[] { 150.5, 93.5 }, new[] { 152.56, 92.57 }, new[] { 154.6, 91.68 }, new[] { 156.62, 90.85 }, new[] { 158.62, 90.07 }, new[] { 160.6, 89.34 }, new[] { 162.57, 88.66 }, new[] { 164.52, 88.03 }, new[] { 166.45, 87.46 }, new[] { 168.36, 86.93 }, new[] { 170.26, 86.46 }, new[] { 172.13, 86.03 }, new[] { 173.99, 85.66 }, new[] { 175.83, 85.34 }, new[] { 177.66, 85.07 }, new[] { 179.46, 84.86 }, new[] { 181.25, 84.69 }, new[] { 183.02, 84.58 }, new[] { 184.77, 84.51 }, new[] { 186.5, 84.5 } },
        new[] { new[] { 150.5, 93.5 }, new[] { 149.45, 95.39 }, new[] { 148.68, 97.32 }, new[] { 148.2, 99.3 }, new[] { 148.01, 101.32 }, new[] { 148.11, 103.39 }, new[] { 148.5, 105.5 } },
        new[] { new[] { 169.5, 86.65 }, new[] { 168.42, 88.75 }, new[] { 167.08, 90.04 }, new[] { 165.48, 90.52 }, new[] { 163.62, 90.18 }, new[] { 161.5, 89.03 } },
    };

    /// <summary>Manage's curve (skeleton.ts roadCurve): a quadratic from a to b through `handle` at its middle.</summary>
    public static List<Vec2> Curve(Vec2 a, Vec2 b, Vec2? handle)
    {
        if (handle == null) return new List<Vec2> { a, b };
        var h = handle.Value;
        var c = new Vec2(2 * h.x - (a.x + b.x) / 2, 2 * h.y - (a.y + b.y) / 2);
        int n = Math.Max(4, Math.Min(24, (int)Math.Round((Geo.Dist(a, h) + Geo.Dist(h, b)) / 2)));
        var o = new List<Vec2>();
        for (int i = 0; i <= n; i++)
        {
            double t = i / (double)n, u = 1 - t;
            o.Add(new Vec2(u * u * a.x + 2 * u * t * c.x + t * t * b.x, u * u * a.y + 2 * u * t * c.y + t * t * b.y));
        }
        return o;
    }

    static bool InLake(TownModel m, byte[] river, int x, int y) =>
        Grid.InBounds(x, y, m.width, m.height) && m.heightmap[Grid.Index(x, y, m.width)] < m.waterLevel && river[Grid.Index(x, y, m.width)] == 0;

    /// <summary>The longest run of a line's middle over lake (tiles), walked a quarter tile at a time, and whether its sidewalks reach any.</summary>
    static (double run, bool touches) Wet(TownModel m, byte[] river, List<Vec2> pts)
    {
        double len = Geo.PolylineLength(pts), run = 0, best = 0;
        bool touches = false;
        for (double s = 0; s <= len; s += 0.25)
        {
            var at = Geo.PolylinePointAt(pts, s);
            run = InLake(m, river, (int)Math.Floor(at.x), (int)Math.Floor(at.y)) ? run + 0.25 : 0;
            best = Math.Max(best, run);
            for (int dy = -2; dy <= 2 && !touches; dy++)
                for (int dx = -2; dx <= 2 && !touches; dx++)
                    if (InLake(m, river, (int)Math.Floor(at.x) + dx, (int)Math.Floor(at.y) + dy)) touches = true;
        }
        return (best, touches);
    }

    public static int Run(string dir, int generated)
    {
        int fails = 0;
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails++;
        }

        var towns = new List<(string name, string key)>();
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
            towns.Add((Path.GetFileNameWithoutExtension(f), JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString()));
        for (int k = 0; k < generated; k++) towns.Add(($"random-{k}", $"seed=drawn-{k}&width=160&height=160&waterFraction=0.12"));

        // The town drawn on in Manage, as committed.
        {
            var (seed, p) = TownKey.Parse(POND_KEY);
            var sk = new Skeleton();
            foreach (var s in POND_STREETS) sk.streets.Add(new SkeletonRoad { points = s.Select(q => new Vec2(q[0], q[1])).ToList() });
            p.skeleton = sk;
            var before = Generator.Generate(seed, TownKey.Parse(POND_KEY).Item2);
            fails += Look("pond town", before, seed, p, sk, Expect);
        }

        foreach (var (name, key) in towns)
        {
            var (seed, p0) = TownKey.Parse(key);
            var before = Generator.Generate(seed, p0);
            var river = Raster.RiverMask(before);
            var nodes = Enumerable.Range(0, before.roads.nodes.Count)
                .Where(n => before.roads.edges.Count(e => e.from == n || e.to == n) >= 3).Select(n => before.roads.nodes[n].at).ToList();
            // Junction pairs 8 to 24 tiles apart, a lake beside the line between them: one that clips it (straight, then
            // curved through a handle off to the side) and one that crosses it.
            (List<Vec2> line, string what)? clip = null, bent = null, cross = null;
            for (int i = 0; i < nodes.Count && (clip == null || bent == null || cross == null); i++)
                for (int j = i + 1; j < nodes.Count && (clip == null || bent == null || cross == null); j++)
                {
                    double d = Geo.Dist(nodes[i], nodes[j]);
                    if (d < 8 || d > 40) continue;
                    var straight = Curve(nodes[i], nodes[j], null);
                    // Not along a road already there (an editor's road beside another is the editor's to fix).
                    if (before.roads.edges.Any(e => Geo.DistToPolyline(Geo.Lerp(nodes[i], nodes[j], 0.5), e.points) < 3)) continue;
                    var (run, touches) = Wet(before, river, straight);
                    if (clip == null && touches && run < Banks.CROSSING) clip = (straight, "clips a lake");
                    if (cross == null && run >= Banks.CROSSING + 2) cross = (straight, "crosses a lake");
                    if (bent == null)
                    {
                        var mid = Geo.Lerp(nodes[i], nodes[j], 0.5);
                        var across = new Vec2(-(nodes[j].y - nodes[i].y) / d, (nodes[j].x - nodes[i].x) / d);
                        foreach (int side in new[] { 1, -1 })
                        {
                            var handle = Geo.Add(mid, Geo.Scale(across, side * d * 0.25));
                            if (before.roads.edges.Any(e => Geo.DistToPolyline(handle, e.points) < 3)) continue;
                            var curved = Curve(nodes[i], nodes[j], handle);
                            var (r2, t2) = Wet(before, river, curved);
                            if (t2 && r2 < Banks.CROSSING && !touches) { bent = (curved, "bends past a lake"); break; }
                        }
                    }
                }
            foreach (var c in new[] { clip, bent, cross })
            {
                if (c == null) continue;
                var (seed2, p) = TownKey.Parse(key);
                var sk = new Skeleton();
                sk.streets.Add(new SkeletonRoad { points = c.Value.line });
                p.skeleton = sk;
                fails += Look($"{name}: a street that {c.Value.what}", before, seed2, p, sk, Expect);
            }
            if (clip == null && bent == null && cross == null) Console.WriteLine($"     {name}: no lake near two junctions");
        }
        Console.WriteLine(fails == 0 ? "drawnroads: ok" : $"drawnroads: {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>The town grown with `sk` laid over it, every stage checked, held to the rules above. Returns the failures.</summary>
    internal static int Look(string what, TownModel before, string seed, GenParams p, Skeleton sk, Action<bool, string> expect)
    {
        TownModel m;
        try { m = Generator.Generate(seed, GenParams.Normalize(p), check: true); }
        catch (InvariantException e)
        {
            var l = sk.streets[0].points;
            var mm = System.Text.RegularExpressions.Regex.Match(e.Message, @"climbs a [0-9.]+ slope at ([0-9.]+),([0-9.]+)");
            if (mm.Success && Environment.GetEnvironmentVariable("WHY") != null)
            {
                var g = Generator.Generate(seed, GenParams.Normalize(p));
                int cx = (int)double.Parse(mm.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), cy = (int)double.Parse(mm.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                for (int y = cy - 2; y <= cy + 2; y++)
                    Console.WriteLine("    " + string.Join(" ", Enumerable.Range(cx - 2, 5).Select(x => $"{g.heightmap[Grid.Index(x, y, g.width)]:0.000}({before.heightmap[Grid.Index(x, y, g.width)]:0.000},{sk.streets.Min(s => Geo.DistToPolyline(new Vec2(x + 0.5, y + 0.5), s.points)):0.0})")));
                foreach (var ed in g.roads.edges.Where(ed => Geo.DistToPolyline(new Vec2(cx + 0.5, cy + 0.5), ed.points) < 1.5)) Console.WriteLine($"    edge {ed.id} {ed.kind} {ed.points[0].x:0.0},{ed.points[0].y:0.0} -> {ed.points[ed.points.Count - 1].x:0.0},{ed.points[ed.points.Count - 1].y:0.0}");
            }
            expect(false, $"{what} ({l[0].x:0.0},{l[0].y:0.0} to {l[l.Count - 1].x:0.0},{l[l.Count - 1].y:0.0}): the stages' rules hold ({e.Message})");
            return 1;
        }
        int failsBefore = 0;
        void E(bool ok, string s)
        {
            expect(ok, s);
            if (!ok) failsBefore++;
        }
        int w = m.width, h = m.height;
        var river = Raster.RiverMask(m);
        var lakeBefore = new byte[w * h];
        for (int i = 0; i < lakeBefore.Length; i++) lakeBefore[i] = before.heightmap[i] < before.waterLevel ? (byte)1 : (byte)0;
        var corridor = new byte[w * h];
        int wetBeside = 0, puddles = 0;
        foreach (var s in sk.streets)
        {
            var pts = s.points;
            double reach = Banks.Reach(s, m.@params);
            var crossings = Banks.Crossings(pts, lakeBefore, w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = new Vec2(x + 0.5, y + 0.5);
                    var hit = Geo.ClosestOnPolyline(c, pts);
                    if (hit.d - 0.7071 >= reach) continue;
                    corridor[Grid.Index(x, y, w)] = 1;
                    if (!InLake(m, river, x, y)) continue;
                    double at = Geo.ArcPosition(c, pts);
                    if (!crossings.Any(k => at > k.from && at < k.to))
                    {
                        wetBeside++;
                        if (Environment.GetEnvironmentVariable("WHY") != null)
                            Console.WriteLine($"    wet {x},{y} h {m.heightmap[Grid.Index(x, y, w)]:0.000} was {before.heightmap[Grid.Index(x, y, w)]:0.000} level {m.waterLevel:0.000} d {hit.d:0.00} at {at:0.0} of {Geo.PolylineLength(pts):0.0}");
                    }
                }
        }
        // Pieces of lake touching the corridor, and their sizes.
        var seen = new bool[w * h];
        for (int i0 = 0; i0 < w * h; i0++)
        {
            if (seen[i0] || !InLake(m, river, i0 % w, i0 / w)) continue;
            var q = new List<int> { i0 };
            seen[i0] = true;
            bool touches = false;
            for (int k = 0; k < q.Count; k++)
            {
                int x = q[k] % w, y = q[k] / w;
                foreach (var (dx, dy) in Grid.DIRS8)
                {
                    int nx = x + dx, ny = y + dy;
                    if (!Grid.InBounds(nx, ny, w, h)) continue;
                    int j = Grid.Index(nx, ny, w);
                    if (corridor[j] != 0) touches = true;
                    if ((dx == 0 || dy == 0) && !seen[j] && InLake(m, river, nx, ny))
                    {
                        seen[j] = true;
                        q.Add(j);
                    }
                }
            }
            if (touches && q.Count < Banks.MIN_POND) puddles++;
        }
        E(wetBeside == 0, $"{what}: no lake within its sidewalks and shore but under a bridge ({wetBeside} tiles)");
        E(puddles == 0, $"{what}: no puddle left beside it ({puddles})");
        // Its ends: met, or nothing to meet within reach.
        int loose = 0;
        foreach (var s in sk.streets)
            foreach (var end in new[] { s.points[0], s.points[s.points.Count - 1] })
            {
                int n = Enumerable.Range(0, m.roads.nodes.Count).OrderBy(k => Geo.Dist(m.roads.nodes[k].at, end)).First();
                if (Geo.Dist(m.roads.nodes[n].at, end) > RoadsStage.PIN_SNAP) continue;
                if (m.roads.edges.Count(e => e.from == n || e.to == n) >= 2) continue;
                bool near = m.roads.edges.Any(e => e.from != n && e.to != n && Geo.DistToPolyline(end, e.points) < StreetsStage.DRAWN_JOIN - 0.5);
                if (near) loose++;
            }
        E(loose == 0, $"{what}: its ends met by the streets round them ({loose} loose)");
        // Nor a stub: a dead end shorter than a cul-de-sac's least length, hanging off a junction.
        int stubs = 0;
        foreach (var b in Raster.Bulbs(m.roads.edges))
        {
            var e = m.roads.edges[b.edge];
            if (Geo.PolylineLength(e.points) < StreetsStage.CUL_DE_SAC_LENGTH) stubs++;
        }
        E(stubs == 0, $"{what}: no stub of a dead end ({stubs})");
        // No more rock beside it than the land had: its embankments are lawn.
        var rockBefore = Raster.RockMask(Raster.SlopeField(before, Raster.WaterMask(before)), before.@params);
        var rockAfter = Raster.RockMask(Raster.SlopeField(m, Raster.WaterMask(m)), m.@params);
        int was = 0, now = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = new Vec2(x + 0.5, y + 0.5);
                if (!sk.streets.Any(s => Geo.DistToPolyline(c, s.points) < 12)) continue;
                int i = Grid.Index(x, y, w);
                was += rockBefore[i];
                now += rockAfter[i];
                if (rockAfter[i] != 0 && rockBefore[i] == 0 && Environment.GetEnvironmentVariable("WHY") != null)
                {
                    double d = sk.streets.Min(s => Geo.DistToPolyline(c, s.points));
                    var nb = string.Join(" ", Grid.DIRS4.Select(q => Grid.InBounds(x + q.dx, y + q.dy, w, h) ? $"{m.heightmap[Grid.Index(x + q.dx, y + q.dy, w)]:0.000}/{before.heightmap[Grid.Index(x + q.dx, y + q.dy, w)]:0.000}" : "-"));
                    Console.WriteLine($"    rock {x},{y} d {d:0.0} h {m.heightmap[i]:0.000} was {before.heightmap[i]:0.000} level {m.waterLevel:0.000} nb {nb}");
                }
            }
        E(now <= was, $"{what}: no new rock beside it ({now} rock tiles within 12, was {was})");
        var overlaps = BulbsCheck.Overlaps(m);
        E(overlaps.Count == 0, $"{what}: no cul-de-sacs' bulbs overlap{(overlaps.Count > 0 ? " (" + overlaps[0] + ")" : "")}");
        return failsBefore;
    }
}

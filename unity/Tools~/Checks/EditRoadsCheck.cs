// An existing road changed in the street editor (docs/street-editor.md, "Changing a road"): a generated street
// bent into a curve, turned at a corner and squared off into a right angle (removed by its ends and drawn again
// between them), and a main road's stretch bent (the main roads made the editor's). In each starter town and a few
// random ones: every stage's rules hold, the new shape is in the town and the old road isn't, and the land round it
// is held to drawnroads' rules (no lake or puddle beside it, its ends met, no stub, no new rock, no bulbs overlapping).
//
//   dotnet run --project "unity/Tools~/Checks" -c Release -- editroads [dir=server/towns] [count=3]

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Core;
using Porchlight.Gen;
using Porchlight.Life;
using Porchlight.Model;

static class EditRoadsCheck
{
    /// <summary>Manage's cornerRoad (skeleton.ts): straight to the corner and on, the corner rounded `radius`.</summary>
    public static List<Vec2> Corner(Vec2 a, Vec2 b, Vec2 corner, double radius)
    {
        double la = Geo.Dist(a, corner), lb = Geo.Dist(corner, b);
        if (la < 0.5 || lb < 0.5) return new List<Vec2> { a, b };
        var ua = new Vec2((a.x - corner.x) / la, (a.y - corner.y) / la);
        var ub = new Vec2((b.x - corner.x) / lb, (b.y - corner.y) / lb);
        double angle = Math.Acos(Math.Max(-1, Math.Min(1, ua.x * ub.x + ua.y * ub.y)));
        if (angle > Math.PI - 0.05) return new List<Vec2> { a, corner, b };
        double half = angle / 2;
        double t = Math.Min(radius / Math.Tan(half), 0.4 * Math.Min(la, lb));
        double r = t * Math.Tan(half);
        var p1 = new Vec2(corner.x + ua.x * t, corner.y + ua.y * t);
        var p2 = new Vec2(corner.x + ub.x * t, corner.y + ub.y * t);
        var bis = new Vec2(ua.x + ub.x, ua.y + ub.y);
        double bl = Math.Max(1e-9, Math.Sqrt(bis.x * bis.x + bis.y * bis.y));
        double off = r / Math.Sin(half);
        var c = new Vec2(corner.x + bis.x / bl * off, corner.y + bis.y / bl * off);
        double a1 = Math.Atan2(p1.y - c.y, p1.x - c.x);
        double sweep = Math.Atan2(p2.y - c.y, p2.x - c.x) - a1;
        while (sweep > Math.PI) sweep -= 2 * Math.PI;
        while (sweep < -Math.PI) sweep += 2 * Math.PI;
        int n = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) / 0.3));
        var o = new List<Vec2> { a };
        for (int i = 0; i <= n; i++)
        {
            double th = a1 + sweep * i / n;
            o.Add(new Vec2(Math.Round((c.x + Math.Cos(th) * r) * 100) / 100, Math.Round((c.y + Math.Sin(th) * r) * 100) / 100));
        }
        o.Add(b);
        return o;
    }

    /// <summary>Manage's rightCorner: on the circle over a–b, towards `at`.</summary>
    public static Vec2 RightCorner(Vec2 a, Vec2 b, Vec2 at)
    {
        var m = Geo.Lerp(a, b, 0.5);
        double r = Geo.Dist(a, b) / 2;
        double dx = at.x - m.x, dy = at.y - m.y, d = Math.Sqrt(dx * dx + dy * dy);
        if (d < 1e-6) { dx = -(b.y - a.y); dy = b.x - a.x; d = Math.Sqrt(dx * dx + dy * dy); }
        return new Vec2(m.x + dx / d * r, m.y + dy / d * r);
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
        for (int k = 0; k < generated; k++) towns.Add(($"random-{k}", $"seed=edit-{k}&width=160&height=160"));

        foreach (var (name, key) in towns)
        {
            var (seed, p0) = TownKey.Parse(key);
            var before = Generator.Generate(seed, p0);
            var water = Raster.WaterMask(before);
            int Degree(int n) => before.roads.edges.Count(e => e.from == n || e.to == n);
            bool Clear(List<Vec2> line, RoadEdge self) =>
                // On the map, dry, and clear of the other roads but where it starts and ends.
                line.All(q => q.x > 2 && q.y > 2 && q.x < before.width - 2 && q.y < before.height - 2)
                && line.All(q => water[Grid.Index(Math.Clamp((int)q.x, 0, before.width - 1), Math.Clamp((int)q.y, 0, before.height - 1), before.width)] == 0)
                && Enumerable.Range(1, 9).Select(i => Geo.PolylinePointAt(line, Geo.PolylineLength(line) * i / 10))
                    .All(q => before.roads.edges.Where(e => e != self).All(e => Geo.DistToPolyline(q, e.points) > 2.5));
            Vec2 Across(Vec2 a, Vec2 b) { double d = Geo.Dist(a, b); return new Vec2(-(b.y - a.y) / d, (b.x - a.x) / d); }

            // A street between two junctions (not a cul-de-sac), 14 to 40 tiles, with room either side to change it.
            var cases = new List<(string what, Skeleton sk, List<Vec2> line, RoadEdge old)>();
            foreach (var e in before.roads.edges.Where(e => e.kind == RoadKind.Street && Degree(e.from) >= 3 && Degree(e.to) >= 3).OrderBy(e => e.id))
            {
                double len = Geo.PolylineLength(e.points);
                if (len < 14 || len > 40) continue;
                Vec2 a = e.points[0], b = e.points[e.points.Count - 1];
                var mid = Geo.PolylinePointAt(e.points, len / 2);
                var shapes = new List<(string, List<Vec2>)>();
                foreach (int side in new[] { 1, -1 })
                {
                    var off = Geo.Scale(Across(a, b), side * Math.Max(4, Geo.Dist(a, b) * 0.22));
                    var curve = DrawnRoadsCheck.Curve(a, b, Geo.Add(mid, off));
                    var corner = Corner(a, b, Geo.Add(Geo.Lerp(a, b, 0.4), off), 2);
                    var right = Corner(a, b, RightCorner(a, b, Geo.Add(Geo.Lerp(a, b, 0.5), off)), 2);
                    if (Clear(curve, e) && Clear(corner, e) && Clear(right, e))
                    {
                        shapes.Add(("bent into a curve", curve));
                        shapes.Add(("turned at a corner", corner));
                        shapes.Add(("squared off", right));
                        break;
                    }
                }
                if (shapes.Count == 0) continue;
                foreach (var (what, line) in shapes)
                {
                    var sk = new Skeleton();
                    sk.removed.Add((a, b));
                    sk.streets.Add(new SkeletonRoad { points = line });
                    cases.Add(($"a street {what}", sk, line, e));
                }
                break;
            }
            // A main road's stretch between two junctions, 16 to 60 tiles, bent: the mains made the editor's.
            foreach (var e in before.roads.edges.Where(e => e.kind == RoadKind.Main && Degree(e.from) >= 3 && Degree(e.to) >= 3).OrderBy(e => e.id))
            {
                double len = Geo.PolylineLength(e.points);
                if (len < 16 || len > 60) continue;
                Vec2 a = e.points[0], b = e.points[e.points.Count - 1];
                List<Vec2> line = null;
                foreach (int side in new[] { 1, -1 })
                {
                    var c = DrawnRoadsCheck.Curve(a, b, Geo.Add(Geo.PolylinePointAt(e.points, len / 2), Geo.Scale(Across(a, b), side * 4)));
                    if (Clear(c, e)) { line = c; break; }
                }
                if (line == null) continue;
                var sk = new Skeleton { mains = new List<SkeletonRoad>() };
                foreach (var m in before.roads.edges.Where(m => m.kind == RoadKind.Main))
                    sk.mains.Add(new SkeletonRoad { kind = RoadKind.Main, cls = m.cls, points = m == e ? line : m.points.ToList() });
                cases.Add(("a main road bent", sk, line, e));
                break;
            }
            if (cases.Count == 0) Console.WriteLine($"     {name}: no road with room to change it");

            foreach (var (what, sk, line, old) in cases)
            {
                var (seed2, p) = TownKey.Parse(key);
                p.skeleton = sk;
                string label = $"{name}: {what} ({old.points[0].x:0.0},{old.points[0].y:0.0} to {old.points[old.points.Count - 1].x:0.0},{old.points[old.points.Count - 1].y:0.0})";
                TownModel m;
                if (Environment.GetEnvironmentVariable("WHY") != null) Console.WriteLine($"     {label}");
                try { m = Generator.Generate(seed2, GenParams.Normalize(p), check: true); }
                catch (InvariantException ex)
                {
                    Expect(false, $"{label}: the stages' rules hold ({ex.Message})");
                    continue;
                }
                var kind = old.kind;
                double len = Geo.PolylineLength(line);
                int on = 0, n = 0;
                for (double d = 1; d < len - 1; d += 1, n++)
                {
                    var q = Geo.PolylinePointAt(line, d);
                    if (m.roads.edges.Any(e => e.kind == kind && Geo.DistToPolyline(q, e.points) < 0.6)) on++;
                }
                Expect(on >= n * 0.95, $"{label}: laid as drawn ({on} of {n} tiles along it on a {kind.ToString().ToLowerInvariant()})");
                if (on < n * 0.95 && Environment.GetEnvironmentVariable("WHY") != null)
                {
                    Console.WriteLine("    drawn: " + string.Join(" ", line.Select(q => $"{q.x:0.0},{q.y:0.0}")));
                    foreach (var e in m.roads.edges.Where(e => line.Any(q => Geo.DistToPolyline(q, e.points) < 1.5)))
                        Console.WriteLine($"    edge {e.id} {e.kind}: " + string.Join(" ", e.points.Select(q => $"{q.x:0.0},{q.y:0.0}")));
                    foreach (var st in new[] { "streets" })
                    {
                        var g = Generator.Generate(seed2, GenParams.Normalize(p), until: st);
                        int k = g.roads.edges.Count(e => line.Skip(1).Take(line.Count - 2).Any(q => Geo.DistToPolyline(q, e.points) < 0.6));
                        Console.WriteLine($"    after {st}: {k} edges on it");
                    }
                }
                var oldMid = Geo.PolylinePointAt(old.points, Geo.PolylineLength(old.points) / 2);
                bool gone = !m.roads.edges.Any(e => Geo.DistToPolyline(oldMid, e.points) < 1);
                Expect(gone, $"{label}: the old road gone from where it was");
                if (sk.streets.Count > 0) fails += DrawnRoadsCheck.Look(label, before, seed2, p, sk, Expect);
                else
                {
                    var overlaps = BulbsCheck.Overlaps(m);
                    Expect(overlaps.Count == 0, $"{label}: no cul-de-sacs' bulbs overlap");
                }
            }
        }
        Console.WriteLine(fails == 0 ? "editroads: ok" : $"editroads: {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}

// Where cars park at the kerb, in each starter town (Explore/Layout.cs's KerbRule): every kerb spot the town's
// life parks in (RoadNet's), and every car the town draws parked along a street (Layout's), stands on a straight,
// its nose and tail clear of every other road's asphalt, parking lane and sidewalk (no car round a junction's
// corner or across its mouth) and of every cul-de-sac's bulb. And there are still spots to park in.
//
//   dotnet run --project "unity/Tools~/Checks" -- parking [server/towns]

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Gen;
using Porchlight.Life;
using Porchlight.Model;

static class ParkingCheck
{
    /// <summary>Most the road may turn from a parked car's tail to its nose (the cosine: about 25°).</summary>
    const double BENT = 0.9;
    /// <summary>A town has at least this many kerb spots per tile of driven road (both sides).</summary>
    const double FEWEST_PER_TILE = 0.2;

    public static int Run(string dir)
    {
        var fails = new List<string>();
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails.Add(what);
        }
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            var (seed, settings) = TownKey.Parse(JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString());
            var model = Generator.Generate(seed, settings);
            var layout = Layout.Build(model);
            var roads = layout.roads;
            var net = new RoadNet(model, layout);
            double bulbReach = Raster.BulbReach(model.@params);
            var degree = new Dictionary<int, int>();
            foreach (var r in roads)
                foreach (int n in new[] { r.from, r.to })
                    degree[n] = (degree.TryGetValue(n, out int d) ? d : 0) + 1;

            // What's wrong with a car parked at `p` beside `road`, facing along it; null if nothing.
            string Wrong(int road, Vec2 p)
            {
                var own = roads[road];
                double s = Geo.ArcPosition(p, own.points);
                var tail = Geo.PolylinePointAt(own.points, s - KerbRule.HALF_CAR);
                var head = Geo.PolylinePointAt(own.points, s + KerbRule.HALF_CAR);
                double tx = head.x - tail.x, ty = head.y - tail.y, l = Math.Sqrt(tx * tx + ty * ty);
                if (l < 1e-9) return null;
                tx /= l;
                ty /= l;
                var ends = new[] { new Vec2(p.x - tx * KerbRule.HALF_CAR, p.y - ty * KerbRule.HALF_CAR), p, new Vec2(p.x + tx * KerbRule.HALF_CAR, p.y + ty * KerbRule.HALF_CAR) };
                // On a straight: the road's way (a unit vector) at `at`, read across a short span.
                Vec2 Way(double at)
                {
                    var a = Geo.PolylinePointAt(own.points, at - 0.3);
                    var b = Geo.PolylinePointAt(own.points, at + 0.3);
                    double x = b.x - a.x, y = b.y - a.y, n = Math.Sqrt(x * x + y * y);
                    return n < 1e-9 ? new Vec2(0, 0) : new Vec2(x / n, y / n);
                }
                // Anywhere from a tile behind it to a tile ahead.
                for (double u = -1; u <= 1 + 1e-9; u += 0.25)
                    for (double v = -1; v < u - 1e-9; v += 0.25)
                    {
                        var wu = Way(s + u);
                        var wv = Way(s + v);
                        if (wu.x * wv.x + wu.y * wv.y < BENT) return "on a bend";
                    }
                for (int k = 0; k < roads.Count; k++)
                {
                    if (k == road) continue;
                    var o = roads[k];
                    bool carriedOn = false;
                    foreach (int n in new[] { own.from, own.to })
                        if ((n == o.from || n == o.to) && degree[n] == 2) carriedOn = true;
                    if (carriedOn) continue;
                    double reach = o.width / 2 + (o.kind == RoadKind.Path ? 0 : Layout.PARKING + Layout.SIDEWALK);
                    foreach (var e in ends)
                        if (Geo.DistToPolyline(e, o.points) < reach) return $"on road {k} (a junction's corner)";
                }
                foreach (var b in layout.bulbs)
                    foreach (var e in ends)
                        if (Geo.Dist(e, b.at) < bulbReach) return $"in road {b.edge}'s bulb";
                return null;
            }

            var kerb = net.spots.Where(sp => sp.kind == SpotKind.Kerb).ToList();
            var badSpots = new List<string>();
            foreach (var sp in kerb)
            {
                string why = Wrong(net.lanes[sp.lane].road, sp.at);
                if (why != null) badSpots.Add($"spot {sp.id} at ({sp.at.x:0.0}, {sp.at.y:0.0}) {why}");
            }
            Expect(badSpots.Count == 0, $"{name}: every one of its {kerb.Count} kerb spots is on a straight, clear of junctions and bulbs{(badSpots.Count > 0 ? $" — {badSpots.Count} aren't: {string.Join("; ", badSpots.Take(5))}" : "")}");

            // The town's own parked cars along its streets (the rest are in driveways and car parks, off the road).
            int street = 0;
            var badCars = new List<string>();
            foreach (var c in layout.cars)
            {
                var p = new Vec2(c.x, c.y);
                int best = -1;
                double gap = double.PositiveInfinity;
                for (int k = 0; k < roads.Count; k++)
                {
                    if (roads[k].kind == RoadKind.Path) continue;
                    // A parking lane's middle is width / 2 + PARKING / 2 out from its road's line.
                    double g = Math.Abs(Geo.DistToPolyline(p, roads[k].points) - (roads[k].width / 2 + Layout.PARKING / 2));
                    if (g < gap)
                    {
                        gap = g;
                        best = k;
                    }
                }
                if (best < 0 || gap > 0.05) continue;
                street++;
                string why = Wrong(best, p);
                if (why != null) badCars.Add($"car at ({c.x:0.0}, {c.y:0.0}) {why}");
            }
            Expect(badCars.Count == 0, $"{name}: every one of its {street} cars parked along a street is on a straight, clear of junctions and bulbs{(badCars.Count > 0 ? $" — {badCars.Count} aren't: {string.Join("; ", badCars.Take(5))}" : "")}");

            double driven = net.lanes.Where(l => l.Kerb).Sum(l => l.end - l.start) / 2;
            Expect(kerb.Count >= FEWEST_PER_TILE * driven * 2, $"{name}: {kerb.Count} kerb spots along {driven:0} tiles of road, at least {FEWEST_PER_TILE} a tile each side");
        }
        Console.WriteLine(fails.Count == 0 ? "all ok" : $"{fails.Count} failed");
        return fails.Count == 0 ? 0 : 1;
    }
}

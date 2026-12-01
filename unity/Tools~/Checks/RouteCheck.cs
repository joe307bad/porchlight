// Directions to somewhere in town (Shared/Explore/StreetRoute.cs), as the game
// gives them when guiding you, finding someone or on a trip: from random spots
// to random spots in each starter town, how many turns the directions take,
// how much of the way is on the main roads, and how much longer than the
// shortest way the route is. The route should favour the main roads and going
// straight on over zigzagging block by block, without going far out of the way.
//
//   dotnet run --project "unity/Tools~/Checks" -- routes [server/towns] [pairs]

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

static class RouteCheck
{
    /// <summary>Routes at most this much longer than the shortest way, on average.</summary>
    const double MAX_DETOUR = 1.12;
    /// <summary>No single route more than this much longer than the shortest.</summary>
    const double MAX_WORST_DETOUR = 1.6;

    public static int Run(string dir, int pairs)
    {
        var fails = new List<string>();
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails.Add(what);
        }
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
        {
            string town = Path.GetFileNameWithoutExtension(f);
            var (seed, settings) = TownKey.Parse(JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString());
            var model = Generator.Generate(seed, settings);
            var layout = Layout.Build(model);
            var names = StreetNaming.Name(model, layout.roads);
            var rng = new Rng(seed + "::routes");
            int routes = 0, turns = 0, shortTurns = 0;
            double length = 0, shortLength = 0, main = 0, shortMain = 0, worst = 1, slowest = 0;
            for (int k = 0; k < pairs; k++)
            {
                var from = new Vec2(rng.Range(0, model.width), rng.Range(0, model.height));
                var to = new Vec2(rng.Range(0, model.width), rng.Range(0, model.height));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var way = StreetRoute.Between(layout.roads, from, to);
                slowest = Math.Max(slowest, clock.Elapsed.TotalMilliseconds);
                var shortest = StreetRoute.Between(layout.roads, from, to, shortest: true);
                if (way == null || shortest == null || shortest.stretches.Count == 0) continue;
                double l = way.stretches.Sum(s => s.length), sl = shortest.stretches.Sum(s => s.length);
                if (sl < 20) continue; // Just down the street: nothing to choose.
                routes++;
                length += l;
                shortLength += sl;
                worst = Math.Max(worst, l / sl);
                main += way.stretches.Where(s => layout.roads[s.road].cls != RoadClass.Local).Sum(s => s.length);
                shortMain += shortest.stretches.Where(s => layout.roads[s.road].cls != RoadClass.Local).Sum(s => s.length);
                turns += Turns(Directions.ForDrive(names, way.stretches));
                shortTurns += Turns(Directions.ForDrive(names, shortest.stretches));
            }
            Console.WriteLine($"     {town}: {routes} routes, {(double)turns / routes:0.00} turns each (shortest way {(double)shortTurns / routes:0.00}), {main / length * 100:0}% on main roads (shortest {shortMain / shortLength * 100:0}%), {length / shortLength * 100 - 100:0.0}% further, worst {worst * 100 - 100:0}% further, slowest {slowest:0.0} ms");
            Expect(turns <= shortTurns, $"{town}: no more turns than the shortest way");
            Expect(main >= shortMain, $"{town}: at least as much on the main roads as the shortest way");
            Expect(length / shortLength <= MAX_DETOUR, $"{town}: on average at most {MAX_DETOUR * 100 - 100:0}% further than the shortest way");
            Expect(worst <= MAX_WORST_DETOUR, $"{town}: none more than {MAX_WORST_DETOUR * 100 - 100:0}% further");
        }
        Console.WriteLine(fails.Count == 0 ? "routes: all ok" : $"routes: {fails.Count} failed");
        return fails.Count == 0 ? 0 : 1;
    }

    static int Turns(List<Step> steps) => steps.Count(s => s.kind != StepKind.Start && s.kind != StepKind.Arrive && s.kind != StepKind.Straight);
}

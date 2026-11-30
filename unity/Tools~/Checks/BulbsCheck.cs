// Cul-de-sacs' bulbs apart: no two dead ends' bulbs overlap (sidewalk and all), in the starter towns and random ones.
//
//   dotnet run --project "unity/Tools~/Checks" -- bulbs [server/towns] [generated count]

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Core;
using Porchlight.Gen;
using Porchlight.Life;
using Porchlight.Model;

static class BulbsCheck
{
    public static List<string> Overlaps(TownModel model)
    {
        var o = new List<string>();
        var bulbs = Raster.Bulbs(model.roads.edges);
        double reach = Raster.BulbReach(model.@params);
        for (int i = 0; i < bulbs.Count; i++)
            for (int j = i + 1; j < bulbs.Count; j++)
                if (Geo.Dist(bulbs[i].at, bulbs[j].at) < 2 * reach)
                    o.Add($"bulbs at {bulbs[i].at.x:0.0},{bulbs[i].at.y:0.0} and {bulbs[j].at.x:0.0},{bulbs[j].at.y:0.0} overlap ({Geo.Dist(bulbs[i].at, bulbs[j].at):0.00} apart)");
        return o;
    }

    public static int Run(string dir, int generated)
    {
        var towns = new List<(string name, TownModel model)>();
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
        {
            var (seed, settings) = TownKey.Parse(JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString());
            towns.Add((Path.GetFileNameWithoutExtension(f), Generator.Generate(seed, settings, check: true)));
        }
        for (int k = 0; k < generated; k++) towns.Add(($"random-{k}", Generator.Generate($"bulbs-{k}", new GenParams(), check: true)));
        int bad = 0;
        foreach (var (name, model) in towns)
        {
            var o = Overlaps(model);
            Console.WriteLine($"{name}: {Raster.Bulbs(model.roads.edges).Count} bulbs, {o.Count} overlapping");
            foreach (var l in o.Take(4)) Console.WriteLine("    " + l);
            bad += o.Count;
        }
        Console.WriteLine(bad == 0 ? "bulbs: ok" : $"bulbs: {bad} overlapping");
        return bad == 0 ? 0 : 1;
    }
}

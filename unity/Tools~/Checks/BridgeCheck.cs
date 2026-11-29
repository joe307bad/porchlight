// The bridges (Explore/Layout.cs FindBridges, drawn by Rendering/World.cs): each
// one's side walls and parapets stand clear of every street's carriageway and
// sidewalk, so none stands up across a road it meets at the water's edge.
//
//   dotnet run --project "unity/Tools~/Checks" -- bridges [server/towns] [generated count]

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

static class BridgeCheck
{
    /// <summary>How far apart along a parapet it's looked at (tiles).</summary>
    const double STEP = 0.1;

    public static int Run(string dir, int generated)
    {
        var towns = new List<(string name, TownModel model)>();
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
        {
            var (seed, settings) = TownKey.Parse(JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString());
            towns.Add((Path.GetFileNameWithoutExtension(f), Generator.Generate(seed, settings)));
        }
        // Wet towns of every size (the towns check's sizes, with water and rivers).
        for (int i = 0; i < generated; i++)
        {
            var p = GenParams.Normalize(new GenParams { width = 96 + (i % 4) * 48, height = 96 + ((i / 4) % 4) * 48, roadDensity = 0.6 + (i % 5) * 0.1, waterFraction = 0.08 + (i % 3) * 0.05, riverCount = 1 + i % 2 });
            towns.Add(($"bridges-{i}", Generator.Generate($"bridges-{i}", p)));
        }
        int failed = 0, bridges = 0;
        foreach (var (name, model) in towns)
        {
            var layout = Layout.Build(model);
            bridges += layout.bridges.Count;
            string bad = Clear(layout);
            Console.WriteLine($"{(bad == null ? "ok  " : "FAIL")} {name}: {layout.bridges.Count} bridges{(bad == null ? "" : ": " + bad)}");
            if (bad != null) failed++;
        }
        Console.WriteLine($"{towns.Count - failed}/{towns.Count} towns ok, {bridges} bridges");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Null if every bridge's walls and parapets keep off every street and its sidewalks, else where one doesn't.</summary>
    public static string Clear(IsoLayout layout)
    {
        foreach (var br in layout.bridges)
        {
            double half = Layout.BridgeHalf(br);
            foreach (var (run, side) in Layout.BridgeSides(br, layout.kerbs))
                // As World draws them: the wall, and the parapet's inner face (its own road's sidewalk ends short of it).
                foreach (double d in new[] { half, half - Layout.PARAPET_INSET - Layout.PARAPET / 2 })
                    foreach (var p in Geo.SamplePolyline(Layout.OffsetPolyline(run, side * d), STEP))
                    {
                        double e = layout.kerbs.Edge(p.x, p.y);
                        if (e < Kerbs.REACH) return $"a bridge's side stands {(e < 0 ? "on a carriageway" : "on a sidewalk")} at ({p.x:0.0}, {p.y:0.0})";
                    }
        }
        return null;
    }
}

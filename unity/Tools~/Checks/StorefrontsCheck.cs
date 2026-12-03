// Shops' identities and signs (Explore/Storefronts.cs, docs/streetscape.md#signs): every shop in the starter towns
// and some random ones has a trade, a name and a sign; the same every time; all six window displays turn up; the
// signs vary (every shape, edge and face across the towns) but each town keeps to its five faces and one palette;
// every ink reads on its board; every outline is a fan from its middle inside its box; and the faces are on disk.
//
//   dotnet run --project "unity/Tools~/Checks" -- storefronts [towns dir]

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

static class StorefrontsCheck
{
    static double Luminance(int rgb)
    {
        double C(int v) { double c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        return 0.2126 * C((rgb >> 16) & 255) + 0.7152 * C((rgb >> 8) & 255) + 0.0722 * C(rgb & 255);
    }
    static double Contrast(int a, int b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    public static int Run(string dir)
    {
        int fails = 0;
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails++;
        }
        var keys = Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f)
            .Select(f => (Path.GetFileNameWithoutExtension(f), JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString())).ToList();
        for (int i = 0; i < 4; i++) keys.Add(($"shops-{i}", $"seed=shops-{i}&width=160"));
        var shapes = new HashSet<SignShape>();
        var edges = new HashSet<SignEdge>();
        var fonts = new HashSet<int>();
        var displays = new HashSet<Display>();
        var mounts = new HashSet<SignMount>();
        int shops = 0, unreadable = 0, longSigns = 0, unnamed = 0;
        foreach (var (town, key) in keys)
        {
            var (seed, p) = TownKey.Parse(key);
            var model = Generator.Generate(seed, p);
            var kit = Storefronts.TownKit(model.seed);
            var townFonts = new HashSet<int>();
            var names = new List<string>();
            // The town's overrides: an editor's names and trades, and its skate shop (BuildingEdits.NamesOf).
            var overrides = BuildingEdits.NamesOf(model);
            int skateShops = overrides.Count(o => o.Value.trade == Trade.Skate);
            Expect(skateShops == 1, $"{town}: one skate shop ({skateShops})");
            foreach (var b in model.buildings)
            {
                overrides.TryGetValue(b.id, out var o);
                var f = Storefronts.Of(model.seed, b.id, 0, b.kind, o.name, o.trade);
                if (b.kind == BuildingKind.House || b.kind == BuildingKind.Church) { if (f != null) Expect(false, $"{town}: building {b.id} ({b.kind}) has no shop, yet has one"); continue; }
                if (f == null) { Expect(false, $"{town}: building {b.id} ({b.kind}) should have a shop"); continue; }
                var again = Storefronts.Of(model.seed, b.id, 0, b.kind, o.name, o.trade);
                if (again.name != f.name || again.style.font != f.style.font || again.style.board != f.style.board) Expect(false, $"{town}: building {b.id}'s shop is the same every time");
                shops++;
                if (string.IsNullOrWhiteSpace(f.name) || string.IsNullOrWhiteSpace(f.sign)) unnamed++;
                if (f.sign.Length > 16) longSigns++;
                if (Contrast(f.style.board, f.style.ink) < 3) unreadable++;
                shapes.Add(f.style.shape); edges.Add(f.style.edge); fonts.Add(f.style.font); displays.Add(f.display); mounts.Add(f.style.mount);
                townFonts.Add(f.style.font);
                if (b.kind == BuildingKind.Shop) names.Add(f.name);
            }
            Expect(townFonts.IsSubsetOf(kit.faces) && kit.faces.Length == 5, $"{town}: its signs keep to the town's five faces ({string.Join(", ", townFonts.Select(x => Storefronts.FONTS[x].Replace("Signs/", "")))})");
            Expect(names.Count == 0 || names.Distinct().Count() >= names.Count * 0.85, $"{town}: its shops have names of their own ({names.Distinct().Count()} of {names.Count} different)");
            // An admin's name and trade win.
            var b0 = model.buildings.FirstOrDefault(x => x.kind == BuildingKind.Shop);
            if (b0 != null)
            {
                var renamed = Storefronts.Of(model.seed, b0.id, 0, b0.kind, "Joe's Place", Trade.Books);
                Expect(renamed.name == "Joe's Place" && renamed.named && renamed.trade == Trade.Books && renamed.display == Display.Books, $"{town}: an admin's name and trade are what it is");
            }
        }
        Expect(shops > 100 && unnamed == 0, $"every shop and civic building named, with words for its sign ({shops} of them)");
        Expect(longSigns == 0, $"a sign's words fit a small board ({longSigns} over 16 letters)");
        Expect(unreadable == 0, $"every sign's ink reads on its board (contrast 3:1 or more; {unreadable} don't)");
        foreach (Display d in Enum.GetValues(typeof(Display))) Expect(displays.Contains(d), $"some shops dress their windows with {d}");
        Expect(shapes.Count == Enum.GetValues(typeof(SignShape)).Length, $"every board shape turns up ({string.Join(", ", shapes)})");
        Expect(edges.Count == Enum.GetValues(typeof(SignEdge)).Length, $"every edge turns up ({string.Join(", ", edges)})");
        Expect(mounts.Count == 2, "signs hung out on brackets and flat over shop fronts");
        Expect(fonts.Count >= 8, $"most of the faces turn up across the towns ({fonts.Count} of {Storefronts.FONTS.Length})");

        // The outlines: a fan from the middle fills each, inside its box, counter-clockwise.
        foreach (SignShape s in Enum.GetValues(typeof(SignShape)))
        {
            double w = 2, h = 0.8;
            var o = Storefronts.Outline(s, w, h);
            bool fan = true, inside = true;
            for (int i = 0; i < o.Count; i++)
            {
                var a = o[i];
                var b = o[(i + 1) % o.Count];
                if (a.x * b.y - a.y * b.x < -1e-9) fan = false;
                if (Math.Abs(a.x) > w / 2 + 1e-9 || Math.Abs(a.y) > h / 2 + 1e-9) inside = false;
            }
            Expect(o.Count >= 4 && fan && inside, $"the {s} board: a fan from its middle, inside its box ({o.Count} points)");
        }
        var bulbs = Storefronts.Along(Storefronts.Outline(SignShape.Rect, 2, 1), 0.25);
        Expect(bulbs.Count == 24, $"a marquee's bulbs evenly round the board ({bulbs.Count} on a 2×1 at 0.25)");

        // The faces the game loads (Resources.Load by these names) are there, each with its licence.
        string fontsDir = Path.Combine(AppContext.BaseDirectory, "../../../../../Assets/Porchlight/Resources/Porchlight/Fonts");
        if (!Directory.Exists(fontsDir)) fontsDir = "unity/Assets/Porchlight/Resources/Porchlight/Fonts";
        var missing = Storefronts.FONTS.Where(f => !File.Exists(Path.Combine(fontsDir, f + ".ttf")) || !File.Exists(Path.Combine(fontsDir, f + ".ttf.meta"))).ToList();
        Expect(missing.Count == 0, $"every face is in Resources with its .meta ({string.Join(", ", missing)})");
        var unlicensed = Storefronts.FONTS.Where(f => f.StartsWith("Signs/") && !File.Exists(Path.Combine(fontsDir, f.Replace("-Regular", "") + "-OFL.txt"))).ToList();
        Expect(unlicensed.Count == 0, $"and each display face its licence ({string.Join(", ", unlicensed)})");
        Console.WriteLine(fails == 0 ? "storefronts: all ok" : $"storefronts: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }
}

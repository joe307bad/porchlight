// Shops' windows and floors dressed for what they sell (Interiors.DISPLAYS, FurnishRoom with a display; the models
// from Tools~/storefronts/displays.py):
//
//   dotnet run --project "unity/Tools~/Checks" -- displays
//
// Every model a display names is in the catalog and on disk. Shop rooms of the sizes the buildings have, facing
// each way, are furnished for every display, with each model's real size (read from its .glb). The window has
// something in it, just inside the glass and facing the street; what it sells stands inside too, and a restaurant
// has tables between the window and the counter. Nothing stands in another or outside the room. A room with no
// display has none of it, and the same room and seed always come out the same.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Model;

static class ShopDisplaysCheck
{
    public static int Run()
    {
        int fails = 0;
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails++;
        }
        string dir = FurnitureDir();
        Expect(dir != null, "the furniture models are there");
        if (dir == null) return 1;
        var names = Interiors.DISPLAYS.Values.SelectMany(d => d.window.Concat(d.inside)).Distinct().ToList();
        Expect(names.All(n => Catalog.FURNITURE.Contains(n)), "every display model is in the catalog");
        Expect(names.All(n => File.Exists(Path.Combine(dir, n + ".glb"))), "and on disk");
        Expect(Enum.GetValues(typeof(Display)).Cast<Display>().All(Interiors.DISPLAYS.ContainsKey), "every display has its things");
        var sizes = new Dictionary<string, FurnitureSize>();
        FurnitureSize Size(string n)
        {
            if (!sizes.TryGetValue(n, out var s)) sizes[n] = s = GlbSize(Path.Combine(dir, n + ".glb"));
            return s;
        }
        foreach (var n in names) Expect(Size(n).h > 0.1 && Size(n).h < 1.0, $"{n}: furniture-sized ({Size(n).w:0.00} × {Size(n).d:0.00} × {Size(n).h:0.00})");

        var widths = new[] { 2.2, 3.0, 4.0 };
        var depths = new[] { 2.4, 3.2 };
        foreach (Display shown in Enum.GetValues(typeof(Display)))
        {
            var (window, inside) = Interiors.DISPLAYS[shown];
            int rooms = 0, dressed = 0, outward = 0, filled = 0, tabled = 0, deep = 0, bad = 0;
            foreach (double w in widths)
                foreach (double d in depths)
                    foreach (Facing f in Enum.GetValues(typeof(Facing)))
                    {
                        bool alongX = f == Facing.N || f == Facing.S;
                        var room = new Room { id = rooms, buildingId = rooms, x0 = 10, y0 = 10, x1 = 10 + (alongX ? w : d), y1 = 10 + (alongX ? d : w), facing = f, style = HouseStyle.Shop };
                        rooms++;
                        var plan = Interiors.FurnishRoom(room, Size, new Rng($"displays:{shown}:{w}:{d}:{f}"), shown);
                        var again = Interiors.FurnishRoom(room, Size, new Rng($"displays:{shown}:{w}:{d}:{f}"), shown);
                        if (!plan.furniture.Select(p => (p.name, p.x, p.y, p.rot)).SequenceEqual(again.furniture.Select(p => (p.name, p.x, p.y, p.rot)))) bad++;
                        var fr = Interiors.Frame(room);
                        double outRot = fr.RotFor(0, -1);
                        var inWindow = plan.furniture.Where(p => p.lift == 0 && window.Contains(p.name) && fr.ToLocal(new Vec2(p.x, p.y)).v < 0.5).ToList();
                        if (inWindow.Count > 0) dressed++;
                        if (inWindow.Count > 0 && inWindow.All(p => Math.Abs(Math.IEEERemainder(p.rot - outRot, 2 * Math.PI)) < 1e-6)) outward++;
                        if (plan.furniture.Any(p => inside.Contains(p.name) && fr.ToLocal(new Vec2(p.x, p.y)).v >= 0.5)) filled++;
                        if (shown == Display.Restaurant && d >= 3.2 && w >= 3.0)
                        {
                            deep++;
                            if (plan.furniture.Count(p => p.name == "displayCafeTable" && fr.ToLocal(new Vec2(p.x, p.y)).v >= 0.5) > 0) tabled++;
                        }
                        // Nothing in another, nothing outside.
                        var standing = plan.furniture.Where(p => !p.flat && p.lift == 0).ToList();
                        for (int a = 0; a < standing.Count; a++)
                        {
                            var A = standing[a].box;
                            if (A.x0 < room.x0 - 1e-6 || A.y0 < room.y0 - 1e-6 || A.x1 > room.x1 + 1e-6 || A.y1 > room.y1 + 1e-6) bad++;
                            for (int b = a + 1; b < standing.Count; b++)
                            {
                                var B = standing[b].box;
                                if (A.x0 < B.x1 - 1e-6 && B.x0 < A.x1 - 1e-6 && A.y0 < B.y1 - 1e-6 && B.y0 < A.y1 - 1e-6) bad++;
                            }
                        }
                    }
            Expect(dressed == rooms, $"{shown}: its window dressed in every room ({dressed}/{rooms})");
            Expect(outward == dressed, $"{shown}: what's in the window faces the street ({outward}/{dressed})");
            Expect(filled >= rooms * 3 / 4, $"{shown}: what it sells inside too ({filled}/{rooms})");
            if (shown == Display.Restaurant) Expect(tabled == deep, $"{shown}: tables between the window and the counter ({tabled}/{deep})");
            Expect(bad == 0, $"{shown}: the same every time, nothing in another or outside the room ({bad} wrong)");
        }
        {
            var room = new Room { x0 = 0, y0 = 0, x1 = 3, y1 = 3, facing = Facing.S, style = HouseStyle.Shop };
            var plain = Interiors.FurnishRoom(room, Size, new Rng("displays:none"));
            Expect(!plain.furniture.Any(p => p.name.StartsWith("display")), "a shop with no display (a supermarket) is furnished as before");
        }
        Console.WriteLine(fails == 0 ? "displays: all ok" : $"displays: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }

    static string FurnitureDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            foreach (var p in new[] { Path.Combine(d.FullName, "Assets", "Porchlight", "Models", "furniture"), Path.Combine(d.FullName, "unity", "Assets", "Porchlight", "Models", "furniture") })
                if (Directory.Exists(p)) return p;
        return null;
    }

    /// <summary>A .glb's size at the room's scale (FURNITURE_SCALE): its meshes' bounds, each moved and scaled as its nodes are (not turned).</summary>
    static FurnitureSize GlbSize(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int length = BitConverter.ToInt32(bytes, 12);
        var root = JsonDocument.Parse(new ReadOnlyMemory<byte>(bytes, 20, length)).RootElement;
        var nodes = root.GetProperty("nodes");
        var meshes = root.GetProperty("meshes");
        var accessors = root.GetProperty("accessors");
        double[] lo = { double.MaxValue, double.MaxValue, double.MaxValue }, hi = { double.MinValue, double.MinValue, double.MinValue };
        void Walk(int i, double[] at, double[] scale)
        {
            var n = nodes[i];
            var t = n.TryGetProperty("translation", out var tt) ? Enumerable.Range(0, 3).Select(k => tt[k].GetDouble()).ToArray() : new double[3];
            var s = n.TryGetProperty("scale", out var ss) ? Enumerable.Range(0, 3).Select(k => ss[k].GetDouble()).ToArray() : new[] { 1.0, 1, 1 };
            var here = Enumerable.Range(0, 3).Select(k => at[k] + t[k] * scale[k]).ToArray();
            var sc = Enumerable.Range(0, 3).Select(k => scale[k] * s[k]).ToArray();
            if (n.TryGetProperty("mesh", out var m))
                foreach (var prim in meshes[m.GetInt32()].GetProperty("primitives").EnumerateArray())
                {
                    var acc = accessors[prim.GetProperty("attributes").GetProperty("POSITION").GetInt32()];
                    for (int k = 0; k < 3; k++)
                    {
                        double a = here[k] + acc.GetProperty("min")[k].GetDouble() * sc[k], b = here[k] + acc.GetProperty("max")[k].GetDouble() * sc[k];
                        lo[k] = Math.Min(lo[k], Math.Min(a, b));
                        hi[k] = Math.Max(hi[k], Math.Max(a, b));
                    }
                }
            if (n.TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) Walk(c.GetInt32(), here, sc);
        }
        foreach (var i in root.GetProperty("scenes")[0].GetProperty("nodes").EnumerateArray()) Walk(i.GetInt32(), new double[3], new[] { 1.0, 1, 1 });
        double f = Interiors.FURNITURE_SCALE;
        return new FurnitureSize { w = (hi[0] - lo[0]) * f, h = (hi[1] - lo[1]) * f, d = (hi[2] - lo[2]) * f };
    }
}

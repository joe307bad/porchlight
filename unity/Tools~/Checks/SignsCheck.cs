// Shops' signs laid out on their buildings (Explore/SignLayout.cs on Explore/Facades.cs, baked from the models by
// Tools~/streets/facades.py; Rendering/Skyline.cs draws them):
//
//   dotnet run --project "unity/Tools~/Checks" -- signs [towns dir]
//
// Every building piece a sign can go on, in the starter towns and a few more, is cut and stretched as the game does
// (TownWorld.AddHouses: its split, and each of the models it might be), and its sign laid out as each mount would
// have it. Each sign: inside its own front (across and up); a fascia flat on the wall, a hair in front of it; a
// bracket's plate on the wall, nothing sticking out past it over the sign, and the sign high enough to walk under;
// none over a door; and none too big. Hardly any front goes without one. Also counted: how the old layout (fixed
// sizes from the model's bounds) came down over doors and stood off walls.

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

static class SignsCheck
{
    /// <summary>TownWorld's: how tall a floor is drawn (World.cs FLOOR_H), and the kits' ground floor (Editor/Buildings.cs STOREY).</summary>
    const double FLOOR_H = 0.95, STOREY = 0.4;

    public static int Run(string dir)
    {
        int fails = 0;
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails++;
        }
        var models = Catalog.SHOPS.Concat(Catalog.TOWERS).Concat(Catalog.INDUSTRIAL).ToList();
        var missing = models.Where(m => Facades.Of(m) == null).ToList();
        Expect(missing.Count == 0, $"every shop, tower and works model has its front baked ({string.Join(", ", missing)})");
        Expect(models.All(m => Facades.Of(m) == null || Facades.Of(m).doors.Length >= 3), "and a door in it");
        if (missing.Count > 0) return 1;

        var keys = Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f)
            .Select(f => (Path.GetFileNameWithoutExtension(f), JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString())).ToList();
        for (int i = 0; i < 3; i++) keys.Add(($"signs-{i}", $"seed=signs-{i}&width=160"));

        int fronts = 0, laid = 0, none = 0;
        var placed = new Dictionary<SignPlace, int>();
        int outside = 0, offWall = 0, overDoor = 0, plateOff = 0, blocked = 0, low = 0, big = 0;
        int oldOverDoor = 0, oldFloating = 0, oldSeen = 0;
        double widest = 0, tallest = 0, biggestBracket = 0;
        var bad = new List<string>();
        void Bad(ref int count, string what)
        {
            count++;
            if (bad.Count < 12) bad.Add(what);
        }
        foreach (var (town, key) in keys)
        {
            var (seed, gp) = TownKey.Parse(key);
            var model = Generator.Generate(seed, gp);
            var layout = Layout.Build(model);
            foreach (var house in layout.houses)
            {
                if (house.style == HouseStyle.House || house.style == HouseStyle.Church) continue;
                var shop = Storefronts.Of(model.seed, house.buildingId, 0, house.kind);
                if (shop == null) continue;
                // As AddHouses cuts and stretches it.
                int x0 = house.tiles.Min(t => t.x), y0 = house.tiles.Min(t => t.y), x1 = house.tiles.Max(t => t.x) + 1, y1 = house.tiles.Max(t => t.y) + 1;
                bool alongX = house.facing == Facing.N || house.facing == Facing.S;
                double frontage = alongX ? x1 - x0 : y1 - y0, depth = alongX ? y1 - y0 : x1 - x0;
                var candidates = house.style == HouseStyle.Office && house.floors >= 4 ? Catalog.TOWERS : Catalog.KindModels(house.style);
                bool splittable = house.style == HouseStyle.Shop || house.style == HouseStyle.Workshop || house.style == HouseStyle.Office;
                int split = splittable ? BestSplit(candidates, frontage, depth) : 1;
                double len = frontage / split;
                var likely = candidates.OrderBy(c => Cost(Facades.Of(c), len / depth, house)).Take(4).ToList();
                for (int k = 0; k < split; k++)
                {
                    if (house.kind != BuildingKind.Shop && k != 0) continue;
                    if (len < 0.5) continue;
                    int id = house.buildingId * 31 + k;
                    int side = Layout.Hash(id, 83) < 0.5 ? -1 : 1;
                    bool roof = house.floors <= 1 && house.style != HouseStyle.Office;
                    foreach (var name in likely)
                    {
                        var front = Facades.Of(name);
                        const double gap = BuildingsStage.DRAWN_INSET;
                        double sx = (len - gap * 2) / front.width, sz = (depth - gap * 2) / front.depth;
                        double sy = Math.Sqrt(sx * sz) * HeightFactor(front, Math.Sqrt(sx * sz), house);
                        var f = SignFacade.Of(front, sx, sy, sz, STOREY * sy);
                        string what = $"{town} building {house.buildingId} piece {k} ({house.style}, {house.floors} floors, {name}, {f.width:0.00}×{f.height:0.00})";
                        Old(f, shop.style.mount, side, roof, ref oldSeen, ref oldOverDoor, ref oldFloating);
                        foreach (var mount in new[] { SignMount.Fascia, SignMount.Bracket })
                        {
                            fronts++;
                            var plan = SignLayout.Lay(f, mount, side, roof);
                            placed[plan.place] = placed.TryGetValue(plan.place, out int c) ? c + 1 : 1;
                            if (plan.place == SignPlace.None) { none++; continue; }
                            laid++;
                            double eps = 1e-6, tol = f.Tolerance;
                            // Inside its own front.
                            bool inside = plan.x0 >= -f.width / 2 - eps && plan.x1 <= f.width / 2 + eps && plan.y0 >= -eps
                                && (plan.place == SignPlace.Roof ? plan.y0 >= f.height - eps && plan.z >= 0 && plan.z <= f.depth : plan.y1 <= f.height + eps);
                            if (!inside) Bad(ref outside, $"{what}: its {plan.place} sign [{plan.x0:0.00}, {plan.x1:0.00}] × [{plan.y0:0.00}, {plan.y1:0.00}] isn't inside its front");
                            // Over no door.
                            foreach (var d in f.doors)
                                if (plan.Covers(d)) Bad(ref overDoor, $"{what}: its {plan.place} sign comes down over the door [{d.x0:0.00}, {d.x1:0.00}] up to {d.y1:0.00}");
                            if (plan.place == SignPlace.Fascia)
                            {
                                // Flat on the wall, a hair in front of its front-most part.
                                var (wall, flat) = f.Wall(plan.x0, plan.x1, plan.y0, plan.y1, tol);
                                if (wall < 0 || Math.Abs(plan.z + SignLayout.FASCIA_GAP - wall) > eps || flat < SignLayout.FLAT)
                                    Bad(ref offWall, $"{what}: its fascia stands {wall - plan.z:0.000} off the wall, on {flat:P0} of it");
                                if (plan.w > Math.Min(SignLayout.FASCIA_MAX_W, SignLayout.FASCIA_SHARE * f.width) + eps || plan.h > SignLayout.FASCIA_MAX_H + eps)
                                    Bad(ref big, $"{what}: its fascia is {plan.w:0.00}×{plan.h:0.00}");
                                widest = Math.Max(widest, plan.w / f.width);
                                tallest = Math.Max(tallest, plan.h);
                            }
                            else if (plan.place == SignPlace.Bracket)
                            {
                                double s = plan.scale, ph = SignLayout.PLATE_HALF * s;
                                // Its plate on the wall: its front on the wall's face there, its back in it.
                                var (wall, flat) = f.Wall(plan.x - ph, plan.x + ph, plan.arm - SignLayout.PLATE_DOWN * s, plan.arm + SignLayout.PLATE_UP * s, tol);
                                if (wall < 0 || Math.Abs(plan.wall - wall) > eps || flat < SignLayout.FLAT)
                                    Bad(ref plateOff, $"{what}: its bracket's plate is {wall - plan.wall:0.000} off the wall, on {flat:P0} of it");
                                // Nothing sticks out past the plate over the sign's height, and the board hangs clear of the wall.
                                var (reach, _) = f.Wall(plan.x0, plan.x1, plan.y0, plan.y1, tol);
                                if (reach < plan.wall - tol || plan.z + plan.w / 2 > plan.wall - eps)
                                    Bad(ref blocked, $"{what}: something sticks out {plan.wall - reach:0.000} past its bracket's plate");
                                if (plan.y0 < SignLayout.HEADROOM - eps)
                                    Bad(ref low, $"{what}: its bracket sign comes down to {plan.y0:0.00}, too low to walk under");
                                if (s > SignLayout.BRACKET_MAX + eps || plan.w > SignLayout.BRACKET_SHARE * f.width + eps)
                                    Bad(ref big, $"{what}: its bracket sign is {plan.w:0.00}×{plan.h:0.00}");
                                biggestBracket = Math.Max(biggestBracket, plan.w);
                            }
                            else if (plan.w > SignLayout.ROOF_MAX_W + eps || plan.h > SignLayout.ROOF_MAX_H + eps || plan.w > SignLayout.FASCIA_SHARE * f.width + eps)
                                Bad(ref big, $"{what}: its rooftop sign is {plan.w:0.00}×{plan.h:0.00}");
                        }
                    }
                }
            }
        }
        foreach (var b in bad) Console.WriteLine("     " + b);
        Console.WriteLine($"     {fronts} fronts laid out: {string.Join(", ", placed.OrderBy(p => p.Key).Select(p => $"{p.Value} {p.Key}"))}");
        Expect(fronts > 1000, $"plenty of fronts to lay signs out on ({fronts})");
        Expect(outside == 0, $"every sign inside its own building's front, across and up ({outside} aren't)");
        Expect(overDoor == 0, $"no sign comes down over a door ({overDoor} do)");
        Expect(offWall == 0, $"every fascia flat on the wall, {SignLayout.FASCIA_GAP} in front of it ({offWall} aren't)");
        Expect(plateOff == 0, $"every bracket's plate on the wall ({plateOff} aren't)");
        Expect(blocked == 0, $"nothing sticks out past a bracket's plate over its sign, and its board hangs clear of the wall ({blocked})");
        Expect(low == 0, $"every bracket sign high enough to walk under ({low} aren't)");
        Expect(big == 0, $"no sign too big (fascias up to {widest:P0} of the front and {tallest:0.00} tall, bracket boards {biggestBracket:0.00} wide; {big} over)");
        Expect(none <= fronts / 50, $"hardly a front without a sign ({none} of {fronts})");
        Console.WriteLine($"     before: of {oldSeen} signs as the old layout had them, {oldOverDoor} came down over a door and {oldFloating} fascias stood more than 0.05 off the wall");
        Console.WriteLine(fails == 0 ? "signs: all ok" : $"signs: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>Skyline.AddShopSign as it was: fixed sizes from the model's bounds, at its front bound.</summary>
    static void Old(SignFacade f, SignMount mount, int side, bool roof, ref int seen, ref int overDoor, ref int floating)
    {
        if (roof) return;
        seen++;
        double len = f.width + 2 * BuildingsStage.DRAWN_INSET;
        double mountAt = Math.Min(f.storey + 0.12, f.height - 0.04);
        var plan = new SignPlan();
        if (mount == SignMount.Fascia)
        {
            double w = Math.Min(len * 0.9, 3.2), ht = Math.Min(0.4, w * 0.6), h = Math.Max(ht / 2 + 0.2, f.storey - ht * 0.15);
            plan.x0 = -w / 2; plan.x1 = w / 2; plan.y0 = h - ht / 2; plan.y1 = h + ht / 2;
            var (wall, _) = f.Wall(plan.x0, plan.x1, plan.y0, plan.y1, f.Tolerance);
            if (wall - (-0.025) > 0.05) floating++;
        }
        else
        {
            double x = side * (len / 2 - 0.16);
            plan.x0 = x - 0.05; plan.x1 = x + 0.05; plan.y0 = mountAt - SignLayout.ARM_DOWN * 0.6; plan.y1 = mountAt + SignLayout.ARM_UP * 0.6;
        }
        if (f.doors.Any(d => plan.Covers(d))) overDoor++;
    }

    static int BestSplit(string[] candidates, double frontage, double depth)
    {
        int best = 1;
        double bestCost = double.PositiveInfinity;
        for (int n = 1; n <= 4; n++)
        {
            double len = frontage / n;
            if (n > 1 && len < 1.8) break;
            double fit = candidates.Min(c => AspectMiss(Facades.Of(c), len / depth));
            double cost = fit + (n - 1) * 0.12;
            if (cost < bestCost)
            {
                bestCost = cost;
                best = n;
            }
        }
        return best;
    }

    static double AspectMiss(Facades.Front m, double wanted) => Math.Abs(Math.Log(m.width / m.depth / wanted));

    static double Cost(Facades.Front m, double aspect, House house)
    {
        double tall = m.height / Math.Sqrt(m.width * m.depth);
        return AspectMiss(m, aspect) + Math.Abs(tall - (0.45 + house.floors * 0.22)) * 0.3;
    }

    static double HeightFactor(Facades.Front m, double scale, House house)
    {
        double natural = m.height * scale;
        double wanted = house.floors * FLOOR_H + 0.4;
        double most = house.floors > 5 ? 4 : 1.35;
        return Math.Min(most, Math.Max(0.75, wanted / natural));
    }
}

// An editor's buildings and junctions (Skeleton.buildings, Skeleton.junctions' slips; docs/street-editor.md §14),
// in each starter town, every stage checked:
//
//   dotnet run -c Release --project "unity/Tools~/Checks" -- buildingedits [server/towns]
//
// - Houses and shops taken away are gone (and nothing else), one made a shop is a shop, and a school can't be
//   changed or taken away (nor a corner store: the neighbourhood's).
// - A shop named and given a trade is called that by the town's life (what Manage and the game show) and by its
//   storefront; a building made a favourite is among the town's favourites.
// - Its block regenerated (other streets, other buildings), the name and the favourite are still the town's, on the
//   nearest building of their kind.
// - A slip road asked for at a corner is laid there, or the town says why not; the skeleton reads back as written.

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

static class BuildingEditsCheck
{
    public static int Run(string dir)
    {
        int fails = 0;
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails++;
        }
        static Vec2 Mid(Building b) => Geo.PolygonCentroid(b.footprint);
        int slipsAsked = 0, slipsLaid = 0, slipsSaid = 0;
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
        {
            string town = Path.GetFileNameWithoutExtension(f);
            var key = JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString();
            var (seed, p) = TownKey.Parse(key);
            var before = Generator.Generate(seed, p);
            var houses = before.buildings.Where(b => b.kind == BuildingKind.House).ToList();
            // (Not a corner store: the neighbourhood's, which an editor can rename but not change.)
            var shops = before.buildings.Where(b => b.kind == BuildingKind.Shop && !before.services.cornerStores.Contains(b.id)).ToList();
            if (houses.Count < 4 || shops.Count < 2) { Console.WriteLine($"     {town}: too few houses or shops to edit"); continue; }
            var gone = new[] { houses[0], houses[houses.Count / 2], shops[shops.Count - 1] };
            var madeShop = houses[houses.Count / 3];
            var named = shops[0];
            var fav = houses[houses.Count - 1];
            var school = before.buildings.FirstOrDefault(b => b.kind == BuildingKind.School);

            var sk = new Skeleton();
            foreach (var b in gone) sk.buildings.Add(new BuildingOverride { at = Mid(b), removed = true });
            sk.buildings.Add(new BuildingOverride { at = Mid(madeShop), kind = BuildingKind.Shop });
            sk.buildings.Add(new BuildingOverride { at = Mid(named), name = "Joe's Place", trade = "Books" });
            sk.buildings.Add(new BuildingOverride { at = Mid(fav), favorite = true, name = "Grandma's" });
            if (school != null) sk.buildings.Add(new BuildingOverride { at = Mid(school), removed = true });
            // A slip road at every corner of the busiest few signalled crossroads (grown on its own: a slip road takes
            // houses off its corner).
            var skJ = new Skeleton();
            var design = before.design;
            var crossings = design == null ? new List<NodeDesign>() : design.nodes.Where(n => n.control == DesignControl.Signal && n.form == JunctionForm.Plain).OrderByDescending(n => n.entering).Take(2).ToList();
            foreach (var nd in crossings)
            {
                var at = before.roads.nodes[nd.node].at;
                var jo = new JunctionOverride { at = at, control = "signal" };
                foreach (var e in before.roads.edges.Where(e => e.from == nd.node || e.to == nd.node))
                {
                    var pts = new List<Vec2>(e.points);
                    if (e.from != nd.node) pts.Reverse();
                    var ahead = Geo.PolylinePointAt(pts, Math.Min(1.5, Geo.PolylineLength(pts) / 2));
                    jo.slips.Add(Math.Atan2(ahead.y - pts[0].y, ahead.x - pts[0].x) * 180 / Math.PI);
                }
                skJ.junctions.Add(jo);
            }
            var back = Skeleton.FromJson(sk.ToJson());
            var backJ = Skeleton.FromJson(skJ.ToJson());
            Expect(back.ToJson() == sk.ToJson() && back.buildings.Count == sk.buildings.Count && backJ.ToJson() == skJ.ToJson() && backJ.junctions.Sum(j => j.slips.Count) == skJ.junctions.Sum(j => j.slips.Count), $"{town}: the skeletons read back as written");

            var q = p.Clone();
            q.skeleton = back;
            TownModel after;
            try { after = Generator.Generate(seed, q, check: true); }
            catch (InvariantException e) { Expect(false, $"{town}: grows with the edits, every stage checked ({e.Message})"); continue; }
            Expect(true, $"{town}: grows with the edits, every stage checked");
            bool At(TownModel m, Vec2 at, BuildingKind? kind) => m.buildings.Any(b => Geo.Dist(Mid(b), at) <= 1.0 && (kind == null || b.kind == kind));
            Expect(gone.All(b => !At(after, Mid(b), null)), $"{town}: the buildings taken away are gone");
            Expect(after.buildings.Count == before.buildings.Count - gone.Length, $"{town}: and nothing else ({before.buildings.Count} → {after.buildings.Count})");
            Expect(At(after, Mid(madeShop), BuildingKind.Shop), $"{town}: the house made a shop is a shop");
            if (school != null) Expect(At(after, Mid(school), BuildingKind.School), $"{town}: the school can't be taken away");
            var corner = before.services.cornerStores.Count > 0 ? before.buildings[before.services.cornerStores[0]] : null;
            if (corner != null)
            {
                var q3 = p.Clone();
                var sk3 = new Skeleton();
                sk3.buildings.Add(new BuildingOverride { at = Mid(corner), removed = true });
                q3.skeleton = sk3;
                Expect(At(Generator.Generate(seed, q3, check: true), Mid(corner), BuildingKind.Shop), $"{town}: nor a corner store");
            }

            // What the town's life calls them (Manage, the game's tags and signs), and its favourites.
            var layout = Layout.Build(after);
            var life = new TownLife(after, layout, Zoning.Plan(after, layout), new LifeOptions { vans = false, services = false });
            var namedNow = after.buildings.First(b => Geo.Dist(Mid(b), Mid(named)) <= 1.0);
            Expect(life.BusinessName(namedNow.id) == "Joe's Place", $"{town}: the shop named is called that by the town ({life.BusinessName(namedNow.id)})");
            var about = life.AboutBuilding(namedNow.id);
            Expect(about != null && (string)about["name"] == "Joe's Place" && (string)about["trade"] == "Books" && (bool)about["named"], $"{town}: Manage's building: its name, its trade, named");
            var favs = BuildingEdits.Favorites(after);
            Expect(favs.Any(x => x.name == "Grandma's" && Geo.Dist(Mid(after.buildings[x.building]), Mid(fav)) <= 1.0), $"{town}: the favourite among the town's favourites");

            // Their blocks regenerated: the name and the favourite still the town's, near where they were.
            var sk2 = Skeleton.FromJson(back.ToJson());
            var blocks = new[] { named, fav }.Select(b => after.blocks[after.lots.First(l => l.id == after.buildings.First(x => Geo.Dist(Mid(x), Mid(b)) <= 1.0).lotId).blockId].polygon).ToList();
            sk2.regions.Add(new SkeletonRegion { blocks = blocks, salt = 4242, want = new RegionWant() });
            sk2.parks = LandStage.MoreParkMiddles(before);
            var q2 = p.Clone();
            q2.skeleton = sk2;
            TownModel regen;
            try { regen = Generator.Generate(seed, q2, check: true); }
            catch (InvariantException e) { Expect(false, $"{town}: regenerated round them, every stage checked ({e.Message})"); continue; }
            var names2 = BuildingEdits.NamesOf(regen);
            var favs2 = BuildingEdits.Favorites(regen);
            var joe = names2.FirstOrDefault(kv => kv.Value.name == "Joe's Place");
            Expect(joe.Value.name != null && regen.buildings[joe.Key].kind == BuildingKind.Shop && Geo.Dist(Mid(regen.buildings[joe.Key]), Mid(named)) < BuildingEdits.REMATCH_REACH,
                $"{town}: its block made again, the named shop is still a shop of that name, {(joe.Value.name != null ? Geo.Dist(Mid(regen.buildings[joe.Key]), Mid(named)) : -1):0.0} tiles from where it was");
            Expect(favs2.Any(x => x.name == "Grandma's"), $"{town}: and the favourite still a favourite");

            // The slips asked for: laid, or the town said why not.
            var qJ = p.Clone();
            qJ.skeleton = backJ;
            var slipped = Generator.Generate(seed, qJ, check: true);
            if (slipped.design != null)
                foreach (var jo in backJ.junctions)
                {
                    int node = slipped.roads.nodes.FindIndex(n => Geo.Dist(n.at, jo.at) <= 1.5);
                    var nd = node >= 0 ? slipped.design.Node(node) : null;
                    slipsAsked += jo.slips.Count;
                    slipsLaid += nd?.slips.Count ?? 0;
                    slipsSaid += slipped.design.notes.Count(n => Geo.Dist(n.at, jo.at) <= 1.5 && n.text.StartsWith("No room for a slip road"));
                }
        }
        Console.WriteLine($"     slip roads asked for {slipsAsked}: laid {slipsLaid}, no room said {slipsSaid}");
        Expect(slipsAsked == 0 || slipsLaid > 0, "some slip roads asked for are laid");
        Expect(slipsLaid + slipsSaid >= slipsAsked, "every slip road asked for is laid, or the town says why not");
        Console.WriteLine(fails == 0 ? "buildingedits: all ok" : $"buildingedits: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }
}

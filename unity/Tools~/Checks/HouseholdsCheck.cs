// How crowded each starter town's homes are, and where its people live (docs/downtowns.md): people a household,
// households a home, people a home in houses and in flats, the share of residents downtown (T5/T6), and the
// buildings by transect zone. Fails a town whose homes hold more than one household, whose households stray from
// the Census's size, or (a big town) whose people aren't mostly downtown or whose population has moved more than
// a tenth from what it was before downtowns (the towns aren't meant to grow or shrink, only to be housed properly).
//
//   dotnet run --project "unity/Tools~/Checks" -c Release -- households [towns dir]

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

static class HouseholdsCheck
{
    /// <summary>
    /// The big towns' residents before downtowns (three households a home, PR #36's report): the population each
    /// is held to. Juniper Falls is a village of houses; with a household a house it's smaller, and that's right.
    /// </summary>
    static readonly Dictionary<string, int> BEFORE = new Dictionary<string, int>
    {
        ["porchlight"] = 15567,
        ["ember-crossing"] = 15033,
        ["lanternport"] = 3509,
    };

    public static int Run(string dir)
    {
        int fails = 0;
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails++;
        }
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            var life = TrafficDay.Make(JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString());
            var z = life.zoning;
            var m = life.model;
            var hs = life.households;
            var residents = life.people.Where(p => !p.home.border).ToList();
            var perBuilding = residents.GroupBy(p => p.home.id).ToDictionary(g => g.Key, g => g.Count());
            var householdsIn = new Dictionary<int, int>();
            foreach (var h in hs)
            {
                int b = life.people[h.members[0]].home.id;
                householdsIn[b] = householdsIn.GetValueOrDefault(b) + 1;
            }
            Transect Zone(ZonedBuilding b) => TownPlan.TransectAt(m, new Vec2((b.x0 + b.x1) / 2.0, (b.y0 + b.y1) / 2.0));
            var withHomes = z.buildings.Where(b => b.homes > 0).ToList();
            var houses = withHomes.Where(b => b.homes == 1).ToList();
            var flats = withHomes.Where(b => b.homes > 1).ToList();
            int People(IEnumerable<ZonedBuilding> bs) => bs.Sum(b => perBuilding.GetValueOrDefault(b.buildingId));
            int members = hs.Sum(h => h.members.Count);
            double size = hs.Count == 0 ? 0 : members / (double)hs.Count;
            double perHome = z.homes == 0 ? 0 : hs.Count / (double)z.homes;
            double inHouse = houses.Count == 0 ? 0 : People(houses) / (double)houses.Count;
            double inFlat = flats.Count == 0 ? 0 : People(flats) / (double)flats.Sum(b => b.homes);
            int downtown = People(withHomes.Where(b => Zone(b) >= Transect.T5));
            double share = residents.Count == 0 ? 0 : downtown / (double)residents.Count;
            int crowdedMost = withHomes.Count == 0 ? 0 : withHomes.Max(b => householdsIn.GetValueOrDefault(b.buildingId) - b.homes);

            Console.WriteLine($"     {name}: {residents.Count} residents in {hs.Count} households and {z.homes} homes; {size:0.00} people a household, {perHome:0.00} households a home; " +
                $"{inHouse:0.0} people a house, {inFlat:0.0} a flat; {100 * share:0}% downtown");
            foreach (var g in withHomes.GroupBy(b => (Zone(b), b.homes > 1)).OrderBy(g => g.Key.Item1).ThenBy(g => g.Key.Item2))
                Console.WriteLine($"       {g.Key.Item1} {(g.Key.Item2 ? "flats " : "houses")}: {g.Count(),5} buildings, {g.Sum(b => b.homes),5} homes, {People(g),6} people ({100.0 * People(g) / Math.Max(1, residents.Count):0}%), floors {g.Average(b => b.floors):0.0} avg {g.Max(b => b.floors)} max, footprint {g.Average(b => (b.x1 - b.x0) * (b.y1 - b.y0)):0} tiles");
            foreach (var g in z.buildings.Where(b => b.zone == Porchlight.Explore.Zone.Office).GroupBy(Zone).OrderBy(g => g.Key))
                Console.WriteLine($"       {g.Key} offices: {g.Count(),5} buildings, {g.Sum(b => b.jobs),5} jobs, floors {g.Average(b => b.floors):0.0} avg {g.Max(b => b.floors)} max");

            Expect(hs.Count > 0 && size >= 2.0 && size <= 2.6, $"{name}: households average 2.0-2.6 people ({size:0.00})");
            Expect(crowdedMost <= 0, $"{name}: no building has more households than homes (worst {crowdedMost} over)");
            Expect(houses.Count == 0 || inHouse <= 3.2, $"{name}: a house holds one household, about 2.6 people ({inHouse:0.0})");
            Expect(flats.Count == 0 || inFlat <= 2.6, $"{name}: a flat holds one household, about 1.9 people ({inFlat:0.0})");
            if (BEFORE.TryGetValue(name, out int before))
            {
                Expect(Math.Abs(residents.Count - before) <= before / 10, $"{name}: about as many people as before downtowns ({residents.Count} against {before})");
                Expect(share >= 0.5, $"{name}: at least half its people live downtown, in T5/T6 ({100 * share:0}%)");
            }
        }
        Console.WriteLine(fails == 0 ? "households: all ok" : $"households: {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}

// The web build has no threads: a town ahead is grown and built a share at a
// time between frames (CountyDrive), and a share that takes too long is a frame
// that stalls, which at speed between towns is the car jumping. This drives
// every space of the county the way the web build does and checks:
//
//   - no share of the work is long (every town grown, its layout, its signposts,
//     its traffic; every road space): longer than `limit` ms here fails;
//   - a share at a time makes exactly what all at once does (Fingerprint).
//
//   dotnet run --project "unity/Tools~/Checks" -- hitches [limit-ms] [show-ms]

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Porchlight.County;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Gen;
using Porchlight.Model;

static class Hitches
{
    /// <summary>
    /// The longest a share may take here (ms). Generous for a busy CI machine: before the work was split,
    /// Porchlight's streets were one 870 ms share, its buildings 590 and its layout 400.
    /// </summary>
    const double LIMIT = 100;
    /// <summary>Each space built this many times, each share's quickest kept.</summary>
    const int RUNS = 3;

    public static int Run(double limit = LIMIT, double show = 20)
    {
        // Your own towns too, up north (their highways are the county's longest roads), one of them a 256-tile town
        // of towers like a player's own (beta, 18 December 2026).
        var placed = CountyCheck.PublicTowns();
        placed.Add(new PlacedTown { place = Place.Mine1, name = "Mine one", key = "seed=mine-one&width=160&height=160&waterFraction=0.08&townRadius=0.45&roadDensity=0.8&buildingDensity=0.8", width = 160, height = 160 });
        placed.Add(new PlacedTown { place = Place.Mine2, name = "Mine two", key = "seed=mine-two&width=256&height=256&townRadius=0.5&roadDensity=1&buildingDensity=1", width = 256, height = 256 });
        placed.Add(new PlacedTown { place = Place.Mine3, name = "Mine three", key = "seed=mine-three&width=256&height=256&noiseScale=16&waterFraction=0&riverCount=0&townRadius=0.5&roadDensity=1&irregularity=1&streetWidth=0.5&culDeSacs=0&deadEndReach=1&buildingDensity=1&innerCity=0&downtown=0.85&towerFloors=16&towerShare=1&driveways=0&gardens=0", width = 256, height = 256 });
        var map = CountyMap.Build(placed, "acct");
        int failed = 0;
        double worstAll = 0;
        var sw = new Stopwatch();
        foreach (var s in map.spaces)
        {
            // Built a few times over, each share timed: its quickest. A pause for the garbage collector (or anything
            // else the machine's doing) lands on one share one time, not the same share every time; a long share is long each time.
            List<(string what, double ms)> times = null;
            TownModel m = null;
            IsoLayout layout = null;
            List<Signpost> signs = null;
            Traffic traffic = null;
            for (int run = 0; run < RUNS; run++)
            {
                var these = new List<(string, double)>();
                void Each(IEnumerable<string> steps, string what)
                {
                    using var e = steps.GetEnumerator();
                    while (true)
                    {
                        sw.Restart();
                        bool more = e.MoveNext();
                        these.Add(($"{what}{(more ? e.Current : "(end)")}", sw.Elapsed.TotalMilliseconds));
                        if (!more) break;
                    }
                }
                // Grown (or, a road space, built), as the web build does.
                if (s.kind == SpaceKind.Town)
                {
                    var (seed, p) = Program.ParseKey(s.townKey);
                    Each(Generator.GenerateSteps(seed, p, x => m = x), "");
                }
                else Each(RoadSpaces.BuildSteps(map, s, x => m = x), "road ");
                Each(Layout.BuildSteps(m, l => layout = l), "layout");
                sw.Restart();
                var names = StreetNaming.Name(m, layout.roads);
                these.Add(("names", sw.Elapsed.TotalMilliseconds));
                Each(Signs.PlanSteps(m, layout, names, x => signs = x), "signs");
                Each(Parks.PlanSteps(m, layout, x => { }), "parks");
                // The streets' markings, as TownWorld's roads part plans them (World.STREETS_A_PART streets a share): a
                // highway is one street, all in one share, and over every point of its edge lines that was 1.5 s on the web.
                Each(Markings.PlanSteps(m, layout, new List<Mark>(), 64), "marks");
                // A town's traffic, as the web build makes it (its life a part at a time: StreetLife.NewTrafficSteps).
                if (s.kind == SpaceKind.Town && !m.IsRoad)
                    Each(Traffic.Steps(m, layout, new Rng($"{m.seed}::traffic"), Catalog.PickCarModel, t => traffic = t), "traffic ");
                if (times == null) times = these;
                else for (int i = 0; i < times.Count && i < these.Count; i++) times[i] = (times[i].what, Math.Min(times[i].ms, these[i].Item2));
            }
            double worst = times.Max(t => t.ms), total = times.Sum(t => t.ms);
            var slow = times.Where(t => t.ms >= show).Select(t => $"{t.what} {t.ms:0}").ToList();

            // The same as all at once.
            var whole = s.kind == SpaceKind.Town ? Generate(s.townKey) : RoadSpaces.Build(map, s);
            var wholeLayout = Layout.Build(whole);
            var wholeSigns = Signs.Plan(whole, wholeLayout, StreetNaming.Name(whole, wholeLayout.roads));
            var differs = new List<string>();
            if (Fingerprint.Of(m) != Fingerprint.Of(whole)) differs.Add("town");
            if (Fingerprint.Of(layout) != Fingerprint.Of(wholeLayout)) differs.Add("layout");
            if (Fingerprint.Of(signs) != Fingerprint.Of(wholeSigns)) differs.Add("signposts");
            if (traffic != null)
            {
                var wholeTraffic = new Traffic(whole, wholeLayout, null, new Rng($"{whole.seed}::traffic"), Catalog.PickCarModel);
                if (Life(traffic) != Life(wholeTraffic)) differs.Add("traffic");
            }

            bool ok = worst <= limit && differs.Count == 0;
            if (!ok) failed++;
            worstAll = Math.Max(worstAll, worst);
            string why = differs.Count > 0 ? $" a share at a time makes a different {string.Join(", ", differs)}" : "";
            Console.WriteLine($"{(ok ? "ok" : "FAIL")} {s.kind} {s.name}: {total:0} ms in all, longest share {worst:0} ms{why}{(slow.Count > 0 ? "; over " + show + " ms: " + string.Join(", ", slow) : "")}");
        }
        Console.WriteLine($"{map.spaces.Count - failed}/{map.spaces.Count} spaces ok; the longest share anywhere {worstAll:0} ms (limit {limit:0} ms)");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>A traffic's life, started at a set moment and run on a little: where everyone and every car is.</summary>
    static string Life(Traffic t)
    {
        const long AT = 1_797_000_000_000;
        t.StartAt(AT);
        var none = new List<Vec2>();
        for (int i = 0; i < 50; i++) t.Update(0.1, none);
        var sb = new System.Text.StringBuilder();
        sb.Append(t.life.handled).Append('|').Append(t.life.Pending).Append('|').Append(t.life.people.Count).Append('|');
        foreach (var p in t.life.carSlots) sb.Append(p.who).Append(',').Append(p.x.ToString("R")).Append(',').Append(p.y.ToString("R")).Append(';');
        foreach (var p in t.life.personSlots) sb.Append(p.who).Append(',').Append(p.x.ToString("R")).Append(';');
        return sb.ToString();
    }

    static TownModel Generate(string key)
    {
        var (seed, p) = Program.ParseKey(key);
        return Generator.Generate(seed, p);
    }
}

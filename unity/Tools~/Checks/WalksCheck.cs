// Everyone out on foot has a purpose (no wanderers): a stroll is a Walk in someone's day (People.cs, TownLife.Walk).
// One weekday in each town, from 6 am to 10 pm, watched every ten minutes: some people go for walks; every walk
// is on foot, to somewhere a few streets from home and back; nearly every one gets there; and the walker's next
// trip is home. The game's townsfolk are all the life's people (TownLife.Wanderers is gone).
//
//   dotnet run --project "unity/Tools~/Checks" -c Release -- walks [towns dir]

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Core;
using Porchlight.Life;

static class WalksCheck
{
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
            string town = Path.GetFileNameWithoutExtension(f);
            string key = JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString();
            var life = TrafficDay.Make(key);
            long six = TownClock.At(TownClock.DayOf(TrafficDay.Morning), 6 * TownClock.HOUR);
            life.Start(six);
            // The walks planned for today: each a Walk, then home.
            int planned = 0, thenHome = 0;
            foreach (var p in life.people)
                for (int i = 0; i < p.plan.Count; i++)
                    if (p.plan[i].purpose == Purpose.Walk)
                    {
                        planned++;
                        if (i + 1 < p.plan.Count && p.plan[i + 1].purpose == Purpose.Home && p.plan[i + 1].to.Same(p.home)) thenHome++;
                    }
            Expect(planned > 0, $"{town}: some people plan a walk today ({planned})");
            Expect(thenHome == planned, $"{town}: and every walk is followed by the way home ({thenHome} of {planned})");
            var walks = new Dictionary<int, TripMade>();
            int offFoot = 0, outOfTown = 0;
            for (long t = six; t <= six + 16 * TownClock.HOUR; t += 10 * TownClock.MINUTE)
            {
                life.RunUntil(t);
                foreach (var p in life.people)
                {
                    if (p.trip != null && p.trip.purpose == Purpose.Walk)
                    {
                        if (!walks.ContainsKey(p.trip.id))
                        {
                            if (p.trip.mode != Mode.Walk || !p.trip.legs.All(l => l.kind == LegKind.Walk)) offFoot++;
                            if (p.trip.from.border || p.trip.to.border) outOfTown++;
                        }
                        walks[p.trip.id] = TripMade.Of(p.trip);
                    }
                    if (p.recent != null) foreach (var r in p.recent) if (r.purpose == Purpose.Walk) walks[r.id] = r;
                }
            }
            var all = walks.Values.ToList();
            Expect(all.Count > 0, $"{town}: people go for walks ({all.Count} set off)");
            Expect(offFoot == 0 && all.All(w => w.mode == Mode.Walk), $"{town}: every walk is on foot, never by car or bus ({offFoot + all.Count(w => w.mode != Mode.Walk)} not)");
            Expect(outOfTown == 0 && all.All(w => !w.to.border), $"{town}: and stays in town");
            var done = all.Where(w => w.ended >= 0).ToList();
            int made = done.Count(w => w.made);
            Expect(done.Count == 0 || made >= done.Count * 0.95, $"{town}: nearly every walk gets there ({made} of {done.Count} ended)");
        }
        Console.WriteLine(fails == 0 ? "walks: all ok" : $"walks: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }
}

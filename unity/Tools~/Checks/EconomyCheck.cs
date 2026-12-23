// The town's money, goods and prices (Life/Economy.cs, docs/economy.md).
//
// First its books alone, for a year: each day everyone's plan is made as the town
// makes it and every trip in it taken as made at once, with no streets between, so
// a year takes seconds. Money's never made or lost (every account adds up to
// nothing, every night), no household's in debt, shelves aren't left empty, prices
// neither run away nor collapse, no shop takes over the town or is starved of
// it, few shops are sold on, and the same year comes out the same twice.
//
// Then a day and a half of the town itself, streets and all: the vans bring the
// shops their orders, a plan drawn up again after the prices change is the plan
// they had, and the books are carried on when the town's life is started again.
//
//   dotnet run --project "unity/Tools~/Checks" -c Release -- economy [towns dir] [town, or "all"] [days]

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Life;

static class EconomyCheck
{
    /// <summary>At most this share of purchases may find too little on the shelf.</summary>
    const double MOST_WITHOUT = 0.05;
    /// <summary>The price index stays within this much of 100 all year.</summary>
    const double MOST_DRIFT = 15;
    /// <summary>The middle household's money stays between these many days of what it opened with, as a share.</summary>
    const double LEAST_PURSE = 0.5, MOST_PURSE = 2;
    /// <summary>In a year, at most this share of shops sold on.</summary>
    const double MOST_SOLD_ON = 0.1;
    /// <summary>The biggest shop's share of the town's trade grows by at most this many times.</summary>
    const double MOST_GROWN = 2;
    /// <summary>At least this share of deliveries come by van.</summary>
    const double LEAST_BY_VAN = 0.9;

    static int fails;

    static void Expect(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) fails++;
    }

    public static int Run(string dir, string town, int days)
    {
        fails = 0;
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            if (town != "all" && name != town) continue;
            string key = JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString();
            var a = Books(name, key, days, true);
            if (town != "all" || name == "juniper-falls") Expect(a == Books(name, key, days, false), $"{name}: the same year twice");
            if (town != "all" || name == "juniper-falls" || name == "lanternport") Streets(name, key);
        }
        Console.WriteLine(fails == 0 ? "economy: all ok" : $"economy: {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    static string Books(string name, string key, int days, bool say)
    {
        var options = new LifeOptions { vans = false, services = false, buses = false };
        var life = TrafficDay.Make(key, options);
        long first = TownClock.DayOf(TrafficDay.Morning);
        life.Begin(TownClock.At(first, 0) + options.warmup);
        var e = life.economy;
        var sw = Stopwatch.StartNew();
        long bought = 0, without = 0, soldOn = 0, dearer = 0, cheaper = 0, unbalanced = 0, inDebt = 0, badStock = 0;
        double low = 100, high = 100, purse0 = Middle(e.purse), purseLow = purse0, purseHigh = purse0;
        double top0 = e.shops.Max(s => s.forecast) / e.shops.Sum(s => s.forecast);
        var trips = new List<(long at, int who, Planned to)>();
        for (int d = 0; d < days; d++)
        {
            long day = first + d;
            trips.Clear();
            foreach (var p in life.people) foreach (var t in life.PlanOf(p, day)) trips.Add((t.depart, p.id, t));
            trips.Sort((x, y) => x.at != y.at ? x.at.CompareTo(y.at) : x.who.CompareTo(y.who));
            foreach (var (at, who, t) in trips)
            {
                var p = life.people[who];
                if (t.purpose == Purpose.Work && t.to.Same(p.work)) e.Worked(p, day);
                else if (!t.to.border) e.Arrived(p, t.to.id, t.purpose, TownClock.At(day, at));
            }
            e.Close(life, life.Day(day), TownClock.At(day + 1, 0) - 1);
            var y = e.last;
            bought += y.purchases;
            without += y.wentWithout;
            soldOn += y.soldOn;
            dearer += y.dearer;
            cheaper += y.cheaper;
            if (e.Sum != 0) unbalanced++;
            inDebt += e.purse.Count(c => c < 0);
            badStock += e.shops.Count(s => s.stock < 0 || s.onOrder != e.waiting.Where(o => o.shop == s).Sum(o => o.units));
            low = Math.Min(low, e.PriceIndex);
            high = Math.Max(high, e.PriceIndex);
            double m = Middle(e.purse);
            purseLow = Math.Min(purseLow, m);
            purseHigh = Math.Max(purseHigh, m);
            if (say && (d < 3 || d % 91 == 90))
                Console.WriteLine($"     {name} day {d + 1}: wages ${y.wages / 100:N0}, sales ${y.sales / 100:N0} in {y.purchases:N0} ({y.wentWithout} short), visitors ${y.visitors / 100:N0}, exports ${y.exports / 100:N0}, taxes ${y.taxes / 100:N0} grant ${y.grant / 100:N0}, {y.deliveries} deliveries; prices {e.PriceIndex:0.0} ({e.shops.Min(s => s.price)}-{e.shops.Max(s => s.price)}¢), middle household ${m / 100:N0}, draw {e.shops.Min(s => s.draw):0.00}-{e.shops.Max(s => s.draw):0.00}");
        }
        string end = $"{e.beyond}|{string.Join(",", e.purse)}|{string.Join(",", e.shops.Select(s => $"{s.cash}:{s.price}:{s.stock}"))}";
        if (!say) return end;
        double top = e.shops.Max(s => s.forecast) / e.shops.Sum(s => s.forecast);
        Console.WriteLine($"     {name}: {days} days in {sw.ElapsedMilliseconds} ms; {e.shops.Count} shops, {e.purse.Length} households, {bought:N0} purchases, {dearer} prices up and {cheaper} down");
        Expect(unbalanced == 0, $"{name}: every account adds up to nothing, every night");
        Expect(inDebt == 0, $"{name}: no household in debt");
        Expect(badStock == 0, $"{name}: no shelf below empty, and what's on order is what's coming");
        Expect(without <= bought * MOST_WITHOUT, $"{name}: {100.0 * without / Math.Max(1, bought):0.0}% of purchases found too little on the shelf (at most {100 * MOST_WITHOUT}%)");
        Expect(low >= 100 - MOST_DRIFT && high <= 100 + MOST_DRIFT, $"{name}: prices between {low:0.0} and {high:0.0} of 100 all year (within {MOST_DRIFT})");
        Expect(dearer > 0 && cheaper > 0, $"{name}: prices go both ways");
        Expect(purseLow >= purse0 * LEAST_PURSE && purseHigh <= purse0 * MOST_PURSE, $"{name}: the middle household has ${purseLow / 100:N0} to ${purseHigh / 100:N0} (opened with ${purse0 / 100:N0})");
        Expect(soldOn <= Math.Max(1, e.shops.Count * MOST_SOLD_ON), $"{name}: {soldOn} of {e.shops.Count} shops sold on");
        Expect(top <= top0 * MOST_GROWN, $"{name}: the biggest shop has {100 * top:0.0}% of the town's trade (it was opened with {100 * top0:0.0}%)");
        return end;
    }

    static void Streets(string name, string key)
    {
        var life = TrafficDay.Make(key, new LifeOptions());
        long day = TownClock.DayOf(TrafficDay.Morning);
        life.Start(TownClock.At(day, 5 * TownClock.HOUR));
        var e = life.economy;
        life.RunUntil(TownClock.At(day, 22 * TownClock.HOUR));
        var tomorrow = life.people.Where((p, i) => i % 7 == 0).ToDictionary(p => p.id, p => Said(life.PlanOf(p, day + 1)));
        long sum = e.Sum;
        life.RunUntil(TownClock.At(day + 1, 18 * TownClock.HOUR));
        var y = e.last;
        var t = e.today;
        int all = y.deliveries + t.deliveries, van = y.byVan + t.byVan;
        Console.WriteLine($"     {name}, on its streets: wages ${y.wages / 100:N0}, sales ${y.sales / 100:N0} in {y.purchases:N0} ({y.wentWithout} short); {all} deliveries in two days, {van} by van, {e.waiting.Count} waiting, {e.carried.Count} aboard");
        Expect(sum == 0 && e.Sum == 0, $"{name}: on its streets too, every account adds up to nothing");
        Expect(all > 0 && van >= all * LEAST_BY_VAN, $"{name}: vans bring the shops their orders ({van} of {all})");
        Expect(e.carried.Count == life.vans.Count(v => v.order != null), $"{name}: each order aboard is on one van");
        Expect(tomorrow.All(kv => Said(life.PlanOf(life.people[kv.Key], day + 1)) == kv.Value), $"{name}: a plan drawn up again after the night's prices is the plan they had");

        // Started again (it fell behind its clock): the same books, nothing lost off the vans.
        long had = e.purse.Sum();
        int coming = e.waiting.Count + e.carried.Count;
        var again = TrafficDay.Make(key, new LifeOptions());
        again.KeepBooks(life);
        again.Begin(life.Now + 30 * TownClock.MINUTE);
        Expect(again.economy == e && e.Sum == 0 && Math.Abs(e.purse.Sum() - had) < had / 10 && e.waiting.Count == coming && e.carried.Count == 0, $"{name}: started again, it carries on its books");
    }

    static string Said(List<Planned> plan) => string.Join(";", plan.Select(p => $"{p.depart}>{p.to}"));

    static double Middle(long[] purses)
    {
        var s = (long[])purses.Clone();
        Array.Sort(s);
        return s.Length == 0 ? 0 : s[s.Length / 2];
    }
}

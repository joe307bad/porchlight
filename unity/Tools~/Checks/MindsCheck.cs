// Possession's side of the sim (Life/Minds.cs, docs/possession-contract.md): the
// search finds everyone it should, a mind has what the chat draws on, and each act a
// partner can be asked to do does what it says, is refused when it can't be done,
// and leaves the books summing to nothing.
//
//   dotnet run --project "unity/Tools~/Checks" -c Release -- minds [towns dir] [town]

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Life;

static class MindsCheck
{
    static int fails;

    static void Expect(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) fails++;
    }

    static bool Ok(Dictionary<string, object> r) => r != null && r["ok"] is bool b && b;

    public static int Run(string dir, string town)
    {
        fails = 0;
        string key = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, town + ".json"))).RootElement.GetProperty("key").GetString();
        var life = TrafficDay.Make(key, new LifeOptions());
        long day = TownClock.DayOf(TrafficDay.Morning);
        life.Start(TownClock.At(day, 5 * TownClock.HOUR));
        life.RunUntil(TownClock.At(day, 11 * TownClock.HOUR));
        var e = life.economy;

        // The search.
        int residents = life.people.Count(p => p.household >= 0);
        int Total(PeopleQuery q) => (int)life.People(q, null)["total"];
        Expect(Total(new PeopleQuery()) == residents, $"{town}: the search finds all {residents} residents");
        int women = Total(new PeopleQuery { gender = "woman" }), men = Total(new PeopleQuery { gender = "man" }), nb = Total(new PeopleQuery { gender = "nonbinary" });
        Expect(women + men + nb == residents && nb < residents * 0.05 && Math.Abs(women - men) < residents * 0.1, $"{town}: {women} women, {men} men, {nb} non-binary");
        Expect(Total(new PeopleQuery { work = "working" }) + Total(new PeopleQuery { work = "home" }) + Total(new PeopleQuery { work = "none" }) + Total(new PeopleQuery { work = "retired" }) + Total(new PeopleQuery { work = "student" }) == residents, $"{town}: every resident has one kind of work");
        var page = (List<Dictionary<string, object>>)life.People(new PeopleQuery { sort = "age", limit = 5 }, null)["people"];
        Expect(page.Count == 5 && (int)page[0]["age"] <= (int)page[4]["age"], $"{town}: sorted by age, a page at a time");
        Expect(PersonNames.GenderOf(life.seed, 3) == PersonNames.GenderOf(life.seed, 3), $"{town}: gender is the same every time it's asked");

        // A mind.
        var worker = life.people.First(p => p.kind == PersonKind.Worker && p.household >= 0 && !p.work.border && e.Of(p.work.id) != null && p.trip == null && !p.at.Same(p.home));
        var mind = life.Mind(worker.id, null);
        Expect(mind != null && ((List<Dictionary<string, object>>)mind["happiness"]).Count == 6 && mind["work"] != null, $"{town}: {mind?["name"]}'s mind has their work and six parts of happiness");

        // The acts.
        long pay = e.PayOf(worker.id);
        Expect(Ok(life.Order(worker.id, "extra_hours", -1, null)) && Math.Abs(e.PayOf(worker.id) - pay * 1.25) <= 1, $"{town}: longer hours pay a quarter more (${pay / 100.0:N2} a day to ${e.PayOf(worker.id) / 100.0:N2})");
        Expect(!Ok(life.Order(worker.id, "extra_hours", -1, null)), $"{town}: longer hours twice is refused");
        Expect(Ok(life.Order(worker.id, "normal_hours", -1, null)) && Math.Abs(e.PayOf(worker.id) - pay) <= 1, $"{town}: back to usual hours, back to usual pay");
        Expect(Ok(life.Order(worker.id, "save_more", -1, null)) && e.spendFactor[worker.household] == 0.8, $"{town}: saving harder");
        Expect(Ok(life.Order(worker.id, "go_home", -1, null)), $"{town}: sent home from {(worker.at.Same(worker.work) ? "work" : "where they were")}");
        life.RunUntil(life.Now + 2 * TownClock.MINUTE);
        Expect(worker.trip != null && worker.trip.purpose == Purpose.Home || worker.at.Same(worker.home), $"{town}: and they set off home (they're {life.DoingOf(worker.id)})");
        // A walk and a call on the neighbours: real trips, on foot for the walk, and home after.
        var stroller = life.people.First(p => p.kind == PersonKind.Worker && p.household >= 0 && p.role == Role.Adult && p.trip == null && p.at.Same(p.home) && !p.home.border && p.id != worker.id);
        var walked = life.Order(stroller.id, "walk", -1, null);
        life.RunUntil(life.Now + 2 * TownClock.MINUTE);
        Expect(Ok(walked) && stroller.trip != null && stroller.trip.purpose == Purpose.Walk, $"{town}: {life.NameOf(stroller.id)} went out for a walk ({walked["what"] ?? walked["reason"]})");
        var visitor = life.people.First(p => p.household >= 0 && p.role != Role.Child && p.trip == null && p.at.Same(p.home) && !p.home.border && p.id != worker.id && p.id != stroller.id);
        var called = life.Order(visitor.id, "visit", -1, null);
        life.RunUntil(life.Now + 2 * TownClock.MINUTE);
        Expect(Ok(called) && (visitor.trip?.purpose == Purpose.Visit || !visitor.at.Same(visitor.home)), $"{town}: {life.NameOf(visitor.id)} called on the neighbours ({called["what"] ?? called["reason"]})");
        // To where someone else is standing (a player, in the game).
        var mover = life.people.First(p => p.household >= 0 && p.role == Role.Adult && p.trip == null && !p.home.border && p.id != worker.id && p.id != stroller.id && p.id != visitor.id);
        var there = life.people[(mover.id + 97) % life.people.Count];
        var spot = life.Door(there.home);
        var went = life.Order(mover.id, "go_near", -1, null, new Dictionary<string, double> { ["x"] = spot.x, ["y"] = spot.y });
        life.RunUntil(life.Now + 2 * TownClock.MINUTE);
        Expect(Ok(went) && mover.trip != null, $"{town}: {life.NameOf(mover.id)} set off to where someone was ({went["what"] ?? went["reason"]})");
        // Told to drive, even somewhere they'd walk to: by car, if it's in the drive.
        var driver = life.people.FirstOrDefault(p => p.household >= 0 && p.role == Role.Adult && p.trip == null && !p.home.border && p.at.Same(p.home) && p.car >= 0 && !life.cars[p.car].offMap && life.cars[p.car].parkedBy == p.home.id && p.id != worker.id && p.id != stroller.id && p.id != visitor.id && p.id != mover.id);
        if (driver != null)
        {
            var shopFor = life.economy.shops.OrderBy(b => Porchlight.Core.Geo.Dist(life.Door(Place.Building(b.building)), life.Door(driver.home))).First().building;
            var drove = life.Order(driver.id, "go_to", shopFor, null, new Dictionary<string, double> { ["drive"] = 1 });
            life.RunUntil(life.Now + 20 * TownClock.SECOND);
            // On the way by car, or there already with the car parked by it.
            Expect(Ok(drove) && (driver.trip?.mode == Mode.Drive || life.cars[driver.car].parkedBy == shopFor), $"{town}: {life.NameOf(driver.id)} drove to the shop ({drove["what"] ?? drove["reason"]})");
        }
        var child = life.people.First(p => p.role == Role.Child);
        Expect(!Ok(life.Order(child.id, "go_home", -1, null)), $"{town}: children take no orders");
        var openings = (List<Dictionary<string, object>>)mind["openings"];
        var jobs = e.businesses.Where(b => b.zone != Porchlight.Explore.Zone.Civic && b.building != worker.work.id).ToList();
        if (jobs.Count > 0)
        {
            var to = jobs[0];
            var r = life.Order(worker.id, "change_job", to.building, null);
            Expect(Ok(r) ? worker.work.id == to.building : r?["reason"] is string, $"{town}: applied at another job: {(Ok(r) ? "hired" : r["reason"])}");
        }

        // A day and a night on: nothing made or lost, nobody in debt.
        life.RunUntil(TownClock.At(day + 1, 12 * TownClock.HOUR));
        Expect(e.Sum == 0, $"{town}: a day on, every account adds up to nothing");
        Expect(e.purse.All(c => c >= 0), $"{town}: and no household's in debt");

        // In the evening, their day done and tomorrow's drawn up: sent out, they go, and come home tonight.
        life.RunUntil(TownClock.At(day + 1, 20 * TownClock.HOUR + 30 * TownClock.MINUTE));
        var late = life.people.FirstOrDefault(p => p.household >= 0 && p.role == Role.Adult && p.trip == null && p.at.Same(p.home) && !p.home.border && p.day > TownClock.DayOf(life.Now));
        if (late != null)
        {
            var shop = life.economy.shops.OrderBy(b => Porchlight.Core.Geo.Dist(life.Door(Place.Building(b.building)), life.Door(late.home))).First().building;
            var sent = life.Order(late.id, "go_to", shop, null);
            life.RunUntil(life.Now + 30 * TownClock.SECOND);
            bool off = late.trip != null || late.at.id == shop;
            life.RunUntil(TownClock.At(day + 1, 22 * TownClock.HOUR + 30 * TownClock.MINUTE));
            Expect(Ok(sent) && off && late.at.Same(late.home), $"{town}: sent to the shop at 8:30 PM, {life.NameOf(late.id)} went{(off ? "" : " (NOT)")} and was home by 10:30 ({(late.at.Same(late.home) ? "home" : "not home")})");
        }

        // Started again: what the server kept, restored.
        var again = TrafficDay.Make(key, new LifeOptions());
        again.Start(TownClock.At(day, 11 * TownClock.HOUR));
        long basePay = again.economy.PayOf(worker.id);
        Expect(Ok(again.Order(worker.id, "restore", -1, null, new Dictionary<string, double> { ["hours"] = 1.25, ["raise"] = 1.05, ["spend"] = 0.8 })) && Math.Abs(again.economy.PayOf(worker.id) - basePay * 1.25 * 1.05) <= 1 && again.economy.spendFactor[worker.household] == 0.8, $"{town}: restored after a restart");

        Console.WriteLine(fails == 0 ? "minds: all ok" : $"minds: {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}

// Townsfolk in a player's company (Explore/Company.cs, Life/Interrupt.cs): the wire
// string reads back as it was written; someone stopped by a player stands where
// they're held, their day waiting, and is drawn there; following, they're wherever
// they're said to be; let go, they walk back to their day from there and finish the
// trip they were on (a bus stop walked back to, a trip that came due set off on);
// and the server's way of holding people (HeldPeople, over the game's Traffic) keeps
// one of the town's walkers where a player says, then lets them go on from there.
// On each starter town at the morning rush.
//
//   dotnet run --project "unity/Tools~/Checks" -c Release -- company [server/towns]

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

static class CompanyCheck
{
    public static int Run(string dir)
    {
        var fails = new List<string>();
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails.Add(what);
        }

        // The wire: written and read back; what's malformed in it is left out; never more than MAX.
        var list = new List<CompanyEntry>
        {
            new CompanyEntry { record = 12, mode = CompanyMode.Following, x = 40.257, y = 7.5, heading = -0.5 },
            new CompanyEntry { record = 300, mode = CompanyMode.Stopped, x = 1, y = 2, heading = 7 },
        };
        string wire = Company.Encode(list);
        var back = Company.Parse(wire);
        Expect(wire == "12,2,40.26,7.50,5.78;300,1,1.00,2.00,0.72", $"the wire: written to a hundredth, headings within a turn ({wire})");
        Expect(back.Count == 2 && back[0].record == 12 && back[0].mode == CompanyMode.Following && Math.Abs(back[0].x - 40.26) < 1e-9 && back[1].mode == CompanyMode.Stopped, "the wire: read back as written");
        Expect(Company.Parse("1,2,3;x,1,1,1,1;4,9,1,1,1;5,1,NaN,1,1;6,3,1,1,1").Select(e => e.record).SequenceEqual(new[] { 6 }), "the wire: malformed parts (too short, not a number, no such mode, NaN) left out");
        Expect(Company.Parse(string.Join(";", Enumerable.Range(0, 9).Select(i => $"{i},1,1,1,1"))).Count == Company.MAX, "the wire: never more than MAX read");
        Expect(Company.Parse("").Count == 0 && Company.Parse(null).Count == 0, "the wire: nobody, read as nobody");

        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            var (seed, settings) = TownKey.Parse(JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString());
            var model = Generator.Generate(seed, settings);
            var layout = Layout.Build(model);
            var zoning = Zoning.Plan(model, layout);
            Stopped(name, model, layout, zoning, Expect);
            AtTheStop(name, model, layout, zoning, Expect);
            Held(name, model, layout, zoning, Expect);
        }
        Console.WriteLine(fails.Count == 0 ? "company: all ok" : $"company: {fails.Count} failure(s)");
        return fails.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// Given the morning rush, when a player stops a few people walking to work or school, then each stands where
    /// they were stopped for an hour and a half (drawn there, their walk given up, their next trip waiting), says
    /// they've stopped to chat; asked along, they're wherever the player says, following; and let go, they walk on
    /// from there and get where they were going.
    /// </summary>
    static void Stopped(string town, TownModel model, IsoLayout layout, TownZoning zoning, Action<bool, string> expect)
    {
        var life = new TownLife(model, layout, zoning);
        life.Start(TrafficDay.Morning);
        // Into the rush till a few are walking to work or school (a small town may have only one out at first).
        List<Person> walking = null;
        for (int m = 0; m < 30 && (walking == null || walking.Count < 4); m++)
        {
            life.RunUntil(life.Now + (m == 0 ? 5 : 1) * TownClock.MINUTE);
            walking = life.people.Where(p => p.slot >= 0 && p.walk != null && p.trip != null && p.trip.legs[p.trip.leg].kind == LegKind.Walk && p.crossWait < 0 && p.trip.mode == Mode.Walk && (p.trip.purpose == Purpose.Work || p.trip.purpose == Purpose.School)).Take(6).ToList();
        }
        if (walking.Count < 2)
        {
            expect(false, $"{town}: stopped: only {walking.Count} walking at the rush to stop");
            return;
        }
        var held = walking.Take(walking.Count / 2).ToList();
        var free = walking.Skip(walking.Count / 2).ToList();
        var at = held.ToDictionary(p => p.id, p => life.PersonPoint(p).at);
        var trip = held.ToDictionary(p => p.id, p => p.trip.id);
        string during = held[0].trip.purpose == Purpose.Work ? "Going to work" : "Going to school";
        foreach (var p in held) expect(life.Hold(p.slot, at[p.id], false), $"{town}: stopped: {life.NameOf(p.id)} stops for the player");
        life.Draw();
        int stood = 0;
        for (int k = 0; k < 90; k++)
        {
            life.RunUntil(life.Now + TownClock.MINUTE);
            life.Draw();
            stood += held.Count(p => p.slot >= 0 && p.walk == null && Geo.Dist(life.PersonPoint(p).at, at[p.id]) < 1e-9 && p.trip != null && p.trip.id == trip[p.id]);
        }
        expect(stood == 90 * held.Count, $"{town}: stopped: each stands where they were stopped for an hour and a half, their walk given up and their trip waiting ({stood} of {90 * held.Count} minutes)");
        expect(held.All(p => life.DoingOf(p.id) == "Stopped to chat" && life.IsStopped(p.id) && !life.IsFollowing(p.id)), $"{town}: stopped: their tag says they've stopped to chat ({life.DoingOf(held[0].id)})");
        expect(held.All(p => life.BriefPerson(p.id).Contains("Stopped to chat, on the way: ")), $"{town}: stopped: Manage's hover says so, and where they were off to ({life.BriefPerson(held[0].id)})");
        // Asked along: they're where the player says (by someone who walked on, a sidewalk away).
        var to = new Dictionary<int, Vec2>();
        for (int i = 0; i < held.Count; i++)
        {
            var q = free[i % free.Count];
            var spot = q.slot >= 0 ? life.PersonPoint(q).at : at[held[(i + 1) % held.Count].id];
            to[held[i].id] = spot;
            life.Hold(held[i].slot, spot, true);
        }
        life.Draw();
        expect(held.All(p => life.IsFollowing(p.id) && life.DoingOf(p.id) == "Following someone" && Geo.Dist(life.PersonPoint(p).at, to[p.id]) < 1e-9), $"{town}: stopped: asked along, each is where the player says, following");
        // Ten minutes following the player about.
        int interrupted = life.interruptions;
        for (int k = 0; k < 10; k++)
        {
            life.RunUntil(life.Now + TownClock.MINUTE);
            foreach (var p in held) life.Hold(p.slot, to[p.id], true);
        }
        // Manage's focus while they're held: what they're doing now is the player's, and the trip's legs come after.
        var f = life.FocusPerson(held[0].id);
        var queue = (List<Dictionary<string, object>>)f["queue"];
        string now0 = (string)queue[0]["what"];
        expect((bool)queue[0]["now"] && now0 == "Stopped to chat with a player 1 h 30 min, then followed them 10 min so far" && queue.Skip(1).All(q => !(bool)q["now"]) && ((string)queue[1]["what"]).StartsWith("Then: "),
            $"{town}: stopped: Manage's focus puts the player first, then the trip ({now0}; then {queue[1]["what"]})");
        expect(((string)((Dictionary<string, object>)f["day"])["decides"]).StartsWith("A player has them (following them about)"), $"{town}: stopped: and says a player has them, and what happens when they're let go");
        // Let go: on from there, at once, and to where they were going.
        foreach (var p in held) life.Release(p.slot, to[p.id]);
        life.RunUntil(life.Now + 1);
        life.Draw();
        double worst = held.Max(p => p.slot < 0 ? 0 : Geo.Dist(life.PersonPoint(p).at, to[p.id]));
        expect(held.All(p => !life.IsStopped(p.id)) && worst < 0.6, $"{town}: stopped: let go, each sets off from where they were let go ({worst:0.00} tiles off at most)");
        expect(life.interruptions == interrupted, $"{town}: stopped: held again while held isn't another interruption ({life.interruptions})");
        // Their history: how long they stood chatting and how long they followed, among the day's trips in Manage.
        var e = held[0].met?.LastOrDefault();
        expect(e != null && e.ended >= 0 && Math.Abs(e.Stopped(life.Now) - 90 * TownClock.MINUTE) <= 1000 && Math.Abs(e.Followed(life.Now) - 10 * TownClock.MINUTE) <= 1000 && e.during == during,
            $"{town}: stopped: the encounter's kept: {(e == null ? "none" : $"{e.Stopped(life.Now) / 1000} s chatting, {e.Followed(life.Now) / 1000} s following, while {e.during}")}");
        var entries = (List<Dictionary<string, object>>)((Dictionary<string, object>)life.FocusPerson(held[0].id)["day"])["entries"];
        var met = entries.FirstOrDefault(x => (string)x["status"] == "met");
        int metAt = entries.IndexOf(met), nowAt = entries.FindIndex(x => (string)x["status"] == "now");
        expect(met != null && (string)met["what"] == "Stopped to chat with a player 1 h 30 min, then followed them 10 min" && ((string)met["note"]).StartsWith($"while {during.ToLowerInvariant()}; let go at ") && metAt > nowAt && entries.Skip(metAt + 1).All(x => (string)x["status"] is "next" or "later"),
            $"{town}: stopped: Manage's day lists it after the trip it interrupted began, before what's still to come ({met?["what"]}: {met?["note"]})");
        expect(((List<Dictionary<string, object>>)life.FocusPerson(held[0].id)["met"]).Count == 1, $"{town}: stopped: and in the focus's encounters");
        life.RunUntil(life.Now + 3 * TownClock.HOUR);
        var made = held.Where(p => p.recent != null && p.recent.Any(t => t.id == trip[p.id] && t.made)).ToList();
        expect(made.Count == held.Count, $"{town}: stopped: let go, each gets where they were going ({made.Count} of {held.Count} made it within three hours)");
    }

    /// <summary>
    /// Given someone waiting at a bus stop, when a player stops them and leads them off down the street, then let go
    /// they walk back to the stop and wait for the bus again.
    /// </summary>
    static void AtTheStop(string town, TownModel model, IsoLayout layout, TownZoning zoning, Action<bool, string> expect)
    {
        var life = new TownLife(model, layout, zoning);
        if (life.busStops.Count < 2)
        {
            Console.WriteLine($"--   {town}: at the stop: no buses");
            return;
        }
        life.Start(TrafficDay.Morning);
        Person waiting = null;
        for (int k = 0; k < 240 && waiting == null; k++)
        {
            life.RunUntil(life.Now + 15 * 1000);
            waiting = life.people.FirstOrDefault(p => p.slot >= 0 && p.trip != null && p.trip.legs[p.trip.leg].kind == LegKind.Wait);
        }
        if (waiting == null)
        {
            Console.WriteLine($"--   {town}: at the stop: nobody waited for a bus in the first hour");
            return;
        }
        var stop = life.busStops[waiting.trip.legs[waiting.trip.leg].board].at;
        var off = life.people.Where(p => p.slot >= 0 && p.walk != null && p != waiting).Select(p => life.PersonPoint(p).at).OrderBy(a => Math.Abs(Geo.Dist(a, stop) - 6)).FirstOrDefault();
        int trip = waiting.trip.id;
        expect(life.Hold(waiting.slot, stop, true), $"{town}: at the stop: {life.NameOf(waiting.id)}, waiting for the bus, stops for the player");
        life.RunUntil(life.Now + 20 * TownClock.MINUTE);
        life.Hold(waiting.slot, off, true);
        life.Release(waiting.slot, off);
        var legs = waiting.trip?.legs;
        bool back = legs != null && waiting.trip.id == trip && legs[waiting.trip.leg].kind == LegKind.Walk && Geo.Dist(legs[waiting.trip.leg].to, stop) < 1e-9 && legs[waiting.trip.leg + 1].kind == LegKind.Wait;
        expect(back, $"{town}: at the stop: let go {Geo.Dist(off, stop):0.0} tiles off, they walk back to the stop to wait again");
        life.RunUntil(life.Now + 3 * TownClock.HOUR);
        expect(waiting.recent != null && waiting.recent.Any(t => t.id == trip && t.ended >= 0), $"{town}: at the stop: and their trip's over within three hours");
    }

    /// <summary>
    /// Given the server's town (the game's Traffic, its walkers the town's people), when a player says one of them is
    /// following them about, then they're drawn where the player says, every tick, their day held; and when the player
    /// lets them go, they walk on from there, drawn by the town's life again.
    /// </summary>
    static void Held(string town, TownModel model, IsoLayout layout, TownZoning zoning, Action<bool, string> expect)
    {
        var traffic = new Traffic(model, layout, zoning, new Rng($"{model.seed}::traffic"), Catalog.PickCarModel);
        var people = new List<Pedestrian>(traffic.walkers);
        traffic.StartAt(TrafficDay.Morning + 5 * TownClock.MINUTE);
        long t = traffic.Clock;
        void Tick(HeldPeople h, List<CompanyEntry> c)
        {
            h.Apply(c, people, traffic, layout.sidewalks, 0, 0.1);
            t += 100;
            traffic.RunTo(t, new List<Vec2>(), 0.1);
        }
        int i = people.FindIndex(w => !w.hidden && traffic.life.PersonInSlot(people.IndexOf(w)) is int id && id >= 0 && traffic.life.people[id].walk != null);
        if (i < 0)
        {
            expect(false, $"{town}: held: nobody walking to hold");
            return;
        }
        var w0 = people[i];
        int who = traffic.life.PersonInSlot(i);
        var held = new HeldPeople();
        var start = new Vec2(w0.x, w0.y);
        bool kept = true, fromLife = true;
        // Followed along a straight line, a tile every two seconds.
        for (int k = 0; k < 100; k++)
        {
            var e = new CompanyEntry { record = i, mode = CompanyMode.Following, x = start.x + k * 0.05, y = start.y, heading = Math.PI / 2 };
            Tick(held, new List<CompanyEntry> { e });
            kept &= Math.Abs(w0.x - e.x) < 1e-9 && Math.Abs(w0.y - e.y) < 1e-9 && !w0.hidden && w0.held;
            fromLife &= traffic.life.PersonInSlot(i) == who && traffic.life.IsFollowing(who);
        }
        expect(kept, $"{town}: held: one of the town's walkers is drawn where the player says, every tick for ten seconds");
        expect(fromLife, $"{town}: held: their day's held meanwhile (the same person in the slot, following)");
        var last = new Vec2(w0.x, w0.y);
        Tick(held, new List<CompanyEntry>());
        expect(!w0.held && !traffic.life.IsStopped(who) && (w0.hidden || Geo.Dist(new Vec2(w0.x, w0.y), last) < 0.6), $"{town}: held: let go, they set off from where they were let go ({Geo.Dist(new Vec2(w0.x, w0.y), last):0.00} tiles off)");
        for (int k = 0; k < 300; k++) Tick(held, null);
        expect(w0.hidden || traffic.life.PersonInSlot(i) != who || Geo.Dist(new Vec2(w0.x, w0.y), last) > 1, $"{town}: held: and walk on, drawn by the town's life ({Geo.Dist(new Vec2(w0.x, w0.y), last):0.0} tiles on after 30 s)");
    }
}

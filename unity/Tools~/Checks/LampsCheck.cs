// Parked cars are dark at night (Traffic.Pose, WorldSync, the game's Fleet): over a weekday in each starter town,
// every car the town's life has parked (in its spot, nobody at the wheel) is flagged parked, and every car on the move
// isn't; the flag goes over the wire to the game and back as the server's deltas send it (sim/Delta.cs resends a
// car whose flag changed).
//
//   dotnet run --project "unity/Tools~/Checks" -c Release -- lamps [towns dir]

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Gen;
using Porchlight.Life;

static class LampsCheck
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
            var (seed, p) = TownKey.Parse(key);
            var model = Generator.Generate(seed, p);
            var layout = Layout.Build(model);
            var zoning = Zoning.Plan(model, layout);
            var traffic = new Traffic(model, layout, zoning, new Rng($"{model.seed}::traffic"), Catalog.PickCarModel);
            long t = TrafficDay.Morning;
            int parked = 0, moving = 0, wrong = 0, wireWrong = 0;
            var sync = new WorldSync();
            var theirs = traffic.cars.Select(_ => new TrafficCar()).ToList();
            for (int k = 0; k < 40; k++, t += 3 * TownClock.MINUTE)
            {
                traffic.RunTo(t, Array.Empty<Vec2>(), 0.1);
                var life = traffic.life;
                for (int i = 0; i < life.carSlots.Length && i < traffic.cars.Count; i++)
                {
                    var c = traffic.cars[i];
                    if (c.hidden || c.taken || c.loop >= 0) continue;
                    int id = life.CarInSlot(i);
                    if (id < 0) continue;
                    bool inSpot = life.cars[id].seg < 0;
                    if (inSpot) parked++; else moving++;
                    if (c.parked != inSpot) wrong++;
                }
                sync.Receive(WorldSync.EncodeCars(traffic.cars), WorldSync.EncodePeople(traffic.walkers));
                sync.Step(0, theirs, traffic.walkers.Select(w => new Walker(w.look, 0, 0)).ToList());
                for (int i = 0; i < theirs.Count; i++)
                    if (!traffic.cars[i].hidden && !theirs[i].hidden && theirs[i].parked != traffic.cars[i].parked) wireWrong++;
            }
            Expect(parked > 0 && moving > 0, $"{town}: through the morning, cars both parked ({parked}) and on the move ({moving})");
            Expect(wrong == 0, $"{town}: every parked car is flagged parked and every moving one not ({wrong} wrong)");
            Expect(wireWrong == 0, $"{town}: and the game following the server sees the same ({wireWrong} wrong)");
        }
        Console.WriteLine(fails == 0 ? "lamps: all ok" : $"lamps: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }
}

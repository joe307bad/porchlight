// The controls, on foot and at the wheel (Controls, Vehicle.Drive, Player.Update).
// At the wheel: one steering model for everyone. A tap is a nudge at any speed and
// less still on boost, a held turn comes round tightly slowed down and widens the
// faster you go, letting go straightens up at once, and a light push of the stick
// is a gentle curve. The stick as gas doesn't hold the car back while you steer.
// On foot: a little push of the stick walks, most of the way runs, and a sprint
// takes any push to a full sprint.
//
//   dotnet run --project "unity/Tools~/Checks" -- steering

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Model;

static class SteeringCheck
{
    const double DT = 1.0 / 60;
    /// <summary>
    /// The speeds the feel is judged at: the old top speed (5.2, what steering is tuned to, and still a car's
    /// pace in town traffic), slowed down to under half that, and full boost. Today's top speed (11) is
    /// checked to sit between the old top speed and boost.
    /// </summary>
    const double TOP = Vehicle.OLD_TOP_SPEED, BOOSTED = Vehicle.TOP_SPEED * Vehicle.CAR_BOOST, SLOW = Vehicle.OLD_TOP_SPEED * 0.45, CRUISE = Vehicle.TOP_SPEED;

    public static int Run()
    {
        var fails = new List<string>();
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok" : "FAIL")} {what}");
            if (!ok) fails.Add(what);
        }
        Func<double, double, bool> open = (x, y) => true;
        double Deg(double r) => r * 180 / Math.PI;

        // Held at `speed`: `steer` for `secs`, then let go for `after`. How far it turned (degrees), and where the wheel ended.
        (double turned, double wheel) Turned(double speed, double steer, double secs, double after = 1)
        {
            var v = new Vehicle(0, 0, 0, 0.3);
            void Step(double s)
            {
                v.speed = speed;
                v.Drive(0, s, DT, open, Math.Abs(speed) > CRUISE);
            }
            for (double t = 0; t < secs; t += DT) Step(steer);
            for (double t = 0; t < after; t += DT) Step(0);
            return (Deg(v.heading - 0.3), v.wheel);
        }

        // A tap (a tenth of a second): a nudge, smaller the faster you go.
        double slowTap = Turned(SLOW, 1, 0.1).turned, tap = Turned(TOP, 1, 0.1).turned, boostTap = Turned(BOOSTED, 1, 0.1).turned;
        Console.WriteLine($"   a tap turns the car {slowTap:0.0}° slowed down, {tap:0.0}° at the old top speed, {boostTap:0.0}° on boost");
        Expect(tap < 6, "at top speed a tap is a nudge");
        Expect(boostTap < tap * 0.7, "on boost a tap is less still");
        Expect(slowTap > tap, "slowed down a tap turns it more");

        // Held a second: tight slowed down, wider the faster.
        double slowHeld = Turned(SLOW, 1, 1, 0).turned, held = Turned(TOP, 1, 1, 0).turned, boostHeld = Turned(BOOSTED, 1, 1, 0).turned;
        Console.WriteLine($"   held a second: {slowHeld:0}° slowed down, {held:0}° at the old top speed, {boostHeld:0}° on boost");
        Expect(slowHeld > 150, "slowed down a held turn comes most of the way round in a second");
        Expect(held > 110, "at top speed a held turn still turns the car round");
        Expect(boostHeld > 50 && boostHeld < held * 0.7, "on boost a held turn is wider, but still a turn");
        double cruiseHeld = Turned(CRUISE, 1, 1, 0).turned;
        Console.WriteLine($"   held a second at today's top speed ({CRUISE:0.#}): {cruiseHeld:0}°");
        Expect(cruiseHeld < held && cruiseHeld > boostHeld, "at today's top speed a held turn sits between the old top speed's and boost's");
        double r1 = SLOW / Vehicle.CarTurn(SLOW), r2 = TOP / Vehicle.CarTurn(TOP), r3 = BOOSTED / Vehicle.CarTurn(BOOSTED);
        Console.WriteLine($"   tightest turn: {r1:0.0} tiles across slowed down, {r2:0.0} at the old top speed, {r3:0.0} on boost (radius)");
        Expect(r1 < r2 && r2 < r3, "the faster it goes, the wider it turns");

        // Let go: straight again at once.
        Expect(Math.Abs(Turned(TOP, 1, 1, 0.12).wheel) < 1e-9, "let go of a full turn and the wheel's straight within an eighth of a second");

        // Tapping right then left at speed, to straighten up: about where it was.
        var v2 = new Vehicle(0, 0, 0, 0.3);
        foreach (var (s, secs) in new[] { (1.0, 0.1), (-1.0, 0.1), (0.0, 0.5) })
            for (double t = 0; t < secs; t += DT) { v2.speed = TOP; v2.Drive(0, s, DT, open); }
        Console.WriteLine($"   right then left at speed: {Deg(v2.heading - 0.3):0.0}° off where it was");
        // (The left tap starts with the wheel still over to the right, so it doesn't quite take all of it back.)
        Expect(Math.Abs(Deg(v2.heading - 0.3)) < 4 && Math.Abs(Deg(v2.heading - 0.3)) < tap, "a tap right and a tap left come back to near straight");

        // A light push of the stick: a gentle curve, not a fraction of full lock.
        double light = Turned(TOP, 0.25, 1, 0).turned;
        Console.WriteLine($"   the stick a quarter over for a second at top speed: {light:0}° ({held:0}° full over)");
        Expect(light < held * 0.2, "a light push of the stick is a gentle curve");

        // Reversing: steer right and the nose swings left.
        Expect(Turned(-1.2, 1, 0.5, 0).turned < 0, "reversing, the nose swings the other way");

        // Gas and brake.
        Expect(Controls.Throttle(-1, new Vec2(0, 0), 0, 0) == 1 && Controls.Throttle(1, new Vec2(0, 0), 0, 0) == -1, "W is gas, S brake");
        Expect(Controls.Throttle(0, new Vec2(-1, 0), 0, 0) == 0, "the stick right across is no gas: the car coasts");
        Expect(Controls.Throttle(0, new Vec2(-0.707, -0.707), 0, 0) == 1, "the stick up and across is full gas: steering doesn't hold the car back");
        Expect(Math.Abs(Controls.Throttle(0, new Vec2(0, -0.3), 0, 0) - 0.6) < 1e-9, "a light push up is a little gas");
        Expect(Controls.Throttle(0, new Vec2(0, 0.9), 0, 0) < 0, "the stick pulled back brakes");
        Expect(Controls.Throttle(0, new Vec2(0, 0.9), 0.5, 0) == 0.5, "with a trigger touched the stick only steers");
        Expect(Controls.Throttle(0, new Vec2(0, 0), 0, 0.4) == -0.4, "LT brakes as far as it's pulled");
        Expect(Controls.Steer(-1, -0.6) == -1 && Controls.Steer(0, 0.3) == 0.3, "A / D and the stick steer, together never past full lock");

        // On foot: a little push walks, most of the way runs.
        Expect(Controls.WalkShare(0.3) < Controls.WALK_SHARE && Controls.WalkShare(Controls.WALK_STICK) <= Controls.WALK_SHARE + 1e-9, "pushed up to half way and a bit, you walk");
        Expect(Controls.WalkShare(1) == 1 && Controls.WalkShare(Controls.RUN_STICK) == 1, "pushed most of the way (or a key), you run");
        bool rising = true;
        for (double k = 0; k < 1; k += 0.01) rising &= Controls.WalkShare(k + 0.01) >= Controls.WalkShare(k);
        Expect(rising, "the further you push, the faster you go, never slower");

        // Sprint: any push to a full sprint, the stick's push alone at no sprint.
        double SpeedOf(double push, double sprint)
        {
            var model = new TownModel { width = 40, height = 40 };
            var opened = new byte[40 * 40];
            for (int i = 0; i < opened.Length; i++) opened[i] = 1;
            var p = new Player(null, 20, 20) { sprintLevel = sprint };
            for (int i = 0; i < 60; i++) p.Update(new Vec2(push, 0), DT, model, opened);
            return p.speed;
        }
        double walk = SpeedOf(Controls.WalkShare(0.4), 0), run = SpeedOf(1, 0), sprinted = SpeedOf(Controls.WalkShare(0.4), 1), half = SpeedOf(1, 0.5);
        Console.WriteLine($"   on foot: walking {walk:0.00} tiles a second, running {run:0.00}, sprinting {sprinted:0.00}, RT half way {half:0.00}");
        Expect(walk < 1.7 && run > 3, "a little push walks, a full one runs");
        Expect(Math.Abs(sprinted - run * Player.SPRINT) < 0.05, "a sprint from a little push is a full sprint");
        Expect(half > run && half < sprinted, "RT part way is part of a sprint");

        Console.WriteLine(fails.Count == 0 ? "steering: all ok" : $"steering: {fails.Count} FAILED");
        return fails.Count == 0 ? 0 : 1;
    }
}

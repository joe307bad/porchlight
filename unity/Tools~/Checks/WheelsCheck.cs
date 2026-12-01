// Skateboards and bikes (Shared/Explore/Wheels.cs): the speed ladder (the
// fastest sprint < a board flat out < a bike flat out < a car's top speed <
// boost, under the server's limit), coasting to a stop, how tight they turn,
// a board's pushes, braking, the kickflip, and on a skate park's ramps
// (SkatePark.cs): up a quarter pipe and back down fakie, off a kicker into a
// kickflip, round a berm, over the rollers, up the start hill and down it, a
// wall you can't ride up, and walking up a bank.
//
//   dotnet run --project "unity/Tools~/Checks" -- wheels

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Model;

static class WheelsCheck
{
    const double DT = 1.0 / 60;
    /// <summary>The server's limit for anything that moves (server/src/multiplayer/movement.ts MAX_SPEED).</summary>
    const double SERVER_MAX = 18;

    public static int Run()
    {
        var fails = new List<string>();
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails.Add(what);
        }
        const string BOARD = "rides/skateboard-classic", BIKE = "rides/bike-city";
        bool Free(double ax, double ay, double bx, double by) => true;

        // A rider on open, flat ground, facing +y.
        Player Rider(string ride, double x = 50, double y = 50)
        {
            var p = new Player("people/character-1-2-2", x, y);
            p.Ride(ride);
            return p;
        }
        // Held at `dir` (a unit push) for `secs`, sprinting `sprint`: where they got to.
        void Hold(Player p, Vec2? dir, double secs, double sprint = 0, Wheels.Ground ground = null, Action<Player> each = null)
        {
            p.sprintLevel = sprint;
            for (double t = 0; t < secs; t += DT)
            {
                p.wheels.Step(p, dir, DT, Free, ground);
                each?.Invoke(p);
            }
        }
        var ahead = new Vec2(0, 1);

        // The ladder.
        var board = Rider(BOARD);
        Hold(board, ahead, 6);
        double boardCruise = board.wheels.speed;
        Hold(board, ahead, 6, 1);
        double boardFlat = board.wheels.speed;
        var bike = Rider(BIKE);
        Hold(bike, ahead, 6);
        double bikeCruise = bike.wheels.speed;
        Hold(bike, ahead, 6, 1);
        double bikeFlat = bike.wheels.speed;
        double sprint = 3.4 * Player.FAST_SPRINT;
        double car = Vehicle.TOP_SPEED, boost = Vehicle.TOP_SPEED * Vehicle.CAR_BOOST;
        Console.WriteLine($"   tiles a second: sprint {3.4 * Player.SPRINT:0.0} ({sprint:0.0} Marathon), board {boardCruise:0.0} ({boardFlat:0.0} flat out), bike {bikeCruise:0.0} ({bikeFlat:0.0}), car {car:0.0} ({boost:0.0} boost)");
        Expect(sprint < boardFlat && boardFlat < bikeFlat && bikeFlat < car && car < boost && boost <= SERVER_MAX,
            "the fastest sprint < a board flat out < a bike flat out < a car < a car on boost <= the server's limit");
        Expect(boardCruise > 3.4 * Player.SPRINT && boardCruise < boardFlat && bikeCruise > boardCruise, "cruising, a board's past a sprint and a bike's past a board");
        Expect(Math.Abs(boardCruise - Wheels.BOARD_CRUISE) < 0.6 && Math.Abs(bikeFlat - Wheels.BIKE_FLAT_OUT) < 0.3, "they reach their speeds");

        // Pushes: a board gets up to speed in pushes, then coasts.
        var pusher = Rider(BOARD);
        int pushes = 0;
        double lastPush = -1;
        Hold(pusher, ahead, 4, 0, null, p =>
        {
            if (p.wheels.push >= 0 && lastPush < 0) pushes++;
            lastPush = p.wheels.push;
        });
        Console.WriteLine($"   up to cruising speed in {pushes} pushes");
        Expect(pushes >= 4 && pushes <= 14, "a board gets going in a handful of pushes");
        int pushing = 0, steps = 0;
        Hold(pusher, ahead, 4, 0, null, p => { steps++; if (p.wheels.push >= 0) pushing++; });
        Console.WriteLine($"   at cruising speed, pushing {100.0 * pushing / steps:0}% of the time");
        Expect(pushing < steps * 0.6, "at cruising speed it pushes now and then, coasting between");

        // Coasting to a stop.
        double Coast(string ride)
        {
            var p = Rider(ride);
            Hold(p, ahead, 5);
            double t = 0;
            while (p.wheels.speed > 0.05 && t < 30)
            {
                p.wheels.Step(p, null, DT, Free, null);
                t += DT;
            }
            return t;
        }
        double boardCoast = Coast(BOARD), bikeCoast = Coast(BIKE);
        Console.WriteLine($"   let go at cruising speed: a board stops in {boardCoast:0.0} s, a bike in {bikeCoast:0.0} s");
        Expect(boardCoast > 3 && boardCoast < 7 && bikeCoast > boardCoast && bikeCoast < 11, "let go, it rolls on a while and stops");

        // Braking: pushed back the other way.
        var braker = Rider(BIKE);
        Hold(braker, ahead, 5);
        double brakeT = 0;
        while (braker.wheels.speed > 0.5 && brakeT < 10)
        {
            braker.wheels.Step(braker, new Vec2(0, -1), DT, Free, null);
            brakeT += DT;
        }
        Console.WriteLine($"   pushed back the other way at cruising speed: down to a walk in {brakeT:0.0} s");
        Expect(brakeT < 1.2, "pushing back the other way brakes, quickly");
        Expect(Math.Abs(Orbit.ShortestTurn(braker.heading, 0)) < 0.2, "braking doesn't spin you round (until you've stopped, when you turn that way)");

        // Turning: tight at a carve, wider the faster.
        double Radius(string ride, double v) { var w = new Wheels(ride); return v / w.TurnRate(v); }
        Console.WriteLine($"   tightest turn at cruising speed: a board {Radius(BOARD, Wheels.BOARD_CRUISE):0.0} tiles round, a bike {Radius(BIKE, Wheels.BIKE_CRUISE):0.0}; flat out {Radius(BOARD, Wheels.BOARD_FLAT_OUT):0.0} and {Radius(BIKE, Wheels.BIKE_FLAT_OUT):0.0}");
        Expect(Radius(BOARD, Wheels.BOARD_CRUISE) < Radius(BIKE, Wheels.BIKE_CRUISE) && Radius(BOARD, 4) < Radius(BOARD, 9), "a board turns tighter than a bike, and both wider the faster");
        var turner = Rider(BOARD);
        Hold(turner, ahead, 3);
        Hold(turner, new Vec2(1, 0), 1);
        Expect(Math.Abs(Orbit.ShortestTurn(turner.heading, Math.PI / 2)) < 0.1, "pushed sideways, it carves round to go that way");

        // The kickflip: on the flat, a jump is an ollie with a full flip, landed.
        var flipper = Rider(BOARD);
        Hold(flipper, ahead, 4);
        flipper.Jump();
        double air = 0, most = 0;
        while (flipper.lift > 0 && air < 3)
        {
            flipper.wheels.Step(flipper, ahead, DT, Free, null);
            air += DT;
            most = Math.Max(most, flipper.wheels.flip);
        }
        Console.WriteLine($"   an ollie at cruising speed: {air:0.00} s in the air, the flip {most * 100:0}% round");
        Expect(flipper.wheels.tricks == 1 && most >= 1, "jumping on a board kickflips, and a flip landed is a trick");
        Expect(air > Wheels.FLIP_TIME && air < 1.2, "there's time in the air for the flip");
        var hopper = Rider(BIKE);
        Hold(hopper, ahead, 4);
        hopper.Jump();
        for (int i = 0; i < 200 && (hopper.lift > 0 || i == 0); i++) hopper.wheels.Step(hopper, ahead, DT, Free, null);
        Expect(hopper.wheels.tricks == 1 && hopper.wheels.flip < 0, "on a bike it's a hop (a trick too), no flip");

        // Ramps: a park with one of each, laid out by hand.
        SkatePark Park(params Ramp[] ramps)
        {
            var park = new SkatePark { x0 = 0, y0 = 0, x1 = 100, y1 = 100, front = Facing.S };
            park.ramps.AddRange(ramps);
            return park;
        }
        Wheels.Ground On(SkatePark park) => (x, y) => park.Surface(x, y);

        // Up a quarter pipe slowly: up it, and back down the way you came (fakie).
        var qp = Park(new Ramp { kind = RampKind.QuarterPipe, at = new Vec2(50, 60), front = new Vec2(0, 1) });
        var rollBack = Rider(BOARD, 50, 59.8);
        rollBack.wheels.speed = 4.5;
        double highest = 0;
        Hold(rollBack, null, 3, 0, On(qp), p => { highest = Math.Max(highest, p.floor + p.lift); });
        Console.WriteLine($"   at a quarter pipe at 4.5 tiles a second: up {highest:0.00} tiles, then back at {rollBack.wheels.speed:0.0} going {(Math.Cos(rollBack.heading) < 0 ? "back" : "on")}");
        Expect(highest > 0.1 && highest < 0.3 && Math.Cos(rollBack.heading) < -0.9 && rollBack.y < 60, "slow up a quarter pipe: part way up, and back down it backwards");
        // Fast: up past the lip into the air, straight up, and back down into it.
        var air1 = Rider(BOARD, 50, 59.8);
        air1.wheels.speed = 9;
        double top = 0, furthest = 0, outAt = -1;
        bool flew = false;
        Hold(air1, null, 1.5, 0, On(qp), p =>
        {
            top = Math.Max(top, p.floor + p.lift);
            furthest = Math.Max(furthest, p.y);
            flew |= p.lift > 0.05;
            if (outAt < 0 && flew && p.y < 59.9) outAt = p.wheels.speed;
        });
        Console.WriteLine($"   at a quarter pipe at 9: up to {top:0.00} tiles (its lip's 0.33), no further in than {furthest - 60:0.00} tiles, back out at {outAt:0.0}");
        Expect(flew && top > 0.45 && top < 0.9, "fast up a quarter pipe: off its lip into the air, a body's height or so");
        Expect(furthest < 60.75 && Math.Cos(air1.heading) < -0.9 && outAt > 6, "straight up and back down into it, rolling away fakie as fast as it went in");

        // A kicker: launched, and a board flips by itself.
        var kick = Park(new Ramp { kind = RampKind.Kicker, at = new Vec2(50, 60), front = new Vec2(0, 1) });
        var kicker = Rider(BOARD, 50, 55);
        kicker.wheels.speed = 8.5;
        double kickTop = 0, flipMost = -1, landedAt = 0;
        bool wasAir = false;
        Hold(kicker, new Vec2(0, 1), 2, 0, On(kick), p =>
        {
            kickTop = Math.Max(kickTop, p.floor + p.lift);
            flipMost = Math.Max(flipMost, p.wheels.flip);
            if (wasAir && p.lift <= 0 && landedAt == 0) landedAt = p.y;
            wasAir = p.lift > 0;
        });
        Console.WriteLine($"   off a kicker at 8.5: {kickTop:0.00} tiles up, landing {landedAt - 60.6:0.0} tiles past it, the board flipped {Math.Max(0, flipMost) * 100:0}%");
        Expect(kickTop > 0.25 && landedAt - 60.6 > 1.5, "off a kicker: up in the air, landing well past it");
        Expect(kicker.wheels.tricks == 1, "off a kicker, a board kickflips by itself (a trick)");

        // A wall: the back of a bank's deck, ridden at: stopped, not up it.
        var bank = Park(new Ramp { kind = RampKind.Bank, at = new Vec2(50, 60), front = new Vec2(0, -1) });
        var wall = Rider(BOARD, 50, 57);
        wall.wheels.speed = 7;
        Hold(wall, new Vec2(0, 1), 1.5, 0, On(bank));
        Expect(wall.floor + wall.lift < 0.01 && wall.y < 58.45, "a ramp's back is a wall: you can't ride up it");
        // Walking up a bank's slope onto its deck.
        var walker = new Player("people/character-1-2-2", 50, 57);
        var up = Park(new Ramp { kind = RampKind.Bank, at = new Vec2(50, 58), front = new Vec2(0, 1) });
        byte[] open = new byte[100 * 100];
        for (int i = 0; i < open.Length; i++) open[i] = 1;
        var model = new TownModel { width = 100, height = 100 };
        for (double t = 0; t < 0.75; t += DT) walker.Update(new Vec2(0, 1), DT, model, open, null, null, On(up));
        Console.WriteLine($"   walked up a bank: {walker.floor:0.00} tiles up at {walker.y:0.0}");
        Expect(Math.Abs(walker.floor - 0.25) < 0.01, "on foot you walk up a bank onto its deck");
        // And off the deck's back: a fall to the ground.
        bool fell = false;
        for (double t = 0; t < 2; t += DT)
        {
            walker.Update(new Vec2(0, 1), DT, model, open, null, null, On(up));
            fell |= walker.lift > 0.05;
        }
        Expect(fell && walker.floor == 0 && walker.lift == 0, "walking off a deck's back you drop to the ground");

        // The dirt track: over the rollers on a bike, round a berm, up and down the start hill.
        var track = Park(
            new Ramp { kind = RampKind.Rollers, at = new Vec2(50, 40), front = new Vec2(0, 1) },
            new Ramp { kind = RampKind.StartHill, at = new Vec2(50, 45), front = new Vec2(0, 1) });
        var rider = Rider(BIKE, 50, 36);
        rider.wheels.speed = 7;
        double maxUp = 0;
        Hold(rider, new Vec2(0, 1), 2, 0, On(track), p => maxUp = Math.Max(maxUp, p.floor));
        Console.WriteLine($"   a bike over the rollers and the start hill: up to {maxUp:0.00} tiles, through at {rider.wheels.speed:0.0}, at {rider.y:0.0}");
        Expect(maxUp > 0.3 && rider.y > 48.3, "a bike rides over the rollers and up and over the start hill");
        Expect(track.Surface(50, 41).dirt && !qp.Surface(50, 60.2).dirt, "the track's dirt, the plaza's concrete");
        var dirtBoard = Rider(BOARD, 50, 40.05);
        // The track's flat dirt (a straight's): a board's slowed on it more than on concrete.
        var dirtPark = Park();
        dirtPark.dirt.Add(new[] { 45.0, 35.0, 55.0, 60.0 });
        double boardOnDirt = 0;
        dirtBoard.wheels.speed = 7;
        Hold(dirtBoard, null, 0.25, 0, On(dirtPark), p => boardOnDirt = p.wheels.speed);
        var cleanBoard = Rider(BOARD, 50, 40.05);
        cleanBoard.wheels.speed = 7;
        Hold(cleanBoard, null, 0.25);
        Expect(dirtBoard.wheels.dirt && boardOnDirt < cleanBoard.wheels.speed - 0.3, "a board drags on the dirt");

        var berm = Park(new Ramp { kind = RampKind.Berm, at = new Vec2(50, 50), front = new Vec2(0, 1) });
        var round = Rider(BIKE, 48.3, 50.0);
        round.wheels.speed = 7;
        // Steered round the berm's middle line: it's ridden round, up its bank.
        double bermHigh = 0;
        Hold(round, null, 0, 0);
        for (double t = 0; t < 1.2; t += DT)
        {
            double a = DetMath.Atan2(round.x - 50, round.y - 50);
            var tangent = new Vec2(Math.Cos(a), -Math.Sin(a));
            round.wheels.Step(round, tangent, DT, Free, On(berm));
            bermHigh = Math.Max(bermHigh, round.floor);
        }
        Console.WriteLine($"   round a berm: up to {bermHigh:0.00} tiles on its bank, out at {round.x:0.0},{round.y:0.0} at {round.wheels.speed:0.0}");
        Expect(round.x > 50.8 && round.wheels.speed > 5, "a bike gets round a berm, keeping its speed");

        Console.WriteLine(fails.Count == 0 ? "wheels: all ok" : $"wheels: {fails.Count} FAILED");
        return fails.Count == 0 ? 0 : 1;
    }
}

// Jumping aboard a train, and others aboard drawn on its floor (issue #40).
// Aboard, the train walks you in its own terms instead of Player.Update, so a
// jump's flight has to be stepped on its own (Player.Fall): before, it never
// was, and a jump aboard hung in the air till you got off. Others aboard are
// stood on the carriage's floor by Remotes, and the picnic bench's easing that
// runs after it used to put them back on the ground under the train
// (Together.SittingFloor): sunk through the floor, or far below it on a bridge.
//
//   dotnet run --project "unity/Tools~/Checks" -- aboard

using System;
using System.Collections.Generic;
using Porchlight.Explore;
using Porchlight.Rail;

static class AboardCheck
{
    /// <summary>A frame (s), as the game steps one at 60 frames a second.</summary>
    const double DT = 1.0 / 60;
    /// <summary>A carriage's floor over its rails (tiles: Trains.FLOOR, in the Game assembly).</summary>
    const double FLOOR = 0.14;

    public static int Run()
    {
        var fails = new List<string>();
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails.Add(what);
        }

        // A jump aboard: stepped by Fall alone, as the view does while the train walks you.
        {
            var p = new Player("p", 0, 0);
            p.Jump();
            double peak = 0, t = 0;
            while (p.lift > 0 && t < 5)
            {
                p.Fall(DT);
                peak = Math.Max(peak, p.lift);
                t += DT;
            }
            Expect(p.lift == 0 && p.rise == 0, $"a jump aboard comes back down onto the floor ({t:0.00} s)");
            Expect(t > 0.2 && t < 1, $"and takes as long as a jump on the ground ({t:0.00} s)");
            Expect(peak > 0.1 && peak < 0.4, $"and goes about as high ({peak:0.00} tiles)");
            p.Jump();
            Expect(p.lift > 0, "down again, you can jump again");
        }

        // Let go of jump early: a shorter hop, still down.
        {
            var p = new Player("p", 0, 0);
            p.Jump();
            p.jumpHeld = false;
            double peak = 0, t = 0;
            while (p.lift > 0 && t < 5)
            {
                p.Fall(DT);
                peak = Math.Max(peak, p.lift);
                t += DT;
            }
            Expect(p.lift == 0, $"a hop (jump let go at once) comes down too ({t:0.00} s, {peak:0.00} tiles up)");
        }

        // Jump asked for just before landing: off again as you land, as on the ground.
        {
            var p = new Player("p", 0, 0);
            p.Jump();
            bool asked = false, again = false;
            for (double t = 0; t < 3; t += DT)
            {
                if (!asked && p.rise < 0 && p.lift < 0.05)
                {
                    p.Jump();
                    asked = true;
                }
                double before = p.lift;
                p.Fall(DT);
                if (asked && before > 0 && p.lift > 0 && p.rise > 0) again = true;
                if (again) break;
            }
            Expect(asked && again, "a jump asked for on the way down goes off as you land");
        }

        // Someone else stood aboard, drawn on the carriage's floor, never the ground under it.
        foreach (var (where, floor) in new[] { ("on the flat", FLOOR), ("over a bridge", RailLine.BRIDGE_HEIGHT + FLOOR) })
        {
            // Never sat at a picnic (no bench), and one who got up from one long ago (its height kept, fully stood).
            Expect(Math.Abs(Together.SittingFloor(floor, 0, 0) - floor) < 1e-9, $"someone stood aboard {where} is on its floor ({floor:0.00})");
            Expect(Math.Abs(Together.SittingFloor(floor, 0.3, 0) - floor) < 1e-9, $"and still is, having sat at a picnic before they boarded");
        }

        // A picnic's bench on the ground eases as it always did: from the ground (0) to the bench's top and back.
        {
            const double BENCH = 0.3;
            bool same = true;
            for (double k = 0; k <= 1; k += 0.125)
                same &= Math.Abs(Together.SittingFloor(0, BENCH, k) - BENCH * k) < 1e-9;
            Expect(same, "sitting down at a picnic, and getting up, eases between the ground and the bench as before");
            Expect(Together.SittingFloor(0, BENCH, 1) == BENCH, "sat, they're on the bench's top");
        }

        Console.WriteLine(fails.Count == 0 ? "aboard: all ok" : $"aboard: {fails.Count} failed");
        return fails.Count == 0 ? 0 : 1;
    }
}

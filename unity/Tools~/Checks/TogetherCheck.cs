// Hugs, high fives and picnics (Explore/Together.cs): what each player's doing
// reads back as the room writes it, and a picnic's seats are where they should
// be: laid by someone, its seat 0 is where they stood, facing the way they faced;
// every seat faces the table and keeps clear of the others; a free seat is found
// only near enough, and never a taken one; and two people stand for a hug or a
// high five the right distance apart, facing each other.
//
//   dotnet run --project "unity/Tools~/Checks" -- together

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;

static class TogetherCheck
{
    public static int Run()
    {
        var fails = new List<string>();
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails.Add(what);
        }

        // The wire.
        foreach (var s in new[] { "hug,abc123", "five,XyZ", "hug,#12", "five,#0", "sit,7,0", "sit,12,3" })
            Expect(Act.Parse(s).ToString() == s, $"\"{s}\" reads back as written");
        var hug = Act.Parse("hug,abc");
        Expect(hug.kind == ActKind.Hug && hug.partner == "abc" && hug.record == -1 && hug.IsGesture, "a hug with a player names them");
        var folk = Act.Parse("five,#42");
        Expect(folk.kind == ActKind.Five && folk.record == 42 && folk.partner == null, "a high five with a townsperson names their record");
        var sat = Act.Parse("sit,9,2");
        Expect(sat.kind == ActKind.Sit && sat.picnic == "9" && sat.seat == 2 && !sat.IsGesture, "sat at a picnic names it and the seat");
        foreach (var s in new[] { "", "dance,abc", "hug", "hug,", "five,#x", "five,#-3", "sit,1", "sit,1,4", "sit,1,-1", "sit,1,x" })
            Expect(Act.Parse(s).kind == ActKind.None, $"\"{s}\" is nothing");
        Expect(Act.None.ToString() == "", "nothing is written as nothing");

        // A picnic laid by someone stood at a spot, facing each of a turn's eight ways.
        for (int i = 0; i < 8; i++)
        {
            double facing = i * Math.PI / 4 - 1;
            var you = new Vec2(20.3, 41.7);
            var (table, heading) = Picnics.LaidBy(you, facing);
            var (seat0, seatHeading) = Picnics.Seat(table, heading, 0);
            Expect(Numbers.Hypot(seat0.x - you.x, seat0.y - you.y) < 1e-9, $"facing {facing:0.00}: seat 0 is where they stood");
            Expect(Math.Abs(Orbit.ShortestTurn(seatHeading, facing)) < 1e-9, $"facing {facing:0.00}: sat facing the way they faced");
            double ahead = (table.x - you.x) * Math.Sin(facing) + (table.y - you.y) * Math.Cos(facing);
            Expect(ahead > 0.1, $"facing {facing:0.00}: the table's in front of them ({ahead:0.00} tiles)");
            var seats = new List<Vec2>();
            for (int k = 0; k < Picnics.SEATS; k++)
            {
                var (at, h) = Picnics.Seat(table, heading, k);
                double dx = table.x - at.x, dy = table.y - at.y, d = Numbers.Hypot(dx, dy);
                Expect((dx * Math.Sin(h) + dy * Math.Cos(h)) / d > 0.5, $"facing {facing:0.00}: seat {k} faces the table");
                Expect(d < Picnics.DEPTH / 2 + 0.05, $"facing {facing:0.00}: seat {k} is at the table ({d:0.000} tiles from its middle)");
                foreach (var o in seats) Expect(Numbers.Hypot(o.x - at.x, o.y - at.y) > 0.2, $"facing {facing:0.00}: seat {k} is clear of the others");
                seats.Add(at);
            }
            var foot = Picnics.Footprint(table, heading);
            Expect(foot.Length == 5 + Picnics.SEATS, $"facing {facing:0.00}: the footprint's corners, middle and seats");
        }

        // Finding a free seat.
        {
            var table = new Vec2(10, 10);
            double heading = 0.7;
            var (s1, _) = Picnics.Seat(table, heading, 1);
            Expect(Picnics.NearestFree(table, heading, s1, null) == 1, "stood on seat 1: seat 1");
            Expect(Picnics.NearestFree(table, heading, s1, new[] { false, true, false, false }) is int k && k >= 0 && k != 1, "seat 1 taken: another");
            Expect(Picnics.NearestFree(table, heading, s1, new[] { true, true, true, true }) == -1, "every seat taken: none");
            Expect(Picnics.NearestFree(table, heading, new Vec2(13, 10), null) == -1, "across the park: none");
        }

        // Stood for a hug and a high five.
        foreach (var kind in new[] { ActKind.Hug, ActKind.Five })
        {
            var them = new Vec2(5, 5);
            var (at, h) = Together.Stance(new Vec2(5.8, 5.6), them, Together.Gap(kind), 0);
            double d = Numbers.Hypot(at.x - them.x, at.y - them.y);
            Expect(Math.Abs(d - Together.Gap(kind)) < 1e-9, $"{kind}: {Together.Gap(kind)} tiles apart");
            double dx = them.x - at.x, dy = them.y - at.y;
            Expect((dx * Math.Sin(h) + dy * Math.Cos(h)) / d > 0.999, $"{kind}: facing them");
            var (same, _) = Together.Stance(them, them, Together.Gap(kind), 1.0);
            Expect(Math.Abs(Numbers.Hypot(same.x - them.x, same.y - them.y) - Together.Gap(kind)) < 1e-9, $"{kind}: stood right on them, stepped back to the gap");
        }
        Expect(Together.KindOf(Together.Name(ActKind.Hug)) == ActKind.Hug && Together.KindOf(Together.Name(ActKind.Five)) == ActKind.Five, "kinds by name, both ways");
        Expect(Math.Abs(Together.HUG_S * 1000 - 3000) < 1e-9 && Math.Abs(Together.FIVE_S * 1000 - 1600) < 1e-9, "as long as the room's GESTURE_MS");

        Console.WriteLine(fails.Count == 0 ? "together: all ok" : $"together: {fails.Count} failed");
        return fails.Count == 0 ? 0 : 1;
    }
}

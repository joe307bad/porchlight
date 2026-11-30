// The close camera on foot (Orbit.FootFollow, docs/controls.md): running, it comes round behind you, so holding a
// side arrow turns you round (the push is in the camera's frame); running back at it, it stays put; walking slowly
// across it, it stays put (a strafe); walking away, it follows.
//
//   dotnet run --project "unity/Tools~/Checks" -- camera

using System;
using Porchlight.Explore;

static class CameraCheck
{
    public static int Run()
    {
        int fails = 0;
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails++;
        }
        // Hold a push (its angle from straight away from the camera) at a speed for `secs`: how far the camera turns.
        double Hold(double push, double speed, double secs)
        {
            double cam = 0, dt = 1 / 60.0;
            for (double t = 0; t < secs; t += dt)
            {
                double heading = cam - Math.PI + push; // away from the camera is ChaseYaw(heading) == cam
                double off = Orbit.ShortestTurn(cam, Orbit.ChaseYaw(heading));
                cam += off * Orbit.EaseBy(Orbit.FootFollow(off, speed, false), dt);
            }
            return cam * 180 / Math.PI;
        }
        double run = 3.4, walk = 1.0;
        double left = Hold(Math.PI / 2, run, 3);
        Expect(Math.Abs(left) > 270, $"running with the left arrow held, the camera comes round behind you and you turn ({left:0}° in 3 s)");
        double right = Hold(-Math.PI / 2, run, 3);
        Expect(Math.Abs(right) > 270 && Math.Sign(right) != Math.Sign(left), $"and the right arrow turns you the other way ({right:0}°)");
        double half = Hold(Math.PI / 2, run, 0.5);
        Expect(Math.Abs(half) > 20 && Math.Abs(half) < 90, $"a short press is a short turn, not a spin ({half:0}° in half a second)");
        Expect(Math.Abs(Hold(Math.PI, run, 3)) < 1e-9, "running straight back at the camera, it stays put");
        Expect(Math.Abs(Hold(Math.PI * 0.8, run, 3)) < 1e-9, "and running back at it on a slant too");
        Expect(Math.Abs(Hold(Math.PI / 2, walk, 3)) < 1e-6, "walking slowly across it, it stays put: a strafe");
        Expect(Math.Abs(Hold(Math.PI / 6, walk, 3)) > 5, "walking away on a slant, it follows");
        Expect(Orbit.FootFollow(Math.PI, 1, true) > 0, "auto-walking, it follows wherever the walk goes");
        Expect(Orbit.FootFollow(0, 0, false) == 0, "standing still, it doesn't move");
        Console.WriteLine(fails == 0 ? "camera: all ok" : $"camera: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }
}

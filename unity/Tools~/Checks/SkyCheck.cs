// No stars by day (Game/Rendering/Heavens.cs): the stars' level is Numbers.Edge(0.6, 0.95, dusk), and dusk is 0 by
// day. Unity's Mathf.SmoothStep(0.6, 0.95, 0) is 0.6, not 0, which kept them out at 60% all day.
//
//   dotnet run --project "unity/Tools~/Checks" -c Release -- sky

using System;
using Porchlight.Core;

static class SkyCheck
{
    public static int Run()
    {
        int fails = 0;
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails++;
        }
        double Stars(double dusk) => Numbers.Edge(0.6, 0.95, dusk);
        Expect(Stars(0) == 0, $"by day (dusk 0) no stars ({Stars(0)})");
        Expect(Stars(0.6) == 0, $"none till it's properly dark (dusk 0.6: {Stars(0.6)})");
        Expect(Stars(1) == 1 && Stars(0.95) == 1, "all out at night");
        bool rising = true;
        for (double d = 0; d < 1; d += 0.01) if (Stars(d + 0.01) < Stars(d)) rising = false;
        Expect(rising, "and fading in steadily as it darkens, never back");
        Expect(Math.Abs(Numbers.Edge(0, 1, 0.5) - 0.5) < 1e-12 && Numbers.Edge(0.2, 0.4, -5) == 0 && Numbers.Edge(0.2, 0.4, 5) == 1, "Edge is GLSL's smoothstep");
        Console.WriteLine(fails == 0 ? "sky: all ok" : $"sky: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }
}

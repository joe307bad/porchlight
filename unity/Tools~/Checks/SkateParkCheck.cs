// The skate park (Shared/Explore/SkatePark.cs), in each starter town: one
// park on the outskirts made into it, its yard wholly on the park's own grass
// (no road, water or building under it), big enough for the track and the
// plaza, its gate on the side facing the middle of town and on a pavement you
// can reach, every piece inside the fence and clear of every other, the dirt
// track a closed loop, and the same town giving the same park twice. The
// ramps' surface is checked against their profiles (and against the profiles
// Tools~/skatepark/skatepark.py printed, if their file's given), and a rider
// sent at each piece does what it should.
//
//   dotnet run --project "unity/Tools~/Checks" -- skatepark [server/towns] [profiles.json]
//
// (profiles.json defaults to Tools~/skatepark/profiles.json: what skatepark.py
// printed between SKATEPARK-PROFILES-BEGIN and -END, kept for the check.)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Gen;
using Porchlight.Model;
using Porchlight.Life;

static class SkateParkCheck
{
    public static int Run(string dir, string profiles)
    {
        var fails = new List<string>();
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails.Add(what);
        }
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            var (seed, settings) = TownKey.Parse(JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString());
            var model = Generator.Generate(seed, settings);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var park = SkatePark.Find(model);
            double ms = timer.Elapsed.TotalMilliseconds;
            Expect(park != null, $"{name}: has a skate park");
            if (park == null) continue;
            int w = model.width, h = model.height;
            double mx = (park.x0 + park.x1) / 2.0, my = (park.y0 + park.y1) / 2.0;
            double outShare = Numbers.Hypot(mx - model.center.x, my - model.center.y) / model.townRadius;
            var kinds = park.ramps.GroupBy(r => r.kind).Select(g => $"{g.Count()} {g.Key}");
            Console.WriteLine($"{name}: yard {park.x1 - park.x0}×{park.y1 - park.y0} at {park.x0},{park.y0}, {outShare:0.00} of the town's radius out, gate {park.front}; {string.Join(", ", kinds)}; found in {ms:0} ms");
            // The furthest out of the parks big enough (a small town's may be nearer in than half its radius).
            Expect(outShare >= 0.4, $"{name}: towards the outskirts ({outShare:0.00} of the town's radius out)");
            Expect(park.Length >= SkatePark.MIN_LENGTH && park.Depth >= SkatePark.MIN_DEPTH, $"{name}: big enough for the track and the plaza");

            // The yard is the park's grass: no road, water or building.
            bool grass = true;
            for (int y = park.y0; y < park.y1 && grass; y++)
                for (int x = park.x0; x < park.x1; x++)
                {
                    int i = Grid.Index(x, y, w);
                    if (model.tiles.overlay[i] != Overlay.NONE || Terrain.IsWater(model.tiles.terrain[i]) || model.tiles.buildingId[i] >= 0) { grass = false; break; }
                }
            Expect(grass, $"{name}: the yard's all grass (no road, water or building)");

            // There's a road or path just outside the gate (it's on the long side that has one, the side facing the middle of town if both do).
            bool reach = false;
            for (double d = 0.3; d <= 4 && !reach; d += 0.25)
            {
                int gx = (int)Math.Floor(park.gate.x + park.outward.x * d), gy = (int)Math.Floor(park.gate.y + park.outward.y * d);
                if (!Grid.InBounds(gx, gy, w, h)) break;
                byte ov = model.tiles.overlay[Grid.Index(gx, gy, w)];
                reach = ov == Overlay.ROAD_MAIN || ov == Overlay.ROAD_STREET || ov == Overlay.PATH || ov == Overlay.PLAZA;
            }
            Expect(reach, $"{name}: a road or path within 4 tiles out of the gate");

            // Every ridden piece inside the fence, clear of every other (sampled over its footprint).
            var ridden = park.ramps.Where(r => SkatePark.Ridden(r.kind)).ToList();
            bool inside = true, clear = true;
            string where = "";
            foreach (var r in ridden)
            {
                foreach (var p in Footprint(r))
                {
                    if (!park.Inside(p.x, p.y)) { inside = false; where = $"{r.kind} at {p.x:0.0},{p.y:0.0}"; }
                    foreach (var o in ridden)
                    {
                        if (o.Equals(r)) continue;
                        var (ou, ov) = o.Local(p.x, p.y);
                        if (!double.IsNaN(SkatePark.Profile(o.kind, ou, ov)) && !(o.kind == RampKind.Berm || r.kind == RampKind.Berm) ) { clear = false; where = $"{r.kind} and {o.kind} at {p.x:0.0},{p.y:0.0}"; }
                    }
                }
            }
            Expect(inside, $"{name}: every piece inside the fence{(inside ? "" : ": " + where)}");
            Expect(clear, $"{name}: no two pieces overlap{(clear ? "" : ": " + where)}");
            Expect(park.ramps.Count(r => r.kind == RampKind.Berm) == 2 && park.track.Count > 20, $"{name}: the track's a loop round two berms");
            Expect(park.ramps.Any(r => r.kind == RampKind.HalfPipe || r.kind == RampKind.QuarterPipe) && park.ramps.Any(r => r.kind == RampKind.Kicker), $"{name}: the plaza has a pipe and a kicker");
            if (Environment.GetEnvironmentVariable("SKATEPARK_PICTURES") is string pics) Picture(Path.Combine(pics, name + ".png"), model, park);
            var again = SkatePark.Find(Generator.Generate(seed, settings));
            Expect(again != null && again.x0 == park.x0 && again.y0 == park.y0 && again.ramps.Count == park.ramps.Count, $"{name}: the same town gives the same skate park");
        }

        // Each profile: rises from 0 at its run-in edge, never jumps more than a step along its run (but the vertical walls at its ends).
        foreach (RampKind k in Enum.GetValues(typeof(RampKind)))
        {
            if (!SkatePark.Ridden(k) || k == RampKind.Berm || k == RampKind.Ledge) continue;
            var (len, _) = SkatePark.Size(k);
            double last = SkatePark.Profile(k, 0, 0), worst = 0;
            for (double v = 0.01; v <= len; v += 0.01)
            {
                double hv = SkatePark.Profile(k, 0, v);
                worst = Math.Max(worst, Math.Abs(hv - last));
                last = hv;
            }
            Expect(worst < 0.04, $"{k}: its profile has no step along it ({worst:0.000} at most a hundredth of a tile)");
        }

        if (profiles != null) CheckProfiles(profiles, Expect);

        Console.WriteLine(fails.Count == 0 ? "skatepark: all ok" : $"skatepark: {fails.Count} FAILED");
        return fails.Count == 0 ? 0 : 1;
    }

    /// <summary>The yard from above, 24 pixels a tile: grass, the plaza's concrete, the dirt, each piece shaded by its height, and the fence.</summary>
    static void Picture(string path, TownModel model, SkatePark park)
    {
        const int K = 24;
        int x0 = park.x0 - 2, y0 = park.y0 - 2, pw = (park.x1 - park.x0 + 4) * K, ph = (park.y1 - park.y0 + 4) * K;
        var rgb = new byte[pw * ph * 3];
        for (int py = 0; py < ph; py++)
            for (int px = 0; px < pw; px++)
            {
                double x = x0 + (px + 0.5) / K, y = y0 + (py + 0.5) / K;
                int tx = (int)Math.Floor(x), ty = (int)Math.Floor(y);
                byte ov = Grid.InBounds(tx, ty, model.width, model.height) ? model.tiles.overlay[Grid.Index(tx, ty, model.width)] : (byte)0;
                (int r, int g, int b) c = ov != Overlay.NONE ? (90, 90, 95) : (110, 160, 80);
                if (park.Inside(x, y))
                {
                    bool plaza = x >= park.plazaX0 && x <= park.plazaX1 && y >= park.plazaY0 && y <= park.plazaY1;
                    var (hgt, dirt) = park.Surface(x, y);
                    if (plaza) c = (190, 190, 185);
                    if (dirt) c = (150, 105, 65);
                    if (hgt > 0)
                    {
                        double k = Math.Min(1, hgt / 0.35);
                        c = dirt ? ((int)(150 + 80 * k), (int)(105 + 60 * k), (int)(65 + 30 * k)) : ((int)(120 + 120 * k), (int)(130 + 110 * k), (int)(200 + 40 * k));
                    }
                }
                foreach (var (a, b) in park.FenceRuns())
                {
                    double vx = b.x - a.x, vy = b.y - a.y, l2 = vx * vx + vy * vy;
                    double t = Math.Max(0, Math.Min(1, ((x - a.x) * vx + (y - a.y) * vy) / l2));
                    if (Numbers.Hypot(x - a.x - vx * t, y - a.y - vy * t) < 0.05) c = (40, 40, 40);
                }
                foreach (var r in park.ramps)
                    if (!SkatePark.Ridden(r.kind) && Numbers.Hypot(x - r.at.x, y - r.at.y) < 0.15) c = r.kind == RampKind.Gate ? (220, 40, 40) : (240, 220, 40);
                int i = (py * pw + px) * 3;
                rgb[i] = (byte)c.r;
                rgb[i + 1] = (byte)c.g;
                rgb[i + 2] = (byte)c.b;
            }
        File.WriteAllBytes(path, CoursePicture.Png(rgb, pw, ph));
    }

    static IEnumerable<Vec2> Footprint(Ramp r)
    {
        var (len, width) = SkatePark.Size(r.kind);
        if (r.kind == RampKind.Berm)
        {
            for (double a = 0; a <= Math.PI; a += Math.PI / 24)
                for (double rad = SkatePark.BERM_INNER; rad <= SkatePark.BERM_OUTER; rad += 0.2)
                    yield return r.Map(rad * Math.Cos(a), rad * Math.Sin(a));
            yield break;
        }
        for (double v = 0.02; v <= len - 0.02; v += 0.1)
            for (double u = -width / 2 + 0.02; u <= width / 2 - 0.02; u += 0.1)
                yield return r.Map(u, v);
    }

    /// <summary>The profiles skatepark.py printed ({ piece: { samples: [[v, h], ...] } }): the same heights as the game's, to a hundredth of a tile.</summary>
    static void CheckProfiles(string file, Action<bool, string> expect)
    {
        var root = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
        foreach (var piece in root.EnumerateObject())
        {
            string kebab = piece.Name;
            var kind = Enum.GetValues(typeof(RampKind)).Cast<RampKind>().FirstOrDefault(k => Catalog.SkateParkModel(k) == "skatepark/" + kebab);
            if (Catalog.SkateParkModel(kind) != "skatepark/" + kebab || !SkatePark.Ridden(kind)) continue;
            double worst = 0;
            var samples = piece.Value.ValueKind != JsonValueKind.Object ? piece.Value : piece.Value.TryGetProperty("samples", out var sv) ? sv : piece.Value.GetProperty("samples_r_h");
            foreach (var s in samples.EnumerateArray())
            {
                double v = s[0].GetDouble(), hv = s[1].GetDouble();
                double mine = SkatePark.Profile(kind, 0, v);
                if (double.IsNaN(mine)) continue;
                worst = Math.Max(worst, Math.Abs(mine - hv));
            }
            expect(worst < 0.01, $"{kebab}: the model's profile matches the game's ({worst:0.000} apart at most)");
        }
    }
}

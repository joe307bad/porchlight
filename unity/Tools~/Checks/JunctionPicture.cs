// Pictures of a town's designed junctions, from above, to look at without Unity:
//
//   dotnet run -c Release --project "unity/Tools~/Checks" -- junctions <town.json | key> <out dir> [rings|slips|pockets|all] [most]
//
// Each picture is one junction, a 24-tile square round it at 24 pixels a tile: the ground as the kerbs cut it
// (carriageway dark, sidewalk pale, land green), a roundabout's island, the buildings (brown), the painted lines
// (white, pocket lines and arrows yellow), the sidewalks walkers follow (thin orange), each lane's line (thin blue) and the turns cars drive (thin cyan; a
// slip road's magenta), water (blue), sand, rock (grey), bridges' sides and yards' fences. Written as PNGs with
// CoursePicture's encoder.
//
// `at:x,y` draws round any point and says what's there (the block and its lots too). HALF=<tiles> sets how far the
// picture reaches each way, and SKELETON=<file> lays an editor's skeleton (as the server keeps it) over the town.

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

static class JunctionPicture
{
    /// <summary>Pixels a tile and half the picture's width in tiles: ZOOM=1 for a closer look (48, 6).</summary>
    static readonly int SCALE = Environment.GetEnvironmentVariable("ZOOM") != null ? 48 : 24;
    static readonly double HALF = Environment.GetEnvironmentVariable("HALF") is string half ? double.Parse(half, System.Globalization.CultureInfo.InvariantCulture) : Environment.GetEnvironmentVariable("ZOOM") != null ? 6 : 12;

    public static int Run(string town, string outDir, string which, int most)
    {
        string key = File.Exists(town) ? JsonDocument.Parse(File.ReadAllText(town)).RootElement.GetProperty("key").GetString() : town;
        var (seed, p) = TownKey.Parse(key);
        // SKELETON=<file>: an editor's skeleton (as the server keeps it) laid over the town.
        string sk = Environment.GetEnvironmentVariable("SKELETON");
        if (sk != null) p.skeleton = Skeleton.FromJson(File.ReadAllText(sk));
        var model = Generator.Generate(seed, GenParams.Normalize(p));
        var layout = Layout.Build(model);
        var net = new RoadNet(model, layout);
        var marks = Markings.Plan(model, layout);
        var d = model.design;
        Directory.CreateDirectory(outDir);
        var nodes = new List<(int node, string why)>();
        foreach (var nd in d.nodes)
        {
            if ((which == "rings" || which == "all") && nd.form == JunctionForm.Roundabout) nodes.Add((nd.node, "ring"));
            else if ((which == "slips" || which == "all") && nd.slips.Count > 0) nodes.Add((nd.node, "slip"));
        }
        if (which == "pockets" || which == "all")
            foreach (var e in d.edges)
                foreach (var pk in e.pockets)
                    if (pk.left)
                    {
                        var edge = model.roads.edges[e.edge];
                        int n = pk.atTo ? edge.to : edge.from;
                        if (!nodes.Exists(q => q.node == n)) nodes.Add((n, "pocket"));
                    }
        if (which.StartsWith("at:"))
        {
            // A picture round any point (at:x,y), and what's on the tile there.
            var xy = which.Substring(3).Split(',');
            var spot = new Vec2(double.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture), double.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture));
            int i = Grid.Index((int)spot.x, (int)spot.y, model.width);
            Console.WriteLine($"tile ({(int)spot.x},{(int)spot.y}): use {layout.use[i]} kerb edge {layout.kerbs.Edge(spot.x, spot.y):0.00}");
            foreach (var r in layout.roads)
                if (Geo.DistToPolyline(spot, r.points) < 3) Console.WriteLine($"    road {layout.roads.IndexOf(r)} {r.kind} width {r.width:0.00} {Geo.DistToPolyline(spot, r.points):0.00} from its middle");
            foreach (var bl in model.blocks)
                if (Geo.PointInPolygon(spot, bl.polygon))
                {
                    int lots = model.lots.Count(l => l.blockId == bl.id);
                    Console.WriteLine($"    block {bl.id} {bl.transect} {bl.era} area {Geo.PolygonArea(bl.polygon):0} points {bl.polygon.Count} lots {lots} holes {bl.holes?.Count ?? 0}");
                    foreach (var l in model.lots.Where(l => l.blockId == bl.id)) Console.WriteLine($"      lot {l.id} frontage {l.frontageEdgeId} area {Geo.PolygonArea(l.polygon):0}");
                }
            Draw(Path.Combine(outDir, $"at-{(int)spot.x}-{(int)spot.y}.png"), model, layout, net, marks, spot);
            return 0;
        }
        int written = 0;
        foreach (var (node, why) in nodes.Take(most))
        {
            var at = model.roads.nodes[node].at;
            string path = Path.Combine(outDir, $"{why}-{node}.png");
            Draw(path, model, layout, net, marks, at);
            Console.WriteLine($"{path}  ({at.x:0.0}, {at.y:0.0})");
            if (Environment.GetEnvironmentVariable("WALKS") != null)
                foreach (var sp in layout.sidewalks.paths)
                    if (sp.points.Exists(q => Geo.Dist(q, at) < 8))
                        Console.WriteLine($"    walk road {sp.road} side {sp.side} {sp.points[0].x:0.00},{sp.points[0].y:0.00} -> {sp.points[sp.points.Count - 1].x:0.00},{sp.points[sp.points.Count - 1].y:0.00} n {sp.points.Count}");
            if (Environment.GetEnvironmentVariable("LANES") != null)
                foreach (var l in net.lanes)
                    if (l.toNode == node || l.fromNode == node)
                        Console.WriteLine($"    lane {l.id} road {l.road} w {layout.roads[l.road].width:0.00} dir {l.dir} start {l.start:0.00} end {l.end:0.00} len {l.roadLength:0.00} off {l.offset:0.00} pocket {l.pocket} fan {l.afterFan}");
            written++;
        }
        Console.WriteLine($"{written} pictures of {nodes.Count} junctions");
        return 0;
    }

    static void Draw(string path, TownModel model, IsoLayout layout, RoadNet net, List<Mark> marks, Vec2 c)
    {
        double x0 = c.x - HALF, y0 = c.y - HALF;
        int w = (int)(2 * HALF * SCALE), h = w;
        var px = new byte[w * h * 3];
        void Set(int qx, int qy, int rgb)
        {
            if (qx < 0 || qy < 0 || qx >= w || qy >= h) return;
            int k = (qy * w + qx) * 3;
            px[k] = (byte)(rgb >> 16);
            px[k + 1] = (byte)(rgb >> 8);
            px[k + 2] = (byte)rgb;
        }
        var kerbs = layout.kerbs ?? Kerbs.Of(model, layout);
        var rings = Markings.Rings(model, layout);
        var buildingAt = new HashSet<(int, int)>();
        foreach (var b in model.buildings) if (b.tiles != null) foreach (var t in b.tiles) buildingAt.Add((t.x, t.y));
        for (int qy = 0; qy < h; qy++)
            for (int qx = 0; qx < w; qx++)
            {
                double x = x0 + (qx + 0.5) / SCALE, y = y0 + (qy + 0.5) / SCALE;
                double e = kerbs.Edge(x, y);
                int rgb = e < 0 ? 0x5a5a5a : e < Kerbs.REACH ? 0xd8d2c4 : 0x9cbf7c;
                int tx = (int)Math.Floor(x), ty = (int)Math.Floor(y);
                if (e >= Kerbs.REACH && Grid.InBounds(tx, ty, model.width, model.height))
                {
                    byte t = model.tiles.terrain[Grid.Index(tx, ty, model.width)];
                    if (t == Terrain.WATER_SHALLOW || t == Terrain.WATER_DEEP) rgb = 0x7fb6e0;
                    else if (t == Terrain.SAND) rgb = 0xe6d7a0;
                    else if (t == Terrain.ROCK) rgb = 0x8c8c8c;
                }
                if (e >= Kerbs.REACH && buildingAt.Contains(((int)Math.Floor(x), (int)Math.Floor(y)))) rgb = 0x8a5a3c;
                foreach (var (ra, rr) in rings)
                {
                    double dd = Geo.Dist(new Vec2(x, y), ra);
                    if (dd < rr - 0.62) rgb = 0x6f9f55;
                    else if (dd < rr - 0.5) rgb = 0xc8c0b0;
                }
                Set(qx, qy, rgb);
            }
        void Line(IReadOnlyList<Vec2> pts, double width, int rgb)
        {
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var a = pts[i];
                var b = pts[i + 1];
                double r = Math.Max(0.5 / SCALE, width / 2);
                int ax = (int)((Math.Min(a.x, b.x) - r - x0) * SCALE) - 1, bx = (int)((Math.Max(a.x, b.x) + r - x0) * SCALE) + 1;
                int ay = (int)((Math.Min(a.y, b.y) - r - y0) * SCALE) - 1, by = (int)((Math.Max(a.y, b.y) + r - y0) * SCALE) + 1;
                for (int qy = Math.Max(0, ay); qy <= Math.Min(h - 1, by); qy++)
                    for (int qx = Math.Max(0, ax); qx <= Math.Min(w - 1, bx); qx++)
                        if (Geo.DistToSegment(new Vec2(x0 + (qx + 0.5) / SCALE, y0 + (qy + 0.5) / SCALE), a, b) <= r) Set(qx, qy, rgb);
            }
        }
        bool Near(IReadOnlyList<Vec2> pts) => pts.Any(q => Math.Abs(q.x - c.x) < HALF + 2 && Math.Abs(q.y - c.y) < HALF + 2);
        // Bridges (their decks' outlines, stone) and fences (brown).
        foreach (var br in layout.bridges)
            if (Near(br.points))
            {
                double half = Layout.BridgeHalf(br);
                Line(Layout.OffsetPolyline(br.points, half), 0.12, 0x707070);
                Line(Layout.OffsetPolyline(br.points, -half), 0.12, 0x707070);
            }
        foreach (var f in layout.fences)
        {
            if (Math.Abs(f.x - c.x) > HALF + 1 || Math.Abs(f.y - c.y) > HALF + 1) continue;
            Vec2 a, b;
            switch (f.side)
            {
                case Facing.N: a = new Vec2(f.x + f.cut0, f.y); b = new Vec2(f.x + 1 - f.cut1, f.y); break;
                case Facing.S: a = new Vec2(f.x + f.cut0, f.y + 1); b = new Vec2(f.x + 1 - f.cut1, f.y + 1); break;
                case Facing.W: a = new Vec2(f.x, f.y + f.cut0); b = new Vec2(f.x, f.y + 1 - f.cut1); break;
                default: a = new Vec2(f.x + 1, f.y + f.cut0); b = new Vec2(f.x + 1, f.y + 1 - f.cut1); break;
            }
            Line(new List<Vec2> { a, b }, 0.08, 0x7a4a20);
        }
        foreach (var m in marks)
            if (Near(m.points)) Line(m.points, Math.Max(m.width, 0.06), m.kind == MarkKind.PocketLine || m.kind == MarkKind.Arrow ? 0xf0d040 : 0xffffff);
        foreach (var sp in layout.sidewalks.paths)
            if (Near(sp.points)) Line(sp.points, 0.04, 0xe07020);
        foreach (var lane in net.lanes)
        {
            if (lane.closed) continue;
            var pts = new List<Vec2>();
            for (double t = lane.start; t <= lane.end; t += 0.2) pts.Add(net.LanePoint(lane, t).at);
            if (pts.Count > 1 && Near(pts)) Line(pts, 0.04, 0x3060ff);
        }
        foreach (var m in net.movements)
            if (m.points != null && Near(m.points)) Line(m.points, 0.04, m.slip ? 0xff30ff : 0x30e0e0);
        File.WriteAllBytes(path, CoursePicture.Png(px, w, h));
    }
}

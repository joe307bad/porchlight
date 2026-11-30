// A busy corner (Shared/Life/Walking.cs, Walkways.CrowdSpot): in each starter town, at a
// signal's crossing, four dozen people come to cross in under a minute at night, from
// behind along the sidewalk, from round the corner and from the far side, with others
// walking past round the corner, while the lights go round. Each tenth of a second (the
// server's tick) it measures what's drawn of them:
//
//   - nobody steps further in a tick than their pace allows (a jump);
//   - nobody walks backwards: someone moving faces the way they go (bar a turn round: TURNS). A client carries each
//     person on along their facing between the server's words (WorldSync.Step, sim's Delta),
//     so someone walking one way facing the other is drawn going on, then pulled back;
//   - nobody comes within 0.5 m (two bodies' 0.25 m) of someone standing in the crowd (bar a
//     brush: BRUSHES), and
//     those leaving it together keep that apart over the crossing;
//   - a client following the server (Delta's words into WorldSync, drawn at 60 a second)
//     never steps back against the way the server has someone going.
//
//   dotnet run --project "unity/Tools~/Checks" -c Release -- corner [server/towns]
//   (CORNER_DEBUG=1 prints each miss, and who was where.)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Gen;
using Porchlight.Life;

static class CornerCheck
{
    /// <summary>Two bodies' radii, 0.25 m each (a tile is 4 m).</summary>
    const double BODY = 0.125;
    /// <summary>The server's tick (s), and the client's frames in one.</summary>
    const double TICK = 0.1;
    const int FRAMES = 6;
    /// <summary>How many come, and how often (s).</summary>
    const int COME = 48;
    const double EVERY = 1.1;
    /// <summary>How long it's watched (s).</summary>
    const double WATCH = 200;
    /// <summary>
    /// What's let by, in each town. A tick or two of turning round: let over while still stepping in to their spot, or
    /// joining just past one. A brush of shoulders (0.3 m between middles) going past the crowd's front round a sharp
    /// corner. A client settling a few centimetres back as someone stops in their spot.
    /// </summary>
    const int TURNS = 3, BRUSHES = 20, SETTLES = 12;
    const double BRUSH = 0.3 / 4, SETTLE = 0.06 / 4;

    public static int Run(string dir)
    {
        var fails = new List<string>();
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails.Add(what);
        }
        long night = TownClock.At(TownClock.DayOf(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()), 3 * TownClock.HOUR);
        foreach (var f in Directory.GetFiles(dir, "*.json").Where(f => !f.EndsWith(".roads.json")).OrderBy(f => f))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            var (seed, settings) = TownKey.Parse(JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("key").GetString());
            var model = Generator.Generate(seed, settings);
            var layout = Layout.Build(model);
            var traffic = new Traffic(model, layout, null, new Rng("corner"), _ => 0);
            traffic.StartAt(night);
            var life = traffic.life;
            var walks = layout.sidewalks;
            Vec2 End(int e) => (e & 1) == 0 ? walks.paths[e >> 1].points[0] : walks.paths[e >> 1].points[walks.paths[e >> 1].points.Count - 1];
            // A point `back` tiles along a sidewalk from end `e`.
            Vec2 Back(int e, double back)
            {
                var path = walks.paths[e >> 1];
                return SidewalkWalk.PointAlong(path, (e & 1) == 0 ? back : path.Length - back);
            }
            WalkPiece CrossingOf(List<WalkPiece> way) => way?.FirstOrDefault(p => p.node >= 0);

            // The busiest kind of corner: a signal's crossing with a long sidewalk up to it, and one round the corner.
            int e0 = -1, e1 = -1, side = -1;
            foreach (long key in walks.crossings.OrderBy(k => k))
            {
                int a = (int)(key / 1000003), b = (int)(key % 1000003);
                if (walks.paths[a >> 1].Length < 5 || walks.paths[b >> 1].Length < 2.5) continue;
                var cross = CrossingOf(life.walkways.Route(Back(a, 3), Back(b, 1.5)));
                if (cross == null || cross.from != a || !life.net.junctions.TryGetValue(cross.node, out var j) || j.control != Control.Signal) continue;
                // Round the corner: another sidewalk's end by this one's, reached without crossing.
                int round = -1;
                for (int e = 0; e < walks.paths.Count * 2; e++)
                {
                    if (e >> 1 == a >> 1 || e >> 1 == b >> 1 || walks.paths[e >> 1].Length < 2.5 || Geo.Dist(End(e), End(a)) > 0.8) continue;
                    if (CrossingOf(life.walkways.Route(Back(a, 3), Back(e, 1.5))) != null) continue;
                    round = e;
                    break;
                }
                if (round < 0) continue;
                e0 = a;
                e1 = b;
                side = round;
                break;
            }
            Expect(e0 >= 0, $"{name}: a signal's crossing with a long sidewalk up to it");
            if (e0 < 0) continue;
            var corner = End(e0);

            // Who comes: people indoors with nothing to do for hours.
            var free = life.people.Where(p => p.where == Where.Inside && p.trip == null && p.walk == null && p.kind != PersonKind.Through).Take(COME).ToList();
            var plan = new List<(double at, Person p, Vec2 from, Vec2 to)>();
            for (int i = 0; i < free.Count; i++)
            {
                double at = 2 + i * EVERY;
                switch (i % 6)
                {
                    case 0: case 1: case 2: plan.Add((at, free[i], Back(e0, 4 + (i % 3) * 0.4), Back(e1, 1.5))); break;
                    case 3: plan.Add((at, free[i], Back(e1, 2), Back(e0, 4.6))); break;
                    case 4: plan.Add((at, free[i], Back(e0, 4.2), Back(side, 1.5))); break;
                    default: plan.Add((at, free[i], Back(side, 2), Back(e1, 1.5))); break;
                }
            }
            var ours = new HashSet<int>(free.Select(p => p.id));
            var kindOf = free.Select((p, i) => (p.id, i % 6)).ToDictionary(x => x.id, x => x.Item2);
            bool debug = Environment.GetEnvironmentVariable("CORNER_DEBUG") != null;
            int told = 0;
            string Say(Person p) => p.walk == null ? $"#{p.id} off" : $"#{p.id} k{kindOf[p.id]} piece {p.piece}/{p.walk.Count} node {p.walk[p.piece].node} from {p.walk[p.piece].from} w0 {(p.w0 < 0 ? -1 : life.Now - p.w0)} spot {p.crowdSpot} fromCrowd {p.fromCrowd} look {p.lookAhead} pace {p.pace:0.000} v {p.wSpeed:0.000} at {life.PersonPoint(p).at.x:0.000},{life.PersonPoint(p).at.y:0.000}";
            void Tell(string what, params Person[] who)
            {
                if (!debug || told++ > 3000) return;
                Console.WriteLine($"  {life.Now - night} ms {what}: " + string.Join(" | ", who.Select(Say)));
            }

            // A client following them: the server's records through Delta into WorldSync.
            var server = free.Select(_ => (Walker)Pedestrian.Puppet("x", 1)).ToList();
            var client = free.Select(_ => (Walker)Pedestrian.Puppet("x", 1)).ToList();
            var sync = new WorldSync();
            var delta = new Porchlight.Sim.Delta();
            var noCars = new byte[0];
            bool heard = false;

            var was = new Dictionary<int, Vec2>();
            int next = 0, ticks = (int)(WATCH / TICK);
            int jumps = 0, backwards = 0, standClips = 0, leaveClips = 0, clientBack = 0, waitedMost = 0;
            double worstJump = 0, nearestStand = double.PositiveInfinity, nearestLeave = double.PositiveInfinity, worstClientBack = 0;
            var standPairs = new HashSet<(int, int)>();
            var leavePairs = new HashSet<(int, int)>();
            for (int t = 0; t < ticks; t++)
            {
                double now = t * TICK;
                while (next < plan.Count && plan[next].at <= now)
                {
                    var (_, p, from, to) = plan[next++];
                    life.StartWalk(p, from, to);
                }
                traffic.RunTo(night + (long)Math.Round((now + TICK) * 1000), null, TICK);

                // What's drawn of them now.
                var drawn = new Dictionary<int, (Vec2 at, Vec2 along, bool standing, bool leaving, int from)>();
                for (int i = 0; i < free.Count; i++)
                {
                    var p = free[i];
                    var s = server[i];
                    if (p.walk == null || p.piece >= p.walk.Count)
                    {
                        s.hidden = true;
                        s.speed = 0;
                        was.Remove(p.id);
                        continue;
                    }
                    var (at, along) = life.PersonPoint(p);
                    var piece = p.walk[p.piece];
                    // In their spot (not still walking up to it).
                    bool standing = p.w0 < 0 && p.crowdSpot >= 0 && Geo.Dist(at, life.walkways.CrowdSpot(piece.from, p.crowdSpot)) < 1e-9;
                    bool leaving = p.w0 >= 0 && p.crossing >= 0 && p.fromCrowd;
                    drawn[p.id] = (at, along, standing, leaving, piece.from);
                    if (standing) waitedMost = Math.Max(waitedMost, life.CrowdAt(piece.from)?.Count(x => x >= 0) ?? 0);
                    if (was.TryGetValue(p.id, out var before))
                    {
                        double dx = at.x - before.x, dy = at.y - before.y, d = Numbers.Hypot(dx, dy);
                        double allowed = 1.6 * p.pace * TICK + 0.002;
                        worstJump = Math.Max(worstJump, d / (p.pace * TICK));
                        if (d > allowed) { jumps++; Tell($"jump {d / (p.pace * TICK):0.0}x", p); }
                        if (d > 0.25 * p.pace * TICK && (dx * along.x + dy * along.y) / d < -0.2) { backwards++; Tell("backwards", p); }
                    }
                    was[p.id] = at;
                    // As Traffic poses a walker: where they are, their facing, and their speed from the step.
                    double h = DetMath.Atan2(along.x, along.y);
                    if (!s.hidden) s.Moved(at.x - s.x, at.y - s.y, TICK);
                    else s.speed = 0;
                    s.hidden = false;
                    s.x = at.x;
                    s.y = at.y;
                    s.heading = h;
                }

                // Nobody within 0.5 m of someone standing in the crowd; those leaving it together kept apart.
                var ids = drawn.Keys.OrderBy(k => k).ToList();
                for (int a = 0; a < ids.Count; a++)
                    for (int b = a + 1; b < ids.Count; b++)
                    {
                        var A = drawn[ids[a]];
                        var B = drawn[ids[b]];
                        double d = Geo.Dist(A.at, B.at);
                        if (d > 1) continue;
                        if (A.standing || B.standing)
                        {
                            nearestStand = Math.Min(nearestStand, d);
                            if (d < BODY - 1e-9)
                            {
                                standClips++;
                                Tell($"stand clip {d * 4:0.00} m", life.people[ids[a]], life.people[ids[b]]);
                                standPairs.Add((ids[a], ids[b]));
                            }
                        }
                        else if (A.leaving && B.leaving && A.from == B.from)
                        {
                            nearestLeave = Math.Min(nearestLeave, d);
                            if (d < BODY - 1e-9)
                            {
                                leaveClips++;
                                Tell($"leave clip {d * 4:0.00} m", life.people[ids[a]], life.people[ids[b]]);
                                leavePairs.Add((ids[a], ids[b]));
                            }
                        }
                    }

                // The client: the server's word this tick, then a tick of frames.
                var bytes = WorldSync.EncodePeople(server);
                var word = delta.Next(noCars, bytes, now);
                if (!heard)
                {
                    sync.Receive(noCars, bytes);
                    heard = true;
                }
                else sync.ReceiveDelta(word);
                var start = client.Select(c => new Vec2(c.x, c.y)).ToList();
                for (int k = 0; k < FRAMES; k++)
                {
                    var before = client.Select(c => new Vec2(c.x, c.y)).ToList();
                    sync.Step(TICK / FRAMES, new List<TrafficCar>(), client);
                    for (int i = 0; i < free.Count; i++)
                    {
                        if (client[i].hidden || server[i].hidden || !drawn.ContainsKey(free[i].id) || server[i].speed < 0.02) continue;
                        // The way the server has them going: their facing.
                        double fx = Math.Sin(server[i].heading), fy = Math.Cos(server[i].heading);
                        double back = -((client[i].x - before[i].x) * fx + (client[i].y - before[i].y) * fy);
                        if (back > 0.002)
                        {
                            clientBack++;
                            worstClientBack = Math.Max(worstClientBack, back);
                        }
                    }
                }
            }
            string M(double d) => double.IsInfinity(d) ? "-" : $"{d * 4:0.00} m";
            Console.WriteLine($"     {name}: junction crossing from sidewalk end {e0}, {free.Count} came, the biggest crowd {waitedMost}");
            Expect(jumps == 0, $"{name}: nobody steps further in a tick than their pace allows ({jumps} jumps; the worst {worstJump:0.0}× their pace)");
            Expect(backwards <= TURNS, $"{name}: nobody walks backwards, bar a turn or two ({backwards} ticks walking against their facing)");
            Expect(standClips <= BRUSHES && nearestStand >= BRUSH, $"{name}: nobody within 0.5 m of someone standing in the crowd, bar a brush ({standClips} ticks, {standPairs.Count} pairs; the nearest {M(nearestStand)})");
            Expect(leaveClips == 0, $"{name}: those leaving the crowd together keep 0.5 m apart ({leaveClips} ticks, {leavePairs.Count} pairs; the nearest {M(nearestLeave)})");
            Expect(clientBack <= SETTLES && worstClientBack <= SETTLE, $"{name}: a client following the server never steps someone back against their way, bar settling ({clientBack} frames; the worst {worstClientBack * 4 * 100:0} cm)");
        }
        Console.WriteLine(fails.Count == 0 ? "corner: all ok" : $"corner: {fails.Count} failure(s)");
        return fails.Count == 0 ? 0 : 1;
    }
}

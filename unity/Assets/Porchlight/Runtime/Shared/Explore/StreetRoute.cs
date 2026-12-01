// The way from one spot to another along the streets: onto the nearest
// street, along streets (the main roads and straight on, rather than the
// shortest zigzag: see Between), and at the last off the street to the spot
// itself. Used for the game's directions (guiding you, finding someone, a
// trip) and by chasing cars. Pure.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Model;

namespace Porchlight.Explore
{
    public sealed class StreetRoute
    {
        /// <summary>From `from`, along the street centrelines, to `to`.</summary>
        public List<Vec2> points = new List<Vec2>();
        /// <summary>Each street in turn, for directions (Directions.ForDrive).</summary>
        public List<Stretch> stretches = new List<Stretch>();

        sealed class Road
        {
            public RoadStroke stroke;
            public List<double> at;
            public double Length => at[at.Count - 1];
        }

        /// <summary>A town's roads made ready to find ways over: how far along each its points are, and which meet at each junction.</summary>
        sealed class Net
        {
            public readonly List<Road> roads = new List<Road>();
            public readonly Dictionary<int, List<int>> byNode = new Dictionary<int, List<int>>();
            /// <summary>Which way you're heading as you drive into each road's ends (road * 2 + 0 its start, + 1 its end); leaving by that end is the opposite.</summary>
            public readonly List<Vec2> arrive = new List<Vec2>();

            public Net(IReadOnlyList<RoadStroke> strokes)
            {
                foreach (var r in strokes)
                {
                    var at = new List<double> { 0 };
                    for (int k = 1; k < r.points.Count; k++) at.Add(at[k - 1] + Geo.Dist(r.points[k], r.points[k - 1]));
                    var road = new Road { stroke = r, at = at };
                    roads.Add(road);
                    arrive.Add(Along(road, 0.3, -1));
                    arrive.Add(Along(road, road.Length - 0.3, 1));
                }
                for (int i = 0; i < roads.Count; i++)
                {
                    if (roads[i].stroke.kind == RoadKind.Path || roads[i].Length <= 1e-6) continue;
                    foreach (int n in new[] { roads[i].stroke.from, roads[i].stroke.to })
                    {
                        if (!byNode.TryGetValue(n, out var list)) byNode[n] = list = new List<int>();
                        list.Add(i);
                    }
                }
            }
        }

        /// <summary>Each town's roads, made ready once (a chase's cars ask for ways many times a second).</summary>
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<RoadStroke>, Net> nets =
            new System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<RoadStroke>, Net>();

        /// <summary>
        /// The way from `from` to `to` over these roads (footpaths left out); null if there are no streets.
        /// It's the way a local would give: along the main roads and straight on where it can, rather than
        /// the very shortest zigzag block by block (`shortest`: that one instead, for comparing).
        /// </summary>
        public static StreetRoute Between(IReadOnlyList<RoadStroke> strokes, Vec2 from, Vec2 to, bool shortest = false)
        {
            var net = nets.GetValue(strokes, s => new Net(s));
            var roads = net.roads;
            bool Usable(int i) => roads[i].stroke.kind != RoadKind.Path && roads[i].Length > 1e-6;
            int Nearest(Vec2 q)
            {
                int best = -1;
                double bestD = double.PositiveInfinity;
                for (int i = 0; i < roads.Count; i++)
                {
                    if (!Usable(i)) continue;
                    double d = Geo.DistToPolyline(q, roads[i].stroke.points);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = i;
                    }
                }
                return best;
            }
            int ra = Nearest(from), rb = Nearest(to);
            if (ra < 0 || rb < 0) return null;
            double sa = Geo.ArcPosition(from, roads[ra].stroke.points);
            double sb = Geo.ArcPosition(to, roads[rb].stroke.points);

            // Legs: (road, s0, s1) in the order driven.
            var legs = new List<(int road, double s0, double s1)>();
            if (ra == rb) legs.Add((ra, sa, sb));
            else
            {
                var middle = Search(net, ra, sa, rb, sb, shortest, out int startNode, out int end);
                if (middle == null) legs.Add((ra, sa, sa)); // Not joined up: as far as the street you're on.
                else
                {
                    var a = roads[ra];
                    var b = roads[rb];
                    legs.Add((ra, sa, startNode == a.stroke.to ? a.Length : 0));
                    legs.AddRange(middle);
                    legs.Add((rb, end == b.stroke.from ? 0 : b.Length, sb));
                }
            }

            var o = new StreetRoute();
            o.points.Add(from);
            foreach (var (road, s0, s1) in legs)
            {
                var r = roads[road];
                foreach (var q in Slice(r, s0, s1)) if (o.points.Count == 0 || Geo.Dist(o.points[o.points.Count - 1], q) > 1e-6) o.points.Add(q);
                double length = Math.Abs(s1 - s0);
                if (length < 1e-6) continue;
                int d = s1 >= s0 ? 1 : -1;
                o.stretches.Add(new Stretch
                {
                    road = road,
                    length = length,
                    start = Along(r, s0 + 0.3 * d * Math.Min(1, length / 0.6), d),
                    end = Along(r, s1 - 0.3 * d * Math.Min(1, length / 0.6), d),
                });
            }
            o.points.Add(to);
            return o;
        }

        /// <summary>
        /// Turning costs up to this many tiles of driving (a U-turn; a right angle half that), so of ways about
        /// as long, the one with the fewest turns wins: straight on past the side streets, not block by block.
        /// </summary>
        const double TURN_COST = 10;
        /// <summary>A tile along an arterial (the main roads through town) counts as this much of one on a local street.</summary>
        const double ARTERIAL = 0.7;
        /// <summary>And along a collector (the streets gathering the neighbourhoods onto them).</summary>
        const double COLLECTOR = 0.85;

        static double Weight(RoadStroke r, bool shortest) =>
            shortest ? 1 : r.cls == RoadClass.Arterial ? ARTERIAL : r.cls == RoadClass.Collector ? COLLECTOR : 1;

        /// <summary>What turning from heading a to heading b costs (unit vectors).</summary>
        static double Turn(Vec2 a, Vec2 b, bool shortest) => shortest ? 0 : (1 - (a.x * b.x + a.y * b.y)) / 2 * TURN_COST;

        /// <summary>
        /// Dijkstra over (road, the end you've driven to) from s along road ra to sb along road rb, so each
        /// turn at a junction can cost what it takes. The roads driven end to end between the two, in order
        /// (null if they don't join up), with the junction you leave ra by and the one you come onto rb at.
        /// </summary>
        static List<(int, double, double)> Search(Net net, int ra, double sa, int rb, double sb, bool shortest, out int startNode, out int endNode)
        {
            var roads = net.roads;
            int n = roads.Count * 2;
            int finish = n; // n + 0: onto rb at its start; n + 1: at its end.
            var cost = new double[n + 2];
            var prev = new int[n + 2];
            for (int k = 0; k < n + 2; k++)
            {
                cost[k] = double.PositiveInfinity;
                prev[k] = -1;
            }
            var heap = new MinHeap();
            void Reach(int state, double c, int from)
            {
                if (cost[state] <= c) return;
                cost[state] = c;
                prev[state] = from;
                heap.Push(state, c);
            }
            Vec2 Leave(int road, int end) => new Vec2(-net.arrive[road * 2 + end].x, -net.arrive[road * 2 + end].y);
            int Node(int state) => state >= n ? (state == n ? roads[rb].stroke.from : roads[rb].stroke.to) : (state & 1) == 0 ? roads[state >> 1].stroke.from : roads[state >> 1].stroke.to;
            double wa = Weight(roads[ra].stroke, shortest), wb = Weight(roads[rb].stroke, shortest);
            Reach(ra * 2, sa * wa, -1);
            Reach(ra * 2 + 1, (roads[ra].Length - sa) * wa, -1);
            var b = roads[rb].stroke;
            int found = -1;
            var done = new bool[n + 2];
            while (heap.Size > 0)
            {
                int state = heap.Pop();
                if (done[state]) continue;
                done[state] = true;
                if (state >= n)
                {
                    found = state;
                    break;
                }
                int road = state >> 1;
                int node = Node(state);
                double c = cost[state];
                var arriving = net.arrive[state];
                if (road != rb)
                {
                    if (node == b.from) Reach(finish, c + Turn(arriving, Leave(rb, 0), shortest) + sb * wb, state);
                    if (node == b.to) Reach(finish + 1, c + Turn(arriving, Leave(rb, 1), shortest) + (roads[rb].Length - sb) * wb, state);
                }
                if (!net.byNode.TryGetValue(node, out var ways)) continue;
                foreach (int j in ways)
                {
                    if (j == road && ways.Count > 1) continue; // Only turn round at a dead end.
                    var q = roads[j];
                    int leaveEnd = q.stroke.from == node ? 0 : 1;
                    Reach(j * 2 + (1 - leaveEnd), c + q.Length * Weight(q.stroke, shortest) + Turn(arriving, Leave(j, leaveEnd), shortest), state);
                }
            }
            startNode = endNode = -1;
            if (found < 0) return null;
            endNode = Node(found);
            var middle = new List<(int, double, double)>();
            int st = prev[found];
            for (; prev[st] >= 0; st = prev[st])
            {
                int j = st >> 1;
                bool forward = (st & 1) == 1;
                middle.Add((j, forward ? 0 : roads[j].Length, forward ? roads[j].Length : 0));
            }
            startNode = Node(st);
            middle.Reverse();
            return middle;
        }

        static Vec2 PointAt(Road r, double s)
        {
            var pts = r.stroke.points;
            s = Math.Max(0, Math.Min(r.Length, s));
            for (int k = 1; k < pts.Count; k++)
            {
                if (r.at[k] < s && k < pts.Count - 1) continue;
                double seg = r.at[k] - r.at[k - 1];
                double f = seg > 0 ? (s - r.at[k - 1]) / seg : 0;
                return new Vec2(pts[k - 1].x + (pts[k].x - pts[k - 1].x) * f, pts[k - 1].y + (pts[k].y - pts[k - 1].y) * f);
            }
            return pts[0];
        }

        /// <summary>The way along road `r` at arc position s, heading `dir`: a unit vector.</summary>
        static Vec2 Along(Road r, double s, int dir)
        {
            var a = PointAt(r, s - 0.15);
            var b = PointAt(r, s + 0.15);
            double l = Geo.Dist(a, b);
            if (l < 1e-9) return new Vec2(0, 0);
            return new Vec2((b.x - a.x) / l * dir, (b.y - a.y) / l * dir);
        }

        /// <summary>Points along a road from s0 to s1 (either way), ends included.</summary>
        static List<Vec2> Slice(Road r, double s0, double s1)
        {
            var o = new List<Vec2> { PointAt(r, s0) };
            var inner = new List<Vec2>();
            double lo = Math.Min(s0, s1), hi = Math.Max(s0, s1);
            for (int k = 0; k < r.stroke.points.Count; k++) if (r.at[k] > lo && r.at[k] < hi) inner.Add(r.stroke.points[k]);
            if (s1 < s0) inner.Reverse();
            o.AddRange(inner);
            o.Add(PointAt(r, s1));
            return o;
        }
    }
}

// People on foot. A walk is its pieces (Walkways): each a stretch walked at the
// person's pace, start to end, as one interval, so a walker costs nothing between
// the corner they set off from and the next. Walkers pass through each other, but a
// crowded sidewalk (1.5 people a square metre or more) halves their pace.
//
// Crossing at a junction is a request, as a car's turn is: not while a car is
// under way over that road there, not against the lights (walkers go while the
// road they cross is shown red, and only if they'll be over before it changes), and
// not in front of a car coming up at speed to go on round without stopping, and
// not while a car wanting that road has already waited longer than the crossing
// takes and a little more (so walkers can't keep cars waiting for ever). A car
// likewise waits while someone's crossing in front of it.
//
// Nobody stands on anyone else. Those waiting at a kerb take a spot each in a crowd
// on the sidewalk there (Walkways.CrowdSpot), and keep it till they go: the frontmost
// free whose way in is clear of everyone else's spot and way in or out. Coming up to
// a signal's crossing they look ahead before they reach the back of its crowd; held
// up, they walk up its aisle to their spot from there, rather than on through the
// crowd to the corner and back. They face the way they walk, then turn to face the
// crossing. When they may go, the front goes first: each walks straight up to the
// crossing's line, level with where they stood (hurrying a little to make it up), and
// over it in a file of their own, no faster than whoever went ahead of them in it and
// half a metre behind them, and closes up into their own lane off the far side.
// On the move each keeps to a lane of their own a little to one side of the
// sidewalk's middle (by their id), easing in and out of it at a piece's ends; past a
// crowd at a kerb they keep to the aisle on its building side.

using System;
using System.Collections.Generic;
using Porchlight.Core;

namespace Porchlight.Life
{
    public sealed partial class TownLife
    {
        /// <summary>People a square metre at which walkers slow to half their pace.</summary>
        public const double CROWDED = 1.5;
        /// <summary>A car that's waited this much longer than a crossing takes goes first.</summary>
        const long WALKER_YIELD_MS = 3000;

        /// <summary>At each junction, who's crossing which road now.</summary>
        readonly Dictionary<int, List<(int person, int road)>> crossingNow = new Dictionary<int, List<(int, int)>>();
        /// <summary>At each junction, who's waiting to cross.</summary>
        readonly Dictionary<int, List<int>> waitingToCross = new Dictionary<int, List<int>>();
        /// <summary>How many are walking each sidewalk.</summary>
        readonly Dictionary<int, int> onSidewalk = new Dictionary<int, int>();
        /// <summary>At each sidewalk end a crossing sets off from, who stands in each crowd spot (-1: nobody).</summary>
        readonly KerbCrowds crowds = new KerbCrowds();
        /// <summary>Walkers' own lanes are up to this far either side of the way's middle (tiles), in steps of a seventh.</summary>
        const double LANE_SPREAD = 0.135;
        /// <summary>Walkers ease into their lane over this much of a piece at each end (tiles).</summary>
        const double LANE_EASE = 0.25;
        /// <summary>Leaving a crowd, each keeps the file they stood in across, up to this far either side of the crossing's line (tiles).</summary>
        const double FILE_SPREAD = 0.16;
        /// <summary>Leaving a crowd, they hurry up to this much faster than their pace, to make up their way to the line.</summary>
        const double HURRY = 1.4;
        /// <summary>Off a crossing from a crowd, they close up into their own lane over this much of the next piece (tiles).</summary>
        const double CARRY = 0.45, CARRY_SLOPE = 0.3;
        /// <summary>Coming up to a crossing, walkers look ahead this far short of the back of its crowd, and no nearer the corner than LOOK_MIN (tiles).</summary>
        const double LOOK_BEHIND = 0.35, LOOK_MIN = 0.5;
        /// <summary>
        /// Past a crowd, walkers keep to its aisle from AISLE_FROM back from the corner to AISLE_PAST behind its back (KerbCrowds.Back), easing into it over
        /// AISLE_IN_EASE (before the crowd's front) and out of it over AISLE_OUT_EASE behind (tiles): a step aside at a walk.
        /// </summary>
        const double AISLE_FROM = 0, AISLE_IN_EASE = 0.25, AISLE_PAST = 0.25, AISLE_OUT_EASE = 0.4;
        /// <summary>Leaving a crowd, each keeps this far behind the one ahead in their file, going their way (tiles): half a metre, even stepping up sideways to the line as they go over it.</summary>
        const double FILE_GAP = Walkways.CROWD_APART * 1.42;
        /// <summary>In their spot, they turn to face the crossing over this long (ms).</summary>
        const long TURN_MS = 500;
        /// <summary>The way someone faces is taken over this much of their way either side (tiles), so it turns smoothly at a bend.</summary>
        const double CHORD = 0.08;
        /// <summary>How sharp a bend is is judged over this much of the way either side (tiles): a lane's eased in round a corner over about as much.</summary>
        const double BEND = 0.3;

        internal void StartWalk(Person p, Vec2 from, Vec2 to)
        {
            var pieces = Geo.Dist(from, to) < 1e-6 ? null : walkways.Route(from, to);
            if (pieces == null || pieces.Count == 0)
            {
                NextLeg(p);
                return;
            }
            p.walk = pieces;
            p.piece = 0;
            p.w0 = -1;
            TakePersonSlot(p);
            BeginPiece(p);
        }

        void BeginPiece(Person p)
        {
            var piece = p.walk[p.piece];
            if (piece.node >= 0)
            {
                if (p.crossWait < 0) p.crossWait = Now;
                // From a spot in the crowd, there's the way up to the crossing's line to walk first.
                var stand = p.crowdSpot >= 0 ? WaitPoint(p, piece).at : piece.points[0];
                long retry = MayCross(p, piece);
                // Not through someone still standing ahead of them: after they've gone (woken then).
                p.held = retry == 0 && HeldBehind(p, piece, stand);
                if (p.held) retry = -1;
                if (retry != 0)
                {
                    if (!waitingToCross.TryGetValue(piece.node, out var w)) waitingToCross[piece.node] = w = new List<int>();
                    if (!w.Contains(p.id)) w.Add(p.id);
                    JoinCrowd(p, piece, null, null, 0);
                    Schedule(K_WALK, p.id, retry > 0 ? retry : Now + ASK_AGAIN_MS);
                    return;
                }
                if (waitingToCross.TryGetValue(piece.node, out var waiting)) waiting.Remove(p.id);
                if (p.crowdSpot >= 0)
                {
                    p.crowdFrom = stand;
                    p.fromCrowd = true;
                    LeaveCrowd(p, piece);
                }
                if (!crossingNow.TryGetValue(piece.node, out var now)) crossingNow[piece.node] = now = new List<(int, int)>();
                now.Add((p.id, piece.road));
                p.crossing = piece.node;
                stats.Delay(piece.node, Now - p.crossWait, car: false);
                p.crossWait = -1;
                p.toSpot = null;
            }
            if (piece.overMain) stats.mainCrossings++;
            int count = 0;
            if (piece.path >= 0)
            {
                onSidewalk.TryGetValue(piece.path, out count);
                onSidewalk[piece.path] = count + 1;
            }
            double crowd = walkways.Crowding(piece.path, count + 1);
            if (crowd >= CROWDED) stats.crowded++;
            p.wSpeed = p.pace * (crowd >= CROWDED ? 0.5 : 1);
            p.w0 = Now;
            double length = piece.length;
            // Out of a crowd, the way up to the line made up by hurrying, as far as it can be (StepOut).
            if (p.fromCrowd && piece.node >= 0) length += StepOut(p, piece);
            // The next piece a crossing at a signal: look ahead to it short of its crowd. (Elsewhere it's only cars that hold
            // them up, and those come and go: on to the corner, and the crowd's front if they must wait.)
            var next = p.piece + 1 < p.walk.Count ? p.walk[p.piece + 1] : null;
            p.lookAhead = piece.node < 0 && next != null && next.node >= 0 && next.from >= 0
                && net.junctions.TryGetValue(next.node, out var j) && j.control == Control.Signal;
            if (p.lookAhead) length = Step(Math.Max(0, length - Ahead(next)));
            Schedule(K_WALK, p.id, Math.Max(Now + 1, Now + (long)Math.Ceiling(length / p.wSpeed * 1000)));
        }

        void OnWalk(Person p)
        {
            if (p.walk == null)
            {
                if (WaitingForBus(p)) Fail(p, "no bus came");
                return;
            }
            if (p.w0 < 0)
            {
                // Still waiting to cross: ask again.
                BeginPiece(p);
                return;
            }
            if (p.lookAhead)
            {
                LookAhead(p);
                return;
            }
            EndPiece(p);
            p.piece++;
            p.w0 = -1;
            if (p.piece >= p.walk.Count)
            {
                p.walk = null;
                NextLeg(p);
                return;
            }
            BeginPiece(p);
        }

        /// <summary>How far short of the corner someone looks ahead to a crossing: behind the back of whoever's waiting there.</summary>
        double Ahead(WalkPiece crossing)
        {
            var who = crowds.At(crossing.from);
            if (who == null || who.Count == 0) return Math.Max(LOOK_MIN, Walkways.CROWD_FRONT + LOOK_BEHIND);
            // Behind the spot they'd take, with room for a row more by the time they get there.
            int k = crowds.Peek(crossing.from, SpotFor(crossing.from));
            return Math.Max(LOOK_MIN, walkways.CrowdDepth(crossing.from, k) + Walkways.CROWD_STEP + LOOK_BEHIND);
        }

        /// <summary>
        /// How far on to walk before looking again, `left` short of where they'd look at a crowd now: the crowd may grow
        /// meanwhile, so within a tile and a half of it they look again at each halfway.
        /// </summary>
        static double Step(double left) => left > 0.2 ? Math.Max(left / 2, left - 1.5) : left;

        /// <summary>Which spots someone may take in the crowd at sidewalk end `end`: one with a clear way in (WayIn).</summary>
        Func<int, bool> SpotFor(int end) => k => WayIn(end, k);

        /// <summary>
        /// Short of a crossing's crowd: if they'll be let over when they get to it, on to the corner; if not, into the crowd
        /// from here, by its aisle. (The crowd may have grown since they set off: then they look again further back.)
        /// </summary>
        void LookAhead(Person p)
        {
            var piece = p.walk[p.piece];
            var next = p.walk[p.piece + 1];
            double d = Math.Min(piece.length, (Now - p.w0) / 1000.0 * p.wSpeed);
            double left = piece.length - d, ahead = Ahead(next);
            if (left > ahead + 0.02)
            {
                Schedule(K_WALK, p.id, Now + Math.Max(1, (long)Math.Ceiling(Step(left - ahead) / p.wSpeed * 1000)));
                return;
            }
            p.lookAhead = false;
            long end = p.w0 + (long)Math.Ceiling(piece.length / p.wSpeed * 1000);
            if (left < 0.01 || MayCross(p, next, left) == 0)
            {
                Schedule(K_WALK, p.id, Math.Max(Now + 1, end));
                return;
            }
            var at = PersonPoint(p).at;
            EndPiece(p);
            p.piece++;
            p.w0 = -1;
            p.crossWait = Now;
            if (!waitingToCross.TryGetValue(next.node, out var w)) waitingToCross[next.node] = w = new List<int>();
            if (!w.Contains(p.id)) w.Add(p.id);
            JoinCrowd(p, next, at, piece, d);
            BeginPiece(p);
        }

        void EndPiece(Person p)
        {
            var piece = p.walk[p.piece];
            if (piece.path >= 0 && onSidewalk.TryGetValue(piece.path, out int n)) onSidewalk[piece.path] = Math.Max(0, n - 1);
            // Off a crossing from the crowd, in their file: where they came off it, closed up over the next piece's first steps.
            var carry = new Vec2(0, 0);
            if (p.fromCrowd && piece.node >= 0 && p.w0 >= 0)
            {
                var at = PersonPoint(p).at;
                var end = piece.points[piece.points.Count - 1];
                carry = new Vec2(at.x - end.x, at.y - end.y);
            }
            p.carry = carry;
            p.fromCrowd = false;
            p.lookAhead = false;
            if (p.crossing >= 0)
            {
                int node = p.crossing;
                p.crossing = -1;
                if (crossingNow.TryGetValue(node, out var list)) list.RemoveAll(x => x.person == p.id);
                Wake(node);
            }
        }

        /// <summary>Off their feet (into a car, a bus or a building, or put somewhere): forget the walk.</summary>
        void StopWalking(Person p)
        {
            Cancel(K_WALK, p.id);
            if (p.walk != null && p.piece < p.walk.Count)
            {
                var piece = p.walk[p.piece];
                if (p.w0 >= 0) EndPiece(p);
                else
                {
                    if (piece.node >= 0 && waitingToCross.TryGetValue(piece.node, out var w)) w.Remove(p.id);
                    LeaveCrowd(p, piece);
                }
            }
            p.walk = null;
            p.crowdSpot = -1;
            p.toSpot = null;
            p.fromCrowd = false;
            p.lookAhead = false;
            p.carry = new Vec2(0, 0);
            p.held = false;
            p.crossWait = -1;
            p.crossing = -1;
        }

        /// <summary>
        /// 0: may cross now, with `before` tiles to walk up to the crossing's line first. Otherwise when to ask again (-1:
        /// when woken, or a while).
        /// </summary>
        long MayCross(Person p, WalkPiece piece, double before = 0)
        {
            if (!net.junctions.TryGetValue(piece.node, out var j)) return 0;
            // A last resort: nobody waits at a kerb for ever.
            if (p.crossWait >= 0 && Now - p.crossWait > GIVE_WAY_MS) return 0;
            // Over before the light changes, from `before` short of the corner (looking ahead: LookAhead).
            long over = (long)Math.Ceiling((piece.length + before) / p.pace * 1000);
            if (j.control == Control.Signal)
            {
                int leg = j.legs.IndexOf(piece.road);
                int green = leg >= 0 ? j.legStage[leg] : -1;
                var (stage, ends) = RoadNet.Stage(j, Now);
                if (stage == green) return ends + 1;
                if (Now + over > ends) return ends + j.green[1 - stage] + 1;
            }
            if (underway.TryGetValue(j.node, out var going))
                foreach (var (car, local) in going)
                    if (Touches(net.movements[j.movements[local]], piece.road)) return -1;
            // Not in front of a car coming up to the junction at speed, meaning to go on round without stopping (it
            // couldn't stop short in time, and would stop dead at the line): after it's gone. Twice the crossing's time,
            // for a crowded kerb's half pace.
            foreach (int mi in j.movements)
            {
                var m = net.movements[mi];
                if (!Touches(m, piece.road) || m.from < 0 || m.from >= Lanes) continue;
                var q = queues[m.from];
                if (q.cars.Count == 0) continue;
                var c = cars[q.cars[0]];
                if (c.seg != m.from || c.vb <= 1e-9 || c.t1 <= Now || c.t1 > Now + 2 * over + WALKER_YIELD_MS) continue;
                if (c.s1 < SegLength(c.seg) - 1e-6 || c.step + 1 >= c.route.Count || c.route[c.step + 1] != Lanes + mi) continue;
                return c.t1 + 1;
            }
            if (waitingAt.TryGetValue(j.node, out var waiting))
            {
                foreach (int id in waiting)
                {
                    var c = cars[id];
                    if (c.state != CarState.Waiting || c.seg < 0 || c.seg >= Lanes || c.step + 1 >= c.route.Count) continue;
                    var m = net.movements[c.route[c.step + 1] - Lanes];
                    if (Touches(m, piece.road) && Now - c.arrived > over + WALKER_YIELD_MS) return -1;
                }
            }
            return 0;
        }

        bool Touches(Movement m, int road) => net.lanes[m.from].road == road || net.lanes[m.to].road == road;

        /// <summary>Is someone crossing a road this movement uses?</summary>
        bool CrossingInTheWay(Junction j, Movement m)
        {
            if (!crossingNow.TryGetValue(j.node, out var list) || list.Count == 0) return false;
            foreach (var (_, road) in list) if (Touches(m, road)) return true;
            return false;
        }

        /// <summary>Who's woken, in order (WakeWalkers): kept, so waking a corner makes no garbage.</summary>
        int[] wakeOrder = new int[8];

        /// <summary>
        /// Walkers waiting at a junction to cross ask again (after the cars woken with them): the front of each crowd first,
        /// so nobody let go walks through someone still standing ahead of them.
        /// </summary>
        void WakeWalkers(int node)
        {
            if (!waitingToCross.TryGetValue(node, out var list)) return;
            int n = list.Count;
            if (wakeOrder.Length < n) wakeOrder = new int[n * 2];
            for (int k = 0; k < n; k++)
            {
                // By spot (rows go back with it), and as they came; not in a crowd, first.
                int at = k, spot = people[list[k]].crowdSpot;
                while (at > 0 && people[list[wakeOrder[at - 1]]].crowdSpot > spot)
                {
                    wakeOrder[at] = wakeOrder[at - 1];
                    at--;
                }
                wakeOrder[at] = k;
            }
            for (int k = 0; k < n; k++) Schedule(K_WALK, list[wakeOrder[k]], Now + 1 + k);
        }

        /// <summary>
        /// Into the crowd at the kerb a crossing sets off from: the frontmost spot free with a clear way in (front first, so
        /// the crowd stays up at the kerb and goes over quickly). At the corner already (`from` null), from the corner; coming
        /// up behind it, from `from` (`d` along the piece `before`), rather a spot still ahead of them than one they'd turn
        /// back for; either way by its aisle.
        /// </summary>
        void JoinCrowd(Person p, WalkPiece piece, Vec2? from, WalkPiece before, double d)
        {
            if (p.crowdSpot >= 0 || piece.from < 0) return;
            int end = piece.from;
            var may = SpotFor(end);
            if (before != null)
            {
                // Rather one still ahead of them than one they'd turn back for.
                double left = before.length - d;
                Func<int, bool> ahead = k => walkways.CrowdDepth(end, k) <= left - 0.05 && may(k);
                int there = crowds.Peek(end, ahead);
                if (ahead(there)) may = k => k == there;
            }
            p.crowdSpot = crowds.Join(end, p.id, Now, may);
            var start = from ?? new Vec2(piece.points[0].x + p.carry.x, piece.points[0].y + p.carry.y);
            var aisle = walkways.CrowdAisle(end, p.crowdSpot);
            var way = new List<Vec2> { start };
            // Along their way in the aisle, to level with the spot (round the corner, if they're coming round it); then in.
            int side = 0;
            if (before?.kerbs != null)
                foreach (var k in before.kerbs)
                    if (k.end == end) side = k.side;
            if (before != null && side != 0)
            {
                double best = double.PositiveInfinity, level = d;
                for (int i = 1; i < before.points.Count; i++)
                {
                    if (before.at[i] <= d) continue;
                    double a = Math.Max(d, before.at[i - 1]);
                    var hit = Geo.ClosestOnSegment(aisle, Walkways.PointOn(before, a).at, before.points[i]);
                    double s = a + (before.at[i] - a) * hit.t;
                    double far = Geo.Dist(aisle, hit.point);
                    if (far < best)
                    {
                        best = far;
                        level = s;
                    }
                }
                double offset = -side * (Walkways.AISLE_IN + Walkways.AISLE_OUT) / 2;
                Vec2 InAisle(double s)
                {
                    var o = Walkways.PointOn(before, s).at;
                    var dir = Chord(before, s);
                    return new Vec2(o.x - dir.y * offset, o.y + dir.x * offset);
                }
                for (int i = 1; i < before.points.Count - 1; i++)
                    if (before.at[i] > d + 0.05 && before.at[i] < level - 0.05) way.Add(InAisle(before.at[i]));
                if (level > d + 0.05) way.Add(InAisle(level));
            }
            // From the corner: into the aisle short of the crowd's front, then back along it.
            else if (from == null) way.Add(walkways.CrowdAisleAt(end, Walkways.CROWD_FRONT * 0.6));
            way.Add(aisle);
            way.Add(walkways.CrowdSpot(end, p.crowdSpot));
            p.toSpot = Walkways.Polyline(way);
            crowds.SetBack(end, CrowdBack(end), Now);
        }

        void LeaveCrowd(Person p, WalkPiece piece)
        {
            if (p.crowdSpot < 0) return;
            crowds.Leave(piece.from, p.crowdSpot, p.id, Now);
            crowds.SetBack(piece.from, CrowdBack(piece.from), Now);
            p.crowdSpot = -1;
            p.held = false;
            // Those held behind them ask again.
            var who = crowds.At(piece.from);
            if (who == null) return;
            for (int k = 0, n = 0; k < who.Count; k++)
                if (who[k] >= 0 && people[who[k]].held) Schedule(K_WALK, who[k], Now + 1 + n++);
        }

        /// <summary>
        /// Is the way into spot `k` of the crowd at sidewalk end `end` clear: stepping in from the aisle, half a metre from
        /// everyone there, and not standing in the way in of someone still walking up to theirs?
        /// </summary>
        bool WayIn(int end, int k)
        {
            var spot = walkways.CrowdSpot(end, k);
            foreach (var (a, b, _) in crowds.Leaving(end, Now))
                if (Geo.DistToSegment(spot, a, b) < Walkways.CROWD_APART) return false;
            var who = crowds.At(end);
            if (who == null) return true;
            var aisle = walkways.CrowdAisle(end, k);
            for (int j = 0; j < who.Count; j++)
            {
                if (who[j] < 0 || j == k) continue;
                var theirs = walkways.CrowdSpot(end, j);
                if (Geo.DistToSegment(theirs, aisle, spot) < Walkways.CROWD_APART) return false;
                var q = people[who[j]];
                bool coming = q.toSpot != null && q.crossWait >= 0 && (Now - q.crossWait) / 1000.0 * q.pace < q.toSpot.length;
                if (coming && Geo.DistToSegment(spot, walkways.CrowdAisle(end, j), theirs) < Walkways.CROWD_APART) return false;
            }
            return true;
        }

        /// <summary>How far back from the corner the back of the crowd at sidewalk end `end` stands (tiles; 0 with nobody there).</summary>
        double CrowdBack(int end)
        {
            var who = crowds.At(end);
            double back = 0;
            if (who != null)
                for (int k = 0; k < who.Count; k++)
                    if (who[k] >= 0) back = Math.Max(back, walkways.CrowdDepth(end, k));
            return back;
        }

        /// <summary>
        /// Leaving a crowd from `stand` over `piece`: the file they'd keep (tiles left of its line, FILE_SPREAD at most), how far
        /// along the crossing they'd come onto it (level with where they stand: kerb side of the corner, a little way on), where
        /// that is, and how far they walk to it. Their reach, onAt less leadIn, is how far along the crossing they are to begin
        /// with, as it were: the larger, the nearer the front.
        /// </summary>
        (double file, double onAt, Vec2 line, double leadIn) FileOf(WalkPiece piece, Vec2 stand)
        {
            var c0 = piece.points[0];
            var t0 = Walkways.PointOn(piece, 0).along;
            double Across(Vec2 q) => -(q.x - c0.x) * t0.y + (q.y - c0.y) * t0.x;
            double ox = stand.x - c0.x, oy = stand.y - c0.y;
            double file = Math.Max(-FILE_SPREAD, Math.Min(FILE_SPREAD, Across(stand)));
            double onAt = Math.Max(0, Math.Min(piece.length / 2, ox * t0.x + oy * t0.y));
            var line = new Vec2(c0.x + t0.x * onAt - t0.y * file, c0.y + t0.y * onAt + t0.x * file);
            return (file, onAt, line, Geo.Dist(stand, line));
        }

        /// <summary>
        /// Is someone in the crowd still standing ahead of them, nearer the front in their file (for the same crossing), or on
        /// their way up to it? The front goes first: one at the front who mayn't go yet (slower, the light too soon to
        /// change) holds those behind, rather than being walked through.
        /// </summary>
        bool HeldBehind(Person p, WalkPiece piece, Vec2 stand)
        {
            var who = crowds.At(piece.from);
            if (who == null || p.crowdSpot < 0 || (p.crossWait >= 0 && Now - p.crossWait > GIVE_WAY_MS)) return false;
            var (file, onAt, line, leadIn) = FileOf(piece, stand);
            foreach (int id in who)
            {
                if (id < 0 || id == p.id) continue;
                var q = people[id];
                if (q.walk == null || q.piece >= q.walk.Count || q.w0 >= 0) continue;
                var spot = walkways.CrowdSpot(piece.from, q.crowdSpot);
                var (theirFile, theirOn, _, theirLeadIn) = FileOf(piece, spot);
                double ahead = theirOn - theirLeadIn - (onAt - leadIn);
                if (ahead < 0 || ahead == 0 && id > p.id) continue;
                if (q.walk[q.piece].road == piece.road && Math.Abs(theirFile - file) < Walkways.CROWD_APART) return true;
                if (Geo.DistToSegment(spot, stand, line) < Walkways.CROWD_APART) return true;
            }
            return false;
        }

        /// <summary>Who stands in each spot of the crowd at a sidewalk end (-1: nobody), or null: for the checks.</summary>
        public IReadOnlyList<int> CrowdAt(int end) => crowds.At(end);

        /// <summary>
        /// Where someone waiting at a kerb is: walking at their pace up to their spot in the crowd (facing the way they go),
        /// then in it, turning to face the crossing.
        /// </summary>
        (Vec2 at, Vec2 along) WaitPoint(Person p, WalkPiece piece)
        {
            var spot = walkways.CrowdSpot(piece.from, p.crowdSpot);
            var cross = Walkways.PointOn(piece, 0).along;
            var way = p.toSpot;
            if (way == null || p.crossWait < 0) return (spot, cross);
            double walked = (Now - p.crossWait) / 1000.0 * p.pace;
            if (walked < way.length) return (Walkways.PointOn(way, walked).at, Chord(way, walked));
            long since = Now - p.crossWait - (long)Math.Ceiling(way.length / p.pace * 1000);
            return (spot, since >= TURN_MS ? cross : TurnTo(Chord(way, way.length), cross, Math.Max(0, since) / (double)TURN_MS));
        }

        /// <summary>
        /// Leaving the crowd over a crossing: the file they keep (where they stood, across its line), where they come onto it and
        /// how far they walk to get there, and how far the one ahead of them in their file has to get on before they move. They
        /// go no faster than that one, so they never close on them. They hurry (no more than HURRY) to make up the way, so the
        /// crossing takes them as long as it would have from the corner, if it can (a crowd going over holds the cars little
        /// longer than one walker). What it makes the piece longer (tiles, at their speed).
        /// </summary>
        double StepOut(Person p, WalkPiece piece)
        {
            var (file, onAt, line, leadIn) = FileOf(piece, p.crowdFrom);
            (p.file, p.onAt, p.leadIn) = (file, onAt, leadIn);
            p.pause = 0;
            double reach = p.onAt - p.leadIn, most = HURRY * p.wSpeed;
            if (crossingNow.TryGetValue(piece.node, out var now))
                foreach (var (id, _) in now)
                {
                    var q = people[id];
                    if (id == p.id || !q.fromCrowd || q.w0 < 0 || q.walk == null || q.piece >= q.walk.Count) continue;
                    var theirs = q.walk[q.piece];
                    if (theirs.from != piece.from || theirs.road != piece.road || Math.Abs(q.file - p.file) >= Walkways.CROWD_APART) continue;
                    // Stood well behind this one, they're no matter (they'd have been held behind them: HeldBehind); about level,
                    // they'd come onto the file together, so the one setting off first leads. How far along the crossing they are
                    // (less than where they come onto it: still coming up to it, or yet to set off).
                    if (q.onAt - q.leadIn < reach - FILE_GAP) continue;
                    double gone = (Now - q.w0) / 1000.0 * q.drawnSpeed - q.pause + q.onAt - q.leadIn;
                    most = Math.Min(most, q.drawnSpeed);
                    p.pause = Math.Max(p.pause, FILE_GAP + reach - gone);
                }
            // The whole way drawn in the crossing's time, as near as hurrying allows.
            double way = p.pause - reach + piece.length;
            p.drawnSpeed = Math.Min(most, p.wSpeed * way / Math.Max(piece.length, 1e-6));
            // Nobody new takes a spot on their way out till they're past it (WayIn).
            crowds.Out(piece.from, p.crowdFrom, line, Now + (long)Math.Ceiling((p.pause + p.leadIn) / p.drawnSpeed * 1000), Now);
            return Math.Max(0, way * p.wSpeed / p.drawnSpeed - piece.length);
        }

        /// <summary>How far to the left of the way's middle someone walks (tiles): one of seven lanes, by their id.</summary>
        static double LaneOf(int id)
        {
            uint h = unchecked((uint)id * 2654435761u);
            return ((int)((h >> 16) % 7) - 3) * (LANE_SPREAD / 3);
        }

        /// <summary>
        /// How much someone `d` along a piece keeps to the aisle past a crowd at a kerb (0 to 1, as the crowd's been there:
        /// KerbCrowds.Presence), and which side of them the kerb is on (+1 the left).
        /// </summary>
        double Aisle(WalkPiece piece, double d, out int side)
        {
            side = 0;
            double best = 0;
            if (piece.kerbs == null) return 0;
            foreach (var k in piece.kerbs)
            {
                double here = crowds.Presence(k.end, Now);
                if (here <= 0) continue;
                // How far back along the crowd's sidewalk from its corner. Not at the corner itself: they come off the
                // crossing there, or turn the corner (where an aisle on the inside of the turn would swing them backwards),
                // short of the crowd's front.
                double u = k.arrive ? k.d - d : d - k.d;
                double back = crowds.Back(k.end, Now) + AISLE_PAST;
                double w = u < AISLE_FROM ? 0 : u < AISLE_FROM + AISLE_IN_EASE ? (u - AISLE_FROM) / AISLE_IN_EASE : u <= back ? 1 : 1 - (u - back) / AISLE_OUT_EASE;
                w = Math.Max(0, Math.Min(1, w)) * here;
                if (w > best)
                {
                    best = w;
                    side = k.side;
                }
            }
            return best;
        }

        /// <summary>The way along a piece at `d`, over a short chord either side, so it turns smoothly at a bend.</summary>
        static Vec2 Chord(WalkPiece piece, double d)
        {
            var a = Walkways.PointOn(piece, d - CHORD).at;
            var b = Walkways.PointOn(piece, d + CHORD).at;
            double dx = b.x - a.x, dy = b.y - a.y, l = Numbers.Hypot(dx, dy);
            return l > 1e-9 ? new Vec2(dx / l, dy / l) : Walkways.PointOn(piece, d).along;
        }

        /// <summary>How straight a piece is about `d`: 1 on the straight, falling to 0 at a right-angled corner (over BEND either side).</summary>
        static double Bend(WalkPiece piece, double d)
        {
            if (piece.points.Count <= 2) return 1;
            var a = Walkways.PointOn(piece, d - BEND).at;
            var m = Walkways.PointOn(piece, d).at;
            var b = Walkways.PointOn(piece, d + BEND).at;
            double ax = m.x - a.x, ay = m.y - a.y, bx = b.x - m.x, by = b.y - m.y;
            double la = Numbers.Hypot(ax, ay), lb = Numbers.Hypot(bx, by);
            if (la < 1e-6 || lb < 1e-6) return 1;
            return Math.Max(0, (ax * bx + ay * by) / (la * lb));
        }

        /// <summary>From facing `a` to facing `b`, `f` of the way (0 to 1), turning the shorter way round.</summary>
        static Vec2 TurnTo(Vec2 a, Vec2 b, double f)
        {
            f = Math.Max(0, Math.Min(1, f));
            f = f * f * (3 - 2 * f);
            if (a.x * b.x + a.y * b.y > -0.3) return Blend(a, b, f);
            // Near about-turn: by way of square on, to the side `b` is.
            var mid = a.x * b.y - a.y * b.x >= 0 ? new Vec2(-a.y, a.x) : new Vec2(a.y, -a.x);
            return f < 0.5 ? Blend(a, mid, f * 2) : Blend(mid, b, f * 2 - 1);
        }

        static Vec2 Blend(Vec2 a, Vec2 b, double f)
        {
            double x = a.x + (b.x - a.x) * f, y = a.y + (b.y - a.y) * f, l = Numbers.Hypot(x, y);
            return l > 1e-9 ? new Vec2(x / l, y / l) : b;
        }

        /// <summary>Where someone out is drawn, and the way they face.</summary>
        /// <summary>
        /// How far left of the way's middle someone `d` along a piece walks, keeping to `lane`: square to the way (over a
        /// short chord, so it turns smoothly at a bend), eased in and out at the ends (in a file, neither; carried on from one,
        /// only out); past a crowd, the aisle on its far side.
        /// </summary>
        double Lane(Person p, WalkPiece piece, double d, double lane, bool file, bool carried)
        {
            double w = Aisle(piece, d, out int side);
            if (w > 0)
            {
                // Over to the aisle in the order they walk, the nearest the kerb to its inner edge.
                double kerbward = (side * LaneOf(p.id) / LANE_SPREAD + 1) / 2;
                double aisle = -side * (Walkways.AISLE_OUT - (Walkways.AISLE_OUT - Walkways.AISLE_IN) * kerbward);
                lane += (aisle - lane) * w;
            }
            if (!file) lane *= Math.Min(1, Math.Min(carried ? LANE_EASE : d, piece.length - d) / LANE_EASE);
            // In toward the middle round a sharp bend (a corner): off to the outside of it they'd be swung round faster than
            // they walk, and on the inside, backwards.
            return lane * Bend(piece, d);
        }

        public (Vec2 at, Vec2 along) PersonPoint(Person p)
        {
            if (p.browseSince >= 0 && p.trip == null && market != null) return MarketPoint(p);
            if (p.walk != null && p.piece < p.walk.Count)
            {
                var piece = p.walk[p.piece];
                if (p.w0 < 0)
                {
                    if (piece.node >= 0 && p.crowdSpot >= 0) return WaitPoint(p, piece);
                    var start = Walkways.PointOn(piece, 0);
                    return (new Vec2(start.at.x + p.carry.x, start.at.y + p.carry.y), start.along);
                }
                bool file = p.fromCrowd && piece.node >= 0;
                double walked = (Now - p.w0) / 1000.0 * (file ? p.drawnSpeed : p.wSpeed);
                double lane = LaneOf(p.id);
                if (file)
                {
                    // Out of the crowd: up to the crossing's line in their file, after whoever's ahead of them in it.
                    // (Waiting their turn, facing the way they'll step.)
                    walked = Math.Max(0, walked - p.pause);
                    var t0 = Walkways.PointOn(piece, 0).along;
                    if (walked < p.leadIn)
                    {
                        var c0 = piece.points[0];
                        var line = new Vec2(c0.x + t0.x * p.onAt - t0.y * p.file, c0.y + t0.y * p.onAt + t0.x * p.file);
                        double fx = line.x - p.crowdFrom.x, fy = line.y - p.crowdFrom.y, fl = Numbers.Hypot(fx, fy);
                        var up = fl > 1e-9 ? new Vec2(fx / fl, fy / fl) : t0;
                        // Facing the way they step, turning to the way over as they come onto it (unless it's back the way they
                        // came: then on it).
                        double f = up.x * t0.x + up.y * t0.y < 0 ? 0 : Math.Max(0, 1 - (p.leadIn - walked) / CHORD);
                        return (Geo.Lerp(p.crowdFrom, line, walked / p.leadIn), Blend(up, t0, f));
                    }
                    walked += p.onAt - p.leadIn;
                    lane = p.file;
                }
                double d = Math.Max(0, Math.Min(piece.length, walked));
                var (at, along) = Walkways.PointOn(piece, d);
                bool carrying = p.carry.x != 0 || p.carry.y != 0;
                var way = Chord(piece, d);
                if (Numbers.Hypot(way.x, way.y) > 1e-9)
                {
                    along = way;
                    double off = Lane(p, piece, d, lane, file, carrying);
                    at = new Vec2(at.x - along.y * off, at.y + along.x * off);
                }
                if (carrying)
                {
                    // Off a crossing in their file: from where they came off it over to their lane (already in it, not eased
                    // in from the middle as well), no faster sideways than CARRY_SLOPE of their pace.
                    var w0 = Chord(piece, 0);
                    double off0 = Lane(p, piece, 0, lane, file, true);
                    double cx = p.carry.x + w0.y * off0, cy = p.carry.y - w0.x * off0;
                    double left = 1 - d / Math.Max(CARRY, Numbers.Hypot(cx, cy) / CARRY_SLOPE);
                    if (left > 0) at = new Vec2(at.x + cx * left, at.y + cy * left);
                }
                return (at, along);
            }
            return (p.standing, new Vec2(0, 1));
        }
    }

    /// <summary>
    /// Who stands where in the crowd at each kerb: by sidewalk end, a spot each (Walkways.CrowdSpot), kept till they go;
    /// and how long each crowd's been there, for those going by to step round it.
    /// </summary>
    public sealed class KerbCrowds
    {
        /// <summary>Those going by take this long to step over to a crowd's aisle when it gathers, and back when it's gone (ms).</summary>
        const long PRESENCE_MS = 2500;

        readonly Dictionary<int, List<int>> crowds = new Dictionary<int, List<int>>();
        /// <summary>By sidewalk end: whether anyone's there, since when, and how far stepped over (Presence) then.</summary>
        readonly Dictionary<int, (bool on, long at, double was)> presence = new Dictionary<int, (bool, long, double)>();

        /// <summary>`who` joins the crowd at sidewalk end `end`: the frontmost spot free. The spot they take.</summary>
        public int Join(int end, int who) => Join(end, who, 0, null);

        /// <summary>`who` joins the crowd at sidewalk end `end` at `now`: the frontmost spot free that `may` allows, or a new one at the back.</summary>
        public int Join(int end, int who, long now, Func<int, bool> may)
        {
            if (!crowds.TryGetValue(end, out var spots)) crowds[end] = spots = new List<int>();
            if (spots.Count == 0) Mark(end, true, now);
            int k = Free(spots, may);
            while (spots.Count <= k) spots.Add(-1);
            spots[k] = who;
            return k;
        }

        readonly Dictionary<int, List<(Vec2 from, Vec2 to, long until)>> outs = new Dictionary<int, List<(Vec2, Vec2, long)>>();
        static readonly List<(Vec2, Vec2, long)> none = new List<(Vec2, Vec2, long)>();

        /// <summary>Someone's stepping out of the crowd at sidewalk end `end`, from where they stood to the crossing, till `until`.</summary>
        public void Out(int end, Vec2 from, Vec2 to, long until, long now)
        {
            if (!outs.TryGetValue(end, out var list)) outs[end] = list = new List<(Vec2, Vec2, long)>();
            list.RemoveAll(o => o.until <= now);
            list.Add((from, to, until));
        }

        /// <summary>The ways out of the crowd at sidewalk end `end` still being stepped along (Out).</summary>
        public List<(Vec2 from, Vec2 to, long until)> Leaving(int end, long now)
        {
            if (!outs.TryGetValue(end, out var list)) return none;
            list.RemoveAll(o => o.until <= now);
            return list;
        }

        /// <summary>The spot someone joining the crowd at sidewalk end `end` would take now (Join), without taking it.</summary>
        public int Peek(int end, Func<int, bool> may) => Free(crowds.TryGetValue(end, out var spots) ? spots : new List<int>(), may);

        /// <summary>
        /// A gap, or a new place at the back: the first `may` allows (with none, the next new one). Further back than the last
        /// taken, too, when it's the crowd going over that's in the way of the nearer places (WayIn).
        /// </summary>
        static int Free(List<int> spots, Func<int, bool> may)
        {
            for (int i = 0; i < spots.Count + (may == null ? 0 : AHEAD); i++)
                if ((i >= spots.Count || spots[i] < 0) && (may == null || may(i))) return i;
            return spots.Count;
        }

        /// <summary>How many new places at the back a newcomer may be offered past the last taken (Join).</summary>
        const int AHEAD = 48;

        /// <summary>`who` leaves spot `k` at sidewalk end `end`, if it's theirs.</summary>
        public void Leave(int end, int k, int who) => Leave(end, k, who, 0);

        public void Leave(int end, int k, int who, long now)
        {
            if (end < 0 || !crowds.TryGetValue(end, out var spots) || k < 0 || k >= spots.Count || spots[k] != who) return;
            spots[k] = -1;
            while (spots.Count > 0 && spots[spots.Count - 1] < 0) spots.RemoveAt(spots.Count - 1);
            if (spots.Count == 0) Mark(end, false, now);
        }

        /// <summary>Who stands in each spot at sidewalk end `end` (-1: nobody), or null if nobody's waited there.</summary>
        public IReadOnlyList<int> At(int end) => crowds.TryGetValue(end, out var spots) ? spots : null;

        /// <summary>How far those going by at sidewalk end `end` have stepped over to its aisle at `now`: 0 to 1, easing as the crowd gathers and goes.</summary>
        public double Presence(int end, long now)
        {
            if (!presence.TryGetValue(end, out var s)) return 0;
            double f = (now - s.at) / (double)PRESENCE_MS;
            return s.on ? Math.Min(1, s.was + f) : Math.Max(0, s.was - f);
        }

        void Mark(int end, bool on, long now) => presence[end] = (on, now, Presence(end, now));

        /// <summary>The back of each crowd moves toward where it now is at this speed (tiles a second): those going by step round it as it grows.</summary>
        const double BACK_SPEED = 0.25;
        /// <summary>By sidewalk end: how far back the crowd's back stands (tiles), since when, and where it was drawn then.</summary>
        readonly Dictionary<int, (double to, long at, double was)> backs = new Dictionary<int, (double, long, double)>();

        /// <summary>How far back from the corner the crowd at sidewalk end `end` reaches at `now` (tiles), moving smoothly as it grows and shrinks.</summary>
        public double Back(int end, long now)
        {
            if (!backs.TryGetValue(end, out var b)) return 0;
            double most = (now - b.at) / 1000.0 * BACK_SPEED;
            return b.was + Math.Max(-most, Math.Min(most, b.to - b.was));
        }

        /// <summary>The crowd at sidewalk end `end` reaches `depth` back from the corner now (TownLife.CrowdBack).</summary>
        public void SetBack(int end, double depth, long now)
        {
            if (depth <= 0 && !backs.ContainsKey(end)) return;
            backs[end] = (Math.Max(0, depth), now, Back(end, now));
        }
    }
}

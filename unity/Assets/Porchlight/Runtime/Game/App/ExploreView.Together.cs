// Hugs, high fives and picnics (docs/interactions.md). Walk up to another player
// and ask them for a hug (H, or X on the pad) or a high five (5, or Y); they're
// asked, and only if they say yes (the same key back) do you both do it. A
// townsperson stopped to chat with you needs no asking. One press (P, or B with
// no car in reach) lays out a picnic in front of you and sits you down at it;
// anyone can walk up and sit at a free seat, and getting up (P, G or B again,
// a jump, or walking off) leaves it to the others. The last one up packs it away.
//
// Online, the room decides (server/src/multiplayer/interact.ts): it keeps what
// each player's doing on them (Player.act) and the picnics in its state, and
// this game follows its word on you, guessing ahead for a moment
// (OPTIMISTIC) when you sit, stand, lay a picnic or hug a townsperson, so the
// press shows at once. Offline, playing alone, it's all decided here.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Net;
using Porchlight.Rendering;
using UnityEngine;

namespace Porchlight.App
{
    public sealed partial class ExploreView
    {
        /// <summary>How long a guess at what the room will say about you stands before its word wins (s).</summary>
        const double OPTIMISTIC = 1.5;
        /// <summary>Sitting down and getting up (share of the way a second).</summary>
        const double SIT_RATE = 3.5;
        /// <summary>A note ("Sam didn't take you up on it") shows this long (s).</summary>
        const double NOTE_S = 4;
        /// <summary>Pushing to walk this long after sitting down (s) gets you up: not the push you sat down with.</summary>
        const double SIT_SETTLE = 0.4;
        /// <summary>Your own picnic, laid offline or waiting for the room to say it's laid.</summary>
        const string LOCAL_PICNIC = "local";

        /// <summary>Hugs, high fives and picnics to the room (Protocol.MSG_ASK and on, in this view's terms); false while it can't be (offline).</summary>
        public Func<string, Dictionary<string, object>, bool> OnTogether;

        /// <summary>The room's word on what you're doing (null: not in a room).</summary>
        string serverAct;
        /// <summary>The picnics the room has laid out (this view's terms).</summary>
        readonly List<PicnicSpot> roomPicnics = new List<PicnicSpot>();
        /// <summary>What we've just done (or, offline, are doing), when, and what the room said then: its word wins once it says something else.</summary>
        Act localAct = Act.None;
        double localAt = double.NegativeInfinity;
        string serverAtLocal;
        /// <summary>Your picnic laid here (offline, or till the room has it).</summary>
        PicnicSpot? localPicnic;
        /// <summary>Offline: when a hug or high five with a townsperson is over.</summary>
        double offlineUntil;
        /// <summary>What you're doing now, as shown, and for how long (s).</summary>
        Act act = Act.None;
        /// <summary>Stepping back after a hug or high five: which way (away from them), how far yet (tiles), and the townsperson stepping back too (-1: none).</summary>
        Vec2 backAway;
        double backLeft;
        int backRecord = -1;
        /// <summary>How far each steps back after a hug or high five (tiles), and how quickly (share of what's left a second).</summary>
        const double STEP_BACK = 0.1, BACK_RATE = 6;
        string actString = "";
        double actFor;
        /// <summary>How far sat down you are (0 stood, 1 sat), and how high the bench was.</summary>
        double sitting, seatFloor;
        PicnicViews picnicViews;
        /// <summary>Picnics looked over (scratch), wanted drawn, and drawn now; and whether they're to be drawn afresh (a new town).</summary>
        readonly List<PicnicSpot> drawnPicnics = new List<PicnicSpot>(), wantPicnics = new List<PicnicSpot>(), shownPicnics = new List<PicnicSpot>();
        bool drawnDirty = true;
        readonly HashSet<int> posing = new HashSet<int>();
        /// <summary>The townsfolk posed for a hug or high five last frame (by record), to let go of when it's over.</summary>
        readonly HashSet<int> posedFolk = new HashSet<int>();
        string posedAct = "";

        struct Ask
        {
            public string key, name;
            public ActKind kind;
            public double at;
        }

        /// <summary>Who's asked you for a hug or high five, latest last; and your own ask, waiting on an answer.</summary>
        readonly List<Ask> inbox = new List<Ask>();
        Ask? asking;
        string note;
        double noteUntil;

        bool PadShown => input.Connected;
        string HugKey => PadShown ? "X" : "H";
        string FiveKey => PadShown ? "Y" : "5";
        string PicnicKey => PadShown ? "B" : "P";
        string KeyFor(ActKind k) => k == ActKind.Hug ? HugKey : FiveKey;

        // From the room -------------------------------------------------------------------------

        public void SetOwnAct(string a)
        {
            if (a == null && serverAct != null)
            {
                // Out of the room: whatever it had us doing is over.
                localAct = Act.None;
                localPicnic = null;
                inbox.Clear();
                asking = null;
            }
            serverAct = a;
        }

        public void SyncPicnics(List<PicnicSpot> list)
        {
            roomPicnics.Clear();
            if (list != null) roomPicnics.AddRange(list);
        }

        public void Asked(string from, string name, string kind)
        {
            var k = Together.KindOf(kind);
            if (k != ActKind.Hug && k != ActKind.Five) return;
            inbox.RemoveAll(a => a.key == from);
            inbox.Add(new Ask { key = from, name = string.IsNullOrEmpty(name) ? "Someone" : name, kind = k, at = time });
        }

        public void Answered(string by, string name, string kind, bool yes)
        {
            if (asking == null || asking.Value.key != by) return;
            var a = asking.Value;
            asking = null;
            if (!yes) Note($"{(string.IsNullOrEmpty(name) ? a.name : name)} didn't take you up on {Together.Words(a.kind)}");
        }

        void Note(string text)
        {
            note = text;
            noteUntil = time + NOTE_S;
        }

        // What you're doing --------------------------------------------------------------------

        bool Online => serverAct != null;

        Act CurrentAct()
        {
            if (!Online) return localAct;
            if (time - localAt < OPTIMISTIC && serverAct == serverAtLocal) return localAct;
            return Act.Parse(serverAct);
        }

        /// <summary>A guess at what the room will say (or, offline, what is): shown at once.</summary>
        void Guess(Act a)
        {
            localAct = a;
            localAt = time;
            serverAtLocal = serverAct;
        }

        /// <summary>Each frame, before you move: what you're doing now, asks lapsing, sitting down or getting up.</summary>
        void UpdateTogether(double dt)
        {
            if (!Online && localAct.IsGesture && time >= offlineUntil) localAct = Act.None;
            var now = CurrentAct();
            // Online, your picnic's only drawn here till the room says it's laid (or turns it down).
            if (localPicnic != null && Online && !(now.kind == ActKind.Sit && now.picnic == LOCAL_PICNIC)) localPicnic = null;
            // Sat at a picnic that's gone (packed away under you): up.
            if (now.kind == ActKind.Sit && PicnicOf(now.picnic) == null) now = Act.None;
            string s = now.ToString();
            if (s != actString)
            {
                var was = act;
                actString = s;
                act = now;
                actFor = 0;
                if (act.kind == ActKind.Sit || act.IsGesture) asking = null;
                backLeft = 0;
                if (was.IsGesture && act.kind == ActKind.None) StepBackFrom(was);
            }
            else actFor += dt;
            inbox.RemoveAll(a => time - a.at > Protocol.ASK_MS / 1000 || !Near(a.key, Together.REACH * 3));
            if (asking != null && time - asking.Value.at > Protocol.ASK_MS / 1000 + 2) asking = null;
            if (note != null && time > noteUntil) note = null;
            var p = player;
            if (p == null) return;
            sitting = Math.Max(0, Math.Min(1, sitting + (act.kind == ActKind.Sit ? dt : -dt) * SIT_RATE));
            if (sitting > 0)
            {
                p.sit = sitting;
                p.floor = seatFloor * sitting;
            }
            DrawPicnics();
        }

        /// <summary>
        /// Holding you where you are for what you're doing (in place of walking): sat on a picnic's bench, or stepped over
        /// to face whoever you're hugging. Pushing to walk once sat gets you up. False: nothing to hold you for.
        /// </summary>
        bool HoldTogether(Player p, Vec2 push, double dt)
        {
            if (InCar || room != null) return false;
            if (act.kind == ActKind.Sit)
            {
                var seat = SeatAt(act.picnic, act.seat);
                if (seat == null) return false;
                if ((push.x != 0 || push.y != 0) && actFor > SIT_SETTLE)
                {
                    StandUp();
                    return false;
                }
                var s = seat.Value;
                double k = Math.Min(1, dt * Together.STEP_IN * 2);
                p.x += (s.at.x - p.x) * k;
                p.y += (s.at.y - p.y) * k;
                p.heading += Orbit.ShortestTurn(p.heading, s.heading) * k;
                seatFloor = s.floor;
                p.sit = sitting;
                p.floor = seatFloor * sitting;
                Still(p);
                return true;
            }
            if (act.IsGesture && OnTrain)
            {
                // Aboard a train (#40): the train still carries you (it places you each frame, stood still in its
                // carriage), so no stepping over in the world's terms: you'd be left behind on the track.
                if (OnFoot == null || !OnFoot(null, dt)) return false;
                Still(p);
                return true;
            }
            if (act.IsGesture)
            {
                var with = PartnerOf(act);
                if (with == null) return false;
                var (at, heading) = Together.Stance(new Vec2(p.x, p.y), with.Value, Together.Gap(act.kind), p.heading);
                double k = Math.Min(1, dt * Together.STEP_IN);
                double nx = p.x + (at.x - p.x) * k, ny = p.y + (at.y - p.y) * k;
                if (Player.Standable(nx, ny, open, world.model, world.solids, walkPaved, OnFootBeyond))
                {
                    p.x = nx;
                    p.y = ny;
                }
                p.heading += Orbit.ShortestTurn(p.heading, heading) * Math.Min(1, dt * 10);
                Still(p);
                return true;
            }
            return HoldStepBack(p, push, dt);
        }

        /// <summary>A hug or high five just over: you (and a townsperson you had it with) step back a little from each other.</summary>
        void StepBackFrom(Act was)
        {
            var p = player;
            var with = PartnerOf(was);
            if (p == null || with == null) return;
            double dx = p.x - with.Value.x, dy = p.y - with.Value.y, d = Numbers.Hypot(dx, dy);
            backAway = d > 1e-6 ? new Vec2(dx / d, dy / d) : new Vec2(-Math.Sin(p.heading), -Math.Cos(p.heading));
            backLeft = STEP_BACK;
            backRecord = was.record;
        }

        /// <summary>Stepping back after a hug or high five (eased off, still facing them). False once done, or walked off.</summary>
        bool HoldStepBack(Player p, Vec2 push, double dt)
        {
            if (backLeft > 0 && OnTrain) backLeft = 0;
            if (backLeft <= 0) return false;
            if (push.x != 0 || push.y != 0)
            {
                backLeft = 0;
                return false;
            }
            double step = Math.Min(backLeft, Math.Max(STEP_BACK * 0.15, backLeft) * BACK_RATE * dt);
            backLeft -= step;
            double nx = p.x + backAway.x * step, ny = p.y + backAway.y * step;
            if (Player.Standable(nx, ny, open, world.model, world.solids, walkPaved, OnFootBeyond))
            {
                p.x = nx;
                p.y = ny;
            }
            else backLeft = 0;
            if (backRecord >= 0 && backRecord < people.Count && !people[backRecord].hidden)
            {
                var q = people[backRecord];
                q.x -= backAway.x * step;
                q.y -= backAway.y * step;
            }
            Still(p);
            return true;
        }

        static void Still(Player p)
        {
            p.Halt();
            p.speed = 0;
            p.lift = 0;
            p.rise = 0;
        }

        /// <summary>Where whoever you're hugging (or high-fiving) is: another player, or a townsperson. Null if they're not to be seen.</summary>
        Vec2? PartnerOf(Act a)
        {
            if (a.record >= 0) return a.record < people.Count && !people[a.record].hidden ? new Vec2(people[a.record].x, people[a.record].y) : (Vec2?)null;
            return a.partner != null ? remotes?.PositionOf(a.partner) : null;
        }

        /// <summary>Is this player here and within `reach` of you?</summary>
        bool Near(string key, double reach)
        {
            var at = remotes?.PositionOf(key);
            return at != null && player != null && Numbers.Hypot(at.Value.x - player.x, at.Value.y - player.y) <= reach;
        }

        // Picnics ------------------------------------------------------------------------------

        PicnicSpot? PicnicOf(string key)
        {
            if (key == null) return null;
            if (key == LOCAL_PICNIC) return localPicnic;
            foreach (var p in roomPicnics) if (p.key == key) return p;
            return null;
        }

        /// <summary>Every picnic to draw: the room's, and yours waiting on it (or offline).</summary>
        void AllPicnics(List<PicnicSpot> into)
        {
            into.Clear();
            into.AddRange(roomPicnics);
            if (localPicnic != null) into.Add(localPicnic.Value);
        }

        /// <summary>A picnic's seat: where, which way it faces, and how high its bench is over the map (the ground under it too).</summary>
        (Vec2 at, double heading, double floor)? SeatAt(string key, int seat)
        {
            var p = PicnicOf(key);
            if (p == null || world == null || seat < 0 || seat >= Picnics.SEATS) return null;
            var (at, heading) = Picnics.Seat(new Vec2(p.Value.x, p.Value.y), p.Value.heading, seat);
            return (at, heading, Picnics.SEAT_HEIGHT + world.Ground(at.x, at.y));
        }

        /// <summary>The picnics drawn, redrawn only when they've changed.</summary>
        void DrawPicnics()
        {
            if (picnicViews == null) return;
            AllPicnics(wantPicnics);
            if (!drawnDirty && Same(wantPicnics, shownPicnics)) return;
            drawnDirty = false;
            shownPicnics.Clear();
            shownPicnics.AddRange(wantPicnics);
            picnicViews.Sync(shownPicnics);
        }

        static bool Same(List<PicnicSpot> a, List<PicnicSpot> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].key != b[i].key || a[i].x != b[i].x || a[i].y != b[i].y || a[i].heading != b[i].heading || a[i].by != b[i].by) return false;
            return true;
        }

        /// <summary>Which seats at this picnic someone's sat in (you included).</summary>
        bool[] SeatsTaken(string key)
        {
            var taken = new bool[Picnics.SEATS];
            if (remotes != null)
                foreach (var w in remotes.Walkers())
                    if (w.act.kind == ActKind.Sit && w.act.picnic == key && w.act.seat >= 0 && w.act.seat < Picnics.SEATS) taken[w.act.seat] = true;
            if (act.kind == ActKind.Sit && act.picnic == key) taken[act.seat] = true;
            return taken;
        }

        /// <summary>A free seat at a picnic beside you, and whose picnic it is; null if there's none.</summary>
        (PicnicSpot picnic, int seat)? FreeSeatNear()
        {
            var p = player;
            if (p == null || InCar || room != null) return null;
            AllPicnics(drawnPicnics);
            (PicnicSpot, int)? best = null;
            double bestD = double.MaxValue;
            foreach (var pic in drawnPicnics)
            {
                if (act.kind == ActKind.Sit && act.picnic == pic.key) continue;
                int seat = Picnics.NearestFree(new Vec2(pic.x, pic.y), pic.heading, new Vec2(p.x, p.y), SeatsTaken(pic.key));
                if (seat < 0) continue;
                double d = Numbers.Hypot(pic.x - p.x, pic.y - p.y);
                if (d < bestD)
                {
                    bestD = d;
                    best = (pic, seat);
                }
            }
            return best;
        }

        /// <summary>Where a picnic would go laid in front of you now (the table's middle and heading), or null if there's no room for one.</summary>
        (Vec2 at, double heading)? PicnicRoom()
        {
            var p = player;
            if (p == null || world == null || InCar || room != null || Scripted?.Invoke() != null || p.lift > 0 || act.kind != ActKind.None || open == null || open.Length == 0) return null;
            var (at, heading) = Picnics.LaidBy(new Vec2(p.x, p.y), p.heading);
            foreach (var q in Picnics.Footprint(at, heading))
            {
                // On open ground, clear of anything solid, and off the streets and their sidewalks.
                if (!Player.Standable(q.x, q.y, open, world.model, world.solids)) return null;
                if (world.kerbs.Edge(q.x, q.y) <= Layout.SIDEWALK + 0.02) return null;
            }
            AllPicnics(drawnPicnics);
            foreach (var other in drawnPicnics) if (Numbers.Hypot(other.x - at.x, other.y - at.y) < Picnics.APART) return null;
            return (at, heading);
        }

        /// <summary>
        /// The picnic key (P; B on the pad, with no car in reach): up from your seat, sat down at a free one beside you,
        /// or a picnic laid out in front of you and sat at. False if there was nothing to do (`say`: tell them why).
        /// </summary>
        bool PicnicPress(bool say)
        {
            if (player == null || InCar) return false;
            if (act.kind == ActKind.Sit)
            {
                StandUp();
                return true;
            }
            if (act.IsGesture) return false;
            // Not aboard a train: a picnic stays where it's laid, and the train would be gone from it (the room says no too).
            if (OnTrain)
            {
                if (say) Note("No picnics aboard the train");
                return false;
            }
            var free = FreeSeatNear();
            if (free != null)
            {
                var (pic, seat) = free.Value;
                if (pic.key == LOCAL_PICNIC && Online) return false;
                if (Online && !(OnTogether?.Invoke(Protocol.MSG_SIT, new Dictionary<string, object> { ["picnic"] = pic.key, ["seat"] = seat }) ?? false)) return false;
                Guess(Act.Sit(pic.key, seat));
                return true;
            }
            var spot = PicnicRoom();
            if (spot == null)
            {
                if (say) Note(room != null ? "Picnics are for outdoors" : "No room for a picnic here: try some open grass");
                return false;
            }
            var (at, heading) = spot.Value;
            if (Online && !(OnTogether?.Invoke(Protocol.MSG_PICNIC, new Dictionary<string, object> { ["x"] = at.x, ["z"] = at.y, ["yaw"] = heading }) ?? false)) return false;
            localPicnic = new PicnicSpot { key = LOCAL_PICNIC, x = at.x, y = at.y, heading = heading, by = "your" };
            Guess(Act.Sit(LOCAL_PICNIC, 0));
            return true;
        }

        /// <summary>Up from a picnic (offline, the last up: it's packed away).</summary>
        void StandUp()
        {
            if (act.kind != ActKind.Sit) return;
            if (Online) OnTogether?.Invoke(Protocol.MSG_STAND, new Dictionary<string, object>());
            else localPicnic = null;
            Guess(Act.None);
        }

        /// <summary>Sat at a picnic: up from it (G, B, a jump). True if you were.</summary>
        bool StandFromPicnic()
        {
            if (act.kind != ActKind.Sit) return false;
            StandUp();
            return true;
        }

        // Hugs and high fives ----------------------------------------------------------------

        /// <summary>Who you'd hug or high-five now: the nearest player on foot and free, or a townsperson stopped for you, in reach and before you.</summary>
        (string key, int record, string name)? GestureTarget()
        {
            var p = player;
            if (p == null || InCar || act.kind != ActKind.None) return null;
            double fx = Math.Sin(p.heading), fy = Math.Cos(p.heading);
            (string, int, string)? best = null;
            double bestD = Together.REACH;
            bool Before(double x, double y, out double d)
            {
                double dx = x - p.x, dy = y - p.y;
                d = Numbers.Hypot(dx, dy);
                return d < bestD && (d < 0.4 || (dx * fx + dy * fy) / d > 0.2);
            }
            if (remotes != null && !Deserted)
                foreach (var w in remotes.Walkers())
                    if (w.onFoot && w.act.kind == ActKind.None && Before(w.x, w.y, out double d))
                    {
                        bestD = d;
                        best = (w.key, -1, string.IsNullOrEmpty(w.name) ? "them" : w.name);
                    }
            if (noticing != null && !noticing.hidden && Before(noticing.x, noticing.y, out double dn))
            {
                int r = people.IndexOf(noticing);
                if (r >= 0)
                {
                    bestD = dn;
                    best = (null, r, "them");
                }
            }
            // Whoever's following you, wherever they are about you (they walk behind you): you turn to them.
            if (!followersAboard)
                foreach (var f in followers)
                {
                    if (f.hidden) continue;
                    double d = Numbers.Hypot(f.x - p.x, f.y - p.y);
                    int r = people.IndexOf(f);
                    if (r < 0 || d >= bestD) continue;
                    bestD = d;
                    best = (null, r, "them");
                }
            return best;
        }

        /// <summary>
        /// The hug key (H; X on the pad) or the high five key (5; Y): yes to someone who's asked you for it, or asking
        /// whoever's before you (a townsperson needs no asking). False if there was nothing to do (`say`: tell them why).
        /// </summary>
        bool GesturePress(ActKind kind, bool say)
        {
            if (player == null || InCar || act.kind != ActKind.None) return false;
            for (int i = inbox.Count - 1; i >= 0; i--)
            {
                var a = inbox[i];
                if (a.kind != kind) continue;
                inbox.RemoveAt(i);
                OnTogether?.Invoke(Protocol.MSG_ANSWER, new Dictionary<string, object> { ["from"] = a.key, ["kind"] = Together.Name(kind), ["yes"] = true });
                return true;
            }
            var t = GestureTarget();
            if (t == null)
            {
                if (say) Note($"Nobody near enough for {Together.Words(kind)}");
                return false;
            }
            var (key, record, name) = t.Value;
            if (record >= 0)
            {
                if (Online && !(OnTogether?.Invoke(Protocol.MSG_ACT, new Dictionary<string, object> { ["kind"] = Together.Name(kind), ["record"] = record }) ?? false)) return false;
                offlineUntil = time + Together.Seconds(kind);
                Guess(Act.WithTownsperson(kind, record));
                return true;
            }
            if (!(OnTogether?.Invoke(Protocol.MSG_ASK, new Dictionary<string, object> { ["to"] = key, ["kind"] = Together.Name(kind) }) ?? false)) return false;
            asking = new Ask { key = key, name = name, kind = kind, at = time };
            return true;
        }

        /// <summary>A jump while sat (up you get) or mid-hug (not now). True if it wasn't a jump.</summary>
        bool JumpTogether()
        {
            if (StandFromPicnic()) return true;
            return act.IsGesture;
        }

        /// <summary>The pad's X, Y and B, given to hugs, high fives and picnics when there's one to be had. True if they were.</summary>
        bool PadTogether(int button)
        {
            if (button == Button.X) return GesturePress(ActKind.Hug, false);
            if (button == Button.Y) return GesturePress(ActKind.Five, false);
            if (button == Button.B)
            {
                if (act.kind == ActKind.Sit) return StandFromPicnic();
                if (InCar || CarInReach() != null) return false;
                return PicnicPress(false);
            }
            return false;
        }

        // Drawing ----------------------------------------------------------------------------

        /// <summary>A new set of other players (a new town or space): told where picnics' seats are, you and the townsfolk are; picnics drawn in it.</summary>
        void WireTogether()
        {
            if (remotes != null)
            {
                remotes.PicnicSeat = SeatAt;
                remotes.You = () => player != null && !InCar ? new Vec2(player.x, player.y) : (Vec2?)null;
                remotes.Townsperson = r => r >= 0 && r < people.Count && !people[r].hidden ? new Vec2(people[r].x, people[r].y) : (Vec2?)null;
            }
            picnicViews?.Clear();
            picnicViews = world != null ? new PicnicViews(world.root.transform, library) : null;
            drawnDirty = true;
            posedFolk.Clear();
        }

        /// <summary>Into the next space of the county: the picnics move with everything else (till the room says again).</summary>
        void ShiftTogether(double dx, double dy)
        {
            for (int i = 0; i < roomPicnics.Count; i++)
            {
                var p = roomPicnics[i];
                p.x -= dx;
                p.y -= dy;
                roomPicnics[i] = p;
            }
            if (localPicnic != null)
            {
                var p = localPicnic.Value;
                p.x -= dx;
                p.y -= dy;
                localPicnic = p;
            }
        }

        /// <summary>Each frame, once everyone's posed: you, and the townsfolk you (or anyone else) are hugging or high-fiving.</summary>
        void PoseTogether()
        {
            var p = player;
            Transform space = world?.root.transform;
            if (space == null) return;
            Vector3 At(Vec2 v) => space.TransformPoint(Coords.Map(v.x, v.y));
            var with = act.IsGesture ? PartnerOf(act) : null;
            string now = with != null ? actString : "";
            bool restart = now != posedAct && now != "";
            posedAct = now;
            if (playerAvatar != null && p != null)
            {
                if (with != null) playerAvatar.SetGesture(act.kind, At(with.Value), restart);
                else playerAvatar.SetGesture(ActKind.None, Vector3.zero);
            }
            // The townsfolk in a hug or high five: yours, and other players'.
            posing.Clear();
            void Folk(int record, ActKind kind, Vec2 toward)
            {
                if (record < 0 || record >= avatars.Count || avatars[record] == null) return;
                posing.Add(record);
                avatars[record].SetGesture(kind, At(toward), restart && !posedFolk.Contains(record));
            }
            if (with != null && act.record >= 0 && p != null) Folk(act.record, act.kind, new Vec2(p.x, p.y));
            if (remotes != null)
                foreach (var w in remotes.Walkers())
                    if (w.act.IsGesture && w.act.record >= 0) Folk(w.act.record, w.act.kind, new Vec2(w.x, w.y));
            foreach (int r in posedFolk)
                if (!posing.Contains(r) && r < avatars.Count && avatars[r] != null) avatars[r].SetGesture(ActKind.None, Vector3.zero);
            posedFolk.Clear();
            posedFolk.UnionWith(posing);
        }

        /// <summary>
        /// What the prompt line says about hugs, high fives and picnics, given what it would say otherwise (`base`,
        /// null for nothing; `carNear`: a car in reach, whose key is the picnic's on the pad).
        /// </summary>
        string TogetherPrompt(string basePrompt, bool carNear)
        {
            if (act.kind == ActKind.Sit)
            {
                var pic = PicnicOf(act.picnic);
                string whose = pic == null || string.IsNullOrEmpty(pic.Value.by) || pic.Value.by == "your" ? "your" : $"{pic.Value.by}'s";
                return $"At {whose} picnic · {PicnicKey} or walk off to get up";
            }
            if (act.IsGesture)
            {
                string name = act.record >= 0 ? "them" : NameOfRemote(act.partner) ?? "them";
                return act.kind == ActKind.Hug ? $"Hugging {name}" : $"High five with {name}!";
            }
            if (inbox.Count > 0)
            {
                var a = inbox[inbox.Count - 1];
                return a.kind == ActKind.Hug ? $"{a.name} asks for a hug · {HugKey} to hug back" : $"{a.name} wants a high five · {FiveKey} to high five back";
            }
            if (asking != null) return $"Asked {asking.Value.name} for {Together.Words(asking.Value.kind)}…";
            if (note != null) return note;
            var t = GestureTarget();
            if (t != null)
            {
                string hint = $"{HugKey} to hug · {FiveKey} to high five{(t.Value.record >= 0 ? "" : " " + t.Value.name)}";
                return basePrompt != null ? $"{basePrompt} · {hint}" : $"Press {hint}";
            }
            if (basePrompt != null && carNear) return basePrompt;
            var free = FreeSeatNear();
            if (free != null && !(free.Value.picnic.key == LOCAL_PICNIC && Online))
            {
                string by = free.Value.picnic.by;
                string sit = $"Press {PicnicKey} to sit at {(string.IsNullOrEmpty(by) || by == "your" ? "the" : by + "'s")} picnic";
                return basePrompt != null ? $"{basePrompt} · {sit}" : sit;
            }
            if (basePrompt != null) return basePrompt;
            // Stood still somewhere a picnic would go: say so.
            if (player != null && player.speed < 0.05 && !player.IsAuto && PicnicRoom() != null) return $"Press {PicnicKey} for a picnic";
            return null;
        }

        string NameOfRemote(string key)
        {
            if (remotes == null || key == null) return null;
            foreach (var w in remotes.Walkers()) if (w.key == key) return string.IsNullOrEmpty(w.name) ? null : w.name;
            return null;
        }
    }
}

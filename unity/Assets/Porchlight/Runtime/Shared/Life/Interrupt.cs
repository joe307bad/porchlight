// Townsfolk stopped by a player. A player walks up to someone out on foot and they
// stop to talk; asked along, they follow the player about. Either way their day is
// put on hold where they stand: their walk is given up (out of any crowd at a kerb,
// off any queue for the bus, away from the market's stalls), nothing of theirs runs,
// and they're drawn wherever the player's game says they are (Explore/Company.cs).
// A trip that comes due meanwhile waits, as it does for anyone still on their last.
//
// Let go, they do their best to get back to their day from wherever they've been
// taken: on to where that leg of their trip was going (their car, the bus stop, the
// door), from where they stand; back to the market if they were browsing it; or off
// on the trip that came due while they were held. Nobody is put anywhere: they walk.
// docs/npc-company.md has the whole of it.

using System;
using System.Collections.Generic;
using Porchlight.Core;

namespace Porchlight.Life
{
    public sealed partial class TownLife
    {
        /// <summary>Who a player has stopped (by person id), and whether they're following them about.</summary>
        readonly Dictionary<int, bool> stopped = new Dictionary<int, bool>();

        /// <summary>How many people have been stopped by a player today (the day's figures don't count it: it's for the checks and Manage's focus).</summary>
        public int interruptions;
        /// <summary>Encounters kept a person (Manage's focus view: a day's worth).</summary>
        const int MET_KEPT = 6;

        /// <summary>Is person `id` stopped by a player now?</summary>
        public bool IsStopped(int id) => stopped.ContainsKey(id);

        /// <summary>Is person `id` following a player about now?</summary>
        public bool IsFollowing(int id) => stopped.TryGetValue(id, out bool f) && f;

        /// <summary>
        /// Whoever's drawn in person slot `slot` is stopped by a player, standing at `at` (and `following` them, or
        /// not). Again while they're held, it only says where they are now. False if nobody out on foot is there:
        /// someone in a car or on the bus has no slot, so it's only ever someone walking, waiting to cross, at a
        /// bus stop or at the market.
        /// </summary>
        public bool Hold(int slot, Vec2 at, bool following)
        {
            int id = PersonInSlot(slot);
            if (id < 0) return false;
            var p = people[id];
            if (!stopped.ContainsKey(id))
            {
                bool walking = p.trip != null && p.trip.leg >= 0 && p.trip.leg < p.trip.legs.Count && (p.trip.legs[p.trip.leg].kind == LegKind.Walk || p.trip.legs[p.trip.leg].kind == LegKind.Wait);
                bool browsing = p.trip == null && p.browseSince >= 0;
                if (!walking && !browsing) return false;
                // Off their feet's business: no walk, no crowd, no queue for the bus, not among the stalls.
                StopWalking(p);
                if (p.trip != null && p.trip.legs[p.trip.leg].kind == LegKind.Wait) LeaveBus(p);
                if (browsing) LeaveMarket(p);
                interruptions++;
                // Kept for Manage: when, what they were doing, and (as it goes on) how long chatting and following.
                if (p.met == null) p.met = new List<Encounter>(MET_KEPT);
                if (p.met.Count >= MET_KEPT) p.met.RemoveAt(0);
                p.met.Add(new Encounter { started = Now, since = Now, following = following, followed = following, during = p.trip != null ? PurposeText(p.trip.purpose) : "At the market" });
            }
            else if (stopped[id] != following) Accrue(p, following);
            stopped[id] = following;
            p.standing = at;
            return true;
        }

        /// <summary>
        /// Let go whoever's held in person slot `slot`, standing at `at`: back to their day from there (see the top).
        /// Nothing if nobody held is there.
        /// </summary>
        public void Release(int slot, Vec2 at)
        {
            int id = PersonInSlot(slot);
            if (id < 0 || !stopped.Remove(id)) return;
            var p = people[id];
            p.standing = at;
            var e = Current(p);
            if (e != null)
            {
                Accrue(p, e.following);
                e.ended = Now;
            }
            var trip = p.trip;
            if (trip != null)
            {
                var leg = trip.legs[trip.leg];
                if (leg.kind == LegKind.Wait)
                {
                    // Back to the stop to wait again, then on as they were.
                    var stop = busStops[leg.board].at;
                    trip.legs.Insert(trip.leg, new Leg { kind = LegKind.Walk, from = at, to = stop });
                    StartWalk(p, at, stop);
                    return;
                }
                StartWalk(p, at, WalkTarget(p, trip));
                return;
            }
            if (p.delayed)
            {
                // Their next trip came due while they were held: off on it now, from here (StartTrip's origin).
                p.delayed = false;
                Schedule(K_TRIP, p.id, Now);
                return;
            }
            if (market != null && !p.at.border && p.at.id == MARKET)
            {
                BackToMarket(p, at);
                return;
            }
            // Nowhere to be (it can't happen: only those out are held): indoors where they were.
            FreePersonSlot(p);
        }

        /// <summary>The encounter they're in now, if they're held (or were, till this moment), or null.</summary>
        static Encounter Current(Person p) => p.met != null && p.met.Count > 0 && p.met[p.met.Count - 1].ended < 0 ? p.met[p.met.Count - 1] : null;

        /// <summary>The time since the last change in how they're held, added to chatting or following; held `following` from now.</summary>
        void Accrue(Person p, bool following)
        {
            var e = Current(p);
            if (e == null) return;
            long d = Math.Max(0, Now - e.since);
            if (e.following) e.followedMs += d;
            else e.stoppedMs += d;
            e.since = Now;
            e.following = following;
            e.followed |= following;
        }

        /// <summary>"2 min", "40 s", "1 h 5 min": how long, for Manage.</summary>
        public static string Span(long ms)
        {
            long s = Math.Max(0, ms) / 1000;
            if (s < 60) return $"{s} s";
            long m = (s + 30) / 60;
            return m < 60 ? $"{m} min" : $"{m / 60} h{(m % 60 > 0 ? $" {m % 60} min" : "")}";
        }

        /// <summary>An encounter in a line for Manage: "Chatted 2 min, then followed a player 5 min (on the way: going to work)".</summary>
        public string EncounterText(Encounter e)
        {
            long chat = e.Stopped(Now), walk = e.Followed(Now);
            string what = !e.followed ? $"Stopped to chat with a player, {Span(chat)}"
                : chat < 1000 ? $"Followed a player, {Span(walk)}"
                : $"Stopped to chat with a player {Span(chat)}, then followed them {Span(walk)}";
            return e.ended < 0 ? $"{what} so far" : what;
        }

        /// <summary>Where the walk leg they're on goes: their car if they're walking to it (it's parked where it is now), else the leg's end.</summary>
        Vec2 WalkTarget(Person p, Trip trip)
        {
            var leg = trip.legs[trip.leg];
            bool toCar = trip.leg + 1 < trip.legs.Count && trip.legs[trip.leg + 1].kind == LegKind.Drive;
            var c = p.car >= 0 ? cars[p.car] : null;
            return toCar && c != null ? CarDoor(c) : leg.to;
        }

        /// <summary>Taken away from the market while browsing it: a walk back to it, from where they stand, and they browse again.</summary>
        void BackToMarket(Person p, Vec2 at)
        {
            var trip = new Trip { id = (int)stats.started, from = p.at, to = p.at, purpose = Purpose.Market, started = Now, mode = Mode.Walk };
            trip.legs.Add(new Leg { kind = LegKind.Walk, from = at, to = Door(p.at) });
            p.trip = trip;
            Count(p, -1);
            p.where = Where.OnTrip;
            stats.Started(trip, Now);
            NextLeg(p);
        }

        /// <summary>What someone held is doing, for their tag and Manage (null: not held).</summary>
        string HeldText(int id) => !stopped.TryGetValue(id, out bool f) ? null : f ? "Following someone" : "Stopped to chat";
    }
}

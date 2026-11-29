// Your company among the townsfolk, and everyone else's. Walk up to someone out on
// foot, a wanderer or one of the town's people on their way somewhere, and they stop
// and look at you; their day waits (Life/Interrupt.cs). They stay stopped while you
// stay near, until they've waited long enough to be asked along (PATIENCE), when
// they turn away. Ask them along (jump) and they follow you about; send them off
// (jump, facing them) and they turn away. Either way, or walking off from them,
// they're let go, and go back to their stroll or their day from where they are.
//
// Online, your game says who's in your company and where they are (CompanyNow, sent
// by Multiplayer ten times a second). The server holds them there for everyone, so
// other players see them stood with you or following you; and each player's company
// comes back on them (RemoteState.company), so nobody stops someone already in
// another's, and the room's host (where a player hosts) holds them where that player
// says. docs/npc-company.md has the whole of it.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Rendering;

namespace Porchlight.App
{
    public sealed partial class ExploreView
    {
        /// <summary>How long someone stopped for you waits to be asked along before they turn away (s), and how long after that they won't stop for you again.</summary>
        const double PATIENCE = 30, IMPATIENT = 20;
        /// <summary>Someone stopped for you stays stopped while you're this near (tiles): further than NOTICE, so a step back doesn't let them go.</summary>
        const double NOTICE_KEEP = 1.8;
        /// <summary>How quickly someone in another player's company closes on where they're said to be (per second), here as the room's host.</summary>
        const double OTHERS_EASE = 8;

        /// <summary>How long whoever's stopped for you has been stood there (s).</summary>
        double noticedFor;
        /// <summary>The townsfolk in other players' company here (by record): whose, and how; and the same as said, for holding them.</summary>
        readonly Dictionary<int, (string name, CompanyMode mode)> othersCompany = new Dictionary<int, (string, CompanyMode)>();
        readonly List<CompanyEntry> othersEntries = new List<CompanyEntry>();
        /// <summary>Other players' company, held here while we run the town (the room's host).</summary>
        readonly HeldPeople othersHeld = new HeldPeople();
        /// <summary>The server's word on who the townsperson you're by is, and what they're doing (kept to put your company's own words with).</summary>
        string heardName, heardDoing;

        /// <summary>The townsfolk records that stroll by themselves (the town's walkers come after them, then drivers put out of cars).</summary>
        int Wanderers => traffic == null ? people.Count : basePeople - traffic.walkers.Count;

        /// <summary>Your company now, to tell the room (in the town's tiles): whoever's following you (aboard, while you're in a vehicle), and whoever's stopped for you.</summary>
        public List<CompanyEntry> CompanyNow()
        {
            var o = new List<CompanyEntry>();
            if (player == null || world == null) return o;
            var mode = InCar || followersAboard ? CompanyMode.Aboard : CompanyMode.Following;
            foreach (var f in followers)
            {
                int r = people.IndexOf(f);
                if (r >= 0) o.Add(new CompanyEntry { record = r, mode = mode, x = f.x, y = f.y, heading = f.heading });
            }
            if (noticing != null)
            {
                int r = people.IndexOf(noticing);
                if (r >= 0) o.Add(new CompanyEntry { record = r, mode = CompanyMode.Stopped, x = noticing.x, y = noticing.y, heading = noticing.heading });
            }
            return o;
        }

        /// <summary>Everyone else's company, as the room has it on them (in the town's tiles).</summary>
        void HearCompany(List<RemoteState> players)
        {
            othersCompany.Clear();
            othersEntries.Clear();
            if (players == null) return;
            foreach (var p in players)
            {
                if (p.away || string.IsNullOrEmpty(p.company)) continue;
                foreach (var e in Company.Parse(p.company))
                {
                    if (othersCompany.ContainsKey(e.record)) continue;
                    othersCompany[e.record] = (p.name, e.mode);
                    othersEntries.Add(e);
                }
            }
        }

        /// <summary>Forget everyone's company (a new town, or out of the room).</summary>
        void ForgetCompany()
        {
            othersHeld.Forget();
            othersCompany.Clear();
            othersEntries.Clear();
            noticedFor = 0;
            heardName = heardDoing = null;
        }

        /// <summary>Is record `r` in another player's company?</summary>
        bool OthersHave(int r) => r >= 0 && othersCompany.ContainsKey(r);

        /// <summary>Where one of the town's people is drawn among its walkers (-1: they're a wanderer, or not here).</summary>
        int SlotOf(Pedestrian q)
        {
            if (!q.puppet || traffic == null) return -1;
            int r = people.IndexOf(q);
            return r < 0 ? -1 : r - Wanderers;
        }

        /// <summary>
        /// One of the town's people stopped (or following you), in the town's life too, where it's run here. False:
        /// there's nobody of theirs to hold any more (the slot's empty). Online, following the server, it holds them.
        /// </summary>
        bool HoldInLife(Pedestrian q, bool following)
        {
            if (!q.puppet || !authority || traffic == null) return true;
            int slot = SlotOf(q);
            return slot >= 0 && traffic.life.Hold(slot, new Vec2(q.x, q.y), following);
        }

        /// <summary>One of the town's people let go: back to their day from where they stand, where the town's life is run here.</summary>
        void ReleaseInLife(Pedestrian q)
        {
            if (!q.puppet || !authority || traffic == null) return;
            int slot = SlotOf(q);
            if (slot >= 0) traffic.life.Release(slot, new Vec2(q.x, q.y));
        }

        /// <summary>
        /// Who stops for you this frame: whoever already has, while you stay near and they've the patience (then they turn
        /// away); else the nearest within reach who's free to (not sent off lately, not out of sight, nobody else's).
        /// </summary>
        Pedestrian Noticed(Player p, double dt)
        {
            foreach (var q in people) if (q.aloof > 0) q.aloof -= dt;
            if (noticing != null && people.Contains(noticing) && Numbers.Hypot(noticing.x - p.x, noticing.y - p.y) <= NOTICE_KEEP && !OthersHave(people.IndexOf(noticing)))
            {
                noticedFor += dt;
                if (noticedFor < PATIENCE) return noticing;
                // Waited long enough to be asked along: they turn away and get on with their day.
                var bored = noticing;
                noticing = null;
                bored.Leave(new Vec2(p.x, p.y), world.sidewalks);
                bored.aloof = IMPATIENT;
                ReleaseInLife(bored);
            }
            Pedestrian near = null;
            double bestD = NOTICE;
            for (int i = 0; i < people.Count; i++)
            {
                var q = people[i];
                if (q.following || q.aloof > 0 || q.hidden || q.held || OthersHave(i)) continue;
                double d = Numbers.Hypot(q.x - p.x, q.y - p.y);
                if (d < bestD)
                {
                    bestD = d;
                    near = q;
                }
            }
            return near;
        }

        /// <summary>
        /// Your company kept: anyone another player has (the room gave them to whoever stopped them first) let go here;
        /// and, running the town here, the town's people in it held in its life, and other players' company held where
        /// they say (the room's host).
        /// </summary>
        void KeepCompany(double dt)
        {
            if (othersCompany.Count > 0)
            {
                if (noticing != null && OthersHave(people.IndexOf(noticing))) Notice(null);
                for (int i = followers.Count - 1; i >= 0; i--)
                    if (OthersHave(people.IndexOf(followers[i])))
                    {
                        followers[i].following = false;
                        followers[i].waving = 0;
                        followers.RemoveAt(i);
                    }
            }
            if (!authority || traffic == null || world == null) return;
            for (int i = followers.Count - 1; i >= 0; i--)
                if (!HoldInLife(followers[i], true))
                {
                    followers[i].following = false;
                    followers.RemoveAt(i);
                }
            if (noticing != null && !HoldInLife(noticing, false))
            {
                noticing.lookAt = null;
                noticing = null;
            }
            othersHeld.Apply(othersEntries, people, traffic, world.sidewalks, Wanderers, dt, Math.Min(1, dt * OTHERS_EASE));
        }

        /// <summary>No longer running the town here: other players' company is the server's (or the new host's) to hold.</summary>
        void LetOthersGo()
        {
            if (world != null) othersHeld.Clear(people, traffic, world.sidewalks, Wanderers);
            else othersHeld.Forget();
        }

        /// <summary>What someone's doing if they're in anyone's company ("Following you", "Chatting with Sam"), or null.</summary>
        string CompanyDoing(Pedestrian q, int record)
        {
            if (followers.Contains(q)) return "Following you";
            if (noticing == q) return "Stopped to chat with you";
            if (othersCompany.TryGetValue(record, out var o))
            {
                string who = string.IsNullOrEmpty(o.name) ? "someone" : o.name;
                return o.mode == CompanyMode.Stopped ? $"Chatting with {who}" : $"Following {who}";
            }
            return null;
        }
    }
}

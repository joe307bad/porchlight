// A player's company: the townsfolk they've stopped to talk to, and whoever's
// following them about. The player's game walks them (ExploreView), and says
// where they are about ten times a second (MSG_COMPANY); the room keeps it on the
// player (the Player schema's `company`) for everyone in it to see, and passes it
// to the server's town (sim/src/SimTown.cs), which holds those people where the
// player says, out of their own stroll or day, so every game following the town
// sees them stood talking or tagging along. Dropped from the list, they're let go
// back to it (Life/Interrupt.cs) from where they were last said to be.
//
// On the wire it's a string: "record,mode,x,y,heading;…", a record being the
// person's place in the town's townsfolk (wanderers first, then the town's
// people slots, then drivers put out of cars: WorldSync's order), x and y in the
// room's tiles, and the heading in radians. Pure. docs/npc-company.md has the rest.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Porchlight.Core;

namespace Porchlight.Explore
{
    /// <summary>How someone's in a player's company: stopped to talk, following them, or following them in their car (out of sight).</summary>
    public enum CompanyMode { Stopped = 1, Following = 2, Aboard = 3 }

    public struct CompanyEntry
    {
        /// <summary>Their place in the town's townsfolk (WorldSync's records).</summary>
        public int record;
        public CompanyMode mode;
        /// <summary>Where they are (tiles: the room's, on the wire) and which way they face (radians, 0 facing +y).</summary>
        public double x, y, heading;
    }

    public static class Company
    {
        /// <summary>Most a player keeps company with at once (someone stopped, and someone following, with room to spare).</summary>
        public const int MAX = 4;
        /// <summary>Highest record that can be named.</summary>
        public const int MAX_RECORD = 0xFFFF;

        public static string Encode(IReadOnlyList<CompanyEntry> list)
        {
            if (list == null || list.Count == 0) return "";
            var b = new StringBuilder();
            for (int i = 0; i < list.Count && i < MAX; i++)
            {
                var e = list[i];
                if (i > 0) b.Append(';');
                double turn = e.heading / (2 * Math.PI);
                double heading = (turn - Math.Floor(turn)) * 2 * Math.PI;
                b.Append(e.record.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(((int)e.mode).ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(e.x.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                    .Append(e.y.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                    .Append(heading.ToString("F2", CultureInfo.InvariantCulture));
            }
            return b.ToString();
        }

        /// <summary>A company string as the room has it; anything malformed in it is left out.</summary>
        public static List<CompanyEntry> Parse(string s)
        {
            var o = new List<CompanyEntry>();
            if (string.IsNullOrEmpty(s)) return o;
            foreach (var part in s.Split(';'))
            {
                if (o.Count >= MAX) break;
                var f = part.Split(',');
                if (f.Length != 5) continue;
                if (!int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out int record) || record > MAX_RECORD) continue;
                if (!int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out int mode) || mode < 1 || mode > 3) continue;
                if (!Num(f[2], out double x) || !Num(f[3], out double y) || !Num(f[4], out double heading)) continue;
                o.Add(new CompanyEntry { record = record, mode = (CompanyMode)mode, x = x, y = y, heading = heading });
            }
            return o;
        }

        static bool Num(string s, out double v) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
    }

    /// <summary>
    /// The townsfolk in other players' company, as one game or the server places them: each held where its player
    /// says (eased there), out of their own walk, or their day in the town's life; and let go back to it when
    /// they're no longer listed. The server's town has one for all its players; the room's host, for everyone but itself.
    /// </summary>
    public sealed class HeldPeople
    {
        /// <summary>Further off than this (tiles), straight there rather than eased.</summary>
        const double JUMP = 3;

        readonly Dictionary<int, CompanyEntry> held = new Dictionary<int, CompanyEntry>();
        readonly HashSet<int> seen = new HashSet<int>();
        readonly List<int> gone = new List<int>();

        /// <summary>Is record `record` held now?</summary>
        public bool Holds(int record) => held.ContainsKey(record);

        public int Count => held.Count;

        /// <summary>
        /// Hold everyone in `now` (in the town's tiles) and let go anyone held who isn't. `people` are the town's
        /// townsfolk (WorldSync's order); the first `wanderers` of them stroll by themselves, the town's walkers
        /// (puppets) follow, and their day is `traffic`'s life. `ease`: how far toward where each is said to be this
        /// step (1: there; a game easing between words a tenth of a second apart, less).
        /// </summary>
        public void Apply(IReadOnlyList<CompanyEntry> now, IList<Pedestrian> people, Traffic traffic, SidewalkNetwork net, int wanderers, double dt, double ease = 1)
        {
            seen.Clear();
            if (now != null)
                foreach (var e in now)
                {
                    if (e.record < 0 || e.record >= people.Count || seen.Contains(e.record)) continue;
                    var q = people[e.record];
                    var at = new Vec2(e.x, e.y);
                    if (q.puppet)
                    {
                        // One of the town's people: their day's held too. An empty slot (nobody out in it) holds nobody.
                        int slot = e.record - wanderers;
                        bool had = held.ContainsKey(e.record);
                        if ((!had && q.hidden) || traffic?.life == null || !traffic.life.Hold(slot, at, e.mode != CompanyMode.Stopped)) continue;
                    }
                    seen.Add(e.record);
                    bool first = !held.ContainsKey(e.record);
                    held[e.record] = e;
                    Place(q, e, first ? 1 : ease, dt);
                }
            gone.Clear();
            foreach (int r in held.Keys) if (!seen.Contains(r)) gone.Add(r);
            foreach (int r in gone)
            {
                var e = held[r];
                held.Remove(r);
                if (r < people.Count) LetGo(people[r], r, e, traffic, net, wanderers);
            }
        }

        /// <summary>Let everyone go, where they were last said to be (the game's left the room, say).</summary>
        public void Clear(IList<Pedestrian> people, Traffic traffic, SidewalkNetwork net, int wanderers) =>
            Apply(null, people, traffic, net, wanderers, 0);

        /// <summary>Forget everyone held without letting them go (the town they were in is gone).</summary>
        public void Forget() => held.Clear();

        static void Place(Pedestrian q, CompanyEntry e, double ease, double dt)
        {
            q.held = true;
            q.following = false;
            q.lookAt = null;
            q.waving = 0;
            bool aboard = e.mode == CompanyMode.Aboard;
            double dx = e.x - q.x, dy = e.y - q.y;
            if (aboard || q.hidden || Numbers.Hypot(dx, dy) > JUMP) ease = 1;
            q.hidden = aboard;
            q.x += dx * ease;
            q.y += dy * ease;
            q.speed = dt > 0 && !aboard ? Numbers.Hypot(dx, dy) * ease / dt : 0;
            q.heading += Orbit.ShortestTurn(q.heading, e.heading) * ease;
        }

        static void LetGo(Pedestrian q, int record, CompanyEntry last, Traffic traffic, SidewalkNetwork net, int wanderers)
        {
            q.held = false;
            q.hidden = false;
            q.x = last.x;
            q.y = last.y;
            if (q.puppet)
            {
                // Back to their day from here; the town's life draws them from now on (or hides them, if it puts them nowhere).
                traffic?.life?.Release(record - wanderers, new Vec2(last.x, last.y));
                return;
            }
            q.aloof = 6;
            q.Rejoin(net);
        }
    }
}

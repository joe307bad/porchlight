// The townsfolk who go to work by train, drawn: waiting on the platforms, getting
// on and off while the doors are open, and sat (or a few stood) in the carriages.
// Who's where is Shared/Rail/RailRiders: a pure function of the commuters'
// tickets (RailCommuters), the timetable and the clock, so every client draws
// the same people in the same seats with nothing sent. The County Loop carries
// the public towns' commuters, your own line your own towns' (each's count by
// its size), and nobody's ever on both.
//
// Only near you: a train or platform further than RIDERS_NEAR has nobody drawn,
// and at most RIDERS_MAX figures are out at once, pooled (a figure's made once and
// handed from rider to rider, the townsfolk's own rigged people: Avatar).

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Rail;
using Porchlight.Rendering;
using UnityEngine;
using Avatar = Porchlight.Rendering.Avatar;

namespace Porchlight.App
{
    public sealed partial class Trains
    {
        /// <summary>Riders on a train or platform further than this from you (tiles) aren't drawn.</summary>
        const double RIDERS_NEAR = 70;
        /// <summary>Figures out at once, at most.</summary>
        const int RIDERS_MAX = 64;
        /// <summary>A seat's cushion: what a rider sits on (carriage terms).</summary>
        const double RIDER_SEAT = FLOOR + 0.13;
        /// <summary>The platform's top.</summary>
        const double RIDER_PLATFORM = 0.045;
        /// <summary>From the door to their seat once aboard, and back before getting off (ms); from the waiting spot to the door before (ms).</summary>
        const long RIDER_SETTLE = 3200, RIDER_TO_DOOR = 4500;
        /// <summary>Walking pace on the platform (tiles a second).</summary>
        const double RIDER_PACE = 0.3;
        /// <summary>Long enough after getting off for anyone to be off the platform and away (ms).</summary>
        const long RIDER_GONE = 150 * 1000;

        sealed class RiderFigure
        {
            public Avatar avatar;
            public Walker walker;
            public string look;
            /// <summary>Who it's drawing (a ride's key) this frame, or null.</summary>
            public string who;
            public bool seen;
        }

        readonly List<RailRiders> riderLines = new List<RailRiders>();
        readonly List<RiderFigure> riderFigures = new List<RiderFigure>();
        readonly Dictionary<string, RiderFigure> riderShown = new Dictionary<string, RiderFigure>();
        readonly TrainState[] riderStates = new TrainState[Timetable.TRAINS];
        readonly bool[] riderTrainNear = new bool[Timetable.TRAINS];
        bool[] riderStationNear = new bool[0];

        partial void RidersBuild()
        {
            foreach (var lv in lines)
            {
                RailCommuters table;
                if (lv.line.index == 0) table = RailCommuters.County;
                else
                {
                    // Your own towns on your own line, each's commuters by its size (they're grown per account: no fixed count).
                    var counts = new List<(string, int)>();
                    foreach (var st in lv.line.stations)
                    {
                        if (st.junction || st.townKey == null) continue;
                        var town = county.map.spaces.Find(s => s.townKey == st.townKey && s.isPrivate);
                        if (town == null) continue;
                        counts.Add((Porchlight.Life.TownKey.Parse(st.townKey).seed, RailCommuters.Estimate(town.width, town.height)));
                    }
                    table = RailCommuters.Of(counts);
                }
                riderLines.Add(new RailRiders(lv.line, lv.timetable, table));
            }
        }

        partial void RidersUpdate(long now, double dt)
        {
            foreach (var f in riderFigures) f.seen = false;
            var active = county.Active;
            if (active != null && view.PlayerPosition != null)
            {
                var you = active.ToWorld(view.PlayerPosition.Value);
                long day = Porchlight.Life.TownClock.DayOf(now);
                for (int i = 0; i < lines.Count && i < riderLines.Count; i++) RidersOn(lines[i], riderLines[i], you, now, day, dt);
            }
            // Whoever's not drawn now goes back in the pool.
            foreach (var f in riderFigures)
            {
                if (f.seen) continue;
                if (f.who != null) riderShown.Remove(f.who);
                f.who = null;
                f.avatar.Visible = false;
            }
        }

        void RidersOn(Line lv, RailRiders rr, Vec2 you, long now, long day, double dt)
        {
            bool any = false;
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                riderStates[k] = lv.timetable.State(k, now);
                riderTrainNear[k] = Geo.Dist(Train.CarPose(lv.line, riderStates[k], Carriage.CARS / 2).at, you) < RIDERS_NEAR;
                any |= riderTrainNear[k];
            }
            if (riderStationNear.Length < lv.line.stations.Count) riderStationNear = new bool[lv.line.stations.Count];
            var stationNear = riderStationNear;
            for (int s = 0; s < lv.line.stations.Count; s++)
            {
                stationNear[s] = Geo.Dist(lv.line.stations[s].at, you) < RIDERS_NEAR;
                any |= stationNear[s];
            }
            if (!any) return;
            var seats = RailRiders.Seats;
            foreach (var r in rr.Day(day))
            {
                if (now < r.reach || now >= r.alight + RIDER_GONE) continue;
                string key = r.ticket.Key + (r.evening ? "~" : "");
                if (now < r.board)
                {
                    // On the platform: in over the crossing to their spot, waiting, then over to the door.
                    if (!stationNear[r.from]) continue;
                    var st = lv.line.stations[r.from];
                    var path = RiderArrive(st, r);
                    long start = Math.Max(r.reach, r.board - RIDER_TO_DOOR);
                    var w = RiderFigureFor(key, r.look, root.transform);
                    if (w == null) continue;
                    if (now < start)
                    {
                        double pace = Math.Max(RIDER_PACE, path.Length / Math.Max(1, (start - r.reach) / 1000.0));
                        var (at, h, moving) = path.At((now - r.reach) / 1000.0 * pace);
                        if (!moving) h = RiderFaceTrack(lv.line, st, r.train);
                        RiderPose(w, at.x, at.y, h, moving ? pace : 0, RIDER_PLATFORM, 0, dt);
                    }
                    else
                    {
                        var spot = RailRide.By(st, r.waitT, r.waitL);
                        var door = Train.ToWorld(lv.line, lv.timetable.State(r.train, r.board), r.doorU, Carriage.LEFT - 0.15).at;
                        double f = Math.Min(1, (now - start) / (double)Math.Max(1, r.board - start));
                        double d = Geo.Dist(spot, door);
                        RiderPose(w, spot.x + (door.x - spot.x) * f, spot.y + (door.y - spot.y) * f, DetMath.Atan2(door.x - spot.x, door.y - spot.y), d / Math.Max(0.5, (r.board - start) / 1000.0), RIDER_PLATFORM, 0, dt);
                    }
                }
                else if (now < r.alight)
                {
                    // Aboard: from the door to their seat (or place in the aisle), sat, and back to the door to get off.
                    if (!riderTrainNear[r.train]) continue;
                    double su = r.seat >= 0 ? seats[r.seat].u : r.standU, sv = r.seat >= 0 ? seats[r.seat].v : r.standV;
                    double sh = r.seat >= 0 ? seats[r.seat].heading : ((r.look >> 3) & 1) == 0 ? 0 : Math.PI;
                    int c = Carriage.CarAt(su);
                    var w = RiderFigureFor(key, r.look, lv.cars[r.train][c].body.transform);
                    if (w == null) continue;
                    double mid = Carriage.CarStart(c) + Carriage.LENGTH / 2;
                    double into = (now - r.board) / (double)RIDER_SETTLE, outOf = (r.alight - now) / (double)RIDER_SETTLE;
                    double f = Math.Min(1, Math.Min(into, outOf));
                    double u = r.doorU + (su - r.doorU) * f, v = Carriage.LEFT + (sv - Carriage.LEFT) * f;
                    bool walking = f < 1;
                    double h = walking ? (into < outOf ? DetMath.Atan2(su - r.doorU, sv - Carriage.LEFT) : DetMath.Atan2(r.doorU - su, Carriage.LEFT - sv)) : sh;
                    double settled = Math.Min((now - r.board - RIDER_SETTLE) / 600.0, (r.alight - RIDER_SETTLE - now) / 600.0);
                    double sit = r.seat >= 0 ? Math.Max(0, Math.Min(1, settled)) : 0;
                    double pace = Math.Sqrt((su - r.doorU) * (su - r.doorU) + (sv - Carriage.LEFT) * (sv - Carriage.LEFT)) / (RIDER_SETTLE / 1000.0);
                    RiderPose(w, u - mid, v - Carriage.MID_V, h, walking ? pace : 0, FLOOR + (RIDER_SEAT - FLOOR) * sit, sit, dt);
                }
                else
                {
                    // Off at their stop: from the door over the crossing and away.
                    if (!stationNear[r.to]) continue;
                    var path = RiderLeave(lv.line.stations[r.to], Train.ToWorld(lv.line, lv.timetable.State(r.train, r.alight), r.doorU, Carriage.LEFT - 0.15).at);
                    var (at, h, going) = path.At((now - r.alight) / 1000.0 * RIDER_PACE);
                    if (!going) continue;
                    var w = RiderFigureFor(key, r.look, root.transform);
                    if (w == null) continue;
                    RiderPose(w, at.x, at.y, h, RIDER_PACE, RIDER_PLATFORM, 0, dt);
                }
            }
        }

        /// <summary>The way onto a platform: from the forecourt over the crossing, to their spot.</summary>
        static RiderPath RiderArrive(RailStation st, RailRiders.Ride r)
        {
            int end = RailRide.TownEnd(st);
            var on = RailRide.By(st, end * (RailLine.PLATFORM / 2 - RailRide.CROSSING / 2), RailRide.HALF_WIDTH * 0.6);
            return new RiderPath(RailRide.CrossingFoot(st), on, RailRide.By(st, r.waitT, r.waitL));
        }

        /// <summary>The way off a platform: from the door they got off by, over the crossing to the forecourt.</summary>
        static RiderPath RiderLeave(RailStation st, Vec2 door)
        {
            int end = RailRide.TownEnd(st);
            var on = RailRide.By(st, end * (RailLine.PLATFORM / 2 - RailRide.CROSSING / 2), RailRide.HALF_WIDTH * 0.6);
            return new RiderPath(door, on, RailRide.CrossingFoot(st));
        }

        /// <summary>Facing the track train `k` comes in on, across the platform.</summary>
        static double RiderFaceTrack(RailLine line, RailStation st, int k)
        {
            var track = line.TrackAt(st.s, Train.Side(Timetable.DirOf(k)));
            return DetMath.Atan2(track.x - st.at.x, track.y - st.at.y);
        }

        /// <summary>
        /// A figure for this ride under `parent`: the one it had last frame, else a free one that looks like them, else a new
        /// one (up to RIDERS_MAX), else any free one; null if all are out.
        /// </summary>
        RiderFigure RiderFigureFor(string key, int lookIndex, Transform parent)
        {
            if (!riderShown.TryGetValue(key, out var f))
            {
                string look = Catalog.CHARACTERS[lookIndex % Catalog.CHARACTERS.Length];
                RiderFigure any = null;
                foreach (var x in riderFigures)
                {
                    if (x.who != null) continue;
                    if (x.look == look)
                    {
                        f = x;
                        break;
                    }
                    any ??= x;
                }
                if (f == null && riderFigures.Count < RIDERS_MAX)
                {
                    double scale = 0.88 + 0.16 * ((lookIndex >> 5) % 100) / 100.0;
                    f = new RiderFigure { look = look, walker = new Walker(look, 0, 0, scale), avatar = Avatar.Of(look, lookIndex % 97 / 97.0, parent) };
                    riderFigures.Add(f);
                }
                f ??= any;
                if (f == null) return null;
                f.who = key;
                riderShown[key] = f;
            }
            f.seen = true;
            if (f.avatar.root.transform.parent != parent) f.avatar.root.transform.SetParent(parent, false);
            f.avatar.Visible = true;
            return f;
        }

        static void RiderPose(RiderFigure f, double x, double y, double heading, double speed, double floor, double sit, double dt)
        {
            var w = f.walker;
            w.x = x;
            w.y = y;
            w.heading = heading;
            w.speed = speed;
            w.floor = floor;
            w.sit = sit;
            f.avatar.Update(w, dt);
        }

        /// <summary>A walk along a few straight pieces (world tiles).</summary>
        readonly struct RiderPath
        {
            readonly Vec2 a, b, c;
            public double Length => Geo.Dist(a, b) + Geo.Dist(b, c);

            public RiderPath(Vec2 a, Vec2 b, Vec2 c)
            {
                this.a = a;
                this.b = b;
                this.c = c;
            }

            /// <summary>`d` tiles along: where, the way they face, and whether they're still going.</summary>
            public (Vec2 at, double heading, bool moving) At(double d)
            {
                double ab = Geo.Dist(a, b), bc = Geo.Dist(b, c);
                if (d < ab) return (Lerp(a, b, d / Math.Max(1e-6, ab)), DetMath.Atan2(b.x - a.x, b.y - a.y), true);
                d -= ab;
                double h = DetMath.Atan2(c.x - b.x, c.y - b.y);
                if (d < bc) return (Lerp(b, c, d / Math.Max(1e-6, bc)), h, true);
                return (c, h, false);
            }

            static Vec2 Lerp(Vec2 p, Vec2 q, double f) => new Vec2(p.x + (q.x - p.x) * f, p.y + (q.y - p.y) * f);
        }
    }
}

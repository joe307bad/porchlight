// Walking you aboard on your own (Enter in All aboard): from where you stand in
// a station's ground, over its crossing if you're not on the platform yet,
// across the platform to the nearest door of a train standing at it, and in.
//
// Nothing here moves you: it's a push, as a stick's would be, handed to the
// view's on-foot step (ExploreView.WalkFor), so you walk there with the
// platform's fences round you as ever, and get on exactly as you would walking
// it yourself (Trains.Station: RailRide.TryBoard, then Boarded). If the doors
// aren't open yet you wait in front of the nearest one, a step back from the
// edge, and go in when they open. Any move of your own lets go of it; so does
// the train leaving without you, or getting stuck on the way.

using System;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Rail;

namespace Porchlight.App
{
    public sealed partial class Trains
    {
        /// <summary>How far back from the platform's edge you wait for a door to open, and how far past it the last push aims (through the door).</summary>
        const double DOOR_WAIT = 0.45, DOOR_THROUGH = 0.5;
        /// <summary>Within this of a stage's point and you're on to the next.</summary>
        const double WALK_REACH = 0.12;
        /// <summary>The push eases off within this of a point (so you stop on it rather than past it), down to at least this much.</summary>
        const double WALK_EASE = 0.5, WALK_LEAST = 0.15;
        /// <summary>Not this much nearer the point you're walking to in this long, and you've got stuck: let go.</summary>
        const double STUCK_BY = 0.05, STUCK_FOR = 4;

        /// <summary>The way there, a stage at a time: to the crossing's foot, up it onto the platform, to wait by the door, through it.</summary>
        enum WalkStage { ToCrossing, UpCrossing, ToDoor, Through }

        WalkStage walkStage;
        Func<Vec2?> walkPush;
        double walkBest, walkStuck;
        WalkStage walkBestStage;

        /// <summary>Walking you aboard now (Enter's walk, not yet let go of).</summary>
        public bool WalkingAboard => walkPush != null && view.WalkFor == walkPush;

        /// <summary>You could be walked aboard: on foot, not aboard, in a station's ground with a train standing at its platform.</summary>
        public bool CanWalkAboard
        {
            get
            {
                if (Aboard || view.InCar || view.PlayerPosition == null) return false;
                var (lv, st) = StationIn(county.Active);
                return st != null && NearestDoor(lv, st, county.Active.ToWorld(view.PlayerPosition.Value), Moment) != null;
            }
        }

        /// <summary>Start walking you aboard (or carry on if you are): true if there's a train in to walk to.</summary>
        public bool WalkAboard()
        {
            if (WalkingAboard) return true;
            if (!CanWalkAboard) return false;
            var active = county.Active;
            var (_, st) = StationIn(active);
            var (t, l) = Across(st, active.ToWorld(view.PlayerPosition.Value));
            walkStage = OnPlatformProper(t, l) ? WalkStage.ToDoor : OnCrossing(st, t, l) ? WalkStage.UpCrossing : WalkStage.ToCrossing;
            walkBest = double.MaxValue;
            walkStuck = 0;
            walkBestStage = walkStage;
            // Auto-walk would take no push: off with it, so this one's yours.
            if (view.IsAuto) view.SetAuto(false);
            walkPush = WalkPush;
            view.WalkFor = walkPush;
            return true;
        }

        /// <summary>Let go of the walk (you're aboard, or it's no use).</summary>
        public void StopWalking()
        {
            if (view.WalkFor == walkPush) view.WalkFor = null;
            walkPush = null;
        }

        /// <summary>Each frame, before the station's own step (which gets you on): let go once you're aboard, or if there's nothing to walk to.</summary>
        partial void WalkUpdate(long now, double dt)
        {
            if (walkPush == null) return;
            if (!WalkingAboard || Aboard || view.InCar || view.PlayerPosition == null)
            {
                StopWalking();
                return;
            }
            var active = county.Active;
            var (lv, st) = StationIn(active);
            var you = active != null && st != null ? active.ToWorld(view.PlayerPosition.Value) : (Vec2?)null;
            var door = you != null ? NearestDoor(lv, st, you.Value, now) : null;
            if (door == null)
            {
                // Out of the station's ground, or the train's gone.
                StopWalking();
                return;
            }
            // Stuck (a wall, a fence in the way): no nearer the stage's point in a while. Waiting at a shut door isn't stuck.
            var target = Target(st, you.Value, door.Value);
            if (target == null)
            {
                walkStuck = 0;
                return;
            }
            double d = Geo.Dist(you.Value, target.Value);
            if (walkStage != walkBestStage || d < walkBest - STUCK_BY)
            {
                walkBestStage = walkStage;
                walkBest = d;
                walkStuck = 0;
            }
            else if ((walkStuck += dt) > STUCK_FOR) StopWalking();
        }

        /// <summary>The view's push for this step (this space's terms), or null to stand.</summary>
        Vec2? WalkPush()
        {
            var active = county.Active;
            var (lv, st) = StationIn(active);
            if (st == null || view.PlayerPosition == null || Aboard) return null;
            var you = active.ToWorld(view.PlayerPosition.Value);
            var door = NearestDoor(lv, st, you, Moment);
            if (door == null) return null;
            var target = Target(st, you, door.Value);
            if (target == null) return null;
            var to = Geo.Sub(target.Value, you);
            double d = Numbers.Hypot(to.x, to.y);
            if (d < 1e-6) return null;
            // A walk, not a run (Controls.WalkShare's walking band); through the door at a steady pace, eased onto the other points.
            double share = Controls.WALK_SHARE * (walkStage == WalkStage.Through ? 1 : Math.Max(WALK_LEAST, Math.Min(1, d / WALK_EASE)));
            return new Vec2(to.x / d * share, to.y / d * share);
        }

        /// <summary>
        /// Where to walk to now (world), moving on a stage once you're at its point; null to stand (by a door that isn't open yet).
        /// </summary>
        Vec2? Target(RailStation st, Vec2 you, (Vec2 at, bool open) door)
        {
            double h = RailLine.PLATFORM / 2, w = RailRide.HALF_WIDTH;
            int town = RailRide.TownEnd(st);
            double crossT = town * (h - RailRide.CROSSING / 2);
            var (dt, dl) = Across(st, door.at);
            int edge = dl >= 0 ? 1 : -1;
            for (int i = 0; i < 4; i++)
            {
                Vec2 point;
                switch (walkStage)
                {
                    case WalkStage.ToCrossing:
                        point = RailRide.CrossingFoot(st);
                        break;
                    case WalkStage.UpCrossing:
                        point = RailRide.By(st, crossT, w - DOOR_WAIT);
                        break;
                    case WalkStage.ToDoor:
                        point = RailRide.By(st, dt, edge * (w - DOOR_WAIT));
                        break;
                    default:
                        // The doors shut on the way in: back to wait by them.
                        if (!door.open)
                        {
                            walkStage = WalkStage.ToDoor;
                            continue;
                        }
                        return RailRide.By(st, dt, edge * (w + DOOR_THROUGH));
                }
                if (Geo.Dist(you, point) > WALK_REACH) return point;
                if (walkStage == WalkStage.ToDoor && !door.open) return null;
                walkStage++;
            }
            return null;
        }

        /// <summary>
        /// The nearest door (world, on the platform's edge) of a train standing at this station, and whether it's open for you:
        /// an open one if any is, else the nearest shut one (to wait by). Null if no train's in (or the one that is is about to leave).
        /// </summary>
        (Vec2 at, bool open)? NearestDoor(Line lv, RailStation st, Vec2 you, long now)
        {
            (Vec2 at, bool open)? best = null;
            double bestD = double.MaxValue;
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                var ts = lv.timetable.State(k, now);
                if (ts.standing != st.id) continue;
                // Shut to leave (not yet open on coming in): it's going without you.
                if (!ts.doorsOpen && ts.untilDoors <= Timetable.DOORS_SHUT_BEFORE + 0.01) continue;
                bool open = RailRide.DoorsOpen(ts, DoorsFor(lv.Global(k)));
                foreach (var (u, side, _) in Carriage.Doors())
                {
                    // Only the left side's open onto the platform.
                    if (side != -1) continue;
                    var at = Train.ToWorld(lv.line, ts, u, Carriage.LEFT).at;
                    double d = Geo.Dist(you, at);
                    bool better = best == null || open && !best.Value.open || open == best.Value.open && d < bestD;
                    if (!better) continue;
                    best = (at, open);
                    bestD = d;
                }
            }
            return best;
        }

        /// <summary>Where a world point is along the platform from its middle (t) and out from it towards the forecourt (l).</summary>
        static (double t, double l) Across(RailStation st, Vec2 w)
        {
            var d = Geo.Sub(w, st.at);
            var right = new Vec2(-st.along.y, st.along.x);
            return (Geo.Dot(d, st.along), Geo.Dot(d, right) * RailRide.NearSide(st));
        }

        /// <summary>On the platform itself, inside its edges (not out on the crossing).</summary>
        static bool OnPlatformProper(double t, double l) => Math.Abs(t) <= RailLine.PLATFORM / 2 && Math.Abs(l) <= RailRide.HALF_WIDTH;

        /// <summary>On the crossing over the near track, between the forecourt and the platform's town end.</summary>
        static bool OnCrossing(RailStation st, double t, double l)
        {
            double h = RailLine.PLATFORM / 2;
            int town = RailRide.TownEnd(st);
            double c0 = town > 0 ? h - RailRide.CROSSING : -h, c1 = town > 0 ? h : -h + RailRide.CROSSING;
            return t >= c0 - 0.1 && t <= c1 + 0.1 && l > RailRide.HALF_WIDTH && l <= RailRide.CROSSING_OUT + 0.6;
        }
    }
}

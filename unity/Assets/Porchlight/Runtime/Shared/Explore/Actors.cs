// People: the player (keyboard- or pad-driven, or auto-walking) and townsfolk
// walking the sidewalk graph. Pure state (position, heading, speed); the view
// poses a rigged character to match each one. Also the solid rectangles they
// can't walk through, and the streets-only mask.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Model;

namespace Porchlight.Explore
{
    public class Walker
    {
        /// <summary>Direction faced, radians: the 3D model's turn about the vertical (0 = facing +y).</summary>
        public double heading;
        /// <summary>How fast they moved over the last step (tiles per second).</summary>
        public double speed;
        /// <summary>Height of their feet off the ground (tiles; above 0 mid-jump).</summary>
        public double lift;
        /// <summary>Upward speed mid-jump (tiles per second; negative coming down).</summary>
        public double rise;
        /// <summary>How high what they're stood on is (tiles): 0 on the ground, a roof's height up on one (a mission's doing).</summary>
        public double floor;
        /// <summary>How far sat down they are (0 stood, 1 sat on a seat whose top is their floor: a mission's doing).</summary>
        public double sit;
        public readonly string look;
        public double x;
        public double y;
        /// <summary>Size relative to an average townsperson.</summary>
        public readonly double scale;
        /// <summary>Not out now (an empty slot of the town's walkers): not drawn.</summary>
        public bool hidden;

        public Walker(string look, double x, double y, double scale = 1)
        {
            this.look = look;
            this.x = x;
            this.y = y;
            this.scale = scale;
        }

        /// <summary>Record a move of (dx, dy) tiles over dt seconds: face the way walked.</summary>
        public void Moved(double dx, double dy, double dt)
        {
            double d = Numbers.Hypot(dx, dy);
            if (d > 1e-6) heading = DetMath.Atan2(dx, dy);
            speed = dt > 0 ? d / dt : 0;
        }
    }

    public sealed class Player : Walker
    {
        const double PLAYER_SPEED = 3.4;
        public const double SPRINT = 1.8;
        /// <summary>Sprinting once `sprint` is unlocked (Marathon Runner): faster still.</summary>
        public const double FAST_SPRINT = 2.4;
        const double EDGE = 0.2;
        public const double PLAYER_RADIUS = 0.1;
        const double AUTO_SPEED = 1.8;
        const double ACCEL = 14;
        const double BRAKE = 22;
        const double AIR_ACCEL = 4;
        public const double JUMP_SPEED = 1.5;
        public const double RUN_JUMP = 0.06;
        public const double GRAVITY = 5.5;
        const double FALL_GRAVITY = 8.5;
        const double RELEASE_GRAVITY = 14;
        const double JUMP_BUFFER = 0.15;

        SidewalkWalk auto;
        /// <summary>How much of a sprint you're asking for (0 none, 1 all of it): Shift, RT however far, or a click of the left stick.</summary>
        public double sprintLevel;
        public bool jumpHeld;
        /// <summary>How fast they walk and run, against a person's usual (a mission can slow you down).</summary>
        public double pace = 1;
        /// <summary>How much faster than running a sprint is (FAST_SPRINT once it's unlocked).</summary>
        public double sprint = SPRINT;
        /// <summary>Fences you can't walk through (a race course's ribbon), or null.</summary>
        public Barrier barrier;
        /// <summary>Riding a skateboard or a bike (Wheels.cs), or null on foot.</summary>
        public Wheels wheels;
        double vx, vy;
        double buffered;

        public Player(string look, double x, double y, double scale = 1) : base(look, x, y, scale) { }

        /// <summary>Jump if their feet are on the ground; in the air, jump again as soon as they land.</summary>
        public void Jump()
        {
            if (wheels != null && auto == null)
            {
                wheels.Jump(this);
                return;
            }
            if (lift > 0)
            {
                buffered = JUMP_BUFFER;
                return;
            }
            rise = JUMP_SPEED + RUN_JUMP * Numbers.Hypot(vx, vy);
            lift = 1e-6;
            jumpHeld = true;
        }

        public void Halt()
        {
            vx = 0;
            vy = 0;
            wheels?.Halt();
        }

        /// <summary>On a skateboard or a bike (`model`, one of Catalog.RIDES), or back on foot (null), stood still.</summary>
        public void Ride(string model)
        {
            vx = vy = 0;
            wheels = model != null ? new Wheels(model) : null;
            if (wheels == null) return;
        }

        public bool IsAuto => auto != null;

        public void StartAuto(SidewalkNetwork net, Rng rng)
        {
            if (net.paths.Count == 0) return;
            Halt();
            auto = SidewalkWalk.Join(net, rng, new Vec2(x, y));
            auto.Roam();
        }

        public List<Vec2> AutoRoute() => auto?.RoutePoints() ?? new List<Vec2>();

        public Vec2? AutoGoal() => auto?.GoalPoint();

        public Vec2? AutoHeading() => auto?.Heading();

        public Itinerary AutoItinerary() => auto?.Itinerary();

        public void StopAuto()
        {
            auto = null;
            Halt();
        }

        /// <summary>While auto-walking, a direction is a request: away turns you round, towards the road crosses it.</summary>
        public void Command(Vec2 d)
        {
            if (auto == null) return;
            var h = auto.Heading();
            var road = auto.TowardRoad();
            if (d.x * h.x + d.y * h.y < -0.5) auto.TurnAround();
            else if (d.x * road.x + d.y * road.y > 0.5) auto.CrossStreet();
        }

        /// <summary>
        /// Walk in a world direction (its length the share of a run: or stand still), only onto open tiles and clear of
        /// solids, sliding along them; or ride that way (Wheels). `ground`: the height under a point (the skate park's
        /// ramps), or null for flat: on foot you walk up and down its slopes but not up a step that's a wall, and step
        /// off a deck's edge into a fall.
        /// </summary>
        public void Update(Vec2? dir, double dt, TownModel model, byte[] open, Solids solids = null, Func<double, double, bool> paved = null, Wheels.Ground ground = null)
        {
            if (wheels != null && auto == null)
            {
                bool Move(double ax, double ay, double bx, double by)
                {
                    if (bx < EDGE || by < EDGE || bx > model.width - EDGE || by > model.height - EDGE) return false;
                    bool trapped = !CanStand(ax, ay, open, model, paved) || (solids != null && solids.Hits(ax, ay, PLAYER_RADIUS));
                    return trapped || CanStand(bx, by, open, model, paved) && (solids == null || !solids.Hits(bx, by, PLAYER_RADIUS)) && (barrier == null || !barrier.Blocks(ax, ay, bx, by, PLAYER_RADIUS));
                }
                wheels.Step(this, dir, dt, Move, ground);
                return;
            }
            double groundHere = ground != null ? ground(x, y).height : 0;
            buffered = Math.Max(0, buffered - dt);
            if (lift > 0)
            {
                double g = rise < 0 ? FALL_GRAVITY : jumpHeld ? GRAVITY : RELEASE_GRAVITY;
                rise -= g * dt;
                lift += rise * dt;
                if (lift <= 0)
                {
                    lift = 0;
                    rise = 0;
                    if (buffered > 0)
                    {
                        buffered = 0;
                        Jump();
                    }
                }
            }
            if (auto != null)
            {
                var next = auto.Advance(AUTO_SPEED * dt);
                Moved(next.x - x, next.y - y, dt);
                x = next.x;
                y = next.y;
                return;
            }
            // `dir`'s length is the share of a run asked for (Controls.WalkShare); a sprint takes any push up to a full one.
            double tx = 0, ty = 0;
            double push = dir != null ? Numbers.Hypot(dir.Value.x, dir.Value.y) : 0;
            if (push > 1e-9)
            {
                double level = Math.Max(0, Math.Min(1, sprintLevel));
                double k = PLAYER_SPEED * pace * (push + (sprint - push) * level) / push;
                tx = dir.Value.x * k;
                ty = dir.Value.y * k;
            }
            bool air = lift > 0;
            bool slowing = tx * vx + ty * vy < vx * vx + vy * vy;
            double rate = (air ? AIR_ACCEL : slowing ? BRAKE : ACCEL) * dt;
            double ex = tx - vx;
            double ey = ty - vy;
            double gap = Numbers.Hypot(ex, ey);
            if (gap <= rate)
            {
                vx = tx;
                vy = ty;
            }
            else
            {
                vx += (ex / gap) * rate;
                vy += (ey / gap) * rate;
            }
            double dx = 0, dy = 0;
            if (vx != 0 || vy != 0)
            {
                double ClampX(double v) => Math.Min(model.width - EDGE, Math.Max(EDGE, v));
                double ClampY(double v) => Math.Min(model.height - EDGE, Math.Max(EDGE, v));
                double sx = vx * dt;
                double sy = vy * dt;
                bool moved = false;
                // Somewhere you couldn't have walked to (put there: a space changed under you, a teleport):
                // every step's allowed until you're back on ground you can stand on, rather than none.
                bool trapped = !CanStand(x, y, open, model, paved) || (solids != null && solids.Hits(x, y, PLAYER_RADIUS));
                foreach (var (mx, my) in new[] { (sx, sy), (sx, 0.0), (0.0, sy) })
                {
                    if (mx == 0 && my == 0) continue;
                    double nx = ClampX(x + mx);
                    double ny = ClampY(y + my);
                    if (trapped || CanStand(nx, ny, open, model, paved) && (solids == null || !solids.Hits(nx, ny, PLAYER_RADIUS)) && (barrier == null || !barrier.Blocks(x, y, nx, ny, PLAYER_RADIUS))
                        && (ground == null || ground(nx, ny).height - (groundHere + lift) <= Wheels.STEP + Numbers.Hypot(mx, my)))
                    {
                        dx = nx - x;
                        dy = ny - y;
                        if (mx == 0) vx = 0;
                        if (my == 0) vy = 0;
                        moved = true;
                        break;
                    }
                }
                if (!moved) Halt();
                x += dx;
                y += dy;
            }
            Moved(dx, dy, dt);
            if (ground != null)
            {
                // Up and down the ramps underfoot; off a drop, falling (a jump's lift, from where you were).
                double under = ground(x, y).height;
                if (lift <= 0 && under < groundHere - Wheels.STEP)
                {
                    lift = groundHere - under;
                    rise = 0;
                }
                else if (lift > 0) lift = Math.Max(0, lift + groundHere - under);
                if (lift > 0 && lift < 1e-6) lift = 0;
                floor = under;
            }
        }

        /// <summary>
        /// True if the player could stand at (x, y): on open tiles (or, where `paved` says so,
        /// on what's drawn as sidewalk over the edge of a closed one, such as water) and
        /// clear of solids.
        /// </summary>
        public static bool Standable(double x, double y, byte[] open, TownModel model, Solids solids = null, Func<double, double, bool> paved = null) =>
            CanStand(x, y, open, model, paved) && (solids == null || !solids.Hits(x, y, PLAYER_RADIUS));

        static bool CanStand(double x, double y, byte[] open, TownModel model, Func<double, double, bool> paved)
        {
            double r = PLAYER_RADIUS;
            foreach (var (ox, oy) in new[] { (0.0, 0.0), (r, 0.0), (-r, 0.0), (0.0, r), (0.0, -r) })
            {
                int tx = (int)Math.Floor(x + ox);
                int ty = (int)Math.Floor(y + oy);
                if (tx < 0 || ty < 0 || tx >= model.width || ty >= model.height) return false;
                if (open[Grid.Index(tx, ty, model.width)] == 0 && (paved == null || !paved(x + ox, y + oy))) return false;
            }
            return true;
        }
    }

    /// <summary>
    /// A townsperson strolling the sidewalks (now and then crossing the road), or
    /// heading for them, or one of the town's people on their way somewhere (a
    /// puppet: the town's life walks them). Walk up to one and they stop and look
    /// at you; ask them along and they wave and follow you about (the view walks
    /// them, along the way you went) until you send them off, when they turn away
    /// and go back to their stroll or their day. Someone else's company (another
    /// player's, as the server or the room's host has them) is `held`: placed, not walked.
    /// </summary>
    public sealed class Pedestrian : Walker
    {
        /// <summary>How far behind you a follower keeps (tiles, along the way you walked).</summary>
        public const double FOLLOW_GAP = 0.7;
        const double FOLLOW_ACCEL = 8;
        const double WAVE_TIME = 1.4;

        SidewalkWalk walk;
        readonly Rng rng;
        double pause;
        readonly double pace;
        double going;
        /// <summary>Someone they've stopped to look at (set each step by the view), or null.</summary>
        public Vec2? lookAt;
        /// <summary>Following you about (the view walks them with Follow, not Update).</summary>
        public bool following;
        /// <summary>Seconds of waving still to go (the view raises their arm meanwhile).</summary>
        public double waving;
        /// <summary>Seconds left, after being sent off, before they'll stop for you again.</summary>
        public double aloof;
        /// <summary>
        /// In someone else's company (Company.cs: another player's, or any player's on the server): where they are
        /// is that player's to say, so they don't walk by themselves, and the town's life doesn't place them.
        /// </summary>
        public bool held;

        Pedestrian(string look, SidewalkWalk walk, Vec2 at, Rng rng, double scale) : base(look, at.x, at.y, scale)
        {
            this.walk = walk;
            this.rng = rng;
        }

        Pedestrian(string look, SidewalkWalk walk, Vec2 at, Rng rng, double scale, double pace) : this(look, walk, at, rng, scale)
        {
            this.pace = pace;
        }

        /// <summary>Walking pace (tiles a second): 2-3 mph, and now and then a jogger.</summary>
        public static double Pace(Rng rng) => rng.Chance(0.05) ? rng.Range(0.6, 0.8) : rng.Range(0.22, 0.34);

        public static Pedestrian Create(string look, SidewalkNetwork net, Rng rng, Vec2? from = null)
        {
            var walk = from != null ? SidewalkWalk.Join(net, rng, from.Value) : SidewalkWalk.Random(net, rng);
            var at = walk.Position();
            double scale = rng.Range(0.85, 1.05);
            double pace = Pace(rng);
            return new Pedestrian(look, walk, at, rng, scale, pace);
        }

        /// <summary>
        /// One of the town's walkers on their way somewhere (Traffic.walkers): where they are is the
        /// town's life's to say, not their own, so they don't walk by themselves. Hidden until out.
        /// </summary>
        public static Pedestrian Puppet(string look, double scale) =>
            new Pedestrian(look, null, new Vec2(0, 0), new Rng(look), scale, 0.28) { puppet = true, hidden = true };

        /// <summary>Moved by the town's life (Traffic), not by Update.</summary>
        public bool puppet;

        /// <summary>Carry on from where they are now (another client was walking them until now).</summary>
        public void Rejoin(SidewalkNetwork net)
        {
            if (net.paths.Count == 0 || puppet) return;
            walk = SidewalkWalk.Join(net, rng, new Vec2(x, y));
            pause = 0;
            going = speed;
        }

        /// <summary>Asked along: wave, then follow.</summary>
        public void Join()
        {
            following = true;
            waving = WAVE_TIME;
            going = 0;
        }

        /// <summary>Sent off: turn away from `from` and carry on strolling from here.</summary>
        public void Leave(Vec2 from, SidewalkNetwork net)
        {
            following = false;
            waving = 0;
            lookAt = null;
            heading = DetMath.Atan2(x - from.x, y - from.y);
            going = 0;
            speed = 0;
            aloof = 6;
            // One of the town's people: back to their day, which the town's life walks (Life/Interrupt.cs).
            if (puppet) return;
            if (net.paths.Count > 0) walk = SidewalkWalk.Join(net, rng, new Vec2(x, y));
            pause = 0.7;
        }

        /// <summary>
        /// One step behind you: walk to `target` (a point on the way you went, FOLLOW_GAP
        /// back), as fast as you're going if need be, and while standing look at `you`.
        /// </summary>
        public void Follow(Vec2 target, Vec2 you, double hurry, double dt)
        {
            if (waving > 0)
            {
                waving -= dt;
                heading = DetMath.Atan2(you.x - x, you.y - y);
                Moved(0, 0, dt);
                return;
            }
            double dx = target.x - x, dy = target.y - y;
            double d = Numbers.Hypot(dx, dy);
            // Up to your pace (and a little over, to catch up), easing off as they reach the spot.
            double want = d < 0.05 ? 0 : Math.Min(Math.Max(pace, hurry * 1.15), d * 4 + 0.3);
            going += Math.Max(-FOLLOW_ACCEL * dt, Math.Min(FOLLOW_ACCEL * dt, want - going));
            double step = Math.Min(d, Math.Max(0, going) * dt);
            if (step < 1e-5)
            {
                going = Math.Min(going, d / Math.Max(1e-6, dt));
                Moved(0, 0, dt);
                if (Numbers.Hypot(you.x - x, you.y - y) > 1e-3) heading += Orbit.ShortestTurn(heading, DetMath.Atan2(you.x - x, you.y - y)) * Math.Min(1, dt * 6);
                return;
            }
            Moved(dx / d * step, dy / d * step, dt);
            x += dx / d * step;
            y += dy / d * step;
        }

        /// <summary>Put them down at (x, y), standing still (when you get out of a car, or jump across the map).</summary>
        public void Place(double px, double py)
        {
            x = px;
            y = py;
            going = 0;
            speed = 0;
            lift = 0;
        }

        public void Update(double dt)
        {
            if (held) return;
            if (lookAt != null)
            {
                // Stopped to look at you.
                going = 0;
                Moved(0, 0, dt);
                heading += Orbit.ShortestTurn(heading, DetMath.Atan2(lookAt.Value.x - x, lookAt.Value.y - y)) * Math.Min(1, dt * 8);
                return;
            }
            if (puppet) return;
            if (pause > 0) pause -= dt;
            else if (!walk.IsCrossing)
            {
                if (rng.Chance(dt * 0.01)) pause = rng.Range(1, 4);
                else if (rng.Chance(dt * 0.02)) walk.CrossStreet();
            }
            double want = pause > 0 ? 0 : pace;
            going += Numbers.Sign(want - going) * Math.Min(Math.Abs(want - going), 3 * dt);
            if (going < 1e-3)
            {
                Moved(0, 0, dt);
                return;
            }
            var next = walk.Advance(going * dt);
            Moved(next.x - x, next.y - y, dt);
            x = next.x;
            y = next.y;
        }
    }

    /// <summary>An axis-aligned rectangle on the map.</summary>
    public struct Rect
    {
        public double x0, y0, x1, y1;

        public Rect(double x0, double y0, double x1, double y1)
        {
            this.x0 = x0;
            this.y0 = y0;
            this.x1 = x1;
            this.y1 = y1;
        }
    }

    /// <summary>Solid rectangles the player can't walk through (walls, furniture), bucketed by tile.</summary>
    public sealed class Solids
    {
        /// <summary>A solid that can stand open (a zoo pen's gate).</summary>
        public sealed class Door
        {
            public Rect rect;
            public bool open;
        }

        readonly Dictionary<int, List<Rect>> buckets = new Dictionary<int, List<Rect>>();
        readonly List<Door> doors = new List<Door>();
        readonly int width;

        public Solids(IEnumerable<Rect> rects, int width)
        {
            this.width = width;
            foreach (var r in rects) Add(r);
        }

        public void Add(Rect r)
        {
            for (int y = (int)Math.Floor(r.y0); y <= (int)Math.Floor(r.y1); y++)
            {
                for (int x = (int)Math.Floor(r.x0); x <= (int)Math.Floor(r.x1); x++)
                {
                    int k = y * width + x;
                    if (buckets.TryGetValue(k, out var list)) list.Add(r);
                    else buckets[k] = new List<Rect> { r };
                }
            }
        }

        /// <summary>A solid that's there until it's opened.</summary>
        public Door AddDoor(Rect r)
        {
            var d = new Door { rect = r };
            doors.Add(d);
            return d;
        }

        /// <summary>True if a circle of radius r at (x, y) overlaps any solid.</summary>
        public bool Hits(double x, double y, double r)
        {
            foreach (var d in doors)
            {
                if (d.open) continue;
                double dx = x - Math.Max(d.rect.x0, Math.Min(x, d.rect.x1));
                double dy = y - Math.Max(d.rect.y0, Math.Min(y, d.rect.y1));
                if (dx * dx + dy * dy < r * r) return true;
            }
            for (int ty = (int)Math.Floor(y - r); ty <= (int)Math.Floor(y + r); ty++)
            {
                for (int tx = (int)Math.Floor(x - r); tx <= (int)Math.Floor(x + r); tx++)
                {
                    if (!buckets.TryGetValue(ty * width + tx, out var list)) continue;
                    foreach (var b in list)
                    {
                        double dx = x - Math.Max(b.x0, Math.Min(x, b.x1));
                        double dy = y - Math.Max(b.y0, Math.Min(y, b.y1));
                        if (dx * dx + dy * dy < r * r) return true;
                    }
                }
            }
            return false;
        }
    }

    public static class Streets
    {
        /// <summary>Tiles you can stand on in "streets only" walking: roads, bridges, paths and the plaza.</summary>
        public static byte[] Mask(TileGrid tiles)
        {
            var o = new byte[tiles.width * tiles.height];
            for (int i = 0; i < o.Length; i++)
            {
                byte ov = tiles.overlay[i];
                bool street = ov == Overlay.ROAD_MAIN || ov == Overlay.ROAD_STREET || ov == Overlay.BRIDGE || ov == Overlay.PATH || ov == Overlay.PLAZA;
                o[i] = street && tiles.buildingId[i] < 0 ? (byte)1 : (byte)0;
            }
            return o;
        }
    }
}

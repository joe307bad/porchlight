// Riding your own wheels: a skateboard or a bike (Catalog.RIDES), a way of
// being on foot rather than a vehicle. You go where you can walk (pavements,
// paths, the park, the road), steer by pushing where you want to go as the
// screen shows it (as on foot), and hop off at a door. Faster than the fastest
// sprint, slower than a car:
//
//                         cruising   flat out (Shift / RT)
//   sprint (Marathon)                8.2
//   skateboard            7.0        9.0
//   bike                  8.0        10.5
//   car (Vehicle)         11         17.7 on boost
//
// A board's speed comes in pushes: a foot down, swept back along the ground,
// and up again (`push`, its phase, which Rendering/SkatePose.cs draws), each
// adding a little till it's up to speed, then it coasts. A bike's comes as you
// pedal (`crank`, its angle, turning with the wheels: PedalPose). Letting go
// rolls on and slows; pushing back the other way brakes.
//
// On a skate park's ramps (SkatePark.Surface) the ground's height is under
// you: going up a slope slows you and down one speeds you up, so a quarter
// pipe sends you up and brings you back down backwards (fakie). Where the
// slope you're going up breaks (a kicker's lip, the top of a pipe or a
// tabletop) you leave the ground, with the speed you had going up; off a
// steep face (a pipe's lip) straight up, landing back where you left. Jumping on a board is
// an ollie with a kickflip (`flip`: the deck's turn, 0 to 1); a flip done by
// the time you land is a trick (`tricks`), as is a bike's hop. Pure.

using System;
using Porchlight.Core;

namespace Porchlight.Explore
{
    public enum WheelsKind { Board, Bike }

    public sealed class Wheels
    {
        public const double BOARD_CRUISE = 7.0, BOARD_FLAT_OUT = 9.0;
        public const double BIKE_CRUISE = 8.0, BIKE_FLAT_OUT = 10.5;
        /// <summary>A board's push: how long one takes (seconds, quicker pushing hard), when in it the foot's down (shares of it), and how hard it pushes meanwhile (tiles a second squared).</summary>
        public const double PUSH_TIME = 0.5, PUSH_TIME_HARD = 0.36, PUSH_DOWN = 0.25, PUSH_UP = 0.7, PUSH_ACCEL = 6.5, PUSH_ACCEL_HARD = 11;
        /// <summary>A bike's pedalling (tiles a second squared), and standing on the pedals.</summary>
        const double PEDAL_ACCEL = 3.2, PEDAL_ACCEL_HARD = 5.0;
        /// <summary>How far a bike goes for a turn of its pedals (tiles).</summary>
        public const double CRANK_TILES = 5.0;
        /// <summary>Rolling on: a steady drag and one growing with speed (a board from cruising to a stop in about four seconds, a bike six), and a board's extra on dirt.</summary>
        const double BOARD_ROLL = 1.1, BOARD_AIR = 0.15, BIKE_ROLL = 0.75, BIKE_AIR = 0.1, DIRT_DRAG = 2.2;
        /// <summary>Braking: a board's foot dragged, a bike's brakes.</summary>
        const double BOARD_BRAKE = 7, BIKE_BRAKE = 11;
        /// <summary>
        /// How tight it turns (radius, tiles): a board carves about a tile round at cruising speed, a bike a tile and
        /// a half; wider the faster. Slow (under SPOT_SPEED) it turns on the spot, a kick turn or a wheel walked round.
        /// </summary>
        const double BOARD_RADIUS = 0.3, BOARD_RADIUS_PER = 0.1, BIKE_RADIUS = 0.4, BIKE_RADIUS_PER = 0.14, SPOT_SPEED = 0.6, SPOT_TURN = 5, MAX_TURN = 7;
        /// <summary>Pushing this far round from the way you're going (radians) brakes, rather than turning you.</summary>
        const double BRAKE_ANGLE = 2.3;
        /// <summary>
        /// Slopes (tiles a second squared along them): stronger than a jump's fall, as the town's speeds are bigger than
        /// life, so it takes about six tiles a second to reach a quarter pipe's lip.
        /// </summary>
        public const double RAMP_G = 60;
        /// <summary>Leaving the ground off a ramp: the most it throws you up (tiles a second), and off a face this steep (rise over run) it's straight up.</summary>
        const double LAUNCH_MAX = 2.8, VERT_MAX = 2.2, VERT_SLOPE = 1.2;
        /// <summary>The slope you're going up dropping by this much in a step (rise over run) is a lip you leave the ground at.</summary>
        const double LIP = 0.25;
        /// <summary>Thrown up at least this fast (tiles a second), a board kickflips by itself.</summary>
        const double FREE_FLIP = 1.3;
        /// <summary>How long a kickflip's turn takes (seconds), and a bike hop's least time in the air to count as a trick.</summary>
        public const double FLIP_TIME = 0.42, HOP_TIME = 0.25;
        /// <summary>Gravity in the air: going up, and coming down (Player's).</summary>
        const double UP_G = Player.GRAVITY, DOWN_G = 8.5;
        /// <summary>Steering in the air (radians a second at most).</summary>
        const double AIR_TURN = 0.8;
        /// <summary>A step up that's a wall (tiles): you can't ride or walk up it.</summary>
        public const double STEP = 0.08;

        public readonly string model;
        public readonly WheelsKind kind;
        /// <summary>Forward speed along the ground (tiles a second).</summary>
        public double speed;
        /// <summary>How fast it's turning (radians a second), for leaning into it.</summary>
        public double turning;
        /// <summary>The ground's slope along the way you face (radians, up positive), for tipping the ride with it.</summary>
        public double pitch;
        /// <summary>A board's push: how far through one (0 to 1), or -1 coasting.</summary>
        public double push = -1;
        /// <summary>A bike's pedals: their angle (radians), and whether they're being pedalled (and stood on).</summary>
        public double crank;
        public bool pedalling, standing;
        /// <summary>A board's kickflip: how far round (0 to 1), or -1 none.</summary>
        public double flip = -1;
        /// <summary>Braking (a board's heel dragged).</summary>
        public bool braking;
        /// <summary>On the skate park's dirt.</summary>
        public bool dirt;
        /// <summary>Tricks landed (kickflips, hops): a mission waits on them.</summary>
        public int tricks;
        /// <summary>Seconds in the air, this time up.</summary>
        public double airTime;

        double feet;
        double groundRise;
        double lastSlope;
        double airSpeed;
        bool vert;
        double launchSpeed;

        public Wheels(string model)
        {
            this.model = model;
            kind = Catalog.IsBoard(model) ? WheelsKind.Board : WheelsKind.Bike;
        }

        public bool IsBoard => kind == WheelsKind.Board;
        public double Cruise => IsBoard ? BOARD_CRUISE : BIKE_CRUISE;
        public double FlatOut => IsBoard ? BOARD_FLAT_OUT : BIKE_FLAT_OUT;

        /// <summary>The tightest it turns at this speed (radians a second).</summary>
        public double TurnRate(double v)
        {
            v = Math.Abs(v);
            if (v < SPOT_SPEED) return SPOT_TURN;
            double r = IsBoard ? BOARD_RADIUS + BOARD_RADIUS_PER * v : BIKE_RADIUS + BIKE_RADIUS_PER * v;
            return Math.Min(MAX_TURN, v / r);
        }

        /// <summary>The ground under (x, y): its height, and whether it's dirt.</summary>
        public delegate (double height, bool dirt) Ground(double x, double y);

        /// <summary>Jump: an ollie (and a kickflip, on a board), or a bike's hop. Only from the ground.</summary>
        public void Jump(Player p)
        {
            if (p.lift > 0) return;
            p.rise = Player.JUMP_SPEED + Player.RUN_JUMP * speed + Math.Max(0, groundRise);
            p.lift = 1e-6;
            Launch(p, speed, false);
        }

        void Launch(Player p, double along, bool straightUp)
        {
            feet = p.floor + p.lift;
            airTime = 0;
            vert = straightUp;
            launchSpeed = along;
            airSpeed = straightUp ? 0 : along * Math.Cos(Math.Atan(lastSlope));
            if (IsBoard) flip = 0;
            push = -1;
        }

        /// <summary>
        /// One step. `dir`: where you're pushing to go (a world direction, its length the share of a run; null for
        /// none). `canMove(x, y, nx, ny)`: whether you may go from one point to the next (open ground, no wall). `ground`:
        /// the height under a point (the skate park's ramps), or null for flat.
        /// </summary>
        public void Step(Player p, Vec2? dir, double dt, Func<double, double, double, double, bool> canMove, Ground ground)
        {
            double push01 = dir != null ? Math.Min(1, Numbers.Hypot(dir.Value.x, dir.Value.y)) : 0;
            double want = push01 > 0.05 ? DetMath.Atan2(dir.Value.x, dir.Value.y) : p.heading;
            double level = Math.Max(0, Math.Min(1, p.sprintLevel));
            double top = (Cruise + (FlatOut - Cruise) * level) * p.pace * Math.Min(1, push01 / 0.9);
            (double h, bool d) G(double x, double y) => ground != null ? ground(x, y) : (0, false);

            if (p.lift > 0)
            {
                Air(p, want, push01, dt, canMove, G);
                return;
            }

            var here = G(p.x, p.y);
            dirt = here.d;
            // The slope ahead, the way you face.
            double fx = DetMath.Sin(p.heading), fy = DetMath.Cos(p.heading);
            double slope = (G(p.x + fx * 0.05, p.y + fy * 0.05).h - G(p.x - fx * 0.05, p.y - fy * 0.05).h) / 0.1;
            double cosA = 1 / Math.Sqrt(1 + slope * slope), sinA = slope * cosA;
            pitch = Math.Atan(slope);
            bool flat = Math.Abs(slope) < 0.05;

            // Steering, or braking when pushed well round from the way you're going (only on the flat).
            double off = Orbit.ShortestTurn(p.heading, want);
            braking = push01 > 0.3 && Math.Abs(off) > BRAKE_ANGLE && speed > 0.3 && flat;
            double turned = 0;
            if (push01 > 0.05 && !braking)
            {
                double most = TurnRate(speed) * dt * (flat ? 1 : 0.5);
                turned = Math.Max(-most, Math.Min(most, off));
                p.heading += turned;
            }
            turning = turned / Math.Max(1e-6, dt);

            // Going: pushes (a board) or pedalling (a bike), up to `top`; a push only goes on while you want to go about the way you face.
            bool forward = push01 > 0.05 && Math.Abs(off) < 1.6 && !braking;
            pedalling = standing = false;
            if (IsBoard)
            {
                if (push < 0 && forward && speed < top - (speed < top * 0.6 ? 0.15 : 0.9) && flat) push = 0;
                if (push >= 0)
                {
                    push += dt / (level > 0.5 ? PUSH_TIME_HARD : PUSH_TIME);
                    if (push > PUSH_DOWN && push < PUSH_UP && speed < top + 0.3) speed += (level > 0.5 ? PUSH_ACCEL_HARD : PUSH_ACCEL) * dt;
                    if (push >= 1) push = -1;
                }
            }
            else if (forward && speed < top)
            {
                pedalling = true;
                standing = level > 0.5;
                speed = Math.Min(top, speed + (standing ? PEDAL_ACCEL_HARD : PEDAL_ACCEL) * dt);
            }
            // Rolling on, and braking.
            double drag = (IsBoard ? BOARD_ROLL + BOARD_AIR * speed : BIKE_ROLL + BIKE_AIR * speed) + (IsBoard && dirt ? DIRT_DRAG : 0);
            if (braking) drag += IsBoard ? BOARD_BRAKE : BIKE_BRAKE;
            speed = Math.Max(0, speed - drag * dt * (pedalling || push >= 0 ? 0.3 : 1));
            // Up a slope slows you, down one speeds you up; slowed to nothing going up, you roll back down (fakie).
            speed -= RAMP_G * sinA * dt;
            if (speed < 0)
            {
                speed = -speed;
                p.heading += Math.PI;
                groundRise = 0;
                fx = -fx;
                fy = -fy;
                slope = -slope;
                cosA = 1 / Math.Sqrt(1 + slope * slope);
            }
            if (pedalling || speed > 0.05 && !IsBoard) crank += pedalling ? speed * dt / CRANK_TILES * 2 * Math.PI : 0;

            // The step: along the ground, so up a steep face it's mostly up.
            double step = speed * cosA * dt;
            double nx = p.x + fx * step, ny = p.y + fy * step;
            double feetNow = here.h;
            // Up a step that's a wall you can't go; up a ramp as steep as it's been rising under you, you can.
            bool Can(double ax, double ay) => canMove(p.x, p.y, ax, ay) && G(ax, ay).h - feetNow <= STEP + Math.Max(0, lastSlope) * step * 1.5;
            if (step > 0 && !Can(nx, ny))
            {
                // Glance off along a wall, or stop against it.
                if (Can(nx, p.y)) ny = p.y;
                else if (Can(p.x, ny)) nx = p.x;
                else
                {
                    nx = p.x;
                    ny = p.y;
                }
                speed *= nx == p.x && ny == p.y ? 0 : 0.6;
            }
            double moved = Numbers.Hypot(nx - p.x, ny - p.y);
            p.x = nx;
            p.y = ny;
            p.speed = moved / Math.Max(1e-6, dt);

            // Where the slope you're going up breaks (a lip, a ramp's end, a crest), you leave the ground, going up
            // as fast as you were.
            double hNew = G(p.x, p.y).h;
            double newSlope = moved > 1e-4 ? (hNew - feetNow) / moved : lastSlope;
            if (groundRise > 0.4 && newSlope < lastSlope - LIP)
            {
                bool straightUp = lastSlope > VERT_SLOPE;
                p.floor = hNew;
                p.lift = Math.Max(1e-6, feetNow + groundRise * dt - hNew);
                p.rise = straightUp ? Math.Min(VERT_MAX, speed * Math.Sin(Math.Atan(lastSlope))) : Math.Min(LAUNCH_MAX, groundRise);
                Launch(p, speed, straightUp);
                if (!IsBoard || p.rise < FREE_FLIP) flip = -1;
                groundRise = 0;
                return;
            }
            // Down a drop (off a deck's back, a step down): falling.
            if (hNew < feetNow - STEP && groundRise <= 0.4)
            {
                p.floor = hNew;
                p.lift = feetNow - hNew;
                p.rise = 0;
                Launch(p, speed, false);
                flip = -1;
                groundRise = 0;
                return;
            }
            groundRise = (hNew - feetNow) / Math.Max(1e-6, dt);
            lastSlope = newSlope;
            p.floor = hNew;
            p.lift = 0;
            p.rise = 0;
        }

        void Air(Player p, double want, double push01, double dt, Func<double, double, double, double, bool> canMove, Func<double, double, (double h, bool d)> G)
        {
            airTime += dt;
            if (flip >= 0 && flip < 1) flip = Math.Min(1, flip + dt / FLIP_TIME);
            feet += p.rise * dt;
            p.rise -= (p.rise > 0 ? UP_G : DOWN_G) * dt;
            if (push01 > 0.05 && !vert)
            {
                double most = AIR_TURN * dt;
                p.heading += Math.Max(-most, Math.Min(most, Orbit.ShortestTurn(p.heading, want)));
            }
            double fx = DetMath.Sin(p.heading), fy = DetMath.Cos(p.heading);
            double nx = p.x + fx * airSpeed * dt, ny = p.y + fy * airSpeed * dt;
            // A wall, or ground higher than your feet ahead: you stop going forward.
            if (airSpeed > 0 && (!canMove(p.x, p.y, nx, ny) || G(nx, ny).h > feet + 0.02))
            {
                nx = p.x;
                ny = p.y;
                airSpeed = 0;
            }
            p.speed = Numbers.Hypot(nx - p.x, ny - p.y) / Math.Max(1e-6, dt);
            p.x = nx;
            p.y = ny;
            double g = G(p.x, p.y).h;
            p.floor = g;
            p.lift = feet - g;
            if (p.lift > 0) return;
            // Down: back down a pipe the way you came (fakie), or on the way you were going.
            p.lift = 0;
            p.rise = 0;
            p.floor = g;
            if (vert)
            {
                p.heading += Math.PI;
                speed = launchSpeed;
                vert = false;
            }
            else speed = Math.Max(airSpeed, Math.Min(speed, airSpeed + 0.5));
            if (IsBoard ? flip >= 1 : airTime >= HOP_TIME) tricks++;
            flip = -1;
            groundRise = 0;
            lastSlope = 0;
        }

        /// <summary>Stopped dead (got off, or put somewhere).</summary>
        public void Halt()
        {
            speed = 0;
            push = -1;
            flip = -1;
            braking = pedalling = standing = false;
            turning = 0;
            groundRise = 0;
        }
    }
}

// The explore camera's geometry. The camera looks down on the player from one
// of 12 fixed headings around them, 30° apart; tilt stops; screen to world
// directions; the sight-line box test; and Follow, which tracks a moving
// target without lag but eases over jumps. Pure.
// World space: x right, y down the map; yaw is measured from +y toward +x.

using System;
using Porchlight.Core;

namespace Porchlight.Explore
{
    public struct Offset3
    {
        public double x, up, y;
    }

    /// <summary>A box standing on the ground: x0..x1, y0..y1 on the map, rising to `top`.</summary>
    public struct Box
    {
        public double x0, y0, x1, y1, top;
    }

    public static class Orbit
    {
        public const int CAMERA_STOPS = 12;
        static readonly double STEP = (Math.PI * 2) / CAMERA_STOPS;
        static readonly double OFFSET = Math.PI / 12;
        public static readonly double PITCH = Math.PI / 6;
        public const int DEFAULT_STOP = 1;

        public static readonly double[] ISO_TILTS = { 10, 20, 30, 45, 60, 80 };
        public static readonly double[] CHASE_TILTS = { 2, 10, 17, 28, 40, 55, 70 };
        public const int DEFAULT_ISO_TILT = 2;
        public const int DEFAULT_CHASE_TILT = 2;

        public static double TiltPitch(double[] tilts, int k) => (tilts[ClampTilt(tilts, k)] * Math.PI) / 180;

        public static int ClampTilt(double[] tilts, int k) => Math.Min(tilts.Length - 1, Math.Max(0, k));

        public static double StopYaw(int k) => OFFSET + Mod(k, CAMERA_STOPS) * STEP;

        public static int NearestStop(double yaw) => (int)Mod(Numbers.Round((yaw - OFFSET) / STEP), CAMERA_STOPS);

        /// <summary>The signed turn (radians, in -π..π) that takes `from` to `to` the short way round.</summary>
        public static double ShortestTurn(double from, double to)
        {
            double d = Mod(to - from, Math.PI * 2);
            return d > Math.PI ? d - Math.PI * 2 : d;
        }

        public static Offset3 CameraOffset(double yaw, double pitch) =>
            new Offset3 { x = Math.Sin(yaw) * Math.Cos(pitch), up = Math.Sin(pitch), y = Math.Cos(yaw) * Math.Cos(pitch) };

        public static void ScreenAxes(double yaw, out Vec2 right, out Vec2 up)
        {
            right = new Vec2(Math.Cos(yaw), -Math.Sin(yaw));
            up = new Vec2(-Math.Sin(yaw), -Math.Cos(yaw));
        }

        /// <summary>A screen-space direction (right, down) as a unit world direction on the ground, or null.</summary>
        public static Vec2? ScreenToWorld(Vec2 input, double yaw)
        {
            double len = Numbers.Hypot(input.x, input.y);
            if (len < 1e-9) return null;
            ScreenAxes(yaw, out var right, out var up);
            double ix = input.x / len, iy = input.y / len;
            return new Vec2(right.x * ix - up.x * iy, right.y * ix - up.y * iy);
        }

        public static int StopLookingAlong(Vec2 dir) => NearestStop(DetMath.Atan2(-dir.x, -dir.y));

        public static int StopBehind(int current, Vec2 dir, double margin = Math.PI / 36)
        {
            if (Numbers.Hypot(dir.x, dir.y) < 1e-6) return current;
            double ideal = DetMath.Atan2(-dir.x, -dir.y);
            double off = Math.Abs(ShortestTurn(StopYaw(current), ideal));
            return off > STEP / 2 + margin ? NearestStop(ideal) : current;
        }

        /// <summary>How far along the line from a point toward the camera it first enters the box, or Infinity.</summary>
        public static double RayBoxDistance(Vec2 p, double h, Offset3 o, Box b)
        {
            double near = 0, far = double.PositiveInfinity;
            bool Slab(double origin, double d, double lo, double hi)
            {
                if (Math.Abs(d) < 1e-12) return origin >= lo && origin <= hi;
                double t0 = (lo - origin) / d;
                double t1 = (hi - origin) / d;
                if (t0 > t1) (t0, t1) = (t1, t0);
                near = Math.Max(near, t0);
                far = Math.Min(far, t1);
                return near <= far;
            }
            return Slab(p.x, o.x, b.x0, b.x1) && Slab(p.y, o.y, b.y0, b.y1) && Slab(h, o.up, 0, b.top) ? near : double.PositiveInfinity;
        }

        public static bool RayHitsBox(Vec2 p, double h, Offset3 o, Box b) => RayBoxDistance(p, h, o, b) < double.PositiveInfinity;

        public static double ChaseYaw(double heading) => heading + Math.PI;

        public static double EaseBy(double rate, double dt) => 1 - Math.Exp(-rate * dt);

        /// <summary>On foot at this speed (tiles a second) or more you're running: the close camera keeps behind you.</summary>
        public const double RUN_FOLLOW_FROM = 2.0;
        /// <summary>Running, it comes round behind you this fast (per second); walking, at `FOOT_FOLLOW`, and only as you walk away from it.</summary>
        public const double RUN_FOLLOW = 1.6, FOOT_FOLLOW = 2;
        /// <summary>Running at the camera (further round than this from straight away from it) it stays put, so you can run back at it.</summary>
        static readonly double RUN_TOWARDS = Math.Cos(Math.PI * 2 / 3);

        /// <summary>
        /// How fast (per second) the close camera eases round behind someone on foot, `off` the turn from the camera to
        /// behind them (ShortestTurn(cameraYaw, ChaseYaw(heading))). Running, it keeps behind you whichever way you go
        /// but straight back at it, so the side arrows turn you (the push is the camera's frame, which comes round with
        /// you): no Q / E needed. Walking, only as you walk away from it, so a slow sideways push strafes. Auto-walking,
        /// wherever the walk goes.
        /// </summary>
        public static double FootFollow(double off, double speed, bool auto)
        {
            if (auto) return FOOT_FOLLOW * Math.Min(1, speed);
            double c = Math.Cos(off);
            if (speed >= RUN_FOLLOW_FROM) return c < RUN_TOWARDS ? 0 : RUN_FOLLOW;
            return FOOT_FOLLOW * Math.Max(0, c) * Math.Min(1, speed);
        }

        static double Mod(double a, double n) => ((a % n) + n) % n;
    }

    /// <summary>
    /// A camera point that follows a moving target with no lag while it moves
    /// smoothly, and eases over a jump instead of cutting.
    /// </summary>
    public sealed class Follow
    {
        /// <summary>Faster than this (tiles a second) is a jump: three times the train's cruise.</summary>
        public const double MAX_SPEED = 120;

        public double ax, ay, az;
        double lx, ly, lz;
        double gx, gy, gz;
        bool started;
        readonly double rate;
        readonly double maxSpeed;

        /// <summary>
        /// Anything faster than `maxSpeed` (tiles a second) in a frame is taken for a jump and eased over.
        /// It sits well above the fastest thing that carries you (a boosted car, 17.7; a train, Timetable.CRUISE 40):
        /// a threshold near a top speed had frames flicking between "jumped" and "moving" as their length wobbled,
        /// and the camera lurched back and forth. At the train's 40 that shook the whole carriage about you.
        /// </summary>
        public Follow(double rate, double maxSpeed = MAX_SPEED)
        {
            this.rate = rate;
            this.maxSpeed = maxSpeed;
        }

        /// <summary>Everything it follows moved by this much at once (the world's origin moved): move with it, no easing.</summary>
        public void Shift(double dx, double dy, double dz)
        {
            lx += dx;
            ly += dy;
            lz += dz;
            ax += dx;
            ay += dy;
            az += dz;
        }

        public void Update(double tx, double ty, double tz, double dt, bool snap = false)
        {
            if (snap || !started)
            {
                gx = gy = gz = 0;
                started = true;
            }
            else
            {
                double dx = tx - lx, dy = ty - ly, dz = tz - lz;
                if (Numbers.Hypot(dx, dy, dz) > maxSpeed * Math.Max(dt, 1.0 / 240) + 0.02)
                {
                    gx -= dx;
                    gy -= dy;
                    gz -= dz;
                }
                double k = Math.Exp(-rate * dt);
                gx *= k;
                gy *= k;
                gz *= k;
            }
            lx = tx;
            ly = ty;
            lz = tz;
            ax = tx + gx;
            ay = ty + gy;
            az = tz + gz;
        }
    }
}

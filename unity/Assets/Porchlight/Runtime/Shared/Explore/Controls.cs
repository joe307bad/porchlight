// What the keys and the controller ask for, the same way on foot and at the
// wheel, for people who've never held a pad as much as for those who have.
// On foot: push where you want to go as the screen shows it (in either camera);
// a little push walks, most of the way runs, and Shift, RT or a click of the
// left stick sprints. At the wheel: steer left and right, forward and back
// are gas and brake (W / S, RT / LT, or the stick pushed up and pulled back),
// and Shift or A held boosts. Pure.

using System;
using Porchlight.Core;

namespace Porchlight.Explore
{
    public static class Controls
    {
        /// <summary>Pushed up to this far the stick walks (up to WALK_SHARE of a run); from RUN_STICK on it runs, eased between.</summary>
        public const double WALK_STICK = 0.6, RUN_STICK = 0.9;
        /// <summary>A walk's share of a run's speed (about 1.5 tiles a second: what the walking stride is drawn for).</summary>
        public const double WALK_SHARE = 0.45;
        /// <summary>The stick as gas or brake: all of it from this far up or back (about 30° off straight across), so steering with a little forward in it doesn't hold the car back.</summary>
        public const double STICK_THROTTLE_FULL = 0.5;

        /// <summary>How fast to go on foot for a push this long (0..1, a key's 1): 0 to WALK_SHARE walking, up to 1 running.</summary>
        public static double WalkShare(double push)
        {
            push = Math.Max(0, Math.Min(1, push));
            if (push <= WALK_STICK) return WALK_SHARE * push / WALK_STICK;
            double t = Math.Min(1, (push - WALK_STICK) / (RUN_STICK - WALK_STICK));
            return WALK_SHARE + (1 - WALK_SHARE) * t * t * (3 - 2 * t);
        }

        /// <summary>
        /// Gas (+) or brake and reverse (-), -1..1: W / S (`keysY`, screen down positive), the triggers, and,
        /// while neither trigger is touched, the stick pushed up or pulled back (`stick`, y down).
        /// </summary>
        public static double Throttle(double keysY, Vec2 stick, double rt, double lt)
        {
            double t = -Numbers.Sign(keysY) + rt - lt;
            if (rt == 0 && lt == 0) t += Clamp1(-stick.y / STICK_THROTTLE_FULL);
            return Clamp1(t);
        }

        /// <summary>Steering, -1 (left) to 1: A / D (`keysX`) and the stick across.</summary>
        public static double Steer(double keysX, double stickX) => Clamp1(keysX + stickX);

        static double Clamp1(double v) => Math.Max(-1, Math.Min(1, v));
    }
}

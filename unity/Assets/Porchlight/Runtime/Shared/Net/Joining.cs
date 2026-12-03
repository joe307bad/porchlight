// How the game goes from room to room, where joins can cross: Game/Net/Multiplayer.cs
// does what this says, and Checks' `joining` holds it to the rules. Pure.
//
// Moving on (driving over into the next room, joining someone, a train passing
// a line) before the last join has landed leaves that one on its way, and the
// server may take the two in either order. Each join says when it was set out
// on (JoinStamps), so the server can tell the one given up on from the one
// wanted (CityRoom's staleJoin): an older one landing late is turned down
// (Protocol.STALE_JOIN) rather than signing the newer session out, which the
// game took for someone else playing the character and went back to the front
// door (beta #3's desktop game, two joins in the same millisecond).

using System;

namespace Porchlight.Net
{
    public static class Joining
    {
        /// <summary>What to do about a join that didn't work.</summary>
        public enum Next
        {
            /// <summary>Nothing: the game has moved on from it since.</summary>
            Ignore,
            /// <summary>Stop: someone else is playing this character (back to choosing).</summary>
            InUse,
            /// <summary>Straight away, once (the room can fill up between matchmaking and joining).</summary>
            AgainNow,
            /// <summary>After a while (the usual backoff).</summary>
            AgainLater,
        }

        /// <summary>
        /// A join that didn't work: whether it's still the one wanted (`current`), whether it's the first go at it, and
        /// what the server said. Never tried again once given up on: a second go at a room left behind is one more
        /// join on its way, to land after the newer one.
        /// </summary>
        public static Next Failed(bool current, bool firstTry, string error)
        {
            if (!current) return Next.Ignore;
            if (error == Protocol.IN_USE) return Next.InUse;
            // Still the one wanted, yet the server has a newer one from this tab: the clock went back since a join
            // before a reload. That session lets go within its reconnection window; asked again then, stamped later.
            if (error == Protocol.STALE_JOIN) return Next.AgainLater;
            return firstTry ? Next.AgainNow : Next.AgainLater;
        }
    }

    /// <summary>
    /// When each join was set out on (`joinAt`, ms since 1970): the clock's time, but always after the last, so two in
    /// the same millisecond still go in order. Across a reload (a new page, a new one of these) the clock alone keeps
    /// them in order.
    /// </summary>
    public sealed class JoinStamps
    {
        double last = double.NegativeInfinity;

        public double Next(double unixMs)
        {
            double t = Math.Max(Math.Floor(unixMs), last + 1);
            last = t;
            return t;
        }
    }
}

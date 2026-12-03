// What the game client and the city room say to each other: a copy of
// server/src/multiplayer/protocol.ts. Change
// them together. Units are the town's: 1 unit = 1 tile; the ground is x (east)
// and z (south: the map's y); y is height off the ground.

using System;

namespace Porchlight.Net
{
    public static class Protocol
    {
        public const string CITY_ROOM = "city";

        public const string MSG_MOVE = "move";
        public const string MSG_TELEPORT = "teleport";
        public const string MSG_LOOK = "look";
        public const string MSG_NIGHT = "night";
        public const string MSG_TAKE = "take";
        public const string MSG_CAR = "car";
        /// <summary>The host's traffic and townsfolk; the room passes it on to everyone else.</summary>
        public const string MSG_WORLD = "world";
        /// <summary>{ d }: where the server runs the town, what changed since its last (WorldSync.ReceiveDelta).</summary>
        public const string MSG_WORLD_DELTA = "world_delta";
        /// <summary>{}: a delta that didn't fit (the town wasn't ready for the whole): the whole again, please.</summary>
        public const string MSG_WORLD_WANT = "world_want";
        /// <summary>{ what }: something earned, kept with the account.</summary>
        public const string MSG_UNLOCK = "unlock";
        /// <summary>{ id }: a mission played to its end.</summary>
        public const string MSG_MISSION_DONE = "mission_done";
        /// <summary>{ c }: the townsfolk you've stopped or who follow you (Explore/Company.cs), every COMPANY_MS while any, once when none.</summary>
        public const string MSG_COMPANY = "company";
        /// <summary>{ to, kind }: ask another player for a hug or a high five ("hug", "five"); they're sent `asked`.</summary>
        public const string MSG_ASK = "ask";
        /// <summary>{ from, kind, yes }: yes or no to someone's ask.</summary>
        public const string MSG_ANSWER = "answer";
        /// <summary>{ kind, record }: a hug or high five with a townsperson in your company (no asking: they've stopped for you).</summary>
        public const string MSG_ACT = "act";
        /// <summary>{ x, z, yaw }: lay a picnic there and sit down at it (seat 0).</summary>
        public const string MSG_PICNIC = "picnic";
        /// <summary>{ picnic, seat }: sit down at someone's picnic.</summary>
        public const string MSG_SIT = "sit";
        /// <summary>{}: get up from a picnic (the last up packs it away).</summary>
        public const string MSG_STAND = "stand";
        /// <summary>{ from, name, kind }: another player asks you for a hug or a high five.</summary>
        public const string MSG_ASKED = "asked";
        /// <summary>{ by, name, kind, yes }: what came of your ask (no: turned down, walked off or timed out).</summary>
        public const string MSG_ANSWERED = "answered";
        /// <summary>An ask unanswered this long lapses (ms).</summary>
        public const double ASK_MS = 10000;

        public const string MSG_SPAWN = "spawn";
        public const string MSG_CORRECT = "correct";
        public const string MSG_DOTS = "dots";
        /// <summary>{ unlocks }: another of the account's characters earned something.</summary>
        public const string MSG_UNLOCKS = "unlocks";
        /// <summary>Manage's right-click, for this character: { town, x, y, how ("directions" or "transport"), label }.</summary>
        public const string MSG_GOTO = "goto";
        /// <summary>{ fps, slow, worstMs, memMb?, host? }: how the game ran over the last minute (server telemetry.ts).</summary>
        public const string MSG_PERF = "perf";
        /// <summary>{ t }: the room asks for a pong (every 10 s), to measure the round trip.</summary>
        public const string MSG_PING = "ping";
        /// <summary>{ t }: the ping's t, sent straight back.</summary>
        public const string MSG_PONG = "pong";

        public const int CLOSE_SIGNED_IN_ELSEWHERE = 4100;
        public const int CLOSE_KICKED = 4101;
        /// <summary>The town's streets were changed (the street editor's commit): its reason `rev=N`; the new key came in MSG_TOWN_REBUILDING.</summary>
        public const int CLOSE_TOWN_REBUILT = 4103;
        /// <summary>Joined, but its JOIN_ROOM never acked (a hidden web tab's loop doesn't run): the server sent it off. Nothing special: it joins again, like any lost connection.</summary>
        public const int CLOSE_JOIN_UNACKED = 4104;
        /// <summary>{ name, by, seconds, key }: an editor committed new streets; in `seconds` everyone's sent to `key`.</summary>
        public const string MSG_TOWN_REBUILDING = "town-rebuilding";
        /// <summary>{ text }: something that happened while they were away (their house moved when the streets changed), once.</summary>
        public const string MSG_NOTICE = "notice";

        /// <summary>A join refused because someone else is playing this character.</summary>
        public const string IN_USE = "That character is being played on another device.";
        /// <summary>A join turned down because this game has joined somewhere since (it's older than the session it would take over): Joining.</summary>
        public const string STALE_JOIN = "This game has joined somewhere newer.";

        public const int ANIM_IDLE = 0;
        public const int ANIM_WALK = 1;
        public const int ANIM_RUN = 2;
        public const int ANIM_JUMP = 3;
        public const int ANIM_DRIVE = 4;
        public const int ANIM_RIDE = 5;

        public const int CAR_SEATS = 4;

        /// <summary>How often clients send moves (ms): about 30 a second.</summary>
        public const int SEND_MS = 33;

        /// <summary>How often the host sends the town's traffic and townsfolk (ms): about 10 a second.</summary>
        public const int WORLD_MS = 100;

        /// <summary>How often a player with company says where it is (ms): about 10 a second, as the server's town ticks.</summary>
        public const int COMPANY_MS = 100;

        public static int QuantizeYaw(double yaw) => (int)Math.Floor((yaw / (2 * Math.PI)) * 65536 + 0.5) & 0xffff;

        public static double YawFromWire(double q) => (q / 65536) * 2 * Math.PI;
    }
}

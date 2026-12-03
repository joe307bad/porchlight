// Playing the town with other people (the server's CityRoom, through
// Colyseus). Everyone exploring the same town (seed and params) shares a
// room. This client plays one character: it tells the room where that
// character is about 30 times a second while it moves (and a little after it
// stops, and once a second at rest), each position stamped with when it was
// taken so others can play it back evenly; it hands the room's patches about
// everyone nearby to the view, and does what the room says (start where you
// left off, snap back after a bad move).
//
// The town is shared as well: the room names one client its host, which runs
// the traffic and townsfolk and sends them about ten times a second for the
// others to follow; night or day, the town's cars someone has taken and each
// player's parked car come with the room's state.
//
// Movement is predicted: your character moves the moment you press a key, and
// the server only ever corrects it. If the server can't be reached the town
// still works, on your own, and the client keeps trying to rejoin.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Porchlight.Core;
using Porchlight.Net;
using Porchlight.Rendering;
using UnityEngine;

namespace Porchlight.App
{
    /// <summary>What the game view does for the network (ExploreView).</summary>
    public interface INetHost
    {
        LocalState? GetLocalState();
        /// <summary>Joined: start where they left off in this town (or at its spawn point; at = {x, z, yaw} or null), looking like this.</summary>
        void ApplySpawn(double[] at, string look);
        /// <summary>
        /// The server says they're here: a minimap jump it accepted (`teleported`:
        /// on foot, there), or a correction (put back, in whatever car they're in).
        /// </summary>
        void PlacePlayer(double x, double z, bool teleported);
        void SyncRemotes(List<RemoteState> players, string me);
        void ClearRemotes();
        /// <summary>Everyone else in the room (names and rough positions), for the minimap and the player list.</summary>
        void SetOthers(List<OtherPlayer> others);
        /// <summary>A line about the connection (null clears it).</summary>
        void Notify(string text);
        /// <summary>Run the town's traffic and townsfolk here (alone, or the room's host), or follow the host's.</summary>
        void SetHost(bool host);
        /// <summary>The traffic and townsfolk to send, while running them.</summary>
        WorldState? World();
        void ApplyWorld(byte[] cars, byte[] people, List<string> looks);
        /// <summary>Where the server runs the town: what changed since its last (WorldSync.ReceiveDelta). False: it didn't fit; the whole town's wanted.</summary>
        bool ApplyWorldDelta(byte[] delta);
        /// <summary>The room's list of the town's cars someone has got into ("p3,t12").</summary>
        void SetTaken(string list);
        void SetTownNight(bool on);
        void SyncParked(List<RemoteParked> cars, string me);
        /// <summary>Your own car, if it's parked.</summary>
        ParkedState OwnCar();
        /// <summary>The townsfolk in your company now (Explore/Company.cs), in the room's terms.</summary>
        List<Porchlight.Explore.CompanyEntry> CompanyNow();
        /// <summary>The picnics laid out in the room (its tiles).</summary>
        void SyncPicnics(List<PicnicSpot> picnics);
        /// <summary>What the room has you doing with someone (Explore/Together.cs's Act, as written): '' for nothing, null offline.</summary>
        void SetOwnAct(string act);
        /// <summary>Another player (their session, their name) asks you for a hug or a high five ("hug", "five").</summary>
        void Asked(string from, string name, string kind);
        /// <summary>What came of your ask of them: yes, or no (turned down, gone or timed out).</summary>
        void Answered(string by, string name, string kind, bool yes);
    }

    public struct WorldState
    {
        public byte[] cars, people;
        public List<string> looks;
    }

    /// <summary>A parked car of your own: model + 1 (0: none, or you're driving it), where and which way (map heading).</summary>
    public struct ParkedState
    {
        public int model;
        public double x, z, yaw;
    }

    /// <summary>Someone else's parked car: model index, map position and heading.</summary>
    public struct RemoteParked
    {
        public string key;
        public int model;
        public double x, y, heading;
    }

    /// <summary>How this tab is doing online, for the sidebar.</summary>
    public struct NetStatus
    {
        public string state; // "joining" | "online" | "offline"
        public int here;
        public string why;

        public static NetStatus Joining => new NetStatus { state = "joining" };
        public static NetStatus Online(int here) => new NetStatus { state = "online", here = here };
        public static NetStatus Offline(string why) => new NetStatus { state = "offline", why = why };
    }

    public sealed class TownKey
    {
        /// <summary>Identifies the town: its seed and params.</summary>
        public string key;
        public double width, height;
    }

    public sealed class Multiplayer
    {
        /// <summary>After the last change, keep sending this long (ms), so others see exactly where they stopped.</summary>
        const double SETTLE_MS = 300;
        /// <summary>At rest, send this often anyway (ms).</summary>
        const double HEARTBEAT_MS = 1000;
        /// <summary>A correction this soon after asking to jump somewhere is the jump (ms).</summary>
        const double TELEPORT_ANSWER_MS = 5000;
        /// <summary>
        /// A frame this long (s) and we're no use as the room's host: a window in the background gets about
        /// one a second, and everyone following would see cars lurch on and get pulled back. Saying nothing,
        /// the server gives the town to someone else who's playing (HOST_SILENT_MS).
        /// </summary>
        const float TOO_SLOW_TO_HOST = 0.75f;
        /// <summary>Rejoin delays after losing the room (ms), longest last and then repeated.</summary>
        /// <summary>How often to tell the room how the game's running (ms).</summary>
        const double PERF_MS = 60000;
        static readonly double[] RETRY_MS = { 2000, 5000, 10000, 30000 };

        readonly ColyseusClient client;
        readonly INetPlatform platform;
        readonly Timers timers;
        Room room;
        /// <summary>The room it's in, if any (for the error reports: ErrorReporter).</summary>
        public string RoomId => room?.roomId;
        TownKey town;
        int seq;
        double epoch;
        bool spawned;
        /// <summary>The town this tab has placed its character in (rejoining it, they carry on from where they are).</summary>
        string placedIn;
        /// <summary>When we last asked to jump somewhere (ms), so its answer isn't taken for a correction.</summary>
        double teleportAt = double.NegativeInfinity;
        /// <summary>When the whole town was last asked for (a delta that didn't fit).</summary>
        double worldWantAt = double.NegativeInfinity;
        string lastSent = "";
        double changedAt, sentAt;
        object timer, worldTimer, perfTimer, companyTimer, retry;
        /// <summary>The company last said (Explore/Company.cs's string): said again while there's any, and once when there's none.</summary>
        string lastCompany = "";
        /// <summary>The room has us running its town.</summary>
        bool hosting;
        string lastCar = "";
        int retries;
        bool stopped;
        /// <summary>A join's in flight (matchmaking or connecting): Enter for the same town waits on it rather than join twice.</summary>
        bool joining;
        int generation;
        /// <summary>When each join set out (its `joinAt`): always later than the last.</summary>
        readonly JoinStamps stamps = new JoinStamps();
        readonly INetHost host;
        public readonly Character character;
        public Action<NetStatus> onStatus;
        NetStatus status = NetStatus.Joining;
        /// <summary>What the account has unlocked: the server's (once joined), and any earned here since.</summary>
        public readonly HashSet<string> unlocks = new HashSet<string>();
        /// <summary>Told when the server says what's unlocked (on joining).</summary>
        public Action onUnlocks;
        /// <summary>Another of the account's characters, playing right now, earned this.</summary>
        public Action<string> onUnlockedElsewhere;
        /// <summary>Manage's right-click, for this character: directions to a spot in a town (its key, its tiles), or taken there.</summary>
        public Action<GotoRequest> onGoto;
        /// <summary>Someone else on the account has this character (we lost our connection, or never had them). We've stopped.</summary>
        public Action onInUse;
        /// <summary>The town's streets were changed and the room closed: its new key (grow it, and join again).</summary>
        public Action<string> onTownRebuilt;
        /// <summary>The new key a `town-rebuilding` named, kept for the close that follows.</summary>
        string rebuiltKey;
        /// <summary>Missions finished before we'd joined: sent once we have.</summary>
        readonly List<string> missionsDone = new List<string>();

        public Multiplayer(INetHost host, Character character, string origin, INetPlatform platform, Timers timers)
        {
            this.host = host;
            this.character = character;
            this.platform = platform;
            this.timers = timers;
            client = new ColyseusClient(origin + "/mp", platform, timers);
        }

        /// <summary>The tab came back into view: say where we are now.</summary>
        public void Visible() => Send(true);

        /// <summary>Where we're driving in from next door (the new room's frame: x, height, z, yaw), for the next join; else null.</summary>
        double[] arriving;

        /// <summary>
        /// Play this town (leaving any other). `arrive`: driving (or flying) in from the room next door,
        /// here in the new room's terms ({x, height, z, yaw}): carry on from where you are, rather than
        /// start where the server last saved you.
        /// </summary>
        public void Enter(TownKey t, double[] arrive = null)
        {
            // Already in it, joining it or about to try again: one join at a time (beta #2's native games joined twice, 3-5 s apart).
            if (town != null && town.key == t.key && (room != null || retry != null || joining)) return;
            town = t;
            arriving = arrive;
            // Already placed: the spawn the room sends isn't where to go.
            if (arrive != null) placedIn = t.key;
            if (stopped) return;
            retries = 0;
            Join();
        }

        /// <summary>The room this tab is in (or joining): its town's key.</summary>
        public string RoomKey => town?.key;

        /// <summary>Leave the room for good (switching character, or closing).</summary>
        public void Close()
        {
            town = null;
            stopped = true;
            Disconnect();
        }

        /// <summary>The app's quitting: out of the room at once, as a leave (not a drop the server holds a seat for).</summary>
        public void Quit()
        {
            town = null;
            stopped = true;
            Disconnect(true);
        }

        public string Debug()
        {
            var players = new List<object>();
            if (room?.State?.Get("players") is SchemaMap map)
                foreach (var k in map.keys)
                    if (map.items[k] is SchemaObj p)
                        players.Add(new Dictionary<string, object> { ["key"] = k, ["me"] = k == room.sessionId, ["name"] = p.Str("name"), ["x"] = Math.Round(p.Num("x"), 1), ["z"] = Math.Round(p.Num("z"), 1), ["anim"] = p.Num("anim") });
            return Json.Serialize(new Dictionary<string, object>
            {
                ["character"] = character.name, ["town"] = town?.key, ["room"] = room?.roomId, ["session"] = room?.sessionId,
                ["spawned"] = spawned, ["stopped"] = stopped, ["status"] = status.state, ["sentTo"] = players,
            });
        }

        void SetStatus(NetStatus s)
        {
            status = s;
            onStatus?.Invoke(s);
        }

        /// <summary>A minimap jump: ask the server, which answers with where to go. False when offline (just go).</summary>
        public bool Teleport(double x, double z)
        {
            if (room == null || !spawned) return false;
            room.Send(Protocol.MSG_TELEPORT, new Dictionary<string, object> { ["x"] = x, ["z"] = z });
            teleportAt = platform.Now();
            return true;
        }

        /// <summary>A new look for the character (it's saved with them).</summary>
        public void LookChanged(string model) => room?.Send(Protocol.MSG_LOOK, new Dictionary<string, object> { ["model"] = model });

        /// <summary>Earned: kept with the account (sent now, or once joined, if we're not).</summary>
        public void Unlock(string what)
        {
            if (unlocks.Add(what) && spawned) SendUnlock(what);
        }

        void SendUnlock(string what) => room?.Send(Protocol.MSG_UNLOCK, new Dictionary<string, object> { ["what"] = what });

        /// <summary>A mission played to its end: kept with the account (sent now, or once joined, if we're not).</summary>
        public void MissionDone(string id)
        {
            if (spawned) SendMissionDone(id);
            else missionsDone.Add(id);
        }

        void SendMissionDone(string id) => room?.Send(Protocol.MSG_MISSION_DONE, new Dictionary<string, object> { ["id"] = id });

        void Disconnect(bool now = false)
        {
            generation++;
            joining = false;
            if (retry != null) timers.Cancel(retry);
            retry = null;
            StopTimers();
            var r = room;
            room = null;
            spawned = false;
            Offline();
            if (now) r?.LeaveNow();
            else r?.Leave();
        }

        void StopTimers()
        {
            if (timer != null) timers.Cancel(timer);
            timer = null;
            if (worldTimer != null) timers.Cancel(worldTimer);
            worldTimer = null;
            if (perfTimer != null) timers.Cancel(perfTimer);
            perfTimer = null;
            if (companyTimer != null) timers.Cancel(companyTimer);
            companyTimer = null;
        }

        /// <summary>Out of the room: nobody else, and the town runs here again.</summary>
        void Offline()
        {
            host.ClearRemotes();
            host.SetOthers(new List<OtherPlayer>());
            host.SetHost(true);
            host.SyncPicnics(new List<PicnicSpot>());
            host.SetOwnAct(null);
        }

        /// <summary>Night or day, for everyone in the town.</summary>
        public void SetNight(bool on) => room?.Send(Protocol.MSG_NIGHT, new Dictionary<string, object> { ["on"] = on });

        /// <summary>One of the town's cars is yours now ("p3", "t12"): off the street for everyone.</summary>
        public void Take(string car) => room?.Send(Protocol.MSG_TAKE, new Dictionary<string, object> { ["car"] = car });

        /// <summary>A hug, high five or picnic message (Protocol.MSG_ASK and on, in the room's terms); false if we're not in a room to send it.</summary>
        public bool Together(string type, Dictionary<string, object> message)
        {
            if (room == null || !spawned) return false;
            room.Send(type, message);
            return true;
        }

        public bool Online => room != null;

        /// <summary>In the room, and placed in the town.</summary>
        public bool Spawned => spawned;

        void Join()
        {
            Disconnect();
            var t = town;
            if (t == null) return;
            int gen = generation;
            var options = new Dictionary<string, object>
            {
                ["town"] = t.key, ["width"] = t.width, ["height"] = t.height, ["character"] = character.id, ["tab"] = Account.Tab, ["follows"] = 1, ["client"] = Telemetry.Client(),
                // When this join set out (Joining): one given up on that lands after it is turned down, not taken for the newer.
                ["joinAt"] = stamps.Next(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            };
            // Never a NaN (JSON can't carry one: the server turns the whole join down): start where it saved you.
            if (arriving != null && Array.TrueForAll(arriving, double.IsFinite))
                options["arrive"] = new Dictionary<string, object> { ["x"] = arriving[0], ["y"] = arriving[1], ["z"] = arriving[2], ["yaw"] = arriving[3] };
            SetStatus(NetStatus.Joining);
            joining = true;
            // The room can fill up between matchmaking and joining: try once more, if it's still the room wanted (a
            // second go at one left behind would be another join on its way, to land after the newer one).
            client.JoinOrCreate(Protocol.CITY_ROOM, options, (r, err) =>
            {
                if (r == null && Joining.Failed(gen == generation, true, err) == Joining.Next.AgainNow)
                    client.JoinOrCreate(Protocol.CITY_ROOM, options, (r2, err2) => Joined(gen, r2, err2));
                else Joined(gen, r, err);
            });
        }

        void Joined(int gen, Room r, string err)
        {
            if (gen == generation) joining = false;
            if (r == null)
            {
                var next = Joining.Failed(gen == generation, false, err);
                if (next == Joining.Next.Ignore) return;
                if (next == Joining.Next.InUse)
                {
                    stopped = true;
                    SetStatus(NetStatus.Offline("playing somewhere else"));
                    onInUse?.Invoke();
                    return;
                }
                UnityEngine.Debug.LogWarning("multiplayer: could not join: " + err);
                string why = string.IsNullOrEmpty(err) ? "the game server isn't answering" : err;
                host.Notify($"Playing alone: {why}. Trying again…");
                SetStatus(NetStatus.Offline(why));
                ScheduleRejoin();
                return;
            }
            if (gen != generation)
            {
                r.Leave();
                return;
            }
            room = r;
            // Rejoining later (a dropped connection) is from wherever we are then.
            arriving = null;
            seq = 0;
            epoch = 0;
            lastSent = "";
            lastCar = "";
            lastCompany = "";
            // Following the room's host until the room says otherwise.
            host.SetHost(false);
            retries = 0;
            host.Notify(null);
            SetStatus(NetStatus.Online(1));

            r.OnMessage(Protocol.MSG_SPAWN, m =>
            {
                double[] at = null;
                string look = null;
                if (m is Dictionary<string, object> d)
                {
                    if (d.TryGetValue("at", out var a) && a is Dictionary<string, object> ad)
                        at = new[] { MsgPack.Num(ad["x"]), MsgPack.Num(ad["z"]), MsgPack.Num(ad["yaw"]) };
                    if (d.TryGetValue("look", out var l)) look = l as string;
                    // What the server has, and (sent again) anything earned here it hasn't yet.
                    var kept = new HashSet<string>();
                    if (d.TryGetValue("unlocks", out var u) && u is List<object> list)
                        foreach (var what in list) if (what is string s) kept.Add(s);
                    foreach (var what in unlocks) if (!kept.Contains(what)) SendUnlock(what);
                    unlocks.UnionWith(kept);
                    onUnlocks?.Invoke();
                    foreach (var id in missionsDone) SendMissionDone(id);
                    missionsDone.Clear();
                }
                // Back in a town we were already playing (after a dropped connection, or
                // the server restarting): stay where we are, car and all, rather than
                // going back to where the server last saved us. The first move says where.
                if (placedIn != town?.key) host.ApplySpawn(at, look);
                placedIn = town?.key;
                spawned = true;
                Send(true);
            });
            // The room measures the round trip: its ping, straight back.
            r.OnMessage(Protocol.MSG_PING, m => r.Send(Protocol.MSG_PONG, m));
            r.OnMessage(Protocol.MSG_UNLOCKS, m =>
            {
                if (!(m is Dictionary<string, object> d) || !d.TryGetValue("unlocks", out var u) || !(u is List<object> list)) return;
                foreach (var what in list)
                    if (what is string s && unlocks.Add(s)) onUnlockedElsewhere?.Invoke(s);
            });
            r.OnMessage(Protocol.MSG_TOWN_REBUILDING, m =>
            {
                if (!(m is Dictionary<string, object> d)) return;
                rebuiltKey = d.TryGetValue("key", out var k) ? k as string : null;
                string by = d.TryGetValue("by", out var b) ? b as string : null;
                double seconds = d.TryGetValue("seconds", out var sec) ? MsgPack.Num(sec) : 10;
                host.Notify($"{(string.IsNullOrEmpty(by) ? "An editor" : by)} changed the streets here. The town rebuilds in {seconds:0} seconds, and you'll be brought back.");
            });
            r.OnMessage(Protocol.MSG_NOTICE, m =>
            {
                if (m is Dictionary<string, object> d && d.TryGetValue("text", out var t) && t is string text) host.Notify(text);
            });
            r.OnMessage(Protocol.MSG_GOTO, m =>
            {
                if (!(m is Dictionary<string, object> d) || !(d.TryGetValue("town", out var t) && t is string town) || !d.TryGetValue("x", out var x) || !d.TryGetValue("y", out var y)) return;
                string how = d.TryGetValue("how", out var h) ? h as string : null;
                if (how != "directions" && how != "transport") return;
                onGoto?.Invoke(new GotoRequest { town = town, x = MsgPack.Num(x), y = MsgPack.Num(y), transport = how == "transport", label = d.TryGetValue("label", out var l) ? l as string : null });
            });
            r.OnMessage(Protocol.MSG_ASKED, m =>
            {
                if (m is Dictionary<string, object> d && d.TryGetValue("from", out var f) && f is string from && d.TryGetValue("kind", out var k) && k is string kind)
                    host.Asked(from, d.TryGetValue("name", out var n) ? n as string ?? "" : "", kind);
            });
            r.OnMessage(Protocol.MSG_ANSWERED, m =>
            {
                if (m is Dictionary<string, object> d && d.TryGetValue("by", out var b) && b is string by && d.TryGetValue("kind", out var k) && k is string kind)
                    host.Answered(by, d.TryGetValue("name", out var n) ? n as string ?? "" : "", kind, d.TryGetValue("yes", out var y) && y is bool yes && yes);
            });
            r.OnMessage(Protocol.MSG_CORRECT, m =>
            {
                if (!(m is Dictionary<string, object> c)) return;
                epoch = MsgPack.Num(c["epoch"]);
                bool teleported = platform.Now() - teleportAt < TELEPORT_ANSWER_MS;
                if (teleported) teleportAt = double.NegativeInfinity;
                host.PlacePlayer(MsgPack.Num(c["x"]), MsgPack.Num(c["z"]), teleported);
                // Said at once (in the new epoch), but no faster than moves go: a correction answered by a
                // move the server corrects again (a ride it won't allow) mustn't become a flood it kicks for.
                Send(platform.Now() - sentAt >= Protocol.SEND_MS);
            });
            r.OnMessage(Protocol.MSG_DOTS, m =>
            {
                if (!(m is List<object> dots)) return;
                int here = Math.Max(1, dots.Count);
                if (status.state != "online" || status.here != here) SetStatus(NetStatus.Online(here));
                var list = new List<OtherPlayer>();
                foreach (var e in dots)
                    if (e is List<object> dot && dot.Count >= 3 && dot[0] is string key && key != r.sessionId)
                        list.Add(new OtherPlayer { key = key, name = dot.Count > 3 ? dot[3] as string ?? "" : "", id = dot.Count > 4 ? dot[4] as string : null, x = MsgPack.Num(dot[1]), y = MsgPack.Num(dot[2]) });
                host.SetOthers(list);
            });
            r.OnMessage(Protocol.MSG_WORLD, m =>
            {
                if (!(m is Dictionary<string, object> w)) return;
                var looks = new List<string>();
                if (w.TryGetValue("looks", out var l) && l is List<object> ll) foreach (var x in ll) if (x is string look) looks.Add(look);
                host.ApplyWorld(w.TryGetValue("cars", out var c) ? c as byte[] : null, w.TryGetValue("people", out var p) ? p as byte[] : null, looks);
            });
            r.OnMessage(Protocol.MSG_WORLD_DELTA, m =>
            {
                if (!(m is Dictionary<string, object> w && w.TryGetValue("d", out var d) && d is byte[] bytes) || host.ApplyWorldDelta(bytes)) return;
                // Not of the town this game has (it was still being built when the whole came): ask again, now and then.
                if (platform.Now() - worldWantAt < 1000) return;
                worldWantAt = platform.Now();
                r.Send(Protocol.MSG_WORLD_WANT, new Dictionary<string, object>());
            });
            r.onStateChange = state =>
            {
                var players = new List<RemoteState>();
                string ownAct = "";
                if (state.Get("players") is SchemaMap map)
                    foreach (var key in map.keys)
                    {
                        if (!(map.items[key] is SchemaObj p)) continue;
                        if (key != r.sessionId) players.Add(Pick(p, key));
                        else ownAct = p.Str("act") ?? "";
                    }
                host.SyncRemotes(players, r.sessionId);
                host.SetOwnAct(ownAct);
                var picnics = new List<PicnicSpot>();
                if (state.Get("picnics") is SchemaMap pm)
                    foreach (var key in pm.keys)
                        if (pm.items[key] is SchemaObj c)
                            picnics.Add(new PicnicSpot { key = key, x = c.Num("x"), y = c.Num("z"), heading = Protocol.YawFromWire(c.Num("yaw")), by = c.Str("by") ?? "" });
                host.SyncPicnics(picnics);
                hosting = state.Str("host") == r.sessionId;
                host.SetHost(hosting);
                host.SetTownNight(state.Bool("night"));
                host.SetTaken(state.Str("taken") ?? "");
                var parked = new List<RemoteParked>();
                if (state.Get("cars") is SchemaMap cars)
                    foreach (var key in cars.keys)
                        if (cars.items[key] is SchemaObj c && c.Num("model") > 0)
                            parked.Add(new RemoteParked { key = key, model = (int)c.Num("model") - 1, x = c.Num("x"), y = c.Num("z"), heading = Protocol.YawFromWire(c.Num("yaw")) });
                host.SyncParked(parked, r.sessionId);
            };
            r.onDrop = () => host.Notify("Connection lost. Reconnecting…");
            r.onReconnect = () =>
            {
                host.Notify(null);
                Send(true);
            };
            r.onLeave = code =>
            {
                if (room != r) return; // we left it ourselves
                room = null;
                spawned = false;
                StopTimers();
                Offline();
                if (code == Protocol.CLOSE_SIGNED_IN_ELSEWHERE)
                {
                    stopped = true;
                    SetStatus(NetStatus.Offline("playing somewhere else"));
                    onInUse?.Invoke();
                }
                else if (code == Protocol.CLOSE_TOWN_REBUILT && rebuiltKey != null && onTownRebuilt != null)
                {
                    stopped = true;
                    SetStatus(NetStatus.Offline("the town's being rebuilt"));
                    host.Notify("Rebuilding the town with its new streets…");
                    onTownRebuilt(rebuiltKey);
                }
                else if (code == Protocol.CLOSE_KICKED)
                {
                    stopped = true;
                    SetStatus(NetStatus.Offline("sent out by the server"));
                    host.Notify("The server sent you out of the town. Playing alone here.");
                }
                else
                {
                    host.Notify("Lost the game server. Playing alone, trying to rejoin…");
                    SetStatus(NetStatus.Offline("lost the server"));
                    ScheduleRejoin();
                }
            };
            timer = timers.Every(Protocol.SEND_MS, () => Send(false));
            worldTimer = timers.Every(Protocol.WORLD_MS, SendWorld);
            companyTimer = timers.Every(Protocol.COMPANY_MS, SendCompany);
            Telemetry.TakePerf(false); // from now
            perfTimer = timers.Every(PERF_MS, () =>
            {
                var perf = Telemetry.TakePerf(hosting);
                if (perf != null) room?.Send(Protocol.MSG_PERF, perf);
            });
        }

        /// <summary>The host's traffic and townsfolk, for everyone else.</summary>
        void SendWorld()
        {
            if (room == null || !spawned || Time.unscaledDeltaTime > TOO_SLOW_TO_HOST) return;
            var w = host.World();
            if (w == null) return;
            room.Send(Protocol.MSG_WORLD, new Dictionary<string, object>
            {
                ["cars"] = w.Value.cars, ["people"] = w.Value.people, ["looks"] = w.Value.looks.Cast<object>().ToList(),
            });
        }

        /// <summary>
        /// Who's in your company and where (Explore/Company.cs): ten times a second while there's anyone, so the server
        /// holds them there for everyone, and once more when there's nobody, so it lets them go.
        /// </summary>
        void SendCompany()
        {
            if (room == null || !spawned) return;
            string c = Porchlight.Explore.Company.Encode(host.CompanyNow());
            if (c.Length == 0 && lastCompany.Length == 0) return;
            lastCompany = c;
            room.Send(Protocol.MSG_COMPANY, new Dictionary<string, object> { ["c"] = c });
        }

        void ScheduleRejoin()
        {
            if (stopped || town == null || retry != null) return;
            double delay = RETRY_MS[Math.Min(retries++, RETRY_MS.Length - 1)];
            retry = timers.After(delay, () =>
            {
                retry = null;
                Join();
            });
        }

        static string F(double v, int places) => v.ToString("F" + places, CultureInfo.InvariantCulture);

        /// <summary>Walk / run / jump, for the anim byte (others' clients mostly work it out from the motion).</summary>
        static int AnimOf(LocalState s)
        {
            // Aboard a train you walk about (its tag's only for the room: Remotes puts you aboard by it).
            if (!string.IsNullOrEmpty(s.ride) && !s.ride.StartsWith("train:")) return Protocol.ANIM_RIDE;
            if (s.car != 0) return Protocol.ANIM_DRIVE;
            if (s.y > 0) return Protocol.ANIM_JUMP;
            if (s.speed > 2.5) return Protocol.ANIM_RUN;
            return s.speed > 0.05 ? Protocol.ANIM_WALK : Protocol.ANIM_IDLE;
        }

        /// <summary>
        /// Send where the character is: while it's changing, for a moment after it
        /// stops (so others see it come to rest exactly), once a second at rest, or
        /// when forced. Each is stamped with this clock's time.
        /// </summary>
        void Send(bool force)
        {
            var r = room;
            if (r == null || !spawned) return;
            var own = host.OwnCar();
            string car = own.model == 0 ? "" : $"{own.model},{F(own.x, 2)},{F(own.z, 2)},{F(own.yaw, 2)}";
            if (car != lastCar)
            {
                lastCar = car;
                r.Send(Protocol.MSG_CAR, new Dictionary<string, object> { ["model"] = own.model, ["x"] = own.x, ["z"] = own.z, ["yaw"] = own.yaw });
            }
            var ls = host.GetLocalState();
            if (ls == null) return;
            var s = ls.Value;
            double now = platform.Now();
            int anim = AnimOf(s);
            string key = $"{F(s.x, 3)},{F(s.y, 3)},{F(s.z, 3)},{F(s.yaw, 2)},{anim},{s.car},{s.ride}";
            if (key != lastSent)
            {
                lastSent = key;
                changedAt = now;
            }
            else if (!force && now - changedAt > SETTLE_MS && now - sentAt < HEARTBEAT_MS) return;
            sentAt = now;
            seq = (seq + 1) & 0xffff;
            // Stamped with when the position was worked out (the last frame), not
            // when this timer fired, up to a frame later. A stale frame (a hidden
            // tab, where nothing moves) is stamped now.
            double t = (double)(uint)(long)Numbers.Round(now - s.at < 100 ? s.at : now);
            r.Send(Protocol.MSG_MOVE, new Dictionary<string, object>
            {
                ["seq"] = seq, ["t"] = t, ["epoch"] = epoch, ["x"] = s.x, ["y"] = s.y, ["z"] = s.z,
                ["yaw"] = s.yaw, ["anim"] = anim, ["car"] = s.car, ["ride"] = s.ride ?? "",
            });
        }

        /// <summary>The synced fields, copied off the live schema object.</summary>
        static RemoteState Pick(SchemaObj p, string key) => new RemoteState
        {
            key = key,
            id = p.Str("id") ?? "",
            name = p.Str("name") ?? "",
            x = p.Num("x"),
            y = p.Num("y"),
            z = p.Num("z"),
            rotY = p.Num("rotY"),
            anim = (int)p.Num("anim"),
            car = (int)p.Num("car"),
            ride = p.Str("ride") ?? "",
            appearance = p.Str("appearance") ?? "",
            away = p.Bool("away"),
            t = p.Num("t"),
            company = p.Str("company") ?? "",
            act = p.Str("act") ?? "",
        };
    }

    /// <summary>Manage's right-click on its map (MSG_GOTO): a spot in a town, and whether to show the way or go straight there.</summary>
    public sealed class GotoRequest
    {
        /// <summary>The town's key, and the spot in its own tiles.</summary>
        public string town;
        public double x, y;
        /// <summary>Straight there (else: directions).</summary>
        public bool transport;
        /// <summary>What's there ("near Elm Street"), or null.</summary>
        public string label;
    }

}

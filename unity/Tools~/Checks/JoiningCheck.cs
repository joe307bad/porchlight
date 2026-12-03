// Going from room to room (Shared/Net/Joining.cs, and the Colyseus client's leave in
// Shared/Net/Colyseus.cs), against a stand-in server: no network. Beta #3's desktop game set
// out on two joins in the same millisecond, and the one it had given up on landed last and
// signed the newer session out; and a game leaving a room mid-reconnection told the server
// nothing it could read as a leave. The server's side is server/test/room.test.ts.
//
//   dotnet run --project "unity/Tools~/Checks" -- joining

using System;
using System.Collections.Generic;
using System.Text;
using Porchlight.Net;

static class JoiningCheck
{
    /// <summary>A socket that does only what it's told (and remembers how it was closed).</summary>
    sealed class FakeSocket : IWebSocket
    {
        public readonly List<byte[]> sent = new List<byte[]>();
        public int? closedWith;
        public Action OnOpen { get; set; }
        public Action<byte[]> OnMessage { get; set; }
        public Action<int, string> OnClose { get; set; }
        public void Connect(string url) { }
        public void Send(byte[] data) => sent.Add(data);
        public void Close(int code) => closedWith ??= code;
    }

    sealed class FakePlatform : INetPlatform
    {
        /// <summary>Not 0: the room takes a join at time 0 for none.</summary>
        public double now = 1000;
        public readonly List<FakeSocket> sockets = new List<FakeSocket>();
        public IWebSocket NewSocket()
        {
            var s = new FakeSocket();
            sockets.Add(s);
            return s;
        }
        public void Request(string method, string url, string json, Action<int, string> done) => done(0, "");
        public double Now() => now;
    }

    /// <summary>The room's JOIN_ROOM: its reconnection token and serializer, and no state.</summary>
    static byte[] JoinRoom(string token)
    {
        var o = new List<byte> { 10, (byte)token.Length };
        o.AddRange(Encoding.UTF8.GetBytes(token));
        o.Add((byte)"schema".Length);
        o.AddRange(Encoding.UTF8.GetBytes("schema"));
        return o.ToArray();
    }

    public static int Run()
    {
        var fails = new List<string>();
        void Expect(bool ok, string what, string detail = "")
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || detail == "" ? "" : ": " + detail)}");
            if (!ok) fails.Add(what);
        }

        // What comes of a join that didn't work.
        Expect(Joining.Failed(false, true, "HTTP 503") == Joining.Next.Ignore, "a room given up on isn't tried again, even on its first go");
        Expect(Joining.Failed(false, false, Protocol.IN_USE) == Joining.Next.Ignore, "a room given up on, turned down as in use: nothing (the newer one decides)");
        Expect(Joining.Failed(false, true, Protocol.STALE_JOIN) == Joining.Next.Ignore, "a room given up on, turned down as stale: nothing");
        Expect(Joining.Failed(true, true, "HTTP 503") == Joining.Next.AgainNow, "the room wanted: once more straight away");
        Expect(Joining.Failed(true, false, "HTTP 503") == Joining.Next.AgainLater, "the room wanted, the second go failed too: after a while");
        Expect(Joining.Failed(true, true, Protocol.IN_USE) == Joining.Next.InUse, "someone else has the character: stop, at once");
        Expect(Joining.Failed(true, true, Protocol.STALE_JOIN) == Joining.Next.AgainLater, "the room wanted, yet older than a session from this tab: after a while, not straight away");
        Expect(Joining.Failed(true, false, null) == Joining.Next.AgainLater, "no word at all: after a while");

        // Each join's stamp is after the last, the same millisecond or the clock gone back.
        {
            var stamps = new JoinStamps();
            double a = stamps.Next(1_700_000_000_000.4), b = stamps.Next(1_700_000_000_000.9), c = stamps.Next(1_699_999_999_000), d = stamps.Next(1_700_000_005_000);
            Expect(a == 1_700_000_000_000 && b == a + 1 && c == b + 1 && d == 1_700_000_005_000, "join stamps: whole ms, each after the last", $"{a} {b} {c} {d}");
            var reload = new JoinStamps();
            Expect(reload.Next(1_700_000_009_000) > d, "join stamps: a reload a little later stamps later still (by the clock)");
        }

        // Leaving: over an open socket, LEAVE_ROOM (the server closes it as consented).
        {
            var platform = new FakePlatform();
            var timers = new Timers(() => platform.now);
            var room = new Room("city", platform, timers) { roomId = "r1", sessionId = "s1" };
            bool joined = false;
            room.onJoin = () => joined = true;
            room.Connect("ws://x/p/r1?sessionId=s1");
            var s = platform.sockets[0];
            s.OnOpen();
            s.OnMessage(JoinRoom("tok"));
            Expect(joined, "the stand-in room joins");
            s.sent.Clear();
            room.Leave();
            Expect(s.sent.Count == 1 && s.sent[0].Length == 1 && s.sent[0][0] == 12 && s.closedWith == null, "leaving an open room says LEAVE_ROOM, and waits for the server to close it");
        }

        // Leaving mid-reconnection (dropped a while in, a new socket on its way): closed as consented, not as a drop.
        {
            var platform = new FakePlatform();
            var timers = new Timers(() => platform.now);
            var room = new Room("city", platform, timers) { roomId = "r1", sessionId = "s1" };
            int? left = null;
            room.onLeave = code => left = code;
            room.Connect("ws://x/p/r1?sessionId=s1");
            var first = platform.sockets[0];
            first.OnOpen();
            first.OnMessage(JoinRoom("tok"));
            platform.now = 60_000;
            first.OnClose(1006, "");
            platform.now += 10_000;
            timers.Tick(); // the reconnection's socket, on its way
            Expect(platform.sockets.Count == 2, "a drop a minute in tries to reconnect", $"{platform.sockets.Count} socket(s)");
            room.Leave();
            var again = platform.sockets[platform.sockets.Count - 1];
            Expect(again.closedWith == CloseCode.CONSENTED, "left mid-reconnection: the socket on its way is closed as a consented leave (4000), which the server ends the session for", $"closed with {again.closedWith?.ToString() ?? "nothing"}");
            Expect(left == CloseCode.CONSENTED, "and the room's left at once", $"{left}");
            platform.now += 60_000;
            timers.Tick();
            Expect(platform.sockets.Count == 2, "and it doesn't try to reconnect after that", $"{platform.sockets.Count} socket(s)");
        }

        Console.WriteLine(fails.Count == 0 ? "joining: all good" : $"joining: {fails.Count} failed");
        return fails.Count == 0 ? 0 : 1;
    }
}

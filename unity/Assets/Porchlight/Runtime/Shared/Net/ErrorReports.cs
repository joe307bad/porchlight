// The game's errors, gathered for the server's logs (POST /auth/errors,
// server/src/clientErrors.ts), so a play test's exceptions can be read
// afterwards rather than guessed at from what the players remember (#40).
//
// Unity hands every exception and error it logs to ErrorReporter (Game/Net),
// from whichever thread, which adds it here. Every few seconds whatever has
// come in is sent as one report. An error repeated every frame mustn't become
// a report every frame, nor a log line each time: repeats of one error (the
// same kind, message and first frame) fold into one with a count, a report
// carries at most MAX_ERRORS different ones (the rest are counted as dropped),
// and after MAX_REPORTS reports in one run the game stops sending (by then the
// logs have the story).

using System;
using System.Collections.Generic;
using Json = Porchlight.Core.Json;

namespace Porchlight.Net
{
    public sealed class ErrorReports
    {
        /// <summary>Different errors in one report (the server keeps no more).</summary>
        public const int MAX_ERRORS = 20;
        /// <summary>Reports in one run of the game.</summary>
        public const int MAX_REPORTS = 60;
        /// <summary>Time between reports (ms): errors that come in a burst go together.</summary>
        public const double INTERVAL_MS = 5000;
        const int MAX_MESSAGE = 500;
        const int MAX_STACK = 1500;

        sealed class Pending
        {
            public string kind, message, stack, where;
            public int count;
        }

        readonly object gate = new object();
        readonly List<Pending> pending = new List<Pending>();
        readonly Dictionary<string, Pending> byKey = new Dictionary<string, Pending>();
        int dropped, sent;
        double lastSent = double.NegativeInfinity;

        /// <summary>
        /// An error to report. Unity's kinds: "exception", "error" or "assert".
        /// Safe from any thread.
        /// </summary>
        public void Add(string kind, string message, string stack, string where = null)
        {
            if (string.IsNullOrEmpty(message)) return;
            message = Trim(message, MAX_MESSAGE);
            stack = Trim(stack ?? "", MAX_STACK);
            // Where the game says it was is part of what makes two the same: one message from two places is two errors.
            string key = kind + "\n" + message + "\n" + FirstFrame(stack) + "\n" + where;
            lock (gate)
            {
                if (sent >= MAX_REPORTS) return;
                if (byKey.TryGetValue(key, out var same))
                {
                    same.count++;
                    return;
                }
                if (pending.Count >= MAX_ERRORS)
                {
                    dropped++;
                    return;
                }
                var p = new Pending { kind = kind, message = message, stack = stack, where = where, count = 1 };
                pending.Add(p);
                byKey[key] = p;
            }
        }

        /// <summary>Errors waiting to go.</summary>
        public int Waiting
        {
            get { lock (gate) return pending.Count; }
        }

        /// <summary>
        /// The report to send now (its JSON body), and start the next; null if
        /// nothing's waiting, it's too soon since the last, or the run has sent
        /// all it may. `client` is what it's played on (Telemetry.Client()),
        /// `room` the room it's in, if any.
        /// </summary>
        public string Take(double nowMs, Dictionary<string, object> client, string room)
        {
            List<Pending> batch;
            int lost;
            lock (gate)
            {
                if (pending.Count == 0 || sent >= MAX_REPORTS || nowMs - lastSent < INTERVAL_MS) return null;
                batch = new List<Pending>(pending);
                lost = dropped;
                pending.Clear();
                byKey.Clear();
                dropped = 0;
                sent++;
                lastSent = nowMs;
            }
            var errors = new List<object>();
            foreach (var p in batch)
            {
                var e = new Dictionary<string, object> { ["kind"] = p.kind, ["message"] = p.message, ["count"] = p.count };
                if (p.stack.Length > 0) e["stack"] = p.stack;
                if (!string.IsNullOrEmpty(p.where)) e["where"] = p.where;
                errors.Add(e);
            }
            var body = new Dictionary<string, object> { ["client"] = client ?? new Dictionary<string, object>(), ["errors"] = errors };
            // What didn't fit is said, so the logs don't look like the whole story when they aren't.
            if (lost > 0) body["dropped"] = lost;
            if (!string.IsNullOrEmpty(room)) body["room"] = room;
            return Json.Serialize(body);
        }

        static string Trim(string s, int max) => s.Length <= max ? s : s.Substring(0, max);

        /// <summary>The first frame that isn't Unity's own logging: where it went wrong.</summary>
        static string FirstFrame(string stack)
        {
            foreach (var line in stack.Split('\n'))
                if (line.Length > 0 && !line.StartsWith("UnityEngine.")) return line;
            return "";
        }
    }
}

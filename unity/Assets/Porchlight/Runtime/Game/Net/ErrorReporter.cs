// The game's exceptions and errors, sent to the server's logs (POST
// /auth/errors, server/src/clientErrors.ts) so a play test's errors can be
// read afterwards (#40). Unity hands over every one it logs, from any thread;
// ErrorReports (Shared/Net) folds repeats and caps them, and Pump sends what's
// gathered every few seconds. On the web the page catches what the game can't
// (the WebAssembly runtime aborting), in index.html.
//
// Sending never logs an error of its own, so a server that's down can't make
// a report about the report.

using System.Collections.Generic;
using Porchlight.Net;
using UnityEngine;

namespace Porchlight.App
{
    public static class ErrorReporter
    {
        static readonly ErrorReports reports = new ErrorReports();
        static bool installed;
        static Dictionary<string, object> client;

        /// <summary>Start listening (PorchlightApp.Awake): from here on, whatever Unity logs as an error is gathered.</summary>
        public static void Install()
        {
            if (installed) return;
            installed = true;
            Application.logMessageReceivedThreaded += OnLog;
        }

        /// <summary>
        /// What the game's doing this moment, as it says ("frame:remotes", "county", "join"), sent with any error
        /// logged meanwhile. The web build's exceptions come with no stack beyond the throw itself (only explicitly
        /// thrown ones are caught, and a destroyed object's NullReferenceException is thrown inside Unity), so this is
        /// the only way to tell from the logs which part of a frame it was (issue #40).
        /// </summary>
        public static string Where;

        static void OnLog(string message, string stack, LogType type)
        {
            string where = Where;
            switch (type)
            {
                case LogType.Exception: reports.Add("exception", message, stack, where); break;
                case LogType.Error: reports.Add("error", message, stack, where); break;
                case LogType.Assert: reports.Add("assert", message, stack, where); break;
            }
        }

        /// <summary>
        /// Every frame (PorchlightApp.Update): send what's gathered, if it's time.
        /// `room` is the room the game's in, if any.
        /// </summary>
        public static void Pump(Platform platform, string origin, string room)
        {
            if (reports.Waiting == 0 || string.IsNullOrEmpty(origin)) return;
            // What it's played on is the same all run; the install id comes once the front door's read it.
            if (client == null || (string)client["device"] != Telemetry.Device) client = Telemetry.Client();
            string body = reports.Take(platform.Now(), client, room);
            if (body != null) platform.Request("POST", origin + "/auth/errors", body, (_, __) => { });
        }
    }
}

// What the game needs from wherever it runs: sockets, HTTP, a clock, and in a
// browser the page itself (its URL, storage, downloads). The WebGL build goes
// through Plugins/WebGL/Porchlight.jslib; the editor, desktop and consoles use
// .NET's ClientWebSocket and Unity's own storage. Socket events are queued and
// handed over in Pump(), on the game's thread.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Porchlight.Net;
using UnityEngine;
using UnityEngine.Networking;

namespace Porchlight.App
{
    public sealed class Platform : INetPlatform
    {
        public static readonly Platform Instance = new Platform();

        readonly List<IPumped> sockets = new List<IPumped>();

        interface IPumped
        {
            /// <summary>Deliver what arrived; false once the socket is done.</summary>
            bool Pump();
        }

        public double Now() => Time.realtimeSinceStartupAsDouble * 1000;

        /// <summary>Where the desktop app plays: the live server (a dev build: unless its Settings or PORCHLIGHT_ORIGIN say otherwise).</summary>
        public const string DESKTOP_ORIGIN = ServerChoice.LIVE;

        // The server, off the web, as Shared/Net/ServerChoice.cs decides it: the one chosen in Settings
        // (UI/ServerSettings.cs), kept in a file beside the session so a restart (or a script) finds it;
        // `-porchlightServer <url>` at launch chooses it too (`-porchlightServer default` for the live one
        // again). Only where the server can be chosen (ServerChoosable): the released desktop app always
        // plays on the live one, whatever an earlier dev build left behind.

        /// <summary>
        /// Whether the server can be chosen: in the editor, a plain player, and the desktop app built by
        /// desktop/dev-mac.sh (PORCHLIGHT_DEV). Never in the desktop app as released (desktop.yml,
        /// desktop/prod-mac.sh), so a player never sees Settings, and nothing left on disk or in the
        /// environment (a dev build's server file, PORCHLIGHT_ORIGIN) can send it anywhere but the live server.
        /// </summary>
        public static bool ServerChoosable
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#elif PORCHLIGHT_DESKTOP && !PORCHLIGHT_DEV
                return false;
#else
                return true;
#endif
            }
        }

        static bool serverRead;
        static string server;

        static string ServerFile => System.IO.Path.Combine(Application.persistentDataPath, "server");

        /// <summary>The server chosen in Settings ("http://devbox:5173/"), or null for the live one.</summary>
        public static string ChosenServer
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return null;
#else
                if (!serverRead)
                {
                    serverRead = true;
                    string saved = null;
                    try
                    {
                        if (System.IO.File.Exists(ServerFile)) saved = System.IO.File.ReadAllText(ServerFile);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("porchlight: the chosen server: " + e.Message);
                    }
                    server = ServerChoice.Chosen(ServerChoosable, Environment.GetCommandLineArgs(), saved, out var keep);
                    if (keep == ServerChoice.Keep.Save) WriteServer(server);
                    else if (keep == ServerChoice.Keep.Forget)
                    {
                        // A dev build's choice, from before dev builds kept their own folder: gone, so it can't come back.
                        WriteServer(null);
                        Debug.Log("porchlight: forgot a dev build's server (" + saved.Trim() + "); the released app plays on the live one");
                    }
                    if (server != null) Debug.Log("porchlight: playing at " + server + " (chosen in Settings)");
                }
                return server;
#endif
            }
        }

        /// <summary>Keep `origin` (from TryServer) as the server from now on; null for the live one again. Only where it can be chosen.</summary>
        public static void SaveServer(string origin)
        {
            if (!ServerChoosable) return;
            serverRead = true;
            server = origin == null || SameServer(origin, DESKTOP_ORIGIN) ? null : origin;
            WriteServer(server);
        }

        static void WriteServer(string origin)
        {
            try
            {
                if (origin == null) System.IO.File.Delete(ServerFile);
                else
                {
                    System.IO.Directory.CreateDirectory(Application.persistentDataPath);
                    System.IO.File.WriteAllText(ServerFile, origin);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("porchlight: keeping the chosen server: " + e.Message);
            }
        }

        /// <inheritdoc cref="ServerChoice.TryServer"/>
        public static bool TryServer(string text, out string origin) => ServerChoice.TryServer(text, out origin);

        public static bool SameServer(string a, string b) => ServerChoice.SameServer(a, b);

        /// <summary>
        /// The desktop app (built with PORCHLIGHT_DESKTOP, by desktop.yml), or any
        /// build run with PORCHLIGHT_DESKTOP=1: signs in through the system browser
        /// (NativeSignIn) and keeps its session, where a dev build plays offline.
        /// </summary>
        public static bool Desktop
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#elif PORCHLIGHT_DESKTOP
                return true;
#else
                return Environment.GetEnvironmentVariable("PORCHLIGHT_DESKTOP") == "1";
#endif
            }
        }

        /// <summary>
        /// Off the web there are no browser cookies: a session to send instead
        /// (PORCHLIGHT_COOKIE, e.g. "pl_session=…", or the desktop app's own), or null to play offline.
        /// </summary>
        public static string Cookie
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return null;
#else
                string given = ServerChoosable ? Environment.GetEnvironmentVariable("PORCHLIGHT_COOKIE") : null;
                if (!string.IsNullOrEmpty(given)) return given;
                string kept = Desktop ? NativeSignIn.Session : null;
                return kept == null ? null : "pl_session=" + kept;
#endif
            }
        }

        /// <summary>Whether this platform can sign in at all (a browser, the desktop app, or a session handed over).</summary>
        public static bool CanSignIn
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return true;
#else
                return Desktop || !string.IsNullOrEmpty(Cookie);
#endif
            }
        }

        /// <summary>
        /// The desktop app's page reload: start it afresh (through the launcher, which
        /// brings in a waiting update too) and close this one. False where it can't.
        /// </summary>
        public bool Relaunch()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return false;
#else
            try
            {
                string data = Application.dataPath;
                if (Application.platform == RuntimePlatform.OSXPlayer)
                {
                    // …/Porchlight.app/Contents
                    string bundle = System.IO.Path.GetDirectoryName(data);
                    System.Diagnostics.Process.Start("/usr/bin/open", "-n \"" + bundle + "\"");
                }
                else if (Application.platform == RuntimePlatform.WindowsPlayer)
                {
                    // …\Porchlight_Data, beside the launcher and the game.
                    string dir = System.IO.Path.GetDirectoryName(data);
                    string launcher = System.IO.Path.Combine(dir, "PorchlightLauncher.exe");
                    string exe = System.IO.File.Exists(launcher) ? launcher : System.IO.Path.Combine(dir, "Porchlight.exe");
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = dir });
                }
                else return false;
                Application.Quit();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("porchlight: couldn't start again: " + e.Message);
                return false;
            }
#endif
        }

        public IWebSocket NewSocket()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            var s = new BrowserSocket();
#else
            var s = new DotNetSocket();
#endif
            sockets.Add(s);
            return s;
        }

        /// <summary>Call once a frame.</summary>
        public void Pump()
        {
            for (int i = sockets.Count - 1; i >= 0; i--)
                if (i < sockets.Count && !sockets[i].Pump()) sockets.RemoveAt(i);
        }

        public void Request(string method, string url, string json, Action<int, string> done)
        {
            var req = new UnityWebRequest(url, method) { downloadHandler = new DownloadHandlerBuffer() };
            if (json != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.SetRequestHeader("Content-Type", "application/json");
            }
            req.SetRequestHeader("Accept", "application/json");
            if (!string.IsNullOrEmpty(Cookie)) req.SetRequestHeader("Cookie", Cookie);
            var op = req.SendWebRequest();
            op.completed += _ =>
            {
                int status = req.result == UnityWebRequest.Result.ConnectionError ? 0 : (int)req.responseCode;
                string body = req.downloadHandler?.text ?? "";
                req.Dispose();
                done(status, body);
            };
        }

        /// <summary>The page's address; off the web PORCHLIGHT_ORIGIN, else the server chosen in Settings, else the live one (the desktop app) or localhost:3017 (ServerChoice.Origin; the released desktop app: always the live one).</summary>
        public string Href
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return PL_Location();
#else
                string hash = Environment.GetEnvironmentVariable("PORCHLIGHT_HASH");
#if PORCHLIGHT_DESKTOP
                const string HOME = DESKTOP_ORIGIN;
#else
                const string HOME = "http://localhost:3017/";
#endif
                return ServerChoice.Origin(ServerChoosable, Environment.GetEnvironmentVariable("PORCHLIGHT_ORIGIN"), ChosenServer, HOME) + (string.IsNullOrEmpty(hash) ? "" : "#" + hash.TrimStart('#'));
#endif
            }
        }

        public string Origin
        {
            get
            {
                var u = new Uri(Href);
                return u.GetLeftPart(UriPartial.Authority);
            }
        }

        public string Hash
        {
            get
            {
                string h = Href;
                int i = h.IndexOf('#');
                return i < 0 ? "" : h.Substring(i);
            }
        }

        public string Search
        {
            get
            {
                string h = Href;
                int hash = h.IndexOf('#');
                if (hash >= 0) h = h.Substring(0, hash);
                int q = h.IndexOf('?');
                return q < 0 ? "" : h.Substring(q);
            }
        }

        public string PathName => new Uri(Href).AbsolutePath;

        public void SetHash(string hash)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            PL_SetHash(hash);
#else
            localHash = hash;
#endif
        }

#pragma warning disable CS0414
        string localHash = "";
#pragma warning restore CS0414

        public void ReplaceUrl(string url)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            PL_ReplaceUrl(url);
#endif
        }

        public void Navigate(string url)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            PL_Navigate(url);
#else
            Application.OpenURL(url.StartsWith("/") ? Origin + url : url);
#endif
        }

        /// <summary>A page of the site (a path, or a whole address) in a new tab or the system browser, the game left as it is. False if the browser wouldn't open it.</summary>
        public bool OpenTab(string url)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return PL_OpenTab(url) != 0;
#else
            Application.OpenURL(url.StartsWith("/") ? Origin + url : url);
            return true;
#endif
        }

        /// <summary>Manage Porchlight in a frame over the game (the web build); false where there's no frame for it (the desktop app).</summary>
        public bool ShowManage(string path)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            PL_ShowManage(path);
            return true;
#else
            return false;
#endif
        }

        public void PostForm(string url)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            PL_PostForm(url);
#else
            Request("POST", Origin + url, null, (_, __) => { });
#endif
        }

        public string Load(string key, bool session = false)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return PL_StorageGet(session ? 1 : 0, key);
#else
            if (session) return sessionStore.TryGetValue(key, out var v) ? v : null;
            return PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;
#endif
        }

        public void Save(string key, string value, bool session = false)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            PL_StorageSet(session ? 1 : 0, key, value);
#else
            if (session)
            {
                if (value == null) sessionStore.Remove(key);
                else sessionStore[key] = value;
                return;
            }
            if (value == null) PlayerPrefs.DeleteKey(key);
            else PlayerPrefs.SetString(key, value);
            PlayerPrefs.Save();
#endif
        }

#pragma warning disable CS0414
        readonly Dictionary<string, string> sessionStore = new Dictionary<string, string>();
#pragma warning restore CS0414

        public void Download(byte[] data, string name, string type)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            var h = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { PL_Download(h.AddrOfPinnedObject(), data.Length, name, type); }
            finally { h.Free(); }
#else
            string path = System.IO.Path.Combine(Application.persistentDataPath, name);
            System.IO.File.WriteAllBytes(path, data);
            Debug.Log("Saved " + path);
#endif
        }

        public bool Hidden
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return PL_Hidden() != 0;
#else
                return false;
#endif
            }
        }

        public bool Confirm(string text)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return PL_Confirm(text) != 0;
#else
            return true;
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int PL_WsOpen(string url);
        [DllImport("__Internal")] static extern int PL_WsState(int id);
        [DllImport("__Internal")] static extern int PL_WsCloseCode(int id);
        [DllImport("__Internal")] static extern int PL_WsPeek(int id);
        [DllImport("__Internal")] static extern int PL_WsRead(int id, IntPtr ptr);
        [DllImport("__Internal")] static extern void PL_WsSend(int id, IntPtr ptr, int length);
        [DllImport("__Internal")] static extern void PL_WsClose(int id, int code);
        [DllImport("__Internal")] static extern void PL_WsFree(int id);
        [DllImport("__Internal")] static extern string PL_Location();
        [DllImport("__Internal")] static extern void PL_SetHash(string hash);
        [DllImport("__Internal")] static extern void PL_ReplaceUrl(string url);
        [DllImport("__Internal")] static extern void PL_Navigate(string url);
        [DllImport("__Internal")] static extern void PL_PostForm(string url);
        [DllImport("__Internal")] static extern int PL_OpenTab(string url);
        [DllImport("__Internal")] static extern void PL_ShowManage(string url);
        [DllImport("__Internal")] static extern string PL_StorageGet(int session, string key);
        [DllImport("__Internal")] static extern void PL_StorageSet(int session, string key, string value);
        [DllImport("__Internal")] static extern void PL_Download(IntPtr ptr, int length, string name, string type);
        [DllImport("__Internal")] static extern int PL_Hidden();
        [DllImport("__Internal")] static extern int PL_Confirm(string text);

        sealed class BrowserSocket : IWebSocket, IPumped
        {
            int id;
            bool opened, closed;
            public Action OnOpen { get; set; }
            public Action<byte[]> OnMessage { get; set; }
            public Action<int, string> OnClose { get; set; }

            public void Connect(string url) => id = PL_WsOpen(url);

            public void Send(byte[] data)
            {
                var h = GCHandle.Alloc(data, GCHandleType.Pinned);
                try { PL_WsSend(id, h.AddrOfPinnedObject(), data.Length); }
                finally { h.Free(); }
            }

            public void Close(int code) => PL_WsClose(id, code);

            public bool Pump()
            {
                if (closed || id == 0) return !closed;
                int state = PL_WsState(id);
                if (state >= 1 && !opened)
                {
                    opened = true;
                    if (state == 1) OnOpen?.Invoke();
                }
                int n;
                while ((n = PL_WsPeek(id)) >= 0)
                {
                    var buf = new byte[n];
                    var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
                    try { PL_WsRead(id, h.AddrOfPinnedObject()); }
                    finally { h.Free(); }
                    OnMessage?.Invoke(buf);
                    if (closed) return false;
                }
                if (PL_WsState(id) == 3)
                {
                    closed = true;
                    int code = PL_WsCloseCode(id);
                    PL_WsFree(id);
                    OnClose?.Invoke(code, "");
                    return false;
                }
                return true;
            }
        }
#else
        /// <summary>
        /// The desktop app's socket. Its reading and sending run on the thread pool (ConfigureAwait(false)),
        /// never waiting on the game's frames: awaited on the main thread, the read loop took one message a
        /// frame, so whenever the frame rate fell below the rate messages came in (a slow frame, the app
        /// hidden and throttled) they backed up, the server's ping sat behind them unanswered, and the
        /// server dropped the connection as unresponsive (silently, every ten seconds or so). Only Pump,
        /// on the main thread, hands what came in to the game.
        /// </summary>
        sealed class DotNetSocket : IWebSocket, IPumped
        {
            readonly System.Net.WebSockets.ClientWebSocket ws = new System.Net.WebSockets.ClientWebSocket();
            readonly ConcurrentQueue<byte[]> inbox = new ConcurrentQueue<byte[]>();
            readonly System.Threading.SemaphoreSlim sending = new System.Threading.SemaphoreSlim(1, 1);
            volatile bool opened, ended;
            volatile int code = 1006;
            bool openFired, closeFired;
            public Action OnOpen { get; set; }
            public Action<byte[]> OnMessage { get; set; }
            public Action<int, string> OnClose { get; set; }

            public async void Connect(string url)
            {
                try
                {
                    if (!string.IsNullOrEmpty(Cookie)) ws.Options.SetRequestHeader("Cookie", Cookie);
                    await ws.ConnectAsync(new Uri(url), System.Threading.CancellationToken.None).ConfigureAwait(false);
                    opened = true;
                    var buf = new byte[1 << 16];
                    var msg = new System.IO.MemoryStream();
                    while (ws.State == System.Net.WebSockets.WebSocketState.Open)
                    {
                        var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), System.Threading.CancellationToken.None).ConfigureAwait(false);
                        if (r.MessageType == System.Net.WebSockets.WebSocketMessageType.Close)
                        {
                            code = (int?)r.CloseStatus ?? 1005;
                            break;
                        }
                        msg.Write(buf, 0, r.Count);
                        if (r.EndOfMessage)
                        {
                            inbox.Enqueue(msg.ToArray());
                            msg.SetLength(0);
                        }
                    }
                    if (ws.CloseStatus != null) code = (int)ws.CloseStatus.Value;
                }
                catch (Exception)
                {
                    if (ws.CloseStatus != null) code = (int)ws.CloseStatus.Value;
                }
                ended = true;
            }

            public async void Send(byte[] data)
            {
                if (!opened || ended) return;
                await sending.WaitAsync().ConfigureAwait(false);
                try { await ws.SendAsync(new ArraySegment<byte>(data), System.Net.WebSockets.WebSocketMessageType.Binary, true, System.Threading.CancellationToken.None).ConfigureAwait(false); }
                catch (Exception) { }
                finally { sending.Release(); }
            }

            public void Close(int c)
            {
                // Waited on, briefly: on quitting (Room.LeaveNow) the close frame has to be out before the process is.
                try { ws.CloseOutputAsync((System.Net.WebSockets.WebSocketCloseStatus)c, "", System.Threading.CancellationToken.None).Wait(300); }
                catch (Exception) { }
            }

            public bool Pump()
            {
                if (closeFired) return false;
                if (opened && !openFired)
                {
                    openFired = true;
                    OnOpen?.Invoke();
                }
                while (inbox.TryDequeue(out var m)) OnMessage?.Invoke(m);
                if (ended && inbox.IsEmpty)
                {
                    closeFired = true;
                    OnClose?.Invoke(code, "");
                    ws.Dispose();
                    return false;
                }
                return true;
            }
        }
#endif
    }
}

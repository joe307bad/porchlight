#if (UNITY_WEBGL && !UNITY_EDITOR) || PORCHLIGHT_NO_THREADS
// No threads: the web build, or a desktop player built to run as the web build does (Setup: PORCHLIGHT_NO_THREADS=1).
#define NO_THREADS
#endif
// Driving the county (Shared/County): from Porchlight out along its highways to
// the cities and to your own towns north of it, and flying anywhere over the
// fields between them, with no loading screen.
//
// The county is a set of spaces (each town, the junction, your empty plots,
// each stretch of highway), each with its own tile grid. You're in one at a
// time, and the view runs just as it does in a town: the space you're in sits
// at the scene's origin, and the ones built round it sit where they are
// beside it. As you go, the spaces ahead are built a few milliseconds a frame
// (a town's growing on a worker thread off the web), the ones well behind are
// let go, and once you're over the line into the next one (and it's ready)
// the view moves into it and every built space shifts by the same amount, so
// nothing on screen moves. If the next one isn't ready, you wait at its edge.
//
// The rooms follow the ground: each town's room has its town and the near half
// of each of its highways, the north room your junction and plots, and the
// countryside goes to the room nearest it (CountyMap.RoomAt; the server agrees,
// server/src/county.ts). Over the line into another room's ground, this tab
// leaves its room and joins that one, carrying on from where it is; positions
// go to each room in that room's terms (NetFrame).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Porchlight.Core;
using Porchlight.County;
using Porchlight.Explore;
using Porchlight.Gen;
using Porchlight.Model;
using Porchlight.Net;
using Porchlight.Rendering;
using UnityEngine;
using Space = Porchlight.County.Space;

namespace Porchlight.App
{
    public sealed class CountyDrive
    {
        // What's built when, how far off, and how much a frame: CountyBuild (Shared), where `Checks build` holds it.
        /// <summary>A space that failed to build is tried again after this long (ms).</summary>
        const double RETRY_MS = 5000;
        /// <summary>
        /// A town's traffic made ahead is started then (so whoever runs it here has only to catch it up to the time
        /// now, a few seconds of its life a frame: ExploreView), and made afresh once it's this old (ms) and you're
        /// not in the town yet.
        /// </summary>
        const double TRAFFIC_FRESH_MS = 5 * 60 * 1000;
        /// <summary>Over the line into another room's ground this long (ms) before this tab moves rooms.</summary>
        const double ROOM_SETTLE_MS = 400;
        /// <summary>The countryside's ground, just under the towns'.</summary>
        const float COUNTRY_Y = -0.03f;
        const int GRASS = 0x86bd5b;

        sealed class Built
        {
            public Space space;
            public TownModel model;
            public TownWorld world;
            public IEnumerator<string> steps;
            public IEnumerator<string> growing;
            /// <summary>Its layout, street names and signposts being worked out a share at a time (where there are no threads).</summary>
            public IEnumerator<string> preparingTown;
            public Task<(TownModel model, TownWorld.Prepared prepared)> thread;
            public TownWorld.Prepared prepared;
            /// <summary>The part of its world last built (TownWorld.Build), for how far along it is.</summary>
            public string part;
            /// <summary>Where you can walk, drive and fly in it, worked out once it's built (so driving in costs nothing).</summary>
            public ExploreView.PreparedWays ways;
            public Task preparingThread;
            public IEnumerator<string> preparing;
            public bool ready;
            public bool failed;
            /// <summary>When it was begun, how much work it's been (ms, every frame's share), and its longest single step and what that was (for the log).</summary>
            public double startedAt, work, longest;
            public string longestAt;
            /// <summary>Work by part (ms), for the log.</summary>
            public readonly Dictionary<string, double> byPart = new Dictionary<string, double>();
            public double failedAt;
            /// <summary>Where there are no threads: the town's model and layout, grown (or growing) once and kept.</summary>
            public Grown grownFrom;
            /// <summary>A town's street life (its traffic, cars, signs and stalls), made before you drive in (StreetLife).</summary>
            public StreetLife streets;
            /// <summary>Its traffic being made a part at a time (where there are no threads: StreetLife.NewTrafficSteps).</summary>
            public IEnumerator<string> makingTraffic;
            /// <summary>Its next traffic being made on a worker thread, and when it was begun (ms).</summary>
            public Task<Traffic> traffic;
            public double trafficAt;
            /// <summary>Where you can walk in it, worked out here when its ways weren't (the town you started in, on the web): for walking up to it (GroundOf).</summary>
            public byte[] walk;
        }

        /// <summary>
        /// A town's model and its layout, names and signposts (TownWorld.Prepared): what takes longest to make
        /// (Porchlight's is nine-tenths of the work of building it), and the same every time from its key.
        /// </summary>
        sealed class Grown
        {
            public TownModel model;
            public TownWorld.Prepared prepared;
            /// <summary>Grows it and works out its layout, a share at a time (no threads).</summary>
            public IEnumerator<string> steps;
            public bool Ready => model != null && prepared != null;
        }

        /// <summary>
        /// Where there are no threads (the web): every town grown, kept by its key for as long as the county is,
        /// the one you start in from the start. Coming back to a town builds only its world (Porchlight's 13 s
        /// of work, a share a frame, was 1.7 s of it); and while nothing else is being built, the towns not
        /// grown yet are grown a share a frame (PreGrow), so the one ahead is ready by the time you get to it.
        /// </summary>
        readonly Dictionary<string, Grown> kept = new Dictionary<string, Grown>();

        /// <summary>
        /// Every town of the county grown (and its layout, names and signposts worked out) on a worker
        /// thread, the nearest first, from the moment the county starts: getting to one, only its world
        /// is left to build. Off the web only (no threads there).
        /// </summary>
        readonly Dictionary<string, Lazy<(TownModel, TownWorld.Prepared)>> grown = new Dictionary<string, Lazy<(TownModel, TownWorld.Prepared)>>();

        /// <summary>The town you're heading for next (a trip's next town on the way), built before any other; null: the nearest.</summary>
        public Func<Space> Heading;

        /// <summary>Waiting at the edge of a space still being built: its name and how far along it is (0-1); null if not.</summary>
        public (string name, double progress)? Waiting { get; private set; }

        readonly ExploreView view;
        public readonly CountyMap map;
        readonly Func<string, (string seed, GenParams p)> parseKey;
        readonly Dictionary<int, Built> built = new Dictionary<int, Built>();
        /// <summary>
        /// The road space and the town being built now, side by side (CountyBuild): one at a time, a town held up
        /// the junction ahead for a minute on the web. A space set aside for another keeps what it's built and
        /// carries on from there.
        /// </summary>
        Built roadJob, townJob;
        bool roadSoon, townSoon;
        /// <summary>How long frames are taking (ms, smoothed), for how much to build in one.</summary>
        double frameMs = 1000.0 / 60;
        /// <summary>When you were first held at the edge of the space you're waiting for (ms; NaN: you aren't).</summary>
        double heldSince = double.NaN;
        /// <summary>Spaces let go, being taken apart a share a frame (TownWorld.DisposeSteps).</summary>
        readonly List<IEnumerator<string>> retiring = new List<IEnumerator<string>>();
        int retireNext;
        const double RETIRE_MS = 3;
        Space active;
        readonly GameObject countryside;
        string wantRoom;
        double wantSince;

        /// <summary>Into another space: (the space, its town if it's a town).</summary>
        public Action<Space, TownModel> OnSpace;
        /// <summary>Told when a space is begun and when it's ready (the smoke run logs it).</summary>
        public Action<string> Log;
        public Multiplayer Net;
        NetFrame frame;
        /// <summary>The network's view of the game, in its room's terms: told which space you're in.</summary>
        public NetFrame Frame
        {
            get => frame;
            set
            {
                frame = value;
                if (value != null) value.county = this;
            }
        }
        /// <summary>A mission's on: stay in the space you're in (its people and places are this one's).</summary>
        public bool Paused;

        public Space Active => active;
        /// <summary>How many spaces are built or building (the smoke run watches it).</summary>
        public int BuiltCount => built.Count;
        /// <summary>The space being built now, if any (the smoke run says what a long frame was spent on).</summary>
        public string Building
        {
            get
            {
                var names = string.Join(" and ", new[] { roadJob, townJob }.Where(b => b != null).Select(b => b.space.name ?? b.space.kind.ToString()));
                return names.Length > 0 ? names : null;
            }
        }
        static double Now => Time.realtimeSinceStartupAsDouble * 1000;

        /// <summary>The county, with you in `start` (the town on screen, already built, at the origin).</summary>
        public CountyDrive(ExploreView view, CountyMap map, Space start, Func<string, (string seed, GenParams p)> parseKey)
        {
            this.view = view;
            this.map = map;
            this.parseKey = parseKey;
            // The County Loop: laid out from the county's public towns (the same for everyone), its stations spaces of it.
            if (map.rail == null)
            {
                try { CountyRail.AddSpaces(map, CountyRail.Build(map)); }
                catch (Exception e) { Debug.LogWarning("county: no railway: " + e.Message); }
            }
            // Your own line (the Home Line): round your own towns, from the junction, where it meets the County Loop.
            if (map.homeRail == null && map.rail != null)
            {
                try { CountyRail.AddSpaces(map, CountyRail.BuildHome(map)); }
                catch (Exception e) { Debug.LogWarning("county: no line of your own: " + e.Message); }
            }
            active = start;
            var here = built[start.id] = new Built { space = start, model = view.world.model, world = view.world, ready = true };
            if (start.kind == SpaceKind.Town && start.townKey != null)
            {
                // The town on screen was grown already: kept, so driving back into it builds only its world.
                var w = view.world;
                var startPrepared = new TownWorld.Prepared { layout = w.layout, names = w.names, signs = w.signs };
                kept[start.townKey] = new Grown { model = w.model, prepared = startPrepared };
                var startModel = w.model;
                grown[start.townKey] = new Lazy<(TownModel, TownWorld.Prepared)>(() => (startModel, startPrepared));
            }
#if !NO_THREADS
            foreach (var s in map.spaces)
            {
                if (s.kind != SpaceKind.Town || s == start || grown.ContainsKey(s.townKey)) continue;
                var (seed, p) = parseKey(s.townKey);
                grown[s.townKey] = new Lazy<(TownModel, TownWorld.Prepared)>(() =>
                {
                    var m = Generator.Generate(seed, p);
                    return (m, TownWorld.Prepared.Of(m));
                }, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
            }
            var order = map.spaces.Where(s => s.kind == SpaceKind.Town && grown.ContainsKey(s.townKey))
                .OrderBy(s => CountyMap.DistanceTo(s, new Vec2(start.x0 + start.width / 2.0, start.y0 + start.height / 2.0)))
                .Select(s => grown[s.townKey]).ToList();
            Task.Run(() =>
            {
                foreach (var g in order)
                {
                    try { _ = g.Value; }
                    catch (Exception e) { Debug.LogWarning("county: a town didn't grow: " + e.Message); }
                }
            });
#endif
            Terrain = CountyTerrain.Build(map);
#if !NO_THREADS
            // The town you start in is built already, but not its ways in the county's terms (its hills): worked
            // out meanwhile, for when you drive back into it.
            BeginWays(here);
#endif
            countryside = Countryside();
            Hills(countryside.transform);
            StationWays(countryside.transform);
            Place(countryside.transform, 0, 0);
            if (map.rail != null)
            {
                try { Trains = new Trains(view, this, countryside.transform); }
                catch (Exception e) { Debug.LogException(e); }
            }
            view.Countryside = (x, y) => OpenCountry(active.ToWorld(new Vec2(x, y)));
            // On foot, off the map of the space you're in: the open country, and the spaces round it as they have it
            // (not while a mission keeps you in its town).
            view.OnFootBeyond = (x, y) => !Paused && CountyWalk.Open(map, Terrain, active, active.ToWorld(new Vec2(x, y)), GroundOf);
            view.Rise = (x, y) =>
            {
                var w = active.ToWorld(new Vec2(x, y));
                return Terrain.Height(w.x, w.y);
            };
            view.Neighbours = () => built.Values.Where(b => b.world != null).Select(b => b.world);
            view.Built = (x, y) =>
            {
                var w = active.ToWorld(new Vec2(x, y));
                foreach (var b in built.Values)
                    if (b.ready && b.world != null && b.space.Contains(w.x, w.y)) return true;
                return false;
            };
        }

        /// <summary>The hills between the towns.</summary>
        public readonly CountyTerrain Terrain;
        /// <summary>The County Loop's track and trains, and riding them (null if it couldn't be laid out).</summary>
        public readonly Trains Trains;

        /// <summary>
        /// The way across a space ahead along its own streets, from `a` to `b` (world tiles: a trip's way
        /// through a town between the gate in and the gate out, CountyRoute.Ahead); null while the space
        /// isn't built (its streets unknown).
        /// </summary>
        public List<Vec2> Through(Space s, Vec2 a, Vec2 b)
        {
            if (s == null || !built.TryGetValue(s.id, out var got) || !got.ready || got.world == null) return null;
            var way = Porchlight.Explore.StreetRoute.Between(got.world.layout.roads, s.ToLocal(a), s.ToLocal(b));
            if (way == null || way.points.Count == 0) return null;
            var o = new List<Vec2> { a };
            foreach (var q in way.points) o.Add(s.ToWorld(q));
            o.Add(b);
            return o;
        }

        /// <summary>Back out of the county (to a town loaded afresh): every space but the one on screen goes.</summary>
        public void Dispose()
        {
            Trains?.Dispose();
            Sky.OpenCountry = false;
            foreach (var m in wayMeshes) MeshBuilder.Free(m);
            wayMeshes.Clear();
            wayPalette.Dispose();
            foreach (var b in built.Values)
                if (b.world != null && b.world != view.world) b.world.Dispose();
            built.Clear();
            foreach (var r in retiring) while (r.MoveNext()) { }
            retiring.Clear();
            roadJob = townJob = null;
            foreach (var f in countryside.GetComponentsInChildren<MeshFilter>()) UnityEngine.Object.Destroy(f.sharedMesh);
            UnityEngine.Object.Destroy(countryside);
            view.Countryside = null;
            view.OnFootBeyond = null;
            view.Rise = null;
            view.Neighbours = null;
            view.Built = null;
            if (Frame != null) Frame.county = null;
        }

        /// <summary>
        /// Open ground (world tiles) for a plane to come down on and a car to drive over: anywhere but
        /// another space's own ground (that's its to say, once you're in it, and until then you wait).
        /// </summary>
        bool OpenCountry(Vec2 w)
        {
            foreach (var s in map.spaces) if (s != active && s.Contains(w.x, w.y)) return false;
            return true;
        }

        /// <summary>
        /// Whether you can stand on foot at a point of a built space (in its terms), as its own walk mask and solids have it,
        /// for walking up to it from another (CountyWalk); null if it isn't built and ready yet (you wait at its edge).
        /// </summary>
        bool? GroundOf(Space s, Vec2 local)
        {
            if (!built.TryGetValue(s.id, out var b) || !b.ready || b.world == null) return null;
            var model = b.world.model;
            var open = WaysOf(b)?.open;
            if (open == null)
            {
                var hills = Terrain;
                b.walk ??= Player.WalkMask(model, b.world.layout, (x, y) => hills.Height(s.x0 + x, s.y0 + y) >= CountyTerrain.LEVEL);
                open = b.walk;
            }
            if (!CountyWalk.MaskSays(open, model.width, model.height, local)) return false;
            return b.world.solids == null || !b.world.solids.Hits(local.x, local.y, Player.PLAYER_RADIUS);
        }

        /// <summary>Put this at a world corner (tiles), as seen from the space you're in.</summary>
        void Place(Transform t, double x0, double y0) => t.localPosition = Coords.Map(x0 - active.x0, y0 - active.y0);

        /// <summary>A spot (world tiles) you're on your way to without driving there (joining someone out of town), and what's done once you're in its space (with the spot in its terms).</summary>
        Vec2? sendTo;
        Action<Vec2> sent;

        /// <summary>
        /// Off to this spot (world tiles) in another space: it's built first (a loading bar meanwhile, as at
        /// the edge of a space that isn't ready), then the view moves into it and you into its room, and
        /// `arrived` puts you there (given the spot in the space's terms). Null: you stay where you are.
        /// </summary>
        public void SendTo(Vec2? world, Action<Vec2> arrived)
        {
            sendTo = world != null && map.SpaceAt(world.Value) != null ? world : null;
            sent = sendTo != null ? arrived : null;
        }

        /// <summary>On the way to a spot (SendTo) and its space isn't built yet.</summary>
        public bool Sending => sendTo != null;

        public void Update()
        {
            // Out of the towns, the view opens out over the fields to the haze (Sky).
            Sky.OpenCountry = active.kind != SpaceKind.Town;
            StandIns();
            // How long frames are taking, for how much to build in one (a long one, a stall, counts for no more than a quarter second).
            frameMs += (Math.Min(250, Time.unscaledDeltaTime * 1000) - frameMs) * 0.1;
            var local = view.PlayerPosition;
            if (local == null || view.world == null) return;
            var at = active.ToWorld(local.Value);
            var soon = Soon(at);
            // Over the line into a space that isn't ready: you wait at its edge, and it's built faster meanwhile.
            var ahead = Paused ? null : map.SpaceAt(at, active);
            bool waiting = CountyBuild.Holds(active, ahead, StateOf(ahead));
            Plan(at, waiting ? ahead : null, soon);
            if (sendTo != null && Send()) return;
            Built wanted = null;
            if (ahead != null && ahead != active) built.TryGetValue(ahead.id, out wanted);
            // Being sent somewhere, Send has built this frame's share and said what you're waiting for.
            if (sendTo == null)
            {
                Held(waiting, waiting ? (ahead.name ?? map.Where(ahead), wanted == null ? 0 : Progress(wanted)) : ((string, double)?)null);
                double budget = CountyBuild.Budget(frameMs, waiting), t0 = Now;
                Step(budget, waiting ? wanted : null);
#if NO_THREADS
                // Nothing to build for a town: the next one grown ahead with what's left of the frame's share.
                if (townJob == null && !waiting) PreGrow(Math.Max(0, budget - (Now - t0)));
#endif
            }
            Retire();
            Freshen();
            if (!waiting && wanted != null && wanted.ready && wanted.world != null) Switch(wanted);
            ErrorReporter.Where = "county:trains";
            Trains?.Update(Time.deltaTime);
            ErrorReporter.Where = "county:rooms";
            Rooms(active.ToWorld(view.PlayerPosition ?? local.Value));
            ErrorReporter.Where = "county";
        }

        /// <summary>
        /// Held at an edge (or not): what the network and the smoke run see at once (Waiting), and the loading
        /// bar only once it's gone on a moment (Loading), so a space a frame or two from ready never flashes one up.
        /// </summary>
        void Held(bool held, (string name, double progress)? what)
        {
            if (!held) heldSince = double.NaN;
            else if (double.IsNaN(heldSince)) heldSince = Now;
            Waiting = what;
            Loading = held && CountyBuild.ShowLoading(Now - heldSince) ? what : null;
        }

        /// <summary>The loading bar to show (Waiting, once you've been held a moment); null if none.</summary>
        public (string name, double progress)? Loading { get; private set; }

        Vec2? lastAt;
        Vec2 velocity;

        /// <summary>Where you'll be in a few seconds at the speed you're going (world tiles), for what's built first.</summary>
        Vec2 Soon(Vec2 at)
        {
            double dt = Time.unscaledDeltaTime;
            if (lastAt is Vec2 was && dt > 0)
            {
                var v = new Vec2((at.x - was.x) / dt, (at.y - was.y) / dt);
                // A jump (a hand-over's shift, a teleport) isn't a speed.
                if (Geo.Dist(v, new Vec2(0, 0)) < RideFollow.FASTEST * 2)
                    velocity = new Vec2(velocity.x + (v.x - velocity.x) * 0.2, velocity.y + (v.y - velocity.y) * 0.2);
            }
            lastAt = at;
            return new Vec2(at.x + velocity.x * CountyBuild.SOON_S, at.y + velocity.y * CountyBuild.SOON_S);
        }

        /// <summary>How far along a space is, for CountyBuild.</summary>
        BuildState StateOf(Space s)
        {
            if (s == null || !built.TryGetValue(s.id, out var b)) return BuildState.None;
            return b.failed ? BuildState.Failed : b.ready && b.world != null ? BuildState.Ready : BuildState.Building;
        }

        /// <summary>Into the space you're being sent to, if it's ready (built faster till it is): true once you're there.</summary>
        bool Send()
        {
            var to = map.SpaceAt(sendTo.Value);
            Built there = null;
            if (to != null && to != active) built.TryGetValue(to.id, out there);
            if (to != null && to != active && (there == null || !there.ready || there.world == null))
            {
                Held(true, (to.name ?? map.Where(to), there == null ? 0 : Progress(there)));
                Step(CountyBuild.Budget(frameMs, true), there);
                return false;
            }
            var world = sendTo.Value;
            var arrived = sent;
            sendTo = null;
            sent = null;
            Held(false, null);
            if (there != null) Switch(there);
            arrived?.Invoke(active.ToLocal(world));
            // Into its room now, from where you've been put: left in the room you were in, the jump there
            // would be a move it puts back.
            var at = view.PlayerPosition is Vec2 l ? active.ToWorld(l) : world;
            string want = map.RoomAt(at);
            wantRoom = want;
            wantSince = Now;
            if (Net != null && Net.RoomKey != null && want != Net.RoomKey) EnterRoomAt(want, at);
            return true;
        }

        // Building --------------------------------------------------------------------------------

        /// <summary>
        /// What should be built from here (CountyBuild.Plan): the road spaces near you, the nearest towns, and the
        /// one you're in; what's let go; and the road space and the town to build now. `ahead`: the space you're
        /// held at the edge of, if any; `soon`: where you'll be in a few seconds.
        /// </summary>
        void Plan(Vec2 at, Space ahead, Vec2 soon)
        {
            // One that failed is tried again a while later.
            foreach (var id in built.Where(kv => kv.Value.failed && Now - kv.Value.failedAt > RETRY_MS).Select(kv => kv.Key).ToList()) built.Remove(id);
            var head = Heading?.Invoke();
            var send = sendTo != null ? map.SpaceAt(sendTo.Value) : null;
            var plan = CountyBuild.Plan(map, active, at, id => StateOf(map.spaces[id]), head, send, ahead, soon);
            foreach (int id in plan.letGo)
            {
                if (!built.TryGetValue(id, out var b)) continue;
                LetGo(b);
                built.Remove(id);
                if (roadJob == b) roadJob = null;
                if (townJob == b) townJob = null;
            }
            roadJob = Take(plan.road, at);
            townJob = Take(plan.town, at);
            roadSoon = plan.roadSoon;
            townSoon = plan.townSoon;
        }

        /// <summary>The space to build now: carried on with where it was if it's begun, else begun.</summary>
        Built Take(int id, Vec2 at)
        {
            if (id < 0) return null;
            if (built.TryGetValue(id, out var had)) return had.ready || had.failed ? null : had;
            var best = map.spaces[id];
            var job = new Built { space = best, startedAt = Now };
            Log?.Invoke($"building {best.name ?? best.kind.ToString()} ({best.kind}) {CountyMap.DistanceTo(best, at):0} tiles off, from {active.name ?? active.kind.ToString()}");
            built[best.id] = job;
            if (best.kind == SpaceKind.Town) Grow(job);
#if !NO_THREADS
            // A stretch of highway is a long thin town of its own (half a second's work for the longest): on a worker thread too.
            else
            {
                var road = best;
                job.thread = Task.Run(() =>
                {
                    var m = RoadSpaces.Build(map, road);
                    return (m, TownWorld.Prepared.Of(m));
                });
            }
#else
            // No threads on the web: a share of its tiles a frame.
            else
            {
                var b = job;
                b.growing = RoadSpaces.BuildSteps(map, best, m => b.model = m).GetEnumerator();
            }
#endif
            return job;
        }

        /// <summary>A space you've no more use for: taken apart over the next frames (all at once stalls the game).</summary>
        void LetGo(Built b)
        {
            if (b.world == null || b.world == view.world) return;
            retiring.Add(b.world.DisposeSteps().GetEnumerator());
            b.world = null;
        }

        /// <summary>A share of what's being let go: a few milliseconds' worth a frame, each in turn.</summary>
        void Retire()
        {
            // A share of one at a time, round them all: several let go at once (a town and the stretches of road
            // round it), each its share every frame, were a frame of well over 100 ms. Only walking a town's tree
            // goes on for a few milliseconds more: what's destroyed is paid for at the end of the frame, where
            // timing here doesn't see it, so one share of that a frame.
            double t0 = Now;
            string last = null;
            while (retiring.Count > 0 && (last == null || last == "walk" && Now - t0 < RETIRE_MS))
            {
                retireNext %= retiring.Count;
                if (!retiring[retireNext].MoveNext())
                {
                    retiring.RemoveAt(retireNext);
                    last = "palette";
                }
                else last = retiring[retireNext++].Current;
            }
            if (Now - t0 > 20) Log?.Invoke($"slow step: letting go ({last}) {Now - t0:0} ms");
        }

        /// <summary>Where you can walk, drive and fly in a built space, in its terms (its hills too): off the main thread where there are threads.</summary>
        void BeginWays(Built b)
        {
            b.ways = new ExploreView.PreparedWays();
            var space = b.space;
            var prepare = ExploreView.PreparedWays.Prepare(b.world, (x, y) => Terrain.Height(space.x0 + x, space.y0 + y), b.ways);
#if NO_THREADS
            b.preparing = prepare.GetEnumerator();
#else
            b.preparingThread = Task.Run(() => { foreach (var _ in prepare) { } });
#endif
        }

        /// <summary>A space's ways, if they're worked out (else the view works them out as you go in).</summary>
        static ExploreView.PreparedWays WaysOf(Built b) =>
            b.ways != null && (b.preparingThread != null ? b.preparingThread.Status == TaskStatus.RanToCompletion : b.preparing == null) ? b.ways : null;

        /// <summary>
        /// A fresh traffic for a town (StreetLife.NewTraffic: its road network, router and everyone's day, a
        /// quarter of a second for Porchlight), begun: on a worker thread where there are threads, started there
        /// too; else it's made when it's taken (TakeTraffic), in one go.
        /// </summary>
        void BeginTraffic(Built b)
        {
            b.trafficAt = Now;
#if NO_THREADS
            b.traffic = null;
#else
            var model = b.model;
            var layout = b.world.layout;
            b.traffic = Task.Run(() =>
            {
                var t = StreetLife.NewTraffic(model, layout);
                t.StartAt(Porchlight.Life.TownClock.Now());
                return t;
            });
#endif
        }

        /// <summary>The traffic begun for a town, into its street life once it's made: false if it's still being made.</summary>
        bool TakeTraffic(Built b)
        {
#if NO_THREADS
            b.streets.traffic = StreetLife.NewTraffic(b.model, b.world.layout);
            b.streets.started = false;
            b.trafficAt = Now;
            return true;
#else
            if (b.traffic == null) BeginTraffic(b);
            if (!b.traffic.IsCompleted) return false;
            var task = b.traffic;
            b.traffic = null;
            if (task.IsFaulted) throw task.Exception;
            b.streets.traffic = task.Result;
            b.streets.started = true;
            return true;
#endif
        }

        /// <summary>
        /// Each town built round you but not the one you're in, its street life kept ready for driving in: a fresh
        /// traffic once the last was taken (you've been in and come out), and again once it's a while old.
        /// </summary>
        void Freshen()
        {
#if !NO_THREADS
            foreach (var b in built.Values)
            {
                if (b.space == active || !b.ready || b.streets == null || !b.streets.Made || b.world == null) continue;
                if (b.traffic != null)
                {
                    if (!b.traffic.IsCompleted) continue;
                    var task = b.traffic;
                    b.traffic = null;
                    if (task.IsFaulted)
                    {
                        Debug.LogException(task.Exception);
                        continue;
                    }
                    b.streets.traffic = task.Result;
                    b.streets.started = true;
                    continue;
                }
                if (b.streets.traffic == null || Now - b.trafficAt > TRAFFIC_FRESH_MS) BeginTraffic(b);
            }
#else
            // No threads: a fresh traffic for a town you've been in and left (its own went with you), a part at a time
            // with a few ms of the frame, one town at a time. Not started (whoever runs it begins it as you get there):
            // so not made again for being old, either.
            foreach (var b in built.Values)
            {
                if (b.space == active || !b.ready || b.streets == null || !b.streets.Made || b.world == null || b.streets.traffic != null) continue;
                var bt = b;
                bt.makingTraffic ??= StreetLife.NewTrafficSteps(bt.model, bt.world.layout, t =>
                {
                    bt.streets.traffic = t;
                    bt.streets.started = false;
                    bt.trafficAt = Now;
                }).GetEnumerator();
                double t0 = Now;
                while (Now - t0 < FRESHEN_MS)
                    if (!bt.makingTraffic.MoveNext())
                    {
                        bt.makingTraffic = null;
                        break;
                    }
                return;
            }
#endif
        }

#if NO_THREADS
        /// <summary>The share of a frame (ms) Freshen takes for a fresh traffic where there are no threads.</summary>
        const double FRESHEN_MS = 4;
#endif

        /// <summary>A town grows from its key: on a worker thread where there are threads, else a stage a step.</summary>
        void Grow(Built b)
        {
            var (seed, p) = parseKey(b.space.townKey);
#if NO_THREADS
            b.grownFrom = GrownOf(b.space.townKey);
#else
            // Grown already (or growing) since the county started: waits for that rather than growing it twice.
            if (!grown.TryGetValue(b.space.townKey, out var g))
                grown[b.space.townKey] = g = new Lazy<(TownModel, TownWorld.Prepared)>(() =>
                {
                    var m = Generator.Generate(seed, p);
                    return (m, TownWorld.Prepared.Of(m));
                }, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
            b.thread = g.IsValueCreated ? Task.FromResult(g.Value) : Task.Run(() => g.Value);
#endif
        }

        /// <summary>A town's kept model, or one begun (grown a share at a time by whoever needs it first).</summary>
        Grown GrownOf(string key)
        {
            if (kept.TryGetValue(key, out var g)) return g;
            var (seed, p) = parseKey(key);
            g = kept[key] = new Grown();
            g.steps = GrowSteps(g, seed, p).GetEnumerator();
            return g;
        }

        static IEnumerable<string> GrowSteps(Grown g, string seed, GenParams p)
        {
            foreach (var part in Generator.GenerateSteps(seed, p, m => g.model = m)) yield return "growing " + part;
            if (g.model == null) throw new Exception("the town didn't grow");
            foreach (var part in TownWorld.Prepared.Steps(g.model, pr => g.prepared = pr)) yield return "preparing " + part;
        }

        /// <summary>A town that failed to grow ahead isn't tried again till the county is.</summary>
        readonly HashSet<string> wontGrow = new HashSet<string>();

        /// <summary>
        /// Nothing being built: a share of the next town not grown yet, so it's only its world to build when you
        /// get there. The one you're heading for first, then Porchlight (every way out of your own towns comes
        /// through it, and it's the biggest), then the nearest.
        /// </summary>
        void PreGrow(double budget)
        {
            Grown next = null;
            string nextKey = null;
            double best = double.PositiveInfinity;
            var head = Heading?.Invoke();
            var at = view.PlayerPosition is Vec2 local ? active.ToWorld(local) : new Vec2(active.x0, active.y0);
            foreach (var s in map.spaces)
            {
                if (s.kind != SpaceKind.Town || s.townKey == null || wontGrow.Contains(s.townKey)) continue;
                if (kept.TryGetValue(s.townKey, out var have) && have.Ready) continue;
                double d = s == head ? -2 : s.place == County.Place.Porchlight ? -1 : CountyMap.DistanceTo(s, at);
                if (d < best)
                {
                    best = d;
                    nextKey = s.townKey;
                }
            }
            if (nextKey == null) return;
            next = GrownOf(nextKey);
            double until = Now + budget;
            try
            {
                while (!next.Ready && Now < until)
                    if (!next.steps.MoveNext() && !next.Ready) throw new Exception("the town didn't grow");
                if (next.Ready) Log?.Invoke($"grown ahead: {map.spaces.Find(s => s.townKey == nextKey)?.name}");
            }
            catch (Exception e)
            {
                Debug.LogWarning("county: a town didn't grow: " + e.Message);
                kept.Remove(nextKey);
                wontGrow.Add(nextKey);
            }
        }

        /// <summary>How far along a space's building is (0-1): growing, then its world's parts in turn.</summary>
        static double Progress(Built b)
        {
            if (b.ready) return 1;
            if (b.world == null) return b.model == null ? 0.05 : 0.15;
            string part = (b.part ?? "").Replace(TownWorld.WAITING, "");
            if (part == "ways") return 0.995;
            int rooms = Math.Max(1, b.world.rooms.Count);
            double Through(string prefix, double from, double to, double count)
            {
                int.TryParse(part.Substring(prefix.Length), out int k);
                return from + (to - from) * Math.Min(1, (k + 1) / Math.Max(1, count));
            }
            if (part.StartsWith("furnishing")) return Through("furnishing", 0.35, 0.45, rooms / 48.0);
            if (part.StartsWith("doors")) return Through("doors", 0.45, 0.5, rooms / 64.0);
            if (part.StartsWith("interiors") && part != "interiors") return Through("interiors", 0.5, 0.7, rooms / 32.0);
            if (part.StartsWith("signs")) return Through("signs", 0.82, 0.9, Math.Max(1, b.world.signs.Count / 12.0));
            if (part.StartsWith("batching") && part != "batching") return Through("batching", 0.93, 0.99, 8);
            // Trees, lamps and the survey in several parts each: as far as the part they're in.
            switch (part.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'))
            {
                case "ground": return 0.2;
                case "water": return 0.22;
                case "roads": return 0.27;
                case "houses": return 0.35;
                case "screens": return 0.45;
                case "rooms": return 0.5;
                case "interiors": return 0.7;
                case "yards": return 0.73;
                case "trees": return 0.75;
                case "plazas": return 0.77;
                case "parks": return 0.775;
                case "parked": return 0.78;
                case "airport": return 0.781;
                case "zoo": return 0.782;
                case "ports": return 0.783;
                case "sheds": return 0.785;
                case "lamps": return 0.79;
                case "places": return 0.8;
                case "signposts": return 0.82;
                case "signs": return 0.9;
                case "dressing": return 0.915;
                case "survey": return 0.93;
                default: return 0.18;
            }
        }

        /// <summary>
        /// The jobs in hand, `budget` ms' worth between them (CountyBuild.Split); `first`, the space you're held at
        /// the edge of, all of it.
        /// </summary>
        void Step(double budget, Built first = null)
        {
            double start = Now;
            if (first != null)
            {
                Step(first, start + budget);
                return;
            }
            var (road, town) = CountyBuild.Split(budget, roadJob != null, townJob != null, roadSoon, townSoon);
            // Each in turn, then whatever's left of the frame's share (one done, or waiting on a worker thread) to the other.
            if (roadJob != null && road > 0) Step(roadJob, start + road);
            if (townJob != null) Step(townJob, start + budget);
            if (roadJob != null) Step(roadJob, start + budget);
        }

        /// <summary>A job finished (or failed): its kind's next is chosen next frame.</summary>
        void Done(Built b)
        {
            if (roadJob == b) roadJob = null;
            if (townJob == b) townJob = null;
        }

        /// <summary>A space's building, till `until` (ms), it's ready, or it's waiting on a worker thread.</summary>
        void Step(Built b, double until)
        {
            while (!b.ready && !b.failed && Now < until)
            {
                double t0 = Now;
                string phase = b.model == null ? "growing" : b.world == null ? "preparing" : b.steps != null ? null : "ways";
                try
                {
                    if (b.model == null && b.grownFrom != null)
                    {
                        var g = b.grownFrom;
                        if (!g.Ready)
                        {
                            if (!g.steps.MoveNext() && !g.Ready) throw new Exception("the town didn't grow");
                            continue;
                        }
                        b.model = g.model;
                        b.prepared = g.prepared;
                        continue;
                    }
                    if (b.model == null)
                    {
                        if (b.thread != null)
                        {
                            if (!b.thread.IsCompleted) return;
                            (b.model, b.prepared) = b.thread.Result;
                        }
                        else if (b.growing != null)
                        {
                            if (!b.growing.MoveNext() && b.model == null) throw new Exception("the town didn't grow");
                            continue;
                        }
                        else b.model = RoadSpaces.Build(map, b.space);
                        continue;
                    }
                    if (b.world == null)
                    {
                        // Its layout, street names and signposts: worked out on a worker thread where there are
                        // threads (Grow), else here a share a frame (all at once, TownWorld stalled the web build).
                        if (b.prepared == null)
                        {
                            b.preparingTown ??= TownWorld.Prepared.Steps(b.model, pr => b.prepared = pr).GetEnumerator();
                            if (b.preparingTown.MoveNext()) continue;
                            b.preparingTown = null;
                        }
                        b.world = new TownWorld(b.model, view.Library, stepwise: true, inCounty: true, prepared: b.prepared);
                        Place(b.world.root.transform, b.space.x0, b.space.y0);
                        b.steps = b.world.Build().GetEnumerator();
                        continue;
                    }
                    if (b.steps != null)
                    {
                        if (b.steps.MoveNext())
                        {
                            b.part = b.steps.Current;
                            // Waiting on a worker thread: nothing more to do this frame.
                            if (b.part.EndsWith(TownWorld.WAITING)) return;
                            continue;
                        }
                        // Built: now where you can walk, drive and fly in it, in its terms (its hills too).
                        b.steps = null;
                        b.part = "ways";
                        BeginWays(b);
                        continue;
                    }
                    if (b.preparingThread != null)
                    {
                        if (!b.preparingThread.IsCompleted) return;
                        if (b.preparingThread.IsFaulted) throw b.preparingThread.Exception;
                        b.preparingThread = null;
                        b.preparing = null;
                    }
                    else if (b.preparing != null)
                    {
                        if (b.preparing.MoveNext()) continue;
                        b.preparing = null;
                    }
                    // A town: its street life too (its traffic, then its cars, signs and stalls a few a step), so
                    // driving in only hands it over.
                    if (b.space.kind == SpaceKind.Town && b.streets == null)
                    {
                        b.part = "traffic";
                        b.streets = new StreetLife();
                        if (b.traffic == null) BeginTraffic(b);
                        continue;
                    }
                    if (b.streets != null && !b.streets.Made)
                    {
                        if (b.streets.fleet == null && b.streets.traffic == null)
                        {
#if NO_THREADS
                            // A part at a time: in one go, Bransel's was 0.6 s and 260 MB of garbage in a frame. Not
                            // started: whoever runs it warms it a share a frame (ExploreView, Lean.WarmByFrame).
                            var bt = b;
                            bt.makingTraffic ??= StreetLife.NewTrafficSteps(bt.model, bt.world.layout, t => bt.streets.traffic = t).GetEnumerator();
                            if (bt.makingTraffic.MoveNext())
                            {
                                b.part = "traffic " + bt.makingTraffic.Current;
                                continue;
                            }
                            bt.makingTraffic = null;
                            b.streets.started = false;
                            b.trafficAt = Now;
#else
                            if (!TakeTraffic(b)) return;
#endif
                            b.part = "street life";
                            b.streets.BeginMaking(b.model, view.Library, b.world.root.transform);
                            continue;
                        }
                        if (b.streets.Step())
                        {
                            b.part = "street life " + b.streets.Current;
                            continue;
                        }
                        continue;
                    }
                    b.ready = true;
                    Done(b);
                    Log?.Invoke($"built {b.space.name ?? b.space.kind.ToString()} in {(Now - b.startedAt) / 1000:0.0} s ({b.work:0} ms of work), the longest step {b.longest:0} ms ({b.longestAt}); by part: {string.Join(", ", b.byPart.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key} {kv.Value:0}"))}; {(b.world != null ? $"{b.world.rooms.Count} rooms, {b.world.root.GetComponentsInChildren<Transform>(true).Length} objects, {b.world.root.GetComponentsInChildren<MeshFilter>(true).Length} mesh filters" : "")}");
                }
                catch (Exception err)
                {
                    // Which space and which part: the web build's exceptions come with no stack to say.
                    Debug.LogError($"county: {b.space.name ?? b.space.kind.ToString()} didn't build ({phase ?? b.part}): {err.GetType().Name}: {err.Message}");
                    Debug.LogException(err);
                    if (b.grownFrom != null && !b.grownFrom.Ready) kept.Remove(b.space.townKey);
                    b.world?.Dispose();
                    b.world = null;
                    b.failed = true;
                    b.failedAt = Now;
                    Done(b);
                }
                finally
                {
                    double ms = Now - t0;
                    b.work += ms;
                    if (ms > 20) Log?.Invoke($"slow step: {b.space.name ?? b.space.kind.ToString()} {phase ?? b.part}{(phase == "ways" ? " " + b.preparing?.Current : phase == "growing" && b.grownFrom != null && !b.grownFrom.Ready ? " " + b.grownFrom.steps.Current : "")} {ms:0} ms");
                    if (Log != null)
                    {
                        string k = (phase ?? b.part ?? "?").Replace(TownWorld.WAITING, "").TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
                        b.byPart[k] = (b.byPart.TryGetValue(k, out var had) ? had : 0) + ms;
                    }
                    if (ms > b.longest)
                    {
                        b.longest = ms;
                        b.longestAt = phase ?? b.part;
                    }
                }
            }
        }

        /// <summary>Into the next space: the view moves into it, and every built space shifts so nothing on screen moves.</summary>
        void Switch(Built next)
        {
            double dx = next.space.x0 - active.x0, dy = next.space.y0 - active.y0;
            // The new space is the one you're in before the view takes it on: its walk mask and sky floor
            // ask the county's hills (view.Rise) in its terms. Set after, they were asked where the space
            // you'd left lies, so a town driven into was mostly "hillside": lots and building floors closed,
            // only the paved streets walkable, and no way into any building on foot.
            double t0 = Now;
            var left = built.TryGetValue(active.id, out var was) ? was : null;
#if !NO_THREADS
            // Its fresh traffic still being made: waited for (sooner than making another).
            if (next.streets != null && next.streets.Made && next.streets.traffic == null && next.traffic != null)
            {
                var task = next.traffic;
                next.traffic = null;
                try
                {
                    next.streets.traffic = task.Result;
                    next.streets.started = true;
                }
                catch (Exception e) { Debug.LogException(e); }
            }
#endif
#if NO_THREADS
            // Its fresh traffic still being made (you turned back quickly): finished now, from where it got to.
            if (next.makingTraffic != null && next.streets != null && next.streets.Made && next.streets.traffic == null)
            {
                while (next.makingTraffic.MoveNext()) { }
                next.makingTraffic = null;
            }
#endif
            active = next.space;
            var streets = view.SwitchSpace(next.world, dx, dy, WaysOf(next), next.streets != null && next.streets.Made ? next.streets : null);
            // The town you've left keeps its street life for coming back (a fresh traffic's made for it: Freshen).
            if (streets != null)
            {
                if (left != null && left.world != null && left.space.kind == SpaceKind.Town) left.streets = streets;
                else streets.Dispose();
            }
            double t1 = Now;
            foreach (var b in built.Values)
                if (b.world != null) Place(b.world.root.transform, b.space.x0, b.space.y0);
            Place(countryside.transform, 0, 0);
            double t2 = Now;
            Frame?.Refresh();
            OnSpace?.Invoke(active, active.kind == SpaceKind.Town ? next.model : null);
            double t3 = Now;
            if (t3 - t0 > 20) Log?.Invoke($"slow step: into {active.name ?? active.kind.ToString()} {t3 - t0:0} ms (the view {t1 - t0:0}, moving the spaces {t2 - t1:0}, the rest {t3 - t2:0})");
        }

        /// <summary>
        /// The fields between the towns: one ground over the whole county, lower than the towns' (with
        /// holes where the towns and plots are, so their lakes and rivers show), the highways laid on it.
        /// </summary>
        GameObject Countryside()
        {
            const double MARGIN = 1200;
            double x0 = double.PositiveInfinity, y0 = double.PositiveInfinity, x1 = double.NegativeInfinity, y1 = double.NegativeInfinity;
            var holes = new List<Space>();
            foreach (var s in map.spaces)
            {
                x0 = Math.Min(x0, s.x0); y0 = Math.Min(y0, s.y0);
                x1 = Math.Max(x1, s.x0 + s.width); y1 = Math.Max(y1, s.y0 + s.height);
                // Its towns, junction and plots draw all their own ground; a highway or a station leaves its edges to it.
                if (s.kind != SpaceKind.Highway && s.kind != SpaceKind.Station) holes.Add(s);
            }
            x0 -= MARGIN; y0 -= MARGIN; x1 += MARGIN; y1 += MARGIN;
            // Cut the county into a grid along every hole's edges; every cell no hole covers is ground.
            var xs = new SortedSet<double> { x0, x1 };
            var ys = new SortedSet<double> { y0, y1 };
            foreach (var s in holes)
            {
                xs.Add(s.x0); xs.Add(s.x0 + s.width);
                ys.Add(s.y0); ys.Add(s.y0 + s.height);
            }
            var xl = new List<double>(xs);
            var yl = new List<double>(ys);
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int j = 0; j + 1 < yl.Count; j++)
                for (int i = 0; i + 1 < xl.Count; i++)
                {
                    double cx = (xl[i] + xl[i + 1]) / 2, cy = (yl[j] + yl[j + 1]) / 2;
                    bool hole = false;
                    foreach (var s in holes) if (s.Contains(cx, cy)) hole = true;
                    if (hole) continue;
                    int v = verts.Count;
                    verts.Add(Coords.Map(xl[i], yl[j], COUNTRY_Y));
                    verts.Add(Coords.Map(xl[i + 1], yl[j], COUNTRY_Y));
                    verts.Add(Coords.Map(xl[i + 1], yl[j + 1], COUNTRY_Y));
                    verts.Add(Coords.Map(xl[i], yl[j + 1], COUNTRY_Y));
                    // Wound to face up (as MeshBuilder.Rect is): the other way round, it's seen only from below, and from above
                    // there's no ground at all, the sky showing through.
                    tris.AddRange(new[] { v, v + 1, v + 2, v, v + 2, v + 3 });
                }
            var mesh = new Mesh { name = "countryside", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var go = new GameObject("countryside");
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = Materials.Lit(GRASS);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // Under everything, a field reaching far past the county, a little lower than any ground: wherever nothing
            // else draws the ground (a gap at a space's edge, under a bridge, a plot or the junction with nothing on it),
            // it's grass you see, not the sky through a hole.
            {
                const double FAR = 6000;
                float under = COUNTRY_Y - 0.3f;
                var m = new Mesh { name = "under-field" };
                m.SetVertices(new List<Vector3>
                {
                    Coords.Map(x0 - FAR, y0 - FAR, under), Coords.Map(x1 + FAR, y0 - FAR, under),
                    Coords.Map(x1 + FAR, y1 + FAR, under), Coords.Map(x0 - FAR, y1 + FAR, under),
                });
                m.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
                m.RecalculateNormals();
                m.RecalculateBounds();
                var field = new GameObject("under-field");
                field.transform.SetParent(go.transform, false);
                field.AddComponent<MeshFilter>().sharedMesh = m;
                var fr = field.AddComponent<MeshRenderer>();
                fr.sharedMaterial = r.sharedMaterial;
                fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            // Under each hole, a plain field while what's there isn't built (a town too far off, or past the
            // MAX_TOWNS), so the far towns are grass in the haze rather than holes through to the sky.
            foreach (var s in holes)
            {
                var m = new Mesh { name = "stand-in" };
                m.SetVertices(new List<Vector3>
                {
                    Coords.Map(s.x0, s.y0, COUNTRY_Y), Coords.Map(s.x0 + s.width, s.y0, COUNTRY_Y),
                    Coords.Map(s.x0 + s.width, s.y0 + s.height, COUNTRY_Y), Coords.Map(s.x0, s.y0 + s.height, COUNTRY_Y),
                });
                m.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
                m.RecalculateNormals();
                m.RecalculateBounds();
                var field = new GameObject("stand-in " + (s.name ?? s.kind.ToString()));
                field.transform.SetParent(go.transform, false);
                field.AddComponent<MeshFilter>().sharedMesh = m;
                var fr = field.AddComponent<MeshRenderer>();
                fr.sharedMaterial = r.sharedMaterial;
                fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                standIns.Add((s, field));
            }
            return go;
        }

        /// <summary>The holes' stand-in fields (Countryside), each shown till its space is built and ready.</summary>
        readonly List<(Space s, GameObject field)> standIns = new List<(Space, GameObject)>();

        void StandIns()
        {
            foreach (var (s, field) in standIns)
            {
                bool shown = !(built.TryGetValue(s.id, out var b) && b.ready && b.world != null);
                if (field.activeSelf != shown) field.SetActive(shown);
            }
        }

        // The way to each station ------------------------------------------------------------------

        /// <summary>Its paving's width (tiles), its kerbs' width, and how high each stands (over the station's ground at 0).</summary>
        const double FOOTWAY = 1.1, KERB_W = 0.08, PAVE_Y = 0.025, KERB_Y = 0.06, VERGE = 0.35;
        /// <summary>A lamp every so far along it (tiles), as tall and reaching as far as a town's (TownWorld).</summary>
        const double LAMP_EVERY = 7, LAMP_H = 0.95, LAMP_REACH = 0.3;
        /// <summary>The paved square at the foot of the crossing: half as long as it's across the boards' way, and how far out.</summary>
        const double APRON_HALF = 1.4, APRON_OUT = 1.8;
        /// <summary>The colours of a town's sidewalks (TownWorld's C), so the way up to a station looks like its town's.</summary>
        const int SLABS = 0xdedbd0, JOINT = 0xa9a9b8, KERB = 0xeceef4, EDGING = 0xa8adc0, APRON = 0xc9c3b4, VERGE_C = 0x7fb956,
            POST = 0x3b3f47, HEAD = 0x2b2e33, BULB = 0xfff1d0, BULB_GLOW = 0xffd890, BAND = 0xe8e2d0, TACTILE = 0xe8c547, BOARDS_TOP = 0x8b6b45;
        readonly Palette wayPalette = new Palette();
        readonly List<Mesh> wayMeshes = new List<Mesh>();

        /// <summary>
        /// The path from each station's town to its platform (RoadSpaces.StationPath), drawn as its town's sidewalks are:
        /// slabs between kerbs and a mown verge, lamps along it, bollards where it leaves the town, and a paved square at
        /// the foot of the crossing, with a ramp up onto the boards and a warning strip before them. On the countryside
        /// (which moves with the county), so it's there whether the station's own ground is built yet or not.
        /// </summary>
        void StationWays(Transform parent)
        {
            foreach (var s in map.spaces)
            {
                if (s.kind != SpaceKind.Station) continue;
                try
                {
                    var st = map.StationOf(s);
                    var local = RoadSpaces.StationPath(map, s);
                    if (st == null || local == null) continue;
                    var b = new MeshBuilder(wayPalette);
                    StationWay(b, st, local.Select(s.ToWorld).ToList());
                    if (b.Empty) continue;
                    wayMeshes.Add(b.Build($"{s.name} way", parent, true).GetComponent<MeshFilter>().sharedMesh);
                }
                catch (Exception e) { Debug.LogWarning($"county: no way drawn to {s.name}: {e.Message}"); }
            }
        }

        static void StationWay(MeshBuilder b, Porchlight.Rail.RailStation st, List<Vec2> way)
        {
            // The crossing's foot, and its boards (Trains: from the platform out to the foot, CROSSING wide along it).
            double h = Porchlight.Rail.RailLine.PLATFORM / 2, cross = Porchlight.Rail.RailRide.CROSSING;
            int town = Porchlight.Rail.RailRide.TownEnd(st);
            double ct = town * (h - cross / 2), footL = Porchlight.Rail.RailRide.CROSSING_OUT + 0.6;
            Vec2 By(double t, double l) => Porchlight.Rail.RailRide.By(st, t, l);
            var outward = Unit(Geo.Sub(By(ct, 1), By(ct, 0)));

            // The way starts at the town's edge and ends at the foot: it stops at the square's far edge instead.
            var foot = way[way.Count - 1];
            if (way.Count >= 2 && Geo.Dist(way[way.Count - 2], foot) > APRON_OUT + 0.5)
                way[way.Count - 1] = Geo.Add(foot, Geo.Scale(Unit(Geo.Sub(way[way.Count - 2], foot)), APRON_OUT));

            double half = FOOTWAY / 2;
            // Verge, slabs and their joints.
            Band(b, way, -half - KERB_W - VERGE, half + KERB_W + VERGE, 0.01, VERGE_C);
            Band(b, way, -half, half, PAVE_Y, SLABS);
            for (int k = 1; k < way.Count; k++)
            {
                var a = way[k - 1];
                var d = Geo.Sub(way[k], a);
                double len = Numbers.Hypot(d.x, d.y);
                if (len < 1e-6) continue;
                var u = Geo.Scale(d, 1 / len);
                var n = new Vec2(-u.y, u.x);
                double from = k > 1 ? half : 0.5, to = len - (k + 1 < way.Count ? half : 0.3);
                for (double t = from; t < to; t += 0.55)
                {
                    var c = Geo.Add(a, Geo.Scale(u, t));
                    b.Quad(V(Geo.Add(c, Geo.Scale(n, -half)), -0.012, u, PAVE_Y + 0.002), V(Geo.Add(c, Geo.Scale(n, -half)), 0.012, u, PAVE_Y + 0.002),
                        V(Geo.Add(c, Geo.Scale(n, half)), 0.012, u, PAVE_Y + 0.002), V(Geo.Add(c, Geo.Scale(n, half)), -0.012, u, PAVE_Y + 0.002), JOINT);
                }
            }
            // Kerbs either side, their outer edging a shade darker.
            Kerb(b, way, half, half + KERB_W);
            Kerb(b, way, -half, -half - KERB_W);

            // Lamps along it, from one side then the other, clear of its bends and of either end.
            double run = 0, side = 1;
            for (int k = 1; k < way.Count; k++)
            {
                var a = way[k - 1];
                var d = Geo.Sub(way[k], a);
                double len = Numbers.Hypot(d.x, d.y);
                if (len < 1e-6) continue;
                var u = Geo.Scale(d, 1 / len);
                var n = new Vec2(-u.y, u.x);
                // At 2.5 tiles along the whole way, then every LAMP_EVERY.
                for (double t = 2.5 + Math.Max(0, Math.Ceiling((run - 2.5) / LAMP_EVERY)) * LAMP_EVERY - run; t < len; t += LAMP_EVERY)
                {
                    bool nearBend = (k > 1 && t < 1.2) || (k + 1 < way.Count && len - t < 1.2) || (k + 1 == way.Count && len - t < 1.5);
                    if (!nearBend) Lamp(b, Geo.Add(a, Geo.Scale(u, t)), Geo.Scale(n, side), u);
                    side = -side;
                }
                run += len;
            }

            // Bollards across its end at the town's edge, so it's plainly a way on foot.
            {
                var u = Unit(Geo.Sub(way[1], way[0]));
                var n = new Vec2(-u.y, u.x);
                var e = Geo.Add(way[0], Geo.Scale(u, 0.6));
                foreach (double o in new[] { -0.38, 0.0, 0.38 }) Bollard(b, Geo.Add(e, Geo.Scale(n, o)), u);
            }

            // The square at the crossing's foot: slabs, kerbed round but where the way comes in and where the boards meet it.
            var sq = new List<Vec2> { By(ct - APRON_HALF, footL), By(ct + APRON_HALF, footL), By(ct + APRON_HALF, footL + APRON_OUT), By(ct - APRON_HALF, footL + APRON_OUT) };
            b.Flat(sq, PAVE_Y + 0.003, APRON);
            double c0 = ct - cross / 2, c1 = ct + cross / 2;
            // Its kerb: the two ends, and along the far side and the near side either side of the gaps.
            Kerb(b, new List<Vec2> { By(ct - APRON_HALF, footL), By(ct - APRON_HALF, footL + APRON_OUT) }, 0, -KERB_W * town);
            Kerb(b, new List<Vec2> { By(ct + APRON_HALF, footL), By(ct + APRON_HALF, footL + APRON_OUT) }, 0, KERB_W * town);
            void Edge(double t0, double t1, double l, double o)
            {
                if (t1 - t0 > 0.05) Kerb(b, new List<Vec2> { By(t0, l), By(t1, l) }, 0, o);
            }
            // (Which way is out from a run along it depends on how By's axes turn: measured, not assumed.)
            var along = Unit(Geo.Sub(By(1, footL), By(0, footL)));
            double outSign = Math.Sign(Geo.Dot(new Vec2(-along.y, along.x), outward));
            Edge(ct - APRON_HALF, ct - half - KERB_W, footL + APRON_OUT, KERB_W * outSign);
            Edge(ct + half + KERB_W, ct + APRON_HALF, footL + APRON_OUT, KERB_W * outSign);
            Edge(ct - APRON_HALF, c0, footL, -KERB_W * outSign);
            Edge(c1, ct + APRON_HALF, footL, -KERB_W * outSign);
            // A ramp up onto the boards (they stand 0.08 high), and a warning strip before it.
            b.Quad(V3Of(By(c0, footL), 0.08), V3Of(By(c1, footL), 0.08), V3Of(By(c1, footL + 0.45), PAVE_Y + 0.004), V3Of(By(c0, footL + 0.45), PAVE_Y + 0.004), BOARDS_TOP);
            b.Flat(new List<Vec2> { By(c0, footL + 0.5), By(c1, footL + 0.5), By(c1, footL + 0.75), By(c0, footL + 0.75) }, PAVE_Y + 0.005, TACTILE);
            // A bollard at each corner of the square on the way's side.
            Bollard(b, By(ct - APRON_HALF + 0.2, footL + APRON_OUT - 0.2), outward);
            Bollard(b, By(ct + APRON_HALF - 0.2, footL + APRON_OUT - 0.2), outward);
            // A lamp over the square, so the crossing's lit at night.
            Lamp(b, By(ct - APRON_HALF - 0.15, footL + 0.9), along, outward);
        }

        static Vec2 Unit(Vec2 d)
        {
            double l = Numbers.Hypot(d.x, d.y);
            return l < 1e-9 ? new Vec2(1, 0) : Geo.Scale(d, 1 / l);
        }

        static V3 V3Of(Vec2 p, double h) => new V3(p.x, h, p.y);

        /// <summary>A point `t` along `u` from `p`, at height `hh`.</summary>
        static V3 V(Vec2 p, double t, Vec2 u, double hh) => new V3(p.x + u.x * t, hh, p.y + u.y * t);

        /// <summary>A polyline moved sideways by `o` (left of its way, + ), its bends mitred so the two sides stay parallel.</summary>
        static List<Vec2> Offset(List<Vec2> pts, double o)
        {
            Vec2 Nrm(Vec2 a, Vec2 c)
            {
                var u = Unit(Geo.Sub(c, a));
                return new Vec2(-u.y, u.x);
            }
            var r = new List<Vec2>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                Vec2 n;
                if (i == 0) n = Nrm(pts[0], pts[1]);
                else if (i == pts.Count - 1) n = Nrm(pts[i - 1], pts[i]);
                else
                {
                    var n0 = Nrm(pts[i - 1], pts[i]);
                    var n1 = Nrm(pts[i], pts[i + 1]);
                    var m = Unit(new Vec2(n0.x + n1.x, n0.y + n1.y));
                    double c = Math.Sqrt(Math.Max(0.1, (1 + n0.x * n1.x + n0.y * n1.y) / 2));
                    n = Geo.Scale(m, 1 / c);
                }
                r.Add(new Vec2(pts[i].x + n.x * o, pts[i].y + n.y * o));
            }
            return r;
        }

        /// <summary>A flat band along a polyline between two sideways offsets, at height `hh`.</summary>
        static void Band(MeshBuilder b, List<Vec2> pts, double o0, double o1, double hh, int color)
        {
            var a = Offset(pts, o0);
            var c = Offset(pts, o1);
            for (int k = 1; k < pts.Count; k++) b.Quad(V3Of(a[k - 1], hh), V3Of(a[k], hh), V3Of(c[k], hh), V3Of(c[k - 1], hh), color);
        }

        /// <summary>A kerb stone along a polyline from offset `inner` (the paving's edge) out to `outer`: its top, and its faces down to each side.</summary>
        static void Kerb(MeshBuilder b, List<Vec2> pts, double inner, double outer)
        {
            var a = Offset(pts, inner);
            var c = Offset(pts, outer);
            for (int k = 1; k < pts.Count; k++)
            {
                b.Quad(V3Of(a[k - 1], KERB_Y), V3Of(a[k], KERB_Y), V3Of(c[k], KERB_Y), V3Of(c[k - 1], KERB_Y), KERB);
                var o = Geo.Sub(c[k - 1], a[k - 1]);
                b.Quad(V3Of(a[k - 1], PAVE_Y), V3Of(a[k], PAVE_Y), V3Of(a[k], KERB_Y), V3Of(a[k - 1], KERB_Y), KERB, new V3(-o.x, 0, -o.y));
                b.Quad(V3Of(c[k - 1], COUNTRY_Y), V3Of(c[k], COUNTRY_Y), V3Of(c[k], KERB_Y), V3Of(c[k - 1], KERB_Y), EDGING, new V3(o.x, 0, o.y));
            }
        }

        /// <summary>A box turned to `u` (its half-lengths along `u` and across it), from h0 up to h1.</summary>
        static void Turned(MeshBuilder b, Vec2 c, Vec2 u, double hu, double hv, double h0, double h1, int color, int top = 0, int glow = 0)
        {
            var n = new Vec2(-u.y, u.x);
            Vec2 P(double su, double sv) => new Vec2(c.x + u.x * hu * su + n.x * hv * sv, c.y + u.y * hu * su + n.y * hv * sv);
            Vec2 p0 = P(-1, -1), p1 = P(1, -1), p2 = P(1, 1), p3 = P(-1, 1);
            b.Quad(V3Of(p0, h1), V3Of(p1, h1), V3Of(p2, h1), V3Of(p3, h1), top != 0 ? top : color);
            b.Quad(V3Of(p0, h0), V3Of(p1, h0), V3Of(p1, h1), V3Of(p0, h1), color, new V3(-n.x, 0, -n.y), glow);
            b.Quad(V3Of(p1, h0), V3Of(p2, h0), V3Of(p2, h1), V3Of(p1, h1), color, new V3(u.x, 0, u.y), glow);
            b.Quad(V3Of(p2, h0), V3Of(p3, h0), V3Of(p3, h1), V3Of(p2, h1), color, new V3(n.x, 0, n.y), glow);
            b.Quad(V3Of(p3, h0), V3Of(p0, h0), V3Of(p0, h1), V3Of(p3, h1), color, new V3(-u.x, 0, -u.y), glow);
        }

        /// <summary>A street lamp beside the way at `at`: its post out to `side` (a unit vector) past the kerb, its arm and head back over the slabs.</summary>
        static void Lamp(MeshBuilder b, Vec2 at, Vec2 side, Vec2 u)
        {
            var foot = Geo.Add(at, Geo.Scale(side, FOOTWAY / 2 + KERB_W + 0.14));
            Turned(b, foot, u, 0.045, 0.045, 0, LAMP_H, POST);
            var inward = Geo.Scale(side, -1);
            var mid = Geo.Add(foot, Geo.Scale(inward, LAMP_REACH / 2));
            Turned(b, mid, inward, LAMP_REACH / 2, 0.02, LAMP_H - 0.03, LAMP_H, POST);
            var head = Geo.Add(foot, Geo.Scale(inward, LAMP_REACH));
            Turned(b, head, inward, 0.09, 0.055, LAMP_H - 0.06, LAMP_H + 0.01, HEAD);
            // Its lamp, underneath: lit at night.
            var n = new Vec2(-inward.y, inward.x);
            Vec2 Q(double su, double sv) => new Vec2(head.x + inward.x * 0.07 * su + n.x * 0.04 * sv, head.y + inward.y * 0.07 * su + n.y * 0.04 * sv);
            b.Quad(V3Of(Q(-1, -1), LAMP_H - 0.062), V3Of(Q(1, -1), LAMP_H - 0.062), V3Of(Q(1, 1), LAMP_H - 0.062), V3Of(Q(-1, 1), LAMP_H - 0.062), BULB, new V3(0, -1, 0), BULB_GLOW);
        }

        static void Bollard(MeshBuilder b, Vec2 at, Vec2 u)
        {
            Turned(b, at, u, 0.045, 0.045, 0, 0.26, POST);
            Turned(b, at, u, 0.05, 0.05, 0.18, 0.21, BAND);
        }

        /// <summary>The hills' mesh is cut into squares of this many grid cells, so the ones out of view aren't drawn.</summary>
        const int HILL_CHUNK = 48;
        /// <summary>The hills stand this much over the flat ground where they meet it (tiles): enough that the two never flicker through each other, even far off.</summary>
        const float HILL_LIFT = 0.02f;

        /// <summary>
        /// The hills (CountyTerrain) over the countryside, in squares: just a hair over the flat ground
        /// where they meet it, so the two never flicker through each other.
        /// </summary>
        void Hills(Transform parent)
        {
            var t = Terrain;
            var material = Materials.Lit(GRASS);
            for (int cj = 0; cj < t.ny - 1; cj += HILL_CHUNK)
                for (int ci = 0; ci < t.nx - 1; ci += HILL_CHUNK)
                {
                    int w = Math.Min(HILL_CHUNK, t.nx - 1 - ci), h = Math.Min(HILL_CHUNK, t.ny - 1 - cj);
                    var verts = new List<Vector3>((w + 1) * (h + 1));
                    for (int j = 0; j <= h; j++)
                        for (int i = 0; i <= w; i++)
                        {
                            double x = t.x0 + (ci + i) * CountyTerrain.CELL, y = t.y0 + (cj + j) * CountyTerrain.CELL;
                            verts.Add(Coords.Map(x, y, COUNTRY_Y + HILL_LIFT + t.At(ci + i, cj + j)));
                        }
                    var tris = new List<int>();
                    for (int j = 0; j < h; j++)
                        for (int i = 0; i < w; i++)
                        {
                            float top = Math.Max(Math.Max(t.At(ci + i, cj + j), t.At(ci + i + 1, cj + j)), Math.Max(t.At(ci + i, cj + j + 1), t.At(ci + i + 1, cj + j + 1)));
                            if (top <= 0) continue;
                            int v = j * (w + 1) + i;
                            tris.AddRange(new[] { v, v + 1, v + w + 1, v + 1, v + w + 2, v + w + 1 });
                        }
                    if (tris.Count == 0) continue;
                    var mesh = new Mesh { name = "hills" };
                    mesh.SetVertices(verts);
                    mesh.SetTriangles(tris, 0);
                    mesh.RecalculateNormals();
                    mesh.RecalculateBounds();
                    var go = new GameObject("hills");
                    go.transform.SetParent(parent, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterial = material;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
        }

        // Rooms -----------------------------------------------------------------------------------

        /// <summary>The room for where you are (its town's key, or the north room's), and its size for joining.</summary>
        TownKey KeyOf(string room)
        {
            foreach (var s in map.spaces)
                if (s.kind == SpaceKind.Town && s.townKey == room) return new TownKey { key = room, width = s.width, height = s.height };
            return new TownKey { key = room, width = CountyMap.JUNCTION, height = CountyMap.JUNCTION };
        }

        /// <summary>Into the room of the space you're in (on arriving in the county: its town's).</summary>
        public void EnterRoom() => Net?.Enter(KeyOf(map.RoomOf(active)));

        void Rooms(Vec2 at)
        {
            if (Net == null || Net.RoomKey == null || !double.IsFinite(at.x) || !double.IsFinite(at.y)) return;
            string want = map.RoomAt(at);
            if (want != wantRoom)
            {
                wantRoom = want;
                wantSince = Now;
            }
            // Aboard a train there's no turning back over the line: into the next room at once.
            if (want == Net.RoomKey || Now - wantSince < (Trains?.Aboard == true ? 0 : ROOM_SETTLE_MS)) return;
            EnterRoomAt(want, at);
        }

        /// <summary>Over into this room's ground: there, carrying on from here (world tiles; in its terms).</summary>
        void EnterRoomAt(string want, Vec2 at)
        {
            var o = map.RoomOrigin(want);
            var s = view.GetLocalState();
            double height = s?.y ?? 0, yaw = s?.yaw ?? 0;
            Net.Enter(KeyOf(want), new[] { at.x - o.x, height, at.y - o.y, yaw });
            Frame?.Refresh();
        }

        /// <summary>From the room's terms to the space you're in: add this (tiles).</summary>
        public Vec2 RoomToView(string room)
        {
            var o = map.RoomOrigin(room ?? map.RoomOf(active));
            return new Vec2(o.x - active.x0, o.y - active.y0);
        }

        /// <summary>The space you're in is the room's own town (so its traffic, townsfolk and parked cars are the room's).</summary>
        public bool InRoomTown(string room) => active.kind == SpaceKind.Town && room == active.townKey;
    }

    /// <summary>
    /// The network's view of the game, in the room's terms: positions go out less, and come in plus,
    /// the corner of the room's town as seen from the space you're in; and the room's town's traffic,
    /// townsfolk and cars are only shared while you're in that town. Outside the county, as it is.
    /// </summary>
    public sealed class NetFrame : INetHost
    {
        readonly ExploreView view;
        public CountyDrive county;
        public Func<string> Room;
        bool roomHost = true;

        public NetFrame(ExploreView view) => this.view = view;

        Vec2 Shift => county?.RoomToView(Room?.Invoke()) ?? new Vec2(0, 0);
        bool Shared => county == null || county.InRoomTown(Room?.Invoke());

        /// <summary>The space you're in has changed (or the room): who runs its traffic.</summary>
        public void Refresh() => view.SetHost(roomHost || !Shared);

        /// <summary>A spot in the space you're in, in the room's terms (a minimap jump).</summary>
        public (double x, double z) ToRoom(double x, double z)
        {
            var o = Shift;
            return (x - o.x, z - o.y);
        }

        public LocalState? GetLocalState()
        {
            var s = view.GetLocalState();
            if (s == null) return null;
            var o = Shift;
            var v = s.Value;
            v.x -= o.x;
            v.z -= o.y;
            return v;
        }

        public void ApplySpawn(double[] at, string look)
        {
            if (at != null)
            {
                var o = Shift;
                at = new[] { at[0] + o.x, at[1] + o.y, at[2] };
            }
            view.ApplySpawn(at, look);
        }

        public void PlacePlayer(double x, double z, bool teleported)
        {
            var o = Shift;
            view.PlacePlayer(x + o.x, z + o.y, teleported);
        }

        public void SyncRemotes(List<RemoteState> players, string me)
        {
            var o = Shift;
            if (o.x != 0 || o.y != 0)
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    p.x += o.x;
                    p.z += o.y;
                    if (!string.IsNullOrEmpty(p.company)) p.company = Porchlight.Explore.Company.Encode(ShiftCompany(Porchlight.Explore.Company.Parse(p.company), o.x, o.y));
                    players[i] = p;
                }
            // The room's townsfolk are only the room town's: out of it, nobody's in anyone's company here.
            if (!Shared) foreach (var p in players) p.company = "";
            view.SyncRemotes(players, me);
        }

        /// <summary>Your company, in the room's terms: only while you're in its town (its townsfolk are the room's).</summary>
        public List<Porchlight.Explore.CompanyEntry> CompanyNow()
        {
            if (!Shared) return new List<Porchlight.Explore.CompanyEntry>();
            var o = Shift;
            return ShiftCompany(view.CompanyNow(), -o.x, -o.y);
        }

        static List<Porchlight.Explore.CompanyEntry> ShiftCompany(List<Porchlight.Explore.CompanyEntry> list, double dx, double dy)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                e.x += dx;
                e.y += dy;
                list[i] = e;
            }
            return list;
        }

        public void ClearRemotes() => view.ClearRemotes();

        public void SetOthers(List<OtherPlayer> others)
        {
            var o = Shift;
            for (int i = 0; i < others.Count; i++)
            {
                var p = others[i];
                p.x += o.x;
                p.y += o.y;
                others[i] = p;
            }
            view.SetOthers(others);
        }

        public void Notify(string text) => view.Notify(text);

        public void SetHost(bool host)
        {
            roomHost = host;
            Refresh();
        }

        public WorldState? World() => Shared ? view.World() : null;

        public void ApplyWorld(byte[] cars, byte[] people, List<string> looks)
        {
            if (Shared) view.ApplyWorld(cars, people, looks);
        }

        public bool ApplyWorldDelta(byte[] delta) => !Shared || view.ApplyWorldDelta(delta);

        public void SetTaken(string list)
        {
            if (Shared) view.SetTaken(list);
        }

        public void SetTownNight(bool on) => view.SetTownNight(on);

        public void SyncParked(List<RemoteParked> cars, string me)
        {
            var o = Shift;
            for (int i = 0; i < cars.Count; i++)
            {
                var c = cars[i];
                c.x += o.x;
                c.y += o.y;
                cars[i] = c;
            }
            view.SyncParked(cars, me);
        }

        public void SyncPicnics(List<PicnicSpot> picnics)
        {
            var o = Shift;
            for (int i = 0; i < picnics.Count; i++)
            {
                var p = picnics[i];
                p.x += o.x;
                p.y += o.y;
                picnics[i] = p;
            }
            view.SyncPicnics(picnics);
        }

        public void SetOwnAct(string act) => view.SetOwnAct(act);

        public void Asked(string from, string name, string kind) => view.Asked(from, name, kind);

        public void Answered(string by, string name, string kind, bool yes) => view.Answered(by, name, kind, yes);

        public ParkedState OwnCar()
        {
            var c = view.OwnCar();
            var o = Shift;
            c.x -= o.x;
            c.z -= o.y;
            return c;
        }
    }
}

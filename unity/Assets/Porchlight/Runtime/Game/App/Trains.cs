// The railway in the game: the County Loop and your own line (the Home Line, round
// your own towns, timed to meet it at the North junction), their track, bridges
// and platforms drawn over the countryside, each line's two trains drawn where
// its timetable says they are this
// moment (Shared/Rail/Timetable), and riding them (Shared/Rail/RailRide):
// getting on through an open door at a station, walking about aboard while the
// view goes by, and off at the next. See docs/trains.md.
//
// Everything here hangs off the countryside's ground (CountyDrive), which sits
// at the county's corner as seen from the space you're in, so it's all placed in
// world tiles and moves with the county as you go from space to space.
//
// The digital boards (what they say: Shared/Rail/RailBoards): a gantry over
// each end of every platform, both faces saying where you are, the time, and
// when each train's next in and where it's going on to; and over each gangway
// aboard, the stops ahead and how long to each.
//
// Nothing about the trains is sent: every client works them out from the clock.
// A rider's moves say they're aboard ("train:g:u:v", g across both lines) so the room lets them go
// faster than a car, held to the line instead (server/src/rail.ts).

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.County;
using Porchlight.Explore;
using Porchlight.Rail;
using Porchlight.Rendering;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using Space = Porchlight.County.Space;

namespace Porchlight.App
{
    public sealed partial class Trains
    {
        /// <summary>How high a carriage's floor is over its rails (tiles), and its walls and roof.</summary>
        const double FLOOR = 0.14, SILL = 0.42, LINTEL = 0.74, EAVES = 0.92, ROOF = 1.0;
        /// <summary>The track's parts: ballast's width, the rails' gauge (1.435 m) and how high they stand, sleepers' spacing.</summary>
        const double BALLAST = 1.9, BALLAST_TOP = 1.3, GAUGE = 0.36, RAIL = 0.05, SLEEPERS = 0.6;
        /// <summary>The ballast's top, and the sleepers' tops, over the line's level (tiles).</summary>
        const double BED = 0.03, SLEEPER_TOP = 0.055;
        /// <summary>The overhead line: the contact wire's height over the rails, masts this far apart and this far out from the middle, the wire drawn in pieces this long.</summary>
        const double WIRE = ROOF + 0.3, MASTS = 30, MAST_OUT = RailLine.TRACK + 1.2, WIRE_STEP = 5;
        /// <summary>The track's drawn in pieces this long (tiles), so those out of view aren't drawn.</summary>
        const double CHUNK = 120;
        /// <summary>How far a door slides open (tiles), and how fast (a share a second).</summary>
        const double SLIDE = Carriage.DOOR * 0.95, DOOR_SPEED = 2.5;
        /// <summary>A carriage's corners cut back where it meets the next (so they swing past each other through a bend), the nose's length, a door's frame and a window's pillar.</summary>
        const double CHAMFER = 0.4, NOSE = 2.0, DOOR_FRAME = 0.05, PILLAR = 0.07;
        /// <summary>Half the gangway's width (through each end wall between carriages).</summary>
        const double GANGWAY_HALF = 0.28;
        static readonly (double a, double b)[] BENCHES = { (0.35, 1.2), (2.0, 4.0), (4.8, 5.65) };

        const int BALLAST_C = 0x8a8178, SHOULDER_C = 0x77706a, SLEEPER_C = 0xa8a49c, SLEEPER_SIDE_C = 0x8c8881, CLIP_C = 0x3a3d42, RAIL_C = 0x5a4a40, RAIL_TOP_C = 0xb9bcc0;
        const int EMBANK_C = 0x7d8f55, DECK_C = 0x9a948a, PIER_C = 0xa49e94, MAST_C = 0x6f757b, WIRE_C = 0x3b3226;
        const int PLATFORM_C = 0xc4bdaf, PLATFORM_FACE_C = 0xa59e92, EDGE_C = 0xe8c547, TACTILE_C = 0xd9b84a, BOARDS_C = 0x8b6b45, POST_C = 0x55595e, LAMP_C = 0xfff1c8;
        /// <summary>The boards: their housing and screen, and the lettering's amber.</summary>
        const int HOUSING_C = 0x2b3036, SCREEN_C = 0x0c0e10;
        static readonly Color LED = new Color(1f, 0.74f, 0.25f);
        /// <summary>How often a board near you says the time again (s), and one further off (than BOARD_NEAR tiles).</summary>
        const double BOARD_EVERY = 0.5, BOARD_FAR_EVERY = 10, BOARD_NEAR = 160;
        const int BODY_C = 0xf2f1ec, UNDER_C = 0x3a3e44, BOGIE_C = 0x26282c, WHEEL_C = 0x55585e, GLASS_C = 0x9fc3dc, FLOOR_C = 0x8c8478, AISLE_C = 0x6f6a63;
        const int SEAT_C = 0x2f5d8a, SEAT_BASE_C = 0x404449, ARM_C = 0x5a5f66, ROOF_C = 0xd9d7d0, DOOR_C = 0xe6e4dd, FRAME_C = 0x4a4f56, SEAL_C = 0x1c1d20;
        const int RACK_C = 0xa8acb2, GRAB_C = 0xc9ccd1, STEP_C = 0x8d9096, WALL_IN_C = 0xd8d4ca, LAMP_OFF_C = 0x6b5a2c, DOOR_LAMP_C = 0xffb02e;
        const int CEILING_C = 0xf4f1e6, CEILING_GLOW = 0xfff4d6, CAB_GLASS_C = 0x1b2530, HEADLAMP_C = 0xfff6d8, PANTO_C = 0x50555b;
        const int BELLOWS_C = 0x2e3135, BELLOWS_IN_C = 0x3c4045, BELLOWS_FOLD_C = 0x24272a;
        /// <summary>Each train's stripe: the County Loop's red and blue, your own line's green and gold.</summary>
        static readonly int[] STRIPE = { 0xc8553d, 0x3d5ac8, 0x3d8f5a, 0xc89a3d };

        /// <summary>A line as drawn and ridden: its timetable, your ride on it, its trains' carriages and their boards.</summary>
        public sealed class Line
        {
            public RailLine line;
            public Timetable timetable;
            public RailRide ride;
            public readonly List<Car>[] cars = { new List<Car>(), new List<Car>() };
            public readonly List<Board>[] carBoards = { new List<Board>(), new List<Board>() };
            /// <summary>Each train's bellows, one between each two of its carriages.</summary>
            public readonly List<GameObject>[] bellows = { new List<GameObject>(), new List<GameObject>() };
            /// <summary>Its train `k` as one number across both lines (RailRide.Global).</summary>
            public int Global(int k) => RailRide.Global(line.index, k);
        }

        /// <summary>The County Loop, then your own line (if you've towns of your own for it).</summary>
        public readonly List<Line> lines = new List<Line>();

        /// <summary>May the doors open for you on train `g` (RailRide.Global: the "train" unlock, or a mission's say)? Nothing's open till it's set.</summary>
        public Func<int, bool> DoorsFor = _ => false;
        /// <summary>Told when you get on (the train, RailRide.Global) and off (it, and the station you got off at on its line).</summary>
        public Action<int> Boarded;
        public Action<int, int> Alighted;

        readonly ExploreView view;
        readonly CountyDrive county;
        readonly GameObject root;
        readonly Palette palette = new Palette();
        readonly List<Mesh> meshes = new List<Mesh>();
        /// <summary>The station fence last handed the view: for which station (its space), and which doors were open.</summary>
        int fenceStation = -2;
        string fenceKey;

        /// <summary>A board's faces (the lettering on each), what they say now, and when it was last said.</summary>
        public sealed class Board
        {
            public readonly List<TextMeshPro> faces = new List<TextMeshPro>();
            public string text;
            public double age = double.MaxValue;
        }

        readonly List<(Line lv, RailStation st, Vec2 at, Board board)> stationBoards = new List<(Line, RailStation, Vec2, Board)>();

        public sealed class Car
        {
            public GameObject body, roof;
            public readonly List<(Transform t, Vector3 shut, Vector3 dir)> doors = new List<(Transform, Vector3, Vector3)>();
            public double open;
        }

        public Trains(ExploreView view, CountyDrive county, Transform ground)
        {
            this.view = view;
            this.county = county;
            foreach (var rl in county.map.Rails)
            {
                var tt = new Timetable(rl);
                lines.Add(new Line { line = rl, timetable = tt, ride = new RailRide(rl, tt) });
            }
            // Your own line's trains timed to the County Loop's: in at the junction together, each way, for the change.
            if (lines.Count > 1) Timetable.Meet(lines[0].timetable, lines[1].timetable);
            root = new GameObject("railway");
            root.transform.SetParent(ground, false);
            foreach (var lv in lines)
            {
                BuildTrack(lv.line);
                foreach (var st in lv.line.stations) BuildPlatform(lv, st);
                for (int k = 0; k < Timetable.TRAINS; k++)
                {
                    for (int c = 0; c < Carriage.CARS; c++) lv.cars[k].Add(BuildCar(lv, k, c));
                    for (int c = 0; c < Carriage.CARS - 1; c++) lv.bellows[k].Add(BuildBellows(root.transform));
                }
            }
            view.OnFoot = OnFoot;
            view.TrainTag = () => Riding?.ride.RideTag() ?? "";
            view.TrainPrompt = Prompt;
            view.RemoteOnTrain = Remote;
            RidersBuild();
        }

        /// <summary>The townsfolk riding the trains to work and back (Trains.Riders.cs): built once, then placed each frame.</summary>
        partial void RidersBuild();
        partial void RidersUpdate(long now, double dt);
        /// <summary>Walking you aboard on your own (Trains.Walk.cs): each frame, before the station's own step.</summary>
        partial void WalkUpdate(long now, double dt);

        /// <summary>The County Loop.</summary>
        public RailLine line => lines[0].line;

        /// <summary>Line `index`'s (0 the County Loop, 1 your own), or null.</summary>
        public Line LineAt(int index) => lines.Find(l => l.line.index == index);

        /// <summary>The line you're riding a train of, or null.</summary>
        public Line Riding => lines.Find(l => l.ride.Aboard);

        /// <summary>The train you're aboard (RailRide.Global), or -1.</summary>
        public int TrainAboard => Riding is { } r ? r.Global(r.ride.train) : -1;

        /// <summary>Train `g`'s name (RailRide.Global), or "".</summary>
        public string NameOf(int g) => LineAt(RailRide.LineOfTrain(g)) is { } lv ? lv.timetable.Name(RailRide.Of(g)) : "";

        /// <summary>Someone else aboard (their ride tag), where our copy of their train has them now.</summary>
        (Vec2 at, double heading, double floor)? Remote(string tag)
        {
            var got = RailRide.ParseTag(tag);
            var active = county.Active;
            if (got == null || active == null) return null;
            var lv = LineAt(RailRide.LineOfTrain(got.Value.train));
            if (lv == null) return null;
            var ts = lv.timetable.State(RailRide.Of(got.Value.train), Moment);
            var (at, h) = Train.ToWorld(lv.line, ts, got.Value.local.x, got.Value.local.y);
            return (active.ToLocal(at), Train.Heading(lv.line, ts, got.Value.local.x), h + FLOOR);
        }

        public void Dispose()
        {
            if (view.OnFoot == (Func<Vec2?, double, bool>)OnFoot) view.OnFoot = null;
            view.TrainTag = null;
            view.TrainPrompt = null;
            view.RemoteOnTrain = null;
            view.Platform = null;
            view.OnTrain = false;
            foreach (var m in meshes) MeshBuilder.Free(m);
            foreach (var r in root.GetComponentsInChildren<MeshFilter>()) MeshBuilder.Free(r.sharedMesh);
            UnityEngine.Object.Destroy(root);
        }

        static long Moment => Porchlight.Life.TownClock.Now();

        public bool Aboard => Riding != null;

        // Each frame ----------------------------------------------------------------------------------------

        /// <summary>After the county's had its turn (and maybe moved you into another space): the trains placed, the station's fences, getting on.</summary>
        public void Update(double dt)
        {
            long now = Moment;
            var poses = new (Vec2 at, Vec2 f, double h)[Carriage.CARS];
            var riding = Riding;
            foreach (var lv in lines)
                for (int k = 0; k < Timetable.TRAINS; k++)
                {
                    var ts = lv.timetable.State(k, now);
                    bool open = RailRide.DoorsOpen(ts, true);
                    bool yours = riding == lv && lv.ride.train == k;
                    for (int c = 0; c < Carriage.CARS; c++)
                    {
                        var car = lv.cars[k][c];
                        var (at, f, h) = poses[c] = Train.CarPose(lv.line, ts, c);
                        car.body.transform.localPosition = Coords.Map(at.x, at.y, h);
                        car.body.transform.localRotation = Quaternion.Euler(0, (float)(Math.Atan2(f.y, f.x) * 180 / Math.PI), 0);
                        // Your own train's roof is off, so you can see yourself aboard.
                        car.roof.SetActive(!yours);
                        // Its doors slide open on the platform's side (its left) only if they're open for you, or
                        // you're watching from outside (they open for everyone else either way).
                        bool forYou = DoorsFor(lv.Global(k));
                        double target = open && (forYou || !yours) ? 1 : 0;
                        car.open = target > car.open ? Math.Min(1, car.open + dt * DOOR_SPEED) : Math.Max(0, car.open - dt * DOOR_SPEED);
                        foreach (var (t, shut, dir) in car.doors) t.localPosition = shut + dir * (float)(car.open * SLIDE);
                    }
                    // The bellows: stretched from one carriage's front end to the next one's back.
                    for (int c = 0; c < Carriage.CARS - 1; c++)
                    {
                        var (a0, f0, h0) = poses[c];
                        var (a1, f1, h1) = poses[c + 1];
                        double half = Carriage.LENGTH / 2;
                        var p = new Vec2(a0.x + f0.x * half, a0.y + f0.y * half);
                        var q = new Vec2(a1.x - f1.x * half, a1.y - f1.y * half);
                        double dx = q.x - p.x, dy = q.y - p.y, len = Math.Sqrt(dx * dx + dy * dy);
                        if (len < 0.02) { dx = f0.x + f1.x; dy = f0.y + f1.y; }
                        var t = lv.bellows[k][c].transform;
                        t.localPosition = Coords.Map((p.x + q.x) / 2, (p.y + q.y) / 2, (h0 + h1) / 2);
                        t.localRotation = Quaternion.Euler(0, (float)(Math.Atan2(dy, dx) * 180 / Math.PI), 0);
                        t.localScale = new Vector3((float)Math.Max(0.02, len + 0.1), 1, 1);
                    }
                }
            WalkUpdate(now, dt);
            Station(now);
            Boards(now, dt);
            RidersUpdate(now, dt);
        }

        // The boards -----------------------------------------------------------------------------------------

        /// <summary>Every board said again if it's due: often near you, now and then further off (they're only lettering).</summary>
        void Boards(long now, double dt)
        {
            Vec2? you = null;
            var active = county.Active;
            if (active != null && view.PlayerPosition != null) you = active.ToWorld(view.PlayerPosition.Value);
            bool Due(Board b, Vec2 at)
            {
                b.age += dt;
                double every = you == null || Geo.Dist(you.Value, at) < BOARD_NEAR ? BOARD_EVERY : BOARD_FAR_EVERY;
                if (b.age < every) return false;
                b.age = 0;
                return true;
            }
            string time = Porchlight.Life.TownClock.Format(now);
            foreach (var (lv, st, at, b) in stationBoards)
                if (Due(b, at)) Say(b, StationText(lv, st, now, time));
            foreach (var lv in lines)
                for (int k = 0; k < Timetable.TRAINS; k++)
                {
                    if (lv.carBoards[k].Count == 0) continue;
                    var at = Train.CarPose(lv.line, lv.timetable.State(k, now), 1).at;
                    // All its carriages' boards say the same: worked out once.
                    string text = null;
                    foreach (var b in lv.carBoards[k])
                        if (Due(b, at)) Say(b, text ??= TrainText(lv, k, now));
                }
        }

        static void Say(Board b, string text)
        {
            if (text == b.text) return;
            b.text = text;
            foreach (var f in b.faces) f.text = text;
        }

        string StationText(Line lv, RailStation st, long now, string time)
        {
            var lines = new List<string> { $"<b>{st.name.ToUpperInvariant()}</b><pos=74%>{time}" };
            var rows = RailBoards.Departures(lv.line, lv.timetable, st.id, now);
            // At the junction, the other line's too: the change is across the road.
            if (st.junction)
                foreach (var other in this.lines)
                {
                    if (other == lv) continue;
                    var js = other.line.stations.Find(x => x.junction);
                    if (js != null) rows.AddRange(RailBoards.Departures(other.line, other.timetable, js.id, now));
                }
            rows.Sort((a, b) => a.seconds.CompareTo(b.seconds));
            foreach (var r in rows)
                lines.Add($"{r.name}<pos=36%>{r.detail}<pos=80%>{r.when}");
            return string.Join("\n", lines);
        }

        string TrainText(Line lv, int k, long now)
        {
            var lines = new List<string> { $"<b>{lv.timetable.Name(k)}</b> · {lv.line.name}" };
            foreach (var r in RailBoards.StopsAhead(lv.line, lv.timetable, k, now))
                lines.Add($"{r.name}<pos=72%>{r.when}");
            return string.Join("\n", lines);
        }

        /// <summary>
        /// A board under `parent`: in its own terms, `width` across along x, a thin housing standing from `h0` to `h1`,
        /// a screen and lettering on both faces (±y); on two legs from the ground if `legs`.
        /// </summary>
        Board MakeBoard(string name, Transform parent, Vector3 at, float yaw, double width, double h0, double h1, bool legs)
        {
            var b = new MeshBuilder(palette);
            double hw = width / 2, ht = 0.035;
            b.Box(-hw, -ht, hw, ht, h0, h1, HOUSING_C);
            double m = 0.03;
            foreach (int face in new[] { -1, 1 })
            {
                double y = face * (ht + 0.002);
                b.Quad(new V3(-hw + m, h0 + m, y), new V3(hw - m, h0 + m, y), new V3(hw - m, h1 - m, y), new V3(-hw + m, h1 - m, y), SCREEN_C, new V3(0, 0, face));
            }
            if (legs)
                foreach (int side in new[] { -1, 1 })
                {
                    double x = side * (hw - 0.06);
                    b.Box(x - 0.035, -0.035, x + 0.035, 0.035, 0.0, h0, POST_C);
                }
            var go = b.Build(name, parent, true);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            var board = new Board();
            foreach (int face in new[] { -1, 1 })
            {
                var t = new GameObject("lettering");
                t.transform.SetParent(go.transform, false);
                t.transform.localPosition = Coords.Map(0, face * (ht + 0.004), (h0 + h1) / 2);
                // TextMeshPro reads from its -z side: that side out along this face.
                t.transform.localRotation = Quaternion.LookRotation(-(Coords.Map(0, face) - Coords.Map(0, 0)), Vector3.up);
                var tmp = t.AddComponent<TextMeshPro>();
                if (view.Library != null && view.Library.font != null) tmp.font = view.Library.font;
                tmp.color = LED;
                tmp.richText = true;
                tmp.alignment = TextAlignmentOptions.MidlineLeft;
                tmp.enableAutoSizing = true;
                tmp.fontSizeMin = 0.02f;
                tmp.fontSizeMax = 2f;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.overflowMode = TextOverflowModes.Truncate;
                tmp.rectTransform.sizeDelta = new Vector2((float)(width - 4 * m), (float)(h1 - h0 - 2.5 * m));
                t.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                board.faces.Add(tmp);
            }
            return board;
        }

        /// <summary>The line and station of the space you're in, if it's a station's.</summary>
        (Line lv, RailStation st) StationIn(Space active)
        {
            if (active == null || active.kind != SpaceKind.Station || active.station < 0) return (null, null);
            var lv = LineAt(active.line);
            return lv == null || active.station >= lv.line.stations.Count ? (null, null) : (lv, lv.line.stations[active.station]);
        }

        /// <summary>At a station: its platform's fences for the view, and through an open door aboard.</summary>
        void Station(long now)
        {
            var active = county.Active;
            var (lv, st) = StationIn(active);
            if (st == null || Aboard)
            {
                if (fenceStation != -2)
                {
                    view.Platform = null;
                    fenceStation = -2;
                }
                return;
            }
            Func<int, bool> doors = k => DoorsFor(lv.Global(k));
            // Rebuilt only when which doors are open (for you) changes.
            string key = "";
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                var ts = lv.timetable.State(k, now);
                key += ts.standing == st.id && RailRide.DoorsOpen(ts, doors(k)) ? "o" : "-";
            }
            if (fenceStation != active.id || key != fenceKey)
            {
                view.Platform = lv.ride.PlatformFence(st, new Vec2(active.x0, active.y0), now, doors);
                fenceStation = active.id;
                fenceKey = key;
            }
            var you = view.PlayerPosition;
            if (you == null || view.InCar) return;
            if (lv.ride.TryBoard(active.ToWorld(you.Value), now, doors))
            {
                view.OnTrain = true;
                view.Platform = null;
                fenceStation = -2;
                Place(lv, now);
                Boarded?.Invoke(lv.Global(lv.ride.train));
            }
        }

        /// <summary>The view's on-foot step, while you're aboard: you walk in the train's terms, and it says where that puts you.</summary>
        bool OnFoot(Vec2? push, double dt)
        {
            var lv = Riding;
            if (lv == null) return false;
            long now = Moment;
            int k = lv.ride.train;
            var ts = lv.timetable.State(k, now);
            // Off only into the station's ground once it's the space you're in (built, and the view moved into it).
            var active = county.Active;
            var (inLine, inSt) = StationIn(active);
            bool there = ts.standing >= 0 && inLine == lv && inSt != null && inSt.id == ts.standing;
            var off = lv.ride.Step(push, dt, now, DoorsFor(lv.Global(k)) && there);
            if (off != null)
            {
                view.OnTrain = false;
                view.PlaceYou(active.ToLocal(off.Value), lv.ride.walker.heading, 0, 0);
                Alighted?.Invoke(lv.Global(k), ts.standing);
                return true;
            }
            Place(lv, now);
            return true;
        }

        /// <summary>You, where you are aboard, in the space you're in.</summary>
        void Place(Line lv, long now)
        {
            var active = county.Active;
            var (at, h) = lv.ride.World(now);
            view.PlaceYou(active.ToLocal(at), lv.ride.Heading(now), lv.ride.walker.speed, h + FLOOR);
        }

        /// <summary>Put aboard train `g` (RailRide.Global: a mission, or coming back to a ride), in the aisle of its middle carriage, or at (u, v).</summary>
        public void PutAboard(int g, Vec2? local = null)
        {
            var lv = LineAt(RailRide.LineOfTrain(g)) ?? lines[0];
            foreach (var other in lines) if (other != lv && other.ride.Aboard) other.ride.Leave();
            lv.ride.Board(RailRide.Of(g), local ?? Carriage.Aisle(Carriage.CARS / 2));
            view.OnTrain = true;
            view.Platform = null;
            fenceStation = -2;
            Place(lv, Moment);
            Boarded?.Invoke(lv.Global(lv.ride.train));
        }

        /// <summary>Off the train wherever it is (a mission done, or leaving the county): onto the platform if it's at one, else nowhere in particular.</summary>
        public void TakeOff()
        {
            var lv = Riding;
            if (lv == null) return;
            var ts = lv.timetable.State(lv.ride.train, Moment);
            lv.ride.Leave();
            view.OnTrain = false;
            var active = county.Active;
            if (ts.standing >= 0 && active != null)
                view.PlaceYou(active.ToLocal(RailRide.OnPlatform(lv.line.stations[ts.standing])), 0, 0, 0);
        }

        // What to say ----------------------------------------------------------------------------------------

        string Prompt()
        {
            long now = Moment;
            var riding = Riding;
            if (riding != null)
            {
                var tt = riding.timetable;
                int k = riding.ride.train;
                var ts = tt.State(k, now);
                string name = tt.Name(k);
                if (ts.standing >= 0)
                {
                    var stood = riding.line.stations[ts.standing];
                    string here = stood.name;
                    if (!RailRide.DoorsOpen(ts, true)) return $"{name} · {here} · the doors are shut";
                    if (!DoorsFor(riding.Global(k))) return $"{name} · {here} · the doors don't open for you yet";
                    string change = stood.junction && lines.Count > 1 ? $" · change here for the {lines.Find(l => l != riding).line.name}" : "";
                    return $"{name} · {here} · doors open: out through one to get off{change}";
                }
                return $"Aboard the {name} · next stop {riding.line.stations[ts.next].name} in {Clock(ts.toNext)}";
            }
            var active = county.Active;
            var (lv, st) = StationIn(active);
            if (st == null) return null;
            var you = view.PlayerPosition;
            if (you == null || !RailRide.OnPlatformAt(st, active.ToWorld(you.Value))) return null;
            var parts = new List<string>();
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                var ts = lv.timetable.State(k, now);
                string to = RailBoards.Onward(lv.line, k, st.id).name;
                string name = lv.timetable.Name(k);
                if (ts.standing == st.id) parts.Add(ts.doorsOpen ? $"{name} to {to}: boarding" : $"{name} to {to}: leaving");
                else
                {
                    var (arrives, _) = lv.timetable.NextAt(k, st.id, now);
                    parts.Add($"{name} to {to} in {Clock((arrives - now) / 1000.0)}");
                }
            }
            string lead = DoorsFor(lv.Global(0)) || DoorsFor(lv.Global(1)) ? st.name : $"{st.name} · the doors won't open for you till you've done All aboard";
            return lead + " · " + string.Join(" · ", parts);
        }

        static string Clock(double seconds)
        {
            int s = Math.Max(0, Numbers.RoundInt(seconds));
            return s < 60 ? $"{s} s" : $"{s / 60}:{s % 60:00}";
        }

        // Building -------------------------------------------------------------------------------------------

        static V3 P(Vec2 p, double h) => new V3(p.x, h, p.y);

        /// <summary>A step along the line: a tile through bends, longer where it runs straight.</summary>
        static double StepAt(RailLine line, double s, double to)
        {
            var a = line.Along(s);
            var b = line.Along(Math.Min(to, s + 4));
            return a.x * b.x + a.y * b.y > 0.9997 ? Math.Min(4, to - s) : Math.Min(1, to - s);
        }

        /// <summary>Is `s` within `d` of any station's middle, or any bridge (along the line)?</summary>
        static bool Near(RailLine line, double s, double station, double bridge)
        {
            foreach (var st in line.stations) if (Math.Abs(line.Wrap(s - st.s + line.length / 2) - line.length / 2) < station) return true;
            foreach (var br in line.bridges) if (Math.Abs(line.Wrap(s - br.s + line.length / 2) - line.length / 2) < bridge) return true;
            return false;
        }

        void BuildTrack(RailLine line)
        {
            for (double from = 0; from < line.length; from += CHUNK)
            {
                var b = new MeshBuilder(palette);
                double to = Math.Min(line.length, from + CHUNK);
                Vec2 Off(Vec2 c, Vec2 a, double o) => new Vec2(c.x - a.y * o, c.y + a.x * o);
                V3 Facing(Vec2 a, double sgn, double up) => new V3(-a.y * sgn, up, a.x * sgn);
                foreach (int side in new[] { -1, 1 })
                {
                    for (double s = from; s < to - 1e-6;)
                    {
                        double s1 = s + StepAt(line, s, to);
                        double h0 = line.Height(s), h1 = line.Height(s1);
                        var c0 = line.TrackAt(s, side);
                        var c1 = line.TrackAt(s1, side);
                        var a0 = line.Along(s);
                        var a1 = line.Along(s1);
                        // A strip `o0`..`o1` across the track, at heights `e0` (inner edge) and `e1` (outer), facing up or out.
                        void Strip(double o0, double o1, double e0, double e1, int color, V3? facing = null) =>
                            b.Quad(P(Off(c0, a0, o0), h0 + e0), P(Off(c1, a1, o0), h1 + e0), P(Off(c1, a1, o1), h1 + e1), P(Off(c0, a0, o1), h0 + e1), color, facing);
                        // The ballast: a flat top, and its shoulders sloping down to the ground either side.
                        Strip(-BALLAST_TOP / 2, BALLAST_TOP / 2, BED, BED, BALLAST_C);
                        Strip(-BALLAST / 2, -BALLAST_TOP / 2, 0.005, BED, SHOULDER_C, Facing(a0, -1, 2));
                        Strip(BALLAST_TOP / 2, BALLAST / 2, BED, 0.005, SHOULDER_C, Facing(a0, 1, 2));
                        // Each rail: its head (top and both faces) and its web down to the sleepers.
                        foreach (double g in new[] { -GAUGE, GAUGE })
                        {
                            double top = SLEEPER_TOP + RAIL;
                            Strip(g - 0.028, g + 0.028, top, top, RAIL_TOP_C);
                            foreach (int f in new[] { -1, 1 })
                            {
                                double o = g + f * 0.028, w = g + f * 0.01;
                                b.Quad(P(Off(c0, a0, o), h0 + top - 0.03), P(Off(c1, a1, o), h1 + top - 0.03), P(Off(c1, a1, o), h1 + top), P(Off(c0, a0, o), h0 + top), RAIL_C, Facing(a0, f, 0));
                                b.Quad(P(Off(c0, a0, w), h0 + SLEEPER_TOP), P(Off(c1, a1, w), h1 + SLEEPER_TOP), P(Off(c1, a1, w), h1 + top - 0.03), P(Off(c0, a0, w), h0 + top - 0.03), RAIL_C, Facing(a0, f, 0));
                                // The foot, a little wider, on the sleepers.
                                double ft = g + f * 0.05;
                                b.Quad(P(Off(c0, a0, w), h0 + SLEEPER_TOP + 0.012), P(Off(c1, a1, w), h1 + SLEEPER_TOP + 0.012), P(Off(c1, a1, ft), h1 + SLEEPER_TOP + 0.004), P(Off(c0, a0, ft), h0 + SLEEPER_TOP + 0.004), RAIL_C);
                            }
                        }
                        s = s1;
                    }
                    // Sleepers: concrete blocks bedded in the ballast, a clip each side of each rail.
                    for (double s = Math.Ceiling(from / SLEEPERS) * SLEEPERS; s < to; s += SLEEPERS)
                    {
                        double h = line.Height(s);
                        var c = line.TrackAt(s, side);
                        var a = line.Along(s);
                        var r = new Vec2(-a.y, a.x);
                        V3 Q(double t, double o, double hh) => P(new Vec2(c.x + a.x * t + r.x * o, c.y + a.y * t + r.y * o), h + hh);
                        double w = 0.07, l = 0.56;
                        b.Quad(Q(-w, -l, SLEEPER_TOP), Q(w, -l, SLEEPER_TOP), Q(w, l, SLEEPER_TOP), Q(-w, l, SLEEPER_TOP), SLEEPER_C);
                        b.Quad(Q(-w, -l, BED), Q(-w, l, BED), Q(-w, l, SLEEPER_TOP), Q(-w, -l, SLEEPER_TOP), SLEEPER_SIDE_C, new V3(-a.x, 0, -a.y));
                        b.Quad(Q(w, -l, BED), Q(w, l, BED), Q(w, l, SLEEPER_TOP), Q(w, -l, SLEEPER_TOP), SLEEPER_SIDE_C, new V3(a.x, 0, a.y));
                        foreach (double g in new[] { -GAUGE, GAUGE })
                            foreach (int f in new[] { -1, 1 })
                            {
                                double o = g + f * 0.075;
                                b.Quad(Q(-0.035, o - 0.02, SLEEPER_TOP + 0.02), Q(0.035, o - 0.02, SLEEPER_TOP + 0.02), Q(0.035, o + 0.02, SLEEPER_TOP + 0.02), Q(-0.035, o + 0.02, SLEEPER_TOP + 0.02), CLIP_C);
                            }
                    }
                    // The contact wire over the track, sagging a little between each mast.
                    for (double s = Math.Ceiling(from / WIRE_STEP) * WIRE_STEP; s < to; s += WIRE_STEP)
                    {
                        double s1 = Math.Min(line.length, s + WIRE_STEP);
                        double sag(double x) => 0.05 * Math.Sin(Math.PI * Numbers.Mod(x, MASTS) / MASTS);
                        var p0 = line.TrackAt(s, side);
                        var p1 = line.TrackAt(s1, side);
                        double w0 = line.Height(s) + WIRE - sag(s), w1 = line.Height(s1) + WIRE - sag(s1);
                        var a = line.Along(s);
                        double o = 0.012;
                        b.Quad(P(new Vec2(p0.x - a.y * o, p0.y + a.x * o), w0), P(new Vec2(p1.x - a.y * o, p1.y + a.x * o), w1), P(new Vec2(p1.x + a.y * o, p1.y - a.x * o), w1), P(new Vec2(p0.x + a.y * o, p0.y - a.x * o), w0), WIRE_C, new V3(0, -1, 0));
                        b.Quad(P(p0, w0 + 0.025), P(p1, w1 + 0.025), P(p1, w1 - 0.002), P(p0, w0 - 0.002), WIRE_C, new V3(-a.y, 0, a.x));
                    }
                }
                // Masts each side, outside the tracks, every so often (none on a platform's crossing or by a bridge),
                // an arm out over each track to its wire.
                for (double s = Math.Ceiling(from / MASTS) * MASTS; s < to; s += MASTS)
                {
                    if (Near(line, s, RailLine.PLATFORM / 2 + 5, 8)) continue;
                    double h = line.Height(s);
                    var m = line.PointAt(s);
                    var a = line.Along(s);
                    foreach (int sgn in new[] { -1, 1 })
                    {
                        double o = sgn * MAST_OUT;
                        var p = Off(m, a, o);
                        b.Box(p.x - 0.07, p.y - 0.07, p.x + 0.07, p.y + 0.07, h, h + WIRE + 0.35, MAST_C);
                        b.Box(p.x - 0.13, p.y - 0.13, p.x + 0.13, p.y + 0.13, h, h + 0.12, PIER_C);
                        // The arm, out over this side's track (TRACK from the middle) and a little past it.
                        var q = Off(m, a, sgn * (RailLine.TRACK - 0.3));
                        double ah = h + WIRE + 0.25;
                        b.Quad(P(Off(p, a, 0.03), ah), P(Off(q, a, 0.03), ah), P(Off(q, a, -0.03), ah), P(Off(p, a, -0.03), ah), MAST_C);
                        b.Quad(P(Off(p, a, 0), ah - 0.05), P(Off(q, a, 0), ah - 0.05), P(Off(q, a, 0), ah), P(Off(p, a, 0), ah), MAST_C, new V3(a.x, 0, a.y));
                        b.Quad(P(Off(p, a, 0), ah - 0.05), P(Off(q, a, 0), ah - 0.05), P(Off(q, a, 0), ah), P(Off(p, a, 0), ah), MAST_C, new V3(-a.x, 0, -a.y));
                        // The dropper down to the wire.
                        var tk = Off(m, a, sgn * RailLine.TRACK);
                        b.Box(tk.x - 0.015, tk.y - 0.015, tk.x + 0.015, tk.y + 0.015, h + WIRE, ah, MAST_C);
                    }
                }
                // Up on an embankment to each bridge: its top between the tracks, and its sides down to the ground,
                // except over the road itself, where it's a deck on piers.
                for (double s = from; s < to - 1e-6; s += 1)
                {
                    double s1 = Math.Min(to, s + 1);
                    double h0 = line.Height(s), h1 = line.Height(s1);
                    if (h0 < 0.02 && h1 < 0.02) continue;
                    var m0 = line.PointAt(s);
                    var m1 = line.PointAt(s1);
                    var a0 = line.Along(s);
                    var a1 = line.Along(s1);
                    double w = RailLine.TRACK + BALLAST / 2 + 0.3;
                    bool overRoad = false;
                    foreach (var br in line.bridges) if (Math.Abs(line.Wrap(s - br.s + line.length / 2) - line.length / 2) < 4) overRoad = true;
                    b.Quad(P(Off(m0, a0, -w), h0 - 0.005), P(Off(m1, a1, -w), h1 - 0.005), P(Off(m1, a1, w), h1 - 0.005), P(Off(m0, a0, w), h0 - 0.005), overRoad ? DECK_C : EMBANK_C);
                    foreach (int sgn in new[] { -1, 1 })
                    {
                        double down = overRoad ? Math.Min(h0, h1) - 0.25 : 0;
                        b.Quad(P(Off(m0, a0, w * sgn), down), P(Off(m1, a1, w * sgn), down), P(Off(m1, a1, w * sgn), h1 - 0.005), P(Off(m0, a0, w * sgn), h0 - 0.005), overRoad ? DECK_C : EMBANK_C, new V3(-a0.y * sgn, 0, a0.x * sgn));
                        // A parapet along each edge of the deck.
                        if (overRoad)
                        {
                            var e0 = Off(m0, a0, w * sgn);
                            var e1 = Off(m1, a1, w * sgn);
                            var i0 = Off(m0, a0, (w - 0.1) * sgn);
                            var i1 = Off(m1, a1, (w - 0.1) * sgn);
                            b.Quad(P(e0, h0), P(e1, h1), P(e1, h1 + 0.35), P(e0, h0 + 0.35), PIER_C, new V3(-a0.y * sgn, 0, a0.x * sgn));
                            b.Quad(P(i0, h0), P(i1, h1), P(i1, h1 + 0.35), P(i0, h0 + 0.35), PIER_C, new V3(a0.y * sgn, 0, -a0.x * sgn));
                            b.Quad(P(e0, h0 + 0.35), P(e1, h1 + 0.35), P(i1, h1 + 0.35), P(i0, h0 + 0.35), PIER_C);
                        }
                    }
                }
                foreach (var br in line.bridges)
                {
                    if (br.s < from || br.s >= to) continue;
                    foreach (double off in new[] { -4.0, 4.0 })
                    {
                        var c = line.PointAt(br.s + off);
                        b.Box(c.x - 0.4, c.y - 0.4, c.x + 0.4, c.y + 0.4, 0, line.Height(br.s + off), PIER_C);
                    }
                }
                if (b.Empty) continue;
                b.Build($"{line.name} track {Numbers.RoundInt(from)}", root.transform, false);
            }
        }

        void BuildPlatform(Line lv, RailStation st)
        {
            var b = new MeshBuilder(palette);
            double h = RailLine.PLATFORM / 2, w = RailRide.HALF_WIDTH;
            V3 At(double t, double l, double hh) => P(RailRide.By(st, t, l), hh);
            void Slab(double t0, double t1, double l0, double l1, double hh, int color) => b.Quad(At(t0, l0, hh), At(t1, l0, hh), At(t1, l1, hh), At(t0, l1, hh), color);
            Slab(-h, h, -w, w, 0.04, PLATFORM_C);
            // Its edges: a yellow line, and a band of tactile paving inside it.
            Slab(-h, h, w - 0.12, w, 0.045, EDGE_C);
            Slab(-h, h, -w, -w + 0.12, 0.045, EDGE_C);
            Slab(-h, h, w - 0.3, w - 0.14, 0.043, TACTILE_C);
            Slab(-h, h, -w + 0.14, -w + 0.3, 0.043, TACTILE_C);
            // The platform's faces down to the trackbed either side.
            foreach (int sgn in new[] { -1, 1 })
                b.Quad(At(-h, sgn * w, 0), At(h, sgn * w, 0), At(h, sgn * w, 0.045), At(-h, sgn * w, 0.045), PLATFORM_FACE_C, Out(st, sgn));
            // The crossing's boards, over the near track at the town end.
            int town = RailRide.TownEnd(st);
            double c0 = town > 0 ? h - RailRide.CROSSING : -h, c1 = town > 0 ? h : -h + RailRide.CROSSING;
            Slab(c0, c1, w, RailRide.CROSSING_OUT + 0.6, 0.08, BOARDS_C);
            // Lamps down the middle, open to the sky.
            foreach (double t in new[] { -9.0, -3.0, 3.0, 9.0 })
            {
                var p = RailRide.By(st, t, 0);
                b.Box(p.x - 0.04, p.y - 0.04, p.x + 0.04, p.y + 0.04, 0.04, 1.05, POST_C);
                b.Box(p.x - 0.12, p.y - 0.12, p.x + 0.12, p.y + 0.12, 1.05, 1.1, POST_C, LAMP_C, LAMP_C);
            }
            b.Build($"{st.name} platform", root.transform, true);
            // A departures board on a gantry over each end, across the platform, read from either way along it.
            Vec2 a0 = RailRide.By(st, 0, 0), a1 = RailRide.By(st, 0, 1);
            var across = new Vec2(a1.x - a0.x, a1.y - a0.y);
            float yaw = (float)(Math.Atan2(across.y, across.x) * 180 / Math.PI);
            foreach (double t in new[] { -7.5, 7.5 })
            {
                var at = RailRide.By(st, t, 0);
                var board = MakeBoard($"{st.name} departures", root.transform, Coords.Map(at.x, at.y, 0.04), yaw, 2 * w - 0.3, 0.62, 1.02, true);
                stationBoards.Add((lv, st, at, board));
            }
        }

        /// <summary>Out across the platform on side `sgn` (map terms).</summary>
        static V3 Out(RailStation st, int sgn)
        {
            Vec2 a0 = RailRide.By(st, 0, 0), a1 = RailRide.By(st, 0, sgn);
            return new V3(a1.x - a0.x, 0, a1.y - a0.y);
        }

        /// <summary>
        /// A carriage. In its own terms: x along it (its front +x), y across (its right +y), from its middle. Its ends
        /// next to another carriage are cut back at the corners (CHAMFER), so through the tightest bend they swing past
        /// each other; the train's own two ends are a bullet train's long nose (Nose).
        /// </summary>
        Car BuildCar(Line lv, int k, int c)
        {
            var car = new Car();
            var body = new MeshBuilder(palette);
            // Inside (floor, seats, racks): lit, but casting no shadow of its own, so nothing flickers on it.
            var inside = new MeshBuilder(palette);
            var glass = new MeshBuilder(palette);
            double hl = Carriage.LENGTH / 2, hw = Carriage.WIDTH / 2, t = 0.04;
            int stripe = STRIPE[lv.Global(k) % STRIPE.Length];
            bool backOuter = c == 0, frontOuter = c == Carriage.CARS - 1;
            double cb = backOuter ? 0 : CHAMFER, cf = frontOuter ? 0 : CHAMFER;
            double x0 = -hl + cb, x1 = hl - cf;

            // Underneath: the skirt, and a bogie at each end.
            body.Box(-hl + 0.2, -hw + 0.08, hl - 0.2, hw - 0.08, 0.06, FLOOR - 0.01, UNDER_C);
            foreach (double bx in new[] { -Train.BOGIE, Train.BOGIE })
            {
                body.Box(bx - 0.55, -hw + 0.12, bx + 0.55, hw - 0.12, 0.0, 0.07, BOGIE_C);
                foreach (double wx in new[] { bx - 0.32, bx + 0.32 })
                    foreach (int sgn in new[] { -1, 1 })
                        body.Box(wx - 0.12, sgn * GAUGE - 0.03, wx + 0.12, sgn * GAUGE + 0.03, -0.04, 0.09, WHEEL_C);
            }
            // The floor: an aisle down the middle, a door's yellow-edged threshold at each door.
            inside.Rect(x0, -hw, x1, hw, FLOOR, FLOOR_C);
            if (cb > 0 || cf > 0) inside.Rect(-hl, -hw + CHAMFER, hl, hw - CHAMFER, FLOOR - 0.002, FLOOR_C);
            inside.Rect(-hl + 0.1, -0.28, hl - 0.1, 0.28, FLOOR + 0.004, AISLE_C);
            foreach (double d in Carriage.DOORS)
                foreach (int side in new[] { -1, 1 })
                {
                    double y0 = side < 0 ? -hw : hw - 0.14, y1 = side < 0 ? -hw + 0.14 : hw;
                    inside.Rect(-hl + d - Carriage.DOOR / 2, y0, -hl + d + Carriage.DOOR / 2, y1, FLOOR + 0.006, EDGE_C);
                }

            // Each side wall: from the floor's skirt up, broken at its doors; glass between pillars from sill to lintel.
            foreach (int side in new[] { -1, 1 })
            {
                double y0 = side < 0 ? -hw : hw - t, y1 = side < 0 ? -hw + t : hw;
                double from = x0;
                var spans = new List<(double a, double b)>();
                foreach (double d in Carriage.DOORS)
                {
                    spans.Add((from, -hl + d - Carriage.DOOR / 2 - DOOR_FRAME));
                    from = -hl + d + Carriage.DOOR / 2 + DOOR_FRAME;
                }
                spans.Add((from, x1));
                foreach (var (a, bb) in spans)
                {
                    body.Box(a, y0, bb, y1, 0.05, SILL, BODY_C);
                    body.Box(a, y0 - 0.003 * side, bb, y1 + 0.003 * side, SILL - 0.07, SILL - 0.025, stripe);
                    body.Box(a, y0 - 0.002 * side, bb, y1 + 0.002 * side, 0.05, 0.1, stripe);
                    body.Box(a, y0, bb, y1, LINTEL, EAVES, BODY_C);
                    // Pillars between the windows, and the panes.
                    int panes = Math.Max(1, (int)Math.Round((bb - a) / 1.0));
                    double pw = (bb - a) / panes;
                    for (int i = 0; i <= panes; i++)
                    {
                        double px = a + i * pw;
                        double p0 = Math.Max(a, px - PILLAR / 2), p1 = Math.Min(bb, px + PILLAR / 2);
                        body.Box(p0, y0, p1, y1, SILL, LINTEL, BODY_C);
                    }
                    double gy = side * (hw - t / 2);
                    Pane(glass, a, bb, gy, SILL, LINTEL, side);
                    // A frame round the windows, proud of the wall.
                    double fy0 = side < 0 ? -hw - 0.006 : hw, fy1 = side < 0 ? -hw : hw + 0.006;
                    body.Box(a, fy0, bb, fy1, SILL - 0.02, SILL, FRAME_C);
                    body.Box(a, fy0, bb, fy1, LINTEL, LINTEL + 0.02, FRAME_C);
                    // Luggage racks over the windows, inside.
                    double ry0 = side < 0 ? -hw + t : hw - t - 0.2, ry1 = side < 0 ? -hw + t + 0.2 : hw - t;
                    inside.Box(a + 0.05, ry0, bb - 0.05, ry1, LINTEL + 0.02, LINTEL + 0.035, RACK_C);
                }
                // Each doorway: its frame (dark, with a rubber seal), a lamp over it, and the body over it.
                foreach (double d in Carriage.DOORS)
                {
                    double dl = -hl + d - Carriage.DOOR / 2, dr = -hl + d + Carriage.DOOR / 2;
                    body.Box(dl - DOOR_FRAME, y0, dl, y1, 0.05, LINTEL + DOOR_FRAME, FRAME_C);
                    body.Box(dr, y0, dr + DOOR_FRAME, y1, 0.05, LINTEL + DOOR_FRAME, FRAME_C);
                    body.Box(dl, y0, dr, y1, LINTEL, LINTEL + DOOR_FRAME, FRAME_C);
                    body.Box(dl - DOOR_FRAME, y0, dr + DOOR_FRAME, y1, LINTEL + DOOR_FRAME, EAVES, BODY_C);
                    double ly0 = side < 0 ? -hw - 0.02 : hw, ly1 = side < 0 ? -hw : hw + 0.02;
                    body.Box(dr + 0.01, ly0, dr + DOOR_FRAME - 0.005, ly1, LINTEL + 0.06, LINTEL + 0.1, LAMP_OFF_C, null, DOOR_LAMP_C);
                    // A grab rail either side, inside.
                    foreach (double gx in new[] { dl - 0.04, dr + 0.04 })
                    {
                        double gy = side * (hw - t - 0.03);
                        inside.Box(gx - 0.012, gy - 0.012, gx + 0.012, gy + 0.012, FLOOR + 0.2, LINTEL - 0.05, GRAB_C);
                    }
                }
                // The cut-back corners: a slanted panel across each.
                foreach (int end in new[] { -1, 1 })
                {
                    double ch = end < 0 ? cb : cf;
                    if (ch <= 0) continue;
                    var p = new V3(end * hl, 0, side * (hw - ch));
                    var q = new V3(end * (hl - ch), 0, side * hw);
                    var n = new V3(end, 0, side);
                    foreach (var (h0, h1, col) in new[] { (0.05, SILL - 0.07, BODY_C), (SILL - 0.07, SILL - 0.025, stripe), (SILL - 0.025, EAVES, BODY_C) })
                    {
                        body.Quad(new V3(p.x, h0, p.y), new V3(q.x, h0, q.y), new V3(q.x, h1, q.y), new V3(p.x, h1, p.y), col, n);
                        body.Quad(new V3(p.x, h0, p.y), new V3(q.x, h0, q.y), new V3(q.x, h1, q.y), new V3(p.x, h1, p.y), WALL_IN_C, new V3(-n.x, 0, -n.y));
                    }
                }
            }
            // The end walls: the train's own ends a bulkhead before its nose, the others with a gangway through.
            foreach (int end in new[] { -1, 1 })
            {
                bool outer = end < 0 ? backOuter : frontOuter;
                double ch = end < 0 ? cb : cf;
                double ex0 = end < 0 ? -hl : hl - t, ex1 = end < 0 ? -hl + t : hl;
                double ew = hw - ch;
                if (outer)
                {
                    body.Box(ex0, -hw, ex1, hw, 0.05, EAVES, BODY_C);
                    // The cab's door in it, and the nose beyond.
                    double fx = end < 0 ? ex1 : ex0 - 0.004, fx1 = end < 0 ? ex1 + 0.004 : ex0;
                    body.Box(fx, -0.25, fx1, 0.25, FLOOR, LINTEL, FRAME_C);
                    Nose(body, end, hl, hw, stripe);
                }
                else
                {
                    body.Box(ex0, -ew, ex1, -GANGWAY_HALF, 0.05, EAVES, BODY_C);
                    body.Box(ex0, GANGWAY_HALF, ex1, ew, 0.05, EAVES, BODY_C);
                    body.Box(ex0, -GANGWAY_HALF, ex1, GANGWAY_HALF, 0.7, EAVES, BODY_C);
                }
            }
            // Seats along each side, facing across the aisle: a cushion on a base, a back against the wall, an arm between each two.
            foreach (var (a, bb) in BENCHES)
                foreach (int side in new[] { -1, 1 })
                {
                    double wall = side * (hw - t), front = side * (hw - 0.3);
                    double sy0 = Math.Min(wall, front), sy1 = Math.Max(wall, front);
                    inside.Box(-hl + a + 0.02, sy0 + 0.03, -hl + bb - 0.02, sy1 - 0.03, FLOOR + 0.001, FLOOR + 0.09, SEAT_BASE_C);
                    inside.Box(-hl + a, sy0, -hl + bb, sy1, FLOOR + 0.09, FLOOR + 0.13, SEAT_C);
                    double by0 = side < 0 ? -hw + t : hw - t - 0.06, by1 = side < 0 ? -hw + t + 0.06 : hw - t;
                    inside.Box(-hl + a, by0, -hl + bb, by1, FLOOR + 0.13, SILL - 0.01, SEAT_C);
                    for (double u = a; u <= bb + 1e-6; u += (bb - a) / Math.Max(1, Math.Round((bb - a) / 0.5)))
                        inside.Box(-hl + u - 0.015, sy0, -hl + u + 0.015, sy1, FLOOR + 0.13, FLOOR + 0.2, ARM_C);
                }
            car.body = body.Build($"{lv.timetable.Name(k)} carriage {c + 1}", root.transform, true);
            inside.Build("inside", car.body.transform, false);
            Glass(glass, "windows", car.body.transform);
            // Over each gangway (or the cab's door at the train's ends), inside, the stops ahead.
            foreach (int end in new[] { -1, 1 })
                lv.carBoards[k].Add(MakeBoard("stops", car.body.transform, Coords.Map(end * (hl - t - 0.04), 0, 0), 90, Carriage.WIDTH - 0.3 - 2 * (end < 0 ? cb : cf), LINTEL - 0.02, EAVES - 0.01, false));
            // The roof: rounded at its edges, a light strip under it, and on the middle carriage the pantograph up to the wire.
            var roof = new MeshBuilder(palette);
            roof.Box(x0, -hw, x1, hw, EAVES, ROOF - 0.04, ROOF_C);
            if (cb > 0 || cf > 0) roof.Box(-hl, -hw + CHAMFER, hl, hw - CHAMFER, EAVES, ROOF - 0.04, ROOF_C);
            roof.Box(x0 + 0.05, -hw + 0.2, x1 - 0.05, hw - 0.2, ROOF - 0.04, ROOF, ROOF_C);
            roof.Quad(new V3(-hl + 0.3, EAVES - 0.003, -0.08), new V3(hl - 0.3, EAVES - 0.003, -0.08), new V3(hl - 0.3, EAVES - 0.003, 0.08), new V3(-hl + 0.3, EAVES - 0.003, 0.08), CEILING_C, new V3(0, -1, 0), CEILING_GLOW);
            if (c == Carriage.CARS / 2) Pantograph(roof);
            car.roof = roof.Build("roof", car.body.transform, true);
            // Its doors: a leaf in each gap, sliding along towards the carriage's middle to open, just proud of the wall
            // (so it never shares a face with the wall it slides over).
            foreach (int side in new[] { -1, 1 })
                foreach (double d in Carriage.DOORS)
                {
                    var leaf = new MeshBuilder(palette);
                    var pane = new MeshBuilder(palette);
                    double y0 = side < 0 ? -hw - 0.014 : hw - 0.016, y1 = side < 0 ? -hw + 0.016 : hw + 0.014;
                    double l0 = -Carriage.DOOR / 2, l1 = Carriage.DOOR / 2;
                    leaf.Box(l0, y0, l1, y1, 0.06, SILL, DOOR_C);
                    leaf.Box(l0, y0, l1, y1, LINTEL - 0.04, LINTEL, DOOR_C);
                    leaf.Box(l0, y0, l0 + 0.06, y1, SILL, LINTEL - 0.04, DOOR_C);
                    leaf.Box(l1 - 0.06, y0, l1, y1, SILL, LINTEL - 0.04, DOOR_C);
                    // Its stripe, the rubber at its leading edge, a handle inside and out, and a step plate at its foot.
                    leaf.Box(l0, y0 - 0.002 * side, l1, y1 + 0.002 * side, SILL - 0.07, SILL - 0.025, stripe);
                    double edge = d < Carriage.LENGTH / 2 ? l0 : l1 - 0.025;
                    leaf.Box(edge, y0 - 0.003 * side, edge + 0.025, y1 + 0.003 * side, 0.06, LINTEL, SEAL_C);
                    double hx = d < Carriage.LENGTH / 2 ? l0 + 0.08 : l1 - 0.1;
                    leaf.Box(hx, y0 - 0.008, hx + 0.02, y1 + 0.008, SILL - 0.2, SILL - 0.04, GRAB_C);
                    leaf.Box(l0, y0 - 0.004 * side, l1, y1 + 0.004 * side, 0.06, 0.09, STEP_C);
                    Pane(pane, l0 + 0.06, l1 - 0.06, side * (hw - 0.001), SILL, LINTEL - 0.04, side);
                    var go = leaf.Build("door", car.body.transform, false);
                    Glass(pane, "door window", go.transform);
                    var shut = Coords.Map(-hl + d, 0);
                    go.transform.localPosition = shut;
                    // Only the platform side's (its left) open at a station.
                    var dir = side < 0 ? Coords.Map(d < Carriage.LENGTH / 2 ? 1 : -1, 0) * 1 : Vector3.zero;
                    car.doors.Add((go.transform, shut, dir));
                }
            return car;
        }

        /// <summary>A window pane from `a` to `b` along, at `y` across, `h0` to `h1` high: seen from either side.</summary>
        static void Pane(MeshBuilder g, double a, double b, double y, double h0, double h1, int side)
        {
            g.Quad(new V3(a, h0, y), new V3(b, h0, y), new V3(b, h1, y), new V3(a, h1, y), GLASS_C, new V3(0, 0, side));
            g.Quad(new V3(a, h0, y - side * 0.003), new V3(b, h0, y - side * 0.003), new V3(b, h1, y - side * 0.003), new V3(a, h1, y - side * 0.003), GLASS_C, new V3(0, 0, -side));
        }

        /// <summary>The glass built and drawn as clear glass: you see in and out through it, and the sky in it.</summary>
        static void Glass(MeshBuilder g, string name, Transform parent)
        {
            if (g.Empty) return;
            var go = g.Build(name, parent, false);
            go.GetComponent<MeshRenderer>().sharedMaterial = Materials.Glass();
        }

        /// <summary>
        /// A bullet train's nose off end `end` (±1) of a carriage: a long, low snout, rings of a rounded section
        /// narrowing and dipping to its tip, with the cab's windscreen high on it, its stripe sweeping down the
        /// sides, and its lamps low at the tip.
        /// </summary>
        void Nose(MeshBuilder b, int end, double hl, double hw, int stripe)
        {
            const int N = 10, M = 20;
            var rings = new V3[N + 1, M];
            var norms = new V3[N + 1, M];
            for (int i = 0; i <= N; i++)
            {
                double s = (double)i / N;
                double x = end * (hl + s * NOSE);
                double w = hw * (1 - 0.82 * Math.Pow(s, 1.8));
                double zb = 0.05 + 0.12 * s * s;
                double zt = ROOF - (ROOF - 0.32) * Math.Pow(s, 1.25);
                double zc = (zb + zt) / 2, hz = (zt - zb) / 2;
                for (int j = 0; j < M; j++)
                {
                    double phi = 2 * Math.PI * j / M, co = Math.Cos(phi), si = Math.Sin(phi);
                    double e = 2.0 / 5;
                    double y = w * Math.Sign(co) * Math.Pow(Math.Abs(co), e);
                    double z = zc + hz * Math.Sign(si) * Math.Pow(Math.Abs(si), e);
                    rings[i, j] = new V3(x, z, y);
                    norms[i, j] = new V3(end * (0.25 + 0.9 * s), si, co);
                }
            }
            var tip = new V3(end * (hl + NOSE + 0.12), 0.24, 0);
            for (int i = 0; i <= N; i++)
                for (int j = 0; j < M; j++)
                {
                    int jn = (j + 1) % M;
                    double s = (i + 0.5) / N, phi = 2 * Math.PI * (j + 0.5) / M, si = Math.Sin(phi), co = Math.Cos(phi);
                    int color = BODY_C, glow = 0;
                    if (si < -0.75) color = UNDER_C;
                    else if (si > 0.35 && s > 0.12 && s < 0.5 && Math.Abs(co) < 0.85) color = CAB_GLASS_C;
                    else if (s > 0.72 && s < 0.9 && si > -0.45 && si < -0.05 && Math.Abs(co) > 0.35) { color = HEADLAMP_C; glow = HEADLAMP_C; }
                    else
                    {
                        // The stripe: low on the sides where it leaves the carriage, sweeping up to meet at the tip.
                        double band = -0.32 + 0.3 * s;
                        if (si > band - 0.09 && si < band + 0.09) color = stripe;
                    }
                    var n = norms[Math.Min(N, i), j];
                    if (i == N) b.Quad(rings[i, j], rings[i, jn], tip, tip, color, n, glow);
                    else b.Quad(rings[i, j], rings[i, jn], rings[i + 1, jn], rings[i + 1, j], color, n, glow);
                }
        }

        /// <summary>A pantograph on the roof: a frame folded up to a pan that rides the contact wire.</summary>
        static void Pantograph(MeshBuilder b)
        {
            b.Box(-0.35, -0.3, 0.35, 0.3, ROOF, ROOF + 0.04, PANTO_C);
            foreach (int sgn in new[] { -1, 1 })
            {
                // Two arms up to a knee and back to the pan, each side.
                V3 p0 = new V3(-0.25, ROOF + 0.04, sgn * 0.2), knee = new V3(0.2, ROOF + 0.2, sgn * 0.2), pan = new V3(-0.05, WIRE - 0.02, sgn * 0.2);
                Arm(b, p0, knee);
                Arm(b, knee, pan);
            }
            b.Box(-0.08, -0.4, 0.08, 0.4, WIRE - 0.03, WIRE - 0.005, PANTO_C);
        }

        static void Arm(MeshBuilder b, V3 p, V3 q)
        {
            double w = 0.015;
            b.Quad(new V3(p.x, p.h, p.y - w), new V3(q.x, q.h, q.y - w), new V3(q.x, q.h, q.y + w), new V3(p.x, p.h, p.y + w), PANTO_C, new V3(-(q.h - p.h), q.x - p.x, 0));
            b.Quad(new V3(p.x, p.h, p.y - w), new V3(q.x, q.h, q.y - w), new V3(q.x, q.h, q.y + w), new V3(p.x, p.h, p.y + w), PANTO_C, new V3(q.h - p.h, -(q.x - p.x), 0));
        }

        /// <summary>The bellows between two carriages: open sides and top, a unit long (stretched each frame to the gap).</summary>
        GameObject BuildBellows(Transform parent)
        {
            var b = new MeshBuilder(palette);
            double w = GANGWAY_HALF + 0.12;
            foreach (int sgn in new[] { -1, 1 })
            {
                double y = sgn * w;
                b.Quad(new V3(-0.5, 0.06, y), new V3(0.5, 0.06, y), new V3(0.5, EAVES - 0.04, y), new V3(-0.5, EAVES - 0.04, y), BELLOWS_C, new V3(0, 0, sgn));
                b.Quad(new V3(-0.5, 0.06, y), new V3(0.5, 0.06, y), new V3(0.5, EAVES - 0.04, y), new V3(-0.5, EAVES - 0.04, y), BELLOWS_IN_C, new V3(0, 0, -sgn));
                // Its folds.
                foreach (double fx in new[] { -0.25, 0.0, 0.25 })
                    b.Box(fx - 0.03, y - 0.012, fx + 0.03, y + 0.012, 0.06, EAVES - 0.04, BELLOWS_FOLD_C);
            }
            b.Rect(-0.5, -w, 0.5, w, FLOOR - 0.003, FLOOR_C);
            return b.Build("bellows", parent, false);
        }
    }
}

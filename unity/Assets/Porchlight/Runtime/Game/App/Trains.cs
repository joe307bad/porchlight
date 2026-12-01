// The County Loop in the game: its track, bridges and platforms drawn over the
// countryside, its two trains drawn where the timetable says they are this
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
// A rider's moves say they're aboard ("train:k:u:v") so the room lets them go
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
    public sealed class Trains
    {
        /// <summary>How high a carriage's floor is over its rails (tiles), and its walls and roof.</summary>
        const double FLOOR = 0.14, SILL = 0.42, LINTEL = 0.74, EAVES = 0.92, ROOF = 1.0;
        /// <summary>The track's parts: ballast's width, the rails' gauge (1.435 m) and how high they stand, sleepers' spacing.</summary>
        const double BALLAST = 1.5, GAUGE = 0.36, RAIL = 0.07, SLEEPERS = 0.6;
        /// <summary>The track's drawn in pieces this long (tiles), so those out of view aren't drawn.</summary>
        const double CHUNK = 120;
        /// <summary>How far a door slides open (tiles), and how fast (a share a second).</summary>
        const double SLIDE = Carriage.DOOR * 0.95, DOOR_SPEED = 2.5;

        const int BALLAST_C = 0x8a8178, SLEEPER_C = 0x5e4630, RAIL_C = 0x4c4f55, EMBANK_C = 0x7d8f55, DECK_C = 0x9a948a, PIER_C = 0xa49e94;
        const int PLATFORM_C = 0xc4bdaf, EDGE_C = 0xe8c547, BOARDS_C = 0x8b6b45, CANOPY_C = 0x40525e, POST_C = 0x55595e;
        /// <summary>The boards: their housing and screen, and the lettering's amber.</summary>
        const int HOUSING_C = 0x2b3036, SCREEN_C = 0x0c0e10;
        static readonly Color LED = new Color(1f, 0.74f, 0.25f);
        /// <summary>How often a board near you says the time again (s), and one further off (than BOARD_NEAR tiles).</summary>
        const double BOARD_EVERY = 0.5, BOARD_FAR_EVERY = 10, BOARD_NEAR = 160;
        const int BODY_C = 0xe9e1cf, UNDER_C = 0x2f3236, GLASS_C = 0x5d7487, GLASS_GLOW = 0xffe4a3, FLOOR_C = 0x8c7f70, SEAT_C = 0x6b3b3b, ROOF_C = 0xb7b2a8, DOOR_C = 0xd8d0bd;
        static readonly int[] STRIPE = { 0xc8553d, 0x3d5ac8 };

        public readonly RailLine line;
        public readonly Timetable timetable;
        public readonly RailRide ride;

        /// <summary>May the doors open for you on train `k` (the "train" unlock, or a mission's say)? Nothing's open till it's set.</summary>
        public Func<int, bool> DoorsFor = _ => false;
        /// <summary>Told when you get on (the train) and off (-1, and the station you got off at).</summary>
        public Action<int> Boarded;
        public Action<int, int> Alighted;

        readonly ExploreView view;
        readonly CountyDrive county;
        readonly GameObject root;
        readonly Palette palette = new Palette();
        readonly List<Car>[] cars = { new List<Car>(), new List<Car>() };
        readonly List<Mesh> meshes = new List<Mesh>();
        /// <summary>The station fence last handed the view: for which station, and which doors were open.</summary>
        int fenceStation = -2;
        string fenceKey;

        /// <summary>A board's faces (the lettering on each), what they say now, and when it was last said.</summary>
        sealed class Board
        {
            public readonly List<TextMeshPro> faces = new List<TextMeshPro>();
            public string text;
            public double age = double.MaxValue;
        }

        readonly List<(RailStation st, Vec2 at, Board board)> stationBoards = new List<(RailStation, Vec2, Board)>();
        readonly List<Board>[] carBoards = { new List<Board>(), new List<Board>() };

        sealed class Car
        {
            public GameObject body, roof;
            public readonly List<(Transform t, Vector3 shut, Vector3 dir)> doors = new List<(Transform, Vector3, Vector3)>();
            public double open;
        }

        public Trains(ExploreView view, CountyDrive county, Transform ground)
        {
            this.view = view;
            this.county = county;
            line = county.map.rail;
            timetable = new Timetable(line);
            ride = new RailRide(line, timetable);
            root = new GameObject("railway");
            root.transform.SetParent(ground, false);
            BuildTrack();
            foreach (var st in line.stations) BuildPlatform(st);
            for (int k = 0; k < Timetable.TRAINS; k++)
                for (int c = 0; c < Carriage.CARS; c++) cars[k].Add(BuildCar(k, c));
            view.OnFoot = OnFoot;
            view.TrainTag = () => ride.RideTag();
            view.TrainPrompt = Prompt;
            view.RemoteOnTrain = Remote;
        }

        /// <summary>Someone else aboard (their ride tag), where our copy of their train has them now.</summary>
        (Vec2 at, double heading, double floor)? Remote(string tag)
        {
            var got = RailRide.ParseTag(tag);
            var active = county.Active;
            if (got == null || active == null) return null;
            var ts = timetable.State(got.Value.train, Moment);
            var (at, h) = Train.ToWorld(line, ts, got.Value.local.x, got.Value.local.y);
            return (active.ToLocal(at), Train.Heading(line, ts, got.Value.local.x), h + FLOOR);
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

        public bool Aboard => ride.Aboard;

        // Each frame ----------------------------------------------------------------------------------------

        /// <summary>After the county's had its turn (and maybe moved you into another space): the trains placed, the station's fences, getting on.</summary>
        public void Update(double dt)
        {
            long now = Moment;
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                var ts = timetable.State(k, now);
                bool open = RailRide.DoorsOpen(ts, true);
                for (int c = 0; c < Carriage.CARS; c++)
                {
                    var car = cars[k][c];
                    var (at, f, h) = Train.CarPose(line, ts, c);
                    car.body.transform.localPosition = Coords.Map(at.x, at.y, h);
                    car.body.transform.localRotation = Quaternion.Euler(0, (float)(Math.Atan2(f.y, f.x) * 180 / Math.PI), 0);
                    // Your own train's roof is off, so you can see yourself aboard.
                    car.roof.SetActive(!(ride.Aboard && ride.train == k));
                    // Its doors slide open on the platform's side (its left) only if they're open for you, or
                    // you're watching from outside (they open for everyone else either way).
                    bool forYou = DoorsFor(k);
                    double target = open && (forYou || !(ride.Aboard && ride.train == k)) ? 1 : 0;
                    car.open = target > car.open ? Math.Min(1, car.open + dt * DOOR_SPEED) : Math.Max(0, car.open - dt * DOOR_SPEED);
                    foreach (var (t, shut, dir) in car.doors) t.localPosition = shut + dir * (float)(car.open * SLIDE);
                }
            }
            Station(now);
            Boards(now, dt);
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
            foreach (var (st, at, b) in stationBoards)
                if (Due(b, at)) Say(b, StationText(st, now, time));
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                if (carBoards[k].Count == 0) continue;
                var at = Train.CarPose(line, timetable.State(k, now), 1).at;
                // All its carriages' boards say the same: worked out once.
                string text = null;
                foreach (var b in carBoards[k])
                    if (Due(b, at)) Say(b, text ??= TrainText(k, now));
            }
        }

        static void Say(Board b, string text)
        {
            if (text == b.text) return;
            b.text = text;
            foreach (var f in b.faces) f.text = text;
        }

        string StationText(RailStation st, long now, string time)
        {
            var lines = new List<string> { $"<b>{st.name.ToUpperInvariant()}</b><pos=74%>{time}" };
            foreach (var r in RailBoards.Departures(line, timetable, st.id, now))
                lines.Add($"{r.name}<pos=36%>{r.detail}<pos=80%>{r.when}");
            return string.Join("\n", lines);
        }

        string TrainText(int k, long now)
        {
            var lines = new List<string> { $"<b>{Timetable.NAMES[k]}</b> · stops" };
            foreach (var r in RailBoards.StopsAhead(line, timetable, k, now))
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

        /// <summary>At a station: its platform's fences for the view, and through an open door aboard.</summary>
        void Station(long now)
        {
            var active = county.Active;
            var st = active != null && active.kind == SpaceKind.Station && active.station >= 0 ? line.stations[active.station] : null;
            if (st == null || ride.Aboard)
            {
                if (fenceStation != -2)
                {
                    view.Platform = null;
                    fenceStation = -2;
                }
                return;
            }
            // Rebuilt only when which doors are open (for you) changes.
            string key = "";
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                var ts = timetable.State(k, now);
                key += ts.standing == st.id && RailRide.DoorsOpen(ts, DoorsFor(k)) ? "o" : "-";
            }
            if (fenceStation != st.id || key != fenceKey)
            {
                view.Platform = ride.PlatformFence(st, new Vec2(active.x0, active.y0), now, DoorsFor);
                fenceStation = st.id;
                fenceKey = key;
            }
            var you = view.PlayerPosition;
            if (you == null || view.InCar) return;
            if (ride.TryBoard(active.ToWorld(you.Value), now, DoorsFor))
            {
                view.OnTrain = true;
                view.Platform = null;
                fenceStation = -2;
                Place(now);
                Boarded?.Invoke(ride.train);
            }
        }

        /// <summary>The view's on-foot step, while you're aboard: you walk in the train's terms, and it says where that puts you.</summary>
        bool OnFoot(Vec2? push, double dt)
        {
            if (!ride.Aboard) return false;
            long now = Moment;
            int k = ride.train;
            var ts = timetable.State(k, now);
            // Off only into the station's ground once it's the space you're in (built, and the view moved into it).
            var active = county.Active;
            bool there = ts.standing >= 0 && active != null && active.kind == SpaceKind.Station && active.station == ts.standing;
            var off = ride.Step(push, dt, now, DoorsFor(k) && there);
            if (off != null)
            {
                view.OnTrain = false;
                view.PlaceYou(active.ToLocal(off.Value), ride.walker.heading, 0, 0);
                Alighted?.Invoke(k, ts.standing);
                return true;
            }
            Place(now);
            return true;
        }

        /// <summary>You, where you are aboard, in the space you're in.</summary>
        void Place(long now)
        {
            var active = county.Active;
            var (at, h) = ride.World(now);
            view.PlaceYou(active.ToLocal(at), ride.Heading(now), ride.walker.speed, h + FLOOR);
        }

        /// <summary>Put aboard train `k` (a mission, or coming back to a ride), in the aisle of its middle carriage, or at (u, v).</summary>
        public void PutAboard(int k, Vec2? local = null)
        {
            ride.Board(k, local ?? Carriage.Aisle(Carriage.CARS / 2));
            view.OnTrain = true;
            view.Platform = null;
            fenceStation = -2;
            Place(Moment);
            Boarded?.Invoke(k);
        }

        /// <summary>Off the train wherever it is (a mission done, or leaving the county): onto the platform if it's at one, else nowhere in particular.</summary>
        public void TakeOff()
        {
            if (!ride.Aboard) return;
            var ts = timetable.State(ride.train, Moment);
            ride.Leave();
            view.OnTrain = false;
            var active = county.Active;
            if (ts.standing >= 0 && active != null)
                view.PlaceYou(active.ToLocal(RailRide.OnPlatform(line.stations[ts.standing])), 0, 0, 0);
        }

        // What to say ----------------------------------------------------------------------------------------

        string Prompt()
        {
            long now = Moment;
            if (ride.Aboard)
            {
                var ts = timetable.State(ride.train, now);
                string name = Timetable.NAMES[ride.train];
                if (ts.standing >= 0)
                {
                    string here = line.stations[ts.standing].name;
                    if (!RailRide.DoorsOpen(ts, true)) return $"{name} · {here} · the doors are shut";
                    if (!DoorsFor(ride.train)) return $"{name} · {here} · the doors don't open for you yet";
                    return $"{name} · {here} · doors open: out through one to get off";
                }
                return $"Aboard the {name} · next stop {line.stations[ts.next].name} in {Clock(ts.toNext)}";
            }
            var active = county.Active;
            if (active == null || active.kind != SpaceKind.Station || active.station < 0) return null;
            var st = line.stations[active.station];
            var you = view.PlayerPosition;
            if (you == null || !RailRide.OnPlatformAt(st, active.ToWorld(you.Value))) return null;
            var parts = new List<string>();
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                var ts = timetable.State(k, now);
                int onward = line.stations[(st.id + Timetable.DirOf(k) + line.stations.Count) % line.stations.Count].id;
                string to = line.stations[onward].name;
                if (ts.standing == st.id) parts.Add(ts.doorsOpen ? $"{Timetable.NAMES[k]} to {to}: boarding" : $"{Timetable.NAMES[k]} to {to}: leaving");
                else
                {
                    var (arrives, _) = timetable.NextAt(k, st.id, now);
                    parts.Add($"{Timetable.NAMES[k]} to {to} in {Clock((arrives - now) / 1000.0)}");
                }
            }
            string lead = DoorsFor(0) || DoorsFor(1) ? st.name : $"{st.name} · the doors won't open for you till you've done All aboard";
            return lead + " · " + string.Join(" · ", parts);
        }

        static string Clock(double seconds)
        {
            int s = Math.Max(0, Numbers.RoundInt(seconds));
            return s < 60 ? $"{s} s" : $"{s / 60}:{s % 60:00}";
        }

        // Building -------------------------------------------------------------------------------------------

        static V3 P(Vec2 p, double h) => new V3(p.x, h, p.y);

        void BuildTrack()
        {
            for (double from = 0; from < line.length; from += CHUNK)
            {
                var b = new MeshBuilder(palette);
                double to = Math.Min(line.length, from + CHUNK);
                foreach (int side in new[] { -1, 1 })
                {
                    double step = 1;
                    for (double s = from; s < to - 1e-6; s += step)
                    {
                        double s1 = Math.Min(to, s + step);
                        double h0 = line.Height(s), h1 = line.Height(s1);
                        var c0 = line.TrackAt(s, side);
                        var c1 = line.TrackAt(s1, side);
                        var a0 = line.Along(s);
                        var a1 = line.Along(s1);
                        Vec2 Off(Vec2 c, Vec2 a, double o) => new Vec2(c.x - a.y * o, c.y + a.x * o);
                        // Ballast, then each rail (its top, and its outer face).
                        b.Quad(P(Off(c0, a0, -BALLAST / 2), h0 + 0.02), P(Off(c1, a1, -BALLAST / 2), h1 + 0.02), P(Off(c1, a1, BALLAST / 2), h1 + 0.02), P(Off(c0, a0, BALLAST / 2), h0 + 0.02), BALLAST_C);
                        foreach (double g in new[] { -GAUGE, GAUGE })
                        {
                            b.Quad(P(Off(c0, a0, g - 0.03), h0 + RAIL), P(Off(c1, a1, g - 0.03), h1 + RAIL), P(Off(c1, a1, g + 0.03), h1 + RAIL), P(Off(c0, a0, g + 0.03), h0 + RAIL), RAIL_C);
                            double o = g + 0.03 * Math.Sign(g);
                            b.Quad(P(Off(c0, a0, o), h0 + 0.03), P(Off(c1, a1, o), h1 + 0.03), P(Off(c1, a1, o), h1 + RAIL), P(Off(c0, a0, o), h0 + RAIL), RAIL_C, new V3(-a0.y * Math.Sign(g), 0, a0.x * Math.Sign(g)));
                        }
                    }
                    // Sleepers.
                    for (double s = Math.Ceiling(from / SLEEPERS) * SLEEPERS; s < to; s += SLEEPERS)
                    {
                        double h = line.Height(s) + 0.035;
                        var c = line.TrackAt(s, side);
                        var a = line.Along(s);
                        var r = new Vec2(-a.y, a.x);
                        Vec2 Q(double t, double o) => new Vec2(c.x + a.x * t + r.x * o, c.y + a.y * t + r.y * o);
                        b.Quad(P(Q(-0.06, -0.55), h), P(Q(0.06, -0.55), h), P(Q(0.06, 0.55), h), P(Q(-0.06, 0.55), h), SLEEPER_C);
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
                    Vec2 Off(Vec2 c, Vec2 a, double o) => new Vec2(c.x - a.y * o, c.y + a.x * o);
                    bool overRoad = false;
                    foreach (var br in line.bridges) if (Math.Abs(line.Wrap(s - br.s + line.length / 2) - line.length / 2) < 4) overRoad = true;
                    b.Quad(P(Off(m0, a0, -w), h0 + 0.015), P(Off(m1, a1, -w), h1 + 0.015), P(Off(m1, a1, w), h1 + 0.015), P(Off(m0, a0, w), h0 + 0.015), overRoad ? DECK_C : EMBANK_C);
                    foreach (int sgn in new[] { -1, 1 })
                    {
                        double down = overRoad ? Math.Min(h0, h1) - 0.25 : 0;
                        b.Quad(P(Off(m0, a0, w * sgn), down), P(Off(m1, a1, w * sgn), down), P(Off(m1, a1, w * sgn), h1 + 0.015), P(Off(m0, a0, w * sgn), h0 + 0.015), overRoad ? DECK_C : EMBANK_C, new V3(-a0.y * sgn, 0, a0.x * sgn));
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
                b.Build($"track {Numbers.RoundInt(from)}", root.transform, false);
            }
        }

        void BuildPlatform(RailStation st)
        {
            var b = new MeshBuilder(palette);
            double h = RailLine.PLATFORM / 2, w = RailRide.HALF_WIDTH;
            V3 At(double t, double l, double hh) => P(RailRide.By(st, t, l), hh);
            void Slab(double t0, double t1, double l0, double l1, double hh, int color) => b.Quad(At(t0, l0, hh), At(t1, l0, hh), At(t1, l1, hh), At(t0, l1, hh), color);
            Slab(-h, h, -w, w, 0.04, PLATFORM_C);
            Slab(-h, h, w - 0.12, w, 0.045, EDGE_C);
            Slab(-h, h, -w, -w + 0.12, 0.045, EDGE_C);
            // The crossing's boards, over the near track at the town end.
            int town = RailRide.TownEnd(st);
            double c0 = town > 0 ? h - RailRide.CROSSING : -h, c1 = town > 0 ? h : -h + RailRide.CROSSING;
            Slab(c0, c1, w, RailRide.CROSSING_OUT + 0.6, 0.08, BOARDS_C);
            // A canopy on posts down the middle.
            foreach (double t in new[] { -4.5, -1.5, 1.5, 4.5 })
            {
                var p = RailRide.By(st, t, 0);
                b.Box(p.x - 0.05, p.y - 0.05, p.x + 0.05, p.y + 0.05, 0.04, 0.8, POST_C);
            }
            Slab(-5.5, 5.5, -w * 0.7, w * 0.7, 0.8, CANOPY_C);
            Slab(-5.5, 5.5, -w * 0.7, w * 0.7, 0.84, CANOPY_C);
            b.Build($"{st.name} platform", root.transform, true);
            // A departures board on a gantry over each end, across the platform, read from either way along it.
            Vec2 a0 = RailRide.By(st, 0, 0), a1 = RailRide.By(st, 0, 1);
            var across = new Vec2(a1.x - a0.x, a1.y - a0.y);
            float yaw = (float)(Math.Atan2(across.y, across.x) * 180 / Math.PI);
            foreach (double t in new[] { -7.5, 7.5 })
            {
                var at = RailRide.By(st, t, 0);
                var board = MakeBoard($"{st.name} departures", root.transform, Coords.Map(at.x, at.y, 0.04), yaw, 2 * w - 0.3, 0.62, 1.02, true);
                stationBoards.Add((st, at, board));
            }
        }

        Car BuildCar(int k, int c)
        {
            var car = new Car();
            var body = new MeshBuilder(palette);
            double hl = Carriage.LENGTH / 2, hw = Carriage.WIDTH / 2, t = 0.04;
            int stripe = STRIPE[k % STRIPE.Length];
            // In the carriage's own terms: x along it (its front +x), y across (its right +y), from its middle.
            body.Box(-hl + 0.3, -hw + 0.15, hl - 0.3, hw - 0.15, 0.02, FLOOR, UNDER_C);
            body.Rect(-hl, -hw, hl, hw, FLOOR, FLOOR_C);
            foreach (int side in new[] { -1, 1 })
            {
                double y0 = side < 0 ? -hw : hw - t, y1 = side < 0 ? -hw + t : hw;
                double from = -hl;
                var spans = new List<(double a, double b)>();
                foreach (double d in Carriage.DOORS)
                {
                    spans.Add((from, -hl + d - Carriage.DOOR / 2));
                    from = -hl + d + Carriage.DOOR / 2;
                }
                spans.Add((from, hl));
                foreach (var (a, bb) in spans)
                {
                    body.Box(a, y0, bb, y1, FLOOR, SILL, BODY_C);
                    body.Box(a, y0 - 0.002 * side, bb, y1 + 0.002 * side, SILL - 0.06, SILL - 0.02, stripe);
                    body.Box(a, y0, bb, y1, SILL, LINTEL, GLASS_C, null, GLASS_GLOW);
                    body.Box(a, y0, bb, y1, LINTEL, EAVES, BODY_C);
                }
                // Over each door.
                foreach (double d in Carriage.DOORS) body.Box(-hl + d - Carriage.DOOR / 2, y0, -hl + d + Carriage.DOOR / 2, y1, LINTEL, EAVES, BODY_C);
            }
            foreach (int end in new[] { -1, 1 })
            {
                double x0 = end < 0 ? -hl : hl - t, x1 = end < 0 ? -hl + t : hl;
                bool outer = c == 0 && end < 0 || c == Carriage.CARS - 1 && end > 0;
                if (outer)
                {
                    body.Box(x0, -hw, x1, hw, FLOOR, SILL, BODY_C);
                    body.Box(x0, -hw * 0.6, x1, hw * 0.6, SILL, LINTEL, GLASS_C, null, GLASS_GLOW);
                    body.Box(x0, -hw, x1, -hw * 0.6, SILL, LINTEL, stripe);
                    body.Box(x0, hw * 0.6, x1, hw, SILL, LINTEL, stripe);
                    body.Box(x0, -hw, x1, hw, LINTEL, EAVES, BODY_C);
                }
                else
                {
                    body.Box(x0, -hw, x1, -0.28, FLOOR, EAVES, BODY_C);
                    body.Box(x0, 0.28, x1, hw, FLOOR, EAVES, BODY_C);
                    body.Box(x0, -0.28, x1, 0.28, 0.7, EAVES, BODY_C);
                }
            }
            // Benches along each side.
            foreach (var (a, bb) in new[] { (0.35, 1.2), (2.0, 4.0), (4.8, 5.65) })
            {
                body.Box(-hl + a, -hw + t, -hl + bb, -hw + 0.3, FLOOR, FLOOR + 0.12, SEAT_C);
                body.Box(-hl + a, hw - 0.3, -hl + bb, hw - t, FLOOR, FLOOR + 0.12, SEAT_C);
            }
            car.body = body.Build($"{Timetable.NAMES[k]} carriage {c + 1}", root.transform, true);
            // Over each gangway (or the cab's window at the train's ends), inside, the stops ahead.
            foreach (int end in new[] { -1, 1 })
                carBoards[k].Add(MakeBoard("stops", car.body.transform, Coords.Map(end * (hl - t - 0.04), 0, 0), 90, Carriage.WIDTH - 0.3, LINTEL - 0.02, EAVES - 0.01, false));
            var roof = new MeshBuilder(palette);
            roof.Box(-hl, -hw, hl, hw, EAVES, ROOF, ROOF_C);
            car.roof = roof.Build("roof", car.body.transform, true);
            // Its doors: a leaf in each gap, sliding along towards the carriage's middle to open.
            foreach (int side in new[] { -1, 1 })
                foreach (double d in Carriage.DOORS)
                {
                    var leaf = new MeshBuilder(palette);
                    double y0 = side < 0 ? -hw : hw - t, y1 = side < 0 ? -hw + t : hw;
                    leaf.Box(-Carriage.DOOR / 2, y0, Carriage.DOOR / 2, y1, FLOOR, LINTEL, DOOR_C);
                    leaf.Box(-Carriage.DOOR / 2 + 0.06, y0 - 0.003 * side, Carriage.DOOR / 2 - 0.06, y1 + 0.003 * side, SILL, LINTEL - 0.05, GLASS_C, null, GLASS_GLOW);
                    var go = leaf.Build("door", car.body.transform, false);
                    var shut = Coords.Map(-hl + d, 0);
                    go.transform.localPosition = shut;
                    // Only the platform side's (its left) open at a station.
                    var dir = side < 0 ? Coords.Map(d < Carriage.LENGTH / 2 ? 1 : -1, 0) * 1 : Vector3.zero;
                    car.doors.Add((go.transform, shut, dir));
                }
            return car;
        }
    }
}

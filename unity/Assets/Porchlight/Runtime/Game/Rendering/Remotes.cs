// Other players in the town, as the server sends them: each drawn as the
// same rigged character the townsfolk use, posed from moves played back on
// their own clock a little in the past (Interp), with their name on a badge
// of their own colour floating over them through buildings. At the wheel they're drawn as their car, and a
// passenger is out of sight inside it, their tag stacked over the car with
// the driver's. Their cars are drawn as yours is (CarView).

using System;
using System.Collections.Generic;
using System.Linq;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Net;
using TMPro;
using UnityEngine;

namespace Porchlight.Rendering
{
    /// <summary>What the room says about another player (server/src/multiplayer/schema.ts).</summary>
    public sealed class RemoteState
    {
        public string key;
        /// <summary>The character's id: the same in every room, where the key (a session) isn't.</summary>
        public string id;
        public string name;
        public double x, y, z;
        public double rotY;
        public int anim;
        public int car;
        public string ride;
        public string appearance;
        public bool away;
        public double t;
        /// <summary>The townsfolk in their company (Explore/Company.cs's string, in the space you're in), '' for nobody.</summary>
        public string company;
        /// <summary>What they're doing with someone (Explore/Together.cs's Act, as the room writes it), '' for nothing.</summary>
        public string act;
    }

    /// <summary>Someone else on foot near you, as drawn now: for asking them for a hug, and who's sat where at a picnic.</summary>
    public struct RemoteWalker
    {
        public string key;
        public string name;
        public double x, y, heading;
        public Act act;
        /// <summary>On their feet and here: not in a car, not away.</summary>
        public bool onFoot;
    }

    public struct RemoteDriver
    {
        public string key;
        /// <summary>The driver's character id (see RemoteState.id).</summary>
        public string id;
        public string name;
        public double x, y, heading;
        /// <summary>How high their car is (tiles): a plane in the air.</summary>
        public double lift;
        public int car;
        public int riders;
    }

    /// <summary>
    /// A name tag over someone: their name on a rectangle of their own colour
    /// with a point at the bottom aimed down at them, turned to face the camera, on the
    /// Labels layer (which the renderer draws over everything). The colour comes
    /// from their key, so everyone sees the same player in the same colour.
    /// </summary>
    public sealed class NameTag
    {
        public const string LABELS_LAYER = "Labels";
        const float FONT_SIZE = 1.1f;
        const float PAD_X = 0.26f, PAD_Y = 0.12f;
        /// <summary>Half the width of the point under the box, and how far down it reaches.</summary>
        const float POINT_WIDTH = 0.16f, POINT_DEPTH = 0.2f;
        const float SCALE = 0.32f;
        /// <summary>Past this far from the camera (world units, the map view's own distance) a tag stops getting smaller on screen.</summary>
        const float SHOWN_FROM = 60;

        readonly GameObject root;
        readonly TextMeshPro text;

        public bool Visible
        {
            get => root.activeSelf;
            set { if (root.activeSelf != value) root.SetActive(value); }
        }

        public NameTag(string label, string key, Transform parent) : this(label, ColourFor(key), parent) { }

        /// <summary>A tag of a given colour (a townsperson's: the same quiet one for all). The label may be rich text, on more than one line.</summary>
        public NameTag(string label, Color colour, Transform parent)
        {
            root = new GameObject("tag " + label);
            root.transform.SetParent(parent, false);
            var content = new GameObject("badge");
            content.transform.SetParent(root.transform, false);
            var textGo = new GameObject("name");
            textGo.transform.SetParent(content.transform, false);
            text = textGo.AddComponent<TextMeshPro>();
            text.font = ModelLibrary.Instance.font;
            text.text = label;
            text.fontSize = FONT_SIZE;
            text.fontStyle = FontStyles.Bold;
            text.color = IsLight(colour) ? Coords.Hex(0x1c1b18) : Coords.Hex(0xffffff);
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.rectTransform.sizeDelta = new Vector2(4, 0.4f);
            text.sortingOrder = 2;
            var size = text.GetPreferredValues(label);
            float w = size.x + PAD_X, h = size.y + PAD_Y;
            Badge(content.transform, "plate", Badge(w, h), colour, 0.01f, 1);
            // The point's tip sits on the spot the tag is placed at.
            content.transform.localPosition = new Vector3(0, h / 2 + POINT_DEPTH, 0);
            int layer = LayerMask.NameToLayer(LABELS_LAYER);
            if (layer >= 0) foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            root.transform.localScale = Vector3.one * SCALE;
        }

        /// <summary>A bright colour of this player's own (the same on every screen).</summary>
        public static Color ColourFor(string key)
        {
            uint hash = 2166136261;
            foreach (char ch in key ?? "") hash = (hash ^ ch) * 16777619;
            float hue = (hash % 3600) / 3600f;
            return Color.HSVToRGB(hue, 0.68f, 0.96f);
        }

        static bool IsLight(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b > 0.62f;

        static void Badge(Transform parent, string name, Mesh mesh, Color colour, float z, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0, 0, z);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = Materials.Unlit(colour);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sortingOrder = order;
        }

        /// <summary>A rectangle with a triangle pointing down from the middle of its bottom edge, centred on the rectangle, drawn from both sides.</summary>
        static Mesh Badge(float w, float h)
        {
            float x = w / 2, y = h / 2;
            var verts = new List<Vector3>
            {
                new Vector3(-x, y), new Vector3(x, y), new Vector3(x, -y), new Vector3(-x, -y),
                new Vector3(-POINT_WIDTH, -y), new Vector3(POINT_WIDTH, -y), new Vector3(0, -y - POINT_DEPTH),
            };
            var front = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6 };
            var tris = new List<int>(front);
            for (int i = 0; i < front.Length; i += 3) tris.AddRange(new[] { front[i], front[i + 2], front[i + 1] });
            var mesh = new Mesh { name = "name badge" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Over the spot at map (x, y), h up. Seen from afar it keeps the size it has
        /// SHOWN_FROM away, so a player is easy to spot anywhere in the town; past the fog
        /// (or the far clip) it's drawn nearer along the same line of sight, scaled to
        /// look the same, so it's never fogged or clipped away.
        /// </summary>
        public void Place(double x, double h, double y)
        {
            var at = root.transform.parent != null ? root.transform.parent.TransformPoint(Coords.Map(x, y, h)) : Coords.Map(x, y, h);
            var cam = Camera.main;
            if (cam == null)
            {
                root.transform.position = at;
                return;
            }
            var eye = cam.transform.position;
            var ray = at - eye;
            float d = ray.magnitude;
            float limit = cam.farClipPlane * 0.9f;
            if (RenderSettings.fog) limit = Mathf.Min(limit, RenderSettings.fogStartDistance * 0.95f);
            limit = Mathf.Max(limit, cam.nearClipPlane * 4);
            float shown = Mathf.Min(d, limit);
            float grow = Mathf.Max(1, d / SHOWN_FROM);
            root.transform.position = d > 1e-4f ? eye + ray * (shown / d) : at;
            root.transform.rotation = cam.transform.rotation;
            root.transform.localScale = Vector3.one * (SCALE * grow * (d > 1e-4f ? shown / d : 1));
        }

        public void Dispose()
        {
            foreach (var f in root.GetComponentsInChildren<MeshFilter>(true)) UnityEngine.Object.Destroy(f.sharedMesh);
            UnityEngine.Object.Destroy(root);
        }
    }

    public sealed class RemotePlayers
    {
        const double PLAYER_SCALE = 1.05;
        const double CAR_LIFT = 0.035;
        /// <summary>Where a tag's point sits: just over their head, or over their car.</summary>
        const double TAG_HEIGHT = 0.56;
        const double CAR_TAG_HEIGHT = 0.4;
        /// <summary>Each passenger's tag above the last (a badge and its point).</summary>
        const double TAG_STACK = 0.24;

        sealed class Remote
        {
            public Walker walker;
            public Avatar avatar;
            public string look;
            public Interp.SnapshotBuffer buffer;
            public Interp.PlaybackClock clock;
            public double lastT;
            public NameTag tag;
            public string tagText;
            public int carModel = -1;
            public CarView car;
            public RemoteState state;
            /// <summary>Their act as last posed (a change starts a hug or high five from the beginning).</summary>
            public string posedAct = "";
            /// <summary>How high the bench they're sat on (or getting up from) is.</summary>
            public double seatFloor;
        }

        readonly Dictionary<string, Remote> remotes = new Dictionary<string, Remote>();
        readonly List<string> order = new List<string>();
        string me = "";
        readonly Transform root;
        readonly ModelLibrary library;
        double dusk;

        public RemotePlayers(Transform root, ModelLibrary library)
        {
            this.root = root;
            this.library = library;
        }

        static double Now => Time.realtimeSinceStartupAsDouble * 1000;

        /// <summary>A patch arrived: everyone in this client's view (but you).</summary>
        public void Sync(List<RemoteState> players, string me)
        {
            this.me = me;
            double now = Now;
            var seen = new HashSet<string>();
            foreach (var s in players)
            {
                seen.Add(s.key);
                remotes.TryGetValue(s.key, out var r);
                string look = Catalog.IsLook(s.appearance) ? s.appearance : Catalog.CHARACTERS[0];
                if (r != null && r.look != look)
                {
                    Drop(s.key);
                    r = null;
                }
                if (r == null) r = Spawn(s, look);
                r.state = s;
                if (s.t != r.lastT)
                {
                    r.lastT = s.t;
                    r.clock.Observe(s.t, now);
                    r.buffer.Push(new Snap { t = s.t, x = s.x, y = s.y, z = s.z, yaw = Protocol.YawFromWire(s.rotY) });
                }
            }
            foreach (var key in remotes.Keys.ToList()) if (!seen.Contains(key)) Drop(key);
        }

        /// <summary>Where cars aren't drawn on this screen (a race course you're running), or null: a driver there, car and tag, and anyone riding with them.</summary>
        public Func<double, double, bool> Hidden;
        /// <summary>Where someone aboard a train is (their ride "train:k:u:v": the space's terms, the way they face, the floor's height), from the trains here, or null.</summary>
        public Func<string, (Vec2 at, double heading, double floor)?> OnTrain;

        /// <summary>Everyone (on foot too) hidden on this screen: a mission's deserted night.</summary>
        public bool HideAll;

        /// <summary>A picnic's seat (its id, the seat): where, which way it faces and how high the bench is (with the ground under it); null if there's no such picnic here.</summary>
        public Func<string, int, (Vec2 at, double heading, double floor)?> PicnicSeat;
        /// <summary>Where you are (for someone hugging you), or null.</summary>
        public Func<Vec2?> You;
        /// <summary>Where one of the town's townsfolk is (by record), or null.</summary>
        public Func<int, Vec2?> Townsperson;

        /// <summary>Pose everyone for this frame. `myCar`: where your car is, while you're driving.</summary>
        public void Update(double dt, Vec2? myCar, double dusk)
        {
            this.dusk = dusk;
            double now = Now;
            var seat = new Dictionary<string, int>();
            var taken = new Dictionary<string, int>();
            foreach (var key in remotes.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var r = remotes[key];
                if (r.state.anim != Protocol.ANIM_RIDE || string.IsNullOrEmpty(r.state.ride)) continue;
                int n = (taken.TryGetValue(r.state.ride, out int c) ? c : 0) + 1;
                taken[r.state.ride] = n;
                seat[key] = n;
            }
            foreach (var key in order)
            {
                var r = remotes[key];
                double? t = r.clock.Advance(now, dt * 1000);
                Snap? sample = t == null ? null : r.buffer.Sample(t.Value);
                if (sample == null) continue;
                var p = sample.Value;
                var w = r.walker;
                double k = Math.Max(1e-3, dt);
                double moved = Numbers.Hypot(p.x - w.x, p.z - w.y);
                w.speed += (moved / k - w.speed) * Math.Min(1, dt * 10);
                w.rise = (p.y - w.lift) / k;
                w.x = p.x;
                w.y = p.z;
                w.lift = p.y > 0.004 ? p.y : 0;
                w.heading += Interp.TurnBetween(w.heading, p.yaw);
                // Aboard a train: where this client has the train (what they send lags it, at its speed, by a train's length).
                var aboard = OnTrain != null && r.state.ride != null && r.state.ride.StartsWith("train:") ? OnTrain(r.state.ride) : null;
                // Never somewhere that isn't a number (it'd draw them nowhere, and the way to them at NaN: #40).
                if (aboard != null && !(double.IsFinite(aboard.Value.at.x) && double.IsFinite(aboard.Value.at.y) && double.IsFinite(aboard.Value.floor))) aboard = null;
                if (aboard != null)
                {
                    w.x = aboard.Value.at.x;
                    w.y = aboard.Value.at.y;
                    w.heading = aboard.Value.heading;
                    w.floor = aboard.Value.floor;
                    w.speed = r.state.anim == Protocol.ANIM_RUN ? 4 : r.state.anim == Protocol.ANIM_WALK ? 2 : 0;
                }
                else w.floor = 0;
                bool driving = r.state.anim == Protocol.ANIM_DRIVE && r.state.car > 0;
                bool riding = r.state.anim == Protocol.ANIM_RIDE;
                var act = Act.Parse(r.state.act);
                Seat(r, act, dt);
                r.avatar.Visible = !driving && !riding && !HideAll;
                if (r.avatar.Visible)
                {
                    r.avatar.Update(w, dt);
                    Pose(r, act);
                }
                PlaceCar(r, driving);
                double height = driving ? CAR_TAG_HEIGHT : riding ? CAR_TAG_HEIGHT + TAG_STACK * (seat.TryGetValue(key, out int st) ? st : 1) : TAG_HEIGHT;
                // Aboard a train, over its floor (up on a bridge, that's well off the ground), not inside the carriage's underside.
                if (aboard != null) height += w.floor;
                r.tag.Place(w.x, height + w.lift, w.y);
                string label = r.state.away ? $"{r.state.name} (away)" : r.state.name;
                if (label != r.tagText)
                {
                    r.tag.Dispose();
                    r.tag = new NameTag(label, key, root);
                    r.tagText = label;
                    r.tag.Place(w.x, height + w.lift, w.y);
                }
                bool gone = HideAll || driving && Hidden != null && Hidden(w.x, w.y);
                if (r.car != null) r.car.Visible = !gone;
                r.tag.Visible = !gone;
            }
            foreach (var key in order)
            {
                var r = remotes[key];
                if (r.state.anim != Protocol.ANIM_RIDE || string.IsNullOrEmpty(r.state.ride)) continue;
                Vec2? car = r.state.ride == me ? myCar : remotes.TryGetValue(r.state.ride, out var d) ? new Vec2(d.walker.x, d.walker.y) : (Vec2?)null;
                if (car == null) continue;
                r.walker.x = car.Value.x;
                r.walker.y = car.Value.y;
                double height = CAR_TAG_HEIGHT + TAG_STACK * (seat.TryGetValue(key, out int st) ? st : 1);
                r.tag.Place(car.Value.x, height + r.walker.lift, car.Value.y);
                r.tag.Visible = !HideAll && (Hidden == null || !Hidden(car.Value.x, car.Value.y));
            }
        }

        /// <summary>
        /// Sat at a picnic: down onto its bench (easing, from where they stood), facing the table. Their own game puts
        /// them there too, but a moment behind; the seat itself is the same on every screen.
        /// </summary>
        void Seat(Remote r, Act act, double dt)
        {
            var w = r.walker;
            var seat = act.kind == ActKind.Sit ? PicnicSeat?.Invoke(act.picnic, act.seat) : null;
            w.sit = Math.Max(0, Math.Min(1, w.sit + (seat != null ? dt : -dt) * 3));
            double k = w.sit * w.sit * (3 - 2 * w.sit);
            // `w.floor` is what they stand on this frame (a carriage's floor aboard a train, else 0): the bench eases from
            // it and back to it. Set straight to the bench's share, stood aboard a train put them on the ground under it.
            if (seat == null)
            {
                // Getting up: off the bench as they stand.
                w.floor = Together.SittingFloor(w.floor, r.seatFloor, k);
                return;
            }
            var s = seat.Value;
            r.seatFloor = s.floor;
            w.x += (s.at.x - w.x) * k;
            w.y += (s.at.y - w.y) * k;
            w.heading += Orbit.ShortestTurn(w.heading, s.heading) * k;
            w.floor = Together.SittingFloor(w.floor, s.floor, k);
            w.lift = 0;
            w.speed = 0;
        }

        /// <summary>A hug or high five: arms round, or a hand up to meet, whoever they're with (you, someone else here, or a townsperson).</summary>
        void Pose(Remote r, Act act)
        {
            Vec2? with = null;
            if (act.IsGesture)
            {
                if (act.record >= 0) with = Townsperson?.Invoke(act.record);
                else if (act.partner == me) with = You?.Invoke();
                else if (act.partner != null && remotes.TryGetValue(act.partner, out var o)) with = new Vec2(o.walker.x, o.walker.y);
            }
            string now = act.IsGesture && with != null ? r.state.act : "";
            bool restart = now != r.posedAct && now != "";
            r.posedAct = now;
            if (now == "") r.avatar.SetGesture(ActKind.None, Vector3.zero);
            else r.avatar.SetGesture(act.kind, root.TransformPoint(Coords.Map(with.Value.x, with.Value.y)), restart);
        }

        /// <summary>Everyone on foot here (and those who aren't, marked so), as drawn now.</summary>
        public List<RemoteWalker> Walkers()
        {
            var o = new List<RemoteWalker>();
            foreach (var key in order)
            {
                var r = remotes[key];
                // Stood aboard a train is on foot too (their ride is the train's tag, not a driver's session): they can be hugged (#40).
                bool aboardTrain = r.state.ride != null && r.state.ride.StartsWith("train:");
                bool onFoot = r.state.anim != Protocol.ANIM_DRIVE && r.state.anim != Protocol.ANIM_RIDE && r.state.car == 0 && (string.IsNullOrEmpty(r.state.ride) || aboardTrain) && !r.state.away;
                o.Add(new RemoteWalker { key = key, name = r.state.name, x = r.walker.x, y = r.walker.y, heading = r.walker.heading, act = Act.Parse(r.state.act), onFoot = onFoot });
            }
            return o;
        }

        /// <summary>Everyone here, for the tracks they leave in rain and snow (a driver's are their car's).</summary>
        public void Movers(List<Weather.Mover> into)
        {
            foreach (var r in remotes.Values)
            {
                if (r.walker == null || r.state == null || r.state.anim == Protocol.ANIM_RIDE) continue;
                into.Add(new Weather.Mover
                {
                    x = r.walker.x,
                    y = r.walker.y,
                    fx = Math.Sin(r.walker.heading),
                    fy = Math.Cos(r.walker.heading),
                    wheels = r.state.anim == Protocol.ANIM_DRIVE,
                });
            }
        }

        /// <summary>Where this player is drawn now, if they're in view.</summary>
        public Vec2? PositionOf(string key) => remotes.TryGetValue(key, out var r) ? new Vec2(r.walker.x, r.walker.y) : (Vec2?)null;

        public List<RemoteDriver> Drivers()
        {
            var o = new List<RemoteDriver>();
            foreach (var key in order)
            {
                var r = remotes[key];
                if (r.state.anim != Protocol.ANIM_DRIVE || r.state.car <= 0) continue;
                int riders = 0;
                foreach (var x in remotes.Values) if (x.state.anim == Protocol.ANIM_RIDE && x.state.ride == key) riders++;
                o.Add(new RemoteDriver { key = key, id = r.state.id, name = r.state.name, x = r.walker.x, y = r.walker.y, heading = r.walker.heading, lift = r.walker.lift, car = r.state.car, riders = riders });
            }
            return o;
        }

        public void Clear()
        {
            foreach (var key in remotes.Keys.ToList()) Drop(key);
        }

        Remote Spawn(RemoteState s, string look)
        {
            var walker = new Walker(look, s.x, s.z, PLAYER_SCALE) { heading = Protocol.YawFromWire(s.rotY) };
            var avatar = Avatar.Of(look, new Rng(s.key).Next(), root);
            avatar.SnapYaw(walker.heading);
            var r = new Remote
            {
                walker = walker,
                avatar = avatar,
                look = look,
                buffer = new Interp.SnapshotBuffer(),
                clock = new Interp.PlaybackClock(),
                lastT = double.NaN,
                tag = new NameTag(s.name, s.key, root),
                tagText = s.name,
                state = s,
            };
            remotes[s.key] = r;
            order.Add(s.key);
            return r;
        }

        void Drop(string key)
        {
            if (!remotes.TryGetValue(key, out var r)) return;
            r.avatar.Dispose();
            r.tag.Dispose();
            r.car?.Dispose();
            remotes.Remove(key);
            order.Remove(key);
        }

        void PlaceCar(Remote r, bool driving)
        {
            int model = driving ? r.state.car - 1 : -1;
            if (r.car != null && r.carModel != model)
            {
                r.car.Dispose();
                r.car = null;
            }
            if (model < 0 || model >= Catalog.CARS.Length) return;
            if (r.car == null)
            {
                r.car = new CarView(library.Get(Catalog.CARS[model]), root);
                r.carModel = model;
            }
            r.car.Place(r.walker.x, r.walker.y, r.walker.heading, r.walker.lift);
            r.car.Lights(dusk);
        }
    }
}

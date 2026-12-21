// The explorable 3D town: an orthographic
// camera at an isometric-style pitch orbiting the player between 12 fixed
// headings (Q / E), tilted through fixed stops (Z / X), turned to look down the
// street (F), swung round behind you (Tab), and a close-up chase camera (V). WASD or the arrows walk (or
// auto-walk wanders the sidewalks), G / B gets in and out of cars, doors swing
// open into furnished ground floors, townsfolk stroll and traffic drives, and
// day and night blend with the street lamps (a few faulty) lighting up. Other
// players come and go through the network (NetHost); in a shared town one
// client runs the traffic and townsfolk and the rest follow it (WorldSync), so
// everyone sees the same. You have one car of your own at a time, and can ask
// for the way to another player (Find), or be shown the way somewhere by a
// mission (Guide; MissionPlay runs the mission's people and parking spots).
// Walk up to a townsperson and they stop to look at you; jump then asks them
// along, and they follow the way you go (riding along in whatever you drive)
// until you face them and jump again.

using System;
using System.Collections.Generic;
using System.Linq;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Model;
using Porchlight.Net;
using Porchlight.Rendering;
using UnityEngine;
using UnityEngine.InputSystem;
using Grid = Porchlight.Core.Grid;
using Rect = Porchlight.Explore.Rect;
using Avatar = Porchlight.Rendering.Avatar;
using Controls = Porchlight.Explore.Controls;

namespace Porchlight.App
{
    public enum CameraMode { Iso, Close }

    public enum PadAction { Car, Night, NewCharacter, Menu, Center, Characters, Cars, ChooserPick, ChooserClose, BackToMap }

    /// <summary>The local player as the network sees them. Ground is (x, z); y is height.</summary>
    public struct LocalState
    {
        public double x, y, z, yaw, speed;
        public int car;
        public string ride;
        /// <summary>When this position was worked out (ms on this client's clock).</summary>
        public double at;
    }

    /// <summary>Someone else in the town, as the room's once-a-second roll call has them.</summary>
    public struct OtherPlayer
    {
        public string key;
        public string name;
        /// <summary>Their character's id: the same from room to room (the session key isn't).</summary>
        public string id;
        public double x, y;
    }

    /// <summary>What the view shows besides the 3D scene (the minimap, street panel and notices: ExploreOverlay).</summary>
    public interface IExploreOverlay
    {
        void SetTown(TownModel model);
        void DrawMinimap(Vec2? player, Vec2[] view, Vec2? goal, List<Vec2> route);
        void SetOthers(List<Vec2> others);
        void SetHud(string street, List<Step> steps);
        void SetPrompt(string text);
        void Notify(string text);
        /// <summary>A notice that goes away by itself after a few seconds.</summary>
        void Flash(string text);
        /// <summary>A grid of choices (characters, cars) is open over the view.</summary>
        bool Choosing { get; }
        Action<Vec2> OnMinimapPick { set; }
        /// <summary>The big map (Start, or M): open over the view, with a reticle to place a waypoint.</summary>
        bool MapOpen { get; }
        void OpenMap();
        void CloseMap();
        /// <summary>Nudge the big map's reticle by (dx, dy) tiles.</summary>
        void MoveReticle(Vec2 by);
        Vec2 Reticle { get; }
        /// <summary>A point on the big map was clicked.</summary>
        Action<Vec2> OnWaypointPick { set; }
        /// <summary>Your waypoint, for the maps to mark (null: none).</summary>
        void SetWaypoint(Vec2? at);
        /// <summary>The big map's other tab (the town, or the county round it), where there's a county.</summary>
        void SwitchMapTab(int by);
        /// <summary>The big map shows the county (not the town): no reticle to move.</summary>
        bool CountyShown { get; }
        /// <summary>On the county: pick the next town that way (the stick, a push at a time).</summary>
        void StepCountyPick(Vec2 dir);
        /// <summary>On the county: directions to the town picked (A), or there now (Y).</summary>
        void CountyDirections();
        void CountyTravel();
        /// <summary>The compass: which way the camera looks (radians clockwise from north, the map's -y).</summary>
        void SetCompass(double bearing);
        /// <summary>
        /// An arrow at the edge of the view, at `at` (a share of the view's width and height, from its top left)
        /// pointing `angle` (radians, anticlockwise from right, as the screen's seen); null hides it.
        /// </summary>
        void SetPointer(Vector2? at, double angle);
    }

    public sealed partial class ExploreView : INetHost
    {
        const double VIEW_HEIGHT = 20;
        const double MIN_ZOOM = 0.35;
        const double MAX_ZOOM = 2.5;
        /// <summary>
        /// Behind the sign-in card: close in on the middle of a small town, a little
        /// lower than play, so there's little to draw on weak machines and phones (at this
        /// zoom and pitch the top of the view is about 18 tiles past the middle and a wide
        /// screen's corners about 24, inside the town).
        /// </summary>
        const double ATTRACT_ZOOM = 1.1;
        const double ATTRACT_PITCH = 30 * Math.PI / 180;
        /// <summary>How far back the orthographic camera sits (the view doesn't change with it; URP's shadows reach this far and more).</summary>
        const double CAMERA_DISTANCE = 60;
        const double SIGHT_HEIGHT = 0.26;
        const double HEADING_SMOOTHING = 1.2;
        const double CHASE_DISTANCE = 2.4;
        const double CHASE_MIN = 1.1;
        const double CHASE_MAX = 8;
        const double CHASE_FOV = 50;
        const double CHASE_LOOK_HEIGHT = 0.42;
        const double CHASE_LOOK_AHEAD = 0.6;
        /// <summary>
        /// The close camera sees this far into a haze and no further: drawing the whole
        /// town to the horizon cost too much frame time.
        /// </summary>
        const double FOG_NEAR = 22;
        const double FOG_FAR = 60;
        /// <summary>How far from what the close camera looks at townsfolk are drawn: its fog's end, plus the camera's distance behind and a margin.</summary>
        const double PEOPLE_REACH = FOG_FAR + CHASE_MAX + 4;
        /// <summary>How far from you rooms are furnished behind their windows (further off they're dark glass).</summary>
        const double INTERIOR_REACH = 24;
        const double DOOR_REACH = 0.85;
        const double DOOR_SPEED = 3;
        /// <summary>How close on foot a room's keeper is about (rooms themselves are always there).</summary>
        const double ROOM_NEAR = 2.5;
        static readonly double ROOM_PITCH = (55 * Math.PI) / 180;
        const double ROOM_MARGIN = 1.35;
        const double CHASE_TILT_GUESS = 0.3;
        const double PLAYER_SCALE = 1.05;
        const double CAR_REACH = 1.0;
        const double DRIVING_CHASE = 1.7;
        const double PAD_SWING_RATE = 2.4;
        const double PAD_ZOOM_RATE = 1.4;
        /// <summary>How fast a turn of the close camera (right stick, Q / E) comes in, on foot.</summary>
        const double FOOT_SWING = 8;

        static readonly Dictionary<Key, (int x, int y)> KEYS = new Dictionary<Key, (int, int)>
        {
            [Key.W] = (0, -1), [Key.UpArrow] = (0, -1),
            [Key.S] = (0, 1), [Key.DownArrow] = (0, 1),
            [Key.A] = (-1, 0), [Key.LeftArrow] = (-1, 0),
            [Key.D] = (1, 0), [Key.RightArrow] = (1, 0),
        };

        sealed class MyCar
        {
            public Vehicle car;
            public CarView view;
            public bool seeThrough;
        }

        sealed class Keeper
        {
            public Walker walker;
            public Avatar avatar;
        }

        readonly Camera camera;
        readonly ModelLibrary library;
        readonly Sky sky;
        readonly IExploreOverlay overlay;
        readonly GameInput input;

        public TownWorld world;
        RemotePlayers remotes;
        string riding;
        /// <summary>
        /// The character driving the car we're riding in: driving into the next room of the county they
        /// get a new key there (a new session), and this is how we find them again.
        /// </summary>
        string ridingWith;
        /// <summary>
        /// Where the car was last seen and how it was going: while it's out of sight (its driver's into the
        /// next room a moment before we are), we roll on with it (RideFollow).
        /// </summary>
        readonly RideFollow ride = new RideFollow();
        /// <summary>
        /// Settled in a room, with the space ahead built: a car out of sight now is gone (the app says; null:
        /// always). Between rooms, or waiting at the edge of a town still being built, it's only out of sight.
        /// </summary>
        public Func<bool> RideSettled;
        public Func<double, double, bool> TeleportHook;
        Player player;
        Avatar playerAvatar;
        readonly List<Pedestrian> people = new List<Pedestrian>();
        readonly List<Avatar> avatars = new List<Avatar>();
        /// <summary>Townsfolk following you, first nearest; the way you've walked (newest last), for them to follow along.</summary>
        readonly List<Pedestrian> followers = new List<Pedestrian>();
        readonly List<Vec2> trail = new List<Vec2>();
        /// <summary>The townsperson who's stopped to look at you (jump asks them along), or null.</summary>
        Pedestrian noticing;

        /// <summary>
        /// Asks the server who's in a townsfolk record (where the server runs the town): their name and what they're
        /// doing, or nulls. Set by the app while it's in a room; null otherwise.
        /// </summary>
        public Action<int, Action<string, string>> AskWho;
        /// <summary>Seconds by someone before their tag comes up, how near counts (tiles), and how often what they're doing is looked at again.</summary>
        const double NAME_DELAY = 0.9, NAME_REACH = 1.6, NAME_REFRESH = 2;
        /// <summary>Where the tag's point sits over a townsperson's head, at their own scale (as RemotePlayers' over a player's).</summary>
        const double NAME_HEIGHT = 0.54;
        /// <summary>The townsperson you're by, how long you've been by them, their tag, and the answers' count (a late one for someone else is dropped).</summary>
        Pedestrian naming;
        double namingFor, namedAt;
        NameTag nameTag;
        string nameLabel;
        int nameAsks;
        bool followersAboard;
        Vec2? lastSpot;
        /// <summary>How near a townsperson notices you, how far back a follower can be sent off from, and the trail's spacing and length (tiles).</summary>
        const double NOTICE = 1.0;
        const double SEND_OFF = 1.6;
        const double TRAIL_STEP = 0.12;
        const double TRAIL_LENGTH = 14;
        /// <summary>Each follower after the first keeps this much further back.</summary>
        const double FOLLOW_SPACING = 0.55;
        Traffic traffic;
        Fleet fleet;
        /// <summary>The junctions' traffic signals (lit by the town's own stages) and stop signs.</summary>
        Signage signage;
        MarketStalls market;
        /// <summary>
        /// Where the traffic's cars, signs and stalls came from, made ahead (CountyDrive): handed back, not
        /// destroyed, when you leave the town. Null if they were made here.
        /// </summary>
        StreetLife streets;
        /// <summary>The traffic was started ahead (StreetLife.started): run here, it's first caught up to the time now...</summary>
        bool catchUp;
        /// <summary>The town's life being begun (or made again and begun) a share a frame, where that's seconds at once (Lean.WarmByFrame).</summary>
        IEnumerator<string> lifeSteps;
        /// <summary>...this much work (ms) a frame (Traffic.CatchUp).</summary>
        const double CATCH_UP_MS = 4;
        CameraMode mode = CameraMode.Iso;
        double chaseYawNow;
        /// <summary>At the wheel, how far the close camera's turned aside from behind the car; on foot, a turn of it still to come in.</summary>
        double chaseSwing;
        bool chaseInCar;
        double chaseDistance = CHASE_DISTANCE;
        double shownChaseDistance = CHASE_DISTANCE;
        /// <summary>The chase camera's distance after walls pull it in, eased (PlaceChase).</summary>
        double chaseReach = CHASE_DISTANCE;
        Vector3 chasePos;
        Vector3 chaseLook;
        int? room;
        readonly Dictionary<int, Keeper> keepers = new Dictionary<int, Keeper>();
        readonly HashSet<int> shownRooms = new HashSet<int>();
        readonly HashSet<int> wantedRooms = new HashSet<int>();
        int roomTurn;
        /// <summary>The overhead camera's heading as you started to move, held while you keep moving (so a camera turn mid-walk doesn't turn you).</summary>
        double inputYaw = Orbit.StopYaw(Orbit.DEFAULT_STOP);
        int isoTilt = Orbit.DEFAULT_ISO_TILT;
        int chaseTilt = Orbit.DEFAULT_CHASE_TILT;
        double pitch = Orbit.TiltPitch(Orbit.ISO_TILTS, Orbit.DEFAULT_ISO_TILT);
        double yaw = Orbit.StopYaw(Orbit.DEFAULT_STOP);
        double targetYaw = Orbit.StopYaw(Orbit.DEFAULT_STOP);
        double zoom = 1;
        double shownZoom = 1;
        Vector3 focus;
        readonly Follow focusFollow = new Follow(8);
        readonly Follow lookFollow = new Follow(10);
        double simAt;
        bool night;
        byte[] open = new byte[0];
        bool streetsOnly;
        bool hidden;
        double sightTimer;
        Vec2? walkDir;
        GameObject route;
        double routeTimer;
        bool background;
        double dusk;
        double time;
        double[] lampLevels = new double[0];
        bool snap = true;
        readonly List<Key> held = new List<Key>();
        PadState padState = PadState.Idle;
        /// <summary>The left stick clicked while moving: sprint until you stop.</summary>
        bool sprintLatch;
        readonly Flick lookFlickX = new Flick();
        readonly Flick lookFlickY = new Flick();
        readonly Flick moveFlick = new Flick();
        bool shift;
        bool space;
        bool steering;
        public Action<PadAction> OnPadAction;
        /// <summary>Something over the town (the Journal) has the controller.</summary>
        public bool PadHeld;
        /// <summary>
        /// Where you come in at, if at your own front door: asked as the server says
        /// you've joined, told whether it has somewhere you were in this town (null: there or the town's spawn point).
        /// </summary>
        public Func<bool, (Vec2 at, double heading)?> HomeDoor;
        readonly List<MyCar> cars = new List<MyCar>();
        /// <summary>Rain and snow over this town (asked for whatever town it is: wantRain, wantSnow).</summary>
        Weather weather;
        bool wantRain, wantSnow;
        readonly List<Weather.Mover> movers = new List<Weather.Mover>();
        int? driving;
        AutoDrive autoDrive;
        public Action OnAutoChange;
        public Action<bool> OnCarChange;
        readonly HashSet<int> takenParked = new HashSet<int>();
        /// <summary>Running the traffic and townsfolk here (alone, or the room's host), rather than following the host's.</summary>
        bool authority = true;
        readonly WorldSync sync = new WorldSync();
        /// <summary>How many townsfolk the town starts with (more join: drivers put out of their cars).</summary>
        int basePeople;
        /// <summary>The town's cars someone has taken ("p3", "t12"), applied here.</summary>
        readonly HashSet<string> taken = new HashSet<string>();
        bool takenSynced;
        /// <summary>A parked or traffic car got into ("p3", "t12"): the network tells everyone.</summary>
        public Action<string> OnTake;
        /// <summary>Night or day changed (by someone in the room, or here).</summary>
        public Action OnNightChange;
        List<OtherPlayer> others = new List<OtherPlayer>();
        readonly Dictionary<string, CarView> othersParked = new Dictionary<string, CarView>();
        readonly Dictionary<string, Vec2> othersParkedAt = new Dictionary<string, Vec2>();
        /// <summary>Who we're finding the way to, the way there and its directions.</summary>
        string finding;
        List<Vec2> findRoute = new List<Vec2>();
        List<Step> findSteps;
        double findTimer;
        /// <summary>A spot picked on the big map to be shown the way to (instead of a player), until you get there.</summary>
        Vec2? waypoint;
        /// <summary>The stick's been pushed to pick a town on the county map, and not let go yet.</summary>
        bool countyStick;
        /// <summary>How close counts as there (tiles), and how fast the big map's reticle moves at full stick (tiles a second, per 100 tiles of town).</summary>
        const double WAYPOINT_REACHED = 1.0;
        const double RETICLE_RATE = 45;
        GameObject findPath;
        Palette findPalette;
        /// <summary>The finder's target left the room (their session key, as it was).</summary>
        public Action<string> OnFindLost;
        /// <summary>Where a mission is showing the way to (Guide), and what to call it.</summary>
        Func<Vec2?> guideTo;
        string guideName;
        /// <summary>
        /// Directions across the county (Trip): asked each second, from where you are in the space you're in,
        /// where to head in it and what's there; `final` once it's the place itself. Kept from space to space.
        /// </summary>
        Func<Vec2, (Vec2 at, string name, bool final, List<Vec2> ahead)?> trip;
        (Vec2 at, string name, bool final, List<Vec2> ahead)? tripStop;
        /// <summary>The trip's done (you got there) or stopped.</summary>
        public Action OnTripEnd;
        /// <summary>A spot's been picked on the big map to be shown the way to (a click, or the pad's A).</summary>
        public Action OnWaypointSet;
        /// <summary>How close to the place counts as there, on a trip (tiles): parked out front will do.</summary>
        const double TRIP_REACHED = 3.0;
        /// <summary>Besides you, who opens doors by walking up to them (a mission's people).</summary>
        public readonly List<Vec2> DoorOpeners = new List<Vec2>();
        bool inDialogue;
        /// <summary>The pad's A, before it's a jump: true if it was used (to talk to someone).</summary>
        public Func<bool> OnPadA;
        /// <summary>A prompt that wins over the view's own (null: none).</summary>
        public Func<string> PromptOverride;
        /// <summary>Where a mission has the camera (a close-up camera at `at` looking at `look`, world space), while it returns one.</summary>
        public Func<(Vector3 at, Vector3 look)?> CameraOverride;
        /// <summary>Somewhere a mission wants you to go (map x, y and height): an arrow at the edge of the screen points there while it's out of sight.</summary>
        public Func<Vector3?> PointerTarget;
        /// <summary>The sign-in screen's town: no controls, an auto walk and a slowly turning camera.</summary>
        public bool Attract;
        /// <summary>
        /// In the county (CountyDrive): towns are built without the slab round them, and beyond the
        /// space you're in is open country (in its terms, x and y), where a plane can fly low and land.
        /// </summary>
        public bool InCounty;
        public Func<double, double, bool> Countryside;
        /// <summary>
        /// In the county, whether you can stand at (x, y) on foot off the map of the space you're in (in its terms): the
        /// open country's level grass, and the spaces round this one (CountyWalk). Null: you keep to the map.
        /// </summary>
        public Func<double, double, bool> OnFootBeyond;
        /// <summary>In the county, how high the hills rise at (x, y) in the space's terms (tiles; 0 on the flat): no driving or walking up them, and a plane keeps over them.</summary>
        public Func<double, double, double> Rise;
        bool Hilly(double x, double y) => Rise != null && Rise(x, y) >= Porchlight.County.CountyTerrain.LEVEL;
        /// <summary>The weather settling on a space you've just driven into, a step a frame.</summary>
        IEnumerator<string> settling;
        public ModelLibrary Library => library;
        Func<double, double, bool> canDrive = (x, y) => false;
        /// <summary>Where a plane may roll on the ground: where a car may, and (in the county) the open country off the map.</summary>
        Func<double, double, bool> canTaxi = (x, y) => false;
        Func<double, double, bool> canSail = (x, y) => false;
        /// <summary>What's drawn as sidewalk or road, short of sheds and hangars: walkable where it overhangs a closed tile (the water's edge).</summary>
        Func<double, double, bool> walkPaved;
        /// <summary>How low a plane may fly over each tile: clear of the roofs.</summary>
        float[] skyFloor = new float[0];
        /// <summary>How far above a roof a plane keeps.</summary>
        const double ROOF_CLEARANCE = 0.6;
        /// <summary>Higher than this (tiles, over a jump's top) you're up on a roof, not in the rooms under it.</summary>
        const double ROOF_LIFT = 0.6;
        double hudTimer;
        int? street;
        List<Step> steps;
        readonly Rng autoRng = new Rng("auto-walk");
        double last;
        /// <summary>Hosting: the town's traffic is stepped once this much time is owed, or on a frame's last slice.</summary>
        const double TRAFFIC_STEP = 0.1;
        double trafficOwed;
        bool lastSlice = true;
        double lastFrame;
        /// <summary>The part of the screen the view draws in (pixels, origin bottom left).</summary>
        public UnityEngine.Rect viewport;

        public ExploreView(Camera camera, ModelLibrary library, IExploreOverlay overlay, GameInput input)
        {
            this.camera = camera;
            this.library = library;
            this.overlay = overlay;
            this.input = input;
            sky = new Sky(camera);
            // A click on the minimap opens the big map (where a click sets a waypoint); it doesn't move you.
            overlay.OnMinimapPick = _ => { if (world != null && !overlay.MapOpen) overlay.OpenMap(); };
            overlay.OnWaypointPick = SetWaypoint;
            input.KeyDown += OnKeyDown;
            input.KeyUp += OnKeyUp;
            input.Blur += () =>
            {
                held.Clear();
                shift = false;
                space = false;
            };
            last = lastFrame = Now;
        }

        static double Now => Time.realtimeSinceStartupAsDouble * 1000;

        /// <summary>Build the scene for a town (replacing any previous one) and fill the sidewalks with people.</summary>
        public void SetTown(TownModel model)
        {
            foreach (var _ in SetTownSteps(model)) { }
        }

        /// <summary>SetTown a part at a time, each named once it's done. Don't update the view till it's through.</summary>
        public IEnumerable<string> SetTownSteps(TownModel model)
        {
            weather?.Dispose();
            weather = null;
            remotes?.Clear();
            world?.Dispose();
            fleet?.Dispose();
            signage?.Dispose();
            market?.Dispose();
            // Gone with the old town, and forgotten too: Populate makes the new town's only if there's no traffic, so the
            // old town's (left over from a town you were in) kept a destroyed fleet drawn every frame (an exception each
            // one), the old town's people walking the new one's streets, and a host sending the old town's cars.
            fleet = null;
            signage = null;
            market = null;
            traffic = null;
            catchUp = false;
            lifeSteps = null;
            streets = null;
            SetNameTag(null);
            naming = null;
            foreach (var a in avatars) a?.Dispose();
            unmade.Clear();
            playerAvatar?.Dispose();
            foreach (var k in keepers.Values) k.avatar.Dispose();
            keepers.Clear();
            shownRooms.Clear();
            room = null;
            foreach (var c in cars) RemoveCar(c);
            cars.Clear();
            driving = null;
            riding = null;
            autoDrive = null;
            takenParked.Clear();
            taken.Clear();
            takenSynced = false;
            sync.Clear();
            foreach (var v in othersParked.Values) v.Dispose();
            othersParked.Clear();
            othersParkedAt.Clear();
            finding = null;
            waypoint = null;
            overlay.SetWaypoint(null);
            overlay.CloseMap();
            guideTo = null;
            trip = null;
            tripStop = null;
            findRoute = new List<Vec2>();
            findSteps = null;
            ClearFindPath();
            ClearRoute();
            DoorOpeners.Clear();
            Obstacles.Clear();
            avatars.Clear();
            people.Clear();
            followers.Clear();
            trail.Clear();
            noticing = null;
            followersAboard = false;
            ForgetCompany();
            lastSpot = null;
            player = null;
            playerAvatar = null;
            world = new TownWorld(model, library, stepwise: true, inCounty: InCounty);
            remotes = new RemotePlayers(world.root.transform, library) { OnTrain = tag => RemoteOnTrain?.Invoke(tag) };
            WireTogether();
            yield return "layout";
            foreach (var part in world.Build()) yield return part;
            snap = true;
            Ways();
            yield return "ways";
            // Its traffic a part at a time: in one go, Bransel's was 0.6 s and 260 MB of garbage in a frame on the web.
            Traffic fresh = null;
            if (!model.IsRoad)
                foreach (var part in StreetLife.NewTrafficSteps(model, world.layout, t => fresh = t)) yield return "traffic " + part;
            Populate(null, fresh);
            yield return "people";
            weather = new Weather(world) { Rain = wantRain, Snow = wantSnow };
            foreach (var step in weather.Settle()) yield return step;
        }

        /// <summary>
        /// Where you can walk, drive, sail and fly in a space, worked out before you get there (CountyDrive does
        /// it once the space is built): what Ways would, so driving into the space doesn't stop the game for it.
        /// </summary>
        public sealed class PreparedWays
        {
            public byte[] open;
            public Func<double, double, bool> paved, drivable, sailable;
            public float[] skyFloor;

            /// <summary>
            /// A part at a time; it touches nothing of Unity's, so it can go off the main thread. `rise`: how high
            /// the county's hills are at (x, y) in the space's terms.
            /// </summary>
            public static IEnumerable<string> Prepare(TownWorld world, Func<double, double, double> rise, PreparedWays into)
            {
                var model = world.model;
                foreach (var _ in Vehicle.PavedSteps(model, world.layout, pv => into.paved = pv)) yield return "paved";
                yield return "paved";
                into.drivable = Vehicle.Drivable(model, world.layout, into.paved);
                into.sailable = Vehicle.Sailable(model, world.layout, into.paved);
                yield return "drivable";
                into.open = WalkMaskOf(world, (x, y) => rise != null && rise(x, y) >= Porchlight.County.CountyTerrain.LEVEL);
                yield return "walkable";
                into.skyFloor = SkyFloorOf(world);
                yield return "sky";
            }
        }

        /// <summary>Where you can walk, drive, sail and fly in the town on screen (`pre`: worked out already).</summary>
        void Ways(PreparedWays pre = null)
        {
            var model = world.model;
            open = streetsOnly || pre?.open == null ? WalkMask() : pre.open;
            var paved = pre?.paved ?? Vehicle.Paved(model, world.layout);
            var use = world.layout.use;
            int width = model.width;
            walkPaved = (x, y) =>
            {
                if (!paved(x, y)) return false;
                byte u = use[Grid.Index((int)Math.Floor(x), (int)Math.Floor(y), width)];
                return u != Use.SHED && u != Use.HANGAR;
            };
            var drivable = pre?.drivable ?? Vehicle.Drivable(model, world.layout, paved);
            int w = model.width, h = model.height;
            // A car keeps to the map (in the county it goes on to the next space by road, handed over
            // before the edge), and on a highway's stretch to its verge. Off the map, in the county, is
            // open country only for a plane: it comes down in a field and taxis there.
            canDrive = (x, y) => x > 0.05 && y > 0.05 && x < w - 0.05 && y < h - 0.05 && drivable(x, y) && !Hilly(x, y) && !model.OffVerge(x, y);
            canTaxi = (x, y) => x > 0.05 && y > 0.05 && x < w - 0.05 && y < h - 0.05 ? drivable(x, y) && !Hilly(x, y) : Countryside != null && Countryside(x, y) && !Hilly(x, y);
            canSail = pre?.sailable ?? Vehicle.Sailable(model, world.layout, paved);
            skyFloor = pre?.skyFloor ?? SkyFloor();
            overlay.SetTown(model);
        }

        /// <summary>The town's traffic and townsfolk (a stretch of highway, the junction or a plot has none).</summary>
        void Populate(StreetLife made = null, Traffic fresh = null)
        {
            var model = world.model;
            catchUp = false;
            lifeSteps = null;
            if (model.IsRoad)
            {
                traffic = null;
                basePeople = 0;
                return;
            }
            // The town's life: its people's days (their cars and walks drawn in the traffic's slots), by the
            // town clock, the same in every player's game and on the server (sim/SimTown.cs, in this order).
            // Made ahead (CountyDrive), driving into the town: it was most of a second of the frame you crossed into a big one.
            if (made != null && made.Made)
            {
                bool started = made.traffic != null && made.started;
                var t = made.traffic ?? StreetLife.NewTraffic(model, world.layout);
                if (made.traffic == null) Debug.Log($"county: {model.seed}'s traffic wasn't ready ahead; made as you drove in");
                made.traffic = null;
                if (made.Bind(t))
                {
                    traffic = t;
                    catchUp = started;
                    streets = made;
                    fleet = made.fleet;
                    signage = made.signage;
                    market = made.market;
                }
                else made.Dispose();
            }
            if (traffic == null)
            {
                traffic = fresh ?? StreetLife.NewTraffic(model, world.layout);
                fleet = new Fleet(traffic, library, world.root.transform);
                signage = new Signage(traffic.life.net, library, world.root.transform);
                market = new MarketStalls(model, traffic.life.market, library, world.root.transform);
                // Handed back on leaving the town, like those made ahead: in the county it's kept for coming back.
                streets = new StreetLife { fleet = fleet, signage = signage, market = market };
            }
            // The town's people on their way somewhere (hidden while indoors); everyone out has a day of their own
            // (no wanderers: a stroll is a Walk in someone's plan). Drawn a few a frame (MakeAvatars).
            var seeds = new Rng($"{model.seed}::walker-avatars");
            foreach (var w in traffic.walkers)
            {
                unmade.Add((people.Count, seeds.Next()));
                people.Add(w);
                avatars.Add(null);
            }
            basePeople = people.Count;
        }

        /// <summary>Townsfolk not drawn yet (their place in `people`, and their avatar's seed), and how many are drawn a frame.</summary>
        readonly List<(int index, double seed)> unmade = new List<(int, double)>();
        const int AVATARS_A_FRAME = 6;

        void MakeAvatars(int n)
        {
            while (n-- > 0 && unmade.Count > 0 && world != null)
            {
                var (i, seed) = unmade[0];
                unmade.RemoveAt(0);
                if (i < people.Count && avatars[i] == null) avatars[i] = Avatar.Of(people[i].look, seed, world.root.transform);
            }
        }

        /// <summary>
        /// Drive (or walk, or fly) on into the next space of the county, built already beside this one:
        /// it's `dx`, `dy` tiles on from this one's corner. You and whatever you're driving carry on, moved
        /// into its terms; the town you've left keeps nothing of yours (its traffic, its people, your other
        /// cars, any route). The camera moves with everything (CountyDrive moves the spaces' roots), so
        /// nothing on screen jumps.
        /// </summary>
        public StreetLife SwitchSpace(TownWorld next, double dx, double dy, PreparedWays ways = null, StreetLife made = null)
        {
            // The scene moves by this (the space ahead comes to the origin).
            var scene = new Vector3((float)-dx, 0, (float)dy);
            var falling = weather;
            weather = null;
            settling = null;
            remotes?.Clear();
            // The town's cars, signs and stalls: handed back for coming back (its cars hidden), not destroyed (a big
            // town's all at once was a long frame going out of it too).
            var left = streets;
            streets = null;
            if (left != null) fleet?.HideAll();
            else
            {
                fleet?.Dispose();
                signage?.Dispose();
                market?.Dispose();
            }
            fleet = null;
            signage = null;
            market = null;
            SetNameTag(null);
            naming = null;
            traffic = null;
            foreach (var a in avatars) a?.Dispose();
            unmade.Clear();
            avatars.Clear();
            people.Clear();
            followers.Clear();
            trail.Clear();
            noticing = null;
            followersAboard = false;
            ForgetCompany();
            foreach (var k in keepers.Values) k.avatar.Dispose();
            keepers.Clear();
            shownRooms.Clear();
            room = null;
            var keep = driving != null ? cars[driving.Value] : null;
            foreach (var c in cars) if (c != keep) RemoveCar(c);
            cars.Clear();
            if (keep != null)
            {
                cars.Add(keep);
                driving = 0;
            }
            if (autoDrive != null)
            {
                autoDrive = null;
                OnAutoChange?.Invoke();
            }
            takenParked.Clear();
            taken.Clear();
            takenSynced = false;
            sync.Clear();
            foreach (var v in othersParked.Values) v.Dispose();
            othersParked.Clear();
            othersParkedAt.Clear();
            // Someone you're being shown the way to stays so (they're in the same room, or the next one takes
            // over): where they were, in the new space's terms, till the roll call says again.
            others = others.Select(o =>
            {
                o.x -= dx;
                o.y -= dy;
                return o;
            }).ToList();
            waypoint = null;
            overlay.SetWaypoint(null);
            guideTo = null;
            // A trip carries on into the next space: where to head is asked afresh, in its terms. Until
            // then the way shown stays as it is (on the space behind, which moves with everything else),
            // and is drawn again over it in a frame, so the dots never stop and start.
            tripStop = null;
            findTimer = 0;
            if (trip != null || finding != null)
            {
                findRoute = findRoute.Select(q => new Vec2(q.x - dx, q.y - dy)).ToList();
            }
            else
            {
                findRoute = new List<Vec2>();
                findSteps = null;
                ClearFindPath();
            }
            ClearRoute();
            DoorOpeners.Clear();
            Obstacles.Clear();
            lastSpot = null;

            // You, in the new space's terms, drawn in it.
            if (player != null)
            {
                player.x -= dx;
                player.y -= dy;
                if (player.IsAuto) player.StartAuto(next.sidewalks, autoRng);
            }
            // Riding with a car out of sight, rolling on from where it was last seen: that spot moves too (left
            // where it was, the next frame put you back by the width of the space you'd left).
            ride.Shift(dx, dy);
            if (keep != null)
            {
                keep.car.x -= dx;
                keep.car.y -= dy;
                keep.view.root.transform.SetParent(next.root.transform, false);
            }
            playerAvatar?.root.transform.SetParent(next.root.transform, false);
            // The camera's smoothing too: map terms are (x, height, map y); the scene's are (x, height, -map y).
            focus -= new Vector3((float)dx, 0, (float)dy);
            focusFollow.Shift(-dx, 0, -dy);
            lookFollow.Shift(-dx, 0, -dy);
            chasePos += scene;
            chaseLook += scene;
            camera.transform.position += scene;
            sky.Shift(-scene);

            world = next;
            remotes = new RemotePlayers(world.root.transform, library) { OnTrain = tag => RemoteOnTrain?.Invoke(tag) };
            ShiftTogether(dx, dy);
            WireTogether();
            Ways(ways);
            // On foot somewhere this space won't have you (a stretch of highway overlaps a town's edge, but
            // each space knows only its own trees, walls and water): out to the nearest spot it will, or
            // every step from there is refused and you can't move.
            if (player != null && keep == null && riding == null && !OnTrain && !player.IsAuto && open.Length > 0 && !Player.Standable(player.x, player.y, open, world.model, world.solids, walkPaved, OnFootBeyond))
            {
                var to = StandableNear(new Vec2(player.x, player.y));
                player.x = to.x;
                player.y = to.y;
                player.Halt();
            }
            Populate(made);
            // The weather goes on as it was: the rain in the air, how wet and grey, carried over.
            weather = new Weather(world) { Rain = wantRain, Snow = wantSnow };
            if (falling != null)
            {
                falling.HandOn(weather, scene);
                falling.Dispose();
            }
            else settling = weather.Settle().GetEnumerator();
            return left;
        }

        /// <summary>Raining, snowing, both, or neither (sunny). Kept from town to town.</summary>
        public void SetWeather(bool rain, bool snow)
        {
            wantRain = rain;
            wantSnow = snow;
            if (weather == null) return;
            weather.Rain = rain;
            weather.Snow = snow;
        }

        public string WeatherReport() => weather?.Report() ?? "no weather";

        void UpdateWeather(double dt)
        {
            if (weather == null) return;
            movers.Clear();
            if (player != null && !InCar && player.speed > 0.05) movers.Add(Foot(player));
            foreach (var c in cars)
                if (Math.Abs(c.car.speed) > 0.05) movers.Add(Wheels(c.car.x, c.car.y, c.car.heading));
            foreach (var p in people)
                if (p.speed > 0.05 && !p.hidden) movers.Add(Foot(p));
            if (traffic != null)
                foreach (var c in traffic.cars)
                    if (c.speed > 0.05 && !c.hidden && !c.taken) movers.Add(Wheels(c.x, c.y, c.heading));
            remotes?.Movers(movers);
            float span = camera.orthographic ? camera.orthographicSize * 2 * (float)Aspect : 30;
            weather.Update(dt, WorldOf(focus.x, focus.y, focus.z), span, (float)dusk, movers);
        }

        // Walkers face (sin, cos) of their heading; cars (cos, sin).
        static Weather.Mover Foot(Walker w) =>
            new Weather.Mover { x = w.x, y = w.y, fx = Math.Sin(w.heading), fy = Math.Cos(w.heading) };

        static Weather.Mover Wheels(double x, double y, double heading) =>
            new Weather.Mover { x = x, y = y, fx = Math.Cos(heading), fy = Math.Sin(heading), wheels = true };

        /// <summary>Put a new character with the given look at the town's spawn point (or swap the look in place).</summary>
        public void Spawn(string look)
        {
            if (world == null) return;
            GetOut();
            var keep = player;
            var at = keep != null ? new Vec2(keep.x, keep.y) : world.model.spawn;
            bool wasAuto = keep?.IsAuto ?? false;
            playerAvatar?.Dispose();
            player = new Player(look, at.x, at.y, PLAYER_SCALE) { pace = keep?.pace ?? 1 };
            if (keep != null) player.heading = keep.heading;
            DrawPlayer();
            if (wasAuto) player.StartAuto(world.sidewalks, autoRng);
            if (keep == null) snap = true;
        }

        /// <summary>You as you're drawn: your character, or what a mission has made you look like.</summary>
        void DrawPlayer()
        {
            playerAvatar?.Dispose();
            string look = lookOverride ?? player.look;
            playerAvatar = Avatar.Of(look, 0, world.root.transform);
            playerAvatar.SeeThrough();
            playerAvatar.SnapYaw(player.heading);
        }

        string lookOverride;

        /// <summary>What you look like for now, in place of your character (a mission's: a character or an animal); null to be yourself. Others still see your character.</summary>
        public string LookOverride
        {
            get => lookOverride;
            set
            {
                if (value == lookOverride) return;
                lookOverride = value;
                if (player != null && world != null) DrawPlayer();
            }
        }

        /// <summary>Fences you can't walk through on foot (a mission's race course), or null.</summary>
        public Barrier Fences;
        /// <summary>A station's platform fences (RailRide.PlatformFence, in the space's terms) while you're at one, or null.</summary>
        public Barrier Platform;
        /// <summary>
        /// Aboard a train (Trains): it walks you, in its own terms, and says where that puts you. Given the way you push (this
        /// space's terms, its length how hard) and the frame's time; true if it moved you (you're aboard), false to walk as ever.
        /// </summary>
        public Func<Vec2?, double, bool> OnFoot;
        /// <summary>What a move says you're riding while you're aboard a train ("train:k:u:v"), else empty or null.</summary>
        public Func<string> TrainTag;
        /// <summary>Aboard a train: no car, no fast travel, and nowhere's put right under you as the spaces go by.</summary>
        public bool OnTrain;
        /// <summary>Someone else aboard a train (their ride tag): where this client's trains have them, in this space's terms, or null.</summary>
        public Func<string, (Vec2 at, double heading, double floor)?> RemoteOnTrain;
        /// <summary>What to say at a station or aboard a train (a mission's prompt comes first), or null.</summary>
        public Func<string> TrainPrompt;
        /// <summary>
        /// Something walking you on foot (Trains.Walk: across the platform and aboard): the way it pushes you this step (this
        /// space's terms, its length the share of a run, as a stick's), or null to stand. Any move of your own lets go of it
        /// (set back to null), as does it.
        /// </summary>
        public Func<Vec2?> WalkFor;

        /// <summary>You, put where something else says (aboard a train): this space's terms, the way you face, how fast you're going, how high you stand.</summary>
        public void PlaceYou(Vec2 at, double heading, double speed, double floor)
        {
            var p = player;
            if (p == null) return;
            p.x = at.x;
            p.y = at.y;
            p.heading = heading;
            p.speed = speed;
            p.floor = floor;
        }

        /// <summary>
        /// A race course you're running, or null: while there is one, no car on the move (in traffic,
        /// or driven by another player) is drawn on this screen, anywhere, so none appears or vanishes
        /// at the ribbon. They're still there for everyone else, and never hit anyone on foot.
        /// </summary>
        public Course Closed;

        /// <summary>
        /// A mission's dead of night (Christmas Eve, say): night however the town's clock stands, and nobody else out
        /// on the streets on this screen: no traffic, no townsfolk, no other players' cars or selves.
        /// </summary>
        public bool Deserted
        {
            get => deserted;
            set
            {
                if (deserted == value) return;
                deserted = value;
                // Straight into the dark (out of it, the town's own night or day fades back in).
                if (value) dusk = 1;
            }
        }
        bool deserted;

        /// <summary>No moving car (or other player) drawn here: a race's closed roads, or a deserted night.</summary>
        bool Emptied => Closed != null || Deserted;

        static bool Anywhere(double x, double y) => true;

        /// <summary>You sprint faster (the `sprint` unlock).</summary>
        public bool FastSprint
        {
            set
            {
                if (player != null) player.sprint = value ? Player.FAST_SPRINT : Player.SPRINT;
            }
        }

        /// <summary>How fast you walk and run, against your usual.</summary>
        public double YourPace
        {
            get => player?.pace ?? 1;
            set
            {
                if (player != null) player.pace = value;
            }
        }

        /// <summary>How high you are off the ground (tiles): up in a plane, or mid-jump.</summary>
        public double YourHeight => player?.lift ?? 0;

        /// <summary>
        /// Put you here, facing `heading`, out of whatever you're in (a plane in the air
        /// is left to come down where it is): a mission's doing, so nothing refuses.
        /// </summary>
        public void PutPlayer(Vec2 at, double heading, bool keepHeight = false)
        {
            if (player == null || world == null) return;
            if (driving != null)
            {
                var car = cars[driving.Value].car;
                car.speed = 0;
                // A mission's own plane, set down where it wants it (on a roof, say), stays there.
                if (!keepHeight) car.altitude = 0;
                driving = null;
                if (autoDrive != null)
                {
                    autoDrive = null;
                    OnAutoChange?.Invoke();
                }
                OnCarChange?.Invoke(false);
            }
            if (riding != null)
            {
                riding = null;
                OnCarChange?.Invoke(false);
            }
            held.Clear();
            player.lift = 0;
            player.rise = 0;
            MoveTo(at.x, at.y);
            // Online, the server moves you too (it would put you back where it last had you).
            TeleportHook?.Invoke(at.x, at.y);
            player.heading = heading;
            playerAvatar?.SnapYaw(heading);
        }

        /// <summary>The smoke run's hands on the wheel of the car you're driving (throttle, steer, boost), in place of the keys and pad; null: yours.</summary>
        public Func<(double throttle, double steer, bool boost)?> Autopilot;

        /// <summary>
        /// A mission flying the plane you're at the controls of (bringing it down on a roof, say): given it and the
        /// step's time, it puts it where it's to be and says true; false leaves it to you (or Autopilot).
        /// </summary>
        public Func<Vehicle, double, bool> FlyOverride;

        /// <summary>Whether you're steering or opening up the plane you're flying this frame (or the autopilot is): to fly off once a mission's set it down.</summary>
        public bool FlyHeld { get; private set; }

        /// <summary>
        /// A mission moving you on foot itself (a leap onto a chimney and down it): where you are, how high what
        /// you're stood on is, how high off it you are, which way you face, how fast you're walking (for your
        /// stride), how fast you're going up (for a jump's pose) and whether you're to be seen; null leaves you to
        /// the keys.
        /// </summary>
        public Func<WalkerPose?> Scripted;
        /// <summary>Out of sight while a mission moves you (down inside a chimney).</summary>
        bool scriptHidden;

        /// <summary>The car you're driving, if you are (the smoke run steers it).</summary>
        public Vehicle DrivenCar => driving != null ? cars[driving.Value].car : null;

        /// <summary>Which way the camera looks (the smoke run checks it doesn't end up staring at the ground).</summary>
        public Vector3 CameraForward => camera.transform.forward;

        /// <summary>Besides yours, cars the town's traffic stops for (a mission's).</summary>
        public readonly List<Vec2> Obstacles = new List<Vec2>();

        /// <summary>Straight to just beside this spot (someone you've joined). `quiet`: the server isn't asked (you're moving rooms, and the new one's told where you are).</summary>
        public void JumpBeside(Vec2 them, bool quiet = false)
        {
            // Aboard a train there's no getting off till the next stop.
            if (player == null || world == null || OnTrain) return;
            const double GAP = 0.4;
            foreach (var (dx, dy) in new[] { (GAP, 0.0), (-GAP, 0.0), (0.0, GAP), (0.0, -GAP) })
            {
                if (open.Length == 0 || !Player.Standable(them.x + dx, them.y + dy, open, world.model, world.solids, walkPaved, OnFootBeyond)) continue;
                Teleport(new Vec2(them.x + dx, them.y + dy), quiet);
                return;
            }
            Teleport(them, quiet);
        }

        void Teleport(Vec2 at, bool quiet = false)
        {
            if (player == null || world == null) return;
            var to = StandableNear(at);
            if (!quiet && TeleportHook != null && TeleportHook(to.x, to.y)) return;
            MoveTo(to.x, to.y);
        }

        Vec2 StandableNear(Vec2 at)
        {
            var model = world.model;
            int w = model.width, h = model.height;
            // Off the map in the county, on open ground: just there.
            if (open.Length > 0 && OnFootBeyond != null && Player.Standable(at.x, at.y, open, model, world.solids, walkPaved, OnFootBeyond)) return at;
            double x = Math.Min(w - 0.2, Math.Max(0.2, at.x));
            double y = Math.Min(h - 0.2, Math.Max(0.2, at.y));
            var solids = world.solids;
            if (open.Length > 0 && !Player.Standable(x, y, open, model, solids, walkPaved))
            {
                double bestD = double.PositiveInfinity;
                for (int i = 0; i < open.Length; i++)
                {
                    if (!Player.Standable((i % w) + 0.5, i / w + 0.5, open, model, solids, walkPaved)) continue;
                    double d = Numbers.Hypot((i % w) + 0.5 - x, i / w + 0.5 - y);
                    if (d < bestD)
                    {
                        bestD = d;
                        x = (i % w) + 0.5;
                        y = i / w + 0.5;
                    }
                }
            }
            return new Vec2(x, y);
        }

        void MoveTo(double x, double y)
        {
            if (player == null || world == null) return;
            GetOut();
            riding = null;
            player.x = x;
            player.y = y;
            player.Halt();
            if (player.IsAuto) player.StartAuto(world.sidewalks, autoRng);
            snap = true;
        }

        // The network's side (NetHost).

        public LocalState? GetLocalState()
        {
            var p = player;
            if (p == null) return null;
            int car = driving != null ? cars[driving.Value].car.model + 1 : 0;
            // Riding with a car that's out of sight (its driver's in the next room a moment before us), we
            // say we're on foot where we roll on to: the room would only turn the ride down.
            string rideKey = riding != null && !ride.Lost ? riding : "";
            string train = TrainTag?.Invoke();
            if (!string.IsNullOrEmpty(train)) rideKey = train;
            return new LocalState { x = p.x, y = p.lift, z = p.y, yaw = p.heading, speed = p.speed, car = car, ride = rideKey, at = simAt };
        }

        public void ApplySpawn(double[] at, string look)
        {
            if (player == null || world == null) return;
            if (look != null && look != player.look && Catalog.IsLook(look)) Spawn(look);
            if (HomeDoor?.Invoke(at != null) is (Vec2 door, double facing))
            {
                var to = StandableNear(door);
                MoveTo(to.x, to.y);
                player.heading = facing;
                playerAvatar?.SnapYaw(facing);
            }
            else if (at != null)
            {
                var to = StandableNear(new Vec2(at[0], at[1]));
                MoveTo(to.x, to.y);
                player.heading = at[2];
            }
            else
            {
                var spawn = world.model.spawn;
                double a = autoRng.Next() * Math.PI * 2;
                double r = 0.2 + autoRng.Next() * 0.5;
                var to = StandableNear(new Vec2(spawn.x + Math.Cos(a) * r, spawn.y + Math.Sin(a) * r));
                MoveTo(to.x, to.y);
            }
        }

        public void PlacePlayer(double x, double z, bool teleported)
        {
            // Put back by the server while driving: back there in the car, still driving.
            if (!teleported && driving != null && player != null && world != null)
            {
                var car = cars[driving.Value].car;
                car.x = x;
                car.y = z;
                car.speed = 0;
                player.x = x;
                player.y = z;
                snap = true;
                return;
            }
            // Riding: the server only put us where it last saw the car; we go on riding with it.
            if (!teleported && riding != null && player != null && world != null) return;
            MoveTo(x, z);
        }

        public void SyncRemotes(List<RemoteState> players, string me)
        {
            remotes?.Sync(players, me);
            HearCompany(players);
        }

        public void ClearRemotes()
        {
            remotes?.Clear();
            HearCompany(null);
            SyncParked(new List<RemoteParked>(), "");
        }

        public void SetOthers(List<OtherPlayer> list)
        {
            others = list ?? new List<OtherPlayer>();
            overlay.SetOthers(others.Select(o => new Vec2(o.x, o.y)).ToList());
            if (finding != null && !others.Any(o => o.key == finding))
            {
                var lost = finding;
                Find(null);
                OnFindLost?.Invoke(lost);
            }
        }

        public List<OtherPlayer> Others => others;

        /// <summary>Run the town here (true), or follow the host's (false).</summary>
        public void SetHost(bool host)
        {
            if (host == authority) return;
            authority = host;
            if (!authority) LetOthersGo();
            if (!authority || world == null) return;
            // Carry on from where the host had everyone.
            // The town's life from everyone's day at the time now (the cars and walkers start from where their days have them).
            // Where that in one frame would be seconds (the web: Lean.WarmByFrame), made again, begun and caught up a share a
            // frame (the town as the host had it meanwhile).
            if (Lean.WarmByFrame)
            {
                lifeSteps = traffic?.RestartSteps(Porchlight.Life.TownClock.Now()).GetEnumerator();
                catchUp = traffic != null;
            }
            else traffic?.Restart(Porchlight.Life.TownClock.Now());
            foreach (var q in people) q.Rejoin(world.sidewalks);
            sync.Clear();
        }

        public bool IsHost => authority;

        /// <summary>The town's traffic and townsfolk, to send everyone else (while running it), or null.</summary>
        public WorldState? World()
        {
            if (!authority || world == null || traffic == null) return null;
            var looks = new List<string>();
            for (int i = basePeople; i < people.Count; i++) looks.Add(people[i].look);
            return new WorldState { cars = WorldSync.EncodeCars(traffic.cars), people = WorldSync.EncodePeople(people), looks = looks };
        }

        /// <summary>The host's traffic and townsfolk.</summary>
        public void ApplyWorld(byte[] carBytes, byte[] peopleBytes, List<string> looks)
        {
            if (authority || world == null) return;
            sync.Receive(carBytes, peopleBytes);
            int want = Math.Max(basePeople, sync.PeopleCount);
            while (people.Count < want && world.sidewalks.paths.Count > 0)
            {
                int extra = people.Count - basePeople;
                string look = looks != null && extra < looks.Count && Catalog.IsCharacter(looks[extra]) ? looks[extra] : Catalog.RandomLook(autoRng);
                AddPerson(Pedestrian.Create(look, world.sidewalks, autoRng));
            }
            while (people.Count > want)
            {
                avatars[avatars.Count - 1]?.Dispose();
                avatars.RemoveAt(avatars.Count - 1);
                people.RemoveAt(people.Count - 1);
            }
        }

        /// <summary>The server's traffic and townsfolk: what changed (the rest carry on).</summary>
        public bool ApplyWorldDelta(byte[] delta)
        {
            // Running it ourselves: nothing wanted (the room says the server hosts in a moment).
            if (authority) return true;
            return world != null && sync.ReceiveDelta(delta);
        }

        /// <summary>The room's list of taken cars: out of the traffic and off the street.</summary>
        public void SetTaken(string list)
        {
            bool first = !takenSynced;
            takenSynced = true;
            foreach (var id in (list ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                // Drivers put out of their cars long ago aren't put out again.
                ApplyTake(id, authority && !first);
        }

        void ApplyTake(string id, bool eject)
        {
            if (world == null || id.Length < 2 || !taken.Add(id) || !int.TryParse(id.Substring(1), out int i) || i < 0) return;
            if (id[0] == 'p' && i < world.parked.Count)
            {
                takenParked.Add(i);
                world.SetParkedVisible(i, false);
            }
            else if (id[0] == 't' && traffic != null && i < traffic.cars.Count && !traffic.cars[i].taken)
            {
                bool empty = traffic.cars[i].hidden;
                var c = traffic.Take(i);
                // As the server (sim/src/SimTown.cs): an empty slot has nobody to put out.
                if (eject && !empty && Catalog.IsCar(c.model)) EjectDriver(c.x, c.y, c.heading);
            }
        }

        /// <summary>Into one of the town's cars: off the street here, and (online) for everyone.</summary>
        void TakeCar(string id)
        {
            ApplyTake(id, authority);
            OnTake?.Invoke(id);
        }

        public void SetTownNight(bool on)
        {
            if (night == on) return;
            night = on;
            OnNightChange?.Invoke();
        }

        /// <summary>Everyone else's parked cars.</summary>
        public void SyncParked(List<RemoteParked> list, string me)
        {
            if (world == null) return;
            var seen = new HashSet<string>();
            foreach (var c in list)
            {
                if (c.key == me || c.model < 0 || c.model >= Catalog.CARS.Length) continue;
                seen.Add(c.key);
                if (othersParked.TryGetValue(c.key, out var v) && v.model != c.model)
                {
                    v.Dispose();
                    othersParked.Remove(c.key);
                }
                if (!othersParked.TryGetValue(c.key, out v))
                {
                    v = new CarView(library.Get(Catalog.CARS[c.model]), world.root.transform) { model = c.model };
                    othersParked[c.key] = v;
                }
                var f = new Vec2(Math.Cos(c.heading), Math.Sin(c.heading));
                v.Place(c.x, c.y, DetMath.Atan2(f.x, f.y));
                othersParkedAt[c.key] = new Vec2(c.x, c.y);
            }
            foreach (var key in othersParked.Keys.ToList())
            {
                if (seen.Contains(key)) continue;
                othersParked[key].Dispose();
                othersParked.Remove(key);
                othersParkedAt.Remove(key);
            }
        }

        /// <summary>Your car, if it's parked (not while you drive it), for everyone else.</summary>
        public ParkedState OwnCar()
        {
            if (cars.Count == 0 || driving != null) return new ParkedState();
            var c = cars[0].car;
            return new ParkedState { model = c.model + 1, x = c.x, z = c.y, yaw = c.heading };
        }

        /// <summary>Where another player is: close by, as the room last moved them; further off, the roll call's spot.</summary>
        Vec2? PositionOf(string key)
        {
            var near = remotes?.PositionOf(key);
            if (near != null) return near;
            foreach (var o in others) if (o.key == key) return new Vec2(o.x, o.y);
            return null;
        }

        public void Notify(string t) => overlay.Notify(t);

        public List<Vec2> Route => autoDrive?.RoutePoints() ?? player?.AutoRoute() ?? new List<Vec2>();

        public Vec2? Goal => autoDrive != null ? autoDrive.GoalPoint() : player?.AutoGoal();

        // Finding another player: a dotted line along the streets to them, and directions.

        /// <summary>Show the way to this player (null: stop).</summary>
        public void Find(string key)
        {
            finding = key;
            findTimer = 0;
            if (key != null || waypoint != null)
            {
                waypoint = null;
                overlay.SetWaypoint(null);
            }
            if (key != null || guideTo != null) return;
            findRoute = new List<Vec2>();
            findSteps = null;
            ClearFindPath();
        }

        /// <summary>
        /// Show the way to wherever `to` says (asked again every second, as it may move),
        /// as to another player; null stops. Your waypoint, or finding a player, wins while there is one.
        /// </summary>
        public void Guide(Func<Vec2?> to, string name)
        {
            guideTo = to;
            guideName = name;
            findTimer = 0;
            if (to != null || finding != null || waypoint != null) return;
            findRoute = new List<Vec2>();
            findSteps = null;
            ClearFindPath();
        }

        public string Finding => finding;

        /// <summary>
        /// Directions across the county, kept as you drive from space to space (null: stop). A waypoint,
        /// a player you're finding or a mission's guide wins while there is one.
        /// </summary>
        public void Trip(Func<Vec2, (Vec2 at, string name, bool final, List<Vec2> ahead)?> to)
        {
            bool had = trip != null;
            trip = to;
            tripStop = null;
            findTimer = 0;
            if (to != null)
            {
                finding = null;
                waypoint = null;
                overlay.SetWaypoint(null);
                return;
            }
            if (had && finding == null && waypoint == null && guideTo == null)
            {
                findRoute = new List<Vec2>();
                findSteps = null;
                ClearFindPath();
            }
            if (had) OnTripEnd?.Invoke();
        }

        public bool OnTrip => trip != null;

        /// <summary>Show the way to this spot (in place of any player you were being shown the way to).</summary>
        public void SetWaypoint(Vec2 at)
        {
            Find(null);
            // Instead of any other directions you'd chosen (the app stops following someone, or a trip).
            OnWaypointSet?.Invoke();
            waypoint = at;
            findTimer = 0;
            overlay.SetWaypoint(at);
        }

        void ClearWaypoint() => Find(null);

        /// <summary>The big map open or shut (Start, or M).</summary>
        public void ToggleMap()
        {
            if (overlay.MapOpen) overlay.CloseMap();
            else if (world != null) overlay.OpenMap();
        }

        public bool MapOpen => overlay.MapOpen;

        public void CloseMap() => overlay.CloseMap();

        /// <summary>Where you're being shown the way to: your waypoint, the player you're finding, or where a mission's guiding you.</summary>
        Vec2? FindTarget => waypoint ?? (finding != null ? PositionOf(finding) : guideTo != null ? guideTo() : tripStop?.at);

        /// <summary>The trip's the one being shown the way of (nothing else wins over it just now).</summary>
        bool Tripping => trip != null && waypoint == null && finding == null && guideTo == null;

        /// <summary>The way to the nearest other player, or (already showing one) stop.</summary>
        public void FindNearest()
        {
            if (finding != null || player == null)
            {
                Find(null);
                return;
            }
            string best = null;
            double bestD = double.PositiveInfinity;
            foreach (var o in others)
            {
                double d = Numbers.Hypot(o.x - player.x, o.y - player.y);
                if (d < bestD)
                {
                    bestD = d;
                    best = o.key;
                }
            }
            if (best == null) overlay.Flash("No one else is in town");
            else Find(best);
        }

        /// <summary>
        /// Driving Santa's sleigh as a person (not an animal), you're drawn sat in its seat: where (its seat's top) and
        /// which way you face (a walker's heading). Null otherwise.
        /// </summary>
        /// <summary>Whether you're drawn sat in your sleigh's seat yourself (the smoke run checks).</summary>
        public bool SatInSeat => SeatedIn() != null && playerAvatar != null && playerAvatar.Visible;

        (Transform seat, double heading)? SeatedIn()
        {
            if (driving == null || playerAvatar == null || player == null || Catalog.IsAnimal(lookOverride ?? player.look)) return null;
            var c = cars[driving.Value];
            var seat = c.view.Sleigh?.Seat;
            if (seat == null) return null;
            var f = c.car.Forward;
            return (seat, DetMath.Atan2(f.x, f.y));
        }

        /// <summary>The camera close behind you (V's camera), facing `heading` (a walker's) from now.</summary>
        public void CenterBehind(double heading)
        {
            if (player == null) return;
            player.heading = heading;
            CenterBehind();
        }

        /// <summary>The camera close behind you, at its usual distance, looking the way you face.</summary>
        public void CenterBehind()
        {
            var p = player;
            if (p == null) return;
            if (room != null)
            {
                roomTurn = 0;
                return;
            }
            SetCameraMode(CameraMode.Close);
            chaseSwing = 0;
            chaseDistance = CHASE_DISTANCE;
            chaseYawNow = Orbit.ChaseYaw(p.heading);
            shownChaseDistance = chaseDistance;
        }

        void UpdateFind(double dt)
        {
            findTimer -= dt;
            if ((finding == null && waypoint == null && guideTo == null && trip == null) || player == null || world == null) return;
            var from = new Vec2(player.x, player.y);
            if (waypoint != null && Geo.Dist(from, waypoint.Value) < WAYPOINT_REACHED)
            {
                ClearWaypoint();
                overlay.Flash("You've reached your waypoint");
                return;
            }
            if (findTimer > 0) return;
            findTimer = 1;
            bool tripping = Tripping;
            if (tripping) tripStop = trip(from);
            var target = FindTarget;
            // Not known just now (a space just driven into, still settling): the way shown stays as it was. Nor if it
            // isn't a number (#40: a ring drawn at NaN, which Unity complains of every time it's drawn).
            if (target == null || !double.IsFinite(target.Value.x) || !double.IsFinite(target.Value.y)) return;
            string name = waypoint != null ? "your waypoint" : finding != null ? others.FirstOrDefault(o => o.key == finding).name ?? "them" : tripping ? tripStop.Value.name : guideName;
            if (tripping && tripStop.Value.final && Geo.Dist(from, target.Value) < TRIP_REACHED)
            {
                Trip(null);
                overlay.Flash($"You've arrived at {name}");
                return;
            }
            // On a trip, a gate or the end of a stretch is only on the way: drive on through it.
            if (waypoint == null && !(tripping && !tripStop.Value.final) && Geo.Dist(from, target.Value) < 1.5)
            {
                findRoute = new List<Vec2>();
                findSteps = new List<Step> { new Step { kind = StepKind.Arrive, text = finding != null ? $"You're with {name}" : $"You're at {name}", distance = 0 } };
                ClearFindPath();
                return;
            }
            // Along the streets themselves, and off the street only at the last, to them.
            var way = StreetRoute.Between(world.layout.roads, from, target.Value);
            if (way != null)
            {
                findRoute = way.points;
                findSteps = Directions.ForDrive(world.names, way.stretches, name);
            }
            else
            {
                findRoute = new List<Vec2> { from, target.Value };
                findSteps = null;
            }
            // On a trip, on along the highways ahead (past the spaces built so far): the dots run on unbroken.
            var ahead = tripping ? tripStop.Value.ahead : null;
            if (ahead != null && ahead.Count > 1)
            {
                findRoute = new List<Vec2>(findRoute);
                foreach (var q in ahead)
                    if (Geo.Dist(findRoute[findRoute.Count - 1], q) > 1e-6) findRoute.Add(q);
            }
            DrawFindPath(tripping && !tripStop.Value.final ? (Vec2?)null : target.Value);
        }

        void ClearFindPath()
        {
            turnArrows.Clear();
            if (findPath == null) return;
            // Freed as MeshBuilder's (destroyed alone, its list of meshes made kept every one drawn since).
            MeshBuilder.Free(findPath.GetComponent<MeshFilter>().sharedMesh);
            UnityEngine.Object.Destroy(findPath);
            findPath = null;
        }

        /// <summary>
        /// The way, as far as it stays on this space's map (for the minimap and the big map, which show
        /// only this town): a trip's way runs on out of the gate and along the highways, off their edge.
        /// </summary>
        List<Vec2> OnTheMap(List<Vec2> way)
        {
            if (world == null || way.Count == 0) return way;
            double w = world.model.width, h = world.model.height;
            var o = new List<Vec2>();
            foreach (var q in way)
            {
                bool inside = q.x >= 0 && q.y >= 0 && q.x <= w && q.y <= h;
                if (!inside)
                {
                    // To the edge, then no further.
                    if (o.Count > 0)
                    {
                        var a = o[o.Count - 1];
                        double t = 1;
                        if (q.x < 0) t = Math.Min(t, a.x / (a.x - q.x));
                        if (q.y < 0) t = Math.Min(t, a.y / (a.y - q.y));
                        if (q.x > w) t = Math.Min(t, (w - a.x) / (q.x - a.x));
                        if (q.y > h) t = Math.Min(t, (h - a.y) / (q.y - a.y));
                        o.Add(new Vec2(a.x + (q.x - a.x) * t, a.y + (q.y - a.y) * t));
                    }
                    break;
                }
                o.Add(q);
            }
            return o;
        }

        /// <summary>In the county, whether the ground at (x, y) in this space's terms is built yet (a town, a stretch of road): the way's dots are drawn only there.</summary>
        public Func<double, double, bool> Built;

        static Material findMaterial;
        /// <summary>The way's dots are drawn this far round you (tiles, either way).</summary>
        const double FIND_DRAWN = 260;

        /// <summary>
        /// The way to them as a line of dots on the ground, and a ring where they are (null: none, it's
        /// only on the way). The dots are laid from the far end back, so where the way's end stays put they
        /// stay put too as you go, and drawn again they land just where they were.
        /// </summary>
        void DrawFindPath(Vec2? target)
        {
            ClearFindPath();
            if (findRoute.Count < 2) return;
            findPalette ??= new Palette();
            var b = new MeshBuilder(findPalette);
            const int color = 0x3b9be0;
            var back = new List<Vec2>(findRoute);
            back.Reverse();
            // Only the dots near enough to be seen (a trip's way runs on for kilometres).
            var near = findRoute[0];
            foreach (var p in Geo.SamplePolyline(back, 0.32))
                if (Math.Abs(p.x - near.x) < FIND_DRAWN && Math.Abs(p.y - near.y) < FIND_DRAWN && (Built == null || Built(p.x, p.y))) b.Disc(p, 0.065, 0.036, color, 8);
            if (target != null) b.Disc(target.Value, 0.3, 0.035, color);
            findMaterial ??= Materials.Unlit(Coords.Hex(color));
            findPath = new GameObject("finding");
            findPath.transform.SetParent(world.root.transform, false);
            findPath.AddComponent<MeshFilter>().sharedMesh = b.Build("finding");
            var r = findPath.AddComponent<MeshRenderer>();
            r.sharedMaterial = findMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            AddTurnArrows();
        }

        // The turns ahead: an arrow up over the road at each, pointing the way to go, gliding that way and
        // back, so a turn coming can be seen at speed.

        /// <summary>A turn this sharp or more (radians) gets an arrow.</summary>
        const double TURN_SHARP = 40 * Math.PI / 180;
        /// <summary>Arrows at the turns from this far along the way (tiles; one you're in the middle of is behind you) to this far.</summary>
        const double TURN_FROM = 3, TURN_REACH = 90;
        const int TURN_ARROWS = 3;
        /// <summary>How high the arrow's middle is over the road (tiles), and how far it glides.</summary>
        const float ARROW_LIFT = 0.75f, ARROW_GLIDE = 0.25f;
        /// <summary>How big the arrow is (the mesh is about 0.9 tiles long), and how often it glides there and back (per second).</summary>
        const float ARROW_SIZE = 0.55f;
        const double ARROW_RATE = 0.45;
        readonly List<(Transform t, Vector3 at, Vector3 dir)> turnArrows = new List<(Transform, Vector3, Vector3)>();
        static Mesh arrowMesh;
        static Material arrowMaterial;

        void AddTurnArrows()
        {
            turnArrows.Clear();
            if (findPath == null) return;
            foreach (var turn in RouteTurns.Find(findRoute, TURN_SHARP, TURN_FROM, TURN_REACH, TURN_ARROWS))
            {
                if (Built != null && !Built(turn.at.x, turn.at.y)) continue;
                var go = new GameObject("turn");
                go.transform.SetParent(findPath.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = arrowMesh ??= ArrowMesh();
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = arrowMaterial ??= Materials.Unlit(Coords.Hex(0xff8c1a));
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                // Upright, along the way out: from the way in, it's seen side on, pointing left or right.
                var dir = new Vector3((float)turn.dir.x, 0, (float)-turn.dir.y);
                go.transform.localRotation = Quaternion.Euler(0, Mathf.Atan2((float)turn.dir.y, (float)turn.dir.x) * Mathf.Rad2Deg, 0);
                var at = Coords.Map(turn.at.x, turn.at.y, ARROW_LIFT);
                go.transform.localPosition = at;
                go.transform.localScale = Vector3.one * ARROW_SIZE;
                turnArrows.Add((go.transform, at, dir));
            }
        }

        /// <summary>The arrows gliding the way of their turns and back, and bobbing a little.</summary>
        void AnimateTurnArrows()
        {
            if (turnArrows.Count == 0) return;
            double s = 0.5 + 0.5 * Math.Sin(Now / 1000 * 2 * Math.PI * ARROW_RATE);
            foreach (var (t, at, dir) in turnArrows)
                if (t != null) t.localPosition = at + dir * (float)(s * ARROW_GLIDE) + Vector3.up * (float)(0.06 * s);
        }

        /// <summary>An arrow pointing along +x, upright (in x and y), seen from either side: a shaft and a head, about 0.9 tiles long.</summary>
        static Mesh ArrowMesh()
        {
            var v = new[]
            {
                // The shaft.
                new Vector3(-0.45f, -0.1f, 0), new Vector3(0, -0.1f, 0), new Vector3(0, 0.1f, 0), new Vector3(-0.45f, 0.1f, 0),
                // The head.
                new Vector3(0, -0.28f, 0), new Vector3(0.42f, 0, 0), new Vector3(0, 0.28f, 0),
            };
            var front = new[] { 0, 2, 1, 0, 3, 2, 4, 6, 5 };
            var tris = new List<int>(front);
            for (int i = 0; i < front.Length; i += 3) tris.AddRange(new[] { front[i], front[i + 2], front[i + 1] });
            var m = new Mesh { name = "turn arrow", vertices = v, triangles = tris.ToArray() };
            m.RecalculateBounds();
            return m;
        }

        // Your car: one at a time.

        /// <summary>A car of this model right beside you (or, with no room there, in the nearest parking lane), in place of any car you had. False if there's no room near.</summary>
        public bool SpawnCar(int model)
        {
            if (player == null || world == null || riding != null || OnTrain) return false;
            GetOut();
            if (driving != null) return false;
            var near = new Vec2(player.x, player.y);
            var busy = CarsAbout();
            var spot = SpotBeside(busy) ?? Vehicle.CarSpotNear(near, world.layout.roads, Layout.PARKING / 2, canDrive, busy);
            if (spot == null) return false;
            AddCar(new Vehicle(model, spot.Value.x, spot.Value.y, spot.Value.heading));
            return true;
        }

        /// <summary>
        /// A mission's: you at the wheel of your own car, a `model`, swapped in under you if
        /// you're driving a car, else brought beside you (out of anything else first). False
        /// if there's no room near.
        /// </summary>
        public bool TakeWheel(int model)
        {
            if (player == null || world == null || !Catalog.IsCar(model)) return false;
            if (riding != null) LeaveRide();
            if (driving != null && cars[driving.Value].car.kind == VehicleKind.Car && !cars[driving.Value].car.Airborne)
            {
                ChangeCar(model);
                driving = 0;
                return true;
            }
            if (driving != null) PutPlayer(new Vec2(player.x, player.y), player.heading);
            if (!SpawnCar(model)) return false;
            if (player.IsAuto)
            {
                player.StopAuto();
                OnAutoChange?.Invoke();
            }
            driving = 0;
            held.Clear();
            SyncDriver();
            OnCarChange?.Invoke(true);
            return true;
        }

        /// <summary>
        /// A mission's: you at the controls of your own plane, a `model`, flying `height` tiles up where you are and
        /// the way you face, in place of any car you had (out of anything else first). False if it isn't a plane.
        /// </summary>
        public bool TakeFlight(int model, double height)
        {
            if (player == null || world == null || Catalog.KindOf(model) != VehicleKind.Plane) return false;
            if (riding != null) LeaveRide();
            if (driving != null) PutPlayer(new Vec2(player.x, player.y), player.heading);
            if (player.IsAuto)
            {
                player.StopAuto();
                OnAutoChange?.Invoke();
            }
            // A car's heading points along (cos, sin); yours, (sin, cos).
            double heading = Math.PI / 2 - player.heading;
            AddCar(new Vehicle(model, player.x, player.y, heading) { altitude = Math.Max(0.5, height), speed = Vehicle.TAKEOFF_SPEED });
            driving = 0;
            held.Clear();
            SyncDriver();
            OnCarChange?.Invoke(true);
            return true;
        }

        /// <summary>Out of your seat, leaving your vehicle just where it is (up on a roof, say): a mission moves you on from there (Scripted).</summary>
        public void LeaveSeat()
        {
            if (driving == null || player == null) return;
            cars[driving.Value].car.speed = 0;
            driving = null;
            if (autoDrive != null)
            {
                autoDrive = null;
                OnAutoChange?.Invoke();
            }
            held.Clear();
            player.Halt();
            player.speed = 0;
            OnCarChange?.Invoke(false);
        }

        /// <summary>Into the seat of your own vehicle wherever it is (a mission's: back from down a chimney, say).</summary>
        public void Board()
        {
            if (player == null || cars.Count == 0 || driving != null) return;
            if (riding != null) LeaveRide();
            if (player.IsAuto)
            {
                player.StopAuto();
                OnAutoChange?.Invoke();
            }
            driving = 0;
            held.Clear();
            SyncDriver();
            OnCarChange?.Invoke(true);
        }

        /// <summary>Your own vehicle gone (a mission's, at its end): you're set down on open ground nearby first if you're in it.</summary>
        public void DropCar()
        {
            if (player == null || world == null || cars.Count == 0) return;
            if (driving != null)
            {
                var near = StandableNear(new Vec2(player.x, player.y));
                PutPlayer(near, player.heading);
            }
            foreach (var c in cars) RemoveCar(c);
            cars.Clear();
            driving = null;
            OnCarChange?.Invoke(false);
        }

        /// <summary>Where the town's cars are, besides yours: parked (by the town or other players) and in traffic.</summary>
        public List<Vec2> CarsAbout()
        {
            var busy = new List<Vec2>();
            if (world == null) return busy;
            for (int i = 0; i < world.parked.Count; i++) if (!takenParked.Contains(i)) busy.Add(new Vec2(world.parked[i].x, world.parked[i].y));
            busy.AddRange(othersParkedAt.Values);
            if (traffic != null) foreach (var c in traffic.Positions()) busy.Add(new Vec2(c.x, c.y));
            return busy;
        }

        /// <summary>
        /// Somewhere a car fits right beside you, facing the way you are (or turned, if
        /// only that fits): your right first, then your left, then a little further out.
        /// </summary>
        Vehicle.Spot? SpotBeside(List<Vec2> busy)
        {
            var f = new Vec2(Math.Sin(player.heading), Math.Cos(player.heading));
            double facing = Math.Atan2(f.y, f.x); // a car's heading points along (cos, sin)
            foreach (double off in new[] { 0.7, 0.9, 1.2 })
                foreach (int side in new[] { 1, -1 })
                {
                    var p = new Vec2(player.x + f.y * off * side, player.y - f.x * off * side);
                    if (busy.Any(q => Geo.Dist(q, p) < 1.3)) continue;
                    foreach (double turn in new[] { 0, Math.PI, Math.PI / 4, -Math.PI / 4, Math.PI / 2 })
                        if (Vehicle.Fits(p.x, p.y, facing + turn, canDrive)) return new Vehicle.Spot { x = p.x, y = p.y, heading = facing + turn };
                }
            return null;
        }

        /// <summary>Your car becomes this model, where it is (even with you at the wheel).</summary>
        public void ChangeCar(int model)
        {
            if (cars.Count == 0 || world == null) return;
            var old = cars[0].car;
            // Boats and planes are where they are: only a car becomes another.
            if (old.model == model || old.kind != VehicleKind.Car || !Catalog.IsCar(model)) return;
            bool wasDriving = driving != null;
            AddCar(new Vehicle(model, old.x, old.y, old.heading) { speed = old.speed });
            if (wasDriving) driving = 0;
        }

        public bool HasCar => cars.Count > 0;

        /// <summary>Your car (null: none yet), and whether you're at its wheel.</summary>
        public Vehicle OwnVehicle => cars.Count > 0 ? cars[0].car : null;
        /// <summary>How your own vehicle's drawn (a mission stands the sleigh's reindeer on a roof).</summary>
        public CarView OwnCarView => cars.Count > 0 ? cars[0].view : null;
        /// <summary>Where the camera is now (a mission's camera starts its move from there).</summary>
        public Vector3 CameraAt => camera.transform.position;
        public bool DrivingMyCar => driving == 0;

        /// <summary>Could a car be here (on a road, its parking lanes, a driveway…)?</summary>
        public bool CanDriveAt(double x, double y) => canDrive(x, y);

        /// <summary>Could someone stand here (on open ground, clear of walls and sheds)?</summary>
        public bool CanStandAt(double x, double y) => world != null && open.Length > 0 && Player.Standable(x, y, open, world.model, world.solids, walkPaved);

        public bool InRoom => room != null;

        /// <summary>Talking to someone: the keys and the pad are the conversation's, and you stand still.</summary>
        public bool InDialogue
        {
            get => inDialogue;
            set
            {
                inDialogue = value;
                if (!value) return;
                held.Clear();
                space = false;
            }
        }

        public int CarModel => cars.Count > 0 ? cars[0].car.model : -1;

        /// <summary>The next (or previous) character's look, in place.</summary>
        /// <summary>Become this character where you stand (null if there's no one to change).</summary>
        public string ChangeLook(string look)
        {
            if (player == null) return null;
            if (player.look != look) Spawn(look);
            return player.look;
        }

        public void SetBackground(bool on)
        {
            background = on;
            held.Clear();
            shift = false;
            space = false;
        }

        public string LookModel => player?.look;

        public Vec2? PlayerPosition => player != null ? new Vec2(player.x, player.y) : (Vec2?)null;

        public void SetAuto(bool on)
        {
            if (player == null || world == null || riding != null) return;
            held.Clear();
            if (driving != null)
            {
                var car = cars[driving.Value].car;
                autoDrive = on && car.kind == VehicleKind.Car ? new AutoDrive(world.layout.roads, autoRng, car) : null;
                return;
            }
            if (on) player.StartAuto(world.sidewalks, autoRng);
            else player.StopAuto();
        }

        public bool IsAuto => (player?.IsAuto ?? false) || autoDrive != null;
        public bool IsDriving => driving != null;
        public bool InCar => driving != null || riding != null;

        public void Jump()
        {
            if (InCar || player == null) return;
            if (JumpTogether()) return;
            if (TalkTo()) return;
            player.Jump();
        }

        /// <summary>
        /// Jump while someone's looking at you asks them along; facing someone who's
        /// following you sends them off. True if it did either (and so isn't a jump).
        /// </summary>
        bool TalkTo()
        {
            var p = player;
            if (p == null || world == null || p.lift > 0) return false;
            var you = new Vec2(p.x, p.y);
            var leaving = FacedFollower();
            if (leaving != null)
            {
                // Sent off: they turn away, and back to their stroll or their day from here.
                leaving.Leave(you, world.sidewalks);
                followers.Remove(leaving);
                ReleaseInLife(leaving);
                return true;
            }
            if (noticing == null) return false;
            // One follower at a time: asking someone new along sends the last one off.
            foreach (var f in followers)
            {
                f.Leave(you, world.sidewalks);
                ReleaseInLife(f);
            }
            followers.Clear();
            var asked = noticing;
            noticing = null;
            asked.lookAt = null;
            asked.Join();
            HoldInLife(asked, true);
            followers.Add(asked);
            return true;
        }

        /// <summary>The follower nearest in front of you (or right beside you), within SEND_OFF, or null.</summary>
        Pedestrian FacedFollower()
        {
            var p = player;
            if (p == null || followersAboard) return null;
            double fx = Math.Sin(p.heading), fy = Math.Cos(p.heading);
            Pedestrian best = null;
            double bestD = SEND_OFF;
            foreach (var f in followers)
            {
                double dx = f.x - p.x, dy = f.y - p.y, d = Numbers.Hypot(dx, dy);
                if (d >= bestD || (d > 0.35 && (dx * fx + dy * fy) / d < 0.5)) continue;
                best = f;
                bestD = d;
            }
            return best;
        }

        /// <summary>
        /// Your company: who's stopped to look at you, and your followers walked along
        /// the way you went (or carried along, hidden, while you're in a vehicle).
        /// </summary>
        void UpdateCompany(double dt)
        {
            var p = player;
            if (p == null || world == null) return;
            if (followers.Count > 0) followers.RemoveAll(f => !people.Contains(f));
            var you = new Vec2(p.x, p.y);
            if (InCar)
            {
                followersAboard = followers.Count > 0;
                foreach (var f in followers) f.Place(p.x, p.y);
                trail.Clear();
                lastSpot = you;
                Notice(null);
                return;
            }
            // Out of a vehicle, or across the map in one go: everyone lines up behind you.
            if (followersAboard || (lastSpot != null && Numbers.Hypot(lastSpot.Value.x - you.x, lastSpot.Value.y - you.y) > 2.5)) LineUpBehind();
            followersAboard = false;
            lastSpot = you;
            if (trail.Count == 0 || Numbers.Hypot(trail[trail.Count - 1].x - you.x, trail[trail.Count - 1].y - you.y) >= TRAIL_STEP) trail.Add(you);
            while (trail.Count > 2 && trail.Count * TRAIL_STEP > TRAIL_LENGTH) trail.RemoveAt(0);
            for (int i = 0; i < followers.Count; i++)
            {
                var f = followers[i];
                // In a hug or high five with you: they stand where they are and face you, as you step in to them.
                if (act.IsGesture && act.record >= 0 && act.record == people.IndexOf(f))
                {
                    f.Moved(0, 0, dt);
                    f.heading += Orbit.ShortestTurn(f.heading, DetMath.Atan2(p.x - f.x, p.y - f.y)) * Math.Min(1, dt * 8);
                    continue;
                }
                f.Follow(BackAlong(Pedestrian.FOLLOW_GAP + FOLLOW_SPACING * i), you, p.speed, dt);
            }
            // The nearest townsperson within reach stops to look at you (not while you auto-walk past), a wanderer or one
            // of the town's people on their way somewhere, whose day waits for you (ExploreView.Company.cs).
            Notice(!p.IsAuto && p.lift <= 0 && !Deserted ? Noticed(p, dt) : null);
        }

        /// <summary>
        /// On foot by a townsperson for a moment (NAME_DELAY): their name over them, and what they're doing under it
        /// ("Going to work"). The same name everywhere (PersonNames): a wanderer's from its place among them; one of
        /// the town's people's from the town's life, run here, or the server's word on them.
        /// </summary>
        void NameNear(double dt)
        {
            var p = player;
            Pedestrian near = null;
            if (p != null && !InCar && !Deserted && world != null && traffic != null)
            {
                double bestD = NAME_REACH;
                foreach (var q in people)
                {
                    if (q.hidden) continue;
                    double d = Numbers.Hypot(q.x - p.x, q.y - p.y);
                    if (d < bestD)
                    {
                        bestD = d;
                        near = q;
                    }
                }
            }
            if (near != naming)
            {
                naming = near;
                namingFor = 0;
                namedAt = -1;
                nameAsks++;
                heardName = heardDoing = null;
                SetNameTag(null);
            }
            if (naming == null) return;
            namingFor += dt;
            if (namingFor >= NAME_DELAY && (namedAt < 0 || ((authority || heardName != null) && namingFor - namedAt >= NAME_REFRESH)))
            {
                namedAt = namingFor;
                WhoIs(naming);
            }
            nameTag?.Place(naming.x, NAME_HEIGHT * naming.scale + naming.lift, naming.y);
        }

        /// <summary>Who `q` is and what they're doing: then their tag (nothing known: none).</summary>
        void WhoIs(Pedestrian q)
        {
            int record = people.IndexOf(q);
            int wanderers = basePeople - traffic.walkers.Count;
            if (record < 0 || record >= basePeople) return;
            // In someone's company, that's what they're doing ("Following you").
            string with = CompanyDoing(q, record);
            if (authority)
            {
                var life = traffic.life;
                int id = life.PersonInSlot(record - wanderers);
                if (id >= 0) SetNameTag(life.NameOf(id), with ?? life.DoingOf(id));
                return;
            }
            // Heard already: who they are stays, and what they're doing is your company's word if they're in it.
            if (heardName != null)
            {
                SetNameTag(heardName, with ?? heardDoing);
                return;
            }
            // The server's town: its word on who's in that record (asked once; the answer kept if they're still the one).
            int ask = nameAsks;
            AskWho?.Invoke(record, (name, doing) =>
            {
                if (ask != nameAsks || naming != q || name == null) return;
                heardName = name;
                heardDoing = doing;
                SetNameTag(name, CompanyDoing(q, people.IndexOf(q)) ?? doing);
            });
        }

        void SetNameTag(string name, string doing = null)
        {
            string label = name == null ? null : string.IsNullOrEmpty(doing) ? name : $"{name}\n<size=72%>{doing}</size>";
            if (label == nameLabel) return;
            nameLabel = label;
            nameTag?.Dispose();
            nameTag = label == null || world == null ? null : new NameTag(label, Coords.Hex(0xefe6cf), world.root.transform);
        }

        void Notice(Pedestrian q)
        {
            if (noticing != null && noticing != q)
            {
                // Walked off from: back to their stroll or their day, from where they stood.
                noticing.lookAt = null;
                ReleaseInLife(noticing);
            }
            if (q != null && q != noticing)
            {
                noticedFor = 0;
                if (!HoldInLife(q, false)) q = null;
            }
            noticing = q;
            if (q != null && player != null) q.lookAt = new Vec2(player.x, player.y);
        }

        /// <summary>The point `back` tiles behind you along the way you walked (its far end if it's shorter).</summary>
        Vec2 BackAlong(double back)
        {
            var at = new Vec2(player.x, player.y);
            for (int i = trail.Count - 1; i >= 0; i--)
            {
                var q = trail[i];
                double d = Numbers.Hypot(q.x - at.x, q.y - at.y);
                if (d >= back && d > 1e-9)
                {
                    double k = back / d;
                    return new Vec2(at.x + (q.x - at.x) * k, at.y + (q.y - at.y) * k);
                }
                back -= d;
                at = q;
            }
            return at;
        }

        /// <summary>Stand your followers in a line behind you (on open ground, or else right where you are).</summary>
        void LineUpBehind()
        {
            var p = player;
            trail.Clear();
            trail.Add(new Vec2(p.x, p.y));
            double fx = Math.Sin(p.heading), fy = Math.Cos(p.heading);
            for (int i = 0; i < followers.Count; i++)
            {
                double back = Pedestrian.FOLLOW_GAP + FOLLOW_SPACING * i;
                double x = p.x - fx * back, y = p.y - fy * back;
                if (!Player.Standable(x, y, open, world.model, world.solids, walkPaved, OnFootBeyond))
                {
                    x = p.x;
                    y = p.y;
                }
                followers[i].Place(x, y);
            }
        }

        /// <summary>Riding in a plane that's up in the air (higher than this, tiles): no getting out till it's down, as for its pilot.</summary>
        const double RIDE_AIRBORNE = 0.05;

        bool RidingAloft => riding != null && player != null && player.lift > RIDE_AIRBORNE;

        /// <summary>
        /// Up in the air (at the controls of a plane, or riding in one) with the close camera following: the town's
        /// fog opens out to the open country's (Sky.Aloft), so it's seen clear across, natively and on the web at every
        /// quality. It was the web's only at tier 2 and above, and flying into a big town dropped the quality, closed
        /// the fog in, sped the frame back up, climbed a tier and opened it out again: the haze rolling in and out over
        /// the town. What's far off is thinned instead: the town's details past Lean.DetailReach, and on the web its
        /// people past PEOPLE_ALOFT_WEB.
        /// </summary>
        bool SeeFarAloft =>
            mode == CameraMode.Close && !Overridden
            && ((driving != null && cars[driving.Value].car.Airborne) || RidingAloft);

        /// <summary>
        /// How far townspeople are posed and drawn on the web with the view opened out aloft (tiles): past it they're a
        /// pixel or so, as the details are (Lean.DetailReach), and every one drawn is posed, animated and skinned on the
        /// web's one thread. Natively they're drawn as far as the haze.
        /// </summary>
        const double PEOPLE_ALOFT_WEB = 120;

        public bool ToggleCar()
        {
            bool was = InCar;
            if (RidingAloft || OnTrain) return false;
            if (riding != null) LeaveRide();
            else if (driving != null) GetOut();
            else GetIn();
            return InCar != was;
        }

        enum PickKind { Own, Parked, Traffic, Ride }

        struct Pick
        {
            public PickKind kind;
            public int i;
            public RemoteDriver? driver;
        }

        Pick? CarInReach()
        {
            var p = player;
            // Not while a mission has you on the move (leaping out of a seat, up on a chimney): no getting in mid-leap.
            if (p == null || room != null || Scripted?.Invoke() != null) return null;
            Pick? best = null;
            double bestD = CAR_REACH;
            void Consider(PickKind kind, int i, double x, double y, RemoteDriver? driver = null)
            {
                double d = Numbers.Hypot(x - p.x, y - p.y);
                if (d < bestD)
                {
                    bestD = d;
                    best = new Pick { kind = kind, i = i, driver = driver };
                }
            }
            for (int i = 0; i < cars.Count; i++)
            {
                // A long plane (the sleigh and its team) is in reach from anywhere along it, not only its middle.
                var c = cars[i].car;
                var f = c.Forward;
                bool sleigh = Catalog.CARS[c.model] == Catalog.SLEIGH;
                double back = sleigh ? Catalog.SLEIGH_TAIL : c.halfLength, ahead = sleigh ? Catalog.SLEIGH_NOSE : c.halfLength;
                double along = c.kind == VehicleKind.Plane ? Math.Max(-back, Math.Min(ahead, (p.x - c.x) * f.x + (p.y - c.y) * f.y)) : 0;
                Consider(PickKind.Own, i, c.x + f.x * along, c.y + f.y * along);
            }
            for (int i = 0; i < world.parked.Count; i++) if (!takenParked.Contains(i)) Consider(PickKind.Parked, i, world.parked[i].x, world.parked[i].y);
            // On a deserted night there's nobody else's car to get into (none's drawn).
            int t = Deserted ? -1 : traffic?.Nearest(new Vec2(p.x, p.y), bestD) ?? -1;
            if (t >= 0) Consider(PickKind.Traffic, t, traffic.cars[t].x, traffic.cars[t].y);
            if (remotes != null && !Deserted) foreach (var d in remotes.Drivers()) if (d.riders < Protocol.CAR_SEATS - 1) Consider(PickKind.Ride, -1, d.x, d.y, d);
            return best;
        }

        void GetIn()
        {
            var p = player;
            if (world == null || p == null) return;
            var pick = CarInReach();
            if (pick == null) return;
            var pk = pick.Value;
            if (pk.kind == PickKind.Ride)
            {
                if (p.IsAuto)
                {
                    p.StopAuto();
                    OnAutoChange?.Invoke();
                }
                riding = pk.driver.Value.key;
                ridingWith = pk.driver.Value.id;
                ride.Reset();
                ride.Seen(new Vec2(pk.driver.Value.x, pk.driver.Value.y), Now);
                held.Clear();
                p.Halt();
                OnCarChange?.Invoke(true);
                return;
            }
            if (pk.kind == PickKind.Own) driving = pk.i;
            else
            {
                Vehicle car;
                if (pk.kind == PickKind.Parked)
                {
                    var c = world.parked[pk.i];
                    TakeCar("p" + pk.i);
                    car = new Vehicle(c.model, c.x, c.y, c.heading);
                }
                else
                {
                    var c = traffic.cars[pk.i];
                    car = new Vehicle(c.model, c.x, c.y, c.heading) { speed = Math.Min(c.speed, 1) };
                    TakeCar("t" + pk.i);
                }
                driving = AddCar(car);
            }
            held.Clear();
            SyncDriver();
            if (p.IsAuto)
            {
                p.StopAuto();
                SetAuto(true);
            }
            OnCarChange?.Invoke(true);
        }

        void EjectDriver(double x, double y, double heading)
        {
            if (world.sidewalks.paths.Count == 0) return;
            var rng = autoRng;
            var look = Catalog.RandomLook(rng);
            var door = new Vec2(x + Math.Sin(heading) * 0.45, y - Math.Cos(heading) * 0.45);
            AddPerson(Pedestrian.Create(look, world.sidewalks, rng, door));
        }

        void AddPerson(Pedestrian p)
        {
            people.Add(p);
            avatars.Add(Avatar.Of(p.look, autoRng.Next(), world.root.transform));
        }

        /// <summary>Your car, in place of the one you had (you only ever have one).</summary>
        int AddCar(Vehicle car)
        {
            foreach (var c in cars) RemoveCar(c);
            cars.Clear();
            driving = null;
            cars.Add(new MyCar { car = car, view = new CarView(library.Get(Catalog.CARS[car.model]), world.root.transform) });
            return 0;
        }

        void RemoveCar(MyCar c) => c.view.Dispose();

        void GetOut()
        {
            var p = player;
            if (driving == null || world == null || p == null) return;
            var car = cars[driving.Value].car;
            if (car.Airborne)
            {
                overlay.Flash("Land first: ease back to come down on open ground");
                return;
            }
            Vec2 spot;
            if (car.kind == VehicleKind.Boat)
            {
                // Off a boat only onto a dock or the shore, never into the water.
                var dry = Vehicle.ExitSpot(car, (x, y) => Player.Standable(x, y, open, world.model, world.solids, walkPaved));
                if (dry == null)
                {
                    overlay.Flash("Pull in beside a dock or the shore to get out");
                    return;
                }
                spot = dry.Value;
            }
            else spot = ExitBeside(car);
            car.speed = 0;
            driving = null;
            if (autoDrive != null)
            {
                autoDrive = null;
                OnAutoChange?.Invoke();
            }
            held.Clear();
            p.x = spot.x;
            p.y = spot.y;
            p.Halt();
            var f = car.Forward;
            p.heading = DetMath.Atan2(f.x, f.y);
            p.speed = 0;
            OnCarChange?.Invoke(false);
        }

        Vec2 ExitBeside(Vehicle car) =>
            Vehicle.ExitSpot(car, (x, y) => Player.Standable(x, y, open, world.model, world.solids, walkPaved, OnFootBeyond)) ?? StandableNear(new Vec2(car.x, car.y));

        void LeaveRide()
        {
            var p = player;
            if (riding == null || p == null) return;
            riding = null;
            var car = new Vehicle(0, p.x, p.y, Math.PI / 2 - p.heading);
            var spot = ExitBeside(car);
            p.x = spot.x;
            p.y = spot.y;
            p.lift = 0;
            p.rise = 0;
            p.Halt();
            p.speed = 0;
            held.Clear();
            OnCarChange?.Invoke(false);
        }

        void FollowRide()
        {
            var p = player;
            if (riding == null || p == null) return;
            RemoteDriver? d = null;
            if (remotes != null)
            {
                foreach (var r in remotes.Drivers()) if (r.key == riding) d = r;
                // Into the next room of the county: the same driver, by a new key.
                if (d == null && !string.IsNullOrEmpty(ridingWith))
                    foreach (var r in remotes.Drivers())
                        if (r.id == ridingWith)
                        {
                            d = r;
                            riding = r.key;
                        }
            }
            double now = Now;
            if (d == null)
            {
                // Out of sight for a moment: on along the way it was going (and so over into the room it's in).
                var on = ride.Unseen(now, RideSettled?.Invoke() ?? true);
                if (on == null)
                {
                    LeaveRide();
                    return;
                }
                p.x = on.Value.x;
                p.y = on.Value.y;
                p.Halt();
                p.speed = 0;
                return;
            }
            ride.Seen(new Vec2(d.Value.x, d.Value.y), now);
            p.x = d.Value.x;
            p.y = d.Value.y;
            p.heading = d.Value.heading;
            // Up with the plane: the camera (chase or overhead) looks from where you sit, not the ground under it.
            p.lift = d.Value.lift;
            p.rise = 0;
            p.Halt();
            p.speed = 0;
        }

        void SyncDriver()
        {
            if (driving == null || player == null) return;
            var car = cars[driving.Value].car;
            player.x = car.x;
            player.y = car.y;
            player.Halt();
            var f = car.Forward;
            player.heading = DetMath.Atan2(f.x, f.y);
            player.speed = 0;
            // Up with a plane in the air (and so for everyone else, as the height they see you at).
            player.lift = car.altitude;
        }

        public void SetStreetsOnly(bool on)
        {
            streetsOnly = on;
            open = WalkMask();
            if (player != null && world != null && !OnTrain && !Player.Standable(player.x, player.y, open, world.model, world.solids, walkPaved, OnFootBeyond))
                Teleport(new Vec2(player.x, player.y));
        }

        byte[] WalkMask()
        {
            if (world == null) return new byte[0];
            if (streetsOnly) return Streets.Mask(world.model.tiles);
            return WalkMaskOf(world, Hilly);
        }

        /// <summary>Not into sheds or hangars, up the county's hills (`hilly`), into the water but over a bridge or a dock, or onto a station's tracks where a train stands (Player.WalkMask).</summary>
        static byte[] WalkMaskOf(TownWorld world, Func<double, double, bool> hilly) => Player.WalkMask(world.model, world.layout, hilly);

        float[] SkyFloor() => SkyFloorOf(world);

        static float[] SkyFloorOf(TownWorld world)
        {
            int w = world.model.width, h = world.model.height;
            var o = new float[w * h];
            foreach (var b in world.boxes)
                for (int y = Math.Max(0, (int)Math.Floor(b.y0)); y <= Math.Min(h - 1, (int)Math.Floor(b.y1)); y++)
                    for (int x = Math.Max(0, (int)Math.Floor(b.x0)); x <= Math.Min(w - 1, (int)Math.Floor(b.x1)); x++)
                        o[Grid.Index(x, y, w)] = Math.Max(o[Grid.Index(x, y, w)], (float)(b.top + ROOF_CLEARANCE));
            return o;
        }

        /// <summary>The lowest a plane may fly at (x, y); off the map, the open country in the county (Infinity elsewhere: it can't fly past).</summary>
        double FloorAt(double x, double y)
        {
            int w = world.model.width, h = world.model.height;
            // Over the county's hills, as over a roof: clear of them.
            double hill = Hilly(x, y) ? Rise(x, y) + ROOF_CLEARANCE : 0;
            if (x < 0.5 || y < 0.5 || x > w - 0.5 || y > h - 0.5) return Countryside != null && Countryside(x, y) ? hill : double.PositiveInfinity;
            return Math.Max(hill, skyFloor[Grid.Index((int)Math.Floor(x), (int)Math.Floor(y), w)]);
        }

        /// <summary>The lowest a plane may fly at (x, y): clear of the roofs (Infinity where it can't fly).</summary>
        public double FlyFloor(double x, double y) => world != null ? FloorAt(x, y) : 0;

        /// <summary>The town's buildings as boxes (map rectangles and how high their tops are).</summary>
        public IReadOnlyList<Box> Boxes => world != null ? (IReadOnlyList<Box>)world.boxes : Array.Empty<Box>();

        Func<double, double, bool> OpenFor(Vehicle car) => car.kind == VehicleKind.Boat ? canSail : car.kind == VehicleKind.Plane ? canTaxi : canDrive;

        public bool IsStreetsOnly => streetsOnly;

        public void Rotate(int step)
        {
            if (room != null)
            {
                roomTurn += step;
                return;
            }
            if (mode == CameraMode.Close)
            {
                chaseSwing += (step * Math.PI) / 6;
                return;
            }
            SetStop(CameraStop + step);
        }

        public void Tilt(int step)
        {
            if (mode == CameraMode.Close) chaseTilt = Orbit.ClampTilt(Orbit.CHASE_TILTS, chaseTilt + step);
            else isoTilt = Orbit.ClampTilt(Orbit.ISO_TILTS, isoTilt + step);
        }

        double TargetPitch => mode == CameraMode.Close ? Orbit.TiltPitch(Orbit.CHASE_TILTS, chaseTilt) : Orbit.TiltPitch(Orbit.ISO_TILTS, isoTilt);

        public void SetCameraMode(CameraMode m)
        {
            if (m == mode) return;
            mode = m;
            held.Clear();
            chaseSwing = 0;
            if (player != null) chaseYawNow = Orbit.ChaseYaw(player.heading);
            shownChaseDistance = chaseDistance;
            snap = true;
        }

        public CameraMode Mode => mode;

        public void LookAlongWalk()
        {
            var p = player;
            if (p == null) return;
            if (room != null)
            {
                roomTurn = 0;
                return;
            }
            if (mode == CameraMode.Close)
            {
                // Behind the car again; on foot, round behind you (the camera's yours there, so it's a swing).
                chaseSwing = InCar ? 0 : Orbit.ShortestTurn(chaseYawNow, Orbit.ChaseYaw(p.heading));
                return;
            }
            var dir = p.AutoHeading() ?? new Vec2(Math.Sin(p.heading), Math.Cos(p.heading));
            if (Numbers.Hypot(dir.x, dir.y) < 1e-6) return;
            SetStop(Orbit.StopLookingAlong(dir));
        }

        /// <summary>
        /// The camera swung round behind the way you face (Tab, or a click of the right stick), on foot, at the wheel or
        /// aboard a train: overhead, to straight behind you (not the nearest of its stops), eased round as every turn is.
        /// </summary>
        public void CameraBehind()
        {
            var p = player;
            if (p == null) return;
            if (room != null)
            {
                roomTurn = 0;
                return;
            }
            if (mode == CameraMode.Close)
            {
                chaseSwing = InCar ? 0 : Orbit.ShortestTurn(chaseYawNow, Orbit.ChaseYaw(p.heading));
                return;
            }
            targetYaw += Orbit.ShortestTurn(targetYaw, Orbit.ChaseYaw(p.heading));
        }

        public int CameraStop => Orbit.NearestStop(targetYaw);

        void SetStop(int k) => targetYaw += Orbit.ShortestTurn(targetYaw, Orbit.StopYaw(k));

        public void SetNight(bool on) => night = on;

        public bool IsNight => night;

        /// <summary>Night as it's shown: the town's, or a deserted mission's (Deserted).</summary>
        bool Dark => night || Deserted;

        /// <summary>Night or day straight away, without the fade.</summary>
        public double Dusk => dusk;

        /// <summary>Zoom to `z` (MIN_ZOOM: as far out as play goes), clamped.</summary>
        public void SetZoom(double z) => zoom = Math.Min(MAX_ZOOM, Math.Max(MIN_ZOOM, z));

        /// <summary>Draw the town as the camera sees it now into `target`, at the target's shape (no UI).</summary>
        public void Capture(RenderTexture target)
        {
            var request = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = target };
            if (!UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(camera, request)) return;
            var rect = camera.rect;
            camera.rect = new UnityEngine.Rect(0, 0, 1, 1);
            camera.aspect = (float)target.width / target.height;
            UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera, request);
            camera.ResetAspect();
            camera.rect = rect;
        }

        public void SetNightNow(bool on)
        {
            night = on;
            dusk = on ? 1 : 0;
            OnNightChange?.Invoke();
        }

        // Input ----------------------------------------------------------------------------------

        void OnKeyDown(Key code, bool repeat)
        {
            if (background || Attract || inDialogue) return;
            if (code == Key.LeftShift || code == Key.RightShift) shift = true;
            if (code == Key.Q || code == Key.E)
            {
                if (!repeat) Rotate(code == Key.Q ? -1 : 1);
                return;
            }
            if (code == Key.Z || code == Key.X || code == Key.PageUp || code == Key.PageDown)
            {
                if (!repeat) Tilt(code == Key.X || code == Key.PageUp ? 1 : -1);
                return;
            }
            if (code == Key.F)
            {
                if (!repeat) LookAlongWalk();
                return;
            }
            // Tab (the big map's own while it's open: the town or the county).
            if (code == Key.Tab)
            {
                if (!repeat && !overlay.MapOpen) CameraBehind();
                return;
            }
            if (code == Key.G || code == Key.B)
            {
                if (!repeat && !StandFromPicnic()) ToggleCar();
                return;
            }
            // A hug, a high five, a picnic (ExploreView.Together.cs).
            if (code == Key.H || code == Key.Digit5)
            {
                if (!repeat) GesturePress(code == Key.H ? ActKind.Hug : ActKind.Five, true);
                return;
            }
            if (code == Key.P)
            {
                if (!repeat) PicnicPress(true);
                return;
            }
            if (code == Key.Space)
            {
                space = true;
                if (!repeat) Jump();
                return;
            }
            if (!KEYS.ContainsKey(code)) return;
            WalkFor = null;
            if (autoDrive != null)
            {
                autoDrive = null;
                OnAutoChange?.Invoke();
            }
            if (player != null && player.IsAuto)
            {
                var k = KEYS[code];
                var d = Orbit.ScreenToWorld(new Vec2(k.x, k.y), inputYaw);
                if (!repeat && d != null) player.Command(d.Value);
                return;
            }
            if (!held.Contains(code)) held.Add(code);
        }

        void OnKeyUp(Key code)
        {
            held.Remove(code);
            if (code == Key.LeftShift || code == Key.RightShift) shift = input.ShiftHeld;
            if (code == Key.Space) space = false;
        }

        /// <summary>The mouse wheel over the view.</summary>
        public void Wheel(double deltaY, bool ctrl)
        {
            double k = Math.Exp(-deltaY * (ctrl ? 0.01 : 0.0015));
            if (mode == CameraMode.Close) chaseDistance = Math.Min(CHASE_MAX, Math.Max(CHASE_MIN, chaseDistance / k));
            else zoom = Math.Min(MAX_ZOOM, Math.Max(MIN_ZOOM, zoom * k));
        }

        void ReadPad(double dt)
        {
            var s = input.Pad;
            if (Attract)
            {
                padState = PadState.Idle;
                return;
            }
            if (background)
            {
                padState = PadState.Idle;
                if (s.Pressed(Button.Menu)) OnPadAction?.Invoke(PadAction.Menu);
                return;
            }
            if (PadHeld)
            {
                padState = PadState.Idle;
                return;
            }
            if (inDialogue)
            {
                // The conversation reads the pad itself (MissionPlay).
                padState = PadState.Idle;
                if (s.Pressed(Button.Menu)) OnPadAction?.Invoke(PadAction.Menu);
                return;
            }
            if (overlay.MapOpen)
            {
                // The big map: the left stick moves the reticle, A sets a waypoint there, Y clears it, X goes back to the town map, B or Start closes.
                padState = PadState.Idle;
                // LB and RB: the town or the county round it.
                if (s.Pressed(Button.LB)) overlay.SwitchMapTab(-1);
                if (s.Pressed(Button.RB)) overlay.SwitchMapTab(1);
                double rate = RETICLE_RATE * Math.Max(world?.model.width ?? 100, world?.model.height ?? 100) / 100;
                if (!overlay.CountyShown)
                {
                    if (s.move.x != 0 || s.move.y != 0) overlay.MoveReticle(new Vec2(s.move.x * rate * dt, s.move.y * rate * dt));
                    if (s.Pressed(Button.A)) SetWaypoint(overlay.Reticle);
                    if (s.Pressed(Button.Y)) ClearWaypoint();
                }
                else
                {
                    // The county: the stick picks a town, a push at a time; A for directions there, Y to go there now.
                    double push = Math.Max(Math.Abs(s.move.x), Math.Abs(s.move.y));
                    if (push > 0.6 && !countyStick)
                    {
                        countyStick = true;
                        overlay.StepCountyPick(new Vec2(s.move.x, s.move.y));
                    }
                    else if (push < 0.3) countyStick = false;
                    if (s.Pressed(Button.A)) overlay.CountyDirections();
                    if (s.Pressed(Button.Y)) overlay.CountyTravel();
                }
                if (s.Pressed(Button.B) || s.Pressed(Button.Menu)) overlay.CloseMap();
                if (s.Pressed(Button.X))
                {
                    overlay.CloseMap();
                    OnPadAction?.Invoke(PadAction.BackToMap);
                }
                return;
            }
            if (overlay.Choosing)
            {
                // A grid of characters or cars is open: LB and RB step through them (and switch grids), A picks, B closes.
                padState = PadState.Idle;
                var chooser = new[] { (Button.LB, PadAction.Characters), (Button.RB, PadAction.Cars), (Button.A, PadAction.ChooserPick), (Button.B, PadAction.ChooserClose), (Button.Menu, PadAction.ChooserClose) };
                foreach (var (b, action) in chooser) if (s.Pressed(b)) OnPadAction?.Invoke(action);
                return;
            }
            padState = s;
            // The one place the pad's buttons are given their jobs (RT / LT, A held to boost and RT to sprint are read in Tick).
            if (s.Pressed(Button.A) && !(OnPadA?.Invoke() ?? false)) Jump();
            if (s.Pressed(Button.LeftStick)) sprintLatch = true;
            if (s.Pressed(Button.RightStick)) CameraBehind();
            var actions = new[] { (Button.B, PadAction.Car), (Button.X, PadAction.Center), (Button.Y, PadAction.Night), (Button.View, PadAction.NewCharacter) };
            // X, Y and B go to a hug, a high five or a picnic when there's one to be had (ExploreView.Together.cs).
            foreach (var (b, action) in actions) if (s.Pressed(b) && !PadTogether(b)) OnPadAction?.Invoke(action);
            if (s.Pressed(Button.Menu)) ToggleMap();
            if (s.Pressed(Button.RB)) FindNearest();
            if (s.Pressed(Button.LB)) OnPadAction?.Invoke(PadAction.Characters);
            if (s.Pressed(Button.Left)) Rotate(-1);
            if (s.Pressed(Button.Right)) Rotate(1);
            if (mode == CameraMode.Close && room == null) chaseSwing += s.look.x * PAD_SWING_RATE * dt;
            else
            {
                int turn = lookFlickX.Update(s.look.x);
                if (turn != 0) Rotate(turn);
            }
            int tilt = lookFlickY.Update(s.look.y);
            if (tilt != 0) Tilt(-tilt);
            int zoomDir = (s.Held(Button.Up) ? 1 : 0) - (s.Held(Button.Down) ? 1 : 0);
            if (zoomDir != 0)
            {
                double k = Math.Exp(zoomDir * PAD_ZOOM_RATE * dt);
                if (mode == CameraMode.Close) chaseDistance = Math.Min(CHASE_MAX, Math.Max(CHASE_MIN, chaseDistance / k));
                else zoom = Math.Min(MAX_ZOOM, Math.Max(MIN_ZOOM, zoom * k));
            }
            int flick = moveFlick.Update(Numbers.Hypot(s.move.x, s.move.y));
            if (autoDrive != null)
            {
                if (flick != 0 || s.Pressed(Button.RT) || s.Pressed(Button.LT))
                {
                    autoDrive = null;
                    OnAutoChange?.Invoke();
                }
            }
            else if (flick != 0 && player != null && player.IsAuto)
            {
                var d = Orbit.ScreenToWorld(s.move, inputYaw);
                if (d != null) player.Command(d.Value);
            }
        }

        /// <summary>One display frame: read the pad, step the town in small slices, then draw.</summary>
        public void Update()
        {
            double now = Now;
            double left = Math.Min(0.5, Math.Max(0, (now - last) / 1000));
            last = now;
            ReadPad(Math.Min(0.1, left));
            while (left > 1e-6)
            {
                double dt = Math.Min(0.05, left);
                ErrorReporter.Where = "tick";
                lastSlice = left - dt <= 1e-6;
                Tick(dt);
                left -= dt;
            }
            ErrorReporter.Where = "frame";
            simAt = now;
            // The same span the town was just stepped by (at most half a second): a shorter one here made a long
            // frame's drive (a car going 10 tiles in it) look like a jump to the cameras' followers, which held the
            // look point back and tipped the close camera down at the road.
            Frame(Math.Min(0.5, Math.Max(0, (now - lastFrame) / 1000)));
            lastFrame = now;
        }

        static double Clamp1(double v) => Math.Max(-1, Math.Min(1, v));

        void Tick(double dt)
        {
            if (world == null) return;
            time += dt;
            double kx = 0, ky = 0;
            foreach (var code in held)
            {
                if (overlay.MapOpen) break;
                kx += KEYS[code].x;
                ky += KEYS[code].y;
            }
            var pad = padState;
            var inputV = new Vec2(kx + pad.move.x, ky + pad.move.y);
            var p = player;
            // A mission moving you on foot; back on the ground (and in sight) once it's done.
            var scripted = p != null && driving == null && riding == null ? Scripted?.Invoke() : null;
            if (p != null && scripted == null && (p.floor != 0 || p.sit != 0 || scriptHidden))
            {
                p.floor = 0;
                p.sit = 0;
                scriptHidden = false;
            }
            // Hugs, high fives and picnics (ExploreView.Together.cs): what you're doing, sat down or getting up.
            if (scripted == null && riding == null && driving == null) UpdateTogether(dt);
            steering = held.Count > 0 || pad.move.x != 0 || pad.move.y != 0;
            if (!steering)
            {
                inputYaw = ViewYaw;
                sprintLatch = false;
            }
            // Faster: Shift on the keys either way; on the pad, RT (as far as it's pulled) or a click of the left
            // stick sprints on foot, and A held boosts at the wheel (where RT is the gas).
            bool turbo = shift || pad.Held(Button.A);
            if (p != null) p.sprintLevel = shift || sprintLatch ? 1 : pad.rt;
            if (p != null) p.jumpHeld = space || pad.Held(Button.A);
            if (p != null && riding != null) FollowRide();
            else if (p != null && driving != null)
            {
                var car = cars[driving.Value].car;
                FlyHeld = steering || Math.Abs(pad.rt) > 0.05 || Math.Abs(pad.lt) > 0.05 || turbo || Autopilot != null;
                if (FlyOverride != null && FlyOverride(car, dt))
                {
                }
                else if (autoDrive != null)
                {
                    var others = traffic?.Positions().Select(c => new Vec2(c.x, c.y)).ToList() ?? new List<Vec2>();
                    for (int i = 0; i < cars.Count; i++) if (i != driving) others.Add(new Vec2(cars[i].car.x, cars[i].car.y));
                    autoDrive.Step(car, dt, others);
                }
                else if (Autopilot?.Invoke() is var (apThrottle, apSteer, apBoost))
                    car.Drive(Clamp1(apThrottle), Clamp1(apSteer), dt, OpenFor(car), apBoost, FloorAt);
                else
                {
                    double throttle = Controls.Throttle(ky, pad.move, pad.rt, pad.lt);
                    // Boost on its own (shift, or A held) puts your foot down: a car speeds up with it.
                    if (turbo && throttle == 0 && car.kind == VehicleKind.Car) throttle = 1;
                    car.Drive(throttle, Controls.Steer(kx, pad.move.x), dt, OpenFor(car), turbo, FloorAt);
                }
                SyncDriver();
            }
            else if (p != null && scripted != null)
            {
                var s = scripted.Value;
                p.x = s.at.x;
                p.y = s.at.y;
                p.floor = s.floor;
                p.lift = s.lift;
                p.rise = s.rise;
                p.heading = s.heading;
                p.speed = s.pace;
                p.sit = s.sit;
                p.Halt();
                scriptHidden = !s.shown;
            }
            else if (p != null && HoldTogether(p, inputV, dt))
            {
                // Sat at a picnic, or in a hug or high five: held there (ExploreView.Together.cs).
            }
            else
            {
                // On foot, in either camera: push where you want to go as the screen shows it. Overhead, the
                // camera's heading is held from when you started moving; close behind you, it's the camera's own
                // (it only comes round behind you as you walk away from it: PlaceChase).
                double frame = mode == CameraMode.Close && room == null ? chaseYawNow : inputYaw;
                var d = Orbit.ScreenToWorld(inputV, frame);
                double k = Controls.WalkShare(Numbers.Hypot(inputV.x, inputV.y));
                if (p != null) p.barrier = Fences ?? Platform;
                var push = d != null ? new Vec2(d.Value.x * k, d.Value.y * k) : (Vec2?)null;
                // Walked for (aboard a train), till you move yourself.
                if (WalkFor != null && steering) WalkFor = null;
                if (p != null && WalkFor != null) push = WalkFor();
                // Aboard, the train walks you instead of Update, so a jump's flight is stepped here: without it, a jump
                // aboard never came down (stuck in the air, and unable to jump again, till you got off).
                if (p != null && OnFoot != null && OnFoot(push, dt)) p.Fall(dt);
                else p?.Update(push, dt, world.model, open, world.solids, walkPaved, OnFootBeyond);
            }
            UpdateDoors(dt);
            UpdateRoom();
            UpdateCompany(dt);
            KeepCompany(dt);
            if (authority)
            {
                foreach (var q in people) if (!q.following) q.Update(dt);
                // The town's traffic in steps of up to a tenth of a second, as the server's sim steps it (SimTown.TICK),
                // however many slices a slow frame is cut into: at 5 fps a frame was four whole-town traffic steps,
                // which made the frame slower still (beta, 15 December 2026, the web build hosting). A fast frame is
                // one slice, stepped as before.
                trafficOwed += dt;
                // Catching up (started ahead, or warming up a share a frame: Lean.WarmByFrame), every frame till it's there.
                if (trafficOwed >= TRAFFIC_STEP - 1e-9 || lastSlice || catchUp)
                {
                    double step = trafficOwed;
                    trafficOwed = 0;
                    // Traffic stops for you, everyone else and every car left at the kerb.
                    var obstacles = cars.Select(c => new Vec2(c.car.x, c.car.y)).ToList();
                    if (p != null && !InCar && room == null) obstacles.Add(new Vec2(p.x, p.y));
                    foreach (var o in others) obstacles.Add(PositionOf(o.key) ?? new Vec2(o.x, o.y));
                    obstacles.AddRange(Obstacles);
                    obstacles.AddRange(othersParkedAt.Values);
                    // Not started yet, where starting it in one frame would be seconds (the web): begun a share a frame,
                    // then caught up as below.
                    if (traffic != null && lifeSteps == null && !traffic.life.Started && Lean.WarmByFrame)
                    {
                        lifeSteps = traffic.BeginSteps(Porchlight.Life.TownClock.Now()).GetEnumerator();
                        catchUp = true;
                    }
                    if (lifeSteps != null)
                    {
                        var begun = System.Diagnostics.Stopwatch.StartNew();
                        while (begun.Elapsed.TotalMilliseconds < CATCH_UP_MS)
                            if (!lifeSteps.MoveNext())
                            {
                                lifeSteps = null;
                                break;
                            }
                    }
                    // Started ahead (made before you got here): on from where it was to the time now, a few ms of work
                    // a frame (a big town's minutes at once would be a long frame), then by the frame as ever.
                    else if (catchUp && traffic != null)
                    {
                        if (traffic.CatchUp(Porchlight.Life.TownClock.Now(), CATCH_UP_MS, obstacles, step)) catchUp = false;
                    }
                    else traffic?.Update(step, obstacles);
                }
            }
            else if (traffic != null)
            {
                // Your company is walked here, not by the host: keep them where this client has them.
                var mine = followers.Select(f => (f, f.x, f.y, f.heading, f.speed)).ToList();
                if (noticing != null) mine.Add((noticing, noticing.x, noticing.y, noticing.heading, 0));
                sync.You = p != null && !InCar ? new Vec2(p.x, p.y) : (Vec2?)null;
                sync.Step(dt, traffic.cars, people);
                foreach (var (f, x, y, heading, speed) in mine)
                {
                    f.x = x;
                    f.y = y;
                    f.heading = heading;
                    f.speed = speed;
                }
                noticing?.Update(dt);
            }
            UpdateFind(dt);
            dusk += ((Dark ? 1 : 0) - dusk) * Math.Min(1, dt * 2.5);
            KeepInSight(dt);
        }

        void UpdateDoors(double dt)
        {
            var p = player;
            for (int i = 0; i < world.doors.Count; i++)
            {
                var d = world.doors[i];
                var at = d.at;
                bool near = p != null && !InCar && Math.Abs(p.x - at.x) < DOOR_REACH && Math.Abs(p.y - at.y) < DOOR_REACH && Numbers.Hypot(p.x - at.x, p.y - at.y) < DOOR_REACH;
                foreach (var o in DoorOpeners) near = near || Numbers.Hypot(o.x - at.x, o.y - at.y) < DOOR_REACH;
                double target = near ? 1 : 0;
                if (d.open == target) continue;
                d.open = target > d.open ? Math.Min(1, d.open + dt * DOOR_SPEED) : Math.Max(0, d.open - dt * DOOR_SPEED);
                world.SwingDoor(i);
            }
            ShowRooms();
        }

        /// <summary>Put keepers in the rooms there's a way to see into: the one you're in, any with a door open, and those close by on foot.</summary>
        void ShowRooms()
        {
            var p = player;
            wantedRooms.Clear();
            if (room != null) wantedRooms.Add(room.Value);
            foreach (var d in world.doors) if (d.open > 0) wantedRooms.Add(d.room);
            if (p != null && !InCar)
            {
                for (int i = 0; i < world.rooms.Count; i++)
                {
                    var r = world.rooms[i];
                    double dx = Math.Max(0, Math.Max(r.x0 - p.x, p.x - r.x1));
                    double dy = Math.Max(0, Math.Max(r.y0 - p.y, p.y - r.y1));
                    if (dx * dx + dy * dy < ROOM_NEAR * ROOM_NEAR) wantedRooms.Add(i);
                }
            }
            foreach (int id in shownRooms.Where(id => !wantedRooms.Contains(id)).ToList()) ShowRoom(id, false);
            foreach (int id in wantedRooms) ShowRoom(id, true);
            ShowInteriors();
        }

        /// <summary>
        /// Only the rooms near you are drawn: every one in the town at once was a lot of draw calls for windows too far off to see into.
        /// Where memory is short (Lean.LazyRooms) only those are furnished at all: built as they come within reach, a few
        /// milliseconds' worth a frame (the one you're in or looking into at once), and taken down once well out of it.
        /// Bransel's 2,229 rooms, furnished whether anyone was near or not, were tens of thousands of pieces.
        /// </summary>
        void ShowInteriors()
        {
            double vx = player != null ? player.x : focus.x, vy = player != null ? player.y : focus.z;
            bool lazy = Lean.LazyRooms;
            furnishing.Restart();
            int released = 0;
            for (int i = 0; i < world.rooms.Count; i++)
            {
                var r = world.rooms[i];
                double dx = Math.Max(0, Math.Max(r.x0 - vx, vx - r.x1));
                double dy = Math.Max(0, Math.Max(r.y0 - vy, vy - r.y1));
                double d2 = dx * dx + dy * dy;
                bool wanted = wantedRooms.Contains(i);
                bool on = wanted || d2 < INTERIOR_REACH * INTERIOR_REACH;
                if (lazy && !world.HasInterior(i))
                {
                    if (!on || !wanted && furnishing.Elapsed.TotalMilliseconds > FURNISH_MS) continue;
                }
                else if (lazy && !on && d2 > INTERIOR_LETGO * INTERIOR_LETGO && i != room && released < LETGO_A_FRAME)
                {
                    world.ReleaseInterior(i);
                    released++;
                    continue;
                }
                var it = world.InteriorOf(i);
                if (it.Visible != on) it.Visible = on;
            }
        }

        readonly System.Diagnostics.Stopwatch furnishing = new System.Diagnostics.Stopwatch();
        /// <summary>How long rooms coming into reach may take to furnish in a frame (Lean.LazyRooms), and how many out of it are taken down.</summary>
        const double FURNISH_MS = 3;
        const int LETGO_A_FRAME = 8;
        /// <summary>How far off a furnished room is taken down (past INTERIOR_REACH, so one at the edge isn't built and taken down over and over).</summary>
        const double INTERIOR_LETGO = 40;

        void UpdateRoom()
        {
            var p = player;
            int? now = null;
            // At the wheel (or flying over a building, or up on its roof) you're never in its rooms.
            if (p != null && !InCar && p.floor + p.lift < ROOF_LIFT)
            {
                var at = new Vec2(p.x, p.y);
                if (room != null && Interiors.InRoom(world.rooms[room.Value], at, Interiors.LEAVE_MARGIN)) now = room;
                else
                {
                    int found = world.rooms.FindIndex(r => Interiors.InRoom(r, at, Interiors.ENTER_MARGIN));
                    now = found < 0 ? (int?)null : found;
                }
            }
            if (now == room) return;
            if (room != null)
            {
                world.SetShellVisible(room.Value, true);
                var it = world.InteriorOf(room.Value);
                foreach (var side in it.walls.Keys.ToList()) it.SetWallScale(side, 1);
                it.CastShadows(false);
            }
            var left = room;
            room = now;
            roomTurn = 0;
            if (left != null && now == null && mode == CameraMode.Iso)
            {
                SetStop(Orbit.NearestStop(yaw));
            }
            if (left != null && now == null && mode == CameraMode.Close && p != null)
            {
                var cp = MapOf(chasePos);
                chaseYawNow = DetMath.Atan2(cp.x - p.x, cp.z - p.y);
                shownChaseDistance = Math.Min(CHASE_MAX, Numbers.Hypot(cp.x - p.x, cp.z - p.y) / Math.Cos(CHASE_TILT_GUESS));
            }
            if (now != null)
            {
                world.SetShellVisible(now.Value, false);
                world.InteriorOf(now.Value).CastShadows(true);
                ShowRoom(now.Value, true);
            }
        }

        void ShowRoom(int id, bool on)
        {
            if (on == shownRooms.Contains(id)) return;
            if (on) shownRooms.Add(id);
            else shownRooms.Remove(id);
            if (on) ShowKeeper(id);
            else if (keepers.TryGetValue(id, out var k)) k.avatar.Visible = false;
        }

        void ShowKeeper(int id)
        {
            var spot = world.plans[id].keeper;
            if (spot == null) return;
            if (!keepers.TryGetValue(id, out var k))
            {
                var rng = new Rng($"{world.model.seed}::keeper::{id}");
                var look = Catalog.RandomLook(rng);
                var walker = new Walker(look, spot.Value.x, spot.Value.y) { heading = spot.Value.rot };
                var avatar = Avatar.Of(look, rng.Next(), world.root.transform);
                avatar.SnapYaw(spot.Value.rot);
                k = new Keeper { walker = walker, avatar = avatar };
                keepers[id] = k;
            }
            k.avatar.Visible = true;
        }

        void KeepInSight(double dt)
        {
            var p = player;
            sightTimer -= dt;
            if (p == null)
            {
                hidden = false;
                return;
            }
            if (sightTimer <= 0)
            {
                sightTimer = 0.1;
                // Flying over the roofs, nothing's in the way.
                hidden = room == null && !(InCar && p.lift > 0) && Blocked(new Vec2(p.x, p.y), Orbit.StopYaw(CameraStop));
            }
            var car = driving != null ? cars[driving.Value].car : null;
            if (!p.IsAuto && car == null)
            {
                walkDir = null;
                return;
            }
            Vec2? h = car != null ? (Math.Abs(car.speed) > 0.4 ? car.Forward : (Vec2?)null) : p.AutoHeading();
            if (h != null && Numbers.Hypot(h.Value.x, h.Value.y) > 1e-6)
            {
                if (walkDir == null) walkDir = h;
                double k = Math.Min(1, dt * HEADING_SMOOTHING);
                walkDir = new Vec2(walkDir.Value.x + (h.Value.x - walkDir.Value.x) * k, walkDir.Value.y + (h.Value.y - walkDir.Value.y) * k);
            }
        }

        bool Blocked(Vec2 at, double yawAt)
        {
            var o = Orbit.CameraOffset(yawAt, pitch);
            foreach (var b in world.boxes) if (Orbit.RayHitsBox(at, SIGHT_HEIGHT, o, b)) return true;
            return false;
        }

        // Drawing -------------------------------------------------------------------------------

        struct Fixed
        {
            public double yaw, pitch, zoom, half;
            public Vector3 focus; // map terms: (x, height, map y)
        }

        void Frame(double dt)
        {
            if (world == null) return;
            if (background)
            {
                camera.enabled = false;
                return;
            }
            camera.enabled = true;
            if (settling != null && !settling.MoveNext()) settling = null;
            UpdateWeather(dt);
            var p = player;
            // Driving Santa's sleigh, you're sat in its seat yourself (once its cars are placed, below).
            var seatedIn = SeatedIn();
            if (p != null && playerAvatar != null && seatedIn == null)
            {
                // Out of a seat (or up out of a chimney), facing just the way you are, not turning round from however
                // you last faced on your feet.
                bool shown = !InCar && !scriptHidden;
                if (shown && !playerAvatar.Visible) playerAvatar.SnapYaw(p.heading);
                playerAvatar.Visible = shown;
                playerAvatar.Update(p, dt);
            }
            // Everyone and everything else, then the camera. One part of this going wrong every frame (as after joining
            // someone from aboard a train, issue #40) left the camera where it was while you walked off: it's caught,
            // reported (with the part it was in), and the camera still follows you.
            try
            {
                OthersFrame(p, seatedIn, dt);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            ErrorReporter.Where = "frame:camera";
            CameraFrame(p, dt);
        }

        /// <summary>The frame's cars, townsfolk, other players and the town's goings-on, as drawn.</summary>
        void OthersFrame(Player p, (Transform seat, double heading)? seatedIn, double dt)
        {
            ErrorReporter.Where = "frame:cars";
            for (int i = 0; i < cars.Count; i++)
            {
                var c = cars[i];
                // The car you're driving shows through buildings, as you do on foot.
                bool through = i == driving;
                if (c.seeThrough != through)
                {
                    c.seeThrough = through;
                    c.view.SetLayer(through ? LayerMask.NameToLayer(Avatar.PLAYER_LAYER) : 0);
                }
                var f = c.car.Forward;
                // Santa's in his sleigh's seat only while you are (its own Santa, unless you're sat there yourself).
                if (c.view.Sleigh != null) c.view.Sleigh.SantaAboard = i == driving && seatedIn == null;
                c.view.Place(c.car.x, c.car.y, DetMath.Atan2(f.x, f.y), c.car.altitude, c.car.pitch, c.car.bank);
                // Lit only while someone's driving it; parked, it's dark.
                c.view.Lights(i == driving ? dusk : 0);
            }
            if (seatedIn != null && p != null)
            {
                if (!playerAvatar.Visible) playerAvatar.SnapYaw(seatedIn.Value.heading);
                playerAvatar.Visible = true;
                playerAvatar.Seated(seatedIn.Value.seat, seatedIn.Value.heading, p.scale, dt);
            }
            ErrorReporter.Where = "frame:townsfolk";
            MakeAvatars(AVATARS_A_FRAME);
            // The close camera sees nobody past its fog: those further off aren't posed, animated or skinned at all.
            // Every townsperson out of doors was, every frame, wherever they were (hundreds in a big town, all on the
            // web's one thread: beta, 15 December 2026).
            // Up in the air with the view opened out, as far as its haze reaches.
            double peopleReach = SeeFarAloft
                ? Math.Max(PEOPLE_REACH, Application.platform == RuntimePlatform.WebGLPlayer ? PEOPLE_ALOFT_WEB : RenderSettings.fogEndDistance + CHASE_MAX + 4)
                : PEOPLE_REACH;
            double reach2 = mode == CameraMode.Close && !Overridden ? peopleReach * peopleReach : double.PositiveInfinity;
            for (int k = 0; k < people.Count; k++)
            {
                var q = people[k];
                if (avatars[k] == null) continue;
                double fx = q.x - focus.x, fz = q.y - focus.z;
                avatars[k].Visible = !(followersAboard && q.following) && !Deserted && !q.hidden && (q.following || fx * fx + fz * fz < reach2);
                if (!avatars[k].Visible) continue;
                avatars[k].Update(q, dt);
                avatars[k].SetWaving(q.waving > 0);
            }
            if (remotes != null)
            {
                remotes.Hidden = Emptied ? Anywhere : (Func<double, double, bool>)null;
                remotes.HideAll = Deserted;
            }
            ErrorReporter.Where = "frame:players";
            remotes?.Update(dt, driving != null && p != null ? new Vec2(p.x, p.y) : (Vec2?)null, dusk);
            ErrorReporter.Where = "frame:together";
            PoseTogether();
            ErrorReporter.Where = "frame:names";
            NameNear(dt);
            if (riding != null) FollowRide();
            ErrorReporter.Where = "frame:town";
            fleet?.Update(dusk, Emptied ? Anywhere : (Func<double, double, bool>)null, focus.x, focus.z, Math.Sqrt(reach2) + 2);
            // Running the town here: its own lights. Following the server's: as it says they stand (the
            // town's life isn't run here, so its clock and junctions stand still).
            if (traffic != null) signage?.Update(authority ? traffic.life.Now : Porchlight.Life.TownClock.Now(), dusk, authority ? null : sync);
            if (traffic != null) market?.Update(authority ? traffic.life.Now : Porchlight.Life.TownClock.Now());
            foreach (var v in othersParked.Values) v.Lights(0);
            if (Attract) targetYaw += dt * 0.06;
            foreach (var k in keepers.Values) if (k.avatar.Visible) k.avatar.Update(k.walker, dt);
            world.UpdateZoo(dt, lookOverride ?? player?.look, player != null ? new Vec2(player.x, player.y) : (Vec2?)null);
        }

        /// <summary>The camera on you (or the room you're in, or a mission's), and what's drawn over the view from it.</summary>
        void CameraFrame(Player p, double dt)
        {
            Fixed? fixedView = room != null ? RoomView(room.Value) : (Fixed?)null;
            double yawTarget = fixedView?.yaw ?? targetYaw;
            double zoomTarget = fixedView?.zoom ?? (Attract ? ATTRACT_ZOOM : zoom);
            double pitchTarget = fixedView?.pitch ?? (Attract ? ATTRACT_PITCH : TargetPitch);
            // Behind the sign-in card the turn is steady.
            yaw += Orbit.ShortestTurn(yaw, yawTarget) * (snap || Attract ? 1 : Orbit.EaseBy(5, dt));
            shownZoom += (zoomTarget - shownZoom) * (snap ? 1 : Math.Min(1, dt * (fixedView != null ? 5 : 10)));
            var target = fixedView?.focus
                ?? (Attract ? new Vector3((float)world.model.center.x, 0.3f, (float)world.model.center.y)
                : p != null ? new Vector3((float)FocusOf(p).x, 0.3f + (float)(InCar ? p.lift : p.floor), (float)FocusOf(p).y) : new Vector3((float)world.model.spawn.x, 0.3f, (float)world.model.spawn.y));
            // A position that isn't a number (one bad frame's) would leave the camera stuck there for good: skipped, and
            // a camera already lost to one starts again on you.
            if (float.IsFinite(target.x) && float.IsFinite(target.y) && float.IsFinite(target.z))
                focusFollow.Update(target.x, target.y, target.z, dt, snap || !double.IsFinite(focusFollow.ax + focusFollow.ay + focusFollow.az));
            focus = new Vector3((float)focusFollow.ax, (float)focusFollow.ay, (float)focusFollow.az);
            pitch += (pitchTarget - pitch) * (snap ? 1 : Math.Min(1, dt * 6));
            if (mode == CameraMode.Close && p != null && fixedView == null) PlaceChase(p, dt);
            if (mode == CameraMode.Close && fixedView != null) PlaceChaseInRoom(fixedView.Value, dt);
            if (room != null) CutWalls(room.Value, dt);
            Vector3? roomLight = fixedView != null ? Coords.Map(fixedView.Value.focus.x, fixedView.Value.focus.z, world.rooms[room.Value].height * 0.9) : (Vector3?)null;
            snap = false;
            overridden = room == null ? CameraOverride?.Invoke() : null;
            // Back from a mission's camera, the close camera eases over from where it was.
            if (overridden != null)
            {
                lastOverride = overridden;
                sinceOverride = 0;
            }
            else if (lastOverride != null && (sinceOverride += dt) >= OVERRIDE_EASE) lastOverride = null;
            PlaceCamera();
            PlacePointer();
            // The compass: which way the camera looks (the scene's +z is the map's north, -y), or, looking
            // straight down, which way is up on the screen.
            var fw = camera.transform.forward;
            if (fw.x * fw.x + fw.z * fw.z < 0.01f) fw = camera.transform.up;
            overlay.SetCompass(Math.Atan2(fw.x, fw.z));
            AnimateTurnArrows();

            AnimateDayNight(roomLight);
            routeTimer -= dt;
            if (routeTimer <= 0)
            {
                DrawRoute();
                routeTimer = 0.2;
            }
            bool auto = IsAuto;
            overlay.DrawMinimap(p != null ? new Vec2(p.x, p.y) : (Vec2?)null, ViewQuad(), auto || FindTarget == null ? Goal : FindTarget, auto || FindTarget == null ? Route : OnTheMap(findRoute));
            hudTimer -= dt;
            if (hudTimer <= 0)
            {
                UpdateHud();
                hudTimer = 0.25;
            }
        }

        void UpdateHud()
        {
            var p = player;
            var it = p?.AutoItinerary();
            steps = autoDrive != null
                ? Directions.ForDrive(world.names, autoDrive.Stretches())
                : it != null ? Directions.ForWalk(world.sidewalks, world.names, it) : findSteps;
            if (it != null && !it.joining) street = world.names.ofRoad[world.sidewalks.paths[it.start.path].road];
            else street = p != null && room == null ? StreetAt(new Vec2(p.x, p.y)) : null;
            string name = street != null ? world.names.streets[street.Value].name : null;
            overlay.SetHud(name, steps);
            bool pad = input.Connected;
            if (driving != null)
            {
                var car = cars[driving.Value].car;
                int kmh = Numbers.RoundInt((Math.Abs(car.speed) / Vehicle.TOP_SPEED) * 50);
                if (car.kind == VehicleKind.Plane)
                    overlay.SetPrompt(car.Airborne
                        ? pad ? $"Flying · {kmh} km/h · {Numbers.RoundInt(car.altitude * 4)} m up · RT climb, hold A faster, LT descend, stick banks · land to get out" : $"Flying · {kmh} km/h · {Numbers.RoundInt(car.altitude * 4)} m up · W climb, S descend, Shift faster, A/D bank · land to get out"
                        : pad ? $"Taxiing · {kmh} km/h · RT full throttle to take off, LT brake, stick steers · B to get out" : $"Taxiing · {kmh} km/h · hold W to take off, Shift boost, S brake, A/D steer · G to get out");
                else if (car.kind == VehicleKind.Boat)
                    overlay.SetPrompt(pad ? $"Sailing · {kmh} km/h · RT throttle, hold A boost, LT astern, stick steers · B to get out at a dock or the shore" : $"Sailing · {kmh} km/h · W/S throttle and astern, Shift boost, A/D steer · G to get out at a dock or the shore");
                else overlay.SetPrompt(autoDrive != null
                    ? pad ? $"Auto drive · {kmh} km/h · stick or triggers take the wheel · B to get out" : $"Auto drive · {kmh} km/h · arrows take the wheel · T stop · G to get out"
                    : pad ? $"Driving · {kmh} km/h · RT gas, LT brake, hold A boost, stick steers · B to get out" : $"Driving · {kmh} km/h · W/S speed and brake, Shift boost, A/D steer · T auto drive · G to get out");
            }
            else if (riding != null)
            {
                string driverName = null;
                if (remotes != null) foreach (var d in remotes.Drivers()) if (d.key == riding) driverName = d.name;
                overlay.SetPrompt(RidingAloft
                    ? $"Flying with {driverName ?? "them"} · {Numbers.RoundInt(p.lift * 4)} m up · out once they land"
                    : $"Riding with {driverName ?? "them"} · {(pad ? "B" : "G")} to get out");
            }
            else
            {
                var pick = CarInReach();
                string key = pad ? "B" : "G", jump = pad ? "A" : "Space";
                string said = null;
                if (pick != null) said = pick.Value.driver != null ? $"Press {key} to ride with {pick.Value.driver.Value.name}" : $"Press {key} to get in the {NameOf(pick.Value)}";
                else if (FacedFollower() != null) said = $"Press {jump} to say goodbye";
                else if (noticing != null) said = $"Press {jump} to ask them along";
                // Hugs, high fives and picnics have their say over (or alongside) that.
                overlay.SetPrompt(TogetherPrompt(said, pick != null));
            }
            string over = PromptOverride?.Invoke() ?? TrainPrompt?.Invoke();
            if (over != null) overlay.SetPrompt(over);
        }

        string NameOf(Pick pick)
        {
            int model = pick.kind == PickKind.Own ? cars[pick.i].car.model : pick.kind == PickKind.Parked ? world.parked[pick.i].model : traffic.cars[pick.i].model;
            if (model >= 0 && model < Catalog.CARS.Length && Catalog.CARS[model] == Catalog.SLEIGH) return "sleigh";
            return Catalog.KindOf(model) switch { VehicleKind.Boat => "boat", VehicleKind.Plane => "plane", _ => "car" };
        }

        int? StreetAt(Vec2 at)
        {
            int best = -1;
            double bestD = double.PositiveInfinity;
            for (int i = 0; i < world.layout.roads.Count; i++)
            {
                var r = world.layout.roads[i];
                double d = Geo.DistToPolyline(at, r.points) - r.width / 2;
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            return best >= 0 && bestD < Layout.PARKING + Layout.SIDEWALK + 0.35 ? world.names.ofRoad[best] : (int?)null;
        }

        /// <summary>A world position in map terms: (x, height, map y), as `focus` is kept.</summary>
        static Vector3 MapOf(Vector3 u) => new Vector3(u.x, u.y, -u.z);

        /// <summary>A point in map terms (x, height, map y) as a world position.</summary>
        static Vector3 WorldOf(double x, double h, double y) => Coords.Map(x, y, h);

        double Aspect => Math.Max(1, viewport.width) / Math.Max(1, viewport.height);

        void PlaceChaseInRoom(Fixed f, double dt)
        {
            var o = Orbit.CameraOffset(f.yaw, f.pitch);
            double d = (f.half / Math.Tan(((CHASE_FOV / 2) * Math.PI) / 180)) * 1.05;
            var at = new Vector3((float)(f.focus.x + o.x * d), (float)(f.focus.y + o.up * d), (float)(f.focus.z + o.y * d));
            float k = (float)(snap ? 1 : Math.Min(1, dt * 4));
            chasePos = Vector3.Lerp(chasePos, WorldOf(at.x, at.y, at.z), k);
            chaseLook = Vector3.Lerp(chaseLook, WorldOf(f.focus.x, f.focus.y, f.focus.z), k);
            var cl = MapOf(chaseLook);
            lookFollow.Update(cl.x, cl.y, cl.z, dt, true);
        }

        void CutWalls(int id, double dt)
        {
            var cam = MapOf(mode == CameraMode.Close ? chasePos : camera.transform.position);
            var r = world.rooms[id];
            var dir = new Vec2(cam.x - (r.x0 + r.x1) / 2, cam.z - (r.y0 + r.y1) / 2);
            double low = 0.12 / r.height;
            var it = world.InteriorOf(id);
            foreach (var side in it.walls.Keys.ToList())
            {
                double want = Interiors.WallFacesCamera(side, dir) ? low : 1;
                double s = it.wallScale[side];
                it.SetWallScale(side, s + (want - s) * (snap ? 1 : Math.Min(1, dt * 8)));
            }
        }

        Fixed RoomView(int id)
        {
            var r = world.rooms[id];
            var fr = Interiors.Frame(r);
            double aspect = Aspect;
            bool quarter = Math.Abs(roomTurn) % 2 == 1;
            double across = quarter ? fr.depth : fr.width;
            double deep = quarter ? fr.width : fr.depth;
            double tall = deep * Math.Sin(ROOM_PITCH) + r.height * Math.Cos(ROOM_PITCH);
            double half = Math.Max(1.6, Math.Max((tall / 2) * ROOM_MARGIN, ((across / 2) * ROOM_MARGIN) / aspect));
            return new Fixed
            {
                yaw = Interiors.RoomCameraYaw(r, roomTurn),
                pitch = ROOM_PITCH,
                zoom = VIEW_HEIGHT / 2 / half,
                half = half,
                focus = new Vector3((float)((r.x0 + r.x1) / 2), 0.2f, (float)((r.y0 + r.y1) / 2)),
            };
        }

        double ViewYaw => mode == CameraMode.Close && room == null ? chaseYawNow : yaw;

        /// <summary>
        /// What the camera keeps in the middle of the view: you, or the vehicle you're at the controls of; Santa's
        /// sleigh, the sleigh and the reindeer nearest it (Santa's at its back, the team out ahead of him).
        /// </summary>
        Vec2 FocusOf(Player p)
        {
            if (driving == null) return new Vec2(p.x, p.y);
            var car = cars[driving.Value].car;
            if (Catalog.CARS[car.model] != Catalog.SLEIGH) return new Vec2(p.x, p.y);
            var f = car.Forward;
            return new Vec2(car.x + f.x * SLEIGH_FOCUS, car.y + f.y * SLEIGH_FOCUS);
        }

        /// <summary>The sleigh's camera looks this far ahead of Santa (tiles): between him and the team.</summary>
        public const double SLEIGH_FOCUS = Catalog.SLEIGH_AHEAD * 0.6;

        void PlaceChase(Player p, double dt)
        {
            if (!double.IsFinite(chaseSwing)) chaseSwing = 0;
            // In or out of a car, the camera stays where it is: a swing at the wheel isn't one to make again on foot.
            if (InCar != chaseInCar) chaseSwing = 0;
            chaseInCar = InCar;
            if (InCar || snap)
            {
                // At the wheel the camera keeps behind the car (turned aside by however far you've swung it).
                double want = Orbit.ChaseYaw(p.heading) + chaseSwing;
                chaseYawNow += Orbit.ShortestTurn(chaseYawNow, want) * (snap ? 1 : Orbit.EaseBy(3.5, dt));
                if (!InCar) chaseSwing = 0;
            }
            else
            {
                // On foot the camera's yours to turn (Q / E, the right stick). Running, it keeps behind you, so the
                // side arrows turn you; walking, it comes round only as you walk away from it (Orbit.FootFollow).
                double swing = chaseSwing * Orbit.EaseBy(FOOT_SWING, dt);
                chaseYawNow += swing;
                chaseSwing -= swing;
                double off = Orbit.ShortestTurn(chaseYawNow, Orbit.ChaseYaw(p.heading));
                chaseYawNow += off * Orbit.EaseBy(Orbit.FootFollow(off, p.speed, p.IsAuto), dt);
            }
            // A plane's camera stands back by as much again as it's long, so all of it is in view.
            var flown = driving != null ? cars[driving.Value].car : null;
            double wanted = chaseDistance * (InCar ? DRIVING_CHASE : 1) + (flown != null && flown.kind == VehicleKind.Plane ? flown.halfLength : 0);
            shownChaseDistance += (wanted - shownChaseDistance) * (snap ? 1 : Orbit.EaseBy(8, dt));
            var o = Orbit.CameraOffset(chaseYawNow, pitch);
            double dist = shownChaseDistance;
            var at = FocusOf(p);
            // Up with a plane in flight; up on whatever a mission has you stood on (a roof, a chimney, a sleigh's seat).
            double look = CHASE_LOOK_HEIGHT + (InCar ? p.lift : p.floor);
            // Walls between you and the camera pull it in (and so down). In a car past its everyday top speed
            // the buildings flash by too fast for that to be anything but a lurch, so it stays out where it is
            // (the car shows through them); otherwise a car's camera comes in quickly and drifts back out,
            // rather than snapping in and out at every box it passes. On foot it's as close as the wall says.
            var drivenCar = driving != null ? cars[driving.Value].car : null;
            bool flatOut = drivenCar != null && drivenCar.kind == VehicleKind.Car && Math.Abs(drivenCar.speed) > Vehicle.TOP_SPEED * 1.02;
            if (!flatOut)
                foreach (var b in world.boxes)
                {
                    // Up on a building (a mission has you on its roof): it's under you, not between you and the camera.
                    if (!InCar && p.floor > 0 && at.x > b.x0 && at.x < b.x1 && at.y > b.y0 && at.y < b.y1) continue;
                    dist = Math.Min(dist, Math.Max(0.5, Orbit.RayBoxDistance(at, look, o, b) - 0.2));
                }
            if (snap || !InCar || chaseReach > shownChaseDistance) chaseReach = dist;
            else chaseReach += (dist - chaseReach) * Orbit.EaseBy(dist < chaseReach ? 10 : 2.5, dt);
            dist = Math.Min(chaseReach, shownChaseDistance);
            double flat = Numbers.Hypot(o.x, o.y);
            var ahead = new Vec2(-o.x / flat, -o.y / flat);
            lookFollow.Update(at.x + ahead.x * CHASE_LOOK_AHEAD, look, at.y + ahead.y * CHASE_LOOK_AHEAD, dt, snap);
            chaseLook = WorldOf(lookFollow.ax, lookFollow.ay, lookFollow.az);
            chasePos = WorldOf(at.x + o.x * dist, look + o.up * dist, at.y + o.y * dist);
        }

        /// <summary>A mission has the camera (CameraOverride), for now.</summary>
        bool Overridden => overridden != null;
        (Vector3 at, Vector3 look)? overridden;
        /// <summary>Where a mission last had the camera, and how long ago it let go (seconds); the close camera eases back over this long.</summary>
        (Vector3 at, Vector3 look)? lastOverride;
        double sinceOverride;
        const double OVERRIDE_EASE = 0.8;

        /// <summary>The arrow at the edge of the screen, towards where a mission wants you to go, while it's out of sight.</summary>
        void PlacePointer()
        {
            var target = room == null && !overlay.MapOpen ? PointerTarget?.Invoke() : null;
            if (target == null)
            {
                overlay.SetPointer(null, 0);
                return;
            }
            var t = target.Value;
            var w = world.root.transform.TransformPoint(Coords.Map(t.x, t.y, t.z));
            var v = camera.WorldToViewportPoint(w);
            double dx = v.x - 0.5, dy = v.y - 0.5;
            if (v.z < 0)
            {
                // Behind you: the other way round, and right out at the edge.
                dx = -dx;
                dy = -dy;
                if (Math.Abs(dx) < 1e-3 && Math.Abs(dy) < 1e-3) dy = -0.5;
            }
            else if (v.x > POINTER_INSET && v.x < 1 - POINTER_INSET && v.y > POINTER_INSET && v.y < 1 - POINTER_INSET)
            {
                overlay.SetPointer(null, 0);
                return;
            }
            // Out to the edge of the screen (a little in from it), the way it is.
            double reach = 0.5 - POINTER_INSET;
            double m = Math.Max(Math.Abs(dx), Math.Abs(dy)) / reach;
            if (m < 1e-9) m = 1;
            double ex = 0.5 + dx / m, ey = 0.5 + dy / m;
            // The overlay's down is the screen's; the viewport's up.
            overlay.SetPointer(new Vector2((float)ex, (float)(1 - ey)), Math.Atan2(-dy, dx));
        }

        /// <summary>How far in from the screen's edge the arrow sits (a share of the view).</summary>
        const double POINTER_INSET = 0.06;

        void PlaceCamera()
        {
            camera.pixelRect = viewport;
            if (mode == CameraMode.Close || Overridden)
            {
                var (at, look) = overridden ?? (chasePos, chaseLook);
                if (overridden == null && lastOverride != null)
                {
                    float k = (float)Math.Min(1, sinceOverride / OVERRIDE_EASE);
                    k = k * k * (3 - 2 * k);
                    at = Vector3.Lerp(lastOverride.Value.at, at, k);
                    look = Vector3.Lerp(lastOverride.Value.look, look, k);
                }
                camera.orthographic = false;
                camera.fieldOfView = (float)CHASE_FOV;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = (float)(FOG_FAR + 40);
                camera.transform.position = at;
                camera.transform.rotation = Quaternion.LookRotation(look - at, Vector3.up);
                return;
            }
            double half = VIEW_HEIGHT / 2 / shownZoom;
            camera.orthographic = true;
            camera.orthographicSize = (float)half;
            camera.nearClipPlane = 0.1f;
            // Zoomed far out and low (behind the sign-in card), the bottom of the view
            // reaches the ground half / tan(pitch) nearer than the middle and the top as
            // much further: stand back and see far enough for both.
            double reach = half / Math.Tan(Math.Max(0.1, pitch));
            double distance = Attract ? Math.Max(CAMERA_DISTANCE, reach + 20) : CAMERA_DISTANCE;
            camera.farClipPlane = (float)(Attract ? Math.Max(CAMERA_DISTANCE * 3, distance + reach + 60) : CAMERA_DISTANCE * 3);
            var o = Orbit.CameraOffset(yaw, pitch);
            var pos = WorldOf(focus.x + o.x * distance, focus.y + o.up * distance, focus.z + o.y * distance);
            var f = WorldOf(focus.x, focus.y, focus.z);
            camera.transform.position = pos;
            camera.transform.rotation = Quaternion.LookRotation(f - pos, Vector3.up);
        }

        /// <summary>What the camera sees, as a quad on the ground (map tiles); rays above the horizon stop at the fog.</summary>
        Vec2[] ViewQuad()
        {
            var o = new Vec2[4];
            var corners = new[] { (0f, 1f), (1f, 1f), (1f, 0f), (0f, 0f) };
            for (int i = 0; i < 4; i++)
            {
                var ray = camera.ViewportPointToRay(new Vector3(corners[i].Item1, corners[i].Item2, 0));
                var near = ray.origin;
                var dir = ray.direction;
                double t = dir.y < -1e-4 ? -near.y / dir.y : double.PositiveInfinity;
                if (mode == CameraMode.Close || Overridden)
                {
                    double flat = Numbers.Hypot(dir.x, dir.z);
                    if (flat == 0) flat = 1;
                    t = Math.Min(t, FOG_FAR / flat);
                }
                o[i] = new Vec2(near.x + dir.x * t, -(near.z + dir.z * t));
            }
            return o;
        }

        void ClearRoute()
        {
            if (route == null) return;
            UnityEngine.Object.Destroy(route);
            route = null;
        }

        static Material routeMaterial;

        /// <summary>Where auto-walk or auto-drive is headed: an orange line along the way, and a flag at the end.</summary>
        void DrawRoute()
        {
            ClearRoute();
            var pts = Route;
            var goal = Goal;
            if (pts.Count < 2 || goal == null) return;
            routeMaterial ??= Materials.Unlit(Coords.Hex(0xff6a00));
            route = new GameObject("route");
            route.transform.SetParent(world.root.transform, false);
            // The line lies flat: it faces its transform's z, turned to point up.
            var lineGo = new GameObject("line");
            lineGo.transform.SetParent(route.transform, false);
            lineGo.transform.rotation = Quaternion.Euler(90, 0, 0);
            var line = lineGo.AddComponent<LineRenderer>();
            line.sharedMaterial = routeMaterial;
            line.useWorldSpace = true;
            line.alignment = LineAlignment.TransformZ;
            line.widthMultiplier = 0.12f;
            line.numCornerVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.positionCount = pts.Count;
            for (int k = 0; k < pts.Count; k++) line.SetPosition(k, Coords.Map(pts[k].x, pts[k].y, 0.034));
            var g = goal.Value;
            var at = Coords.Map(g.x, g.y);
            Marker(PrimitiveType.Cylinder, at + new Vector3(0, 0.02f, 0), new Vector3(0.36f, 0.01f, 0.36f), routeMaterial);
            Marker(PrimitiveType.Cylinder, at + new Vector3(0, 0.45f, 0), new Vector3(0.03f, 0.45f, 0.03f), Materials.Unlit(Coords.Hex(0xfff8e8)));
            Marker(PrimitiveType.Cube, at + new Vector3(0.17f, 0.8f, 0), new Vector3(0.33f, 0.2f, 0.01f), routeMaterial);
        }

        void Marker(PrimitiveType type, Vector3 at, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(type);
            UnityEngine.Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(route.transform, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static double Noise(double t)
        {
            double i = Math.Floor(t);
            double f = t - i;
            double H(double n)
            {
                double s = Math.Sin(n * 127.1) * 43758.5453;
                return s - Math.Floor(s);
            }
            double u = f * f * (3 - 2 * f);
            return H(i) * (1 - u) + H(i + 1) * u;
        }

        /// <summary>In the county, the other spaces built round you (the town ahead, the road behind): their lamps are lit too.</summary>
        public Func<IEnumerable<TownWorld>> Neighbours;
        /// <summary>How each space round you was last lit, and how many lamps it had then (it builds them a part at a time).</summary>
        readonly Dictionary<TownWorld, (double level, int lamps)> neighbourLit = new Dictionary<TownWorld, (double, int)>();

        /// <summary>
        /// The spaces round you, lit as the one you're in is (steadily: no flicker that far off), so a town's
        /// lamps are already on as you drive up to it at night, not switched on as you cross into it.
        /// </summary>
        void LightNeighbours()
        {
            if (Neighbours == null) return;
            foreach (var w in Neighbours())
            {
                if (w == null || w == world) continue;
                double level = Math.Round(dusk * 0.95, 2);
                if (neighbourLit.TryGetValue(w, out var was) && was.level == level && was.lamps == w.lamps.Count) continue;
                neighbourLit[w] = (level, w.lamps.Count);
                foreach (var lamp in w.lamps)
                {
                    Materials.SetGlow(lamp.bulb, Sky.Warm, (float)level * 3);
                    Materials.SetTint(lamp.pool, Sky.Warm * ((float)level * 0.55f));
                }
            }
            // The one you're in lights its own (with flicker); a space let go is forgotten.
            if (neighbourLit.Count > 8)
            {
                var keep = new HashSet<TownWorld>(Neighbours());
                foreach (var w in neighbourLit.Keys.ToList()) if (!keep.Contains(w)) neighbourLit.Remove(w);
            }
            neighbourLit.Remove(world);
        }

        /// <summary>The street lamps' flicker, then the sky's light for this time of day.</summary>
        void AnimateDayNight(Vector3? roomLight)
        {
            double t = time;
            if (lampLevels.Length != world.lamps.Count) lampLevels = new double[world.lamps.Count];
            for (int i = 0; i < world.lamps.Count; i++)
            {
                var lamp = world.lamps[i];
                double flicker = lamp.faulty
                    ? Noise(t * 9 + lamp.phase) > 0.35 ? 0.15 + 0.2 * Noise(t * 30 + lamp.phase) : 1
                    : 0.9 + 0.1 * Math.Sin(t * 11 + lamp.phase) * Math.Sin(t * 3.7 + lamp.phase * 2);
                lampLevels[i] = dusk * flicker;
            }
            LightNeighbours();
            // The town's flags, in a breeze that freshens as the sky clouds over.
            Flags.Wave(world.flags, t, 0.35 + 0.6 * (weather?.Overcast ?? 0));
            sky.Overcast = weather?.Overcast ?? 0;
            Sky.Aloft = SeeFarAloft;
            sky.Update(dusk, Dark, mode == CameraMode.Close || Overridden, FOG_NEAR, FOG_FAR, WorldOf(focus.x, 0, focus.z), world.lamps, lampLevels, roomLight);
            // Televisions: a cold blue flicker in a few windows, each group to its own programme.
            for (int g = 0; g < world.screens.Count; g++)
            {
                var r = world.screens[g];
                r.enabled = dusk > 0.3;
                if (!r.enabled) continue;
                double cut = Noise(t * 1.3 + g * 17) > 0.7 ? 0.45 : 1; // a scene change
                double level = (0.55 + 0.45 * Noise(t * 7 + g * 5.3)) * cut;
                var blue = Color.Lerp(Coords.Hex(0x5b8cff), Coords.Hex(0xb4d0ff), (float)Noise(t * 2.1 + g * 3.1));
                Materials.SetGlow(r, blue, (float)(dusk * level * 1.4));
            }
        }
    }
}

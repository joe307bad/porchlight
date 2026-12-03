// What the 3D view shows over the town: the minimap in the bottom-left corner
// (the town the same way up as the blueprint, the camera's view outlined, the
// player, auto-walk's route and flag, other players in blue; click to jump
// there), the street panel top right (a mission's objective, the street you're
// on and, while auto-walking or being shown the way, the turn-by-turn
// directions), a one-line prompt bottom centre,
// and a notice about the connection top centre. Beside the minimap, two boxes:
// your character and your car. Clicking either opens a grid of every
// character or car to pick from (a car picked is brought round). Start (or M)
// opens the big map over the view: the whole town, a reticle the stick moves
// and A drops a waypoint at (or click anywhere), and the way there dotted in blue.

using System;
using System.Collections.Generic;
using System.Linq;
using Porchlight.App;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Model;
using Porchlight.Rendering;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Porchlight.UI
{
    public sealed class ExploreOverlay : IExploreOverlay
    {
        const float SIZE = 264;
        const int MAX_STEPS = 8;

        public readonly VisualElement root;
        readonly VisualElement minimap;
        readonly VisualElement minimapOverlay;
        readonly VisualElement hud;
        readonly VisualElement hudObjective;
        readonly Label hudMission, hudObjectiveText;
        readonly VisualElement hudNameRow;
        readonly Label hudName;
        readonly VisualElement hudSteps;
        readonly Label prompt;
        readonly Label notice;
        readonly VisualElement garage, personBox, carBox, rideBox;
        readonly VisualElement compass;
        /// <summary>The arrow at the edge of the view towards where a mission wants you (SetPointer): where, which way, and whether it's shown.</summary>
        readonly VisualElement pointer;
        Vector2 pointerAt;
        double pointerAngle;
        bool pointerShown;
        /// <summary>The compass's N, E, S and W, clockwise from north.</summary>
        readonly Label[] compassWays = new Label[4];
        /// <summary>Which way the camera looks, as the compass last showed it (radians clockwise from north).</summary>
        double compassBearing = double.NaN;
        VisualElement chooser;
        /// <summary>The character box or the car box was clicked.</summary>
        public Action OnPersonBox, OnCarBox, OnRideBox;
        Texture2D baseTexture;
        TownModel model;
        List<Vec2> others = new List<Vec2>();
        /// <summary>The town's parks (Explore/Parks.cs): coloured on the maps' picture, a tree marking each on the big map.</summary>
        List<Park> parks = new List<Park>();
        Vec2? player;
        Vec2[] view = new Vec2[0];
        Vec2? goal;
        List<Vec2> route = new List<Vec2>();
        string shownHud = null;
        Action<Vec2> onPick;
        /// <summary>Device pixels per CSS pixel: the minimap's lines and marks are sized in device pixels.</summary>
        public float Dpr = 1;

        public Action<Vec2> OnMinimapPick
        {
            set => onPick = value;
        }

        VisualElement bigMap, bigMapPicture, bigMapMarks;
        Label bigMapHint;
        /// <summary>The big map's tabs (only with a county round the town), and its County tab.</summary>
        VisualElement bigMapTabs;
        UnityEngine.UIElements.Button townTab, countyTab;
        readonly CountyMapView county = new CountyMapView();
        bool countyShown;
        /// <summary>Under the county map: the town picked, and what you can do about it.</summary>
        VisualElement countyBar;
        Label countyBarText;
        /// <summary>The town picked on the county map: directions there, or there now (fast travel).</summary>
        public Action<Porchlight.County.Space> OnCountyDirections, OnCountyTravel;
        /// <summary>What to say about a town picked on the county map (how far by road, or that you're in it).</summary>
        public Func<Porchlight.County.Space, string> DescribeTown;

        /// <summary>The bar under the county map: shown with a town picked.</summary>
        void ShowPick()
        {
            if (countyBar == null) return;
            var s = county.Picked;
            bool on = CountyShown && s != null;
            countyBar.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (on) countyBarText.text = DescribeTown?.Invoke(s) ?? s.name;
        }

        public void StepCountyPick(Vec2 dir)
        {
            if (CountyShown) county.Step(dir);
        }

        public void CountyDirections()
        {
            if (CountyShown && county.Picked != null) OnCountyDirections?.Invoke(county.Picked);
        }

        public void CountyTravel()
        {
            if (CountyShown && county.Picked != null) OnCountyTravel?.Invoke(county.Picked);
        }

        /// <summary>
        /// The county round the town (null: none, and no County tab): its towns and highways, the hills
        /// between, where you are (world tiles) and on a trip the way there (world tiles).
        /// </summary>
        public void SetCounty(Porchlight.County.CountyMap map, Porchlight.County.CountyTerrain terrain, Func<Vec2?> you, Func<List<Vec2>> way, string homeKey)
        {
            county.You = you;
            county.Way = way;
            county.HomeKey = homeKey;
            county.Set(map, terrain);
            if (map == null) countyShown = false;
            if (bigMap != null) ShowTab();
        }

        public bool CountyShown => countyShown && county.HasCounty;

        public void SwitchMapTab(int by)
        {
            if (!county.HasCounty) return;
            countyShown = !countyShown;
            ShowTab();
        }

        /// <summary>The tab chosen on screen, its tab lit, and what the keys and buttons do there.</summary>
        void ShowTab()
        {
            bool c = CountyShown;
            bigMapTabs.style.display = county.HasCounty ? DisplayStyle.Flex : DisplayStyle.None;
            townTab.EnableInClassList("chosen", !c);
            countyTab.EnableInClassList("chosen", c);
            bigMapPicture.style.display = c ? DisplayStyle.None : DisplayStyle.Flex;
            county.Show(c && MapOpen);
            bool pad = Gamepad.current != null;
            string tabs = county.HasCounty ? pad ? " · LB/RB the town or the county" : " · Tab: the town or the county" : "";
            ShowPick();
            bigMapHint.text = c
                ? (pad ? "Left stick picks a town · A for directions there · Y to go there now · B or Start closes" : "Click a town for directions there, or to go there now · M or Esc closes") + tabs
                : (pad
                    ? $"Left stick moves the cross · A sets a waypoint · Y clears it · X {(SignedIn ? "opens the Journal" : "back to the town map")} · B or Start closes"
                    : "Click to set a waypoint · M or Esc closes") + tabs;
            FitBigMap();
        }
        Vec2 reticle;
        Vec2? waypoint;
        Action<Vec2> onWaypoint;

        public Action<Vec2> OnWaypointPick
        {
            set => onWaypoint = value;
        }

        public bool MapOpen => bigMap != null && bigMap.style.display == DisplayStyle.Flex;

        public Vec2 Reticle => reticle;

        /// <summary>Your front door and your house's outline, marked on the maps (null: not in this town).</summary>
        public void SetHome(Vec2? at, IList<Vec2> house = null)
        {
            home = at;
            homeHouse = house;
            minimapOverlay.MarkDirtyRepaint();
            bigMapMarks?.MarkDirtyRepaint();
        }

        Vec2? home;
        IList<Vec2> homeHouse;
        List<IList<Vec2>> neighbours = new List<IList<Vec2>>();

        /// <summary>The houses other people live in (and your other characters' houses), drawn on the maps in their own colour.</summary>
        public void SetNeighbours(List<IList<Vec2>> houses)
        {
            neighbours = houses ?? new List<IList<Vec2>>();
            minimapOverlay.MarkDirtyRepaint();
            bigMapMarks?.MarkDirtyRepaint();
        }

        /// <summary>The big map has just been brought up (the app asks the server who lives where again).</summary>
        public Action OnMapOpened;

        /// <summary>Everyone else's houses: lived in, so not yours, in a colour of their own.</summary>
        void NeighbourHouses(Painter2D painter, Func<Vec2, Vector2> to)
        {
            foreach (var house in neighbours)
            {
                if (house == null || house.Count < 3) continue;
                painter.BeginPath();
                painter.MoveTo(to(house[0]));
                for (int i = 1; i < house.Count; i++) painter.LineTo(to(house[i]));
                painter.ClosePath();
                painter.fillColor = Coords.Hex(0x7fb2e5);
                painter.Fill();
                painter.lineWidth = 1;
                painter.strokeColor = Coords.Hex(0x2e241d);
                painter.Stroke();
            }
        }

        /// <summary>Your house, in a colour no other building is.</summary>
        void HomeHouse(Painter2D painter, Func<Vec2, Vector2> to)
        {
            if (homeHouse == null || homeHouse.Count < 3) return;
            painter.BeginPath();
            painter.MoveTo(to(homeHouse[0]));
            for (int i = 1; i < homeHouse.Count; i++) painter.LineTo(to(homeHouse[i]));
            painter.ClosePath();
            painter.fillColor = Coords.Hex(0xffc83d);
            painter.Fill();
            painter.lineWidth = 1;
            painter.strokeColor = Coords.Hex(0x2e241d);
            painter.Stroke();
        }
        /// <summary>The Journal is X on the big map, rather than the town map (which a signed-in player doesn't go back to).</summary>
        public bool SignedIn;

        static void HomeMark(Painter2D painter, Vector2 at, float r)
        {
            painter.BeginPath();
            painter.MoveTo(at + new Vector2(0, -r * 1.3f));
            painter.LineTo(at + new Vector2(r * 1.1f, -r * 0.1f));
            painter.LineTo(at + new Vector2(r * 0.75f, -r * 0.1f));
            painter.LineTo(at + new Vector2(r * 0.75f, r));
            painter.LineTo(at + new Vector2(-r * 0.75f, r));
            painter.LineTo(at + new Vector2(-r * 0.75f, -r * 0.1f));
            painter.LineTo(at + new Vector2(-r * 1.1f, -r * 0.1f));
            painter.ClosePath();
            painter.fillColor = Coords.Hex(0xffc83d);
            painter.Fill();
            painter.lineWidth = 1.5f;
            painter.strokeColor = Coords.Hex(0x2e241d);
            painter.Stroke();
        }

        public void SetWaypoint(Vec2? at)
        {
            waypoint = at;
            minimapOverlay.MarkDirtyRepaint();
            bigMapMarks?.MarkDirtyRepaint();
        }

        public void OpenMap()
        {
            if (model == null) return;
            CloseChooser();
            if (bigMap == null) BuildBigMap();
            reticle = waypoint ?? player ?? new Vec2(model.width / 2.0, model.height / 2.0);
            bigMapPicture.style.backgroundImage = new StyleBackground(baseTexture);
            bigMap.style.display = DisplayStyle.Flex;
            ShowTab();
            OnMapOpened?.Invoke();
        }

        public void CloseMap()
        {
            if (bigMap != null) bigMap.style.display = DisplayStyle.None;
            county.Show(false);
        }

        public void MoveReticle(Vec2 by)
        {
            if (model == null) return;
            reticle = new Vec2(Math.Min(model.width, Math.Max(0, reticle.x + by.x)), Math.Min(model.height, Math.Max(0, reticle.y + by.y)));
            bigMapMarks?.MarkDirtyRepaint();
        }

        void BuildBigMap()
        {
            bigMap = new VisualElement();
            bigMap.AddToClassList("overlay");
            bigMap.AddToClassList("bigmap-backdrop");
            bigMap.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.target == bigMap) CloseMap();
                e.StopPropagation();
            });
            var frame = new VisualElement();
            frame.AddToClassList("bigmap");
            bigMapTabs = new VisualElement();
            bigMapTabs.AddToClassList("bigmap-tabs");
            townTab = El.Btn("Town", "This town: set a waypoint", () => { countyShown = false; ShowTab(); }, "btn", "bigmap-tab");
            countyTab = El.Btn("County", "Every town, and the highways out of Porchlight to them", () => { countyShown = true; ShowTab(); }, "btn", "bigmap-tab");
            bigMapTabs.Add(townTab);
            bigMapTabs.Add(countyTab);
            frame.Add(bigMapTabs);
            county.root.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            bigMapPicture = new VisualElement();
            bigMapPicture.AddToClassList("bigmap-picture");
            bigMapMarks = new VisualElement { pickingMode = PickingMode.Ignore };
            bigMapMarks.style.position = Position.Absolute;
            bigMapMarks.style.left = bigMapMarks.style.top = bigMapMarks.style.right = bigMapMarks.style.bottom = 0;
            bigMapMarks.generateVisualContent += DrawBigMap;
            bigMapPicture.Add(bigMapMarks);
            bigMapPicture.RegisterCallback<PointerDownEvent>(e =>
            {
                if (model == null) return;
                var r = bigMapPicture.contentRect;
                reticle = new Vec2(e.localPosition.x / r.width * model.width, e.localPosition.y / r.height * model.height);
                onWaypoint?.Invoke(reticle);
                bigMapMarks.MarkDirtyRepaint();
                e.StopPropagation();
            });
            frame.Add(bigMapPicture);
            county.Show(false);
            frame.Add(county.root);
            countyBar = new VisualElement();
            countyBar.AddToClassList("county-bar");
            countyBarText = new Label();
            countyBarText.AddToClassList("county-bar-text");
            countyBar.Add(countyBarText);
            countyBar.Add(El.Btn("Directions", "The way there, shown as you go", CountyDirections, "btn", "btn-primary"));
            countyBar.Add(El.Btn("Travel now", "Straight there (the town's loaded, and you're in it)", CountyTravel, "btn"));
            countyBar.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            countyBar.style.display = DisplayStyle.None;
            frame.Add(countyBar);
            county.OnPick = _ => ShowPick();
            bigMapHint = new Label();
            bigMapHint.AddToClassList("bigmap-hint");
            frame.Add(bigMapHint);
            bigMap.Add(frame);
            bigMap.style.display = DisplayStyle.None;
            root.Add(bigMap);
            root.RegisterCallback<GeometryChangedEvent>(_ => FitBigMap());
        }

        /// <summary>As big as the view allows, keeping the town's shape.</summary>
        void FitBigMap()
        {
            if (bigMapPicture == null || model == null) return;
            float w = root.layout.width, h = root.layout.height;
            if (float.IsNaN(w) || float.IsNaN(h)) return;
            float k = Math.Max(1, Math.Min((w - 64) / model.width, (h - 160) / model.height));
            bigMapPicture.style.width = model.width * k;
            bigMapPicture.style.height = model.height * k;
            county.Fit(w - 64, h - 160);
        }

        void DrawBigMap(MeshGenerationContext ctx)
        {
            if (model == null) return;
            var rect = bigMapMarks.contentRect;
            float k = rect.width / model.width;
            Vector2 P(Vec2 q) => new Vector2((float)q.x * k, (float)q.y * k);
            var painter = ctx.painter2D;
            ParkTrees(painter, P, k);
            // The way there, in blue dots.
            if (route != null && route.Count > 1)
            {
                painter.fillColor = Coords.Hex(0x3b9be0);
                foreach (var q in Geo.SamplePolyline(route, Math.Max(0.4, 7 / k)))
                {
                    painter.BeginPath();
                    painter.Arc(P(q), 2.2f, 0, 360);
                    painter.Fill();
                }
            }
            NeighbourHouses(painter, P);
            HomeHouse(painter, P);
            if (home != null) HomeMark(painter, P(home.Value), 8);
            if (waypoint != null) Waypoint(painter, P(waypoint.Value), 1);
            foreach (var o in others) Dot(painter, P(o), 5, Coords.Hex(0x3b82c4));
            if (player != null) Dot(painter, P(player.Value), 6, Coords.Hex(0xc2412d));
            // The reticle: a ring with a cross through it.
            var c = P(reticle);
            painter.strokeColor = new Color(1, 1, 1, 0.95f);
            painter.lineWidth = 2;
            painter.BeginPath();
            painter.Arc(c, 10, 0, 360);
            painter.Stroke();
            painter.BeginPath();
            painter.MoveTo(c + new Vector2(-16, 0));
            painter.LineTo(c + new Vector2(-5, 0));
            painter.MoveTo(c + new Vector2(5, 0));
            painter.LineTo(c + new Vector2(16, 0));
            painter.MoveTo(c + new Vector2(0, -16));
            painter.LineTo(c + new Vector2(0, -5));
            painter.MoveTo(c + new Vector2(0, 5));
            painter.LineTo(c + new Vector2(0, 16));
            painter.Stroke();
        }

        /// <summary>
        /// A little tree in the middle of each park big enough on the map to hold one (`k`: pixels a tile), so a park
        /// reads as one and not just as more grass.
        /// </summary>
        void ParkTrees(Painter2D painter, Func<Vec2, Vector2> P, float k)
        {
            const float CROWN = 5, ROOM = 16;
            foreach (var park in parks)
            {
                // Room for it: the park's about ROOM pixels across, or more.
                if (Math.Sqrt(park.tiles.Count) * k < ROOM) continue;
                var at = P(park.middle);
                painter.strokeColor = BlueprintStyle.ParkTrunk;
                painter.lineWidth = 2;
                painter.BeginPath();
                painter.MoveTo(at + new Vector2(0, 1));
                painter.LineTo(at + new Vector2(0, CROWN + 3));
                painter.Stroke();
                painter.BeginPath();
                painter.Arc(at + new Vector2(0, -1), CROWN, 0, 360);
                painter.fillColor = BlueprintStyle.ParkTree;
                painter.Fill();
                painter.lineWidth = 1.5f;
                painter.strokeColor = BlueprintStyle.ParkTreeEdge;
                painter.Stroke();
            }
        }

        static void Dot(Painter2D painter, Vector2 at, float r, Color fill)
        {
            painter.BeginPath();
            painter.Arc(at, r, 0, 360);
            painter.fillColor = fill;
            painter.Fill();
            painter.lineWidth = 2;
            painter.strokeColor = Coords.Hex(0xfff8e8);
            painter.Stroke();
        }

        /// <summary>A waypoint: a blue pin standing on its spot, `s` times its size on the big map.</summary>
        static void Waypoint(Painter2D painter, Vector2 at, float s)
        {
            var top = at + new Vector2(0, -16 * s);
            painter.strokeColor = Coords.Hex(0xfff8e8);
            painter.lineWidth = 2 * s;
            painter.BeginPath();
            painter.MoveTo(at);
            painter.LineTo(top);
            painter.Stroke();
            painter.BeginPath();
            painter.Arc(top, 5 * s, 0, 360);
            painter.fillColor = Coords.Hex(0x3b9be0);
            painter.Fill();
            painter.Stroke();
        }

        public ExploreOverlay(VisualElement host)
        {
            root = host;
            minimap = new VisualElement();
            minimap.AddToClassList("minimap");
            minimap.tooltip = "Click to jump there";
            minimapOverlay = new VisualElement();
            minimapOverlay.style.position = Position.Absolute;
            minimapOverlay.style.left = minimapOverlay.style.top = minimapOverlay.style.right = minimapOverlay.style.bottom = 0;
            minimapOverlay.pickingMode = PickingMode.Ignore;
            minimapOverlay.generateVisualContent += DrawMinimapOverlay;
            minimap.Add(minimapOverlay);
            minimap.RegisterCallback<PointerDownEvent>(e =>
            {
                if (model == null) return;
                var r = minimap.contentRect;
                var local = e.localPosition;
                onPick?.Invoke(new Vec2(local.x / r.width * model.width, local.y / r.height * model.height));
                e.StopPropagation();
            });
            host.Add(minimap);

            pointer = new VisualElement();
            pointer.style.position = Position.Absolute;
            pointer.style.left = pointer.style.top = pointer.style.right = pointer.style.bottom = 0;
            pointer.pickingMode = PickingMode.Ignore;
            pointer.generateVisualContent += DrawPointer;
            host.Add(pointer);

            garage = new VisualElement();
            garage.AddToClassList("garage");
            // The compass, above the character: north turning as the camera does.
            compass = new VisualElement();
            compass.AddToClassList("compass");
            compass.pickingMode = PickingMode.Ignore;
            compass.tooltip = "North";
            compass.generateVisualContent += DrawCompass;
            for (int k = 0; k < 4; k++)
            {
                var way = compassWays[k] = new Label("NESW".Substring(k, 1));
                way.AddToClassList("compass-way");
                if (k == 0) way.AddToClassList("compass-n");
                way.AddToClassList("bold");
                way.pickingMode = PickingMode.Ignore;
                compass.Add(way);
            }
            compass.RegisterCallback<GeometryChangedEvent>(_ => PlaceCompassWays());
            garage.Add(compass);
            personBox = Box("You", "Your character: click to choose someone else", () => OnPersonBox?.Invoke());
            carBox = Box("Car", "Your car: click to choose one, and have it brought right beside you", () => OnCarBox?.Invoke());
            // Your skateboard or bike: once they're unlocked (ShowRideBox).
            rideBox = Box("Ride", "Your skateboard or bike: click to choose one (R, or the right stick held in, gets you on and off)", () => OnRideBox?.Invoke());
            rideBox.style.display = DisplayStyle.None;
            garage.Add(personBox);
            garage.Add(carBox);
            garage.Add(rideBox);
            host.Add(garage);

            hud = new VisualElement();
            hud.AddToClassList("street-hud");
            hud.pickingMode = PickingMode.Ignore;
            hudObjective = new VisualElement();
            hudObjective.AddToClassList("hud-objective");
            hudMission = new Label();
            hudMission.AddToClassList("hud-objective-mission");
            hudMission.AddToClassList("bold");
            hudObjectiveText = new Label();
            hudObjectiveText.AddToClassList("hud-objective-text");
            hudObjectiveText.AddToClassList("semibold");
            hudObjective.Add(hudMission);
            hudObjective.Add(hudObjectiveText);
            hudObjective.style.display = DisplayStyle.None;
            hud.Add(hudObjective);
            var nameRow = new VisualElement();
            hudNameRow = nameRow;
            nameRow.AddToClassList("street-hud-name");
            var sign = new VisualElement();
            sign.AddToClassList("street-hud-sign");
            nameRow.Add(sign);
            hudName = new Label();
            hudName.AddToClassList("bold");
            nameRow.Add(hudName);
            hud.Add(nameRow);
            hudSteps = new VisualElement();
            hudSteps.AddToClassList("street-hud-steps");
            hud.Add(hudSteps);
            hud.style.display = DisplayStyle.None;
            host.Add(hud);

            prompt = new Label();
            prompt.AddToClassList("hud-prompt");
            prompt.AddToClassList("semibold");
            prompt.pickingMode = PickingMode.Ignore;
            prompt.style.display = DisplayStyle.None;
            host.Add(prompt);
            notice = new Label();
            notice.AddToClassList("net-notice");
            notice.pickingMode = PickingMode.Ignore;
            notice.style.display = DisplayStyle.None;
            host.Add(notice);
            // Waiting at the edge of a town still being built: what for, and a bar that fills.
            loading = new VisualElement();
            loading.AddToClassList("county-loading");
            loading.pickingMode = PickingMode.Ignore;
            loadingText = new Label();
            loadingText.AddToClassList("county-loading-text");
            loading.Add(loadingText);
            var track = new VisualElement();
            track.AddToClassList("county-loading-track");
            loadingFill = new VisualElement();
            loadingFill.AddToClassList("county-loading-fill");
            track.Add(loadingFill);
            loading.Add(track);
            loading.style.display = DisplayStyle.None;
            host.Add(loading);
            loading.RegisterCallback<GeometryChangedEvent>(_ => Center());
            host.RegisterCallback<GeometryChangedEvent>(_ => Center());
            prompt.RegisterCallback<GeometryChangedEvent>(_ => Center());
            notice.RegisterCallback<GeometryChangedEvent>(_ => Center());
        }

        public void SetPointer(Vector2? at, double angle)
        {
            if (at == null)
            {
                if (!pointerShown) return;
                pointerShown = false;
                pointer.MarkDirtyRepaint();
                return;
            }
            pointerShown = true;
            // Over everything else in the view: the map, the directions, the story's lines and the hints.
            var over = pointer.parent;
            if (over != null && over.IndexOf(pointer) != over.childCount - 1) pointer.BringToFront();
            pointerAt = at.Value;
            pointerAngle = angle;
            // Redrawn every frame: it moves as you turn, and pulses.
            pointer.MarkDirtyRepaint();
        }

        /// <summary>A gold arrowhead at the edge of the view, outlined dark so it shows against snow and sky, pulsing gently.</summary>
        void DrawPointer(MeshGenerationContext ctx)
        {
            if (!pointerShown) return;
            var r = pointer.contentRect;
            if (r.width <= 0 || r.height <= 0) return;
            var c = new Vector2(r.x + pointerAt.x * r.width, r.y + pointerAt.y * r.height);
            // Screen y is down: the angle's anticlockwise as seen, so its y flips.
            var d = new Vector2((float)Math.Cos(pointerAngle), (float)-Math.Sin(pointerAngle));
            var side = new Vector2(-d.y, d.x);
            float pulse = 1 + 0.12f * Mathf.Sin(Time.realtimeSinceStartup * 5);
            float len = 26 * pulse, half = 15 * pulse, notch = 8 * pulse;
            // Pulled in so all of it is on the screen.
            c -= d * (len * 0.5f);
            var tip = c + d * len;
            var left = c + side * half;
            var right = c - side * half;
            var back = c + d * notch;
            var painter = ctx.painter2D;
            painter.lineJoin = LineJoin.Round;
            painter.BeginPath();
            painter.MoveTo(tip);
            painter.LineTo(left);
            painter.LineTo(back);
            painter.LineTo(right);
            painter.ClosePath();
            painter.fillColor = Coords.Hex(0xffc93a);
            painter.Fill();
            painter.lineWidth = 2.5f;
            painter.strokeColor = Coords.Hex(0x3a2a10);
            painter.Stroke();
        }

        /// <summary>The compass turned to the camera: up on it is the way the camera looks.</summary>
        public void SetCompass(double bearing)
        {
            if (!double.IsNaN(compassBearing) && Math.Abs(Orbit.ShortestTurn(compassBearing, bearing)) < 0.004) return;
            compassBearing = bearing;
            compass.MarkDirtyRepaint();
            PlaceCompassWays();
        }

        /// <summary>North's way on the compass's face (clockwise from up), and the unit step that way (y down).</summary>
        Vector2 CompassNorth() => new Vector2((float)Math.Sin(-compassBearing), (float)-Math.Cos(-compassBearing));

        /// <summary>N, E, S and W around the compass's face, a quarter turn apart clockwise from north.</summary>
        void PlaceCompassWays()
        {
            var r = compass.contentRect;
            if (double.IsNaN(compassBearing) || r.width <= 0) return;
            var c = r.center;
            float reach = Math.Min(r.width, r.height) / 2 - 10;
            for (int k = 0; k < 4; k++)
            {
                double a = -compassBearing + k * Math.PI / 2;
                var at = c + new Vector2((float)Math.Sin(a), (float)-Math.Cos(a)) * reach;
                compassWays[k].style.left = at.x - 6;
                compassWays[k].style.top = at.y - 8;
            }
        }

        void DrawCompass(MeshGenerationContext ctx)
        {
            if (double.IsNaN(compassBearing)) return;
            var r = compass.contentRect;
            var c = r.center;
            float rad = Math.Min(r.width, r.height) / 2;
            var painter = ctx.painter2D;
            var n = CompassNorth();
            var side = new Vector2(-n.y, n.x);
            // A tick for each of the four ways between the main ones (N, E, S and W stand at those).
            painter.strokeColor = Coords.Hex(0x767676);
            painter.lineWidth = 1.5f;
            for (int k = 0; k < 8; k++)
            {
                double a = -compassBearing + k * Math.PI / 4;
                var d = new Vector2((float)Math.Sin(a), (float)-Math.Cos(a));
                if (k % 2 == 0) continue; // N, E, S or W stands there
                float inner = rad - (k % 2 == 0 ? 7 : 4);
                painter.BeginPath();
                painter.MoveTo(c + d * inner);
                painter.LineTo(c + d * (rad - 1.5f));
                painter.Stroke();
            }
            // The needle: north's half red, south's pale.
            float len = rad - 20, half = 4.5f;
            painter.fillColor = Coords.Hex(0xc2412d);
            painter.BeginPath();
            painter.MoveTo(c + n * len);
            painter.LineTo(c + side * half);
            painter.LineTo(c - side * half);
            painter.ClosePath();
            painter.Fill();
            painter.fillColor = Coords.Hex(0xe8e0cc);
            painter.BeginPath();
            painter.MoveTo(c - n * len);
            painter.LineTo(c - side * half);
            painter.LineTo(c + side * half);
            painter.ClosePath();
            painter.Fill();
            painter.fillColor = Coords.Hex(0x2b2a27);
            painter.BeginPath();
            painter.Arc(c, 2f, 0, 360);
            painter.Fill();
        }

        static VisualElement Box(string label, string tooltip, Action click)
        {
            var box = new VisualElement();
            box.AddToClassList("garage-box");
            box.tooltip = tooltip;
            var name = new Label(label);
            name.AddToClassList("garage-label");
            name.pickingMode = PickingMode.Ignore;
            box.Add(name);
            box.RegisterCallback<PointerDownEvent>(e =>
            {
                click();
                e.StopPropagation();
            });
            return box;
        }

        /// <summary>The boxes' pictures.</summary>
        public void SetGarage(Texture person, Texture car)
        {
            personBox.style.backgroundImage = Background.FromRenderTexture(person as RenderTexture);
            carBox.style.backgroundImage = Background.FromRenderTexture(car as RenderTexture);
        }

        /// <summary>The ride box, shown (with the ride you have's picture) once wheels are unlocked, else hidden.</summary>
        public void ShowRideBox(bool shown, Texture2D still)
        {
            rideBox.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            if (shown && still != null && rideBox.style.backgroundImage.value.texture != still) rideBox.style.backgroundImage = Background.FromTexture2D(still);
        }

        public bool Choosing => chooser != null;

        /// <summary>What the open grid is choosing (as Choose was told), or null with none open.</summary>
        public string ChooserKind => chooser != null ? chooserKind : null;

        string chooserKind;
        List<VisualElement> chooserTiles;
        ScrollView chooserScroll;
        int highlighted = -1;
        Action<int> chooserPick;

        /// <summary>
        /// A grid of choices over the view, each a picture and a name, the current one
        /// marked: clicking one closes the grid and calls pick with its index; clicking
        /// outside, the close button or Escape (CloseChooser) closes it without.
        /// </summary>
        public void Choose(string title, IReadOnlyList<Texture> pictures, IReadOnlyList<string> names, int current, Action<int> pick, string kind = null)
        {
            CloseChooser();
            chooserKind = kind;
            chooserTiles = new List<VisualElement>();
            chooserPick = pick;
            highlighted = current >= 0 && current < pictures.Count ? current : 0;
            chooser = new VisualElement();
            chooser.AddToClassList("overlay");
            chooser.AddToClassList("chooser");
            chooser.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.target == chooser) CloseChooser();
                e.StopPropagation();
            });
            var card = El.Box("card", "chooser-card");
            var head = El.Box("chooser-head");
            head.Add(El.Text(title, "chooser-title", "bold"));
            head.Add(El.Btn("×", "Close (Esc)", CloseChooser, "chooser-close"));
            card.Add(head);
            var grid = new ScrollView();
            chooserScroll = grid;
            grid.AddToClassList("chooser-scroll");
            grid.contentContainer.AddToClassList("chooser-grid");
            for (int i = 0; i < pictures.Count; i++)
            {
                int at = i;
                var tile = El.Box("chooser-tile");
                if (i == current) tile.AddToClassList("current");
                tile.style.backgroundImage = pictures[i] is RenderTexture rt ? Background.FromRenderTexture(rt) : Background.FromTexture2D(pictures[i] as Texture2D);
                var label = El.Text(names[i], "garage-label");
                label.pickingMode = PickingMode.Ignore;
                tile.Add(label);
                tile.RegisterCallback<PointerDownEvent>(e =>
                {
                    e.StopPropagation();
                    CloseChooser();
                    pick(at);
                });
                grid.Add(tile);
                chooserTiles.Add(tile);
            }
            card.Add(grid);
            chooser.Add(card);
            root.Add(chooser);
        }

        public void CloseChooser()
        {
            chooser?.RemoveFromHierarchy();
            chooser = null;
            chooserTiles = null;
            chooserPick = null;
        }

        /// <summary>The controller's cursor in the grid: shown (from the current one) at 0, else moved on this many, round the end.</summary>
        public void Highlight(int step)
        {
            if (chooserTiles == null || chooserTiles.Count == 0) return;
            int n = chooserTiles.Count;
            highlighted = ((highlighted + step) % n + n) % n;
            for (int i = 0; i < n; i++) chooserTiles[i].EnableInClassList("highlighted", i == highlighted);
            var tile = chooserTiles[highlighted];
            // Once it's laid out (the first time, the grid has only just been added).
            chooserScroll.schedule.Execute(() => chooserScroll.ScrollTo(tile));
        }

        /// <summary>Pick the one under the controller's cursor, as a click on it would.</summary>
        public void PickHighlighted()
        {
            if (chooserPick == null || highlighted < 0) return;
            var pick = chooserPick;
            int at = highlighted;
            CloseChooser();
            pick(at);
        }

        /// <summary>Centre the prompt and notice (left 50%, translate -50%).</summary>
        void Center()
        {
            float w = root.layout.width;
            if (float.IsNaN(w)) return;
            prompt.style.left = (w - prompt.layout.width) / 2;
            notice.style.maxWidth = Math.Max(0, w - 32);
            notice.style.left = (w - notice.layout.width) / 2;
            loading.style.left = (w - loading.layout.width) / 2;
        }

        VisualElement loading, loadingFill;
        Label loadingText;
        string loadingShown;

        /// <summary>Waiting for a town (or a stretch of road) to be ready: its name and how far along (0-1); null hides the bar.</summary>
        public void SetLoading((string name, double progress)? waiting)
        {
            if (waiting == null)
            {
                if (loadingShown == null) return;
                loadingShown = null;
                loading.style.display = DisplayStyle.None;
                return;
            }
            var (name, progress) = waiting.Value;
            int pct = (int)Math.Round(Math.Max(0, Math.Min(1, progress)) * 100);
            string text = $"Loading {name}… {pct}%";
            if (text == loadingShown) return;
            loadingShown = text;
            loadingText.text = text;
            loadingFill.style.width = Length.Percent(pct);
            loading.style.display = DisplayStyle.Flex;
        }

        public void SetTown(TownModel m)
        {
            model = m;
            int w = m.width, h = m.height;
            var tiles = m.tiles;
            if (baseTexture != null) UnityEngine.Object.Destroy(baseTexture);
            baseTexture = new Texture2D(w, h, TextureFormat.RGBA32, false, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            for (int i = 0; i < w * h; i++)
            {
                var rgb = BlueprintStyle.TileTerrain(tiles.terrain[i]);
                var over = BlueprintStyle.TileOverlay(tiles.overlay[i]);
                if (over != null) rgb = over.Value;
                if (tiles.buildingId[i] >= 0) rgb = BlueprintStyle.TileBuilding;
                // Texture rows go bottom up; the map's go top down.
                int x = i % w, y = i / w;
                px[(h - 1 - y) * w + x] = rgb;
            }
            // The zoo's pens and pools, as on the map.
            if (m.zoo != null)
                foreach (var pen in Porchlight.Gen.Menagerie.Pens())
                {
                    Fill(px, w, h, Porchlight.Gen.Menagerie.Rect(m.zoo, pen.box), BlueprintStyle.Pen);
                    if (pen.pool) Fill(px, w, h, Porchlight.Gen.Menagerie.Rect(m.zoo, Porchlight.Gen.Menagerie.Pool(pen)), BlueprintStyle.Pool);
                }
            // The parks (Explore/Parks.cs): a deeper green than the grass, edged darker where they meet anything else,
            // so they read as parks; the big map puts a tree in each.
            parks = Parks.All(m);
            foreach (var park in parks)
            {
                var own = new HashSet<int>(park.tiles);
                foreach (int t in park.tiles)
                {
                    int x = t % w, y = t / w;
                    bool edge = x == 0 || y == 0 || x == w - 1 || y == h - 1
                        || !own.Contains(t - 1) || !own.Contains(t + 1) || !own.Contains(t - w) || !own.Contains(t + w);
                    px[(h - 1 - y) * w + x] = edge ? BlueprintStyle.TileParkEdge : BlueprintStyle.TilePark;
                }
            }
            baseTexture.SetPixels32(px);
            baseTexture.Apply(false);
            minimap.style.backgroundImage = new StyleBackground(baseTexture);
            float scale = SIZE / Math.Max(w, h);
            minimap.style.width = w * scale;
            minimap.style.height = h * scale;
            Fit();
        }

        /// <summary>The minimap's tiles whose middles are in a map rectangle, in one colour.</summary>
        static void Fill(Color32[] px, int w, int h, (double x0, double y0, double x1, double y1) r, Color c)
        {
            for (int y = Math.Max(0, (int)Math.Floor(r.y0)); y < Math.Min(h, (int)Math.Ceiling(r.y1)); y++)
                for (int x = Math.Max(0, (int)Math.Floor(r.x0)); x < Math.Min(w, (int)Math.Ceiling(r.x1)); x++)
                    if (x + 0.5 > r.x0 && x + 0.5 < r.x1 && y + 0.5 > r.y0 && y + 0.5 < r.y1) px[(h - 1 - y) * w + x] = c;
        }

        /// <summary>max-width: min(264px, 38vw), keeping the aspect.</summary>
        public void Fit()
        {
            if (model == null) return;
            float vw = root.panel?.visualTree.layout.width ?? float.NaN;
            float scale = SIZE / Math.Max(model.width, model.height);
            float width = model.width * scale;
            if (!float.IsNaN(vw)) width = Math.Min(width, Math.Min(264, vw * 0.38f));
            minimap.style.width = width;
            minimap.style.height = width * model.height / model.width;
            garage.style.left = 14 + width + 8;
        }

        public void SetOthers(List<Vec2> o) => others = o ?? new List<Vec2>();

        public void DrawMinimap(Vec2? p, Vec2[] v, Vec2? g, List<Vec2> r)
        {
            player = p;
            view = v;
            goal = g;
            route = r;
            minimapOverlay.MarkDirtyRepaint();
            if (MapOpen) bigMapMarks.MarkDirtyRepaint();
        }

        void DrawMinimapOverlay(MeshGenerationContext ctx)
        {
            if (model == null) return;
            var rect = minimapOverlay.contentRect;
            float k = rect.width / model.width; // CSS px per tile
            float dev = 1 / Dpr; // one device pixel, in CSS px
            Vector2 P(Vec2 q) => new Vector2((float)q.x * k, (float)q.y * k);
            var painter = ctx.painter2D;
            if (view.Length == 4)
            {
                painter.BeginPath();
                painter.MoveTo(P(view[0]));
                for (int i = 1; i < 4; i++) painter.LineTo(P(view[i]));
                painter.ClosePath();
                painter.fillColor = new Color(1, 1, 1, 0.18f);
                painter.Fill();
                painter.strokeColor = new Color(1, 1, 1, 0.9f);
                painter.lineWidth = 1.5f * dev;
                painter.Stroke();
            }
            if (route != null && route.Count > 1)
            {
                // A point a pixel or more on from the last (a trip's way has thousands), in strokes of at
                // most a few hundred: one stroke past 65535 vertices isn't drawn at all.
                painter.strokeColor = Coords.Hex(0xff6a00);
                painter.lineWidth = 1.5f * dev;
                painter.lineJoin = LineJoin.Miter;
                painter.lineCap = LineCap.Butt;
                const int STROKE = 400;
                var last = P(route[0]);
                painter.BeginPath();
                painter.MoveTo(last);
                int n = 0;
                for (int i = 1; i < route.Count; i++)
                {
                    var q = P(route[i]);
                    if (i < route.Count - 1 && (q - last).sqrMagnitude < 1) continue;
                    painter.LineTo(q);
                    last = q;
                    if (++n >= STROKE && i < route.Count - 1)
                    {
                        painter.Stroke();
                        painter.BeginPath();
                        painter.MoveTo(last);
                        n = 0;
                    }
                }
                painter.Stroke();
            }
            NeighbourHouses(painter, P);
            HomeHouse(painter, P);
            if (home != null) HomeMark(painter, P(home.Value), 4);
            // Only a goal on this map: on a trip it's often over the edge (in the next space), where the way runs off it.
            if (goal is Vec2 g && g.x >= 0 && g.y >= 0 && g.x <= model.width && g.y <= model.height)
            {
                var gp = P(g);
                painter.strokeColor = Coords.Hex(0xfff8e8);
                painter.lineWidth = 1.5f * dev;
                painter.BeginPath();
                painter.MoveTo(gp);
                painter.LineTo(gp + new Vector2(0, -9 * dev));
                painter.Stroke();
                painter.fillColor = Coords.Hex(0xff6a00);
                painter.BeginPath();
                painter.MoveTo(gp + new Vector2(0, -9 * dev));
                painter.LineTo(gp + new Vector2(6 * dev, -7 * dev));
                painter.LineTo(gp + new Vector2(0, -5 * dev));
                painter.ClosePath();
                painter.Fill();
            }
            if (waypoint != null) Waypoint(painter, P(waypoint.Value), 0.6f * dev);
            foreach (var o in others)
            {
                painter.BeginPath();
                painter.Arc(P(o), 3 * dev, 0, 360);
                painter.fillColor = Coords.Hex(0x3b82c4);
                painter.Fill();
                painter.lineWidth = 1.5f * dev;
                painter.strokeColor = Coords.Hex(0xfff8e8);
                painter.Stroke();
            }
            if (player != null)
            {
                painter.BeginPath();
                painter.Arc(P(player.Value), 4 * dev, 0, 360);
                painter.fillColor = Coords.Hex(0xc2412d);
                painter.Fill();
                painter.lineWidth = 2 * dev;
                painter.strokeColor = Coords.Hex(0xfff8e8);
                painter.Stroke();
            }
        }

        public void SetPrompt(string text)
        {
            if (prompt.text != (text ?? "")) prompt.text = text ?? "";
            prompt.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        public void Notify(string text)
        {
            flashing?.Pause();
            flashing = null;
            notice.text = text ?? "";
            notice.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        IVisualElementScheduledItem flashing;
        const long FLASH_MS = 3000;

        /// <summary>A notice that clears itself after a few seconds (unless something else is said first).</summary>
        public void Flash(string text)
        {
            Notify(text);
            flashing = notice.schedule.Execute(() =>
            {
                flashing = null;
                Notify(null);
            }).StartingIn(FLASH_MS);
        }

        string objectiveMission, objectiveText;
        bool hudHasStreet;

        /// <summary>A mission's name and what to do next, at the top of the street panel (null: none).</summary>
        public void SetObjective(string mission, string text)
        {
            if (mission == objectiveMission && text == objectiveText) return;
            objectiveMission = mission;
            objectiveText = text;
            bool on = mission != null;
            hudObjective.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            hudMission.text = on ? mission.ToUpperInvariant() : "";
            hudObjectiveText.text = text ?? "";
            hudObjectiveText.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
            ShowHud();
        }

        void ShowHud()
        {
            hud.style.display = hudHasStreet || objectiveMission != null ? DisplayStyle.Flex : DisplayStyle.None;
            hudNameRow.style.display = hudHasStreet ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public void SetHud(string streetName, List<Step> steps)
        {
            string key = $"{streetName}|{(steps == null ? "" : string.Join("|", steps.Select(s => $"{s.text}:{Directions.FormatDistance(s.distance)}")))}";
            if (key == shownHud) return;
            shownHud = key;
            hudHasStreet = streetName != null || steps != null;
            ShowHud();
            hudName.text = streetName ?? (steps != null ? "Making your way to the street" : "");
            hudSteps.Clear();
            hudSteps.style.display = steps == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (steps == null) return;
            for (int i = 0; i < Math.Min(MAX_STEPS, steps.Count); i++)
            {
                var s = steps[i];
                var row = new VisualElement();
                row.AddToClassList("hud-step");
                if (i == 0) row.AddToClassList("current");
                var icon = new Label(Directions.Icon(s.kind));
                icon.AddToClassList("hud-step-icon");
                icon.AddToClassList("bold");
                row.Add(icon);
                var t = new Label(s.text);
                t.AddToClassList("hud-step-text");
                row.Add(t);
                string d = Directions.FormatDistance(s.distance);
                if (d.Length > 0 && s.kind != StepKind.Arrive)
                {
                    var dist = new Label(d);
                    dist.AddToClassList("hud-step-dist");
                    row.Add(dist);
                }
                hudSteps.Add(row);
            }
            if (steps.Count > MAX_STEPS)
            {
                var more = new VisualElement();
                more.AddToClassList("hud-step");
                more.AddToClassList("more");
                var t = new Label($"and {steps.Count - MAX_STEPS} more");
                t.AddToClassList("hud-step-text");
                more.Add(t);
                hudSteps.Add(more);
            }
        }
    }
}

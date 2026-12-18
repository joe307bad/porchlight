// The buildings dressed: a steeple at a church's front corner, a turret on the
// corner of some of the bigger houses, a cupola on a hall's roof, air
// conditioners, tanks and billboards on the flat roofs, a lit sign hung out over
// the sidewalk from each shop and civic building, and flags flying over the
// halls, schools and fire stations. The models are Tools~/streets/
// architecture.py's (kit-textured, so a turret takes its house's colours and
// its windows glow at night with the rest) and furniture.py's; what stands on a
// roof stands on its real height there (RoofHeights, baked from the models by
// Tools~/streets/roofs.py).
//
// Each building's dressing hangs under its shell, in a child named "dressing"
// (which takes the shell's stretch back off), so it's hidden with the shell when
// you go in and snowed on with its roof, but not counted in the roof's height
// (RoofOf: a fire's flames). Its choices come from Layout.Hash of the building,
// and only a few small ones from the `{seed}::dress` stream. See
// docs/streetscape.md.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Model;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using Grid = Porchlight.Core.Grid;

namespace Porchlight.Rendering
{
    public sealed partial class TownWorld
    {
        /// <summary>The town's flags, waved each frame (Flags.Wave, from ExploreView).</summary>
        public readonly List<FlagCloth> flags = new List<FlagCloth>();

        /// <summary>Tiles a metre of the furniture stood on the buildings (a billboard, an air conditioner). Billboards are drawn twice the model's size, to be read from the street. (A shop sign's sizes are SignLayout's.)</summary>
        const double BILLBOARD_SCALE = 0.4, AC_SCALE = 0.2, FLAGPOLE_SCALE = 0.17, ROOF_FLAGPOLE_SCALE = 0.12;
        /// <summary>The billboard's panel (furniture.py: BOARD_Z, BOARD_W, BOARD_H), in metres.</summary>
        const double BOARD_Z = 3.1, BOARD_W = 4.4, BOARD_H = 2.1, BOARD_DEPTH_MID = -0.245;
        /// <summary>A flagpole's hoist, just under its ball (furniture.py), in metres.</summary>
        const double FLAG_HOIST = 6.95;

        static readonly int[] SIGN_COLOURS = { 0xffc044, 0xff7e44, 0xcf534f, 0x61cb8b, 0x6794d9, 0xf378f0, 0xfde4c7, 0xa878e8 };
        static readonly string[] BILLBOARD_LINES =
        {
            "VISIT THE PARK", "FRESH PIE DAILY", "DRIVE SAFE", "GO TEAM!", "BIG SALE", "LIVE MUSIC", "SMILE!", "HOT COFFEE",
            "NOW OPEN", "SEE THE ZOO", "COUNTY FAIR", "READ MORE", "CALL HOME", "PORCHLIGHT", "STAY COOL", "BURGERS",
        };

        /// <summary>A shop of the town's for a billboard to advertise (picked by `id`), or null if it has none.</summary>
        Storefront AdvertisedShop(int id)
        {
            var shops = new List<Building>();
            foreach (var b in model.buildings) if (b.kind == BuildingKind.Shop) shops.Add(b);
            if (shops.Count == 0) return null;
            var pick = shops[(int)(Layout.Hash(id, 76) * shops.Count)];
            return ShopOf(pick.id, pick.kind);
        }

        /// <summary>Whether a renderer under a shell is in its dressing.</summary>
        static bool IsDressing(Transform t, Transform shell)
        {
            for (; t != null && t != shell; t = t.parent) if (t.name == "dressing") return true;
            return false;
        }

        /// <summary>The child of a piece's shell its dressing hangs in: the shell's own place and turn, without its stretch.</summary>
        Transform DressingOf(Placed p)
        {
            var t = p.shell.transform.Find("dressing");
            if (t != null) return t;
            t = new GameObject("dressing").transform;
            t.SetParent(p.shell.transform, false);
            t.localScale = new Vector3((float)(1 / p.sx), (float)(1 / p.sy), (float)(1 / p.sz));
            return t;
        }

        /// <summary>A model placed as Props.Place would in the town, then hung in a piece's dressing (where it stays put).</summary>
        GameObject Dress(Placed p, ModelLibrary.Model m, double x, double y, double rot, double sx, double sy, double sz, double lift = 0,
            int variation = 0, bool windows = false, bool castShadows = true)
        {
            var go = Props.Place(m, still, x, y, rot, sx, sy, sz, lift, variation, windows, castShadows);
            go.transform.SetParent(DressingOf(p), true);
            return go;
        }

        /// <summary>A point on a piece's model (u across it, v front to back, both 0..1; up a share of its height), on the map, and its height.</summary>
        (Vec2 at, double h) OnModel(Placed p, double u, double v, double up)
        {
            var m = p.model;
            float x = (float)((u - 0.5) * m.size.x), y = (float)(up * m.size.y), z = (float)((v - 0.5) * m.size.z);
            return (MapPoint(p.shell.transform, x, y, z), HeightOf(p.shell.transform, y));
        }

        double TopOf(Placed p) => p.model.size.y * p.sy;

        IEnumerable<int> AddSkyline(Rng rng)
        {
            var glow = new MeshBuilder(palette);
            double windHeading = rng.Range(0, Math.PI * 2);
            int n = 0;
            foreach (var p in placedPieces)
            {
                if (++n % 80 == 0) yield return n / 80;
                int id = p.house.buildingId * 31 + p.k;
                switch (p.house.style)
                {
                    case HouseStyle.Church:
                        if (p.k == 0) AddSteeple(p);
                        break;
                    case HouseStyle.House:
                        AddTurret(p);
                        break;
                    case HouseStyle.Hall:
                        if (p.k == p.split / 2) AddCupola(p);
                        break;
                }
                var sign = ShopSignOf(p, id);
                AddRoofKit(p, glow, rng, id, sign);
                AddShopSign(p, glow, sign);
                if (p.k == 0) AddFlag(p, windHeading, rng);
            }
            if (!glow.Empty) glow.Build("lit signs", still, false);
        }

        /// <summary>A church's steeple, at its front left corner: a square tower to over its roof, then the belfry and spire.</summary>
        void AddSteeple(Placed p)
        {
            var shaft = library.Get(Catalog.STEEPLE_SHAFT);
            var top = library.Get(Catalog.STEEPLE_TOP);
            double width = Math.Min(0.6, Math.Min(p.len, p.depth) * 0.36);
            double side = Layout.Hash(p.house.buildingId, 71) < 0.5 ? -1 : 1;
            var at = p.Point(side * (p.len / 2 - width / 2 - 0.06), p.depth / 2 - width / 2 - 0.04);
            double rot = DetMath.Atan2(p.Out.x, p.Out.y);
            double tall = TopOf(p) * 1.12;
            int variation = p.variation % Math.Max(1, Catalog.VariationCount(shaft.name));
            Dress(p, shaft, at.x, at.y, rot, width, tall, width, variation: variation, windows: true);
            double s = width / top.size.x * 1.12;
            Dress(p, top, at.x, at.y, rot, s, s, s, tall, variation, true);
        }

        /// <summary>
        /// A corner turret on a two-storey house now and then: a round tower out over a front corner, to most of
        /// the way up the house, under a windowed cap and a cone in the house's own roof colour.
        /// </summary>
        void AddTurret(Placed p)
        {
            if (p.house.floors < 2 || Layout.Hash(p.house.buildingId, 72) >= 0.22) return;
            if (p.len < 0.9 || p.depth < 0.9) return;
            // Only at the outer end of a row (a terrace's middle has neighbours at both corners).
            double side = Layout.Hash(p.house.buildingId, 73) < 0.5 ? -1 : 1;
            if (p.split > 1 && !(side < 0 && p.k == 0 || side > 0 && p.k == p.split - 1)) return;
            var shaft = library.Get(Catalog.TURRET_SHAFT);
            var cap = library.Get(Catalog.TURRET_CAP);
            const double width = 0.34;
            var at = p.Point(side * (p.len / 2 - width / 2 + 0.01), p.depth / 2 - width / 2 + 0.03);
            double rot = DetMath.Atan2(p.Out.x, p.Out.y);
            double tall = TopOf(p) * 0.6;
            Dress(p, shaft, at.x, at.y, rot, width, tall, width, variation: p.variation, windows: true);
            double s = width / shaft.size.x;
            Dress(p, cap, at.x, at.y, rot, s, s, s, tall, p.variation, true);
        }

        /// <summary>A cupola on a hall's roof, stood on the roof's top in its middle.</summary>
        void AddCupola(Placed p)
        {
            double up = RoofHeights.At(p.model.name, 0.5, 0.5, 1);
            if (up < 0) return;
            var m = library.Get(Catalog.CUPOLA);
            var (at, h) = OnModel(p, 0.5, 0.5, up);
            double s = Math.Min(0.5, Math.Min(p.len, p.depth) * 0.3) / m.size.x;
            int variation = p.variation % Math.Max(1, Catalog.VariationCount(m.name));
            Dress(p, m, at.x, at.y, DetMath.Atan2(p.Out.x, p.Out.y), s, s, s, h - 0.02, variation, true);
        }

        /// <summary>
        /// What stands on a flat roof that isn't a house's: a billboard facing the street on some of the taller ones,
        /// a tank on a workshop's, and a few air conditioners, each on a cell of the roof flat all round it.
        /// </summary>
        void AddRoofKit(Placed p, MeshBuilder glow, Rng rng, int id, ShopSign sign)
        {
            if (p.house.style == HouseStyle.House || p.house.style == HouseStyle.Church) return;
            string name = p.model.name;
            if (RoofHeights.At(name, 0.5, 0.5) < 0) return;
            const int N = RoofHeights.N;
            var flat = new List<(int i, int j, double up)>();
            for (int j = 1; j < N - 1; j++)
                for (int i = 1; i < N - 1; i++)
                {
                    double u = (i + 0.5) / N, v = (j + 0.5) / N;
                    if (RoofHeights.FlatAt(name, u, v, 1)) flat.Add((i, j, RoofHeights.At(name, u, v)));
                }
            if (flat.Count == 0) return;
            // The main roof: the highest flat level (a parapet's top isn't flat all round, so it's not among them).
            double level = 0;
            foreach (var f in flat) level = Math.Max(level, f.up);
            flat.RemoveAll(f => f.up < level - 0.05);
            // Nothing under a shop's sign stood on the roof (AddShopSign), from its front to a little behind the sign.
            if (sign != null && sign.plan.place == SignPlace.Roof)
            {
                double deep = p.model.size.z * p.sz;
                flat.RemoveAll(f => (f.j + 0.5) / N * deep < sign.plan.z + 0.3);
            }
            var used = new HashSet<(int, int)>();
            double rot = DetMath.Atan2(p.Out.x, p.Out.y);
            double cell = Math.Min(p.len, p.depth) / N;
            // A billboard over the middle of a tall building's roof, facing out over the street.
            bool tall = p.house.style == HouseStyle.Office || p.house.floors >= 3;
            if (tall && p.len >= 1.15 && Layout.Hash(id, 74) < 0.4)
            {
                var mid = flat.Find(f => f.i == N / 2 && Math.Abs(f.j - N / 2) <= 1);
                if (mid.up > 0)
                {
                    var board = library.Get(Catalog.BILLBOARD);
                    double s = Math.Min(BILLBOARD_SCALE, p.len / board.size.x);
                    var (at, h) = OnModel(p, (mid.i + 0.5) / N, (mid.j + 0.5) / N, mid.up);
                    Dress(p, board, at.x, at.y, rot, s, s, s, h - 0.01);
                    for (int di = -4; di <= 4; di++) for (int dj = -2; dj <= 2; dj++) used.Add((mid.i + di, mid.j + dj));
                    // Its two faces lit, front and back. The model's middle is BOARD_DEPTH_MID back of its footprint's.
                    var centre = new Vec2(at.x - p.Out.x * BOARD_DEPTH_MID * s, at.y - p.Out.y * BOARD_DEPTH_MID * s);
                    // Most advertise one of the town's own shops, in its style; the rest, the town's own lines.
                    var ad = Layout.Hash(id, 75) < 0.75 ? AdvertisedShop(id) : null;
                    if (ad != null)
                        Board(glow, centre, p.Out, h - 0.01 + BOARD_Z * s, BOARD_W * s, BOARD_H * s, 0.035 * s, ad, ad.name, true, ad.roof, ad.slogan);
                    else
                    {
                        int colour = SIGN_COLOURS[(int)(Layout.Hash(id, 75) * SIGN_COLOURS.Length)];
                        string line = BILLBOARD_LINES[(int)(Layout.Hash(id, 76) * BILLBOARD_LINES.Length)];
                        Panel(glow, centre, p.Out, h - 0.01 + BOARD_Z * s, BOARD_W * s, BOARD_H * s, 0.035 * s, colour, line, 0.62);
                    }
                }
            }
            // A tank on a workshop's roof.
            if (p.house.style == HouseStyle.Workshop && Layout.Hash(id, 77) < 0.5)
            {
                var spot = flat.Find(f => !used.Contains((f.i, f.j)) && (f.i + f.j) % 3 == 0);
                if (spot.up > 0)
                {
                    var tank = library.Get(Catalog.ROOFTOP_TANK);
                    double s = Math.Min(0.5, cell * 4) / tank.size.x;
                    var (at, h) = OnModel(p, (spot.i + 0.5) / N, (spot.j + 0.5) / N, spot.up);
                    Dress(p, tank, at.x, at.y, rot + Math.PI / 2 * (id % 2), s, s, s, h - 0.01, p.variation % Math.Max(1, Catalog.VariationCount(tank.name)));
                    for (int di = -2; di <= 2; di++) for (int dj = -2; dj <= 2; dj++) used.Add((spot.i + di, spot.j + dj));
                }
            }
            // A few air conditioners, never on each other.
            var ac = library.Get(Catalog.ROOFTOP_AC);
            int count = (int)(Layout.Hash(id, 78) * 4);
            for (int k = 0; k < count && flat.Count > 0; k++)
            {
                var f = flat[rng.Int(0, flat.Count - 1)];
                if (used.Contains((f.i, f.j))) continue;
                for (int di = -1; di <= 1; di++) for (int dj = -1; dj <= 1; dj++) used.Add((f.i + di, f.j + dj));
                var (at, h) = OnModel(p, (f.i + 0.5) / N, (f.j + 0.5) / N, f.up);
                double s = Math.Min(AC_SCALE, cell * 2.2 / ac.size.x);
                Dress(p, ac, at.x, at.y, rot + (rng.Chance(0.5) ? Math.PI / 2 : 0), s, s, s, h - 0.01);
            }
        }

        /// <summary>The business in a building (one a building, as the townsfolk see it: Manage names the same), or null for a house or church.</summary>
        Storefront ShopAt(Placed p) => ShopOf(p.house.buildingId, p.house.kind);

        /// <summary>An editor's names and trades for the town's buildings (Skeleton.buildings), worked out once.</summary>
        Dictionary<int, (string name, Trade? trade)> shopNames;

        Storefront ShopOf(int buildingId, BuildingKind kind)
        {
            shopNames ??= Porchlight.Gen.BuildingEdits.NamesOf(model);
            shopNames.TryGetValue(buildingId, out var o);
            return Storefronts.Of(model.seed, buildingId, 0, kind, o.name, o.trade);
        }

        /// <summary>A piece's shop sign laid out on its front (SignLayout), the shop's, and which way its model's x runs along its front.</summary>
        sealed class ShopSign
        {
            public SignPlan plan;
            public Storefront shop;
            public double across;
        }

        /// <summary>
        /// A piece's front as drawn, for a sign to be laid out on (SignLayout): its model's front (Facades) stretched as
        /// it's drawn, with the doors and ground-floor windows its room has in it. `across`: +1 if the model's x runs
        /// the way the piece's Along does, else -1.
        /// </summary>
        SignFacade FacadeOf(Placed p, out double across)
        {
            var a = OnModel(p, 1, 0.5, 0).at;
            var b = OnModel(p, 0, 0.5, 0).at;
            across = (a.x - b.x) * p.Along.x + (a.y - b.y) * p.Along.y >= 0 ? 1 : -1;
            double storey = HeightOf(p.shell.transform, p.model.ground.storey);
            var baked = Facades.Of(p.model.name);
            var f = baked != null ? SignFacade.Of(baked, p.sx, p.sy, p.sz, storey)
                : SignFacade.Plain(p.model.size.x * p.sx, TopOf(p), p.model.size.z * p.sz, storey);
            if (p.index < 0 || p.index >= rooms.Count) return f;
            // The room's own openings (the editor's, as walked through), on the map along its front: to the front's x.
            var room = rooms[p.index];
            bool alongX = p.house.facing == Facing.N || p.house.facing == Facing.S;
            double sign = across;
            double X(double m) => sign * (alongX ? (m - p.at.x) * p.Along.x : (m - p.at.y) * p.Along.y);
            if (room.doors != null)
                foreach (var d in room.doors)
                    if (d.side == p.house.facing)
                        f.doors.Add(new FrontOpening { x0 = Math.Min(X(d.a0), X(d.a1)), x1 = Math.Max(X(d.a0), X(d.a1)), y0 = 0, y1 = d.height });
            foreach (var w in room.windows)
                if (w.side == p.house.facing)
                    f.windows.Add(new FrontOpening { x0 = Math.Min(X(w.a0), X(w.a1)), x1 = Math.Max(X(w.a0), X(w.a1)), y0 = w.y0, y1 = w.y1 });
            return f;
        }

        /// <summary>
        /// Where a shop's sign (or a civic building's) goes on a piece, in its own style: hung out over the sidewalk from
        /// an iron bracket beside its doors, a fascia board flat on the wall over them, or (a one-storey building's)
        /// stood on its roof (SignLayout). A shop's on each piece of its front (one business, a wide front); a civic
        /// building's, on its first. Null if it has none.
        /// </summary>
        ShopSign ShopSignOf(Placed p, int id)
        {
            if (p.house.style == HouseStyle.House || p.house.style == HouseStyle.Church) return null;
            var f = ShopAt(p);
            if (f == null || Layout.Hash(id, 82) >= (p.house.kind == BuildingKind.Shop ? 0.9 : 0.7)) return null;
            if (p.house.kind != BuildingKind.Shop && p.k != 0) return null;
            if (p.len < 0.5) return null;
            var front = FacadeOf(p, out double across);
            bool roof = p.house.floors <= 1 && p.house.style != HouseStyle.Office;
            var plan = SignLayout.Lay(front, f.style.mount, Layout.Hash(id, 83) < 0.5 ? -1 : 1, roof);
            return plan.place == SignPlace.None ? null : new ShopSign { plan = plan, shop = f, across = across };
        }

        /// <summary>A shop's sign (ShopSignOf) drawn in its own style (SignBoards.Board), and its bracket if it hangs from one.</summary>
        void AddShopSign(Placed p, MeshBuilder glow, ShopSign sign)
        {
            if (sign == null) return;
            var plan = sign.plan;
            var f = sign.shop;
            // A point on the front (x across it, z back of its front bound) on the map.
            double fwd = p.depth / 2 - Porchlight.Gen.BuildingsStage.DRAWN_INSET;
            Vec2 At(double x, double z) => p.Point(sign.across * x, fwd - z);
            string full = f.name.Length <= 22 ? f.name : f.sign;
            switch (plan.place)
            {
                case SignPlace.Roof:
                    // Over the front of the roof, facing the street, the shop's name in full.
                    Board(glow, At(plan.x, plan.z), p.Out, plan.y, plan.w, plan.h, 0.03, f, full, true);
                    break;
                case SignPlace.Fascia:
                    // Flat on the wall, a hair in front of it.
                    Board(glow, At(plan.x, plan.z), p.Out, plan.y, plan.w, plan.h, 0, f, full, false);
                    break;
                case SignPlace.Bracket:
                {
                    // The bracket as made (one scale every way, so its frame stays round its board): its plate's front on
                    // the wall's face, its bounds' middle DEPTH_MID out from there, its arm ARM_DOWN over its foot.
                    double s = plan.scale;
                    var m = library.Get(Catalog.SIGN_BRACKET);
                    var foot = At(plan.x, plan.wall - SignLayout.DEPTH_MID * s);
                    Dress(p, m, foot.x, foot.y, DetMath.Atan2(p.Out.x, p.Out.y), s, s, s, plan.arm - SignLayout.ARM_DOWN * s);
                    // The board lies along the way out from the wall: its faces look up and down the street.
                    Board(glow, At(plan.x, plan.z), p.Along, plan.y, plan.w, plan.h, 0.02 * s, f, f.sign, true);
                    break;
                }
            }
        }

        /// <summary>
        /// A lit panel both sides of a board centred on `centre` at height `h`, its faces looking along ±`normal`
        /// (either side `off` out from the middle), `width` by `height`: a colour that glows at night, and `text` on
        /// each face in a dark or light ink to suit it.
        /// </summary>
        void Panel(MeshBuilder glow, Vec2 centre, Vec2 normal, double h, double width, double height, double off, int colour, string text, double fill)
        {
            var across = new Vec2(-normal.y, normal.x);
            double hw = width / 2, hh = height / 2;
            foreach (int face in new[] { 1, -1 })
            {
                double ox = centre.x + normal.x * off * face, oy = centre.y + normal.y * off * face;
                V3 P(double a, double up) => new V3(ox + across.x * a, h + up, oy + across.y * a);
                glow.Quad(P(-hw, -hh), P(hw, -hh), P(hw, hh), P(-hw, hh), colour, new V3(normal.x * face, 0, normal.y * face), colour);
                var go = new GameObject("lettering");
                go.transform.SetParent(props, false);
                go.transform.localPosition = Coords.Map(ox + normal.x * face * 0.003, oy + normal.y * face * 0.003, h);
                // TextMeshPro reads from its -z side: that side out along this face's normal.
                go.transform.localRotation = Quaternion.LookRotation(-(Coords.Map(normal.x * face, normal.y * face) - Coords.Map(0, 0)), Vector3.up);
                var t = go.AddComponent<TextMeshPro>();
                t.font = library.font;
                t.text = text;
                bool light = colour == 0xfde4c7 || colour == 0xffc044 || colour == 0x61cb8b;
                t.color = light ? Coords.Hex(0x38383d) : Color.white;
                t.fontStyle = FontStyles.Bold;
                t.alignment = TextAlignmentOptions.Center;
                t.enableAutoSizing = true;
                t.fontSizeMin = 0.05f;
                t.fontSizeMax = 4f;
                t.textWrappingMode = TextWrappingModes.NoWrap;
                t.overflowMode = TextOverflowModes.Ellipsis;
                t.rectTransform.sizeDelta = new Vector2((float)(width * fill), (float)(height * 0.62));
                go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        /// <summary>
        /// A flag flying over a hall, school or fire station (and some clinics and supermarkets): on a pole in front
        /// of it where there's yard there, else on its roof. All the town's fly the same way, as the wind blows.
        /// </summary>
        void AddFlag(Placed p, double windHeading, Rng rng)
        {
            var kind = p.house.kind;
            bool wants = kind == BuildingKind.Hall || kind == BuildingKind.School || kind == BuildingKind.FireStation
                || (kind == BuildingKind.Clinic || kind == BuildingKind.Supermarket) && Layout.Hash(p.house.buildingId, 85) < 0.4;
            if (!wants) return;
            var pole = library.Get(Catalog.FLAGPOLE);
            double side = Layout.Hash(p.house.buildingId, 86) < 0.5 ? -1 : 1;
            // In front, a little out from a front corner, if it's yard or green and off the roads.
            var ground = p.Point(side * (p.len / 2 - 0.25), p.depth / 2 + 0.3);
            int tx = (int)Math.Floor(ground.x), ty = (int)Math.Floor(ground.y);
            bool open = Grid.InBounds(tx, ty, model.width, model.height) && !OnAnyRoad(ground, 0.1) && !IsStreet(tx, ty);
            if (open)
            {
                byte use = layout.use[Grid.Index(tx, ty, model.width)];
                open = use == Use.YARD || use == Use.GREEN || use == Use.NONE;
            }
            Vec2 at;
            double lift, s;
            if (open)
            {
                at = ground;
                lift = 0;
                s = FLAGPOLE_SCALE;
            }
            else
            {
                double v = 0.3;
                if (!RoofHeights.FlatAt(p.model.name, 0.5, v, 1)) return;
                double up;
                (at, up) = OnModel(p, 0.5, v, RoofHeights.At(p.model.name, 0.5, v));
                lift = up - 0.01;
                s = ROOF_FLAGPOLE_SCALE;
            }
            var go = Props.Place(pole, props, at.x, at.y, 0, s, s, s, lift);
            if (!open) go.transform.SetParent(DressingOf(p), true);
            var top = Coords.Map(at.x, at.y, lift + FLAG_HOIST * s);
            int design = (int)(Layout.Hash((int)(Rng.HashString(model.seed) & 0xffff), 87) * Flags.Designs);
            // A school or fire station flies its own colours now and then; the rest, the town's.
            if (kind != BuildingKind.Hall && Layout.Hash(p.house.buildingId, 88) < 0.35) design += 1 + (int)(Layout.Hash(p.house.buildingId, 89) * (Flags.Designs - 1));
            var cloth = Flags.Hang(palette, root.transform, top, windHeading + rng.Range(-0.15, 0.15), (float)(s * 2.0), (float)(s * 1.3), design, (float)rng.Range(0, 6.3));
            flags.Add(cloth);
        }
    }
}

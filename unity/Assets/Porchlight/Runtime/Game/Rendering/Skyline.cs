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

        /// <summary>Tiles a metre of the furniture stood on the buildings (a sign, a billboard, an air conditioner). Signs and billboards are drawn twice the models' size, to be read from the street.</summary>
        const double SIGN_SCALE = 0.6, BILLBOARD_SCALE = 0.4, AC_SCALE = 0.2, FLAGPOLE_SCALE = 0.17, ROOF_FLAGPOLE_SCALE = 0.12;
        /// <summary>The sign bracket's and billboard's panels (furniture.py: SIGN_OUT, SIGN_DROP, SIGN_W, SIGN_H; BOARD_Z, BOARD_W, BOARD_H), in metres.</summary>
        const double SIGN_OUT = 0.62, SIGN_DROP = 0.42, SIGN_W = 0.86, SIGN_H = 0.58, SIGN_ARM_DOWN = 0.78, SIGN_DEPTH_MID = 0.59;
        /// <summary>How far a hung sign's board keeps off the wall (tiles).</summary>
        const double SIGN_GAP = 0.03;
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
            var balconies = new MeshBuilder(palette);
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
                    case HouseStyle.Apartment:
                        AddBalconies(p, balconies);
                        break;
                }
                AddRoofKit(p, glow, rng, id);
                AddShopSign(p, glow, id);
                if (p.k == 0) AddFlag(p, windHeading, rng);
            }
            if (!glow.Empty) glow.Build("lit signs", still, false);
            if (!balconies.Empty) balconies.Build("balconies", still);
        }

        /// <summary>A balcony's width along a front, how far it stands out, its slab and rail's height (tiles), and the bays a front's cut into.</summary>
        const double BALCONY_WIDE = 0.34, BALCONY_DEEP = 0.13, BALCONY_HIGH = 0.09, BALCONY_BAY = 0.8;
        /// <summary>What a block's balconies are painted: concrete, white, a dark rail.</summary>
        static readonly int[] BALCONY_COLOURS = { 0xd8d4cc, 0xf1efe9, 0x5a6168, 0xb9b2a6 };

        /// <summary>
        /// A block of flats' balconies, so it reads as homes and not offices: one to each bay of its front on every
        /// floor above the ground, a slab and its rail in one, out over the street. Set against the model's own face
        /// (OnModel: a stretched model needn't fill its lot's box), the face that looks onto the street, and only on
        /// the brick blocks: a tower model's setbacks and glass would leave them floating, and it reads as a tower.
        /// </summary>
        void AddBalconies(Placed p, MeshBuilder mb)
        {
            int floors = p.house.floors;
            if (floors < 3 || Array.IndexOf(Catalog.TOWERS, p.model.name) >= 0) return;
            // The model's face nearest the street (v 0 or 1 of its box), and its width along the street.
            var (f0, _) = OnModel(p, 0.5, 0, 0);
            var (f1, _) = OnModel(p, 0.5, 1, 0);
            var mid = OnModel(p, 0.5, 0.5, 0).at;
            var fwd = p.Out;
            double d0 = (f0.x - mid.x) * fwd.x + (f0.y - mid.y) * fwd.y, d1 = (f1.x - mid.x) * fwd.x + (f1.y - mid.y) * fwd.y;
            double v = d1 > d0 ? 1 : 0;
            double face = Math.Max(d0, d1);
            if (face <= 0.05) return;
            var (l, _) = OnModel(p, 0, v, 0);
            var (r, _) = OnModel(p, 1, v, 0);
            double span = Math.Sqrt((r.x - l.x) * (r.x - l.x) + (r.y - l.y) * (r.y - l.y)) - 0.3;
            if (span < BALCONY_BAY) return;
            double bottom = HeightOf(p.shell.transform, 0f), top = HeightOf(p.shell.transform, (float)p.model.size.y);
            double storey = (top - bottom) / (floors + 0.4);
            int bays = Math.Max(1, (int)Math.Floor(span / BALCONY_BAY));
            double step = span / bays;
            // Along the face from its middle (the face's own direction, so a turned model's still right).
            var along = new Vec2((r.x - l.x) / (span + 0.3), (r.y - l.y) / (span + 0.3));
            var at = new Vec2(mid.x + fwd.x * face, mid.y + fwd.y * face);
            int colour = BALCONY_COLOURS[(int)(Layout.Hash(p.house.buildingId, 91) * BALCONY_COLOURS.Length)];
            for (int f = 1; f < floors; f++)
            {
                double h = bottom + f * storey;
                if (h + BALCONY_HIGH > top - 0.2) break;
                for (int b = 0; b < bays; b++)
                {
                    double lat = -span / 2 + (b + 0.5) * step;
                    double cx = at.x + along.x * lat, cy = at.y + along.y * lat;
                    var a = new Vec2(cx - along.x * BALCONY_WIDE / 2, cy - along.y * BALCONY_WIDE / 2);
                    var c = new Vec2(cx + along.x * BALCONY_WIDE / 2 + fwd.x * BALCONY_DEEP, cy + along.y * BALCONY_WIDE / 2 + fwd.y * BALCONY_DEEP);
                    mb.Box(Math.Min(a.x, c.x), Math.Min(a.y, c.y), Math.Max(a.x, c.x), Math.Max(a.y, c.y), h, h + BALCONY_HIGH, colour);
                }
            }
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
        void AddRoofKit(Placed p, MeshBuilder glow, Rng rng, int id)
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

        /// <summary>
        /// A shop's sign (or a civic building's), in its own style (SignBoards.Board): hung out over the sidewalk from
        /// an iron bracket at one end of its ground floor, lit both sides, or a fascia board flat across its front
        /// over the door. A shop's on each piece of its front (one business, a wide front); a civic building's, on its first.
        /// </summary>
        void AddShopSign(Placed p, MeshBuilder glow, int id)
        {
            if (p.house.style == HouseStyle.House || p.house.style == HouseStyle.Church || p.house.style == HouseStyle.Apartment) return;
            var f = ShopAt(p);
            if (f == null || Layout.Hash(id, 82) >= (p.house.kind == BuildingKind.Shop ? 0.9 : 0.7)) return;
            if (p.house.kind != BuildingKind.Shop && p.k != 0) return;
            if (p.len < 0.5) return;
            double fwd = p.depth / 2 - Porchlight.Gen.BuildingsStage.DRAWN_INSET;
            double storey = HeightOf(p.shell.transform, p.model.ground.storey);
            double mount = Math.Min(storey + 0.12, TopOf(p) - 0.04);
            if (mount < 0.35) return;
            double rot = DetMath.Atan2(p.Out.x, p.Out.y);
            // A one-storey building has no room for a sign this size on its front: it stands on the roof, over the
            // middle of it, facing the street, the shop's name in full.
            if (p.house.floors <= 1 && p.house.style != HouseStyle.Office)
            {
                double w = Math.Min(p.len * 0.9, 3.2), ht = Math.Min(0.4, w * 0.6);
                Board(glow, p.Point(0, 0), p.Out, TopOf(p) + ht / 2 + 0.02, w, ht, 0.03, f, f.name.Length <= 22 ? f.name : f.sign, true);
                return;
            }
            if (f.style.mount == SignMount.Fascia)
            {
                // Flat on the wall just over the shop front, most of its width.
                double w = Math.Min(p.len * 0.9, 3.2), ht = Math.Min(0.4, w * 0.6);
                var centre = p.Point(0, fwd + 0.025);
                Board(glow, centre, p.Out, Math.Max(ht / 2 + 0.2, storey - ht * 0.15), w, ht, 0, f, f.name.Length <= 22 ? f.name : f.sign, false);
                return;
            }
            const double s = SIGN_SCALE;
            // Out from the wall it's drawn shorter than it's tall and wide: the board, twice the model's size,
            // hangs just clear of the wall (SIGN_GAP), not out over the street at the end of an arm twice as long.
            const double so = (SIGN_W * s / 2 + SIGN_GAP) / SIGN_OUT;
            var m = library.Get(Catalog.SIGN_BRACKET);
            double side = Layout.Hash(id, 83) < 0.5 ? -1 : 1;
            var wall = p.Point(side * (p.len / 2 - 0.16), fwd);
            // Its footprint's middle is SIGN_DEPTH_MID out from the wall, and its arm SIGN_ARM_DOWN over its foot.
            var foot = new Vec2(wall.x + p.Out.x * SIGN_DEPTH_MID * so, wall.y + p.Out.y * SIGN_DEPTH_MID * so);
            Dress(p, m, foot.x, foot.y, rot, s, s, so, mount - SIGN_ARM_DOWN * s);
            var mid = new Vec2(wall.x + p.Out.x * SIGN_OUT * so, wall.y + p.Out.y * SIGN_OUT * so);
            // The board lies along the way out from the wall: its faces look up and down the street.
            Board(glow, mid, p.Along, mount - SIGN_DROP * s, SIGN_W * s, SIGN_H * s, 0.02 * s, f, f.sign, true);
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

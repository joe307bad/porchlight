// Every shop's identity: what it sells (its trade), its name, what's in its window (Display), and how its sign
// looks, all from the town's seed and the building, so every player's game, the server and Manage agree without
// sending it. An admin can rename a building or change what it is (Skeleton.buildings): `Of` takes that over.
//
// Signs (docs/streetscape.md#signs): varied, but a town's signs belong together.
// - Each shop has a board shape (rectangle, rounded, arched, notched corners, oval, swallowtail banner, shield,
//   pill), an edge (plain, inset border, double line, drop shadow, scalloped, a marquee of bulbs), a typeface, a
//   board colour with an ink chosen to read on it, and a mount (hung out on a bracket, or a fascia board flat
//   over the shop front).
// - Coherence: the town picks a palette family (heritage, seaside pastel or neon) and five of the eight sign
//   faces as its own; each trade leans to the faces that suit it (a bakery to a script, a hardware store to a
//   slab), so a street reads like one place with many owners.
// - Rooftop signs (billboards over the taller buildings) advertise the town's own shops, in the shop's style,
//   framed plain, in bulbs, in neon or in wood.
//
// Pure: no Unity. `Checks storefronts` tests it.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Life;
using Porchlight.Model;

namespace Porchlight.Explore
{
    /// <summary>What a shop sells.</summary>
    public enum Trade
    {
        Bakery, Cafe, Books, Diner, Florist, Hardware, Barber, Toys, Deli, Pharmacy, Records, Pizza, Bikes, Tailor,
        Grocer, Antiques, Candy, Donuts, Laundry, Shoes, Hats, Gifts, Tacos, Noodles, Boutique, Electronics, Gallery,
        Bistro, Phones, Cameras, Framer, Bridal, Vintage,
        // Not a shop's choice: what the building is.
        Supermarket, Petrol, Clinic, FireStation, School, TownHall, Garage,
        // Boards and bikes (and every town has one: BuildingEdits.SkateShop).
        Skate,
    }

    /// <summary>What's dressed in a shop's window and inside it (the game's window displays: Blender's display kit).</summary>
    public enum Display { Clothes, Food, Electronics, Art, Books, Restaurant, General, Skate }

    public enum SignShape { Rect, Rounded, Arch, Notched, Oval, Banner, Shield, Pill }
    public enum SignEdge { Plain, Border, Double, Shadow, Scalloped, Bulbs }
    public enum SignMount { Bracket, Fascia }
    public enum RoofFrame { Plain, Bulbs, Neon, Wood }

    /// <summary>The town's look for signs: its palette family and the faces it uses.</summary>
    public enum SignPalette { Heritage, Pastel, Neon }

    public struct SignStyle
    {
        public SignShape shape;
        public SignEdge edge;
        public SignMount mount;
        /// <summary>An index into Storefronts.FONTS.</summary>
        public int font;
        /// <summary>0xRRGGBB: the board, the lettering, and the trim (edge lines, bulbs, a shadow's colour).</summary>
        public int board, ink, trim;
        /// <summary>Lettering in capitals (the blockier faces) or as written (the scripts).</summary>
        public bool caps;
    }

    public sealed class Storefront
    {
        public Trade trade;
        public Display display;
        /// <summary>Its full name ("Brekke's Bakery"), and the few words on a small sign ("BREKKE'S").</summary>
        public string name, sign;
        /// <summary>What it is, in a word or two ("Bakery").</summary>
        public string what;
        /// <summary>Named by an admin (Skeleton.buildings), not made up.</summary>
        public bool named;
        public SignStyle style;
        /// <summary>A rooftop sign's frame, and its line under the name ("FRESH BREAD DAILY").</summary>
        public RoofFrame roof;
        public string slogan;
    }

    public static class Storefronts
    {
        /// <summary>
        /// The sign faces, as Resources/Porchlight/Fonts has them (the game loads them by these names): the game's own
        /// Inter and Times New Normal, and eight display faces (SIL Open Font License, from Google Fonts: Signs/*-OFL.txt).
        /// </summary>
        public static readonly string[] FONTS =
        {
            "Inter-SemiBold", "TimesNewNormal-Regular", "Signs/BebasNeue-Regular", "Signs/Lobster-Regular", "Signs/Pacifico-Regular",
            "Signs/AbrilFatface-Regular", "Signs/Righteous-Regular", "Signs/Rye-Regular", "Signs/Bungee-Regular", "Signs/AlfaSlabOne-Regular",
        };
        /// <summary>Each face's character, for the trades' leanings: sans, serif, condensed, script, script, display serif, rounded, western, block, slab.</summary>
        static readonly string[] FACE = { "sans", "serif", "tall", "script", "script", "fat", "round", "western", "block", "slab" };
        /// <summary>The scripts read best as written; the rest in capitals.</summary>
        static bool Script(int font) => FACE[font] == "script";

        /// <summary>Each trade: what's in its window, its nouns (a sign's word), the faces it leans to, and its slogans.</summary>
        sealed class TradeInfo
        {
            public Display display;
            public string what;
            public string[] nouns;
            public string[] faces;
            public string[] slogans;
            /// <summary>How often a shop is this trade (a weight among the shops).</summary>
            public double weight;
        }

        static TradeInfo T(Display d, string what, double weight, string[] nouns, string[] faces, params string[] slogans) =>
            new TradeInfo { display = d, what = what, weight = weight, nouns = nouns, faces = faces, slogans = slogans };

        static readonly Dictionary<Trade, TradeInfo> TRADES = new Dictionary<Trade, TradeInfo>
        {
            [Trade.Bakery] = T(Display.Food, "Bakery", 3, new[] { "Bakery", "Bake Shop", "Bread Co.", "Ovens" }, new[] { "script", "serif", "fat" }, "Fresh bread daily", "Warm from the oven", "Pies & pastries"),
            [Trade.Cafe] = T(Display.Restaurant, "Café", 4, new[] { "Café", "Coffee", "Espresso", "Roasters" }, new[] { "script", "round", "sans" }, "Hot coffee", "Open early", "Espresso & cake"),
            [Trade.Books] = T(Display.Books, "Bookshop", 3, new[] { "Books", "Bookshop", "Reading Room", "Pages" }, new[] { "serif", "fat", "slab" }, "Read more", "New & used books", "Stories inside"),
            [Trade.Diner] = T(Display.Restaurant, "Diner", 2, new[] { "Diner", "Grill", "Eats" }, new[] { "round", "script", "block" }, "Breakfast all day", "Burgers & shakes"),
            [Trade.Florist] = T(Display.General, "Florist", 2, new[] { "Flowers", "Florist", "Blooms" }, new[] { "script", "serif" }, "Fresh flowers", "Say it with flowers"),
            [Trade.Hardware] = T(Display.General, "Hardware store", 2, new[] { "Hardware", "Tools", "Supply" }, new[] { "slab", "block", "tall" }, "Tools & paint", "Fix it right"),
            [Trade.Barber] = T(Display.General, "Barber", 1.5, new[] { "Barber", "Barbers", "Cuts" }, new[] { "western", "slab", "script" }, "Walk-ins welcome", "Hot towel shaves"),
            [Trade.Toys] = T(Display.General, "Toy shop", 1.5, new[] { "Toys", "Toy Box", "Games" }, new[] { "round", "block" }, "Toys & games", "Fun for all ages"),
            [Trade.Deli] = T(Display.Food, "Deli", 2, new[] { "Deli", "Delicatessen", "Sandwiches" }, new[] { "slab", "script", "fat" }, "Sandwiches made to order", "Cheese & cold cuts"),
            [Trade.Pharmacy] = T(Display.General, "Pharmacy", 1.5, new[] { "Pharmacy", "Drugstore", "Chemist" }, new[] { "sans", "tall", "serif" }, "Prescriptions filled", "Open late"),
            [Trade.Records] = T(Display.Electronics, "Record shop", 1.5, new[] { "Records", "Vinyl", "Music" }, new[] { "round", "fat", "block" }, "Vinyl & tapes", "Listen in store"),
            [Trade.Pizza] = T(Display.Restaurant, "Pizzeria", 2, new[] { "Pizza", "Pizzeria", "Slice" }, new[] { "script", "round", "block" }, "Hot slices", "Wood-fired pizza"),
            [Trade.Skate] = T(Display.Skate, "Skate shop", 0.3, new[] { "Skate", "Boards", "Grind", "Skate Co.", "Wheels & Decks" }, new[] { "block", "round", "tall" }, "Decks, trucks & wheels", "Bikes too", "Ride on"),
            [Trade.Bikes] = T(Display.General, "Bike shop", 1, new[] { "Bikes", "Cycles", "Wheels" }, new[] { "tall", "slab", "round" }, "Repairs & rentals", "Ride on"),
            [Trade.Tailor] = T(Display.Clothes, "Tailor", 1.5, new[] { "Tailor", "Tailoring", "Alterations" }, new[] { "serif", "script", "fat" }, "Made to measure", "Suits & alterations"),
            [Trade.Grocer] = T(Display.Food, "Grocer", 3, new[] { "Grocer", "Market", "Produce" }, new[] { "slab", "sans", "script" }, "Fresh produce", "Local & seasonal"),
            [Trade.Antiques] = T(Display.Art, "Antiques", 1.5, new[] { "Antiques", "Curios", "Collectibles" }, new[] { "serif", "western", "fat" }, "Old & rare", "Treasures inside"),
            [Trade.Candy] = T(Display.Food, "Sweet shop", 1.5, new[] { "Candy", "Sweets", "Confections" }, new[] { "script", "round" }, "Sweets & treats", "Fudge made here"),
            [Trade.Donuts] = T(Display.Food, "Doughnut shop", 1.5, new[] { "Donuts", "Doughnuts", "Rings" }, new[] { "round", "script", "block" }, "Hot donuts", "Dozen deals"),
            [Trade.Laundry] = T(Display.General, "Laundromat", 1, new[] { "Laundry", "Laundromat", "Cleaners" }, new[] { "sans", "tall" }, "Wash & fold", "Same-day service"),
            [Trade.Shoes] = T(Display.Clothes, "Shoe shop", 2, new[] { "Shoes", "Footwear", "Boots" }, new[] { "fat", "serif", "tall" }, "Step out in style", "Boots & shoes"),
            [Trade.Hats] = T(Display.Clothes, "Hat shop", 1, new[] { "Hats", "Milliner", "Hatters" }, new[] { "script", "serif" }, "Hats for every head"),
            [Trade.Gifts] = T(Display.Art, "Gift shop", 2, new[] { "Gifts", "Gift Shop", "Presents" }, new[] { "script", "round", "serif" }, "Gifts & cards", "Something for everyone"),
            [Trade.Tacos] = T(Display.Restaurant, "Taqueria", 1.5, new[] { "Tacos", "Taqueria", "Cantina" }, new[] { "block", "western", "round" }, "Tacos & burritos", "Taco Tuesday"),
            [Trade.Noodles] = T(Display.Restaurant, "Noodle bar", 1.5, new[] { "Noodles", "Ramen", "Noodle Bar" }, new[] { "round", "tall", "block" }, "Hot ramen", "Noodles & dumplings"),
            [Trade.Boutique] = T(Display.Clothes, "Clothes shop", 4, new[] { "Boutique", "Clothing", "Outfitters", "Apparel" }, new[] { "serif", "script", "tall", "fat" }, "New season in", "Style for less", "Dresses & denim"),
            [Trade.Electronics] = T(Display.Electronics, "Electronics", 3, new[] { "Electronics", "TV & Radio", "Gadgets" }, new[] { "sans", "tall", "block", "round" }, "TVs & gadgets", "Latest tech"),
            [Trade.Gallery] = T(Display.Art, "Art gallery", 2.5, new[] { "Gallery", "Art", "Studio" }, new[] { "serif", "fat", "sans" }, "Local artists", "Open studio"),
            [Trade.Bistro] = T(Display.Restaurant, "Restaurant", 3, new[] { "Bistro", "Kitchen", "Restaurant", "Table" }, new[] { "script", "serif", "fat" }, "Dinner & drinks", "Book a table", "Farm to table"),
            [Trade.Phones] = T(Display.Electronics, "Phone shop", 1.5, new[] { "Phones", "Mobile", "Repairs" }, new[] { "sans", "round", "tall" }, "Screens fixed", "Phones & cases"),
            [Trade.Cameras] = T(Display.Electronics, "Camera shop", 1, new[] { "Cameras", "Photo", "Film" }, new[] { "slab", "tall", "fat" }, "Film developed", "Say cheese"),
            [Trade.Framer] = T(Display.Art, "Picture framer", 1, new[] { "Frames", "Framing", "Prints" }, new[] { "serif", "slab" }, "Custom framing", "Prints & posters"),
            [Trade.Bridal] = T(Display.Clothes, "Bridal shop", 1, new[] { "Bridal", "Brides", "Gowns" }, new[] { "script", "serif" }, "Gowns & veils"),
            [Trade.Vintage] = T(Display.Clothes, "Vintage clothes", 1.5, new[] { "Vintage", "Thrift", "Secondhand" }, new[] { "western", "fat", "round" }, "Old is gold", "Retro finds"),
            [Trade.Supermarket] = T(Display.Food, "Supermarket", 0, new[] { "Market", "Foods", "Supermarket" }, new[] { "block", "sans", "slab" }, "Low prices every day", "Open 7 days"),
            [Trade.Petrol] = T(Display.General, "Gas station", 0, new[] { "Gas", "Fuel", "Service" }, new[] { "block", "tall" }, "Fill up here"),
            [Trade.Clinic] = T(Display.General, "Clinic", 0, new[] { "Clinic" }, new[] { "sans" }, "Walk-in care"),
            [Trade.FireStation] = T(Display.General, "Fire station", 0, new[] { "Fire Dept" }, new[] { "slab", "serif" }, "Fire safety first"),
            [Trade.School] = T(Display.General, "School", 0, new[] { "School" }, new[] { "serif", "sans" }, "Go team!"),
            [Trade.TownHall] = T(Display.General, "Town hall", 0, new[] { "Town Hall" }, new[] { "serif" }, "Vote!"),
            [Trade.Garage] = T(Display.General, "Garage", 0, new[] { "Garage", "Repairs", "Auto" }, new[] { "slab", "block", "tall" }, "Repairs & tyres", "Oil changes"),
        };

        static readonly string[] ADJECTIVES =
        {
            "Golden", "Blue Door", "Corner", "Little", "Old Town", "Copper", "Maple", "Sunny", "Lucky", "Velvet", "Main Street",
            "Porch", "Lantern", "Red Barn", "Silver", "Hometown", "Bluebird", "Juniper", "Willow", "Bright", "Honey", "Market Street",
        };
        static readonly string[] SUFFIXES = { "Co.", "& Sons", "& Daughters", "Emporium", "Works", "House", "Depot", "Shop" };

        /// <summary>The palettes: board colours, each with the ink that reads on it (0xRRGGBB pairs).</summary>
        static readonly Dictionary<SignPalette, (int board, int ink)[]> PALETTES = new Dictionary<SignPalette, (int, int)[]>
        {
            [SignPalette.Heritage] = new[] { (0x1f3b2d, 0xf2e3c2), (0x6b1f24, 0xf6e7c8), (0x14304f, 0xf0dca8), (0x2b2b2b, 0xe8c66a), (0xf2e3c2, 0x3a2416), (0x5a3d1e, 0xf3e1b6), (0x3f4f2a, 0xf4ecd0) },
            [SignPalette.Pastel] = new[] { (0xf7c8c8, 0x5b2a3a), (0xbfe3d6, 0x1f4d4a), (0xfde4a8, 0x5a3e10), (0xc9d7f2, 0x22325a), (0xe8d2f4, 0x4a2a5e), (0xfafafa, 0x2f6f8f), (0x9fd4c9, 0x183f3a) },
            [SignPalette.Neon] = new[] { (0x111318, 0xff4f9a), (0x0e1a2b, 0x43e8ff), (0x1a1022, 0xffd84a), (0x101a12, 0x6cff8b), (0xff3d6e, 0xffffff), (0x2a1fd1, 0xfff35a), (0x161616, 0xff8a3d) },
        };
        static readonly int[] TRIMS = { 0xd8b25a, 0xf2f2f2, 0x2a2a2a, 0xc0392b, 0x2e86ab };

        /// <summary>A town's palette family and its five faces (out of FONTS), from its seed.</summary>
        public static (SignPalette palette, int[] faces) TownKit(string townSeed)
        {
            var rng = new Rng($"{townSeed}::signs");
            var palette = (SignPalette)(int)(rng.Next() * 3);
            // Always the town's own sans (Inter) and one script; three more of the rest.
            var rest = new List<int>();
            for (int i = 1; i < FONTS.Length; i++) rest.Add(i);
            var faces = new List<int> { 0 };
            int script = rng.Chance(0.5) ? 3 : 4;
            faces.Add(script);
            rest.Remove(3);
            rest.Remove(4);
            while (faces.Count < 5)
            {
                int k = (int)(rng.Next() * rest.Count);
                faces.Add(rest[k]);
                rest.RemoveAt(k);
            }
            return (palette, faces.ToArray());
        }

        /// <summary>The trade a building of `kind` has: its own for a civic building, else one picked by `rng` (weighted).</summary>
        static Trade? TradeOf(BuildingKind kind, Rng rng)
        {
            switch (kind)
            {
                case BuildingKind.Supermarket: return Trade.Supermarket;
                case BuildingKind.PetrolStation: return Trade.Petrol;
                case BuildingKind.Clinic: return Trade.Clinic;
                case BuildingKind.FireStation: return Trade.FireStation;
                case BuildingKind.School: return Trade.School;
                case BuildingKind.Hall: return Trade.TownHall;
                case BuildingKind.Workshop: return Trade.Garage;
                case BuildingKind.Shop: break;
                default: return null;
            }
            double total = 0;
            foreach (var kv in TRADES) total += kv.Value.weight;
            double pick = rng.Next() * total;
            foreach (var kv in TRADES)
            {
                pick -= kv.Value.weight;
                if (kv.Value.weight > 0 && pick < 0) return kv.Key;
            }
            return Trade.Boutique;
        }

        /// <summary>The trades a shop can be (an admin's choice in Manage), with what each is called.</summary>
        public static IEnumerable<(Trade trade, string what)> ShopTrades()
        {
            foreach (var kv in TRADES) if (kv.Value.weight > 0) yield return (kv.Key, kv.Value.what);
        }

        public static string WhatOf(Trade t) => TRADES[t].what;
        public static Display DisplayOf(Trade t) => TRADES[t].display;

        /// <summary>
        /// The shop (or civic building) at building `buildingId` (the model's id), unit `unit` of its front (a row of
        /// shops is several), or null for a house or church. `name` and `trade`: an admin's (Skeleton.buildings).
        /// </summary>
        public static Storefront Of(string townSeed, int buildingId, int unit, BuildingKind kind, string name = null, Trade? trade = null)
        {
            var rng = new Rng($"{townSeed}::shop::{buildingId}::{unit}");
            var t = trade ?? TradeOf(kind, rng);
            if (t == null) return null;
            var info = TRADES[t.Value];
            var (palette, faces) = TownKit(townSeed);
            var f = new Storefront { trade = t.Value, display = info.display, what = info.what };
            string noun = info.nouns[(int)(rng.Next() * info.nouns.Length)];
            string owner = PersonNames.Surname($"{townSeed}::owner::{buildingId}::{unit}");
            bool civic = info.weight == 0 && t != Trade.Garage && t != Trade.Supermarket;
            if (!string.IsNullOrWhiteSpace(name))
            {
                f.name = name.Trim();
                f.named = true;
            }
            else if (civic) f.name = noun;
            else
            {
                double r = rng.Next();
                string adj = ADJECTIVES[(int)(rng.Next() * ADJECTIVES.Length)];
                string other = PersonNames.Surname($"{townSeed}::partner::{buildingId}::{unit}");
                string first = PersonNames.FirstName($"{townSeed}::first::{buildingId}::{unit}");
                string suffix = SUFFIXES[(int)(rng.Next() * SUFFIXES.Length)];
                f.name = r < 0.3 ? $"{owner}'s {noun}"
                    : r < 0.5 ? $"The {adj} {noun}"
                    : r < 0.62 ? $"{owner} & {other}"
                    : r < 0.74 ? $"{adj} {noun}"
                    : r < 0.86 ? $"{first}'s"
                    : $"{owner} {noun} {suffix}";
            }
            // The words on a small sign: the name if it's short, else its telling part.
            f.sign = f.name.Length <= 14 ? f.name : f.name.StartsWith("The ") ? noun : f.name.Contains("'s ") ? f.name.Substring(0, f.name.IndexOf("'s ") + 2) : noun;

            // The style: the trade's leaning among the town's faces, the town's palette.
            var style = new SignStyle();
            var leaning = new List<int>();
            foreach (int face in faces) if (Array.IndexOf(info.faces, FACE[face]) >= 0) leaning.Add(face);
            style.font = leaning.Count > 0 && rng.Chance(0.8) ? leaning[(int)(rng.Next() * leaning.Count)] : faces[(int)(rng.Next() * faces.Length)];
            style.caps = !Script(style.font);
            var colours = PALETTES[palette];
            var (board, ink) = colours[(int)(rng.Next() * colours.Length)];
            if (rng.Chance(0.2)) (board, ink) = (ink, board);
            style.board = board;
            style.ink = ink;
            style.trim = rng.Chance(0.5) ? ink : TRIMS[(int)(rng.Next() * TRIMS.Length)];
            style.shape = (SignShape)(int)(rng.Next() * 8);
            style.edge = (SignEdge)(int)(rng.Next() * 6);
            // Neon towns light up in bulbs and lines more; heritage ones keep to borders and shadows.
            if (palette == SignPalette.Neon && rng.Chance(0.4)) style.edge = rng.Chance(0.5) ? SignEdge.Bulbs : SignEdge.Double;
            if (palette == SignPalette.Heritage && style.edge == SignEdge.Bulbs && rng.Chance(0.6)) style.edge = SignEdge.Border;
            style.mount = civic || rng.Chance(0.45) ? SignMount.Fascia : SignMount.Bracket;
            // A banner or a shield reads poorly as a long fascia: those hang.
            if (style.mount == SignMount.Fascia && (style.shape == SignShape.Banner || style.shape == SignShape.Shield)) style.shape = SignShape.Rect;
            f.style = style;
            f.roof = (RoofFrame)(int)(rng.Next() * 4);
            if (palette == SignPalette.Neon && f.roof == RoofFrame.Wood) f.roof = RoofFrame.Neon;
            f.slogan = info.slogans[(int)(rng.Next() * info.slogans.Length)];
            return f;
        }

        /// <summary>
        /// The board's outline, `w` wide and `h` tall about its middle (u across, v up), counter-clockwise, star-shaped
        /// about the middle (so a fan from it fills it). Its edges round off in `steps` points a corner or curve.
        /// </summary>
        public static List<Vec2> Outline(SignShape shape, double w, double h, int steps = 6)
        {
            double hw = w / 2, hh = h / 2;
            var o = new List<Vec2>();
            void Arc(double cx, double cy, double rx, double ry, double a0, double a1)
            {
                for (int i = 0; i <= steps; i++)
                {
                    double a = a0 + (a1 - a0) * i / steps;
                    o.Add(new Vec2(cx + Math.Cos(a) * rx, cy + Math.Sin(a) * ry));
                }
            }
            double r = Math.Min(hw, hh);
            switch (shape)
            {
                case SignShape.Rounded:
                {
                    double c = r * 0.35;
                    Arc(hw - c, -hh + c, c, c, -Math.PI / 2, 0);
                    Arc(hw - c, hh - c, c, c, 0, Math.PI / 2);
                    Arc(-hw + c, hh - c, c, c, Math.PI / 2, Math.PI);
                    Arc(-hw + c, -hh + c, c, c, Math.PI, Math.PI * 1.5);
                    break;
                }
                case SignShape.Arch:
                {
                    // Square below, a shallow arch over the top.
                    double rise = hh * 0.45;
                    o.Add(new Vec2(-hw, -hh));
                    o.Add(new Vec2(hw, -hh));
                    Arc(0, hh - rise, hw, rise, 0, Math.PI);
                    break;
                }
                case SignShape.Notched:
                {
                    double c = r * 0.3;
                    o.Add(new Vec2(-hw + c, -hh)); o.Add(new Vec2(hw - c, -hh)); o.Add(new Vec2(hw, -hh + c)); o.Add(new Vec2(hw, hh - c));
                    o.Add(new Vec2(hw - c, hh)); o.Add(new Vec2(-hw + c, hh)); o.Add(new Vec2(-hw, hh - c)); o.Add(new Vec2(-hw, -hh + c));
                    break;
                }
                case SignShape.Oval:
                    for (int i = 0; i < steps * 4; i++)
                    {
                        double a = Math.PI * 2 * i / (steps * 4);
                        o.Add(new Vec2(Math.Cos(a) * hw, Math.Sin(a) * hh));
                    }
                    break;
                case SignShape.Banner:
                {
                    // A swallowtail at each end.
                    double cut = Math.Min(hw * 0.18, hh * 0.9);
                    o.Add(new Vec2(-hw, -hh)); o.Add(new Vec2(hw, -hh)); o.Add(new Vec2(hw - cut, 0));
                    o.Add(new Vec2(hw, hh)); o.Add(new Vec2(-hw, hh)); o.Add(new Vec2(-hw + cut, 0));
                    break;
                }
                case SignShape.Shield:
                    // Flat across the top, straight down the sides, rounding to a point at the bottom.
                    for (int i = 0; i <= steps; i++)
                    {
                        double a = Math.PI + Math.PI * i / steps;
                        o.Add(new Vec2(Math.Cos(a) * hw, -hh * 0.1 + Math.Sin(a) * hh * 0.9));
                    }
                    o.Add(new Vec2(hw, hh));
                    o.Add(new Vec2(-hw, hh));
                    break;
                case SignShape.Pill:
                    Arc(hw - hh, 0, hh, hh, -Math.PI / 2, Math.PI / 2);
                    Arc(-hw + hh, 0, hh, hh, Math.PI / 2, Math.PI * 1.5);
                    break;
                default:
                    o.Add(new Vec2(-hw, -hh)); o.Add(new Vec2(hw, -hh)); o.Add(new Vec2(hw, hh)); o.Add(new Vec2(-hw, hh));
                    break;
            }
            return o;
        }

        /// <summary>The outline grown (or shrunk, `by` &lt; 0) about the middle: an inset border, a shadow, a scalloped rim's base.</summary>
        public static List<Vec2> Grow(List<Vec2> outline, double w, double h, double by)
        {
            double sx = (w + 2 * by) / w, sy = (h + 2 * by) / h;
            var o = new List<Vec2>(outline.Count);
            foreach (var p in outline) o.Add(new Vec2(p.x * sx, p.y * sy));
            return o;
        }

        /// <summary>Points `spacing` apart round the outline: a scalloped rim's bumps, a marquee's bulbs.</summary>
        public static List<Vec2> Along(List<Vec2> outline, double spacing)
        {
            var o = new List<Vec2>();
            double carry = 0;
            for (int i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                double len = Numbers.Hypot(b.x - a.x, b.y - a.y);
                double t = carry;
                while (t < len)
                {
                    o.Add(new Vec2(a.x + (b.x - a.x) * t / len, a.y + (b.y - a.y) * t / len));
                    t += spacing;
                }
                carry = t - len;
            }
            return o;
        }
    }
}

// The model catalog (which Kenney and RG Poly models the town uses, by name).
// Names are paths under Models/ without the .glb. Models/ holds every model of
// each kit (the Asset Browser shows them all); only those named here are built
// into the library and drawn. Left out: the pieces made for tile-by-tile
// building (cliffs, ground, river and path tiles, bridges, walls, floors,
// stairs), the commercial kit's low-detail copies, car parts, karts and
// wall-mounted furniture.

using System.Collections.Generic;
using System.Linq;
using Porchlight.Core;
using Porchlight.Model;

namespace Porchlight.Explore
{
    public static class Catalog
    {
        static string[] Range(string letters, System.Func<char, string> f) => letters.Select(f).ToArray();

        public static readonly string[] HOUSES = Range("abcdefghijklmnopqrstu", c => $"suburban/building-type-{c}");
        public static readonly string[] SHOPS = Range("abcdefghijklmn", c => $"commercial/building-{c}");
        public static readonly string[] TOWERS = Range("abcde", c => $"commercial/building-skyscraper-{c}");
        /// <summary>Factories and warehouses (City Kit Industrial), for workshops.</summary>
        public static readonly string[] INDUSTRIAL = Range("abcdefghijklmnopqrst", c => $"industrial/building-{c}");

        /// <summary>Boats (Kenney's Watercraft Kit): moored at the docks, and sailing the lakes.</summary>
        public static readonly string[] BOATS = new[]
        {
            "boat-row-small", "boat-row-large", "boat-sail-a", "boat-sail-b", "boat-fishing-small",
            "boat-speed-a", "boat-speed-c", "boat-speed-e", "boat-speed-g", "boat-tug-a",
        }.Select(b => $"boats/{b}").ToArray();
        /// <summary>The boats with a motor or a sail, which go out on the lakes by themselves (indices into BOATS).</summary>
        static readonly int[] SAILING = { 2, 3, 4, 5, 6, 7, 8, 9 };
        /// <summary>Boat models are drawn at one scale (tiles per model unit), so they keep their sizes.</summary>
        public const double BOAT_SCALE = 0.38;

        /// <summary>
        /// Planes (from Poly Pizza, CC BY 3.0: see Models/planes/License.txt), parked at the
        /// airport. Each with the turn (degrees about the vertical) that points its nose
        /// down +z as the cars' are, its length (tiles) and how often it turns up.
        /// </summary>
        static readonly (string name, float yaw, double length, double weight)[] PLANE_TABLE =
        {
            ("prop-small", 180, 2.0, 3),
            ("biplane-b", 90, 1.9, 2),
            ("biplane-c", 180, 1.8, 2),
            ("prop-warbird", 0, 2.0, 1),
            ("jet-private", 0, 2.4, 2),
            ("airliner-a", 0, 3.2, 1),
            ("airliner-d", 90, 3.0, 1.5),
            ("airliner-f", 0, 2.6, 1.5),
            ("airliner-g", 0, 3.2, 1),
            // Santa's sleigh and its nine reindeer (Tools~/christmas): never parked at the airport, only
            // flown on a mission (your_plane). Drawn to the town's scale: the sleigh and its whole team
            // a little longer than a car, a reindeer shorter than a person, and the sleigh's seat wide
            // enough for Santa himself (you, the town's Santa, sit in it).
            ("santa-sleigh", 0, SLEIGH_LENGTH, 0),
        };
        public static readonly string[] PLANES = PLANE_TABLE.Select(p => $"planes/{p.name}").ToArray();

        /// <summary>Santa's sleigh behind his nine reindeer: a plane, flown on a mission (your_plane).</summary>
        public const string SLEIGH = "planes/santa-sleigh";
        /// <summary>How long the sleigh and its team are drawn (tiles), and how long the model is (its own units, as Tools~/christmas prints it).</summary>
        public const double SLEIGH_LENGTH = 1.6, SLEIGH_MODEL_LENGTH = 6.065;
        /// <summary>Tiles to the sleigh model's unit.</summary>
        public const double SLEIGH_SCALE = SLEIGH_LENGTH / SLEIGH_MODEL_LENGTH;
        /// <summary>
        /// Where Santa sits in the sleigh: this far behind the middle of the model (the team runs out ahead of
        /// him), and how high his seat's top is over the bottom of the model (tiles).
        /// </summary>
        public const double SLEIGH_SEAT = 2.432 * SLEIGH_SCALE, SLEIGH_SEAT_HEIGHT = 0.716 * SLEIGH_SCALE;
        /// <summary>
        /// The sleigh (as a Vehicle: where it is, what it turns about) is Santa in his seat, as a plane is its
        /// cockpit: its model's middle is drawn this far ahead of that (tiles), out among the team, so it turns and
        /// banks about him and the reindeer swing round ahead of him as a plane's nose does.
        /// </summary>
        public const double SLEIGH_AHEAD = SLEIGH_SEAT;
        /// <summary>How far the model reaches behind Santa's seat (the back of the sleigh), and ahead of it (Rudolph's nose), tiles.</summary>
        public const double SLEIGH_TAIL = SLEIGH_LENGTH / 2 - SLEIGH_AHEAD, SLEIGH_NOSE = SLEIGH_LENGTH / 2 + SLEIGH_AHEAD;
        /// <summary>
        /// The sleigh's runners (tiles): how high their undersides are over the bottom of the model (the
        /// reindeer's hooves), how far out to each side, and from how far behind the middle to how far.
        /// </summary>
        public const double SLEIGH_RUNNER_LOW = 0.096 * SLEIGH_SCALE, SLEIGH_RUNNER_GAUGE = 0.3 * SLEIGH_SCALE,
            SLEIGH_RUNNER_FROM = 1.722 * SLEIGH_SCALE, SLEIGH_RUNNER_TO = 3.022 * SLEIGH_SCALE;

        /// <summary>
        /// Every vehicle model, by index: the cars, then the boats and planes. The index
        /// goes over the wire (the server takes up to 254), so new models go on the end.
        /// </summary>
        public static readonly string[] CARS = new[]
        {
            "sedan", "hatchback-sports", "suv", "van", "taxi", "delivery", "truck", "police",
            "sedan-sports", "suv-luxury", "ambulance", "firetruck", "garbage-truck", "delivery-flat", "truck-flat",
            "tractor", "tractor-police", "tractor-shovel", "race", "race-future",
        }.Select(c => $"cars/{c}").Concat(BOATS).Concat(PLANES).ToArray();
        /// <summary>How often each car model turns up (police, trucks and the odd ones out are rare).</summary>
        public static readonly double[] CAR_WEIGHTS = { 5, 3, 4, 2, 1, 1, 1, 0.4, 2, 2, 0.3, 0.3, 0.5, 0.6, 0.6, 0.3, 0.1, 0.3, 0.2, 0.2 };
        /// <summary>How many of CARS are cars (the garage's choice): those before the boats.</summary>
        public static int CarCount => CAR_WEIGHTS.Length;
        /// <summary>The everyday cars (indices into CARS) that park along the streets.</summary>
        public static readonly int[] PARKED = { 0, 1, 2, 3, 4, 5, 8, 9 };

        /// <summary>Townsfolk and players: RG Poly's Cartoon City people, one shared skeleton.</summary>
        public static readonly string[] CHARACTERS = new[]
        {
            "character-1-2-2", "character-2-1-3", "character-3-2-3", "character-4-1-1", "character-5-2-3", "character-5-3-1",
            "character-6-2-2", "character-8-3-1", "character-9-3-4", "character-9-5-7", "character-10-4-3", "character-11-3-1",
            "character-b-1", "policeman-a-4-1",
        }.Select(n => $"people/{n}").ToArray();

        /// <summary>
        /// The firefighter: the policeman in bunker gear, with a helmet and an air tank
        /// (Editor/Firefighter.cs dresses him). Not one of the town's people: a mission
        /// makes you one, and finishing it unlocks him.
        /// </summary>
        public const string FIREFIGHTER = "people/firefighter";
        /// <summary>The character the firefighter is made from.</summary>
        public const string FIREFIGHTER_FROM = "people/policeman-a-4-1";
        /// <summary>The fire engine, which the firefighter unlock adds to the car box.</summary>
        public const string FIRETRUCK = "cars/firetruck";

        /// <summary>
        /// Santa (Tools~/christmas: made on the people's own armature, so their clips play on him). Not one of
        /// the town's people either: a mission makes you him.
        /// </summary>
        public const string SANTA = "people/santa";

        /// <summary>Everyone the library builds: the characters, the firefighter and Santa.</summary>
        public static IEnumerable<string> PEOPLE => CHARACTERS.Append(FIREFIGHTER).Append(SANTA);

        public const string PEOPLE_CLIPS = "people/animations";

        /// <summary>
        /// Animals: the zoo's, and anyone a mission makes one of (look). Each is made
        /// and moved at run time (Rendering/Creatures.cs); with how tall it stands
        /// (tiles) and how fast it ambles about its pen (tiles a second).
        /// </summary>
        static readonly (string name, double height, double pace)[] ANIMAL_TABLE =
        {
            ("penguin", 0.24, 0.35),
            ("lion", 0.34, 0.45),
            ("tiger", 0.34, 0.5),
            ("elephant", 0.62, 0.3),
            ("giraffe", 0.8, 0.35),
            ("panda", 0.32, 0.25),
            ("polar", 0.36, 0.35),
            ("monkey", 0.26, 0.55),
            ("koala", 0.22, 0.2),
            ("parrot", 0.18, 0.4),
        };
        public static readonly string[] ANIMALS = ANIMAL_TABLE.Select(a => $"animals/animal-{a.name}").ToArray();

        public static bool IsAnimal(string look) => System.Array.IndexOf(ANIMALS, look) >= 0;

        /// <summary>How tall an animal stands (tiles), or 0 for anything else.</summary>
        public static double AnimalHeight(string look)
        {
            int i = System.Array.IndexOf(ANIMALS, look);
            return i < 0 ? 0 : ANIMAL_TABLE[i].height;
        }

        /// <summary>How fast an animal ambles about its pen (tiles a second).</summary>
        public static double AnimalPace(string look)
        {
            int i = System.Array.IndexOf(ANIMALS, look);
            return i < 0 ? 0 : ANIMAL_TABLE[i].pace;
        }

        /// <summary>An animal's name as the character menu says it ("Polar bear").</summary>
        public static string AnimalName(string look)
        {
            int i = System.Array.IndexOf(ANIMALS, look);
            if (i < 0) return look;
            string n = ANIMAL_TABLE[i].name == "polar" ? "polar bear" : ANIMAL_TABLE[i].name;
            return char.ToUpper(n[0]) + n.Substring(1);
        }

        /// <summary>Anything a person or animal can look like: a character or an animal.</summary>
        public static bool IsLook(string look) => IsCharacter(look) || IsAnimal(look);

        /// <summary>
        /// What a character can unlock (a mission's unlock; the server keeps them): `animals`,
        /// to be one of the zoo's animals (the character menu offers them after the people);
        /// `firefighter`, to be the firefighter, and to have the fire engine in the car box;
        /// `sprint`, to sprint faster on foot (Marathon Runner); `feast`, Thanksgiving dinner on every
        /// house's dining table (Turkey run); `christmas`, a Christmas tree with presents under it in most
        /// houses (Deliver the Presents); `wheels`, skateboards and bikes to ride (the ride box) and the skate park's gate
        /// open to you (Drop in).
        /// </summary>
        public static readonly string[] UNLOCKS = { "animals", "firefighter", "sprint", "feast", "christmas", "train", "wheels" };

        /// <summary>The car models the car box offers with these unlocks (indices into CARS): every car, the fire engine once unlocked.</summary>
        public static int[] GarageCars(ICollection<string> unlocks) =>
            Enumerable.Range(0, CarCount).Where(i => CARS[i] != FIRETRUCK || unlocks.Contains("firefighter")).ToArray();

        static string[] Nature(params string[] names) => names.Select(n => $"nature/{n}").ToArray();

        /// <summary>Broadleaf trees, green: in town and out.</summary>
        public static readonly string[] TREES = Nature(
            "tree_default", "tree_oak", "tree_detailed", "tree_fat", "tree_simple", "tree_small", "tree_tall", "tree_thin", "tree_blocks", "tree_plateau",
            "tree_default_dark", "tree_oak_dark", "tree_detailed_dark", "tree_fat_darkh", "tree_simple_dark", "tree_small_dark", "tree_tall_dark",
            "tree_thin_dark", "tree_blocks_dark", "tree_plateau_dark").Concat(new[] { "suburban/tree-large", "suburban/tree-small" }).ToArray();
        /// <summary>The same trees turning: a few among the green ones.</summary>
        public static readonly string[] FALL_TREES = Nature(
            "tree_default_fall", "tree_oak_fall", "tree_detailed_fall", "tree_fat_fall", "tree_simple_fall", "tree_small_fall", "tree_tall_fall",
            "tree_thin_fall", "tree_blocks_fall", "tree_plateau_fall", "tree_cone_fall");
        /// <summary>Pines and firs: out of town only.</summary>
        public static readonly string[] PINES = Nature(
            "tree_pineRoundA", "tree_pineRoundB", "tree_pineRoundC", "tree_pineRoundD", "tree_pineRoundE", "tree_pineRoundF",
            "tree_pineDefaultA", "tree_pineDefaultB", "tree_pineGroundA", "tree_pineGroundB",
            "tree_pineSmallA", "tree_pineSmallB", "tree_pineSmallC", "tree_pineSmallD",
            "tree_pineTallA", "tree_pineTallB", "tree_pineTallC", "tree_pineTallD",
            "tree_pineTallA_detailed", "tree_pineTallB_detailed", "tree_pineTallC_detailed", "tree_pineTallD_detailed",
            "tree_cone", "tree_cone_dark");
        /// <summary>On sand.</summary>
        public static readonly string[] PALMS = Nature("tree_palm", "tree_palmBend", "tree_palmShort", "tree_palmTall", "tree_palmDetailedShort", "tree_palmDetailedTall");
        public static readonly string[] BUSHES = Nature(
            "plant_bush", "plant_bushLarge", "plant_bushSmall", "plant_bushDetailed", "plant_bushTriangle", "plant_bushLargeTriangle",
            "grass", "grass_large", "grass_leafs", "grass_leafsLarge", "plant_flatShort", "plant_flatTall");
        public static readonly string[] FLOWERS = Nature(
            "flower_redA", "flower_redB", "flower_redC", "flower_purpleA", "flower_purpleB", "flower_purpleC", "flower_yellowA", "flower_yellowB", "flower_yellowC");
        public static readonly string[] CROPS = Nature(
            "crop_carrot", "crop_pumpkin", "crop_turnip", "crop_melon", "crops_cornStageA", "crops_cornStageB", "crops_cornStageC", "crops_cornStageD",
            "crops_leafsStageA", "crops_leafsStageB", "crops_wheatStageA", "crops_wheatStageB", "crops_bambooStageA", "crops_bambooStageB");
        /// <summary>Small rocks and stones (rocky ground, sand, the woods' floor).</summary>
        public static readonly string[] ROCKS = Nature("ABCDEFGHI".Select(c => $"rock_small{c}")
            .Concat("ABC".Select(c => $"rock_smallFlat{c}")).Concat("AB".Select(c => $"rock_smallTop{c}"))
            .Concat("ABCDEFGHI".Select(c => $"stone_small{c}")).Concat("ABC".Select(c => $"stone_smallFlat{c}")).Concat("AB".Select(c => $"stone_smallTop{c}")).ToArray());
        /// <summary>Boulders and standing rocks (rocky ground).</summary>
        public static readonly string[] BOULDERS = Nature("ABCDEF".Select(c => $"rock_large{c}").Concat("ABCDEFGHIJ".Select(c => $"rock_tall{c}"))
            .Concat("ABCDEF".Select(c => $"stone_large{c}")).Concat("ABCDEFGHIJ".Select(c => $"stone_tall{c}")).ToArray());
        /// <summary>The woods' floor out of town: mushrooms, stumps and fallen logs.</summary>
        public static readonly string[] WILDS = Nature(
            "mushroom_red", "mushroom_redGroup", "mushroom_redTall", "mushroom_tan", "mushroom_tanGroup", "mushroom_tanTall",
            "stump_old", "stump_oldTall", "stump_round", "stump_roundDetailed", "stump_square", "stump_squareDetailed", "stump_squareDetailedWide",
            "log", "log_large", "log_stackLarge");
        /// <summary>Campsites out of town: a tent, and a fire beside it.</summary>
        public static readonly string[] TENTS = Nature("tent_detailedClosed", "tent_detailedOpen", "tent_smallClosed", "tent_smallOpen");
        public static readonly string[] CAMPFIRES = Nature("campfire_bricks", "campfire_logs", "campfire_planks", "campfire_stones");
        /// <summary>Community gardens' odds and ends.</summary>
        public static readonly string[] GARDEN_EXTRAS = Nature("log_stack", "log_stackLarge", "pot_large", "pot_small");
        /// <summary>Plazas: statues, and café parasols.</summary>
        public static readonly string[] STATUES = Nature("statue_block", "statue_column", "statue_columnDamaged", "statue_head", "statue_obelisk", "statue_ring");
        public static readonly string[] PARASOLS = { "commercial/detail-parasol-a", "commercial/detail-parasol-b" };

        /// <summary>Every furniture model a room plan may use.</summary>
        public static readonly string[] FURNITURE =
        {
            "table", "tableRound", "tableCloth", "tableCross", "tableCrossCloth", "tableGlass",
            "tableCoffee", "tableCoffeeGlass", "tableCoffeeSquare", "tableCoffeeGlassSquare",
            "chair", "chairCushion", "chairModernCushion", "chairModernFrameCushion", "chairRounded", "chairDesk",
            "desk", "deskCorner", "computerScreen", "computerKeyboard", "laptop",
            "kitchenBar", "kitchenBarEnd", "kitchenCabinet", "kitchenCabinetDrawer", "kitchenSink",
            "kitchenFridge", "kitchenFridgeLarge", "kitchenFridgeSmall", "kitchenFridgeBuiltIn", "kitchenStove", "kitchenStoveElectric",
            "kitchenMicrowave", "kitchenCoffeeMachine", "kitchenBlender", "toaster", "washer", "dryer", "washerDryerStacked",
            "loungeSofa", "loungeSofaLong", "loungeDesignSofa", "loungeChair", "loungeChairRelax", "loungeDesignChair",
            "bookcaseOpen", "bookcaseOpenLow", "bookcaseClosed", "bookcaseClosedDoors", "bookcaseClosedWide", "books",
            "pottedPlant", "plantSmall1", "plantSmall2", "plantSmall3", "lampRoundFloor", "lampSquareFloor",
            "rugRectangle", "rugRound", "rugRounded", "rugSquare", "rugDoormat",
            "cardboardBoxClosed", "cardboardBoxOpen", "bench", "benchCushion", "benchCushionLow", "stoolBar", "stoolBarSquare",
            "trashcan", "radio", "speaker", "coatRackStanding", "cabinetTelevision", "cabinetTelevisionDoors",
            "televisionModern", "televisionVintage", "bear",
            // What shops show in their windows and keep inside, by display (Tools~/storefronts/displays.py).
            "displayMannequin", "displayClothesRack", "displayBreadShelf", "displayCakeTable", "displayProduceCrates",
            "displayTvWall", "displayGadgetTable", "displayEasel", "displayPlinth", "displayBookTable",
            "displayCafeTable", "displayMenuBoard", "displayGoodsShelf", "displayDeckRack", "displayBike",
        };

        public static readonly string[] FURNISHINGS = FURNITURE.Select(n => $"furniture/{n}").ToArray();
        public static readonly string[] PROPS = { "suburban/planter", "suburban/fence", "commercial/detail-awning" };
        /// <summary>Wheelie bins (Tools~/bins: body, lid on its hinge, wheels, handle, emblem): missions put them out by the kerb.</summary>
        public static readonly string[] BINS = { "props/wheelie-bin-trash", "props/wheelie-bin-recycle" };
        /// <summary>A frozen turkey in its netting (Tools~/thanksgiving): the turkey mission piles them in the back of your truck.</summary>
        public const string FROZEN_TURKEY = "props/frozen-turkey";
        /// <summary>
        /// Christmas (Tools~/christmas): a decorated tree in its pot, and a wrapped present. The presents mission
        /// stands a tree in each house you call at (tree) and you put a present under it.
        /// </summary>
        public static readonly string[] CHRISTMAS = { "props/christmas-tree", "props/present" };
        /// <summary>The junctions' traffic signals and stop signs (Tools~/streets/signals.py), placed by Rendering/Signage.cs.</summary>
        public const string TRAFFIC_SIGNAL = "props/traffic-signal", STOP_SIGN = "props/stop-sign";
        /// <summary>The street lamps' post, arm and lantern (Tools~/streets/signals.py), stood along the sidewalks by Rendering/WorldParts.cs.</summary>
        public const string STREET_LIGHT = "props/street-light";
        /// <summary>
        /// The streets' and yards' furniture (Tools~/streets/furniture.py, in metres, each centred on its footprint and
        /// facing +z): fire hydrants along the kerbs, a mailbox at the foot of a front path, and what edges a front yard
        /// (Rendering/Streetscape.cs). The edges are 2 m long along x, stretched to fit.
        /// </summary>
        public const string HYDRANT = "props/hydrant";
        public static readonly string[] MAILBOXES = { "props/mailbox-a", "props/mailbox-b", "props/mailbox-c" };
        public static readonly string[] FRONT_EDGES =
        {
            "props/fence-picket", "props/hedge", "props/hedge-flowering", "props/wall-brick", "props/wall-stone", "props/fence-railing", "props/flower-box",
        };
        /// <summary>A front path's stepping stones (Kenney's), and the shrubs along a house's front.</summary>
        public const string FRONT_PATH = "suburban/path-stones-long";
        public static readonly string[] SHRUBS = Nature("plant_bush", "plant_bushSmall", "plant_bushDetailed", "plant_bushLarge", "plant_bushTriangle");
        /// <summary>
        /// The skyline's dressing (Rendering/Skyline.cs): flagpoles, a shop's hanging sign, rooftop billboards and air
        /// conditioners (furniture.py), Kenney's rooftop tank, and the kit-textured add-ons (Tools~/streets/architecture.py,
        /// saved beside each kit's models as pl-*): a corner turret's body and cap for a house, a steeple's body and
        /// belfry for a church or hall, and a cupola. The bodies are 1 m each way, stretched from the ground up.
        /// </summary>
        public const string FLAGPOLE = "props/flagpole", SIGN_BRACKET = "props/sign-bracket", BILLBOARD = "props/billboard", ROOFTOP_AC = "props/rooftop-ac";
        public const string ROOFTOP_TANK = "industrial/detail-tank";
        public const string TURRET_SHAFT = "suburban/pl-turret-shaft", TURRET_CAP = "suburban/pl-turret-cap";
        public const string STEEPLE_SHAFT = "commercial/pl-steeple-shaft", STEEPLE_TOP = "commercial/pl-steeple-top", CUPOLA = "commercial/pl-cupola";
        /// <summary>The yards' sheds (architecture.py), kit-textured, so each takes a colour variation.</summary>
        public static readonly string[] SHEDS = { "suburban/pl-shed-a", "suburban/pl-shed-b" };
        /// <summary>The plaza's fountain, and a park's pond with Kenney's lily pads on it (furniture.py; Rendering/Streetscape.cs).</summary>
        public const string FOUNTAIN = "props/fountain", POND = "props/pond";
        public static readonly string[] LILIES = Nature("lily_large", "lily_small");

        /// <summary>Every model the streets' and skyline's dressing uses.</summary>
        public static IEnumerable<string> DRESSING =>
            new[] { HYDRANT, FRONT_PATH, FLAGPOLE, SIGN_BRACKET, BILLBOARD, ROOFTOP_AC, ROOFTOP_TANK, TURRET_SHAFT, TURRET_CAP, STEEPLE_SHAFT, STEEPLE_TOP, CUPOLA, FOUNTAIN, POND }
                .Concat(MAILBOXES).Concat(FRONT_EDGES).Concat(SHRUBS).Concat(SHEDS).Concat(LILIES);

        /// <summary>
        /// The Thanksgiving feast (Tools~/thanksgiving), set on every house's dining table once the
        /// turkey mission's done (the `feast` unlock): the roast turkey on its platter first, then the bowls and the pie.
        /// </summary>
        public static readonly string[] FEAST = { "props/roast-turkey", "props/bowl-mash", "props/bowl-cranberry", "props/bowl-beans", "props/bowl-stuffing", "props/pumpkin-pie" };

        /// <summary>
        /// The parks' kit (Explore/Parks.cs; the models from Tools~/park/park.py, in metres, each centred on its
        /// footprint), in ParkKit's order: a bench, a picnic table, the playground's slide, swings, climbing frame,
        /// seesaw and spinner, and a bin. Each model's front (where a bench's sitters look, where a slide runs down to)
        /// faces +z. The swings' seats ("seat-1", "seat-2"), the seesaw's beam ("beam") and the spinner's deck ("deck")
        /// are nodes of their own, with their origins where they turn. Optional: the library builds those whose files are there, and the town draws a
        /// stand-in (ParkStandIn) or nothing for the rest.
        /// </summary>
        public static readonly string[] PARK_KIT =
        {
            "props/park-bench", "props/picnic-table", "props/slide", "props/swings", "props/climbing-frame", "props/seesaw", "props/spinner", "props/park-bin",
        };

        /// <summary>A park piece's model.</summary>
        public static string ParkModel(ParkKit k) => PARK_KIT[(int)k];

        /// <summary>What's drawn for a park piece while its own model isn't there: the room plans' bench and bin, or nothing.</summary>
        public static string ParkStandIn(ParkKit k) => k == ParkKit.Bench ? "furniture/bench" : k == ParkKit.Bin ? "furniture/trashcan" : null;

        /// <summary>
        /// Skateboards and bikes (Tools~/rides: built to the people's size, with the nodes Rendering/WheelsRig.cs
        /// turns: the wheels, a board's deck for its kickflip, a bike's fork, crank and pedals). Ridden once
        /// `wheels` is unlocked (Drop in); the skate shop lends you one before that.
        /// </summary>
        public static readonly string[] RIDES =
        {
            "rides/skateboard-classic", "rides/skateboard-cruiser", "rides/skateboard-longboard", "rides/skateboard-mini",
            "rides/bike-cruiser", "rides/bike-bmx", "rides/bike-road", "rides/bike-city",
        };
        /// <summary>The skate shop's wall of decks (its window and room).</summary>
        public const string DECK_RACK = "rides/deck-rack";

        public static bool IsRide(string model) => System.Array.IndexOf(RIDES, model) >= 0;
        public static bool IsBoard(string model) => IsRide(model) && model.StartsWith("rides/skateboard-");

        /// <summary>A ride's name as the ride box says it ("Bike bmx" as "BMX bike", "Skateboard classic" as "Classic skateboard").</summary>
        public static string RideName(string model)
        {
            string n = model.Substring(model.LastIndexOf('/') + 1);
            return n switch
            {
                "skateboard-classic" => "Classic skateboard",
                "skateboard-cruiser" => "Cruiser board",
                "skateboard-longboard" => "Longboard",
                "skateboard-mini" => "Mini board",
                "bike-cruiser" => "Beach cruiser",
                "bike-bmx" => "BMX bike",
                "bike-road" => "Road bike",
                "bike-city" => "City bike",
                _ => n,
            };
        }

        /// <summary>The rides you can choose with these unlocks: all of them once `wheels` is unlocked, none before.</summary>
        public static string[] GarageRides(ICollection<string> unlocks) => unlocks.Contains("wheels") ? RIDES : new string[0];

        /// <summary>The skate park's pieces (Tools~/skatepark), by RampKind, in its order: drawn a tile to a model unit.</summary>
        public static readonly string[] SKATEPARK =
        {
            "skatepark/quarter-pipe", "skatepark/half-pipe", "skatepark/kicker", "skatepark/bank", "skatepark/funbox", "skatepark/ledge", "skatepark/rail",
            "skatepark/start-hill", "skatepark/rollers", "skatepark/tabletop", "skatepark/double", "skatepark/berm",
            "skatepark/gate", "skatepark/sign", "skatepark/floodlight",
        };

        public static string SkateParkModel(RampKind k) => SKATEPARK[(int)k];

        /// <summary>Models the library builds only if their files are there (the parks' kit, made apart from the code).</summary>
        public static bool IsOptional(string name) => System.Array.IndexOf(PARK_KIT, name) >= 0;

        /// <summary>Every static model the town loads.</summary>
        public static IEnumerable<string> Statics =>
            new[] { HOUSES, SHOPS, TOWERS, INDUSTRIAL, CARS, TREES, FALL_TREES, PINES, PALMS, BUSHES, FLOWERS, CROPS, ROCKS, BOULDERS,
                WILDS, TENTS, CAMPFIRES, GARDEN_EXTRAS, STATUES, PARASOLS, PROPS, BINS, new[] { FROZEN_TURKEY }, FEAST, CHRISTMAS, new[] { TRAFFIC_SIGNAL, STOP_SIGN, STREET_LIGHT }, PARK_KIT, DRESSING, FURNISHINGS, RIDES, new[] { DECK_RACK }, SKATEPARK }.SelectMany(x => x).Distinct();

        /// <summary>Which model families suit each kind of building ("office" is a style, not a blueprint kind).</summary>
        public static string[] KindModels(HouseStyle style) => style switch
        {
            HouseStyle.House => HOUSES,
            HouseStyle.Workshop => INDUSTRIAL.Concat(SHOPS.Take(6)).ToArray(),
            HouseStyle.Shop => SHOPS,
            HouseStyle.Office => SHOPS.Skip(6).Concat(TOWERS).ToArray(),
            HouseStyle.Hall => SHOPS.Skip(8).ToArray(),
            _ => SHOPS.Skip(10).ToArray(),
        };

        /// <summary>Alternative colourmaps each kit ships (roof and facade colours).</summary>
        public static readonly Dictionary<string, string[]> VARIATIONS = new Dictionary<string, string[]>
        {
            ["suburban"] = new[] { "variation-a", "variation-b", "variation-c" },
            ["commercial"] = new[] { "variation-a", "variation-b" },
            ["industrial"] = new[] { "variation-a", "variation-b", "variation-c" },
        };

        public static int VariationCount(string name)
        {
            var kit = name.Split('/')[0];
            return 1 + (VARIATIONS.TryGetValue(kit, out var v) ? v.Length : 0);
        }

        public static VehicleKind KindOf(string name) =>
            name.StartsWith("boats/") ? VehicleKind.Boat : name.StartsWith("planes/") ? VehicleKind.Plane : VehicleKind.Car;

        public static VehicleKind KindOf(int model) => model >= 0 && model < CARS.Length ? KindOf(CARS[model]) : VehicleKind.Car;

        public static bool IsCar(int model) => KindOf(model) == VehicleKind.Car;

        /// <summary>The turn (degrees) that points a vehicle model's nose down +z, as built into the library.</summary>
        public static float YawOf(string name)
        {
            foreach (var p in PLANE_TABLE) if (name == $"planes/{p.name}") return p.yaw;
            return 0;
        }

        /// <summary>How long a plane is drawn (tiles), or 0 for anything else.</summary>
        public static double PlaneLength(string name)
        {
            foreach (var p in PLANE_TABLE) if (name == $"planes/{p.name}") return p.length;
            return 0;
        }

        /// <summary>A boat model (index into CARS); `sailing`: one that goes out by itself, not a rowing boat.</summary>
        public static int PickBoatModel(Rng rng, bool sailing = false)
        {
            int k = sailing ? SAILING[rng.Int(0, SAILING.Length - 1)] : rng.Int(0, BOATS.Length - 1);
            return System.Array.IndexOf(CARS, BOATS[k]);
        }

        /// <summary>A plane model (index into CARS), picked by how common each is.</summary>
        public static int PickPlaneModel(Rng rng)
        {
            double total = PLANE_TABLE.Sum(p => p.weight);
            double r = rng.Next() * total;
            foreach (var p in PLANE_TABLE)
            {
                if (p.weight <= 0) continue;
                r -= p.weight;
                if (r <= 0) return System.Array.IndexOf(CARS, $"planes/{p.name}");
            }
            return System.Array.IndexOf(CARS, PLANES[0]);
        }

        /// <summary>A random look (character model) from a seeded stream.</summary>
        public static string RandomLook(Rng rng) => rng.Pick(CHARACTERS);

        /// <summary>A car model index, picked by how common each model is.</summary>
        public static int PickCarModel(Rng rng)
        {
            double total = 0;
            foreach (var w in CAR_WEIGHTS) total += w;
            double r = rng.Next() * total;
            for (int k = 0; k < CAR_WEIGHTS.Length; k++)
            {
                r -= CAR_WEIGHTS[k];
                if (r <= 0) return k;
            }
            return 0;
        }

        public static bool IsCharacter(string look) => System.Array.IndexOf(CHARACTERS, look) >= 0 || look == FIREFIGHTER || look == SANTA;
    }
}

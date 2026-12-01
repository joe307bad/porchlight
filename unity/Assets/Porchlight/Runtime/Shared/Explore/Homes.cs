// Where people live: a house, or a flat in a block of them (docs/downtowns.md).
// A building is named by a tile of it, not its id: ids are generation order, which
// any change to the generator can renumber; a tile either still has a home on it
// or it doesn't. A flat is its building's tile and its number, 1 to the building's
// flats; a house is its tile and flat 0. Pure.

using System;
using System.Collections.Generic;
using System.Linq;
using Porchlight.Core;
using Porchlight.Model;

namespace Porchlight.Explore
{
    public static class Homes
    {
        /// <summary>How many characters can live in a house (the server's MAX_RESIDENTS).</summary>
        public const int MAX_RESIDENTS = 2;

        /// <summary>The buildings people can live in (houses and blocks of flats): those the town actually builds.</summary>
        public static List<Building> All(TownModel model) => Listed(model, Layout.Build(model)).Select(h => h.building).ToList();

        /// <summary>
        /// The buildings people can live in, with this layout, and the flats in each (0: a house, one home): every
        /// house the town builds, and every block of flats (Layout.Flats), a tower turned to flats among them.
        /// </summary>
        public static List<(Building building, int flats)> Listed(TownModel model, IsoLayout layout)
        {
            var built = new Dictionary<int, House>();
            foreach (var h in layout.houses) built[h.buildingId] = h;
            var o = new List<(Building, int)>();
            foreach (var b in model.buildings)
            {
                if (b.tiles.Count == 0 || !built.TryGetValue(b.id, out var h)) continue;
                if (b.kind != BuildingKind.House && h.style != HouseStyle.Apartment) continue;
                o.Add((b, h.flats > 1 ? h.flats : 0));
            }
            return o;
        }

        /// <summary>Whether this town has a home at this flat (0: a house) of the building on this tile.</summary>
        public static bool Has(TownModel model, int x, int y, int flat)
        {
            foreach (var (b, flats) in Listed(model, Layout.Build(model)))
                if (b.tiles.Any(t => t.x == x && t.y == y)) return HasFlat(flats, flat);
            return false;
        }

        /// <summary>Whether there's a home at this flat of a building with `flats` flats: flat 0 of a house, 1 to `flats` of a block.</summary>
        public static bool HasFlat(int flats, int flat) => flats > 1 ? flat >= 1 && flat <= flats : flat == 0;

        /// <summary>The tile a house is known by.</summary>
        public static TilePos Anchor(Building house) => house.tiles[0];

        /// <summary>The house on this tile, of these; null if there isn't one (any more).</summary>
        public static Building At(IEnumerable<Building> houses, int x, int y) =>
            houses.FirstOrDefault(b => b.tiles.Any(t => t.x == x && t.y == y));

        /// <summary>Just outside a building's front door, and facing out; null if it has no room with a door.</summary>
        public static (Vec2 at, double heading)? Door(IReadOnlyList<Room> rooms, int buildingId)
        {
            foreach (var room in rooms)
            {
                if (room.buildingId != buildingId) continue;
                var doors = Interiors.Doors(room);
                if (doors.Count == 0) continue;
                var door = doors.FirstOrDefault(d => d.side == room.facing);
                if (door.width == 0) door = doors[0];
                return (new Vec2(door.at.x + door.outward.x * 0.35, door.at.y + door.outward.y * 0.35), DetMath.Atan2(door.outward.x, door.outward.y));
            }
            return null;
        }
    }
}

// Where commuters by train leave a town: its life (People.cs) sends those its
// tickets say work in another town (RailCommuters) on foot out through the gate
// its station's by, and takes those coming in through it. Every runner of a town's life (the sim, each game,
// the checks) has to agree on who they are, before any county is laid out (a
// town's life starts with the town), so the gate each public town's station
// is by is kept here by the town's seed, and `Checks rail` holds it to the
// line as it's laid out (CountyRail): change the towns and it says so.

using System.Collections.Generic;

namespace Porchlight.Rail
{
    public static class RailCommute
    {
        /// <summary>The gate (a Side: 0 north, 1 east, 2 south, 3 west) each public town's station is by, by the town's seed.</summary>
        public static readonly Dictionary<string, int> STATION_SIDES = new Dictionary<string, int>
        {
            ["porchlight"] = 1,
            ["lanternport"] = 2,
            ["ember-crossing"] = 1,
            ["juniper-falls"] = 1,
        };

        /// <summary>The gate a town's station is by (-1: it has none: a private town, or one off the line).</summary>
        public static int SideOf(string seed) => seed != null && STATION_SIDES.TryGetValue(seed, out int side) ? side : -1;
    }
}

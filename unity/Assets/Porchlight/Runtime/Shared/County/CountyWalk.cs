// On foot in the county, off the map of the space you're in. Inside another
// space's ground it's that space's to say, once it's built; until then you can
// step a little way in (past where it takes you over), to wait at its edge
// while it's built, as a car does. A station's tracks beside its platform are
// nobody's, built or not. Anywhere else is the open country: its grass, where
// it's level (the hills are the countryside's to draw, not to walk up). So you
// can walk out of a town or a station, along the railway and over the fields
// between, as far as the flat goes. Pure.

using System;
using Porchlight.Core;

namespace Porchlight.County
{
    public static class CountyWalk
    {
        /// <summary>
        /// How far into a space that isn't built yet you can step (tiles): past where it takes you over
        /// (CountyMap.ENTER), so you're held at its edge while it's built, not stopped short of it with nothing said.
        /// </summary>
        public const double WAIT_IN = CountyMap.ENTER + 0.5;

        /// <summary>
        /// Can a walker stand at `w` (world tiles), off the map of the space they're in (`active`)? `ground(s, local)`:
        /// a built space's own say at a point of its (in its terms), or null if it isn't built yet. `terrain`: the
        /// county's hills (null: all level).
        /// </summary>
        public static bool Open(CountyMap map, CountyTerrain terrain, Space active, Vec2 w, Func<Space, Vec2, bool?> ground)
        {
            bool theirs = false;
            foreach (var s in map.spaces)
            {
                if (s == active || !s.Contains(w.x, w.y)) continue;
                var st = map.StationOf(s);
                if (st != null && RoadSpaces.BesidePlatform(st, w)) return false;
                var said = ground(s, s.ToLocal(w));
                if (said == null)
                {
                    if (Depth(s, w) > WAIT_IN) return false;
                }
                else if (!said.Value) return false;
                else theirs = true;
            }
            // A built space's say takes in its hills; the open country's are the county's.
            return theirs || terrain == null || terrain.Level(w.x, w.y);
        }

        /// <summary>How far inside a space's edge a point is (tiles; 0 or less outside it).</summary>
        public static double Depth(Space s, Vec2 w) =>
            Math.Min(Math.Min(w.x - s.x0, s.x0 + s.width - w.x), Math.Min(w.y - s.y0, s.y0 + s.height - w.y));

        /// <summary>A walk mask's say at a point of its space (local tiles): a point on its far edges counts as the last tile.</summary>
        public static bool MaskSays(byte[] open, int width, int height, Vec2 local)
        {
            if (open == null || open.Length < width * height) return false;
            int tx = Math.Max(0, Math.Min(width - 1, (int)Math.Floor(local.x)));
            int ty = Math.Max(0, Math.Min(height - 1, (int)Math.Floor(local.y)));
            return open[ty * width + tx] != 0;
        }
    }
}

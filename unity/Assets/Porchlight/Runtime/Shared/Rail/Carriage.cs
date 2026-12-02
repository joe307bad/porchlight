// A train's carriages as a little world of their own to walk about in, in the
// train's coordinates: u along it from its back to its front, v across it from
// its left to its right (as you face its front). Aboard, your walking, its
// walls and the camera all run in these terms, which never move; each frame the
// train's place on the line turns them into world positions (Train.ToWorld).
// So nothing has to collide with anything moving.
//
// The grid is CARS carriages end to end, a gangway between each, with a step's
// width either side outside the walls: that's where you are while you step
// through an open door, on or off.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;

namespace Porchlight.Rail
{
    public static class Carriage
    {
        public const int CARS = 3;
        /// <summary>A carriage's length and width (tiles: 24 m by 6 m).</summary>
        public const double LENGTH = 6, WIDTH = 1.5;
        /// <summary>Between carriages: a gangway this long.</summary>
        public const double GAP = 0.25;
        /// <summary>The train's length (tiles).</summary>
        public const double TRAIN = CARS * LENGTH + (CARS - 1) * GAP;
        /// <summary>The grid: a step outside the walls either side, and a little either end.</summary>
        public const double MARGIN = 0.75, END = 0.25;
        public const int GRID_W = 19, GRID_H = 3;
        /// <summary>The walls' faces (v), outside and in.</summary>
        public const double LEFT = MARGIN, RIGHT = MARGIN + WIDTH;
        const double WALL = 0.08;
        /// <summary>A door's width, and where the two doors each side of a carriage are (their middles, from the carriage's back end).</summary>
        public const double DOOR = 0.6;
        public static readonly double[] DOORS = { 1.6, 4.4 };
        /// <summary>The gangway through each end wall (its width, across the middle).</summary>
        const double GANGWAY = 0.55;
        /// <summary>Benches along the walls: how deep, and where along each carriage (from its back end).</summary>
        const double BENCH = 0.3;
        static readonly (double a, double b)[] BENCHES = { (0.35, 1.2), (2.0, 4.0), (4.8, 5.65) };
        /// <summary>Out past the wall this far (v) and you've stepped off.</summary>
        public const double STEPPED_OFF = 0.35;
        /// <summary>The middle of the train (u, v).</summary>
        public const double MID_U = END + TRAIN / 2, MID_V = MARGIN + WIDTH / 2;

        /// <summary>Where carriage `c` starts (u).</summary>
        public static double CarStart(int c) => END + c * (LENGTH + GAP);

        /// <summary>Which carriage `u` is in (or the one before the gangway it's on).</summary>
        public static int CarAt(double u) => Math.Max(0, Math.Min(CARS - 1, (int)Math.Floor((u - END) / (LENGTH + GAP))));

        /// <summary>Every door, both sides: its middle (u), which side (-1 left, +1 right), and its gap in the wall.</summary>
        public static IEnumerable<(double u, int side, Rect gap)> Doors()
        {
            for (int c = 0; c < CARS; c++)
                foreach (double d in DOORS)
                {
                    double u = CarStart(c) + d;
                    yield return (u, -1, new Rect(u - DOOR / 2, LEFT - WALL, u + DOOR / 2, LEFT + WALL));
                    yield return (u, +1, new Rect(u - DOOR / 2, RIGHT - WALL, u + DOOR / 2, RIGHT + WALL));
                }
        }

        /// <summary>Every seat: where you sit (u, v) and the way you face (radians, as a walker's heading: 0 along +v).</summary>
        public static List<(double u, double v, double heading)> Seats()
        {
            var o = new List<(double, double, double)>();
            for (int c = 0; c < CARS; c++)
                foreach (var (a, b) in BENCHES)
                    for (double u = CarStart(c) + a + 0.25; u <= CarStart(c) + b - 0.2; u += 0.5)
                    {
                        // Facing across the aisle.
                        o.Add((u, LEFT + BENCH * 0.55, 0));
                        o.Add((u, RIGHT - BENCH * 0.55, Math.PI));
                    }
            return o;
        }

        /// <summary>
        /// The walls, end walls and benches as solids, and a door (shut) in each door's gap: the doors come
        /// in the order Doors() gives them.
        /// </summary>
        public static (Solids solids, List<Solids.Door> doors) Build()
        {
            var rects = new List<Rect>();
            for (int c = 0; c < CARS; c++)
            {
                double c0 = CarStart(c), c1 = c0 + LENGTH;
                foreach (double side in new[] { LEFT, RIGHT })
                {
                    // The side wall, broken at its doors.
                    double from = c0;
                    foreach (double d in DOORS)
                    {
                        rects.Add(new Rect(from, side - WALL, c0 + d - DOOR / 2, side + WALL));
                        from = c0 + d + DOOR / 2;
                    }
                    rects.Add(new Rect(from, side - WALL, c1, side + WALL));
                }
                // End walls: the train's own ends shut, the others with a gangway through.
                foreach (double e in new[] { c0, c1 })
                {
                    bool outer = c == 0 && e == c0 || c == CARS - 1 && e == c1;
                    double x0 = e == c0 ? e : e - WALL * 2, x1 = e == c0 ? e + WALL * 2 : e;
                    if (outer) rects.Add(new Rect(x0, LEFT - WALL, x1, RIGHT + WALL));
                    else
                    {
                        rects.Add(new Rect(x0, LEFT - WALL, x1, MID_V - GANGWAY / 2));
                        rects.Add(new Rect(x0, MID_V + GANGWAY / 2, x1, RIGHT + WALL));
                    }
                }
                foreach (var (a, b) in BENCHES)
                {
                    rects.Add(new Rect(c0 + a, LEFT + WALL, c0 + b, LEFT + BENCH));
                    rects.Add(new Rect(c0 + a, RIGHT - BENCH, c0 + b, RIGHT - WALL));
                }
                // The gangway's sides, across to the next carriage.
                if (c < CARS - 1)
                {
                    rects.Add(new Rect(c1, LEFT - WALL, c1 + GAP, MID_V - GANGWAY / 2));
                    rects.Add(new Rect(c1, MID_V + GANGWAY / 2, c1 + GAP, RIGHT + WALL));
                }
            }
            // Outside the train's ends, nothing to step onto.
            rects.Add(new Rect(0, 0, END, GRID_H));
            rects.Add(new Rect(END + TRAIN, 0, GRID_W, GRID_H));
            var solids = new Solids(rects, GRID_W);
            var doors = new List<Solids.Door>();
            foreach (var (_, _, gap) in Doors()) doors.Add(solids.AddDoor(gap));
            return (solids, doors);
        }

        /// <summary>The walk mask: all of the grid (the solids do the rest).</summary>
        public static byte[] Open()
        {
            var o = new byte[GRID_W * GRID_H];
            for (int i = 0; i < o.Length; i++) o[i] = 1;
            return o;
        }

        /// <summary>Inside the carriages' walls (not out on a step).</summary>
        public static bool Inside(double u, double v) => u > END && u < END + TRAIN && v > LEFT && v < RIGHT;

        /// <summary>Out through a door and off (-1 on the left, +1 the right; 0 still aboard).</summary>
        public static int SteppedOff(double v) => v < LEFT - STEPPED_OFF ? -1 : v > RIGHT + STEPPED_OFF ? 1 : 0;

        /// <summary>Somewhere to stand aboard in the middle of carriage `c` (the aisle).</summary>
        public static Vec2 Aisle(int c) => new Vec2(CarStart(c) + LENGTH / 2, MID_V);
    }
}

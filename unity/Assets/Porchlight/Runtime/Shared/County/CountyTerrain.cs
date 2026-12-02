// The hills between the towns. The county is flat where anything is (every
// town, the junction, your plots, either side of every highway, and the
// railway with its stations), and rises
// into rolling hills away from them, so the roads wind along valleys. Nothing
// drives, walks or lands on the hills: they're the countryside's to draw, and
// a plane's to clear. Heights are kept on a grid (world tiles) and read back
// between its points.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Rail;

namespace Porchlight.County
{
    public sealed class CountyTerrain
    {
        /// <summary>Between the grid's points (tiles).</summary>
        public const double CELL = 6;
        /// <summary>Flat this far from a highway's middle line, or a town's (junction's, plot's) edge (tiles)...</summary>
        public const double FLAT = 12;
        /// <summary>...then rising to the full height of the hills over this much more.</summary>
        public const double RAMP = 40;
        /// <summary>How high the rolling hills reach (tiles: 4 m each); the far ones swell higher (FAR_PEAK).</summary>
        public const double PEAK = 11;
        /// <summary>
        /// Further out still (past FLAT + RAMP), away in the open country, the hills grow over this much more ground
        /// (tiles) by up to FAR_PEAK more of PEAK: low beside the roads and the railway, higher the further off (kept
        /// under a plane's cruising height, Vehicle.CRUISE_HEIGHT, with room to spare).
        /// </summary>
        const double FAR_RAMP = 160, FAR_PEAK = 0.4;
        /// <summary>The hills sink to nothing over this much of the grid's own edge (tiles), so they never end in a cliff.</summary>
        const double EDGE = 90;
        /// <summary>Lower than this (tiles) still counts as level ground.</summary>
        public const double LEVEL = 0.15;
        /// <summary>The grid reaches this far past every space (tiles); past that, the fog.</summary>
        const double MARGIN = 420;

        public readonly double x0, y0;
        public readonly int nx, ny;
        readonly float[] heights;

        CountyTerrain(double x0, double y0, int nx, int ny)
        {
            this.x0 = x0;
            this.y0 = y0;
            this.nx = nx;
            this.ny = ny;
            heights = new float[nx * ny];
        }

        /// <summary>A grid point's height (tiles).</summary>
        public float At(int i, int j) => heights[Math.Max(0, Math.Min(ny - 1, j)) * nx + Math.Max(0, Math.Min(nx - 1, i))];

        /// <summary>The ground's height at a world point (tiles), between the grid's points.</summary>
        public double Height(double x, double y)
        {
            double fx = (x - x0) / CELL, fy = (y - y0) / CELL;
            int i = (int)Math.Floor(fx), j = (int)Math.Floor(fy);
            double u = fx - i, v = fy - j;
            return (At(i, j) * (1 - u) + At(i + 1, j) * u) * (1 - v) + (At(i, j + 1) * (1 - u) + At(i + 1, j + 1) * u) * v;
        }

        public bool Level(double x, double y) => Height(x, y) < LEVEL;

        public static CountyTerrain Build(CountyMap map)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            foreach (var s in map.spaces)
            {
                minX = Math.Min(minX, s.x0); minY = Math.Min(minY, s.y0);
                maxX = Math.Max(maxX, s.x0 + s.width); maxY = Math.Max(maxY, s.y0 + s.height);
            }
            double gx = Math.Floor((minX - MARGIN) / CELL) * CELL, gy = Math.Floor((minY - MARGIN) / CELL) * CELL;
            int nx = (int)Math.Ceiling((maxX + MARGIN - gx) / CELL) + 1, ny = (int)Math.Ceiling((maxY + MARGIN - gy) / CELL) + 1;
            var t = new CountyTerrain(gx, gy, nx, ny);

            // How far each point is from anything: exactly, as far as the hills take to rise (reach), then
            // carried on out over the grid (a chamfer's two passes) for how high the far hills grow.
            double reach = FLAT + RAMP;
            var near = new float[nx * ny];
            for (int k = 0; k < near.Length; k++) near[k] = float.MaxValue;
            foreach (var s in map.spaces)
            {
                if (s.kind == SpaceKind.Highway) continue;
                int i0 = Math.Max(0, (int)Math.Floor((s.x0 - reach - gx) / CELL)), i1 = Math.Min(nx - 1, (int)Math.Ceiling((s.x0 + s.width + reach - gx) / CELL));
                int j0 = Math.Max(0, (int)Math.Floor((s.y0 - reach - gy) / CELL)), j1 = Math.Min(ny - 1, (int)Math.Ceiling((s.y0 + s.height + reach - gy) / CELL));
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        double px = gx + i * CELL, py = gy + j * CELL;
                        double dx = Math.Max(0, Math.Max(s.x0 - px, px - (s.x0 + s.width)));
                        double dy = Math.Max(0, Math.Max(s.y0 - py, py - (s.y0 + s.height)));
                        float d = (float)Numbers.Hypot(dx, dy);
                        int k = j * nx + i;
                        if (d < near[k]) near[k] = d;
                    }
            }
            int r = (int)Math.Ceiling(reach / CELL) + 1;
            void Near(Vec2 p)
            {
                int ci = (int)Math.Round((p.x - gx) / CELL), cj = (int)Math.Round((p.y - gy) / CELL);
                for (int j = Math.Max(0, cj - r); j <= Math.Min(ny - 1, cj + r); j++)
                    for (int i = Math.Max(0, ci - r); i <= Math.Min(nx - 1, ci + r); i++)
                    {
                        float d = (float)Numbers.Hypot(gx + i * CELL - p.x, gy + j * CELL - p.y);
                        int k = j * nx + i;
                        if (d < near[k]) near[k] = d;
                    }
            }
            foreach (var hw in map.highways)
                for (double s = 0; s <= hw.length; s += CELL / 2) Near(CountyMap.PointAt(hw, s));
            // The railway too (its stations are spaces, so flat already): flat either side of it, as a highway is.
            foreach (var rl in map.Rails)
                for (double s = 0; s < rl.length; s += CELL / 2) Near(rl.PointAt(s));

            Chamfer(near, nx, ny, (float)CELL);

            // Rolling hills (two sizes of them), faded up from the flat, and bigger ones swelling under them far out.
            var noise = new SimplexNoise2D(new Rng("county:hills").Next);
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    int k = j * nx + i;
                    double f = (near[k] - FLAT) / RAMP;
                    if (f <= 0) continue;
                    f = Math.Min(1, f);
                    f = f * f * (3 - 2 * f);
                    double px = gx + i * CELL, py = gy + j * CELL;
                    double n = 0.65 * noise.Noise(px / 140, py / 140) + 0.35 * noise.Noise(px / 55 + 31.7, py / 55 - 12.3);
                    double hill = 0.3 + 0.7 * Math.Max(0, Math.Min(1, 0.5 + 0.5 * n));
                    double far = Math.Max(0, Math.Min(1, (near[k] - reach) / FAR_RAMP));
                    far = far * far * (3 - 2 * far);
                    double swell = Math.Max(0, Math.Min(1, 0.5 + 0.5 * noise.Noise(px / 420 - 7.1, py / 420 + 3.9)));
                    // Sunk at the grid's edge (the flat countryside carries on past it, into the fog).
                    double edge = Math.Min(Math.Min(i, nx - 1 - i), Math.Min(j, ny - 1 - j)) * CELL / EDGE;
                    edge = Math.Max(0, Math.Min(1, edge));
                    edge = edge * edge * (3 - 2 * edge);
                    t.heights[k] = (float)(edge * f * PEAK * (hill + far * FAR_PEAK * swell * (0.5 + 0.5 * hill)));
                }
            return t;
        }

        /// <summary>Distances carried on from the points that have them to the rest (a 3-4 chamfer: within a few percent).</summary>
        static void Chamfer(float[] d, int nx, int ny, float cell)
        {
            float a = cell, b = cell * 1.41421356f;
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    int k = j * nx + i;
                    float v = d[k];
                    if (i > 0) v = Math.Min(v, d[k - 1] + a);
                    if (j > 0)
                    {
                        v = Math.Min(v, d[k - nx] + a);
                        if (i > 0) v = Math.Min(v, d[k - nx - 1] + b);
                        if (i < nx - 1) v = Math.Min(v, d[k - nx + 1] + b);
                    }
                    d[k] = v;
                }
            for (int j = ny - 1; j >= 0; j--)
                for (int i = nx - 1; i >= 0; i--)
                {
                    int k = j * nx + i;
                    float v = d[k];
                    if (i < nx - 1) v = Math.Min(v, d[k + 1] + a);
                    if (j < ny - 1)
                    {
                        v = Math.Min(v, d[k + nx] + a);
                        if (i < nx - 1) v = Math.Min(v, d[k + nx + 1] + b);
                        if (i > 0) v = Math.Min(v, d[k + nx - 1] + b);
                    }
                    d[k] = v;
                }
        }
    }
}

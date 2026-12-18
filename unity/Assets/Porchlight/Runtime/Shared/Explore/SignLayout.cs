// Where a shop's sign goes on its building, and how big it is (Rendering/Skyline.cs draws it; see
// docs/streetscape.md#signs). Worked out from the building's front as drawn: how far back its wall stands
// over a grid on its front (Facades, baked from the models), its doors, and its ground-floor windows.
//
// - A fascia lies flat on the wall over the shop front: as wide as the stretch of wall it's on allows (less a
//   margin each end, and never more than most of the front) and as tall as the band over the doors allows,
//   flat against the wall for most of its area, a hair in front of the front-most part of it.
// - A bracket sign hangs from an iron arm whose plate is on the wall, beside the doors (never in front of
//   one), high enough to walk under, where nothing (an awning, a ledge) sticks out past the plate.
// - A one-storey building's stands on its roof, just back from its front.
// Nothing comes down over a door, and nothing goes past the ends of its own building's front. The words on a
// board are sized to the board (TextMeshPro's auto-size), never the board to the words.
//
// Pure: no Unity. `Checks signs` tests it.

using System;
using System.Collections.Generic;

namespace Porchlight.Explore
{
    public enum SignPlace { None, Fascia, Bracket, Roof }

    /// <summary>An opening in a building's front (a door, a window), in its SignFacade's terms.</summary>
    public struct FrontOpening
    {
        public double x0, x1, y0, y1;
    }

    /// <summary>
    /// A building piece's front as drawn, in tiles: x across it from its middle (the model's own x), y up from the
    /// ground, z back from its front bound (out towards the street is less than 0).
    /// </summary>
    public sealed class SignFacade
    {
        /// <summary>Its model's front (null: a plain flat front at its bound).</summary>
        public Facades.Front model;
        /// <summary>How big it's drawn, and how tall its ground floor is.</summary>
        public double width, height, depth, storey;
        public readonly List<FrontOpening> doors = new List<FrontOpening>();
        /// <summary>Its ground floor's front windows (kept clear if there's room: a door always is).</summary>
        public readonly List<FrontOpening> windows = new List<FrontOpening>();
        double rowHeight;

        /// <summary>A model's front stretched as it's drawn (sx, sy, sz: tiles a model unit), with its own doors.</summary>
        public static SignFacade Of(Facades.Front f, double sx, double sy, double sz, double storey)
        {
            var o = new SignFacade { model = f, width = f.width * sx, height = f.height * sy, depth = f.depth * sz, storey = storey, rowHeight = Facades.ROW * sy };
            double mid = f.minX + f.width / 2;
            for (int k = 0; k + 2 < f.doors.Length; k += 3)
                o.doors.Add(new FrontOpening { x0 = (f.doors[k] - mid) * sx, x1 = (f.doors[k + 1] - mid) * sx, y0 = 0, y1 = f.doors[k + 2] * sy });
            return o;
        }

        /// <summary>A flat front at its bound, for a model there's no grid for.</summary>
        public static SignFacade Plain(double width, double height, double depth, double storey) =>
            new SignFacade { width = width, height = height, depth = depth, storey = storey, rowHeight = Facades.ROW * Math.Max(0.5, storey / 0.4) };

        public double ColumnWidth => width / Facades.COLUMNS;
        public double RowHeight => rowHeight;
        /// <summary>How close two depths are to count as the same wall: a little over what the grid keeps.</summary>
        public double Tolerance => Math.Max(0.03, 1.5 * depth / Facades.STEPS);

        /// <summary>How far back the wall stands in column i, row j (tiles), or -1 where there's none.</summary>
        public double Back(int i, int j)
        {
            if (model == null) return 0;
            double b = model.Back(i, j);
            return b < 0 ? -1 : b * depth;
        }

        /// <summary>The columns and rows a rectangle of the front overlaps.</summary>
        public (int i0, int i1, int j0, int j1) Cells(double x0, double x1, double y0, double y1)
        {
            double cw = ColumnWidth, half = width / 2;
            int i0 = Math.Max(0, (int)Math.Floor((x0 + half) / cw + 1e-9));
            int i1 = Math.Min(Facades.COLUMNS - 1, (int)Math.Ceiling((x1 + half) / cw - 1e-9) - 1);
            int j0 = Math.Max(0, (int)Math.Floor(y0 / rowHeight + 1e-9));
            int j1 = Math.Max(j0, (int)Math.Ceiling(y1 / rowHeight - 1e-9) - 1);
            return (i0, Math.Max(i0, i1), j0, j1);
        }

        /// <summary>
        /// The front-most wall over a rectangle of the front (how far back of the bound, tiles; -1 if there's no wall
        /// there at all), and the share of its cells within `tol` of that: how much of it a board laid there touches.
        /// </summary>
        public (double front, double flat) Wall(double x0, double x1, double y0, double y1, double tol)
        {
            var (i0, i1, j0, j1) = Cells(x0, x1, y0, y1);
            double front = double.MaxValue;
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    double b = Back(i, j);
                    if (b >= 0) front = Math.Min(front, b);
                }
            if (front == double.MaxValue) return (-1, 0);
            int on = 0, all = 0;
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    all++;
                    double b = Back(i, j);
                    if (b >= 0 && b <= front + tol) on++;
                }
            return (front, (double)on / all);
        }
    }

    /// <summary>Where a sign goes on its SignFacade.</summary>
    public sealed class SignPlan
    {
        public SignPlace place;
        /// <summary>The board's middle (x across, y up, z back of the front bound) and its size (w across its face, h up it).</summary>
        public double x, y, z, w, h;
        /// <summary>A bracket sign's: its model's scale (tiles a metre), the arm's height, and how far back the wall its plate is on stands.</summary>
        public double scale, arm, wall;
        /// <summary>The whole sign as seen from the street, bracket and all: across and up.</summary>
        public double x0, x1, y0, y1;

        public bool Covers(FrontOpening o, double clear = 0) =>
            x0 < o.x1 + clear && o.x0 - clear < x1 && y0 < o.y1 + clear && o.y0 - clear < y1;
    }

    public static class SignLayout
    {
        /// <summary>How far a fascia stands in front of the wall: clear of it (no z-fighting) without floating.</summary>
        public const double FASCIA_GAP = 0.015;
        /// <summary>Kept clear of the ends of the front or the stretch of wall a sign's on, and of the top.</summary>
        public const double MARGIN = 0.08, EDGE = 0.04;
        /// <summary>Kept clear over a door's head, and beside a door (a bracket's plate).</summary>
        public const double DOOR_CLEAR = 0.05, DOOR_SIDE = 0.06;
        /// <summary>The lowest anything over the sidewalk comes down to: a person (0.36) walks under it.</summary>
        public const double HEADROOM = 0.45;
        /// <summary>A fascia's size: at most this tall and wide, and this much of the front; at least this.</summary>
        public const double FASCIA_MAX_H = 0.36, FASCIA_MIN_H = 0.14, FASCIA_MAX_W = 2.6, FASCIA_MIN_W = 0.45, FASCIA_SHARE = 0.85, FASCIA_ASPECT = 0.45;
        /// <summary>How much of a board's (or a bracket's plate's) area must lie on the wall.</summary>
        public const double FLAT = 0.6;
        /// <summary>A bracket sign's scale (tiles a metre of its model), and the most of the front its board may span.</summary>
        public const double BRACKET_MAX = 0.42, BRACKET_MIN = 0.2, BRACKET_SHARE = 0.3;
        /// <summary>A rooftop sign's size, how far over the roof it stands and back from the front.</summary>
        public const double ROOF_MAX_W = 2.4, ROOF_MAX_H = 0.3, ROOF_LIFT = 0.02, ROOF_BACK = 0.12;

        /// <summary>
        /// The sign bracket model (Tools~/streets/furniture.py), in metres: its plate's front on the wall at z 0, its arm at
        /// y 0. SIGN_OUT out to the board's middle, SIGN_DROP down to it, the board SIGN_W by SIGN_H; the model reaches
        /// ARM_DOWN under the arm and ARM_UP over it, its plate PLATE_DOWN under and PLATE_UP over, PLATE_HALF either side,
        /// PLATE_BACK into the wall; its bounds' middle is DEPTH_MID out from the wall.
        /// </summary>
        public const double SIGN_OUT = 0.62, SIGN_DROP = 0.42, SIGN_W = 0.86, SIGN_H = 0.58, ARM_DOWN = 0.78, ARM_UP = 0.13,
            PLATE_DOWN = 0.37, PLATE_UP = 0.13, PLATE_HALF = 0.07, PLATE_BACK = 0.06, DEPTH_MID = 0.59;

        /// <summary>
        /// The sign for a front: as `mount` wants (fascia or bracket; the bracket at the `side` end, -1 or 1, if it can),
        /// or on the roof if `roof`; the other way if that doesn't fit, or none at all.
        /// </summary>
        public static SignPlan Lay(SignFacade f, SignMount mount, int side, bool roof)
        {
            SignPlan o;
            if (roof) o = Roof(f) ?? Fascia(f);
            else if (mount == SignMount.Fascia) o = Fascia(f) ?? Bracket(f, side);
            else o = Bracket(f, side) ?? Fascia(f);
            return o ?? new SignPlan { place = SignPlace.None };
        }

        static double DoorTop(SignFacade f)
        {
            double top = 0;
            foreach (var d in f.doors) top = Math.Max(top, d.y1);
            return top;
        }

        /// <summary>A board flat on the wall over the shop front, clear of the ground-floor windows too if there's room.</summary>
        public static SignPlan Fascia(SignFacade f)
        {
            double over = DoorTop(f);
            foreach (var w in f.windows) over = Math.Max(over, w.y1);
            // Just over the shop front; failing that (an awning over it, a ledge), anywhere up the first floor.
            return FasciaOver(f, over, false) ?? FasciaOver(f, DoorTop(f), false) ?? FasciaOver(f, over, true) ?? FasciaOver(f, DoorTop(f), true);
        }

        static SignPlan FasciaOver(SignFacade f, double over, bool higher)
        {
            double tol = f.Tolerance, half = f.width / 2, cw = f.ColumnWidth;
            double lo = over + DOOR_CLEAR;
            double hi = Math.Min(f.height - EDGE, higher ? 2 * f.storey : Math.Max(f.storey, lo) + FASCIA_MAX_H);
            double step = f.RowHeight / 2;
            SignPlan best = null;
            double bestScore = 0;
            var back = new double[Facades.COLUMNS];
            for (double b = lo; b + FASCIA_MIN_H <= hi + 1e-9; b += step)
                for (double h = Math.Min(FASCIA_MAX_H, hi - b); h >= FASCIA_MIN_H - 1e-9; h -= step)
                {
                    // Each column's front-most wall over the band, and the stretches of it at one depth.
                    var (_, _, j0, j1) = f.Cells(0, 0, b, b + h);
                    for (int i = 0; i < Facades.COLUMNS; i++)
                    {
                        back[i] = double.MaxValue;
                        for (int j = j0; j <= j1; j++)
                        {
                            double v = f.Back(i, j);
                            if (v >= 0) back[i] = Math.Min(back[i], v);
                        }
                    }
                    for (int s = 0; s < Facades.COLUMNS;)
                    {
                        if (back[s] == double.MaxValue) { s++; continue; }
                        int e = s;
                        double least = back[s];
                        while (e + 1 < Facades.COLUMNS && back[e + 1] != double.MaxValue && Math.Abs(back[e + 1] - least) <= tol)
                            least = Math.Min(least, back[++e]);
                        double x0 = Math.Max(-half + s * cw, -half) + MARGIN, x1 = Math.Min(-half + (e + 1) * cw, half) - MARGIN;
                        s = e + 1;
                        double w = Math.Min(x1 - x0, Math.Min(FASCIA_MAX_W, FASCIA_SHARE * f.width));
                        if (w < FASCIA_MIN_W) continue;
                        double hh = Math.Min(h, FASCIA_ASPECT * w);
                        if (hh < FASCIA_MIN_H) continue;
                        double cx = (x0 + x1) / 2;
                        var (front, flat) = f.Wall(cx - w / 2, cx + w / 2, b, b + hh, tol);
                        if (front < 0 || flat < FLAT) continue;
                        double score = w * hh;
                        if (best != null && score <= bestScore + 1e-9) continue;
                        bestScore = score;
                        best = new SignPlan
                        {
                            place = SignPlace.Fascia, x = cx, y = b + hh / 2, z = front - FASCIA_GAP, w = w, h = hh,
                            x0 = cx - w / 2, x1 = cx + w / 2, y0 = b, y1 = b + hh,
                        };
                    }
                }
            return best;
        }

        /// <summary>
        /// A sign hung from a bracket on the wall: at the `side` end if it can be (else the other, else further in), beside
        /// the doors, its lowest point over the doors' heads and a walker's, where nothing sticks out past its plate.
        /// </summary>
        public static SignPlan Bracket(SignFacade f, int side)
        {
            double s = Math.Min(BRACKET_MAX, BRACKET_SHARE * f.width / SIGN_W);
            if (s < BRACKET_MIN) return null;
            double tol = f.Tolerance, half = f.width / 2, cw = f.ColumnWidth, ph = PLATE_HALF * s;
            double end = half - ph - MARGIN;
            if (end < 0) return null;
            double bottom = Math.Max(HEADROOM, DoorTop(f) + DOOR_CLEAR);
            // As low as it can be, but up the first floor if it has to be (over an awning).
            double highest = Math.Min(f.height - EDGE, Math.Max(bottom + (ARM_DOWN + ARM_UP) * s, 2 * f.storey + 0.3));
            // Where along the front it can go, beside the doors: the `side` end first, then the other, then a step in from each.
            var xs = new List<double>();
            int first = side < 0 ? -1 : 1;
            for (double x = end; x >= 0; x -= cw / 2)
                foreach (int sd in new[] { first, -first })
                {
                    bool byDoor = false;
                    foreach (var d in f.doors)
                        if (sd * x - ph < d.x1 + DOOR_SIDE && d.x0 - DOOR_SIDE < sd * x + ph) byDoor = true;
                    if (!byDoor) xs.Add(sd * x);
                }
            // As low as it can hang there.
            for (double arm = bottom + ARM_DOWN * s; arm + ARM_UP * s <= highest + 1e-9; arm += f.RowHeight / 2)
                foreach (double x in xs)
                {
                    var (wall, flat) = f.Wall(x - ph, x + ph, arm - PLATE_DOWN * s, arm + PLATE_UP * s, tol);
                    if (wall < 0 || flat < FLAT) continue;
                    // Nothing over the sign's height sticks out past the wall its plate's on (an awning, a ledge).
                    var (front, _) = f.Wall(x - ph, x + ph, arm - ARM_DOWN * s, arm + ARM_UP * s, tol);
                    if (front < wall - tol) continue;
                    return new SignPlan
                    {
                        place = SignPlace.Bracket, scale = s, arm = arm, wall = wall,
                        x = x, y = arm - SIGN_DROP * s, z = wall - SIGN_OUT * s, w = SIGN_W * s, h = SIGN_H * s,
                        x0 = x - ph, x1 = x + ph, y0 = arm - ARM_DOWN * s, y1 = arm + ARM_UP * s,
                    };
                }
            return null;
        }

        /// <summary>A board stood on the roof over the middle of the front, just back from it, facing the street.</summary>
        public static SignPlan Roof(SignFacade f)
        {
            double w = Math.Min(FASCIA_SHARE * f.width, ROOF_MAX_W);
            if (w < FASCIA_MIN_W) return null;
            double h = Math.Min(ROOF_MAX_H, w * FASCIA_ASPECT);
            var (front, _) = f.Wall(-w / 2, w / 2, f.height - f.RowHeight, f.height, f.Tolerance);
            double z = Math.Min(Math.Max(front, 0) + ROOF_BACK, f.depth / 2);
            double y0 = f.height + ROOF_LIFT;
            return new SignPlan { place = SignPlace.Roof, x = 0, y = y0 + h / 2, z = z, w = w, h = h, x0 = -w / 2, x1 = w / 2, y0 = y0, y1 = y0 + h };
        }
    }
}

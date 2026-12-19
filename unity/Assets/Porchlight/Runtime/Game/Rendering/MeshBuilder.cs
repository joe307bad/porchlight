// A mesh builder for the town's procedural parts (ground tiles, roads,
// bridges, sheds, facades, rooms): flat-coloured quads, ribbons along
// polylines, walls and boxes, given in map terms (x, height, y) and built
// into one Unity mesh coloured through a Palette.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using UnityEngine;
using UnityEngine.Rendering;

namespace Porchlight.Rendering
{
    /// <summary>A point in map terms: x east, h up, y south.</summary>
    public struct V3
    {
        public double x, h, y;

        public V3(double x, double h, double y)
        {
            this.x = x;
            this.h = h;
            this.y = y;
        }

        public Vector3 World => Coords.Map(x, y, h);
    }

    public sealed class MeshBuilder
    {
        readonly Palette palette;
        readonly List<Vector3> pos = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<int> idx = new List<int>();

        public static readonly V3 Up = new V3(0, 1, 0);

        public MeshBuilder(Palette palette) => this.palette = palette;

        public bool Empty => idx.Count == 0;

        /// <summary>A map point (x, y) at height h.</summary>
        public static V3 v(double x, double h, double y) => new V3(x, h, y);

        /// <summary>A quad (corners in order round its edge) facing roughly `facing` (wound to match). `glow`: its colour at night, if it lights up.</summary>
        public void Quad(V3 a, V3 b, V3 c, V3 d, int color, V3? facing = null, int glow = 0)
        {
            var f = (facing ?? Up).World;
            Vector3 pa = a.World, pb = b.World, pc = c.World, pd = d.World;
            bool flip = Vector3.Dot(Vector3.Cross(pb - pa, pc - pa), f) < 0;
            int start = pos.Count;
            if (flip)
            {
                pos.Add(pa);
                pos.Add(pd);
                pos.Add(pc);
                pos.Add(pb);
            }
            else
            {
                pos.Add(pa);
                pos.Add(pb);
                pos.Add(pc);
                pos.Add(pd);
            }
            var t = palette.UV(color, glow);
            for (int k = 0; k < 4; k++) uv.Add(t);
            idx.Add(start);
            idx.Add(start + 1);
            idx.Add(start + 2);
            idx.Add(start);
            idx.Add(start + 2);
            idx.Add(start + 3);
        }

        /// <summary>A flat axis-aligned rectangle at height h.</summary>
        public void Rect(double x0, double y0, double x1, double y1, double h, int color, int glow = 0) =>
            Quad(v(x0, h, y0), v(x1, h, y0), v(x1, h, y1), v(x0, h, y1), color, null, glow);

        /// <summary>A flat convex polygon (map points in order round its edge, either way round) at height h, facing up.</summary>
        public void Flat(IReadOnlyList<Vec2> pts, double h, int color)
        {
            if (pts.Count < 3) return;
            // Wound as Rect's corners are (the shoelace sum positive in map terms), whichever way round they come.
            double area = 0;
            for (int k = 0; k < pts.Count; k++)
            {
                var p = pts[k];
                var q = pts[(k + 1) % pts.Count];
                area += p.x * q.y - q.x * p.y;
            }
            int start = pos.Count;
            var t = palette.UV(color);
            for (int k = 0; k < pts.Count; k++)
            {
                var p = pts[area >= 0 ? k : pts.Count - 1 - k];
                pos.Add(v(p.x, h, p.y).World);
                uv.Add(t);
            }
            for (int k = 1; k + 1 < pts.Count; k++)
            {
                idx.Add(start);
                idx.Add(start + k);
                idx.Add(start + k + 1);
            }
        }

        /// <summary>A flat strip `width` wide along a polyline, at height h.</summary>
        public void Ribbon(IReadOnlyList<Vec2> pts, double width, double h, int color)
        {
            if (pts.Count < 2) return;
            // Each segment is its own rectangle and each bend gets a round joint, so
            // the inside of a tight bend overlaps itself rather than folding over
            // (a folded quad faces down and is culled, showing the layer beneath).
            double half = width / 2;
            Vec2? lastDir = null;
            for (int k = 1; k < pts.Count; k++)
            {
                var a = pts[k - 1];
                var b = pts[k];
                double dx = b.x - a.x, dy = b.y - a.y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-9) continue;
                dx /= len;
                dy /= len;
                double nx = dy * half, ny = -dx * half;
                Quad(v(a.x + nx, h, a.y + ny), v(b.x + nx, h, b.y + ny), v(b.x - nx, h, b.y - ny), v(a.x - nx, h, a.y - ny), color);
                if (lastDir != null && lastDir.Value.x * dx + lastDir.Value.y * dy < 0.9998) Disc(a, half, h, color, 12);
                lastDir = new Vec2(dx, dy);
            }
        }

        /// <summary>A flat disc (a round road end or junction cap).</summary>
        public void Disc(Vec2 c, double radius, double h, int color, int segments = 18)
        {
            V3 At(int i)
            {
                double a = ((double)i / segments) * Math.PI * 2;
                return v(c.x + Math.Cos(a) * radius, h, c.y + Math.Sin(a) * radius);
            }
            for (int k = 0; k < segments; k += 2) Quad(v(c.x, h, c.y), At(k), At(k + 1), At(k + 2), color);
        }

        /// <summary>A vertical wall along a polyline offset sideways by `offset`, from h0 up to h1, facing away from the line (`inward`: towards it).</summary>
        public void Wall(IReadOnlyList<Vec2> pts, double offset, double h0, double h1, int color, bool inward = false)
        {
            double face = inward ? -1 : 1;
            var side = Layout.OffsetPolyline(pts, offset);
            for (int k = 1; k < side.Count; k++)
            {
                var a = side[k - 1];
                var b = side[k];
                double midx = (a.x + b.x) / 2, midy = (a.y + b.y) / 2;
                double cx = (pts[k - 1].x + pts[k].x) / 2, cy = (pts[k - 1].y + pts[k].y) / 2;
                Quad(v(a.x, h0, a.y), v(b.x, h0, b.y), v(b.x, h1, b.y), v(a.x, h1, a.y), color, new V3((midx - cx) * face, 0, (midy - cy) * face));
            }
        }

        /// <summary>A low wall `thickness` thick centred on a polyline offset by `offset`: two sides, a top, and both ends closed.</summary>
        public void Parapet(IReadOnlyList<Vec2> pts, double offset, double thickness, double h0, double h1, int color, int shade)
        {
            double t = thickness / 2;
            double s = Math.Sign(offset == 0 ? 1 : offset);
            var outer = Layout.OffsetPolyline(pts, offset + s * t);
            var inner = Layout.OffsetPolyline(pts, offset - s * t);
            Wall(pts, offset + s * t, h0, h1, shade);
            // Its inner face looks back at the line (the road it walls in): facing out like the outer one, it was
            // seen from behind from the road, and culled, and the parapet was see-through.
            Wall(pts, offset - s * t, h0, h1, color, inward: true);
            Ribbon(Layout.OffsetPolyline(pts, offset), thickness, h1, color);
            if (pts.Count < 2 || outer.Count == 0 || inner.Count == 0) return;
            // Its ends: each faces on along the line, so a parapet cut short is solid seen end on. Each side's own
            // first and last corners: round a bend tighter than the parapet is wide, its inner side has a loop cut
            // out (Layout.RemoveLoops), fewer corners than the line (a drawn street's bridge, beta 18 December 2026:
            // the town never built, and its loader stood at 15%).
            int last = pts.Count - 1;
            foreach (var (k, toward, end) in new[] { (0, 1, false), (last, last - 1, true) })
            {
                var a = end ? outer[outer.Count - 1] : outer[0];
                var b = end ? inner[inner.Count - 1] : inner[0];
                var n = new V3(pts[k].x - pts[toward].x, 0, pts[k].y - pts[toward].y);
                Quad(v(a.x, h0, a.y), v(b.x, h0, b.y), v(b.x, h1, b.y), v(a.x, h1, a.y), shade, n);
            }
        }

        /// <summary>An axis-aligned box, with an optional colour for its top.</summary>
        public void Box(double x0, double y0, double x1, double y1, double h0, double h1, int color, int? top = null, int glow = 0)
        {
            Rect(x0, y0, x1, y1, h1, top ?? color, glow);
            Quad(v(x0, h0, y0), v(x1, h0, y0), v(x1, h1, y0), v(x0, h1, y0), color, new V3(0, 0, -1), glow);
            Quad(v(x0, h0, y1), v(x1, h0, y1), v(x1, h1, y1), v(x0, h1, y1), color, new V3(0, 0, 1), glow);
            Quad(v(x0, h0, y0), v(x0, h0, y1), v(x0, h1, y1), v(x0, h1, y0), color, new V3(-1, 0, 0), glow);
            Quad(v(x1, h0, y0), v(x1, h0, y1), v(x1, h1, y1), v(x1, h1, y0), color, new V3(1, 0, 0), glow);
        }

        /// <summary>
        /// Every mesh made here that's still about. A mesh made at runtime isn't freed with the GameObject drawing it:
        /// whatever lets go of one (a town left behind) frees it too (Free), or it's held for as long as the game runs.
        /// </summary>
        static readonly HashSet<Mesh> made = new HashSet<Mesh>();

        /// <summary>Whether this mesh was made here (and not freed yet), as against a model's, shared by everything drawing that model.</summary>
        public static bool Made(Mesh m) => m != null && made.Contains(m);

        /// <summary>A mesh made here freed (nothing's to draw it again).</summary>
        public static void Free(Mesh m)
        {
            if (m == null) return;
            made.Remove(m);
            UnityEngine.Object.Destroy(m);
        }

        /// <summary>A mesh made elsewhere for the town (a flag's cloth), freed as the ones made here are.</summary>
        public static Mesh Track(Mesh m)
        {
            made.Add(m);
            return m;
        }

        /// <summary>How many meshes made here are still about (the smoke run watches it).</summary>
        public static int MadeCount => made.Count;

        public Mesh Build(string name = "built")
        {
            var mesh = new Mesh { name = name, indexFormat = pos.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            made.Add(mesh);
            mesh.SetVertices(pos);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(idx, 0, true);
            mesh.RecalculateNormals();
            return mesh;
        }

        /// <summary>The mesh as a GameObject drawn with the palette.</summary>
        public GameObject Build(string name, Transform parent, bool castShadows = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = Build(name);
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = palette.Material;
            r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return go;
        }
    }
}

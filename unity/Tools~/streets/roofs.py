# How high each Kenney building's roof is, over a grid on its footprint, for the
# game to stand things on (Rendering/RoofHeights.cs, which this writes):
#
#   blender --background --python unity/Tools~/streets/roofs.py
#
# Each building is imported as the game imports it, and rays are cast straight
# down onto it at the middle of each cell of an N by N grid over its footprint.
# Heights are in the game's terms (Unity's: x and z across, y up, the model's
# own bounds): the fraction of the model's height where each ray first hits.
# glTFast takes glTF's x to -x, so a Blender point (x, y, z) is Unity's (-x, z, -y).

import os
import sys

import bpy
import mathutils
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
MODELS = os.path.normpath(os.path.join(HERE, "..", "..", "Assets", "Porchlight", "Models"))
OUT = os.path.normpath(os.path.join(HERE, "..", "..", "Assets", "Porchlight", "Runtime", "Game", "Rendering", "RoofHeights.cs"))
N = 9

KITS = [("suburban", [f"building-type-{c}" for c in "abcdefghijklmnopqrstu"]),
        ("commercial", [f"building-{c}" for c in "abcdefghijklmn"] + [f"building-skyscraper-{c}" for c in "abcde"]),
        ("industrial", [f"building-{c}" for c in "abcdefghijklmnopqrst"])]


def sample(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=path)
    bpy.context.view_layer.update()
    verts, polys = [], []
    for ob in bpy.context.scene.objects:
        if ob.type != "MESH":
            continue
        base = len(verts)
        verts += [ob.matrix_world @ v.co for v in ob.data.vertices]
        polys += [[base + i for i in p.vertices] for p in ob.data.polygons]
    tree = BVHTree.FromPolygons(verts, polys)
    # Unity's bounds.
    us = [mathutils.Vector((-v.x, v.z, -v.y)) for v in verts]
    lo = mathutils.Vector((min(u.x for u in us), min(u.y for u in us), min(u.z for u in us)))
    hi = mathutils.Vector((max(u.x for u in us), max(u.y for u in us), max(u.z for u in us)))
    rows = []
    for j in range(N):
        row = []
        for i in range(N):
            ux = lo.x + (i + 0.5) / N * (hi.x - lo.x)
            uz = lo.z + (j + 0.5) / N * (hi.z - lo.z)
            hit, _, _, _ = tree.ray_cast(mathutils.Vector((-ux, -uz, hi.y + 1)), mathutils.Vector((0, 0, -1)))
            h = (hit.z - lo.y) / (hi.y - lo.y) if hit else 0.0
            row.append(h)
        rows.append(row)
    return rows


def main():
    lines = []
    for kit, names in KITS:
        for name in names:
            rows = sample(os.path.join(MODELS, kit, name + ".glb"))
            cells = ", ".join(f"{int(round(h * 100))}" for row in rows for h in row)
            lines.append(f'            ["{kit}/{name}"] = new byte[] {{ {cells} }},')
    with open(OUT, "w") as f:
        f.write(f"""// Made by Tools~/streets/roofs.py: don't edit, run it again (after changing a building model).
// How high each Kenney building's roof is over an {N} by {N} grid on its footprint, in
// the model's own terms (x across, z front (-z) to back, as the library holds it):
// each cell the percentage of the model's height where a ray straight down first
// hits it. Things stood on roofs (Rendering/Skyline.cs) stand on these.

using System.Collections.Generic;

namespace Porchlight.Rendering
{{
    public static class RoofHeights
    {{
        public const int N = {N};

        static readonly Dictionary<string, byte[]> grids = new Dictionary<string, byte[]>
        {{
{chr(10).join(lines)}
        }};

        /// <summary>
        /// How high the roof is (a fraction of the model's height) at (u, v) across its footprint (0..1 along x, and
        /// along z from its front), taking the highest of the cells within `reach` cells; -1 for a model it hasn't got.
        /// </summary>
        public static double At(string model, double u, double v, int reach = 0)
        {{
            if (!grids.TryGetValue(model, out var g)) return -1;
            int i = System.Math.Min(N - 1, System.Math.Max(0, (int)(u * N)));
            int j = System.Math.Min(N - 1, System.Math.Max(0, (int)(v * N)));
            int best = 0;
            for (int dj = -reach; dj <= reach; dj++)
                for (int di = -reach; di <= reach; di++)
                {{
                    int a = i + di, b = j + dj;
                    if (a < 0 || b < 0 || a >= N || b >= N) continue;
                    best = System.Math.Max(best, g[b * N + a]);
                }}
            return best / 100.0;
        }}

        /// <summary>Whether the roof is flat enough to stand things on round (u, v): every cell within `reach` within `slack` of the highest.</summary>
        public static bool FlatAt(string model, double u, double v, int reach, double slack = 0.04)
        {{
            if (!grids.TryGetValue(model, out var g)) return false;
            int i = System.Math.Min(N - 1, System.Math.Max(0, (int)(u * N)));
            int j = System.Math.Min(N - 1, System.Math.Max(0, (int)(v * N)));
            int lo = 100, hi = 0;
            for (int dj = -reach; dj <= reach; dj++)
                for (int di = -reach; di <= reach; di++)
                {{
                    int a = i + di, b = j + dj;
                    if (a < 0 || b < 0 || a >= N || b >= N) return false;
                    lo = System.Math.Min(lo, g[b * N + a]);
                    hi = System.Math.Max(hi, g[b * N + a]);
                }}
            return hi - lo <= slack * 100;
        }}
    }}
}}
""")
    print(f"wrote {OUT}")


main()

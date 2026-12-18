# What each shop-kit building's front is like, for the game to hang signs on
# (Shared/Explore/Facades.cs, which this writes; Explore/SignLayout.cs lays the
# signs out on it):
#
#   python3 unity/Tools~/streets/facades.py
#
# Plain Python and numpy, no Blender: the .glb files are read directly. For each
# commercial and industrial building (the models signs go on):
#
# - its front's depth: rays cast straight in at its front (+z, the kits' fronts
#   face -z) at the middle of each cell of a grid COLUMNS across by a row every
#   ROW of the model's height (up to TOP), each cell how far back of the model's
#   front bound the ray first hits, in STEPS of the model's depth (rounded
#   down, so a sign stood on it never sinks into the wall), or nothing; one
#   character a cell (chr(35 + steps), "~" for nothing), row by row from the
#   ground up;
# - its front doors, as Editor/Buildings.cs finds them (Leaves): flat upright
#   panels of one colour, standing on the ground, door-sized, facing out of the
#   front, on the front-most door's wall. Without one, the door the editor makes
#   (MadeDoor): in the middle, 0.14 wide and 0.27 tall.
#
# Everything is in the game's terms (Unity's: glTFast takes glTF's x to -x; y
# up; z front (-z) to back), in model units.

import json
import os
import struct

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
MODELS = os.path.normpath(os.path.join(HERE, "..", "..", "Assets", "Porchlight", "Models"))
OUT = os.path.normpath(os.path.join(HERE, "..", "..", "Assets", "Porchlight", "Runtime", "Shared", "Explore", "Facades.cs"))
COLUMNS = 24
ROW = 0.04
TOP = 1.2
STEPS = 90
OPEN = STEPS + 1

KITS = [("commercial", [f"building-{c}" for c in "abcdefghijklmn"] + [f"building-skyscraper-{c}" for c in "abcde"]),
        ("industrial", [f"building-{c}" for c in "abcdefghijklmnopqrst"])]


def load(path):
    """Every triangle of a .glb (glTF's own terms), with its primitive and its middle's uv."""
    b = open(path, "rb").read()
    jl = struct.unpack_from("<I", b, 12)[0]
    j = json.loads(b[20:20 + jl])
    off = 20 + jl
    bl = struct.unpack_from("<I", b, off)[0]
    data = b[off + 8:off + 8 + bl]

    def accessor(i):
        a = j["accessors"][i]
        v = j["bufferViews"][a["bufferView"]]
        n = {"VEC4": 4, "VEC3": 3, "VEC2": 2, "SCALAR": 1}[a["type"]]
        dt = np.dtype({5126: np.float32, 5125: np.uint32, 5123: np.uint16, 5121: np.uint8}[a["componentType"]])
        o = v.get("byteOffset", 0) + a.get("byteOffset", 0)
        stride = v.get("byteStride", 0) or n * dt.itemsize
        raw = np.frombuffer(data, dtype=np.uint8, count=(a["count"] - 1) * stride + n * dt.itemsize, offset=o)
        rows = np.lib.stride_tricks.as_strided(raw, shape=(a["count"], n * dt.itemsize), strides=(stride, 1))
        return np.frombuffer(rows.copy().tobytes(), dtype=dt).reshape(a["count"], n).astype(float)

    tris, subs, uvs = [], [], []

    def walk(i, m):
        node = j["nodes"][i]
        t = np.eye(4)
        if "matrix" in node:
            t = np.array(node["matrix"], dtype=float).reshape(4, 4).T
        else:
            x, y, z, w = node.get("rotation", [0, 0, 0, 1])
            r = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                          [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                          [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
            t[:3, :3] = r * np.array(node.get("scale", [1, 1, 1]))
            t[:3, 3] = node.get("translation", [0, 0, 0])
        m = m @ t
        if "mesh" in node:
            for k, prim in enumerate(j["meshes"][node["mesh"]]["primitives"]):
                p = accessor(prim["attributes"]["POSITION"])
                p = (m[:3, :3] @ p.T).T + m[:3, 3]
                ix = accessor(prim["indices"]).astype(int).reshape(-1, 3)
                uv = accessor(prim["attributes"]["TEXCOORD_0"]) if "TEXCOORD_0" in prim["attributes"] else np.zeros((len(p), 2))
                tris.append(p[ix])
                uvs.append(uv[ix].mean(axis=1))
                subs.append(np.full(len(ix), prim.get("material", k)))
        for c in node.get("children", []):
            walk(c, m)

    for i in j["scenes"][j.get("scene", 0)]["nodes"]:
        walk(i, np.eye(4))
    return np.concatenate(tris), np.concatenate(subs), np.concatenate(uvs)


def depths(tris, lo, hi):
    """How far back of the front bound a ray straight in first hits, over the grid (rows bottom up, columns along Unity x)."""
    rows = int(np.ceil(min(TOP, hi[1] - lo[1]) / ROW))
    a, b, c = tris[:, 0], tris[:, 1], tris[:, 2]
    out = np.full((rows, COLUMNS), OPEN, dtype=int)
    for r in range(rows):
        y = lo[1] + (r + 0.5) * ROW
        for i in range(COLUMNS):
            ux = lo[0] + (i + 0.5) / COLUMNS * (hi[0] - lo[0])
            x = -ux  # glTF's x
            # Barycentric (x, y) in each triangle's xy projection.
            d = (b[:, 1] - c[:, 1]) * (a[:, 0] - c[:, 0]) + (c[:, 0] - b[:, 0]) * (a[:, 1] - c[:, 1])
            ok = np.abs(d) > 1e-12
            dd = np.where(ok, d, 1)
            l1 = ((b[:, 1] - c[:, 1]) * (x - c[:, 0]) + (c[:, 0] - b[:, 0]) * (y - c[:, 1])) / dd
            l2 = ((c[:, 1] - a[:, 1]) * (x - c[:, 0]) + (a[:, 0] - c[:, 0]) * (y - c[:, 1])) / dd
            l3 = 1 - l1 - l2
            e = -1e-6
            hit = ok & (l1 >= e) & (l2 >= e) & (l3 >= e)
            if not hit.any():
                continue
            z = (l1 * a[:, 2] + l2 * b[:, 2] + l3 * c[:, 2])[hit].min()
            out[r, i] = max(0, min(STEPS, int(np.floor((z - lo[2]) / (hi[2] - lo[2]) * STEPS))))
    return out


def doors(tris, subs, uvs, lo, hi):
    """The front doors (Editor/Buildings.cs: Panels, Leaves, MadeDoor): x0, x1 (Unity's) and top, in model units."""
    n = np.cross(tris[:, 1] - tris[:, 0], tris[:, 2] - tris[:, 0])
    n = n / (np.linalg.norm(n, axis=1)[:, None] + 1e-12)
    upright = np.abs(n[:, 1]) < 0.35
    # Faces of one colour (cell of the colour map, and material) joined at their corners.
    cell = np.floor(uvs[:, 0] * 16) * 100 + np.floor((1 - uvs[:, 1]) * 4) + subs * 10000
    parent = list(range(len(tris)))

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    seen = {}
    for t in range(len(tris)):
        for p in tris[t]:
            key = (cell[t], int(round(p[0] * 1e4)), int(round(p[1] * 1e4)), int(round(p[2] * 1e4)))
            if key in seen:
                parent[find(t)] = find(seen[key])
            else:
                seen[key] = t
    groups = {}
    for t in range(len(tris)):
        groups.setdefault(find(t), []).append(t)
    leaves = []
    for ts in groups.values():
        if not upright[ts].all():
            continue
        pts = tris[ts].reshape(-1, 3)
        plo, phi = pts.min(axis=0), pts.max(axis=0)
        if phi[2] - plo[2] >= 0.005 or n[ts, 2].sum() >= 0:
            continue  # not flat in a front or back wall, or facing in
        w, h = phi[0] - plo[0], phi[1] - plo[1]
        if plo[1] < 0.04 and 0.18 < h < 0.4 and 0.07 < w < 0.6:
            leaves.append((plo[2], -phi[0], -plo[0], phi[1]))  # plane, Unity x0, x1, top
    if not leaves:
        mid = (lo[0] + hi[0]) / 2
        return [(mid - 0.07, mid + 0.07, 0.27)]
    front = min(l[0] for l in leaves)
    return sorted((l[1], l[2], l[3]) for l in leaves if l[0] - front < 0.05)


def main():
    lines = []
    for kit, names in KITS:
        for name in names:
            tris, subs, uvs = load(os.path.join(MODELS, kit, name + ".glb"))
            pts = tris.reshape(-1, 3)
            glo, ghi = pts.min(axis=0), pts.max(axis=0)
            # Unity's bounds: x mirrored.
            lo = np.array([-ghi[0], glo[1], glo[2]])
            hi = np.array([-glo[0], ghi[1], ghi[2]])
            grid = depths(tris, lo, hi)
            ds = doors(tris, subs, uvs, lo, hi)
            cells = "".join(chr(35 + v) for v in grid.flatten())
            door = ", ".join(f"{v:.3f}f" for d in ds for v in d)
            lines.append(f'            ["{kit}/{name}"] = new Front({lo[0]:.4f}f, {(hi - lo)[0]:.4f}f, {(hi - lo)[1]:.4f}f, {(hi - lo)[2]:.4f}f, {grid.shape[0]},\n'
                         f'                new float[] {{ {door} }},\n'
                         f'                @"{cells}"),')
    with open(OUT, "w") as f:
        f.write(f"""// Made by Tools~/streets/facades.py: don't edit, run it again (after changing a building model).
// What each shop-kit building's front is like, in the model's own terms (x across, y up, z front (-z) to
// back, as the library holds it): how far back of its front bound the wall is over a grid {COLUMNS} columns
// across and a row every {ROW} of height (in {STEPS}ths of the model's depth, rounded towards the front, one
// character a cell: (char)(35 + steps), '~' where there's nothing), and its front doors (x0, x1, top).
// Signs (Explore/SignLayout.cs) are laid out on these.

using System.Collections.Generic;

namespace Porchlight.Explore
{{
    public static class Facades
    {{
        public const int COLUMNS = {COLUMNS};
        /// <summary>How tall each row of the grid is (model units), from the ground up.</summary>
        public const float ROW = {ROW}f;
        /// <summary>How finely a cell's depth is kept: in this many steps of the model's depth.</summary>
        public const int STEPS = {STEPS};

        public sealed class Front
        {{
            /// <summary>The model's bounds: where x starts, and its size.</summary>
            public readonly float minX, width, height, depth;
            public readonly int rows;
            /// <summary>Its front doors: x0, x1, top, for each.</summary>
            public readonly float[] doors;
            /// <summary>Row by row from the ground up, COLUMNS a row.</summary>
            readonly string back;

            public Front(float minX, float width, float height, float depth, int rows, float[] doors, string back)
            {{
                this.minX = minX;
                this.width = width;
                this.height = height;
                this.depth = depth;
                this.rows = rows;
                this.doors = doors;
                this.back = back;
            }}

            /// <summary>How far back of the front bound the wall is in column i, row j (a share of the depth), or -1 where there's nothing. Rows over the grid are its top row's.</summary>
            public double Back(int i, int j)
            {{
                if (i < 0) i = 0;
                if (i >= COLUMNS) i = COLUMNS - 1;
                if (j < 0) j = 0;
                if (j >= rows) j = rows - 1;
                int v = back[j * COLUMNS + i] - 35;
                return v > STEPS ? -1 : (double)v / STEPS;
            }}
        }}

        static readonly Dictionary<string, Front> fronts = new Dictionary<string, Front>
        {{
{chr(10).join(lines)}
        }};

        /// <summary>A building model's front, or null for one it hasn't got.</summary>
        public static Front Of(string model) => model != null && fronts.TryGetValue(model, out var f) ? f : null;
    }}
}}
""")
    print(f"wrote {OUT}")


if __name__ == "__main__":
    main()

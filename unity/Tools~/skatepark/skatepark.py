# The skate park's pieces, exported to Models/skatepark/ as glTF:
#
#   blender --background --python unity/Tools~/skatepark/skatepark.py [-- previews-dir]
#
# (Blender's glTF exporter needs numpy: Blender for macOS bundles it; on Linux
# point PYTHONPATH at a numpy built for Blender's Python.)
#
# One Blender unit is one TILE: the game draws these at scale 1. Each ridable
# piece is a height profile h(v) along v (glTF +z, Blender -y) from v 0 at its
# run-in edge, extruded across its width W along u (x, centred on 0); where the
# profile steps, the face goes straight down. The game works out the ramps'
# surface from the same formulas (SkatePark.Surface), so they're written once,
# here, as PROFILES, the mesh is built from them, and the script prints each
# one sampled every 0.05 (and how far the built mesh strays from it, measured by
# casting rays down onto it) for the game's numbers to be checked against.
#
# The plaza, light grey concrete with darker edges:
#   quarter-pipe  W 3.0: a 0.5-radius arc to 70 degrees (lip 0.3290 at v 0.4698),
#                 a deck to v 0.75, a vertical back; steel coping on the lip
#   half-pipe     W 3.0, 2.9 long: a quarter pipe facing each way across a flat
#                 bottom (v 0.75 to 2.15), decks at both ends, coping on both lips
#   kicker        W 0.8, 0.6 long: h = 0.25 v, a steel plate on the slope
#   bank          W 2.4: h = 0.25 v to v 1.0, a deck at 0.25 to v 1.6
#   funbox        W 1.6, 2.8 long: up, a flat top at 0.2, down; a thin steel rail
#                 along the top's middle on two posts
#   ledge         0.3 across, 2.0 along, 0.1 high, steel edging on its top edges
#   rail          a round grind rail 2.0 along, its top 0.09 up, on three legs (decor)
# The track, packed brown dirt with darker ruts:
#   start-hill    W 1.4, 3.3 long, ridable from both ends (the track's a loop): a
#                 plank ramp up (h = 0.35 v) to a platform at 0.35 (v 1.0 to 1.8),
#                 then a cosine roll-in down to the ground at v 3.3. The start
#                 gate's two posts stand either side of the track at v 1.4 with a
#                 banner across between them, its underside 0.52 over the deck
#   rollers       W 1.4, 2.1 long: three humps 0.07 high
#   tabletop      W 1.4, 2.0 long: up to a flat top at 0.18, down
#   double        W 1.4, 2.8 long: two 0.16 humps with a gap between
#   berm          a half annulus round the origin on the v >= 0 side, radius 1.0 to
#                 2.4, banked h = 0.3 ((r - 1) / 1.4)^2, a vertical outer wall
# The yard:
#   gate          the park's double gate: 1.4 wide along x, 0.45 tall, steel mesh;
#                 the leaves are nodes "leaf-l" (hinged at x -0.7) and "leaf-r"
#                 (hinged at x +0.7), each swinging about its own y; posts each side
#   sign          "SKATE PARK" on a board on two posts, 1.2 wide, its top 0.6 up, facing +z
#   floodlight    a 0.9 pole with a lamp head facing +z

import json
import math
import os
import sys

import bpy
import bmesh
import mathutils
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
MODELS = os.path.normpath(os.path.join(HERE, "..", "..", "Assets", "Porchlight", "Models"))
OUT = os.path.join(MODELS, "skatepark")
V = mathutils.Vector
M = mathutils.Matrix


# --- The height profiles (the game's SkatePark.Surface uses the same) -------------------------

def q(v, R=0.5):
    """The quarter pipe: the arc to 70 degrees, then its deck."""
    lip_v = R * math.sin(math.radians(70))
    if v <= lip_v:
        return R - math.sqrt(max(R * R - v * v, 0.0))
    return R - math.sqrt(R * R - lip_v * lip_v)


QP_LIP_V = 0.5 * math.sin(math.radians(70))  # 0.4698
QP_LIP_H = q(QP_LIP_V)  # 0.3290


def half_pipe(v):
    if v <= 0.75:
        return q(0.75 - v)
    if v <= 2.15:
        return 0.0
    return q(v - 2.15)


def funbox(v):
    if v <= 0.8:
        return 0.25 * v
    if v <= 2.0:
        return 0.2
    return 0.2 - 0.25 * (v - 2.0)


def start_hill(v):
    if v <= 1.0:
        return 0.35 * v
    if v <= 1.8:
        return 0.35
    return 0.35 * (1 + math.cos(math.pi * (v - 1.8) / 1.5)) / 2


def tabletop(v):
    if v <= 0.6:
        return 0.3 * v
    if v <= 1.4:
        return 0.18
    return 0.18 - 0.3 * (v - 1.4)


def double(v):
    if v <= 0.5:
        return 0.32 * v
    if v <= 1.0:
        return 0.16 - 0.32 * (v - 0.5)
    if v <= 1.8:
        return 0.0
    if v <= 2.3:
        return 0.32 * (v - 1.8)
    return 0.16 - 0.32 * (v - 2.3)


def berm(r):
    return 0.3 * ((r - 1.0) / 1.4) ** 2


def linspace(a, b, n):
    return [a + (b - a) * i / n for i in range(n + 1)]


# name: (W, length, h(v), the v's the mesh is built on: every kink, and the curves finely sampled)
PROFILES = {
    "quarter-pipe": (3.0, 0.75, q, linspace(0, QP_LIP_V, 20) + [0.75]),
    "half-pipe": (3.0, 2.9, half_pipe, [0.0] + linspace(0.75 - QP_LIP_V, 0.75, 20) + linspace(2.15, 2.15 + QP_LIP_V, 20) + [2.9]),
    "kicker": (0.8, 0.6, lambda v: 0.25 * v, [0.0, 0.6]),
    "bank": (2.4, 1.6, lambda v: 0.25 * v if v <= 1.0 else 0.25, [0.0, 1.0, 1.6]),
    "funbox": (1.6, 2.8, funbox, [0.0, 0.8, 2.0, 2.8]),
    "ledge": (0.3, 2.0, lambda v: 0.1, [0.0, 2.0]),
    "start-hill": (1.4, 3.3, start_hill, linspace(0.0, 1.0, 10) + [1.8 + 1.5 * i / 20 for i in range(21)]),
    "rollers": (1.4, 2.1, lambda v: 0.035 * (1 - math.cos(2 * math.pi * v / 0.7)), linspace(0.0, 2.1, 42)),
    "tabletop": (1.4, 2.0, tabletop, [0.0, 0.6, 1.4, 2.0]),
    "double": (1.4, 2.8, double, [0.0, 0.5, 1.0, 1.8, 2.3, 2.8]),
}
BERM_R0, BERM_R1, BERM_SEG = 1.0, 2.4, 32
DIRT = {"start-hill", "rollers", "tabletop", "double", "berm"}


def clear():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    MATS.clear()


MATS = {}


def material(name, rgb, rough=0.8, metal=0.0, emit=0.0):
    if name in MATS:
        return MATS[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*rgb, 1)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal
    if emit > 0:
        bsdf.inputs["Emission Color"].default_value = (*rgb, 1)
        bsdf.inputs["Emission Strength"].default_value = emit
    MATS[name] = m
    return m


def palette():
    return {
        "concrete": material("Concrete", (0.74, 0.74, 0.72), rough=0.9),
        "edge": material("Concrete Edge", (0.48, 0.48, 0.47), rough=0.9),
        "steel": material("Steel", (0.72, 0.74, 0.78), rough=0.3, metal=0.8),
        "plate": material("Steel Plate", (0.55, 0.57, 0.6), rough=0.45, metal=0.7),
        "dirt": material("Packed Dirt", (0.55, 0.36, 0.2), rough=1.0),
        "dirt_edge": material("Dirt Edge", (0.42, 0.27, 0.15), rough=1.0),
        "rut": material("Dirt Rut", (0.38, 0.24, 0.13), rough=1.0),
        "wood": material("Planks", (0.66, 0.47, 0.27), rough=0.85),
        "wood_dark": material("Plank Gaps", (0.42, 0.29, 0.16), rough=0.9),
        "paint": material("Gate Green", (0.18, 0.42, 0.3), rough=0.5, metal=0.3),
        "banner": material("Banner Orange", (0.95, 0.5, 0.12), rough=0.7),
        "white": material("Sign White", (0.96, 0.95, 0.9), rough=0.6),
        "sign": material("Sign Blue", (0.12, 0.35, 0.7), rough=0.6),
        "post": material("Post Grey", (0.3, 0.31, 0.33), rough=0.5, metal=0.5),
        "lamp": material("Lamp Glow", (1.0, 0.95, 0.75), rough=0.2, emit=4.0),
    }


# --- Shapes ------------------------------------------------------------------------------------

def place(bm, scale=(1, 1, 1), rot=None, at=(0, 0, 0)):
    m = M.Translation(V(at))
    if rot is not None:
        m = m @ rot
    m = m @ M.Diagonal(V((*scale, 1)))
    bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
    return bm


def box(size, at=(0, 0, 0), rot=None):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    return place(bm, size, rot, at)


def tube(a, b, r1, r2=None, seg=8, caps=True):
    a, b = V(a), V(b)
    r2 = r1 if r2 is None else r2
    d = b - a
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=caps, segments=seg, radius1=r1, radius2=r2, depth=d.length)
    rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
    return place(bm, (1, 1, 1), rot, (a + b) / 2)


def face(bm, pts, hint):
    """A face through pts, turned to face along `hint` (the game draws one side only)."""
    f = bm.faces.new([bm.verts.new(p) for p in pts])
    f.normal_update()
    if f.normal.dot(V(hint)) < 0:
        f.normal_flip()
    return f


def B(u, v, h):
    """Piece coordinates (across, along, up) to Blender's."""
    return V((u, -v, h))


def mesh(name, pieces, parent=None, at=(0, 0, 0)):
    """One mesh object of [(bmesh, material)], its geometry in model coordinates, its origin at `at`."""
    whole = bmesh.new()
    mats = []
    for bm, mat in pieces:
        if mat not in mats:
            mats.append(mat)
        for f in bm.faces:
            f.material_index = mats.index(mat)
        me = bpy.data.meshes.new("tmp")
        bm.to_mesh(me)
        bm.free()
        whole.from_mesh(me)
        bpy.data.meshes.remove(me)
    bmesh.ops.remove_doubles(whole, verts=whole.verts, dist=1e-6)
    bmesh.ops.translate(whole, verts=whole.verts, vec=-V(at))
    whole.normal_update()
    me = bpy.data.meshes.new(name)
    whole.to_mesh(me)
    whole.free()
    for p in me.polygons:
        p.use_smooth = False
    for m in mats:
        me.materials.append(m)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    if parent is not None:
        ob.parent = parent
    ob.location = at
    return ob


def profile_solid(W, vs, h, top_mat, side_mat, top_for=None):
    """The profile extruded across W: its top, the two sides down to the ground, and straight walls
    wherever it starts or ends above the ground. top_for(v) can pick the top's material per strip."""
    tops = {}
    sides = bmesh.new()
    hs = [h(v) for v in vs]
    for (v0, h0), (v1, h1) in zip(zip(vs, hs), zip(vs[1:], hs[1:])):
        mat = top_for((v0 + v1) / 2) if top_for else top_mat
        bm = tops.setdefault(mat, bmesh.new())
        face(bm, [B(-W / 2, v0, h0), B(W / 2, v0, h0), B(W / 2, v1, h1), B(-W / 2, v1, h1)], (0, 0, 1))
        for s in (-1, 1):
            pts = [B(s * W / 2, v0, 0), B(s * W / 2, v1, 0), B(s * W / 2, v1, h1), B(s * W / 2, v0, h0)]
            if h0 < 1e-9 and h1 < 1e-9:
                continue
            if h0 < 1e-9:
                pts = pts[:3]
            elif h1 < 1e-9:
                pts = [pts[0], pts[1], pts[3]]
            face(sides, pts, (s, 0, 0))
    if hs[0] > 1e-9:
        face(sides, [B(-W / 2, vs[0], 0), B(W / 2, vs[0], 0), B(W / 2, vs[0], hs[0]), B(-W / 2, vs[0], hs[0])], (0, 1, 0))
    if hs[-1] > 1e-9:
        face(sides, [B(-W / 2, vs[-1], 0), B(W / 2, vs[-1], 0), B(W / 2, vs[-1], hs[-1]), B(-W / 2, vs[-1], hs[-1])], (0, -1, 0))
    return [(bm, m) for m, bm in tops.items()] + [(sides, side_mat)]


def drape(u0, u1, v0, v1, h, mat, lift=0.003, n=None, vs=None):
    """A strip lying on the profile (ruts, plank seams), from u0 to u1 across and v0 to v1 along."""
    bm = bmesh.new()
    if vs is None:
        n = n or max(2, int((v1 - v0) / 0.05))
        vs = linspace(v0, v1, n)
    for a, b in zip(vs, vs[1:]):
        face(bm, [B(u0, a, h(a) + lift), B(u1, a, h(a) + lift), B(u1, b, h(b) + lift), B(u0, b, h(b) + lift)], (0, 0, 1))
    return (bm, mat)


def ruts(W, L, h, P, vs):
    """Two darker wheel ruts along a dirt piece, a little off its middle, and a scuff across."""
    out = []
    for u in (-0.22, 0.2):
        fine = sorted(set([v for v in vs if 0.02 <= v <= L - 0.02] + linspace(0.02, L - 0.02, max(4, int(L / 0.05)))))
        out.append(drape(u - 0.035, u + 0.035, 0.02, L - 0.02, h, P["rut"], vs=fine))
    return out


# --- The pieces ---------------------------------------------------------------------------------

def coping(W, v, h, P):
    """A steel pipe along a lip, its top just proud of the deck."""
    return (tube(B(-W / 2, v + 0.012, h - 0.017), B(W / 2, v + 0.012, h - 0.017), 0.02, seg=8), P["steel"])


def build_profile_piece(name, P):
    W, L, h, vs = PROFILES[name]
    dirt = name in DIRT
    top, side = (P["dirt"], P["dirt_edge"]) if dirt else (P["concrete"], P["edge"])
    top_for = None
    if name == "kicker":
        top_for = lambda v: P["plate"]
    if name == "start-hill":
        top_for = lambda v: P["wood"] if v < 1.0 else P["dirt"]
    pieces = profile_solid(W, vs, h, top, side, top_for)
    if name == "quarter-pipe":
        pieces.append(coping(W, QP_LIP_V, QP_LIP_H, P))
    if name == "half-pipe":
        # The pipe sits on the deck side of each lip.
        pieces.append((tube(B(-W / 2, 0.75 - QP_LIP_V - 0.012, QP_LIP_H - 0.017), B(W / 2, 0.75 - QP_LIP_V - 0.012, QP_LIP_H - 0.017), 0.02, seg=8), P["steel"]))
        pieces.append(coping(W, 2.15 + QP_LIP_V, QP_LIP_H, P))
    if name in ("quarter-pipe", "half-pipe", "bank", "funbox"):
        # A darker concrete band where the flat run-in meets the ramp.
        pass
    if name == "kicker":
        # The plate's welded edges and two cross ribs.
        for s in (-1, 1):
            u0, u1 = sorted((s * W / 2, s * (W / 2 - 0.02)))
            pieces.append(drape(u0, u1, 0.0, L, h, P["steel"], lift=0.002, n=2))
        for v in (0.2, 0.4):
            pieces.append(drape(-W / 2, W / 2, v - 0.008, v + 0.008, h, P["steel"], lift=0.002, n=1))
    if name == "funbox":
        top_h = 0.2 + 0.06
        pieces.append((tube(B(0, 0.85, top_h), B(0, 1.95, top_h), 0.012, seg=8), P["steel"]))
        for v in (0.95, 1.85):
            pieces.append((tube(B(0, v, 0.2), B(0, v, top_h), 0.008, seg=6), P["steel"]))
    if name == "ledge":
        for s in (-1, 1):
            pieces.append((box((0.02, L, 0.02), at=B(s * (W / 2 - 0.006), L / 2, 0.1 - 0.006)), P["steel"]))
    if name == "start-hill":
        # Plank seams across the ramp, low side rails along the platform, the gate's posts and banner.
        for i in range(1, 10):
            v = i * 0.1
            pieces.append(drape(-W / 2, W / 2, v - 0.006, v + 0.006, h, P["wood_dark"], lift=0.002, n=1))
        for s in (-1, 1):
            x = s * (W / 2 + 0.02)
            pieces.append((tube(B(x, 1.0, 0.35 + 0.12), B(x, 1.8, 0.35 + 0.12), 0.012, seg=6), P["wood"]))
            for v in (1.0, 1.8):
                pieces.append((box((0.03, 0.03, 0.47), at=B(x, v, 0.235)), P["wood"]))
            # The start gate's posts, off the track either side at v 1.4, ground to banner.
            pieces.append((tube(B(s * (W / 2 + 0.08), 1.4, 0.0), B(s * (W / 2 + 0.08), 1.4, 0.35 + 0.62), 0.025, seg=8), P["post"]))
            pieces.append((box((0.06, 0.06, 0.03), at=B(s * (W / 2 + 0.08), 1.4, 0.35 + 0.635)), P["post"]))
        pieces.append((box((W + 0.16, 0.015, 0.08), at=B(0, 1.4, 0.35 + 0.56)), P["banner"]))
        for k, x in enumerate(linspace(-0.55, 0.55, 5)):
            pieces.append((box((0.12, 0.018, 0.03), at=B(x, 1.4, 0.35 + 0.56)), P["white"] if k % 2 == 0 else P["banner"]))
        # Packed dirt under the platform's ends shows as the edge; stakes holding the ramp's planks.
        for s in (-1, 1):
            for v in (0.3, 0.7):
                pieces.append((box((0.025, 0.025, h(v) + 0.02), at=B(s * (W / 2 + 0.012), v, (h(v) + 0.02) / 2)), P["wood_dark"]))
    if dirt:
        pieces += ruts(W, L, h, P, vs)
    return mesh(name, pieces)


def build_berm(P):
    """A banked turn: the half annulus on the v >= 0 side, radius 1.0 to 2.4, h rising as r^2 to an
    upright outer wall. Its two cut ends (along v 0) go straight down."""
    rs = linspace(BERM_R0, BERM_R1, 12)
    th = linspace(0.0, math.pi, BERM_SEG)
    top = bmesh.new()
    sides = bmesh.new()

    def pt(r, t, hh):
        return B(r * math.cos(t), r * math.sin(t), hh)

    for t0, t1 in zip(th, th[1:]):
        for r0, r1 in zip(rs, rs[1:]):
            face(top, [pt(r0, t0, berm(r0)), pt(r1, t0, berm(r1)), pt(r1, t1, berm(r1)), pt(r0, t1, berm(r0))], (0, 0, 1))
        tm = (t0 + t1) / 2
        face(sides, [pt(BERM_R1, t0, 0), pt(BERM_R1, t1, 0), pt(BERM_R1, t1, berm(BERM_R1)), pt(BERM_R1, t0, berm(BERM_R1))],
             (math.cos(tm), -math.sin(tm), 0))
    for t in (0.0, math.pi):
        for r0, r1 in zip(rs, rs[1:]):
            pts = [pt(r0, t, 0), pt(r1, t, 0), pt(r1, t, berm(r1)), pt(r0, t, berm(r0))]
            if berm(r0) < 1e-9:
                pts = pts[:3]
            face(sides, pts, (0, 1, 0))
    pieces = [(top, P["dirt"]), (sides, P["dirt_edge"])]
    # Ruts round the bend, on the bank.
    for r in (1.45, 1.9):
        bm = bmesh.new()
        for t0, t1 in zip(th, th[1:]):
            a, b = r - 0.035, r + 0.035
            face(bm, [pt(a, t0, berm(a) + 0.003), pt(b, t0, berm(b) + 0.003), pt(b, t1, berm(b) + 0.003), pt(a, t1, berm(a) + 0.003)], (0, 0, 1))
        pieces.append((bm, P["rut"]))
    return mesh("berm", pieces)


def build_rail(P):
    L, top, r = 2.0, 0.09, 0.016
    pieces = [(tube(B(0, 0.0, top - r), B(0, L, top - r), r, seg=10), P["steel"])]
    for v in (0.15, 1.0, 1.85):
        pieces.append((tube(B(0, v, 0.0), B(0, v, top - r), 0.01, seg=6), P["post"]))
        pieces.append((box((0.06, 0.06, 0.006), at=B(0, v, 0.003)), P["post"]))
    return mesh("rail", pieces)


def leaf(P, sign):
    """A gate leaf, hinged at x = sign * 0.7, reaching to the middle: a frame and a steel mesh."""
    w, h, bottom = 0.69, 0.45, 0.02
    pieces = []
    x0, x1 = sign * 0.7, sign * 0.01
    frame = [((x0, bottom), (x1, bottom)), ((x0, h), (x1, h)), ((x0, bottom), (x0, h)), ((x1, bottom), (x1, h))]
    for (ax, az), (bx, bz) in frame:
        pieces.append((tube(V((ax, 0, az)), V((bx, 0, bz)), 0.012, seg=6), P["paint"]))
    for i in range(1, 12):
        x = x0 + (x1 - x0) * i / 12
        pieces.append((box((0.005, 0.005, h - bottom), at=(x, 0, (h + bottom) / 2)), P["post"]))
    for i in range(1, 6):
        z = bottom + (h - bottom) * i / 6
        pieces.append((box((w, 0.005, 0.005), at=((x0 + x1) / 2, 0, z)), P["post"]))
    # Hinge knuckles and, on the right leaf, the latch.
    for z in (0.08, 0.38):
        pieces.append((tube(V((x0, 0, z - 0.03)), V((x0, 0, z + 0.03)), 0.018, seg=6), P["post"]))
    if sign > 0:
        pieces.append((box((0.05, 0.03, 0.03), at=(x1 - sign * 0.01, 0, 0.25)), P["steel"]))
    return pieces


def build_gate(P):
    root = bpy.data.objects.new("gate", None)
    bpy.context.scene.collection.objects.link(root)
    posts = []
    for s in (-1, 1):
        posts.append((box((0.05, 0.05, 0.52), at=(s * 0.73, 0, 0.26)), P["paint"]))
        posts.append((box((0.07, 0.07, 0.02), at=(s * 0.73, 0, 0.53)), P["paint"]))
        posts.append((ball_cap(V((s * 0.73, 0, 0.55))), P["paint"]))
    mesh("gate-posts", posts, parent=root)
    mesh("leaf-l", leaf(P, -1), parent=root, at=(-0.7, 0, 0))
    mesh("leaf-r", leaf(P, 1), parent=root, at=(0.7, 0, 0))
    return root


def ball_cap(at):
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=8, v_segments=4, radius=0.025)
    return place(bm, at=at)


def build_sign(P):
    W, top = 1.2, 0.6
    board_h, board_t = 0.24, 0.03
    zc = top - board_h / 2
    pieces = [(box((W, board_t, board_h), at=(0, 0, zc)), P["sign"]),
              (box((W + 0.04, board_t + 0.01, 0.025), at=(0, 0, top - 0.0125)), P["white"]),
              (box((W + 0.04, board_t + 0.01, 0.025), at=(0, 0, top - board_h + 0.0125)), P["white"])]
    for s in (-1, 1):
        pieces.append((box((0.05, 0.05, top - 0.02), at=(s * (W / 2 - 0.08), board_t / 2 + 0.03, (top - 0.02) / 2)), P["post"]))
    # The letters: Blender's own font, extruded, turned to stand on the board's front (-y), white.
    curve = bpy.data.curves.new("letters", "FONT")
    curve.body = "SKATE PARK"
    curve.size = 0.15
    curve.extrude = 0.006
    curve.align_x = "CENTER"
    curve.align_y = "CENTER"
    curve.fill_mode = "BOTH"
    curve.resolution_u = 2
    txt = bpy.data.objects.new("letters", curve)
    bpy.context.scene.collection.objects.link(txt)
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(txt.evaluated_get(dg))
    bm = bmesh.new()
    bm.from_mesh(me)
    bpy.data.objects.remove(txt)
    bpy.data.meshes.remove(me)
    lo = V((min(v.co.x for v in bm.verts), min(v.co.y for v in bm.verts), 0))
    hi = V((max(v.co.x for v in bm.verts), max(v.co.y for v in bm.verts), 0))
    scale = min(1.0, (W - 0.12) / (hi.x - lo.x))
    centre = (lo + hi) / 2
    bmesh.ops.translate(bm, verts=bm.verts, vec=-centre)
    place(bm, scale=(scale, scale, 1), rot=M.Rotation(math.pi / 2, 4, "X"), at=(0, -board_t / 2 - 0.006, zc))
    bmesh.ops.triangulate(bm, faces=bm.faces)
    pieces.append((bm, P["white"]))
    return mesh("sign", pieces)


def build_floodlight(P):
    H = 0.9
    pieces = [(tube((0, 0, 0), (0, 0, H), 0.022, 0.016, seg=8), P["post"]),
              (box((0.1, 0.1, 0.02), at=(0, 0, 0.01)), P["post"]),
              (tube((0, 0, H - 0.02), (0, -0.06, H + 0.02), 0.01, seg=6), P["post"])]
    # The head: a box tipped a little down, its glowing face to the front (-y, glTF +z).
    tilt = M.Rotation(math.radians(-15), 4, "X")
    head = V((0, -0.08, H + 0.02))
    pieces.append((box((0.16, 0.06, 0.1), at=head, rot=tilt), P["post"]))
    pieces.append((box((0.14, 0.01, 0.085), at=head + tilt.to_3x3() @ V((0, -0.031, 0)), rot=tilt), P["lamp"]))
    return mesh("floodlight", pieces)


# --- Export, checks, previews ---------------------------------------------------------------------

def export(path):
    bpy.context.view_layer.update()
    bpy.ops.object.select_all(action="DESELECT")
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", export_apply=True, export_yup=True,
                              export_animations=False, export_lights=False, export_cameras=False, export_materials="EXPORT")
    print(f"wrote {path}")


def surface_error(ob, h, L, W):
    """How far the built mesh's top strays from h(v): rays cast down at u +-0.3 W and 0.42 W (clear of
    the ruts and the funbox's rail), every 0.01 along. Plank seams and plate ribs lie 0.002 proud, and the
    coping's top 0.003 over the lip, so up to 0.005 is the mesh matching."""
    dg = bpy.context.evaluated_depsgraph_get()
    tree = BVHTree.FromObject(ob, dg)
    worst = 0.0
    for i in range(0, int(round(L * 100)) + 1):
        v = min(max(i / 100, 1e-4), L - 1e-4)
        for u in (0.3 * W, -0.3 * W, 0.42 * W):
            hit = tree.ray_cast(V((u, -v, h(v) + 0.3)), V((0, 0, -1)))  # from just over it: under the start gate's banner
            if hit[0] is None:
                return float("inf")
            worst = max(worst, abs(hit[0].z - h(v)))
    return worst


def berm_error(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    tree = BVHTree.FromObject(ob, dg)
    worst = 0.0
    for i in range(0, 141):
        r = min(max(1.0 + i / 100, 1.0001), 2.39)  # the outer wall is chords, 3 mm inside the circle midway
        for t in (0.3, math.pi / 2, 2.5):
            hit = tree.ray_cast(V((r * math.cos(t), -r * math.sin(t), 5.0)), V((0, 0, -1)))
            if hit[0] is None:
                print(f"berm: no surface at r {r:.4f}, angle {t:.3f}")
                return float("inf")
            worst = max(worst, abs(hit[0].z - berm(r)))
    return worst


def tris(path):
    """Triangles in an exported glb."""
    data = open(path, "rb").read()
    import struct
    n = struct.unpack("<I", data[12:16])[0]
    g = json.loads(data[20:20 + n])
    total = 0
    for m in g["meshes"]:
        for p in m["primitives"]:
            total += g["accessors"][p["indices"]]["count"] // 3
    return total, g


def scene_bounds():
    lo, hi = V((1e9,) * 3), V((-1e9,) * 3)
    for ob in bpy.context.scene.objects:
        if ob.type != "MESH" or ob.name == "preview-ground":
            continue
        for v in ob.data.vertices:
            p = ob.matrix_world @ v.co
            lo = V((min(lo.x, p.x), min(lo.y, p.y), min(lo.z, p.z)))
            hi = V((max(hi.x, p.x), max(hi.y, p.y), max(hi.z, p.z)))
    return lo, hi


def preview(path, yaw=-35, pitch=25, lens=50, pad=1.1):
    """A render to look at the piece by (not shipped): a 3/4 view from the front-right, framed to fit."""
    bpy.context.view_layer.update()
    scene = bpy.context.scene
    lo, hi = scene_bounds()
    centre = (lo + hi) / 2
    radius = (hi - lo).length / 2
    cam_data = bpy.data.cameras.new("preview-cam")
    cam_data.lens = lens
    cam = bpy.data.objects.new("preview-cam", cam_data)
    scene.collection.objects.link(cam)
    fov = 2 * math.atan(18 / lens)
    dist = radius * pad / math.sin(fov / 2)
    a, p = math.radians(yaw - 90), math.radians(pitch)
    cam.location = centre + V((math.cos(a) * math.cos(p), math.sin(a) * math.cos(p), math.sin(p))) * dist
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    cam_data.clip_start = dist * 0.01
    cam_data.clip_end = dist * 10
    scene.camera = cam
    sun = bpy.data.lights.new("preview-sun", "SUN")
    sun.energy = 3.5
    sun.angle = math.radians(8)
    sun_ob = bpy.data.objects.new("preview-sun", sun)
    sun_ob.rotation_euler = (math.radians(40), math.radians(15), math.radians(-30))
    scene.collection.objects.link(sun_ob)
    gm = bpy.data.meshes.new("preview-ground")
    s = radius * 20
    gm.from_pydata([(-s, -s, -0.001), (s, -s, -0.001), (s, s, -0.001), (-s, s, -0.001)], [], [(0, 1, 2, 3)])
    gm.materials.append(material("preview-ground", (0.45, 0.6, 0.35), rough=1.0))
    gob = bpy.data.objects.new("preview-ground", gm)
    scene.collection.objects.link(gob)
    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.6, 0.7, 0.85, 1)
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.9
    scene.world = world
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 24
    scene.cycles.device = "CPU"
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 640
    scene.render.resolution_y = 480
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    for ob in (cam, sun_ob, gob):
        bpy.data.objects.remove(ob)
    print(f"preview {path}")


def contact_sheet(paths, out, cols=4):
    import numpy as np
    imgs = []
    for p in paths:
        im = bpy.data.images.load(p)
        w, h = im.size
        a = np.empty(w * h * 4, dtype=np.float32)
        im.pixels.foreach_get(a)
        imgs.append(a.reshape(h, w, 4))
        bpy.data.images.remove(im)
    h, w = imgs[0].shape[:2]
    rows = (len(imgs) + cols - 1) // cols
    sheet = np.ones((rows * h, cols * w, 4), dtype=np.float32)
    for i, a in enumerate(imgs):
        r, c = divmod(i, cols)
        sheet[(rows - 1 - r) * h:(rows - r) * h, c * w:(c + 1) * w] = a
    img = bpy.data.images.new("sheet", cols * w, rows * h, alpha=True)
    img.pixels.foreach_set(sheet.ravel())
    img.filepath_raw = out
    img.file_format = "PNG"
    img.save()
    print(f"contact sheet {out}: {', '.join(os.path.splitext(os.path.basename(p))[0] for p in paths)}")


def r4(x):
    return round(x, 4)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    previews = argv[0] if argv else None
    if previews:
        os.makedirs(previews, exist_ok=True)
    os.makedirs(OUT, exist_ok=True)
    report = {}
    failures = []
    shots = []
    names = list(PROFILES) + ["berm", "rail", "gate", "sign", "floodlight"]
    for name in names:
        clear()
        P = palette()
        if name in PROFILES:
            ob = build_profile_piece(name, P)
            W, L, h, _ = PROFILES[name]
            err = surface_error(ob, h, L, W)
            n = int(round(L / 0.05))
            report[name] = {"W": W, "L": L, "mesh_max_error": r4(err),
                            "samples": [[r4(i * 0.05), r4(h(i * 0.05))] for i in range(n + 1)]}
            if err > 0.005:
                failures.append(f"{name}: mesh strays {err:.4f} from its profile")
        elif name == "berm":
            ob = build_berm(P)
            err = berm_error(ob)
            report[name] = {"r0": BERM_R0, "r1": BERM_R1, "mesh_max_error": r4(err),
                            "samples_r_h": [[r4(BERM_R0 + i * 0.05), r4(berm(BERM_R0 + i * 0.05))] for i in range(29)]}
            if err > 0.005:
                failures.append(f"berm: mesh strays {err:.4f} from its profile")
        elif name == "rail":
            build_rail(P)
        elif name == "gate":
            build_gate(P)
        elif name == "sign":
            build_sign(P)
        else:
            build_floodlight(P)
        path = os.path.join(OUT, f"{name}.glb")
        export(path)
        count, g = tris(path)
        node_names = [n.get("name") for n in g["nodes"]]
        if name == "gate":
            for need in ("leaf-l", "leaf-r"):
                if need not in node_names:
                    failures.append(f"gate: no node '{need}'")
        print(f"{name}: {count} triangles, nodes {node_names}")
        if name in report:
            report[name]["triangles"] = count
        if previews:
            shots.append(os.path.join(previews, f"{name}.png"))
            if name == "gate":
                # The leaves swung half open, to see they hinge where they should.
                bpy.data.objects["leaf-l"].rotation_euler = (0, 0, math.radians(-50))
                bpy.data.objects["leaf-r"].rotation_euler = (0, 0, math.radians(50))
            # The ramps from their run-in side (v 0, glTF -z), where a rider comes at them; the rest from the front.
            ridden = name in PROFILES or name == "berm"
            preview(shots[-1], yaw=145 if ridden else -30, pitch=30 if ridden else 20)
    if previews:
        contact_sheet(shots, os.path.join(previews, "skatepark-contact.png"), cols=5)
    print("SKATEPARK-PROFILES-BEGIN")
    print(json.dumps(report))
    print("SKATEPARK-PROFILES-END")
    if failures:
        print("FAILURES:\n  " + "\n  ".join(failures))
        sys.stdout.flush()
        sys.exit(1)


try:
    main()
except SystemExit:
    raise
except Exception:
    import traceback
    traceback.print_exc()
    sys.stdout.flush()
    sys.exit(1)

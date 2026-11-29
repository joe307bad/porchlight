# A park's furniture and a playground, exported to Models/props/ as glTF for
# the model library (Editor/Library.cs, Catalog.PARK):
#
#   blender --background --python unity/Tools~/park/park.py
#
# In the house style of the Kenney kits (Tools~/streets/kenney.py): stout,
# chamfered and bright, as toy-like as the kits' houses and cars.
#
#   park-bench      a bench of three fat wooden slats on chunky slate ends,
#                   two slats for its back. 1.8 m long, the seat 0.45 m up.
#   picnic-table    a wooden picnic table with its benches joined on, on two
#                   A-frames of thick crossed legs. 1.8 m long, the top 0.76 m up.
#   slide           a playground slide: a platform 1.5 m up on four stout blue
#                   posts under a pointed red roof, a ladder up the back, solid
#                   side panels, and a wide yellow chute curving down to a run-out.
#   swings          an A-frame swing set, 2.3 m to the bar, with two seats.
#                   Each seat and its chains is a node of its own ("seat-1",
#                   "seat-2"), its origin on the bar where it hangs, so the
#                   game can swing it by turning it about its x.
#   climbing-frame  a jungle gym: a lattice of thick bars three cells by two
#                   and three high, 0.6 m a cell, with a deck in the middle.
#   seesaw          a seesaw on its stand: the beam, seats and handles are a
#                   node ("beam") with its origin on the pivot 0.5 m up, so
#                   the game can tip it about its z (glTF's terms).
#   spinner         a playground roundabout: a 2 m deck of red and yellow
#                   sectors on its hub, with grab rails. The deck and rails
#                   are a node ("deck") with its origin at the hub, so the game
#                   can turn it about its y (glTF's terms).
#   park-bin        a park's litter bin: a fat green drum with a slate band,
#                   under a domed lid, the opening dark under the lid.
#
# Blender is z-up with the front facing -y; the glTF exporter turns that into
# y-up facing +z, as the library's cars face. Each stands on the ground at the
# origin, its footprint centred on it. Sizes are metres, as they are; the game
# is 4 m a tile and draws the street models at 0.2 tiles a metre. Each prints
# its size (wide along x, deep along y, high) as it's made.

import math
import os
import sys

import bmesh
import bpy
import mathutils

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "streets"))
from kenney import (BLUE, CHARCOAL, GREEN, GREEN_DARK, ORANGE, PEACH, RED, SAND, SLATE, SLATE_DARK, SLATE_PALE,  # noqa: E402
                    YELLOW, chunk, drum, paint, rod, spire)
from shapes import V, bezier, bounds, clear, export, footprint, node, plate, root, sweep, tube  # noqa: E402


def palette():
    return {
        "wood": paint("park wood", PEACH),
        "wood_light": paint("park wood light", SAND),
        "iron": paint("park iron", SLATE_DARK),
        "red": paint("play red", RED),
        "yellow": paint("play yellow", YELLOW),
        "blue": paint("play blue", BLUE),
        "green": paint("play green", GREEN),
        "orange": paint("play orange", ORANGE),
        "steel": paint("play steel", SLATE),
        "rubber": paint("rubber", CHARCOAL),
        "bin": paint("bin green", GREEN_DARK),
        "dark": paint("bin dark", 0x2a2b30),
        "concrete": paint("concrete", SLATE_PALE),
    }


def turned(angle):
    """A turn about x (leaning a slat back)."""
    return mathutils.Matrix.Rotation(angle, 4, "X")


def channel(path, width, wall, height, thick):
    """A slide's chute: a U-section `width` wide inside, its walls `height` high, swept along a path in the y-z plane."""
    pts = [V(p) for p in path]
    a, b = width / 2, width / 2 + wall
    section = [(-b, height), (-b, -thick), (b, -thick), (b, height), (a, height), (a, 0), (-a, 0), (-a, height)]
    bm = bmesh.new()
    rings = []
    for i, p in enumerate(pts):
        t = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        side = V((1, 0, 0))
        up = side.cross(t).normalized()
        if up.z < 0:
            up = -up
        rings.append([bm.verts.new(p + side * u + up * v) for u, v in section])
    n = len(section)
    for r0, r1 in zip(rings, rings[1:]):
        for k in range(n):
            j = (k + 1) % n
            bm.faces.new((r0[k], r0[j], r1[j], r1[k]))
    bm.faces.new(list(reversed(rings[0])))
    bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def park_bench(P):
    parts = []
    for s in (1, -1):
        x = 0.8 * s
        # A chunky slate end: a solid leg front and back, the seat rail, the back's upright and an armrest.
        parts += [
            (chunk((0.1, 0.1, 0.45), at=(x, -0.2, 0.225), cut=0.02), P["iron"]),
            (chunk((0.1, 0.1, 0.45), at=(x, 0.2, 0.225), cut=0.02), P["iron"]),
            (chunk((0.1, 0.56, 0.08), at=(x, 0.0, 0.41), cut=0.02), P["iron"]),
            (chunk((0.1, 0.1, 0.5), at=(x, 0.24, 0.66), rot=turned(-0.25), cut=0.02), P["iron"]),
            (chunk((0.12, 0.5, 0.07), at=(x, 0.0, 0.66), cut=0.02), P["iron"]),
            (chunk((0.1, 0.1, 0.2), at=(x, -0.2, 0.55), cut=0.02), P["iron"]),
        ]
    for k in range(3):
        parts.append((chunk((1.8, 0.16, 0.07), at=(0, -0.18 + k * 0.17, 0.48), cut=0.02), P["wood"]))
    for k in range(2):
        f = 0.35 + k * 0.45
        parts.append((chunk((1.8, 0.17, 0.06), at=(0, 0.2 + 0.11 * f + 0.03, 0.5 + 0.38 * f), rot=turned(-0.3), cut=0.02), P["wood"]))
    node("park-bench", parts)


def picnic_table(P):
    parts = []
    # The top: three fat planks along its length.
    for k in range(3):
        parts.append((chunk((1.8, 0.24, 0.07), at=(0, -0.25 + k * 0.25, 0.74), cut=0.02), P["wood_light"]))
    # The benches: one wide plank each side.
    for s in (1, -1):
        parts.append((chunk((1.8, 0.3, 0.07), at=(0, s * 0.62, 0.44), cut=0.02), P["wood_light"]))
    for x in (0.62, -0.62):
        # The A-frame: two thick crossed legs, the bench bearer through them, and a bearer under the top.
        for s in (1, -1):
            parts.append((sweep([(x, s * 0.62, 0), (x, -s * 0.2, 0.72)], 0.055, seg=4), P["wood"]))
        parts.append((chunk((0.1, 1.6, 0.1), at=(x, 0, 0.37), cut=0.02), P["wood"]))
        parts.append((chunk((0.1, 0.8, 0.08), at=(x, 0, 0.67), cut=0.02), P["wood"]))
    node("picnic-table", parts)


def slide(P):
    parts = []
    deck_z, back, front = 1.5, 1.25, 0.45
    mid = (back + front) / 2
    # Four stout posts up to the roof, the platform between them, solid side panels and a pointed roof.
    for x in (0.4, -0.4):
        for y in (front, back):
            parts.append((chunk((0.12, 0.12, 2.45), at=(x, y, 1.225), cut=0.03), P["blue"]))
        parts.append((chunk((0.06, back - front, 0.5), at=(x, mid, deck_z + 0.3), cut=0.02), P["orange"]))
    parts.append((chunk((0.92, back - front + 0.12, 0.1), at=(0, mid, deck_z - 0.05), cut=0.03), P["yellow"]))
    parts.append((chunk((1.0, back - front + 0.2, 0.08), at=(0, mid, 2.48), cut=0.03), P["red"]))
    parts.append((spire(2.52, 3.0, 0.72, at=(0, mid), seg=4), P["red"]))
    parts.append((drum(3.0, 3.12, 0.06, at=(0, mid), seg=6), P["yellow"]))
    # The ladder up the back, leaning in: chunky rails and rungs.
    foot, top = back + 0.6, back
    for x in (0.28, -0.28):
        parts.append((sweep([(x, foot, 0), (x, top, deck_z + 0.08)], 0.05, seg=4), P["blue"]))
    for k in range(1, 6):
        f = k / 6
        parts.append((rod((-0.28, foot + (top - foot) * f, deck_z * f), (0.28, foot + (top - foot) * f, deck_z * f), 0.035, seg=6), P["yellow"]))
    # The chute: wide, down from the platform's front edge in a curve, and a flat run-out at the foot.
    path = bezier((0, front + 0.02, deck_z), (0, front - 0.7, deck_z - 0.15), (0, -1.3, 0.38), (0, -1.85, 0.32), 10)
    path.append(V((0, -2.15, 0.32)))
    parts.append((channel(path, 0.56, 0.07, 0.2, 0.05), P["yellow"]))
    for x in (0.3, -0.3):
        parts.append((chunk((0.09, 0.09, 0.3), at=(x, -1.95, 0.15), cut=0.02), P["blue"]))
    node("slide", parts)


def swings(P):
    top = 2.3
    frame = root("swings")
    parts = [(drum(-1.6, 1.6, 0.08, seg=8, cut=0.02), P["red"])]
    # (A drum stands upright: turned onto its side for the bar.)
    bar = parts.pop()[0]
    bmesh.ops.rotate(bar, verts=bar.verts, cent=(0, 0, 0), matrix=mathutils.Matrix.Rotation(math.pi / 2, 3, "Y"))
    bmesh.ops.translate(bar, verts=bar.verts, vec=(0, 0, top))
    parts.append((bar, P["red"]))
    for x in (1.45, -1.45):
        for s in (1, -1):
            parts.append((sweep([(x, s * 0.95, 0), (x, 0, top)], 0.07, seg=4), P["green"]))
        parts.append((chunk((0.08, 1.3, 0.08), at=(x, 0, 0.7), cut=0.02), P["green"]))
        parts.append((chunk((0.22, 0.22, 0.22), at=(x, 0, top), cut=0.05), P["yellow"]))
    node("frame", parts, parent=frame)
    for n, x in ((1, 0.6), (2, -0.6)):
        seat = [(chunk((0.5, 0.24, 0.06), at=(x, 0, 0.45), cut=0.02), P["rubber"])]
        for dx in (0.21, -0.21):
            seat.append((rod((x + dx, 0, 0.45), (x + dx, 0, top), 0.022, seg=4), P["steel"]))
            seat.append((chunk((0.08, 0.08, 0.1), at=(x + dx, 0, top - 0.03), cut=0.02), P["steel"]))
        node(f"seat-{n}", seat, parent=frame, pivot=(x, 0, top))


def climbing_frame(P):
    cell, nx, ny, nz = 0.6, 3, 2, 3
    x0, y0 = -nx * cell / 2, -ny * cell / 2
    level = (P["yellow"], P["blue"], P["green"])
    parts = []
    for i in range(nx + 1):
        for j in range(ny + 1):
            parts.append((chunk((0.09, 0.09, nz * cell + 0.06), at=(x0 + i * cell, y0 + j * cell, (nz * cell + 0.06) / 2), cut=0.02), P["red"]))
            parts.append((drum(nz * cell + 0.06, nz * cell + 0.16, 0.07, at=(x0 + i * cell, y0 + j * cell), seg=6), P["yellow"]))
    for k in range(1, nz + 1):
        z = k * cell
        for j in range(ny + 1):
            parts.append((rod((x0, y0 + j * cell, z), (-x0, y0 + j * cell, z), 0.04, seg=6), level[k - 1]))
        for i in range(nx + 1):
            parts.append((rod((x0 + i * cell, y0, z), (x0 + i * cell, -y0, z), 0.04, seg=6), level[k - 1]))
    parts.append((chunk((cell, ny * cell, 0.08), at=(0, 0, cell * 2 + 0.05), cut=0.02), P["orange"]))
    node("climbing-frame", parts)


def seesaw(P):
    pivot = 0.5
    frame = root("seesaw")
    stand = [
        (chunk((0.4, 0.6, 0.08), at=(0, 0, 0.04), cut=0.02), P["concrete"]),
        (rod((0, -0.22, pivot), (0, 0.22, pivot), 0.06, seg=6), P["steel"]),
    ]
    for s in (1, -1):
        stand.append((chunk((0.34, 0.1, pivot), at=(0, s * 0.19, pivot / 2 + 0.04), cut=0.03), P["blue"]))
    node("stand", stand, parent=frame)
    beam = [
        (chunk((3.0, 0.22, 0.11), at=(0, 0, pivot + 0.08), cut=0.03), P["red"]),
        (chunk((0.24, 0.26, 0.14), at=(0, 0, pivot + 0.03), cut=0.03), P["red"]),
    ]
    for s in (1, -1):
        beam.append((chunk((0.36, 0.3, 0.08), at=(s * 1.3, 0, pivot + 0.17), cut=0.025), P["yellow"]))
        beam.append((chunk((0.08, 0.08, 0.34), at=(s * 1.04, 0, pivot + 0.3), cut=0.02), P["blue"]))
        beam.append((chunk((0.08, 0.36, 0.08), at=(s * 1.04, 0, pivot + 0.46), cut=0.02), P["blue"]))
        beam.append((drum(pivot - 0.08, pivot + 0.03, 0.1, at=(s * 1.3, 0), seg=8), P["rubber"]))
    node("beam", beam, parent=frame, pivot=(0, 0, pivot))


def spinner(P):
    r, deck_z = 1.0, 0.24
    frame = root("spinner")
    base = [
        (drum(0, 0.05, 0.45, seg=12), P["concrete"]),
        (drum(0.05, deck_z - 0.05, 0.18, r_top=0.14, seg=8, cut=0), P["steel"]),
    ]
    node("base", base, parent=frame)
    deck = []
    # The deck: six thick sectors, red and yellow, and a chunky rim.
    for k in range(6):
        a0 = k * math.pi / 3
        outline = [(0, 0)] + [(r * math.cos(a0 + i * math.pi / 6), r * math.sin(a0 + i * math.pi / 6)) for i in range(3)]
        deck.append((plate(outline, 0.09, "z", at=(0, 0, deck_z)), P["red"] if k % 2 == 0 else P["yellow"]))
    deck.append((tube((0, 0, deck_z - 0.06), (0, 0, deck_z + 0.03), r + 0.05, seg=12, caps=False), P["blue"]))
    # Grab rails: a fat post in the middle and six bent bars out to the deck's edge.
    deck.append((drum(deck_z, deck_z + 0.78, 0.08, seg=8, cut=0), P["blue"]))
    deck.append((drum(deck_z + 0.78, deck_z + 0.88, 0.13, seg=8), P["yellow"]))
    for k in range(6):
        a = k * math.pi / 3 + math.pi / 6
        c, s = math.cos(a), math.sin(a)
        rail = [(0.06 * c, 0.06 * s, deck_z + 0.72), (0.62 * c, 0.62 * s, deck_z + 0.72), (0.76 * c, 0.76 * s, deck_z + 0.56),
                (0.8 * c, 0.8 * s, deck_z + 0.04)]
        deck.append((sweep(rail, 0.04, seg=4), P["blue"]))
    node("deck", deck, parent=frame)


def park_bin(P):
    parts = [
        (drum(0, 0.06, 0.32, seg=8), P["concrete"]),
        (drum(0.06, 0.88, 0.27, seg=8, cut=0.02), P["bin"]),
        (drum(0.16, 0.26, 0.29, seg=8, cut=0.02), P["iron"]),
        (drum(0.74, 0.84, 0.29, seg=8, cut=0.02), P["iron"]),
        # The opening, dark under the lid, and the domed lid over it.
        (drum(0.88, 0.99, 0.22, seg=8, cut=0), P["dark"]),
        (drum(0.99, 1.05, 0.3, seg=8, cut=0.015), P["bin"]),
        (drum(1.05, 1.16, 0.3, r_top=0.14, seg=8, cut=0), P["bin"]),
        (drum(1.16, 1.22, 0.1, seg=8), P["iron"]),
    ]
    for k in range(3):
        a = k * 2 * math.pi / 3
        parts.append((chunk((0.06, 0.06, 0.13), at=(0.25 * math.cos(a), 0.25 * math.sin(a), 0.93), cut=0.015), P["bin"]))
    node("park-bin", parts)


MODELS = [
    ("park-bench", park_bench, (0, 0, 0.5), 3.0),
    ("picnic-table", picnic_table, (0, 0, 0.5), 3.4),
    ("slide", slide, (0, -0.3, 1.2), 6.5),
    ("swings", swings, (0, 0, 1.2), 6.0),
    ("climbing-frame", climbing_frame, (0, 0, 0.9), 4.5),
    ("seesaw", seesaw, (0, 0, 0.5), 4.5),
    ("spinner", spinner, (0, 0, 0.5), 3.8),
    ("park-bin", park_bin, (0, 0, 0.55), 2.2),
]


def centre():
    """Moves the model so its footprint is centred on the origin (a root's children move with it)."""
    lo, hi = bounds()
    shift = V((-(lo.x + hi.x) / 2, -(lo.y + hi.y) / 2, 0))
    for ob in bpy.context.scene.objects:
        if ob.parent is not None:
            continue
        if ob.type == "MESH":
            ob.data.transform(mathutils.Matrix.Translation(shift))
        else:
            ob.location += shift


def main():
    for name, build, target, distance in MODELS:
        clear()
        build(palette())
        centre()
        footprint(name)
        export("props", name)


main()

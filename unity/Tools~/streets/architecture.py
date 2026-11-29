# Pieces of architecture the game adds to the Kenney buildings, and the yards'
# sheds, coloured from the kits' own colour maps (kenney.py, Swatch) so they take
# each building's colour variation and their windows glow at night as the
# buildings' do. Saved beside the kit's models, as pl-*.glb:
#
#   blender --background --python unity/Tools~/streets/architecture.py
#
#   suburban/pl-turret-shaft   a corner turret's octagonal body, 1 m round (to the
#                              flats) and 1 m tall: the game stretches it from the
#                              ground to the eaves (Rendering/Skyline.cs).
#   suburban/pl-turret-cap     what tops it: a band, a ring of windows, eaves, and a
#                              tall pointed eight-sided roof in the house's roof
#                              colour with a finial. 1 m round at its foot.
#   commercial/pl-steeple-shaft  a steeple's square body, 1 m each way, stretched
#                              from the ground to the roof as the turret's is.
#   commercial/pl-steeple-top  its belfry and spire: a clock on each face, then the
#                              belfry with a pointed arch on each side, a cornice
#                              with a pinnacle at each corner, and a tall
#                              eight-sided spire with a gold ball. 1 m square at its foot.
#   commercial/pl-cupola       a little lantern for a hall's roof: louvred sides, a
#                              pointed roof and a finial. 1 m square at its foot.
#   suburban/pl-shed-a         a garden shed: walls, a gable roof, a door and a
#                              window. 2.4 m by 2 m.
#   suburban/pl-shed-b         a red barn of a shed with a gambrel roof and white trim.
#
# Each has its foot's middle at the origin and its front facing -y (glTF's +z, the
# way the kits' buildings' backs face: the game turns each to suit).

import math
import os
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from kenney import Swatch, chunk, drum, export_kit, knode, spire  # noqa: E402
from shapes import clear, footprint, plate  # noqa: E402


def S(kit):
    return lambda name: Swatch(kit, name)


def octagon_faces(r):
    """The middles and facing angles of an octagon's eight flat sides (r to the flats), the first facing -y."""
    for k in range(8):
        a = -math.pi / 2 + k * math.pi / 4
        yield (r * math.cos(a), r * math.sin(a), a)


def arch(width, height, depth, at, facing_y=True):
    """A pointed (Gothic) arch's opening: a rectangle with a pointed top, as a thin plate facing -y (or -x)."""
    w, h = width / 2, height
    spring = h - width * 0.6
    outline = [(-w, 0), (w, 0), (w, spring), (0, h), (-w, spring)]
    return plate(outline, depth, "y" if facing_y else "x", at=at)


def turret():
    s = S("suburban")
    r = 0.5 / math.cos(math.pi / 8)  # 1 m across the flats
    clear()
    knode("pl-turret-shaft", [(drum(0, 1, r, seg=8, cut=0.0), s("WALL"))])
    _rotate_octagon()
    footprint("pl-turret-shaft")
    export_kit("suburban", "pl-turret-shaft")
    clear()
    parts = [
        (drum(0, 0.1, r * 1.08, seg=8, cut=0.02), s("SLATE_DARK")),
        (drum(0.1, 0.85, r, seg=8, cut=0.0), s("WALL")),
        (drum(0.85, 0.97, r * 1.14, seg=8, cut=0.02), s("SLATE_DARK")),
        (spire(0.97, 2.55, r * 1.24, seg=8, turn=math.pi / 8), s("ROOF")),
        (drum(2.4, 2.75, 0.03, seg=6, cut=0.0), s("SLATE_DARK")),
        (drum(2.75, 2.85, 0.07, seg=6, cut=0.02), s("YELLOW")),
    ]
    # A window on every other side, framed in slate.
    for k, (x, y, a) in enumerate(octagon_faces(0.5)):
        if k % 2:
            continue
        import mathutils
        rot = mathutils.Matrix.Rotation(a + math.pi / 2, 4, "Z")
        parts.append((chunk((0.28, 0.05, 0.46), at=(x * 1.01, y * 1.01, 0.48), rot=rot, cut=0.01), s("SLATE")))
        parts.append((chunk((0.2, 0.05, 0.36), at=(x * 1.04, y * 1.04, 0.48), rot=rot, cut=0.0), s("GLASS")))
    knode("pl-turret-cap", parts)
    footprint("pl-turret-cap")
    export_kit("suburban", "pl-turret-cap")


def _rotate_octagon():
    """bmesh's cones put a corner on +x: turned an eighth, so the flats face the axes (as a building's walls do)."""
    import bpy
    import mathutils
    for ob in bpy.context.scene.objects:
        if ob.type == "MESH":
            ob.data.transform(mathutils.Matrix.Rotation(math.pi / 8, 4, "Z"))


def steeple():
    s = S("commercial")
    clear()
    knode("pl-steeple-shaft", [(chunk((1, 1, 1), at=(0, 0, 0.5), cut=0.0), s("WALL"))])
    footprint("pl-steeple-shaft")
    export_kit("commercial", "pl-steeple-shaft")
    clear()
    import mathutils
    parts = [
        # The clock stage: a band, the wall, and a clock on each face.
        (chunk((1.1, 1.1, 0.1), at=(0, 0, 0.05), cut=0.03), s("SLATE_DARK")),
        (chunk((1.0, 1.0, 0.7), at=(0, 0, 0.45), cut=0.0), s("WALL")),
        (chunk((1.12, 1.12, 0.08), at=(0, 0, 0.84), cut=0.025), s("SLATE_DARK")),
        # The belfry: a little narrower, a pointed arch on each side, dark inside with the bell's glow.
        (chunk((0.9, 0.9, 0.9), at=(0, 0, 1.33), cut=0.0), s("WALL")),
        (chunk((1.06, 1.06, 0.1), at=(0, 0, 1.83), cut=0.03), s("SLATE_DARK")),
        (chunk((0.98, 0.98, 0.1), at=(0, 0, 1.93), cut=0.025), s("ACCENT")),
        # The spire, its foot hidden in the cornice, and the finial.
        (spire(1.96, 4.1, 0.52, seg=8, turn=math.pi / 8), s("ROOF")),
        (drum(3.95, 4.35, 0.025, seg=6, cut=0.0), s("SLATE_DARK")),
        (drum(4.3, 4.42, 0.06, seg=6, cut=0.02), s("ACCENT")),
    ]
    for k in range(4):
        a = k * math.pi / 2
        rot = mathutils.Matrix.Rotation(a, 4, "Z")
        c, sn = math.cos(a - math.pi / 2), math.sin(a - math.pi / 2)

        def out(d, z, along=0.0):
            return (c * d - sn * along, sn * d + c * along, z)
        # The clock: a cream face in a slate ring, and its hands at ten to two.
        face = drum(-0.02, 0.02, 0.27, seg=12, cut=0.0)
        rim = drum(-0.02, 0.02, 0.31, seg=12, cut=0.0)
        for bm, d in ((rim, 0.505), (face, 0.52)):
            import bmesh
            bmesh.ops.rotate(bm, verts=bm.verts, cent=(0, 0, 0), matrix=mathutils.Matrix.Rotation(math.pi / 2, 3, "X"))
            bmesh.ops.rotate(bm, verts=bm.verts, cent=(0, 0, 0), matrix=rot.to_3x3())
            bmesh.ops.translate(bm, verts=bm.verts, vec=out(d, 0.45))
        parts.append((rim, s("SLATE_DARK")))
        parts.append((face, s("CREAM")))
        for ang, ln in ((math.radians(60), 0.2), (math.radians(-60), 0.15)):
            hand = chunk((0.035, 0.02, ln), at=(0, 0, ln / 2), cut=0.0)
            import bmesh
            bmesh.ops.rotate(hand, verts=hand.verts, cent=(0, 0, 0), matrix=mathutils.Matrix.Rotation(ang, 3, "Y"))
            bmesh.ops.rotate(hand, verts=hand.verts, cent=(0, 0, 0), matrix=rot.to_3x3())
            bmesh.ops.translate(hand, verts=hand.verts, vec=out(0.54, 0.45))
            parts.append((hand, s("INK")))
        # The belfry's pointed arch: a slate surround and the dark opening, with the glass (lit at night) behind louvres.
        sur = arch(0.46, 0.72, 0.03, (0, 0, 0))
        opening = arch(0.34, 0.62, 0.03, (0, 0, 0))
        for bm, d, z in ((sur, 0.455, 0.92), (opening, 0.47, 0.95)):
            import bmesh
            bmesh.ops.rotate(bm, verts=bm.verts, cent=(0, 0, 0), matrix=rot.to_3x3())
            bmesh.ops.translate(bm, verts=bm.verts, vec=out(d, z))
        parts.append((sur, s("SLATE_DARK")))
        parts.append((opening, s("GLASS")))
        for z in (1.05, 1.2, 1.35):
            parts.append((chunk((0.34, 0.03, 0.04), at=out(0.49, z), rot=rot, cut=0.0), s("SLATE")))
        # A pinnacle at each corner of the cornice.
        cx, cy = math.cos(a + math.pi / 4) * 0.66, math.sin(a + math.pi / 4) * 0.66
        parts.append((chunk((0.14, 0.14, 0.16), at=(cx, cy, 2.06), cut=0.02), s("WALL")))
        parts.append((spire(2.14, 2.6, 0.1, at=(cx, cy), seg=4), s("ROOF")))
    knode("pl-steeple-top", parts)
    footprint("pl-steeple-top")
    export_kit("commercial", "pl-steeple-top")


def cupola():
    s = S("commercial")
    clear()
    import mathutils
    parts = [
        (chunk((1.0, 1.0, 0.12), at=(0, 0, 0.06), cut=0.03), s("SLATE_DARK")),
        (chunk((0.8, 0.8, 0.62), at=(0, 0, 0.43), cut=0.0), s("WALL")),
        (chunk((1.0, 1.0, 0.08), at=(0, 0, 0.78), cut=0.025), s("SLATE_DARK")),
        (spire(0.82, 1.55, 0.62, seg=4), s("ROOF")),
        (drum(1.45, 1.75, 0.02, seg=6, cut=0.0), s("SLATE_DARK")),
        (drum(1.72, 1.8, 0.05, seg=6, cut=0.015), s("ACCENT")),
    ]
    for k in range(4):
        a = k * math.pi / 2
        rot = mathutils.Matrix.Rotation(a, 4, "Z")
        c, sn = math.cos(a - math.pi / 2), math.sin(a - math.pi / 2)
        parts.append((chunk((0.36, 0.04, 0.42), at=(c * 0.4, sn * 0.4, 0.44), rot=rot, cut=0.0), s("GLASS")))
        for z in (0.32, 0.44, 0.56):
            parts.append((chunk((0.38, 0.05, 0.04), at=(c * 0.42, sn * 0.42, z), rot=rot, cut=0.0), s("SLATE")))
    knode("pl-cupola", parts)
    footprint("pl-cupola")
    export_kit("commercial", "pl-cupola")


def shed_a():
    s = S("suburban")
    clear()
    W, D, H, R = 2.4, 2.0, 1.9, 2.75
    from kenney import slab_roof, wedge
    parts = [
        (chunk((W + 0.12, D + 0.12, 0.12), at=(0, 0, 0.06), cut=0.03), s("SLATE_DARK")),
        (chunk((W, D, H), at=(0, 0, 0.12 + H / 2), cut=0.0), s("WALL")),
        (wedge(-W / 2, W / 2, -D / 2, D / 2, H + 0.12, R, ridge_along="y"), s("WALL")),
        # The door at the front, the window beside it, and a trim at each corner.
        (chunk((0.8, 0.06, 1.5), at=(-0.45, -D / 2 - 0.01, 0.12 + 0.75), cut=0.02), s("SLATE")),
        (chunk((0.64, 0.07, 1.36), at=(-0.45, -D / 2 - 0.02, 0.12 + 0.72), cut=0.0), s("ORANGE")),
        (chunk((0.06, 0.06, 0.06), at=(-0.2, -D / 2 - 0.06, 0.85), cut=0.01), s("SLATE_DARK")),
        (chunk((0.6, 0.06, 0.55), at=(0.6, -D / 2 - 0.01, 1.3), cut=0.02), s("SLATE")),
        (chunk((0.46, 0.07, 0.42), at=(0.6, -D / 2 - 0.02, 1.3), cut=0.0), s("GLASS")),
        (chunk((0.7, 0.14, 0.06), at=(0.6, -D / 2 - 0.05, 1.0), cut=0.015), s("SLATE")),
    ]
    for x in (-W / 2, W / 2):
        for y in (-D / 2, D / 2):
            parts.append((chunk((0.12, 0.12, H), at=(x, y, 0.12 + H / 2), cut=0.02), s("SLATE_LIGHT")))
    parts += [(b, s("ROOF")) for b in slab_roof(-W / 2, W / 2, -D / 2, D / 2, H + 0.12, R, 0.12, 0.18, ridge_along="y")]
    knode("pl-shed-a", parts)
    footprint("pl-shed-a")
    export_kit("suburban", "pl-shed-a")


def shed_b():
    s = S("suburban")
    clear()
    W, D, H = 2.4, 2.2, 1.6
    parts = [
        (chunk((W + 0.12, D + 0.12, 0.12), at=(0, 0, 0.06), cut=0.03), s("SLATE_DARK")),
        (chunk((W, D, H), at=(0, 0, 0.12 + H / 2), cut=0.0), s("RED")),
    ]
    # The gambrel: steep lower slopes, then shallow upper ones (a barn's), with the gable filled in red.
    z0 = 0.12 + H
    prof = [(-W / 2 - 0.15, z0 - 0.05), (-W / 2 + 0.25, z0 + 0.75), (0, z0 + 1.15), (W / 2 - 0.25, z0 + 0.75), (W / 2 + 0.15, z0 - 0.05)]
    gable = [(-W / 2, z0), (-W / 2 + 0.3, z0 + 0.7), (0, z0 + 1.05), (W / 2 - 0.3, z0 + 0.7), (W / 2, z0)]
    parts.append((plate(gable, D, "y", at=(0, 0, 0)), s("RED")))
    import mathutils
    for (x0, zz0), (x1, zz1) in zip(prof, prof[1:]):
        length = math.hypot(x1 - x0, zz1 - zz0)
        ang = math.atan2(zz1 - zz0, x1 - x0)
        rot = mathutils.Matrix.Rotation(-ang, 4, "Y")
        parts.append((chunk((length + 0.04, D + 0.3, 0.12), at=((x0 + x1) / 2, 0, (zz0 + zz1) / 2 + 0.05), rot=rot, cut=0.03), s("SLATE_DARK")))
    # Double doors with the white cross-braces a barn has, and white trim at the corners.
    parts.append((chunk((1.2, 0.05, 1.4), at=(0, -D / 2 - 0.01, 0.12 + 0.7), cut=0.0), s("BRICK")))
    for sx in (-1, 1):
        parts.append((chunk((0.08, 0.06, 1.44), at=(sx * 0.6, -D / 2 - 0.03, 0.12 + 0.72), cut=0.01), s("CREAM")))
        # Each leaf's brace, corner to corner.
        rot = mathutils.Matrix.Rotation(sx * math.atan2(0.5, 1.3), 4, "Y")
        parts.append((chunk((0.07, 0.05, math.hypot(0.5, 1.3)), at=(sx * 0.3, -D / 2 - 0.04, 0.12 + 0.7), rot=rot, cut=0.0), s("CREAM")))
    parts.append((chunk((1.28, 0.06, 0.08), at=(0, -D / 2 - 0.03, 0.12 + 1.42), cut=0.01), s("CREAM")))
    parts.append((chunk((0.08, 0.06, 1.42), at=(0, -D / 2 - 0.03, 0.12 + 0.71), cut=0.0), s("CREAM")))
    parts.append((chunk((0.4, 0.06, 0.4), at=(0, -D / 2 - 0.01, z0 + 0.45), cut=0.02), s("CREAM")))
    parts.append((chunk((0.28, 0.07, 0.28), at=(0, -D / 2 - 0.02, z0 + 0.45), cut=0.0), s("GLASS")))
    for x in (-W / 2, W / 2):
        for y in (-D / 2, D / 2):
            parts.append((chunk((0.12, 0.12, H), at=(x, y, 0.12 + H / 2), cut=0.02), s("CREAM")))
    knode("pl-shed-b", parts)
    footprint("pl-shed-b")
    export_kit("suburban", "pl-shed-b")


def main():
    turret()
    steeple()
    cupola()
    shed_a()
    shed_b()


main()

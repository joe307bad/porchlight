# Traffic signals, stop signs and street lights for the towns' streets,
# exported to Models/props/ as glTF for the model library (Editor/Library.cs):
#
#   blender --background --python unity/Tools~/streets/signals.py [-- previews-dir]
#
# In the house style of the Kenney kits (kenney.py): stout, chamfered, slate
# trim against bright colour.
#
#   traffic-signal   a mast-arm signal, as American towns hang them over the
#                    lanes: a chunky slate pole on a stepped base, a square arm
#                    out over the road with a brace under it, and a fat
#                    three-lamp head hanging from it in a backplate with a
#                    yellow border, each lamp under a deep visor. A second head
#                    is on the pole for drivers stopped close to it, and a
#                    walk signal and push button for people. The lenses are
#                    dark: the game lights the one showing with a lamp of its
#                    own in front of it (Rendering/Signage.cs).
#   stop-sign        a stop sign: a thick red octagon with a white rim and STOP
#                    in bold white block letters, on a stout slate post.
#   street-light     a street lamp: a stepped base, a thick slate post with a
#                    collar, and a square arm bent over the street to a boxy
#                    lantern (a peaked roof, four corner posts) hung from its
#                    end. The glass is the game's own glowing bulb, which sits
#                    in the lantern (Rendering/WorldParts.cs, AddLamps).
#
# All three stand with the post's foot at the origin, the arm reaching along -y
# and the faces looking along +x. The glTF exporter turns Blender's z-up into
# y-up (the front, -y, becoming +z), so in the game the arm reaches forwards
# (+z) and the faces look to the model's left (-x): Signage.cs turns each so the
# arm reaches over its lane and the faces look back down it at the drivers
# coming. Sizes are metres (a 5.6 m pole and a 4.2 m arm, a 0.8 m sign at 2 m,
# a 4.75 m lamp reaching 1.5 m); the game draws them at 0.2 tiles a metre.
# Signage.cs keeps the lenses' places (LENSES) in step with the signal's, and
# AddLamps the bulb's (LAMP_HEIGHT, LAMP_REACH) with the street light's: move
# them together.

import math
import os
import sys

import bmesh

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from kenney import CHARCOAL, RED, SLATE, SLATE_DARK, SLATE_LIGHT, SLATE_PALE, WHITE, YELLOW, chunk, drum, paint, rod, spire  # noqa: E402
from shapes import bezier, box, clear, export, footprint, node, octagon, plate, preview, sweep, tube  # noqa: E402

# The signal: where the heads hang, and their lenses (top to bottom: red, amber, green).
POLE_H = 5.6
ARM_Z = 5.3
ARM_LEN = 4.2
ARM_HEAD_Y = -3.6
ARM_HEAD_Z = 4.65
POLE_HEAD_X = 0.25
POLE_HEAD_Z = 3.2
HEAD_DEPTH, HEAD_WIDTH, HEAD_HEIGHT = 0.3, 0.42, 1.08
LENS_STEP = 0.33
LENS_R = 0.12

# The street light: its height and reach, and where the bulb sits in its lantern.
LAMP_H = 4.75
LAMP_REACH = 1.5
BULB_Z = 4.5


def visor(centre, r, length, seg=8, gap=math.radians(80)):
    """A deep visor over a lens facing +x: a thick tube round it, open underneath `gap` wide."""
    cx, cy, cz = centre
    a0 = -math.pi / 2 + gap / 2
    a1 = 3 * math.pi / 2 - gap / 2
    outer, inner = r * 1.32, r * 1.08
    bm = bmesh.new()
    rings = []
    for k in range(seg + 1):
        t = a0 + (a1 - a0) * k / seg
        y, z = math.cos(t), math.sin(t)
        rings.append([
            bm.verts.new((cx, cy + y * outer, cz + z * outer)),
            bm.verts.new((cx + length, cy + y * outer, cz + z * outer)),
            bm.verts.new((cx + length, cy + y * inner, cz + z * inner)),
            bm.verts.new((cx, cy + y * inner, cz + z * inner)),
        ])
    for a, b in zip(rings, rings[1:]):
        for i in range(4):
            j = (i + 1) % 4
            bm.faces.new((a[i], a[j], b[j], b[i]))
    for ring in (rings[0], rings[-1]):
        bm.faces.new(ring)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def head(parts, centre, M, plate_on=True):
    """A three-lamp head facing +x, its middle at `centre`: a chunky housing, backplate, lenses (red, amber, green) and visors."""
    x, y, z = centre
    front = x + HEAD_DEPTH / 2
    parts.append((chunk((HEAD_DEPTH, HEAD_WIDTH, HEAD_HEIGHT), at=(x, y, z), cut=0.06), M["head"]))
    if plate_on:
        # The backplate: charcoal, edged all round on its face in yellow.
        pw, ph = HEAD_WIDTH + 0.34, HEAD_HEIGHT + 0.18
        back = x - HEAD_DEPTH / 2
        parts.append((chunk((0.05, pw, ph), at=(back - 0.025, y, z), cut=0.015), M["plate"]))
        t = 0.07
        for sgn in (1, -1):
            parts.append((chunk((0.02, t, ph), at=(back + 0.008, y + sgn * (pw / 2 - t / 2), z), cut=0.006), M["border"]))
            parts.append((chunk((0.02, pw, t), at=(back + 0.008, y, z + sgn * (ph / 2 - t / 2)), cut=0.006), M["border"]))
    for k, lens in enumerate((M["red"], M["amber"], M["green"])):
        lz = z + LENS_STEP * (1 - k)
        parts.append((tube((front - 0.01, y, lz), (front + 0.02, y, lz), LENS_R, seg=10), lens))
        parts.append((visor((front, y, lz), LENS_R, 0.2), M["head"]))


def pedestrian_head(parts, M, z):
    """A walk signal on the pole, looking out over the road (-y): a chunky box with its dark hand and walker, under a hood."""
    yc = -0.3
    parts.append((chunk((0.12, 0.2, 0.2), at=(0, -0.16, z), cut=0.03), M["metal"]))
    parts.append((chunk((0.4, 0.28, 0.4), at=(0, yc, z), cut=0.05), M["head"]))
    face = yc - 0.14
    parts.append((chunk((0.32, 0.03, 0.32), at=(0, face, z), cut=0.008), M["plate"]))
    parts.append((chunk((0.42, 0.14, 0.05), at=(0, face - 0.05, z + 0.19), cut=0.015), M["head"]))
    parts.append((box((0.11, 0.01, 0.13), at=(-0.075, face - 0.016, z)), M["hand"]))
    parts.append((box((0.08, 0.01, 0.14), at=(0.075, face - 0.016, z)), M["walker"]))


def base(parts, M, r):
    """A stepped base the pole stands in: a square pad, then two chamfered octagonal tiers."""
    parts.append((chunk((r * 3.6, r * 3.6, 0.1), at=(0, 0, 0.05), cut=0.03), M["concrete"]))
    parts.append((drum(0.1, 0.32, r * 1.6, seg=8, cut=0.04), M["base"]))
    parts.append((drum(0.32, 0.5, r * 1.25, r_top=r * 1.05, seg=8, cut=0.03), M["base"]))


def traffic_signal(previews):
    clear()
    M = {
        "metal": paint("signal metal", SLATE),
        "base": paint("signal base", SLATE_DARK),
        "concrete": paint("concrete", SLATE_PALE),
        "head": paint("signal head", 0x2f3036),
        "plate": paint("signal plate", CHARCOAL),
        "border": paint("plate border", YELLOW),
        "red": paint("lens red", 0x5a1f1d),
        "amber": paint("lens amber", 0x5e4517),
        "green": paint("lens green", 0x1c4a33),
        "hand": paint("lens hand", 0x6b3a1c),
        "walker": paint("lens walker", 0x7c7f8c),
        "button": paint("button yellow", YELLOW),
        "sign": paint("sign white", WHITE),
    }
    r = 0.16
    parts = []
    base(parts, M, r)
    parts += [
        # The pole: thick and straight, a collar a third of the way up, a chunky cap.
        (drum(0.5, POLE_H, r, r_top=r * 0.85, seg=8, cut=0.0), M["metal"]),
        (drum(1.7, 1.82, r * 1.18, seg=8, cut=0.025), M["base"]),
        (drum(POLE_H, POLE_H + 0.12, r * 1.05, seg=8, cut=0.03), M["base"]),
        (spire(POLE_H + 0.12, POLE_H + 0.3, r * 0.7, seg=8, turn=0), M["base"]),
        # The arm on its flange plate: a square section, tapering out over the road, and a cap at its end.
        (chunk((0.36, 0.1, 0.5), at=(0, -r - 0.03, ARM_Z), cut=0.03), M["base"]),
        (tube((0, -r, ARM_Z), (0, -ARM_LEN, ARM_Z), 0.13, 0.09, seg=4), M["metal"]),
        (chunk((0.2, 0.08, 0.2), at=(0, -ARM_LEN - 0.02, ARM_Z), cut=0.03), M["base"]),
        # The brace under it, clamped to the pole.
        (drum(ARM_Z - 0.86, ARM_Z - 0.72, r * 1.15, seg=8, cut=0.02), M["base"]),
        (rod((0, -r, ARM_Z - 0.79), (0, -1.5, ARM_Z - 0.04), 0.055, seg=6), M["metal"]),
        # The head over the lane: a clamp on the arm and a stout hanger down to the head's top.
        (chunk((0.24, 0.24, 0.24), at=(0, ARM_HEAD_Y, ARM_Z), cut=0.05), M["base"]),
        (rod((0, ARM_HEAD_Y, ARM_HEAD_Z + HEAD_HEIGHT / 2 - 0.02), (0, ARM_HEAD_Y, ARM_Z), 0.05, seg=6), M["metal"]),
    ]
    head(parts, (0, ARM_HEAD_Y, ARM_HEAD_Z), M)
    # The head on the pole, on brackets top and bottom.
    for dz in (0.4, -0.4):
        parts.append((chunk((POLE_HEAD_X - 0.08, 0.1, 0.1), at=((POLE_HEAD_X - 0.08) / 2 + 0.08, 0, POLE_HEAD_Z + dz), cut=0.02), M["base"]))
    head(parts, (POLE_HEAD_X + 0.02, 0, POLE_HEAD_Z), M, plate_on=False)
    pedestrian_head(parts, M, 2.5)
    # The push button and its sign, at hand height.
    parts.append((chunk((0.16, 0.1, 0.22), at=(0, -r - 0.04, 1.15), cut=0.03), M["button"]))
    parts.append((tube((0, -r - 0.09, 1.12), (0, -r - 0.12, 1.12), 0.04, seg=8), M["head"]))
    parts.append((chunk((0.16, 0.03, 0.2), at=(0, -r - 0.02, 1.4), cut=0.01), M["sign"]))
    node("traffic-signal", parts)
    footprint("traffic-signal")
    export("props", "traffic-signal")
    if previews:
        preview(os.path.join(previews, "traffic-signal.png"), (0.0, -1.8, 3.2), 9.5, 1.5, yaw=-20, lens=40)


def letters(parts, x, centre_y, centre_z, mat):
    """STOP in bold block letters on a plane facing +x: read left to right along +y (the right of someone facing -x)."""
    h, w, s, gap = 0.22, 0.13, 0.055, 0.025
    total = 4 * w + 3 * gap
    y0 = centre_y - total / 2
    z0 = centre_z - h / 2
    count = [0]

    def letter(k, strokes):
        base_ = y0 + k * (w + gap)
        for y, z, dy, dz in strokes:
            # Each stroke a hair proud of the last, so where two cross only one face shows.
            count[0] += 1
            parts.append((box((0.008, dy, dz), at=(x + 0.0008 * count[0], base_ + y + dy / 2, z0 + z + dz / 2)), mat))

    top, mid, bot = h - s, (h - s) / 2, 0
    letter(0, [(0, top, w, s), (0, mid, w, s), (0, bot, w, s), (0, mid, s, h / 2), (w - s, bot, s, h / 2)])  # S
    letter(1, [(0, top, w, s), ((w - s) / 2, 0, s, h)])  # T
    letter(2, [(0, top, w, s), (0, bot, w, s), (0, 0, s, h), (w - s, 0, s, h)])  # O
    letter(3, [(0, top, w, s), (0, mid, w, s), (0, 0, s, h), (w - s, mid, s, h / 2)])  # P


def stop_sign(previews):
    clear()
    M = {
        "post": paint("sign post", SLATE),
        "red": paint("stop red", RED),
        "white": paint("stop white", WHITE),
        "back": paint("sign back", SLATE_LIGHT),
        "concrete": paint("concrete", SLATE_PALE),
    }
    z = 2.0
    parts = [
        # A chunky footing and a stout square post with a cap.
        (chunk((0.3, 0.3, 0.08), at=(0, 0, 0.04), cut=0.025), M["concrete"]),
        (chunk((0.12, 0.12, 2.5), at=(0, 0, 1.25), cut=0.025), M["post"]),
        (chunk((0.16, 0.16, 0.06), at=(0, 0, 2.52), cut=0.02), M["post"]),
        # The sign: a thick octagon, its back slate, its face white with the red inset.
        (plate(octagon(0.42), 0.05, "x", at=(0.09, 0, z)), M["back"]),
        (plate(octagon(0.42), 0.02, "x", at=(0.125, 0, z)), M["white"]),
        (plate(octagon(0.355), 0.01, "x", at=(0.139, 0, z)), M["red"]),
        # The clamp holding it to the post.
        (chunk((0.06, 0.2, 0.1), at=(0.06, 0, z), cut=0.015), M["post"]),
    ]
    letters(parts, 0.145, 0, z, M["white"])
    node("stop-sign", parts)
    footprint("stop-sign")
    export("props", "stop-sign")
    if previews:
        preview(os.path.join(previews, "stop-sign.png"), (0.05, 0, 1.6), 4.0, 0.4, yaw=15, lens=50)


def street_light(previews):
    clear()
    M = {
        "iron": paint("lamp iron", SLATE_DARK),
        "trim": paint("lamp trim", SLATE),
        "concrete": paint("concrete", SLATE_PALE),
        "roof": paint("lamp roof", 0x3f4250),
    }
    ly = -LAMP_REACH
    r = 0.13
    parts = []
    base(parts, {"concrete": M["concrete"], "base": M["trim"]}, r)
    parts += [
        # The post: thick, a collar at the arm and another lower down, and a ball-topped cap.
        (drum(0.5, 4.62, r, r_top=r * 0.82, seg=8, cut=0.0), M["iron"]),
        (drum(1.4, 1.5, r * 1.2, seg=8, cut=0.025), M["trim"]),
        (drum(4.1, 4.22, r * 1.15, seg=8, cut=0.025), M["trim"]),
        (drum(4.62, 4.72, r * 1.05, seg=8, cut=0.025), M["trim"]),
        (drum(4.72, 4.86, r * 0.6, r_top=r * 0.3, seg=8, cut=0.0), M["trim"]),
        # The arm: a square section out of the post, bent over and along to the lantern, a scroll brace under it.
        (sweep(bezier((0, -0.05, 4.4), (0, -0.25, 4.85), (0, -0.75, 4.9), (0, ly + 0.05, 4.9), 8), 0.07, seg=4), M["iron"]),
        (sweep(bezier((0, -0.08, 3.9), (0, -0.4, 3.95), (0, -0.45, 4.55), (0, -0.85, 4.82), 6), 0.04, seg=4), M["iron"]),
        (chunk((0.16, 0.16, 0.16), at=(0, ly, 4.9), cut=0.04), M["trim"]),
        # The lantern: a hanger, a peaked roof with deep eaves, four corner posts round the bulb, and a chunky collar under them.
        (chunk((0.08, 0.08, 0.14), at=(0, ly, 4.78), cut=0.02), M["iron"]),
        (chunk((0.6, 0.6, 0.06), at=(0, ly, 4.7), cut=0.02), M["roof"]),
        (spire(4.73, 4.88, 0.36, at=(0, ly), seg=4), M["roof"]),
        (chunk((0.42, 0.42, 0.09), at=(0, ly, 4.24), cut=0.03), M["roof"]),
        (spire(4.19, 4.08, 0.12, at=(0, ly), seg=4), M["trim"]),
    ]
    for cx in (0.17, -0.17):
        for cy in (0.17, -0.17):
            parts.append((chunk((0.05, 0.05, 0.42), at=(cx, ly + cy, 4.47), cut=0.012), M["iron"]))
    node("street-light", parts)
    footprint("street-light")
    export("props", "street-light")
    if previews:
        preview(os.path.join(previews, "street-light.png"), (0, -0.7, 2.5), 8.0, 1.0, yaw=-30, lens=45)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    previews = argv[0] if argv else None
    traffic_signal(previews)
    stop_sign(previews)
    street_light(previews)


main()

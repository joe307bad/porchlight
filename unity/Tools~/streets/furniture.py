# The street's and the yards' own furniture, in the house style of the Kenney
# kits (kenney.py), exported to Models/props/ as glTF for the model library
# (Editor/Library.cs; Catalog.STREET_KIT and friends say where each is used):
#
#   blender --background --python unity/Tools~/streets/furniture.py
#
#   hydrant          a fat red fire hydrant on the sidewalk: a flange, a barrel,
#                    two side nozzles and a pumper nozzle, a domed bonnet.
#   mailbox-a/b/c    a kerbside mailbox on its post (slate with a red flag,
#                    blue with a yellow one, green with an orange one).
#   fence-picket     2 m of white picket fence with pointed pickets, posts with
#                    pyramid caps at each end. The game stretches it along x.
#   fence-railing    2 m of iron railing: slate bars with gold spear points
#                    between posts with ball finials.
#   wall-brick       2 m of low brick garden wall with a cream coping and piers.
#   wall-stone       the same in sandstone.
#   hedge            2 m of clipped hedge, chamfered into a chunky block.
#   hedge-flowering  the same, starred with pink and white flowers.
#   flower-box       a raised wooden bed of flowers in four colours.
#   flagpole         a white flagpole on a stepped base with a gold ball. The
#                    flag is the game's own, so it can wave (Rendering/Flags.cs).
#   sign-bracket     a shop's hanging sign: a wall plate, an arm out from the
#                    wall and a chunky frame hung under it. The game fills the
#                    frame with a lit panel and the shop's name (Rendering/Shopfronts.cs).
#   billboard        a rooftop billboard: two braced legs, a catwalk and a
#                    frame. The game fills the frame with a lit panel and words.
#   rooftop-ac       a rooftop air-conditioning unit with a fan on top.
#   fountain         the plaza's fountain: an octagonal basin, a middle bowl on
#                    a column, a top bowl and a finial the spray comes from.
#   pond             a park's pond: a low stone kerb round an octagon of water,
#                    with a jet's pedestal in the middle.
#
# Blender is z-up with the front facing -y; the glTF exporter turns that into
# y-up facing +z, as the library's cars face. Each stands on the ground at the
# origin, its footprint centred on it. Sizes are metres: the street's models are
# drawn at 0.2 tiles a metre. Each prints its size as it's made. The places the
# game fills in or hangs things from (the sign's frame, the billboard's, the
# fountain's spout, the pond's water) are constants here and in the game: move
# them together.

import math
import os
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from kenney import (BLUE, BRICK, CHARCOAL, CREAM, GOLD, GREEN, GREEN_DARK, ORANGE, PEACH, PINK, PURPLE, RED,  # noqa: E402
                    RED_BRIGHT, SAND, SLATE, SLATE_DARK, SLATE_LIGHT, SLATE_PALE, TAN, WATER, WHITE, YELLOW,
                    blob, chunk, drum, paint, ring, rod, spire)
from shapes import clear, export, footprint, node, plate, tube  # noqa: E402

# The sign's frame: its middle (out from the wall along -y, down from the arm) and its opening.
SIGN_ARM_Z = 0.0
SIGN_OUT = 0.62
SIGN_DROP = 0.42
SIGN_W, SIGN_H = 0.86, 0.58
# The billboard's frame: its middle's height, and its opening.
BOARD_Z = 3.1
BOARD_W, BOARD_H = 4.4, 2.1
# The fountain's spout (where the spray starts) and its basin's water.
FOUNTAIN_SPOUT = 3.75
FOUNTAIN_R = 4.4
# The pond's water: its height and radius (to its kerb's inside).
POND_WATER = 0.16
POND_R = 5.0


def oct_plate(r, thick, z):
    """A flat octagon (a basin's floor, a pond's water), flat sides along the axes."""
    pts = [(r * math.cos(math.pi / 8 + k * math.pi / 4), r * math.sin(math.pi / 8 + k * math.pi / 4)) for k in range(8)]
    return plate(pts, thick, "z", at=(0, 0, z))


def hydrant():
    M = {"red": paint("hydrant red", RED_BRIGHT), "cap": paint("hydrant cap", SLATE_DARK), "white": paint("hydrant band", WHITE)}
    parts = [
        (drum(0, 0.08, 0.24, seg=8, cut=0.02), M["cap"]),
        (drum(0.08, 0.62, 0.17, seg=8, cut=0.0), M["red"]),
        (drum(0.5, 0.56, 0.19, seg=8, cut=0.015), M["white"]),
        (drum(0.62, 0.7, 0.21, seg=8, cut=0.02), M["red"]),
        (drum(0.7, 0.84, 0.18, r_top=0.08, seg=8, cut=0.0), M["red"]),
        (drum(0.84, 0.92, 0.06, seg=6, cut=0.01), M["cap"]),
        # The pumper nozzle out the front, and a nozzle each side.
        (tube((0, -0.12, 0.38), (0, -0.28, 0.38), 0.1, seg=8), M["red"]),
        (tube((0, -0.27, 0.38), (0, -0.31, 0.38), 0.11, seg=8), M["cap"]),
    ]
    for s in (1, -1):
        parts.append((tube((s * 0.12, 0, 0.42), (s * 0.25, 0, 0.42), 0.07, seg=8), M["red"]))
        parts.append((tube((s * 0.24, 0, 0.42), (s * 0.28, 0, 0.42), 0.08, seg=8), M["cap"]))
    node("hydrant", parts)


def mailbox(body, flag):
    M = {"post": paint("mailbox post", PEACH), "body": paint(f"mailbox {body:06x}", body), "flag": paint(f"mailbox flag {flag:06x}", flag),
         "door": paint("mailbox door", SLATE_DARK)}
    z = 1.0
    parts = [
        (chunk((0.12, 0.12, z), at=(0, 0.05, z / 2), cut=0.025), M["post"]),
        (chunk((0.3, 0.42, 0.06), at=(0, 0.0, z + 0.03), cut=0.015), M["post"]),
        # The box: a flat-sided bottom and a rounded top (a drum on its side), a door at its front.
        (chunk((0.3, 0.56, 0.18), at=(0, -0.02, z + 0.15), cut=0.03), M["body"]),
    ]
    top = drum(-0.28, 0.28, 0.15, seg=8, cut=0.02)
    import bmesh
    import mathutils
    bmesh.ops.rotate(top, verts=top.verts, cent=(0, 0, 0), matrix=mathutils.Matrix.Rotation(math.pi / 2, 3, "X"))
    bmesh.ops.translate(top, verts=top.verts, vec=(0, -0.02, z + 0.24))
    parts.append((top, M["body"]))
    parts.append((chunk((0.27, 0.04, 0.3), at=(0, -0.31, z + 0.2), cut=0.012), M["door"]))
    # The flag, up, on the box's side.
    parts.append((chunk((0.03, 0.05, 0.3), at=(0.17, 0.08, z + 0.32), cut=0.008), M["flag"]))
    parts.append((chunk((0.03, 0.16, 0.1), at=(0.17, 0.02, z + 0.42), cut=0.008), M["flag"]))
    return parts


def fence_picket():
    M = {"white": paint("picket white", WHITE), "rail": paint("picket rail", CREAM)}
    L, H = 2.0, 0.95
    parts = []
    for x in (-L / 2 + 0.06, L / 2 - 0.06):
        parts.append((chunk((0.12, 0.12, H), at=(x, 0, H / 2), cut=0.025), M["white"]))
        parts.append((spire(H, H + 0.12, 0.1, at=(x, 0), seg=4), M["white"]))
    for z in (0.28, 0.68):
        parts.append((chunk((L - 0.1, 0.05, 0.08), at=(0, 0.04, z), cut=0.015), M["rail"]))
    n = 10
    for k in range(n):
        x = -L / 2 + 0.2 + k * (L - 0.4) / (n - 1)
        parts.append((chunk((0.1, 0.04, H - 0.2), at=(x, -0.01, 0.06 + (H - 0.2) / 2), cut=0.01), M["white"]))
        parts.append((plate([(-0.05, 0), (0.05, 0), (0, 0.1)], 0.04, "y", at=(x, -0.01, H - 0.14)), M["white"]))
    node("fence-picket", parts)


def fence_railing():
    M = {"iron": paint("railing iron", SLATE_DARK), "gold": paint("railing gold", GOLD), "stone": paint("railing plinth", SLATE_PALE)}
    L, H = 2.0, 1.0
    parts = [(chunk((L, 0.22, 0.16), at=(0, 0, 0.08), cut=0.03), M["stone"])]
    for x in (-L / 2 + 0.08, L / 2 - 0.08):
        parts.append((chunk((0.14, 0.14, H + 0.05), at=(x, 0, (H + 0.05) / 2 + 0.05), cut=0.03), M["iron"]))
        parts.append((blob(0.08, at=(x, 0, H + 0.16), seg=6, rings=4), M["gold"]))
    for z in (0.3, H - 0.12):
        parts.append((chunk((L - 0.16, 0.06, 0.06), at=(0, 0, z), cut=0.012), M["iron"]))
    n = 11
    for k in range(n):
        x = -L / 2 + 0.22 + k * (L - 0.44) / (n - 1)
        parts.append((chunk((0.045, 0.045, H - 0.12), at=(x, 0, 0.16 + (H - 0.12 - 0.16) / 2 + 0.06), cut=0.008), M["iron"]))
        parts.append((spire(H - 0.06, H + 0.08, 0.05, at=(x, 0), seg=4), M["gold"]))
    node("fence-railing", parts)


def garden_wall(name, body, cap):
    M = {"body": paint(f"wall {name}", body), "cap": paint(f"wall cap {name}", cap)}
    L, H = 2.0, 0.6
    parts = [
        (chunk((L, 0.3, H), at=(0, 0, H / 2), cut=0.03), M["body"]),
        (chunk((L + 0.04, 0.38, 0.08), at=(0, 0, H + 0.04), cut=0.025), M["cap"]),
    ]
    for x in (-L / 2 + 0.15, L / 2 - 0.15):
        parts.append((chunk((0.34, 0.4, H + 0.2), at=(x, 0, (H + 0.2) / 2), cut=0.04), M["body"]))
        parts.append((chunk((0.42, 0.48, 0.09), at=(x, 0, H + 0.24), cut=0.03), M["cap"]))
        parts.append((spire(H + 0.28, H + 0.42, 0.18, at=(x, 0), seg=4), M["cap"]))
    # A course of bricks picked out along it: two shallow bands, a shade darker.
    node(f"wall-{name}", parts)


def hedge(flowers):
    M = {"leaf": paint("hedge green", GREEN), "dark": paint("hedge dark", GREEN_DARK), "pink": paint("blossom pink", PINK), "white": paint("blossom white", WHITE)}
    L, H = 2.0, 0.85
    parts = [
        (chunk((L, 0.62, 0.2), at=(0, 0, 0.1), cut=0.05), M["dark"]),
        (chunk((L, 0.7, H - 0.15), at=(0, 0, 0.15 + (H - 0.15) / 2), cut=0.16), M["leaf"]),
    ]
    # A few lumps along its top, so it reads as clipped leaves, not a box.
    for k in range(4):
        x = -0.72 + k * 0.48
        parts.append((blob(0.24, at=(x, (k % 2) * 0.06 - 0.03, H - 0.06), scale=(1.25, 1.2, 0.55), seg=6, rings=4), M["leaf"]))
    if flowers:
        spots = [(-0.8, -0.36, 0.5), (-0.45, -0.37, 0.7), (-0.1, -0.36, 0.38), (0.25, -0.37, 0.62), (0.6, -0.36, 0.45), (0.85, -0.37, 0.72),
                 (-0.6, 0.36, 0.55), (0.0, 0.37, 0.7), (0.5, 0.36, 0.4), (-0.3, -0.2, 0.9), (0.4, 0.1, 0.92), (-0.75, 0.15, 0.88)]
        for k, (x, y, z) in enumerate(spots):
            parts.append((chunk((0.1, 0.1, 0.1), at=(x, y, z), cut=0.03), M["pink"] if k % 3 else M["white"]))
    node("hedge-flowering" if flowers else "hedge", parts)


def flower_box():
    M = {"wood": paint("bed wood", PEACH), "soil": paint("bed soil", 0x8a5a44), "leaf": paint("bed leaf", GREEN_DARK),
         "red": paint("flower red", RED), "yellow": paint("flower yellow", YELLOW), "purple": paint("flower purple", PURPLE), "pink": paint("flower pink", PINK)}
    L, D, H = 1.4, 0.55, 0.36
    parts = [
        (chunk((L, D, H), at=(0, 0, H / 2), cut=0.04), M["wood"]),
        (chunk((L - 0.12, D - 0.12, 0.04), at=(0, 0, H + 0.005), cut=0.0), M["soil"]),
        (chunk((L + 0.06, 0.08, 0.06), at=(0, -D / 2, H), cut=0.015), M["wood"]),
        (chunk((L + 0.06, 0.08, 0.06), at=(0, D / 2, H), cut=0.015), M["wood"]),
    ]
    cols = ["red", "yellow", "purple", "pink"]
    for k in range(6):
        x = -0.5 + k * 0.2
        for j, y in enumerate((-0.1, 0.1)):
            c = cols[(k + j * 2) % 4]
            parts.append((blob(0.1, at=(x, y, H + 0.1), scale=(1, 1, 0.8), seg=5, rings=3), M["leaf"]))
            parts.append((chunk((0.1, 0.1, 0.08), at=(x + 0.02, y, H + 0.2 + 0.03 * ((k + j) % 2)), cut=0.03), M[c]))
    node("flower-box", parts)


def flagpole():
    M = {"pole": paint("flagpole white", WHITE), "base": paint("flagpole base", SLATE_PALE), "gold": paint("flagpole gold", GOLD), "trim": paint("flagpole trim", SLATE)}
    parts = [
        (chunk((1.0, 1.0, 0.16), at=(0, 0, 0.08), cut=0.04), M["base"]),
        (chunk((0.7, 0.7, 0.16), at=(0, 0, 0.24), cut=0.04), M["base"]),
        (drum(0.32, 0.5, 0.16, seg=8, cut=0.03), M["trim"]),
        (drum(0.5, 7.0, 0.08, r_top=0.055, seg=8, cut=0.0), M["pole"]),
        (drum(6.98, 7.04, 0.08, seg=8, cut=0.01), M["trim"]),
        (blob(0.12, at=(0, 0, 7.14), seg=8, rings=5), M["gold"]),
        (chunk((0.04, 0.1, 0.18), at=(0.08, 0, 1.3), cut=0.01), M["trim"]),
    ]
    node("flagpole", parts)


def sign_bracket():
    M = {"iron": paint("sign iron", SLATE_DARK), "frame": paint("sign frame", CHARCOAL), "gold": paint("sign gold", GOLD)}
    out, drop, w, h = SIGN_OUT, SIGN_DROP, SIGN_W, SIGN_H
    fz = SIGN_ARM_Z - drop
    parts = [
        # The plate on the wall, and the arm out from it with a scroll brace under it.
        (chunk((0.14, 0.06, 0.5), at=(0, 0.03, SIGN_ARM_Z - 0.12), cut=0.015), M["iron"]),
        (chunk((0.08, out + w / 2 + 0.12, 0.08), at=(0, -(out + w / 2 + 0.12) / 2, SIGN_ARM_Z), cut=0.02), M["iron"]),
        (rod((0, -0.02, SIGN_ARM_Z - 0.34), (0, -0.5, SIGN_ARM_Z - 0.03), 0.03, seg=4), M["iron"]),
        (blob(0.05, at=(0, -(out + w / 2 + 0.14), SIGN_ARM_Z), seg=6, rings=4), M["gold"]),
    ]
    # Two hangers down to the frame, and the frame (four bars round the panel's opening).
    for dy in (-w / 2 + 0.08, w / 2 - 0.08):
        parts.append((rod((0, -out + dy, SIGN_ARM_Z), (0, -out + dy, fz + h / 2), 0.018, seg=4), M["iron"]))
    t = 0.07
    parts.append((chunk((0.1, w + t * 2, t), at=(0, -out, fz + h / 2 + t / 2), cut=0.015), M["frame"]))
    parts.append((chunk((0.1, w + t * 2, t), at=(0, -out, fz - h / 2 - t / 2), cut=0.015), M["frame"]))
    for dy in (-w / 2 - t / 2, w / 2 + t / 2):
        parts.append((chunk((0.1, t, h), at=(0, -out + dy, fz), cut=0.015), M["frame"]))
    # A thin dark board in the middle: the game's lit panels go either side of it.
    parts.append((chunk((0.02, w, h), at=(0, -out, fz), cut=0.0), M["frame"]))
    node("sign-bracket", parts)


def billboard():
    M = {"steel": paint("billboard steel", SLATE), "frame": paint("billboard frame", SLATE_DARK), "walk": paint("billboard walk", SLATE_LIGHT),
         "lamp": paint("billboard lamp", CHARCOAL)}
    w, h, z = BOARD_W, BOARD_H, BOARD_Z
    parts = []
    for x in (-w / 2 + 0.7, w / 2 - 0.7):
        parts.append((chunk((0.22, 0.22, z), at=(x, 0.15, z / 2), cut=0.04), M["steel"]))
        parts.append((rod((x, 0.15, 0.1), (x, 1.0, 0.1), 0.06, seg=4), M["steel"]))
        parts.append((rod((x, 0.15, 1.2), (x, 1.0, 0.1), 0.05, seg=4), M["steel"]))
    # The catwalk along its foot, with a rail.
    zw = z - h / 2 - 0.12
    parts.append((chunk((w, 0.6, 0.06), at=(0, -0.2, zw), cut=0.015), M["walk"]))
    parts.append((chunk((w, 0.05, 0.05), at=(0, -0.47, zw + 0.45), cut=0.01), M["steel"]))
    for k in range(5):
        x = -w / 2 + 0.1 + k * (w - 0.2) / 4
        parts.append((chunk((0.05, 0.05, 0.45), at=(x, -0.47, zw + 0.22), cut=0.01), M["steel"]))
    # The frame round the panel (both faces are the game's), and a thin back between them.
    t = 0.12
    parts.append((chunk((w + t * 2, 0.2, t), at=(0, 0, z + h / 2 + t / 2), cut=0.03), M["frame"]))
    parts.append((chunk((w + t * 2, 0.2, t), at=(0, 0, z - h / 2 - t / 2), cut=0.03), M["frame"]))
    for x in (-w / 2 - t / 2, w / 2 + t / 2):
        parts.append((chunk((t, 0.2, h), at=(x, 0, z), cut=0.03), M["frame"]))
    parts.append((chunk((w, 0.04, h), at=(0, 0, z), cut=0.0), M["frame"]))
    # Lamps on arms over the front, lighting it.
    for x in (-w / 4, w / 4):
        parts.append((rod((x, 0, z + h / 2 + t), (x, -0.45, z + h / 2 + 0.3), 0.03, seg=4), M["steel"]))
        parts.append((chunk((0.24, 0.14, 0.1), at=(x, -0.48, z + h / 2 + 0.3), cut=0.03), M["lamp"]))
    node("billboard", parts)


def rooftop_ac():
    M = {"body": paint("ac body", SLATE_PALE), "trim": paint("ac trim", SLATE), "fan": paint("ac fan", CHARCOAL)}
    parts = [
        (chunk((1.3, 0.9, 0.12), at=(0, 0, 0.06), cut=0.03), M["trim"]),
        (chunk((1.2, 0.8, 0.7), at=(0, 0, 0.47), cut=0.06), M["body"]),
        (drum(0.82, 0.86, 0.3, at=(0.25, 0), seg=8, cut=0.0), M["fan"]),
        (drum(0.82, 0.9, 0.08, at=(0.25, 0), seg=6, cut=0.0), M["trim"]),
    ]
    for k in range(4):
        parts.append((chunk((0.04, 0.02, 0.4), at=(-0.45 + k * 0.1, -0.41, 0.45), cut=0.0), M["trim"]))
    node("rooftop-ac", parts)


def fountain():
    M = {"stone": paint("fountain stone", CREAM), "trim": paint("fountain trim", TAN), "dark": paint("fountain base", SLATE_PALE),
         "water": paint("fountain water", WATER, rough=0.08), "gold": paint("fountain gold", GOLD)}
    R = FOUNTAIN_R
    parts = [
        # The basin: a stepped footing, an octagonal wall, its coping, and the water inside.
        (oct_plate(R + 0.35, 0.12, 0.06), M["dark"]),
        (ring(0.12, 0.62, R, R - 0.4, seg=8), M["stone"]),
        (ring(0.62, 0.74, R + 0.12, R - 0.5, seg=8), M["trim"]),
        (oct_plate(R - 0.35, 0.04, 0.44), M["water"]),
        # The column up the middle, the middle bowl and its water.
        (drum(0.12, 1.75, 0.45, r_top=0.32, seg=8, cut=0.0), M["stone"]),
        (drum(0.12, 0.6, 0.7, r_top=0.55, seg=8, cut=0.05), M["trim"]),
        (drum(1.55, 1.75, 0.6, r_top=1.9, seg=8, cut=0.0), M["stone"]),
        (ring(1.75, 2.0, 1.95, 1.75, seg=8), M["trim"]),
        (drum(1.75, 1.92, 1.78, seg=8, cut=0.0), M["water"]),
        # The top bowl on a slimmer column, its water, and the finial the spray comes from.
        (drum(1.9, 2.95, 0.24, r_top=0.18, seg=8, cut=0.0), M["stone"]),
        (drum(2.8, 2.95, 0.3, r_top=1.0, seg=8, cut=0.0), M["stone"]),
        (ring(2.95, 3.12, 1.05, 0.9, seg=8), M["trim"]),
        (drum(2.95, 3.06, 0.92, seg=8, cut=0.0), M["water"]),
        (drum(3.0, 3.45, 0.16, r_top=0.1, seg=8, cut=0.0), M["stone"]),
        (blob(0.18, at=(0, 0, 3.55), seg=8, rings=5), M["gold"]),
        (drum(3.6, FOUNTAIN_SPOUT, 0.07, r_top=0.04, seg=6, cut=0.0), M["gold"]),
    ]
    node("fountain", parts)


def pond():
    M = {"stone": paint("pond stone", TAN), "cap": paint("pond kerb", CREAM), "water": paint("pond water", WATER, rough=0.08),
         "bed": paint("pond bed", 0x4e8fc2)}
    R = POND_R
    parts = [
        (oct_plate(R, 0.04, 0.02), M["bed"]),
        (oct_plate(R, 0.03, POND_WATER), M["water"]),
        (ring(0.0, 0.3, R + 0.45, R, seg=8), M["stone"]),
        (ring(0.3, 0.38, R + 0.55, R - 0.08, seg=8), M["cap"]),
        # The jet's pedestal in the middle: a little island of stone.
        (drum(0.0, 0.32, 0.6, r_top=0.5, seg=8, cut=0.04), M["stone"]),
        (drum(0.32, 0.5, 0.24, r_top=0.14, seg=8, cut=0.0), M["cap"]),
    ]
    node("pond", parts)


MODELS = [
    ("hydrant", hydrant),
    ("mailbox-a", lambda: node("mailbox-a", mailbox(SLATE_LIGHT, RED))),
    ("mailbox-b", lambda: node("mailbox-b", mailbox(BLUE, YELLOW))),
    ("mailbox-c", lambda: node("mailbox-c", mailbox(GREEN, ORANGE))),
    ("fence-picket", fence_picket),
    ("fence-railing", fence_railing),
    ("wall-brick", lambda: garden_wall("brick", BRICK, CREAM)),
    ("wall-stone", lambda: garden_wall("stone", TAN, CREAM)),
    ("hedge", lambda: hedge(False)),
    ("hedge-flowering", lambda: hedge(True)),
    ("flower-box", flower_box),
    ("flagpole", flagpole),
    ("sign-bracket", sign_bracket),
    ("billboard", billboard),
    ("rooftop-ac", rooftop_ac),
    ("fountain", fountain),
    ("pond", pond),
]


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    for name, build in MODELS:
        if argv and name not in argv:
            continue
        clear()
        build()
        footprint(name)
        export("props", name)


main()

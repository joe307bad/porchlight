# Rides for the town: four skateboards, four bikes, and a skate shop's wall rack
# of decks, exported to Models/rides/ as glTF:
#
#   blender --background --python unity/Tools~/rides/rides.py [-- previews-dir]
#
# (Blender's glTF exporter needs numpy: Blender for macOS bundles it; on Linux
# point PYTHONPATH at a numpy built for Blender's Python.)
#
# Sizes are metres, to the people (1.72 tall); the game scales a ride by the
# same 0.36/1.72 it scales the people by. Each faces glTF +z with y up, its
# root on the ground (y 0) and centred. Blender is z-up with the front down -y:
# glTF (x, y, z) is Blender (x, -z, y). The rider's left is glTF +x (as the
# Kenney cars' "wheel-front-left" is), which glTFast's x flip makes Unity's -x.
#
#   rides/skateboard-classic    a popsicle deck (0.80 x 0.21) with kicked nose
#                               and tail, dark griptape on top, a printed
#                               bottom over maple edges, white 54 mm wheels;
#                               the deck's top 0.10 off the ground
#   rides/skateboard-cruiser    shorter and wider (0.70 x 0.25), flatter kicks,
#                               big soft coloured 60 mm wheels
#   rides/skateboard-longboard  a long drop-through (1.00 x 0.24): the deck sits
#                               low between wide trucks bolted through it, 65 mm
#                               wheels
#   rides/skateboard-mini       a bright plastic mini board (0.56 x 0.15)
#   rides/bike-cruiser          a pastel beach cruiser: curving tubes, swept-back
#                               bars, a wicker basket, fenders, 0.66 wheels
#   rides/bike-bmx              a small frame, riser bars, pegs, knobbly 0.5
#                               tyres on mag wheels, the seat slammed low
#   rides/bike-road             drop bars, thin 0.68 tyres on deep rims, a tall
#                               head tube
#   rides/bike-city             an upright step-through: a rear rack, a bell, a
#                               front lamp, fenders and a chain guard, 0.66 wheels
#   rides/deck-rack             a skate shop's wall rack (1.6 wide, 1.8 tall,
#                               0.25 deep, its back against glTF -z) holding six
#                               decks upright, bottoms out, a shelf of wheels
#                               under them and a header board over them
#
# And for the skate shop's room, two pieces of furniture at the furniture kit's
# scale (storefronts/displays.py's: a counter 0.42 tall), each one mesh, its
# middle on the floor, in Models/furniture/:
#
#   furniture/displayDeckRack   seven decks on a wall rack, prints out, a shelf of
#                               wheels under them: 0.90 wide, 0.85 tall, 0.19 deep
#   furniture/displayBike       the road bike on a low plinth, a stand holding its
#                               rear wheel, nose to +z along its length: 0.75 long
#                               (z), 0.19 wide, 0.42 tall
#
# The nodes the game finds by name and animates (each pivot at its node's
# origin, and every node unturned but the fork, so its own axes are the
# model's):
#
#   board   skateboard-<kind>     the root, on the ground
#             deck                the deck's middle (in its thickness); parent of the rest
#               truck-f, truck-b  at z +-(truck spacing / 2), origins on the axle
#                 wheel-fl, wheel-fr / wheel-bl, wheel-br   wheel centres, spin about x
#               foot-front, foot-back   (empties) on the deck's top over each truck's bolts
#   bike    frame                 on the ground midway between the tyres' contact points;
#                                 the game leans the bike about it
#             wheel-r             the rear hub, spins about x
#             fork                the head tube's bottom, turned so its own +y runs up the
#                                 steering axis (a 70 degree head angle: tipped back 20
#                                 degrees about x); the game steers about its own y
#               wheel-f           the front hub, spins about its own x (the axle)
#               handlebar         the stem's clamp
#                 grip-l, grip-r  (empties) where each hand holds
#             crank               the bottom bracket, turns about x
#               pedal-l, pedal-r  the pedal spindles, one crank length behind and ahead
#             saddle              (empty) the saddle's top middle
#
# The bikes are sized to the people's armature (read from character-5-2-3.glb):
# the saddle sits so that from its top to a pedal at the bottom of its turn is
# 0.95 of a leg (hip joint to sole); 0.85 on the BMX, whose seat is slammed. The
# grips are where a rider's hands reach with elbows a little bent, the torso
# leaning as each bike's rider would. It prints those numbers, and every ride's
# measurements as JSON (read back out of the files it wrote), for Catalog.RIDE_*.
# It fails (exits 1) if a file is missing any node the game looks for.

import json
import math
import os
import struct
import sys

import bpy
import bmesh
import mathutils

HERE = os.path.dirname(os.path.abspath(__file__))
MODELS = os.path.normpath(os.path.join(HERE, "..", "..", "Assets", "Porchlight", "Models"))
OUT = os.path.join(MODELS, "rides")
ARMATURE_FROM = os.path.join(MODELS, "people", "character-5-2-3.glb")
V = mathutils.Vector
M = mathutils.Matrix

HEAD_ANGLE = 70.0  # degrees up from the ground
FORK_TILT = math.radians(90.0 - HEAD_ANGLE)


def clear():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    MATS.clear()
    NODES.clear()


MATS = {}


def material(name, rgb, rough=0.7, metal=0.0, emit=0.0):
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


# --- Shapes (bmesh, in whatever coordinates they're given) ----------------------------------

def place(bm, scale=(1, 1, 1), rot=None, at=(0, 0, 0)):
    m = M.Translation(V(at))
    if rot is not None:
        m = m @ rot
    m = m @ M.Diagonal(V((*scale, 1)))
    bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
    return bm


def ball(r=1.0, seg=8, rings=6, scale=(1, 1, 1), at=(0, 0, 0)):
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=seg, v_segments=rings, radius=r)
    return place(bm, scale, None, at)


def box(size, at=(0, 0, 0), rot=None):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    return place(bm, size, rot, at)


def tube(a, b, r1, r2=None, seg=8, caps=True):
    """A cylinder (or cone) from point a to point b."""
    a, b = V(a), V(b)
    r2 = r1 if r2 is None else r2
    d = b - a
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=caps, segments=seg, radius1=r1, radius2=r2, depth=d.length)
    rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
    return place(bm, (1, 1, 1), rot, (a + b) / 2)


def ring(r_major, r_minor, at=(0, 0, 0), seg=12, seg_minor=5, rot=None, scale=(1, 1, 1)):
    """A torus round z (turned by rot)."""
    bm = bmesh.new()
    verts = []
    for i in range(seg):
        a = 2 * math.pi * i / seg
        row = []
        for j in range(seg_minor):
            b = 2 * math.pi * j / seg_minor
            row.append(bm.verts.new(((r_major + r_minor * math.cos(b)) * math.cos(a),
                                     (r_major + r_minor * math.cos(b)) * math.sin(a), r_minor * math.sin(b))))
        verts.append(row)
    for i in range(seg):
        for j in range(seg_minor):
            bm.faces.new((verts[i][j], verts[(i + 1) % seg][j], verts[(i + 1) % seg][(j + 1) % seg_minor], verts[i][(j + 1) % seg_minor]))
    return place(bm, scale, rot, at)


ROT_X_AXLE = M.Rotation(math.pi / 2, 4, "Y")  # turns a shape built round z to lie round x


def lathe(profile, seg=12, at=(0, 0, 0), loop=False):
    """A solid of revolution round x: profile is [(x, r), ...] from one face to the other, capped;
    or, with `loop`, a closed cross-section swept round (a hoop with a hole through it, like a rim)."""
    bm = bmesh.new()
    rows = []
    for x, r in profile:
        rows.append([bm.verts.new((x, r * math.cos(2 * math.pi * i / seg), r * math.sin(2 * math.pi * i / seg))) for i in range(seg)])
    pairs = list(zip(rows, rows[1:])) + ([(rows[-1], rows[0])] if loop else [])
    for a, b in pairs:
        for i in range(seg):
            j = (i + 1) % seg
            bm.faces.new((a[i], a[j], b[j], b[i]))
    if not loop:
        bm.faces.new(list(reversed(rows[0])))
        bm.faces.new(rows[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return place(bm, at=at)


def polytube(points, r, seg=6, joints=None):
    """Tubes along a polyline, a ball at each bend so the joins stay round."""
    out = []
    for a, b in zip(points, points[1:]):
        out.append(tube(a, b, r, seg=seg))
    if joints is None:
        joints = len(points) <= 4  # a smooth curve's bends are too slight to show a seam
    if joints:
        for p in points[1:-1]:
            out.append(ball(r, seg, 4, at=p))
    return merge(*out)


def bezier(a, c, b, n=6):
    a, c, b = V(a), V(c), V(b)
    return [a * (1 - t) ** 2 + c * 2 * t * (1 - t) + b * t * t for t in (i / n for i in range(n + 1))]


def merge(*bms):
    out = bmesh.new()
    for bm in bms:
        me = bpy.data.meshes.new("tmp")
        bm.to_mesh(me)
        bm.free()
        out.from_mesh(me)
        bpy.data.meshes.remove(me)
    return out


# --- Nodes ------------------------------------------------------------------------------------

NODES = {}  # name -> (object, its world matrix)


def node(name, parent=None, at=(0, 0, 0), rot=None, pieces=(), local=False):
    """A node: a mesh of `pieces` [(bmesh, material)] (in model coordinates, or the node's own if
    `local`), or an empty with none. Its origin is `at`; it's turned as its parent is unless `rot`
    (a world rotation) says otherwise, so a child's own turn is identity."""
    pw = NODES[parent][1] if parent else M.Identity(4)
    R = rot if rot is not None else pw.to_3x3().normalized().to_4x4()
    W = M.Translation(V(at)) @ R
    if pieces:
        whole = bmesh.new()
        mats = []
        for bm, mat in pieces:
            if mat not in mats:
                mats.append(mat)
            k = mats.index(mat)
            for f in bm.faces:
                f.material_index = k
            me = bpy.data.meshes.new("tmp")
            bm.to_mesh(me)
            bm.free()
            whole.from_mesh(me)
            bpy.data.meshes.remove(me)
        if not local:
            bmesh.ops.transform(whole, matrix=W.inverted(), verts=whole.verts)
        whole.normal_update()
        me = bpy.data.meshes.new(name)
        whole.to_mesh(me)
        whole.free()
        for p in me.polygons:
            p.use_smooth = False
        for m in mats:
            me.materials.append(m)
        ob = bpy.data.objects.new(name, me)
    else:
        ob = bpy.data.objects.new(name, None)
        ob.empty_display_size = 0.03
    bpy.context.scene.collection.objects.link(ob)
    if parent:
        ob.parent = NODES[parent][0]
        ob.matrix_parent_inverse = M.Identity(4)
    ob.matrix_basis = pw.inverted() @ W
    NODES[name] = (ob, W)
    return ob


# --- The people's armature ---------------------------------------------------------------------

def measure_people():
    """Hip-joint height, leg length (hip to sole down UpperLeg, Leg, Foot) and arm reach (shoulder
    joint to the hand's grip point) from the people's armature, in metres."""
    clear()
    bpy.ops.import_scene.gltf(filepath=ARMATURE_FROM)
    arm = next(o for o in bpy.context.scene.objects if o.type == "ARMATURE")
    body = next(o for o in bpy.context.scene.objects if o.type == "MESH" and o.parent == arm)
    mw = arm.matrix_world
    bones = arm.data.bones

    def head(n):
        return mw @ bones[n].head_local

    sole = min((body.matrix_world @ v.co).z for v in body.data.vertices)
    top = max((body.matrix_world @ v.co).z for v in body.data.vertices)
    hip = head("UpperLeg.L")
    leg = (head("Leg.L") - hip).length + (head("Foot.L") - head("Leg.L")).length + (head("Foot.L").z - sole)
    shoulder = head("Arm.L")
    grip = head("IteamSlot.L")  # the palm, where the people hold things
    reach = (head("ForeArm.L") - shoulder).length + (head("Hand.L") - head("ForeArm.L")).length + (grip - head("Hand.L")).length
    return {
        "height": round(top - sole, 4),
        "hip_height": round(hip.z - sole, 4),
        "leg_length": round(leg, 4),
        "shoulder_height": round(shoulder.z - sole, 4),
        "shoulder_over_hip": round(shoulder.z - hip.z, 4),
        "shoulder_half_width": round(abs(shoulder.y), 4),
        "arm_reach": round(reach, 4),
        "hip_half_width": round(abs(hip.y), 4),
    }


# --- Skateboards ------------------------------------------------------------------------------

BOARDS = {
    "classic": dict(L=0.80, W=0.21, t=0.013, top=0.10, kick=0.05, spacing=0.36, wheel_r=0.027, wheel_w=0.032,
                    track=0.17, drop=False, deck=(0.86, 0.22, 0.12), print2=(0.98, 0.78, 0.15), edge=(0.86, 0.68, 0.45),
                    wheel=(0.95, 0.94, 0.9), grip=True),
    "cruiser": dict(L=0.70, W=0.25, t=0.014, top=0.11, kick=0.025, spacing=0.38, wheel_r=0.030, wheel_w=0.045,
                    track=0.19, drop=False, deck=(0.12, 0.55, 0.72), print2=(0.98, 0.9, 0.75), edge=(0.80, 0.62, 0.40),
                    wheel=(0.98, 0.45, 0.25), grip=True),
    "longboard": dict(L=1.00, W=0.24, t=0.014, top=0.085, kick=0.02, spacing=0.62, wheel_r=0.0325, wheel_w=0.05,
                      track=0.25, drop=True, deck=(0.15, 0.42, 0.22), print2=(0.95, 0.95, 0.9), edge=(0.80, 0.62, 0.40),
                      wheel=(0.55, 0.85, 0.3), grip=True),
    "mini": dict(L=0.56, W=0.15, t=0.014, top=0.095, kick=0.03, spacing=0.30, wheel_r=0.026, wheel_w=0.035,
                 track=0.115, drop=False, deck=(0.98, 0.2, 0.55), print2=(0.85, 0.12, 0.45), edge=None,
                 wheel=(0.98, 0.85, 0.15), grip=False),
}
KICK_FRAC = 0.18


def deck_shape(c, top_mat, bottom_mat, print_mat, edge_mat):
    """The deck round its own middle (Blender: nose to -y, top up): a plank with rounded ends,
    the last 18% of each end bent up `kick`. Griptape (or plastic) on top, a printed bottom
    (a band across its middle in a second colour), and its edges."""
    L, W, t = c["L"], c["W"], c["t"]
    k = KICK_FRAC * L
    rc = W / 2  # the ends' rounding

    def lift(s):
        f = max(0.0, (abs(s) - (L / 2 - k)) / k)
        return c["kick"] * f ** 1.6

    def half(s):
        d = abs(s) - (L / 2 - rc)
        return W / 2 if d <= 0 else math.sqrt(max(rc * rc - d * d, 0.0))

    stations = set()
    for i in range(7):
        a = math.radians(84 * i / 6)
        stations.add(round(L / 2 - rc + rc * math.sin(a), 5))
    for f in (0.0, 0.33, 0.66):
        stations.add(round(L / 2 - k + k * f, 5))
    for s in (0.0, c["spacing"] / 2 - 0.03, c["spacing"] / 2 + 0.03, L * 0.12):
        stations.add(round(s, 5))
    pos = sorted(s for s in stations if 0 <= s <= L / 2)
    ss = sorted(set([-s for s in pos] + pos))
    tops, bots, edges = bmesh.new(), bmesh.new(), bmesh.new()
    band = L * 0.12

    rows = []
    for s in ss:
        z = lift(s)
        w = half(s)
        rows.append((s, w, z))
    # Top and bottom, quad by quad between stations; the bottom's band in the print colour.
    prints = bmesh.new()
    for (s0, w0, z0), (s1, w1, z1) in zip(rows, rows[1:]):
        quad = [(-w0, -s0, z0 + t / 2), (w0, -s0, z0 + t / 2), (w1, -s1, z1 + t / 2), (-w1, -s1, z1 + t / 2)]
        tops.faces.new([tops.verts.new(p) for p in quad])
        under = [(x, y, zz - t) for x, y, zz in reversed(quad)]
        target = prints if abs((s0 + s1) / 2) < band else bots
        target.faces.new([target.verts.new(p) for p in under])
        for side in (-1, 1):
            a = (side * w0, -s0, z0 + t / 2)
            b = (side * w1, -s1, z1 + t / 2)
            q = [a, b, (b[0], b[1], b[2] - t), (a[0], a[1], a[2] - t)]
            if side < 0:
                q = list(reversed(q))
            edges.faces.new([edges.verts.new(p) for p in q])
    for (s, w, z), sign in ((rows[0], 1), (rows[-1], -1)):
        q = [(-w, -s, z + t / 2), (w, -s, z + t / 2), (w, -s, z - t / 2), (-w, -s, z - t / 2)]
        if sign < 0:
            q = list(reversed(q))
        edges.faces.new([edges.verts.new(p) for p in q])
    for bm in (tops, bots, prints, edges):
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    # Face every part away from the deck's middle line (the game draws one side only).
    for bm in (bots, prints, edges, tops):
        for f in bm.faces:
            cen = f.calc_center_median()
            s = -cen.y
            mid = V((0, cen.y, lift(s)))
            if f.normal.dot(cen - mid) < 0:
                f.normal_flip()
    return [(tops, top_mat), (bots, bottom_mat), (prints, print_mat), (edges, edge_mat)]


def board_wheel(c, mat, hub_mat, side):
    """A skate wheel round x at the origin: rounded lips, the bearing's hub on the outside face."""
    r, w = c["wheel_r"], c["wheel_w"]
    prof = [(-w / 2, r * 0.45), (-w / 2, r * 0.82), (-w * 0.38, r), (w * 0.38, r), (w / 2, r * 0.82), (w / 2, r * 0.45)]
    prof = [(x * side, rr) for x, rr in prof]
    if side < 0:
        prof = list(reversed(prof))
    tyre = lathe(prof, seg=12)
    hub = lathe([(-w / 2 - 0.001, r * 0.45), (w / 2 + 0.002, r * 0.45)], seg=8)
    return [(tyre, mat), (hub, hub_mat)]


def build_board(kind):
    c = BOARDS[kind]
    name = f"skateboard-{kind}"
    root = node(name)
    grip = material("Griptape", (0.09, 0.09, 0.1), rough=0.95)
    deck_col = material(f"Deck {kind.title()}", c["deck"], rough=0.5)
    print_col = material(f"Deck Print {kind.title()}", c["print2"], rough=0.5)
    edge = material("Maple", c["edge"], rough=0.6) if c["edge"] else deck_col
    top_mat = grip if c["grip"] else material(f"Deck Top {kind.title()}", tuple(x * 0.8 for x in c["deck"]), rough=0.6)
    metal = material("Truck Metal", (0.72, 0.73, 0.76), rough=0.35, metal=0.6)
    bush = material("Bushing", (0.95, 0.75, 0.15), rough=0.6)
    wheel = material(f"Wheel {kind.title()}", c["wheel"], rough=0.6)
    bearing = material("Bearing", (0.2, 0.2, 0.22), rough=0.4, metal=0.5)
    bolt = material("Bolt", (0.25, 0.25, 0.28), rough=0.4, metal=0.6)

    top = c["top"]
    t = c["t"]
    centre = top - t / 2
    deck_pieces = [(place(bm, at=(0, 0, centre)), m) for bm, m in deck_shape(c, top_mat, deck_col, print_col, edge)]
    # Bolt heads on the top over each truck (four each).
    for sz in (1, -1):
        y = -sz * c["spacing"] / 2
        for dx in (-0.025, 0.025):
            for dy in (-0.022, 0.022):
                deck_pieces.append((box((0.008, 0.008, 0.003), at=(dx, y + dy, top + 0.001)), bolt))
    node("deck", name, at=(0, 0, centre), pieces=deck_pieces)

    r = c["wheel_r"]
    axle_z = r
    bottom = top - t
    for code, sz in (("f", 1), ("b", -1)):
        y = -sz * c["spacing"] / 2
        parts = []
        if c["drop"]:
            # Drop-through: the baseplate sits on the deck's top, the truck hangs down through a cut-out.
            parts.append((box((0.07, 0.09, 0.008), at=(0, y, top + 0.004)), metal))
            parts.append((box((0.05, 0.06, top - axle_z), at=(0, y, (top + axle_z) / 2)), metal))
        else:
            parts.append((box((0.065, 0.085, 0.01), at=(0, y, bottom - 0.005)), metal))
            parts.append((box((0.05, 0.05, bottom - 0.01 - axle_z - 0.006), at=(0, y + sz * 0.012, (bottom - 0.01 + axle_z + 0.006) / 2)), metal))
        # Bushings either side of the hanger, then the hanger: a wedge across, narrower at the top.
        parts.append((tube((0, y, axle_z + 0.012), (0, y, axle_z + 0.026), 0.013, seg=8), bush))
        hanger = bmesh.new()
        hw = c["track"] / 2 - c["wheel_w"] / 2 - 0.004
        pts = [(-hw, -0.012, -0.008), (hw, -0.012, -0.008), (hw * 0.55, -0.012, 0.02), (-hw * 0.55, -0.012, 0.02)]
        front = [hanger.verts.new(p) for p in pts]
        back = [hanger.verts.new((x, -yy, z)) for x, yy, z in pts]
        hanger.faces.new(front)
        hanger.faces.new(list(reversed(back)))
        for i in range(4):
            j = (i + 1) % 4
            hanger.faces.new((front[j], front[i], back[i], back[j]))
        bmesh.ops.recalc_face_normals(hanger, faces=hanger.faces)
        parts.append((place(hanger, at=(0, y, axle_z)), metal))
        parts.append((tube((-c["track"] / 2 - c["wheel_w"] / 2 - 0.003, y, axle_z), (c["track"] / 2 + c["wheel_w"] / 2 + 0.003, y, axle_z), 0.004, seg=6), bolt))
        node(f"truck-{code}", "deck", at=(0, y, axle_z), pieces=parts)
        for side, lr in ((1, "l"), (-1, "r")):
            node(f"wheel-{code}{lr}", f"truck-{code}", at=(side * c["track"] / 2, y, axle_z),
                 pieces=board_wheel(c, wheel, bearing, side), local=True)
    node("foot-front", "deck", at=(0, -c["spacing"] / 2, top))
    node("foot-back", "deck", at=(0, c["spacing"] / 2, top))
    return root


CONTRACT_BOARD = {"deck": None, "truck-f": "deck", "truck-b": "deck", "wheel-fl": "truck-f", "wheel-fr": "truck-f",
                  "wheel-bl": "truck-b", "wheel-br": "truck-b", "foot-front": "deck", "foot-back": "deck"}


# --- Bikes ------------------------------------------------------------------------------------

def P(fwd, up, x=0.0):
    """Model coordinates (forward, up, left) to Blender's."""
    return V((x, -fwd, up))


BIKES = {
    "cruiser": dict(R=0.33, tyre=0.03, cs=0.46, fc=0.66, bb_h=0.27, crank=0.12, seat_angle=68, fit=0.95,
                    head_len=0.13, lean=5, reach=0.80, grip_rise=0.14, grip_w=0.30, bars="swept", frame="cruiser",
                    paint=(0.55, 0.85, 0.78), trim=(0.98, 0.96, 0.88), tyre_col=(0.12, 0.11, 0.1), wall=(0.96, 0.94, 0.86),
                    saddle_w=0.20, fenders=True, basket=True),
    "bmx": dict(R=0.25, tyre=0.03, cs=0.36, fc=0.52, bb_h=0.29, crank=0.11, seat_angle=70, fit=0.85,
                head_len=0.10, lean=15, reach=0.80, grip_rise=0.20, grip_w=0.30, bars="riser", frame="diamond",
                paint=(0.92, 0.22, 0.12), trim=(0.15, 0.15, 0.17), tyre_col=(0.1, 0.1, 0.1), wall=None,
                saddle_w=0.13, knobby=True, pegs=True, mags=True),
    "road": dict(R=0.34, tyre=0.014, cs=0.41, fc=0.60, bb_h=0.27, crank=0.12, seat_angle=73, fit=0.95,
                 head_len=0.16, lean=30, reach=0.80, grip_rise=0.04, grip_w=0.21, bars="drop", frame="diamond",
                 paint=(0.15, 0.38, 0.85), trim=(0.96, 0.96, 0.96), tyre_col=(0.08, 0.08, 0.09), wall=None,
                 saddle_w=0.12, deep=True),
    "city": dict(R=0.33, tyre=0.022, cs=0.45, fc=0.64, bb_h=0.27, crank=0.12, seat_angle=69, fit=0.95,
                 head_len=0.14, lean=0, reach=0.80, grip_rise=0.14, grip_w=0.27, bars="swept", frame="step",
                 paint=(0.12, 0.36, 0.3), trim=(0.88, 0.84, 0.72), tyre_col=(0.1, 0.1, 0.1), wall=None,
                 saddle_w=0.18, fenders=True, rack=True, bell=True, lamp=True, guard=True),
}


def bike_geometry(c, people):
    """Where everything goes, in (forward, up) metres from the frame's origin, worked out from the
    wheels, the bottom bracket and the rider."""
    g = {}
    wb = c["cs"] + c["fc"]
    g["wheelbase"] = wb
    g["rear"] = (-wb / 2, c["R"])
    g["front"] = (wb / 2, c["R"])
    g["bb"] = (-wb / 2 + c["cs"], c["bb_h"])
    # The saddle up the seat tube's line, so that its top is fit x leg from a pedal at the bottom.
    D = c["fit"] * people["leg_length"]
    sa = math.radians(c["seat_angle"])
    cr = c["crank"]
    s = math.sin(sa)
    tt = -s * cr + math.sqrt(s * s * cr * cr - cr * cr + D * D)
    g["seat_dir"] = (-math.cos(sa), s)
    g["saddle"] = (g["bb"][0] - tt * math.cos(sa), g["bb"][1] + tt * s)
    g["saddle_to_pedal"] = D
    # The steering axis: tipped back 20 degrees, 4.5 cm behind the front hub (the fork's offset).
    u = (-math.sin(FORK_TILT), math.cos(FORK_TILT))
    n = (math.cos(FORK_TILT), math.sin(FORK_TILT))
    off = 0.045
    A = (g["front"][0] - off * n[0], g["front"][1] - off * n[1])
    hb = 2 * c["R"] + 0.05  # the crown just over the tyre
    lam = (hb - A[1]) / u[1]
    g["axis"] = u
    g["head_bottom"] = (A[0] + lam * u[0], hb)
    g["head_top"] = (g["head_bottom"][0] + c["head_len"] * u[0], g["head_bottom"][1] + c["head_len"] * u[1])
    # The rider: hips just over the saddle, the torso leaning forward `lean`, hands where the arms
    # reach (`reach` of their length, so the elbows bend a little) at the grips' height.
    hip = (g["saddle"][0], g["saddle"][1] + 0.07)
    lean = math.radians(c["lean"])
    sh = (hip[0] + people["shoulder_over_hip"] * math.sin(lean), hip[1] + people["shoulder_over_hip"] * math.cos(lean))
    gu = g["head_top"][1] + c["grip_rise"]
    reach = c["reach"] * people["arm_reach"]
    dz = sh[1] - gu
    g["grip"] = (sh[0] + math.sqrt(max(reach * reach - dz * dz, 0.0)), gu)
    g["shoulder"] = sh
    return g


def bike_wheel(c, R, tyre_mat, wall_mat, rim_mat, hub_mat, spoke_mat, cog=None):
    """A wheel round x at the origin: the tyre, its rim, hub and spokes (or mag spokes)."""
    tr = c["tyre"]
    seg = 16
    pieces = [(ring(R - tr, tr, seg=seg, seg_minor=5, rot=ROT_X_AXLE), tyre_mat)]
    if wall_mat is not None:
        for side in (-1, 1):
            pieces.append((ring(R - tr * 1.25, tr * 0.45, at=(side * tr * 0.72, 0, 0), seg=seg, seg_minor=3, rot=ROT_X_AXLE), wall_mat))
    if c.get("knobby"):
        for i in range(20):
            a = 2 * math.pi * (i + 0.5) / 20
            for side in (-1, 1) if i % 2 else (0,):
                pieces.append((box((0.018, 0.022, 0.012), at=(side * 0.012, (R - 0.006) * math.cos(a), (R - 0.006) * math.sin(a)),
                                   rot=M.Rotation(a - math.pi / 2, 4, "X")), tyre_mat))
    rim_r = R - 2 * tr
    depth = 0.035 if c.get("deep") else 0.012
    rim = lathe([(-0.011, rim_r - depth), (-0.011, rim_r + 0.004), (0.011, rim_r + 0.004), (0.011, rim_r - depth)], seg=seg, loop=True)
    pieces.append((rim, rim_mat))
    pieces.append((lathe([(-0.045, 0.012), (-0.035, 0.022), (0.035, 0.022), (0.045, 0.012)], seg=8), hub_mat))
    if c.get("mags"):
        for i in range(5):
            a = 2 * math.pi * i / 5
            d = V((0, math.cos(a), math.sin(a)))
            pieces.append((tube(d * 0.02, d * (rim_r - depth + 0.005), 0.012, 0.009, seg=5), spoke_mat))
    else:
        for i in range(12):
            a = 2 * math.pi * i / 12
            d = V((0, math.cos(a), math.sin(a)))
            side = 0.03 if i % 2 else -0.03
            pieces.append((tube(V((side, 0, 0)) + d * 0.018, d * (rim_r - depth + 0.003), 0.0025, seg=3, caps=False), spoke_mat))
    if cog is not None:
        pieces.append((lathe([(-0.052, 0.036), (-0.046, 0.036)], seg=12), cog))
    return pieces


def build_bike(kind, people):
    c = BIKES[kind]
    g = bike_geometry(c, people)
    paint = material(f"Paint {kind.title()}", c["paint"], rough=0.35)
    trim = material(f"Trim {kind.title()}", c["trim"], rough=0.4)
    tyre = material("Tyre", c["tyre_col"], rough=0.9)
    wall = material("Whitewall", c["wall"], rough=0.8) if c["wall"] else None
    chrome = material("Chrome", (0.8, 0.81, 0.84), rough=0.2, metal=0.9)
    dark = material("Black Metal", (0.12, 0.12, 0.13), rough=0.4, metal=0.5)
    seat = material("Saddle", (0.35, 0.2, 0.1) if kind in ("cruiser", "city") else (0.1, 0.1, 0.11), rough=0.6)
    rubber = material("Grip Rubber", (0.32, 0.2, 0.12) if kind in ("cruiser", "city") else (0.08, 0.08, 0.08), rough=0.9)
    R = c["R"]

    rear = P(*g["rear"])
    front = P(*g["front"])
    bb = P(*g["bb"])
    hb = P(*g["head_bottom"])
    ht = P(*g["head_top"])
    saddle = P(*g["saddle"])
    axis = P(*g["axis"]) - P(0, 0)
    sd = V(g["seat_dir"])
    seat_dir = P(sd.x, sd.y) - P(0, 0)
    # Where the seat tube ends and the seat post (silver) begins.
    cluster = saddle - seat_dir * 0.13
    stay_x = 0.06

    frame = []
    r_tube = 0.022 if kind != "road" else 0.018
    frame.append((tube(hb - axis * 0.02, ht + axis * 0.015, 0.028, seg=8), paint))
    frame.append((tube(bb, cluster, r_tube, seg=6), paint))
    if c["frame"] == "diamond":
        frame.append((tube(ht - axis * 0.02, cluster + seat_dir * 0.01, r_tube, seg=6), paint))
        frame.append((tube(hb + axis * 0.02, bb, r_tube * 1.15, seg=6), paint))
    elif c["frame"] == "cruiser":
        # A top tube swooping down from the head, and a twin below it, curving into the seat tube.
        frame.append((polytube(bezier(ht - axis * 0.02, (ht + cluster) / 2 + V((0, 0, -0.12)), cluster), r_tube, seg=6), paint))
        frame.append((polytube(bezier(hb + axis * 0.03, (hb + bb) / 2 + V((0, -0.08, -0.05)), bb), r_tube * 1.2, seg=6), paint))
        mid = bb + seat_dir * 0.12
        frame.append((polytube(bezier(hb + axis * 0.06, (hb + mid) / 2 + V((0, 0.0, 0.02)), mid), r_tube * 0.8, seg=6), trim))
    else:  # step-through: one fat tube sweeping low from the head to the bottom bracket, a thin one above it
        frame.append((polytube(bezier(ht - axis * 0.03, P(g["bb"][0] + 0.18, g["bb"][1] + 0.02), bb + V((0, 0, 0.02))), r_tube * 1.3, seg=6), paint))
        frame.append((polytube(bezier(hb + axis * 0.02, P(g["bb"][0] + 0.12, g["bb"][1] + 0.14), bb + seat_dir * 0.17), r_tube * 0.8, seg=6), paint))
    for side in (-1, 1):
        frame.append((tube(bb + V((side * 0.03, 0, 0)), rear + V((side * stay_x, 0, 0)), r_tube * 0.6, seg=6), paint))
        frame.append((tube(cluster - seat_dir * 0.02 + V((side * 0.015, 0, 0)), rear + V((side * stay_x, 0, 0)), r_tube * 0.55, seg=6), paint))
    frame.append((ball(0.03, 8, 5, at=bb), paint))
    # The seat post and saddle (its top at `saddle`): wide and padded, or narrow, nose forward.
    frame.append((tube(cluster - seat_dir * 0.02, saddle - V((0, 0, 0.03)), 0.014, seg=6), chrome))
    sw = c["saddle_w"]
    sbm = bmesh.new()
    outline = [(-0.04, -0.13), (0.04, -0.13), (sw / 2, 0.0), (sw / 2, 0.06), (sw * 0.3, 0.09), (-sw * 0.3, 0.09), (-sw / 2, 0.06), (-sw / 2, 0.0)]
    topv = [sbm.verts.new((x, y, 0.0)) for x, y in outline]
    botv = [sbm.verts.new((x * 0.85, y * 0.9, -0.045)) for x, y in outline]
    sbm.faces.new(topv)
    sbm.faces.new(list(reversed(botv)))
    for i in range(len(outline)):
        j = (i + 1) % len(outline)
        sbm.faces.new((topv[j], topv[i], botv[i], botv[j]))
    bmesh.ops.recalc_face_normals(sbm, faces=sbm.faces)
    frame.append((place(sbm, at=saddle), seat))
    if kind in ("cruiser", "city"):
        for side in (-1, 1):
            frame.append((tube(saddle + V((side * 0.05, 0.05, -0.045)), saddle + V((side * 0.05, 0.05, -0.09)), 0.01, seg=5), chrome))
    # The chain on the drive side (the rider's right, -x): from the chainring to the cog, top and bottom.
    cx = -0.05
    ring_r = 0.09 if kind != "bmx" else 0.07
    for dz, rr in ((1, 1), (-1, 1)):
        frame.append((tube(bb + V((cx, 0, dz * ring_r)), rear + V((cx, 0, dz * 0.036)), 0.005, seg=4), dark))
    if c.get("guard"):
        frame.append((box((0.012, (rear - bb).length * 0.75, 0.05), at=(bb + rear) / 2 + V((cx - 0.02, 0.03, 0.06))), paint))
    # Rear fender, the rack over it, pegs on the rear axle, and the dropouts' nuts.
    if c.get("fenders"):
        frame.append((fender(rear, R, 30, 175, 0.07 if kind == "cruiser" else 0.06), paint if kind == "city" else trim))
        frame.append((tube(cluster - seat_dir * 0.05, rear + V((0, 0.0, R + 0.015)) + V((0, 0.05, 0)), 0.006, seg=4), trim))
    if c.get("rack"):
        top_h = 2 * R + 0.07
        y0 = (cluster - seat_dir * 0.03).y
        y1 = rear.y + 0.18
        rack = [tube(V((s * 0.07, y0, top_h)), V((s * 0.07, y1, top_h)), 0.008, seg=5) for s in (-1, 1)]
        rack += [tube(V((-0.07, y, top_h)), V((0.07, y, top_h)), 0.007, seg=5) for y in (y0 + 0.02, (y0 + y1) / 2, y1)]
        rack += [tube(V((s * 0.07, y1, top_h)), rear + V((s * (stay_x + 0.01), 0, 0)), 0.007, seg=5) for s in (-1, 1)]
        rack += [tube(V((s * 0.07, y0 + 0.02, top_h)), cluster - seat_dir * 0.03 + V((s * 0.015, 0, 0)), 0.006, seg=4) for s in (-1, 1)]
        frame.append((merge(*rack), dark))
        frame.append((box((0.05, 0.015, 0.03), at=V((0, y1 + 0.01, top_h - 0.02))), material("Reflector", (0.9, 0.08, 0.05), rough=0.3)))
    if c.get("pegs"):
        for s in (-1, 1):
            frame.append((tube(rear + V((s * 0.05, 0, 0)), rear + V((s * 0.15, 0, 0)), 0.02, seg=8), chrome))
    for s in (-1, 1):
        frame.append((tube(rear + V((s * 0.05, 0, 0)), rear + V((s * 0.075, 0, 0)), 0.009, seg=6), chrome))
    node("frame", pieces=frame)

    # The rear wheel, its cog on the drive side.
    node("wheel-r", "frame", at=rear, pieces=bike_wheel(c, R, tyre, wall, chrome if kind != "road" else dark, chrome, chrome, cog=dark), local=True)

    # The fork, turned up the steering axis.
    fork_rot = M.Rotation(-FORK_TILT, 4, "X")
    fork = []
    crown = hb - axis * 0.012
    fw = 0.055
    fork.append((box((2 * fw + 0.03, 0.05, 0.03), at=crown - axis * 0.01, rot=fork_rot), paint if kind != "cruiser" else chrome))
    for s in (-1, 1):
        bend = crown - axis * ((crown.z - front.z) / axis.z * 0.55) + V((s * fw, 0, 0))
        fork.append((polytube([crown + V((s * fw, 0, -0.01)), bend, front + V((s * fw, 0, 0))], 0.014, seg=6), paint))
        fork.append((tube(front + V((s * fw, 0, 0)), front + V((s * 0.075, 0, 0)), 0.009, seg=6), chrome))
    if c.get("pegs"):
        for s in (-1, 1):
            fork.append((tube(front + V((s * 0.07, 0, 0)), front + V((s * 0.16, 0, 0)), 0.02, seg=8), chrome))
    if c.get("fenders"):
        fork.append((fender(front, R, 20, 140, 0.07 if kind == "cruiser" else 0.06), paint if kind == "city" else trim))
    if c.get("lamp"):
        lamp_at = crown + P(0.07, -0.02)
        fork.append((tube(lamp_at - P(0.03, 0), lamp_at + P(0.02, 0), 0.03, 0.035, seg=8), dark))
        fork.append((tube(lamp_at + P(0.02, 0), lamp_at + P(0.026, 0), 0.03, seg=8), material("Lamp Glass", (1.0, 0.92, 0.6), rough=0.2, emit=2.0)))
        fork.append((tube(lamp_at - P(0.03, 0), crown, 0.008, seg=4), dark))
    if c.get("basket"):
        bc = ht + P(0.17, -0.04)
        fork.append((basket(bc, 0.32, 0.24, 0.2), material("Wicker", (0.72, 0.52, 0.28), rough=0.95)))
        fork.append((tube(bc + P(-0.12, -0.08), ht, 0.008, seg=4), dark))
        for s in (-1, 1):
            fork.append((tube(bc + P(0.0, -0.1, s * 0.1), front + V((s * 0.07, 0, 0)), 0.006, seg=4), dark))
    node("fork", "frame", at=hb, rot=fork_rot, pieces=fork)
    node("wheel-f", "fork", at=front, pieces=bike_wheel(c, R, tyre, wall, chrome if kind != "road" else dark, chrome, chrome), local=True)

    # The handlebar: a stem up the steerer to the clamp, then the bars out to the grips.
    gw = c["grip_w"]
    grip_f, grip_u = g["grip"]
    bars = []
    style = c["bars"]
    if style == "drop":
        clamp = ht + axis * 0.03 + P(0.09, 0.0)
        bars.append((tube(ht - axis * 0.01, ht + axis * 0.035, 0.018, seg=6), dark))
        bars.append((tube(ht + axis * 0.03, clamp, 0.016, seg=6), dark))
        g["clamp"] = clamp
        tops = gw - 0.02
        bars.append((tube(clamp + V((-tops, 0, 0)), clamp + V((tops, 0, 0)), 0.013, seg=6), chrome))
        for s in (-1, 1):
            hood = P(grip_f, grip_u, s * gw)
            path = [clamp + V((s * tops, 0, 0)), clamp + V((s * gw, 0, 0)) + P(0.03, 0.0), hood - P(0.02, 0.025),
                    hood + P(0.035, -0.07), hood + P(0.0, -0.14), hood + P(-0.08, -0.14)]
            bars.append((polytube(path, 0.012, seg=6), material("Bar Tape", (0.08, 0.08, 0.09), rough=0.9)))
            bars.append((box((0.03, 0.05, 0.045), at=hood + P(0.01, 0.0)), rubber))
    else:
        rise = 0.05 if style == "swept" else 0.04
        clamp = ht + axis * rise
        bars.append((tube(ht - axis * 0.01, clamp + axis * 0.02, 0.016, seg=6), chrome if style == "swept" else dark))
        g["clamp"] = clamp
        for s in (-1, 1):
            inner = P(grip_f, grip_u, s * (gw - 0.06))
            if style == "swept":
                path = [clamp, clamp + V((s * 0.14, 0, 0)), clamp.lerp(inner, 0.5) + V((s * 0.08, 0, 0.03)) + V((0, 0, 0.02)), inner]
                path[2].x = s * (gw - 0.04) * 0.75
            else:
                path = [clamp, clamp + V((s * 0.09, 0, 0)), V((s * 0.13, inner.y + 0.01, inner.z - 0.0)), inner]
            bars.append((polytube(path, 0.012, seg=6), chrome))
            bars.append((tube(P(grip_f, grip_u, s * (gw - 0.06)), P(grip_f, grip_u, s * (gw + 0.06)), 0.019, seg=8), rubber))
        if style == "riser":
            bars.append((tube(V((-0.12, clamp.y + (P(grip_f, 0).y - clamp.y) * 0.6, clamp.z + (grip_u - clamp.z) * 0.6)),
                              V((0.12, clamp.y + (P(grip_f, 0).y - clamp.y) * 0.6, clamp.z + (grip_u - clamp.z) * 0.6)), 0.01, seg=6), chrome))
        if c.get("bell"):
            bell_at = P(grip_f, grip_u, gw - 0.09) + V((0, 0, 0.03))
            bars.append((ball(0.025, 8, 4, scale=(1, 1, 0.7), at=bell_at), material("Bell", (0.95, 0.78, 0.25), rough=0.25, metal=0.8)))
    node("handlebar", "fork", at=clamp, pieces=bars)
    for s, lr in ((1, "l"), (-1, "r")):
        node(f"grip-{lr}", "handlebar", at=P(grip_f, grip_u, s * gw))

    # The crank: the chainring on the drive side, arms to each pedal (right ahead, left behind).
    cr = c["crank"]
    px = 0.12
    crank = [(tube(bb + V((-0.09, 0, 0)), bb + V((0.09, 0, 0)), 0.012, seg=6), dark)]
    crank.append((ring(ring_r - 0.006, 0.008, at=bb + V((cx, 0, 0)), seg=16, seg_minor=4, rot=ROT_X_AXLE), dark))
    for i in range(5):
        a = 2 * math.pi * i / 5
        crank.append((tube(bb + V((cx, 0, 0)), bb + V((cx, math.cos(a) * ring_r * 0.95, math.sin(a) * ring_r * 0.95)), 0.006, seg=4), dark))
    pedal_r = bb + V((-px, 0, 0)) + P(cr, 0) - P(0, 0)
    pedal_l = bb + V((px, 0, 0)) - (P(cr, 0) - P(0, 0))
    crank.append((tube(bb + V((-0.085, 0, 0)), pedal_r + V((0.035, 0, 0)), 0.01, seg=6), chrome))
    crank.append((tube(bb + V((0.085, 0, 0)), pedal_l - V((0.035, 0, 0)), 0.01, seg=6), chrome))
    node("crank", "frame", at=bb, pieces=crank)
    pedal_mat = dark if kind != "bmx" else material("Pedal Purple", (0.45, 0.2, 0.75), rough=0.5)
    for name, at, s in (("pedal-r", pedal_r, -1), ("pedal-l", pedal_l, 1)):
        node(name, "crank", at=at, pieces=[(box((0.085, 0.06, 0.018)), pedal_mat), (tube((-s * 0.035, 0, 0), (s * 0.045, 0, 0), 0.006, seg=4), chrome)], local=True)
    node("saddle", "frame", at=saddle)
    return g


def fender(hub, R, a0, a1, w):
    """A mudguard: a strip arched over the tyre from a0 to a1 degrees (0 straight ahead, 90 straight up)."""
    bm = bmesh.new()
    rr = R + 0.025
    rows = []
    n = 12
    for i in range(n + 1):
        a = math.radians(a0 + (a1 - a0) * i / n)
        d = P(math.cos(a), math.sin(a)) - P(0, 0)
        row = []
        # A box section, its sides turned down over the tyre a little.
        for x, k in ((-w / 2, -0.012), (w / 2, -0.012), (w / 2, 0.008), (-w / 2, 0.008)):
            row.append(bm.verts.new(hub + V((x, 0, 0)) + d * (rr + k)))
        rows.append(row)
    for a, b in zip(rows, rows[1:]):
        for i in range(4):
            j = (i + 1) % 4
            bm.faces.new((a[i], a[j], b[j], b[i]))
    bm.faces.new(rows[0])
    bm.faces.new(list(reversed(rows[-1])))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def basket(at, w, d, h):
    """An open wicker basket: walls and a floor, with a rim."""
    bm = bmesh.new()
    x0, x1 = at.x - w / 2, at.x + w / 2
    y0, y1 = at.y - d / 2, at.y + d / 2
    z0, z1 = at.z - h / 2, at.z + h / 2
    outer = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]
    t = 0.012
    inner = [(x0 + t, y0 + t), (x1 - t, y0 + t), (x1 - t, y1 - t), (x0 + t, y1 - t)]
    ob = [bm.verts.new((x, y, z0)) for x, y in outer]
    ot = [bm.verts.new((x, y, z1)) for x, y in outer]
    it = [bm.verts.new((x, y, z1)) for x, y in inner]
    ib = [bm.verts.new((x, y, z0 + t)) for x, y in inner]
    bm.faces.new(list(reversed(ob)))
    bm.faces.new(ib)
    for i in range(4):
        j = (i + 1) % 4
        bm.faces.new((ob[i], ob[j], ot[j], ot[i]))
        bm.faces.new((ot[i], ot[j], it[j], it[i]))
        bm.faces.new((it[i], it[j], ib[j], ib[i]))
    return bm


CONTRACT_BIKE = {"frame": None, "wheel-r": "frame", "fork": "frame", "wheel-f": "fork", "handlebar": "fork",
                 "grip-l": "handlebar", "grip-r": "handlebar", "crank": "frame", "pedal-l": "crank", "pedal-r": "crank",
                 "saddle": "frame"}


# --- The deck rack ----------------------------------------------------------------------------

def build_rack(W=1.6, H=1.8, D=0.25, n=6, name="deck-rack"):
    """A shop's wall rack: a pegboard back, uprights, six decks stood nose-up with their prints out,
    each on a pair of pegs, a shelf of wheel sets under them and a header board over them."""
    wood = material("Rack Wood", (0.62, 0.44, 0.26), rough=0.8)
    board = material("Pegboard", (0.86, 0.8, 0.68), rough=0.9)
    peg = material("Peg Metal", (0.7, 0.7, 0.72), rough=0.3, metal=0.7)
    head = material("Header Red", (0.85, 0.2, 0.15), rough=0.6)
    back_y = D / 2  # Blender +y is the back (glTF -z)
    pieces = [
        (box((W, 0.03, H), at=(0, back_y - 0.015, H / 2)), board),
        (box((0.06, D, H), at=(-W / 2 + 0.03, 0, H / 2)), wood),
        (box((0.06, D, H), at=(W / 2 - 0.03, 0, H / 2)), wood),
        (box((W, D, 0.04), at=(0, 0, 0.02)), wood),
        (box((W - 0.12, D * 0.9, 0.03), at=(0, 0.0, 0.38)), wood),
        (box((W, 0.05, 0.22), at=(0, back_y - 0.06, H - 0.11)), head),
        (box((W, D, 0.03), at=(0, 0, H - 0.015)), wood),
    ]
    # A stripe of white on the header, like a sign.
    pieces.append((box((W * 0.7, 0.01, 0.05), at=(0, back_y - 0.09, H - 0.11)), material("Header White", (0.97, 0.96, 0.92), rough=0.6)))
    colours = [(0.86, 0.22, 0.12), (0.12, 0.55, 0.72), (0.98, 0.78, 0.15), (0.3, 0.7, 0.3), (0.55, 0.3, 0.75), (0.95, 0.5, 0.65),
               (0.15, 0.2, 0.3), (0.98, 0.5, 0.1)]
    seconds = [(0.98, 0.95, 0.85), (0.98, 0.9, 0.3), (0.15, 0.15, 0.2), (0.98, 0.95, 0.85), (0.98, 0.78, 0.15), (0.2, 0.25, 0.6),
               (0.3, 0.85, 0.75), (0.98, 0.95, 0.85)]
    c = dict(BOARDS["classic"])
    grip = material("Griptape", (0.09, 0.09, 0.1), rough=0.95)
    maple = material("Maple", c["edge"], rough=0.6)
    spacing = (W - 0.16) / n
    for i in range(n):
        x = -W / 2 + 0.08 + spacing * (i + 0.5)
        bottom = material(f"Rack Deck {i + 1}", colours[i], rough=0.5)
        second = material(f"Rack Print {i + 1}", seconds[i], rough=0.5)
        lean = math.radians(4)
        # The deck stood up: nose to +z, its bottom facing out (-y), leaning back a little.
        rot = M.Rotation(-math.pi / 2 + lean, 4, "X")
        centre = V((x, back_y - 0.06 - 0.4 * math.sin(lean), 0.46 + 0.4))
        for bm, m in deck_shape(c, grip, bottom, second, maple):
            pieces.append((place(bm, rot=rot, at=centre), m))
        for dx in (-0.06, 0.06):
            pieces.append((tube((x + dx, back_y - 0.03, 0.44), (x + dx, back_y - 0.11, 0.46), 0.008, seg=5), peg))
    # Wheel sets in fours on the shelf.
    wheel_cols = [(0.95, 0.94, 0.9), (0.98, 0.45, 0.25), (0.55, 0.85, 0.3), (0.98, 0.85, 0.15), (0.3, 0.6, 0.95)]
    for i, col in enumerate(wheel_cols):
        x = (i - 2) * (W - 0.4) / 4
        mat = material(f"Shelf Wheels {i + 1}", col, rough=0.6)
        for k in range(4):
            pieces.append((lathe([(-0.016, 0.012), (-0.016, 0.024), (-0.012, 0.028), (0.012, 0.028), (0.016, 0.024), (0.016, 0.012)],
                                 seg=8, at=(x - 0.05 + 0.034 * k, -0.02, 0.395 + 0.028)), mat))
    return node(name, pieces=pieces)


# --- Export, checks and measurements ---------------------------------------------------------

def export(path):
    bpy.context.view_layer.update()
    bpy.ops.object.select_all(action="DESELECT")
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", export_apply=True, export_yup=True,
                              export_animations=False, export_lights=False, export_cameras=False, export_materials="EXPORT")
    print(f"wrote {path}")


def read_glb(path):
    data = open(path, "rb").read()
    n = struct.unpack("<I", data[12:16])[0]
    return json.loads(data[20:20 + n])


def glb_nodes(path):
    """Each node's name -> (parent's name, local matrix, world matrix, mesh bounds or None), glTF terms."""
    g = read_glb(path)
    nodes = g["nodes"]
    parent = {}
    for i, n in enumerate(nodes):
        for ch in n.get("children", []):
            parent[ch] = i

    def local(n):
        t = n.get("translation", [0, 0, 0])
        r = n.get("rotation", [0, 0, 0, 1])
        s = n.get("scale", [1, 1, 1])
        return M.Translation(V(t)) @ mathutils.Quaternion((r[3], r[0], r[1], r[2])).to_matrix().to_4x4() @ M.Diagonal(V((*s, 1)))

    def world(i):
        m = local(nodes[i])
        while i in parent:
            i = parent[i]
            m = local(nodes[i]) @ m
        return m

    out = {}
    for i, n in enumerate(nodes):
        bounds = None
        if "mesh" in n:
            lo, hi = [1e9] * 3, [-1e9] * 3
            for p in g["meshes"][n["mesh"]]["primitives"]:
                a = g["accessors"][p["attributes"]["POSITION"]]
                lo = [min(x, y) for x, y in zip(lo, a["min"])]
                hi = [max(x, y) for x, y in zip(hi, a["max"])]
            bounds = (lo, hi)
        out[n.get("name")] = (nodes[parent[i]].get("name") if i in parent else None, local(n), world(i), bounds)
    return out


FAILURES = []


def check(path, contract):
    """Every node the game looks for, under the right parent, unturned (but the fork)."""
    nodes = glb_nodes(path)
    for name, par in contract.items():
        if name not in nodes:
            FAILURES.append(f"{os.path.basename(path)}: no node '{name}'")
            continue
        got_parent, loc, _, _ = nodes[name]
        if par is not None and got_parent != par:
            FAILURES.append(f"{os.path.basename(path)}: '{name}' is under '{got_parent}', not '{par}'")
        q = loc.to_quaternion()
        if name == "fork":
            ang = math.degrees(q.angle)
            if abs(ang - math.degrees(FORK_TILT)) > 0.5 or abs(abs(q.axis.x) - 1) > 1e-3:
                FAILURES.append(f"{os.path.basename(path)}: fork turned {ang:.2f} about {tuple(q.axis)}")
        elif q.angle > 1e-4:
            FAILURES.append(f"{os.path.basename(path)}: '{name}' is turned {math.degrees(q.angle):.3f} degrees")
    return nodes


def r4(x):
    return round(x, 4)


def board_measure(nodes):
    deck_lo, deck_hi = nodes["deck"][3]
    wlo, whi = nodes["wheel-fl"][3]
    w = lambda n: nodes[n][2].to_translation()
    return {
        "length": r4(deck_hi[2] - deck_lo[2]),
        "width": r4(deck_hi[0] - deck_lo[0]),
        "deck_top_height": r4(w("foot-front").y),
        "deck_centre_height": r4(w("deck").y),
        "truck_spacing": r4(w("truck-f").z - w("truck-b").z),
        "wheel_radius": r4((whi[1] - wlo[1]) / 2),
        "foot_front_z": r4(w("foot-front").z),
        "foot_back_z": r4(w("foot-back").z),
    }


def bike_measure(nodes, g):
    w = lambda n: nodes[n][2].to_translation()
    wlo, whi = nodes["wheel-r"][3]
    fork_up = nodes["fork"][2].to_3x3() @ V((0, 1, 0))
    pr = nodes["pedal-r"][1].to_translation()
    s = w("saddle")
    bb = w("crank")
    cr = math.hypot(pr.y, pr.z)
    bottom = V((0, bb.y - cr, bb.z))
    return {
        "wheelbase": r4(w("wheel-f").z - w("wheel-r").z),
        "wheel_radius": r4((whi[1] - wlo[1]) / 2),
        "bb_height": r4(bb.y),
        "bb_z": r4(bb.z),
        "crank_radius": r4(cr),
        "saddle": [r4(s.x), r4(s.y), r4(s.z)],
        "grips": {"l": [r4(v) for v in w("grip-l")], "r": [r4(v) for v in w("grip-r")]},
        "grip_width": r4(w("grip-l").x - w("grip-r").x),
        "fork_origin": [r4(w("fork").y), r4(w("fork").z)],
        "head_angle_deg": r4(math.degrees(math.atan2(fork_up.y, -fork_up.z))),
        "pedal_x": r4(abs(w("pedal-l").x)),
        "pedal_l": [r4(v) for v in w("pedal-l")],
        "pedal_r": [r4(v) for v in w("pedal-r")],
        "saddle_to_pedal_bottom": r4((V((0, s.y, s.z)) - bottom).length),
        "handlebar_origin": [r4(v) for v in w("handlebar")],
        "rider_shoulder": [0.0, r4(g["shoulder"][1]), r4(g["shoulder"][0])],
    }


# --- Previews ---------------------------------------------------------------------------------

def scene_bounds():
    lo, hi = V((1e9,) * 3), V((-1e9,) * 3)
    dg = bpy.context.evaluated_depsgraph_get()
    for ob in bpy.context.scene.objects:
        if ob.type != "MESH" or ob.name == "preview-ground" or ob.hide_render:
            continue
        ev = ob.evaluated_get(dg)
        me = ev.to_mesh()
        for v in me.vertices:
            p = ob.matrix_world @ v.co
            lo = V((min(lo.x, p.x), min(lo.y, p.y), min(lo.z, p.z)))
            hi = V((max(hi.x, p.x), max(hi.y, p.y), max(hi.z, p.z)))
        ev.to_mesh_clear()
    return lo, hi


def preview(path, yaw=-35, pitch=22, lens=50, pad=1.15, ground=True):
    """A render to look at the model by (not shipped): a 3/4 view from the front-right, framed to fit."""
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
    extra = [cam, sun_ob]
    if ground:
        gm = bpy.data.meshes.new("preview-ground")
        s = radius * 20
        gm.from_pydata([(-s, -s, 0), (s, -s, 0), (s, s, 0), (-s, s, 0)], [], [(0, 1, 2, 3)])
        gm.materials.append(material("preview-ground", (0.62, 0.66, 0.6), rough=1.0))
        gob = bpy.data.objects.new("preview-ground", gm)
        scene.collection.objects.link(gob)
        extra.append(gob)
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
    for ob in extra:
        bpy.data.objects.remove(ob)
    print(f"preview {path}")


def rider_preview(path, g):
    """The people's character sat on the bike (IK to the saddle, pedals and grips), to check the fit."""
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.gltf(filepath=ARMATURE_FROM)
    new = [o for o in bpy.context.scene.objects if o not in before]
    arm = next(o for o in new if o.type == "ARMATURE")
    for o in new:
        if o.type == "MESH" and o.parent != arm and o.name.startswith("Icosphere"):
            o.hide_render = True
        o.name = "preview-" + o.name
    # Face -y (the bike's front) instead of -x, hip joints over the saddle.
    hip = arm.data.bones["UpperLeg.L"].head_local
    arm.rotation_euler = (0, 0, math.pi / 2)
    bpy.context.view_layer.update()
    hip_world = arm.matrix_world @ V((0, 0, hip.z))
    s = NODES["saddle"][1].to_translation()
    arm.location = V((0, s.y, s.z + 0.07 - hip_world.z))
    bpy.context.view_layer.update()
    targets = []

    def target(name, at):
        e = bpy.data.objects.new("preview-" + name, None)
        bpy.context.scene.collection.objects.link(e)
        e.location = at
        targets.append(e)
        return e

    pb = arm.pose.bones
    lean = math.radians(BIKES_CURRENT["lean"])
    torso = pb["Torso"]
    mw = arm.matrix_world
    pivot = torso.head
    rot_world = M.Rotation(-lean, 4, "X")  # forward is -y: tip the top toward -y
    rot_arm = (mw.to_3x3().inverted() @ rot_world.to_3x3() @ mw.to_3x3()).to_4x4()
    torso.matrix = M.Translation(pivot) @ rot_arm @ M.Translation(-pivot) @ torso.matrix
    bpy.context.view_layer.update()
    for side, sign in (("L", 1), ("R", -1)):
        pedal = NODES["pedal-l" if side == "L" else "pedal-r"][1].to_translation()
        grip = NODES["grip-l" if side == "L" else "grip-r"][1].to_translation()
        knee_pole = target(f"knee-{side}", pedal + V((0, -1.0, 0.6)))
        elbow_pole = target(f"elbow-{side}", grip + V((sign * 0.3, 0.6, -0.4)))
        c = pb[f"Leg.{side}"].constraints.new("IK")
        c.target = target(f"foot-{side}", pedal + V((0, 0, 0.06)))
        c.chain_count = 2
        c.pole_target = knee_pole
        c.pole_angle = math.radians(-90)
        c = pb[f"ForeArm.{side}"].constraints.new("IK")
        c.target = target(f"hand-{side}", grip)
        c.chain_count = 2
        c.pole_target = elbow_pole
        c.pole_angle = math.radians(-90)
    bpy.context.view_layer.update()
    preview(path, yaw=-60, pitch=12)
    for o in list(bpy.context.scene.objects):
        if o.name.startswith("preview-"):
            bpy.data.objects.remove(o)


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
        # Images are bottom-up in Blender: the first row of the sheet goes at the top.
        sheet[(rows - 1 - r) * h:(rows - r) * h, c * w:(c + 1) * w] = a
    img = bpy.data.images.new("sheet", cols * w, rows * h, alpha=True)
    img.pixels.foreach_set(sheet.ravel())
    img.filepath_raw = out
    img.file_format = "PNG"
    img.save()
    print(f"contact sheet {out}: {', '.join(os.path.splitext(os.path.basename(p))[0] for p in paths)}")


# --- The skate shop's furniture (the furniture kit's scale, as storefronts/displays.py) -------------------

FURNITURE = os.path.join(MODELS, "furniture")


def flatten(name, size, along):
    """Every mesh in the scene as one, scaled so it's `size` long along `along` (0 x, 1 y), its middle on
    the floor: the furniture kit's way (one mesh, no nodes), as storefronts/displays.py's finish()."""
    bpy.context.view_layer.update()
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    whole = bmesh.new()
    mats = []
    for ob in meshes:
        me = ob.data.copy()
        me.transform(ob.matrix_world)
        remap = []
        for m in me.materials:
            if m not in mats:
                mats.append(m)
            remap.append(mats.index(m))
        for p in me.polygons:
            p.material_index = remap[p.material_index] if remap else 0
        whole.from_mesh(me)
        bpy.data.meshes.remove(me)
    for ob in list(bpy.context.scene.objects):
        bpy.data.objects.remove(ob)
    lo = V([min(v.co[k] for v in whole.verts) for k in range(3)])
    hi = V([max(v.co[k] for v in whole.verts) for k in range(3)])
    k = size / (hi[along] - lo[along])
    bmesh.ops.translate(whole, verts=whole.verts, vec=-V(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z)))
    bmesh.ops.scale(whole, verts=whole.verts, vec=(k, k, k))
    me = bpy.data.meshes.new(name)
    whole.to_mesh(me)
    whole.free()
    for p in me.polygons:
        p.use_smooth = False
    for m in mats:
        me.materials.append(m)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    d = (hi - lo) * k
    print(f"{name}: {d.x:.3f} wide (x), {d.z:.3f} tall (y), {d.y:.3f} deep (z)")
    return {"wide_x": r4(d.x), "tall_y": r4(d.z), "deep_z": r4(d.y)}


def display_deck_rack():
    """Seven decks on a wall rack, prints out, a shelf of wheels under them: deck-rack's shape, made
    1.9 x 1.8 x 0.4 and brought down to 0.9 wide (the kit's scale is about half the people's metres)."""
    build_rack(W=1.9, H=1.8, D=0.4, n=7, name="displayDeckRack")
    return flatten("displayDeckRack", 0.9, 0)


def display_bike(people):
    """The road bike (the narrowest bars) on a low plinth with a stand holding its rear wheel, nose to
    -y here (+z once exported, along its length), brought down to 0.75 long."""
    build_bike("road", people)
    lift = 0.07
    for name in ("frame",):
        NODES[name][0].location.z += lift
    bpy.context.view_layer.update()
    g = bike_geometry(BIKES["road"], people)
    wb = g["wheelbase"]
    R = BIKES["road"]["R"]
    plinth = material("Plinth", (0.95, 0.93, 0.88), rough=0.7)
    edge = material("Plinth Edge", (0.86, 0.22, 0.12), rough=0.6)
    stand = material("Stand", (0.15, 0.15, 0.17), rough=0.4, metal=0.5)
    rear = P(g["rear"][0], R + lift)
    pieces = [(box((0.42, wb + 2 * R + 0.1, lift - 0.012), at=(0, 0, (lift - 0.012) / 2)), plinth),
              (box((0.44, wb + 2 * R + 0.12, 0.012), at=(0, 0, lift - 0.006)), edge)]
    for s in (-1, 1):
        pieces.append((tube(V((s * 0.09, rear.y + 0.12, lift)), rear + V((s * 0.08, 0, 0)), 0.012, seg=6), stand))
        pieces.append((tube(V((s * 0.09, rear.y - 0.12, lift)), rear + V((s * 0.08, 0, 0)), 0.012, seg=6), stand))
    node("display-stand", pieces=pieces)
    return flatten("displayBike", 0.75, 1)


def export_furniture(name):
    path = os.path.join(FURNITURE, f"{name}.glb")
    export(path)
    return path


BIKES_CURRENT = {}


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    previews = argv[0] if argv else None
    if previews:
        os.makedirs(previews, exist_ok=True)
    os.makedirs(OUT, exist_ok=True)

    people = measure_people()
    print("people: " + json.dumps(people))
    report = {"people": people, "boards": {}, "bikes": {}}
    shots = []

    for kind in BOARDS:
        clear()
        build_board(kind)
        path = os.path.join(OUT, f"skateboard-{kind}.glb")
        export(path)
        nodes = check(path, CONTRACT_BOARD)
        if not FAILURES:
            report["boards"][f"skateboard-{kind}"] = board_measure(nodes)
        if previews:
            shots.append(os.path.join(previews, f"skateboard-{kind}.png"))
            preview(shots[-1], yaw=-40, pitch=28)

    for kind in BIKES:
        clear()
        BIKES_CURRENT.clear()
        BIKES_CURRENT.update(BIKES[kind])
        g = build_bike(kind, people)
        path = os.path.join(OUT, f"bike-{kind}.glb")
        export(path)
        nodes = check(path, CONTRACT_BIKE)
        if not FAILURES:
            report["bikes"][f"bike-{kind}"] = bike_measure(nodes, g)
        if previews:
            shots.append(os.path.join(previews, f"bike-{kind}.png"))
            preview(shots[-1], yaw=-55, pitch=15)
            shots.append(os.path.join(previews, f"bike-{kind}-rider.png"))
            rider_preview(shots[-1], g)

    clear()
    build_rack()
    path = os.path.join(OUT, "deck-rack.glb")
    export(path)
    check(path, {"deck-rack": None})
    if previews:
        shots.append(os.path.join(previews, "deck-rack.png"))
        preview(shots[-1], yaw=-30, pitch=12)
        contact_sheet(shots, os.path.join(previews, "rides-contact.png"), cols=4)

    # The shop's furniture, at the furniture kit's scale.
    report["furniture"] = {}
    clear()
    report["furniture"]["displayDeckRack"] = display_deck_rack()
    export_furniture("displayDeckRack")
    if previews:
        preview(os.path.join(previews, "displayDeckRack.png"), yaw=-30, pitch=12)
    clear()
    report["furniture"]["displayBike"] = display_bike(people)
    export_furniture("displayBike")
    if previews:
        preview(os.path.join(previews, "displayBike.png"), yaw=-55, pitch=15)

    print("RIDES-MEASUREMENTS-BEGIN")
    print(json.dumps(report, indent=2))
    print("RIDES-MEASUREMENTS-END")
    if FAILURES:
        print("CONTRACT FAILURES:\n  " + "\n  ".join(FAILURES))
        sys.stdout.flush()
        sys.exit(1)


try:
    main()
except Exception:
    import traceback
    traceback.print_exc()
    sys.stdout.flush()
    sys.exit(1)

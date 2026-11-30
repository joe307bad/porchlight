# What a shop shows in its window and keeps inside, one set for each kind of display (Explore/Storefronts.cs's
# Display), as furniture models (Models/furniture/display*.glb) the room plans stand in shops (Interiors.FurnishRoom):
#
#   blender --background --python unity/Tools~/storefronts/displays.py
#
# Made the size of the furniture kit's (a counter 0.42 tall, a bookcase 0.88): each model one mesh, its middle on
# the floor, facing -y here (+z once exported, as the kit's).
#
#   Clothes      displayMannequin (a dress on a stand), displayClothesRack (a rail of shirts and coats)
#   Food         displayBreadShelf (tiers of loaves and baguettes), displayCakeTable (a cake under a dome),
#                displayProduceCrates (crates of apples, oranges and greens, stepped)
#   Electronics  displayTvWall (three screens on a stand), displayGadgetTable (phones, a laptop, headphones)
#   Art          displayEasel (a painting on an easel), displayPlinth (a sculpture on a plinth)
#   Books        displayBookTable (stacks and a few stood up)
#   Restaurant   displayCafeTable (a round table laid for two, its chairs), displayMenuBoard (an A-frame chalkboard)
#   General      displayGoodsShelf (jars, tins, boxes and bottles)
#
# Pure geometry and flat colours: no textures. Prints each model's size.

import math
import os
import random
import sys

import bpy
import bmesh

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.normpath(os.path.join(HERE, "..", "..", "Assets", "Porchlight", "Models", "furniture"))

mats = {}


def mat(rgb):
    key = "%02x%02x%02x" % tuple(int(c * 255) for c in rgb)
    if key not in mats:
        m = bpy.data.materials.new("c" + key)
        m.use_nodes = True
        b = m.node_tree.nodes["Principled BSDF"]
        b.inputs["Base Color"].default_value = (*[c ** 2.2 for c in rgb], 1)
        b.inputs["Roughness"].default_value = 0.8
        mats[key] = m
    return mats[key]


def hexc(h):
    return ((h >> 16 & 255) / 255, (h >> 8 & 255) / 255, (h & 255) / 255)


WOOD, DARK_WOOD, CHROME, BLACK, WHITE, CREAM = hexc(0xb07a4a), hexc(0x6b4428), hexc(0xc9ccd1), hexc(0x24262b), hexc(0xf4f1ea), hexc(0xefe2c4)
BRIGHT = [hexc(h) for h in (0xd9534f, 0x3f7fbf, 0x6aa84f, 0xe8a33d, 0x8e5bb5, 0x2bb3a6, 0xf2d24b, 0xe07aa5, 0x445566)]

parts = []


def add(obj, rgb):
    obj.data.materials.append(mat(rgb))
    parts.append(obj)
    return obj


def box(w, d, h, x, y, z, rgb, rz=0, rx=0):
    """A box w×d×h, its bottom's middle at (x, y, z)."""
    bpy.ops.mesh.primitive_cube_add(size=1, location=(x, y, z + h / 2), rotation=(rx, 0, rz))
    o = bpy.context.object
    o.scale = (w, d, h)
    return add(o, rgb)


def cyl(r, h, x, y, z, rgb, n=12, r2=None, rx=0, ry=0):
    """A cylinder (or a cone, to r2) h tall, its bottom's middle at (x, y, z)."""
    if r2 is None:
        bpy.ops.mesh.primitive_cylinder_add(vertices=n, radius=r, depth=h, location=(x, y, z + h / 2), rotation=(rx, ry, 0))
    else:
        bpy.ops.mesh.primitive_cone_add(vertices=n, radius1=r, radius2=r2, depth=h, location=(x, y, z + h / 2), rotation=(rx, ry, 0))
    return add(bpy.context.object, rgb)


def ball(rx, ry, rz, x, y, z, rgb, seg=10):
    """An ellipsoid, its middle at (x, y, z)."""
    bpy.ops.mesh.primitive_uv_sphere_add(segments=seg, ring_count=max(4, seg // 2), radius=1, location=(x, y, z))
    o = bpy.context.object
    o.scale = (rx, ry, rz)
    return add(o, rgb)


def finish(name):
    """Join what's been made into one mesh, its middle on the floor, and export it."""
    global parts
    bpy.ops.object.select_all(action="DESELECT")
    for p in parts:
        p.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    o = bpy.context.object
    o.name = name
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    xs = [v.co.x for v in o.data.vertices]
    ys = [v.co.y for v in o.data.vertices]
    zs = [v.co.z for v in o.data.vertices]
    shift = ((min(xs) + max(xs)) / 2 + o.location.x, (min(ys) + max(ys)) / 2 + o.location.y, min(zs) + o.location.z)
    for v in o.data.vertices:
        v.co.x += o.location.x - shift[0]
        v.co.y += o.location.y - shift[1]
        v.co.z += o.location.z - shift[2]
    o.location = (0, 0, 0)
    bpy.ops.object.shade_flat()
    path = os.path.join(OUT, name + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_apply=True, export_yup=True)
    print(f"{name:22} {max(xs) - min(xs):.3f} wide, {max(ys) - min(ys):.3f} deep, {max(zs) - min(zs):.3f} tall")
    bpy.ops.object.delete()
    parts = []


# --- Clothes -----------------------------------------------------------------------------------------------

def mannequin(seed):
    r = random.Random(seed)
    cyl(0.07, 0.015, 0, 0, 0, BLACK, n=16)
    cyl(0.008, 0.33, 0, 0, 0.015, CHROME, n=8)
    dress = r.choice(BRIGHT)
    cyl(0.085, 0.26, 0, 0, 0.2, dress, n=14, r2=0.045)  # skirt
    cyl(0.045, 0.16, 0, 0, 0.46, dress, n=12, r2=0.055)  # bodice
    ball(0.06, 0.04, 0.03, 0, 0, 0.62, CREAM)  # shoulders
    cyl(0.015, 0.05, 0, 0, 0.64, CREAM, n=8)  # neck
    ball(0.035, 0.035, 0.042, 0, 0, 0.72, CREAM)  # head
    for s in (-1, 1):
        cyl(0.012, 0.2, s * 0.068, 0, 0.42, CREAM, n=6)  # arms
    finish("displayMannequin")


def clothes_rack(seed):
    r = random.Random(seed)
    for s in (-1, 1):
        box(0.02, 0.18, 0.012, s * 0.24, 0, 0, CHROME)
        cyl(0.007, 0.6, s * 0.24, 0, 0.01, CHROME, n=8)
    box(0.5, 0.012, 0.012, 0, 0, 0.6, CHROME)  # the rail
    x = -0.2
    while x < 0.21:
        c = r.choice(BRIGHT)
        long = r.random() < 0.35
        h = 0.36 if long else 0.24
        box(0.012, 0.15, h, x, 0, 0.58 - h, c, rz=0)  # a shirt or coat seen end on, hung across the rail
        box(0.014, 0.16, 0.03, x, 0, 0.55, c)  # its shoulders
        cyl(0.003, 0.03, x, 0, 0.58, CHROME, n=4)  # the hanger's hook
        x += 0.055 + r.random() * 0.01
    finish("displayClothesRack")


# --- Food --------------------------------------------------------------------------------------------------

def bread_shelf(seed):
    r = random.Random(seed)
    # Three tiers stepping back, on a wooden frame.
    for i in range(3):
        z = 0.08 + i * 0.15
        y = 0.06 - i * 0.05
        box(0.46, 0.1, 0.015, 0, y, z, WOOD)
        x = -0.2
        while x < 0.2:
            if r.random() < 0.4:
                ball(0.025, 0.06, 0.012, x, y, z + 0.025, hexc(0xd9a35b))  # a baguette, lying
                x += 0.06
            else:
                ball(0.035, 0.028, 0.025, x + 0.01, y, z + 0.035, r.choice([hexc(0xc98a42), hexc(0xa8692e), hexc(0xe2b56b)]))
                x += 0.08
    for s in (-1, 1):
        box(0.02, 0.2, 0.5, s * 0.24, 0.01, 0, DARK_WOOD)
    finish("displayBreadShelf")


def cake_table(seed):
    cyl(0.11, 0.02, 0, 0, 0, DARK_WOOD, n=16)
    cyl(0.02, 0.3, 0, 0, 0.02, DARK_WOOD, n=8)
    cyl(0.12, 0.02, 0, 0, 0.32, WHITE, n=20)
    cyl(0.03, 0.03, 0, 0, 0.34, CHROME, n=10)
    cyl(0.08, 0.008, 0, 0, 0.37, CHROME, n=16)
    cyl(0.065, 0.04, 0, 0, 0.378, hexc(0xf6d7e0), n=16)  # the cake
    cyl(0.045, 0.03, 0, 0, 0.418, hexc(0xf6d7e0), n=16)
    for k in range(6):
        a = k * math.pi / 3
        ball(0.008, 0.008, 0.008, math.cos(a) * 0.04, math.sin(a) * 0.04, 0.452, hexc(0xc0392b), seg=6)  # cherries
    finish("displayCakeTable")


def produce_crates(seed):
    r = random.Random(seed)
    fruit = [hexc(0xc0392b), hexc(0xe67e22), hexc(0x7fb241), hexc(0xf1c40f), hexc(0x8e3b6f)]
    for i in range(2):
        for j in range(3):
            x = -0.15 + j * 0.15
            y = -0.06 + i * 0.12
            z = i * 0.12
            box(0.14, 0.11, 0.07, x, y, z, WOOD)
            c = fruit[(i * 3 + j + seed) % len(fruit)]
            for a in range(3):
                for b in range(2):
                    ball(0.02, 0.02, 0.02, x - 0.04 + a * 0.04 + r.uniform(-0.004, 0.004), y - 0.022 + b * 0.044, z + 0.075, c, seg=8)
        if i == 1:
            box(0.45, 0.11, 0.12, 0, 0.06, 0, DARK_WOOD)  # what the back row stands on
    finish("displayProduceCrates")


# --- Electronics -------------------------------------------------------------------------------------------

def tv_wall(seed):
    box(0.5, 0.12, 0.18, 0, 0, 0, BLACK)  # the cabinet
    box(0.04, 0.03, 0.12, 0, 0.02, 0.18, CHROME)
    screens = [hexc(0x3d7cc9), hexc(0x55b98a), hexc(0xe0864b)]
    for k, x in enumerate((-0.165, 0, 0.165)):
        z = 0.3 if k != 1 else 0.33
        box(0.15, 0.015, 0.1, x, 0.01, z, BLACK)
        box(0.138, 0.004, 0.088, x, 0.0005, z + 0.006, screens[k])  # the picture on, in front
    box(0.16, 0.015, 0.012, 0, 0.01, 0.3, CHROME)
    finish("displayTvWall")


def gadget_table(seed):
    r = random.Random(seed)
    box(0.42, 0.24, 0.02, 0, 0, 0.32, WHITE)
    for s in (-1, 1):
        box(0.02, 0.22, 0.32, s * 0.19, 0, 0, WHITE)
    # A laptop, open.
    box(0.11, 0.08, 0.006, -0.12, 0.01, 0.34, CHROME)
    box(0.11, 0.006, 0.075, -0.12, 0.05, 0.34, CHROME, rx=-0.25)
    box(0.1, 0.002, 0.065, -0.12, 0.046, 0.345, hexc(0x3d7cc9), rx=-0.25)
    # Phones on little stands.
    for k in range(3):
        x = 0.02 + k * 0.055
        box(0.03, 0.03, 0.008, x, 0, 0.34, BLACK)
        box(0.028, 0.006, 0.055, x, 0.004, 0.348, BLACK, rx=-0.3)
        box(0.024, 0.002, 0.048, x, 0.0, 0.352, r.choice(BRIGHT), rx=-0.3)
    # Headphones on a stand.
    cyl(0.004, 0.06, 0.17, 0.06, 0.34, CHROME, n=6)
    bpy.ops.mesh.primitive_torus_add(major_radius=0.03, minor_radius=0.005, location=(0.17, 0.06, 0.4), rotation=(math.pi / 2, 0, 0))
    add(bpy.context.object, BLACK)
    finish("displayGadgetTable")


# --- Art ---------------------------------------------------------------------------------------------------

def easel(seed):
    r = random.Random(seed)
    for s in (-1, 1):
        box(0.015, 0.015, 0.62, s * 0.08, 0, 0, WOOD, rz=0, rx=0).rotation_euler = (0.12, -s * 0.12, 0)
    box(0.015, 0.015, 0.55, 0, 0.1, 0, WOOD).rotation_euler = (-0.3, 0, 0)
    box(0.22, 0.03, 0.015, 0, -0.03, 0.2, WOOD)  # the ledge
    box(0.22, 0.012, 0.17, 0, -0.035, 0.215, WHITE)  # the canvas
    # A painting: a sky, a field, a sun.
    box(0.2, 0.004, 0.08, 0, -0.043, 0.3, r.choice([hexc(0x8fc1e3), hexc(0xf0a868), hexc(0x6c8ebf)]))
    box(0.2, 0.004, 0.07, 0, -0.043, 0.225, r.choice([hexc(0x6aa84f), hexc(0x3e7a5e), hexc(0xd7b45a)]))
    cyl(0.02, 0.004, 0.05, -0.046, 0.33, hexc(0xf6d04d), n=12, rx=math.pi / 2)
    finish("displayEasel")


def plinth(seed):
    box(0.14, 0.14, 0.34, 0, 0, 0, WHITE)
    box(0.15, 0.15, 0.015, 0, 0, 0.34, hexc(0xdddddd))
    # A sculpture: stacked stones, a ring through them.
    ball(0.045, 0.035, 0.025, 0, 0, 0.38, hexc(0x8a8f99))
    ball(0.032, 0.028, 0.022, 0.006, 0, 0.42, hexc(0xa7a097))
    ball(0.022, 0.02, 0.018, -0.004, 0, 0.455, hexc(0x5d6168))
    bpy.ops.mesh.primitive_torus_add(major_radius=0.04, minor_radius=0.006, location=(0, 0, 0.43), rotation=(math.pi / 2, 0, 0.6))
    add(bpy.context.object, hexc(0xc69c3b))
    finish("displayPlinth")


# --- Books -------------------------------------------------------------------------------------------------

def book_table(seed):
    r = random.Random(seed)
    box(0.42, 0.26, 0.02, 0, 0, 0.3, DARK_WOOD)
    for sx in (-1, 1):
        for sy in (-1, 1):
            box(0.02, 0.02, 0.3, sx * 0.19, sy * 0.11, 0, DARK_WOOD)
    for k in range(5):
        x = -0.16 + k * 0.08
        z = 0.32
        for b in range(r.randint(2, 5)):
            h = r.uniform(0.012, 0.02)
            box(r.uniform(0.05, 0.065), r.uniform(0.07, 0.09), h, x, r.uniform(-0.05, -0.03), z, r.choice(BRIGHT), rz=r.uniform(-0.15, 0.15))
            z += h
    # A few stood up at the back, facing out.
    for k in range(4):
        box(0.055, 0.01, 0.08, -0.12 + k * 0.08, 0.08, 0.32, r.choice(BRIGHT), rx=-0.2)
    finish("displayBookTable")


# --- Restaurant --------------------------------------------------------------------------------------------

def cafe_table(seed):
    cyl(0.06, 0.012, 0, 0, 0, BLACK, n=14)
    cyl(0.01, 0.28, 0, 0, 0.012, BLACK, n=8)
    cyl(0.11, 0.015, 0, 0, 0.29, WHITE, n=20)
    for s in (-1, 1):
        cyl(0.035, 0.004, s * 0.05, 0, 0.305, WHITE, n=12)  # plates
        cyl(0.01, 0.02, s * 0.02, s * 0.05, 0.305, hexc(0xd9d4c7), n=8)  # cups
        # A bistro chair either side.
        x = s * 0.2
        cyl(0.05, 0.012, x, 0, 0.17, hexc(0x2f5d50), n=12)
        for a in range(4):
            ang = a * math.pi / 2 + math.pi / 4
            cyl(0.005, 0.17, x + math.cos(ang) * 0.035, math.sin(ang) * 0.035, 0, hexc(0x2f5d50), n=5)
        box(0.012, 0.09, 0.14, x + s * 0.045, 0, 0.18, hexc(0x2f5d50))
    cyl(0.008, 0.04, 0, 0.03, 0.305, hexc(0x8ec07c), n=6)  # a flower in a vase
    ball(0.012, 0.012, 0.012, 0, 0.03, 0.35, hexc(0xe07aa5), seg=6)
    finish("displayCafeTable")


def menu_board(seed):
    for s in (-1, 1):
        box(0.15, 0.012, 0.3, 0, s * 0.045, 0, DARK_WOOD).rotation_euler = (s * 0.3, 0, 0)
        box(0.12, 0.004, 0.22, 0, s * 0.052, 0.04, hexc(0x2b2f2a)).rotation_euler = (s * 0.3, 0, 0)
        for k in range(4):
            box(0.07 if k % 2 else 0.09, 0.002, 0.008, 0, s * 0.056, 0.2 - k * 0.04, WHITE).rotation_euler = (s * 0.3, 0, 0)
    finish("displayMenuBoard")


# --- General -----------------------------------------------------------------------------------------------

def goods_shelf(seed):
    r = random.Random(seed)
    box(0.46, 0.02, 0.56, 0, 0.08, 0, hexc(0xe9e4da))  # the back
    for s in (-1, 1):
        box(0.02, 0.18, 0.56, s * 0.23, 0, 0, hexc(0xe9e4da))
    for i in range(4):
        z = 0.03 + i * 0.13
        box(0.44, 0.17, 0.012, 0, 0, z, hexc(0xe9e4da))
        x = -0.2
        while x < 0.19:
            k = r.random()
            c = r.choice(BRIGHT)
            if k < 0.3:
                cyl(0.018, 0.05, x, -0.02, z + 0.012, c, n=10)  # a tin
                x += 0.042
            elif k < 0.55:
                cyl(0.016, 0.07, x, -0.02, z + 0.012, hexc(0x9ac4a8), n=10)  # a jar
                cyl(0.017, 0.012, x, -0.02, z + 0.082, c, n=10)  # its lid
                x += 0.04
            elif k < 0.8:
                box(0.05, 0.035, 0.08, x + 0.01, -0.02, z + 0.012, c)  # a box
                x += 0.062
            else:
                cyl(0.012, 0.07, x, -0.02, z + 0.012, c, n=8)  # a bottle
                cyl(0.005, 0.025, x, -0.02, z + 0.082, c, n=6)
                x += 0.032
    finish("displayGoodsShelf")


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    os.makedirs(OUT, exist_ok=True)
    mannequin(3)
    clothes_rack(5)
    bread_shelf(7)
    cake_table(1)
    produce_crates(2)
    tv_wall(1)
    gadget_table(4)
    easel(6)
    plinth(1)
    book_table(8)
    cafe_table(1)
    menu_board(1)
    goods_shelf(9)


main()

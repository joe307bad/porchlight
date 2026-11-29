# The house style for every model we make ourselves (signals.py, furniture.py,
# park/park.py): chunky, bevelled, few-sided and flat-coloured, in the colours
# of the Kenney city kits the town's buildings, cars and trees come from, so
# what we make sits among them as if it came in the same box.
#
# The palette is the kits' own: each colour below is one of the swatches in
# their colour maps (Models/suburban|commercial|industrial/Textures/colormap.png),
# as sRGB hex. Blender wants linear colour, and glTF carries it linear, so
# `paint` converts; the library makes each a matte URP Lit material.
#
# The look, as Kenney draws it:
#   - thick: posts, rails and frames two or three times as stout as the real
#     thing (a lamp post is 0.3 m across, not 0.15), so they read from the
#     orbit camera and match the kits' chunky trim;
#   - chamfered: every box has its edges cut once (`chunk`), every cylinder its
#     rims (`drum`), never smoothed;
#   - few sides: 6 or 8 round a post, 12 round anything big;
#   - two or three colours a model, a slate trim (the kits' window frames and
#     gutters) against a bright body;
#   - no fiddly bits: no bolts, hinges or chains thinner than a finger.

import math

import bmesh
import mathutils

from shapes import V, material, place, tube

# The kits' swatches (sRGB).
SLATE_DEEP = 0x4f5260
SLATE_DARK = 0x515566
SLATE = 0x666b80
SLATE_MID = 0x868ba1
SLATE_LIGHT = 0x8e95b3
SLATE_PALE = 0xa0a8c9
CHARCOAL = 0x38383d
GREEN = 0x61cb8b
GREEN_DARK = 0x48a873
TEAL = 0x61c8af
ORANGE = 0xff7e44
PEACH = 0xf1976c
SAND = 0xfaae8a
TAN = 0xf2bf99
CREAM = 0xfde4c7
BRICK = 0xb06041
RED = 0xcf534f
RED_BRIGHT = 0xde433e
TERRACOTTA = 0xd4745d
BLUE = 0x6794d9
ICE = 0xd0e8ff
YELLOW = 0xffc044
GOLD = 0xfaba2d
PURPLE = 0xa878e8
LILAC = 0xc7b6ff
PINK = 0xf378f0
ROSE = 0xff8aae
WHITE = 0xffffff
# The nature kit's wood and stone (its own materials' colours, already linear in its files: here as sRGB).
WOOD = 0xffc5a8
WOOD_DARK = 0xe4b09a
STONE = 0xdcf1f4
STONE_DARK = 0xcbdde0
WATER = 0x6fb8ea


def linear(hex_):
    """An sRGB hex colour as Blender's linear RGB."""
    def ch(c):
        c /= 255
        return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4
    return (ch((hex_ >> 16) & 255), ch((hex_ >> 8) & 255), ch(hex_ & 255))


def paint(name, hex_, rough=0.9):
    """A palette colour as a material (matte, as the kits are)."""
    return material(name, linear(hex_), rough=rough)


def chunk(size, at=(0, 0, 0), rot=None, cut=None):
    """A box `size` big, its middle at `at`, its edges chamfered once (by default a fifth of its thinnest side)."""
    sx, sy, sz = size
    c = min(sx, sy, sz) * 0.2 if cut is None else cut
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    place(bm, size)
    if c > 0:
        bmesh.ops.bevel(bm, geom=list(bm.edges), offset=min(c, min(sx, sy, sz) * 0.45), segments=1, affect="EDGES")
    return place(bm, (1, 1, 1), rot, at)


def drum(z0, z1, r, at=(0, 0), seg=8, cut=None, r_top=None):
    """An upright cylinder (or a cone frustum to `r_top`) from z0 to z1, its rims chamfered."""
    r2 = r if r_top is None else r_top
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=seg, radius1=r, radius2=r2, depth=z1 - z0)
    c = min(r, r2, (z1 - z0)) * 0.25 if cut is None else cut
    if c > 0.0005:
        rims = [e for e in bm.edges if all(abs(abs(v.co.z) - (z1 - z0) / 2) < 1e-6 for v in e.verts)
                and abs(e.verts[0].co.z - e.verts[1].co.z) < 1e-6]
        bmesh.ops.bevel(bm, geom=rims, offset=c, segments=1, affect="EDGES")
    return place(bm, (1, 1, 1), None, (at[0], at[1], (z0 + z1) / 2))


def rod(a, b, r, seg=6):
    """A straight bar from a to b (no chamfer: it's thin enough that you'd never see one)."""
    return tube(a, b, r, seg=seg)


def spire(z0, z1, r, at=(0, 0), seg=4, turn=math.pi / 4):
    """A pointed roof: a pyramid (seg 4) or cone from radius r at z0 to a point at z1."""
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=seg, radius1=r, radius2=0.0, depth=z1 - z0)
    if turn:
        bmesh.ops.rotate(bm, verts=bm.verts, cent=(0, 0, 0), matrix=mathutils.Matrix.Rotation(turn, 3, "Z"))
    return place(bm, (1, 1, 1), None, (at[0], at[1], (z0 + z1) / 2))


def wedge(x0, x1, y0, y1, z0, z1, ridge_along="x"):
    """A gable roof's solid: a triangular prism over the rectangle, its ridge along x (or y) at z1."""
    bm = bmesh.new()
    if ridge_along == "x":
        ym = (y0 + y1) / 2
        pts = [(x, y, z) for x in (x0, x1) for (y, z) in ((y0, z0), (y1, z0), (ym, z1))]
    else:
        xm = (x0 + x1) / 2
        pts = [(x, y, z) for y in (y0, y1) for (x, z) in ((x0, z0), (x1, z0), (xm, z1))]
    vs = [bm.verts.new(p) for p in pts]
    a, b = vs[:3], vs[3:]
    bm.faces.new(a)
    bm.faces.new(list(reversed(b)))
    for k in range(3):
        j = (k + 1) % 3
        bm.faces.new((a[k], a[j], b[j], b[k]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def slab_roof(x0, x1, y0, y1, z0, z1, thick, overhang, ridge_along="x"):
    """A gable roof as two thick sloping slabs meeting at the ridge (z1 over the middle), eaves at z0 over the
    walls' line and overhanging them by `overhang`."""
    out = []
    if ridge_along == "x":
        mid, half_wall, length_along = (y0 + y1) / 2, (y1 - y0) / 2, x1 - x0
    else:
        mid, half_wall, length_along = (x0 + x1) / 2, (x1 - x0) / 2, y1 - y0
    pitch = math.atan2(z1 - z0, half_wall)
    run = half_wall + overhang
    slope = run / math.cos(pitch)
    for s in (1, -1):
        # This slab's middle: half its run out from the ridge, half its fall down from it.
        c = mid - s * run / 2
        z = z1 - math.tan(pitch) * run / 2
        if ridge_along == "x":
            rot = mathutils.Matrix.Rotation(s * pitch, 4, "X")
            out.append(chunk((length_along + overhang * 2, slope, thick), at=((x0 + x1) / 2, c, z), rot=rot, cut=thick * 0.3))
        else:
            rot = mathutils.Matrix.Rotation(-s * pitch, 4, "Y")
            out.append(chunk((slope, length_along + overhang * 2, thick), at=(c, (y0 + y1) / 2, z), rot=rot, cut=thick * 0.3))
    return out


def ring(z0, z1, r_out, r_in, at=(0, 0), seg=12):
    """A flat ring (a basin's rim, a pond's kerb): a tube's wall from r_in to r_out, z0 to z1."""
    bm = bmesh.new()
    outer, inner = [], []
    for z in (z0, z1):
        outer.append([bm.verts.new((at[0] + r_out * math.cos(2 * math.pi * k / seg), at[1] + r_out * math.sin(2 * math.pi * k / seg), z)) for k in range(seg)])
        inner.append([bm.verts.new((at[0] + r_in * math.cos(2 * math.pi * k / seg), at[1] + r_in * math.sin(2 * math.pi * k / seg), z)) for k in range(seg)])
    for k in range(seg):
        j = (k + 1) % seg
        bm.faces.new((outer[0][k], outer[0][j], outer[1][j], outer[1][k]))
        bm.faces.new((inner[0][k], inner[1][k], inner[1][j], inner[0][j]))
        bm.faces.new((outer[1][k], outer[1][j], inner[1][j], inner[1][k]))
        bm.faces.new((outer[0][k], inner[0][k], inner[0][j], outer[0][j]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def blob(r, at=(0, 0, 0), scale=(1, 1, 1), seg=7, rings=4):
    """A low-poly ball (a bush's crown, a finial): few sides, so its facets show as the nature kit's do."""
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=seg, v_segments=rings, radius=r)
    return place(bm, scale, None, at)


# Kit-textured models -------------------------------------------------------------------------
#
# The add-ons that stand on or against a building (turrets, steeples, sheds) are
# coloured the way the kits' own models are: from the kit's colour map, each face's
# UVs on one swatch. They're saved beside the kit's models (as pl-*.glb, so they're
# plainly ours) pointing at the kit's Textures/colormap.png, as Kenney's files do. So
# the library gives them the kit's own material, and Materials.ForModel recolours them
# with the building's variation: a turret's roof turns blue with its house's.
#
# The swatches' places in each map (Blender's UVs, v up). ROOF and WALL are the ones a
# variation changes (suburban: roof green to blue, sand or charcoal, walls white to tan,
# terracotta or pale slate; commercial: roof green to blue or yellow, walls white to tan
# or terracotta, ACCENT yellow to red or blue). GLASS is the kits' window blue: upright,
# the library makes it glow at night (Editor/Library.cs, SplitWindows).

KIT_SWATCHES = {
    "suburban": {
        "ROOF": (0.0068, 0.5068), "WALL": (0.3818, 0.2568), "GLASS": (0.6318, 0.5068),
        "GREEN": (0.1318, 0.0068), "TERRACOTTA": (0.2568, 0.0068), "SAND": (0.3818, 0.0068),
        "CHARCOAL": (0.0068, 0.0068), "SLATE_DARK": (0.5068, 0.0068), "SLATE": (0.6318, 0.0068),
        "SLATE_LIGHT": (0.7568, 0.0068), "INK": (0.8818, 0.0068), "SLATE_MID": (0.0068, 0.2568),
        "SLATE_DEEP": (0.1318, 0.2568), "SLATE_PALE": (0.2568, 0.2568), "PEACH": (0.5068, 0.2568),
        "BRICK": (0.6318, 0.2568), "TAN": (0.7568, 0.2568), "CREAM": (0.8818, 0.2568),
        "YELLOW": (0.1318, 0.5068), "ORANGE": (0.2607, 0.5068), "RED": (0.3818, 0.5068),
        "BLUE": (0.5068, 0.5068), "PURPLE": (0.7568, 0.5068), "PINK": (0.8818, 0.5068),
    },
    "commercial": {
        "ROOF": (0.0068, 0.5068), "ACCENT": (0.1318, 0.5068), "WALL": (0.3818, 0.2568), "GLASS": (0.6318, 0.5068),
        "TERRACOTTA": (0.0068, 0.0068), "GREEN": (0.1318, 0.0068), "SAND": (0.2568, 0.0068),
        "CHARCOAL": (0.3818, 0.0068), "SLATE_DARK": (0.5068, 0.0068), "SLATE": (0.6318, 0.0068),
        "SLATE_LIGHT": (0.7568, 0.0068), "INK": (0.8818, 0.0068), "SLATE_MID": (0.0068, 0.2568),
        "SLATE_DEEP": (0.1318, 0.2568), "SLATE_PALE": (0.2568, 0.2568), "PEACH": (0.5068, 0.2568),
        "BRICK": (0.6318, 0.2568), "TAN": (0.7568, 0.2568), "CREAM": (0.8818, 0.2568),
        "ORANGE": (0.2568, 0.5068), "RED": (0.3818, 0.5068), "BLUE": (0.5068, 0.5068),
        "PURPLE": (0.7568, 0.5068), "PINK": (0.8818, 0.5068),
    },
}


class Swatch:
    """A face colour taken from a kit's colour map: its material is the kit's, its UVs the swatch's."""

    def __init__(self, kit, name):
        self.kit, self.name, self.uv = kit, name, KIT_SWATCHES[kit][name]


_KIT_MATS = {}


def kit_material(kit):
    """The kit's colour map as a material, named as Kenney's are (so the library matches it to theirs)."""
    import bpy
    import os
    try:
        if kit in _KIT_MATS and _KIT_MATS[kit].name in bpy.data.materials:
            return _KIT_MATS[kit]
    except ReferenceError:
        pass  # the scene was cleared since
    from shapes import MODELS
    m = bpy.data.materials.new("colormap")
    m.use_nodes = True
    nodes = m.node_tree.nodes
    bsdf = nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = 1.0
    bsdf.inputs["Metallic"].default_value = 0.0
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(os.path.join(MODELS, kit, "Textures", "colormap.png"), check_existing=True)
    tex.image.name = "colormap"
    tex.interpolation = "Closest"
    m.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    _KIT_MATS[kit] = m
    return m


def knode(name, parts, parent=None, pivot=(0, 0, 0)):
    """shapes.node for parts coloured by Swatch (or a plain material): each part's UVs set to its swatch first."""
    from shapes import node
    out = []
    for bm, mat in parts:
        uv = bm.loops.layers.uv.verify()
        at = mat.uv if isinstance(mat, Swatch) else (0.0, 0.0)
        for f in bm.faces:
            for loop in f.loops:
                loop[uv].uv = at
        out.append((bm, kit_material(mat.kit) if isinstance(mat, Swatch) else mat))
    return node(name, out, parent=parent, pivot=pivot)


def export_kit(kit, name):
    """Saves the scene as Models/<kit>/<name>.glb, its colour map pointing at the kit's own file (not packed)."""
    import bpy
    import json
    import os
    import struct
    import tempfile
    from shapes import MODELS
    tmp = tempfile.mkdtemp()
    gltf = os.path.join(tmp, name + ".gltf")
    bpy.context.view_layer.update()
    bpy.ops.export_scene.gltf(filepath=gltf, export_format="GLTF_SEPARATE", export_yup=True, export_apply=True,
                              export_materials="EXPORT", export_animations=False, export_lights=False, export_cameras=False)
    doc = json.load(open(gltf))
    binary = open(os.path.join(tmp, doc["buffers"][0]["uri"]), "rb").read()
    doc["buffers"] = [{"byteLength": len(binary)}]
    if doc.get("images"):
        doc["images"] = [{"uri": "Textures/colormap.png", "name": "colormap"}]
        doc["samplers"] = [{"magFilter": 9728, "minFilter": 9984}]
        doc["textures"] = [{"sampler": 0, "source": 0, "name": "colormap"}]
        for m in doc.get("materials", []):
            pbr = m.get("pbrMetallicRoughness", {})
            if "baseColorTexture" in pbr:
                pbr["baseColorTexture"] = {"index": 0}
                pbr.pop("roughnessFactor", None)
                pbr["metallicFactor"] = 0.0
    js = json.dumps(doc, separators=(",", ":")).encode()
    js += b" " * (-len(js) % 4)
    binary += b"\0" * (-len(binary) % 4)
    total = 12 + 8 + len(js) + 8 + len(binary)
    path = os.path.join(MODELS, kit, name + ".glb")
    with open(path, "wb") as f:
        f.write(struct.pack("<III", 0x46546C67, 2, total))
        f.write(struct.pack("<II", len(js), 0x4E4F534A) + js)
        f.write(struct.pack("<II", len(binary), 0x004E4942) + binary)
    write_meta(path, kit_texture=bool(doc.get("images")))
    print(f"wrote {path}")


def write_meta(path, kit_texture=False):
    """Unity's .meta for a new model (glTFast's importer), unless it has one: a fresh guid, and the kit's colour map as a dependency."""
    import os
    import uuid
    meta = path + ".meta"
    if os.path.exists(meta):
        return
    rel = path[path.index("Assets/"):]
    deps = "  assetDependencies: []\n"
    if kit_texture:
        tex = os.path.join(os.path.dirname(rel), "Textures", "colormap.png")
        deps = f"  assetDependencies:\n  - type: 1\n    originalUri: {tex}\n    assetPath: {tex}\n"
    with open(meta, "w") as f:
        f.write(f"""fileFormatVersion: 2
guid: {uuid.uuid4().hex}
ScriptedImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 2
  userData: 
  assetBundleName: 
  assetBundleVariant: 
  script: {{fileID: 11500000, guid: 715df9372183c47e389bb6e19fbc3b52, type: 3}}
  editorImportSettings:
    generateSecondaryUVSet: 0
  importSettings:
    nodeNameMethod: 1
    animationMethod: 2
    generateMipMaps: 1
    texturesReadable: 0
    defaultMinFilterMode: 9729
    defaultMagFilterMode: 9729
    anisotropicFilterLevel: 1
  instantiationSettings:
    mask: -1
    layer: 0
    skinUpdateWhenOffscreen: 1
    lightIntensityFactor: 1
    sceneObjectCreation: 2
{deps}  reportItems: []
""")

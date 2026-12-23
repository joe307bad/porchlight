# Bakes the game's people (RG Poly's Cartoon City characters, CC0: unity/Assets/Porchlight/Models/people) for /three/:
# each character's mesh, lighter, coloured from the shared atlas, with its four strongest bones a vertex; and the clips
# the game plays (idle, walk, run, jump, fall and land, as unity/Assets/Porchlight/Editor/Library.cs picks) sampled
# as bone matrices, once for all of them (they share one skeleton). gl/people.ts skins them on the GPU, instanced.
#
#   blender -b --python three/tools/bake_people.py -- [ratio]
#
# Writes three/public/people/people.bin and people.json. Also checks its own skinning against Blender's, frame by
# frame, and prints how far each clip carries a body a cycle (its stride), so feet don't slide.

import bpy, bmesh, json, math, os, struct, sys
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.normpath(os.path.join(HERE, '../../unity/Assets/Porchlight/Models/people'))
OUT = os.path.normpath(os.path.join(HERE, '../public/people'))
args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
RATIO = float(args[0]) if args else 0.5

CHARACTERS = ['character-1-2-2', 'character-2-1-3', 'character-3-2-3', 'character-4-1-1', 'character-5-2-3',
              'character-5-3-1', 'character-6-2-2', 'character-8-3-1', 'character-9-3-4', 'character-9-5-7',
              'character-10-4-3', 'character-11-3-1', 'character-b-1', 'policeman-a-4-1']
# The game's six, and two fidgets for standing about (a glance at the wrist, a look round) that the game's file keeps
# but doesn't play.
CLIPS = [('idle', 'Idle_A'), ('walk', 'Walk_A'), ('run', 'Runing_A'), ('jump', 'Jump_A_Start'), ('fall', 'Jump_A_InAir'), ('land', 'Jump_A_Landing'),
         ('wrist', 'Idle_B'), ('look', 'LookingAround')]
# Sampled at 60 a second, so the shader needn't blend a clip's frames (only two clips).
SAMPLE_FPS = 60

# Blender is Z up, the characters facing -X; three is Y up, and we want them facing +X: turned half round about Z,
# then (x, y, z) -> (x, z, -y).
C = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, -1, 0, 0), (0, 0, 0, 1))) @ Matrix.Rotation(math.pi, 4, 'Z')
CI = C.inverted()


def clear():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def load(name):
    bpy.ops.import_scene.gltf(filepath=os.path.join(SRC, name + '.glb'))


clear()
load('animations')
anim_arm = [o for o in bpy.data.objects if o.type == 'ARMATURE'][0]
fps = bpy.context.scene.render.fps / bpy.context.scene.render.fps_base
actions = {}
for key, name in CLIPS:
    a = next(x for x in bpy.data.actions if x.name.startswith(name + '_'))
    a.use_fake_user = True
    actions[key] = a.name
# Keep the actions across files: write them to a library blend.
import tempfile
lib = os.path.join(tempfile.mkdtemp(), 'clips.blend')
bpy.data.libraries.write(lib, {bpy.data.actions[n] for n in actions.values()})

atlas = None
out_meshes = []
blob = bytearray()


def align(n=4):
    while len(blob) % n:
        blob.append(0)


def put(fmt, values):
    align(4)
    off = len(blob)
    blob.extend(struct.pack('<%d%s' % (len(values), fmt), *values))
    return off


bone_names = None
bone_rest = None
frames_meta = []
mats_all = []  # per frame: bones*12 floats

for ci, name in enumerate(CHARACTERS):
    clear()
    load(name)
    with bpy.data.libraries.load(lib) as (src, dst):
        dst.actions = src.actions
    arm = [o for o in bpy.data.objects if o.type == 'ARMATURE'][0]
    mesh_obj = [o for o in bpy.data.objects if o.type == 'MESH' and o.parent == arm][0]
    names = [b.name for b in arm.data.bones]
    if bone_names is None:
        bone_names = names
        bone_rest = [b.matrix_local.copy() for b in arm.data.bones]
    assert names == bone_names, (name, names)
    if atlas is None:
        img = next(i for i in bpy.data.images if i.size[0] > 0)
        w, h = img.size
        px = list(img.pixels)
        atlas = (w, h, px)

    # Lighter: collapse edges, keeping weights (the armature modifier off, so it's the rest pose).
    for m in mesh_obj.modifiers:
        m.show_viewport = False
    if RATIO < 1:
        dec = mesh_obj.modifiers.new('dec', 'DECIMATE')
        dec.ratio = RATIO
        dec.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = mesh_obj
        bpy.ops.object.modifier_move_to_index(modifier='dec', index=0)
        bpy.ops.object.modifier_apply(modifier='dec')
    me = mesh_obj.data
    me.calc_loop_triangles()
    try:
        me.calc_normals_split()
    except AttributeError:
        pass
    uv = me.uv_layers['UVMap'].data if 'UVMap' in me.uv_layers else me.uv_layers[0].data
    to_arm = arm.matrix_world.inverted() @ mesh_obj.matrix_world
    nrm_m = to_arm.to_3x3().inverted().transposed()
    gidx = {g.index: bone_names.index(g.name) for g in mesh_obj.vertex_groups if g.name in bone_names}
    aw, ah, apx = atlas

    def colour(u, v):
        x = min(aw - 1, max(0, int(u * aw)))
        y = min(ah - 1, max(0, int(v * ah)))
        i = (y * aw + x) * 4
        return tuple(apx[i:i + 3])

    def srgb(c):
        return int(round(255 * (c * 12.92 if c <= 0.0031308 else 1.055 * c ** (1 / 2.4) - 0.055)))

    verts = {}
    pos, nrm, col, bones, wts, idx = [], [], [], [], [], []
    for tri in me.loop_triangles:
        # A face's colour: its atlas cell, at the middle of its corners' UVs (cells are flat colours).
        uu = sum(uv[l].uv[0] for l in tri.loops) / 3
        vv = sum(uv[l].uv[1] for l in tri.loops) / 3
        c = tuple(srgb(x) for x in colour(uu, vv))
        for li, vi in zip(tri.loops, tri.vertices):
            n = me.loops[li].normal
            key = (vi, round(n.x, 2), round(n.y, 2), round(n.z, 2), c)
            k = verts.get(key)
            if k is None:
                k = len(verts)
                verts[key] = k
                v = me.vertices[vi]
                p = C @ (to_arm @ v.co).to_4d()
                q = (C.to_3x3() @ (nrm_m @ n)).normalized()
                pos.extend((p.x, p.y, p.z))
                nrm.extend(max(-127, min(127, int(round(x * 127)))) for x in q)
                col.extend(c)
                gs = sorted(((g.weight, gidx[g.group]) for g in v.groups if g.group in gidx and g.weight > 0), reverse=True)[:4]
                tot = sum(g[0] for g in gs) or 1
                ws = [int(round(255 * g[0] / tot)) for g in gs]
                if ws:
                    ws[0] += 255 - sum(ws)
                while len(gs) < 4:
                    gs.append((0, 0))
                    ws.append(0)
                bones.extend(g[1] for g in gs)
                wts.extend(ws)
            idx.append(k)
    n = len(verts)
    hgt = max(pos[1::3])
    entry = {
        'id': 'people/' + name, 'vertices': n, 'indices': len(idx), 'height': hgt,
        'position': put('f', pos), 'normal': put('b', nrm), 'color': put('B', col),
        'bones': put('B', bones), 'weights': put('B', wts), 'index': put('H', idx),
    }
    out_meshes.append(entry)
    print('MESH', name, 'verts', n, 'tris', len(idx) // 3, 'height', round(hgt, 3))

    if ci == 0:
        # The clips, sampled once on this character's armature (the same as all of theirs).
        scene = bpy.context.scene
        arm.animation_data_create()
        rest_inv = [m.inverted() for m in bone_rest]
        mod = next(m for m in mesh_obj.modifiers if m.type == 'ARMATURE')
        mod.show_viewport = True
        for key, aname in CLIPS:
            act = bpy.data.actions[actions[key]]
            arm.animation_data.action = act
            f0, f1 = act.frame_range
            dur = (f1 - f0) / fps
            count = max(2, int(round(dur * SAMPLE_FPS)))
            start = len(mats_all)
            foot = []
            worst = 0
            moved = 0
            for i in range(count):
                fr = f0 + (i / count) * (f1 - f0)
                scene.frame_set(int(math.floor(fr)), subframe=fr - math.floor(fr))
                row = []
                ms = []
                for bi, bn in enumerate(bone_names):
                    pb = arm.pose.bones[bn]
                    s = pb.matrix @ rest_inv[bi]
                    ms.append(s)
                    s3 = C @ s @ CI
                    for r in range(3):
                        row.extend(s3[r][:4])
                mats_all.append(row)
                foot.append(((arm.pose.bones['Foot.L'].matrix.translation), (arm.pose.bones['Foot.R'].matrix.translation)))
                foot[-1] = (foot[-1][0].copy(), foot[-1][1].copy())
                # Check: our skinning against Blender's, on a few vertices.
                if i % 10 == 0:
                    dg = bpy.context.evaluated_depsgraph_get()
                    ev = mesh_obj.evaluated_get(dg).to_mesh()
                    for vi in range(0, len(me.vertices), max(1, len(me.vertices) // 60)):
                        v = me.vertices[vi]
                        gs = sorted(((g.weight, gidx[g.group]) for g in v.groups if g.group in gidx and g.weight > 0), reverse=True)
                        tot = sum(g[0] for g in gs) or 1
                        p = Vector((0, 0, 0))
                        for wgt, b in gs:
                            p += (ms[b] @ v.co) * (wgt / tot)
                        worst = max(worst, (p - ev.vertices[vi].co).length)
                        moved = max(moved, (v.co - ev.vertices[vi].co).length)
                    mesh_obj.evaluated_get(dg).to_mesh_clear()
            # Stride: how far the planted foot slides back a second, times the cycle.
            speeds = []
            for side in (0, 1):
                zs = [f[side].z for f in foot]
                low = min(zs)
                for i in range(count):
                    j = (i + 1) % count
                    if foot[i][side].z < low + 0.03 and foot[j][side].z < low + 0.03:
                        speeds.append((foot[j][side].x - foot[i][side].x) * SAMPLE_FPS)
            sp = sorted(speeds)[len(speeds) // 2] if speeds else 0
            frames_meta.append({'name': key, 'start': start, 'frames': count, 'fps': SAMPLE_FPS, 'speed': sp, 'stride': sp * dur})
            print('CLIP', key, 'frames', count, 'secs', round(dur, 3), 'ground speed', round(sp, 3), 'stride', round(sp * dur, 3), 'skin error', round(worst, 5), 'of a move of', round(moved, 3))
        arm.animation_data.action = None

anim = [x for row in mats_all for x in row]
anim_off = put('e', anim)  # half floats: a couple of mm at a character's size
os.makedirs(OUT, exist_ok=True)
with open(os.path.join(OUT, 'people.bin'), 'wb') as f:
    f.write(blob)
with open(os.path.join(OUT, 'people.json'), 'w') as f:
    json.dump({'headY': bone_rest[bone_names.index('Head')].translation.z, 'bones': len(bone_names), 'boneNames': bone_names, 'anim': anim_off, 'animRows': len(mats_all), 'clips': frames_meta, 'meshes': out_meshes, 'ratio': RATIO}, f, indent=1)
print('WROTE', len(blob), 'bytes')

# Renders contact sheets of the people's clips (headless), to look the animations over:
#
#   blender -b --python three/tools/render_people.py -- out.png [character] [clip,clip,...] [views]
#
# One row a clip, a frame a column (8 across its loop), from the side (and, with views=2, a second row from the front).

import bpy, math, os, sys
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.normpath(os.path.join(HERE, '../../unity/Assets/Porchlight/Models/people'))
args = sys.argv[sys.argv.index('--') + 1:]
out = args[0]
who = args[1] if len(args) > 1 else 'character-1-2-2'
clips = (args[2] if len(args) > 2 else 'Idle_A,Walk_A,Runing_A').split(',')
views = int(args[3]) if len(args) > 3 else 1
COLS, W, H = 8, 200, 260

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=os.path.join(SRC, 'animations.glb'))
names = {c: next(a.name for a in bpy.data.actions if a.name.startswith(c + '_')) for c in clips}
for o in list(bpy.data.objects):
    bpy.data.objects.remove(o)
bpy.ops.import_scene.gltf(filepath=os.path.join(SRC, who + '.glb'))
arm = [o for o in bpy.data.objects if o.type == 'ARMATURE'][0]
for o in bpy.data.objects:
    if o.type == 'MESH' and o.parent is None:
        bpy.data.objects.remove(o)
arm.animation_data_create()

scene = bpy.context.scene
scene.render.engine = 'CYCLES'
scene.cycles.device = 'CPU'
scene.cycles.samples = 12
scene.cycles.use_denoising = False
scene.cycles.max_bounces = 2
sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
sun.data.energy = 3.5
sun.rotation_euler = (math.radians(50), math.radians(10), math.radians(-30))
scene.collection.objects.link(sun)
scene.render.resolution_x, scene.render.resolution_y = W, H
scene.render.film_transparent = False
scene.world = bpy.data.worlds.new('w')
scene.world.use_nodes = True
scene.world.node_tree.nodes['Background'].inputs[0].default_value = (0.75, 0.82, 0.9, 1)
scene.world.node_tree.nodes['Background'].inputs[1].default_value = 0.8
# A ground line.
bpy.ops.mesh.primitive_plane_add(size=6)
cam_data = bpy.data.cameras.new('cam')
cam_data.type = 'ORTHO'
cam_data.ortho_scale = 2.3
cam = bpy.data.objects.new('cam', cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
tmp = os.path.join(os.path.dirname(os.path.abspath(out)), '_frame.png')

rows = []
for c in clips:
    act = bpy.data.actions[names[c]]
    arm.animation_data.action = act
    f0, f1 = act.frame_range
    for view in range(views):
        row = []
        for i in range(COLS):
            fr = f0 + (i / COLS) * (f1 - f0)
            scene.frame_set(int(math.floor(fr)), subframe=fr - math.floor(fr))
            if view == 0:
                cam.location = Vector((0, -6, 0.95))
                cam.rotation_euler = (math.pi / 2, 0, 0)
            else:
                cam.location = Vector((-6, 0, 0.95))
                cam.rotation_euler = (math.pi / 2, 0, -math.pi / 2)
            scene.render.filepath = tmp
            bpy.ops.render.render(write_still=True)
            img = bpy.data.images.load(tmp)
            px = np.array(img.pixels[:]).reshape(H, W, 4)
            bpy.data.images.remove(img)
            row.append(px)
        rows.append(np.concatenate(row, axis=1))
sheet = np.concatenate(rows[::-1], axis=0)
img = bpy.data.images.new('sheet', sheet.shape[1], sheet.shape[0])
img.pixels = sheet.ravel()
img.filepath_raw = out
img.file_format = 'PNG'
img.save()
os.remove(tmp)
print('SHEET', out)

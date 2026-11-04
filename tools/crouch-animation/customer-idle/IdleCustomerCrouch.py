import bpy, math
from mathutils import Vector, Matrix, Quaternion

src = r"C:\Users\meep\AppData\Local\Temp\cardshop-crouch-unity\Assets\Customer\Male_Combined_HPOptimized.fbx"
out_blend = r"C:\Users\meep\AppData\Local\Temp\customer-crouch-idle.blend"
out_fbx = r"C:\Users\meep\AppData\Local\Temp\CustomerCrouchIdle.fbx"
frames = 60
fps = 30

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)
root = bpy.data.objects['WorkerPrefabOptimized']
root.scale = (1, 1, 1)
root.location = (0, 0, 0)
arm = bpy.data.objects['Model']
for o in bpy.data.objects:
    if o.type == 'MESH':
        o.parent = arm
        o.matrix_parent_inverse = Matrix.Identity(4)
        o.location = (0, 0, 0)
        o.scale = (100, 100, 100)
bpy.context.view_layer.update()

rest_world = {}
rest_local = {}
rest_position = {}
rest_scale = {}
for pb in arm.pose.bones:
    pb.rotation_mode = 'QUATERNION'
    rest_world[pb.name] = pb.matrix.to_quaternion()
    rest_local[pb.name] = pb.rotation_quaternion.copy()
    rest_position[pb.name] = pb.location.copy()
    rest_scale[pb.name] = pb.scale.copy()
arm_inv = arm.matrix_world.inverted()

def world_to_arm(p):
    return arm_inv @ p

def set_world_rotation(name, q):
    pb = arm.pose.bones[name]
    head = pb.head.copy()
    pb.matrix = Matrix.Translation(head) @ q.to_matrix().to_4x4()
    bpy.context.view_layer.update()

def aim(name, target_name, target_world):
    pb = arm.pose.bones[name]
    child = arm.pose.bones[target_name]
    target = world_to_arm(target_world)
    rest_dir_local = pb.matrix.to_quaternion().inverted() @ (child.head - pb.head).normalized()
    current = pb.matrix.to_quaternion() @ rest_dir_local
    desired = (target - pb.head).normalized()
    if desired.length < 0.0001 or current.length < 0.0001:
        return
    delta = current.rotation_difference(desired)
    newq = delta @ pb.matrix.to_quaternion()
    pb.matrix = Matrix.Translation(pb.head) @ newq.to_matrix().to_4x4()
    bpy.context.view_layer.update()

def solve_two(upper, lower, end, target_world, pole_world):
    up = arm.pose.bones[upper]
    lo = arm.pose.bones[lower]
    en = arm.pose.bones[end]
    target = world_to_arm(target_world)
    pole = world_to_arm(pole_world)
    a = (lo.head - up.head).length
    b = (en.head - lo.head).length
    to_t = target - up.head
    dist = max(abs(a-b)+0.001, min(a+b-0.001, to_t.length))
    d = to_t.normalized()
    cosv = max(-1.0, min(1.0, (a*a + dist*dist - b*b)/(2*a*dist)))
    sinv = math.sqrt(max(0.0, 1.0-cosv*cosv))
    pv = pole - up.head
    perp = pv - d * pv.dot(d)
    if perp.length < 0.0001:
        perp = d.cross(Vector((0, 0, 1)))
    perp.normalize()
    knee = up.head + d*(a*cosv) + perp*(a*sinv)
    aim(upper, lower, arm.matrix_world @ knee)
    aim(lower, end, target_world)

def reset_pose():
    for pb in arm.pose.bones:
        pb.rotation_mode = 'QUATERNION'
        pb.location = rest_position[pb.name]
        pb.rotation_quaternion = rest_local[pb.name]
        pb.scale = rest_scale[pb.name]
    bpy.context.view_layer.update()

# The customer's left/right sides in the imported rig.
left_side = 1.0 if arm.pose.bones['thigh_l'].head.x >= 0 else -1.0
hand_l_side = 1.0 if (arm.matrix_world @ arm.pose.bones['hand_l'].head).x >= 0 else -1.0
hand_r_side = 1.0 if (arm.matrix_world @ arm.pose.bones['hand_r'].head).x >= 0 else -1.0

def apply_pose(phase):
    reset_pose()
    sway = math.sin(phase)
    bob = math.sin(phase * 2.0)
    forward = math.cos(phase)

    pelvis = arm.pose.bones['pelvis']
    pelvis_target = Vector((0.022 * sway, 0.04 + 0.010 * forward,
        0.42 + 0.008 * bob))
    pelvis.matrix = (Matrix.Translation(world_to_arm(pelvis_target))
        @ rest_world['pelvis'].to_matrix().to_4x4())
    bpy.context.view_layer.update()

    lean = Quaternion((1, 0, 0), math.radians(5))
    for bn in ['spine_01', 'spine_02', 'spine_03', 'neck_01']:
        set_world_rotation(bn, lean @ rest_world[bn])
    head_yaw = Quaternion((0, 0, 1), math.radians(6) * sway)
    head_pitch = Quaternion((1, 0, 0), math.radians(2.5) * bob)
    set_world_rotation('head', head_yaw @ head_pitch @ rest_world['head'])

    for side, upper, lower, foot in (('l', 'thigh_l', 'calf_l', 'foot_l'),
            ('r', 'thigh_r', 'calf_r', 'foot_r')):
        s = left_side if side == 'l' else -left_side
        foot_target = Vector((s * 0.22, -0.12, 0.19))
        knee_pole = Vector((s * 0.34, -0.90, 0.58))
        solve_two(upper, lower, foot, foot_target, knee_pole)
        set_world_rotation(foot, Quaternion((1, 0, 0), math.radians(30))
            @ rest_world[foot])

    left_arm = Vector((hand_l_side * (0.28 + 0.020 * sway),
        -0.10 + 0.014 * forward, 0.50 + 0.012 * bob))
    right_arm = Vector((hand_r_side * (0.28 - 0.020 * sway),
        -0.10 - 0.014 * forward, 0.50 - 0.003 * bob))
    solve_two('upperarm_l', 'lowerarm_l', 'hand_l', left_arm,
        Vector((hand_l_side * 0.15, 0.30, 0.60)))
    solve_two('upperarm_r', 'lowerarm_r', 'hand_r', right_arm,
        Vector((hand_r_side * 0.15, 0.30, 0.60)))
    arm.pose.bones['hand_l'].rotation_quaternion = rest_local['hand_l']
    arm.pose.bones['hand_r'].rotation_quaternion = rest_local['hand_r']

arm.animation_data_create()
action = bpy.data.actions.new('CoopCustomerCrouchIdle')
arm.animation_data.action = action
bpy.context.scene.frame_start = 1
bpy.context.scene.frame_end = frames + 1
bpy.context.scene.render.fps = fps

for frame in range(1, frames + 2):
    phase = 2.0 * math.pi * (frame - 1) / frames
    bpy.context.scene.frame_set(frame)
    apply_pose(phase)
    for pb in arm.pose.bones:
        pb.keyframe_insert(data_path='location', frame=frame)
        pb.keyframe_insert(data_path='rotation_quaternion', frame=frame)
        pb.keyframe_insert(data_path='scale', frame=frame)

for fc in action.fcurves:
    for kp in fc.keyframe_points:
        kp.interpolation = 'BEZIER'
    fc.update()
arm.animation_data.action = action

# Static preview at frame 1 for a quick look.
bpy.context.scene.frame_set(1)
for pb in arm.pose.bones:
    pb.keyframe_insert(data_path='location', frame=1)
    pb.keyframe_insert(data_path='rotation_quaternion', frame=1)

cam_data = bpy.data.cameras.new('Cam')
cam = bpy.data.objects.new('Cam', cam_data)
bpy.context.scene.collection.objects.link(cam)
cam.location = (1.5, -3.4, 1.0)
direction = Vector((0, -0.02, 0.75)) - cam.location
cam.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()
cam_data.lens = 55
bpy.context.scene.camera = cam
light_data = bpy.data.lights.new('L', 'AREA')
light = bpy.data.objects.new('L', light_data)
bpy.context.scene.collection.objects.link(light)
light.location = (2, 3, 3)
light.data.energy = 900
light.data.size = 3
light.rotation_euler = (math.radians(50), 0, math.radians(35))
scene = bpy.context.scene
scene.render.engine = 'BLENDER_WORKBENCH'
scene.render.resolution_x = 700
scene.render.resolution_y = 900
scene.world = bpy.data.worlds.new('W')
scene.world.color = (0.05, 0.05, 0.05)
scene.view_settings.view_transform = 'Standard'
bpy.ops.wm.save_as_mainfile(filepath=out_blend)

bpy.ops.object.select_all(action='DESELECT')
arm.select_set(True)
for o in bpy.data.objects:
    if o.type == 'MESH':
        o.select_set(True)
bpy.context.view_layer.objects.active = arm
bpy.context.scene.frame_start = 1
bpy.context.scene.frame_end = frames + 1
bpy.ops.export_scene.fbx(filepath=out_fbx, use_selection=True,
    object_types={'ARMATURE', 'MESH'}, bake_anim=True,
    bake_anim_use_all_actions=False, bake_anim_use_nla_strips=False,
    bake_anim_force_startend_keying=True, add_leaf_bones=False,
    apply_scale_options='FBX_SCALE_ALL')
print('EXPORTED', out_fbx)



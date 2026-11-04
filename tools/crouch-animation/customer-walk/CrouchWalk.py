import bpy, math
from mathutils import Vector, Matrix, Quaternion

src = r"C:\Users\meep\AppData\Local\Temp\cardshop-crouch-unity\Assets\Customer\Male_Combined_HPOptimized.fbx"
out_blend = r"C:\Users\meep\AppData\Local\Temp\customer-crouch-walk.blend"
out_fbx = r"C:\Users\meep\AppData\Local\Temp\CustomerCrouchWalk.fbx"
frames = 40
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

def sample_curve(u, keys):
    u = max(0.0, min(1.0, u))
    for i in range(len(keys) - 1):
        u0, v0 = keys[i]
        u1, v1 = keys[i + 1]
        if u <= u1:
            t = (u - u0) / (u1 - u0)
            t = t * t * (3.0 - 2.0 * t)
            return v0 + (v1 - v0) * t
    return keys[-1][1]

def character_min_z():
    depsgraph = bpy.context.evaluated_depsgraph_get()
    min_z = 1.0e9
    for obj in bpy.data.objects:
        if obj.type != 'MESH':
            continue
        evaluated = obj.evaluated_get(depsgraph)
        mesh = evaluated.to_mesh()
        matrix = evaluated.matrix_world
        for vertex in mesh.vertices:
            world = matrix @ vertex.co
            if world.z < min_z:
                min_z = world.z
        evaluated.to_mesh_clear()
    return min_z

def apply_pose(phase, ground_offset=0.0):
    reset_pose()
    sway = math.sin(phase)
    bob = math.cos(phase * 2.0)

    pelvis = arm.pose.bones['pelvis']
    pelvis_target = Vector((0.015 * sway, 0.04,
        0.58 + 0.008 * bob + ground_offset))
    pelvis_yaw = Quaternion((0, 0, 1), math.radians(3.0) * sway)
    pelvis_roll = Quaternion((0, 1, 0), math.radians(1.5) * sway)
    pelvis.matrix = (Matrix.Translation(world_to_arm(pelvis_target))
        @ (pelvis_yaw @ pelvis_roll @ rest_world['pelvis']).to_matrix().to_4x4())
    bpy.context.view_layer.update()

    lean = Quaternion((1, 0, 0), math.radians(5))
    torso_yaw = Quaternion((0, 0, 1), math.radians(-2.0) * sway)
    torso_roll = Quaternion((0, 1, 0), math.radians(-1.0) * sway)
    for bn in ['spine_01', 'spine_02', 'spine_03', 'neck_01']:
        set_world_rotation(bn, torso_yaw @ torso_roll @ lean @ rest_world[bn])
    head_yaw = Quaternion((0, 0, 1), math.radians(4) * sway)
    head_pitch = Quaternion((1, 0, 0), math.radians(1.5) * bob)
    set_world_rotation('head', head_yaw @ head_pitch @ rest_world['head'])

    for side, upper, lower, foot in (('l', 'thigh_l', 'calf_l', 'foot_l'),
            ('r', 'thigh_r', 'calf_r', 'foot_r')):
        s = left_side if side == 'l' else -left_side
        foot_phase = phase + (0.0 if side == 'l' else math.pi)
        u = (foot_phase % (2.0 * math.pi)) / (2.0 * math.pi)
        if u <= 0.5:
            lift = 0.0
        else:
            t = (u - 0.5) / 0.5
            lift = 0.5 * (1.0 - math.cos(2.0 * math.pi * t))
        pitch_deg = sample_curve(u, (
            (0.00, 0.0),    # landing: flat sole / heel down
            (0.18, 0.0),    # early stance: stay flat
            (0.35, 10.0),   # heel starts to rise
            (0.50, 25.0),   # toe-off
            (0.65, 10.0),   # swing: unload the ankle
            (0.80, -20.0),  # swing: dorsiflex to clear the ground
            (1.00, 0.0),    # next landing: flat
        ))
        pitch_compensation = 0.055 * max(0.0, pitch_deg) / 25.0
        foot_target = Vector((s * 0.17,
            -0.12 - 0.14 * math.cos(2.0 * math.pi * u),
            0.13 + pitch_compensation + 0.07 * lift
            - 0.02 * (math.sin(math.pi * u) ** 2) + ground_offset))
        knee_pole = Vector((s * 0.18, -0.90, 0.58 + ground_offset))
        solve_two(upper, lower, foot, foot_target, knee_pole)
        set_world_rotation(foot, Quaternion((1, 0, 0),
            math.radians(pitch_deg)) @ rest_world[foot])

    left_arm = Vector((hand_l_side * (0.28 + 0.010 * sway),
        -0.10 + 0.030 * math.cos(phase), 0.50 + ground_offset))
    right_arm = Vector((hand_r_side * (0.28 - 0.010 * sway),
        -0.10 - 0.030 * math.cos(phase), 0.50 + ground_offset))
    solve_two('upperarm_l', 'lowerarm_l', 'hand_l', left_arm,
        Vector((hand_l_side * 0.15, 0.30, 0.60)))
    solve_two('upperarm_r', 'lowerarm_r', 'hand_r', right_arm,
        Vector((hand_r_side * 0.15, 0.30, 0.60)))
    arm.pose.bones['hand_l'].rotation_quaternion = (
        rest_local['hand_l'] @ Quaternion((1, 0, 0),
            math.radians(4.0) * math.cos(phase)))
    arm.pose.bones['hand_r'].rotation_quaternion = (
        rest_local['hand_r'] @ Quaternion((1, 0, 0),
            math.radians(4.0) * math.cos(phase + math.pi)))

arm.animation_data_create()
action = bpy.data.actions.new('CoopCustomerCrouchWalk')
arm.animation_data.action = action
bpy.context.scene.frame_start = 1
bpy.context.scene.frame_end = frames + 1
bpy.context.scene.render.fps = fps

for frame in range(1, frames + 2):
    phase = 2.0 * math.pi * (frame - 1) / frames
    bpy.context.scene.frame_set(frame)
    apply_pose(phase, 0.0)
    ground_offset = -character_min_z()
    apply_pose(phase, ground_offset)
    residual = character_min_z()
    if abs(residual) > 0.001:
        ground_offset -= residual
        apply_pose(phase, ground_offset)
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














import bpy
from mathutils import Quaternion, Vector

src = r"C:\Users\meep\AppData\Local\Temp\quaternius-universal\Animation Library[Standard]\Godot\AnimationLibrary_Godot_Standard.glb"
out = r"C:\Users\meep\AppData\Local\Temp\QuaterniusCrouch.fbx"

UPPER = ["DEF-spine.001", "DEF-spine.002", "DEF-spine.003", "DEF-neck"]
WEIGHT = 0.05
CROUCH_ACTIONS = ("Crouch_Idle_Loop", "Crouch_Fwd_Loop")

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=src)

arm = next(o for o in bpy.context.scene.objects if o.type == "ARMATURE")

def curves(action, bone, suffix):
    prefix = 'pose.bones["' + bone + '"].'
    return {fc.array_index: fc for fc in action.fcurves
            if fc.data_path == prefix + suffix}

# Evaluate the standing upper-body pose directly from the Idle action's curves,
# without assigning that action to the armature (assigning it changed the pose
# Unity imported for the baked take).
idle = bpy.data.actions["Idle_Loop"]
idle_frame = int(idle.frame_range[0])
standing = {}
for bone in UPPER:
    rot = curves(idle, bone, "rotation_quaternion")
    loc = curves(idle, bone, "location")
    if len(rot) != 4 or len(loc) != 3:
        raise RuntimeError("Missing Idle curves for " + bone)
    standing[bone] = (
        Quaternion((rot[0].evaluate(idle_frame), rot[1].evaluate(idle_frame),
                    rot[2].evaluate(idle_frame), rot[3].evaluate(idle_frame))),
        Vector((loc[0].evaluate(idle_frame), loc[1].evaluate(idle_frame),
                loc[2].evaluate(idle_frame))),
    )

def set_key(curve, frame, value):
    for point in curve.keyframe_points:
        if abs(point.co[0] - frame) < 0.001:
            point.co[1] = value
            return
    curve.keyframe_points.insert(frame, value)

for action_name in CROUCH_ACTIONS:
    action = bpy.data.actions[action_name]
    for bone in UPPER:
        rot = curves(action, bone, "rotation_quaternion")
        loc = curves(action, bone, "location")
        if len(rot) != 4 or len(loc) != 3:
            raise RuntimeError("Missing crouch curves for " + bone)

        frames = sorted(set(point.co[0]
                            for fc in rot.values()
                            for point in fc.keyframe_points))
        standing_rot, standing_loc = standing[bone]

        for frame in frames:
            crouch_rot = Quaternion((rot[0].evaluate(frame), rot[1].evaluate(frame),
                                     rot[2].evaluate(frame), rot[3].evaluate(frame)))
            blended_rot = standing_rot.slerp(crouch_rot, WEIGHT)
            for index in range(4):
                set_key(rot[index], frame, blended_rot[index])

            crouch_loc = Vector((loc[0].evaluate(frame), loc[1].evaluate(frame),
                                 loc[2].evaluate(frame)))
            blended_loc = standing_loc.lerp(crouch_loc, WEIGHT)
            for index in range(3):
                set_key(loc[index], frame, blended_loc[index])

    print("BAKED", action_name)

# Same export path as the known-good unbaked conversion: NLA takes, no active action.
ad = arm.animation_data_create()
for track in list(ad.nla_tracks):
    ad.nla_tracks.remove(track)
for action_name in CROUCH_ACTIONS:
    action = bpy.data.actions[action_name]
    track = ad.nla_tracks.new()
    track.name = action_name
    strip = track.strips.new(action_name, int(action.frame_range[0]), action)
    strip.name = action_name

for action in list(bpy.data.actions):
    if action.name not in CROUCH_ACTIONS:
        bpy.data.actions.remove(action)

ad.action = None

for o in list(bpy.context.scene.objects):
    if o.type == "MESH" and o.name != "Mannequin":
        bpy.data.objects.remove(o, do_unlink=True)

bpy.ops.export_scene.fbx(
    filepath=out,
    use_selection=False,
    bake_anim=True,
    add_leaf_bones=False,
    bake_anim_use_all_bones=True,
    bake_anim_use_nla_strips=True,
    bake_anim_use_all_actions=False,
    bake_anim_force_startend_keying=True,
    apply_scale_options="FBX_SCALE_ALL",
    axis_forward="-Z",
    axis_up="Y",
)

import os
print("EXPORTED:", out, os.path.getsize(out))

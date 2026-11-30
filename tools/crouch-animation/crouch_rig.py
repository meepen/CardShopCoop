import bpy
import math
import os
from mathutils import Vector, Matrix, Quaternion


class CustomerRig:
    """Shared Blender pose/IK/export harness for the game's Male_Combined_HPOptimized rig."""

    def __init__(self, fbx_path):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=fbx_path)

        if "WorkerPrefabOptimized" in bpy.data.objects:
            root = bpy.data.objects["WorkerPrefabOptimized"]
            root.scale = (1, 1, 1)
            root.location = (0, 0, 0)

        self.arm = bpy.data.objects["Model"]
        self.arm.scale = (1, 1, 1)
        self.arm.location = (0, 0, 0)
        bpy.context.view_layer.update()

        # AssetRipper FBX exports meshes at 0.01x scale relative to the meter armature;
        # standard meter-scale FBX exports are already 1.0x.
        for o in bpy.data.objects:
            if o.type == "MESH":
                o.parent = self.arm
                o.matrix_parent_inverse = Matrix.Identity(4)
                o.location = (0, 0, 0)
                if 0.0 < o.dimensions.z < 0.05:
                    o.scale = (100, 100, 100)
                else:
                    o.scale = (1, 1, 1)
        bpy.context.view_layer.update()

        self.rest_world_q = {}
        self.rest_world_p = {}
        self.rest_local_q = {}
        self.rest_local_p = {}
        self.rest_scale = {}
        for pb in self.arm.pose.bones:
            pb.rotation_mode = "QUATERNION"
            m = self.arm.matrix_world @ pb.matrix
            self.rest_world_q[pb.name] = m.to_quaternion()
            self.rest_world_p[pb.name] = m.translation.copy()
            self.rest_local_q[pb.name] = pb.rotation_quaternion.copy()
            self.rest_local_p[pb.name] = pb.location.copy()
            self.rest_scale[pb.name] = pb.scale.copy()

        self.arm_inv = self.arm.matrix_world.inverted()
        self.arm_rot_inv = self.arm.matrix_world.to_quaternion().inverted()

        # Character's left side in Blender world (+X = left when facing -Y, +Z = up).
        self.left_side = 1.0 if self.rest_world_p["thigh_l"].x >= 0.0 else -1.0
        self.ball_rest_z = self.rest_world_p["ball_l"].z
        self.v_ball_from_ankle = {
            "l": self.rest_world_p["ball_l"] - self.rest_world_p["foot_l"],
            "r": self.rest_world_p["ball_r"] - self.rest_world_p["foot_r"],
        }
        self.v_heel_from_ankle = {
            "l": Vector((0.0, 0.048, -self.rest_world_p["foot_l"].z + 0.003)),
            "r": Vector((0.0, 0.048, -self.rest_world_p["foot_r"].z + 0.003)),
        }

    def reset_pose(self):
        for pb in self.arm.pose.bones:
            pb.rotation_mode = "QUATERNION"
            pb.location = self.rest_local_p[pb.name]
            pb.rotation_quaternion = self.rest_local_q[pb.name]
            pb.scale = self.rest_scale[pb.name]
        bpy.context.view_layer.update()

    def wp(self, name):
        return self.arm.matrix_world @ self.arm.pose.bones[name].head

    def set_world_rot(self, name, q_world):
        pb = self.arm.pose.bones[name]
        head = pb.head.copy()
        q_arm = self.arm_rot_inv @ q_world
        pb.matrix = Matrix.Translation(head) @ q_arm.to_matrix().to_4x4()
        bpy.context.view_layer.update()

    def add_world_rot(self, name, delta_q_world):
        """Apply a world-space rotation delta on top of the bone's current world orientation."""
        pb = self.arm.pose.bones[name]
        cur_world_q = (self.arm.matrix_world @ pb.matrix).to_quaternion()
        self.set_world_rot(name, delta_q_world @ cur_world_q)

    def set_pelvis_world(self, pos_world, delta_q_world):
        pb = self.arm.pose.bones["pelvis"]
        q_arm = self.arm_rot_inv @ (delta_q_world @ self.rest_world_q["pelvis"])
        pb.matrix = (
            Matrix.Translation(self.arm_inv @ pos_world) @ q_arm.to_matrix().to_4x4()
        )
        bpy.context.view_layer.update()

    def aim_bone(self, name, child_name, target_world):
        p_head = self.wp(name)
        p_child = self.wp(child_name)
        cur_dir = (p_child - p_head).normalized()
        des_dir = (target_world - p_head).normalized()
        if cur_dir.length < 1e-5 or des_dir.length < 1e-5:
            return
        self.add_world_rot(name, cur_dir.rotation_difference(des_dir))

    def solve_two_bone(self, upper, lower, end, target_world, pole_world):
        p_up = self.wp(upper)
        p_lo = self.wp(lower)
        p_en = self.wp(end)
        a = (p_lo - p_up).length
        b = (p_en - p_lo).length
        to_t = target_world - p_up
        dist = max(abs(a - b) + 0.002, min(a + b - 0.002, to_t.length))
        d = to_t.normalized()
        cosv = max(-1.0, min(1.0, (a * a + dist * dist - b * b) / (2.0 * a * dist)))
        sinv = math.sqrt(max(0.0, 1.0 - cosv * cosv))
        pv = pole_world - p_up
        perp = pv - d * pv.dot(d)
        if perp.length < 1e-5:
            perp = d.cross(Vector((0, 0, 1)))
        perp.normalize()
        mid_world = p_up + d * (a * cosv) + perp * (a * sinv)
        self.aim_bone(upper, lower, mid_world)
        self.aim_bone(lower, end, target_world)
        return mid_world

    def orient_hand_world(self, hand_name, finger_dir_world, palm_normal_world, side):
        """Orient hand so fingers aim along finger_dir_world and palm faces palm_normal_world."""
        mid_name = "middle_01_" + side
        idx_name = "index_01_" + side
        pnk_name = "pinky_01_" + side
        if mid_name not in self.arm.pose.bones:
            return
        self.aim_bone(
            hand_name, mid_name, self.wp(hand_name) + finger_dir_world.normalized() * 0.1
        )
        p_w = self.wp(hand_name)
        v_f = (self.wp(mid_name) - p_w).normalized()
        across = self.wp(idx_name) - self.wp(pnk_name)
        across = (across - v_f * across.dot(v_f)).normalized()
        cur_palm = v_f.cross(across) if side == "l" else across.cross(v_f)
        cur_palm = (cur_palm - v_f * cur_palm.dot(v_f)).normalized()
        des_palm = palm_normal_world - v_f * palm_normal_world.dot(v_f)
        if des_palm.length < 1e-4 or cur_palm.length < 1e-4:
            return
        des_palm.normalize()
        angle = cur_palm.angle(des_palm)
        sign = 1.0 if cur_palm.cross(des_palm).dot(v_f) >= 0.0 else -1.0
        self.add_world_rot(hand_name, Quaternion(v_f, sign * angle))

    def curl_fingers_relaxed(self, side, base_curl=1.0):
        """Curl fingers inward toward the palm in world space (independent of FBX bone roll)."""
        hand_name = "hand_" + side
        mid_name = "middle_01_" + side
        idx_name = "index_01_" + side
        pnk_name = "pinky_01_" + side
        if (
            mid_name not in self.arm.pose.bones
            or idx_name not in self.arm.pose.bones
            or pnk_name not in self.arm.pose.bones
        ):
            return

        p_w = self.wp(hand_name)
        v_f = (self.wp(mid_name) - p_w).normalized()
        across = self.wp(idx_name) - self.wp(pnk_name)
        across = (across - v_f * across.dot(v_f)).normalized()
        palm_normal = (v_f.cross(across) if side == "l" else across.cross(v_f)).normalized()
        curl_axis = v_f.cross(palm_normal).normalized()

        spec = (
            ("index", (18, 24, 14)),
            ("middle", (22, 28, 16)),
            ("ring", (28, 34, 18)),
            ("pinky", (34, 38, 20)),
        )
        for finger, seg_angles in spec:
            for seg, deg in enumerate(seg_angles, start=1):
                name = f"{finger}_{seg:02d}_{side}"
                if name in self.arm.pose.bones:
                    self.add_world_rot(
                        name, Quaternion(curl_axis, math.radians(deg * base_curl))
                    )

        thumb_axis = (
            curl_axis * 0.6 + v_f * (0.8 if side == "l" else -0.8)
        ).normalized()
        for seg, deg in ((1, 14), (2, 16), (3, 12)):
            name = f"thumb_{seg:02d}_{side}"
            if name in self.arm.pose.bones:
                self.add_world_rot(
                    name, Quaternion(thumb_axis, math.radians(deg * base_curl))
                )
        bpy.context.view_layer.update()

    def bake_and_export(self, action_name, frames, fps, apply_pose_fn, out_fbx, out_blend=None):
        self.arm.animation_data_create()
        action = bpy.data.actions.new(action_name)
        self.arm.animation_data.action = action
        bpy.context.scene.frame_start = 1
        bpy.context.scene.frame_end = frames + 1
        bpy.context.scene.render.fps = fps

        for frame in range(1, frames + 2):
            phase = 2.0 * math.pi * (frame - 1) / frames
            bpy.context.scene.frame_set(frame)
            apply_pose_fn(phase)
            for pb in self.arm.pose.bones:
                pb.keyframe_insert(data_path="location", frame=frame)
                pb.keyframe_insert(data_path="rotation_quaternion", frame=frame)
                pb.keyframe_insert(data_path="scale", frame=frame)

        for fc in action.fcurves:
            for kp in fc.keyframe_points:
                kp.interpolation = "BEZIER"
            fc.update()

        bpy.context.scene.frame_set(1)
        if out_blend:
            os.makedirs(os.path.dirname(out_blend), exist_ok=True)
            bpy.ops.wm.save_as_mainfile(filepath=out_blend)

        os.makedirs(os.path.dirname(out_fbx), exist_ok=True)
        bpy.ops.object.select_all(action="DESELECT")
        self.arm.select_set(True)
        for o in bpy.data.objects:
            if o.type == "MESH":
                o.select_set(True)
        bpy.context.view_layer.objects.active = self.arm
        bpy.ops.export_scene.fbx(
            filepath=out_fbx,
            use_selection=True,
            object_types={"ARMATURE", "MESH"},
            bake_anim=True,
            bake_anim_use_all_actions=False,
            bake_anim_use_nla_strips=False,
            bake_anim_force_startend_keying=True,
            add_leaf_bones=False,
            apply_scale_options="FBX_SCALE_ALL",
        )
        print("EXPORTED", out_fbx)

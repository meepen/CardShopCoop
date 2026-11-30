import math
import os
import sys
from mathutils import Vector, Quaternion

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from crouch_rig import CustomerRig

src = os.environ.get(
    "CARDSHOP_CUSTOMER_FBX",
    r"C:\Users\meep\AppData\Local\Temp\cardshop-crouch-unity\Assets\Customer\Male_Combined_HPOptimized.fbx",
)
out_blend = os.environ.get(
    "CARDSHOP_OUT_BLEND",
    r"C:\Users\meep\AppData\Local\Temp\customer-crouch-walk.blend",
)
out_fbx = os.environ.get(
    "CARDSHOP_OUT_FBX",
    r"C:\Users\meep\AppData\Local\Temp\CustomerCrouchWalk.fbx",
)
frames = 36
fps = 30

rig = CustomerRig(src)
left_side = rig.left_side
v_toetip_from_ball = Vector((0.0, -0.085, -0.021))


def smoothstep(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def sample_curve(u, keys):
    u = max(0.0, min(1.0, u))
    for i in range(len(keys) - 1):
        u0, v0 = keys[i]
        u1, v1 = keys[i + 1]
        if u <= u1:
            t = smoothstep((u - u0) / (u1 - u0))
            return v0 + (v1 - v0) * t
    return keys[-1][1]


def compute_shin_back_deg(knee, ankle):
    shin = ankle - knee
    return math.degrees(math.atan2(shin.y, max(0.01, -shin.z)))


def place_walk_foot(side, u):
    """
    Anatomically-constrained reverse-foot gait solver:
    - Keeps internal ankle dorsiflexion <= 29 deg across every stance and swing frame.
    - Stance (u in [0.00, 0.58]): constant-velocity sweep with Achilles heel-peel around the
      anchored ball so toes stay flat on Z=0.
    - Swing (u in (0.58, 1.00]): foot hangs naturally off the shin with toe-tip floor clearance.
    """
    s = left_side if side == "l" else -left_side
    upper, lower, foot, ball = (
        ("thigh_l", "calf_l", "foot_l", "ball_l")
        if side == "l"
        else ("thigh_r", "calf_r", "foot_r", "ball_r")
    )

    stance_end = 0.58
    front_ball_y = -0.28
    back_ball_y = 0.14
    foot_x = s * 0.140
    toe_out_deg = s * 8.0
    q_yaw = Quaternion((0, 0, 1), math.radians(toe_out_deg))

    if u <= stance_end:
        st = u / stance_end
        ball_y = front_ball_y + (back_ball_y - front_ball_y) * st
        lift_z = 0.0
        pitch_deg = sample_curve(
            u,
            (
                (0.00, -4.5),  # soft midfoot/heel contact
                (0.10, 0.0),  # flat weight acceptance
                (0.28, 0.0),  # flat mid-stance
                (0.45, 20.0),  # gentle heel rise
                (0.58, 42.0),  # soft push-off on ball
            ),
        )
        swing_target_dorsi = None
    else:
        sw = (u - stance_end) / (1.0 - stance_end)
        sw_pos = 0.5 * (1.0 - math.cos(math.pi * (sw ** 0.94)))
        ball_y = back_ball_y + (front_ball_y - back_ball_y) * sw_pos
        lift_z = 0.085 * (math.sin(math.pi * sw) ** 0.85)
        pitch_deg = 34.0
        swing_target_dorsi = sample_curve(
            sw,
            (
                (0.00, 18.0),  # smooth handoff from push-off
                (0.22, -4.0),  # toes hang loosely down after toe-off
                (0.52, 6.0),  # relaxed neutral swing
                (0.80, 16.0),  # gentle leveling before touchdown
                (1.00, 22.0),  # smooth handoff into soft landing
            ),
        )

    toe_ground_blend = sample_curve(
        u,
        (
            (0.00, 0.0),
            (0.24, 0.0),
            (0.30, 1.0),
            (0.58, 1.0),
            (0.70, 0.15),
            (0.82, 0.0),
            (1.00, 0.0),
        ),
    )

    knee_world = Vector()
    ankle_world = Vector()
    for _ in range(3):
        q_pitch = Quaternion((1, 0, 0), math.radians(pitch_deg))
        q_foot_delta = q_yaw @ q_pitch

        if u <= stance_end and pitch_deg < 0.0:
            flat_ankle = Vector((foot_x, ball_y, rig.ball_rest_z)) - (
                q_yaw @ rig.v_ball_from_ankle[side]
            )
            heel_world = flat_ankle + (q_yaw @ rig.v_heel_from_ankle[side])
            heel_world.z = 0.003
            ankle_world = heel_world - (q_foot_delta @ rig.v_heel_from_ankle[side])
        else:
            ball_world = Vector((foot_x, ball_y, rig.ball_rest_z + lift_z))
            if u > stance_end:
                ball_pitch_tmp = pitch_deg * (1.0 - toe_ground_blend)
                q_ball_tmp = q_yaw @ Quaternion((1, 0, 0), math.radians(ball_pitch_tmp))
                toe_tip_z = ball_world.z + (q_ball_tmp @ v_toetip_from_ball).z
                if toe_tip_z < 0.016:
                    ball_world.z += 0.016 - toe_tip_z
            ankle_world = ball_world - (q_foot_delta @ rig.v_ball_from_ankle[side])

        knee_pole = Vector((
            s * 0.172,
            min(-0.34, ball_y - 0.28),
            0.49 + 0.05 * (lift_z / 0.085),
        ))
        knee_world = rig.solve_two_bone(upper, lower, foot, ankle_world, knee_pole)
        shin_deg = compute_shin_back_deg(knee_world, ankle_world)

        if u <= stance_end:
            min_pitch = shin_deg - 29.0
            if pitch_deg < min_pitch:
                pitch_deg = min(52.0, min_pitch)
        else:
            pitch_deg = max(-8.0, min(62.0, shin_deg - swing_target_dorsi))

    q_foot_delta = q_yaw @ Quaternion((1, 0, 0), math.radians(pitch_deg))
    rig.set_world_rot(foot, q_foot_delta @ rig.rest_world_q[foot])

    ball_pitch_deg = 0.0 if (u <= stance_end and pitch_deg > 0.5) else pitch_deg * (1.0 - toe_ground_blend)
    q_ball_delta = q_yaw @ Quaternion((1, 0, 0), math.radians(ball_pitch_deg))
    rig.set_world_rot(ball, q_ball_delta @ rig.rest_world_q[ball])
    return knee_world, ankle_world


def apply_pose(phase):
    rig.reset_pose()

    weight_left = math.sin(phase)
    left_fwd = math.cos(phase)
    bob = -math.sin(2.0 * phase)

    # 1. Pelvis: relaxed everyday shop crouch walk matching idle height & lean.
    pelvis_pos = Vector((
        left_side * 0.038 * weight_left,
        0.070 + 0.007 * math.cos(2.0 * phase),
        0.665 + 0.016 * bob,
    ))
    pelvis_q = (
        Quaternion((0, 0, 1), math.radians(left_side * -5.0 * left_fwd))
        @ Quaternion((0, 1, 0), math.radians(left_side * -2.0 * weight_left))
        @ Quaternion((1, 0, 0), math.radians(17.5 - 0.8 * bob))
    )
    rig.set_pelvis_world(pelvis_pos, pelvis_q)

    # 2. Spine: smooth forward crouch curve + gentle natural counter-yaw.
    for bn, pitch_d, yaw_d, roll_d in (
        ("spine_01", 9.0 + 0.4 * bob, 2.0 * left_fwd, 0.7 * weight_left),
        ("spine_02", 8.0 + 0.5 * bob, 2.4 * left_fwd, 0.7 * weight_left),
        ("spine_03", 3.5 + 0.4 * bob, 2.2 * left_fwd, 0.5 * weight_left),
    ):
        q_sp = (
            Quaternion((0, 0, 1), math.radians(left_side * yaw_d))
            @ Quaternion((0, 1, 0), math.radians(left_side * roll_d))
            @ Quaternion((1, 0, 0), math.radians(pitch_d))
        )
        rig.add_world_rot(bn, q_sp)

    # 3. Neck & Head: steady forward gaze compensating for torso bob and twist.
    rig.add_world_rot("neck_01", Quaternion((1, 0, 0), math.radians(-12.0)))
    head_q = Quaternion(
        (0, 0, 1), math.radians(left_side * -0.8 * left_fwd)
    ) @ Quaternion((1, 0, 0), math.radians(4.5 - 0.6 * bob))
    rig.set_world_rot("head", head_q @ rig.rest_world_q["head"])

    # 4. Clavicles: relaxed shoulder drop + subtle balance sway.
    rig.add_world_rot(
        "clavicle_l",
        Quaternion((0, 1, 0), math.radians(left_side * 7.5))
        @ Quaternion((0, 0, 1), math.radians(left_side * (-4.5 + 1.8 * left_fwd))),
    )
    rig.add_world_rot(
        "clavicle_r",
        Quaternion((0, 1, 0), math.radians(left_side * -7.5))
        @ Quaternion((0, 0, 1), math.radians(left_side * (4.5 + 1.8 * left_fwd))),
    )

    # 5. Legs: anatomically-constrained reverse-foot gait solver.
    u_l = (phase % (2.0 * math.pi)) / (2.0 * math.pi)
    u_r = ((phase + math.pi) % (2.0 * math.pi)) / (2.0 * math.pi)
    place_walk_foot("l", u_l)
    place_walk_foot("r", u_r)

    # 6. Arms: relaxed low-hanging everyday arms clearing outer thighs/pants with soft balance sway.
    for side in ("l", "r"):
        s = left_side if side == "l" else -left_side
        lag_fwd = -math.cos(phase - 0.18) if side == "l" else math.cos(phase - 0.18)

        hand_x = s * (0.304 - 0.008 * lag_fwd) + left_side * 0.024 * weight_left
        hand_y = -0.100 - 0.075 * lag_fwd
        hand_z = 0.610 + 0.018 * (lag_fwd * lag_fwd) + 0.014 * lag_fwd + 0.012 * bob

        elbow_pole = Vector((
            s * 0.36 + left_side * 0.02 * weight_left,
            0.28 - 0.04 * lag_fwd,
            0.73 + 0.015 * bob,
        ))
        rig.solve_two_bone(
            "upperarm_" + side,
            "lowerarm_" + side,
            "hand_" + side,
            Vector((hand_x, hand_y, hand_z)),
            elbow_pole,
        )

        rig.orient_hand_world(
            "hand_" + side,
            finger_dir_world=Vector((0.0, -0.50 - 0.08 * lag_fwd, -0.86 + 0.08 * lag_fwd)),
            palm_normal_world=Vector((-s * 0.90, 0.12, -0.42)),
            side=side,
        )
        rig.curl_fingers_relaxed(side, 0.95)


rig.bake_and_export("CoopCustomerCrouchWalk", frames, fps, apply_pose, out_fbx, out_blend)

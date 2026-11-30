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
    r"C:\Users\meep\AppData\Local\Temp\customer-crouch-idle.blend",
)
out_fbx = os.environ.get(
    "CARDSHOP_OUT_FBX",
    r"C:\Users\meep\AppData\Local\Temp\CustomerCrouchIdle.fbx",
)
frames = 60
fps = 30

rig = CustomerRig(src)
left_side = rig.left_side


def place_foot_reverse(side, ball_xy, yaw_deg, heel_pitch_deg, knee_pole_world):
    """Reverse-foot solver: anchors the ball + toes flat on the floor while pivoting the heel."""
    upper, lower, foot, ball = (
        ("thigh_l", "calf_l", "foot_l", "ball_l")
        if side == "l"
        else ("thigh_r", "calf_r", "foot_r", "ball_r")
    )
    q_yaw = Quaternion((0, 0, 1), math.radians(yaw_deg))
    q_pitch = Quaternion((1, 0, 0), math.radians(heel_pitch_deg))
    q_foot_delta = q_yaw @ q_pitch

    ball_world = Vector((ball_xy[0], ball_xy[1], rig.ball_rest_z))
    ankle_world = ball_world - (q_foot_delta @ rig.v_ball_from_ankle[side])

    knee_world = rig.solve_two_bone(upper, lower, foot, ankle_world, knee_pole_world)
    rig.set_world_rot(foot, q_foot_delta @ rig.rest_world_q[foot])
    rig.set_world_rot(ball, q_yaw @ rig.rest_world_q[ball])
    return knee_world, ankle_world


def apply_pose(phase):
    rig.reset_pose()

    breath = 0.5 - 0.5 * math.cos(phase)  # 0 -> 1 -> 0 smooth breathing cycle
    sway = math.sin(phase - 0.65)  # phase-offset micro weight shift
    micro_bob = math.sin(phase * 2.0 + 0.4)

    # 1. Pelvis: grounded athletic crouch (Z=0.655m) keeping front flat ankle <= 29 deg dorsiflexion.
    pelvis_pos = Vector((
        left_side * (0.020 + 0.007 * sway),
        0.085 - 0.004 * breath,
        0.655 + 0.006 * breath + 0.002 * micro_bob,
    ))
    pelvis_q = (
        Quaternion((0, 0, 1), math.radians(left_side * (-7.0 + 0.9 * sway)))
        @ Quaternion((0, 1, 0), math.radians(left_side * (1.2 + 0.7 * sway)))
        @ Quaternion((1, 0, 0), math.radians(17.5 - 0.5 * breath))
    )
    rig.set_pelvis_world(pelvis_pos, pelvis_q)

    # 2. Spine: smooth forward athletic curve in world space + subtle breathing expansion.
    for bn, deg in (
        ("spine_01", 9.5 - 0.5 * breath),
        ("spine_02", 8.5 - 0.9 * breath),
        ("spine_03", 4.0 - 1.2 * breath),
    ):
        q_sp = Quaternion(
            (0, 0, 1), math.radians(left_side * (2.0 - 0.25 * sway))
        ) @ Quaternion((1, 0, 0), math.radians(deg))
        rig.add_world_rot(bn, q_sp)

    # 3. Neck & Head: clean natural line with calm forward/shelf-level gaze.
    rig.add_world_rot("neck_01", Quaternion((1, 0, 0), math.radians(-12.5 + 0.7 * breath)))
    head_q = Quaternion(
        (0, 0, 1), math.radians(left_side * 1.2 * sway)
    ) @ Quaternion((1, 0, 0), math.radians(4.5 + 0.5 * breath))
    rig.set_world_rot("head", head_q @ rig.rest_world_q["head"])

    # 4. Clavicles: relaxed shoulder drop + slight forward drape, subtle inhale rise.
    rig.add_world_rot(
        "clavicle_l",
        Quaternion((0, 1, 0), math.radians(left_side * (7.0 - 1.5 * breath)))
        @ Quaternion((0, 0, 1), math.radians(left_side * -5.0)),
    )
    rig.add_world_rot(
        "clavicle_r",
        Quaternion((0, 1, 0), math.radians(left_side * (-7.0 + 1.5 * breath)))
        @ Quaternion((0, 0, 1), math.radians(left_side * 5.0)),
    )

    # 5. Staggered feet: front-left flat on floor, back-right on ball with toes flat.
    l_knee, _ = place_foot_reverse(
        side="l",
        ball_xy=(left_side * 0.138, -0.255),
        yaw_deg=left_side * 9.0,
        heel_pitch_deg=0.0,
        knee_pole_world=Vector((left_side * 0.175, -0.55, 0.52)),
    )
    r_knee, _ = place_foot_reverse(
        side="r",
        ball_xy=(-left_side * 0.155, 0.065),
        yaw_deg=-left_side * 11.0,
        heel_pitch_deg=40.0,
        knee_pole_world=Vector((-left_side * 0.185, -0.35, 0.40)),
    )

    # 6. Asymmetric relaxed arms with bent elbows: left rests cleanly ABOVE the front thigh
    # (leaving ~2 cm bare-mesh clearance for pants/body variation), right hangs outside right thigh.
    l_hand_target = Vector((
        l_knee.x + left_side * 0.015,
        l_knee.y + 0.068,
        l_knee.z + 0.162 + 0.002 * breath,
    ))
    rig.solve_two_bone(
        "upperarm_l",
        "lowerarm_l",
        "hand_l",
        l_hand_target,
        Vector((l_knee.x + left_side * 0.30, 0.28, 0.82)),
    )
    rig.orient_hand_world(
        "hand_l",
        finger_dir_world=Vector((-left_side * 0.06, -0.96, -0.27)),
        palm_normal_world=Vector((-left_side * 0.12, 0.24, -0.96)),
        side="l",
    )

    r_hand_target = Vector((
        r_knee.x - left_side * 0.120,
        r_knee.y + 0.120,
        r_knee.z + 0.215 + 0.004 * breath,
    ))
    rig.solve_two_bone(
        "upperarm_r",
        "lowerarm_r",
        "hand_r",
        r_hand_target,
        Vector((-left_side * 0.38, 0.36, 0.80)),
    )
    rig.orient_hand_world(
        "hand_r",
        finger_dir_world=Vector((0.0, -0.62, -0.78)),
        palm_normal_world=Vector((left_side * 0.90, 0.15, -0.40)),
        side="r",
    )

    # 7. Relaxed anatomical finger curl (softer on resting left hand so fingertips stay over thigh).
    rig.curl_fingers_relaxed("l", 0.65)
    rig.curl_fingers_relaxed("r", 1.0)


rig.bake_and_export("CoopCustomerCrouchIdle", frames, fps, apply_pose, out_fbx, out_blend)

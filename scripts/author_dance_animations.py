"""
Blender 5.3 AIST++ Real Human Multi-Phrase Dance Authoring Script (scripts/author_dance_animations.py).

Retargets curated AIST++ v1.0 60 FPS real human SMPL dance mocap (`tools/mocap/aist_curated/*.npz`)
onto `shiba_miyuki.vrm`'s exact armature via `scripts/aist_dance_retarget.py` and
`scripts/anime_motion_core.py`, producing 3 non-repetitive multi-phrase looping dance routines
(24-32s @ 120 BPM, 30 fps -> upsampled to 60+ fps at runtime by Cubic Squad + Monotone Hermite):

  1. Dance_Cozy_Pop_Groove   (24.0s, 3 AIST++ phrases: Lock + Pop + LA Style Hip-Hop)
  2. Dance_Crystal_Idol_Step (32.0s, 4 AIST++ phrases: Waacking + real 360-deg runway turn)
  3. Dance_Mellow_Sway       (24.0s, 3 AIST++ phrases: Street Jazz + compact melodic groove)

Exports:
    - unity-miyuki-desktop/Assets/Models/miyuki_dance_animations.glb
    - unity-miyuki-studio/Assets/Models/miyuki_dance_animations.glb
    - renders/dance_anim_metrics.json

Usage:
    blender --background --python scripts/author_dance_animations.py
"""

from __future__ import annotations

import math
import sys
from pathlib import Path
from typing import Any, Dict, Optional

import bpy
import numpy as np
from mathutils import Matrix, Quaternion, Vector

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

import aist_dance_retarget as adr  # noqa: E402
import anime_motion_core as core  # noqa: E402
import desk_constants as dc  # noqa: E402


REPO_ROOT = SCRIPT_DIR.parent
VRM_PATH = REPO_ROOT / "shiba_miyuki.vrm"
OUT_PATHS = [
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models" / "miyuki_dance_animations.glb",
    REPO_ROOT / "unity-miyuki-studio" / "Assets" / "Models" / "miyuki_dance_animations.glb",
]
METRICS_PATH = REPO_ROOT / "renders" / "dance_anim_metrics.json"

FPS = 30.0
BPM = 120.0
REST_ANKLE_Y = dc.REST_ANKLE_Y

# Upper-body & spine SMPL joints retargeted via exact canonical T-pose world-delta propagation
# (legs are driven by exact 2-bone Foot-Lock IK below for zero floor sink & zero skating)
UPPER_BODY_CHAIN = (
    (0, "J_Bip_C_Hips"),
    (3, "J_Bip_C_Spine"),
    (6, "J_Bip_C_Chest"),
    (9, "J_Bip_C_UpperChest"),
    (12, "J_Bip_C_Neck"),
    (15, "J_Bip_C_Head"),
    (13, "J_Bip_L_Shoulder"),
    (16, "J_Bip_L_UpperArm"),
    (18, "J_Bip_L_LowerArm"),
    (20, "J_Bip_L_Hand"),
    (14, "J_Bip_R_Shoulder"),
    (17, "J_Bip_R_UpperArm"),
    (19, "J_Bip_R_LowerArm"),
    (21, "J_Bip_R_Hand"),
)

# Secondary spring params: preserve 100% of real AIST++ spine/head/shoulder dynamics while
# adding silky dancer wrist follow-through on L/R Hand (COCO-17 stops at wrists).
AIST_SECONDARY_PARAMS = {
    "J_Bip_C_Spine": (4.0, 1.0, 0.0, 0.0),
    "J_Bip_C_Chest": (4.0, 1.0, 0.0, 0.0),
    "J_Bip_C_Neck": (4.0, 1.0, 0.0, 0.0),
    "J_Bip_C_Head": (4.0, 1.0, 0.0, 0.0),
    "J_Bip_L_Shoulder": (4.0, 1.0, 0.0, 0.0),
    "J_Bip_R_Shoulder": (4.0, 1.0, 0.0, 0.0),
    "J_Bip_L_Hand": (3.2, 0.72, 0.35, 9.0),
    "J_Bip_R_Hand": (3.2, 0.72, 0.35, 9.0),
}

FINGER_PRESETS_BY_STYLE: Dict[str, Dict[str, str]] = {
    "cozy_pop": {
        "left_low": "heart_curl",
        "left_high": "idol_open",
        "left_accent": "peace",
        "right_low": "skirt_poise",
        "right_high": "idol_open",
    },
    "crystal_idol": {
        "left_low": "heart_curl",
        "left_high": "idol_open",
        "left_accent": "peace",
        "right_low": "delicate_point",
        "right_high": "idol_open",
    },
    "mellow_sway": {
        "left_low": "idol_open",
        "left_high": "delicate_point",
        "left_accent": "heart_curl",
        "right_low": "idol_open",
        "right_high": "heart_curl",
    },
}

_SOLVED_CACHE: Dict[str, Dict[str, Any]] = {}


def _get_solved_routine(clip_name: str) -> Dict[str, Any]:
    if clip_name not in _SOLVED_CACHE:
        _SOLVED_CACHE[clip_name] = adr.stitch_aist_phrases(clip_name)
    return _SOLVED_CACHE[clip_name]


def _quat_np_to_bl(q_np: np.ndarray) -> Quaternion:
    return Quaternion((float(q_np[0]), float(q_np[1]), float(q_np[2]), float(q_np[3]))).normalized()


def _vec_np_to_bl(v_np: np.ndarray) -> Vector:
    return Vector((float(v_np[0]), float(v_np[1]), float(v_np[2])))


def _sample_frame_index(t: float, duration: float, n_frames: int) -> Tuple[int, int, float]:
    if n_frames <= 1 or duration <= 1e-6:
        return 0, 0, 0.0
    u_frame = max(0.0, min(float(n_frames - 1), (t / duration) * (n_frames - 1)))
    k0 = int(math.floor(u_frame))
    k1 = min(n_frames - 1, k0 + 1)
    frac = u_frame - k0
    return k0, k1, frac


def _lerp_vec(arr: np.ndarray, k0: int, k1: int, frac: float) -> Vector:
    if k0 == k1 or frac <= 1e-6:
        return _vec_np_to_bl(arr[k0])
    v = arr[k0] * (1.0 - frac) + arr[k1] * frac
    return _vec_np_to_bl(v)


def _slerp_quat(arr: np.ndarray, k0: int, k1: int, frac: float) -> Quaternion:
    q0 = _quat_np_to_bl(arr[k0])
    if k0 == k1 or frac <= 1e-6:
        return q0
    q1 = _quat_np_to_bl(arr[k1])
    if q0.dot(q1) < 0.0:
        q1 = -q1
    return q0.slerp(q1, frac).normalized()


def _apply_aist_pose_at_time(arm, clip_name: str, t: float, duration: float, spec: Dict[str, Any]):
    solved = _get_solved_routine(clip_name)
    quats_bl = solved["quats_blender"]  # (N, 22, 4) wxyz
    n_frames = len(quats_bl)
    k0, k1, frac = _sample_frame_index(t, duration, n_frames)

    # 1. Propagate exact SMPL-to-Blender world-space rotations across Hips -> Spine -> Head -> Arms
    world_delta_q: Dict[int, Quaternion] = {}
    hips_off_u = _lerp_vec(solved["hips_offset_u"], k0, k1, frac)
    hips_bone = arm.data.bones["J_Bip_C_Hips"]
    pb_hips = arm.pose.bones["J_Bip_C_Hips"]
    pb_hips.location = hips_bone.matrix_local.to_3x3().inverted() @ core.u2b_pos(hips_off_u)

    for j_idx, bn in UPPER_BODY_CHAIN:
        q_local_b = _slerp_quat(quats_bl[:, j_idx], k0, k1, frac)
        p_idx = adr.SMPL_PARENTS[j_idx]
        if p_idx < 0:
            q_world_b = q_local_b
        else:
            q_world_b = (world_delta_q[p_idx] @ q_local_b).normalized()
        world_delta_q[j_idx] = q_world_b

        bone = arm.data.bones.get(bn)
        if bone is None:
            continue
        desired_world3 = q_world_b.to_matrix() @ bone.matrix_local.to_3x3()
        core.set_pose_bone_world_rot(arm, bn, desired_world3)
        core._sync_view_layer(arm)

    # 2. Exact 2-bone Foot-Lock Leg IK (floor-grounded, zero stance skating, spin-safe knee poles, dancer toe point)
    l_ankle_u = _lerp_vec(solved["l_ankle_u"], k0, k1, frac)
    r_ankle_u = _lerp_vec(solved["r_ankle_u"], k0, k1, frac)
    l_foot_fwd_u = _lerp_vec(solved["l_foot_fwd_u"], k0, k1, frac).normalized()
    r_foot_fwd_u = _lerp_vec(solved["r_foot_fwd_u"], k0, k1, frac).normalized()
    l_knee_pole_u = _lerp_vec(solved["l_knee_pole_u"], k0, k1, frac)
    r_knee_pole_u = _lerp_vec(solved["r_knee_pole_u"], k0, k1, frac)
    l_toe = float(solved["l_toe_pitch_deg"][k0] * (1.0 - frac) + solved["l_toe_pitch_deg"][k1] * frac)
    r_toe = float(solved["r_toe_pitch_deg"][k0] * (1.0 - frac) + solved["r_toe_pitch_deg"][k1] * frac)

    core.solve_leg_ik_world(
        arm,
        is_right=False,
        ankle_target_u=l_ankle_u,
        foot_forward_u=l_foot_fwd_u,
        knee_pole_u=l_knee_pole_u,
        rest_ankle_y=REST_ANKLE_Y,
        toe_pitch_deg=l_toe,
    )
    core.solve_leg_ik_world(
        arm,
        is_right=True,
        ankle_target_u=r_ankle_u,
        foot_forward_u=r_foot_fwd_u,
        knee_pole_u=r_knee_pole_u,
        rest_ankle_y=REST_ANKLE_Y,
        toe_pitch_deg=r_toe,
    )

    # 3. C1-smooth minimal-rotation FK pleated-skirt & torso wrist clearance
    # Rotates UpperArm smoothly outward around shoulder without touching clavicle or altering arm twist!
    # Gated by shoulder-to-wrist reach (`arm_ext_w`) so tucked elbows never suffer abrupt UpperArm snaps.
    for delta_key, up_bn, hand_bn in (
        ("l_wrist_clear_delta_u", "J_Bip_L_UpperArm", "J_Bip_L_Hand"),
        ("r_wrist_clear_delta_u", "J_Bip_R_UpperArm", "J_Bip_R_Hand"),
    ):
        clear_delta_u = _lerp_vec(solved[delta_key], k0, k1, frac)
        if clear_delta_u.length > 1e-4:
            pb_up = arm.pose.bones[up_bn]
            pb_h = arm.pose.bones[hand_bn]
            s_b = pb_up.head.copy()
            w_b = pb_h.head.copy()
            cur_v = w_b - s_b
            arm_ext_w = core.smooth_step_range(cur_v.length, 0.14, 0.28)
            tgt_v = cur_v + core.u2b_pos(clear_delta_u) * arm_ext_w
            if arm_ext_w > 1e-4 and cur_v.length > 0.08 and tgt_v.length > 0.08:
                q_swing = cur_v.normalized().rotation_difference(tgt_v.normalized()).normalized()
                # Cap deflection gently to <= 22 deg so silhouette stays faithful to AIST++
                max_ang = math.radians(22.0) * arm_ext_w
                if q_swing.angle > max_ang and q_swing.angle > 1e-5:
                    q_swing = Quaternion(q_swing.axis, max_ang)
                desired_up3 = q_swing.to_matrix() @ pb_up.matrix.to_3x3()
                core.set_pose_bone_world_rot(arm, up_bn, desired_up3)
                core._sync_view_layer(arm)

    # 4. Subtle feminine idol wrist extension poise + dynamic cascading 30-finger choreography
    # Uses pre-smoothed periodic elevation envelopes so fingers never trigger abrupt C0 dead-stops.
    l_high = float(solved["l_hand_elev"][k0] * (1.0 - frac) + solved["l_hand_elev"][k1] * frac)
    r_high = float(solved["r_hand_elev"][k0] * (1.0 - frac) + solved["r_hand_elev"][k1] * frac)

    # Slight dancer wrist extension (10..18 deg) so hands never look stiffly fused to forearms
    for side, is_r, elev in (("L", False, l_high), ("R", True, r_high)):
        pb_h = arm.pose.bones[f"J_Bip_{side}_Hand"]
        sign = 1.0 if is_r else -1.0
        ext_rad = math.radians(8.0 + 10.0 * elev)
        # Local wrist bend backward (dorsiflexion) + tiny artistic tilt
        q_poise = Quaternion(Vector((0.0, 0.0, 1.0)), sign * ext_rad * 0.55) @ Quaternion(Vector((1.0, 0.0, 0.0)), ext_rad * 0.45)
        pb_h.rotation_quaternion = (pb_h.rotation_quaternion @ q_poise).normalized()

    fp = FINGER_PRESETS_BY_STYLE.get(solved["finger_style"], FINGER_PRESETS_BY_STYLE["cozy_pop"])
    p = (t / duration) if duration > 1e-6 else 0.0
    # Smooth periodic beat ripple (integer cycles across full duration so loop seam is exact!)
    cycles = max(2, int(round(duration / 4.0)))
    ripple = 2.0 * math.pi * cycles * p
    accent_w = core.envelope(p, 0.34, 0.38, 0.44, 0.48) + core.envelope(p, 0.82, 0.86, 0.92, 0.96)
    accent_w = min(1.0, accent_w)

    core.set_cascading_finger_curls(
        arm,
        False,
        preset=fp["left_low"],
        preset_b=fp["left_high"],
        blend_b=l_high,
        preset_c=fp["left_accent"],
        blend_c=accent_w * 0.75,
        ripple_phase=ripple,
        ripple_amp=0.085 * (1.0 - 0.65 * accent_w),
    )
    core.set_cascading_finger_curls(
        arm,
        True,
        preset=fp["right_low"],
        preset_b=fp["right_high"],
        blend_b=r_high,
        ripple_phase=ripple + 1.15,
        ripple_amp=0.090,
    )


# ---------------------------------------------------------------------------
# Metrics, Verification Hooks & Clip Registry
# ---------------------------------------------------------------------------

def measure_dance_metrics(arm) -> dict:
    hips = arm.pose.bones["J_Bip_C_Hips"]
    head = arm.pose.bones["J_Bip_C_Head"]
    l_hand = arm.pose.bones["J_Bip_L_Hand"]
    r_hand = arm.pose.bones["J_Bip_R_Hand"]
    l_foot = arm.pose.bones["J_Bip_L_Foot"]
    r_foot = arm.pose.bones["J_Bip_R_Foot"]

    def vec_u(v):
        u = core.b2u_pos(v)
        return [round(u.x, 4), round(u.y, 4), round(u.z, 4)]

    fwd_b = hips.matrix.to_3x3() @ Vector((0.0, 0.0, -1.0))
    fwd_u = core.b2u_dir(fwd_b)
    hips_yaw_deg = math.degrees(math.atan2(fwd_u.x, fwd_u.z))

    return {
        "hips_u": vec_u(hips.head),
        "head_u": vec_u(head.head),
        "left_hand_u": vec_u(l_hand.head),
        "right_hand_u": vec_u(r_hand.head),
        "left_foot_u": vec_u(l_foot.head),
        "right_foot_u": vec_u(r_foot.head),
        "hips_yaw_deg": round(hips_yaw_deg, 2),
    }


def _quat_shortest_angle_deg(q0: Quaternion, q1: Quaternion) -> float:
    """Shortest-arc 3D orientation difference in [0, 180] deg (double-cover safe: q == -q)."""
    dot = abs(float(q0.normalized().dot(q1.normalized())))
    return math.degrees(2.0 * math.acos(min(1.0, max(0.0, dot))))


def _on_dance_frame(arm, k: int, t: float, frame_count: int, spec: Dict[str, Any], state: Dict[str, Any]):
    m = measure_dance_metrics(arm)
    state["min_l_foot_y"] = min(state.get("min_l_foot_y", 99.0), m["left_foot_u"][1])
    state["min_r_foot_y"] = min(state.get("min_r_foot_y", 99.0), m["right_foot_u"][1])
    state["max_l_foot_y"] = max(state.get("max_l_foot_y", -99.0), m["left_foot_u"][1])
    state["max_r_foot_y"] = max(state.get("max_r_foot_y", -99.0), m["right_foot_u"][1])

    min_foot_y = min(m["left_foot_u"][1], m["right_foot_u"][1])
    state["max_min_foot_y"] = max(state.get("max_min_foot_y", -99.0), min_foot_y)
    if min_foot_y > REST_ANKLE_Y + 0.030:
        state["floating_over_3cm_frames"] = state.get("floating_over_3cm_frames", 0) + 1

    # Upright torso & eye-visible head world orientation checks (relative to neutral rest pose)
    uc_bn = "J_Bip_C_UpperChest" if "J_Bip_C_UpperChest" in arm.pose.bones else "J_Bip_C_Chest"
    uc_delta_b = arm.pose.bones[uc_bn].matrix.to_3x3() @ arm.data.bones[uc_bn].matrix_local.to_3x3().inverted()
    uc_up_u = core.b2u_dir(uc_delta_b @ Vector((0.0, 0.0, 1.0))).normalized()
    chest_tilt_deg = math.degrees(math.acos(max(-1.0, min(1.0, float(uc_up_u.y)))))
    state["max_chest_tilt_deg"] = max(state.get("max_chest_tilt_deg", 0.0), chest_tilt_deg)

    head_delta_b = arm.pose.bones["J_Bip_C_Head"].matrix.to_3x3() @ arm.data.bones["J_Bip_C_Head"].matrix_local.to_3x3().inverted()
    head_fwd_u = core.b2u_dir(head_delta_b @ Vector((0.0, -1.0, 0.0))).normalized()
    head_down_deg = math.degrees(math.asin(max(-1.0, min(1.0, float(-head_fwd_u.y)))))
    state["max_head_down_deg"] = max(state.get("max_head_down_deg", -90.0), head_down_deg)

    id_q = Quaternion((1.0, 0.0, 0.0, 0.0))
    for elb_bn in ("J_Bip_L_LowerArm", "J_Bip_R_LowerArm"):
        elb_ang = _quat_shortest_angle_deg(id_q, arm.pose.bones[elb_bn].rotation_quaternion)
        state["max_elbow_rest_deg"] = max(state.get("max_elbow_rest_deg", 0.0), elb_ang)

    hips_q = arm.pose.bones["J_Bip_C_Hips"].rotation_quaternion.copy()
    if k == 0:
        state["first_hips_q"] = hips_q.copy()
    prev_hips_q = state.get("prev_hips_q")
    if prev_hips_q is not None:
        step_deg = _quat_shortest_angle_deg(prev_hips_q, hips_q)
        state["max_hip_rot_step_deg"] = max(state.get("max_hip_rot_step_deg", 0.0), step_deg)
    state["prev_hips_q"] = hips_q
    state["last_hips_q"] = hips_q

    solved = _get_solved_routine(str(spec["name"]))
    k_clamped = min(len(solved["l_stance_mask"]) - 1, k)
    is_l_stance = bool(solved["l_stance_mask"][k_clamped])
    is_r_stance = bool(solved["r_stance_mask"][k_clamped])
    cur_l_xz = (m["left_foot_u"][0], m["left_foot_u"][2])
    cur_r_xz = (m["right_foot_u"][0], m["right_foot_u"][2])
    if is_l_stance and state.get("prev_l_stance", False) and state.get("prev_l_xz") is not None:
        slide = math.hypot(cur_l_xz[0] - state["prev_l_xz"][0], cur_l_xz[1] - state["prev_l_xz"][1])
        state["max_stance_slide_m"] = max(state.get("max_stance_slide_m", 0.0), slide)
    if is_r_stance and state.get("prev_r_stance", False) and state.get("prev_r_xz") is not None:
        slide = math.hypot(cur_r_xz[0] - state["prev_r_xz"][0], cur_r_xz[1] - state["prev_r_xz"][1])
        state["max_stance_slide_m"] = max(state.get("max_stance_slide_m", 0.0), slide)
    state["prev_l_xz"] = cur_l_xz
    state["prev_r_xz"] = cur_r_xz
    state["prev_l_stance"] = is_l_stance
    state["prev_r_stance"] = is_r_stance

    samples = state.setdefault("samples", [])
    if k in (0, frame_count // 4, frame_count // 2, (3 * frame_count) // 4, frame_count - 1):
        m["t"] = round(t, 3)
        samples.append(m)


def _post_dance_clip(arm, clip_name: str, duration: float, spec: Dict[str, Any], frame_count: int, state: Dict[str, Any]):
    solved = _get_solved_routine(clip_name)
    showcase_t = float(spec["showcase_t"])
    evaluate_dance_pose(arm, clip_name, showcase_t, duration)
    m_show = measure_dance_metrics(arm)
    m_show["t"] = showcase_t
    wrist_asym = abs(m_show["left_hand_u"][1] - m_show["right_hand_u"][1]) + abs(
        abs(m_show["left_hand_u"][0]) - abs(m_show["right_hand_u"][0])
    )
    assert wrist_asym > 0.16, f"{clip_name} showcase t={showcase_t}s wrists too symmetric ({wrist_asym:.3f}): {m_show}"

    min_l_foot_y = state["min_l_foot_y"]
    min_r_foot_y = state["min_r_foot_y"]
    max_l_foot_y = state["max_l_foot_y"]
    max_r_foot_y = state["max_r_foot_y"]
    max_min_foot_y = state.get("max_min_foot_y", REST_ANKLE_Y)
    floating_over_3cm_frac = state.get("floating_over_3cm_frames", 0) / float(max(1, frame_count))
    max_chest_tilt_deg = state.get("max_chest_tilt_deg", 0.0)
    max_head_down_deg = state.get("max_head_down_deg", 0.0)
    max_elbow_rest_deg = state.get("max_elbow_rest_deg", 0.0)
    max_hip_rot_step_deg = state.get("max_hip_rot_step_deg", 0.0)
    max_stance_slide_m = state.get("max_stance_slide_m", 0.0)
    loop_seam_deg = _quat_shortest_angle_deg(state["first_hips_q"], state["last_hips_q"])

    assert min_l_foot_y >= 0.130, f"{clip_name} left foot sunk below floor: {min_l_foot_y}"
    assert min_r_foot_y >= 0.130, f"{clip_name} right foot sunk below floor: {min_r_foot_y}"
    assert floating_over_3cm_frac < 0.05, (
        f"{clip_name} suffered sustained levitation (>3cm above floor on {floating_over_3cm_frac*100:.1f}% of frames, "
        f"maxMinFootY={max_min_foot_y:.4f}m)"
    )
    assert max_chest_tilt_deg < 42.0, f"{clip_name} bent face-down excessively: chestTilt={max_chest_tilt_deg:.1f} deg"
    assert max_head_down_deg < 28.0, f"{clip_name} head pitched too far down (bangs occlusion): {max_head_down_deg:.1f} deg"
    assert max_elbow_rest_deg < 155.0, f"{clip_name} elbow inverted past 155 deg: {max_elbow_rest_deg:.1f} deg"
    assert max_hip_rot_step_deg < 11.8, f"{clip_name} hips suffered abrupt rotation snap: {max_hip_rot_step_deg:.2f} deg/frame"
    assert max_stance_slide_m < 0.008, f"{clip_name} stance foot slid excessively: {max_stance_slide_m:.4f}m"
    assert loop_seam_deg < 1.0, f"{clip_name} loop seam error too high: {loop_seam_deg:.3f} deg"

    extra_checks: Dict[str, Any] = {}
    if clip_name == "Dance_Crystal_Idol_Step":
        evaluate_dance_pose(arm, clip_name, 0.0, duration)
        q0 = arm.pose.bones["J_Bip_C_Hips"].rotation_quaternion.copy()
        evaluate_dance_pose(arm, clip_name, 5.45, duration)
        q_mid = arm.pose.bones["J_Bip_C_Hips"].rotation_quaternion.copy()
        mid_spin_deg = _quat_shortest_angle_deg(q0, q_mid)
        evaluate_dance_pose(arm, clip_name, 16.0, duration)
        q_16 = arm.pose.bones["J_Bip_C_Hips"].rotation_quaternion.copy()
        anchor_16_deg = _quat_shortest_angle_deg(q0, q_16)
        assert mid_spin_deg > 145.0, f"Crystal spin at t=5.45s not facing away: {mid_spin_deg:.1f} deg"
        assert anchor_16_deg < 2.0, f"Crystal t=16.0s phrase anchor drifted: {anchor_16_deg:.2f} deg"
        extra_checks = {
            "mid_spin_545s_angle_deg": round(mid_spin_deg, 2),
            "half_show_16s_anchor_deg": round(anchor_16_deg, 3),
        }

    bpm = float(spec.get("bpm", BPM))
    print(
        f"[DanceAnims-AIST++] Authored '{clip_name}' ({duration:.1f}s @ {bpm:.0f} BPM, {frame_count}f, "
        f"{len(solved['source_sequences'])} AIST++ phrases): "
        f"footY L=[{min_l_foot_y:.3f},{max_l_foot_y:.3f}] R=[{min_r_foot_y:.3f},{max_r_foot_y:.3f}] "
        f"maxHipStep={max_hip_rot_step_deg:.2f}deg stanceSlide={max_stance_slide_m*1000:.2f}mm "
        f"seam={loop_seam_deg:.3f}deg showAsym={wrist_asym:.3f}m div8s={solved['diversity']['mean_8s_repeat_diff_deg']:.1f}deg"
    )
    out = {
        "source": "AIST++ v1.0 Real Human Mocap (CC BY 4.0)",
        "source_sequences": solved["source_sequences"],
        "phrase_labels": solved["phrase_labels"],
        "duration": duration,
        "bpm": bpm,
        "min_left_foot_y_u": round(min_l_foot_y, 4),
        "min_right_foot_y_u": round(min_r_foot_y, 4),
        "max_left_foot_y_u": round(max_l_foot_y, 4),
        "max_right_foot_y_u": round(max_r_foot_y, 4),
        "max_min_foot_y_u": round(max_min_foot_y, 4),
        "floating_over_3cm_frac": round(floating_over_3cm_frac, 4),
        "max_chest_tilt_deg": round(max_chest_tilt_deg, 2),
        "max_head_down_deg": round(max_head_down_deg, 2),
        "max_elbow_rest_deg": round(max_elbow_rest_deg, 2),
        "max_hip_rot_step_deg": round(max_hip_rot_step_deg, 2),
        "max_stance_slide_m": round(max_stance_slide_m, 4),
        "loop_seam_error_deg": round(loop_seam_deg, 4),
        "showcase_wrist_asymmetry_m": round(wrist_asym, 4),
        "pose_diversity": solved["diversity"],
        "showcase_sample": m_show,
        "samples": state.get("samples", []),
    }
    out.update(extra_checks)
    return out


def _make_aist_clip_spec(clip_name: str) -> Dict[str, Any]:
    cfg = adr.BUILT_IN_AIST_ROUTINES[clip_name]
    return {
        "name": clip_name,
        "duration": float(cfg["duration"]),
        "bpm": float(cfg["bpm"]),
        "loop": bool(cfg["loop"]),
        "fps": float(cfg["fps"]),
        "showcase_t": float(cfg["showcase_t"]),
        "contact_windows": {},
        "secondary_params": dict(AIST_SECONDARY_PARAMS),
    }


DANCE_ORDER = (
    "Dance_Cozy_Pop_Groove",
    "Dance_Crystal_Idol_Step",
    "Dance_Mellow_Sway",
)

CLIP_REGISTRY: Dict[str, Dict[str, Any]] = {
    name: {
        "spec": _make_aist_clip_spec(name),
        "eval": lambda arm, t, duration, spec, _n=name: _apply_aist_pose_at_time(arm, _n, t, duration, spec),
        "on_frame": _on_dance_frame,
        "post_clip": _post_dance_clip,
    }
    for name in DANCE_ORDER
}


def evaluate_dance_pose(arm, clip_name: str, t: float, duration: float):
    core.reset_pose(arm)
    entry = CLIP_REGISTRY.get(clip_name)
    if entry is not None:
        entry["eval"](arm, t, duration, entry["spec"])
    bpy.context.view_layer.update()


def author_all():
    core.bake_clips(
        CLIP_REGISTRY,
        vrm_path=VRM_PATH,
        out_paths=OUT_PATHS,
        metrics_path=METRICS_PATH,
        fps=FPS,
        min_frames=24,
    )
    print(f"[DanceAnims-AIST++] Exported GLB ({OUT_PATHS[0].stat().st_size / 1024:.1f} KB) to {len(OUT_PATHS)} projects")


if __name__ == "__main__":
    author_all()

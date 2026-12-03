"""
Blender 5.3 Anime Motion Multi-Bar Dance Authoring Script (scripts/author_dance_animations.py).

Authors 3 multi-bar seamless-loop Humanoid dance clips (8-16s at 120 BPM, 30 fps) onto
`shiba_miyuki.vrm`'s exact armature using `scripts/anime_motion_core.py` and data-driven
specs in `scripts/clip_specs/<clip>.json`.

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
from typing import Any, Dict

import bpy
from mathutils import Vector

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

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
BEAT_SEC = 60.0 / BPM
REST_ANKLE_Y = dc.REST_ANKLE_Y
REST_HIPS_Y = dc.REST_HIPS_Y
REST_HIP_Z = dc.REST_HIP_Z


# ---------------------------------------------------------------------------
# Per-Clip Dance Evaluators
# ---------------------------------------------------------------------------

def eval_dance_cozy_pop_groove(arm, t: float, duration: float, spec: Dict[str, Any]):
    tracks = spec["tracks"]
    foot = spec["foot_phases"]
    fp = spec["finger_presets"]
    lag = spec["lag_sec"]
    beat_sec = 60.0 / float(spec.get("bpm", BPM))

    w_beat = 2.0 * math.pi / beat_sec
    w_half = 2.0 * math.pi / (2.0 * beat_sec)

    def b_sin(seg: int) -> float:
        return math.sin(w_beat * core.seg_time(t, seg, duration, True, lag))

    hips_xz_track = tracks["hips_xz"]
    hips_xz = hips_xz_track.evaluate(t)
    hips_xz_lag1 = hips_xz_track.evaluate(core.seg_time(t, 1, duration, True, lag))
    hips_xz_lag2 = hips_xz_track.evaluate(core.seg_time(t, 2, duration, True, lag))
    hips_xz_lag4 = hips_xz_track.evaluate(core.seg_time(t, 4, duration, True, lag))
    hips_xz_lag5 = hips_xz_track.evaluate(core.seg_time(t, 5, duration, True, lag))

    beat_bounce = -0.024 + 0.014 * core.eval_beat_bounce(t, beat_sec, down_frac=0.30)
    sway_norm = max(-1.0, min(1.0, hips_xz.x / 0.068))
    sw1 = max(-1.0, min(1.0, hips_xz_lag1.x / 0.068))
    sw2 = max(-1.0, min(1.0, hips_xz_lag2.x / 0.068))
    sw4 = max(-1.0, min(1.0, hips_xz_lag4.x / 0.068))
    sw5 = max(-1.0, min(1.0, hips_xz_lag5.x / 0.068))

    hip_yaw = 11.5 * sway_norm
    hip_roll = -7.2 * sway_norm

    core.set_hips_offset_unity(
        arm,
        Vector((hips_xz.x, beat_bounce, hips_xz.z)),
        pitch_deg=0.8 + 1.5 * b_sin(0),
        yaw_deg=hip_yaw,
        roll_deg=hip_roll,
        yaw_world_outer=True,
    )
    core.apply_char_euler(arm, "J_Bip_C_Spine", 1.2 + 2.0 * b_sin(1), -6.5 * sw1, 5.2 * sw1)
    core.apply_char_euler(arm, "J_Bip_C_Chest", 0.6 + 2.2 * b_sin(2), -6.0 * sw2, 4.4 * sw2)
    core.apply_char_euler(arm, "J_Bip_C_UpperChest", 0.2 + 1.5 * b_sin(3), 3.0 * math.sin(w_half * core.seg_time(t, 3, duration, True, lag)), 2.5 * sw2)
    core.apply_char_euler(arm, "J_Bip_C_Neck", -2.8 - 1.8 * b_sin(4), 6.5 * sw4, -4.5 * sw4)
    core.apply_char_euler(arm, "J_Bip_C_Head", -4.6 - 2.6 * b_sin(5), 9.5 * sw5, -8.0 * sw5)
    bpy.context.view_layer.update()

    l_ankle_u, l_yaw, l_toe, _ = core.solve_grounded_footstep(foot["left"], t, duration, REST_ANKLE_Y, is_loop=True)
    r_ankle_u, r_yaw, r_toe, _ = core.solve_grounded_footstep(foot["right"], t, duration, REST_ANKLE_Y, is_loop=True)

    core.solve_leg_ik_world(
        arm, is_right=False,
        ankle_target_u=l_ankle_u,
        foot_forward_u=core.rot_y_unity(Vector((0.0, 0.0, 1.0)), l_yaw),
        knee_pole_u=Vector((l_ankle_u.x * 0.72, 0.52, l_ankle_u.z + 0.44)),
        rest_ankle_y=REST_ANKLE_Y,
        toe_pitch_deg=l_toe,
    )
    core.solve_leg_ik_world(
        arm, is_right=True,
        ankle_target_u=r_ankle_u,
        foot_forward_u=core.rot_y_unity(Vector((0.0, 0.0, 1.0)), r_yaw),
        knee_pole_u=Vector((r_ankle_u.x * 0.72, 0.52, r_ankle_u.z + 0.44)),
        rest_ankle_y=REST_ANKLE_Y,
        toe_pitch_deg=r_toe,
    )

    l_wrist = core.apply_chest_follow(arm, tracks["l_wrist"].evaluate(t), factor=0.30)
    r_wrist = core.apply_chest_follow(arm, tracks["r_wrist"].evaluate(t), factor=0.30)

    l_high = core.smooth_step_range(l_wrist.y, 0.98, 1.48)
    r_high = core.smooth_step_range(r_wrist.y, 0.98, 1.48)

    l_palm, l_fdir = core.eval_hand_pose("cozy_low_l", "cozy_high_l", l_high)
    r_palm, r_fdir = core.eval_hand_pose("cozy_low_r", "cozy_high_r", r_high)

    core.solve_arm_ik_world(
        arm, is_right=False,
        wrist_target_u=l_wrist,
        palm_normal_u=l_palm,
        finger_dir_u=l_fdir,
        elbow_pole_u=None,
        shoulder_lift_deg=2.0 + 15.0 * l_high,
        body_yaw_deg=hip_yaw * 0.35,
        elbow_flare=0.24,
        elbow_back_bias=0.14,
        elbow_drop_bias=0.35,
    )
    core.solve_arm_ik_world(
        arm, is_right=True,
        wrist_target_u=r_wrist,
        palm_normal_u=r_palm,
        finger_dir_u=r_fdir,
        elbow_pole_u=None,
        shoulder_lift_deg=2.0 + 15.0 * r_high,
        body_yaw_deg=hip_yaw * 0.35,
        elbow_flare=0.24,
        elbow_back_bias=0.14,
        elbow_drop_bias=0.35,
    )

    p = t / duration
    peace_l = core.envelope(p, 0.56, 0.62, 0.70, 0.76)
    ripple = 2.0 * math.pi * 2.0 * p
    core.set_cascading_finger_curls(
        arm, False,
        preset=fp["left_low"], preset_b=fp["left_high"], blend_b=l_high,
        preset_c=fp["left_peace"], blend_c=peace_l,
        ripple_phase=ripple,
        ripple_amp=0.085 * (1.0 - peace_l),
    )
    core.set_cascading_finger_curls(
        arm, True,
        preset=fp["right_low"], preset_b=fp["right_high"], blend_b=r_high,
        ripple_phase=ripple + 1.1,
        ripple_amp=0.095,
    )


def eval_dance_crystal_idol_step(arm, t: float, duration: float, spec: Dict[str, Any]):
    tracks = spec["tracks"]
    foot = spec["foot_phases"]
    fp = spec["finger_presets"]
    lag = spec["lag_sec"]
    beat_sec = 60.0 / float(spec.get("bpm", BPM))

    p = t / duration
    w_beat = 2.0 * math.pi / beat_sec
    w_bar = 2.0 * math.pi / (4.0 * beat_sec)

    def b_sin(seg: int) -> float:
        return math.sin(w_beat * core.seg_time(t, seg, duration, True, lag))

    spin_yaw = tracks["spin_yaw"].evaluate(t)
    spin_vel = tracks["spin_yaw"].angular_velocity(t)
    spin_env = core.envelope(p, 0.24, 0.28, 0.41, 0.46)
    finale_w = core.envelope(p, 0.80, 0.86, 0.93, 0.98)

    hips_xz_track = tracks["hips_xz"]
    hips_xz = hips_xz_track.evaluate(t)
    hips_l1 = hips_xz_track.evaluate(core.seg_time(t, 1, duration, True, lag))
    hips_l2 = hips_xz_track.evaluate(core.seg_time(t, 2, duration, True, lag))
    hips_l4 = hips_xz_track.evaluate(core.seg_time(t, 4, duration, True, lag))
    hips_l5 = hips_xz_track.evaluate(core.seg_time(t, 5, duration, True, lag))

    sw0 = max(-1.0, min(1.0, hips_xz.x / 0.072))
    sw1 = max(-1.0, min(1.0, hips_l1.x / 0.072))
    sw2 = max(-1.0, min(1.0, hips_l2.x / 0.072))
    sw4 = max(-1.0, min(1.0, hips_l4.x / 0.072))
    sw5 = max(-1.0, min(1.0, hips_l5.x / 0.072))

    # Sleek buoyant idol knee bounce with asymmetric beat bounce
    hip_bounce_y = (-0.027 + 0.009 * core.eval_beat_bounce(t, beat_sec, down_frac=0.30)) * (1.0 - 0.55 * spin_env) - 0.008 * spin_env
    sway_yaw = 13.0 * sw0 * (1.0 - 0.85 * spin_env)
    body_yaw = spin_yaw + sway_yaw

    # Real pirouette spot curve: hold gaze toward front until ~50% turn, whip ahead over 0.12s, settle with overshoot
    spot_mask = core.envelope(t, 4.05, 4.22, 7.28, 7.48)
    hold_ramp = core.smooth_step_range(t, 4.125, 4.95) * (1.0 - core.smooth_step_range(t, 5.42, 5.54))
    whip_up = core.smooth_step_range(t, 5.42, 5.54)
    lead_settle = 1.0 - core.smooth_step_range(t, 5.70, 6.80)
    overshoot = -3.0 * math.sin(math.pi * core.clamp01((t - 6.60) / 0.72))
    spot_yaw = (-14.0 * hold_ramp + 10.0 * whip_up * lead_settle + overshoot) * spot_mask

    core.set_hips_offset_unity(
        arm,
        Vector((hips_xz.x, hip_bounce_y, hips_xz.z)),
        pitch_deg=0.6 + 1.4 * b_sin(0) - 1.5 * spin_env,
        yaw_deg=body_yaw,
        roll_deg=-7.0 * sw0 * (1.0 - 0.65 * spin_env),
        yaw_world_outer=True,
    )
    core.apply_char_euler(arm, "J_Bip_C_Spine", 0.8 + 1.8 * b_sin(1) - 3.0 * finale_w - 2.0 * spin_env, -7.5 * sw1 * (1.0 - 0.7 * spin_env), 5.4 * sw1, facing_yaw_deg=body_yaw)
    core.apply_char_euler(arm, "J_Bip_C_Chest", 0.2 + 2.0 * b_sin(2) - 2.5 * finale_w - 1.8 * spin_env, -6.5 * sw2 * (1.0 - 0.7 * spin_env), 4.6 * sw2, facing_yaw_deg=body_yaw)
    core.apply_char_euler(arm, "J_Bip_C_UpperChest", -0.5 + 1.4 * b_sin(3), 4.5 * math.sin(w_bar * core.seg_time(t, 3, duration, True, lag)) * (1.0 - spin_env), 2.8 * sw2, facing_yaw_deg=body_yaw)
    core.apply_char_euler(arm, "J_Bip_C_Neck", -3.2 - 1.6 * b_sin(4), 6.5 * sw4 + spot_yaw * 0.42, -4.5 * sw4, facing_yaw_deg=body_yaw)
    core.apply_char_euler(arm, "J_Bip_C_Head", -5.8 - 2.4 * b_sin(5), 10.5 * sw5 + spot_yaw * 0.58, -8.2 * sw5 + 7.5 * finale_w, facing_yaw_deg=body_yaw)
    bpy.context.view_layer.update()

    l_ankle_u, l_yaw, l_toe, _ = core.solve_grounded_footstep(foot["left"], t, duration, REST_ANKLE_Y, is_loop=True)
    r_ankle_u, r_yaw, r_toe, _ = core.solve_grounded_footstep(foot["right"], t, duration, REST_ANKLE_Y, is_loop=True)

    # Smoothly synchronize locked left pivot foot yaw with pirouette spin yaw (0.20s smoothstep windows)
    pivot_sync = core.envelope(t, 4.00, 4.20, 6.80, 7.00)
    l_yaw = l_yaw + ((spin_yaw - 8.0) - l_yaw) * pivot_sync

    # During 360-deg spin [4.10..7.00], tuck the lifted right foot gracefully in a curved attitude arc around pivot
    spin_att_u = core.clamp01((t - 4.10) / (7.00 - 4.10))
    att_env = (max(0.0, math.sin(math.pi * spin_att_u)) ** 1.65) if (0.0 < spin_att_u < 1.0) else 0.0
    att_local = Vector((0.155, REST_ANKLE_Y + 0.115 * att_env, 0.085))
    att_world = Vector((hips_xz.x, att_local.y, hips_xz.z)) + core.rot_y_unity(Vector((att_local.x, 0.0, att_local.z)), body_yaw)
    r_ankle_u = r_ankle_u.lerp(att_world, att_env)
    r_yaw = r_yaw + ((body_yaw + 14.0) - r_yaw) * att_env
    r_toe = core.smooth_max(r_toe, 26.0 * att_env, k=0.5)

    l_knee_u = Vector((l_ankle_u.x * 0.55 + hips_xz.x * 0.45, 0.54, l_ankle_u.z)) + core.rot_y_unity(Vector((0.02, 0.0, 0.46)), l_yaw)
    r_knee_u = Vector((r_ankle_u.x * 0.55 + hips_xz.x * 0.45, 0.54, r_ankle_u.z)) + core.rot_y_unity(Vector((-0.02, 0.0, 0.46)), r_yaw)

    core.solve_leg_ik_world(
        arm, is_right=False,
        ankle_target_u=l_ankle_u,
        foot_forward_u=core.rot_y_unity(Vector((0.0, 0.0, 1.0)), l_yaw),
        knee_pole_u=l_knee_u,
        rest_ankle_y=REST_ANKLE_Y,
        toe_pitch_deg=l_toe,
    )
    core.solve_leg_ik_world(
        arm, is_right=True,
        ankle_target_u=r_ankle_u,
        foot_forward_u=core.rot_y_unity(Vector((0.0, 0.0, 1.0)), r_yaw),
        knee_pole_u=r_knee_u,
        rest_ankle_y=REST_ANKLE_Y,
        toe_pitch_deg=r_toe,
    )

    l_loc = tracks["l_wrist_local"].evaluate(t)
    r_loc = tracks["r_wrist_local"].evaluate(t)

    l_w_base = Vector((0.0, l_loc.y, 0.0)) + core.rot_y_unity(Vector((l_loc.x, 0.0, l_loc.z)), body_yaw)
    r_w_base = Vector((0.0, r_loc.y, 0.0)) + core.rot_y_unity(Vector((r_loc.x, 0.0, r_loc.z)), body_yaw)
    l_w_u = core.apply_chest_follow(arm, l_w_base, factor=0.30, base_yaw_deg=body_yaw)
    r_w_u = core.apply_chest_follow(arm, r_w_base, factor=0.30, base_yaw_deg=body_yaw)

    l_high = core.smooth_step_range(l_loc.y, 1.12, 1.54)
    r_high = core.smooth_step_range(r_loc.y, 1.06, 1.52)
    l_chest_in = core.smooth_step_range(-l_loc.x, 0.10, 0.26)
    r_chest_in = core.smooth_step_range(r_loc.x, 0.16, 0.32)

    l_w_blend = core.smooth_max(l_high, l_chest_in * 0.6, k=0.05)
    r_w_blend = core.smooth_max(r_high, r_chest_in * 0.6, k=0.05)
    l_palm_loc, l_fdir_loc = core.eval_hand_pose("crystal_low_l", "crystal_high_l", l_w_blend)
    r_palm_loc, r_fdir_loc = core.eval_hand_pose("crystal_low_r", "crystal_high_r", r_w_blend)

    l_palm_u = core.rot_y_unity(l_palm_loc, body_yaw)
    l_fdir_u = core.rot_y_unity(l_fdir_loc, body_yaw)
    r_palm_u = core.rot_y_unity(r_palm_loc, body_yaw)
    r_fdir_u = core.rot_y_unity(r_fdir_loc, body_yaw)

    core.solve_arm_ik_world(
        arm, is_right=False,
        wrist_target_u=l_w_u,
        palm_normal_u=l_palm_u,
        finger_dir_u=l_fdir_u,
        elbow_pole_u=None,
        shoulder_lift_deg=3.0 + 16.0 * l_high,
        body_yaw_deg=body_yaw,
        elbow_flare=0.24,
        elbow_back_bias=0.14,
        elbow_drop_bias=0.35,
    )
    core.solve_arm_ik_world(
        arm, is_right=True,
        wrist_target_u=r_w_u,
        palm_normal_u=r_palm_u,
        finger_dir_u=r_fdir_u,
        elbow_pole_u=None,
        shoulder_lift_deg=3.0 + 17.0 * r_high,
        body_yaw_deg=body_yaw,
        elbow_flare=0.24,
        elbow_back_bias=0.14,
        elbow_drop_bias=0.35,
    )

    ripple = 2.0 * math.pi * 4.0 * p
    core.set_cascading_finger_curls(
        arm, False,
        preset=fp["left_low"], preset_b=fp["left_high"], blend_b=l_high,
        preset_c=fp["left_finale"], blend_c=finale_w,
        ripple_phase=ripple,
        ripple_amp=0.090 * (1.0 - finale_w),
    )
    core.set_cascading_finger_curls(
        arm, True,
        preset=fp["right_low"], preset_b=fp["right_high"], blend_b=r_high,
        preset_c=fp["right_finale"], blend_c=finale_w,
        ripple_phase=ripple + 1.2,
        ripple_amp=0.090 * (1.0 - 0.55 * finale_w),
    )


def eval_dance_mellow_sway(arm, t: float, duration: float, spec: Dict[str, Any]):
    tracks = spec["tracks"]
    foot = spec["foot_phases"]
    fp = spec["finger_presets"]
    lag = spec["lag_sec"]
    beat_sec = 60.0 / float(spec.get("bpm", BPM))

    w_half = 2.0 * math.pi / (2.0 * beat_sec)
    w_bar = 2.0 * math.pi / (4.0 * beat_sec)

    def s_sway(seg: int) -> float:
        return math.sin(w_half * core.seg_time(t, seg, duration, True, lag))

    hips_xz_track = tracks["hips_xz"]
    hips_xz = hips_xz_track.evaluate(t)
    hips_l1 = hips_xz_track.evaluate(core.seg_time(t, 1, duration, True, lag))
    hips_l2 = hips_xz_track.evaluate(core.seg_time(t, 2, duration, True, lag))
    hips_l4 = hips_xz_track.evaluate(core.seg_time(t, 4, duration, True, lag))
    hips_l5 = hips_xz_track.evaluate(core.seg_time(t, 5, duration, True, lag))

    sw0 = max(-1.0, min(1.0, hips_xz.x / 0.048))
    sw1 = max(-1.0, min(1.0, hips_l1.x / 0.048))
    sw2 = max(-1.0, min(1.0, hips_l2.x / 0.048))
    sw4 = max(-1.0, min(1.0, hips_l4.x / 0.048))
    sw5 = max(-1.0, min(1.0, hips_l5.x / 0.048))

    hip_bounce_y = -0.024 + 0.014 * core.eval_beat_bounce(t, 2.0 * beat_sec, down_frac=0.30)
    hip_yaw = 8.5 * sw0
    hip_roll = -5.6 * sw0

    core.set_hips_offset_unity(
        arm,
        Vector((hips_xz.x, hip_bounce_y, hips_xz.z)),
        pitch_deg=0.6 + 1.0 * s_sway(0),
        yaw_deg=hip_yaw,
        roll_deg=hip_roll,
        yaw_world_outer=True,
    )
    core.apply_char_euler(arm, "J_Bip_C_Spine", 0.8 + 1.4 * s_sway(1), -5.0 * sw1, 4.4 * sw1)
    core.apply_char_euler(arm, "J_Bip_C_Chest", 0.4 + 1.6 * s_sway(2), -4.5 * sw2, 3.6 * sw2)
    core.apply_char_euler(arm, "J_Bip_C_UpperChest", 0.2 + 1.0 * s_sway(3), 2.5 * math.sin(w_bar * core.seg_time(t, 3, duration, True, lag)), 2.2 * sw2)
    core.apply_char_euler(arm, "J_Bip_C_Neck", -2.2 - 1.2 * s_sway(4), 4.8 * sw4, -3.8 * sw4)
    core.apply_char_euler(arm, "J_Bip_C_Head", -3.8 - 1.6 * s_sway(5), 7.2 * sw5, -7.0 * sw5)
    bpy.context.view_layer.update()

    l_ankle_u, l_yaw, l_toe, _ = core.solve_grounded_footstep(foot["left"], t, duration, REST_ANKLE_Y, is_loop=True)
    r_ankle_u, r_yaw, r_toe, _ = core.solve_grounded_footstep(foot["right"], t, duration, REST_ANKLE_Y, is_loop=True)

    core.solve_leg_ik_world(
        arm, is_right=False,
        ankle_target_u=l_ankle_u,
        foot_forward_u=core.rot_y_unity(Vector((0.0, 0.0, 1.0)), l_yaw),
        knee_pole_u=Vector((l_ankle_u.x - 0.02, 0.52, l_ankle_u.z + 0.38)),
        rest_ankle_y=REST_ANKLE_Y,
        toe_pitch_deg=l_toe,
    )
    core.solve_leg_ik_world(
        arm, is_right=True,
        ankle_target_u=r_ankle_u,
        foot_forward_u=core.rot_y_unity(Vector((0.0, 0.0, 1.0)), r_yaw),
        knee_pole_u=Vector((r_ankle_u.x + 0.02, 0.52, r_ankle_u.z + 0.38)),
        rest_ankle_y=REST_ANKLE_Y,
        toe_pitch_deg=r_toe,
    )

    l_wrist = core.apply_chest_follow(arm, tracks["l_wrist"].evaluate(t), factor=0.30)
    r_wrist = core.apply_chest_follow(arm, tracks["r_wrist"].evaluate(t), factor=0.30)

    l_high = core.smooth_step_range(l_wrist.y, 0.96, 1.24)
    r_high = core.smooth_step_range(r_wrist.y, 0.96, 1.24)

    l_palm, l_fdir = core.eval_hand_pose("sway_low_l", "sway_high_l", l_high)
    r_palm, r_fdir = core.eval_hand_pose("sway_low_r", "sway_high_r", r_high)

    core.solve_arm_ik_world(
        arm, is_right=False,
        wrist_target_u=l_wrist,
        palm_normal_u=l_palm,
        finger_dir_u=l_fdir,
        elbow_pole_u=None,
        shoulder_lift_deg=1.0 + 7.5 * l_high,
        body_yaw_deg=hip_yaw * 0.35,
        elbow_flare=0.30,
        elbow_back_bias=0.18,
        elbow_drop_bias=0.32,
    )
    core.solve_arm_ik_world(
        arm, is_right=True,
        wrist_target_u=r_wrist,
        palm_normal_u=r_palm,
        finger_dir_u=r_fdir,
        elbow_pole_u=None,
        shoulder_lift_deg=1.0 + 7.5 * r_high,
        body_yaw_deg=hip_yaw * 0.35,
        elbow_flare=0.30,
        elbow_back_bias=0.18,
        elbow_drop_bias=0.32,
    )

    ripple = 2.0 * math.pi * 2.0 * (t / duration)
    core.set_cascading_finger_curls(arm, False, preset=fp["left_low"], preset_b=fp["left_high"], blend_b=l_high, ripple_phase=ripple, ripple_amp=0.105)
    core.set_cascading_finger_curls(arm, True, preset=fp["right_low"], preset_b=fp["right_high"], blend_b=r_high, ripple_phase=ripple + 1.4, ripple_amp=0.105)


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


def _signed_angle_diff_deg(a: float, b: float) -> float:
    return ((b - a + 180.0) % 360.0) - 180.0


def _on_dance_frame(arm, k: int, t: float, frame_count: int, spec: Dict[str, Any], state: Dict[str, Any]):
    m = measure_dance_metrics(arm)
    state["min_l_foot_y"] = min(state.get("min_l_foot_y", 99.0), m["left_foot_u"][1])
    state["min_r_foot_y"] = min(state.get("min_r_foot_y", 99.0), m["right_foot_u"][1])
    state["max_l_foot_y"] = max(state.get("max_l_foot_y", -99.0), m["left_foot_u"][1])
    state["max_r_foot_y"] = max(state.get("max_r_foot_y", -99.0), m["right_foot_u"][1])

    hips_q = arm.pose.bones["J_Bip_C_Hips"].rotation_quaternion.copy()
    prev_hips_q = state.get("prev_hips_q")
    if prev_hips_q is not None:
        step_deg = math.degrees(prev_hips_q.rotation_difference(hips_q).angle)
        state["max_hip_rot_step_deg"] = max(state.get("max_hip_rot_step_deg", 0.0), step_deg)
    state["prev_hips_q"] = hips_q

    duration = float(spec["duration"])
    l_sched = spec["foot_phases"]["left"]
    r_sched = spec["foot_phases"]["right"]
    _, _, _, is_l_stance = core.solve_grounded_footstep(l_sched, t, duration, REST_ANKLE_Y, is_loop=True)
    _, _, _, is_r_stance = core.solve_grounded_footstep(r_sched, t, duration, REST_ANKLE_Y, is_loop=True)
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
    showcase_t = float(spec["showcase_t"])
    evaluate_dance_pose(arm, clip_name, showcase_t, duration)
    m_show = measure_dance_metrics(arm)
    m_show["t"] = showcase_t
    wrist_asym = abs(m_show["left_hand_u"][1] - m_show["right_hand_u"][1]) + abs(
        abs(m_show["left_hand_u"][0]) - abs(m_show["right_hand_u"][0])
    )
    assert wrist_asym > 0.16, f"{clip_name} showcase t={showcase_t}s wrists still too symmetric ({wrist_asym:.3f}): {m_show}"

    min_l_foot_y = state["min_l_foot_y"]
    min_r_foot_y = state["min_r_foot_y"]
    max_l_foot_y = state["max_l_foot_y"]
    max_r_foot_y = state["max_r_foot_y"]
    max_hip_rot_step_deg = state.get("max_hip_rot_step_deg", 0.0)
    max_stance_slide_m = state.get("max_stance_slide_m", 0.0)

    assert min_l_foot_y >= 0.125, f"{clip_name} left foot sunk below floor: {min_l_foot_y}"
    assert min_r_foot_y >= 0.125, f"{clip_name} right foot sunk below floor: {min_r_foot_y}"
    assert max_hip_rot_step_deg < 12.0, f"{clip_name} hips suffered abrupt rotation/spin-unwind snap: {max_hip_rot_step_deg:.2f} deg/frame"
    assert max_stance_slide_m < 0.008, f"{clip_name} stance foot slid excessively: {max_stance_slide_m:.4f}m"

    if clip_name == "Dance_Crystal_Idol_Step":
        spin_track = spec["tracks"]["spin_yaw"]
        for check_p in (0.44, 0.45, 0.46, 0.47, 0.48, 0.50):
            yaw_val = spin_track.evaluate(check_p * duration)
            assert 350.0 <= yaw_val <= 372.0, f"Crystal spin unwound at p={check_p}: yaw={yaw_val:.2f}"
        mid_spin_yaw = spin_track.evaluate(5.45)
        assert 145.0 <= mid_spin_yaw <= 215.0, f"Crystal spin midpoint t=5.45s not facing away: yaw={mid_spin_yaw:.2f}"
        max_pivot_twist_deg = 0.0
        for k_sp in range(120, 215):
            t_sp = k_sp / FPS
            evaluate_dance_pose(arm, clip_name, t_sp, duration)
            m_sp = measure_dance_metrics(arm)
            l_ft_fwd_b = arm.pose.bones["J_Bip_L_Foot"].matrix.to_3x3() @ Vector((0.0, 1.0, 0.0))
            l_ft_fwd_u = core.b2u_dir(l_ft_fwd_b)
            l_ft_yaw = math.degrees(math.atan2(l_ft_fwd_u.x, l_ft_fwd_u.z))
            twist = abs(_signed_angle_diff_deg(m_sp["hips_yaw_deg"] + 180.0, l_ft_yaw))
            max_pivot_twist_deg = max(max_pivot_twist_deg, twist)
        assert max_pivot_twist_deg < 35.0, f"Crystal spin left pivot leg twisted excessively: {max_pivot_twist_deg:.1f} deg"

    bpm = float(spec.get("bpm", BPM))
    print(
        f"[DanceAnims] Authored '{clip_name}' ({duration:.1f}s @ {bpm:.0f} BPM, {frame_count} frames): "
        f"footY L=[{min_l_foot_y:.3f},{max_l_foot_y:.3f}] R=[{min_r_foot_y:.3f},{max_r_foot_y:.3f}] "
        f"maxHipStep={max_hip_rot_step_deg:.2f}deg stanceSlide={max_stance_slide_m*1000:.2f}mm showAsym={wrist_asym:.3f}m"
    )
    return {
        "duration": duration,
        "bpm": bpm,
        "min_left_foot_y_u": round(min_l_foot_y, 4),
        "min_right_foot_y_u": round(min_r_foot_y, 4),
        "max_left_foot_y_u": round(max_l_foot_y, 4),
        "max_right_foot_y_u": round(max_r_foot_y, 4),
        "max_hip_rot_step_deg": round(max_hip_rot_step_deg, 2),
        "max_stance_slide_m": round(max_stance_slide_m, 4),
        "showcase_wrist_asymmetry_m": round(wrist_asym, 4),
        "showcase_sample": m_show,
        "samples": state.get("samples", []),
    }


DANCE_ORDER = [
    ("Dance_Cozy_Pop_Groove", eval_dance_cozy_pop_groove),
    ("Dance_Crystal_Idol_Step", eval_dance_crystal_idol_step),
    ("Dance_Mellow_Sway", eval_dance_mellow_sway),
]

CLIP_REGISTRY: Dict[str, Dict[str, Any]] = {
    name: {
        "spec": core.load_clip_spec(name),
        "eval": fn,
        "on_frame": _on_dance_frame,
        "post_clip": _post_dance_clip,
    }
    for name, fn in DANCE_ORDER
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
    print(f"[DanceAnims] Exported GLB ({OUT_PATHS[0].stat().st_size / 1024:.1f} KB) to {len(OUT_PATHS)} projects")


if __name__ == "__main__":
    author_all()

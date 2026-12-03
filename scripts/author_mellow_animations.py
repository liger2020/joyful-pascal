"""
Blender 5.3 Anime Motion Seated & Prop Animation Authoring Script (scripts/author_mellow_animations.py).

Authors all 7 Mellow Days+ Humanoid clips onto `shiba_miyuki.vrm`'s exact armature using
`scripts/anime_motion_core.py` and data-driven specs in `scripts/clip_specs/<clip>.json`, exporting:
    - unity-miyuki-desktop/Assets/Models/miyuki_mellow_animations.glb
    - unity-miyuki-studio/Assets/Models/miyuki_mellow_animations.glb
    - renders/mellow_anim_metrics.json

Usage:
    blender --background --python scripts/author_mellow_animations.py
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
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models" / "miyuki_mellow_animations.glb",
    REPO_ROOT / "unity-miyuki-studio" / "Assets" / "Models" / "miyuki_mellow_animations.glb",
]
METRICS_PATH = REPO_ROOT / "renders" / "mellow_anim_metrics.json"

FPS = 30.0
REST_ANKLE_Y = dc.REST_ANKLE_Y
TEACUP_BASE_U = Vector(dc.TEACUP_BASE_U)
PLUSHIE_POS_U = Vector(dc.PLUSHIE_POS_U)


_TYPING_SCHEDULE = core.build_typing_keystroke_schedule(duration=4.0, seed="Seated_Typing_CAD")


def apply_seated_lower_body(
    arm,
    sit_blend: float = 1.0,
    hip_offset_extra_u: Vector = Vector((0.0, 0.0, 0.0)),
    hip_pitch: float = 0.0,
    hip_yaw: float = 0.0,
    hip_roll: float = 0.0,
    contra_stand: float = 0.0,
    leg_life: Optional[Tuple[float, float, float, float]] = None,
):
    """
    Positions hips and legs smoothly from seated (sit_blend=1) to contrapposto standing (sit_blend=0).
    When leg_life=(l_pole_dx, r_pole_dx, l_yaw_deg, r_yaw_deg) is supplied while seated,
    applies +-1.5 deg knee/ankle micro-shifts while keeping ankles locked at rest height (zero foot lift).
    """
    base_hip_u = Vector((0.0, -0.370, dc.CHAIR_Z)) * sit_blend + hip_offset_extra_u
    core.set_hips_offset_unity(arm, base_hip_u, hip_pitch, hip_yaw, hip_roll)
    bpy.context.view_layer.update()

    u_pitch_l = -87.0 * sit_blend + (-2.5 * contra_stand)
    l_pitch_l = 87.0 * sit_blend + (4.5 * contra_stand)
    u_pitch_r = -87.0 * sit_blend + (-9.5 * contra_stand)
    l_pitch_r = 87.0 * sit_blend + (15.5 * contra_stand)

    core.apply_char_euler(arm, "J_Bip_L_UpperLeg", u_pitch_l, -3.5 * sit_blend - 4.0 * contra_stand, -1.5 * sit_blend + 2.8 * contra_stand)
    core.apply_char_euler(arm, "J_Bip_R_UpperLeg", u_pitch_r, 3.5 * sit_blend + 8.5 * contra_stand, 1.5 * sit_blend + 3.2 * contra_stand)
    bpy.context.view_layer.update()
    core.apply_char_euler(arm, "J_Bip_L_LowerLeg", l_pitch_l, 0.0, 0.0)
    core.apply_char_euler(arm, "J_Bip_R_LowerLeg", l_pitch_r, 0.0, 0.0)
    bpy.context.view_layer.update()
    core.apply_char_euler(arm, "J_Bip_L_Foot", 4.0 * sit_blend - 2.0 * contra_stand, -2.0 * sit_blend - 3.0 * contra_stand, -2.5 * contra_stand)
    core.apply_char_euler(arm, "J_Bip_R_Foot", 4.0 * sit_blend - 5.0 * contra_stand, 2.0 * sit_blend + 7.0 * contra_stand, -2.0 * contra_stand)
    bpy.context.view_layer.update()

    if leg_life is not None and sit_blend >= 0.999:
        l_pdx, r_pdx, l_yd, r_yd = leg_life
        l_ank_u = core.b2u_pos(arm.pose.bones["J_Bip_L_Foot"].head)
        r_ank_u = core.b2u_pos(arm.pose.bones["J_Bip_R_Foot"].head)
        l_knee_u = core.b2u_pos(arm.pose.bones["J_Bip_L_LowerLeg"].head)
        r_knee_u = core.b2u_pos(arm.pose.bones["J_Bip_R_LowerLeg"].head)
        core.solve_leg_ik_world(
            arm,
            is_right=False,
            ankle_target_u=l_ank_u,
            foot_forward_u=core.rot_y_unity(Vector((0.0, 0.0, 1.0)), -2.0 + l_yd),
            knee_pole_u=Vector((l_knee_u.x + l_pdx, l_knee_u.y + 0.05, l_knee_u.z + 0.40)),
            rest_ankle_y=l_ank_u.y,
            toe_pitch_deg=0.0,
        )
        core.solve_leg_ik_world(
            arm,
            is_right=True,
            ankle_target_u=r_ank_u,
            foot_forward_u=core.rot_y_unity(Vector((0.0, 0.0, 1.0)), 2.0 + r_yd),
            knee_pole_u=Vector((r_knee_u.x + r_pdx, r_knee_u.y + 0.05, r_knee_u.z + 0.40)),
            rest_ankle_y=r_ank_u.y,
            toe_pitch_deg=0.0,
        )


# ---------------------------------------------------------------------------
# Per-Clip Procedural Pose Evaluators (1 function per clip)
# ---------------------------------------------------------------------------

def eval_seated_idle_breathe(arm, t: float, duration: float, spec: Dict[str, Any]):
    tracks = spec["tracks"]
    lag = spec["lag_sec"]
    blg = spec["bone_lag_gain"]
    fp = spec["finger_presets"]
    breath_t = tracks["breath"]
    sway_t = tracks["sway"]
    glance_t = tracks["glance_yaw"]
    roll_t = tracks["head_roll"]

    def br(bname: str) -> float:
        seg = blg[bname]["seg"]
        return breath_t.evaluate(core.seg_time(t, seg, duration, True, lag))

    def sw(bname: str) -> float:
        seg = blg[bname]["seg"]
        return sway_t.evaluate(core.seg_time(t, seg, duration, True, lag))

    gy_head = glance_t.evaluate((t - blg["J_Bip_C_Head"]["glance_lag_sec"]) % duration)
    gy_neck = glance_t.evaluate((t - blg["J_Bip_C_Neck"]["glance_lag_sec"]) % duration)
    gy_chest = glance_t.evaluate((t - blg["J_Bip_C_Chest"]["glance_lag_sec"]) % duration)
    h_roll = roll_t.evaluate(core.seg_time(t, 4, duration, True, lag))

    leg_life = core.seated_leg_life_offsets(t, duration, spec["loop"], spec["name"])
    apply_seated_lower_body(
        arm, 1.0,
        hip_offset_extra_u=Vector((0.005 * sw("J_Bip_C_Hips"), 0.0, 0.0)),
        hip_roll=0.6 + sw("J_Bip_C_Hips") * blg["J_Bip_C_Hips"]["gain"],
        leg_life=leg_life,
    )
    core.apply_char_euler(arm, "J_Bip_C_Spine", 4.5 + br("J_Bip_C_Spine") * blg["J_Bip_C_Spine"]["gain"], 0.8 + sw("J_Bip_C_Spine") * 0.85, -0.4 + sw("J_Bip_C_Spine") * 0.65)
    core.apply_char_euler(arm, "J_Bip_C_Chest", 2.2 + br("J_Bip_C_Chest") * blg["J_Bip_C_Chest"]["gain"], gy_chest * blg["J_Bip_C_Chest"]["glance_gain"], -sw("J_Bip_C_Chest") * 0.55)
    core.apply_char_euler(arm, "J_Bip_C_UpperChest", 1.5 + br("J_Bip_C_UpperChest") * blg["J_Bip_C_UpperChest"]["gain"], gy_chest * blg["J_Bip_C_UpperChest"]["glance_gain"], 0.25 * sw("J_Bip_C_UpperChest"))
    core.apply_char_euler(arm, "J_Bip_C_Neck", -1.4 + br("J_Bip_C_Neck") * blg["J_Bip_C_Neck"]["gain"], gy_neck * blg["J_Bip_C_Neck"]["glance_gain"], 0.5 + sw("J_Bip_C_Neck") * 0.85)
    core.apply_char_euler(arm, "J_Bip_C_Head", -2.3 + br("J_Bip_C_Head") * blg["J_Bip_C_Head"]["gain"], gy_head * blg["J_Bip_C_Head"]["glance_gain"], h_roll)
    bpy.context.view_layer.update()

    dy_l = br("J_Bip_C_Chest") * 0.0018
    dy_r = br("J_Bip_C_UpperChest") * 0.0015
    l_palm, l_fdir = core.eval_hand_pose("desk_rest_l")
    r_palm, r_fdir = core.eval_hand_pose("desk_rest_r")
    core.solve_arm_ik_world(
        arm, is_right=False,
        wrist_target_u=Vector((-0.132, 0.753 + dy_l, 0.242)),
        palm_normal_u=l_palm,
        finger_dir_u=l_fdir,
        elbow_pole_u=Vector((-0.31, 0.735, 0.015)),
        shoulder_lift_deg=-2.2 + 0.55 * br("J_Bip_C_Chest"),
    )
    core.solve_arm_ik_world(
        arm, is_right=True,
        wrist_target_u=Vector((0.140, 0.750 + dy_r, 0.262)),
        palm_normal_u=r_palm,
        finger_dir_u=r_fdir,
        elbow_pole_u=Vector((0.30, 0.732, 0.022)),
        shoulder_lift_deg=-1.6 + 0.45 * br("J_Bip_C_Chest"),
    )
    ripple = 2.0 * math.pi * (t / duration)
    core.set_cascading_finger_curls(arm, False, preset=fp["left"], ripple_phase=ripple, ripple_amp=0.075)
    core.set_cascading_finger_curls(arm, True, preset=fp["right"], ripple_phase=ripple + 0.9, ripple_amp=0.080)


def eval_seated_typing_cad(arm, t: float, duration: float, spec: Dict[str, Any]):
    tracks = spec["tracks"]
    lag = spec["lag_sec"]
    blg = spec["bone_lag_gain"]

    burst = tracks["burst"].evaluate(t)
    gy_head = tracks["gaze_yaw"].evaluate((t - blg["J_Bip_C_Head"]["gaze_lag_sec"]) % duration)
    gy_neck = tracks["gaze_yaw"].evaluate((t - blg["J_Bip_C_Neck"]["gaze_lag_sec"]) % duration)
    gy_chest = tracks["gaze_yaw"].evaluate((t - blg["J_Bip_C_Chest"]["gaze_lag_sec"]) % duration)
    br1 = math.sin(2.0 * math.pi * core.seg_time(t, blg["J_Bip_C_Spine"]["seg"], duration, True, lag) / duration)
    br2 = math.sin(2.0 * math.pi * core.seg_time(t, blg["J_Bip_C_Chest"]["seg"], duration, True, lag) / duration)

    leg_life = core.seated_leg_life_offsets(t, duration, spec["loop"], spec["name"])
    apply_seated_lower_body(arm, 1.0, hip_roll=0.45 * math.sin(2.0 * math.pi * t / duration), leg_life=leg_life)
    core.apply_char_euler(arm, "J_Bip_C_Spine", 7.8 + blg["J_Bip_C_Spine"]["gain"] * burst + 0.5 * br1, gy_chest * 0.22, -0.35 * gy_chest * 0.12)
    core.apply_char_euler(arm, "J_Bip_C_Chest", 4.0 + blg["J_Bip_C_Chest"]["gain"] * br2, gy_chest * blg["J_Bip_C_Chest"]["gaze_gain"], 0.0)
    core.apply_char_euler(arm, "J_Bip_C_UpperChest", 2.0 + blg["J_Bip_C_UpperChest"]["gain"] * br2, gy_chest * blg["J_Bip_C_UpperChest"]["gaze_gain"], 0.0)
    core.apply_char_euler(arm, "J_Bip_C_Neck", -2.2 + blg["J_Bip_C_Neck"]["gain"] * burst, gy_neck * blg["J_Bip_C_Neck"]["gaze_gain"], 0.45 * math.sin(2.0 * math.pi * t / duration))
    core.apply_char_euler(arm, "J_Bip_C_Head", -3.2 + blg["J_Bip_C_Head"]["gain"] * math.sin(4.0 * math.pi * core.seg_time(t, blg["J_Bip_C_Head"]["seg"], duration, True, lag) / duration), gy_head * blg["J_Bip_C_Head"]["gaze_gain"], 1.4 * math.cos(2.0 * math.pi * core.seg_time(t, blg["J_Bip_C_Head"]["seg"], duration, True, lag) / duration))
    bpy.context.view_layer.update()

    l_wrist = tracks["l_wrist"].evaluate(t)
    r_wrist = tracks["r_wrist"].evaluate(t)

    l_palm, l_fdir = core.eval_hand_pose("typing_l")
    r_palm, r_fdir = core.eval_hand_pose("typing_r")

    core.solve_arm_ik_world(
        arm, is_right=False,
        wrist_target_u=l_wrist,
        palm_normal_u=l_palm,
        finger_dir_u=l_fdir,
        elbow_pole_u=Vector((-0.30, 0.742, 0.02)),
        shoulder_lift_deg=-1.5 + 0.7 * burst,
    )
    core.solve_arm_ik_world(
        arm, is_right=True,
        wrist_target_u=r_wrist,
        palm_normal_u=r_palm,
        finger_dir_u=r_fdir,
        elbow_pole_u=Vector((0.31, 0.742, 0.025)),
        shoulder_lift_deg=-1.3 + 0.7 * burst,
    )

    l_curls = core.eval_typing_keystrokes(_TYPING_SCHEDULE, t, duration, "L")
    r_curls = core.eval_typing_keystrokes(_TYPING_SCHEDULE, t, duration, "R")
    core.set_finger_curls_raw(
        arm, False, 0.19, l_curls["index"], l_curls["middle"], l_curls["ring"], l_curls["little"],
        thumb_opp=0.22, splay=0.045,
    )
    core.set_finger_curls_raw(
        arm, True, 0.19, r_curls["index"], r_curls["middle"], r_curls["ring"], r_curls["little"],
        thumb_opp=0.22, splay=0.045,
    )


def eval_seated_sip_tea(arm, t: float, duration: float, spec: Dict[str, Any]):
    p = max(0.0, min(1.0, t / max(duration, 1e-5)))
    tracks = spec["tracks"]
    blg = spec["bone_lag_gain"]
    fp = spec["finger_presets"]

    sip_w = core.envelope(p, 0.36, 0.46, 0.58, 0.68)
    carry_w = core.smooth_step_range(p, 0.22, 0.42) * (1.0 - core.smooth_step_range(p, 0.62, 0.82))
    reach_w = core.smooth_step_range(p, 0.00, 0.22) * (1.0 - core.smooth_step_range(p, 0.84, 0.97))

    gy_head = tracks["gaze_yaw"].evaluate(max(0.0, t - blg["J_Bip_C_Head"]["gaze_lag_sec"]))
    gy_neck = tracks["gaze_yaw"].evaluate(max(0.0, t - blg["J_Bip_C_Neck"]["gaze_lag_sec"]))
    gy_chest = tracks["gaze_yaw"].evaluate(max(0.0, t - blg["J_Bip_C_Chest"]["gaze_lag_sec"]))
    hp_head = tracks["head_pitch"].evaluate(t)
    hp_neck = tracks["head_pitch"].evaluate(max(0.0, t - blg["J_Bip_C_Neck"]["gaze_lag_sec"]))

    leg_life = core.seated_leg_life_offsets(t, duration, spec["loop"], spec["name"])
    apply_seated_lower_body(arm, 1.0, hip_roll=-0.8 * reach_w, leg_life=leg_life)
    core.apply_char_euler(arm, "J_Bip_C_Spine", 4.5 + sip_w * 2.8, gy_chest * 0.34, -1.1 * reach_w)
    core.apply_char_euler(arm, "J_Bip_C_Chest", 2.2 + sip_w * 2.0, gy_chest * blg["J_Bip_C_Chest"]["gaze_gain"], 0.6 * sip_w)
    core.apply_char_euler(arm, "J_Bip_C_UpperChest", 1.5 + sip_w * 0.8, 0.0, 0.0)
    core.apply_char_euler(arm, "J_Bip_C_Neck", -1.5 + (hp_neck + 2.5) * 0.42, gy_neck * blg["J_Bip_C_Neck"]["gaze_gain"], sip_w * 2.4)
    core.apply_char_euler(arm, "J_Bip_C_Head", hp_head, gy_head * blg["J_Bip_C_Head"]["gaze_gain"], sip_w * 4.2)
    bpy.context.view_layer.update()

    l_wrist = tracks["l_wrist"].evaluate(t)
    l_palm, l_fdir = core.eval_hand_pose("sip_l_rest", "sip_l_reach", reach_w)
    core.solve_arm_ik_world(
        arm, is_right=False,
        wrist_target_u=l_wrist,
        palm_normal_u=l_palm,
        finger_dir_u=l_fdir,
        elbow_pole_u=Vector((-0.30, 0.735, 0.015)),
        shoulder_lift_deg=-1.8,
    )
    core.set_cascading_finger_curls(arm, False, preset=fp["left"], ripple_phase=p * math.pi * 2.0, ripple_amp=0.070)

    r_wrist = tracks["r_wrist"].evaluate(t)
    holding_env = core.envelope(p, 0.19, 0.22, 0.84, 0.87)
    grip_phase = core.smooth_step_range(p, 0.12, 0.21) * (1.0 - core.smooth_step_range(p, 0.85, 0.96))

    r_palm, r_fdir = core.eval_hand_pose("sip_r_rest", "sip_r_grip", grip_phase, "sip_r_sip", sip_w)

    r_sh_u = core.b2u_pos(arm.pose.bones["J_Bip_R_UpperArm"].head)
    r_elbow_dyn = core.compute_dynamic_elbow_pole(r_sh_u, r_wrist, is_right=True, flare=0.34, back_bias=0.16, drop_bias=0.24)
    r_elbow_dyn.y = core.smooth_max(r_elbow_dyn.y, 0.735, k=0.015)

    core.solve_arm_ik_world(
        arm, is_right=True,
        wrist_target_u=r_wrist,
        palm_normal_u=r_palm,
        finger_dir_u=r_fdir,
        elbow_pole_u=r_elbow_dyn,
        shoulder_lift_deg=-1.5 + 4.5 * carry_w,
    )
    core.set_cascading_finger_curls(
        arm, True,
        preset=fp["right_rest"],
        preset_b=fp["right_grip"],
        blend_b=grip_phase,
        ripple_phase=p * math.pi * 2.0,
        ripple_amp=0.065 * (1.0 - holding_env),
    )


def eval_seated_overhead_stretch_yawn(arm, t: float, duration: float, spec: Dict[str, Any]):
    p = max(0.0, min(1.0, t / max(duration, 1e-5)))
    tracks = spec["tracks"]
    lag = spec["lag_sec"]
    blg = spec["bone_lag_gain"]
    fp = spec["finger_presets"]

    ar1 = tracks["arch"].evaluate(core.seg_time(t, blg["J_Bip_C_Spine"]["seg"], duration, False, lag))
    ar2 = tracks["arch"].evaluate(core.seg_time(t, blg["J_Bip_C_Chest"]["seg"], duration, False, lag))
    ar3 = tracks["arch"].evaluate(core.seg_time(t, blg["J_Bip_C_UpperChest"]["seg"], duration, False, lag))
    yw4 = tracks["yawn"].evaluate(core.seg_time(t, blg["J_Bip_C_Neck"]["seg"], duration, False, lag))
    yw5 = tracks["yawn"].evaluate(core.seg_time(t, blg["J_Bip_C_Head"]["seg"], duration, False, lag))

    ar1_pos = core.smooth_max(0.0, ar1, k=0.03)
    ar2_pos = core.smooth_max(0.0, ar2, k=0.03)
    ar3_pos = core.smooth_max(0.0, ar3, k=0.03)
    leg_life = core.seated_leg_life_offsets(t, duration, spec["loop"], spec["name"])
    apply_seated_lower_body(arm, 1.0, hip_offset_extra_u=Vector((0.012 * ar1_pos, 0.0, 0.0)), hip_roll=-1.8 * ar1_pos, leg_life=leg_life)
    core.apply_char_euler(arm, "J_Bip_C_Spine", 4.5 + blg["J_Bip_C_Spine"]["gain"] * ar1, 4.2 * ar1_pos, -3.8 * ar1_pos)
    core.apply_char_euler(arm, "J_Bip_C_Chest", 2.2 + blg["J_Bip_C_Chest"]["gain"] * ar2, 3.8 * ar2_pos, -3.2 * ar2_pos)
    core.apply_char_euler(arm, "J_Bip_C_UpperChest", 1.5 + blg["J_Bip_C_UpperChest"]["gain"] * ar3, 2.5 * ar3_pos, -1.8 * ar3_pos)
    core.apply_char_euler(arm, "J_Bip_C_Neck", -1.5 + blg["J_Bip_C_Neck"]["gain"] * yw4, -3.5 * yw4, 4.2 * yw4)
    core.apply_char_euler(arm, "J_Bip_C_Head", -2.5 + blg["J_Bip_C_Head"]["gain"] * yw5, -5.2 * yw5, 6.8 * yw5)
    bpy.context.view_layer.update()

    l_wrist = tracks["l_wrist"].evaluate(t)
    r_wrist = tracks["r_wrist"].evaluate(t)

    r_up_w = core.smooth_step_range(r_wrist.y, 0.76, 1.24)
    l_up_w = core.smooth_step_range(l_wrist.y, 0.76, 1.18)

    l_palm, l_fdir = core.eval_hand_pose("stretch_l_rest", "stretch_l_up", l_up_w)
    r_palm, r_fdir = core.eval_hand_pose("stretch_r_rest", "stretch_r_up", r_up_w)

    l_sh_u = core.b2u_pos(arm.pose.bones["J_Bip_L_UpperArm"].head)
    r_sh_u = core.b2u_pos(arm.pose.bones["J_Bip_R_UpperArm"].head)
    l_elbow = core.compute_dynamic_elbow_pole(l_sh_u, l_wrist, is_right=False, flare=0.38, back_bias=0.14, drop_bias=0.22)
    r_elbow = core.compute_dynamic_elbow_pole(r_sh_u, r_wrist, is_right=True, flare=0.36, back_bias=0.12, drop_bias=0.20)
    l_elbow.y = core.smooth_max(l_elbow.y, 0.74, k=0.015)
    r_elbow.y = core.smooth_max(r_elbow.y, 0.74, k=0.015)

    core.solve_arm_ik_world(
        arm, is_right=False,
        wrist_target_u=l_wrist,
        palm_normal_u=l_palm,
        finger_dir_u=l_fdir,
        elbow_pole_u=l_elbow,
        shoulder_lift_deg=-2.0 + 19.5 * l_up_w,
    )
    core.solve_arm_ik_world(
        arm, is_right=True,
        wrist_target_u=r_wrist,
        palm_normal_u=r_palm,
        finger_dir_u=r_fdir,
        elbow_pole_u=r_elbow,
        shoulder_lift_deg=-2.0 + 25.0 * r_up_w,
    )
    core.set_cascading_finger_curls(
        arm, False, preset=fp["left_rest"], preset_b=fp["left_stretch"], blend_b=l_up_w,
        ripple_phase=p * math.pi * 3.0, ripple_amp=0.085 * l_up_w,
    )
    core.set_cascading_finger_curls(
        arm, True, preset=fp["right_rest"], preset_b=fp["right_stretch"], blend_b=r_up_w,
        ripple_phase=p * math.pi * 3.0 + 0.8, ripple_amp=0.095 * r_up_w,
    )


def eval_standup_wave_and_sit(arm, t: float, duration: float, spec: Dict[str, Any]):
    p = max(0.0, min(1.0, t / max(duration, 1e-5)))
    tracks = spec["tracks"]
    lag = spec["lag_sec"]
    blg = spec["bone_lag_gain"]
    fp = spec["finger_presets"]

    stand_t = tracks["stand_env"]
    contra_t = tracks["contra"]
    lean_t = tracks["fwd_lean"]

    st0 = stand_t.evaluate(t)
    st1 = stand_t.evaluate(core.seg_time(t, blg["J_Bip_C_Spine"]["seg"], duration, False, lag))
    st2 = stand_t.evaluate(core.seg_time(t, blg["J_Bip_C_Chest"]["seg"], duration, False, lag))
    st3 = stand_t.evaluate(core.seg_time(t, blg["J_Bip_C_UpperChest"]["seg"], duration, False, lag))
    st4 = stand_t.evaluate(core.seg_time(t, blg["J_Bip_C_Neck"]["seg"], duration, False, lag))
    st5 = stand_t.evaluate(core.seg_time(t, blg["J_Bip_C_Head"]["seg"], duration, False, lag))

    ct0 = contra_t.evaluate(t)
    ct1 = contra_t.evaluate(core.seg_time(t, blg["J_Bip_C_Spine"]["seg"], duration, False, lag))
    ct2 = contra_t.evaluate(core.seg_time(t, blg["J_Bip_C_Chest"]["seg"], duration, False, lag))
    ct4 = contra_t.evaluate(core.seg_time(t, blg["J_Bip_C_Neck"]["seg"], duration, False, lag))
    ct5 = contra_t.evaluate(core.seg_time(t, blg["J_Bip_C_Head"]["seg"], duration, False, lag))

    fl1 = lean_t.evaluate(core.seg_time(t, blg["J_Bip_C_Spine"]["seg"], duration, False, lag))
    fl2 = lean_t.evaluate(core.seg_time(t, blg["J_Bip_C_Chest"]["seg"], duration, False, lag))

    sit_blend = core.clamp01(1.0 - st0)
    hip_extra = Vector((-0.032 * ct0, -0.020 * ct0, 0.018 * fl1))
    base_hip_u = Vector((0.0, -0.370, dc.CHAIR_Z)) * sit_blend + hip_extra
    core.set_hips_offset_unity(
        arm,
        base_hip_u,
        pitch_deg=3.5 * fl1 - 1.2 * ct0,
        yaw_deg=-7.5 * ct0,
        roll_deg=3.6 * ct0,
    )
    bpy.context.view_layer.update()

    seat_l_ankle = Vector((-0.085, 0.102, 0.242))
    seat_r_ankle = Vector((0.085, 0.102, 0.242))
    stand_l_ankle = Vector((-0.072, REST_ANKLE_Y, 0.012))
    stand_r_ankle = Vector((0.128, REST_ANKLE_Y, 0.048))
    ankle_blend = core.quintic(st0)
    l_ankle_u = seat_l_ankle.lerp(stand_l_ankle, ankle_blend)
    r_ankle_u = seat_r_ankle.lerp(stand_r_ankle, ankle_blend)
    floor_min_y = 0.102 + (REST_ANKLE_Y - 0.102) * ankle_blend

    l_foot_yaw = -2.0 * sit_blend - 6.0 * ct0
    r_foot_yaw = 2.0 * sit_blend + 11.0 * ct0
    knee_y = 0.48 + 0.05 * st0
    core.solve_leg_ik_world(
        arm, is_right=False,
        ankle_target_u=l_ankle_u,
        foot_forward_u=core.rot_y_unity(Vector((0.0, 0.0, 1.0)), l_foot_yaw),
        knee_pole_u=Vector((l_ankle_u.x * 0.85, knee_y, l_ankle_u.z + 0.44)),
        rest_ankle_y=floor_min_y,
        toe_pitch_deg=0.0,
    )
    core.solve_leg_ik_world(
        arm, is_right=True,
        ankle_target_u=r_ankle_u,
        foot_forward_u=core.rot_y_unity(Vector((0.0, 0.0, 1.0)), r_foot_yaw),
        knee_pole_u=Vector((r_ankle_u.x * 0.85, knee_y, r_ankle_u.z + 0.44)),
        rest_ankle_y=floor_min_y,
        toe_pitch_deg=0.0,
    )

    wave_sway = math.sin(2.0 * math.pi * 1.15 * max(0.0, t - 1.35)) * ct1
    core.apply_char_euler(arm, "J_Bip_C_Spine", 4.5 * (1.0 - st1) + 13.5 * fl1 - 2.0 * ct1, 5.5 * ct1 + 1.8 * wave_sway, -4.2 * ct1 - 1.5 * wave_sway)
    core.apply_char_euler(arm, "J_Bip_C_Chest", 2.2 * (1.0 - st2) + 6.5 * fl2 - 1.5 * ct2, 4.5 * ct2 + 1.5 * wave_sway, -2.5 * ct2)
    core.apply_char_euler(arm, "J_Bip_C_UpperChest", 1.5 * (1.0 - st3), 2.0 * ct2, 0.0)
    core.apply_char_euler(arm, "J_Bip_C_Neck", -1.5 * (1.0 - st4) - 2.0 * ct4, -3.5 * ct4, 3.8 * ct4 + 1.2 * wave_sway)
    core.apply_char_euler(arm, "J_Bip_C_Head", -2.5 * (1.0 - st5) - 2.5 * ct5, -5.5 * ct5, 7.2 * ct5 + 2.2 * wave_sway)
    bpy.context.view_layer.update()

    l_wrist = core.apply_chest_follow(arm, tracks["l_wrist"].evaluate(t), factor=0.30 * st0)
    r_wrist = core.apply_chest_follow(arm, tracks["r_wrist"].evaluate(t), factor=0.30 * st0)

    # Smooth elbow desk-clearance clamp over a ~0.15s transition window (no hard sit_blend > 0.45 switch)
    desk_clamp_w = core.smooth_step_range(sit_blend, 0.35, 0.55)

    # Left off-hand: graceful waist/skirt poise via quaternion SLERP
    l_poise_w = core.smooth_step_range(ct0, 0.0, 1.0)
    l_palm, l_fdir = core.eval_hand_pose("stand_l_rest", "stand_l_poise", l_poise_w)

    l_sh_u = core.b2u_pos(arm.pose.bones["J_Bip_L_UpperArm"].head)
    l_elbow = core.compute_dynamic_elbow_pole(l_sh_u, l_wrist, is_right=False, flare=0.32, back_bias=0.22, drop_bias=0.22)
    l_elbow.y = l_elbow.y + desk_clamp_w * (core.smooth_max(l_elbow.y, 0.735, k=0.015) - l_elbow.y)

    core.solve_arm_ik_world(
        arm, is_right=False,
        wrist_target_u=l_wrist,
        palm_normal_u=l_palm,
        finger_dir_u=l_fdir,
        elbow_pole_u=l_elbow,
        shoulder_lift_deg=-2.0 + 3.0 * l_poise_w,
    )

    # Right waving arm: quaternion SLERP + smooth elbow clamp
    r_wave_w = core.smooth_step_range(r_wrist.y, 0.85, 1.37)
    r_palm, r_fdir = core.eval_hand_pose("stand_r_rest", "stand_r_wave", r_wave_w)

    r_sh_u = core.b2u_pos(arm.pose.bones["J_Bip_R_UpperArm"].head)
    r_elbow = core.compute_dynamic_elbow_pole(r_sh_u, r_wrist, is_right=True, flare=0.24, back_bias=0.12, drop_bias=0.35)
    r_elbow.y = r_elbow.y + desk_clamp_w * (core.smooth_max(r_elbow.y, 0.735, k=0.015) - r_elbow.y)

    core.solve_arm_ik_world(
        arm, is_right=True,
        wrist_target_u=r_wrist,
        palm_normal_u=r_palm,
        finger_dir_u=r_fdir,
        elbow_pole_u=r_elbow,
        shoulder_lift_deg=-1.8 + 14.5 * r_wave_w,
        shoulder_fwd_deg=6.0 * r_wave_w,
    )
    core.set_cascading_finger_curls(
        arm, False, preset=fp["left_rest"], preset_b=fp["left_stand"], blend_b=l_poise_w,
        ripple_phase=p * math.pi * 2.0, ripple_amp=0.070,
    )
    core.set_cascading_finger_curls(
        arm, True, preset=fp["right_rest"], preset_b=fp["right_wave"], blend_b=r_wave_w,
        ripple_phase=p * math.pi * 6.0, ripple_amp=0.095 * r_wave_w,
    )


def eval_seated_chat_listen(arm, t: float, duration: float, spec: Dict[str, Any]):
    tracks = spec["tracks"]
    lag = spec["lag_sec"]
    blg = spec["bone_lag_gain"]
    fp = spec["finger_presets"]
    nod_t = tracks["nod"]
    tilt_t = tracks["tilt"]
    yaw_t = tracks["yaw"]

    def nod(bname: str) -> float:
        return nod_t.evaluate(core.seg_time(t, blg[bname]["seg"], duration, True, lag))

    def tlt(bname: str) -> float:
        return tilt_t.evaluate(core.seg_time(t, blg[bname]["seg"], duration, True, lag))

    def yaw(bname: str) -> float:
        return yaw_t.evaluate(core.seg_time(t, blg[bname]["seg"], duration, True, lag))

    leg_life = core.seated_leg_life_offsets(t, duration, spec["loop"], spec["name"])
    apply_seated_lower_body(arm, 1.0, hip_roll=0.45 + 0.35 * math.sin(2.0 * math.pi * t / duration), leg_life=leg_life)
    core.apply_char_euler(arm, "J_Bip_C_Spine", 8.2 + blg["J_Bip_C_Spine"]["gain"] * nod("J_Bip_C_Spine"), yaw("J_Bip_C_Spine") * 0.35, -0.4 + 0.15 * tlt("J_Bip_C_Spine"))
    core.apply_char_euler(arm, "J_Bip_C_Chest", 4.4 + blg["J_Bip_C_Chest"]["gain"] * nod("J_Bip_C_Chest"), yaw("J_Bip_C_Chest") * 0.35, 0.0)
    core.apply_char_euler(arm, "J_Bip_C_UpperChest", 2.2 + blg["J_Bip_C_UpperChest"]["gain"] * nod("J_Bip_C_UpperChest"), 0.0, 0.0)
    core.apply_char_euler(arm, "J_Bip_C_Neck", -2.0 + blg["J_Bip_C_Neck"]["gain"] * nod("J_Bip_C_Neck"), yaw("J_Bip_C_Neck") * 0.50, tlt("J_Bip_C_Neck") * 0.52)
    core.apply_char_euler(arm, "J_Bip_C_Head", -3.0 + blg["J_Bip_C_Head"]["gain"] * nod("J_Bip_C_Head"), yaw("J_Bip_C_Head") * 0.85, tlt("J_Bip_C_Head"))
    bpy.context.view_layer.update()

    nod_pos = core.smooth_max(0.0, nod("J_Bip_C_Chest"), k=0.05)
    nod_lift = nod_pos * 0.006
    l_palm, l_fdir = core.eval_hand_pose("chat_l")
    r_palm, r_fdir = core.eval_hand_pose("chat_r")
    core.solve_arm_ik_world(
        arm, is_right=False,
        wrist_target_u=Vector((-0.076, 0.749 + nod_lift * 0.35, 0.236)),
        palm_normal_u=l_palm,
        finger_dir_u=l_fdir,
        elbow_pole_u=Vector((-0.29, 0.735, 0.02)),
        shoulder_lift_deg=-2.0 + 0.8 * nod_pos,
    )
    core.solve_arm_ik_world(
        arm, is_right=True,
        wrist_target_u=Vector((0.066, 0.756 + nod_lift, 0.246)),
        palm_normal_u=r_palm,
        finger_dir_u=r_fdir,
        elbow_pole_u=Vector((0.29, 0.735, 0.02)),
        shoulder_lift_deg=-1.8 + 1.0 * nod_pos,
    )
    ripple = 2.0 * math.pi * (t / duration)
    core.set_cascading_finger_curls(arm, False, preset=fp["left"], ripple_phase=ripple, ripple_amp=0.075)
    core.set_cascading_finger_curls(arm, True, preset=fp["right"], ripple_phase=ripple + 0.7, ripple_amp=0.085)


def eval_desk_headrest_asmr_loop(arm, t: float, duration: float, spec: Dict[str, Any]):
    tracks = spec["tracks"]
    lag = spec["lag_sec"]
    blg = spec["bone_lag_gain"]
    breath_t = tracks["breath"]
    sway_t = tracks["sway"]

    def br(bname: str) -> float:
        return breath_t.evaluate(core.seg_time(t, blg[bname]["seg"], duration, True, lag))

    def msw(bname: str) -> float:
        return sway_t.evaluate(core.seg_time(t, blg[bname]["seg"], duration, True, lag))

    leg_life = core.seated_leg_life_offsets(t, duration, spec["loop"], spec["name"])
    apply_seated_lower_body(arm, 1.0, hip_offset_extra_u=Vector((0.0, -0.026, 0.046)), hip_pitch=7.5, leg_life=leg_life)
    core.apply_char_euler(arm, "J_Bip_C_Spine", 23.5 + br("J_Bip_C_Spine") * blg["J_Bip_C_Spine"]["gain"], 0.0, 0.0)
    core.apply_char_euler(arm, "J_Bip_C_Chest", 20.5 + br("J_Bip_C_Chest") * blg["J_Bip_C_Chest"]["gain"], 0.0, 0.0)
    core.apply_char_euler(arm, "J_Bip_C_UpperChest", 15.0 + br("J_Bip_C_UpperChest") * blg["J_Bip_C_UpperChest"]["gain"], 0.0, 0.0)
    core.apply_char_euler(arm, "J_Bip_C_Neck", -21.5, -1.5 + msw("J_Bip_C_Neck") * blg["J_Bip_C_Neck"]["gain"], 3.0 + msw("J_Bip_C_Neck") * 0.55)
    core.apply_char_euler(arm, "J_Bip_C_Head", -28.0 + br("J_Bip_C_Head") * blg["J_Bip_C_Head"]["gain"], -3.5 + msw("J_Bip_C_Head") * 1.55, 7.5 + msw("J_Bip_C_Head") * 0.90)
    bpy.context.view_layer.update()

    r_palm, r_fdir = core.eval_hand_pose("asmr_r")
    l_palm, l_fdir = core.eval_hand_pose("asmr_l")
    core.solve_arm_ik_world(
        arm, is_right=True,
        wrist_target_u=Vector((-0.056, 0.749, 0.364)),
        palm_normal_u=r_palm,
        finger_dir_u=r_fdir,
        elbow_pole_u=Vector((0.28, 0.786, 0.240)),
        shoulder_lift_deg=0.0,
    )
    core.solve_arm_ik_world(
        arm, is_right=False,
        wrist_target_u=Vector((0.052, 0.782 + br("J_Bip_C_Chest") * 0.0012, 0.364)),
        palm_normal_u=l_palm,
        finger_dir_u=l_fdir,
        elbow_pole_u=Vector((-0.28, 0.790, 0.245)),
        shoulder_lift_deg=0.0,
    )
    bf = 0.012 * br("J_Bip_C_Chest")
    core.set_finger_curls_raw(arm, False, 0.18 + bf * 0.5, 0.28 + bf, 0.34 + bf, 0.40 + bf, 0.46 + bf, thumb_opp=0.14, splay=0.025)
    core.set_finger_curls_raw(arm, True, 0.05 + bf * 0.4, 0.11 + bf * 0.6, 0.15 + bf * 0.6, 0.19 + bf * 0.6, 0.23 + bf * 0.6, thumb_opp=-0.04, splay=0.03)


# ---------------------------------------------------------------------------
# Metrics, Verification Hooks & Clip Registry
# ---------------------------------------------------------------------------

def measure_frame_metrics(arm) -> dict:
    hips = arm.pose.bones["J_Bip_C_Hips"]
    head = arm.pose.bones["J_Bip_C_Head"]
    l_arm_lo = arm.pose.bones["J_Bip_L_LowerArm"]
    r_arm_lo = arm.pose.bones["J_Bip_R_LowerArm"]
    l_hand = arm.pose.bones["J_Bip_L_Hand"]
    r_hand = arm.pose.bones["J_Bip_R_Hand"]
    l_foot = arm.pose.bones["J_Bip_L_Foot"]
    r_foot = arm.pose.bones["J_Bip_R_Foot"]
    l_idx = arm.pose.bones["J_Bip_L_Index3"]
    r_idx = arm.pose.bones["J_Bip_R_Index3"]

    def vec_u(v):
        u = core.b2u_pos(v)
        return [round(u.x, 4), round(u.y, 4), round(u.z, 4)]

    l_palm_u = core.b2u_dir(l_hand.matrix.to_3x3() @ Vector((0.0, 0.0, -1.0)))
    r_palm_u = core.b2u_dir(r_hand.matrix.to_3x3() @ Vector((0.0, 0.0, -1.0)))

    return {
        "hips_u": vec_u(hips.head),
        "head_u": vec_u(head.head),
        "left_elbow_u": vec_u(l_arm_lo.head),
        "right_elbow_u": vec_u(r_arm_lo.head),
        "left_lowerarm_u": vec_u(0.5 * (l_arm_lo.head + l_hand.head)),
        "right_lowerarm_u": vec_u(0.5 * (r_arm_lo.head + r_hand.head)),
        "left_hand_u": vec_u(l_hand.head),
        "right_hand_u": vec_u(r_hand.head),
        "left_index3_u": vec_u(l_idx.tail),
        "right_index3_u": vec_u(r_idx.tail),
        "left_foot_u": vec_u(l_foot.head),
        "right_foot_u": vec_u(r_foot.head),
        "left_palm_y_u": round(l_palm_u.y, 3),
        "right_palm_y_u": round(r_palm_u.y, 3),
    }


def _on_mellow_frame(arm, k: int, t: float, frame_count: int, spec: Dict[str, Any], state: Dict[str, Any]):
    samples = state.setdefault("samples", [])
    if k in (0, frame_count // 4, frame_count // 2, (3 * frame_count) // 4, frame_count - 1):
        m = measure_frame_metrics(arm)
        m["t"] = round(t, 3)
        samples.append(m)


def _eval_and_measure(arm, clip_name: str, t: float, duration: float, spec: Dict[str, Any]) -> dict:
    core.reset_pose(arm)
    CLIP_REGISTRY[clip_name]["eval"](arm, t, duration, spec)
    bpy.context.view_layer.update()
    return measure_frame_metrics(arm)


def _post_mellow_clip(arm, clip_name: str, duration: float, spec: Dict[str, Any], frame_count: int, state: Dict[str, Any]):
    clip_samples = state.get("samples", [])
    is_loop = bool(spec["loop"])

    if clip_name == "Desk_HeadRest_ASMR_Loop":
        for smp in clip_samples:
            assert abs(smp["left_hand_u"][0]) <= 0.15 and abs(smp["right_hand_u"][0]) <= 0.15, f"ASMR hands splayed: {smp}"
            assert 0.760 <= smp["left_hand_u"][1] <= 0.805, f"ASMR left hand height out of bounds: {smp}"
            assert 0.732 <= smp["right_hand_u"][1] <= 0.770, f"ASMR right hand height out of bounds: {smp}"
            assert smp["left_elbow_u"][1] >= 0.730 and smp["right_elbow_u"][1] >= 0.725, f"ASMR elbows clipping desk: {smp}"
            assert smp["left_lowerarm_u"][1] >= 0.738 and smp["right_lowerarm_u"][1] >= 0.725, f"ASMR forearms clipping desk: {smp}"
            assert smp["left_index3_u"][1] >= 0.715 and smp["right_index3_u"][1] >= 0.714, f"ASMR fingertips dipping below mat: {smp}"
            assert smp["left_index3_u"][0] > smp["left_hand_u"][0] + 0.08 and smp["left_index3_u"][2] > smp["left_hand_u"][2], f"ASMR left hand not draped: {smp}"
            assert smp["right_index3_u"][2] > smp["right_hand_u"][2] + 0.02, f"ASMR right hand not forward: {smp}"

    if clip_name == "Seated_Typing_CAD":
        r_tips, l_tips = [], []
        for ts in (0.05, 0.37, 0.91, 1.83):
            ms = _eval_and_measure(arm, clip_name, ts, duration, spec)
            lh = Vector(ms["left_hand_u"])
            rh = Vector(ms["right_hand_u"])
            assert 0.735 <= lh.y <= 0.835 and 0.735 <= rh.y <= 0.835, f"Typing wrist Y out of range at t={ts}: {ms}"
            assert (lh - PLUSHIE_POS_U).length > 0.12, f"Typing left hand too close to plushie at t={ts}"
            assert (rh - TEACUP_BASE_U).length > 0.10, f"Typing right hand too close to teacup at t={ts}"
            l_tips.append(Vector(ms["left_index3_u"]))
            r_tips.append(Vector(ms["right_index3_u"]))
        max_dl = max((l_tips[i] - l_tips[i - 1]).length for i in range(1, len(l_tips)))
        max_dr = max((r_tips[i] - r_tips[i - 1]).length for i in range(1, len(r_tips)))
        assert max_dl > 0.008 and max_dr > 0.008, f"Typing fingertip motion too small: L={max_dl:.4f}, R={max_dr:.4f}"

    if clip_name == "Seated_Overhead_Stretch_Yawn":
        ms = _eval_and_measure(arm, clip_name, 2.1, duration, spec)
        asym = abs(ms["left_hand_u"][1] - ms["right_hand_u"][1]) + abs(abs(ms["left_hand_u"][0]) - abs(ms["right_hand_u"][0]))
        assert asym > 0.06, f"Stretch_Yawn still too mirror-symmetric (asym={asym:.4f}): {ms}"
        ms_set = _eval_and_measure(arm, clip_name, 3.85, duration, spec)
        assert ms_set["left_hand_u"][1] <= 0.765 and ms_set["right_hand_u"][1] <= 0.765, (
            f"Stretch_Yawn hands popped up during desk settle: {ms_set}"
        )

    if clip_name == "StandUp_Wave_And_Sit":
        for k_chk in range(0, frame_count, 3):
            t_chk = k_chk * duration / (frame_count - 1)
            ms_chk = _eval_and_measure(arm, clip_name, t_chk, duration, spec)
            assert ms_chk["left_foot_u"][1] >= 0.098 and ms_chk["right_foot_u"][1] >= 0.098, (
                f"StandUp_Wave foot sunk below floor at t={t_chk:.2f}s: {ms_chk}"
            )
        ms_peak = _eval_and_measure(arm, clip_name, 2.5, duration, spec)
        assert 0.132 <= ms_peak["left_foot_u"][1] <= 0.142 and 0.132 <= ms_peak["right_foot_u"][1] <= 0.142, (
            f"StandUp_Wave feet not grounded flush at standing peak t=2.5s: {ms_peak}"
        )

    print(f"[MellowAnims] Authored '{clip_name}' ({duration:.1f}s, {frame_count} frames, loop={is_loop}): mid={clip_samples[2]}")
    return clip_samples


CLIP_ORDER = [
    ("Seated_Idle_Breathe", eval_seated_idle_breathe),
    ("Seated_Typing_CAD", eval_seated_typing_cad),
    ("Seated_Sip_Tea", eval_seated_sip_tea),
    ("Seated_Overhead_Stretch_Yawn", eval_seated_overhead_stretch_yawn),
    ("StandUp_Wave_And_Sit", eval_standup_wave_and_sit),
    ("Seated_Chat_Listen", eval_seated_chat_listen),
    ("Desk_HeadRest_ASMR_Loop", eval_desk_headrest_asmr_loop),
]

CLIP_REGISTRY: Dict[str, Dict[str, Any]] = {
    name: {
        "spec": core.load_clip_spec(name),
        "eval": fn,
        "on_frame": _on_mellow_frame,
        "post_clip": _post_mellow_clip,
    }
    for name, fn in CLIP_ORDER
}


def evaluate_clip_pose(arm, clip_name: str, t: float, duration: float):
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
        min_frames=12,
    )
    print(f"[MellowAnims] Wrote kinematic verification metrics to {METRICS_PATH}")
    print(f"[MellowAnims] Exported GLB ({OUT_PATHS[0].stat().st_size / 1024:.1f} KB) to {len(OUT_PATHS)} projects")


if __name__ == "__main__":
    author_all()

"""
Stage B3 — Motion Cleaning, Segment-Direction Retargeting, Foot-Locking,
Finger Solving & Facial Expression Extraction
(tools/mocap/clean_and_solve_motion.py)

Pluggable motion solver supporting:
  - `--backend rtmw3d`: 133 whole-body 3D keypoints from `extract_video_pose3d.py`
  - `--backend smpl_npz`: SMPL / GVHMR / 4D-Humans 3D joint `.npz` exports

Pipeline:
  1. Confidence-aware gap interpolation + L/R label swap recovery (bone-length & velocity).
  2. Confidence-gated Hampel outlier rejection + confidence-weighted zero-phase
     Butterworth / Savitzky-Golay smoothing (`--smooth dance|subtle|raw`).
  3. Separate 3D segment-direction frames (pelvis from hips/knees plane, chest from
     shoulder-right + torso/neck axis, head from ears/eyes/nose), yaw-jump rejection
     (>90 deg/frame), and quaternion filtering.
  4. Measured limb unit directions + clavicle elevation from shoulder height relative to neck.
  5. Rebuilt ankles (`hip + thigh/shin * Miyuki lengths`), matching root clamp/offset,
     5-frame blended stance-foot locking (`ankle Y >= 0.1363m`), pelvis-reach pass
     (>= 3 deg knee bend), and whole-clip cyclic `--loop` root offset preserving seam locks.
  6. Pose-space resampling (`lerp` positions, `slerp` orientations) for true FPS / `--speed`,
     plus optional `--mirror` and `--static-camera` warning.
  7. 30-finger curls (MCP + PIP + DIP), per-finger splay from MCP rays, thumb opposition
     from thumb-tip-to-index distance, and face EAR/MAR -> `blinkLeft`/`blinkRight`/`aa`/`oh`.
"""

from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

import numpy as np

if __package__:
    from .motion_arkit52 import (
        ARKIT52_MIRROR_PAIRS,
        ARKIT52_NAME_TO_IDX,
        CANONICAL_ARKIT52_NAMES,
        COCO_FACE_START,
        RELAXED_CURLS,
        RELAXED_SPLAYS,
        RELAXED_THUMB_OPP,
        SMOOTH_PRESETS,
        _align_quat_hemisphere,
        _apply_mirror_to_solved,
        _clamp,
        _extract_hand_features_rtmw3d,
        _gaussian_smooth_1d,
        _normalize,
        _normalize_hold_prev,
        _quat_norm,
        _quintic,
        _rolling_percentile_1d,
        _shot_segments_from_mask,
        butterworth_zero_phase,
        compute_ear,
        confidence_weighted_preblend,
        detect_and_fix_lr_swaps,
        extract_arkit52_expressions_rtmw3d,
        extract_face_expressions_rtmw3d,
        hampel_filter_series,
        interpolate_low_confidence,
        map_ear_to_blink,
        one_euro_filter_series,
        smooth_confidence_series,
    )
    from .motion_ik_solver import (
        _apply_loop_seam_pose,
        _apply_loop_seam_to_ankles,
        _apply_paired_grounding_and_clearance,
        _blend_loop_array,
        _blend_loop_quat_array,
        _blender_quat_to_unity_axes,
        _bridge_shot_cuts_solved,
        _clamp_relative_child_frame,
        _compute_euler_from_axes,
        _compute_skirt_torso_wrist_clearance_u,
        _guard_world_head_downward_pitch,
        _limit_dir_angular_speed,
        _limit_quat_angular_speed,
        _mat3_to_quat_wxyz,
        _monotone_hermite_1d,
        _quat_conj,
        _quat_exp,
        _quat_log,
        _quat_mul,
        _quat_to_rotvec,
        _reject_yaw_jumps,
        _resample_solved_dict,
        _run_pelvis_reach_pass,
        _slerp_pair,
        _slerp_series,
        _slerp_unit_vec_pair,
        _soft_contain_xz,
        _solve_body_frames,
        _solve_limbs_and_ankles,
        _squad_series,
        _unity_basis_to_blender_quat,
        solve_foot_locking,
    )
    from .motion_loaders import (
        COCO_L_ANKLE,
        COCO_L_BIG_TOE,
        COCO_L_EAR,
        COCO_L_ELBOW,
        COCO_L_EYE,
        COCO_L_HAND_START,
        COCO_L_HEEL,
        COCO_L_HIP,
        COCO_L_KNEE,
        COCO_L_SHOULDER,
        COCO_L_WRIST,
        COCO_NOSE,
        COCO_R_ANKLE,
        COCO_R_BIG_TOE,
        COCO_R_EAR,
        COCO_R_ELBOW,
        COCO_R_EYE,
        COCO_R_HAND_START,
        COCO_R_HEEL,
        COCO_R_HIP,
        COCO_R_KNEE,
        COCO_R_SHOULDER,
        COCO_R_WRIST,
        HIP_HALF_W,
        HIP_SOCKET_DY,
        LOWER_ARM_LEN,
        LOWER_LEG_LEN,
        REST_ANKLE_Y,
        REST_HIPS_Y,
        REST_HIP_Z,
        SHOULDER_HALF_W,
        TORSO_LEN,
        UPPER_ARM_LEN,
        UPPER_LEG_LEN,
        _load_rtmw3d_canonical,
        _load_smpl_canonical,
        estimate_audio_bpm_wav,
    )
else:
    _MOCAP_DIR = str(Path(__file__).resolve().parent)
    if _MOCAP_DIR not in sys.path:
        sys.path.insert(0, _MOCAP_DIR)
    from motion_arkit52 import (
        ARKIT52_MIRROR_PAIRS,
        ARKIT52_NAME_TO_IDX,
        CANONICAL_ARKIT52_NAMES,
        COCO_FACE_START,
        RELAXED_CURLS,
        RELAXED_SPLAYS,
        RELAXED_THUMB_OPP,
        SMOOTH_PRESETS,
        _align_quat_hemisphere,
        _apply_mirror_to_solved,
        _clamp,
        _extract_hand_features_rtmw3d,
        _gaussian_smooth_1d,
        _normalize,
        _normalize_hold_prev,
        _quat_norm,
        _quintic,
        _rolling_percentile_1d,
        _shot_segments_from_mask,
        butterworth_zero_phase,
        compute_ear,
        confidence_weighted_preblend,
        detect_and_fix_lr_swaps,
        extract_arkit52_expressions_rtmw3d,
        extract_face_expressions_rtmw3d,
        hampel_filter_series,
        interpolate_low_confidence,
        map_ear_to_blink,
        one_euro_filter_series,
        smooth_confidence_series,
    )
    from motion_ik_solver import (
        _apply_loop_seam_pose,
        _apply_loop_seam_to_ankles,
        _apply_paired_grounding_and_clearance,
        _blend_loop_array,
        _blend_loop_quat_array,
        _blender_quat_to_unity_axes,
        _bridge_shot_cuts_solved,
        _clamp_relative_child_frame,
        _compute_euler_from_axes,
        _compute_skirt_torso_wrist_clearance_u,
        _guard_world_head_downward_pitch,
        _limit_dir_angular_speed,
        _limit_quat_angular_speed,
        _mat3_to_quat_wxyz,
        _monotone_hermite_1d,
        _quat_conj,
        _quat_exp,
        _quat_log,
        _quat_mul,
        _quat_to_rotvec,
        _reject_yaw_jumps,
        _resample_solved_dict,
        _run_pelvis_reach_pass,
        _slerp_pair,
        _slerp_series,
        _slerp_unit_vec_pair,
        _soft_contain_xz,
        _solve_body_frames,
        _solve_limbs_and_ankles,
        _squad_series,
        _unity_basis_to_blender_quat,
        solve_foot_locking,
    )
    from motion_loaders import (
        COCO_L_ANKLE,
        COCO_L_BIG_TOE,
        COCO_L_EAR,
        COCO_L_ELBOW,
        COCO_L_EYE,
        COCO_L_HAND_START,
        COCO_L_HEEL,
        COCO_L_HIP,
        COCO_L_KNEE,
        COCO_L_SHOULDER,
        COCO_L_WRIST,
        COCO_NOSE,
        COCO_R_ANKLE,
        COCO_R_BIG_TOE,
        COCO_R_EAR,
        COCO_R_ELBOW,
        COCO_R_EYE,
        COCO_R_HAND_START,
        COCO_R_HEEL,
        COCO_R_HIP,
        COCO_R_KNEE,
        COCO_R_SHOULDER,
        COCO_R_WRIST,
        HIP_HALF_W,
        HIP_SOCKET_DY,
        LOWER_ARM_LEN,
        LOWER_LEG_LEN,
        REST_ANKLE_Y,
        REST_HIPS_Y,
        REST_HIP_Z,
        SHOULDER_HALF_W,
        TORSO_LEN,
        UPPER_ARM_LEN,
        UPPER_LEG_LEN,
        _load_rtmw3d_canonical,
        _load_smpl_canonical,
        estimate_audio_bpm_wav,
    )


# ---------------------------------------------------------------------------
# Main Solver Orchestrator
# ---------------------------------------------------------------------------

def solve_motion(
    input_npz: Path,
    output_npz: Path,
    backend: str = "rtmw3d",
    loop: bool = False,
    smooth: str = "dance",
    butter_cutoff: Optional[float] = None,
    use_one_euro: bool = False,
    max_root_xz: float = 0.85,
    target_fps: float = 0.0,
    speed: float = 1.0,
    mirror: bool = False,
    no_face: bool = False,
    static_camera: bool = True,
    camera_mode: str = "auto",
    max_spin_deg_per_sec: float = 540.0,
    skirt_clearance: bool = True,
    audio_wav: Optional[Path] = None,
) -> dict:
    if not input_npz.exists():
        raise FileNotFoundError(f"Input pose file not found: {input_npz}")
    if speed <= 0.0:
        raise ValueError(f"--speed must be positive, got {speed}")
    if camera_mode not in ("auto", "static", "moving", "inplace"):
        raise ValueError(f"Unsupported --camera-mode '{camera_mode}' (expected auto, static, moving, or inplace).")

    if backend == "rtmw3d":
        canon = _load_rtmw3d_canonical(input_npz, adaptive_scale=(camera_mode != "inplace"))
    elif backend == "smpl_npz":
        canon = _load_smpl_canonical(input_npz)
    else:
        raise ValueError(f"Unsupported backend '{backend}' (expected rtmw3d or smpl_npz).")

    shot_cut_mask = np.asarray(canon.get("shot_cut_mask", np.zeros(0, dtype=bool)), dtype=bool)
    camera_zoom_ratio = float(canon.get("camera_zoom_ratio", 1.0))
    raw_hip_x_span = float(canon.get("raw_hip_x_span", 0.0))

    if camera_mode == "auto":
        if not static_camera:
            resolved_camera_mode = "inplace"
        elif backend == "rtmw3d" and (
            int(np.sum(shot_cut_mask)) > 0
            or camera_zoom_ratio >= 1.15
            or raw_hip_x_span > (max_root_xz * 1.45)
        ):
            resolved_camera_mode = "moving"
        else:
            resolved_camera_mode = "static"
    else:
        resolved_camera_mode = camera_mode

    if resolved_camera_mode == "static":
        print("[mocap-solve] Camera mode: static (frame-0 root centering).")
    elif resolved_camera_mode == "moving":
        print(
            f"[mocap-solve] Camera mode: moving (adaptive zoom scale={camera_zoom_ratio:.2f}x, "
            f"pan-compensated stage root, cuts={int(np.sum(shot_cut_mask))})."
        )
    else:
        print("[mocap-solve] Camera mode: inplace (root XZ locked to stage origin).")

    native_fps = float(canon.get("native_fps", canon["fps"]))
    out_fps = float(target_fps) if target_fps > 0.0 else float(canon["fps"])
    timestamps = np.asarray(canon["timestamps"], dtype=np.float64)

    joints_raw: Dict[str, np.ndarray] = canon["joints"]
    joint_scores_raw: Dict[str, np.ndarray] = canon["joint_scores"]
    t_len = joints_raw["hips"].shape[0]
    if t_len < 2:
        raise ValueError(f"Need at least 2 frames to solve motion (got {t_len}).")
    if len(shot_cut_mask) != t_len:
        shot_cut_mask = np.zeros(t_len, dtype=bool)
    segments = _shot_segments_from_mask(t_len, shot_cut_mask)

    # 1. Per-shot L/R label swap detection & recovery before temporal filtering (keeping hand features synced)
    joints_unswapped: Dict[str, np.ndarray] = {k: v.astype(np.float64).copy() for k, v in joints_raw.items()}
    scores_unswapped: Dict[str, np.ndarray] = {k: v.astype(np.float64).copy() for k, v in joint_scores_raw.items()}
    wrist_mask_all = np.zeros((t_len,), dtype=bool)
    lr_swaps_fixed = 0
    for s0, s1 in segments:
        j_sub = {k: v[s0:s1] for k, v in joints_raw.items()}
        sc_sub = {k: v[s0:s1] for k, v in joint_scores_raw.items()}
        seg_masks: Dict[str, np.ndarray] = {}
        j_fix, sc_fix, n_fix = detect_and_fix_lr_swaps(j_sub, sc_sub, swap_masks_out=seg_masks)
        lr_swaps_fixed += n_fix
        for k in joints_unswapped:
            joints_unswapped[k][s0:s1] = j_fix[k]
            scores_unswapped[k][s0:s1] = sc_fix[k]
        if "wrist" in seg_masks:
            wrist_mask_all[s0:s1] = seg_masks["wrist"]

    l_hand_conf_raw = canon["l_hand_conf"].copy()
    r_hand_conf_raw = canon["r_hand_conf"].copy()
    l_curls_raw = canon["l_curls"].copy()
    r_curls_raw = canon["r_curls"].copy()
    l_splays_raw = canon["l_splays"].copy()
    r_splays_raw = canon["r_splays"].copy()
    l_thumb_opp_raw = canon["l_thumb_opp"].copy()
    r_thumb_opp_raw = canon["r_thumb_opp"].copy()
    if bool(np.any(wrist_mask_all)):
        for l_arr, r_arr in (
            (l_hand_conf_raw, r_hand_conf_raw),
            (l_curls_raw, r_curls_raw),
            (l_splays_raw, r_splays_raw),
            (l_thumb_opp_raw, r_thumb_opp_raw),
        ):
            tmp_h = l_arr[wrist_mask_all].copy()
            l_arr[wrist_mask_all] = r_arr[wrist_mask_all]
            r_arr[wrist_mask_all] = tmp_h

    # 2. Per-shot confidence-gated Hampel + confidence-weighted zero-phase smoothing (no filter bleed across cuts)
    j_names = sorted(joints_unswapped.keys())
    j_stack = np.stack([joints_unswapped[n] for n in j_names], axis=1)
    s_stack = np.stack([scores_unswapped[n] for n in j_names], axis=1)
    j_smooth = np.empty_like(j_stack, dtype=np.float64)
    hampel_outliers = 0
    for s0, s1 in segments:
        j_s, h_s = smooth_confidence_series(
            j_stack[s0:s1], s_stack[s0:s1], fps=native_fps, smooth_preset=smooth,
            butter_cutoff=butter_cutoff, use_one_euro=use_one_euro,
        )
        j_smooth[s0:s1] = j_s
        hampel_outliers += h_s
    j: Dict[str, np.ndarray] = {name: j_smooth[:, idx] for idx, name in enumerate(j_names)}

    hand_sc_l = np.broadcast_to(l_hand_conf_raw[:, None], l_curls_raw.shape)
    hand_sc_r = np.broadcast_to(r_hand_conf_raw[:, None], r_curls_raw.shape)
    l_curls, _ = smooth_confidence_series(l_curls_raw, hand_sc_l, fps=native_fps, smooth_preset=smooth, butter_cutoff=6.5 if butter_cutoff is None else butter_cutoff)
    r_curls, _ = smooth_confidence_series(r_curls_raw, hand_sc_r, fps=native_fps, smooth_preset=smooth, butter_cutoff=6.5 if butter_cutoff is None else butter_cutoff)
    l_curls = np.clip(l_curls, 0.04, 1.10)
    r_curls = np.clip(r_curls, 0.04, 1.10)

    splay_sc_l = np.broadcast_to(l_hand_conf_raw[:, None], l_splays_raw.shape)
    splay_sc_r = np.broadcast_to(r_hand_conf_raw[:, None], r_splays_raw.shape)
    l_splays, _ = smooth_confidence_series(l_splays_raw, splay_sc_l, fps=native_fps, smooth_preset=smooth, butter_cutoff=6.0 if butter_cutoff is None else butter_cutoff)
    r_splays, _ = smooth_confidence_series(r_splays_raw, splay_sc_r, fps=native_fps, smooth_preset=smooth, butter_cutoff=6.0 if butter_cutoff is None else butter_cutoff)
    l_thumb_opp, _ = smooth_confidence_series(l_thumb_opp_raw, l_hand_conf_raw, fps=native_fps, smooth_preset=smooth, butter_cutoff=6.0 if butter_cutoff is None else butter_cutoff)
    r_thumb_opp, _ = smooth_confidence_series(r_thumb_opp_raw, r_hand_conf_raw, fps=native_fps, smooth_preset=smooth, butter_cutoff=6.0 if butter_cutoff is None else butter_cutoff)

    face_raw = canon["face_exprs"]
    arkit_raw_map = canon.get("face_arkit52")
    if no_face:
        zeros = np.zeros((t_len,), dtype=np.float64)
        expr_bl, expr_br, expr_aa, expr_oh = zeros, zeros.copy(), zeros.copy(), zeros.copy()
        expr_arkit52 = np.zeros((t_len, len(CANONICAL_ARKIT52_NAMES)), dtype=np.float64)
    else:
        ones_1d = np.ones((t_len,), dtype=np.float64)
        expr_bl, _ = smooth_confidence_series(face_raw["blinkLeft"], ones_1d, fps=native_fps, smooth_preset=smooth, butter_cutoff=8.0 if butter_cutoff is None else butter_cutoff)
        expr_br, _ = smooth_confidence_series(face_raw["blinkRight"], ones_1d, fps=native_fps, smooth_preset=smooth, butter_cutoff=8.0 if butter_cutoff is None else butter_cutoff)
        expr_aa, _ = smooth_confidence_series(face_raw["aa"], ones_1d, fps=native_fps, smooth_preset=smooth, butter_cutoff=8.0 if butter_cutoff is None else butter_cutoff)
        expr_oh, _ = smooth_confidence_series(face_raw["oh"], ones_1d, fps=native_fps, smooth_preset=smooth, butter_cutoff=8.0 if butter_cutoff is None else butter_cutoff)
        expr_bl = np.clip(expr_bl, 0.0, 1.0)
        expr_br = np.clip(expr_br, 0.0, 1.0)
        expr_aa = np.clip(expr_aa, 0.0, 1.0)
        expr_oh = np.clip(expr_oh, 0.0, 1.0)
        if arkit_raw_map:
            ark_mat = np.stack([arkit_raw_map[n] for n in CANONICAL_ARKIT52_NAMES], axis=-1)
            ark_sc = np.ones_like(ark_mat, dtype=np.float64)
            ark_sm, _ = smooth_confidence_series(ark_mat, ark_sc, fps=native_fps, smooth_preset=smooth, butter_cutoff=8.0 if butter_cutoff is None else butter_cutoff)
            expr_arkit52 = np.clip(ark_sm, 0.0, 1.0)
        else:
            expr_arkit52 = np.zeros((t_len, len(CANONICAL_ARKIT52_NAMES)), dtype=np.float64)

    # 3. Body frames (pelvis, chest, head quaternions + turn-safe & bang-safe limits) + limb directions + ankles + pelvis-reach
    frames = _solve_body_frames(
        j,
        fps=native_fps,
        smooth_preset=smooth,
        butter_cutoff=butter_cutoff,
        use_one_euro=use_one_euro,
        shot_cut_mask=shot_cut_mask,
        max_spin_deg_per_sec=max_spin_deg_per_sec,
        hip_w_rel=canon.get("hip_w_rel"),
        sh_w_rel=canon.get("sh_w_rel"),
    )
    limbs = _solve_limbs_and_ankles(
        j, frames, l_hand_conf_raw, r_hand_conf_raw,
        fps=native_fps, loop=loop, max_root_xz=max_root_xz,
        static_camera=(resolved_camera_mode != "inplace"),
        camera_mode=resolved_camera_mode,
        shot_cut_mask=shot_cut_mask,
        skirt_clearance=(skirt_clearance and smooth != "raw"),
        smooth_preset=smooth,
    )

    solved: Dict[str, np.ndarray] = {
        "hips_offset_u": limbs["hips_offset_u"],
        "q_pelvis_b": frames["q_pelvis_b"],
        "q_chest_b": frames["q_chest_b"],
        "q_head_b": frames["q_head_b"],
        "hip_euler_deg": frames["hip_euler_deg"],
        "torso_euler_deg": frames["torso_euler_deg"],
        "head_euler_deg": frames["head_euler_deg"],
        "l_shoulder_lift_deg": limbs["l_shoulder_lift_deg"],
        "r_shoulder_lift_deg": limbs["r_shoulder_lift_deg"],
        "l_upper_arm_dir_u": limbs["l_upper_arm_dir_u"],
        "r_upper_arm_dir_u": limbs["r_upper_arm_dir_u"],
        "l_forearm_dir_u": limbs["l_forearm_dir_u"],
        "r_forearm_dir_u": limbs["r_forearm_dir_u"],
        "l_thigh_dir_u": limbs["l_thigh_dir_u"],
        "r_thigh_dir_u": limbs["r_thigh_dir_u"],
        "l_shin_dir_u": limbs["l_shin_dir_u"],
        "r_shin_dir_u": limbs["r_shin_dir_u"],
        "l_ankle_u": limbs["l_ankle_u"],
        "r_ankle_u": limbs["r_ankle_u"],
        "l_stance": limbs["l_stance"],
        "r_stance": limbs["r_stance"],
        "l_knee_pole_u": limbs["l_knee_pole_u"],
        "r_knee_pole_u": limbs["r_knee_pole_u"],
        "l_foot_fwd_u": limbs["l_foot_fwd_u"],
        "r_foot_fwd_u": limbs["r_foot_fwd_u"],
        "l_toe_pitch_deg": limbs["l_toe_pitch_deg"],
        "r_toe_pitch_deg": limbs["r_toe_pitch_deg"],
        "l_wrist_u": limbs["l_wrist_u"],
        "r_wrist_u": limbs["r_wrist_u"],
        "l_elbow_pole_u": limbs["l_elbow_pole_u"],
        "r_elbow_pole_u": limbs["r_elbow_pole_u"],
        "l_palm_u": limbs["l_palm_u"],
        "r_palm_u": limbs["r_palm_u"],
        "l_finger_u": limbs["l_finger_u"],
        "r_finger_u": limbs["r_finger_u"],
        "l_curls": l_curls,
        "r_curls": r_curls,
        "l_splays": l_splays,
        "r_splays": r_splays,
        "l_thumb_opp": l_thumb_opp,
        "r_thumb_opp": r_thumb_opp,
        "expr_blink_left": expr_bl,
        "expr_blink_right": expr_br,
        "expr_aa": expr_aa,
        "expr_oh": expr_oh,
        "expr_arkit52": expr_arkit52,
    }

    # 3b. Smooth geodesic pose bridge across camera shot cuts (eliminates 1-frame teleport pops)
    shot_cuts_bridged = 0
    if bool(np.any(shot_cut_mask)):
        solved, shot_cuts_bridged = _bridge_shot_cuts_solved(
            solved,
            shot_cut_mask,
            bridge_radius=3,
            fps=native_fps,
            max_spin_deg_per_sec=(max_spin_deg_per_sec if smooth != "raw" else 0.0),
        )

    # 4. Pose-space C1 Squad/Monotone-Hermite resampling to out_fps / speed when timestamps differ or speed != 1.0
    dt_diffs = np.diff(timestamps)
    expected_dt = 1.0 / max(1.0, out_fps)
    needs_resample = (
        abs(speed - 1.0) > 1e-4
        or abs(out_fps - native_fps) > 1e-3
        or (len(dt_diffs) > 0 and float(np.max(np.abs(dt_diffs - expected_dt))) > 0.002)
    )
    if needs_resample:
        solved, t_out = _resample_solved_dict(solved, timestamps, target_fps=out_fps, speed=speed)
    else:
        t_out = t_len

    if loop:
        loop_bf = min(12, max(4, t_out // 10))
        solved = _apply_loop_seam_pose(solved, loop_bf)
    else:
        loop_bf = 0

    if mirror:
        solved = _apply_mirror_to_solved(solved)

    output_npz.parent.mkdir(parents=True, exist_ok=True)
    save_payload: Dict[str, object] = {
        "fps": np.float64(out_fps),
        "native_fps": np.float64(native_fps),
        "frame_count": np.int32(t_out),
        "loop": np.bool_(loop),
        "has_face": np.bool_(not no_face),
        "rest_hips_y": np.float32(REST_HIPS_Y),
        "rest_ankle_y": np.float32(REST_ANKLE_Y),
        "expr_arkit52_names": np.array(CANONICAL_ARKIT52_NAMES, dtype="<U32"),
    }
    for k, v in solved.items():
        if v.dtype == bool:
            save_payload[k] = v.astype(bool)
        else:
            save_payload[k] = v.astype(np.float32)
    np.savez_compressed(output_npz, **save_payload)

    # Compute rich Upgrade 3 motion QA metrics
    min_y_series = np.minimum(solved["l_ankle_u"][:, 1], solved["r_ankle_u"][:, 1])
    min_ankle_y = float(np.min(min_y_series))
    floor_pen_frames = int(np.sum(min_y_series < (REST_ANKLE_Y - 1e-4)))
    levitation_ratio = float(np.mean(min_y_series > (REST_ANKLE_Y + 0.045)))

    max_slide_m = 0.0
    for ank_arr, st_mask in ((solved["l_ankle_u"], solved["l_stance"]), (solved["r_ankle_u"], solved["r_stance"])):
        k = 0
        while k < t_out:
            if st_mask[k]:
                s0 = k
                while k < t_out and st_mask[k]:
                    k += 1
                if k - s0 >= 2:
                    pts = ank_arr[s0:k, [0, 2]]
                    slide = float(np.max(np.linalg.norm(pts - pts[0:1], axis=-1)))
                    if slide > max_slide_m:
                        max_slide_m = slide
            else:
                k += 1

    qp_out = _align_quat_hemisphere(solved["q_pelvis_b"])
    if t_out >= 2:
        dots = np.clip(np.abs(np.sum(qp_out[:-1] * qp_out[1:], axis=-1)), 0.0, 1.0)
        max_pelvis_step_deg = float(np.degrees(2.0 * np.arccos(np.min(dots))))
    else:
        max_pelvis_step_deg = 0.0

    bpm_info = estimate_audio_bpm_wav(audio_wav) if audio_wav is not None else None

    summary = {
        "backend": backend,
        "input_npz": str(input_npz.resolve()),
        "output_npz": str(output_npz.resolve()),
        "fps": round(out_fps, 4),
        "native_fps": round(native_fps, 4),
        "speed": round(speed, 4),
        "smooth": smooth,
        "mirror": bool(mirror),
        "no_face": bool(no_face),
        "static_camera": bool(resolved_camera_mode != "inplace"),
        "camera_mode_resolved": resolved_camera_mode,
        "camera_zoom_ratio": round(camera_zoom_ratio, 3),
        "frame_count": int(t_out),
        "duration_seconds": round((t_out - 1) / max(1e-3, out_fps), 4),
        "loop": bool(loop),
        "loop_blend_frames": int(loop_bf),
        "lr_swaps_fixed": int(lr_swaps_fixed),
        "yaw_jumps_rejected": int(frames["yaw_jumps_rejected"]),
        "turn_safe_clamped_frames": int(frames["turn_safe_clamped_frames"]),
        "shot_cuts_bridged": int(shot_cuts_bridged),
        "hampel_outliers_replaced": int(hampel_outliers),
        "wrist_clearance_frames": int(limbs["wrist_clearance_frames"]),
        "min_ankle_y_m": round(min_ankle_y, 4),
        "floor_penetration_frames": floor_pen_frames,
        "levitation_ratio": round(levitation_ratio, 4),
        "max_stance_slide_mm": round(max_slide_m * 1000.0, 2),
        "max_pelvis_step_deg": round(max_pelvis_step_deg, 2),
        "max_head_down_pitch_deg": frames["max_head_down_pitch_deg"],
        "detected_bpm": bpm_info["bpm"] if bpm_info else None,
        "detected_bpm_confidence": bpm_info["confidence"] if bpm_info else None,
        "l_stance_ratio": round(float(np.mean(solved["l_stance"])), 3),
        "r_stance_ratio": round(float(np.mean(solved["r_stance"])), 3),
        "hips_xz_range_m": [
            round(float(np.max(np.abs(solved["hips_offset_u"][:, 0]))), 4),
            round(float(np.max(np.abs(solved["hips_offset_u"][:, 2]))), 4),
        ],
        "mean_hand_conf": [
            round(float(np.mean(canon["l_hand_conf"])), 3),
            round(float(np.mean(canon["r_hand_conf"])), 3),
        ],
    }
    summary_path = output_npz.with_suffix(".json")
    summary_path.write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(
        f"[mocap-solve] Saved {output_npz.name} (frames={t_out}, fps={out_fps:.2f}, cam={resolved_camera_mode}, "
        f"smooth={smooth}, lr_fixes={lr_swaps_fixed}, yaw_rej={frames['yaw_jumps_rejected']}, "
        f"cuts={shot_cuts_bridged}, slide={max_slide_m*1000.0:.1f}mm, min_ankle_y={min_ankle_y:.4f}m, loop={loop})"
    )
    return summary


def enforce_duet_anti_collision(
    solved_a_npz: Path,
    solved_b_npz: Path,
    min_separation_m: float = 0.55,
    base_lateral_offset_m: float = 0.42,
) -> Dict[str, object]:
    """
    Post-processes a pair of solved duet `.npz` motions sharing a common stage floor:
      1. Places Dancer A at stage-left (-base_lateral_offset_m) and Dancer B at stage-right (+base_lateral_offset_m)
         while preserving each dancer's relative choreography trajectory.
      2. Enforces strict horizontal pelvis clearance >= `min_separation_m` (default 0.55m) on every frame
         via smooth symmetric push-apart, shifting ankles/wrists/poles in lockstep so limb IK stays consistent.
      3. Preserves floor height (`min_ankle_y >= REST_ANKLE_Y`).
    """
    min_sep = max(0.35, float(min_separation_m))
    lat_off = max(0.5 * min_sep, float(base_lateral_offset_m))

    with np.load(solved_a_npz, allow_pickle=False) as da:
        dict_a = {k: da[k].copy() for k in da.files}
    with np.load(solved_b_npz, allow_pickle=False) as db:
        dict_b = {k: db[k].copy() for k in db.files}

    n_a = int(dict_a["hips_offset_u"].shape[0])
    n_b = int(dict_b["hips_offset_u"].shape[0])
    n_common = min(n_a, n_b)
    if n_common < 1:
        raise ValueError("Duet solved motions must contain at least 1 frame.")

    delta_a = np.zeros((n_a, 3), dtype=np.float64)
    delta_b = np.zeros((n_b, 3), dtype=np.float64)
    delta_a[:, 0] = -lat_off
    delta_b[:, 0] = +lat_off

    hips_a = dict_a["hips_offset_u"][:n_common].astype(np.float64) + delta_a[:n_common]
    hips_b = dict_b["hips_offset_u"][:n_common].astype(np.float64) + delta_b[:n_common]

    pushed_frames = 0
    min_raw_dist = float("inf")
    for t in range(n_common):
        dx = float(hips_b[t, 0] - hips_a[t, 0])
        dz = float(hips_b[t, 2] - hips_a[t, 2])
        dist = math.hypot(dx, dz)
        if dist < min_raw_dist:
            min_raw_dist = dist
        if dist < min_sep:
            pushed_frames += 1
            if dist > 1e-5:
                nx, nz = dx / dist, dz / dist
            else:
                nx, nz = 1.0, 0.0
            half_push = 0.5 * (min_sep - dist + 1e-3)
            delta_a[t, 0] -= nx * half_push
            delta_a[t, 2] -= nz * half_push
            delta_b[t, 0] += nx * half_push
            delta_b[t, 2] += nz * half_push

    # Apply light Gaussian smoothing to push deltas if sequence long enough, then re-enforce hard >= min_sep floor
    if n_common >= 5 and pushed_frames > 0:
        delta_a[:n_common] = _gaussian_smooth_1d(delta_a[:n_common], sigma_frames=1.2)
        delta_b[:n_common] = _gaussian_smooth_1d(delta_b[:n_common], sigma_frames=1.2)
        for t in range(n_common):
            xa = float(dict_a["hips_offset_u"][t, 0]) + delta_a[t, 0]
            za = float(dict_a["hips_offset_u"][t, 2]) + delta_a[t, 2]
            xb = float(dict_b["hips_offset_u"][t, 0]) + delta_b[t, 0]
            zb = float(dict_b["hips_offset_u"][t, 2]) + delta_b[t, 2]
            dx, dz = xb - xa, zb - za
            dist = math.hypot(dx, dz)
            if dist < min_sep:
                nx, nz = (dx / dist, dz / dist) if dist > 1e-5 else (1.0, 0.0)
                half_push = 0.5 * (min_sep - dist + 1e-3)
                delta_a[t, 0] -= nx * half_push
                delta_a[t, 2] -= nz * half_push
                delta_b[t, 0] += nx * half_push
                delta_b[t, 2] += nz * half_push

    # Smoothly ease tail frames (when n_a != n_b) back to base lateral offset over ~10 frames
    for d_arr, base_x in ((delta_a, -lat_off), (delta_b, +lat_off)):
        if d_arr.shape[0] > n_common and n_common > 0:
            start_vec = d_arr[n_common - 1].copy()
            target_vec = np.array([base_x, 0.0, 0.0], dtype=np.float64)
            tail_len = d_arr.shape[0] - n_common
            ramp_len = min(10, tail_len)
            for k in range(ramp_len):
                alpha = float(k + 1) / float(ramp_len)
                d_arr[n_common + k] = (1.0 - alpha) * start_vec + alpha * target_vec

    pos_keys = (
        "hips_offset_u", "l_ankle_u", "r_ankle_u",
        "l_knee_pole_u", "r_knee_pole_u",
        "l_wrist_u", "r_wrist_u",
        "l_elbow_pole_u", "r_elbow_pole_u",
    )
    for target_dict, d_arr in ((dict_a, delta_a), (dict_b, delta_b)):
        for pk in pos_keys:
            if pk in target_dict and target_dict[pk].ndim == 2 and target_dict[pk].shape[1] == 3:
                shifted = target_dict[pk].astype(np.float64) + d_arr
                if pk in ("l_ankle_u", "r_ankle_u"):
                    shifted[:, 1] = np.maximum(REST_ANKLE_Y, shifted[:, 1])
                target_dict[pk] = shifted.astype(np.float32)

    final_dx = dict_b["hips_offset_u"][:n_common, 0] - dict_a["hips_offset_u"][:n_common, 0]
    final_dz = dict_b["hips_offset_u"][:n_common, 2] - dict_a["hips_offset_u"][:n_common, 2]
    min_final_dist = float(np.min(np.hypot(final_dx, final_dz)))

    np.savez_compressed(solved_a_npz, **dict_a)
    np.savez_compressed(solved_b_npz, **dict_b)

    return {
        "frame_count": n_common,
        "min_separation_target_m": round(min_sep, 4),
        "base_lateral_offset_m": round(lat_off, 4),
        "min_raw_separation_m": round(min_raw_dist, 4),
        "min_final_separation_m": round(min_final_dist, 4),
        "collision_adjusted_frames": int(pushed_frames),
        "shared_floor_ankle_y_m": REST_ANKLE_Y,
    }


def solve_duet_motion(
    input_a_npz: Path,
    input_b_npz: Path,
    output_a_npz: Path,
    output_b_npz: Path,
    min_separation_m: float = 0.55,
    base_lateral_offset_m: float = 0.42,
    **solve_kwargs,
) -> Dict[str, object]:
    """Solves Dancer A and Dancer B motions on a shared stage floor with >=0.55m anti-collision separation."""
    summary_a = solve_motion(input_npz=input_a_npz, output_npz=output_a_npz, **solve_kwargs)
    summary_b = solve_motion(input_npz=input_b_npz, output_npz=output_b_npz, **solve_kwargs)
    sep_metrics = enforce_duet_anti_collision(
        solved_a_npz=output_a_npz,
        solved_b_npz=output_b_npz,
        min_separation_m=min_separation_m,
        base_lateral_offset_m=base_lateral_offset_m,
    )
    return {
        "dancer_a": summary_a,
        "dancer_b": summary_b,
        "duet_separation": sep_metrics,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Clean 3D pose sequence and solve Miyuki humanoid kinematics.")
    parser.add_argument("--input", type=Path, required=True, help="Raw pose .npz from extract_video_pose3d.py or SMPL export.")
    parser.add_argument("--output", type=Path, required=True, help="Solved motion .npz output path.")
    parser.add_argument("--backend", type=str, default="rtmw3d", choices=["rtmw3d", "smpl_npz"], help="Input pose schema.")
    parser.add_argument("--loop", action="store_true", help="Spread cyclic root offset across clip and preserve seam foot locks.")
    parser.add_argument("--smooth", type=str, default="dance", choices=["dance", "subtle", "raw"], help="Smoothing preset.")
    parser.add_argument("--butter-cutoff", type=float, default=None, help="Override zero-phase Butterworth low-pass cutoff (Hz).")
    parser.add_argument("--one-euro", action="store_true", help="Enable legacy causal One-Euro filter stage.")
    parser.add_argument("--fps", type=float, default=0.0, help="Target resampled output FPS (0 = keep input FPS).")
    parser.add_argument("--speed", type=float, default=1.0, help="Playback speed multiplier (e.g. 1.25 or 0.75).")
    parser.add_argument("--mirror", action="store_true", help="Mirror motion left <-> right.")
    parser.add_argument("--no-face", action="store_true", help="Disable facial expression extraction.")
    parser.add_argument("--static-camera", action=argparse.BooleanOptionalAction, default=True, help="Assume static camera (use --no-static-camera to lock root XZ).")
    parser.add_argument("--camera-mode", type=str, default="auto", choices=["auto", "static", "moving", "inplace"], help="Root & zoom camera handling mode.")
    parser.add_argument("--max-spin-deg-per-sec", type=float, default=540.0, help="Turn-safe max pelvis spin rate (deg/s, 0 disables).")
    parser.add_argument("--skirt-clearance", action=argparse.BooleanOptionalAction, default=True, help="Enable anime pleated-skirt/torso wrist clearance.")
    parser.add_argument("--audio-wav", type=Path, default=None, help="Optional paired .wav path for automatic BPM detection.")
    parser.add_argument("--max-root-xz", type=float, default=0.85, help="Max horizontal hips excursion (meters).")
    parser.add_argument("--duet-partner", type=Path, default=None, help="Optional second dancer raw_pose.npz for duet solving.")
    parser.add_argument("--duet-partner-output", type=Path, default=None, help="Output solved .npz path for second duet dancer.")
    parser.add_argument("--duet-min-separation", type=float, default=0.55, help="Minimum horizontal pelvis clearance (meters) for duet dancers.")
    args = parser.parse_args()

    if args.duet_partner is not None:
        partner_out = (
            args.duet_partner_output
            if args.duet_partner_output is not None
            else args.output.with_name(f"{args.output.stem}_partner.npz")
        )
        solve_duet_motion(
            input_a_npz=args.input,
            input_b_npz=args.duet_partner,
            output_a_npz=args.output,
            output_b_npz=partner_out,
            min_separation_m=args.duet_min_separation,
            backend=args.backend,
            loop=args.loop,
            smooth=args.smooth,
            butter_cutoff=args.butter_cutoff,
            use_one_euro=args.one_euro,
            max_root_xz=args.max_root_xz,
            target_fps=args.fps,
            speed=args.speed,
            mirror=args.mirror,
            no_face=args.no_face,
            static_camera=args.static_camera,
            camera_mode=args.camera_mode,
            max_spin_deg_per_sec=args.max_spin_deg_per_sec,
            skirt_clearance=args.skirt_clearance,
            audio_wav=args.audio_wav,
        )
        return 0

    solve_motion(
        input_npz=args.input,
        output_npz=args.output,
        backend=args.backend,
        loop=args.loop,
        smooth=args.smooth,
        butter_cutoff=args.butter_cutoff,
        use_one_euro=args.one_euro,
        max_root_xz=args.max_root_xz,
        target_fps=args.fps,
        speed=args.speed,
        mirror=args.mirror,
        no_face=args.no_face,
        static_camera=args.static_camera,
        camera_mode=args.camera_mode,
        max_spin_deg_per_sec=args.max_spin_deg_per_sec,
        skirt_clearance=args.skirt_clearance,
        audio_wav=args.audio_wav,
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

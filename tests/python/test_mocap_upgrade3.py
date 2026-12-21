"""
Upgrade 3 unit & edge-case tests for the K-pop Video-to-VRMA mocap converter:
  - ShotCutDetector (hard MV cuts vs slow pan vs strobe cooldown)
  - PrimaryPersonTracker instant frame-0 cut re-acquisition
  - Adaptive moving-camera zoom/pan scale normalization & bounded stage containment
  - Shot-cut segment isolation & geodesic pose bridging
  - Full 360-deg spin preservation, turn-safe spin rate limiting, and spin-safe knee poles
  - Anatomical spine/head twist clamping & anime bang-safe world downward head pitch guard
  - Pleated-skirt / torso wrist clearance
  - Cubic Squad + Fritsch-Carlson Monotone Hermite 60fps upsampling
  - Paired anti-levitation & swing-foot clearance
  - Pure-NumPy audio BPM detector (120 / 128 BPM + silent edge case)
"""

from __future__ import annotations

import math
import sys
import wave
from pathlib import Path

import numpy as np
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
MOCAP_DIR = REPO_ROOT / "tools" / "mocap"
if str(MOCAP_DIR) not in sys.path:
    sys.path.insert(0, str(MOCAP_DIR))

import clean_and_solve_motion as solver  # noqa: E402
import extract_video_pose3d as ext  # noqa: E402


def _make_standing_rtmw3d_clip(
    t_len: int = 90,
    fps: float = 30.0,
    width: int = 1280,
    height: int = 720,
    zoom_fn=None,
    pan_x_fn=None,
    pan_y_fn=None,
    yaw_deg_fn=None,
) -> dict:
    """
    Generates a clean synthetic RTMW3D-x 133-joint (keypoints_3d, keypoints_2d, scores)
    clip in RTMW3D camera-space coords (+X right, +Y up, +Z toward camera) with optional
    camera zoom, camera pan, and dancer yaw rotation.
    """
    k3 = np.zeros((t_len, 133, 3), dtype=np.float32)
    k2 = np.zeros((t_len, 133, 2), dtype=np.float32)
    sc = np.full((t_len, 133), 0.92, dtype=np.float32)

    # Canonical body joints in Unity-like subject meters (+X subject right, +Y up, +Z forward)
    # Note: RTMW3D camera space uses (-X_u = +X_cam? Let's match _load_rtmw3d_canonical directly:
    # u_x = -raw_x, u_y = raw_y, u_z = -raw_z; so raw = (-u_x, u_y, -u_z)).
    base_u = {
        0: np.array([0.00, 1.48, 0.08]),    # nose
        1: np.array([-0.03, 1.50, 0.06]),   # l_eye
        2: np.array([0.03, 1.50, 0.06]),    # r_eye
        3: np.array([-0.07, 1.48, 0.00]),   # l_ear
        4: np.array([0.07, 1.48, 0.00]),    # r_ear
        5: np.array([-0.15, 1.31, 0.00]),   # l_shoulder
        6: np.array([0.15, 1.31, 0.00]),    # r_shoulder
        7: np.array([-0.32, 1.15, 0.02]),   # l_elbow
        8: np.array([0.32, 1.15, 0.02]),    # r_elbow
        9: np.array([-0.42, 0.98, 0.05]),   # l_wrist
        10: np.array([0.42, 0.98, 0.05]),   # r_wrist
        11: np.array([-0.09, 0.92, 0.00]),  # l_hip
        12: np.array([0.09, 0.92, 0.00]),   # r_hip
        13: np.array([-0.09, 0.54, 0.03]),  # l_knee
        14: np.array([0.09, 0.54, 0.03]),   # r_knee
        15: np.array([-0.09, 0.13, 0.00]),  # l_ankle
        16: np.array([0.09, 0.13, 0.00]),   # r_ankle
        17: np.array([-0.09, 0.05, 0.14]),  # l_big_toe
        18: np.array([-0.12, 0.05, 0.12]),  # l_small_toe
        19: np.array([-0.09, 0.05, -0.04]), # l_heel
        20: np.array([0.09, 0.05, 0.14]),   # r_big_toe
        21: np.array([0.12, 0.05, 0.12]),   # r_small_toe
        22: np.array([0.09, 0.05, -0.04]),  # r_heel
    }
    # Hand anchors (L: 91..111, R: 112..132)
    for is_r, start, w_idx in ((False, 91, 9), (True, 112, 10)):
        s = 1.0 if is_r else -1.0
        w = base_u[w_idx]
        base_u[start + 0] = w
        base_u[start + 5] = w + np.array([s * 0.06, -0.05, 0.03])
        base_u[start + 9] = w + np.array([s * 0.07, -0.06, 0.00])
        base_u[start + 17] = w + np.array([s * 0.05, -0.05, -0.03])

    px_per_m_base = 280.0
    for t in range(t_len):
        zoom = float(zoom_fn(t)) if zoom_fn is not None else 1.0
        pan_x = float(pan_x_fn(t)) if pan_x_fn is not None else 0.0
        pan_y = float(pan_y_fn(t)) if pan_y_fn is not None else 0.0
        yaw_rad = math.radians(float(yaw_deg_fn(t))) if yaw_deg_fn is not None else 0.0
        cy, sy = math.cos(yaw_rad), math.sin(yaw_rad)

        # Gentle hip sway so motion is alive
        sway_x = 0.05 * math.sin(2.0 * math.pi * t / 30.0)
        ppm = px_per_m_base * zoom

        for idx, pt0 in base_u.items():
            # Rotate around Y_u (standard right-handed yaw)
            rx = pt0[0] * cy + pt0[2] * sy
            ry = pt0[1]
            rz = -pt0[0] * sy + pt0[2] * cy
            if idx in (0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12) or idx >= 91:
                rx += sway_x
            # RTMW3D raw camera space: x_cam = -u_x, y_cam = u_y, z_cam = -u_z
            k3[t, idx] = np.array([-rx, ry, -rz], dtype=np.float32)
            # 2D image projection (+u right = -u_x, +v down = -u_y)
            u_img = (width * 0.5) + (-rx + pan_x) * ppm
            v_img = (height * 0.88) - (ry - 0.05 + pan_y) * ppm
            k2[t, idx] = np.array([u_img, v_img], dtype=np.float32)

    return {
        "keypoints_3d": k3,
        "keypoints_2d": k2,
        "scores": sc,
        "detected": np.ones((t_len,), dtype=bool),
        "shot_cut_mask": np.zeros((t_len,), dtype=bool),
        "full_body_mask": np.ones((t_len,), dtype=bool),
        "timestamps": (np.arange(t_len, dtype=np.float64) / fps),
        "fps": np.float64(fps),
        "native_fps": np.float64(fps),
        "width": np.int32(width),
        "height": np.int32(height),
    }


def _make_standing_smpl_joints(t_len: int = 60) -> np.ndarray:
    j = np.zeros((t_len, 22, 3), dtype=np.float64)
    j[:, 0] = [0.0, 0.94, 0.0]
    j[:, 1] = [0.08, 0.90, 0.0]
    j[:, 2] = [-0.08, 0.90, 0.0]
    j[:, 4] = [0.08, 0.54, 0.02]
    j[:, 5] = [-0.08, 0.54, 0.02]
    j[:, 7] = [0.08, 0.13, 0.0]
    j[:, 8] = [-0.08, 0.13, 0.0]
    j[:, 10] = [0.09, 0.05, 0.14]
    j[:, 11] = [-0.09, 0.05, 0.14]
    j[:, 12] = [0.0, 1.35, 0.0]
    j[:, 15] = [0.0, 1.48, 0.0]
    j[:, 16] = [0.14, 1.31, 0.0]
    j[:, 17] = [-0.14, 1.31, 0.0]
    j[:, 18] = [0.34, 1.31, 0.0]
    j[:, 19] = [-0.34, 1.31, 0.0]
    j[:, 20] = [0.54, 1.31, 0.0]
    j[:, 21] = [-0.54, 1.31, 0.0]
    return j


def test_shot_cut_detector_detects_hard_cuts_and_ignores_pan_and_strobe_cooldown():
    det = ext.ShotCutDetector(hist_thresh=0.42, min_gap_frames=6)
    h, w = 120, 160
    cuts = []

    # Scene 1: deep blue stage with gentle panning bright bar (frames 0..19)
    for f in range(20):
        frame = np.zeros((h, w, 3), dtype=np.uint8)
        frame[:, :, 0] = 175
        frame[:, :, 1] = 40
        frame[:, :, 2] = 35
        x0 = 20 + f * 3
        frame[30:90, x0 : x0 + 24, :] = (230, 210, 180)
        is_cut, _hist, _mad = det.update(frame, f)
        if is_cut:
            cuts.append(f)

    # Hard cut at frame 20 -> warm bright gold/orange close-up
    for f in range(20, 35):
        frame = np.zeros((h, w, 3), dtype=np.uint8)
        frame[:, :, 0] = 25
        frame[:, :, 1] = 180
        frame[:, :, 2] = 240
        # Inject rapid strobe flash at frame 22 (within cooldown of cut at 20 -> must be ignored)
        if f == 22:
            frame[:, :, :] = 255
        is_cut, _hist, _mad = det.update(frame, f)
        if is_cut:
            cuts.append(f)

    # Hard cut at frame 35 -> dark emerald green wide shot
    for f in range(35, 45):
        frame = np.zeros((h, w, 3), dtype=np.uint8)
        frame[:, :, 0] = 60
        frame[:, :, 1] = 210
        frame[:, :, 2] = 30
        is_cut, _hist, _mad = det.update(frame, f)
        if is_cut:
            cuts.append(f)

    assert cuts == [20, 35], f"Expected hard cuts exactly at [20, 35], got {cuts}"


def test_tracker_reinitializes_immediately_on_shot_cut():
    tracker = ext.PrimaryPersonTracker(frame_w=1280, frame_h=720, person_index=0, min_iou=0.30, max_lost_frames=15)

    # Wide shot: dancer on left side
    bb_left = [120.0, 160.0, 320.0, 640.0]
    picked, st = tracker.update([bb_left])
    assert picked is not None and st == "initialized"

    # Without cut notification, an instant jump to the far right fails IoU gating -> lost_stale
    bb_right = [840.0, 140.0, 1060.0, 660.0]
    _, st_no_cut = tracker.update([bb_right])
    assert st_no_cut == "lost_stale"

    # With cut notification, tracker instantly reacquires the new shot's primary dancer on frame 0
    tracker.notify_shot_cut()
    picked_cut, st_cut = tracker.update([bb_right])
    assert st_cut == "cut_reinitialized"
    assert picked_cut is not None and abs(picked_cut[0] - 840.0) < 1e-3


def test_moving_camera_zoom_and_pan_grounding_and_constant_height(tmp_path: Path):
    # Camera zooms from 0.75x to 1.65x (ratio = 2.2x) while panning 1.4m horizontally
    clip = _make_standing_rtmw3d_clip(
        t_len=90,
        fps=30.0,
        zoom_fn=lambda t: 0.75 + 0.90 * (t / 89.0),
        pan_x_fn=lambda t: -0.70 + 1.40 * (t / 89.0),
    )
    in_p = tmp_path / "zoom_pan_raw.npz"
    out_p = tmp_path / "zoom_pan_solved.npz"
    np.savez(in_p, **clip)

    summary = solver.solve_motion(in_p, out_p, backend="rtmw3d", smooth="dance", camera_mode="auto")

    assert summary["camera_mode_resolved"] == "moving", f"Expected auto->moving, got {summary['camera_mode_resolved']}"
    assert summary["camera_zoom_ratio"] >= 1.65
    assert summary["floor_penetration_frames"] == 0
    assert summary["levitation_ratio"] < 0.05
    assert summary["max_stance_slide_mm"] < 10.0

    with np.load(out_p) as s:
        hips_off = s["hips_offset_u"]
        # Root XZ should be safely contained inside stage bounds despite 1.4m camera pan
        assert np.max(np.abs(hips_off[:, 0])) <= 0.85
        assert np.max(np.abs(hips_off[:, 2])) <= 0.85
        # Body height stays stable despite 2.2x camera zoom (hips_off.y excursion < 0.12m)
        assert float(np.ptp(hips_off[:, 1])) < 0.12


def test_shot_cut_segment_isolation_and_geodesic_bridge(tmp_path: Path):
    # Shot 1 (0..44): dancer facing front at 1.0x zoom; Shot 2 (45..89): hard cut to 1.6x zoom & 85-deg angle jump
    clip = _make_standing_rtmw3d_clip(
        t_len=90,
        fps=30.0,
        zoom_fn=lambda t: 1.0 if t < 45 else 1.65,
        pan_x_fn=lambda t: -0.4 if t < 45 else 0.55,
        yaw_deg_fn=lambda t: 0.0 if t < 45 else 85.0,
    )
    clip["shot_cut_mask"][45] = True

    in_p = tmp_path / "cut_raw.npz"
    out_p = tmp_path / "cut_solved.npz"
    np.savez(in_p, **clip)

    summary = solver.solve_motion(in_p, out_p, backend="rtmw3d", smooth="dance", camera_mode="auto")

    assert summary["shot_cuts_bridged"] == 1
    assert summary["floor_penetration_frames"] == 0
    # 85-deg instant jump bridged across 6 frames -> single-frame pelvis step must stay far below 85 deg
    assert summary["max_pelvis_step_deg"] < 35.0, f"Cut teleport not bridged: max step {summary['max_pelvis_step_deg']} deg"


def test_360_spin_preserved_with_turn_safe_speed_limit_and_knee_poles(tmp_path: Path):
    t_len = 90
    fps = 30.0
    j = _make_standing_smpl_joints(t_len)
    # Full smooth 360-deg K-pop spin from frame 15..75 (2.0s => 180 deg/s, well under 540 deg/s)
    # Plus inject a 1-frame 180-deg monocular flip glitch at frame 42 and a back-facing knee lift at frame 45
    base = j[0].copy()
    for t in range(t_len):
        u = min(1.0, max(0.0, (t - 15) / 60.0))
        yaw = 2.0 * math.pi * u
        if t == 42:
            yaw += math.pi  # 1-frame monocular flip glitch!
        cy, sy = math.cos(yaw), math.sin(yaw)
        for k in range(22):
            x0, y0, z0 = base[k]
            # Standard SMPL rotation around +Y
            j[t, k, 0] = x0 * cy + z0 * sy
            j[t, k, 1] = y0
            j[t, k, 2] = -x0 * sy + z0 * cy
        # At back-facing apex (t ~ 45, yaw ~ 180 deg), lift right leg forward-in-subject-frame (world -Z)
        if 40 <= t <= 50:
            lift = math.sin(math.pi * (t - 40) / 10.0)
            j[t, 5, 1] += 0.25 * lift
            j[t, 8, 1] += 0.30 * lift
            j[t, 11, 1] += 0.30 * lift

    in_p = tmp_path / "spin360.npz"
    out_p = tmp_path / "spin360_solved.npz"
    np.savez(in_p, joints=j, fps=fps)

    summary = solver.solve_motion(
        in_p, out_p, backend="smpl_npz", smooth="dance", max_spin_deg_per_sec=540.0
    )

    assert (summary["lr_swaps_fixed"] + summary["yaw_jumps_rejected"]) >= 1
    assert summary["max_pelvis_step_deg"] <= (540.0 / fps) + 4.0

    # Also verify geodesic SLERP interior bridging in _reject_yaw_jumps directly
    angles = np.linspace(0.0, math.pi * 0.5, 12)
    q_seq = np.array([[math.cos(a * 0.5), 0.0, 0.0, math.sin(a * 0.5)] for a in angles], dtype=np.float64)
    # Flip frames 5 & 6 by 180 deg
    for fi in (5, 6):
        a_bad = angles[fi] + math.pi
        q_seq[fi] = [math.cos(a_bad * 0.5), 0.0, 0.0, math.sin(a_bad * 0.5)]
    q_fixed, rej = solver._reject_yaw_jumps(q_seq, max_jump_deg=55.0)
    assert rej == 2
    # Bridged frame 5 should advance smoothly between frame 4 and frame 7 (not flat-hold frame 4)
    ang4 = 2.0 * math.atan2(q_fixed[4, 3], q_fixed[4, 0])
    ang5 = 2.0 * math.atan2(q_fixed[5, 3], q_fixed[5, 0])
    ang6 = 2.0 * math.atan2(q_fixed[6, 3], q_fixed[6, 0])
    ang7 = 2.0 * math.atan2(q_fixed[7, 3], q_fixed[7, 0])
    assert ang4 < ang5 < ang6 < ang7

    with np.load(out_p) as s:
        qp = s["q_pelvis_b"]
        # Verify at t=45 (mid-spin, ~180 deg) pelvis actually faces backward (not collapsed to 0 deg)
        # In Blender coords, 180-deg Z-yaw quaternion has |w| near 0 and |z| near 1
        assert abs(float(qp[45, 0])) < 0.35, f"Expected ~180-deg spin at frame 45, got quat {qp[45]}"
        # Verify knee pole at t=45 points backward (-Z_u) matching back-facing dancer, NOT world +Z_u!
        l_ank = s["l_ankle_u"][45]
        l_kp = s["l_knee_pole_u"][45]
        assert l_kp[2] < l_ank[2], f"Back-facing knee pole pointed wrong way! kp={l_kp}, ank={l_ank}"


def test_anatomical_spine_head_clamps_and_bang_safe_head_pitch(tmp_path: Path):
    t_len = 45
    j = _make_standing_smpl_joints(t_len)
    # Frame 15..35: inject severe head downward dip (~65 deg) + impossible 135-deg torso twist
    for t in range(15, 36):
        # Twist shoulders 135 deg around Y while pelvis stays fixed at 0 deg
        ang = math.radians(135.0)
        c, s = math.cos(ang), math.sin(ang)
        for idx in (16, 17, 18, 19, 20, 21):
            x0, y0, z0 = j[0, idx]
            j[t, idx, 0] = x0 * c + z0 * s
            j[t, idx, 2] = -x0 * s + z0 * c
        # Pitch head violently downward
        j[t, 15] = [0.0, 1.37, 0.14]

    in_p = tmp_path / "head_guard.npz"
    out_p = tmp_path / "head_guard_solved.npz"
    np.savez(in_p, joints=j, fps=30.0)

    summary = solver.solve_motion(in_p, out_p, backend="smpl_npz", smooth="dance")
    assert summary["max_head_down_pitch_deg"] <= 24.6, (
        f"Bang-safe head pitch guard exceeded: {summary['max_head_down_pitch_deg']} deg"
    )

    with np.load(out_p) as s:
        qp = s["q_pelvis_b"][25]
        qc = s["q_chest_b"][25]
        q_rel = solver._quat_mul(solver._quat_conj(qp), qc)
        rel_angle_deg = math.degrees(2.0 * math.acos(min(1.0, abs(float(q_rel[0])))))
        # Clamped to anatomical spine twist (~58 deg + mild roll/pitch margin) << 135 deg
        assert rel_angle_deg <= 68.0, f"Unnatural spine twist not clamped: {rel_angle_deg:.1f} deg"


def test_anime_skirt_and_torso_wrist_clearance(tmp_path: Path):
    t_len = 40
    j = _make_standing_smpl_joints(t_len)
    # Drive both wrists straight inside Miyuki's skirt/pelvis capsule (x=+/-0.04, y=0.78, z=0.02)
    for t in range(10, 30):
        j[t, 18] = [0.18, 1.04, 0.04]   # l_elbow (+X in SMPL)
        j[t, 20] = [0.04, 0.78, 0.02]   # l_wrist deep inside pleated skirt!
        j[t, 19] = [-0.18, 1.04, 0.04]  # r_elbow
        j[t, 21] = [-0.04, 0.78, 0.02]  # r_wrist deep inside pleated skirt!

    in_p = tmp_path / "skirt_clip.npz"
    out_cleared = tmp_path / "skirt_cleared.npz"
    out_raw = tmp_path / "skirt_noclear.npz"
    np.savez(in_p, joints=j, fps=30.0)

    sum_clear = solver.solve_motion(in_p, out_cleared, backend="smpl_npz", smooth="dance", skirt_clearance=True)
    sum_noclear = solver.solve_motion(in_p, out_raw, backend="smpl_npz", smooth="dance", skirt_clearance=False)

    assert sum_clear["wrist_clearance_frames"] > 0
    assert sum_noclear["wrist_clearance_frames"] == 0

    with np.load(out_cleared) as sc, np.load(out_raw) as sr:
        # Cleared forearm direction should push further outward/forward away from pelvis centerline
        # Left arm (-X_u outward), Right arm (+X_u outward)
        l_dir_c = sc["l_forearm_dir_u"][20]
        l_dir_r = sr["l_forearm_dir_u"][20]
        r_dir_c = sc["r_forearm_dir_u"][20]
        r_dir_r = sr["r_forearm_dir_u"][20]
        assert np.linalg.norm(l_dir_c - l_dir_r) > 0.08
        assert np.linalg.norm(r_dir_c - r_dir_r) > 0.08


def test_cubic_squad_and_monotone_hermite_60fps_upsampling(tmp_path: Path):
    # 1. Verify Fritsch-Carlson monotone Hermite never overshoots a step plateau
    t_src = np.arange(10, dtype=np.float64)
    y_step = np.array([0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0], dtype=np.float64)
    t_dst = np.linspace(0.0, 9.0, 91)
    y_out = solver._monotone_hermite_1d(t_src, y_step, t_dst)
    assert float(np.min(y_out)) >= -1e-6
    assert float(np.max(y_out)) <= 1.0 + 1e-6

    # 2. Verify full 30fps -> 60fps Squad upsampling yields smooth unit quaternions & exact duration
    t_len = 61
    j = _make_standing_smpl_joints(t_len)
    for t in range(t_len):
        ang = 0.6 * math.sin(2.0 * math.pi * t / 30.0)
        j[t, 20, 1] = 1.31 + 0.30 * math.sin(ang)
        j[t, 21, 1] = 1.31 - 0.25 * math.sin(ang)
    in_p = tmp_path / "upsample30.npz"
    out_p = tmp_path / "upsample60.npz"
    np.savez(in_p, joints=j, fps=30.0)

    summary = solver.solve_motion(in_p, out_p, backend="smpl_npz", smooth="dance", target_fps=60.0)
    assert summary["fps"] == pytest.approx(60.0, abs=0.01)
    assert summary["frame_count"] == 121
    assert summary["duration_seconds"] == pytest.approx(2.0, abs=0.02)

    with np.load(out_p) as s:
        for qk in ("q_pelvis_b", "q_chest_b", "q_head_b"):
            norms = np.linalg.norm(s[qk], axis=-1)
            assert np.allclose(norms, 1.0, atol=1e-4)
        # Foot floor constraint strictly respected even after 60fps Hermite resampling
        assert float(np.min(s["l_ankle_u"][:, 1])) >= solver.REST_ANKLE_Y - 1e-4
        assert float(np.min(s["r_ankle_u"][:, 1])) >= solver.REST_ANKLE_Y - 1e-4


def test_paired_anti_levitation_and_swing_clearance():
    t_len = 60
    fps = 30.0
    la = np.zeros((t_len, 3), dtype=np.float64)
    ra = np.zeros((t_len, 3), dtype=np.float64)
    la[:, 0] = -0.10
    ra[:, 0] = 0.10
    # Left foot is planted on ground; right foot slides horizontally fast near floor (scrape hazard)
    la[:, 1] = solver.REST_ANKLE_Y
    ra[:, 1] = solver.REST_ANKLE_Y + 0.002
    for t in range(15, 35):
        ra[t, 2] = 0.35 * ((t - 15) / 20.0)
    ra[35:, 2] = 0.35
    # Frames 40..55: both feet float 2.5cm above floor while nearly still (levitation hazard)
    la[40:55, 1] = solver.REST_ANKLE_Y + 0.026
    ra[40:55, 1] = solver.REST_ANKLE_Y + 0.028

    l_stance = np.zeros(t_len, dtype=bool)
    l_stance[:38] = True
    r_stance = np.zeros(t_len, dtype=bool)
    r_stance[:12] = True

    la_out, ra_out = solver._apply_paired_grounding_and_clearance(la, ra, l_stance, r_stance, fps)

    # Swing foot (right, mid-swing t=25) should be lifted cleanly off the floor (>= +10mm)
    assert ra_out[25, 1] >= solver.REST_ANKLE_Y + 0.010, f"Swing foot scraped floor: {ra_out[25, 1]}"
    # Floating non-hop span (t=47): lowest foot pulled back down close to floor
    min_float_y = min(float(la_out[47, 1]), float(ra_out[47, 1]))
    assert min_float_y <= solver.REST_ANKLE_Y + 0.008, f"Levitation not grounded: {min_float_y}"


def _write_click_wav(path: Path, bpm: float, duration_sec: float = 10.0, sr: int = 44100) -> None:
    n = int(round(duration_sec * sr))
    sig = np.zeros(n, dtype=np.float64)
    if bpm > 0.0:
        period = 60.0 / bpm
        t_click = 0.0
        click_len = int(0.035 * sr)
        tt = np.arange(click_len, dtype=np.float64) / sr
        kick = np.sin(2.0 * math.pi * (140.0 * np.exp(-tt * 28.0)) * tt) * np.exp(-tt * 55.0)
        while t_click < duration_sec - 0.05:
            idx = int(round(t_click * sr))
            end = min(n, idx + click_len)
            sig[idx:end] += 0.85 * kick[: end - idx]
            t_click += period
    pcm = np.clip(sig * 32767.0, -32768, 32767).astype(np.int16)
    stereo = np.stack([pcm, pcm], axis=-1)
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(stereo.tobytes())


def test_audio_bpm_detector_120_and_128_bpm(tmp_path: Path):
    wav_120 = tmp_path / "beat_120.wav"
    wav_128 = tmp_path / "beat_128.wav"
    wav_silent = tmp_path / "silent.wav"
    _write_click_wav(wav_120, bpm=120.0)
    _write_click_wav(wav_128, bpm=128.0)
    _write_click_wav(wav_silent, bpm=0.0)

    r120 = solver.estimate_audio_bpm_wav(wav_120)
    r128 = solver.estimate_audio_bpm_wav(wav_128)
    rsil = solver.estimate_audio_bpm_wav(wav_silent)

    assert r120 is not None and abs(r120["bpm"] - 120.0) <= 2.0, f"120 BPM misdetected: {r120}"
    assert r128 is not None and abs(r128["bpm"] - 128.0) <= 2.0, f"128 BPM misdetected: {r128}"
    assert rsil is None


def test_turn_safe_spin_limiter_caps_extreme_rotational_burst(tmp_path: Path):
    # Extreme 1080 deg/s whip-spin (180 deg in 5 frames at 30fps) -> capped cleanly by max_spin_deg_per_sec=360
    t_len = 45
    fps = 30.0
    j = _make_standing_smpl_joints(t_len)
    base = j[0].copy()
    for t in range(t_len):
        u = min(1.0, max(0.0, (t - 15) / 5.0))
        yaw = math.pi * u
        cy, sy = math.cos(yaw), math.sin(yaw)
        for k in range(22):
            x0, y0, z0 = base[k]
            j[t, k, 0] = x0 * cy + z0 * sy
            j[t, k, 1] = y0
            j[t, k, 2] = -x0 * sy + z0 * cy

    in_p = tmp_path / "fast_whip.npz"
    out_p = tmp_path / "fast_whip_solved.npz"
    np.savez(in_p, joints=j, fps=fps)

    summary = solver.solve_motion(
        in_p, out_p, backend="smpl_npz", smooth="dance", max_spin_deg_per_sec=360.0
    )
    assert summary["turn_safe_clamped_frames"] >= 1
    assert summary["max_pelvis_step_deg"] <= (360.0 / fps) + 2.5


def test_distant_wideshot_face_keeps_eyes_open():
    # Wide-shot K-pop footage where eye landmarks span < 2px must NOT shut Miyuki's eyes
    k2 = np.zeros((10, 133, 2), dtype=np.float64)
    sc = np.ones((10, 133), dtype=np.float64)
    expr = solver.extract_face_expressions_rtmw3d(k2, sc)
    assert float(np.max(expr["blinkLeft"])) == 0.0
    assert float(np.max(expr["blinkRight"])) == 0.0


def test_partial_body_closeup_shot_preserves_standing_height_and_scale(tmp_path: Path):
    # Shot 1 (0..44): full body 1.0x; Shot 2 (45..89): 2.2x upper-body close-up where legs/ankles are cropped off-screen
    clip = _make_standing_rtmw3d_clip(t_len=90, fps=30.0, zoom_fn=lambda t: 1.0 if t < 45 else 2.2)
    clip["shot_cut_mask"][45] = True
    for idx in (13, 14, 15, 16, 17, 18, 19, 20, 21, 22):
        clip["scores"][45:, idx] = 0.04
        clip["keypoints_2d"][45:, idx] = [0.0, 0.0]
        clip["keypoints_3d"][45:, idx] = [0.0, 0.0, 0.0]
    in_p = tmp_path / "closeup_raw.npz"
    out_p = tmp_path / "closeup_solved.npz"
    np.savez(in_p, **clip)

    summary = solver.solve_motion(in_p, out_p, backend="rtmw3d", smooth="dance", camera_mode="auto")
    assert summary["floor_penetration_frames"] == 0
    assert summary["levitation_ratio"] < 0.05
    assert summary["camera_zoom_ratio"] == pytest.approx(2.2, abs=0.25)
    assert summary["max_pelvis_step_deg"] < 15.0

    with np.load(out_p) as s:
        hips_y = s["hips_offset_u"][:, 1] + solver.REST_HIPS_Y
        assert float(np.min(hips_y[45:])) >= 0.85, f"Upper-body close-up collapsed hips_y to {float(np.min(hips_y[45:])):.3f}m"
        assert float(np.max(hips_y[45:])) <= 1.02


def test_180_deg_shot_cut_bridge_honors_spin_limit_and_avoids_pole_collapse(tmp_path: Path):
    clip = _make_standing_rtmw3d_clip(t_len=90, fps=30.0, yaw_deg_fn=lambda t: 0.0 if t < 45 else 180.0)
    clip["shot_cut_mask"][45] = True
    in_p = tmp_path / "cut180_raw.npz"
    out_p = tmp_path / "cut180_solved.npz"
    np.savez(in_p, **clip)

    summary = solver.solve_motion(
        in_p, out_p, backend="rtmw3d", smooth="dance", camera_mode="auto", max_spin_deg_per_sec=540.0
    )
    assert summary["shot_cuts_bridged"] == 1
    assert summary["max_pelvis_step_deg"] <= (540.0 / 30.0) + 1.0

    with np.load(out_p) as s:
        ff = s["l_foot_fwd_u"]
        ff_steps = np.degrees(np.arccos(np.clip(np.sum(ff[:-1] * ff[1:], axis=-1), -1.0, 1.0)))
        assert float(np.max(ff_steps)) < 35.0, f"Antipodal foot direction snapped by {float(np.max(ff_steps)):.1f} deg"

        hips_u = s["hips_offset_u"] + np.array([0.0, solver.REST_HIPS_Y, solver.REST_HIP_Z])
        mid_leg = 0.5 * (hips_u + s["l_ankle_u"])
        kp_dist = np.linalg.norm(s["l_knee_pole_u"] - mid_leg, axis=-1)
        assert float(np.min(kp_dist)) >= 0.35, f"Knee pole collapsed near mid_leg: {float(np.min(kp_dist)):.4f}m"


def _make_unity_ypr_blender_quat(yaw_deg: float, pitch_deg: float, roll_deg: float) -> np.ndarray:
    cy, sy = math.cos(math.radians(yaw_deg)), math.sin(math.radians(yaw_deg))
    cp, sp = math.cos(math.radians(pitch_deg)), math.sin(math.radians(pitch_deg))
    cr, sr = math.cos(math.radians(roll_deg)), math.sin(math.radians(roll_deg))

    def rp(v):
        return np.array([v[0], v[1] * cp - v[2] * sp, v[1] * sp + v[2] * cp], dtype=np.float64)

    def ry(v):
        return np.array([v[0] * cy + v[2] * sy, v[1], -v[0] * sy + v[2] * cy], dtype=np.float64)

    r = ry(rp(np.array([cr, sr, 0.0])))
    u = ry(rp(np.array([-sr, cr, 0.0])))
    f = ry(rp(np.array([0.0, 0.0, 1.0])))
    return solver._unity_basis_to_blender_quat(r[None, :], u[None, :], f[None, :])


def test_relative_child_frame_clamp_exact_ypr_decoupling():
    q_id = np.array([[1.0, 0.0, 0.0, 0.0]], dtype=np.float64)

    # 1. Illegal 50-deg roll during a 60-deg forward bow must be detected and clamped to exact 38 deg
    q_bad_roll = _make_unity_ypr_blender_quat(0.0, 60.0, 50.0)
    q_clamped1, c1 = solver._clamp_relative_child_frame(q_id, q_bad_roll, 58.0, -42.0, 72.0, 38.0)
    q_exp1 = _make_unity_ypr_blender_quat(0.0, 60.0, 38.0)
    err1 = math.degrees(2.0 * math.acos(min(1.0, abs(float(np.dot(q_clamped1[0], q_exp1[0]))))))
    assert c1 == 1
    assert err1 < 0.05

    # 2. Clamping yaw 62->58 during deep bow (pitch=65, roll=35) must preserve exact pitch & roll
    q_yaw_over = _make_unity_ypr_blender_quat(62.0, 65.0, 35.0)
    q_clamped2, c2 = solver._clamp_relative_child_frame(q_id, q_yaw_over, 58.0, -42.0, 72.0, 38.0)
    q_exp2 = _make_unity_ypr_blender_quat(58.0, 65.0, 35.0)
    err2 = math.degrees(2.0 * math.acos(min(1.0, abs(float(np.dot(q_clamped2[0], q_exp2[0]))))))
    assert c2 == 1
    assert err2 < 0.05


def test_world_head_downward_pitch_guard_holds_under_head_roll():
    q_rolled_head = _make_unity_ypr_blender_quat(15.0, 42.0, 32.0)
    q_out, max_down = solver._guard_world_head_downward_pitch(q_rolled_head, max_down_pitch_deg=24.0)
    assert max_down <= 24.05, f"Rolled head bypassed downward pitch cap: {max_down:.2f} deg"
    assert np.allclose(np.linalg.norm(q_out, axis=-1), 1.0, atol=1e-5)


def test_tracker_shot_cut_clears_stale_seed_bbox():
    tracker = ext.PrimaryPersonTracker(
        frame_w=1280, frame_h=720, person_index=0, seed_bbox_xyxy=(100.0, 150.0, 300.0, 650.0)
    )
    bb0, st0 = tracker.update([[105.0, 155.0, 295.0, 645.0], [800.0, 120.0, 1050.0, 660.0]])
    assert st0 == "seed_matched" and bb0 is not None

    tracker.notify_shot_cut()
    bb1, st1 = tracker.update([[820.0, 120.0, 1060.0, 660.0], [450.0, 160.0, 620.0, 600.0]])
    assert st1 == "cut_reinitialized"
    assert bb1 is not None and abs(bb1[0] - 820.0) < 1e-3


def test_video_to_vrma_kpop_preset_respects_explicit_cli_overrides():
    import video_to_vrma as v2v

    parser = v2v.build_arg_parser()
    defaults = v2v.resolve_cli_options(parser.parse_args(["--video", "clip.mp4", "--kpop"]))
    assert defaults.fps == pytest.approx(60.0)
    assert defaults.smooth == "dance"
    assert defaults.skirt_clearance is True
    assert defaults.max_spin_deg_per_sec == pytest.approx(540.0)
    assert defaults.camera_mode == "auto"

    overridden = v2v.resolve_cli_options(
        parser.parse_args([
            "--video", "clip.mp4", "--kpop",
            "--fps", "30", "--smooth", "subtle", "--no-skirt-clearance",
            "--max-spin-deg-per-sec", "0", "--camera-mode", "inplace",
        ])
    )
    assert overridden.fps == pytest.approx(30.0)
    assert overridden.smooth == "subtle"
    assert overridden.skirt_clearance is False
    assert overridden.max_spin_deg_per_sec == pytest.approx(0.0)
    assert overridden.camera_mode == "inplace"


def test_foreshortened_forearm_z_flip_is_rate_limited(tmp_path: Path):
    # Simulate monocular Z depth-sign flip on a foreshortened right forearm pointing toward camera
    t_len = 40
    j = _make_standing_smpl_joints(t_len)
    for t in range(t_len):
        j[t, 19] = [-0.25, 1.31, 0.22]  # r_elbow
        dz = 0.20 if (t < 15 or t > 22) else -0.20  # 180-deg Z depth flip at t=15 and t=23!
        j[t, 21] = [-0.24, 1.32, 0.22 + dz]  # r_wrist foreshortened along Z
    in_p = tmp_path / "zflip.npz"
    out_p = tmp_path / "zflip_solved.npz"
    np.savez(in_p, joints=j, fps=30.0)

    solver.solve_motion(in_p, out_p, backend="smpl_npz", smooth="dance", target_fps=60.0)
    with np.load(out_p) as s:
        fa = s["r_forearm_dir_u"]
        steps = np.degrees(np.arccos(np.clip(np.sum(fa[:-1] * fa[1:], axis=-1), -1.0, 1.0)))
        assert float(np.max(steps)) <= 22.0, f"Foreshortened forearm Z-flip snapped by {float(np.max(steps)):.1f} deg/frame"





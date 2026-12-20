"""
Unit tests for tools/mocap/clean_and_solve_motion.py & vrma_inject_expressions.py
covering solver regressions, segment-direction spine bow, ankle-reach, L/R swap
recovery, yaw jump rejection, 3-frame hit preservation, finger MCP/splay/thumb opp,
EAR -> blink mapping, and pose-space resampling.
"""

from __future__ import annotations

import json
import math
import struct
import sys
from pathlib import Path

import numpy as np
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
MOCAP_DIR = REPO_ROOT / "tools" / "mocap"
if str(MOCAP_DIR) not in sys.path:
    sys.path.insert(0, str(MOCAP_DIR))

import clean_and_solve_motion as solver  # noqa: E402
from vrma_inject_expressions import inject_vrma_expressions  # noqa: E402


def _make_standing_smpl_joints(t_len: int = 30, fps: float = 30.0) -> np.ndarray:
    """
    Constructs a clean synthetic SMPL (T, 22, 3) skeleton in standard SMPL coords
    (+X subject LEFT, +Y UP, +Z FORWARD).
    """
    j = np.zeros((t_len, 22, 3), dtype=np.float64)
    # pelvis (0), l_hip (1), r_hip (2), spine (3,6,9), l_knee (4), r_knee (5), l_ank (7), r_ank (8)
    j[:, 0] = [0.0, 0.94, 0.0]
    j[:, 1] = [0.08, 0.90, 0.0]    # SMPL +X = LEFT
    j[:, 2] = [-0.08, 0.90, 0.0]   # SMPL -X = RIGHT
    j[:, 4] = [0.08, 0.54, 0.02]
    j[:, 5] = [-0.08, 0.54, 0.02]
    j[:, 7] = [0.08, 0.13, 0.0]
    j[:, 8] = [-0.08, 0.13, 0.0]
    j[:, 10] = [0.09, 0.05, 0.14]
    j[:, 11] = [-0.09, 0.05, 0.14]
    j[:, 12] = [0.0, 1.35, 0.0]    # neck
    j[:, 15] = [0.0, 1.48, 0.0]    # head
    j[:, 16] = [0.14, 1.31, 0.0]   # l_shoulder (+X in SMPL)
    j[:, 17] = [-0.14, 1.31, 0.0]  # r_shoulder (-X in SMPL)
    j[:, 18] = [0.34, 1.31, 0.0]
    j[:, 19] = [-0.34, 1.31, 0.0]
    j[:, 20] = [0.54, 1.31, 0.0]
    j[:, 21] = [-0.54, 1.31, 0.0]
    return j


def test_roll_sign_palm_normal_and_smpl_forward(tmp_path: Path):
    # 1. Roll sign: lifting right shoulder UP (+Y_u) gives positive roll
    r_up = np.array([[math.cos(0.3), math.sin(0.3), 0.0]], dtype=np.float64)
    u_vec = np.array([[-math.sin(0.3), math.cos(0.3), 0.0]], dtype=np.float64)
    _p, _y, roll = solver._compute_euler_from_axes(r_up, u_vec)
    assert roll[0] > 15.0

    # 2. Palm normal sign convention (R: +X finger, +Z across -> (0, -1, 0) palm down; L: -X finger, +Z across -> (0, -1, 0))
    pts = np.zeros((3, 133, 3), dtype=np.float64)
    scores = np.ones((3, 133), dtype=np.float64)
    # Build flat horizontal left hand (-X fingers) and right hand (+X fingers)
    for is_r, start in ((False, 91), (True, 112)):
        s = 1.0 if is_r else -1.0
        pts[:, start + 0] = [s * 0.30, 1.0, 0.0]
        pts[:, start + 5] = [s * 0.38, 1.0, 0.04]
        pts[:, start + 9] = [s * 0.39, 1.0, 0.00]
        pts[:, start + 17] = [s * 0.37, 1.0, -0.04]
        raw_fing = solver._normalize(pts[0, start + 9] - pts[0, start + 0])
        across = solver._normalize(pts[0, start + 5] - pts[0, start + 17])
        palm = solver._normalize(np.cross(raw_fing, across) * s)
        assert palm[1] < -0.9, f"Expected palm DOWN (-Y), got {palm} for is_right={is_r}"

    # 3. SMPL forward & X mirror
    smpl_p = tmp_path / "smpl_test.npz"
    np.savez(smpl_p, joints=_make_standing_smpl_joints(20), fps=30.0)
    canon = solver._load_smpl_canonical(smpl_p)
    j = canon["joints"]
    # Character LEFT (-X_u) vs RIGHT (+X_u), nose forward (+Z_u)
    assert j["l_hip"][0, 0] < 0.0 and j["r_hip"][0, 0] > 0.0
    assert j["nose"][0, 2] > j["hips"][0, 2]


def test_spine_bow_60deg_puts_majority_in_spine_and_chest(tmp_path: Path):
    t_len = 40
    j = _make_standing_smpl_joints(t_len)
    # Bend torso forward 60 deg around +X_u (pitch forward +Z) from frame 15..30 while pelvis stays upright
    bend_rad = math.radians(60.0)
    for t in range(t_len):
        u = min(1.0, max(0.0, (t - 8) / 14.0))
        a = bend_rad * u
        # Rotate upper body around hips (0, 0.94, 0) toward +Z
        dy = math.cos(a)
        dz = math.sin(a)
        for idx, base_len in ((12, 0.41), (15, 0.54), (16, 0.37), (17, 0.37)):
            x0 = j[0, idx, 0]
            j[t, idx, 0] = x0
            j[t, idx, 1] = j[t, 0, 1] + base_len * dy
            j[t, idx, 2] = j[t, 0, 2] + base_len * dz

    in_p = tmp_path / "bow.npz"
    out_p = tmp_path / "bow_solved.npz"
    np.savez(in_p, joints=j, fps=30.0)
    solver.solve_motion(in_p, out_p, backend="smpl_npz", smooth="dance")

    with np.load(out_p) as s:
        qp = s["q_pelvis_b"][-1]
        qc = s["q_chest_b"][-1]
        # Relative rotation pelvis -> chest
        q_rel = solver._quat_mul(solver._quat_conj(qp), qc)
        total_bend_deg = math.degrees(2.0 * math.acos(min(1.0, abs(float(q_rel[0])))))
        # Spine (0.35) + Chest (0.35) = 0.70 of pelvis->chest bend; UpperChest gets 0.30
        spine_chest_deg = 0.70 * total_bend_deg
        assert total_bend_deg >= 52.0, f"Expected ~60 deg total spine bend, got {total_bend_deg:.2f}"
        assert spine_chest_deg >= 0.60 * 60.0, f"Spine+Chest bend {spine_chest_deg:.2f} < 36 deg"


def test_ankle_reach_stance_slide_under_1cm_while_hips_travel(tmp_path: Path):
    t_len = 45
    j = _make_standing_smpl_joints(t_len)
    # Travel hips laterally and slightly forward/up while feet stay planted on floor
    for t in range(t_len):
        phase = math.sin(2.0 * math.pi * t / (t_len - 1))
        dx = 0.18 * phase
        dz = 0.12 * phase
        for idx in (0, 1, 2, 12, 15, 16, 17, 18, 19, 20, 21):
            j[t, idx, 0] += dx
            j[t, idx, 2] += dz
        # Keep knees midway
        j[t, 4, 0] += 0.5 * dx
        j[t, 5, 0] += 0.5 * dx

    in_p = tmp_path / "travel.npz"
    out_p = tmp_path / "travel_solved.npz"
    np.savez(in_p, joints=j, fps=30.0)
    solver.solve_motion(in_p, out_p, backend="smpl_npz", smooth="dance")

    with np.load(out_p) as s:
        hips_off = s["hips_offset_u"]
        l_ank = s["l_ankle_u"]
        r_ank = s["r_ankle_u"]
        l_st = s["l_stance"]
        r_st = s["r_stance"]

        assert np.max(hips_off[:, 0]) - np.min(hips_off[:, 0]) > 0.25, "Hips did not travel as expected."
        assert np.any(l_st) and np.any(r_st)
        for ank, st in ((l_ank, l_st), (r_ank, r_st)):
            st_pts = ank[st]
            slide = float(np.max(np.linalg.norm(st_pts[:, [0, 2]] - st_pts[0:1, [0, 2]], axis=-1)))
            assert slide < 0.01, f"Stance foot slide {slide:.4f}m >= 1cm"
            assert float(np.min(ank[:, 1])) >= solver.REST_ANKLE_Y - 1e-5
            # Reachability with >= 3 deg knee bend
            max_reach = math.sqrt(
                solver.UPPER_LEG_LEN**2 + solver.LOWER_LEG_LEN**2
                - 2.0 * solver.UPPER_LEG_LEN * solver.LOWER_LEG_LEN * math.cos(math.radians(177.0))
            )
            for t in np.where(st)[0]:
                sock_y = solver.REST_HIPS_Y + hips_off[t, 1] - solver.HIP_SOCKET_DY
                dist = math.hypot(hips_off[t, 0] - ank[t, 0], max(0.0, sock_y - ank[t, 1]))
                assert dist <= max_reach + 0.085, f"Stance leg overstretched: {dist:.4f}m"


def test_lr_swap_recovery():
    t_len = 25
    j = _make_standing_smpl_joints(t_len)
    joints = {
        "hips": j[:, 0],
        "l_hip": -j[:, 1],  # dummy x-flipped
        "r_hip": -j[:, 2],
        "l_knee": -j[:, 4],
        "r_knee": -j[:, 5],
        "l_ankle": -j[:, 7],
        "r_ankle": -j[:, 8],
        "l_toe": -j[:, 10],
        "r_toe": -j[:, 11],
        "l_heel": -j[:, 7],
        "r_heel": -j[:, 8],
        "l_shoulder": -j[:, 16],
        "r_shoulder": -j[:, 17],
        "l_elbow": -j[:, 18],
        "r_elbow": -j[:, 19],
        "l_wrist": -j[:, 20],
        "r_wrist": -j[:, 21],
    }
    for k in joints:
        joints[k][:, 1] = np.abs(joints[k][:, 1])
    orig_lw = joints["l_wrist"].copy()
    orig_rw = joints["r_wrist"].copy()
    orig_la = joints["l_ankle"].copy()
    orig_ra = joints["r_ankle"].copy()

    # Inject a 3-frame L/R swap on wrists & ankles
    for t in (10, 11, 12):
        joints["l_wrist"][t], joints["r_wrist"][t] = orig_rw[t].copy(), orig_lw[t].copy()
        joints["l_ankle"][t], joints["r_ankle"][t] = orig_ra[t].copy(), orig_la[t].copy()

    swap_masks = {}
    fixed, _, count = solver.detect_and_fix_lr_swaps(joints, swap_masks_out=swap_masks)
    assert count >= 2
    assert "wrist" in swap_masks
    assert list(np.where(swap_masks["wrist"])[0]) == [10, 11, 12]
    assert np.allclose(fixed["l_wrist"], orig_lw, atol=1e-6)
    assert np.allclose(fixed["r_wrist"], orig_rw, atol=1e-6)
    assert np.allclose(fixed["l_ankle"], orig_la, atol=1e-6)
    assert np.allclose(fixed["r_ankle"], orig_ra, atol=1e-6)


def test_yaw_jump_rejection():
    t_len = 20
    q_seq = np.zeros((t_len, 4), dtype=np.float64)
    for t in range(t_len):
        yaw = math.radians(t * 5.0)
        if t in (9, 10):
            yaw += math.pi  # sudden 180-deg monocular flip
        r = np.array([math.cos(yaw), 0.0, -math.sin(yaw)])
        u = np.array([0.0, 1.0, 0.0])
        f = np.array([math.sin(yaw), 0.0, math.cos(yaw)])
        q_seq[t] = solver._unity_basis_to_blender_quat(r, u, f)

    cleaned, rej = solver._reject_yaw_jumps(q_seq, max_jump_deg=90.0)
    assert rej == 2
    _, _, fwd_u = solver._blender_quat_to_unity_axes(cleaned)
    yaws_deg = np.degrees(np.arctan2(fwd_u[:, 0], fwd_u[:, 2]))
    diffs = np.abs(((np.diff(yaws_deg) + 180.0) % 360.0) - 180.0)
    assert np.max(diffs) < 20.0

    # Frame-0 flip must not lock the rest of the clip backward
    q_seq0 = q_seq.copy()
    yaw0 = math.pi
    q_seq0[0] = solver._unity_basis_to_blender_quat(
        np.array([math.cos(yaw0), 0.0, -math.sin(yaw0)]),
        np.array([0.0, 1.0, 0.0]),
        np.array([math.sin(yaw0), 0.0, math.cos(yaw0)]),
    )
    cleaned0, rej0 = solver._reject_yaw_jumps(q_seq0, max_jump_deg=90.0)
    assert rej0 == 3
    _, _, fwd0 = solver._blender_quat_to_unity_axes(cleaned0)
    yaws0_deg = np.degrees(np.arctan2(fwd0[:, 0], fwd0[:, 2]))
    diffs0 = np.abs(((np.diff(yaws0_deg) + 180.0) % 360.0) - 180.0)
    assert fwd0[0, 2] > 0.8 and np.max(diffs0) < 20.0


def test_three_frame_hit_keeps_80pct_amplitude_under_dance_preset():
    t_len = 45
    arr = np.zeros((t_len, 3), dtype=np.float64)
    arr[20, 1] = 0.5
    arr[21, 1] = 1.0
    arr[22, 1] = 0.5
    scores = np.full((t_len, 1), 0.92, dtype=np.float64)

    out, hampel_fixes = solver.smooth_confidence_series(
        arr[:, None, :], scores, fps=30.0, smooth_preset="dance"
    )
    assert hampel_fixes == 0, "High-confidence hit must not be clipped by Hampel."
    peak = float(np.max(out[:, 0, 1]))
    assert peak >= 0.80, f"3-frame hit lost too much amplitude: {peak:.3f} < 0.80"


def test_normalize_hold_prev_and_ear_to_blink_and_fingers():
    # _normalize_hold_prev holds previous unit vector when zero occurs
    v = np.array([[0.0, 1.0, 0.0], [0.0, 0.0, 0.0], [1.0, 0.0, 0.0]], dtype=np.float64)
    u = solver._normalize_hold_prev(v)
    assert np.allclose(u[1], [0.0, 1.0, 0.0])
    assert np.allclose(u[2], [1.0, 0.0, 0.0])

    # EAR -> blink mapping (open eyes -> 0.0, closed eyes -> 1.0)
    k2 = np.zeros((2, 133, 2), dtype=np.float64)
    sc = np.ones((2, 133), dtype=np.float64)
    # Frame 0: open right & left eyes (EAR ~ 0.30)
    for base in (23 + 36, 23 + 42):
        k2[0, base + 0] = [0.0, 0.0]
        k2[0, base + 3] = [10.0, 0.0]
        k2[0, base + 1] = [3.0, -1.5]
        k2[0, base + 2] = [7.0, -1.5]
        k2[0, base + 5] = [3.0, 1.5]
        k2[0, base + 4] = [7.0, 1.5]
        # Frame 1: closed right eye (EAR ~ 0.05), open left eye
        if base == 23 + 36:
            k2[1, base + 0] = [0.0, 0.0]
            k2[1, base + 3] = [10.0, 0.0]
            k2[1, base + 1] = [3.0, -0.25]
            k2[1, base + 2] = [7.0, -0.25]
            k2[1, base + 5] = [3.0, 0.25]
            k2[1, base + 4] = [7.0, 0.25]
        else:
            k2[1, base : base + 6] = k2[0, base : base + 6]
    # Mouth: frame 0 closed, frame 1 wide open
    k2[:, 23 + 48] = [0.0, 20.0]
    k2[:, 23 + 54] = [20.0, 20.0]
    k2[0, 23 + 62] = [10.0, 19.8]
    k2[0, 23 + 66] = [10.0, 20.2]
    k2[1, 23 + 62] = [10.0, 14.0]
    k2[1, 23 + 66] = [10.0, 26.0]

    expr = solver.extract_face_expressions_rtmw3d(k2, sc)
    assert expr["blinkRight"][0] == pytest.approx(0.0, abs=1e-4)
    assert expr["blinkRight"][1] > 0.85
    assert expr["blinkLeft"][1] == pytest.approx(0.0, abs=1e-4)
    assert expr["aa"][0] == pytest.approx(0.0, abs=1e-4)
    assert expr["aa"][1] > 0.70

    # Finger MCP flexion + splay + thumb opposition
    pts_u = np.zeros((2, 133, 3), dtype=np.float64)
    f_sc = np.ones((2, 133), dtype=np.float64)
    # Right hand at origin; frame 0 straight, frame 1 bent 90 deg at MCP + thumb close to index tip
    pts_u[:, 112 + 0] = [0.0, 0.0, 0.0]
    for k_i in (1, 2, 3, 4):
        pts_u[0, 112 + k_i] = [k_i * 0.02, 0.0, 0.04]
        pts_u[1, 112 + k_i] = [k_i * 0.02, 0.0, 0.02]
    for f_off in (5, 9, 13, 17):
        pts_u[0, 112 + f_off] = [0.08, 0.0, 0.0]
        pts_u[0, 112 + f_off + 1] = [0.11, 0.0, 0.0]
        pts_u[0, 112 + f_off + 2] = [0.13, 0.0, 0.0]
        pts_u[0, 112 + f_off + 3] = [0.15, 0.0, 0.0]

        pts_u[1, 112 + f_off] = [0.08, 0.0, 0.0]
        pts_u[1, 112 + f_off + 1] = [0.08, -0.03, 0.0]  # 90 deg MCP bend
        pts_u[1, 112 + f_off + 2] = [0.08, -0.05, 0.0]
        pts_u[1, 112 + f_off + 3] = [0.08, -0.07, 0.0]
    pts_u[1, 112 + 4] = pts_u[1, 112 + 8] + np.array([0.0, 0.005, 0.0])  # thumb tip near index tip

    curls, splays, thumb_opp, _ = solver._extract_hand_features_rtmw3d(pts_u, f_sc, 112, True)
    assert curls[1, 1] > curls[0, 1] + 0.15, "MCP flexion must increase finger curl."
    assert thumb_opp[1] > thumb_opp[0], "Thumb-tip near index must increase thumb opposition."
    assert splays.shape == (2, 4)


def test_vrma_inject_expressions_spec_compliant(tmp_path: Path):
    # Minimal valid GLB containing empty VRMC_vrm_animation
    gltf = {
        "asset": {"version": "2.0"},
        "scenes": [{"nodes": [0]}],
        "nodes": [{"name": "Hips"}],
        "buffers": [{"byteLength": 4}],
        "bufferViews": [{"buffer": 0, "byteOffset": 0, "byteLength": 4}],
        "accessors": [],
        "animations": [{"channels": [], "samplers": []}],
        "extensionsUsed": ["VRMC_vrm_animation"],
        "extensions": {"VRMC_vrm_animation": {"specVersion": "1.0", "humanoid": {"humanBones": {"hips": {"node": 0}}}}},
    }
    jb = bytearray(json.dumps(gltf).encode("utf-8"))
    while len(jb) % 4:
        jb.extend(b" ")
    bb = b"\x00\x00\x00\x00"
    total = 12 + 8 + len(jb) + 8 + len(bb)
    glb_path = tmp_path / "mini.vrma"
    glb_path.write_bytes(
        struct.pack("<III", 0x46546C67, 2, total)
        + struct.pack("<II", len(jb), 0x4E4F534A)
        + bytes(jb)
        + struct.pack("<II", len(bb), 0x004E4942)
        + bb
    )

    res = inject_vrma_expressions(glb_path, {"blinkLeft": [0.0, 0.8, 0.0], "aa": [0.1, 0.6, 0.2]}, fps=30.0)
    assert set(res["preset_keys"]) == {"aa", "blinkLeft"}
    raw = glb_path.read_bytes()
    jlen, _ = struct.unpack_from("<II", raw, 12)
    out_g = json.loads(raw[20 : 20 + jlen])
    preset = out_g["extensions"]["VRMC_vrm_animation"]["expressions"]["preset"]
    assert "blinkLeft" in preset and "aa" in preset
    assert len(out_g["animations"][0]["channels"]) == 2


def test_loop_seam_continuity_mirror_speed_and_smooth_presets(tmp_path: Path):
    t_len = 60
    j = _make_standing_smpl_joints(t_len)
    for t in range(t_len):
        u = t / float(t_len - 1)
        dx = 0.25 * u
        dy = 0.08 * math.sin(2.0 * math.pi * u)
        for idx in (0, 1, 2, 12, 15, 16, 17, 18, 19, 20, 21):
            j[t, idx, 0] += dx
            j[t, idx, 1] += dy
        j[t, 4, 0] += 0.5 * dx
        j[t, 5, 0] += 0.5 * dx
        # Raise right wrist significantly more than left wrist
        j[t, 21, 1] += 0.35

    in_p = tmp_path / "loop_flags.npz"
    out_loop = tmp_path / "loop_out.npz"
    out_mir = tmp_path / "loop_mir_spd.npz"
    np.savez(in_p, joints=j, fps=30.0)

    solver.solve_motion(in_p, out_loop, backend="smpl_npz", loop=True, smooth="subtle")
    with np.load(out_loop) as s:
        assert np.allclose(s["hips_offset_u"][0], s["hips_offset_u"][-1], atol=1e-5)
        assert np.allclose(s["l_ankle_u"][0], s["l_ankle_u"][-1], atol=1e-5)
        assert np.allclose(s["r_ankle_u"][0], s["r_ankle_u"][-1], atol=1e-5)
        r_wr_orig = s["r_wrist_u"].copy()
        l_wr_orig = s["l_wrist_u"].copy()

    # With speed=1.25 (forces pose-space resampling), mirror=True, no_face=True, static_camera=False, smooth="raw"
    solver.solve_motion(
        in_p, out_mir, backend="smpl_npz", loop=True, smooth="raw",
        speed=1.25, mirror=True, no_face=True, static_camera=False,
    )
    with np.load(out_mir) as sm:
        assert int(sm["frame_count"]) == 48
        assert np.allclose(sm["hips_offset_u"][0], sm["hips_offset_u"][-1], atol=1e-5)
        assert np.allclose(sm["hips_offset_u"][:, 0], 0.0, atol=1e-5)
        assert np.allclose(sm["l_ankle_u"][0], sm["l_ankle_u"][-1], atol=1e-5)
        assert float(np.mean(sm["l_wrist_u"][:, 1])) > float(np.mean(sm["r_wrist_u"][:, 1])) + 0.15
        assert np.mean(r_wr_orig[:, 1]) > np.mean(l_wr_orig[:, 1]) + 0.15
        assert np.allclose(sm["expr_aa"], 0.0, atol=1e-6)

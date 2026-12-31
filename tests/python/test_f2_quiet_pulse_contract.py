"""
Contract tests for Roadmap #22 (F2) Silent Micro-Gesture & Haptic Pocket Link ("Quiet Pulse")
and the Year-2 Finale Roadmap 28/50 milestone sync.
"""

from __future__ import annotations

import json
import math
import sys
from pathlib import Path

import numpy as np

REPO_ROOT = Path(__file__).resolve().parents[2]
MOCAP_DIR = REPO_ROOT / "tools" / "mocap"
if str(MOCAP_DIR) not in sys.path:
    sys.path.insert(0, str(MOCAP_DIR))

from webcam_pose_streamer import _solve_hand_finger_local_quats, quat_mul_xyzw  # noqa: E402


GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "f2_quiet_pulse_vectors.json"
ROADMAP_PATH = REPO_ROOT / "docs" / "ROADMAP_2027_2030.md"


def _norm_pos_w(q: np.ndarray) -> np.ndarray:
    q = np.asarray(q, dtype=np.float64)
    q = q / np.linalg.norm(q)
    return -q if q[3] < 0.0 else q


def _axis_quat(axis, rad: float) -> np.ndarray:
    half = 0.5 * rad
    s = math.sin(half)
    c = math.cos(half)
    return np.array([axis[0] * s, axis[1] * s, axis[2] * s, c], dtype=np.float64)


def test_f2_golden_vectors_schema_and_30finger_analytical_inverse():
    doc = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert doc["schemaVersion"] == 1
    assert doc["feature"] == "F2_Quiet_Pulse"
    consts = doc["constants"]
    assert consts["maxSignalJsonBytes"] == 2048
    assert consts["maxResponseJsonBytes"] == 4096
    assert consts["maxPendingOutboundPulses"] == 16
    assert consts["maxRingBufferIndicators"] == 64
    assert math.isclose(consts["enterThreshold"], 0.72, abs_tol=1e-6)
    assert math.isclose(consts["exitThreshold"], 0.45, abs_tol=1e-6)

    for fv in doc["fingerInverseVectors"]:
        is_left = bool(fv["isLeft"])
        sign = 1.0 if is_left else -1.0
        prefix = "Left" if is_left else "Right"
        quats = _solve_hand_finger_local_quats(
            np.array(fv["inputCurls"], dtype=np.float64),
            np.array(fv["inputSplays"], dtype=np.float64),
            float(fv["inputThumbOpposition"]),
            is_left=is_left,
        )
        # Golden quaternions match webcam_pose_streamer._solve_hand_finger_local_quats exactly
        for bone, expected_q in fv["boneQuatsXYZW"].items():
            actual_q = quats[bone]
            assert np.allclose(actual_q, np.array(expected_q, dtype=np.float64), atol=1e-6), bone

        # Verify analytical inverse recovers curls, thumb opposition, and splays to < 1e-5
        q_t_int = _norm_pos_w(quats[f"{prefix}ThumbIntermediate"])
        q_t_dist = _norm_pos_w(quats[f"{prefix}ThumbDistal"])
        rec_t_curl = 0.5 * (
            (2.0 * math.atan2(q_t_int[2], q_t_int[3])) / (sign * 0.62)
            + (2.0 * math.atan2(q_t_dist[2], q_t_dist[3])) / (sign * 0.58)
        )
        assert math.isclose(rec_t_curl, fv["inputCurls"][0], abs_tol=1e-5)

        q_t_prox = _norm_pos_w(quats[f"{prefix}ThumbProximal"])
        q_tz_inv = _axis_quat((0.0, 0.0, 1.0), -sign * 0.48 * rec_t_curl)
        q_opp = _norm_pos_w(quat_mul_xyzw(q_t_prox, q_tz_inv))
        rec_opp = 0.5 * (
            (2.0 * math.atan2(q_opp[0], q_opp[3])) / 0.42
            + (2.0 * math.atan2(q_opp[1], q_opp[3])) / (sign * 0.52)
        )
        assert math.isclose(rec_opp, fv["inputThumbOpposition"], abs_tol=1e-5)

        for idx, fname in enumerate(("Index", "Middle", "Ring", "Little")):
            q_int = _norm_pos_w(quats[f"{prefix}{fname}Intermediate"])
            q_dist = _norm_pos_w(quats[f"{prefix}{fname}Distal"])
            rec_curl = 0.5 * (
                (2.0 * math.atan2(q_int[2], q_int[3])) / (sign * 1.05)
                + (2.0 * math.atan2(q_dist[2], q_dist[3])) / (sign * 0.72)
            )
            assert math.isclose(rec_curl, fv["inputCurls"][idx + 1], abs_tol=1e-5)

            q_prox = _norm_pos_w(quats[f"{prefix}{fname}Proximal"])
            q_z_inv = _axis_quat((0.0, 0.0, 1.0), -sign * 0.85 * rec_curl)
            q_y = _norm_pos_w(quat_mul_xyzw(q_prox, q_z_inv))
            rec_splay = -(2.0 * math.atan2(q_y[1], q_y[3])) / sign
            assert math.isclose(rec_splay, fv["inputSplays"][idx], abs_tol=1e-5)


def test_f2_wire_vectors_and_roadmap_28_of_50_sync():
    doc = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert len(doc["wireVectors"]["valid"]) >= 3
    assert len(doc["wireVectors"]["invalid"]) >= 10
    for item in doc["wireVectors"]["valid"]:
        assert len(item["json"].encode("utf-8")) <= 2048
        assert "<" not in item["json"] and ">" not in item["json"]

    roadmap = ROADMAP_PATH.read_text(encoding="utf-8")
    assert "**28 / 50**" in roadmap
    assert "**1 / 50**" in roadmap
    assert "**0 / 50**" in roadmap
    assert "**21 / 50**" in roadmap
    assert "### `#16` (`C5`) — Digital Twin Reality Lock `[SHIPPED]`" in roadmap
    assert "### `#21` (`F1`) — Head-Tracked 3D Desk Window & Optional Light-Field Parallax (\"Glass-Free 3D Miyuki\") `[SHIPPED]`" in roadmap
    assert "### `#22` (`F2`) — Silent Micro-Gesture & Haptic Pocket Link (\"Quiet Pulse\") `[SHIPPED]`" in roadmap

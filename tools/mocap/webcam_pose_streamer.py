"""
Live Webcam / Video / Synthetic 3D Pose Streamer -> Unity UDP + Optional NPZ Recording
(tools/mocap/webcam_pose_streamer.py)

Streams parent-relative normalized Unity local bone quaternions (17 Humanoid bones),
`hipsOffset`, and facial expression weights (`blinkLeft`, `blinkRight`, `aa`, `oh`)
smoothed with a causal One-Euro filter over UDP JSON.

CRITICAL SAFETY:
  - Calls `assert_not_protected_venv()` and `register_cuda_dll_paths()` from
    `setup_mocap_env.py` BEFORE importing/initializing `rtmlib.Wholebody3d`.
  - Uses pre-cached ONNX weights in `C:\\Users\\super\\Documents\\ComfyUI\\models\\mocap\\`.
  - Zero raw camera frames are ever written to disk.
  - Optional `--record-npz <path>` writes `raw_pose.npz`-compatible arrays directly
    consumable by `clean_and_solve_motion.py --backend rtmw3d`.
"""

from __future__ import annotations

import argparse
import json
import math
import os
import signal
import socket
import sys
import threading
import time
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

import numpy as np

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

from setup_mocap_env import (  # noqa: E402
    assert_not_protected_venv,
    ensure_model_weights,
    register_cuda_dll_paths,
    resolve_mocap_paths,
)
from clean_and_solve_motion import (  # noqa: E402
    ARKIT52_MIRROR_PAIRS,
    CANONICAL_ARKIT52_NAMES,
    COCO_FACE_START,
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
    LOWER_ARM_LEN,
    LOWER_LEG_LEN,
    REST_ANKLE_Y,
    REST_HIPS_Y,
    TORSO_LEN,
    UPPER_ARM_LEN,
    UPPER_LEG_LEN,
    _extract_hand_features_rtmw3d,
    extract_arkit52_expressions_rtmw3d,
    extract_face_expressions_rtmw3d,
)


BODY_BONES_17: Tuple[str, ...] = (
    "Hips",
    "Spine",
    "Chest",
    "Neck",
    "Head",
    "LeftUpperArm",
    "LeftLowerArm",
    "LeftHand",
    "RightUpperArm",
    "RightLowerArm",
    "RightHand",
    "LeftUpperLeg",
    "LeftLowerLeg",
    "LeftFoot",
    "RightUpperLeg",
    "RightLowerLeg",
    "RightFoot",
)

FINGER_BONES_30: Tuple[str, ...] = (
    "LeftThumbProximal", "LeftThumbIntermediate", "LeftThumbDistal",
    "LeftIndexProximal", "LeftIndexIntermediate", "LeftIndexDistal",
    "LeftMiddleProximal", "LeftMiddleIntermediate", "LeftMiddleDistal",
    "LeftRingProximal", "LeftRingIntermediate", "LeftRingDistal",
    "LeftLittleProximal", "LeftLittleIntermediate", "LeftLittleDistal",
    "RightThumbProximal", "RightThumbIntermediate", "RightThumbDistal",
    "RightIndexProximal", "RightIndexIntermediate", "RightIndexDistal",
    "RightMiddleProximal", "RightMiddleIntermediate", "RightMiddleDistal",
    "RightRingProximal", "RightRingIntermediate", "RightRingDistal",
    "RightLittleProximal", "RightLittleIntermediate", "RightLittleDistal",
)

STREAMER_BONES: Tuple[str, ...] = BODY_BONES_17 + FINGER_BONES_30

PARENT_BONE_MAP: Dict[str, Optional[str]] = {
    "Hips": None,
    "Spine": "Hips",
    "Chest": "Spine",
    "Neck": "Chest",
    "Head": "Neck",
    "LeftUpperArm": "Chest",
    "LeftLowerArm": "LeftUpperArm",
    "LeftHand": "LeftLowerArm",
    "RightUpperArm": "Chest",
    "RightLowerArm": "RightUpperArm",
    "RightHand": "RightLowerArm",
    "LeftUpperLeg": "Hips",
    "LeftLowerLeg": "LeftUpperLeg",
    "LeftFoot": "LeftLowerLeg",
    "RightUpperLeg": "Hips",
    "RightLowerLeg": "RightUpperLeg",
    "RightFoot": "RightLowerLeg",
    # 30 Finger bones (parent-relative chains)
    "LeftThumbProximal": "LeftHand",
    "LeftThumbIntermediate": "LeftThumbProximal",
    "LeftThumbDistal": "LeftThumbIntermediate",
    "LeftIndexProximal": "LeftHand",
    "LeftIndexIntermediate": "LeftIndexProximal",
    "LeftIndexDistal": "LeftIndexIntermediate",
    "LeftMiddleProximal": "LeftHand",
    "LeftMiddleIntermediate": "LeftMiddleProximal",
    "LeftMiddleDistal": "LeftMiddleIntermediate",
    "LeftRingProximal": "LeftHand",
    "LeftRingIntermediate": "LeftRingProximal",
    "LeftRingDistal": "LeftRingIntermediate",
    "LeftLittleProximal": "LeftHand",
    "LeftLittleIntermediate": "LeftLittleProximal",
    "LeftLittleDistal": "LeftLittleIntermediate",
    "RightThumbProximal": "RightHand",
    "RightThumbIntermediate": "RightThumbProximal",
    "RightThumbDistal": "RightThumbIntermediate",
    "RightIndexProximal": "RightHand",
    "RightIndexIntermediate": "RightIndexProximal",
    "RightIndexDistal": "RightIndexIntermediate",
    "RightMiddleProximal": "RightHand",
    "RightMiddleIntermediate": "RightMiddleProximal",
    "RightMiddleDistal": "RightMiddleIntermediate",
    "RightRingProximal": "RightHand",
    "RightRingIntermediate": "RightRingProximal",
    "RightRingDistal": "RightRingIntermediate",
    "RightLittleProximal": "RightHand",
    "RightLittleIntermediate": "RightLittleProximal",
    "RightLittleDistal": "RightLittleIntermediate",
}


def _quat_from_axis_angle_xyzw(axis: Tuple[float, float, float], angle_rad: float) -> np.ndarray:
    half = 0.5 * float(angle_rad)
    s = math.sin(half)
    c = math.cos(half)
    return quat_norm_xyzw(np.array([axis[0] * s, axis[1] * s, axis[2] * s, c], dtype=np.float64))


def _solve_hand_finger_local_quats(
    curls_5: np.ndarray,
    splays_4: np.ndarray,
    thumb_opp: float,
    is_left: bool,
) -> Dict[str, np.ndarray]:
    """
    Converts 5 finger curls, 4 per-finger MCP splays, and thumb opposition into 15
    parent-relative Unity normalized local quaternions (xyzw).
    Left sign = +1, Right sign = -1 so sagittal mirroring (x, -y, -z, w) is exact.
    """
    prefix = "Left" if is_left else "Right"
    sign = 1.0 if is_left else -1.0
    out: Dict[str, np.ndarray] = {}

    # Thumb: proximal carries opposition (pitch +X, yaw +/-Y) + curl (+/-Z)
    t_curl = float(np.clip(curls_5[0], 0.0, 1.15))
    t_opp = float(np.clip(thumb_opp, 0.0, 0.70))
    q_tx = _quat_from_axis_angle_xyzw((1.0, 0.0, 0.0), 0.42 * t_opp)
    q_ty = _quat_from_axis_angle_xyzw((0.0, 1.0, 0.0), sign * (0.52 * t_opp))
    q_tz = _quat_from_axis_angle_xyzw((0.0, 0.0, 1.0), sign * (0.48 * t_curl))
    out[f"{prefix}ThumbProximal"] = quat_mul_xyzw(quat_mul_xyzw(q_tx, q_ty), q_tz)
    out[f"{prefix}ThumbIntermediate"] = _quat_from_axis_angle_xyzw((0.0, 0.0, 1.0), sign * (0.62 * t_curl))
    out[f"{prefix}ThumbDistal"] = _quat_from_axis_angle_xyzw((0.0, 0.0, 1.0), sign * (0.58 * t_curl))

    finger_names = ("Index", "Middle", "Ring", "Little")
    for idx, fname in enumerate(finger_names):
        curl = float(np.clip(curls_5[idx + 1], 0.0, 1.15))
        splay = float(np.clip(splays_4[idx], -0.28, 0.28))
        # MCP proximal carries splay (yaw around +/-Y) + curl (around +/-Z)
        q_mcp_y = _quat_from_axis_angle_xyzw((0.0, 1.0, 0.0), sign * (-splay))
        q_mcp_z = _quat_from_axis_angle_xyzw((0.0, 0.0, 1.0), sign * (0.85 * curl))
        out[f"{prefix}{fname}Proximal"] = quat_mul_xyzw(q_mcp_y, q_mcp_z)
        out[f"{prefix}{fname}Intermediate"] = _quat_from_axis_angle_xyzw((0.0, 0.0, 1.0), sign * (1.05 * curl))
        out[f"{prefix}{fname}Distal"] = _quat_from_axis_angle_xyzw((0.0, 0.0, 1.0), sign * (0.72 * curl))
    return out


# ---------------------------------------------------------------------------
# Unity Coordinate Quaternion Math (xyzw) & Causal One-Euro Filter
# ---------------------------------------------------------------------------

def _norm_vec(v: np.ndarray, fallback: Sequence[float]) -> np.ndarray:
    arr = np.asarray(v, dtype=np.float64)
    n = float(np.linalg.norm(arr))
    if n > 1e-7 and np.all(np.isfinite(arr)):
        return arr / n
    fb = np.asarray(fallback, dtype=np.float64)
    fn = float(np.linalg.norm(fb))
    return fb / fn if fn > 1e-7 else np.array([0.0, 1.0, 0.0], dtype=np.float64)


def quat_norm_xyzw(q: np.ndarray) -> np.ndarray:
    arr = np.asarray(q, dtype=np.float64)
    n = float(np.linalg.norm(arr))
    if n <= 1e-12 or not np.all(np.isfinite(arr)):
        return np.array([0.0, 0.0, 0.0, 1.0], dtype=np.float64)
    return arr / n


def quat_conj_xyzw(q: np.ndarray) -> np.ndarray:
    return np.array([-q[0], -q[1], -q[2], q[3]], dtype=np.float64)


def quat_mul_xyzw(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    x1, y1, z1, w1 = float(a[0]), float(a[1]), float(a[2]), float(a[3])
    x2, y2, z2, w2 = float(b[0]), float(b[1]), float(b[2]), float(b[3])
    return quat_norm_xyzw(np.array([
        w1 * x2 + x1 * w2 + y1 * z2 - z1 * y2,
        w1 * y2 - x1 * z2 + y1 * w2 + z1 * x2,
        w1 * z2 + x1 * y2 - y1 * x2 + z1 * w2,
        w1 * w2 - x1 * x2 - y1 * y2 - z1 * z2,
    ], dtype=np.float64))


def quat_slerp_xyzw(a: np.ndarray, b: np.ndarray, t: float) -> np.ndarray:
    qa = quat_norm_xyzw(a)
    qb = quat_norm_xyzw(b)
    dot = float(np.dot(qa, qb))
    if dot < 0.0:
        qb = -qb
        dot = -dot
    if dot > 0.9995:
        return quat_norm_xyzw(qa + float(t) * (qb - qa))
    theta0 = math.acos(max(-1.0, min(1.0, dot)))
    sin0 = math.sin(theta0)
    theta = theta0 * float(t)
    s0 = math.cos(theta) - dot * math.sin(theta) / sin0
    s1 = math.sin(theta) / sin0
    return quat_norm_xyzw(s0 * qa + s1 * qb)


def mat3_to_unity_quat_xyzw(mat: np.ndarray) -> np.ndarray:
    r = np.asarray(mat, dtype=np.float64)
    tr = float(r[0, 0] + r[1, 1] + r[2, 2])
    if tr > 0.0:
        s = math.sqrt(tr + 1.0) * 2.0
        w = 0.25 * s
        x = (r[2, 1] - r[1, 2]) / s
        y = (r[0, 2] - r[2, 0]) / s
        z = (r[1, 0] - r[0, 1]) / s
    elif r[0, 0] > r[1, 1] and r[0, 0] > r[2, 2]:
        s = math.sqrt(max(1e-12, 1.0 + r[0, 0] - r[1, 1] - r[2, 2])) * 2.0
        w = (r[2, 1] - r[1, 2]) / s
        x = 0.25 * s
        y = (r[0, 1] + r[1, 0]) / s
        z = (r[0, 2] + r[2, 0]) / s
    elif r[1, 1] > r[2, 2]:
        s = math.sqrt(max(1e-12, 1.0 + r[1, 1] - r[0, 0] - r[2, 2])) * 2.0
        w = (r[0, 2] - r[2, 0]) / s
        x = (r[0, 1] + r[1, 0]) / s
        y = 0.25 * s
        z = (r[1, 2] + r[2, 1]) / s
    else:
        s = math.sqrt(max(1e-12, 1.0 + r[2, 2] - r[0, 0] - r[1, 1])) * 2.0
        w = (r[1, 0] - r[0, 1]) / s
        x = (r[0, 2] + r[2, 0]) / s
        y = (r[1, 2] + r[2, 1]) / s
        z = 0.25 * s
    return quat_norm_xyzw(np.array([x, y, z, w], dtype=np.float64))


def _basis_delta_quat(pose_cols: Tuple[np.ndarray, np.ndarray, np.ndarray], tpose_mat_t: np.ndarray) -> np.ndarray:
    r_pose = np.column_stack(pose_cols)
    r_char = r_pose @ tpose_mat_t
    return mat3_to_unity_quat_xyzw(r_char)


# T-pose basis transpose matrices in Unity character space (+X right, +Y up, +Z forward)
_TPOSE_IDENTITY_T = np.eye(3, dtype=np.float64)
# Left arm points along (-1, 0, 0), up (0, 1, 0), side (0, 0, -1) -> det = +1
_TPOSE_LEFT_ARM_T = np.column_stack([
    np.array([-1.0, 0.0, 0.0]),
    np.array([0.0, 1.0, 0.0]),
    np.array([0.0, 0.0, -1.0]),
]).T
# Right arm points along (+1, 0, 0), up (0, 1, 0), side (0, 0, +1) -> det = +1
_TPOSE_RIGHT_ARM_T = _TPOSE_IDENTITY_T
# Legs point down (0, -1, 0), forward (0, 0, +1), side = cross(down, fwd) = (-1, 0, 0) -> det = +1
_TPOSE_LEG_T = np.column_stack([
    np.array([-1.0, 0.0, 0.0]),
    np.array([0.0, -1.0, 0.0]),
    np.array([0.0, 0.0, 1.0]),
]).T


class CausalOneEuroFilter:
    """Causal Casiez One-Euro low-pass filter for scalar/vector/quaternion live streams."""

    def __init__(self, min_cutoff: float = 1.6, beta: float = 0.05, d_cutoff: float = 1.0):
        self.min_cutoff = float(min_cutoff)
        self.beta = float(beta)
        self.d_cutoff = float(d_cutoff)
        self._x_prev: Optional[np.ndarray] = None
        self._dx_prev: Optional[np.ndarray] = None
        self._t_prev: Optional[float] = None

    @staticmethod
    def _alpha(cutoff: np.ndarray, dt: float) -> np.ndarray:
        tau = 1.0 / (2.0 * math.pi * np.maximum(cutoff, 1e-4))
        return 1.0 / (1.0 + tau / max(1e-4, dt))

    def filter_array(self, x: np.ndarray, t_sec: float) -> np.ndarray:
        val = np.asarray(x, dtype=np.float64).copy()
        if self._x_prev is None or self._t_prev is None:
            self._x_prev = val
            self._dx_prev = np.zeros_like(val)
            self._t_prev = float(t_sec)
            return val.copy()

        dt = max(1e-4, float(t_sec) - self._t_prev)
        self._t_prev = float(t_sec)

        dx = (val - self._x_prev) / dt
        a_d = float(self._alpha(np.array(self.d_cutoff), dt))
        dx_hat = a_d * dx + (1.0 - a_d) * self._dx_prev
        self._dx_prev = dx_hat

        cutoff = self.min_cutoff + self.beta * np.abs(dx_hat)
        a = self._alpha(cutoff, dt)
        filtered = a * val + (1.0 - a) * self._x_prev
        self._x_prev = filtered
        return filtered.copy()

    def filter_quat_xyzw(self, q: np.ndarray, t_sec: float) -> np.ndarray:
        qn = quat_norm_xyzw(q)
        if self._x_prev is not None and float(np.dot(qn, self._x_prev)) < 0.0:
            qn = -qn
        filtered = self.filter_array(qn, t_sec)
        qn_out = quat_norm_xyzw(filtered)
        self._x_prev = qn_out
        return qn_out


# ---------------------------------------------------------------------------
# 133-Keypoint Frame -> Unity Character Space & Parent-Relative Bone Quats
# ---------------------------------------------------------------------------

def _orthonormal_frame_from_right_up(
    right_hint: np.ndarray,
    up_hint: np.ndarray,
    fb_right: Sequence[float] = (1.0, 0.0, 0.0),
    fb_up: Sequence[float] = (0.0, 1.0, 0.0),
) -> Tuple[np.ndarray, np.ndarray, np.ndarray]:
    r = _norm_vec(right_hint, fb_right)
    u = _norm_vec(up_hint, fb_up)
    fwd = _norm_vec(np.cross(r, u), (0.0, 0.0, 1.0))
    u = _norm_vec(np.cross(fwd, r), fb_up)
    r = _norm_vec(np.cross(u, fwd), fb_right)
    return r, u, fwd


def _arm_char_quat(
    along_dir: np.ndarray,
    up_hint: np.ndarray,
    is_left: bool,
) -> np.ndarray:
    tpose_t = _TPOSE_LEFT_ARM_T if is_left else _TPOSE_RIGHT_ARM_T
    fb_dir = (-1.0, 0.0, 0.0) if is_left else (1.0, 0.0, 0.0)
    d = _norm_vec(along_dir, fb_dir)
    u = _norm_vec(up_hint, (0.0, 1.0, 0.0))
    if abs(float(np.dot(d, u))) > 0.96:
        u = np.array([0.0, 0.0, 1.0], dtype=np.float64)
    side = _norm_vec(np.cross(d, u), (0.0, 0.0, -1.0 if is_left else 1.0))
    u_ortho = _norm_vec(np.cross(side, d), (0.0, 1.0, 0.0))
    return _basis_delta_quat((d, u_ortho, side), tpose_t)


def _leg_char_quat(down_dir: np.ndarray, fwd_hint: np.ndarray) -> np.ndarray:
    d = _norm_vec(down_dir, (0.0, -1.0, 0.0))
    f = _norm_vec(fwd_hint, (0.0, 0.0, 1.0))
    if abs(float(np.dot(d, f))) > 0.96:
        f = np.array([0.0, 0.0, 1.0], dtype=np.float64)
    side = _norm_vec(np.cross(d, f), (-1.0, 0.0, 0.0))
    f_ortho = _norm_vec(np.cross(side, d), (0.0, 0.0, 1.0))
    return _basis_delta_quat((side, d, f_ortho), _TPOSE_LEG_T)


def _mirror_joints_unity_sagittal(pts_u: np.ndarray) -> np.ndarray:
    """Mirrors Unity-character-space 133 keypoints across X=0 AND swaps L <-> R landmarks."""
    m = pts_u.copy()
    m[:, 0] = -m[:, 0]

    swap_pairs = [
        (COCO_L_EYE, COCO_R_EYE),
        (COCO_L_EAR, COCO_R_EAR),
        (COCO_L_SHOULDER, COCO_R_SHOULDER),
        (COCO_L_ELBOW, COCO_R_ELBOW),
        (COCO_L_WRIST, COCO_R_WRIST),
        (COCO_L_HIP, COCO_R_HIP),
        (COCO_L_KNEE, COCO_R_KNEE),
        (COCO_L_ANKLE, COCO_R_ANKLE),
        (COCO_L_BIG_TOE, COCO_R_BIG_TOE),
        (18, 21),  # small toe
        (COCO_L_HEEL, COCO_R_HEEL),
    ]
    for li, ri in swap_pairs:
        tmp = m[li].copy()
        m[li] = m[ri]
        m[ri] = tmp

    # Swap 21 left/right hand landmarks
    l_hand = m[COCO_L_HAND_START : COCO_L_HAND_START + 21].copy()
    r_hand = m[COCO_R_HAND_START : COCO_R_HAND_START + 21].copy()
    m[COCO_L_HAND_START : COCO_L_HAND_START + 21] = r_hand
    m[COCO_R_HAND_START : COCO_R_HAND_START + 21] = l_hand
    return m


class LivePoseRetargeter:
    """
    Converts streaming RTMW3D-x 133 keypoints into filtered parent-relative Unity quaternions
    for all 47 bones (17 body + 30 fingers), causal stance-foot locking, legacy 4 expressions,
    and full 52 canonical Apple ARKit facial weights.
    """

    def __init__(self, mirror: bool = False):
        self.mirror = bool(mirror)
        self._origin_u: Optional[float] = None
        self._floor_v: Optional[float] = None
        self._z_origin: Optional[float] = None
        self._mpp: Optional[float] = None

        self._bone_filters: Dict[str, CausalOneEuroFilter] = {
            b: CausalOneEuroFilter(
                min_cutoff=2.4 if b in FINGER_BONES_30 else 1.8,
                beta=0.08 if b in FINGER_BONES_30 else 0.06,
            )
            for b in STREAMER_BONES
        }
        self._hips_filter = CausalOneEuroFilter(min_cutoff=1.4, beta=0.04)
        self._expr_filters: Dict[str, CausalOneEuroFilter] = {
            k: CausalOneEuroFilter(min_cutoff=2.2, beta=0.04)
            for k in ("blinkLeft", "blinkRight", "aa", "oh")
        }
        self._arkit_filter = CausalOneEuroFilter(min_cutoff=2.4, beta=0.05)
        self._viewer_head_filter = CausalOneEuroFilter(min_cutoff=1.8, beta=0.05)
        self._prev_q_norm: Dict[str, np.ndarray] = {}

        # Causal stance-foot contact state (hysteresis anti-skate / anti-float)
        self._prev_l_ank_xz: Optional[np.ndarray] = None
        self._prev_r_ank_xz: Optional[np.ndarray] = None
        self._prev_stance_t: Optional[float] = None
        self._l_stance_locked: bool = True
        self._r_stance_locked: bool = True
        self._l_locked_xz: Optional[np.ndarray] = None
        self._r_locked_xz: Optional[np.ndarray] = None
        self.last_arkit52: Dict[str, float] = {k: 0.0 for k in CANONICAL_ARKIT52_NAMES}
        self.last_stance: Dict[str, bool] = {"left": True, "right": True}
        self.last_viewer_head: Dict[str, float] = {
            "x": 0.0,
            "y": 0.0,
            "z": 0.60,
            "yawDeg": 0.0,
            "pitchDeg": 0.0,
            "rollDeg": 0.0,
            "confidence": 0.0,
        }

    def estimate_viewer_head_pose(
        self,
        kpts2d: np.ndarray,
        scores: np.ndarray,
        t_sec: float,
        frame_w: int = 640,
        frame_h: int = 480,
    ) -> Dict[str, float]:
        """
        Estimates seated viewer 3D head pose relative to monitor center in meters
        using inter-ocular / ear-width pinhole projection + causal One-Euro filtering.
        Strictly RAM-only (zero image frames persisted).
        """
        w = max(64.0, float(frame_w))
        h = max(64.0, float(frame_h))
        # Assume ~60 deg horizontal webcam FOV
        fx = 0.5 * w / math.tan(math.radians(30.0))

        l_eye = kpts2d[COCO_L_EYE]
        r_eye = kpts2d[COCO_R_EYE]
        l_ear = kpts2d[COCO_L_EAR]
        r_ear = kpts2d[COCO_R_EAR]
        nose = kpts2d[COCO_NOSE]

        sc_le = float(scores[COCO_L_EYE]) if np.isfinite(scores[COCO_L_EYE]) else 0.0
        sc_re = float(scores[COCO_R_EYE]) if np.isfinite(scores[COCO_R_EYE]) else 0.0
        sc_la = float(scores[COCO_L_EAR]) if np.isfinite(scores[COCO_L_EAR]) else 0.0
        sc_ra = float(scores[COCO_R_EAR]) if np.isfinite(scores[COCO_R_EAR]) else 0.0
        sc_no = float(scores[COCO_NOSE]) if np.isfinite(scores[COCO_NOSE]) else 0.0

        eye_ok = sc_le > 0.25 and sc_re > 0.25 and bool(np.all(np.isfinite(l_eye))) and bool(np.all(np.isfinite(r_eye)))
        ear_ok = sc_la > 0.25 and sc_ra > 0.25 and bool(np.all(np.isfinite(l_ear))) and bool(np.all(np.isfinite(r_ear)))
        nose_ok = sc_no > 0.25 and bool(np.all(np.isfinite(nose)))
        eye_px = float(np.linalg.norm(r_eye - l_eye)) if eye_ok else 0.0
        ear_px = float(np.linalg.norm(r_ear - l_ear)) if ear_ok else 0.0

        z_est = 0.60
        conf = 0.0
        if eye_px > 4.0 and math.isfinite(eye_px):
            z_est = 0.063 * fx / eye_px
            conf = min(1.0, 0.5 * (sc_le + sc_re))
        elif ear_px > 8.0 and math.isfinite(ear_px):
            z_est = 0.150 * fx / ear_px
            conf = min(1.0, 0.5 * (sc_la + sc_ra)) * 0.85
        elif nose_ok:
            conf = min(1.0, sc_no) * 0.55

        z_clamped = float(np.clip(z_est if math.isfinite(z_est) else 0.60, 0.25, 1.50))

        if eye_ok:
            head_cx = 0.5 * float(l_eye[0] + r_eye[0])
            head_cy = 0.5 * float(l_eye[1] + r_eye[1])
        elif ear_ok:
            head_cx = 0.5 * float(l_ear[0] + r_ear[0])
            head_cy = 0.5 * float(l_ear[1] + r_ear[1])
        elif nose_ok:
            head_cx = float(nose[0])
            head_cy = float(nose[1])
        else:
            head_cx = 0.5 * w
            head_cy = 0.5 * h

        # Moving viewer's head right relative to the monitor shifts the face left in unmirrored webcam coordinates.
        x_m = float(np.clip(-(head_cx - 0.5 * w) * z_clamped / fx, -0.35, 0.35))
        y_m = float(np.clip((0.5 * h - head_cy) * z_clamped / fx, -0.25, 0.25))

        yaw_deg = 0.0
        pitch_deg = 0.0
        roll_deg = 0.0
        if eye_ok and eye_px > 4.0:
            dx_e = float(r_eye[0] - l_eye[0])
            dy_e = float(r_eye[1] - l_eye[1])
            roll_deg = float(np.clip(math.degrees(math.atan2(dy_e, dx_e if abs(dx_e) > 1e-4 else 1e-4)), -30.0, 30.0))
            if nose_ok:
                mid_x = 0.5 * float(l_eye[0] + r_eye[0])
                mid_y = 0.5 * float(l_eye[1] + r_eye[1])
                yaw_deg = float(np.clip(((float(nose[0]) - mid_x) / eye_px) * 42.0, -45.0, 45.0))
                pitch_deg = float(np.clip((((float(nose[1]) - mid_y) / eye_px) - 0.52) * 35.0, -35.0, 35.0))

        raw_vec = np.array([x_m, y_m, z_clamped, yaw_deg, pitch_deg, roll_deg], dtype=np.float64)
        if not np.all(np.isfinite(raw_vec)):
            raw_vec = np.array([0.0, 0.0, 0.60, 0.0, 0.0, 0.0], dtype=np.float64)
            conf = 0.0
        safe_conf = float(np.clip(conf if math.isfinite(conf) else 0.0, 0.0, 1.0))
        safe_t = float(t_sec) if math.isfinite(float(t_sec)) else 0.0
        filt = self._viewer_head_filter.filter_array(raw_vec, safe_t)
        if not np.all(np.isfinite(filt)):
            filt = np.array([0.0, 0.0, 0.60, 0.0, 0.0, 0.0], dtype=np.float64)
            self._viewer_head_filter._x_prev = filt.copy()
            self._viewer_head_filter._dx_prev = np.zeros_like(filt)
        self.last_viewer_head = {
            "x": round(float(np.clip(filt[0], -0.35, 0.35)), 4),
            "y": round(float(np.clip(filt[1], -0.25, 0.25)), 4),
            "z": round(float(np.clip(filt[2], 0.25, 1.50)), 4),
            "yawDeg": round(float(np.clip(filt[3], -45.0, 45.0)), 2),
            "pitchDeg": round(float(np.clip(filt[4], -35.0, 35.0)), 2),
            "rollDeg": round(float(np.clip(filt[5], -30.0, 30.0)), 2),
            "confidence": round(safe_conf, 3),
        }
        return dict(self.last_viewer_head)

    def _update_causal_stance_lock(
        self,
        pts_u: np.ndarray,
        t_sec: float,
    ) -> Tuple[np.ndarray, Dict[str, bool]]:
        """
        Causal velocity-hysteresis stance-foot lock:
          - Enters stance when ankle Y <= REST_ANKLE_Y + 0.032m AND XZ speed <= 0.25 m/s.
          - Releases stance when ankle Y > REST_ANKLE_Y + 0.052m OR XZ speed > 0.42 m/s.
          - Pins stance ankle Y >= REST_ANKLE_Y and stabilizes hips Y floor contact.
        """
        out = pts_u.copy()
        dt = max(1e-3, float(t_sec - self._prev_stance_t)) if self._prev_stance_t is not None else (1.0 / 30.0)
        self._prev_stance_t = float(t_sec)

        l_ank = out[COCO_L_ANKLE]
        r_ank = out[COCO_R_ANKLE]
        l_xz = l_ank[[0, 2]].copy()
        r_xz = r_ank[[0, 2]].copy()

        l_vel = float(np.linalg.norm(l_xz - self._prev_l_ank_xz) / dt) if self._prev_l_ank_xz is not None else 0.0
        r_vel = float(np.linalg.norm(r_xz - self._prev_r_ank_xz) / dt) if self._prev_r_ank_xz is not None else 0.0
        self._prev_l_ank_xz = l_xz.copy()
        self._prev_r_ank_xz = r_xz.copy()

        for is_left, ank, vel in ((True, l_ank, l_vel), (False, r_ank, r_vel)):
            locked = self._l_stance_locked if is_left else self._r_stance_locked
            y = float(ank[1])
            if not locked:
                if y <= REST_ANKLE_Y + 0.032 and vel <= 0.25:
                    locked = True
                    if is_left:
                        self._l_locked_xz = ank[[0, 2]].copy()
                    else:
                        self._r_locked_xz = ank[[0, 2]].copy()
            else:
                if y > REST_ANKLE_Y + 0.052 or vel > 0.42:
                    locked = False
            if is_left:
                self._l_stance_locked = locked
                if locked:
                    if self._l_locked_xz is None:
                        self._l_locked_xz = ank[[0, 2]].copy()
                    else:
                        self._l_locked_xz = 0.85 * self._l_locked_xz + 0.15 * ank[[0, 2]]
                    out[COCO_L_ANKLE, 0] = self._l_locked_xz[0]
                    out[COCO_L_ANKLE, 2] = self._l_locked_xz[1]
                    out[COCO_L_ANKLE, 1] = REST_ANKLE_Y
                else:
                    out[COCO_L_ANKLE, 1] = max(REST_ANKLE_Y, float(out[COCO_L_ANKLE, 1]))
            else:
                self._r_stance_locked = locked
                if locked:
                    if self._r_locked_xz is None:
                        self._r_locked_xz = ank[[0, 2]].copy()
                    else:
                        self._r_locked_xz = 0.85 * self._r_locked_xz + 0.15 * ank[[0, 2]]
                    out[COCO_R_ANKLE, 0] = self._r_locked_xz[0]
                    out[COCO_R_ANKLE, 2] = self._r_locked_xz[1]
                    out[COCO_R_ANKLE, 1] = REST_ANKLE_Y
                else:
                    out[COCO_R_ANKLE, 1] = max(REST_ANKLE_Y, float(out[COCO_R_ANKLE, 1]))

        return out, {"left": bool(self._l_stance_locked), "right": bool(self._r_stance_locked)}

    def _estimate_mpp(self, kpts2d: np.ndarray) -> float:
        l_sh, r_sh = kpts2d[COCO_L_SHOULDER], kpts2d[COCO_R_SHOULDER]
        l_hip, r_hip = kpts2d[COCO_L_HIP], kpts2d[COCO_R_HIP]
        mid_sh = 0.5 * (l_sh + r_sh)
        mid_hip = 0.5 * (l_hip + r_hip)
        torso_px = float(np.linalg.norm(mid_sh - mid_hip))
        cands: List[float] = []
        if torso_px > 12.0:
            cands.append(TORSO_LEN / torso_px)
        for pa, pb, target_m in (
            (l_hip, kpts2d[COCO_L_KNEE], UPPER_LEG_LEN),
            (r_hip, kpts2d[COCO_R_KNEE], UPPER_LEG_LEN),
            (kpts2d[COCO_L_KNEE], kpts2d[COCO_L_ANKLE], LOWER_LEG_LEN),
            (kpts2d[COCO_R_KNEE], kpts2d[COCO_R_ANKLE], LOWER_LEG_LEN),
        ):
            seg = float(np.linalg.norm(pa - pb))
            if seg > 10.0:
                cands.append(target_m / seg)
        inst = float(np.median(cands)) if cands else (1.5 / 500.0)
        if self._mpp is None:
            self._mpp = inst
        else:
            self._mpp = 0.90 * self._mpp + 0.10 * inst
        return self._mpp

    def process_frame(
        self,
        kpts3d: np.ndarray,
        kpts2d: np.ndarray,
        scores: np.ndarray,
        t_sec: float,
    ) -> Tuple[Dict[str, np.ndarray], np.ndarray, Dict[str, float]]:
        k3 = np.asarray(kpts3d, dtype=np.float64)
        k2 = np.asarray(kpts2d, dtype=np.float64)
        sc = np.asarray(scores, dtype=np.float64)

        mpp = self._estimate_mpp(k2)
        mid_hip_2d = 0.5 * (k2[COCO_L_HIP] + k2[COCO_R_HIP])
        lowest_ank_v = float(max(k2[COCO_L_ANKLE, 1], k2[COCO_R_ANKLE, 1]))
        pelvis_z = 0.5 * float(k3[COCO_L_HIP, 2] + k3[COCO_R_HIP, 2])

        if self._origin_u is None:
            self._origin_u = float(mid_hip_2d[0])
            self._floor_v = lowest_ank_v
            self._z_origin = pelvis_z
        else:
            self._origin_u = 0.98 * self._origin_u + 0.02 * float(mid_hip_2d[0])
            self._floor_v = 0.96 * self._floor_v + 0.04 * lowest_ank_v
            self._z_origin = 0.96 * self._z_origin + 0.04 * pelvis_z

        x_u = -(k2[:, 0] - self._origin_u) * mpp
        y_u = -(k2[:, 1] - self._floor_v) * mpp + REST_ANKLE_Y
        z_u = -(k3[:, 2] - self._z_origin) * 0.72
        pts_u = np.stack([x_u, y_u, z_u], axis=-1)
        sc_hand = sc.copy()

        if self.mirror:
            pts_u = _mirror_joints_unity_sagittal(pts_u)
            l_sc_h = sc_hand[COCO_L_HAND_START : COCO_L_HAND_START + 21].copy()
            r_sc_h = sc_hand[COCO_R_HAND_START : COCO_R_HAND_START + 21].copy()
            sc_hand[COCO_L_HAND_START : COCO_L_HAND_START + 21] = r_sc_h
            sc_hand[COCO_R_HAND_START : COCO_R_HAND_START + 21] = l_sc_h

        pts_u, stance_feet = self._update_causal_stance_lock(pts_u, t_sec)
        self.last_stance = stance_feet

        # Solve character-space bone orientations
        hips_pos = 0.5 * (pts_u[COCO_L_HIP] + pts_u[COCO_R_HIP])
        min_ank_y = min(float(pts_u[COCO_L_ANKLE, 1]), float(pts_u[COCO_R_ANKLE, 1]))
        hips_y_grounded = hips_pos[1] - max(0.0, min_ank_y - REST_ANKLE_Y) if (stance_feet["left"] or stance_feet["right"]) else hips_pos[1]
        hips_off_raw = np.array([
            float(np.clip(hips_pos[0], -0.45, 0.45)),
            float(np.clip(hips_y_grounded - REST_HIPS_Y, -0.35, 0.15)),
            float(np.clip(hips_pos[2], -0.45, 0.45)),
        ], dtype=np.float64)
        hips_off = self._hips_filter.filter_array(hips_off_raw, t_sec)

        # Pelvis frame
        hip_r = _norm_vec(pts_u[COCO_R_HIP] - pts_u[COCO_L_HIP], (1.0, 0.0, 0.0))
        v_l = pts_u[COCO_L_HIP] - pts_u[COCO_L_KNEE]
        v_r = pts_u[COCO_R_HIP] - pts_u[COCO_R_KNEE]
        p_up_hint = _norm_vec(
            max(0.05, float(v_l[1])) * _norm_vec(v_l, (0.0, 1.0, 0.0))
            + max(0.05, float(v_r[1])) * _norm_vec(v_r, (0.0, 1.0, 0.0)),
            (0.0, 1.0, 0.0),
        )
        p_r, p_u, p_f = _orthonormal_frame_from_right_up(hip_r, p_up_hint)
        q_hips = mat3_to_unity_quat_xyzw(np.column_stack([p_r, p_u, p_f]))

        # Chest frame
        sh_r = _norm_vec(pts_u[COCO_R_SHOULDER] - pts_u[COCO_L_SHOULDER], (1.0, 0.0, 0.0))
        mid_sh = 0.5 * (pts_u[COCO_L_SHOULDER] + pts_u[COCO_R_SHOULDER])
        torso_up = _norm_vec(mid_sh - hips_pos, (0.0, 1.0, 0.0))
        c_r, c_u, c_f = _orthonormal_frame_from_right_up(sh_r, torso_up)
        q_chest = mat3_to_unity_quat_xyzw(np.column_stack([c_r, c_u, c_f]))
        q_spine = quat_slerp_xyzw(q_hips, q_chest, 0.45)

        # Head & Neck frames
        ear_v = pts_u[COCO_R_EAR] - pts_u[COCO_L_EAR]
        eye_v = pts_u[COCO_R_EYE] - pts_u[COCO_L_EYE]
        head_r_raw = ear_v if np.linalg.norm(ear_v) > 0.03 else (eye_v if np.linalg.norm(eye_v) > 0.02 else c_r)
        head_r_u = _norm_vec(head_r_raw, c_r)
        head_ctr = 0.5 * (pts_u[COCO_L_EAR] + pts_u[COCO_R_EAR])
        nose_v = pts_u[COCO_NOSE] - head_ctr
        nose_perp = nose_v - head_r_u * float(np.dot(nose_v, head_r_u))
        head_f_u = _norm_vec(nose_perp, c_f) if np.linalg.norm(nose_perp) > 0.015 else c_f
        if float(np.dot(head_f_u, c_f)) < -0.25 and float(np.dot(head_r_u, c_r)) > 0.25:
            head_f_u = c_f
        head_u_u = _norm_vec(np.cross(head_f_u, head_r_u), c_u)
        head_r_u = _norm_vec(np.cross(head_u_u, head_f_u), c_r)
        q_head = mat3_to_unity_quat_xyzw(np.column_stack([head_r_u, head_u_u, head_f_u]))
        q_neck = quat_slerp_xyzw(q_chest, q_head, 0.45)

        # Arms
        l_ua_dir = pts_u[COCO_L_ELBOW] - pts_u[COCO_L_SHOULDER]
        l_fa_dir = pts_u[COCO_L_WRIST] - pts_u[COCO_L_ELBOW]
        l_ha_dir = (
            pts_u[COCO_L_HAND_START + 9] - pts_u[COCO_L_HAND_START]
            if float(sc_hand[COCO_L_HAND_START + 9]) > 0.25 and float(sc_hand[COCO_L_HAND_START]) > 0.25
            else l_fa_dir
        )
        q_l_ua = _arm_char_quat(l_ua_dir, c_u, is_left=True)
        q_l_la = _arm_char_quat(l_fa_dir, c_u, is_left=True)
        q_l_ha = _arm_char_quat(l_ha_dir, c_u, is_left=True)

        r_ua_dir = pts_u[COCO_R_ELBOW] - pts_u[COCO_R_SHOULDER]
        r_fa_dir = pts_u[COCO_R_WRIST] - pts_u[COCO_R_ELBOW]
        r_ha_dir = (
            pts_u[COCO_R_HAND_START + 9] - pts_u[COCO_R_HAND_START]
            if float(sc_hand[COCO_R_HAND_START + 9]) > 0.25 and float(sc_hand[COCO_R_HAND_START]) > 0.25
            else r_fa_dir
        )
        q_r_ua = _arm_char_quat(r_ua_dir, c_u, is_left=False)
        q_r_la = _arm_char_quat(r_fa_dir, c_u, is_left=False)
        q_r_ha = _arm_char_quat(r_ha_dir, c_u, is_left=False)

        # Legs & Feet
        l_th_dir = pts_u[COCO_L_KNEE] - pts_u[COCO_L_HIP]
        l_sh_dir = pts_u[COCO_L_ANKLE] - pts_u[COCO_L_KNEE]
        l_ft_fwd = pts_u[COCO_L_BIG_TOE] - pts_u[COCO_L_HEEL]
        if float(np.linalg.norm(l_ft_fwd)) < 0.03:
            l_ft_fwd = p_f
        q_l_ul = _leg_char_quat(l_th_dir, p_f)
        q_l_ll = _leg_char_quat(l_sh_dir, p_f)
        l_ft_r, l_ft_u, l_ft_f = _orthonormal_frame_from_right_up(
            np.cross(np.array([0.0, 1.0, 0.0]), _norm_vec(l_ft_fwd, p_f)),
            np.array([0.0, 1.0, 0.0]),
            fb_right=p_r,
        )
        q_l_ft = mat3_to_unity_quat_xyzw(np.column_stack([l_ft_r, l_ft_u, l_ft_f]))

        r_th_dir = pts_u[COCO_R_KNEE] - pts_u[COCO_R_HIP]
        r_sh_dir = pts_u[COCO_R_ANKLE] - pts_u[COCO_R_KNEE]
        r_ft_fwd = pts_u[COCO_R_BIG_TOE] - pts_u[COCO_R_HEEL]
        if float(np.linalg.norm(r_ft_fwd)) < 0.03:
            r_ft_fwd = p_f
        q_r_ul = _leg_char_quat(r_th_dir, p_f)
        q_r_ll = _leg_char_quat(r_sh_dir, p_f)
        r_ft_r, r_ft_u, r_ft_f = _orthonormal_frame_from_right_up(
            np.cross(np.array([0.0, 1.0, 0.0]), _norm_vec(r_ft_fwd, p_f)),
            np.array([0.0, 1.0, 0.0]),
            fb_right=p_r,
        )
        q_r_ft = mat3_to_unity_quat_xyzw(np.column_stack([r_ft_r, r_ft_u, r_ft_f]))

        q_char: Dict[str, np.ndarray] = {
            "Hips": q_hips,
            "Spine": q_spine,
            "Chest": q_chest,
            "Neck": q_neck,
            "Head": q_head,
            "LeftUpperArm": q_l_ua,
            "LeftLowerArm": q_l_la,
            "LeftHand": q_l_ha,
            "RightUpperArm": q_r_ua,
            "RightLowerArm": q_r_la,
            "RightHand": q_r_ha,
            "LeftUpperLeg": q_l_ul,
            "LeftLowerLeg": q_l_ll,
            "LeftFoot": q_l_ft,
            "RightUpperLeg": q_r_ul,
            "RightLowerLeg": q_r_ll,
            "RightFoot": q_r_ft,
        }

        # 30-Finger local quaternions (reusing clean_and_solve_motion curl/splay/thumb-opp math with confidence decay)
        l_curls, l_splays, l_thumb_opp, _ = _extract_hand_features_rtmw3d(pts_u[None, :, :], sc_hand[None, :], COCO_L_HAND_START, False)
        r_curls, r_splays, r_thumb_opp, _ = _extract_hand_features_rtmw3d(pts_u[None, :, :], sc_hand[None, :], COCO_R_HAND_START, True)
        finger_local_raw: Dict[str, np.ndarray] = {}
        finger_local_raw.update(_solve_hand_finger_local_quats(l_curls[0], l_splays[0], float(l_thumb_opp[0]), is_left=True))
        finger_local_raw.update(_solve_hand_finger_local_quats(r_curls[0], r_splays[0], float(r_thumb_opp[0]), is_left=False))

        # Parent-relative normalized Unity local quaternions: q_norm = inv(q_parent_char) * q_bone_char
        q_norm: Dict[str, np.ndarray] = {}
        for bone in STREAMER_BONES:
            if bone in finger_local_raw:
                raw_local = finger_local_raw[bone]
            else:
                parent = PARENT_BONE_MAP[bone]
                if parent is None:
                    raw_local = q_char[bone]
                else:
                    raw_local = quat_mul_xyzw(quat_conj_xyzw(q_char[parent]), q_char[bone])
            smoothed = self._bone_filters[bone].filter_quat_xyzw(raw_local, t_sec)
            prev = self._prev_q_norm.get(bone)
            if prev is not None and float(np.dot(smoothed, prev)) < 0.0:
                smoothed = -smoothed
            self._prev_q_norm[bone] = smoothed
            q_norm[bone] = smoothed

        # Legacy 4 VRM facial weights (swap blinkLeft <-> blinkRight when mirrored)
        face_raw = extract_face_expressions_rtmw3d(k2[None, :, :], sc[None, :])
        bl = float(face_raw["blinkLeft"][0])
        br = float(face_raw["blinkRight"][0])
        if self.mirror:
            bl, br = br, bl
        expr_vals = {
            "blinkLeft": float(np.clip(self._expr_filters["blinkLeft"].filter_array(np.array([bl]), t_sec)[0], 0.0, 1.0)),
            "blinkRight": float(np.clip(self._expr_filters["blinkRight"].filter_array(np.array([br]), t_sec)[0], 0.0, 1.0)),
            "aa": float(np.clip(self._expr_filters["aa"].filter_array(np.array([float(face_raw["aa"][0])]), t_sec)[0], 0.0, 1.0)),
            "oh": float(np.clip(self._expr_filters["oh"].filter_array(np.array([float(face_raw["oh"][0])]), t_sec)[0], 0.0, 1.0)),
        }

        # Full 52 canonical Apple ARKit facial weights (causal One-Euro filtered + full L<->R mirror swap)
        arkit_raw = extract_arkit52_expressions_rtmw3d(k2[None, :, :], sc[None, :])
        arkit_vec_raw = np.array([float(arkit_raw[n][0]) for n in CANONICAL_ARKIT52_NAMES], dtype=np.float64)
        if self.mirror:
            arkit_map_tmp = {n: arkit_vec_raw[i] for i, n in enumerate(CANONICAL_ARKIT52_NAMES)}
            for kl, kr in ARKIT52_MIRROR_PAIRS:
                arkit_map_tmp[kl], arkit_map_tmp[kr] = arkit_map_tmp[kr], arkit_map_tmp[kl]
            arkit_vec_raw = np.array([arkit_map_tmp[n] for n in CANONICAL_ARKIT52_NAMES], dtype=np.float64)
        arkit_vec_filt = np.clip(self._arkit_filter.filter_array(arkit_vec_raw, t_sec), 0.0, 1.0)
        self.last_arkit52 = {
            n: float(arkit_vec_filt[i]) if math.isfinite(float(arkit_vec_filt[i])) else 0.0
            for i, n in enumerate(CANONICAL_ARKIT52_NAMES)
        }

        return q_norm, hips_off, expr_vals

    def process_frame_u5(
        self,
        kpts3d: np.ndarray,
        kpts2d: np.ndarray,
        scores: np.ndarray,
        t_sec: float,
        frame_w: int = 640,
        frame_h: int = 480,
    ) -> Tuple[Dict[str, np.ndarray], np.ndarray, Dict[str, float], Dict[str, float], Dict[str, bool]]:
        """Extended U5 retarget helper returning (bones47, hipsOffset, legacyExpr4, arkit52, stanceFeet)."""
        q_norm, hips_off, expr_vals = self.process_frame(kpts3d, kpts2d, scores, t_sec)
        self.estimate_viewer_head_pose(kpts2d, scores, t_sec, frame_w=frame_w, frame_h=frame_h)
        return q_norm, hips_off, expr_vals, dict(self.last_arkit52), dict(self.last_stance)


# ---------------------------------------------------------------------------
# Synthetic 133-Keypoint Frame Generator (for tests & camera-free verification)
# ---------------------------------------------------------------------------

def _populate_synthetic_hand(
    u_pts: np.ndarray,
    wrist: np.ndarray,
    arm_dir: np.ndarray,
    hand_start: int,
    is_left: bool,
    hand_pose: str = "open",
) -> None:
    """Populates 21 realistic 3D hand landmarks for testing 30-finger curls, splays, and thumb opposition."""
    f_dir = _norm_vec(arm_dir, (-1.0 if is_left else 1.0, 0.0, 0.0))
    palm_down = np.array([0.0, -1.0, 0.0], dtype=np.float64)
    # Orthogonalize palm_down & side_thumb
    palm_down = _norm_vec(palm_down - f_dir * float(np.dot(palm_down, f_dir)), (0.0, -1.0, 0.0))
    thumb_side = _norm_vec(np.cross(f_dir, palm_down) if is_left else np.cross(palm_down, f_dir), (0.0, 0.0, 1.0))

    u_pts[hand_start] = wrist
    if hand_pose == "peace":
        curls = (0.85, 0.05, 0.05, 0.92, 0.95)
        splays = (0.35, 0.15, -0.15, -0.10, -0.20)
    elif hand_pose == "finger_heart":
        curls = (0.55, 0.50, 0.92, 0.95, 0.95)
        splays = (0.12, 0.05, -0.05, -0.12, -0.20)
    elif hand_pose == "fist":
        curls = (0.85, 0.95, 0.95, 0.95, 0.95)
        splays = (0.20, 0.02, 0.0, -0.02, -0.05)
    else:
        curls = (0.18, 0.18, 0.22, 0.28, 0.34)
        splays = (0.45, 0.16, 0.0, -0.12, -0.24)

    finger_bases = (
        (1, 0.032, 0.030),   # thumb
        (5, 0.072, 0.022),   # index
        (9, 0.076, 0.004),   # middle
        (13, 0.072, -0.014), # ring
        (17, 0.064, -0.030), # little
    )
    seg_len = 0.024
    for f_i, (base_off, fwd_m, side_m) in enumerate(finger_bases):
        mcp = wrist + f_dir * fwd_m + thumb_side * side_m
        u_pts[hand_start + base_off] = mcp
        bend_step = curls[f_i] * 0.95
        splay_ang = splays[f_i]
        base_ray = _norm_vec(f_dir * math.cos(splay_ang) + thumb_side * math.sin(splay_ang), f_dir)
        cur = mcp
        for j in range(1, 4):
            ang = bend_step * j
            ray = _norm_vec(base_ray * math.cos(ang) + palm_down * math.sin(ang), palm_down)
            cur = cur + ray * seg_len
            u_pts[hand_start + base_off + j] = cur


def generate_synthetic_rtmw3d_frame(
    frame_idx: int,
    fps: float = 30.0,
    width: int = 640,
    height: int = 480,
    left_hand_pose: str = "open",
    right_hand_pose: str = "peace",
) -> Tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """
    Generates a clean synthetic 133-keypoint person frame in pixel + 3D coords:
    subject stands facing camera, smoothly waves their RIGHT arm, sways slightly,
    blinks periodically, and opens mouth.
    """
    t = frame_idx / max(1.0, float(fps))
    mpp = 1.0 / 220.0  # 220 px per meter
    u0 = width * 0.5
    v_floor = height * 0.88

    # Construct in Unity character space first (+X subject RIGHT, +Y UP, +Z FORWARD)
    u_pts = np.zeros((133, 3), dtype=np.float64)
    sway_x = 0.04 * math.sin(2.0 * math.pi * 0.6 * t)

    hips = np.array([sway_x, REST_HIPS_Y, 0.0])
    l_hip = hips + np.array([-0.08, -0.04, 0.0])
    r_hip = hips + np.array([0.08, -0.04, 0.0])
    l_knee = np.array([-0.09, 0.53, 0.04])
    r_knee = np.array([0.09, 0.53, 0.04])
    l_ank = np.array([-0.09, REST_ANKLE_Y, 0.0])
    r_ank = np.array([0.09, REST_ANKLE_Y, 0.0])

    mid_sh = hips + np.array([0.0, TORSO_LEN, 0.0])
    l_sh = mid_sh + np.array([-0.14, 0.0, 0.0])
    r_sh = mid_sh + np.array([0.14, 0.0, 0.0])
    head = mid_sh + np.array([0.0, 0.19, 0.0])

    # Left arm relaxed slightly down-outward
    l_el = l_sh + np.array([-0.14, -0.17, 0.02])
    l_wr = l_el + np.array([-0.10, -0.18, 0.05])

    # Right arm raised waving actively (strong L/R asymmetry for mirror tests)
    wave_ang = 0.65 + 0.45 * math.sin(2.0 * math.pi * 1.2 * t)
    r_el = r_sh + np.array([math.cos(wave_ang) * UPPER_ARM_LEN, math.sin(wave_ang) * UPPER_ARM_LEN, 0.06])
    r_wr = r_el + np.array([0.05, LOWER_ARM_LEN * 0.92, 0.08])

    u_pts[COCO_NOSE] = head + np.array([0.0, 0.0, 0.11])
    u_pts[COCO_L_EYE] = head + np.array([-0.035, 0.03, 0.095])
    u_pts[COCO_R_EYE] = head + np.array([0.035, 0.03, 0.095])
    u_pts[COCO_L_EAR] = head + np.array([-0.08, 0.01, 0.0])
    u_pts[COCO_R_EAR] = head + np.array([0.08, 0.01, 0.0])
    u_pts[COCO_L_SHOULDER] = l_sh
    u_pts[COCO_R_SHOULDER] = r_sh
    u_pts[COCO_L_ELBOW] = l_el
    u_pts[COCO_R_ELBOW] = r_el
    u_pts[COCO_L_WRIST] = l_wr
    u_pts[COCO_R_WRIST] = r_wr
    u_pts[COCO_L_HIP] = l_hip
    u_pts[COCO_R_HIP] = r_hip
    u_pts[COCO_L_KNEE] = l_knee
    u_pts[COCO_R_KNEE] = r_knee
    u_pts[COCO_L_ANKLE] = l_ank
    u_pts[COCO_R_ANKLE] = r_ank
    u_pts[COCO_L_BIG_TOE] = l_ank + np.array([0.0, -0.06, 0.13])
    u_pts[COCO_L_HEEL] = l_ank + np.array([0.0, -0.06, -0.04])
    u_pts[COCO_R_BIG_TOE] = r_ank + np.array([0.0, -0.06, 0.13])
    u_pts[COCO_R_HEEL] = r_ank + np.array([0.0, -0.06, -0.04])

    # Hands (21 pts each with realistic articulated finger geometry)
    _populate_synthetic_hand(u_pts, l_wr, l_wr - l_el, COCO_L_HAND_START, is_left=True, hand_pose=left_hand_pose)
    _populate_synthetic_hand(u_pts, r_wr, r_wr - r_el, COCO_R_HAND_START, is_left=False, hand_pose=right_hand_pose)

    # Convert Unity coords -> RTMW3D pixel (kpts2d) + camera 3D (kpts3d)
    kpts2d = np.zeros((133, 2), dtype=np.float32)
    kpts2d[:, 0] = (u0 - u_pts[:, 0] / mpp).astype(np.float32)
    kpts2d[:, 1] = (v_floor - (u_pts[:, 1] - REST_ANKLE_Y) / mpp).astype(np.float32)

    # Synthetic 2D 68-point face landmarks (jaw 0..16, brows 17..26, nose 27..35, eyes 36..47, mouth 48..67)
    cx_face = float(kpts2d[COCO_NOSE, 0])
    cy_face = float(kpts2d[COCO_NOSE, 1])
    # Jaw contour (0..16) with chin at index 8
    for ji in range(17):
        ang = math.pi * (ji / 16.0)
        kpts2d[COCO_FACE_START + ji] = [
            cx_face - 22.0 * math.cos(ang),
            cy_face - 2.0 + 24.0 * math.sin(ang),
        ]
    # Brows (17..21 right brow, 22..26 left brow)
    brow_lift = 2.0 * max(0.0, math.sin(2.0 * math.pi * 0.5 * t))
    for bi in range(5):
        kpts2d[COCO_FACE_START + 17 + bi] = [cx_face - 18.0 + bi * 3.5, cy_face - 12.5 - brow_lift]
        kpts2d[COCO_FACE_START + 22 + bi] = [cx_face + 4.0 + bi * 3.5, cy_face - 12.5 - brow_lift]
    # Nose bridge & nostrils (27..35)
    for ni in range(4):
        kpts2d[COCO_FACE_START + 27 + ni] = [cx_face, cy_face - 6.0 + ni * 3.0]
    for ni in range(5):
        kpts2d[COCO_FACE_START + 31 + ni] = [cx_face - 4.0 + ni * 2.0, cy_face + 4.0]

    eye_open_y = 0.25 if (frame_idx % 20 == 10) else 1.5
    # Right eye (face 36..41) & Left eye (face 42..47)
    for base_off, ox in ((36, -12.0), (42, 12.0)):
        idx = COCO_FACE_START + base_off
        kpts2d[idx + 0] = [cx_face + ox - 5.0, cy_face - 6.0]
        kpts2d[idx + 3] = [cx_face + ox + 5.0, cy_face - 6.0]
        kpts2d[idx + 1] = [cx_face + ox - 2.0, cy_face - 6.0 - eye_open_y]
        kpts2d[idx + 2] = [cx_face + ox + 2.0, cy_face - 6.0 - eye_open_y]
        kpts2d[idx + 5] = [cx_face + ox - 2.0, cy_face - 6.0 + eye_open_y]
        kpts2d[idx + 4] = [cx_face + ox + 2.0, cy_face - 6.0 + eye_open_y]

    # Mouth outer (48..59) & inner (60..67)
    m_open = 5.0 * max(0.0, math.sin(2.0 * math.pi * 0.8 * t))
    smile_lift = 2.0 * max(0.0, math.cos(2.0 * math.pi * 0.4 * t))
    m_base = COCO_FACE_START + 48
    kpts2d[m_base + 0] = [cx_face - 9.5, cy_face + 10.0 - smile_lift]
    kpts2d[m_base + 3] = [cx_face, cy_face + 8.5 - m_open * 0.35]
    kpts2d[m_base + 6] = [cx_face + 9.5, cy_face + 10.0 - smile_lift]
    kpts2d[m_base + 9] = [cx_face, cy_face + 12.5 + m_open * 0.65]
    for off_i, (mx, my) in (
        (1, (-6.0, 9.0)), (2, (-3.0, 8.6)), (4, (3.0, 8.6)), (5, (6.0, 9.0)),
        (7, (6.0, 11.4)), (8, (3.0, 12.0)), (10, (-3.0, 12.0)), (11, (-6.0, 11.4)),
    ):
        kpts2d[m_base + off_i] = [cx_face + mx, cy_face + my]
    kpts2d[m_base + 12] = [cx_face - 6.0, cy_face + 10.0]
    kpts2d[m_base + 13] = [cx_face - 3.0, cy_face + 10.0 - m_open * 0.8]
    kpts2d[m_base + 14] = [cx_face, cy_face + 10.0 - m_open]
    kpts2d[m_base + 15] = [cx_face + 3.0, cy_face + 10.0 - m_open * 0.8]
    kpts2d[m_base + 16] = [cx_face + 6.0, cy_face + 10.0]
    kpts2d[m_base + 17] = [cx_face + 3.0, cy_face + 10.0 + m_open * 0.8]
    kpts2d[m_base + 18] = [cx_face, cy_face + 10.0 + m_open]
    kpts2d[m_base + 19] = [cx_face - 3.0, cy_face + 10.0 + m_open * 0.8]

    kpts3d = np.zeros((133, 3), dtype=np.float32)
    kpts3d[:, 0] = kpts2d[:, 0]
    kpts3d[:, 1] = kpts2d[:, 1]
    kpts3d[:, 2] = (-u_pts[:, 2] / 0.72).astype(np.float32)

    scores = np.full((133,), 0.94, dtype=np.float32)
    bbox = np.array([
        float(np.min(kpts2d[:17, 0]) - 24.0),
        float(np.min(kpts2d[:17, 1]) - 36.0),
        float(np.max(kpts2d[:17, 0]) + 24.0),
        float(np.max(kpts2d[:17, 1]) + 20.0),
    ], dtype=np.float32)
    return kpts3d, kpts2d, scores, bbox


# ---------------------------------------------------------------------------
# Streaming Runner (Camera / Video / Synthetic)
# ---------------------------------------------------------------------------

def _init_wholebody3d(device: str, cache_dir: Optional[Path] = None):
    assert_not_protected_venv()
    register_cuda_dll_paths()

    from rtmlib import Wholebody3d

    resolved_cache = resolve_mocap_paths(cache_dir=cache_dir)["cache_dir"]
    models = ensure_model_weights(resolved_cache, offline=True, verify_sha=True)
    return Wholebody3d(
        det=str(models["det"]["path"]),
        det_input_size=tuple(models["det"]["input_size"]),
        pose=str(models["pose"]["path"]),
        pose_input_size=tuple(models["pose"]["input_size"]),
        backend="onnxruntime",
        device=device,
    )


def _build_udp_pose_packet(
    idx: int,
    mirror: bool,
    hips_off: np.ndarray,
    q_norm: Dict[str, np.ndarray],
    expr: Dict[str, float],
    arkit52: Dict[str, float],
    stance: Dict[str, bool],
    active_token: str,
    viewer_head: Optional[Dict[str, float]] = None,
) -> dict:
    packet = {
        "type": "live_pose",
        "schemaVersion": 2,
        "timestampMs": int(round(time.time() * 1000.0)),
        "frameIndex": idx,
        "mirror": bool(mirror),
        "hipsOffset": [round(float(v), 4) for v in hips_off],
        "stanceFeet": {"left": bool(stance.get("left", False)), "right": bool(stance.get("right", False))},
        "bones": {b: [round(float(v), 4) for v in q_norm[b]] for b in STREAMER_BONES},
        "expressions": {k: round(float(v), 4) for k, v in expr.items()},
        "arkit52": {k: round(float(v), 3) for k, v in arkit52.items()},
    }
    if viewer_head is not None:
        packet["viewerHead"] = dict(viewer_head)
    if active_token:
        packet["sessionToken"] = active_token
    return packet


ALLOWED_LOOPBACK_UDP_HOSTS = frozenset({"127.0.0.1", "localhost", "::1"})


def _validate_udp_host(udp_host: str, allow_non_loopback: bool = False) -> str:
    clean_host = (udp_host or "127.0.0.1").strip()
    if not allow_non_loopback and clean_host.lower() not in ALLOWED_LOOPBACK_UDP_HOSTS:
        raise ValueError(
            f"Refusing non-loopback UDP destination '{clean_host}'. "
            "Pass --allow-non-loopback (or allow_non_loopback=True) to explicitly opt in."
        )
    return clean_host


def run_streamer(
    source: str = "0",
    udp_host: str = "127.0.0.1",
    udp_port: int = 39540,
    mirror: bool = False,
    fps: float = 30.0,
    record_npz: Optional[Path] = None,
    max_frames: int = 0,
    device: str = "cuda",
    cache_dir: Optional[Path] = None,
    sleep_realtime: bool = False,
    session_token: Optional[str] = None,
    stop_file: Optional[Path] = None,
    stop_event: Optional[threading.Event] = None,
    allow_non_loopback: bool = False,
) -> dict:
    assert_not_protected_venv()
    register_cuda_dll_paths()
    udp_host = _validate_udp_host(udp_host, allow_non_loopback=allow_non_loopback)

    active_token = (
        session_token.strip()
        if session_token is not None
        else os.environ.get("MIYUKI_WEBCAM_TOKEN", "").strip()
    )

    stop_file_path = Path(stop_file) if stop_file is not None else None
    sig_stop = threading.Event()
    prev_sigterm = None
    installed_sigterm = False
    if threading.current_thread() is threading.main_thread() and hasattr(signal, "SIGTERM"):
        try:
            prev_sigterm = signal.getsignal(signal.SIGTERM)
            signal.signal(signal.SIGTERM, lambda _signum, _frame: sig_stop.set())
            installed_sigterm = True
        except (ValueError, OSError):
            installed_sigterm = False

    def _should_stop() -> bool:
        if sig_stop.is_set():
            return True
        if stop_event is not None and stop_event.is_set():
            return True
        if stop_file_path is not None and stop_file_path.exists():
            return True
        return False

    def _sleep_remaining(rem_sec: float) -> None:
        end_t = time.perf_counter() + rem_sec
        while True:
            if _should_stop():
                return
            left = end_t - time.perf_counter()
            if left <= 0.0:
                return
            time.sleep(min(left, 0.025))

    retargeter = LivePoseRetargeter(mirror=mirror)
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)

    rec_k3: List[np.ndarray] = []
    rec_k2: List[np.ndarray] = []
    rec_sc: List[np.ndarray] = []
    rec_bb: List[np.ndarray] = []
    rec_det: List[bool] = []
    rec_ts: List[float] = []

    frame_w = 640
    frame_h = 480
    applied_rotation_deg = 0
    frames_sent = 0
    cap = None
    in_container = None
    wb = None
    target_dt = 1.0 / max(1.0, float(fps))
    packets_preview: List[dict] = []

    try:
        src_clean = (source or "synthetic").strip()
        if src_clean.lower() == "synthetic":
            n_frames = max_frames if max_frames > 0 else 60
            for idx in range(n_frames):
                if _should_stop():
                    break
                frame_t0 = time.perf_counter()
                t_rel = idx / max(1.0, float(fps))
                k3, k2, sc, bb = generate_synthetic_rtmw3d_frame(idx, fps=fps, width=frame_w, height=frame_h)
                q_norm, hips_off, expr, arkit52, stance = retargeter.process_frame_u5(
                    k3, k2, sc, t_rel, frame_w=frame_w, frame_h=frame_h
                )
                packet = _build_udp_pose_packet(
                    idx, mirror, hips_off, q_norm, expr, arkit52, stance, active_token,
                    viewer_head=retargeter.last_viewer_head,
                )
                sock.sendto(json.dumps(packet, separators=(",", ":")).encode("utf-8"), (udp_host, int(udp_port)))
                if len(packets_preview) < 4:
                    packets_preview.append(packet)

                if record_npz is not None:
                    rec_k3.append(k3.astype(np.float32))
                    rec_k2.append(k2.astype(np.float32))
                    rec_sc.append(sc.astype(np.float32))
                    rec_bb.append(bb.astype(np.float32))
                    rec_det.append(True)
                    rec_ts.append(float(t_rel))

                frames_sent += 1
                if sleep_realtime:
                    rem = target_dt - (time.perf_counter() - frame_t0)
                    if rem > 0.0:
                        _sleep_remaining(rem)
        else:
            wb = _init_wholebody3d(device=device, cache_dir=cache_dir)
            if src_clean.isdigit():
                import cv2

                cap = cv2.VideoCapture(int(src_clean))
                if not cap.isOpened():
                    raise RuntimeError(f"Could not open webcam index {src_clean}.")
                cap.set(cv2.CAP_PROP_FPS, float(fps))

                def _frame_iter():
                    idx_cam = 0
                    cam_t0 = time.perf_counter()
                    while (max_frames <= 0 or idx_cam < max_frames) and not _should_stop():
                        ok, bgr = cap.read()
                        if not ok or bgr is None:
                            break
                        t_now = max(0.0, time.perf_counter() - cam_t0)
                        yield idx_cam, bgr, t_now
                        idx_cam += 1
            else:
                import av
                from extract_video_pose3d import get_frame_rotation_deg, rotate_bgr_frame

                video_path = Path(src_clean)
                if not video_path.exists():
                    raise FileNotFoundError(f"Video source not found: {video_path}")
                in_container = av.open(str(video_path))
                if not in_container.streams.video:
                    raise ValueError(f"No video stream in {video_path}")
                v_stream = in_container.streams.video[0]
                v_stream.thread_type = "AUTO"

                def _frame_iter():
                    nonlocal applied_rotation_deg
                    idx_vid = 0
                    first_pts: Optional[float] = None
                    for frame in in_container.decode(v_stream):
                        if _should_stop():
                            break
                        if max_frames > 0 and idx_vid >= max_frames:
                            break
                        pts_sec = (
                            float(frame.pts * v_stream.time_base)
                            if frame.pts is not None and v_stream.time_base is not None
                            else idx_vid / max(1.0, float(fps))
                        )
                        if first_pts is None:
                            first_pts = pts_sec
                        bgr = frame.to_ndarray(format="bgr24")
                        rot_deg = get_frame_rotation_deg(frame, v_stream)
                        if rot_deg != 0:
                            applied_rotation_deg = rot_deg
                            bgr = rotate_bgr_frame(bgr, rot_deg)
                        yield idx_vid, bgr, max(0.0, pts_sec - first_pts)
                        idx_vid += 1

            last_k3 = np.zeros((133, 3), dtype=np.float32)
            last_k2 = np.zeros((133, 2), dtype=np.float32)
            last_sc = np.zeros((133,), dtype=np.float32)
            last_bb = np.zeros((4,), dtype=np.float32)
            has_valid_pose = False

            for idx, bgr, t_rel in _frame_iter():
                if _should_stop():
                    break
                frame_t0 = time.perf_counter()
                frame_h, frame_w = int(bgr.shape[0]), int(bgr.shape[1])
                bboxes = wb.det_model(bgr)
                is_det = False
                if bboxes is not None and len(bboxes) > 0:
                    best_bb = max(bboxes, key=lambda b: max(1.0, (b[2] - b[0]) * (b[3] - b[1])))
                    pk3, psc, _, pk2 = wb.pose_model(bgr, bboxes=[list(best_bb)])
                    k3 = pk3[0].astype(np.float32)
                    k2 = pk2[0].astype(np.float32)
                    sc = psc[0].astype(np.float32)
                    bb = np.array(best_bb, dtype=np.float32)
                    last_k3, last_k2, last_sc, last_bb = k3, k2, sc, bb
                    is_det = True
                    has_valid_pose = True
                else:
                    k3, k2, bb = last_k3, last_k2, last_bb
                    sc = np.zeros_like(last_sc)

                if has_valid_pose:
                    q_norm, hips_off, expr, arkit52, stance = retargeter.process_frame_u5(
                        k3, k2, sc, t_rel, frame_w=frame_w, frame_h=frame_h
                    )
                    packet = _build_udp_pose_packet(
                        idx, mirror, hips_off, q_norm, expr, arkit52, stance, active_token,
                        viewer_head=retargeter.last_viewer_head,
                    )
                    sock.sendto(json.dumps(packet, separators=(",", ":")).encode("utf-8"), (udp_host, int(udp_port)))
                    if len(packets_preview) < 4:
                        packets_preview.append(packet)
                    frames_sent += 1

                if record_npz is not None:
                    rec_k3.append(k3.astype(np.float32))
                    rec_k2.append(k2.astype(np.float32))
                    rec_sc.append(sc.astype(np.float32))
                    rec_bb.append(bb.astype(np.float32))
                    rec_det.append(is_det)
                    rec_ts.append(float(t_rel))

                if sleep_realtime:
                    rem = target_dt - (time.perf_counter() - frame_t0)
                    if rem > 0.0:
                        _sleep_remaining(rem)
    finally:
        if installed_sigterm:
            try:
                signal.signal(signal.SIGTERM, prev_sigterm)
            except (ValueError, OSError):
                pass
        sock.close()
        if cap is not None:
            cap.release()
        if in_container is not None:
            in_container.close()
        if record_npz is not None and len(rec_k3) > 0:
            record_npz = Path(record_npz)
            record_npz.parent.mkdir(parents=True, exist_ok=True)
            tmp_npz = record_npz.with_name(f"{record_npz.stem}.{os.getpid()}.tmp.npz")
            try:
                np.savez_compressed(
                    tmp_npz,
                    keypoints_3d=np.stack(rec_k3, axis=0),
                    keypoints_2d=np.stack(rec_k2, axis=0),
                    scores=np.stack(rec_sc, axis=0),
                    bboxes=np.stack(rec_bb, axis=0),
                    detected_mask=np.array(rec_det, dtype=bool),
                    timestamps=np.array(rec_ts, dtype=np.float64),
                    fps=np.float64(fps),
                    native_fps=np.float64(fps),
                    target_fps=np.float64(fps),
                    first_pts_sec=np.float64(0.0),
                    rotation_deg=np.int32(applied_rotation_deg),
                    video_size=np.array([frame_w, frame_h], dtype=np.int32),
                )
                os.replace(tmp_npz, record_npz)
            except Exception:
                if tmp_npz.exists():
                    try:
                        tmp_npz.unlink()
                    except OSError:
                        pass
                raise

    return {
        "source": source,
        "frames_sent": frames_sent,
        "udp_host": udp_host,
        "udp_port": int(udp_port),
        "mirror": bool(mirror),
        "record_npz": str(record_npz) if record_npz is not None else None,
        "sample_packet": packets_preview[0] if packets_preview else None,
    }


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="Live 3D Wholebody pose UDP streamer & optional raw_pose.npz recorder.")
    parser.add_argument("--source", type=str, default="0", help="Webcam index, video file path, or 'synthetic'.")
    parser.add_argument("--udp-host", type=str, default="127.0.0.1", help="Destination UDP host.")
    parser.add_argument("--udp-port", type=int, default=39540, help="Destination UDP port.")
    parser.add_argument("--mirror", action="store_true", help="Mirror pose across sagittal plane (X -> -X & L <-> R swap).")
    parser.add_argument("--fps", type=float, default=30.0, help="Target stream FPS.")
    parser.add_argument("--record-npz", type=Path, default=None, help="Optional raw_pose.npz output path.")
    parser.add_argument("--max-frames", type=int, default=0, help="Optional frame limit (0 = unlimited).")
    parser.add_argument("--device", type=str, default="cuda", choices=["cuda", "cpu"], help="Inference device.")
    parser.add_argument("--cache-dir", type=Path, default=None, help="Cached ONNX model directory.")
    parser.add_argument("--sleep-realtime", action="store_true", help="Pace video/synthetic streaming to target FPS.")
    parser.add_argument(
        "--stop-file",
        type=Path,
        default=None,
        help="Optional sentinel file path; when created on disk, exits gracefully and flushes --record-npz.",
    )
    parser.add_argument(
        "--allow-non-loopback",
        action="store_true",
        help="Explicitly allow non-loopback --udp-host destinations (disabled by default for security).",
    )
    args = parser.parse_args(argv)

    summary = run_streamer(
        source=args.source,
        udp_host=args.udp_host,
        udp_port=args.udp_port,
        mirror=args.mirror,
        fps=args.fps,
        record_npz=args.record_npz,
        max_frames=args.max_frames,
        device=args.device,
        cache_dir=args.cache_dir,
        sleep_realtime=args.sleep_realtime,
        stop_file=args.stop_file,
        allow_non_loopback=args.allow_non_loopback,
    )
    print(
        f"[webcam_pose_streamer] Streamed {summary['frames_sent']} frame(s) "
        f"from '{summary['source']}' -> udp://{summary['udp_host']}:{summary['udp_port']} "
        f"(mirror={summary['mirror']}, record_npz={summary['record_npz']})"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

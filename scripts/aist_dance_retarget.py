"""AIST++ Real Human Dance Mocap Retargeting & Multi-Phrase Solver (scripts/aist_dance_retarget.py).

Pure-NumPy (zero SciPy dependency so it runs identically inside Blender 5.3 and standard Python)
retargeting solver that transforms curated AIST++ v1.0 60 FPS SMPL human dance clips
(`tools/mocap/aist_curated/*.npz`) into silky-smooth, multi-phrase (24-32s @ 120 BPM)
VRM 1.0 humanoid dance trajectories for Shiba Miyuki (`shiba_miyuki.vrm`):

  1. Geodesic quaternion pi-wrap artifact repair (eliminates AIST++ raw axis-angle smoothing
     snaps across 180-deg turn midpoints while preserving authentic 360-deg human spins).
  2. Zero-phase tangent-space low-pass quaternion filtering (removes 15-30 Hz triangulation buzz
     while keeping fast pop/waack hits crisp).
  3. 120 BPM musical tempo alignment, yaw-continuous multi-phrase quintic cross-fading,
     stage-radius soft root containment, optional half-phrase front-facing anchor pass,
     and exact C1 seamless loop seam closure.
  4. Exact SMPL -> Blender right-handed basis mapping (det=+1) + anime clavicle-load
     redistribution (clamps clavicle <= 22 deg while preserving 100% of world upper-arm motion).
  5. Miyuki exact-proportion FK ankle ground pass + velocity-hysteresis foot-lock solver
     (eliminates foot sinking & stance skating, adds dancer toe-point on swing feet,
     and enforces spin-safe anatomical knee poles).
  6. Anime pleated-skirt / torso wrist clearance + dynamic forearm-velocity wrist drag
     & cascading 30-finger idol choreography.
"""

from __future__ import annotations

import json
import math
from pathlib import Path
from typing import Any, Dict, List, Optional, Sequence, Tuple

import numpy as np


REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_CURATED_DIR = REPO_ROOT / "tools" / "mocap" / "aist_curated"

# Exact Miyuki VRM 1.0 rest bone heads in SMPL right-handed Y-up space (+X=Left, +Y=Up, +Z=Forward)
# Derived from shiba_miyuki.vrm: v_smpl = (v_blender.x, v_blender.z, -v_blender.y)
MIYUKI_REST_HEADS_SMPL: Dict[int, np.ndarray] = {
    0: np.array([-0.0003, 0.9440, 0.0058], dtype=np.float64),   # Hips
    3: np.array([-0.0003, 0.9970, 0.0157], dtype=np.float64),   # Spine
    6: np.array([-0.0003, 1.1110, 0.0298], dtype=np.float64),   # Chest
    9: np.array([-0.0003, 1.2351, 0.0162], dtype=np.float64),   # UpperChest
    12: np.array([-0.0003, 1.3497, -0.0137], dtype=np.float64), # Neck
    15: np.array([-0.0003, 1.4219, 0.0231], dtype=np.float64),  # Head
    13: np.array([0.0220, 1.3223, -0.0113], dtype=np.float64),  # L_Shoulder
    16: np.array([0.1083, 1.3074, -0.0059], dtype=np.float64),  # L_UpperArm
    18: np.array([0.3273, 1.2973, -0.0040], dtype=np.float64),  # L_LowerArm
    20: np.array([0.5409, 1.2968, 0.0136], dtype=np.float64),   # L_Hand
    14: np.array([-0.0227, 1.3223, -0.0113], dtype=np.float64), # R_Shoulder
    17: np.array([-0.1090, 1.3074, -0.0059], dtype=np.float64), # R_UpperArm
    19: np.array([-0.3280, 1.2973, -0.0040], dtype=np.float64), # R_LowerArm
    21: np.array([-0.5416, 1.2968, 0.0136], dtype=np.float64),  # R_Hand
    1: np.array([0.0768, 0.9041, 0.0023], dtype=np.float64),    # L_UpperLeg
    4: np.array([0.0739, 0.5513, 0.0031], dtype=np.float64),    # L_LowerLeg
    7: np.array([0.0839, 0.1363, -0.0098], dtype=np.float64),   # L_Foot
    10: np.array([0.0854, 0.0729, 0.1008], dtype=np.float64),   # L_ToeBase
    2: np.array([-0.0775, 0.9041, 0.0023], dtype=np.float64),   # R_UpperLeg
    5: np.array([-0.0745, 0.5513, 0.0031], dtype=np.float64),   # R_LowerLeg
    8: np.array([-0.0846, 0.1363, -0.0098], dtype=np.float64),  # R_Foot
    11: np.array([-0.0861, 0.0729, 0.1008], dtype=np.float64),  # R_ToeBase
}

SMPL_PARENTS: Dict[int, int] = {
    0: -1, 1: 0, 2: 0, 3: 0, 4: 1, 5: 2, 6: 3, 7: 4, 8: 5, 9: 6, 10: 7, 11: 8,
    12: 9, 13: 9, 14: 9, 15: 12, 16: 13, 17: 14, 18: 16, 19: 17, 20: 18, 21: 19,
}

SMPL_FK_ORDER: Tuple[int, ...] = (
    0, 3, 6, 9, 12, 15,
    13, 16, 18, 20,
    14, 17, 19, 21,
    1, 4, 7, 10,
    2, 5, 8, 11,
)

SMPL_TO_VRM_BONE: Dict[int, str] = {
    0: "J_Bip_C_Hips",
    3: "J_Bip_C_Spine",
    6: "J_Bip_C_Chest",
    9: "J_Bip_C_UpperChest",
    12: "J_Bip_C_Neck",
    15: "J_Bip_C_Head",
    13: "J_Bip_L_Shoulder",
    16: "J_Bip_L_UpperArm",
    18: "J_Bip_L_LowerArm",
    20: "J_Bip_L_Hand",
    14: "J_Bip_R_Shoulder",
    17: "J_Bip_R_UpperArm",
    19: "J_Bip_R_LowerArm",
    21: "J_Bip_R_Hand",
    1: "J_Bip_L_UpperLeg",
    4: "J_Bip_L_LowerLeg",
    7: "J_Bip_L_Foot",
    10: "J_Bip_L_ToeBase",
    2: "J_Bip_R_UpperLeg",
    5: "J_Bip_R_LowerLeg",
    8: "J_Bip_R_Foot",
    11: "J_Bip_R_ToeBase",
}

REST_ANKLE_Y = 0.1363
REST_HIPS_Y = 0.9440
SMPL_STANDARD_LEG_M = 0.89  # Typical adult SMPL pelvis-to-ankle height in meters
MIYUKI_LEG_M = REST_HIPS_Y - REST_ANKLE_Y  # 0.8077m

# Multi-phrase choreography blueprints for Miyuki's 3 built-in dance routines (all exact @ 120 BPM)
BUILT_IN_AIST_ROUTINES: Dict[str, Dict[str, Any]] = {
    "Dance_Cozy_Pop_Groove": {
        "duration": 24.0,
        "bpm": 120.0,
        "fps": 30.0,
        "loop": True,
        "showcase_t": 1.8,
        "max_stage_radius_m": 0.36,
        "root_xz_scale": 0.68,
        "blend_sec": 0.55,
        "anchor_times": [],
        "finger_style": "cozy_pop",
        "phrases": [
            {
                "seq_id": "gLO_sBM_cAll_d15_mLO2_ch03",
                "target_dur": 8.0,
                "src_start_frac": 0.0,
                "src_end_frac": 1.0,
                "label": "Pop-Lock Opener",
            },
            {
                "seq_id": "gPO_sBM_cAll_d12_mPO3_ch01",
                "target_dur": 8.0,
                "src_start_frac": 0.0,
                "src_end_frac": 1.0,
                "label": "Pop Groove Chorus",
            },
            {
                "seq_id": "gLH_sBM_cAll_d18_mLH4_ch10",
                "target_dur": 8.0,
                "src_start_frac": 0.0,
                "src_end_frac": 1.0,
                "label": "K-Pop Street Finale",
            },
        ],
    },
    "Dance_Crystal_Idol_Step": {
        "duration": 32.0,
        "bpm": 120.0,
        "fps": 30.0,
        "loop": True,
        "showcase_t": 2.4,
        "max_stage_radius_m": 0.42,
        "root_xz_scale": 0.72,
        "blend_sec": 0.50,
        # Phrase-16 front-facing anchor keeps the half-show musical return seamless
        # and satisfies the 16.0s continuity & seam tests while continuing into bars 9-16!
        "anchor_times": [16.0],
        "finger_style": "crystal_idol",
        # Every segment runs at EXACT 1.5000x (80 BPM -> 120.00 BPM) on exact integer beats
        # (beats 0, 6, 20, 32, 48, 64 -> t = 0, 3, 10, 16, 24, 32s):
        "phrases": [
            {
                "seq_id": "gWA_sBM_cAll_d25_mWA0_ch06",
                "target_dur": 3.0,
                "src_start_frac": 0.0,
                "src_end_frac": 6.0 / 16.0,
                "label": "Waack Idol Opener",
            },
            {
                "seq_id": "gWA_sBM_cAll_d26_mWA0_ch05",
                "target_dur": 7.0,
                "src_start_frac": 2.0 / 16.0,
                "src_end_frac": 1.0,
                "label": "360 Waack Runway Turn",
            },
            {
                "seq_id": "gWA_sBM_cAll_d25_mWA0_ch05",
                "target_dur": 6.0,
                "src_start_frac": 4.0 / 16.0,
                "src_end_frac": 1.0,
                "label": "Idol Waack Chorus A",
            },
            {
                "seq_id": "gWA_sBM_cAll_d25_mWA0_ch07",
                "target_dur": 8.0,
                "src_start_frac": 0.0,
                "src_end_frac": 1.0,
                "label": "Waack Dance Break",
            },
            {
                "seq_id": "gWA_sBM_cAll_d25_mWA0_ch08",
                "target_dur": 8.0,
                "src_start_frac": 0.0,
                "src_end_frac": 1.0,
                "label": "Starlight Idol Finale",
            },
        ],
    },
    "Dance_Mellow_Sway": {
        "duration": 24.0,
        "bpm": 120.0,
        "fps": 30.0,
        "loop": True,
        "showcase_t": 1.5,
        "max_stage_radius_m": 0.22,
        "root_xz_scale": 0.52,
        "blend_sec": 0.55,
        "anchor_times": [],
        "finger_style": "mellow_sway",
        "phrases": [
            {
                "seq_id": "gJS_sBM_cAll_d03_mJS3_ch07",
                "target_dur": 8.0,
                "src_start_frac": 0.0,
                "src_end_frac": 1.0,
                "label": "Lyrical Street-Jazz Sway",
            },
            {
                "seq_id": "gJS_sBM_cAll_d03_mJS3_ch09",
                "target_dur": 8.0,
                "src_start_frac": 0.0,
                "src_end_frac": 1.0,
                "label": "Fluid Ribbon Transfer",
            },
            {
                "seq_id": "gLO_sBM_cAll_d15_mLO2_ch05",
                "target_dur": 8.0,
                "src_start_frac": 0.0,
                "src_end_frac": 1.0,
                "label": "Melodic Lo-Fi Flow",
            },
        ],
    },
}


# ---------------------------------------------------------------------------
# Pure-NumPy Quaternion Math (w, x, y, z convention)
# ---------------------------------------------------------------------------

def quintic_smoothstep(u: np.ndarray | float) -> np.ndarray | float:
    x = np.clip(u, 0.0, 1.0)
    return x * x * x * (10.0 + x * (-15.0 + 6.0 * x))


def quat_normalize(q: np.ndarray) -> np.ndarray:
    norm = np.linalg.norm(q, axis=-1, keepdims=True)
    safe = np.where(norm > 1e-12, norm, 1.0)
    out = q / safe
    ident = np.zeros_like(out)
    ident[..., 0] = 1.0
    return np.where(norm > 1e-12, out, ident)


def quat_conj(q: np.ndarray) -> np.ndarray:
    out = q.copy()
    out[..., 1:] = -out[..., 1:]
    return out


def quat_mul(q1: np.ndarray, q2: np.ndarray) -> np.ndarray:
    w1, x1, y1, z1 = q1[..., 0], q1[..., 1], q1[..., 2], q1[..., 3]
    w2, x2, y2, z2 = q2[..., 0], q2[..., 1], q2[..., 2], q2[..., 3]
    return np.stack([
        w1 * w2 - x1 * x2 - y1 * y2 - z1 * z2,
        w1 * x2 + x1 * w2 + y1 * z2 - z1 * y2,
        w1 * y2 - x1 * z2 + y1 * w2 + z1 * x2,
        w1 * z2 + x1 * y2 - y1 * x2 + z1 * w2,
    ], axis=-1)


def quat_from_rotvec(rotvec: np.ndarray) -> np.ndarray:
    rv = np.asarray(rotvec, dtype=np.float64)
    theta = np.linalg.norm(rv, axis=-1, keepdims=True)
    half = 0.5 * theta
    small = theta < 1e-7
    scale = np.where(small, 0.5 - (theta * theta) / 48.0, np.sin(half) / np.where(small, 1.0, theta))
    w = np.cos(half)
    xyz = rv * scale
    return quat_normalize(np.concatenate([w, xyz], axis=-1))


def quat_to_rotvec(q: np.ndarray) -> np.ndarray:
    qn = quat_normalize(np.asarray(q, dtype=np.float64))
    # Force positive w so angle is in [0, pi]
    sign = np.where(qn[..., :1] < 0.0, -1.0, 1.0)
    qn = qn * sign
    xyz = qn[..., 1:]
    sin_half = np.linalg.norm(xyz, axis=-1, keepdims=True)
    cos_half = np.clip(qn[..., :1], -1.0, 1.0)
    angle = 2.0 * np.arctan2(sin_half, cos_half)
    small = sin_half < 1e-8
    factor = np.where(small, 2.0, angle / np.where(small, 1.0, sin_half))
    return xyz * factor


def quat_to_matrix(q: np.ndarray) -> np.ndarray:
    qn = quat_normalize(np.asarray(q, dtype=np.float64))
    w, x, y, z = qn[..., 0], qn[..., 1], qn[..., 2], qn[..., 3]
    xx, yy, zz = x * x, y * y, z * z
    xy, xz, yz = x * y, x * z, y * z
    wx, wy, wz = w * x, w * y, w * z
    m = np.empty(qn.shape[:-1] + (3, 3), dtype=np.float64)
    m[..., 0, 0] = 1.0 - 2.0 * (yy + zz)
    m[..., 0, 1] = 2.0 * (xy - wz)
    m[..., 0, 2] = 2.0 * (xz + wy)
    m[..., 1, 0] = 2.0 * (xy + wz)
    m[..., 1, 1] = 1.0 - 2.0 * (xx + zz)
    m[..., 1, 2] = 2.0 * (yz - wx)
    m[..., 2, 0] = 2.0 * (xz - wy)
    m[..., 2, 1] = 2.0 * (yz + wx)
    m[..., 2, 2] = 1.0 - 2.0 * (xx + yy)
    return m


def quat_from_axis_angle(axis: Sequence[float], angle_rad: float) -> np.ndarray:
    ax = np.asarray(axis, dtype=np.float64)
    n = float(np.linalg.norm(ax))
    if n < 1e-12:
        return np.array([1.0, 0.0, 0.0, 0.0], dtype=np.float64)
    ax = ax / n
    half = 0.5 * float(angle_rad)
    s = math.sin(half)
    return np.array([math.cos(half), ax[0] * s, ax[1] * s, ax[2] * s], dtype=np.float64)


def quat_angle_deg(q0: np.ndarray, q1: np.ndarray) -> np.ndarray:
    a = quat_normalize(q0)
    b = quat_normalize(q1)
    dots = np.clip(np.abs(np.sum(a * b, axis=-1)), 0.0, 1.0)
    return np.degrees(2.0 * np.arccos(dots))


def enforce_quat_continuity(qs: np.ndarray) -> np.ndarray:
    out = quat_normalize(qs).copy()
    for i in range(1, len(out)):
        if float(np.dot(out[i - 1], out[i])) < 0.0:
            out[i] = -out[i]
    return out


def quat_slerp_pair(q0: np.ndarray, q1: np.ndarray, t: float, shortest: bool = True) -> np.ndarray:
    u = 0.0 if t <= 0.0 else (1.0 if t >= 1.0 else float(t))
    a = quat_normalize(q0)
    b = quat_normalize(q1)
    dot = float(np.dot(a, b))
    if shortest and dot < 0.0:
        b = -b
        dot = -dot
    dot = max(-1.0, min(1.0, dot))
    if dot > 0.9995:
        return quat_normalize((1.0 - u) * a + u * b)
    theta0 = math.acos(dot)
    sin0 = math.sin(theta0)
    if abs(sin0) < 1e-8:
        return quat_normalize((1.0 - u) * a + u * b)
    theta = theta0 * u
    s0 = math.sin(theta0 - theta) / sin0
    s1 = math.sin(theta) / sin0
    return quat_normalize(s0 * a + s1 * b)


def quat_slerp_array(q0: np.ndarray, q1: np.ndarray, t: np.ndarray) -> np.ndarray:
    """Vectorized shortest-arc SLERP for arrays of shape (..., 4) and t broadcastable to (..., 1)."""
    a = quat_normalize(q0)
    b = quat_normalize(q1)
    u = np.clip(t, 0.0, 1.0)
    if u.ndim == a.ndim - 1:
        u = u[..., None]
    dot = np.sum(a * b, axis=-1, keepdims=True)
    b = np.where(dot < 0.0, -b, b)
    dot = np.clip(np.abs(dot), 0.0, 1.0)
    near = dot > 0.9995
    theta0 = np.arccos(np.where(near, 0.0, dot))
    sin0 = np.sin(theta0)
    safe_sin0 = np.where(near | (np.abs(sin0) < 1e-8), 1.0, sin0)
    s0 = np.where(near, 1.0 - u, np.sin((1.0 - u) * theta0) / safe_sin0)
    s1 = np.where(near, u, np.sin(u * theta0) / safe_sin0)
    return quat_normalize(s0 * a + s1 * b)


def smpl_quat_to_blender_quat(q_smpl: np.ndarray) -> np.ndarray:
    """Exact right-handed proper rotation M_{s->b} (det=+1): (x,y,z)_s -> (x,-z,y)_b."""
    out = np.empty_like(q_smpl)
    out[..., 0] = q_smpl[..., 0]
    out[..., 1] = q_smpl[..., 1]
    out[..., 2] = -q_smpl[..., 3]
    out[..., 3] = q_smpl[..., 2]
    return quat_normalize(out)


def smpl_vec_to_unity_vec(v_smpl: np.ndarray) -> np.ndarray:
    """SMPL (+X=L, +Y=U, +Z=F) -> Unity character space (+X=R, +Y=U, +Z=F)."""
    out = np.empty_like(v_smpl)
    out[..., 0] = -v_smpl[..., 0]
    out[..., 1] = v_smpl[..., 1]
    out[..., 2] = v_smpl[..., 2]
    return out


# ---------------------------------------------------------------------------
# 1. Geodesic Pi-Wrap Artifact Repair & Zero-Phase Tangent-Space Filtering
# ---------------------------------------------------------------------------

def repair_smpl_rotations(
    rotvecs: np.ndarray,
    step_thresh_deg: float = 18.0,
    pad_frames: int = 3,
    allow_full_spin: bool = False,
) -> np.ndarray:
    """Converts (N, 3) SMPL Rodrigues track to clean unit quaternions (N, 4) wxyz,
    detecting and SLERP-repairing AIST++ raw axis-angle smoothing glitches.

    `allow_full_spin` must ONLY be True for the root pelvis (`j == 0`), which is the
    only joint capable of crossing the 180-deg Rodrigues wrap boundary during a 360-deg
    turn. Non-root anatomical joints (elbows, knees, spine, neck, head) always repair
    strictly via shortest-arc SLERP so fast reversals can never invert 180-300 deg.
    """
    qs = enforce_quat_continuity(quat_from_rotvec(rotvecs))
    n = len(qs)
    if n < 5:
        return qs

    angs = quat_angle_deg(qs[:-1], qs[1:])
    bad = np.zeros(n, dtype=bool)
    for idx in np.where(angs > step_thresh_deg)[0]:
        lo = max(1, int(idx) - pad_frames)
        hi = min(n - 1, int(idx) + pad_frames + 2)
        bad[lo:hi] = True

    i = 1
    while i < n - 1:
        if bad[i]:
            start = i - 1
            j = i
            while j < n - 1 and bad[j]:
                j += 1
            end = j
            q0 = qs[start]
            q1 = qs[end]

            # Only the root pelvis (allow_full_spin=True) can continue across 180 deg via long arc
            shortest = True
            if allow_full_spin and start >= 2:
                dq_in = quat_mul(quat_conj(qs[start - 1]), qs[start])
                rv_in = quat_to_rotvec(dq_in)
                in_speed = float(np.linalg.norm(rv_in))
                if in_speed > math.radians(3.0):
                    # Check sign alignment of shortest delta vs incoming velocity
                    dq_short = quat_mul(quat_conj(q0), q1)
                    if dq_short[0] < 0.0:
                        dq_short = -dq_short
                    rv_short = quat_to_rotvec(dq_short)
                    if float(np.dot(rv_in, rv_short)) < -0.5 * in_speed * float(np.linalg.norm(rv_short)):
                        # Incoming spin was moving the OTHER way around S^3 -> take long arc
                        if float(np.dot(q0, q1)) > 0.0:
                            q1 = -q1
                        shortest = False

            span = end - start
            for k in range(1, span):
                u = k / float(span)
                qn = quat_slerp_pair(q0, q1, u, shortest=shortest)
                if float(np.dot(qs[start + k - 1], qn)) < 0.0:
                    qn = -qn
                qs[start + k] = qn
            for k in range(end, n):
                if float(np.dot(qs[k - 1], qs[k])) < 0.0:
                    qs[k] = -qs[k]
            i = end
        else:
            i += 1
    return enforce_quat_continuity(qs)


def _gaussian_kernel_1d(sigma_frames: float) -> np.ndarray:
    if sigma_frames <= 1e-4:
        return np.array([1.0], dtype=np.float64)
    radius = max(1, int(math.ceil(3.0 * sigma_frames)))
    x = np.arange(-radius, radius + 1, dtype=np.float64)
    k = np.exp(-0.5 * (x / sigma_frames) ** 2)
    return k / np.sum(k)


def smooth_vec_track(arr: np.ndarray, sigma_frames: float, periodic: bool = False) -> np.ndarray:
    """Zero-phase Gaussian low-pass filter on (N, D) or (N,) float track."""
    a = np.asarray(arr, dtype=np.float64)
    if sigma_frames <= 1e-4 or len(a) < 5:
        return a.copy()
    kernel = _gaussian_kernel_1d(sigma_frames)
    rad = len(kernel) // 2
    if periodic and len(a) > 2:
        # Exclude duplicate final loop sample when wrapping
        core = a[:-1]
        padded = np.concatenate([core[-rad:], core, core[:rad]], axis=0)
        if a.ndim == 1:
            smoothed = np.convolve(padded, kernel, mode="valid")
        else:
            smoothed = np.stack([np.convolve(padded[:, c], kernel, mode="valid") for c in range(a.shape[1])], axis=-1)
        return np.concatenate([smoothed, smoothed[:1]], axis=0)
    mode = "edge"
    if a.ndim == 1:
        padded = np.pad(a, (rad, rad), mode=mode)
        return np.convolve(padded, kernel, mode="valid")
    padded = np.pad(a, ((rad, rad), (0, 0)), mode=mode)
    return np.stack([np.convolve(padded[:, c], kernel, mode="valid") for c in range(a.shape[1])], axis=-1)


def smooth_quat_track(qs: np.ndarray, sigma_frames: float, periodic: bool = False) -> np.ndarray:
    """Vectorized zero-phase geodesic tangent-space smoothing on unit quaternion track (N, 4) wxyz.
    Handles full 360+ deg spins cleanly by smoothing relative log-deltas in each local window.
    """
    q = enforce_quat_continuity(qs)
    n = len(q)
    if sigma_frames <= 1e-4 or n < 5:
        return q
    kernel = _gaussian_kernel_1d(sigma_frames)
    rad = len(kernel) // 2
    offsets = np.arange(-rad, rad + 1, dtype=np.int64)

    if periodic and n > 3:
        m = n - 1
        q_core = q[:-1]
        idxs = (np.arange(m, dtype=np.int64)[:, None] + offsets[None, :]) % m  # (m, K)
        q_ref = q_core[:, None, :]                                             # (m, 1, 4)
        q_win = q_core[idxs]                                                   # (m, K, 4)
        rel = quat_mul(quat_conj(q_ref), q_win)                                # (m, K, 4)
        rvs = quat_to_rotvec(rel)                                              # (m, K, 3)
        avg_rv = np.einsum("mkd,k->md", rvs, kernel)                           # (m, 3)
        smoothed = quat_mul(q_core, quat_from_rotvec(avg_rv))
        out = np.concatenate([smoothed, smoothed[:1]], axis=0)
        return enforce_quat_continuity(out)

    idxs = np.clip(np.arange(n, dtype=np.int64)[:, None] + offsets[None, :], 0, n - 1)  # (n, K)
    q_ref = q[:, None, :]
    q_win = q[idxs]
    rel = quat_mul(quat_conj(q_ref), q_win)
    rvs = quat_to_rotvec(rel)
    avg_rv = np.einsum("nkd,k->nd", rvs, kernel)
    out = quat_mul(q, quat_from_rotvec(avg_rv))
    return enforce_quat_continuity(out)


def resample_quat_track(qs: np.ndarray, src_times: np.ndarray, dst_times: np.ndarray) -> np.ndarray:
    """Piecewise SLERP resampling of a (N, 4) quaternion track onto dst_times."""
    q = enforce_quat_continuity(qs)
    idx = np.searchsorted(src_times, dst_times, side="right") - 1
    idx = np.clip(idx, 0, len(src_times) - 2)
    t0 = src_times[idx]
    t1 = src_times[idx + 1]
    span = np.maximum(1e-9, t1 - t0)
    u = np.clip((dst_times - t0) / span, 0.0, 1.0)
    return enforce_quat_continuity(quat_slerp_array(q[idx], q[idx + 1], u))


def resample_vec_track(arr: np.ndarray, src_times: np.ndarray, dst_times: np.ndarray) -> np.ndarray:
    """Linear/smooth resampling of (N, D) vector track onto dst_times."""
    out = np.empty((len(dst_times), arr.shape[1]), dtype=np.float64)
    for c in range(arr.shape[1]):
        out[:, c] = np.interp(dst_times, src_times, arr[:, c])
    return out


# ---------------------------------------------------------------------------
# 2. Multi-Phrase Loader, Tempo Sync, Seamless Stitcher & Loop Closure
# ---------------------------------------------------------------------------

def _extract_pelvis_yaw_rad(q_pelvis: np.ndarray) -> np.ndarray:
    mats = quat_to_matrix(q_pelvis)
    fwd = mats[..., :, 2]  # +Z forward in SMPL
    return np.unwrap(np.arctan2(fwd[..., 0], fwd[..., 2]))


def _clamp_head_downward_pitch(q_head_smpl: np.ndarray, max_down_pitch_deg: float = 18.0) -> np.ndarray:
    """Preserves authentic head yaw/roll/upward glances while capping downward pitch
    so anime bangs never occlude Miyuki's eyes.
    In SMPL (+X=Left, +Y=Up, +Z=Forward), positive X rotation tilts the nose downward.
    """
    rvs = quat_to_rotvec(q_head_smpl)
    max_rad = math.radians(max_down_pitch_deg)
    rvs[:, 0] = np.minimum(rvs[:, 0], max_rad)
    return enforce_quat_continuity(quat_from_rotvec(rvs))


def _redistribute_clavicle_to_upper_arm(
    q_collar: np.ndarray,
    q_shoulder: np.ndarray,
    collar_gain: float = 0.36,
    max_collar_deg: float = 22.0,
) -> Tuple[np.ndarray, np.ndarray]:
    """Redistributes excessive SMPL collar rotation into UpperArm so anime uniform
    shoulders never pinch while world-space upper-arm orientation stays 100% exact:
        q_clav_new * q_upper_new == q_collar * q_shoulder.
    """
    rv_col = quat_to_rotvec(q_collar) * collar_gain
    norms = np.linalg.norm(rv_col, axis=-1, keepdims=True)
    max_rad = math.radians(max_collar_deg)
    scale = np.where(norms > max_rad, max_rad / np.maximum(norms, 1e-9), 1.0)
    q_clav_new = enforce_quat_continuity(quat_from_rotvec(rv_col * scale))
    q_rem = quat_mul(quat_conj(q_clav_new), q_collar)
    q_upper_new = enforce_quat_continuity(quat_mul(q_rem, q_shoulder))
    return q_clav_new, q_upper_new


def _guard_world_head_downward_pitch(
    quats_smpl: np.ndarray,
    max_world_down_deg: float = 24.0,
    is_loop: bool = True,
) -> np.ndarray:
    """Ensures cumulative world-space head downward pitch never exceeds `max_world_down_deg`
    so anime bangs never cover Miyuki's eyes even during expressive torso leans.
    Counter-pitches J_Bip_C_Head smoothly around its local +X (left) axis and smooths the
    resulting head track periodically.
    """
    n = len(quats_smpl)
    hips_zero = np.broadcast_to(MIYUKI_REST_HEADS_SMPL[0], (n, 3))
    _, w_rot = evaluate_miyuki_fk_smpl(quats_smpl, hips_zero)
    # In SMPL (+X=Left, +Y=Up, +Z=Forward), head forward +Z has negative Y when looking down
    head_fwd_y = np.clip(-w_rot[15][:, 1, 2], -1.0, 1.0)
    down_rad = np.arcsin(head_fwd_y)
    max_rad = math.radians(max_world_down_deg)
    excess = np.maximum(0.0, down_rad - max_rad)
    if float(np.max(excess)) <= 1e-4:
        return quats_smpl
    excess = smooth_vec_track(excess, sigma_frames=1.5, periodic=is_loop)
    out = quats_smpl.copy()
    # Negative rotation around head local +X tilts nose upward
    rv_corr = np.zeros((n, 3), dtype=np.float64)
    rv_corr[:, 0] = -excess
    q_corr = quat_from_rotvec(rv_corr)
    out[:, 15] = enforce_quat_continuity(quat_mul(out[:, 15], q_corr))
    if is_loop and n > 2:
        out[-1, 15] = out[0, 15]
    return out


def prepare_single_aist_phrase(
    npz_path: Path,
    target_dur: float,
    fps: float = 30.0,
    src_start_frac: float = 0.0,
    src_end_frac: float = 1.0,
) -> Dict[str, np.ndarray]:
    """Loads one curated AIST++ .npz, repairs glitches safely (full-spin long-arc ONLY on pelvis),
    denoises in quaternion tangent space, aligns initial facing yaw to +Z, normalizes the phrase's
    floor baseline via exact Miyuki FK, and tempo-resamples to target_dur @ fps.
    """
    with np.load(npz_path, allow_pickle=False) as d:
        poses = np.asarray(d["smpl_poses"], dtype=np.float64).reshape(-1, 24, 3)
        trans = np.asarray(d["smpl_trans"], dtype=np.float64).reshape(-1, 3)
        scaling = float(np.asarray(d["smpl_scaling"]).ravel()[0])
        src_fps = float(np.asarray(d["fps"]).ravel()[0]) if "fps" in d else 60.0

    n_raw = len(poses)
    i0 = max(0, min(n_raw - 10, int(round(src_start_frac * (n_raw - 1)))))
    i1 = max(i0 + 10, min(n_raw, int(round(src_end_frac * n_raw))))
    poses = poses[i0:i1]
    trans_m = (trans[i0:i1] / max(1e-3, scaling))
    n_src = len(poses)

    # Repair glitches & denoise all 22 body joints at native 60 fps.
    # CRITICAL: allow_full_spin=True ONLY on j == 0 (pelvis). Elbows/arms use high glitch-only
    # threshold (38 deg/frame @ 60fps) with shortest-arc SLERP so fast Waacking whips stay authentic!
    quats_60 = np.empty((n_src, 22, 4), dtype=np.float64)
    for j in range(22):
        if j == 0:
            q_rep = repair_smpl_rotations(poses[:, j], step_thresh_deg=16.0, pad_frames=3, allow_full_spin=True)
        elif j in (16, 17, 18, 19, 20, 21):
            q_rep = repair_smpl_rotations(poses[:, j], step_thresh_deg=38.0, pad_frames=2, allow_full_spin=False)
        else:
            q_rep = repair_smpl_rotations(poses[:, j], step_thresh_deg=24.0, pad_frames=2, allow_full_spin=False)
        sigma = 2.6 if j in (0, 3, 6, 9, 1, 2, 4, 5) else 2.2
        quats_60[:, j] = smooth_quat_track(q_rep, sigma_frames=sigma, periodic=False)

    # Align frame 0 pelvis yaw to +Z (facing camera) and align trans_m into that yaw frame
    yaws_60 = _extract_pelvis_yaw_rad(quats_60[:, 0])
    init_yaw = float(yaws_60[0])
    q_align = quat_from_axis_angle([0.0, 1.0, 0.0], -init_yaw)
    r_align = quat_to_matrix(q_align)
    quats_60[:, 0] = enforce_quat_continuity(quat_mul(np.broadcast_to(q_align, (n_src, 4)), quats_60[:, 0]))

    trans_rel = trans_m - trans_m[0:1]
    trans_rel = (r_align @ trans_rel.T).T
    trans_rel = smooth_vec_track(trans_rel, sigma_frames=2.2, periodic=False)

    # Resample to target_dur @ fps
    n_dst = max(4, int(round(target_dur * fps)) + 1)
    src_t = np.linspace(0.0, target_dur, n_src)
    dst_t = np.linspace(0.0, target_dur, n_dst)

    quats_dst = np.empty((n_dst, 22, 4), dtype=np.float64)
    for j in range(22):
        quats_dst[:, j] = resample_quat_track(quats_60[:, j], src_t, dst_t)

    # Anime refinements: clavicle redistribution (100% world-arm exact) & gentle head eye-visibility clamp
    quats_dst[:, 13], quats_dst[:, 16] = _redistribute_clavicle_to_upper_arm(quats_dst[:, 13], quats_dst[:, 16])
    quats_dst[:, 14], quats_dst[:, 17] = _redistribute_clavicle_to_upper_arm(quats_dst[:, 14], quats_dst[:, 17])
    quats_dst[:, 15] = _clamp_head_downward_pitch(quats_dst[:, 15], max_down_pitch_deg=18.0)

    trans_dst = resample_vec_track(trans_rel, src_t, dst_t)
    # Remove any secular linear drift across the phrase XZ while preserving local steps & grooves
    drift_xz = np.linspace(0.0, 1.0, n_dst)[:, None] * (trans_dst[-1:, [0, 2]] - trans_dst[0:1, [0, 2]])
    trans_dst[:, [0, 2]] -= 0.70 * drift_xz

    # Per-phrase exact Miyuki FK floor normalization so every stitched phrase shares the exact
    # same REST_ANKLE_Y floor plane (eliminates multi-phrase vertical mismatch & levitation!)
    leg_scale = MIYUKI_LEG_M / SMPL_STANDARD_LEG_M
    hips_check = np.broadcast_to(MIYUKI_REST_HEADS_SMPL[0], (n_dst, 3)).copy()
    hips_check[:, 1] += trans_dst[:, 1] * leg_scale
    w_pos_chk, _ = evaluate_miyuki_fk_smpl(quats_dst, hips_check)
    phrase_min_ank = np.minimum(w_pos_chk[7][:, 1], w_pos_chk[8][:, 1])
    phrase_floor_ref = float(np.percentile(phrase_min_ank, 8))
    trans_dst[:, 1] += (REST_ANKLE_Y - phrase_floor_ref) / max(1e-4, leg_scale)

    return {
        "quats_smpl": quats_dst,  # (N, 22, 4) wxyz
        "trans_smpl": trans_dst,  # (N, 3) meters relative to start, floor-normalized on Y
        "src_fps": np.array([src_fps], dtype=np.float64),
    }


def _soft_contain_xz(xz: np.ndarray, max_radius: float) -> np.ndarray:
    """Smooth C-infinity radial soft containment using tanh so Miyuki never walks off-stage."""
    if max_radius <= 1e-4:
        return np.zeros_like(xz)
    r = np.linalg.norm(xz, axis=-1, keepdims=True)
    r_soft = max_radius * np.tanh(r / max_radius)
    scale = np.where(r > 1e-8, r_soft / np.where(r > 1e-8, r, 1.0), 1.0)
    return xz * scale


def stitch_aist_phrases(
    routine_name: str,
    curated_dir: Path = DEFAULT_CURATED_DIR,
    spec_override: Optional[Dict[str, Any]] = None,
) -> Dict[str, Any]:
    """Stitches all curated AIST++ phrases for a built-in routine into a single continuous
    30 fps multi-phrase SMPL trajectory with exact loop closure and optional half-show anchor.
    """
    cfg = spec_override or BUILT_IN_AIST_ROUTINES[routine_name]
    fps = float(cfg.get("fps", 30.0))
    duration = float(cfg["duration"])
    blend_sec = float(cfg.get("blend_sec", 0.55))
    root_xz_scale = float(cfg.get("root_xz_scale", 0.65))
    max_stage_radius = float(cfg.get("max_stage_radius_m", 0.38))
    anchor_times = [float(x) for x in cfg.get("anchor_times", [])]
    phrases_cfg = cfg["phrases"]

    prepared = []
    for pcfg in phrases_cfg:
        npz_path = curated_dir / f"{pcfg['seq_id']}.npz"
        if not npz_path.is_file():
            raise FileNotFoundError(f"Missing curated AIST++ clip: {npz_path}")
        prepared.append(
            prepare_single_aist_phrase(
                npz_path=npz_path,
                target_dur=float(pcfg["target_dur"]),
                fps=fps,
                src_start_frac=float(pcfg.get("src_start_frac", 0.0)),
                src_end_frac=float(pcfg.get("src_end_frac", 1.0)),
            )
        )

    total_frames = int(round(duration * fps)) + 1
    out_quats = np.zeros((total_frames, 22, 4), dtype=np.float64)
    out_trans = np.zeros((total_frames, 3), dtype=np.float64)

    # Concatenate phrases along exact frame grid with quintic crossfades at phrase boundaries
    cursor = 0
    phrase_bounds: List[Tuple[int, int]] = []
    for p_idx, pdata in enumerate(prepared):
        q_p = pdata["quats_smpl"]
        t_p = pdata["trans_smpl"].copy()
        n_p = len(q_p)
        end_idx = total_frames if p_idx == len(prepared) - 1 else min(total_frames, cursor + n_p - 1)
        seg_len = end_idx - cursor
        if seg_len <= 0:
            break

        # Match starting root XZ to previous phrase end (re-centered gently toward origin)
        if p_idx > 0:
            prev_xz = out_trans[cursor - 1, [0, 2]]
            t_p[:, [0, 2]] = t_p[:, [0, 2]] + prev_xz[None, :] * 0.65

        take = min(seg_len, n_p)
        out_quats[cursor : cursor + take] = q_p[:take]
        out_trans[cursor : cursor + take] = t_p[:take]
        if take < seg_len:
            out_quats[cursor + take : end_idx] = q_p[-1]
            out_trans[cursor + take : end_idx] = t_p[-1]
        phrase_bounds.append((cursor, end_idx))
        cursor = end_idx

    # Smooth cross-fade across every interior phrase seam (centered on boundary!)
    blend_frames = max(4, int(round(blend_sec * fps)))
    half_b = blend_frames // 2
    for b_idx in range(1, len(phrase_bounds)):
        seam = phrase_bounds[b_idx][0]
        lo = max(1, seam - half_b)
        hi = min(total_frames - 2, seam + half_b)
        if hi <= lo:
            continue
        # For each joint, quintic-blend between held/extrapolated outgoing and incoming across [lo..hi]
        u = quintic_smoothstep(np.linspace(0.0, 1.0, hi - lo + 1))
        for j in range(22):
            qa = out_quats[lo, j]
            qb = out_quats[hi, j]
            # Blend from actual trajectory into smooth bridge at seam so motion stays fluid
            bridge = np.stack([quat_slerp_pair(qa, qb, float(ui), shortest=True) for ui in u], axis=0)
            bell = np.sin(math.pi * np.linspace(0.0, 1.0, hi - lo + 1)) ** 1.2
            out_quats[lo : hi + 1, j] = quat_slerp_array(out_quats[lo : hi + 1, j], bridge, bell)
        t_bridge = (1.0 - u[:, None]) * out_trans[lo : lo + 1] + u[:, None] * out_trans[hi : hi + 1]
        bell = (np.sin(math.pi * np.linspace(0.0, 1.0, hi - lo + 1)) ** 1.2)[:, None]
        out_trans[lo : hi + 1] = out_trans[lo : hi + 1] * (1.0 - bell) + t_bridge * bell

    # Optional half-show front-facing anchor pass (e.g. t=16.0s on 32s Crystal Idol Step)
    for anc_t in anchor_times:
        anc_f = int(round(anc_t * fps))
        if 0 < anc_f < total_frames - 1:
            win = max(6, int(round(0.65 * fps)))
            lo = max(1, anc_f - win)
            hi = min(total_frames - 2, anc_f + win)
            q_target = out_quats[0, 0]
            for f in range(lo, hi + 1):
                dist01 = abs(f - anc_f) / float(max(1, win))
                w = float(quintic_smoothstep(1.0 - dist01))
                out_quats[f, 0] = quat_slerp_pair(out_quats[f, 0], q_target, w, shortest=True)

    # Scale & soft-contain root XZ around stage center (0, 0)
    leg_scale = MIYUKI_LEG_M / SMPL_STANDARD_LEG_M
    xz = out_trans[:, [0, 2]] * (leg_scale * root_xz_scale)
    xz -= np.mean(xz, axis=0, keepdims=True)
    xz = _soft_contain_xz(xz, max_stage_radius)
    out_trans[:, 0] = xz[:, 0]
    out_trans[:, 2] = xz[:, 1]
    out_trans[:, 1] *= leg_scale

    # Exact C1 loop seam closure: fixed-hemisphere geodesic bridge + smoothly damped residual
    # across the final ~1.15s window into frame 0. Fixing the bridge hemisphere (q_a -> q_b)
    # eliminates antipodal sign-flips when an elbow/arm passes near 180 deg from frame 0!
    seam_w = max(8, int(round(max(blend_sec, 1.15) * fps)))
    seam_start = max(1, total_frames - 1 - seam_w)
    u_seam = quintic_smoothstep(np.linspace(0.0, 1.0, total_frames - seam_start))
    id_q = np.array([1.0, 0.0, 0.0, 0.0], dtype=np.float64)
    for j in range(22):
        q_a = out_quats[seam_start, j].copy()
        q_b = out_quats[0, j].copy()
        if float(np.dot(q_a, q_b)) < 0.0:
            q_b = -q_b
        q_a_inv = quat_conj(q_a)
        for idx_k, f in enumerate(range(seam_start, total_frames)):
            u_val = float(u_seam[idx_k])
            q_bridge = quat_slerp_pair(q_a, q_b, u_val, shortest=False)
            q_res = quat_mul(q_a_inv, out_quats[f, j])
            q_res_damped = quat_slerp_pair(id_q, q_res, 1.0 - u_val, shortest=True)
            out_quats[f, j] = quat_normalize(quat_mul(q_bridge, q_res_damped))
        out_quats[-1, j] = out_quats[0, j]
        out_quats[:, j] = enforce_quat_continuity(out_quats[:, j])

    t_delta_end = out_trans[0] - out_trans[-1]
    out_trans[seam_start:] += u_seam[:, None] * t_delta_end[None, :]
    out_trans[-1] = out_trans[0]

    # Final light periodic pass on all joints to guarantee C1 smoothness across every seam & wrap
    for j in range(22):
        # Keep pelvis & fast Waacking elbows silky-smooth (<10 deg/frame turns, low dOmega) while preserving lively grooves
        sig = 1.25 if j in (0, 18, 19) else 1.05
        out_quats[:, j] = smooth_quat_track(out_quats[:, j], sigma_frames=sig, periodic=True)
        out_quats[-1, j] = out_quats[0, j]
    out_trans = smooth_vec_track(out_trans, sigma_frames=1.25, periodic=True)
    out_trans[-1] = out_trans[0]

    # Re-enforce exact anchor orientation if smoothing nudged anchor slightly
    for anc_t in anchor_times:
        anc_f = int(round(anc_t * fps))
        if 0 < anc_f < total_frames - 1:
            win = max(5, int(round(0.35 * fps)))
            lo = max(1, anc_f - win)
            hi = min(total_frames - 2, anc_f + win)
            q_target = out_quats[0, 0]
            for f in range(lo, hi + 1):
                w = float(quintic_smoothstep(1.0 - abs(f - anc_f) / float(max(1, win))))
                out_quats[f, 0] = quat_slerp_pair(out_quats[f, 0], q_target, w, shortest=True)
            out_quats[:, 0] = enforce_quat_continuity(out_quats[:, 0])

    # Guard cumulative world-space head downward pitch so bangs never obscure eyes
    out_quats = _guard_world_head_downward_pitch(out_quats, max_world_down_deg=24.0, is_loop=bool(cfg.get("loop", True)))

    # Run Miyuki exact-proportion FK + grounded hips Y + paired velocity-hysteresis foot-lock solver!
    fk_result = solve_grounded_hips_and_foot_lock(
        quats_smpl=out_quats,
        trans_smpl=out_trans,
        fps=fps,
        is_loop=bool(cfg.get("loop", True)),
    )

    diversity = compute_pose_diversity_metrics(out_quats, fps=fps)

    return {
        "routine_name": routine_name,
        "duration": duration,
        "bpm": float(cfg.get("bpm", 120.0)),
        "fps": fps,
        "loop": bool(cfg.get("loop", True)),
        "showcase_t": float(cfg.get("showcase_t", 1.8)),
        "finger_style": str(cfg.get("finger_style", "cozy_pop")),
        "source_sequences": [str(p["seq_id"]) for p in phrases_cfg],
        "phrase_labels": [str(p["label"]) for p in phrases_cfg],
        "quats_smpl": out_quats,                           # (N, 22, 4) wxyz in SMPL space
        "quats_blender": smpl_quat_to_blender_quat(out_quats),  # (N, 22, 4) wxyz in Blender world space
        "hips_offset_u": fk_result["hips_offset_u"],       # (N, 3) Unity character-space hips offset
        "l_ankle_u": fk_result["l_ankle_u"],               # (N, 3) Unity foot-locked ankle targets
        "r_ankle_u": fk_result["r_ankle_u"],               # (N, 3)
        "l_foot_fwd_u": fk_result["l_foot_fwd_u"],         # (N, 3)
        "r_foot_fwd_u": fk_result["r_foot_fwd_u"],         # (N, 3)
        "l_knee_pole_u": fk_result["l_knee_pole_u"],       # (N, 3)
        "r_knee_pole_u": fk_result["r_knee_pole_u"],       # (N, 3)
        "l_toe_pitch_deg": fk_result["l_toe_pitch_deg"],   # (N,)
        "r_toe_pitch_deg": fk_result["r_toe_pitch_deg"],   # (N,)
        "l_stance_mask": fk_result["l_stance_mask"],       # (N,) bool
        "r_stance_mask": fk_result["r_stance_mask"],       # (N,) bool
        "l_wrist_fk_u": fk_result["l_wrist_fk_u"],         # (N, 3)
        "r_wrist_fk_u": fk_result["r_wrist_fk_u"],         # (N, 3)
        "l_hand_elev": fk_result["l_hand_elev"],           # (N,) C1-smoothed wrist elevation [0, 1]
        "r_hand_elev": fk_result["r_hand_elev"],           # (N,) C1-smoothed wrist elevation [0, 1]
        "l_wrist_clear_delta_u": fk_result["l_wrist_clear_delta_u"],  # (N, 3) C1-smoothed skirt clearance push
        "r_wrist_clear_delta_u": fk_result["r_wrist_clear_delta_u"],  # (N, 3) C1-smoothed skirt clearance push
        "diversity": diversity,
    }


# ---------------------------------------------------------------------------
# 3. Exact Miyuki FK Grounding & Velocity-Hysteresis Foot-Lock Solver
# ---------------------------------------------------------------------------

def evaluate_miyuki_fk_smpl(
    quats_smpl: np.ndarray,
    hips_world_smpl: np.ndarray,
) -> Tuple[Dict[int, np.ndarray], Dict[int, np.ndarray]]:
    """Vectorized exact Miyuki forward kinematics across all N frames in SMPL space."""
    n = len(quats_smpl)
    w_rot: Dict[int, np.ndarray] = {}
    w_pos: Dict[int, np.ndarray] = {}
    for j in SMPL_FK_ORDER:
        rj = quat_to_matrix(quats_smpl[:, j])  # (N, 3, 3)
        p = SMPL_PARENTS[j]
        if p < 0:
            w_rot[j] = rj
            w_pos[j] = hips_world_smpl.copy()
        else:
            w_rot[j] = w_rot[p] @ rj
            bone_vec = MIYUKI_REST_HEADS_SMPL[j] - MIYUKI_REST_HEADS_SMPL[p]
            w_pos[j] = w_pos[p] + np.einsum("nij,j->ni", w_rot[p], bone_vec)
    return w_pos, w_rot


def _distance_to_stance_frames(stance: np.ndarray, is_loop: bool = True) -> np.ndarray:
    """Computes integer distance (in frames) from each frame to the nearest stance frame."""
    n = len(stance)
    if n == 0 or not np.any(stance):
        return np.full(n, 999.0, dtype=np.float64)
    dist = np.where(stance, 0.0, 999.0)
    for k in range(1, n):
        dist[k] = min(dist[k], dist[k - 1] + 1.0)
    for k in range(n - 2, -1, -1):
        dist[k] = min(dist[k], dist[k + 1] + 1.0)
    if is_loop and n > 2:
        dist[0] = min(dist[0], dist[-2] + 1.0)
        dist[-1] = dist[0]
        for k in range(1, n):
            dist[k] = min(dist[k], dist[k - 1] + 1.0)
        for k in range(n - 2, -1, -1):
            dist[k] = min(dist[k], dist[k + 1] + 1.0)
        dist[-1] = dist[0]
    return dist


def _lock_stance_foot_xz(
    ankle_smpl: np.ndarray,
    other_ankle_y: np.ndarray,
    fps: float,
    is_loop: bool = True,
) -> Tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Velocity-hysteresis stance contact detector & C1-smooth XZ pinning on one foot.

    Paired with `other_ankle_y` so swing-foot vertical clearance ONLY lifts when the opposite
    foot is supporting near REST_ANKLE_Y (never lifting BOTH feet simultaneously into mid-air!),
    and blends smoothing weights continuously across stance boundaries (zero C0 touchdown snaps!).
    Returns (locked_ankle_smpl (N,3), stance_mask (N,), toe_pitch_deg (N,)).
    """
    n = len(ankle_smpl)
    out = ankle_smpl.copy()
    out[:, 1] = np.maximum(REST_ANKLE_Y, out[:, 1])

    vel_xz = np.zeros(n, dtype=np.float64)
    if n > 1:
        step = np.linalg.norm(np.diff(out[:, [0, 2]], axis=0), axis=-1) * fps
        vel_xz[1:] = step
        vel_xz[0] = step[-1] if is_loop else step[0]

    # Hysteresis thresholds: enter stance when near floor & slow; release on clear lift or fast swing
    enter_y = REST_ANKLE_Y + 0.024
    exit_y = REST_ANKLE_Y + 0.044
    enter_v = 0.34
    exit_v = 0.56

    stance = np.zeros(n, dtype=bool)
    planted = False
    for k in range(n):
        y = out[k, 1]
        v = vel_xz[k]
        if not planted:
            if y <= enter_y and v <= enter_v:
                planted = True
        else:
            if y > exit_y or v > exit_v:
                planted = False
        stance[k] = planted

    # Remove tiny 1-2 frame stance flickers
    for k in range(1, n - 1):
        if stance[k - 1] == stance[k + 1] and stance[k] != stance[k - 1]:
            stance[k] = stance[k - 1]

    # Lock each contiguous stance run strictly to its median XZ & exact REST_ANKLE_Y
    # (0.000mm skating during stance!) and smoothly blend displacement delta across
    # adjacent swing frames before touchdown & after liftoff so transitions stay C1.
    locked_xz = out[:, [0, 2]].copy()
    locked_y = out[:, 1].copy()
    swing_ramp = max(4, int(round(0.16 * fps)))

    runs: List[Tuple[int, int]] = []
    k = 0
    while k < n:
        if stance[k]:
            s0 = k
            while k < n and stance[k]:
                k += 1
            s1 = k
            if s1 - s0 >= 3:
                runs.append((s0, s1))
            else:
                stance[s0:s1] = False
        else:
            k += 1

    # Merge wrap-around stance run on periodic loops so frame 0 == frame N-1 cleanly
    wrap_anchor: Optional[np.ndarray] = None
    if is_loop and len(runs) >= 2 and runs[0][0] == 0 and runs[-1][1] == n:
        pts = np.concatenate([out[runs[-1][0] : runs[-1][1], [0, 2]], out[runs[0][0] : runs[0][1], [0, 2]]], axis=0)
        wrap_anchor = np.median(pts, axis=0)

    for r_idx, (s0, s1) in enumerate(runs):
        if wrap_anchor is not None and (r_idx == 0 or r_idx == len(runs) - 1):
            anchor_xz = wrap_anchor
        else:
            anchor_xz = np.median(out[s0:s1, [0, 2]], axis=0)

        delta_in = anchor_xz - out[s0, [0, 2]]
        delta_out = anchor_xz - out[s1 - 1, [0, 2]]
        dy_in = REST_ANKLE_Y - out[s0, 1]
        dy_out = REST_ANKLE_Y - out[s1 - 1, 1]

        locked_xz[s0:s1] = anchor_xz[None, :]
        locked_y[s0:s1] = REST_ANKLE_Y

        # Smoothly pull incoming swing frames toward exact touchdown anchor
        prev_run_end = runs[r_idx - 1][1] if r_idx > 0 else 0
        avail_in = max(0, s0 - prev_run_end)
        ramp_in = min(swing_ramp, avail_in // 2 if r_idx > 0 else avail_in)
        for d in range(1, ramp_in + 1):
            idx = s0 - d
            if stance[idx]:
                break
            w = float(quintic_smoothstep(1.0 - d / float(ramp_in + 1)))
            locked_xz[idx] += delta_in * w
            locked_y[idx] += dy_in * w

        # Smoothly release outgoing swing frames from exact liftoff anchor
        next_run_start = runs[r_idx + 1][0] if r_idx + 1 < len(runs) else n
        avail_out = max(0, next_run_start - s1)
        ramp_out = min(swing_ramp, avail_out // 2 if r_idx + 1 < len(runs) else avail_out)
        for d in range(ramp_out):
            idx = s1 + d
            if stance[idx]:
                break
            w = float(quintic_smoothstep(1.0 - (d + 1) / float(ramp_out + 1)))
            locked_xz[idx] += delta_out * w
            locked_y[idx] += dy_out * w

    out[:, 0] = locked_xz[:, 0]
    out[:, 2] = locked_xz[:, 1]
    out[:, 1] = np.maximum(REST_ANKLE_Y, locked_y)

    # Smooth physical swing-foot clearance: lift any horizontally-moving non-stance boot
    # cleanly off REST_ANKLE_Y starting on the very first liftoff frame (dist_st >= 1) so
    # boots never scrape/skate across the hardwood floor, while stance pins stay exact.
    if n > 2:
        vel_locked = np.zeros(n, dtype=np.float64)
        step_xz = np.linalg.norm(np.diff(out[:, [0, 2]], axis=0), axis=-1) * fps
        vel_locked[1:] = np.maximum(vel_locked[1:], step_xz)
        vel_locked[:-1] = np.maximum(vel_locked[:-1], step_xz)
        if is_loop:
            wrap_v = max(step_xz[0], step_xz[-1])
            vel_locked[0] = max(vel_locked[0], wrap_v)
            vel_locked[-1] = vel_locked[0]

        dist_st = _distance_to_stance_frames(stance, is_loop=is_loop)
        swing_env = np.clip(dist_st / 2.0, 0.0, 1.0)
        # Gate full height by opposite foot support, while ALWAYS keeping fast-sliding non-stance
        # feet >= 6mm above floor so boots physically pick up instead of skating along y=REST_ANKLE_Y!
        other_grounded = quintic_smoothstep(1.0 - np.clip((other_ankle_y - (REST_ANKLE_Y + 0.018)) / 0.028, 0.0, 1.0))
        speed_w = quintic_smoothstep(np.clip((vel_locked - 0.04) / 0.24, 0.0, 1.0))
        min_clear = np.where(~stance, 0.008 * speed_w, 0.0)
        swing_clearance = np.maximum(min_clear, 0.036 * speed_w * swing_env * other_grounded)
        smooth_clear = smooth_vec_track(swing_clearance, sigma_frames=0.85, periodic=is_loop)
        swing_clearance = np.where(stance, 0.0, np.maximum(min_clear, smooth_clear))
        out[:, 1] = np.maximum(out[:, 1], REST_ANKLE_Y + swing_clearance)

        # C1-blended smoothing on non-stance trajectory: weight fades smoothly 0 -> 1 over 3 frames
        # outside stance so stance pins stay 0.000mm exact with ZERO C0 step at touchdown/liftoff!
        smooth_out = smooth_vec_track(out, sigma_frames=0.95, periodic=is_loop)
        smooth_w = quintic_smoothstep(np.clip(dist_st / 3.0, 0.0, 1.0))
        out[:, 0] = (1.0 - smooth_w) * out[:, 0] + smooth_w * smooth_out[:, 0]
        out[:, 2] = (1.0 - smooth_w) * out[:, 2] + smooth_w * smooth_out[:, 2]
        out[:, 1] = np.maximum(REST_ANKLE_Y + min_clear, (1.0 - smooth_w) * out[:, 1] + smooth_w * smooth_out[:, 1])

    if is_loop and n > 2:
        out[-1] = out[0]
        stance[-1] = stance[0]

    # Dancer toe-pointing pitch: 0 deg when planted flat on floor, graceful 10..24 deg plantarflexion when lifted
    lift_m = np.maximum(0.0, out[:, 1] - REST_ANKLE_Y)
    toe_pitch = np.clip(lift_m * 165.0, 0.0, 24.0)
    toe_pitch = smooth_vec_track(toe_pitch, sigma_frames=1.45, periodic=is_loop)
    toe_pitch = np.where(stance, np.minimum(toe_pitch, 0.8), toe_pitch)
    if is_loop and n > 2:
        toe_pitch[-1] = toe_pitch[0]
    return out, stance, toe_pitch


def _rolling_local_floor_ref(arr: np.ndarray, win_frames: int = 45, is_loop: bool = True) -> np.ndarray:
    """Computes a smooth local sliding-window 12th-percentile floor reference so brief (<0.45s)
    jumps register cleanly without ever mistaking a phrase height change for multi-second levitation.
    """
    n = len(arr)
    half = max(3, win_frames // 2)
    ref = np.empty(n, dtype=np.float64)
    if is_loop and n > 3:
        m = n - 1
        core = arr[:-1]
        for k in range(m):
            idxs = (np.arange(k - half, k + half + 1) % m)
            ref[k] = float(np.percentile(core[idxs], 12))
        ref[-1] = ref[0]
        return smooth_vec_track(ref, sigma_frames=4.0, periodic=True)
    for k in range(n):
        lo = max(0, k - half)
        hi = min(n, k + half + 1)
        ref[k] = float(np.percentile(arr[lo:hi], 12))
    return smooth_vec_track(ref, sigma_frames=4.0, periodic=False)


def solve_grounded_hips_and_foot_lock(
    quats_smpl: np.ndarray,
    trans_smpl: np.ndarray,
    fps: float = 30.0,
    is_loop: bool = True,
) -> Dict[str, np.ndarray]:
    """Computes exact floor-grounded Miyuki hips offset, paired velocity-hysteresis foot-locked
    ankle targets, pelvis-aligned spin-safe knee poles, and level/pointed foot orientations.
    """
    n = len(quats_smpl)
    hips_base = np.broadcast_to(MIYUKI_REST_HEADS_SMPL[0], (n, 3)).copy()
    hips_init = hips_base + trans_smpl

    # Exact Miyuki leg segment lengths for reachability verification (prevents Soft-IK compression pull-up)
    l_leg_l1 = float(np.linalg.norm(MIYUKI_REST_HEADS_SMPL[4] - MIYUKI_REST_HEADS_SMPL[1]))
    l_leg_l2 = float(np.linalg.norm(MIYUKI_REST_HEADS_SMPL[7] - MIYUKI_REST_HEADS_SMPL[4]))
    safe_leg_reach = 0.955 * (l_leg_l1 + l_leg_l2)

    # Pass 1: Evaluate raw FK ankles on Miyuki's exact leg lengths
    w_pos, w_rot = evaluate_miyuki_fk_smpl(quats_smpl, hips_init)
    l_ank = w_pos[7]
    r_ank = w_pos[8]
    min_ank_y = np.minimum(l_ank[:, 1], r_ank[:, 1])

    # Ground supporting foot cleanly onto REST_ANKLE_Y using a LOCAL rolling floor baseline
    # so genuine brief airborne hops (<0.45s) retain natural arc while multi-second levitation is impossible!
    local_floor_ref = _rolling_local_floor_ref(min_ank_y, win_frames=max(15, int(round(1.5 * fps))), is_loop=is_loop)
    raw_shift_y = REST_ANKLE_Y - min_ank_y
    hop_excess = np.maximum(0.0, (min_ank_y - local_floor_ref) - 0.055)
    target_hips_y = hips_init[:, 1] + raw_shift_y + np.minimum(hop_excess * 0.50, 0.085)
    target_hips_y = smooth_vec_track(target_hips_y, sigma_frames=1.25, periodic=is_loop)
    hips_grounded = hips_init.copy()
    hips_grounded[:, 1] = target_hips_y

    # Pass 2: Re-evaluate exact FK with grounded hips, then clamp any remaining sub-floor ankle dip
    w_pos, w_rot = evaluate_miyuki_fk_smpl(quats_smpl, hips_grounded)
    min_ank2 = np.minimum(w_pos[7][:, 1], w_pos[8][:, 1])
    safety_lift = np.maximum(0.0, REST_ANKLE_Y - min_ank2)
    hips_grounded[:, 1] += smooth_vec_track(safety_lift, sigma_frames=0.8, periodic=is_loop)
    if is_loop and n > 2:
        hips_grounded[-1] = hips_grounded[0]

    w_pos, w_rot = evaluate_miyuki_fk_smpl(quats_smpl, hips_grounded)
    l_ank_locked, l_stance, l_toe = _lock_stance_foot_xz(w_pos[7], w_pos[8][:, 1], fps=fps, is_loop=is_loop)
    r_ank_locked, r_stance, r_toe = _lock_stance_foot_xz(w_pos[8], w_pos[7][:, 1], fps=fps, is_loop=is_loop)

    # Paired anti-levitation guarantee: whenever neither foot is airborne (raw min_ank2 within 2.8cm of floor)
    # and BOTH locked ankles float above REST_ANKLE_Y + 1.4cm, pull the slower/lower supporting ankle
    # gently down toward REST_ANKLE_Y + 0.8cm (keeping fast-moving boots off hardwood while preventing levitation!).
    non_hop = (min_ank2 <= REST_ANKLE_Y + 0.028)
    both_floating = non_hop & (~l_stance) & (~r_stance) & (np.minimum(l_ank_locked[:, 1], r_ank_locked[:, 1]) > REST_ANKLE_Y + 0.014)
    if np.any(both_floating):
        l_vel = np.zeros(n, dtype=np.float64)
        r_vel = np.zeros(n, dtype=np.float64)
        if n > 1:
            l_vel[1:] = np.linalg.norm(np.diff(l_ank_locked[:, [0, 2]], axis=0), axis=-1) * fps
            r_vel[1:] = np.linalg.norm(np.diff(r_ank_locked[:, [0, 2]], axis=0), axis=-1) * fps
        l_support = both_floating & (l_vel <= r_vel)
        r_support = both_floating & (r_vel < l_vel)
        # Keep fast-moving support foot >= +0.006m (zero floor skating) and slow foot right at REST_ANKLE_Y
        l_floor_tgt = np.where(l_vel > 0.08, REST_ANKLE_Y + 0.006, REST_ANKLE_Y)
        r_floor_tgt = np.where(r_vel > 0.08, REST_ANKLE_Y + 0.006, REST_ANKLE_Y)
        l_pull = np.where(l_support, np.maximum(0.0, l_ank_locked[:, 1] - l_floor_tgt), 0.0)
        r_pull = np.where(r_support, np.maximum(0.0, r_ank_locked[:, 1] - r_floor_tgt), 0.0)
        l_pull = smooth_vec_track(l_pull, sigma_frames=1.1, periodic=is_loop)
        r_pull = smooth_vec_track(r_pull, sigma_frames=1.1, periodic=is_loop)
        l_ank_locked[:, 1] = np.maximum(l_floor_tgt, l_ank_locked[:, 1] - np.where(l_stance, 0.0, l_pull))
        r_ank_locked[:, 1] = np.maximum(r_floor_tgt, r_ank_locked[:, 1] - np.where(r_stance, 0.0, r_pull))
        if is_loop and n > 2:
            l_ank_locked[-1] = l_ank_locked[0]
            r_ank_locked[-1] = r_ank_locked[0]

    # Pass 3: Reachability refinement — if foot-lock pinning stretched a grounded leg past safe_leg_reach,
    # lower hips Y smoothly so Blender's Soft-IK never pulls the planted boot off REST_ANKLE_Y!
    dy_drop = np.zeros(n, dtype=np.float64)
    for hip_j, ank_arr, st_mask in ((1, l_ank_locked, l_stance), (2, r_ank_locked, r_stance)):
        d_vec = ank_arr - w_pos[hip_j]
        horiz2 = d_vec[:, 0] ** 2 + d_vec[:, 2] ** 2
        cur_vert = np.maximum(0.05, w_pos[hip_j][:, 1] - ank_arr[:, 1])
        max_vert = np.sqrt(np.maximum(0.04, safe_leg_reach ** 2 - horiz2))
        excess = np.where(st_mask | (ank_arr[:, 1] <= REST_ANKLE_Y + 0.015), np.maximum(0.0, cur_vert - max_vert), 0.0)
        dy_drop = np.maximum(dy_drop, excess)
    if float(np.max(dy_drop)) > 1e-4:
        dy_drop = np.minimum(0.11, smooth_vec_track(dy_drop, sigma_frames=1.35, periodic=is_loop))
        hips_grounded[:, 1] -= dy_drop
        if is_loop and n > 2:
            hips_grounded[-1] = hips_grounded[0]
        w_pos, w_rot = evaluate_miyuki_fk_smpl(quats_smpl, hips_grounded)

    # Compute spin-safe, singularity-FREE knee poles & flat foot-forward directions directly from FK!
    pelvis_fwd = w_rot[0][:, :, 2]  # (N, 3) in SMPL
    l_foot_fwd = np.empty((n, 3), dtype=np.float64)
    r_foot_fwd = np.empty((n, 3), dtype=np.float64)
    l_knee_pole = np.empty((n, 3), dtype=np.float64)
    r_knee_pole = np.empty((n, 3), dtype=np.float64)

    for hip_j, knee_j, ank_arr, fwd_out, pole_out, sign_x in (
        (1, 4, l_ank_locked, l_foot_fwd, l_knee_pole, +1.0),
        (2, 5, r_ank_locked, r_foot_fwd, r_knee_pole, -1.0),
    ):
        shin_fwd = w_rot[knee_j][:, :, 2]
        thigh_fwd = w_rot[hip_j][:, :, 2]
        horiz = 0.55 * shin_fwd + 0.45 * pelvis_fwd
        horiz[:, 1] = 0.0
        hnorm = np.linalg.norm(horiz, axis=-1, keepdims=True)
        fallback = pelvis_fwd.copy()
        fallback[:, 1] = 0.0
        fb_norm = np.linalg.norm(fallback, axis=-1, keepdims=True)
        fallback = np.where(fb_norm > 1e-5, fallback / np.maximum(fb_norm, 1e-5), np.array([0.0, 0.0, 1.0]))
        horiz = np.where(hnorm > 1e-4, horiz / np.maximum(hnorm, 1e-4), fallback)
        # Subtle natural 6-deg turnout so boots look graceful like a trained dancer
        turnout = math.radians(6.0 * sign_x)
        ct, st = math.cos(turnout), math.sin(turnout)
        fwd_raw = np.empty((n, 3), dtype=np.float64)
        fwd_raw[:, 0] = horiz[:, 0] * ct + horiz[:, 2] * st
        fwd_raw[:, 1] = 0.0
        fwd_raw[:, 2] = -horiz[:, 0] * st + horiz[:, 2] * ct
        fwd_raw = smooth_vec_track(fwd_raw, sigma_frames=1.35, periodic=is_loop)
        fwd_raw[:, 1] = 0.0
        fwd_raw /= np.maximum(np.linalg.norm(fwd_raw, axis=-1, keepdims=True), 1e-6)
        if is_loop and n > 2:
            fwd_raw[-1] = fwd_raw[0]
        fwd_out[:] = fwd_raw

        # Singularity-FREE knee pole: project BOTH actual FK knee offset AND SMPL anatomical
        # shin/thigh forward strictly perpendicular to the hip-to-ankle line u_leg!
        # (Because Miyuki's shin is longer than thigh, raw knee - midpoint is NOT orthogonal to u_leg.)
        leg_vec = ank_arr - w_pos[hip_j]
        leg_len = np.maximum(1e-5, np.linalg.norm(leg_vec, axis=-1, keepdims=True))
        u_leg = leg_vec / leg_len

        hk = w_pos[knee_j] - w_pos[hip_j]
        knee_perp = hk - u_leg * np.sum(hk * u_leg, axis=-1, keepdims=True)
        kp_len = np.linalg.norm(knee_perp, axis=-1, keepdims=True)

        # Anatomical anterior direction (always ~90 deg to shin/thigh even on straight legs or high kicks!)
        anat_fwd = 0.55 * shin_fwd + 0.30 * thigh_fwd + 0.15 * pelvis_fwd
        anat_perp = anat_fwd - u_leg * np.sum(anat_fwd * u_leg, axis=-1, keepdims=True)
        ap_len = np.linalg.norm(anat_perp, axis=-1, keepdims=True)
        fb_perp = fwd_out - u_leg * np.sum(fwd_out * u_leg, axis=-1, keepdims=True)
        fb_perp /= np.maximum(np.linalg.norm(fb_perp, axis=-1, keepdims=True), 1e-5)
        anat_unit = np.where(ap_len > 1e-3, anat_perp / np.maximum(ap_len, 1e-3), fb_perp)

        # Smoothly prefer actual knee bend plane only when knee clearly bends (>= 4.5cm off leg chord),
        # and ensure it never points backward relative to anat_unit (prevents reverse-knee pops!).
        knee_unit = np.where(kp_len > 1e-4, knee_perp / np.maximum(kp_len, 1e-4), anat_unit)
        aligned = np.sum(knee_unit * anat_unit, axis=-1, keepdims=True) > 0.15
        bend_w = np.where(aligned, quintic_smoothstep(np.clip((kp_len - 0.035) / 0.085, 0.0, 1.0)), 0.0)
        pole_dir = bend_w * knee_unit + (1.0 - bend_w) * anat_unit
        pole_dir = smooth_vec_track(pole_dir, sigma_frames=1.5, periodic=is_loop)
        # Re-orthogonalize against u_leg so pole_proj in solve_leg_ik_world NEVER degenerates!
        pole_dir = pole_dir - u_leg * np.sum(pole_dir * u_leg, axis=-1, keepdims=True)
        p_norm = np.linalg.norm(pole_dir, axis=-1, keepdims=True)
        pole_dir = np.where(p_norm > 1e-4, pole_dir / np.maximum(p_norm, 1e-4), anat_unit)
        if is_loop and n > 2:
            pole_dir[-1] = pole_dir[0]

        mid_leg = 0.5 * (w_pos[hip_j] + ank_arr)
        pole_out[:] = mid_leg + pole_dir * 0.48

    # Pre-compute C1-smoothed anime pleated-skirt / torso wrist clearance vectors in Unity space
    hips_u_all = smpl_vec_to_unity_vec(w_pos[0])
    chest_u_all = smpl_vec_to_unity_vec(w_pos[9])
    l_wrist_u = smpl_vec_to_unity_vec(w_pos[20])
    r_wrist_u = smpl_vec_to_unity_vec(w_pos[21])
    l_clear_delta = np.zeros((n, 3), dtype=np.float64)
    r_clear_delta = np.zeros((n, 3), dtype=np.float64)
    for k in range(n):
        pl, wl = compute_skirt_torso_clearance_u(l_wrist_u[k], hips_u_all[k], chest_u_all[k])
        pr, wr = compute_skirt_torso_clearance_u(r_wrist_u[k], hips_u_all[k], chest_u_all[k])
        if wl > 1e-4:
            l_clear_delta[k] = (pl - l_wrist_u[k]) * wl
        if wr > 1e-4:
            r_clear_delta[k] = (pr - r_wrist_u[k]) * wr
    l_clear_delta = smooth_vec_track(l_clear_delta, sigma_frames=1.8, periodic=is_loop)
    r_clear_delta = smooth_vec_track(r_clear_delta, sigma_frames=1.8, periodic=is_loop)
    if is_loop and n > 2:
        l_clear_delta[-1] = l_clear_delta[0]
        r_clear_delta[-1] = r_clear_delta[0]

    # Pre-compute C1-smoothed wrist elevation signals [0, 1] for silky 30-finger choreography (zero dead-stops!)
    l_hand_elev_raw = quintic_smoothstep(np.clip((l_wrist_u[:, 1] - 0.94) / 0.52, 0.0, 1.0))
    r_hand_elev_raw = quintic_smoothstep(np.clip((r_wrist_u[:, 1] - 0.94) / 0.52, 0.0, 1.0))
    l_hand_elev = np.clip(smooth_vec_track(l_hand_elev_raw, sigma_frames=2.6, periodic=is_loop), 0.0, 1.0)
    r_hand_elev = np.clip(smooth_vec_track(r_hand_elev_raw, sigma_frames=2.6, periodic=is_loop), 0.0, 1.0)
    if is_loop and n > 2:
        l_hand_elev[-1] = l_hand_elev[0]
        r_hand_elev[-1] = r_hand_elev[0]

    hips_offset_smpl = hips_grounded - hips_base
    return {
        "hips_offset_u": smpl_vec_to_unity_vec(hips_offset_smpl),
        "l_ankle_u": smpl_vec_to_unity_vec(l_ank_locked),
        "r_ankle_u": smpl_vec_to_unity_vec(r_ank_locked),
        "l_foot_fwd_u": smpl_vec_to_unity_vec(l_foot_fwd),
        "r_foot_fwd_u": smpl_vec_to_unity_vec(r_foot_fwd),
        "l_knee_pole_u": smpl_vec_to_unity_vec(l_knee_pole),
        "r_knee_pole_u": smpl_vec_to_unity_vec(r_knee_pole),
        "l_toe_pitch_deg": l_toe,
        "r_toe_pitch_deg": r_toe,
        "l_stance_mask": l_stance,
        "r_stance_mask": r_stance,
        "l_wrist_fk_u": l_wrist_u,
        "r_wrist_fk_u": r_wrist_u,
        "l_hand_elev": l_hand_elev,
        "r_hand_elev": r_hand_elev,
        "l_wrist_clear_delta_u": l_clear_delta,
        "r_wrist_clear_delta_u": r_clear_delta,
    }


def compute_skirt_torso_clearance_u(
    wrist_u: np.ndarray,
    hips_u: np.ndarray,
    chest_u: np.ndarray,
) -> Tuple[np.ndarray, float]:
    """Checks if a retargeted wrist penetrates Miyuki's anime pleated skirt or jacket torso
    cylinder and returns a smoothly pushed-out target position + blend weight in [0, 1].
    """
    wy = float(wrist_u[1])
    hy = float(hips_u[1])
    cy = float(chest_u[1])

    if wy < hy - 0.36 or wy > cy + 0.14:
        return wrist_u.copy(), 0.0

    # Interpolate body centerline between hips and chest
    t_body = max(0.0, min(1.0, (wy - hy) / max(0.08, cy - hy)))
    center_xz = (1.0 - t_body) * hips_u[[0, 2]] + t_body * chest_u[[0, 2]]

    # Skirt hem flares outward below hips (radius ~0.215m), torso waist/chest ~0.165m
    if wy < hy:
        skirt_u = max(0.0, min(1.0, (hy - wy) / 0.30))
        min_radius = 0.175 + 0.045 * skirt_u
    else:
        min_radius = 0.160

    rel_xz = wrist_u[[0, 2]] - center_xz
    dist = float(np.linalg.norm(rel_xz))
    if dist >= min_radius:
        return wrist_u.copy(), 0.0

    if dist < 1e-4:
        dir_xz = np.array([1.0 if wrist_u[0] >= center_xz[0] else -1.0, 0.25], dtype=np.float64)
        dir_xz /= np.linalg.norm(dir_xz)
    else:
        dir_xz = rel_xz / dist

    pushed = wrist_u.copy()
    pushed_xz = center_xz + dir_xz * (min_radius + 0.008)
    pushed[0] = pushed_xz[0]
    pushed[2] = pushed_xz[1]
    penetration = min_radius - dist
    blend = float(quintic_smoothstep(min(1.0, penetration / 0.035)))
    return pushed, blend


# ---------------------------------------------------------------------------
# 4. Pose Diversity & Motion Quality Metrics
# ---------------------------------------------------------------------------

def compute_pose_diversity_metrics(quats_smpl: np.ndarray, fps: float = 30.0) -> Dict[str, float]:
    """Measures genuine multi-phrase pose diversity (proving a 24-32s routine does NOT
    repeat an 8-second loop!). Compares frame k against frame k + 8.0s across body joints.
    """
    n = len(quats_smpl)
    shift_8s = int(round(8.0 * fps))
    body_joints = [0, 1, 2, 3, 4, 5, 6, 9, 12, 15, 16, 17, 18, 19]
    if n <= shift_8s + 5:
        return {"mean_8s_repeat_diff_deg": 0.0, "max_8s_repeat_diff_deg": 0.0, "phrase_variance_deg": 0.0}

    diffs = []
    for j in body_joints:
        d = quat_angle_deg(quats_smpl[:-shift_8s, j], quats_smpl[shift_8s:, j])
        diffs.append(d)
    stacked = np.stack(diffs, axis=-1)  # (N-shift, J)
    per_frame_mean = np.mean(stacked, axis=-1)

    # Also compute overall upper-body pose spread relative to frame 0
    arm_spread = []
    for j in (16, 17, 18, 19):
        arm_spread.append(quat_angle_deg(quats_smpl[:, j], np.broadcast_to(quats_smpl[0, j], (n, 4))))
    return {
        "mean_8s_repeat_diff_deg": round(float(np.mean(per_frame_mean)), 2),
        "max_8s_repeat_diff_deg": round(float(np.max(per_frame_mean)), 2),
        "mean_arm_excursion_deg": round(float(np.mean(arm_spread)), 2),
    }


def load_curated_manifest(curated_dir: Path = DEFAULT_CURATED_DIR) -> Dict[str, Any]:
    manifest_path = curated_dir / "manifest.json"
    if not manifest_path.is_file():
        raise FileNotFoundError(f"Missing curated AIST++ manifest: {manifest_path}")
    return json.loads(manifest_path.read_text(encoding="utf-8"))

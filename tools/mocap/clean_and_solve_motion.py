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
from pathlib import Path
from typing import Dict, Optional, Sequence, Tuple

import numpy as np
from scipy.signal import butter, filtfilt, savgol_filter


# Exact shiba_miyuki.vrm standing reference metrics (Unity character space: -X left, +X right, +Y up, +Z forward)
REST_HIPS_Y = 0.9440
REST_ANKLE_Y = 0.1363
REST_HIP_Z = 0.0058
HIP_SOCKET_DY = 0.0399
TORSO_LEN = 0.3634
UPPER_LEG_LEN = 0.3528
LOWER_LEG_LEN = 0.4153
UPPER_ARM_LEN = 0.2193
LOWER_ARM_LEN = 0.2143
SHOULDER_HALF_W = 0.1087
HIP_HALF_W = 0.0771

# COCO-WholeBody 133 indices
COCO_NOSE = 0
COCO_L_EYE = 1
COCO_R_EYE = 2
COCO_L_EAR = 3
COCO_R_EAR = 4
COCO_L_SHOULDER = 5
COCO_R_SHOULDER = 6
COCO_L_ELBOW = 7
COCO_R_ELBOW = 8
COCO_L_WRIST = 9
COCO_R_WRIST = 10
COCO_L_HIP = 11
COCO_R_HIP = 12
COCO_L_KNEE = 13
COCO_R_KNEE = 14
COCO_L_ANKLE = 15
COCO_R_ANKLE = 16
COCO_L_BIG_TOE = 17
COCO_L_HEEL = 19
COCO_R_BIG_TOE = 20
COCO_R_HEEL = 22
COCO_FACE_START = 23
COCO_L_HAND_START = 91
COCO_R_HAND_START = 112

# Graceful relaxed anime fallback curls (thumb, index, middle, ring, little)
RELAXED_CURLS = np.array([0.16, 0.20, 0.28, 0.36, 0.44], dtype=np.float64)
RELAXED_SPLAYS = np.array([-0.030, 0.000, 0.022, 0.044], dtype=np.float64)
RELAXED_THUMB_OPP = 0.20

SMOOTH_PRESETS: Dict[str, Dict[str, object]] = {
    "dance": {"hampel_thresh": 0.65, "butter_cutoff": 9.0, "savgol_window": 0, "conf_blend": True},
    "subtle": {"hampel_thresh": 0.75, "butter_cutoff": 5.0, "savgol_window": 7, "conf_blend": True},
    "raw": {"hampel_thresh": 0.0, "butter_cutoff": 0.0, "savgol_window": 0, "conf_blend": False},
}


# ---------------------------------------------------------------------------
# Vector & Quaternion Helpers
# ---------------------------------------------------------------------------

def _normalize(v: np.ndarray, eps: float = 1e-8) -> np.ndarray:
    n = np.linalg.norm(v, axis=-1, keepdims=True)
    return np.where(n > eps, v / np.maximum(n, eps), 0.0)


def _normalize_hold_prev(
    v: np.ndarray,
    default: Optional[Sequence[float]] = None,
    eps: float = 1e-8,
) -> np.ndarray:
    """
    Normalizes vector time-series `(T, D)` (or single vector `(D,)`).
    When a frame's vector norm is `<= eps`, holds the previous valid frame (or
    backfills from the first valid frame / `default` unit vector) instead of returning zeros.
    """
    arr = np.asarray(v, dtype=np.float64)
    if arr.ndim == 1:
        n = float(np.linalg.norm(arr))
        if n > eps:
            return arr / n
        if default is not None:
            d = np.asarray(default, dtype=np.float64)
            dn = float(np.linalg.norm(d))
            return d / dn if dn > eps else np.zeros_like(arr)
        return np.zeros_like(arr)

    t_len = arr.shape[0]
    out = np.zeros_like(arr, dtype=np.float64)
    norms = np.linalg.norm(arr, axis=-1)
    valid = norms > eps

    if not np.any(valid):
        if default is not None:
            d = np.asarray(default, dtype=np.float64)
            dn = float(np.linalg.norm(d))
            unit_d = d / dn if dn > eps else np.zeros(arr.shape[1], dtype=np.float64)
            out[:] = unit_d[None, :]
        return out

    first_idx = int(np.argmax(valid))
    first_unit = arr[first_idx] / norms[first_idx]
    out[:first_idx] = first_unit[None, :]
    last_unit = first_unit
    for t in range(first_idx, t_len):
        if valid[t]:
            last_unit = arr[t] / norms[t]
        out[t] = last_unit
    return out


def _clamp(x: float, lo: float, hi: float) -> float:
    return lo if x < lo else (hi if x > hi else x)


def _quintic(u: float) -> float:
    u = _clamp(u, 0.0, 1.0)
    return u * u * u * (10.0 + u * (-15.0 + 6.0 * u))


def _mat3_to_quat_wxyz(m: np.ndarray) -> np.ndarray:
    """Converts `(..., 3, 3)` rotation matrices to `(..., 4)` `(w, x, y, z)` unit quaternions."""
    batch = m.shape[:-2]
    flat = m.reshape(-1, 3, 3)
    out = np.empty((flat.shape[0], 4), dtype=np.float64)
    for i, r in enumerate(flat):
        tr = r[0, 0] + r[1, 1] + r[2, 2]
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
        q = np.array([w, x, y, z], dtype=np.float64)
        n = float(np.linalg.norm(q))
        out[i] = q / n if n > 1e-12 else np.array([1.0, 0.0, 0.0, 0.0])
    return out.reshape(batch + (4,))


def _quat_mul(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    w1, x1, y1, z1 = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
    w2, x2, y2, z2 = b[..., 0], b[..., 1], b[..., 2], b[..., 3]
    return np.stack([
        w1 * w2 - x1 * x2 - y1 * y2 - z1 * z2,
        w1 * x2 + x1 * w2 + y1 * z2 - z1 * y2,
        w1 * y2 - x1 * z2 + y1 * w2 + z1 * x2,
        w1 * z2 + x1 * y2 - y1 * x2 + z1 * w2,
    ], axis=-1)


def _quat_conj(q: np.ndarray) -> np.ndarray:
    out = q.copy()
    out[..., 1:] = -out[..., 1:]
    return out


def _quat_norm(q: np.ndarray) -> np.ndarray:
    n = np.linalg.norm(q, axis=-1, keepdims=True)
    ident = np.zeros_like(q)
    ident[..., 0] = 1.0
    return np.where(n > 1e-12, q / np.maximum(n, 1e-12), ident)


def _align_quat_hemisphere(q_seq: np.ndarray) -> np.ndarray:
    out = _quat_norm(q_seq).copy()
    for t in range(1, out.shape[0]):
        if float(np.dot(out[t - 1], out[t])) < 0.0:
            out[t] = -out[t]
    return out


def _slerp_pair(q0: np.ndarray, q1: np.ndarray, u: float) -> np.ndarray:
    t = _clamp(float(u), 0.0, 1.0)
    a = _quat_norm(q0)
    b = _quat_norm(q1)
    dot = float(np.dot(a, b))
    if dot < 0.0:
        b = -b
        dot = -dot
    if dot > 0.9995:
        return _quat_norm(a + t * (b - a))
    theta0 = math.acos(_clamp(dot, -1.0, 1.0))
    sin0 = math.sin(theta0)
    theta = theta0 * t
    s0 = math.cos(theta) - dot * math.sin(theta) / sin0
    s1 = math.sin(theta) / sin0
    return _quat_norm(s0 * a + s1 * b)


def _slerp_series(q_seq: np.ndarray, t_src: np.ndarray, t_query: np.ndarray) -> np.ndarray:
    q_al = _align_quat_hemisphere(q_seq)
    out = np.empty((len(t_query), 4), dtype=np.float64)
    n = len(t_src)
    for idx, tq in enumerate(t_query):
        if tq <= t_src[0] or n == 1:
            out[idx] = q_al[0]
            continue
        if tq >= t_src[-1]:
            out[idx] = q_al[-1]
            continue
        hi = int(np.searchsorted(t_src, tq, side="right"))
        lo = max(0, min(n - 2, hi - 1))
        hi = lo + 1
        span = max(1e-9, float(t_src[hi] - t_src[lo]))
        u = float(tq - t_src[lo]) / span
        out[idx] = _slerp_pair(q_al[lo], q_al[hi], u)
    return _align_quat_hemisphere(out)


def _unity_basis_to_blender_quat(right_u: np.ndarray, up_u: np.ndarray, fwd_u: np.ndarray) -> np.ndarray:
    """
    Converts orthonormal Unity-space basis `(right_u, up_u, fwd_u)` into a Blender-space
    world delta quaternion `(w, x, y, z)` using proper right-handed basis columns:
      X_char_b = -u2b(right_u) = ( right_u.x,  right_u.z, -right_u.y)
      Y_char_b = -u2b(fwd_u)   = ( fwd_u.x,    fwd_u.z,   -fwd_u.y)
      Z_char_b =  u2b(up_u)    = (-up_u.x,    -up_u.z,     up_u.y)
    """
    col0 = np.stack([right_u[..., 0], right_u[..., 2], -right_u[..., 1]], axis=-1)
    col1 = np.stack([fwd_u[..., 0], fwd_u[..., 2], -fwd_u[..., 1]], axis=-1)
    col2 = np.stack([-up_u[..., 0], -up_u[..., 2], up_u[..., 1]], axis=-1)
    mat = np.stack([col0, col1, col2], axis=-1)  # (..., 3, 3)
    return _mat3_to_quat_wxyz(mat)


def _blender_quat_to_unity_axes(q_b: np.ndarray) -> Tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Recovers Unity-space `(right_u, up_u, fwd_u)` from a Blender-space delta quaternion."""
    w, x, y, z = q_b[..., 0], q_b[..., 1], q_b[..., 2], q_b[..., 3]
    xx, yy, zz = x * x, y * y, z * z
    xy, xz, yz = x * y, x * z, y * z
    wx, wy, wz = w * x, w * y, w * z

    c0 = np.stack([1.0 - 2.0 * (yy + zz), 2.0 * (xy + wz), 2.0 * (xz - wy)], axis=-1)
    c1 = np.stack([2.0 * (xy - wz), 1.0 - 2.0 * (xx + zz), 2.0 * (yz + wx)], axis=-1)
    c2 = np.stack([2.0 * (xz + wy), 2.0 * (yz - wx), 1.0 - 2.0 * (xx + yy)], axis=-1)

    right_u = np.stack([c0[..., 0], -c0[..., 2], c0[..., 1]], axis=-1)
    fwd_u = np.stack([c1[..., 0], -c1[..., 2], c1[..., 1]], axis=-1)
    up_u = np.stack([-c2[..., 0], c2[..., 2], -c2[..., 1]], axis=-1)
    return _normalize_hold_prev(right_u, [1, 0, 0]), _normalize_hold_prev(up_u, [0, 1, 0]), _normalize_hold_prev(fwd_u, [0, 0, 1])


def _compute_euler_from_axes(right_u: np.ndarray, up_u: np.ndarray) -> Tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Computes Unity-character-space (pitch_deg, yaw_deg, roll_deg) from right (+X_u) and up (+Y_u)."""
    r = _normalize_hold_prev(right_u, [1, 0, 0])
    u = _normalize_hold_prev(up_u, [0, 1, 0])
    fwd = _normalize_hold_prev(np.cross(r, u), [0, 0, 1])
    r = _normalize_hold_prev(np.cross(u, fwd), [1, 0, 0])

    yaw = np.degrees(np.arctan2(fwd[:, 0], fwd[:, 2]))
    yaw = np.degrees(np.unwrap(np.radians(yaw)))
    yaw_rad = np.radians(yaw)
    yaw_fwd = np.stack([np.sin(yaw_rad), np.zeros_like(yaw_rad), np.cos(yaw_rad)], axis=-1)
    pitch = np.degrees(np.arcsin(np.clip(np.sum(u * yaw_fwd, axis=-1), -0.98, 0.98)))
    roll = np.degrees(np.arcsin(np.clip(r[:, 1], -0.98, 0.98)))
    return pitch, yaw, roll


def _reject_yaw_jumps(q_seq: np.ndarray, max_jump_deg: float = 90.0) -> Tuple[np.ndarray, int]:
    """
    Rejects physically impossible single/burst yaw flips exceeding `max_jump_deg` deg/frame
    (e.g., monocular front/back flip glitches) by holding the previous valid orientation.
    Anchors on the majority-consistent orientation within the opening window so a frame-0
    flip cannot lock the entire clip backward.
    """
    out = _align_quat_hemisphere(q_seq).copy()
    if out.shape[0] < 2:
        return out, 0
    _, _, fwd_u = _blender_quat_to_unity_axes(out)
    yaws = np.arctan2(fwd_u[:, 0], fwd_u[:, 2])
    max_rad = math.radians(max_jump_deg)

    win = min(9, out.shape[0])
    anchor_idx = 0
    best_votes = -1
    for i in range(win):
        votes = sum(
            1 for k in range(win)
            if abs(((float(yaws[k]) - float(yaws[i]) + math.pi) % (2.0 * math.pi)) - math.pi) <= max_rad
        )
        if votes > best_votes:
            best_votes = votes
            anchor_idx = i

    rejected = 0
    last_good_q = out[anchor_idx].copy()
    last_good_yaw = float(yaws[anchor_idx])
    dy0 = (float(yaws[0]) - last_good_yaw + math.pi) % (2.0 * math.pi) - math.pi
    if abs(dy0) > max_rad:
        out[0] = last_good_q.copy()
        rejected += 1
    else:
        last_good_q = out[0].copy()
        last_good_yaw = float(yaws[0])

    for t in range(1, out.shape[0]):
        dy = (float(yaws[t]) - last_good_yaw + math.pi) % (2.0 * math.pi) - math.pi
        if abs(dy) > max_rad:
            out[t] = last_good_q
            rejected += 1
        else:
            if float(np.dot(last_good_q, out[t])) < 0.0:
                out[t] = -out[t]
            last_good_q = out[t].copy()
            last_good_yaw = float(yaws[t])
    return out, rejected


# ---------------------------------------------------------------------------
# Signal Filtering: Gap Interpolation, Confidence-Gated Hampel, Butterworth, SavGol
# ---------------------------------------------------------------------------

def interpolate_low_confidence(
    data: np.ndarray,
    scores: np.ndarray,
    conf_thresh: float = 0.22,
    detected_mask: Optional[np.ndarray] = None,
) -> np.ndarray:
    """Linearly interpolates missing/low-confidence frames per joint."""
    out = data.astype(np.float64).copy()
    t_len, n_joints, dims = out.shape
    t_grid = np.arange(t_len, dtype=np.float64)

    for j in range(n_joints):
        valid = scores[:, j] >= conf_thresh
        if detected_mask is not None:
            valid = valid & detected_mask
        if not np.any(valid) or np.all(valid):
            continue
        idx_valid = t_grid[valid]
        for d in range(dims):
            out[:, j, d] = np.interp(t_grid, idx_valid, out[valid, j, d])
    return out


def hampel_filter_series(
    arr: np.ndarray,
    window_radius: int = 3,
    n_sigmas: float = 3.0,
    scores: Optional[np.ndarray] = None,
    score_thresh: float = 0.65,
) -> Tuple[np.ndarray, int]:
    """
    Hampel MAD outlier filter along axis 0.
    When `scores` is provided, replaces outliers ONLY on frames whose score is below
    `score_thresh`, protecting sharp high-confidence dance hits from spike clipping.
    """
    out = arr.copy()
    t_len = arr.shape[0]
    if t_len < 5 or window_radius < 1:
        return out, 0

    flat = out.reshape(t_len, -1)
    if scores is not None:
        sc = np.asarray(scores, dtype=np.float64)
        if sc.ndim == 1:
            allow_mask = (sc[:, None] < score_thresh)
        elif sc.shape == arr.shape[:2] and arr.ndim == 3:
            allow_mask = np.repeat((sc < score_thresh)[:, :, None], arr.shape[2], axis=2).reshape(t_len, -1)
        else:
            allow_mask = np.broadcast_to(sc.reshape(t_len, -1) < score_thresh, flat.shape)
    else:
        allow_mask = np.ones_like(flat, dtype=bool)

    replaced = 0
    scale = 1.4826
    for i in range(t_len):
        if not np.any(allow_mask[i]):
            continue
        lo = max(0, i - window_radius)
        hi = min(t_len, i + window_radius + 1)
        win = flat[lo:hi]
        med = np.median(win, axis=0)
        mad = np.median(np.abs(win - med), axis=0)
        thresh = n_sigmas * scale * np.maximum(mad, 1e-4)
        outliers = (np.abs(flat[i] - med) > thresh) & allow_mask[i]
        if np.any(outliers):
            flat[i, outliers] = med[outliers]
            replaced += int(np.sum(outliers))

    return flat.reshape(arr.shape), replaced


def confidence_weighted_preblend(arr: np.ndarray, scores: np.ndarray, radius: int = 2) -> np.ndarray:
    """
    Blends low-confidence samples toward a local confidence-weighted average while
    leaving high-confidence frames (`score >= 0.55`) untouched.
    """
    t_len = arr.shape[0]
    if t_len < 3:
        return arr.copy()
    out = arr.astype(np.float64).copy()
    sc = np.clip(np.asarray(scores, dtype=np.float64), 0.0, 1.0)
    if arr.ndim == 3 and sc.ndim == 2:
        sc_exp = sc[:, :, None]
    elif arr.ndim == 2 and sc.ndim == 1:
        sc_exp = sc[:, None]
    else:
        sc_exp = sc.reshape(arr.shape)

    weights = np.clip((sc_exp - 0.15) / 0.40, 0.05, 1.0)
    keep_alpha = np.clip((sc_exp - 0.25) / 0.30, 0.0, 1.0)
    for t in range(t_len):
        if np.all(keep_alpha[t] >= 0.999):
            continue
        lo = max(0, t - radius)
        hi = min(t_len, t + radius + 1)
        w_win = weights[lo:hi]
        avg = np.sum(arr[lo:hi] * w_win, axis=0) / np.maximum(1e-6, np.sum(w_win, axis=0))
        out[t] = arr[t] * keep_alpha[t] + avg * (1.0 - keep_alpha[t])
    return out


def one_euro_filter_series(
    arr: np.ndarray,
    fps: float,
    min_cutoff: float = 1.4,
    beta: float = 0.045,
    d_cutoff: float = 1.0,
) -> np.ndarray:
    """Optional legacy Casiez One-Euro adaptive filter along axis 0 (disabled by default)."""
    t_len = arr.shape[0]
    if t_len < 2:
        return arr.copy()

    dt = 1.0 / max(1.0, float(fps))
    out = np.empty_like(arr, dtype=np.float64)
    out[0] = arr[0]

    def alpha_from_cutoff(cutoff):
        tau = 1.0 / (2.0 * math.pi * np.maximum(cutoff, 1e-4))
        return 1.0 / (1.0 + tau / dt)

    a_d = alpha_from_cutoff(d_cutoff)
    dx_hat = np.zeros_like(arr[0], dtype=np.float64)

    for i in range(1, t_len):
        x = arr[i]
        dx = (x - out[i - 1]) / dt
        dx_hat = a_d * dx + (1.0 - a_d) * dx_hat
        cutoff = min_cutoff + beta * np.abs(dx_hat)
        a = alpha_from_cutoff(cutoff)
        out[i] = a * x + (1.0 - a) * out[i - 1]
    return out


def butterworth_zero_phase(
    arr: np.ndarray,
    fps: float,
    cutoff_hz: float = 9.0,
    order: int = 2,
) -> np.ndarray:
    """Zero-phase Butterworth low-pass filter preserving crisp hits with zero lag."""
    t_len = arr.shape[0]
    nyq = 0.5 * float(fps)
    if t_len < 12 or cutoff_hz <= 0.0 or cutoff_hz >= nyq * 0.92:
        return arr.copy()

    wn = max(0.02, min(0.90, cutoff_hz / nyq))
    b, a = butter(order, wn, btype="low", analog=False)
    padlen = min(3 * max(len(a), len(b)), t_len - 1)
    if padlen < 3:
        return arr.copy()
    return filtfilt(b, a, arr, axis=0, padlen=padlen)


def smooth_confidence_series(
    arr: np.ndarray,
    scores: np.ndarray,
    fps: float,
    smooth_preset: str = "dance",
    butter_cutoff: Optional[float] = None,
    use_one_euro: bool = False,
) -> Tuple[np.ndarray, int]:
    """
    Default zero-phase filtering pipeline:
      1. Confidence-gated Hampel outlier rejection (`score < preset.hampel_thresh`)
      2. Confidence-weighted local fill on low-score frames
      3. Zero-phase Butterworth (and SavGol in `subtle` preset)
    Causal One-Euro is excluded from the default path unless `use_one_euro=True`.
    """
    if smooth_preset not in SMOOTH_PRESETS:
        raise ValueError(f"Unsupported smooth preset '{smooth_preset}' (expected dance, subtle, or raw).")
    cfg = SMOOTH_PRESETS[smooth_preset]
    if smooth_preset == "raw":
        return arr.astype(np.float64).copy(), 0

    h_thresh = float(cfg["hampel_thresh"])
    eff_cutoff = float(butter_cutoff) if butter_cutoff is not None else float(cfg["butter_cutoff"])

    out, hampel_fixes = hampel_filter_series(
        arr.astype(np.float64), window_radius=3, n_sigmas=3.0, scores=scores, score_thresh=h_thresh
    )
    if cfg["conf_blend"]:
        out = confidence_weighted_preblend(out, scores)
    if use_one_euro:
        out = one_euro_filter_series(out, fps=fps)
    if eff_cutoff > 0.0:
        out = butterworth_zero_phase(out, fps=fps, cutoff_hz=eff_cutoff, order=2)

    sg_win = int(cfg["savgol_window"])
    if sg_win >= 5 and out.shape[0] >= sg_win:
        out = savgol_filter(out, window_length=sg_win, polyorder=3, axis=0)
    return out, hampel_fixes


# ---------------------------------------------------------------------------
# L/R Label Swap Detection & Recovery (3A.3)
# ---------------------------------------------------------------------------

def detect_and_fix_lr_swaps(
    joints: Dict[str, np.ndarray],
    joint_scores: Optional[Dict[str, np.ndarray]] = None,
    swap_masks_out: Optional[Dict[str, np.ndarray]] = None,
) -> Tuple[Dict[str, np.ndarray], Optional[Dict[str, np.ndarray]], int]:
    """
    Detects and fixes Left/Right label swaps in side/back views using temporal velocity
    continuity and parent-child bone-length consistency.
    When `swap_masks_out` is provided, records per-frame boolean swap masks keyed by distal group
    (`"wrist"`, `"ankle"`, etc.) so paired auxiliary hand/finger arrays can stay in sync.
    """
    j = {k: v.astype(np.float64).copy() for k, v in joints.items()}
    sc = {k: v.astype(np.float64).copy() for k, v in joint_scores.items()} if joint_scores is not None else None
    t_len = j["hips"].shape[0]
    if t_len < 2:
        if swap_masks_out is not None:
            swap_masks_out["wrist"] = np.zeros((t_len,), dtype=bool)
        return j, sc, 0

    swaps_fixed = 0
    wrist_swapped = np.zeros((t_len,), dtype=bool)

    def _swap_at(t: int, keys_l: Tuple[str, ...], keys_r: Tuple[str, ...]) -> None:
        for kl, kr in zip(keys_l, keys_r):
            if kl in j and kr in j:
                tmp = j[kl][t].copy()
                j[kl][t] = j[kr][t]
                j[kr][t] = tmp
            if sc is not None and kl in sc and kr in sc:
                tmp_s = sc[kl][t].copy()
                sc[kl][t] = sc[kr][t]
                sc[kr][t] = tmp_s

    # Ordered root -> distal so parent positions are consistent before checking children
    pair_specs = [
        (("l_hip",), ("r_hip",), None, None),
        (("l_knee",), ("r_knee",), "l_hip", "r_hip"),
        (("l_ankle", "l_toe", "l_heel"), ("r_ankle", "r_toe", "r_heel"), "l_knee", "r_knee"),
        (("l_shoulder",), ("r_shoulder",), None, None),
        (("l_elbow",), ("r_elbow",), "l_shoulder", "r_shoulder"),
        (
            ("l_wrist", "l_hand_wrist", "l_index_mcp", "l_middle_mcp", "l_little_mcp"),
            ("r_wrist", "r_hand_wrist", "r_index_mcp", "r_middle_mcp", "r_little_mcp"),
            "l_elbow",
            "r_elbow",
        ),
    ]

    for keys_l, keys_r, p_l, p_r in pair_specs:
        kl0, kr0 = keys_l[0], keys_r[0]
        if kl0 not in j or kr0 not in j:
            continue

        med_l = med_r = 0.0
        has_parent = p_l is not None and p_r is not None and p_l in j and p_r in j
        if has_parent:
            med_l = float(np.median(np.linalg.norm(j[kl0] - j[p_l], axis=-1)))
            med_r = float(np.median(np.linalg.norm(j[kr0] - j[p_r], axis=-1)))

        for t in range(1, t_len):
            l_cur, r_cur = j[kl0][t], j[kr0][t]
            l_prv, r_prv = j[kl0][t - 1], j[kr0][t - 1]
            d_keep = float(np.linalg.norm(l_cur - l_prv) + np.linalg.norm(r_cur - r_prv))
            d_swap = float(np.linalg.norm(r_cur - l_prv) + np.linalg.norm(l_cur - r_prv))

            len_keep = len_swap = 0.0
            if has_parent:
                lp, rp = j[p_l][t], j[p_r][t]
                len_keep = abs(float(np.linalg.norm(l_cur - lp)) - med_l) + abs(float(np.linalg.norm(r_cur - rp)) - med_r)
                len_swap = abs(float(np.linalg.norm(r_cur - lp)) - med_l) + abs(float(np.linalg.norm(l_cur - rp)) - med_r)

            vel_swap = d_keep > 0.14 and d_swap < 0.55 * d_keep and (not has_parent or len_swap <= len_keep + 0.08)
            len_bad_swap = has_parent and len_keep > 0.10 and len_swap < 0.45 * len_keep and d_swap <= d_keep + 0.12
            if vel_swap or len_bad_swap:
                _swap_at(t, keys_l, keys_r)
                if kl0 == "l_wrist":
                    wrist_swapped[t] = not wrist_swapped[t]
                swaps_fixed += 1

    if swap_masks_out is not None:
        swap_masks_out["wrist"] = wrist_swapped
    return j, sc, swaps_fixed


# ---------------------------------------------------------------------------
# Hand & Face Landmark Feature Extraction (3A.5, 3A.6)
# ---------------------------------------------------------------------------

def _extract_hand_features_rtmw3d(
    pts_u: np.ndarray,
    scores: np.ndarray,
    hand_start: int,
    is_right: bool,
) -> Tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """
    Extracts from 21 COCO-WholeBody hand landmarks:
      - `curls`: `(T, 5)` normalized curls using MCP (wrist -> MCP -> PIP) + PIP + DIP flexion
      - `splays`: `(T, 4)` per-finger splay angles (Index, Middle, Ring, Little) from neighbouring MCP rays
      - `thumb_opp`: `(T,)` thumb opposition angle driven by thumb-tip-to-index distance
      - `mean_conf`: `(T,)` mean hand confidence
    """
    t_len = pts_u.shape[0]
    curls = np.tile(RELAXED_CURLS[None, :], (t_len, 1)).astype(np.float64)
    splays = np.tile(RELAXED_SPLAYS[None, :], (t_len, 1)).astype(np.float64)
    thumb_opp = np.full((t_len,), RELAXED_THUMB_OPP, dtype=np.float64)

    hand_scores = scores[:, hand_start : hand_start + 21]
    mean_conf = np.mean(hand_scores, axis=-1)
    p_wrist = pts_u[:, hand_start]

    finger_offsets = [
        (1, 2, 3, 4),      # thumb
        (5, 6, 7, 8),      # index
        (9, 10, 11, 12),   # middle
        (13, 14, 15, 16),  # ring
        (17, 18, 19, 20),  # little
    ]

    for f_idx, (a, b, c, d) in enumerate(finger_offsets):
        pa = pts_u[:, hand_start + a]
        pb = pts_u[:, hand_start + b]
        pc = pts_u[:, hand_start + c]
        pd = pts_u[:, hand_start + d]

        v0 = _normalize_hold_prev(pa - p_wrist, [1, 0, 0])
        v1 = _normalize_hold_prev(pb - pa, [1, 0, 0])
        v2 = _normalize_hold_prev(pc - pb, [1, 0, 0])
        v3 = _normalize_hold_prev(pd - pc, [1, 0, 0])

        mcp_bend = np.arccos(np.clip(np.sum(v0 * v1, axis=-1), -1.0, 1.0))
        pip_bend = np.arccos(np.clip(np.sum(v1 * v2, axis=-1), -1.0, 1.0))
        dip_bend = np.arccos(np.clip(np.sum(v2 * v3, axis=-1), -1.0, 1.0))
        bend_rad = 0.85 * mcp_bend + pip_bend + dip_bend

        max_rad = 2.15 if f_idx == 0 else 2.85
        raw_curl = np.clip((bend_rad - 0.18) / max_rad, 0.04, 1.05)

        f_conf = np.mean(scores[:, [hand_start, hand_start + a, hand_start + b, hand_start + c, hand_start + d]], axis=-1)
        blend = np.clip((f_conf - 0.35) / 0.35, 0.0, 1.0)
        curls[:, f_idx] = RELAXED_CURLS[f_idx] * (1.0 - blend) + raw_curl * blend

    # Per-finger splay from neighbouring proximal rays (MCP -> PIP)
    d_idx = _normalize_hold_prev(pts_u[:, hand_start + 6] - pts_u[:, hand_start + 5], [1, 0, 0])
    d_mid = _normalize_hold_prev(pts_u[:, hand_start + 10] - pts_u[:, hand_start + 9], [1, 0, 0])
    d_rng = _normalize_hold_prev(pts_u[:, hand_start + 14] - pts_u[:, hand_start + 13], [1, 0, 0])
    d_lit = _normalize_hold_prev(pts_u[:, hand_start + 18] - pts_u[:, hand_start + 17], [1, 0, 0])

    ang_im = np.arccos(np.clip(np.sum(d_idx * d_mid, axis=-1), -1.0, 1.0))
    ang_mr = np.arccos(np.clip(np.sum(d_mid * d_rng, axis=-1), -1.0, 1.0))
    ang_rl = np.arccos(np.clip(np.sum(d_rng * d_lit, axis=-1), -1.0, 1.0))

    raw_splay = np.stack([
        -np.clip(ang_im * 0.55, 0.0, 0.22),
        np.clip((ang_im - ang_mr) * 0.18, -0.06, 0.06),
        np.clip(ang_mr * 0.45, 0.0, 0.18),
        np.clip((ang_mr + ang_rl) * 0.42, 0.0, 0.24),
    ], axis=-1)

    h_blend = np.clip((mean_conf - 0.38) / 0.32, 0.0, 1.0)[:, None]
    splays = RELAXED_SPLAYS[None, :] * (1.0 - h_blend) + raw_splay * h_blend

    # Thumb opposition driven by thumb-tip (4) to index tip (8) / MCP (5) distance normalized by palm scale
    palm_scale = np.maximum(0.03, np.linalg.norm(pts_u[:, hand_start + 9] - p_wrist, axis=-1))
    d_thumb_idx_tip = np.linalg.norm(pts_u[:, hand_start + 4] - pts_u[:, hand_start + 8], axis=-1) / palm_scale
    d_thumb_idx_mcp = np.linalg.norm(pts_u[:, hand_start + 4] - pts_u[:, hand_start + 5], axis=-1) / palm_scale
    d_norm = np.minimum(d_thumb_idx_tip, d_thumb_idx_mcp)
    raw_opp = np.clip(0.55 - 0.32 * d_norm, 0.08, 0.55)
    t_conf = np.mean(scores[:, [hand_start + 4, hand_start + 5, hand_start + 8, hand_start + 9]], axis=-1)
    t_blend = np.clip((t_conf - 0.35) / 0.35, 0.0, 1.0)
    thumb_opp = RELAXED_THUMB_OPP * (1.0 - t_blend) + raw_opp * t_blend

    return curls, splays, thumb_opp, mean_conf


def compute_ear(eye_pts: np.ndarray) -> np.ndarray:
    """
    Computes Eye Aspect Ratio (EAR) from 6 ordered eye landmarks `(..., 6, D)`:
      EAR = (||p1 - p5|| + ||p2 - p4||) / (2 * ||p0 - p3||).
    """
    p0, p1, p2, p3, p4, p5 = (eye_pts[..., i, :] for i in range(6))
    v1 = np.linalg.norm(p1 - p5, axis=-1)
    v2 = np.linalg.norm(p2 - p4, axis=-1)
    h = np.maximum(1e-6, np.linalg.norm(p0 - p3, axis=-1))
    return (v1 + v2) / (2.0 * h)


def map_ear_to_blink(ear: np.ndarray, closed_ear: float = 0.14, open_ear: float = 0.25) -> np.ndarray:
    """Maps Eye Aspect Ratio to VRM blink weight in `[0.0, 1.0]`."""
    span = max(1e-4, float(open_ear) - float(closed_ear))
    return np.clip((float(open_ear) - ear) / span, 0.0, 1.0)


def extract_face_expressions_rtmw3d(
    kpts2d: np.ndarray,
    scores: np.ndarray,
) -> Dict[str, np.ndarray]:
    """
    Extracts VRM 1.0 facial expression weights (`blinkLeft`, `blinkRight`, `aa`, `oh`)
    from COCO-WholeBody face landmarks (indices 23..90; eyes 36..47, mouth 48..67).
      - Face idx 36..41 = subject's RIGHT eye
      - Face idx 42..47 = subject's LEFT eye
    """
    t_len = kpts2d.shape[0]
    zeros = np.zeros((t_len,), dtype=np.float64)
    if kpts2d.shape[1] < 91:
        return {"blinkLeft": zeros, "blinkRight": zeros.copy(), "aa": zeros.copy(), "oh": zeros.copy()}

    r_eye_pts = kpts2d[:, COCO_FACE_START + 36 : COCO_FACE_START + 42]
    l_eye_pts = kpts2d[:, COCO_FACE_START + 42 : COCO_FACE_START + 48]
    r_eye_conf = np.mean(scores[:, COCO_FACE_START + 36 : COCO_FACE_START + 42], axis=-1)
    l_eye_conf = np.mean(scores[:, COCO_FACE_START + 42 : COCO_FACE_START + 48], axis=-1)

    r_blink_raw = map_ear_to_blink(compute_ear(r_eye_pts))
    l_blink_raw = map_ear_to_blink(compute_ear(l_eye_pts))
    blink_r = r_blink_raw * np.clip((r_eye_conf - 0.35) / 0.25, 0.0, 1.0)
    blink_l = l_blink_raw * np.clip((l_eye_conf - 0.35) / 0.25, 0.0, 1.0)

    mouth = kpts2d[:, COCO_FACE_START + 48 : COCO_FACE_START + 68]
    mouth_conf = np.mean(scores[:, COCO_FACE_START + 48 : COCO_FACE_START + 68], axis=-1)
    m_blend = np.clip((mouth_conf - 0.35) / 0.25, 0.0, 1.0)

    # Outer mouth corners (48, 54 -> 0, 6); inner vertical (62, 66 -> 14, 18); inner horizontal (60, 64 -> 12, 16)
    outer_w = np.maximum(1e-4, np.linalg.norm(mouth[:, 0] - mouth[:, 6], axis=-1))
    inner_h = np.linalg.norm(mouth[:, 14] - mouth[:, 18], axis=-1)
    inner_w = np.maximum(1e-4, np.linalg.norm(mouth[:, 12] - mouth[:, 16], axis=-1))
    mar_inner = inner_h / outer_w

    aa_raw = np.clip((mar_inner - 0.14) / 0.42, 0.0, 1.0) * m_blend
    # Roundness: tall inner opening with relatively narrow mouth width vs inter-ocular span
    eye_span = np.maximum(1e-4, np.linalg.norm(np.mean(l_eye_pts, axis=1) - np.mean(r_eye_pts, axis=1), axis=-1))
    round_aspect = inner_h / inner_w
    narrow_ratio = outer_w / eye_span
    oh_gate = np.clip((round_aspect - 0.55) / 0.45, 0.0, 1.0) * np.clip((0.88 - narrow_ratio) / 0.25, 0.0, 1.0)
    oh = np.clip(aa_raw * oh_gate, 0.0, 0.85)
    aa = np.clip(aa_raw - 0.55 * oh, 0.0, 1.0)

    return {
        "blinkLeft": np.clip(blink_l, 0.0, 1.0),
        "blinkRight": np.clip(blink_r, 0.0, 1.0),
        "aa": aa,
        "oh": oh,
    }


# ---------------------------------------------------------------------------
# Backend Loaders -> Canonical Unity-Space Joint Dict
# ---------------------------------------------------------------------------

def _load_rtmw3d_canonical(npz_path: Path) -> Dict[str, object]:
    with np.load(npz_path, allow_pickle=False) as raw:
        kpts3d = raw["keypoints_3d"].astype(np.float64)
        kpts2d = raw["keypoints_2d"].astype(np.float64)
        scores = raw["scores"].astype(np.float64)
        detected = raw["detected_mask"].astype(bool) if "detected_mask" in raw else np.ones(len(kpts3d), dtype=bool)
        fps = float(raw["fps"]) if "fps" in raw else 30.0
        native_fps = float(raw["native_fps"]) if "native_fps" in raw else fps
        timestamps = (
            raw["timestamps"].astype(np.float64)
            if "timestamps" in raw
            else np.arange(len(kpts3d), dtype=np.float64) / max(1.0, native_fps)
        )

    kpts2d_c = interpolate_low_confidence(kpts2d, scores, conf_thresh=0.22, detected_mask=detected)
    z_c = interpolate_low_confidence(kpts3d[:, :, 2:3], scores, conf_thresh=0.22, detected_mask=detected)[:, :, 0]

    l_sh = kpts2d_c[:, COCO_L_SHOULDER]
    r_sh = kpts2d_c[:, COCO_R_SHOULDER]
    l_hip = kpts2d_c[:, COCO_L_HIP]
    r_hip = kpts2d_c[:, COCO_R_HIP]
    l_knee = kpts2d_c[:, COCO_L_KNEE]
    r_knee = kpts2d_c[:, COCO_R_KNEE]
    l_ank = kpts2d_c[:, COCO_L_ANKLE]
    r_ank = kpts2d_c[:, COCO_R_ANKLE]

    mid_sh_2d = 0.5 * (l_sh + r_sh)
    mid_hip_2d = 0.5 * (l_hip + r_hip)

    scale_candidates = []
    torso_px = np.linalg.norm(mid_sh_2d - mid_hip_2d, axis=-1)
    valid_torso = torso_px[torso_px > 12.0]
    if len(valid_torso) > 0:
        scale_candidates.append(TORSO_LEN / float(np.median(valid_torso)))

    for p_a, p_b, target_m in (
        (l_hip, l_knee, UPPER_LEG_LEN),
        (r_hip, r_knee, UPPER_LEG_LEN),
        (l_knee, l_ank, LOWER_LEG_LEN),
        (r_knee, r_ank, LOWER_LEG_LEN),
    ):
        seg = np.linalg.norm(p_a - p_b, axis=-1)
        good = seg[seg > 10.0]
        if len(good) > 0:
            scale_candidates.append(target_m / float(np.median(good)))

    lowest_ank_v = np.maximum(l_ank[:, 1], r_ank[:, 1])
    full_span_px = lowest_ank_v - mid_sh_2d[:, 1]
    good_span = full_span_px[full_span_px > 30.0]
    if len(good_span) > 0:
        scale_candidates.append((REST_HIPS_Y + TORSO_LEN - REST_ANKLE_Y) / float(np.median(good_span)))

    mpp = float(np.median(scale_candidates)) if scale_candidates else (1.5 / 500.0)

    u_origin = float(np.median(mid_hip_2d[:, 0]))
    v_floor = float(np.percentile(lowest_ank_v, 88))
    pelvis_z_raw = 0.5 * (z_c[:, COCO_L_HIP] + z_c[:, COCO_R_HIP])
    z_origin = float(np.median(pelvis_z_raw))

    x_u = -(kpts2d_c[:, :, 0] - u_origin) * mpp
    y_u = -(kpts2d_c[:, :, 1] - v_floor) * mpp + REST_ANKLE_Y
    z_u = -(z_c - z_origin) * 0.72
    pelvis_z_frame = 0.5 * (z_u[:, COCO_L_HIP] + z_u[:, COCO_R_HIP])
    pelvis_z_drift = pelvis_z_frame - np.clip(pelvis_z_frame, -0.10, 0.10)
    z_u = z_u - pelvis_z_drift[:, None]

    # Calibrate vertical hip-to-ankle span when 2D legs are straight (fixes COCO lower hip placement on skirts)
    mid_hip_y_raw = 0.5 * (y_u[:, COCO_L_HIP] + y_u[:, COCO_R_HIP])
    stand_hip_y = float(np.percentile(mid_hip_y_raw, 90))
    l_leg_2d = np.linalg.norm(l_hip - l_knee, axis=-1) + np.linalg.norm(l_knee - l_ank, axis=-1)
    r_leg_2d = np.linalg.norm(r_hip - r_knee, axis=-1) + np.linalg.norm(r_knee - r_ank, axis=-1)
    l_straight = (l_ank[:, 1] - l_hip[:, 1]) / np.maximum(1.0, l_leg_2d)
    r_straight = (r_ank[:, 1] - r_hip[:, 1]) / np.maximum(1.0, r_leg_2d)
    leg_straightness = float(np.percentile(0.5 * (l_straight + r_straight), 85))
    if leg_straightness > 0.88 and stand_hip_y < (REST_HIPS_Y - 0.02):
        y_leg_scale = min(1.30, max(1.0, (REST_HIPS_Y - REST_ANKLE_Y) / max(0.35, stand_hip_y - REST_ANKLE_Y)))
        y_u = REST_ANKLE_Y + (y_u - REST_ANKLE_Y) * y_leg_scale

    # Remove systematic monocular camera-tilt Z bias between ankles and pelvis while keeping relative stride intact
    pelvis_z_post = 0.5 * (z_u[:, COCO_L_HIP] + z_u[:, COCO_R_HIP])
    mid_ank_z = 0.5 * (z_u[:, COCO_L_ANKLE] + z_u[:, COCO_R_ANKLE])
    static_leg_z_bias = float(np.median(mid_ank_z - pelvis_z_post))
    lr_ank_spread = float(np.median(np.abs(z_u[:, COCO_L_ANKLE] - z_u[:, COCO_R_ANKLE])))
    if abs(static_leg_z_bias) > 0.03 and lr_ank_spread < 0.14:
        z_u[:, [COCO_L_KNEE, COCO_R_KNEE]] -= 0.50 * static_leg_z_bias
        z_u[:, [COCO_L_ANKLE, COCO_R_ANKLE, COCO_L_BIG_TOE, COCO_L_HEEL, COCO_R_BIG_TOE, COCO_R_HEEL]] -= static_leg_z_bias

    pts_u = np.stack([x_u, y_u, z_u], axis=-1)

    l_curls, l_splays, l_thumb_opp, l_hand_conf = _extract_hand_features_rtmw3d(pts_u, scores, COCO_L_HAND_START, False)
    r_curls, r_splays, r_thumb_opp, r_hand_conf = _extract_hand_features_rtmw3d(pts_u, scores, COCO_R_HAND_START, True)
    face_exprs = extract_face_expressions_rtmw3d(kpts2d_c, scores)

    mid_sh_u = 0.5 * (pts_u[:, COCO_L_SHOULDER] + pts_u[:, COCO_R_SHOULDER])
    head_ctr_u = 0.5 * (pts_u[:, COCO_L_EAR] + pts_u[:, COCO_R_EAR])
    neck_est_u = 0.5 * (mid_sh_u + head_ctr_u)

    joints = {
        "hips": 0.5 * (pts_u[:, COCO_L_HIP] + pts_u[:, COCO_R_HIP]),
        "l_hip": pts_u[:, COCO_L_HIP],
        "r_hip": pts_u[:, COCO_R_HIP],
        "l_knee": pts_u[:, COCO_L_KNEE],
        "r_knee": pts_u[:, COCO_R_KNEE],
        "l_ankle": pts_u[:, COCO_L_ANKLE],
        "r_ankle": pts_u[:, COCO_R_ANKLE],
        "l_toe": pts_u[:, COCO_L_BIG_TOE],
        "r_toe": pts_u[:, COCO_R_BIG_TOE],
        "l_heel": pts_u[:, COCO_L_HEEL],
        "r_heel": pts_u[:, COCO_R_HEEL],
        "l_shoulder": pts_u[:, COCO_L_SHOULDER],
        "r_shoulder": pts_u[:, COCO_R_SHOULDER],
        "neck": neck_est_u,
        "l_elbow": pts_u[:, COCO_L_ELBOW],
        "r_elbow": pts_u[:, COCO_R_ELBOW],
        "l_wrist": pts_u[:, COCO_L_WRIST],
        "r_wrist": pts_u[:, COCO_R_WRIST],
        "nose": pts_u[:, COCO_NOSE],
        "l_eye": pts_u[:, COCO_L_EYE],
        "r_eye": pts_u[:, COCO_R_EYE],
        "l_ear": pts_u[:, COCO_L_EAR],
        "r_ear": pts_u[:, COCO_R_EAR],
        "l_hand_wrist": pts_u[:, COCO_L_HAND_START],
        "l_index_mcp": pts_u[:, COCO_L_HAND_START + 5],
        "l_middle_mcp": pts_u[:, COCO_L_HAND_START + 9],
        "l_little_mcp": pts_u[:, COCO_L_HAND_START + 17],
        "r_hand_wrist": pts_u[:, COCO_R_HAND_START],
        "r_index_mcp": pts_u[:, COCO_R_HAND_START + 5],
        "r_middle_mcp": pts_u[:, COCO_R_HAND_START + 9],
        "r_little_mcp": pts_u[:, COCO_R_HAND_START + 17],
    }

    mean_hip_sc = 0.5 * (scores[:, COCO_L_HIP] + scores[:, COCO_R_HIP])
    mean_sh_sc = 0.5 * (scores[:, COCO_L_SHOULDER] + scores[:, COCO_R_SHOULDER])
    mean_ear_sc = 0.5 * (scores[:, COCO_L_EAR] + scores[:, COCO_R_EAR])
    joint_scores = {
        "hips": mean_hip_sc,
        "l_hip": scores[:, COCO_L_HIP],
        "r_hip": scores[:, COCO_R_HIP],
        "l_knee": scores[:, COCO_L_KNEE],
        "r_knee": scores[:, COCO_R_KNEE],
        "l_ankle": scores[:, COCO_L_ANKLE],
        "r_ankle": scores[:, COCO_R_ANKLE],
        "l_toe": scores[:, COCO_L_BIG_TOE],
        "r_toe": scores[:, COCO_R_BIG_TOE],
        "l_heel": scores[:, COCO_L_HEEL],
        "r_heel": scores[:, COCO_R_HEEL],
        "l_shoulder": scores[:, COCO_L_SHOULDER],
        "r_shoulder": scores[:, COCO_R_SHOULDER],
        "neck": 0.5 * (mean_sh_sc + mean_ear_sc),
        "l_elbow": scores[:, COCO_L_ELBOW],
        "r_elbow": scores[:, COCO_R_ELBOW],
        "l_wrist": scores[:, COCO_L_WRIST],
        "r_wrist": scores[:, COCO_R_WRIST],
        "nose": scores[:, COCO_NOSE],
        "l_eye": scores[:, COCO_L_EYE],
        "r_eye": scores[:, COCO_R_EYE],
        "l_ear": scores[:, COCO_L_EAR],
        "r_ear": scores[:, COCO_R_EAR],
        "l_hand_wrist": scores[:, COCO_L_HAND_START],
        "l_index_mcp": scores[:, COCO_L_HAND_START + 5],
        "l_middle_mcp": scores[:, COCO_L_HAND_START + 9],
        "l_little_mcp": scores[:, COCO_L_HAND_START + 17],
        "r_hand_wrist": scores[:, COCO_R_HAND_START],
        "r_index_mcp": scores[:, COCO_R_HAND_START + 5],
        "r_middle_mcp": scores[:, COCO_R_HAND_START + 9],
        "r_little_mcp": scores[:, COCO_R_HAND_START + 17],
    }

    return {
        "backend": "rtmw3d",
        "fps": fps,
        "native_fps": native_fps,
        "timestamps": timestamps,
        "joints": joints,
        "joint_scores": joint_scores,
        "l_curls": l_curls,
        "r_curls": r_curls,
        "l_splays": l_splays,
        "r_splays": r_splays,
        "l_thumb_opp": l_thumb_opp,
        "r_thumb_opp": r_thumb_opp,
        "l_hand_conf": l_hand_conf,
        "r_hand_conf": r_hand_conf,
        "face_exprs": face_exprs,
        "mpp": mpp,
    }


def _load_smpl_canonical(npz_path: Path) -> Dict[str, object]:
    """
    Pluggable SMPL / GVHMR / 4D-Humans `.npz` loader.
    Accepts `joints` / `joints3d` / `pred_joints` / `Jtr` with shape `(T, >=22, 3)` in meters.
    """
    with np.load(npz_path, allow_pickle=False) as raw:
        j_arr = None
        for key in ("joints", "joints3d", "pred_joints", "Jtr"):
            if key in raw:
                j_arr = raw[key].astype(np.float64)
                break
        if j_arr is None:
            raise KeyError(
                f"SMPL npz '{npz_path}' missing joint array (expected one of joints/joints3d/pred_joints/Jtr)."
            )
        if j_arr.ndim == 4:
            j_arr = j_arr[0]
        if j_arr.ndim != 3 or j_arr.shape[1] < 22 or j_arr.shape[2] != 3:
            raise ValueError(f"Expected SMPL joints shape (T, >=22, 3), got {j_arr.shape}")

        if "transl" in raw and raw["transl"].shape == (j_arr.shape[0], 3):
            j_arr = j_arr + raw["transl"][:, None, :]

        fps = float(raw["fps"]) if "fps" in raw else 30.0
        native_fps = float(raw["native_fps"]) if "native_fps" in raw else fps
        t_len = j_arr.shape[0]
        timestamps = (
            raw["timestamps"].astype(np.float64)
            if "timestamps" in raw
            else np.arange(t_len, dtype=np.float64) / max(1.0, native_fps)
        )
        has_hand_curls = "l_curls" in raw and "r_curls" in raw
        raw_l_curls = raw["l_curls"].astype(np.float64) if has_hand_curls else None
        raw_r_curls = raw["r_curls"].astype(np.float64) if has_hand_curls else None

    p = j_arr.copy()
    p[:, :, 0] = -p[:, :, 0]
    floor_y = float(np.percentile(np.minimum(p[:, 7, 1], p[:, 8, 1]), 12))
    p[:, :, 1] += REST_ANKLE_Y - floor_y
    p[:, :, 0] -= float(np.median(p[:, 0, 0]))
    p[:, :, 2] -= float(np.median(p[:, 0, 2]))

    neck = p[:, 12]
    head = p[:, 15]
    sh_vec = _normalize_hold_prev(p[:, 17] - p[:, 16], [1, 0, 0])
    head_up = _normalize_hold_prev(head - neck, [0, 1, 0])
    head_fwd = _normalize_hold_prev(np.cross(sh_vec, head_up), [0, 0, 1])
    nose = head + head_fwd * 0.12
    l_ear = head - sh_vec * 0.08
    r_ear = head + sh_vec * 0.08
    l_eye = head + head_fwd * 0.10 - sh_vec * 0.035 + head_up * 0.025
    r_eye = head + head_fwd * 0.10 + sh_vec * 0.035 + head_up * 0.025

    if has_hand_curls and raw_l_curls is not None and raw_r_curls is not None:
        l_curls = raw_l_curls
        r_curls = raw_r_curls
        l_hand_conf = np.ones(t_len, dtype=np.float64)
        r_hand_conf = np.ones(t_len, dtype=np.float64)
    else:
        l_curls = np.tile(RELAXED_CURLS[None, :], (t_len, 1)).astype(np.float64)
        r_curls = np.tile(RELAXED_CURLS[None, :], (t_len, 1)).astype(np.float64)
        l_hand_conf = np.zeros(t_len, dtype=np.float64)
        r_hand_conf = np.zeros(t_len, dtype=np.float64)

    l_splays = np.tile(RELAXED_SPLAYS[None, :], (t_len, 1)).astype(np.float64)
    r_splays = np.tile(RELAXED_SPLAYS[None, :], (t_len, 1)).astype(np.float64)
    l_thumb_opp = np.full((t_len,), RELAXED_THUMB_OPP, dtype=np.float64)
    r_thumb_opp = np.full((t_len,), RELAXED_THUMB_OPP, dtype=np.float64)

    l_arm_dir = _normalize_hold_prev(p[:, 20] - p[:, 18], [-1, 0, 0])
    r_arm_dir = _normalize_hold_prev(p[:, 21] - p[:, 19], [1, 0, 0])
    joints = {
        "hips": p[:, 0],
        "l_hip": p[:, 1],
        "r_hip": p[:, 2],
        "l_knee": p[:, 4],
        "r_knee": p[:, 5],
        "l_ankle": p[:, 7],
        "r_ankle": p[:, 8],
        "l_toe": p[:, 10],
        "r_toe": p[:, 11],
        "l_heel": p[:, 7] - head_fwd * 0.04,
        "r_heel": p[:, 8] - head_fwd * 0.04,
        "l_shoulder": p[:, 16],
        "r_shoulder": p[:, 17],
        "neck": neck,
        "l_elbow": p[:, 18],
        "r_elbow": p[:, 19],
        "l_wrist": p[:, 20],
        "r_wrist": p[:, 21],
        "nose": nose,
        "l_eye": l_eye,
        "r_eye": r_eye,
        "l_ear": l_ear,
        "r_ear": r_ear,
        "l_hand_wrist": p[:, 20],
        "l_index_mcp": p[:, 20] + l_arm_dir * 0.08,
        "l_middle_mcp": p[:, 20] + l_arm_dir * 0.085,
        "l_little_mcp": p[:, 20] + l_arm_dir * 0.075,
        "r_hand_wrist": p[:, 21],
        "r_index_mcp": p[:, 21] + r_arm_dir * 0.08,
        "r_middle_mcp": p[:, 21] + r_arm_dir * 0.085,
        "r_little_mcp": p[:, 21] + r_arm_dir * 0.075,
    }
    joint_scores = {k: np.ones((t_len,), dtype=np.float64) for k in joints}
    zeros = np.zeros((t_len,), dtype=np.float64)
    return {
        "backend": "smpl_npz",
        "fps": fps,
        "native_fps": native_fps,
        "timestamps": timestamps,
        "joints": joints,
        "joint_scores": joint_scores,
        "l_curls": l_curls,
        "r_curls": r_curls,
        "l_splays": l_splays,
        "r_splays": r_splays,
        "l_thumb_opp": l_thumb_opp,
        "r_thumb_opp": r_thumb_opp,
        "l_hand_conf": l_hand_conf,
        "r_hand_conf": r_hand_conf,
        "face_exprs": {"blinkLeft": zeros, "blinkRight": zeros.copy(), "aa": zeros.copy(), "oh": zeros.copy()},
        "mpp": 1.0,
    }


# ---------------------------------------------------------------------------
# Stance-Foot Locking & Pelvis-Reach Solver (3A.2)
# ---------------------------------------------------------------------------

def solve_foot_locking(
    ankle_u: np.ndarray,
    fps: float,
    rest_ankle_y: float = REST_ANKLE_Y,
    vel_thresh_mps: float = 0.16,
    height_margin_m: float = 0.028,
    min_stance_frames: int = 3,
    blend_frames: int = 5,
) -> Tuple[np.ndarray, np.ndarray]:
    """
    Detects stance intervals via horizontal velocity + floor proximity, locks world XZ
    during stance to eliminate foot skating, smoothly blends stance/swing boundaries
    over `blend_frames` (default 5 frames), and strictly enforces ankle Y >= rest_ankle_y.
    """
    t_len = ankle_u.shape[0]
    out = ankle_u.copy()
    out[:, 1] = np.maximum(rest_ankle_y, out[:, 1])

    if t_len < 4:
        return out, np.ones(t_len, dtype=bool)

    dt = 1.0 / max(1.0, float(fps))
    vel_xz = np.linalg.norm(np.diff(out[:, [0, 2]], axis=0, prepend=out[0:1, [0, 2]]), axis=-1) / dt
    near_floor = out[:, 1] <= (rest_ankle_y + height_margin_m)
    raw_stance = (vel_xz <= vel_thresh_mps) & near_floor

    stance = raw_stance.copy()
    for i in range(1, t_len - 1):
        if not stance[i] and stance[i - 1] and stance[i + 1]:
            stance[i] = True

    segments = []
    i = 0
    while i < t_len:
        if stance[i]:
            j = i
            while j < t_len and stance[j]:
                j += 1
            if (j - i) >= min_stance_frames:
                segments.append((i, j))
            else:
                stance[i:j] = False
            i = j
        else:
            i += 1

    bf = max(1, int(blend_frames))
    for s0, s1 in segments:
        anchor_x = float(np.median(out[s0:s1, 0]))
        anchor_z = float(np.median(out[s0:s1, 2]))
        out[s0:s1, 0] = anchor_x
        out[s0:s1, 2] = anchor_z
        out[s0:s1, 1] = rest_ankle_y

        for k in range(1, bf + 1):
            w = _quintic(1.0 - k / float(bf + 1))
            if s0 - k >= 0 and not stance[s0 - k]:
                out[s0 - k, 0] = out[s0 - k, 0] * (1.0 - w) + anchor_x * w
                out[s0 - k, 2] = out[s0 - k, 2] * (1.0 - w) + anchor_z * w
            if s1 - 1 + k < t_len and not stance[s1 - 1 + k]:
                out[s1 - 1 + k, 0] = out[s1 - 1 + k, 0] * (1.0 - w) + anchor_x * w
                out[s1 - 1 + k, 2] = out[s1 - 1 + k, 2] * (1.0 - w) + anchor_z * w

    out[:, 1] = np.maximum(rest_ankle_y, out[:, 1])
    return out, stance


def _apply_loop_seam_to_ankles(
    ankle_u: np.ndarray,
    stance: np.ndarray,
    blend_frames: int,
) -> np.ndarray:
    """
    Keeps foot locks intact across the loop seam:
      - If both start and end are in stance and within 0.25m, pins the ending stance
        segment to frame 0's anchor so ankle[-1] == ankle[0] with zero foot slide.
      - Otherwise blends only non-stance frames near the end back to frame 0.
    """
    out = ankle_u.copy()
    t_len = out.shape[0]
    if t_len < 6:
        return out

    if bool(stance[0]) and bool(stance[-1]):
        dist_seam = float(np.linalg.norm(out[0, [0, 2]] - out[-1, [0, 2]]))
        if dist_seam <= 0.25:
            anchor = out[0].copy()
            anchor[1] = max(REST_ANKLE_Y, anchor[1])
            s_start = t_len - 1
            while s_start > 0 and stance[s_start - 1]:
                s_start -= 1
            out[s_start:] = anchor[None, :]
            return out

    k = min(blend_frames, t_len // 3)
    start_val = out[0].copy()
    for i in range(k):
        idx = t_len - k + i
        if stance[idx]:
            continue
        u = _quintic((i + 1) / float(k))
        out[idx] = out[idx] * (1.0 - u) + start_val * u
    if not stance[-1]:
        out[-1] = start_val
    out[:, 1] = np.maximum(REST_ANKLE_Y, out[:, 1])
    return out


def _run_pelvis_reach_pass(
    hips_u: np.ndarray,
    pelvis_right: np.ndarray,
    pelvis_up: np.ndarray,
    l_ankle_u: np.ndarray,
    r_ankle_u: np.ndarray,
    l_stance: np.ndarray,
    r_stance: np.ndarray,
    min_knee_bend_deg: float = 3.0,
) -> np.ndarray:
    """
    Lowers `hips_u[:, 1]` whenever needed so every stance foot is reachable from its
    hip socket with at least `min_knee_bend_deg` knee flexion.
    """
    out_hips = hips_u.copy()
    t_len = out_hips.shape[0]
    max_angle_rad = math.radians(180.0 - float(min_knee_bend_deg))
    max_leg_reach = math.sqrt(
        UPPER_LEG_LEN * UPPER_LEG_LEN
        + LOWER_LEG_LEN * LOWER_LEG_LEN
        - 2.0 * UPPER_LEG_LEN * LOWER_LEG_LEN * math.cos(max_angle_rad)
    )

    for t in range(t_len):
        p_r = pelvis_right[t]
        p_u = pelvis_up[t]
        y_cap = REST_HIPS_Y + 0.08
        for sign, ank, is_st in ((-1.0, l_ankle_u[t], bool(l_stance[t])), (1.0, r_ankle_u[t], bool(r_stance[t]))):
            if not is_st:
                continue
            sock = out_hips[t] + p_r * (sign * HIP_HALF_W) - p_u * HIP_SOCKET_DY
            horiz = math.hypot(float(sock[0] - ank[0]), float(sock[2] - ank[2]))
            if horiz >= max_leg_reach * 0.99:
                max_dy = 0.05
            else:
                max_dy = math.sqrt(max(0.0025, max_leg_reach * max_leg_reach - horiz * horiz))
            sock_off_y = float(p_r[1]) * (sign * HIP_HALF_W) - float(p_u[1]) * HIP_SOCKET_DY
            y_cap = min(y_cap, float(ank[1]) + max_dy - sock_off_y)
        out_hips[t, 1] = _clamp(float(out_hips[t, 1]), 0.45, max(0.50, y_cap))
    return out_hips


# ---------------------------------------------------------------------------
# Modular Solver Stages (3A.1 - 3A.6, 3B.6)
# ---------------------------------------------------------------------------

def _solve_body_frames(
    j: Dict[str, np.ndarray],
    fps: float,
    smooth_preset: str,
    butter_cutoff: Optional[float],
    use_one_euro: bool,
) -> Dict[str, np.ndarray]:
    """
    Computes independent 3D frames & Blender-space quaternions for pelvis, chest, and head,
    applies yaw-jump rejection (>90 deg/frame), and filters orientations as quaternions.
    """
    t_len = j["hips"].shape[0]
    world_up = np.array([0.0, 1.0, 0.0], dtype=np.float64)

    # 1. Pelvis frame: hip_right + pelvis_up estimated from hips/knees plane
    hip_right_raw = _normalize_hold_prev(j["r_hip"] - j["l_hip"], [1, 0, 0])
    v_l = j["l_hip"] - j["l_knee"]
    v_r = j["r_hip"] - j["r_knee"]
    wl = np.maximum(0.05, v_l[:, 1])
    wr = np.maximum(0.05, v_r[:, 1])
    u_l = _normalize_hold_prev(v_l, [0, 1, 0])
    u_r = _normalize_hold_prev(v_r, [0, 1, 0])
    pelvis_up_plane = _normalize_hold_prev(wl[:, None] * u_l + wr[:, None] * u_r, [0, 1, 0])
    # Gentle squat guard: if knees flex strongly forward (thigh tilts backward), attenuate backward pelvis pitch
    squat_w = np.clip((-pelvis_up_plane[:, 2] - 0.15) / 0.35, 0.0, 0.48)[:, None]
    pelvis_up_est = _normalize_hold_prev(pelvis_up_plane * (1.0 - squat_w) + world_up[None, :] * squat_w, [0, 1, 0])
    pelvis_fwd_raw = _normalize_hold_prev(np.cross(hip_right_raw, pelvis_up_est), [0, 0, 1])
    pelvis_up_ortho = _normalize_hold_prev(np.cross(pelvis_fwd_raw, hip_right_raw), [0, 1, 0])
    pelvis_right_ortho = _normalize_hold_prev(np.cross(pelvis_up_ortho, pelvis_fwd_raw), [1, 0, 0])
    q_pelvis_raw = _unity_basis_to_blender_quat(pelvis_right_ortho, pelvis_up_ortho, pelvis_fwd_raw)

    # 2. Chest frame: shoulder_right + neck/spine direction (hips -> mid_shoulder)
    sh_right_raw = _normalize_hold_prev(j["r_shoulder"] - j["l_shoulder"], [1, 0, 0])
    mid_sh = 0.5 * (j["l_shoulder"] + j["r_shoulder"])
    torso_axis = _normalize_hold_prev(mid_sh - j["hips"], [0, 1, 0])
    chest_fwd_raw = _normalize_hold_prev(np.cross(sh_right_raw, torso_axis), [0, 0, 1])
    chest_up_ortho = _normalize_hold_prev(np.cross(chest_fwd_raw, sh_right_raw), [0, 1, 0])
    chest_right_ortho = _normalize_hold_prev(np.cross(chest_up_ortho, chest_fwd_raw), [1, 0, 0])
    q_chest_raw = _unity_basis_to_blender_quat(chest_right_ortho, chest_up_ortho, chest_fwd_raw)

    # 3. Head frame: ears + eyes + nose (fixes nose_pitch double count)
    ear_vec = j["r_ear"] - j["l_ear"]
    eye_vec = j["r_eye"] - j["l_eye"]
    ear_len = np.linalg.norm(ear_vec, axis=-1, keepdims=True)
    eye_len = np.linalg.norm(eye_vec, axis=-1, keepdims=True)
    ear_u = _normalize_hold_prev(ear_vec, [1, 0, 0])
    eye_u = _normalize_hold_prev(eye_vec, [1, 0, 0])
    head_r_cand = np.where(
        (ear_len > 0.04) & (eye_len > 0.025),
        _normalize_hold_prev(0.65 * ear_u + 0.35 * eye_u, [1, 0, 0]),
        np.where(ear_len > 0.04, ear_u, np.where(eye_len > 0.025, eye_u, chest_right_ortho)),
    )
    head_center = 0.5 * (j["l_ear"] + j["r_ear"])
    nose_vec = j["nose"] - head_center
    nose_perp = nose_vec - head_r_cand * np.sum(nose_vec * head_r_cand, axis=-1, keepdims=True)
    nose_len = np.linalg.norm(nose_perp, axis=-1, keepdims=True)
    head_fwd_raw = np.where(
        nose_len > 0.02,
        _normalize_hold_prev(nose_perp, [0, 0, 1]),
        chest_fwd_raw,
    )
    # Guard monocular nose-Z inversion: nose cannot point backward out the skull when ears align with chest
    r_align = np.sum(head_r_cand * chest_right_ortho, axis=-1, keepdims=True)
    f_align = np.sum(head_fwd_raw * chest_fwd_raw, axis=-1, keepdims=True)
    nose_z_inverted = (r_align > 0.25) & (f_align < -0.15)
    head_fwd_raw = np.where(nose_z_inverted, chest_fwd_raw, head_fwd_raw)

    head_up_ortho = _normalize_hold_prev(np.cross(head_fwd_raw, head_r_cand), [0, 1, 0])
    up_inverted = np.sum(head_up_ortho * chest_up_ortho, axis=-1, keepdims=True) < 0.0
    head_fwd_raw = np.where(up_inverted, chest_fwd_raw, head_fwd_raw)
    head_r_cand = np.where(up_inverted, chest_right_ortho, head_r_cand)
    head_up_ortho = _normalize_hold_prev(np.cross(head_fwd_raw, head_r_cand), [0, 1, 0])
    head_right_ortho = _normalize_hold_prev(np.cross(head_up_ortho, head_fwd_raw), [1, 0, 0])
    q_head_raw = _unity_basis_to_blender_quat(head_right_ortho, head_up_ortho, head_fwd_raw)

    # 4. Yaw jump rejection (>90 deg/frame) + quaternion filtering
    q_pelvis_rej, rej_p = _reject_yaw_jumps(q_pelvis_raw, max_jump_deg=90.0)
    q_chest_rej, rej_c = _reject_yaw_jumps(q_chest_raw, max_jump_deg=90.0)
    q_head_rej, rej_h = _reject_yaw_jumps(q_head_raw, max_jump_deg=90.0)

    cfg = SMOOTH_PRESETS[smooth_preset]
    eff_cutoff = float(butter_cutoff) if butter_cutoff is not None else float(cfg["butter_cutoff"])
    ones_sc = np.ones((t_len, 4), dtype=np.float64)

    def _filter_quat(q_in: np.ndarray) -> np.ndarray:
        q_al = _align_quat_hemisphere(q_in)
        if smooth_preset == "raw":
            return q_al
        if use_one_euro:
            q_al = one_euro_filter_series(q_al, fps=fps)
        if eff_cutoff > 0.0:
            q_al = butterworth_zero_phase(q_al, fps=fps, cutoff_hz=eff_cutoff, order=2)
        sg_win = int(cfg["savgol_window"])
        if sg_win >= 5 and q_al.shape[0] >= sg_win:
            q_al = savgol_filter(q_al, window_length=sg_win, polyorder=3, axis=0)
        return _align_quat_hemisphere(q_al)

    q_pelvis_b = _filter_quat(q_pelvis_rej)
    q_chest_b = _filter_quat(q_chest_rej)
    q_head_b = _filter_quat(q_head_rej)

    # Derive diagnostic Eulers from filtered frames
    p_r, p_u, p_f = _blender_quat_to_unity_axes(q_pelvis_b)
    c_r, c_u, c_f = _blender_quat_to_unity_axes(q_chest_b)
    h_r, h_u, h_f = _blender_quat_to_unity_axes(q_head_b)

    hip_p, hip_y, hip_r = _compute_euler_from_axes(p_r, p_u)
    sh_p, sh_y, sh_r = _compute_euler_from_axes(c_r, c_u)
    hd_p, hd_y, hd_r = _compute_euler_from_axes(h_r, h_u)

    rel_torso_yaw = ((sh_y - hip_y + 180.0) % 360.0) - 180.0
    rel_torso_pitch = sh_p - hip_p
    rel_torso_roll = sh_r - hip_r

    rel_head_yaw = ((hd_y - sh_y + 180.0) % 360.0) - 180.0
    rel_head_pitch = hd_p - sh_p
    rel_head_roll = hd_r - sh_r

    return {
        "q_pelvis_b": q_pelvis_b,
        "q_chest_b": q_chest_b,
        "q_head_b": q_head_b,
        "pelvis_right_u": p_r,
        "pelvis_up_u": p_u,
        "pelvis_fwd_u": p_f,
        "chest_right_u": c_r,
        "chest_up_u": c_u,
        "chest_fwd_u": c_f,
        "hip_euler_deg": np.stack([hip_p, hip_y, hip_r], axis=-1),
        "torso_euler_deg": np.stack([rel_torso_pitch, rel_torso_yaw, rel_torso_roll], axis=-1),
        "head_euler_deg": np.stack([rel_head_pitch, rel_head_yaw, rel_head_roll], axis=-1),
        "yaw_jumps_rejected": int(rej_p + rej_c + rej_h),
    }


def _solve_limbs_and_ankles(
    j: Dict[str, np.ndarray],
    frames: Dict[str, np.ndarray],
    l_hand_conf: np.ndarray,
    r_hand_conf: np.ndarray,
    fps: float,
    loop: bool,
    max_root_xz: float,
    static_camera: bool,
) -> Dict[str, object]:
    """
    Computes measured limb unit directions, clavicle elevation from shoulder height
    relative to neck, rebuilt ankles with matching root clamp/offset, 5-frame foot locking,
    whole-clip cyclic `--loop` root drift distribution, and pelvis-reach clamping.
    """
    t_len = j["hips"].shape[0]
    p_right = frames["pelvis_right_u"]
    p_up = frames["pelvis_up_u"]
    p_fwd = frames["pelvis_fwd_u"]
    c_right = frames["chest_right_u"]
    c_up = frames["chest_up_u"]
    c_fwd = frames["chest_fwd_u"]

    # 1. Clavicle elevation from measured shoulder height relative to neck
    mid_sh = 0.5 * (j["l_shoulder"] + j["r_shoulder"])
    rest_sh_neck_dy = float(np.median(np.sum((mid_sh - j["neck"]) * c_up, axis=-1)))
    l_dy = np.sum((j["l_shoulder"] - j["neck"]) * c_up, axis=-1) - rest_sh_neck_dy
    r_dy = np.sum((j["r_shoulder"] - j["neck"]) * c_up, axis=-1) - rest_sh_neck_dy
    l_shoulder_lift_deg = np.clip(np.degrees(np.arctan2(l_dy, SHOULDER_HALF_W)), -6.0, 18.0)
    r_shoulder_lift_deg = np.clip(np.degrees(np.arctan2(r_dy, SHOULDER_HALF_W)), -6.0, 18.0)

    # 2. Measured unit limb directions (holding previous valid frame if degenerate)
    l_upper_arm_dir_u = _normalize_hold_prev(j["l_elbow"] - j["l_shoulder"], [-0.4, -0.85, 0.15])
    r_upper_arm_dir_u = _normalize_hold_prev(j["r_elbow"] - j["r_shoulder"], [0.4, -0.85, 0.15])
    l_forearm_dir_u = _normalize_hold_prev(j["l_wrist"] - j["l_elbow"], [-0.3, -0.8, 0.3])
    r_forearm_dir_u = _normalize_hold_prev(j["r_wrist"] - j["r_elbow"], [0.3, -0.8, 0.3])

    l_thigh_dir_u = _normalize_hold_prev(j["l_knee"] - j["l_hip"], [0, -1, 0])
    r_thigh_dir_u = _normalize_hold_prev(j["r_knee"] - j["r_hip"], [0, -1, 0])
    l_shin_dir_u = _normalize_hold_prev(j["l_ankle"] - j["l_knee"], [0, -1, 0])
    r_shin_dir_u = _normalize_hold_prev(j["r_ankle"] - j["r_knee"], [0, -1, 0])

    # 3. Root XZ centering on frame 0 + root clamp (applied identically to hips and rebuilt ankles)
    hips_u = j["hips"].copy()
    if static_camera:
        recenter_dx = float(hips_u[0, 0])
        recenter_dz = float(hips_u[0, 2]) - REST_HIP_Z
        hips_u[:, 0] -= recenter_dx
        hips_u[:, 2] -= recenter_dz
        hips_u[:, 0] = np.clip(hips_u[:, 0], -max_root_xz, max_root_xz)
        hips_u[:, 2] = np.clip(hips_u[:, 2] - REST_HIP_Z, -max_root_xz, max_root_xz) + REST_HIP_Z
    else:
        hips_u[:, 0] = 0.0
        hips_u[:, 2] = REST_HIP_Z

    if loop and t_len >= 2:
        delta_hips = hips_u[-1] - hips_u[0]
        ramp = np.linspace(0.0, 1.0, t_len)[:, None]
        hips_u = hips_u - ramp * delta_hips[None, :]
        hips_u[-1] = hips_u[0]

    # 4. Rebuild each ankle as hip_socket + normalized thigh/shin * Miyuki's lengths
    l_hip_sock = hips_u - p_right * HIP_HALF_W - p_up * HIP_SOCKET_DY
    r_hip_sock = hips_u + p_right * HIP_HALF_W - p_up * HIP_SOCKET_DY
    l_ankle_rebuilt = l_hip_sock + l_thigh_dir_u * UPPER_LEG_LEN + l_shin_dir_u * LOWER_LEG_LEN
    r_ankle_rebuilt = r_hip_sock + r_thigh_dir_u * UPPER_LEG_LEN + r_shin_dir_u * LOWER_LEG_LEN

    # 5. Stance-foot locking with 5-frame boundary blend
    l_ankle_u, l_stance = solve_foot_locking(l_ankle_rebuilt, fps=fps, rest_ankle_y=REST_ANKLE_Y, blend_frames=5)
    r_ankle_u, r_stance = solve_foot_locking(r_ankle_rebuilt, fps=fps, rest_ankle_y=REST_ANKLE_Y, blend_frames=5)

    loop_blend_frames = 0
    if loop and t_len >= 6:
        loop_blend_frames = min(12, max(4, t_len // 10))
        l_ankle_u = _apply_loop_seam_to_ankles(l_ankle_u, l_stance, loop_blend_frames)
        r_ankle_u = _apply_loop_seam_to_ankles(r_ankle_u, r_stance, loop_blend_frames)

    # 6. Pelvis-reach pass: lower hips until stance feet are reachable with >= 3 deg knee bend
    hips_u = _run_pelvis_reach_pass(
        hips_u, p_right, p_up, l_ankle_u, r_ankle_u, l_stance, r_stance, min_knee_bend_deg=3.0
    )

    if loop and t_len >= 2:
        dy_seam = float(hips_u[-1, 1] - hips_u[0, 1])
        if abs(dy_seam) > 1e-6:
            ramp_1d = np.linspace(0.0, 1.0, t_len)
            if dy_seam > 0.0:
                hips_u[:, 1] -= ramp_1d * dy_seam
                hips_u[-1, 1] = hips_u[0, 1]
            else:
                hips_u[:, 1] -= (1.0 - ramp_1d) * (-dy_seam)
                hips_u[0, 1] = hips_u[-1, 1]
            hips_u[:, 1] = np.clip(hips_u[:, 1], 0.45, REST_HIPS_Y + 0.08)

    hips_offset_u = np.stack([
        hips_u[:, 0],
        hips_u[:, 1] - REST_HIPS_Y,
        hips_u[:, 2] - REST_HIP_Z,
    ], axis=-1)

    # 7. Hand frames, elbow/knee poles, foot forward & toe pitch
    l_wrist_u = np.zeros_like(hips_u)
    r_wrist_u = np.zeros_like(hips_u)
    l_elbow_pole_u = np.zeros_like(hips_u)
    r_elbow_pole_u = np.zeros_like(hips_u)
    l_palm_u = np.zeros_like(hips_u)
    r_palm_u = np.zeros_like(hips_u)
    l_finger_u = np.zeros_like(hips_u)
    r_finger_u = np.zeros_like(hips_u)
    l_knee_pole_u = np.zeros_like(hips_u)
    r_knee_pole_u = np.zeros_like(hips_u)
    l_foot_dir_u = np.zeros_like(hips_u)
    r_foot_dir_u = np.zeros_like(hips_u)
    l_toe_pitch_deg = np.zeros(t_len, dtype=np.float64)
    r_toe_pitch_deg = np.zeros(t_len, dtype=np.float64)

    for t in range(t_len):
        sh_r_d = c_right[t]
        sh_f_d = c_fwd[t]
        mid_sh_m = hips_u[t] + c_up[t] * TORSO_LEN

        for is_right, d_up, d_lo, h_wr, h_idx, h_mid, h_lit, h_conf, out_wr, out_pole, out_palm, out_fing in (
            (False, l_upper_arm_dir_u[t], l_forearm_dir_u[t],
             j["l_hand_wrist"][t], j["l_index_mcp"][t], j["l_middle_mcp"][t], j["l_little_mcp"][t], l_hand_conf[t],
             l_wrist_u, l_elbow_pole_u, l_palm_u, l_finger_u),
            (True, r_upper_arm_dir_u[t], r_forearm_dir_u[t],
             j["r_hand_wrist"][t], j["r_index_mcp"][t], j["r_middle_mcp"][t], j["r_little_mcp"][t], r_hand_conf[t],
             r_wrist_u, r_elbow_pole_u, r_palm_u, r_finger_u),
        ):
            sign = 1.0 if is_right else -1.0
            sh_m = mid_sh_m + sh_r_d * (sign * SHOULDER_HALF_W)
            el_m = sh_m + d_up * UPPER_ARM_LEN
            wr_m = el_m + d_lo * LOWER_ARM_LEN
            out_wr[t] = wr_m

            mid_sw = 0.5 * (sh_m + wr_m)
            meas_pole = el_m - mid_sw
            anat_pole = sh_r_d * (sign * 0.28) + np.array([0.0, -0.22, 0.0]) - sh_f_d * 0.22
            if np.linalg.norm(meas_pole) > 0.045:
                pole_dir = _normalize(meas_pole / np.linalg.norm(meas_pole) * 0.72 + _normalize(anat_pole) * 0.28)
            else:
                pole_dir = _normalize(anat_pole)
            out_pole[t] = mid_sw + pole_dir * 0.35

            fallback_fing = d_lo.copy()
            fallback_palm = _normalize(np.cross(fallback_fing, sh_f_d * sign))
            if np.linalg.norm(fallback_palm) < 0.5:
                fallback_palm = np.array([0.0, -1.0, 0.0])

            raw_fing = _normalize(h_mid - h_wr)
            across = _normalize(h_idx - h_lit)
            raw_palm = _normalize(np.cross(raw_fing, across) * sign)
            w_h = _clamp((float(h_conf) - 0.38) / 0.32, 0.0, 0.85)
            if np.linalg.norm(raw_fing) < 0.5 or np.linalg.norm(raw_palm) < 0.5:
                w_h = 0.0
            fing_final = _normalize(fallback_fing * (1.0 - w_h) + raw_fing * w_h)
            palm_final = _normalize(fallback_palm * (1.0 - w_h) + raw_palm * w_h)
            palm_final = _normalize(palm_final - fing_final * float(np.dot(palm_final, fing_final)))
            if np.linalg.norm(palm_final) < 0.5:
                palm_final = fallback_palm
            out_fing[t] = fing_final
            out_palm[t] = palm_final

        h_fwd = np.array([p_fwd[t, 0], 0.0, p_fwd[t, 2]], dtype=np.float64)
        h_fwd = _normalize(h_fwd) if np.linalg.norm(h_fwd) > 1e-4 else np.array([0.0, 0.0, 1.0])
        h_right = np.array([p_right[t, 0], 0.0, p_right[t, 2]], dtype=np.float64)
        h_right = _normalize(h_right) if np.linalg.norm(h_right) > 1e-4 else np.array([1.0, 0.0, 0.0])

        for sign, hip_r, kn_r, ank_r, ank_m, toe_r, heel_r, is_st, out_kpole, out_ffwd, out_tpitch in (
            (-1.0, j["l_hip"][t], j["l_knee"][t], j["l_ankle"][t], l_ankle_u[t], j["l_toe"][t], j["l_heel"][t], l_stance[t],
             l_knee_pole_u, l_foot_dir_u, l_toe_pitch_deg),
            (1.0, j["r_hip"][t], j["r_knee"][t], j["r_ankle"][t], r_ankle_u[t], j["r_toe"][t], j["r_heel"][t], r_stance[t],
             r_knee_pole_u, r_foot_dir_u, r_toe_pitch_deg),
        ):
            hip_m = hips_u[t] + h_right * (sign * HIP_HALF_W)
            mid_leg = 0.5 * (hip_m + ank_m)
            meas_k = kn_r - 0.5 * (hip_r + ank_r)
            meas_k_horiz = np.array([meas_k[0], 0.0, meas_k[2]], dtype=np.float64)
            if float(np.dot(meas_k_horiz, h_fwd)) > 0.02 and np.linalg.norm(meas_k_horiz) > 0.03:
                kp_dir = _normalize(_normalize(meas_k_horiz) * 0.45 + h_fwd * 0.55)
            else:
                kp_dir = _normalize(h_fwd + h_right * (sign * 0.08))
            out_kpole[t] = mid_leg + kp_dir * 0.42

            toe_vec = np.array([toe_r[0] - heel_r[0], 0.0, toe_r[2] - heel_r[2]], dtype=np.float64)
            default_fwd = _normalize(h_fwd + h_right * (sign * 0.12))
            if np.linalg.norm(toe_vec) > 0.06 and float(np.dot(_normalize(toe_vec), h_fwd)) > 0.25:
                out_ffwd[t] = _normalize(_normalize(toe_vec) * 0.5 + default_fwd * 0.5)
            else:
                out_ffwd[t] = default_fwd

            lift = max(0.0, float(ank_m[1] - REST_ANKLE_Y))
            out_tpitch[t] = 0.0 if is_st else min(22.0, lift * 220.0)

    return {
        "hips_u": hips_u,
        "hips_offset_u": hips_offset_u,
        "l_shoulder_lift_deg": l_shoulder_lift_deg,
        "r_shoulder_lift_deg": r_shoulder_lift_deg,
        "l_upper_arm_dir_u": l_upper_arm_dir_u,
        "r_upper_arm_dir_u": r_upper_arm_dir_u,
        "l_forearm_dir_u": l_forearm_dir_u,
        "r_forearm_dir_u": r_forearm_dir_u,
        "l_thigh_dir_u": l_thigh_dir_u,
        "r_thigh_dir_u": r_thigh_dir_u,
        "l_shin_dir_u": l_shin_dir_u,
        "r_shin_dir_u": r_shin_dir_u,
        "l_ankle_u": l_ankle_u,
        "r_ankle_u": r_ankle_u,
        "l_stance": l_stance,
        "r_stance": r_stance,
        "l_knee_pole_u": l_knee_pole_u,
        "r_knee_pole_u": r_knee_pole_u,
        "l_foot_fwd_u": _normalize_hold_prev(l_foot_dir_u, [0, 0, 1]),
        "r_foot_fwd_u": _normalize_hold_prev(r_foot_dir_u, [0, 0, 1]),
        "l_toe_pitch_deg": l_toe_pitch_deg,
        "r_toe_pitch_deg": r_toe_pitch_deg,
        "l_wrist_u": l_wrist_u,
        "r_wrist_u": r_wrist_u,
        "l_elbow_pole_u": l_elbow_pole_u,
        "r_elbow_pole_u": r_elbow_pole_u,
        "l_palm_u": _normalize_hold_prev(l_palm_u, [0, -1, 0]),
        "r_palm_u": _normalize_hold_prev(r_palm_u, [0, -1, 0]),
        "l_finger_u": _normalize_hold_prev(l_finger_u, [-1, 0, 0]),
        "r_finger_u": _normalize_hold_prev(r_finger_u, [1, 0, 0]),
        "loop_blend_frames": loop_blend_frames,
    }


def _resample_solved_dict(
    solved: Dict[str, np.ndarray],
    src_timestamps: np.ndarray,
    target_fps: float,
    speed: float = 1.0,
) -> Tuple[Dict[str, np.ndarray], int]:
    """
    Resamples solved pose arrays in pose space using real timestamps (`lerp` positions/scalars,
    `slerp` orientations, renormalized unit directions) to `target_fps` with optional `--speed`.
    """
    t_src = np.asarray(src_timestamps, dtype=np.float64)
    if len(t_src) < 2:
        return solved, len(t_src)
    dur_src = max(1e-4, float(t_src[-1] - t_src[0]))
    t_rel = t_src - t_src[0]
    spd = max(0.05, float(speed))
    dur_out = dur_src / spd
    n_out = max(2, int(round(dur_out * float(target_fps))) + 1)
    t_query = np.linspace(0.0, dur_src, n_out)

    quat_keys = {"q_pelvis_b", "q_chest_b", "q_head_b"}
    dir_keys = {
        "l_upper_arm_dir_u", "r_upper_arm_dir_u", "l_forearm_dir_u", "r_forearm_dir_u",
        "l_thigh_dir_u", "r_thigh_dir_u", "l_shin_dir_u", "r_shin_dir_u",
        "l_foot_fwd_u", "r_foot_fwd_u", "l_palm_u", "r_palm_u", "l_finger_u", "r_finger_u",
    }
    bool_keys = {"l_stance", "r_stance"}

    out: Dict[str, np.ndarray] = {}
    for k, arr in solved.items():
        if k in quat_keys:
            out[k] = _slerp_series(arr, t_rel, t_query)
        elif k in bool_keys:
            idx = np.clip(np.round(np.interp(t_query, t_rel, np.arange(len(t_rel)))).astype(int), 0, len(t_rel) - 1)
            out[k] = arr[idx].astype(bool)
        elif arr.ndim == 1:
            out[k] = np.interp(t_query, t_rel, arr.astype(np.float64))
        elif arr.ndim == 2:
            cols = [np.interp(t_query, t_rel, arr[:, c].astype(np.float64)) for c in range(arr.shape[1])]
            mat = np.stack(cols, axis=-1)
            if k in dir_keys:
                mat = _normalize_hold_prev(mat)
            out[k] = mat
        else:
            out[k] = arr
    out["l_ankle_u"][:, 1] = np.maximum(REST_ANKLE_Y, out["l_ankle_u"][:, 1])
    out["r_ankle_u"][:, 1] = np.maximum(REST_ANKLE_Y, out["r_ankle_u"][:, 1])
    return out, n_out


def _apply_mirror_to_solved(solved: Dict[str, np.ndarray]) -> Dict[str, np.ndarray]:
    """Mirrors motion left <-> right across the sagittal plane (`X_u -> -X_u`)."""
    out = {k: v.copy() for k, v in solved.items()}

    def _mirror_vec_x(v: np.ndarray) -> np.ndarray:
        r = v.copy()
        r[..., 0] = -r[..., 0]
        return r

    def _mirror_quat_b(q: np.ndarray) -> np.ndarray:
        r = q.copy()
        r[..., 2] = -r[..., 2]
        r[..., 3] = -r[..., 3]
        return _align_quat_hemisphere(r)

    def _mirror_euler_deg(e: np.ndarray) -> np.ndarray:
        r = e.copy()
        r[..., 1] = -r[..., 1]
        r[..., 2] = -r[..., 2]
        return r

    out["hips_offset_u"] = _mirror_vec_x(out["hips_offset_u"])
    for qk in ("q_pelvis_b", "q_chest_b", "q_head_b"):
        out[qk] = _mirror_quat_b(out[qk])
    for ek in ("hip_euler_deg", "torso_euler_deg", "head_euler_deg"):
        out[ek] = _mirror_euler_deg(out[ek])

    vec_pairs = [
        ("l_upper_arm_dir_u", "r_upper_arm_dir_u"),
        ("l_forearm_dir_u", "r_forearm_dir_u"),
        ("l_thigh_dir_u", "r_thigh_dir_u"),
        ("l_shin_dir_u", "r_shin_dir_u"),
        ("l_ankle_u", "r_ankle_u"),
        ("l_knee_pole_u", "r_knee_pole_u"),
        ("l_foot_fwd_u", "r_foot_fwd_u"),
        ("l_wrist_u", "r_wrist_u"),
        ("l_elbow_pole_u", "r_elbow_pole_u"),
        ("l_palm_u", "r_palm_u"),
        ("l_finger_u", "r_finger_u"),
    ]
    for kl, kr in vec_pairs:
        vl, vr = out[kl].copy(), out[kr].copy()
        out[kl] = _mirror_vec_x(vr)
        out[kr] = _mirror_vec_x(vl)

    scalar_pairs = [
        ("l_stance", "r_stance"),
        ("l_toe_pitch_deg", "r_toe_pitch_deg"),
        ("l_shoulder_lift_deg", "r_shoulder_lift_deg"),
        ("l_curls", "r_curls"),
        ("l_splays", "r_splays"),
        ("l_thumb_opp", "r_thumb_opp"),
        ("expr_blink_left", "expr_blink_right"),
    ]
    for kl, kr in scalar_pairs:
        vl, vr = out[kl].copy(), out[kr].copy()
        out[kl] = vr
        out[kr] = vl

    return out


def _blend_loop_array(arr: np.ndarray, blend_frames: int) -> np.ndarray:
    t_len = arr.shape[0]
    if t_len < 6 or blend_frames < 2:
        return arr.copy()
    k = min(blend_frames, t_len // 3)
    out = arr.copy()
    start_val = out[0].copy()
    for i in range(k):
        u = _quintic((i + 1) / float(k))
        idx = t_len - k + i
        out[idx] = out[idx] * (1.0 - u) + start_val * u
    out[-1] = start_val
    return out


def _blend_loop_quat_array(q_arr: np.ndarray, blend_frames: int) -> np.ndarray:
    t_len = q_arr.shape[0]
    if t_len < 6 or blend_frames < 2:
        return q_arr.copy()
    k = min(blend_frames, t_len // 3)
    out = _align_quat_hemisphere(q_arr).copy()
    start_q = out[0].copy()
    for i in range(k):
        u = _quintic((i + 1) / float(k))
        idx = t_len - k + i
        out[idx] = _slerp_pair(out[idx], start_q, u)
    out[-1] = start_q
    return _align_quat_hemisphere(out)


def _apply_loop_seam_pose(solved: Dict[str, np.ndarray], blend_frames: int) -> Dict[str, np.ndarray]:
    if blend_frames < 2:
        return solved
    out = dict(solved)
    for qk in ("q_pelvis_b", "q_chest_b", "q_head_b"):
        out[qk] = _blend_loop_quat_array(out[qk], blend_frames)
    for ek in ("hip_euler_deg", "torso_euler_deg", "head_euler_deg"):
        if ek == "hip_euler_deg":
            # Blend yaw mod 360 if needed
            e = out[ek].copy()
            e[:, 0] = _blend_loop_array(e[:, 0], blend_frames)
            e[:, 2] = _blend_loop_array(e[:, 2], blend_frames)
            turns = round((e[-1, 1] - e[0, 1]) / 360.0)
            target_end = e[0, 1] + turns * 360.0
            k = min(blend_frames, e.shape[0] // 3)
            for i in range(k):
                u = _quintic((i + 1) / float(k))
                idx = e.shape[0] - k + i
                e[idx, 1] = e[idx, 1] * (1.0 - u) + target_end * u
            e[-1, 1] = target_end
            out[ek] = e
        else:
            out[ek] = _blend_loop_array(out[ek], blend_frames)

    for dk in (
        "l_upper_arm_dir_u", "r_upper_arm_dir_u", "l_forearm_dir_u", "r_forearm_dir_u",
        "l_thigh_dir_u", "r_thigh_dir_u", "l_shin_dir_u", "r_shin_dir_u",
        "l_foot_fwd_u", "r_foot_fwd_u", "l_palm_u", "r_palm_u", "l_finger_u", "r_finger_u",
    ):
        out[dk] = _normalize_hold_prev(_blend_loop_array(out[dk], blend_frames))

    for ak in (
        "l_shoulder_lift_deg", "r_shoulder_lift_deg",
        "l_knee_pole_u", "r_knee_pole_u", "l_toe_pitch_deg", "r_toe_pitch_deg",
        "l_wrist_u", "r_wrist_u", "l_elbow_pole_u", "r_elbow_pole_u",
        "l_curls", "r_curls", "l_splays", "r_splays", "l_thumb_opp", "r_thumb_opp",
        "expr_blink_left", "expr_blink_right", "expr_aa", "expr_oh",
    ):
        out[ak] = _blend_loop_array(out[ak], blend_frames)

    h_off = out["hips_offset_u"].copy()
    h_off[:, 0] = _blend_loop_array(h_off[:, 0], blend_frames)
    h_off[:, 2] = _blend_loop_array(h_off[:, 2], blend_frames)
    dy_off = float(h_off[-1, 1] - h_off[0, 1])
    if abs(dy_off) > 1e-6:
        k = min(blend_frames, h_off.shape[0] // 3)
        if dy_off > 0.0:
            for i in range(k):
                u = _quintic((i + 1) / float(k))
                idx = h_off.shape[0] - k + i
                h_off[idx, 1] = h_off[idx, 1] * (1.0 - u) + h_off[0, 1] * u
            h_off[-1, 1] = h_off[0, 1]
        else:
            for i in range(k):
                u = _quintic(1.0 - i / float(k))
                h_off[i, 1] = h_off[i, 1] * (1.0 - u) + h_off[-1, 1] * u
            h_off[0, 1] = h_off[-1, 1]
    out["hips_offset_u"] = h_off

    if "l_stance" in out and "r_stance" in out:
        out["l_ankle_u"] = _apply_loop_seam_to_ankles(out["l_ankle_u"], out["l_stance"], blend_frames)
        out["r_ankle_u"] = _apply_loop_seam_to_ankles(out["r_ankle_u"], out["r_stance"], blend_frames)
    return out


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
) -> dict:
    if not input_npz.exists():
        raise FileNotFoundError(f"Input pose file not found: {input_npz}")
    if speed <= 0.0:
        raise ValueError(f"--speed must be positive, got {speed}")

    if static_camera:
        print("[mocap-solve] Note: --static-camera is enabled; panning or zooming cameras turn into root sliding.")

    if backend == "rtmw3d":
        canon = _load_rtmw3d_canonical(input_npz)
    elif backend == "smpl_npz":
        canon = _load_smpl_canonical(input_npz)
    else:
        raise ValueError(f"Unsupported backend '{backend}' (expected rtmw3d or smpl_npz).")

    native_fps = float(canon.get("native_fps", canon["fps"]))
    out_fps = float(target_fps) if target_fps > 0.0 else float(canon["fps"])
    timestamps = np.asarray(canon["timestamps"], dtype=np.float64)

    joints_raw: Dict[str, np.ndarray] = canon["joints"]
    joint_scores_raw: Dict[str, np.ndarray] = canon["joint_scores"]
    t_len = joints_raw["hips"].shape[0]
    if t_len < 2:
        raise ValueError(f"Need at least 2 frames to solve motion (got {t_len}).")

    # 1. Detect & recover L/R label swaps before temporal filtering (keeping hand features synced)
    lr_swap_masks: Dict[str, np.ndarray] = {}
    joints_unswapped, scores_unswapped, lr_swaps_fixed = detect_and_fix_lr_swaps(
        joints_raw, joint_scores_raw, swap_masks_out=lr_swap_masks
    )

    l_hand_conf_raw = canon["l_hand_conf"].copy()
    r_hand_conf_raw = canon["r_hand_conf"].copy()
    l_curls_raw = canon["l_curls"].copy()
    r_curls_raw = canon["r_curls"].copy()
    l_splays_raw = canon["l_splays"].copy()
    r_splays_raw = canon["r_splays"].copy()
    l_thumb_opp_raw = canon["l_thumb_opp"].copy()
    r_thumb_opp_raw = canon["r_thumb_opp"].copy()
    wrist_mask = lr_swap_masks.get("wrist")
    if wrist_mask is not None and bool(np.any(wrist_mask)):
        for l_arr, r_arr in (
            (l_hand_conf_raw, r_hand_conf_raw),
            (l_curls_raw, r_curls_raw),
            (l_splays_raw, r_splays_raw),
            (l_thumb_opp_raw, r_thumb_opp_raw),
        ):
            tmp_h = l_arr[wrist_mask].copy()
            l_arr[wrist_mask] = r_arr[wrist_mask]
            r_arr[wrist_mask] = tmp_h

    # 2. Confidence-gated Hampel + confidence-weighted zero-phase smoothing
    j_names = sorted(joints_unswapped.keys())
    j_stack = np.stack([joints_unswapped[n] for n in j_names], axis=1)
    s_stack = np.stack([scores_unswapped[n] for n in j_names], axis=1)
    j_smooth, hampel_outliers = smooth_confidence_series(
        j_stack, s_stack, fps=native_fps, smooth_preset=smooth,
        butter_cutoff=butter_cutoff, use_one_euro=use_one_euro,
    )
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
    if no_face:
        zeros = np.zeros((t_len,), dtype=np.float64)
        expr_bl, expr_br, expr_aa, expr_oh = zeros, zeros.copy(), zeros.copy(), zeros.copy()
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

    # 3. Body frames (pelvis, chest, head quaternions) + limb directions + ankles + pelvis-reach
    frames = _solve_body_frames(j, fps=native_fps, smooth_preset=smooth, butter_cutoff=butter_cutoff, use_one_euro=use_one_euro)
    limbs = _solve_limbs_and_ankles(
        j, frames, l_hand_conf_raw, r_hand_conf_raw,
        fps=native_fps, loop=loop, max_root_xz=max_root_xz, static_camera=static_camera,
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
    }

    # 4. Pose-space resampling to out_fps / speed when timestamps differ or speed != 1.0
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
    }
    for k, v in solved.items():
        if v.dtype == bool:
            save_payload[k] = v.astype(bool)
        else:
            save_payload[k] = v.astype(np.float32)
    np.savez_compressed(output_npz, **save_payload)

    min_ankle_y = float(min(np.min(solved["l_ankle_u"][:, 1]), np.min(solved["r_ankle_u"][:, 1])))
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
        "static_camera": bool(static_camera),
        "frame_count": int(t_out),
        "duration_seconds": round((t_out - 1) / max(1e-3, out_fps), 4),
        "loop": bool(loop),
        "loop_blend_frames": int(loop_bf),
        "lr_swaps_fixed": int(lr_swaps_fixed),
        "yaw_jumps_rejected": int(frames["yaw_jumps_rejected"]),
        "hampel_outliers_replaced": int(hampel_outliers),
        "min_ankle_y_m": round(min_ankle_y, 4),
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
        f"[mocap-solve] Saved {output_npz.name} (frames={t_out}, fps={out_fps:.2f}, smooth={smooth}, "
        f"lr_fixes={lr_swaps_fixed}, yaw_rej={frames['yaw_jumps_rejected']}, hampel={hampel_outliers}, "
        f"min_ankle_y={min_ankle_y:.4f}m, loop={loop})"
    )
    return summary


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
    parser.add_argument("--static-camera", action=argparse.BooleanOptionalAction, default=True, help="Assume static camera (warns on panning root drift).")
    parser.add_argument("--max-root-xz", type=float, default=0.85, help="Max horizontal hips excursion (meters).")
    args = parser.parse_args()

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
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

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
import wave
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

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


def _slerp_unit_vec_pair(
    va: np.ndarray,
    vb: np.ndarray,
    u: float,
    fallback_axis: Sequence[float] = (0.0, 1.0, 0.0),
) -> np.ndarray:
    """Spherical linear interpolation between two 3D unit vectors with antipodal fallback."""
    t = _clamp(float(u), 0.0, 1.0)
    a = _normalize(np.asarray(va, dtype=np.float64))
    b = _normalize(np.asarray(vb, dtype=np.float64))
    na = float(np.linalg.norm(a))
    nb = float(np.linalg.norm(b))
    if na < 1e-6 and nb < 1e-6:
        return np.array([0.0, 0.0, 1.0], dtype=np.float64)
    if na < 1e-6:
        return b
    if nb < 1e-6:
        return a

    dot = _clamp(float(np.dot(a, b)), -1.0, 1.0)
    if dot > 0.9995:
        return _normalize(a * (1.0 - t) + b * t)
    if dot < -0.9995:
        # Antipodal vectors: rotate smoothly around an orthogonal axis (default +Y) instead of passing through zero
        fb = np.asarray(fallback_axis, dtype=np.float64)
        axis = np.cross(fb, a)
        if float(np.linalg.norm(axis)) < 1e-4:
            alt = np.array([1.0, 0.0, 0.0], dtype=np.float64) if abs(a[0]) < 0.8 else np.array([0.0, 0.0, 1.0], dtype=np.float64)
            axis = np.cross(alt, a)
        axis = _normalize(axis)
        angle = math.pi * t
        c, s = math.cos(angle), math.sin(angle)
        return _normalize(a * c + np.cross(axis, a) * s + axis * float(np.dot(axis, a)) * (1.0 - c))

    theta = math.acos(dot)
    sin_t = math.sin(theta)
    s0 = math.sin((1.0 - t) * theta) / sin_t
    s1 = math.sin(t * theta) / sin_t
    return _normalize(s0 * a + s1 * b)


def _quat_log(q: np.ndarray) -> np.ndarray:
    """Logarithm of unit quaternion(s) `(..., 4)` -> pure vector `(..., 3)`."""
    qn = _quat_norm(q)
    sign = np.where(qn[..., :1] < 0.0, -1.0, 1.0)
    qn = qn * sign
    v = qn[..., 1:]
    v_norm = np.linalg.norm(v, axis=-1, keepdims=True)
    w = np.clip(qn[..., :1], -1.0, 1.0)
    theta = np.arctan2(v_norm, w)
    small = v_norm < 1e-8
    scale = np.where(small, 1.0, theta / np.where(small, 1.0, v_norm))
    return v * scale


def _quat_exp(v: np.ndarray) -> np.ndarray:
    """Exponential of pure quaternion vector(s) `(..., 3)` -> unit quaternion `(..., 4)`."""
    theta = np.linalg.norm(v, axis=-1, keepdims=True)
    small = theta < 1e-7
    scale = np.where(small, 1.0 - (theta * theta) / 6.0, np.sin(theta) / np.where(small, 1.0, theta))
    return _quat_norm(np.concatenate([np.cos(theta), v * scale], axis=-1))


def _quat_from_rotvec(rotvec: np.ndarray) -> np.ndarray:
    return _quat_exp(0.5 * np.asarray(rotvec, dtype=np.float64))


def _quat_to_rotvec(q: np.ndarray) -> np.ndarray:
    return 2.0 * _quat_log(q)


def _gaussian_smooth_1d(arr: np.ndarray, sigma_frames: float) -> np.ndarray:
    """Zero-phase edge-padded Gaussian smoothing along axis 0 (pure NumPy)."""
    t_len = arr.shape[0]
    if sigma_frames <= 1e-4 or t_len < 3:
        return arr.astype(np.float64).copy()
    radius = max(1, int(math.ceil(3.0 * sigma_frames)))
    x = np.arange(-radius, radius + 1, dtype=np.float64)
    k = np.exp(-0.5 * (x / sigma_frames) ** 2)
    k /= np.sum(k)
    flat = arr.astype(np.float64).reshape(t_len, -1)
    padded = np.pad(flat, ((radius, radius), (0, 0)), mode="edge")
    out = np.empty_like(flat)
    for c in range(flat.shape[1]):
        out[:, c] = np.convolve(padded[:, c], k, mode="valid")
    return out.reshape(arr.shape)


def _monotone_hermite_1d(t_src: np.ndarray, y_src: np.ndarray, t_query: np.ndarray) -> np.ndarray:
    """Fritsch-Carlson C1 monotone cubic Hermite interpolation (zero overshoot, matches MotionSplineMath)."""
    n = len(t_src)
    if n < 3:
        return np.interp(t_query, t_src, y_src)
    h = np.maximum(1e-7, np.diff(t_src))
    sec = np.diff(y_src) / h
    m = np.zeros(n, dtype=np.float64)
    m[0] = sec[0]
    m[-1] = sec[-1]
    for i in range(1, n - 1):
        s0, s1 = sec[i - 1], sec[i]
        if s0 * s1 <= 0.0:
            m[i] = 0.0
        else:
            w1 = 2.0 * h[i] + h[i - 1]
            w2 = h[i] + 2.0 * h[i - 1]
            m[i] = (w1 + w2) / (w1 / s0 + w2 / s1)

    out = np.empty(len(t_query), dtype=np.float64)
    for idx, tq in enumerate(t_query):
        if tq <= t_src[0]:
            out[idx] = y_src[0]
            continue
        if tq >= t_src[-1]:
            out[idx] = y_src[-1]
            continue
        hi = int(np.searchsorted(t_src, tq, side="right"))
        lo = max(0, min(n - 2, hi - 1))
        hi = lo + 1
        span = max(1e-7, float(t_src[hi] - t_src[lo]))
        u = float(tq - t_src[lo]) / span
        u2 = u * u
        u3 = u2 * u
        h00 = 2.0 * u3 - 3.0 * u2 + 1.0
        h10 = u3 - 2.0 * u2 + u
        h01 = -2.0 * u3 + 3.0 * u2
        h11 = u3 - u2
        out[idx] = h00 * y_src[lo] + h10 * span * m[lo] + h01 * y_src[hi] + h11 * span * m[hi]
    return out


def _squad_series(q_seq: np.ndarray, t_src: np.ndarray, t_query: np.ndarray) -> np.ndarray:
    """C1 Shoemake Cubic Squad quaternion resampling matching Unity MotionSplineMath."""
    q_al = _align_quat_hemisphere(q_seq)
    n = len(t_src)
    if n < 3:
        return _slerp_series(q_al, t_src, t_query)

    # Precompute inner quadrangle control points s[i]
    s_ctrl = np.empty_like(q_al)
    for i in range(n):
        qi = q_al[i]
        qp = q_al[max(0, i - 1)]
        qn = q_al[min(n - 1, i + 1)]
        if float(np.dot(qi, qp)) < 0.0:
            qp = -qp
        if float(np.dot(qi, qn)) < 0.0:
            qn = -qn
        qi_inv = _quat_conj(qi)
        l_prev = _quat_log(_quat_mul(qi_inv, qp))
        l_next = _quat_log(_quat_mul(qi_inv, qn))
        s_ctrl[i] = _quat_mul(qi, _quat_exp(-0.25 * (l_prev + l_next)))

    out = np.empty((len(t_query), 4), dtype=np.float64)
    for idx, tq in enumerate(t_query):
        if tq <= t_src[0]:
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
        qa = _slerp_pair(q_al[lo], q_al[hi], u)
        qb = _slerp_pair(s_ctrl[lo], s_ctrl[hi], u)
        out[idx] = _slerp_pair(qa, qb, 2.0 * u * (1.0 - u))
    return _align_quat_hemisphere(out)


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
    (e.g., monocular front/back flip glitches) and bridges rejected interior spans via smooth
    geodesic SLERP instead of flat-hold snapping. Anchors on the majority-consistent orientation
    within the opening window so a frame-0 flip cannot lock the entire clip backward.
    """
    out = _align_quat_hemisphere(q_seq).copy()
    t_len = out.shape[0]
    if t_len < 2:
        return out, 0
    _, _, fwd_u = _blender_quat_to_unity_axes(out)
    yaws = np.arctan2(fwd_u[:, 0], fwd_u[:, 2])
    max_rad = math.radians(max_jump_deg)

    win = min(9, t_len)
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

    rejected_mask = np.zeros(t_len, dtype=bool)
    last_good_q = out[anchor_idx].copy()
    last_good_yaw = float(yaws[anchor_idx])
    dy0 = (float(yaws[0]) - last_good_yaw + math.pi) % (2.0 * math.pi) - math.pi
    if abs(dy0) > max_rad:
        out[0] = last_good_q.copy()
        rejected_mask[0] = True
    else:
        last_good_q = out[0].copy()
        last_good_yaw = float(yaws[0])

    for t in range(1, t_len):
        dy = (float(yaws[t]) - last_good_yaw + math.pi) % (2.0 * math.pi) - math.pi
        if abs(dy) > max_rad:
            out[t] = last_good_q
            rejected_mask[t] = True
        else:
            if float(np.dot(last_good_q, out[t])) < 0.0:
                out[t] = -out[t]
            last_good_q = out[t].copy()
            last_good_yaw = float(yaws[t])

    # Geodesic SLERP bridge across every interior rejected burst so recovery has zero C0 snap
    t = 1
    while t < t_len:
        if rejected_mask[t]:
            s0 = t
            while t < t_len and rejected_mask[t]:
                t += 1
            s1 = t
            if s1 < t_len:
                q_prev = out[s0 - 1]
                q_next = out[s1]
                span = float(s1 - (s0 - 1))
                for k in range(s0, s1):
                    u = _quintic((k - (s0 - 1)) / span)
                    out[k] = _slerp_pair(q_prev, q_next, u)
        else:
            t += 1

    return _align_quat_hemisphere(out), int(np.sum(rejected_mask))


def _limit_quat_angular_speed(
    q_seq: np.ndarray,
    fps: float,
    max_deg_per_sec: float = 540.0,
) -> Tuple[np.ndarray, int]:
    """Turn-safe spin-rate limiter clamping instantaneous frame-to-frame orientation spikes."""
    out = _align_quat_hemisphere(q_seq).copy()
    t_len = out.shape[0]
    if t_len < 2 or max_deg_per_sec <= 0.0:
        return out, 0
    max_step_rad = math.radians(max_deg_per_sec / max(1.0, float(fps)))
    clamped = 0
    for t in range(1, t_len):
        dot = _clamp(abs(float(np.dot(out[t - 1], out[t]))), 0.0, 1.0)
        ang = 2.0 * math.acos(dot)
        if ang > max_step_rad + 1e-6:
            frac = max_step_rad / ang
            out[t] = _slerp_pair(out[t - 1], out[t], frac)
            clamped += 1
    return _align_quat_hemisphere(out), clamped


def _limit_dir_angular_speed(
    dir_seq: np.ndarray,
    fps: float,
    max_deg_per_sec: float = 720.0,
) -> np.ndarray:
    """
    Geodesic angular-speed limiter for `(T, 3)` unit direction time-series.
    Eliminates physically impossible single-frame monocular depth-flip snaps (e.g. foreshortened
    forearm or edge-on palm Z-inversions) while preserving crisp real-world K-pop choreography hits.
    """
    out = _normalize_hold_prev(dir_seq, [0, 0, 1]).copy()
    t_len = out.shape[0]
    if t_len < 2 or max_deg_per_sec <= 0.0:
        return out
    max_step_rad = math.radians(max_deg_per_sec / max(1.0, float(fps)))
    for t in range(1, t_len):
        dot = _clamp(float(np.dot(out[t - 1], out[t])), -1.0, 1.0)
        ang = math.acos(dot)
        if ang > max_step_rad + 1e-6:
            frac = max_step_rad / ang
            out[t] = _slerp_unit_vec_pair(out[t - 1], out[t], frac)
    return out


def _shot_segments_from_mask(t_len: int, shot_cut_mask: Optional[np.ndarray]) -> List[Tuple[int, int]]:
    """Splits `[0, t_len)` into contiguous `[start, end)` shot intervals at detected camera cuts."""
    if t_len <= 0:
        return []
    if shot_cut_mask is None or len(shot_cut_mask) != t_len:
        return [(0, t_len)]
    cuts = [int(i) for i in np.where(np.asarray(shot_cut_mask, dtype=bool))[0] if 0 < i < t_len]
    if not cuts:
        return [(0, t_len)]
    bounds = [0] + cuts + [t_len]
    return [(bounds[k], bounds[k + 1]) for k in range(len(bounds) - 1) if bounds[k + 1] > bounds[k]]


def _rolling_percentile_1d(arr: np.ndarray, win_frames: int, pct: float) -> np.ndarray:
    """Rolling local percentile (edge-clamped) for zoom/tilt-invariant floor & scale estimation."""
    n = len(arr)
    if n == 0:
        return arr.copy()
    half = max(2, int(win_frames) // 2)
    out = np.empty(n, dtype=np.float64)
    for k in range(n):
        lo = max(0, k - half)
        hi = min(n, k + half + 1)
        out[k] = float(np.percentile(arr[lo:hi], pct))
    return out


def estimate_audio_bpm_wav(
    wav_path: Path,
    min_bpm: float = 65.0,
    max_bpm: float = 175.0,
) -> Optional[Dict[str, float]]:
    """
    Pure-NumPy/SciPy onset-envelope autocorrelation BPM detector for paired K-pop `.wav` tracks.
    Returns `{"bpm": float, "confidence": float}` or `None` if audio is missing/silent/too short.
    """
    if wav_path is None or not Path(wav_path).is_file():
        return None
    try:
        with wave.open(str(wav_path), "rb") as wf:
            n_ch = wf.getnchannels()
            sw = wf.getsampwidth()
            sr = wf.getframerate()
            n_frames = wf.getnframes()
            if sw != 2 or sr < 8000 or n_frames < sr * 2:
                return None
            raw = wf.readframes(min(n_frames, sr * 90))
    except Exception:
        return None

    pcm = np.frombuffer(raw, dtype=np.int16).astype(np.float64) / 32768.0
    if n_ch > 1:
        pcm = pcm.reshape(-1, n_ch).mean(axis=1)
    if float(np.sqrt(np.mean(pcm * pcm))) < 1e-4:
        return None

    env_hz = 100.0
    hop = max(1, int(round(sr / env_hz)))
    n_hops = len(pcm) // hop
    if n_hops < 150:
        return None
    frames = pcm[: n_hops * hop].reshape(n_hops, hop)
    rms = np.sqrt(np.mean(frames * frames, axis=1) + 1e-12)
    onset = np.maximum(0.0, np.diff(rms, prepend=rms[0]))
    onset = onset - np.mean(onset)
    std = float(np.std(onset))
    if std < 1e-6:
        return None
    onset /= std

    # FFT autocorrelation
    n_fft = 1 << int(math.ceil(math.log2(max(2, 2 * len(onset)))))
    spec = np.fft.rfft(onset, n=n_fft)
    ac = np.fft.irfft(spec * np.conj(spec), n=n_fft)[: len(onset)]
    if ac[0] <= 1e-9:
        return None
    ac /= ac[0]

    lag_lo = max(1, int(math.floor(env_hz * 60.0 / max_bpm)))
    lag_hi = min(len(ac) - 1, int(math.ceil(env_hz * 60.0 / min_bpm)))
    if lag_hi <= lag_lo:
        return None

    lags = np.arange(lag_lo, lag_hi + 1, dtype=np.float64)
    bpms = (env_hz * 60.0) / lags
    # Mild tempo prior centered at 120 BPM (K-pop sweet spot 95-150 BPM) to avoid half/double-time traps
    prior = np.exp(-0.5 * ((np.log2(bpms / 120.0)) / 0.42) ** 2)
    scores = ac[lag_lo : lag_hi + 1] * (0.65 + 0.35 * prior)
    best_i = int(np.argmax(scores))
    best_lag = int(lags[best_i])
    conf = float(np.clip(ac[best_lag], 0.0, 1.0))
    if conf < 0.05:
        return None

    # Parabolic peak refinement
    if 0 < best_i < len(scores) - 1:
        y0, y1, y2 = float(scores[best_i - 1]), float(scores[best_i]), float(scores[best_i + 1])
        denom = (y0 - 2.0 * y1 + y2)
        delta = 0.5 * (y0 - y2) / denom if abs(denom) > 1e-9 else 0.0
        refined_lag = float(best_lag) + _clamp(delta, -0.5, 0.5)
    else:
        refined_lag = float(best_lag)

    return {"bpm": round((env_hz * 60.0) / refined_lag, 2), "confidence": round(conf, 4)}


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

    r_eye_w = np.linalg.norm(r_eye_pts[:, 0] - r_eye_pts[:, 3], axis=-1)
    l_eye_w = np.linalg.norm(l_eye_pts[:, 0] - l_eye_pts[:, 3], axis=-1)
    r_valid_px = np.clip((r_eye_w - 2.0) / 3.0, 0.0, 1.0)
    l_valid_px = np.clip((l_eye_w - 2.0) / 3.0, 0.0, 1.0)

    r_blink_raw = map_ear_to_blink(compute_ear(r_eye_pts))
    l_blink_raw = map_ear_to_blink(compute_ear(l_eye_pts))
    blink_r = r_blink_raw * np.clip((r_eye_conf - 0.35) / 0.25, 0.0, 1.0) * r_valid_px
    blink_l = l_blink_raw * np.clip((l_eye_conf - 0.35) / 0.25, 0.0, 1.0) * l_valid_px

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


CANONICAL_ARKIT52_NAMES: Tuple[str, ...] = (
    # Eyes (14)
    "eyeBlinkLeft", "eyeLookDownLeft", "eyeLookInLeft", "eyeLookOutLeft", "eyeLookUpLeft", "eyeSquintLeft", "eyeWideLeft",
    "eyeBlinkRight", "eyeLookDownRight", "eyeLookInRight", "eyeLookOutRight", "eyeLookUpRight", "eyeSquintRight", "eyeWideRight",
    # Jaw (4)
    "jawForward", "jawLeft", "jawRight", "jawOpen",
    # Mouth (23)
    "mouthClose", "mouthFunnel", "mouthPucker", "mouthLeft", "mouthRight",
    "mouthSmileLeft", "mouthSmileRight", "mouthFrownLeft", "mouthFrownRight",
    "mouthDimpleLeft", "mouthDimpleRight", "mouthStretchLeft", "mouthStretchRight",
    "mouthRollLower", "mouthRollUpper", "mouthShrugLower", "mouthShrugUpper",
    "mouthPressLeft", "mouthPressRight", "mouthLowerDownLeft", "mouthLowerDownRight",
    "mouthUpperUpLeft", "mouthUpperUpRight",
    # Brows (5)
    "browDownLeft", "browDownRight", "browInnerUp", "browOuterUpLeft", "browOuterUpRight",
    # Cheeks (3)
    "cheekPuff", "cheekSquintLeft", "cheekSquintRight",
    # Nose (2)
    "noseSneerLeft", "noseSneerRight",
    # Tongue (1)
    "tongueOut",
)

ARKIT52_NAME_TO_IDX: Dict[str, int] = {name: i for i, name in enumerate(CANONICAL_ARKIT52_NAMES)}

ARKIT52_MIRROR_PAIRS: Tuple[Tuple[str, str], ...] = (
    ("eyeBlinkLeft", "eyeBlinkRight"),
    ("eyeLookDownLeft", "eyeLookDownRight"),
    ("eyeLookInLeft", "eyeLookInRight"),
    ("eyeLookOutLeft", "eyeLookOutRight"),
    ("eyeLookUpLeft", "eyeLookUpRight"),
    ("eyeSquintLeft", "eyeSquintRight"),
    ("eyeWideLeft", "eyeWideRight"),
    ("jawLeft", "jawRight"),
    ("mouthLeft", "mouthRight"),
    ("mouthSmileLeft", "mouthSmileRight"),
    ("mouthFrownLeft", "mouthFrownRight"),
    ("mouthDimpleLeft", "mouthDimpleRight"),
    ("mouthStretchLeft", "mouthStretchRight"),
    ("mouthPressLeft", "mouthPressRight"),
    ("mouthLowerDownLeft", "mouthLowerDownRight"),
    ("mouthUpperUpLeft", "mouthUpperUpRight"),
    ("browDownLeft", "browDownRight"),
    ("browOuterUpLeft", "browOuterUpRight"),
    ("cheekSquintLeft", "cheekSquintRight"),
    ("noseSneerLeft", "noseSneerRight"),
)


def extract_arkit52_expressions_rtmw3d(
    kpts2d: np.ndarray,
    scores: np.ndarray,
) -> Dict[str, np.ndarray]:
    """
    Extracts all 52 canonical Apple ARKit facial blendshape weights in `[0.0, 1.0]` from
    COCO-WholeBody 68 face landmarks (indices 23..90; jaw 0..16, brows 17..26, nose 27..35,
    right eye 36..41, left eye 42..47, outer lips 48..59, inner lips 60..67).
    Strictly confidence-gated and finite with zero NaNs.
    """
    t_len = kpts2d.shape[0]
    out: Dict[str, np.ndarray] = {name: np.zeros((t_len,), dtype=np.float64) for name in CANONICAL_ARKIT52_NAMES}
    if kpts2d.shape[1] < 91:
        return out

    face = kpts2d[:, COCO_FACE_START : COCO_FACE_START + 68]
    f_sc = scores[:, COCO_FACE_START : COCO_FACE_START + 68]

    # Eyes (36..41 subject RIGHT, 42..47 subject LEFT)
    r_eye = face[:, 36:42]
    l_eye = face[:, 42:48]
    r_eye_ctr = np.mean(r_eye, axis=1)
    l_eye_ctr = np.mean(l_eye, axis=1)
    eye_span = np.maximum(6.0, np.linalg.norm(l_eye_ctr - r_eye_ctr, axis=-1))

    # Build normalized 2D face basis: right_ax (+X from right eye toward left eye), down_ax (+Y down face)
    eye_vec = l_eye_ctr - r_eye_ctr
    right_ax = _normalize_hold_prev(eye_vec, [1.0, 0.0])
    down_ax = np.stack([-right_ax[:, 1], right_ax[:, 0]], axis=-1)
    # Ensure down_ax points from eye midpoint toward chin (face[8])
    mid_eyes = 0.5 * (l_eye_ctr + r_eye_ctr)
    chin_dir = face[:, 8] - mid_eyes
    flip_down = np.sum(down_ax * chin_dir, axis=-1) < 0.0
    down_ax = np.where(flip_down[:, None], -down_ax, down_ax)

    r_eye_conf = np.clip((np.mean(f_sc[:, 36:42], axis=-1) - 0.35) / 0.25, 0.0, 1.0)
    l_eye_conf = np.clip((np.mean(f_sc[:, 42:48], axis=-1) - 0.35) / 0.25, 0.0, 1.0)
    r_eye_w = np.linalg.norm(r_eye[:, 0] - r_eye[:, 3], axis=-1)
    l_eye_w = np.linalg.norm(l_eye[:, 0] - l_eye[:, 3], axis=-1)
    r_eye_gate = r_eye_conf * np.clip((r_eye_w - 2.0) / 3.0, 0.0, 1.0)
    l_eye_gate = l_eye_conf * np.clip((l_eye_w - 2.0) / 3.0, 0.0, 1.0)

    r_ear = compute_ear(r_eye)
    l_ear = compute_ear(l_eye)
    blink_r = map_ear_to_blink(r_ear) * r_eye_gate
    blink_l = map_ear_to_blink(l_ear) * l_eye_gate
    wide_r = np.clip((r_ear - 0.31) / 0.14, 0.0, 1.0) * r_eye_gate
    wide_l = np.clip((l_ear - 0.31) / 0.14, 0.0, 1.0) * l_eye_gate
    squint_r = np.clip((0.23 - r_ear) / 0.08, 0.0, 1.0) * (1.0 - blink_r * 0.65) * r_eye_gate
    squint_l = np.clip((0.23 - l_ear) / 0.08, 0.0, 1.0) * (1.0 - blink_l * 0.65) * l_eye_gate

    out["eyeBlinkLeft"] = np.clip(blink_l, 0.0, 1.0)
    out["eyeBlinkRight"] = np.clip(blink_r, 0.0, 1.0)
    out["eyeWideLeft"] = np.clip(wide_l, 0.0, 1.0)
    out["eyeWideRight"] = np.clip(wide_r, 0.0, 1.0)
    out["eyeSquintLeft"] = np.clip(squint_l, 0.0, 1.0)
    out["eyeSquintRight"] = np.clip(squint_r, 0.0, 1.0)

    # Approximate eye gaze from nose-bridge horizontal/vertical offset relative to eye midpoint (subtle, clamped)
    nose_tip = face[:, 30]
    nose_rel = nose_tip - mid_eyes
    gaze_h = np.sum(nose_rel * right_ax, axis=-1) / eye_span
    gaze_v = (np.sum(nose_rel * down_ax, axis=-1) / eye_span) - 0.52
    eye_both_gate = np.minimum(l_eye_gate, r_eye_gate)
    look_l = np.clip((gaze_h - 0.05) / 0.25, 0.0, 0.65) * eye_both_gate
    look_r = np.clip((-gaze_h - 0.05) / 0.25, 0.0, 0.65) * eye_both_gate
    look_down = np.clip((gaze_v - 0.06) / 0.25, 0.0, 0.65) * eye_both_gate
    look_up = np.clip((-gaze_v - 0.06) / 0.25, 0.0, 0.65) * eye_both_gate

    out["eyeLookOutLeft"] = look_l
    out["eyeLookInRight"] = look_l
    out["eyeLookInLeft"] = look_r
    out["eyeLookOutRight"] = look_r
    out["eyeLookUpLeft"] = look_up
    out["eyeLookUpRight"] = look_up
    out["eyeLookDownLeft"] = look_down
    out["eyeLookDownRight"] = look_down

    # Brows (17..21 subject RIGHT, 22..26 subject LEFT)
    r_brow_conf = np.clip((np.mean(f_sc[:, 17:22], axis=-1) - 0.35) / 0.25, 0.0, 1.0) * r_eye_gate
    l_brow_conf = np.clip((np.mean(f_sc[:, 22:27], axis=-1) - 0.35) / 0.25, 0.0, 1.0) * l_eye_gate
    # Height of brow above eye center along -down_ax (normalized by eye_span)
    r_inner_h = -np.sum((face[:, 21] - r_eye_ctr) * down_ax, axis=-1) / eye_span
    l_inner_h = -np.sum((face[:, 22] - l_eye_ctr) * down_ax, axis=-1) / eye_span
    r_outer_h = -np.sum((face[:, 18] - r_eye_ctr) * down_ax, axis=-1) / eye_span
    l_outer_h = -np.sum((face[:, 25] - l_eye_ctr) * down_ax, axis=-1) / eye_span

    inner_h = 0.5 * (r_inner_h + l_inner_h)
    brow_gate = np.minimum(r_brow_conf, l_brow_conf)
    out["browInnerUp"] = np.clip((inner_h - 0.24) / 0.14, 0.0, 1.0) * brow_gate
    out["browOuterUpLeft"] = np.clip((l_outer_h - 0.25) / 0.14, 0.0, 1.0) * l_brow_conf
    out["browOuterUpRight"] = np.clip((r_outer_h - 0.25) / 0.14, 0.0, 1.0) * r_brow_conf
    out["browDownLeft"] = np.clip((0.18 - l_inner_h) / 0.09, 0.0, 1.0) * l_brow_conf
    out["browDownRight"] = np.clip((0.18 - r_inner_h) / 0.09, 0.0, 1.0) * r_brow_conf

    # Mouth & Jaw (48..67; 48=subject RIGHT corner, 54=subject LEFT corner)
    mouth = face[:, 48:68]
    m_gate = np.clip((np.mean(f_sc[:, 48:68], axis=-1) - 0.35) / 0.25, 0.0, 1.0)
    r_corner = mouth[:, 0]
    l_corner = mouth[:, 6]
    top_outer = mouth[:, 3]
    bot_outer = mouth[:, 9]
    top_inner = mouth[:, 14]
    bot_inner = mouth[:, 18]
    r_inner = mouth[:, 12]
    l_inner = mouth[:, 16]

    outer_w = np.maximum(1e-4, np.linalg.norm(l_corner - r_corner, axis=-1))
    inner_h = np.linalg.norm(bot_inner - top_inner, axis=-1)
    inner_w = np.maximum(1e-4, np.linalg.norm(l_inner - r_inner, axis=-1))
    outer_h = np.linalg.norm(bot_outer - top_outer, axis=-1)
    mouth_ctr = 0.5 * (top_outer + bot_outer)

    mar_inner = inner_h / outer_w
    jaw_open = np.clip((mar_inner - 0.12) / 0.44, 0.0, 1.0) * m_gate
    out["jawOpen"] = jaw_open

    # Jaw shift left/right via chin vs mid-eyes projection
    chin_lat = np.sum((face[:, 8] - mid_eyes) * right_ax, axis=-1) / eye_span
    out["jawLeft"] = np.clip((chin_lat - 0.06) / 0.20, 0.0, 1.0) * m_gate
    out["jawRight"] = np.clip((-chin_lat - 0.06) / 0.20, 0.0, 1.0) * m_gate

    # Mouth lateral shift
    mouth_lat = np.sum((mouth_ctr - nose_tip) * right_ax, axis=-1) / eye_span
    out["mouthLeft"] = np.clip((mouth_lat - 0.05) / 0.18, 0.0, 1.0) * m_gate
    out["mouthRight"] = np.clip((-mouth_lat - 0.05) / 0.18, 0.0, 1.0) * m_gate

    # Smile / Frown per corner: compare corner vertical position against mouth center along -down_ax (upward = smile)
    l_corner_lift = -np.sum((l_corner - mouth_ctr) * down_ax, axis=-1) / eye_span
    r_corner_lift = -np.sum((r_corner - mouth_ctr) * down_ax, axis=-1) / eye_span
    width_ratio = outer_w / eye_span
    wide_bonus = np.clip((width_ratio - 0.72) / 0.26, 0.0, 1.0)

    smile_l = np.clip(((l_corner_lift - 0.015) / 0.11) + 0.35 * wide_bonus, 0.0, 1.0) * m_gate
    smile_r = np.clip(((r_corner_lift - 0.015) / 0.11) + 0.35 * wide_bonus, 0.0, 1.0) * m_gate
    frown_l = np.clip((-l_corner_lift - 0.03) / 0.11, 0.0, 1.0) * m_gate
    frown_r = np.clip((-r_corner_lift - 0.03) / 0.11, 0.0, 1.0) * m_gate
    out["mouthSmileLeft"] = smile_l
    out["mouthSmileRight"] = smile_r
    out["mouthFrownLeft"] = frown_l
    out["mouthFrownRight"] = frown_r
    out["mouthDimpleLeft"] = np.clip(smile_l * 0.45 * wide_bonus, 0.0, 1.0)
    out["mouthDimpleRight"] = np.clip(smile_r * 0.45 * wide_bonus, 0.0, 1.0)

    # Pucker / Funnel (narrow mouth width + optional open round aspect)
    pucker = np.clip((0.72 - width_ratio) / 0.24, 0.0, 1.0) * m_gate
    round_aspect = inner_h / inner_w
    funnel = np.clip(jaw_open * np.clip((round_aspect - 0.42) / 0.45, 0.0, 1.0) * np.clip((0.88 - width_ratio) / 0.26, 0.0, 1.0), 0.0, 1.0)
    out["mouthPucker"] = np.clip(pucker * (1.0 - 0.35 * jaw_open), 0.0, 1.0)
    out["mouthFunnel"] = funnel

    # Stretch (wide mouth corners without big vertical drop)
    stretch = np.clip((width_ratio - 0.80) / 0.24, 0.0, 1.0) * m_gate
    out["mouthStretchLeft"] = stretch
    out["mouthStretchRight"] = stretch

    # Press / Close / Roll (tightly compressed lips when inner_h is tiny)
    lip_thickness = outer_h / eye_span
    closed_gate = np.clip((0.06 - mar_inner) / 0.05, 0.0, 1.0) * m_gate
    press = np.clip((0.20 - lip_thickness) / 0.10, 0.0, 1.0) * closed_gate
    out["mouthPressLeft"] = press
    out["mouthPressRight"] = press
    out["mouthClose"] = np.clip(press * 0.70, 0.0, 1.0)
    out["mouthRollLower"] = np.clip(press * 0.40, 0.0, 1.0)
    out["mouthRollUpper"] = np.clip(press * 0.35, 0.0, 1.0)

    # Lip vertical excursions & shrugs
    out["mouthLowerDownLeft"] = np.clip(jaw_open * 0.72, 0.0, 1.0)
    out["mouthLowerDownRight"] = np.clip(jaw_open * 0.72, 0.0, 1.0)
    nose_to_lip = np.sum((top_outer - nose_tip) * down_ax, axis=-1) / eye_span
    upper_up = np.clip((0.24 - nose_to_lip) / 0.12, 0.0, 1.0) * m_gate
    out["mouthUpperUpLeft"] = upper_up
    out["mouthUpperUpRight"] = upper_up
    out["mouthShrugUpper"] = np.clip(upper_up * 0.55, 0.0, 1.0)
    out["mouthShrugLower"] = np.clip(frown_l * 0.30 + frown_r * 0.30, 0.0, 1.0)

    # Cheeks, Nose Sneer, Jaw Forward, Tongue
    out["cheekSquintLeft"] = np.clip(smile_l * 0.65 + squint_l * 0.30, 0.0, 1.0)
    out["cheekSquintRight"] = np.clip(smile_r * 0.65 + squint_r * 0.30, 0.0, 1.0)
    out["cheekPuff"] = np.clip(pucker * closed_gate * 0.45, 0.0, 1.0)
    out["noseSneerLeft"] = np.clip(upper_up * out["browDownLeft"] * 0.75, 0.0, 1.0)
    out["noseSneerRight"] = np.clip(upper_up * out["browDownRight"] * 0.75, 0.0, 1.0)
    out["jawForward"] = np.clip(press * 0.25, 0.0, 1.0)
    out["tongueOut"] = np.zeros((t_len,), dtype=np.float64)

    for k in CANONICAL_ARKIT52_NAMES:
        arr = out[k]
        out[k] = np.where(np.isfinite(arr), np.clip(arr, 0.0, 1.0), 0.0)
    return out


# ---------------------------------------------------------------------------
# Backend Loaders -> Canonical Unity-Space Joint Dict
# ---------------------------------------------------------------------------

def _load_rtmw3d_canonical(npz_path: Path, adaptive_scale: bool = True) -> Dict[str, object]:
    with np.load(npz_path, allow_pickle=False) as raw:
        kpts3d = raw["keypoints_3d"].astype(np.float64)
        kpts2d = raw["keypoints_2d"].astype(np.float64)
        scores = raw["scores"].astype(np.float64)
        detected = raw["detected_mask"].astype(bool) if "detected_mask" in raw else np.ones(len(kpts3d), dtype=bool)
        shot_cut_mask = (
            raw["shot_cut_mask"].astype(bool)
            if "shot_cut_mask" in raw and len(raw["shot_cut_mask"]) == len(kpts3d)
            else np.zeros(len(kpts3d), dtype=bool)
        )
        fps = float(raw["fps"]) if "fps" in raw else 30.0
        native_fps = float(raw["native_fps"]) if "native_fps" in raw else fps
        timestamps = (
            raw["timestamps"].astype(np.float64)
            if "timestamps" in raw
            else np.arange(len(kpts3d), dtype=np.float64) / max(1.0, native_fps)
        )

    t_len = len(kpts3d)
    segments = _shot_segments_from_mask(t_len, shot_cut_mask)
    kpts2d_c = np.empty_like(kpts2d, dtype=np.float64)
    z_c = np.empty((t_len, kpts3d.shape[1]), dtype=np.float64)
    for s0, s1 in segments:
        kpts2d_c[s0:s1] = interpolate_low_confidence(
            kpts2d[s0:s1], scores[s0:s1], conf_thresh=0.22, detected_mask=detected[s0:s1]
        )
        z_c[s0:s1] = interpolate_low_confidence(
            kpts3d[s0:s1, :, 2:3], scores[s0:s1], conf_thresh=0.22, detected_mask=detected[s0:s1]
        )[:, :, 0]

    l_sh = kpts2d_c[:, COCO_L_SHOULDER]
    r_sh = kpts2d_c[:, COCO_R_SHOULDER]
    l_hip = kpts2d_c[:, COCO_L_HIP]
    r_hip = kpts2d_c[:, COCO_R_HIP]
    l_knee = kpts2d_c[:, COCO_L_KNEE]
    r_knee = kpts2d_c[:, COCO_R_KNEE]
    l_ank = kpts2d_c[:, COCO_L_ANKLE]
    r_ank = kpts2d_c[:, COCO_R_ANKLE]
    l_elb = kpts2d_c[:, COCO_L_ELBOW]
    r_elb = kpts2d_c[:, COCO_R_ELBOW]

    mid_sh_2d = 0.5 * (l_sh + r_sh)
    mid_hip_2d = 0.5 * (l_hip + r_hip)

    # Confidence visibility masks so off-screen cropped legs in upper-body K-pop close-ups never corrupt scale/floor
    vis_thr = 0.25
    sh_vis = detected & (scores[:, COCO_L_SHOULDER] >= vis_thr) & (scores[:, COCO_R_SHOULDER] >= vis_thr)
    hip_vis = detected & (scores[:, COCO_L_HIP] >= vis_thr) & (scores[:, COCO_R_HIP] >= vis_thr)
    torso_vis = sh_vis & hip_vis
    l_th_vis = detected & (scores[:, COCO_L_HIP] >= vis_thr) & (scores[:, COCO_L_KNEE] >= vis_thr)
    r_th_vis = detected & (scores[:, COCO_R_HIP] >= vis_thr) & (scores[:, COCO_R_KNEE] >= vis_thr)
    l_shn_vis = detected & (scores[:, COCO_L_KNEE] >= vis_thr) & (scores[:, COCO_L_ANKLE] >= vis_thr)
    r_shn_vis = detected & (scores[:, COCO_R_KNEE] >= vis_thr) & (scores[:, COCO_R_ANKLE] >= vis_thr)
    l_ua_vis = detected & (scores[:, COCO_L_SHOULDER] >= vis_thr) & (scores[:, COCO_L_ELBOW] >= vis_thr)
    r_ua_vis = detected & (scores[:, COCO_R_SHOULDER] >= vis_thr) & (scores[:, COCO_R_ELBOW] >= vis_thr)
    l_ank_vis = detected & (scores[:, COCO_L_ANKLE] >= vis_thr)
    r_ank_vis = detected & (scores[:, COCO_R_ANKLE] >= vis_thr)
    any_ank_vis = l_ank_vis | r_ank_vis
    both_ank_vis = l_ank_vis & r_ank_vis
    span_vis = sh_vis & any_ank_vis

    lowest_ank_v = np.where(
        both_ank_vis,
        np.maximum(l_ank[:, 1], r_ank[:, 1]),
        np.where(l_ank_vis, l_ank[:, 1], np.where(r_ank_vis, r_ank[:, 1], np.maximum(l_ank[:, 1], r_ank[:, 1]))),
    )

    # Compute per-frame robust metric scale candidates (handles K-pop camera zooms, shot cuts & upper-body close-ups)
    def _estimate_global_mpp(sl: slice) -> float:
        cands = []
        torso_px = np.linalg.norm(mid_sh_2d[sl] - mid_hip_2d[sl], axis=-1)
        valid_t = torso_px[(torso_px > 12.0) & torso_vis[sl]]
        if len(valid_t) > 0:
            cands.append(TORSO_LEN / float(np.median(valid_t)))
        for p_a, p_b, target_m, vmask in (
            (l_hip[sl], l_knee[sl], UPPER_LEG_LEN, l_th_vis[sl]),
            (r_hip[sl], r_knee[sl], UPPER_LEG_LEN, r_th_vis[sl]),
            (l_knee[sl], l_ank[sl], LOWER_LEG_LEN, l_shn_vis[sl]),
            (r_knee[sl], r_ank[sl], LOWER_LEG_LEN, r_shn_vis[sl]),
        ):
            seg_px = np.linalg.norm(p_a - p_b, axis=-1)
            good = seg_px[(seg_px > 10.0) & vmask]
            if len(good) > 0:
                cands.append(target_m / float(np.median(good)))
        full_span = lowest_ank_v[sl] - mid_sh_2d[sl, 1]
        good_span = full_span[(full_span > 30.0) & span_vis[sl]]
        if len(good_span) > 0:
            cands.append((REST_HIPS_Y + TORSO_LEN - REST_ANKLE_Y) / float(np.median(good_span)))
        if not cands:
            for p_a, p_b, target_m, vmask in (
                (l_sh[sl], l_elb[sl], UPPER_ARM_LEN, l_ua_vis[sl]),
                (r_sh[sl], r_elb[sl], UPPER_ARM_LEN, r_ua_vis[sl]),
            ):
                seg_px = np.linalg.norm(p_a - p_b, axis=-1)
                good = seg_px[(seg_px > 10.0) & vmask]
                if len(good) > 0:
                    cands.append(target_m / float(np.median(good)))
        return float(np.median(cands)) if cands else (1.5 / 500.0)

    global_mpp = _estimate_global_mpp(slice(0, t_len))
    # Per-frame scale curve from simultaneous visible torso + leg segment ratios
    per_frame_mpp = np.full(t_len, global_mpp, dtype=np.float64)
    torso_all = np.linalg.norm(mid_sh_2d - mid_hip_2d, axis=-1)
    l_th_all = np.linalg.norm(l_hip - l_knee, axis=-1)
    r_th_all = np.linalg.norm(r_hip - r_knee, axis=-1)
    l_shn_all = np.linalg.norm(l_knee - l_ank, axis=-1)
    r_shn_all = np.linalg.norm(r_knee - r_ank, axis=-1)
    l_ua_all = np.linalg.norm(l_sh - l_elb, axis=-1)
    r_ua_all = np.linalg.norm(r_sh - r_elb, axis=-1)
    span_all = lowest_ank_v - mid_sh_2d[:, 1]
    for t in range(t_len):
        vals = []
        if torso_vis[t] and torso_all[t] > 12.0:
            vals.append(TORSO_LEN / float(torso_all[t]))
        if l_th_vis[t] and l_th_all[t] > 10.0:
            vals.append(UPPER_LEG_LEN / float(l_th_all[t]))
        if r_th_vis[t] and r_th_all[t] > 10.0:
            vals.append(UPPER_LEG_LEN / float(r_th_all[t]))
        if l_shn_vis[t] and l_shn_all[t] > 10.0:
            vals.append(LOWER_LEG_LEN / float(l_shn_all[t]))
        if r_shn_vis[t] and r_shn_all[t] > 10.0:
            vals.append(LOWER_LEG_LEN / float(r_shn_all[t]))
        if span_vis[t] and span_all[t] > 30.0:
            vals.append((REST_HIPS_Y + TORSO_LEN - REST_ANKLE_Y) / float(span_all[t]))
        if not vals:
            if l_ua_vis[t] and l_ua_all[t] > 10.0:
                vals.append(UPPER_ARM_LEN / float(l_ua_all[t]))
            if r_ua_vis[t] and r_ua_all[t] > 10.0:
                vals.append(UPPER_ARM_LEN / float(r_ua_all[t]))
        if vals:
            per_frame_mpp[t] = float(np.median(vals))

    win_scale = max(5, min(t_len, int(round(0.9 * native_fps))))
    smooth_mpp = np.empty(t_len, dtype=np.float64)
    for s0, s1 in segments:
        seg_len = s1 - s0
        if seg_len >= 6:
            seg_med = _rolling_percentile_1d(per_frame_mpp[s0:s1], min(win_scale, seg_len), 50.0)
            smooth_mpp[s0:s1] = _gaussian_smooth_1d(seg_med, sigma_frames=max(1.5, 0.25 * native_fps))
        else:
            smooth_mpp[s0:s1] = _estimate_global_mpp(slice(s0, s1))

    mpp_p10 = float(np.percentile(smooth_mpp, 10))
    mpp_p90 = float(np.percentile(smooth_mpp, 90))
    camera_zoom_ratio = mpp_p90 / max(1e-6, mpp_p10)
    use_per_frame_mpp = bool(adaptive_scale and (len(segments) > 1 or camera_zoom_ratio >= 1.12))
    mpp_arr = smooth_mpp if use_per_frame_mpp else np.full(t_len, global_mpp, dtype=np.float64)
    mpp = float(np.median(mpp_arr))

    # Per-shot origin & rolling floor baseline so zoom/tilt/shot-cuts & upper-body close-ups never collapse Miyuki
    win_floor = max(9, min(t_len, int(round(1.5 * native_fps))))
    x_u = np.empty((t_len, kpts2d_c.shape[1]), dtype=np.float64)
    y_u = np.empty((t_len, kpts2d_c.shape[1]), dtype=np.float64)
    z_u = np.empty((t_len, kpts2d_c.shape[1]), dtype=np.float64)
    synthesized_lower_body = np.zeros(t_len, dtype=bool)

    for s0, s1 in segments:
        seg_len = s1 - s0
        u_orig_seg = float(np.median(mid_hip_2d[s0:s1, 0]))
        seg_ank_vis = any_ank_vis[s0:s1]
        n_ank_vis = int(np.sum(seg_ank_vis))
        seg_has_lower = n_ank_vis >= max(2, int(round(0.20 * seg_len)))

        if seg_has_lower:
            ank_v_seg = lowest_ank_v[s0:s1].copy()
            if n_ank_vis < seg_len:
                t_local = np.arange(seg_len, dtype=np.float64)
                ank_v_seg = np.interp(t_local, t_local[seg_ank_vis], ank_v_seg[seg_ank_vis])
            if use_per_frame_mpp and seg_len >= 9:
                v_fl_raw = _rolling_percentile_1d(ank_v_seg, min(win_floor, seg_len), 88.0)
                v_fl_seg = _gaussian_smooth_1d(v_fl_raw, sigma_frames=max(2.0, 0.30 * native_fps))
            else:
                v_fl_seg = np.full(seg_len, float(np.percentile(ank_v_seg, 88)), dtype=np.float64)
        else:
            # Upper-body close-up shot (ankles cropped off-screen): infer floor cleanly from hip height + scale
            synthesized_lower_body[s0:s1] = True
            hip_v_seg = mid_hip_2d[s0:s1, 1]
            v_fl_raw = hip_v_seg + (REST_HIPS_Y - REST_ANKLE_Y) / np.maximum(1e-5, mpp_arr[s0:s1])
            v_fl_seg = _gaussian_smooth_1d(v_fl_raw, sigma_frames=max(2.0, 0.30 * native_fps)) if seg_len >= 5 else v_fl_raw

        pelvis_z_seg = 0.5 * (z_c[s0:s1, COCO_L_HIP] + z_c[s0:s1, COCO_R_HIP])
        z_orig_seg = float(np.median(pelvis_z_seg))

        mpp_seg = mpp_arr[s0:s1, None]
        x_u[s0:s1] = -(kpts2d_c[s0:s1, :, 0] - u_orig_seg) * mpp_seg
        y_u[s0:s1] = -(kpts2d_c[s0:s1, :, 1] - v_fl_seg[:, None]) * mpp_seg + REST_ANKLE_Y
        z_u[s0:s1] = -(z_c[s0:s1] - z_orig_seg) * 0.72
        pz_f = 0.5 * (z_u[s0:s1, COCO_L_HIP] + z_u[s0:s1, COCO_R_HIP])
        pz_drift = pz_f - np.clip(pz_f, -0.10, 0.10)
        z_u[s0:s1] = z_u[s0:s1] - pz_drift[:, None]

    # Measure raw horizontal hip excursion (before pan compensation) to inform --camera-mode auto
    raw_hip_x_span = float(np.percentile(0.5 * (x_u[:, COCO_L_HIP] + x_u[:, COCO_R_HIP]), 95)
                           - np.percentile(0.5 * (x_u[:, COCO_L_HIP] + x_u[:, COCO_R_HIP]), 5))

    # Calibrate vertical hip-to-ankle span ONLY on frames with visible full legs
    full_leg_vis = both_ank_vis & l_th_vis & r_th_vis & (~synthesized_lower_body)
    if int(np.sum(full_leg_vis)) >= 5:
        mid_hip_y_raw = 0.5 * (y_u[full_leg_vis, COCO_L_HIP] + y_u[full_leg_vis, COCO_R_HIP])
        stand_hip_y = float(np.percentile(mid_hip_y_raw, 90))
        l_leg_2d = np.linalg.norm(l_hip[full_leg_vis] - l_knee[full_leg_vis], axis=-1) + np.linalg.norm(l_knee[full_leg_vis] - l_ank[full_leg_vis], axis=-1)
        r_leg_2d = np.linalg.norm(r_hip[full_leg_vis] - r_knee[full_leg_vis], axis=-1) + np.linalg.norm(r_knee[full_leg_vis] - r_ank[full_leg_vis], axis=-1)
        l_straight = (l_ank[full_leg_vis, 1] - l_hip[full_leg_vis, 1]) / np.maximum(1.0, l_leg_2d)
        r_straight = (r_ank[full_leg_vis, 1] - r_hip[full_leg_vis, 1]) / np.maximum(1.0, r_leg_2d)
        leg_straightness = float(np.percentile(0.5 * (l_straight + r_straight), 85))
        if leg_straightness > 0.88 and stand_hip_y < (REST_HIPS_Y - 0.02):
            y_leg_scale = min(1.30, max(1.0, (REST_HIPS_Y - REST_ANKLE_Y) / max(0.35, stand_hip_y - REST_ANKLE_Y)))
            non_synth = ~synthesized_lower_body
            y_u[non_synth] = REST_ANKLE_Y + (y_u[non_synth] - REST_ANKLE_Y) * y_leg_scale

    # Remove systematic monocular camera-tilt Z bias on frames with visible legs
    if int(np.sum(full_leg_vis)) >= 5:
        pelvis_z_post = 0.5 * (z_u[full_leg_vis, COCO_L_HIP] + z_u[full_leg_vis, COCO_R_HIP])
        mid_ank_z = 0.5 * (z_u[full_leg_vis, COCO_L_ANKLE] + z_u[full_leg_vis, COCO_R_ANKLE])
        static_leg_z_bias = float(np.median(mid_ank_z - pelvis_z_post))
        lr_ank_spread = float(np.median(np.abs(z_u[full_leg_vis, COCO_L_ANKLE] - z_u[full_leg_vis, COCO_R_ANKLE])))
        if abs(static_leg_z_bias) > 0.03 and lr_ank_spread < 0.14:
            non_synth = ~synthesized_lower_body
            z_u[np.ix_(non_synth, [COCO_L_KNEE, COCO_R_KNEE])] -= 0.50 * static_leg_z_bias
            z_u[np.ix_(non_synth, [COCO_L_ANKLE, COCO_R_ANKLE, COCO_L_BIG_TOE, COCO_L_HEEL, COCO_R_BIG_TOE, COCO_R_HEEL])] -= static_leg_z_bias

    pts_u = np.stack([x_u, y_u, z_u], axis=-1)

    # Synthesize neutral grounded lower-body joints on cropped upper-body close-up shots where legs are off-screen
    if bool(np.any(synthesized_lower_body)):
        world_up = np.array([0.0, 1.0, 0.0], dtype=np.float64)
        for t in np.where(synthesized_lower_body)[0]:
            lh_p = pts_u[t, COCO_L_HIP]
            rh_p = pts_u[t, COCO_R_HIP]
            hip_ctr = 0.5 * (lh_p + rh_p)
            sh_r_vec = pts_u[t, COCO_R_SHOULDER] - pts_u[t, COCO_L_SHOULDER]
            hip_r_vec = rh_p - lh_p
            r_horiz = hip_r_vec if float(np.linalg.norm(hip_r_vec)) > 0.04 else sh_r_vec
            r_horiz = np.array([r_horiz[0], 0.0, r_horiz[2]], dtype=np.float64)
            r_u = _normalize(r_horiz) if float(np.linalg.norm(r_horiz)) > 1e-4 else np.array([1.0, 0.0, 0.0])
            f_u = _normalize(np.cross(r_u, world_up))
            for sign, k_hip, k_kn, k_ank, k_toe, k_heel in (
                (-1.0, COCO_L_HIP, COCO_L_KNEE, COCO_L_ANKLE, COCO_L_BIG_TOE, COCO_L_HEEL),
                (1.0, COCO_R_HIP, COCO_R_KNEE, COCO_R_ANKLE, COCO_R_BIG_TOE, COCO_R_HEEL),
            ):
                hip_anchor = hip_ctr + r_u * (sign * HIP_HALF_W)
                hip_anchor[1] = max(REST_HIPS_Y - 0.05, float(hip_ctr[1]))
                pts_u[t, k_kn] = np.array([hip_anchor[0], hip_anchor[1] - UPPER_LEG_LEN, hip_anchor[2]]) + f_u * 0.03
                pts_u[t, k_ank] = np.array([hip_anchor[0], REST_ANKLE_Y, hip_anchor[2]])
                pts_u[t, k_toe] = np.array([hip_anchor[0], 0.05, hip_anchor[2]]) + f_u * 0.14
                pts_u[t, k_heel] = np.array([hip_anchor[0], 0.05, hip_anchor[2]]) - f_u * 0.04
                scores[t, [k_kn, k_ank, k_toe, k_heel]] = 0.70

    # Track 2D projected hip & shoulder widths relative to median for side-view spin stabilization
    hip_w_2d = np.abs(r_hip[:, 0] - l_hip[:, 0]) * mpp_arr
    sh_w_2d = np.abs(r_sh[:, 0] - l_sh[:, 0]) * mpp_arr
    hip_w_rel = hip_w_2d / max(0.05, float(np.percentile(hip_w_2d, 80)))
    sh_w_rel = sh_w_2d / max(0.08, float(np.percentile(sh_w_2d, 80)))

    l_curls, l_splays, l_thumb_opp, l_hand_conf = _extract_hand_features_rtmw3d(pts_u, scores, COCO_L_HAND_START, False)
    r_curls, r_splays, r_thumb_opp, r_hand_conf = _extract_hand_features_rtmw3d(pts_u, scores, COCO_R_HAND_START, True)
    face_exprs = extract_face_expressions_rtmw3d(kpts2d_c, scores)
    face_arkit52 = extract_arkit52_expressions_rtmw3d(kpts2d_c, scores)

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
        "face_arkit52": face_arkit52,
        "mpp": mpp,
        "shot_cut_mask": shot_cut_mask,
        "camera_zoom_ratio": float(camera_zoom_ratio),
        "raw_hip_x_span": float(raw_hip_x_span),
        "hip_w_rel": hip_w_rel,
        "sh_w_rel": sh_w_rel,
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
        "face_arkit52": {name: np.zeros((t_len,), dtype=np.float64) for name in CANONICAL_ARKIT52_NAMES},
        "mpp": 1.0,
        "shot_cut_mask": np.zeros((t_len,), dtype=bool),
        "camera_zoom_ratio": 1.0,
        "raw_hip_x_span": 0.0,
        "hip_w_rel": np.ones((t_len,), dtype=np.float64),
        "sh_w_rel": np.ones((t_len,), dtype=np.float64),
    }


# ---------------------------------------------------------------------------
# Stance-Foot Locking & Pelvis-Reach Solver (3A.2)
# ---------------------------------------------------------------------------

def solve_foot_locking(
    ankle_u: np.ndarray,
    fps: float,
    rest_ankle_y: float = REST_ANKLE_Y,
    vel_thresh_mps: float = 0.22,
    height_margin_m: float = 0.028,
    min_stance_frames: int = 3,
    blend_frames: int = 5,
) -> Tuple[np.ndarray, np.ndarray]:
    """
    Velocity-hysteresis stance contact detector & C1-blended XZ/Y pinning:
      - Enters stance when horizontal velocity <= vel_thresh_mps AND ankle height <= rest_ankle_y + height_margin_m;
      - Releases stance only when velocity > 1.65 * vel_thresh_mps OR height > rest_ankle_y + 1.65 * height_margin_m
        (eliminating monocular stance flicker);
      - Locks world XZ to segment median and Y to rest_ankle_y during stance (zero skating);
      - Smoothly quintic-blends BOTH XZ and Y across `blend_frames` boundaries (zero C0 touchdown pops);
      - Strictly enforces ankle Y >= rest_ankle_y.
    """
    t_len = ankle_u.shape[0]
    out = ankle_u.copy()
    out[:, 1] = np.maximum(rest_ankle_y, out[:, 1])

    if t_len < 4:
        return out, np.ones(t_len, dtype=bool)

    dt = 1.0 / max(1.0, float(fps))
    vel_xz = np.linalg.norm(np.diff(out[:, [0, 2]], axis=0, prepend=out[0:1, [0, 2]]), axis=-1) / dt
    enter_y = rest_ankle_y + height_margin_m
    exit_y = rest_ankle_y + height_margin_m * 1.65
    enter_v = vel_thresh_mps
    exit_v = vel_thresh_mps * 1.65

    stance = np.zeros(t_len, dtype=bool)
    planted = False
    for i in range(t_len):
        y = float(out[i, 1])
        v = float(vel_xz[i])
        if not planted:
            if y <= enter_y and v <= enter_v:
                planted = True
        else:
            if y > exit_y or v > exit_v:
                planted = False
        stance[i] = planted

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
                out[s0 - k, 1] = out[s0 - k, 1] * (1.0 - w) + rest_ankle_y * w
            if s1 - 1 + k < t_len and not stance[s1 - 1 + k]:
                out[s1 - 1 + k, 0] = out[s1 - 1 + k, 0] * (1.0 - w) + anchor_x * w
                out[s1 - 1 + k, 2] = out[s1 - 1 + k, 2] * (1.0 - w) + anchor_z * w
                out[s1 - 1 + k, 1] = out[s1 - 1 + k, 1] * (1.0 - w) + rest_ankle_y * w

    out[:, 1] = np.maximum(rest_ankle_y, out[:, 1])
    return out, stance


def _apply_paired_grounding_and_clearance(
    l_ankle_u: np.ndarray,
    r_ankle_u: np.ndarray,
    l_stance: np.ndarray,
    r_stance: np.ndarray,
    fps: float,
    rest_ankle_y: float = REST_ANKLE_Y,
) -> Tuple[np.ndarray, np.ndarray]:
    """
    Paired anti-levitation + swing-foot floor clearance:
      1. Whenever neither foot is genuinely jumping (raw lowest ankle <= rest_ankle_y + 0.045m)
         yet both ankles float above rest_ankle_y + 0.016m, gently grounds the slower/lower supporting foot.
      2. Lifts fast horizontally-moving non-stance swing feet cleanly off the floor (8..32mm)
         when the opposite foot supports, preventing skate-scraping across the stage floor.
    """
    t_len = l_ankle_u.shape[0]
    la = l_ankle_u.copy()
    ra = r_ankle_u.copy()
    if t_len < 4:
        return la, ra

    dt = 1.0 / max(1.0, float(fps))
    l_vel = np.linalg.norm(np.diff(la[:, [0, 2]], axis=0, prepend=la[0:1, [0, 2]]), axis=-1) / dt
    r_vel = np.linalg.norm(np.diff(ra[:, [0, 2]], axis=0, prepend=ra[0:1, [0, 2]]), axis=-1) / dt

    # 1. Swing-foot clearance when the opposite foot is grounded
    for ank, st, vel, other_y in (
        (la, l_stance, l_vel, ra[:, 1]),
        (ra, r_stance, r_vel, la[:, 1]),
    ):
        other_grounded = np.clip(1.0 - (other_y - (rest_ankle_y + 0.020)) / 0.030, 0.0, 1.0)
        speed_w = np.clip((vel - 0.12) / 0.35, 0.0, 1.0)
        raw_clear = np.where(~st, np.maximum(0.008 * speed_w, 0.030 * speed_w * other_grounded), 0.0)
        sm_clear = _gaussian_smooth_1d(raw_clear, sigma_frames=0.85)
        sm_clear = np.where(st, 0.0, sm_clear)
        ank[:, 1] = np.maximum(ank[:, 1], rest_ankle_y + sm_clear)

    # 2. Paired anti-levitation guard on non-hop frames
    min_y = np.minimum(la[:, 1], ra[:, 1])
    local_ref = _rolling_percentile_1d(min_y, max(9, min(t_len, int(round(1.5 * fps)))), 12.0)
    non_hop = (min_y - local_ref) <= 0.048
    both_float = non_hop & (~l_stance) & (~r_stance) & (min_y > rest_ankle_y + 0.016)
    if np.any(both_float):
        l_supp = both_float & (l_vel <= r_vel)
        r_supp = both_float & (r_vel < l_vel)
        l_tgt = np.where(l_vel > 0.10, rest_ankle_y + 0.006, rest_ankle_y)
        r_tgt = np.where(r_vel > 0.10, rest_ankle_y + 0.006, rest_ankle_y)
        l_pull = _gaussian_smooth_1d(np.where(l_supp, np.maximum(0.0, la[:, 1] - l_tgt), 0.0), sigma_frames=1.0)
        r_pull = _gaussian_smooth_1d(np.where(r_supp, np.maximum(0.0, ra[:, 1] - r_tgt), 0.0), sigma_frames=1.0)
        la[:, 1] = np.maximum(rest_ankle_y, la[:, 1] - np.where(l_stance, 0.0, l_pull))
        ra[:, 1] = np.maximum(rest_ankle_y, ra[:, 1] - np.where(r_stance, 0.0, r_pull))

    la[:, 1] = np.maximum(rest_ankle_y, la[:, 1])
    ra[:, 1] = np.maximum(rest_ankle_y, ra[:, 1])
    return la, ra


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

    raw_caps = np.full(t_len, REST_HIPS_Y + 0.08, dtype=np.float64)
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
        raw_caps[t] = max(0.50, y_cap)

    drops = np.maximum(0.0, out_hips[:, 1] - raw_caps)
    if t_len >= 5 and float(np.max(drops)) > 1e-4:
        # Smooth reach drops to eliminate vertical stance-entry jitter, while strictly enforcing exact cap
        smooth_drops = _gaussian_smooth_1d(drops, sigma_frames=1.15)
        out_hips[:, 1] = np.minimum(out_hips[:, 1] - smooth_drops, raw_caps)
    else:
        out_hips[:, 1] = np.minimum(out_hips[:, 1], raw_caps)
    out_hips[:, 1] = np.clip(out_hips[:, 1], 0.45, REST_HIPS_Y + 0.08)
    return out_hips


def _clamp_relative_child_frame(
    q_parent_b: np.ndarray,
    q_child_b: np.ndarray,
    max_yaw_deg: float,
    min_pitch_deg: float,
    max_pitch_deg: float,
    max_roll_deg: float,
) -> Tuple[np.ndarray, int]:
    """
    Clamps unphysical monocular relative child-vs-parent rotations in Unity basis space
    (yaw, forward-bow pitch, roll) while leaving all anatomically valid poses untouched.
    """
    p_r, p_u, p_f = _blender_quat_to_unity_axes(q_parent_b)
    c_r, c_u, c_f = _blender_quat_to_unity_axes(q_child_b)
    t_len = q_child_b.shape[0]
    out = _align_quat_hemisphere(q_child_b).copy()

    max_y = math.radians(max_yaw_deg)
    min_p = math.radians(min_pitch_deg)
    max_p = math.radians(max_pitch_deg)
    max_r = math.radians(max_roll_deg)
    clamped_count = 0

    for t in range(t_len):
        pr, pu, pf = p_r[t], p_u[t], p_f[t]
        cr, cu, cf = c_r[t], c_u[t], c_f[t]

        # Express child axes in parent local frame (Right=+X, Up=+Y, Forward=+Z)
        lf = np.array([float(np.dot(cf, pr)), float(np.dot(cf, pu)), float(np.dot(cf, pf))], dtype=np.float64)
        lr = np.array([float(np.dot(cr, pr)), float(np.dot(cr, pu)), float(np.dot(cr, pf))], dtype=np.float64)

        # Exact Y-X-Z (R_yaw @ R_pitch @ R_roll) inverse decomposition with zero pitch/roll coupling
        yaw = math.atan2(lf[0], lf[2])
        cy, sy = math.cos(-yaw), math.sin(-yaw)
        lf_ny = np.array([lf[0] * cy + lf[2] * sy, lf[1], -lf[0] * sy + lf[2] * cy], dtype=np.float64)
        lr_ny = np.array([lr[0] * cy + lr[2] * sy, lr[1], -lr[0] * sy + lr[2] * cy], dtype=np.float64)
        pitch = math.atan2(-lf_ny[1], lf_ny[2])  # +pitch = forward bow toward +Z, independent of roll
        cp, sp = math.cos(-pitch), math.sin(-pitch)
        lr_nyp = np.array([lr_ny[0], lr_ny[1] * cp - lr_ny[2] * sp, lr_ny[1] * sp + lr_ny[2] * cp], dtype=np.float64)
        roll = math.atan2(lr_nyp[1], lr_nyp[0])

        c_yaw = _clamp(yaw, -max_y, max_y)
        c_pitch = _clamp(pitch, min_p, max_p)
        c_roll = _clamp(roll, -max_r, max_r)
        if abs(c_yaw - yaw) < 1e-4 and abs(c_pitch - pitch) < 1e-4 and abs(c_roll - roll) < 1e-4:
            continue

        clamped_count += 1
        # Reconstruct clamped orthonormal local basis: R_yaw(c_yaw) @ R_pitch(c_pitch) @ R_roll(c_roll)
        cr_a, sr_a = math.cos(c_roll), math.sin(c_roll)
        cp_a, sp_a = math.cos(c_pitch), math.sin(c_pitch)
        cy_a, sy_a = math.cos(c_yaw), math.sin(c_yaw)

        # Roll in XY plane: right=(cr, sr, 0), up=(-sr, cr, 0), fwd=(0, 0, 1)
        r1 = np.array([cr_a, sr_a, 0.0])
        u1 = np.array([-sr_a, cr_a, 0.0])
        f1 = np.array([0.0, 0.0, 1.0])

        # Forward pitch in YZ plane: y' = y*cp - z*sp, z' = y*sp + z*cp
        def _rot_pitch(v):
            return np.array([v[0], v[1] * cp_a - v[2] * sp_a, v[1] * sp_a + v[2] * cp_a])

        # Yaw in XZ plane: x' = x*cy + z*sy, z' = -x*sy + z*cy
        def _rot_yaw(v):
            return np.array([v[0] * cy_a + v[2] * sy_a, v[1], -v[0] * sy_a + v[2] * cy_a])

        lr_c = _rot_yaw(_rot_pitch(r1))
        lu_c = _rot_yaw(_rot_pitch(u1))
        lf_c = _rot_yaw(_rot_pitch(f1))

        w_r = _normalize(pr * lr_c[0] + pu * lr_c[1] + pf * lr_c[2])
        w_u = _normalize(pr * lu_c[0] + pu * lu_c[1] + pf * lu_c[2])
        w_f = _normalize(pr * lf_c[0] + pu * lf_c[1] + pf * lf_c[2])
        out[t] = _unity_basis_to_blender_quat(w_r, w_u, w_f)

    return _align_quat_hemisphere(out), clamped_count


def _guard_world_head_downward_pitch(
    q_head_b: np.ndarray,
    max_down_pitch_deg: float = 24.0,
) -> Tuple[np.ndarray, float]:
    """
    Caps excessive downward world-space head pitch so Miyuki's anime bangs never occlude her eyes.
    Rotates `(h_f, h_u)` smoothly upward around `h_r` in Unity space (sign-exact, zero yaw/roll distortion).
    """
    h_r, h_u, h_f = _blender_quat_to_unity_axes(q_head_b)
    down_rad = np.arcsin(np.clip(-h_f[:, 1], -1.0, 1.0))
    max_rad = math.radians(max_down_pitch_deg)
    excess = np.maximum(0.0, down_rad - max_rad)
    if float(np.max(excess)) <= 1e-4:
        return _align_quat_hemisphere(q_head_b), float(np.degrees(np.max(down_rad))) if len(down_rad) else 0.0

    # Smooth the correction while preserving exact cap even under arbitrary head roll
    sm_excess = np.maximum(excess, _gaussian_smooth_1d(excess, sigma_frames=1.2))
    world_up = np.array([0.0, 1.0, 0.0], dtype=np.float64)
    # Horizontal pitch-lift axis `normalize(h_f x world_up)` rotates h_f strictly upward in its vertical plane
    ax_raw = np.cross(h_f, world_up[None, :])
    ax_norm = np.linalg.norm(ax_raw, axis=-1, keepdims=True)
    ax = np.where(ax_norm > 1e-5, ax_raw / np.maximum(ax_norm, 1e-5), -h_r)

    def _rodrigues_batch(v: np.ndarray, k: np.ndarray, angle: np.ndarray) -> np.ndarray:
        c = np.cos(angle)[:, None]
        s = np.sin(angle)[:, None]
        kdv = np.sum(k * v, axis=-1, keepdims=True)
        return v * c + np.cross(k, v) * s + k * kdv * (1.0 - c)

    h_f_new = _normalize_hold_prev(_rodrigues_batch(h_f, ax, sm_excess), [0, 0, 1])
    h_u_new = _normalize_hold_prev(_rodrigues_batch(h_u, ax, sm_excess), [0, 1, 0])
    h_r_new = _normalize_hold_prev(np.cross(h_u_new, h_f_new), [1, 0, 0])
    h_u_new = _normalize_hold_prev(np.cross(h_f_new, h_r_new), [0, 1, 0])
    q_out = _align_quat_hemisphere(_unity_basis_to_blender_quat(h_r_new, h_u_new, h_f_new))
    _, _, post_f = _blender_quat_to_unity_axes(q_out)
    max_post_deg = float(np.degrees(np.max(np.arcsin(np.clip(-post_f[:, 1], -1.0, 1.0)))))
    return q_out, max_post_deg


def _compute_skirt_torso_wrist_clearance_u(
    wrist_u: np.ndarray,
    hips_u: np.ndarray,
    mid_sh_u: np.ndarray,
) -> Tuple[np.ndarray, float]:
    """
    Smooth capsule clearance pushing Miyuki's wrists just outside her pleated skirt flare
    and uniform torso/waist so arms never clip into clothing during expressive K-pop moves.
    """
    y = float(wrist_u[1])
    hips_y = float(hips_u[1])
    sh_y = float(mid_sh_u[1])
    if y < hips_y - 0.36 or y > sh_y - 0.02:
        return wrist_u, 0.0

    if y <= hips_y + 0.04:
        # Pleated skirt cone: wider at bottom (0.235m), narrower at waist (0.155m)
        u_skirt = _clamp((hips_y + 0.04 - y) / 0.40, 0.0, 1.0)
        radius = 0.155 + 0.080 * u_skirt
        cx = float(hips_u[0])
        cz = float(hips_u[2])
    else:
        # Upper waist / chest cylinder
        u_torso = _clamp((y - (hips_y + 0.04)) / max(0.08, sh_y - (hips_y + 0.04)), 0.0, 1.0)
        radius = 0.150 + 0.012 * math.sin(u_torso * math.pi)
        cx = float(hips_u[0] * (1.0 - u_torso) + mid_sh_u[0] * u_torso)
        cz = float(hips_u[2] * (1.0 - u_torso) + mid_sh_u[2] * u_torso)

    dx = float(wrist_u[0]) - cx
    dz = float(wrist_u[2]) - cz
    dist = math.hypot(dx, dz)
    if dist >= radius:
        return wrist_u, 0.0

    if dist > 1e-4:
        nx, nz = dx / dist, dz / dist
    else:
        nx, nz = (1.0 if dx >= 0.0 else -1.0) * 0.7, 0.714
    pen = radius - dist
    w = _quintic(_clamp(pen / 0.055, 0.0, 1.0))
    pushed = np.array([cx + nx * (radius + 0.008), y, cz + nz * (radius + 0.008)], dtype=np.float64)
    return pushed, w


# ---------------------------------------------------------------------------
# Modular Solver Stages (3A.1 - 3A.6, 3B.6)
# ---------------------------------------------------------------------------

def _solve_body_frames(
    j: Dict[str, np.ndarray],
    fps: float,
    smooth_preset: str,
    butter_cutoff: Optional[float],
    use_one_euro: bool,
    shot_cut_mask: Optional[np.ndarray] = None,
    max_spin_deg_per_sec: float = 540.0,
    hip_w_rel: Optional[np.ndarray] = None,
    sh_w_rel: Optional[np.ndarray] = None,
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

    # 4. Per-shot yaw jump rejection (>90 deg/frame with geodesic SLERP bridge) + side-view spin stabilization
    segments = _shot_segments_from_mask(t_len, shot_cut_mask)
    q_pelvis_rej = np.empty_like(q_pelvis_raw)
    q_chest_rej = np.empty_like(q_chest_raw)
    q_head_rej = np.empty_like(q_head_raw)
    rej_p = rej_c = rej_h = 0

    def _stabilize_side_view_quats(q_seg: np.ndarray, width_rel: Optional[np.ndarray]) -> np.ndarray:
        """Gently bridges side-on monocular depth-noise frames where 2D shoulder/hip width collapses < 0.30."""
        if width_rel is None or len(q_seg) < 5 or smooth_preset == "raw":
            return q_seg
        out_q = _align_quat_hemisphere(q_seg).copy()
        weak = width_rel < 0.28
        if not np.any(weak) or np.all(weak):
            return out_q
        t_seg = len(out_q)
        idx = 0
        while idx < t_seg:
            if weak[idx]:
                s0 = idx
                while idx < t_seg and weak[idx]:
                    idx += 1
                s1 = idx
                # Only bridge short side-turn transitions (<= 14 frames) bounded by confident frames
                if s0 > 0 and s1 < t_seg and (s1 - s0) <= 14:
                    qa = out_q[s0 - 1]
                    qb = out_q[s1]
                    span = float(s1 - (s0 - 1))
                    for k in range(s0, s1):
                        u = (k - (s0 - 1)) / span
                        q_interp = _slerp_pair(qa, qb, u)
                        blend = _clamp((0.28 - float(width_rel[k])) / 0.20, 0.0, 0.72)
                        out_q[k] = _slerp_pair(out_q[k], q_interp, blend)
            else:
                idx += 1
        return _align_quat_hemisphere(out_q)

    cfg = SMOOTH_PRESETS[smooth_preset]
    eff_cutoff = float(butter_cutoff) if butter_cutoff is not None else float(cfg["butter_cutoff"])

    def _filter_quat_segment(q_in: np.ndarray) -> np.ndarray:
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

    q_pelvis_b = np.empty_like(q_pelvis_raw)
    q_chest_b = np.empty_like(q_chest_raw)
    q_head_b = np.empty_like(q_head_raw)
    turn_clamped = 0

    for s0, s1 in segments:
        qp_s, rp = _reject_yaw_jumps(q_pelvis_raw[s0:s1], max_jump_deg=90.0)
        qc_s, rc = _reject_yaw_jumps(q_chest_raw[s0:s1], max_jump_deg=90.0)
        qh_s, rh = _reject_yaw_jumps(q_head_raw[s0:s1], max_jump_deg=90.0)
        rej_p += rp
        rej_c += rc
        rej_h += rh

        hw_s = hip_w_rel[s0:s1] if hip_w_rel is not None and len(hip_w_rel) == t_len else None
        sw_s = sh_w_rel[s0:s1] if sh_w_rel is not None and len(sh_w_rel) == t_len else None
        qp_s = _stabilize_side_view_quats(qp_s, hw_s)
        qc_s = _stabilize_side_view_quats(qc_s, sw_s)

        qp_f = _filter_quat_segment(qp_s)
        qc_f = _filter_quat_segment(qc_s)
        qh_f = _filter_quat_segment(qh_s)

        if smooth_preset != "raw" and max_spin_deg_per_sec > 0.0:
            qp_f, cp = _limit_quat_angular_speed(qp_f, fps=fps, max_deg_per_sec=max_spin_deg_per_sec)
            qc_f, cc = _limit_quat_angular_speed(qc_f, fps=fps, max_deg_per_sec=max_spin_deg_per_sec * 1.15)
            qh_f, ch = _limit_quat_angular_speed(qh_f, fps=fps, max_deg_per_sec=max_spin_deg_per_sec * 1.25)
            turn_clamped += cp + cc + ch

        q_pelvis_b[s0:s1] = qp_f
        q_chest_b[s0:s1] = qc_f
        q_head_b[s0:s1] = qh_f

    q_pelvis_b = _align_quat_hemisphere(q_pelvis_b)
    q_chest_b = _align_quat_hemisphere(q_chest_b)
    q_head_b = _align_quat_hemisphere(q_head_b)

    # 5. Anatomical relative torso/head twist clamping + anime bang-safe world head pitch guard
    if smooth_preset != "raw":
        q_chest_b, c_clamp = _clamp_relative_child_frame(
            q_pelvis_b, q_chest_b, max_yaw_deg=58.0, min_pitch_deg=-42.0, max_pitch_deg=72.0, max_roll_deg=38.0
        )
        q_head_b, h_clamp = _clamp_relative_child_frame(
            q_chest_b, q_head_b, max_yaw_deg=68.0, min_pitch_deg=-38.0, max_pitch_deg=30.0, max_roll_deg=32.0
        )
        q_head_b, max_head_down_deg = _guard_world_head_downward_pitch(q_head_b, max_down_pitch_deg=24.0)
        turn_clamped += c_clamp + h_clamp
    else:
        _, _, h_f_raw = _blender_quat_to_unity_axes(q_head_b)
        max_head_down_deg = float(np.degrees(np.max(np.arcsin(np.clip(-h_f_raw[:, 1], -1.0, 1.0))))) if t_len else 0.0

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
        "turn_safe_clamped_frames": int(turn_clamped),
        "max_head_down_pitch_deg": round(float(max_head_down_deg), 2),
    }


def _soft_contain_xz(xz: np.ndarray, max_radius: float) -> np.ndarray:
    """C-infinity radial soft containment using tanh so moving-camera dances never walk off-stage."""
    if max_radius <= 1e-4:
        return np.zeros_like(xz)
    r = np.linalg.norm(xz, axis=-1, keepdims=True)
    r_soft = max_radius * np.tanh(r / max_radius)
    scale = np.where(r > 1e-8, r_soft / np.where(r > 1e-8, r, 1.0), 1.0)
    return xz * scale


def _solve_limbs_and_ankles(
    j: Dict[str, np.ndarray],
    frames: Dict[str, np.ndarray],
    l_hand_conf: np.ndarray,
    r_hand_conf: np.ndarray,
    fps: float,
    loop: bool,
    max_root_xz: float,
    static_camera: bool,
    camera_mode: str = "static",
    shot_cut_mask: Optional[np.ndarray] = None,
    skirt_clearance: bool = True,
    smooth_preset: str = "dance",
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

    # Per-shot geodesic rate limiting on arm directions prevents foreshortened monocular Z-flip snaps
    segments = _shot_segments_from_mask(t_len, shot_cut_mask)
    if smooth_preset != "raw":
        for s0, s1 in segments:
            l_upper_arm_dir_u[s0:s1] = _limit_dir_angular_speed(l_upper_arm_dir_u[s0:s1], fps=fps, max_deg_per_sec=720.0)
            r_upper_arm_dir_u[s0:s1] = _limit_dir_angular_speed(r_upper_arm_dir_u[s0:s1], fps=fps, max_deg_per_sec=720.0)
            l_forearm_dir_u[s0:s1] = _limit_dir_angular_speed(l_forearm_dir_u[s0:s1], fps=fps, max_deg_per_sec=720.0)
            r_forearm_dir_u[s0:s1] = _limit_dir_angular_speed(r_forearm_dir_u[s0:s1], fps=fps, max_deg_per_sec=720.0)

    # 3. Root XZ reconstruction (static, moving-camera pan-compensated, or inplace lock)
    hips_u = j["hips"].copy()
    eff_cam_mode = camera_mode if camera_mode in ("static", "moving", "inplace") else ("static" if static_camera else "inplace")
    if eff_cam_mode == "inplace":
        hips_u[:, 0] = 0.0
        hips_u[:, 2] = REST_HIP_Z
    elif eff_cam_mode == "moving":
        # Remove low-frequency camera pan drift per shot while preserving authentic weight shifts & steps
        sigma_pan = max(6.0, 1.15 * fps)
        for s0, s1 in segments:
            seg_xz = np.stack([hips_u[s0:s1, 0], hips_u[s0:s1, 2] - REST_HIP_Z], axis=-1)
            if (s1 - s0) >= 8:
                pan_drift = _gaussian_smooth_1d(seg_xz, sigma_frames=sigma_pan)
                seg_rel = seg_xz - pan_drift
            else:
                seg_rel = seg_xz - np.median(seg_xz, axis=0, keepdims=True)
            seg_rel = _soft_contain_xz(seg_rel, min(max_root_xz, 0.55))
            hips_u[s0:s1, 0] = seg_rel[:, 0]
            hips_u[s0:s1, 2] = seg_rel[:, 1] + REST_HIP_Z
    else:
        recenter_dx = float(hips_u[0, 0])
        recenter_dz = float(hips_u[0, 2]) - REST_HIP_Z
        hips_u[:, 0] -= recenter_dx
        hips_u[:, 2] -= recenter_dz
        hips_u[:, 0] = np.clip(hips_u[:, 0], -max_root_xz, max_root_xz)
        hips_u[:, 2] = np.clip(hips_u[:, 2] - REST_HIP_Z, -max_root_xz, max_root_xz) + REST_HIP_Z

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

    # 5. Per-shot velocity-hysteresis stance-foot locking + paired anti-levitation & swing clearance
    l_ankle_u = np.empty_like(l_ankle_rebuilt)
    r_ankle_u = np.empty_like(r_ankle_rebuilt)
    l_stance = np.zeros(t_len, dtype=bool)
    r_stance = np.zeros(t_len, dtype=bool)
    for s0, s1 in segments:
        la_s, ls_s = solve_foot_locking(l_ankle_rebuilt[s0:s1], fps=fps, rest_ankle_y=REST_ANKLE_Y, blend_frames=5)
        ra_s, rs_s = solve_foot_locking(r_ankle_rebuilt[s0:s1], fps=fps, rest_ankle_y=REST_ANKLE_Y, blend_frames=5)
        la_s, ra_s = _apply_paired_grounding_and_clearance(la_s, ra_s, ls_s, rs_s, fps=fps, rest_ankle_y=REST_ANKLE_Y)
        l_ankle_u[s0:s1] = la_s
        r_ankle_u[s0:s1] = ra_s
        l_stance[s0:s1] = ls_s
        r_stance[s0:s1] = rs_s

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
    wrist_clearance_frames = 0
    l_clear_deltas = np.zeros_like(hips_u)
    r_clear_deltas = np.zeros_like(hips_u)

    for t in range(t_len):
        sh_r_d = c_right[t]
        sh_f_d = c_fwd[t]
        mid_sh_m = hips_u[t] + c_up[t] * TORSO_LEN

        for is_right, d_up, d_lo, h_wr, h_idx, h_mid, h_lit, h_conf, out_wr, out_pole, out_palm, out_fing, out_cdel in (
            (False, l_upper_arm_dir_u[t], l_forearm_dir_u[t],
             j["l_hand_wrist"][t], j["l_index_mcp"][t], j["l_middle_mcp"][t], j["l_little_mcp"][t], l_hand_conf[t],
             l_wrist_u, l_elbow_pole_u, l_palm_u, l_finger_u, l_clear_deltas),
            (True, r_upper_arm_dir_u[t], r_forearm_dir_u[t],
             j["r_hand_wrist"][t], j["r_index_mcp"][t], j["r_middle_mcp"][t], j["r_little_mcp"][t], r_hand_conf[t],
             r_wrist_u, r_elbow_pole_u, r_palm_u, r_finger_u, r_clear_deltas),
        ):
            sign = 1.0 if is_right else -1.0
            sh_m = mid_sh_m + sh_r_d * (sign * SHOULDER_HALF_W)
            el_m = sh_m + d_up * UPPER_ARM_LEN
            wr_m = el_m + d_lo * LOWER_ARM_LEN
            if skirt_clearance:
                wr_clear, w_cl = _compute_skirt_torso_wrist_clearance_u(wr_m, hips_u[t], mid_sh_m)
                if w_cl > 1e-4:
                    out_cdel[t] = (wr_clear - wr_m) * w_cl
                    wrist_clearance_frames += 1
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
            # Spin-safe singularity-free knee pole: project BOTH measured knee bend AND anatomical
            # pelvis-forward strictly perpendicular to the hip-to-ankle leg chord u_leg
            hip_m = hips_u[t] + p_right[t] * (sign * HIP_HALF_W) - p_up[t] * HIP_SOCKET_DY
            mid_leg = 0.5 * (hip_m + ank_m)
            leg_vec = ank_m - hip_m
            u_leg = _normalize(leg_vec) if np.linalg.norm(leg_vec) > 1e-4 else np.array([0.0, -1.0, 0.0])

            anat_dir = _normalize(h_fwd + h_right * (sign * 0.08))
            anat_perp = anat_dir - u_leg * float(np.dot(anat_dir, u_leg))
            if np.linalg.norm(anat_perp) < 1e-3:
                anat_perp = p_up[t] - u_leg * float(np.dot(p_up[t], u_leg))
            anat_unit = _normalize(anat_perp) if np.linalg.norm(anat_perp) > 1e-4 else h_fwd

            hk = kn_r - hip_r
            meas_perp = hk - u_leg * float(np.dot(hk, u_leg))
            mp_len = float(np.linalg.norm(meas_perp))
            if mp_len > 0.035:
                meas_unit = meas_perp / mp_len
                if float(np.dot(meas_unit, anat_unit)) > 0.15:
                    bw = _quintic(_clamp((mp_len - 0.035) / 0.085, 0.0, 1.0)) * 0.55
                    kp_raw = meas_unit * bw + anat_unit * (1.0 - bw)
                    kp_perp = kp_raw - u_leg * float(np.dot(kp_raw, u_leg))
                    kp_dir = _normalize(kp_perp) if np.linalg.norm(kp_perp) > 1e-4 else anat_unit
                else:
                    kp_dir = anat_unit
            else:
                kp_dir = anat_unit
            out_kpole[t] = mid_leg + kp_dir * 0.45

            toe_vec = np.array([toe_r[0] - heel_r[0], 0.0, toe_r[2] - heel_r[2]], dtype=np.float64)
            default_fwd = _normalize(h_fwd + h_right * (sign * 0.12))
            if np.linalg.norm(toe_vec) > 0.06 and float(np.dot(_normalize(toe_vec), h_fwd)) > 0.25:
                out_ffwd[t] = _normalize(_normalize(toe_vec) * 0.5 + default_fwd * 0.5)
            else:
                out_ffwd[t] = default_fwd

            lift = max(0.0, float(ank_m[1] - REST_ANKLE_Y))
            out_tpitch[t] = 0.0 if is_st else min(24.0, lift * 185.0)

    # Smooth skirt/torso wrist clearance deltas across time and apply to forearm dirs & wrists
    if skirt_clearance and wrist_clearance_frames > 0:
        l_cd_sm = _gaussian_smooth_1d(l_clear_deltas, sigma_frames=1.5)
        r_cd_sm = _gaussian_smooth_1d(r_clear_deltas, sigma_frames=1.5)
        for t in range(t_len):
            mid_sh_m = hips_u[t] + c_up[t] * TORSO_LEN
            for sign, cd, d_up_arr, d_lo_arr, wr_arr in (
                (-1.0, l_cd_sm[t], l_upper_arm_dir_u, l_forearm_dir_u, l_wrist_u),
                (1.0, r_cd_sm[t], r_upper_arm_dir_u, r_forearm_dir_u, r_wrist_u),
            ):
                if float(np.linalg.norm(cd)) <= 1e-5:
                    continue
                sh_m = mid_sh_m + c_right[t] * (sign * SHOULDER_HALF_W)
                el_m = sh_m + d_up_arr[t] * UPPER_ARM_LEN
                wr_new = wr_arr[t] + cd
                v_lo = wr_new - el_m
                if float(np.linalg.norm(v_lo)) > 0.06:
                    d_lo_arr[t] = _normalize(v_lo)
                    wr_arr[t] = el_m + d_lo_arr[t] * LOWER_ARM_LEN

    l_toe_pitch_deg = np.where(l_stance, 0.0, _gaussian_smooth_1d(l_toe_pitch_deg, sigma_frames=1.2))
    r_toe_pitch_deg = np.where(r_stance, 0.0, _gaussian_smooth_1d(r_toe_pitch_deg, sigma_frames=1.2))

    # Per-shot geodesic rate limiting on palm, finger & foot-forward directions prevents edge-on hand twist flips
    l_foot_dir_u = _normalize_hold_prev(l_foot_dir_u, [0, 0, 1])
    r_foot_dir_u = _normalize_hold_prev(r_foot_dir_u, [0, 0, 1])
    l_palm_u = _normalize_hold_prev(l_palm_u, [0, -1, 0])
    r_palm_u = _normalize_hold_prev(r_palm_u, [0, -1, 0])
    l_finger_u = _normalize_hold_prev(l_finger_u, [-1, 0, 0])
    r_finger_u = _normalize_hold_prev(r_finger_u, [1, 0, 0])
    if smooth_preset != "raw":
        for s0, s1 in segments:
            l_palm_u[s0:s1] = _limit_dir_angular_speed(l_palm_u[s0:s1], fps=fps, max_deg_per_sec=600.0)
            r_palm_u[s0:s1] = _limit_dir_angular_speed(r_palm_u[s0:s1], fps=fps, max_deg_per_sec=600.0)
            l_finger_u[s0:s1] = _limit_dir_angular_speed(l_finger_u[s0:s1], fps=fps, max_deg_per_sec=720.0)
            r_finger_u[s0:s1] = _limit_dir_angular_speed(r_finger_u[s0:s1], fps=fps, max_deg_per_sec=720.0)
            l_foot_dir_u[s0:s1] = _limit_dir_angular_speed(l_foot_dir_u[s0:s1], fps=fps, max_deg_per_sec=600.0)
            r_foot_dir_u[s0:s1] = _limit_dir_angular_speed(r_foot_dir_u[s0:s1], fps=fps, max_deg_per_sec=600.0)
            # Re-orthogonalize palm against finger after independent rate limiting
            for p_arr, f_arr in ((l_palm_u, l_finger_u), (r_palm_u, r_finger_u)):
                p_sub = p_arr[s0:s1] - f_arr[s0:s1] * np.sum(p_arr[s0:s1] * f_arr[s0:s1], axis=-1, keepdims=True)
                p_arr[s0:s1] = _normalize_hold_prev(p_sub, [0, -1, 0])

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
        "wrist_clearance_frames": int(wrist_clearance_frames),
    }


def _bridge_shot_cuts_solved(
    solved: Dict[str, np.ndarray],
    shot_cut_mask: Optional[np.ndarray],
    bridge_radius: int = 3,
    fps: float = 30.0,
    max_spin_deg_per_sec: float = 540.0,
) -> Tuple[Dict[str, np.ndarray], int]:
    """
    Applies a turn-safe, singularity-free C1 quintic geodesic SLERP pose bridge across every
    interior camera shot cut:
      - Dynamically scales bridge width to honor `max_spin_deg_per_sec` even on 180-deg cuts;
      - Spherically interpolates unit direction vectors (no zero-crossing snap on antipodal vectors);
      - Recomputes knee/elbow poles & pelvis reach on bridged frames so poles never collapse onto the limb chord.
    """
    t_len = solved["hips_offset_u"].shape[0]
    if shot_cut_mask is None or len(shot_cut_mask) != t_len:
        return solved, 0
    cuts = [int(i) for i in np.where(np.asarray(shot_cut_mask, dtype=bool))[0] if 1 <= i < t_len - 1]
    if not cuts:
        return solved, 0

    out = {k: v.copy() for k, v in solved.items()}
    quat_keys = {"q_pelvis_b", "q_chest_b", "q_head_b"}
    horiz_dir_keys = {"l_foot_fwd_u", "r_foot_fwd_u", "l_palm_u", "r_palm_u", "l_finger_u", "r_finger_u"}
    limb_dir_keys = {
        "l_upper_arm_dir_u", "r_upper_arm_dir_u", "l_forearm_dir_u", "r_forearm_dir_u",
        "l_thigh_dir_u", "r_thigh_dir_u", "l_shin_dir_u", "r_shin_dir_u",
    }
    bool_keys = {"l_stance", "r_stance"}
    bridged_mask = np.zeros(t_len, dtype=bool)

    bridged = 0
    base_rad = max(2, int(bridge_radius), int(round(0.10 * max(1.0, float(fps)))))
    max_step_deg = (float(max_spin_deg_per_sec) / max(1.0, float(fps))) if max_spin_deg_per_sec > 0.0 else 0.0
    max_allowed_rad = max(base_rad, int(round(0.45 * max(1.0, float(fps)))))

    for c_i, cut_idx in enumerate(cuts):
        prev_bound = (cuts[c_i - 1] + cut_idx) // 2 if c_i > 0 else 0
        next_bound = (cut_idx + cuts[c_i + 1]) // 2 if c_i + 1 < len(cuts) else (t_len - 1)

        # Measure angular discontinuity at the cut to size a turn-safe bridge radius
        max_cut_ang = 0.0
        for qk in quat_keys:
            if qk in out:
                dot = _clamp(abs(float(np.dot(out[qk][cut_idx - 1], out[qk][cut_idx]))), 0.0, 1.0)
                max_cut_ang = max(max_cut_ang, math.degrees(2.0 * math.acos(dot)))
        req_rad = base_rad
        if max_step_deg > 1e-3 and max_cut_ang > max_step_deg:
            # Quintic peak derivative at midpoint is 1.875 / (2 * rad)
            spin_rad = int(math.ceil((1.875 * max_cut_ang) / (2.0 * max_step_deg)))
            req_rad = min(max_allowed_rad, max(base_rad, spin_rad))

        lo = max(prev_bound, cut_idx - req_rad)
        hi = min(next_bound, cut_idx + req_rad)
        if hi <= lo + 1:
            continue
        bridged += 1
        bridged_mask[lo + 1 : hi] = True
        span = float(hi - lo)
        for k, arr in out.items():
            if k in bool_keys:
                arr[lo + 1 : hi] = False
            elif k in quat_keys:
                qa = arr[lo].copy()
                qb = arr[hi].copy()
                for f in range(lo + 1, hi):
                    u = _quintic((f - lo) / span)
                    arr[f] = _slerp_pair(qa, qb, u)
                out[k] = _align_quat_hemisphere(arr)
            elif k in horiz_dir_keys or k in limb_dir_keys:
                va = arr[lo].copy()
                vb = arr[hi].copy()
                fb_ax = (0.0, 1.0, 0.0) if k in horiz_dir_keys else (1.0, 0.0, 0.0)
                for f in range(lo + 1, hi):
                    u = _quintic((f - lo) / span)
                    arr[f] = _slerp_unit_vec_pair(va, vb, u, fallback_axis=fb_ax)
            else:
                va = arr[lo].copy()
                vb = arr[hi].copy()
                for f in range(lo + 1, hi):
                    u = _quintic((f - lo) / span)
                    arr[f] = va * (1.0 - u) + vb * u

    out["l_ankle_u"][:, 1] = np.maximum(REST_ANKLE_Y, out["l_ankle_u"][:, 1])
    out["r_ankle_u"][:, 1] = np.maximum(REST_ANKLE_Y, out["r_ankle_u"][:, 1])

    # Recompute knee & elbow poles cleanly on bridged frames so 180-deg cuts never collapse poles onto limb chords
    if bool(np.any(bridged_mask)):
        p_r, p_u, p_f = _blender_quat_to_unity_axes(out["q_pelvis_b"])
        c_r, c_u, c_f = _blender_quat_to_unity_axes(out["q_chest_b"])
        hips_u = np.stack([
            out["hips_offset_u"][:, 0],
            out["hips_offset_u"][:, 1] + REST_HIPS_Y,
            out["hips_offset_u"][:, 2] + REST_HIP_Z,
        ], axis=-1)
        for f in np.where(bridged_mask)[0]:
            h_fwd = np.array([p_f[f, 0], 0.0, p_f[f, 2]], dtype=np.float64)
            h_fwd = _normalize(h_fwd) if float(np.linalg.norm(h_fwd)) > 1e-4 else np.array([0.0, 0.0, 1.0])
            h_right = np.array([p_r[f, 0], 0.0, p_r[f, 2]], dtype=np.float64)
            h_right = _normalize(h_right) if float(np.linalg.norm(h_right)) > 1e-4 else np.array([1.0, 0.0, 0.0])
            for sign, ank_key, kp_key in ((-1.0, "l_ankle_u", "l_knee_pole_u"), (1.0, "r_ankle_u", "r_knee_pole_u")):
                hip_m = hips_u[f] + p_r[f] * (sign * HIP_HALF_W) - p_u[f] * HIP_SOCKET_DY
                ank_m = out[ank_key][f]
                mid_leg = 0.5 * (hip_m + ank_m)
                leg_vec = ank_m - hip_m
                u_leg = _normalize(leg_vec) if float(np.linalg.norm(leg_vec)) > 1e-4 else np.array([0.0, -1.0, 0.0])
                anat_dir = _normalize(h_fwd + h_right * (sign * 0.08))
                kp_perp = anat_dir - u_leg * float(np.dot(anat_dir, u_leg))
                if float(np.linalg.norm(kp_perp)) < 1e-3:
                    kp_perp = p_u[f] - u_leg * float(np.dot(p_u[f], u_leg))
                kp_dir = _normalize(kp_perp) if float(np.linalg.norm(kp_perp)) > 1e-4 else h_fwd
                out[kp_key][f] = mid_leg + kp_dir * 0.45

            mid_sh_m = hips_u[f] + c_u[f] * TORSO_LEN
            for sign, ua_k, fa_k, wr_k, ep_k in (
                (-1.0, "l_upper_arm_dir_u", "l_forearm_dir_u", "l_wrist_u", "l_elbow_pole_u"),
                (1.0, "r_upper_arm_dir_u", "r_forearm_dir_u", "r_wrist_u", "r_elbow_pole_u"),
            ):
                sh_m = mid_sh_m + c_r[f] * (sign * SHOULDER_HALF_W)
                el_m = sh_m + out[ua_k][f] * UPPER_ARM_LEN
                wr_m = el_m + out[fa_k][f] * LOWER_ARM_LEN
                out[wr_k][f] = wr_m
                mid_sw = 0.5 * (sh_m + wr_m)
                meas_pole = el_m - mid_sw
                anat_pole = c_r[f] * (sign * 0.28) + np.array([0.0, -0.22, 0.0]) - c_f[f] * 0.22
                pole_dir = _normalize(meas_pole / float(np.linalg.norm(meas_pole)) * 0.72 + _normalize(anat_pole) * 0.28) if float(np.linalg.norm(meas_pole)) > 0.045 else _normalize(anat_pole)
                out[ep_k][f] = mid_sw + pole_dir * 0.35

    return out, bridged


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
            out[k] = _squad_series(arr, t_rel, t_query)
        elif k in bool_keys:
            idx = np.clip(np.round(np.interp(t_query, t_rel, np.arange(len(t_rel)))).astype(int), 0, len(t_rel) - 1)
            out[k] = arr[idx].astype(bool)
        elif arr.ndim == 1:
            out[k] = _monotone_hermite_1d(t_rel, arr.astype(np.float64), t_query)
        elif arr.ndim == 2:
            cols = [_monotone_hermite_1d(t_rel, arr[:, c].astype(np.float64), t_query) for c in range(arr.shape[1])]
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

    if "expr_arkit52" in out and out["expr_arkit52"].ndim == 2 and out["expr_arkit52"].shape[1] == len(CANONICAL_ARKIT52_NAMES):
        ark = out["expr_arkit52"].copy()
        for kl, kr in ARKIT52_MIRROR_PAIRS:
            il = ARKIT52_NAME_TO_IDX[kl]
            ir = ARKIT52_NAME_TO_IDX[kr]
            tmp_col = ark[:, il].copy()
            ark[:, il] = ark[:, ir]
            ark[:, ir] = tmp_col
        out["expr_arkit52"] = ark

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
        "expr_blink_left", "expr_blink_right", "expr_aa", "expr_oh", "expr_arkit52",
    ):
        if ak in out:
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

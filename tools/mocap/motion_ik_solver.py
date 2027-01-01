"""
Quaternion math, rotation cleanup (yaw-jump rejection, angular speed caps, SQUAD/SLERP),
stance-foot locking, pelvis-reach pass, body-frame & limb IK solvers, shot-cut bridging,
pose-space resampling, and cyclic loop-seam pose blending.
(tools/mocap/motion_ik_solver.py)
"""

from __future__ import annotations

import math
import sys
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

import numpy as np
from scipy.signal import savgol_filter

if __package__:
    from .motion_arkit52 import (
        SMOOTH_PRESETS,
        _align_quat_hemisphere,
        _clamp,
        _gaussian_smooth_1d,
        _normalize,
        _normalize_hold_prev,
        _quat_norm,
        _quintic,
        _rolling_percentile_1d,
        _shot_segments_from_mask,
        butterworth_zero_phase,
        one_euro_filter_series,
    )
    from .motion_loaders import (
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
    )
else:
    _MOCAP_DIR = str(Path(__file__).resolve().parent)
    if _MOCAP_DIR not in sys.path:
        sys.path.insert(0, _MOCAP_DIR)
    from motion_arkit52 import (
        SMOOTH_PRESETS,
        _align_quat_hemisphere,
        _clamp,
        _gaussian_smooth_1d,
        _normalize,
        _normalize_hold_prev,
        _quat_norm,
        _quintic,
        _rolling_percentile_1d,
        _shot_segments_from_mask,
        butterworth_zero_phase,
        one_euro_filter_series,
    )
    from motion_loaders import (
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
    )


# ---------------------------------------------------------------------------
# Quaternion Math & Rotation Cleanup
# ---------------------------------------------------------------------------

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


def _quat_to_rotvec(q: np.ndarray) -> np.ndarray:
    return 2.0 * _quat_log(q)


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


# ---------------------------------------------------------------------------
# Cyclic Loop-Seam Pose Blending
# ---------------------------------------------------------------------------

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

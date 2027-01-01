"""
ARKit-52 facial expression extraction, 30-finger hand features, sagittal mirroring,
signal filtering (Hampel, One-Euro, Butterworth, confidence pre-blend), L/R swap recovery,
and shared vector/time-series primitives for the mocap motion solver.
(tools/mocap/motion_arkit52.py)
"""

from __future__ import annotations

import math
from typing import Dict, List, Optional, Sequence, Tuple

import numpy as np
from scipy.signal import butter, filtfilt, savgol_filter

COCO_FACE_START = 23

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
# Shared Vector, Scalar, Hemisphere & Time-Series Primitives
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
# L/R Label Swap Recovery (Bone-Length & Velocity Consistency)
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
# Hand (30-Finger) & Facial (EAR/MAR + ARKit-52) Feature Extraction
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
# Sagittal Mirroring (Body + 30-Finger + ARKit-52 L/R Pairs)
# ---------------------------------------------------------------------------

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

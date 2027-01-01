"""
Mocap reference constants, audio BPM estimation, and canonical Unity-space pose loaders
(RTMW3D 133-keypoint & SMPL/GVHMR `.npz` backends).
(tools/mocap/motion_loaders.py)
"""

from __future__ import annotations

import math
import sys
import wave
from pathlib import Path
from typing import Dict, Optional

import numpy as np

if __package__:
    from .motion_arkit52 import (
        CANONICAL_ARKIT52_NAMES,
        COCO_FACE_START,
        RELAXED_CURLS,
        RELAXED_SPLAYS,
        RELAXED_THUMB_OPP,
        SMOOTH_PRESETS,
        _clamp,
        _extract_hand_features_rtmw3d,
        _gaussian_smooth_1d,
        _normalize,
        _normalize_hold_prev,
        _rolling_percentile_1d,
        _shot_segments_from_mask,
        extract_arkit52_expressions_rtmw3d,
        extract_face_expressions_rtmw3d,
        interpolate_low_confidence,
    )
else:
    _MOCAP_DIR = str(Path(__file__).resolve().parent)
    if _MOCAP_DIR not in sys.path:
        sys.path.insert(0, _MOCAP_DIR)
    from motion_arkit52 import (
        CANONICAL_ARKIT52_NAMES,
        COCO_FACE_START,
        RELAXED_CURLS,
        RELAXED_SPLAYS,
        RELAXED_THUMB_OPP,
        SMOOTH_PRESETS,
        _clamp,
        _extract_hand_features_rtmw3d,
        _gaussian_smooth_1d,
        _normalize,
        _normalize_hold_prev,
        _rolling_percentile_1d,
        _shot_segments_from_mask,
        extract_arkit52_expressions_rtmw3d,
        extract_face_expressions_rtmw3d,
        interpolate_low_confidence,
    )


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
COCO_L_HAND_START = 91
COCO_R_HAND_START = 112


# ---------------------------------------------------------------------------
# Audio BPM Estimation
# ---------------------------------------------------------------------------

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

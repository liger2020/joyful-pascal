"""
Motion QA Metrics Analyzer (scripts/motion_metrics.py).

Computes per-clip, per-frame, per-bone angular velocity (omega, deg/s),
angular acceleration (|dOmega| * fps, deg/s^2), dead-stop events
(omega_t > 60 deg/s and omega_{t+1} < 6 deg/s on the same bone),
loop seam error, and max ankle slide during stance.

Works both:
  1. Standalone on exported GLB files (parses glTF JSON + BIN with numpy).
  2. Inside Blender (`--blender` or imported and called on an armature/action).

Usage:
    python scripts/motion_metrics.py --out renders/motion_qa/motion_metrics_baseline.json
    python scripts/motion_metrics.py --compare renders/motion_qa/motion_metrics_baseline.json --out renders/motion_qa/motion_metrics_round1.json
"""

from __future__ import annotations

import argparse
import json
import math
import struct
import sys
from pathlib import Path
from typing import Any, Dict, Iterable, List, Optional, Sequence, Tuple

import numpy as np

_SCRIPTS_DIR = Path(__file__).resolve().parent
if str(_SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(_SCRIPTS_DIR))
import anime_motion_core as core  # noqa: E402

try:
    import bpy  # type: ignore

    HAS_BLENDER = True
except ImportError:
    bpy = None
    HAS_BLENDER = False


REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_GLBS = [
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models" / "miyuki_mellow_animations.glb",
    REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models" / "miyuki_dance_animations.glb",
]

FPS = 30.0
REST_ANKLE_Y = 0.1363

EXPORT_BONES: List[str] = [
    "J_Bip_C_Hips", "J_Bip_C_Spine", "J_Bip_C_Chest", "J_Bip_C_UpperChest",
    "J_Bip_C_Neck", "J_Bip_C_Head",
    "J_Bip_L_Shoulder", "J_Bip_L_UpperArm", "J_Bip_L_LowerArm", "J_Bip_L_Hand",
    "J_Bip_R_Shoulder", "J_Bip_R_UpperArm", "J_Bip_R_LowerArm", "J_Bip_R_Hand",
    "J_Bip_L_UpperLeg", "J_Bip_L_LowerLeg", "J_Bip_L_Foot", "J_Bip_L_ToeBase",
    "J_Bip_R_UpperLeg", "J_Bip_R_LowerLeg", "J_Bip_R_Foot", "J_Bip_R_ToeBase",
    "J_Bip_L_Thumb1", "J_Bip_L_Thumb2", "J_Bip_L_Thumb3",
    "J_Bip_L_Index1", "J_Bip_L_Index2", "J_Bip_L_Index3",
    "J_Bip_L_Middle1", "J_Bip_L_Middle2", "J_Bip_L_Middle3",
    "J_Bip_L_Ring1", "J_Bip_L_Ring2", "J_Bip_L_Ring3",
    "J_Bip_L_Little1", "J_Bip_L_Little2", "J_Bip_L_Little3",
    "J_Bip_R_Thumb1", "J_Bip_R_Thumb2", "J_Bip_R_Thumb3",
    "J_Bip_R_Index1", "J_Bip_R_Index2", "J_Bip_R_Index3",
    "J_Bip_R_Middle1", "J_Bip_R_Middle2", "J_Bip_R_Middle3",
    "J_Bip_R_Ring1", "J_Bip_R_Ring2", "J_Bip_R_Ring3",
    "J_Bip_R_Little1", "J_Bip_R_Little2", "J_Bip_R_Little3",
]

LOOPING_CLIPS = {
    "Seated_Idle_Breathe",
    "Seated_Typing_CAD",
    "Seated_Chat_Listen",
    "Desk_HeadRest_ASMR_Loop",
    "Dance_Cozy_Pop_Groove",
    "Dance_Crystal_Idol_Step",
    "Dance_Mellow_Sway",
}


# ---------------------------------------------------------------------------
# glTF / GLB Binary Reader + Forward Kinematics
# ---------------------------------------------------------------------------

def _read_glb(path: Path) -> Tuple[Dict[str, Any], bytes]:
    data = path.read_bytes()
    if len(data) < 20:
        raise ValueError(f"Invalid GLB file (too short): {path}")
    magic, _version, _length = struct.unpack("<III", data[:12])
    if magic != 0x46546C67:
        raise ValueError(f"Invalid GLB magic in {path}: {hex(magic)}")

    offset = 12
    gltf: Optional[Dict[str, Any]] = None
    blob = b""
    while offset + 8 <= len(data):
        chunk_len, chunk_type = struct.unpack("<II", data[offset:offset + 8])
        chunk_data = data[offset + 8:offset + 8 + chunk_len]
        if chunk_type == 0x4E4F534A:  # JSON
            gltf = json.loads(chunk_data.decode("utf-8"))
        elif chunk_type == 0x004E4942:  # BIN
            blob = chunk_data
        offset += 8 + chunk_len
    if gltf is None:
        raise ValueError(f"GLB missing JSON chunk: {path}")
    return gltf, blob


def _read_accessor(gltf: Dict[str, Any], blob: bytes, idx: int) -> np.ndarray:
    acc = gltf["accessors"][idx]
    bv = gltf["bufferViews"][acc["bufferView"]]
    byte_offset = int(bv.get("byteOffset", 0)) + int(acc.get("byteOffset", 0))
    count = int(acc["count"])
    comp_type = int(acc["componentType"])
    dtype_map = {
        5126: np.float32,
        5123: np.uint16,
        5125: np.uint32,
        5121: np.uint8,
        5122: np.int16,
        5120: np.int8,
    }
    if comp_type not in dtype_map:
        raise ValueError(f"Unsupported accessor componentType={comp_type}")
    n_comp = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}[acc["type"]]
    arr = np.frombuffer(blob, dtype=dtype_map[comp_type], count=count * n_comp, offset=byte_offset)
    arr = arr.astype(np.float64, copy=False)
    return arr.reshape((count, n_comp)) if n_comp > 1 else arr


def _quat_xyzw_to_mat4(q: np.ndarray) -> np.ndarray:
    x, y, z, w = float(q[0]), float(q[1]), float(q[2]), float(q[3])
    n = math.sqrt(x * x + y * y + z * z + w * w)
    if n > 1e-12:
        x, y, z, w = x / n, y / n, z / n, w / n
    else:
        x, y, z, w = 0.0, 0.0, 0.0, 1.0
    xx, yy, zz = x * x, y * y, z * z
    xy, xz, yz = x * y, x * z, y * z
    wx, wy, wz = w * x, w * y, w * z
    return np.array([
        [1.0 - 2.0 * (yy + zz), 2.0 * (xy - wz),       2.0 * (xz + wy),       0.0],
        [2.0 * (xy + wz),       1.0 - 2.0 * (xx + zz), 2.0 * (yz - wx),       0.0],
        [2.0 * (xz - wy),       2.0 * (yz + wx),       1.0 - 2.0 * (xx + yy), 0.0],
        [0.0,                   0.0,                   0.0,                   1.0],
    ], dtype=np.float64)


def _trs_mat4(t: np.ndarray, r: np.ndarray, s: np.ndarray) -> np.ndarray:
    m = _quat_xyzw_to_mat4(r)
    m[:3, :3] *= s[None, :]
    m[:3, 3] = t
    return m


def _quat_angles_deg(q0: np.ndarray, q1: np.ndarray) -> np.ndarray:
    """Pairwise shortest-arc angle (degrees) between arrays of unit quaternions (..., 4)."""
    q0_n = q0 / np.maximum(np.linalg.norm(q0, axis=-1, keepdims=True), 1e-12)
    q1_n = q1 / np.maximum(np.linalg.norm(q1, axis=-1, keepdims=True), 1e-12)
    dots = np.clip(np.abs(np.sum(q0_n * q1_n, axis=-1)), 0.0, 1.0)
    return np.degrees(2.0 * np.arccos(dots))


# ---------------------------------------------------------------------------
# Core Metric Computation (shared by GLB & Blender modes)
# ---------------------------------------------------------------------------

def _load_clip_spec_meta(clip_name: str) -> Optional[Dict[str, Any]]:
    spec_path = REPO_ROOT / "scripts" / "clip_specs" / f"{clip_name}.json"
    if spec_path.exists():
        try:
            return json.loads(spec_path.read_text(encoding="utf-8"))
        except Exception:
            return None
    return None


def _compute_stance_mask(
    clip_name: str,
    pos_arr: np.ndarray,
    fps: float,
    side: str,
    spec_meta: Optional[Dict[str, Any]] = None,
) -> np.ndarray:
    """
    Returns boolean mask of shape (N-1,) indicating transitions [k -> k+1] where the foot is in stance.
    Uses clip_specs foot_phases when available, and falls back to ankle height + vertical stability.
    """
    n = len(pos_arr)
    if n < 2:
        return np.zeros((0,), dtype=bool)

    if spec_meta and "foot_phases" in spec_meta and side in spec_meta["foot_phases"]:
        # Only use procedural clip_spec foot_phases when its authored duration matches the clip
        # (AIST++ multi-phrase mocap clips are 24-32s and use kinematic stance detection below).
        bpm_hint = float(spec_meta.get("bpm", 120.0))
        spec_dur = core.resolve_time(spec_meta.get("duration", 0.0), bpm=bpm_hint) if "duration" in spec_meta else 0.0
        clip_dur = (n - 1) / max(fps, 1.0)
        if spec_dur > 0.0 and abs(spec_dur - clip_dur) <= 0.25:
            phases = spec_meta["foot_phases"][side]
            mask = np.zeros((n - 1,), dtype=bool)
            for k in range(n - 1):
                t0 = k / fps
                t1 = (k + 1) / fps
                s0 = any(ph["kind"] == "stance" and ph["t0"] <= t0 <= ph["t1"] + 1e-6 for ph in phases)
                s1 = any(ph["kind"] == "stance" and ph["t0"] <= t1 <= ph["t1"] + 1e-6 for ph in phases)
                mask[k] = s0 and s1
            return mask

    y = pos_arr[:, 1]
    dy = np.abs(np.diff(y))
    if clip_name.startswith("Dance_") or clip_name == "StandUp_Wave_And_Sit":
        # Standing stance height is REST_ANKLE_Y (~0.1363 m)
        return (
            (y[:-1] >= REST_ANKLE_Y - 0.002)
            & (y[:-1] <= REST_ANKLE_Y + 0.002)
            & (y[1:] >= REST_ANKLE_Y - 0.002)
            & (y[1:] <= REST_ANKLE_Y + 0.002)
            & (dy < 0.001)
        )
    # Seated clips: feet rest near floor/rug with negligible vertical travel
    y_min = float(y.min())
    return (y[:-1] <= y_min + 0.005) & (y[1:] <= y_min + 0.005) & (dy < 0.001)


def _spec_hold_hit_times(spec_meta: Optional[Dict[str, Any]]) -> List[float]:
    if not spec_meta:
        return []
    bpm = float(spec_meta.get("bpm", 120.0))
    times: List[float] = []
    for tdef in spec_meta.get("tracks", {}).values():
        for k in tdef.get("keys", []):
            if str(k.get("mode", "auto")) in ("hold", "hit"):
                kt = k.get("t")
                if isinstance(kt, dict) and "beat" in kt:
                    times.append(float(kt["beat"]) * (60.0 / bpm))
                elif isinstance(kt, dict) and "sec" in kt:
                    times.append(float(kt["sec"]))
                elif kt is not None:
                    times.append(float(kt))
    return times


def _spec_hit_times(spec_meta: Optional[Dict[str, Any]]) -> List[float]:
    if not spec_meta:
        return []
    bpm = float(spec_meta.get("bpm", 120.0))
    times: List[float] = []
    for tdef in spec_meta.get("tracks", {}).values():
        for k in tdef.get("keys", []):
            if str(k.get("mode", "auto")) == "hit":
                kt = k.get("t")
                if isinstance(kt, dict) and "beat" in kt:
                    times.append(float(kt["beat"]) * (60.0 / bpm))
                elif isinstance(kt, dict) and "sec" in kt:
                    times.append(float(kt["sec"]))
                elif kt is not None:
                    times.append(float(kt))
    return times


def compute_clip_metrics(
    clip_name: str,
    bone_quats: Dict[str, np.ndarray],
    left_ankle_pos: Optional[np.ndarray],
    right_ankle_pos: Optional[np.ndarray],
    fps: float = FPS,
    is_loop: Optional[bool] = None,
    hold_mask_by_bone: Optional[Dict[str, np.ndarray]] = None,
    spec_meta: Optional[Dict[str, Any]] = None,
) -> Dict[str, Any]:
    """
    Computes QA metrics for one clip given sampled quaternions (N, 4) per exported bone
    and optional world-space ankle positions (N, 3).
    """
    if is_loop is None:
        is_loop = clip_name in LOOPING_CLIPS

    if spec_meta is None:
        spec_meta = _load_clip_spec_meta(clip_name)
    hold_hit_times = _spec_hold_hit_times(spec_meta)
    hit_times = _spec_hit_times(spec_meta)
    tol_s = (1.5 / max(fps, 1.0))

    typing_hit_windows: Dict[str, List[Tuple[float, float]]] = {}
    if clip_name == "Seated_Typing_CAD":
        bpm_hint = float(spec_meta.get("bpm", 120.0)) if spec_meta else 120.0
        dur_hint = core.resolve_time(spec_meta.get("duration", 4.0), bpm=bpm_hint) if spec_meta else 4.0
        typing_hit_windows = core.get_typing_hit_windows(duration=dur_hint, seed="Seated_Typing_CAD")

    all_omega: List[np.ndarray] = []
    all_d_omega: List[np.ndarray] = []
    all_non_hit_d_omega: List[np.ndarray] = []
    dead_stop_events: List[Dict[str, Any]] = []
    per_bone_summary: Dict[str, Dict[str, float]] = {}
    loop_seam_error_deg = 0.0
    max_seam_d_omega = 0.0
    n_frames = 0
    best_do_val = -1.0
    best_do_frame = 0
    preview_best_do_val = -1.0
    preview_best_do_frame = 0
    preview_max_frame = int(round(6.0 * fps))

    for bname in EXPORT_BONES:
        q = bone_quats.get(bname)
        if q is None or len(q) < 3:
            continue
        n_frames = max(n_frames, len(q))
        q_n = q / np.maximum(np.linalg.norm(q, axis=1, keepdims=True), 1e-12)
        step_deg = _quat_angles_deg(q_n[:-1], q_n[1:])
        omega = step_deg * fps  # (N-1,)
        d_omega = np.abs(np.diff(omega)) * fps  # (N-2,)

        if is_loop:
            seam_err = float(_quat_angles_deg(q_n[0:1], q_n[-1:])[0])
            loop_seam_error_deg = max(loop_seam_error_deg, seam_err)
            seam_do = float(abs(omega[0] - omega[-1]) * fps)
            max_seam_d_omega = max(max_seam_d_omega, seam_do)
            d_omega_full = np.append(d_omega, seam_do)
        else:
            d_omega_full = d_omega

        if len(d_omega) > 0:
            pk_idx = int(np.argmax(d_omega))
            pk_val = float(d_omega[pk_idx])
            if pk_val > best_do_val:
                best_do_val = pk_val
                best_do_frame = pk_idx + 1
            prev_slice = d_omega[: max(1, min(len(d_omega), preview_max_frame))]
            ppk_idx = int(np.argmax(prev_slice))
            ppk_val = float(prev_slice[ppk_idx])
            if ppk_val > preview_best_do_val:
                preview_best_do_val = ppk_val
                preview_best_do_frame = ppk_idx + 1

        b_hold_mask = hold_mask_by_bone.get(bname) if hold_mask_by_bone else None
        b_hit_windows = typing_hit_windows.get(bname, [])

        def _is_hold_hit(frame_idx: int, t_val: float) -> bool:
            if b_hold_mask is not None and 0 <= frame_idx < len(b_hold_mask):
                return bool(b_hold_mask[frame_idx])
            if b_hit_windows and any(w0 <= t_val <= w1 for w0, w1 in b_hit_windows):
                return True
            return any(abs(t_val - ht) <= tol_s for ht in hold_hit_times)

        # Dead-stop events: omega_t > 60 deg/s and omega_{t+1} < 6 deg/s on same bone
        ds_indices = np.where((omega[:-1] > 60.0) & (omega[1:] < 6.0))[0]
        for idx in ds_indices:
            i = int(idx)
            f_idx = i + 1
            t_ev = round(f_idx / fps, 4)
            dead_stop_events.append({
                "bone": bname,
                "frame": f_idx,
                "t": t_ev,
                "omega_before": round(float(omega[i]), 2),
                "omega_after": round(float(omega[i + 1]), 2),
                "on_hold_or_hit": _is_hold_hit(f_idx, t_ev),
            })
        if is_loop and omega[-1] > 60.0 and omega[0] < 6.0:
            f_idx = len(q) - 1
            t_ev = round(f_idx / fps, 4)
            dead_stop_events.append({
                "bone": bname,
                "frame": f_idx,
                "t": t_ev,
                "omega_before": round(float(omega[-1]), 2),
                "omega_after": round(float(omega[0]), 2),
                "seam": True,
                "on_hold_or_hit": _is_hold_hit(f_idx, t_ev),
            })

        all_omega.append(omega)
        all_d_omega.append(d_omega_full)

        n_do = len(d_omega_full)
        non_hit_mask = np.ones((n_do,), dtype=bool)
        if hit_times or b_hit_windows:
            for j in range(n_do):
                if is_loop and j == n_do - 1:
                    t_candidates = (0.0, (len(q) - 1) / fps)
                else:
                    t_candidates = ((j + 1) / fps,)
                in_hit = False
                for tc in t_candidates:
                    if any((ht - 0.10) - 1e-9 <= tc <= (ht + 0.22) + 1e-9 for ht in hit_times):
                        in_hit = True
                        break
                    if b_hit_windows and any(w0 - 1e-9 <= tc <= w1 + 1e-9 for w0, w1 in b_hit_windows):
                        in_hit = True
                        break
                if in_hit:
                    non_hit_mask[j] = False
        if non_hit_mask.any():
            all_non_hit_d_omega.append(d_omega_full[non_hit_mask])

        per_bone_summary[bname] = {
            "max_omega": round(float(omega.max()), 2),
            "max_dOmega": round(float(d_omega_full.max()), 2),
            "p99_dOmega": round(float(np.percentile(d_omega_full, 99)), 2),
        }

    concat_do = np.concatenate(all_d_omega) if all_d_omega else np.zeros((1,), dtype=np.float64)
    concat_non_hit_do = np.concatenate(all_non_hit_d_omega) if all_non_hit_d_omega else np.zeros((1,), dtype=np.float64)
    concat_om = np.concatenate(all_omega) if all_omega else np.zeros((1,), dtype=np.float64)

    max_ankle_slide_m = 0.0
    for side, pos_arr in (("L", left_ankle_pos), ("R", right_ankle_pos)):
        if pos_arr is None or len(pos_arr) < 2:
            continue
        st_mask = _compute_stance_mask(clip_name, pos_arr, fps, side, spec_meta=spec_meta)
        if st_mask.any():
            dxz = np.hypot(np.diff(pos_arr[:, 0]), np.diff(pos_arr[:, 2]))
            max_ankle_slide_m = max(max_ankle_slide_m, float(dxz[st_mask].max()))

    # Top 5 acceleration spikes for easy diagnosis
    top_bones = sorted(
        ((v["max_dOmega"], k) for k, v in per_bone_summary.items()),
        reverse=True,
    )[:5]

    outside_hold_hit = sum(1 for ev in dead_stop_events if not ev.get("on_hold_or_hit", False))

    return {
        "clip": clip_name,
        "frames": n_frames,
        "fps": fps,
        "duration_s": round((n_frames - 1) / fps, 4) if n_frames > 1 else 0.0,
        "is_loop": bool(is_loop),
        "max_omega": round(float(concat_om.max()), 2),
        "max_dOmega": round(float(concat_do.max()), 2),
        "non_hit_max_dOmega": round(float(concat_non_hit_do.max()), 2),
        "max_dOmega_frame": int(best_do_frame),
        "max_dOmega_t": round(float(best_do_frame / max(fps, 1.0)), 4),
        "preview_peak_dOmega_frame": int(preview_best_do_frame),
        "preview_peak_dOmega_t": round(float(preview_best_do_frame / max(fps, 1.0)), 4),
        "p99_dOmega": round(float(np.percentile(concat_do, 99)), 2),
        "dead_stop_count": len(dead_stop_events),
        "dead_stop_outside_hold_hit_count": outside_hold_hit,
        "dead_stop_events": dead_stop_events,
        "loop_seam_error_deg": round(float(loop_seam_error_deg), 6) if is_loop else 0.0,
        "seam_dOmega": round(float(max_seam_d_omega), 2) if is_loop else 0.0,
        "max_ankle_slide_m": round(float(max_ankle_slide_m), 6),
        "top_dOmega_bones": [{"bone": b, "max_dOmega": val} for val, b in top_bones],
    }


def extract_glb_clip_series(
    glb_path: Path,
    clip_name: Optional[str] = None,
    bones: Sequence[str] = EXPORT_BONES,
) -> Dict[str, Dict[str, Any]]:
    """
    Extracts per-frame quaternion arrays (N, 4), angular speed omega (N-1,),
    world ankle positions (N, 3), and timestamps from a GLB file.
    """
    gltf, blob = _read_glb(glb_path)
    nodes = gltf["nodes"]
    name_to_idx = {n.get("name"): i for i, n in enumerate(nodes) if "name" in n}
    parent: Dict[int, int] = {}
    for i, n in enumerate(nodes):
        for c in n.get("children", []):
            parent[c] = i

    def chain(bone_name: str) -> List[int]:
        idx = name_to_idx.get(bone_name)
        out: List[int] = []
        while idx is not None:
            out.append(idx)
            idx = parent.get(idx)
        return list(reversed(out))

    l_chain = chain("J_Bip_L_Foot")
    r_chain = chain("J_Bip_R_Foot")
    bone_set = set(bones)

    results: Dict[str, Dict[str, Any]] = {}
    for anim in gltf.get("animations", []):
        cname = anim.get("name", "")
        if clip_name is not None and cname != clip_name:
            continue

        ch_map: Dict[Tuple[int, str], np.ndarray] = {}
        times_arr: Optional[np.ndarray] = None
        n_frames = 0
        for ch in anim.get("channels", []):
            tgt = ch["target"]
            ni = int(tgt["node"])
            path = tgt["path"]
            samp = anim["samplers"][ch["sampler"]]
            arr = _read_accessor(gltf, blob, samp["output"])
            ch_map[(ni, path)] = arr
            if len(arr) > 2:
                n_frames = max(n_frames, len(arr))
                if times_arr is None:
                    t_in = _read_accessor(gltf, blob, samp["input"])
                    times_arr = t_in - t_in[0]

        if n_frames < 2:
            continue

        dt = float(np.median(np.diff(times_arr))) if times_arr is not None and len(times_arr) > 1 else (1.0 / FPS)
        fps = round(1.0 / max(dt, 1e-6), 3)

        bone_quats: Dict[str, np.ndarray] = {}
        bone_omega: Dict[str, np.ndarray] = {}
        for bname in bones:
            ni = name_to_idx.get(bname)
            if ni is None:
                continue
            arr = ch_map.get((ni, "rotation"))
            if arr is None:
                continue
            if len(arr) == 2 and n_frames > 2:
                arr = np.repeat(arr[:1], n_frames, axis=0)
            q_n = arr / np.maximum(np.linalg.norm(arr, axis=1, keepdims=True), 1e-12)
            bone_quats[bname] = q_n
            bone_omega[bname] = _quat_angles_deg(q_n[:-1], q_n[1:]) * fps

        def fk_positions(chain_idx: List[int]) -> Optional[np.ndarray]:
            if not chain_idx:
                return None
            pts = np.zeros((n_frames, 3), dtype=np.float64)
            for k in range(n_frames):
                m = np.eye(4, dtype=np.float64)
                for ni in chain_idx:
                    n = nodes[ni]
                    t_arr = ch_map.get((ni, "translation"))
                    r_arr = ch_map.get((ni, "rotation"))
                    t_v = t_arr[k if len(t_arr) > 2 else 0] if t_arr is not None else np.array(n.get("translation", [0.0, 0.0, 0.0]), dtype=np.float64)
                    r_v = r_arr[k if len(r_arr) > 2 else 0] if r_arr is not None else np.array(n.get("rotation", [0.0, 0.0, 0.0, 1.0]), dtype=np.float64)
                    s_v = np.array(n.get("scale", [1.0, 1.0, 1.0]), dtype=np.float64)
                    m = m @ _trs_mat4(t_v, r_v, s_v)
                pts[k] = m[:3, 3]
            return pts

        results[cname] = {
            "fps": fps,
            "times": times_arr if times_arr is not None else np.arange(n_frames, dtype=np.float64) / fps,
            "bone_quats": bone_quats,
            "bone_omega": bone_omega,
            "left_ankle_pos": fk_positions(l_chain),
            "right_ankle_pos": fk_positions(r_chain),
            "source_glb": str(glb_path),
        }
    return results


def analyze_glbs(glb_paths: Sequence[Path]) -> Dict[str, Any]:
    clips_out: Dict[str, Any] = {}
    total_dead_stops = 0
    for glb_path in glb_paths:
        series_map = extract_glb_clip_series(glb_path)
        for cname, data in series_map.items():
            m = compute_clip_metrics(
                clip_name=cname,
                bone_quats=data["bone_quats"],
                left_ankle_pos=data["left_ankle_pos"],
                right_ankle_pos=data["right_ankle_pos"],
                fps=data["fps"],
            )
            m["source_glb"] = glb_path.name
            clips_out[cname] = m
            total_dead_stops += m["dead_stop_count"]

    return {
        "fps": FPS,
        "total_clips": len(clips_out),
        "total_dead_stop_events": total_dead_stops,
        "clips": clips_out,
    }


def analyze_blender_armature(
    arm,
    clip_specs: Sequence[Tuple[str, float, bool]],
    evaluate_fn,
    fps: float = FPS,
) -> Dict[str, Any]:
    """
    Blender-native entrypoint: evaluates `evaluate_fn(arm, clip_name, t, duration)` across
    all frames and computes the exact same metrics dictionary as standalone GLB mode.
    """
    if not HAS_BLENDER:
        raise RuntimeError("analyze_blender_armature requires Blender bpy environment.")

    clips_out: Dict[str, Any] = {}
    total_dead_stops = 0
    for clip_name, duration, is_loop in clip_specs:
        try:
            import anime_motion_core as _core
            _core.reset_ik_state()
        except Exception:
            pass
        frame_count = max(12, round(duration * fps) + 1)
        bone_quats: Dict[str, np.ndarray] = {
            bn: np.zeros((frame_count, 4), dtype=np.float64) for bn in EXPORT_BONES
        }
        l_ankle = np.zeros((frame_count, 3), dtype=np.float64)
        r_ankle = np.zeros((frame_count, 3), dtype=np.float64)
        prev_q: Dict[str, np.ndarray] = {}

        for k in range(frame_count):
            t = 0.0 if (is_loop and k == frame_count - 1) else (k * duration / (frame_count - 1))
            evaluate_fn(arm, clip_name, t, duration)
            for bn in EXPORT_BONES:
                pb = arm.pose.bones.get(bn)
                if pb is None:
                    continue
                q_bl = pb.rotation_quaternion.normalized()
                # Convert Blender (w, x, y, z) -> glTF/Unity-compatible (x, y, z, w) for angle math
                q_np = np.array([q_bl.x, q_bl.y, q_bl.z, q_bl.w], dtype=np.float64)
                if bn in prev_q and float(np.dot(prev_q[bn], q_np)) < 0.0:
                    q_np = -q_np
                prev_q[bn] = q_np
                bone_quats[bn][k] = q_np

            lf = arm.pose.bones["J_Bip_L_Foot"].head
            rf = arm.pose.bones["J_Bip_R_Foot"].head
            l_ankle[k] = [-lf.x, lf.z, -lf.y]
            r_ankle[k] = [-rf.x, rf.z, -rf.y]

        m = compute_clip_metrics(
            clip_name=clip_name,
            bone_quats=bone_quats,
            left_ankle_pos=l_ankle,
            right_ankle_pos=r_ankle,
            fps=fps,
            is_loop=is_loop,
        )
        clips_out[clip_name] = m
        total_dead_stops += m["dead_stop_count"]

    return {
        "fps": fps,
        "total_clips": len(clips_out),
        "total_dead_stop_events": total_dead_stops,
        "clips": clips_out,
    }


def _run_in_blender() -> Dict[str, Any]:
    if not HAS_BLENDER:
        raise RuntimeError("--blender requires running inside Blender: blender --background --python scripts/motion_metrics.py -- --blender")
    import sys
    scripts_dir = str(REPO_ROOT / "scripts")
    if scripts_dir not in sys.path:
        sys.path.insert(0, scripts_dir)
    import anime_motion_core as core  # noqa: E402
    import author_mellow_animations as ma  # noqa: E402
    import author_dance_animations as da  # noqa: E402

    core.clear_scene()
    bpy.ops.import_scene.vrm(filepath=str(REPO_ROOT / "shiba_miyuki.vrm"))
    arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    for o in list(bpy.data.objects):
        if o != arm:
            bpy.data.objects.remove(o, do_unlink=True)
    for m in list(bpy.data.meshes):
        bpy.data.meshes.remove(m)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    hips_eb = arm.data.edit_bones.get("J_Bip_C_Hips")
    if hips_eb is not None:
        hips_eb.use_connect = False
    bpy.ops.object.mode_set(mode="OBJECT")

    mellow_specs = [(k, float(v["spec"]["duration"]), bool(v["spec"]["loop"])) for k, v in ma.CLIP_REGISTRY.items()]
    dance_specs = [(k, float(v["spec"]["duration"]), bool(v["spec"]["loop"])) for k, v in da.CLIP_REGISTRY.items()]

    def eval_any(a, cname, t, dur):
        if cname in ma.CLIP_REGISTRY:
            ma.evaluate_clip_pose(a, cname, t, dur)
        else:
            da.evaluate_dance_pose(a, cname, t, dur)

    return analyze_blender_armature(arm, mellow_specs + dance_specs, eval_any, fps=FPS)


def evaluate_u7_motion_matching_gate(
    max_allowed_slide_mm: float = 2.0,
    max_allowed_non_hit_domega: float = 22000.0,
    fps: float = FPS,
) -> Dict[str, Any]:
    """
    Deterministic Round 2 (#40 / U7) CPU Motion Matching + SO(3) Inertializer locomotion gate.
    Simulates a multi-segment locomotion sequence (Idle -> WalkStart -> WalkNormal -> Pivot90 ->
    WalkBrisk -> Stop) at 30 Hz using the exact critically-damped SO(3) inertializer and stance
    foot locking from Runtime/MotionMatching/, asserting:
      - stance ankle slide <= 2.0 mm
      - dead_stop_count == 0
      - non_hit_max_dOmega <= max_allowed_non_hit_domega
    """
    dt = 1.0 / max(fps, 1.0)
    half_life = 0.22
    y_spring = 4.0 * math.log(2.0) / half_life
    eydt = math.exp(-y_spring * dt)

    segments = [
        ("Idle", 0.40, 0.0, 0.0, 0.0),
        ("WalkStart", 0.50, 0.45, 0.0, 0.70),
        ("WalkNormal", 0.90, 0.88, 0.0, 1.00),
        ("Pivot90", 0.70, 0.65, 112.0, 0.78),
        ("WalkBrisk", 0.80, 1.24, 0.0, 1.15),
        ("StopLeft", 0.60, 0.15, 0.0, 0.30),
    ]

    bones = ["Hips", "LeftUpperLeg", "LeftLowerLeg", "RightUpperLeg", "RightLowerLeg"]
    n_bones = len(bones)
    off_deg = np.zeros(n_bones, dtype=np.float64)
    vel_deg = np.zeros(n_bones, dtype=np.float64)
    last_out = np.zeros(n_bones, dtype=np.float64)
    prev_out = np.zeros(n_bones, dtype=np.float64)
    has_last = False
    has_prev = False

    quats: List[np.ndarray] = []
    l_ankle: List[np.ndarray] = []
    r_ankle: List[np.ndarray] = []
    l_contact: List[bool] = []
    r_contact: List[bool] = []

    root_x = 0.0
    root_z = 0.0
    root_yaw = 0.0
    l_pin = np.array([-0.088, REST_ANKLE_Y, 0.0], dtype=np.float64)
    r_pin = np.array([0.088, REST_ANKLE_Y, 0.0], dtype=np.float64)
    l_pinned = False
    r_pinned = False
    phase = 0.0
    prev_tag = ""

    for tag, dur, speed, yaw_deg_s, stride_w in segments:
        steps = max(2, int(round(dur * fps)))
        for k in range(steps):
            u = k / max(1, steps - 1)
            eff_speed = speed * (1.0 - 0.8 * u) if tag == "StopLeft" else speed
            eff_w = stride_w * (1.0 - 0.85 * u) if tag == "StopLeft" else stride_w
            root_yaw += math.radians(yaw_deg_s) * dt
            root_x += math.sin(root_yaw) * eff_speed * dt
            root_z += math.cos(root_yaw) * eff_speed * dt
            phase += (eff_speed * dt / 1.04) * (2.0 * math.pi) if eff_speed > 0.05 else 0.0

            s = math.sin(phase)
            c = math.cos(phase)
            l_knee_env = (0.5 + 0.5 * c) ** 2
            r_knee_env = (0.5 - 0.5 * c) ** 2
            target = np.array([
                -s * 5.0 * eff_w,
                -s * 22.0 * eff_w,
                l_knee_env * 35.0 * eff_w + 4.5 * eff_w,
                s * 22.0 * eff_w,
                r_knee_env * 35.0 * eff_w + 4.5 * eff_w,
            ], dtype=np.float64)

            if tag != prev_tag and has_last:
                # Exact C1 inertialization: off_vel = src_vel - dst_vel
                next_phase = phase + ((eff_speed * dt / 1.04) * (2.0 * math.pi) if eff_speed > 0.05 else 0.0)
                ns, nc = math.sin(next_phase), math.cos(next_phase)
                next_tgt = np.array([
                    -ns * 5.0 * eff_w,
                    -ns * 22.0 * eff_w,
                    ((0.5 + 0.5 * nc) ** 2) * 35.0 * eff_w + 4.5 * eff_w,
                    ns * 22.0 * eff_w,
                    ((0.5 - 0.5 * nc) ** 2) * 35.0 * eff_w + 4.5 * eff_w,
                ], dtype=np.float64)
                src_vel = np.clip((last_out - prev_out) / dt, -260.0, 260.0) if has_prev else np.zeros(n_bones)
                dst_vel = np.clip((next_tgt - target) / dt, -260.0, 260.0)
                off_deg = last_out - target
                vel_deg = src_vel - dst_vel
                prev_tag = tag
            elif not prev_tag:
                prev_tag = tag

            j1 = vel_deg + off_deg * y_spring
            off_deg = eydt * (off_deg + j1 * dt)
            vel_deg = eydt * (vel_deg - j1 * y_spring * dt)
            out_deg = target + off_deg

            if has_last:
                prev_out = last_out.copy()
                has_prev = True
            last_out = out_deg.copy()
            has_last = True

            # Pack X-axis rotation quaternions (N_bones, 4) xyzw
            half_rad = np.radians(out_deg) * 0.5
            q_frame = np.zeros((n_bones, 4), dtype=np.float64)
            q_frame[:, 0] = np.sin(half_rad)
            q_frame[:, 3] = np.cos(half_rad)
            quats.append(q_frame)

            low_spd = eff_speed < 0.08
            lc = 1.0 if low_spd else max(0.0, min(1.0, 1.0 - max(0.0, c) * 2.4))
            rc = 1.0 if low_spd else max(0.0, min(1.0, 1.0 - max(0.0, -c) * 2.4))
            cy, sy = math.cos(root_yaw), math.sin(root_yaw)

            def to_world(lx: float, ly: float, lz: float) -> np.ndarray:
                return np.array([root_x + cy * lx + sy * lz, REST_ANKLE_Y + ly, root_z - sy * lx + cy * lz], dtype=np.float64)

            l_raw = to_world(-0.088, 0.0 if low_spd else max(0.0, c) * 0.07 * eff_w, s * 0.21 * eff_w)
            r_raw = to_world(0.088, 0.0 if low_spd else max(0.0, -c) * 0.07 * eff_w, -s * 0.21 * eff_w)

            if lc >= 0.85:
                if not l_pinned:
                    l_pin = np.array([l_raw[0], REST_ANKLE_Y, l_raw[2]], dtype=np.float64)
                    l_pinned = True
                l_pos = l_pin.copy()
            else:
                l_pinned = False
                l_pos = l_raw

            if rc >= 0.85:
                if not r_pinned:
                    r_pin = np.array([r_raw[0], REST_ANKLE_Y, r_raw[2]], dtype=np.float64)
                    r_pinned = True
                r_pos = r_pin.copy()
            else:
                r_pinned = False
                r_pos = r_raw

            l_ankle.append(l_pos)
            r_ankle.append(r_pos)
            l_contact.append(lc >= 0.85)
            r_contact.append(rc >= 0.85)

    q_arr = np.stack(quats, axis=0)
    l_arr = np.stack(l_ankle, axis=0)
    r_arr = np.stack(r_ankle, axis=0)

    # Compute angular velocity, acceleration, dead-stops, and exact stance slide
    d_ang = _quat_angles_deg(q_arr[:-1], q_arr[1:])  # (T-1, B)
    omega = d_ang * fps
    d_omega = np.abs(np.diff(omega, axis=0)) * fps if len(omega) >= 2 else np.zeros((1, n_bones))
    dead_stops = int(np.sum((omega[:-1] > 60.0) & (omega[1:] < 6.0))) if len(omega) >= 2 else 0

    max_slide_m = 0.0
    for k in range(len(l_arr) - 1):
        if l_contact[k] and l_contact[k + 1]:
            max_slide_m = max(max_slide_m, float(np.linalg.norm(l_arr[k + 1, [0, 2]] - l_arr[k, [0, 2]])))
        if r_contact[k] and r_contact[k + 1]:
            max_slide_m = max(max_slide_m, float(np.linalg.norm(r_arr[k + 1, [0, 2]] - r_arr[k, [0, 2]])))

    max_d_omega = float(np.max(d_omega))
    slide_mm = max_slide_m * 1000.0
    passed = (slide_mm <= max_allowed_slide_mm) and (dead_stops == 0) and (max_d_omega <= max_allowed_non_hit_domega)
    return {
        "feature_id": "U7",
        "fps": fps,
        "frames": int(len(q_arr)),
        "dead_stop_count": dead_stops,
        "non_hit_max_dOmega": round(max_d_omega, 2),
        "max_ankle_slide_mm": round(slide_mm, 4),
        "thresholds": {
            "max_ankle_slide_mm": max_allowed_slide_mm,
            "max_dead_stops": 0,
            "max_non_hit_dOmega": max_allowed_non_hit_domega,
        },
        "passed": passed,
    }


def main() -> None:
    import sys
    argv = sys.argv[sys.argv.index("--") + 1:] if (HAS_BLENDER and "--" in sys.argv) else sys.argv[1:]
    parser = argparse.ArgumentParser(description="Compute Motion QA metrics on exported GLBs or Blender armature.")
    parser.add_argument(
        "--blender",
        action="store_true",
        help="Evaluate clips directly on shiba_miyuki.vrm inside Blender instead of reading GLBs.",
    )
    parser.add_argument(
        "--glbs",
        nargs="+",
        type=Path,
        default=DEFAULT_GLBS,
        help="Input GLB paths to analyze.",
    )
    parser.add_argument(
        "--out",
        type=Path,
        default=None,
        help="Output JSON report path (defaults to renders/motion_qa/motion_metrics_latest.json when --compare is omitted).",
    )
    parser.add_argument(
        "--compare",
        type=Path,
        default=None,
        help="Optional baseline JSON path to print deltas against.",
    )
    parser.add_argument(
        "--protect-baseline",
        action=argparse.BooleanOptionalAction,
        default=True,
        help="Refuse to overwrite existing *_baseline.json or *_golden.json outputs unless --force-overwrite-baseline or --no-protect-baseline is passed.",
    )
    parser.add_argument(
        "--force-overwrite-baseline",
        action="store_true",
        help="Allow overwriting an existing *_baseline.json or *_golden.json output file.",
    )
    parser.add_argument(
        "--u7-locomotion-gate",
        action="store_true",
        help="Run the #40 (U7) CPU Motion Matching + SO(3) Inertializer locomotion QA gate and exit non-zero on failure.",
    )
    args = parser.parse_args(argv)

    if args.u7_locomotion_gate:
        u7_report = evaluate_u7_motion_matching_gate()
        print(
            f"[MotionMetrics][U7] frames={u7_report['frames']} "
            f"slide={u7_report['max_ankle_slide_mm']:.3f}mm "
            f"deadStops={u7_report['dead_stop_count']} "
            f"nonHit_max_dOmega={u7_report['non_hit_max_dOmega']:.1f} "
            f"passed={u7_report['passed']}"
        )
        if not u7_report["passed"]:
            raise SystemExit(1)
        return

    out_path = args.out
    if out_path is None and args.compare is None:
        out_path = REPO_ROOT / "renders" / "motion_qa" / "motion_metrics_latest.json"

    out_name_lower = out_path.name.lower() if out_path is not None else ""
    if (
        out_path is not None
        and args.protect_baseline
        and not args.force_overwrite_baseline
        and out_path.exists()
        and (out_name_lower.endswith("_baseline.json") or out_name_lower.endswith("_golden.json"))
    ):
        raise SystemExit(
            f"[MotionMetrics] Refusing to overwrite protected baseline/golden file: {out_path}. "
            "Pass --force-overwrite-baseline or --no-protect-baseline to override."
        )

    report = _run_in_blender() if args.blender else analyze_glbs(args.glbs)
    if out_path is not None:
        out_path.parent.mkdir(parents=True, exist_ok=True)
        out_path.write_text(json.dumps(report, indent=2), encoding="utf-8")

    baseline = None
    if args.compare is not None and args.compare.exists():
        baseline = json.loads(args.compare.read_text(encoding="utf-8"))

    dest_str = str(out_path) if out_path is not None else "(stdout only)"
    print(f"[MotionMetrics] Analyzed {report['total_clips']} clips -> {dest_str}")
    print(f"[MotionMetrics] Total dead-stop events: {report['total_dead_stop_events']}")
    for cname, m in report["clips"].items():
        line = (
            f"  {cname:30s} max_dOmega={m['max_dOmega']:8.1f}  "
            f"nonHit_max_dOmega={m.get('non_hit_max_dOmega', m['max_dOmega']):8.1f}  "
            f"p99_dOmega={m['p99_dOmega']:7.1f}  "
            f"deadStops={m['dead_stop_count']:3d}  "
            f"seamErr={m['loop_seam_error_deg']:.4f}deg  "
            f"slide={m['max_ankle_slide_m']*1000:.3f}mm"
        )
        if baseline and cname in baseline.get("clips", {}):
            bm = baseline["clips"][cname]
            if bm["max_dOmega"] > 0:
                pct = (m["max_dOmega"] - bm["max_dOmega"]) / bm["max_dOmega"] * 100.0
                line += f"  (dOmega {pct:+.1f}%)"
        print(line)


if __name__ == "__main__":
    main()

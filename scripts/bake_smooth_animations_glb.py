"""Bake 60 FPS, 44-bone humanoid gesture animations into miyuki_animations.glb.

Computes character-space Euler deltas directly on shiba_miyuki.vrm's exact
glTF rest skeleton (Matching Three.js `applyCharacterSpaceRotation` and
Unity `DesktopScenePopulator` rest-frame conventions) using C2 quintic
easing, natural anticipation/follow-through, an 8.0s seamless periodic Idle,
and cascading 30-finger curls.
"""

from __future__ import annotations

import json
import math
import os
import shutil
import struct
from pathlib import Path
from typing import Dict, List, Tuple

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
VRM_PATH = ROOT / "shiba_miyuki.vrm"
ANDROID_GLB_PATH = ROOT / "android-companion-app" / "app" / "src" / "main" / "assets" / "models" / "miyuki_animations.glb"
UNITY_STUDIO_GLB_PATH = ROOT / "unity-miyuki-studio" / "Assets" / "Models" / "miyuki_animations.glb"

NODE_NAMES: List[str] = [
    "hips", "spine", "chest", "upperChest", "neck", "head",
    "leftShoulder", "leftUpperArm", "leftLowerArm", "leftHand",
    "rightShoulder", "rightUpperArm", "rightLowerArm", "rightHand",
    "leftIndexProximal", "leftIndexIntermediate", "leftIndexDistal",
    "leftMiddleProximal", "leftMiddleIntermediate", "leftMiddleDistal",
    "leftRingProximal", "leftRingIntermediate", "leftRingDistal",
    "leftLittleProximal", "leftLittleIntermediate", "leftLittleDistal",
    "leftThumbMetacarpal", "leftThumbProximal", "leftThumbDistal",
    "rightIndexProximal", "rightIndexIntermediate", "rightIndexDistal",
    "rightMiddleProximal", "rightMiddleIntermediate", "rightMiddleDistal",
    "rightRingProximal", "rightRingIntermediate", "rightRingDistal",
    "rightLittleProximal", "rightLittleIntermediate", "rightLittleDistal",
    "rightThumbMetacarpal", "rightThumbProximal", "rightThumbDistal",
]

GLB_TO_VRM_BONE: Dict[str, str] = {
    "leftThumbMetacarpal": "leftThumbMetacarpal",
    "leftThumbProximal": "leftThumbProximal",
    "leftThumbDistal": "leftThumbDistal",
    "rightThumbMetacarpal": "rightThumbMetacarpal",
    "rightThumbProximal": "rightThumbProximal",
    "rightThumbDistal": "rightThumbDistal",
}

CLIP_SPECS: List[Tuple[str, float, bool]] = [
    ("Idle", 8.0, True),
    ("Wave", 2.4, False),
    ("Peace", 2.3, False),
    ("Nod", 1.8, False),
    ("Think", 2.6, False),
    ("Bow", 2.5, False),
    ("Headpat_React", 2.2, False),
]

FPS = 60.0


def qmul(q1: np.ndarray, q2: np.ndarray) -> np.ndarray:
    x1, y1, z1, w1 = q1
    x2, y2, z2, w2 = q2
    return np.array([
        w1 * x2 + x1 * w2 + y1 * z2 - z1 * y2,
        w1 * y2 - x1 * z2 + y1 * w2 + z1 * x2,
        w1 * z2 + x1 * y2 - y1 * x2 + z1 * w2,
        w1 * w2 - x1 * x2 - y1 * y2 - z1 * z2,
    ], dtype=np.float64)


def qnorm(q: np.ndarray) -> np.ndarray:
    n = float(np.linalg.norm(q))
    if n < 1e-12:
        return np.array([0.0, 0.0, 0.0, 1.0], dtype=np.float64)
    return q / n


def qinv(q: np.ndarray) -> np.ndarray:
    return np.array([-q[0], -q[1], -q[2], q[3]], dtype=np.float64) / max(float(np.dot(q, q)), 1e-12)


def qrot(q: np.ndarray, v: np.ndarray) -> np.ndarray:
    qv = np.array([v[0], v[1], v[2], 0.0], dtype=np.float64)
    return qmul(qmul(q, qv), qinv(q))[:3]


def q_axis_angle(axis: np.ndarray, angle_rad: float) -> np.ndarray:
    a = axis / max(float(np.linalg.norm(axis)), 1e-12)
    half = 0.5 * angle_rad
    s = math.sin(half)
    c = math.cos(half)
    return np.array([a[0] * s, a[1] * s, a[2] * s, c], dtype=np.float64)


def quintic(u: float) -> float:
    u = max(0.0, min(1.0, u))
    return u * u * u * (10.0 + u * (-15.0 + 6.0 * u))


def smooth_envelope(p: float, rise_end: float = 0.22, fall_start: float = 0.72) -> float:
    """C2-continuous attack-hold-release envelope (0 at p=0 and p=1, 1 during hold)."""
    p = max(0.0, min(1.0, p))
    if p <= rise_end:
        return quintic(p / max(rise_end, 1e-5))
    if p >= fall_start:
        return 1.0 - quintic((p - fall_start) / max(1.0 - fall_start, 1e-5))
    return 1.0


def lerp_vec(a: np.ndarray, b: np.ndarray, w: float) -> np.ndarray:
    return a + (b - a) * w


def extract_vrm_rest_pose(vrm_path: Path) -> Tuple[Dict[str, np.ndarray], Dict[str, np.ndarray]]:
    data = vrm_path.read_bytes()
    jlen = struct.unpack_from("<I", data, 12)[0]
    gltf = json.loads(data[20 : 20 + jlen].decode("utf-8"))
    nodes = gltf["nodes"]
    hb = gltf["extensions"]["VRMC_vrm"]["humanoid"]["humanBones"]

    parent: Dict[int, int] = {}
    for idx, node in enumerate(nodes):
        for child_idx in node.get("children", []):
            parent[child_idx] = idx

    init_local: Dict[str, np.ndarray] = {}
    init_world: Dict[str, np.ndarray] = {}

    for bname in NODE_NAMES:
        vrm_key = GLB_TO_VRM_BONE.get(bname, bname)
        entry = hb.get(vrm_key)
        if not entry:
            init_local[bname] = np.array([0.0, 0.0, 0.0, 1.0], dtype=np.float64)
            init_world[bname] = np.array([0.0, 0.0, 0.0, 1.0], dtype=np.float64)
            continue

        node_idx = entry["node"]
        loc_q = qnorm(np.array(nodes[node_idx].get("rotation", [0.0, 0.0, 0.0, 1.0]), dtype=np.float64))

        chain: List[int] = []
        cur = node_idx
        while True:
            chain.append(cur)
            if cur not in parent:
                break
            cur = parent[cur]

        world_q = np.array([0.0, 0.0, 0.0, 1.0], dtype=np.float64)
        for ci in reversed(chain):
            cq = qnorm(np.array(nodes[ci].get("rotation", [0.0, 0.0, 0.0, 1.0]), dtype=np.float64))
            world_q = qnorm(qmul(world_q, cq))

        init_local[bname] = loc_q
        init_world[bname] = world_q

    return init_local, init_world


def character_euler_to_local_quat(
    rx: float, ry: float, rz: float, init_q: np.ndarray, world_q: np.ndarray
) -> np.ndarray:
    """Matches Three.js `applyCharacterSpaceRotation(boneName, rx, ry, rz)`."""
    inv_wq = qinv(world_q)
    q_delta = np.array([0.0, 0.0, 0.0, 1.0], dtype=np.float64)

    if abs(rx) > 1e-6:
        ax = qrot(inv_wq, np.array([1.0, 0.0, 0.0]))
        q_delta = qmul(q_delta, q_axis_angle(ax, rx))
    if abs(ry) > 1e-6:
        ay = qrot(inv_wq, np.array([0.0, 1.0, 0.0]))
        q_delta = qmul(q_delta, q_axis_angle(ay, ry))
    if abs(rz) > 1e-6:
        az = qrot(inv_wq, np.array([0.0, 0.0, 1.0]))
        q_delta = qmul(q_delta, q_axis_angle(az, rz))

    return qnorm(qmul(init_q, q_delta))


def evaluate_gesture_frame(gesture: str, t: float, duration: float) -> Dict[str, np.ndarray]:
    """Evaluates character-space (rx, ry, rz) radians for all 44 bones at time t."""
    ang: Dict[str, np.ndarray] = {b: np.zeros(3, dtype=np.float64) for b in NODE_NAMES}

    # Seamless 8.0s periodic multi-harmonic base (integer cycles over duration)
    idle_period = 8.0 if gesture == "Idle" else duration
    w1 = 2.0 * math.pi / idle_period
    # During Idle (8s): w1=0.785 rad/s, 3*w1=2.36 rad/s (~0.375Hz breath), 2*w1 (~weight shift)
    if gesture == "Idle":
        breath = 0.017 * math.sin(3.0 * w1 * t) + 0.004 * math.sin(6.0 * w1 * t + 0.4)
        sway = 0.011 * math.sin(w1 * t) + 0.004 * math.sin(2.0 * w1 * t + 1.1)
        head_yaw = 0.036 * math.sin(w1 * t + 0.5) + 0.012 * math.sin(2.0 * w1 * t - 0.3)
        head_roll = 0.022 * math.cos(w1 * t + 0.2) + 0.008 * math.sin(3.0 * w1 * t)
        head_pitch = 0.012 * math.sin(2.0 * w1 * t)
    else:
        breath = 0.016 * math.sin(w1 * t)
        sway = 0.008 * math.sin(w1 * t)
        head_yaw = 0.024 * math.sin(w1 * t)
        head_roll = 0.014 * math.cos(w1 * t)
        head_pitch = 0.006 * math.sin(w1 * t)

    ang["hips"] = np.array([0.0, sway * 0.5, sway * 0.8])
    ang["spine"] = np.array([breath * 0.45, sway * 0.35, sway * 0.55])
    ang["chest"] = np.array([breath * 0.95, 0.0, -sway * 0.25])
    ang["upperChest"] = np.array([breath * 0.75, 0.0, 0.0])
    ang["neck"] = np.array([-breath * 0.25 + head_pitch * 0.35, head_yaw * 0.30, head_roll * 0.30])
    ang["head"] = np.array([-breath * 0.35 + head_pitch, head_yaw, head_roll])

    ang["leftShoulder"] = np.array([0.0, 0.0, -0.04 - breath * 0.25])
    ang["rightShoulder"] = np.array([0.0, 0.0, 0.04 + breath * 0.25])
    ang["leftUpperArm"] = np.array([0.0, 0.0, -1.24 + breath * 0.9])
    ang["leftLowerArm"] = np.array([-0.08, 0.16, -0.08])
    ang["leftHand"] = np.array([0.0, 0.0, -0.05 + breath * 0.3])
    ang["rightUpperArm"] = np.array([0.0, 0.0, 1.24 - breath * 0.9])
    ang["rightLowerArm"] = np.array([-0.08, -0.16, 0.08])
    ang["rightHand"] = np.array([0.0, 0.0, 0.05 - breath * 0.3])

    def set_finger_curl(is_right: bool, finger: str, curl: float, spread_y: float = 0.0, weight: float = 1.0) -> None:
        prefix = "right" if is_right else "left"
        sign = 1.0 if is_right else -1.0
        segs = ("Metacarpal", "Proximal", "Distal") if finger == "Thumb" else ("Proximal", "Intermediate", "Distal")
        for s_idx, seg in enumerate(segs):
            b = f"{prefix}{finger}{seg}"
            target = np.array([0.0, (spread_y * sign) if s_idx == 0 else 0.0, sign * curl * (0.45 if s_idx == 0 else 0.35)])
            ang[b] = lerp_vec(ang[b], target, weight)

    fb = breath * 0.9
    for is_r in (False, True):
        set_finger_curl(is_r, "Thumb", 0.24 + fb * 0.5, 0.08, 1.0)
        set_finger_curl(is_r, "Index", 0.28 + fb, 0.0, 1.0)
        set_finger_curl(is_r, "Middle", 0.38 + fb, 0.0, 1.0)
        set_finger_curl(is_r, "Ring", 0.48 + fb, 0.0, 1.0)
        set_finger_curl(is_r, "Little", 0.58 + fb, 0.0, 1.0)

    p = min(1.0, max(0.0, t / max(duration, 1e-5)))

    if gesture == "Wave":
        env = smooth_envelope(p, 0.20, 0.72)
        sub_osc = math.sin(2.0 * math.pi * 2.5 * p) * smooth_envelope(p, 0.18, 0.80)
        follow_wrist = math.sin(2.0 * math.pi * 2.5 * p - 0.55) * smooth_envelope(p, 0.22, 0.84)
        ang["spine"] = lerp_vec(ang["spine"], np.array([0.02, 0.04, -0.02]), env)
        ang["rightShoulder"] = lerp_vec(ang["rightShoulder"], np.array([0.0, 0.0, 0.12]), env)
        ang["rightUpperArm"] = lerp_vec(ang["rightUpperArm"], np.array([-0.28, 0.0, 1.04]), env)
        ang["rightLowerArm"] = lerp_vec(ang["rightLowerArm"], np.array([0.0, -1.88, -0.36 + sub_osc * 0.22]), env)
        ang["rightHand"] = lerp_vec(ang["rightHand"], np.array([0.0, 0.0, 0.04 + follow_wrist * 0.24]), env)
        ang["neck"] = lerp_vec(ang["neck"], np.array([-0.02, 0.03, -0.03]), env)
        ang["head"] = lerp_vec(ang["head"], np.array([-0.02, 0.05, -0.06]), env)
        set_finger_curl(True, "Thumb", 0.14, 0.10, env)
        set_finger_curl(True, "Index", 0.14, -0.05, env)
        set_finger_curl(True, "Middle", 0.18, 0.0, env)
        set_finger_curl(True, "Ring", 0.24, 0.04, env)
        set_finger_curl(True, "Little", 0.30, 0.08, env)

    elif gesture == "Peace":
        env = smooth_envelope(p, 0.22, 0.74)
        ang["spine"] = lerp_vec(ang["spine"], np.array([0.01, -0.03, 0.02]), env)
        ang["rightShoulder"] = lerp_vec(ang["rightShoulder"], np.array([0.0, 0.0, 0.10]), env)
        ang["rightUpperArm"] = lerp_vec(ang["rightUpperArm"], np.array([-0.36, 0.0, 0.96]), env)
        ang["rightLowerArm"] = lerp_vec(ang["rightLowerArm"], np.array([0.0, -1.96, -0.44]), env)
        ang["rightHand"] = lerp_vec(ang["rightHand"], np.array([0.04, -0.10, 0.04]), env)
        ang["head"] = lerp_vec(ang["head"], np.array([-0.02, 0.03, -0.09]), env)
        set_finger_curl(True, "Index", 0.0, -0.16, env)
        set_finger_curl(True, "Middle", 0.0, 0.16, env)
        set_finger_curl(True, "Ring", 1.35, 0.0, env)
        set_finger_curl(True, "Little", 1.45, 0.0, env)
        set_finger_curl(True, "Thumb", 0.95, 0.20, env)

    elif gesture == "Nod":
        env = smooth_envelope(p, 0.16, 0.78)
        nod_curve = (0.16 * math.sin(2.0 * math.pi * 2.0 * p) + 0.07) * env
        ang["chest"] = lerp_vec(ang["chest"], np.array([nod_curve * 0.18, 0.0, 0.0]), env)
        ang["neck"] = lerp_vec(ang["neck"], np.array([nod_curve * 0.42, 0.0, 0.0]), env)
        ang["head"] = lerp_vec(ang["head"], np.array([nod_curve * 0.85, 0.0, 0.01]), env)

    elif gesture == "Think":
        env = smooth_envelope(p, 0.24, 0.76)
        ponder = 0.02 * math.sin(2.0 * math.pi * p) * env
        ang["spine"] = lerp_vec(ang["spine"], np.array([0.02, 0.04, 0.02]), env)
        ang["rightUpperArm"] = lerp_vec(ang["rightUpperArm"], np.array([-0.38, 0.0, 1.12]), env)
        ang["rightLowerArm"] = lerp_vec(ang["rightLowerArm"], np.array([0.0, -2.04, -0.25]), env)
        ang["rightHand"] = lerp_vec(ang["rightHand"], np.array([-0.10, 0.0, 0.05]), env)
        ang["leftUpperArm"] = lerp_vec(ang["leftUpperArm"], np.array([-0.06, 0.0, -1.20]), env)
        ang["leftLowerArm"] = lerp_vec(ang["leftLowerArm"], np.array([-0.18, 0.35, -0.10]), env)
        ang["neck"] = lerp_vec(ang["neck"], np.array([0.04, -0.04, 0.04]), env)
        ang["head"] = lerp_vec(ang["head"], np.array([0.08 + ponder, -0.07, 0.10]), env)
        set_finger_curl(True, "Index", 0.0, 0.0, env)
        set_finger_curl(True, "Middle", 1.35, 0.0, env)
        set_finger_curl(True, "Ring", 1.45, 0.0, env)
        set_finger_curl(True, "Little", 1.50, 0.0, env)
        set_finger_curl(True, "Thumb", 0.45, 0.0, env)

    elif gesture == "Bow":
        env = smooth_envelope(p, 0.28, 0.66)
        ang["hips"] = lerp_vec(ang["hips"], np.array([-0.05, 0.0, 0.0]), env)
        ang["spine"] = lerp_vec(ang["spine"], np.array([0.25, 0.0, 0.0]), env)
        ang["chest"] = lerp_vec(ang["chest"], np.array([0.21, 0.0, 0.0]), env)
        ang["neck"] = lerp_vec(ang["neck"], np.array([0.13, 0.0, 0.0]), env)
        ang["head"] = lerp_vec(ang["head"], np.array([0.15, 0.0, 0.0]), env)
        ang["leftUpperArm"] = lerp_vec(ang["leftUpperArm"], np.array([0.06, 0.0, -1.28]), env)
        ang["rightUpperArm"] = lerp_vec(ang["rightUpperArm"], np.array([0.06, 0.0, 1.28]), env)
        ang["leftLowerArm"] = lerp_vec(ang["leftLowerArm"], np.array([-0.15, 0.52, 0.0]), env)
        ang["rightLowerArm"] = lerp_vec(ang["rightLowerArm"], np.array([-0.15, -0.52, 0.0]), env)

    elif gesture == "Headpat_React":
        env = smooth_envelope(p, 0.18, 0.74)
        nuzzle_z = 0.07 * math.sin(2.0 * math.pi * 2.2 * p)
        nuzzle_x = 0.08 + 0.03 * math.sin(2.0 * math.pi * 1.5 * p)
        ang["spine"] = lerp_vec(ang["spine"], np.array([-0.02, 0.0, 0.015]), env)
        ang["neck"] = lerp_vec(ang["neck"], np.array([0.04, 0.0, nuzzle_z * 0.4]), env)
        ang["head"] = lerp_vec(ang["head"], np.array([nuzzle_x, 0.02 * math.sin(2.0 * math.pi * p), nuzzle_z]), env)
        ang["leftShoulder"] = lerp_vec(ang["leftShoulder"], np.array([0.0, 0.0, -0.06]), env)
        ang["rightShoulder"] = lerp_vec(ang["rightShoulder"], np.array([0.0, 0.0, 0.06]), env)

    return ang


def build_glb(output_paths: List[Path]) -> None:
    init_local, init_world = extract_vrm_rest_pose(VRM_PATH)

    nodes = [{"name": n} for n in NODE_NAMES]
    node_idx = {n: i for i, n in enumerate(NODE_NAMES)}
    bin_data = bytearray()
    buffer_views = []
    accessors = []
    animations = []

    def append_bytes(raw: bytes, target: int | None = None) -> int:
        while len(bin_data) % 4 != 0:
            bin_data.append(0)
        off = len(bin_data)
        bin_data.extend(raw)
        bv = {"buffer": 0, "byteOffset": off, "byteLength": len(raw)}
        if target is not None:
            bv["target"] = target
        bv_idx = len(buffer_views)
        buffer_views.append(bv)
        return bv_idx

    loop_deltas = []

    for clip_name, duration, is_loop in CLIP_SPECS:
        frame_count = max(12, round(duration * FPS) + 1)
        times = [k * duration / (frame_count - 1) for k in range(frame_count)]

        time_bytes = struct.pack(f"<{frame_count}f", *times)
        time_bv = append_bytes(time_bytes)
        time_acc = len(accessors)
        accessors.append({
            "bufferView": time_bv,
            "componentType": 5126,
            "count": frame_count,
            "type": "SCALAR",
            "min": [times[0]],
            "max": [times[-1]],
        })

        per_bone_angles = [evaluate_gesture_frame(clip_name, t, duration) for t in times]
        samplers = []
        channels = []

        for bname in NODE_NAMES:
            init_q = init_local[bname]
            world_q = init_world[bname]
            quats: List[np.ndarray] = []
            for k in range(frame_count):
                rx, ry, rz = per_bone_angles[k][bname]
                q = character_euler_to_local_quat(rx, ry, rz, init_q, world_q)
                if k > 0 and float(np.dot(quats[k - 1], q)) < 0.0:
                    q = -q
                quats.append(q)

            if is_loop:
                q0, qn = quats[0], quats[-1]
                diff = float(np.max(np.abs(q0 - (qn if np.dot(q0, qn) >= 0 else -qn))))
                loop_deltas.append((bname, diff))
                quats[-1] = q0 if np.dot(quats[-2], q0) >= 0 else -q0

            rot_bytes = bytearray()
            mins = [1.0, 1.0, 1.0, 1.0]
            maxs = [-1.0, -1.0, -1.0, -1.0]
            for q in quats:
                vals = [float(q[0]), float(q[1]), float(q[2]), float(q[3])]
                for i in range(4):
                    if vals[i] < mins[i]:
                        mins[i] = vals[i]
                    if vals[i] > maxs[i]:
                        maxs[i] = vals[i]
                rot_bytes.extend(struct.pack("<4f", *vals))

            rot_bv = append_bytes(bytes(rot_bytes))
            rot_acc = len(accessors)
            accessors.append({
                "bufferView": rot_bv,
                "componentType": 5126,
                "count": frame_count,
                "type": "VEC4",
                "min": mins,
                "max": maxs,
            })

            sampler_idx = len(samplers)
            samplers.append({"input": time_acc, "interpolation": "LINEAR", "output": rot_acc})
            channels.append({
                "sampler": sampler_idx,
                "target": {"node": node_idx[bname], "path": "rotation"},
            })

        animations.append({"name": clip_name, "channels": channels, "samplers": samplers})
        print(f"Baked {clip_name:14s}: duration={duration:.2f}s, frames={frame_count}, channels={len(channels)}")

    while len(bin_data) % 4 != 0:
        bin_data.append(0)

    gltf = {
        "asset": {"version": "2.0", "generator": "ShibaMiyukiSmoothBaker_v2"},
        "scene": 0,
        "scenes": [{"nodes": list(range(len(NODE_NAMES)))}],
        "nodes": nodes,
        "buffers": [{"byteLength": len(bin_data)}],
        "bufferViews": buffer_views,
        "accessors": accessors,
        "animations": animations,
    }

    json_bytes = json.dumps(gltf, separators=(",", ":")).encode("utf-8")
    while len(json_bytes) % 4 != 0:
        json_bytes += b" "

    total_len = 12 + 8 + len(json_bytes) + 8 + len(bin_data)
    glb_bytes = bytearray()
    glb_bytes.extend(struct.pack("<III", 0x46546C67, 2, total_len))
    glb_bytes.extend(struct.pack("<II", len(json_bytes), 0x4E4F534A))
    glb_bytes.extend(json_bytes)
    glb_bytes.extend(struct.pack("<II", len(bin_data), 0x004E4942))
    glb_bytes.extend(bin_data)

    max_idle_loop = max((d for _, d in loop_deltas), default=0.0)
    print(f"Idle seam max component delta before closure: {max_idle_loop:.2e}")
    assert max_idle_loop < 1e-5, f"Idle loop seam too large: {max_idle_loop}"

    for out in output_paths:
        out.parent.mkdir(parents=True, exist_ok=True)
        out.write_bytes(glb_bytes)
        print(f"Wrote {out} ({len(glb_bytes):,} bytes)")


if __name__ == "__main__":
    build_glb([ANDROID_GLB_PATH, UNITY_STUDIO_GLB_PATH])

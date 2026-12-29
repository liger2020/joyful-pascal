"""Cross-language golden-vector contract tests for #40 (U7) CPU Motion Matching & ARCore Depth Contact IK."""

from __future__ import annotations

import json
import math
from pathlib import Path

GOLDEN_PATH = Path(__file__).resolve().parent.parent / "golden" / "u7_motion_matching_depth_ik_vectors.json"


def damp_spring_exact(x: float, v: float, half_life: float, dt: float) -> tuple[float, float]:
    if dt <= 0.0 or half_life <= 1e-6:
        return (0.0, 0.0) if half_life <= 1e-6 else (x, v)
    y = 4.0 * math.log(2.0) / half_life
    eydt = math.exp(-y * dt)
    j1 = v + x * y
    return (eydt * (x + j1 * dt), eydt * (v - j1 * y * dt))


def weighted_sq_dist(a: list[float], b: list[float], weights: list[float]) -> float:
    return sum((weights[i] * (a[i] - b[i])) ** 2 for i in range(len(weights)))


def clamp_surface_contact(
    root_y: float,
    left_y: float,
    right_y: float,
    normal: list[float],
    weight: float,
    max_ankle_deg: float,
    max_pelvis_drop: float,
) -> tuple[float, float, float]:
    nx, ny, nz = normal
    mag = math.sqrt(nx * nx + ny * ny + nz * nz)
    if mag < 1e-6:
        nx, ny, nz = 0.0, 1.0, 0.0
    else:
        nx, ny, nz = nx / mag, ny / mag, nz / mag
    if ny < 0.0:
        nx, ny, nz = -nx, -ny, -nz

    min_delta = min(left_y - root_y, right_y - root_y)
    pelvis_drop = max(-max_pelvis_drop, min(0.0, min_delta)) * max(0.0, min(1.0, weight))
    pitch_deg = max(-max_ankle_deg, min(max_ankle_deg, math.degrees(math.atan2(nz, max(ny, 1e-5)))))
    roll_deg = max(-max_ankle_deg, min(max_ankle_deg, math.degrees(math.atan2(-nx, max(ny, 1e-5)))))
    return pelvis_drop, pitch_deg, roll_deg


def quantize_depth_mm(depth_mm: int, min_m: float, max_m: float) -> float:
    if depth_mm <= 0:
        return 0.0
    depth_m = depth_mm / 1000.0
    t = max(0.0, min(1.0, (depth_m - min_m) / max(1e-5, max_m - min_m)))
    # Reserve byte 0 strictly for invalid/missing depth; valid depth occupies [1..255]/255
    return (1.0 + t * 254.0) / 255.0


def test_u7_golden_inertializer_exact_spring():
    doc = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert doc["feature_id"] == "U7"
    assert doc["feature_dim"] == 24
    assert len(doc["feature_weights"]) == 24

    for c in doc["inertializer_scalar_cases"]:
        gx, gv = damp_spring_exact(c["x0"], c["v0"], c["half_life"], c["dt"])
        assert abs(gx - c["expected_x"]) < 1e-5, f"{c['name']} x: got={gx} exp={c['expected_x']}"
        assert abs(gv - c["expected_v"]) < 1e-5, f"{c['name']} v: got={gv} exp={c['expected_v']}"

    for c in doc["so3_inertializer_cases"]:
        delta = (c["from_euler_y_deg"] - c["to_euler_y_deg"] + 180.0) % 360.0 - 180.0
        rem_rad, _ = damp_spring_exact(math.radians(delta), 0.0, c["half_life"], c["dt"])
        rem_deg = abs(math.degrees(rem_rad))
        assert abs(rem_deg - c["expected_remaining_deg"]) < 1e-4, f"{c['name']}: got={rem_deg}"


def test_u7_golden_kdtree_and_continuation_bias():
    doc = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    weights = doc["feature_weights"]
    bias = doc["continuation_bias"]

    for c in doc["kd_tree_cases"]:
        db = c["database"]
        q = c["query"]
        cur_idx = c["current_index"]
        best_idx = -1
        best_cost = float("inf")
        for i, feat in enumerate(db):
            cost = math.sqrt(weighted_sq_dist(feat, q, weights))
            if i == cur_idx:
                cost = max(0.0, cost - bias)
            if cost < best_cost:
                best_cost = cost
                best_idx = i
        assert best_idx == c["expected_index"], f"{c['name']}: got={best_idx} exp={c['expected_index']}"


def test_u7_golden_surface_contact_and_depth_quantization():
    doc = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    for c in doc["surface_contact_ik_cases"]:
        drop, pitch, roll = clamp_surface_contact(
            c["root_y"],
            c["left_surface_y"],
            c["right_surface_y"],
            c["normal"],
            c["weight"],
            doc["max_ankle_slope_deg"],
            doc["max_pelvis_drop_m"],
        )
        assert abs(drop - c["expected_pelvis_drop_m"]) < 1e-4, f"{c['name']} drop={drop}"
        assert abs(pitch - c["expected_pitch_deg"]) < 1e-3, f"{c['name']} pitch={pitch}"
        assert abs(roll - c["expected_roll_deg"]) < 1e-3, f"{c['name']} roll={roll}"

    for c in doc["depth_quantization_cases"]:
        got = quantize_depth_mm(c["depth_mm"], doc["depth_range_min_m"], doc["depth_range_max_m"])
        assert abs(got - c["expected_norm"]) < 1e-5, f"{c['name']} got={got} exp={c['expected_norm']}"


def test_u7_motion_metrics_locomotion_gate_passes():
    import sys

    scripts_dir = str(Path(__file__).resolve().parent.parent.parent / "scripts")
    if scripts_dir not in sys.path:
        sys.path.insert(0, scripts_dir)
    import motion_metrics  # noqa: E402

    report = motion_metrics.evaluate_u7_motion_matching_gate()
    assert report["passed"] is True, f"U7 locomotion gate failed: {report}"
    assert report["max_ankle_slide_mm"] <= 2.0
    assert report["dead_stop_count"] == 0


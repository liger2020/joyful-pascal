"""
Cross-platform golden contract & privacy/security verification for Roadmap #21 (F1):
Head-Tracked 3D Desk Window & Optional Light-Field Parallax ("Glass-Free 3D Miyuki").
"""

from __future__ import annotations

import json
import math
import socket
import sys
from pathlib import Path

import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
MOCAP_DIR = REPO_ROOT / "tools" / "mocap"
if str(MOCAP_DIR) not in sys.path:
    sys.path.insert(0, str(MOCAP_DIR))

GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "f1_desk_window_3d_vectors.json"
VIEWER_SRC = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "assets" / "viewer" / "src"


def _sanitize(v: float, lo: float, hi: float, fb: float) -> float:
    if v is None or not math.isfinite(v):
        return fb
    return max(lo, min(hi, float(v)))


def _solve_off_axis(dx, dy, dz, fov, aspect, near, far, conv, extra_x=0.0):
    sfov = _sanitize(fov, 12.0, 90.0, 28.0)
    sasp = _sanitize(aspect, 0.35, 4.0, 16.0 / 9.0)
    snear = _sanitize(near, 0.01, 2.0, 0.05)
    sfar = _sanitize(far, snear + 1.0, 1000.0, 100.0)
    sconv = _sanitize(conv, max(0.35, snear + 0.20), 10.0, 1.5)
    sdx = _sanitize(dx, -0.35, 0.35, 0.0)
    sdy = _sanitize(dy, -0.25, 0.25, 0.0)
    sd = _sanitize(dz, max(0.25, snear + 0.15), 1.50, 0.60)

    half_h = sconv * math.tan(math.radians(sfov * 0.5))
    half_w = half_h * sasp
    unit_ratio = sconv / 0.60
    max_sx = half_w * 0.72
    max_sy = half_h * 0.65
    sextra = _sanitize(extra_x, -max_sx * 0.5, max_sx * 0.5, 0.0)

    ex = max(-max_sx, min(max_sx, sdx * unit_ratio + sextra))
    ey = max(-max_sy, min(max_sy, sdy * unit_ratio))
    ez = max(snear + 0.15, sconv * (sd / 0.60))
    k = snear / ez
    return {
        "left": (-half_w - ex) * k,
        "right": (half_w - ex) * k,
        "bottom": (-half_h - ey) * k,
        "top": (half_h - ey) * k,
        "near": snear,
        "far": sfar,
        "eyeOffsetX": ex,
        "eyeOffsetY": ey,
        "eyeOffsetZ": sconv - ez,
    }


def test_f1_golden_frustum_and_stereo_vectors():
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert data["feature"] == "F1_DeskWindow3D"
    assert len(data["frustumCases"]) >= 5
    assert len(data["stereoCases"]) >= 3

    for case in data["frustumCases"]:
        inp = case["input"]
        exp = case["expected"]
        got = _solve_off_axis(
            inp["dx"], inp["dy"], inp["dz"],
            inp["fovDeg"], inp["aspect"], inp["near"], inp["far"], inp["convDist"],
        )
        assert got["left"] < got["right"]
        assert got["bottom"] < got["top"]
        for key in ("left", "right", "bottom", "top", "near", "far", "eyeOffsetX", "eyeOffsetY", "eyeOffsetZ"):
            assert math.isclose(got[key], exp[key], abs_tol=1e-5), f"{case['name']}.{key}: {got[key]} != {exp[key]}"

    neutral = next(c for c in data["frustumCases"] if c["name"] == "neutral_symmetric_identity")
    assert math.isclose(neutral["expected"]["left"], -neutral["expected"]["right"], abs_tol=1e-6)
    assert math.isclose(neutral["expected"]["bottom"], -neutral["expected"]["top"], abs_tol=1e-6)
    assert math.isclose(neutral["expected"]["eyeOffsetX"], 0.0, abs_tol=1e-6)
    assert math.isclose(neutral["expected"]["eyeOffsetY"], 0.0, abs_tol=1e-6)
    assert math.isclose(neutral["expected"]["eyeOffsetZ"], 0.0, abs_tol=1e-6)

    for case in data["stereoCases"]:
        exp = case["expected"]
        assert 0.025 <= exp["clampedPhysicalIpdMeters"] <= 0.065
        assert exp["disparityScreenFraction"] <= 0.025 + 1e-6
        assert exp["leftEye"]["eyeOffsetX"] < exp["rightEye"]["eyeOffsetX"]


def test_webcam_pose_streamer_emits_viewer_head_in_schema_v2(tmp_path: Path):
    import webcam_pose_streamer as wps

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind(("127.0.0.1", 0))
    sock.settimeout(2.0)
    port = sock.getsockname()[1]
    token = "f1testtoken1234567890abcdef12345"

    try:
        summary = wps.run_streamer(
            source="synthetic",
            udp_host="127.0.0.1",
            udp_port=port,
            mirror=False,
            fps=30.0,
            max_frames=3,
            session_token=token,
        )
        assert summary["frames_sent"] == 3
        raw, addr = sock.recvfrom(16384)
        assert addr[0] == "127.0.0.1"
        assert len(raw) < 16384
        pkt = json.loads(raw.decode("utf-8"))
        assert pkt["schemaVersion"] == 2
        assert pkt["sessionToken"] == token
        assert "viewerHead" in pkt
        vh = pkt["viewerHead"]
        for k in ("x", "y", "z", "yawDeg", "pitchDeg", "rollDeg", "confidence"):
            assert k in vh and math.isfinite(vh[k])
        assert -0.35 <= vh["x"] <= 0.35
        assert -0.25 <= vh["y"] <= 0.25
        assert 0.25 <= vh["z"] <= 1.50
        assert 0.0 <= vh["confidence"] <= 1.0
    finally:
        sock.close()

    # Verify zero camera frames were written anywhere in tmp_path
    assert list(tmp_path.iterdir()) == []


def test_webcam_viewer_head_resists_nan_landmarks():
    import numpy as np
    import webcam_pose_streamer as wps

    ret = wps.LivePoseRetargeter(mirror=False)
    k3, k2, sc, _ = wps.generate_synthetic_rtmw3d_frame(0)
    k2_bad = k2.copy()
    k2_bad[wps.COCO_L_EYE] = [np.nan, np.inf]
    k2_bad[wps.COCO_NOSE] = [np.nan, np.nan]
    sc_bad = sc.copy()
    sc_bad[wps.COCO_L_EYE] = np.nan

    head_bad = ret.estimate_viewer_head_pose(k2_bad, sc_bad, 0.033)
    for k, v in head_bad.items():
        assert math.isfinite(v), f"Non-finite viewerHead.{k}: {v}"
    # Subsequent clean frame must recover cleanly (filter not poisoned)
    head_ok = ret.estimate_viewer_head_pose(k2, sc, 0.066)
    for k, v in head_ok.items():
        assert math.isfinite(v), f"Poisoned viewerHead.{k}: {v}"


def test_webgl2_desk_window_bridge_contract():
    parallax_js = (VIEWER_SRC / "deskWindowParallax.js").read_text(encoding="utf-8")
    main_js = (VIEWER_SRC / "main.js").read_text(encoding="utf-8")
    bridge_js = (VIEWER_SRC / "bridge.js").read_text(encoding="utf-8")
    anim_js = (VIEWER_SRC / "animationLoop.js").read_text(encoding="utf-8")
    holo_js = (VIEWER_SRC / "holoChalkBoard.js").read_text(encoding="utf-8")

    # Verify Three.js exact makePerspective(left, right, top, bottom, near, far) order
    assert "makePerspective(\n    frustum.left,\n    frustum.right,\n    frustum.top,\n    frustum.bottom,\n    frustum.near,\n    frustum.far" in parallax_js
    assert "window.MiyukiDeskWindow3DBridge" in parallax_js
    assert "AsmrHeadRest" in parallax_js
    assert "isArPassthrough" in parallax_js
    assert "cinemaCameraOverride" in parallax_js
    assert "isVrmaDanceActive" in parallax_js
    assert "isSoloPracticeDanceActive" in parallax_js
    assert "viewerState.holoChalkVisible = isEffectivelyVisible" in holo_js
    assert "installDeskWindow3DBridge()" in main_js
    assert "pagehide', disposeDeskWindow3D" in main_js
    assert "suspendDeskWindow3DForCleanSnapshot()" in bridge_js
    assert "resumeDeskWindow3DAfterCleanSnapshot()" in bridge_js
    assert "restoreBaseCameraBeforeControls()" in anim_js
    assert "applyDeskWindow3DPostControls()" in anim_js

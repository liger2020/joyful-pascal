"""
Unit & integration tests for Release 3.0-D Part 1 tools:
- tools/vcam/virtual_cam_bridge.py (--probe, --synthetic-test, --stdin-rgb24 framing & error handling)
- Binary Antimatter15 .splat (32 bytes/splat) & binary little-endian 3DGS .ply format + SH-DC color math.
"""

from __future__ import annotations

import hashlib
import json
import math
import struct
import subprocess
import sys
from pathlib import Path
from typing import Dict, List, Tuple

import numpy as np
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
VCAM_SCRIPT = REPO_ROOT / "tools" / "vcam" / "virtual_cam_bridge.py"
if str(VCAM_SCRIPT.parent) not in sys.path:
    sys.path.insert(0, str(VCAM_SCRIPT.parent))

import virtual_cam_bridge as vcam  # noqa: E402

SH_C0 = 0.28209479177387814
SPLAT_RECORD_FMT = "<3f3f4B4B"
SPLAT_RECORD_BYTES = struct.calcsize(SPLAT_RECORD_FMT)


def _pack_splat_records(records: List[Tuple[Tuple[float, float, float], Tuple[float, float, float], Tuple[int, int, int, int], Tuple[int, int, int, int]]]) -> bytes:
    assert SPLAT_RECORD_BYTES == 32
    chunks = []
    for pos, scale, rgba, rot in records:
        chunks.append(
            struct.pack(
                SPLAT_RECORD_FMT,
                pos[0], pos[1], pos[2],
                scale[0], scale[1], scale[2],
                rgba[0], rgba[1], rgba[2], rgba[3],
                rot[0], rot[1], rot[2], rot[3],
            )
        )
    return b"".join(chunks)


def _unpack_splat_records(payload: bytes) -> List[Dict[str, object]]:
    assert len(payload) > 0 and len(payload) % 32 == 0
    out: List[Dict[str, object]] = []
    for off in range(0, len(payload), 32):
        px, py, pz, sx, sy, sz, r, g, b, a, rw, rx, ry, rz = struct.unpack_from(SPLAT_RECORD_FMT, payload, off)
        q = np.array([(rx - 128.0) / 128.0, (ry - 128.0) / 128.0, (rz - 128.0) / 128.0, (rw - 128.0) / 128.0], dtype=np.float64)
        norm = float(np.linalg.norm(q))
        q = (q / norm) if norm > 1e-8 else np.array([0.0, 0.0, 0.0, 1.0], dtype=np.float64)
        out.append(
            {
                "pos": (px, py, pz),
                "scale": (sx, sy, sz),
                "rgba": (r / 255.0, g / 255.0, b / 255.0, a / 255.0),
                "rot_xyzw": tuple(q.tolist()),
            }
        )
    return out


def _build_3dgs_binary_ply(
    splats: List[Dict[str, object]],
) -> bytes:
    header_lines = [
        "ply",
        "format binary_little_endian 1.0",
        f"element vertex {len(splats)}",
        "property float x",
        "property float y",
        "property float z",
        "property float f_dc_0",
        "property float f_dc_1",
        "property float f_dc_2",
        "property float opacity",
        "property float scale_0",
        "property float scale_1",
        "property float scale_2",
        "property float rot_0",
        "property float rot_1",
        "property float rot_2",
        "property float rot_3",
        "end_header",
    ]
    header = ("\n".join(header_lines) + "\n").encode("ascii")
    rec_fmt = "<14f"
    body = bytearray()
    for s in splats:
        pos = s["pos"]
        dc = s["f_dc"]
        sc = s["log_scale"]
        rot = s["rot_wxyz"]
        body.extend(
            struct.pack(
                rec_fmt,
                pos[0], pos[1], pos[2],
                dc[0], dc[1], dc[2],
                float(s["raw_opacity"]),
                sc[0], sc[1], sc[2],
                rot[0], rot[1], rot[2], rot[3],
            )
        )
    return header + bytes(body)


def _sh_dc_to_rgb(dc: Tuple[float, float, float]) -> Tuple[float, float, float]:
    return tuple(max(0.0, min(1.0, 0.5 + SH_C0 * c)) for c in dc)


def _sigmoid(x: float) -> float:
    x = max(-20.0, min(20.0, x))
    return 1.0 / (1.0 + math.exp(-x))


def test_virtual_cam_bridge_probe_returns_valid_json_and_exits_zero() -> None:
    res = subprocess.run(
        [sys.executable, str(VCAM_SCRIPT), "--probe"],
        capture_output=True,
        text=True,
        check=False,
    )
    assert res.returncode == 0, f"--probe failed: stderr={res.stderr}"
    payload = json.loads(res.stdout)
    assert isinstance(payload["pyvirtualcamInstalled"], bool)
    assert isinstance(payload["backends"], list)
    assert isinstance(payload["available"], bool)
    if not payload["pyvirtualcamInstalled"]:
        assert payload["available"] is False
        assert payload["backends"] == []


def test_virtual_cam_bridge_synthetic_test_round_trip() -> None:
    width, height, fps, frames = 160, 90, 30.0, 8
    res = subprocess.run(
        [
            sys.executable,
            str(VCAM_SCRIPT),
            "--synthetic-test",
            "--width", str(width),
            "--height", str(height),
            "--fps", str(fps),
            "--frames", str(frames),
        ],
        capture_output=True,
        text=True,
        check=False,
    )
    assert res.returncode == 0, f"--synthetic-test failed: stderr={res.stderr}"
    summary = json.loads(res.stdout)
    assert summary["ok"] is True
    assert summary["mode"] == "synthetic-test"
    assert summary["width"] == width
    assert summary["height"] == height
    assert summary["framesSent"] == frames
    assert summary["bytesProcessed"] == frames * width * height * 3
    assert summary["partialTrailingBytes"] == 0
    assert len(summary["checksums"]) == frames
    assert len(set(summary["checksums"])) == frames


def test_virtual_cam_bridge_stdin_rgb24_dry_run_and_partial_frame_guard() -> None:
    width, height, n_frames = 64, 36, 5
    frames_bytes = []
    expected_hashes = []
    for i in range(n_frames):
        arr = np.full((height, width, 3), fill_value=(i * 41 + 7) % 256, dtype=np.uint8)
        raw = arr.tobytes()
        frames_bytes.append(raw)
        expected_hashes.append(hashlib.sha256(raw).hexdigest()[:16])

    trailing_partial = b"\xAA\xBB\xCC\xDD\xEE" * 3 + b"\x11\x22"  # 17 trailing bytes
    stdin_payload = b"".join(frames_bytes) + trailing_partial

    res = subprocess.run(
        [
            sys.executable,
            str(VCAM_SCRIPT),
            "--stdin-rgb24",
            "--dry-run",
            "--width", str(width),
            "--height", str(height),
            "--fps", "30",
        ],
        input=stdin_payload,
        capture_output=True,
        check=False,
    )
    assert res.returncode == 0, f"--stdin-rgb24 --dry-run failed: {res.stderr.decode('utf-8', errors='replace')}"
    summary = json.loads(res.stdout.decode("utf-8"))
    assert summary["ok"] is True
    assert summary["framesSent"] == n_frames
    assert summary["partialTrailingBytes"] == len(trailing_partial)
    assert summary["checksums"] == expected_hashes
    assert b"partial trailing stdin frame" in res.stderr


def test_virtual_cam_bridge_invalid_args_and_unavailable_driver_fail_cleanly() -> None:
    bad_dims = subprocess.run(
        [sys.executable, str(VCAM_SCRIPT), "--synthetic-test", "--width", "4", "--height", "4"],
        capture_output=True,
        text=True,
        check=False,
    )
    assert bad_dims.returncode == 2
    err = json.loads(bad_dims.stderr)
    assert err["ok"] is False

    probe = vcam.probe_virtual_camera()
    if not probe["available"]:
        no_cam = subprocess.run(
            [sys.executable, str(VCAM_SCRIPT), "--stdin-rgb24", "--width", "64", "--height", "36"],
            input=b"\x00" * (64 * 36 * 3),
            capture_output=True,
            check=False,
        )
        assert no_cam.returncode == 1
        err_json = json.loads(no_cam.stderr.decode("utf-8"))
        assert err_json["ok"] is False
        assert "Traceback" not in no_cam.stderr.decode("utf-8")


def test_antimatter15_splat_binary_format_32_bytes_per_splat(tmp_path: Path) -> None:
    records = [
        ((0.0, 1.5, -2.0), (0.12, 0.25, 0.08), (255, 128, 64, 230), (255, 128, 128, 128)),
        ((-1.2, 0.5, -3.1), (0.20, 0.04, 0.20), (40, 180, 240, 200), (192, 192, 128, 128)),
        ((1.4, 2.25, -1.8), (0.10, 0.10, 0.10), (250, 210, 120, 255), (128, 255, 128, 128)),
    ]
    raw = _pack_splat_records(records)
    assert len(raw) == 3 * 32

    splat_file = tmp_path / "sample_alcove.splat"
    splat_file.write_bytes(raw)
    parsed = _unpack_splat_records(splat_file.read_bytes())
    assert len(parsed) == 3

    assert parsed[0]["pos"] == pytest.approx((0.0, 1.5, -2.0), abs=1e-6)
    assert parsed[0]["scale"] == pytest.approx((0.12, 0.25, 0.08), abs=1e-6)
    assert parsed[0]["rgba"] == pytest.approx((1.0, 128 / 255.0, 64 / 255.0, 230 / 255.0), abs=1e-4)
    for item in parsed:
        q = np.array(item["rot_xyzw"], dtype=np.float64)
        assert float(np.linalg.norm(q)) == pytest.approx(1.0, abs=1e-6)


def test_3dgs_binary_ply_sh_dc_exp_scale_sigmoid_and_ambient_tint(tmp_path: Path) -> None:
    # Two splats: one bright warm lantern with high opacity, one dim cool shadow with low opacity
    splats = [
        {
            "pos": (0.0, 2.0, -2.0),
            "f_dc": (1.5, 0.8, -0.5),
            "raw_opacity": 2.5,
            "log_scale": (math.log(0.15), math.log(0.20), math.log(0.10)),
            "rot_wxyz": (1.0, 0.0, 0.0, 0.0),
        },
        {
            "pos": (-1.0, 0.5, -2.5),
            "f_dc": (-1.0, -0.5, 1.2),
            "raw_opacity": -2.0,
            "log_scale": (math.log(0.25), math.log(0.03), math.log(0.25)),
            "rot_wxyz": (0.70710678, 0.0, 0.70710678, 0.0),
        },
    ]
    ply_bytes = _build_3dgs_binary_ply(splats)
    ply_path = tmp_path / "sample_3dgs.ply"
    ply_path.write_bytes(ply_bytes)

    raw = ply_path.read_bytes()
    marker = b"end_header\n"
    idx = raw.index(marker)
    body = raw[idx + len(marker):]
    assert len(body) == 2 * 14 * 4

    # Verify SH-DC color math, exp(scale), sigmoid(opacity), and opacity-weighted ambient tint
    weights = []
    colors = []
    for i in range(2):
        vals = struct.unpack_from("<14f", body, i * 56)
        x, y, z, dc0, dc1, dc2, op, s0, s1, s2, rw, rx, ry, rz = vals
        rgb = _sh_dc_to_rgb((dc0, dc1, dc2))
        alpha = _sigmoid(op)
        scales = (math.exp(s0), math.exp(s1), math.exp(s2))
        q_norm = math.sqrt(rw * rw + rx * rx + ry * ry + rz * rz)
        assert q_norm == pytest.approx(1.0, abs=1e-5)
        assert all(0.0 <= c <= 1.0 for c in rgb)
        assert 0.0 < alpha < 1.0
        assert all(sc > 0.0 for sc in scales)
        colors.append(rgb)
        weights.append(alpha)

    assert colors[0][0] == pytest.approx(min(1.0, 0.5 + SH_C0 * 1.5), abs=1e-6)
    assert colors[0][1] == pytest.approx(0.5 + SH_C0 * 0.8, abs=1e-6)
    assert colors[0][2] == pytest.approx(0.5 + SH_C0 * (-0.5), abs=1e-6)
    assert weights[0] > 0.92
    assert weights[1] < 0.13

    total_w = sum(weights)
    amb_r = sum(c[0] * w for c, w in zip(colors, weights)) / total_w
    amb_b = sum(c[2] * w for c, w in zip(colors, weights)) / total_w
    # Opacity-weighted ambient tint must be strongly dominated by the high-opacity warm splat
    assert amb_r > amb_b + 0.35


def test_virtual_cam_bridge_mocked_pyvirtualcam_probe_and_live_stream(monkeypatch: pytest.MonkeyPatch) -> None:
    """Exercise live pyvirtualcam probe & Camera.send path deterministically via mocked pyvirtualcam module."""
    import io
    import types

    sent_frames: List[np.ndarray] = []
    sleep_calls = 0
    opened_kwargs: List[Dict[str, object]] = []

    class FakePixelFormat:
        RGB = "rgb"

    class FakeCamera:
        def __init__(self, **kwargs: object) -> None:
            opened_kwargs.append(dict(kwargs))
            backend = kwargs.get("backend")
            if backend == "unitycapture":
                raise RuntimeError("UnityCapture not registered")
            self.device = kwargs.get("device") or "OBS Virtual Camera"
            self.backend = backend or "obs"

        def __enter__(self) -> "FakeCamera":
            return self

        def __exit__(self, exc_type: object, exc: object, tb: object) -> None:
            return None

        def send(self, frame: np.ndarray) -> None:
            assert frame.flags["C_CONTIGUOUS"]
            assert frame.dtype == np.uint8
            sent_frames.append(frame.copy())

        def sleep_until_next_frame(self) -> None:
            nonlocal sleep_calls
            sleep_calls += 1

    fake_mod = types.ModuleType("pyvirtualcam")
    fake_mod.PixelFormat = FakePixelFormat  # type: ignore[attr-defined]
    fake_mod.Camera = FakeCamera  # type: ignore[attr-defined]
    monkeypatch.setitem(sys.modules, "pyvirtualcam", fake_mod)
    monkeypatch.setattr(vcam, "_find_pyvirtualcam_spec", lambda: object())

    probe = vcam.probe_virtual_camera()
    assert probe["pyvirtualcamInstalled"] is True
    assert probe["available"] is True
    assert "obs" in probe["backends"]
    assert "unitycapture" not in probe["backends"]

    width, height, n_frames = 32, 24, 3
    raw_frames = [vcam.generate_synthetic_rgb24_frame(width, height, i) for i in range(n_frames)]
    stream = io.BytesIO(b"".join(f.tobytes() for f in raw_frames))

    summary = vcam.stream_stdin_rgb24(
        width=width,
        height=height,
        fps=30.0,
        backend="obs",
        device="OBS Virtual Camera",
        dry_run=False,
        stream=stream,
    )
    assert summary["ok"] is True
    assert summary["framesSent"] == n_frames
    assert summary["bytesProcessed"] == n_frames * width * height * 3
    assert summary["device"] == "OBS Virtual Camera"
    assert summary["backend"] == "obs"
    assert len(sent_frames) == n_frames
    assert sleep_calls == n_frames
    for expected, actual in zip(raw_frames, sent_frames):
        assert np.array_equal(expected, actual)


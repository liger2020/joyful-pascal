"""
Unit tests for tools/mocap/extract_video_pose3d.py and setup_mocap_env.py
covering 29.97 fps timestamp fidelity, lazy streaming decode, rotation=90 handler,
ByteTrack crossing ID stability & re-acquire timeout, audio PTS alignment/trimming,
quality span detection, and path resolution precedence.
"""

from __future__ import annotations

import json
import math
import sys
import wave
from fractions import Fraction
from pathlib import Path

import av
import numpy as np
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
MOCAP_DIR = REPO_ROOT / "tools" / "mocap"
if str(MOCAP_DIR) not in sys.path:
    sys.path.insert(0, str(MOCAP_DIR))

import extract_video_pose3d as ext  # noqa: E402
import setup_mocap_env as env_setup  # noqa: E402


def _write_synthetic_mp4(
    path: Path,
    width: int = 160,
    height: int = 120,
    n_frames: int = 30,
    fps_frac: Fraction = Fraction(30, 1),
    start_pts_sec: float = 0.0,
    rotation_deg: int = 0,
    with_audio: bool = False,
) -> None:
    tb = Fraction(1, 30000)
    with av.open(str(path), mode="w") as container:
        vs = container.add_stream("libx264", rate=fps_frac)
        vs.width = width
        vs.height = height
        vs.pix_fmt = "yuv420p"
        vs.codec_context.time_base = tb
        vs.time_base = tb
        if rotation_deg != 0:
            vs.set_display_rotation(rotation_deg)

        aus = None
        if with_audio:
            aus = container.add_stream("aac", rate=44100)
            aus.time_base = Fraction(1, 44100)

        for i in range(n_frames):
            img = np.zeros((height, width, 3), dtype=np.uint8)
            img[:, :, 0] = (i * 7) % 255
            img[10:30, 10:30, 1] = 220  # asymmetric marker to verify rotation
            vf = av.VideoFrame.from_ndarray(img, format="bgr24")
            t_sec = start_pts_sec + float(i / fps_frac)
            vf.pts = int(round(t_sec / float(tb)))
            vf.time_base = tb
            for pkt in vs.encode(vf):
                container.mux(pkt)
        for pkt in vs.encode():
            container.mux(pkt)

        if aus is not None:
            total_dur = start_pts_sec + float(n_frames / fps_frac)
            sr = 44100
            chunk = 1024
            cursor = 0
            while cursor / sr < total_dur + 0.1:
                t_arr = (np.arange(chunk, dtype=np.float64) + cursor) / sr
                sig = (0.35 * np.sin(2.0 * math.pi * 440.0 * t_arr)).astype(np.float32)
                stereo = np.stack([sig, sig], axis=0)
                af = av.AudioFrame.from_ndarray(stereo, format="fltp", layout="stereo")
                af.sample_rate = sr
                af.pts = cursor
                for pkt in aus.encode(af):
                    container.mux(pkt)
                cursor += chunk
            for pkt in aus.encode():
                container.mux(pkt)


def test_2997_fps_timestamp_fidelity(tmp_path: Path):
    mp4_path = tmp_path / "ntsc_2997.mp4"
    fps_frac = Fraction(30000, 1001)
    _write_synthetic_mp4(mp4_path, n_frames=30, fps_frac=fps_frac, start_pts_sec=1.25)

    info = {}
    items = list(ext.iter_decoded_video_frames(mp4_path, stream_info_out=info))
    assert len(items) == 30
    assert abs(float(info["native_fps"]) - (30000.0 / 1001.0)) < 0.02
    assert round(float(info["native_fps"]), 2) == 29.97
    assert abs(float(info["first_pts_sec"]) - 1.25) < 0.02

    dts = np.diff([it["rel_sec"] for it in items])
    expected_dt = 1001.0 / 30000.0
    assert np.allclose(dts, expected_dt, atol=0.002)


def test_streaming_decode_generator_stays_lazy(tmp_path: Path):
    mp4_path = tmp_path / "lazy_stream.mp4"
    _write_synthetic_mp4(mp4_path, n_frames=18)

    info = {}
    gen = ext.iter_decoded_video_frames(mp4_path, stream_info_out=info)
    # Before iterating, zero frames have been decoded
    assert info == {}

    first = next(gen)
    assert first["index"] == 0
    assert info["yielded_frames"] == 1

    second = next(gen)
    assert second["index"] == 1
    assert info["yielded_frames"] == 2
    gen.close()


def test_rotation_handler_90_degrees(tmp_path: Path):
    mp4_path = tmp_path / "rot90.mp4"
    # Stored landscape 160x120 with display rotation 90 -> rotated upright 120x160
    _write_synthetic_mp4(mp4_path, width=160, height=120, n_frames=4, rotation_deg=90)

    items = list(ext.iter_decoded_video_frames(mp4_path))
    assert len(items) == 4
    assert items[0]["rotation_deg"] == 90
    assert items[0]["width"] == 120
    assert items[0]["height"] == 160
    assert items[0]["bgr"].shape == (160, 120, 3)


def test_tracker_keeps_id_through_synthetic_crossing_and_reacquires():
    w, h = 640, 480
    tracker = ext.PrimaryPersonTracker(w, h, person_index=0, min_iou=0.30, max_lost_frames=15)

    # Dancer A moves left->right (y=80..400), Dancer B moves right->left (y=90..390)
    # At frame 0, Dancer A is slightly larger/more centered -> picked as person 0
    a_xs = []
    for f in range(30):
        ax1 = 160.0 + f * 10.0
        bx1 = 420.0 - f * 10.0
        bb_a = [ax1, 80.0, ax1 + 110.0, 400.0]
        bb_b = [bx1, 90.0, bx1 + 100.0, 390.0]
        picked, status = tracker.update([bb_b, bb_a] if f % 2 else [bb_a, bb_b])
        assert picked is not None
        assert status in ("initialized", "matched")
        a_xs.append(picked[0])

    # Tracked x must follow Dancer A smoothly from 160 -> 450 without jumping onto Dancer B
    assert a_xs[0] == pytest.approx(160.0)
    assert a_xs[-1] == pytest.approx(450.0)
    assert max(abs(a_xs[i + 1] - a_xs[i]) for i in range(len(a_xs) - 1)) < 15.0

    # Test 15-frame lost-track timeout + re-acquire
    for _ in range(15):
        bb, st = tracker.update([])
        assert st == "lost_stale"
        assert bb is not None
    # 16th missing frame exceeds timeout; on candidate appearance it re-acquires nearest
    bb_re, st_re = tracker.update([[50.0, 80.0, 150.0, 400.0], [440.0, 85.0, 550.0, 395.0]])
    assert st_re == "reacquired"
    assert bb_re[0] == pytest.approx(440.0)


def test_audio_pts_alignment_and_trim_and_quality_report(tmp_path: Path):
    mp4_path = tmp_path / "av_offset.mp4"
    _write_synthetic_mp4(mp4_path, n_frames=60, fps_frac=Fraction(30, 1), start_pts_sec=0.50, with_audio=True)

    wav_path = tmp_path / "trimmed.wav"
    out = ext.extract_audio_wav(mp4_path, wav_path, win_start_sec=0.50, win_end_sec=1.50)
    assert out is not None and out.exists()
    with wave.open(str(out), "rb") as wf:
        dur = wf.getnframes() / float(wf.getframerate())
    assert 0.85 <= dur <= 1.15

    # 48kHz AAC audio starting at t=1.00s must align via resampled frame time_base (not 48kHz stream time_base)
    mp4_48k = tmp_path / "av_48k_offset.mp4"
    with av.open(str(mp4_48k), mode="w") as c:
        aus = c.add_stream("aac", rate=48000)
        aus.time_base = Fraction(1, 48000)
        sr48 = 48000
        chunk = 1024
        for k in range(140):  # ~3.0s starting at 1.0s
            t_arr = (np.arange(chunk, dtype=np.float64) + k * chunk) / sr48
            # 440Hz before t=2.0s (relative 1.0s), 880Hz from t=2.0s onward
            freq = 880.0 if (1.0 + k * chunk / sr48) >= 2.0 else 440.0
            sig = (0.35 * np.sin(2.0 * math.pi * freq * t_arr)).astype(np.float32)
            af = av.AudioFrame.from_ndarray(np.stack([sig, sig], axis=0), format="fltp", layout="stereo")
            af.sample_rate = sr48
            af.pts = sr48 + k * chunk
            for pkt in aus.encode(af):
                c.mux(pkt)
        for pkt in aus.encode():
            c.mux(pkt)

    wav_48k = tmp_path / "trimmed_48k.wav"
    out_48k = ext.extract_audio_wav(mp4_48k, wav_48k, win_start_sec=2.00, win_end_sec=3.00)
    assert out_48k is not None and out_48k.exists()
    with wave.open(str(out_48k), "rb") as wf:
        dur_48k = wf.getnframes() / float(wf.getframerate())
    assert 0.90 <= dur_48k <= 1.08, f"48kHz PTS-aligned trim duration drifted: {dur_48k:.3f}s"

    # Seed bbox & person_index ranking sanity check
    trk_seed = ext.PrimaryPersonTracker(640, 480, seed_bbox_xyxy=ext.parse_seed_bbox("390,90,120,300"))
    bb_s, st_s = trk_seed.update([[50.0, 80.0, 170.0, 380.0], [400.0, 90.0, 520.0, 390.0]])
    assert st_s == "seed_matched" and bb_s[0] == pytest.approx(400.0)

    trk_p1 = ext.PrimaryPersonTracker(640, 480, person_index=1)
    bb_p1, st_p1 = trk_p1.update([[240.0, 60.0, 400.0, 420.0], [30.0, 120.0, 130.0, 360.0]])
    assert st_p1 == "initialized" and bb_p1[0] == pytest.approx(30.0)

    # Quality report flags <0.45 for >=0.5s
    scores = np.full((60, 133), 0.85, dtype=np.float32)
    scores[15:36, :17] = 0.25  # 21 frames @ 30fps = 0.70s < 0.45
    det = np.ones((60,), dtype=bool)
    ts = np.arange(60, dtype=np.float64) / 30.0
    rep = ext.compute_quality_report(scores, det, ts, fps=30.0)
    assert len(rep["low_confidence_spans"]) == 1
    assert rep["low_confidence_spans"][0]["duration_sec"] >= 0.5


def test_path_resolution_precedence_and_pinned_sha(tmp_path: Path, monkeypatch):
    cfg_file = tmp_path / "mocap_config.json"
    cfg_file.write_text(json.dumps({
        "mocap_python": "C:/from_cfg/python.exe",
        "blender": "C:/from_cfg/blender.exe",
        "cache_dir": "C:/from_cfg/models",
    }), encoding="utf-8")

    monkeypatch.delenv("JP_MOCAP_PYTHON", raising=False)
    monkeypatch.delenv("JP_BLENDER_EXE", raising=False)
    monkeypatch.delenv("JP_MOCAP_MODELS", raising=False)

    # Config wins over default
    r1 = env_setup.resolve_mocap_paths(config_path=cfg_file)
    assert r1["blender"] == Path("C:/from_cfg/blender.exe")

    # Env wins over config
    monkeypatch.setenv("JP_BLENDER_EXE", "C:/from_env/blender.exe")
    r2 = env_setup.resolve_mocap_paths(config_path=cfg_file)
    assert r2["blender"] == Path("C:/from_env/blender.exe")

    # CLI wins over env
    r3 = env_setup.resolve_mocap_paths(blender_exe=Path("C:/from_cli/blender.exe"), config_path=cfg_file)
    assert r3["blender"] == Path("C:/from_cli/blender.exe")

    # Pinned SHA256 constants match MODEL_SPECS
    assert len(env_setup.PINNED_MODEL_SHA256["det"]) == 64
    assert len(env_setup.PINNED_MODEL_SHA256["pose"]) == 64
    assert env_setup.MODEL_SPECS["det"]["sha256"] == env_setup.PINNED_MODEL_SHA256["det"]
    assert env_setup.MODEL_SPECS["pose"]["sha256"] == env_setup.PINNED_MODEL_SHA256["pose"]

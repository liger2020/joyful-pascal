"""
Unit & integration tests for tools/mocap/webcam_pose_streamer.py and tools/mocap/encode_mv_mp4.py.
"""

from __future__ import annotations

import json
import math
import socket
import subprocess
import sys
import wave
from pathlib import Path

import av
import numpy as np
import pytest
from PIL import Image

REPO_ROOT = Path(__file__).resolve().parents[2]
MOCAP_DIR = REPO_ROOT / "tools" / "mocap"
if str(MOCAP_DIR) not in sys.path:
    sys.path.insert(0, str(MOCAP_DIR))

import clean_and_solve_motion as solver  # noqa: E402
import encode_mv_mp4 as encoder  # noqa: E402
import webcam_pose_streamer as streamer  # noqa: E402


def _write_test_wav(path: Path, duration_sec: float = 1.2, sample_rate: int = 48000) -> None:
    n_samples = int(round(duration_sec * sample_rate))
    t = np.arange(n_samples, dtype=np.float64) / float(sample_rate)
    left = (0.35 * np.sin(2.0 * math.pi * 440.0 * t) * 32767.0).astype(np.int16)
    right = (0.35 * np.sin(2.0 * math.pi * 660.0 * t) * 32767.0).astype(np.int16)
    stereo = np.column_stack([left, right])
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(sample_rate)
        wf.writeframes(np.ascontiguousarray(stereo, dtype=np.int16).tobytes())


def test_webcam_streamer_synthetic_udp_npz_and_rtmw3d_solve(tmp_path: Path):
    raw_npz = tmp_path / "webcam_raw_pose.npz"
    solved_npz = tmp_path / "webcam_solved.npz"

    recv_sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    recv_sock.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 256 * 1024)
    recv_sock.bind(("127.0.0.1", 0))
    recv_sock.settimeout(2.0)
    port = recv_sock.getsockname()[1]

    try:
        summary = streamer.run_streamer(
            source="synthetic",
            udp_host="127.0.0.1",
            udp_port=port,
            mirror=False,
            fps=30.0,
            record_npz=raw_npz,
            max_frames=35,
            sleep_realtime=False,
        )
        assert summary["frames_sent"] == 35

        packets = []
        for _ in range(35):
            data, _ = recv_sock.recvfrom(65535)
            packets.append(json.loads(data.decode("utf-8")))
    finally:
        recv_sock.close()

    assert len(packets) == 35
    prev_quats = {}
    for idx, pkt in enumerate(packets):
        assert pkt["type"] == "live_pose"
        assert pkt["frameIndex"] == idx
        hips = np.array(pkt["hipsOffset"], dtype=np.float64)
        assert hips.shape == (3,) and np.all(np.isfinite(hips))

        bones = pkt["bones"]
        assert set(bones.keys()) == set(streamer.STREAMER_BONES)
        for bname, qlist in bones.items():
            q = np.array(qlist, dtype=np.float64)
            assert q.shape == (4,)
            assert np.all(np.isfinite(q))
            norm = float(np.linalg.norm(q))
            assert norm == pytest.approx(1.0, abs=1e-4), f"Non-unit quaternion for {bname}: {norm}"
            if bname in prev_quats:
                # Continuity hemisphere check
                assert float(np.dot(prev_quats[bname], q)) >= -1e-4, f"Hemisphere flip on {bname} frame {idx}"
            prev_quats[bname] = q

        expr = pkt["expressions"]
        assert set(expr.keys()) == {"blinkLeft", "blinkRight", "aa", "oh"}
        for k, val in expr.items():
            assert 0.0 <= float(val) <= 1.0, f"Expression {k} out of bounds: {val}"

    # Verify zero raw image files written to tmp_path
    image_files = [p for p in tmp_path.iterdir() if p.suffix.lower() in {".png", ".jpg", ".jpeg", ".bmp"}]
    assert image_files == []

    # Verify raw_pose.npz matches extract_video_pose3d schema and solves cleanly via clean_and_solve_motion
    assert raw_npz.exists()
    with np.load(raw_npz, allow_pickle=False) as raw:
        assert raw["keypoints_3d"].shape == (35, 133, 3)
        assert raw["keypoints_2d"].shape == (35, 133, 2)
        assert raw["scores"].shape == (35, 133)
        assert raw["bboxes"].shape == (35, 4)
        assert raw["detected_mask"].shape == (35,)
        assert raw["timestamps"].shape == (35,)
        assert bool(np.all(raw["detected_mask"]))

    solve_meta = solver.solve_motion(raw_npz, solved_npz, backend="rtmw3d", smooth="dance")
    assert solved_npz.exists()
    assert int(solve_meta["frame_count"]) == 35
    with np.load(solved_npz, allow_pickle=False) as solved:
        assert solved["q_pelvis_b"].shape == (35, 4)
        assert solved["hips_offset_u"].shape == (35, 3)
        assert np.all(np.isfinite(solved["q_pelvis_b"]))
        assert np.all(np.isfinite(solved["hips_offset_u"]))


def test_webcam_streamer_mirror_lr_symmetry():
    ret_unmir = streamer.LivePoseRetargeter(mirror=False)
    ret_mir = streamer.LivePoseRetargeter(mirror=True)

    for i in range(12):
        k3, k2, sc, _bb = streamer.generate_synthetic_rtmw3d_frame(i, fps=30.0)
        # Asymmetric right eye blink on frame 5
        if i == 5:
            for k in (1, 2, 4, 5):
                idx = streamer.COCO_FACE_START + 36 + k
                k2[idx, 1] = k2[streamer.COCO_FACE_START + 36, 1]

        q_orig, hips_orig, expr_orig = ret_unmir.process_frame(k3, k2, sc, i / 30.0)
        q_mir, hips_mir, expr_mir = ret_mir.process_frame(k3, k2, sc, i / 30.0)

        # Hips X offset flips sign under mirror
        assert hips_mir[0] == pytest.approx(-hips_orig[0], abs=1e-4)
        assert hips_mir[1] == pytest.approx(hips_orig[1], abs=1e-4)
        assert hips_mir[2] == pytest.approx(hips_orig[2], abs=1e-4)

        # Sagittal mirror of quaternion (x, y, z, w) is (x, -y, -z, w)
        def _sagittal_mirror(q: np.ndarray) -> np.ndarray:
            return np.array([q[0], -q[1], -q[2], q[3]], dtype=np.float64)

        for l_bone, r_bone in (
            ("LeftUpperArm", "RightUpperArm"),
            ("LeftLowerArm", "RightLowerArm"),
            ("LeftUpperLeg", "RightUpperLeg"),
        ):
            expected_l = _sagittal_mirror(q_orig[r_bone])
            dot_l = abs(float(np.dot(q_mir[l_bone], expected_l)))
            assert dot_l > 0.995, f"{l_bone} mirror mismatch on frame {i}: dot={dot_l:.4f}"

            expected_r = _sagittal_mirror(q_orig[l_bone])
            dot_r = abs(float(np.dot(q_mir[r_bone], expected_r)))
            assert dot_r > 0.995, f"{r_bone} mirror mismatch on frame {i}: dot={dot_r:.4f}"

        # Blink channels swap under mirror
        assert expr_mir["blinkLeft"] == pytest.approx(expr_orig["blinkRight"], abs=1e-4)
        assert expr_mir["blinkRight"] == pytest.approx(expr_orig["blinkLeft"], abs=1e-4)


def test_encode_mv_mp4_frames_dir_and_pyav_decode(tmp_path: Path):
    frames_dir = tmp_path / "frames"
    frames_dir.mkdir(parents=True, exist_ok=True)
    wav_path = tmp_path / "track.wav"
    out_mp4 = tmp_path / "mv_from_dir.mp4"

    width, height, fps, n_frames = 320, 180, 24.0, 24
    _write_test_wav(wav_path, duration_sec=1.5, sample_rate=48000)

    for i in range(n_frames):
        arr = np.zeros((height, width, 3), dtype=np.uint8)
        arr[:, :, 0] = (i * 10) % 255
        arr[:, :, 1] = 120
        arr[:, :, 2] = 200
        Image.fromarray(arr, mode="RGB").save(frames_dir / f"frame_{i:04d}.png")

    res = subprocess.run(
        [
            sys.executable,
            str(MOCAP_DIR / "encode_mv_mp4.py"),
            "--output", str(out_mp4),
            "--width", str(width),
            "--height", str(height),
            "--fps", str(fps),
            "--frames-dir", str(frames_dir),
            "--audio-wav", str(wav_path),
            "--codec", "libx264",
        ],
        capture_output=True,
        text=True,
        check=False,
    )
    assert res.returncode == 0, f"encode_mv_mp4.py failed: {res.stderr}"
    assert out_mp4.exists() and out_mp4.stat().st_size > 1000

    with av.open(str(out_mp4), mode="r") as container:
        assert len(container.streams.video) == 1
        assert len(container.streams.audio) == 1
        vs = container.streams.video[0]
        aus = container.streams.audio[0]
        assert vs.width == width
        assert vs.height == height
        assert "h264" in vs.codec_context.name.lower()
        assert "aac" in aus.codec_context.name.lower()

        decoded_v = [f for f in container.decode(vs)]
        assert len(decoded_v) == n_frames
        container.seek(0)
        decoded_a = [f for f in container.decode(aus)]
        total_samples = sum(f.samples for f in decoded_a)
        expected_samples = int(round((n_frames / fps) * 48000))
        # AAC priming + frame padding allows >= expected_samples within 2048 samples, never dropping chunks
        assert total_samples >= expected_samples
        assert abs(total_samples - expected_samples) <= 2048


def test_encode_mv_mp4_stdin_rgb24_with_partial_frame_guard(tmp_path: Path):
    wav_path = tmp_path / "audio_44k.wav"
    out_mp4 = tmp_path / "mv_from_stdin.mp4"
    width, height, fps, n_frames = 160, 120, 30.0, 15
    _write_test_wav(wav_path, duration_sec=1.0, sample_rate=44100)

    raw_chunks = []
    for i in range(n_frames):
        frame = np.full((height, width, 3), fill_value=(i * 15) % 255, dtype=np.uint8)
        raw_chunks.append(frame.tobytes())
    # Append an incomplete trailing partial frame to verify partial-frame guard
    raw_chunks.append(b"\x11\x22\x33" * 17)
    stdin_payload = b"".join(raw_chunks)

    res = subprocess.run(
        [
            sys.executable,
            str(MOCAP_DIR / "encode_mv_mp4.py"),
            "--output", str(out_mp4),
            "--width", str(width),
            "--height", str(height),
            "--fps", str(fps),
            "--stdin-rgb24",
            "--audio-wav", str(wav_path),
            "--audio-rate", "44100",
        ],
        input=stdin_payload,
        capture_output=True,
        check=False,
    )
    assert res.returncode == 0, f"stdin encode failed: {res.stderr.decode('utf-8', errors='replace')}"
    assert b"partial trailing stdin frame" in res.stderr
    assert out_mp4.exists()

    with av.open(str(out_mp4), mode="r") as container:
        vs = container.streams.video[0]
        aus = container.streams.audio[0]
        assert vs.width == width and vs.height == height
        assert sum(1 for _ in container.decode(vs)) == n_frames
        container.seek(0)
        total_samples = sum(f.samples for f in container.decode(aus))
        expected_samples = int(round((n_frames / fps) * 44100))
        assert total_samples >= expected_samples
        assert abs(total_samples - expected_samples) <= 2048


def test_encode_mv_mp4_empty_frames_cleans_up_temp_file(tmp_path: Path):
    out_mp4 = tmp_path / "empty.mp4"
    with pytest.raises(RuntimeError, match="No video frames"):
        encoder.encode_mp4(
            output_path=out_mp4,
            width=64,
            height=64,
            fps=30.0,
            frames=iter([]),
        )
    assert not out_mp4.exists()
    assert not out_mp4.with_suffix(".tmp.mp4").exists()


def test_webcam_streamer_embeds_env_session_token_without_cli_arg(monkeypatch: pytest.MonkeyPatch):
    """SEC-08: MIYUKI_WEBCAM_TOKEN env var is embedded in UDP JSON packets (never exposed via CLI argv)."""
    expected_token = "0123456789abcdef0123456789abcdef"
    monkeypatch.setenv("MIYUKI_WEBCAM_TOKEN", expected_token)

    recv_sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    recv_sock.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 256 * 1024)
    recv_sock.bind(("127.0.0.1", 0))
    recv_sock.settimeout(2.0)
    port = recv_sock.getsockname()[1]

    try:
        summary = streamer.run_streamer(
            source="synthetic",
            udp_host="127.0.0.1",
            udp_port=port,
            mirror=False,
            fps=30.0,
            max_frames=3,
            sleep_realtime=False,
        )
        assert summary["frames_sent"] == 3
        for _ in range(3):
            data, _ = recv_sock.recvfrom(16384)
            pkt = json.loads(data.decode("utf-8"))
            assert pkt.get("sessionToken") == expected_token
    finally:
        recv_sock.close()

    # Confirm CLI parser intentionally does NOT accept a --token flag (env-only secret passing)
    src_text = (MOCAP_DIR / "webcam_pose_streamer.py").read_text(encoding="utf-8")
    assert '"--token"' not in src_text and "'--token'" not in src_text


def test_encode_mv_mp4_probe_encoders_cli_returns_valid_json():
    res = subprocess.run(
        [sys.executable, str(MOCAP_DIR / "encode_mv_mp4.py"), "--probe-encoders"],
        capture_output=True,
        text=True,
        check=False,
    )
    assert res.returncode == 0, f"--probe-encoders failed: {res.stderr}"
    payload = json.loads(res.stdout.strip())
    assert "sdr" in payload and "hdr10" in payload
    assert "libx264" in payload["sdr"]
    assert len(payload["hdr10"]) >= 1
    assert payload["recommended_sdr"] in payload["sdr"]
    assert payload["recommended_hdr10"] in payload["hdr10"]


def test_encode_mv_mp4_hdr10_rgb48le_stdin_roundtrip_and_fallback_chain(tmp_path: Path):
    # Verify deterministic fallback order for HDR10 & SDR
    hdr_auto = encoder.resolve_codec_candidates("auto", hdr10=True)
    assert hdr_auto[:2] == ["av1_nvenc", "hevc_nvenc"]
    assert hdr_auto[-2:] == ["libsvtav1", "libx265"]
    # H.264 requested with HDR10 upgrades cleanly to HEVC 10-bit chain
    hdr_h264 = encoder.resolve_codec_candidates("h264", hdr10=True)
    assert "libx265" in hdr_h264 and "libx264" not in hdr_h264

    out_mp4 = tmp_path / "mv_hdr10_rgb48le.mp4"
    width, height, fps, n_frames = 320, 180, 60.0, 12

    # Build 16-bit LE ST.2084 PQ frames (reference white ~38055, specular highlight ~54000)
    raw_chunks = []
    for i in range(n_frames):
        frame = np.zeros((height, width, 3), dtype="<u2")
        frame[:, :, 0] = min(65535, 38055 + i * 1000)
        frame[:, :, 1] = 38055
        frame[:, :, 2] = 28000
        raw_chunks.append(frame.tobytes())

    res = subprocess.run(
        [
            sys.executable,
            str(MOCAP_DIR / "encode_mv_mp4.py"),
            "--output", str(out_mp4),
            "--width", str(width),
            "--height", str(height),
            "--fps", str(fps),
            "--codec", "auto",
            "--hdr10",
            "--stdin-rgb48le",
        ],
        input=b"".join(raw_chunks),
        capture_output=True,
        check=False,
    )
    assert res.returncode == 0, f"HDR10 rgb48le encode failed: {res.stderr.decode('utf-8', errors='replace')}"
    assert out_mp4.exists() and out_mp4.stat().st_size > 1000

    with av.open(str(out_mp4), mode="r") as container:
        assert len(container.streams.video) == 1
        vs = container.streams.video[0]
        assert vs.width == width and vs.height == height
        assert any(tag in vs.codec_context.name.lower() for tag in ("av1", "hevc", "h265"))
        # Verify 10-bit pixel format and HDR10 BT.2020 + PQ transfer metadata
        assert "10" in (vs.codec_context.pix_fmt or "").lower()
        assert vs.codec_context.color_primaries == 9
        assert vs.codec_context.color_trc == 16
        assert vs.codec_context.colorspace == 9
        decoded_v = [f for f in container.decode(vs)]
        assert len(decoded_v) == n_frames

    # Regression for non-16-byte-aligned even width (162 * 6 = 972 bytes, not divisible by 16)
    out_unaligned = tmp_path / "mv_hdr10_unaligned_162x90.mp4"
    uw, uh = 162, 90
    u_frames = [np.full((uh, uw, 3), 38055, dtype="<u2") for _ in range(4)]
    summary = encoder.encode_mp4(
        output_path=out_unaligned,
        width=uw,
        height=uh,
        fps=60.0,
        frames=iter(u_frames),
        codec="auto",
        hdr10=True,
        input_format="rgb48le",
    )
    assert out_unaligned.exists() and summary["video_frames"] == 4


def test_webcam_streamer_graceful_stop_file_flushes_npz_cleanly(tmp_path: Path):
    """BP-02: Creating --stop-file terminates a live recording cleanly and flushes --record-npz."""
    raw_npz = tmp_path / "graceful_stop_raw.npz"
    stop_flag = tmp_path / "stop_streamer.flag"

    recv_sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    recv_sock.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 256 * 1024)
    recv_sock.bind(("127.0.0.1", 0))
    recv_sock.settimeout(5.0)
    port = recv_sock.getsockname()[1]

    proc = subprocess.Popen(
        [
            sys.executable,
            str(MOCAP_DIR / "webcam_pose_streamer.py"),
            "--source", "synthetic",
            "--udp-host", "127.0.0.1",
            "--udp-port", str(port),
            "--fps", "30",
            "--max-frames", "3000",
            "--sleep-realtime",
            "--record-npz", str(raw_npz),
            "--stop-file", str(stop_flag),
        ],
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
    )

    received = 0
    try:
        while received < 5:
            data, _ = recv_sock.recvfrom(65535)
            pkt = json.loads(data.decode("utf-8"))
            assert pkt["type"] == "live_pose"
            received += 1

        # Process should still be running continuously and not yet flushed raw_npz
        assert proc.poll() is None
        assert not raw_npz.exists()

        # Trigger graceful shutdown via sentinel file
        stop_flag.write_text("stop\n", encoding="utf-8")
        stdout, stderr = proc.communicate(timeout=5.0)
        assert proc.returncode == 0, f"Expected clean exit 0 on --stop-file, got {proc.returncode}: {stderr}"
        assert "[webcam_pose_streamer] Streamed" in stdout
    finally:
        recv_sock.close()
        if proc.poll() is None:
            proc.kill()
            proc.wait(timeout=3.0)

    assert raw_npz.exists(), "Graceful stop must flush --record-npz inside finally: block."
    # Ensure atomic temp file was cleaned up
    leftover_tmps = list(tmp_path.glob("*.tmp.npz"))
    assert leftover_tmps == []

    with np.load(raw_npz, allow_pickle=False) as raw:
        n_recorded = int(raw["keypoints_3d"].shape[0])
        assert 5 <= n_recorded < 3000, f"Expected early graceful stop after >=5 frames, got {n_recorded}"
        assert raw["keypoints_3d"].shape == (n_recorded, 133, 3)
        assert raw["keypoints_2d"].shape == (n_recorded, 133, 2)
        assert raw["scores"].shape == (n_recorded, 133)
        assert raw["detected_mask"].shape == (n_recorded,)
        assert bool(np.all(raw["detected_mask"]))




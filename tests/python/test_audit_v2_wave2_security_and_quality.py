"""
Wave 2 Security & Code Quality Regression Tests:
  - SEC-03 + BP-20: Kokoro loopback HTTP server Host/Origin/Content-Type/Bearer/cap/timeout/keep-alive/signal
  - SEC-12: setup_mocap_env.py pinned packages, comfy_api.py loopback + output containment, webcam_pose_streamer.py loopback UDP default
  - BP-25: encode_mv_mp4.py PID/UUID-scoped temp filename & cleanup
"""

from __future__ import annotations

import importlib.util
import json
import socket
import sys
import threading
import time
from pathlib import Path

import numpy as np
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
KOKORO_SCRIPT = REPO_ROOT / "unity-miyuki-desktop" / "Tools" / "VoiceEngines" / "miyuki_kokoro_server.py"
MOCAP_DIR = REPO_ROOT / "tools" / "mocap"
COMFY3D_DIR = REPO_ROOT / "tools" / "comfy3d"

for p in (MOCAP_DIR, COMFY3D_DIR):
    if str(p) not in sys.path:
        sys.path.insert(0, str(p))

import comfy_api  # noqa: E402
import encode_mv_mp4  # noqa: E402
import setup_mocap_env  # noqa: E402
import webcam_pose_streamer  # noqa: E402


def _load_kokoro_module():
    spec = importlib.util.spec_from_file_location("miyuki_kokoro_server_testmod", str(KOKORO_SCRIPT))
    assert spec is not None and spec.loader is not None
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


class _FakeKokoroSynthesizer:
    def __init__(self, delay_sec: float = 0.0):
        self.delay_sec = delay_sec
        self.preset_names = ["miyuki_graceful"]
        self.calls = 0

    def synthesize_wav(self, text: str, voice="miyuki_graceful", speed=1.0, emotion="neutral", apply_emotion_prosody=True) -> bytes:
        self.calls += 1
        if self.delay_sec > 0:
            time.sleep(self.delay_sec)
        return b"RIFF$\x00\x00\x00WAVEfmt \x10\x00\x00\x00\x01\x00\x01\x00\xc0]\x00\x00\x80\xbb\x00\x00\x02\x00\x10\x00data\x00\x00\x00\x00"


def _send_raw_http(port: int, payload: bytes, timeout: float = 3.0) -> bytes:
    with socket.create_connection(("127.0.0.1", port), timeout=timeout) as sock:
        sock.settimeout(timeout)
        sock.sendall(payload)
        chunks = []
        while True:
            try:
                data = sock.recv(4096)
                if not data:
                    break
                chunks.append(data)
            except socket.timeout:
                break
        return b"".join(chunks)


def test_sec03_and_bp20_kokoro_server_security_headers_auth_keepalive_cap_and_shutdown():
    kokoro_mod = _load_kokoro_module()
    synth = _FakeKokoroSynthesizer()
    token = "0123456789abcdef0123456789abcdef"

    server = kokoro_mod.LoopbackKokoroHttpServer(
        ("127.0.0.1", 0),
        kokoro_mod.KokoroRequestHandler,
        synth,
        auth_token=token,
        max_concurrent_connections=2,
        client_timeout_sec=2.0,
    )
    port = server.server_port
    stop_flag = [False]
    t = threading.Thread(
        target=kokoro_mod.serve_until_stopped,
        args=(server, stop_flag, 0.05),
        daemon=True,
    )
    t.start()

    try:
        # 1. Disallowed Host header (DNS rebinding) -> 403 + Connection: close
        resp = _send_raw_http(
            port,
            b"GET /health HTTP/1.1\r\nHost: attacker.evil:5002\r\nAuthorization: Bearer "
            + token.encode("ascii")
            + b"\r\n\r\n",
        )
        assert resp.startswith(b"HTTP/1.1 403 ")
        assert b"Connection: close" in resp

        # 2. Cross-origin Origin header (including smuggled duplicate Origin) -> 403 + Connection: close
        resp = _send_raw_http(
            port,
            f"GET /health HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nOrigin: https://evil.example\r\nAuthorization: Bearer {token}\r\n\r\n".encode("ascii"),
        )
        assert resp.startswith(b"HTTP/1.1 403 ")
        assert b"Connection: close" in resp

        resp_dup_origin = _send_raw_http(
            port,
            f"GET /health HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nOrigin: \r\nOrigin: https://evil.example\r\nAuthorization: Bearer {token}\r\n\r\n".encode("ascii"),
        )
        assert resp_dup_origin.startswith(b"HTTP/1.1 403 ")
        assert b"Connection: close" in resp_dup_origin

        # 3. Cross-site Sec-Fetch-Site header (including smuggled duplicate Sec-Fetch-Site) -> 403 + Connection: close
        resp = _send_raw_http(
            port,
            f"GET /health HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nSec-Fetch-Site: cross-site\r\nAuthorization: Bearer {token}\r\n\r\n".encode("ascii"),
        )
        assert resp.startswith(b"HTTP/1.1 403 ")
        assert b"Connection: close" in resp

        resp_dup_sfs = _send_raw_http(
            port,
            f"GET /health HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nSec-Fetch-Site: none\r\nSec-Fetch-Site: cross-site\r\nAuthorization: Bearer {token}\r\n\r\n".encode("ascii"),
        )
        assert resp_dup_sfs.startswith(b"HTTP/1.1 403 ")
        assert b"Connection: close" in resp_dup_sfs

        # 3b. Request smuggling hardening: duplicate/signed/negative/missing Content-Length, Transfer-Encoding, and PUT keep-alive desync
        body = json.dumps({"input": "Hello"}).encode("utf-8")
        for bad_cl_headers in (
            f"Content-Length: {len(body)}\r\nContent-Length: {len(body)}\r\n",
            f"Content-Length: +{len(body)}\r\n",
            "Content-Length: -5\r\n",
            "",
            f"Transfer-Encoding: chunked\r\nContent-Length: {len(body)}\r\n",
        ):
            resp_bad_cl = _send_raw_http(
                port,
                (
                    f"POST /v1/audio/speech HTTP/1.1\r\n"
                    f"Host: 127.0.0.1:{port}\r\n"
                    f"Authorization: Bearer {token}\r\n"
                    f"Content-Type: application/json\r\n"
                    f"{bad_cl_headers}\r\n"
                ).encode("ascii")
                + body,
            )
            assert resp_bad_cl.startswith(b"HTTP/1.1 400 "), f"Expected 400 for {bad_cl_headers!r}, got {resp_bad_cl[:80]!r}"
            assert b"Connection: close" in resp_bad_cl

        # Unsupported PUT with body + pipelined GET on keep-alive MUST return 501 + Connection: close and NOT process the second request
        with socket.create_connection(("127.0.0.1", port), timeout=3.0) as s:
            s.settimeout(2.0)
            s.sendall(
                (
                    f"PUT /v1/audio/speech HTTP/1.1\r\n"
                    f"Host: 127.0.0.1:{port}\r\n"
                    f"Authorization: Bearer {token}\r\n"
                    f"Content-Length: 4\r\n"
                    f"Connection: keep-alive\r\n\r\n"
                    f"junk"
                    f"GET /health HTTP/1.1\r\n"
                    f"Host: 127.0.0.1:{port}\r\n"
                    f"Authorization: Bearer {token}\r\n\r\n"
                ).encode("ascii")
            )
            put_resp = b""
            while True:
                chunk = s.recv(4096)
                if not chunk:
                    break
                put_resp += chunk
        assert put_resp.startswith(b"HTTP/1.1 501 ")
        assert b"Connection: close" in put_resp
        assert put_resp.count(b"HTTP/1.1 ") == 1, "Connection must close after 501 so pipelined follow-up is never parsed."

        # 4. Missing / wrong Bearer token -> 401 + WWW-Authenticate + Connection: close
        resp_missing = _send_raw_http(
            port,
            f"GET /health HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\n\r\n".encode("ascii"),
        )
        assert resp_missing.startswith(b"HTTP/1.1 401 ")
        assert b"WWW-Authenticate: Bearer" in resp_missing
        assert b"Connection: close" in resp_missing

        resp_wrong = _send_raw_http(
            port,
            f"GET /health HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nAuthorization: Bearer wrongtoken\r\n\r\n".encode("ascii"),
        )
        assert resp_wrong.startswith(b"HTTP/1.1 401 ")

        # 5. Non-JSON Content-Type (simple no-cors text/plain CSRF) -> 415 + Connection: close
        body = json.dumps({"input": "Hello"}).encode("utf-8")
        resp_ct = _send_raw_http(
            port,
            (
                f"POST /v1/audio/speech HTTP/1.1\r\n"
                f"Host: 127.0.0.1:{port}\r\n"
                f"Authorization: Bearer {token}\r\n"
                f"Content-Type: text/plain\r\n"
                f"Content-Length: {len(body)}\r\n\r\n"
            ).encode("ascii")
            + body,
        )
        assert resp_ct.startswith(b"HTTP/1.1 415 ")
        assert b"Connection: close" in resp_ct
        assert synth.calls == 0

        # 6. BP-20: Oversized body returns 413 + Connection: close and closes stream (no keep-alive desync!)
        huge_len = kokoro_mod.MAX_REQUEST_BODY_BYTES + 4096
        with socket.create_connection(("127.0.0.1", port), timeout=3.0) as s:
            s.settimeout(2.0)
            s.sendall(
                (
                    f"POST /v1/audio/speech HTTP/1.1\r\n"
                    f"Host: 127.0.0.1:{port}\r\n"
                    f"Authorization: Bearer {token}\r\n"
                    f"Content-Type: application/json\r\n"
                    f"Content-Length: {huge_len}\r\n"
                    f"Connection: keep-alive\r\n\r\n"
                    f"unread_junk_bytes"
                ).encode("ascii")
            )
            err_resp = b""
            while True:
                chunk = s.recv(4096)
                if not chunk:
                    break
                err_resp += chunk
        assert err_resp.startswith(b"HTTP/1.1 413 ")
        assert b"Connection: close" in err_resp

        # 7. Valid authenticated GET /health and POST /v1/audio/speech succeed
        resp_ok = _send_raw_http(
            port,
            f"GET /health HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nAuthorization: Bearer {token}\r\nConnection: close\r\n\r\n".encode("ascii"),
        )
        assert resp_ok.startswith(b"HTTP/1.1 200 ")
        assert b"X-Content-Type-Options: nosniff" in resp_ok

        resp_wav = _send_raw_http(
            port,
            (
                f"POST /v1/audio/speech HTTP/1.1\r\n"
                f"Host: localhost:{port}\r\n"
                f"Authorization: Bearer {token}\r\n"
                f"Content-Type: application/json; charset=utf-8\r\n"
                f"Content-Length: {len(body)}\r\n"
                f"Connection: close\r\n\r\n"
            ).encode("ascii")
            + body,
        )
        assert resp_wav.startswith(b"HTTP/1.1 200 ")
        assert b"Content-Type: audio/wav" in resp_wav
        assert b"RIFF" in resp_wav
        assert synth.calls == 1

        # 8. Concurrency cap returns 503 when max_concurrent_connections (2) slots are occupied
        held_sockets = [
            socket.create_connection(("127.0.0.1", port), timeout=2.0),
            socket.create_connection(("127.0.0.1", port), timeout=2.0),
        ]
        try:
            time.sleep(0.12)
            resp_busy = _send_raw_http(
                port,
                f"GET /health HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nAuthorization: Bearer {token}\r\n\r\n".encode("ascii"),
            )
            assert resp_busy.startswith(b"HTTP/1.1 503 ")
            assert b"Connection: close" in resp_busy
        finally:
            for hs in held_sockets:
                hs.close()
    finally:
        # BP-20: Lock-free stop flag shuts server down cleanly without spawning signal-handler threads
        stop_flag[0] = True
        t.join(timeout=3.0)
        server.server_close()
        assert not t.is_alive(), "Kokoro server poll loop must exit promptly when stop_flag is flipped."

    # Verify source does NOT spawn threading.Thread inside signal handler
    src = KOKORO_SCRIPT.read_text(encoding="utf-8")
    assert "threading.Thread(target=server.shutdown" not in src


def test_sec12_setup_mocap_env_pins_all_packages():
    assert len(setup_mocap_env.REQUIRED_PACKAGES) >= 7
    for import_name, pip_spec, _no_deps in setup_mocap_env.REQUIRED_PACKAGES:
        assert "==" in pip_spec, f"Unpinned package in setup_mocap_env.REQUIRED_PACKAGES: {import_name} -> {pip_spec}"


def test_sec12_comfy_api_loopback_and_output_containment(tmp_path: Path):
    with pytest.raises(ValueError, match="non-loopback"):
        comfy_api.Comfy3DClient(host="192.168.1.99", base_dir=str(tmp_path))

    opt_in = comfy_api.Comfy3DClient(host="192.168.1.99", base_dir=str(tmp_path), allow_non_loopback=True)
    assert opt_in.host == "192.168.1.99"

    client = comfy_api.Comfy3DClient(host="127.0.0.1", base_dir=str(tmp_path))
    out_dir = tmp_path / "output"
    out_dir.mkdir(parents=True, exist_ok=True)
    ok_path = Path(client.resolve_output_file("render.png", "sub"))
    assert ok_path.is_relative_to(out_dir.resolve())

    for bad_name, bad_sub in (
        ("../escape.png", ""),
        ("render.png", "../../outside"),
        ("sub/nested.png", ""),
        (str(tmp_path / "abs.png"), ""),
        ("", ""),
    ):
        with pytest.raises(ValueError):
            client.resolve_output_file(bad_name, bad_sub)


def test_sec12_webcam_pose_streamer_rejects_non_loopback_udp_by_default():
    with pytest.raises(ValueError, match="non-loopback"):
        webcam_pose_streamer.run_streamer(source="synthetic", udp_host="8.8.8.8", max_frames=1)

    assert webcam_pose_streamer._validate_udp_host("127.0.0.1") == "127.0.0.1"
    assert webcam_pose_streamer._validate_udp_host("::1") == "::1"
    assert webcam_pose_streamer._validate_udp_host("192.168.1.25", allow_non_loopback=True) == "192.168.1.25"


def test_bp25_encode_mv_mp4_uses_pid_uuid_scoped_temp_filename(tmp_path: Path):
    src = (MOCAP_DIR / "encode_mv_mp4.py").read_text(encoding="utf-8")
    assert "os.getpid()" in src and "uuid.uuid4()" in src
    assert 'output_path.with_suffix(".tmp.mp4")' not in src

    out_mp4 = tmp_path / "bp25_scoped.mp4"
    frames = [np.full((64, 64, 3), 100 + i * 20, dtype=np.uint8) for i in range(4)]
    summary = encode_mv_mp4.encode_mp4(
        output_path=out_mp4,
        width=64,
        height=64,
        fps=24.0,
        frames=iter(frames),
        codec="libx264",
    )
    assert out_mp4.exists() and summary["video_frames"] == 4
    assert list(tmp_path.glob("*.tmp.mp4")) == []

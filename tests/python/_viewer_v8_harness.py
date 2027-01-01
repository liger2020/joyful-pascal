"""Shared headless Chrome/Edge V8 runner, ephemeral HTTP server, and minimal GLB/splat fixture builders
for Android 3D WebView viewer pytest suites (underscore-prefixed so pytest does not collect it)."""

from __future__ import annotations

import functools
import html as html_lib
import http.server
import json
import re
import shutil
import struct
import subprocess
import tempfile
import threading
import time
from pathlib import Path

import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
VIEWER_DIR = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "assets" / "viewer"
SRC_DIR = VIEWER_DIR / "src"
LIB_DIR = VIEWER_DIR / "lib"

CHROME_CANDIDATES = [
    Path(r"C:\Program Files\Google\Chrome\Application\chrome.exe"),
    Path(r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"),
]

EXPECTED_BRIDGE_METHODS = [
    "setExpression",
    "setGesture",
    "setViseme",
    "setSpeaking",
    "setBodyMorph",
    "setBodyProportions",
    "resetBodyMorphs",
    "setCameraPreset",
    "setEnvironmentPreset",
    "setLookAtTarget",
    "setArPassthrough",
    "setOutline",
    "setTheme",
    "loadModelUrl",
    "setLiveliness",
    "setListening",
    "setThinking",
    "setWorkPeriod",
    "setWeatherPreset",
    "setActivity",
    "setMicroExpression",
    "loadVrmaDance",
    "stopVrmaDance",
    "setVrmaDanceSpeed",
    "setRenderStyle",
    "setRoomStage",
    "setRoomRealismBlend",
    "setGroupDanceSquad",
    "setGroupFormation",
    "setGroupSyncPattern",
    "stopGroupDance",
    "setDanceMirror",
    "setSoloPracticeDance",
    "setPoseFrozen",
    "captureSnapshot",
    "setArLightEstimate",
    "loadGaussianSplat",
    "clearGaussianSplat",
    "setPerformanceTier",
    "triggerTouchZone",
    "setActiveToy",
    "updateToyPointer",
    "handProp",
    "walkToArPoint",
    "cancelArWalk",
    "setDeviceTilt",
    "triggerPhoneShake",
    "setDeskWallArtDataUrl",
    "setDeskKeepsakeVisual",
    "setDeskTeacupStyle",
    "setSpeechArticulationFrame",
    "setFabricStudioProfile",
    "setModularAccessory",
    "clearModularAccessory",
    "setDeskChairCollidersEnabled",
    "setHoloChalkBoard",
    "clearHoloChalkBoard",
    "pointAtHoloChalk",
    "setLivePoseFrame",
    "clearLivePose",
]

IMPORT_RE = re.compile(
    r"""(?:import\s+(?:[^'"]+?\s+from\s+)?|import\s*\(\s*)['"]([^'"]+)['"]""",
    re.MULTILINE,
)
URL_RE = re.compile(r"""https?://[^\s'"`<>)]+""", re.IGNORECASE)


def _find_browser() -> Path | None:
    for candidate in CHROME_CANDIDATES:
        if candidate.is_file():
            return candidate
    return None


class _QuietViewerHandler(http.server.SimpleHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    extensions_map = {
        **http.server.SimpleHTTPRequestHandler.extensions_map,
        ".js": "application/javascript; charset=utf-8",
        ".mjs": "application/javascript; charset=utf-8",
        ".css": "text/css; charset=utf-8",
        ".html": "text/html; charset=utf-8",
        ".vrm": "application/octet-stream",
        ".glb": "model/gltf-binary",
        ".splat": "application/octet-stream",
        ".ply": "application/octet-stream",
        ".hdr": "application/octet-stream",
        ".ktx2": "image/ktx2",
        ".wasm": "application/wasm",
        ".webp": "image/webp",
    }

    def __init__(self, *args, directory: str, virtual_routes: dict[str, bytes], **kwargs):
        self.virtual_routes = virtual_routes
        super().__init__(*args, directory=directory, **kwargs)

    def translate_path(self, path: str) -> str:
        clean = path.split("?", 1)[0].split("#", 1)[0]
        for prefix in ("/env/", "/stages/", "/models/"):
            if clean.startswith(prefix):
                rel = clean.lstrip("/")
                return str(VIEWER_DIR.parent / rel)
        return super().translate_path(path)

    def end_headers(self) -> None:
        self.send_header("Cache-Control", "no-store")
        super().end_headers()

    def do_GET(self) -> None:
        route_path = self.path.split("?", 1)[0]
        if route_path == "/__wall_sleep":
            time.sleep(0.06)
            self.send_response(200)
            self.send_header("Content-Type", "text/plain")
            self.send_header("Content-Length", "2")
            self.end_headers()
            self.wfile.write(b"ok")
            return
        if route_path == "/favicon.ico" and route_path not in self.virtual_routes:
            self.send_response(204)
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        if route_path in self.virtual_routes:
            payload = self.virtual_routes[route_path]
            if route_path.endswith((".vrma", ".splat", ".ply")):
                content_type = "application/octet-stream"
            elif route_path.endswith(".glb"):
                content_type = "model/gltf-binary"
            elif route_path.endswith(".js"):
                content_type = "application/javascript; charset=utf-8"
            else:
                content_type = "text/html; charset=utf-8"
            self.send_response(200)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(payload)))
            self.end_headers()
            self.wfile.write(payload)
            return
        super().do_GET()

    def log_message(self, format: str, *args) -> None:  # noqa: A002
        return


class _ThreadingServer(http.server.ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = True
    request_queue_size = 64


def _run_headless_dom(url_path: str, virtual_routes: dict[str, bytes], virtual_time_budget_ms: int = 4000) -> str:
    browser = _find_browser()
    if browser is None:
        pytest.skip("Neither Chrome nor Edge is installed for headless V8 tests.")

    handler = functools.partial(
        _QuietViewerHandler,
        directory=str(VIEWER_DIR),
        virtual_routes=virtual_routes,
    )
    server = _ThreadingServer(("127.0.0.1", 0), handler)
    port = server.server_address[1]
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()

    user_data_dir = tempfile.mkdtemp(prefix="miyuki_chrome_v8_")
    out_path = Path(user_data_dir) / "chrome_stdout.html"
    err_path = Path(user_data_dir) / "chrome_stderr.txt"
    proc: subprocess.Popen[bytes] | None = None
    try:
        cmd = [
            str(browser),
            "--headless=new",
            f"--user-data-dir={user_data_dir}",
            "--no-first-run",
            "--no-default-browser-check",
            "--disable-background-networking",
            "--disable-crash-reporter",
            "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
            "--use-gl=angle",
            "--use-angle=swiftshader",
            "--enable-webgl",
            "--enable-unsafe-swiftshader",
            f"--virtual-time-budget={virtual_time_budget_ms}",
            "--dump-dom",
            f"http://127.0.0.1:{port}{url_path}",
        ]
        # Redirect to temp files instead of pipes so Windows Chrome helper processes
        # inheriting pipe handles cannot deadlock communicate() after main exit.
        with out_path.open("wb") as out_f, err_path.open("wb") as err_f:
            proc = subprocess.Popen(cmd, stdout=out_f, stderr=err_f)
            rc = proc.wait(timeout=30)
        stdout = out_path.read_text(encoding="utf-8", errors="replace") if out_path.exists() else ""
        stderr = err_path.read_text(encoding="utf-8", errors="replace") if err_path.exists() else ""
        if rc != 0:
            raise AssertionError(f"Headless browser exited {rc}: {stderr[:1000]}")
        return stdout
    finally:
        if proc is not None and proc.poll() is None:
            proc.kill()
            proc.wait(timeout=5)
        server.shutdown()
        server.server_close()
        thread.join(timeout=5)
        shutil.rmtree(user_data_dir, ignore_errors=True)


def _extract_pre_json(dom_html: str, element_id: str) -> dict:
    match = re.search(
        rf'<pre[^>]*id=["\']{re.escape(element_id)}["\'][^>]*>(.*?)</pre>',
        dom_html,
        re.DOTALL | re.IGNORECASE,
    )
    assert match is not None, f"Missing <pre id='{element_id}'> in dumped DOM:\n{dom_html[:2000]}"
    raw = html_lib.unescape(match.group(1)).strip()
    assert raw, f"Empty <pre id='{element_id}'> payload in DOM:\n{dom_html[:2000]}"
    return json.loads(raw)


def _build_minimal_test_vrma_glb() -> bytes:
    gltf_json = json.dumps(
        {
            "asset": {"version": "2.0"},
            "extensionsUsed": ["VRMC_vrm_animation"],
            "extensions": {
                "VRMC_vrm_animation": {
                    "specVersion": "1.0",
                    "humanoid": {"humanBones": {"hips": {"node": 0}}},
                }
            },
            "scene": 0,
            "scenes": [{"nodes": [0]}],
            "nodes": [{"name": "hips", "translation": [0.0, 0.9, 0.0], "rotation": [0.0, 0.0, 0.0, 1.0]}],
            "buffers": [{"byteLength": 40}],
            "bufferViews": [
                {"buffer": 0, "byteOffset": 0, "byteLength": 8},
                {"buffer": 0, "byteOffset": 8, "byteLength": 32},
            ],
            "accessors": [
                {"bufferView": 0, "componentType": 5126, "count": 2, "type": "SCALAR", "min": [0.0], "max": [0.1]},
                {"bufferView": 1, "componentType": 5126, "count": 2, "type": "VEC4"},
            ],
            "animations": [
                {
                    "name": "TestDance",
                    "samplers": [{"input": 0, "output": 1, "interpolation": "LINEAR"}],
                    "channels": [{"sampler": 0, "target": {"node": 0, "path": "rotation"}}],
                }
            ],
        },
        separators=(",", ":"),
    ).encode("utf-8")
    pad = (4 - (len(gltf_json) % 4)) % 4
    json_chunk = gltf_json + (b" " * pad)
    bin_chunk = struct.pack("<2f8f", 0.0, 0.1, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0)
    total_len = 12 + 8 + len(json_chunk) + 8 + len(bin_chunk)
    return (
        struct.pack("<3I", 0x46546C67, 2, total_len)
        + struct.pack("<2I", len(json_chunk), 0x4E4F534A)
        + json_chunk
        + struct.pack("<2I", len(bin_chunk), 0x004E4942)
        + bin_chunk
    )


def _build_minimal_test_splat(count: int = 16) -> bytes:
    records = bytearray()
    for i in range(count):
        px = -1.5 + (i % 4) * 1.0
        py = 0.2 + (i // 4) * 0.45
        pz = -2.0 - (i % 3) * 0.5
        sx, sy, sz = 0.12, 0.10, 0.12
        r, g, b, a = 240, 145, 72, 230
        rw, rx, ry, rz = 255, 128, 128, 128
        records.extend(struct.pack("<6f8B", px, py, pz, sx, sy, sz, r, g, b, a, rw, rx, ry, rz))
    return bytes(records)


def _build_minimal_test_accessory_glb() -> bytes:
    # Valid single-triangle GLB v2 accessory with a named PBR material
    positions = struct.pack("<9f", -0.05, 0.0, 0.0, 0.05, 0.0, 0.0, 0.0, 0.08, 0.0)
    gltf_json = json.dumps(
        {
            "asset": {"version": "2.0"},
            "scene": 0,
            "scenes": [{"nodes": [0]}],
            "nodes": [{"name": "TestAccessoryMesh", "mesh": 0}],
            "meshes": [{"primitives": [{"attributes": {"POSITION": 0}, "material": 0}]}],
            "materials": [
                {
                    "name": "HatCloth",
                    "pbrMetallicRoughness": {"baseColorFactor": [1.0, 1.0, 1.0, 1.0], "roughnessFactor": 0.7},
                }
            ],
            "buffers": [{"byteLength": len(positions)}],
            "bufferViews": [{"buffer": 0, "byteOffset": 0, "byteLength": len(positions), "target": 34962}],
            "accessors": [
                {
                    "bufferView": 0,
                    "componentType": 5126,
                    "count": 3,
                    "type": "VEC3",
                    "min": [-0.05, 0.0, 0.0],
                    "max": [0.05, 0.08, 0.0],
                }
            ],
        },
        separators=(",", ":"),
    ).encode("utf-8")
    pad = (4 - (len(gltf_json) % 4)) % 4
    json_chunk = gltf_json + (b" " * pad)
    bin_pad = (4 - (len(positions) % 4)) % 4
    bin_chunk = positions + (b"\x00" * bin_pad)
    total_len = 12 + 8 + len(json_chunk) + 8 + len(bin_chunk)
    return (
        struct.pack("<3I", 0x46546C67, 2, total_len)
        + struct.pack("<2I", len(json_chunk), 0x4E4F534A)
        + json_chunk
        + struct.pack("<2I", len(bin_chunk), 0x004E4942)
        + bin_chunk
    )

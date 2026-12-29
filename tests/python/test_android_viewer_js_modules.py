"""Real headless Chrome V8 & static ES import-graph verification for Android 3D WebView viewer."""

from __future__ import annotations

import functools
import html as html_lib
import http.server
import json
import os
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
    "setCameraView",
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


def test_static_es_import_graph_and_offline_hygiene() -> None:
    index_path = VIEWER_DIR / "index.html"
    styles_path = VIEWER_DIR / "styles.css"
    assert index_path.is_file()
    assert styles_path.is_file()
    assert SRC_DIR.is_dir()

    index_text = index_path.read_text(encoding="utf-8")
    index_lines = index_text.splitlines()
    assert len(index_lines) < 120, f"index.html must be < 120 lines, got {len(index_lines)}"
    assert "./styles.css" in index_text
    assert "./src/main.js" in index_text

    # Verify importmap points strictly to existing ./lib/*.js files
    im_match = re.search(
        r'<script\s+type="importmap">\s*(\{.*?\})\s*</script>',
        index_text,
        re.DOTALL,
    )
    assert im_match is not None, "index.html must contain <script type='importmap'>"
    import_map = json.loads(im_match.group(1))["imports"]
    for spec, rel_target in import_map.items():
        assert rel_target.startswith("./lib/"), f"Importmap target for {spec} must stay under ./lib/: {rel_target}"
        resolved = (VIEWER_DIR / rel_target).resolve()
        assert resolved.is_file(), f"Importmap target missing on disk: {resolved}"

    # Verify zero external http(s):// URLs (only Android WebViewAssetLoader local origin allowed)
    allowed_origin = "https://appassets.androidplatform.net/"
    files_to_scan = [index_path, styles_path, *sorted(SRC_DIR.glob("*.js"))]
    for fpath in files_to_scan:
        content = fpath.read_text(encoding="utf-8")
        for url in URL_RE.findall(content):
            assert url.startswith(allowed_origin), f"External HTTP(S) URL forbidden in {fpath.name}: {url}"

    # Verify every relative import resolves on disk and graph is strictly acyclic (DAG)
    adjacency: dict[str, list[str]] = {}
    for js_file in sorted(SRC_DIR.glob("*.js")):
        content = js_file.read_text(encoding="utf-8")
        deps: list[str] = []
        for spec in IMPORT_RE.findall(content):
            if spec in import_map:
                continue
            assert spec.startswith("./") or spec.startswith("../"), (
                f"Bare non-importmap specifier {spec!r} in {js_file.name}"
            )
            target = (js_file.parent / spec).resolve()
            assert target.is_file(), f"Broken import {spec!r} in {js_file.name} -> {target}"
            if target.parent == SRC_DIR.resolve():
                deps.append(target.name)
        adjacency[js_file.name] = deps

    # DFS cycle detection
    state: dict[str, int] = {}  # 0=unvisited, 1=visiting, 2=done

    def dfs(node: str, stack: list[str]) -> None:
        state[node] = 1
        for dep in adjacency.get(node, []):
            st = state.get(dep, 0)
            assert st != 1, f"Circular ES module import detected: {' -> '.join([*stack, dep])}"
            if st == 0:
                dfs(dep, [*stack, dep])
        state[node] = 2

    for mod in adjacency:
        if state.get(mod, 0) == 0:
            dfs(mod, [mod])

    # Verify headpat drag (>= 1.38) and tap (>= 1.50) thresholds are preserved in vrmaPlayer.js
    vrma_src = (SRC_DIR / "vrmaPlayer.js").read_text(encoding="utf-8")
    assert "hit.point.y >= 1.38" in vrma_src, "Missing headpat drag threshold hit.point.y >= 1.38"
    assert "hitY >= 1.50" in vrma_src, "Missing headpat tap threshold hitY >= 1.50"

    # Verify main.js fires onBridgeReady BEFORE animate(), loadStudioRoom(), and loadFromURL(...)
    main_src = (SRC_DIR / "main.js").read_text(encoding="utf-8")
    ready_idx = main_src.find("notifyAndroid('onBridgeReady'")
    assert ready_idx != -1, "main.js must invoke notifyAndroid('onBridgeReady', '')"
    for call in ("animate()", "loadStudioRoom()", "loadFromURL("):
        call_idx = main_src.find(call)
        assert call_idx != -1 and ready_idx < call_idx, f"onBridgeReady must precede {call} in main.js"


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


def test_v8_es_module_unit_contracts() -> None:
    runner_html = """<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <script type="importmap">
    {
      "imports": {
        "three": "./lib/three.module.js",
        "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
        "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
        "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
      }
    }
  </script>
</head>
<body>
  <pre id="test-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import { viewerState, morphTargetsGoal, morphTargetsCurrent, skinnedMeshes } from './src/state.js';
    import { sceneContext } from './src/scene.js';
    import { classifyPbrSurface, createPhysicalMaterialFromSource, detectRenderProfile, normalizeRenderStyleMode } from './src/pbrStyle.js';
    import { applyAnimePolishToRoot, applyWorkPeriodAnimeShadeTint } from './src/animePolish.js';
    import {
      ARKIT52_CANONICAL_NAMES,
      ARKIT52_TOKEN_TO_CANONICAL,
      normalizeArkitShapeToken,
      detectArkit52FallbackAvailability,
      applyArkit52FallbackWeights,
    } from './src/expressions.js';
    import {
      VALID_ACTIVITIES,
      VALID_WEATHER_PRESETS,
      normalizeRoomStage,
      matchBridgeEnum,
    } from './src/rooms.js';
    import { MELLOW_REPEAT_CLIPS, MELLOW_ALL_CLIPS, setVrmaDanceSpeed, loadVrmaDance, stopVrmaDance } from './src/vrmaPlayer.js';
    import {
      GROUP_FORMATIONS,
      GROUP_SYNC_PATTERNS,
      HUMANOID_MIRROR_MAP,
      normalizeGroupFormation,
      normalizeGroupSyncPattern,
      computeGroupFormationOffsets,
      computeDancerPhaseDelaySec,
      applyGroupMirrorToQuat,
      stopGroupDance,
    } from './src/groupDance.js';
    import { createCompanionBridge } from './src/bridge.js';
    import { updateProceduralAnimation, shouldRenderFrameForBudget } from './src/animationLoop.js';
    import { updateGaussianSplatSort, parsePlyBuffer, parseSplatBuffer, MAX_MOBILE_SPLATS } from './src/gaussianSplat.js';

    const results = { passed: 0, total: 0, failures: [] };
    function check(name, cond, detail = '') {
      results.total++;
      if (cond) {
        results.passed++;
      } else {
        results.failures.push(`${name}${detail ? ': ' + detail : ''}`);
      }
    }

    try {

      // 1. pbrStyle.js
      check('pbr_skin', classifyPbrSurface('Face_skin', 'Face') === 'skin');
      check('pbr_eye', classifyPbrSurface('Face_eye', 'Face') === 'eye');
      check('pbr_hair', classifyPbrSurface('Hair_front', 'Hair') === 'hair');
      check('pbr_lash', classifyPbrSurface('Eyelash_mat', 'Face') === 'lash');
      check('pbr_outline', classifyPbrSurface('Body_outline', 'Outline') === 'outline');
      check('pbr_clothing', classifyPbrSurface('Uniform_top', 'Uniform') === 'clothing');
      check('profile_auto_vrm', detectRenderProfile(null, { meta: {} }, 'Auto') === 'AnimeToon');
      check('profile_explicit_pbr', detectRenderProfile(null, null, 'Semi-Realistic PBR') === 'SemiRealisticPBR');
      check('normalize_style_alias', normalizeRenderStyleMode('anime cel') === 'AnimeToon');

      // 2. expressions.js (ARKit-52)
      check('arkit52_count', ARKIT52_CANONICAL_NAMES.length === 52, String(ARKIT52_CANONICAL_NAMES.length));
      check('arkit_norm_prefix', normalizeArkitShapeToken('ARKit.eyeBlinkLeft') === 'eyeblinkleft');
      check('arkit_norm_sep', normalizeArkitShapeToken('blendShape1.cheek_puff') === 'cheekpuff');
      check(
        'arkit_alias_blink',
        ARKIT52_TOKEN_TO_CANONICAL[normalizeArkitShapeToken('Face.eyeBlinkLeft')] === 'eyeBlinkLeft'
      );
      check(
        'arkit_alias_cheek',
        ARKIT52_TOKEN_TO_CANONICAL[normalizeArkitShapeToken('bs.cheek_puff')] === 'cheekPuff'
      );

      // 3. rooms.js
      check('stage_loft', normalizeRoomStage('modern-loft') === 'Modern Loft');
      check('stage_cafe', normalizeRoomStage('cafe_window') === 'Cafe Window');
      check('stage_balcony', normalizeRoomStage('night-balcony') === 'Night Balcony');
      check('stage_xss_fallback', normalizeRoomStage('\\x3cscript>alert(1)\\x3c/script>') === 'Cozy Study Desk');
      check('enum_weather', matchBridgeEnum('light_rain', VALID_WEATHER_PRESETS, 'Clear') === 'LightRain');
      check('enum_activity_invalid', matchBridgeEnum('bad_input', VALID_ACTIVITIES, 'SeatedIdle') === 'SeatedIdle');

      // 4. vrmaPlayer.js
      check('mellow_repeat', MELLOW_REPEAT_CLIPS.has('Seated_Idle_Breathe'));
      check('mellow_count', MELLOW_ALL_CLIPS.size === 7, String(MELLOW_ALL_CLIPS.size));
      setVrmaDanceSpeed(10.0);
      check('vrma_speed_max', viewerState.vrmaDanceSpeed === 2.0, String(viewerState.vrmaDanceSpeed));
      setVrmaDanceSpeed(0.01);
      check('vrma_speed_min', viewerState.vrmaDanceSpeed === 0.25, String(viewerState.vrmaDanceSpeed));
      setVrmaDanceSpeed(Number.NaN);
      check('vrma_speed_nan', viewerState.vrmaDanceSpeed === 1.0, String(viewerState.vrmaDanceSpeed));

      // 5. bridge.js (61 methods: 59 prior + U5 Live Pose Mirror setLivePoseFrame/clearLivePose + sanitization/clamping)
      const bridge = createCompanionBridge();
      const expectedMethods = __EXPECTED_METHODS__;
      check('bridge_method_count', expectedMethods.length === 61, String(expectedMethods.length));
      for (const m of expectedMethods) {
        check(`bridge_fn_${m}`, typeof bridge[m] === 'function');
      }

      bridge.setExpression('"; alert(1); //');
      check('bridge_expr_sanitize', viewerState.activeEmotion === 'neutral');
      bridge.setExpression('HAPPY');
      check('bridge_expr_happy', viewerState.activeEmotion === 'happy' && morphTargetsGoal.happy === 1.0);

      bridge.setGesture('<img src=x>', 999);
      check('bridge_gesture_sanitize', viewerState.activeGesture === 'Idle' && viewerState.gestureAutoResetTimer === 60);

      bridge.setViseme('aa', 5.0);
      check('bridge_viseme_clamp', morphTargetsGoal.aa === 1.0);
      bridge.setViseme('<svg>', 0.5);
      check('bridge_viseme_invalid', morphTargetsGoal.aa === 0.0);

      bridge.setBodyProportions(99.0, -5.0, Number.NaN, 1.25);
      check(
        'bridge_body_clamp',
        morphTargetsGoal.Body_Bust_Size === 1.5 &&
          morphTargetsGoal.Body_Waist_Slim === 0.0 &&
          morphTargetsGoal.Body_Hip_Width === 0.0 &&
          morphTargetsGoal.Body_Thigh_Full === 1.25
      );

      bridge.setLookAtTarget(5.0, -9.0, true);
      check('bridge_lookat_clamp', viewerState.lookAtTarget.x === 1.0 && viewerState.lookAtTarget.y === -1.0);

      bridge.setTheme('javascript:alert(1)');
      check('bridge_theme_sanitize', document.body.className === 'theme-magic-academy');

      bridge.setLiveliness('EXPRESSIVE');
      check('bridge_liveliness', viewerState.livelinessPreset === 'expressive');
      bridge.setLiveliness('bogus');
      check('bridge_liveliness_fallback', viewerState.livelinessPreset === 'natural');

      bridge.setListening(true, 99);
      check('bridge_listening_clamp', viewerState.listeningIntensity === 1.0);
      bridge.setWorkPeriod('sunset');
      check('bridge_work_period', viewerState.currentWorkPeriod === 'Sunset');
      bridge.setWeatherPreset('cherry_blossoms');
      check('bridge_weather', viewerState.currentWeatherPreset === 'CherryBlossoms');
      bridge.setActivity('asmr-head-rest');
      check('bridge_activity', viewerState.currentActivity === 'AsmrHeadRest');
      bridge.setRoomStage('modern_loft');
      check('bridge_room_stage', viewerState.currentRoomStage === 'Modern Loft');
      bridge.setRoomRealismBlend(2.5);
      check('bridge_realism_clamp', viewerState.roomRealismBlend === 1.0);
      bridge.setRoomRealismBlend(Number.NaN);
      check('bridge_realism_nan', viewerState.roomRealismBlend === 0.0);

      // 6. ARKit-52 fallback weight synthesis
      skinnedMeshes.length = 0;
      const mockArkitMesh = {
        userData: {},
        morphTargetDictionary: {
          'ARKit.eyeBlinkLeft': 0,
          'Face.mouthSmileLeft': 1,
          'bs.jaw_open': 2,
        },
        morphTargetInfluences: [0, 0, 0],
      };
      skinnedMeshes.push(mockArkitMesh);
      detectArkit52FallbackAvailability();
      check('arkit52_fallback_enabled', viewerState.hasArkit52Fallback === true);
      morphTargetsCurrent['blink'] = 0.8;
      morphTargetsCurrent['happy'] = 1.0;
      morphTargetsCurrent['aa'] = 0.5;
      applyArkit52FallbackWeights();
      check(
        'arkit52_weights_applied',
        Math.abs(mockArkitMesh.morphTargetInfluences[0] - 0.8) < 1e-4 &&
          Math.abs(mockArkitMesh.morphTargetInfluences[1] - 0.85) < 1e-4 &&
          Math.abs(mockArkitMesh.morphTargetInfluences[2] - 0.39) < 1e-4,
        JSON.stringify(mockArkitMesh.morphTargetInfluences)
      );
      skinnedMeshes.length = 0;
      viewerState.hasArkit52Fallback = false;

      // 7. AR passthrough toggle-off restores active 3D stage visibility AND previous non-AR environment preset
      bridge.setRoomStage('Modern Loft');
      check('loft_visible_before_ar', viewerState.modernLoftGroup && viewerState.modernLoftGroup.visible === true);
      bridge.setEnvironmentPreset('Sunset Warmth');
      check('sunset_preset_before_ar', viewerState.currentEnvironmentPreset === 'Sunset Warmth');
      bridge.setArPassthrough(true);
      check('loft_hidden_in_ar', viewerState.isArPassthrough === true && viewerState.modernLoftGroup.visible === false && viewerState.currentEnvironmentPreset === 'AR Desk Mode');
      bridge.setArPassthrough(false);
      check(
        'ar_restores_sunset_and_loft',
        viewerState.isArPassthrough === false &&
          viewerState.modernLoftGroup.visible === true &&
          viewerState.currentEnvironmentPreset === 'Sunset Warmth',
        viewerState.currentEnvironmentPreset
      );

      // 8. vrmaPlayer non-looping finish ('finished' event -> stopVrmaDance(false) -> onVrmaDanceStateChanged) & load failure -> onVrmaDanceError
      const vrmaBridgeCalls = { stateChanged: [], errors: [] };
      window.AndroidBridge = {
        onVrmaDanceStateChanged(payload) { vrmaBridgeCalls.stateChanged.push(payload); },
        onVrmaDanceError(msg) { vrmaBridgeCalls.errors.push(msg); },
      };
      viewerState.currentVRM = {
        humanoid: {
          resetNormalizedPose() {},
          getNormalizedBoneNode() { return null; },
          update() {},
          autoUpdateHumanBones: false,
        },
      };

      await loadVrmaDance('/__test_dance.vrma', 'Test Spin', false);
      check('vrma_loaded_active', viewerState.isVrmaDanceActive === true && viewerState.vrmaMixer !== null);
      check(
        'vrma_started_bridge_event',
        vrmaBridgeCalls.stateChanged.some((p) => {
          const parsed = JSON.parse(p);
          return parsed.playing === true && parsed.name === 'Test Spin';
        }),
        JSON.stringify(vrmaBridgeCalls.stateChanged)
      );

      // Advance mixer past 0.1s clip duration to trigger Three.js LoopOnce 'finished' event
      viewerState.vrmaMixer.update(0.05);
      viewerState.vrmaMixer.update(0.2);
      check('vrma_finished_clears_active', viewerState.isVrmaDanceActive === false);
      check(
        'vrma_finished_emits_state_changed',
        vrmaBridgeCalls.stateChanged.some((p) => {
          const parsed = JSON.parse(p);
          return parsed.playing === false;
        }),
        JSON.stringify(vrmaBridgeCalls.stateChanged)
      );

      // Repeated load without explicit stop must not leak duplicate 'finished' listeners
      vrmaBridgeCalls.stateChanged.length = 0;
      await loadVrmaDance('/__test_dance.vrma', 'Spin 1', true);
      await loadVrmaDance('/__test_dance.vrma', 'Spin 2', false);
      viewerState.vrmaMixer.update(0.25);
      const stopEventsAfterReload = vrmaBridgeCalls.stateChanged.filter((p) => JSON.parse(p).playing === false);
      check(
        'vrma_repeated_load_single_finish_event',
        stopEventsAfterReload.length === 1 && viewerState.isVrmaDanceActive === false,
        JSON.stringify(vrmaBridgeCalls.stateChanged)
      );

      // Verify load failure emits onVrmaDanceError
      await loadVrmaDance('/__missing_dance_404.vrma', 'Missing', false);
      check('vrma_error_emitted', vrmaBridgeCalls.errors.length >= 1, JSON.stringify(vrmaBridgeCalls.errors));

      viewerState.currentVRM = null;

      bridge.setCameraPreset('face');
      bridge.setCameraView('full');
      bridge.setEnvironmentPreset('Midnight Neon');
      bridge.setBodyMorph('Body_Bust_Size', 0.75);
      bridge.resetBodyMorphs();
      bridge.setOutline(false);
      bridge.setOutline(true);
      bridge.setSpeaking(true);
      bridge.setSpeaking(false);
      bridge.setThinking(true);
      bridge.setThinking(false);
      bridge.setMicroExpression('cheekBlush', 0.5);
      bridge.setMicroExpression('cheekBlush', null);
      bridge.setRenderStyle('SemiRealisticPBR');
      bridge.setRenderStyle('AnimeToon');
      bridge.stopVrmaDance();
      check('bridge_full_invocation_ok', viewerState.resolvedRenderProfile === 'AnimeToon');

      // 9. groupDance.js contracts (offsets, >= 0.78m min spacing, CanonWave 0.5-beat lag, Mirror bone map + quat, max-3 cap, bridge sanitization)
      check('group_formations_count', GROUP_FORMATIONS.length === 3);
      check('group_sync_count', GROUP_SYNC_PATTERNS.length === 3);
      check('group_norm_form', normalizeGroupFormation('v_shape') === 'VShape' && normalizeGroupFormation('xss') === 'Duo');
      check('group_norm_sync', normalizeGroupSyncPattern('canon-wave') === 'CanonWave' && normalizeGroupSyncPattern('bad') === 'Unison');

      const cap5Offsets = computeGroupFormationOffsets(5, 'Triangle', 0.65);
      check('group_max3_cap', cap5Offsets.length === 3);
      let minDist = Infinity;
      for (let i = 0; i < cap5Offsets.length; i++) {
        for (let j = i + 1; j < cap5Offsets.length; j++) {
          const d = Math.hypot(cap5Offsets[j].x - cap5Offsets[i].x, cap5Offsets[j].z - cap5Offsets[i].z);
          if (d < minDist) minDist = d;
        }
      }
      check('group_min_spacing_078', minDist >= 0.78, String(minDist));

      const canonDelay = computeDancerPhaseDelaySec(1, 'CanonWave', 120, 0.5, 1);
      check('group_canon_05_beat_lag', Math.abs(canonDelay - 0.25) < 1e-6, String(canonDelay));
      check('group_unison_zero_lag', computeDancerPhaseDelaySec(2, 'Unison', 120, 0.5, 1) === 0);

      check(
        'group_mirror_thumb_bones',
        HUMANOID_MIRROR_MAP.leftThumbMetacarpal === 'rightThumbMetacarpal' &&
          HUMANOID_MIRROR_MAP.leftThumbProximal === 'rightThumbProximal' &&
          HUMANOID_MIRROR_MAP.leftThumbDistal === 'rightThumbDistal' &&
          HUMANOID_MIRROR_MAP.rightUpperArm === 'leftUpperArm'
      );

      const qMirror = applyGroupMirrorToQuat({ x: 0.1, y: 0.2, z: -0.3, w: 0.92736185 });
      check(
        'group_mirror_quat_reflect',
        qMirror.x > 0 && qMirror.y < 0 && qMirror.z > 0 && Math.abs(qMirror.length() - 1.0) < 1e-5,
        JSON.stringify(qMirror)
      );

      bridge.setGroupFormation('triangle');
      check('bridge_group_formation', viewerState.groupDance.formation === 'Triangle');
      bridge.setGroupFormation('\\x3cscript>alert(1)\\x3c/script>');
      check('bridge_group_formation_sanitize', viewerState.groupDance.formation === 'Duo');
      bridge.setGroupSyncPattern('canon_wave', 9.0);
      check('bridge_group_sync_clamp', viewerState.groupDance.syncPattern === 'CanonWave' && viewerState.groupDance.canonBeatLag === 2.0);
      bridge.setGroupSyncPattern('bad', Number.NaN);
      check('bridge_group_sync_nan', viewerState.groupDance.syncPattern === 'Unison' && viewerState.groupDance.canonBeatLag === 0.5);
      bridge.setGroupDanceSquad('invalid json');
      stopGroupDance(true);
      check('bridge_group_stop_clean', viewerState.groupDance.isActive === false);

      // 10. Regression checks: mixed-style outline preservation, work-period safety during group dance, LoopOnce VRMA stability
      const mockAnimeMat = { isMToonMaterial: true, outlineWidthMode: 'worldCoordinates', userData: { defaultOutlineMode: 'worldCoordinates' }, needsUpdate: false };
      const mockBackupRoot = {
        traverse(fn) {
          fn({ isMesh: true, material: mockAnimeMat, userData: {} });
        },
      };
      const mockScene = { environment: null, environmentIntensity: 0 };
      const mockRenderer = { toneMapping: THREE.NeutralToneMapping, toneMappingExposure: 1.05 };
      const prevScene = sceneContext.scene;
      const prevRenderer = sceneContext.renderer;
      sceneContext.scene = mockScene;
      sceneContext.renderer = mockRenderer;

      viewerState.resolvedRenderProfile = 'SemiRealisticPBR';
      viewerState.groupDance.isActive = true;
      viewerState.groupDance.slot0ResolvedProfile = 'SemiRealisticPBR';
      viewerState.groupDance.backupDancers = [{ slotIndex: 1, resolvedProfile: 'AnimeToon', root: mockBackupRoot }];
      viewerState.groupDance.squadSpecs = [{ renderStyleMode: 'SemiRealisticPBR' }, { renderStyleMode: 'AnimeToon' }];
      viewerState.outlineEnabled = true;
      viewerState.roomRealismBlend = 0.0;
      let styleRefreshCount = 0;
      const prevRefreshFn = viewerState.onGroupStyleRefreshFn;
      viewerState.onGroupStyleRefreshFn = () => { styleRefreshCount++; mockScene.environment = null; };

      bridge.setOutline(true);
      check('group_mixed_outline_kept_on_anime_backup', mockAnimeMat.outlineWidthMode === 'worldCoordinates', mockAnimeMat.outlineWidthMode);
      bridge.setOutline(false);
      check('group_mixed_outline_toggles_off', mockAnimeMat.outlineWidthMode === 'none', mockAnimeMat.outlineWidthMode);
      bridge.setWorkPeriod('Sunset');
      check('group_mixed_work_period_preserves_null_env', mockScene.environment === null && styleRefreshCount >= 1);

      // LoopOnce VRMA during Group Dance must not tear down vrmaMixer mid-evaluation
      viewerState.currentVRM = {
        humanoid: {
          resetNormalizedPose() {},
          getNormalizedBoneNode() { return null; },
          update() {},
          autoUpdateHumanBones: true,
        },
        update() {},
      };
      viewerState.currentModelRoot = { position: new THREE.Vector3(), rotation: new THREE.Euler(), scale: new THREE.Vector3(), traverse() {} };
      await loadVrmaDance('/__test_dance.vrma', 'Once Group', false);
      viewerState.groupDance.syncPattern = 'CanonWave';
      viewerState.groupDance.canonBeatLag = 0.5;
      viewerState.groupDance.masterElapsedSec = 5.0; // well past 0.1s clip duration
      const { updateGroupDance } = await import('./src/groupDance.js');
      updateGroupDance(0.016);
      check('group_loop_once_vrma_stays_active_mid_frame', viewerState.isVrmaDanceActive === true && viewerState.vrmaMixer !== null);

      stopVrmaDance(true);
      viewerState.groupDance.backupDancers = [];
      viewerState.groupDance.isActive = false;
      viewerState.groupDance.slot0ResolvedProfile = 'AnimeToon';
      viewerState.onGroupStyleRefreshFn = prevRefreshFn;
      viewerState.currentVRM = null;
      viewerState.currentModelRoot = null;
      viewerState.resolvedRenderProfile = 'AnimeToon';
      sceneContext.scene = prevScene;
      sceneContext.renderer = prevRenderer;
      bridge.setOutline(true);

      // 11. Night Balcony stage + roomRealismBlend on lazy creation, setDanceMirror, setSoloPracticeDance, setPoseFrozen, captureSnapshot
      bridge.setRoomRealismBlend(0.8);
      bridge.setRoomStage('Night Balcony');
      check(
        'night_balcony_lazy_built_and_visible',
        Boolean(viewerState.nightBalconyGroup) && viewerState.nightBalconyGroup.visible === true
      );
      let balconyHasPointLight = false;
      let balconyRoughnessApplied = false;
      viewerState.nightBalconyGroup.traverse((obj) => {
        if (obj.isPointLight) balconyHasPointLight = true;
        if (obj.isMesh && obj.material && obj.material.userData?.baseRoughness !== undefined) {
          balconyRoughnessApplied = obj.material.roughness < obj.material.userData.baseRoughness;
        }
      });
      check('night_balcony_has_point_light', balconyHasPointLight);
      check('night_balcony_inherits_realism_blend', balconyRoughnessApplied);
      bridge.setArPassthrough(true);
      check('night_balcony_hidden_in_ar', viewerState.nightBalconyGroup.visible === false);
      bridge.setArPassthrough(false);
      check('night_balcony_restored_after_ar', viewerState.nightBalconyGroup.visible === true);

      bridge.setDanceMirror(true);
      check('dance_mirror_on', viewerState.isDanceMirrored === true);
      bridge.setDanceMirror(false);
      check('dance_mirror_off', viewerState.isDanceMirrored === false);

      bridge.setSoloPracticeDance(true);
      check('solo_practice_on', viewerState.isSoloPracticeDanceActive === true);
      viewerState.currentModelRoot = { position: new THREE.Vector3(), rotation: new THREE.Euler(), scale: new THREE.Vector3(), traverse() {} };
      viewerState.soloPracticeElapsedSec = 1.25;
      bridge.setPoseFrozen(true);
      check('pose_frozen_on', viewerState.isPoseFrozen === true);

      const mockCam = { position: new THREE.Vector3(0, 1, 2) };
      const mockControls = { target: new THREE.Vector3(0, 1, 0), enabled: false };
      const prevCam = sceneContext.camera;
      const prevControls = sceneContext.controls;
      sceneContext.camera = mockCam;
      sceneContext.controls = mockControls;
      bridge.setPoseFrozen(true);
      check('pose_frozen_enables_orbit_controls', mockControls.enabled === true);
      viewerState.cameraGoalPos = new THREE.Vector3(0, 1.4, 0.7);
      viewerState.cameraGoalTarget = new THREE.Vector3(0, 1.4, 0);
      viewerState.cameraTransitionTimer = 0.5;
      updateProceduralAnimation(0.05);
      check(
        'pose_frozen_freezes_dance_but_lerps_camera',
        viewerState.soloPracticeElapsedSec === 1.25 &&
          viewerState.cameraTransitionTimer < 0.5 &&
          mockCam.position.z < 2.0
      );
      bridge.setPoseFrozen(false);
      bridge.setSoloPracticeDance(false);
      viewerState.groupDance.isActive = true;
      bridge.setSoloPracticeDance(true);
      check('solo_practice_stops_active_group_dance', viewerState.groupDance.isActive === false && viewerState.isSoloPracticeDanceActive === true);
      bridge.setSoloPracticeDance(false);
      viewerState.currentModelRoot = null;
      sceneContext.camera = prevCam;
      sceneContext.controls = prevControls;

      // captureSnapshot in Studio Dark and AR Desk Mode
      const capturedPayloads = [];
      window.AndroidBridge = {
        ...window.AndroidBridge,
        onSnapshotCaptured(payload) { capturedPayloads.push(JSON.parse(payload)); },
      };
      const fakeWebglCanvas = document.createElement('canvas');
      fakeWebglCanvas.width = 1080;
      fakeWebglCanvas.height = 1920;
      const fakeCtx = fakeWebglCanvas.getContext('2d');
      fakeCtx.fillStyle = '#334455';
      fakeCtx.fillRect(0, 0, 1080, 1920);
      sceneContext.scene = new THREE.Scene();
      sceneContext.camera = new THREE.PerspectiveCamera(28, 1080 / 1920, 0.1, 20);
      sceneContext.renderer = {
        domElement: fakeWebglCanvas,
        render() {},
        setClearColor() {},
      };
      bridge.setEnvironmentPreset('AR Desk Mode');
      bridge.captureSnapshot(720, 0.86);
      check('snapshot_emitted', capturedPayloads.length === 1);
      check(
        'snapshot_dimensions_and_jpeg',
        capturedPayloads[0].width === 405 &&
          capturedPayloads[0].height === 720 &&
          capturedPayloads[0].dataUrl.startsWith('data:image/jpeg;base64,') &&
          capturedPayloads[0].stage === 'Night Balcony',
        JSON.stringify(capturedPayloads[0])
      );
      bridge.setArPassthrough(false);
      sceneContext.scene = prevScene;
      sceneContext.camera = prevCam;
      sceneContext.renderer = prevRenderer;

      // 12. Gaussian Splat Room stage, synthetic .splat load, bucket sort, and AR Light Estimation
      check('stage_splat_norm', normalizeRoomStage('gaussian-splat-room') === 'Gaussian Splat Room');
      const splatMockGrid = { visible: true };
      const splatMockScene = new THREE.Scene();
      const splatMockCam = new THREE.PerspectiveCamera(28, 16 / 9, 0.05, 50);
      splatMockCam.position.set(0, 1.24, 1.58);
      splatMockCam.lookAt(0, 1.16, 0);
      const prevGrid = sceneContext.grid;
      const prevHemi = sceneContext.hemiLight;
      const prevKey = sceneContext.keyLight;
      const prevFill = sceneContext.fillLight;
      const prevRim = sceneContext.rimLight;
      sceneContext.scene = splatMockScene;
      sceneContext.camera = splatMockCam;
      sceneContext.grid = splatMockGrid;
      sceneContext.hemiLight = new THREE.HemisphereLight(0xffffff, 0x334155, 1.25);
      sceneContext.keyLight = new THREE.DirectionalLight(0xffffff, 1.45);
      sceneContext.fillLight = new THREE.DirectionalLight(0xdbeafe, 0.75);
      sceneContext.rimLight = new THREE.DirectionalLight(0x6ee7b7, 0.85);

      bridge.setRoomStage('Gaussian Splat Room');
      check(
        'splat_stage_visible_and_hides_grid',
        Boolean(viewerState.gaussianSplatGroup) &&
          viewerState.gaussianSplatGroup.visible === true &&
          splatMockGrid.visible === false &&
          viewerState.gaussianSplatCount >= 100 &&
          Boolean(viewerState.gaussianSplatRoomColor),
        `count=${viewerState.gaussianSplatCount}, grid=${splatMockGrid.visible}`
      );
      bridge.setArPassthrough(true);
      check('splat_hidden_in_ar', viewerState.gaussianSplatGroup.visible === false);
      bridge.setArPassthrough(false);
      check('splat_restored_after_ar', viewerState.gaussianSplatGroup.visible === true && splatMockGrid.visible === false);

      const loadedOk = await bridge.loadGaussianSplat('/__test_room.splat');
      check(
        'splat_synthetic_loaded_and_tinted',
        loadedOk === true &&
          viewerState.gaussianSplatCount === 16 &&
          viewerState.gaussianSplatRoomColor &&
          viewerState.gaussianSplatRoomColor.r > viewerState.gaussianSplatRoomColor.b,
        `ok=${loadedOk}, count=${viewerState.gaussianSplatCount}`
      );
      splatMockCam.position.set(0.8, 1.3, 1.9);
      const sortRan = updateGaussianSplatSort(splatMockCam);
      check('splat_sort_runs_on_camera_move', sortRan === true);

      // Verify minimal binary little-endian .ply parser as well (including comment containing 'end_header')
      const plyHeader =
        'ply\\nformat binary_little_endian 1.0\\ncomment generator=end_header_tool\\nelement vertex 1\\n' +
        'property float x\\nproperty float y\\nproperty float z\\n' +
        'property float f_dc_0\\nproperty float f_dc_1\\nproperty float f_dc_2\\n' +
        'property float opacity\\nend_header\\n';
      const plyBuf = new ArrayBuffer(plyHeader.length + 28);
      const plyBytes = new Uint8Array(plyBuf);
      for (let i = 0; i < plyHeader.length; i++) plyBytes[i] = plyHeader.charCodeAt(i);
      const plyView = new DataView(plyBuf, plyHeader.length);
      plyView.setFloat32(0, 0.0, true);
      plyView.setFloat32(4, 1.0, true);
      plyView.setFloat32(8, -2.0, true);
      plyView.setFloat32(12, 1.0, true);
      plyView.setFloat32(16, 0.0, true);
      plyView.setFloat32(20, -1.0, true);
      plyView.setFloat32(24, 2.0, true);
      const parsedPly = parsePlyBuffer(plyBuf);
      check('ply_parser_reads_binary_le', parsedPly.count === 1 && parsedPly.roomColor.r > parsedPly.roomColor.b);

      // Verify property list inside element vertex is rejected cleanly
      const badListHeader =
        'ply\\nformat binary_little_endian 1.0\\nelement vertex 1\\n' +
        'property float x\\nproperty float y\\nproperty float z\\nproperty list uchar int idx\\nend_header\\n';
      const badListBuf = new ArrayBuffer(badListHeader.length + 16);
      const badListBytes = new Uint8Array(badListBuf);
      for (let i = 0; i < badListHeader.length; i++) badListBytes[i] = badListHeader.charCodeAt(i);
      let listRejected = false;
      try {
        parsePlyBuffer(badListBuf);
      } catch (_e) {
        listRejected = true;
      }
      check('ply_rejects_list_inside_vertex', listRejected);

      // Verify >65536 .splat buffer stride-decimates cleanly under MAX_MOBILE_SPLATS
      const bigRawCount = MAX_MOBILE_SPLATS + 100;
      const bigBuf = new ArrayBuffer(bigRawCount * 32);
      const bigView = new DataView(bigBuf);
      const bigU8 = new Uint8Array(bigBuf);
      for (let i = 0; i < bigRawCount; i++) {
        const off = i * 32;
        bigView.setFloat32(off, 0.0, true);
        bigView.setFloat32(off + 4, 1.0, true);
        bigView.setFloat32(off + 8, -2.0, true);
        bigView.setFloat32(off + 12, 0.1, true);
        bigView.setFloat32(off + 16, 0.1, true);
        bigView.setFloat32(off + 20, 0.1, true);
        bigU8[off + 24] = 200;
        bigU8[off + 25] = 160;
        bigU8[off + 26] = 120;
        bigU8[off + 27] = 220;
        bigU8[off + 28] = 255;
        bigU8[off + 29] = 128;
        bigU8[off + 30] = 128;
        bigU8[off + 31] = 128;
      }
      const parsedBig = parseSplatBuffer(bigBuf);
      check('splat_stride_decimation_cap', parsedBig.count > 0 && parsedBig.count <= MAX_MOBILE_SPLATS, String(parsedBig.count));

      bridge.clearGaussianSplat();
      check('splat_clear_restores_procedural', viewerState.gaussianSplatCount === 600);

      // Restore grid on non-splat stage
      bridge.setRoomStage('Modern Loft');
      check('grid_restored_on_non_splat_stage', splatMockGrid.visible === true && viewerState.gaussianSplatGroup.visible === false);

      // AR Light Estimation sanitization + smooth update while isPoseFrozen is true
      bridge.setEnvironmentPreset('AR Desk Mode');
      viewerState.lightGoalState = null;
      viewerState.lightStartState = null;
      bridge.setArLightEstimate(Number.NaN, 5.0, -2.0, 1.0);
      check(
        'ar_light_sanitized_clamp',
        viewerState.arLightEstimate.active === true &&
          viewerState.arLightEstimate.luxNormalized === 0.5 &&
          viewerState.arLightEstimate.r === 1.25 &&
          viewerState.arLightEstimate.g === 0.75 &&
          viewerState.arLightEstimate.b === 1.0
      );
      const prevKeyInt = sceneContext.keyLight.intensity;
      bridge.setArLightEstimate(1.0, 1.20, 1.0, 0.80);
      bridge.setPoseFrozen(true);
      updateProceduralAnimation(0.08);
      check(
        'ar_light_smooths_while_pose_frozen',
        sceneContext.keyLight.intensity > prevKeyInt && sceneContext.keyLight.color.r > sceneContext.keyLight.color.b,
        `before=${prevKeyInt}, after=${sceneContext.keyLight.intensity}`
      );
      bridge.setPoseFrozen(false);
      bridge.setArPassthrough(false);

      // 13. Round L4: setPerformanceTier (30/45/60 FPS, DPR scale, PostFX), native MToon outline tinting,
      //     idempotent Day/Sunset/Night shade sync, and Round L1 PBR bright-cloth calibration
      let lastAppliedRatio = -1;
      let postFxResized = 0;
      const prevResizeFn = viewerState.onResizePostFxFn;
      viewerState.onResizePostFxFn = () => { postFxResized++; };
      sceneContext.renderer = {
        setPixelRatio(r) { lastAppliedRatio = r; },
        setClearColor() {},
        render() {},
      };
      const baseClampedDpr = Math.min(window.devicePixelRatio || 1, 2.0);

      bridge.setPerformanceTier('moderate');
      check(
        'perf_tier_moderate',
        viewerState.performanceTier === 'moderate' &&
          viewerState.targetFps === 45 &&
          Math.abs(viewerState.thermalDprScale - 0.85) < 1e-5 &&
          viewerState.postFxEnabled === true &&
          viewerState.postFxIntensityScale < 0.85 &&
          Math.abs(lastAppliedRatio - baseClampedDpr * 0.85) < 1e-4 &&
          postFxResized >= 1,
        `tier=${viewerState.performanceTier}, fps=${viewerState.targetFps}, ratio=${lastAppliedRatio}`
      );

      bridge.setPerformanceTier('moderate-30');
      check(
        'perf_tier_moderate_30',
        viewerState.performanceTier === 'moderate_30' &&
          viewerState.targetFps === 30 &&
          Math.abs(viewerState.thermalDprScale - 0.85) < 1e-5 &&
          viewerState.postFxEnabled === true
      );

      bridge.setPerformanceTier('CRITICAL');
      check(
        'perf_tier_severe',
        viewerState.performanceTier === 'severe' &&
          viewerState.targetFps === 30 &&
          Math.abs(viewerState.thermalDprScale - 0.65) < 1e-5 &&
          viewerState.postFxEnabled === false &&
          Math.abs(lastAppliedRatio - baseClampedDpr * 0.65) < 1e-4
      );

      bridge.setPerformanceTier('\\x3cscript>alert(1)\\x3c/script>');
      check(
        'perf_tier_xss_fallback_nominal',
        viewerState.performanceTier === 'nominal' &&
          viewerState.targetFps === 60 &&
          Math.abs(viewerState.thermalDprScale - 1.0) < 1e-5 &&
          viewerState.postFxEnabled === true
      );
      viewerState.onResizePostFxFn = prevResizeFn;

      check('fps_budget_60_caps_120hz_tick', shouldRenderFrameForBudget(1008, 1000, 60) === false);
      check('fps_budget_60_renders_16ms', shouldRenderFrameForBudget(1016, 1000, 60) === true);
      check('fps_budget_backwards_clock_recovers', shouldRenderFrameForBudget(500, 1000, 30) === true);
      check('fps_budget_30_skips_16ms', shouldRenderFrameForBudget(1016, 1000, 30) === false);
      check('fps_budget_30_renders_33ms', shouldRenderFrameForBudget(1033, 1000, 30) === true);
      check('fps_budget_45_skips_16ms', shouldRenderFrameForBudget(1016, 1000, 45) === false);
      check('fps_budget_45_renders_22ms', shouldRenderFrameForBudget(1022, 1000, 45) === true);

      // Native MToon outline tinting + Day/Sunset/Night shade sync (idempotent, zero drift, preserves facial details)
      const mockSkinMat = {
        name: 'Face_skin',
        isMToonMaterial: true,
        isOutline: false,
        shadeColorFactor: new THREE.Color(0xc8a4a0),
        parametricRimColorFactor: new THREE.Color(0x000000),
        parametricRimFresnelPowerFactor: 1.0,
        parametricRimLiftFactor: 0.0,
        rimLightingMixFactor: 0.0,
        giEqualizationFactor: 0.2,
        userData: {},
        needsUpdate: false,
      };
      const mockEyeHighlightMat = {
        name: 'miyuki.eye_highlight',
        isMToonMaterial: true,
        isOutline: false,
        shadeColorFactor: new THREE.Color(0xffffff),
        userData: {},
        needsUpdate: false,
      };
      const mockBlushMat = {
        name: 'miyuki.cheek_blush',
        isMToonMaterial: true,
        isOutline: false,
        shadeColorFactor: new THREE.Color(0xffdde2),
        userData: {},
        needsUpdate: false,
      };
      const mockSleeveOutline = {
        name: 'Uniform_sleeve_outline',
        isMToonMaterial: true,
        isOutline: true,
        outlineLightingMixFactor: 0.0,
        outlineColorFactor: new THREE.Color(0x111111),
        userData: {},
        needsUpdate: false,
      };
      const mockPolishRoot = {
        name: 'shiba_miyuki',
        traverse(fn) {
          fn({ isMesh: true, name: 'Face', material: mockSkinMat, geometry: null });
          fn({ isMesh: true, name: 'Face_EyeHighlight', material: mockEyeHighlightMat, geometry: null });
          fn({ isMesh: true, name: 'Miyuki_CheekBlush', material: mockBlushMat, geometry: null });
          fn({ isMesh: true, name: 'Uniform_sleeve', material: mockSleeveOutline, geometry: null });
        },
      };
      viewerState.currentWorkPeriod = 'Noon';
      applyAnimePolishToRoot(mockPolishRoot, 'shiba_miyuki.vrm');
      const daySkinHex = mockSkinMat.shadeColorFactor.getHex();
      const dayOutlineHex = mockSleeveOutline.outlineColorFactor.getHex();
      check('anime_outline_native_lighting_mix', Math.abs(mockSleeveOutline.outlineLightingMixFactor - 0.85) < 1e-5);
      mockSkinMat.needsUpdate = false;
      mockSleeveOutline.needsUpdate = false;
      applyWorkPeriodAnimeShadeTint(mockPolishRoot, 'Sunset', 'Sunset Warmth');
      const sunsetSkinHex = mockSkinMat.shadeColorFactor.getHex();
      const sunsetOutlineHex = mockSleeveOutline.outlineColorFactor.getHex();
      check('anime_shade_tint_no_recompile_churn', mockSkinMat.needsUpdate === false && mockSleeveOutline.needsUpdate === false);
      applyWorkPeriodAnimeShadeTint(mockPolishRoot, 'Night', 'Studio Dark');
      const nightSkinHex = mockSkinMat.shadeColorFactor.getHex();
      applyWorkPeriodAnimeShadeTint(mockPolishRoot, 'Noon', 'Daylight Sun');
      const restoredDaySkinHex = mockSkinMat.shadeColorFactor.getHex();
      check(
        'anime_work_period_shade_distinct_and_idempotent',
        daySkinHex !== sunsetSkinHex &&
          sunsetSkinHex !== nightSkinHex &&
          dayOutlineHex !== sunsetOutlineHex &&
          restoredDaySkinHex === daySkinHex &&
          mockEyeHighlightMat.shadeColorFactor.getHex() === 0xffffff &&
          mockBlushMat.shadeColorFactor.getHex() === 0xffdde2,
        `day=${daySkinHex.toString(16)}, sunset=${sunsetSkinHex.toString(16)}, night=${nightSkinHex.toString(16)}, restored=${restoredDaySkinHex.toString(16)}, eyeHi=${mockEyeHighlightMat.shadeColorFactor.getHexString()}, blush=${mockBlushMat.shadeColorFactor.getHexString()}`
      );

      // Round L1 PBR bright-cloth calibration (including real three-vrm emissive=#fff / intensity=0!) + hair metallic accessories
      const pbrUniformMtoon = createPhysicalMaterialFromSource(
        { name: 'miyuki.uniform', color: new THREE.Color(0xffffff), emissive: new THREE.Color(0xffffff), emissiveIntensity: 0 },
        'Miyuki_Uniform'
      );
      const pbrTassel = createPhysicalMaterialFromSource(
        { name: 'miyuki.tassel_metallic', color: new THREE.Color(0xd4af37), emissive: new THREE.Color(0xffffff), emissiveIntensity: 0 },
        'Miyuki_HairBoots_2'
      );
      const pbrHairBootsV1 = createPhysicalMaterialFromSource(
        { name: 'miyuki.hair_boots', color: new THREE.Color(0x1b2440), emissive: new THREE.Color(0xffffff), emissiveIntensity: 0 },
        'Hair'
      );
      check(
        'pbr_cloth_aces_calibration',
        pbrUniformMtoon.metalness === 0.0 &&
          pbrUniformMtoon.emissiveIntensity >= 0.24 &&
          pbrUniformMtoon.sheen >= 0.30 &&
          pbrTassel.metalness >= 0.78 &&
          pbrHairBootsV1.sheen >= 0.80,
        `clothM=${pbrUniformMtoon.metalness}, clothEm=${pbrUniformMtoon.emissiveIntensity}, tasselM=${pbrTassel.metalness}, hairV1Sheen=${pbrHairBootsV1.sheen}`
      );

      sceneContext.scene = prevScene;
      sceneContext.camera = prevCam;
      sceneContext.renderer = prevRenderer;
      sceneContext.grid = prevGrid;
      sceneContext.hemiLight = prevHemi;
      sceneContext.keyLight = prevKey;
      sceneContext.fillLight = prevFill;
      sceneContext.rimLight = prevRim;
    } catch (err) {
      results.total++;
      results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
    }

    document.getElementById('test-results').textContent = JSON.stringify(results);
  </script>
</body>
</html>
""".replace("__EXPECTED_METHODS__", json.dumps(EXPECTED_BRIDGE_METHODS))

    dom = _run_headless_dom(
        "/__test_runner.html",
        {
            "/__test_runner.html": runner_html.encode("utf-8"),
            "/__test_dance.vrma": _build_minimal_test_vrma_glb(),
            "/__test_room.splat": _build_minimal_test_splat(16),
        },
    )
    payload = _extract_pre_json(dom, "test-results")
    assert payload["failures"] == [], f"V8 ES module checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 50


def test_live_index_html_swiftshader_webgl2_boot() -> None:
    index_html = (VIEWER_DIR / "index.html").read_text(encoding="utf-8")

    # SEC-04: Verify strict CSP meta tag is declared in index.html without script-src 'unsafe-inline'
    csp_match = re.search(
        r'<meta\s+http-equiv="Content-Security-Policy"\s+content="([^"]+)"',
        index_html,
        re.IGNORECASE,
    )
    assert csp_match is not None, "index.html must declare a Content-Security-Policy meta tag"
    csp_val = csp_match.group(1)
    assert "default-src 'self'" in csp_val
    assert "object-src 'none'" in csp_val
    assert "worker-src 'self'" in csp_val
    assert "blob:" not in re.search(r"worker-src\s+([^;]+)", csp_val).group(1)
    script_src = re.search(r"script-src\s+([^;]+)", csp_val)
    assert script_src is not None and "'unsafe-inline'" not in script_src.group(1), (
        f"script-src must not allow unsafe-inline: {csp_val}"
    )
    assert "'wasm-unsafe-eval'" in script_src.group(1)

    # Serve test harness scripts as same-origin files so the REAL strict CSP is enforced end-to-end
    stub_js = """
    window.__pageErrors = [];
    window.__cspViolations = [];
    window.__bridgeReadyCount = 0;
    window.addEventListener('error', (e) => window.__pageErrors.push(String(e.message || e.error || e)));
    window.addEventListener('unhandledrejection', (e) => window.__pageErrors.push(String(e.reason || e)));
    window.addEventListener('securitypolicyviolation', (e) => {
      window.__cspViolations.push(`${e.violatedDirective}:${e.blockedURI}`);
    });
    window.AndroidBridge = {
      onBridgeReady() { window.__bridgeReadyCount++; },
      onModelLoaded() {},
      onModelError() {},
      onAvatarTouched() {},
      onVrmaDanceStateChanged() {},
      onVrmaDanceError() {},
      onSnapshotCaptured() {}
    };
"""
    probe_js = """
    import { sceneContext } from './src/scene.js';
    import { viewerState } from './src/state.js';
    window.addEventListener('load', () => {
      const bridge = window.CompanionBridge;
      const methodsOk = typeof bridge === 'object' && bridge !== null &&
        __EXPECTED_METHODS__.every((m) => typeof bridge[m] === 'function');
      const canvas = document.querySelector('#canvas-container canvas');
      const gl = canvas ? (canvas.getContext('webgl2') || canvas.getContext('webgl')) : null;
      let splatGlError = -1;
      let splatRenderedCount = 0;
      if (bridge && sceneContext.renderer && sceneContext.scene && sceneContext.camera && gl) {
        bridge.setRoomStage('Gaussian Splat Room');
        sceneContext.renderer.render(sceneContext.scene, sceneContext.camera);
        splatGlError = gl.getError();
        splatRenderedCount = viewerState.gaussianSplatCount || 0;
      }
      document.getElementById('boot-results').textContent = JSON.stringify({
        bridgeType: typeof bridge,
        methodsOk,
        bridgeReadyCount: window.__bridgeReadyCount,
        hasCanvas: Boolean(canvas),
        hasWebGL: Boolean(gl),
        splatGlError,
        splatRenderedCount,
        pageErrors: window.__pageErrors,
        cspViolations: window.__cspViolations,
      });
    });
""".replace("__EXPECTED_METHODS__", json.dumps(EXPECTED_BRIDGE_METHODS))

    boot_html = index_html.replace(
        "</head>", '  <script src="/__boot_stub.js"></script>\n</head>'
    ).replace(
        "</body>", '  <pre id="boot-results"></pre>\n  <script type="module" src="/__boot_probe.js"></script>\n</body>'
    )

    dom = _run_headless_dom(
        "/__boot_test.html",
        {
            "/__boot_test.html": boot_html.encode("utf-8"),
            "/__boot_stub.js": stub_js.encode("utf-8"),
            "/__boot_probe.js": probe_js.encode("utf-8"),
        },
    )
    boot = _extract_pre_json(dom, "boot-results")
    assert boot["bridgeType"] == "object"
    assert boot["methodsOk"] is True
    assert boot["bridgeReadyCount"] >= 1
    assert boot["hasCanvas"] is True
    assert boot["hasWebGL"] is True
    assert boot["splatGlError"] == 0, f"Gaussian Splat ShaderMaterial WebGL error: {boot['splatGlError']}"
    assert boot["splatRenderedCount"] >= 100
    # On localhost 127.0.0.1, main.js's Android WebViewAssetLoader URL (appassets.androidplatform.net)
    # is cross-origin relative to 127.0.0.1 (on Android WebView it is 'self'); ensure ZERO other CSP violations.
    unexpected_csp = [
        v for v in boot["cspViolations"]
        if not v.startswith("connect-src:https://appassets.androidplatform.net")
    ]
    assert unexpected_csp == [], f"Unexpected CSP violations during SwiftShader boot: {unexpected_csp}"
    assert boot["pageErrors"] == [], f"Uncaught page errors during SwiftShader boot: {boot['pageErrors']}"

    # Also verify real index.html directly boots and mounts <canvas> cleanly
    real_dom = _run_headless_dom("/index.html", {})
    assert "<canvas" in real_dom.lower(), "Real index.html failed to mount WebGL canvas in SwiftShader Chrome"


def test_gaussian_splat_js_rejects_prototype_property_and_duplicate_vertex() -> None:
    """SEC-18: Reject Object.prototype type/property lookups, duplicate vertex elements, and non-integer counts in .ply."""
    runner_html = """<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <script type="importmap">
    {
      "imports": {
        "three": "./lib/three.module.js",
        "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
        "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
        "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
      }
    }
  </script>
</head>
<body>
  <pre id="ply-sec-results"></pre>
  <script type="module">
    import { parsePlyBuffer } from './src/gaussianSplat.js';

    function makePly(headerText, trailingBytes = 16) {
      const enc = new TextEncoder().encode(headerText);
      const buf = new ArrayBuffer(enc.length + trailingBytes);
      const out = new Uint8Array(buf);
      out.set(enc, 0);
      return buf;
    }

    function expectThrows(label, fn) {
      try {
        fn();
        return { label, threw: false, message: '' };
      } catch (e) {
        return { label, threw: true, message: String(e && e.message ? e.message : e) };
      }
    }

    const checks = [];

    // 1. Prototype chain lookup bypass: property constructor x
    checks.push(expectThrows('proto_type_constructor', () => {
      const ply = makePly(
        'ply\\nformat binary_little_endian 1.0\\nelement vertex 100000\\n' +
        'property constructor x\\nproperty float y\\nproperty float z\\nend_header\\n',
        12
      );
      parsePlyBuffer(ply);
    }));

    // 2. Prototype property name injection: property float __proto__
    checks.push(expectThrows('proto_prop_name', () => {
      const ply = makePly(
        'ply\\nformat binary_little_endian 1.0\\nelement vertex 1\\n' +
        'property float x\\nproperty float y\\nproperty float z\\nproperty float __proto__\\nend_header\\n',
        16
      );
      parsePlyBuffer(ply);
    }));

    // 3. Duplicate element vertex
    checks.push(expectThrows('duplicate_vertex', () => {
      const ply = makePly(
        'ply\\nformat binary_little_endian 1.0\\nelement vertex 1\\n' +
        'property float x\\nproperty float y\\nproperty float z\\n' +
        'element vertex 1\\nproperty float x\\nproperty float y\\nproperty float z\\nend_header\\n',
        32
      );
      parsePlyBuffer(ply);
    }));

    // 4. Non-integer element count (1e5 / trailing junk)
    checks.push(expectThrows('non_integer_count', () => {
      const ply = makePly(
        'ply\\nformat binary_little_endian 1.0\\nelement vertex 1xyz\\n' +
        'property float x\\nproperty float y\\nproperty float z\\nend_header\\n',
        12
      );
      parsePlyBuffer(ply);
    }));

    // 5. Valid minimal binary LE .ply still parses cleanly
    let validCount = 0;
    try {
      const hdr = new TextEncoder().encode(
        'ply\\nformat binary_little_endian 1.0\\nelement vertex 1\\n' +
        'property float x\\nproperty float y\\nproperty float z\\nend_header\\n'
      );
      const buf = new ArrayBuffer(hdr.length + 12);
      new Uint8Array(buf).set(hdr, 0);
      const dv = new DataView(buf, hdr.length);
      dv.setFloat32(0, 0.25, true);
      dv.setFloat32(4, 0.50, true);
      dv.setFloat32(8, -1.25, true);
      validCount = parsePlyBuffer(buf).count;
    } catch (e) {
      validCount = -1;
    }

    document.getElementById('ply-sec-results').textContent = JSON.stringify({
      checks,
      validCount,
    });
  </script>
</body>
</html>
"""
    dom = _run_headless_dom("/__ply_sec_test.html", {"/__ply_sec_test.html": runner_html.encode("utf-8")})
    res = _extract_pre_json(dom, "ply-sec-results")
    for c in res["checks"]:
        assert c["threw"] is True, f"Expected parsePlyBuffer to reject {c['label']}, but it succeeded"
    assert res["validCount"] == 1, f"Valid minimal .ply failed to parse: {res['validCount']}"


def test_round5_android_visual_leap_webgl2_contracts() -> None:
    """Round 5 (M1-A + M1-B): Verify Dual-Kawase alpha-safe bloom, bundled HDRI RGBELoader+PMREM,
    smooth welded outlines, Miyuki-scoped rim, contact shadows, live Draco+KTX2 stage GLBs,
    and RGBA32F NearestFilter + same-origin splatSortWorker.js in real SwiftShader WebGL2 under strict CSP."""
    index_html = (VIEWER_DIR / "index.html").read_text(encoding="utf-8")

    stub_js = """
    window.__pageErrors = [];
    window.__cspViolations = [];
    window.__r5Step = 'init';
    // Cap rAF ticks during headless virtual-time probing so async WASM workers have real wall-clock time
    const _origRaf = window.requestAnimationFrame.bind(window);
    let _rafCount = 0;
    window.requestAnimationFrame = (cb) => {
      if (_rafCount++ < 2) return _origRaf(cb);
      return 0;
    };
    window.addEventListener('error', (e) => window.__pageErrors.push(String(e.message || e.error || e)));
    window.addEventListener('unhandledrejection', (e) => window.__pageErrors.push(String(e.reason || e)));
    window.addEventListener('securitypolicyviolation', (e) => {
      window.__cspViolations.push(`${e.violatedDirective}:${e.blockedURI}`);
    });
    window.AndroidBridge = {
      onBridgeReady() {}, onModelLoaded() {}, onModelError() {},
      onAvatarTouched() {}, onVrmaDanceStateChanged() {}, onVrmaDanceError() {}, onSnapshotCaptured() {}
    };
"""

    probe_js = """
    import * as THREE from 'three';
    import { sceneContext } from './src/scene.js';
    import { viewerState } from './src/state.js';
    import { renderSceneWithPostFx, getPostFxDiagnostics } from './src/postfx.js';
    import { buildWeldedSmoothNormals, isShibaMiyukiAvatar } from './src/animePolish.js';
    import { updateContactShadows, getContactShadowGroup } from './src/contactShadow.js';
    import { loadBundledHdriEnvironmentAsync, selectBundledHdriFile } from './src/pbrStyle.js';
    import { upgradeStageWithAuthoredGlb, ensureModernLoftGroup, ensureCafeWindowGroup, ensureNightBalconyGroup } from './src/rooms.js';
    import { MAX_MOBILE_SPLATS, applySplatData, updateGaussianSplatSort, getGaussianSplatDiagnostics, ensureGaussianSplatGroup } from './src/gaussianSplat.js';

    async function runRound5Probe() {
      const checks = {};
      const outEl = document.getElementById('r5-results');
      const flush = (extra = {}) => {
        outEl.textContent = JSON.stringify({
          step: window.__r5Step,
          checks,
          pageErrors: window.__pageErrors,
          cspViolations: window.__cspViolations,
          ...extra,
        });
      };
      try {
        // Wait until main.js finishes initScene()
        for (let i = 0; i < 40 && (!sceneContext.renderer || !window.CompanionBridge); i++) {
          await new Promise((r) => setTimeout(r, 25));
        }
        const bridge = window.CompanionBridge;
        const { renderer, scene, camera } = sceneContext;
        const gl = renderer ? renderer.getContext() : null;

        // 1. DPR clamp <= 2.0
        window.__r5Step = 'dpr';
        checks.dprClamped = Boolean(renderer && renderer.getPixelRatio() <= 2.0);

        // 2. Alpha-safe Dual-Kawase bloom (empty AR scene must keep alpha == 0 at corners)
        window.__r5Step = 'postfx';
        bridge.setEnvironmentPreset('AR Desk Mode');
        const postFxRan = renderSceneWithPostFx(renderer, scene, camera);
        const glErrAfterPostFx = gl ? gl.getError() : -1;
        const px = new Uint8Array(4);
        if (gl) {
          gl.readPixels(2, 2, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, px);
        }
        checks.postFxActive = postFxRan === true && getPostFxDiagnostics().supported === true;
        checks.postFxGlError = glErrAfterPostFx;
        checks.arClearAlphaZero = px[3] === 0;
        flush();

        // 3. Bundled 256x128 HDRI via RGBELoader + PMREMGenerator
        window.__r5Step = 'hdri';
        checks.hdriFileMap = selectBundledHdriFile('Sunset', 'Sunset Warmth') === 'HDRI_Sunset_Golden.hdr';
        const hdriTex = await loadBundledHdriEnvironmentAsync('Sunset', 'Sunset Warmth');
        checks.hdriLoaded = Boolean(hdriTex && hdriTex.isTexture);
        flush();

        // 4. Smooth weld-normal outline attribute + Miyuki rim scoping + Contact Shadows
        window.__r5Step = 'anime_and_shadows';
        const boxGeo = new THREE.BoxGeometry(1, 1, 1);
        checks.smoothNormalsBuilt = buildWeldedSmoothNormals(boxGeo) && Boolean(boxGeo.attributes.aSmoothNormal);
        const nonMiyukiGroup = new THREE.Group();
        nonMiyukiGroup.name = 'ete_aerial_pilot';
        checks.miyukiScopeTrue = isShibaMiyukiAvatar(null, 'shiba_miyuki_v2_mobile.vrm') === true;
        checks.miyukiScopeFalse = isShibaMiyukiAvatar(nonMiyukiGroup, 'ete_aerial_pilot_unity_hybrid_pbr.vrm') === false;

        const dummyRoot = new THREE.Group();
        viewerState.currentModelRoot = dummyRoot;
        bridge.setEnvironmentPreset('Studio Dark');
        updateContactShadows();
        checks.contactShadowVisibleInStudio = Boolean(getContactShadowGroup() && getContactShadowGroup().visible === true);
        bridge.setEnvironmentPreset('AR Desk Mode');
        updateContactShadows();
        checks.contactShadowHiddenInAr = Boolean(getContactShadowGroup() && getContactShadowGroup().visible === false);
        viewerState.currentModelRoot = null;
        bridge.setEnvironmentPreset('Studio Dark');
        flush();

        // 5. Authored Draco + KTX2 mobile stages via same-origin WASM workers (zero blob: workers)
        async function waitWithWallClock(promise, maxTicks = 80) {
          let done = false, res, err;
          promise.then((r) => { res = r; done = true; }, (e) => { err = e; done = true; });
          for (let i = 0; i < maxTicks && !done; i++) {
            await fetch('/__wall_sleep?i=' + i);
          }
          if (err) throw err;
          return res;
        }
        window.__r5Step = 'stages';
        const loftG = ensureModernLoftGroup();
        const cafeG = ensureCafeWindowGroup();
        const balcG = ensureNightBalconyGroup();
        const [loftOk, cafeOk, balcOk] = await waitWithWallClock(Promise.all([
          upgradeStageWithAuthoredGlb('modern_loft', loftG, loftG.userData.proceduralFallback, 'modernLoftAuthoredLoaded'),
          upgradeStageWithAuthoredGlb('cafe_window', cafeG, cafeG.userData.proceduralFallback, 'cafeWindowAuthoredLoaded'),
          upgradeStageWithAuthoredGlb('night_balcony', balcG, balcG.userData.proceduralFallback, 'nightBalconyAuthoredLoaded'),
        ]));
        checks.authoredStagesLoaded = Boolean(loftOk && cafeOk && balcOk &&
          viewerState.modernLoftAuthoredLoaded && viewerState.cafeWindowAuthoredLoaded && viewerState.nightBalconyAuthoredLoaded);
        bridge.setRoomStage('Night Balcony');
        renderSceneWithPostFx(renderer, scene, camera);
        checks.stagesGlError = gl ? gl.getError() : -1;
        flush();

        // 6. RGBA32F NearestFilter DataTexture + same-origin splatSortWorker.js (4,096 splats)
        window.__r5Step = 'splat_worker';
        ensureGaussianSplatGroup();
        bridge.setRoomStage('Gaussian Splat Room');
        const n = 4096;
        const positions = new Float32Array(n * 3);
        const scales = new Float32Array(n * 3);
        const rotations = new Float32Array(n * 4);
        const colors = new Float32Array(n * 4);
        for (let i = 0; i < n; i++) {
          positions[i * 3] = ((i % 64) - 32) * 0.08;
          positions[i * 3 + 1] = Math.floor(i / 64) * 0.04;
          positions[i * 3 + 2] = -2.2 - (i % 17) * 0.05;
          scales[i * 3] = scales[i * 3 + 1] = scales[i * 3 + 2] = 0.04;
          rotations[i * 4 + 3] = 1.0;
          colors[i * 4] = 0.7; colors[i * 4 + 1] = 0.6; colors[i * 4 + 2] = 0.9; colors[i * 4 + 3] = 0.85;
        }
        applySplatData({ count: n, positions, scales, rotations, colors });
        camera.position.set(0.3, 1.25, 1.7);
        const dispatched = updateGaussianSplatSort(camera, false);
        for (let w = 0; w < 50 && getGaussianSplatDiagnostics().workerCompletedSorts < 1; w++) {
          await fetch('/__wall_sleep?w=' + w);
        }
        renderSceneWithPostFx(renderer, scene, camera);
        const diag = getGaussianSplatDiagnostics();
        checks.splatCeiling200k = MAX_MOBILE_SPLATS >= 200000;
        checks.splatNearestFilter = diag.minFilter === THREE.NearestFilter && diag.magFilter === THREE.NearestFilter;
        checks.splatWorkerDispatched = dispatched === true;
        checks.splatWorkerCompleted = diag.workerCompletedSorts >= 1;
        checks.splatWorkerGlError = gl ? gl.getError() : -1;
        window.__r5Step = 'done';
        flush();
      } catch (err) {
        flush({ probeError: String(err && err.stack ? err.stack : err) });
      }
    }

    if (document.readyState === 'complete') {
      runRound5Probe();
    } else {
      window.addEventListener('load', runRound5Probe);
    }
"""

    test_html = index_html.replace(
        "</head>", '  <script src="/__r5_stub.js"></script>\n</head>'
    ).replace(
        "</body>", '  <pre id="r5-results"></pre>\n  <script type="module" src="/__r5_probe.js"></script>\n</body>'
    )

    dom = _run_headless_dom(
        "/__r5_test.html",
        {
            "/__r5_test.html": test_html.encode("utf-8"),
            "/__r5_stub.js": stub_js.encode("utf-8"),
            "/__r5_probe.js": probe_js.encode("utf-8"),
        },
        virtual_time_budget_ms=10000,
    )
    out = _extract_pre_json(dom, "r5-results")
    c = out["checks"]
    assert c["dprClamped"] is True
    assert c["postFxActive"] is True, f"Dual-Kawase PostFX not active: {c}"
    assert c["postFxGlError"] == 0, f"PostFX WebGL error: {c}"
    assert c["arClearAlphaZero"] is True, f"AR background alpha leaked: {c}"
    assert c["hdriFileMap"] is True
    assert c["hdriLoaded"] is True, f"Bundled HDRI failed to load: {c}"
    assert c["smoothNormalsBuilt"] is True
    assert c["miyukiScopeTrue"] is True and c["miyukiScopeFalse"] is True
    assert c["contactShadowVisibleInStudio"] is True and c["contactShadowHiddenInAr"] is True
    assert c["authoredStagesLoaded"] is True, f"Authored Draco+KTX2 stages failed: {c}"
    assert c["stagesGlError"] == 0, f"Authored stages WebGL error: {c}"
    assert c["splatCeiling200k"] is True
    assert c["splatNearestFilter"] is True
    assert c["splatWorkerDispatched"] is True and c["splatWorkerCompleted"] is True, f"3DGS Worker failed: {c}"
    assert c["splatWorkerGlError"] == 0, f"3DGS Worker WebGL error: {c}"

    unexpected_csp = [
        v for v in out["cspViolations"]
        if not v.startswith("connect-src:https://appassets.androidplatform.net")
    ]
    assert unexpected_csp == [], f"Unexpected CSP violations in Round 5 WebGL2 test: {unexpected_csp}"
    assert out["pageErrors"] == [], f"Uncaught page errors in Round 5 WebGL2 test: {out['pageErrors']}"


def test_phase3a_interactive_play_and_ar_walk_contracts() -> None:
    """Phase 3A: Verify interactivePlay.js & arWalk.js ES module exports, multi-zone touch classification,
    2-bone analytic IK, toys & handable props, thermal tier degradation, and AR ground-plane clamp & walk convergence."""
    runner_html = """<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <script type="importmap">
    {
      "imports": {
        "three": "./lib/three.module.js",
        "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
        "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
        "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
      }
    }
  </script>
</head>
<body>
  <pre id="p3a-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import { viewerState, boneMap, boneInitQuats, boneInitPositions, morphTargetsCurrent } from './src/state.js';
    import { sceneContext } from './src/scene.js';
    import { updateContactShadows, getContactShadowGroup } from './src/contactShadow.js';
    import { createCompanionBridge, PERFORMANCE_TIER_PROFILES } from './src/bridge.js';
    import { restorePostMixerBoneOverrides } from './src/vrmaPlayer.js';
    import { updateProceduralAnimation } from './src/animationLoop.js';
    import {
      AR_WALK_MAX_X,
      AR_WALK_MAX_Z,
      clampArWalkPoint,
      isArDeskTapGesture,
      walkToArPoint,
      cancelArWalk,
      handleArGroundTap,
      updateArWalk,
    } from './src/arWalk.js';
    import {
      VALID_TOUCH_ZONES,
      VALID_TOY_KINDS,
      VALID_PROP_KINDS,
      sanitizeTouchZone,
      sanitizeToyKind,
      sanitizePropKind,
      classifyTouchZone,
      solveTwoBoneArmIkAngles,
      handleInteractiveTouchHit,
      updateInteractivePlay,
      getInteractivePlayDiagnostics,
    } from './src/interactivePlay.js';

    const results = { passed: 0, total: 0, failures: [] };
    function check(name, cond, detail = '') {
      results.total++;
      if (cond) {
        results.passed++;
      } else {
        results.failures.push(`${name}${detail ? ': ' + detail : ''}`);
      }
    }

    try {
      const bridge = createCompanionBridge();
      const touchEvents = [];
      const walkEvents = [];
      window.AndroidBridge = {
        touchZone(payload) { touchEvents.push(JSON.parse(payload)); },
        onArWalkStateChanged(payload) { walkEvents.push(JSON.parse(payload)); },
      };

      // 1. Canonical 9 bridge methods backward compatibility
      const canonical9 = [
        'setExpression', 'setGesture', 'setViseme', 'setSpeaking',
        'setBodyProportions', 'setCameraPreset', 'setEnvironmentPreset',
        'setLookAtTarget', 'setArPassthrough',
      ];
      check('canonical_9_intact', canonical9.every((m) => typeof bridge[m] === 'function'));

      // 2. PERFORMANCE_TIER_PROFILES thermal degradation contract
      check(
        'thermal_nominal_profile',
        PERFORMANCE_TIER_PROFILES.nominal.targetFps === 60 &&
          PERFORMANCE_TIER_PROFILES.nominal.interactiveIkEnabled === true &&
          PERFORMANCE_TIER_PROFILES.nominal.toyTrailScale === 1.0 &&
          PERFORMANCE_TIER_PROFILES.nominal.propShadows === true &&
          PERFORMANCE_TIER_PROFILES.nominal.gestureMirrorAllowed === true
      );
      check(
        'thermal_moderate_profile',
        PERFORMANCE_TIER_PROFILES.moderate.targetFps === 45 &&
          PERFORMANCE_TIER_PROFILES.moderate.interactiveIkEnabled === true &&
          PERFORMANCE_TIER_PROFILES.moderate.toyTrailScale === 0.5 &&
          PERFORMANCE_TIER_PROFILES.moderate.propShadows === true &&
          PERFORMANCE_TIER_PROFILES.moderate.gestureMirrorAllowed === true
      );
      check(
        'thermal_moderate_30_profile',
        PERFORMANCE_TIER_PROFILES.moderate_30.targetFps === 30 &&
          PERFORMANCE_TIER_PROFILES.moderate_30.interactiveIkEnabled === true &&
          PERFORMANCE_TIER_PROFILES.moderate_30.toyTrailScale === 0.0
      );
      check(
        'thermal_severe_profile',
        PERFORMANCE_TIER_PROFILES.severe.targetFps === 30 &&
          PERFORMANCE_TIER_PROFILES.severe.interactiveIkEnabled === false &&
          PERFORMANCE_TIER_PROFILES.severe.toyTrailScale === 0.0 &&
          PERFORMANCE_TIER_PROFILES.severe.propShadows === false &&
          PERFORMANCE_TIER_PROFILES.severe.gestureMirrorAllowed === false
      );

      // 3. Multi-zone touch classification (all 8 zones + bone-based resolution + notifyAndroid('touchZone', {zone}))
      check('touch_zones_count', VALID_TOUCH_ZONES.length === 8);
      check('toy_kinds_count', VALID_TOY_KINDS.length === 4);
      check('prop_kinds_count', VALID_PROP_KINDS.length === 6);

      const mockBones = {
        head: new THREE.Vector3(0, 1.48, 0),
        leftHand: new THREE.Vector3(0.28, 1.02, 0.05),
        rightHand: new THREE.Vector3(-0.28, 1.02, 0.05),
      };
      check('zone_headpat', classifyTouchZone({ x: 0.0, y: 1.59, z: 0.02 }, mockBones) === 'headpat');
      check('zone_hair_ribbon', classifyTouchZone({ x: 0.12, y: 1.52, z: -0.02 }, mockBones) === 'hairRibbon');
      check('zone_nose_boop', classifyTouchZone({ x: 0.0, y: 1.48, z: 0.09 }, mockBones) === 'noseBoop');
      check('zone_cheek_left', classifyTouchZone({ x: 0.06, y: 1.46, z: 0.07 }, mockBones) === 'cheekLeft');
      check('zone_cheek_right', classifyTouchZone({ x: -0.06, y: 1.46, z: 0.07 }, mockBones) === 'cheekRight');
      check('zone_hand_left', classifyTouchZone({ x: 0.27, y: 1.03, z: 0.05 }, mockBones) === 'handLeft');
      check('zone_hand_right', classifyTouchZone({ x: -0.27, y: 1.01, z: 0.06 }, mockBones) === 'handRight');
      check('zone_body_tap', classifyTouchZone({ x: 0.0, y: 1.15, z: 0.08 }, mockBones) === 'bodyTap');

      // Sanitization against XSS/injection
      check('sanitize_zone_xss', sanitizeTouchZone('\\x3cscript>alert(1)\\x3c/script>') === 'bodyTap');
      check('sanitize_toy_xss', sanitizeToyKind('firefly");evil();//') === 'none');
      check('sanitize_prop_xss', sanitizePropKind('teacup");evil();//') === 'none');
      check('sanitize_toy_alias', sanitizeToyKind('paper_plane') === 'paperPlane');
      check('sanitize_prop_alias', sanitizePropKind('UMBRELLA') === 'umbrella');

      // Pointer hit emits notifyAndroid('touchZone', { zone })
      const hitZone = handleInteractiveTouchHit({ x: 0.0, y: 1.58, z: 0.02 });
      check(
        'pointer_hit_emits_touchZone',
        hitZone === 'headpat' && touchEvents.length === 1 && touchEvents[0].zone === 'headpat',
        JSON.stringify(touchEvents)
      );

      // 4. 2-bone analytic IK solver math
      const ikMid = solveTwoBoneArmIkAngles(0.25, 0.25, 0.35);
      check(
        'ik_law_of_cosines_mid',
        Number.isFinite(ikMid.shoulderAngle) &&
          Number.isFinite(ikMid.elbowBend) &&
          ikMid.elbowBend > 0.5 &&
          ikMid.elbowBend < Math.PI
      );
      const ikNan = solveTwoBoneArmIkAngles(Number.NaN, 0.25, Number.POSITIVE_INFINITY);
      check('ik_nan_safe', Number.isFinite(ikNan.shoulderAngle) && Number.isFinite(ikNan.elbowBend));

      // 5. Toys, handable props, thermal degradation, and ASMR/Dance suppression
      const mockScene = new THREE.Scene();
      const mockShadowPlane = new THREE.Mesh(new THREE.PlaneGeometry(3, 3), new THREE.MeshBasicMaterial());
      const prevScene = sceneContext.scene;
      const prevShadow = sceneContext.shadowCatcherPlane;
      sceneContext.scene = mockScene;
      sceneContext.shadowCatcherPlane = mockShadowPlane;

      const rightHandBone = new THREE.Object3D();
      rightHandBone.name = 'rightHand';
      const leftHandBone = new THREE.Object3D();
      leftHandBone.name = 'leftHand';
      boneMap['rightHand'] = rightHandBone;
      boneMap['leftHand'] = leftHandBone;
      const mockRoot = new THREE.Group();
      mockRoot.add(rightHandBone, leftHandBone);
      mockScene.add(mockRoot);
      viewerState.currentModelRoot = mockRoot;

      bridge.setPerformanceTier('nominal');
      bridge.setActiveToy('firefly');
      bridge.updateToyPointer(2.5, -3.0);
      bridge.handProp('teacup');
      updateInteractivePlay(0.016, 0.5);
      const diagNom = getInteractivePlayDiagnostics();
      check(
        'interactive_nominal_active',
        diagNom.activeToy === 'firefly' &&
          diagNom.activeProp === 'teacup' &&
          diagNom.activeTrailBudget === 12 &&
          diagNom.propShadows === true &&
          diagNom.propVisible === true &&
          diagNom.toyVisible === true &&
          diagNom.attachedPropBoneName === 'rightHand' &&
          viewerState.interactivePlay.toyPointerNdcX === 1.0 &&
          viewerState.interactivePlay.toyPointerNdcY === -1.0,
        JSON.stringify(diagNom)
      );

      bridge.setPerformanceTier('moderate');
      check('interactive_moderate_50pct_trails', getInteractivePlayDiagnostics().activeTrailBudget === 6);

      bridge.setPerformanceTier('severe');
      const diagSev = getInteractivePlayDiagnostics();
      check(
        'interactive_severe_degraded',
        diagSev.interactiveIkEnabled === false &&
          diagSev.activeTrailBudget === 0 &&
          diagSev.propShadows === false &&
          diagSev.gestureMirrorAllowed === false,
        JSON.stringify(diagSev)
      );

      // Handable prop switches to leftHand for plushie, and pauses cleanly in AsmrHeadRest
      bridge.setPerformanceTier('nominal');
      bridge.handProp('plushie');
      check('prop_plushie_left_hand', getInteractivePlayDiagnostics().attachedPropBoneName === 'leftHand');
      bridge.setActivity('AsmrHeadRest');
      updateInteractivePlay(0.016, 1.0);
      check('interactive_pauses_in_asmr', getInteractivePlayDiagnostics().propVisible === false && getInteractivePlayDiagnostics().toyVisible === false);
      bridge.setActivity('SeatedIdle');
      bridge.setActiveToy('none');
      bridge.handProp('none');

      // 6. Device tilt + SpringBone gravity bias + phone shake
      const mockJoint = { settings: { gravityDir: new THREE.Vector3(0, -1, 0) }, userData: {} };
      viewerState.currentVRM = { springBoneManager: { joints: [mockJoint] } };
      bridge.setDeviceTilt(5.0, -4.0);
      bridge.triggerPhoneShake(2.0);
      updateInteractivePlay(0.1, 1.2);
      check(
        'device_tilt_clamped_and_biases_springbone',
        viewerState.interactivePlay.deviceTiltGoalX === 1.0 &&
          viewerState.interactivePlay.deviceTiltGoalY === -1.0 &&
          Math.abs(mockJoint.settings.gravityDir.x) > 0.05 &&
          viewerState.interactivePlay.shakeIntensity === 1.0 &&
          viewerState.interactivePlay.shakeTimer > 0,
        JSON.stringify(mockJoint.settings.gravityDir)
      );
      bridge.setDeviceTilt(0, 0);
      viewerState.currentVRM = null;

      // 7. AR Desk tap-to-walk: clamp, disambiguation, convergence at y=0, contact shadow lock, and cancel on Dance/ASMR/exit AR
      const clampedFar = clampArWalkPoint(9.0, -5.0);
      check('ar_walk_clamp_bounds', clampedFar.x === AR_WALK_MAX_X && clampedFar.z === -AR_WALK_MAX_Z);
      const clampedNan = clampArWalkPoint(Number.NaN, Number.POSITIVE_INFINITY);
      check('ar_walk_clamp_nan', clampedNan.x === 0 && clampedNan.z === 0);

      check('ar_tap_disambig_valid', isArDeskTapGesture(5, 110, false) === true);
      check('ar_tap_disambig_drag_reject', isArDeskTapGesture(12, 100, false) === false);
      check('ar_tap_disambig_long_reject', isArDeskTapGesture(3, 220, false) === false);
      check('ar_tap_disambig_pinch_reject', isArDeskTapGesture(2, 80, true) === false);

      // Outside AR mode, walkToArPoint must be rejected
      bridge.setArPassthrough(false);
      check('ar_walk_blocked_outside_ar', bridge.walkToArPoint(0.5, 0.3) === false);

      // Inside AR mode, handleArGroundTap raycasts onto y=0 plane (rejecting above-horizon rays)
      bridge.setArPassthrough(true);
      const prevCam = sceneContext.camera;
      const arCam = new THREE.PerspectiveCamera(40, 9 / 16, 0.05, 30);
      arCam.position.set(0, 1.25, 2.2);
      arCam.lookAt(0, 0.4, 0);
      arCam.updateMatrixWorld(true);
      sceneContext.camera = arCam;
      check('ar_ground_tap_above_horizon_rejected', handleArGroundTap(0.0, 0.95, 2, 80, false) === false);
      check('ar_ground_tap_valid_hits_plane', handleArGroundTap(0.2, -0.35, 3, 95, false) === true && viewerState.arWalk.isWalking === true);
      cancelArWalk(true);
      sceneContext.camera = prevCam;

      // Inside AR mode, walk converges smoothly at y=0 and locks shadowcatcher + contact shadow to XZ
      const started = bridge.walkToArPoint(0.55, -0.35);
      check('ar_walk_started', started === true && viewerState.arWalk.isWalking === true);
      for (let i = 0; i < 90; i++) {
        updateArWalk(0.033);
        updateContactShadows();
      }
      const reachedDist = Math.hypot(mockRoot.position.x - 0.55, mockRoot.position.z - (-0.35));
      check(
        'ar_walk_converged_grounded_with_shadow',
        viewerState.arWalk.isWalking === false &&
          reachedDist <= 0.04 &&
          mockRoot.position.y === 0.0 &&
          Math.abs(mockShadowPlane.position.x - mockRoot.position.x) < 0.01 &&
          Math.abs(mockShadowPlane.position.z - mockRoot.position.z) < 0.01 &&
          Boolean(getContactShadowGroup() && getContactShadowGroup().visible === true) &&
          walkEvents.some((e) => e.state === 'arrived'),
        `dist=${reachedDist}, pos=${JSON.stringify(mockRoot.position)}, shadow=${JSON.stringify(mockShadowPlane.position)}`
      );

      // Exiting AR resets walk & root back to origin cleanly
      bridge.walkToArPoint(-0.4, 0.25);
      check('ar_walk_restarted', viewerState.arWalk.isWalking === true);
      bridge.setArPassthrough(false);
      check(
        'ar_walk_cancels_on_exit_ar',
        viewerState.arWalk.isWalking === false &&
          mockRoot.position.x === 0 &&
          mockRoot.position.z === 0
      );

      // Starting Dance cancels active AR walk
      bridge.setArPassthrough(true);
      bridge.walkToArPoint(0.4, 0.2);
      bridge.setSoloPracticeDance(true);
      check('ar_walk_cancels_on_dance', viewerState.arWalk.isWalking === false);
      bridge.setSoloPracticeDance(false);

      // Entering AsmrHeadRest cancels active AR walk
      bridge.walkToArPoint(0.3, -0.2);
      bridge.setActivity('AsmrHeadRest');
      check('ar_walk_cancels_on_asmr', viewerState.arWalk.isWalking === false);
      bridge.setActivity('SeatedIdle');
      bridge.setArPassthrough(false);

      // 8. Rotated AR classifyTouchZone, non-accumulating AR walk leg bones, forward 2-bone IK reach,
      // post-mixer bone baseline restore across prop switching, and Peace wink expression
      const ikRoot = new THREE.Group();
      const hipsB = new THREE.Object3D(); hipsB.position.set(0, 0.90, 0);
      const lUpperLegB = new THREE.Object3D(); lUpperLegB.position.set(0.08, 0, 0);
      const lLowerLegB = new THREE.Object3D(); lLowerLegB.position.set(0, -0.35, 0);
      const lFootB = new THREE.Object3D(); lFootB.position.set(0, -0.40, 0);
      const lUpperArmB = new THREE.Object3D(); lUpperArmB.position.set(0.14, 0.42, 0);
      const lLowerArmB = new THREE.Object3D(); lLowerArmB.position.set(0, -0.24, 0);
      const lHandB = new THREE.Object3D(); lHandB.position.set(0, -0.22, 0);
      const headB = new THREE.Object3D(); headB.position.set(0, 0.58, 0);
      hipsB.add(lUpperLegB, lUpperArmB, headB);
      lUpperLegB.add(lLowerLegB); lLowerLegB.add(lFootB);
      lUpperArmB.add(lLowerArmB); lLowerArmB.add(lHandB);
      ikRoot.add(hipsB);
      mockScene.add(ikRoot);
      viewerState.currentModelRoot = ikRoot;
      const testBoneEntries = {
        hips: hipsB, leftUpperLeg: lUpperLegB, leftLowerLeg: lLowerLegB, leftFoot: lFootB,
        leftUpperArm: lUpperArmB, leftLowerArm: lLowerArmB, leftHand: lHandB, head: headB,
      };
      for (const [k, b] of Object.entries(testBoneEntries)) {
        boneMap[k] = b;
        boneInitQuats[k] = b.quaternion.clone();
        boneInitPositions[k] = b.position.clone();
      }
      ikRoot.updateMatrixWorld(true);

      // Rotated 90 deg in AR: nose is now along +X in world space (+Z in Miyuki facing space)
      ikRoot.rotation.y = Math.PI * 0.5;
      ikRoot.updateMatrixWorld(true);
      const headWorld = new THREE.Vector3();
      headB.getWorldPosition(headWorld);
      check(
        'rotated_ar_nose_boop_classified',
        classifyTouchZone({ x: headWorld.x + 0.08, y: headWorld.y, z: headWorld.z }, null) === 'noseBoop'
      );
      ikRoot.rotation.y = 0;
      ikRoot.updateMatrixWorld(true);

      // 2-bone IK reaches FORWARD (+Z) toward a firefly in front of Miyuki, never behind her back
      bridge.setPerformanceTier('nominal');
      bridge.setActiveToy('firefly');
      bridge.updateToyPointer(0.35, 0.25);
      updateInteractivePlay(0.033, 1.0);
      ikRoot.updateMatrixWorld(true);
      const wristAfterIk = new THREE.Vector3();
      lHandB.getWorldPosition(wristAfterIk);
      check('ik_reaches_forward_toward_toy', wristAfterIk.z > 0.20, JSON.stringify(wristAfterIk));

      // Post-mixer restore resets arm back to baseline cleanly when toy turns off
      restorePostMixerBoneOverrides();
      bridge.setActiveToy('none');
      ikRoot.updateMatrixWorld(true);
      const wristRestored = new THREE.Vector3();
      lHandB.getWorldPosition(wristRestored);
      check('post_mixer_restore_resets_arm', Math.abs(wristRestored.z) < 0.02, JSON.stringify(wristRestored));

      // AR walk legs stay anatomically bounded across 35 frames and restore cleanly on cancel
      bridge.setArPassthrough(true);
      bridge.walkToArPoint(0.95, 0.45);
      let maxKneeAngle = 0;
      for (let f = 0; f < 35; f++) {
        restorePostMixerBoneOverrides();
        updateArWalk(0.033);
        const ang = 2 * Math.acos(Math.min(1, Math.abs(lLowerLegB.quaternion.w)));
        if (ang > maxKneeAngle) maxKneeAngle = ang;
      }
      check('ar_walk_knee_bounded_no_accumulation', maxKneeAngle > 0.05 && maxKneeAngle < 0.75, String(maxKneeAngle));
      bridge.setArPassthrough(false);
      check('ar_walk_cancel_restores_leg_rest_quat', lLowerLegB.quaternion.angleTo(boneInitQuats.leftLowerLeg) < 1e-4);

      // Peace gesture drives blinkRight wink expression
      let lastBlinkRight = 0;
      viewerState.currentVRM = {
        expressionManager: {
          setValue(k, v) { if (k === 'blinkRight') lastBlinkRight = v; },
        },
        update() {},
      };
      bridge.setExpression('happy');
      bridge.setGesture('Peace', 3.0);
      for (let f = 0; f < 10; f++) {
        updateProceduralAnimation(0.033);
      }
      check('peace_gesture_drives_wink', lastBlinkRight > 0.75, String(lastBlinkRight));
      bridge.setGesture('Idle', 0);
      viewerState.currentVRM = null;

      for (const k of Object.keys(testBoneEntries)) {
        delete boneMap[k];
        delete boneInitQuats[k];
        delete boneInitPositions[k];
      }

      // Cleanup
      delete boneMap['rightHand'];
      delete boneMap['leftHand'];
      viewerState.currentModelRoot = null;
      sceneContext.scene = prevScene;
      sceneContext.shadowCatcherPlane = prevShadow;
    } catch (err) {
      results.total++;
      results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
    }

    document.getElementById('p3a-results').textContent = JSON.stringify(results);
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__p3a_runner.html",
        {"/__p3a_runner.html": runner_html.encode("utf-8")},
    )
    payload = _extract_pre_json(dom, "p3a-results")
    assert payload["failures"] == [], f"Phase 3A V8 ES module checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 30


def test_v8_living_photo_wall_c4_contracts() -> None:
    # Minimal valid 1x1 JPEG data URL (generated deterministically via canvas inside Chrome too)
    runner_html = """<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <script type="importmap">
    {
      "imports": {
        "three": "./lib/three.module.js",
        "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
        "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
        "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
      }
    }
  </script>
</head>
<body>
  <pre id="c4-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import { viewerState } from './src/state.js';
    import { sceneContext } from './src/scene.js';
    import { createCompanionBridge } from './src/bridge.js';
    import {
      MAX_WALL_ART_DATA_URL_CHARS,
      VALID_KEEPSAKE_SLOTS,
      VALID_TEACUP_STYLES,
      isValidWallArtDataUrl,
      normalizeKeepsakeSlot,
      normalizeTeacupStyle,
      registerDeskPhotoWallHooks,
      tryHandleDeskMemorySlotTap,
      updateDeskPhotoWallPulse,
      disposeDeskPhotoWallResources,
      getDeskPhotoWallDiagnostics,
    } from './src/deskPhotoWall.js';

    const results = { passed: 0, total: 0, failures: [] };
    function check(name, cond, detail = '') {
      results.total++;
      if (cond) {
        results.passed++;
      } else {
        results.failures.push(`${name}${detail ? ': ' + detail : ''}`);
      }
    }

    async function run() {
      const tappedSlots = [];
      window.AndroidBridge = {
        onDeskMemorySlotTapped(slotKind) { tappedSlots.push(slotKind); },
      };

      try {
        registerDeskPhotoWallHooks();
        const bridge = createCompanionBridge();

        // 1. Canonical enum normalization & data URL security guards
        check('c4_keepsake_count', VALID_KEEPSAKE_SLOTS.length === 6);
        check('c4_teacup_count', VALID_TEACUP_STYLES.length === 6);
        check('c4_norm_lantern', normalizeKeepsakeSlot('milestone_lantern') === 'MilestoneLantern');
        check('c4_norm_hourglass', normalizeKeepsakeSlot('Memory-Hourglass') === 'MemoryHourglass');
        check('c4_norm_aurora', normalizeTeacupStyle('aurora_glaze') === 'AuroraGlaze');
        check('c4_norm_kintsugi', normalizeTeacupStyle('Kintsugi Gold') === 'KintsugiGold');
        check('c4_reject_js_url', isValidWallArtDataUrl('javascript:alert(1)') === false);
        check('c4_reject_svg_url', isValidWallArtDataUrl('data:image/svg+xml;base64,PHN2Zz4=') === false);
        check('c4_reject_png_url', isValidWallArtDataUrl('data:image/png;base64,AAAA') === false);
        check('c4_reject_oversize', isValidWallArtDataUrl('data:image/jpeg;base64,' + 'A'.repeat(MAX_WALL_ART_DATA_URL_CHARS)) === false);
        check('c4_accept_empty_clear', isValidWallArtDataUrl('') === true);

        // Generate two real 16x9 and 4x6 JPEG data URLs via offscreen canvas
        const c1 = document.createElement('canvas');
        c1.width = 64; c1.height = 36;
        const ctx1 = c1.getContext('2d');
        ctx1.fillStyle = '#38bdf8'; ctx1.fillRect(0, 0, 64, 36);
        const jpegWide = c1.toDataURL('image/jpeg', 0.85);

        const c2 = document.createElement('canvas');
        c2.width = 32; c2.height = 48;
        const ctx2 = c2.getContext('2d');
        ctx2.fillStyle = '#f59e0b'; ctx2.fillRect(0, 0, 32, 48);
        const jpegTall = c2.toDataURL('image/jpeg', 0.85);

        check('c4_accept_valid_jpeg', isValidWallArtDataUrl(jpegWide) === true);

        // 2. Queue wall art/keepsake/teacup BEFORE studioRoomRoot loads -> replays on onStudioRoomLoadedFn
        bridge.setDeskKeepsakeVisual('MilestoneLantern');
        bridge.setDeskTeacupStyle('KintsugiGold');
        check('c4_queue_valid_wall_art', bridge.setDeskWallArtDataUrl(jpegWide) === true);
        check('c4_reject_bad_bridge_wall_art', bridge.setDeskWallArtDataUrl('https://evil.example/a.jpg') === false);

        // Mount mock studio room matching miyuki_studio_room.glb mesh names and coordinates
        const mockRoom = new THREE.Group();
        const origTex = new THREE.DataTexture(new Uint8Array([255, 255, 255, 255]), 1, 1);
        const wallArtMat = new THREE.MeshStandardMaterial({ color: 0xdddddd, map: origTex });
        const wallArt = new THREE.Mesh(new THREE.PlaneGeometry(0.80, 0.70), wallArtMat);
        wallArt.name = 'Room_WallArt';
        wallArt.position.set(1.15, 1.85, -2.395);
        const wallFrame = new THREE.Mesh(new THREE.BoxGeometry(0.90, 0.80, 0.04), new THREE.MeshStandardMaterial());
        wallFrame.name = 'Room_WallFrame';
        wallFrame.position.set(1.15, 1.85, -2.42);
        const teacupMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.25, metalness: 0.05 });
        const teacup = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.04, 0.07, 12), teacupMat);
        teacup.name = 'Room_Teacup';
        teacup.position.set(0.64, 0.80, -1.70);
        mockRoom.add(wallArt, wallFrame, teacup);
        mockRoom.updateMatrixWorld(true);

        const prevRoom = viewerState.studioRoomRoot;
        const prevCam = sceneContext.camera;
        viewerState.studioRoomRoot = mockRoom;
        viewerState.isArPassthrough = false;
        viewerState.currentEnvironmentPreset = 'Studio Dark';
        viewerState.currentActivity = 'SeatedIdle';
        viewerState.groupDance.isActive = false;

        viewerState.onStudioRoomLoadedFn();
        await new Promise((r) => setTimeout(r, 120));

        const diag1 = getDeskPhotoWallDiagnostics();
        check(
          'c4_replay_mounts_keepsake_teacup_and_wall_art',
          diag1.keepsakePresent === true &&
            diag1.pendingKeepsakeSlot === 'MilestoneLantern' &&
            diag1.pendingTeacupStyle === 'KintsugiGold' &&
            Math.abs(diag1.keepsakePosition.y - 0.77) < 1e-4 &&
            diag1.hasRuntimeWallArtTexture === true &&
            wallArtMat.map !== origTex &&
            wallArtMat.map.flipY === true &&
            wallArtMat.map.repeat.x < 0.75 &&
            teacupMat.metalness > 0.4,
          JSON.stringify(diag1)
        );

        // 3. Swap photo -> previous texture disposed; swap keepsake -> previous group disposed; clear -> restores origTex
        bridge.setDeskWallArtDataUrl(jpegTall);
        await new Promise((r) => setTimeout(r, 120));
        const diagSwap = getDeskPhotoWallDiagnostics();
        check(
          'c4_swap_disposes_prior_texture_and_crops_tall',
          diagSwap.wallArtDisposeCount >= 1 && wallArtMat.map.repeat.y < 0.75,
          JSON.stringify(diagSwap)
        );

        bridge.setDeskKeepsakeVisual('MemoryHourglass');
        bridge.setDeskTeacupStyle('AuroraGlaze');
        const diagKeep = getDeskPhotoWallDiagnostics();
        check(
          'c4_keepsake_swap_disposes_and_aurora_applied',
          diagKeep.keepsakeDisposeCount >= 1 &&
            diagKeep.pendingKeepsakeSlot === 'MemoryHourglass' &&
            teacupMat.emissiveIntensity > 0.1,
          JSON.stringify(diagKeep)
        );

        // 4. Severe thermal tier disables keepsake shadows & emissives
        bridge.setPerformanceTier('severe');
        check('c4_severe_zeroes_teacup_emissive', teacupMat.emissiveIntensity === 0.0);
        bridge.setPerformanceTier('nominal');
        check('c4_nominal_restores_teacup_emissive', teacupMat.emissiveIntensity > 0.1);

        // 5. Tap raycasts WallArtFrame & DeskKeepsake, blocked in AsmrHeadRest / AR / GroupDance
        const cam = new THREE.PerspectiveCamera(45, 1.0, 0.05, 30);
        cam.position.set(1.15, 1.85, 0.5);
        cam.lookAt(1.15, 1.85, -2.395);
        cam.updateMatrixWorld(true);
        sceneContext.camera = cam;
        mockRoom.updateMatrixWorld(true);

        const wallHit = tryHandleDeskMemorySlotTap(0.0, 0.0);
        check('c4_tap_wall_art_dispatches', wallHit === 'WallArtFrame' && tappedSlots[tappedSlots.length - 1] === 'WallArtFrame', String(wallHit));

        cam.position.set(0.56, 0.90, -1.20);
        cam.lookAt(0.56, 0.84, -2.04);
        cam.updateMatrixWorld(true);
        const keepsakeHit = tryHandleDeskMemorySlotTap(0.0, 0.0);
        check('c4_tap_keepsake_dispatches', keepsakeHit === 'DeskKeepsake' && tappedSlots[tappedSlots.length - 1] === 'DeskKeepsake', String(keepsakeHit));
        updateDeskPhotoWallPulse(0.05);

        viewerState.currentActivity = 'AsmrHeadRest';
        check('c4_tap_blocked_in_asmr', tryHandleDeskMemorySlotTap(0.0, 0.0) === null);
        viewerState.currentActivity = 'SeatedIdle';

        viewerState.isArPassthrough = true;
        check('c4_tap_blocked_in_ar', tryHandleDeskMemorySlotTap(0.0, 0.0) === null);
        viewerState.isArPassthrough = false;

        viewerState.groupDance.isActive = true;
        check('c4_tap_blocked_in_group_dance', tryHandleDeskMemorySlotTap(0.0, 0.0) === null);
        viewerState.groupDance.isActive = false;

        // 6. Clear wall art restores original map and disposes runtime texture
        bridge.setDeskWallArtDataUrl('');
        const diagClear = getDeskPhotoWallDiagnostics();
        check(
          'c4_clear_restores_original_and_disposes',
          diagClear.hasRuntimeWallArtTexture === false &&
            diagClear.wallArtDisposeCount >= 2 &&
            wallArtMat.map === origTex,
          JSON.stringify(diagClear)
        );

        disposeDeskPhotoWallResources();
        origTex.dispose();
        viewerState.studioRoomRoot = prevRoom;
        sceneContext.camera = prevCam;
      } catch (err) {
        results.total++;
        results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
      }

      document.getElementById('c4-results').textContent = JSON.stringify(results);
    }

    run();
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__c4_runner.html",
        {"/__c4_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "c4-results")
    assert payload["failures"] == [], f"C4 Living Photo-Wall V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 20


def test_v8_u8_arkit52_lipsync_coarticulation_3tier_and_golden_vectors() -> None:
    golden_path = REPO_ROOT / "tests" / "golden" / "u8_arkit52_lipsync_vectors.json"
    golden_json_str = json.dumps(json.loads(golden_path.read_text(encoding="utf-8")))

    runner_html = f"""<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <script type="importmap">
    {{
      "imports": {{
        "three": "./lib/three.module.js",
        "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
        "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
        "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
      }}
    }}
  </script>
</head>
<body>
  <pre id="u8-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import {{ viewerState, morphTargetsCurrent, morphTargetsGoal, skinnedMeshes }} from './src/state.js';
    import {{
      detectArkit52FallbackAvailability,
      applyArkit52FallbackWeights,
    }} from './src/expressions.js';
    import {{
      setSpeechArticulationFrame,
      stepLipSyncCoarticulation,
      applyPostVrmArkitSpeech,
      resetLipSyncCoarticulation,
      isSpeechArticulationActive,
      getCurrentScaledSpeechFrame,
      getSpeechMicroAccents,
      getActiveArkitSpeechWeights,
      scaleSpeechFrameForProfile,
      evaluateAcousticFrameForTest,
    }} from './src/lipSyncCoarticulation.js';
    import {{ createCompanionBridge }} from './src/bridge.js';

    const GOLDEN = {golden_json_str};
    const results = {{ passed: 0, total: 0, failures: [] }};
    function check(name, cond, detail = '') {{
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(`${{name}}${{detail ? ': ' + detail : ''}}`);
    }}

    function makeMockMesh(shapeNames) {{
      const dict = {{}};
      shapeNames.forEach((n, idx) => {{ dict[n] = idx; }});
      return {{
        morphTargetDictionary: dict,
        morphTargetInfluences: new Array(shapeNames.length).fill(0),
        userData: {{}},
      }};
    }}

    try {{
      const bridge = createCompanionBridge();

      // 1. Cross-language acoustic golden vectors parity
      for (const vec of GOLDEN.acousticVectors) {{
        const sr = vec.sampleRate;
        const buf = new Float32Array(512);
        if (vec.kind === 'sine_sum') {{
          for (let i = 0; i < 512; i++) {{
            const t = i / sr;
            let s = 0;
            for (let k = 0; k < vec.freqsHz.length; k++) {{
              s += vec.amps[k] * Math.sin(2 * Math.PI * vec.freqsHz[k] * t);
            }}
            buf[i] = s;
          }}
        }}
        const f = evaluateAcousticFrameForTest(buf, sr, 0, 'neutral');
        if (vec.expectMaxJawOpen !== undefined) check(`gold_${{vec.id}}_max_jaw`, f.jawOpen <= vec.expectMaxJawOpen, String(f.jawOpen));
        if (vec.expectMinJawOpen !== undefined) check(`gold_${{vec.id}}_min_jaw`, f.jawOpen >= vec.expectMinJawOpen, String(f.jawOpen));
        if (vec.expectMaxAa !== undefined) check(`gold_${{vec.id}}_max_aa`, f.aa <= vec.expectMaxAa, String(f.aa));
        if (vec.expectMinAa !== undefined) check(`gold_${{vec.id}}_min_aa`, f.aa >= vec.expectMinAa, String(f.aa));
        if (vec.expectMinMouthPucker !== undefined) check(`gold_${{vec.id}}_min_pucker`, f.mouthPucker >= vec.expectMinMouthPucker, String(f.mouthPucker));
        if (vec.expectMinOuOrOh !== undefined) check(`gold_${{vec.id}}_min_ou_oh`, Math.max(f.ou, f.oh) >= vec.expectMinOuOrOh);
        if (vec.expectMinMouthStretch !== undefined) check(`gold_${{vec.id}}_min_stretch`, f.mouthStretch >= vec.expectMinMouthStretch, String(f.mouthStretch));
        if (vec.expectMinIhOrEe !== undefined) check(`gold_${{vec.id}}_min_ih_ee`, Math.max(f.ih, f.ee) >= vec.expectMinIhOrEe);
      }}

      // 2. Sanitization & rejection of malformed/XSS/oversize/non-numeric inputs
      check('u8_reject_xss', bridge.setSpeechArticulationFrame('{{"jo":0.5,"x":"<script>"}}') === false);
      check('u8_reject_oversize', bridge.setSpeechArticulationFrame('{{' + '"jo":0.5,'.repeat(200) + '"aa":0.5}}') === false);
      check('u8_accept_compact', bridge.setSpeechArticulationFrame('{{"jo":1.8,"mc":0.9}}') === true);
      resetLipSyncCoarticulation();
      bridge.setSpeechArticulationFrame('{{"jo":true,"mc":"0.9"}}');
      check('u8_ignore_non_numeric_values', !isSpeechArticulationActive());

      // 3. Profile scaling: AnimeToon vs SemiRealisticPBR vs ASMR Whisper vs severe thermal tier
      const fullIn = {{ jawOpen: 1, mouthClose: 1, mouthFunnel: 1, mouthPucker: 1, mouthRollLower: 1, mouthRollUpper: 1, mouthPress: 1, mouthStretch: 1, mouthSmile: 1, mouthLowerDown: 1, mouthUpperUp: 1, mouthShrugUpper: 1, tongueOut: 1, browInnerUp: 1, browOuterUp: 1, cheekSquint: 1, breathInhale: 1, syllableStress: 1, audioRms: 1, aa: 1, ih: 1, ou: 1, ee: 1, oh: 1 }};
      const outScale = {{ ...fullIn }};
      const expScale = GOLDEN.profileScalingExpectations;
      scaleSpeechFrameForProfile(fullIn, outScale, 'AnimeToon', false, 'happy', 'nominal');
      check('u8_scale_anime_jaw', outScale.jawOpen <= expScale.animeJawScaleMax, String(outScale.jawOpen));
      scaleSpeechFrameForProfile(fullIn, outScale, 'SemiRealisticPBR', false, 'happy', 'nominal');
      check('u8_scale_pbr_jaw', outScale.jawOpen >= expScale.pbrJawScaleMin, String(outScale.jawOpen));
      scaleSpeechFrameForProfile(fullIn, outScale, 'AnimeToon', true, 'relaxed', 'nominal');
      check('u8_scale_asmr_jaw_brow', outScale.jawOpen <= expScale.asmrWhisperJawScaleMax && outScale.browInnerUp <= expScale.asmrWhisperBrowMax);
      scaleSpeechFrameForProfile(fullIn, outScale, 'AnimeToon', false, 'happy', 'severe');
      check('u8_scale_severe_disables_prosody_keeps_mouth', outScale.browInnerUp === 0 && outScale.cheekSquint === 0 && outScale.jawOpen > 0.7);

      // 4. Tier 1: Pure ARKit-52 mesh
      resetLipSyncCoarticulation();
      skinnedMeshes.length = 0;
      viewerState.currentVRM = null;
      viewerState.resolvedRenderProfile = 'SemiRealisticPBR';
      viewerState.activeEmotion = 'neutral';
      viewerState.performanceTier = 'nominal';
      const pureMesh = makeMockMesh(['jawOpen', 'mouthClose', 'mouthPressLeft', 'mouthPressRight', 'browInnerUp', 'eyeBlinkLeft']);
      skinnedMeshes.push(pureMesh);
      detectArkit52FallbackAvailability();
      check('u8_tier1_detected', viewerState.hasArkit52Fallback === true && viewerState.arkit52MorphCount === 6);

      bridge.setSpeaking(true);
      bridge.setSpeechArticulationFrame('{{"mc":0.88,"mpr":0.76,"jo":0.0}}');
      // Co-emission contract: calling setViseme right after must NOT clobber active U8 bilabial closure!
      bridge.setViseme('aa', 0.90);
      for (let i = 0; i < 8; i++) {{
        stepLipSyncCoarticulation(0.02, false);
        applyArkit52FallbackWeights(isSpeechArticulationActive() ? getActiveArkitSpeechWeights() : null);
      }}
      check('u8_tier1_bilabial_and_no_viseme_clobber',
        pureMesh.morphTargetInfluences[1] > 0.55 && pureMesh.morphTargetInfluences[0] < 0.02,
        JSON.stringify(pureMesh.morphTargetInfluences));

      // 5. Tier 2: Hybrid VRM10 + ARKit-52 mesh (arkit52MorphCount > 0, hasArkit52Fallback === false)
      // Verify VRM-bound emotion smile is preserved while unbound speech mouthLowerDownLeft decays smoothly (no peak-ratchet!)
      resetLipSyncCoarticulation();
      skinnedMeshes.length = 0;
      const hybridMesh = makeMockMesh(['Face.M_F00_000_00_Fcl_MTH_A', 'jawOpen', 'mouthClose', 'browInnerUp', 'mouthSmileLeft', 'mouthLowerDownLeft']);
      viewerState.currentVRM = {{
        expressionManager: {{
          expressions: [
            {{ expressionName: 'happy', binds: [{{ primitives: [hybridMesh], index: 4 }}] }},
          ],
        }},
      }};
      skinnedMeshes.push(hybridMesh);
      detectArkit52FallbackAvailability();
      check('u8_tier2_detected_separate_from_fallback', viewerState.hasArkit52Fallback === false && viewerState.arkit52MorphCount === 5);

      // Simulate VRM happy emotion setting mouthSmileLeft = 0.70 each frame
      bridge.setSpeechArticulationFrame('{{"jo":0.80,"biu":0.36,"mld":0.80,"msm":0.20,"aa":0.92}}');
      for (let i = 0; i < 10; i++) {{
        hybridMesh.morphTargetInfluences[4] = 0.70;
        stepLipSyncCoarticulation(0.02, false);
        applyPostVrmArkitSpeech();
      }}
      const peakLowerDown = hybridMesh.morphTargetInfluences[5];
      check('u8_tier2_no_double_drive_preserves_vrm_smile',
        morphTargetsCurrent.aa === 0 &&
          hybridMesh.morphTargetInfluences[1] > 0.50 &&
          hybridMesh.morphTargetInfluences[3] > 0.20 &&
          Math.abs(hybridMesh.morphTargetInfluences[4] - 0.70) < 0.01 &&
          peakLowerDown > 0.50,
        `vrmAa=${{morphTargetsCurrent.aa}} infl=${{JSON.stringify(hybridMesh.morphTargetInfluences)}}`);

      // Drop mouthLowerDownLeft target to 0.20 -> unbound shape must smoothly decay (no peak-ratchet!)
      bridge.setSpeechArticulationFrame('{{"jo":0.30,"mld":0.20}}');
      for (let i = 0; i < 8; i++) {{
        hybridMesh.morphTargetInfluences[4] = 0.70;
        stepLipSyncCoarticulation(0.02, false);
        applyPostVrmArkitSpeech();
      }}
      check('u8_tier2_unbound_decays_without_ratchet', hybridMesh.morphTargetInfluences[5] < peakLowerDown - 0.15,
        `before=${{peakLowerDown}} after=${{hybridMesh.morphTargetInfluences[5]}}`);

      // Decay back to 0 when speaking stops: unbound jawOpen -> 0, VRM-bound mouthSmileLeft stays 0.70!
      bridge.setSpeaking(false);
      for (let i = 0; i < 40; i++) {{
        hybridMesh.morphTargetInfluences[4] = 0.70;
        stepLipSyncCoarticulation(0.025, false);
        applyPostVrmArkitSpeech();
      }}
      check('u8_tier2_cleans_unbound_and_keeps_vrm_emotion',
        hybridMesh.morphTargetInfluences[1] < 0.01 &&
          Math.abs(hybridMesh.morphTargetInfluences[4] - 0.70) < 0.01 &&
          !isSpeechArticulationActive());
      viewerState.currentVRM = null;

      // 6. Tier 3: Bundled VRM10 (shiba_miyuki.vrm / shiba_miyuki_v2_mobile.vrm) multi-vowel chord + bilabial closure + zero latch
      resetLipSyncCoarticulation();
      skinnedMeshes.length = 0;
      viewerState.resolvedRenderProfile = 'AnimeToon';
      const vrm10Mesh = makeMockMesh(['Face.M_F00_000_00_Fcl_MTH_A', 'Face.M_F00_000_00_Fcl_MTH_O']);
      skinnedMeshes.push(vrm10Mesh);
      detectArkit52FallbackAvailability();
      check('u8_tier3_detected', viewerState.hasArkit52Fallback === false && viewerState.arkit52MorphCount === 0);

      bridge.setSpeaking(true);
      bridge.setSpeechArticulationFrame('{{"jo":0.80,"aa":0.92,"oh":0.22,"biu":0.36}}');
      for (let i = 0; i < 10; i++) stepLipSyncCoarticulation(0.02, false);
      check('u8_tier3_multi_vowel_and_prosody',
        morphTargetsCurrent.aa > 0.50 && morphTargetsCurrent.oh > 0.08 && getSpeechMicroAccents().surprised > 0.05 && getSpeechMicroAccents().surprised <= 0.16);

      // Bilabial snap closes VRM10 mouth rapidly
      bridge.setSpeechArticulationFrame('{{"mc":0.88,"mpr":0.76,"mrl":0.42}}');
      for (let i = 0; i < 6; i++) stepLipSyncCoarticulation(0.02, false);
      check('u8_tier3_bilabial_closure_and_pout', morphTargetsCurrent.aa < 0.12 && getSpeechMicroAccents().curiousPout > 0.05);

      // Expiry / stop clears accents cleanly with zero latching
      bridge.setSpeaking(false);
      for (let i = 0; i < 40; i++) stepLipSyncCoarticulation(0.025, false);
      check('u8_tier3_zero_latch', morphTargetsCurrent.aa === 0 && getSpeechMicroAccents().curiousPout === 0 && getSpeechMicroAccents().surprised === 0);

      resetLipSyncCoarticulation();
      skinnedMeshes.length = 0;
    }} catch (err) {{
      results.total++;
      results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
    }}
    document.getElementById('u8-results').textContent = JSON.stringify(results);
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__u8_runner.html",
        {"/__u8_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "u8-results")
    assert payload["failures"] == [], f"U8 ARKit-52 Lip-Sync V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 25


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


def test_v8_u1_wardrobe20_fabric_studio_modular_layers_and_colliders() -> None:
    golden_path = REPO_ROOT / "tests" / "golden" / "u1_wardrobe_fabric_vectors.json"
    golden_json_str = json.dumps(json.loads(golden_path.read_text(encoding="utf-8")))
    test_glb = _build_minimal_test_accessory_glb()

    runner_html = f"""<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <script type="importmap">
    {{
      "imports": {{
        "three": "./lib/three.module.js",
        "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
        "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
        "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
      }}
    }}
  </script>
</head>
<body>
  <pre id="u1-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import {{ viewerState, boneMap, boneWorldQuats }} from './src/state.js';
    import {{ sceneContext }} from './src/scene.js';
    import {{ applyRenderStyleProfile, detectRenderProfile }} from './src/pbrStyle.js';
    import {{ createCompanionBridge }} from './src/bridge.js';
    import {{
      BUILT_IN_ACCESSORIES,
      FABRIC_PRESETS,
      classifyWardrobeMaterialSlot,
      isNeutralFabricProfile,
      isValidModularAccessoryUrl,
      isSharedWardrobeTexture,
      isModularWardrobeLayerObject,
      registerWardrobeStudioHooks,
      stepWardrobeStudioColliders,
      detachWardrobeStudioFromCurrentAvatar,
      reattachWardrobeStudioToCurrentAvatar,
      getWardrobeStudioDiagnostics,
    }} from './src/wardrobeStudio.js';

    const GOLDEN = {golden_json_str};
    const results = {{ passed: 0, total: 0, failures: [] }};
    function check(name, cond, detail = '') {{
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(`${{name}}${{detail ? ': ' + detail : ''}}`);
    }}

    async function run() {{
      try {{
        registerWardrobeStudioHooks();
        const bridge = createCompanionBridge();

        // 1. Golden vector material classification parity (including _PBR suffix)
        for (const prot of GOLDEN.protectedMaterials) {{
          check(`prot_${{prot}}`, classifyWardrobeMaterialSlot(prot) === 'Protected');
          check(`prot_pbr_${{prot}}`, classifyWardrobeMaterialSlot(prot + '_PBR') === 'Protected');
        }}
        for (const item of GOLDEN.customizableMaterials) {{
          const got = classifyWardrobeMaterialSlot(item.name);
          check(`cust_${{item.name}}`, got === item.role, `expected=${{item.role}} got=${{got}}`);
          const gotPbr = classifyWardrobeMaterialSlot(item.name + '_PBR');
          check(`cust_pbr_${{item.name}}`, gotPbr === item.role, `expected=${{item.role}} got=${{gotPbr}}`);
        }}

        // 2. Presets, sanitization & URL security allowlist
        check('u1_preset_count', Object.keys(FABRIC_PRESETS).length === GOLDEN.fabricPresets.length);
        check('u1_builtin_count', Object.keys(BUILT_IN_ACCESSORIES).length === GOLDEN.builtInAccessories.length);
        check('u1_reject_xss_profile', bridge.setFabricStudioProfile('{{"presetId":"<script>"}}') === false);
        check('u1_reject_ext_url', isValidModularAccessoryUrl('https://evil.example/hat.glb') === false);
        check('u1_reject_traversal_url', isValidModularAccessoryUrl('https://appassets.androidplatform.net/custom-accessories/../evil.glb') === false);
        check('u1_reject_vrm_url', isValidModularAccessoryUrl('https://appassets.androidplatform.net/custom-accessories/avatar.vrm') === false);
        check('u1_accept_android_acc_url', isValidModularAccessoryUrl('https://appassets.androidplatform.net/custom-accessories/hat_1.glb?t=12345') === true);

        // 3. Build mock VRM avatar with protected skin/hair + customizable uniform/trim + SpringBone joints
        sceneContext.scene = new THREE.Scene();
        const avatarRoot = new THREE.Group();
        avatarRoot.name = 'MockMiyukiRoot';
        const headBone = new THREE.Group(); headBone.name = 'J_Bip_C_Head'; headBone.position.set(0, 1.437, 0);
        const neckBone = new THREE.Group(); neckBone.name = 'J_Bip_C_Neck'; neckBone.position.set(0, 1.356, 0);
        const chestBone = new THREE.Group(); chestBone.name = 'J_Bip_C_UpperChest'; chestBone.position.set(0, 1.238, 0);
        avatarRoot.add(headBone, neckBone, chestBone);

        const skinMat = new THREE.MeshPhysicalMaterial({{ name: 'miyuki.face_skin_iris', color: new THREE.Color(0xffe0d0), roughness: 0.48 }});
        skinMat.isMToonMaterial = true;
        skinMat.shadeColorFactor = new THREE.Color(0xe6b8a8);
        const hairMat = new THREE.MeshPhysicalMaterial({{ name: 'miyuki.hair_main', color: new THREE.Color(0x1f2847), roughness: 0.40 }});
        hairMat.isMToonMaterial = true;
        const uniformMat = new THREE.MeshPhysicalMaterial({{
          name: 'miyuki.uniform',
          color: new THREE.Color(0xffffff),
          roughness: 0.72,
          metalness: 0.0,
          sheen: 0.25,
          emissive: new THREE.Color(0x4e525a),
          emissiveIntensity: 0.28,
        }});
        uniformMat.isMToonMaterial = true;
        uniformMat.shadeColorFactor = new THREE.Color(0xd0d8ea);
        const trimMat = new THREE.MeshPhysicalMaterial({{ name: 'miyuki.crest_metallic', color: new THREE.Color(0xf0d080), roughness: 0.30, metalness: 0.65 }});
        trimMat.isMToonMaterial = true;

        const skinMesh = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.1, 0.1), skinMat); skinMesh.name = 'Face';
        const hairMesh = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.1, 0.1), hairMat); hairMesh.name = 'Hair';
        const uniformMesh = new THREE.Mesh(new THREE.BoxGeometry(0.2, 0.2, 0.2), uniformMat); uniformMesh.name = 'Uniform';
        const trimMesh = new THREE.Mesh(new THREE.BoxGeometry(0.05, 0.05, 0.05), trimMat); trimMesh.name = 'Crest';
        avatarRoot.add(skinMesh, hairMesh, uniformMesh, trimMesh);
        sceneContext.scene.add(avatarRoot);
        avatarRoot.updateMatrixWorld(true);

        boneMap.head = headBone; boneMap.neck = neckBone; boneMap.upperChest = chestBone;
        boneWorldQuats.head = new THREE.Quaternion();
        boneWorldQuats.neck = new THREE.Quaternion();
        boneWorldQuats.upperChest = new THREE.Quaternion();

        const skirtJoint = {{ bone: {{ name: 'J_Sec_Skirt_01' }}, child: {{ name: 'J_Sec_Skirt_02' }}, colliderGroups: [] }};
        const hairBackJoint = {{ bone: {{ name: 'J_Sec_HairBack_01' }}, child: {{ name: 'J_Sec_HairBack_02' }}, colliderGroups: [] }};
        const hairBangJoint = {{ bone: {{ name: 'J_Sec_HairBang_01' }}, child: {{ name: 'J_Sec_HairBang_02' }}, colliderGroups: [] }};
        const mockVrm = {{
          scene: avatarRoot,
          meta: {{ metaVersion: '1' }},
          springBoneManager: {{ joints: [skirtJoint, hairBackJoint, hairBangJoint] }},
        }};

        viewerState.currentModelRoot = avatarRoot;
        viewerState.currentVRM = mockVrm;
        viewerState.currentRoomStage = 'Cozy Study Desk';
        viewerState.currentEnvironmentPreset = 'Studio Dark';
        viewerState.isArPassthrough = false;
        viewerState.hasExplicitActivity = true;
        viewerState.currentActivity = 'SeatedIdle';
        viewerState.performanceTier = 'nominal';
        viewerState.propShadows = true;
        reattachWardrobeStudioToCurrentAvatar();

        // 4. Live Fabric Studio in AnimeToon + SemiRealisticPBR lossless round-trip, C-2 no-double-tint, H-1 work-period shade, M-3 sheer tint
        const origSkinHex = skinMat.color.getHex();
        const origHairHex = hairMat.color.getHex();
        const origUniHex = uniformMat.color.getHex();
        const sheerMat = new THREE.MeshPhysicalMaterial({{ name: 'miyuki.sheer_gown', color: new THREE.Color(0xffffff), roughness: 0.45 }});
        sheerMat.isMToonMaterial = true;
        const sheerMesh = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.1, 0.1), sheerMat); sheerMesh.name = 'Sheer';
        avatarRoot.add(sheerMesh);

        check('u1_apply_midnight_velvet', bridge.setFabricStudioProfile(JSON.stringify(FABRIC_PRESETS.MidnightVelvet)) === true);
        check('u1_skin_hair_untouched_anime', skinMat.color.getHex() === origSkinHex && hairMat.color.getHex() === origHairHex);
        check('u1_uniform_tinted_anime', uniformMat.color.getHex() !== origUniHex);
        const singleTintedHex = uniformMat.color.getHex();

        // H-1: Switching Work Period while tinted must NOT clobber tint on shadeColorFactor, and later neutral reset must preserve Sunset shade!
        bridge.setWorkPeriod('Night');
        const nightShadeTinted = uniformMat.shadeColorFactor.getHex();
        bridge.setWorkPeriod('Sunset');
        const sunsetShadeTinted = uniformMat.shadeColorFactor.getHex();
        check('u1_h1_work_period_keeps_fabric_tint', sunsetShadeTinted !== 0xd0d8ea && sunsetShadeTinted !== nightShadeTinted,
          `night=${{nightShadeTinted.toString(16)}} sunset=${{sunsetShadeTinted.toString(16)}}`);

        // C-2: Switch to SemiRealisticPBR while tinted -> MUST NOT double-multiply tint!
        applyRenderStyleProfile('SemiRealisticPBR');
        const pbrUniMat = uniformMesh.material;
        const pbrSkinMat = skinMesh.material;
        check('u1_c2_no_double_tint_in_pbr', pbrUniMat.color.getHex() === singleTintedHex,
          `expected=${{singleTintedHex.toString(16)}} got=${{pbrUniMat.color.getHex().toString(16)}}`);
        check('u1_pbr_weave_shared_texture', isSharedWardrobeTexture(pbrUniMat.bumpMap) === true);
        const sharedWeaveTexRef = pbrUniMat.bumpMap;
        check('u1_pbr_emissive_scaled_with_tint', pbrUniMat.emissive.r < pbrUniMat.emissive.b, `r=${{pbrUniMat.emissive.r}} b=${{pbrUniMat.emissive.b}}`);
        check('u1_pbr_skin_untouched', pbrSkinMat.bumpMap === null && Math.abs(pbrSkinMat.color.r - skinMat.color.r) < 1e-3);

        // M-3: CyberNeon sheer fabric tints toward accentTintHex (#48F0FF cyan), not primaryTintHex (#293954 navy)
        bridge.setFabricStudioProfile(JSON.stringify(FABRIC_PRESETS.CyberNeon));
        const pbrSheerMat = sheerMesh.material;
        check('u1_m3_sheer_uses_accent_tint', pbrSheerMat.color.g > 0.75 && pbrSheerMat.color.b > 0.85,
          `sheerRGB=(${{pbrSheerMat.color.r.toFixed(2)}},${{pbrSheerMat.color.g.toFixed(2)}},${{pbrSheerMat.color.b.toFixed(2)}})`);

        // Severe thermal tier zeroes fabric sheen & detaches weave bump
        bridge.setFabricStudioProfile(JSON.stringify(FABRIC_PRESETS.MidnightVelvet));
        bridge.setPerformanceTier('severe');
        check('u1_severe_clears_sheen_and_weave', pbrUniMat.sheen === 0 && pbrUniMat.bumpMap === null);
        bridge.setPerformanceTier('nominal');
        check('u1_nominal_restores_sheen_and_weave', pbrUniMat.sheen > 0.5 && isSharedWardrobeTexture(pbrUniMat.bumpMap));

        // C-2: Reset to HonorAcademy inside SemiRealisticPBR must restore pure white (no permanent PBR stain!)
        bridge.setFabricStudioProfile('HonorAcademy');
        check('u1_c2_pbr_lossless_reset_no_stain', pbrUniMat.color.getHex() === origUniHex,
          `got=${{pbrUniMat.color.getHex().toString(16)}}`);

        // H-1: Switch back to AnimeToon -> lossless base color + preserves current Sunset work-period shade (not stale Night shade)
        applyRenderStyleProfile('AnimeToon');
        const sunsetNeutralShade = uniformMat.shadeColorFactor.getHex();
        bridge.setWorkPeriod('Night');
        const nightNeutralShade = uniformMat.shadeColorFactor.getHex();
        check('u1_lossless_reset_anime', uniformMat.color.getHex() === origUniHex && getWardrobeStudioDiagnostics().isFabricNeutral === true);
        check('u1_h1_neutral_preserves_live_work_period_shade', sunsetNeutralShade !== nightNeutralShade,
          `sunset=${{sunsetNeutralShade.toString(16)}} night=${{nightNeutralShade.toString(16)}}`);
        // Verify shared weave texture was NOT disposed
        check('u1_shared_weave_undisposed', sharedWeaveTexRef && sharedWeaveTexRef.userData.isSharedWardrobeWeaveTexture === true);

        // 5. All 7 built-in procedural accessories + ASMR obstruction hiding + Auto PBR detection isolation
        check('u1_equip_glasses', bridge.setModularAccessory('Eyewear', 'ScholarGlasses') === true);
        check('u1_equip_beret', bridge.setModularAccessory('Headwear', 'WinterBeret') === true);
        check('u1_equip_scarf', bridge.setModularAccessory('Neckwear', 'SilkScarf') === true);
        check('u1_equip_capelet', bridge.setModularAccessory('Shoulders', 'FrostCapelet') === true);
        check('u1_4_active_layers', getWardrobeStudioDiagnostics().activeLayerCount === 4);
        check('u1_auto_profile_ignores_modular_pbr', detectRenderProfile(null, mockVrm, 'Auto', avatarRoot) === 'AnimeToon');

        // ASMR hides WinterBeret/SilkScarf/FrostCapelet while keeping ScholarGlasses visible
        bridge.setActivity('AsmrHeadRest');
        let glassesVis = null, beretVis = null, scarfVis = null, capeVis = null;
        avatarRoot.traverse((o) => {{
          if (o.name === 'MiyukiModularLayer_Eyewear_ScholarGlasses') glassesVis = o.visible;
          if (o.name === 'MiyukiModularLayer_Headwear_WinterBeret') beretVis = o.visible;
          if (o.name === 'MiyukiModularLayer_Neckwear_SilkScarf') scarfVis = o.visible;
          if (o.name === 'MiyukiModularLayer_Shoulders_FrostCapelet') capeVis = o.visible;
        }});
        check('u1_asmr_obstruction_visibility', glassesVis === true && beretVis === false && scarfVis === false && capeVis === false,
          JSON.stringify({{ glassesVis, beretVis, scarfVis, capeVis }}));
        bridge.setActivity('SeatedIdle');

        // Also test remaining 3 built-ins (StarlightVisor, VelvetRibbonBow, CrystalChoker)
        check('u1_equip_visor', bridge.setModularAccessory('Eyewear', 'StarlightVisor') === true);
        check('u1_equip_bow', bridge.setModularAccessory('Headwear', 'VelvetRibbonBow') === true);
        check('u1_equip_choker', bridge.setModularAccessory('Neckwear', 'CrystalChoker') === true);
        check('u1_swap_disposed_previous', getWardrobeStudioDiagnostics().disposeCount >= 3);

        // 6. Real validated .glb custom accessory load, bounds normalization, async race safety & deterministic disposal
        const glbLoaded = await bridge.setModularAccessory('Headwear', '/__test_accessory.glb');
        check('u1_custom_glb_loaded', glbLoaded === true && getWardrobeStudioDiagnostics().activeSlotIds.Headwear === '/__test_accessory.glb');
        // Async race test: start .glb load then immediately supersede with VelvetRibbonBow -> bow must win and superseded .glb must dispose
        const dispBeforeRace = getWardrobeStudioDiagnostics().disposeCount;
        const racedLoadPromise = bridge.setModularAccessory('Headwear', '/__test_accessory.glb');
        check('u1_supersede_with_bow', bridge.setModularAccessory('Headwear', 'VelvetRibbonBow') === true);
        const racedOk = await racedLoadPromise;
        check('u1_raced_glb_rejected_and_disposed',
          racedOk === false &&
          getWardrobeStudioDiagnostics().activeSlotIds.Headwear === 'VelvetRibbonBow' &&
          getWardrobeStudioDiagnostics().disposeCount >= dispBeforeRace + 2,
          `racedOk=${{racedOk}} slot=${{getWardrobeStudioDiagnostics().activeSlotIds.Headwear}} disp=${{getWardrobeStudioDiagnostics().disposeCount}}`);
        const dispBeforeClear = getWardrobeStudioDiagnostics().disposeCount;
        check('u1_clear_headwear_disposes', bridge.clearModularAccessory('Headwear') === true && getWardrobeStudioDiagnostics().disposeCount === dispBeforeClear + 1);

        // 7. Analytical seated Desk & Chair VRMSpringBoneCollider Capsules & colliderMatrix updates (H-2 cold-start & standing safety)
        viewerState.hasExplicitActivity = false;
        viewerState.currentActionName = 'Idle';
        viewerState.activeGesture = 'Idle';
        stepWardrobeStudioColliders(true);
        check('u1_h2_colliders_parked_on_cold_start_idle', getWardrobeStudioDiagnostics().collidersCurrentlyEngaged === false);

        viewerState.hasExplicitActivity = true;
        viewerState.currentActivity = 'SeatedIdle';
        viewerState.activeGesture = 'Wave';
        stepWardrobeStudioColliders(true);
        check('u1_h2_colliders_parked_during_standing_wave', getWardrobeStudioDiagnostics().collidersCurrentlyEngaged === false);

        viewerState.activeGesture = 'Idle';
        stepWardrobeStudioColliders(true);
        const dSeated = getWardrobeStudioDiagnostics();
        check('u1_colliders_engaged_seated',
          dSeated.collidersCurrentlyEngaged === true &&
          dSeated.colliderCount === 6 &&
          Math.abs(dSeated.deskColliderMatrixY - 0.675) < 1e-4 &&
          Math.abs(dSeated.deskColliderMatrixZ - 0.255) < 1e-4,
          JSON.stringify(dSeated));
        check('u1_chair_forbids_hairbang',
          skirtJoint.colliderGroups.length === 2 &&
          hairBackJoint.colliderGroups.length === 2 &&
          hairBangJoint.colliderGroups.length === 1,
          `skirt=${{skirtJoint.colliderGroups.length}} back=${{hairBackJoint.colliderGroups.length}} bang=${{hairBangJoint.colliderGroups.length}}`);

        // Standing/AR/Toggle-Off parks colliders and updates colliderMatrix via updateWorldMatrix(true, false)
        bridge.setDeskChairCollidersEnabled(false);
        const dDisabled = getWardrobeStudioDiagnostics();
        check('u1_colliders_parked_when_disabled', dDisabled.collidersCurrentlyEngaged === false && dDisabled.deskColliderMatrixY < -10.0, JSON.stringify(dDisabled));
        bridge.setDeskChairCollidersEnabled(true);
        bridge.setArPassthrough(true);
        stepWardrobeStudioColliders(true);
        check('u1_colliders_parked_in_ar', getWardrobeStudioDiagnostics().collidersCurrentlyEngaged === false);
        bridge.setArPassthrough(false);

        // Detach before avatar unload cleans up all layers & collider groups
        detachWardrobeStudioFromCurrentAvatar();
        check('u1_detach_cleans_all',
          getWardrobeStudioDiagnostics().activeLayerCount === 0 &&
          skirtJoint.colliderGroups.length === 0 &&
          hairBackJoint.colliderGroups.length === 0 &&
          hairBangJoint.colliderGroups.length === 0);

        viewerState.currentVRM = null;
        viewerState.currentModelRoot = null;
      }} catch (err) {{
        results.total++;
        results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
      }}
      document.getElementById('u1-results').textContent = JSON.stringify(results);
    }}

    run();
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__u1_runner.html",
        {
            "/__u1_runner.html": runner_html.encode("utf-8"),
            "/__test_accessory.glb": test_glb,
        },
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "u1-results")
    assert payload["failures"] == [], f"U1 Wardrobe 2.0 V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 85


def test_c1_socratic_holo_chalk_board_in_real_v8() -> None:
    """Real headless Chrome V8 verification of C1 Socratic 3D Holo-Chalk Board, thermal disposal, IK & auto-hide."""
    runner_html = f"""<!DOCTYPE html>
<html>
<head>
  <meta charset="utf-8" />
  <script type="importmap">
  {{
    "imports": {{
      "three": "./lib/three.module.js",
      "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
      "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
      "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
    }}
  }}
  </script>
</head>
<body>
  <pre id="c1-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import {{ viewerState }} from './src/state.js';
    import {{ sceneContext }} from './src/scene.js';
    import {{ createCompanionBridge }} from './src/bridge.js';
    import {{
      updateHoloChalkBoard,
      disposeHoloChalkBoard,
      getHoloChalkBoardDiagnostics,
      sanitizeHighlightSide,
      handleHoloChalkContextLost,
      handleHoloChalkContextRestored,
    }} from './src/holoChalkBoard.js';

    const results = {{ passed: 0, total: 0, failures: [] }};
    function check(name, cond, detail = '') {{
      results.total++;
      if (cond) {{
        results.passed++;
      }} else {{
        results.failures.push(name + (detail ? ': ' + detail : ''));
      }}
    }}

    async function run() {{
      try {{
        sceneContext.scene = new THREE.Scene();
        sceneContext.camera = new THREE.PerspectiveCamera(28, 16 / 9, 0.05, 50);
        sceneContext.camera.position.set(0, 1.24, 1.58);
        sceneContext.camera.lookAt(0, 1.16, 0);

        // Minimal humanoid bone chain for 2-bone right-arm IK reach test
        const root = new THREE.Group();
        const rUpper = new THREE.Object3D();
        rUpper.position.set(-0.16, 1.32, 0.0);
        const rLower = new THREE.Object3D();
        rLower.position.set(-0.24, 0.0, 0.0);
        const rHand = new THREE.Object3D();
        rHand.position.set(-0.22, 0.0, 0.0);
        rUpper.add(rLower);
        rLower.add(rHand);
        root.add(rUpper);
        sceneContext.scene.add(root);
        root.updateMatrixWorld(true);

        const boneMap = {{
          rightUpperArm: rUpper,
          rightLowerArm: rLower,
          rightHand: rHand,
        }};
        viewerState.currentModelRoot = root;
        viewerState.currentVRM = {{
          humanoid: {{
            getNormalizedBoneNode: (n) => boneMap[n] || null,
            resetNormalizedPose() {{}},
            update() {{}},
          }},
        }};
        viewerState.performanceTier = 'nominal';
        viewerState.interactiveIkEnabled = true;

        const bridge = createCompanionBridge();
        const expectedMethods = {json.dumps(EXPECTED_BRIDGE_METHODS)};
        check('c1_bridge_61_methods', expectedMethods.length === 61 && expectedMethods.every((m) => typeof bridge[m] === 'function'));
        check('c1_sanitize_side', sanitizeHighlightSide('PRO') === 'pro' && sanitizeHighlightSide('xss') === 'none');

        // 1. Invalid JSON rejected cleanly
        check('c1_reject_invalid_json', bridge.setHoloChalkBoard('{{bad json') === false);

        // 2. Solo board state attaches directly to sceneContext.scene & uses 512x360 nominal canvas
        const soloPayload = JSON.stringify({{
          topic: 'FSRS Spaced Repetition vs Cramming',
          proSpeaker: 'Miyuki',
          conSpeaker: 'Hana',
          proBullets: ['Retrieving near the forgetting curve multiplies retention.'],
          conBullets: ['Short immersion maps schema fast before exams.'],
          activeCitation: '[Built-In §LearningScience]',
          synthesisLine: 'Map quickly, lock in with FSRS.',
          highlightSide: 'pro',
          highlightBulletIndex: 0,
          statusBadge: 'ROUND 1/3',
          proAccentHex: '#5CD6F2',
          conAccentHex: '#34D399',
          isDuoLayout: false,
        }});
        check('c1_solo_visible', bridge.setHoloChalkBoard(soloPayload) === true);
        const boardObj = sceneContext.scene.getObjectByName('HoloChalkBoardRoot');
        check('c1_attached_to_scene_root', Boolean(boardObj) && boardObj.parent === sceneContext.scene && boardObj.visible === true);

        const dSolo = getHoloChalkBoardDiagnostics();
        check('c1_solo_nominal_canvas_512x360', dSolo.canvasWidth === 512 && dSolo.canvasHeight === 360, JSON.stringify(dSolo));
        check('c1_solo_position', Math.abs(dSolo.boardPosition.x - (-0.42)) < 0.01 && Math.abs(dSolo.boardPosition.y - 1.28) < 0.02, JSON.stringify(dSolo.boardPosition));
        check('c1_solo_highlight_pro', dSolo.highlightSide === 'pro' && dSolo.isEffectivelyVisible === true);

        // 3. Pointing IK engages right arm under nominal tier & forwards 3rd durationSec param (M-3)
        check('c1_point_starts', bridge.pointAtHoloChalk('pro', 0, 5.5) === true);
        check('c1_m3_duration_forwarded', Math.abs(getHoloChalkBoardDiagnostics().pointTimerSec - 5.5) < 0.05);
        for (let i = 0; i < 6; i++) updateHoloChalkBoard(0.05, i * 0.05);
        const dPoint = getHoloChalkBoardDiagnostics();
        check('c1_point_ik_blends_in', dPoint.pointBlend > 0.25 && dPoint.pointSide === 'pro', JSON.stringify(dPoint));

        // H-7: Active right-hand prop (teacup) suppresses pointing IK cleanly
        viewerState.interactivePlay = {{ activeProp: 'teacup', activeToy: 'none', activeTouchZone: '' }};
        updateHoloChalkBoard(0.05, 0.4);
        check('c1_h7_prop_yields_pointing_ik', getHoloChalkBoardDiagnostics().pointBlend === 0);
        viewerState.interactivePlay = {{ activeProp: 'none', activeToy: 'none', activeTouchZone: '' }};

        // 4. Severe thermal tier downscales CanvasTexture to 256x180, disposes prior texture, and disables pointing IK
        const dispBeforeSevere = dPoint.textureDisposeCount;
        bridge.setPerformanceTier('severe');
        const dSevere = getHoloChalkBoardDiagnostics();
        check('c1_severe_canvas_256x180_disposed',
          dSevere.canvasWidth === 256 &&
          dSevere.canvasHeight === 180 &&
          dSevere.textureDisposeCount === dispBeforeSevere + 1 &&
          dSevere.pointBlend === 0,
          JSON.stringify(dSevere));

        // Returning to nominal restores 512x360 and deterministically disposes 256x180 texture
        bridge.setPerformanceTier('nominal');
        const dNominalAgain = getHoloChalkBoardDiagnostics();
        check('c1_nominal_restores_512x360_disposed',
          dNominalAgain.canvasWidth === 512 &&
          dNominalAgain.canvasHeight === 360 &&
          dNominalAgain.textureDisposeCount === dispBeforeSevere + 2,
          JSON.stringify(dNominalAgain));

        // 5. Duo layout coordinates
        const duoPayload = JSON.stringify({{
          topic: 'Stylized Cel vs PBR',
          proSpeaker: 'Miyuki',
          conSpeaker: 'Prof. Aria',
          proBullets: ['Cel ramps preserve crisp readability.'],
          conBullets: ['PBR adds tactile cloth sheen.'],
          highlightSide: 'con',
          isDuoLayout: true,
        }});
        check('c1_duo_visible', bridge.setHoloChalkBoard(duoPayload) === true);
        const dDuo = getHoloChalkBoardDiagnostics();
        check('c1_duo_position', dDuo.isDuoLayout === true && Math.abs(dDuo.boardPosition.x) < 0.01 && Math.abs(dDuo.boardPosition.y - 1.62) < 0.02, JSON.stringify(dDuo));

        // 6. Synchronous auto-hide during AR Desk Mode, ASMR HeadRest, Group Dance, and Solo Dance (H-8, M-4)
        bridge.setEnvironmentPreset('AR Desk Mode');
        check('c1_h8_sync_hidden_in_ar_preset', getHoloChalkBoardDiagnostics().isEffectivelyVisible === false && boardObj.visible === false);
        bridge.setEnvironmentPreset('Studio Dark');
        check('c1_h8_sync_restored_after_ar_preset', getHoloChalkBoardDiagnostics().isEffectivelyVisible === true && boardObj.visible === true);

        bridge.setArPassthrough(true);
        check('c1_hidden_in_ar', getHoloChalkBoardDiagnostics().isEffectivelyVisible === false && boardObj.visible === false);
        bridge.setArPassthrough(false);
        check('c1_restored_after_ar', getHoloChalkBoardDiagnostics().isEffectivelyVisible === true && boardObj.visible === true);

        bridge.setActivity('AsmrHeadRest');
        check('c1_hidden_in_asmr', getHoloChalkBoardDiagnostics().isEffectivelyVisible === false && boardObj.visible === false);
        bridge.setActivity('SeatedIdle');
        check('c1_restored_after_asmr', getHoloChalkBoardDiagnostics().isEffectivelyVisible === true && boardObj.visible === true);

        viewerState.groupDance.isActive = true;
        updateHoloChalkBoard(0.016, 1.35);
        check('c1_m4_hidden_in_group_dance_even_duo', getHoloChalkBoardDiagnostics().isEffectivelyVisible === false && boardObj.visible === false);
        viewerState.groupDance.isActive = false;
        updateHoloChalkBoard(0.016, 1.38);
        check('c1_m4_restored_after_group_dance', getHoloChalkBoardDiagnostics().isEffectivelyVisible === true && boardObj.visible === true);

        bridge.setSoloPracticeDance(true);
        check('c1_hidden_in_dance', getHoloChalkBoardDiagnostics().isEffectivelyVisible === false && boardObj.visible === false);
        bridge.setSoloPracticeDance(false);
        check('c1_restored_after_dance', getHoloChalkBoardDiagnostics().isEffectivelyVisible === true);

        // H-9: WebGL context lost & restored disposes stale texture and recreates cleanly
        const dispBeforeLoss = getHoloChalkBoardDiagnostics().textureDisposeCount;
        handleHoloChalkContextLost();
        check('c1_h9_context_lost_disposes', getHoloChalkBoardDiagnostics().textureDisposeCount === dispBeforeLoss + 1);
        handleHoloChalkContextRestored();
        check('c1_h9_context_restored_visible', getHoloChalkBoardDiagnostics().isEffectivelyVisible === true);

        // 7. clearHoloChalkBoard & disposeHoloChalkBoard
        bridge.clearHoloChalkBoard();
        check('c1_clear_hides_board', getHoloChalkBoardDiagnostics().isRequestedVisible === false && boardObj.visible === false);

        const dispBeforeDispose = getHoloChalkBoardDiagnostics().textureDisposeCount;
        disposeHoloChalkBoard();
        check('c1_dispose_cleans_scene_and_texture',
          sceneContext.scene.getObjectByName('HoloChalkBoardRoot') === undefined &&
          getHoloChalkBoardDiagnostics().textureDisposeCount === dispBeforeDispose + 1);

        viewerState.currentVRM = null;
        viewerState.currentModelRoot = null;
      }} catch (err) {{
        results.total++;
        results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
      }}
      document.getElementById('c1-results').textContent = JSON.stringify(results);
    }}

    run();
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__c1_runner.html",
        {"/__c1_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "c1-results")
    assert payload["failures"] == [], f"C1 Socratic Holo-Chalk Board V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 18


def test_u5_live_pose_mirror_30_fingers_arkit52_and_u8_speech_arbiter_v8():
    """Real headless Chrome V8 verification of U5 livePoseMirror.js (47 bones, 52 ARKit, U8 arbitration, reset, XSS/size guards)."""
    runner_html = """<!DOCTYPE html>
<html>
<head>
  <meta charset="utf-8" />
  <script type="importmap">
  {
    "imports": {
      "three": "./lib/three.module.js",
      "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
      "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
      "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
    }
  }
  </script>
</head>
<body>
  <pre id="u5-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import { createCompanionBridge } from './src/bridge.js';
    import { viewerState, boneMap, boneInitQuats, skinnedMeshes, morphTargetsCurrent } from './src/state.js';
    import { ARKIT52_CANONICAL_NAMES, detectArkit52FallbackAvailability } from './src/expressions.js';
    import { getLivePoseTelemetry, LIVE_POSE_BONE_ALIASES } from './src/livePoseMirror.js';
    import { updateProceduralAnimation } from './src/animationLoop.js';

    const results = { passed: 0, total: 0, failures: [] };
    function check(name, cond, detail = '') {
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(`${name}: ${detail}`);
    }

    async function run() {
      try {
        const bridge = createCompanionBridge();

        // Build mock VRM humanoid with all 47 bones (17 body + 30 fingers) + ARKit-52 mesh
        const normNodes = {};
        const vrmBoneNames = [...new Set(Object.values(LIVE_POSE_BONE_ALIASES))];
        for (const bn of vrmBoneNames) {
          const n = new THREE.Object3D();
          n.name = bn;
          normNodes[bn] = n;
          boneMap[bn] = n;
          boneInitQuats[bn] = new THREE.Quaternion();
        }
        const mockVrm = {
          meta: { metaVersion: '1' },
          humanoid: {
            autoUpdateHumanBones: false,
            resetNormalizedPose() {
              for (const n of Object.values(normNodes)) {
                n.quaternion.identity();
                n.position.set(0, 0, 0);
              }
            },
            getNormalizedBoneNode(name) { return normNodes[name] || null; },
            update() {},
          },
          expressionManager: {
            expressions: [{ expressionName: 'happy' }, { expressionName: 'aa' }, { expressionName: 'blink' }],
            values: {},
            setValue(k, v) { this.values[k] = v; },
          },
          update() {},
        };
        const morphDict = {};
        const morphInfl = [];
        ARKIT52_CANONICAL_NAMES.forEach((name, idx) => {
          morphDict[name] = idx;
          morphInfl.push(0.0);
        });
        const mockMesh = {
          isSkinnedMesh: true,
          morphTargetDictionary: morphDict,
          morphTargetInfluences: morphInfl,
          userData: {},
        };
        viewerState.currentModelRoot = new THREE.Group();
        viewerState.currentVRM = mockVrm;
        viewerState.vrmaHipsRestNormPos = new THREE.Vector3(0, 0.94, 0);
        skinnedMeshes.length = 0;
        skinnedMeshes.push(mockMesh);
        detectArkit52FallbackAvailability();
        check('u5_arkit52_detected', viewerState.arkit52MorphCount === 52, String(viewerState.arkit52MorphCount));

        // 1. Reject oversized >16 KB and XSS <script> payloads
        check('u5_reject_xss', bridge.setLivePoseFrame('{"bones":{"<script>":[0,0,0,1]}}') === false);
        check('u5_reject_oversized', bridge.setLivePoseFrame(' '.repeat(17000)) === false);

        // 2. Apply full 47-bone (17 body + 30 fingers) + 52 ARKit frame
        const bones47 = {
          Hips: [0, 0, 0, 1], Spine: [0, 0, 0, 1], Chest: [0, 0, 0, 1], Neck: [0, 0, 0, 1], Head: [0, 0.08, 0, 0.9968],
          LeftUpperArm: [0, 0, -0.3827, 0.9239], LeftLowerArm: [0, 0, 0, 1], LeftHand: [0, 0, 0, 1],
          RightUpperArm: [0, 0, 0.3827, 0.9239], RightLowerArm: [0, 0, 0, 1], RightHand: [0, 0, 0, 1],
          LeftUpperLeg: [0, 0, 0, 1], LeftLowerLeg: [0, 0, 0, 1], LeftFoot: [0, 0, 0, 1],
          RightUpperLeg: [0, 0, 0, 1], RightLowerLeg: [0, 0, 0, 1], RightFoot: [0, 0, 0, 1],
          LeftThumbProximal: [0, 0, 0.2588, 0.9659], LeftThumbIntermediate: [0, 0, 0.2588, 0.9659], LeftThumbDistal: [0, 0, 0.2588, 0.9659],
          LeftIndexProximal: [0, 0, 0.2588, 0.9659], LeftIndexIntermediate: [0, 0, 0.2588, 0.9659], LeftIndexDistal: [0, 0, 0.2588, 0.9659],
          LeftMiddleProximal: [0, 0, 0.2588, 0.9659], LeftMiddleIntermediate: [0, 0, 0.2588, 0.9659], LeftMiddleDistal: [0, 0, 0.2588, 0.9659],
          LeftRingProximal: [0, 0, 0.5, 0.866], LeftRingIntermediate: [0, 0, 0.5, 0.866], LeftRingDistal: [0, 0, 0.5, 0.866],
          LeftLittleProximal: [0, 0, 0.5, 0.866], LeftLittleIntermediate: [0, 0, 0.5, 0.866], LeftLittleDistal: [0, 0, 0.5, 0.866],
          RightThumbProximal: [0, 0, -0.2588, 0.9659], RightThumbIntermediate: [0, 0, -0.2588, 0.9659], RightThumbDistal: [0, 0, -0.2588, 0.9659],
          RightIndexProximal: [0, 0, -0.5, 0.866], RightIndexIntermediate: [0, 0, -0.5, 0.866], RightIndexDistal: [0, 0, -0.5, 0.866],
          RightMiddleProximal: [0, 0, -0.2588, 0.9659], RightMiddleIntermediate: [0, 0, -0.2588, 0.9659], RightMiddleDistal: [0, 0, -0.2588, 0.9659],
          RightRingProximal: [0, 0, -0.6, 0.8], RightRingIntermediate: [0, 0, -0.6, 0.8], RightRingDistal: [0, 0, -0.6, 0.8],
          RightLittleProximal: [0, 0, -0.6, 0.8], RightLittleIntermediate: [0, 0, -0.6, 0.8], RightLittleDistal: [0, 0, -0.6, 0.8],
        };
        const arkit = Object.fromEntries(ARKIT52_CANONICAL_NAMES.map((n) => [n, 0.0]));
        arkit.eyeBlinkLeft = 0.92;
        arkit.jawOpen = 0.12;
        arkit.mouthSmileRight = 0.82;
        const ok = bridge.setLivePoseFrame(JSON.stringify({
          type: 'live_pose', schemaVersion: 2, hipsOffset: [0.04, 0, 0], bones: bones47, arkit52: arkit
        }));
        check('u5_accept_47_bones_52_arkit', ok === true);
        const tel = getLivePoseTelemetry();
        check('u5_47_bones_30_fingers_counted', tel.boneCount === 47 && tel.fingerBoneCount === 30 && tel.hasArkit52 === true, JSON.stringify(tel));

        bridge.setDanceMirror(false);
        updateProceduralAnimation(0.016);
        check('u5_finger_bone_applied', Math.abs(normNodes.rightIndexProximal.quaternion.z + 0.5) < 0.02, String(normNodes.rightIndexProximal.quaternion.z));
        check('u5_arkit_eye_blink_applied', morphInfl[morphDict.eyeBlinkLeft] > 0.88, String(morphInfl[morphDict.eyeBlinkLeft]));
        check('u5_arkit_smile_applied', morphInfl[morphDict.mouthSmileRight] > 0.78, String(morphInfl[morphDict.mouthSmileRight]));

        // 3. Mirror mode swaps rightIndex -> leftIndex and eyeBlinkLeft -> eyeBlinkRight
        bridge.setDanceMirror(true);
        updateProceduralAnimation(0.016);
        check('u5_mirror_swaps_finger', Math.abs(normNodes.leftIndexProximal.quaternion.z - 0.5) < 0.02, String(normNodes.leftIndexProximal.quaternion.z));
        check('u5_mirror_swaps_arkit_blink', morphInfl[morphDict.eyeBlinkRight] > 0.88 && morphInfl[morphDict.eyeBlinkLeft] < 0.05);

        // 4. U5 <-> U8 Speech Arbitration: live speech owns jawOpen while webcam keeps eyeBlinkRight intact
        bridge.setSpeaking(true);
        bridge.setSpeechArticulationFrame(JSON.stringify({ jo: 0.92, aa: 0.88 }));
        for (let i = 0; i < 10; i++) updateProceduralAnimation(0.02);
        check('u5_u8_speech_owns_jaw', morphInfl[morphDict.jawOpen] > 0.50, String(morphInfl[morphDict.jawOpen]));
        check('u5_u8_webcam_keeps_blink', morphInfl[morphDict.eyeBlinkRight] > 0.85, String(morphInfl[morphDict.eyeBlinkRight]));
        bridge.setSpeaking(false);

        // 5. Omitting finger bones resets fingers cleanly (no sticky fingers)
        bridge.setDanceMirror(false);
        bridge.setLivePoseFrame(JSON.stringify({ bones: { Hips: [0, 0, 0, 1] }, arkit52: { eyeBlinkLeft: 0.0 } }));
        updateProceduralAnimation(0.016);
        check('u5_omitted_fingers_reset', Math.abs(normNodes.rightIndexProximal.quaternion.z) < 0.001, String(normNodes.rightIndexProximal.quaternion.z));

        // 6. Severe thermal tier clears live pose mirror immediately
        bridge.setLivePoseFrame(JSON.stringify({ bones: bones47, arkit52: arkit }));
        bridge.setPerformanceTier('severe');
        check('u5_severe_thermal_clears_live_pose', getLivePoseTelemetry().active === false);
        check('u5_severe_thermal_blocks_new_frames', bridge.setLivePoseFrame(JSON.stringify({ bones: bones47 })) === false);
        bridge.setPerformanceTier('nominal');

        // 7. clearLivePose resets all bones & zeroed ARKit shapes
        bridge.setLivePoseFrame(JSON.stringify({ bones: bones47, arkit52: arkit }));
        updateProceduralAnimation(0.016);
        bridge.clearLivePose();
        check('u5_clear_resets_state_and_morphs',
          getLivePoseTelemetry().active === false &&
          morphInfl[morphDict.eyeBlinkLeft] === 0 &&
          Math.abs(normNodes.rightIndexProximal.quaternion.z) < 0.001);

        viewerState.currentVRM = null;
        viewerState.currentModelRoot = null;
        skinnedMeshes.length = 0;
      } catch (err) {
        results.total++;
        results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
      }
      document.getElementById('u5-results').textContent = JSON.stringify(results);
    }

    run();
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__u5_runner.html",
        {"/__u5_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "u5-results")
    assert payload["failures"] == [], f"U5 Live Pose Mirror V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 14


def test_f8_longevity_stride_and_eco_tiers_v8():
    """F8 Longevity Engine V8 test: verifies springBoneStride, splatSortStride, and shouldRunStridedTask."""
    runner_html = """<!doctype html>
<html>
<head>
  <meta charset="utf-8">
  <script type="importmap">
    {
      "imports": {
        "three": "./lib/three.module.js",
        "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
        "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
        "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
      }
    }
  </script>
</head>
<body>
  <pre id="f8-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import { viewerState } from './src/state.js';
    import { createCompanionBridge, PERFORMANCE_TIER_PROFILES } from './src/bridge.js';
    import { shouldRunStridedTask, updateProceduralAnimation } from './src/animationLoop.js';

    const results = { passed: 0, total: 0, failures: [] };
    function check(name, cond, detail = '') {
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(`${name}${detail ? ': ' + detail : ''}`);
    }

    try {
      const bridge = createCompanionBridge();

      // 1. Verify PERFORMANCE_TIER_PROFILES stride metadata matches f8_longevity_engine_vectors.json
      check('f8_nominal_strides',
        PERFORMANCE_TIER_PROFILES.nominal.springBoneStride === 1 &&
        PERFORMANCE_TIER_PROFILES.nominal.splatSortStride === 1);
      check('f8_moderate_strides',
        PERFORMANCE_TIER_PROFILES.moderate.springBoneStride === 1 &&
        PERFORMANCE_TIER_PROFILES.moderate.splatSortStride === 2);
      check('f8_moderate30_strides',
        PERFORMANCE_TIER_PROFILES.moderate_30.springBoneStride === 2 &&
        PERFORMANCE_TIER_PROFILES.moderate_30.splatSortStride === 2);
      check('f8_severe_strides',
        PERFORMANCE_TIER_PROFILES.severe.springBoneStride === 2 &&
        PERFORMANCE_TIER_PROFILES.severe.splatSortStride === 3);

      // 2. Verify setPerformanceTier propagates strides cleanly
      bridge.setPerformanceTier('moderate_30');
      check('f8_set_tier_moderate30', viewerState.springBoneStride === 2 && viewerState.splatSortStride === 2);
      bridge.setPerformanceTier('severe');
      check('f8_set_tier_severe', viewerState.springBoneStride === 2 && viewerState.splatSortStride === 3);
      bridge.setPerformanceTier('nominal');
      check('f8_set_tier_nominal', viewerState.springBoneStride === 1 && viewerState.splatSortStride === 1);

      // 3. Verify shouldRunStridedTask cadence math
      check('f8_stride_1_every_frame', shouldRunStridedTask(0, 1) && shouldRunStridedTask(1, 1) && shouldRunStridedTask(5, 1));
      check('f8_stride_2_alternates', shouldRunStridedTask(0, 2) && !shouldRunStridedTask(1, 2) && shouldRunStridedTask(2, 2));
      check('f8_stride_3_every_third', shouldRunStridedTask(0, 3) && !shouldRunStridedTask(1, 3) && !shouldRunStridedTask(2, 3) && shouldRunStridedTask(3, 3));

      // 4. Verify canonical VRM 1.0 order every frame while ONLY springBoneManager.update is strided (clamped <= 0.067s)
      let fullUpdateCount = 0;
      let springBoneCalls = 0;
      let lastSpringBoneDt = 0;
      let lookAtDtSum = 0;
      let constraintCalls = 0;
      let materialCalls = 0;
      const frameOrder = [];
      const stubVrm = {
        humanoid: { update() { frameOrder.push('humanoid'); } },
        lookAt: { update(d) { frameOrder.push('lookAt'); lookAtDtSum += d; } },
        expressionManager: { setValue() {}, update() { frameOrder.push('expression'); } },
        nodeConstraintManager: { update() { frameOrder.push('constraint'); constraintCalls++; } },
        springBoneManager: { update(d) { frameOrder.push('springBone'); springBoneCalls++; lastSpringBoneDt = d; } },
        materials: [{ update() { frameOrder.push('material'); materialCalls++; } }],
        update() { fullUpdateCount++; }
      };
      viewerState.currentModelRoot = new THREE.Group();
      viewerState.currentVRM = stubVrm;
      bridge.setPerformanceTier('moderate_30');
      viewerState.hasExplicitActivity = false;
      viewerState.currentActionName = 'Idle';
      updateProceduralAnimation(0.016);
      updateProceduralAnimation(0.016);
      check('f8_moderate30_strides_only_springbones',
        fullUpdateCount === 0 && springBoneCalls === 1 && constraintCalls === 2 && materialCalls === 2,
        `full=${fullUpdateCount}, sb=${springBoneCalls}, constraint=${constraintCalls}, mat=${materialCalls}`);
      check('f8_moderate30_no_double_stepped_lookAt',
        Math.abs(lookAtDtSum - 0.032) < 1e-4 && Math.abs(lastSpringBoneDt - 0.032) < 1e-4,
        `lookAtSum=${lookAtDtSum}, sbDt=${lastSpringBoneDt}`);
      check('f8_canonical_vrm_order_preserved',
        frameOrder.slice(0, 5).join(',') === 'humanoid,lookAt,expression,constraint,material' &&
        frameOrder.slice(5, 11).join(',') === 'humanoid,lookAt,expression,constraint,springBone,material',
        frameOrder.join(','));

      // Hitch safety: SpringBone accumulated dt clamps to <= 0.067s
      springBoneCalls = 0;
      lastSpringBoneDt = 0;
      updateProceduralAnimation(0.05);
      updateProceduralAnimation(0.05);
      check('f8_springbone_accum_dt_clamped', springBoneCalls === 1 && lastSpringBoneDt <= 0.0671, String(lastSpringBoneDt));

      // During Option 1 AsmrHeadRest, never stride SpringBones (calls full VRM.update every frame)
      fullUpdateCount = 0;
      viewerState.hasExplicitActivity = true;
      viewerState.currentActivity = 'AsmrHeadRest';
      updateProceduralAnimation(0.016);
      updateProceduralAnimation(0.016);
      check('f8_asmr_preserves_full_update', fullUpdateCount === 2, `full=${fullUpdateCount}`);

      bridge.setPerformanceTier('nominal');
      viewerState.currentVRM = null;
      viewerState.currentModelRoot = null;
    } catch (err) {
      results.total++;
      results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
    }
    document.getElementById('f8-results').textContent = JSON.stringify(results);
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__f8_runner.html",
        {"/__f8_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "f8-results")
    assert payload["failures"] == [], f"F8 Longevity Engine V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 12


def test_u3_spz_sh3_khr_glb_and_depth_occlusion_v8() -> None:
    """Real Chromium V8 + SwiftShader WebGL2 verification for Roadmap #8 (U3):
    48B SH3 packing/eval parity, SPZ v3 SH3 + flags decode, KHR_gaussian_splatting GLB
    (raw + spz_2 + security rejections), NearestFilter SH3 texture, live WebGL2 SH3
    color shift, foreground opaque mesh depth occlusion, and CompanionBridge == 61 lock.
    """
    golden_path = REPO_ROOT / "tests" / "golden" / "u3_gsplat_sh3_spz_glb_vectors.json"
    assert golden_path.is_file()
    golden_json = golden_path.read_text(encoding="utf-8")

    runner_html = f"""<!DOCTYPE html>
<html>
<head>
  <meta charset="utf-8">
  <script type="importmap">
  {{
    "imports": {{
      "three": "./lib/three.module.js",
      "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
      "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
      "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
    }}
  }}
  </script>
</head>
<body>
  <div id="canvas-container" style="width:128px;height:128px;"></div>
  <div id="vignette-overlay"></div>
  <pre id="u3-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import {{ createCompanionBridge }} from './src/bridge.js';
    import {{ initScene, sceneContext }} from './src/scene.js';
    import {{ viewerState }} from './src/state.js';
    import {{
      packShL3Bytes48,
      evaluateShL3Rgb,
      parseSpzRawBuffer,
      parseGlbGaussianSplatBuffer,
      applySplatData,
      ensureGaussianSplatGroup,
      updateGaussianSplatSort,
      getGaussianSplatDiagnostics,
      setGaussianSplatDepthOcclusion,
    }} from './src/gaussianSplat.js';

    const GOLDEN = {golden_json};
    const results = {{ passed: 0, total: 0, failures: [] }};
    function check(name, cond, detail = '') {{
      results.total++;
      if (cond) {{ results.passed++; }}
      else {{ results.failures.push(name + (detail ? ': ' + detail : '')); }}
    }}

    function b64ToBuf(b64) {{
      const s = atob(b64);
      const u = new Uint8Array(s.length);
      for (let i = 0; i < s.length; i++) u[i] = s.charCodeAt(i);
      return u.buffer;
    }}

    async function gunzipBuf(gzBuf) {{
      const ds = new DecompressionStream('gzip');
      const w = ds.writable.getWriter();
      const writeDone = w.write(new Uint8Array(gzBuf)).then(() => w.close());
      const r = ds.readable.getReader();
      const chunks = [];
      let total = 0;
      while (true) {{
        const {{ done, value }} = await r.read();
        if (done) break;
        chunks.push(value);
        total += value.byteLength;
      }}
      await writeDone;
      const out = new Uint8Array(total);
      let off = 0;
      for (const c of chunks) {{ out.set(c, off); off += c.byteLength; }}
      return out.buffer;
    }}

    (async () => {{
    try {{
      const bridge = createCompanionBridge();
      check('u3_bridge_still_61_methods', Object.keys(bridge).length === 61, String(Object.keys(bridge).length));

      // 1. 48B SH3 packing & eval parity vs golden vector
      const vec = GOLDEN.sh3PackingVector;
      const flat45 = new Float32Array(45);
      for (let k = 0; k < 15; k++) {{
        flat45[k * 3] = vec.coeffs15x3[k][0];
        flat45[k * 3 + 1] = vec.coeffs15x3[k][1];
        flat45[k * 3 + 2] = vec.coeffs15x3[k][2];
      }}
      const packed = packShL3Bytes48(flat45);
      const dv = new DataView(packed.buffer, packed.byteOffset, 48);
      const words = [];
      for (let w = 0; w < 12; w++) words.push(dv.getUint32(w * 4, true));
      check('u3_pack48_exact_12_words',
        JSON.stringify(words) === JSON.stringify(vec.expectedPackedWords12),
        JSON.stringify(words));

      let maxEvalErr = 0;
      for (const item of vec.evalDirections) {{
        const got = evaluateShL3Rgb(vec.dcRgb, packed, item.viewDir, 3);
        for (let c = 0; c < 3; c++) {{
          maxEvalErr = Math.max(maxEvalErr, Math.abs(got[c] - item.rgbDegree3Packed48B[c]));
        }}
      }}
      check('u3_eval_sh3_matches_golden', maxEvalErr < 1e-3, String(maxEvalErr));

      // 2. SPZ v3 SH3 + antialias + descending quat decode
      const rawSpz = await gunzipBuf(b64ToBuf(GOLDEN.fixtures.spzV3Sh3AntialiasBase64));
      const spzParsed = parseSpzRawBuffer(rawSpz);
      check('u3_spz_v3_sh3_parsed',
        spzParsed.count === 2 && spzParsed.shDegree === 3 && spzParsed.antialiased === true &&
        spzParsed.shL3Bytes && spzParsed.shL3Bytes.length === 96,
        JSON.stringify({{ count: spzParsed.count, shDegree: spzParsed.shDegree, aa: spzParsed.antialiased }}));
      const qExp = GOLDEN.fixtures.spzV3ExpectedPt1QuatXYZW;
      const qErr = Math.hypot(
        spzParsed.rotations[4] - qExp[0],
        spzParsed.rotations[5] - qExp[1],
        spzParsed.rotations[6] - qExp[2],
        spzParsed.rotations[7] - qExp[3]
      );
      check('u3_spz_v3_quat_matches', qErr < 0.015, String(qErr));

      // 3. KHR_gaussian_splatting raw SH3 GLB & spz_2 GLB + security rejections
      const glbRaw = await parseGlbGaussianSplatBuffer(b64ToBuf(GOLDEN.fixtures.khrGsplatRawSh3GlbBase64));
      check('u3_glb_raw_sh3_parsed',
        glbRaw.count === 2 && glbRaw.shDegree === 3 && glbRaw.shL3Bytes && glbRaw.shL3Bytes.length === 96);

      const glbSpz2 = await parseGlbGaussianSplatBuffer(b64ToBuf(GOLDEN.fixtures.khrGsplatSpz2GlbBase64));
      check('u3_glb_spz2_sh3_parsed',
        glbSpz2.count === 2 && glbSpz2.shDegree === 3 && glbSpz2.antialiased === true);

      let evilRejected = false;
      try {{
        await parseGlbGaussianSplatBuffer(b64ToBuf(GOLDEN.fixtures.maliciousExternalUriGlbBase64));
      }} catch (_) {{ evilRejected = true; }}
      check('u3_glb_rejects_external_uri', evilRejected);

      let nonSplatRejected = false;
      try {{
        await parseGlbGaussianSplatBuffer(b64ToBuf(GOLDEN.fixtures.nonSplatMeshGlbBase64));
      }} catch (_) {{ nonSplatRejected = true; }}
      check('u3_glb_rejects_non_splat_mesh', nonSplatRejected);

      // 4. Real SwiftShader WebGL2 SH3 texture + foreground opaque mesh depth occlusion render check
      initScene();
      const renderer = sceneContext.renderer;
      const scene = sceneContext.scene;
      const camera = sceneContext.camera;
      renderer.setSize(128, 128, false);
      camera.aspect = 1.0;
      camera.position.set(0, 0, 2.0);
      camera.lookAt(0, 0, -1.0);
      camera.updateProjectionMatrix();
      camera.updateMatrixWorld(true);

      const group = ensureGaussianSplatGroup();
      group.visible = true;
      setGaussianSplatDepthOcclusion(true, 0.06);

      // Build 2-splat test scene: large rear magenta splat (z=-1.0) + small front yellow splat (z=+0.45)
      const sh2 = new Uint8Array(96);
      sh2.set(packed, 0);
      sh2.set(packed, 48);
      applySplatData({{
        count: 2,
        positions: new Float32Array([0.0, 0.0, -1.0,  0.0, 0.0, 0.45]),
        scales: new Float32Array([0.65, 0.65, 0.15,  0.045, 0.045, 0.04]),
        rotations: new Float32Array([0, 0, 0, 1,  0, 0, 0, 1]),
        colors: new Float32Array([0.95, 0.15, 0.85, 0.98,  0.98, 0.92, 0.10, 0.98]),
        shDegree: 3,
        shL3Bytes: sh2,
        antialiased: true,
      }});
      updateGaussianSplatSort(camera, true);

      const diag = getGaussianSplatDiagnostics();
      check('u3_diag_sh3_nearest_filter',
        diag.shDegree === 3 && diag.hasShL3 === true &&
        diag.shTexWidth === 3072 &&
        diag.shMinFilter === THREE.NearestFilter && diag.shMagFilter === THREE.NearestFilter &&
        diag.depthOcclusionEnabled === true,
        JSON.stringify(diag));

      // Place an opaque dark-teal cube at z=0.0 (BETWEEN rear magenta z=-1.0 and front yellow z=+0.45)
      const cube = new THREE.Mesh(
        new THREE.BoxGeometry(0.62, 0.62, 0.15),
        new THREE.MeshBasicMaterial({{ color: 0x108090 }})
      );
      cube.position.set(0, 0, 0);
      scene.add(cube);

      const rt = new THREE.WebGLRenderTarget(128, 128);
      renderer.setRenderTarget(rt);
      renderer.setClearColor(0x000000, 1);
      renderer.clear(true, true, true);
      renderer.render(scene, camera);

      const px = new Uint8Array(128 * 128 * 4);
      renderer.readRenderTargetPixels(rt, 0, 0, 128, 128, px);
      const sample = (x, y) => {{
        const i = (y * 128 + x) * 4;
        return [px[i], px[i + 1], px[i + 2], px[i + 3]];
      }};
      // Center (64,64) hits front yellow splat (z=+0.45, in front of cube)
      const pxFront = sample(64, 64);
      // Side of opaque cube (36,64) is outside small yellow splat but over cube occluding huge rear magenta splat
      const pxCube = sample(36, 64);
      // Outer edge (12,64) is outside cube, hitting unoccluded rear magenta splat
      const pxBg = sample(12, 64);
      check('u3_webgl2_front_splat_visible_over_cube',
        pxFront[0] > 140 && pxFront[1] > 130,
        JSON.stringify(pxFront));
      check('u3_webgl2_opaque_cube_occludes_rear_splat',
        pxCube[0] < 20 && pxCube[2] > 40,
        JSON.stringify(pxCube));
      check('u3_webgl2_unoccluded_rear_splat_visible',
        pxBg[0] > 80 && pxBg[2] > 70,
        JSON.stringify(pxBg));

      // H1: Verify setGaussianSplatDepthOcclusion(false) toggles depthTest so rear splat draws over cube, then restore true
      setGaussianSplatDepthOcclusion(false, 0.06);
      renderer.setRenderTarget(rt);
      renderer.setClearColor(0x000000, 1);
      renderer.clear(true, true, true);
      renderer.render(scene, camera);
      renderer.readRenderTargetPixels(rt, 0, 0, 128, 128, px);
      const pxCubeNoOcc = sample(36, 64);
      check('u3_webgl2_depth_occlusion_toggle_works',
        pxCubeNoOcc[0] > pxCube[0] + 60,
        `occ=${{JSON.stringify(pxCube)}}, noOcc=${{JSON.stringify(pxCubeNoOcc)}}`);
      setGaussianSplatDepthOcclusion(true, 0.06);

      // M3: Verify live WebGL2 SH3 reflection pixel delta at FIXED camera pose (shDegree=3 vs shDegree=0)
      scene.remove(cube);
      const shStrong = new Float32Array(45);
      shStrong[3] = -0.9; shStrong[4] = 0.1; shStrong[5] = 0.9;
      shStrong[15] = 0.95; shStrong[16] = -0.4; shStrong[17] = -0.8;
      const shStrongBytes = packShL3Bytes48(shStrong);
      applySplatData({{
        count: 1,
        positions: new Float32Array([0.0, 0.0, -0.5]),
        scales: new Float32Array([0.45, 0.45, 0.15]),
        rotations: new Float32Array([0, 0, 0, 1]),
        colors: new Float32Array([0.45, 0.45, 0.45, 0.98]),
        shDegree: 3,
        shL3Bytes: shStrongBytes,
      }});
      group.scale.set(2.0, 0.5, 1.0); // M2: also exercise non-uniform scale orthogonal inverse
      updateGaussianSplatSort(camera, true);
      renderer.setRenderTarget(rt);
      renderer.setClearColor(0x000000, 1);
      renderer.clear(true, true, true);
      renderer.render(scene, camera);
      renderer.readRenderTargetPixels(rt, 0, 0, 128, 128, px);
      const pxSh3On = sample(64, 64);

      applySplatData({{
        count: 1,
        positions: new Float32Array([0.0, 0.0, -0.5]),
        scales: new Float32Array([0.45, 0.45, 0.15]),
        rotations: new Float32Array([0, 0, 0, 1]),
        colors: new Float32Array([0.45, 0.45, 0.45, 0.98]),
        shDegree: 0,
      }});
      updateGaussianSplatSort(camera, true);
      renderer.setRenderTarget(rt);
      renderer.setClearColor(0x000000, 1);
      renderer.clear(true, true, true);
      renderer.render(scene, camera);
      renderer.readRenderTargetPixels(rt, 0, 0, 128, 128, px);
      const pxSh3Off = sample(64, 64);
      const sh3PixelShift = Math.abs(pxSh3On[0] - pxSh3Off[0]) + Math.abs(pxSh3On[1] - pxSh3Off[1]) + Math.abs(pxSh3On[2] - pxSh3Off[2]);
      check('u3_webgl2_live_sh3_pixel_shift_fixed_camera',
        sh3PixelShift >= 15,
        `sh3On=${{JSON.stringify(pxSh3On)}}, sh3Off=${{JSON.stringify(pxSh3Off)}}`);
      group.scale.set(1, 1, 1);

      cube.geometry.dispose();
      cube.material.dispose();
      rt.dispose();
      renderer.setRenderTarget(null);
    }} catch (err) {{
      results.total++;
      results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
    }}
    document.getElementById('u3-results').textContent = JSON.stringify(results);
    }})();
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__u3_runner.html",
        {"/__u3_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=6000,
    )
    payload = _extract_pre_json(dom, "u3-results")
    assert payload["failures"] == [], f"U3 Gaussian Splat SH3/GLB/Occlusion V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 11


def test_u4_lookdev_shader_lab_and_sdf_baker_v8():
    """Real Chromium V8 verification for Round 2 (#25 / U4) lookDevLab.js:
    - All 6 golden ARKit-52 micro-detail vectors
    - 2-pass Felzenszwalb-Huttenlocher synthetic hemisphere SDF bake invariants
    - Non-destructive Dual-Style Shader Lab apply + exact baseline restore
    - Bundled shiba_miyuki.vrm skip vs custom VRM auto-bake + clean dispose
    - Sibling window.MiyukiVisualLabBridge while window.CompanionBridge stays strictly 61 methods
    """
    golden_path = REPO_ROOT / "tests" / "golden" / "u4_sdf_microcrease_shaderlab_vectors.json"
    golden_json = golden_path.read_text(encoding="utf-8")

    runner_html = f"""<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <script type="importmap">
  {{
    "imports": {{
      "three": "./lib/three.module.js",
      "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
      "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
      "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
    }}
  }}
  </script>
</head>
<body>
  <pre id="u4-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import {{ viewerState, morphTargetsCurrent, microExpressionOverrides }} from './src/state.js';
    import {{ createCompanionBridge }} from './src/bridge.js';
    import {{
      LOOKDEV_PRESETS,
      sanitizeLookDevProfile,
      evaluateFaceMicroDetailWeights,
      bakeSyntheticHemisphereSdf,
      bakeRuntimeFaceSdfForCurrentModel,
      disposeBakedFaceSdfTexture,
      stepLookDevMicroDetail,
      installVisualLabBridge,
      getVisualLabStateSnapshot,
    }} from './src/lookDevLab.js';

    const GOLDEN = {golden_json};
    const results = {{ passed: 0, total: 0, failures: [] }};
    function check(name, cond, detail = '') {{
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(name + (detail ? ': ' + detail : ''));
    }}

    try {{
      // 1. CompanionBridge strictly 61 methods; sibling MiyukiVisualLabBridge installed cleanly
      const companionBridge = createCompanionBridge();
      check('u4_companion_bridge_locked_61', Object.keys(companionBridge).length === 61,
        'got=' + Object.keys(companionBridge).length);

      const labBridge = installVisualLabBridge();
      check('u4_sibling_visual_lab_bridge_installed',
        window.MiyukiVisualLabBridge === labBridge &&
        typeof labBridge.applyLookDevProfile === 'function' &&
        typeof labBridge.setLookDevPreset === 'function' &&
        typeof labBridge.resetLookDevProfile === 'function' &&
        typeof labBridge.rebakeFaceSdf === 'function' &&
        typeof labBridge.getVisualLabState === 'function' &&
        typeof labBridge.setLumenMirrorConfig === 'function');

      // 2. All 6 golden ARKit-52 micro-detail expression vectors
      const tol = GOLDEN.micro_detail_formula.tolerance;
      let microOk = true;
      let microErr = '';
      for (const c of GOLDEN.micro_detail_formula.cases) {{
        const got = evaluateFaceMicroDetailWeights(c.arkit || {{}}, c.emotions || {{}}, c.micro || {{}});
        for (let i = 0; i < 4; i++) {{
          if (Math.abs(got[i] - c.expected[i]) > tol) {{
            microOk = false;
            microErr = `${{c.name}}[${{i}}] got=${{got[i]}} exp=${{c.expected[i]}}`;
          }}
        }}
      }}
      check('u4_golden_micro_detail_vectors', microOk, microErr);

      // 3. Synthetic hemisphere 2-pass EDT Face SDF bake invariants
      const spec = GOLDEN.sdf_baker_synthetic_hemisphere;
      const sdf = bakeSyntheticHemisphereSdf(spec.resolution, spec.azimuth_slices);
      check('u4_sdf_dimensions', sdf.width === spec.resolution && sdf.height === spec.resolution && sdf.data.length === spec.resolution * spec.resolution * 4);
      const sample = (u, v) => {{
        const px = Math.max(0, Math.min(sdf.width - 1, Math.floor(u * sdf.width)));
        const py = Math.max(0, Math.min(sdf.height - 1, Math.floor(v * sdf.height)));
        const o = (py * sdf.width + px) * 4;
        return [sdf.data[o] / 255, sdf.data[o + 1] / 255, sdf.data[o + 2] / 255];
      }};
      const rCheek = sample(0.72, 0.42);
      const midNose = sample(0.50, 0.48);
      const lCheek = sample(0.28, 0.42);
      const forehead = sample(0.50, 0.78);
      const chin = sample(0.50, 0.18);
      check('u4_sdf_monotonic_and_channels',
        rCheek[0] > midNose[0] && midNose[0] > lCheek[0] &&
        rCheek[1] >= 0.35 && forehead[2] >= 0.45 && chin[2] <= 0.15 &&
        Math.abs((rCheek[0] + lCheek[0]) - 1.02) <= spec.max_mirror_complement_error,
        `r=${{rCheek[0].toFixed(3)}} mid=${{midNose[0].toFixed(3)}} l=${{lCheek[0].toFixed(3)}}`);

      // 4. NaN/Infinity clamping & presets
      const san = sanitizeLookDevProfile({{
        presetId: 'bad',
        sdfSoftness: NaN,
        coralSssStrength: 99,
        pbrSkinSssStrength: -5,
        rimIntensityScale: Infinity,
        outlineWidthScale: 8,
        microCreaseStrength: 5,
      }});
      check('u4_sanitize_rejects_nan_and_clamps',
        san.presetId === 'MiyukiCalibrated' &&
        Math.abs(san.sdfSoftness - 0.030) < 1e-5 &&
        san.coralSssStrength === 1.0 &&
        san.pbrSkinSssStrength === 0.0 &&
        san.rimIntensityScale === 1.0 &&
        san.outlineWidthScale === 2.0 &&
        san.microCreaseStrength === 1.5);

      // 5. Non-destructive dual-style apply & exact reset + bundled skip vs custom auto-bake
      const root = new THREE.Group();
      const faceMat = new THREE.MeshPhysicalMaterial({{ name: 'Face_Skin', sheen: 0.50, roughness: 0.48 }});
      faceMat.outlineWidthFactor = 0.003;
      faceMat.parametricRimLiftFactor = 0.20;
      faceMat.shadingShiftTexture = null;
      const eyeMat = new THREE.MeshPhysicalMaterial({{ name: 'Face_Eye', clearcoat: 0.60, roughness: 0.08 }});
      const hairMat = new THREE.MeshPhysicalMaterial({{ name: 'Hair_Main', sheen: 0.60, clearcoat: 0.25 }});
      const faceMesh = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.1, 0.1), [faceMat, eyeMat, hairMat]);
      faceMesh.name = 'Face';
      root.add(faceMesh);

      viewerState.currentModelRoot = root;
      viewerState.outlineEnabled = true;
      viewerState.isShibaMiyukiActive = true;
      const skipRes = bakeRuntimeFaceSdfForCurrentModel(false, 64);
      check('u4_bundled_miyuki_skips_autobake', skipRes.ok && skipRes.skippedBundled === true && skipRes.sdfSource === 'Default');

      viewerState.isShibaMiyukiActive = false;
      const customRes = bakeRuntimeFaceSdfForCurrentModel(false, 64);
      check('u4_custom_vrm_autobakes_and_binds_sdf',
        customRes.ok && customRes.sdfSource === 'Auto-Baked (64px)' &&
        getVisualLabStateSnapshot().hasBakedSdf === true &&
        faceMat.shadingShiftTexture && faceMat.shadingShiftTexture.userData.isRuntimeBakedFaceSdf === true);

      labBridge.setLookDevPreset('MidnightNeon');
      check('u4_non_destructive_preset_applies',
        Math.abs(faceMat.outlineWidthFactor - 0.003 * 1.12) < 1e-6 &&
        Math.abs(faceMat.parametricRimLiftFactor - 0.20 * 1.62) < 1e-5 &&
        hairMat.sheen > 0.80 &&
        eyeMat.clearcoat > 0.60);

      // M2: Disabling outlines must not be resurrected by Shader Lab presets
      viewerState.outlineEnabled = false;
      labBridge.setLookDevPreset('CelCrisp');
      check('u4_respects_outline_disabled', faceMat.outlineWidthFactor === 0.0);
      viewerState.outlineEnabled = true;

      labBridge.resetLookDevProfile();
      check('u4_reset_restores_exact_baseline',
        Math.abs(faceMat.outlineWidthFactor - 0.003) < 1e-6 &&
        Math.abs(faceMat.parametricRimLiftFactor - 0.20) < 1e-6 &&
        Math.abs(faceMat.sheen - 0.50) < 1e-6 &&
        Math.abs(eyeMat.clearcoat - 0.60) < 1e-6 &&
        Math.abs(hairMat.sheen - 0.60) < 1e-6);

      // H2/M2: Live stepLookDevMicroDetail reads morphTargetsCurrent + microExpressionOverrides and snaps back to 0 cleanly
      morphTargetsCurrent.happy = 0.9;
      microExpressionOverrides.cheekBlush = 0.85;
      stepLookDevMicroDetail(0.0);
      const activeW = getVisualLabStateSnapshot().microDetailWeights;
      check('u4_live_micro_detail_reads_state_exports', activeW[1] > 0.35 && activeW[2] > 0.80 && faceMat.sheen > 0.50);
      morphTargetsCurrent.happy = 0.0;
      microExpressionOverrides.cheekBlush = 0.0;
      for (let f = 0; f < 60; f++) stepLookDevMicroDetail(0.05);
      const idleW = getVisualLabStateSnapshot().microDetailWeights;
      check('u4_live_micro_detail_snaps_to_zero_and_restores',
        idleW[1] === 0 && idleW[2] === 0 && Math.abs(faceMat.sheen - 0.50) < 1e-6);

      disposeBakedFaceSdfTexture();
      check('u4_dispose_baked_sdf_clears_state_and_restores_tex',
        getVisualLabStateSnapshot().hasBakedSdf === false && faceMat.shadingShiftTexture === null);
      faceMesh.geometry.dispose();
      faceMat.dispose();
      eyeMat.dispose();
      hairMat.dispose();
      viewerState.currentModelRoot = null;
    }} catch (err) {{
      results.total++;
      results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
    }}
    document.getElementById('u4-results').textContent = JSON.stringify(results);
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__u4_runner.html",
        {"/__u4_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "u4-results")
    assert payload["failures"] == [], f"U4 Look-Dev Shader Lab V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 9


def test_f6_lumen_mirror_light_sh3_probe_and_cel_quantizer_v8():
    """Real Chromium V8 verification for Round 3 (#35 / F6) lumenMirrorLight.js:
    - Exact L2 9-coeff SH3 directional irradiance projection & evaluation against golden JSON
    - Exact 3-band Anime cel quantizer against all 8 golden cases
    - <= +/-18% external tint clamping
    - Live THREE.LightProbe attachment for SemiRealisticPBR vs 3-band MToon cel modulation + EcoOff exact restore
    - Thermal tier coupling & window.CompanionBridge strictly 61 methods
    """
    golden_path = REPO_ROOT / "tests" / "golden" / "f6_lumen_mirror_light_vectors.json"
    golden_json = golden_path.read_text(encoding="utf-8")

    runner_html = f"""<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <script type="importmap">
  {{
    "imports": {{
      "three": "./lib/three.module.js",
      "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
      "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
      "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
    }}
  }}
  </script>
</head>
<body>
  <pre id="f6-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import {{ viewerState }} from './src/state.js';
    import {{ sceneContext }} from './src/scene.js';
    import {{ createCompanionBridge }} from './src/bridge.js';
    import {{ installVisualLabBridge }} from './src/lookDevLab.js';
    import {{
      projectDirectionalIrradianceSh3,
      evaluateIrradianceSh3,
      quantizeAnimeCelRadiance3Band,
      clampExternalBounceTint,
      resolveEffectiveLumenTier,
      registerLumenMirrorHooks,
      refreshLumenMirrorLighting,
      disposeLumenMirrorLight,
      getLumenMirrorDiagnostics,
    }} from './src/lumenMirrorLight.js';

    const GOLDEN = {golden_json};
    const results = {{ passed: 0, total: 0, failures: [] }};
    function check(name, cond, detail = '') {{
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(name + (detail ? ': ' + detail : ''));
    }}

    try {{
      // 1. Bridge lock: CompanionBridge strictly 61 methods
      check('f6_companion_bridge_locked_61', Object.keys(createCompanionBridge()).length === 61);

      // 2. Exact L2 SH3 directional irradiance golden vectors
      const shSpec = GOLDEN.sh3_irradiance;
      const coeffs = projectDirectionalIrradianceSh3(shSpec.directional_lights);
      let shOk = true;
      let shErr = '';
      for (const c of shSpec.eval_normals) {{
        const got = evaluateIrradianceSh3(coeffs, c.normal);
        for (let i = 0; i < 3; i++) {{
          if (Math.abs(got[i] - c.expected[i]) > shSpec.tolerance) {{
            shOk = false;
            shErr = `${{c.name}}[${{i}}] got=${{got[i].toFixed(4)}} exp=${{c.expected[i]}}`;
          }}
        }}
      }}
      check('f6_sh3_irradiance_golden_vectors', shOk, shErr);

      // 3. Exact 3-band Anime cel quantizer golden vectors
      const celSpec = GOLDEN.cel_quantizer_3band;
      let celOk = true;
      let celErr = '';
      for (const c of celSpec.cases) {{
        const got = quantizeAnimeCelRadiance3Band(c.rgb, celSpec.band_softness);
        for (let i = 0; i < 3; i++) {{
          if (Math.abs(got[i] - c.expected[i]) > celSpec.tolerance) {{
            celOk = false;
            celErr = `${{c.name}}[${{i}}] got=${{got[i].toFixed(4)}} exp=${{c.expected[i]}}`;
          }}
        }}
      }}
      check('f6_cel_quantizer_3band_golden_vectors', celOk, celErr);

      // 4. External tint clamp <= +/-18%
      const clamped = clampExternalBounceTint([3.0, 0.1, NaN], 0.18);
      check('f6_external_tint_clamped_18pct',
        Math.abs(clamped[0] - 1.18) < 1e-5 && Math.abs(clamped[1] - 0.82) < 1e-5 && Math.abs(clamped[2] - 1.0) < 1e-5);

      // 5. Thermal tier resolution
      check('f6_thermal_tier_resolution',
        resolveEffectiveLumenTier('Auto', 'nominal') === 'Ultra12Gb' &&
        resolveEffectiveLumenTier('Auto', 'moderate') === 'Balanced8Gb' &&
        resolveEffectiveLumenTier('Auto', 'severe') === 'Compact6Gb' &&
        resolveEffectiveLumenTier('EcoOff', 'nominal') === 'EcoOff');

      // 6. Live THREE.LightProbe + MToon 3-band cel bounce + EcoOff exact baseline restore
      sceneContext.scene = new THREE.Scene();
      registerLumenMirrorHooks();
      const labBridge = installVisualLabBridge();

      const root = new THREE.Group();
      const mtoonMat = new THREE.MeshStandardMaterial({{ name: 'Face_Skin' }});
      mtoonMat.shadeColorFactor = new THREE.Color(0.80, 0.72, 0.74);
      mtoonMat.parametricRimColorFactor = new THREE.Color(0.50, 0.60, 0.80);
      const mesh = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.1, 0.1), mtoonMat);
      root.add(mesh);
      viewerState.currentModelRoot = root;
      viewerState.currentWorkPeriod = 'Sunset';
      viewerState.performanceTier = 'nominal';

      // PBR mode activates THREE.LightProbe with bounded intensity & proper non-PI-attenuated SH radiance magnitude
      viewerState.resolvedRenderProfile = 'SemiRealisticPBR';
      const pbrDiag = refreshLumenMirrorLighting();
      const probeObj = sceneContext.scene.getObjectByName('MiyukiLumenMirrorLightProbe');
      const dcMag = probeObj && probeObj.sh ? probeObj.sh.coefficients[0].length() : 0;
      check('f6_pbr_light_probe_active', pbrDiag.hasLightProbe && pbrDiag.probeIntensity > 0.20 && pbrDiag.probeIntensity <= 0.40 && dcMag > 0.35, `dcMag=${{dcMag.toFixed(4)}}`);

      // Hidden Gaussian Splat room must NOT contaminate non-splat stages
      viewerState.gaussianSplatCount = 500;
      viewerState.gaussianSplatRoomColor = new THREE.Color(1.0, 0.05, 0.95);
      viewerState.currentRoomStage = 'Cozy Study Desk';
      refreshLumenMirrorLighting();
      const nonSplatDc = probeObj.sh.coefficients[0].clone();
      viewerState.currentRoomStage = 'Gaussian Splat Room';
      refreshLumenMirrorLighting();
      const splatDc = probeObj.sh.coefficients[0].clone();
      check('f6_hidden_splat_does_not_contaminate_non_splat_stage',
        splatDc.distanceTo(nonSplatDc) > 0.05,
        `delta=${{splatDc.distanceTo(nonSplatDc).toFixed(4)}}`);
      viewerState.currentRoomStage = 'Cozy Study Desk';
      viewerState.gaussianSplatCount = 0;
      viewerState.gaussianSplatRoomColor = null;

      // AnimeToon mode modulates MToon shade/rim via 3-band cel bounce, respects wardrobe shade, and sets PBR LightProbe intensity to 0
      viewerState.resolvedRenderProfile = 'AnimeToon';
      mtoonMat.userData = {{ _wardrobeShadeColorFactor: new THREE.Color(0.60, 0.70, 0.85) }};
      const animeDiag = refreshLumenMirrorLighting();
      const shadeChanged = Math.abs(mtoonMat.shadeColorFactor.r - 0.60) > 0.005 || Math.abs(mtoonMat.shadeColorFactor.b - 0.85) > 0.005;
      check('f6_anime_cel_bounce_modulates_mtoon', animeDiag.probeIntensity === 0 && shadeChanged);

      // EcoOff via MiyukiVisualLabBridge restores exact active wardrobe shade & rim baseline
      labBridge.setLumenMirrorConfig(JSON.stringify({{ tier: 'EcoOff', enabled: false }}));
      const offDiag = getLumenMirrorDiagnostics();
      check('f6_eco_off_restores_exact_baseline',
        offDiag.effectiveTier === 'EcoOff' &&
        offDiag.probeIntensity === 0 &&
        Math.abs(mtoonMat.shadeColorFactor.r - 0.60) < 1e-5 &&
        Math.abs(mtoonMat.shadeColorFactor.g - 0.70) < 1e-5 &&
        Math.abs(mtoonMat.shadeColorFactor.b - 0.85) < 1e-5 &&
        Math.abs(mtoonMat.parametricRimColorFactor.r - 0.50) < 1e-5);

      disposeLumenMirrorLight();
      mesh.geometry.dispose();
      mtoonMat.dispose();
      viewerState.currentModelRoot = null;
      sceneContext.scene = null;
    }} catch (err) {{
      results.total++;
      results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
    }}
    document.getElementById('f6-results').textContent = JSON.stringify(results);
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__f6_runner.html",
        {"/__f6_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "f6-results")
    assert payload["failures"] == [], f"F6 Lumen Mirror Light V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 8


def test_c14_mood_weather_engine_v8():
    """Round 1 (#42 / C14): verifies Three.js Mood Weather particles, thermal scaling, AR hiding, clamped SH3 tint, and 61-method CompanionBridge lock."""
    runner_html = """<!DOCTYPE html>
<html>
<head>
  <meta charset="utf-8">
  <script type="importmap">
  {
    "imports": {
      "three": "./lib/three.module.js",
      "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
      "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
      "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
    }
  }
  </script>
</head>
<body>
  <pre id="c14-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import { viewerState } from './src/state.js';
    import { sceneContext } from './src/scene.js';
    import { createCompanionBridge } from './src/bridge.js';
    import { registerLumenMirrorHooks, disposeLumenMirrorLight } from './src/lumenMirrorLight.js';
    import {
      registerMoodWeatherHooks,
      installMoodWeatherBridge,
      stepMoodWeatherParticles,
      disposeMoodWeather,
      getMoodWeatherDiagnostics,
    } from './src/moodWeather.js';

    const results = { passed: 0, total: 0, failures: [] };
    function check(name, cond, detail = '') {
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(name + (detail ? ': ' + detail : ''));
    }

    try {
      const compBridge = createCompanionBridge();
      check('c14_companion_bridge_locked_61', Object.keys(compBridge).length === 61);

      sceneContext.scene = new THREE.Scene();
      registerLumenMirrorHooks();
      registerMoodWeatherHooks();
      const mwBridge = installMoodWeatherBridge();

      // 1. Nominal IndigoRainFocus spawns weather points & clamps extreme tint to +/-18%
      viewerState.performanceTier = 'nominal';
      viewerState.isArPassthrough = false;
      viewerState.currentEnvironmentPreset = 'Studio Dark';
      const rainDiag = mwBridge.setMoodWeatherState(JSON.stringify({
        preset: 'IndigoRainFocus',
        weather: 'Light Rain',
        density: 0.80,
        tintR: 0.40,
        tintG: 1.00,
        tintB: 2.50,
        active: true,
      }));
      check('c14_nominal_rain_spawns_particles', rainDiag.active && rainDiag.activeParticleCount > 180, String(rainDiag.activeParticleCount));
      check('c14_tint_clamped_18pct',
        Math.abs(rainDiag.tint[0] - 0.82) < 1e-5 && Math.abs(rainDiag.tint[2] - 1.18) < 1e-5,
        JSON.stringify(rainDiag.tint));

      // Step particles moves positions cleanly
      const pts = sceneContext.scene.getObjectByName('MiyukiMoodWeatherPoints');
      const yBefore = pts.geometry.getAttribute('position').getY(0);
      stepMoodWeatherParticles(0.05);
      const yAfter = pts.geometry.getAttribute('position').getY(0);
      check('c14_particles_step_cleanly', Math.abs(yAfter - yBefore) > 0.01);

      // 2. Single-thermal scaling verification:
      //    (a) In active Mood Weather mode, Kotlin already scales density01 -> JS must NOT double-scale on setPerformanceTier('severe')
      const preSevereActiveCount = rainDiag.activeParticleCount;
      compBridge.setPerformanceTier('severe');
      const noDoubleScaleDiag = getMoodWeatherDiagnostics();
      check('c14_active_mood_weather_does_not_double_scale_thermal',
        noDoubleScaleDiag.activeParticleCount === preSevereActiveCount,
        `before=${preSevereActiveCount}, after=${noDoubleScaleDiag.activeParticleCount}`);

      //    (b) Receiving Kotlin's severe-scaled density (0.80 * 0.20 = 0.16) scales particle count cleanly <= 25% of nominal
      const severeActiveDiag = mwBridge.setMoodWeatherState(JSON.stringify({
        preset: 'IndigoRainFocus',
        weather: 'Light Rain',
        density: 0.16,
        tintR: 0.88,
        tintG: 0.94,
        tintB: 1.12,
        active: true,
      }));
      check('c14_severe_density_scales_particles',
        severeActiveDiag.activeParticleCount > 0 && severeActiveDiag.activeParticleCount <= Math.ceil(rainDiag.activeParticleCount * 0.25),
        `severe=${severeActiveDiag.activeParticleCount}, nom=${rainDiag.activeParticleCount}`);

      //    (c) Manual weather mode applies JS thermal scaling directly
      mwBridge.clearMoodWeatherState();
      compBridge.setPerformanceTier('nominal');
      compBridge.setWeatherPreset('Light Rain');
      const manualNomCount = getMoodWeatherDiagnostics().activeParticleCount;
      compBridge.setPerformanceTier('severe');
      const manualSevCount = getMoodWeatherDiagnostics().activeParticleCount;
      check('c14_manual_weather_scales_on_severe_thermal',
        manualNomCount > 180 && manualSevCount > 0 && manualSevCount <= Math.ceil(manualNomCount * 0.25),
        `manualNom=${manualNomCount}, manualSev=${manualSevCount}`);

      // 3. AR Desk Mode & AR passthrough hide weather points cleanly
      compBridge.setPerformanceTier('nominal');
      mwBridge.setMoodWeatherState(JSON.stringify({
        preset: 'IndigoRainFocus',
        weather: 'Light Rain',
        density: 0.80,
        tintR: 0.88,
        tintG: 0.94,
        tintB: 1.12,
        active: true,
      }));
      compBridge.setEnvironmentPreset('AR Desk Mode');
      const arEnvDiag = getMoodWeatherDiagnostics();
      check('c14_ar_desk_env_hides_weather_particles', arEnvDiag.activeParticleCount === 0 && pts.visible === false);
      compBridge.setEnvironmentPreset('Studio Dark');
      viewerState.isArPassthrough = true;
      viewerState.onMoodWeatherArOrThermalChangedFn();
      const arDiag = getMoodWeatherDiagnostics();
      check('c14_ar_hides_weather_particles', arDiag.activeParticleCount === 0 && pts.visible === false);

      // 4. Clear restores neutral tint & zero particles
      viewerState.isArPassthrough = false;
      compBridge.setWeatherPreset('Clear');
      const offDiag = mwBridge.clearMoodWeatherState();
      check('c14_clear_restores_neutral',
        !offDiag.active &&
        offDiag.tint[0] === 1.0 && offDiag.tint[1] === 1.0 && offDiag.tint[2] === 1.0 &&
        viewerState.moodWeatherActive === false);

      disposeMoodWeather();
      disposeLumenMirrorLight();
      sceneContext.scene = null;
    } catch (err) {
      results.total++;
      results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
    }
    document.getElementById('c14-results').textContent = JSON.stringify(results);
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__c14_runner.html",
        {"/__c14_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "c14-results")
    assert payload["failures"] == [], f"C14 Mood Weather V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 7


def test_u7_motion_matching_and_ar_depth_v8():
    """Round 2 (#40 / U7): verifies JS 24D KD-tree, SO(3) critically-damped inertializer, clamped surface contact IK, AR depth occlusion texture, and 61-method CompanionBridge lock."""
    golden_text = (REPO_ROOT / "tests" / "golden" / "u7_motion_matching_depth_ik_vectors.json").read_text(encoding="utf-8")
    runner_html = f"""<!DOCTYPE html>
<html>
<head>
  <meta charset="utf-8">
  <script type="importmap">
  {{
    "imports": {{
      "three": "./lib/three.module.js",
      "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
      "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
      "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
    }}
  }}
  </script>
</head>
<body>
  <pre id="u7-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import {{ viewerState, boneMap, boneInitQuats, boneInitPositions }} from './src/state.js';
    import {{ createCompanionBridge }} from './src/bridge.js';
    import {{
      dampSpringExact,
      clampSurfaceContactMetrics,
      MotionFeatureKdTreeJs,
      getMotionMatchingDiagnostics,
    }} from './src/motionMatching.js';
    import {{
      registerArDepthHooks,
      installMotionDepthBridge,
      sampleArDepthSurfaceAt,
      disposeArDepthOcclusion,
    }} from './src/arDepthOcclusion.js';
    import {{ walkToArPoint, updateArWalk, cancelArWalk }} from './src/arWalk.js';

    const GOLDEN = {golden_text};
    const results = {{ passed: 0, total: 0, failures: [] }};
    function check(name, cond, detail = '') {{
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(name + (detail ? ': ' + detail : ''));
    }}

    try {{
      const compBridge = createCompanionBridge();
      check('u7_companion_bridge_locked_61', Object.keys(compBridge).length === 61);

      // 1. Exact inertializer spring golden vectors
      let springOk = true;
      for (const c of GOLDEN.inertializer_scalar_cases) {{
        const [gx, gv] = dampSpringExact(c.x0, c.v0, c.half_life, c.dt);
        if (Math.abs(gx - c.expected_x) > 1e-4 || Math.abs(gv - c.expected_v) > 1e-3) springOk = false;
      }}
      check('u7_js_inertializer_golden', springOk);

      // 2. Exact KD-tree + continuation bias golden vectors
      let kdOk = true;
      for (const c of GOLDEN.kd_tree_cases) {{
        const tree = new MotionFeatureKdTreeJs(GOLDEN.feature_weights);
        tree.build(c.database);
        const res = tree.queryNearest(c.query, c.current_index, GOLDEN.continuation_bias);
        if (res.index !== c.expected_index) kdOk = false;
      }}
      check('u7_js_kdtree_golden', kdOk);

      // 3. Surface contact IK clamp golden vectors
      let surfOk = true;
      for (const c of GOLDEN.surface_contact_ik_cases) {{
        const m = clampSurfaceContactMetrics(c.root_y, c.left_surface_y, c.right_surface_y, c.normal, c.weight);
        if (Math.abs(m.pelvisDrop - c.expected_pelvis_drop_m) > 1e-4 ||
            Math.abs(m.pitchDeg - c.expected_pitch_deg) > 0.05 ||
            Math.abs(m.rollDeg - c.expected_roll_deg) > 0.05) surfOk = false;
      }}
      check('u7_js_surface_contact_golden', surfOk);

      // 4. Sibling window.MiyukiMotionDepthBridge + DataTexture occlusion + AR exit disable
      registerArDepthHooks();
      const mdBridge = installMotionDepthBridge();
      const rawBytes = new Uint8Array(64 * 48);
      rawBytes.fill(96);
      let bin = '';
      for (let i = 0; i < rawBytes.length; i++) bin += String.fromCharCode(rawBytes[i]);
      const b64 = btoa(bin);

      compBridge.setArPassthrough(true);
      const depthDiag = mdBridge.setArDepthSurface(JSON.stringify({{
        active: true,
        surfaceHeightY: -0.04,
        normalX: 0.0,
        normalY: 0.9781,
        normalZ: 0.2079,
        confidence01: 0.92,
        gridWidth: 64,
        gridHeight: 48,
        minRangeM: 0.15,
        maxRangeM: 4.0,
        avatarDepthM: 1.35,
        depthGridBase64: b64,
      }}));
      check('u7_ar_depth_occlusion_enabled_in_ar',
        depthDiag.occlusionEnabled === true &&
        viewerState.arDepthOcclusion.enabled === true &&
        Boolean(viewerState.arDepthOcclusion.texture));

      const surf = sampleArDepthSurfaceAt(0.0, 0.0);
      check('u7_ar_surface_sample_valid', surf.isValid && Math.abs(surf.heightY + 0.04) < 1e-4);

      // 5. Motion-matched AR walk advances Miyuki cleanly with depth contact IK
      const fakeRoot = {{ position: new THREE.Vector3(0, 0, 0), rotation: new THREE.Euler(0, 0, 0) }};
      viewerState.currentModelRoot = fakeRoot;
      boneMap['hips'] = {{ position: new THREE.Vector3(0, 0.85, 0), quaternion: new THREE.Quaternion() }};
      boneInitPositions['hips'] = new THREE.Vector3(0, 0.85, 0);
      boneInitQuats['hips'] = new THREE.Quaternion();
      const started = walkToArPoint(0.55, 0.35);
      for (let i = 0; i < 20; i++) updateArWalk(1 / 30);
      const mmDiag = getMotionMatchingDiagnostics();
      check('u7_ar_walk_uses_motion_matching',
        started === true && mmDiag.frameCount >= 200 && fakeRoot.position.length() > 0.10 && mmDiag.pelvisDrop < 0,
        JSON.stringify(mmDiag));
      cancelArWalk(true);

      // Leaving AR Desk Mode immediately disables AR depth occlusion
      compBridge.setArPassthrough(false);
      check('u7_ar_exit_disables_depth_occlusion', viewerState.arDepthOcclusion.enabled === false);

      disposeArDepthOcclusion();
      viewerState.currentModelRoot = null;
    }} catch (err) {{
      results.total++;
      results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
    }}
    document.getElementById('u7-results').textContent = JSON.stringify(results);
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__u7_runner.html",
        {"/__u7_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "u7-results")
    assert payload["failures"] == [], f"U7 Motion Matching & AR Depth V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 7


def test_u16_cinema_mv_photo2_v8() -> None:
    """Round 3 (#11 / U16): Verifies cinemaStudio.js spline/hard-cut & cue golden vectors, sibling window.MiyukiCinemaBridge, exposure bias & ASMR guard in headless V8."""
    golden_path = REPO_ROOT / "tests" / "golden" / "u16_cinema_mv_photo2_vectors.json"
    assert golden_path.exists()
    golden_json = golden_path.read_text(encoding="utf-8")

    runner_html = f"""<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <script type="importmap">
    {{
      "imports": {{
        "three": "./lib/three.module.js",
        "three/addons/controls/OrbitControls.js": "./lib/OrbitControls.js",
        "three/addons/loaders/GLTFLoader.js": "./lib/GLTFLoader.js",
        "@pixiv/three-vrm": "./lib/three-vrm.module.min.js"
      }}
    }}
  </script>
</head>
<body>
  <pre id="u16-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import {{ viewerState }} from './src/state.js';
    import {{ sceneContext }} from './src/scene.js';
    import {{ installCompanionBridge }} from './src/bridge.js';
    import {{
      evaluateCinemaTimeline,
      evaluateCinemaActiveCues,
      installCinemaBridge,
      disposeCinemaStudio,
    }} from './src/cinemaStudio.js';

    const GOLDEN = {golden_json};
    const results = {{ passed: 0, total: 0, failures: [] }};
    function check(name, cond, detail = '') {{
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(name + (detail ? ': ' + detail : ''));
    }}

    try {{
      // 1. CompanionBridge stays strictly locked at 61 methods; U16 uses sibling window.MiyukiCinemaBridge
      const compBridge = installCompanionBridge();
      const cinBridge = installCinemaBridge();
      check('u16_companion_bridge_locked_61', Object.keys(compBridge).length === 61, String(Object.keys(compBridge).length));
      check('u16_sibling_cinema_bridge_installed',
        window.MiyukiCinemaBridge === cinBridge &&
        typeof cinBridge.evaluateCinemaCamera === 'function' &&
        typeof cinBridge.clearCinemaCamera === 'function' &&
        typeof cinBridge.setCinemaExposureBias === 'function' &&
        typeof cinBridge.captureCinemaFrame === 'function');

      // 2. Centripetal Catmull-Rom spline + hardCut boundary split matches golden vectors exactly
      let splineOk = true;
      for (const q of GOLDEN.timeline.queries) {{
        const actual = evaluateCinemaTimeline(GOLDEN.timeline.keyframes, q.beat);
        const exp = q.expected;
        if (actual.shotChainIndex !== exp.shotChainIndex || actual.isHardCutEntry !== exp.isHardCutEntry) splineOk = false;
        for (let i = 0; i < 3; i++) {{
          if (Math.abs(actual.position[i] - exp.position[i]) > 1e-4) splineOk = false;
          if (Math.abs(actual.target[i] - exp.target[i]) > 1e-4) splineOk = false;
        }}
        if (Math.abs(actual.fov - exp.fov) > 1e-4 || Math.abs(actual.rollDeg - exp.rollDeg) > 1e-4) splineOk = false;
      }}
      check('u16_js_timeline_spline_golden', splineOk);

      // 3. Active mid-song cues match golden queries
      let cuesOk = true;
      for (const q of GOLDEN.cues.queries) {{
        const actual = evaluateCinemaActiveCues(GOLDEN.cues.events, q.beat);
        const actualMap = {{}};
        for (const [k, v] of Object.entries(actual)) actualMap[k] = v.payload;
        if (JSON.stringify(actualMap) !== JSON.stringify(q.expectedKinds)) cuesOk = false;
      }}
      check('u16_js_active_cues_golden', cuesOk);

      // 4. Live camera override & clean restore + EV exposure bias clamp
      sceneContext.camera = new THREE.PerspectiveCamera(28, 16 / 9, 0.1, 100);
      sceneContext.camera.position.set(0, 1.2, 2.5);
      const diag1 = cinBridge.evaluateCinemaCamera(JSON.stringify({{
        beat: 8.0,
        keyframes: GOLDEN.timeline.keyframes,
        cues: GOLDEN.cues.events,
      }}));
      check('u16_camera_override_applied',
        diag1.overrideActive === true &&
        Math.abs(sceneContext.camera.position.x - 0.15) < 1e-3 &&
        Math.abs(sceneContext.camera.fov - 22.0) < 1e-3);

      const evClamped = cinBridge.setCinemaExposureBias(5.0);
      check('u16_exposure_bias_clamped', evClamped === 3.0 && viewerState.cinemaExposureBiasEv === 3.0);

      cinBridge.clearCinemaCamera();
      check('u16_camera_and_exposure_restored',
        viewerState.cinemaCameraOverride === null &&
        viewerState.cinemaExposureBiasEv === 0.0 &&
        Math.abs(sceneContext.camera.position.z - 2.5) < 1e-3);

      // 5. Option 1 Visible-Hands ASMR blocks cinema camera overrides AND clears an active override via real compBridge.setActivity
      const diagBeforeAsmr = cinBridge.evaluateCinemaCamera(JSON.stringify({{ beat: 4.0, fov: 24.0, cues: [{{ cueId: 'c_em', beat: 0, durationBeats: 0, kind: 'Expression', payload: 'happy', floatValue: 1 }}] }}));
      check('u16_active_before_asmr', diagBeforeAsmr.overrideActive === true && viewerState.cinemaCameraOverride !== null);
      compBridge.setActivity('AsmrHeadRest');
      check('u16_asmr_entry_clears_active_cinema_override',
        viewerState.currentActivity === 'AsmrHeadRest' &&
        cinBridge.getDiagnostics().overrideActive === false &&
        viewerState.cinemaCameraOverride === null);
      const asmrDiag = cinBridge.evaluateCinemaCamera(JSON.stringify({{ beat: 4.0, fov: 24.0 }}));
      check('u16_asmr_blocks_cinema_override', asmrDiag.overrideActive === false && viewerState.cinemaCameraOverride === null);
      compBridge.setActivity('SeatedIdle');

      disposeCinemaStudio();
    }} catch (err) {{
      results.total++;
      results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
    }}
    document.getElementById('u16-results').textContent = JSON.stringify(results);
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__u16_runner.html",
        {"/__u16_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=5000,
    )
    payload = _extract_pre_json(dom, "u16-results")
    assert payload["failures"] == [], f"U16 Cinema MV & Photo 2.0 V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 7












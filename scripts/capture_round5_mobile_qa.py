"""Capture 1280x720 headless Chromium SwiftShader WebGL2 visual QA renders for Round 5 (Android M1-A + M1-B).

Renders the real Android Three.js viewer (`assets/viewer/index.html`) under its live strict CSP
and writes 5 showcase PNGs to `renders/round5/`:
  1. android_modern_loft_miyuki.png
  2. android_cafe_window_sunset.png
  3. android_night_balcony_bloom.png
  4. android_hybrid_pbr_modern_loft.png
  5. android_3dgs_worker_room.png

Run:
  py -3.12 scripts/capture_round5_mobile_qa.py
"""

from __future__ import annotations

import base64
import functools
import http.server
import json
import shutil
import subprocess
import tempfile
import threading
import time
import urllib.parse
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parent.parent
ASSETS_DIR = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "assets"
VIEWER_DIR = ASSETS_DIR / "viewer"
OUT_DIR = REPO_ROOT / "renders" / "round5"
HYBRID_VRM_CANDIDATE = Path(
    r"C:\Users\super\Documents\Antigravity\local-3d-studio\output\ete_aerial_pilot_v61\ete_aerial_pilot_unity_hybrid_pbr.vrm"
)

CHROME_CANDIDATES = (
    Path(r"C:\Program Files\Google\Chrome\Application\chrome.exe"),
    Path(r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe"),
    Path(r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"),
    Path(r"C:\Program Files\Microsoft\Edge\Application\msedge.exe"),
)


def _find_browser() -> Path:
    for c in CHROME_CANDIDATES:
        if c.is_file():
            return c
    raise RuntimeError("No Chromium/Edge binary found for Round 5 WebGL2 visual QA.")


class _QaServerHandler(http.server.SimpleHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    extensions_map = {
        **http.server.SimpleHTTPRequestHandler.extensions_map,
        ".js": "application/javascript; charset=utf-8",
        ".mjs": "application/javascript; charset=utf-8",
        ".css": "text/css; charset=utf-8",
        ".html": "text/html; charset=utf-8",
        ".vrm": "application/octet-stream",
        ".glb": "model/gltf-binary",
        ".hdr": "application/octet-stream",
        ".ktx2": "image/ktx2",
        ".wasm": "application/wasm",
    }

    def __init__(self, *args, directory: str, virtual_routes: dict[str, bytes], saved: dict[str, int], **kwargs):
        self.virtual_routes = virtual_routes
        self.saved = saved
        super().__init__(*args, directory=directory, **kwargs)

    def translate_path(self, path: str) -> str:
        clean = path.split("?", 1)[0].split("#", 1)[0]
        if clean == "/__hybrid_vrm/ete_aerial_pilot_unity_hybrid_pbr.vrm" and HYBRID_VRM_CANDIDATE.is_file():
            return str(HYBRID_VRM_CANDIDATE)
        for prefix in ("/env/", "/stages/", "/models/"):
            if clean.startswith(prefix):
                return str(ASSETS_DIR / clean.lstrip("/"))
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
        if route_path == "/favicon.ico":
            self.send_response(204)
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        if route_path in self.virtual_routes:
            payload = self.virtual_routes[route_path]
            ctype = "application/javascript; charset=utf-8" if route_path.endswith(".js") else "text/html; charset=utf-8"
            self.send_response(200)
            self.send_header("Content-Type", ctype)
            self.send_header("Content-Length", str(len(payload)))
            self.end_headers()
            self.wfile.write(payload)
            return
        super().do_GET()

    def do_POST(self) -> None:
        parsed = urllib.parse.urlparse(self.path)
        if parsed.path != "/__save_png":
            self.send_response(404)
            self.end_headers()
            return
        qs = urllib.parse.parse_qs(parsed.query)
        name = Path(qs.get("name", ["out.png"])[0]).name
        length = int(self.headers.get("Content-Length", "0"))
        body = self.rfile.read(length).decode("utf-8")
        if "," in body:
            body = body.split(",", 1)[1]
        png_bytes = base64.b64decode(body)
        OUT_DIR.mkdir(parents=True, exist_ok=True)
        dest = OUT_DIR / name
        dest.write_bytes(png_bytes)
        self.saved[name] = len(png_bytes)
        self.send_response(200)
        self.send_header("Content-Type", "text/plain")
        self.send_header("Content-Length", "2")
        self.end_headers()
        self.wfile.write(b"ok")

    def log_message(self, format: str, *args) -> None:  # noqa: A002
        return


class _Server(http.server.ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = True


def main() -> int:
    browser = _find_browser()
    index_html = (VIEWER_DIR / "index.html").read_text(encoding="utf-8")
    has_hybrid = HYBRID_VRM_CANDIDATE.is_file()

    stub_js = """
    window.__pageErrors = [];
    window.__cspViolations = [];
    const _origRaf = window.requestAnimationFrame.bind(window);
    let _rc = 0;
    window.requestAnimationFrame = (cb) => (_rc++ < 2 ? _origRaf(cb) : 0);
    window.addEventListener('error', (e) => window.__pageErrors.push(String(e.message || e.error || e)));
    window.addEventListener('unhandledrejection', (e) => window.__pageErrors.push(String(e.reason || e)));
    window.addEventListener('securitypolicyviolation', (e) => window.__cspViolations.push(`${e.violatedDirective}:${e.blockedURI}`));
    window.AndroidBridge = {
      onBridgeReady() {}, onModelLoaded() {}, onModelError() {},
      onAvatarTouched() {}, onVrmaDanceStateChanged() {}, onVrmaDanceError() {}, onSnapshotCaptured() {}
    };
"""

    probe_js = f"""
    import * as THREE from 'three';
    import {{ sceneContext }} from './src/scene.js';
    import {{ viewerState }} from './src/state.js';
    import {{ loadFromURL }} from './src/loader.js';
    import {{ renderSceneWithPostFx }} from './src/postfx.js';
    import {{ updateContactShadows }} from './src/contactShadow.js';
    import {{ loadBundledHdriEnvironmentAsync, ensurePbrEnvironment }} from './src/pbrStyle.js';
    import {{ upgradeStageWithAuthoredGlb, ensureModernLoftGroup, ensureCafeWindowGroup, ensureNightBalconyGroup }} from './src/rooms.js';
    import {{ updateGaussianSplatSort, ensureGaussianSplatGroup }} from './src/gaussianSplat.js';
    import {{ updateProceduralAnimation }} from './src/animationLoop.js';

    const HAS_HYBRID_VRM = {json.dumps(has_hybrid)};

    async function waitWall(promise, maxTicks = 120) {{
      let done = false, res, err;
      promise.then((r) => {{ res = r; done = true; }}, (e) => {{ err = e; done = true; }});
      for (let i = 0; i < maxTicks && !done; i++) {{
        await fetch('/__wall_sleep?i=' + i);
      }}
      if (err) throw err;
      return res;
    }}

    async function saveShot(fileName, bgTop, bgMid, bgBot) {{
      const {{ renderer, scene, camera, controls }} = sceneContext;
      renderer.setPixelRatio(1);
      renderer.setSize(1280, 720, false);
      camera.aspect = 1280 / 720;
      camera.updateProjectionMatrix();
      if (controls) controls.update();
      updateProceduralAnimation(0.032);
      updateContactShadows();
      updateGaussianSplatSort(camera, true);
      // Warm 2 frames so lighting/PostFX targets resize cleanly
      renderSceneWithPostFx(renderer, scene, camera);
      renderSceneWithPostFx(renderer, scene, camera);

      const out = document.createElement('canvas');
      out.width = 1280;
      out.height = 720;
      const ctx = out.getContext('2d');
      const grad = ctx.createLinearGradient(0, 0, 0, 720);
      grad.addColorStop(0, bgTop);
      grad.addColorStop(0.55, bgMid);
      grad.addColorStop(1, bgBot);
      ctx.fillStyle = grad;
      ctx.fillRect(0, 0, 1280, 720);
      ctx.drawImage(renderer.domElement, 0, 0, 1280, 720);
      const dataUrl = out.toDataURL('image/png');
      await fetch('/__save_png?name=' + encodeURIComponent(fileName), {{
        method: 'POST',
        body: dataUrl,
      }});
    }}

    async function run() {{
      const el = document.getElementById('qa-out');
      const status = {{ shots: [], errors: [] }};
      try {{
        for (let i = 0; i < 30 && (!sceneContext.renderer || !window.CompanionBridge); i++) {{
          await fetch('/__wall_sleep?boot=' + i);
        }}
        const bridge = window.CompanionBridge;
        const {{ camera, controls, grid }} = sceneContext;

        // Preload Miyuki V2 Mobile VRM and all 3 Draco+KTX2 stages
        await waitWall(loadFromURL('../models/shiba_miyuki_v2_mobile.vrm', 'shiba_miyuki_v2_mobile.vrm'));
        const loftG = ensureModernLoftGroup();
        const cafeG = ensureCafeWindowGroup();
        const balcG = ensureNightBalconyGroup();
        await waitWall(Promise.all([
          upgradeStageWithAuthoredGlb('modern_loft', loftG, loftG.userData.proceduralFallback, 'modernLoftAuthoredLoaded'),
          upgradeStageWithAuthoredGlb('cafe_window', cafeG, cafeG.userData.proceduralFallback, 'cafeWindowAuthoredLoaded'),
          upgradeStageWithAuthoredGlb('night_balcony', balcG, balcG.userData.proceduralFallback, 'nightBalconyAuthoredLoaded'),
        ]));
        if (grid) grid.visible = false;

        // Shot 1: Authored Modern Loft + Miyuki V2 + Noon HDRI + Smooth Outlines + Contact Shadows + Bloom
        bridge.setRenderStyle('Auto');
        bridge.setEnvironmentPreset('Daylight Sun');
        bridge.setWorkPeriod('Noon');
        await waitWall(loadBundledHdriEnvironmentAsync('Noon', 'Daylight Sun'));
        ensurePbrEnvironment(false);
        bridge.setRoomStage('Modern Loft');
        if (grid) grid.visible = false;
        bridge.setExpression('happy');
        camera.position.set(0.18, 1.12, 3.35);
        controls.target.set(0.0, 0.86, -0.15);
        await saveShot('android_modern_loft_miyuki.png', '#8ec5fc', '#cfe9ff', '#e8f1f8');
        status.shots.push('android_modern_loft_miyuki.png');

        // Shot 2: Authored Cafe Window + Miyuki V2 + Sunset HDRI + Warm Pendant Bloom
        bridge.setEnvironmentPreset('Sunset Warmth');
        bridge.setWorkPeriod('Sunset');
        await waitWall(loadBundledHdriEnvironmentAsync('Sunset', 'Sunset Warmth'));
        ensurePbrEnvironment(false);
        bridge.setRoomStage('Cafe Window');
        if (grid) grid.visible = false;
        bridge.setExpression('relaxed');
        camera.position.set(-0.15, 1.10, 3.25);
        controls.target.set(0.0, 0.86, -0.15);
        await saveShot('android_cafe_window_sunset.png', '#3c1e58', '#8a3d24', '#2a1514');
        status.shots.push('android_cafe_window_sunset.png');

        // Shot 3: Authored Night Balcony + Miyuki V2 + Night HDRI + Fairy Light & Lantern Bloom
        bridge.setEnvironmentPreset('Studio Dark');
        bridge.setWorkPeriod('Night');
        await waitWall(loadBundledHdriEnvironmentAsync('Night', 'Studio Dark'));
        ensurePbrEnvironment(false);
        bridge.setRoomStage('Night Balcony');
        if (grid) grid.visible = false;
        bridge.setExpression('happy');
        camera.position.set(0.0, 1.15, 3.35);
        controls.target.set(0.0, 0.88, -0.2);
        await saveShot('android_night_balcony_bloom.png', '#0b1024', '#162040', '#0a0f1f');
        status.shots.push('android_night_balcony_bloom.png');

        // Shot 4: Hybrid PBR+MToon VRM (or SemiRealisticPBR) on Authored Modern Loft + Noon HDRI
        if (HAS_HYBRID_VRM) {{
          await waitWall(loadFromURL('/__hybrid_vrm/ete_aerial_pilot_unity_hybrid_pbr.vrm', 'ete_aerial_pilot_unity_hybrid_pbr.vrm'));
          bridge.setRenderStyle('Auto');
        }} else {{
          bridge.setRenderStyle('SemiRealisticPBR');
        }}
        bridge.setEnvironmentPreset('Daylight Sun');
        bridge.setWorkPeriod('Noon');
        await waitWall(loadBundledHdriEnvironmentAsync('Noon', 'Daylight Sun'));
        ensurePbrEnvironment(false);
        bridge.setRoomStage('Modern Loft');
        if (grid) grid.visible = false;
        camera.position.set(0.16, 1.14, 3.45);
        controls.target.set(0.0, 0.88, -0.1);
        await saveShot('android_hybrid_pbr_modern_loft.png', '#8ec5fc', '#cfe9ff', '#e8f1f8');
        status.shots.push('android_hybrid_pbr_modern_loft.png');

        // Shot 5: 3DGS Room (RGBA32F NearestFilter DataTexture + Web Worker) + Miyuki V2
        if (HAS_HYBRID_VRM) {{
          await waitWall(loadFromURL('../models/shiba_miyuki_v2_mobile.vrm', 'shiba_miyuki_v2_mobile.vrm'));
        }}
        bridge.setRenderStyle('Auto');
        bridge.setEnvironmentPreset('Studio Dark');
        bridge.setWorkPeriod('Night');
        ensureGaussianSplatGroup();
        bridge.setRoomStage('Gaussian Splat Room');
        if (grid) grid.visible = false;
        camera.position.set(0.24, 1.16, 2.55);
        controls.target.set(0.0, 0.98, -0.15);
        await saveShot('android_3dgs_worker_room.png', '#1a2340', '#11182c', '#080c16');
        status.shots.push('android_3dgs_worker_room.png');

        status.pageErrors = window.__pageErrors;
        status.cspViolations = window.__cspViolations.filter(v => !v.startsWith('connect-src:https://appassets.androidplatform.net'));
      }} catch (err) {{
        status.errors.push(String(err && err.stack ? err.stack : err));
      }}
      el.textContent = JSON.stringify(status);
    }}

    if (document.readyState === 'complete') run();
    else window.addEventListener('load', run);
"""

    test_html = index_html.replace(
        "</head>", '  <script src="/__qa_stub.js"></script>\n</head>'
    ).replace(
        "</body>", '  <pre id="qa-out"></pre>\n  <script type="module" src="/__qa_probe.js"></script>\n</body>'
    )

    saved: dict[str, int] = {}
    routes = {
        "/__qa.html": test_html.encode("utf-8"),
        "/__qa_stub.js": stub_js.encode("utf-8"),
        "/__qa_probe.js": probe_js.encode("utf-8"),
    }
    handler = functools.partial(_QaServerHandler, directory=str(VIEWER_DIR), virtual_routes=routes, saved=saved)
    server = _Server(("127.0.0.1", 0), handler)
    port = server.server_address[1]
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()

    ud = tempfile.mkdtemp(prefix="miyuki_r5_qa_")
    try:
        proc = subprocess.run(
            [
                str(browser),
                "--headless=new",
                f"--user-data-dir={ud}",
                "--window-size=1280,720",
                "--no-first-run",
                "--no-default-browser-check",
                "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
                "--use-gl=angle",
                "--use-angle=swiftshader",
                "--enable-webgl",
                "--enable-unsafe-swiftshader",
                "--virtual-time-budget=15000",
                "--dump-dom",
                f"http://127.0.0.1:{port}/__qa.html",
            ],
            capture_output=True,
            text=True,
            timeout=90,
        )
        if proc.returncode != 0:
            raise RuntimeError(f"Chromium failed ({proc.returncode}): {proc.stderr[:1000]}")
        for name, size in sorted(saved.items()):
            print(f"[Round5 QA] Saved renders/round5/{name} ({size / 1024:.1f} KiB)")
        if len(saved) < 5:
            raise RuntimeError(f"Expected 5 Round 5 QA PNGs, got {len(saved)}: {saved}\nDOM tail: {proc.stdout[-1500:]}")
    finally:
        server.shutdown()
        server.server_close()
        thread.join(timeout=5)
        shutil.rmtree(ud, ignore_errors=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

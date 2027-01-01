"""Android 3D WebView stages, 3D Gaussian Splatting (SH L3 / .spz / KHR_gaussian_splatting GLB / depth occlusion), LookDev Shader Lab, Lumen Mirror Light, Living Photo Wall, and Round 5 WebGL2 contracts."""

from __future__ import annotations

import json
import re
import struct
import sys
from pathlib import Path

import pytest

_TESTS_PY_DIR = str(Path(__file__).resolve().parent)
if _TESTS_PY_DIR not in sys.path:
    sys.path.insert(0, _TESTS_PY_DIR)

from _viewer_v8_harness import (  # noqa: E402
    EXPECTED_BRIDGE_METHODS,
    IMPORT_RE,
    LIB_DIR,
    REPO_ROOT,
    SRC_DIR,
    URL_RE,
    VIEWER_DIR,
    _build_minimal_test_accessory_glb,
    _build_minimal_test_splat,
    _build_minimal_test_vrma_glb,
    _extract_pre_json,
    _run_headless_dom,
)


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


def test_u3_spz_sh3_khr_glb_and_depth_occlusion_v8() -> None:
    """Real Chromium V8 + SwiftShader WebGL2 verification for Roadmap #8 (U3):
    48B SH3 packing/eval parity, SPZ v3 SH3 + flags decode, KHR_gaussian_splatting GLB
    (raw + spz_2 + security rejections), NearestFilter SH3 texture, live WebGL2 SH3
    color shift, foreground opaque mesh depth occlusion, and CompanionBridge == 60 lock.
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
      check('u3_bridge_still_60_methods', Object.keys(bridge).length === 60, String(Object.keys(bridge).length));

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
    - Sibling window.MiyukiVisualLabBridge while window.CompanionBridge stays strictly 60 methods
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
      // 1. CompanionBridge strictly 60 methods; sibling MiyukiVisualLabBridge installed cleanly
      const companionBridge = createCompanionBridge();
      check('u4_companion_bridge_locked_60', Object.keys(companionBridge).length === 60,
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
    - Thermal tier coupling & window.CompanionBridge strictly 60 methods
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
      // 1. Bridge lock: CompanionBridge strictly 60 methods
      check('f6_companion_bridge_locked_60', Object.keys(createCompanionBridge()).length === 60);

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


def test_v8_bp18_splat_worker_stale_ack_and_clear_releases_worker_and_buffers() -> None:
    """BP-18 regression: splatSortWorker.js must reply 'stale' on generation mismatch (zero workerBusy
    deadlock), and clearGaussianSplat() must terminate sortState.worker & shrink peak typed-array buffers."""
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
  <pre id="bp18-splat-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import { viewerState } from './src/state.js';
    import { sceneContext } from './src/scene.js';
    import {
      ensureGaussianSplatGroup,
      applySplatData,
      updateGaussianSplatSort,
      clearGaussianSplat,
      getGaussianSplatDiagnostics,
    } from './src/gaussianSplat.js';

    const results = { passed: 0, total: 0, failures: [] };
    function check(name, cond, detail = '') {
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(`${name}${detail ? ': ' + detail : ''}`);
    }

    function makeCloud(n) {
      const positions = new Float32Array(n * 3);
      const scales = new Float32Array(n * 3);
      const rotations = new Float32Array(n * 4);
      const colors = new Float32Array(n * 4);
      for (let i = 0; i < n; i++) {
        positions[i * 3] = ((i % 64) - 32) * 0.05;
        positions[i * 3 + 1] = Math.floor(i / 64) * 0.05;
        positions[i * 3 + 2] = -2.0 - (i % 13) * 0.04;
        scales[i * 3] = scales[i * 3 + 1] = scales[i * 3 + 2] = 0.03;
        rotations[i * 4 + 3] = 1.0;
        colors[i * 4] = 0.6; colors[i * 4 + 1] = 0.7; colors[i * 4 + 2] = 0.9; colors[i * 4 + 3] = 0.85;
      }
      return { count: n, positions, scales, rotations, colors };
    }

    async function run() {
      try {
        // 1. Direct splatSortWorker.js stale generation ack test (must reply 'stale' & return transferred buffer!)
        const directWorker = new Worker('./src/splatSortWorker.js');
        const staleReply = await new Promise((resolve, reject) => {
          const timer = setTimeout(() => reject(new Error('splatSortWorker deadlocked on generation mismatch')), 3000);
          directWorker.onmessage = (e) => {
            clearTimeout(timer);
            resolve(e.data);
          };
          directWorker.onerror = (err) => {
            clearTimeout(timer);
            reject(err);
          };
          directWorker.postMessage({ type: 'init', generation: 2, count: 8, positions: new Float32Array(24) });
          const outBuf = new Float32Array(8);
          directWorker.postMessage(
            { type: 'sort', generation: 1, cx: 0, cy: 0, cz: 1, dx: 0, dy: 0, dz: -1, outBuffer: outBuf },
            [outBuf.buffer]
          );
        });
        directWorker.terminate();
        check('bp18_worker_replies_stale_on_mismatch',
          staleReply && staleReply.type === 'stale' && staleReply.generation === 1 && staleReply.indices instanceof Float32Array,
          JSON.stringify(staleReply));

        // 2. Rapid generation swap in gaussianSplat.js must recover cleanly without freezing workerBusy
        sceneContext.scene = new THREE.Scene();
        const cam = new THREE.PerspectiveCamera(45, 16 / 9, 0.1, 100);
        cam.position.set(0, 1.2, 2.0);
        sceneContext.camera = cam;

        const grp = ensureGaussianSplatGroup();
        grp.visible = true;

        applySplatData(makeCloud(4096));
        updateGaussianSplatSort(cam, false);
        // Immediately replace cloud with new generation while first sort is in flight
        applySplatData(makeCloud(3072));
        cam.position.set(0.4, 1.3, 1.8);
        updateGaussianSplatSort(cam, false);

        for (let w = 0; w < 50 && (getGaussianSplatDiagnostics().workerCompletedSorts < 1 || getGaussianSplatDiagnostics().workerBusy); w++) {
          await fetch('/__wall_sleep?w=' + w);
        }
        const diagActive = getGaussianSplatDiagnostics();
        check('bp18_worker_recovers_after_rapid_swap',
          diagActive.workerActive === true &&
          diagActive.workerBusy === false &&
          diagActive.workerCompletedSorts >= 1 &&
          diagActive.capacity >= 4096,
          JSON.stringify(diagActive));

        // 3. clearGaussianSplat() must terminate sortState.worker & release peak 4096+ typed-array buffers
        clearGaussianSplat();
        const diagCleared = getGaussianSplatDiagnostics();
        check('bp18_clear_terminates_worker',
          diagCleared.workerActive === false && diagCleared.workerBusy === false,
          JSON.stringify(diagCleared));
        check('bp18_clear_releases_peak_buffers',
          diagCleared.capacity <= 600 && diagCleared.count === 600,
          JSON.stringify(diagCleared));
      } catch (err) {
        results.total++;
        results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
      }
      document.getElementById('bp18-splat-results').textContent = JSON.stringify(results);
    }

    run();
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__bp18_splat_runner.html",
        {"/__bp18_splat_runner.html": runner_html.encode("utf-8")},
        virtual_time_budget_ms=8000,
    )
    payload = _extract_pre_json(dom, "bp18-splat-results")
    assert payload["failures"] == [], f"BP-18 splat worker V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 4

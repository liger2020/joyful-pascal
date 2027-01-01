"""Core Android 3D WebView viewer contracts: static ES import graph, offline hygiene, V8 ES module unit contracts, live SwiftShader WebGL2 boot, and F8 longevity/eco tiers."""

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

      // 5. bridge.js (60 methods: 61 prior minus retired v1 alias setCameraView + sanitization/clamping)
      const bridge = createCompanionBridge();
      const expectedMethods = __EXPECTED_METHODS__;
      check('bridge_method_count', expectedMethods.length === 60, String(expectedMethods.length));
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
      bridge.setCameraPreset('full');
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


def test_v8_bp11_postfx_dummy_depth_survives_init_resize_and_pagehide_disposes() -> None:
    """BP-11 regression: dummyDepthTex must NOT be disposed on init/resize, tArDepth must stay
    non-null on non-AR frames, and window pagehide must invoke disposePostFx and clearGaussianSplat."""
    main_src = (SRC_DIR / "main.js").read_text(encoding="utf-8")
    assert "window.addEventListener('pagehide', disposePostFx" in main_src
    assert "window.addEventListener('pagehide', clearGaussianSplat" in main_src

    index_html = (VIEWER_DIR / "index.html").read_text(encoding="utf-8")
    stub_js = """
    window.__pageErrors = [];
    window.addEventListener('error', (e) => window.__pageErrors.push(String(e.message || e)));
    window.addEventListener('unhandledrejection', (e) => window.__pageErrors.push(String(e.reason || e)));
    window.AndroidBridge = {
      onBridgeReady() {}, onModelLoaded() {}, onModelError() {},
      onAvatarTouched() {}, onVrmaDanceStateChanged() {}, onVrmaDanceError() {}, onSnapshotCaptured() {}
    };
"""
    probe_js = """
    import { sceneContext } from './src/scene.js';
    import { viewerState } from './src/state.js';
    import { renderSceneWithPostFx, resizePostFx, getPostFxDiagnostics } from './src/postfx.js';

    async function runBp11Probe() {
      const checks = {};
      const outEl = document.getElementById('bp11-results');
      const flush = (extra = {}) => {
        outEl.textContent = JSON.stringify({ checks, pageErrors: window.__pageErrors, ...extra });
      };
      try {
        for (let i = 0; i < 40 && (!sceneContext.renderer || !window.CompanionBridge); i++) {
          await new Promise((r) => setTimeout(r, 25));
        }
        const { renderer, scene, camera } = sceneContext;
        const gl = renderer ? renderer.getContext() : null;

        // 1. Frame 1 non-AR render: dummyDepthTex must survive ensureInitialized -> allocateTargets!
        viewerState.arDepthOcclusion = { enabled: false, texture: null };
        const ranFrame1 = renderSceneWithPostFx(renderer, scene, camera);
        const diag1 = getPostFxDiagnostics();
        const glErr1 = gl ? gl.getError() : -1;
        checks.ranFrame1 = ranFrame1 === true;
        checks.frame1HasDummyDepthTex = diag1.hasDummyDepthTex === true;
        checks.frame1ArDepthNonNull = diag1.arDepthUniformNonNull === true;
        checks.frame1ArDepthIsDummy = diag1.arDepthUniformIsDummy === true;
        checks.frame1GlError = glErr1;

        // 2. Resize viewport & render frame 2: dummyDepthTex must remain valid/undisposed across resize!
        const nextW = diag1.width === 640 ? 800 : 640;
        const nextH = diag1.height === 360 ? 450 : 360;
        renderer.setSize(nextW, nextH, false);
        resizePostFx();
        const diagAfterResize = getPostFxDiagnostics();
        const ranFrame2 = renderSceneWithPostFx(renderer, scene, camera);
        const diag2 = getPostFxDiagnostics();
        const glErr2 = gl ? gl.getError() : -1;
        checks.resizePreservesDummyDepthTex = diagAfterResize.hasDummyDepthTex === true;
        checks.ranFrame2 = ranFrame2 === true;
        checks.frame2HasDummyDepthTex = diag2.hasDummyDepthTex === true;
        checks.frame2ArDepthNonNull = diag2.arDepthUniformNonNull === true;
        checks.frame2ArDepthIsDummy = diag2.arDepthUniformIsDummy === true;
        checks.frame2GlError = glErr2;

        // 3. pagehide event must trigger both disposePostFx() and clearGaussianSplat()
        const splatTokenBefore = viewerState.gaussianSplatLoadToken || 0;
        window.dispatchEvent(new Event('pagehide'));
        const diagAfterHide = getPostFxDiagnostics();
        const splatTokenAfter = viewerState.gaussianSplatLoadToken || 0;
        checks.pagehideDisposedPostFx =
          diagAfterHide.initialized === false &&
          diagAfterHide.supported === false &&
          diagAfterHide.hasDummyDepthTex === false &&
          diagAfterHide.arDepthUniformNonNull === false;
        checks.pagehideClearedGaussianSplat = splatTokenAfter > splatTokenBefore;
        flush();
      } catch (err) {
        flush({ probeError: String(err && err.stack ? err.stack : err) });
      }
    }

    if (document.readyState === 'complete') {
      runBp11Probe();
    } else {
      window.addEventListener('load', runBp11Probe);
    }
"""
    test_html = index_html.replace(
        "</head>", '  <script src="/__bp11_stub.js"></script>\n</head>'
    ).replace(
        "</body>", '  <pre id="bp11-results"></pre>\n  <script type="module" src="/__bp11_probe.js"></script>\n</body>'
    )
    dom = _run_headless_dom(
        "/__bp11_test.html",
        {
            "/__bp11_test.html": test_html.encode("utf-8"),
            "/__bp11_stub.js": stub_js.encode("utf-8"),
            "/__bp11_probe.js": probe_js.encode("utf-8"),
        },
        virtual_time_budget_ms=6000,
    )
    out = _extract_pre_json(dom, "bp11-results")
    assert out.get("probeError") is None, f"BP-11 probe threw: {out}"
    assert out["pageErrors"] == [], f"Unexpected page errors: {out['pageErrors']}"
    c = out["checks"]
    assert c["ranFrame1"] is True, f"PostFX did not run on frame 1: {c}"
    assert c["frame1HasDummyDepthTex"] is True, f"dummyDepthTex disposed during init: {c}"
    assert c["frame1ArDepthNonNull"] is True and c["frame1ArDepthIsDummy"] is True, f"tArDepth null on frame 1: {c}"
    assert c["frame1GlError"] == 0, f"WebGL error on frame 1: {c}"
    assert c["resizePreservesDummyDepthTex"] is True, f"dummyDepthTex disposed on resize: {c}"
    assert c["ranFrame2"] is True and c["frame2HasDummyDepthTex"] is True, f"Frame 2 post-resize failed: {c}"
    assert c["frame2ArDepthNonNull"] is True and c["frame2ArDepthIsDummy"] is True, f"tArDepth null after resize: {c}"
    assert c["frame2GlError"] == 0, f"WebGL error after resize: {c}"
    assert c["pagehideDisposedPostFx"] is True, f"pagehide did not dispose PostFX: {c}"
    assert c["pagehideClearedGaussianSplat"] is True, f"pagehide did not invoke clearGaussianSplat: {c}"

"""Android 3D WebView avatar articulation, ARKit-52 lip-sync coarticulation, Wardrobe 2.0 Fabric Studio / modular accessories / SpringBone colliders, U5 live pose mirror, and U7 motion matching."""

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


def test_u7_motion_matching_and_ar_depth_v8():
    """Round 2 (#40 / U7): verifies JS 24D KD-tree, SO(3) critically-damped inertializer, clamped surface contact IK, AR depth occlusion texture, and 60-method CompanionBridge lock."""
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
      check('u7_companion_bridge_locked_60', Object.keys(compBridge).length === 60);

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


def test_v8_bp17_mtoon_v1_factor_rim_tuning_and_bp18_wardrobe_midload_swap() -> None:
    """BP-17 & BP-18 regression: real @pixiv/three-vrm v3 MToonMaterial *Factor rim properties
    must be applied by loader.js & pbrStyle.js, and wardrobeStudio.js must preserve custom .glb
    slot bindings when switching avatars mid-load."""
    test_glb = _build_minimal_test_accessory_glb()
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
  <pre id="bp17-18-results"></pre>
  <script type="module">
    import * as THREE from 'three';
    import { MToonMaterial } from '@pixiv/three-vrm';
    import { viewerState, boneMap } from './src/state.js';
    import { applyDefaultMToonRimTuning } from './src/loader.js';
    import { applyAnimeMToonRimDefaults } from './src/pbrStyle.js';
    import {
      setModularAccessory,
      detachWardrobeStudioFromCurrentAvatar,
      reattachWardrobeStudioToCurrentAvatar,
      getWardrobeStudioDiagnostics,
    } from './src/wardrobeStudio.js';

    const results = { passed: 0, total: 0, failures: [] };
    function check(name, cond, detail = '') {
      results.total++;
      if (cond) results.passed++;
      else results.failures.push(`${name}${detail ? ': ' + detail : ''}`);
    }

    async function run() {
      try {
        // 1. BP-17: Real @pixiv/three-vrm v3 MToonMaterial uses *Factor properties (NOT VRM 0.x names)
        const miyukiMat = new MToonMaterial();
        check('bp17_vrm3_has_factor_props',
          miyukiMat.parametricRimColorFactor !== undefined &&
          miyukiMat.parametricRimFresnelPowerFactor !== undefined &&
          miyukiMat.parametricRimLiftFactor !== undefined &&
          miyukiMat.rimLightingMixFactor !== undefined &&
          miyukiMat.parametricRimColor === undefined);

        applyDefaultMToonRimTuning(miyukiMat, true);
        check('bp17_loader_miyuki_rim_color', miyukiMat.parametricRimColorFactor.getHex() === 0x6ee7b7,
          miyukiMat.parametricRimColorFactor.getHexString());
        check('bp17_loader_miyuki_fresnel', Math.abs(miyukiMat.parametricRimFresnelPowerFactor - 4.2) < 1e-4,
          String(miyukiMat.parametricRimFresnelPowerFactor));
        check('bp17_loader_miyuki_lift', Math.abs(miyukiMat.parametricRimLiftFactor - 0.08) < 1e-4,
          String(miyukiMat.parametricRimLiftFactor));
        check('bp17_loader_miyuki_mix', Math.abs(miyukiMat.rimLightingMixFactor - 0.65) < 1e-4,
          String(miyukiMat.rimLightingMixFactor));

        const guestMat = new MToonMaterial();
        applyDefaultMToonRimTuning(guestMat, false);
        check('bp17_loader_guest_rim_color', guestMat.parametricRimColorFactor.getHex() === 0xf1f5f9,
          guestMat.parametricRimColorFactor.getHexString());

        // Also verify pbrStyle.applyAnimeMToonRimDefaults mutates *Factor properties on a real MToonMaterial mesh
        const pbrRoot = new THREE.Group();
        pbrRoot.name = 'custom_guest_avatar';
        const pbrMat = new MToonMaterial();
        pbrMat.name = 'Body_Mat';
        pbrMat.parametricRimColorFactor.setHex(0x000000);
        pbrMat.parametricRimFresnelPowerFactor = 1.0;
        pbrMat.parametricRimLiftFactor = 0.0;
        pbrMat.rimLightingMixFactor = 0.0;
        const pbrMesh = new THREE.Mesh(new THREE.BoxGeometry(0.5, 0.5, 0.5), pbrMat);
        pbrRoot.add(pbrMesh);
        applyAnimeMToonRimDefaults(pbrRoot, 'custom_guest.vrm');
        check('bp17_pbrstyle_applies_factor_props',
          pbrMat.parametricRimFresnelPowerFactor > 3.0 &&
          pbrMat.rimLightingMixFactor >= 0.60,
          `fresnel=${pbrMat.parametricRimFresnelPowerFactor}, mix=${pbrMat.rimLightingMixFactor}`);
        pbrMesh.geometry.dispose();
        pbrMat.dispose();
        miyukiMat.dispose();
        guestMat.dispose();

        // 2. BP-18: wardrobeStudio mid-load avatar swap must preserve custom .glb slot binding
        const avatar1 = new THREE.Group();
        avatar1.name = 'Avatar_One';
        const head1 = new THREE.Object3D();
        avatar1.add(head1);
        viewerState.currentModelRoot = avatar1;
        boneMap.head = head1;

        // Start async custom .glb load on Avatar 1 (does NOT await before avatar swap!)
        const inFlightPromise = setModularAccessory('Headwear', '/__test_accessory.glb');
        check('bp18_binding_persisted_before_await',
          getWardrobeStudioDiagnostics().slotBindings.Headwear === '/__test_accessory.glb',
          JSON.stringify(getWardrobeStudioDiagnostics().slotBindings));

        // Immediately switch to Avatar 2 while Avatar 1's load is still in flight
        detachWardrobeStudioFromCurrentAvatar();
        const avatar2 = new THREE.Group();
        avatar2.name = 'Avatar_Two';
        const head2 = new THREE.Object3D();
        avatar2.add(head2);
        viewerState.currentModelRoot = avatar2;
        boneMap.head = head2;
        reattachWardrobeStudioToCurrentAvatar();

        // Wait for both stale Avatar 1 load (rejected cleanly) and reattached Avatar 2 load to settle
        await inFlightPromise;
        for (let i = 0; i < 40 && getWardrobeStudioDiagnostics().activeSlotIds.Headwear !== '/__test_accessory.glb'; i++) {
          await fetch('/__wall_sleep?w=' + i);
        }
        const diagAfterSwap = getWardrobeStudioDiagnostics();
        check('bp18_midload_swap_preserved_binding',
          diagAfterSwap.slotBindings.Headwear === '/__test_accessory.glb',
          JSON.stringify(diagAfterSwap));
        check('bp18_midload_swap_mounted_on_new_avatar',
          diagAfterSwap.activeSlotIds.Headwear === '/__test_accessory.glb' &&
          diagAfterSwap.activeLayerCount >= 1,
          JSON.stringify(diagAfterSwap));

        detachWardrobeStudioFromCurrentAvatar();
        viewerState.currentModelRoot = null;
      } catch (err) {
        results.total++;
        results.failures.push('uncaught: ' + (err && err.stack ? err.stack : String(err)));
      }
      document.getElementById('bp17-18-results').textContent = JSON.stringify(results);
    }

    run();
  </script>
</body>
</html>
"""
    dom = _run_headless_dom(
        "/__bp17_18_runner.html",
        {
            "/__bp17_18_runner.html": runner_html.encode("utf-8"),
            "/__test_accessory.glb": test_glb,
        },
        virtual_time_budget_ms=6000,
    )
    payload = _extract_pre_json(dom, "bp17-18-results")
    assert payload["failures"] == [], f"BP-17/BP-18 V8 checks failed: {payload['failures']}"
    assert payload["passed"] == payload["total"] and payload["total"] >= 9

"""Android 3D WebView immersion & interactive experiences: Phase 3A interactive play & AR walk, C1 Socratic Holo Chalk Board, C14 Mood Weather engine, and U16 Cinema MV & Photo 2.0."""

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
        check('c1_bridge_60_methods', expectedMethods.length === 60 && expectedMethods.every((m) => typeof bridge[m] === 'function'));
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


def test_c14_mood_weather_engine_v8():
    """Round 1 (#42 / C14): verifies Three.js Mood Weather particles, thermal scaling, AR hiding, clamped SH3 tint, and 60-method CompanionBridge lock."""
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
      check('c14_companion_bridge_locked_60', Object.keys(compBridge).length === 60);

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
      // 1. CompanionBridge stays strictly locked at 60 methods; U16 uses sibling window.MiyukiCinemaBridge
      const compBridge = installCompanionBridge();
      const cinBridge = installCinemaBridge();
      check('u16_companion_bridge_locked_60', Object.keys(compBridge).length === 60, String(Object.keys(compBridge).length));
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

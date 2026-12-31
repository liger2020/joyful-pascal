/**
 * World-aligned bone solver, procedural finger curls, look-at IK, blink/viseme scheduler, and 60-120Hz render loop.
 * @module animationLoop
 */
import * as THREE from 'three';
import {
  viewerState,
  boneMap,
  boneInitQuats,
  boneWorldQuats,
  boneAnglesCurrent,
  boneAnglesGoal,
  morphTargetsCurrent,
  morphTargetsGoal,
  microExpressionOverrides,
  skinnedMeshes,
  animationActions,
  clipFingerCoverage,
} from './state.js';
import { sceneContext, updateRendererSize } from './scene.js';
import { renderSceneWithPostFx, resizePostFx } from './postfx.js';
import { updateContactShadows } from './contactShadow.js';
import {
  EMOTIONS,
  VISEMES,
  MICRO_EXPRESSIONS,
  DRAPE_MORPHS,
  MORPH_ALIASES,
  LIVELINESS_SCALES,
  applyArkit52FallbackWeights,
  ensureBoneAngleState,
  setBoneGoal,
} from './expressions.js';
import {
  fadeToAction,
  applyLookAtRotationDelta,
  applyAdditiveWorldDelta,
  restorePostMixerBoneOverrides,
} from './vrmaPlayer.js';
import { applyActivityState, computeEffectiveLightingState, LIGHT_TRANSITION_DURATION } from './rooms.js';
import { updateGaussianSplatSort } from './gaussianSplat.js';
import {
  HUMANOID_MIRROR_MAP,
  applyGroupMirrorToQuat,
  applyProceduralIdolPose,
  updateGroupDance,
} from './groupDance.js';
import { updateArWalk } from './arWalk.js';
import { updateInteractivePlay } from './interactivePlay.js';
import { updateDeskPhotoWallPulse } from './deskPhotoWall.js';
import {
  stepLipSyncCoarticulation,
  applyPostVrmArkitSpeech,
  isSpeechArticulationActive,
  getSpeechMicroAccents,
  getActiveArkitSpeechWeights,
} from './lipSyncCoarticulation.js';
import { stepWardrobeStudioColliders } from './wardrobeStudio.js';
import { updateHoloChalkBoard, syncHoloChalkBoardVisibility } from './holoChalkBoard.js';
import {
  applyLivePoseMirrorFrame,
  stepLivePoseFacialArbitration,
  applyPostVrmLiveArkit52,
  isLivePoseMirrorActive,
} from './livePoseMirror.js';
import { sampleSleepSanctuaryBreathPrimary } from './sleepSanctuary.js';
import {
  restoreBaseCameraBeforeControls,
  applyDeskWindow3DPostControls,
} from './deskWindowParallax.js';

const _vX = new THREE.Vector3(1, 0, 0);
const _vY = new THREE.Vector3(0, 1, 0);
const _vZ = new THREE.Vector3(0, 0, 1);
const _tmpAxis = new THREE.Vector3();
const _invWorldQ = new THREE.Quaternion();
const _qDelta = new THREE.Quaternion();
const _qAxis = new THREE.Quaternion();
const _vrmaScratchQuat = new THREE.Quaternion();
const _vrmaScratchVec = new THREE.Vector3();

const NO_FINGER_COVERAGE = Object.freeze({ left: false, right: false });
const LEFT_FINGER_GROUPS = Object.freeze({
  Thumb: ['leftThumbMetacarpal', 'leftThumbProximal', 'leftThumbDistal'],
  Index: ['leftIndexProximal', 'leftIndexIntermediate', 'leftIndexDistal'],
  Middle: ['leftMiddleProximal', 'leftMiddleIntermediate', 'leftMiddleDistal'],
  Ring: ['leftRingProximal', 'leftRingIntermediate', 'leftRingDistal'],
  Little: ['leftLittleProximal', 'leftLittleIntermediate', 'leftLittleDistal'],
});
const RIGHT_FINGER_GROUPS = Object.freeze({
  Thumb: ['rightThumbMetacarpal', 'rightThumbProximal', 'rightThumbDistal'],
  Index: ['rightIndexProximal', 'rightIndexIntermediate', 'rightIndexDistal'],
  Middle: ['rightMiddleProximal', 'rightMiddleIntermediate', 'rightMiddleDistal'],
  Ring: ['rightRingProximal', 'rightRingIntermediate', 'rightRingDistal'],
  Little: ['rightLittleProximal', 'rightLittleIntermediate', 'rightLittleDistal'],
});
const LEFT_FINGER_BONES = [
  ...LEFT_FINGER_GROUPS.Thumb, ...LEFT_FINGER_GROUPS.Index, ...LEFT_FINGER_GROUPS.Middle,
  ...LEFT_FINGER_GROUPS.Ring, ...LEFT_FINGER_GROUPS.Little,
];
const RIGHT_FINGER_BONES = [
  ...RIGHT_FINGER_GROUPS.Thumb, ...RIGHT_FINGER_GROUPS.Index, ...RIGHT_FINGER_GROUPS.Middle,
  ...RIGHT_FINGER_GROUPS.Ring, ...RIGHT_FINGER_GROUPS.Little,
];
const ALL_VRM_EXPRESSIONS = [...EMOTIONS, 'blink', ...VISEMES, ...MICRO_EXPRESSIONS, ...DRAPE_MORPHS];
const EXTRA_FALLBACK_MORPHS = [...MICRO_EXPRESSIONS, ...DRAPE_MORPHS];
const MORPH_ALIAS_ENTRIES = Object.entries(MORPH_ALIASES);
const _proceduralMicro = { cheekBlush: 0, softCatSmile: 0, sleepyHalfLid: 0, curiousPout: 0, yawnOpen: 0 };

/**
 * Applies character-space Euler rotations relative to the bone's rest quaternion.
 * Zero per-frame heap allocations via module-level scratch quaternion & axis vector.
 * @param {string} boneName
 * @param {number} rx
 * @param {number} ry
 * @param {number} rz
 */
export function applyCharacterSpaceRotation(boneName, rx, ry, rz) {
  const bone = boneMap[boneName];
  const initQ = boneInitQuats[boneName];
  const worldQ = boneWorldQuats[boneName];
  if (!bone || !initQ || !worldQ) return;

  _invWorldQ.copy(worldQ).invert();
  _qDelta.identity();

  if (Math.abs(rx) > 1e-5) {
    _tmpAxis.copy(_vX).applyQuaternion(_invWorldQ).normalize();
    _qAxis.setFromAxisAngle(_tmpAxis, rx);
    _qDelta.multiply(_qAxis);
  }
  if (Math.abs(ry) > 1e-5) {
    _tmpAxis.copy(_vY).applyQuaternion(_invWorldQ).normalize();
    _qAxis.setFromAxisAngle(_tmpAxis, ry);
    _qDelta.multiply(_qAxis);
  }
  if (Math.abs(rz) > 1e-5) {
    _tmpAxis.copy(_vZ).applyQuaternion(_invWorldQ).normalize();
    _qAxis.setFromAxisAngle(_tmpAxis, rz);
    _qDelta.multiply(_qAxis);
  }

  bone.quaternion.copy(initQ).multiply(_qDelta);
}

function setRightFingerCurl(fingerName, curlAngle, spreadY = 0) {
  const bones = RIGHT_FINGER_GROUPS[fingerName];
  if (!bones) return;
  for (let idx = 0; idx < bones.length; idx++) {
    const bName = bones[idx];
    if (ensureBoneAngleState(bName)) {
      boneAnglesGoal[bName].z = curlAngle * (idx === 0 ? 0.45 : 0.35);
      boneAnglesGoal[bName].y = idx === 0 ? spreadY : 0;
      boneAnglesGoal[bName].x = 0;
    }
  }
}

function setLeftFingerCurl(fingerName, curlAngle, spreadY = 0) {
  const bones = LEFT_FINGER_GROUPS[fingerName];
  if (!bones) return;
  for (let idx = 0; idx < bones.length; idx++) {
    const bName = bones[idx];
    if (ensureBoneAngleState(bName)) {
      boneAnglesGoal[bName].z = -curlAngle * (idx === 0 ? 0.45 : 0.35);
      boneAnglesGoal[bName].y = idx === 0 ? -spreadY : 0;
      boneAnglesGoal[bName].x = 0;
    }
  }
}

function applyCascadingFingerGoals(t, applyLeft, applyRight) {
  const fingerBreath = Math.sin(t * 2.0) * 0.02;
  if (applyLeft) {
    setLeftFingerCurl('Thumb', 0.24 + fingerBreath * 0.5, 0.08);
    setLeftFingerCurl('Index', 0.28 + fingerBreath, 0);
    setLeftFingerCurl('Middle', 0.38 + fingerBreath, 0);
    setLeftFingerCurl('Ring', 0.48 + fingerBreath, 0);
    setLeftFingerCurl('Little', 0.58 + fingerBreath, 0);
  }
  if (applyRight) {
    setRightFingerCurl('Thumb', 0.24 + fingerBreath * 0.5, 0.08);
    setRightFingerCurl('Index', 0.28 + fingerBreath, 0);
    setRightFingerCurl('Middle', 0.38 + fingerBreath, 0);
    setRightFingerCurl('Ring', 0.48 + fingerBreath, 0);
    setRightFingerCurl('Little', 0.58 + fingerBreath, 0);
  }
}

function lerpAndApplyFingerList(bones, fingerLerp) {
  for (let i = 0; i < bones.length; i++) {
    const bName = bones[i];
    const cur = boneAnglesCurrent[bName];
    const goal = boneAnglesGoal[bName];
    if (!cur || !goal) continue;
    cur.x = THREE.MathUtils.lerp(cur.x, goal.x, fingerLerp);
    cur.y = THREE.MathUtils.lerp(cur.y, goal.y, fingerLerp);
    cur.z = THREE.MathUtils.lerp(cur.z, goal.z, fingerLerp);
    applyCharacterSpaceRotation(bName, cur.x, cur.y, cur.z);
  }
}

function lerpAndApplyFingerBones(dt, applyLeft, applyRight) {
  const fingerLerp = Math.min(1.0, dt * 10.0);
  if (applyLeft) lerpAndApplyFingerList(LEFT_FINGER_BONES, fingerLerp);
  if (applyRight) lerpAndApplyFingerList(RIGHT_FINGER_BONES, fingerLerp);
}

const clock = new THREE.Clock();
let elapsedTime = 0;
let nextTalkStep = 0;
let nextBlinkTime = 2.6;
let blinkTimer = -1;
let blinkDuration = 0.15;
let pendingDoubleBlink = false;
let doubleBlinkPauseTimer = 0;

let currentLookAtYaw = 0.0;
let currentLookAtPitch = 0.0;
let eyeLookAtYaw = 0.0;
let eyeLookAtPitch = 0.0;
let chestLookAtYaw = 0.0;
let chestLookAtPitch = 0.0;
let saccadeOffsetYaw = 0.0;
let saccadeOffsetPitch = 0.0;
let nextSaccadeTime = 1.2;

/**
 * Advances lighting transitions, skeletal mixer, additive motion layers, look-at IK, blink, visemes, and SpringBones.
 * @param {number} dt
 */
export function updateProceduralAnimation(dt) {
  if (!viewerState.isPoseFrozen) {
    elapsedTime += dt;
  }
  const t = elapsedTime;
  const liveliness = LIVELINESS_SCALES[viewerState.livelinessPreset] || 1.0;

  const { hemiLight, keyLight, fillLight, rimLight, camera, controls } = sceneContext;

  if (viewerState.lightGoalState && viewerState.lightStartState && hemiLight && keyLight && fillLight && rimLight) {
    viewerState.lightTransitionElapsed += dt;
    const rawAlpha = Math.min(1.0, viewerState.lightTransitionElapsed / LIGHT_TRANSITION_DURATION);
    const alpha = rawAlpha * rawAlpha * (3.0 - 2.0 * rawAlpha);
    hemiLight.color.lerpColors(viewerState.lightStartState.hemiColor, viewerState.lightGoalState.hemiColor, alpha);
    hemiLight.groundColor.lerpColors(viewerState.lightStartState.hemiGround, viewerState.lightGoalState.hemiGround, alpha);
    hemiLight.intensity = THREE.MathUtils.lerp(viewerState.lightStartState.hemiIntensity, viewerState.lightGoalState.hemiIntensity, alpha);
    keyLight.color.lerpColors(viewerState.lightStartState.keyColor, viewerState.lightGoalState.keyColor, alpha);
    keyLight.intensity = THREE.MathUtils.lerp(viewerState.lightStartState.keyIntensity, viewerState.lightGoalState.keyIntensity, alpha);
    keyLight.position.lerpVectors(viewerState.lightStartState.keyPos, viewerState.lightGoalState.keyPos, alpha);
    fillLight.color.lerpColors(viewerState.lightStartState.fillColor, viewerState.lightGoalState.fillColor, alpha);
    fillLight.intensity = THREE.MathUtils.lerp(viewerState.lightStartState.fillIntensity, viewerState.lightGoalState.fillIntensity, alpha);
    fillLight.position.lerpVectors(viewerState.lightStartState.fillPos, viewerState.lightGoalState.fillPos, alpha);
    rimLight.color.lerpColors(viewerState.lightStartState.rimColor, viewerState.lightGoalState.rimColor, alpha);
    rimLight.intensity = THREE.MathUtils.lerp(viewerState.lightStartState.rimIntensity, viewerState.lightGoalState.rimIntensity, alpha);
    rimLight.position.lerpVectors(viewerState.lightStartState.rimPos, viewerState.lightGoalState.rimPos, alpha);
    if (rawAlpha >= 1.0) {
      viewerState.lightGoalState = null;
      viewerState.lightStartState = null;
    }
  }

  if (!viewerState.cinemaCameraOverride && viewerState.cameraTransitionTimer > 0 && viewerState.cameraGoalPos && viewerState.cameraGoalTarget && camera && controls) {
    viewerState.cameraTransitionTimer -= dt;
    const camLerp = Math.min(1.0, dt * 7.5);
    camera.position.lerp(viewerState.cameraGoalPos, camLerp);
    controls.target.lerp(viewerState.cameraGoalTarget, camLerp);
  }

  // Smooth live AR desk light estimation without re-baking PMREM on sensor ticks (runs even when pose is frozen)
  if (
    (viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode') &&
    viewerState.arLightEstimate &&
    viewerState.arLightEstimate.active &&
    !viewerState.lightGoalState &&
    viewerState.baseEnvironmentLighting &&
    hemiLight && keyLight && fillLight && rimLight
  ) {
    const arTarget = computeEffectiveLightingState(viewerState.baseEnvironmentLighting);
    const arAlpha = Math.min(1.0, dt * 4.5);
    hemiLight.color.lerp(arTarget.hemiColor, arAlpha);
    hemiLight.intensity = THREE.MathUtils.lerp(hemiLight.intensity, arTarget.hemiIntensity, arAlpha);
    keyLight.color.lerp(arTarget.keyColor, arAlpha);
    keyLight.intensity = THREE.MathUtils.lerp(keyLight.intensity, arTarget.keyIntensity, arAlpha);
    fillLight.color.lerp(arTarget.fillColor, arAlpha);
    fillLight.intensity = THREE.MathUtils.lerp(fillLight.intensity, arTarget.fillIntensity, arAlpha);
    rimLight.color.lerp(arTarget.rimColor, arAlpha);
    rimLight.intensity = THREE.MathUtils.lerp(rimLight.intensity, arTarget.rimIntensity, arAlpha);
    if (sceneContext.scene && sceneContext.scene.environment) {
      const luxNorm = Number.isFinite(viewerState.arLightEstimate.luxNormalized)
        ? THREE.MathUtils.clamp(viewerState.arLightEstimate.luxNormalized, 0.0, 1.0)
        : 0.5;
      const targetEnvInt = THREE.MathUtils.lerp(0.50, 1.25, luxNorm);
      const curEnvInt = Number.isFinite(sceneContext.scene.environmentIntensity)
        ? sceneContext.scene.environmentIntensity
        : 0.85;
      sceneContext.scene.environmentIntensity = THREE.MathUtils.lerp(curEnvInt, targetEnvInt, arAlpha);
    }
  }

  syncHoloChalkBoardVisibility();
  if (viewerState.isPoseFrozen) return;

  if (viewerState.gestureAutoResetTimer > 0) {
    viewerState.gestureAutoResetTimer -= dt;
    if (viewerState.gestureAutoResetTimer <= 0) {
      viewerState.activeGesture = 'Idle';
      if (!(viewerState.groupDance && viewerState.groupDance.isActive)) {
        if (viewerState.hasExplicitActivity) {
          applyActivityState(viewerState.currentActivity);
        } else if (animationActions['Idle']) {
          fadeToAction('Idle', 0.25);
        }
      }
    }
  }

  if (viewerState.headPatTimer > 0) viewerState.headPatTimer -= dt;
  if (viewerState.explicitVisemeTimer > 0) viewerState.explicitVisemeTimer -= dt;

  viewerState.speakingBlend = THREE.MathUtils.lerp(
    viewerState.speakingBlend,
    viewerState.isSpeaking ? 1.0 : 0.0,
    Math.min(1.0, dt * 8.0)
  );
  viewerState.listeningIntensityCurrent = THREE.MathUtils.lerp(
    viewerState.listeningIntensityCurrent,
    viewerState.isListening ? viewerState.listeningIntensity : 0.0,
    Math.min(1.0, dt * 10.0)
  );
  viewerState.thinkingBlend = THREE.MathUtils.lerp(
    viewerState.thinkingBlend,
    viewerState.isThinking ? 1.0 : 0.0,
    Math.min(1.0, dt * 6.5)
  );
  viewerState.headpatBlend = THREE.MathUtils.lerp(
    viewerState.headpatBlend,
    viewerState.headPatTimer > 0 ? 1.0 : 0.0,
    Math.min(1.0, dt * 8.0)
  );

  if (!viewerState.currentModelRoot) return;

  // Restore any post-mixer bone overrides from the previous frame BEFORE mixer evaluation
  // so constant tracks (e.g. Idle lower arms) and untracked bones never accumulate or stick.
  restorePostMixerBoneOverrides();

  const breathPrimary = sampleSleepSanctuaryBreathPrimary(dt, t);
  const swaySlow = Math.sin(t * 0.71) * 0.008 + Math.sin(t * 0.37 + 1.2) * 0.004;

  const currentVRM = viewerState.currentVRM;
  const _vrmaTmpQuat = _vrmaScratchQuat;
  const _vrmaTmpVec = _vrmaScratchVec;
  if (viewerState.groupDance && viewerState.groupDance.isActive) {
    updateGroupDance(dt);
  } else if (viewerState.isVrmaDanceActive && viewerState.vrmaMixer && currentVRM && currentVRM.humanoid) {
    viewerState.vrmaMixer.update(dt * viewerState.vrmaDanceSpeed);
    currentVRM.humanoid.resetNormalizedPose();

    const isVrm0 = currentVRM.meta && currentVRM.meta.metaVersion === '0';
    const isMirrored = Boolean(viewerState.isDanceMirrored);
    for (let i = 0; i < viewerState.vrmaBoneEntries.length; i++) {
      const entry = viewerState.vrmaBoneEntries[i];
      const targetBone = isMirrored ? (HUMANOID_MIRROR_MAP[entry.humanBone] || entry.humanBone) : entry.humanBone;
      const normNode = currentVRM.humanoid.getNormalizedBoneNode(targetBone);
      if (!normNode) continue;

      _vrmaTmpQuat
        .copy(entry.parentRestWorld)
        .multiply(entry.node.quaternion)
        .multiply(entry.invRestLocal)
        .multiply(entry.invParentRestWorld);
      if (isVrm0) {
        _vrmaTmpQuat.x = -_vrmaTmpQuat.x;
        _vrmaTmpQuat.z = -_vrmaTmpQuat.z;
      }
      if (isMirrored) {
        applyGroupMirrorToQuat(_vrmaTmpQuat, _vrmaTmpQuat);
      }
      normNode.quaternion.copy(_vrmaTmpQuat);

      if (entry.humanBone === 'hips' && entry.hasPositionTrack && viewerState.vrmaHipsRestNormPos) {
        const scale = viewerState.vrmaHipsNormHeight / Math.max(0.2, entry.hipsRestY);
        _vrmaTmpVec.copy(entry.node.position).sub(entry.hipsRestPos).multiplyScalar(scale);
        if (isVrm0) {
          _vrmaTmpVec.x = -_vrmaTmpVec.x;
          _vrmaTmpVec.z = -_vrmaTmpVec.z;
        }
        if (isMirrored) {
          _vrmaTmpVec.x = -_vrmaTmpVec.x;
        }
        normNode.position.copy(viewerState.vrmaHipsRestNormPos).add(_vrmaTmpVec);
      }
    }
    currentVRM.humanoid.update();
  } else if (viewerState.isLivePoseMirrorActive) {
    applyLivePoseMirrorFrame(dt);
  } else if (viewerState.isSoloPracticeDanceActive && currentVRM && currentVRM.humanoid) {
    currentVRM.humanoid.autoUpdateHumanBones = true;
    viewerState.soloPracticeElapsedSec += dt * (viewerState.vrmaDanceSpeed || 1.0);
    applyProceduralIdolPose(currentVRM, viewerState.soloPracticeElapsedSec, Boolean(viewerState.isDanceMirrored));
  } else if (viewerState.animationMixer && viewerState.currentAction) {
    viewerState.animationMixer.update(dt);
    const cov = clipFingerCoverage[viewerState.currentActionName] || NO_FINGER_COVERAGE;
    const needLeft = !cov.left;
    const needRight = !cov.right && viewerState.activeGesture !== 'Peace' && viewerState.activeGesture !== 'Think';
    if (needLeft || needRight) {
      applyCascadingFingerGoals(t, needLeft, needRight);
      lerpAndApplyFingerBones(dt, needLeft, needRight);
    }

    applyAdditiveWorldDelta('spine', breathPrimary * 0.45 * liveliness, 0, swaySlow * 0.5 * liveliness);
    applyAdditiveWorldDelta('chest', breathPrimary * 0.85 * liveliness, 0, 0);
    applyAdditiveWorldDelta('upperChest', breathPrimary * 0.65 * liveliness, 0, 0);
    applyAdditiveWorldDelta(
      'head',
      -breathPrimary * 0.35 * liveliness,
      Math.sin(t * 0.43) * 0.018 * liveliness,
      Math.cos(t * 0.57) * 0.014 * liveliness
    );

    if (viewerState.speakingBlend > 0.01) {
      const isAsmrSpeaking = (viewerState.hasExplicitActivity && viewerState.currentActivity === 'AsmrHeadRest') ||
        viewerState.currentActionName === 'Desk_HeadRest_ASMR_Loop';
      const asmrHeadScale = isAsmrSpeaking ? 0.12 : 1.0;
      const spk = viewerState.speakingBlend * liveliness;
      const beatHeadPitch = (Math.sin(t * 5.3) * 0.022 + Math.sin(t * 3.1) * 0.015) * spk * asmrHeadScale;
      const beatHeadRoll = Math.sin(t * 2.41) * 0.025 * spk * asmrHeadScale;
      applyAdditiveWorldDelta('chest', Math.sin(t * 3.7) * 0.012 * spk * (isAsmrSpeaking ? 0.35 : 1.0), 0, 0);
      applyAdditiveWorldDelta('head', beatHeadPitch, Math.sin(t * 1.9) * 0.018 * spk * asmrHeadScale, beatHeadRoll);
      if (!isAsmrSpeaking) {
        applyAdditiveWorldDelta('rightUpperArm', -0.04 * spk, 0, Math.sin(t * 3.2) * 0.03 * spk);
        applyAdditiveWorldDelta('rightLowerArm', -0.05 * spk, Math.sin(t * 3.2 + 0.5) * 0.035 * spk, 0);
      }
    }

    if (viewerState.listeningIntensityCurrent > 0.01 || viewerState.isListening) {
      const activeAmt = viewerState.isListening
        ? Math.max(0.35, viewerState.listeningIntensityCurrent)
        : viewerState.listeningIntensityCurrent;
      const lst = activeAmt * liveliness;
      const listenNod = (0.03 + Math.sin(t * 4.2) * 0.025 * activeAmt) * liveliness;
      applyAdditiveWorldDelta('neck', listenNod * 0.5, 0, 0.025 * lst);
      applyAdditiveWorldDelta('head', listenNod, 0, 0.045 * lst);
    }

    if (viewerState.thinkingBlend > 0.01) {
      const thk = viewerState.thinkingBlend * liveliness;
      applyAdditiveWorldDelta('head', -0.05 * thk, -0.06 * thk, 0.08 * thk);
      applyAdditiveWorldDelta('neck', -0.02 * thk, 0, 0.03 * thk);
    }
    if (viewerState.headpatBlend > 0.01) {
      const hp = viewerState.headpatBlend * liveliness;
      const hpSway = Math.sin(t * 5.2) * (0.045 + viewerState.headpatVelocity * 0.03) * hp;
      applyAdditiveWorldDelta('head', 0.07 * hp + Math.sin(t * 3.8) * 0.02 * hp, 0, hpSway);
      applyAdditiveWorldDelta('neck', 0.03 * hp, 0, hpSway * 0.4);
    }
  } else {
    for (const bName of Object.keys(boneAnglesGoal)) {
      boneAnglesGoal[bName].x = 0;
      boneAnglesGoal[bName].y = 0;
      boneAnglesGoal[bName].z = 0;
    }

    const breathPitch = breathPrimary * 1.15 * liveliness;
    const swayRoll = swaySlow * 1.15 * liveliness;

    setBoneGoal('spine', 'x', breathPitch * 0.5);
    setBoneGoal('spine', 'z', swayRoll * 0.5);
    setBoneGoal('chest', 'x', breathPitch);
    setBoneGoal('upperChest', 'x', breathPitch * 0.8);

    const baseDropZ = viewerState.isTPoseBind ? 1.24 : 0.04;
    setBoneGoal('leftShoulder', 'z', -0.04);
    setBoneGoal('leftUpperArm', 'z', -baseDropZ + Math.sin(t * 1.47) * 0.016 * liveliness);
    setBoneGoal('leftLowerArm', 'x', -0.08);
    setBoneGoal('leftLowerArm', 'z', viewerState.isTPoseBind ? -0.08 : 0.0);
    setBoneGoal('leftLowerArm', 'y', viewerState.isTPoseBind ? 0.16 : 0.0);
    setBoneGoal('leftHand', 'z', -0.05);

    setBoneGoal('rightShoulder', 'z', 0.04);
    setBoneGoal('rightUpperArm', 'z', baseDropZ - Math.sin(t * 1.47) * 0.016 * liveliness);
    setBoneGoal('rightLowerArm', 'x', -0.08);
    setBoneGoal('rightLowerArm', 'z', viewerState.isTPoseBind ? 0.08 : 0.0);
    setBoneGoal('rightLowerArm', 'y', viewerState.isTPoseBind ? -0.16 : 0.0);
    setBoneGoal('rightHand', 'z', 0.05);

    applyCascadingFingerGoals(t, true, true);

    if (viewerState.headPatTimer > 0) {
      setBoneGoal('head', 'z', Math.sin(t * 6.5) * (0.08 + viewerState.headpatVelocity * 0.03) * liveliness);
      setBoneGoal('head', 'x', (0.08 + Math.sin(t * 4.5) * 0.04) * liveliness);
    } else if (viewerState.activeGesture === 'Idle') {
      setBoneGoal('head', 'y', Math.sin(t * 0.43) * 0.045 * liveliness);
      setBoneGoal('head', 'z', Math.cos(t * 0.57) * 0.025 * liveliness);
    } else if (viewerState.activeGesture === 'Wave') {
      const waveOsc = Math.sin(t * 6.8);
      setBoneGoal('rightUpperArm', 'z', viewerState.isTPoseBind ? 1.06 : -1.10);
      setBoneGoal('rightUpperArm', 'x', -0.26);
      setBoneGoal('rightLowerArm', 'y', viewerState.isTPoseBind ? -1.88 : -1.25);
      setBoneGoal('rightLowerArm', 'z', viewerState.isTPoseBind ? (-0.38 + waveOsc * 0.18) : (-0.75 + waveOsc * 0.25));
      setBoneGoal('rightHand', 'z', waveOsc * 0.18);
      setBoneGoal('head', 'z', -0.06);
      setBoneGoal('head', 'y', 0.05);
    } else if (viewerState.activeGesture === 'Peace') {
      setBoneGoal('rightUpperArm', 'z', viewerState.isTPoseBind ? 0.96 : -1.05);
      setBoneGoal('rightUpperArm', 'x', -0.35);
      setBoneGoal('rightLowerArm', 'y', viewerState.isTPoseBind ? -1.95 : -1.15);
      setBoneGoal('rightLowerArm', 'z', viewerState.isTPoseBind ? -0.45 : -1.05);
      setBoneGoal('head', 'z', -0.09);
      setRightFingerCurl('Index', 0.0, -0.16);
      setRightFingerCurl('Middle', 0.0, 0.16);
      setRightFingerCurl('Ring', 1.35, 0);
      setRightFingerCurl('Little', 1.45, 0);
      setRightFingerCurl('Thumb', 0.95, 0.20);
    } else if (viewerState.activeGesture === 'Nod') {
      const nodAngle = Math.sin(t * 6.0) * 0.20 + 0.06;
      setBoneGoal('neck', 'x', nodAngle * 0.45);
      setBoneGoal('head', 'x', nodAngle * 0.85);
    } else if (viewerState.activeGesture === 'Think') {
      setBoneGoal('rightUpperArm', 'z', viewerState.isTPoseBind ? 1.12 : -0.70);
      setBoneGoal('rightUpperArm', 'x', -0.38);
      setBoneGoal('rightLowerArm', 'y', viewerState.isTPoseBind ? -2.05 : -1.25);
      setBoneGoal('rightLowerArm', 'z', viewerState.isTPoseBind ? -0.25 : -0.95);
      setBoneGoal('head', 'z', 0.10);
      setBoneGoal('head', 'x', 0.08);
      setBoneGoal('head', 'y', -0.06);
      setRightFingerCurl('Index', 0.0, 0);
      setRightFingerCurl('Middle', 1.35, 0);
      setRightFingerCurl('Ring', 1.45, 0);
      setRightFingerCurl('Little', 1.50, 0);
      setRightFingerCurl('Thumb', 0.45, 0);
    } else if (viewerState.activeGesture === 'Bow') {
      setBoneGoal('spine', 'x', 0.26);
      setBoneGoal('chest', 'x', 0.22);
      setBoneGoal('neck', 'x', 0.14);
      setBoneGoal('head', 'x', 0.16);
      setBoneGoal('leftUpperArm', 'z', viewerState.isTPoseBind ? -1.30 : -0.15);
      setBoneGoal('rightUpperArm', 'z', viewerState.isTPoseBind ? 1.30 : 0.15);
      setBoneGoal('leftLowerArm', 'y', viewerState.isTPoseBind ? 0.55 : 0.35);
      setBoneGoal('rightLowerArm', 'y', viewerState.isTPoseBind ? -0.55 : -0.35);
    }

    const boneLerpFactor = Math.min(1.0, dt * 10.0);
    for (const [bName, cur] of Object.entries(boneAnglesCurrent)) {
      const goal = boneAnglesGoal[bName];
      cur.x = THREE.MathUtils.lerp(cur.x, goal.x, boneLerpFactor);
      cur.y = THREE.MathUtils.lerp(cur.y, goal.y, boneLerpFactor);
      cur.z = THREE.MathUtils.lerp(cur.z, goal.z, boneLerpFactor);
      applyCharacterSpaceRotation(bName, cur.x, cur.y, cur.z);
    }
  }

  // Phase 3A: AR Desk tap-to-walk locomotion & interactive tactile/toy/prop/sensor layer
  updateArWalk(dt);
  updateInteractivePlay(dt, t);
  updateHoloChalkBoard(dt, t);

  // 2. Staggered Damped Bone-Space Look-At + Micro-Saccades with Safe Anatomical Angle Clamping
  const maxTargetYaw = 45.0 * (Math.PI / 180.0);
  const minTargetPitch = -25.0 * (Math.PI / 180.0);
  const maxTargetPitch = 30.0 * (Math.PI / 180.0);

  if (t >= nextSaccadeTime) {
    nextSaccadeTime = t + 0.9 + Math.random() * 1.5;
    if (viewerState.isThinking) {
      saccadeOffsetYaw = (0.08 + Math.random() * 0.06) * liveliness;
      saccadeOffsetPitch = (0.09 + Math.random() * 0.05) * liveliness;
    } else if (!viewerState.lookAtActive) {
      saccadeOffsetYaw = (Math.random() - 0.5) * 0.06 * liveliness;
      saccadeOffsetPitch = (Math.random() - 0.5) * 0.04 * liveliness;
    } else {
      saccadeOffsetYaw = (Math.random() - 0.5) * 0.025 * liveliness;
      saccadeOffsetPitch = (Math.random() - 0.5) * 0.02 * liveliness;
    }
  }

  const goalYaw = viewerState.lookAtActive
    ? THREE.MathUtils.clamp(viewerState.lookAtTarget.x * maxTargetYaw, -maxTargetYaw, maxTargetYaw)
    : 0.0;
  const goalPitch = viewerState.lookAtActive
    ? (viewerState.lookAtTarget.y >= 0
      ? THREE.MathUtils.clamp(viewerState.lookAtTarget.y * maxTargetPitch, 0.0, maxTargetPitch)
      : THREE.MathUtils.clamp(viewerState.lookAtTarget.y * Math.abs(minTargetPitch), minTargetPitch, 0.0))
    : 0.0;

  const eyeGoalYaw = THREE.MathUtils.clamp(goalYaw + saccadeOffsetYaw, -maxTargetYaw, maxTargetYaw);
  const eyeGoalPitch = THREE.MathUtils.clamp(goalPitch + saccadeOffsetPitch, minTargetPitch, maxTargetPitch);

  eyeLookAtYaw = THREE.MathUtils.lerp(eyeLookAtYaw, eyeGoalYaw, Math.min(1.0, dt * 22.0));
  eyeLookAtPitch = THREE.MathUtils.lerp(eyeLookAtPitch, eyeGoalPitch, Math.min(1.0, dt * 22.0));
  currentLookAtYaw = THREE.MathUtils.lerp(currentLookAtYaw, goalYaw, Math.min(1.0, dt * 8.0));
  currentLookAtPitch = THREE.MathUtils.lerp(currentLookAtPitch, goalPitch, Math.min(1.0, dt * 8.0));
  chestLookAtYaw = THREE.MathUtils.lerp(chestLookAtYaw, goalYaw, Math.min(1.0, dt * 3.5));
  chestLookAtPitch = THREE.MathUtils.lerp(chestLookAtPitch, goalPitch, Math.min(1.0, dt * 3.5));

  if (Math.abs(currentLookAtYaw) < 1e-4) currentLookAtYaw = 0.0;
  if (Math.abs(currentLookAtPitch) < 1e-4) currentLookAtPitch = 0.0;
  if (Math.abs(eyeLookAtYaw) < 1e-4) eyeLookAtYaw = 0.0;
  if (Math.abs(eyeLookAtPitch) < 1e-4) eyeLookAtPitch = 0.0;
  if (Math.abs(chestLookAtYaw) < 1e-4) chestLookAtYaw = 0.0;
  if (Math.abs(chestLookAtPitch) < 1e-4) chestLookAtPitch = 0.0;

  viewerState.eyeLookAtYaw = eyeLookAtYaw;
  viewerState.eyeLookAtPitch = eyeLookAtPitch;

  if (boneMap['leftEye'] && boneInitQuats['leftEye']) {
    boneMap['leftEye'].quaternion.copy(boneInitQuats['leftEye']);
  }
  if (boneMap['rightEye'] && boneInitQuats['rightEye']) {
    boneMap['rightEye'].quaternion.copy(boneInitQuats['rightEye']);
  }

  if (
    !viewerState.isVrmaDanceActive &&
    !viewerState.isSoloPracticeDanceActive &&
    !viewerState.isLivePoseMirrorActive &&
    !(viewerState.groupDance && viewerState.groupDance.isActive) &&
    (Math.abs(currentLookAtYaw) > 1e-4 || Math.abs(currentLookAtPitch) > 1e-4 ||
    Math.abs(eyeLookAtYaw) > 1e-4 || Math.abs(eyeLookAtPitch) > 1e-4 ||
    Math.abs(chestLookAtYaw) > 1e-4 || Math.abs(chestLookAtPitch) > 1e-4)
  ) {
    // Anatomical distribution: eyes 30%, head 45%, neck 15%, upper chest 10%
    applyLookAtRotationDelta('upperChest', chestLookAtYaw * 0.10, chestLookAtPitch * 0.10);
    applyLookAtRotationDelta('neck', currentLookAtYaw * 0.15, currentLookAtPitch * 0.15);
    applyLookAtRotationDelta('head', currentLookAtYaw * 0.45, currentLookAtPitch * 0.45);
    applyLookAtRotationDelta('leftEye', eyeLookAtYaw * 0.30, eyeLookAtPitch * 0.30);
    applyLookAtRotationDelta('rightEye', eyeLookAtYaw * 0.30, eyeLookAtPitch * 0.30);
  }

  // Randomized Eye Blink Scheduler (2.4 - 5.8s) with ~18% double-blinks
  if (viewerState.activeEmotion === 'happy' || viewerState.activeEmotion === 'relaxed') {
    morphTargetsGoal['blink'] = 0.0;
  } else if (doubleBlinkPauseTimer > 0) {
    doubleBlinkPauseTimer -= dt;
    morphTargetsGoal['blink'] = 0.0;
    if (doubleBlinkPauseTimer <= 0) {
      blinkTimer = 0;
      blinkDuration = 0.13;
    }
  } else if (blinkTimer >= 0) {
    blinkTimer += dt;
    if (blinkTimer < blinkDuration) {
      morphTargetsGoal['blink'] = Math.sin((blinkTimer / blinkDuration) * Math.PI);
    } else {
      morphTargetsGoal['blink'] = 0.0;
      blinkTimer = -1;
      if (pendingDoubleBlink) {
        pendingDoubleBlink = false;
        doubleBlinkPauseTimer = 0.065;
      } else {
        nextBlinkTime = t + 2.4 + Math.random() * 3.4;
      }
    }
  } else if (t >= nextBlinkTime) {
    blinkTimer = 0;
    blinkDuration = 0.14 + Math.random() * 0.03;
    pendingDoubleBlink = Math.random() < 0.18;
    morphTargetsGoal['blink'] = 0.0;
  } else {
    morphTargetsGoal['blink'] = 0.0;
  }

  const isGroupActive = Boolean(viewerState.groupDance && viewerState.groupDance.isActive);
  const isHeadpat = viewerState.headPatTimer > 0 || viewerState.activeGesture === 'Headpat_React';
  const isAsmr = !isGroupActive && ((viewerState.hasExplicitActivity && viewerState.currentActivity === 'AsmrHeadRest') ||
    viewerState.currentActionName === 'Desk_HeadRest_ASMR_Loop');
  const isBreakStretch = !isGroupActive && (viewerState.currentActionName === 'Seated_Overhead_Stretch_Yawn' ||
    (viewerState.hasExplicitActivity && viewerState.currentActivity === 'BreakStretch' && !animationActions['Seated_Overhead_Stretch_Yawn']));

  // Advance U8 audio/phoneme-driven ARKit-52 co-articulation before expression & VRM updates
  stepLipSyncCoarticulation(dt, isAsmr);
  const u8SpeechActive = isSpeechArticulationActive();
  const speechAccents = getSpeechMicroAccents();
  const livePoseActive = isLivePoseMirrorActive();

  if (viewerState.isSpeaking && !u8SpeechActive && viewerState.explicitVisemeTimer <= 0 && t >= nextTalkStep) {
    nextTalkStep = t + 0.10 + Math.random() * 0.08;
    const pick = VISEMES[Math.floor(Math.random() * VISEMES.length)];
    const weight = 0.45 + Math.random() * 0.50;
    VISEMES.forEach((v) => {
      morphTargetsGoal[v] = v === pick ? weight : 0.0;
    });
  }

  _proceduralMicro.cheekBlush = isHeadpat ? 0.65 : (viewerState.activeEmotion === 'happy' || isAsmr) ? 0.38 : (viewerState.activeEmotion === 'relaxed' || viewerState.activeEmotion === 'surprised') ? 0.18 : 0.0;
  _proceduralMicro.softCatSmile = isHeadpat ? 0.55 : (viewerState.activeEmotion === 'happy') ? 0.45 : (viewerState.activeEmotion === 'relaxed' || isAsmr) ? 0.30 : 0.0;
  _proceduralMicro.sleepyHalfLid = isAsmr ? 0.55 : isBreakStretch ? 0.45 : (viewerState.activeEmotion === 'relaxed') ? 0.25 : 0.0;
  _proceduralMicro.curiousPout = (viewerState.isThinking || viewerState.activeGesture === 'Think') ? 0.40 : (viewerState.activeEmotion === 'angry' || viewerState.activeEmotion === 'sad') ? 0.32 : 0.0;
  _proceduralMicro.yawnOpen = isBreakStretch ? (0.45 + 0.25 * Math.sin(t * 2.0)) : 0.0;
  const ipBoosts = viewerState.interactivePlay?.microBoosts;
  const arArrivalSmile = viewerState.arWalk && viewerState.arWalk.settleTimer > 0
    ? 0.48 * Math.sin((viewerState.arWalk.settleTimer / 1.15) * Math.PI)
    : 0.0;
  for (let i = 0; i < MICRO_EXPRESSIONS.length; i++) {
    const mName = MICRO_EXPRESSIONS[i];
    const baseVal = _proceduralMicro[mName];
    const interactiveVal = (ipBoosts && Number.isFinite(ipBoosts[mName])) ? ipBoosts[mName] : 0.0;
    const speechVal = (u8SpeechActive && Number.isFinite(speechAccents[mName])) ? speechAccents[mName] : 0.0;
    const arVal = mName === 'softCatSmile' ? arArrivalSmile : 0.0;
    morphTargetsGoal[mName] = microExpressionOverrides[mName] !== undefined
      ? microExpressionOverrides[mName]
      : Math.max(baseVal, interactiveVal, speechVal, arVal);
  }
  const combinedSurprisedBoost = Math.max(
    (ipBoosts && Number.isFinite(ipBoosts.surprised)) ? ipBoosts.surprised : 0.0,
    u8SpeechActive ? speechAccents.surprised : 0.0
  );
  if (viewerState.activeEmotion !== 'surprised') {
    morphTargetsGoal['surprised'] = combinedSurprisedBoost > 0.005 ? combinedSurprisedBoost : 0.0;
  }

  // Run U5 live ARKit-52 & Tier-3 VRM synthesis AFTER procedural micro-expressions so synthesized
  // micro-expressions (softCatSmile, curiousPout) and surprised are not clobbered.
  if (livePoseActive) {
    stepLivePoseFacialArbitration(dt, u8SpeechActive);
  }

  if (viewerState.isVrmaDanceActive && viewerState.vrmaExprEntries.length > 0) {
    for (let i = 0; i < viewerState.vrmaExprEntries.length; i++) {
      const exprEntry = viewerState.vrmaExprEntries[i];
      const w = THREE.MathUtils.clamp(exprEntry.node.position.x, 0.0, 1.0);
      if (VISEMES.includes(exprEntry.name) && (viewerState.isSpeaking || viewerState.explicitVisemeTimer > 0 || u8SpeechActive)) {
        continue;
      }
      if (exprEntry.name === 'blinkLeft' || exprEntry.name === 'blinkRight') {
        morphTargetsGoal['blink'] = Math.max(morphTargetsGoal['blink'] || 0.0, w);
      } else if (EMOTIONS.includes(exprEntry.name)) {
        morphTargetsGoal[exprEntry.name] = w;
      } else if (Object.prototype.hasOwnProperty.call(morphTargetsGoal, exprEntry.name)) {
        morphTargetsGoal[exprEntry.name] = Math.max(morphTargetsGoal[exprEntry.name] || 0.0, w);
      }
    }
  }

  const morphLerp = Math.min(1.0, dt * 15.0);
  const visemeOpenLerp = Math.min(1.0, dt * 25.0);
  const visemeCloseLerp = Math.min(1.0, dt * 11.8);
  for (const key in morphTargetsGoal) {
    if (!Object.prototype.hasOwnProperty.call(morphTargetsGoal, key)) continue;
    // When live pose + U8 speech coexist, apply the 120 ms cross-faded viseme goal directly onto
    // morphTargetsCurrent (Tier 3 shiba_miyuki.vrm parity); otherwise let U8 damper own visemes.
    if (u8SpeechActive && VISEMES.includes(key)) {
      if (livePoseActive) {
        morphTargetsCurrent[key] = morphTargetsGoal[key];
      }
      continue;
    }
    const rate = VISEMES.includes(key)
      ? (morphTargetsGoal[key] > morphTargetsCurrent[key] ? visemeOpenLerp : visemeCloseLerp)
      : morphLerp;
    morphTargetsCurrent[key] = THREE.MathUtils.lerp(
      morphTargetsCurrent[key],
      morphTargetsGoal[key],
      rate
    );
  }
  if (!livePoseActive) {
    morphTargetsCurrent['blink'] = morphTargetsGoal['blink'];
  }

  const peaceWinkGoal = viewerState.activeGesture === 'Peace' && !viewerState.isVrmaDanceActive && !livePoseActive ? 0.90 : 0.0;
  if (!livePoseActive) {
    morphTargetsCurrent['blinkRight'] = THREE.MathUtils.lerp(
      morphTargetsCurrent['blinkRight'] || 0.0,
      peaceWinkGoal,
      morphLerp
    );
  }
  if (peaceWinkGoal > 0.01) {
    morphTargetsCurrent['blink'] = 0.0;
    // Soften full-eye-closing happy joy preset so the open left eye stays bright during the Peace wink
    if (morphTargetsCurrent['happy'] > 0.35) {
      morphTargetsCurrent['happy'] = THREE.MathUtils.lerp(morphTargetsCurrent['happy'], 0.35, morphLerp);
    }
    morphTargetsCurrent['softCatSmile'] = Math.max(morphTargetsCurrent['softCatSmile'] || 0.0, 0.70);
  }

  if (currentVRM && currentVRM.expressionManager) {
    for (let i = 0; i < ALL_VRM_EXPRESSIONS.length; i++) {
      const expName = ALL_VRM_EXPRESSIONS[i];
      currentVRM.expressionManager.setValue(expName, morphTargetsCurrent[expName]);
    }
    currentVRM.expressionManager.setValue('blinkLeft', livePoseActive ? (morphTargetsCurrent['blinkLeft'] || 0.0) : 0.0);
    currentVRM.expressionManager.setValue('blinkRight', morphTargetsCurrent['blinkRight'] || 0.0);
  }

  if (currentVRM) {
    stepWardrobeStudioColliders();
    const isAnyDanceActive = Boolean(
      viewerState.isVrmaDanceActive ||
      viewerState.isSoloPracticeDanceActive ||
      (viewerState.groupDance && viewerState.groupDance.isActive)
    );
    const sbStride = (!isAnyDanceActive && !isAsmr && Number.isFinite(viewerState.springBoneStride))
      ? Math.max(1, Math.round(viewerState.springBoneStride))
      : 1;
    if (sbStride > 1 && currentVRM.springBoneManager) {
      // Preserve canonical VRM 1.0 update order every rendered frame; stride ONLY SpringBone Verlet simulation.
      if (currentVRM.humanoid && typeof currentVRM.humanoid.update === 'function') {
        currentVRM.humanoid.update();
      }
      if (currentVRM.lookAt && typeof currentVRM.lookAt.update === 'function') {
        currentVRM.lookAt.update(dt);
      }
      if (currentVRM.expressionManager && typeof currentVRM.expressionManager.update === 'function') {
        currentVRM.expressionManager.update();
      }
      if (currentVRM.nodeConstraintManager && typeof currentVRM.nodeConstraintManager.update === 'function') {
        currentVRM.nodeConstraintManager.update();
      }
      springBoneAccumDt = Math.min(springBoneAccumDt + dt, 0.067);
      springBoneFrameCounter++;
      if ((springBoneFrameCounter % sbStride) === 0) {
        if (typeof currentVRM.springBoneManager.update === 'function') {
          currentVRM.springBoneManager.update(springBoneAccumDt);
        }
        springBoneAccumDt = 0;
      }
      if (Array.isArray(currentVRM.materials)) {
        for (let mi = 0; mi < currentVRM.materials.length; mi++) {
          const mat = currentVRM.materials[mi];
          if (mat && typeof mat.update === 'function') {
            mat.update(dt);
          }
        }
      }
    } else {
      springBoneAccumDt = 0;
      springBoneFrameCounter = 0;
      currentVRM.update(dt);
    }
  }

  if (viewerState.hasArkit52Fallback) {
    applyArkit52FallbackWeights(u8SpeechActive ? getActiveArkitSpeechWeights() : null);
  } else if (!currentVRM) {
    for (let m = 0; m < skinnedMeshes.length; m++) {
      const mesh = skinnedMeshes[m];
      const dict = mesh.morphTargetDictionary;
      const infl = mesh.morphTargetInfluences;
      if (!dict || !infl) continue;
      for (let a = 0; a < MORPH_ALIAS_ENTRIES.length; a++) {
        const canonicalName = MORPH_ALIAS_ENTRIES[a][0];
        const aliases = MORPH_ALIAS_ENTRIES[a][1];
        const val = morphTargetsCurrent[canonicalName] || 0.0;
        for (let k = 0; k < aliases.length; k++) {
          const idx = dict[aliases[k]];
          if (idx !== undefined) {
            infl[idx] = val;
          }
        }
      }
      for (let e = 0; e < EXTRA_FALLBACK_MORPHS.length; e++) {
        const extraName = EXTRA_FALLBACK_MORPHS[e];
        const idx = dict[extraName];
        if (idx !== undefined) {
          infl[idx] = morphTargetsCurrent[extraName] || 0.0;
        }
      }
    }
  }
  if (livePoseActive) {
    applyPostVrmLiveArkit52();
  } else {
    applyPostVrmArkitSpeech();
  }
  if (typeof viewerState.onStepLookDevMicroDetailFn === 'function') {
    viewerState.onStepLookDevMicroDetailFn(dt);
  }
  if (typeof viewerState.onStepLumenMirrorFn === 'function') {
    viewerState.onStepLumenMirrorFn(dt);
  }
}

let lastRenderTimestampMs = 0;
let springBoneFrameCounter = 0;
let springBoneAccumDt = 0;
let splatSortFrameCounter = 0;

/**
 * Pure stride gate used by F8 Longevity Engine to throttle Gaussian Splat sort cadence
 * under moderate/severe thermal or eco tiers without stalling rendering.
 * @param {number} frameIndex
 * @param {number} stride
 * @returns {boolean}
 */
export function shouldRunStridedTask(frameIndex, stride) {
  const s = Number.isFinite(stride) && stride >= 1 ? Math.round(stride) : 1;
  if (s <= 1) return true;
  const idx = Number.isFinite(frameIndex) ? Math.max(0, Math.floor(frameIndex)) : 0;
  return (idx % s) === 0;
}

/**
 * Pure frame-pacing predicate used by the adaptive thermal governor (30 / 45 / 60 FPS).
 * Uses a 1.5ms VSync jitter tolerance so 30/45 FPS cadence aligns cleanly on 60/120Hz OLED displays.
 * @param {number} nowMs
 * @param {number} lastMs
 * @param {number} targetFps
 * @returns {boolean}
 */
export function shouldRenderFrameForBudget(nowMs, lastMs, targetFps) {
  const fps = Number.isFinite(targetFps) && targetFps > 0 ? targetFps : 60;
  if (fps >= 120) return true;
  if (!Number.isFinite(nowMs) || !Number.isFinite(lastMs) || lastMs <= 0) return true;
  if (nowMs < lastMs) return true;
  const minIntervalMs = (1000.0 / fps) - 1.5;
  return (nowMs - lastMs) >= minIntervalMs;
}

/**
 * Starts the adaptive 30/45/60Hz `requestAnimationFrame` render loop.
 * Skipped ticks return before `clock.getDelta()` so skeletal/dance speed stays 1:1 with real time.
 * @param {number} [nowMs]
 */
export function animate(nowMs) {
  requestAnimationFrame(animate);
  const ts = typeof nowMs === 'number' && Number.isFinite(nowMs)
    ? nowMs
    : (typeof performance !== 'undefined' && typeof performance.now === 'function' ? performance.now() : Date.now());
  if (!shouldRenderFrameForBudget(ts, lastRenderTimestampMs, viewerState.targetFps)) {
    return;
  }
  lastRenderTimestampMs = ts;
  const dt = Math.min(clock.getDelta(), 0.1);
  // Restore unshifted base camera pose BEFORE camera preset lerps so presets never drift
  restoreBaseCameraBeforeControls();
  updateProceduralAnimation(dt);
  updateDeskPhotoWallPulse(dt);
  if (typeof viewerState.onStepMoodWeatherFn === 'function') {
    viewerState.onStepMoodWeatherFn(dt);
  }
  updateContactShadows();
  restoreBaseCameraBeforeControls();
  if (sceneContext.controls && !viewerState.cinemaCameraOverride) {
    sceneContext.controls.update();
  }
  applyDeskWindow3DPostControls();
  if (sceneContext.camera) {
    if (shouldRunStridedTask(splatSortFrameCounter++, viewerState.splatSortStride)) {
      updateGaussianSplatSort(sceneContext.camera);
    }
  }
  if (sceneContext.renderer && sceneContext.scene && sceneContext.camera) {
    renderSceneWithPostFx(sceneContext.renderer, sceneContext.scene, sceneContext.camera);
  }
}

/**
 * Attaches the window resize handler to keep camera aspect and renderer dimensions in sync.
 */
export function attachResizeListener() {
  viewerState.onResizePostFxFn = resizePostFx;
  if (typeof window !== 'undefined') {
    window.addEventListener('resize', updateRendererSize);
  }
}

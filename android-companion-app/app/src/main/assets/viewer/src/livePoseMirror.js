/**
 * Live 30-Finger & ARKit-52 Webcam / On-Device Practice Mocap Mirror (U5) for Three.js WebView.
 * Strictly acyclic ES module importing only `three`, `./state.js`, `./expressions.js`, and `./lipSyncCoarticulation.js`.
 * Zero per-frame heap allocations during `applyLivePoseMirrorFrame` and `applyPostVrmLiveArkit52`.
 * @module livePoseMirror
 */
import * as THREE from 'three';
import {
  viewerState,
  boneMap,
  boneInitQuats,
  boneInitPositions,
  morphTargetsCurrent,
  morphTargetsGoal,
  skinnedMeshes,
} from './state.js';
import {
  ARKIT52_CANONICAL_NAMES,
  ARKIT52_TOKEN_TO_CANONICAL,
  normalizeArkitShapeToken,
} from './expressions.js';
import {
  getActiveArkitSpeechWeights,
  getCurrentScaledSpeechFrame,
} from './lipSyncCoarticulation.js';

export const MAX_LIVE_POSE_JSON_CHARS = 16384;
export const LIVE_POSE_EXPIRY_SEC = 0.75;
const SPEECH_ARBITER_CROSSFADE_SEC = 0.12;

/**
 * Maps Unity HumanBodyBones PascalCase & VRM 1.0 camelCase bone tokens -> VRM 1.0 humanoid bone names.
 * Covers all 17 body bones + all 30 finger bones (47 total).
 */
export const LIVE_POSE_BONE_ALIASES = Object.freeze({
  // 17 Body bones
  hips: 'hips',
  spine: 'spine',
  chest: 'chest',
  upperchest: 'upperChest',
  neck: 'neck',
  head: 'head',
  leftshoulder: 'leftShoulder',
  leftupperarm: 'leftUpperArm',
  leftlowerarm: 'leftLowerArm',
  lefthand: 'leftHand',
  rightshoulder: 'rightShoulder',
  rightupperarm: 'rightUpperArm',
  rightlowerarm: 'rightLowerArm',
  righthand: 'rightHand',
  leftupperleg: 'leftUpperLeg',
  leftlowerleg: 'leftLowerLeg',
  leftfoot: 'leftFoot',
  lefttoes: 'leftToes',
  rightupperleg: 'rightUpperLeg',
  rightlowerleg: 'rightLowerLeg',
  rightfoot: 'rightFoot',
  righttoes: 'rightToes',
  // 15 Left finger bones (Unity ThumbProximal/Intermediate/Distal -> VRM ThumbMetacarpal/Proximal/Distal)
  leftthumbproximal: 'leftThumbMetacarpal',
  leftthumbmetacarpal: 'leftThumbMetacarpal',
  leftthumbintermediate: 'leftThumbProximal',
  leftthumbdistal: 'leftThumbDistal',
  leftindexproximal: 'leftIndexProximal',
  leftindexintermediate: 'leftIndexIntermediate',
  leftindexdistal: 'leftIndexDistal',
  leftmiddleproximal: 'leftMiddleProximal',
  leftmiddleintermediate: 'leftMiddleIntermediate',
  leftmiddledistal: 'leftMiddleDistal',
  leftringproximal: 'leftRingProximal',
  leftringintermediate: 'leftRingIntermediate',
  leftringdistal: 'leftRingDistal',
  leftlittleproximal: 'leftLittleProximal',
  leftlittleintermediate: 'leftLittleIntermediate',
  leftlittledistal: 'leftLittleDistal',
  // 15 Right finger bones
  rightthumbproximal: 'rightThumbMetacarpal',
  rightthumbmetacarpal: 'rightThumbMetacarpal',
  rightthumbintermediate: 'rightThumbProximal',
  rightthumbdistal: 'rightThumbDistal',
  rightindexproximal: 'rightIndexProximal',
  rightindexintermediate: 'rightIndexIntermediate',
  rightindexdistal: 'rightIndexDistal',
  rightmiddleproximal: 'rightMiddleProximal',
  rightmiddleintermediate: 'rightMiddleIntermediate',
  rightmiddledistal: 'rightMiddleDistal',
  rightringproximal: 'rightRingProximal',
  rightringintermediate: 'rightRingIntermediate',
  rightringdistal: 'rightRingDistal',
  rightlittleproximal: 'rightLittleProximal',
  rightlittleintermediate: 'rightLittleIntermediate',
  rightlittledistal: 'rightLittleDistal',
});

export const LIVE_POSE_MIRROR_BONE_MAP = Object.freeze({
  leftShoulder: 'rightShoulder', rightShoulder: 'leftShoulder',
  leftUpperArm: 'rightUpperArm', rightUpperArm: 'leftUpperArm',
  leftLowerArm: 'rightLowerArm', rightLowerArm: 'leftLowerArm',
  leftHand: 'rightHand', rightHand: 'leftHand',
  leftUpperLeg: 'rightUpperLeg', rightUpperLeg: 'leftUpperLeg',
  leftLowerLeg: 'rightLowerLeg', rightLowerLeg: 'leftLowerLeg',
  leftFoot: 'rightFoot', rightFoot: 'leftFoot',
  leftToes: 'rightToes', rightToes: 'leftToes',
  leftThumbMetacarpal: 'rightThumbMetacarpal', rightThumbMetacarpal: 'leftThumbMetacarpal',
  leftThumbProximal: 'rightThumbProximal', rightThumbProximal: 'leftThumbProximal',
  leftThumbDistal: 'rightThumbDistal', rightThumbDistal: 'leftThumbDistal',
  leftIndexProximal: 'rightIndexProximal', rightIndexProximal: 'leftIndexProximal',
  leftIndexIntermediate: 'rightIndexIntermediate', rightIndexIntermediate: 'leftIndexIntermediate',
  leftIndexDistal: 'rightIndexDistal', rightIndexDistal: 'leftIndexDistal',
  leftMiddleProximal: 'rightMiddleProximal', rightMiddleProximal: 'leftMiddleProximal',
  leftMiddleIntermediate: 'rightMiddleIntermediate', rightMiddleIntermediate: 'leftMiddleIntermediate',
  leftMiddleDistal: 'rightMiddleDistal', rightMiddleDistal: 'leftMiddleDistal',
  leftRingProximal: 'rightRingProximal', rightRingProximal: 'leftRingProximal',
  leftRingIntermediate: 'rightRingIntermediate', rightRingIntermediate: 'leftRingIntermediate',
  leftRingDistal: 'rightRingDistal', rightRingDistal: 'leftRingDistal',
  leftLittleProximal: 'rightLittleProximal', rightLittleProximal: 'leftLittleProximal',
  leftLittleIntermediate: 'rightLittleIntermediate', rightLittleIntermediate: 'leftLittleIntermediate',
  leftLittleDistal: 'rightLittleDistal', rightLittleDistal: 'leftLittleDistal',
});

export const ARKIT52_MIRROR_MAP = Object.freeze({
  eyeBlinkLeft: 'eyeBlinkRight', eyeBlinkRight: 'eyeBlinkLeft',
  eyeLookDownLeft: 'eyeLookDownRight', eyeLookDownRight: 'eyeLookDownLeft',
  eyeLookInLeft: 'eyeLookInRight', eyeLookInRight: 'eyeLookInLeft',
  eyeLookOutLeft: 'eyeLookOutRight', eyeLookOutRight: 'eyeLookOutLeft',
  eyeLookUpLeft: 'eyeLookUpRight', eyeLookUpRight: 'eyeLookUpLeft',
  eyeSquintLeft: 'eyeSquintRight', eyeSquintRight: 'eyeSquintLeft',
  eyeWideLeft: 'eyeWideRight', eyeWideRight: 'eyeWideLeft',
  jawLeft: 'jawRight', jawRight: 'jawLeft',
  mouthLeft: 'mouthRight', mouthRight: 'mouthLeft',
  mouthSmileLeft: 'mouthSmileRight', mouthSmileRight: 'mouthSmileLeft',
  mouthFrownLeft: 'mouthFrownRight', mouthFrownRight: 'mouthFrownLeft',
  mouthDimpleLeft: 'mouthDimpleRight', mouthDimpleRight: 'mouthDimpleLeft',
  mouthStretchLeft: 'mouthStretchRight', mouthStretchRight: 'mouthStretchLeft',
  mouthPressLeft: 'mouthPressRight', mouthPressRight: 'mouthPressLeft',
  mouthLowerDownLeft: 'mouthLowerDownRight', mouthLowerDownRight: 'mouthLowerDownLeft',
  mouthUpperUpLeft: 'mouthUpperUpRight', mouthUpperUpRight: 'mouthUpperUpLeft',
  browDownLeft: 'browDownRight', browDownRight: 'browDownLeft',
  browOuterUpLeft: 'browOuterUpRight', browOuterUpRight: 'browOuterUpLeft',
  cheekSquintLeft: 'cheekSquintRight', cheekSquintRight: 'cheekSquintLeft',
  noseSneerLeft: 'noseSneerRight', noseSneerRight: 'noseSneerLeft',
});

export const LOWER_FACE_SPEECH_ARKIT_SHAPES = Object.freeze([
  'jawOpen', 'jawForward', 'jawLeft', 'jawRight',
  'mouthClose', 'mouthFunnel', 'mouthPucker', 'mouthLeft', 'mouthRight',
  'mouthSmileLeft', 'mouthSmileRight', 'mouthFrownLeft', 'mouthFrownRight',
  'mouthDimpleLeft', 'mouthDimpleRight', 'mouthStretchLeft', 'mouthStretchRight',
  'mouthRollLower', 'mouthRollUpper', 'mouthShrugLower', 'mouthShrugUpper',
  'mouthPressLeft', 'mouthPressRight', 'mouthLowerDownLeft', 'mouthLowerDownRight',
  'mouthUpperUpLeft', 'mouthUpperUpRight', 'tongueOut',
]);

// Pooled state to keep per-frame animation zero-GC
const _hipsOffset = new THREE.Vector3(0, 0, 0);
const _boneQuats = new Map();
const _rawArkit52 = Object.fromEntries(ARKIT52_CANONICAL_NAMES.map((n) => [n, 0.0]));
const _blendedArkit52 = Object.fromEntries(ARKIT52_CANONICAL_NAMES.map((n) => [n, 0.0]));
const _legacyExprs = { blinkLeft: 0, blinkRight: 0, aa: 0, ih: 0, ou: 0, ee: 0, oh: 0, happy: 0, surprised: 0, relaxed: 0 };
const _scratchQuat = new THREE.Quaternion();
const _scratchVec = new THREE.Vector3();

let _hasArkit52Data = false;
let _hasTouchedRawArkit = false;
let _speechDominance01 = 0.0;
let _activeFingerCount = 0;

function clamp01(v) {
  const n = Number(v);
  return Number.isFinite(n) ? THREE.MathUtils.clamp(n, 0.0, 1.0) : 0.0;
}

function resolveVrmBoneName(rawKey) {
  if (!rawKey) return null;
  const clean = String(rawKey).trim().replace(/[_\-\s]+/g, '').toLowerCase();
  return Object.prototype.hasOwnProperty.call(LIVE_POSE_BONE_ALIASES, clean)
    ? LIVE_POSE_BONE_ALIASES[clean]
    : null;
}

function isFingerVrmBone(vrmBone) {
  return /Thumb|Index|Middle|Ring|Little/.test(vrmBone);
}

/**
 * Parses and activates an incoming U5 live pose JSON frame (up to 47 bones + 52 ARKit weights).
 * Rejects malformed, oversized (>16 KB), or HTML-injected payloads cleanly.
 * @param {string|Record<string, any>|null|undefined} frameInput
 * @returns {boolean}
 */
export function setLivePoseFrame(frameInput) {
  if (viewerState.performanceTier === 'severe') {
    clearLivePose();
    return false;
  }
  if (frameInput === null || frameInput === undefined) {
    clearLivePose();
    return false;
  }

  let obj = null;
  if (typeof frameInput === 'string') {
    const trimmed = frameInput.trim();
    if (!trimmed || trimmed.length > MAX_LIVE_POSE_JSON_CHARS || trimmed.includes('<') || trimmed.includes('>')) {
      return false;
    }
    try {
      obj = JSON.parse(trimmed);
    } catch (_) {
      return false;
    }
  } else if (typeof frameInput === 'object' && !Array.isArray(frameInput)) {
    obj = frameInput;
  } else {
    return false;
  }

  if (!obj || typeof obj !== 'object' || Array.isArray(obj)) {
    return false;
  }

  // Hips offset (clamped to safe stage envelope)
  if (Array.isArray(obj.hipsOffset) && obj.hipsOffset.length >= 3) {
    const hx = Number(obj.hipsOffset[0]);
    const hy = Number(obj.hipsOffset[1]);
    const hz = Number(obj.hipsOffset[2]);
    _hipsOffset.set(
      Number.isFinite(hx) ? THREE.MathUtils.clamp(hx, -0.65, 0.65) : 0,
      Number.isFinite(hy) ? THREE.MathUtils.clamp(hy, -0.45, 0.25) : 0,
      Number.isFinite(hz) ? THREE.MathUtils.clamp(hz, -0.65, 0.65) : 0
    );
  } else {
    _hipsOffset.set(0, 0, 0);
  }

  // Bone normalized local rotations (clear first so omitted finger bones reset cleanly!)
  _boneQuats.clear();
  _activeFingerCount = 0;
  if (obj.bones && typeof obj.bones === 'object' && !Array.isArray(obj.bones)) {
    const rawKeys = Object.keys(obj.bones);
    let usesVrm1ThumbNaming = false;
    for (let i = 0; i < rawKeys.length; i++) {
      const nk = String(rawKeys[i]).trim().replace(/[_\-\s]+/g, '').toLowerCase();
      if (nk === 'leftthumbmetacarpal' || nk === 'rightthumbmetacarpal') {
        usesVrm1ThumbNaming = true;
        break;
      }
    }
    for (const [rawKey, qArr] of Object.entries(obj.bones)) {
      if (!Array.isArray(qArr) || qArr.length < 4) continue;
      const cleanKey = String(rawKey).trim().replace(/[_\-\s]+/g, '').toLowerCase();
      let vrmBone = resolveVrmBoneName(rawKey);
      if (usesVrm1ThumbNaming) {
        if (cleanKey === 'leftthumbproximal') vrmBone = 'leftThumbProximal';
        else if (cleanKey === 'rightthumbproximal') vrmBone = 'rightThumbProximal';
      }
      if (!vrmBone) continue;
      const x = Number(qArr[0]);
      const y = Number(qArr[1]);
      const z = Number(qArr[2]);
      const w = Number(qArr[3]);
      if (!Number.isFinite(x) || !Number.isFinite(y) || !Number.isFinite(z) || !Number.isFinite(w)) continue;
      const lenSq = x * x + y * y + z * z + w * w;
      if (lenSq <= 1e-8) continue;
      const invLen = 1.0 / Math.sqrt(lenSq);
      _boneQuats.set(vrmBone, [x * invLen, y * invLen, z * invLen, w * invLen]);
      if (isFingerVrmBone(vrmBone)) _activeFingerCount++;
    }
  }

  // Legacy expressions + ARKit-52 weights
  for (const k of Object.keys(_legacyExprs)) _legacyExprs[k] = 0.0;
  for (let i = 0; i < ARKIT52_CANONICAL_NAMES.length; i++) {
    _rawArkit52[ARKIT52_CANONICAL_NAMES[i]] = 0.0;
  }
  _hasArkit52Data = false;

  if (obj.expressions && typeof obj.expressions === 'object' && !Array.isArray(obj.expressions)) {
    for (const [k, v] of Object.entries(obj.expressions)) {
      const clamped = clamp01(v);
      if (Object.prototype.hasOwnProperty.call(_legacyExprs, k)) {
        _legacyExprs[k] = clamped;
      }
      const canonical = ARKIT52_TOKEN_TO_CANONICAL[normalizeArkitShapeToken(k)];
      if (canonical) {
        _rawArkit52[canonical] = clamped;
        _hasArkit52Data = true;
      }
    }
  }

  if (obj.arkit52 && typeof obj.arkit52 === 'object' && !Array.isArray(obj.arkit52)) {
    for (const [k, v] of Object.entries(obj.arkit52)) {
      const canonical = ARKIT52_TOKEN_TO_CANONICAL[normalizeArkitShapeToken(k)];
      if (canonical) {
        _rawArkit52[canonical] = clamp01(v);
        _hasArkit52Data = true;
      }
    }
  }

  viewerState.isLivePoseMirrorActive = true;
  viewerState.livePoseExpiryTimer = LIVE_POSE_EXPIRY_SEC;
  morphTargetsGoal['Sit_Chair_Drape'] = 0.0;
  morphTargetsGoal['Lean_Desk_Drape'] = 0.0;
  if (viewerState.currentVRM && viewerState.currentVRM.humanoid) {
    viewerState.currentVRM.humanoid.autoUpdateHumanBones = true;
  }
  return true;
}

/**
 * Clears active U5 live pose mirror state, resets all humanoid bones (including all 30 fingers)
 * back to rest pose, and zeroes any touched raw ARKit-52 mesh influences.
 */
export function clearLivePose() {
  const wasActive = Boolean(viewerState.isLivePoseMirrorActive);
  viewerState.isLivePoseMirrorActive = false;
  viewerState.livePoseExpiryTimer = 0.0;
  _boneQuats.clear();
  _activeFingerCount = 0;
  _hipsOffset.set(0, 0, 0);
  _hasArkit52Data = false;
  _speechDominance01 = 0.0;
  for (const k of Object.keys(_legacyExprs)) _legacyExprs[k] = 0.0;
  for (let i = 0; i < ARKIT52_CANONICAL_NAMES.length; i++) {
    const n = ARKIT52_CANONICAL_NAMES[i];
    _rawArkit52[n] = 0.0;
    _blendedArkit52[n] = 0.0;
  }

  if (_hasTouchedRawArkit) {
    _hasTouchedRawArkit = false;
    for (let m = 0; m < skinnedMeshes.length; m++) {
      const mesh = skinnedMeshes[m];
      const entries = mesh?.userData?._arkit52Entries;
      const infl = mesh?.morphTargetInfluences;
      if (!entries || !infl) continue;
      for (let e = 0; e < entries.length; e++) {
        infl[entries[e][1]] = 0.0;
      }
    }
  }

  morphTargetsCurrent['blinkLeft'] = 0.0;
  morphTargetsCurrent['blinkRight'] = 0.0;
  morphTargetsGoal['blink'] = 0.0;
  if (!viewerState.isSpeaking) {
    morphTargetsGoal['aa'] = 0.0;
    morphTargetsGoal['ih'] = 0.0;
    morphTargetsGoal['ou'] = 0.0;
    morphTargetsGoal['ee'] = 0.0;
    morphTargetsGoal['oh'] = 0.0;
  }

  if (wasActive) {
    const currentVRM = viewerState.currentVRM;
    const isDanceOrGroup = Boolean(
      viewerState.isVrmaDanceActive ||
      viewerState.isSoloPracticeDanceActive ||
      (viewerState.groupDance && viewerState.groupDance.isActive)
    );
    if (currentVRM && currentVRM.expressionManager) {
      currentVRM.expressionManager.setValue('blinkLeft', 0.0);
      currentVRM.expressionManager.setValue('blinkRight', 0.0);
    }
    if (currentVRM && currentVRM.humanoid) {
      currentVRM.humanoid.resetNormalizedPose();
      currentVRM.humanoid.update();
      currentVRM.humanoid.autoUpdateHumanBones = isDanceOrGroup;
    }
    if (boneMap['hips'] && boneInitPositions['hips']) {
      boneMap['hips'].position.copy(boneInitPositions['hips']);
    }
    for (const [bName, initQ] of Object.entries(boneInitQuats)) {
      if (boneMap[bName] && initQ) {
        boneMap[bName].quaternion.copy(initQ);
      }
    }
  }
}

export function isLivePoseMirrorActive() {
  return Boolean(viewerState.isLivePoseMirrorActive);
}

export function getLivePoseTelemetry() {
  return {
    active: Boolean(viewerState.isLivePoseMirrorActive),
    boneCount: _boneQuats.size,
    fingerBoneCount: _activeFingerCount,
    hasArkit52: _hasArkit52Data,
    speechDominance01: _speechDominance01,
    blendedArkit52: { ..._blendedArkit52 },
  };
}

/**
 * Applies current live pose frame (up to 47 bones including all 30 fingers) onto VRM normalized bones
 * or raw boneMap. Always resets normalized pose first so omitted fingers never stay stuck.
 * @param {number} dt
 */
export function applyLivePoseMirrorFrame(dt) {
  if (!viewerState.isLivePoseMirrorActive) return false;
  if (viewerState.performanceTier === 'severe') {
    clearLivePose();
    return false;
  }
  if (viewerState.livePoseExpiryTimer > 0) {
    viewerState.livePoseExpiryTimer -= dt;
    if (viewerState.livePoseExpiryTimer <= 0) {
      clearLivePose();
      return false;
    }
  }

  const currentVRM = viewerState.currentVRM;
  const isMirrored = Boolean(viewerState.isDanceMirrored);
  const isVrm0 = Boolean(currentVRM && currentVRM.meta && currentVRM.meta.metaVersion === '0');

  if (currentVRM && currentVRM.humanoid) {
    currentVRM.humanoid.autoUpdateHumanBones = true;
    currentVRM.humanoid.resetNormalizedPose();

    for (const [srcBone, q] of _boneQuats.entries()) {
      const targetBone = isMirrored ? (LIVE_POSE_MIRROR_BONE_MAP[srcBone] || srcBone) : srcBone;
      const normNode = currentVRM.humanoid.getNormalizedBoneNode(targetBone);
      if (!normNode) continue;

      let qx = q[0];
      let qy = q[1];
      let qz = q[2];
      const qw = q[3];
      if (isMirrored) {
        qy = -qy;
        qz = -qz;
      }
      if (isVrm0) {
        qx = -qx;
        qz = -qz;
      }
      _scratchQuat.set(qx, qy, qz, qw).normalize();
      normNode.quaternion.copy(_scratchQuat);
    }

    const hipsNode = currentVRM.humanoid.getNormalizedBoneNode('hips');
    if (hipsNode) {
      _scratchVec.copy(_hipsOffset);
      if (isMirrored) _scratchVec.x = -_scratchVec.x;
      if (isVrm0) {
        _scratchVec.x = -_scratchVec.x;
        _scratchVec.z = -_scratchVec.z;
      }
      if (viewerState.vrmaHipsRestNormPos) {
        hipsNode.position.copy(viewerState.vrmaHipsRestNormPos).add(_scratchVec);
      } else {
        hipsNode.position.add(_scratchVec);
      }
    }
    currentVRM.humanoid.update();
    return true;
  }

  // Fallback for raw glTF rigs without VRM humanoid
  for (const [bName, initQ] of Object.entries(boneInitQuats)) {
    if (boneMap[bName] && initQ) {
      boneMap[bName].quaternion.copy(initQ);
    }
  }
  for (const [srcBone, q] of _boneQuats.entries()) {
    const targetBone = isMirrored ? (LIVE_POSE_MIRROR_BONE_MAP[srcBone] || srcBone) : srcBone;
    const node = boneMap[targetBone];
    const initQ = boneInitQuats[targetBone];
    if (!node || !initQ) continue;
    _scratchQuat.set(q[0], isMirrored ? -q[1] : q[1], isMirrored ? -q[2] : q[2], q[3]).normalize();
    node.quaternion.copy(initQ).multiply(_scratchQuat);
  }
  return true;
}

/**
 * Arbitrates U5 live ARKit-52 facial weights against live U8 speech articulation (120 ms cross-fade)
 * and synthesizes VRM 1.0 preset + micro-expression weights for Tier 3 avatars (shiba_miyuki.vrm).
 * @param {number} dt
 * @param {boolean} u8SpeechActive
 */
export function stepLivePoseFacialArbitration(dt, u8SpeechActive) {
  if (!viewerState.isLivePoseMirrorActive) return;

  const isMirrored = Boolean(viewerState.isDanceMirrored);
  const goalDom = (viewerState.isSpeaking || u8SpeechActive) ? 1.0 : 0.0;
  const step = Number.isFinite(dt) && dt > 0 ? Math.min(1.0, dt / SPEECH_ARBITER_CROSSFADE_SEC) : 0.0;
  if (_speechDominance01 < goalDom) {
    _speechDominance01 = Math.min(goalDom, _speechDominance01 + step);
  } else if (_speechDominance01 > goalDom) {
    _speechDominance01 = Math.max(goalDom, _speechDominance01 - step);
  }

  // Copy raw ARKit-52 (applying L<->R mirror if mirrored)
  for (let i = 0; i < ARKIT52_CANONICAL_NAMES.length; i++) {
    const name = ARKIT52_CANONICAL_NAMES[i];
    const srcName = isMirrored ? (ARKIT52_MIRROR_MAP[name] || name) : name;
    _blendedArkit52[name] = _rawArkit52[srcName] || 0.0;
  }

  // If speech is active, cross-fade lower-face 28 ARKit shapes to U8 speech while preserving eyes
  const d = _speechDominance01;
  if (d > 0.001) {
    const speechArkit = getActiveArkitSpeechWeights();
    for (let i = 0; i < LOWER_FACE_SPEECH_ARKIT_SHAPES.length; i++) {
      const shape = LOWER_FACE_SPEECH_ARKIT_SHAPES[i];
      const spVal = speechArkit && Number.isFinite(speechArkit[shape]) ? speechArkit[shape] : 0.0;
      _blendedArkit52[shape] = THREE.MathUtils.lerp(_blendedArkit52[shape], spVal, d);
    }
    if (speechArkit) {
      if (speechArkit.browInnerUp > 0.005) {
        _blendedArkit52.browInnerUp = Math.max(_blendedArkit52.browInnerUp, speechArkit.browInnerUp * d);
      }
      if (speechArkit.browOuterUpLeft > 0.005) {
        _blendedArkit52.browOuterUpLeft = Math.max(_blendedArkit52.browOuterUpLeft, speechArkit.browOuterUpLeft * d);
      }
      if (speechArkit.browOuterUpRight > 0.005) {
        _blendedArkit52.browOuterUpRight = Math.max(_blendedArkit52.browOuterUpRight, speechArkit.browOuterUpRight * d);
      }
      if (speechArkit.cheekSquintLeft > 0.005) {
        _blendedArkit52.cheekSquintLeft = Math.max(_blendedArkit52.cheekSquintLeft, speechArkit.cheekSquintLeft * d);
      }
      if (speechArkit.cheekSquintRight > 0.005) {
        _blendedArkit52.cheekSquintRight = Math.max(_blendedArkit52.cheekSquintRight, speechArkit.cheekSquintRight * d);
      }
    }
  }

  // Synthesize VRM 1.0 preset + micro-expression weights (Tier 3 shiba_miyuki.vrm parity)
  const bl = _hasArkit52Data
    ? _blendedArkit52.eyeBlinkLeft
    : (isMirrored ? _legacyExprs.blinkRight : _legacyExprs.blinkLeft);
  const br = _hasArkit52Data
    ? _blendedArkit52.eyeBlinkRight
    : (isMirrored ? _legacyExprs.blinkLeft : _legacyExprs.blinkRight);

  morphTargetsGoal['blink'] = Math.min(bl, br);
  morphTargetsCurrent['blink'] = morphTargetsGoal['blink'];
  morphTargetsCurrent['blinkLeft'] = Math.max(0.0, bl - morphTargetsCurrent['blink']);
  morphTargetsCurrent['blinkRight'] = Math.max(0.0, br - morphTargetsCurrent['blink']);

  if (_hasArkit52Data) {
    const jawOpen = _blendedArkit52.jawOpen;
    const mouthClose = _blendedArkit52.mouthClose;
    const funnel = _blendedArkit52.mouthFunnel;
    const pucker = _blendedArkit52.mouthPucker;
    const stretch = 0.5 * (_blendedArkit52.mouthStretchLeft + _blendedArkit52.mouthStretchRight);
    const smile = 0.5 * (_blendedArkit52.mouthSmileLeft + _blendedArkit52.mouthSmileRight);
    const frown = 0.5 * (_blendedArkit52.mouthFrownLeft + _blendedArkit52.mouthFrownRight);
    const cheek = 0.5 * (_blendedArkit52.cheekSquintLeft + _blendedArkit52.cheekSquintRight);
    const eyeWide = 0.5 * (_blendedArkit52.eyeWideLeft + _blendedArkit52.eyeWideRight);
    const browUp = _blendedArkit52.browInnerUp;
    const browDown = 0.5 * (_blendedArkit52.browDownLeft + _blendedArkit52.browDownRight);

    const openSup = 1.0 - mouthClose * 0.85;
    const synOh = clamp01((funnel * 0.85 + jawOpen * pucker * 0.45) * openSup);
    const synOu = clamp01((pucker * 0.88 - synOh * 0.30) * openSup);
    const synAa = clamp01((jawOpen * 0.95 - synOh * 0.55 - synOu * 0.35) * openSup);
    const synEe = clamp01((stretch * 0.72 + smile * 0.30) * clamp01(0.35 + jawOpen) * openSup);
    const synIh = clamp01((stretch * 0.65 * (1.0 - jawOpen * 0.55)) * openSup);

    const speechFrame = u8SpeechActive ? getCurrentScaledSpeechFrame() : null;
    morphTargetsGoal['aa'] = speechFrame ? THREE.MathUtils.lerp(synAa, speechFrame.aa, d) : synAa;
    morphTargetsGoal['oh'] = speechFrame ? THREE.MathUtils.lerp(synOh, speechFrame.oh, d) : synOh;
    morphTargetsGoal['ou'] = speechFrame ? THREE.MathUtils.lerp(synOu, speechFrame.ou, d) : synOu;
    morphTargetsGoal['ee'] = speechFrame ? THREE.MathUtils.lerp(synEe, speechFrame.ee, d) : synEe;
    morphTargetsGoal['ih'] = speechFrame ? THREE.MathUtils.lerp(synIh, speechFrame.ih, d) : synIh;

    morphTargetsGoal['happy'] = Math.min(0.75, clamp01(smile * 0.75 + cheek * 0.35));
    morphTargetsGoal['surprised'] = Math.min(0.85, clamp01(eyeWide * 0.65 + browUp * 0.35));
    morphTargetsGoal['angry'] = Math.min(0.85, clamp01(browDown * 0.75));
    morphTargetsGoal['sad'] = Math.min(0.85, clamp01(frown * 0.75));
    morphTargetsGoal['softCatSmile'] = Math.max(morphTargetsGoal['softCatSmile'] || 0.0, clamp01(smile * 0.85));
    if (pucker > 0.20 && jawOpen < 0.25) {
      morphTargetsGoal['curiousPout'] = Math.max(morphTargetsGoal['curiousPout'] || 0.0, clamp01(pucker * 0.80));
    }
  } else if (!u8SpeechActive && !viewerState.isSpeaking) {
    morphTargetsGoal['aa'] = _legacyExprs.aa;
    morphTargetsGoal['oh'] = _legacyExprs.oh;
    morphTargetsGoal['ih'] = _legacyExprs.ih;
    morphTargetsGoal['ou'] = _legacyExprs.ou;
    morphTargetsGoal['ee'] = _legacyExprs.ee;
  }
}

/**
 * Re-applies live arbitrated 52-channel ARKit weights directly onto Tier 1/2 meshes post-VRM update.
 */
export function applyPostVrmLiveArkit52() {
  if (!viewerState.isLivePoseMirrorActive || !_hasArkit52Data || viewerState.arkit52MorphCount <= 0) {
    return;
  }
  _hasTouchedRawArkit = true;
  for (let m = 0; m < skinnedMeshes.length; m++) {
    const mesh = skinnedMeshes[m];
    const entries = mesh?.userData?._arkit52Entries;
    const infl = mesh?.morphTargetInfluences;
    if (!entries || !infl) continue;
    for (let e = 0; e < entries.length; e++) {
      const pair = entries[e];
      infl[pair[1]] = _blendedArkit52[pair[0]] || 0.0;
    }
  }
}

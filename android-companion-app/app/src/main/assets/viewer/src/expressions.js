/**
 * Emotion, viseme, ARKit-52 fallback, morph alias, humanoid bone mapping, and Android bridge helpers.
 * @module expressions
 */
import * as THREE from 'three';
import {
  viewerState,
  boneMap,
  boneAnglesCurrent,
  boneAnglesGoal,
  morphTargetsCurrent,
  morphTargetsGoal,
  skinnedMeshes,
} from './state.js';

export const EMOTIONS = ['neutral', 'happy', 'angry', 'sad', 'relaxed', 'surprised'];
export const VISEMES = ['aa', 'ih', 'ou', 'ee', 'oh'];
export const BODY_MORPHS = ['Body_Bust_Size', 'Body_Waist_Slim', 'Body_Hip_Width', 'Body_Thigh_Full'];
export const MICRO_EXPRESSIONS = ['cheekBlush', 'softCatSmile', 'sleepyHalfLid', 'curiousPout', 'yawnOpen'];
export const DRAPE_MORPHS = ['Sit_Chair_Drape', 'Lean_Desk_Drape'];
export const LIVELINESS_SCALES = { calm: 0.65, natural: 1.0, expressive: 1.35 };

// Initialize morph target dictionaries deterministically
[...EMOTIONS, 'blink', ...VISEMES, ...BODY_MORPHS, ...MICRO_EXPRESSIONS, ...DRAPE_MORPHS].forEach((k) => {
  morphTargetsCurrent[k] = 0.0;
  morphTargetsGoal[k] = 0.0;
});
morphTargetsGoal['neutral'] = 1.0;

/** Maps canonical VRM 1.0 preset names to Shiba Miyuki V9.1 VRoid Face.baked.001 morph target names. */
export const MORPH_ALIASES = {
  happy: ['happy', 'Face.M_F00_000_00_Fcl_ALL_Joy'],
  relaxed: ['relaxed', 'Face.M_F00_000_00_Fcl_ALL_Fun'],
  angry: ['angry', 'Face.M_F00_000_00_Fcl_ALL_Angry'],
  sad: ['sad', 'Face.M_F00_000_00_Fcl_ALL_Sorrow'],
  surprised: ['surprised', 'Face.M_F00_000_00_Fcl_ALL_Surprised'],
  blink: ['blink', 'Face.M_F00_000_00_Fcl_EYE_Close'],
  aa: ['aa', 'Face.M_F00_000_00_Fcl_MTH_A'],
  ih: ['ih', 'Face.M_F00_000_00_Fcl_MTH_I'],
  ou: ['ou', 'Face.M_F00_000_00_Fcl_MTH_U'],
  ee: ['ee', 'Face.M_F00_000_00_Fcl_MTH_E'],
  oh: ['oh', 'Face.M_F00_000_00_Fcl_MTH_O'],
};

/** 52 canonical ARKit blendshape names. */
export const ARKIT52_CANONICAL_NAMES = [
  'eyeBlinkLeft', 'eyeLookDownLeft', 'eyeLookInLeft', 'eyeLookOutLeft', 'eyeLookUpLeft', 'eyeSquintLeft', 'eyeWideLeft',
  'eyeBlinkRight', 'eyeLookDownRight', 'eyeLookInRight', 'eyeLookOutRight', 'eyeLookUpRight', 'eyeSquintRight', 'eyeWideRight',
  'jawForward', 'jawLeft', 'jawRight', 'jawOpen',
  'mouthClose', 'mouthFunnel', 'mouthPucker', 'mouthLeft', 'mouthRight',
  'mouthSmileLeft', 'mouthSmileRight', 'mouthFrownLeft', 'mouthFrownRight',
  'mouthDimpleLeft', 'mouthDimpleRight', 'mouthStretchLeft', 'mouthStretchRight',
  'mouthRollLower', 'mouthRollUpper', 'mouthShrugLower', 'mouthShrugUpper',
  'mouthPressLeft', 'mouthPressRight', 'mouthLowerDownLeft', 'mouthLowerDownRight',
  'mouthUpperUpLeft', 'mouthUpperUpRight',
  'browDownLeft', 'browDownRight', 'browInnerUp', 'browOuterUpLeft', 'browOuterUpRight',
  'cheekPuff', 'cheekSquintLeft', 'cheekSquintRight',
  'noseSneerLeft', 'noseSneerRight',
  'tongueOut',
];

export const ARKIT52_TOKEN_TO_CANONICAL = Object.fromEntries(
  ARKIT52_CANONICAL_NAMES.map((name) => [name.toLowerCase(), name])
);

/**
 * Strips known blendshape prefixes and separators for ARKit-52 matching.
 * @param {string} rawName
 * @returns {string}
 */
export function normalizeArkitShapeToken(rawName) {
  let s = String(rawName || '').trim();
  while (true) {
    const dotIdx = s.indexOf('.');
    if (dotIdx > 0 && dotIdx < s.length - 1) {
      const prefix = s.slice(0, dotIdx).toLowerCase();
      if (prefix === 'arkit' || prefix.startsWith('blendshape') || prefix === 'face' || prefix === 'bs' || prefix === 'morph') {
        s = s.slice(dotIdx + 1);
        continue;
      }
    }
    break;
  }
  return s.replace(/[_\-\s]+/g, '').toLowerCase();
}

/**
 * Detects whether the loaded meshes need ARKit-52 fallback morph mapping.
 */
export function detectArkit52FallbackAvailability() {
  let hasVrm1Presets = false;
  const currentVRM = viewerState.currentVRM;
  if (currentVRM && currentVRM.expressionManager && Array.isArray(currentVRM.expressionManager.expressions)) {
    const names = new Set(
      currentVRM.expressionManager.expressions.map((e) => (e && e.expressionName ? String(e.expressionName).toLowerCase() : ''))
    );
    hasVrm1Presets = names.has('happy') || names.has('aa') || names.has('blink');
  }
  const vrmBoundByMesh = new Map();
  if (currentVRM && currentVRM.expressionManager && Array.isArray(currentVRM.expressionManager.expressions)) {
    for (const expr of currentVRM.expressionManager.expressions) {
      const binds = expr && (expr.binds || expr._binds);
      if (!Array.isArray(binds)) continue;
      for (const bind of binds) {
        const prims = bind && bind.primitives;
        const bindIdx = bind && bind.index;
        if (!Array.isArray(prims) || typeof bindIdx !== 'number') continue;
        for (const prim of prims) {
          let set = vrmBoundByMesh.get(prim);
          if (!set) {
            set = new Set();
            vrmBoundByMesh.set(prim, set);
          }
          set.add(bindIdx);
        }
      }
    }
  }
  let hasNativeFclOrVrm = false;
  const seenArkit = new Set();
  for (const mesh of skinnedMeshes) {
    const dict = mesh.morphTargetDictionary;
    if (!dict) continue;
    mesh.userData._arkit52Map = {};
    mesh.userData._vrmBoundMorphSet = vrmBoundByMesh.get(mesh) || null;
    for (const [shapeName, idx] of Object.entries(dict)) {
      if (
        shapeName === 'Face.M_F00_000_00_Fcl_ALL_Joy' ||
        shapeName === 'Face.M_F00_000_00_Fcl_MTH_A' ||
        shapeName === 'Face.M_F00_000_00_Fcl_EYE_Close' ||
        shapeName === 'happy' ||
        shapeName === 'aa' ||
        shapeName === 'blink'
      ) {
        hasNativeFclOrVrm = true;
      }
      const tok = normalizeArkitShapeToken(shapeName);
      const canonical = ARKIT52_TOKEN_TO_CANONICAL[tok];
      if (canonical && mesh.userData._arkit52Map[canonical] === undefined) {
        mesh.userData._arkit52Map[canonical] = idx;
        seenArkit.add(canonical);
      }
    }
    mesh.userData._arkit52Entries = Object.entries(mesh.userData._arkit52Map);
  }
  const arkitCount = seenArkit.size;
  viewerState.arkit52MorphCount = arkitCount;
  viewerState.hasArkit52Fallback = !hasVrm1Presets && !hasNativeFclOrVrm && arkitCount > 0;
}

const _arkitCompositeScratch = Object.fromEntries(ARKIT52_CANONICAL_NAMES.map((n) => [n, 0.0]));

/**
 * Applies synthesized ARKit-52 blendshape weights from current emotion/viseme/eye look-at state,
 * or direct U8 23-channel speech & prosody weights when provided (avoiding vowel double-driving).
 * @param {Record<string, number>|null} [directSpeechWeights]
 */
export function applyArkit52FallbackWeights(directSpeechWeights = null) {
  if (!viewerState.hasArkit52Fallback || skinnedMeshes.length === 0) return;
  const w = _arkitCompositeScratch;
  for (let i = 0; i < ARKIT52_CANONICAL_NAMES.length; i++) {
    w[ARKIT52_CANONICAL_NAMES[i]] = 0.0;
  }
  const add = (name, delta) => {
    if (delta > 0) w[name] = Math.min(1.0, (w[name] || 0.0) + delta);
  };

  const happy = Math.max(0, morphTargetsCurrent['happy'] || 0);
  const relaxed = Math.max(0, morphTargetsCurrent['relaxed'] || 0);
  const sad = Math.max(0, morphTargetsCurrent['sad'] || 0);
  const angry = Math.max(0, morphTargetsCurrent['angry'] || 0);
  const surprised = Math.max(0, morphTargetsCurrent['surprised'] || 0);

  if (happy > 0) {
    add('mouthSmileLeft', happy * 0.85);
    add('mouthSmileRight', happy * 0.85);
    add('cheekSquintLeft', happy * 0.55);
    add('cheekSquintRight', happy * 0.55);
    add('eyeSquintLeft', happy * 0.35);
    add('eyeSquintRight', happy * 0.35);
  }
  if (relaxed > 0) {
    add('mouthSmileLeft', relaxed * 0.42);
    add('mouthSmileRight', relaxed * 0.42);
    add('eyeSquintLeft', relaxed * 0.28);
    add('eyeSquintRight', relaxed * 0.28);
  }
  if (sad > 0) {
    add('mouthFrownLeft', sad * 0.72);
    add('mouthFrownRight', sad * 0.72);
    add('browInnerUp', sad * 0.75);
  }
  if (angry > 0) {
    add('browDownLeft', angry * 0.85);
    add('browDownRight', angry * 0.85);
    add('noseSneerLeft', angry * 0.45);
    add('noseSneerRight', angry * 0.45);
    add('mouthFrownLeft', angry * 0.45);
    add('mouthFrownRight', angry * 0.45);
  }
  if (surprised > 0) {
    add('eyeWideLeft', surprised * 0.80);
    add('eyeWideRight', surprised * 0.80);
    add('browInnerUp', surprised * 0.70);
    add('jawOpen', surprised * 0.38);
  }

  if (directSpeechWeights) {
    for (let i = 0; i < ARKIT52_CANONICAL_NAMES.length; i++) {
      const shapeName = ARKIT52_CANONICAL_NAMES[i];
      const val = directSpeechWeights[shapeName];
      if (val > 0.0005) {
        add(shapeName, val);
      }
    }
  } else {
    const aa = Math.max(0, morphTargetsCurrent['aa'] || 0);
    const ih = Math.max(0, morphTargetsCurrent['ih'] || 0);
    const ou = Math.max(0, morphTargetsCurrent['ou'] || 0);
    const ee = Math.max(0, morphTargetsCurrent['ee'] || 0);
    const oh = Math.max(0, morphTargetsCurrent['oh'] || 0);
    if (aa > 0) { add('jawOpen', aa * 0.78); add('mouthLowerDownLeft', aa * 0.35); add('mouthLowerDownRight', aa * 0.35); }
    if (ih > 0) { add('mouthStretchLeft', ih * 0.55); add('mouthStretchRight', ih * 0.55); add('jawOpen', ih * 0.22); }
    if (ou > 0) { add('mouthPucker', ou * 0.82); add('mouthFunnel', ou * 0.45); add('jawOpen', ou * 0.25); }
    if (ee > 0) { add('mouthStretchLeft', ee * 0.65); add('mouthStretchRight', ee * 0.65); add('mouthSmileLeft', ee * 0.30); add('mouthSmileRight', ee * 0.30); }
    if (oh > 0) { add('mouthFunnel', oh * 0.82); add('jawOpen', oh * 0.52); }
  }

  const blink = Math.max(0, morphTargetsCurrent['blink'] || 0);
  add('eyeBlinkLeft', blink);
  add('eyeBlinkRight', blink);

  const lookUpAmt = THREE.MathUtils.clamp(-viewerState.eyeLookAtPitch * 2.0, 0, 1);
  const lookDownAmt = THREE.MathUtils.clamp(viewerState.eyeLookAtPitch * 2.0, 0, 1);
  const lookLeftAmt = THREE.MathUtils.clamp(-viewerState.eyeLookAtYaw * 1.6, 0, 1);
  const lookRightAmt = THREE.MathUtils.clamp(viewerState.eyeLookAtYaw * 1.6, 0, 1);
  add('eyeLookUpLeft', lookUpAmt);
  add('eyeLookUpRight', lookUpAmt);
  add('eyeLookDownLeft', lookDownAmt);
  add('eyeLookDownRight', lookDownAmt);
  add('eyeLookOutLeft', lookLeftAmt);
  add('eyeLookInRight', lookLeftAmt);
  add('eyeLookInLeft', lookRightAmt);
  add('eyeLookOutRight', lookRightAmt);

  for (let m = 0; m < skinnedMeshes.length; m++) {
    const mesh = skinnedMeshes[m];
    const entries = mesh.userData && mesh.userData._arkit52Entries;
    const infl = mesh.morphTargetInfluences;
    if (!entries || !infl) continue;
    for (let e = 0; e < entries.length; e++) {
      const pair = entries[e];
      infl[pair[1]] = w[pair[0]] || 0.0;
    }
  }
}

/** Maps VRoid J_Bip_* node names to VRM humanoid bone keys. */
export const JBIP_TO_HUMANOID = {
  J_Bip_C_Hips: 'hips',
  J_Bip_C_Spine: 'spine',
  J_Bip_C_Chest: 'chest',
  J_Bip_C_UpperChest: 'upperChest',
  J_Bip_C_Neck: 'neck',
  J_Bip_C_Head: 'head',
  J_Adj_L_FaceEye: 'leftEye',
  J_Adj_R_FaceEye: 'rightEye',
  J_Bip_L_Shoulder: 'leftShoulder',
  J_Bip_L_UpperArm: 'leftUpperArm',
  J_Bip_L_LowerArm: 'leftLowerArm',
  J_Bip_L_Hand: 'leftHand',
  J_Bip_R_Shoulder: 'rightShoulder',
  J_Bip_R_UpperArm: 'rightUpperArm',
  J_Bip_R_LowerArm: 'rightLowerArm',
  J_Bip_R_Hand: 'rightHand',
  J_Bip_L_UpperLeg: 'leftUpperLeg',
  J_Bip_L_LowerLeg: 'leftLowerLeg',
  J_Bip_L_Foot: 'leftFoot',
  J_Bip_L_ToeBase: 'leftToes',
  J_Bip_R_UpperLeg: 'rightUpperLeg',
  J_Bip_R_LowerLeg: 'rightLowerLeg',
  J_Bip_R_Foot: 'rightFoot',
  J_Bip_R_ToeBase: 'rightToes',
  J_Bip_L_Thumb1: 'leftThumbMetacarpal',
  J_Bip_L_Thumb2: 'leftThumbProximal',
  J_Bip_L_Thumb3: 'leftThumbDistal',
  J_Bip_L_Index1: 'leftIndexProximal',
  J_Bip_L_Index2: 'leftIndexIntermediate',
  J_Bip_L_Index3: 'leftIndexDistal',
  J_Bip_L_Middle1: 'leftMiddleProximal',
  J_Bip_L_Middle2: 'leftMiddleIntermediate',
  J_Bip_L_Middle3: 'leftMiddleDistal',
  J_Bip_L_Ring1: 'leftRingProximal',
  J_Bip_L_Ring2: 'leftRingIntermediate',
  J_Bip_L_Ring3: 'leftRingDistal',
  J_Bip_L_Little1: 'leftLittleProximal',
  J_Bip_L_Little2: 'leftLittleIntermediate',
  J_Bip_L_Little3: 'leftLittleDistal',
  J_Bip_R_Thumb1: 'rightThumbMetacarpal',
  J_Bip_R_Thumb2: 'rightThumbProximal',
  J_Bip_R_Thumb3: 'rightThumbDistal',
  J_Bip_R_Index1: 'rightIndexProximal',
  J_Bip_R_Index2: 'rightIndexIntermediate',
  J_Bip_R_Index3: 'rightIndexDistal',
  J_Bip_R_Middle1: 'rightMiddleProximal',
  J_Bip_R_Middle2: 'rightMiddleIntermediate',
  J_Bip_R_Middle3: 'rightMiddleDistal',
  J_Bip_R_Ring1: 'rightRingProximal',
  J_Bip_R_Ring2: 'rightRingIntermediate',
  J_Bip_R_Ring3: 'rightRingDistal',
  J_Bip_R_Little1: 'rightLittleProximal',
  J_Bip_R_Little2: 'rightLittleIntermediate',
  J_Bip_R_Little3: 'rightLittleDistal',
};

export const HUMANOID_BONE_NAMES = new Set([
  ...Object.values(JBIP_TO_HUMANOID),
  'hips', 'spine', 'chest', 'upperChest', 'neck', 'head',
  'leftShoulder', 'leftUpperArm', 'leftLowerArm', 'leftHand',
  'rightShoulder', 'rightUpperArm', 'rightLowerArm', 'rightHand',
  'leftUpperLeg', 'leftLowerLeg', 'leftFoot', 'leftToes',
  'rightUpperLeg', 'rightLowerLeg', 'rightFoot', 'rightToes',
]);

/**
 * Ensures bone angle interpolation state exists for a mapped humanoid bone.
 * @param {string} name
 * @returns {boolean}
 */
export function ensureBoneAngleState(name) {
  if (!boneMap[name]) return false;
  if (!boneAnglesCurrent[name]) {
    boneAnglesCurrent[name] = { x: 0, y: 0, z: 0 };
    boneAnglesGoal[name] = { x: 0, y: 0, z: 0 };
  }
  return true;
}

/**
 * Sets target Euler angle for a bone axis.
 * @param {string} name
 * @param {'x'|'y'|'z'} axis
 * @param {number} value
 */
export function setBoneGoal(name, axis, value) {
  if (ensureBoneAngleState(name)) {
    boneAnglesGoal[name][axis] = value;
  }
}

/**
 * Dispatches a callback event to native Android `window.AndroidBridge`.
 * @param {string} method
 * @param {*} payload
 */
export function notifyAndroid(method, payload) {
  try {
    if (typeof window !== 'undefined' && window.AndroidBridge && typeof window.AndroidBridge[method] === 'function') {
      if (payload === undefined || payload === '') {
        window.AndroidBridge[method]();
      } else {
        window.AndroidBridge[method](typeof payload === 'string' ? payload : JSON.stringify(payload));
      }
    }
  } catch (e) {
    console.warn('AndroidBridge error:', e);
  }
}

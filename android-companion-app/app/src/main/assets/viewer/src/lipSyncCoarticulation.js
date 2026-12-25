/**
 * Audio-driven ARKit-52 lip-sync & micro-expression co-articulation solver (U8) for Android Three.js WebView.
 * Strictly acyclic ES module importing only `three`, `./state.js`, and `./expressions.js`.
 * Zero per-frame heap allocations in `stepLipSyncCoarticulation` and `applyPostVrmArkitSpeech`.
 * @module lipSyncCoarticulation
 */
import * as THREE from 'three';
import {
  viewerState,
  morphTargetsCurrent,
  morphTargetsGoal,
  skinnedMeshes,
} from './state.js';
import {
  VISEMES,
  ARKIT52_CANONICAL_NAMES,
} from './expressions.js';

export const SPEECH_ARKIT52_SHAPE_NAMES = Object.freeze([
  'jawOpen',
  'mouthClose',
  'mouthFunnel',
  'mouthPucker',
  'mouthRollLower',
  'mouthRollUpper',
  'mouthPressLeft',
  'mouthPressRight',
  'mouthStretchLeft',
  'mouthStretchRight',
  'mouthSmileLeft',
  'mouthSmileRight',
  'mouthLowerDownLeft',
  'mouthLowerDownRight',
  'mouthUpperUpLeft',
  'mouthUpperUpRight',
  'mouthShrugUpper',
  'tongueOut',
  'browInnerUp',
  'browOuterUpLeft',
  'browOuterUpRight',
  'cheekSquintLeft',
  'cheekSquintRight',
]);

// Subset of ARKit speech shapes that can also be driven by VRM10 emotion clips (happy/surprised/sad)
const EMOTION_SHARED_ARKIT_SHAPES = new Set([
  'jawOpen',
  'mouthSmileLeft',
  'mouthSmileRight',
  'browInnerUp',
  'browOuterUpLeft',
  'browOuterUpRight',
  'cheekSquintLeft',
  'cheekSquintRight',
]);

const BILABIAL_ATTACK_TAU = 0.022;
const BILABIAL_RELEASE_TAU = 0.055;
const MOUTH_ATTACK_TAU = 0.032;
const MOUTH_RELEASE_TAU = 0.078;
const PROSODY_ATTACK_TAU = 0.065;
const PROSODY_RELEASE_TAU = 0.130;
const FRAME_EXPIRY_SEC = 0.35;
const MAX_JSON_CHARS = 1024;

function createZeroFrame() {
  return {
    jawOpen: 0,
    mouthClose: 0,
    mouthFunnel: 0,
    mouthPucker: 0,
    mouthRollLower: 0,
    mouthRollUpper: 0,
    mouthPress: 0,
    mouthStretch: 0,
    mouthSmile: 0,
    mouthLowerDown: 0,
    mouthUpperUp: 0,
    mouthShrugUpper: 0,
    tongueOut: 0,
    browInnerUp: 0,
    browOuterUp: 0,
    cheekSquint: 0,
    breathInhale: 0,
    syllableStress: 0,
    audioRms: 0,
    aa: 0,
    ih: 0,
    ou: 0,
    ee: 0,
    oh: 0,
  };
}

// Pre-allocated module-level scratch buffers for zero-GC 60-120 Hz stepping
const _targetFrame = createZeroFrame();
const _currentFrame = createZeroFrame();
const _scaledFrame = createZeroFrame();
const _arkitSpeechWeights = Object.fromEntries(SPEECH_ARKIT52_SHAPE_NAMES.map((n) => [n, 0.0]));
const _touchedArkitFlags = new Uint8Array(SPEECH_ARKIT52_SHAPE_NAMES.length);
const _speechMicroAccents = {
  softCatSmile: 0.0,
  curiousPout: 0.0,
  yawnOpen: 0.0,
  surprised: 0.0,
};

let _hasAnyTouchedArkit = false;
let _hasDirectSpeechFrame = false;

const SHORT_TO_FIELD = Object.freeze({
  jo: 'jawOpen',
  mc: 'mouthClose',
  mf: 'mouthFunnel',
  mp: 'mouthPucker',
  mrl: 'mouthRollLower',
  mru: 'mouthRollUpper',
  mpr: 'mouthPress',
  mst: 'mouthStretch',
  msm: 'mouthSmile',
  mld: 'mouthLowerDown',
  muu: 'mouthUpperUp',
  msu: 'mouthShrugUpper',
  to: 'tongueOut',
  biu: 'browInnerUp',
  bou: 'browOuterUp',
  cs: 'cheekSquint',
  br: 'breathInhale',
  ss: 'syllableStress',
  rms: 'audioRms',
  aa: 'aa',
  ih: 'ih',
  ou: 'ou',
  ee: 'ee',
  oh: 'oh',
});

const ALL_FRAME_FIELDS = Object.freeze(Object.keys(_targetFrame));

function clampSafe01(v) {
  const num = Number(v);
  return Number.isFinite(num) ? THREE.MathUtils.clamp(num, 0.0, 1.0) : 0.0;
}

function zeroFrameInPlace(frame) {
  for (let i = 0; i < ALL_FRAME_FIELDS.length; i++) {
    frame[ALL_FRAME_FIELDS[i]] = 0.0;
  }
}

function isFrameNearZero(frame, eps = 0.002) {
  for (let i = 0; i < ALL_FRAME_FIELDS.length; i++) {
    if (frame[ALL_FRAME_FIELDS[i]] > eps) return false;
  }
  return true;
}

function stepChannel(cur, goal, dt, attackTau, releaseTau) {
  const tau = Math.max(0.004, goal > cur ? attackTau : releaseTau);
  const alpha = 1.0 - Math.exp(-dt / tau);
  const next = cur + (goal - cur) * alpha;
  if (next < 0.001 && goal <= 0.001) return 0.0;
  return THREE.MathUtils.clamp(next, 0.0, 1.0);
}

/**
 * Parses and sanitizes an incoming compact JSON string (or plain object) into the active speech target.
 * Accepts both compact wire keys (`jo`, `mc`, ...) and full camelCase keys (`jawOpen`, `mouthClose`, ...).
 * @param {string|Record<string, number>|null|undefined} frameInput
 * @returns {boolean} True if a valid frame object was accepted.
 */
export function setSpeechArticulationFrame(frameInput) {
  zeroFrameInPlace(_targetFrame);
  if (frameInput === null || frameInput === undefined) {
    viewerState.speechArticulationTimer = 0.0;
    return true;
  }

  let obj = null;
  if (typeof frameInput === 'string') {
    const trimmed = frameInput.trim();
    if (!trimmed || trimmed.length > MAX_JSON_CHARS || trimmed.includes('<') || trimmed.includes('>')) {
      viewerState.speechArticulationTimer = 0.0;
      return false;
    }
    try {
      obj = JSON.parse(trimmed);
    } catch (_) {
      viewerState.speechArticulationTimer = 0.0;
      return false;
    }
  } else if (typeof frameInput === 'object' && !Array.isArray(frameInput)) {
    obj = frameInput;
  } else {
    viewerState.speechArticulationTimer = 0.0;
    return false;
  }

  if (!obj || typeof obj !== 'object' || Array.isArray(obj)) {
    viewerState.speechArticulationTimer = 0.0;
    return false;
  }

  let anyNonZero = false;
  for (const [rawKey, rawVal] of Object.entries(obj)) {
    if (typeof rawVal !== 'number') continue;
    const field = Object.prototype.hasOwnProperty.call(SHORT_TO_FIELD, rawKey)
      ? SHORT_TO_FIELD[rawKey]
      : (Object.prototype.hasOwnProperty.call(_targetFrame, rawKey) ? rawKey : null);
    if (!field) continue;
    const val = clampSafe01(rawVal);
    if (val > 0.0005) {
      _targetFrame[field] = val;
      anyNonZero = true;
    }
  }

  if (anyNonZero) {
    _hasDirectSpeechFrame = true;
    viewerState.speechArticulationTimer = FRAME_EXPIRY_SEC;
    viewerState.explicitVisemeTimer = FRAME_EXPIRY_SEC;
  } else {
    viewerState.speechArticulationTimer = 0.0;
  }
  return true;
}

/**
 * Clears target speech articulation smoothly (used when `setSpeaking(false)` is called).
 */
export function clearSpeechArticulationTarget() {
  zeroFrameInPlace(_targetFrame);
  viewerState.speechArticulationTimer = 0.0;
}

/**
 * Hard-resets speech articulation state and releases any touched ARKit shapes (e.g., on model reload).
 */
export function resetLipSyncCoarticulation() {
  zeroFrameInPlace(_targetFrame);
  zeroFrameInPlace(_currentFrame);
  zeroFrameInPlace(_scaledFrame);
  _speechMicroAccents.softCatSmile = 0.0;
  _speechMicroAccents.curiousPout = 0.0;
  _speechMicroAccents.yawnOpen = 0.0;
  _speechMicroAccents.surprised = 0.0;
  _hasDirectSpeechFrame = false;
  viewerState.speechArticulationTimer = 0.0;
  clearHybridArkitSpeechMorphs();
}

/**
 * Returns whether audio/phoneme-driven U8 speech co-articulation currently owns the mouth.
 */
export function isSpeechArticulationActive() {
  return _hasDirectSpeechFrame && (viewerState.speechArticulationTimer > 0.0 || !isFrameNearZero(_currentFrame));
}

/**
 * Returns the live pooled speech micro-expression accent struct (`softCatSmile`, `curiousPout`, `yawnOpen`, `surprised`).
 */
export function getSpeechMicroAccents() {
  return _speechMicroAccents;
}

/**
 * Returns the live scaled ARKit-52 speech & prosody channel map (for Tier 1 Pure ARKit-52 fallback).
 */
export function getActiveArkitSpeechWeights() {
  return _arkitSpeechWeights;
}

/**
 * Returns a read-only view of the currently smoothed + profile-scaled articulation frame (for QA/tests).
 */
export function getCurrentScaledSpeechFrame() {
  return _scaledFrame;
}

/**
 * Checks whether any loaded SkinnedMeshRenderer exposes canonical ARKit-52 mouth speech morphs.
 */
export function hasAnyArkitSpeechMeshShape() {
  if (viewerState.arkit52MorphCount <= 0) return false;
  for (let m = 0; m < skinnedMeshes.length; m++) {
    const map = skinnedMeshes[m]?.userData?._arkit52Map;
    if (!map) continue;
    if (
      map.jawOpen !== undefined ||
      map.mouthClose !== undefined ||
      map.mouthFunnel !== undefined ||
      map.mouthPucker !== undefined ||
      map.mouthStretchLeft !== undefined
    ) {
      return true;
    }
  }
  return false;
}

/**
 * Scales a raw speech frame for render profile (`AnimeToon` vs `SemiRealisticPBR`),
 * Option 1 ASMR whisper mode, active emotion, and thermal performance tier (`severe`).
 * 1:1 parity with Shared Core `SpeechArticulationFrame.ScaleForProfile` + severe thermal guard.
 */
export function scaleSpeechFrameForProfile(src, outFrame, renderProfile, isAsmrWhisper, currentEmotion, performanceTier) {
  const isPbr = String(renderProfile || '').toLowerCase() === 'semirealisticpbr';
  const emotionLower = String(currentEmotion || 'neutral').toLowerCase();
  const negativeMood = emotionLower === 'angry' || emotionLower === 'sad';
  const severeThermal = String(performanceTier || 'nominal').toLowerCase() === 'severe';

  let mouthScale = isPbr ? 0.96 : 0.86;
  let jawScale = isPbr ? 0.95 : 0.84;
  let stretchScale = isPbr ? 0.95 : 0.82;
  let tongueScale = isPbr ? 0.90 : 0.65;
  let browScale = isPbr ? 0.95 : 0.82;
  let cheekScale = negativeMood ? 0.0 : (isPbr ? 0.95 : 0.90);

  if (isAsmrWhisper) {
    mouthScale *= 0.62;
    jawScale *= 0.60;
    stretchScale *= 0.60;
    tongueScale *= 0.45;
    browScale *= 0.28;
    cheekScale *= 0.65;
  }
  if (severeThermal) {
    browScale = 0.0;
    cheekScale = 0.0;
  }

  let browInner = clampSafe01(src.browInnerUp * browScale);
  let browOuter = clampSafe01(src.browOuterUp * browScale);
  if (isAsmrWhisper) {
    browInner = Math.min(browInner, 0.14);
    browOuter = Math.min(browOuter, 0.10);
  }
  const vowelScale = isAsmrWhisper ? 0.54 : (isPbr ? 0.94 : 0.86);

  outFrame.jawOpen = clampSafe01(src.jawOpen * jawScale);
  outFrame.mouthClose = clampSafe01(src.mouthClose * (isAsmrWhisper ? 0.72 : 1.0));
  outFrame.mouthFunnel = clampSafe01(src.mouthFunnel * mouthScale);
  outFrame.mouthPucker = clampSafe01(src.mouthPucker * mouthScale);
  outFrame.mouthRollLower = clampSafe01(src.mouthRollLower * mouthScale);
  outFrame.mouthRollUpper = clampSafe01(src.mouthRollUpper * mouthScale);
  outFrame.mouthPress = clampSafe01(src.mouthPress * (isAsmrWhisper ? 0.70 : mouthScale));
  outFrame.mouthStretch = clampSafe01(src.mouthStretch * stretchScale);
  outFrame.mouthSmile = clampSafe01(src.mouthSmile * (negativeMood ? 0.15 : (severeThermal ? 0.0 : mouthScale)));
  outFrame.mouthLowerDown = clampSafe01(src.mouthLowerDown * jawScale);
  outFrame.mouthUpperUp = clampSafe01(src.mouthUpperUp * mouthScale);
  outFrame.mouthShrugUpper = clampSafe01(src.mouthShrugUpper * mouthScale);
  outFrame.tongueOut = clampSafe01(src.tongueOut * tongueScale);

  outFrame.browInnerUp = browInner;
  outFrame.browOuterUp = browOuter;
  outFrame.cheekSquint = clampSafe01(src.cheekSquint * cheekScale);
  outFrame.breathInhale = clampSafe01(src.breathInhale * (isAsmrWhisper ? 0.75 : 1.0));
  outFrame.syllableStress = clampSafe01(src.syllableStress * (severeThermal ? 0.0 : 1.0));
  outFrame.audioRms = clampSafe01(src.audioRms);

  outFrame.aa = clampSafe01(src.aa * vowelScale);
  outFrame.ih = clampSafe01(src.ih * vowelScale);
  outFrame.ou = clampSafe01(src.ou * vowelScale);
  outFrame.ee = clampSafe01(src.ee * vowelScale);
  outFrame.oh = clampSafe01(src.oh * vowelScale);
}

function populateArkitSpeechWeightMap(frame) {
  _arkitSpeechWeights.jawOpen = frame.jawOpen;
  _arkitSpeechWeights.mouthClose = frame.mouthClose;
  _arkitSpeechWeights.mouthFunnel = frame.mouthFunnel;
  _arkitSpeechWeights.mouthPucker = frame.mouthPucker;
  _arkitSpeechWeights.mouthRollLower = frame.mouthRollLower;
  _arkitSpeechWeights.mouthRollUpper = frame.mouthRollUpper;
  _arkitSpeechWeights.mouthPressLeft = frame.mouthPress;
  _arkitSpeechWeights.mouthPressRight = frame.mouthPress;
  _arkitSpeechWeights.mouthStretchLeft = frame.mouthStretch;
  _arkitSpeechWeights.mouthStretchRight = frame.mouthStretch;
  _arkitSpeechWeights.mouthSmileLeft = frame.mouthSmile;
  _arkitSpeechWeights.mouthSmileRight = frame.mouthSmile;
  _arkitSpeechWeights.mouthLowerDownLeft = frame.mouthLowerDown;
  _arkitSpeechWeights.mouthLowerDownRight = frame.mouthLowerDown;
  _arkitSpeechWeights.mouthUpperUpLeft = frame.mouthUpperUp;
  _arkitSpeechWeights.mouthUpperUpRight = frame.mouthUpperUp;
  _arkitSpeechWeights.mouthShrugUpper = frame.mouthShrugUpper;
  _arkitSpeechWeights.tongueOut = frame.tongueOut;
  _arkitSpeechWeights.browInnerUp = frame.browInnerUp;
  _arkitSpeechWeights.browOuterUpLeft = frame.browOuterUp;
  _arkitSpeechWeights.browOuterUpRight = frame.browOuterUp;
  _arkitSpeechWeights.cheekSquintLeft = frame.cheekSquint;
  _arkitSpeechWeights.cheekSquintRight = frame.cheekSquint;
}

/**
 * Advances the asymmetric co-articulation damper and projects targets to Tier 1/2/3 expression state.
 * Call BEFORE `currentVRM.update(dt)` inside `updateProceduralAnimation(dt)`.
 * @param {number} dt
 * @param {boolean} isAsmrWhisper
 */
export function stepLipSyncCoarticulation(dt, isAsmrWhisper = false) {
  if (!Number.isFinite(dt) || dt <= 1e-6) return;
  const safeDt = Math.min(dt, 0.10);

  if (viewerState.speechArticulationTimer > 0.0) {
    viewerState.speechArticulationTimer = Math.max(0.0, viewerState.speechArticulationTimer - safeDt);
    if (viewerState.speechArticulationTimer <= 0.0) {
      zeroFrameInPlace(_targetFrame);
    }
  }

  if (!_hasDirectSpeechFrame) {
    _speechMicroAccents.softCatSmile = 0.0;
    _speechMicroAccents.curiousPout = 0.0;
    _speechMicroAccents.yawnOpen = 0.0;
    _speechMicroAccents.surprised = 0.0;
    return;
  }

  const vowelCloseTau = _targetFrame.mouthClose > 0.45 ? BILABIAL_ATTACK_TAU : MOUTH_RELEASE_TAU;
  _currentFrame.jawOpen = stepChannel(_currentFrame.jawOpen, _targetFrame.jawOpen, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU);
  _currentFrame.mouthClose = stepChannel(_currentFrame.mouthClose, _targetFrame.mouthClose, safeDt, BILABIAL_ATTACK_TAU, BILABIAL_RELEASE_TAU);
  _currentFrame.mouthFunnel = stepChannel(_currentFrame.mouthFunnel, _targetFrame.mouthFunnel, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU);
  _currentFrame.mouthPucker = stepChannel(_currentFrame.mouthPucker, _targetFrame.mouthPucker, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU);
  _currentFrame.mouthRollLower = stepChannel(_currentFrame.mouthRollLower, _targetFrame.mouthRollLower, safeDt, BILABIAL_ATTACK_TAU, MOUTH_RELEASE_TAU);
  _currentFrame.mouthRollUpper = stepChannel(_currentFrame.mouthRollUpper, _targetFrame.mouthRollUpper, safeDt, BILABIAL_ATTACK_TAU, MOUTH_RELEASE_TAU);
  _currentFrame.mouthPress = stepChannel(_currentFrame.mouthPress, _targetFrame.mouthPress, safeDt, BILABIAL_ATTACK_TAU, BILABIAL_RELEASE_TAU);
  _currentFrame.mouthStretch = stepChannel(_currentFrame.mouthStretch, _targetFrame.mouthStretch, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU);
  _currentFrame.mouthSmile = stepChannel(_currentFrame.mouthSmile, _targetFrame.mouthSmile, safeDt, MOUTH_ATTACK_TAU, PROSODY_RELEASE_TAU);
  _currentFrame.mouthLowerDown = stepChannel(_currentFrame.mouthLowerDown, _targetFrame.mouthLowerDown, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU);
  _currentFrame.mouthUpperUp = stepChannel(_currentFrame.mouthUpperUp, _targetFrame.mouthUpperUp, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU);
  _currentFrame.mouthShrugUpper = stepChannel(_currentFrame.mouthShrugUpper, _targetFrame.mouthShrugUpper, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU);
  _currentFrame.tongueOut = stepChannel(_currentFrame.tongueOut, _targetFrame.tongueOut, safeDt, MOUTH_ATTACK_TAU, BILABIAL_RELEASE_TAU);

  _currentFrame.browInnerUp = stepChannel(_currentFrame.browInnerUp, _targetFrame.browInnerUp, safeDt, PROSODY_ATTACK_TAU, PROSODY_RELEASE_TAU);
  _currentFrame.browOuterUp = stepChannel(_currentFrame.browOuterUp, _targetFrame.browOuterUp, safeDt, PROSODY_ATTACK_TAU, PROSODY_RELEASE_TAU);
  _currentFrame.cheekSquint = stepChannel(_currentFrame.cheekSquint, _targetFrame.cheekSquint, safeDt, PROSODY_ATTACK_TAU, PROSODY_RELEASE_TAU);
  _currentFrame.breathInhale = stepChannel(_currentFrame.breathInhale, _targetFrame.breathInhale, safeDt, PROSODY_ATTACK_TAU, PROSODY_RELEASE_TAU);
  _currentFrame.syllableStress = stepChannel(_currentFrame.syllableStress, _targetFrame.syllableStress, safeDt, MOUTH_ATTACK_TAU, PROSODY_RELEASE_TAU);
  _currentFrame.audioRms = stepChannel(_currentFrame.audioRms, _targetFrame.audioRms, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU);

  _currentFrame.aa = stepChannel(_currentFrame.aa, _targetFrame.aa, safeDt, MOUTH_ATTACK_TAU, vowelCloseTau);
  _currentFrame.ih = stepChannel(_currentFrame.ih, _targetFrame.ih, safeDt, MOUTH_ATTACK_TAU, vowelCloseTau);
  _currentFrame.ou = stepChannel(_currentFrame.ou, _targetFrame.ou, safeDt, MOUTH_ATTACK_TAU, vowelCloseTau);
  _currentFrame.ee = stepChannel(_currentFrame.ee, _targetFrame.ee, safeDt, MOUTH_ATTACK_TAU, vowelCloseTau);
  _currentFrame.oh = stepChannel(_currentFrame.oh, _targetFrame.oh, safeDt, MOUTH_ATTACK_TAU, vowelCloseTau);

  scaleSpeechFrameForProfile(
    _currentFrame,
    _scaledFrame,
    viewerState.resolvedRenderProfile,
    isAsmrWhisper,
    viewerState.activeEmotion,
    viewerState.performanceTier
  );
  populateArkitSpeechWeightMap(_scaledFrame);

  const hasHybridArkit = !viewerState.hasArkit52Fallback && hasAnyArkitSpeechMeshShape();
  if (hasHybridArkit) {
    // Tier 2 (Hybrid VRM10 + ARKit-52): zero VRM10 vowels to avoid double-driving; ARKit shapes flush post-VRM update
    for (let i = 0; i < VISEMES.length; i++) {
      const v = VISEMES[i];
      morphTargetsGoal[v] = 0.0;
      morphTargetsCurrent[v] = 0.0;
    }
    _speechMicroAccents.softCatSmile = 0.0;
    _speechMicroAccents.curiousPout = 0.0;
    _speechMicroAccents.yawnOpen = 0.0;
    _speechMicroAccents.surprised = 0.0;
  } else if (viewerState.hasArkit52Fallback) {
    // Tier 1 (Pure ARKit-52): direct 23-channel drive; zero legacy VRM visemes so no stale value pops on exit
    for (let i = 0; i < VISEMES.length; i++) {
      const v = VISEMES[i];
      morphTargetsGoal[v] = 0.0;
      morphTargetsCurrent[v] = 0.0;
    }
    _speechMicroAccents.softCatSmile = 0.0;
    _speechMicroAccents.curiousPout = 0.0;
    _speechMicroAccents.yawnOpen = 0.0;
    _speechMicroAccents.surprised = 0.0;
  } else {
    // Tier 3 (VRM10 + Custom Micro-Expressions on shiba_miyuki_v2_mobile.vrm & locked Base VRM10 shiba_miyuki.vrm)
    morphTargetsGoal.aa = _scaledFrame.aa;
    morphTargetsGoal.ih = _scaledFrame.ih;
    morphTargetsGoal.ou = _scaledFrame.ou;
    morphTargetsGoal.ee = _scaledFrame.ee;
    morphTargetsGoal.oh = _scaledFrame.oh;
    morphTargetsCurrent.aa = _scaledFrame.aa;
    morphTargetsCurrent.ih = _scaledFrame.ih;
    morphTargetsCurrent.ou = _scaledFrame.ou;
    morphTargetsCurrent.ee = _scaledFrame.ee;
    morphTargetsCurrent.oh = _scaledFrame.oh;

    const negativeMood = viewerState.activeEmotion === 'angry' || viewerState.activeEmotion === 'sad';
    const severeThermal = viewerState.performanceTier === 'severe';
    _speechMicroAccents.softCatSmile = (!negativeMood && !severeThermal) ? Math.min(0.35, _scaledFrame.cheekSquint * 0.65) : 0.0;
    _speechMicroAccents.curiousPout = (!isAsmrWhisper && !severeThermal)
      ? Math.min(0.24, Math.max(_scaledFrame.mouthPress * 0.25, _scaledFrame.mouthRollLower * 0.34))
      : 0.0;
    _speechMicroAccents.yawnOpen = Math.min(0.14, _scaledFrame.breathInhale * 0.18);
    _speechMicroAccents.surprised = (!isAsmrWhisper && !negativeMood && !severeThermal)
      ? Math.min(0.16, Math.max(_scaledFrame.browInnerUp, _scaledFrame.browOuterUp) * 0.38)
      : 0.0;
  }

  if (viewerState.speechArticulationTimer <= 0.0 && isFrameNearZero(_currentFrame)) {
    _hasDirectSpeechFrame = false;
    zeroFrameInPlace(_currentFrame);
    zeroFrameInPlace(_scaledFrame);
    populateArkitSpeechWeightMap(_scaledFrame);
    for (let i = 0; i < VISEMES.length; i++) {
      const v = VISEMES[i];
      morphTargetsGoal[v] = 0.0;
      morphTargetsCurrent[v] = 0.0;
    }
    _speechMicroAccents.softCatSmile = 0.0;
    _speechMicroAccents.curiousPout = 0.0;
    _speechMicroAccents.yawnOpen = 0.0;
    _speechMicroAccents.surprised = 0.0;
  }
}

/**
 * Applies Tier 2 Hybrid VRM10+ARKit-52 direct speech shapes AFTER `currentVRM.update(dt)`
 * so Three-VRM's expressionManager never overwrites raw ARKit-52 speech channels,
 * while preserving VRM-bound emotion shapes (`happy` smile / `surprised` brow) without peak-ratcheting.
 */
export function applyPostVrmArkitSpeech() {
  if (viewerState.hasArkit52Fallback) return;
  if (!_hasDirectSpeechFrame && !_hasAnyTouchedArkit) return;
  if (!hasAnyArkitSpeechMeshShape()) {
    if (_hasAnyTouchedArkit) clearHybridArkitSpeechMorphs();
    return;
  }

  if (!_hasDirectSpeechFrame) {
    clearHybridArkitSpeechMorphs();
    return;
  }

  let anyActiveNow = false;
  for (let i = 0; i < SPEECH_ARKIT52_SHAPE_NAMES.length; i++) {
    const shape = SPEECH_ARKIT52_SHAPE_NAMES[i];
    const w = _arkitSpeechWeights[shape] || 0.0;
    const isEmotionShared = EMOTION_SHARED_ARKIT_SHAPES.has(shape);
    let shapeTouchedOnAnyMesh = false;

    for (let m = 0; m < skinnedMeshes.length; m++) {
      const mesh = skinnedMeshes[m];
      const map = mesh?.userData?._arkit52Map;
      const infl = mesh?.morphTargetInfluences;
      if (!map || !infl) continue;
      const idx = map[shape];
      if (idx === undefined) continue;
      const vrmBound = mesh.userData._vrmBoundMorphSet;
      const isVrmBound = Boolean(vrmBound && vrmBound.has(idx));

      if (w > 0.0005) {
        // Only max-blend when VRM expressionManager already resets this shape each frame for emotions
        infl[idx] = (isVrmBound && isEmotionShared) ? Math.max(infl[idx] || 0.0, w) : w;
        shapeTouchedOnAnyMesh = true;
      } else if (_touchedArkitFlags[i]) {
        // Leave VRM-bound emotion morphs intact (VRM update already restored base emotion); zero unbound raw ARKit shapes
        if (!isVrmBound) {
          infl[idx] = 0.0;
        }
      }
    }

    if (shapeTouchedOnAnyMesh) {
      _touchedArkitFlags[i] = 1;
      anyActiveNow = true;
    } else if (_touchedArkitFlags[i]) {
      _touchedArkitFlags[i] = 0;
    }
  }
  _hasAnyTouchedArkit = anyActiveNow;
}

export function clearHybridArkitSpeechMorphs() {
  if (!_hasAnyTouchedArkit) return;
  for (let m = 0; m < skinnedMeshes.length; m++) {
    const mesh = skinnedMeshes[m];
    const map = mesh?.userData?._arkit52Map;
    const infl = mesh?.morphTargetInfluences;
    if (!map || !infl) continue;
    const vrmBound = mesh.userData._vrmBoundMorphSet;
    for (let i = 0; i < SPEECH_ARKIT52_SHAPE_NAMES.length; i++) {
      if (!_touchedArkitFlags[i]) continue;
      const idx = map[SPEECH_ARKIT52_SHAPE_NAMES[i]];
      if (idx !== undefined && !(vrmBound && vrmBound.has(idx))) {
        infl[idx] = 0.0;
      }
    }
  }
  _touchedArkitFlags.fill(0);
  _hasAnyTouchedArkit = false;
}

/**
 * Pure reference Goertzel formant & fricative acoustic evaluator mirroring Shared Core & Kotlin
 * so real Chrome V8 tests can verify cross-language golden vector parity directly.
 */
export function evaluateAcousticFrameForTest(samples, sampleRate = 24000, prevRms = 0, currentEmotion = 'neutral') {
  if (!samples || samples.length < 16 || sampleRate < 8000) return createZeroFrame();
  const n = Math.min(512, samples.length);
  const freqs = [180, 400, 780, 1350, 2250, 4800];
  const coeffs = freqs.map((f) => {
    const clamped = THREE.MathUtils.clamp(f, 20, sampleRate * 0.45);
    return 2 * Math.cos((2 * Math.PI * clamped) / sampleRate);
  });
  const s1 = [0, 0, 0, 0, 0, 0];
  const s2 = [0, 0, 0, 0, 0, 0];
  let sumSq = 0;
  let crossings = 0;
  let prev = 0;
  const invNMinus1 = 1 / Math.max(1, n - 1);
  const twoPi = 2 * Math.PI;
  for (let i = 0; i < n; i++) {
    const raw = Number.isFinite(samples[i]) ? samples[i] : 0;
    sumSq += raw * raw;
    if (i > 0 && ((raw >= 0 && prev < 0) || (raw < 0 && prev >= 0))) crossings++;
    prev = raw;
    const win = 0.5 * (1 - Math.cos(twoPi * i * invNMinus1));
    const x = raw * win;
    for (let k = 0; k < 6; k++) {
      const t = x + coeffs[k] * s1[k] - s2[k];
      s2[k] = s1[k];
      s1[k] = t;
    }
  }
  const rms = Math.sqrt(sumSq / n);
  if (!Number.isFinite(rms) || rms < 0.014) return createZeroFrame();
  const zcr = crossings / (n - 1);
  const norm = 4.0 / n;
  const e = coeffs.map((c, k) => {
    const p = s1[k] * s1[k] + s2[k] * s2[k] - c * s1[k] * s2[k];
    return (p > 1e-12 ? Math.sqrt(p) : 0) * norm;
  });
  const loudness = clampSafe01((rms - 0.014) * 4.2);
  const onset = clampSafe01((rms - Math.max(0, prevRms)) * 6.5);
  const totalBand = e[0] + e[1] + e[2] + e[3] + e[4] + e[5] + 1e-5;
  const rF1L = e[1] / totalBand;
  const rF1H = e[2] / totalBand;
  const rF2L = e[3] / totalBand;
  const rF2H = e[4] / totalBand;
  const rFric = e[5] / totalBand;
  const fric = clampSafe01(rFric * 2.2 + Math.max(0, zcr - 0.22) * 2.5);
  const openScore = clampSafe01((rF1H * 2.4 + rF2L * 0.7) * (1 - fric * 0.75));
  const roundScore = clampSafe01((rF1L * 2.4) * (1 - rF2H * 0.85) * (1 - rF1H * 0.65) * (1 - fric * 0.75));
  const spreadScore = clampSafe01((rF2H * 2.3 + rF1L * 0.25) * (1 - fric * 0.35));
  const chordSum = openScore + roundScore + spreadScore + 1e-4;
  const wOpen = openScore / chordSum;
  const wRound = roundScore / chordSum;
  const wSpread = spreadScore / chordSum;
  const aa = clampSafe01(loudness * (wOpen * 1.05) * (1 - fric * 0.75));
  const oh = clampSafe01(loudness * (wOpen * 0.32 + wRound * 0.62) * (1 - fric * 0.65));
  const ou = clampSafe01(loudness * (wRound * 0.92) * (1 - rF1H * 0.60) * (1 - fric * 0.70));
  const ih = clampSafe01(loudness * (wSpread * 0.78 + fric * 0.26));
  const ee = clampSafe01(loudness * (wSpread * 0.62 + wOpen * 0.18));
  const jawOpen = clampSafe01(loudness * (0.76 * wOpen + 0.34 * wRound + 0.22 * wSpread) * (1 - fric * 0.65) + fric * loudness * 0.14);
  const stress = clampSafe01(onset * 0.70 + Math.max(0, loudness - 0.55) * 0.65);
  const neg = String(currentEmotion || 'neutral').toLowerCase();
  const negativeMood = neg === 'angry' || neg === 'sad';
  const out = createZeroFrame();
  out.jawOpen = jawOpen;
  out.mouthFunnel = clampSafe01(loudness * (oh * 0.72 + ou * 0.38 + fric * 0.22));
  out.mouthPucker = clampSafe01(loudness * (ou * 0.85 + oh * 0.24));
  out.mouthRollLower = clampSafe01(fric * loudness * 0.34);
  out.mouthStretch = clampSafe01(loudness * (spreadScore * 0.72 + fric * 0.52));
  out.mouthSmile = clampSafe01((negativeMood ? 0.05 : 1.0) * loudness * (ee * 0.45 + ih * 0.28));
  out.mouthLowerDown = clampSafe01(jawOpen * 0.48);
  out.mouthUpperUp = clampSafe01(loudness * (fric * 0.30 + ih * 0.24));
  out.mouthShrugUpper = clampSafe01(fric * loudness * 0.18);
  out.browInnerUp = clampSafe01(stress * 0.34);
  out.browOuterUp = clampSafe01(stress * 0.24);
  out.cheekSquint = negativeMood ? 0 : clampSafe01(loudness * 0.22 + stress * 0.16);
  out.syllableStress = stress;
  out.audioRms = loudness;
  out.aa = aa;
  out.ih = ih;
  out.ou = ou;
  out.ee = ee;
  out.oh = oh;
  return out;
}

export { ARKIT52_CANONICAL_NAMES };

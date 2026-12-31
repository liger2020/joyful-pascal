/**
 * Native <-> WebView unified CompanionBridge (61 methods) + pure sanitization helpers.
 * @module bridge
 */
import * as THREE from 'three';
import {
  viewerState,
  morphTargetsCurrent,
  morphTargetsGoal,
  microExpressionOverrides,
  mtoonOutlineMaterials,
  animationActions,
} from './state.js';
import { sceneContext, applyEffectivePixelRatio } from './scene.js';
import { renderSceneWithPostFx } from './postfx.js';
import { updateContactShadows } from './contactShadow.js';
import {
  suspendDeskWindow3DForCleanSnapshot,
  resumeDeskWindow3DAfterCleanSnapshot,
} from './deskWindowParallax.js';
import { applyRenderStyleProfile, ensurePbrEnvironment, normalizeRenderStyleMode, updateModelRootOutlines } from './pbrStyle.js';
import {
  EMOTIONS,
  VISEMES,
  BODY_MORPHS,
  MICRO_EXPRESSIONS,
  LIVELINESS_SCALES,
  notifyAndroid,
} from './expressions.js';
import { applyBodyProportions, loadFromURL } from './loader.js';
import {
  fadeToAction,
  loadVrmaDance,
  stopVrmaDance,
  setVrmaDanceSpeed,
} from './vrmaPlayer.js';
import {
  applyActivityState,
  applyWorkPeriodMood,
  applyWeatherMood,
  computeEffectiveLightingState,
  normalizeRoomStage,
  recomputeLightingGoal,
  syncRoomStageVisibility,
  applyRoomRealismBlend,
  applyEnvironmentPreset,
} from './rooms.js';
import {
  loadGaussianSplatFromUrl,
  clearGaussianSplat,
  updateGaussianSplatSort,
} from './gaussianSplat.js';
import {
  setGroupDanceSquad,
  setGroupFormation,
  setGroupSyncPattern,
  stopGroupDance,
} from './groupDance.js';
import {
  walkToArPoint,
  cancelArWalk,
} from './arWalk.js';
import {
  VALID_TOUCH_ZONES,
  VALID_TOY_KINDS,
  VALID_PROP_KINDS,
  triggerTouchZone,
  setActiveToy,
  updateToyPointer,
  handProp,
  setDeviceTilt,
  triggerPhoneShake,
  applyInteractiveThermalProfile,
  clearTransientInteractivePlay,
} from './interactivePlay.js';
import {
  VALID_KEEPSAKE_SLOTS,
  VALID_TEACUP_STYLES,
  setDeskWallArtDataUrl,
  setDeskKeepsakeVisual,
  setDeskTeacupStyle,
  applyDeskPhotoWallThermalProfile,
} from './deskPhotoWall.js';
import {
  setSpeechArticulationFrame,
  clearSpeechArticulationTarget,
} from './lipSyncCoarticulation.js';
import {
  setFabricStudioProfile,
  setModularAccessory,
  clearModularAccessory,
  setDeskChairCollidersEnabled,
  applyWardrobeStudioThermalProfile,
} from './wardrobeStudio.js';
import {
  VALID_HIGHLIGHT_SIDES,
  setHoloChalkBoard,
  clearHoloChalkBoard,
  pointAtHoloChalk,
  clearHoloChalkPointing,
  applyHoloChalkThermalProfile,
  syncHoloChalkBoardVisibility,
} from './holoChalkBoard.js';
import {
  setLivePoseFrame,
  clearLivePose,
} from './livePoseMirror.js';

export { VALID_TOUCH_ZONES, VALID_TOY_KINDS, VALID_PROP_KINDS, VALID_KEEPSAKE_SLOTS, VALID_TEACUP_STYLES, VALID_HIGHLIGHT_SIDES };
export const VALID_GESTURES = ['Idle', 'Wave', 'Peace', 'Nod', 'Think', 'Bow', 'HeartBow', 'Headpat_React'];
export const VALID_THEMES = ['magic-academy', 'twilight-shrine', 'pure-dark'];
export const VALID_PERFORMANCE_TIERS = ['nominal', 'moderate', 'moderate_30', 'severe'];

export const PERFORMANCE_TIER_PROFILES = {
  nominal: {
    targetFps: 60,
    thermalDprScale: 1.0,
    postFxEnabled: true,
    postFxIntensityScale: 1.0,
    interactiveIkEnabled: true,
    toyTrailScale: 1.0,
    propShadows: true,
    gestureMirrorAllowed: true,
    springBoneStride: 1,
    splatSortStride: 1,
  },
  moderate: {
    targetFps: 45,
    thermalDprScale: 0.85,
    postFxEnabled: true,
    postFxIntensityScale: 0.70,
    interactiveIkEnabled: true,
    toyTrailScale: 0.5,
    propShadows: true,
    gestureMirrorAllowed: true,
    springBoneStride: 1,
    splatSortStride: 2,
  },
  moderate_30: {
    targetFps: 30,
    thermalDprScale: 0.85,
    postFxEnabled: true,
    postFxIntensityScale: 0.70,
    interactiveIkEnabled: true,
    toyTrailScale: 0.0,
    propShadows: true,
    gestureMirrorAllowed: true,
    springBoneStride: 2,
    splatSortStride: 2,
  },
  severe: {
    targetFps: 30,
    thermalDprScale: 0.65,
    postFxEnabled: false,
    postFxIntensityScale: 0.0,
    interactiveIkEnabled: false,
    toyTrailScale: 0.0,
    propShadows: false,
    gestureMirrorAllowed: false,
    springBoneStride: 2,
    splatSortStride: 3,
  },
};

/**
 * Sanitizes a thermal performance tier token to one of the 4 canonical tiers.
 * @param {string} tier
 * @returns {'nominal'|'moderate'|'moderate_30'|'severe'}
 */
export function sanitizePerformanceTier(tier) {
  const clean = String(tier || 'nominal').trim().toLowerCase().replace(/[\s-]+/g, '_');
  if (clean === 'severe' || clean === 'critical' || clean === 'emergency' || clean === 'shutdown') {
    return 'severe';
  }
  if (clean === 'moderate_30' || clean === 'moderate30' || clean === 'moderate_streaming') {
    return 'moderate_30';
  }
  if (clean === 'moderate') {
    return 'moderate';
  }
  return 'nominal';
}

/**
 * Sanitizes an emotion token to a supported VRM emotion preset.
 * @param {string} emotion
 * @returns {string}
 */
export function sanitizeExpression(emotion) {
  const clean = String(emotion || 'neutral').trim().toLowerCase();
  return EMOTIONS.includes(clean) ? clean : 'neutral';
}

/**
 * Sanitizes a gesture name and duration against the gesture whitelist.
 * @param {string} gesture
 * @param {number} durationSec
 * @returns {{gesture: string, duration: number}}
 */
export function sanitizeGesture(gesture, durationSec = 0) {
  let clean = 'Idle';
  if (gesture) {
    const trimmed = String(gesture).trim();
    for (const g of VALID_GESTURES) {
      if (g.toLowerCase() === trimmed.toLowerCase()) {
        clean = g;
        break;
      }
    }
  }
  const numDur = Number(durationSec);
  const safeDur = (Number.isFinite(numDur) && numDur > 0) ? Math.min(60, Math.max(0, numDur)) : 0;
  return { gesture: clean, duration: safeDur };
}

/**
 * Sanitizes a vowel viseme and weight [0..1].
 * @param {string|null} vowel
 * @param {number} weight
 * @returns {{vowel: string|null, weight: number}}
 */
export function sanitizeViseme(vowel, weight = 0.85) {
  const cleanVowel = (vowel && VISEMES.includes(String(vowel).trim().toLowerCase()))
    ? String(vowel).trim().toLowerCase()
    : null;
  const numWeight = Number(weight);
  const safeWeight = Number.isFinite(numWeight) ? THREE.MathUtils.clamp(numWeight, 0.0, 1.0) : 0.85;
  return { vowel: cleanVowel, weight: safeWeight };
}

/**
 * Clamps a body morph slider value to [0.0 .. 1.5].
 * @param {number|string} value
 * @returns {number}
 */
export function clampBodyMorphValue(value) {
  const parsed = parseFloat(value);
  return Number.isFinite(parsed) ? THREE.MathUtils.clamp(parsed, 0.0, 1.5) : 0.0;
}

/**
 * Sanitizes a liveliness preset name.
 * @param {string} preset
 * @returns {'calm'|'natural'|'expressive'}
 */
export function sanitizeLiveliness(preset) {
  const clean = String(preset || 'natural').trim().toLowerCase();
  return LIVELINESS_SCALES[clean] ? clean : 'natural';
}

/**
 * Sanitizes a CSS backdrop theme name.
 * @param {string} themeName
 * @returns {'magic-academy'|'twilight-shrine'|'pure-dark'}
 */
export function sanitizeTheme(themeName) {
  const clean = String(themeName || '').trim().toLowerCase();
  return VALID_THEMES.includes(clean) ? clean : 'magic-academy';
}

/**
 * Creates the 61-method `CompanionBridge` API object (keeping all prior 59 methods intact).
 * @returns {Record<string, Function>}
 */
export function createCompanionBridge() {
  viewerState.clearLivePoseFn = clearLivePose;
  return {
    setExpression(emotion) {
      viewerState.activeEmotion = sanitizeExpression(emotion);
      EMOTIONS.forEach((em) => {
        morphTargetsGoal[em] = em === viewerState.activeEmotion ? 1.0 : 0.0;
      });
    },

    setGesture(gesture, durationSec = 0) {
      const { gesture: clean, duration: safeDur } = sanitizeGesture(gesture, durationSec);
      viewerState.activeGesture = clean;
      viewerState.gestureAutoResetTimer = safeDur;
      morphTargetsGoal['Sit_Chair_Drape'] = 0.0;
      morphTargetsGoal['Lean_Desk_Drape'] = 0.0;
      const clipName = animationActions[clean]
        ? clean
        : (clean === 'HeartBow' && animationActions['Bow'] ? 'Bow' : null);
      if (clipName) {
        fadeToAction(clipName, 0.25);
      }
    },

    setViseme(vowel, weight = 0.85) {
      viewerState.explicitVisemeTimer = 0.35;
      const { vowel: cleanVowel, weight: safeWeight } = sanitizeViseme(vowel, weight);
      VISEMES.forEach((v) => {
        morphTargetsGoal[v] = v === cleanVowel ? safeWeight : 0.0;
      });
    },

    setSpeaking(speaking) {
      viewerState.isSpeaking = Boolean(speaking);
      if (!viewerState.isSpeaking) {
        clearSpeechArticulationTarget();
        VISEMES.forEach((v) => {
          morphTargetsGoal[v] = 0.0;
        });
      }
    },

    setBodyMorph(name, value) {
      if (!BODY_MORPHS.includes(String(name || ''))) return;
      const clamped = clampBodyMorphValue(value);
      morphTargetsGoal[name] = clamped;
      morphTargetsCurrent[name] = clamped;
      applyBodyProportions();
    },

    setBodyProportions(bust, waist, hip, thigh) {
      const values = {
        Body_Bust_Size: bust,
        Body_Waist_Slim: waist,
        Body_Hip_Width: hip,
        Body_Thigh_Full: thigh,
      };
      for (const [name, value] of Object.entries(values)) {
        const clamped = clampBodyMorphValue(value);
        morphTargetsGoal[name] = clamped;
        morphTargetsCurrent[name] = clamped;
      }
      applyBodyProportions();
    },

    resetBodyMorphs() {
      BODY_MORPHS.forEach((name) => {
        morphTargetsGoal[name] = 0.0;
        morphTargetsCurrent[name] = 0.0;
      });
      applyBodyProportions();
    },

    setCameraPreset(preset) {
      const clean = String(preset || 'upper').trim().toLowerCase();
      if (clean === 'face') {
        viewerState.cameraGoalPos = new THREE.Vector3(0, 1.46, 0.65);
        viewerState.cameraGoalTarget = new THREE.Vector3(0, 1.43, 0);
      } else if (clean === 'full') {
        viewerState.cameraGoalPos = new THREE.Vector3(0, 0.90, 2.85);
        viewerState.cameraGoalTarget = new THREE.Vector3(0, 0.84, 0);
      } else {
        viewerState.cameraGoalPos = new THREE.Vector3(0, 1.24, 1.58);
        viewerState.cameraGoalTarget = new THREE.Vector3(0, 1.16, 0);
      }
      viewerState.cameraTransitionTimer = 0.85;
    },

    setCameraView(preset) {
      this.setCameraPreset(preset);
    },

    setEnvironmentPreset(preset) {
      if (String(preset || '').trim().toLowerCase().replace(/[\s_-]+/g, '') === 'ardeskmode') {
        clearHoloChalkPointing();
      }
      applyEnvironmentPreset(preset);
      syncHoloChalkBoardVisibility();
      if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
        viewerState.onLumenMirrorRefreshFn();
      }
      if (typeof viewerState.onMoodWeatherArOrThermalChangedFn === 'function') {
        viewerState.onMoodWeatherArOrThermalChangedFn();
      }
      if (typeof viewerState.onArDepthModeChangedFn === 'function') {
        viewerState.onArDepthModeChangedFn();
      }
    },

    setLookAtTarget(normX, normY, active) {
      const x = Number(normX);
      const y = Number(normY);
      const clampedX = Number.isFinite(x) ? THREE.MathUtils.clamp(x, -1.0, 1.0) : 0.0;
      const clampedY = Number.isFinite(y) ? THREE.MathUtils.clamp(y, -1.0, 1.0) : 0.0;
      viewerState.lookAtTarget.set(clampedX, clampedY);
      viewerState.lookAtActive = Boolean(active);
    },

    setArPassthrough(enabled) {
      const flag = Boolean(enabled);
      if (flag) {
        clearHoloChalkPointing();
        if (viewerState.currentEnvironmentPreset && viewerState.currentEnvironmentPreset !== 'AR Desk Mode') {
          viewerState.previousNonArEnvironmentPreset = viewerState.currentEnvironmentPreset;
        }
        applyEnvironmentPreset('AR Desk Mode');
      } else {
        const restorePreset =
          viewerState.previousNonArEnvironmentPreset && viewerState.previousNonArEnvironmentPreset !== 'AR Desk Mode'
            ? viewerState.previousNonArEnvironmentPreset
            : 'Studio Dark';
        applyEnvironmentPreset(
          viewerState.currentEnvironmentPreset === 'AR Desk Mode'
            ? restorePreset
            : viewerState.currentEnvironmentPreset
        );
      }
      syncHoloChalkBoardVisibility();
      if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
        viewerState.onLumenMirrorRefreshFn();
      }
      if (typeof viewerState.onMoodWeatherArOrThermalChangedFn === 'function') {
        viewerState.onMoodWeatherArOrThermalChangedFn();
      }
      if (typeof viewerState.onArDepthModeChangedFn === 'function') {
        viewerState.onArDepthModeChangedFn();
      }
    },

    setOutline(enabled) {
      viewerState.outlineEnabled = Boolean(enabled);
      const baseAllowOutline = viewerState.outlineEnabled && viewerState.roomRealismBlend < 0.98;
      const slot0Profile = viewerState.groupDance?.isActive
        ? viewerState.groupDance.slot0ResolvedProfile
        : viewerState.resolvedRenderProfile;
      const allowPrimaryOutline = baseAllowOutline && slot0Profile !== 'SemiRealisticPBR';
      mtoonOutlineMaterials.forEach((m) => {
        m.outlineWidthMode = allowPrimaryOutline ? (m.userData.defaultOutlineMode || 'worldCoordinates') : 'none';
        m.needsUpdate = true;
      });
      for (const backup of viewerState.groupDance?.backupDancers || []) {
        if (backup && backup.resolvedProfile === 'AnimeToon' && backup.root) {
          updateModelRootOutlines(backup.root, baseAllowOutline);
        }
      }
    },

    setTheme(themeName) {
      const allowed = sanitizeTheme(themeName);
      if (typeof document !== 'undefined' && document.body) {
        document.body.className = `theme-${allowed}`;
      }
    },

    loadModelUrl(url, displayName) {
      loadFromURL(url, displayName || 'Custom Model', null);
    },

    setLiveliness(preset) {
      viewerState.livelinessPreset = sanitizeLiveliness(preset);
    },

    setListening(listening, intensity = 0.5) {
      viewerState.isListening = Boolean(listening);
      const num = Number(intensity);
      viewerState.listeningIntensity = viewerState.isListening
        ? (Number.isFinite(num) ? THREE.MathUtils.clamp(num, 0.0, 1.0) : 0.5)
        : 0.0;
    },

    setThinking(thinking) {
      viewerState.isThinking = Boolean(thinking);
    },

    setWorkPeriod(period) {
      applyWorkPeriodMood(period);
      if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
        viewerState.onLumenMirrorRefreshFn();
      }
    },

    setWeatherPreset(preset) {
      applyWeatherMood(preset);
      if (typeof viewerState.onWeatherPresetChangedFn === 'function') {
        viewerState.onWeatherPresetChangedFn(viewerState.currentWeatherPreset);
      }
    },

    setActivity(activity) {
      viewerState.hasExplicitActivity = true;
      if (String(activity || '').trim().toLowerCase().replace(/[\s_-]+/g, '') === 'asmrheadrest') {
        cancelArWalk(true);
        clearTransientInteractivePlay(false);
        clearHoloChalkPointing();
        clearLivePose();
        if (typeof viewerState.onCinemaClearFn === 'function') {
          viewerState.onCinemaClearFn();
        }
      }
      applyActivityState(activity);
      syncHoloChalkBoardVisibility();
    },

    setMicroExpression(name, weight) {
      const clean = MICRO_EXPRESSIONS.find((m) => m.toLowerCase() === String(name || '').trim().toLowerCase());
      if (!clean) return;
      if (weight === null || weight === undefined) {
        delete microExpressionOverrides[clean];
        return;
      }
      const num = Number(weight);
      microExpressionOverrides[clean] = Number.isFinite(num) ? THREE.MathUtils.clamp(num, 0.0, 1.0) : 0.0;
    },

    loadVrmaDance(url, name, loop) {
      cancelArWalk(true);
      clearTransientInteractivePlay(false);
      clearHoloChalkPointing();
      clearLivePose();
      loadVrmaDance(url, name, loop !== false);
      syncHoloChalkBoardVisibility();
    },

    stopVrmaDance() {
      stopVrmaDance(false);
      syncHoloChalkBoardVisibility();
    },

    setVrmaDanceSpeed(speed) {
      setVrmaDanceSpeed(speed);
    },

    setRenderStyle(mode) {
      if (viewerState.groupDance?.isActive && viewerState.groupDance.squadSpecs?.[0]) {
        viewerState.groupDance.squadSpecs[0].renderStyleMode = normalizeRenderStyleMode(mode);
      }
      applyRenderStyleProfile(mode);
    },

    setRoomStage(stage) {
      viewerState.currentRoomStage = normalizeRoomStage(stage);
      syncRoomStageVisibility();
      recomputeLightingGoal();
      if (viewerState.resolvedRenderProfile === 'SemiRealisticPBR') {
        ensurePbrEnvironment(false);
      }
      if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
        viewerState.onLumenMirrorRefreshFn();
      }
    },

    setRoomRealismBlend(blend01) {
      applyRoomRealismBlend(blend01);
    },

    setGroupDanceSquad(squadJson) {
      cancelArWalk(true);
      clearTransientInteractivePlay(false);
      clearHoloChalkPointing();
      clearLivePose();
      setGroupDanceSquad(squadJson);
      syncHoloChalkBoardVisibility();
    },

    setGroupFormation(formation) {
      setGroupFormation(formation);
    },

    setGroupSyncPattern(pattern, canonBeatLag = 0.5) {
      setGroupSyncPattern(pattern, canonBeatLag);
    },

    stopGroupDance() {
      stopGroupDance(false);
      syncHoloChalkBoardVisibility();
    },

    setDanceMirror(enabled) {
      viewerState.isDanceMirrored = Boolean(enabled);
    },

    setSoloPracticeDance(active) {
      const flag = Boolean(active);
      if (flag) {
        cancelArWalk(true);
        clearTransientInteractivePlay(false);
        clearHoloChalkPointing();
        clearLivePose();
      }
      if (flag && viewerState.groupDance && viewerState.groupDance.isActive) {
        stopGroupDance(true);
      }
      viewerState.isSoloPracticeDanceActive = flag;
      viewerState.soloPracticeElapsedSec = 0;
      const currentVRM = viewerState.currentVRM;
      if (flag) {
        morphTargetsGoal['Sit_Chair_Drape'] = 0.0;
        morphTargetsGoal['Lean_Desk_Drape'] = 0.0;
        if (currentVRM && currentVRM.humanoid) {
          currentVRM.humanoid.autoUpdateHumanBones = true;
        }
      } else if (!viewerState.isVrmaDanceActive && !(viewerState.groupDance && viewerState.groupDance.isActive)) {
        if (currentVRM && currentVRM.humanoid) {
          currentVRM.humanoid.resetNormalizedPose();
          currentVRM.humanoid.update();
          currentVRM.humanoid.autoUpdateHumanBones = false;
        }
        if (viewerState.hasExplicitActivity) {
          applyActivityState(viewerState.currentActivity);
        } else if (animationActions['Idle']) {
          fadeToAction('Idle', 0.25);
        }
      }
      syncHoloChalkBoardVisibility();
    },

    setPoseFrozen(frozen) {
      viewerState.isPoseFrozen = Boolean(frozen);
      if (viewerState.isPoseFrozen && sceneContext.controls) {
        sceneContext.controls.enabled = true;
      }
    },

    captureSnapshot(maxDim = 720, quality = 0.86) {
      const numDim = Number(maxDim);
      const safeMaxDim = Number.isFinite(numDim) ? Math.round(THREE.MathUtils.clamp(numDim, 128, 1920)) : 720;
      const numQ = Number(quality);
      const safeQuality = Number.isFinite(numQ) ? THREE.MathUtils.clamp(numQ, 0.3, 0.98) : 0.86;
      const { renderer, scene, camera } = sceneContext;
      const metaBase = {
        stage: viewerState.currentRoomStage || 'Cozy Study Desk',
        emotion: viewerState.activeEmotion || 'neutral',
        gesture: viewerState.activeGesture || 'Idle',
        poseFrozen: Boolean(viewerState.isPoseFrozen),
      };

      if (!renderer || !scene || !camera || !renderer.domElement) {
        notifyAndroid('onSnapshotCaptured', JSON.stringify({ dataUrl: '', width: 0, height: 0, ...metaBase }));
        return;
      }

      suspendDeskWindow3DForCleanSnapshot();
      try {
        syncHoloChalkBoardVisibility();
        updateContactShadows();
        updateGaussianSplatSort(camera, true);
        renderSceneWithPostFx(renderer, scene, camera);
      } finally {
        resumeDeskWindow3DAfterCleanSnapshot();
      }
      const srcCanvas = renderer.domElement;
      const srcW = srcCanvas.width || 720;
      const srcH = srcCanvas.height || 720;
      const scale = Math.min(1.0, safeMaxDim / Math.max(srcW, srcH));
      const outW = Math.max(1, Math.round(srcW * scale));
      const outH = Math.max(1, Math.round(srcH * scale));

      let dataUrl = '';
      if (typeof document !== 'undefined') {
        try {
          const outCanvas = document.createElement('canvas');
          outCanvas.width = outW;
          outCanvas.height = outH;
          const ctx = outCanvas.getContext('2d');
          if (ctx) {
            const env = viewerState.currentEnvironmentPreset || 'Studio Dark';
            const grad = ctx.createLinearGradient(0, 0, 0, outH);
            if (env === 'Daylight Sun') {
              grad.addColorStop(0, '#38bdf8');
              grad.addColorStop(1, '#bae6fd');
            } else if (env === 'Sunset Warmth') {
              grad.addColorStop(0, '#4c1d95');
              grad.addColorStop(1, '#9a3412');
            } else if (env === 'Midnight Neon') {
              grad.addColorStop(0, '#1e1b4b');
              grad.addColorStop(1, '#030712');
            } else {
              // Studio Dark & AR Desk Mode: opaque dark studio backdrop (zero AR camera frames)
              grad.addColorStop(0, '#1e293b');
              grad.addColorStop(1, '#080c15');
            }
            ctx.fillStyle = grad;
            ctx.fillRect(0, 0, outW, outH);
            ctx.drawImage(srcCanvas, 0, 0, outW, outH);
            dataUrl = outCanvas.toDataURL('image/jpeg', safeQuality);
          }
        } catch (err) {
          console.warn('[Snapshot] Failed to composite 3D canvas:', err);
        }
      }

      notifyAndroid('onSnapshotCaptured', JSON.stringify({
        dataUrl,
        width: outW,
        height: outH,
        ...metaBase,
      }));
    },

    setArLightEstimate(luxNormalized, r, g, b) {
      const numLux = Number(luxNormalized);
      const numR = Number(r);
      const numG = Number(g);
      const numB = Number(b);
      viewerState.arLightEstimate = {
        active: true,
        luxNormalized: Number.isFinite(numLux) ? THREE.MathUtils.clamp(numLux, 0.0, 1.0) : 0.5,
        r: Number.isFinite(numR) ? THREE.MathUtils.clamp(numR, 0.75, 1.25) : 1.0,
        g: Number.isFinite(numG) ? THREE.MathUtils.clamp(numG, 0.75, 1.25) : 1.0,
        b: Number.isFinite(numB) ? THREE.MathUtils.clamp(numB, 0.75, 1.25) : 1.0,
      };
      if (
        viewerState.lightGoalState &&
        viewerState.baseEnvironmentLighting &&
        (viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode')
      ) {
        viewerState.lightGoalState = computeEffectiveLightingState(viewerState.baseEnvironmentLighting);
      }
      if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
        viewerState.onLumenMirrorRefreshFn();
      }
    },

    loadGaussianSplat(url) {
      return loadGaussianSplatFromUrl(url).then((ok) => {
        if (ok) {
          recomputeLightingGoal();
          ensurePbrEnvironment(false);
          if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
            viewerState.onLumenMirrorRefreshFn();
          }
        }
        return ok;
      });
    },

    clearGaussianSplat() {
      clearGaussianSplat();
      recomputeLightingGoal();
      ensurePbrEnvironment(false);
      if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
        viewerState.onLumenMirrorRefreshFn();
      }
    },

    setPerformanceTier(tier) {
      const clean = sanitizePerformanceTier(tier);
      const profile = PERFORMANCE_TIER_PROFILES[clean] || PERFORMANCE_TIER_PROFILES.nominal;
      viewerState.performanceTier = clean;
      viewerState.targetFps = profile.targetFps;
      viewerState.thermalDprScale = profile.thermalDprScale;
      viewerState.postFxEnabled = profile.postFxEnabled;
      viewerState.postFxIntensityScale = profile.postFxIntensityScale;
      viewerState.interactiveIkEnabled = profile.interactiveIkEnabled;
      viewerState.toyTrailScale = profile.toyTrailScale;
      viewerState.propShadows = profile.propShadows;
      viewerState.gestureMirrorAllowed = profile.gestureMirrorAllowed;
      viewerState.springBoneStride = profile.springBoneStride || 1;
      viewerState.splatSortStride = profile.splatSortStride || 1;
      applyInteractiveThermalProfile();
      applyDeskPhotoWallThermalProfile();
      applyWardrobeStudioThermalProfile();
      applyHoloChalkThermalProfile();
      if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
        viewerState.onLumenMirrorRefreshFn();
      }
      if (typeof viewerState.onMoodWeatherArOrThermalChangedFn === 'function') {
        viewerState.onMoodWeatherArOrThermalChangedFn();
      }
      if (!profile.gestureMirrorAllowed) {
        clearLivePose();
      }
      applyEffectivePixelRatio();
    },

    triggerTouchZone(zone) {
      triggerTouchZone(zone, false);
    },

    setActiveToy(toyKind) {
      setActiveToy(toyKind);
    },

    updateToyPointer(ndcX, ndcY) {
      updateToyPointer(ndcX, ndcY);
    },

    handProp(propKind) {
      handProp(propKind);
    },

    walkToArPoint(worldX, worldZ) {
      return walkToArPoint(worldX, worldZ);
    },

    cancelArWalk() {
      cancelArWalk(false);
    },

    setDeviceTilt(tiltX, tiltY) {
      setDeviceTilt(tiltX, tiltY);
    },

    triggerPhoneShake(intensity = 0.7) {
      triggerPhoneShake(intensity);
    },

    setDeskWallArtDataUrl(dataUrl) {
      return setDeskWallArtDataUrl(dataUrl);
    },

    setDeskKeepsakeVisual(slotId) {
      return setDeskKeepsakeVisual(slotId);
    },

    setDeskTeacupStyle(styleId) {
      return setDeskTeacupStyle(styleId);
    },

    setSpeechArticulationFrame(frameJson) {
      return setSpeechArticulationFrame(frameJson);
    },

    setFabricStudioProfile(profileJson) {
      return setFabricStudioProfile(profileJson);
    },

    setModularAccessory(slot, idOrUrl) {
      return setModularAccessory(slot, idOrUrl);
    },

    clearModularAccessory(slot) {
      return clearModularAccessory(slot);
    },

    setDeskChairCollidersEnabled(enabled) {
      return setDeskChairCollidersEnabled(enabled);
    },

    setHoloChalkBoard(stateJson) {
      return setHoloChalkBoard(stateJson);
    },

    clearHoloChalkBoard() {
      clearHoloChalkBoard();
    },

    pointAtHoloChalk(side, bulletIndex = 0, durationSec = 2.8) {
      return pointAtHoloChalk(side, bulletIndex, durationSec);
    },

    setLivePoseFrame(frameJson) {
      cancelArWalk(true);
      clearTransientInteractivePlay(false);
      clearHoloChalkPointing();
      return setLivePoseFrame(frameJson);
    },

    clearLivePose() {
      clearLivePose();
    },
  };
}

/**
 * Installs `window.CompanionBridge` on the global window object.
 * @returns {Record<string, Function>}
 */
export function installCompanionBridge() {
  const bridge = createCompanionBridge();
  if (typeof window !== 'undefined') {
    window.CompanionBridge = bridge;
  }
  return bridge;
}

if (typeof window !== 'undefined' && !window.CompanionBridge) {
  window.CompanionBridge = createCompanionBridge();
}

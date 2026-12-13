/**
 * Native <-> WebView unified CompanionBridge (32 methods) + pure sanitization helpers.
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
import { applyRenderStyleProfile, normalizeRenderStyleMode, updateModelRootOutlines } from './pbrStyle.js';
import {
  EMOTIONS,
  VISEMES,
  BODY_MORPHS,
  MICRO_EXPRESSIONS,
  LIVELINESS_SCALES,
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
  normalizeRoomStage,
  syncRoomStageVisibility,
  applyRoomRealismBlend,
  applyEnvironmentPreset,
} from './rooms.js';
import {
  setGroupDanceSquad,
  setGroupFormation,
  setGroupSyncPattern,
  stopGroupDance,
} from './groupDance.js';

export const VALID_GESTURES = ['Idle', 'Wave', 'Peace', 'Nod', 'Think', 'Bow', 'Headpat_React'];
export const VALID_THEMES = ['magic-academy', 'twilight-shrine', 'pure-dark'];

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
 * Creates the 32-method `CompanionBridge` API object.
 * @returns {Record<string, Function>}
 */
export function createCompanionBridge() {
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
      if (animationActions[viewerState.activeGesture]) {
        fadeToAction(viewerState.activeGesture, 0.25);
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
      applyEnvironmentPreset(preset);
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
    },

    setWeatherPreset(preset) {
      applyWeatherMood(preset);
    },

    setActivity(activity) {
      viewerState.hasExplicitActivity = true;
      applyActivityState(activity);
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
      loadVrmaDance(url, name, loop !== false);
    },

    stopVrmaDance() {
      stopVrmaDance(false);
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
    },

    setRoomRealismBlend(blend01) {
      applyRoomRealismBlend(blend01);
    },

    setGroupDanceSquad(squadJson) {
      setGroupDanceSquad(squadJson);
    },

    setGroupFormation(formation) {
      setGroupFormation(formation);
    },

    setGroupSyncPattern(pattern, canonBeatLag = 0.5) {
      setGroupSyncPattern(pattern, canonBeatLag);
    },

    stopGroupDance() {
      stopGroupDance(false);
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

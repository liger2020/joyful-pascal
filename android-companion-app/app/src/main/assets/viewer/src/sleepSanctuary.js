/**
 * Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary sibling bridge for Android WebGL2 Viewer.
 * Exposes window.MiyukiSleepSanctuaryBridge while keeping window.CompanionBridge (61 methods)
 * strictly unchanged and preserving Option 1 Visible-Hands ASMR arm locking.
 * @module sleepSanctuary
 */

import { viewerState } from './state.js';

const _sleepState = {
  active: false,
  breathRateHz: 0.0,
  phaseRad: 0.0,
  tintR: 1.0,
  tintG: 1.0,
  tintB: 1.0,
  warmthActive: false,
  stage: 'Inactive',
};

function clamp(v, lo, hi) {
  if (!Number.isFinite(v)) return lo;
  return Math.max(lo, Math.min(hi, v));
}

export function setSleepSanctuaryState(payloadOrJson) {
  let payload = payloadOrJson;
  if (typeof payloadOrJson === 'string') {
    try {
      payload = JSON.parse(payloadOrJson);
    } catch (_) {
      clearSleepSanctuaryState();
      return false;
    }
  }
  if (!payload || typeof payload !== 'object' || !payload.active) {
    clearSleepSanctuaryState();
    return false;
  }

  _sleepState.active = true;
  const hz = Number(payload.breathRateHz);
  _sleepState.breathRateHz = Number.isFinite(hz) && hz > 0 ? clamp(hz, 0.05, 0.40) : 0.0917;
  _sleepState.tintR = clamp(Number(payload.tintR ?? 1.0), 0.82, 1.18);
  _sleepState.tintG = clamp(Number(payload.tintG ?? 1.0), 0.82, 1.18);
  _sleepState.tintB = clamp(Number(payload.tintB ?? 1.0), 0.82, 1.18);
  _sleepState.warmthActive = Boolean(payload.warmthActive);
  _sleepState.stage = typeof payload.stage === 'string' ? payload.stage.slice(0, 32) : 'BreathEntrainment';
  if (_sleepState.warmthActive && !viewerState.moodWeatherActive) {
    viewerState.moodWeatherBounceTint = [_sleepState.tintR, _sleepState.tintG, _sleepState.tintB];
  } else if (!_sleepState.warmthActive && !viewerState.moodWeatherActive) {
    viewerState.moodWeatherBounceTint = [1.0, 1.0, 1.0];
  }
  return true;
}

export function clearSleepSanctuaryState() {
  _sleepState.active = false;
  _sleepState.breathRateHz = 0.0;
  _sleepState.tintR = 1.0;
  _sleepState.tintG = 1.0;
  _sleepState.tintB = 1.0;
  _sleepState.warmthActive = false;
  _sleepState.stage = 'Inactive';
  if (!viewerState.moodWeatherActive) {
    viewerState.moodWeatherBounceTint = [1.0, 1.0, 1.0];
  }
  return true;
}

export function getSleepSanctuaryState() {
  return {
    active: _sleepState.active,
    breathRateHz: _sleepState.breathRateHz,
    tintR: _sleepState.tintR,
    tintG: _sleepState.tintG,
    tintB: _sleepState.tintB,
    warmthActive: _sleepState.warmthActive,
    stage: _sleepState.stage,
  };
}

/**
 * Samples chest breathing scalar smoothly. When inactive, returns the exact legacy
 * WebGL2 breathPrimary formula unchanged.
 * @param {number} dt
 * @param {number} t
 * @returns {number}
 */
export function sampleSleepSanctuaryBreathPrimary(dt, t) {
  if (!_sleepState.active || _sleepState.breathRateHz <= 0.0) {
    return Math.sin(t * 1.47) * 0.013 + Math.sin(t * 0.63 + 0.7) * 0.004;
  }
  const safeDt = clamp(dt, 0.0, 0.1);
  _sleepState.phaseRad += 2.0 * Math.PI * _sleepState.breathRateHz * safeDt;
  const twoPi = 2.0 * Math.PI;
  if (_sleepState.phaseRad >= twoPi) {
    _sleepState.phaseRad %= twoPi;
  }
  return Math.sin(_sleepState.phaseRad) * 0.015 + Math.sin(_sleepState.phaseRad * 2.0 + 0.5) * 0.003;
}

export function installSleepSanctuaryBridge() {
  if (typeof window === 'undefined') return;
  window.MiyukiSleepSanctuaryBridge = Object.freeze({
    setSleepSanctuaryState,
    clearSleepSanctuaryState,
    getSleepSanctuaryState,
  });
}

export function disposeSleepSanctuary() {
  clearSleepSanctuaryState();
  _sleepState.phaseRad = 0.0;
}

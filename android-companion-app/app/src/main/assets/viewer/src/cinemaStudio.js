/**
 * Round 3 (#11 / U16): Non-Linear AI MV Timeline 2.0 &amp; Cinematic Photo Studio 2.0
 * for Android Three.js WebGL2, exposing sibling `window.MiyukiCinemaBridge`
 * (keeping `window.CompanionBridge` strictly locked at 61 methods).
 * Zero circular ES imports (imports only 'three', './state.js', './scene.js', './expressions.js').
 * @module cinemaStudio
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';
import { notifyAndroid } from './expressions.js';
import { sanitizeFinite } from './mathAndDisposeUtils.js';

const CENTRIPETAL_ALPHA = 0.5;
const HARD_CUT_EPS = 1e-4;

const cinemaState = {
  overrideActive: false,
  savedPos: null,
  savedTarget: null,
  savedFov: 28,
  savedUp: null,
  savedEmotion: null,
  savedWeather: null,
  appliedCueKinds: new Set(),
  lastSample: null,
  lastBeat: 0,
  exposureBiasEv: 0.0,
};

function vSub(a, b) {
  return [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
}

function vAdd(a, b) {
  return [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
}

function vLerp(a, b, w) {
  const iw = 1.0 - w;
  return [a[0] * iw + b[0] * w, a[1] * iw + b[1] * w, a[2] * iw + b[2] * w];
}

function knotStep(a, b, alpha = CENTRIPETAL_ALPHA) {
  const dx = b[0] - a[0];
  const dy = b[1] - a[1];
  const dz = b[2] - a[2];
  const dsq = dx * dx + dy * dy + dz * dz;
  if (dsq < 1e-10) return 1e-3;
  return Math.max(1e-4, Math.pow(dsq, alpha * 0.5));
}

function safeLerp(a, b, tA, tB, t) {
  const denom = tB - tA;
  if (Math.abs(denom) < 1e-6) return [a[0], a[1], a[2]];
  return vLerp(a, b, (t - tA) / denom);
}

export function evaluateCentripetalCatmullRom(p0, p1, p2, p3, t01, alpha = CENTRIPETAL_ALPHA) {
  const clamped = Math.max(0.0, Math.min(1.0, sanitizeFinite(t01, 0)));
  const t0 = 0.0;
  const t1 = t0 + knotStep(p0, p1, alpha);
  const t2 = t1 + knotStep(p1, p2, alpha);
  const t3 = t2 + knotStep(p2, p3, alpha);
  const t = t1 + (t2 - t1) * clamped;
  const a1 = safeLerp(p0, p1, t0, t1, t);
  const a2 = safeLerp(p1, p2, t1, t2, t);
  const a3 = safeLerp(p2, p3, t2, t3, t);
  const b1 = safeLerp(a1, a2, t0, t2, t);
  const b2 = safeLerp(a2, a3, t1, t3, t);
  return safeLerp(b1, b2, t1, t2, t);
}

function normalizeVec3(v, fallback) {
  if (Array.isArray(v) && v.length >= 3) {
    return [sanitizeFinite(v[0], fallback[0]), sanitizeFinite(v[1], fallback[1]), sanitizeFinite(v[2], fallback[2])];
  }
  if (v && typeof v === 'object') {
    return [sanitizeFinite(v.x, fallback[0]), sanitizeFinite(v.y, fallback[1]), sanitizeFinite(v.z, fallback[2])];
  }
  return fallback.slice();
}

function normalizeKeyframe(kf, idx) {
  return {
    keyframeId: (kf && typeof kf.keyframeId === 'string' && kf.keyframeId.trim()) ? kf.keyframeId.trim() : `kf_${idx}`,
    beat: Math.max(0, sanitizeFinite(kf && kf.beat, 0)),
    position: normalizeVec3(kf && kf.position, [0, 1.25, 2.4]),
    target: normalizeVec3(kf && kf.target, [0, 1.0, 0]),
    fov: THREE.MathUtils.clamp(sanitizeFinite(kf && kf.fov, 30), 12, 95),
    rollDeg: THREE.MathUtils.clamp(sanitizeFinite(kf && kf.rollDeg, 0), -45, 45),
    bokehEnabled: Boolean(kf && kf.bokehEnabled),
    autoFocusEye: kf && kf.autoFocusEye !== undefined ? Boolean(kf.autoFocusEye) : true,
    focusDistance: THREE.MathUtils.clamp(sanitizeFinite(kf && kf.focusDistance, 2.0), 0.35, 12.0),
    aperture: THREE.MathUtils.clamp(sanitizeFinite(kf && kf.aperture, 2.8), 1.8, 8.0),
    focalLength: THREE.MathUtils.clamp(sanitizeFinite(kf && kf.focalLength, 50), 35, 85),
    hardCut: Boolean(kf && kf.hardCut),
    _order: idx,
  };
}

/**
 * Evaluates a multi-keyframe Cinema Timeline 2.0 document at `beat`,
 * matching tests/golden/u16_cinema_mv_photo2_vectors.json.
 */
export function evaluateCinemaTimeline(keyframes, beat) {
  const safeBeat = Math.max(0, sanitizeFinite(beat, 0));
  if (!Array.isArray(keyframes) || keyframes.length === 0) {
    return {
      position: [0, 1.25, 2.4],
      target: [0, 1.0, 0],
      fov: 30,
      rollDeg: 0,
      bokehEnabled: false,
      autoFocusEye: true,
      focusDistance: 2.0,
      aperture: 2.8,
      focalLength: 50,
      shotChainIndex: 0,
      isHardCutEntry: false,
    };
  }

  const sorted = keyframes
    .filter((k) => k && typeof k === 'object')
    .map((k, idx) => normalizeKeyframe(k, idx))
    .sort((a, b) => (a.beat !== b.beat ? a.beat - b.beat : a._order - b._order));

  const chains = [];
  let cur = [sorted[0]];
  for (let i = 1; i < sorted.length; i++) {
    if (sorted[i].hardCut) {
      chains.push(cur);
      cur = [sorted[i]];
    } else {
      cur.push(sorted[i]);
    }
  }
  chains.push(cur);

  let activeChainIdx = 0;
  for (let ci = 0; ci < chains.length; ci++) {
    if (safeBeat >= chains[ci][0].beat - 1e-6) {
      activeChainIdx = ci;
    } else {
      break;
    }
  }
  const ch = chains[activeChainIdx];
  const isHardCutEntry = activeChainIdx > 0 && Math.abs(safeBeat - ch[0].beat) <= HARD_CUT_EPS;

  if (ch.length === 1 || safeBeat <= ch[0].beat) {
    const k = ch[0];
    return { ...k, position: k.position.slice(), target: k.target.slice(), shotChainIndex: activeChainIdx, isHardCutEntry };
  }
  if (safeBeat >= ch[ch.length - 1].beat) {
    const k = ch[ch.length - 1];
    return { ...k, position: k.position.slice(), target: k.target.slice(), shotChainIndex: activeChainIdx, isHardCutEntry };
  }

  let segIdx = 0;
  for (let i = 0; i < ch.length - 1; i++) {
    if (ch[i].beat <= safeBeat && safeBeat <= ch[i + 1].beat) {
      segIdx = i;
      break;
    }
  }
  const k1 = ch[segIdx];
  const k2 = ch[segIdx + 1];
  const span = k2.beat - k1.beat;
  const localT = span <= 1e-6 ? 0.0 : Math.max(0.0, Math.min(1.0, (safeBeat - k1.beat) / span));

  let pos;
  let tgt;
  if (ch.length === 2) {
    pos = vLerp(k1.position, k2.position, localT);
    tgt = vLerp(k1.target, k2.target, localT);
  } else {
    const p1 = k1.position;
    const p2 = k2.position;
    const p0 = segIdx > 0 ? ch[segIdx - 1].position : vAdd(p1, vSub(p1, p2));
    const p3 = segIdx + 2 < ch.length ? ch[segIdx + 2].position : vAdd(p2, vSub(p2, p1));
    pos = evaluateCentripetalCatmullRom(p0, p1, p2, p3, localT, CENTRIPETAL_ALPHA);

    const t1 = k1.target;
    const t2 = k2.target;
    const t0 = segIdx > 0 ? ch[segIdx - 1].target : vAdd(t1, vSub(t1, t2));
    const t3 = segIdx + 2 < ch.length ? ch[segIdx + 2].target : vAdd(t2, vSub(t2, t1));
    tgt = evaluateCentripetalCatmullRom(t0, t1, t2, t3, localT, CENTRIPETAL_ALPHA);
  }

  const s = localT * localT * (3.0 - 2.0 * localT);
  return {
    position: pos,
    target: tgt,
    fov: k1.fov + (k2.fov - k1.fov) * s,
    rollDeg: k1.rollDeg + (k2.rollDeg - k1.rollDeg) * s,
    bokehEnabled: k1.bokehEnabled,
    autoFocusEye: k1.autoFocusEye,
    focusDistance: k1.focusDistance + (k2.focusDistance - k1.focusDistance) * s,
    aperture: k1.aperture + (k2.aperture - k1.aperture) * s,
    focalLength: k1.focalLength + (k2.focalLength - k1.focalLength) * s,
    shotChainIndex: activeChainIdx,
    isHardCutEntry,
  };
}

export function evaluateCinemaActiveCues(cues, beat) {
  const safeBeat = Math.max(0, sanitizeFinite(beat, 0));
  const active = {};
  if (!Array.isArray(cues) || cues.length === 0) return active;

  const ordered = cues
    .filter((c) => c && typeof c === 'object' && typeof c.kind === 'string')
    .map((c, idx) => ({ ...c, beat: Math.max(0, sanitizeFinite(c.beat, 0)), durationBeats: Math.max(0, sanitizeFinite(c.durationBeats, 0)), _order: idx }))
    .sort((a, b) => (a.beat !== b.beat ? a.beat - b.beat : a._order - b._order));

  for (let i = 0; i < ordered.length; i++) {
    const ev = ordered[i];
    if (ev.beat > safeBeat + 1e-6) break;
    if (ev.durationBeats <= 0 || safeBeat < ev.beat + ev.durationBeats - 1e-6) {
      active[ev.kind] = {
        cueId: ev.cueId || `cue_${i}`,
        kind: ev.kind,
        payload: String(ev.payload || ''),
        floatValue: sanitizeFinite(ev.floatValue, 1.0),
      };
    }
  }
  return active;
}

export function applyCinemaCamera(payload) {
  // Respect Option 1 Visible-Hands ASMR: never override desk-pillow camera during AsmrHeadRest
  if (viewerState.currentActivity === 'AsmrHeadRest') {
    if (cinemaState.overrideActive) clearCinemaCamera();
    return getCinemaDiagnostics();
  }
  const obj = typeof payload === 'string' ? JSON.parse(payload) : payload;
  if (!obj || typeof obj !== 'object') return getCinemaDiagnostics();

  const beat = Math.max(0, sanitizeFinite(obj.beat, 0));
  const sample = Array.isArray(obj.keyframes) && obj.keyframes.length > 0
    ? evaluateCinemaTimeline(obj.keyframes, beat)
    : {
        position: normalizeVec3(obj.position, [0, 1.25, 2.4]),
        target: normalizeVec3(obj.target, [0, 1.0, 0]),
        fov: THREE.MathUtils.clamp(sanitizeFinite(obj.fov, 30), 12, 95),
        rollDeg: THREE.MathUtils.clamp(sanitizeFinite(obj.rollDeg, 0), -45, 45),
        bokehEnabled: Boolean(obj.bokehEnabled),
        autoFocusEye: true,
        focusDistance: 2.0,
        aperture: 2.8,
        focalLength: 50,
        shotChainIndex: 0,
        isHardCutEntry: false,
      };

  const cam = sceneContext && sceneContext.camera;
  const controls = sceneContext && sceneContext.controls;
  if (!cinemaState.overrideActive) {
    if (cam) {
      cinemaState.savedPos = cam.position ? cam.position.clone() : null;
      cinemaState.savedFov = cam.fov || 28;
      cinemaState.savedUp = cam.up ? cam.up.clone() : new THREE.Vector3(0, 1, 0);
      cinemaState.savedTarget = controls && controls.target ? controls.target.clone() : null;
    }
    cinemaState.savedEmotion = viewerState.activeEmotion || 'neutral';
    cinemaState.savedWeather = viewerState.weatherPreset || 'Clear';
    cinemaState.appliedCueKinds.clear();
  }

  cinemaState.overrideActive = true;
  cinemaState.lastBeat = beat;
  cinemaState.lastSample = sample;
  viewerState.cinemaCameraOverride = sample;

  if (cam) {
    cam.position.set(sample.position[0], sample.position[1], sample.position[2]);
    cam.fov = sample.fov;
    cam.up.set(0, 1, 0);
    cam.lookAt(sample.target[0], sample.target[1], sample.target[2]);
    const rollRad = THREE.MathUtils.degToRad(sample.rollDeg || 0);
    if (Math.abs(rollRad) > 1e-5 && typeof cam.rotateZ === 'function') {
      cam.rotateZ(rollRad);
    }
    if (typeof cam.updateProjectionMatrix === 'function') cam.updateProjectionMatrix();
    if (controls && controls.target) {
      controls.target.set(sample.target[0], sample.target[1], sample.target[2]);
    }
  }

  if (Array.isArray(obj.cues) && typeof window !== 'undefined' && window.CompanionBridge) {
    const activeCues = evaluateCinemaActiveCues(obj.cues, beat);
    if (activeCues.Expression && activeCues.Expression.payload) {
      window.CompanionBridge.setExpression(activeCues.Expression.payload);
      cinemaState.appliedCueKinds.add('Expression');
    } else if (cinemaState.appliedCueKinds.has('Expression')) {
      window.CompanionBridge.setExpression(cinemaState.savedEmotion || 'neutral');
      cinemaState.appliedCueKinds.delete('Expression');
    }
    if (activeCues.Weather && activeCues.Weather.payload) {
      window.CompanionBridge.setWeatherPreset(activeCues.Weather.payload);
      cinemaState.appliedCueKinds.add('Weather');
    } else if (cinemaState.appliedCueKinds.has('Weather')) {
      window.CompanionBridge.setWeatherPreset(cinemaState.savedWeather || 'Clear');
      cinemaState.appliedCueKinds.delete('Weather');
    }
  }

  return getCinemaDiagnostics();
}

export function clearCinemaCamera() {
  const cam = sceneContext && sceneContext.camera;
  const controls = sceneContext && sceneContext.controls;
  if (cinemaState.overrideActive && cam) {
    if (cinemaState.savedPos) cam.position.copy(cinemaState.savedPos);
    if (cinemaState.savedUp) cam.up.copy(cinemaState.savedUp);
    cam.fov = cinemaState.savedFov || 28;
    if (cinemaState.savedTarget) {
      cam.lookAt(cinemaState.savedTarget);
      if (controls && controls.target) controls.target.copy(cinemaState.savedTarget);
    }
    if (typeof cam.updateProjectionMatrix === 'function') cam.updateProjectionMatrix();
  }
  if (typeof window !== 'undefined' && window.CompanionBridge) {
    if (cinemaState.appliedCueKinds.has('Expression') && cinemaState.savedEmotion) {
      window.CompanionBridge.setExpression(cinemaState.savedEmotion);
    }
    if (cinemaState.appliedCueKinds.has('Weather') && cinemaState.savedWeather) {
      window.CompanionBridge.setWeatherPreset(cinemaState.savedWeather);
    }
  }
  cinemaState.appliedCueKinds.clear();
  cinemaState.overrideActive = false;
  cinemaState.lastSample = null;
  cinemaState.exposureBiasEv = 0.0;
  viewerState.cinemaCameraOverride = null;
  viewerState.cinemaExposureBiasEv = 0.0;
  return getCinemaDiagnostics();
}

export function setCinemaExposureBias(ev) {
  const clamped = THREE.MathUtils.clamp(sanitizeFinite(ev, 0.0), -3.0, 3.0);
  cinemaState.exposureBiasEv = clamped;
  viewerState.cinemaExposureBiasEv = clamped;
  return clamped;
}

export function captureCinemaFrame(maxDim = 1280, quality = 0.92) {
  const safeMax = Math.max(160, Math.min(2560, Math.round(sanitizeFinite(maxDim, 1280))));
  const safeQ = THREE.MathUtils.clamp(sanitizeFinite(quality, 0.92), 0.5, 1.0);
  if (typeof window !== 'undefined' && window.CompanionBridge && typeof window.CompanionBridge.captureSnapshot === 'function') {
    window.CompanionBridge.captureSnapshot(safeMax, safeQ);
    return true;
  }
  notifyAndroid('onSnapshotCaptured', JSON.stringify({ dataUrl: '', width: safeMax, height: Math.round(safeMax * 9 / 16) }));
  return false;
}

export function getCinemaDiagnostics() {
  return {
    overrideActive: cinemaState.overrideActive,
    lastBeat: cinemaState.lastBeat,
    exposureBiasEv: cinemaState.exposureBiasEv,
    lastSample: cinemaState.lastSample,
  };
}

export function disposeCinemaStudio() {
  clearCinemaCamera();
  viewerState.onCinemaClearFn = null;
}

export function installCinemaBridge() {
  viewerState.onCinemaClearFn = () => clearCinemaCamera();
  const api = {
    evaluateCinemaCamera(payload) {
      try {
        return applyCinemaCamera(payload);
      } catch (_err) {
        return getCinemaDiagnostics();
      }
    },
    clearCinemaCamera() {
      return clearCinemaCamera();
    },
    setCinemaExposureBias(ev) {
      return setCinemaExposureBias(ev);
    },
    captureCinemaFrame(maxDim, quality) {
      return captureCinemaFrame(maxDim, quality);
    },
    evaluateTimeline(keyframes, beat) {
      return evaluateCinemaTimeline(keyframes, beat);
    },
    evaluateActiveCues(cues, beat) {
      return evaluateCinemaActiveCues(cues, beat);
    },
    getDiagnostics() {
      return getCinemaDiagnostics();
    },
  };
  if (typeof window !== 'undefined') {
    window.MiyukiCinemaBridge = api;
  }
  return api;
}

/**
 * Round 1 (#42 / C14): Emotional Context-Aware Living Stage ("Mood Weather Engine")
 * Lightweight thermal-scaled Three.js Points weather VFX + clamped SH3/cel bounce tint
 * exposed via sibling `window.MiyukiMoodWeatherBridge` (preserving CompanionBridge == 61).
 * Zero circular ES imports (imports only 'three', './state.js', './scene.js').
 * @module moodWeather
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';

const MAX_POINTS = 320;
const VALID_WEATHERS = new Set([
  'Clear',
  'Light Rain',
  'Snowflakes',
  'Cherry Blossoms',
  'Shooting Stars',
  'Fireworks',
]);

const THERMAL_DENSITY_MUL = Object.freeze({
  nominal: 1.0,
  moderate: 0.72,
  moderate_30: 0.45,
  severe: 0.20,
});

const moodWeatherState = {
  active: false,
  preset: 'SereneClear',
  weather: 'Clear',
  density01: 0.35,
  tint: [1.0, 1.0, 1.0],
  pointsObj: null,
  geometry: null,
  material: null,
  positions: null,
  velocities: null,
  activeDrawCount: 0,
  elapsed: 0.0,
};

function clamp(v, lo, hi, fallback) {
  const n = Number(v);
  if (!Number.isFinite(n)) return fallback;
  return n < lo ? lo : (n > hi ? hi : n);
}

export function normalizeWeatherName(raw) {
  const t = String(raw || '').trim().toLowerCase().replace(/[\s_-]+/g, '');
  if (t === 'lightrain' || t === 'rain') return 'Light Rain';
  if (t === 'snowflakes' || t === 'snow') return 'Snowflakes';
  if (t === 'cherryblossoms' || t === 'sakura') return 'Cherry Blossoms';
  if (t === 'shootingstars' || t === 'stars') return 'Shooting Stars';
  if (t === 'fireworks') return 'Fireworks';
  return 'Clear';
}

export function clampMoodBounceTint(rgb) {
  return [
    clamp(rgb && rgb[0], 0.82, 1.18, 1.0),
    clamp(rgb && rgb[1], 0.82, 1.18, 1.0),
    clamp(rgb && rgb[2], 0.82, 1.18, 1.0),
  ];
}

function getThermalMultiplier() {
  const tier = String(viewerState.performanceTier || 'nominal').toLowerCase();
  return THERMAL_DENSITY_MUL[tier] !== undefined ? THERMAL_DENSITY_MUL[tier] : 1.0;
}

function seededRand(seed) {
  let x = (seed ^ 0x9e3779b9) >>> 0;
  x ^= x << 13;
  x ^= x >>> 17;
  x ^= x << 5;
  return (x >>> 0) / 4294967296.0;
}

function ensureWeatherPoints() {
  if (!sceneContext || !sceneContext.scene) return null;
  if (moodWeatherState.pointsObj) return moodWeatherState.pointsObj;
  if (typeof THREE.BufferGeometry !== 'function' || typeof THREE.Points !== 'function') return null;

  const positions = new Float32Array(MAX_POINTS * 3);
  const velocities = new Float32Array(MAX_POINTS * 3);
  for (let i = 0; i < MAX_POINTS; i++) {
    const r0 = seededRand(i * 3 + 11);
    const r1 = seededRand(i * 3 + 23);
    const r2 = seededRand(i * 3 + 37);
    positions[i * 3] = (r0 - 0.5) * 4.2;
    positions[i * 3 + 1] = 0.2 + r1 * 2.8;
    positions[i * 3 + 2] = -0.9 - r2 * 2.6;
    velocities[i * 3] = (r2 - 0.5) * 0.25;
    velocities[i * 3 + 1] = -0.55 - r1 * 0.55;
    velocities[i * 3 + 2] = 0.0;
  }

  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.BufferAttribute(positions, 3));
  geometry.setDrawRange(0, 0);

  const material = new THREE.PointsMaterial({
    color: 0xffffff,
    size: 0.036,
    transparent: true,
    opacity: 0.72,
    depthWrite: false,
    sizeAttenuation: true,
  });

  const pts = new THREE.Points(geometry, material);
  pts.name = 'MiyukiMoodWeatherPoints';
  pts.frustumCulled = false;
  pts.visible = false;
  sceneContext.scene.add(pts);

  moodWeatherState.pointsObj = pts;
  moodWeatherState.geometry = geometry;
  moodWeatherState.material = material;
  moodWeatherState.positions = positions;
  moodWeatherState.velocities = velocities;
  return pts;
}

function syncWeatherVisuals() {
  const isAr = Boolean(viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode');
  const weather = VALID_WEATHERS.has(moodWeatherState.weather) ? moodWeatherState.weather : 'Clear';
  const pts = ensureWeatherPoints();

  const density = moodWeatherState.active
    ? clamp(moodWeatherState.density01, 0.0, 1.0, 0.35)
    : (weather === 'Clear' ? 0.0 : 0.75);
  // Avoid double thermal scaling: when active=true, Kotlin MoodWeatherSolver already multiplied density01 by thermalMul
  const thermalMul = moodWeatherState.active ? 1.0 : getThermalMultiplier();
  const baseCount = weather === 'Clear' ? (moodWeatherState.active ? 48 : 0) : MAX_POINTS;
  const drawCount = isAr ? 0 : Math.min(MAX_POINTS, Math.round(baseCount * density * thermalMul));
  moodWeatherState.activeDrawCount = drawCount;

  if (pts && moodWeatherState.geometry && moodWeatherState.material) {
    moodWeatherState.geometry.setDrawRange(0, drawCount);
    pts.visible = drawCount > 0;
    const mat = moodWeatherState.material;
    if (weather === 'Light Rain') {
      mat.color.setHex(0xbcd8ff);
      mat.size = 0.028;
      mat.opacity = 0.65 * Math.max(0.35, density);
    } else if (weather === 'Snowflakes') {
      mat.color.setHex(0xf4f9ff);
      mat.size = 0.038;
      mat.opacity = 0.78 * Math.max(0.35, density);
    } else if (weather === 'Cherry Blossoms') {
      mat.color.setHex(0xffc6df);
      mat.size = 0.044;
      mat.opacity = 0.84 * Math.max(0.35, density);
    } else if (weather === 'Shooting Stars') {
      mat.color.setHex(0xdbe8ff);
      mat.size = 0.034;
      mat.opacity = 0.86 * Math.max(0.35, density);
    } else if (weather === 'Fireworks') {
      mat.color.setHex(0xffe099);
      mat.size = 0.042;
      mat.opacity = 0.88 * Math.max(0.35, density);
    } else {
      mat.color.setHex(0xfff1d6);
      mat.size = 0.024;
      mat.opacity = 0.42 * Math.max(0.25, density);
    }
  }

  viewerState.moodWeatherActive = moodWeatherState.active;
  viewerState.moodWeatherBounceTint = moodWeatherState.active
    ? moodWeatherState.tint.slice()
    : [1.0, 1.0, 1.0];

  if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
    viewerState.onLumenMirrorRefreshFn();
  }
}

export function stepMoodWeatherParticles(dt) {
  const count = moodWeatherState.activeDrawCount;
  if (!moodWeatherState.pointsObj || !moodWeatherState.pointsObj.visible || count <= 0) return;
  const safeDt = clamp(dt, 0.0, 0.08, 0.016);
  moodWeatherState.elapsed += safeDt;

  const pos = moodWeatherState.positions;
  const vel = moodWeatherState.velocities;
  const weather = moodWeatherState.weather;
  const speedMul = weather === 'Light Rain'
    ? 4.6
    : (weather === 'Shooting Stars' ? 3.2 : (weather === 'Clear' ? 0.18 : 0.72));
  const swayAmp = weather === 'Cherry Blossoms' ? 0.55 : (weather === 'Snowflakes' ? 0.30 : 0.08);

  for (let i = 0; i < count; i++) {
    const idx = i * 3;
    const phase = moodWeatherState.elapsed * 1.4 + i * 0.37;
    pos[idx] += (vel[idx] + Math.sin(phase) * swayAmp) * safeDt;
    pos[idx + 1] += vel[idx + 1] * speedMul * safeDt;

    if (pos[idx + 1] < 0.05) {
      pos[idx + 1] = 2.95;
      pos[idx] = ((seededRand(i * 7 + Math.floor(moodWeatherState.elapsed * 10)) - 0.5) * 4.2);
    } else if (pos[idx] < -2.4 || pos[idx] > 2.4) {
      pos[idx] = -pos[idx] * 0.85;
    }
  }
  const attr = moodWeatherState.geometry && moodWeatherState.geometry.getAttribute('position');
  if (attr) attr.needsUpdate = true;
}

export function applyMoodWeatherState(cfg) {
  if (!cfg || typeof cfg !== 'object') {
    return clearMoodWeatherState();
  }
  const active = Boolean(cfg.active);
  moodWeatherState.active = active;
  if (!active) {
    moodWeatherState.preset = 'SereneClear';
    moodWeatherState.tint = [1.0, 1.0, 1.0];
    moodWeatherState.weather = normalizeWeatherName(viewerState.currentWeatherPreset || 'Clear');
    moodWeatherState.density01 = 0.0;
    syncWeatherVisuals();
    return getMoodWeatherDiagnostics();
  }

  moodWeatherState.preset = String(cfg.preset || 'SereneClear').trim() || 'SereneClear';
  moodWeatherState.weather = normalizeWeatherName(cfg.weather || viewerState.currentWeatherPreset || 'Clear');
  moodWeatherState.density01 = clamp(cfg.density, 0.0, 1.0, 0.5);
  moodWeatherState.tint = clampMoodBounceTint([cfg.tintR, cfg.tintG, cfg.tintB]);
  syncWeatherVisuals();
  return getMoodWeatherDiagnostics();
}

export function clearMoodWeatherState() {
  moodWeatherState.active = false;
  moodWeatherState.preset = 'SereneClear';
  moodWeatherState.tint = [1.0, 1.0, 1.0];
  moodWeatherState.density01 = 0.0;
  moodWeatherState.weather = normalizeWeatherName(viewerState.currentWeatherPreset || 'Clear');
  syncWeatherVisuals();
  return getMoodWeatherDiagnostics();
}

export function getMoodWeatherDiagnostics() {
  return {
    active: moodWeatherState.active,
    preset: moodWeatherState.preset,
    weather: moodWeatherState.weather,
    density01: moodWeatherState.density01,
    tint: moodWeatherState.tint.slice(),
    activeParticleCount: moodWeatherState.activeDrawCount,
  };
}

export function disposeMoodWeather() {
  if (moodWeatherState.pointsObj && sceneContext && sceneContext.scene) {
    sceneContext.scene.remove(moodWeatherState.pointsObj);
  }
  if (moodWeatherState.geometry) moodWeatherState.geometry.dispose();
  if (moodWeatherState.material) moodWeatherState.material.dispose();
  moodWeatherState.pointsObj = null;
  moodWeatherState.geometry = null;
  moodWeatherState.material = null;
  moodWeatherState.positions = null;
  moodWeatherState.velocities = null;
  moodWeatherState.active = false;
  moodWeatherState.preset = 'SereneClear';
  moodWeatherState.weather = 'Clear';
  moodWeatherState.density01 = 0.0;
  moodWeatherState.tint = [1.0, 1.0, 1.0];
  moodWeatherState.activeDrawCount = 0;
  moodWeatherState.elapsed = 0.0;
  viewerState.moodWeatherActive = false;
  viewerState.moodWeatherBounceTint = [1.0, 1.0, 1.0];
  viewerState.onStepMoodWeatherFn = null;
  viewerState.onWeatherPresetChangedFn = null;
  viewerState.onMoodWeatherArOrThermalChangedFn = null;
}

export function registerMoodWeatherHooks() {
  viewerState.onStepMoodWeatherFn = (dt) => {
    stepMoodWeatherParticles(dt);
  };
  viewerState.onWeatherPresetChangedFn = (weatherPreset) => {
    if (moodWeatherState.active) return;
    moodWeatherState.weather = normalizeWeatherName(weatherPreset);
    syncWeatherVisuals();
  };
  viewerState.onMoodWeatherArOrThermalChangedFn = () => {
    syncWeatherVisuals();
  };
}

export function installMoodWeatherBridge() {
  const api = {
    setMoodWeatherState(jsonStr) {
      try {
        const parsed = typeof jsonStr === 'string' ? JSON.parse(jsonStr) : jsonStr;
        return applyMoodWeatherState(parsed);
      } catch (_err) {
        return getMoodWeatherDiagnostics();
      }
    },
    clearMoodWeatherState() {
      return clearMoodWeatherState();
    },
    getDiagnostics() {
      return getMoodWeatherDiagnostics();
    },
  };
  if (typeof window !== 'undefined') {
    window.MiyukiMoodWeatherBridge = api;
  }
  return api;
}

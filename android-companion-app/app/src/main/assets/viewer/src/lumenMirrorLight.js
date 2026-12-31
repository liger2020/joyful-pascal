/**
 * Round 3 (#35 / F6): Hybrid L2 SH3 LightProbe & Analytical 3-Band Anime Cel Bounce
 * ("Lumen Mirror Light") for Android Three.js r170 WebGL2 viewer.
 * Zero circular ES imports (imports only 'three', './state.js', './scene.js').
 * @module lumenMirrorLight
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';

const PI = Math.PI;
const Y0 = 0.28209479177387814;
const Y1 = 0.4886025119029199;
const Y2_XY = 1.0925484305920792;
const Y2_Z2 = 0.31539156525252005;
const Y2_X2Y2 = 0.5462742152960396;
const A0 = PI;
const A1 = (2.0 * PI) / 3.0;
const A2 = PI / 4.0;
const BAND_WEIGHTS = [A0, A1, A1, A1, A2, A2, A2, A2, A2];

const VALID_TIERS = new Set(['Auto', 'Ultra12Gb', 'Balanced8Gb', 'Compact6Gb', 'EcoOff']);

const STAGE_BOUNCE_PALETTES = Object.freeze({
  Morning: {
    sky: [0.46, 0.64, 0.92],
    horizon: [0.92, 0.80, 0.64],
    floor: [0.54, 0.44, 0.34],
    dir: [0.60, 0.35, 0.72],
  },
  Noon: {
    sky: [0.52, 0.72, 1.00],
    horizon: [0.84, 0.88, 0.94],
    floor: [0.48, 0.44, 0.40],
    dir: [0.35, 0.65, 0.68],
  },
  Sunset: {
    sky: [0.48, 0.36, 0.64],
    horizon: [1.00, 0.58, 0.36],
    floor: [0.56, 0.36, 0.26],
    dir: [0.82, 0.24, 0.52],
  },
  Night: {
    sky: [0.22, 0.30, 0.58],
    horizon: [0.38, 0.52, 0.86],
    floor: [0.28, 0.24, 0.34],
    dir: [-0.45, 0.32, 0.83],
  },
});

const _scratchBasis = new Float64Array(9);
const _scratchColor = new THREE.Color();
const _seenCelMats = new Set();

const lumenState = {
  configuredTier: 'Auto',
  enabled: true,
  effectiveTier: 'Ultra12Gb',
  probe: null,
  shCoeffs: Array.from({ length: 9 }, () => [0, 0, 0]),
  dirty: true,
  frameCounter: 0,
  lastCelBounceRgb: [0, 0, 0],
};

function clamp01(v) {
  if (typeof v !== 'number' || !Number.isFinite(v)) return 0.0;
  return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
}

function smoothstep(edge0, edge1, x) {
  const t = clamp01((x - edge0) / Math.max(1e-6, edge1 - edge0));
  return t * t * (3.0 - 2.0 * t);
}

export function evaluateSh3Basis(x, y, z, out = null) {
  const dst = out || new Float64Array(9);
  const len = Math.sqrt(x * x + y * y + z * z);
  const nx = len > 1e-8 ? x / len : 0.0;
  const ny = len > 1e-8 ? y / len : 1.0;
  const nz = len > 1e-8 ? z / len : 0.0;
  dst[0] = Y0;
  dst[1] = Y1 * ny;
  dst[2] = Y1 * nz;
  dst[3] = Y1 * nx;
  dst[4] = Y2_XY * nx * ny;
  dst[5] = Y2_XY * ny * nz;
  dst[6] = Y2_Z2 * (3.0 * nz * nz - 1.0);
  dst[7] = Y2_XY * nx * nz;
  dst[8] = Y2_X2Y2 * (nx * nx - ny * ny);
  return dst;
}

export function projectDirectionalIrradianceSh3(lights) {
  const coeffs = Array.from({ length: 9 }, () => [0.0, 0.0, 0.0]);
  if (!Array.isArray(lights)) return coeffs;
  for (let l = 0; l < lights.length; l++) {
    const item = lights[l];
    if (!item || !item.dir || !item.color) continue;
    evaluateSh3Basis(item.dir[0], item.dir[1], item.dir[2], _scratchBasis);
    const cr = Math.max(0.0, Number(item.color[0]) || 0.0);
    const cg = Math.max(0.0, Number(item.color[1]) || 0.0);
    const cb = Math.max(0.0, Number(item.color[2]) || 0.0);
    for (let i = 0; i < 9; i++) {
      const w = _scratchBasis[i] * BAND_WEIGHTS[i];
      coeffs[i][0] += cr * w;
      coeffs[i][1] += cg * w;
      coeffs[i][2] += cb * w;
    }
  }
  return coeffs;
}

export function evaluateIrradianceSh3(coeffs, normal) {
  evaluateSh3Basis(normal[0], normal[1], normal[2], _scratchBasis);
  let r = 0.0;
  let g = 0.0;
  let b = 0.0;
  for (let i = 0; i < 9; i++) {
    const bw = _scratchBasis[i];
    r += coeffs[i][0] * bw;
    g += coeffs[i][1] * bw;
    b += coeffs[i][2] * bw;
  }
  return [Math.max(0.0, r), Math.max(0.0, g), Math.max(0.0, b)];
}

/**
 * Exact analytical 3-band Anime cel radiance quantizer matching
 * tests/golden/f6_lumen_mirror_light_vectors.json.
 */
export function quantizeAnimeCelRadiance3Band(rgb, bandSoftness = 0.04) {
  const r = Math.max(0.0, Number(rgb && rgb[0]) || 0.0);
  const g = Math.max(0.0, Number(rgb && rgb[1]) || 0.0);
  const b = Math.max(0.0, Number(rgb && rgb[2]) || 0.0);
  const luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;
  if (luma <= 1e-5) return [0.0, 0.0, 0.0];
  const s = Math.max(0.01, Math.min(0.25, Number.isFinite(bandSoftness) ? bandSoftness : 0.04));
  const t1 = smoothstep(0.18 - s, 0.18 + s, luma);
  const t2 = smoothstep(0.54 - s, 0.54 + s, luma);
  const qLuma = (0.10 + (0.36 - 0.10) * t1) + (0.72 - 0.36) * t2;
  const scale = qLuma / luma;
  return [Math.min(1.15, r * scale), Math.min(1.15, g * scale), Math.min(1.15, b * scale)];
}

/**
 * Clamps external ambient bounce tint strictly to [1 - maxDev, 1 + maxDev] (default +/-18%).
 */
export function clampExternalBounceTint(rgb, maxDeviation = 0.18) {
  const dev = Math.max(0.01, Math.min(0.35, Number.isFinite(maxDeviation) ? maxDeviation : 0.18));
  const lo = 1.0 - dev;
  const hi = 1.0 + dev;
  const out = [1.0, 1.0, 1.0];
  for (let i = 0; i < 3; i++) {
    const v = rgb && Number.isFinite(Number(rgb[i])) ? Number(rgb[i]) : 1.0;
    out[i] = Math.max(lo, Math.min(hi, v));
  }
  return out;
}

export function resolveEffectiveLumenTier(configuredTier, thermalTier = 'nominal') {
  const norm = VALID_TIERS.has(configuredTier) ? configuredTier : 'Auto';
  if (norm === 'EcoOff') return 'EcoOff';
  if (norm !== 'Auto') return norm;
  const th = typeof thermalTier === 'string' ? thermalTier.toLowerCase() : 'nominal';
  if (th === 'severe') return 'Compact6Gb';
  if (th === 'moderate' || th === 'moderate_30') return 'Balanced8Gb';
  return 'Ultra12Gb';
}

function getThermalStride(thermalTier) {
  const th = typeof thermalTier === 'string' ? thermalTier.toLowerCase() : 'nominal';
  if (th === 'severe') return 8;
  if (th === 'moderate_30') return 4;
  if (th === 'moderate') return 2;
  return 1;
}

function resolvePaletteForCurrentState() {
  const wp = viewerState.currentWorkPeriod || 'Auto';
  const env = viewerState.currentEnvironmentPreset || 'Studio Dark';
  if (wp === 'Sunset' || env === 'Sunset Warmth') return STAGE_BOUNCE_PALETTES.Sunset;
  if (wp === 'Night' || env === 'Midnight Neon') return STAGE_BOUNCE_PALETTES.Night;
  if (wp === 'Noon' || env === 'Daylight Sun') return STAGE_BOUNCE_PALETTES.Noon;
  return STAGE_BOUNCE_PALETTES.Morning;
}

function ensureSceneLightProbe() {
  if (!sceneContext || !sceneContext.scene) return null;
  if (!lumenState.probe && typeof THREE.LightProbe === 'function') {
    const probe = new THREE.LightProbe();
    probe.name = 'MiyukiLumenMirrorLightProbe';
    probe.intensity = 0.0;
    sceneContext.scene.add(probe);
    lumenState.probe = probe;
  }
  return lumenState.probe;
}

function applyAnimeCelBounceToRoot(root, celRgb, active) {
  if (!root || typeof root.traverse !== 'function') return;
  _seenCelMats.clear();
  const clampedTint = clampExternalBounceTint([
    1.0 + (celRgb[0] - 0.36) * 0.42,
    1.0 + (celRgb[1] - 0.36) * 0.42,
    1.0 + (celRgb[2] - 0.36) * 0.42,
  ], 0.18);

  root.traverse((obj) => {
    if (!obj || !obj.isMesh || !obj.material) return;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    for (let i = 0; i < mats.length; i++) {
      const m = mats[i];
      if (!m || m.isOutline || _seenCelMats.has(m.uuid)) continue;
      _seenCelMats.add(m.uuid);

      const mName = (m.name || '').toLowerCase();
      if (mName.includes('eye') || mName.includes('lash') || mName.includes('brow') || mName.includes('blush') || mName.includes('mouth')) {
        continue;
      }
      if (!m.shadeColorFactor || typeof m.shadeColorFactor.setRGB !== 'function') continue;

      if (!m.userData) m.userData = {};
      if (!m.userData._lumenBaseShadeColor) {
        const refCol = m.userData._workPeriodShadeColorFactor || m.userData._baseShadeColorFactor || m.shadeColorFactor;
        m.userData._lumenBaseShadeColor = { r: refCol.r, g: refCol.g, b: refCol.b };
      }
      if (m.parametricRimColorFactor && !m.userData._lumenBaseRimColor) {
        m.userData._lumenBaseRimColor = {
          r: m.parametricRimColorFactor.r,
          g: m.parametricRimColorFactor.g,
          b: m.parametricRimColorFactor.b,
        };
      }

      const baseShade =
        m.userData._wardrobeShadeColorFactor ||
        m.userData._workPeriodShadeColorFactor ||
        m.userData._lumenBaseShadeColor;
      if (!active) {
        m.shadeColorFactor.setRGB(baseShade.r, baseShade.g, baseShade.b);
        if (m.parametricRimColorFactor && m.userData._lumenBaseRimColor) {
          const br = m.userData._lumenBaseRimColor;
          m.parametricRimColorFactor.setRGB(br.r, br.g, br.b);
        }
        continue;
      }

      m.shadeColorFactor.setRGB(
        clamp01(baseShade.r * clampedTint[0]),
        clamp01(baseShade.g * clampedTint[1]),
        clamp01(baseShade.b * clampedTint[2])
      );
      if (m.parametricRimColorFactor && m.userData._lumenBaseRimColor) {
        const br = m.userData._lumenBaseRimColor;
        m.parametricRimColorFactor.setRGB(
          clamp01(br.r * (0.85 + 0.15 * clampedTint[0])),
          clamp01(br.g * (0.85 + 0.15 * clampedTint[1])),
          clamp01(br.b * (0.85 + 0.15 * clampedTint[2]))
        );
      }
    }
  });
}

export function refreshLumenMirrorLighting() {
  lumenState.effectiveTier = resolveEffectiveLumenTier(
    lumenState.enabled ? lumenState.configuredTier : 'EcoOff',
    viewerState.performanceTier
  );
  const probe = ensureSceneLightProbe();
  const isActive = lumenState.enabled && lumenState.effectiveTier !== 'EcoOff';

  if (!isActive) {
    if (probe) probe.intensity = 0.0;
    lumenState.lastCelBounceRgb = [0, 0, 0];
    applyAnimeCelBounceToRoot(viewerState.currentModelRoot, [0, 0, 0], false);
    lumenState.dirty = false;
    return getLumenMirrorDiagnostics();
  }

  const pal = resolvePaletteForCurrentState();
  const ar = viewerState.arLightEstimate;
  const isArActive = viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode';
  let extTint = (isArActive && ar && ar.active)
    ? clampExternalBounceTint([ar.r, ar.g, ar.b], 0.18)
    : [1.0, 1.0, 1.0];
  if (viewerState.moodWeatherActive && Array.isArray(viewerState.moodWeatherBounceTint) && viewerState.moodWeatherBounceTint.length >= 3) {
    const mt = viewerState.moodWeatherBounceTint;
    extTint = clampExternalBounceTint([extTint[0] * mt[0], extTint[1] * mt[1], extTint[2] * mt[2]], 0.18);
  }
  if (viewerState.realityLockActive && Array.isArray(viewerState.realityLockBounceTint) && viewerState.realityLockBounceTint.length >= 3) {
    const rl = viewerState.realityLockBounceTint;
    extTint = clampExternalBounceTint([extTint[0] * rl[0], extTint[1] * rl[1], extTint[2] * rl[2]], 0.18);
  }

  const lights = [
    { dir: [0, 1, 0], color: [pal.sky[0] * extTint[0] * 0.45, pal.sky[1] * extTint[1] * 0.45, pal.sky[2] * extTint[2] * 0.45] },
    { dir: [0, -1, 0], color: [pal.floor[0] * extTint[0] * 0.48, pal.floor[1] * extTint[1] * 0.48, pal.floor[2] * extTint[2] * 0.48] },
    { dir: pal.dir, color: [pal.horizon[0] * extTint[0] * 0.55, pal.horizon[1] * extTint[1] * 0.55, pal.horizon[2] * extTint[2] * 0.55] },
  ];

  // Inject active U3 Gaussian Splat room color strictly when Gaussian Splat Room is the visible non-AR stage
  if (
    viewerState.currentRoomStage === 'Gaussian Splat Room' &&
    !isArActive &&
    viewerState.gaussianSplatCount > 0 &&
    viewerState.gaussianSplatRoomColor
  ) {
    _scratchColor.copy(viewerState.gaussianSplatRoomColor);
    lights.push({
      dir: [0.0, 0.25, -0.96],
      color: [_scratchColor.r * 0.65, _scratchColor.g * 0.65, _scratchColor.b * 0.65],
    });
  }

  lumenState.shCoeffs = projectDirectionalIrradianceSh3(lights);

  // Update Three.js LightProbe SH3 (Three.js SphericalHarmonics3 expects radiance SH = irradiance / A_l;
  // BRDF_Lambert already divides by PI, so do NOT divide by PI a second time).
  if (probe && probe.sh && Array.isArray(probe.sh.coefficients)) {
    for (let i = 0; i < 9; i++) {
      const invBand = 1.0 / BAND_WEIGHTS[i];
      probe.sh.coefficients[i].set(
        lumenState.shCoeffs[i][0] * invBand,
        lumenState.shCoeffs[i][1] * invBand,
        lumenState.shCoeffs[i][2] * invBand
      );
    }
    const isPbr = viewerState.resolvedRenderProfile === 'SemiRealisticPBR';
    const tierScale = lumenState.effectiveTier === 'Ultra12Gb'
      ? 1.0
      : (lumenState.effectiveTier === 'Balanced8Gb' ? 0.82 : 0.55);
    probe.intensity = isPbr ? (0.30 * tierScale) : 0.0;
  }

  // Analytical 3-band cel radiance modulation on AnimeToon (evaluated on calibrated front face proxy normal)
  const frontIrrad = evaluateIrradianceSh3(lumenState.shCoeffs, [0.0, 0.15, 0.988686]);
  const celBounce = quantizeAnimeCelRadiance3Band(frontIrrad, 0.04);
  lumenState.lastCelBounceRgb = celBounce;

  const isAnime = viewerState.resolvedRenderProfile !== 'SemiRealisticPBR';
  applyAnimeCelBounceToRoot(viewerState.currentModelRoot, celBounce, isAnime);

  lumenState.dirty = false;
  return getLumenMirrorDiagnostics();
}

export function stepLumenMirrorLighting() {
  lumenState.frameCounter++;
  if (!lumenState.dirty) return;
  const stride = getThermalStride(viewerState.performanceTier);
  if ((lumenState.frameCounter % stride) !== 0) return;
  refreshLumenMirrorLighting();
}

export function setLumenMirrorConfig(cfg) {
  if (cfg && typeof cfg.tier === 'string' && VALID_TIERS.has(cfg.tier.trim())) {
    lumenState.configuredTier = cfg.tier.trim();
  }
  if (cfg && typeof cfg.enabled === 'boolean') {
    lumenState.enabled = cfg.enabled;
  }
  lumenState.dirty = true;
  return refreshLumenMirrorLighting();
}

export function disposeLumenMirrorLight() {
  applyAnimeCelBounceToRoot(viewerState.currentModelRoot, [0, 0, 0], false);
  if (lumenState.probe && sceneContext && sceneContext.scene) {
    sceneContext.scene.remove(lumenState.probe);
  }
  lumenState.probe = null;
}

export function getLumenMirrorDiagnostics() {
  return {
    configuredTier: lumenState.configuredTier,
    effectiveTier: lumenState.effectiveTier,
    enabled: lumenState.enabled,
    hasLightProbe: Boolean(lumenState.probe),
    probeIntensity: lumenState.probe ? lumenState.probe.intensity : 0,
    lastCelBounceRgb: lumenState.lastCelBounceRgb.slice(),
  };
}

export function registerLumenMirrorHooks() {
  viewerState.onLumenMirrorConfigChangedFn = (cfg) => {
    setLumenMirrorConfig(cfg);
  };
  viewerState.onLumenMirrorRefreshFn = () => {
    lumenState.dirty = true;
    refreshLumenMirrorLighting();
  };
  viewerState.onStepLumenMirrorFn = () => {
    stepLumenMirrorLighting();
  };
}

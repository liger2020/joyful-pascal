/**
 * Round 2 (#25 / U4): Runtime Face SDF Baker, ARKit-52 Expression Micro-Detail Evaluator,
 * Live Non-Destructive Dual-Style Shader Lab, and sibling window.MiyukiVisualLabBridge
 * (keeps window.CompanionBridge strictly locked at 61 methods).
 * @module lookDevLab
 */
import * as THREE from 'three';
import {
  viewerState,
  morphTargetsCurrent,
  microExpressionOverrides,
} from './state.js';

export const LOOKDEV_CLAMP_BOUNDS = Object.freeze({
  sdfSoftness: [0.005, 0.12],
  coralSssStrength: [0.0, 1.0],
  pbrSkinSssStrength: [0.0, 1.0],
  rimIntensityScale: [0.0, 2.0],
  outlineWidthScale: [0.0, 2.0],
  hairAnisoStrength: [0.0, 2.0],
  microCreaseStrength: [0.0, 1.5],
  tearMeniscusBoost: [0.0, 1.5],
  blushBoost: [0.0, 1.5],
});

export const LOOKDEV_PRESETS = Object.freeze({
  MiyukiCalibrated: Object.freeze({
    presetId: 'MiyukiCalibrated',
    sdfSoftness: 0.030,
    coralSssStrength: 0.40,
    pbrSkinSssStrength: 0.44,
    rimIntensityScale: 1.00,
    outlineWidthScale: 1.00,
    hairAnisoStrength: 1.00,
    microCreaseStrength: 0.45,
    tearMeniscusBoost: 0.35,
    blushBoost: 0.25,
  }),
  CelCrisp: Object.freeze({
    presetId: 'CelCrisp',
    sdfSoftness: 0.012,
    coralSssStrength: 0.26,
    pbrSkinSssStrength: 0.32,
    rimIntensityScale: 1.18,
    outlineWidthScale: 1.25,
    hairAnisoStrength: 1.15,
    microCreaseStrength: 0.35,
    tearMeniscusBoost: 0.40,
    blushBoost: 0.28,
  }),
  PorcelainEditorial: Object.freeze({
    presetId: 'PorcelainEditorial',
    sdfSoftness: 0.055,
    coralSssStrength: 0.56,
    pbrSkinSssStrength: 0.62,
    rimIntensityScale: 0.92,
    outlineWidthScale: 0.78,
    hairAnisoStrength: 1.32,
    microCreaseStrength: 0.55,
    tearMeniscusBoost: 0.52,
    blushBoost: 0.34,
  }),
  WarmGolden: Object.freeze({
    presetId: 'WarmGolden',
    sdfSoftness: 0.044,
    coralSssStrength: 0.68,
    pbrSkinSssStrength: 0.58,
    rimIntensityScale: 1.28,
    outlineWidthScale: 0.92,
    hairAnisoStrength: 1.22,
    microCreaseStrength: 0.48,
    tearMeniscusBoost: 0.44,
    blushBoost: 0.42,
  }),
  MidnightNeon: Object.freeze({
    presetId: 'MidnightNeon',
    sdfSoftness: 0.022,
    coralSssStrength: 0.34,
    pbrSkinSssStrength: 0.48,
    rimIntensityScale: 1.62,
    outlineWidthScale: 1.12,
    hairAnisoStrength: 1.48,
    microCreaseStrength: 0.52,
    tearMeniscusBoost: 0.68,
    blushBoost: 0.30,
  }),
});

const VALID_LUMEN_TIERS = new Set(['Auto', 'Ultra12Gb', 'Balanced8Gb', 'Compact6Gb', 'EcoOff']);
const _seenMaterialUuids = new Set();
const _scratchColor = new THREE.Color();
const _mergedMicroScratch = { cheekBlush: 0.0, softCatSmile: 0.0 };

function clamp01(v) {
  if (typeof v !== 'number' || !Number.isFinite(v)) return 0.0;
  return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
}

function clampRange(v, lo, hi, fallback) {
  if (typeof v !== 'number' || !Number.isFinite(v)) return fallback;
  return v < lo ? lo : (v > hi ? hi : v);
}

export function createCalibratedLookDevProfile() {
  return {
    ...LOOKDEV_PRESETS.MiyukiCalibrated,
    lumenMirrorTier: 'Auto',
  };
}

export function normalizePresetId(raw) {
  if (typeof raw !== 'string') return 'MiyukiCalibrated';
  const trimmed = raw.trim();
  if (trimmed === 'Custom') return 'Custom';
  for (const key of Object.keys(LOOKDEV_PRESETS)) {
    if (key.toLowerCase() === trimmed.toLowerCase()) return key;
  }
  return 'MiyukiCalibrated';
}

export function sanitizeLookDevProfile(raw) {
  const def = createCalibratedLookDevProfile();
  if (!raw || typeof raw !== 'object') return def;
  const out = {
    presetId: normalizePresetId(raw.presetId),
    lumenMirrorTier: typeof raw.lumenMirrorTier === 'string' && VALID_LUMEN_TIERS.has(raw.lumenMirrorTier.trim())
      ? raw.lumenMirrorTier.trim()
      : 'Auto',
  };
  for (const [k, [lo, hi]] of Object.entries(LOOKDEV_CLAMP_BOUNDS)) {
    out[k] = clampRange(Number(raw[k]), lo, hi, def[k]);
  }
  return out;
}

export function isCalibratedDefaultProfile(profile) {
  if (!profile) return true;
  const def = LOOKDEV_PRESETS.MiyukiCalibrated;
  for (const k of Object.keys(LOOKDEV_CLAMP_BOUNDS)) {
    if (Math.abs((Number(profile[k]) || 0) - def[k]) >= 1e-4) return false;
  }
  return true;
}

/**
 * Deterministic 4-channel ARKit-52 micro-detail evaluator matching
 * tests/golden/u4_sdf_microcrease_shaderlab_vectors.json.
 */
export function evaluateFaceMicroDetailWeights(arkit = {}, emotions = {}, micro = {}) {
  const a = (k) => clamp01(Number(arkit && arkit[k]) || 0);
  const e = (k) => clamp01(Number(emotions && emotions[k]) || 0);
  const m = (k) => clamp01(Number(micro && micro[k]) || 0);

  const browDown = 0.5 * (a('browDownLeft') + a('browDownRight'));
  const noseSneer = 0.5 * (a('noseSneerLeft') + a('noseSneerRight'));
  const smileAvg = 0.5 * (a('mouthSmileLeft') + a('mouthSmileRight'));
  const cheekSquint = 0.5 * (a('cheekSquintLeft') + a('cheekSquintRight'));
  const eyeSquint = 0.5 * (a('eyeSquintLeft') + a('eyeSquintRight'));
  const eyeWide = 0.5 * (a('eyeWideLeft') + a('eyeWideRight'));
  const browInnerUp = a('browInnerUp');
  const cheekPuff = a('cheekPuff');

  const happy = e('happy');
  const angry = e('angry');
  const sad = e('sad');
  const surprised = e('surprised');

  const cheekBlushMicro = m('cheekBlush');
  const softCatSmile = m('softCatSmile');

  const browFurrow = clamp01(
    0.70 * browDown +
    0.35 * noseSneer +
    0.55 * angry +
    0.25 * sad * (1.0 - smileAvg)
  );
  const smileDimple = clamp01(
    0.65 * smileAvg +
    0.35 * cheekSquint +
    0.45 * happy +
    0.30 * softCatSmile
  );
  const cheekBlush = clamp01(
    0.85 * cheekBlushMicro +
    0.30 * cheekSquint +
    0.22 * happy +
    0.15 * angry +
    0.20 * cheekPuff
  );
  const tearMeniscus = clamp01(
    0.55 * sad +
    0.35 * browInnerUp +
    0.25 * eyeSquint +
    0.20 * happy * cheekSquint +
    0.18 * eyeWide * surprised
  );

  return [browFurrow, smileDimple, cheekBlush, tearMeniscus];
}

function edt1d(f, out, v, z, n) {
  const INF = 1e12;
  let k = 0;
  v[0] = 0;
  z[0] = -Infinity;
  z[1] = Infinity;
  for (let q = 1; q < n; q++) {
    const fq = Number.isFinite(f[q]) ? f[q] : INF;
    let s;
    while (true) {
      const r = v[k];
      const fr = Number.isFinite(f[r]) ? f[r] : INF;
      s = ((fq + q * q) - (fr + r * r)) / (2.0 * (q - r));
      if (k > 0 && s <= z[k]) {
        k--;
      } else {
        break;
      }
    }
    k++;
    v[k] = q;
    z[k] = s;
    z[k + 1] = Infinity;
  }
  k = 0;
  for (let q = 0; q < n; q++) {
    while (z[k + 1] < q) k++;
    const d = q - v[k];
    const fvk = Number.isFinite(f[v[k]]) ? f[v[k]] : INF;
    out[q] = d * d + fvk;
  }
}

function computeEdt2dSq(mask, invertMask, res, tmpRow, tmpOut, intermediate, outSq, vBuf, zBuf) {
  const INF = 1e12;
  for (let y = 0; y < res; y++) {
    const off = y * res;
    for (let x = 0; x < res; x++) {
      const inside = Boolean(mask[off + x]) !== Boolean(invertMask);
      tmpRow[x] = inside ? 0.0 : INF;
    }
    edt1d(tmpRow, tmpOut, vBuf, zBuf, res);
    intermediate.set(tmpOut, off);
  }
  for (let x = 0; x < res; x++) {
    for (let y = 0; y < res; y++) tmpRow[y] = intermediate[y * res + x];
    edt1d(tmpRow, tmpOut, vBuf, zBuf, res);
    for (let y = 0; y < res; y++) outSq[y * res + x] = tmpOut[y];
  }
}

/**
 * Pure-JS 2-pass Felzenszwalb-Huttenlocher EDT synthetic hemisphere Face SDF baker
 * matching RuntimeFaceSdfBaker.cs and u4_sdf_microcrease_shaderlab_vectors.json.
 */
export function bakeSyntheticHemisphereSdf(resolution = 64, azimuthSlices = 36) {
  const res = Math.max(32, Math.min(256, Math.round(resolution) || 64));
  const slices = Math.max(8, Math.min(72, Math.round(azimuthSlices) || 36));
  const total = res * res;

  const nxGrid = new Float32Array(total);
  const nzGrid = new Float32Array(total);
  const normX = new Float32Array(total);
  const normY = new Float32Array(total);

  for (let py = 0; py < res; py++) {
    const v = (py + 0.5) / res;
    const phi = (v - 0.5) * 0.85 * Math.PI;
    const cosPhi = Math.cos(phi);
    const sinPhi = Math.sin(phi);
    const rowOff = py * res;
    for (let px = 0; px < res; px++) {
      const u = (px + 0.5) / res;
      const theta = (u - 0.5) * Math.PI;
      const x = Math.sin(theta) * cosPhi;
      const y = sinPhi;
      const z = Math.cos(theta) * cosPhi;
      const du = (u - 0.5) / 0.055;
      const dv = (v - 0.45) / 0.14;
      const nose = Math.exp(-0.5 * (du * du + dv * dv));
      const pnx = x + (u - 0.5) * nose * 0.85;
      const pny = y * 0.25;
      const pnz = Math.max(0.05, z + nose * 0.22);
      const inv = 1.0 / Math.sqrt(pnx * pnx + pny * pny + pnz * pnz);
      const idx = rowOff + px;
      nxGrid[idx] = pnx * inv;
      nzGrid[idx] = pnz * inv;
      normX[idx] = (u - 0.5) * 2.0;
      normY[idx] = v;
    }
  }

  const accum = new Float32Array(total);
  const litMask = new Uint8Array(total);
  const distToShadowSq = new Float32Array(total);
  const distToLitSq = new Float32Array(total);
  const intermediate = new Float32Array(total);
  const tmpRow = new Float32Array(res);
  const tmpOut = new Float32Array(res);
  const vBuf = new Int32Array(res);
  const zBuf = new Float32Array(res + 1);
  const bandPx = Math.max(2.0, res * 0.09);
  const invBand = 0.5 / bandPx;

  for (let s = 0; s < slices; s++) {
    const ang = ((s + 0.5) / slices) * Math.PI;
    const lx = Math.sin(ang);
    const lz = Math.cos(ang);
    for (let i = 0; i < total; i++) {
      litMask[i] = (nxGrid[i] * lx + nzGrid[i] * lz) >= 0.0 ? 1 : 0;
    }
    computeEdt2dSq(litMask, true, res, tmpRow, tmpOut, intermediate, distToShadowSq, vBuf, zBuf);
    computeEdt2dSq(litMask, false, res, tmpRow, tmpOut, intermediate, distToLitSq, vBuf, zBuf);
    for (let i = 0; i < total; i++) {
      const sd = litMask[i] ? Math.sqrt(distToShadowSq[i]) : -Math.sqrt(distToLitSq[i]);
      accum[i] += clamp01(0.5 + sd * invBand);
    }
  }

  const rgba = new Uint8Array(total * 4);
  const invSlices = 1.0 / slices;
  for (let i = 0; i < total; i++) {
    const litProb = accum[i] * invSlices;
    const r = Math.max(0.02, Math.min(0.98, 0.06 + 0.90 * litProb));
    const ax = Math.abs(normX[i]);
    const vy = normY[i];
    const cheekG = Math.exp(-0.5 * (Math.pow((ax - 0.44) / 0.22, 2) + Math.pow((vy - 0.42) / 0.11, 2)));
    const noseG = 0.45 * Math.exp(-0.5 * (Math.pow(ax / 0.14, 2) + Math.pow((vy - 0.46) / 0.06, 2)));
    const g = clamp01(cheekG + noseG);
    const foreheadB = clamp01((vy - 0.56) / 0.24);
    const templeB = clamp01((ax - 0.55) / 0.35) * clamp01((vy - 0.44) / 0.22);
    const b = clamp01(Math.max(foreheadB, templeB * 0.78));

    const o = i * 4;
    rgba[o] = Math.round(r * 255);
    rgba[o + 1] = Math.round(g * 255);
    rgba[o + 2] = Math.round(b * 255);
    rgba[o + 3] = 255;
  }
  return { width: res, height: res, data: rgba };
}

const labState = {
  profile: createCalibratedLookDevProfile(),
  sdfSource: 'Default',
  bakedSdfTexture: null,
  bakedSdfResolution: 0,
  boundSdfMaterials: [],
  microDetailWeights: [0, 0, 0, 0],
  hadActiveMicroLastFrame: false,
  lumenMirrorConfig: { tier: 'Auto', enabled: true },
};

function restoreBoundSdfMaterials() {
  for (let i = 0; i < labState.boundSdfMaterials.length; i++) {
    const rec = labState.boundSdfMaterials[i];
    if (!rec || !rec.mat) continue;
    if ('shadingShiftTexture' in rec.mat) {
      rec.mat.shadingShiftTexture = rec.origTexture;
      rec.mat.needsUpdate = true;
    }
  }
  labState.boundSdfMaterials.length = 0;
}

function bindBakedSdfToFaceMaterials(root, tex) {
  if (!root || !tex || typeof root.traverse !== 'function') return 0;
  let bound = 0;
  root.traverse((obj) => {
    if (!obj || !obj.isMesh || !obj.material) return;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    const meshName = (obj.name || '').toLowerCase();
    for (let i = 0; i < mats.length; i++) {
      const mat = mats[i];
      if (!mat) continue;
      const matName = (mat.name || '').toLowerCase();
      const isEye = matName.includes('eye') && !matName.includes('lash') && !matName.includes('brow');
      const isHair = matName.includes('hair') || (!matName.includes('face') && meshName.includes('hair'));
      const isFace = !isEye && !isHair &&
        (matName.includes('face') || meshName.includes('face')) &&
        !matName.includes('lash') && !matName.includes('brow') && !matName.includes('mouth') &&
        !matName.includes('teeth') && !matName.includes('tongue') && !matName.includes('sclera');
      if (!isFace) continue;
      if ('shadingShiftTexture' in mat) {
        const curTex = mat.shadingShiftTexture || null;
        if (!curTex || (curTex.userData && curTex.userData.isRuntimeBakedFaceSdf)) {
          labState.boundSdfMaterials.push({ mat, origTexture: curTex });
          mat.shadingShiftTexture = tex;
          mat.needsUpdate = true;
          bound++;
        }
      }
    }
  });
  return bound;
}

export function disposeBakedFaceSdfTexture() {
  restoreBoundSdfMaterials();
  if (labState.bakedSdfTexture) {
    try {
      labState.bakedSdfTexture.dispose();
    } catch (_) {
      // ignore dispose errors on lost GL context
    }
    labState.bakedSdfTexture = null;
    labState.bakedSdfResolution = 0;
  }
  labState.sdfSource = 'Default';
}

export function bakeRuntimeFaceSdfForCurrentModel(forceRebake = false, resolution = 128) {
  const root = viewerState.currentModelRoot;
  if (!root) return { ok: false, sdfSource: 'Default' };

  // Never override locked bundled shiba_miyuki.vrm unless the user explicitly clicks Re-Bake
  if (viewerState.isShibaMiyukiActive && !forceRebake) {
    disposeBakedFaceSdfTexture();
    labState.sdfSource = 'Default';
    return { ok: true, sdfSource: 'Default', skippedBundled: true };
  }

  disposeBakedFaceSdfTexture();
  const res = Math.max(64, Math.min(256, Math.round(resolution) || 128));
  const baked = bakeSyntheticHemisphereSdf(res, 24);
  const tex = new THREE.DataTexture(baked.data, baked.width, baked.height, THREE.RGBAFormat);
  tex.wrapS = THREE.ClampToEdgeWrapping;
  tex.wrapT = THREE.ClampToEdgeWrapping;
  tex.minFilter = THREE.LinearFilter;
  tex.magFilter = THREE.LinearFilter;
  tex.generateMipmaps = false;
  tex.needsUpdate = true;
  tex.userData = { isRuntimeBakedFaceSdf: true };

  labState.bakedSdfTexture = tex;
  labState.bakedSdfResolution = res;
  labState.sdfSource = `Auto-Baked (${res}px)`;
  const boundCount = bindBakedSdfToFaceMaterials(root, tex);
  return { ok: true, sdfSource: labState.sdfSource, resolution: res, boundMaterials: boundCount };
}

function captureMaterialBaseline(mat) {
  if (!mat) return null;
  if (!mat.userData) mat.userData = {};
  if (mat.userData._lookDevBaseline && mat.userData._lookDevBaseline.type === mat.type) {
    return mat.userData._lookDevBaseline;
  }
  const base = {
    type: mat.type,
    outlineWidthFactor: typeof mat.outlineWidthFactor === 'number' ? mat.outlineWidthFactor : null,
    parametricRimLiftFactor: typeof mat.parametricRimLiftFactor === 'number' ? mat.parametricRimLiftFactor : null,
    sheen: typeof mat.sheen === 'number' ? mat.sheen : null,
    sheenColorHex: mat.sheenColor && typeof mat.sheenColor.getHex === 'function' ? mat.sheenColor.getHex() : null,
    clearcoat: typeof mat.clearcoat === 'number' ? mat.clearcoat : null,
    roughness: typeof mat.roughness === 'number' ? mat.roughness : null,
  };
  mat.userData._lookDevBaseline = base;
  return base;
}

function restoreMaterialBaseline(mat) {
  const base = mat && mat.userData && mat.userData._lookDevBaseline;
  if (!base || base.type !== mat.type) return;
  if (base.outlineWidthFactor !== null && typeof mat.outlineWidthFactor === 'number') {
    mat.outlineWidthFactor = viewerState.outlineEnabled ? base.outlineWidthFactor : 0.0;
  }
  if (base.parametricRimLiftFactor !== null && typeof mat.parametricRimLiftFactor === 'number') {
    mat.parametricRimLiftFactor = base.parametricRimLiftFactor;
  }
  if (base.sheen !== null && typeof mat.sheen === 'number') mat.sheen = base.sheen;
  if (base.sheenColorHex !== null && mat.sheenColor && typeof mat.sheenColor.setHex === 'function') {
    mat.sheenColor.setHex(base.sheenColorHex);
  }
  if (base.clearcoat !== null && typeof mat.clearcoat === 'number') mat.clearcoat = base.clearcoat;
  if (base.roughness !== null && typeof mat.roughness === 'number') mat.roughness = base.roughness;
}

function applyProfileToRoot(root, profile, microWeights) {
  if (!root || typeof root.traverse !== 'function') return 0;
  const isDefault = isCalibratedDefaultProfile(profile);
  const [browFurrow, smileDimple, cheekBlush, tearMeniscus] = microWeights || [0, 0, 0, 0];
  const hasMicro = (browFurrow + smileDimple + cheekBlush + tearMeniscus) > 0.002;
  _seenMaterialUuids.clear();
  let updated = 0;

  root.traverse((obj) => {
    if (!obj || !obj.isMesh || !obj.material) return;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    const meshName = (obj.name || '').toLowerCase();
    for (let i = 0; i < mats.length; i++) {
      const mat = mats[i];
      if (!mat || _seenMaterialUuids.has(mat.uuid)) continue;
      _seenMaterialUuids.add(mat.uuid);
      const base = captureMaterialBaseline(mat);
      if (!base) continue;

      if (isDefault && !hasMicro) {
        restoreMaterialBaseline(mat);
        updated++;
        continue;
      }

      const matName = (mat.name || '').toLowerCase();
      const isEye = matName.includes('eye') && !matName.includes('lash') && !matName.includes('brow');
      const isHair = matName.includes('hair') || (!matName.includes('face') && meshName.includes('hair'));
      const isFace = !isEye && !isHair &&
        (matName.includes('face') || meshName.includes('face')) &&
        !matName.includes('lash') && !matName.includes('brow') && !matName.includes('mouth');

      if (base.outlineWidthFactor !== null && typeof mat.outlineWidthFactor === 'number') {
        mat.outlineWidthFactor = viewerState.outlineEnabled
          ? Math.max(0.0, Math.min(0.02, base.outlineWidthFactor * profile.outlineWidthScale))
          : 0.0;
      }
      if (base.parametricRimLiftFactor !== null && typeof mat.parametricRimLiftFactor === 'number') {
        mat.parametricRimLiftFactor = Math.max(0.0, Math.min(1.0, base.parametricRimLiftFactor * profile.rimIntensityScale));
      }

      if (isFace) {
        if (base.sheen !== null && typeof mat.sheen === 'number') {
          const sssDelta = (profile.pbrSkinSssStrength - 0.44) * 0.85;
          mat.sheen = clamp01(base.sheen + sssDelta + cheekBlush * profile.blushBoost * 0.25);
        }
        if (base.sheenColorHex !== null && mat.sheenColor && typeof mat.sheenColor.setRGB === 'function') {
          _scratchColor.setHex(base.sheenColorHex);
          const blushGain = Math.max(0, (profile.blushBoost - 0.25) * 0.22 + cheekBlush * profile.blushBoost * 0.30);
          const furrowDim = browFurrow * profile.microCreaseStrength * 0.06;
          mat.sheenColor.setRGB(
            clamp01(_scratchColor.r + blushGain * 0.25),
            clamp01(_scratchColor.g - blushGain * 0.20 - furrowDim),
            clamp01(_scratchColor.b - blushGain * 0.20 - furrowDim)
          );
        }
        if (base.roughness !== null && typeof mat.roughness === 'number') {
          const dimpleSmooth = smileDimple * profile.microCreaseStrength * 0.03 + tearMeniscus * profile.tearMeniscusBoost * 0.04;
          mat.roughness = Math.max(0.08, Math.min(0.95, base.roughness - dimpleSmooth));
        }
      } else if (isEye) {
        const tearBoost = Math.max(0, (profile.tearMeniscusBoost - 0.35) * 0.35 + tearMeniscus * profile.tearMeniscusBoost * 0.45);
        if (base.clearcoat !== null && typeof mat.clearcoat === 'number') {
          mat.clearcoat = clamp01(base.clearcoat + tearBoost * 0.45);
        }
        if (base.roughness !== null && typeof mat.roughness === 'number') {
          mat.roughness = Math.max(0.02, Math.min(0.95, base.roughness - tearBoost * 0.06));
        }
      } else if (isHair) {
        if (base.sheen !== null && typeof mat.sheen === 'number') {
          mat.sheen = clamp01(base.sheen * profile.hairAnisoStrength);
        }
        if (base.clearcoat !== null && typeof mat.clearcoat === 'number') {
          mat.clearcoat = clamp01(base.clearcoat * profile.hairAnisoStrength);
        }
      }
      updated++;
    }
  });
  return updated;
}

export function applyLookDevShaderLabProfile(rawProfile) {
  labState.profile = sanitizeLookDevProfile(rawProfile);
  labState.lumenMirrorConfig.tier = labState.profile.lumenMirrorTier;
  labState.lumenMirrorConfig.enabled = labState.profile.lumenMirrorTier !== 'EcoOff';
  applyProfileToRoot(viewerState.currentModelRoot, labState.profile, labState.microDetailWeights);
  if (typeof viewerState.onLumenMirrorConfigChangedFn === 'function') {
    viewerState.onLumenMirrorConfigChangedFn(labState.lumenMirrorConfig);
  }
  return { ...labState.profile };
}

export function setLookDevPreset(presetId) {
  const norm = normalizePresetId(presetId);
  const preset = LOOKDEV_PRESETS[norm] || LOOKDEV_PRESETS.MiyukiCalibrated;
  return applyLookDevShaderLabProfile({
    ...preset,
    lumenMirrorTier: labState.profile.lumenMirrorTier,
  });
}

export function resetLookDevShaderLabToCalibrated() {
  return applyLookDevShaderLabProfile({
    ...LOOKDEV_PRESETS.MiyukiCalibrated,
    lumenMirrorTier: labState.profile.lumenMirrorTier,
  });
}

export function stepLookDevMicroDetail(dt) {
  if (!viewerState.currentModelRoot) return;
  const playMicro = viewerState.interactivePlay && viewerState.interactivePlay.microBoosts;
  _mergedMicroScratch.cheekBlush = Math.max(
    Number(microExpressionOverrides.cheekBlush) || 0,
    Number(playMicro && playMicro.cheekBlush) || 0
  );
  _mergedMicroScratch.softCatSmile = Math.max(
    Number(microExpressionOverrides.softCatSmile) || 0,
    Number(playMicro && playMicro.softCatSmile) || 0
  );
  const target = evaluateFaceMicroDetailWeights(null, morphTargetsCurrent, _mergedMicroScratch);
  const rate = dt > 0 && Number.isFinite(dt) ? (1.0 - Math.exp(-12.0 * dt)) : 1.0;
  let changed = false;
  let sumActive = 0;
  for (let i = 0; i < 4; i++) {
    let next = labState.microDetailWeights[i] + (target[i] - labState.microDetailWeights[i]) * rate;
    if (next < 0.002 && target[i] < 0.002) {
      next = 0.0;
    }
    if (Math.abs(next - labState.microDetailWeights[i]) > 0.0005) {
      changed = true;
    }
    labState.microDetailWeights[i] = next;
    sumActive += next;
  }
  const hasActiveNow = sumActive > 0.002;
  if (changed || (labState.hadActiveMicroLastFrame && !hasActiveNow)) {
    applyProfileToRoot(viewerState.currentModelRoot, labState.profile, labState.microDetailWeights);
  }
  labState.hadActiveMicroLastFrame = hasActiveNow;
}

export function getVisualLabStateSnapshot() {
  return {
    presetId: labState.profile.presetId,
    sdfSource: labState.sdfSource,
    hasBakedSdf: Boolean(labState.bakedSdfTexture),
    bakedSdfResolution: labState.bakedSdfResolution,
    microDetailWeights: labState.microDetailWeights.slice(),
    profile: { ...labState.profile },
    lumenMirrorConfig: { ...labState.lumenMirrorConfig },
  };
}

export function registerLookDevLabHooks() {
  viewerState.onAvatarLoadedLookDevFn = () => {
    bakeRuntimeFaceSdfForCurrentModel(false, 128);
    applyProfileToRoot(viewerState.currentModelRoot, labState.profile, labState.microDetailWeights);
  };
  viewerState.onClearLookDevSdfFn = () => {
    disposeBakedFaceSdfTexture();
  };
  viewerState.onLookDevRenderStyleRefreshFn = () => {
    applyProfileToRoot(viewerState.currentModelRoot, labState.profile, labState.microDetailWeights);
  };
  viewerState.onStepLookDevMicroDetailFn = (dt) => {
    stepLookDevMicroDetail(dt);
  };
}

export function createVisualLabBridge() {
  return {
    applyLookDevProfile(jsonStr) {
      let parsed = null;
      if (typeof jsonStr === 'string') {
        try { parsed = JSON.parse(jsonStr); } catch (_) { parsed = null; }
      } else if (jsonStr && typeof jsonStr === 'object') {
        parsed = jsonStr;
      }
      return JSON.stringify(applyLookDevShaderLabProfile(parsed));
    },
    setLookDevPreset(presetId) {
      return JSON.stringify(setLookDevPreset(presetId));
    },
    resetLookDevProfile() {
      return JSON.stringify(resetLookDevShaderLabToCalibrated());
    },
    rebakeFaceSdf(forceRebake = true) {
      const res = bakeRuntimeFaceSdfForCurrentModel(Boolean(forceRebake), 128);
      applyProfileToRoot(viewerState.currentModelRoot, labState.profile, labState.microDetailWeights);
      return JSON.stringify(res);
    },
    getVisualLabState() {
      return JSON.stringify(getVisualLabStateSnapshot());
    },
    setLumenMirrorConfig(jsonStr) {
      let parsed = null;
      if (typeof jsonStr === 'string') {
        try { parsed = JSON.parse(jsonStr); } catch (_) { parsed = null; }
      } else if (jsonStr && typeof jsonStr === 'object') {
        parsed = jsonStr;
      }
      if (parsed && typeof parsed.tier === 'string' && VALID_LUMEN_TIERS.has(parsed.tier.trim())) {
        labState.lumenMirrorConfig.tier = parsed.tier.trim();
        labState.profile.lumenMirrorTier = parsed.tier.trim();
      }
      if (parsed && typeof parsed.enabled === 'boolean') {
        labState.lumenMirrorConfig.enabled = parsed.enabled;
      }
      if (typeof viewerState.onLumenMirrorConfigChangedFn === 'function') {
        viewerState.onLumenMirrorConfigChangedFn(labState.lumenMirrorConfig);
      }
      return JSON.stringify(labState.lumenMirrorConfig);
    },
  };
}

export function installVisualLabBridge() {
  const bridge = createVisualLabBridge();
  if (typeof window !== 'undefined') {
    window.MiyukiVisualLabBridge = bridge;
  }
  return bridge;
}

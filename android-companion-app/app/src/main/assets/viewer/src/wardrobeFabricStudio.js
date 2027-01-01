/**
 * Live Fabric Studio (AnimeToon + SemiRealisticPBR) presets, material-slot classification,
 * procedural weave micro-bump textures, and non-destructive material updates.
 * @module wardrobeFabricStudio
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import {
  normalizeToken,
  isModularWardrobeSubtree,
} from './mathAndDisposeUtils.js';

export const LAYER_ROOT_PREFIX = 'MiyukiModularLayer_';
export const MAX_FABRIC_PROFILE_JSON_CHARS = 2048;

export const VALID_LAYER_SLOTS = ['Eyewear', 'Headwear', 'Neckwear', 'Shoulders'];
export const VALID_WEAVE_MODES = ['Smooth', 'CottonTwill', 'CozyKnit', 'SilkSatin', 'VelvetSheen'];

export const FABRIC_PRESETS = {
  HonorAcademy: {
    presetId: 'HonorAcademy',
    weaveMode: 'Smooth',
    primaryTintHex: '#FFFFFF',
    accentTintHex: '#FFFFFF',
    roughness01: 0.72,
    sheen01: 0.0,
    metallicTrim01: 0.0,
  },
  MidnightVelvet: {
    presetId: 'MidnightVelvet',
    weaveMode: 'VelvetSheen',
    primaryTintHex: '#343B66',
    accentTintHex: '#B898E8',
    roughness01: 0.84,
    sheen01: 0.78,
    metallicTrim01: 0.45,
  },
  SakuraSilk: {
    presetId: 'SakuraSilk',
    weaveMode: 'SilkSatin',
    primaryTintHex: '#F7C8DA',
    accentTintHex: '#FFEAF2',
    roughness01: 0.34,
    sheen01: 0.62,
    metallicTrim01: 0.25,
  },
  SnowflakeSatin: {
    presetId: 'SnowflakeSatin',
    weaveMode: 'SilkSatin',
    primaryTintHex: '#CFEFFF',
    accentTintHex: '#9AD9FF',
    roughness01: 0.30,
    sheen01: 0.72,
    metallicTrim01: 0.55,
  },
  CozyKnitWarm: {
    presetId: 'CozyKnitWarm',
    weaveMode: 'CozyKnit',
    primaryTintHex: '#E6CCB2',
    accentTintHex: '#C99A74',
    roughness01: 0.90,
    sheen01: 0.28,
    metallicTrim01: 0.05,
  },
  CyberNeon: {
    presetId: 'CyberNeon',
    weaveMode: 'CottonTwill',
    primaryTintHex: '#293954',
    accentTintHex: '#48F0FF',
    roughness01: 0.42,
    sheen01: 0.50,
    metallicTrim01: 0.88,
  },
};

const HEX_COLOR_RE = /^#[0-9A-Fa-f]{6}$/;

const _weaveTextureCache = {};
const _activeProfile = { ...FABRIC_PRESETS.HonorAcademy };
let _boundActiveSlots = null;

const _tmpColorA = new THREE.Color();
const _tmpColorB = new THREE.Color();
const _tmpColorC = new THREE.Color();

/**
 * Binds the live modular slot registry map so `applyActiveFabricStudioProfile` also updates mounted layers
 * without creating a circular ES import with `wardrobeStudio.js`.
 * @param {Record<string, object|null>} activeSlotsMap
 */
export function bindModularSlotsForFabric(activeSlotsMap) {
  _boundActiveSlots = activeSlotsMap;
}

/**
 * Returns a shallow copy of the active Live Fabric Studio profile for diagnostics.
 * @returns {object}
 */
export function getActiveFabricProfileSnapshot() {
  return { ..._activeProfile };
}

/**
 * Returns true if the texture is a viewer-wide shared weave DataTexture that must NEVER be disposed
 * when unloading avatars or swapping modular layers.
 * @param {THREE.Texture|null|undefined} tex
 * @returns {boolean}
 */
export function isSharedWardrobeTexture(tex) {
  return Boolean(tex && tex.userData && tex.userData.isSharedWardrobeWeaveTexture === true);
}

/**
 * Returns true if the Three.js Object3D is part of a modular wardrobe layer subtree.
 * @param {THREE.Object3D|null|undefined} obj
 * @returns {boolean}
 */
export function isModularWardrobeLayerObject(obj) {
  return isModularWardrobeSubtree(obj, LAYER_ROOT_PREFIX);
}

/**
 * Normalizes a hex color string to uppercase `#RRGGBB` or fallback.
 * @param {string} raw
 * @param {string} fallback
 * @returns {string}
 */
export function normalizeHexColor(raw, fallback = '#FFFFFF') {
  const s = String(raw || '').trim();
  if (!s) return fallback;
  const prefixed = s.startsWith('#') ? s : `#${s}`;
  return HEX_COLOR_RE.test(prefixed) ? prefixed.toUpperCase() : fallback;
}

/**
 * Normalizes a weave mode token.
 * @param {string} rawWeave
 * @returns {'Smooth'|'CottonTwill'|'CozyKnit'|'SilkSatin'|'VelvetSheen'}
 */
export function normalizeWeaveMode(rawWeave) {
  const norm = normalizeToken(rawWeave);
  for (const mode of VALID_WEAVE_MODES) {
    if (normalizeToken(mode) === norm) return mode;
  }
  return 'Smooth';
}

/**
 * Classifies an avatar or modular layer material name identically to Desktop `MiyukiMaterialSlotClassifier`.
 * Strictly protects biological/optical materials (skin, face, eyes, brows/lashes, mouth, blush, nails, hair, lenses).
 * @param {string} rawMaterialName
 * @returns {'Protected'|'PrimaryFabric'|'AccentFabric'|'SheerFabric'|'MetallicTrim'}
 */
export function classifyWardrobeMaterialSlot(rawMaterialName) {
  if (!rawMaterialName || typeof rawMaterialName !== 'string') return 'Protected';
  let m = rawMaterialName.replace(/\s*\(Instance\)/gi, '').trim().toLowerCase();
  if (m.endsWith('_pbr')) {
    m = m.slice(0, -4);
  }
  if (!m) return 'Protected';

  if (m.startsWith('miyukimodularlayer_')) {
    if (m.includes('lens') || m.includes('glass_lens')) return 'Protected';
    if (m.includes('metal') || m.includes('gold') || m.includes('crystal') || m.includes('brooch') || m.includes('frame')) {
      return 'MetallicTrim';
    }
    if (m.includes('sheer') || m.includes('cape') || m.includes('veil')) {
      return 'SheerFabric';
    }
    return 'AccentFabric';
  }

  const isHairpin = m.includes('hairpin');
  if (
    m.includes('glasses_lens') ||
    m.includes('eyelash') ||
    m.includes('brow') ||
    m.includes('lash') ||
    m.includes('eye_highlight') ||
    m.includes('eyehighlight') ||
    m.includes('cornea') ||
    m.includes('iris') ||
    m.includes('sclera') ||
    m.includes('pupil') ||
    m.includes('face_eye') ||
    m.includes('mouth') ||
    m.includes('teeth') ||
    m.includes('tongue') ||
    m.includes('lip') ||
    m.includes('blush') ||
    m.includes('cheek') ||
    m.includes('scalp') ||
    m.includes('nail') ||
    m.includes('skin') ||
    m.includes('face')
  ) {
    return 'Protected';
  }

  if (m.includes('eye') && !m.includes('eyewear') && !m.includes('glasses_frame') && !m.includes('visor_frame')) {
    return 'Protected';
  }

  if (!isHairpin && (m.includes('hair') || m.includes('bangs'))) {
    return 'Protected';
  }

  if (m.includes('body') && !m.includes('headphones_body')) {
    return 'Protected';
  }

  if (m.includes('sheer') || m.includes('crystal_ribbon')) {
    return 'SheerFabric';
  }

  if (
    isHairpin ||
    m.includes('metallic') ||
    m.includes('crest') ||
    m.includes('tassel') ||
    m.includes('brooch') ||
    m.includes('emblem') ||
    m.includes('glasses_frame') ||
    m.includes('gold') ||
    m.includes('silver') ||
    m.includes('metal')
  ) {
    return 'MetallicTrim';
  }

  if (
    m.includes('boot') ||
    m.includes('shoe') ||
    m.includes('leather') ||
    m.includes('headphones_body') ||
    m.includes('ribbon') ||
    m.includes('scarf') ||
    m.includes('beret') ||
    m.includes('hat') ||
    m.includes('bow') ||
    m.includes('acc_')
  ) {
    return 'AccentFabric';
  }

  if (
    m.includes('uniform') ||
    m.includes('outfit') ||
    m.includes('dress') ||
    m.includes('shirt') ||
    m.includes('knit') ||
    m.includes('sweater') ||
    m.includes('skirt') ||
    m.includes('cloth') ||
    m.includes('jacket') ||
    m.includes('coat') ||
    m.includes('sleeve') ||
    m.includes('collar') ||
    m.includes('tops') ||
    m.includes('bottoms') ||
    m.includes('pants') ||
    m.includes('idol') ||
    m.includes('cape') ||
    m.includes('fabric')
  ) {
    return 'PrimaryFabric';
  }

  return 'Protected';
}

/**
 * Returns true if the given Fabric Studio profile is the neutral untinted default.
 * @param {object} profile
 * @returns {boolean}
 */
export function isNeutralFabricProfile(profile) {
  if (!profile) return true;
  return (
    normalizeToken(profile.presetId) === 'honoracademy' &&
    normalizeWeaveMode(profile.weaveMode) === 'Smooth' &&
    normalizeHexColor(profile.primaryTintHex, '#FFFFFF') === '#FFFFFF' &&
    normalizeHexColor(profile.accentTintHex, '#FFFFFF') === '#FFFFFF' &&
    (Number(profile.sheen01) || 0) <= 0.005 &&
    (Number(profile.metallicTrim01) || 0) <= 0.005 &&
    Math.abs((Number(profile.roughness01) ?? 0.72) - 0.72) <= 0.02
  );
}

/**
 * Sanitizes a JSON string or plain object into a bounded canonical Fabric Studio profile.
 * @param {string|object} profileInput
 * @returns {object|null}
 */
export function sanitizeFabricStudioProfile(profileInput) {
  let obj = null;
  if (typeof profileInput === 'string') {
    const trimmed = profileInput.trim();
    if (!trimmed || trimmed.length > MAX_FABRIC_PROFILE_JSON_CHARS) return null;
    if (trimmed.includes('<') || trimmed.includes('>')) return null;
    // Allow passing a bare preset name like "MidnightVelvet"
    for (const [key, preset] of Object.entries(FABRIC_PRESETS)) {
      if (normalizeToken(key) === normalizeToken(trimmed)) {
        return { ...preset };
      }
    }
    try {
      obj = JSON.parse(trimmed);
    } catch (_) {
      return null;
    }
  } else if (profileInput && typeof profileInput === 'object') {
    obj = profileInput;
  }
  if (!obj || typeof obj !== 'object' || Array.isArray(obj)) return null;

  let presetId = 'Custom';
  let base = FABRIC_PRESETS.HonorAcademy;
  const rawPreset = typeof obj.presetId === 'string' ? obj.presetId : (typeof obj.fabricPresetId === 'string' ? obj.fabricPresetId : '');
  const normPreset = normalizeToken(rawPreset);
  if (normPreset === 'custom') {
    presetId = 'Custom';
  } else {
    for (const [key, preset] of Object.entries(FABRIC_PRESETS)) {
      if (normalizeToken(key) === normPreset) {
        presetId = key;
        base = preset;
        break;
      }
    }
    if (!rawPreset) {
      presetId = 'HonorAcademy';
      base = FABRIC_PRESETS.HonorAcademy;
    }
  }

  const safe01 = (v, def) => {
    const n = typeof v === 'number' ? v : Number(v);
    return Number.isFinite(n) ? THREE.MathUtils.clamp(n, 0.0, 1.0) : def;
  };

  return {
    presetId,
    weaveMode: obj.weaveMode !== undefined ? normalizeWeaveMode(obj.weaveMode) : base.weaveMode,
    primaryTintHex: obj.primaryTintHex !== undefined ? normalizeHexColor(obj.primaryTintHex, base.primaryTintHex) : base.primaryTintHex,
    accentTintHex: obj.accentTintHex !== undefined ? normalizeHexColor(obj.accentTintHex, base.accentTintHex) : base.accentTintHex,
    roughness01: obj.roughness01 !== undefined ? safe01(obj.roughness01, base.roughness01) : base.roughness01,
    sheen01: obj.sheen01 !== undefined ? safe01(obj.sheen01, base.sheen01) : base.sheen01,
    metallicTrim01: obj.metallicTrim01 !== undefined ? safe01(obj.metallicTrim01, base.metallicTrim01) : base.metallicTrim01,
  };
}

/**
 * Generates and caches a compact 64x64 procedural tileable micro-weave bump DataTexture once per weave mode.
 * Protected from disposal by `userData.isSharedWardrobeWeaveTexture = true`.
 * @param {'CottonTwill'|'CozyKnit'|'SilkSatin'|'VelvetSheen'} weaveMode
 * @returns {THREE.DataTexture|null}
 */
function getProceduralWeaveBumpTexture(weaveMode) {
  if (!weaveMode || weaveMode === 'Smooth') return null;
  if (_weaveTextureCache[weaveMode]) return _weaveTextureCache[weaveMode];

  const size = 64;
  const data = new Uint8Array(size * size * 4);
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const u = (x / size) * Math.PI * 2.0;
      const v = (y / size) * Math.PI * 2.0;
      let h = 0.5;
      if (weaveMode === 'CottonTwill') {
        const diag = Math.sin((u + v) * 4.0) * 0.5 + 0.5;
        const warp = Math.sin(u * 8.0) * 0.25 + 0.5;
        h = 0.30 + 0.50 * diag + 0.20 * warp;
      } else if (weaveMode === 'CozyKnit') {
        const rib = Math.cos(u * 6.0) * 0.5 + 0.5;
        const vStitch = Math.sin(v * 6.0 + Math.abs(Math.sin(u * 3.0)) * 2.1) * 0.5 + 0.5;
        h = 0.18 + 0.48 * rib + 0.34 * vStitch;
      } else if (weaveMode === 'SilkSatin') {
        const fine = Math.sin(v * 12.0) * 0.35 + Math.cos(u * 4.0) * 0.15;
        h = 0.50 + 0.22 * fine;
      } else if (weaveMode === 'VelvetSheen') {
        const nap = Math.sin(u * 10.0 + Math.cos(v * 7.0)) * Math.cos(v * 9.0);
        h = 0.50 + 0.28 * nap;
      }
      const byteVal = Math.round(THREE.MathUtils.clamp(h, 0.0, 1.0) * 255);
      const idx = (y * size + x) * 4;
      data[idx] = byteVal;
      data[idx + 1] = byteVal;
      data[idx + 2] = byteVal;
      data[idx + 3] = 255;
    }
  }
  const tex = new THREE.DataTexture(data, size, size, THREE.RGBAFormat);
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(10, 10);
  tex.minFilter = THREE.LinearFilter;
  tex.magFilter = THREE.LinearFilter;
  tex.generateMipmaps = false;
  tex.userData = { isSharedWardrobeWeaveTexture: true, weaveMode };
  tex.needsUpdate = true;
  _weaveTextureCache[weaveMode] = tex;
  return tex;
}

function captureFabricBaseSnapshotIfMissing(mat) {
  if (!mat) return null;
  if (!mat.userData) mat.userData = {};
  if (mat.userData._fabricBaseSnapshot) return mat.userData._fabricBaseSnapshot;
  const snap = {
    color: mat.color && typeof mat.color.clone === 'function' ? mat.color.clone() : null,
    shadeColorFactor: mat.shadeColorFactor && typeof mat.shadeColorFactor.clone === 'function' ? mat.shadeColorFactor.clone() : null,
    parametricRimColorFactor: mat.parametricRimColorFactor && typeof mat.parametricRimColorFactor.clone === 'function'
      ? mat.parametricRimColorFactor.clone()
      : null,
    parametricRimLiftFactor: mat.parametricRimLiftFactor,
    roughness: mat.roughness,
    metalness: mat.metalness,
    sheen: mat.sheen,
    sheenRoughness: mat.sheenRoughness,
    sheenColor: mat.sheenColor && typeof mat.sheenColor.clone === 'function' ? mat.sheenColor.clone() : null,
    emissive: mat.emissive && typeof mat.emissive.clone === 'function' ? mat.emissive.clone() : null,
    emissiveIntensity: mat.emissiveIntensity,
    bumpMap: mat.bumpMap || null,
    bumpScale: mat.bumpScale,
  };
  mat.userData._fabricBaseSnapshot = snap;
  return snap;
}

function restoreMaterialFromSnapshot(mat) {
  const snap = mat && mat.userData ? mat.userData._fabricBaseSnapshot : null;
  if (!mat || !snap) return;
  const prevBump = mat.bumpMap || null;
  if (snap.color && mat.color) mat.color.copy(snap.color);
  // Restore live Work-Period shade factor on MToon so switching Morning/Sunset/Night is never clobbered
  if (mat.userData) delete mat.userData._wardrobeShadeColorFactor;
  const baseShade = (mat.userData && mat.userData._workPeriodShadeColorFactor) || snap.shadeColorFactor;
  if (baseShade && mat.shadeColorFactor) mat.shadeColorFactor.copy(baseShade);
  if (snap.parametricRimColorFactor && mat.parametricRimColorFactor) {
    mat.parametricRimColorFactor.copy(snap.parametricRimColorFactor);
  }
  if (snap.parametricRimLiftFactor !== undefined && mat.parametricRimLiftFactor !== undefined) {
    mat.parametricRimLiftFactor = snap.parametricRimLiftFactor;
  }
  if (snap.roughness !== undefined && mat.roughness !== undefined) mat.roughness = snap.roughness;
  if (snap.metalness !== undefined && mat.metalness !== undefined) mat.metalness = snap.metalness;
  if (snap.sheen !== undefined && mat.sheen !== undefined) mat.sheen = snap.sheen;
  if (snap.sheenRoughness !== undefined && mat.sheenRoughness !== undefined) mat.sheenRoughness = snap.sheenRoughness;
  if (snap.sheenColor && mat.sheenColor) mat.sheenColor.copy(snap.sheenColor);
  if (snap.emissive && mat.emissive) mat.emissive.copy(snap.emissive);
  if (snap.emissiveIntensity !== undefined && mat.emissiveIntensity !== undefined) {
    mat.emissiveIntensity = snap.emissiveIntensity;
  }
  if (mat.bumpMap !== undefined) mat.bumpMap = snap.bumpMap;
  if (snap.bumpScale !== undefined && mat.bumpScale !== undefined) mat.bumpScale = snap.bumpScale;
  if (!mat.isMToonMaterial && Boolean(prevBump) !== Boolean(mat.bumpMap)) {
    mat.needsUpdate = true;
  }
}

function applyFabricProfileToMaterial(mat, profile, isSevereThermal) {
  if (!mat || mat.isOutline) return 'Protected';
  const role = classifyWardrobeMaterialSlot(mat.name || '');
  if (role === 'Protected') return 'Protected';

  const snap = captureFabricBaseSnapshotIfMissing(mat);
  if (isNeutralFabricProfile(profile)) {
    restoreMaterialFromSnapshot(mat);
    return role;
  }

  _tmpColorA.set(profile.primaryTintHex);
  _tmpColorB.set(profile.accentTintHex);

  let roleTint = _tmpColorA;
  if (role === 'AccentFabric') {
    roleTint = _tmpColorB;
  } else if (role === 'MetallicTrim') {
    _tmpColorC.setHex(0xffffff).lerp(_tmpColorB, 0.55);
    roleTint = _tmpColorC;
  } else if (role === 'SheerFabric') {
    // Parity with Unity LiveFabricStudioController.cs:423 (SheerFabric blends toward accentTint)
    _tmpColorC.setHex(0xffffff).lerp(_tmpColorB, 0.72);
    roleTint = _tmpColorC;
  }

  const effectiveSheen = isSevereThermal ? 0.0 : profile.sheen01;
  const weaveMode = isSevereThermal ? 'Smooth' : profile.weaveMode;

  if (mat.isMToonMaterial) {
    if (snap.color && mat.color) {
      mat.color.copy(snap.color).multiply(roleTint);
    }
    const baseShade = (mat.userData && mat.userData._workPeriodShadeColorFactor) || snap.shadeColorFactor;
    if (baseShade && mat.shadeColorFactor) {
      mat.shadeColorFactor.copy(baseShade).multiply(roleTint).multiplyScalar(0.84);
      if (!mat.userData) mat.userData = {};
      mat.userData._wardrobeShadeColorFactor = mat.shadeColorFactor.clone();
    }
    if (snap.parametricRimColorFactor && mat.parametricRimColorFactor) {
      mat.parametricRimColorFactor.copy(snap.parametricRimColorFactor);
      if (effectiveSheen > 0.05) {
        mat.parametricRimColorFactor.lerp(roleTint, THREE.MathUtils.clamp(effectiveSheen * 0.45, 0.0, 0.45));
      }
    }
    if (mat.parametricRimLiftFactor !== undefined && snap.parametricRimLiftFactor !== undefined) {
      mat.parametricRimLiftFactor = THREE.MathUtils.clamp(
        snap.parametricRimLiftFactor + effectiveSheen * 0.06,
        0.0,
        0.18
      );
    }
    return role;
  }

  if (mat.isMeshPhysicalMaterial || mat.isMeshStandardMaterial) {
    const prevBump = mat.bumpMap || null;
    if (snap.color && mat.color) {
      mat.color.copy(snap.color).multiply(roleTint);
    }
    // Proportional ACES cloth-bounce emission scaling so tinted garments never glow untinted white
    if (snap.emissive && mat.emissive) {
      mat.emissive.copy(snap.emissive).multiply(roleTint);
    }
    if (snap.emissiveIntensity !== undefined && mat.emissiveIntensity !== undefined) {
      mat.emissiveIntensity = snap.emissiveIntensity;
    }

    if (role === 'MetallicTrim') {
      if (mat.roughness !== undefined) {
        mat.roughness = THREE.MathUtils.clamp(THREE.MathUtils.lerp(0.34, 0.14, profile.metallicTrim01), 0.12, 0.45);
      }
      if (mat.metalness !== undefined) {
        const baseMetal = snap.metalness !== undefined ? snap.metalness : 0.4;
        mat.metalness = THREE.MathUtils.clamp(Math.max(baseMetal, 0.35 + profile.metallicTrim01 * 0.60), 0.0, 0.96);
      }
    } else {
      let weaveRoughOffset = 0.0;
      if (weaveMode === 'CozyKnit') weaveRoughOffset = 0.08;
      else if (weaveMode === 'SilkSatin') weaveRoughOffset = -0.14;
      else if (weaveMode === 'VelvetSheen') weaveRoughOffset = 0.05;
      if (mat.roughness !== undefined) {
        mat.roughness = THREE.MathUtils.clamp(profile.roughness01 + weaveRoughOffset, 0.18, 0.96);
      }
      if (mat.metalness !== undefined) {
        mat.metalness = THREE.MathUtils.clamp(profile.metallicTrim01 * 0.12, 0.0, 0.15);
      }
    }

    if (mat.isMeshPhysicalMaterial) {
      if (mat.sheen !== undefined) {
        mat.sheen = role === 'MetallicTrim' ? 0.0 : THREE.MathUtils.clamp(effectiveSheen, 0.0, 1.0);
      }
      if (mat.sheenRoughness !== undefined) {
        const sr = weaveMode === 'VelvetSheen' ? 0.34 : (weaveMode === 'SilkSatin' ? 0.26 : 0.56);
        mat.sheenRoughness = sr;
      }
      if (mat.sheenColor) {
        mat.sheenColor.copy(roleTint).lerp(new THREE.Color(0xffffff), 0.35);
      }
    }

    if (mat.bumpMap !== undefined) {
      if (weaveMode !== 'Smooth' && role !== 'MetallicTrim' && !snap.bumpMap) {
        mat.bumpMap = getProceduralWeaveBumpTexture(weaveMode);
        mat.bumpScale = weaveMode === 'CozyKnit' ? 0.012 : (weaveMode === 'CottonTwill' ? 0.008 : 0.005);
      } else {
        mat.bumpMap = snap.bumpMap;
        if (snap.bumpScale !== undefined) mat.bumpScale = snap.bumpScale;
      }
    }
    if (Boolean(prevBump) !== Boolean(mat.bumpMap)) {
      mat.needsUpdate = true;
    }
  }

  return role;
}

/**
 * Re-applies the active Live Fabric Studio profile across the current avatar root and all mounted modular layers.
 */
export function applyActiveFabricStudioProfile() {
  const root = viewerState.currentModelRoot;
  const isSevere = viewerState.performanceTier === 'severe';
  const visited = new Set();

  if (root && typeof root.traverse === 'function') {
    root.traverse((obj) => {
      if (!obj || (!obj.isMesh && !obj.isSkinnedMesh) || !obj.material) return;
      if (isModularWardrobeLayerObject(obj)) return;
      const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
      for (const m of mats) {
        if (!m || visited.has(m)) continue;
        visited.add(m);
        applyFabricProfileToMaterial(m, _activeProfile, isSevere);
      }
    });
  }

  if (_boundActiveSlots) {
    for (const slot of VALID_LAYER_SLOTS) {
      const inst = _boundActiveSlots[slot];
      if (!inst || !inst.rootObject) continue;
      inst.rootObject.traverse((obj) => {
        if (!obj || (!obj.isMesh && !obj.isSkinnedMesh) || !obj.material) return;
        obj.castShadow = viewerState.propShadows !== false;
        const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
        for (const m of mats) {
          if (!m || visited.has(m)) continue;
          visited.add(m);
          applyFabricProfileToMaterial(m, _activeProfile, isSevere);
        }
      });
    }
  }
}

/**
 * Sets and applies a Live Fabric Studio profile from a JSON string, preset ID, or object.
 * @param {string|object} profileJson
 * @returns {boolean}
 */
export function setFabricStudioProfile(profileJson) {
  const clean = sanitizeFabricStudioProfile(profileJson);
  if (!clean) return false;
  Object.assign(_activeProfile, clean);
  applyActiveFabricStudioProfile();
  return true;
}

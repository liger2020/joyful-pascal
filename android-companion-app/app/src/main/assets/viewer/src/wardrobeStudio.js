/**
 * Layered Modular glTF Wardrobe 2.0, Live Fabric Studio (AnimeToon + SemiRealisticPBR),
 * and Analytical Seated Desk/Chair VRMSpringBoneCollider Capsules for Android Three.js viewer.
 * @module wardrobeStudio
 */
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import {
  VRMSpringBoneCollider,
  VRMSpringBoneColliderShapeCapsule,
} from '@pixiv/three-vrm';
import { DRACOLoader } from '../lib/DRACOLoader.js';
import { KTX2Loader } from '../lib/KTX2Loader.js';
import { viewerState, boneMap, boneWorldQuats } from './state.js';
import { sceneContext } from './scene.js';

export const LAYER_ROOT_PREFIX = 'MiyukiModularLayer_';
export const CUSTOM_ACCESSORY_URL_PREFIX = 'https://appassets.androidplatform.net/custom-accessories/';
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

export const BUILT_IN_ACCESSORIES = {
  ScholarGlasses: { id: 'ScholarGlasses', slot: 'Eyewear', bone: 'head', hideInAsmr: false },
  StarlightVisor: { id: 'StarlightVisor', slot: 'Eyewear', bone: 'head', hideInAsmr: true },
  VelvetRibbonBow: { id: 'VelvetRibbonBow', slot: 'Headwear', bone: 'head', hideInAsmr: false },
  WinterBeret: { id: 'WinterBeret', slot: 'Headwear', bone: 'head', hideInAsmr: true },
  SilkScarf: { id: 'SilkScarf', slot: 'Neckwear', bone: 'neck', hideInAsmr: true },
  CrystalChoker: { id: 'CrystalChoker', slot: 'Neckwear', bone: 'neck', hideInAsmr: false },
  FrostCapelet: { id: 'FrostCapelet', slot: 'Shoulders', bone: 'upperChest', hideInAsmr: true },
};

const SEATED_ACTIVITIES = new Set([
  'SeatedIdle',
  'WorkingFocus',
  'SippingTea',
  'ChatListening',
  'AsmrHeadRest',
]);

const SEATED_CLIPS = new Set([
  'Seated_Idle_Breathe',
  'Seated_Typing_CAD',
  'Seated_Sip_Tea',
  'Seated_Chat_Listen',
  'Desk_HeadRest_ASMR_Loop',
]);

const STANDING_GESTURES = new Set([
  'Wave',
  'Peace',
  'Bow',
  'HeartBow',
]);

const HEX_COLOR_RE = /^#[0-9A-Fa-f]{6}$/;
const SAFE_CUSTOM_ACCESSORY_FILE_RE = /^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.glb$/i;
const SAFE_CACHE_QUERY_RE = /^\?t=\d{1,20}$/;

const _weaveTextureCache = {};
let _sharedAccessoryGltfLoader = null;
let _sharedAccessoryDraco = null;
let _sharedAccessoryKtx2 = null;

const _activeProfile = { ...FABRIC_PRESETS.HonorAcademy };
const _slotBindings = {
  Eyewear: null,
  Headwear: null,
  Neckwear: null,
  Shoulders: null,
};
const _activeSlots = {
  Eyewear: null,
  Headwear: null,
  Neckwear: null,
  Shoulders: null,
};
const _slotLoadGenerations = {
  Eyewear: 0,
  Headwear: 0,
  Neckwear: 0,
  Shoulders: 0,
};
let _resetGeneration = 0;
let _disposeCount = 0;

// Analytical seated Desk & Chair SpringBone colliders (Capsules ONLY — never Plane!)
let _stageCollidersRoot = null;
let _deskCollider = null;
let _chairColliders = [];
let _allStageColliders = [];
let _attachedVrmForColliders = null;
let _attachedDeskGroupObj = null;
let _attachedChairGroupObj = null;
let _attachedDeskJointCount = 0;
let _attachedChairJointCount = 0;
let _collidersCurrentlyEngaged = false;
let _deskChairCollidersEnabled = true;

const _tmpColorA = new THREE.Color();
const _tmpColorB = new THREE.Color();
const _tmpColorC = new THREE.Color();
const _tmpBox = new THREE.Box3();
const _tmpSize = new THREE.Vector3();
const _tmpCenter = new THREE.Vector3();

function normalizeToken(raw) {
  return String(raw || '').trim().replace(/[\s_-]+/g, '').toLowerCase();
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
  let cur = obj;
  while (cur) {
    if (cur.userData && cur.userData.isModularWardrobeLayer) return true;
    if (typeof cur.name === 'string' && cur.name.startsWith(LAYER_ROOT_PREFIX)) return true;
    cur = cur.parent;
  }
  return false;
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
 * Normalizes a modular slot token to one of the 4 canonical slot names or null.
 * @param {string} rawSlot
 * @returns {'Eyewear'|'Headwear'|'Neckwear'|'Shoulders'|null}
 */
export function normalizeLayerSlot(rawSlot) {
  const norm = normalizeToken(rawSlot);
  if (norm === 'eyewear' || norm === 'glasses' || norm === 'visor') return 'Eyewear';
  if (norm === 'headwear' || norm === 'hat' || norm === 'hairaccessory' || norm === 'bow' || norm === 'beret') return 'Headwear';
  if (norm === 'neckwear' || norm === 'neck' || norm === 'scarf' || norm === 'choker') return 'Neckwear';
  if (norm === 'shoulders' || norm === 'shoulder' || norm === 'capelet' || norm === 'cape') return 'Shoulders';
  return null;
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
 * Normalizes a built-in accessory ID (or `'None'`).
 * @param {string} rawId
 * @returns {string|null}
 */
export function normalizeBuiltInAccessoryId(rawId) {
  const norm = normalizeToken(rawId);
  if (!norm || norm === 'none' || norm === 'clear' || norm === 'off') return 'None';
  for (const id of Object.keys(BUILT_IN_ACCESSORIES)) {
    if (normalizeToken(id) === norm) return id;
  }
  return null;
}

/**
 * Strictly validates custom modular `.glb` URLs served via Android WebViewAssetLoader
 * (`/custom-accessories/`), rejecting traversal, query abuse, XSS schemes, and external hosts.
 * Permits local same-origin `/__test_*.glb` paths exclusively when running on `127.0.0.1` in automated V8 tests.
 * @param {string} url
 * @returns {boolean}
 */
export function isValidModularAccessoryUrl(url) {
  if (typeof url !== 'string' || url.length === 0 || url.length > 512) return false;
  if (url.includes('..') || url.includes('#') || url.includes('\\') || url.includes('%')) return false;
  if (/[\s\u0000-\u001f\u007f]/.test(url)) return false;

  if (url.startsWith(CUSTOM_ACCESSORY_URL_PREFIX)) {
    const remainder = url.slice(CUSTOM_ACCESSORY_URL_PREFIX.length);
    const qIdx = remainder.indexOf('?');
    let filePart = remainder;
    if (qIdx >= 0) {
      const query = remainder.slice(qIdx);
      if (!SAFE_CACHE_QUERY_RE.test(query)) return false;
      filePart = remainder.slice(0, qIdx);
    }
    return filePart.length > 0 && !filePart.includes('/') && SAFE_CUSTOM_ACCESSORY_FILE_RE.test(filePart);
  }

  // Allow relative test route strictly on headless 127.0.0.1 test server
  if (
    typeof window !== 'undefined' &&
    window.location &&
    window.location.hostname === '127.0.0.1' &&
    url.startsWith('/__test_') &&
    url.endsWith('.glb')
  ) {
    const filePart = url.slice('/__test_'.length);
    return filePart.length > 0 && !filePart.includes('/') && !filePart.includes('?') && SAFE_CUSTOM_ACCESSORY_FILE_RE.test(filePart);
  }

  return false;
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

  for (const slot of VALID_LAYER_SLOTS) {
    const inst = _activeSlots[slot];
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

// ---------------------------------------------------------------------------
// 7 Zero-Binary Procedural Modular Accessories + Validated Runtime .glb Loader
// ---------------------------------------------------------------------------

function markSubtreeAsModularLayer(rootObj) {
  if (!rootObj || typeof rootObj.traverse !== 'function') return;
  rootObj.traverse((node) => {
    if (!node) return;
    if (!node.userData) node.userData = {};
    node.userData.isModularWardrobeLayer = true;
    node.frustumCulled = false;
  });
}

function makeLayerMat(name, colorHex, opts = {}) {
  const mat = new THREE.MeshPhysicalMaterial({
    name: `${LAYER_ROOT_PREFIX}${name}`,
    color: new THREE.Color(colorHex),
    roughness: opts.roughness !== undefined ? opts.roughness : 0.55,
    metalness: opts.metalness !== undefined ? opts.metalness : 0.05,
    sheen: opts.sheen !== undefined ? opts.sheen : 0.25,
    sheenRoughness: 0.5,
    sheenColor: new THREE.Color(0xffffff),
    transparent: Boolean(opts.transparent),
    opacity: opts.opacity !== undefined ? opts.opacity : 1.0,
    depthWrite: opts.transparent ? false : true,
    side: opts.doubleSided ? THREE.DoubleSide : THREE.FrontSide,
    emissive: new THREE.Color(opts.emissiveHex || 0x000000),
    emissiveIntensity: opts.emissiveIntensity || 0.0,
    envMapIntensity: 0.95,
  });
  return mat;
}

function addPart(parent, geo, mat, pos = [0, 0, 0], rot = [0, 0, 0], scale = [1, 1, 1]) {
  const mesh = new THREE.Mesh(geo, mat);
  mesh.position.set(pos[0], pos[1], pos[2]);
  mesh.rotation.set(rot[0], rot[1], rot[2]);
  mesh.scale.set(scale[0], scale[1], scale[2]);
  mesh.castShadow = viewerState.propShadows !== false;
  mesh.receiveShadow = true;
  parent.add(mesh);
  return mesh;
}

function buildBuiltInProceduralAccessory(accessoryId) {
  const g = new THREE.Group();
  g.name = `${LAYER_ROOT_PREFIX}BuiltIn_${accessoryId}`;

  if (accessoryId === 'ScholarGlasses') {
    // Head-local calibrated (0, +0.026, +0.123) facing +Z
    const frameMat = makeLayerMat('Glasses_Frame_Metal', 0x3b4863, { roughness: 0.24, metalness: 0.84, sheen: 0.0 });
    const lensMat = makeLayerMat('Glasses_Lens', 0xdbf0ff, {
      roughness: 0.06,
      metalness: 0.0,
      sheen: 0.0,
      transparent: true,
      opacity: 0.24,
    });
    const baseY = 0.026;
    const baseZ = 0.123;
    for (const side of [-1, 1]) {
      addPart(g, new THREE.TorusGeometry(0.024, 0.0028, 10, 22), frameMat, [side * 0.032, baseY, baseZ]);
      addPart(g, new THREE.CircleGeometry(0.0225, 18), lensMat, [side * 0.032, baseY, baseZ]);
      addPart(g, new THREE.BoxGeometry(0.0032, 0.0036, 0.118), frameMat, [side * 0.058, baseY + 0.002, baseZ - 0.058]);
    }
    addPart(g, new THREE.BoxGeometry(0.018, 0.0032, 0.0032), frameMat, [0, baseY + 0.003, baseZ + 0.002]);
  } else if (accessoryId === 'StarlightVisor') {
    const bandMat = makeLayerMat('Visor_Frame_Metal', 0x26324a, { roughness: 0.22, metalness: 0.85, sheen: 0.0 });
    const glassMat = makeLayerMat('Visor_Lens', 0x67e8f9, {
      roughness: 0.08,
      metalness: 0.05,
      sheen: 0.0,
      transparent: true,
      opacity: 0.34,
      emissiveHex: 0x38bdf8,
      emissiveIntensity: 0.32,
      doubleSided: true,
    });
    const baseY = 0.029;
    const baseZ = 0.128;
    addPart(
      g,
      new THREE.CylinderGeometry(0.088, 0.088, 0.036, 20, 1, true, -Math.PI * 0.34, Math.PI * 0.68),
      glassMat,
      [0, baseY, baseZ - 0.072]
    );
    addPart(g, new THREE.BoxGeometry(0.128, 0.007, 0.009), bandMat, [0, baseY + 0.020, baseZ - 0.002]);
    for (const side of [-1, 1]) {
      addPart(g, new THREE.BoxGeometry(0.008, 0.012, 0.115), bandMat, [side * 0.068, baseY + 0.004, baseZ - 0.056]);
    }
  } else if (accessoryId === 'VelvetRibbonBow') {
    const ribbonMat = makeLayerMat('VelvetRibbonBow_Fabric', 0x8b2f5a, { roughness: 0.78, metalness: 0.0, sheen: 0.72 });
    const pinMat = makeLayerMat('VelvetRibbonBow_Brooch_Metal', 0xe6c77c, { roughness: 0.22, metalness: 0.86, sheen: 0.0 });
    const bow = new THREE.Group();
    bow.position.set(0.112, 0.185, 0.042);
    bow.rotation.set(0.14, 0.42, -0.49);
    g.add(bow);
    addPart(bow, new THREE.SphereGeometry(0.016, 12, 10), pinMat, [0, 0, 0.004], [0, 0, 0], [1.1, 0.9, 0.7]);
    for (const side of [-1, 1]) {
      addPart(bow, new THREE.ConeGeometry(0.032, 0.072, 12), ribbonMat, [side * 0.038, 0.008, 0], [0, 0, side * Math.PI * 0.44], [1.0, 1.0, 0.48]);
      addPart(bow, new THREE.BoxGeometry(0.020, 0.066, 0.005), ribbonMat, [side * 0.018, -0.042, -0.004], [0, 0, -side * 0.26]);
    }
  } else if (accessoryId === 'WinterBeret') {
    const beretMat = makeLayerMat('WinterBeret_Fabric', 0x45527a, { roughness: 0.88, metalness: 0.0, sheen: 0.35 });
    const bandMat = makeLayerMat('WinterBeret_Band_Fabric', 0x2a324d, { roughness: 0.82, metalness: 0.0, sheen: 0.25 });
    const beret = new THREE.Group();
    beret.position.set(-0.018, 0.194, -0.012);
    beret.rotation.set(-0.14, 0.0, 0.26);
    g.add(beret);
    addPart(beret, new THREE.SphereGeometry(0.118, 22, 14), beretMat, [0, 0.018, 0], [0, 0, 0], [1.14, 0.44, 1.12]);
    addPart(beret, new THREE.TorusGeometry(0.095, 0.011, 10, 24), bandMat, [0, -0.016, 0], [Math.PI * 0.5, 0, 0]);
    addPart(beret, new THREE.CylinderGeometry(0.005, 0.007, 0.022, 8), bandMat, [0, 0.068, 0], [0, 0, 0.12]);
  } else if (accessoryId === 'SilkScarf') {
    const scarfMat = makeLayerMat('SilkScarf_Fabric', 0xc94f7c, { roughness: 0.38, metalness: 0.0, sheen: 0.65 });
    const trimMat = makeLayerMat('SilkScarf_Trim_Metal', 0xf3d48c, { roughness: 0.28, metalness: 0.78, sheen: 0.0 });
    addPart(g, new THREE.TorusGeometry(0.072, 0.022, 12, 24), scarfMat, [0, 0.014, 0.008], [Math.PI * 0.5 + 0.12, 0, 0], [1.05, 1.0, 0.92]);
    addPart(g, new THREE.SphereGeometry(0.024, 12, 10), scarfMat, [0.016, -0.006, 0.082], [0, 0, 0], [1.15, 0.9, 0.8]);
    addPart(g, new THREE.BoxGeometry(0.044, 0.148, 0.014), scarfMat, [0.028, -0.086, 0.116], [-0.22, 0.08, -0.06]);
    addPart(g, new THREE.BoxGeometry(0.038, 0.118, 0.012), scarfMat, [-0.018, -0.070, 0.112], [-0.20, -0.10, 0.08]);
    addPart(g, new THREE.BoxGeometry(0.046, 0.008, 0.016), trimMat, [0.032, -0.156, 0.130], [-0.22, 0.08, -0.06]);
  } else if (accessoryId === 'CrystalChoker') {
    const bandMat = makeLayerMat('CrystalChoker_Fabric', 0x222940, { roughness: 0.74, metalness: 0.05, sheen: 0.40 });
    const gemMat = makeLayerMat('CrystalChoker_Crystal_Metal', 0x7dd3fc, {
      roughness: 0.12,
      metalness: 0.68,
      sheen: 0.0,
      emissiveHex: 0x38bdf8,
      emissiveIntensity: 0.22,
    });
    addPart(g, new THREE.TorusGeometry(0.056, 0.007, 10, 24), bandMat, [0, 0.032, 0.004], [Math.PI * 0.5, 0, 0]);
    addPart(g, new THREE.OctahedronGeometry(0.013, 0), gemMat, [0, 0.022, 0.062], [0, Math.PI * 0.25, 0], [0.85, 1.25, 0.65]);
  } else if (accessoryId === 'FrostCapelet') {
    // Parity with Unity ModularWardrobeLayerManager.cs:628-633 (mantle Y=+0.034, h=0.185, clasp Y=+0.090)
    const capeMat = makeLayerMat('FrostCapelet_Sheer', 0xdbeafe, {
      roughness: 0.42,
      metalness: 0.0,
      sheen: 0.68,
      doubleSided: true,
    });
    const claspMat = makeLayerMat('FrostCapelet_Brooch_Metal', 0x93c5fd, { roughness: 0.20, metalness: 0.85, sheen: 0.0 });
    addPart(
      g,
      new THREE.CylinderGeometry(0.118, 0.215, 0.185, 24, 1, true, Math.PI * 0.18, Math.PI * 1.64),
      capeMat,
      [0, 0.034, -0.006]
    );
    addPart(g, new THREE.OctahedronGeometry(0.017, 0), claspMat, [0, 0.090, 0.114], [0, 0, 0], [1.1, 1.1, 0.55]);
  }

  markSubtreeAsModularLayer(g);
  return g;
}

function getSharedAccessoryLoader() {
  if (_sharedAccessoryGltfLoader) return _sharedAccessoryGltfLoader;
  const loader = new GLTFLoader();
  const { renderer } = sceneContext;
  if (renderer && renderer.isWebGLRenderer && typeof window !== 'undefined' && window.location) {
    try {
      const libBase = new URL('./lib/', window.location.href).href;
      _sharedAccessoryDraco = new DRACOLoader();
      _sharedAccessoryDraco.setDecoderPath(libBase);
      _sharedAccessoryDraco.setWorkerLimit(1);
      loader.setDRACOLoader(_sharedAccessoryDraco);

      _sharedAccessoryKtx2 = new KTX2Loader();
      _sharedAccessoryKtx2.setTranscoderPath(libBase);
      _sharedAccessoryKtx2.setWorkerLimit(1);
      _sharedAccessoryKtx2.detectSupport(renderer);
      loader.setKTX2Loader(_sharedAccessoryKtx2);
    } catch (_) {
      // Headless mock renderer without WebGL context safely uses bare GLTFLoader
    }
  }
  _sharedAccessoryGltfLoader = loader;
  return loader;
}

function getDefaultSlotBone(slot) {
  if (slot === 'Neckwear') return 'neck';
  if (slot === 'Shoulders') return 'upperChest';
  return 'head';
}

function getDefaultSlotTargetExtent(slot) {
  if (slot === 'Eyewear') return 0.175;
  if (slot === 'Headwear') return 0.245;
  if (slot === 'Neckwear') return 0.220;
  return 0.380;
}

function getDefaultSlotOffset(slot, isFallbackRoot) {
  if (isFallbackRoot) {
    if (slot === 'Eyewear') return [0, 1.463, 0.123];
    if (slot === 'Headwear') return [0, 1.625, 0.0];
    if (slot === 'Neckwear') return [0, 1.370, 0.010];
    return [0, 1.320, -0.006];
  }
  if (slot === 'Eyewear') return [0, 0.026, 0.123];
  if (slot === 'Headwear') return [0, 0.185, 0.0];
  if (slot === 'Neckwear') return [0, 0.014, 0.008];
  return [0, 0.082, -0.006];
}

function attachWrapperToBone(wrapper, boneName) {
  const bone = boneMap[boneName];
  if (bone && typeof bone.add === 'function') {
    const restWorldQ = boneWorldQuats[boneName];
    if (restWorldQ) {
      // Align wrapper axes strictly to character world space (+X left, +Y up, +Z forward) across VRM 0.x & 1.0
      wrapper.quaternion.copy(restWorldQ).invert();
    } else {
      wrapper.quaternion.identity();
    }
    bone.add(wrapper);
    return false;
  }
  if (viewerState.currentModelRoot && typeof viewerState.currentModelRoot.add === 'function') {
    wrapper.quaternion.identity();
    if (viewerState.currentVRM && viewerState.currentVRM.meta && viewerState.currentVRM.meta.metaVersion === '0') {
      wrapper.rotation.y = Math.PI;
    }
    viewerState.currentModelRoot.add(wrapper);
    return true;
  }
  return true;
}

function disposeObjectSubtreeResources(rootObj) {
  if (!rootObj) return;
  if (rootObj.parent) {
    rootObj.parent.remove(rootObj);
  }
  const geometries = new Set();
  const materials = new Set();
  const textures = new Set();

  rootObj.traverse((node) => {
    if (!node) return;
    if (node.geometry) geometries.add(node.geometry);
    if (node.material) {
      const mats = Array.isArray(node.material) ? node.material : [node.material];
      for (const m of mats) {
        if (!m) continue;
        materials.add(m);
        for (const prop of Object.keys(m)) {
          if (prop === 'envMap') {
            m.envMap = null;
            continue;
          }
          const val = m[prop];
          if (val && val.isTexture) {
            if (isSharedWardrobeTexture(val)) {
              m[prop] = null;
            } else {
              textures.add(val);
            }
          }
        }
      }
    }
  });

  for (const tex of textures) {
    if (typeof tex.dispose === 'function') tex.dispose();
  }
  for (const mat of materials) {
    if (typeof mat.dispose === 'function') mat.dispose();
  }
  for (const geo of geometries) {
    if (typeof geo.dispose === 'function') geo.dispose();
  }
  _disposeCount++;
}

function disposeSlotInstance(slot) {
  const inst = _activeSlots[slot];
  if (!inst) return;
  _activeSlots[slot] = null;
  disposeObjectSubtreeResources(inst.rootObject);
}

function isAsmrObstructionActive() {
  const isGroupActive = Boolean(viewerState.groupDance && viewerState.groupDance.isActive);
  if (isGroupActive) return false;
  return (
    (viewerState.hasExplicitActivity && viewerState.currentActivity === 'AsmrHeadRest') ||
    viewerState.currentActionName === 'Desk_HeadRest_ASMR_Loop'
  );
}

/**
 * Updates visibility of mounted modular layers for Option 1 Visible-Hands ASMR clearances.
 */
export function refreshModularLayerVisibility() {
  const isAsmr = isAsmrObstructionActive();
  for (const slot of VALID_LAYER_SLOTS) {
    const inst = _activeSlots[slot];
    if (!inst || !inst.rootObject) continue;
    inst.rootObject.visible = !(isAsmr && inst.hideInAsmr);
  }
}

function mountBuiltInAccessoryNow(slot, builtInId) {
  disposeSlotInstance(slot);
  const spec = BUILT_IN_ACCESSORIES[builtInId];
  if (!spec || spec.slot !== slot) return false;
  if (!viewerState.currentModelRoot) return true; // Keep binding queued for avatar load

  const wrapper = new THREE.Group();
  wrapper.name = `${LAYER_ROOT_PREFIX}${slot}_${builtInId}`;
  const isFallbackRoot = attachWrapperToBone(wrapper, spec.bone);
  const body = buildBuiltInProceduralAccessory(builtInId);
  if (isFallbackRoot) {
    const off = getDefaultSlotOffset(slot, true);
    const localOff = getDefaultSlotOffset(slot, false);
    body.position.set(off[0] - localOff[0], off[1] - localOff[1], off[2] - localOff[2]);
  }
  wrapper.add(body);
  markSubtreeAsModularLayer(wrapper);

  _activeSlots[slot] = {
    slot,
    kind: 'builtin',
    idOrUrl: builtInId,
    hideInAsmr: spec.hideInAsmr,
    rootObject: wrapper,
  };
  applyActiveFabricStudioProfile();
  refreshModularLayerVisibility();
  return true;
}

async function mountCustomGlbAccessoryAsync(slot, url) {
  const expectedSlotGen = ++_slotLoadGenerations[slot];
  const expectedResetGen = _resetGeneration;
  const expectedAvatarRoot = viewerState.currentModelRoot;
  if (!expectedAvatarRoot) return true; // Binding retained; replays on avatar load

  const loader = getSharedAccessoryLoader();
  let gltf = null;
  try {
    gltf = await loader.loadAsync(url);
  } catch (err) {
    console.warn(`[Wardrobe] Failed to load custom accessory ${url}:`, err?.message || err);
    return false;
  }

  const sceneObj = gltf && gltf.scene ? gltf.scene : null;
  if (
    !sceneObj ||
    expectedSlotGen !== _slotLoadGenerations[slot] ||
    expectedResetGen !== _resetGeneration ||
    viewerState.currentModelRoot !== expectedAvatarRoot
  ) {
    if (sceneObj) disposeObjectSubtreeResources(sceneObj);
    return false;
  }

  disposeSlotInstance(slot);

  // Normalize custom .glb size & center in local space before mounting onto bone socket
  sceneObj.position.set(0, 0, 0);
  sceneObj.rotation.set(0, 0, 0);
  sceneObj.scale.set(1, 1, 1);
  sceneObj.updateMatrixWorld(true);
  _tmpBox.setFromObject(sceneObj);
  if (!_tmpBox.isEmpty()) {
    _tmpBox.getSize(_tmpSize);
    _tmpBox.getCenter(_tmpCenter);
    const maxDim = Math.max(_tmpSize.x, _tmpSize.y, _tmpSize.z);
    const targetExtent = getDefaultSlotTargetExtent(slot);
    if (maxDim > 1e-4 && (maxDim > targetExtent * 1.4 || maxDim < targetExtent * 0.25)) {
      const s = THREE.MathUtils.clamp(targetExtent / maxDim, 0.02, 50.0);
      sceneObj.scale.setScalar(s);
      sceneObj.position.set(-_tmpCenter.x * s, -_tmpCenter.y * s, -_tmpCenter.z * s);
    } else {
      sceneObj.position.set(-_tmpCenter.x, -_tmpCenter.y, -_tmpCenter.z);
    }
  }

  sceneObj.traverse((node) => {
    if (!node || (!node.isMesh && !node.isSkinnedMesh)) return;
    node.castShadow = viewerState.propShadows !== false;
    node.receiveShadow = true;
    if (node.material) {
      const mats = Array.isArray(node.material) ? node.material : [node.material];
      for (const m of mats) {
        if (m && !String(m.name || '').startsWith(LAYER_ROOT_PREFIX)) {
          m.name = `${LAYER_ROOT_PREFIX}Custom_${m.name || 'Mat'}`;
        }
      }
    }
  });

  const wrapper = new THREE.Group();
  wrapper.name = `${LAYER_ROOT_PREFIX}Custom_${slot}`;
  const isFallbackRoot = attachWrapperToBone(wrapper, getDefaultSlotBone(slot));
  const off = getDefaultSlotOffset(slot, isFallbackRoot);
  const holder = new THREE.Group();
  holder.position.set(off[0], off[1], off[2]);
  holder.add(sceneObj);
  wrapper.add(holder);
  markSubtreeAsModularLayer(wrapper);

  _activeSlots[slot] = {
    slot,
    kind: 'glb',
    idOrUrl: url,
    hideInAsmr: slot === 'Headwear' || slot === 'Shoulders' || slot === 'Neckwear',
    rootObject: wrapper,
  };
  _slotBindings[slot] = { kind: 'glb', value: url };
  applyActiveFabricStudioProfile();
  refreshModularLayerVisibility();
  return true;
}

/**
 * Equips either a built-in procedural accessory ID or a validated `/custom-accessories/*.glb` URL onto a slot.
 * Passing `'None'` or empty string clears the slot.
 * @param {string} rawSlot
 * @param {string} idOrUrl
 * @returns {boolean|Promise<boolean>}
 */
export function setModularAccessory(rawSlot, idOrUrl) {
  const slot = normalizeLayerSlot(rawSlot);
  if (!slot) return false;

  const trimmed = String(idOrUrl || '').trim();
  const builtIn = normalizeBuiltInAccessoryId(trimmed);
  if (builtIn === 'None') {
    return clearModularAccessory(slot);
  }
  if (builtIn && BUILT_IN_ACCESSORIES[builtIn]) {
    if (BUILT_IN_ACCESSORIES[builtIn].slot !== slot) return false;
    _slotLoadGenerations[slot]++;
    _slotBindings[slot] = { kind: 'builtin', value: builtIn };
    return mountBuiltInAccessoryNow(slot, builtIn);
  }

  if (isValidModularAccessoryUrl(trimmed)) {
    if (!viewerState.currentModelRoot) {
      // Queue until initial avatar mounts
      _slotBindings[slot] = { kind: 'glb', value: trimmed };
      return true;
    }
    return mountCustomGlbAccessoryAsync(slot, trimmed);
  }

  return false;
}

/**
 * Clears and deterministically disposes any mounted modular accessory in the given slot.
 * @param {string} rawSlot
 * @returns {boolean}
 */
export function clearModularAccessory(rawSlot) {
  const slot = normalizeLayerSlot(rawSlot);
  if (!slot) return false;
  _slotLoadGenerations[slot]++;
  _slotBindings[slot] = null;
  disposeSlotInstance(slot);
  return true;
}

// ---------------------------------------------------------------------------
// Analytical Seated Desk & Chair VRMSpringBoneCollider Capsules
// ---------------------------------------------------------------------------

function ensureStageCollidersCreated() {
  if (_stageCollidersRoot) return;
  const root = new THREE.Group();
  root.name = 'MiyukiWardrobeStageColliders';
  root.position.set(0, -20, 0);

  // Desk tabletop front-edge + surface capsule (NEVER Plane! top Y = 0.675 + 0.040 = 0.715, front Z = 0.255 - 0.040 = 0.215)
  const deskCap = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(-0.72, 0.675, 0.255),
      tail: new THREE.Vector3(0.72, 0.675, 0.255),
      radius: 0.040,
    })
  );
  deskCap.name = 'CG_StageDeskSurface';
  root.add(deskCap);

  // Chair lower backrest capsule (front face Z = -0.255 + 0.068 = -0.187)
  const chairBackLow = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(-0.18, 0.68, -0.255),
      tail: new THREE.Vector3(0.18, 0.68, -0.255),
      radius: 0.068,
    })
  );
  chairBackLow.name = 'CG_StageChairBack_Lower';
  root.add(chairBackLow);

  // Chair upper backrest capsule (recessed 2.5cm to Z = -0.280 so rear hair never clips shoulders after ASMR)
  const chairBackHigh = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(-0.18, 0.90, -0.280),
      tail: new THREE.Vector3(0.18, 0.90, -0.280),
      radius: 0.068,
    })
  );
  chairBackHigh.name = 'CG_StageChairBack_Upper';
  root.add(chairBackHigh);

  // Chair seat pan capsule (top Y = 0.415 + 0.035 = 0.450)
  const chairSeat = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(-0.20, 0.415, -0.05),
      tail: new THREE.Vector3(0.20, 0.415, -0.05),
      radius: 0.035,
    })
  );
  chairSeat.name = 'CG_StageChairSeat';
  root.add(chairSeat);

  // Left & Right armrests (|X| = 0.265, radius = 0.042 -> [0.223 .. 0.307])
  const armLeft = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(0.265, 0.640, -0.24),
      tail: new THREE.Vector3(0.265, 0.640, 0.02),
      radius: 0.042,
    })
  );
  armLeft.name = 'CG_StageChairArmrest_Left';
  root.add(armLeft);

  const armRight = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(-0.265, 0.640, -0.24),
      tail: new THREE.Vector3(-0.265, 0.640, 0.02),
      radius: 0.042,
    })
  );
  armRight.name = 'CG_StageChairArmrest_Right';
  root.add(armRight);

  if (sceneContext.scene) {
    sceneContext.scene.add(root);
  }

  _stageCollidersRoot = root;
  _deskCollider = deskCap;
  _chairColliders = [chairBackLow, chairBackHigh, chairSeat, armLeft, armRight];
  _allStageColliders = [deskCap, ..._chairColliders];
  updateAllColliderWorldMatrices();
}

function updateAllColliderWorldMatrices() {
  if (!_stageCollidersRoot) return;
  _stageCollidersRoot.updateMatrixWorld(true);
  // CRITICAL @pixiv/three-vrm v3.3.0: VRMSpringBoneCollider overrides updateWorldMatrix(true, false)
  // (NOT updateMatrixWorld) to refresh collider.colliderMatrix with shape.offset!
  for (let i = 0; i < _allStageColliders.length; i++) {
    const col = _allStageColliders[i];
    if (col && typeof col.updateWorldMatrix === 'function') {
      col.updateWorldMatrix(true, false);
    }
  }
}

function shouldStageCollidersBeEngaged() {
  if (!_deskChairCollidersEnabled) return false;
  if (!viewerState.currentVRM || !viewerState.currentModelRoot) return false;
  if (viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode') return false;
  if (viewerState.currentRoomStage !== 'Cozy Study Desk') return false;
  if (
    viewerState.isVrmaDanceActive ||
    viewerState.isSoloPracticeDanceActive ||
    (viewerState.groupDance && viewerState.groupDance.isActive)
  ) {
    return false;
  }
  if (viewerState.arWalk && (viewerState.arWalk.isWalking || viewerState.arWalk.hasOffset)) {
    return false;
  }
  const actionName = String(viewerState.currentActionName || '');
  if (SEATED_CLIPS.has(actionName)) {
    return true;
  }
  // Engage ONLY when an explicit seated activity is active and no standing gesture/clip is playing
  if (!viewerState.hasExplicitActivity || !SEATED_ACTIVITIES.has(viewerState.currentActivity)) {
    return false;
  }
  if (
    STANDING_GESTURES.has(viewerState.activeGesture) ||
    STANDING_GESTURES.has(actionName) ||
    actionName === 'StandUp_Wave_And_Sit' ||
    actionName === 'Seated_Overhead_Stretch_Yawn'
  ) {
    return false;
  }
  return true;
}

function detachStageCollidersFromVrm() {
  const vrm = _attachedVrmForColliders;
  if (vrm && vrm.springBoneManager && vrm.springBoneManager.joints) {
    for (const joint of vrm.springBoneManager.joints) {
      if (!joint || !Array.isArray(joint.colliderGroups)) continue;
      if (_attachedDeskGroupObj) {
        const idx = joint.colliderGroups.indexOf(_attachedDeskGroupObj);
        if (idx >= 0) joint.colliderGroups.splice(idx, 1);
      }
      if (_attachedChairGroupObj) {
        const idx = joint.colliderGroups.indexOf(_attachedChairGroupObj);
        if (idx >= 0) joint.colliderGroups.splice(idx, 1);
      }
    }
  }
  _attachedVrmForColliders = null;
  _attachedDeskGroupObj = null;
  _attachedChairGroupObj = null;
  _attachedDeskJointCount = 0;
  _attachedChairJointCount = 0;
}

function attachStageCollidersToCurrentVrm() {
  detachStageCollidersFromVrm();
  const vrm = viewerState.currentVRM;
  if (!vrm || !vrm.springBoneManager || !vrm.springBoneManager.joints) return;

  ensureStageCollidersCreated();
  const deskGroup = { colliders: [_deskCollider] };
  const chairGroup = { colliders: [..._chairColliders] };
  let deskBound = 0;
  let chairBound = 0;

  for (const joint of vrm.springBoneManager.joints) {
    if (!joint || !Array.isArray(joint.colliderGroups)) continue;
    const boneName = `${String(joint.bone?.name || '')} ${String(joint.child?.name || '')}`.toLowerCase();
    const isBangOrAhoge = boneName.includes('bang') || boneName.includes('ahoge') || boneName.includes('front_hair');
    const isClothOrHair =
      boneName.includes('skirt') ||
      boneName.includes('ribbon') ||
      boneName.includes('tie') ||
      boneName.includes('cord') ||
      boneName.includes('hair') ||
      boneName.includes('cape') ||
      boneName.includes('scarf') ||
      boneName.includes('dress') ||
      boneName.includes('coat') ||
      boneName.includes('sleeve') ||
      boneName.includes('cloth');

    if (isClothOrHair) {
      joint.colliderGroups.push(deskGroup);
      deskBound++;
      if (!isBangOrAhoge) {
        joint.colliderGroups.push(chairGroup);
        chairBound++;
      }
    }
  }

  _attachedVrmForColliders = vrm;
  _attachedDeskGroupObj = deskGroup;
  _attachedChairGroupObj = chairGroup;
  _attachedDeskJointCount = deskBound;
  _attachedChairJointCount = chairBound;
  stepWardrobeStudioColliders(true);
}

/**
 * Enables or disables analytical seated Desk & Chair SpringBone colliders.
 * @param {boolean} enabled
 * @returns {boolean}
 */
export function setDeskChairCollidersEnabled(enabled) {
  _deskChairCollidersEnabled = Boolean(enabled);
  viewerState.wardrobeDeskChairCollidersEnabled = _deskChairCollidersEnabled;
  stepWardrobeStudioColliders(true);
  return _deskChairCollidersEnabled;
}

/**
 * Steps seated Desk & Chair VRMSpringBoneCollider transforms and explicitly calls
 * `collider.updateWorldMatrix(true, false)` BEFORE `currentVRM.update(dt)`.
 * @param {boolean} forceUpdate
 */
export function stepWardrobeStudioColliders(forceUpdate = false) {
  if (!_stageCollidersRoot) {
    if (!_deskChairCollidersEnabled || !viewerState.currentVRM) return;
    ensureStageCollidersCreated();
  }
  if (_attachedVrmForColliders !== viewerState.currentVRM && viewerState.currentVRM) {
    attachStageCollidersToCurrentVrm();
  }

  const engaged = shouldStageCollidersBeEngaged();
  const stateChanged = engaged !== _collidersCurrentlyEngaged;
  if (stateChanged || forceUpdate || engaged) {
    _collidersCurrentlyEngaged = engaged;
    if (engaged) {
      _stageCollidersRoot.position.set(0, 0, 0);
    } else {
      _stageCollidersRoot.position.set(0, -20, 0);
    }
    updateAllColliderWorldMatrices();
  }
}

/**
 * Applies active thermal performance tier scaling (severe disables accessory shadows & fabric shimmer).
 */
export function applyWardrobeStudioThermalProfile() {
  applyActiveFabricStudioProfile();
}

/**
 * Detaches and cleans up modular layers + stage colliders BEFORE `loader.js` invokes `VRMUtils.deepDispose`.
 * Preserves `_slotBindings` so switching avatars automatically re-mounts built-in & custom layers on the new VRM.
 */
export function detachWardrobeStudioFromCurrentAvatar() {
  _resetGeneration++;
  for (const slot of VALID_LAYER_SLOTS) {
    _slotLoadGenerations[slot]++;
    disposeSlotInstance(slot);
  }
  detachStageCollidersFromVrm();
  _collidersCurrentlyEngaged = false;
  if (_stageCollidersRoot) {
    _stageCollidersRoot.position.set(0, -20, 0);
    updateAllColliderWorldMatrices();
  }
}

/**
 * Re-attaches desk/chair colliders, re-mounts persisted modular bindings, and re-applies Live Fabric Studio
 * onto a newly loaded avatar root.
 */
export function reattachWardrobeStudioToCurrentAvatar() {
  attachStageCollidersToCurrentVrm();
  for (const slot of VALID_LAYER_SLOTS) {
    const binding = _slotBindings[slot];
    if (!binding) continue;
    if (binding.kind === 'builtin') {
      mountBuiltInAccessoryNow(slot, binding.value);
    } else if (binding.kind === 'glb' && isValidModularAccessoryUrl(binding.value)) {
      mountCustomGlbAccessoryAsync(slot, binding.value);
    }
  }
  applyActiveFabricStudioProfile();
  refreshModularLayerVisibility();
}

/**
 * Registers non-circular runtime callbacks on `viewerState` for loader, pbrStyle, and rooms modules.
 */
export function registerWardrobeStudioHooks() {
  viewerState.detachWardrobeStudioFn = detachWardrobeStudioFromCurrentAvatar;
  viewerState.onAvatarLoadedWardrobeFn = reattachWardrobeStudioToCurrentAvatar;
  viewerState.onWardrobeRenderStyleRefreshFn = applyActiveFabricStudioProfile;
  viewerState.onWardrobeActivityChangedFn = () => {
    refreshModularLayerVisibility();
    stepWardrobeStudioColliders(true);
  };
  viewerState.onWardrobeThermalRefreshFn = applyWardrobeStudioThermalProfile;
}

/**
 * Returns live diagnostic metrics for automated V8 testing & telemetry.
 */
export function getWardrobeStudioDiagnostics() {
  const activeSlotIds = {};
  let activeLayerCount = 0;
  for (const slot of VALID_LAYER_SLOTS) {
    const inst = _activeSlots[slot];
    activeSlotIds[slot] = inst ? inst.idOrUrl : 'None';
    if (inst && inst.rootObject) activeLayerCount++;
  }
  return {
    activeFabricProfile: { ..._activeProfile },
    isFabricNeutral: isNeutralFabricProfile(_activeProfile),
    activeLayerCount,
    activeSlotIds,
    disposeCount: _disposeCount,
    deskChairCollidersEnabled: _deskChairCollidersEnabled,
    collidersCurrentlyEngaged: _collidersCurrentlyEngaged,
    attachedDeskJointCount: _attachedDeskJointCount,
    attachedChairJointCount: _attachedChairJointCount,
    colliderCount: _allStageColliders.length,
    deskColliderMatrixY: _deskCollider ? _deskCollider.colliderMatrix.elements[13] : null,
    deskColliderMatrixZ: _deskCollider ? _deskCollider.colliderMatrix.elements[14] : null,
  };
}

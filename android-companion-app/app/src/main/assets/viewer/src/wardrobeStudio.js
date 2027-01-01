/**
 * Layered Modular glTF Wardrobe 2.0 facade: modular slot registry, 7 zero-binary procedural
 * accessories, validated custom `.glb` mounting, hook registration, and diagnostics.
 * Re-exports Live Fabric Studio from `./wardrobeFabricStudio.js` and analytical seated
 * SpringBone colliders from `./wardrobeColliders.js`.
 * @module wardrobeStudio
 */
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { DRACOLoader } from '../lib/DRACOLoader.js';
import { KTX2Loader } from '../lib/KTX2Loader.js';
import { viewerState, boneMap, boneWorldQuats } from './state.js';
import { sceneContext } from './scene.js';
import {
  normalizeToken,
  disposeObjectSubtree,
} from './mathAndDisposeUtils.js';
import {
  LAYER_ROOT_PREFIX,
  MAX_FABRIC_PROFILE_JSON_CHARS,
  VALID_LAYER_SLOTS,
  VALID_WEAVE_MODES,
  FABRIC_PRESETS,
  isSharedWardrobeTexture,
  isModularWardrobeLayerObject,
  normalizeHexColor,
  normalizeWeaveMode,
  classifyWardrobeMaterialSlot,
  isNeutralFabricProfile,
  sanitizeFabricStudioProfile,
  bindModularSlotsForFabric,
  getActiveFabricProfileSnapshot,
  applyActiveFabricStudioProfile,
  setFabricStudioProfile,
} from './wardrobeFabricStudio.js';
import {
  detachStageCollidersFromVrm,
  attachStageCollidersToCurrentVrm,
  resetStageCollidersOffstage,
  setDeskChairCollidersEnabled,
  stepWardrobeStudioColliders,
  getWardrobeColliderDiagnostics,
} from './wardrobeColliders.js';

export {
  LAYER_ROOT_PREFIX,
  MAX_FABRIC_PROFILE_JSON_CHARS,
  VALID_LAYER_SLOTS,
  VALID_WEAVE_MODES,
  FABRIC_PRESETS,
  isSharedWardrobeTexture,
  isModularWardrobeLayerObject,
  normalizeHexColor,
  normalizeWeaveMode,
  classifyWardrobeMaterialSlot,
  isNeutralFabricProfile,
  sanitizeFabricStudioProfile,
  applyActiveFabricStudioProfile,
  setFabricStudioProfile,
  setDeskChairCollidersEnabled,
  stepWardrobeStudioColliders,
};

export const CUSTOM_ACCESSORY_URL_PREFIX = 'https://appassets.androidplatform.net/custom-accessories/';

export const BUILT_IN_ACCESSORIES = {
  ScholarGlasses: { id: 'ScholarGlasses', slot: 'Eyewear', bone: 'head', hideInAsmr: false },
  StarlightVisor: { id: 'StarlightVisor', slot: 'Eyewear', bone: 'head', hideInAsmr: true },
  VelvetRibbonBow: { id: 'VelvetRibbonBow', slot: 'Headwear', bone: 'head', hideInAsmr: false },
  WinterBeret: { id: 'WinterBeret', slot: 'Headwear', bone: 'head', hideInAsmr: true },
  SilkScarf: { id: 'SilkScarf', slot: 'Neckwear', bone: 'neck', hideInAsmr: true },
  CrystalChoker: { id: 'CrystalChoker', slot: 'Neckwear', bone: 'neck', hideInAsmr: false },
  FrostCapelet: { id: 'FrostCapelet', slot: 'Shoulders', bone: 'upperChest', hideInAsmr: true },
};

const SAFE_CUSTOM_ACCESSORY_FILE_RE = /^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.glb$/i;
const SAFE_CACHE_QUERY_RE = /^\?t=\d{1,20}$/;

let _sharedAccessoryGltfLoader = null;
let _sharedAccessoryDraco = null;
let _sharedAccessoryKtx2 = null;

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

bindModularSlotsForFabric(_activeSlots);

const _tmpBox = new THREE.Box3();
const _tmpSize = new THREE.Vector3();
const _tmpCenter = new THREE.Vector3();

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
  disposeObjectSubtree(rootObj, { isSharedTexture: isSharedWardrobeTexture });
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
    // BP-18: Persist slot binding upfront BEFORE async load so switching avatars mid-load
    // automatically re-mounts the custom .glb accessory on the new avatar instead of dropping it.
    _slotBindings[slot] = { kind: 'glb', value: trimmed };
    if (!viewerState.currentModelRoot) {
      // Queue until initial avatar mounts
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
  resetStageCollidersOffstage();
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
}

/**
 * Returns live diagnostic metrics for automated V8 testing & telemetry.
 */
export function getWardrobeStudioDiagnostics() {
  const activeSlotIds = {};
  const slotBindings = {};
  let activeLayerCount = 0;
  for (const slot of VALID_LAYER_SLOTS) {
    const inst = _activeSlots[slot];
    activeSlotIds[slot] = inst ? inst.idOrUrl : 'None';
    slotBindings[slot] = _slotBindings[slot] ? _slotBindings[slot].value : 'None';
    if (inst && inst.rootObject) activeLayerCount++;
  }
  const activeFabricProfile = getActiveFabricProfileSnapshot();
  return {
    activeFabricProfile,
    isFabricNeutral: isNeutralFabricProfile(activeFabricProfile),
    activeLayerCount,
    activeSlotIds,
    slotBindings,
    disposeCount: _disposeCount,
    ...getWardrobeColliderDiagnostics(),
  };
}

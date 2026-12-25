/**
 * Living Photo-Wall & Keepsake Memory Triggers for the Android Three.js studio room (`miyuki_studio_room.glb`).
 * Reuses existing `Room_WallArt`, `Room_WallFrame`, and `Room_Teacup` meshes (zero extra GLBs),
 * mounts lightweight procedural keepsakes on the y=0.77 desk surface, validates <=512px JPEG data URLs
 * with deterministic prior `THREE.Texture.dispose()`, honors `PERFORMANCE_TIER_PROFILES`,
 * and dispatches tap raycasts via `onDeskMemorySlotTapped` (guarded off in AR / Dance / ASMR).
 * @module deskPhotoWall
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';
import { notifyAndroid } from './expressions.js';

export const MAX_WALL_ART_DATA_URL_CHARS = 140000;
export const VALID_WALL_ART_DATA_URL_RE = /^data:image\/jpeg;base64,[A-Za-z0-9+/=]+$/;

export const VALID_KEEPSAKE_SLOTS = [
  'CrystalSnowflake',
  'SakuraPrism',
  'StarlightOrrery',
  'AcademyCrest',
  'MilestoneLantern',
  'MemoryHourglass',
];

export const VALID_TEACUP_STYLES = [
  'PorcelainSnowflake',
  'SakuraBlush',
  'MidnightGold',
  'MatchaCeramic',
  'AuroraGlaze',
  'KintsugiGold',
];

// Exact desk surface in miyuki_studio_room.glb (`Room_DeskAndShelves` top y=0.77, x=[0.45..1.88], z=[-2.36..-1.46]),
// positioned clearly beside Room_Teacup (x=0.64, z=-1.70) and clear of Room_CadFrame (x=[0.82..1.44]).
const KEEPSAKE_DESK_POS = new THREE.Vector3(0.56, 0.77, -2.04);
const WALL_ART_FRAME_ASPECT = 0.80 / 0.70;

const TEACUP_PALETTES = {
  PorcelainSnowflake: { color: 0xeef6ff, roughness: 0.22, metalness: 0.06, emissive: 0x000000, emissiveIntensity: 0.0 },
  SakuraBlush: { color: 0xf9c6d6, roughness: 0.24, metalness: 0.05, emissive: 0x4a192c, emissiveIntensity: 0.04 },
  MidnightGold: { color: 0x1e2a4a, roughness: 0.26, metalness: 0.42, emissive: 0x5c4314, emissiveIntensity: 0.08 },
  MatchaCeramic: { color: 0x6b8f5e, roughness: 0.42, metalness: 0.04, emissive: 0x000000, emissiveIntensity: 0.0 },
  AuroraGlaze: { color: 0x4fd1c5, roughness: 0.18, metalness: 0.24, emissive: 0x2dd4bf, emissiveIntensity: 0.16 },
  KintsugiGold: { color: 0x2b2421, roughness: 0.28, metalness: 0.48, emissive: 0xf59e0b, emissiveIntensity: 0.20 },
};

const _tapRaycaster = new THREE.Raycaster();
const _tapNdc = new THREE.Vector2();

let pendingWallArtDataUrl = '';
let pendingKeepsakeSlot = 'CrystalSnowflake';
let pendingTeacupStyle = 'PorcelainSnowflake';

let cachedStudioRoot = null;
let wallArtMesh = null;
let wallFrameMesh = null;
let teacupMesh = null;
let originalWallArtMap = null;
let originalWallArtColorHex = 0xffffff;
let hasCapturedOriginalWallArt = false;

let runtimeWallArtTexture = null;
let wallArtLoadToken = 0;
let wallArtDisposeCount = 0;

let keepsakeGroup = null;
let keepsakeGlowMaterials = [];
let keepsakeDisposeCount = 0;

let activePulseTimer = 0.0;
let activePulseSlot = '';

/**
 * Normalizes a desk keepsake slot identifier to one of the 6 canonical IDs.
 * @param {string} raw
 * @returns {string}
 */
export function normalizeKeepsakeSlot(raw) {
  const n = String(raw || '').trim().toLowerCase().replace(/[\s_-]+/g, '');
  if (n.includes('lantern')) return 'MilestoneLantern';
  if (n.includes('hourglass')) return 'MemoryHourglass';
  if (n.includes('sakura') || n.includes('prism')) return 'SakuraPrism';
  if (n.includes('starlight') || n.includes('orrery')) return 'StarlightOrrery';
  if (n.includes('academy') || n.includes('crest')) return 'AcademyCrest';
  return 'CrystalSnowflake';
}

/**
 * Normalizes a teacup glaze style identifier to one of the 6 canonical IDs.
 * @param {string} raw
 * @returns {string}
 */
export function normalizeTeacupStyle(raw) {
  const n = String(raw || '').trim().toLowerCase().replace(/[\s_-]+/g, '');
  if (n.includes('aurora')) return 'AuroraGlaze';
  if (n.includes('kintsugi')) return 'KintsugiGold';
  if (n.includes('sakura') || n.includes('blush')) return 'SakuraBlush';
  if (n.includes('midnight') || n.includes('gold')) return 'MidnightGold';
  if (n.includes('matcha') || n.includes('ceramic')) return 'MatchaCeramic';
  return 'PorcelainSnowflake';
}

/**
 * Validates that a string is either empty (clear) or a bounded `data:image/jpeg;base64,...` payload.
 * @param {string} dataUrl
 * @returns {boolean}
 */
export function isValidWallArtDataUrl(dataUrl) {
  if (typeof dataUrl !== 'string') return false;
  if (dataUrl.length === 0) return true;
  if (dataUrl.length > MAX_WALL_ART_DATA_URL_CHARS) return false;
  return VALID_WALL_ART_DATA_URL_RE.test(dataUrl);
}

function resolveStudioMeshes() {
  const root = viewerState.studioRoomRoot;
  if (!root) {
    cachedStudioRoot = null;
    wallArtMesh = null;
    wallFrameMesh = null;
    teacupMesh = null;
    return false;
  }
  if (root !== cachedStudioRoot) {
    cachedStudioRoot = root;
    wallArtMesh = root.getObjectByName('Room_WallArt') || null;
    wallFrameMesh = root.getObjectByName('Room_WallFrame') || null;
    teacupMesh = root.getObjectByName('Room_Teacup') || null;
    hasCapturedOriginalWallArt = false;
    originalWallArtMap = null;
    originalWallArtColorHex = 0xffffff;
    if (wallArtMesh && wallArtMesh.isMesh) {
      const mat = Array.isArray(wallArtMesh.material) ? wallArtMesh.material[0] : wallArtMesh.material;
      if (mat) {
        originalWallArtMap = mat.map || null;
        originalWallArtColorHex = mat.color ? mat.color.getHex() : 0xffffff;
        hasCapturedOriginalWallArt = true;
      }
      wallArtMesh.userData.deskMemorySlot = 'WallArtFrame';
    }
    if (wallFrameMesh) {
      wallFrameMesh.userData.deskMemorySlot = 'WallArtFrame';
    }
  }
  return true;
}

function disposeRuntimeWallArtTexture() {
  if (runtimeWallArtTexture) {
    if (typeof runtimeWallArtTexture.dispose === 'function') {
      runtimeWallArtTexture.dispose();
    }
    wallArtDisposeCount++;
    runtimeWallArtTexture = null;
  }
}

function applyWallArtMaterialTexture(tex) {
  if (!wallArtMesh || !wallArtMesh.isMesh) return false;
  const mats = Array.isArray(wallArtMesh.material) ? wallArtMesh.material : [wallArtMesh.material];
  for (const mat of mats) {
    if (!mat) continue;
    mat.map = tex || originalWallArtMap || null;
    if (mat.color) {
      mat.color.setHex(tex ? 0xffffff : originalWallArtColorHex);
    }
    mat.needsUpdate = true;
  }
  return true;
}

function applyCenterCropUv(tex, imgWidth, imgHeight) {
  const w = Math.max(1, Number(imgWidth) || 1);
  const h = Math.max(1, Number(imgHeight) || 1);
  const imgAspect = w / h;
  let repeatX = 1.0;
  let repeatY = 1.0;
  let offsetX = 0.0;
  let offsetY = 0.0;
  if (imgAspect > WALL_ART_FRAME_ASPECT) {
    repeatX = WALL_ART_FRAME_ASPECT / imgAspect;
    offsetX = (1.0 - repeatX) * 0.5;
  } else if (imgAspect < WALL_ART_FRAME_ASPECT) {
    repeatY = imgAspect / WALL_ART_FRAME_ASPECT;
    offsetY = (1.0 - repeatY) * 0.5;
  }
  tex.wrapS = THREE.ClampToEdgeWrapping;
  tex.wrapT = THREE.ClampToEdgeWrapping;
  tex.repeat.set(repeatX, repeatY);
  tex.offset.set(offsetX, offsetY);
}

/**
 * Sets or clears the framed memory photo on `Room_WallArt` from a validated <=512px JPEG data URL.
 * Deterministically disposes any prior runtime `THREE.Texture` on swap or clear.
 * @param {string} dataUrl
 * @returns {boolean}
 */
export function setDeskWallArtDataUrl(dataUrl) {
  const clean = typeof dataUrl === 'string' ? dataUrl.trim() : '';
  if (!isValidWallArtDataUrl(clean)) {
    return false;
  }

  const myToken = ++wallArtLoadToken;
  pendingWallArtDataUrl = clean;

  if (!clean) {
    resolveStudioMeshes();
    applyWallArtMaterialTexture(null);
    disposeRuntimeWallArtTexture();
    return true;
  }

  if (!resolveStudioMeshes() || !wallArtMesh) {
    // Will be re-applied automatically when `onStudioRoomLoadedFn` fires after `miyuki_studio_room.glb` loads.
    return true;
  }

  if (typeof Image !== 'function') {
    return true;
  }

  const img = new Image();
  img.onload = () => {
    if (myToken !== wallArtLoadToken || !wallArtMesh) {
      return;
    }
    const nextTex = new THREE.Texture(img);
    nextTex.colorSpace = THREE.SRGBColorSpace;
    // Room_WallArt UVs map v=0 to bottom edge (y=1.50) and v=1 to top edge (y=2.20), matching Three.js flipY=true.
    nextTex.flipY = true;
    applyCenterCropUv(nextTex, img.naturalWidth || img.width, img.naturalHeight || img.height);
    nextTex.needsUpdate = true;

    const prevTex = runtimeWallArtTexture;
    runtimeWallArtTexture = nextTex;
    applyWallArtMaterialTexture(nextTex);
    if (prevTex && prevTex !== nextTex && prevTex !== originalWallArtMap) {
      if (typeof prevTex.dispose === 'function') {
        prevTex.dispose();
      }
      wallArtDisposeCount++;
    }
  };
  img.onerror = () => {
    // Keep existing wall art intact on malformed image decode.
  };
  img.src = clean;
  return true;
}

function disposeKeepsakeGroup() {
  if (!keepsakeGroup) return;
  const disposedGeos = new Set();
  const disposedMats = new Set();
  keepsakeGroup.traverse((node) => {
    if (!node || !node.isMesh) return;
    if (node.geometry && !disposedGeos.has(node.geometry)) {
      disposedGeos.add(node.geometry);
      if (typeof node.geometry.dispose === 'function') node.geometry.dispose();
    }
    const mats = node.material ? (Array.isArray(node.material) ? node.material : [node.material]) : [];
    for (const m of mats) {
      if (m && !disposedMats.has(m)) {
        disposedMats.add(m);
        if (typeof m.dispose === 'function') m.dispose();
      }
    }
  });
  if (keepsakeGroup.parent) {
    keepsakeGroup.parent.remove(keepsakeGroup);
  }
  keepsakeGroup = null;
  keepsakeGlowMaterials = [];
  keepsakeDisposeCount++;
}

function createKeepsakeMesh(geo, colorHex, roughness, metalness, emissiveHex = 0x000000, baseEmissiveIntensity = 0.0) {
  const isSevere = viewerState.performanceTier === 'severe';
  const mat = new THREE.MeshStandardMaterial({
    color: colorHex,
    roughness,
    metalness,
    emissive: emissiveHex,
    emissiveIntensity: isSevere ? 0.0 : baseEmissiveIntensity,
  });
  mat.userData.baseEmissiveIntensity = baseEmissiveIntensity;
  if (baseEmissiveIntensity > 0) {
    keepsakeGlowMaterials.push(mat);
  }
  const mesh = new THREE.Mesh(geo, mat);
  mesh.castShadow = Boolean(viewerState.propShadows);
  mesh.receiveShadow = true;
  mesh.userData.deskMemorySlot = 'DeskKeepsake';
  return mesh;
}

function buildProceduralKeepsakeGroup(slotId) {
  const group = new THREE.Group();
  group.name = 'DeskKeepsakeRoot';
  group.position.copy(KEEPSAKE_DESK_POS);
  group.userData.deskMemorySlot = 'DeskKeepsake';
  group.userData.keepsakeSlot = slotId;

  // Shared slim pedestal base (y=0..0.018 seated directly on desk surface y=0.77)
  const base = createKeepsakeMesh(new THREE.CylinderGeometry(0.044, 0.050, 0.018, 16), 0xc8a45c, 0.32, 0.72);
  base.position.set(0, 0.009, 0);
  group.add(base);

  if (slotId === 'SakuraPrism') {
    const prism = createKeepsakeMesh(new THREE.CylinderGeometry(0.032, 0.038, 0.095, 6), 0xf9a8d4, 0.18, 0.12, 0xf472b6, 0.24);
    prism.position.set(0, 0.066, 0);
    group.add(prism);
    const cap = createKeepsakeMesh(new THREE.ConeGeometry(0.032, 0.028, 6), 0xfce7f3, 0.16, 0.10, 0xf9a8d4, 0.28);
    cap.position.set(0, 0.127, 0);
    group.add(cap);
  } else if (slotId === 'StarlightOrrery') {
    const stem = createKeepsakeMesh(new THREE.CylinderGeometry(0.006, 0.008, 0.055, 10), 0xd4af37, 0.28, 0.80);
    stem.position.set(0, 0.045, 0);
    group.add(stem);
    const core = createKeepsakeMesh(new THREE.SphereGeometry(0.026, 14, 12), 0x38bdf8, 0.16, 0.25, 0x0ea5e9, 0.36);
    core.position.set(0, 0.085, 0);
    group.add(core);
    const ring = createKeepsakeMesh(new THREE.TorusGeometry(0.044, 0.004, 8, 22), 0xfde68a, 0.26, 0.85, 0xf59e0b, 0.18);
    ring.position.set(0, 0.085, 0);
    ring.rotation.set(0.65, 0.35, 0.2);
    group.add(ring);
  } else if (slotId === 'AcademyCrest') {
    const shield = createKeepsakeMesh(new THREE.OctahedronGeometry(0.044, 0), 0x34d399, 0.22, 0.35, 0x10b981, 0.26);
    shield.scale.set(0.85, 1.25, 0.35);
    shield.position.set(0, 0.078, 0);
    group.add(shield);
    const trim = createKeepsakeMesh(new THREE.TorusGeometry(0.038, 0.005, 8, 16), 0xe2e8f0, 0.24, 0.78);
    trim.position.set(0, 0.078, 0);
    group.add(trim);
  } else if (slotId === 'MilestoneLantern') {
    const body = createKeepsakeMesh(new THREE.CylinderGeometry(0.038, 0.038, 0.095, 14), 0xfef3c7, 0.55, 0.05, 0xf59e0b, 0.52);
    body.position.set(0, 0.068, 0);
    group.add(body);
    const topCap = createKeepsakeMesh(new THREE.CylinderGeometry(0.028, 0.044, 0.018, 14), 0x78350f, 0.36, 0.65);
    topCap.position.set(0, 0.124, 0);
    group.add(topCap);
    const finial = createKeepsakeMesh(new THREE.SphereGeometry(0.010, 10, 8), 0xfbbf24, 0.28, 0.80, 0xf59e0b, 0.25);
    finial.position.set(0, 0.140, 0);
    group.add(finial);
  } else if (slotId === 'MemoryHourglass') {
    const lowerBulb = createKeepsakeMesh(new THREE.ConeGeometry(0.034, 0.054, 12), 0x93c5fd, 0.16, 0.15, 0x38bdf8, 0.24);
    lowerBulb.position.set(0, 0.046, 0);
    group.add(lowerBulb);
    const upperBulb = createKeepsakeMesh(new THREE.ConeGeometry(0.034, 0.054, 12), 0x93c5fd, 0.16, 0.15, 0x38bdf8, 0.24);
    upperBulb.rotation.z = Math.PI;
    upperBulb.position.set(0, 0.096, 0);
    group.add(upperBulb);
    const sandCore = createKeepsakeMesh(new THREE.SphereGeometry(0.014, 10, 8), 0xfcd34d, 0.35, 0.30, 0xf59e0b, 0.42);
    sandCore.position.set(0, 0.058, 0);
    group.add(sandCore);
    const topPlate = createKeepsakeMesh(new THREE.CylinderGeometry(0.044, 0.044, 0.012, 16), 0xc8a45c, 0.32, 0.75);
    topPlate.position.set(0, 0.128, 0);
    group.add(topPlate);
  } else {
    // Default: CrystalSnowflake
    const crystal = createKeepsakeMesh(new THREE.OctahedronGeometry(0.044, 0), 0x7dd3fc, 0.15, 0.18, 0x38bdf8, 0.34);
    crystal.scale.set(0.85, 1.35, 0.85);
    crystal.position.set(0, 0.078, 0);
    group.add(crystal);
  }

  return group;
}

/**
 * Switches the lightweight procedural keepsake on Miyuki's study desk.
 * @param {string} slotId
 * @returns {string}
 */
export function setDeskKeepsakeVisual(slotId) {
  const clean = normalizeKeepsakeSlot(slotId);
  pendingKeepsakeSlot = clean;
  if (!resolveStudioMeshes() || !viewerState.studioRoomRoot) {
    return clean;
  }
  disposeKeepsakeGroup();
  keepsakeGroup = buildProceduralKeepsakeGroup(clean);
  viewerState.studioRoomRoot.add(keepsakeGroup);
  return clean;
}

/**
 * Applies one of the 6 ceramic glaze palettes to `Room_Teacup`.
 * @param {string} styleId
 * @returns {string}
 */
export function setDeskTeacupStyle(styleId) {
  const clean = normalizeTeacupStyle(styleId);
  pendingTeacupStyle = clean;
  if (!resolveStudioMeshes() || !teacupMesh || !teacupMesh.isMesh) {
    return clean;
  }
  const palette = TEACUP_PALETTES[clean] || TEACUP_PALETTES.PorcelainSnowflake;
  const isSevere = viewerState.performanceTier === 'severe';
  const mats = Array.isArray(teacupMesh.material) ? teacupMesh.material : [teacupMesh.material];
  for (const mat of mats) {
    if (!mat) continue;
    if (mat.color) mat.color.setHex(palette.color);
    if ('roughness' in mat) mat.roughness = palette.roughness;
    if ('metalness' in mat) mat.metalness = palette.metalness;
    if (mat.emissive) mat.emissive.setHex(palette.emissive);
    if ('emissiveIntensity' in mat) {
      mat.emissiveIntensity = isSevere ? 0.0 : palette.emissiveIntensity;
    }
    mat.needsUpdate = true;
  }
  return clean;
}

/**
 * Applies `PERFORMANCE_TIER_PROFILES` shadow and emissive caps to desk keepsake & teacup.
 */
export function applyDeskPhotoWallThermalProfile() {
  const isSevere = viewerState.performanceTier === 'severe';
  const allowShadows = Boolean(viewerState.propShadows);
  if (keepsakeGroup) {
    keepsakeGroup.traverse((node) => {
      if (node && node.isMesh) {
        node.castShadow = allowShadows;
      }
    });
  }
  for (const mat of keepsakeGlowMaterials) {
    if (mat && 'emissiveIntensity' in mat) {
      const base = Number(mat.userData?.baseEmissiveIntensity) || 0.0;
      mat.emissiveIntensity = isSevere ? 0.0 : base;
    }
  }
  if (teacupMesh) {
    setDeskTeacupStyle(pendingTeacupStyle);
  }
  if (isSevere) {
    activePulseTimer = 0.0;
  }
}

/**
 * Re-applies queued photo-wall texture, keepsake, and teacup style when `miyuki_studio_room.glb` finishes loading.
 */
export function onStudioRoomLoadedForPhotoWall() {
  resolveStudioMeshes();
  setDeskKeepsakeVisual(pendingKeepsakeSlot);
  setDeskTeacupStyle(pendingTeacupStyle);
  if (pendingWallArtDataUrl) {
    setDeskWallArtDataUrl(pendingWallArtDataUrl);
  }
}

/**
 * Raycasts a tap miss against `Room_WallArt`, `Room_WallFrame`, and `DeskKeepsakeRoot`.
 * Guarded off in AR Desk Mode, Group/VRMA/Practice Dance, and Option 1 Visible-Hands ASMR (`AsmrHeadRest`).
 * @param {number} ndcX
 * @param {number} ndcY
 * @returns {'WallArtFrame'|'DeskKeepsake'|null}
 */
export function tryHandleDeskMemorySlotTap(ndcX, ndcY) {
  if (
    !viewerState.studioRoomRoot ||
    !viewerState.studioRoomRoot.visible ||
    viewerState.isArPassthrough ||
    viewerState.currentEnvironmentPreset === 'AR Desk Mode' ||
    viewerState.currentActivity === 'AsmrHeadRest' ||
    viewerState.isVrmaDanceActive ||
    viewerState.isSoloPracticeDanceActive ||
    (viewerState.groupDance && viewerState.groupDance.isActive)
  ) {
    return null;
  }
  const camera = sceneContext.camera;
  if (!camera) return null;

  resolveStudioMeshes();
  const targets = [];
  if (wallArtMesh) targets.push(wallArtMesh);
  if (wallFrameMesh) targets.push(wallFrameMesh);
  if (keepsakeGroup) targets.push(keepsakeGroup);
  if (targets.length === 0) return null;

  _tapNdc.set(
    Number.isFinite(ndcX) ? THREE.MathUtils.clamp(ndcX, -1.0, 1.0) : 0.0,
    Number.isFinite(ndcY) ? THREE.MathUtils.clamp(ndcY, -1.0, 1.0) : 0.0
  );
  _tapRaycaster.setFromCamera(_tapNdc, camera);
  const hits = _tapRaycaster.intersectObjects(targets, true);
  if (hits.length === 0) return null;

  let slotKind = 'WallArtFrame';
  let cur = hits[0].object;
  while (cur) {
    if (cur.userData && cur.userData.deskMemorySlot === 'DeskKeepsake') {
      slotKind = 'DeskKeepsake';
      break;
    }
    if (cur === keepsakeGroup) {
      slotKind = 'DeskKeepsake';
      break;
    }
    cur = cur.parent;
  }

  if (viewerState.performanceTier !== 'severe') {
    activePulseTimer = 0.9;
    activePulseSlot = slotKind;
  }
  notifyAndroid('onDeskMemorySlotTapped', slotKind);
  return slotKind;
}

/**
 * Updates subtle post-tap emissive pulse (zero allocations per frame, off under severe thermal tier).
 * @param {number} dt
 */
export function updateDeskPhotoWallPulse(dt) {
  if (activePulseTimer <= 0) return;
  const safeDt = Number.isFinite(dt) ? Math.max(0, Math.min(0.1, dt)) : 0;
  activePulseTimer = Math.max(0, activePulseTimer - safeDt);
  const isSevere = viewerState.performanceTier === 'severe';
  const boost = isSevere ? 0.0 : Math.sin((activePulseTimer / 0.9) * Math.PI) * 0.45;
  if (activePulseSlot === 'DeskKeepsake') {
    for (let i = 0; i < keepsakeGlowMaterials.length; i++) {
      const mat = keepsakeGlowMaterials[i];
      if (mat && 'emissiveIntensity' in mat) {
        const base = Number(mat.userData?.baseEmissiveIntensity) || 0.0;
        mat.emissiveIntensity = isSevere ? 0.0 : base + boost;
      }
    }
  }
}

/**
 * Registers runtime hooks on `viewerState` so lower modules (`rooms.js`, `vrmaPlayer.js`) invoke
 * desk photo-wall callbacks without creating circular ES module imports.
 */
export function registerDeskPhotoWallHooks() {
  viewerState.onStudioRoomLoadedFn = onStudioRoomLoadedForPhotoWall;
  viewerState.onDeskMemorySlotTapFn = tryHandleDeskMemorySlotTap;
  viewerState.onDeskPhotoWallThermalRefreshFn = applyDeskPhotoWallThermalProfile;
}

/**
 * Releases all runtime textures and procedural keepsake GPU resources.
 */
export function disposeDeskPhotoWallResources() {
  wallArtLoadToken++;
  applyWallArtMaterialTexture(null);
  disposeRuntimeWallArtTexture();
  disposeKeepsakeGroup();
  activePulseTimer = 0.0;
}

/**
 * Read-only diagnostics snapshot for automated V8 contract tests.
 * @returns {object}
 */
export function getDeskPhotoWallDiagnostics() {
  return {
    pendingWallArtDataUrlLength: pendingWallArtDataUrl.length,
    pendingKeepsakeSlot,
    pendingTeacupStyle,
    hasRuntimeWallArtTexture: Boolean(runtimeWallArtTexture),
    wallArtDisposeCount,
    keepsakeDisposeCount,
    keepsakePresent: Boolean(keepsakeGroup && keepsakeGroup.parent === viewerState.studioRoomRoot),
    keepsakePosition: keepsakeGroup
      ? { x: keepsakeGroup.position.x, y: keepsakeGroup.position.y, z: keepsakeGroup.position.z }
      : null,
    activePulseTimer,
  };
}

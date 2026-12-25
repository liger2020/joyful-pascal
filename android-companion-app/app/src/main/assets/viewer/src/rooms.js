/**
 * Environment presets, mood/time/weather lighting solver, 3D room stages, and activity state dispatcher.
 * @module rooms
 */
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { DRACOLoader } from '../lib/DRACOLoader.js';
import { KTX2Loader } from '../lib/KTX2Loader.js';
import {
  viewerState,
  morphTargetsGoal,
  animationActions,
  mtoonOutlineMaterials,
  stageRealismMaterials,
} from './state.js';
import { sceneContext } from './scene.js';
import { ensurePbrEnvironment, updateModelRootOutlines } from './pbrStyle.js';
import { applyWorkPeriodAnimeShadeTint } from './animePolish.js';
import { ensureGaussianSplatGroup } from './gaussianSplat.js';

let sharedStageGltfLoader = null;
let sharedDracoLoader = null;
let sharedKtx2Loader = null;
let sharedVeilFeatherAlphaMap = null;
const authoredStagePromises = {};

function getVeilFeatherAlphaMap() {
  if (sharedVeilFeatherAlphaMap) return sharedVeilFeatherAlphaMap;
  const h = 32;
  const data = new Uint8Array(h * 4);
  for (let y = 0; y < h; y++) {
    const v = (y + 0.5) / h;
    const w = Math.pow(Math.sin(Math.PI * v), 2.0);
    const byteVal = Math.round(Math.min(255, Math.max(0, w * 255)));
    data[y * 4] = byteVal;
    data[y * 4 + 1] = byteVal;
    data[y * 4 + 2] = byteVal;
    data[y * 4 + 3] = 255;
  }
  const tex = new THREE.DataTexture(data, 1, h, THREE.RGBAFormat);
  tex.wrapS = THREE.ClampToEdgeWrapping;
  tex.wrapT = THREE.ClampToEdgeWrapping;
  tex.minFilter = THREE.LinearFilter;
  tex.magFilter = THREE.LinearFilter;
  tex.generateMipmaps = false;
  tex.needsUpdate = true;
  sharedVeilFeatherAlphaMap = tex;
  return tex;
}

function resolveViewerRelativeUrl(relPath) {
  if (typeof window !== 'undefined' && window.location && window.location.href && window.location.href !== 'about:blank') {
    try {
      return new URL(relPath, window.location.href).href;
    } catch (_) {
      // Fallback to literal relative path
    }
  }
  return relPath;
}

function getMobileStageLoader() {
  const { renderer } = sceneContext;
  if (!renderer || !renderer.isWebGLRenderer) return null;
  if (sharedStageGltfLoader) return sharedStageGltfLoader;

  const libBase = resolveViewerRelativeUrl('./lib/');
  sharedDracoLoader = new DRACOLoader();
  sharedDracoLoader.setDecoderPath(libBase);
  sharedDracoLoader.setWorkerLimit(2);

  sharedKtx2Loader = new KTX2Loader();
  sharedKtx2Loader.setTranscoderPath(libBase);
  sharedKtx2Loader.setWorkerLimit(2);
  sharedKtx2Loader.detectSupport(renderer);

  sharedStageGltfLoader = new GLTFLoader();
  sharedStageGltfLoader.setDRACOLoader(sharedDracoLoader);
  sharedStageGltfLoader.setKTX2Loader(sharedKtx2Loader);
  return sharedStageGltfLoader;
}

/**
 * Asynchronously upgrades a synchronously-constructed procedural stage group with its
 * Blender 5.3 Draco+KTX2 authored GLB from `assets/stages/<slug>.glb`.
 * Preserves the parent group's PointLights and `userData.baseRoughness` contracts.
 * @param {'modern_loft'|'cafe_window'|'night_balcony'} slug
 * @param {THREE.Group} parentGroup
 * @param {THREE.Group} proceduralFallback
 * @param {'modernLoftAuthoredLoaded'|'cafeWindowAuthoredLoaded'|'nightBalconyAuthoredLoaded'} stateFlagKey
 * @returns {Promise<boolean>}
 */
export function upgradeStageWithAuthoredGlb(slug, parentGroup, proceduralFallback, stateFlagKey) {
  if (viewerState[stateFlagKey]) return Promise.resolve(true);
  if (authoredStagePromises[slug]) return authoredStagePromises[slug];

  const loader = getMobileStageLoader();
  if (!loader || typeof fetch !== 'function') {
    return Promise.resolve(false);
  }

  const stageUrl = resolveViewerRelativeUrl(`../stages/${slug}.glb`);
  const promise = loader.loadAsync(stageUrl).then((gltf) => {
    const authoredRoot = gltf.scene;
    authoredRoot.name = `${slug}_authored_glb`;
    const blend = Number.isFinite(Number(viewerState.roomRealismBlend))
      ? THREE.MathUtils.clamp(Number(viewerState.roomRealismBlend), 0.0, 1.0)
      : 0.0;

    authoredRoot.traverse((obj) => {
      if (!obj || !obj.isMesh) return;
      obj.receiveShadow = true;
      const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
      mats.forEach((m) => {
        if (!m || !m.isMeshStandardMaterial) return;
        const baseR = m.roughness !== undefined ? m.roughness : 0.65;
        if (!m.userData) m.userData = {};
        m.userData.baseRoughness = baseR;
        if (!m.roughnessMap) {
          m.roughness = THREE.MathUtils.lerp(Math.min(0.95, baseR + 0.12), baseR * 0.85, blend);
        }
        const matNameLower = String(m.name || '').toLowerCase();
        if (matNameLower.includes('skyline') || matNameLower.includes('exteriorstreet')) {
          m.envMapIntensity = 0.0;
        } else if (matNameLower.includes('exteriorsilhouette')) {
          m.envMapIntensity = 0.22;
        } else if (matNameLower.includes('veil') || matNameLower.includes('sheer')) {
          m.envMapIntensity = 0.25;
          if (matNameLower.includes('veil') && !m.alphaMap) {
            m.alphaMap = getVeilFeatherAlphaMap();
            m.opacity = Math.min(m.opacity !== undefined ? m.opacity : 0.08, 0.06);
          }
        } else {
          m.envMapIntensity = m.transparent ? 1.15 : 0.92;
        }
        if (m.transparent) {
          m.depthWrite = false;
        }
        stageRealismMaterials.push(m);
        m.needsUpdate = true;
      });
    });

    if (proceduralFallback) {
      proceduralFallback.visible = false;
      const disposedMats = new Set();
      proceduralFallback.traverse((node) => {
        if (node && node.isMesh) {
          if (node.geometry && typeof node.geometry.dispose === 'function') {
            node.geometry.dispose();
          }
          const fmats = node.material ? (Array.isArray(node.material) ? node.material : [node.material]) : [];
          for (const fm of fmats) {
            if (fm && !disposedMats.has(fm)) {
              disposedMats.add(fm);
              if (typeof fm.dispose === 'function') fm.dispose();
            }
          }
        }
      });
      if (disposedMats.size > 0) {
        for (let i = stageRealismMaterials.length - 1; i >= 0; i--) {
          if (disposedMats.has(stageRealismMaterials[i])) {
            stageRealismMaterials.splice(i, 1);
          }
        }
      }
      if (proceduralFallback.parent) {
        proceduralFallback.parent.remove(proceduralFallback);
      }
    }
    parentGroup.add(authoredRoot);
    viewerState[stateFlagKey] = true;
    console.log(`[Room] Upgraded ${slug} stage with authored Draco+KTX2 GLB`);
    return true;
  }).catch((err) => {
    console.warn(`[Room] Keeping procedural fallback for ${slug}:`, err?.message || err);
    delete authoredStagePromises[slug];
    return false;
  });

  authoredStagePromises[slug] = promise;
  return promise;
}

export const VALID_ENVIRONMENT_PRESETS = [
  'Studio Dark',
  'Daylight Sun',
  'Sunset Warmth',
  'Midnight Neon',
  'AR Desk Mode',
];

export const VALID_WORK_PERIODS = ['Auto', 'Morning', 'Noon', 'Sunset', 'Night'];
export const VALID_WEATHER_PRESETS = ['Clear', 'LightRain', 'Snowflakes', 'CherryBlossoms', 'ShootingStars', 'Fireworks'];
export const VALID_ACTIVITIES = ['SeatedIdle', 'WorkingFocus', 'SippingTea', 'BreakStretch', 'GreetingWave', 'ChatListening', 'AsmrHeadRest'];

export const ACTIVITY_CONFIG = {
  SeatedIdle: { clip: 'Seated_Idle_Breathe', fallbackGesture: 'Idle', duration: 0, sitDrape: 1.0, leanDrape: 0.0 },
  WorkingFocus: { clip: 'Seated_Typing_CAD', fallbackGesture: 'Nod', duration: 2.0, sitDrape: 1.0, leanDrape: 0.35 },
  SippingTea: { clip: 'Seated_Sip_Tea', fallbackGesture: 'Idle', duration: 0, sitDrape: 1.0, leanDrape: 0.25 },
  BreakStretch: { clip: 'Seated_Overhead_Stretch_Yawn', fallbackGesture: 'Idle', duration: 0, sitDrape: 1.0, leanDrape: 0.0 },
  GreetingWave: { clip: 'StandUp_Wave_And_Sit', fallbackGesture: 'Wave', duration: 3.0, sitDrape: 0.35, leanDrape: 0.0 },
  ChatListening: { clip: 'Seated_Chat_Listen', fallbackGesture: 'Nod', duration: 1.5, sitDrape: 1.0, leanDrape: 0.20 },
  AsmrHeadRest: { clip: 'Desk_HeadRest_ASMR_Loop', fallbackGesture: 'Idle', duration: 0, sitDrape: 1.0, leanDrape: 1.0 },
};

export const LIGHT_TRANSITION_DURATION = 0.55;

/**
 * Matches an arbitrary string token against an enum whitelist using separator-insensitive comparison.
 * @param {string} raw
 * @param {string[]} validList
 * @param {string} fallback
 * @returns {string}
 */
export function matchBridgeEnum(raw, validList, fallback) {
  const norm = String(raw || '').trim().replace(/[\s_-]+/g, '').toLowerCase();
  if (!norm) return fallback;
  for (const item of validList) {
    if (item.replace(/[\s_-]+/g, '').toLowerCase() === norm) {
      return item;
    }
  }
  return fallback;
}

/**
 * Applies a Mellow companion activity clip and skirt/torso drape morphs.
 * @param {string} activity
 */
export function applyActivityState(activity) {
  viewerState.currentActivity = matchBridgeEnum(activity, VALID_ACTIVITIES, 'SeatedIdle');
  if (viewerState.currentActivity === 'AsmrHeadRest' && typeof viewerState.cancelArWalkFn === 'function') {
    viewerState.cancelArWalkFn(true);
  }
  const cfg = ACTIVITY_CONFIG[viewerState.currentActivity] || ACTIVITY_CONFIG.SeatedIdle;
  morphTargetsGoal['Sit_Chair_Drape'] = cfg.sitDrape;
  morphTargetsGoal['Lean_Desk_Drape'] = cfg.leanDrape;
  if (animationActions[cfg.clip] && typeof viewerState.fadeToActionFn === 'function') {
    viewerState.activeGesture = cfg.fallbackGesture;
    viewerState.gestureAutoResetTimer = 0;
    viewerState.fadeToActionFn(cfg.clip, 0.28);
  } else if (typeof window !== 'undefined' && window.CompanionBridge && typeof window.CompanionBridge.setGesture === 'function') {
    window.CompanionBridge.setGesture(cfg.fallbackGesture, cfg.duration);
    morphTargetsGoal['Sit_Chair_Drape'] = cfg.sitDrape;
    morphTargetsGoal['Lean_Desk_Drape'] = cfg.leanDrape;
  }
  if (typeof viewerState.onWardrobeActivityChangedFn === 'function') {
    viewerState.onWardrobeActivityChangedFn();
  }
}

function cloneLightingState(src) {
  return {
    hemiColor: src.hemiColor.clone(),
    hemiGround: src.hemiGround.clone(),
    hemiIntensity: src.hemiIntensity,
    keyColor: src.keyColor.clone(),
    keyIntensity: src.keyIntensity,
    keyPos: src.keyPos.clone(),
    fillColor: src.fillColor.clone(),
    fillIntensity: src.fillIntensity,
    fillPos: src.fillPos.clone(),
    rimColor: src.rimColor.clone(),
    rimIntensity: src.rimIntensity,
    rimPos: src.rimPos.clone(),
  };
}

export function computeEffectiveLightingState(baseState) {
  const effective = cloneLightingState(baseState);
  if (viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode') {
    const est = viewerState.arLightEstimate;
    if (est && est.active) {
      const luxNorm = Number.isFinite(est.luxNormalized) ? THREE.MathUtils.clamp(est.luxNormalized, 0.0, 1.0) : 0.5;
      const luxScale = THREE.MathUtils.lerp(0.65, 1.35, luxNorm);
      const arTint = new THREE.Color(
        Number.isFinite(est.r) ? THREE.MathUtils.clamp(est.r, 0.75, 1.25) : 1.0,
        Number.isFinite(est.g) ? THREE.MathUtils.clamp(est.g, 0.75, 1.25) : 1.0,
        Number.isFinite(est.b) ? THREE.MathUtils.clamp(est.b, 0.75, 1.25) : 1.0
      );
      effective.hemiColor.multiply(arTint);
      effective.keyColor.multiply(arTint);
      effective.fillColor.lerp(arTint, 0.35);
      effective.hemiIntensity = THREE.MathUtils.clamp(effective.hemiIntensity * luxScale, 0.55, 2.2);
      effective.keyIntensity = THREE.MathUtils.clamp(effective.keyIntensity * luxScale, 0.60, 2.4);
      effective.fillIntensity = THREE.MathUtils.clamp(effective.fillIntensity * luxScale, 0.25, 1.4);
    }
    return effective;
  }

  if (viewerState.currentWorkPeriod !== 'Auto') {
    const moodTweaks = {
      Morning: { keyTint: 0xfff3df, rimTint: 0xfde68a, keyScale: 1.05, rimScale: 0.92 },
      Noon: { keyTint: 0xffffff, rimTint: 0x93c5fd, keyScale: 1.08, rimScale: 0.90 },
      Sunset: { keyTint: 0xfdba74, rimTint: 0xf59e0b, keyScale: 0.96, rimScale: 1.15 },
      Night: { keyTint: 0xbfdbfe, rimTint: 0x67e8f9, keyScale: 0.85, rimScale: 1.20 },
    };
    const tweak = moodTweaks[viewerState.currentWorkPeriod];
    if (tweak) {
      effective.keyColor.lerp(new THREE.Color(tweak.keyTint), 0.35);
      effective.rimColor.lerp(new THREE.Color(tweak.rimTint), 0.40);
      effective.keyIntensity = THREE.MathUtils.clamp(effective.keyIntensity * tweak.keyScale, 0.5, 2.2);
      effective.rimIntensity = THREE.MathUtils.clamp(effective.rimIntensity * tweak.rimScale, 0.3, 2.0);
    }
  }

  if (viewerState.currentWeatherPreset === 'LightRain') {
    effective.rimColor.lerp(new THREE.Color(0x60a5fa), 0.25);
  } else if (viewerState.currentWeatherPreset === 'CherryBlossoms') {
    effective.rimColor.lerp(new THREE.Color(0xf9a8d4), 0.25);
  } else if (viewerState.currentWeatherPreset === 'Snowflakes') {
    effective.rimColor.lerp(new THREE.Color(0xe0f2fe), 0.25);
  } else if (viewerState.currentWeatherPreset === 'Fireworks' || viewerState.currentWeatherPreset === 'ShootingStars') {
    effective.rimColor.lerp(new THREE.Color(0xfde047), 0.20);
  }

  if (viewerState.currentRoomStage === 'Gaussian Splat Room' && viewerState.gaussianSplatRoomColor) {
    effective.hemiColor.lerp(viewerState.gaussianSplatRoomColor, 0.42);
    effective.fillColor.lerp(viewerState.gaussianSplatRoomColor, 0.35);
    effective.rimColor.lerp(viewerState.gaussianSplatRoomColor, 0.30);
  }

  return effective;
}

function captureCurrentLightingState() {
  const { hemiLight, keyLight, fillLight, rimLight } = sceneContext;
  if (!hemiLight || !keyLight || !fillLight || !rimLight) return null;
  return {
    hemiColor: hemiLight.color.clone(),
    hemiGround: hemiLight.groundColor.clone(),
    hemiIntensity: hemiLight.intensity,
    keyColor: keyLight.color.clone(),
    keyIntensity: keyLight.intensity,
    keyPos: keyLight.position.clone(),
    fillColor: fillLight.color.clone(),
    fillIntensity: fillLight.intensity,
    fillPos: fillLight.position.clone(),
    rimColor: rimLight.color.clone(),
    rimIntensity: rimLight.intensity,
    rimPos: rimLight.position.clone(),
  };
}

function applyLightingInstant(goal) {
  const { hemiLight, keyLight, fillLight, rimLight } = sceneContext;
  if (!hemiLight || !keyLight || !fillLight || !rimLight || !goal) return;
  hemiLight.color.copy(goal.hemiColor);
  hemiLight.groundColor.copy(goal.hemiGround);
  hemiLight.intensity = goal.hemiIntensity;
  keyLight.color.copy(goal.keyColor);
  keyLight.intensity = goal.keyIntensity;
  keyLight.position.copy(goal.keyPos);
  fillLight.color.copy(goal.fillColor);
  fillLight.intensity = goal.fillIntensity;
  fillLight.position.copy(goal.fillPos);
  rimLight.color.copy(goal.rimColor);
  rimLight.intensity = goal.rimIntensity;
  rimLight.position.copy(goal.rimPos);
}

export function recomputeLightingGoal() {
  if (!viewerState.baseEnvironmentLighting || viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode') return;
  const current = captureCurrentLightingState();
  if (!current) return;
  viewerState.lightStartState = current;
  viewerState.lightGoalState = computeEffectiveLightingState(viewerState.baseEnvironmentLighting);
  viewerState.lightTransitionElapsed = 0;
}

function syncAnimeWorkPeriodShadeOnActiveModels() {
  const slot0Profile = viewerState.groupDance?.isActive
    ? viewerState.groupDance.slot0ResolvedProfile
    : viewerState.resolvedRenderProfile;
  if (viewerState.currentModelRoot && slot0Profile !== 'SemiRealisticPBR') {
    applyWorkPeriodAnimeShadeTint(
      viewerState.currentModelRoot,
      viewerState.currentWorkPeriod,
      viewerState.currentEnvironmentPreset
    );
  }
  for (const backup of viewerState.groupDance?.backupDancers || []) {
    if (backup && backup.resolvedProfile === 'AnimeToon' && backup.root) {
      applyWorkPeriodAnimeShadeTint(
        backup.root,
        viewerState.currentWorkPeriod,
        viewerState.currentEnvironmentPreset
      );
    }
  }
  if (typeof viewerState.onWardrobeRenderStyleRefreshFn === 'function') {
    viewerState.onWardrobeRenderStyleRefreshFn();
  }
}

/**
 * Updates work period lighting mood.
 * @param {string} period
 */
export function applyWorkPeriodMood(period) {
  viewerState.currentWorkPeriod = matchBridgeEnum(period, VALID_WORK_PERIODS, 'Auto');
  recomputeLightingGoal();
  ensurePbrEnvironment(false);
  syncAnimeWorkPeriodShadeOnActiveModels();
}

/**
 * Updates weather rim-tint lighting mood.
 * @param {string} preset
 */
export function applyWeatherMood(preset) {
  viewerState.currentWeatherPreset = matchBridgeEnum(preset, VALID_WEATHER_PRESETS, 'Clear');
  recomputeLightingGoal();
}

/**
 * Normalizes a 3D room stage string to one of the 7 supported stage names.
 * @param {string} raw
 * @returns {string}
 */
export function normalizeRoomStage(raw) {
  const n = String(raw || '').trim().toLowerCase().replace(/[_-]+/g, ' ');
  if (n.includes('splat') || n.includes('gaussian')) return 'Gaussian Splat Room';
  if (n.includes('balcony')) return 'Night Balcony';
  if (n.includes('loft')) return 'Modern Loft';
  if (n.includes('cafe') || n.includes('bistro')) return 'Cafe Window';
  if (n.includes('stage') || n.includes('minimal') || n.includes('webgl')) return 'Studio Stage';
  if (n.includes('anime') || n.includes('2.5d') || n === 'room') return 'Anime Room';
  return 'Cozy Study Desk';
}

function createStageMesh(geo, colorHex, roughness = 0.72, metalness = 0.06, emissiveHex = 0x000000, emissiveInt = 0.0) {
  const blend = Number.isFinite(Number(viewerState.roomRealismBlend))
    ? THREE.MathUtils.clamp(Number(viewerState.roomRealismBlend), 0.0, 1.0)
    : 0.0;
  const effectiveRoughness = THREE.MathUtils.lerp(Math.min(0.95, roughness + 0.12), roughness * 0.85, blend);
  const mat = new THREE.MeshStandardMaterial({
    color: colorHex,
    roughness: effectiveRoughness,
    metalness,
    emissive: emissiveHex,
    emissiveIntensity: emissiveInt,
  });
  mat.userData.baseRoughness = roughness;
  stageRealismMaterials.push(mat);
  const mesh = new THREE.Mesh(geo, mat);
  mesh.castShadow = true;
  mesh.receiveShadow = true;
  return mesh;
}

/**
 * Lazily builds and caches the procedural Modern Loft stage group.
 * @returns {THREE.Group|null}
 */
export function ensureModernLoftGroup() {
  if (viewerState.modernLoftGroup) {
    if (!viewerState.modernLoftAuthoredLoaded && viewerState.modernLoftGroup.userData?.proceduralFallback) {
      upgradeStageWithAuthoredGlb(
        'modern_loft',
        viewerState.modernLoftGroup,
        viewerState.modernLoftGroup.userData.proceduralFallback,
        'modernLoftAuthoredLoaded'
      );
    }
    return viewerState.modernLoftGroup;
  }
  const g = new THREE.Group();
  g.name = 'ModernLoftStage';
  const fallback = new THREE.Group();
  fallback.name = 'ModernLoftProceduralFallback';
  g.add(fallback);
  g.userData.proceduralFallback = fallback;
  const addBox = (w, h, d, x, y, z, col, r = 0.65, m = 0.05, em = 0x000000, emI = 0) => {
    const mesh = createStageMesh(new THREE.BoxGeometry(w, h, d), col, r, m, em, emI);
    mesh.position.set(x, y, z);
    fallback.add(mesh);
    return mesh;
  };
  addBox(7.2, 0.04, 6.2, 0, -0.02, -0.3, 0x997047, 0.58, 0.04);
  addBox(2.8, 0.01, 2.2, 0, 0.005, -0.2, 0xc9c4bb, 0.90, 0.0);
  addBox(3.0, 3.6, 0.08, -2.1, 1.8, -2.2, 0x969da6, 0.85, 0.02);
  addBox(2.8, 0.9, 0.08, 0.75, 0.45, -2.2, 0x969da6, 0.85, 0.02);
  addBox(2.8, 0.95, 0.08, 0.75, 3.12, -2.2, 0x969da6, 0.85, 0.02);
  addBox(1.5, 3.6, 0.08, 2.85, 1.8, -2.2, 0x969da6, 0.85, 0.02);
  addBox(2.75, 2.0, 0.04, 0.75, 1.8, -2.35, 0x84add8, 0.95, 0.0, 0x4b6a94, 0.65);
  for (let i = 0; i < 4; i++) {
    addBox(0.045, 1.86, 0.06, THREE.MathUtils.lerp(-0.55, 2.05, i / 3), 1.78, -2.14, 0x242933, 0.45, 0.65);
  }
  for (let r = 0; r < 3; r++) {
    addBox(2.65, 0.045, 0.06, 0.75, THREE.MathUtils.lerp(0.92, 2.64, r / 2), -2.14, 0x242933, 0.45, 0.65);
  }
  addBox(1.16, 0.045, 0.56, 1.08, 0.74, -1.25, 0x573824, 0.55, 0.06);
  addBox(0.04, 0.72, 0.50, 0.55, 0.36, -1.25, 0x242933, 0.45, 0.65);
  addBox(0.04, 0.72, 0.50, 1.61, 0.36, -1.25, 0x242933, 0.45, 0.65);
  addBox(0.28, 0.04, 0.28, -1.18, 0.02, -1.32, 0xd6b061, 0.32, 0.82);
  addBox(0.032, 1.8, 0.032, -1.18, 0.92, -1.32, 0xd6b061, 0.32, 0.82);
  const shade = createStageMesh(new THREE.CylinderGeometry(0.16, 0.22, 0.22, 18), 0xfaf0d9, 0.75, 0.0, 0x8c703c, 0.55);
  shade.position.set(-1.18, 1.82, -1.32);
  fallback.add(shade);
  const loftLight = new THREE.PointLight(0xffd694, 1.25, 5.2);
  loftLight.position.set(-1.18, 1.72, -1.25);
  g.add(loftLight);

  g.visible = false;
  if (sceneContext.scene) {
    sceneContext.scene.add(g);
  }
  viewerState.modernLoftGroup = g;
  upgradeStageWithAuthoredGlb('modern_loft', g, fallback, 'modernLoftAuthoredLoaded');
  return g;
}

/**
 * Lazily builds and caches the Cafe Window stage group (sync procedural fallback + async authored Draco+KTX2 GLB).
 * @returns {THREE.Group|null}
 */
export function ensureCafeWindowGroup() {
  if (viewerState.cafeWindowGroup) {
    if (!viewerState.cafeWindowAuthoredLoaded && viewerState.cafeWindowGroup.userData?.proceduralFallback) {
      upgradeStageWithAuthoredGlb(
        'cafe_window',
        viewerState.cafeWindowGroup,
        viewerState.cafeWindowGroup.userData.proceduralFallback,
        'cafeWindowAuthoredLoaded'
      );
    }
    return viewerState.cafeWindowGroup;
  }
  const g = new THREE.Group();
  g.name = 'CafeWindowStage';
  const fallback = new THREE.Group();
  fallback.name = 'CafeWindowProceduralFallback';
  g.add(fallback);
  g.userData.proceduralFallback = fallback;
  const addBox = (w, h, d, x, y, z, col, r = 0.65, m = 0.05, em = 0x000000, emI = 0) => {
    const mesh = createStageMesh(new THREE.BoxGeometry(w, h, d), col, r, m, em, emI);
    mesh.position.set(x, y, z);
    fallback.add(mesh);
    return mesh;
  };
  addBox(7.2, 0.04, 6.2, 0, -0.02, -0.3, 0x6b472b, 0.62, 0.04);
  addBox(7.2, 0.88, 0.08, 0, 0.44, -2.18, 0x52331f, 0.58, 0.04);
  addBox(2.5, 2.65, 0.08, -2.35, 2.2, -2.18, 0xe6d9c4, 0.88, 0.0);
  addBox(2.5, 2.65, 0.08, 2.35, 2.2, -2.18, 0xe6d9c4, 0.88, 0.0);
  addBox(2.3, 0.7, 0.08, 0, 3.18, -2.18, 0xe6d9c4, 0.88, 0.0);
  addBox(2.6, 2.15, 0.04, 0, 1.85, -2.5, 0xd68a5c, 0.95, 0.0, 0x734229, 0.65);
  for (let i = 0; i < 6; i++) {
    const orbCol = i % 2 === 0 ? 0xffc75c : 0xfa9e6b;
    const orb = createStageMesh(new THREE.SphereGeometry(0.08 + (i % 2) * 0.04, 12, 12), orbCol, 0.9, 0.0, orbCol, 0.95);
    orb.position.set(THREE.MathUtils.lerp(-0.88, 0.88, i / 5), 1.25 + (i % 3) * 0.34, -2.38);
    fallback.add(orb);
  }
  addBox(2.4, 0.06, 0.16, 0, 0.90, -2.12, 0x52331f, 0.58, 0.04);
  for (let c = 0; c < 3; c++) {
    addBox(0.04, 1.92, 0.05, THREE.MathUtils.lerp(-1.08, 1.08, c / 2), 1.86, -2.12, 0xdbad57, 0.30, 0.85);
  }
  addBox(2.2, 0.04, 0.05, 0, 1.86, -2.12, 0xdbad57, 0.30, 0.85);
  addBox(2.24, 0.07, 0.06, 0, 2.80, -2.12, 0xdbad57, 0.30, 0.85);
  const tableTop = createStageMesh(new THREE.CylinderGeometry(0.34, 0.34, 0.025, 24), 0x855733, 0.48, 0.05);
  tableTop.position.set(0.86, 0.74, -1.12);
  fallback.add(tableTop);
  addBox(0.06, 0.72, 0.06, 0.86, 0.36, -1.12, 0x3b2415, 0.55, 0.1);
  const saucer = createStageMesh(new THREE.CylinderGeometry(0.07, 0.06, 0.01, 18), 0xf5f0e6, 0.25, 0.05);
  saucer.position.set(0.76, 0.76, -1.04);
  fallback.add(saucer);
  const cup = createStageMesh(new THREE.CylinderGeometry(0.042, 0.036, 0.065, 18), 0xf5f0e6, 0.22, 0.05);
  cup.position.set(0.76, 0.795, -1.04);
  fallback.add(cup);
  const pendant = createStageMesh(new THREE.SphereGeometry(0.12, 16, 14), 0xffd170, 0.35, 0.0, 0xd18529, 0.85);
  pendant.position.set(-0.78, 2.08, -1.05);
  fallback.add(pendant);
  const cafeLight = new THREE.PointLight(0xffc266, 1.4, 4.8);
  cafeLight.position.set(-0.78, 1.98, -1.05);
  g.add(cafeLight);

  g.visible = false;
  if (sceneContext.scene) {
    sceneContext.scene.add(g);
  }
  viewerState.cafeWindowGroup = g;
  upgradeStageWithAuthoredGlb('cafe_window', g, fallback, 'cafeWindowAuthoredLoaded');
  return g;
}

/**
 * Lazily builds and caches the Night Balcony stage group (sync procedural fallback + async authored Draco+KTX2 GLB).
 * @returns {THREE.Group|null}
 */
export function ensureNightBalconyGroup() {
  if (viewerState.nightBalconyGroup) {
    if (!viewerState.nightBalconyAuthoredLoaded && viewerState.nightBalconyGroup.userData?.proceduralFallback) {
      upgradeStageWithAuthoredGlb(
        'night_balcony',
        viewerState.nightBalconyGroup,
        viewerState.nightBalconyGroup.userData.proceduralFallback,
        'nightBalconyAuthoredLoaded'
      );
    }
    return viewerState.nightBalconyGroup;
  }
  const g = new THREE.Group();
  g.name = 'NightBalconyStage';
  const fallback = new THREE.Group();
  fallback.name = 'NightBalconyProceduralFallback';
  g.add(fallback);
  g.userData.proceduralFallback = fallback;
  const addBox = (w, h, d, x, y, z, col, r = 0.65, m = 0.05, em = 0x000000, emI = 0) => {
    const mesh = createStageMesh(new THREE.BoxGeometry(w, h, d), col, r, m, em, emI);
    mesh.position.set(x, y, z);
    fallback.add(mesh);
    return mesh;
  };

  // Stone balcony floor, tile seams & perimeter curbs
  addBox(6.8, 0.04, 4.6, 0, -0.02, 0.0, 0x2e3340, 0.74, 0.08);
  for (let ix = -2; ix <= 2; ix++) {
    addBox(0.02, 0.002, 4.5, ix * 1.1, 0.001, 0.0, 0x1c1f29, 0.85, 0.04);
  }
  for (let iz = -1; iz <= 1; iz++) {
    addBox(6.7, 0.002, 0.02, 0.0, 0.001, iz * 1.1, 0x1c1f29, 0.85, 0.04);
  }
  addBox(6.7, 0.11, 0.16, 0, 0.055, -2.18, 0x3d424f, 0.78, 0.06);
  addBox(0.16, 0.11, 4.5, -3.28, 0.055, 0.0, 0x3d424f, 0.78, 0.06);
  addBox(0.16, 0.11, 4.5, 3.28, 0.055, 0.0, 0x3d424f, 0.78, 0.06);

  // Dark iron railings (back & side edges)
  addBox(6.6, 0.045, 0.055, 0, 1.02, -2.18, 0x171a21, 0.45, 0.62);
  addBox(6.56, 0.024, 0.032, 0, 0.56, -2.18, 0x171a21, 0.45, 0.62);
  addBox(6.56, 0.024, 0.032, 0, 0.16, -2.18, 0x171a21, 0.45, 0.62);
  for (let p = -6; p <= 6; p++) {
    const w = p % 3 === 0 ? 0.048 : 0.022;
    addBox(w, 0.92, w, p * 0.52, 0.57, -2.18, 0x171a21, 0.45, 0.62);
  }
  for (const side of [-1, 1]) {
    const sx = side * 3.26;
    addBox(0.055, 0.045, 4.2, sx, 1.02, -0.1, 0x171a21, 0.45, 0.62);
    addBox(0.032, 0.024, 4.16, sx, 0.16, -0.1, 0x171a21, 0.45, 0.62);
    for (let k = 0; k < 5; k++) {
      const pz = THREE.MathUtils.lerp(-2.12, 1.85, k / 4);
      addBox(0.03, 0.92, 0.03, sx, 0.57, pz, 0x171a21, 0.45, 0.62);
    }
  }

  // Tall corner posts & warm fairy string lights
  addBox(0.055, 2.75, 0.055, -2.65, 1.45, -2.16, 0x171a21, 0.45, 0.62);
  addBox(0.055, 2.75, 0.055, 2.65, 1.45, -2.16, 0x171a21, 0.45, 0.62);
  const fairyCount = 11;
  for (let i = 0; i < fairyCount; i++) {
    const u = i / (fairyCount - 1);
    const fx = THREE.MathUtils.lerp(-2.55, 2.55, u);
    const sag = 0.28 * (1 - Math.pow(2 * u - 1, 2));
    const fy = 2.64 - sag;
    const bulb = createStageMesh(new THREE.SphereGeometry(0.034, 10, 10), 0xffd67a, 0.2, 0.0, 0xffb84d, 1.15);
    bulb.position.set(fx, fy, -2.14);
    fallback.add(bulb);
  }

  // Brass/paper balcony lantern + warm PointLight inside the group
  const lx = -2.12;
  const ly = 1.06;
  const lz = -2.06;
  addBox(0.18, 0.03, 0.18, lx, ly + 0.015, lz, 0xc7994d, 0.35, 0.75);
  const lanternBody = createStageMesh(new THREE.CylinderGeometry(0.075, 0.075, 0.22, 16), 0xffdb8f, 0.85, 0.0, 0xf2ad47, 0.95);
  lanternBody.position.set(lx, ly + 0.15, lz);
  fallback.add(lanternBody);
  addBox(0.17, 0.025, 0.17, lx, ly + 0.27, lz, 0xc7994d, 0.35, 0.75);
  const balconyLanternLight = new THREE.PointLight(0xffc76b, 1.55, 6.2);
  balconyLanternLight.position.set(lx + 0.1, ly + 0.24, lz + 0.22);
  g.add(balconyLanternLight);

  // Starry night sky & city horizon silhouettes with warm amber windows
  addBox(16.0, 9.0, 0.1, 0, 2.6, -7.2, 0x0d1430, 0.95, 0.0, 0x0f193d, 0.7);
  for (let s = 0; s < 10; s++) {
    const starCol = s % 3 === 0 ? 0xd1ebff : 0xfff2cc;
    const star = createStageMesh(new THREE.SphereGeometry(0.022 + (s % 3) * 0.008, 8, 8), starCol, 0.2, 0.0, starCol, 1.1);
    star.position.set(THREE.MathUtils.lerp(-5.2, 5.2, ((s * 37) % 10) / 9), 2.65 + ((s * 19) % 7) * 0.36, -7.05);
    fallback.add(star);
  }
  const towers = [
    [-4.8, 1.25, 2.75, -5.8],
    [-3.4, 1.15, 3.45, -6.1],
    [-2.0, 1.3, 2.4, -5.6],
    [-0.6, 1.2, 3.15, -6.2],
    [0.85, 1.35, 2.65, -5.7],
    [2.25, 1.15, 3.6, -6.0],
    [3.65, 1.25, 2.8, -5.8],
    [5.0, 1.3, 3.2, -6.1],
  ];
  towers.forEach(([bx, bw, bh, bz], b) => {
    addBox(bw, bh, 0.25, bx, bh * 0.5 - 0.5, bz, 0x0f1424, 0.9, 0.05);
    const winCol = b % 2 === 0 ? 0xffc25c : 0xf2a34d;
    for (let wy = 0; wy < 3; wy++) {
      const wPosY = 0.65 + wy * 0.52;
      if (wPosY > bh - 0.7) continue;
      const wxOff = ((b + wy) % 2 === 0 ? -0.22 : 0.2) * bw;
      addBox(0.22, 0.12, 0.02, bx + wxOff, wPosY, bz + 0.14, winCol, 0.5, 0.0, winCol, 0.9);
    }
  });

  g.visible = false;
  if (sceneContext.scene) {
    sceneContext.scene.add(g);
  }
  viewerState.nightBalconyGroup = g;
  upgradeStageWithAuthoredGlb('night_balcony', g, fallback, 'nightBalconyAuthoredLoaded');
  return g;
}

/**
 * Synchronizes visibility of the 3D studio room, procedural loft, cafe, night balcony, and Gaussian splat stages.
 */
export function syncRoomStageVisibility() {
  const arHide = viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode';
  const { grid } = sceneContext;
  if (arHide) {
    if (viewerState.studioRoomRoot) viewerState.studioRoomRoot.visible = false;
    if (viewerState.modernLoftGroup) viewerState.modernLoftGroup.visible = false;
    if (viewerState.cafeWindowGroup) viewerState.cafeWindowGroup.visible = false;
    if (viewerState.nightBalconyGroup) viewerState.nightBalconyGroup.visible = false;
    if (viewerState.gaussianSplatGroup) viewerState.gaussianSplatGroup.visible = false;
    if (grid) grid.visible = false;
    return;
  }
  if (viewerState.currentRoomStage === 'Gaussian Splat Room') {
    ensureGaussianSplatGroup();
    if (viewerState.studioRoomRoot) viewerState.studioRoomRoot.visible = false;
    if (viewerState.modernLoftGroup) viewerState.modernLoftGroup.visible = false;
    if (viewerState.cafeWindowGroup) viewerState.cafeWindowGroup.visible = false;
    if (viewerState.nightBalconyGroup) viewerState.nightBalconyGroup.visible = false;
    if (viewerState.gaussianSplatGroup) viewerState.gaussianSplatGroup.visible = true;
    if (grid) grid.visible = false;
  } else if (viewerState.currentRoomStage === 'Modern Loft') {
    ensureModernLoftGroup();
    if (viewerState.studioRoomRoot) viewerState.studioRoomRoot.visible = false;
    if (viewerState.modernLoftGroup) viewerState.modernLoftGroup.visible = true;
    if (viewerState.cafeWindowGroup) viewerState.cafeWindowGroup.visible = false;
    if (viewerState.nightBalconyGroup) viewerState.nightBalconyGroup.visible = false;
    if (viewerState.gaussianSplatGroup) viewerState.gaussianSplatGroup.visible = false;
    if (grid) grid.visible = !arHide;
  } else if (viewerState.currentRoomStage === 'Cafe Window') {
    ensureCafeWindowGroup();
    if (viewerState.studioRoomRoot) viewerState.studioRoomRoot.visible = false;
    if (viewerState.modernLoftGroup) viewerState.modernLoftGroup.visible = false;
    if (viewerState.cafeWindowGroup) viewerState.cafeWindowGroup.visible = true;
    if (viewerState.nightBalconyGroup) viewerState.nightBalconyGroup.visible = false;
    if (viewerState.gaussianSplatGroup) viewerState.gaussianSplatGroup.visible = false;
    if (grid) grid.visible = !arHide;
  } else if (viewerState.currentRoomStage === 'Night Balcony') {
    ensureNightBalconyGroup();
    if (viewerState.studioRoomRoot) viewerState.studioRoomRoot.visible = false;
    if (viewerState.modernLoftGroup) viewerState.modernLoftGroup.visible = false;
    if (viewerState.cafeWindowGroup) viewerState.cafeWindowGroup.visible = false;
    if (viewerState.nightBalconyGroup) viewerState.nightBalconyGroup.visible = true;
    if (viewerState.gaussianSplatGroup) viewerState.gaussianSplatGroup.visible = false;
    if (grid) grid.visible = !arHide;
  } else {
    if (viewerState.studioRoomRoot) viewerState.studioRoomRoot.visible = (viewerState.currentRoomStage !== 'Studio Stage');
    if (viewerState.modernLoftGroup) viewerState.modernLoftGroup.visible = false;
    if (viewerState.cafeWindowGroup) viewerState.cafeWindowGroup.visible = false;
    if (viewerState.nightBalconyGroup) viewerState.nightBalconyGroup.visible = false;
    if (viewerState.gaussianSplatGroup) viewerState.gaussianSplatGroup.visible = false;
    if (grid) grid.visible = !arHide;
  }
}

/**
 * Adjusts stage roughness and anime outline suppression according to `roomRealismBlend` [0..1].
 * @param {number} blend01
 */
export function applyRoomRealismBlend(blend01) {
  const num = Number(blend01);
  viewerState.roomRealismBlend = Number.isFinite(num) ? THREE.MathUtils.clamp(num, 0.0, 1.0) : 0.0;
  for (const m of stageRealismMaterials) {
    if (!m) continue;
    const baseR = m.userData.baseRoughness !== undefined ? m.userData.baseRoughness : 0.65;
    m.roughness = THREE.MathUtils.lerp(Math.min(0.95, baseR + 0.12), baseR * 0.85, viewerState.roomRealismBlend);
    m.needsUpdate = true;
  }
  const allowOutlines = viewerState.outlineEnabled && viewerState.roomRealismBlend < 0.98;
  const slot0Profile = viewerState.groupDance?.isActive
    ? viewerState.groupDance.slot0ResolvedProfile
    : viewerState.resolvedRenderProfile;
  if (slot0Profile !== 'SemiRealisticPBR') {
    mtoonOutlineMaterials.forEach((m) => {
      m.outlineWidthMode = allowOutlines ? (m.userData.defaultOutlineMode || 'worldCoordinates') : 'none';
      m.needsUpdate = true;
    });
  }
  for (const backup of viewerState.groupDance?.backupDancers || []) {
    if (backup && backup.resolvedProfile === 'AnimeToon' && backup.root) {
      updateModelRootOutlines(backup.root, allowOutlines);
    }
  }
}

/**
 * Loads the bundled cozy study desk glTF stage from WebViewAssetLoader.
 */
export async function loadStudioRoom() {
  const roomLoader = new GLTFLoader();
  const roomUrl = 'https://appassets.androidplatform.net/assets/models/miyuki_studio_room.glb';
  try {
    const gltf = await roomLoader.loadAsync(roomUrl);
    viewerState.studioRoomRoot = gltf.scene;
    viewerState.studioRoomRoot.traverse((obj) => {
      if (obj.isMesh) {
        obj.receiveShadow = true;
      }
    });
    if (sceneContext.scene) {
      sceneContext.scene.add(viewerState.studioRoomRoot);
    }
    syncRoomStageVisibility();
    if (typeof viewerState.onStudioRoomLoadedFn === 'function') {
      viewerState.onStudioRoomLoadedFn();
    }
    console.log('[Room] Successfully loaded miyuki_studio_room.glb');
  } catch (err) {
    console.warn('[Room] Failed to load miyuki_studio_room.glb:', err);
  }
}

/**
 * Applies one of the 5 studio lighting & background environment presets.
 * @param {string} preset
 */
export function applyEnvironmentPreset(preset) {
  const clean = (preset || 'Studio Dark').trim();
  let matched = 'Studio Dark';

  for (const p of VALID_ENVIRONMENT_PRESETS) {
    if (
      p.toLowerCase() === clean.toLowerCase() ||
      p.toLowerCase().replace(/\s+/g, '-') === clean.toLowerCase() ||
      p.toLowerCase().replace(/\s+/g, '_') === clean.toLowerCase()
    ) {
      matched = p;
      break;
    }
  }

  viewerState.currentEnvironmentPreset = matched;
  if (matched !== 'AR Desk Mode') {
    viewerState.previousNonArEnvironmentPreset = matched;
    if (viewerState.arLightEstimate) {
      viewerState.arLightEstimate.active = false;
    }
    if (typeof viewerState.cancelArWalkFn === 'function') {
      viewerState.cancelArWalkFn(true);
    }
  }
  viewerState.isArPassthrough = (matched === 'AR Desk Mode');

  syncRoomStageVisibility();

  const { vignetteOverlay, renderer, grid, shadowCatcherPlane } = sceneContext;
  const showNonArGrid = viewerState.currentRoomStage !== 'Gaussian Splat Room';
  if (vignetteOverlay) {
    vignetteOverlay.style.display = matched === 'AR Desk Mode' ? 'none' : 'block';
  }

  let goalLighting;
  if (matched === 'Daylight Sun') {
    viewerState.isArPassthrough = false;
    goalLighting = {
      hemiColor: new THREE.Color(0xfef3c7),
      hemiGround: new THREE.Color(0x94a3b8),
      hemiIntensity: 1.35,
      keyColor: new THREE.Color(0xfffbeb),
      keyIntensity: 1.75,
      keyPos: new THREE.Vector3(2.0, 3.2, 2.2),
      fillColor: new THREE.Color(0xe0f2fe),
      fillIntensity: 0.65,
      fillPos: new THREE.Vector3(-1.5, 1.2, 1.8),
      rimColor: new THREE.Color(0xfef08a),
      rimIntensity: 0.60,
      rimPos: new THREE.Vector3(0, 2.2, -2.4),
    };
    if (typeof document !== 'undefined' && document.body) {
      document.body.style.background = 'linear-gradient(180deg, #38bdf8 0%, #bae6fd 45%, #f0fdf4 100%)';
    }
    if (renderer) renderer.setClearColor(0x000000, 0);
    if (grid) grid.visible = showNonArGrid;
    if (shadowCatcherPlane) shadowCatcherPlane.visible = false;
  } else if (matched === 'Sunset Warmth') {
    viewerState.isArPassthrough = false;
    goalLighting = {
      hemiColor: new THREE.Color(0xfdba74),
      hemiGround: new THREE.Color(0x475569),
      hemiIntensity: 1.25,
      keyColor: new THREE.Color(0xf97316),
      keyIntensity: 1.85,
      keyPos: new THREE.Vector3(2.2, 1.6, 1.6),
      fillColor: new THREE.Color(0xa855f7),
      fillIntensity: 0.75,
      fillPos: new THREE.Vector3(-1.6, 1.4, 1.8),
      rimColor: new THREE.Color(0xfbbf24),
      rimIntensity: 1.20,
      rimPos: new THREE.Vector3(0, 2.0, -2.4),
    };
    if (typeof document !== 'undefined' && document.body) {
      document.body.style.background = 'linear-gradient(180deg, #4c1d95 0%, #9a3412 55%, #7c2d12 100%)';
    }
    if (renderer) renderer.setClearColor(0x000000, 0);
    if (grid) grid.visible = showNonArGrid;
    if (shadowCatcherPlane) shadowCatcherPlane.visible = false;
  } else if (matched === 'Midnight Neon') {
    viewerState.isArPassthrough = false;
    goalLighting = {
      hemiColor: new THREE.Color(0x38bdf8),
      hemiGround: new THREE.Color(0x1e1b4b),
      hemiIntensity: 1.10,
      keyColor: new THREE.Color(0xa855f7),
      keyIntensity: 1.50,
      keyPos: new THREE.Vector3(1.4, 2.0, 2.0),
      fillColor: new THREE.Color(0x06b6d4),
      fillIntensity: 1.10,
      fillPos: new THREE.Vector3(-1.8, 1.5, 1.8),
      rimColor: new THREE.Color(0xf43f5e),
      rimIntensity: 1.55,
      rimPos: new THREE.Vector3(0, 2.0, -2.2),
    };
    if (typeof document !== 'undefined' && document.body) {
      document.body.style.background = 'radial-gradient(circle at 50% 30%, #1e1b4b 0%, #0f172a 60%, #030712 100%)';
    }
    if (renderer) renderer.setClearColor(0x000000, 0);
    if (grid) grid.visible = showNonArGrid;
    if (shadowCatcherPlane) shadowCatcherPlane.visible = false;
  } else if (matched === 'AR Desk Mode') {
    viewerState.isArPassthrough = true;
    goalLighting = {
      hemiColor: new THREE.Color(0xffffff),
      hemiGround: new THREE.Color(0x64748b),
      hemiIntensity: 1.30,
      keyColor: new THREE.Color(0xffffff),
      keyIntensity: 1.45,
      keyPos: new THREE.Vector3(1.2, 2.5, 2.2),
      fillColor: new THREE.Color(0xf1f5f9),
      fillIntensity: 0.55,
      fillPos: new THREE.Vector3(-1.5, 1.5, 1.8),
      rimColor: new THREE.Color(viewerState.isShibaMiyukiActive ? 0x6ee7b7 : 0xe2ecff),
      rimIntensity: 0.65,
      rimPos: new THREE.Vector3(0, 2.2, -2.4),
    };
    if (typeof document !== 'undefined' && document.body) {
      document.body.style.background = 'transparent';
    }
    if (renderer) renderer.setClearColor(0x000000, 0);
    if (grid) grid.visible = false;
    if (shadowCatcherPlane) shadowCatcherPlane.visible = true;
  } else {
    viewerState.isArPassthrough = false;
    goalLighting = {
      hemiColor: new THREE.Color(0xffffff),
      hemiGround: new THREE.Color(0x334155),
      hemiIntensity: 1.25,
      keyColor: new THREE.Color(0xfffaf5),
      keyIntensity: 1.45,
      keyPos: new THREE.Vector3(1.2, 2.2, 2.6),
      fillColor: new THREE.Color(0xdbeafe),
      fillIntensity: 0.75,
      fillPos: new THREE.Vector3(-1.6, 1.5, 2.0),
      rimColor: new THREE.Color(viewerState.isShibaMiyukiActive ? 0x6ee7b7 : 0xe2ecff),
      rimIntensity: 0.85,
      rimPos: new THREE.Vector3(0, 2.2, -2.4),
    };
    if (typeof document !== 'undefined' && document.body) {
      document.body.style.background = 'radial-gradient(circle at 50% 28%, #233152 0%, #111829 62%, #080c15 100%)';
    }
    if (renderer) renderer.setClearColor(0x000000, 0);
    if (grid) grid.visible = showNonArGrid;
    if (shadowCatcherPlane) shadowCatcherPlane.visible = false;
  }

  viewerState.baseEnvironmentLighting = goalLighting;
  const effectiveLighting = computeEffectiveLightingState(viewerState.baseEnvironmentLighting);

  if (!viewerState.hasAppliedInitialLighting) {
    viewerState.hasAppliedInitialLighting = true;
    applyLightingInstant(effectiveLighting);
    viewerState.lightGoalState = null;
  } else {
    viewerState.lightStartState = captureCurrentLightingState();
    viewerState.lightGoalState = effectiveLighting;
    viewerState.lightTransitionElapsed = 0;
  }

  ensurePbrEnvironment(false);
  syncAnimeWorkPeriodShadeOnActiveModels();
}

/**
 * Dual-style render profile solver, PMREM procedural IBL environment, and MToon/MeshPhysicalMaterial conversion.
 * @module pbrStyle
 */
import * as THREE from 'three';
import { RGBELoader } from '../lib/RGBELoader.js';
import { viewerState, mtoonOutlineMaterials } from './state.js';
import { sceneContext } from './scene.js';
import { applyAnimePolishToRoot, isShibaMiyukiAvatar } from './animePolish.js';
import { isModularWardrobeSubtree } from './mathAndDisposeUtils.js';

export const VALID_RENDER_STYLES = ['Auto', 'AnimeToon', 'SemiRealisticPBR'];

export const BUNDLED_HDRI_FILES = {
  Morning: 'HDRI_Morning_Clear.hdr',
  Noon: 'HDRI_Noon_Daylight.hdr',
  Sunset: 'HDRI_Sunset_Golden.hdr',
  Night: 'HDRI_Night_CitySky.hdr',
  MidnightNeon: 'HDRI_Midnight_Neon.hdr',
};

let pmremGenerator = null;
let rgbeLoader = null;
const hdriInFlightPromises = new Map();

function getPmremGenerator(renderer) {
  if (!renderer || typeof renderer.getContext !== 'function') return null;
  if (!pmremGenerator) {
    pmremGenerator = new THREE.PMREMGenerator(renderer);
    if (typeof pmremGenerator.compileEquirectangularShader === 'function') {
      pmremGenerator.compileEquirectangularShader();
    }
  }
  return pmremGenerator;
}

/**
 * Selects the matching bundled 256x128 Radiance `.hdr` file for the active work period / environment preset.
 * @param {string} workPeriod
 * @param {string} envPreset
 * @returns {string}
 */
export function selectBundledHdriFile(workPeriod, envPreset) {
  const period = String(workPeriod || 'Auto');
  const preset = String(envPreset || 'Studio Dark');
  if (period === 'Morning') return BUNDLED_HDRI_FILES.Morning;
  if (period === 'Noon') return BUNDLED_HDRI_FILES.Noon;
  if (period === 'Sunset') return BUNDLED_HDRI_FILES.Sunset;
  if (period === 'Night') return BUNDLED_HDRI_FILES.Night;

  if (preset === 'Daylight Sun' || preset === 'AR Desk Mode') return BUNDLED_HDRI_FILES.Noon;
  if (preset === 'Sunset Warmth') return BUNDLED_HDRI_FILES.Sunset;
  if (preset === 'Midnight Neon') return BUNDLED_HDRI_FILES.MidnightNeon;
  return BUNDLED_HDRI_FILES.Night;
}

function resolveHdriUrl(fileName) {
  if (typeof window !== 'undefined' && window.location && window.location.href && window.location.href !== 'about:blank') {
    try {
      return new URL(`../env/${fileName}`, window.location.href).href;
    } catch (_) {
      // Fall back to relative path
    }
  }
  return `../env/${fileName}`;
}

/**
 * Asynchronously loads and PMREM-convolves a bundled 256x128 Radiance `.hdr` skybox.
 * Cached by filename so preset switches are instant after first load.
 * @param {string} workPeriod
 * @param {string} envPreset
 * @returns {Promise<THREE.Texture|null>}
 */
export async function loadBundledHdriEnvironmentAsync(workPeriod, envPreset) {
  const { renderer } = sceneContext;
  if (!renderer || !renderer.isWebGLRenderer || typeof fetch !== 'function') return null;

  const fileName = selectBundledHdriFile(workPeriod, envPreset);
  const cached = viewerState.hdriEnvCache[fileName];
  if (cached && cached.texture) {
    return cached.texture;
  }

  const gen = getPmremGenerator(renderer);
  if (!gen) return null;

  let loadPromise = hdriInFlightPromises.get(fileName);
  if (!loadPromise) {
    loadPromise = (async () => {
      if (!rgbeLoader) {
        rgbeLoader = new RGBELoader();
        rgbeLoader.setDataType(THREE.HalfFloatType);
      }
      const url = resolveHdriUrl(fileName);
      const hdrTex = await rgbeLoader.loadAsync(url);
      hdrTex.mapping = THREE.EquirectangularReflectionMapping;
      const pmremRT = gen.fromEquirectangular(hdrTex);
      hdrTex.dispose();

      const prev = viewerState.hdriEnvCache[fileName];
      if (prev && prev !== pmremRT && typeof prev.dispose === 'function') {
        prev.dispose();
      }
      viewerState.hdriEnvCache[fileName] = pmremRT;
      return pmremRT;
    })().finally(() => {
      hdriInFlightPromises.delete(fileName);
    });
    hdriInFlightPromises.set(fileName, loadPromise);
  }

  try {
    const pmremRT = await loadPromise;
    if (!pmremRT || !pmremRT.texture) return null;
    return pmremRT.texture;
  } catch (err) {
    console.warn(`[HDRI] Could not load bundled ${fileName}, keeping procedural PMREM:`, err?.message || err);
    return null;
  }
}

/**
 * Normalizes raw render style strings to canonical enum values.
 * @param {string} mode
 * @returns {'Auto'|'AnimeToon'|'SemiRealisticPBR'}
 */
export function normalizeRenderStyleMode(mode) {
  const clean = String(mode || '').trim().toLowerCase().replace(/[^a-z0-9]/g, '');
  if (clean === 'animetoon' || clean === 'anime' || clean === 'animecel' || clean === 'toon') {
    return 'AnimeToon';
  }
  if (clean === 'semirealisticpbr' || clean === 'semirealpbr' || clean === 'pbr' || clean === 'semirealistic') {
    return 'SemiRealisticPBR';
  }
  return 'Auto';
}

/**
 * Computes sky/ground/panel IBL colors for procedural PMREM baking.
 * @param {string} workPeriod
 * @param {string} envPreset
 */
export function getPbrEnvironmentPalette(workPeriod, envPreset) {
  const preset = String(envPreset || 'Studio Dark');
  const period = String(workPeriod || 'Auto');

  if (period === 'Morning') {
    return { top: 0x60a5fa, horizon: 0xfef3c7, ground: 0x3b2f2f, key: 0xfff3df, fill: 0x93c5fd, keyIntensity: 3.4 };
  }
  if (period === 'Noon') {
    return { top: 0x38bdf8, horizon: 0xe0f2fe, ground: 0x334155, key: 0xffffff, fill: 0xbae6fd, keyIntensity: 3.8 };
  }
  if (period === 'Sunset') {
    return { top: 0x4c1d95, horizon: 0xfb923c, ground: 0x2a1816, key: 0xfdba74, fill: 0xc084fc, keyIntensity: 3.6 };
  }
  if (period === 'Night') {
    return { top: 0x090d1a, horizon: 0x1e293b, ground: 0x0b1020, key: 0x93c5fd, fill: 0x22d3ee, keyIntensity: 2.8 };
  }

  if (preset === 'Daylight Sun') {
    return { top: 0x38bdf8, horizon: 0xfef9c3, ground: 0x334155, key: 0xfffbeb, fill: 0xbae6fd, keyIntensity: 3.8 };
  }
  if (preset === 'Sunset Warmth') {
    return { top: 0x4c1d95, horizon: 0xf97316, ground: 0x2e1513, key: 0xfdba74, fill: 0xa855f7, keyIntensity: 3.5 };
  }
  if (preset === 'Midnight Neon') {
    return { top: 0x0b0f26, horizon: 0x312e81, ground: 0x090d16, key: 0xa855f7, fill: 0x22d3ee, keyIntensity: 3.1 };
  }
  if (preset === 'AR Desk Mode') {
    return { top: 0xdbeafe, horizon: 0xf8fafc, ground: 0x475569, key: 0xffffff, fill: 0xe2e8f0, keyIntensity: 3.0 };
  }
  return { top: 0x1e293b, horizon: 0x334155, ground: 0x0f172a, key: 0xfffaf5, fill: 0x93c5fd, keyIntensity: 3.1 };
}

/**
 * Bakes (or returns cached) procedural PMREM HDR/IBL environment texture independent of primary render profile.
 * @param {boolean} forceRebuild
 * @returns {THREE.Texture|null}
 */
export function bakePbrEnvironmentTexture(forceRebuild = false) {
  const { renderer } = sceneContext;
  if (!renderer) return null;

  const splatTintActive =
    viewerState.currentRoomStage === 'Gaussian Splat Room' &&
    !viewerState.isArPassthrough &&
    viewerState.currentEnvironmentPreset !== 'AR Desk Mode' &&
    viewerState.gaussianSplatRoomColor;
  const splatHex = splatTintActive && typeof viewerState.gaussianSplatRoomColor.getHexString === 'function'
    ? viewerState.gaussianSplatRoomColor.getHexString()
    : '';
  // Prefer cached bundled 256x128 HDRI PMREM texture when not in a custom splat room tint
  if (!splatTintActive) {
    const hdriFile = selectBundledHdriFile(viewerState.currentWorkPeriod, viewerState.currentEnvironmentPreset);
    const cachedHdri = viewerState.hdriEnvCache[hdriFile];
    if (cachedHdri && cachedHdri.texture) {
      viewerState.hdriActiveFile = hdriFile;
      return cachedHdri.texture;
    }
  }
  const key = splatHex
    ? `${viewerState.currentWorkPeriod}|${viewerState.currentEnvironmentPreset}|splat:${splatHex}`
    : `${viewerState.currentWorkPeriod}|${viewerState.currentEnvironmentPreset}`;
  if (!forceRebuild && viewerState.pmremEnvTarget && viewerState.pmremBakedKey === key) {
    return viewerState.pmremEnvTarget.texture;
  }

  const gen = getPmremGenerator(renderer);
  if (!gen) return null;

  const pal = getPbrEnvironmentPalette(viewerState.currentWorkPeriod, viewerState.currentEnvironmentPreset);
  const envScene = new THREE.Scene();
  const skyGeo = new THREE.SphereGeometry(12, 24, 16);
  const posAttr = skyGeo.attributes.position;
  const colors = new Float32Array(posAttr.count * 3);
  const topCol = new THREE.Color(pal.top);
  const horCol = new THREE.Color(pal.horizon);
  const gndCol = new THREE.Color(pal.ground);
  if (splatTintActive && viewerState.gaussianSplatRoomColor) {
    horCol.lerp(viewerState.gaussianSplatRoomColor, 0.35);
    gndCol.lerp(viewerState.gaussianSplatRoomColor, 0.25);
  }
  const tmpCol = new THREE.Color();

  for (let i = 0; i < posAttr.count; i++) {
    const ny = THREE.MathUtils.clamp(posAttr.getY(i) / 12.0, -1.0, 1.0);
    if (ny >= 0) {
      tmpCol.copy(horCol).lerp(topCol, Math.pow(ny, 0.75));
    } else {
      tmpCol.copy(horCol).lerp(gndCol, Math.pow(-ny, 0.7));
    }
    colors[i * 3] = tmpCol.r;
    colors[i * 3 + 1] = tmpCol.g;
    colors[i * 3 + 2] = tmpCol.b;
  }
  skyGeo.setAttribute('color', new THREE.BufferAttribute(colors, 3));
  const skyMat = new THREE.MeshBasicMaterial({ vertexColors: true, side: THREE.BackSide });
  const skyMesh = new THREE.Mesh(skyGeo, skyMat);
  envScene.add(skyMesh);

  const panelGeo = new THREE.PlaneGeometry(4.5, 4.5);
  const keyColor = new THREE.Color(pal.key).multiplyScalar(pal.keyIntensity);
  const keyPanelMat = new THREE.MeshBasicMaterial({ color: keyColor, side: THREE.DoubleSide });
  const keyPanel = new THREE.Mesh(panelGeo, keyPanelMat);
  keyPanel.position.set(4.5, 5.2, 4.2);
  keyPanel.lookAt(0, 0, 0);
  envScene.add(keyPanel);

  const fillColor = new THREE.Color(pal.fill).multiplyScalar(1.65);
  const fillPanelMat = new THREE.MeshBasicMaterial({ color: fillColor, side: THREE.DoubleSide });
  const fillPanel = new THREE.Mesh(panelGeo, fillPanelMat);
  fillPanel.position.set(-5.0, 2.4, -3.5);
  fillPanel.lookAt(0, 0, 0);
  envScene.add(fillPanel);

  const nextTarget = gen.fromScene(envScene, 0.035);
  skyGeo.dispose();
  skyMat.dispose();
  panelGeo.dispose();
  keyPanelMat.dispose();
  fillPanelMat.dispose();

  if (viewerState.pmremEnvTarget) {
    viewerState.pmremEnvTarget.dispose();
  }
  viewerState.pmremEnvTarget = nextTarget;
  viewerState.pmremBakedKey = key;
  return viewerState.pmremEnvTarget.texture;
}

/**
 * Ensures a matched bundled HDRI (with instant procedural PMREM fallback) is attached to `scene.environment`.
 * Keeps MToon avatars untouched (MToon ignores `scene.environment`) while giving real specular IBL
 * to Hybrid PBR+MToon VRMs and authored 3D room stages. Preserves `scene.environment === null`
 * during mixed-style Group Dance via `onGroupStyleRefreshFn`.
 * @param {boolean} forceRebuild
 */
export function ensurePbrEnvironment(forceRebuild = false) {
  const { scene, renderer } = sceneContext;
  if (!scene || !renderer) return;
  if (viewerState.groupDance?.isActive && typeof viewerState.onGroupStyleRefreshFn === 'function') {
    viewerState.onGroupStyleRefreshFn(forceRebuild);
    return;
  }

  const targetIntensity = viewerState.resolvedRenderProfile === 'SemiRealisticPBR' ? 0.92 : 0.78;
  const tex = bakePbrEnvironmentTexture(forceRebuild);
  if (tex) {
    scene.environment = tex;
    scene.environmentIntensity = targetIntensity;
  }

  const splatTintActive =
    viewerState.currentRoomStage === 'Gaussian Splat Room' &&
    !viewerState.isArPassthrough &&
    viewerState.currentEnvironmentPreset !== 'AR Desk Mode' &&
    viewerState.gaussianSplatRoomColor;
  if (!splatTintActive) {
    const targetFile = selectBundledHdriFile(viewerState.currentWorkPeriod, viewerState.currentEnvironmentPreset);
    if (!viewerState.hdriEnvCache[targetFile]) {
      loadBundledHdriEnvironmentAsync(viewerState.currentWorkPeriod, viewerState.currentEnvironmentPreset).then((hdriTex) => {
        if (!hdriTex || !sceneContext.scene) return;
        if (viewerState.groupDance?.isActive) {
          if (typeof viewerState.onGroupStyleRefreshFn === 'function') {
            viewerState.onGroupStyleRefreshFn(false);
          }
          return;
        }
        const currentFile = selectBundledHdriFile(viewerState.currentWorkPeriod, viewerState.currentEnvironmentPreset);
        if (currentFile === targetFile) {
          sceneContext.scene.environment = hdriTex;
          sceneContext.scene.environmentIntensity =
            viewerState.resolvedRenderProfile === 'SemiRealisticPBR' ? 0.92 : 0.78;
        }
      });
    }
  }
}

/**
 * Resolves the effective render profile (`AnimeToon` vs `SemiRealisticPBR`) from explicit mode or model materials.
 * @param {object|null} gltf
 * @param {object|null} vrm
 * @param {string} mode
 * @param {THREE.Object3D|null} rootOverride
 * @returns {'AnimeToon'|'SemiRealisticPBR'}
 */
export function detectRenderProfile(gltf, vrm, mode, rootOverride = null) {
  const normalized = normalizeRenderStyleMode(mode);
  if (normalized === 'AnimeToon' || normalized === 'SemiRealisticPBR') {
    return normalized;
  }

  let animeCount = 0;
  let pbrCount = 0;
  const root = rootOverride || viewerState.currentModelRoot || (vrm && vrm.scene) || (gltf && gltf.scene);
  if (root && typeof root.traverse === 'function') {
    root.traverse((obj) => {
      if (!obj || (!obj.isMesh && !obj.isSkinnedMesh) || !obj.material) return;
      if (isModularWardrobeSubtree(obj)) return;
      const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
      mats.forEach((m) => {
        if (!m) return;
        if (m.isMToonMaterial) {
          animeCount++;
        } else {
          pbrCount++;
        }
      });
    });
  }

  if (animeCount === 0 && vrm && vrm.meta) {
    animeCount++;
  }
  if (animeCount > 0) {
    return 'AnimeToon';
  }
  if (pbrCount > 0) {
    return 'SemiRealisticPBR';
  }
  return 'AnimeToon';
}

/**
 * Classifies a material/mesh pair into a surface category for PBR material generation.
 * @param {string} matName
 * @param {string} meshName
 * @returns {'outline'|'lash'|'skin'|'eye'|'hair'|'clothing'}
 */
export function classifyPbrSurface(matName, meshName) {
  const matLower = String(matName || '').toLowerCase();
  const combined = `${matLower} ${String(meshName || '').toLowerCase()}`;
  if (combined.includes('outline')) return 'outline';
  if (matLower.includes('eyelash') || matLower.includes('brow') || matLower.includes('lash')) return 'lash';
  if (matLower.includes('face_skin') || matLower.includes('body_skin') || (matLower.includes('skin') && !matLower.includes('face_eye'))) return 'skin';
  if (matLower.includes('face_eye') || matLower.includes('cornea') || matLower.includes('sclera') || (combined.includes('eye') && !matLower.includes('skin'))) return 'eye';
  const isMaterialMetalOrFootwear =
    !matLower.includes('hair_boots') && (
      matLower.includes('metal') ||
      matLower.includes('gold') ||
      matLower.includes('brass') ||
      matLower.includes('silver') ||
      matLower.includes('buckle') ||
      matLower.includes('zipper') ||
      matLower.includes('tassel') ||
      matLower.includes('hairpin') ||
      matLower.includes('crest') ||
      matLower.includes('boot') ||
      matLower.includes('shoe') ||
      matLower.includes('leather')
    );
  if (isMaterialMetalOrFootwear) return 'clothing';
  if (combined.includes('hair') || combined.includes('bang') || combined.includes('ahoge') || combined.includes('twin')) return 'hair';
  if (combined.includes('skin') || combined.includes('face') || combined.includes('body') || combined.includes('hand') || combined.includes('leg')) return 'skin';
  return 'clothing';
}

/**
 * Converts a source MToon or standard material into a calibrated THREE.MeshPhysicalMaterial.
 * @param {THREE.Material} srcMat
 * @param {string} meshName
 * @returns {THREE.Material}
 */
export function createPhysicalMaterialFromSource(srcMat, meshName) {
  if (!srcMat) return srcMat;
  const surface = classifyPbrSurface(srcMat.name, meshName);
  if (srcMat.isOutline || surface === 'outline') {
    return new THREE.MeshBasicMaterial({ visible: false });
  }
  // Source untinted base color/emissive when Live Fabric Studio has mutated srcMat in place
  const fabricSnap = srcMat.userData && srcMat.userData._fabricBaseSnapshot;
  const srcBaseColor = (fabricSnap && fabricSnap.color) ? fabricSnap.color : srcMat.color;
  const srcBaseEmissive = (fabricSnap && fabricSnap.emissive) ? fabricSnap.emissive : srcMat.emissive;
  const baseColor = srcBaseColor ? srcBaseColor.clone() : new THREE.Color(0xffffff);
  const srcAlpha = (srcMat.uniforms && srcMat.uniforms.colorAlpha && srcMat.uniforms.colorAlpha.value !== undefined)
    ? srcMat.uniforms.colorAlpha.value
    : (srcMat.opacity !== undefined ? srcMat.opacity : 1.0);
  const params = {
    name: `${srcMat.name || 'mat'}_PBR`,
    color: baseColor,
    map: srcMat.map || null,
    normalMap: srcMat.normalMap || null,
    normalScale: srcMat.normalScale ? srcMat.normalScale.clone() : new THREE.Vector2(1, 1),
    roughnessMap: srcMat.roughnessMap || null,
    metalnessMap: srcMat.metalnessMap || null,
    aoMap: srcMat.aoMap || null,
    emissive: srcBaseEmissive ? srcBaseEmissive.clone() : new THREE.Color(0x000000),
    emissiveMap: srcMat.emissiveMap || null,
    emissiveIntensity: srcMat.emissiveIntensity !== undefined ? srcMat.emissiveIntensity : 1.0,
    transparent: Boolean(srcMat.transparent),
    opacity: srcAlpha,
    alphaTest: srcMat.alphaTest || 0,
    depthWrite: srcMat.depthWrite !== undefined ? srcMat.depthWrite : !srcMat.transparent,
    side: srcMat.side !== undefined ? srcMat.side : THREE.FrontSide,
    vertexColors: Boolean(srcMat.vertexColors),
    toneMapped: true,
  };

  if (surface === 'skin') {
    params.roughness = 0.48;
    params.metalness = 0.0;
    params.sheen = 0.52;
    params.sheenRoughness = 0.52;
    params.sheenColor = new THREE.Color(0xffb4a2);
    params.clearcoat = 0.05;
    params.clearcoatRoughness = 0.48;
    params.envMapIntensity = 0.92;
  } else if (surface === 'hair') {
    params.roughness = 0.40;
    params.metalness = 0.04;
    params.sheen = 0.88;
    params.sheenRoughness = 0.30;
    params.sheenColor = new THREE.Color(0xdbeafe);
    params.clearcoat = 0.28;
    params.clearcoatRoughness = 0.26;
    params.envMapIntensity = 0.82;
  } else if (surface === 'eye') {
    params.roughness = 0.06;
    params.metalness = 0.0;
    params.clearcoat = 1.0;
    params.clearcoatRoughness = 0.03;
    params.ior = 1.40;
    params.reflectivity = 0.92;
    params.envMapIntensity = 1.35;
  } else if (surface === 'lash') {
    params.roughness = 0.72;
    params.metalness = 0.0;
    params.sheen = 0.0;
    params.clearcoat = 0.0;
    params.envMapIntensity = 0.45;
  } else {
    const combinedLower = `${String(srcMat.name || '').toLowerCase()} ${String(meshName || '').toLowerCase()}`;
    const isMetal =
      combinedLower.includes('metal') ||
      combinedLower.includes('gold') ||
      combinedLower.includes('brass') ||
      combinedLower.includes('silver') ||
      combinedLower.includes('buckle') ||
      combinedLower.includes('zipper');
    const isLeatherOrTech =
      combinedLower.includes('boot') ||
      combinedLower.includes('shoe') ||
      combinedLower.includes('leather') ||
      combinedLower.includes('headphone');
    const isUniformOrShirt =
      combinedLower.includes('uniform') ||
      combinedLower.includes('dress_shirt') ||
      combinedLower.includes('shirt') ||
      combinedLower.includes('blouse') ||
      combinedLower.includes('collar') ||
      combinedLower.includes('sleeve') ||
      combinedLower.includes('skirt') ||
      combinedLower.includes('ribbon');

    if (isMetal) {
      params.roughness = srcMat.roughness !== undefined ? Math.min(srcMat.roughness, 0.30) : 0.22;
      params.metalness = srcMat.metalness !== undefined ? Math.max(srcMat.metalness, 0.78) : 0.82;
      params.sheen = 0.0;
      params.envMapIntensity = 1.25;
    } else if (isLeatherOrTech) {
      params.roughness = srcMat.roughness !== undefined ? srcMat.roughness : 0.44;
      params.metalness = srcMat.metalness !== undefined ? srcMat.metalness : 0.12;
      params.sheen = 0.08;
      params.sheenRoughness = 0.52;
      params.envMapIntensity = 0.96;
    } else {
      // Round L1 bright-cloth ACES calibration: zero unintended metalness darkening + gentle hemisphere
      // bounce floor matching MiyukiPbrMaterialUtility so white blouses stay pearl-white under ACES.
      params.roughness = srcMat.roughness !== undefined
        ? srcMat.roughness
        : (combinedLower.includes('knit') ? 0.82 : (combinedLower.includes('crystal') ? 0.66 : 0.78));
      params.metalness = 0.0;
      params.sheen = 0.34;
      params.sheenRoughness = 0.62;
      params.sheenColor = new THREE.Color(0xf8fafc);
      params.envMapIntensity = 1.08;
      const srcEmissiveInt = srcMat.emissiveIntensity !== undefined ? srcMat.emissiveIntensity : 1.0;
      const hasCustomEmissive = Boolean(srcMat.emissiveMap) ||
        (srcEmissiveInt > 0.01 &&
          srcMat.emissive &&
          (srcMat.emissive.r > 0.02 || srcMat.emissive.g > 0.02 || srcMat.emissive.b > 0.02));
      if (!hasCustomEmissive && !params.transparent) {
        params.emissiveMap = srcMat.map || null;
        params.emissive = new THREE.Color(isUniformOrShirt ? 0x4e525a : 0x3b3d42);
        params.emissiveIntensity = isUniformOrShirt ? 0.28 : 0.20;
      }
    }
  }

  const physMat = new THREE.MeshPhysicalMaterial(params);
  if (srcMat.alphaMap) physMat.alphaMap = srcMat.alphaMap;
  return physMat;
}

/**
 * Applies Miyuki-scoped MToon rim defaults (plus smooth outlines & face/hair polish) to the target model root.
 * Preserves legacy property fallbacks alongside real `@pixiv/three-vrm` `*Factor` controls.
 * @param {THREE.Object3D|null} rootOverride
 * @param {string} displayName
 */
export function applyAnimeMToonRimDefaults(rootOverride = viewerState.currentModelRoot, displayName = '') {
  if (!rootOverride) return;
  const isMiyuki = isShibaMiyukiAvatar(rootOverride, displayName);
  rootOverride.traverse((obj) => {
    if (!obj || (!obj.isMesh && !obj.isSkinnedMesh) || !obj.material) return;
    if (isModularWardrobeSubtree(obj)) return;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    mats.forEach((m) => {
      if (m && m.isMToonMaterial) {
        const rimHex = isMiyuki ? 0x6ee7b7 : 0xf1f5f9;
        if (m.parametricRimColorFactor && typeof m.parametricRimColorFactor.setHex === 'function') {
          m.parametricRimColorFactor.setHex(rimHex);
        } else if (m.parametricRimColor && typeof m.parametricRimColor.setHex === 'function') {
          m.parametricRimColor.setHex(rimHex);
        }
        if (m.parametricRimFresnelPowerFactor !== undefined) {
          m.parametricRimFresnelPowerFactor = 4.2;
        } else if (m.parametricRimFresnelPower !== undefined) {
          m.parametricRimFresnelPower = 4.2;
        }
        if (m.parametricRimLiftFactor !== undefined) {
          m.parametricRimLiftFactor = 0.08;
        } else if (m.parametricRimLift !== undefined) {
          m.parametricRimLift = 0.08;
        }
        if (m.rimLightingMixFactor !== undefined) {
          m.rimLightingMixFactor = 0.65;
        } else if (m.rimLightingMix !== undefined) {
          m.rimLightingMix = 0.65;
        }
        m.needsUpdate = true;
      } else if (m && (m.isMeshStandardMaterial || m.isMeshPhysicalMaterial)) {
        // Hybrid PBR+MToon VRMs (e.g., ete_aerial_pilot_unity_hybrid_pbr.vrm): preserve full HDRI IBL response
        if (m.envMapIntensity === undefined || m.envMapIntensity < 0.9) {
          m.envMapIntensity = 0.98;
        }
        m.needsUpdate = true;
      }
    });
  });
  applyAnimePolishToRoot(rootOverride, displayName);
}

/**
 * Updates MToon outline width mode on an arbitrary model root without mutating primary global state.
 * @param {THREE.Object3D|null} root
 * @param {boolean} allowOutlines
 */
export function updateModelRootOutlines(root, allowOutlines) {
  if (!root || typeof root.traverse !== 'function') return;
  root.traverse((obj) => {
    if (!obj || (!obj.isMesh && !obj.isSkinnedMesh) || !obj.material) return;
    if (isModularWardrobeSubtree(obj)) return;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    mats.forEach((m) => {
      if (m && m.isMToonMaterial) {
        if (!m.userData) m.userData = {};
        if (!m.userData.defaultOutlineMode && m.outlineWidthMode && m.outlineWidthMode !== 'none') {
          m.userData.defaultOutlineMode = m.outlineWidthMode;
        }
        if (m.userData.defaultOutlineMode) {
          m.outlineWidthMode = allowOutlines ? m.userData.defaultOutlineMode : 'none';
          m.needsUpdate = true;
        }
      }
    });
  });
}

/**
 * Applies a render style (`AnimeToon` or `SemiRealisticPBR`) to a specific model root without mutating primary state.
 * @param {THREE.Object3D|null} root
 * @param {object|null} gltf
 * @param {object|null} vrm
 * @param {string} mode
 * @param {{allowOutlines?: boolean, envMap?: THREE.Texture|null}} options
 * @returns {'AnimeToon'|'SemiRealisticPBR'}
 */
export function applyRenderStyleToModelRoot(
  root,
  gltf,
  vrm,
  mode,
  options = { allowOutlines: true, envMap: null }
) {
  const profile = detectRenderProfile(gltf, vrm, mode, root);
  const allowOutlines = options?.allowOutlines !== false;
  const envMap = options?.envMap || null;

  if (root && typeof root.traverse === 'function') {
    root.traverse((obj) => {
      if (!obj || (!obj.isMesh && !obj.isSkinnedMesh) || !obj.material) return;
      if (isModularWardrobeSubtree(obj)) return;
      if (!obj.userData) obj.userData = {};
      if (!obj.userData._origDualStyleMat) {
        obj.userData._origDualStyleMat = obj.material;
        obj.userData._origDualStyleVisible = obj.visible;
      }

      const meshLower = (obj.name || '').toLowerCase();
      if (profile === 'SemiRealisticPBR') {
        if (!obj.userData._pbrDualStyleMat) {
          const orig = obj.userData._origDualStyleMat;
          obj.userData._pbrDualStyleMat = Array.isArray(orig)
            ? orig.map((m) => createPhysicalMaterialFromSource(m, obj.name))
            : createPhysicalMaterialFromSource(orig, obj.name);
        }
        const pbrMats = Array.isArray(obj.userData._pbrDualStyleMat)
          ? obj.userData._pbrDualStyleMat
          : [obj.userData._pbrDualStyleMat];
        pbrMats.forEach((m) => {
          if (m && m.isMeshPhysicalMaterial) {
            m.envMap = envMap;
            m.needsUpdate = true;
          }
        });
        obj.material = obj.userData._pbrDualStyleMat;
        if (meshLower.includes('outline')) {
          obj.visible = false;
        }
      } else {
        obj.material = obj.userData._origDualStyleMat;
        obj.visible = obj.userData._origDualStyleVisible !== false;
        // Preserve per-material HDRI IBL on Hybrid PBR+MToon VRMs during mixed-style Group Dance,
        // and explicitly clear stale envMap when no envMap is provided.
        const origMats = Array.isArray(obj.material) ? obj.material : [obj.material];
        origMats.forEach((m) => {
          if (m && (m.isMeshStandardMaterial || m.isMeshPhysicalMaterial)) {
            m.envMap = envMap || null;
            if (envMap) {
              m.envMapIntensity = Math.max(m.envMapIntensity || 1.0, 0.95);
            }
            m.needsUpdate = true;
          }
        });
      }
    });

    if (profile === 'AnimeToon') {
      applyAnimeMToonRimDefaults(root, options?.displayName || '');
      updateModelRootOutlines(root, allowOutlines);
    }
  }

  return profile;
}

/**
 * Switches between AnimeToon (NeutralToneMapping) and SemiRealisticPBR (ACESFilmicToneMapping + PMREM IBL).
 * Keeps bundled HDRI IBL active on `scene.environment` in solo mode for authored stages and Hybrid PBR+MToon VRMs.
 * @param {string} mode
 */
export function applyRenderStyleProfile(mode) {
  viewerState.activeRenderStyleMode = normalizeRenderStyleMode(mode);
  if (viewerState.groupDance?.isActive && typeof viewerState.onGroupStyleRefreshFn === 'function') {
    viewerState.onGroupStyleRefreshFn(true);
    return;
  }
  const allowOutlines = viewerState.outlineEnabled && viewerState.roomRealismBlend < 0.98;
  viewerState.resolvedRenderProfile = applyRenderStyleToModelRoot(
    viewerState.currentModelRoot,
    viewerState.currentGLTF,
    viewerState.currentVRM,
    viewerState.activeRenderStyleMode,
    { allowOutlines, envMap: null, displayName: viewerState.currentModelDisplayName }
  );

  const { renderer } = sceneContext;
  if (viewerState.resolvedRenderProfile === 'SemiRealisticPBR') {
    mtoonOutlineMaterials.forEach((m) => {
      m.outlineWidthMode = 'none';
      m.needsUpdate = true;
    });
    if (renderer) {
      renderer.toneMapping = THREE.ACESFilmicToneMapping;
      renderer.toneMappingExposure = 1.08;
    }
    ensurePbrEnvironment(true);
  } else {
    mtoonOutlineMaterials.forEach((m) => {
      m.outlineWidthMode = allowOutlines ? (m.userData.defaultOutlineMode || 'worldCoordinates') : 'none';
      m.needsUpdate = true;
    });
    applyAnimeMToonRimDefaults(viewerState.currentModelRoot, viewerState.currentModelDisplayName);
    if (renderer) {
      renderer.toneMapping = THREE.NeutralToneMapping;
      renderer.toneMappingExposure = 1.05;
    }
    ensurePbrEnvironment(false);
  }
  if (typeof viewerState.onWardrobeRenderStyleRefreshFn === 'function') {
    viewerState.onWardrobeRenderStyleRefreshFn();
  }
  if (typeof viewerState.onLookDevRenderStyleRefreshFn === 'function') {
    viewerState.onLookDevRenderStyleRefreshFn();
  }
  if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
    viewerState.onLumenMirrorRefreshFn();
  }
}

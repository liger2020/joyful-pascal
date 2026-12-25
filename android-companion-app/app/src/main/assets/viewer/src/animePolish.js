/**
 * Anime character shader polish: smooth weld-normal MToon outlines, Miyuki-scoped rim lighting,
 * anime face shadow lift, and procedural hair angel-ring highlight matcap.
 * @module animePolish
 */
import * as THREE from 'three';
import { viewerState } from './state.js';

let cachedHairMatcapTexture = null;

function isModularWardrobeSubtree(obj) {
  let cur = obj;
  while (cur) {
    if (cur.userData && cur.userData.isModularWardrobeLayer) return true;
    if (typeof cur.name === 'string' && cur.name.startsWith('MiyukiModularLayer_')) return true;
    cur = cur.parent;
  }
  return false;
}

/**
 * Returns true if the texture is a viewer-wide shared singleton that must NOT be disposed
 * when unloading an individual avatar root via `VRMUtils.deepDispose`.
 * @param {THREE.Texture|null|undefined} tex
 * @returns {boolean}
 */
export function isSharedAnimePolishTexture(tex) {
  return Boolean(tex && tex === cachedHairMatcapTexture);
}

/**
 * Generates a compact 64x64 procedural anime hair studio highlight matcap texture once.
 * Adds a subtle horizontal silk angel-ring highlight band across dark anime hair.
 * @returns {THREE.DataTexture}
 */
function getAnimeHairHighlightMatcap() {
  if (cachedHairMatcapTexture) return cachedHairMatcapTexture;
  const size = 64;
  const data = new Uint8Array(size * size * 4);
  for (let y = 0; y < size; y++) {
    const ny = (y + 0.5) / size * 2.0 - 1.0; // -1 bottom .. +1 top
    for (let x = 0; x < size; x++) {
      const nx = (x + 0.5) / size * 2.0 - 1.0;
      const r2 = nx * nx + ny * ny;
      const sphereMask = r2 <= 1.0 ? 1.0 : 0.0;
      // Primary horizontal anime halo band slightly above crown center + secondary soft band
      const band1 = Math.exp(-Math.pow((ny - 0.34) / 0.14, 2)) * Math.exp(-Math.pow(nx / 0.78, 2));
      const band2 = Math.exp(-Math.pow((ny + 0.12) / 0.22, 2)) * 0.22;
      const rim = Math.pow(Math.min(1.0, Math.sqrt(Math.max(0.0, r2))), 3.5) * 0.18;
      const val = Math.min(1.0, (band1 * 0.78 + band2 + rim) * sphereMask);
      const idx = (y * size + x) * 4;
      data[idx] = Math.round(Math.min(255, val * 228));
      data[idx + 1] = Math.round(Math.min(255, val * 238));
      data[idx + 2] = Math.round(Math.min(255, val * 255));
      data[idx + 3] = 255;
    }
  }
  const tex = new THREE.DataTexture(data, size, size, THREE.RGBAFormat);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.minFilter = THREE.LinearFilter;
  tex.magFilter = THREE.LinearFilter;
  tex.generateMipmaps = false;
  tex.needsUpdate = true;
  cachedHairMatcapTexture = tex;
  return tex;
}

/**
 * Determines whether a loaded avatar root belongs to Shiba Miyuki (for mint rim scoping).
 * @param {THREE.Object3D|null} root
 * @param {string} displayName
 * @returns {boolean}
 */
export function isShibaMiyukiAvatar(root, displayName = '') {
  const lowerName = String(displayName || viewerState.currentModelDisplayName || '').toLowerCase();
  if (lowerName.includes('miyuki')) return true;
  if (!root || typeof root.traverse !== 'function') return false;
  let found = false;
  root.traverse((obj) => {
    if (found || !obj || isModularWardrobeSubtree(obj)) return;
    const objName = String(obj.name || '').toLowerCase();
    if (objName.includes('miyuki')) {
      found = true;
      return;
    }
    const mats = obj.material ? (Array.isArray(obj.material) ? obj.material : [obj.material]) : [];
    for (const m of mats) {
      if (m && String(m.name || '').toLowerCase().includes('miyuki')) {
        found = true;
        return;
      }
    }
  });
  return found;
}

/**
 * Computes position-welded smooth vertex normals into an auxiliary `aSmoothNormal` attribute
 * so back-face extruded MToon outlines never split at UV/hard-edge seams.
 * @param {THREE.BufferGeometry} geometry
 * @returns {boolean}
 */
export function buildWeldedSmoothNormals(geometry) {
  if (!geometry || !geometry.attributes || !geometry.attributes.position || !geometry.attributes.normal) {
    return false;
  }
  if (geometry.userData && geometry.userData._hasSmoothOutlineNormal && geometry.attributes.aSmoothNormal) {
    return true;
  }

  const pos = geometry.attributes.position;
  const norm = geometry.attributes.normal;
  const count = pos.count;
  if (count <= 0) return false;

  const accum = new Map();
  const keys = new Array(count);

  for (let i = 0; i < count; i++) {
    const qx = Math.round(pos.getX(i) * 2000);
    const qy = Math.round(pos.getY(i) * 2000);
    const qz = Math.round(pos.getZ(i) * 2000);
    const key = `${qx},${qy},${qz}`;
    keys[i] = key;
    let entry = accum.get(key);
    if (!entry) {
      entry = [0, 0, 0];
      accum.set(key, entry);
    }
    entry[0] += norm.getX(i);
    entry[1] += norm.getY(i);
    entry[2] += norm.getZ(i);
  }

  const smooth = new Float32Array(count * 3);
  for (let i = 0; i < count; i++) {
    const entry = accum.get(keys[i]);
    const nx = entry[0];
    const ny = entry[1];
    const nz = entry[2];
    const len = Math.hypot(nx, ny, nz);
    const i3 = i * 3;
    if (len > 1e-6) {
      smooth[i3] = nx / len;
      smooth[i3 + 1] = ny / len;
      smooth[i3 + 2] = nz / len;
    } else {
      smooth[i3] = norm.getX(i);
      smooth[i3 + 1] = norm.getY(i);
      smooth[i3 + 2] = norm.getZ(i);
    }
  }

  geometry.setAttribute('aSmoothNormal', new THREE.BufferAttribute(smooth, 3));
  if (!geometry.userData) geometry.userData = {};
  geometry.userData._hasSmoothOutlineNormal = true;
  return true;
}

/**
 * Patches an MToon outline material's vertex shader to extrude along `aSmoothNormal`
 * while preserving full skinning and morph target deformations.
 * @param {THREE.Material} outlineMat
 */
function patchOutlineMaterialSmoothNormals(outlineMat) {
  if (!outlineMat || !outlineMat.isMToonMaterial || !outlineMat.isOutline) return;
  if (!outlineMat.userData) outlineMat.userData = {};
  if (outlineMat.userData._smoothOutlinePatched) return;

  const prevOnBeforeCompile = outlineMat.onBeforeCompile;
  outlineMat.customProgramCacheKey = () => 'miyuki_mtoon_smooth_outline_v1';
  outlineMat.onBeforeCompile = (shader, renderer) => {
    if (typeof prevOnBeforeCompile === 'function') {
      prevOnBeforeCompile.call(outlineMat, shader, renderer);
    }
    if (!shader.vertexShader.includes('attribute vec3 aSmoothNormal;')) {
      shader.vertexShader = `attribute vec3 aSmoothNormal;\n${shader.vertexShader}`;
    }
    if (shader.vertexShader.includes('#include <beginnormal_vertex>')) {
      shader.vertexShader = shader.vertexShader.replace(
        '#include <beginnormal_vertex>',
        'vec3 objectNormal = vec3( aSmoothNormal );'
      );
    }
  };
  outlineMat.userData._smoothOutlinePatched = true;
  outlineMat.needsUpdate = true;
}

/**
 * Resolves the active Day / Sunset / Night anime shading band from work period + environment preset.
 * @param {string} workPeriod
 * @param {string} envPreset
 * @returns {'Day'|'Sunset'|'Night'}
 */
export function resolveAnimeTimeOfDayBand(
  workPeriod = viewerState.currentWorkPeriod,
  envPreset = viewerState.currentEnvironmentPreset
) {
  const period = String(workPeriod || 'Auto').trim().toLowerCase();
  if (period === 'morning' || period === 'noon' || period === 'day') return 'Day';
  if (period === 'sunset') return 'Sunset';
  if (period === 'night') return 'Night';

  const preset = String(envPreset || 'Studio Dark').trim().toLowerCase();
  if (preset === 'daylight sun' || preset === 'ar desk mode') return 'Day';
  if (preset === 'sunset warmth') return 'Sunset';
  return 'Night';
}

const ANIME_SHADE_BAND_PALETTES = {
  Day: {
    skin: { hex: 0xf7cdc4, mix: 0.28 },
    hair: { hex: 0x9099cc, mix: 0.20 },
    whiteCloth: { hex: 0xb5c0e3, mix: 0.22 },
    metal: { hex: 0x96a8be, mix: 0.14 },
    clothing: { hex: 0x8ea8b8, mix: 0.16 },
  },
  Sunset: {
    skin: { hex: 0xf6bca6, mix: 0.34 },
    hair: { hex: 0xb084a8, mix: 0.24 },
    whiteCloth: { hex: 0xd9b3c4, mix: 0.26 },
    metal: { hex: 0xbca096, mix: 0.18 },
    clothing: { hex: 0xb59592, mix: 0.22 },
  },
  Night: {
    skin: { hex: 0xc8bede, mix: 0.30 },
    hair: { hex: 0x7a8ecc, mix: 0.24 },
    whiteCloth: { hex: 0x9cabdc, mix: 0.26 },
    metal: { hex: 0x7c90b8, mix: 0.18 },
    clothing: { hex: 0x7a8eb2, mix: 0.22 },
  },
};

const ANIME_OUTLINE_BAND_PALETTES = {
  Day: {
    skin: 0x8c6864,
    hair: 0x465278,
    whiteCloth: 0x7e88a3,
    metal: 0x5c6878,
    clothing: 0x4a6368,
  },
  Sunset: {
    skin: 0x94645c,
    hair: 0x5c4a6b,
    whiteCloth: 0x8e7c8c,
    metal: 0x726460,
    clothing: 0x5e5c5c,
  },
  Night: {
    skin: 0x6e6480,
    hair: 0x3a4870,
    whiteCloth: 0x647498,
    metal: 0x4c5a74,
    clothing: 0x42566e,
  },
};

function classifyAnimePolishSurface(matName, meshName) {
  const matLower = String(matName || '').toLowerCase();
  const meshLower = String(meshName || '').toLowerCase();
  const combined = `${matLower} ${meshLower}`;
  // Never tint delicate emissive/facial detail layers (irises, eye highlights, lashes, brows, blush, mouth)
  const isExcludedFacialDetail =
    matLower.includes('eyelash') ||
    matLower.includes('brow') ||
    matLower.includes('lash') ||
    matLower.includes('eye_highlight') ||
    matLower.includes('face_eye') ||
    matLower.includes('cornea') ||
    matLower.includes('sclera') ||
    matLower.includes('blush') ||
    matLower.includes('mouth') ||
    (matLower.includes('eye') && !matLower.includes('skin'));
  if (isExcludedFacialDetail) return null;

  const isFaceOrSkin =
    matLower.includes('face_skin') ||
    matLower.includes('body_skin') ||
    matLower.includes('nail') ||
    combined.includes('skin') ||
    combined.includes('face');
  if (isFaceOrSkin) return 'skin';

  const isMetallicAccessory =
    !matLower.includes('hair_boots') && (
      matLower.includes('metal') ||
      matLower.includes('gold') ||
      matLower.includes('brass') ||
      matLower.includes('silver') ||
      matLower.includes('tassel') ||
      matLower.includes('hairpin') ||
      matLower.includes('crest')
    );
  if (isMetallicAccessory) return 'metal';

  if (
    !matLower.includes('boots_leather') &&
    (combined.includes('hair') || combined.includes('bang') || combined.includes('ahoge'))
  ) {
    return 'hair';
  }
  if (
    combined.includes('shirt') ||
    combined.includes('blouse') ||
    combined.includes('collar') ||
    combined.includes('sleeve') ||
    combined.includes('white') ||
    combined.includes('ribbon') ||
    combined.includes('sailor') ||
    combined.includes('uniform')
  ) {
    return 'whiteCloth';
  }
  return 'clothing';
}

/**
 * Synchronizes MToon shadow shadeColorFactor and native `@pixiv/three-vrm` MToon outline tinting
 * (`outlineLightingMixFactor = 0.85` + calibrated warm/cool `outlineColorFactor`) with the active
 * Day / Sunset / Night work period. Idempotent across repeated calls via cached base colors.
 * Mutates MToon uniform values directly without triggering shader recompilation.
 * @param {THREE.Object3D|null} root
 * @param {string} workPeriod
 * @param {string} envPreset
 * @returns {'Day'|'Sunset'|'Night'}
 */
export function applyWorkPeriodAnimeShadeTint(
  root,
  workPeriod = viewerState.currentWorkPeriod,
  envPreset = viewerState.currentEnvironmentPreset
) {
  const band = resolveAnimeTimeOfDayBand(workPeriod, envPreset);
  if (!root || typeof root.traverse !== 'function') return band;

  const isMiyuki = isShibaMiyukiAvatar(root);
  const shadePal = ANIME_SHADE_BAND_PALETTES[band] || ANIME_SHADE_BAND_PALETTES.Day;
  const outlinePal = ANIME_OUTLINE_BAND_PALETTES[band] || ANIME_OUTLINE_BAND_PALETTES.Day;

  root.traverse((obj) => {
    if (!obj || (!obj.isMesh && !obj.isSkinnedMesh) || !obj.material) return;
    if (isModularWardrobeSubtree(obj)) return;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    mats.forEach((m) => {
      if (!m || !m.isMToonMaterial) return;
      if (!m.userData) m.userData = {};
      const surf = classifyAnimePolishSurface(m.name, obj.name);
      if (!surf) return;

      if (m.isOutline) {
        if (m.outlineLightingMixFactor !== undefined) {
          m.outlineLightingMixFactor = 0.85;
        }
        if (m.outlineColorFactor && typeof m.outlineColorFactor.setHex === 'function') {
          if (!m.userData._baseOutlineColorFactor && typeof m.outlineColorFactor.clone === 'function') {
            m.userData._baseOutlineColorFactor = m.outlineColorFactor.clone();
          }
          const targetHex = outlinePal[surf] || outlinePal.clothing;
          const base = m.userData._baseOutlineColorFactor;
          const baseLum = base ? (base.r * 0.2126 + base.g * 0.7152 + base.b * 0.0722) : 0;
          if (!isMiyuki && base && baseLum >= 0.25 && typeof m.outlineColorFactor.copy === 'function' && typeof m.outlineColorFactor.lerp === 'function') {
            m.outlineColorFactor.copy(base).lerp(new THREE.Color(targetHex), 0.55);
          } else {
            m.outlineColorFactor.setHex(targetHex);
          }
        }
        return;
      }

      if (m.shadeColorFactor && typeof m.shadeColorFactor.lerp === 'function' && typeof m.shadeColorFactor.copy === 'function') {
        if (!m.userData._baseShadeColorFactor && typeof m.shadeColorFactor.clone === 'function') {
          m.userData._baseShadeColorFactor = m.shadeColorFactor.clone();
        }
        if (m.userData._baseShadeColorFactor) {
          m.shadeColorFactor.copy(m.userData._baseShadeColorFactor);
        }
        const entry = shadePal[surf] || shadePal.clothing;
        m.shadeColorFactor.lerp(new THREE.Color(entry.hex), entry.mix);
        if (typeof m.shadeColorFactor.clone === 'function') {
          m.userData._workPeriodShadeColorFactor = m.shadeColorFactor.clone();
        }
      }
    });
  });
  return band;
}

/**
 * Applies smooth weld-normal outlines, native `@pixiv/three-vrm` outline tinting, real `*Factor` rim
 * parameters (mint scoped strictly to Shiba Miyuki), Day/Sunset/Night shade tinting, and subtle hair
 * highlight sheen to a model root.
 * @param {THREE.Object3D|null} root
 * @param {string} displayName
 */
export function applyAnimePolishToRoot(root, displayName = '') {
  if (!root || typeof root.traverse !== 'function') return;
  const isMiyuki = isShibaMiyukiAvatar(root, displayName);
  const hairMatcap = getAnimeHairHighlightMatcap();

  root.traverse((obj) => {
    if (!obj || (!obj.isMesh && !obj.isSkinnedMesh) || !obj.material) return;
    if (isModularWardrobeSubtree(obj)) return;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    const meshLower = String(obj.name || '').toLowerCase();

    let hasOutlineMat = false;
    for (const m of mats) {
      if (m && m.isMToonMaterial && m.isOutline) {
        hasOutlineMat = true;
        break;
      }
    }
    if (hasOutlineMat && obj.geometry && buildWeldedSmoothNormals(obj.geometry)) {
      mats.forEach((m) => {
        if (m && m.isMToonMaterial && m.isOutline) {
          patchOutlineMaterialSmoothNormals(m);
        }
      });
    }

    mats.forEach((m) => {
      if (!m || !m.isMToonMaterial || m.isOutline) return;
      if (!m.userData) m.userData = {};

      const matLower = String(m.name || '').toLowerCase();
      const combined = `${matLower} ${meshLower}`;
      const isFaceOrSkin =
        (matLower.includes('face_skin') || matLower.includes('body_skin') || combined.includes('skin') || combined.includes('face')) &&
        !matLower.includes('eyelash') &&
        !matLower.includes('eye') &&
        !matLower.includes('brow') &&
        !matLower.includes('blush');
      const isHair = combined.includes('hair') || combined.includes('bang') || combined.includes('ahoge');

      // Real @pixiv/three-vrm MToonMaterial `*Factor` rim controls (subtle stage-lit edge catchlights;
      // low-amplitude values avoid neon wash over dark navy hair or pure white fabric)
      if (m.parametricRimColorFactor && typeof m.parametricRimColorFactor.setHex === 'function') {
        if (isMiyuki) {
          if (isFaceOrSkin) {
            m.parametricRimColorFactor.setHex(0x3a2a26);
          } else if (isHair) {
            m.parametricRimColorFactor.setHex(0x3c628a);
          } else {
            m.parametricRimColorFactor.setHex(0x1f453e);
          }
        } else {
          // Neutral subtle studio rim for non-Miyuki VRMs (zero mint wash)
          m.parametricRimColorFactor.setHex(isFaceOrSkin ? 0x382c28 : 0x333c48);
        }
      }
      if (m.parametricRimFresnelPowerFactor !== undefined) {
        m.parametricRimFresnelPowerFactor = isHair ? 5.2 : (isFaceOrSkin ? 6.5 : 6.0);
      }
      if (m.parametricRimLiftFactor !== undefined) {
        m.parametricRimLiftFactor = isHair ? 0.02 : 0.0;
      }
      if (m.rimLightingMixFactor !== undefined) {
        m.rimLightingMixFactor = 0.85;
      }

      // Anime face shadow lift: prevent muddy dark cheeks under Sunset/Night presets
      if (isFaceOrSkin) {
        if (m.giEqualizationFactor !== undefined && m.giEqualizationFactor < 0.48) {
          m.giEqualizationFactor = 0.48;
        }
        if (m.shadeColorFactor && typeof m.shadeColorFactor.lerp === 'function' && !m.userData._faceShadeLifted) {
          const lum = m.shadeColorFactor.r * 0.2126 + m.shadeColorFactor.g * 0.7152 + m.shadeColorFactor.b * 0.0722;
          if (lum < 0.62) {
            m.shadeColorFactor.lerp(new THREE.Color(0xf6d5cb), 0.24);
          }
          m.userData._faceShadeLifted = true;
        }
      }

      // Anime hair studio highlight band via lightweight procedural matcap (only if author left matcap empty)
      if (isHair && !m.matcapTexture && m.matcapFactor && typeof m.matcapFactor.setHex === 'function') {
        m.matcapTexture = hairMatcap;
        m.matcapFactor.setHex(0x283650);
      }

      m.needsUpdate = true;
    });
  });

  applyWorkPeriodAnimeShadeTint(root, viewerState.currentWorkPeriod, viewerState.currentEnvironmentPreset);
}

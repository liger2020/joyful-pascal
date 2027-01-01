/**
 * Shared pure math, token normalization, modular wardrobe subtree detection,
 * and deterministic Three.js Object3D subtree disposal helpers for Android WebView viewer modules.
 * Strictly a leaf ES module with zero imports (guaranteed acyclic in the static import graph).
 * @module mathAndDisposeUtils
 */

export const DEFAULT_MODULAR_LAYER_PREFIX = 'MiyukiModularLayer_';

/**
 * Coerces a numeric input to a finite number or returns `fallback`.
 * Rejects null, undefined, empty strings, booleans, NaN, and Infinity.
 * @param {*} value
 * @param {number} [fallback=0]
 * @returns {number}
 */
export function sanitizeFinite(value, fallback = 0) {
  if (value === null || value === undefined || value === '' || typeof value === 'boolean') {
    return fallback;
  }
  const n = Number(value);
  return Number.isFinite(n) ? n : fallback;
}

/**
 * Clamps a numeric input into `[minVal, maxVal]`, returning `fallback` (default `minVal`) if non-finite.
 * @param {*} value
 * @param {number} minVal
 * @param {number} maxVal
 * @param {number} [fallback=minVal]
 * @returns {number}
 */
export function clamp(value, minVal, maxVal, fallback = minVal) {
  if (value === null || value === undefined || value === '' || typeof value === 'boolean') {
    return fallback;
  }
  const n = Number(value);
  if (!Number.isFinite(n)) return fallback;
  return n < minVal ? minVal : (n > maxVal ? maxVal : n);
}

/**
 * Clamps a numeric input into `[0.0, 1.0]`, returning `fallback` (default `0.0`) if non-finite.
 * @param {*} value
 * @param {number} [fallback=0.0]
 * @returns {number}
 */
export function clamp01(value, fallback = 0.0) {
  return clamp(value, 0.0, 1.0, fallback);
}

/**
 * Normalizes a bridge/enum token by trimming, stripping whitespace/underscores/hyphens, and lowercasing.
 * @param {*} raw
 * @returns {string}
 */
export function normalizeToken(raw) {
  return String(raw || '').trim().replace(/[\s_-]+/g, '').toLowerCase();
}

/**
 * Returns true if the Three.js Object3D (or any ancestor) belongs to a modular wardrobe layer subtree.
 * @param {object|null|undefined} obj
 * @param {string} [prefix=DEFAULT_MODULAR_LAYER_PREFIX]
 * @returns {boolean}
 */
export function isModularWardrobeSubtree(obj, prefix = DEFAULT_MODULAR_LAYER_PREFIX) {
  let cur = obj;
  while (cur) {
    if (cur.userData && cur.userData.isModularWardrobeLayer) return true;
    if (typeof cur.name === 'string' && cur.name.startsWith(prefix)) return true;
    cur = cur.parent;
  }
  return false;
}

/**
 * Deterministically detaches and disposes all geometries, materials, and optionally textures
 * within a Three.js Object3D subtree without double-disposing shared references.
 * @param {object|null|undefined} rootObj
 * @param {object} [options]
 * @param {boolean} [options.detachFromParent=true]
 * @param {boolean} [options.disposeTextures=true]
 * @param {((tex: object) => boolean)|null} [options.isSharedTexture=null]
 * @param {boolean} [options.clearEnvMap=true]
 * @returns {{ geometries: Set<object>, materials: Set<object>, textures: Set<object> }}
 */
export function disposeObjectSubtree(rootObj, options = {}) {
  const geometries = new Set();
  const materials = new Set();
  const textures = new Set();
  if (!rootObj) {
    return { geometries, materials, textures };
  }

  const {
    detachFromParent = true,
    disposeTextures = true,
    isSharedTexture = null,
    clearEnvMap = true,
  } = options;

  if (detachFromParent && rootObj.parent && typeof rootObj.parent.remove === 'function') {
    rootObj.parent.remove(rootObj);
  }

  if (typeof rootObj.traverse === 'function') {
    rootObj.traverse((node) => {
      if (!node) return;
      if (node.geometry) geometries.add(node.geometry);
      if (node.material) {
        const mats = Array.isArray(node.material) ? node.material : [node.material];
        for (let i = 0; i < mats.length; i++) {
          const m = mats[i];
          if (!m) continue;
          materials.add(m);
          if (clearEnvMap && m.envMap) {
            m.envMap = null;
          }
          if (disposeTextures) {
            for (const prop of Object.keys(m)) {
              if (prop === 'envMap') {
                if (clearEnvMap) m.envMap = null;
                continue;
              }
              const val = m[prop];
              if (val && val.isTexture) {
                if (typeof isSharedTexture === 'function' && isSharedTexture(val)) {
                  m[prop] = null;
                } else {
                  textures.add(val);
                }
              }
            }
          }
        }
      }
    });
  }

  for (const tex of textures) {
    if (typeof tex.dispose === 'function') tex.dispose();
  }
  for (const mat of materials) {
    if (typeof mat.dispose === 'function') mat.dispose();
  }
  for (const geo of geometries) {
    if (typeof geo.dispose === 'function') geo.dispose();
  }
  return { geometries, materials, textures };
}

/**
 * Round 2 (#40 / U7): Ephemeral ARCore Depth Occlusion texture manager &amp; tabletop surface
 * contact sampler for Android Three.js WebGL2, exposing sibling `window.MiyukiMotionDepthBridge`
 * (keeping `window.CompanionBridge` strictly locked at 61 methods).
 * Zero circular ES imports (imports only 'three' and './state.js').
 * @module arDepthOcclusion
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';
import { getMotionMatchingDiagnostics } from './motionMatching.js';

const DEFAULT_W = 64;
const DEFAULT_H = 48;

const depthState = {
  active: false,
  gridWidth: DEFAULT_W,
  gridHeight: DEFAULT_H,
  minRangeM: 0.15,
  maxRangeM: 4.0,
  avatarDepthM: 1.45,
  surfaceHeightY: 0.0,
  normal: [0.0, 1.0, 0.0],
  confidence01: 0.0,
  bytes: new Uint8Array(DEFAULT_W * DEFAULT_H),
  texture: null,
};

function sanitizeFinite(v, fallback = 0) {
  const n = Number(v);
  return Number.isFinite(n) ? n : fallback;
}

function decodeBase64Into(b64, dst) {
  if (!b64 || typeof b64 !== 'string') return 0;
  try {
    const bin = typeof atob === 'function' ? atob(b64) : '';
    const n = Math.min(bin.length, dst.length);
    for (let i = 0; i < n; i++) {
      dst[i] = bin.charCodeAt(i) & 0xff;
    }
    return n;
  } catch (_err) {
    return 0;
  }
}

function ensureDepthTexture(w, h) {
  if (depthState.texture && depthState.gridWidth === w && depthState.gridHeight === h) {
    return depthState.texture;
  }
  if (depthState.texture) {
    depthState.texture.dispose();
    depthState.texture = null;
  }
  depthState.gridWidth = w;
  depthState.gridHeight = h;
  depthState.bytes = new Uint8Array(w * h);
  if (typeof THREE.DataTexture === 'function') {
    const isWebGL2 = Boolean(
      sceneContext && sceneContext.renderer && sceneContext.renderer.capabilities &&
      sceneContext.renderer.capabilities.isWebGL2
    );
    const fmt = isWebGL2 ? THREE.RedFormat : THREE.LuminanceFormat;
    // Use NearestFilter so invalid depth byte 0 never linearly bleeds into valid foreground texels;
    // edge-aware bilateral upsampling runs in GLSL on strictly valid (> 0.002) samples.
    const tex = new THREE.DataTexture(depthState.bytes, w, h, fmt, THREE.UnsignedByteType);
    tex.minFilter = THREE.NearestFilter;
    tex.magFilter = THREE.NearestFilter;
    tex.wrapS = THREE.ClampToEdgeWrapping;
    tex.wrapT = THREE.ClampToEdgeWrapping;
    tex.generateMipmaps = false;
    tex.flipY = true;
    tex.needsUpdate = true;
    depthState.texture = tex;
  }
  return depthState.texture;
}

function syncViewerDepthState() {
  const isAr = Boolean(viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode');
  const enabled = isAr && depthState.active && depthState.confidence01 > 0.05 && Boolean(depthState.texture);
  viewerState.arDepthOcclusion = {
    enabled,
    texture: enabled ? depthState.texture : null,
    gridWidth: depthState.gridWidth,
    gridHeight: depthState.gridHeight,
    minRangeM: depthState.minRangeM,
    maxRangeM: depthState.maxRangeM,
    avatarDepthM: depthState.avatarDepthM,
    surfaceHeightY: depthState.surfaceHeightY,
    normal: depthState.normal.slice(),
    confidence01: depthState.confidence01,
  };
}

export function applyArDepthSurface(cfg) {
  if (!cfg || typeof cfg !== 'object' || !cfg.active) {
    return clearArDepthSurface();
  }
  const w = Math.max(4, Math.min(128, Math.round(sanitizeFinite(cfg.gridWidth, DEFAULT_W))));
  const h = Math.max(4, Math.min(128, Math.round(sanitizeFinite(cfg.gridHeight, DEFAULT_H))));
  const tex = ensureDepthTexture(w, h);

  depthState.minRangeM = THREE.MathUtils.clamp(sanitizeFinite(cfg.minRangeM, 0.15), 0.05, 2.0);
  depthState.maxRangeM = THREE.MathUtils.clamp(sanitizeFinite(cfg.maxRangeM, 4.0), depthState.minRangeM + 0.5, 10.0);
  depthState.avatarDepthM = THREE.MathUtils.clamp(sanitizeFinite(cfg.avatarDepthM, 1.45), 0.35, 4.0);
  depthState.surfaceHeightY = THREE.MathUtils.clamp(sanitizeFinite(cfg.surfaceHeightY, 0.0), -0.45, 0.45);
  depthState.confidence01 = THREE.MathUtils.clamp(sanitizeFinite(cfg.confidence01, 0.0), 0.0, 1.0);

  let nx = sanitizeFinite(cfg.normalX, 0);
  let ny = sanitizeFinite(cfg.normalY, 1);
  let nz = sanitizeFinite(cfg.normalZ, 0);
  const mag = Math.hypot(nx, ny, nz);
  if (mag < 1e-6) { nx = 0; ny = 1; nz = 0; } else { nx /= mag; ny /= mag; nz /= mag; }
  if (ny < 0) { nx = -nx; ny = -ny; nz = -nz; }
  depthState.normal = [nx, ny, nz];

  const decoded = decodeBase64Into(cfg.depthGridBase64, depthState.bytes);
  if (decoded > 0 && tex) {
    tex.needsUpdate = true;
  }
  depthState.active = depthState.confidence01 > 0.05;
  syncViewerDepthState();
  return getArDepthDiagnostics();
}

export function clearArDepthSurface() {
  depthState.active = false;
  depthState.surfaceHeightY = 0.0;
  depthState.normal = [0.0, 1.0, 0.0];
  depthState.confidence01 = 0.0;
  depthState.bytes.fill(0);
  if (depthState.texture) depthState.texture.needsUpdate = true;
  syncViewerDepthState();
  return getArDepthDiagnostics();
}

/**
 * Samples local tabletop surface height &amp; normal at world XZ for Three.js Foot Contact IK.
 */
export function sampleArDepthSurfaceAt(worldX = 0, worldZ = 0) {
  if (!depthState.active || depthState.confidence01 <= 0.05) {
    return { heightY: 0.0, normal: [0.0, 1.0, 0.0], confidence01: 0.0, isValid: false };
  }
  const [nx, ny, nz] = depthState.normal;
  const safeNy = Math.max(0.25, ny);
  const localPlaneY = depthState.surfaceHeightY - ((nx * sanitizeFinite(worldX, 0) + nz * sanitizeFinite(worldZ, 0)) / safeNy);
  return {
    heightY: THREE.MathUtils.clamp(localPlaneY, -0.35, 0.35),
    normal: [nx, ny, nz],
    confidence01: depthState.confidence01,
    isValid: true,
  };
}

export function getArDepthDiagnostics() {
  return {
    depthActive: depthState.active,
    occlusionEnabled: Boolean(viewerState.arDepthOcclusion && viewerState.arDepthOcclusion.enabled),
    gridWidth: depthState.gridWidth,
    gridHeight: depthState.gridHeight,
    surfaceHeightY: depthState.surfaceHeightY,
    normal: depthState.normal.slice(),
    confidence01: depthState.confidence01,
    avatarDepthM: depthState.avatarDepthM,
    motionMatching: getMotionMatchingDiagnostics(),
  };
}

export function disposeArDepthOcclusion() {
  if (depthState.texture) {
    depthState.texture.dispose();
    depthState.texture = null;
  }
  depthState.active = false;
  depthState.surfaceHeightY = 0.0;
  depthState.normal = [0.0, 1.0, 0.0];
  depthState.confidence01 = 0.0;
  depthState.bytes.fill(0);
  viewerState.arDepthOcclusion = { enabled: false, texture: null };
  viewerState.onArDepthModeChangedFn = null;
}

export function registerArDepthHooks() {
  viewerState.onArDepthModeChangedFn = () => {
    syncViewerDepthState();
  };
  syncViewerDepthState();
}

export function installMotionDepthBridge() {
  const api = {
    setArDepthSurface(jsonStr) {
      try {
        const parsed = typeof jsonStr === 'string' ? JSON.parse(jsonStr) : jsonStr;
        return applyArDepthSurface(parsed);
      } catch (_err) {
        return getArDepthDiagnostics();
      }
    },
    clearArDepthSurface() {
      return clearArDepthSurface();
    },
    getDiagnostics() {
      return getArDepthDiagnostics();
    },
  };
  if (typeof window !== 'undefined') {
    window.MiyukiMotionDepthBridge = api;
  }
  return api;
}

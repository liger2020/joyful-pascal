/**
 * Feature #16 (C5) Digital Twin Reality Lock & Wave 3.1 Chameleon Light WebView sibling bridge.
 * Installed on window.MiyukiRealityLockBridge so window.CompanionBridge remains strictly locked at 61 methods.
 * Clamps all ambient RGB tints strictly to [0.82, 1.18] (+/-18% cel-safe gamut) and composes with
 * C14 Mood Weather & F6 Lumen Mirror Light without clobbering.
 * @module realityLock
 */
import { viewerState } from './state.js';
import { clamp, clamp01 } from './mathAndDisposeUtils.js';

export function applyRealityLockStateJson(rawJson) {
  try {
    const parsed = typeof rawJson === 'string' ? JSON.parse(rawJson) : rawJson;
    if (!parsed || typeof parsed !== 'object' || !parsed.active) {
      clearRealityLockState();
      return;
    }
    const w = clamp01(parsed.weight, 0.75);
    const r = clamp(parsed.r, 0.82, 1.18, 1.0);
    const g = clamp(parsed.g, 0.82, 1.18, 1.0);
    const b = clamp(parsed.b, 0.82, 1.18, 1.0);
    // Blend toward clamped tint by weight so downstream multiplicative composition is exact
    viewerState.realityLockActive = w > 0.001;
    viewerState.realityLockWeight = w;
    viewerState.realityLockBounceTint = [
      clamp(1.0 + (r - 1.0) * w, 0.82, 1.18, 1.0),
      clamp(1.0 + (g - 1.0) * w, 0.82, 1.18, 1.0),
      clamp(1.0 + (b - 1.0) * w, 0.82, 1.18, 1.0),
    ];
    if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
      viewerState.onLumenMirrorRefreshFn();
    }
  } catch (_) {
    // Fail-safe ignore malformed payload
  }
}

export function clearRealityLockState() {
  viewerState.realityLockActive = false;
  viewerState.realityLockWeight = 0.0;
  viewerState.realityLockBounceTint = [1.0, 1.0, 1.0];
  if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
    viewerState.onLumenMirrorRefreshFn();
  }
}

export function getRealityLockDiagnostics() {
  const bounds = Array.isArray(viewerState.gaussianSplatBoundsSize)
    ? viewerState.gaussianSplatBoundsSize
    : [3.8, 2.8, 4.0];
  return {
    active: !!viewerState.realityLockActive,
    weight: viewerState.realityLockWeight || 0.0,
    clampedTint: viewerState.realityLockBounceTint ? [...viewerState.realityLockBounceTint] : [1.0, 1.0, 1.0],
    splatBoundsSize: [...bounds],
  };
}

export function installRealityLockBridge() {
  if (typeof window === 'undefined') return;
  window.MiyukiRealityLockBridge = {
    setRealityLockState: applyRealityLockStateJson,
    clearRealityLockState,
    getDiagnostics: getRealityLockDiagnostics,
  };
}

export function disposeRealityLock() {
  clearRealityLockState();
}

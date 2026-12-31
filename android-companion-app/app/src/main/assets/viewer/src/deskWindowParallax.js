/**
 * Feature #21 (F1) Head-Tracked 3D Desk Window & Optional Light-Field Parallax WebView bridge.
 * Installed on window.MiyukiDeskWindow3DBridge so window.CompanionBridge remains strictly locked at 61 methods.
 * Applies exact Kooima off-axis perspective using THREE.Matrix4.makePerspective(left, right, top, bottom, near, far)
 * (note Three.js top-before-bottom argument order!) and strictly restores camera position + projection on yield,
 * resize, clean snapshot capture, or pagehide dispose.
 * @module deskWindowParallax
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';

const MAX_HEAD_X = 0.35;
const MAX_HEAD_Y = 0.25;
const MIN_EYE_Z = 0.25;
const MAX_EYE_Z = 1.50;
const NOMINAL_DIST = 0.60;
const MIN_ASPECT = 0.35;
const MAX_ASPECT = 4.0;
const MAX_SHIFT_FRAC_X = 0.72;
const MAX_SHIFT_FRAC_Y = 0.65;
const HOLO_CHALK_SCALE = 0.50;

const _appliedWorldOffset = new THREE.Vector3();
const _lastAppliedCamPos = new THREE.Vector3();
const _camRight = new THREE.Vector3();
const _camUp = new THREE.Vector3();
const _camForward = new THREE.Vector3();
const _desiredWorldOffset = new THREE.Vector3();

let _hasApplied = false;
let _suspendedForSnapshot = false;
let _state = {
  active: false,
  mode: 0,
  dx: 0,
  dy: 0,
  dz: NOMINAL_DIST,
  ipdMm: 50,
};
let _lastFrustum = null;
let _lastYieldReason = 'Disabled';

function sanitizeFinite(v, minVal, maxVal, fallback) {
  if (typeof v !== 'number' || !Number.isFinite(v)) return fallback;
  if (v < minVal) return minVal;
  if (v > maxVal) return maxVal;
  return v;
}

export function solveKooimaFrustumJs(dx, dy, dz, fovDeg, aspect, near, far, convDist) {
  const safeFov = sanitizeFinite(fovDeg, 12, 90, 28);
  const safeAspect = sanitizeFinite(aspect, MIN_ASPECT, MAX_ASPECT, 16 / 9);
  const safeNear = sanitizeFinite(near, 0.01, 2.0, 0.05);
  const safeFar = sanitizeFinite(far, safeNear + 1, 1000, 50);
  const safeConv = sanitizeFinite(convDist, Math.max(0.35, safeNear + 0.20), 10, 1.5);

  const safeDx = sanitizeFinite(dx, -MAX_HEAD_X, MAX_HEAD_X, 0);
  const safeDy = sanitizeFinite(dy, -MAX_HEAD_Y, MAX_HEAD_Y, 0);
  const safeD = sanitizeFinite(dz, Math.max(MIN_EYE_Z, safeNear + 0.15), MAX_EYE_Z, NOMINAL_DIST);

  const halfH = safeConv * Math.tan((safeFov * 0.5) * Math.PI / 180.0);
  const halfW = halfH * safeAspect;
  const unitRatio = safeConv / NOMINAL_DIST;

  const ex = THREE.MathUtils.clamp(safeDx * unitRatio, -halfW * MAX_SHIFT_FRAC_X, halfW * MAX_SHIFT_FRAC_X);
  const ey = THREE.MathUtils.clamp(safeDy * unitRatio, -halfH * MAX_SHIFT_FRAC_Y, halfH * MAX_SHIFT_FRAC_Y);
  const ez = Math.max(safeNear + 0.15, safeConv * (safeD / NOMINAL_DIST));

  const nearOverEz = safeNear / ez;
  const left = (-halfW - ex) * nearOverEz;
  const right = (halfW - ex) * nearOverEz;
  const bottom = (-halfH - ey) * nearOverEz;
  const top = (halfH - ey) * nearOverEz;

  return {
    left,
    right,
    bottom,
    top,
    near: safeNear,
    far: safeFar,
    eyeOffsetLocal: { x: ex, y: ey, z: safeConv - ez },
  };
}

function evaluateYieldReason() {
  if (!_state.active || _state.mode === 0) return 'Disabled';
  if (_suspendedForSnapshot) return 'CleanSnapshot';
  if (viewerState.currentActivity === 'AsmrHeadRest') return 'AsmrHeadRest';
  if (viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode') return 'ArPassthrough';
  if (viewerState.cinemaCameraOverride) return 'CinemaCamera';
  if (
    viewerState.isVrmaDanceActive ||
    viewerState.isSoloPracticeDanceActive ||
    (viewerState.groupDance && viewerState.groupDance.isActive)
  ) {
    return 'DanceMode';
  }
  return '';
}

export function restoreBaseCameraBeforeControls() {
  const { camera } = sceneContext;
  if (!_hasApplied || !camera) return;
  if (camera.position.distanceToSquared(_lastAppliedCamPos) <= 1e-4) {
    camera.position.sub(_appliedWorldOffset);
  }
  _appliedWorldOffset.set(0, 0, 0);
  _hasApplied = false;
  camera.updateProjectionMatrix();
}

export function applyDeskWindow3DPostControls() {
  const { camera, controls } = sceneContext;
  if (!camera) return;

  const yieldReason = evaluateYieldReason();
  if (yieldReason) {
    _lastYieldReason = yieldReason;
    _lastFrustum = null;
    if (_hasApplied) {
      restoreBaseCameraBeforeControls();
    }
    return;
  }

  restoreBaseCameraBeforeControls();

  const convDist = controls && controls.target
    ? camera.position.distanceTo(controls.target)
    : 1.58;
  const holoScale = viewerState.holoChalkVisible ? HOLO_CHALK_SCALE : 1.0;

  const frustum = solveKooimaFrustumJs(
    _state.dx * holoScale,
    _state.dy * holoScale,
    _state.dz,
    camera.fov,
    camera.aspect,
    camera.near,
    camera.far,
    convDist
  );

  // Extract camera local axes in world space (Three.js camera forward is -Z)
  camera.updateMatrixWorld(true);
  _camRight.set(1, 0, 0).applyQuaternion(camera.quaternion).normalize();
  _camUp.set(0, 1, 0).applyQuaternion(camera.quaternion).normalize();
  _camForward.set(0, 0, -1).applyQuaternion(camera.quaternion).normalize();

  _desiredWorldOffset
    .set(0, 0, 0)
    .addScaledVector(_camRight, frustum.eyeOffsetLocal.x)
    .addScaledVector(_camUp, frustum.eyeOffsetLocal.y)
    .addScaledVector(_camForward, frustum.eyeOffsetLocal.z);

  camera.position.add(_desiredWorldOffset);
  // CRITICAL Three.js arg order: makePerspective(left, right, top, bottom, near, far)
  camera.projectionMatrix.makePerspective(
    frustum.left,
    frustum.right,
    frustum.top,
    frustum.bottom,
    frustum.near,
    frustum.far
  );
  camera.projectionMatrixInverse.copy(camera.projectionMatrix).invert();

  _appliedWorldOffset.copy(_desiredWorldOffset);
  _lastAppliedCamPos.copy(camera.position);
  _hasApplied = true;
  _lastFrustum = frustum;
  _lastYieldReason = '';
}

export function suspendDeskWindow3DForCleanSnapshot() {
  _suspendedForSnapshot = true;
  restoreBaseCameraBeforeControls();
}

export function resumeDeskWindow3DAfterCleanSnapshot() {
  _suspendedForSnapshot = false;
}

export function applyDeskWindow3DStateJson(rawJson) {
  try {
    const parsed = typeof rawJson === 'string' ? JSON.parse(rawJson) : rawJson;
    if (!parsed || typeof parsed !== 'object' || !parsed.active) {
      clearDeskWindow3DState();
      return;
    }
    const mode = typeof parsed.mode === 'number' && Number.isFinite(parsed.mode)
      ? Math.max(0, Math.min(4, Math.round(parsed.mode)))
      : 1;
    if (mode === 0) {
      clearDeskWindow3DState();
      return;
    }
    _state = {
      active: true,
      mode,
      dx: sanitizeFinite(parsed.dx, -MAX_HEAD_X, MAX_HEAD_X, 0),
      dy: sanitizeFinite(parsed.dy, -MAX_HEAD_Y, MAX_HEAD_Y, 0),
      dz: sanitizeFinite(parsed.dz, MIN_EYE_Z, MAX_EYE_Z, NOMINAL_DIST),
      ipdMm: sanitizeFinite(parsed.ipdMm, 25, 65, 50),
    };
  } catch (_) {
    // Fail-safe ignore malformed payload
  }
}

export function clearDeskWindow3DState() {
  _state = { active: false, mode: 0, dx: 0, dy: 0, dz: NOMINAL_DIST, ipdMm: 50 };
  _lastFrustum = null;
  _lastYieldReason = 'Disabled';
  restoreBaseCameraBeforeControls();
}

export function getDeskWindow3DDiagnostics() {
  return {
    active: _hasApplied,
    requestedActive: _state.active,
    mode: _state.mode,
    yieldReason: _lastYieldReason,
    frustum: _lastFrustum ? { ..._lastFrustum } : null,
  };
}

export function installDeskWindow3DBridge() {
  viewerState.onBeforeResizeCameraFn = restoreBaseCameraBeforeControls;
  if (typeof window === 'undefined') return;
  window.MiyukiDeskWindow3DBridge = {
    setDeskWindow3DState: applyDeskWindow3DStateJson,
    clearDeskWindow3D: clearDeskWindow3DState,
    getDiagnostics: getDeskWindow3DDiagnostics,
  };
}

export function disposeDeskWindow3D() {
  _suspendedForSnapshot = false;
  clearDeskWindow3DState();
}

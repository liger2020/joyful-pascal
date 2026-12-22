/**
 * Interactive AR Desk tap-to-walk locomotion, y=0 ground-plane raycasting,
 * tap vs pinch/orbit disambiguation, and floor-grounded bipedal stride synthesis.
 * @module arWalk
 */
import * as THREE from 'three';
import {
  viewerState,
  boneMap,
  boneInitQuats,
  boneInitPositions,
  animationActions,
  morphTargetsGoal,
} from './state.js';
import { sceneContext } from './scene.js';
import { notifyAndroid } from './expressions.js';
import {
  applyCharacterWorldDelta,
  forgetPostMixerBoneBaseline,
} from './vrmaPlayer.js';

const LOWER_BODY_WALK_BONES = [
  'hips',
  'leftUpperLeg',
  'rightUpperLeg',
  'leftLowerLeg',
  'rightLowerLeg',
  'leftFoot',
  'rightFoot',
];

function restoreLowerBodyRestPose() {
  for (let i = 0; i < LOWER_BODY_WALK_BONES.length; i++) {
    const bName = LOWER_BODY_WALK_BONES[i];
    const bone = boneMap[bName];
    const initQ = boneInitQuats[bName];
    if (bone && initQ) {
      bone.quaternion.copy(initQ);
      forgetPostMixerBoneBaseline(bone);
    }
  }
  if (boneMap['hips'] && boneInitPositions['hips']) {
    boneMap['hips'].position.copy(boneInitPositions['hips']);
    forgetPostMixerBoneBaseline(boneMap['hips']);
  }
}

export const AR_WALK_MAX_X = 1.2;
export const AR_WALK_MAX_Z = 0.8;
export const AR_TAP_MAX_DIST_PX = 12;
export const AR_TAP_MAX_DURATION_MS = 220;
export const AR_WALK_SPEED_MPS = 0.68;
export const AR_TURN_SPEED_RAD = 6.5;
export const AR_STOP_EPSILON = 0.03;

const GROUND_PLANE = new THREE.Plane(new THREE.Vector3(0, 1, 0), 0);
const _raycaster = new THREE.Raycaster();
const _ndcVec = new THREE.Vector2();
const _hitVec = new THREE.Vector3();

let targetRingMesh = null;

function ensureTargetRingMesh() {
  if (targetRingMesh) return targetRingMesh;
  if (!sceneContext.scene) return null;
  const ringGeo = new THREE.RingGeometry(0.08, 0.12, 28);
  ringGeo.rotateX(-Math.PI / 2);
  const ringMat = new THREE.MeshBasicMaterial({
    color: 0x6ee7b7,
    transparent: true,
    opacity: 0.68,
    depthWrite: false,
    side: THREE.DoubleSide,
  });
  const mesh = new THREE.Mesh(ringGeo, ringMat);
  mesh.position.set(0, 0.004, 0);
  mesh.visible = false;
  mesh.renderOrder = 2;
  sceneContext.scene.add(mesh);
  targetRingMesh = mesh;
  return mesh;
}

function hideTargetRing() {
  if (targetRingMesh) {
    targetRingMesh.visible = false;
  }
}

function shortestAngleDelta(fromRad, toRad) {
  let diff = (toRad - fromRad) % (Math.PI * 2);
  if (diff > Math.PI) diff -= Math.PI * 2;
  if (diff < -Math.PI) diff += Math.PI * 2;
  return diff;
}

/**
 * Clamps a world-space AR desk target coordinate to the safe walk footprint
 * `[-1.2m, 1.2m] x [-0.8m, 0.8m]`, sanitizing non-finite values to 0.
 * @param {number} worldX
 * @param {number} worldZ
 * @returns {{x: number, z: number}}
 */
export function clampArWalkPoint(worldX, worldZ) {
  const numX = Number(worldX);
  const numZ = Number(worldZ);
  const x = Number.isFinite(numX) ? THREE.MathUtils.clamp(numX, -AR_WALK_MAX_X, AR_WALK_MAX_X) : 0.0;
  const z = Number.isFinite(numZ) ? THREE.MathUtils.clamp(numZ, -AR_WALK_MAX_Z, AR_WALK_MAX_Z) : 0.0;
  return { x, z };
}

/**
 * Strictly disambiguates a single-finger AR desk tap from pinch-scale or orbit drags.
 * @param {number} dragDistPx
 * @param {number} durationMs
 * @param {boolean} wasMultiTouch
 * @returns {boolean}
 */
export function isArDeskTapGesture(dragDistPx, durationMs, wasMultiTouch = false) {
  if (wasMultiTouch) return false;
  const dist = Number(dragDistPx);
  const dur = Number(durationMs);
  if (!Number.isFinite(dist) || !Number.isFinite(dur)) return false;
  return dist >= 0 && dist < AR_TAP_MAX_DIST_PX && dur >= 0 && dur < AR_TAP_MAX_DURATION_MS;
}

/**
 * Returns true when active Dance, Group Dance, ASMR, Pose Freeze, or non-AR mode blocks AR walking.
 * @returns {boolean}
 */
export function isArWalkBlockedByState() {
  if (!viewerState.isArPassthrough && viewerState.currentEnvironmentPreset !== 'AR Desk Mode') {
    return true;
  }
  if (viewerState.isPoseFrozen) return true;
  if (viewerState.isVrmaDanceActive || viewerState.isSoloPracticeDanceActive) return true;
  if (viewerState.groupDance && viewerState.groupDance.isActive) return true;
  if (viewerState.hasExplicitActivity && viewerState.currentActivity === 'AsmrHeadRest') return true;
  if (viewerState.currentActionName === 'Desk_HeadRest_ASMR_Loop') return true;
  return false;
}

/**
 * Commands Miyuki to walk smoothly on the AR y=0 desk plane to `(worldX, worldZ)`.
 * @param {number} worldX
 * @param {number} worldZ
 * @returns {boolean}
 */
export function walkToArPoint(worldX, worldZ) {
  if (isArWalkBlockedByState()) {
    cancelArWalk(!viewerState.isArPassthrough);
    return false;
  }
  const { x, z } = clampArWalkPoint(worldX, worldZ);
  const walk = viewerState.arWalk;
  walk.targetX = x;
  walk.targetZ = z;
  walk.isWalking = true;
  walk.settleTimer = 0.0;
  walk.hasOffset = Math.hypot(x, z) > 0.01 || Boolean(
    viewerState.currentModelRoot &&
      Math.hypot(viewerState.currentModelRoot.position.x, viewerState.currentModelRoot.position.z) > 0.01
  );

  // Release seated drape morphs & transition out of any seated clip so Miyuki stands/walks cleanly on y=0
  morphTargetsGoal['Sit_Chair_Drape'] = 0.0;
  morphTargetsGoal['Lean_Desk_Drape'] = 0.0;
  if (
    animationActions['Idle'] &&
    typeof viewerState.fadeToActionFn === 'function' &&
    viewerState.currentActionName !== 'Idle'
  ) {
    viewerState.fadeToActionFn('Idle', 0.08);
  }
  restoreLowerBodyRestPose();

  const ring = ensureTargetRingMesh();
  if (ring) {
    ring.position.set(x, 0.004, z);
    ring.scale.set(1, 1, 1);
    ring.material.opacity = 0.72;
    ring.visible = true;
  }

  notifyAndroid('onArWalkStateChanged', {
    state: 'walking',
    x: Number(x.toFixed(3)),
    z: Number(z.toFixed(3)),
  });
  return true;
}

/**
 * Cancels active AR walk locomotion. Optionally resets Miyuki's root transform back to world origin.
 * @param {boolean} [resetPosition=false]
 */
export function cancelArWalk(resetPosition = false) {
  const walk = viewerState.arWalk;
  const wasActive = Boolean(walk.isWalking || walk.settleTimer > 0);
  walk.isWalking = false;
  walk.settleTimer = 0.0;
  walk.stridePhase = 0.0;
  hideTargetRing();
  if (wasActive || resetPosition) {
    restoreLowerBodyRestPose();
  }

  if (resetPosition) {
    walk.targetX = 0.0;
    walk.targetZ = 0.0;
    walk.facingYaw = 0.0;
    walk.hasOffset = false;
    const root = viewerState.currentModelRoot;
    if (root && root.position && root.rotation) {
      root.position.set(0, 0, 0);
      root.rotation.y = 0;
    }
  }

  if (wasActive) {
    notifyAndroid('onArWalkStateChanged', {
      state: 'cancelled',
      x: Number((viewerState.currentModelRoot?.position?.x || 0).toFixed(3)),
      z: Number((viewerState.currentModelRoot?.position?.z || 0).toFixed(3)),
    });
  }
}

/**
 * Raycasts a canvas tap onto the y=0 shadowcatcher plane in AR Desk Mode and invokes `walkToArPoint`.
 * @param {number} ndcX
 * @param {number} ndcY
 * @param {number} dragDistPx
 * @param {number} durationMs
 * @param {boolean} [wasMultiTouch=false]
 * @returns {boolean}
 */
export function handleArGroundTap(ndcX, ndcY, dragDistPx, durationMs, wasMultiTouch = false) {
  if (!isArDeskTapGesture(dragDistPx, durationMs, wasMultiTouch)) return false;
  if (isArWalkBlockedByState()) return false;
  const { camera } = sceneContext;
  if (!camera) return false;

  _ndcVec.set(
    Number.isFinite(ndcX) ? THREE.MathUtils.clamp(ndcX, -1, 1) : 0,
    Number.isFinite(ndcY) ? THREE.MathUtils.clamp(ndcY, -1, 1) : 0
  );
  _raycaster.setFromCamera(_ndcVec, camera);
  const hit = _raycaster.ray.intersectPlane(GROUND_PLANE, _hitVec);
  if (!hit || !Number.isFinite(hit.x) || !Number.isFinite(hit.z)) return false;
  if (Math.hypot(hit.x, hit.z) > 8.0) return false;

  const clamped = clampArWalkPoint(hit.x, hit.z);
  if (typeof window !== 'undefined' && window.CompanionBridge && typeof window.CompanionBridge.walkToArPoint === 'function') {
    window.CompanionBridge.walkToArPoint(clamped.x, clamped.z);
    return true;
  }
  return walkToArPoint(clamped.x, clamped.z);
}

function applyGroundedBipedalStride(phase, blend) {
  if (blend <= 0.001) return;
  // Reset lower-body bones from rest pose every frame because Idle clip has no leg/hips tracks
  // (prevents infinite quaternion accumulation and guarantees clean standing posture from seated clips).
  restoreLowerBodyRestPose();

  const swing = Math.sin(phase);
  const leftLift = Math.max(0, Math.cos(phase));
  const rightLift = Math.max(0, -Math.cos(phase));

  // Subtle grounded vertical cadence bounce on hips
  if (boneMap['hips'] && boneInitPositions['hips']) {
    boneMap['hips'].position.y = boneInitPositions['hips'].y + Math.abs(Math.cos(phase)) * 0.012 * blend;
  }

  // Pelvis & torso counter-twist
  applyCharacterWorldDelta('hips', 0.02 * blend, swing * 0.06 * blend, Math.cos(phase) * 0.022 * blend);
  applyCharacterWorldDelta('spine', 0.03 * blend, -swing * 0.05 * blend, -Math.cos(phase) * 0.018 * blend);
  applyCharacterWorldDelta('chest', 0, -swing * 0.04 * blend, 0);

  // Legs: -rx swings thigh forward (+Z); +rx bends knee backward (-Z); -rx levels foot
  applyCharacterWorldDelta('leftUpperLeg', -swing * 0.34 * blend, 0, 0);
  applyCharacterWorldDelta('rightUpperLeg', swing * 0.34 * blend, 0, 0);
  applyCharacterWorldDelta('leftLowerLeg', leftLift * 0.42 * blend, 0, 0);
  applyCharacterWorldDelta('rightLowerLeg', rightLift * 0.42 * blend, 0, 0);
  applyCharacterWorldDelta('leftFoot', -leftLift * 0.16 * blend, 0, 0);
  applyCharacterWorldDelta('rightFoot', -rightLift * 0.16 * blend, 0, 0);

  // Arms: natural counter-swing (left leg forward -> right arm forward -rx, left arm back +rx)
  applyCharacterWorldDelta('leftUpperArm', swing * 0.22 * blend, 0, 0);
  applyCharacterWorldDelta('rightUpperArm', -swing * 0.22 * blend, 0, 0);
  applyCharacterWorldDelta('leftLowerArm', -Math.max(0, -swing) * 0.22 * blend, 0, 0);
  applyCharacterWorldDelta('rightLowerArm', -Math.max(0, swing) * 0.22 * blend, 0, 0);
}

/**
 * Advances AR tap-to-walk turning, ground movement, bipedal stride, and arrival settle.
 * Called once per rendered frame from `animationLoop.js`.
 * @param {number} dt
 */
export function updateArWalk(dt) {
  const walk = viewerState.arWalk;
  const root = viewerState.currentModelRoot;

  if (isArWalkBlockedByState()) {
    const leavingAr = !viewerState.isArPassthrough && viewerState.currentEnvironmentPreset !== 'AR Desk Mode';
    const enteringDanceOrAsmr = Boolean(
      viewerState.isVrmaDanceActive ||
      viewerState.isSoloPracticeDanceActive ||
      (viewerState.groupDance && viewerState.groupDance.isActive) ||
      (viewerState.hasExplicitActivity && viewerState.currentActivity === 'AsmrHeadRest')
    );
    if (walk.isWalking || walk.settleTimer > 0 || (walk.hasOffset && (leavingAr || enteringDanceOrAsmr))) {
      cancelArWalk(leavingAr || enteringDanceOrAsmr);
    }
    return;
  }

  if (!root || !root.position || !root.rotation) return;

  if (walk.isWalking) {
    const dx = walk.targetX - root.position.x;
    const dz = walk.targetZ - root.position.z;
    const dist = Math.hypot(dx, dz);

    if (dist <= AR_STOP_EPSILON) {
      root.position.set(walk.targetX, 0.0, walk.targetZ);
      walk.isWalking = false;
      walk.settleTimer = 1.15;
      walk.stridePhase = 0.0;
      walk.hasOffset = Math.hypot(walk.targetX, walk.targetZ) > 0.01;
      restoreLowerBodyRestPose();
      hideTargetRing();

      // Happy arrival glance micro-expression
      morphTargetsGoal['softCatSmile'] = Math.max(morphTargetsGoal['softCatSmile'] || 0, 0.55);
      morphTargetsGoal['cheekBlush'] = Math.max(morphTargetsGoal['cheekBlush'] || 0, 0.25);

      notifyAndroid('onArWalkStateChanged', {
        state: 'arrived',
        x: Number(walk.targetX.toFixed(3)),
        z: Number(walk.targetZ.toFixed(3)),
      });
      return;
    }

    const desiredYaw = Math.atan2(dx, dz);
    const angleDiff = shortestAngleDelta(root.rotation.y, desiredYaw);
    const turnStep = Math.sign(angleDiff) * Math.min(Math.abs(angleDiff), AR_TURN_SPEED_RAD * dt);
    root.rotation.y += turnStep;
    walk.facingYaw = root.rotation.y;

    // Slow translation slightly while sharply turning so pivot looks graceful
    const alignment = Math.max(0.28, Math.cos(Math.min(Math.PI * 0.5, Math.abs(angleDiff))));
    const stepDist = Math.min(dist, AR_WALK_SPEED_MPS * alignment * dt);
    root.position.x += (dx / dist) * stepDist;
    root.position.z += (dz / dist) * stepDist;
    root.position.y = 0.0;
    walk.hasOffset = Math.hypot(root.position.x, root.position.z) > 0.01;

    walk.stridePhase += dt * 7.2;
    const strideBlend = THREE.MathUtils.clamp(dist / 0.14, 0.25, 1.0);
    applyGroundedBipedalStride(walk.stridePhase, strideBlend);

    // Subtle animated target ring pulse
    if (targetRingMesh && targetRingMesh.visible) {
      const pulse = 0.92 + Math.sin(walk.stridePhase * 1.4) * 0.12;
      targetRingMesh.scale.set(pulse, 1, pulse);
    }
    return;
  }

  // Arrival settle: smoothly turn back toward viewer camera + warm head tilt glance
  if (walk.settleTimer > 0) {
    walk.settleTimer = Math.max(0, walk.settleTimer - dt);
    let viewerYaw = 0.0;
    if (sceneContext.camera && sceneContext.camera.position) {
      const toCamX = sceneContext.camera.position.x - root.position.x;
      const toCamZ = sceneContext.camera.position.z - root.position.z;
      if (Math.hypot(toCamX, toCamZ) > 0.05) {
        viewerYaw = Math.atan2(toCamX, toCamZ);
      }
    }
    const diff = shortestAngleDelta(root.rotation.y, viewerYaw);
    root.rotation.y += diff * Math.min(1.0, dt * 4.5);
    walk.facingYaw = root.rotation.y;
    root.position.y = 0.0;

    const settleEnv = Math.sin((walk.settleTimer / 1.15) * Math.PI);
    if (boneMap['head']) {
      applyCharacterWorldDelta('head', 0.04 * settleEnv, 0, -0.07 * settleEnv);
    }
  }
}

/**
 * Registers AR walk callbacks onto `viewerState` for acyclic invocation from `vrmaPlayer.js` and `rooms.js`.
 */
export function registerArWalkHooks() {
  viewerState.cancelArWalkFn = cancelArWalk;
  viewerState.onArGroundTapFn = handleArGroundTap;
}

registerArWalkHooks();

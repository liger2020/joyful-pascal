/**
 * Analytical Seated Desk & Chair VRMSpringBoneCollider Capsules (creation, VRM attachment,
 * engagement gating, and world-matrix stepping).
 * @module wardrobeColliders
 */
import * as THREE from 'three';
import {
  VRMSpringBoneCollider,
  VRMSpringBoneColliderShapeCapsule,
} from '@pixiv/three-vrm';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';

const SEATED_ACTIVITIES = new Set([
  'SeatedIdle',
  'WorkingFocus',
  'SippingTea',
  'ChatListening',
  'AsmrHeadRest',
]);

const SEATED_CLIPS = new Set([
  'Seated_Idle_Breathe',
  'Seated_Typing_CAD',
  'Seated_Sip_Tea',
  'Seated_Chat_Listen',
  'Desk_HeadRest_ASMR_Loop',
]);

const STANDING_GESTURES = new Set([
  'Wave',
  'Peace',
  'Bow',
  'HeartBow',
]);

// Analytical seated Desk & Chair SpringBone colliders (Capsules ONLY — never Plane!)
let _stageCollidersRoot = null;
let _deskCollider = null;
let _chairColliders = [];
let _allStageColliders = [];
let _attachedVrmForColliders = null;
let _attachedDeskGroupObj = null;
let _attachedChairGroupObj = null;
let _attachedDeskJointCount = 0;
let _attachedChairJointCount = 0;
let _collidersCurrentlyEngaged = false;
let _deskChairCollidersEnabled = true;

function ensureStageCollidersCreated() {
  if (_stageCollidersRoot) return;
  const root = new THREE.Group();
  root.name = 'MiyukiWardrobeStageColliders';
  root.position.set(0, -20, 0);

  // Desk tabletop front-edge + surface capsule (NEVER Plane! top Y = 0.675 + 0.040 = 0.715, front Z = 0.255 - 0.040 = 0.215)
  const deskCap = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(-0.72, 0.675, 0.255),
      tail: new THREE.Vector3(0.72, 0.675, 0.255),
      radius: 0.040,
    })
  );
  deskCap.name = 'CG_StageDeskSurface';
  root.add(deskCap);

  // Chair lower backrest capsule (front face Z = -0.255 + 0.068 = -0.187)
  const chairBackLow = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(-0.18, 0.68, -0.255),
      tail: new THREE.Vector3(0.18, 0.68, -0.255),
      radius: 0.068,
    })
  );
  chairBackLow.name = 'CG_StageChairBack_Lower';
  root.add(chairBackLow);

  // Chair upper backrest capsule (recessed 2.5cm to Z = -0.280 so rear hair never clips shoulders after ASMR)
  const chairBackHigh = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(-0.18, 0.90, -0.280),
      tail: new THREE.Vector3(0.18, 0.90, -0.280),
      radius: 0.068,
    })
  );
  chairBackHigh.name = 'CG_StageChairBack_Upper';
  root.add(chairBackHigh);

  // Chair seat pan capsule (top Y = 0.415 + 0.035 = 0.450)
  const chairSeat = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(-0.20, 0.415, -0.05),
      tail: new THREE.Vector3(0.20, 0.415, -0.05),
      radius: 0.035,
    })
  );
  chairSeat.name = 'CG_StageChairSeat';
  root.add(chairSeat);

  // Left & Right armrests (|X| = 0.265, radius = 0.042 -> [0.223 .. 0.307])
  const armLeft = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(0.265, 0.640, -0.24),
      tail: new THREE.Vector3(0.265, 0.640, 0.02),
      radius: 0.042,
    })
  );
  armLeft.name = 'CG_StageChairArmrest_Left';
  root.add(armLeft);

  const armRight = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeCapsule({
      offset: new THREE.Vector3(-0.265, 0.640, -0.24),
      tail: new THREE.Vector3(-0.265, 0.640, 0.02),
      radius: 0.042,
    })
  );
  armRight.name = 'CG_StageChairArmrest_Right';
  root.add(armRight);

  if (sceneContext.scene) {
    sceneContext.scene.add(root);
  }

  _stageCollidersRoot = root;
  _deskCollider = deskCap;
  _chairColliders = [chairBackLow, chairBackHigh, chairSeat, armLeft, armRight];
  _allStageColliders = [deskCap, ..._chairColliders];
  updateAllColliderWorldMatrices();
}

function updateAllColliderWorldMatrices() {
  if (!_stageCollidersRoot) return;
  _stageCollidersRoot.updateMatrixWorld(true);
  // CRITICAL @pixiv/three-vrm v3.3.0: VRMSpringBoneCollider overrides updateWorldMatrix(true, false)
  // (NOT updateMatrixWorld) to refresh collider.colliderMatrix with shape.offset!
  for (let i = 0; i < _allStageColliders.length; i++) {
    const col = _allStageColliders[i];
    if (col && typeof col.updateWorldMatrix === 'function') {
      col.updateWorldMatrix(true, false);
    }
  }
}

function shouldStageCollidersBeEngaged() {
  if (!_deskChairCollidersEnabled) return false;
  if (!viewerState.currentVRM || !viewerState.currentModelRoot) return false;
  if (viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode') return false;
  if (viewerState.currentRoomStage !== 'Cozy Study Desk') return false;
  if (
    viewerState.isVrmaDanceActive ||
    viewerState.isSoloPracticeDanceActive ||
    (viewerState.groupDance && viewerState.groupDance.isActive)
  ) {
    return false;
  }
  if (viewerState.arWalk && (viewerState.arWalk.isWalking || viewerState.arWalk.hasOffset)) {
    return false;
  }
  const actionName = String(viewerState.currentActionName || '');
  if (SEATED_CLIPS.has(actionName)) {
    return true;
  }
  // Engage ONLY when an explicit seated activity is active and no standing gesture/clip is playing
  if (!viewerState.hasExplicitActivity || !SEATED_ACTIVITIES.has(viewerState.currentActivity)) {
    return false;
  }
  if (
    STANDING_GESTURES.has(viewerState.activeGesture) ||
    STANDING_GESTURES.has(actionName) ||
    actionName === 'StandUp_Wave_And_Sit' ||
    actionName === 'Seated_Overhead_Stretch_Yawn'
  ) {
    return false;
  }
  return true;
}

export function detachStageCollidersFromVrm() {
  const vrm = _attachedVrmForColliders;
  if (vrm && vrm.springBoneManager && vrm.springBoneManager.joints) {
    for (const joint of vrm.springBoneManager.joints) {
      if (!joint || !Array.isArray(joint.colliderGroups)) continue;
      if (_attachedDeskGroupObj) {
        const idx = joint.colliderGroups.indexOf(_attachedDeskGroupObj);
        if (idx >= 0) joint.colliderGroups.splice(idx, 1);
      }
      if (_attachedChairGroupObj) {
        const idx = joint.colliderGroups.indexOf(_attachedChairGroupObj);
        if (idx >= 0) joint.colliderGroups.splice(idx, 1);
      }
    }
  }
  _attachedVrmForColliders = null;
  _attachedDeskGroupObj = null;
  _attachedChairGroupObj = null;
  _attachedDeskJointCount = 0;
  _attachedChairJointCount = 0;
}

export function resetStageCollidersOffstage() {
  _collidersCurrentlyEngaged = false;
  if (_stageCollidersRoot) {
    _stageCollidersRoot.position.set(0, -20, 0);
    updateAllColliderWorldMatrices();
  }
}

export function attachStageCollidersToCurrentVrm() {
  detachStageCollidersFromVrm();
  const vrm = viewerState.currentVRM;
  if (!vrm || !vrm.springBoneManager || !vrm.springBoneManager.joints) return;

  ensureStageCollidersCreated();
  const deskGroup = { colliders: [_deskCollider] };
  const chairGroup = { colliders: [..._chairColliders] };
  let deskBound = 0;
  let chairBound = 0;

  for (const joint of vrm.springBoneManager.joints) {
    if (!joint || !Array.isArray(joint.colliderGroups)) continue;
    const boneName = `${String(joint.bone?.name || '')} ${String(joint.child?.name || '')}`.toLowerCase();
    const isBangOrAhoge = boneName.includes('bang') || boneName.includes('ahoge') || boneName.includes('front_hair');
    const isClothOrHair =
      boneName.includes('skirt') ||
      boneName.includes('ribbon') ||
      boneName.includes('tie') ||
      boneName.includes('cord') ||
      boneName.includes('hair') ||
      boneName.includes('cape') ||
      boneName.includes('scarf') ||
      boneName.includes('dress') ||
      boneName.includes('coat') ||
      boneName.includes('sleeve') ||
      boneName.includes('cloth');

    if (isClothOrHair) {
      joint.colliderGroups.push(deskGroup);
      deskBound++;
      if (!isBangOrAhoge) {
        joint.colliderGroups.push(chairGroup);
        chairBound++;
      }
    }
  }

  _attachedVrmForColliders = vrm;
  _attachedDeskGroupObj = deskGroup;
  _attachedChairGroupObj = chairGroup;
  _attachedDeskJointCount = deskBound;
  _attachedChairJointCount = chairBound;
  stepWardrobeStudioColliders(true);
}

/**
 * Enables or disables analytical seated Desk & Chair SpringBone colliders.
 * @param {boolean} enabled
 * @returns {boolean}
 */
export function setDeskChairCollidersEnabled(enabled) {
  _deskChairCollidersEnabled = Boolean(enabled);
  stepWardrobeStudioColliders(true);
  return _deskChairCollidersEnabled;
}

/**
 * Steps seated Desk & Chair VRMSpringBoneCollider transforms and explicitly calls
 * `collider.updateWorldMatrix(true, false)` BEFORE `currentVRM.update(dt)`.
 * @param {boolean} forceUpdate
 */
export function stepWardrobeStudioColliders(forceUpdate = false) {
  if (!_stageCollidersRoot) {
    if (!_deskChairCollidersEnabled || !viewerState.currentVRM) return;
    ensureStageCollidersCreated();
  }
  if (_attachedVrmForColliders !== viewerState.currentVRM && viewerState.currentVRM) {
    attachStageCollidersToCurrentVrm();
  }

  const engaged = shouldStageCollidersBeEngaged();
  const stateChanged = engaged !== _collidersCurrentlyEngaged;
  if (stateChanged || forceUpdate || engaged) {
    _collidersCurrentlyEngaged = engaged;
    if (engaged) {
      _stageCollidersRoot.position.set(0, 0, 0);
    } else {
      _stageCollidersRoot.position.set(0, -20, 0);
    }
    updateAllColliderWorldMatrices();
  }
}

/**
 * Returns live diagnostic fields for seated Desk/Chair SpringBone colliders.
 * @returns {object}
 */
export function getWardrobeColliderDiagnostics() {
  return {
    deskChairCollidersEnabled: _deskChairCollidersEnabled,
    collidersCurrentlyEngaged: _collidersCurrentlyEngaged,
    attachedDeskJointCount: _attachedDeskJointCount,
    attachedChairJointCount: _attachedChairJointCount,
    colliderCount: _allStageColliders.length,
    deskColliderMatrixY: _deskCollider ? _deskCollider.colliderMatrix.elements[13] : null,
    deskColliderMatrixZ: _deskCollider ? _deskCollider.colliderMatrix.elements[14] : null,
  };
}

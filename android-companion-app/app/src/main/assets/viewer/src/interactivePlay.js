/**
 * Phase 3A Android Three.js interactive play parity:
 * - Multi-zone touch raycasting & bone-aware classification (8 zones)
 * - 2-bone analytic Law-of-Cosines JS arm IK for hand-reach & toy-catch
 * - Draggable 3D finger toys (firefly, paperPlane, floatingPen) with thermal-scaled trails
 * - Handable 3D props (teacup, snack, plushie, notebook, umbrella) on VRM hand bone sockets
 * - Phone gravity tilt balance/SpringBone bias & gentle shake surprise/giggle impulse
 * @module interactivePlay
 */
import * as THREE from 'three';
import {
  viewerState,
  boneMap,
  morphTargetsGoal,
} from './state.js';
import { sceneContext } from './scene.js';
import { notifyAndroid } from './expressions.js';
import {
  applyCharacterWorldDelta,
  recordPostMixerBoneBaseline,
} from './vrmaPlayer.js';

export const VALID_TOUCH_ZONES = [
  'headpat',
  'cheekLeft',
  'cheekRight',
  'noseBoop',
  'handLeft',
  'handRight',
  'hairRibbon',
  'bodyTap',
];

export const VALID_TOY_KINDS = ['none', 'firefly', 'paperPlane', 'floatingPen'];
export const VALID_PROP_KINDS = ['none', 'teacup', 'snack', 'plushie', 'notebook', 'umbrella'];

const TRAIL_POOL_MAX = 12;

const _tmpHead = new THREE.Vector3();
const _tmpLeftHand = new THREE.Vector3();
const _tmpRightHand = new THREE.Vector3();
const _tmpShoulder = new THREE.Vector3();
const _tmpElbow = new THREE.Vector3();
const _tmpWrist = new THREE.Vector3();
const _tmpTarget = new THREE.Vector3();
const _tmpToyWorld = new THREE.Vector3();
const _tmpToyGoal = new THREE.Vector3();
const _tmpToyVel = new THREE.Vector3();
const _tmpDir = new THREE.Vector3();
const _tmpGrav = new THREE.Vector3();
const _tmpPole = new THREE.Vector3();
const _tmpBendAxis = new THREE.Vector3();
const _tmpCurLimb = new THREE.Vector3();
const _tmpDesiredUpper = new THREE.Vector3();
const _tmpDesiredLower = new THREE.Vector3();
const _tmpElbowGoal = new THREE.Vector3();
const _tmpWorldOffset = new THREE.Vector3();
const _qIdent = new THREE.Quaternion();
const _qRawWorld = new THREE.Quaternion();
const _qStepWorld = new THREE.Quaternion();
const _qParentWorld = new THREE.Quaternion();
const _qInvParentWorld = new THREE.Quaternion();
const _qLocalDelta = new THREE.Quaternion();
const _qRootWorld = new THREE.Quaternion();
const _qHandWorld = new THREE.Quaternion();
const _qInvHandWorld = new THREE.Quaternion();
const _qPropChar = new THREE.Quaternion();
const _eulerProp = new THREE.Euler(0, 0, 0, 'XYZ');

let toyRootGroup = null;
let toyMeshes = null;
let toyTrailNodes = [];
let toyTrailHistory = [];
let toyTrailAccum = 0;

let propRootGroup = null;
let propMeshes = null;
let attachedPropBone = null;
let _wasToyDrivingLookAt = false;
let _wasTactileDrivingLookAt = false;
const _ikAnglesScratch = { shoulderAngle: 0, elbowBend: 0, clampedDist: 0 };

function normalizeToken(raw) {
  return String(raw || '').trim().replace(/[\s_-]+/g, '').toLowerCase();
}

/**
 * Sanitizes a touch zone token to one of the 8 canonical touch zones.
 * @param {string} zone
 * @returns {string}
 */
export function sanitizeTouchZone(zone) {
  const norm = normalizeToken(zone);
  if (!norm) return 'bodyTap';
  if (norm === 'headpat' || norm === 'head' || norm === 'headpatreact') return 'headpat';
  if (norm === 'cheekleft' || norm === 'leftcheek' || norm === 'facepoke') return 'cheekLeft';
  if (norm === 'cheekright' || norm === 'rightcheek') return 'cheekRight';
  if (norm === 'noseboop' || norm === 'nose') return 'noseBoop';
  if (norm === 'handleft' || norm === 'lefthand') return 'handLeft';
  if (norm === 'handright' || norm === 'righthand') return 'handRight';
  if (norm === 'hairribbon' || norm === 'ribbon' || norm === 'hair') return 'hairRibbon';
  if (norm === 'bodytap' || norm === 'body' || norm === 'shouldertap' || norm === 'outfittap') return 'bodyTap';
  for (const valid of VALID_TOUCH_ZONES) {
    if (normalizeToken(valid) === norm) return valid;
  }
  return 'bodyTap';
}

/**
 * Sanitizes a finger toy kind token to one of the 4 canonical values.
 * @param {string} toyKind
 * @returns {'none'|'firefly'|'paperPlane'|'floatingPen'}
 */
export function sanitizeToyKind(toyKind) {
  const norm = normalizeToken(toyKind);
  if (norm === 'firefly') return 'firefly';
  if (norm === 'paperplane' || norm === 'plane') return 'paperPlane';
  if (norm === 'floatingpen' || norm === 'pen') return 'floatingPen';
  return 'none';
}

/**
 * Sanitizes a handable 3D prop kind token to one of the 6 canonical values.
 * @param {string} propKind
 * @returns {'none'|'teacup'|'snack'|'plushie'|'notebook'|'umbrella'}
 */
export function sanitizePropKind(propKind) {
  const norm = normalizeToken(propKind);
  if (norm === 'teacup' || norm === 'tea' || norm === 'cup') return 'teacup';
  if (norm === 'snack' || norm === 'pastry' || norm === 'cookie') return 'snack';
  if (norm === 'plushie' || norm === 'plush' || norm === 'shiba') return 'plushie';
  if (norm === 'notebook' || norm === 'book') return 'notebook';
  if (norm === 'umbrella' || norm === 'parasol') return 'umbrella';
  return 'none';
}

/**
 * Resolves which of the 8 interactive touch zones a 3D raycast hit point belongs to,
 * using VRM humanoid bone world positions when available with height-based fallback.
 * @param {{x: number, y: number, z: number}} hitPoint
 * @param {{head?: THREE.Vector3, leftHand?: THREE.Vector3, rightHand?: THREE.Vector3}|null} [bonePositionsOverride=null]
 * @returns {string}
 */
export function classifyTouchZone(hitPoint, bonePositionsOverride = null) {
  if (!hitPoint || !Number.isFinite(hitPoint.x) || !Number.isFinite(hitPoint.y) || !Number.isFinite(hitPoint.z)) {
    return 'bodyTap';
  }
  const hx = hitPoint.x;
  const hy = hitPoint.y;
  const hz = hitPoint.z;

  let headPos = bonePositionsOverride?.head || null;
  let leftHandPos = bonePositionsOverride?.leftHand || null;
  let rightHandPos = bonePositionsOverride?.rightHand || null;

  if (!bonePositionsOverride) {
    if (boneMap['head'] && typeof boneMap['head'].getWorldPosition === 'function') {
      boneMap['head'].getWorldPosition(_tmpHead);
      headPos = _tmpHead;
    }
    if (boneMap['leftHand'] && typeof boneMap['leftHand'].getWorldPosition === 'function') {
      boneMap['leftHand'].getWorldPosition(_tmpLeftHand);
      leftHandPos = _tmpLeftHand;
    }
    if (boneMap['rightHand'] && typeof boneMap['rightHand'].getWorldPosition === 'function') {
      boneMap['rightHand'].getWorldPosition(_tmpRightHand);
      rightHandPos = _tmpRightHand;
    }
  }

  if (leftHandPos && Math.hypot(hx - leftHandPos.x, hy - leftHandPos.y, hz - leftHandPos.z) <= 0.16) {
    return 'handLeft';
  }
  if (rightHandPos && Math.hypot(hx - rightHandPos.x, hy - rightHandPos.y, hz - rightHandPos.z) <= 0.16) {
    return 'handRight';
  }

  if (headPos) {
    let dx = hx - headPos.x;
    const dy = hy - headPos.y;
    let dz = hz - headPos.z;
    // Transform head-relative offset into Miyuki's facing frame so AR rotation never swaps nose/cheeks/ribbon
    if (!bonePositionsOverride && viewerState.currentModelRoot?.rotation) {
      const yaw = viewerState.currentModelRoot.rotation.y || 0;
      if (Math.abs(yaw) > 1e-4) {
        // Inverse of Three.js Y-up rotation (x' = x*cos + z*sin, z' = -x*sin + z*cos)
        const c = Math.cos(yaw);
        const s = Math.sin(yaw);
        const rx = dx * c - dz * s;
        const rz = dx * s + dz * c;
        dx = rx;
        dz = rz;
      }
    }
    const headDist = Math.hypot(dx, dy, dz);
    if (headDist <= 0.30) {
      // Side/back hair ribbon zone
      if (Math.abs(dx) >= 0.085 && dy >= -0.02 && dz <= 0.05) {
        return 'hairRibbon';
      }
      // Crown of head -> headpat
      if (dy >= 0.075) {
        return 'headpat';
      }
      // Front center nose boop
      if (Math.abs(dx) <= 0.032 && dy >= -0.035 && dy <= 0.045 && dz >= 0.02) {
        return 'noseBoop';
      }
      // Left/right cheeks
      if (dy >= -0.065 && dy < 0.075 && Math.abs(dx) > 0.032 && Math.abs(dx) <= 0.14) {
        return dx > 0 ? 'cheekLeft' : 'cheekRight';
      }
      if (dy >= 0.045) {
        return 'headpat';
      }
    }
  }

  // Fallback world-height heuristics (Shiba Miyuki V9.1 height ~1.645m)
  if (hy >= 1.54 && Math.abs(hx) >= 0.09) return 'hairRibbon';
  if (hy >= 1.50) return 'headpat';
  if (hy >= 1.37) {
    if (Math.abs(hx) <= 0.032) return 'noseBoop';
    return hx > 0 ? 'cheekLeft' : 'cheekRight';
  }
  if (hy >= 0.72 && hy <= 1.22 && Math.abs(hx) >= 0.18) {
    return hx > 0 ? 'handLeft' : 'handRight';
  }
  return 'bodyTap';
}

/**
 * Pure 2-bone analytic Law-of-Cosines arm IK angle solver.
 * Returns interior shoulder deflection and elbow bend radians for a target reach distance.
 * @param {number} upperLen
 * @param {number} lowerLen
 * @param {number} targetDist
 * @returns {{shoulderAngle: number, elbowBend: number, clampedDist: number}}
 */
function solveTwoBoneArmIkAnglesInto(upperLen, lowerLen, targetDist, out) {
  const L1 = Math.max(0.05, Number.isFinite(upperLen) ? upperLen : 0.24);
  const L2 = Math.max(0.05, Number.isFinite(lowerLen) ? lowerLen : 0.22);
  const minDist = Math.abs(L1 - L2) + 0.015;
  const maxDist = (L1 + L2) * 0.985;
  const rawD = Number.isFinite(targetDist) ? targetDist : (L1 + L2) * 0.75;
  const d = THREE.MathUtils.clamp(rawD, minDist, maxDist);

  const cosShoulder = THREE.MathUtils.clamp((L1 * L1 + d * d - L2 * L2) / (2 * L1 * d), -1.0, 1.0);
  const cosElbowInner = THREE.MathUtils.clamp((L1 * L1 + L2 * L2 - d * d) / (2 * L1 * L2), -1.0, 1.0);

  out.shoulderAngle = Math.acos(cosShoulder);
  out.elbowBend = Math.PI - Math.acos(cosElbowInner);
  out.clampedDist = d;
  return out;
}

export function solveTwoBoneArmIkAngles(upperLen, lowerLen, targetDist) {
  const res = solveTwoBoneArmIkAnglesInto(upperLen, lowerLen, targetDist, _ikAnglesScratch);
  return { shoulderAngle: res.shoulderAngle, elbowBend: res.elbowBend, clampedDist: res.clampedDist };
}

function isInteractiveOverlayPaused() {
  if (viewerState.isPoseFrozen) return true;
  if (viewerState.isVrmaDanceActive || viewerState.isSoloPracticeDanceActive) return true;
  if (viewerState.groupDance && viewerState.groupDance.isActive) return true;
  if (viewerState.hasExplicitActivity && viewerState.currentActivity === 'AsmrHeadRest') return true;
  if (viewerState.currentActionName === 'Desk_HeadRest_ASMR_Loop') return true;
  return false;
}

function applyWorldRotationToBone(bone, qWorldDelta, blend01) {
  if (!bone) return;
  recordPostMixerBoneBaseline(bone);
  _qStepWorld.copy(_qIdent).slerp(qWorldDelta, THREE.MathUtils.clamp(blend01, 0.0, 1.0));
  if (bone.parent && typeof bone.parent.getWorldQuaternion === 'function') {
    bone.parent.updateWorldMatrix(true, false);
    bone.parent.getWorldQuaternion(_qParentWorld);
    _qInvParentWorld.copy(_qParentWorld).invert();
    _qLocalDelta.copy(_qInvParentWorld).multiply(_qStepWorld).multiply(_qParentWorld);
    bone.quaternion.premultiply(_qLocalDelta);
  } else {
    bone.quaternion.premultiply(_qStepWorld);
  }
}

export function getCharacterSpaceWorldPoint(localX, localY, localZ, outVec) {
  const root = viewerState.currentModelRoot;
  outVec.set(localX, localY, localZ);
  if (root && typeof root.getWorldQuaternion === 'function' && root.position) {
    root.getWorldQuaternion(_qRootWorld);
    outVec.applyQuaternion(_qRootWorld).add(root.position);
  }
  return outVec;
}

/**
 * True world-space 2-bone analytic Law-of-Cosines arm IK solver with anatomical elbow pole vector.
 * Operates directly on live bone world positions and parent world quaternions so it is 100% invariant
 * to T-pose/A-pose bind roll, active Idle animation, and AR walk yaw.
 */
export function applyTwoBoneArmReach(side, targetWorld, blend01, forceIgnoreThermal = false) {
  if ((!forceIgnoreThermal && !viewerState.interactiveIkEnabled) || blend01 <= 0.005) return;
  const isLeft = side === 'left';
  const upperName = isLeft ? 'leftUpperArm' : 'rightUpperArm';
  const lowerName = isLeft ? 'leftLowerArm' : 'rightLowerArm';
  const handName = isLeft ? 'leftHand' : 'rightHand';

  const upperBone = boneMap[upperName];
  const lowerBone = boneMap[lowerName];
  const handBone = boneMap[handName];
  if (!upperBone || !lowerBone) return;

  if (viewerState.currentModelRoot) {
    viewerState.currentModelRoot.updateMatrixWorld(true);
  }
  upperBone.getWorldPosition(_tmpShoulder);
  lowerBone.getWorldPosition(_tmpElbow);
  if (handBone) {
    handBone.getWorldPosition(_tmpWrist);
  } else {
    _tmpWrist.copy(_tmpElbow).add(_tmpWorldOffset.set(isLeft ? 0.16 : -0.16, -0.14, 0.08));
  }

  const L1 = Math.max(0.14, _tmpShoulder.distanceTo(_tmpElbow));
  const L2 = Math.max(0.14, _tmpElbow.distanceTo(_tmpWrist));
  const dist = _tmpShoulder.distanceTo(targetWorld);
  if (dist < 1e-4) return;
  solveTwoBoneArmIkAnglesInto(L1, L2, dist, _ikAnglesScratch);
  const shoulderAngle = _ikAnglesScratch.shoulderAngle;
  const clampedDist = _ikAnglesScratch.clampedDist;

  _tmpDir.copy(targetWorld).sub(_tmpShoulder).normalize();
  const sideSign = isLeft ? 1.0 : -1.0;

  // Anatomical elbow pole vector in character space: outward, slightly down, slightly behind
  _tmpPole.set(sideSign * 0.55, -0.82, -0.35).normalize();
  if (viewerState.currentModelRoot && typeof viewerState.currentModelRoot.getWorldQuaternion === 'function') {
    viewerState.currentModelRoot.getWorldQuaternion(_qRootWorld);
    _tmpPole.applyQuaternion(_qRootWorld).normalize();
  }

  // Project pole perpendicular to shoulder->target vector
  const poleDot = _tmpPole.dot(_tmpDir);
  _tmpBendAxis.copy(_tmpPole).addScaledVector(_tmpDir, -poleDot);
  if (_tmpBendAxis.lengthSq() < 1e-5) {
    _tmpBendAxis.set(sideSign, 0, -0.5).normalize();
    _tmpBendAxis.addScaledVector(_tmpDir, -_tmpBendAxis.dot(_tmpDir));
  }
  _tmpBendAxis.normalize();

  // Law-of-Cosines exact desired upper-arm and forearm directions
  _tmpDesiredUpper
    .copy(_tmpDir)
    .multiplyScalar(Math.cos(shoulderAngle))
    .addScaledVector(_tmpBendAxis, Math.sin(shoulderAngle))
    .normalize();

  _tmpElbowGoal.copy(_tmpShoulder).addScaledVector(_tmpDesiredUpper, L1);
  _tmpDesiredLower
    .copy(_tmpShoulder)
    .addScaledVector(_tmpDir, clampedDist)
    .sub(_tmpElbowGoal)
    .normalize();

  // 1. Align upper arm toward desired elbow position
  _tmpCurLimb.copy(_tmpElbow).sub(_tmpShoulder);
  if (_tmpCurLimb.lengthSq() > 1e-6) {
    _tmpCurLimb.normalize();
    _qRawWorld.setFromUnitVectors(_tmpCurLimb, _tmpDesiredUpper);
    applyWorldRotationToBone(upperBone, _qRawWorld, blend01);
  }

  // 2. Refresh world matrices and align forearm toward target wrist position
  upperBone.updateMatrixWorld(true);
  lowerBone.getWorldPosition(_tmpElbow);
  if (handBone) {
    handBone.getWorldPosition(_tmpWrist);
  }
  _tmpCurLimb.copy(_tmpWrist).sub(_tmpElbow);
  if (_tmpCurLimb.lengthSq() > 1e-6) {
    _tmpCurLimb.normalize();
    _qRawWorld.setFromUnitVectors(_tmpCurLimb, _tmpDesiredLower);
    applyWorldRotationToBone(lowerBone, _qRawWorld, blend01);
    lowerBone.updateMatrixWorld(true);
  }
}

/**
 * Triggers a multi-zone tactile reaction (blush, lean-away, surprised laugh, 2-bone IK hand reach,
 * or SpringBone hair impulse). Emits `notifyAndroid('touchZone', { zone })` when `emitNative` is true.
 * @param {string} zone
 * @param {boolean} [emitNative=false]
 * @returns {string}
 */
export function triggerTouchZone(zone, emitNative = false) {
  const clean = sanitizeTouchZone(zone);
  const ip = viewerState.interactivePlay;
  ip.activeTouchZone = clean;
  ip.touchReactionDuration = clean === 'headpat' ? 2.4 : (clean === 'handLeft' || clean === 'handRight' ? 2.1 : 1.7);
  ip.touchReactionTimer = ip.touchReactionDuration;

  if (clean === 'headpat') {
    viewerState.headPatTimer = Math.max(viewerState.headPatTimer, 2.4);
    ip.ikReachSide = null;
  } else if (clean === 'handLeft') {
    ip.ikReachSide = 'left';
  } else if (clean === 'handRight') {
    ip.ikReachSide = 'right';
  } else {
    ip.ikReachSide = null;
  }

  // SpringBone impulse on hairRibbon / headpat
  if (clean === 'hairRibbon' && sceneContext.touchSpringCollider && boneMap['head']) {
    boneMap['head'].getWorldPosition(_tmpHead);
    sceneContext.touchSpringCollider.position.set(_tmpHead.x + 0.12, _tmpHead.y + 0.06, _tmpHead.z - 0.04);
    sceneContext.touchSpringCollider.updateMatrixWorld(true);
  }

  if (emitNative) {
    notifyAndroid('touchZone', { zone: clean });
  }
  return clean;
}

function buildStylizedToys() {
  const root = new THREE.Group();
  root.name = 'MiyukiInteractiveToys';
  root.visible = false;

  // 1. Firefly: warm glowing orb + translucent halo
  const firefly = new THREE.Group();
  firefly.name = 'Toy_Firefly';
  const ffCore = new THREE.Mesh(
    new THREE.SphereGeometry(0.026, 14, 12),
    new THREE.MeshBasicMaterial({ color: 0xfef08a })
  );
  const ffHalo = new THREE.Mesh(
    new THREE.SphereGeometry(0.052, 14, 12),
    new THREE.MeshBasicMaterial({ color: 0xfbbf24, transparent: true, opacity: 0.32, depthWrite: false })
  );
  firefly.add(ffCore, ffHalo);
  firefly.visible = false;

  // 2. Paper Plane: folded origami dart mesh
  const paperPlane = new THREE.Group();
  paperPlane.name = 'Toy_PaperPlane';
  const planeMat = new THREE.MeshStandardMaterial({
    color: 0xf8fafc,
    roughness: 0.42,
    metalness: 0.04,
    emissive: 0x38bdf8,
    emissiveIntensity: 0.18,
    side: THREE.DoubleSide,
  });
  const bodyCone = new THREE.Mesh(new THREE.ConeGeometry(0.032, 0.14, 3), planeMat);
  bodyCone.rotation.x = Math.PI * 0.5;
  const wingGeo = new THREE.BoxGeometry(0.13, 0.005, 0.075);
  const wings = new THREE.Mesh(wingGeo, planeMat);
  wings.position.set(0, 0.004, -0.015);
  paperPlane.add(bodyCone, wings);
  paperPlane.visible = false;

  // 3. Floating Pen: sleek stylus/fountain pen with glowing cyan nib
  const floatingPen = new THREE.Group();
  floatingPen.name = 'Toy_FloatingPen';
  const barrel = new THREE.Mesh(
    new THREE.CylinderGeometry(0.009, 0.011, 0.16, 12),
    new THREE.MeshStandardMaterial({ color: 0x1e3a8a, roughness: 0.25, metalness: 0.45 })
  );
  const goldBand = new THREE.Mesh(
    new THREE.CylinderGeometry(0.0115, 0.0115, 0.016, 12),
    new THREE.MeshStandardMaterial({ color: 0xfbbf24, roughness: 0.22, metalness: 0.85 })
  );
  goldBand.position.y = -0.035;
  const nib = new THREE.Mesh(
    new THREE.ConeGeometry(0.009, 0.035, 10),
    new THREE.MeshBasicMaterial({ color: 0x6ee7b7 })
  );
  nib.rotation.x = Math.PI;
  nib.position.y = -0.095;
  floatingPen.add(barrel, goldBand, nib);
  floatingPen.rotation.z = -0.45;
  floatingPen.visible = false;

  root.add(firefly, paperPlane, floatingPen);

  // Trail mote pool (12 lightweight spheres, scaled by viewerState.toyTrailScale)
  toyTrailNodes = [];
  toyTrailHistory = [];
  const moteGeo = new THREE.SphereGeometry(0.011, 8, 8);
  for (let i = 0; i < TRAIL_POOL_MAX; i++) {
    const moteMat = new THREE.MeshBasicMaterial({
      color: 0xfde047,
      transparent: true,
      opacity: 0.65 * (1 - i / TRAIL_POOL_MAX),
      depthWrite: false,
    });
    const mote = new THREE.Mesh(moteGeo, moteMat);
    mote.visible = false;
    root.add(mote);
    toyTrailNodes.push(mote);
    toyTrailHistory.push(new THREE.Vector3(0, 1.25, 0.55));
  }

  toyRootGroup = root;
  toyMeshes = { firefly, paperPlane, floatingPen };
  if (sceneContext.scene) {
    sceneContext.scene.add(root);
  }
  return root;
}

function buildHandableProps() {
  const root = new THREE.Group();
  root.name = 'MiyukiHandableProps';
  root.visible = false;

  const makeMat = (color, roughness = 0.45, metalness = 0.06, opts = {}) =>
    new THREE.MeshStandardMaterial({ color, roughness, metalness, ...opts });

  // 1. Teacup (ceramic cup + matcha tea surface + saucer)
  const teacup = new THREE.Group();
  teacup.name = 'Prop_Teacup';
  const cup = new THREE.Mesh(new THREE.CylinderGeometry(0.042, 0.030, 0.064, 16), makeMat(0xf8fafc, 0.22, 0.05));
  const tea = new THREE.Mesh(new THREE.CylinderGeometry(0.036, 0.036, 0.004, 14), makeMat(0x84cc16, 0.18, 0.02));
  tea.position.y = 0.022;
  const saucer = new THREE.Mesh(new THREE.CylinderGeometry(0.065, 0.052, 0.009, 16), makeMat(0xe2e8f0, 0.25, 0.05));
  saucer.position.y = -0.034;
  teacup.add(cup, tea, saucer);
  teacup.visible = false;

  // 2. Snack (strawberry cream pastry)
  const snack = new THREE.Group();
  snack.name = 'Prop_Snack';
  const pastry = new THREE.Mesh(new THREE.CylinderGeometry(0.042, 0.046, 0.034, 14), makeMat(0xfde68a, 0.65, 0.0));
  const icing = new THREE.Mesh(new THREE.CylinderGeometry(0.043, 0.043, 0.010, 14), makeMat(0xf9a8d4, 0.35, 0.0));
  icing.position.y = 0.018;
  const berry = new THREE.Mesh(new THREE.SphereGeometry(0.012, 10, 10), makeMat(0xf43f5e, 0.25, 0.0));
  berry.position.y = 0.029;
  snack.add(pastry, icing, berry);
  snack.visible = false;

  // 3. Plushie (mini Shiba plush)
  const plushie = new THREE.Group();
  plushie.name = 'Prop_Plushie';
  const furMat = makeMat(0xe6a15c, 0.85, 0.0);
  const creamMat = makeMat(0xfef3c7, 0.85, 0.0);
  const pBody = new THREE.Mesh(new THREE.SphereGeometry(0.068, 14, 12), furMat);
  const pBelly = new THREE.Mesh(new THREE.SphereGeometry(0.052, 12, 10), creamMat);
  pBelly.position.set(0, -0.008, 0.028);
  const pHead = new THREE.Mesh(new THREE.SphereGeometry(0.056, 14, 12), furMat);
  pHead.position.set(0, 0.088, 0.008);
  const earL = new THREE.Mesh(new THREE.ConeGeometry(0.018, 0.038, 6), furMat);
  earL.position.set(0.032, 0.135, 0.005);
  earL.rotation.z = -0.25;
  const earR = new THREE.Mesh(new THREE.ConeGeometry(0.018, 0.038, 6), furMat);
  earR.position.set(-0.032, 0.135, 0.005);
  earR.rotation.z = 0.25;
  plushie.add(pBody, pBelly, pHead, earL, earR);
  plushie.visible = false;

  // 4. Notebook (First High Academy study notebook)
  const notebook = new THREE.Group();
  notebook.name = 'Prop_Notebook';
  const cover = new THREE.Mesh(new THREE.BoxGeometry(0.145, 0.018, 0.195), makeMat(0x1e3a8a, 0.45, 0.12));
  const pages = new THREE.Mesh(new THREE.BoxGeometry(0.136, 0.014, 0.186), makeMat(0xfefce8, 0.78, 0.0));
  pages.position.x = 0.004;
  const crest = new THREE.Mesh(new THREE.BoxGeometry(0.035, 0.002, 0.035), makeMat(0xfbbf24, 0.25, 0.8));
  crest.position.y = 0.010;
  notebook.add(cover, pages, crest);
  notebook.visible = false;

  // 5. Umbrella (graceful pastel translucent parasol held overhead)
  const umbrella = new THREE.Group();
  umbrella.name = 'Prop_Umbrella';
  const shaft = new THREE.Mesh(new THREE.CylinderGeometry(0.007, 0.007, 0.72, 10), makeMat(0x334155, 0.35, 0.65));
  shaft.position.y = 0.34;
  const canopy = new THREE.Mesh(
    new THREE.ConeGeometry(0.46, 0.16, 16, 1, true),
    makeMat(0x93c5fd, 0.32, 0.05, { transparent: true, opacity: 0.78, side: THREE.DoubleSide })
  );
  canopy.position.y = 0.68;
  umbrella.add(shaft, canopy);
  umbrella.visible = false;

  root.add(teacup, snack, plushie, notebook, umbrella);
  propRootGroup = root;
  propMeshes = { teacup, snack, plushie, notebook, umbrella };
  applyInteractiveThermalProfile();
  return root;
}

function detachPropFromParent() {
  if (propRootGroup && propRootGroup.parent) {
    propRootGroup.parent.remove(propRootGroup);
  }
  attachedPropBone = null;
}

/**
 * Keeps the hand-bone-parented prop upright in character-root space regardless of VRM hand bone
 * local axis conventions (e.g., VRoid J_Bip_R_Hand localY points along fingers, localZ is up).
 */
function syncAttachedPropTransform(propKind, wave, animated) {
  if (!propRootGroup || !attachedPropBone || propKind === 'none') return;
  const isHandBone = attachedPropBone === boneMap['leftHand'] || attachedPropBone === boneMap['rightHand'];
  if (!isHandBone) return;

  if (viewerState.currentModelRoot) {
    viewerState.currentModelRoot.updateMatrixWorld(true);
    viewerState.currentModelRoot.getWorldQuaternion(_qRootWorld);
  } else {
    _qRootWorld.identity();
  }
  attachedPropBone.updateWorldMatrix(true, false);
  attachedPropBone.getWorldQuaternion(_qHandWorld);
  _qInvHandWorld.copy(_qHandWorld).invert();

  // Desired prop orientation in Miyuki's upright character space (+Y up, +Z forward)
  if (propKind === 'umbrella') {
    const gentleSway = animated ? Math.sin(viewerState.interactivePlay.propUsePhase * 0.7) * 0.04 : 0.0;
    _eulerProp.set(-0.06, 0, -0.08 + gentleSway, 'XYZ');
    _tmpWorldOffset.set(0.01, -0.02, 0.02);
  } else if (propKind === 'teacup') {
    _eulerProp.set(0, 0, 0, 'XYZ');
    _tmpWorldOffset.set(0.0, 0.045, 0.03);
  } else if (propKind === 'snack') {
    _eulerProp.set(0.10, 0, 0, 'XYZ');
    _tmpWorldOffset.set(0.0, 0.035, 0.025);
  } else if (propKind === 'plushie') {
    _eulerProp.set(0.06, -0.16, 0.04, 'XYZ');
    _tmpWorldOffset.set(-0.02, 0.035, 0.080);
  } else if (propKind === 'notebook') {
    _eulerProp.set(0.32, -0.18, 0.02, 'XYZ');
    _tmpWorldOffset.set(-0.02, 0.055, 0.085);
  } else {
    _eulerProp.set(0, 0, 0, 'XYZ');
    _tmpWorldOffset.set(0, 0.03, 0.03);
  }

  _qPropChar.setFromEuler(_eulerProp);
  propRootGroup.quaternion.copy(_qInvHandWorld).multiply(_qRootWorld).multiply(_qPropChar);

  // Convert character-space palm offset into hand-bone local position
  _tmpWorldOffset.applyQuaternion(_qRootWorld).applyQuaternion(_qInvHandWorld);
  propRootGroup.position.copy(_tmpWorldOffset);
}

function attachPropToHandSocket(propKind) {
  if (!propRootGroup) buildHandableProps();
  if (!propRootGroup || !propMeshes) return;

  for (const [k, mesh] of Object.entries(propMeshes)) {
    mesh.visible = (k === propKind);
  }
  if (propKind === 'none') {
    propRootGroup.visible = false;
    detachPropFromParent();
    return;
  }

  const useLeft = propKind === 'plushie' || propKind === 'notebook';
  const targetBone = boneMap[useLeft ? 'leftHand' : 'rightHand'] || viewerState.currentModelRoot || sceneContext.scene;
  if (!targetBone) {
    propRootGroup.visible = false;
    return;
  }
  if (propRootGroup.parent !== targetBone) {
    detachPropFromParent();
    targetBone.add(propRootGroup);
    attachedPropBone = targetBone;
  }

  if (targetBone === boneMap['leftHand'] || targetBone === boneMap['rightHand']) {
    syncAttachedPropTransform(propKind, 0.35, false);
  } else {
    propRootGroup.position.set(useLeft ? 0.22 : -0.22, 1.08, 0.26);
    propRootGroup.rotation.set(0, 0, 0);
  }
  propRootGroup.visible = !isInteractiveOverlayPaused();
  applyInteractiveThermalProfile();
}

/**
 * Sets the active draggable 3D finger toy (`none`, `firefly`, `paperPlane`, `floatingPen`).
 * @param {string} toyKind
 * @returns {string}
 */
export function setActiveToy(toyKind) {
  const clean = sanitizeToyKind(toyKind);
  const ip = viewerState.interactivePlay;
  ip.activeToy = clean;
  ip.toyCatchTimer = 0;

  if (!toyRootGroup && clean !== 'none' && sceneContext.scene) {
    buildStylizedToys();
  }
  if (toyRootGroup && toyMeshes) {
    if (sceneContext.scene && toyRootGroup.parent !== sceneContext.scene) {
      sceneContext.scene.add(toyRootGroup);
    }
    toyRootGroup.visible = clean !== 'none' && !isInteractiveOverlayPaused();
    for (const [k, group] of Object.entries(toyMeshes)) {
      group.visible = k === clean;
    }
    const trailColor = clean === 'firefly' ? 0xfde047 : (clean === 'paperPlane' ? 0x7dd3fc : 0x6ee7b7);
    for (const mote of toyTrailNodes) {
      mote.material.color.setHex(trailColor);
      mote.visible = false;
    }
  }
  if (clean === 'none') {
    ip.toyPointerActive = false;
    if (_wasToyDrivingLookAt) {
      _wasToyDrivingLookAt = false;
      viewerState.lookAtActive = false;
    }
  }
  applyInteractiveThermalProfile();
  return clean;
}

/**
 * Clears transient interactive play timers, Look-At ownership, and SpringBone tilt/shake bias
 * when a higher-priority mode (GroupDance, Dance, Story, ASMR) takes control.
 * @param {boolean} [clearToyAndProp=false]
 */
export function clearTransientInteractivePlay(clearToyAndProp = false) {
  const ip = viewerState.interactivePlay;
  ip.touchReactionTimer = 0;
  ip.activeTouchZone = null;
  ip.ikReachSide = null;
  ip.toyCatchTimer = 0;
  ip.toyPointerActive = false;
  ip.shakeTimer = 0;
  if (_wasToyDrivingLookAt || _wasTactileDrivingLookAt) {
    _wasToyDrivingLookAt = false;
    _wasTactileDrivingLookAt = false;
    viewerState.lookAtActive = false;
  }
  if (clearToyAndProp) {
    setActiveToy('none');
    handProp('none');
  }
  updateSpringBoneGravityBias(0, 0, 0);
}

/**
 * Updates the active finger toy's normalized screen target `ndcX, ndcY` in `[-1, 1]`.
 * @param {number} ndcX
 * @param {number} ndcY
 */
export function updateToyPointer(ndcX, ndcY) {
  const ip = viewerState.interactivePlay;
  const x = Number(ndcX);
  const y = Number(ndcY);
  ip.toyPointerNdcX = Number.isFinite(x) ? THREE.MathUtils.clamp(x, -1.0, 1.0) : 0.0;
  ip.toyPointerNdcY = Number.isFinite(y) ? THREE.MathUtils.clamp(y, -1.0, 1.0) : 0.0;
  ip.toyPointerActive = ip.activeToy !== 'none';
}

/**
 * Hands a procedural 3D prop to Miyuki (`none`, `teacup`, `snack`, `plushie`, `notebook`, `umbrella`).
 * @param {string} propKind
 * @returns {string}
 */
export function handProp(propKind) {
  const clean = sanitizePropKind(propKind);
  viewerState.interactivePlay.activeProp = clean;
  viewerState.interactivePlay.propUsePhase = 0.0;
  attachPropToHandSocket(clean);
  return clean;
}

/**
 * Applies phone gravity tilt bias `[-1, 1]` to balance sway and VRM SpringBone gravity.
 * @param {number} tiltX
 * @param {number} tiltY
 */
export function setDeviceTilt(tiltX, tiltY) {
  const x = Number(tiltX);
  const y = Number(tiltY);
  const ip = viewerState.interactivePlay;
  ip.deviceTiltGoalX = Number.isFinite(x) ? THREE.MathUtils.clamp(x, -1.0, 1.0) : 0.0;
  ip.deviceTiltGoalY = Number.isFinite(y) ? THREE.MathUtils.clamp(y, -1.0, 1.0) : 0.0;
}

/**
 * Triggers a gentle-shake surprised/dizzy giggle reaction + SpringBone hair impulse.
 * @param {number} intensity
 */
export function triggerPhoneShake(intensity = 0.7) {
  const num = Number(intensity);
  const safe = Number.isFinite(num) ? THREE.MathUtils.clamp(num, 0.1, 1.0) : 0.7;
  const ip = viewerState.interactivePlay;
  ip.shakeIntensity = safe;
  ip.shakeTimer = 1.6;
}

/**
 * Applies the active thermal tier's interactive degradation knobs (prop shadows, toy trail count).
 */
export function applyInteractiveThermalProfile() {
  const allowShadows = Boolean(viewerState.propShadows);
  if (propRootGroup) {
    propRootGroup.traverse((obj) => {
      if (obj && obj.isMesh) {
        obj.castShadow = allowShadows;
        obj.receiveShadow = allowShadows;
      }
    });
  }
  const activeTrailCount = Math.round(
    TRAIL_POOL_MAX * THREE.MathUtils.clamp(Number(viewerState.toyTrailScale ?? 1.0), 0.0, 1.0)
  );
  for (let i = activeTrailCount; i < toyTrailNodes.length; i++) {
    toyTrailNodes[i].visible = false;
  }
}

/**
 * Returns diagnostics for headless V8 unit tests.
 */
export function getInteractivePlayDiagnostics() {
  const activeTrailBudget = Math.round(
    TRAIL_POOL_MAX * THREE.MathUtils.clamp(Number(viewerState.toyTrailScale ?? 1.0), 0.0, 1.0)
  );
  return {
    activeToy: viewerState.interactivePlay.activeToy,
    activeProp: viewerState.interactivePlay.activeProp,
    activeTouchZone: viewerState.interactivePlay.activeTouchZone,
    interactiveIkEnabled: Boolean(viewerState.interactiveIkEnabled),
    toyTrailScale: Number(viewerState.toyTrailScale ?? 1.0),
    activeTrailBudget,
    propShadows: Boolean(viewerState.propShadows),
    gestureMirrorAllowed: Boolean(viewerState.gestureMirrorAllowed),
    propVisible: Boolean(propRootGroup && propRootGroup.visible),
    toyVisible: Boolean(toyRootGroup && toyRootGroup.visible),
    attachedPropBoneName: attachedPropBone ? (attachedPropBone.name || 'mounted') : null,
  };
}

function updateSpringBoneGravityBias(tiltX, tiltY, shakeOsc) {
  const vrm = viewerState.currentVRM;
  const joints = vrm?.springBoneManager?.joints;
  if (!joints) return;
  for (const joint of joints) {
    const settings = joint?.settings;
    const gDir = settings?.gravityDir;
    if (!gDir) continue;
    if (!joint.userData) joint.userData = {};
    if (!joint.userData._baseGravityDir) {
      joint.userData._baseGravityDir = gDir.clone();
    }
    const base = joint.userData._baseGravityDir;
    _tmpGrav.set(
      base.x + tiltX * 0.36 + shakeOsc * 0.55,
      base.y,
      base.z + tiltY * 0.24
    ).normalize();
    gDir.copy(_tmpGrav);
  }
}

/**
 * Advances all Phase 3A interactive play layers:
 * touch zone reactions, 2-bone IK hand reach, 3D finger toys, hand props, device tilt, and shake impulses.
 * @param {number} dt
 * @param {number} elapsedTime
 */
export function updateInteractivePlay(dt, elapsedTime) {
  const ip = viewerState.interactivePlay;
  const paused = isInteractiveOverlayPaused();
  if (!ip.microBoosts) {
    ip.microBoosts = { cheekBlush: 0.0, softCatSmile: 0.0, surprised: 0.0 };
  }
  ip.microBoosts.cheekBlush = 0.0;
  ip.microBoosts.softCatSmile = 0.0;
  ip.microBoosts.surprised = 0.0;

  // Smooth device tilt even when paused, but apply zero posture deltas when paused (preserves ASMR/Dance)
  const tiltLerp = Math.min(1.0, dt * 8.0);
  ip.deviceTiltX = THREE.MathUtils.lerp(ip.deviceTiltX, paused ? 0.0 : ip.deviceTiltGoalX, tiltLerp);
  ip.deviceTiltY = THREE.MathUtils.lerp(ip.deviceTiltY, paused ? 0.0 : ip.deviceTiltGoalY, tiltLerp);

  if (paused) {
    if (toyRootGroup) toyRootGroup.visible = false;
    if (propRootGroup) propRootGroup.visible = false;
    ip.touchReactionTimer = 0;
    ip.activeTouchZone = null;
    ip.ikReachSide = null;
    ip.toyCatchTimer = 0;
    ip.shakeTimer = 0;
    if (_wasToyDrivingLookAt || _wasTactileDrivingLookAt) {
      _wasToyDrivingLookAt = false;
      _wasTactileDrivingLookAt = false;
      viewerState.lookAtActive = false;
    }
    updateSpringBoneGravityBias(0, 0, 0);
    return;
  }

  const propHandSide = ip.activeProp === 'none'
    ? null
    : ((ip.activeProp === 'plushie' || ip.activeProp === 'notebook') ? 'left' : 'right');

  // 1. Device Tilt gentle balance sway + SpringBone gravity vector bias
  let shakeOsc = 0.0;
  if (ip.shakeTimer > 0) {
    ip.shakeTimer = Math.max(0.0, ip.shakeTimer - dt);
    const shakeEnv = ip.shakeTimer / 1.6;
    shakeOsc = Math.sin(elapsedTime * 18.0) * shakeEnv * ip.shakeIntensity;
    applyCharacterWorldDelta('head', 0.05 * shakeEnv, shakeOsc * 0.14, shakeOsc * 0.18);
    applyCharacterWorldDelta('spine', 0, 0, shakeOsc * 0.06);
    ip.microBoosts.cheekBlush = Math.max(ip.microBoosts.cheekBlush, 0.55 * shakeEnv);
    if (shakeEnv > 0.55) {
      ip.microBoosts.surprised = Math.max(ip.microBoosts.surprised, 0.65 * shakeEnv);
    } else {
      ip.microBoosts.softCatSmile = Math.max(ip.microBoosts.softCatSmile, 0.55 * shakeEnv);
    }
  }

  if (Math.abs(ip.deviceTiltX) > 0.005 || Math.abs(ip.deviceTiltY) > 0.005) {
    applyCharacterWorldDelta('spine', ip.deviceTiltY * 0.045, 0, -ip.deviceTiltX * 0.065);
    applyCharacterWorldDelta('chest', ip.deviceTiltY * 0.035, 0, -ip.deviceTiltX * 0.055);
    applyCharacterWorldDelta('head', -ip.deviceTiltY * 0.025, ip.deviceTiltX * 0.04, ip.deviceTiltX * 0.05);
  }
  updateSpringBoneGravityBias(ip.deviceTiltX, ip.deviceTiltY, shakeOsc);

  // 2. Multi-zone touch reactions & 2-bone analytic JS IK hand reach
  if (ip.touchReactionTimer > 0) {
    ip.touchReactionTimer = Math.max(0.0, ip.touchReactionTimer - dt);
    const env = Math.sin((ip.touchReactionTimer / Math.max(0.2, ip.touchReactionDuration)) * Math.PI);
    const z = ip.activeTouchZone;
    if (z === 'cheekLeft' || z === 'cheekRight') {
      const leanSign = z === 'cheekLeft' ? -1.0 : 1.0;
      applyCharacterWorldDelta('head', 0.04 * env, leanSign * 0.12 * env, leanSign * 0.14 * env);
      ip.microBoosts.cheekBlush = Math.max(ip.microBoosts.cheekBlush, 0.80 * env);
      ip.microBoosts.softCatSmile = Math.max(ip.microBoosts.softCatSmile, 0.50 * env);
    } else if (z === 'noseBoop') {
      applyCharacterWorldDelta('head', -0.11 * env, 0, Math.sin(elapsedTime * 10.0) * 0.05 * env);
      ip.microBoosts.cheekBlush = Math.max(ip.microBoosts.cheekBlush, 0.60 * env);
      if (ip.touchReactionTimer > ip.touchReactionDuration * 0.55) {
        ip.microBoosts.surprised = Math.max(ip.microBoosts.surprised, 0.72 * env);
      } else {
        ip.microBoosts.softCatSmile = Math.max(ip.microBoosts.softCatSmile, 0.65 * env);
      }
    } else if (z === 'hairRibbon') {
      applyCharacterWorldDelta('head', 0.03 * env, -0.09 * env, 0.08 * env);
      ip.microBoosts.cheekBlush = Math.max(ip.microBoosts.cheekBlush, 0.50 * env);
    } else if (z === 'bodyTap') {
      applyCharacterWorldDelta('chest', 0.02 * env, Math.sin(elapsedTime * 9.0) * 0.06 * env, 0);
      ip.microBoosts.softCatSmile = Math.max(ip.microBoosts.softCatSmile, 0.50 * env);
    } else if (z === 'handLeft' || z === 'handRight') {
      ip.microBoosts.softCatSmile = Math.max(ip.microBoosts.softCatSmile, 0.55 * env);
      ip.microBoosts.cheekBlush = Math.max(ip.microBoosts.cheekBlush, 0.42 * env);
      const isLeft = z === 'handLeft';
      const reachSide = isLeft ? 'left' : 'right';
      getCharacterSpaceWorldPoint(isLeft ? 0.22 : -0.22, 1.18, 0.38, _tmpTarget);
      if (viewerState.interactiveIkEnabled) {
        if (!viewerState.arWalk.isWalking && propHandSide !== reachSide) {
          applyTwoBoneArmReach(reachSide, _tmpTarget, env);
        }
      } else {
        // Severe thermal fallback: simplified look-at glance toward hand
        viewerState.lookAtTarget.set(isLeft ? 0.35 : -0.35, -0.15);
        viewerState.lookAtActive = true;
        _wasTactileDrivingLookAt = true;
      }
    }
  } else if (ip.activeTouchZone !== null) {
    ip.activeTouchZone = null;
    ip.ikReachSide = null;
    if (_wasTactileDrivingLookAt) {
      _wasTactileDrivingLookAt = false;
      if (!_wasToyDrivingLookAt) viewerState.lookAtActive = false;
    }
  }

  // 3. Draggable 3D finger toys (firefly / paperPlane / floatingPen)
  if (ip.activeToy !== 'none') {
    if (!toyRootGroup && sceneContext.scene) {
      buildStylizedToys();
      setActiveToy(ip.activeToy);
    }
    if (toyRootGroup && toyMeshes) {
      toyRootGroup.visible = true;
      const activeObj = toyMeshes[ip.activeToy];
      const rootPos = viewerState.currentModelRoot?.position;
      const rx = rootPos ? rootPos.x : 0;
      const rz = rootPos ? rootPos.z : 0;

      const hoverX = ip.toyPointerActive
        ? ip.toyPointerNdcX * 0.65
        : Math.sin(elapsedTime * 1.35) * 0.36;
      const hoverY = ip.toyPointerActive
        ? 1.24 + ip.toyPointerNdcY * 0.42
        : 1.34 + Math.sin(elapsedTime * 2.1) * 0.14;
      const hoverZ = 0.52 + Math.cos(elapsedTime * 1.1) * 0.08;

      _tmpToyGoal.set(rx + THREE.MathUtils.clamp(hoverX, -0.75, 0.75), THREE.MathUtils.clamp(hoverY, 0.78, 1.76), rz + hoverZ);
      if (activeObj) {
        if (activeObj.position.lengthSq() < 1e-4) {
          activeObj.position.copy(_tmpToyGoal);
        }
        _tmpToyVel.copy(_tmpToyGoal).sub(activeObj.position);
        activeObj.position.lerp(_tmpToyGoal, Math.min(1.0, dt * 9.0));
        _tmpToyWorld.copy(activeObj.position);

        if (ip.activeToy === 'firefly') {
          const s = 0.92 + Math.sin(elapsedTime * 7.5) * 0.16;
          activeObj.scale.set(s, s, s);
        } else if (ip.activeToy === 'paperPlane') {
          activeObj.rotation.z = THREE.MathUtils.clamp(-_tmpToyVel.x * 2.5, -0.7, 0.7);
          activeObj.rotation.x = THREE.MathUtils.clamp(-_tmpToyVel.y * 1.8, -0.5, 0.5);
          activeObj.rotation.y = Math.atan2(_tmpToyVel.x, Math.max(0.15, Math.abs(_tmpToyVel.z) + 0.35));
        } else if (ip.activeToy === 'floatingPen') {
          activeObj.rotation.z = -0.35 + Math.sin(elapsedTime * 3.0) * 0.18;
          activeObj.rotation.y = elapsedTime * 1.6;
        }

        // Update thermal-scaled trail motes
        const activeTrailCount = Math.round(
          TRAIL_POOL_MAX * THREE.MathUtils.clamp(Number(viewerState.toyTrailScale ?? 1.0), 0.0, 1.0)
        );
        toyTrailAccum += dt;
        if (activeTrailCount > 0 && toyTrailAccum >= 0.032) {
          toyTrailAccum = 0;
          for (let i = TRAIL_POOL_MAX - 1; i > 0; i--) {
            toyTrailHistory[i].copy(toyTrailHistory[i - 1]);
          }
          toyTrailHistory[0].copy(_tmpToyWorld);
        }
        for (let i = 0; i < toyTrailNodes.length; i++) {
          const mote = toyTrailNodes[i];
          if (i < activeTrailCount) {
            mote.visible = true;
            mote.position.copy(toyTrailHistory[i]);
            const scale = Math.max(0.25, 1.0 - i / Math.max(1, activeTrailCount));
            mote.scale.set(scale, scale, scale);
          } else {
            mote.visible = false;
          }
        }

        // Drive Miyuki's eye/head look-at toward toy
        const normLookX = THREE.MathUtils.clamp((_tmpToyWorld.x - rx) / 0.75, -1.0, 1.0);
        const normLookY = THREE.MathUtils.clamp((_tmpToyWorld.y - 1.38) / 0.55, -1.0, 1.0);
        viewerState.lookAtTarget.set(normLookX, normLookY);
        viewerState.lookAtActive = true;
        _wasToyDrivingLookAt = true;

        // Reach-and-catch 2-bone IK (gated by thermal tier & yields to active prop hand / AR walk)
        if (viewerState.interactiveIkEnabled && !viewerState.arWalk.isWalking) {
          const reachSide = _tmpToyWorld.x >= rx ? 'left' : 'right';
          if (propHandSide !== reachSide) {
            applyTwoBoneArmReach(reachSide, _tmpToyWorld, 0.90);
          }

          const handBone = boneMap[reachSide === 'left' ? 'leftHand' : 'rightHand'];
          if (handBone) {
            handBone.updateWorldMatrix(true, false);
            handBone.getWorldPosition(_tmpWrist);
            if (_tmpWrist.distanceTo(_tmpToyWorld) < 0.24) {
              ip.toyCatchTimer = Math.max(ip.toyCatchTimer, 0.65);
            }
          }
        }
        if (ip.toyCatchTimer > 0) {
          ip.toyCatchTimer = Math.max(0, ip.toyCatchTimer - dt);
          ip.microBoosts.softCatSmile = Math.max(ip.microBoosts.softCatSmile, 0.65);
          ip.microBoosts.cheekBlush = Math.max(ip.microBoosts.cheekBlush, 0.32);
        }
      }
    }
  } else {
    if (toyRootGroup) toyRootGroup.visible = false;
    if (_wasToyDrivingLookAt) {
      _wasToyDrivingLookAt = false;
      viewerState.lookAtActive = false;
    }
  }

  // 4. Handable 3D props + themed use poses (degrading to static hold on severe thermal)
  if (ip.activeProp !== 'none') {
    if (!propRootGroup || (boneMap['rightHand'] && attachedPropBone !== boneMap['rightHand'] && attachedPropBone !== boneMap['leftHand'])) {
      attachPropToHandSocket(ip.activeProp);
    }
    if (propRootGroup) {
      propRootGroup.visible = true;
    }
    ip.propUsePhase += dt * 1.85;
    const p = ip.activeProp;
    const animated = Boolean(viewerState.interactiveIkEnabled);
    const wave = animated ? (0.5 + 0.5 * Math.sin(ip.propUsePhase)) : 0.35;

    if (p === 'teacup') {
      if (animated) {
        getCharacterSpaceWorldPoint(-0.12, 1.21 + wave * 0.11, 0.28, _tmpTarget);
        applyTwoBoneArmReach('right', _tmpTarget, 0.95);
        applyCharacterWorldDelta('head', 0.06 * wave, -0.04 * wave, 0);
      } else {
        applyCharacterWorldDelta('rightUpperArm', -0.58, 0, 0.18);
        applyCharacterWorldDelta('rightLowerArm', -0.72, 0, 0);
      }
    } else if (p === 'snack') {
      if (animated) {
        getCharacterSpaceWorldPoint(-0.09, 1.27 + wave * 0.10, 0.25, _tmpTarget);
        applyTwoBoneArmReach('right', _tmpTarget, 0.95);
      } else {
        applyCharacterWorldDelta('rightUpperArm', -0.64, 0, 0.22);
        applyCharacterWorldDelta('rightLowerArm', -0.82, 0, 0);
      }
      ip.microBoosts.softCatSmile = Math.max(ip.microBoosts.softCatSmile, 0.45);
    } else if (p === 'plushie') {
      if (animated) {
        getCharacterSpaceWorldPoint(0.08, 1.15 + wave * 0.025, 0.20, _tmpTarget);
        applyTwoBoneArmReach('left', _tmpTarget, 0.95);
        applyCharacterWorldDelta('head', 0.05, 0.07, 0.08 * wave);
      } else {
        applyCharacterWorldDelta('leftUpperArm', -0.52, 0, -0.22);
        applyCharacterWorldDelta('leftLowerArm', -0.78, 0, 0);
      }
      ip.microBoosts.cheekBlush = Math.max(ip.microBoosts.cheekBlush, 0.35);
    } else if (p === 'notebook') {
      if (animated) {
        getCharacterSpaceWorldPoint(0.11, 1.16, 0.30, _tmpTarget);
        applyTwoBoneArmReach('left', _tmpTarget, 0.95);
        applyCharacterWorldDelta('head', 0.16 + wave * 0.04, 0.06, 0);
      } else {
        applyCharacterWorldDelta('leftUpperArm', -0.56, 0, -0.18);
        applyCharacterWorldDelta('leftLowerArm', -0.72, 0, 0);
      }
    } else if (p === 'umbrella') {
      if (animated) {
        getCharacterSpaceWorldPoint(-0.22, 1.24, 0.18, _tmpTarget);
        applyTwoBoneArmReach('right', _tmpTarget, 0.95);
      } else {
        applyCharacterWorldDelta('rightUpperArm', -0.62, 0, 0.08);
        applyCharacterWorldDelta('rightLowerArm', -0.68, 0, 0);
      }
    }

    syncAttachedPropTransform(p, wave, animated);
  } else if (propRootGroup) {
    propRootGroup.visible = false;
  }
}

/**
 * Handles pointer-drag capture for an active finger toy.
 * Returns true if the interactive toy consumed the pointer event.
 */
export function handleInteractivePointerDown(ndcX, ndcY) {
  if (viewerState.interactivePlay.activeToy === 'none' || isInteractiveOverlayPaused()) {
    return false;
  }
  updateToyPointer(ndcX, ndcY);
  return true;
}

export function handleInteractivePointerMove(ndcX, ndcY) {
  if (viewerState.interactivePlay.activeToy === 'none' || !viewerState.interactivePlay.toyPointerActive) {
    return false;
  }
  updateToyPointer(ndcX, ndcY);
  return true;
}

export function handleInteractivePointerUp() {
  if (!viewerState.interactivePlay.toyPointerActive) return false;
  viewerState.interactivePlay.toyPointerActive = false;
  return true;
}

/**
 * Handles a completed pointer tap on the avatar mesh using bone-aware multi-zone classification.
 * @param {{x: number, y: number, z: number}} hitPoint
 * @returns {string}
 */
export function handleInteractiveTouchHit(hitPoint) {
  const zone = classifyTouchZone(hitPoint, null);
  return triggerTouchZone(zone, true);
}

/**
 * Registers interactive play callbacks onto `viewerState` for acyclic invocation from `vrmaPlayer.js`.
 */
export function registerInteractivePlayHooks() {
  viewerState.onInteractivePointerDownFn = handleInteractivePointerDown;
  viewerState.onInteractivePointerMoveFn = handleInteractivePointerMove;
  viewerState.onInteractivePointerUpFn = handleInteractivePointerUp;
  viewerState.onInteractiveTouchHitFn = handleInteractiveTouchHit;
  viewerState.detachInteractivePropFn = detachPropFromParent;
}

registerInteractivePlayHooks();

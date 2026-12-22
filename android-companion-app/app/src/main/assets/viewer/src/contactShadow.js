/**
 * Grounded soft foot + pelvis contact shadow ovals for primary avatar and group dancers.
 * Visible on opaque 3D stages and cleanly hidden in AR Desk Mode (which uses shadowCatcherPlane).
 * @module contactShadow
 */
import * as THREE from 'three';
import { viewerState, boneMap } from './state.js';
import { sceneContext } from './scene.js';

const SHADOW_VERT = /* glsl */ `
  varying vec2 vUv;
  void main() {
    vUv = uv;
    gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
  }
`;

const SHADOW_FRAG = /* glsl */ `
  precision mediump float;
  uniform float uOpacity;
  uniform vec3 uColor;
  varying vec2 vUv;
  void main() {
    vec2 p = (vUv - 0.5) * 2.0;
    float r2 = dot(p, p);
    if (r2 >= 1.0) discard;
    float falloff = exp(-r2 * 3.1) * (1.0 - smoothstep(0.55, 1.0, r2));
    float alpha = clamp(falloff * uOpacity, 0.0, 0.78);
    if (alpha < 0.004) discard;
    gl_FragColor = vec4(uColor, alpha);
  }
`;

const _tmpLeft = new THREE.Vector3();
const _tmpRight = new THREE.Vector3();
const _tmpHips = new THREE.Vector3();
const _tmpRoot = new THREE.Vector3();

let sharedGeo = null;
let shadowRootGroup = null;
/** @type {Array<{left: THREE.Mesh, right: THREE.Mesh, torso: THREE.Mesh}>} */
const dancerPools = [];

function createShadowOval(radiusX, radiusZ, baseOpacity) {
  if (!sharedGeo) {
    sharedGeo = new THREE.PlaneGeometry(1, 1);
    sharedGeo.rotateX(-Math.PI / 2);
  }
  const mat = new THREE.ShaderMaterial({
    uniforms: {
      uOpacity: { value: baseOpacity },
      uColor: { value: new THREE.Color(0.05, 0.07, 0.12) },
    },
    vertexShader: SHADOW_VERT,
    fragmentShader: SHADOW_FRAG,
    transparent: true,
    depthWrite: false,
    depthTest: true,
    polygonOffset: true,
    polygonOffsetFactor: -1,
    polygonOffsetUnits: -2,
    toneMapped: false,
  });
  const mesh = new THREE.Mesh(sharedGeo, mat);
  mesh.scale.set(radiusX * 2, 1, radiusZ * 2);
  mesh.renderOrder = 1;
  mesh.frustumCulled = false;
  mesh.visible = false;
  return mesh;
}

function ensureDancerPool(count) {
  if (!shadowRootGroup && sceneContext.scene) {
    shadowRootGroup = new THREE.Group();
    shadowRootGroup.name = 'MiyukiContactShadows';
    sceneContext.scene.add(shadowRootGroup);
  }
  if (!shadowRootGroup) return;

  while (dancerPools.length < count) {
    const slot = {
      left: createShadowOval(0.11, 0.15, 0.34),
      right: createShadowOval(0.11, 0.15, 0.34),
      torso: createShadowOval(0.28, 0.24, 0.22),
    };
    shadowRootGroup.add(slot.torso, slot.left, slot.right);
    dancerPools.push(slot);
  }
}

function updateSlotShadow(slot, root, leftNode, rightNode, hipsNode, stageFloorY, baseStrength) {
  if (!root || !root.visible) {
    slot.left.visible = false;
    slot.right.visible = false;
    slot.torso.visible = false;
    return;
  }

  const shadowY = stageFloorY + 0.003;
  root.getWorldPosition(_tmpRoot);

  if (leftNode) {
    leftNode.getWorldPosition(_tmpLeft);
    const hL = Math.max(0.0, _tmpLeft.y - (stageFloorY + 0.06));
    const attenL = THREE.MathUtils.clamp(1.0 - hL * 2.4, 0.0, 1.0);
    const spreadL = 1.0 + hL * 0.85;
    slot.left.position.set(_tmpLeft.x, shadowY, _tmpLeft.z);
    slot.left.scale.set(0.22 * spreadL, 1, 0.28 * spreadL);
    slot.left.material.uniforms.uOpacity.value = 0.36 * baseStrength * attenL;
    slot.left.visible = attenL > 0.02;
  } else {
    slot.left.visible = false;
  }

  if (rightNode) {
    rightNode.getWorldPosition(_tmpRight);
    const hR = Math.max(0.0, _tmpRight.y - (stageFloorY + 0.06));
    const attenR = THREE.MathUtils.clamp(1.0 - hR * 2.4, 0.0, 1.0);
    const spreadR = 1.0 + hR * 0.85;
    slot.right.position.set(_tmpRight.x, shadowY, _tmpRight.z);
    slot.right.scale.set(0.22 * spreadR, 1, 0.28 * spreadR);
    slot.right.material.uniforms.uOpacity.value = 0.36 * baseStrength * attenR;
    slot.right.visible = attenR > 0.02;
  } else {
    slot.right.visible = false;
  }

  if (hipsNode) {
    hipsNode.getWorldPosition(_tmpHips);
    const hT = Math.max(0.0, _tmpHips.y - (stageFloorY + 0.72));
    const attenT = THREE.MathUtils.clamp(1.0 - hT * 0.85, 0.35, 1.0);
    slot.torso.position.set(_tmpHips.x, shadowY - 0.0005, _tmpHips.z);
    slot.torso.scale.set(0.58 * (1.0 + hT * 0.25), 1, 0.48 * (1.0 + hT * 0.25));
    slot.torso.material.uniforms.uOpacity.value = 0.20 * baseStrength * attenT;
    slot.torso.visible = true;
  } else {
    slot.torso.position.set(_tmpRoot.x, shadowY - 0.0005, _tmpRoot.z);
    slot.torso.scale.set(0.56, 1, 0.46);
    slot.torso.material.uniforms.uOpacity.value = 0.20 * baseStrength;
    slot.torso.visible = true;
  }
}

/**
 * Updates grounded foot + pelvis contact shadows for the primary avatar and active group dancers.
 * Hidden automatically in AR Desk Mode and whenever no avatar is mounted.
 */
export function updateContactShadows() {
  const isAr = Boolean(viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode');
  const primaryRoot = viewerState.currentModelRoot;

  if (isAr && primaryRoot && sceneContext.shadowCatcherPlane) {
    primaryRoot.getWorldPosition(_tmpRoot);
    sceneContext.shadowCatcherPlane.position.set(_tmpRoot.x, 0.001, _tmpRoot.z);
  }

  const arWalkShadowActive = isAr && Boolean(
    viewerState.arWalk &&
      (viewerState.arWalk.isWalking || viewerState.arWalk.settleTimer > 0 || viewerState.arWalk.hasOffset)
  );

  if ((isAr && !arWalkShadowActive) || !primaryRoot || !sceneContext.scene) {
    if (shadowRootGroup) shadowRootGroup.visible = false;
    return;
  }

  const backups = viewerState.groupDance?.isActive ? (viewerState.groupDance.backupDancers || []) : [];
  ensureDancerPool(1 + backups.length);
  if (!shadowRootGroup) return;

  shadowRootGroup.visible = true;
  // Stage floor elevation (Modern Loft woven rug sits at y = 0.005 in procedural fallback, 0.0015 in authored GLB)
  const stageFloorY = isAr
    ? 0.0
    : (viewerState.currentRoomStage === 'Modern Loft' && !viewerState.modernLoftAuthoredLoaded ? 0.0105 : 0.0);
  const baseStrength = isAr ? 0.65 : (viewerState.currentRoomStage === 'Gaussian Splat Room' ? 0.75 : 1.0);

  const primaryLeft = boneMap['leftFoot'] || viewerState.currentVRM?.humanoid?.getRawBoneNode?.('leftFoot') || null;
  const primaryRight = boneMap['rightFoot'] || viewerState.currentVRM?.humanoid?.getRawBoneNode?.('rightFoot') || null;
  const primaryHips = boneMap['hips'] || viewerState.currentVRM?.humanoid?.getRawBoneNode?.('hips') || null;
  updateSlotShadow(dancerPools[0], primaryRoot, primaryLeft, primaryRight, primaryHips, stageFloorY, baseStrength);

  for (let i = 0; i < backups.length; i++) {
    const b = backups[i];
    const hum = b?.vrm?.humanoid;
    const bLeft = hum?.getRawBoneNode?.('leftFoot') || hum?.humanBones?.leftFoot?.node || null;
    const bRight = hum?.getRawBoneNode?.('rightFoot') || hum?.humanBones?.rightFoot?.node || null;
    const bHips = hum?.getRawBoneNode?.('hips') || hum?.humanBones?.hips?.node || null;
    updateSlotShadow(dancerPools[i + 1], b?.root, bLeft, bRight, bHips, stageFloorY, baseStrength);
  }

  for (let i = 1 + backups.length; i < dancerPools.length; i++) {
    dancerPools[i].left.visible = false;
    dancerPools[i].right.visible = false;
    dancerPools[i].torso.visible = false;
  }
}

/**
 * Returns the contact shadow root group for inspection in tests.
 * @returns {THREE.Group|null}
 */
export function getContactShadowGroup() {
  return shadowRootGroup;
}

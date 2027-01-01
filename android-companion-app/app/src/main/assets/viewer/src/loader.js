/**
 * VRM / glTF model loader, disposal, body morph GPU + CPU fallback, and rig initialization.
 * @module loader
 */
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { VRMLoaderPlugin, VRMUtils } from '@pixiv/three-vrm';
import {
  viewerState,
  boneMap,
  boneInitQuats,
  boneInitPositions,
  boneWorldQuats,
  boneAnglesCurrent,
  boneAnglesGoal,
  morphTargetsCurrent,
  skinnedMeshes,
  sculptableBodyMeshes,
  mtoonOutlineMaterials,
  animationActions,
  clipFingerCoverage,
  clipHasHipsPosition,
} from './state.js';
import { sceneContext } from './scene.js';
import { applyRenderStyleProfile } from './pbrStyle.js';
import { isShibaMiyukiAvatar, isSharedAnimePolishTexture } from './animePolish.js';
import {
  BODY_MORPHS,
  JBIP_TO_HUMANOID,
  HUMANOID_BONE_NAMES,
  detectArkit52FallbackAvailability,
  ensureBoneAngleState,
  notifyAndroid,
} from './expressions.js';
import {
  stopVrmaDance,
  loadSkeletalAnimations,
  clearPostMixerBoneOverrides,
} from './vrmaPlayer.js';

/**
 * Creates a GLTFLoader pre-registered with VRMLoaderPlugin.
 * @returns {GLTFLoader}
 */
export function createGLTFLoader() {
  const loader = new GLTFLoader();
  loader.register((parser) => new VRMLoaderPlugin(parser));
  return loader;
}

/**
 * Disposes and unmounts any currently loaded avatar model and resets rig maps.
 */
export function clearCurrentModel() {
  if (typeof viewerState.cancelArWalkFn === 'function') {
    viewerState.cancelArWalkFn(true);
  }
  if (typeof viewerState.detachInteractivePropFn === 'function') {
    viewerState.detachInteractivePropFn();
  }
  if (typeof viewerState.resetLipSyncCoarticulationFn === 'function') {
    viewerState.resetLipSyncCoarticulationFn();
  }
  if (typeof viewerState.detachWardrobeStudioFn === 'function') {
    viewerState.detachWardrobeStudioFn();
  }
  if (typeof viewerState.clearHoloChalkPointingFn === 'function') {
    viewerState.clearHoloChalkPointingFn();
  }
  if (typeof viewerState.clearLivePoseFn === 'function') {
    viewerState.clearLivePoseFn();
  }
  if (typeof viewerState.onClearLookDevSdfFn === 'function') {
    viewerState.onClearLookDevSdfFn();
  }
  if (typeof viewerState.stopGroupDanceFn === 'function') {
    viewerState.stopGroupDanceFn(true);
  }
  clearPostMixerBoneOverrides();
  stopVrmaDance(true);
  if (viewerState.animationMixer) {
    viewerState.animationMixer.stopAllAction();
    if (viewerState.currentModelRoot) {
      viewerState.animationMixer.uncacheRoot(viewerState.currentModelRoot);
    }
    viewerState.animationMixer = null;
  }
  for (const k of Object.keys(animationActions)) delete animationActions[k];
  for (const k of Object.keys(clipFingerCoverage)) delete clipFingerCoverage[k];
  for (const k of Object.keys(clipHasHipsPosition)) delete clipHasHipsPosition[k];
  viewerState.currentAction = null;
  viewerState.currentActionName = 'Idle';

  if (viewerState.currentModelRoot) {
    viewerState.currentModelRoot.traverse((obj) => {
      if (obj && (obj.isMesh || obj.isSkinnedMesh)) {
        if (obj.userData && obj.userData._origDualStyleMat) {
          obj.material = obj.userData._origDualStyleMat;
        }
        const pbrMat = obj.userData && obj.userData._pbrDualStyleMat;
        if (pbrMat) {
          const list = Array.isArray(pbrMat) ? pbrMat : [pbrMat];
          list.forEach((m) => {
            if (m) {
              m.envMap = null;
              if (m.bumpMap && m.bumpMap.userData && m.bumpMap.userData.isSharedWardrobeWeaveTexture) {
                m.bumpMap = null;
              }
              if (typeof m.dispose === 'function') m.dispose();
            }
          });
          obj.userData._pbrDualStyleMat = null;
        }
        // Detach shared HDRI envMaps, singleton hair matcap, and shared weave textures before VRMUtils.deepDispose
        const origMats = obj.material ? (Array.isArray(obj.material) ? obj.material : [obj.material]) : [];
        origMats.forEach((m) => {
          if (!m) return;
          if (m.envMap) m.envMap = null;
          if (m.matcapTexture && isSharedAnimePolishTexture(m.matcapTexture)) {
            m.matcapTexture = null;
          }
          if (m.bumpMap && m.bumpMap.userData && m.bumpMap.userData.isSharedWardrobeWeaveTexture) {
            m.bumpMap = null;
          }
        });
      }
    });
    if (sceneContext.scene) {
      sceneContext.scene.remove(viewerState.currentModelRoot);
    }
    VRMUtils.deepDispose(viewerState.currentModelRoot);
    viewerState.currentModelRoot = null;
  }
  viewerState.currentVRM = null;
  viewerState.currentGLTF = null;
  viewerState.hasArkit52Fallback = false;
  viewerState.arkit52MorphCount = 0;
  skinnedMeshes.length = 0;
  sculptableBodyMeshes.length = 0;
  mtoonOutlineMaterials.length = 0;
  for (const k of Object.keys(boneMap)) delete boneMap[k];
  for (const k of Object.keys(boneInitQuats)) delete boneInitQuats[k];
  for (const k of Object.keys(boneInitPositions)) delete boneInitPositions[k];
  for (const k of Object.keys(boneWorldQuats)) delete boneWorldQuats[k];
  for (const k of Object.keys(boneAnglesCurrent)) delete boneAnglesCurrent[k];
  for (const k of Object.keys(boneAnglesGoal)) delete boneAnglesGoal[k];
  if (sceneContext.touchSpringCollider) {
    sceneContext.touchSpringCollider.position.set(0, 10, 0);
  }
}

/**
 * CPU vertex sculptor fallback for third-party avatars lacking native GPU body morph targets.
 */
export function applyProceduralBodySculpt() {
  const bust = morphTargetsCurrent['Body_Bust_Size'] || 0.0;
  const waist = morphTargetsCurrent['Body_Waist_Slim'] || 0.0;
  const hip = morphTargetsCurrent['Body_Hip_Width'] || 0.0;
  const thigh = morphTargetsCurrent['Body_Thigh_Full'] || 0.0;

  if (bust <= 1e-4 && waist <= 1e-4 && hip <= 1e-4 && thigh <= 1e-4) {
    for (const item of sculptableBodyMeshes) {
      const posAttr = item.mesh.geometry.attributes.position;
      posAttr.array.set(item.basePositions);
      posAttr.needsUpdate = true;
    }
    return;
  }

  for (const item of sculptableBodyMeshes) {
    const posAttr = item.mesh.geometry.attributes.position;
    const base = item.basePositions;
    const arr = posAttr.array;
    const count = posAttr.count;

    for (let i = 0; i < count; i++) {
      const i3 = i * 3;
      let x = base[i3];
      let y = base[i3 + 1];
      let z = base[i3 + 2];

      if (!(y > 1.12 && Math.abs(x) > 0.19)) {
        if (bust > 1e-4 && y >= 1.08 && y <= 1.30 && z > 0.015 && Math.abs(x) < 0.15) {
          const wy = Math.exp(-0.5 * Math.pow((y - 1.195) / 0.048, 2));
          const wx = Math.exp(-0.5 * Math.pow((Math.abs(x) - 0.052) / 0.042, 2));
          const w = wy * wx * bust;
          z += 0.028 * w;
          x *= 1.0 + 0.08 * w;
          y -= 0.003 * w;
        }

        if (waist > 1e-4 && y >= 0.94 && y <= 1.15 && Math.abs(x) < 0.18) {
          const wy = Math.exp(-0.5 * Math.pow((y - 1.045) / 0.052, 2));
          const factor = 1.0 - 0.18 * wy * waist;
          x *= factor;
          z *= 1.0 - 0.12 * wy * waist;
        }

        if (hip > 1e-4 && y >= 0.70 && y <= 1.02 && Math.abs(x) < 0.35) {
          const wy = Math.exp(-0.5 * Math.pow((y - 0.88) / 0.085, 2));
          x *= 1.0 + 0.16 * wy * hip;
          z *= 1.0 + 0.10 * wy * hip;
        }

        if (thigh > 1e-4 && y >= 0.48 && y <= 0.88 && Math.abs(x) < 0.32) {
          const wy = Math.exp(-0.5 * Math.pow((y - 0.68) / 0.095, 2));
          const s = 1.0 + 0.14 * wy * thigh;
          x *= s;
          z *= s;
        }
      }

      arr[i3] = x;
      arr[i3 + 1] = y;
      arr[i3 + 2] = z;
    }
    posAttr.needsUpdate = true;
  }
}

/**
 * Checks whether any mounted mesh contains native GPU body proportion morph targets.
 * @returns {boolean}
 */
export function hasNativeBodyMorphTargets() {
  if (!skinnedMeshes || skinnedMeshes.length === 0) return false;
  for (const item of skinnedMeshes) {
    if (item.morphTargetDictionary) {
      if (
        item.morphTargetDictionary['Body_Bust_Size'] !== undefined ||
        item.morphTargetDictionary['Body_Waist_Slim'] !== undefined ||
        item.morphTargetDictionary['Body_Hip_Width'] !== undefined ||
        item.morphTargetDictionary['Body_Thigh_Full'] !== undefined
      ) {
        return true;
      }
    }
  }
  return false;
}

/**
 * Applies the 4 body proportion sliders using native GPU morph targets or CPU fallback.
 */
export function applyBodyProportions() {
  if (hasNativeBodyMorphTargets()) {
    for (const item of skinnedMeshes) {
      if (item.morphTargetDictionary && item.morphTargetInfluences) {
        for (const name of BODY_MORPHS) {
          const idx = item.morphTargetDictionary[name];
          if (idx !== undefined) {
            item.morphTargetInfluences[idx] = morphTargetsCurrent[name] || 0.0;
          }
        }
      }
    }
    if (viewerState.currentVRM && viewerState.currentVRM.expressionManager) {
      for (const name of BODY_MORPHS) {
        try {
          viewerState.currentVRM.expressionManager.setValue(name, morphTargetsCurrent[name] || 0.0);
        } catch (e) {
          // Expression manager may ignore unregistered morph names
        }
      }
    }
  } else {
    applyProceduralBodySculpt();
  }
}

/**
 * Applies Miyuki-scoped MToon 1.0 (`@pixiv/three-vrm` v3 `*Factor` properties) rim-lighting
 * defaults (with VRM 0.x fallback) onto an avatar MToonMaterial.
 * @param {THREE.Material} m
 * @param {boolean} isShibaMiyuki
 */
export function applyDefaultMToonRimTuning(m, isShibaMiyuki) {
  if (!m || !m.isMToonMaterial) return;
  const rimHex = isShibaMiyuki ? 0x6ee7b7 : 0xf1f5f9;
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
}

/**
 * Mounts a loaded glTF/VRM scene, records bone rest quaternions, MToon outlines, SpringBone colliders, and triggers animations.
 * @param {object} gltf
 * @param {string} displayName
 */
export function setupLoadedGLTF(gltf, displayName) {
  clearCurrentModel();

  const vrm = gltf.userData.vrm || null;
  if (vrm) {
    VRMUtils.rotateVRM0(vrm);
  }
  viewerState.currentGLTF = gltf;
  viewerState.currentVRM = vrm;
  viewerState.currentModelDisplayName = String(displayName || '');
  viewerState.currentModelRoot = vrm ? vrm.scene : gltf.scene;
  viewerState.isShibaMiyukiActive = isShibaMiyukiAvatar(viewerState.currentModelRoot, displayName);
  if (sceneContext.rimLight && !viewerState.isShibaMiyukiActive) {
    sceneContext.rimLight.color.setHex(0xe2ecff);
  }
  if (sceneContext.scene) {
    sceneContext.scene.add(viewerState.currentModelRoot);
  }

  if (vrm && vrm.humanoid) {
    vrm.humanoid.autoUpdateHumanBones = false;
  }

  viewerState.currentModelRoot.updateMatrixWorld(true);

  let totalTriangles = 0;
  let totalBones = 0;
  const morphSet = new Set();

  if (vrm && vrm.humanoid) {
    const humanBones = vrm.humanoid.humanBones;
    for (const [hName, hBone] of Object.entries(humanBones)) {
      if (hBone && hBone.node) {
        boneMap[hName] = hBone.node;
      }
    }
  }

  viewerState.currentModelRoot.traverse((obj) => {
    obj.frustumCulled = false;

    if (obj.isBone || obj.type === 'Bone') {
      totalBones++;
    }

    if (obj.isMesh || obj.isSkinnedMesh) {
      if (obj.geometry && obj.geometry.index) {
        totalTriangles += obj.geometry.index.count / 3;
      } else if (obj.geometry && obj.geometry.attributes.position) {
        totalTriangles += obj.geometry.attributes.position.count / 3;
      }

      skinnedMeshes.push(obj);
      obj.castShadow = true;
      obj.receiveShadow = true;

      const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
      mats.forEach((m) => {
        if (m && m.isMToonMaterial) {
          applyDefaultMToonRimTuning(m, viewerState.isShibaMiyukiActive);
        }
        if (m && m.isMToonMaterial && m.outlineWidthMode && m.outlineWidthMode !== 'none') {
          m.userData.defaultOutlineMode = m.outlineWidthMode;
          mtoonOutlineMaterials.push(m);
        }
      });

      const meshName = (obj.name || '').toLowerCase();
      if (
        obj.geometry &&
        obj.geometry.attributes.position &&
        (meshName.includes('body') || meshName.includes('uniform') || meshName.includes('sheer') || meshName.includes('companion'))
      ) {
        sculptableBodyMeshes.push({
          mesh: obj,
          basePositions: new Float32Array(obj.geometry.attributes.position.array),
        });
      }

      if (obj.morphTargetDictionary && obj.morphTargetInfluences) {
        Object.keys(obj.morphTargetDictionary).forEach((k) => morphSet.add(k));
        for (let i = 0; i < obj.morphTargetInfluences.length; i++) {
          obj.morphTargetInfluences[i] = 0.0;
        }
      }
    }

    if (obj.isBone || obj.type === 'Bone' || (obj.name && !obj.isMesh && !obj.isGroup && obj !== viewerState.currentModelRoot)) {
      const hName = JBIP_TO_HUMANOID[obj.name] || (HUMANOID_BONE_NAMES.has(obj.name) ? obj.name : null);
      if (hName && !boneMap[hName]) {
        boneMap[hName] = obj;
      }
    }
  });

  for (const [bName, boneObj] of Object.entries(boneMap)) {
    boneInitQuats[bName] = boneObj.quaternion.clone();
    boneInitPositions[bName] = boneObj.position.clone();
    const wq = new THREE.Quaternion();
    boneObj.getWorldQuaternion(wq);
    boneWorldQuats[bName] = wq;
    ensureBoneAngleState(bName);
  }

  viewerState.isTPoseBind = true;
  if (boneMap['leftUpperArm'] && boneMap['leftHand']) {
    const pShoulder = new THREE.Vector3();
    const pHand = new THREE.Vector3();
    boneMap['leftUpperArm'].getWorldPosition(pShoulder);
    boneMap['leftHand'].getWorldPosition(pHand);
    viewerState.isTPoseBind = Math.abs(pHand.y - pShoulder.y) < 0.14;
  }

  if (viewerState.isTPoseBind) {
    if (ensureBoneAngleState('leftUpperArm')) {
      boneAnglesCurrent['leftUpperArm'].z = -1.24;
      boneAnglesGoal['leftUpperArm'].z = -1.24;
    }
    if (ensureBoneAngleState('rightUpperArm')) {
      boneAnglesCurrent['rightUpperArm'].z = 1.24;
      boneAnglesGoal['rightUpperArm'].z = 1.24;
    }
  }

  if (typeof window !== 'undefined' && window.CompanionBridge && typeof window.CompanionBridge.setOutline === 'function') {
    window.CompanionBridge.setOutline(viewerState.outlineEnabled);
  }
  detectArkit52FallbackAvailability();
  applyRenderStyleProfile(viewerState.activeRenderStyleMode);
  applyBodyProportions();
  if (vrm && vrm.springBoneManager && vrm.springBoneManager.joints && sceneContext.touchSpringCollider) {
    const touchGroup = { colliders: [sceneContext.touchSpringCollider] };
    for (const joint of vrm.springBoneManager.joints) {
      if (joint && Array.isArray(joint.colliderGroups)) {
        joint.colliderGroups.push(touchGroup);
      }
    }
  }
  if (typeof viewerState.onAvatarLoadedWardrobeFn === 'function') {
    viewerState.onAvatarLoadedWardrobeFn();
  }
  if (typeof viewerState.onAvatarLoadedLookDevFn === 'function') {
    viewerState.onAvatarLoadedLookDevFn();
  }
  if (typeof viewerState.onLumenMirrorRefreshFn === 'function') {
    viewerState.onLumenMirrorRefreshFn();
  }
  loadSkeletalAnimations(vrm || gltf);

  const uniqueBones = new Set(Object.values(boneMap).filter((b) => b && b.isBone));
  const morphNames = Array.from(morphSet);

  notifyAndroid('onModelLoaded', {
    fileName: displayName,
    format: vrm
      ? (vrm.meta && vrm.meta.metaVersion === '0' ? 'VRM 0.x (MToon + SpringBone)' : 'VRM 1.0 (MToon + SpringBone)')
      : 'GLB (PBR + Clearcoat)',
    triangles: Math.round(totalTriangles),
    bones: totalBones || uniqueBones.size,
    shapeKeys: Math.max(morphNames.length, vrm && vrm.expressionManager ? vrm.expressionManager.expressions.length : 0),
  });
}

/**
 * Loads a VRM/GLB model asynchronously with stale-load token cancellation and optional fallback URL.
 * @param {string} url
 * @param {string} displayName
 * @param {string|null} fallbackUrl
 */
export async function loadFromURL(url, displayName = 'shiba_miyuki.vrm', fallbackUrl = null) {
  const token = ++viewerState.activeLoadToken;
  const loader = createGLTFLoader();
  try {
    const gltf = await loader.loadAsync(url);
    if (token !== viewerState.activeLoadToken) {
      VRMUtils.deepDispose(gltf.userData?.vrm?.scene || gltf.scene);
      return;
    }
    setupLoadedGLTF(gltf, displayName);
  } catch (err) {
    if (token !== viewerState.activeLoadToken) return;
    console.warn(`Failed to load ${url}:`, err);
    if (fallbackUrl) {
      try {
        const gltf2 = await loader.loadAsync(fallbackUrl);
        if (token !== viewerState.activeLoadToken) {
          VRMUtils.deepDispose(gltf2.userData?.vrm?.scene || gltf2.scene);
          return;
        }
        setupLoadedGLTF(gltf2, 'shiba_miyuki.glb');
      } catch (err2) {
        if (token !== viewerState.activeLoadToken) return;
        notifyAndroid('onModelError', err2.message || String(err2));
      }
    } else {
      notifyAndroid('onModelError', err.message || String(err));
    }
  }
}

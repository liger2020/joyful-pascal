/**
 * Skeletal animation mixer, retargeting, VRMC_vrm_animation 1.0 dance player, look-at delta solver, and touch/headpat handlers.
 * @module vrmaPlayer
 */
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { VRMLoaderPlugin } from '@pixiv/three-vrm';
import {
  viewerState,
  boneMap,
  boneInitQuats,
  boneInitPositions,
  boneWorldQuats,
  morphTargetsGoal,
  skinnedMeshes,
  animationActions,
  clipFingerCoverage,
  clipHasHipsPosition,
} from './state.js';
import { sceneContext } from './scene.js';
import { EMOTIONS, notifyAndroid } from './expressions.js';
import { applyActivityState } from './rooms.js';

export const MELLOW_REPEAT_CLIPS = new Set([
  'Seated_Idle_Breathe',
  'Seated_Typing_CAD',
  'Seated_Chat_Listen',
  'Desk_HeadRest_ASMR_Loop',
]);

export const MELLOW_ONCE_CLIPS = new Set([
  'Seated_Sip_Tea',
  'Seated_Overhead_Stretch_Yawn',
  'StandUp_Wave_And_Sit',
]);

export const MELLOW_ALL_CLIPS = new Set([...MELLOW_REPEAT_CLIPS, ...MELLOW_ONCE_CLIPS]);

/**
 * Stops active custom `.vrma` dance playback and restores rest pose / activity state.
 * @param {boolean} silent
 */
export function stopVrmaDance(silent) {
  viewerState.vrmaLoadToken++;
  const wasActive = viewerState.isVrmaDanceActive;
  viewerState.isVrmaDanceActive = false;
  if (viewerState.vrmaMixer) {
    if (viewerState.vrmaFinishedListener) {
      viewerState.vrmaMixer.removeEventListener('finished', viewerState.vrmaFinishedListener);
    }
    viewerState.vrmaMixer.stopAllAction();
    if (viewerState.vrmaSceneRoot) {
      viewerState.vrmaMixer.uncacheRoot(viewerState.vrmaSceneRoot);
    }
  }
  viewerState.vrmaMixer = null;
  viewerState.vrmaAction = null;
  viewerState.vrmaFinishedListener = null;
  viewerState.vrmaSceneRoot = null;
  viewerState.vrmaBoneEntries = [];
  viewerState.vrmaExprEntries = [];
  viewerState.vrmaHipsRestNormPos = null;

  const isGroupActive = Boolean(viewerState.groupDance && viewerState.groupDance.isActive);
  const currentVRM = viewerState.currentVRM;
  if (currentVRM && currentVRM.humanoid) {
    currentVRM.humanoid.resetNormalizedPose();
    currentVRM.humanoid.update();
    currentVRM.humanoid.autoUpdateHumanBones = isGroupActive || Boolean(viewerState.isSoloPracticeDanceActive);
  }

  if (boneMap['hips'] && boneInitPositions['hips']) {
    boneMap['hips'].position.copy(boneInitPositions['hips']);
  }
  for (const [bName, initQ] of Object.entries(boneInitQuats)) {
    if (boneMap[bName] && initQ) {
      boneMap[bName].quaternion.copy(initQ);
    }
  }

  EMOTIONS.forEach((em) => {
    morphTargetsGoal[em] = em === viewerState.activeEmotion ? 1.0 : 0.0;
  });

  if (!silent && !isGroupActive && !viewerState.isSoloPracticeDanceActive) {
    if (viewerState.hasExplicitActivity) {
      applyActivityState(viewerState.currentActivity);
    } else {
      morphTargetsGoal['Sit_Chair_Drape'] = 0.0;
      morphTargetsGoal['Lean_Desk_Drape'] = 0.0;
      if (animationActions['Idle']) {
        fadeToAction('Idle', 0.25);
      }
    }
  }

  if (!silent && wasActive) {
    notifyAndroid('onVrmaDanceStateChanged', JSON.stringify({ playing: false, name: '' }));
  }
}

/**
 * Clamps and updates the `.vrma` playback speed multiplier [0.25 .. 2.0].
 * @param {number} speedScale
 */
export function setVrmaDanceSpeed(speedScale) {
  const n = Number(speedScale);
  viewerState.vrmaDanceSpeed = Number.isFinite(n) ? THREE.MathUtils.clamp(n, 0.25, 2.0) : 1.0;
}

/**
 * Loads and starts a self-contained VRMC_vrm_animation 1.0 dance clip.
 * @param {string} url
 * @param {string} displayName
 * @param {boolean} loop
 */
export async function loadVrmaDance(url, displayName, loop = true) {
  const currentVRM = viewerState.currentVRM;
  if (!url || !currentVRM || !currentVRM.humanoid) {
    notifyAndroid('onVrmaDanceError', 'No VRM avatar loaded for .vrma playback.');
    return;
  }

  const token = ++viewerState.vrmaLoadToken;
  stopVrmaDance(true);
  viewerState.vrmaLoadToken = token;

  try {
    const loader = new GLTFLoader();
    loader.register((parser) => new VRMLoaderPlugin(parser));
    const gltf = await loader.loadAsync(url);
    if (token !== viewerState.vrmaLoadToken || !viewerState.currentVRM || !viewerState.currentVRM.humanoid) return;

    const vrmaExt = gltf.parser?.json?.extensions?.VRMC_vrm_animation;
    const clips = gltf.animations || [];
    if (!vrmaExt || !vrmaExt.humanoid || !vrmaExt.humanoid.humanBones || clips.length === 0) {
      notifyAndroid('onVrmaDanceError', 'Invalid VRMA file: missing VRMC_vrm_animation data.');
      return;
    }

    gltf.scene.updateMatrixWorld(true);
    currentVRM.humanoid.resetNormalizedPose();
    const vrmHipsNorm = currentVRM.humanoid.getNormalizedBoneNode('hips');
    const hipsWorldTmp = new THREE.Vector3();
    if (vrmHipsNorm) {
      viewerState.vrmaHipsRestNormPos = vrmHipsNorm.position.clone();
      vrmHipsNorm.getWorldPosition(hipsWorldTmp);
      viewerState.vrmaHipsNormHeight = Math.max(0.25, Math.abs(hipsWorldTmp.y) > 0.05 ? hipsWorldTmp.y : 0.85);
    } else {
      viewerState.vrmaHipsRestNormPos = new THREE.Vector3(0, 0.85, 0);
      viewerState.vrmaHipsNormHeight = 0.85;
    }

    const clip = clips[0];
    const trackNames = new Set(clip.tracks.map((tr) => tr.name));
    const boneEntries = [];
    const humanBonesDef = vrmaExt.humanoid.humanBones;
    for (const [humanBone, info] of Object.entries(humanBonesDef)) {
      if (!info || info.node === undefined || info.node === null) continue;
      const node = await gltf.parser.getDependency('node', info.node);
      if (token !== viewerState.vrmaLoadToken) return;
      if (!node) continue;

      const restLocal = node.quaternion.clone();
      const parentRestWorld = new THREE.Quaternion();
      if (node.parent) {
        node.parent.getWorldQuaternion(parentRestWorld);
      }
      const hipsWorldPos = new THREE.Vector3();
      node.getWorldPosition(hipsWorldPos);
      const sanitizedNodeName = THREE.PropertyBinding && typeof THREE.PropertyBinding.sanitizeNodeName === 'function'
        ? THREE.PropertyBinding.sanitizeNodeName(node.name || '')
        : (node.name || '');
      boneEntries.push({
        humanBone,
        node,
        restLocal,
        invRestLocal: restLocal.clone().invert(),
        parentRestWorld,
        invParentRestWorld: parentRestWorld.clone().invert(),
        hipsRestPos: node.position.clone(),
        hipsRestY: Math.max(0.2, Math.abs(hipsWorldPos.y) > 0.05 ? hipsWorldPos.y : 0.9),
        hasPositionTrack:
          trackNames.has(`${node.name}.position`) ||
          trackNames.has(`${sanitizedNodeName}.position`) ||
          trackNames.has(`${node.uuid}.position`),
      });
    }

    const exprEntries = [];
    const presetDefs = vrmaExt.expressions?.preset || {};
    for (const [exprName, exprInfo] of Object.entries(presetDefs)) {
      if (!exprInfo || exprInfo.node === undefined || exprInfo.node === null) continue;
      const exprNode = await gltf.parser.getDependency('node', exprInfo.node);
      if (token !== viewerState.vrmaLoadToken) return;
      if (exprNode) {
        exprEntries.push({ name: exprName, node: exprNode });
      }
    }

    viewerState.vrmaSceneRoot = gltf.scene;
    viewerState.vrmaBoneEntries = boneEntries;
    viewerState.vrmaExprEntries = exprEntries;
    viewerState.vrmaMixer = new THREE.AnimationMixer(gltf.scene);
    viewerState.vrmaAction = viewerState.vrmaMixer.clipAction(clip);
    const isLoop = loop !== false;
    viewerState.vrmaAction.setLoop(isLoop ? THREE.LoopRepeat : THREE.LoopOnce, isLoop ? Infinity : 1);
    viewerState.vrmaAction.clampWhenFinished = !isLoop;
    const activeMixer = viewerState.vrmaMixer;
    const activeAction = viewerState.vrmaAction;
    const onVrmaFinished = (e) => {
      if (viewerState.vrmaMixer !== activeMixer) return;
      if (e && e.action && e.action !== activeAction) return;
      stopVrmaDance(false);
    };
    viewerState.vrmaFinishedListener = onVrmaFinished;
    viewerState.vrmaMixer.addEventListener('finished', onVrmaFinished);
    viewerState.vrmaAction.play();

    morphTargetsGoal['Sit_Chair_Drape'] = 0.0;
    morphTargetsGoal['Lean_Desk_Drape'] = 0.0;
    if (typeof viewerState.cancelArWalkFn === 'function') {
      viewerState.cancelArWalkFn(true);
    }
    viewerState.isSoloPracticeDanceActive = false;
    viewerState.soloPracticeElapsedSec = 0;
    currentVRM.humanoid.autoUpdateHumanBones = true;
    viewerState.isVrmaDanceActive = true;
    notifyAndroid('onVrmaDanceStateChanged', JSON.stringify({
      playing: true,
      name: String(displayName || 'Custom Dance'),
    }));
  } catch (err) {
    if (token === viewerState.vrmaLoadToken) {
      stopVrmaDance(true);
      notifyAndroid('onVrmaDanceError', String(err?.message || err || 'Failed loading VRMA'));
    }
  }
}

/**
 * Retargets a glTF AnimationClip to VRM humanoid or raw J_Bip_* nodes, skipping scale/secondary tracks.
 * @param {THREE.AnimationClip} clip
 * @param {object|null} vrm
 * @param {Record<string, THREE.Object3D>} boneMapRef
 * @returns {THREE.AnimationClip}
 */
export function retargetClipToVRM(clip, vrm, boneMapRef) {
  const newTracks = [];
  for (const track of clip.tracks) {
    const parts = track.name.split('.');
    const targetBoneName = parts[0];
    const prop = parts.slice(1).join('.');

    if (prop === 'scale' || /^J_Sec_/i.test(targetBoneName)) {
      continue;
    }

    const targetNode = boneMapRef[targetBoneName] ||
      (vrm && vrm.humanoid && vrm.humanoid.getNormalizedBoneNode(targetBoneName)) ||
      (vrm && vrm.humanoid && vrm.humanoid.getRawBoneNode(targetBoneName)) ||
      (viewerState.currentModelRoot && viewerState.currentModelRoot.getObjectByName(targetBoneName));

    if (targetNode) {
      const clonedTrack = track.clone();
      clonedTrack.name = `${targetNode.name}.${prop}`;
      newTracks.push(clonedTrack);
    } else {
      newTracks.push(track);
    }
  }
  return new THREE.AnimationClip(clip.name, clip.duration, newTracks);
}

/**
 * Crossfades the skeletal AnimationMixer to the requested action clip.
 * @param {string} name
 * @param {number} duration
 */
export function fadeToAction(name, duration = 0.25) {
  if (!animationActions[name]) {
    console.warn(`[Animation] Action "${name}" not found in animation mixer.`);
    return;
  }
  const nextAction = animationActions[name];
  if (viewerState.currentAction === nextAction && nextAction.isRunning()) return;

  if (!clipHasHipsPosition[name] && boneMap['hips'] && boneInitPositions['hips']) {
    boneMap['hips'].position.copy(boneInitPositions['hips']);
  }

  if (viewerState.currentAction && viewerState.currentAction !== nextAction) {
    viewerState.currentAction.fadeOut(duration);
  }

  nextAction
    .reset()
    .setEffectiveTimeScale(1.0)
    .setEffectiveWeight(1.0)
    .fadeIn(duration)
    .play();

  viewerState.currentAction = nextAction;
  viewerState.currentActionName = name;
}

/**
 * Registers animation clips from a loaded glTF into the mixer and records finger/hips coverage.
 * @param {object} animGltf
 * @param {THREE.AnimationMixer} mixer
 * @param {string} sourceUrl
 */
export function registerAnimationClips(animGltf, mixer, sourceUrl) {
  if (!animGltf || !animGltf.animations || animGltf.animations.length === 0) return;
  console.log(`[Animation] Loaded ${animGltf.animations.length} animation clips from ${sourceUrl}`);
  for (const clip of animGltf.animations) {
    const retargeted = retargetClipToVRM(clip, viewerState.currentVRM, boneMap);
    let hasLeftFingers = false;
    let hasRightFingers = false;
    let hasHipsPos = false;
    for (const track of retargeted.tracks) {
      const tn = track.name || '';
      if (/^(hips|J_Bip_C_Hips)\.position$/i.test(tn)) {
        hasHipsPos = true;
      }
      const isFinger = /Thumb|Index|Middle|Ring|Little/i.test(tn);
      if (!isFinger) continue;
      if (/left|_L_/i.test(tn)) hasLeftFingers = true;
      if (/right|_R_/i.test(tn)) hasRightFingers = true;
    }
    clipFingerCoverage[clip.name] = { left: hasLeftFingers, right: hasRightFingers };
    clipHasHipsPosition[clip.name] = hasHipsPos;
    const action = mixer.clipAction(retargeted);
    if (
      clip.name === 'Idle' ||
      clip.name === 'Wave' ||
      clip.name === 'Peace' ||
      clip.name === 'Think' ||
      MELLOW_REPEAT_CLIPS.has(clip.name)
    ) {
      action.setLoop(THREE.LoopRepeat);
    } else {
      action.setLoop(THREE.LoopOnce);
      action.clampWhenFinished = true;
    }
    animationActions[clip.name] = action;
  }
}

/**
 * Loads base and Mellow skeletal animation bundles for the newly mounted VRM/GLB model.
 * @param {object} vrmOrGltf
 */
export async function loadSkeletalAnimations(vrmOrGltf) {
  const root = (vrmOrGltf && vrmOrGltf.scene) || viewerState.currentModelRoot;
  if (!root) return;

  if (viewerState.animationMixer) {
    viewerState.animationMixer.stopAllAction();
  }
  const mixer = new THREE.AnimationMixer(root);
  viewerState.animationMixer = mixer;

  mixer.addEventListener('finished', (e) => {
    const currentAction = viewerState.currentAction;
    if (e && e.action && e.action !== currentAction) return;
    if (MELLOW_ONCE_CLIPS.has(viewerState.currentActionName)) {
      if (animationActions['Seated_Idle_Breathe']) {
        applyActivityState('SeatedIdle');
      } else if (animationActions['Idle']) {
        fadeToAction('Idle', 0.25);
      }
    } else if (viewerState.currentActionName !== 'Idle' && !MELLOW_ALL_CLIPS.has(viewerState.currentActionName)) {
      if (viewerState.hasExplicitActivity) {
        applyActivityState(viewerState.currentActivity);
      } else if (animationActions['Idle']) {
        fadeToAction('Idle', 0.25);
      }
    }
  });

  const animLoader = new GLTFLoader();
  const animUrl = 'https://appassets.androidplatform.net/assets/models/miyuki_animations.glb';
  const mellowUrl = 'https://appassets.androidplatform.net/assets/models/miyuki_mellow_animations.glb';

  const loadBase = animLoader.loadAsync(animUrl).then((animGltf) => {
    if (root !== viewerState.currentModelRoot || viewerState.animationMixer !== mixer) return;
    registerAnimationClips(animGltf, mixer, animUrl);
    if (!viewerState.hasExplicitActivity && !viewerState.currentAction && animationActions['Idle']) {
      fadeToAction('Idle', 0.25);
    }
  }).catch((err) => {
    console.warn('[Animation] Failed to load miyuki_animations.glb, using procedural fallback:', err);
  });

  const loadMellow = animLoader.loadAsync(mellowUrl).then((mellowGltf) => {
    if (root !== viewerState.currentModelRoot || viewerState.animationMixer !== mixer) return;
    registerAnimationClips(mellowGltf, mixer, mellowUrl);
    if (viewerState.hasExplicitActivity) {
      applyActivityState(viewerState.currentActivity);
    }
  }).catch((err) => {
    console.warn('[Animation] Failed to load miyuki_mellow_animations.glb:', err);
  });

  await Promise.allSettled([loadBase, loadMellow]);
}

// Pointer / Touch / Headpat Interaction
let isPointerDragging = false;
let isPointerDown = false;
let pointerDownHitAvatar = false;
let isHeadpatDragging = false;
let isToyDragging = false;
let hadMultiTouch = false;
const activePointerIds = new Set();
let headpatStrokeTime = 0;
let lastHeadpatDispatchTime = 0;
let lastPointerMoveTime = 0;
let lastPointerPos = null;
let pointerDownPos = null;
let pointerDownTime = 0;

const raycaster = new THREE.Raycaster();
const pointerNDC = new THREE.Vector2();

function spawnTouchRipple(clientX, clientY) {
  if (typeof document === 'undefined' || !document.body) return;
  const ripple = document.createElement('div');
  ripple.className = 'touch-ripple';
  ripple.style.left = `${clientX}px`;
  ripple.style.top = `${clientY}px`;
  document.body.appendChild(ripple);
  setTimeout(() => ripple.remove(), 600);
}

function updateTouchSpringCollider(clientX, clientY, active) {
  const { touchSpringCollider, renderer, camera } = sceneContext;
  if (!touchSpringCollider || !renderer || !camera) return null;
  if (!active || !viewerState.currentModelRoot || skinnedMeshes.length === 0) {
    touchSpringCollider.position.set(0, 10, 0);
    touchSpringCollider.updateMatrixWorld(true);
    return null;
  }
  const rect = renderer.domElement.getBoundingClientRect();
  pointerNDC.x = ((clientX - rect.left) / rect.width) * 2 - 1;
  pointerNDC.y = -((clientY - rect.top) / rect.height) * 2 + 1;
  raycaster.setFromCamera(pointerNDC, camera);
  const hits = raycaster.intersectObjects(skinnedMeshes, true);
  if (hits.length > 0) {
    touchSpringCollider.position.copy(hits[0].point);
    touchSpringCollider.updateMatrixWorld(true);
    return hits[0];
  }
  touchSpringCollider.position.set(0, 10, 0);
  touchSpringCollider.updateMatrixWorld(true);
  return null;
}

/**
 * Attaches pointer/touch/headpat listeners to the renderer canvas element.
 * @param {THREE.WebGLRenderer} renderer
 */
export function attachPointerListeners(renderer) {
  if (!renderer || !renderer.domElement) return;
  const { controls, camera } = sceneContext;

  renderer.domElement.addEventListener('pointerdown', (e) => {
    if (viewerState.isPoseFrozen) return;
    activePointerIds.add(e.pointerId);
    if (activePointerIds.size > 1) {
      hadMultiTouch = true;
      if (isToyDragging && typeof viewerState.onInteractivePointerUpFn === 'function') {
        viewerState.onInteractivePointerUpFn();
      }
      isToyDragging = false;
      isHeadpatDragging = false;
      if (controls) controls.enabled = true;
      return;
    }
    hadMultiTouch = false;
    isPointerDown = true;
    isPointerDragging = false;
    isHeadpatDragging = false;
    isToyDragging = false;
    pointerDownHitAvatar = false;
    headpatStrokeTime = 0;
    viewerState.headpatVelocity = 0;
    pointerDownPos = { x: e.clientX, y: e.clientY };
    lastPointerPos = { x: e.clientX, y: e.clientY };
    pointerDownTime = performance.now();
    lastPointerMoveTime = pointerDownTime;

    const rect = renderer.domElement.getBoundingClientRect();
    const ndcX = ((e.clientX - rect.left) / Math.max(1, rect.width)) * 2 - 1;
    const ndcY = -((e.clientY - rect.top) / Math.max(1, rect.height)) * 2 + 1;

    if (typeof viewerState.onInteractivePointerDownFn === 'function' && viewerState.onInteractivePointerDownFn(ndcX, ndcY)) {
      isToyDragging = true;
      if (controls) controls.enabled = false;
      return;
    }

    const hit = updateTouchSpringCollider(e.clientX, e.clientY, true);
    if (hit) {
      pointerDownHitAvatar = true;
      if (hit.point.y >= 1.38) {
        isHeadpatDragging = true;
        if (controls) controls.enabled = false;
      }
    }
  });

  renderer.domElement.addEventListener('pointermove', (e) => {
    if (viewerState.isPoseFrozen) return;
    if (hadMultiTouch || activePointerIds.size > 1) return;
    if (!isPointerDown) {
      if (e.pointerType === 'mouse' && viewerState.currentModelRoot && skinnedMeshes.length > 0) {
        updateTouchSpringCollider(e.clientX, e.clientY, true);
      }
      return;
    }
    if (!pointerDownPos) return;

    if (isToyDragging) {
      if (controls) controls.enabled = false;
      const rect = renderer.domElement.getBoundingClientRect();
      const ndcX = ((e.clientX - rect.left) / Math.max(1, rect.width)) * 2 - 1;
      const ndcY = -((e.clientY - rect.top) / Math.max(1, rect.height)) * 2 + 1;
      if (typeof viewerState.onInteractivePointerMoveFn === 'function') {
        viewerState.onInteractivePointerMoveFn(ndcX, ndcY);
      }
      isPointerDragging = true;
      return;
    }

    const dx = e.clientX - pointerDownPos.x;
    const dy = e.clientY - pointerDownPos.y;
    const dist = Math.hypot(dx, dy);
    const now = performance.now();
    const moveDt = Math.max(0.001, (now - lastPointerMoveTime) * 0.001);
    if (lastPointerPos) {
      const stepDist = Math.hypot(e.clientX - lastPointerPos.x, e.clientY - lastPointerPos.y);
      viewerState.headpatVelocity = THREE.MathUtils.clamp(stepDist / (moveDt * 600), 0.0, 1.5);
    }
    lastPointerPos = { x: e.clientX, y: e.clientY };
    lastPointerMoveTime = now;

    if (isHeadpatDragging) {
      if (controls) controls.enabled = false;
      if (dist > 8) {
        isPointerDragging = true;
      }
      updateTouchSpringCollider(e.clientX, e.clientY, true);
      viewerState.headPatTimer = Math.max(viewerState.headPatTimer, 0.9);
      if (dist > 6) {
        headpatStrokeTime += moveDt;
      }
      if (headpatStrokeTime >= 0.48 && (now - lastHeadpatDispatchTime) >= 2400) {
        lastHeadpatDispatchTime = now;
        headpatStrokeTime = 0;
        spawnTouchRipple(e.clientX, e.clientY);
        window.CompanionBridge?.setGesture('Headpat_React', 2.0);
        notifyAndroid('onAvatarTouched', 'headpat');
      }
      return;
    }

    if (pointerDownHitAvatar && dist > 8) {
      isPointerDragging = true;
      if (controls) controls.enabled = false;
      const rect = renderer.domElement.getBoundingClientRect();
      const normX = ((e.clientX - rect.left) / rect.width) * 2 - 1;
      const normY = -(((e.clientY - rect.top) / rect.height) * 2 - 1);
      window.CompanionBridge?.setLookAtTarget(normX, normY, true);
    }
  });

  const handlePointerEnd = (e) => {
    activePointerIds.delete(e.pointerId);
    const wasMultiTouch = hadMultiTouch || activePointerIds.size > 0;
    if (activePointerIds.size === 0) {
      hadMultiTouch = false;
    }
    if (viewerState.isPoseFrozen) {
      isPointerDown = false;
      isPointerDragging = false;
      isHeadpatDragging = false;
      isToyDragging = false;
      pointerDownHitAvatar = false;
      pointerDownPos = null;
      if (controls) controls.enabled = true;
      return;
    }
    if (!isPointerDown) return;
    isPointerDown = false;
    if (controls) controls.enabled = true;
    const wasHeadpatDragging = isHeadpatDragging;
    const wasToyDragging = isToyDragging;
    isHeadpatDragging = false;
    isToyDragging = false;
    pointerDownHitAvatar = false;
    viewerState.headpatVelocity = 0;
    lastPointerPos = null;
    updateTouchSpringCollider(0, 0, false);

    if (wasToyDragging) {
      if (typeof viewerState.onInteractivePointerUpFn === 'function') {
        viewerState.onInteractivePointerUpFn();
      }
      isPointerDragging = false;
      pointerDownPos = null;
      return;
    }

    if (e && e.type === 'pointercancel') {
      isPointerDragging = false;
      pointerDownPos = null;
      return;
    }

    if (isPointerDragging) {
      isPointerDragging = false;
      if (!wasHeadpatDragging) {
        window.CompanionBridge?.setLookAtTarget(0, 0, false);
      }
      pointerDownPos = null;
      return;
    }

    if (!pointerDownPos || !viewerState.currentModelRoot || skinnedMeshes.length === 0) {
      pointerDownPos = null;
      return;
    }

    const dx = e.clientX - pointerDownPos.x;
    const dy = e.clientY - pointerDownPos.y;
    const dist = Math.hypot(dx, dy);
    const elapsed = performance.now() - pointerDownTime;
    pointerDownPos = null;

    if (wasMultiTouch || dist > 14 || elapsed > 360) return;

    const rect = renderer.domElement.getBoundingClientRect();
    pointerNDC.x = ((e.clientX - rect.left) / Math.max(1, rect.width)) * 2 - 1;
    pointerNDC.y = -((e.clientY - rect.top) / Math.max(1, rect.height)) * 2 + 1;

    raycaster.setFromCamera(pointerNDC, camera);
    const hits = raycaster.intersectObjects(skinnedMeshes, true);
    if (hits.length === 0) {
      // Empty AR desk space tap -> disambiguated y=0 tap-to-walk (<12px drag & <220ms)
      if (viewerState.isArPassthrough && typeof viewerState.onArGroundTapFn === 'function') {
        if (viewerState.onArGroundTapFn(pointerNDC.x, pointerNDC.y, dist, elapsed, wasMultiTouch)) {
          spawnTouchRipple(e.clientX, e.clientY);
        }
      } else if (!viewerState.isArPassthrough && typeof viewerState.onDeskMemorySlotTapFn === 'function') {
        if (viewerState.onDeskMemorySlotTapFn(pointerNDC.x, pointerNDC.y)) {
          spawnTouchRipple(e.clientX, e.clientY);
        }
      }
      return;
    }

    spawnTouchRipple(e.clientX, e.clientY);
    const hitPoint = hits[0].point;
    const hitY = hitPoint.y;

    if (typeof viewerState.onInteractiveTouchHitFn === 'function') {
      const zone = viewerState.onInteractiveTouchHitFn(hitPoint);
      if (zone === 'headpat' || hitY >= 1.50) {
        viewerState.headPatTimer = Math.max(viewerState.headPatTimer, 2.4);
        window.CompanionBridge?.setGesture('Headpat_React', 2.0);
      }
      return;
    }

    if (hitY >= 1.50) {
      viewerState.headPatTimer = 2.4;
      window.CompanionBridge?.setGesture('Headpat_React', 2.0);
      notifyAndroid('onAvatarTouched', 'headpat');
    } else if (hitY >= 1.36) {
      notifyAndroid('onAvatarTouched', 'face_poke');
    } else if (hitY >= 1.02) {
      notifyAndroid('onAvatarTouched', 'shoulder_tap');
    } else {
      notifyAndroid('onAvatarTouched', 'outfit_tap');
    }
  };

  renderer.domElement.addEventListener('pointerup', handlePointerEnd);
  renderer.domElement.addEventListener('pointercancel', handlePointerEnd);
}

const _vX = new THREE.Vector3(1, 0, 0);
const _vY = new THREE.Vector3(0, 1, 0);
const _vZ = new THREE.Vector3(0, 0, 1);
const _qDelta = new THREE.Quaternion();
const _qAxis = new THREE.Quaternion();
const _vAxisTemp = new THREE.Vector3();
const _qInvWorld = new THREE.Quaternion();
const _qParentWorld = new THREE.Quaternion();
const _qInvParentWorld = new THREE.Quaternion();
const _qRootWorld = new THREE.Quaternion();
const _qInvRootWorld = new THREE.Quaternion();
const _qWorldDelta = new THREE.Quaternion();
const _eulerChar = new THREE.Euler(0, 0, 0, 'XYZ');

// Per-frame post-mixer bone override baselines so Three.js PropertyMixer constant-track caching
// and leg-less Idle clips NEVER accumulate deltas or leave arms/legs stuck across transitions.
// Flat parallel pooled arrays eliminate per-frame Quaternion/Vector3 AND Map-iterator tuple allocations.
const _postMixerQuatBones = [];
const _postMixerQuatVals = [];
let _postMixerQuatCount = 0;
const _postMixerPosBones = [];
const _postMixerPosVals = [];
let _postMixerPosCount = 0;

/**
 * Records a bone's pre-override quaternion (and optional position) once per frame before procedural
 * interactive layers (AR walk, 2-bone IK, props, tilt/shake) mutate it.
 * @param {THREE.Object3D} bone
 * @param {boolean} [includePosition=false]
 */
export function recordPostMixerBoneBaseline(bone, includePosition = false) {
  if (!bone || !bone.quaternion) return;
  let foundQ = false;
  for (let i = 0; i < _postMixerQuatCount; i++) {
    if (_postMixerQuatBones[i] === bone) {
      foundQ = true;
      break;
    }
  }
  if (!foundQ) {
    let slotQ = _postMixerQuatVals[_postMixerQuatCount];
    if (!slotQ) {
      slotQ = new THREE.Quaternion();
      _postMixerQuatVals[_postMixerQuatCount] = slotQ;
    }
    _postMixerQuatBones[_postMixerQuatCount] = bone;
    slotQ.copy(bone.quaternion);
    _postMixerQuatCount++;
  }
  if (includePosition && bone.position) {
    let foundP = false;
    for (let i = 0; i < _postMixerPosCount; i++) {
      if (_postMixerPosBones[i] === bone) {
        foundP = true;
        break;
      }
    }
    if (!foundP) {
      let slotP = _postMixerPosVals[_postMixerPosCount];
      if (!slotP) {
        slotP = new THREE.Vector3();
        _postMixerPosVals[_postMixerPosCount] = slotP;
      }
      _postMixerPosBones[_postMixerPosCount] = bone;
      slotP.copy(bone.position);
      _postMixerPosCount++;
    }
  }
}

/**
 * Drops tracked baselines for specific bones (used when intentionally resetting lower-body pose
 * from a seated clip to standing rest pose).
 * @param {THREE.Object3D} bone
 */
export function forgetPostMixerBoneBaseline(bone) {
  if (!bone) return;
  for (let i = 0; i < _postMixerQuatCount; i++) {
    if (_postMixerQuatBones[i] === bone) {
      const last = _postMixerQuatCount - 1;
      if (i !== last) {
        _postMixerQuatBones[i] = _postMixerQuatBones[last];
        _postMixerQuatVals[i].copy(_postMixerQuatVals[last]);
      }
      _postMixerQuatBones[last] = null;
      _postMixerQuatCount = last;
      break;
    }
  }
  for (let i = 0; i < _postMixerPosCount; i++) {
    if (_postMixerPosBones[i] === bone) {
      const last = _postMixerPosCount - 1;
      if (i !== last) {
        _postMixerPosBones[i] = _postMixerPosBones[last];
        _postMixerPosVals[i].copy(_postMixerPosVals[last]);
      }
      _postMixerPosBones[last] = null;
      _postMixerPosCount = last;
      break;
    }
  }
}

/**
 * Restores all bones touched by post-mixer interactive layers back to their clean pre-override
 * mixer baseline at the start of the next non-frozen animation tick.
 */
export function restorePostMixerBoneOverrides() {
  for (let i = 0; i < _postMixerQuatCount; i++) {
    const bone = _postMixerQuatBones[i];
    if (bone && bone.quaternion) {
      bone.quaternion.copy(_postMixerQuatVals[i]);
    }
    _postMixerQuatBones[i] = null;
  }
  _postMixerQuatCount = 0;
  for (let i = 0; i < _postMixerPosCount; i++) {
    const bone = _postMixerPosBones[i];
    if (bone && bone.position) {
      bone.position.copy(_postMixerPosVals[i]);
    }
    _postMixerPosBones[i] = null;
  }
  _postMixerPosCount = 0;
}

/**
 * Clears any saved post-mixer bone baselines without mutating bones (called on model unload).
 */
export function clearPostMixerBoneOverrides() {
  for (let i = 0; i < _postMixerQuatCount; i++) _postMixerQuatBones[i] = null;
  _postMixerQuatCount = 0;
  for (let i = 0; i < _postMixerPosCount; i++) _postMixerPosBones[i] = null;
  _postMixerPosCount = 0;
}

/**
 * Applies character-world yaw/pitch look-at deltas in bone-local coordinate space.
 * @param {string} boneName
 * @param {number} yaw
 * @param {number} pitch
 */
export function applyLookAtRotationDelta(boneName, yaw, pitch) {
  const bone = boneMap[boneName];
  if (!bone) return;
  const worldQ = boneWorldQuats[boneName];
  _qDelta.identity();

  if (worldQ) {
    _qInvWorld.copy(worldQ).invert();
    if (Math.abs(pitch) > 1e-5) {
      _vAxisTemp.copy(_vX).applyQuaternion(_qInvWorld).normalize();
      _qAxis.setFromAxisAngle(_vAxisTemp, -pitch);
      _qDelta.multiply(_qAxis);
    }
    if (Math.abs(yaw) > 1e-5) {
      _vAxisTemp.copy(_vY).applyQuaternion(_qInvWorld).normalize();
      _qAxis.setFromAxisAngle(_vAxisTemp, yaw);
      _qDelta.multiply(_qAxis);
    }
  } else {
    if (Math.abs(pitch) > 1e-5) {
      _qAxis.setFromAxisAngle(_vX, -pitch);
      _qDelta.multiply(_qAxis);
    }
    if (Math.abs(yaw) > 1e-5) {
      _qAxis.setFromAxisAngle(_vY, yaw);
      _qDelta.multiply(_qAxis);
    }
  }
  bone.quaternion.multiply(_qDelta);
}

/**
 * Applies additive world-aligned Euler deltas onto a bone's current animation quaternion.
 * @param {string} boneName
 * @param {number} rx
 * @param {number} ry
 * @param {number} rz
 */
export function applyAdditiveWorldDelta(boneName, rx, ry, rz) {
  const bone = boneMap[boneName];
  const worldQ = boneWorldQuats[boneName];
  if (!bone || !worldQ) return;
  _qDelta.identity();
  _qInvWorld.copy(worldQ).invert();
  if (Math.abs(rx) > 1e-5) {
    _vAxisTemp.copy(_vX).applyQuaternion(_qInvWorld).normalize();
    _qAxis.setFromAxisAngle(_vAxisTemp, rx);
    _qDelta.multiply(_qAxis);
  }
  if (Math.abs(ry) > 1e-5) {
    _vAxisTemp.copy(_vY).applyQuaternion(_qInvWorld).normalize();
    _qAxis.setFromAxisAngle(_vAxisTemp, ry);
    _qDelta.multiply(_qAxis);
  }
  if (Math.abs(rz) > 1e-5) {
    _vAxisTemp.copy(_vZ).applyQuaternion(_qInvWorld).normalize();
    _qAxis.setFromAxisAngle(_vAxisTemp, rz);
    _qDelta.multiply(_qAxis);
  }
  bone.quaternion.multiply(_qDelta);
}

/**
 * Applies a rotation delta specified in character-root space (`+Z` forward, `+Y` up, `+X` avatar left)
 * directly in the bone's live parent frame (pre-multiplying `q_local` so animated bones rotate around
 * true character axes regardless of T-pose/A-pose bind orientation or AR walk yaw).
 * @param {string} boneName
 * @param {number} rx
 * @param {number} ry
 * @param {number} rz
 */
export function applyCharacterWorldDelta(boneName, rx, ry, rz) {
  const bone = boneMap[boneName];
  if (!bone) return;
  if (Math.abs(rx) <= 1e-5 && Math.abs(ry) <= 1e-5 && Math.abs(rz) <= 1e-5) return;

  recordPostMixerBoneBaseline(bone);
  _eulerChar.set(rx, ry, rz, 'XYZ');
  _qDelta.setFromEuler(_eulerChar);

  const root = viewerState.currentModelRoot;
  if (root && typeof root.getWorldQuaternion === 'function') {
    root.getWorldQuaternion(_qRootWorld);
    _qInvRootWorld.copy(_qRootWorld).invert();
    _qWorldDelta.copy(_qRootWorld).multiply(_qDelta).multiply(_qInvRootWorld);
  } else {
    _qWorldDelta.copy(_qDelta);
  }

  if (bone.parent && typeof bone.parent.getWorldQuaternion === 'function') {
    bone.parent.updateWorldMatrix(true, false);
    bone.parent.getWorldQuaternion(_qParentWorld);
    _qInvParentWorld.copy(_qParentWorld).invert();
    _qAxis.copy(_qInvParentWorld).multiply(_qWorldDelta).multiply(_qParentWorld);
    bone.quaternion.premultiply(_qAxis);
  } else {
    bone.quaternion.premultiply(_qWorldDelta);
  }
}

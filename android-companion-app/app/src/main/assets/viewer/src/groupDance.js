/**
 * Multi-avatar Group Dance squad loader, formation solver, Mirror/CanonWave choreography, and mixed-style arbiter.
 * @module groupDance
 */
import * as THREE from 'three';
import { VRMUtils } from '@pixiv/three-vrm';
import { viewerState, morphTargetsGoal } from './state.js';
import { sceneContext } from './scene.js';
import { createGLTFLoader } from './loader.js';
import { isSharedAnimePolishTexture } from './animePolish.js';
import { applyActivityState } from './rooms.js';
import {
  detectRenderProfile,
  applyRenderStyleProfile,
  applyRenderStyleToModelRoot,
  bakePbrEnvironmentTexture,
} from './pbrStyle.js';

export const GROUP_FORMATIONS = ['Duo', 'Triangle', 'VShape'];
export const GROUP_SYNC_PATTERNS = ['Unison', 'Mirror', 'CanonWave'];
export const DEFAULT_MOBILE_VRM_URL = 'https://appassets.androidplatform.net/assets/models/shiba_miyuki_v2_mobile.vrm';
export const DESK_OCCLUDER_NODE_NAMES = [
  'Room_DeskAndShelves',
  'Room_Chair',
  'Room_Books',
  'Room_CadFrame',
  'Room_CadTerminal',
  'Room_LampBase',
  'Room_DeskLamp',
  'Room_Teacup',
];

export const HUMANOID_MIRROR_MAP = (() => {
  const pairs = [
    ['leftUpperLeg', 'rightUpperLeg'],
    ['leftLowerLeg', 'rightLowerLeg'],
    ['leftFoot', 'rightFoot'],
    ['leftToes', 'rightToes'],
    ['leftShoulder', 'rightShoulder'],
    ['leftUpperArm', 'rightUpperArm'],
    ['leftLowerArm', 'rightLowerArm'],
    ['leftHand', 'rightHand'],
    ['leftEye', 'rightEye'],
    ['leftThumbMetacarpal', 'rightThumbMetacarpal'],
    ['leftThumbProximal', 'rightThumbProximal'],
    ['leftThumbIntermediate', 'rightThumbIntermediate'],
    ['leftThumbDistal', 'rightThumbDistal'],
    ['leftIndexProximal', 'rightIndexProximal'],
    ['leftIndexIntermediate', 'rightIndexIntermediate'],
    ['leftIndexDistal', 'rightIndexDistal'],
    ['leftMiddleProximal', 'rightMiddleProximal'],
    ['leftMiddleIntermediate', 'rightMiddleIntermediate'],
    ['leftMiddleDistal', 'rightMiddleDistal'],
    ['leftRingProximal', 'rightRingProximal'],
    ['leftRingIntermediate', 'rightRingIntermediate'],
    ['leftRingDistal', 'rightRingDistal'],
    ['leftLittleProximal', 'rightLittleProximal'],
    ['leftLittleIntermediate', 'rightLittleIntermediate'],
    ['leftLittleDistal', 'rightLittleDistal'],
  ];
  const map = {};
  for (const [l, r] of pairs) {
    map[l] = r;
    map[r] = l;
  }
  return Object.freeze(map);
})();

const MIN_PAIRWISE_SEPARATION_M = 0.78;
const TARGET_MIN_SEPARATION_M = 0.795;

export function normalizeGroupFormation(raw) {
  const norm = String(raw || '').trim().toLowerCase().replace(/[\s_-]+/g, '');
  if (norm === 'triangle' || norm === 'tri') return 'Triangle';
  if (norm === 'vshape' || norm === 'v') return 'VShape';
  return 'Duo';
}

export function normalizeGroupSyncPattern(raw) {
  const norm = String(raw || '').trim().toLowerCase().replace(/[\s_-]+/g, '');
  if (norm === 'mirror') return 'Mirror';
  if (norm === 'canonwave' || norm === 'canon' || norm === 'wave') return 'CanonWave';
  return 'Unison';
}

function buildFormationTemplate(formation, count) {
  if (formation === 'Triangle') {
    return count === 2
      ? [
          { x: 0.0, z: 0.40, yawDeg: 0, rankFromCenter: 0 },
          { x: 0.76, z: -0.42, yawDeg: -5, rankFromCenter: 1 },
        ]
      : [
          { x: 0.0, z: 0.44, yawDeg: 0, rankFromCenter: 0 },
          { x: -0.82, z: -0.44, yawDeg: 5, rankFromCenter: 1 },
          { x: 0.82, z: -0.44, yawDeg: -5, rankFromCenter: 1 },
        ];
  }
  if (formation === 'VShape') {
    return count === 2
      ? [
          { x: 0.0, z: 0.36, yawDeg: 0, rankFromCenter: 0 },
          { x: 0.82, z: -0.44, yawDeg: -6, rankFromCenter: 1 },
        ]
      : [
          { x: 0.0, z: 0.42, yawDeg: 0, rankFromCenter: 0 },
          { x: -0.88, z: -0.40, yawDeg: 6, rankFromCenter: 1 },
          { x: 0.88, z: -0.40, yawDeg: -6, rankFromCenter: 1 },
        ];
  }
  // Duo (or 3-dancer line fallback)
  return count === 2
    ? [
        { x: -0.52, z: 0.0, yawDeg: 3, rankFromCenter: 0 },
        { x: 0.52, z: 0.0, yawDeg: -3, rankFromCenter: 1 },
      ]
    : [
        { x: 0.0, z: 0.0, yawDeg: 0, rankFromCenter: 0 },
        { x: -0.96, z: 0.0, yawDeg: 0, rankFromCenter: 1 },
        { x: 0.96, z: 0.0, yawDeg: 0, rankFromCenter: 1 },
      ];
}

/**
 * Computes formation placements for 2..3 dancers, guaranteeing >= 0.78m pairwise separation.
 * @param {number} count
 * @param {string} formation
 * @param {number} spacingScale
 */
export function computeGroupFormationOffsets(count, formation, spacingScale = 1.0) {
  const numCount = Number(count);
  const clampedCount = Number.isFinite(numCount) ? THREE.MathUtils.clamp(Math.round(numCount), 2, 3) : 2;
  const numScale = Number(spacingScale);
  const safeScale = Number.isFinite(numScale) ? THREE.MathUtils.clamp(numScale, 0.65, 1.45) : 1.0;
  const spacing = Math.max(0.84, 0.92 * safeScale);
  const normFormation = normalizeGroupFormation(formation);
  const template = buildFormationTemplate(normFormation, clampedCount);

  const placements = template.map((slot) => ({
    x: slot.x * spacing,
    y: 0,
    z: slot.z * spacing,
    yawDeg: slot.yawDeg,
    yawRad: THREE.MathUtils.degToRad(slot.yawDeg),
    rankFromCenter: slot.rankFromCenter,
  }));

  const minSq = TARGET_MIN_SEPARATION_M * TARGET_MIN_SEPARATION_M;
  for (let iter = 0; iter < 24; iter++) {
    let adjusted = false;
    for (let i = 0; i < placements.length; i++) {
      for (let j = i + 1; j < placements.length; j++) {
        const dx = placements[j].x - placements[i].x;
        const dz = placements[j].z - placements[i].z;
        const sq = dx * dx + dz * dz;
        if (sq >= minSq) continue;
        const dist = Math.sqrt(sq);
        const dirX = dist > 1e-4 ? dx / dist : 1.0;
        const dirZ = dist > 1e-4 ? dz / dist : 0.0;
        const push = Math.max((MIN_PAIRWISE_SEPARATION_M - dist) * 0.55, (TARGET_MIN_SEPARATION_M - dist) * 0.52);
        placements[i].x -= dirX * push;
        placements[i].z -= dirZ * push;
        placements[j].x += dirX * push;
        placements[j].z += dirZ * push;
        adjusted = true;
      }
    }
    if (!adjusted) break;
  }

  return placements;
}

/**
 * Computes phase lag in seconds for CanonWave sync pattern.
 */
export function computeDancerPhaseDelaySec(
  slotIndex,
  syncPattern,
  bpm = 120,
  canonBeatLag = 0.5,
  rankFromCenter = null
) {
  if (normalizeGroupSyncPattern(syncPattern) !== 'CanonWave') return 0;
  const numBpm = Number(bpm);
  const safeBpm = Number.isFinite(numBpm) && numBpm > 0 ? THREE.MathUtils.clamp(numBpm, 60, 180) : 120;
  const numLag = Number(canonBeatLag);
  const safeLag = Number.isFinite(numLag) ? THREE.MathUtils.clamp(numLag, 0, 2.0) : 0.5;
  const rank =
    rankFromCenter !== null && rankFromCenter !== undefined && Number.isFinite(Number(rankFromCenter))
      ? Math.max(0, Number(rankFromCenter))
      : Math.max(0, Number(slotIndex) || 0);
  return rank * safeLag * (60.0 / safeBpm);
}

/**
 * Reflects a character-space quaternion across the YZ sagittal plane (X -> -X):
 * pitch (X) stays unchanged while yaw (Y) and roll (Z) negate.
 * @param {THREE.Quaternion} q
 * @param {THREE.Quaternion} out
 * @returns {THREE.Quaternion}
 */
export function applyGroupMirrorToQuat(q, out = new THREE.Quaternion()) {
  if (!q) return out.identity();
  const sq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
  if (sq < 1e-8) return out.identity();
  return out.set(q.x, -q.y, -q.z, q.w).normalize();
}

function resolveSafeDancerUrl(rawUrl) {
  const clean = String(rawUrl || '').trim();
  if (!clean || clean.includes('..')) return DEFAULT_MOBILE_VRM_URL;
  if (clean.startsWith('https://appassets.androidplatform.net/')) return clean;
  if (clean === 'shiba_miyuki.vrm' || clean === 'shiba_miyuki_v2_mobile.vrm') {
    return `https://appassets.androidplatform.net/assets/models/${clean}`;
  }
  return DEFAULT_MOBILE_VRM_URL;
}

function disposeBackupDancers() {
  const backups = viewerState.groupDance.backupDancers || [];
  for (const b of backups) {
    if (!b || !b.root) continue;
    b.root.traverse((obj) => {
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
              if (typeof m.dispose === 'function') m.dispose();
            }
          });
          obj.userData._pbrDualStyleMat = null;
        }
        const origMats = obj.material ? (Array.isArray(obj.material) ? obj.material : [obj.material]) : [];
        origMats.forEach((m) => {
          if (!m) return;
          if (m.envMap) m.envMap = null;
          if (m.matcapTexture && isSharedAnimePolishTexture(m.matcapTexture)) {
            m.matcapTexture = null;
          }
        });
      }
    });
    if (sceneContext.scene) {
      sceneContext.scene.remove(b.root);
    }
    VRMUtils.deepDispose(b.root);
  }
  viewerState.groupDance.backupDancers = [];
}

function hideDeskOccludersForGroup() {
  const room = viewerState.studioRoomRoot;
  if (!room || viewerState.groupDance.savedRoomNodes.length > 0) return;
  const nameSet = new Set(DESK_OCCLUDER_NODE_NAMES);
  room.traverse((obj) => {
    if (obj && nameSet.has(obj.name)) {
      viewerState.groupDance.savedRoomNodes.push({ node: obj, visible: obj.visible });
      obj.visible = false;
    }
  });
}

function restoreDeskOccludersAfterGroup() {
  for (const entry of viewerState.groupDance.savedRoomNodes) {
    if (entry && entry.node) {
      entry.node.visible = entry.visible;
    }
  }
  viewerState.groupDance.savedRoomNodes = [];
}

function applyFormationPositionsAndCamera() {
  const gd = viewerState.groupDance;
  if (!gd.isActive || !viewerState.currentModelRoot) return;
  const totalCount = THREE.MathUtils.clamp(1 + gd.backupDancers.length, 2, 3);
  const maxHeightScale = Math.max(
    1.0,
    ...(gd.squadSpecs || []).map((s) => THREE.MathUtils.clamp(Number(s?.heightScale) || 1.0, 0.65, 1.45))
  );
  const offsets = computeGroupFormationOffsets(totalCount, gd.formation, maxHeightScale);

  const applySlotTransform = (root, spec, placement) => {
    if (!root || !placement) return;
    const hScale = THREE.MathUtils.clamp(Number(spec?.heightScale) || 1.0, 0.65, 1.45);
    root.position.set(placement.x, placement.y, placement.z);
    root.rotation.set(0, placement.yawRad, 0);
    root.scale.setScalar(hScale);
  };

  applySlotTransform(viewerState.currentModelRoot, gd.squadSpecs[0], offsets[0]);
  gd.backupDancers.forEach((b, idx) => {
    const placement = offsets[idx + 1];
    if (placement) {
      b.rankFromCenter = placement.rankFromCenter;
      applySlotTransform(b.root, b.spec, placement);
    }
  });

  const { camera } = sceneContext;
  if (camera) {
    let minX = Infinity;
    let maxX = -Infinity;
    let minZ = Infinity;
    let maxZ = -Infinity;
    for (let i = 0; i < offsets.length; i++) {
      minX = Math.min(minX, offsets[i].x);
      maxX = Math.max(maxX, offsets[i].x);
      minZ = Math.min(minZ, offsets[i].z);
      maxZ = Math.max(maxZ, offsets[i].z);
    }
    const centerX = (minX + maxX) * 0.5;
    const centerZ = (minZ + maxZ) * 0.5;
    const centerY = 0.78 * maxHeightScale;
    const tanHalfV = Math.tan(THREE.MathUtils.degToRad((camera.fov || 28) * 0.5));
    const tanHalfH = tanHalfV * Math.max(1.0, camera.aspect || 16 / 9);
    const distV = (0.96 * maxHeightScale) / Math.max(0.1, tanHalfV);
    const distH = ((maxX - minX) * 0.5 + 0.64 * maxHeightScale) / Math.max(0.1, tanHalfH);
    const depthLead = Math.max(0, maxZ - centerZ);
    const dist = THREE.MathUtils.clamp(Math.max(distV, distH) + depthLead, 3.6, 10.5);

    viewerState.cameraGoalPos = new THREE.Vector3(centerX, centerY + 0.22, centerZ + dist);
    viewerState.cameraGoalTarget = new THREE.Vector3(centerX, centerY, centerZ);
    viewerState.cameraTransitionTimer = 0.85;
  }
}

function applyMixedStyleArbitration(forceRebuild = false) {
  const gd = viewerState.groupDance;
  if (!gd.isActive || !viewerState.currentModelRoot) return;
  const allowOutlines = viewerState.outlineEnabled && viewerState.roomRealismBlend < 0.98;
  const slot0Mode = gd.squadSpecs[0]?.renderStyleMode || viewerState.activeRenderStyleMode;
  const slot0Profile = detectRenderProfile(viewerState.currentGLTF, viewerState.currentVRM, slot0Mode, viewerState.currentModelRoot);
  gd.slot0ResolvedProfile = slot0Profile;

  const backupProfiles = gd.backupDancers.map((b) =>
    detectRenderProfile(b.gltf, b.vrm, b.spec?.renderStyleMode || 'Auto', b.root)
  );
  const anyAnime = slot0Profile === 'AnimeToon' || backupProfiles.some((p) => p === 'AnimeToon');
  const anyPbr = slot0Profile === 'SemiRealisticPBR' || backupProfiles.some((p) => p === 'SemiRealisticPBR');
  gd.isMixedOrAllPbr = anyPbr;

  const { renderer, scene } = sceneContext;
  const pbrEnvMap = anyAnime ? bakePbrEnvironmentTexture(forceRebuild) : null;

  applyRenderStyleToModelRoot(
    viewerState.currentModelRoot,
    viewerState.currentGLTF,
    viewerState.currentVRM,
    slot0Mode,
    {
      allowOutlines,
      envMap: pbrEnvMap,
      displayName: gd.squadSpecs[0]?.displayName || viewerState.currentModelDisplayName,
    }
  );

  gd.backupDancers.forEach((b, idx) => {
    const prof = backupProfiles[idx];
    b.resolvedProfile = applyRenderStyleToModelRoot(
      b.root,
      b.gltf,
      b.vrm,
      b.spec?.renderStyleMode || 'Auto',
      {
        allowOutlines,
        envMap: pbrEnvMap,
        displayName: b.spec?.displayName || '',
      }
    );
  });

  if (anyAnime) {
    if (renderer) {
      renderer.toneMapping = THREE.NeutralToneMapping;
      renderer.toneMappingExposure = 1.05;
    }
    if (scene) scene.environment = null;
  } else if (anyPbr) {
    if (renderer) {
      renderer.toneMapping = THREE.ACESFilmicToneMapping;
      renderer.toneMappingExposure = 1.02;
    }
    const tex = bakePbrEnvironmentTexture(forceRebuild);
    if (scene && tex) {
      scene.environment = tex;
      scene.environmentIntensity = 0.85;
    }
  }
  if (typeof viewerState.onWardrobeRenderStyleRefreshFn === 'function') {
    viewerState.onWardrobeRenderStyleRefreshFn();
  }
}

/**
 * Starts or updates the 2..3 dancer Group Dance squad cleanly with token race cancellation.
 * @param {Array<object>} squadSpecs
 * @param {{formation?: string, syncPattern?: string, canonBeatLag?: number, bpm?: number}} options
 */
export async function startGroupDanceSquad(squadSpecs, options = {}) {
  if (!viewerState.currentModelRoot) return;
  const gd = viewerState.groupDance;
  const token = ++gd.loadToken;

  const rawList = Array.isArray(squadSpecs) ? squadSpecs.slice(0, 3) : [];
  while (rawList.length < 2) {
    rawList.push({
      characterId: `dancer_${rawList.length}`,
      displayName: rawList.length === 0 ? 'Miyuki' : 'Co-Host',
      vrmUrl: DEFAULT_MOBILE_VRM_URL,
      renderStyleMode: rawList.length === 0 ? viewerState.activeRenderStyleMode : 'SemiRealisticPBR',
      heightScale: 1.0,
    });
  }

  disposeBackupDancers();
  if (!gd.savedPrimaryTransform) {
    gd.savedPrimaryTransform = {
      pos: viewerState.currentModelRoot.position.clone(),
      rot: viewerState.currentModelRoot.rotation.clone(),
      scale: viewerState.currentModelRoot.scale.clone(),
    };
  }

  gd.isActive = true;
  gd.masterElapsedSec = 0;
  viewerState.isSoloPracticeDanceActive = false;
  viewerState.soloPracticeElapsedSec = 0;
  gd.squadSpecs = rawList;
  if (options.formation !== undefined) gd.formation = normalizeGroupFormation(options.formation);
  if (options.syncPattern !== undefined) gd.syncPattern = normalizeGroupSyncPattern(options.syncPattern);
  if (options.canonBeatLag !== undefined) {
    const lag = Number(options.canonBeatLag);
    gd.canonBeatLag = Number.isFinite(lag) ? THREE.MathUtils.clamp(lag, 0, 2.0) : 0.5;
  }
  if (options.bpm !== undefined) {
    const b = Number(options.bpm);
    gd.bpm = Number.isFinite(b) ? THREE.MathUtils.clamp(b, 60, 180) : 120;
  }

  hideDeskOccludersForGroup();
  morphTargetsGoal['Sit_Chair_Drape'] = 0.0;
  morphTargetsGoal['Lean_Desk_Drape'] = 0.0;
  if (viewerState.currentVRM && viewerState.currentVRM.humanoid) {
    viewerState.currentVRM.humanoid.autoUpdateHumanBones = true;
  }

  const loader = createGLTFLoader();
  const backupSpecs = rawList.slice(1);
  const loadedBackups = [];

  for (let i = 0; i < backupSpecs.length; i++) {
    const spec = backupSpecs[i] || {};
    const safeUrl = resolveSafeDancerUrl(spec.vrmUrl || spec.vrmPath);
    let gltf = null;
    try {
      gltf = await loader.loadAsync(safeUrl);
    } catch (err) {
      if (safeUrl !== DEFAULT_MOBILE_VRM_URL) {
        try {
          gltf = await loader.loadAsync(DEFAULT_MOBILE_VRM_URL);
        } catch (err2) {
          console.warn('[GroupDance] Backup dancer load failed:', err2);
        }
      } else {
        console.warn('[GroupDance] Default backup dancer load failed:', err);
      }
    }

    if (!gltf) continue;
    const loadedVrm = gltf.userData?.vrm || null;
    const loadedRoot = loadedVrm ? loadedVrm.scene : gltf.scene;
    if (token !== gd.loadToken || !gd.isActive) {
      VRMUtils.deepDispose(loadedRoot);
      return;
    }

    if (loadedVrm) {
      VRMUtils.rotateVRM0(loadedVrm);
      if (loadedVrm.humanoid) {
        loadedVrm.humanoid.autoUpdateHumanBones = true;
      }
    }
    loadedRoot.traverse((obj) => {
      obj.frustumCulled = false;
      if (obj.isMesh || obj.isSkinnedMesh) {
        obj.castShadow = true;
        obj.receiveShadow = true;
      }
    });
    if (sceneContext.scene) {
      sceneContext.scene.add(loadedRoot);
    }
    loadedBackups.push({
      slotIndex: i + 1,
      spec,
      gltf,
      vrm: loadedVrm,
      root: loadedRoot,
      resolvedProfile: 'AnimeToon',
      rankFromCenter: 1,
    });
  }

  if (token !== gd.loadToken || !gd.isActive) {
    for (const b of loadedBackups) VRMUtils.deepDispose(b.root);
    return;
  }

  gd.backupDancers = loadedBackups;
  applyFormationPositionsAndCamera();
  applyMixedStyleArbitration();
}

export function setGroupDanceSquad(squadJson) {
  let parsed = null;
  if (typeof squadJson === 'string') {
    try {
      parsed = JSON.parse(squadJson);
    } catch (e) {
      parsed = [];
    }
  } else {
    parsed = squadJson;
  }

  let members = [];
  const options = {};
  if (Array.isArray(parsed)) {
    members = parsed;
  } else if (parsed && typeof parsed === 'object') {
    if (Array.isArray(parsed.members)) members = parsed.members;
    if (parsed.formation) options.formation = parsed.formation;
    if (parsed.syncPattern) options.syncPattern = parsed.syncPattern;
    if (parsed.canonBeatLag !== undefined) options.canonBeatLag = parsed.canonBeatLag;
    if (parsed.bpm !== undefined) options.bpm = parsed.bpm;
  }
  return startGroupDanceSquad(members, options);
}

export function setGroupFormation(formation) {
  viewerState.groupDance.formation = normalizeGroupFormation(formation);
  if (viewerState.groupDance.isActive) {
    applyFormationPositionsAndCamera();
  }
}

export function setGroupSyncPattern(pattern, canonBeatLag = 0.5) {
  viewerState.groupDance.syncPattern = normalizeGroupSyncPattern(pattern);
  const numLag = Number(canonBeatLag);
  viewerState.groupDance.canonBeatLag = Number.isFinite(numLag) ? THREE.MathUtils.clamp(numLag, 0, 2.0) : 0.5;
}

export function stopGroupDance(silent = false) {
  const gd = viewerState.groupDance;
  gd.loadToken++;
  const wasActive = gd.isActive;
  const hasLeftovers =
    (gd.backupDancers && gd.backupDancers.length > 0) ||
    Boolean(gd.savedPrimaryTransform) ||
    (gd.savedRoomNodes && gd.savedRoomNodes.length > 0);
  gd.isActive = false;
  gd.slot0ResolvedProfile = 'AnimeToon';
  if (!wasActive && !hasLeftovers) {
    return;
  }

  disposeBackupDancers();
  restoreDeskOccludersAfterGroup();

  if (viewerState.currentModelRoot && gd.savedPrimaryTransform) {
    viewerState.currentModelRoot.position.copy(gd.savedPrimaryTransform.pos);
    viewerState.currentModelRoot.rotation.copy(gd.savedPrimaryTransform.rot);
    viewerState.currentModelRoot.scale.copy(gd.savedPrimaryTransform.scale);
  }
  gd.savedPrimaryTransform = null;
  gd.isMixedOrAllPbr = false;

  if (!viewerState.isVrmaDanceActive && viewerState.currentVRM && viewerState.currentVRM.humanoid) {
    viewerState.currentVRM.humanoid.resetNormalizedPose();
    viewerState.currentVRM.humanoid.update();
    viewerState.currentVRM.humanoid.autoUpdateHumanBones = false;
  }

  applyRenderStyleProfile(viewerState.activeRenderStyleMode);

  if (!silent && wasActive) {
    viewerState.cameraGoalPos = new THREE.Vector3(0, 1.24, 1.58);
    viewerState.cameraGoalTarget = new THREE.Vector3(0, 1.16, 0);
    viewerState.cameraTransitionTimer = 0.85;
    if (!viewerState.isVrmaDanceActive && viewerState.hasExplicitActivity) {
      applyActivityState(viewerState.currentActivity);
    }
  }
}

const _tmpQuat = new THREE.Quaternion();
const _tmpEuler = new THREE.Euler(0, 0, 0, 'YXZ');
const _tmpVec = new THREE.Vector3();

function setNormEuler(vrm, boneName, rx, ry, rz, isMirrored) {
  const targetBone = isMirrored ? HUMANOID_MIRROR_MAP[boneName] || boneName : boneName;
  const node = vrm.humanoid.getNormalizedBoneNode(targetBone);
  if (!node) return;
  _tmpEuler.set(rx, ry, rz, 'YXZ');
  _tmpQuat.setFromEuler(_tmpEuler);
  if (isMirrored) applyGroupMirrorToQuat(_tmpQuat, _tmpQuat);
  node.quaternion.copy(_tmpQuat);
}

export function applyProceduralIdolPose(vrm, dancerTime, isMirrored) {
  if (!vrm || !vrm.humanoid) return;
  vrm.humanoid.resetNormalizedPose();

  const beatPhase = dancerTime * 2.0; // 120 BPM = 2 beats/s
  const stepWave = Math.sin(beatPhase * Math.PI);
  const swayWave = Math.sin(beatPhase * Math.PI * 0.5);
  const bounce = Math.abs(stepWave) * 0.022;

  const hipsNode = vrm.humanoid.getNormalizedBoneNode('hips');
  if (hipsNode) {
    hipsNode.position.y += bounce;
    hipsNode.position.x += (isMirrored ? -1 : 1) * swayWave * 0.032;
  }

  setNormEuler(vrm, 'hips', 0.02, swayWave * 0.08, swayWave * 0.04, isMirrored);
  setNormEuler(vrm, 'spine', 0.04 * Math.abs(stepWave), -swayWave * 0.06, -swayWave * 0.03, isMirrored);
  setNormEuler(vrm, 'chest', 0.03 * Math.cos(beatPhase * Math.PI), 0, 0, isMirrored);
  setNormEuler(vrm, 'head', 0.05 * stepWave, swayWave * 0.07, swayWave * 0.05, isMirrored);

  setNormEuler(vrm, 'leftUpperArm', -0.18 + 0.16 * stepWave, 0.08, -1.06 + 0.24 * Math.sin(beatPhase * Math.PI * 0.5), isMirrored);
  setNormEuler(vrm, 'leftLowerArm', -0.35, 0.55, -0.45 - 0.18 * stepWave, isMirrored);
  setNormEuler(vrm, 'rightUpperArm', -0.18 - 0.16 * stepWave, -0.08, 1.06 - 0.24 * Math.cos(beatPhase * Math.PI * 0.5), isMirrored);
  setNormEuler(vrm, 'rightLowerArm', -0.35, -0.55, 0.45 + 0.18 * stepWave, isMirrored);

  setNormEuler(vrm, 'leftUpperLeg', 0.06 * Math.max(0, stepWave), 0, -0.02, isMirrored);
  setNormEuler(vrm, 'leftLowerLeg', -0.12 * Math.max(0, stepWave), 0, 0, isMirrored);
  setNormEuler(vrm, 'rightUpperLeg', 0.06 * Math.max(0, -stepWave), 0, 0.02, isMirrored);
  setNormEuler(vrm, 'rightLowerLeg', -0.12 * Math.max(0, -stepWave), 0, 0, isMirrored);

  vrm.humanoid.update();
}

function computeGroupVrmaEvalTime(dancerTime) {
  const clip = viewerState.vrmaAction?.getClip();
  if (clip && clip.duration > 0 && viewerState.vrmaAction.loop === THREE.LoopOnce) {
    return Math.min(dancerTime, Math.max(0, clip.duration - 1e-4));
  }
  return dancerTime;
}

function applyVrmaGroupPose(vrm, dancerTime, isMirrored) {
  if (!vrm || !vrm.humanoid || !viewerState.vrmaMixer) return;
  const evalTime = computeGroupVrmaEvalTime(dancerTime);
  viewerState.vrmaMixer.setTime(evalTime);
  vrm.humanoid.resetNormalizedPose();

  const isVrm0 = vrm.meta && vrm.meta.metaVersion === '0';
  for (let i = 0; i < viewerState.vrmaBoneEntries.length; i++) {
    const entry = viewerState.vrmaBoneEntries[i];
    const targetBone = isMirrored ? HUMANOID_MIRROR_MAP[entry.humanBone] || entry.humanBone : entry.humanBone;
    const normNode = vrm.humanoid.getNormalizedBoneNode(targetBone);
    if (!normNode) continue;

    _tmpQuat
      .copy(entry.parentRestWorld)
      .multiply(entry.node.quaternion)
      .multiply(entry.invRestLocal)
      .multiply(entry.invParentRestWorld);
    if (isVrm0) {
      _tmpQuat.x = -_tmpQuat.x;
      _tmpQuat.z = -_tmpQuat.z;
    }
    if (isMirrored) applyGroupMirrorToQuat(_tmpQuat, _tmpQuat);
    normNode.quaternion.copy(_tmpQuat);

    if (entry.humanBone === 'hips' && entry.hasPositionTrack && viewerState.vrmaHipsRestNormPos) {
      const scale = viewerState.vrmaHipsNormHeight / Math.max(0.2, entry.hipsRestY);
      _tmpVec.copy(entry.node.position).sub(entry.hipsRestPos).multiplyScalar(scale);
      if (isVrm0) {
        _tmpVec.x = -_tmpVec.x;
        _tmpVec.z = -_tmpVec.z;
      }
      if (isMirrored) _tmpVec.x = -_tmpVec.x;
      normNode.position.copy(viewerState.vrmaHipsRestNormPos).add(_tmpVec);
    }
  }
  vrm.humanoid.update();
}

/**
 * Advances all active squad dancers (VRMA or 120 BPM procedural idol-step choreography).
 * @param {number} dt
 */
export function updateGroupDance(dt) {
  const gd = viewerState.groupDance;
  if (!gd.isActive || !viewerState.currentModelRoot) return;

  gd.masterElapsedSec += dt * (viewerState.vrmaDanceSpeed || 1.0);
  const masterT = gd.masterElapsedSec;
  const hasVrma = Boolean(
    viewerState.isVrmaDanceActive && viewerState.vrmaMixer && viewerState.vrmaAction && viewerState.vrmaBoneEntries.length > 0
  );

  const slots = [
    { slotIndex: 0, rankFromCenter: 0, vrm: viewerState.currentVRM, isBackup: false },
    ...gd.backupDancers.map((b) => ({
      slotIndex: b.slotIndex,
      rankFromCenter: b.rankFromCenter ?? 1,
      vrm: b.vrm,
      isBackup: true,
    })),
  ];

  for (const s of slots) {
    if (!s.vrm) continue;
    const delaySec = computeDancerPhaseDelaySec(s.slotIndex, gd.syncPattern, gd.bpm, gd.canonBeatLag, s.rankFromCenter);
    const dancerTime = Math.max(0, masterT - delaySec);
    const isMirrored = gd.syncPattern === 'Mirror' && s.slotIndex % 2 === 1;

    if (hasVrma) {
      applyVrmaGroupPose(s.vrm, dancerTime, isMirrored);
    } else {
      applyProceduralIdolPose(s.vrm, dancerTime, isMirrored);
    }

    if (s.isBackup) {
      if (s.vrm.expressionManager) {
        try {
          s.vrm.expressionManager.setValue('happy', 0.25);
          s.vrm.expressionManager.setValue('cheekBlush', 0.22);
        } catch (e) {
          // Ignore unregistered expression names
        }
      }
      s.vrm.update(dt);
    }
  }
  if (hasVrma && viewerState.vrmaMixer) {
    viewerState.vrmaMixer.setTime(computeGroupVrmaEvalTime(masterT));
  }
}

viewerState.stopGroupDanceFn = stopGroupDance;
viewerState.onGroupStyleRefreshFn = applyMixedStyleArbitration;

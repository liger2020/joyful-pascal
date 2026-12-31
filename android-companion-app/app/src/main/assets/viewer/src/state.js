/**
 * Centralized mutable viewer state context keeping the ES module import graph strictly acyclic.
 * @module state
 */
import * as THREE from 'three';

/** @type {Record<string, THREE.Object3D>} */
export const boneMap = {};

/** @type {Record<string, THREE.Quaternion>} */
export const boneInitQuats = {};

/** @type {Record<string, THREE.Vector3>} */
export const boneInitPositions = {};

/** @type {Record<string, THREE.Quaternion>} */
export const boneWorldQuats = {};

/** @type {Record<string, {x: number, y: number, z: number}>} */
export const boneAnglesCurrent = {};

/** @type {Record<string, {x: number, y: number, z: number}>} */
export const boneAnglesGoal = {};

/** @type {Record<string, number>} */
export const morphTargetsCurrent = {};

/** @type {Record<string, number>} */
export const morphTargetsGoal = {};

/** @type {Record<string, number>} */
export const microExpressionOverrides = {};

/** @type {Array<THREE.Object3D>} */
export const skinnedMeshes = [];

/** @type {Array<{mesh: THREE.Mesh, basePositions: Float32Array}>} */
export const sculptableBodyMeshes = [];

/** @type {Array<THREE.Material>} */
export const mtoonOutlineMaterials = [];

/** @type {Record<string, THREE.AnimationAction>} */
export const animationActions = {};

/** @type {Record<string, {left: boolean, right: boolean}>} */
export const clipFingerCoverage = {};

/** @type {Record<string, boolean>} */
export const clipHasHipsPosition = {};

/** @type {Array<THREE.MeshStandardMaterial>} */
export const stageRealismMaterials = [];

/**
 * Shared scalar and object-reference state for the 3D companion viewer.
 */
export const viewerState = {
  // Model & VRM state
  currentModelRoot: null,
  currentVRM: null,
  currentGLTF: null,
  currentModelDisplayName: '',
  isShibaMiyukiActive: true,
  activeLoadToken: 0,
  outlineEnabled: true,
  isTPoseBind: true,
  hasArkit52Fallback: false,
  arkit52MorphCount: 0,

  // Render profile, PostFX & PMREM HDRI IBL
  activeRenderStyleMode: 'Auto',
  resolvedRenderProfile: 'AnimeToon',
  postFxEnabled: true,
  performanceTier: 'nominal',
  targetFps: 60,
  thermalDprScale: 1.0,
  postFxIntensityScale: 1.0,
  interactiveIkEnabled: true,
  toyTrailScale: 1.0,
  propShadows: true,
  gestureMirrorAllowed: true,
  springBoneStride: 1,
  splatSortStride: 1,
  pmremEnvTarget: null,
  pmremBakedKey: '',
  hdriEnvCache: {},
  hdriActiveFile: '',
  hdriLoadToken: 0,

  // Emotion, gesture, speech & liveliness
  activeEmotion: 'neutral',
  activeGesture: 'Idle',
  gestureAutoResetTimer: 0,
  headPatTimer: 0,
  isSpeaking: false,
  explicitVisemeTimer: 0,
  speechArticulationTimer: 0,
  livelinessPreset: 'natural',
  isListening: false,
  listeningIntensity: 0.0,
  listeningIntensityCurrent: 0.0,
  isThinking: false,
  thinkingBlend: 0.0,
  speakingBlend: 0.0,
  headpatBlend: 0.0,

  // Skeletal animation mixer & VRMA dance player
  animationMixer: null,
  currentAction: null,
  currentActionName: 'Idle',
  isVrmaDanceActive: false,
  isDanceMirrored: false,
  isSoloPracticeDanceActive: false,
  holoChalkVisible: false,
  isLivePoseMirrorActive: false,
  livePoseExpiryTimer: 0.0,
  soloPracticeElapsedSec: 0,
  isPoseFrozen: false,
  vrmaDanceSpeed: 1.0,
  vrmaMixer: null,
  vrmaAction: null,
  vrmaFinishedListener: null,
  vrmaSceneRoot: null,
  vrmaBoneEntries: [],
  vrmaExprEntries: [],
  vrmaHipsRestNormPos: null,
  vrmaHipsNormHeight: 0.85,
  vrmaLoadToken: 0,

  // Look-at & touch interaction
  lookAtTarget: new THREE.Vector2(0, 0),
  lookAtActive: false,
  eyeLookAtYaw: 0.0,
  eyeLookAtPitch: 0.0,
  headpatVelocity: 0,

  // Rooms, environment & lighting
  currentEnvironmentPreset: 'Studio Dark',
  previousNonArEnvironmentPreset: 'Studio Dark',
  currentWorkPeriod: 'Auto',
  currentWeatherPreset: 'Clear',
  currentActivity: 'SeatedIdle',
  hasExplicitActivity: false,
  isArPassthrough: false,
  studioRoomRoot: null,
  currentRoomStage: 'Cozy Study Desk',
  roomRealismBlend: 0.0,
  modernLoftGroup: null,
  modernLoftAuthoredLoaded: false,
  cafeWindowGroup: null,
  cafeWindowAuthoredLoaded: false,
  nightBalconyGroup: null,
  nightBalconyAuthoredLoaded: false,
  gaussianSplatGroup: null,
  gaussianSplatLoadToken: 0,
  gaussianSplatRoomColor: null,
  gaussianSplatCount: 0,
  arLightEstimate: { active: false, luxNormalized: 0.5, r: 1.0, g: 1.0, b: 1.0 },
  hasAppliedInitialLighting: false,
  baseEnvironmentLighting: null,
  lightStartState: null,
  lightGoalState: null,
  lightTransitionElapsed: 0,

  // Camera transition
  cameraGoalPos: null,
  cameraGoalTarget: null,
  cameraTransitionTimer: 0,

  // Runtime hooks registered by upper modules to avoid circular imports
  fadeToActionFn: null,
  stopGroupDanceFn: null,
  onGroupStyleRefreshFn: null,
  onResizePostFxFn: null,
  cancelArWalkFn: null,
  onArGroundTapFn: null,
  onInteractivePointerDownFn: null,
  onInteractivePointerMoveFn: null,
  onInteractivePointerUpFn: null,
  onInteractiveTouchHitFn: null,
  detachInteractivePropFn: null,
  onStudioRoomLoadedFn: null,
  onDeskMemorySlotTapFn: null,
  onDeskPhotoWallThermalRefreshFn: null,
  resetLipSyncCoarticulationFn: null,
  detachWardrobeStudioFn: null,
  onAvatarLoadedWardrobeFn: null,
  onWardrobeRenderStyleRefreshFn: null,
  onWardrobeActivityChangedFn: null,
  onWardrobeThermalRefreshFn: null,
  clearLivePoseFn: null,
  onAvatarLoadedLookDevFn: null,
  onClearLookDevSdfFn: null,
  onLookDevRenderStyleRefreshFn: null,
  onStepLookDevMicroDetailFn: null,
  onLumenMirrorConfigChangedFn: null,
  onLumenMirrorRefreshFn: null,
  onStepLumenMirrorFn: null,
  wardrobeDeskChairCollidersEnabled: true,

  // AR Desk tap-to-walk state
  arWalk: {
    isWalking: false,
    targetX: 0.0,
    targetZ: 0.0,
    stridePhase: 0.0,
    settleTimer: 0.0,
    facingYaw: 0.0,
    hasOffset: false,
  },

  // Phase 3A interactive play state (multi-zone touch, toys, hand props, tilt/shake)
  interactivePlay: {
    activeTouchZone: null,
    touchReactionTimer: 0.0,
    touchReactionDuration: 1.8,
    ikReachSide: null,
    ikReachBlend: 0.0,
    activeToy: 'none',
    toyPointerNdcX: 0.0,
    toyPointerNdcY: 0.15,
    toyPointerActive: false,
    toyCatchTimer: 0.0,
    activeProp: 'none',
    propUsePhase: 0.0,
    deviceTiltGoalX: 0.0,
    deviceTiltGoalY: 0.0,
    deviceTiltX: 0.0,
    deviceTiltY: 0.0,
    shakeTimer: 0.0,
    shakeIntensity: 0.0,
    microBoosts: { cheekBlush: 0.0, softCatSmile: 0.0, surprised: 0.0 },
  },

  // C14 Mood Weather Engine state
  moodWeatherActive: false,
  moodWeatherBounceTint: [1.0, 1.0, 1.0],
  onStepMoodWeatherFn: null,
  onWeatherPresetChangedFn: null,
  onMoodWeatherArOrThermalChangedFn: null,

  // C5 Digital Twin Reality Lock (+ Chameleon Light) state
  realityLockActive: false,
  realityLockWeight: 0.0,
  realityLockBounceTint: [1.0, 1.0, 1.0],
  gaussianSplatBoundsSize: [3.8, 2.8, 4.0],

  // U7 ARCore Depth Occlusion & Surface Contact IK state
  arDepthOcclusion: { enabled: false, texture: null },
  onArDepthModeChangedFn: null,

  // U16 Cinema MV Timeline & HDR Burst Exposure Bias state
  cinemaCameraOverride: null,
  cinemaExposureBiasEv: 0.0,
  onCinemaClearFn: null,

  // Group dance squad state
  groupDance: {
    isActive: false,
    loadToken: 0,
    masterElapsedSec: 0,
    formation: 'Duo',
    syncPattern: 'Unison',
    canonBeatLag: 0.5,
    bpm: 120,
    squadSpecs: [],
    backupDancers: [],
    savedPrimaryTransform: null,
    savedRoomNodes: [],
    isMixedOrAllPbr: false,
    slot0ResolvedProfile: 'AnimeToon',
  },
};

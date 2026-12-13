using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Storage;
using UniVRM10;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Avatar
{
    /// <summary>
    /// Unified Avatar Controller for Shiba Miyuki Desktop Companion in Unity 6 URP.
    /// Runs at execution order 100 (after Animator and before UniVRM Vrm10Instance at 11000)
    /// so skeletal gesture evaluation and Look-At blending precede SpringBone physics.
    /// Delegates material polish, facial expression blending, skeletal pose composition, and
    /// 3-point light rig management to shared JoyfulPascal.Miyuki.Core subsystems.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public class MiyukiUnityBridge : MonoBehaviour, IMiyukiActivityBridgeHost, IMiyukiWardrobeBridgeHost
    {
        public static readonly HashSet<string> ValidEmotions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "neutral", "happy", "angry", "sad", "relaxed", "surprised"
        };

        public static readonly HashSet<string> ValidGestures = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Idle", "Wave", "Peace", "Nod", "Think", "Bow", "Headpat_React",
            "Seated_Idle_Breathe", "Seated_Typing_CAD", "Seated_Sip_Tea",
            "Seated_Overhead_Stretch_Yawn", "StandUp_Wave_And_Sit",
            "Seated_Chat_Listen", "Desk_HeadRest_ASMR_Loop",
            "Dance_Cozy_Pop_Groove", "Dance_Crystal_Idol_Step", "Dance_Mellow_Sway"
        };

        public static readonly HashSet<string> ValidVisemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "aa", "ih", "ou", "ee", "oh"
        };

        public static readonly HashSet<string> ValidCameraPresets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "face", "upper", "full",
            "Front Seated", "FrontSeated", "3/4 Side Work", "ThreeQuarterWork",
            "Desk Head-Rest ASMR Close-Up", "DeskHeadRestAsmr", "Standing"
        };

        public static readonly HashSet<string> ValidEnvironmentPresets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Studio Dark", "Daylight Sun", "Sunset Warmth", "Midnight Neon", "AR Desk Mode"
        };

        public static readonly HashSet<string> ValidBackdropPresets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Cozy Study Desk", "Anime Room", "Studio Stage"
        };

        public static readonly HashSet<string> ValidMicroExpressions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cheekBlush", "softCatSmile", "sleepyHalfLid", "curiousPout", "yawnOpen"
        };

        public static readonly HashSet<string> ValidLivelinessPresets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "calm", "natural", "expressive"
        };

        [Serializable]
        public class BonePoseTrack
        {
            public string humanoidBone;
            public Transform boneTransform;
            public float[] times;
            public Quaternion[] rotations;
            public Quaternion[] characterRotations;
            public Vector3[] localPositions;
        }

        [Serializable]
        public class GestureClipData
        {
            public string name;
            public float duration;
            public bool loop;
            public bool includesLowerBodyPose;
            public List<BonePoseTrack> tracks = new List<BonePoseTrack>();
        }

        [Header("Character Components")]
        [SerializeField] private GameObject avatarRoot;
        [SerializeField] private Animator characterAnimator;
        [SerializeField] private SkinnedMeshRenderer characterMesh;
        [SerializeField] private SkinnedMeshRenderer[] characterMeshes;
        [SerializeField] private Vrm10Instance vrmInstance;
        [SerializeField] private MiyukiIkController ikController;

        [Header("Skeletal Gesture Clips")]
        [SerializeField] private List<GestureClipData> gestureClips = new List<GestureClipData>();

        [Header("Studio Environment & Lighting")]
        [SerializeField] private Camera mainCamera;
        [SerializeField] private Volume studioVolume;
        [SerializeField] private Light keyLight;
        [SerializeField] private Light fillLight;
        [SerializeField] private Light rimLight;
        [SerializeField] private GameObject shadowCatcherPlane;
        [SerializeField] private GameObject studioBackdrop;
        [SerializeField] private MiyukiBackdropController backdropController;
        [SerializeField] private MiyukiEnvironmentDirector environmentDirector;
        [SerializeField] private MiyukiCameraDirector cameraDirector;
        [SerializeField] private MiyukiActivityController activityController;
        [SerializeField] private MiyukiWardrobeController wardrobeController;
        [SerializeField] private MiyukiDanceController danceController;
        [SerializeField] private MiyukiContactShadow contactShadow;

        [Header("Current State")]
        [SerializeField] private string currentEmotion = "neutral";
        [SerializeField] private string currentGesture = "Idle";
        [SerializeField] private string currentCameraPreset = "upper";
        [SerializeField] private string currentEnvironmentPreset = "Studio Dark";
        [SerializeField] private string currentBackdropPreset = "Cozy Study Desk";
        [SerializeField] private string currentWorkPeriod = "Auto";
        [SerializeField] private string currentWeatherPreset = "Clear";
        [SerializeField] private string currentRenderStyle = "Auto";
        [SerializeField] private string currentLiveliness = "natural";
        [SerializeField] private bool isSpeaking = false;
        [SerializeField] private bool isListening = false;
        [SerializeField] private bool isThinking = false;
        [SerializeField] private bool isArPassthrough = false;
        [SerializeField] private bool isSeatedMode = false;

        // Shared core subsystems (lazy-initialized so EditMode reflection/tests work pre-Awake)
        private MiyukiAvatarPoseCompositor _poseCompositor;
        private MiyukiFacialExpressionController _expressionController;
        private MiyukiLightRigController _lightRig;
        private MiyukiCharacterShaderGlobals _shaderGlobals;

        private MiyukiAvatarPoseCompositor PoseCompositor => _poseCompositor ??= new MiyukiAvatarPoseCompositor();
        private MiyukiFacialExpressionController ExpressionController => _expressionController ??= new MiyukiFacialExpressionController();
        private MiyukiLightRigController LightRig => _lightRig ??= new MiyukiLightRigController();
        private MiyukiCharacterShaderGlobals ShaderGlobals => _shaderGlobals ??= new MiyukiCharacterShaderGlobals();

        private MiyukiIblProbeController _iblProbeController;
        private MiyukiUrpSetup _urpSetup;
        private AvatarRenderStyleMode _activeRenderStyleMode = AvatarRenderStyleMode.Auto;
        private ResolvedAvatarRenderProfile _activeRenderProfile = ResolvedAvatarRenderProfile.AnimeToon;
        private AvatarStyleDetectionReport _lastStyleDetectionReport;
        private AvatarCalibrationProfile _activeCalibrationProfile = new AvatarCalibrationProfile();
        private float _roomRealismBlend;

        // Preserved reflection-inspected fields (Phase1314DanceTests)
        private readonly List<MiyukiBoneRestPose> _restPoses = new List<MiyukiBoneRestPose>();
        private Transform _hipsBone;

        private readonly List<MiyukiRuntimeGestureClip> _runtimeGestureClips = new List<MiyukiRuntimeGestureClip>();
        private readonly List<Transform> _extraTrackTransformsScratch = new List<Transform>();
        private List<GestureClipData> _templateGestureClips;

        private float _gestureTimer;
        private float _listeningIntensity;
        private bool _isHeadpatStroking;
        private Vector2 _headpatStrokeDelta;
        private Vector2 _windowDragVelocityPxPerSec;

        private Camera _overlaySsaaCamera;
        private RenderTexture _overlaySsaaHdrRt;
        private int _savedMainCamCullingMask = -1;
        private bool _hasSavedMainCamCullingMask;
        private bool _isRenderingOverlaySsaa;

        private bool _hasCameraInitialized;
        private Vector3 _camGoalPos = new Vector3(0f, 1.24f, 1.58f);
        private Vector3 _camGoalTarget = new Vector3(0f, 1.16f, 0f);
        private Vector3 _camCurrentTarget = new Vector3(0f, 1.16f, 0f);
        private Vector3 _camPosVelocity;
        private Vector3 _camTargetVelocity;

        private bool _isOverlayMode;
        private bool _studioPoseActivated;

        public string CurrentEmotion => currentEmotion;
        public string CurrentGesture => currentGesture;
        public string CurrentCameraPreset => currentCameraPreset;
        public string CurrentEnvironmentPreset => currentEnvironmentPreset;
        public string CurrentBackdropPreset => backdropController != null
            ? backdropController.ActivePresetId
            : MiyukiBackdropController.NormalizePresetName(currentBackdropPreset);
        public string CurrentWorkPeriod => environmentDirector != null
            ? environmentDirector.CurrentWorkPeriodName
            : currentWorkPeriod;
        public string CurrentWeatherPreset => environmentDirector != null
            ? environmentDirector.CurrentWeatherPresetName
            : currentWeatherPreset;
        public string CurrentLiveliness => InteractionLivelinessProfile.Normalize(currentLiveliness);
        public MiyukiBackdropController BackdropController => backdropController;
        public MiyukiEnvironmentDirector EnvironmentDirector => environmentDirector;
        public MiyukiCameraDirector CameraDirector => cameraDirector;
        public MiyukiActivityController ActivityController => activityController;
        public MiyukiWardrobeController WardrobeController => wardrobeController;
        public MiyukiDanceController DanceController => danceController;
        public MiyukiContactShadow ContactShadow => contactShadow;
        public AvatarRenderStyleMode ActiveRenderStyleMode => _activeRenderStyleMode;
        public ResolvedAvatarRenderProfile ActiveRenderProfile => _activeRenderProfile;
        public AvatarStyleDetectionReport LastStyleDetectionReport => _lastStyleDetectionReport;
        public string CurrentRenderStyle => AvatarStyleProfileHelper.NormalizeMode(currentRenderStyle);
        public MiyukiIblProbeController IblProbeController => EnsureIblProbeController();
        public AvatarCalibrationProfile ActiveCalibrationProfile => _activeCalibrationProfile;
        public float RoomRealismBlend => _roomRealismBlend;
        public bool IsDesktopOverlayMode => _isOverlayMode;
        public float RestHipsHeightMeters => PoseCompositor.RestHipsHeightMeters;
        public bool IsSpeaking => isSpeaking;
        public bool IsListening => isListening;
        public float ListeningIntensity => _listeningIntensity;
        public bool IsThinking => isThinking;
        public bool IsOverlayMode => _isOverlayMode;
        public bool IsArPassthrough => isArPassthrough;
        public bool IsSeatedMode => isSeatedMode;
        public bool IsRuntimeArmIkActive => isSeatedMode && ikController != null;
        public float CurrentHeadpatDynamicsWeight => PoseCompositor.HeadpatDynamicsWeight;
        public float CurrentHeadpatSquintWeight => PoseCompositor.HeadpatDynamicsWeight * 0.48f;
        public float CurrentHeadpatBlushWeight => PoseCompositor.HeadpatDynamicsWeight * 0.65f;
        public float CurrentCoupledJawOpenWeight => ExpressionController.CurrentCoupledJawOpenWeight;
        public float CurrentCoupledCheekSmileWeight => ExpressionController.CurrentCoupledCheekSmileWeight;
        public RenderTexture OverlaySsaaRenderTexture => _overlaySsaaHdrRt;
        public Camera OverlaySsaaCamera => _overlaySsaaCamera;
        public MiyukiIkController IkController => ikController;
        public Vrm10Instance ActiveVrmInstance => vrmInstance;
        public Transform HeadBone => PoseCompositor.HeadBone;
        public Transform UpperChestBone => PoseCompositor.UpperChestBone;
        public Camera MainCamera => mainCamera;
        public GameObject AvatarRoot => avatarRoot != null ? avatarRoot : gameObject;
        public GameObject AvatarRootGameObject => AvatarRoot;
        public IReadOnlyList<GestureClipData> GestureClipTemplates =>
            (_templateGestureClips != null ? _templateGestureClips : gestureClips);
        public float GestureBlendProgress => PoseCompositor.GestureBlendProgress;
        public float GestureBlendWeightEased => PoseCompositor.GestureBlendWeightEased;

        private void Awake()
        {
            ExpressionController.InitializeEmotionWeights(currentEmotion);
            CacheTemplateClipsIfNeeded();
            ResolveReferences();
            CaptureRestPoses();
            BuildGestureLookup();
        }

        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += HandleBeginCameraRendering;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= HandleBeginCameraRendering;
            Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive, 0f);
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= HandleBeginCameraRendering;
            ReleaseOverlaySsaaResources();
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
        }

        private void Start()
        {
            if (backdropController != null)
            {
                currentBackdropPreset = backdropController.ActivePresetId;
            }
            ApplyEnvironmentPreset(currentEnvironmentPreset, immediate: true);
            ApplyCameraPreset(currentCameraPreset, immediate: true);
            ActivateGestureClip(currentGesture, crossFade: false);
            if (_isOverlayMode)
            {
                SetDesktopOverlayMode(true);
            }
        }

        private void Update()
        {
            if (_gestureTimer > 0f)
            {
                _gestureTimer -= Time.deltaTime;
                if (_gestureTimer <= 0f && !string.Equals(currentGesture, "Idle", StringComparison.OrdinalIgnoreCase))
                {
                    SetGesture("Idle", 0f);
                }
            }
        }

        private void LateUpdate()
        {
            // Animator stays enabled because UniVRM10/Unity uses its Humanoid Avatar bone map
            // and T-pose metadata; MiyukiUnityBridge explicitly restores rest poses and writes all
            // active gesture, dance, IK, and gaze transforms here after Animator evaluation.
            float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
            Transform rootTf = AvatarRoot.transform;

            PoseCompositor.EnsureTouchSpringColliderReconstructedIfReady(vrmInstance, IsVrmRuntimeReady());
            PoseCompositor.RestoreRestPoses();
            bool dancing = danceController != null && danceController.IsDanceActive;
            if (dancing)
            {
                danceController.StepDancePose(dt);
            }
            else
            {
                PoseCompositor.EvaluateGesturePose(
                    dt,
                    rootTf,
                    CurrentLiveliness,
                    isSeatedMode,
                    isSpeaking,
                    isListening,
                    _listeningIntensity,
                    isThinking,
                    _isHeadpatStroking,
                    _headpatStrokeDelta,
                    _windowDragVelocityPxPerSec);
                PoseCompositor.ApplySeatedLowerBodyPoseIfActive(rootTf, characterAnimator, isSeatedMode, currentGesture);
                PoseCompositor.EvaluateRuntimeSeatedArmIk(dt, ikController, isSeatedMode, currentGesture);
                PoseCompositor.ApplyLookAtOverlay(dt, rootTf, ikController, CurrentLiveliness, isThinking);
                ExpressionController.ApplyAsmrEyeGazeOverlay(characterAnimator, PoseCompositor);
                PoseCompositor.StepHeadpatDynamics(dt, currentGesture, _isHeadpatStroking, _headpatStrokeDelta);
                danceController?.ApplySeatedMusicGrooveOverlay(dt);
                ExpressionController.StepExpressionBlending(dt, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes);
                ExpressionController.StepSaccadeMicroBlinkOverlay(ikController, currentEmotion, vrmInstance, characterMesh, characterMeshes);
                ExpressionController.StepVisemeCoarticulation(dt, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes);
                ExpressionController.ApplyCoupledJawAndHeadSyllableMotion(PoseCompositor);
                ExpressionController.StepMicroAndDrapeExpressions(isSeatedMode, PoseCompositor.HeadpatDynamicsWeight, vrmInstance, characterMesh, characterMeshes);
            }
            UpdateContactShadowsPublic();
            PoseCompositor.StepTouchSpringColliderPosition(dt);
            PoseCompositor.StepSeatedStageColliders(rootTf, isSeatedMode);
            StepCameraTransition(dt);
            StepLightingTransition(dt);
            ShaderGlobals.UpdateGlobals(dt, rootTf, PoseCompositor.HeadBone, ExpressionController.HappyWeight, PoseCompositor.ElapsedDynamicsTime, PoseCompositor);

            // Decay transient drag velocity so release settles smoothly
            _windowDragVelocityPxPerSec = Vector2.Lerp(_windowDragVelocityPxPerSec, Vector2.zero, 1f - Mathf.Exp(-10f * dt));
        }

        private void CacheTemplateClipsIfNeeded()
        {
            if (_templateGestureClips != null || gestureClips == null || gestureClips.Count == 0) return;

            _templateGestureClips = new List<GestureClipData>(gestureClips.Count);
            for (int i = 0; i < gestureClips.Count; i++)
            {
                GestureClipData src = gestureClips[i];
                if (src == null) continue;

                var clone = new GestureClipData
                {
                    name = src.name,
                    duration = src.duration,
                    loop = src.loop,
                    includesLowerBodyPose = src.includesLowerBodyPose,
                    tracks = new List<BonePoseTrack>(src.tracks != null ? src.tracks.Count : 0)
                };

                if (src.tracks != null)
                {
                    for (int t = 0; t < src.tracks.Count; t++)
                    {
                        BonePoseTrack tr = src.tracks[t];
                        if (tr == null) continue;

                        clone.tracks.Add(new BonePoseTrack
                        {
                            humanoidBone = tr.humanoidBone,
                            boneTransform = tr.boneTransform,
                            times = tr.times != null ? (float[])tr.times.Clone() : Array.Empty<float>(),
                            rotations = tr.rotations != null ? (Quaternion[])tr.rotations.Clone() : Array.Empty<Quaternion>(),
                            characterRotations = tr.characterRotations != null ? (Quaternion[])tr.characterRotations.Clone() : Array.Empty<Quaternion>(),
                            localPositions = tr.localPositions != null ? (Vector3[])tr.localPositions.Clone() : null
                        });
                    }
                }

                _templateGestureClips.Add(clone);
            }
        }

        public void ResolveReferences()
        {
            PoseCompositor.InvalidateTPoseCache();
            GameObject targetRoot = AvatarRoot;

            if (characterAnimator == null) characterAnimator = targetRoot.GetComponentInChildren<Animator>(true);
            if (vrmInstance == null) vrmInstance = targetRoot.GetComponentInChildren<Vrm10Instance>(true);

            if (characterMeshes == null || characterMeshes.Length == 0)
            {
                characterMeshes = targetRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            }

            if (characterMesh == null && characterMeshes != null && characterMeshes.Length > 0)
            {
                characterMesh = SelectPrimaryFaceMesh(characterMeshes);
            }

            if (ikController == null)
            {
                ikController = GetComponentInChildren<MiyukiIkController>(true)
                    ?? targetRoot.GetComponentInChildren<MiyukiIkController>(true);
            }

            if (mainCamera == null) mainCamera = Camera.main;
            if (studioVolume == null) studioVolume = FindAnyObjectByType<Volume>();
            if (backdropController == null) backdropController = FindAnyObjectByType<MiyukiBackdropController>();
            if (studioBackdrop == null && backdropController != null) studioBackdrop = backdropController.gameObject;
            if (environmentDirector == null) environmentDirector = FindAnyObjectByType<MiyukiEnvironmentDirector>();
            if (cameraDirector == null) cameraDirector = GetComponent<MiyukiCameraDirector>() ?? FindAnyObjectByType<MiyukiCameraDirector>();
            if (activityController == null) activityController = GetComponent<MiyukiActivityController>() ?? FindAnyObjectByType<MiyukiActivityController>();
            if (wardrobeController == null) wardrobeController = GetComponent<MiyukiWardrobeController>() ?? FindAnyObjectByType<MiyukiWardrobeController>();
            if (danceController == null) danceController = GetComponent<MiyukiDanceController>() ?? FindAnyObjectByType<MiyukiDanceController>();
            if (contactShadow == null)
            {
                contactShadow = GetComponent<MiyukiContactShadow>();
                if (contactShadow == null) contactShadow = FindAnyObjectByType<MiyukiContactShadow>();
                if (contactShadow == null) contactShadow = gameObject.AddComponent<MiyukiContactShadow>();
            }

            RebindHumanoidBoneReferences();
            EnsureIblProbeController();
            if (_activeRenderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr)
            {
                SetAvatarRenderStyle(currentRenderStyle);
            }
            else
            {
                ApplyAnimeMToonPolish(targetRoot);
            }
            ExpressionController.EnsureVrmExpressionCache(vrmInstance);
            wardrobeController?.ApplyWardrobeVisibilityImmediate();
            PoseCompositor.EnsureTouchSpringCollider(vrmInstance);
            ikController?.RebindCharacter(targetRoot.transform, characterAnimator, PoseCompositor.HeadBone);
        }

        /// <summary>
        /// Rebinds the bridge onto a newly loaded or fallback avatar hierarchy (for runtime VRM hot-swap).
        /// </summary>
        public void RebindAvatarRoot(GameObject newAvatarRoot, Vrm10Instance newVrm, List<GestureClipData> rebuiltClips)
        {
            CacheTemplateClipsIfNeeded();
            ExpressionController.InvalidateCaches();

            avatarRoot = newAvatarRoot != null ? newAvatarRoot : gameObject;
            vrmInstance = newVrm != null ? newVrm : avatarRoot.GetComponentInChildren<Vrm10Instance>(true);
            characterAnimator = avatarRoot.GetComponentInChildren<Animator>(true);
            characterMeshes = avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            characterMesh = SelectPrimaryFaceMesh(characterMeshes);

            gestureClips = rebuiltClips ?? new List<GestureClipData>();

            RebindHumanoidBoneReferences();
            ApplyAnimeMToonPolish(avatarRoot);
            ExpressionController.EnsureVrmExpressionCache(vrmInstance);
            wardrobeController?.RebindAvatarRoot(avatarRoot);
            PoseCompositor.EnsureTouchSpringCollider(vrmInstance);
            CaptureRestPoses();
            BuildGestureLookup();

            PoseCompositor.ResetDynamics();
            ikController?.RebindCharacter(avatarRoot.transform, characterAnimator, PoseCompositor.HeadBone);
            PoseCompositor.ResetActiveClipState();

            ActivateGestureClip(currentGesture, crossFade: false);
            SetExpression(currentEmotion);
            SetBodyProportions(ExpressionController.CurrentBust, ExpressionController.CurrentWaist, ExpressionController.CurrentHip, ExpressionController.CurrentThigh);
            SetBlinkWeight(ExpressionController.CurrentBlinkWeight);
        }

        private static SkinnedMeshRenderer SelectPrimaryFaceMesh(SkinnedMeshRenderer[] meshes)
        {
            if (meshes == null || meshes.Length == 0) return null;
            for (int i = 0; i < meshes.Length; i++)
            {
                if (meshes[i] != null && meshes[i].name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return meshes[i];
                }
            }
            return meshes[0];
        }

        public void CaptureRestPoses()
        {
            if (_hipsBone != null)
            {
                PoseCompositor.HipsBone = _hipsBone;
            }
            if (_hipsBone == null || PoseCompositor.HeadBone == null)
            {
                RebindHumanoidBoneReferences();
            }

            _extraTrackTransformsScratch.Clear();
            if (gestureClips != null)
            {
                Transform rootTf = AvatarRoot.transform;
                for (int c = 0; c < gestureClips.Count; c++)
                {
                    GestureClipData clip = gestureClips[c];
                    if (clip?.tracks == null) continue;
                    for (int t = 0; t < clip.tracks.Count; t++)
                    {
                        BonePoseTrack tr = clip.tracks[t];
                        if (tr == null) continue;
                        if (tr.boneTransform != null)
                        {
                            _extraTrackTransformsScratch.Add(tr.boneTransform);
                        }
                        else if (!string.IsNullOrEmpty(tr.humanoidBone))
                        {
                            Transform resolved = PoseCompositor.ResolveBoneByHumanoidName(rootTf, characterAnimator, vrmInstance, tr.humanoidBone);
                            if (resolved != null) _extraTrackTransformsScratch.Add(resolved);
                        }
                    }
                }
            }

            Transform avatarRootTf = AvatarRoot.transform;
            PoseCompositor.CaptureRestPoses(avatarRootTf, characterAnimator, vrmInstance, _extraTrackTransformsScratch);
            _hipsBone = PoseCompositor.HipsBone;

            _restPoses.Clear();
            IReadOnlyList<MiyukiBoneRestPose> captured = PoseCompositor.RestPoses;
            for (int i = 0; i < captured.Count; i++)
            {
                _restPoses.Add(captured[i]);
            }

            if (PoseCompositor.HeadBone != null)
            {
                ShaderGlobals.SetHeadRest(Quaternion.Inverse(avatarRootTf.rotation) * PoseCompositor.HeadBone.rotation, true);
            }
            else
            {
                ShaderGlobals.ResetHeadRest();
            }
        }

        private void RebindHumanoidBoneReferences()
        {
            Transform rootTf = AvatarRoot.transform;
            if (_hipsBone != null)
            {
                PoseCompositor.HipsBone = _hipsBone;
            }
            PoseCompositor.RebindHumanoidBoneReferences(rootTf, characterAnimator, vrmInstance, ikController);
            _hipsBone = PoseCompositor.HipsBone;

            if (gestureClips == null) return;
            for (int c = 0; c < gestureClips.Count; c++)
            {
                GestureClipData clip = gestureClips[c];
                if (clip?.tracks == null) continue;

                for (int t = 0; t < clip.tracks.Count; t++)
                {
                    BonePoseTrack track = clip.tracks[t];
                    if (track == null || track.boneTransform != null) continue;
                    if (!string.IsNullOrEmpty(track.humanoidBone))
                    {
                        track.boneTransform = PoseCompositor.ResolveBoneByHumanoidName(rootTf, characterAnimator, vrmInstance, track.humanoidBone);
                    }
                }
            }
        }

        public static bool TryMapVrmBoneToUnity(string vrmBoneName, out HumanBodyBones unityBone)
        {
            return MiyukiAvatarPoseCompositor.TryMapVrmBoneToUnity(vrmBoneName, out unityBone);
        }

        private void BuildGestureLookup()
        {
            _runtimeGestureClips.Clear();
            if (gestureClips != null)
            {
                for (int i = 0; i < gestureClips.Count; i++)
                {
                    GestureClipData src = gestureClips[i];
                    if (src == null) continue;
                    var rtClip = new MiyukiRuntimeGestureClip
                    {
                        name = src.name,
                        duration = src.duration,
                        loop = src.loop,
                        includesLowerBodyPose = src.includesLowerBodyPose
                    };
                    if (src.tracks != null)
                    {
                        for (int t = 0; t < src.tracks.Count; t++)
                        {
                            BonePoseTrack tr = src.tracks[t];
                            if (tr == null) continue;
                            rtClip.tracks.Add(new MiyukiRuntimeBoneTrack
                            {
                                humanoidBone = tr.humanoidBone,
                                boneTransform = tr.boneTransform,
                                times = tr.times,
                                rotations = tr.rotations,
                                characterRotations = tr.characterRotations,
                                localPositions = tr.localPositions,
                                isFingerBone = MiyukiAvatarPoseCompositor.IsFingerBoneName(tr.humanoidBone),
                                isLimbBone = MiyukiAvatarPoseCompositor.IsLimbBoneName(tr.humanoidBone)
                            });
                        }
                    }
                    _runtimeGestureClips.Add(rtClip);
                }
            }
            PoseCompositor.BuildGestureLookup(_runtimeGestureClips);
        }

        // ---------------------------------------------------------------------
        // 1. SetExpression(emotion), TransitionExpression & Blink
        // ---------------------------------------------------------------------
        public void SetExpression(string emotion)
        {
            currentEmotion = ExpressionController.SetExpression(emotion, vrmInstance, characterMesh, characterMeshes);
        }

        /// <summary>
        /// Smoothly interpolates toward <paramref name="emotion"/> over subsequent LateUpdate frames.
        /// </summary>
        public void TransitionExpression(string emotion, float blendSeconds = 0.16f)
        {
            currentEmotion = ExpressionController.BeginTransitionExpression(emotion, blendSeconds);
        }

        /// <summary>
        /// Drives eye blink expression weight [0, 1]; skipped while happy or relaxed expressions are active.
        /// </summary>
        public void SetBlinkWeight(float weight01)
        {
            ExpressionController.SetBlinkWeight(weight01, currentEmotion, vrmInstance, characterMesh, characterMeshes);
        }

        // ---------------------------------------------------------------------
        // 2. SetGesture(gesture, durationSec)
        // ---------------------------------------------------------------------
        public void SetGesture(string gesture, float durationSec = 0f)
        {
            string clean = "Idle";
            if (!string.IsNullOrWhiteSpace(gesture))
            {
                string trimmed = gesture.Trim();
                foreach (string valid in ValidGestures)
                {
                    if (string.Equals(valid, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        clean = valid;
                        break;
                    }
                }
            }

            float safeDuration = 0f;
            if (!float.IsNaN(durationSec) && !float.IsInfinity(durationSec))
            {
                safeDuration = Mathf.Clamp(durationSec, 0f, 60f);
            }

            currentGesture = clean;
            _gestureTimer = safeDuration;

            if (characterAnimator != null && characterAnimator.runtimeAnimatorController != null)
            {
                characterAnimator.CrossFadeInFixedTime(clean, MiyukiAvatarPoseCompositor.GestureCrossFadeSeconds);
            }

            ActivateGestureClip(clean, crossFade: true);
        }

        private void ActivateGestureClip(string gestureName, bool crossFade)
        {
            if (PoseCompositor.GestureLookupCount == 0 && gestureClips != null && gestureClips.Count > 0)
            {
                BuildGestureLookup();
            }
            PoseCompositor.ActivateGestureClip(gestureName, isSeatedMode, crossFade);
        }

        public void NotifySeatedActivityWristTransition()
        {
            PoseCompositor.NotifySeatedActivityWristTransition(AvatarRoot.transform, ikController);
        }

        public bool TryGetGestureDuration(string clipName, out float duration)
        {
            if (PoseCompositor.GestureLookupCount == 0 && gestureClips != null && gestureClips.Count > 0)
            {
                BuildGestureLookup();
            }
            return PoseCompositor.TryGetGestureDuration(clipName, out duration);
        }

        public void EvaluateClipPoseImmediate(string clipName, float timeSec)
        {
            ResolveReferences();
            if (PoseCompositor.RestPoseCount == 0) CaptureRestPoses();
            if (PoseCompositor.GestureLookupCount == 0 && gestureClips != null && gestureClips.Count > 0) BuildGestureLookup();
            PoseCompositor.EvaluateClipPoseImmediate(AvatarRoot.transform, characterAnimator, clipName, timeSec, isSeatedMode, currentGesture);
        }

        // ---------------------------------------------------------------------
        // Dance & Seated Groove Helpers (Phases 13-14)
        // ---------------------------------------------------------------------
        public Vector3 GetHipsWorldPosition() => PoseCompositor.GetHipsWorldPosition(AvatarRoot.transform);

        public void RestoreRestPosesPublic()
        {
            if (PoseCompositor.RestPoseCount == 0) CaptureRestPoses();
            PoseCompositor.RestoreRestPoses();
        }

        public void SettleSpringBonesForPreviewPublic()
        {
#if UNITY_EDITOR
            SettleSpringBonesForEditModePreview();
#endif
        }

        public Transform GetHumanoidBoneTransform(HumanBodyBones boneId)
        {
            return PoseCompositor.GetHumanoidBoneTransform(boneId, characterAnimator, vrmInstance);
        }

        public void ApplyCharacterSpaceAdditiveDelta(HumanBodyBones boneId, float pitchDeg, float yawDeg, float rollDeg)
        {
            PoseCompositor.ApplyCharacterSpaceAdditiveDelta(AvatarRoot.transform, boneId, characterAnimator, vrmInstance, pitchDeg, yawDeg, rollDeg);
        }

        public void ApplyDanceHipsOffset(Vector3 hipsOffsetCharSpace)
        {
            if (_hipsBone != null) PoseCompositor.HipsBone = _hipsBone;
            PoseCompositor.ApplyDanceHipsOffset(AvatarRoot.transform, hipsOffsetCharSpace, characterAnimator, vrmInstance);
            _hipsBone = PoseCompositor.HipsBone;
        }

        public void ApplyDanceBoneNormalizedRotation(HumanBodyBones boneId, Quaternion normalizedCharRotation)
        {
            PoseCompositor.ApplyDanceBoneNormalizedRotation(boneId, normalizedCharRotation, characterAnimator, vrmInstance);
        }

        public void ResetHumanoidNonFingerBonesToVrmaTPose()
        {
            PoseCompositor.ResetHumanoidNonFingerBonesToVrmaTPose(AvatarRoot.transform, characterAnimator, vrmInstance);
        }

        public void ApplyVrmaHipsOffset(Vector3 hipsOffsetCharSpace)
        {
            if (_hipsBone != null) PoseCompositor.HipsBone = _hipsBone;
            PoseCompositor.ApplyVrmaHipsOffset(AvatarRoot.transform, hipsOffsetCharSpace, characterAnimator, vrmInstance);
            _hipsBone = PoseCompositor.HipsBone;
        }

        public void ApplyVrmaBoneNormalizedRotation(HumanBodyBones boneId, Quaternion normalizedCharRotation)
        {
            PoseCompositor.ApplyVrmaBoneNormalizedRotation(AvatarRoot.transform, boneId, normalizedCharRotation, characterAnimator, vrmInstance);
        }

        public static float EvaluateQuinticEase01(float u) => MiyukiAvatarPoseCompositor.EvaluateQuinticEase01(u);

        public bool CaptureCurrentDancePoseSnapshot(
            Dictionary<Transform, Quaternion> outBoneLocalRots,
            out Vector3 outHipsLocalPos)
        {
            if (PoseCompositor.RestPoseCount == 0) CaptureRestPoses();
            if (_hipsBone != null) PoseCompositor.HipsBone = _hipsBone;
            bool ok = PoseCompositor.CaptureCurrentDancePoseSnapshot(outBoneLocalRots, out outHipsLocalPos, characterAnimator, vrmInstance);
            _hipsBone = PoseCompositor.HipsBone;
            return ok;
        }

        public void BlendCurrentDancePoseFromSnapshot(
            Dictionary<Transform, Quaternion> fromBoneLocalRots,
            Vector3 fromHipsLocalPos,
            float linearProgress01,
            bool clampOverlayXZ = false,
            float maxOverlayXZ = 0.06f)
        {
            PoseCompositor.BlendCurrentDancePoseFromSnapshot(fromBoneLocalRots, fromHipsLocalPos, linearProgress01, clampOverlayXZ, maxOverlayXZ);
        }

        public void EvaluateBuiltInDanceClipAtTime(
            string clipName,
            float timeSec,
            bool clampOverlayXZ,
            float maxOverlayXZ)
        {
            if (PoseCompositor.RestPoseCount == 0) CaptureRestPoses();
            if (PoseCompositor.GestureLookupCount == 0 && gestureClips != null && gestureClips.Count > 0) BuildGestureLookup();
            PoseCompositor.EvaluateBuiltInDanceClipAtTime(clipName, timeSec, clampOverlayXZ, maxOverlayXZ);
        }

        public void ResetOverlayFootPlantState() => PoseCompositor.ResetOverlayFootPlantState();

        public void ApplyOverlayFootPlanting(float dt) => PoseCompositor.ApplyOverlayFootPlanting(dt, AvatarRoot.transform);

        public void EnsureDanceFeetAboveFloor(float clearanceMeters = 0.002f)
        {
            PoseCompositor.EnsureDanceFeetAboveFloor(AvatarRoot.transform, clearanceMeters);
            UpdateContactShadowsPublic();
        }

        public bool SampleActiveSpeechVisemesForDance(float dt, Dictionary<string, float> outWeights)
        {
            return ExpressionController.SampleActiveSpeechVisemesForDance(dt, outWeights, currentEmotion, isSpeaking, PoseCompositor);
        }

        public void ApplyDanceVrmaLookAt(LookAtInput? lookAt)
        {
            ExpressionController.ApplyDanceVrmaLookAt(lookAt, vrmInstance, PoseCompositor);
        }

        public void ApplyDanceFacialWeights(Dictionary<string, float> weights)
        {
            ExpressionController.ApplyDanceFacialWeights(weights, vrmInstance, characterMesh, characterMeshes);
        }

        public void ClearDanceFacialOverrides()
        {
            ExpressionController.ClearDanceFacialOverrides(currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes, PoseCompositor);
        }

        // ---------------------------------------------------------------------
        // 3. SetViseme(vowel, weight) & Coarticulation
        // ---------------------------------------------------------------------
        public void SetViseme(string vowel, float weight = 0.85f)
        {
            ExpressionController.SetViseme(vowel, weight, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes);
        }

        /// <summary>
        /// Sets the active speech viseme goal for asymmetric coarticulation blending (40ms attack / 85ms release).
        /// </summary>
        public void SetCoarticulatedVisemeTarget(string vowel, float weight = 0.85f)
        {
            ExpressionController.SetCoarticulatedVisemeTarget(vowel, weight);
        }

        // ---------------------------------------------------------------------
        // 4. SetSpeaking(speaking)
        // ---------------------------------------------------------------------
        public void SetSpeaking(bool speaking)
        {
            isSpeaking = speaking;
            if (characterAnimator != null)
            {
                characterAnimator.SetBool("IsSpeaking", isSpeaking);
            }
            ExpressionController.OnSpeakingChanged(isSpeaking, currentEmotion, vrmInstance, characterMesh, characterMeshes);
        }

        public void SetSpeaking(string speaking)
        {
            bool val = false;
            if (!string.IsNullOrWhiteSpace(speaking))
            {
                string trimmed = speaking.Trim();
                val = bool.TryParse(trimmed, out bool parsed) ? parsed : (trimmed == "1");
            }
            SetSpeaking(val);
        }

        // ---------------------------------------------------------------------
        // 5. SetBodyProportions(bust, waist, hip, thigh)
        // ---------------------------------------------------------------------
        public void SetBodyProportions(float bust, float waist, float hip, float thigh)
        {
            ExpressionController.SetBodyProportions(bust, waist, hip, thigh, characterMesh, characterMeshes);
        }

        /// <summary>
        /// Drives one of the 5 Character 2.0 micro-expressions (cheekBlush, softCatSmile, sleepyHalfLid, curiousPout, yawnOpen).
        /// </summary>
        public void SetMicroExpression(string expressionName, float weight01)
        {
            ExpressionController.SetMicroExpression(expressionName, weight01, vrmInstance, characterMesh, characterMeshes);
        }

        public void ClearMicroExpressions()
        {
            ExpressionController.ClearMicroExpressions(vrmInstance, characterMesh, characterMeshes, characterAnimator, PoseCompositor);
        }

        /// <summary>
        /// Drives subtle upward eye gaze and close-range convergence during ASMR desk-rest.
        /// </summary>
        public void SetAsmrEyeGaze(float upWeight01, float convergenceDeg = 1.6f)
        {
            ExpressionController.SetAsmrEyeGaze(upWeight01, convergenceDeg, vrmInstance, characterMesh, characterMeshes, characterAnimator, PoseCompositor);
        }

        /// <summary>
        /// Sets seated cloth corrective blendshape weights (Sit_Chair_Drape, Lean_Desk_Drape).
        /// </summary>
        public void SetSeatedDrapeWeights(float sitChairWeight01, float leanDeskWeight01 = 0f)
        {
            ExpressionController.SetSeatedDrapeWeights(sitChairWeight01, leanDeskWeight01, vrmInstance, characterMesh, characterMeshes);
        }

        public void RefreshDrapeAndBodyMorphs()
        {
            ExpressionController.RefreshDrapeAndBodyMorphs(vrmInstance, characterMesh, characterMeshes);
        }

        public void TriggerWardrobeShimmerPulse(float durationSec = 0.35f)
        {
            ShaderGlobals.TriggerWardrobeShimmerPulse(durationSec);
        }

        /// <summary>
        /// Enables or disables Miyuki's ergonomic seated posture (used in CozyStudyDesk preset).
        /// </summary>
        public void SetSeatedMode(bool seated)
        {
            if (isSeatedMode == seated) return;
            isSeatedMode = seated;
            ExpressionController.OnSeatedModeChanged(seated, vrmInstance, characterMesh, characterMeshes);
            if (seated && string.Equals(currentGesture, "Idle", StringComparison.OrdinalIgnoreCase) &&
                PoseCompositor.HasGestureClip("Seated_Idle_Breathe"))
            {
                PoseCompositor.ResetDynamics();
                ActivateGestureClip("Seated_Idle_Breathe", crossFade: false);
                EvaluateClipPoseImmediate("Seated_Idle_Breathe", 0f);
            }
            else if (!seated && currentGesture != null &&
                     (currentGesture.StartsWith("Seated_", StringComparison.OrdinalIgnoreCase) ||
                      currentGesture.StartsWith("Desk_", StringComparison.OrdinalIgnoreCase)))
            {
                PoseCompositor.ResetDynamics();
                currentGesture = "Idle";
                ActivateGestureClip("Idle", crossFade: false);
                EvaluateClipPoseImmediate("Idle", 0f);
            }
            else if (!seated && PoseCompositor.ActiveClipIncludesLowerBodyPose)
            {
                PoseCompositor.ResetDynamics();
                currentGesture = "Idle";
                ActivateGestureClip("Idle", crossFade: false);
                EvaluateClipPoseImmediate("Idle", 0f);
            }
            if (Application.isPlaying && IsVrmRuntimeReady())
            {
                vrmInstance.Runtime?.SpringBone?.ReconstructSpringBone();
            }
            if (danceController == null || !danceController.IsDanceActive)
            {
                ApplyCameraPreset(currentCameraPreset, immediate: !Application.isPlaying || !_hasCameraInitialized);
            }
        }

#if UNITY_EDITOR
        public void ApplyEditorPreviewPosture()
        {
            if (Application.isPlaying) return;
            ResolveReferences();
            if (PoseCompositor.RestPoseCount == 0)
            {
                CaptureRestPoses();
            }
            RebindHumanoidBoneReferences();
            if (PoseCompositor.GestureLookupCount == 0 && gestureClips != null && gestureClips.Count > 0)
            {
                BuildGestureLookup();
            }
            PoseCompositor.RestoreRestPoses();
            bool appliedLowerBodyClip = PoseCompositor.ApplyEditorPreviewClipFirstFrame(isSeatedMode);
            if (isSeatedMode && !appliedLowerBodyClip)
            {
                PoseCompositor.ApplySeatedLowerBodyPoseIfActive(AvatarRoot.transform, characterAnimator, isSeatedMode, currentGesture);
            }
            ExpressionController.ApplyEditorPreviewExpressions(isSeatedMode, vrmInstance, characterMesh, characterMeshes);
            SettleSpringBonesForEditModePreview();
            UpdateContactShadowsPublic();
            ShaderGlobals.UpdateGlobals(0f, AvatarRoot.transform, PoseCompositor.HeadBone, ExpressionController.HappyWeight, PoseCompositor.ElapsedDynamicsTime, PoseCompositor);
        }
#endif

        // ---------------------------------------------------------------------
        // 6. SetCameraPreset(preset)
        // ---------------------------------------------------------------------
        public void SetCameraPreset(string preset)
        {
            string clean = "upper";
            if (!string.IsNullOrWhiteSpace(preset))
            {
                string trimmed = preset.Trim();
                foreach (string valid in ValidCameraPresets)
                {
                    if (string.Equals(valid, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        clean = valid;
                        break;
                    }
                }
            }
            currentCameraPreset = clean;
            ApplyCameraPreset(clean, immediate: !Application.isPlaying || !_hasCameraInitialized);
        }

        public void SetCameraView(string preset) => SetCameraPreset(preset);

        private void ApplyCameraPreset(string preset, bool immediate = false)
        {
            if (mainCamera == null) return;
            if (cameraDirector != null)
            {
                cameraDirector.SetView(preset, isSeatedMode, immediate);
                _hasCameraInitialized = true;
                return;
            }
            if (Application.isPlaying)
            {
                mainCamera.fieldOfView = 28f;
            }

            Vector3 pos;
            Vector3 target;

            switch (preset)
            {
                case "face":
                    pos = isSeatedMode ? new Vector3(0f, 1.095f, 0.72f) : new Vector3(0f, 1.44f, 0.88f);
                    target = isSeatedMode ? new Vector3(0f, 1.075f, -0.06f) : new Vector3(0f, 1.42f, 0f);
                    break;
                case "full":
                    pos = isSeatedMode ? new Vector3(0.42f, 1.14f, 2.74f) : new Vector3(0f, 0.86f, 3.92f);
                    target = isSeatedMode ? new Vector3(0f, 0.76f, 0.05f) : new Vector3(0f, 0.82f, 0f);
                    break;
                case "upper":
                default:
                    pos = isSeatedMode ? new Vector3(0f, 1.12f, 1.88f) : new Vector3(0f, 1.24f, 1.92f);
                    target = isSeatedMode ? new Vector3(0f, 0.92f, 0.06f) : new Vector3(0f, 1.18f, 0f);
                    break;
            }

            _camGoalPos = pos;
            _camGoalTarget = target;

            if (immediate || !Application.isPlaying)
            {
                _hasCameraInitialized = true;
                _camCurrentTarget = target;
                _camPosVelocity = Vector3.zero;
                _camTargetVelocity = Vector3.zero;
                mainCamera.transform.position = pos;
                mainCamera.transform.LookAt(target);
            }
        }

        private void StepCameraTransition(float dt)
        {
            if (danceController != null && danceController.IsDanceActive) return;
            if (cameraDirector != null)
            {
                cameraDirector.Step(dt);
                return;
            }
            if (mainCamera == null || !_hasCameraInitialized || dt <= 1e-6f) return;

            if ((mainCamera.transform.position - _camGoalPos).sqrMagnitude < 1e-7f &&
                (_camCurrentTarget - _camGoalTarget).sqrMagnitude < 1e-7f)
            {
                return;
            }

            const float smoothTime = 0.22f;
            mainCamera.transform.position = Vector3.SmoothDamp(
                mainCamera.transform.position,
                _camGoalPos,
                ref _camPosVelocity,
                smoothTime,
                Mathf.Infinity,
                dt);
            _camCurrentTarget = Vector3.SmoothDamp(
                _camCurrentTarget,
                _camGoalTarget,
                ref _camTargetVelocity,
                smoothTime,
                Mathf.Infinity,
                dt);
            mainCamera.transform.LookAt(_camCurrentTarget);
        }

        // ---------------------------------------------------------------------
        // 7. SetEnvironmentPreset(preset)
        // ---------------------------------------------------------------------
        public void SetEnvironmentPreset(string preset)
        {
            string clean = "Studio Dark";
            if (!string.IsNullOrWhiteSpace(preset))
            {
                string trimmed = preset.Trim();
                foreach (string valid in ValidEnvironmentPresets)
                {
                    if (string.Equals(valid, trimmed, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(valid.Replace(" ", "-"), trimmed, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(valid.Replace(" ", "_"), trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        clean = valid;
                        break;
                    }
                }
            }

            currentEnvironmentPreset = clean;
            ApplyEnvironmentPreset(clean, immediate: !Application.isPlaying || !LightRig.HasLightsInitialized);
        }

        private void ApplyEnvironmentPreset(string preset, bool immediate = false)
        {
            if (backdropController != null)
            {
                backdropController.SetMoodPreset(preset);
            }
            EnsureIblProbeController()?.EnsureForWorkPeriod(ResolveActiveWorkPeriodForIbl(), preset);

            LightRig.ApplyEnvironmentPreset(preset, keyLight, fillLight, rimLight, _isOverlayMode, immediate, out bool wantsArPassthrough);
            if (wantsArPassthrough)
            {
                SetPassthroughInternal(true);
            }
            else if (!_isOverlayMode)
            {
                SetPassthroughInternal(false);
            }

            if (string.Equals(preset, "Studio Dark", StringComparison.OrdinalIgnoreCase) &&
                environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                IsEnvironmentDirectorBackdrop(CurrentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
        }

        public void SetBackdropPreset(string preset)
        {
            _studioPoseActivated = true;
            string normalized = MiyukiBackdropController.NormalizePresetName(preset);
            currentBackdropPreset = normalized;
            if (backdropController == null)
            {
                backdropController = FindAnyObjectByType<MiyukiBackdropController>();
            }
            if (backdropController != null)
            {
                backdropController.SetPreset(normalized);
                backdropController.SetRoomRealismBlend(_roomRealismBlend);
            }
            if (environmentDirector != null && !isArPassthrough &&
                (string.Equals(normalized, "Modern Loft", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(normalized, "Cafe Window", StringComparison.OrdinalIgnoreCase)))
            {
                environmentDirector.ApplyImmediate();
            }
            if (cameraDirector != null && (danceController == null || !danceController.IsDanceActive) &&
                (string.Equals(normalized, "Modern Loft", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(normalized, "Cafe Window", StringComparison.OrdinalIgnoreCase)))
            {
                cameraDirector.SetView(CameraViewAngle.Standing, "upper", immediate: !Application.isPlaying);
            }
            if (environmentDirector != null && string.Equals(normalized, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase) && !_isOverlayMode && !isArPassthrough)
            {
                environmentDirector.ApplyImmediate();
            }
            SyncSeatedStateToActivePreset();
            if (_isOverlayMode || isArPassthrough || !string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
                Shader.SetGlobalVector("_MiyukiCharKeyDir", Vector4.zero);
            if (environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                IsEnvironmentDirectorBackdrop(CurrentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
        }

        public void SetWorkPeriod(string period, bool immediate = false)
        {
            WorkPeriod parsed = MiyukiEnvironmentDirector.ParseWorkPeriod(period);
            currentWorkPeriod = MiyukiEnvironmentDirector.ToWorkPeriodName(parsed);
            if (environmentDirector != null)
            {
                environmentDirector.SetWorkPeriod(parsed, immediate);
            }
            EnsureIblProbeController()?.EnsureForWorkPeriod(ResolveActiveWorkPeriodForIbl(), currentEnvironmentPreset);
        }

        public void SetWeatherPreset(string preset, bool immediate = false)
        {
            WeatherPreset parsed = MiyukiEnvironmentDirector.ParseWeatherPreset(preset);
            currentWeatherPreset = MiyukiEnvironmentDirector.ToWeatherPresetName(parsed);
            if (environmentDirector != null)
            {
                environmentDirector.SetWeatherPreset(parsed, immediate);
            }
        }

        public void SetActivity(string activity, bool syncCamera = false)
        {
            if (activityController != null)
            {
                activityController.SetActivity(activity, syncCamera);
            }
            else
            {
                SetGesture(MiyukiActivityController.ActivityToClipName(MiyukiActivityController.ParseActivity(activity)), 0f);
            }
        }

        public void SetAvatarRenderStyle(string mode)
        {
            AvatarRenderStyleMode parsedMode = AvatarStyleProfileHelper.ParseMode(mode);
            currentRenderStyle = AvatarStyleProfileHelper.ToConfigString(parsedMode);
            _activeRenderStyleMode = parsedMode;

            AvatarStyleDetectionReport report = AvatarStyleDetector.DetectRenderProfile(AvatarRoot, parsedMode);
            _lastStyleDetectionReport = report;
            _activeRenderProfile = report.ResolvedProfile;

            bool isPbr = report.ResolvedProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr;
            if (isPbr)
            {
                MiyukiPbrMaterialUtility.ApplySemiRealisticPbrProfile(AvatarRoot);
            }
            else
            {
                MiyukiPbrMaterialUtility.RestoreAnimeToonProfile(AvatarRoot);
            }

            MiyukiOutlineRenderFeature.SuppressOutlines = isPbr;
            EnsureIblProbeController().SetPbrIblActive(isPbr, ResolveActiveWorkPeriodForIbl(), currentEnvironmentPreset);
            ResolveUrpSetup()?.SetRenderStyleTonemappingOverride(report.ResolvedProfile);

            if (!isPbr && environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                IsEnvironmentDirectorBackdrop(CurrentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
        }

        public void ApplyAvatarCalibration(AvatarCalibrationProfile profile)
        {
            AvatarCalibrationProfile safe = profile != null ? profile.Clone() : new AvatarCalibrationProfile();
            _activeCalibrationProfile = safe;
            PoseCompositor.SetSeatHeightOffsetMeters(safe.seatHeightOffsetMeters);
            cameraDirector?.SetEyeLevelOffsetMeters(safe.eyeLevelOffsetMeters);
            activityController?.SetTeacupGripOffsetMeters(safe.teacupGripOffsetMeters);
        }

        public AvatarCalibrationProfile AutoCalibrateActiveAvatar()
        {
            AvatarCalibrationProfile detected = AvatarCalibrationProfile.AutoCalibrateFromAvatar(AvatarRoot, characterAnimator);
            ApplyAvatarCalibration(detected);
            return detected.Clone();
        }

        public void SetRoomRealismBlend(float blend01)
        {
            float clamped = (!float.IsNaN(blend01) && !float.IsInfinity(blend01)) ? Mathf.Clamp01(blend01) : 0f;
            _roomRealismBlend = clamped;
            if (backdropController != null)
            {
                backdropController.SetRoomRealismBlend(clamped);
            }
            else
            {
                Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", clamped);
            }
        }

        private MiyukiIblProbeController EnsureIblProbeController()
        {
            if (_iblProbeController == null)
            {
                _iblProbeController = GetComponent<MiyukiIblProbeController>();
                if (_iblProbeController == null)
                {
                    _iblProbeController = FindAnyObjectByType<MiyukiIblProbeController>();
                }
                if (_iblProbeController == null)
                {
                    _iblProbeController = gameObject.AddComponent<MiyukiIblProbeController>();
                }
            }
            environmentDirector?.ConfigureIblProbeController(_iblProbeController);
            return _iblProbeController;
        }

        private MiyukiUrpSetup ResolveUrpSetup()
        {
            if (_urpSetup == null)
            {
                _urpSetup = FindAnyObjectByType<MiyukiUrpSetup>();
            }
            return _urpSetup;
        }

        private WorkPeriod ResolveActiveWorkPeriodForIbl()
        {
            if (environmentDirector != null)
            {
                return environmentDirector.ResolvedWorkPeriod;
            }
            WorkPeriod parsed = MiyukiEnvironmentDirector.ParseWorkPeriod(currentWorkPeriod);
            if (parsed == WorkPeriod.Auto)
            {
                DateTime now = DateTime.Now;
                return MiyukiEnvironmentDirector.ResolveWorkPeriodForHour(now.Hour + now.Minute / 60f);
            }
            return parsed;
        }

        public void SetDeskKeepsake(string slotId, int totalFocusSessions = 0)
        {
            backdropController?.SetDeskKeepsake(slotId, totalFocusSessions);
        }

        public void SetDeskTeacupStyle(string styleId)
        {
            backdropController?.SetDeskTeacupStyle(styleId);
        }

        public bool SetDeskWallArt(string presetId, string customImagePath = null)
        {
            return backdropController != null && backdropController.SetDeskWallArt(presetId, customImagePath);
        }

        public void CycleBackdropPreset()
        {
            string cur = CurrentBackdropPreset;
            string next = string.Equals(cur, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase)
                ? "Anime Room"
                : (string.Equals(cur, "Anime Room", StringComparison.OrdinalIgnoreCase)
                    ? "Studio Stage"
                    : "Cozy Study Desk");
            SetBackdropPreset(next);
        }

        public void SyncSeatedStateToActivePresetPublic() => SyncSeatedStateToActivePreset();

        private void SyncSeatedStateToActivePreset()
        {
            if (danceController != null && danceController.IsDanceActive)
            {
                SetSeatedMode(false);
                return;
            }
            bool shouldSit = _studioPoseActivated && !_isOverlayMode && !isArPassthrough &&
                string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase);
            SetSeatedMode(shouldSit);
        }

        private void StepLightingTransition(float dt)
        {
            bool managedByEnvDirector = environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                IsEnvironmentDirectorBackdrop(CurrentBackdropPreset);
            LightRig.StepLightingTransition(dt, !managedByEnvDirector, keyLight, fillLight, rimLight);
        }

        private static bool IsEnvironmentDirectorBackdrop(string preset)
        {
            return string.Equals(preset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(preset, "Modern Loft", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(preset, "Cafe Window", StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------------------
        // 8. SetLookAtTarget(normX, normY, active) & Tactile/Attentive Extensions
        // ---------------------------------------------------------------------
        public void SetLookAtTarget(float normX, float normY, bool active)
        {
            float clampedX = (!float.IsNaN(normX) && !float.IsInfinity(normX)) ? Mathf.Clamp(normX, -1f, 1f) : 0f;
            float clampedY = (!float.IsNaN(normY) && !float.IsInfinity(normY)) ? Mathf.Clamp(normY, -1f, 1f) : 0f;
            ikController?.SetLookAtTarget(clampedX, clampedY, active);
        }

        public void SetLiveliness(string preset)
        {
            currentLiveliness = InteractionLivelinessProfile.Normalize(preset);
        }

        public void SetListening(bool listening, float intensity01 = 0.5f)
        {
            isListening = listening;
            _listeningIntensity = !listening
                ? 0f
                : (!float.IsNaN(intensity01) && !float.IsInfinity(intensity01) ? Mathf.Clamp01(intensity01) : 0.5f);
        }

        public void SetThinking(bool thinking)
        {
            isThinking = thinking;
        }

        public void SetHeadpatStrokeState(bool active, Vector2 strokeNormDelta)
        {
            _isHeadpatStroking = active;
            _headpatStrokeDelta = active
                ? new Vector2(
                    float.IsNaN(strokeNormDelta.x) || float.IsInfinity(strokeNormDelta.x) ? 0f : Mathf.Clamp(strokeNormDelta.x, -1f, 1f),
                    float.IsNaN(strokeNormDelta.y) || float.IsInfinity(strokeNormDelta.y) ? 0f : Mathf.Clamp(strokeNormDelta.y, -1f, 1f))
                : Vector2.zero;
        }

        public void SetWindowDragVelocity(Vector2 screenPxPerSec)
        {
            if (float.IsNaN(screenPxPerSec.x) || float.IsInfinity(screenPxPerSec.x) ||
                float.IsNaN(screenPxPerSec.y) || float.IsInfinity(screenPxPerSec.y))
            {
                return;
            }
            _windowDragVelocityPxPerSec = Vector2.ClampMagnitude(screenPxPerSec, 3500f);
        }

        public void SetTouchSpringWorldPoint(Vector3 worldPos, bool active)
        {
            PoseCompositor.SetTouchSpringWorldPoint(AvatarRoot.transform, worldPos, active);
        }

        public void SettleSpringBonesForEditModePreview(int steps = 48, float dt = 1f / 60f)
        {
            PoseCompositor.SettleSpringBonesForEditModePreview(AvatarRoot.transform, vrmInstance, isSeatedMode, steps, dt);
        }

        // ---------------------------------------------------------------------
        // 9. Desktop Overlay Mode & Passthrough
        // ---------------------------------------------------------------------
        public void SetDesktopOverlayMode(bool overlay)
        {
            _isOverlayMode = overlay;
            if (!overlay) _studioPoseActivated = true;
            isArPassthrough = overlay;

            if (mainCamera != null)
            {
                mainCamera.clearFlags = CameraClearFlags.SolidColor;
                mainCamera.backgroundColor = overlay
                    ? new Color(0f, 0f, 0f, 0f)
                    : new Color(0.031f, 0.047f, 0.082f, 1f);
                mainCamera.allowHDR = !overlay;
                mainCamera.allowMSAA = !overlay;

                var urpCam = mainCamera.GetComponent<UniversalAdditionalCameraData>();
                if (urpCam != null)
                {
                    urpCam.renderPostProcessing = !overlay;
                    urpCam.antialiasing = overlay
                        ? AntialiasingMode.None
                        : AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                    urpCam.antialiasingQuality = AntialiasingQuality.High;
                }

                if (Application.isPlaying)
                {
                    if (overlay)
                    {
                        if (!_hasSavedMainCamCullingMask)
                        {
                            _savedMainCamCullingMask = mainCamera.cullingMask;
                            _hasSavedMainCamCullingMask = true;
                        }
                        EnsureOverlaySsaaResources();
                        if (_overlaySsaaCamera != null && _overlaySsaaHdrRt != null)
                        {
                            // Main camera draws UI over the premultiplied 2x SSAA HDR composite
                            mainCamera.cullingMask = 1 << 5;
                        }
                    }
                    else
                    {
                        if (_hasSavedMainCamCullingMask)
                        {
                            mainCamera.cullingMask = _savedMainCamCullingMask;
                        }
                        Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive, 0f);
                    }
                }
            }

            bool hideBackdrop = overlay || string.Equals(currentEnvironmentPreset, "AR Desk Mode", StringComparison.OrdinalIgnoreCase);
            if (backdropController != null)
            {
                backdropController.SetArHidden(hideBackdrop);
            }
            if (studioBackdrop != null)
            {
                studioBackdrop.SetActive(!hideBackdrop);
            }

            if (shadowCatcherPlane != null)
            {
                shadowCatcherPlane.SetActive(false);
            }

            SyncSeatedStateToActivePreset();
            if (cameraDirector != null)
            {
                cameraDirector.SetOverlayFraming(overlay);
                bool isDancing = danceController != null && danceController.IsDanceActive;
                if (!isDancing)
                {
                    if (!overlay && isSeatedMode && cameraDirector.CurrentView == CameraViewAngle.Standing)
                    {
                        cameraDirector.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
                    }
                    else if (overlay && cameraDirector.CurrentView != CameraViewAngle.Standing)
                    {
                        cameraDirector.SetView(CameraViewAngle.Standing, "upper", immediate: true);
                    }
                }
            }
            if (_isOverlayMode || isArPassthrough || !string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
                Shader.SetGlobalVector("_MiyukiCharKeyDir", Vector4.zero);

            if (Application.isPlaying && LightRig.HasLightsInitialized)
            {
                ApplyEnvironmentPreset(currentEnvironmentPreset, immediate: true);
                if (environmentDirector != null && !overlay && !isArPassthrough &&
                    string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
                {
                    environmentDirector.ApplyImmediate();
                }
            }
            UpdateContactShadowsPublic();
            if (environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                IsEnvironmentDirectorBackdrop(CurrentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
        }

        public void UpdateContactShadowsPublic()
        {
            if (contactShadow == null) return;
            Transform rootTf = AvatarRoot != null ? AvatarRoot.transform : transform;
            bool isOverlayOrAr = _isOverlayMode || isArPassthrough;
            bool isDancing = danceController != null && danceController.IsDanceActive;
            contactShadow.UpdateContactShadows(
                rootTf,
                PoseCompositor.LeftFootBone,
                PoseCompositor.RightFootBone,
                PoseCompositor.LeftToesBone,
                PoseCompositor.RightToesBone,
                isOverlayOrAr,
                isSeatedMode && !isDancing,
                PoseCompositor.RestFootMinLocalY);
        }

        private void EnsureOverlaySsaaResources()
        {
            if (mainCamera == null || !Application.isPlaying) return;

            if (_overlaySsaaHdrRt == null || _overlaySsaaHdrRt.width != 920 || _overlaySsaaHdrRt.height != 1280)
            {
                if (_overlaySsaaHdrRt != null)
                {
                    _overlaySsaaHdrRt.Release();
                    Destroy(_overlaySsaaHdrRt);
                }
                var desc = new RenderTextureDescriptor(920, 1280)
                {
                    graphicsFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat,
                    depthBufferBits = 24,
                    msaaSamples = 4,
                    useMipMap = false,
                    autoGenerateMips = false
                };
                _overlaySsaaHdrRt = new RenderTexture(desc)
                {
                    name = "MiyukiOverlaySsaa920x1280_HDR",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                _overlaySsaaHdrRt.Create();
            }

            if (_overlaySsaaCamera == null)
            {
                Transform existing = mainCamera.transform.Find("MiyukiOverlaySsaaCamera");
                GameObject camGo = existing != null ? existing.gameObject : new GameObject("MiyukiOverlaySsaaCamera");
                if (existing == null)
                {
                    camGo.transform.SetParent(mainCamera.transform, false);
                }
                camGo.transform.localPosition = Vector3.zero;
                camGo.transform.localRotation = Quaternion.identity;

                _overlaySsaaCamera = camGo.GetComponent<Camera>();
                if (_overlaySsaaCamera == null)
                {
                    _overlaySsaaCamera = camGo.AddComponent<Camera>();
                }
                _overlaySsaaCamera.enabled = false;
            }

            _overlaySsaaCamera.clearFlags = CameraClearFlags.SolidColor;
            _overlaySsaaCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _overlaySsaaCamera.allowHDR = true;
            _overlaySsaaCamera.allowMSAA = true;
            _overlaySsaaCamera.fieldOfView = mainCamera.fieldOfView;
            _overlaySsaaCamera.nearClipPlane = mainCamera.nearClipPlane;
            _overlaySsaaCamera.farClipPlane = mainCamera.farClipPlane;
            int baseMask = _hasSavedMainCamCullingMask ? _savedMainCamCullingMask : mainCamera.cullingMask;
            _overlaySsaaCamera.cullingMask = baseMask & ~(1 << 5);

            var urpSsaa = _overlaySsaaCamera.GetComponent<UniversalAdditionalCameraData>();
            if (urpSsaa == null)
            {
                urpSsaa = _overlaySsaaCamera.gameObject.AddComponent<UniversalAdditionalCameraData>();
            }
            urpSsaa.renderType = CameraRenderType.Base;
            urpSsaa.renderPostProcessing = false;
            urpSsaa.antialiasing = AntialiasingMode.None;
            urpSsaa.requiresColorOption = CameraOverrideOption.Off;
            urpSsaa.requiresDepthOption = CameraOverrideOption.UsePipelineSettings;
        }

        private void HandleBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (!_isOverlayMode || !Application.isPlaying || _isRenderingOverlaySsaa) return;
            if (mainCamera == null || cam != mainCamera) return;

            EnsureOverlaySsaaResources();
            if (_overlaySsaaCamera == null || _overlaySsaaHdrRt == null) return;

            _isRenderingOverlaySsaa = true;
            try
            {
                _overlaySsaaCamera.fieldOfView = mainCamera.fieldOfView;
                _overlaySsaaCamera.nearClipPlane = mainCamera.nearClipPlane;
                _overlaySsaaCamera.farClipPlane = mainCamera.farClipPlane;
                int baseMask = _hasSavedMainCamCullingMask ? _savedMainCamCullingMask : ~0;
                _overlaySsaaCamera.cullingMask = baseMask & ~(1 << 5);
                _overlaySsaaCamera.targetTexture = _overlaySsaaHdrRt;
                _overlaySsaaCamera.Render();
                _overlaySsaaCamera.targetTexture = null;

                Shader.SetGlobalTexture(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaTex, _overlaySsaaHdrRt);
                Shader.SetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaTexelSize, new Vector4(1f / 920f, 1f / 1280f, 920f, 1280f));
                Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive, 1f);
            }
            finally
            {
                _isRenderingOverlaySsaa = false;
            }
        }

        private void ReleaseOverlaySsaaResources()
        {
            Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive, 0f);
            if (_overlaySsaaCamera != null)
            {
                _overlaySsaaCamera.targetTexture = null;
                Destroy(_overlaySsaaCamera.gameObject);
                _overlaySsaaCamera = null;
            }
            if (_overlaySsaaHdrRt != null)
            {
                _overlaySsaaHdrRt.Release();
                Destroy(_overlaySsaaHdrRt);
                _overlaySsaaHdrRt = null;
            }
        }

        public void SetArPassthrough(bool enabled)
        {
            isArPassthrough = enabled;
            SetPassthroughInternal(enabled);
        }

        public void SetArPassthrough(string enabled)
        {
            bool val = false;
            if (!string.IsNullOrWhiteSpace(enabled))
            {
                string trimmed = enabled.Trim();
                val = bool.TryParse(trimmed, out bool parsed) ? parsed : (trimmed == "1");
            }
            SetArPassthrough(val);
        }

        private void SetPassthroughInternal(bool enabled)
        {
            if (mainCamera != null)
            {
                mainCamera.clearFlags = CameraClearFlags.SolidColor;
                mainCamera.backgroundColor = enabled
                    ? new Color(0f, 0f, 0f, 0f)
                    : new Color(0.031f, 0.047f, 0.082f, 1f);
            }

            if (backdropController != null)
            {
                backdropController.SetArHidden(enabled);
            }
            if (studioBackdrop != null)
            {
                studioBackdrop.SetActive(!enabled);
            }

            if (shadowCatcherPlane != null)
            {
                shadowCatcherPlane.SetActive(enabled && !_isOverlayMode);
            }
            if (environmentDirector != null && !enabled && !_isOverlayMode &&
                string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
            {
                environmentDirector.ApplyImmediate();
            }
            SyncSeatedStateToActivePreset();
            if (_isOverlayMode || isArPassthrough || !string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
                Shader.SetGlobalVector("_MiyukiCharKeyDir", Vector4.zero);
            if (environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                IsEnvironmentDirectorBackdrop(CurrentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
        }

        // ---------------------------------------------------------------------
        // JSON Dispatcher & String Overloads (Bridge Contract v2 Parity)
        // ---------------------------------------------------------------------
        public void SetBodyProportionsJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return;
            try
            {
                var envelope = JsonUtility.FromJson<BodyProportionsPayload>(json);
                if (envelope != null)
                {
                    SetBodyProportions(envelope.bust, envelope.waist, envelope.hip, envelope.thigh);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiUnityBridge] SetBodyProportionsJson parsing failed: {ex.Message}");
            }
        }

        public void SetLookAtTargetJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return;
            try
            {
                var envelope = JsonUtility.FromJson<LookAtPayload>(json);
                if (envelope != null)
                {
                    SetLookAtTarget(envelope.normX, envelope.normY, envelope.active);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiUnityBridge] SetLookAtTargetJson parsing failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Unified JSON Command Dispatcher supporting envelopes:
        /// {"method": "setExpression", "args": {"emotion": "happy"}}
        /// </summary>
        public void DispatchCommand(string jsonEnvelope)
        {
            if (string.IsNullOrWhiteSpace(jsonEnvelope)) return;

            try
            {
                var header = JsonUtility.FromJson<CommandHeader>(jsonEnvelope);
                if (header == null || string.IsNullOrWhiteSpace(header.method)) return;

                string method = header.method.Trim().ToLowerInvariant();

                switch (method)
                {
                    case "setexpression":
                        var exprArgs = JsonUtility.FromJson<ExpressionArgsEnvelope>(jsonEnvelope);
                        SetExpression(exprArgs?.args?.emotion ?? exprArgs?.args?.value);
                        break;

                    case "setgesture":
                        var gestureArgs = JsonUtility.FromJson<GestureArgsEnvelope>(jsonEnvelope);
                        SetGesture(gestureArgs?.args?.gesture ?? "Idle", gestureArgs?.args?.durationSec ?? 0f);
                        break;

                    case "setviseme":
                        var visemeArgs = JsonUtility.FromJson<VisemeArgsEnvelope>(jsonEnvelope);
                        SetViseme(visemeArgs?.args?.vowel, visemeArgs?.args?.weight ?? 0.85f);
                        break;

                    case "setspeaking":
                        var speakArgs = JsonUtility.FromJson<SpeakingArgsEnvelope>(jsonEnvelope);
                        SetSpeaking(speakArgs?.args?.speaking ?? false);
                        break;

                    case "setbodyproportions":
                        var propArgs = JsonUtility.FromJson<BodyPropsArgsEnvelope>(jsonEnvelope);
                        if (propArgs?.args != null)
                        {
                            SetBodyProportions(propArgs.args.bust, propArgs.args.waist, propArgs.args.hip, propArgs.args.thigh);
                        }
                        break;

                    case "setcamerapreset":
                    case "setcameraview":
                        var camArgs = JsonUtility.FromJson<CameraArgsEnvelope>(jsonEnvelope);
                        SetCameraPreset(camArgs?.args?.preset);
                        break;

                    case "setenvironmentpreset":
                        var envArgs = JsonUtility.FromJson<EnvironmentArgsEnvelope>(jsonEnvelope);
                        SetEnvironmentPreset(envArgs?.args?.preset);
                        break;

                    case "setbackdroppreset":
                        var bgArgs = JsonUtility.FromJson<EnvironmentArgsEnvelope>(jsonEnvelope);
                        SetBackdropPreset(bgArgs?.args?.preset);
                        break;

                    case "setworkperiod":
                        var workArgs = JsonUtility.FromJson<WorkPeriodArgsEnvelope>(jsonEnvelope);
                        SetWorkPeriod(workArgs?.args?.period ?? workArgs?.args?.preset);
                        break;

                    case "setweatherpreset":
                        var weatherArgs = JsonUtility.FromJson<EnvironmentArgsEnvelope>(jsonEnvelope);
                        SetWeatherPreset(weatherArgs?.args?.preset);
                        break;

                    case "setactivity":
                        var actArgs = JsonUtility.FromJson<ActivityArgsEnvelope>(jsonEnvelope);
                        SetActivity(actArgs?.args?.activity, actArgs?.args?.syncCamera ?? false);
                        break;

                    case "setavatarrenderstyle":
                    case "setrenderstyle":
                        var styleArgs = JsonUtility.FromJson<RenderStyleArgsEnvelope>(jsonEnvelope);
                        SetAvatarRenderStyle(styleArgs?.args?.mode ?? styleArgs?.args?.style ?? styleArgs?.args?.preset);
                        break;

                    case "setlookattarget":
                        var lookArgs = JsonUtility.FromJson<LookAtArgsEnvelope>(jsonEnvelope);
                        if (lookArgs?.args != null)
                        {
                            SetLookAtTarget(lookArgs.args.normX, lookArgs.args.normY, lookArgs.args.active);
                        }
                        break;

                    case "setarpassthrough":
                        var arArgs = JsonUtility.FromJson<ArArgsEnvelope>(jsonEnvelope);
                        SetArPassthrough(arArgs?.args?.enabled ?? false);
                        break;

                    case "setliveliness":
                        var liveArgs = JsonUtility.FromJson<LivelinessArgsEnvelope>(jsonEnvelope);
                        SetLiveliness(liveArgs?.args?.preset);
                        break;

                    case "setlistening":
                        var listenArgs = JsonUtility.FromJson<ListeningArgsEnvelope>(jsonEnvelope);
                        SetListening(listenArgs?.args?.listening ?? false, listenArgs?.args?.intensity ?? 0.5f);
                        break;

                    case "setthinking":
                        var thinkArgs = JsonUtility.FromJson<ThinkingArgsEnvelope>(jsonEnvelope);
                        SetThinking(thinkArgs?.args?.thinking ?? false);
                        break;

                    default:
                        Debug.LogWarning($"[MiyukiUnityBridge] Unknown dispatch command method: {header.method}");
                        break;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiUnityBridge] DispatchCommand failed: {ex.Message}");
            }
        }

        private bool IsVrmRuntimeReady() => MiyukiFacialExpressionController.IsVrmRuntimeReady(vrmInstance);

        public static void ApplyAnimeMToonPolish(GameObject targetRoot) => MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(targetRoot);

        // ---------------------------------------------------------------------
        // Serialization DTOs
        // ---------------------------------------------------------------------
        [Serializable]
        private class CommandHeader
        {
            public string method;
        }

        [Serializable]
        public class BodyProportionsPayload
        {
            public float bust;
            public float waist;
            public float hip;
            public float thigh;
        }

        [Serializable]
        public class LookAtPayload
        {
            public float normX;
            public float normY;
            public bool active;
        }

        [Serializable]
        private class ExpressionArgsEnvelope
        {
            public ExpressionArgs args;
            [Serializable] public class ExpressionArgs { public string emotion; public string value; }
        }

        [Serializable]
        private class GestureArgsEnvelope
        {
            public GestureArgs args;
            [Serializable] public class GestureArgs { public string gesture; public float durationSec; }
        }

        [Serializable]
        private class VisemeArgsEnvelope
        {
            public VisemeArgs args;
            [Serializable] public class VisemeArgs { public string vowel; public float weight = 0.85f; }
        }

        [Serializable]
        private class SpeakingArgsEnvelope
        {
            public SpeakingArgs args;
            [Serializable] public class SpeakingArgs { public bool speaking; }
        }

        [Serializable]
        private class BodyPropsArgsEnvelope
        {
            public BodyProportionsPayload args;
        }

        [Serializable]
        private class CameraArgsEnvelope
        {
            public CameraArgs args;
            [Serializable] public class CameraArgs { public string preset; }
        }

        [Serializable]
        private class EnvironmentArgsEnvelope
        {
            public EnvironmentArgs args;
            [Serializable] public class EnvironmentArgs { public string preset; }
        }

        [Serializable]
        private class LookAtArgsEnvelope
        {
            public LookAtPayload args;
        }

        [Serializable]
        private class ArArgsEnvelope
        {
            public ArArgs args;
            [Serializable] public class ArArgs { public bool enabled; }
        }

        [Serializable]
        private class LivelinessArgsEnvelope
        {
            public LivelinessArgs args;
            [Serializable] public class LivelinessArgs { public string preset; }
        }

        [Serializable]
        private class ListeningArgsEnvelope
        {
            public ListeningArgs args;
            [Serializable] public class ListeningArgs { public bool listening; public float intensity = 0.5f; }
        }

        [Serializable]
        private class ThinkingArgsEnvelope
        {
            public ThinkingArgs args;
            [Serializable] public class ThinkingArgs { public bool thinking; }
        }

        [Serializable]
        private class WorkPeriodArgsEnvelope
        {
            public WorkPeriodArgs args;
            [Serializable] public class WorkPeriodArgs { public string period; public string preset; }
        }

        [Serializable]
        private class ActivityArgsEnvelope
        {
            public ActivityArgs args;
            [Serializable] public class ActivityArgs { public string activity; public bool syncCamera; }
        }

        [Serializable]
        private class RenderStyleArgsEnvelope
        {
            public RenderStyleArgs args;
            [Serializable] public class RenderStyleArgs { public string mode; public string style; public string preset; }
        }
    }
}

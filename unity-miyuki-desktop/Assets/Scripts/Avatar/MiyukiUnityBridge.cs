using System;
using System.Collections.Generic;
using UniGLTF.SpringBoneJobs.Blittables;
using UniVRM10;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Avatar
{
    /// <summary>
    /// Unified Avatar Controller for Shiba Miyuki Companion in Unity 6 URP.
    /// Runs at execution order 100 (after Animator and before UniVRM Vrm10Instance at 11000)
    /// so skeletal gesture evaluation and Look-At blending precede SpringBone physics.
    /// Delegates material polish, facial expression blending, skeletal pose composition, and
    /// 3-point light rig management to shared JoyfulPascal.Miyuki.Core subsystems.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public class MiyukiUnityBridge : MonoBehaviour, IMiyukiActivityBridgeHost, IMiyukiWardrobeBridgeHost, IMiyukiBridgeCommandTarget, IMiyukiReferencePoseSampler
    {
        public static readonly HashSet<string> ValidEmotions = MiyukiBridgeSharedHelpers.ValidEmotions;
        public static readonly HashSet<string> ValidGestures = MiyukiBridgeSharedHelpers.ValidGestures;
        public static readonly HashSet<string> ValidVisemes = MiyukiBridgeSharedHelpers.ValidVisemes;
        public static readonly HashSet<string> ValidCameraPresets = MiyukiBridgeSharedHelpers.ValidCameraPresets;
        public static readonly HashSet<string> ValidEnvironmentPresets = MiyukiBridgeSharedHelpers.ValidEnvironmentPresets;
        public static readonly HashSet<string> ValidBackdropPresets = MiyukiBridgeSharedHelpers.ValidBackdropPresets;
        public static readonly HashSet<string> ValidMicroExpressions = MiyukiBridgeSharedHelpers.ValidMicroExpressions;
        public static readonly HashSet<string> ValidLivelinessPresets = MiyukiBridgeSharedHelpers.ValidLivelinessPresets;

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
        private MiyukiTactilePlayController _tactilePlayController;
        private MiyukiCursorToyController _cursorToyController;
        private MiyukiInteractivePropController _interactivePropController;
        private MiyukiClickableRoomObjectController _clickableRoomObjectController;
        private MiyukiRoomNavigationController _roomNavigationController;
        private MiyukiRhythmCheerController _rhythmCheerController;
        private MiyukiHandPosePresentationController _handPoseController;
        private MiyukiHoloChalkBoardController _holoChalkBoardController;
        private MiyukiDeskWindowProjectionController _deskWindowProjectionController;
        private float _holoChalkGlanceRemainingSec;
        private Vector3 _holoChalkGlanceTargetWorld;
        private bool _isHoloChalkStorySuppressed;

        private MiyukiAvatarPoseCompositor PoseCompositor => _poseCompositor ??= new MiyukiAvatarPoseCompositor();
        private MiyukiFacialExpressionController ExpressionController => _expressionController ??= new MiyukiFacialExpressionController();
        private MiyukiLightRigController LightRig => _lightRig ??= new MiyukiLightRigController();
        private MiyukiCharacterShaderGlobals ShaderGlobals => _shaderGlobals ??= new MiyukiCharacterShaderGlobals();
        public MiyukiTactilePlayController TactilePlayController => _tactilePlayController ??= new MiyukiTactilePlayController();
        public MiyukiCursorToyController CursorToyController => EnsureCursorToyController();
        public MiyukiInteractivePropController InteractivePropController => EnsureInteractivePropController();
        public MiyukiClickableRoomObjectController ClickableRoomObjectController => EnsureClickableRoomObjectController();
        public MiyukiRoomNavigationController RoomNavigationController => EnsureRoomNavigationController();
        public MiyukiRhythmCheerController RhythmCheerController => EnsureRhythmCheerController();
        public MiyukiHandPosePresentationController HandPoseController => _handPoseController ??= new MiyukiHandPosePresentationController();
        public MiyukiHoloChalkBoardController HoloChalkBoardController => _holoChalkBoardController ??= new MiyukiHoloChalkBoardController();

        public event Action<CursorToyKind, Vector3, int> OnCursorToyCaught;
        public event Action<InteractivePropKind> OnInteractivePropHandedOff;
        public event Action<ClickableRoomObjectKind, string> OnRoomObjectInteracted;
        public event Action<DeskMemorySlotKind, Vector3> OnDeskMemorySlotInteracted;
        public event Action<RoomAnchorKind> OnRoomAnchorArrived;
        public event Action OnRadioRoomObjectToggled;
        public event Action<MiyukiFoleyKind, float> OnInteractiveFoleyRequested;

        public CursorToyKind ActiveCursorToy => _cursorToyController != null ? _cursorToyController.ActiveToy : CursorToyKind.None;
        public bool IsCursorToyActive => _cursorToyController != null && _cursorToyController.IsActive;
        public InteractivePropKind ActiveInteractiveProp => _interactivePropController != null ? _interactivePropController.ActiveProp : InteractivePropKind.None;
        public bool IsHoldingInteractiveProp => _interactivePropController != null && _interactivePropController.IsHoldingProp;
        public RoomAnchorKind CurrentRoomAnchor => _roomNavigationController != null ? _roomNavigationController.CurrentAnchor : RoomAnchorKind.Desk;
        public bool IsWalkingBetweenAnchors => _roomNavigationController != null && _roomNavigationController.IsNavigating;
        public bool IsRhythmCheerActive => _rhythmCheerController != null && _rhythmCheerController.IsActive;
        public MiyukiHandSignKind ActivePresentedHandSign => _handPoseController != null ? _handPoseController.ActiveSign : MiyukiHandSignKind.Neutral;
        public bool IsPresentingHandSign => _handPoseController != null && _handPoseController.IsActive;
        public bool IsHoloChalkBoardVisible => _holoChalkBoardController != null && _holoChalkBoardController.IsEffectivelyVisible;
        public MiyukiDeskWindowProjectionController DeskWindowProjectionController => _deskWindowProjectionController;
        public bool IsDeskWindow3DActive => _deskWindowProjectionController != null && _deskWindowProjectionController.IsProjectionApplied;
        public bool IsAsmrHeadRestActive =>
            PoseCompositor.IsAsmrHeadRestPoseActive ||
            (activityController != null && activityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest) ||
            string.Equals(CurrentGesture, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase);
        public SpeechArticulationFrame CurrentSpeechArticulationFrame => ExpressionController.CurrentSpeechArticulationFrame;
        public float WebcamSpeechDominance => ExpressionController.WebcamSpeechDominance;

        private MiyukiAvatarContext _avatarContext;
        private bool _hasExternalAvatarContext;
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
        private readonly Dictionary<string, float> _livePoseBlendedExprScratch = new Dictionary<string, float>(24, StringComparer.OrdinalIgnoreCase);

        private float _gestureTimer;
        private float _listeningIntensity;
        private bool _isHeadpatStroking;
        private Vector2 _headpatStrokeDelta;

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
        private bool _isPoseFrozen;
        private readonly Dictionary<Transform, Quaternion> _frozenBoneLocalRotations = new Dictionary<Transform, Quaternion>(64);
        private Vector3 _frozenHipsLocalPosition;
        private GroupDanceDirector _cachedGroupDanceDirector;

        private bool _hasPhotoLightingOverride;
        private float _photoKeyIntensity = 0.85f;
        private float _photoKeyYawDeg;
        private float _photoKeyPitchDeg;
        private float _photoRimIntensity = 0.58f;
        private Color _photoRimColor = Color.white;
        private float _photoAmbientIntensity = 0.56f;
        private bool _hasSavedPhotoLightingState;
        private Color _savedKeyLightColor = Color.white;
        private float _savedKeyLightIntensity = 0.85f;
        private Quaternion _savedKeyLightRotation = Quaternion.identity;
        private bool _savedKeyLightEnabled = true;
        private LightType _savedKeyLightType = LightType.Directional;
        private AmbientMode _savedAmbientMode = AmbientMode.Trilight;
        private Color _savedAmbientSky;
        private Color _savedAmbientEquator;
        private Color _savedAmbientGround;
        private Color _savedGlobalRimColor;
        private float _savedGlobalRimIntensity;
        private Color _savedGlobalFillColor;
        private bool _hasSplatLightingOverride;

        private ILivePoseOverrideProvider _livePoseOverrideProvider;
        private bool _wasLivePoseOverrideActive;
        private readonly Dictionary<string, float> _livePoseExprScratch = new Dictionary<string, float>(16, StringComparer.OrdinalIgnoreCase);
        private List<GestureClipData> _templateGestureClips;
        private Vector2 _windowDragVelocityPxPerSec;
        private bool _studioPoseActivated;

        private bool CanWriteGlobalState => MiyukiAvatarContext.CanWriteGlobals(_avatarContext);
        private bool IsPrimaryAvatarContext() => _avatarContext == null || _avatarContext.IsPrimaryAvatar;
        private bool CanMutateCamera => mainCamera != null && (IsPrimaryAvatarContext() || (_avatarContext != null && _avatarContext.MainCamera != null && !ReferenceEquals(mainCamera, Camera.main)));

        private bool HasOtherInitializedPrimaryBridge()
        {
            return FindPrimaryAvatarContextExcludingSelf() != null;
        }

        private MiyukiAvatarContext FindPrimaryAvatarContextExcludingSelf()
        {
            var bridges = FindObjectsByType<MiyukiUnityBridge>();
            for (int i = 0; i < bridges.Length; i++)
            {
                var other = bridges[i];
                if (other == null || ReferenceEquals(other, this)) continue;
                if (other._avatarContext != null && other._avatarContext.IsPrimaryAvatar)
                {
                    return other._avatarContext;
                }
            }
            return null;
        }

        public MiyukiAvatarContext AvatarContext => _avatarContext;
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
        public Animator CharacterAnimator => characterAnimator;
        public Transform HeadBone => PoseCompositor.HeadBone;
        public Transform UpperChestBone => PoseCompositor.UpperChestBone;
        public Camera MainCamera => mainCamera;
        public GameObject AvatarRootGameObject => AvatarRoot;
        public bool IsDesktopOverlayMode => _isOverlayMode;
        public GameObject AvatarRoot => avatarRoot != null ? avatarRoot : gameObject;
        public IReadOnlyList<GestureClipData> GestureClipTemplates =>
            (_templateGestureClips != null ? _templateGestureClips : gestureClips);
        public float GestureBlendProgress => PoseCompositor.GestureBlendProgress;
        public float GestureBlendWeightEased => PoseCompositor.GestureBlendWeightEased;
        public bool IsPoseFrozen => _isPoseFrozen;
        public bool HasPhotoLightingOverride => _hasPhotoLightingOverride;
        public bool HasSplatLightingOverride => _hasSplatLightingOverride;
        public ILivePoseOverrideProvider LivePoseOverrideProvider => _livePoseOverrideProvider;
        public int SpringBoneTickInterval => PoseCompositor != null ? PoseCompositor.SpringBoneTickInterval : 1;
        public void SetSpringBoneTickInterval(int interval) => PoseCompositor?.SetSpringBoneTickInterval(interval);
        public bool TryCopyReferenceUpperBodyRotations(Dictionary<HumanBodyBones, Quaternion> dst) =>
            PoseCompositor != null && PoseCompositor.TryCopyUpperBodyNormalizedRotations(dst, AvatarRoot != null ? AvatarRoot.transform : transform, characterAnimator, vrmInstance);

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
            if (CanWriteGlobalState)
            {
                Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive, 0f);
            }
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= HandleBeginCameraRendering;
            if (CanMutateCamera && _hasSavedMainCamCullingMask)
            {
                mainCamera.cullingMask = _savedMainCamCullingMask;
                _hasSavedMainCamCullingMask = false;
            }
            ReleaseOverlaySsaaResources();
            if (_cursorToyController != null)
            {
                _cursorToyController.OnToyCaught -= HandleCursorToyCaught;
                _cursorToyController.Dispose();
                _cursorToyController = null;
            }
            if (_interactivePropController != null)
            {
                _interactivePropController.OnPropHandedOff -= HandleInteractivePropHandedOff;
                _interactivePropController.OnFoleyRequested -= HandleInteractiveFoleyRequested;
                _interactivePropController.Dispose();
                _interactivePropController = null;
            }
            if (_clickableRoomObjectController != null)
            {
                _clickableRoomObjectController.OnRoomObjectInteracted -= HandleRoomObjectInteracted;
                _clickableRoomObjectController.OnRadioToggleOrSkipRequested -= HandleRadioRoomObjectToggled;
                _clickableRoomObjectController.OnFoleyRequested -= HandleInteractiveFoleyRequested;
                _clickableRoomObjectController.Dispose();
                _clickableRoomObjectController = null;
            }
            if (_roomNavigationController != null)
            {
                _roomNavigationController.OnAnchorArrived -= HandleRoomAnchorArrived;
                _roomNavigationController = null;
            }
            if (_rhythmCheerController != null)
            {
                _rhythmCheerController.Dispose();
                _rhythmCheerController = null;
            }
            _handPoseController?.Clear(immediate: true);
            _handPoseController = null;
            if (_holoChalkBoardController != null)
            {
                _holoChalkBoardController.Dispose();
                _holoChalkBoardController = null;
            }
            if (_deskWindowProjectionController != null)
            {
                _deskWindowProjectionController.ClearAndReset("Destroyed");
            }
            if (CanWriteGlobalState)
            {
                MiyukiOutlineRenderFeature.SuppressOutlines = false;
            }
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
            if (!_isPoseFrozen && _gestureTimer > 0f)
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
            // Restore unshifted base camera pose before dance/nav/camera SmoothDamp steps run.
            if (_deskWindowProjectionController != null)
            {
                _deskWindowProjectionController.RestoreBaseCameraPoseBeforeStep();
            }

            // Animator stays enabled because UniVRM10/Unity uses its Humanoid Avatar bone map
            // and T-pose metadata; MiyukiUnityBridge explicitly restores rest poses and writes all
            // active gesture, dance, IK, and gaze transforms here after Animator evaluation.
            float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
            Transform rootTf = AvatarRoot.transform;

            if (_isPoseFrozen)
            {
                bool frozenAsmr = PoseCompositor.IsAsmrHeadRestPoseActive ||
                                  (activityController != null && activityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest);
                RestoreFrozenBoneSnapshot();
                ExpressionController.StepExpressionBlending(dt, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes);
                ExpressionController.StepVisemeCoarticulation(dt, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes, frozenAsmr);
                ExpressionController.StepMicroAndDrapeExpressions(isSeatedMode, PoseCompositor.HeadpatDynamicsWeight, vrmInstance, characterMesh, characterMeshes);
                ApplyFrozenEyeGazeOverlay(rootTf);
                UpdateContactShadowsPublic();
                StepCameraTransition(dt);
                StepLightingTransition(dt);
                ShaderGlobals.UpdateGlobals(0f, rootTf, PoseCompositor.HeadBone, ExpressionController.HappyWeight, PoseCompositor.ElapsedDynamicsTime, PoseCompositor);
                ShaderGlobals.UpdateMicroDetailGlobals(0f, ExpressionController.EvaluateCurrentMicroDetailWeights());
                return;
            }

            PoseCompositor.EnsureTouchSpringColliderReconstructedIfReady(vrmInstance, IsVrmRuntimeReady());
            PoseCompositor.RestoreRestPoses();
            bool dancing = danceController != null && danceController.IsDanceActive;
            bool groupDancing = IsGroupDanceActiveInternal();
            bool isAsmrHeadRest = PoseCompositor.IsAsmrHeadRestPoseActive ||
                                  (activityController != null && activityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest);
            bool isRhythmActive = IsRhythmCheerActive && !groupDancing && !isAsmrHeadRest;
            _clickableRoomObjectController?.SetModeHidden(dancing || groupDancing || isArPassthrough || isAsmrHeadRest || isRhythmActive);
            if (dancing)
            {
                if (_wasLivePoseOverrideActive)
                {
                    _wasLivePoseOverrideActive = false;
                    ResetAllHumanoidBonesToVrmaTPose();
                    ClearDanceFacialOverrides();
                }
                _cursorToyController?.NotifyBlockedByActivity(ikController);
                _tactilePlayController?.NotifyBlockedByActivity(PoseCompositor, rootTf);
                _interactivePropController?.NotifyBlockedByActivity(ikController);
                _clickableRoomObjectController?.NotifyBlockedByActivity(ikController);
                _handPoseController?.NotifyBlockedByActivity();
                _roomNavigationController?.NotifyBlockedByActivity(rootTf, cameraDirector, snapToHome: true);
                ExpressionController.ClearTactileOverlayIfActive(vrmInstance, characterMesh, characterMeshes);
                danceController.StepDancePose(dt);
                if (_rhythmCheerController != null && _rhythmCheerController.HasActiveFeedback)
                {
                    _rhythmCheerController.BindControllers(danceController, backdropController);
                    _rhythmCheerController.Step(dt, rootTf, PoseCompositor, characterAnimator, vrmInstance, isDanceActive: true, isAsmrHeadRest: false, viewCamera: mainCamera != null ? mainCamera : Camera.main);
                    _rhythmCheerController.ApplyDanceFacialOverlay(ExpressionController, vrmInstance, characterMesh, characterMeshes);
                }
                else
                {
                    ExpressionController.ClearRhythmCheerWinkIfActive(vrmInstance, characterMesh, characterMeshes);
                }
            }
            else if (!groupDancing &&
                     !isAsmrHeadRest &&
                     _livePoseOverrideProvider != null &&
                     _livePoseOverrideProvider.IsLivePoseOverrideActive &&
                     _livePoseOverrideProvider.TrySampleLivePose(out LivePoseFrame livePoseFrame) &&
                     livePoseFrame != null)
            {
                _wasLivePoseOverrideActive = true;
                _cursorToyController?.NotifyBlockedByActivity(ikController);
                _tactilePlayController?.NotifyBlockedByActivity(PoseCompositor, rootTf);
                _interactivePropController?.NotifyBlockedByActivity(ikController);
                _clickableRoomObjectController?.NotifyBlockedByActivity(ikController);
                _handPoseController?.NotifyBlockedByActivity();
                _rhythmCheerController?.NotifyBlockedByActivity();
                _roomNavigationController?.NotifyBlockedByActivity(rootTf, cameraDirector, snapToHome: true);
                ExpressionController.ClearTactileOverlayIfActive(vrmInstance, characterMesh, characterMeshes);
                ExpressionController.ClearRhythmCheerWinkIfActive(vrmInstance, characterMesh, characterMeshes);
                ApplyLivePoseOverrideFrame(rootTf, livePoseFrame, dt, isAsmrHeadRest);
            }
            else
            {
                if (_wasLivePoseOverrideActive)
                {
                    _wasLivePoseOverrideActive = false;
                    ResetAllHumanoidBonesToVrmaTPose();
                    ClearDanceFacialOverrides();
                    if (isSeatedMode)
                    {
                        ExpressionController.OnSeatedModeChanged(true, vrmInstance, characterMesh, characterMeshes);
                    }
                }
                if (groupDancing)
                {
                    _cursorToyController?.NotifyBlockedByActivity(ikController);
                    _tactilePlayController?.NotifyBlockedByActivity(PoseCompositor, rootTf);
                    _interactivePropController?.NotifyBlockedByActivity(ikController);
                    _clickableRoomObjectController?.NotifyBlockedByActivity(ikController);
                    _handPoseController?.NotifyBlockedByActivity();
                    _rhythmCheerController?.NotifyBlockedByActivity();
                    // Preserve GroupDanceDirector Slot 0 formation offset (never snap rootTf back to home while group dancing)
                    _roomNavigationController?.NotifyBlockedByActivity(rootTf, cameraDirector, snapToHome: false);
                    ExpressionController.ClearTactileOverlayIfActive(vrmInstance, characterMesh, characterMeshes);
                    ExpressionController.ClearRhythmCheerWinkIfActive(vrmInstance, characterMesh, characterMeshes);
                }
                else if (isAsmrHeadRest)
                {
                    _clickableRoomObjectController?.NotifyBlockedByActivity(ikController);
                    _rhythmCheerController?.NotifyBlockedByActivity();
                }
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
                bool lowerBlocked = groupDancing || isAsmrHeadRest || isRhythmActive;
                _roomNavigationController?.StepNavigationAndPose(dt, rootTf, PoseCompositor, characterAnimator, vrmInstance, cameraDirector, _isOverlayMode, lowerBlocked, SetSeatedMode);
                _cursorToyController?.StepToyAndLookAt(dt, rootTf, ikController, isSeatedMode, lowerBlocked, mainCamera != null ? mainCamera : Camera.main);
                _interactivePropController?.StepPropLookAt(dt, rootTf, ikController, isSeatedMode, lowerBlocked);
                bool suppressRoomLookAt = lowerBlocked ||
                                          (_cursorToyController != null && _cursorToyController.IsActive) ||
                                          (_interactivePropController != null && _interactivePropController.IsActive);
                _clickableRoomObjectController?.StepGlanceLookAt(dt, ikController, suppressRoomLookAt);
                StepHoloChalkGlanceLookAt(dt, suppressRoomLookAt || _isOverlayMode || isArPassthrough || _isHoloChalkStorySuppressed);
                PoseCompositor.ApplyLookAtOverlay(dt, rootTf, ikController, CurrentLiveliness, isThinking);
                _tactilePlayController?.StepPoseAndArmIk(dt, rootTf, ikController, PoseCompositor, characterAnimator, vrmInstance, isSeatedMode, isAsmrHeadRest, isSpeaking, groupDancing || isRhythmActive);
                _interactivePropController?.StepPropPoseAndArmIk(dt, rootTf, ikController, PoseCompositor, characterAnimator, vrmInstance, isSeatedMode, isAsmrHeadRest, groupDancing || isRhythmActive);
                _handPoseController?.StepPresentationPose(dt, rootTf, PoseCompositor, characterAnimator, vrmInstance, isSeatedMode, lowerBlocked);
                bool suppressToyArm = lowerBlocked ||
                                      (_tactilePlayController != null && _tactilePlayController.IsHandReachActive) ||
                                      (_interactivePropController != null && _interactivePropController.IsActive) ||
                                      (_handPoseController != null && _handPoseController.IsActive);
                _cursorToyController?.StepToyArmIkAndCatch(dt, rootTf, ikController, PoseCompositor, characterAnimator, vrmInstance, isSeatedMode, suppressToyArm);
                _clickableRoomObjectController?.StepVisualFeedback(dt, ikController, suppressRoomLookAt);
                ExpressionController.ApplyAsmrEyeGazeOverlay(characterAnimator, PoseCompositor);
                PoseCompositor.StepHeadpatDynamics(dt, currentGesture, _isHeadpatStroking, _headpatStrokeDelta);
                danceController?.ApplySeatedMusicGrooveOverlay(dt);
                if (_rhythmCheerController != null && _rhythmCheerController.IsActive && !groupDancing)
                {
                    _rhythmCheerController.BindControllers(danceController, backdropController);
                    _rhythmCheerController.Step(dt, rootTf, PoseCompositor, characterAnimator, vrmInstance, isDanceActive: false, isAsmrHeadRest: isAsmrHeadRest, viewCamera: mainCamera != null ? mainCamera : Camera.main);
                }
                else if (_rhythmCheerController != null && _rhythmCheerController.HasActiveFeedback)
                {
                    _rhythmCheerController.NotifyBlockedByActivity();
                }
                ExpressionController.StepExpressionBlending(dt, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes);
                ExpressionController.StepSaccadeMicroBlinkOverlay(ikController, currentEmotion, vrmInstance, characterMesh, characterMeshes);
                ExpressionController.StepVisemeCoarticulation(dt, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes, isAsmrHeadRest);
                ExpressionController.ApplyCoupledJawAndHeadSyllableMotion(PoseCompositor, isAsmrHeadRest);
                TactileFacialOverlay interactiveFacial = ComputeCombinedTactileFacialOverlay();
                ExpressionController.StepMicroAndDrapeExpressions(isSeatedMode, PoseCompositor.HeadpatDynamicsWeight, in interactiveFacial, vrmInstance, characterMesh, characterMeshes);
                if (_rhythmCheerController != null && _rhythmCheerController.IsActive && !isAsmrHeadRest && !groupDancing)
                {
                    _rhythmCheerController.ApplyDanceFacialOverlay(ExpressionController, vrmInstance, characterMesh, characterMeshes);
                }
                else
                {
                    ExpressionController.ClearRhythmCheerWinkIfActive(vrmInstance, characterMesh, characterMeshes);
                }
            }
            SyncHoloChalkBoardState(dt, isAsmrHeadRest, dancing || groupDancing || isRhythmActive);
            UpdateContactShadowsPublic();
            PoseCompositor.StepTouchSpringColliderPosition(dt);
            PoseCompositor.StepSeatedStageColliders(rootTf, isSeatedMode);
            PoseCompositor.StepTurnSafeSpringBoneDamping(dt, rootTf, vrmInstance, IsVrmRuntimeReady(), dancing || groupDancing, _isPoseFrozen);
            StepCameraTransition(dt);
            StepLightingTransition(dt);
            ShaderGlobals.UpdateGlobals(dt, rootTf, PoseCompositor.HeadBone, ExpressionController.HappyWeight, PoseCompositor.ElapsedDynamicsTime, PoseCompositor);
            ShaderGlobals.UpdateMicroDetailGlobals(dt, ExpressionController.EvaluateCurrentMicroDetailWeights());
            EnsureLookDevAppliedToActiveAvatarRoot();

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

        public void BindContext(MiyukiAvatarContext context)
        {
            if (context == null)
            {
                _avatarContext = null;
                _hasExternalAvatarContext = false;
                return;
            }

            _avatarContext = context;
            _hasExternalAvatarContext = true;
            if (context.AvatarRoot != null) avatarRoot = context.AvatarRoot;
            if (context.Animator != null) characterAnimator = context.Animator;
            if (context.Vrm10Instance != null) vrmInstance = context.Vrm10Instance;
            if (context.IkController != null) ikController = context.IkController;
            if (context.MainCamera != null) mainCamera = context.MainCamera;
            else if (!context.IsPrimaryAvatar && mainCamera != null && !mainCamera.transform.IsChildOf(transform)) mainCamera = null;
            MiyukiAvatarContext fallbackPrimary = context.IsPrimaryAvatar ? null : FindPrimaryAvatarContextExcludingSelf();
            if (context.StudioVolume != null) studioVolume = context.StudioVolume;
            else if (!context.IsPrimaryAvatar && studioVolume != null && !studioVolume.transform.IsChildOf(transform)) studioVolume = null;
            if (context.BackdropController != null) backdropController = context.BackdropController;
            else if (!context.IsPrimaryAvatar && backdropController != null && !backdropController.transform.IsChildOf(transform))
            {
                if (backdropController.AvatarContext != null && ReferenceEquals(backdropController.AvatarContext.BridgeBehaviour, this))
                {
                    backdropController.BindContext(fallbackPrimary);
                }
                backdropController = null;
            }
            if (context.EnvironmentDirector != null) environmentDirector = context.EnvironmentDirector;
            else if (!context.IsPrimaryAvatar && environmentDirector != null && !environmentDirector.transform.IsChildOf(transform))
            {
                if (environmentDirector.AvatarContext != null && ReferenceEquals(environmentDirector.AvatarContext.BridgeBehaviour, this))
                {
                    environmentDirector.BindContext(fallbackPrimary);
                }
                environmentDirector = null;
            }
            if (context.CameraDirector != null) cameraDirector = context.CameraDirector;
            else if (!context.IsPrimaryAvatar && cameraDirector != null && !cameraDirector.transform.IsChildOf(transform))
            {
                if (cameraDirector.AvatarContext != null && ReferenceEquals(cameraDirector.AvatarContext.BridgeBehaviour, this))
                {
                    cameraDirector.BindContext(fallbackPrimary);
                }
                cameraDirector = null;
            }
            if (context.ActivityController != null) activityController = context.ActivityController;
            else if (activityController != null && !activityController.transform.IsChildOf(transform)) activityController = null;
            if (context.WardrobeController != null) wardrobeController = context.WardrobeController;
            else if (wardrobeController != null && !wardrobeController.transform.IsChildOf(transform)) wardrobeController = null;
            if (context.DanceController != null) danceController = context.DanceController;
            else if (danceController != null && !danceController.transform.IsChildOf(transform)) danceController = null;
            if (context.ContactShadow != null) contactShadow = context.ContactShadow;
            if (context.IblProbeController != null) _iblProbeController = context.IblProbeController;
            if (context.UrpSetup is MiyukiUrpSetup urp) _urpSetup = urp;
            else if (!context.IsPrimaryAvatar && _urpSetup != null && !_urpSetup.transform.IsChildOf(transform)) _urpSetup = null;

            ResolveReferences();
        }

        public void ResolveReferences()
        {
            PoseCompositor.InvalidateTPoseCache();
            _avatarContext ??= new MiyukiAvatarContext
            {
                AvatarId = gameObject.name,
                IsPrimaryAvatar = true
            };

            GameObject targetRoot = AvatarRoot;
            if (characterAnimator == null) characterAnimator = targetRoot.GetComponentInChildren<Animator>(true);
            if (vrmInstance == null) vrmInstance = targetRoot.GetComponentInChildren<Vrm10Instance>(true);

            if (characterMeshes == null || characterMeshes.Length == 0)
            {
                characterMeshes = targetRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            }

            if (characterMesh == null && characterMeshes != null && characterMeshes.Length > 0)
            {
                characterMesh = MiyukiBridgeSharedHelpers.SelectPrimaryFaceMesh(characterMeshes);
            }

            if (ikController == null)
            {
                ikController = GetComponentInChildren<MiyukiIkController>(true)
                    ?? targetRoot.GetComponentInChildren<MiyukiIkController>(true)
                    ?? GetComponentInParent<MiyukiIkController>();
            }

            if (mainCamera == null)
            {
                if (!IsPrimaryAvatarContext())
                {
                    mainCamera = _avatarContext.MainCamera;
                }
                else if (_hasExternalAvatarContext || !HasOtherInitializedPrimaryBridge())
                {
                    mainCamera = _avatarContext.MainCamera ?? Camera.main;
                }
            }
            if (activityController == null) activityController = _avatarContext.ActivityController ?? GetComponent<MiyukiActivityController>() ?? GetComponentInChildren<MiyukiActivityController>(true) ?? targetRoot.GetComponentInChildren<MiyukiActivityController>(true) ?? GetComponentInParent<MiyukiActivityController>();
            if (wardrobeController == null) wardrobeController = _avatarContext.WardrobeController ?? GetComponent<MiyukiWardrobeController>() ?? GetComponentInChildren<MiyukiWardrobeController>(true) ?? targetRoot.GetComponentInChildren<MiyukiWardrobeController>(true) ?? GetComponentInParent<MiyukiWardrobeController>();
            if (danceController == null) danceController = _avatarContext.DanceController ?? GetComponent<MiyukiDanceController>() ?? GetComponentInChildren<MiyukiDanceController>(true) ?? targetRoot.GetComponentInChildren<MiyukiDanceController>(true) ?? GetComponentInParent<MiyukiDanceController>();
            if (cameraDirector == null) cameraDirector = _avatarContext.CameraDirector ?? GetComponent<MiyukiCameraDirector>() ?? GetComponentInChildren<MiyukiCameraDirector>(true) ?? targetRoot.GetComponentInChildren<MiyukiCameraDirector>(true) ?? GetComponentInParent<MiyukiCameraDirector>();

            if (_hasExternalAvatarContext)
            {
                if (studioVolume == null) studioVolume = _avatarContext.StudioVolume;
                if (backdropController == null) backdropController = _avatarContext.BackdropController;
                if (environmentDirector == null) environmentDirector = _avatarContext.EnvironmentDirector;
                if (_urpSetup == null) _urpSetup = _avatarContext.UrpSetup as MiyukiUrpSetup;
            }
            else if (!HasOtherInitializedPrimaryBridge())
            {
                if (studioVolume == null) studioVolume = _avatarContext.StudioVolume ?? FindAnyObjectByType<Volume>();
                if (backdropController == null) backdropController = _avatarContext.BackdropController ?? FindAnyObjectByType<MiyukiBackdropController>();
                if (environmentDirector == null) environmentDirector = _avatarContext.EnvironmentDirector ?? FindAnyObjectByType<MiyukiEnvironmentDirector>();
                if (cameraDirector == null) cameraDirector = FindAnyObjectByType<MiyukiCameraDirector>();
                if (_urpSetup == null) _urpSetup = (_avatarContext.UrpSetup as MiyukiUrpSetup) ?? FindAnyObjectByType<MiyukiUrpSetup>();
            }

            if (studioBackdrop == null && backdropController != null) studioBackdrop = backdropController.gameObject;
            if (contactShadow == null)
            {
                contactShadow = _avatarContext.ContactShadow
                    ?? GetComponent<MiyukiContactShadow>()
                    ?? GetComponentInChildren<MiyukiContactShadow>(true)
                    ?? GetComponentInParent<MiyukiContactShadow>()
                    ?? gameObject.AddComponent<MiyukiContactShadow>();
            }

            RebindHumanoidBoneReferences();
            SyncAvatarContextAndBindings(targetRoot);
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
            ExpressionController.SetRenderProfile(_activeRenderProfile);
            wardrobeController?.ApplyWardrobeVisibilityImmediate();
            PoseCompositor.EnsureTouchSpringCollider(vrmInstance);
            ikController?.RebindCharacter(targetRoot.transform, characterAnimator, PoseCompositor.HeadBone);
        }

        private void SyncAvatarContextAndBindings(GameObject targetRoot)
        {
            if (_avatarContext == null) _avatarContext = new MiyukiAvatarContext();
            _avatarContext.AvatarRoot = targetRoot;
            _avatarContext.Animator = characterAnimator;
            _avatarContext.Vrm10Instance = vrmInstance;
            _avatarContext.BridgeBehaviour = this;
            _avatarContext.PoseHost = this;
            _avatarContext.ActivityBridgeHost = this;
            _avatarContext.WardrobeBridgeHost = this;
            _avatarContext.PoseCompositor = PoseCompositor;
            _avatarContext.ExpressionController = ExpressionController;
            _avatarContext.TactilePlayController = TactilePlayController;
            _avatarContext.CursorToyController = CursorToyController;
            _avatarContext.InteractivePropController = InteractivePropController;
            _avatarContext.ClickableRoomObjectController = ClickableRoomObjectController;
            _avatarContext.RoomNavigationController = RoomNavigationController;
            _avatarContext.RhythmCheerController = RhythmCheerController;
            _avatarContext.HandPoseController = HandPoseController;
            _avatarContext.IkController = ikController;
            _avatarContext.ActivityController = activityController;
            _avatarContext.DanceController = danceController;
            _avatarContext.WardrobeController = wardrobeController;
            _avatarContext.ContactShadow = contactShadow;
            _avatarContext.MainCamera = mainCamera;
            _avatarContext.BackdropController = backdropController;
            _avatarContext.EnvironmentDirector = environmentDirector;
            _avatarContext.CameraDirector = cameraDirector;
            _avatarContext.StudioVolume = studioVolume;
            if (_urpSetup != null) _avatarContext.UrpSetup = _urpSetup;

            PoseCompositor.BindContext(_avatarContext);
            ExpressionController.BindContext(_avatarContext);
            ExpressionController.SetRenderProfile(_activeRenderProfile);
            LightRig.BindContext(_avatarContext);
            ShaderGlobals.BindContext(_avatarContext);
            activityController?.BindContext(_avatarContext);
            danceController?.BindContext(_avatarContext);
            wardrobeController?.BindContext(_avatarContext);
            bool canClaimSharedSceneDirector = CanWriteGlobalState && (_hasExternalAvatarContext || !HasOtherInitializedPrimaryBridge());
            if (cameraDirector != null &&
                (canClaimSharedSceneDirector || cameraDirector.transform.IsChildOf(transform)))
            {
                cameraDirector.BindContext(_avatarContext);
            }
            if (environmentDirector != null &&
                ((canClaimSharedSceneDirector && (_hasExternalAvatarContext || environmentDirector.AvatarContext == null || environmentDirector.AvatarContext.BridgeBehaviour == null || environmentDirector.AvatarContext.BridgeBehaviour == this)) ||
                 environmentDirector.transform.IsChildOf(transform)))
            {
                environmentDirector.BindContext(_avatarContext);
            }
            if (backdropController != null &&
                ((canClaimSharedSceneDirector && (_hasExternalAvatarContext || backdropController.AvatarContext == null || backdropController.AvatarContext.BridgeBehaviour == null || backdropController.AvatarContext.BridgeBehaviour == this)) ||
                 backdropController.transform.IsChildOf(transform)))
            {
                backdropController.BindContext(_avatarContext);
            }
            EnsureSh3ProbeGridController()?.BindContext(_avatarContext);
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
            characterMesh = MiyukiBridgeSharedHelpers.SelectPrimaryFaceMesh(characterMeshes);

            gestureClips = rebuiltClips ?? new List<GestureClipData>();

            _hipsBone = null;
            PoseCompositor.HipsBone = null;
            PoseCompositor.InvalidateTPoseCache();

            RebindHumanoidBoneReferences();
            SyncAvatarContextAndBindings(avatarRoot);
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
            _roomNavigationController?.SetSurfaceContactProvider(new PhysicsSurfaceContactProvider(avatarRootTf));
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
            MiyukiBridgeSharedHelpers.RebindHumanoidBoneReferences(
                rootTf,
                characterAnimator,
                vrmInstance,
                ikController,
                PoseCompositor,
                ref _hipsBone);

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

        public void ApplyVmdFootIk(in VmdEvaluatedPose vmdPose)
        {
            if (PoseCompositor.RestPoseCount == 0) CaptureRestPoses();
            if (_hipsBone != null) PoseCompositor.HipsBone = _hipsBone;
            PoseCompositor.ApplyVmdFootIk(AvatarRoot.transform, in vmdPose, characterAnimator, vrmInstance);
            _hipsBone = PoseCompositor.HipsBone;
        }

        public void ResetHumanoidNonFingerBonesToVrmaTPose()
        {
            PoseCompositor.ResetHumanoidNonFingerBonesToVrmaTPose(AvatarRoot.transform, characterAnimator, vrmInstance);
        }

        public void ResetAllHumanoidBonesToVrmaTPose()
        {
            PoseCompositor.ResetAllHumanoidBonesToVrmaTPose(AvatarRoot.transform, characterAnimator, vrmInstance);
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

        public void ApplyDanceFootGrounding(float dt, bool isOverlayClamped, bool hasExplicitFootIk = false)
        {
            PoseCompositor.ApplyDanceFootGrounding(dt, AvatarRoot.transform, isOverlayClamped, hasExplicitFootIk);
        }

        public void EnsureDanceFeetAboveFloor(float clearanceMeters = 0.002f)
        {
            PoseCompositor.EnsureDanceFeetAboveFloor(AvatarRoot.transform, clearanceMeters);
            UpdateContactShadowsPublic();
        }

        public bool SampleActiveSpeechVisemesForDance(float dt, Dictionary<string, float> outWeights)
        {
            return ExpressionController.SampleActiveSpeechVisemesForDance(
                dt, outWeights, currentEmotion, isSpeaking, PoseCompositor,
                vrmInstance, characterMesh, characterMeshes);
        }

        /// <summary>
        /// Deterministic EditMode/PlayMode test helper that steps speech articulation, micro-expressions,
        /// and live-pose arbitration with an explicit deltaTime (independent of Unity EditMode Time.deltaTime == 0).
        /// </summary>
        public void StepSpeechAndLivePoseForTest(float dt)
        {
            float safeDt = (!float.IsNaN(dt) && !float.IsInfinity(dt)) ? Mathf.Clamp(dt, 0f, 0.1f) : 0f;
            Transform rootTf = AvatarRoot.transform;
            bool isAsmrHeadRest = PoseCompositor.IsAsmrHeadRestPoseActive ||
                                  (activityController != null && activityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest);
            if (_livePoseOverrideProvider != null &&
                _livePoseOverrideProvider.IsLivePoseOverrideActive &&
                _livePoseOverrideProvider.TrySampleLivePose(out LivePoseFrame livePoseFrame) &&
                livePoseFrame != null)
            {
                _wasLivePoseOverrideActive = true;
                ApplyLivePoseOverrideFrame(rootTf, livePoseFrame, safeDt, isAsmrHeadRest);
                return;
            }
            if (_wasLivePoseOverrideActive)
            {
                _wasLivePoseOverrideActive = false;
                ResetAllHumanoidBonesToVrmaTPose();
                ClearDanceFacialOverrides();
            }
            ExpressionController.StepExpressionBlending(safeDt, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes);
            ExpressionController.StepVisemeCoarticulation(safeDt, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes, isAsmrHeadRest);
            ExpressionController.StepMicroAndDrapeExpressions(isSeatedMode, PoseCompositor.HeadpatDynamicsWeight, vrmInstance, characterMesh, characterMeshes);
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

        /// <summary>
        /// Sets the active 23-channel ARKit-52 speech &amp; micro-expression co-articulation target (U8).
        /// </summary>
        public void SetSpeechArticulationTarget(in SpeechArticulationFrame frame)
        {
            ExpressionController.SetSpeechArticulationTarget(in frame);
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
            if (!CanMutateCamera) return;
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
            if (_deskWindowProjectionController != null)
            {
                _deskWindowProjectionController.RestoreBaseCameraPoseBeforeStep();
            }

            if (danceController != null && danceController.IsDanceActive)
            {
                StepDeskWindowProjection();
                return;
            }
            if (cameraDirector != null)
            {
                cameraDirector.Step(dt);
                StepDeskWindowProjection();
                return;
            }
            if (CanMutateCamera && _hasCameraInitialized && dt > 1e-6f &&
                ((mainCamera.transform.position - _camGoalPos).sqrMagnitude >= 1e-7f ||
                 (_camCurrentTarget - _camGoalTarget).sqrMagnitude >= 1e-7f))
            {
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
            StepDeskWindowProjection();
        }

        private MiyukiDeskWindowProjectionController EnsureDeskWindowProjectionController()
        {
            if (_deskWindowProjectionController == null)
            {
                _deskWindowProjectionController = GetComponent<MiyukiDeskWindowProjectionController>()
                    ?? gameObject.AddComponent<MiyukiDeskWindowProjectionController>();
            }
            if (mainCamera != null)
            {
                _deskWindowProjectionController.ConfigureCamera(mainCamera);
            }
            return _deskWindowProjectionController;
        }

        public void ApplyDeskWindow3D(in DeskWindow3DEffectiveState state)
        {
            if (!state.IsActive || state.EffectiveMode == DeskWindow3DMode.Off)
            {
                ClearDeskWindow3D();
                return;
            }
            MiyukiDeskWindowProjectionController ctrl = EnsureDeskWindowProjectionController();
            if (ctrl == null) return;
            ctrl.SetDesiredState(in state);
            if (!Application.isPlaying)
            {
                StepDeskWindowProjection();
            }
        }

        public void ClearDeskWindow3D()
        {
            if (_deskWindowProjectionController != null)
            {
                _deskWindowProjectionController.ClearAndReset("Disabled");
            }
        }

        private void StepDeskWindowProjection()
        {
            if (_deskWindowProjectionController == null || mainCamera == null) return;
            bool isStudioBaselineLocked = environmentDirector != null && environmentDirector.IsStudioBaselineModeLocked;
            bool isAsmrHeadRest = IsAsmrHeadRestActive ||
                (cameraDirector != null && cameraDirector.CurrentView == CameraViewAngle.DeskHeadRestAsmr);
            bool isOverlayFraming = _isOverlayMode || isArPassthrough ||
                (cameraDirector != null && cameraDirector.IsOverlayFraming);
            bool hasExternalOverride = cameraDirector != null && cameraDirector.HasExternalCameraOverride;
            bool isDanceOrGroup = (danceController != null && danceController.IsDanceActive) ||
                IsGroupDanceActiveInternal() ||
                (cameraDirector != null && (cameraDirector.IsDanceMode || cameraDirector.HasGroupDanceOverride));
            Vector3 convergenceTarget = cameraDirector != null
                ? cameraDirector.GoalTarget
                : (_hasCameraInitialized ? _camCurrentTarget : new Vector3(0f, 1.0f, 0f));

            _deskWindowProjectionController.ApplyPostCameraStep(
                mainCamera,
                convergenceTarget,
                isStudioBaselineLocked,
                isAsmrHeadRest,
                isOverlayFraming,
                hasExternalOverride,
                isDanceOrGroup,
                IsHoloChalkBoardVisible);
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
                isArPassthrough = true;
                SetPassthroughInternal(true);
            }
            else if (!_isOverlayMode)
            {
                isArPassthrough = false;
                SetPassthroughInternal(false);
            }

            if (string.Equals(preset, "Studio Dark", StringComparison.OrdinalIgnoreCase) &&
                environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                MiyukiBridgeSharedHelpers.IsEnvironmentDirectorBackdrop(CurrentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
            if (_hasSplatLightingOverride && !_isOverlayMode && !isArPassthrough &&
                string.Equals(CurrentBackdropPreset, "Gaussian Splat Room", StringComparison.OrdinalIgnoreCase))
            {
                SyncGaussianSplatLightingState();
            }
        }

        public void SetBackdropPreset(string preset)
        {
            _studioPoseActivated = true;
            string normalized = MiyukiBackdropController.NormalizePresetName(preset);
            currentBackdropPreset = normalized;
            if (backdropController == null)
            {
                backdropController = _avatarContext?.BackdropController;
            }
            if (backdropController != null)
            {
                backdropController.SetPreset(normalized);
                if (CanWriteGlobalState) backdropController.SetRoomRealismBlend(_roomRealismBlend);
            }
            if (environmentDirector != null && !isArPassthrough &&
                (string.Equals(normalized, "Modern Loft", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(normalized, "Cafe Window", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(normalized, "Night Balcony", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(normalized, "Gaussian Splat Room", StringComparison.OrdinalIgnoreCase)))
            {
                environmentDirector.ApplyImmediate();
            }
            if (cameraDirector != null && (danceController == null || !danceController.IsDanceActive) &&
                (string.Equals(normalized, "Modern Loft", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(normalized, "Cafe Window", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(normalized, "Night Balcony", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(normalized, "Gaussian Splat Room", StringComparison.OrdinalIgnoreCase)))
            {
                cameraDirector.SetView(CameraViewAngle.Standing, "upper", immediate: !Application.isPlaying);
            }
            if (environmentDirector != null && string.Equals(normalized, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase) && !_isOverlayMode && !isArPassthrough)
            {
                environmentDirector.ApplyImmediate();
            }
            SyncSeatedStateToActivePreset();
            if (_roomNavigationController != null)
            {
                StudioBackdropPreset activeStagePreset = backdropController != null
                    ? backdropController.ActivePreset
                    : MiyukiBackdropController.ParsePreset(normalized);
                _roomNavigationController.NotifyBackdropPresetChanged(activeStagePreset, AvatarRoot.transform, cameraDirector);
            }
            if (_clickableRoomObjectController != null)
            {
                _clickableRoomObjectController.EnsureInteractablesForActiveStage(backdropController);
            }
            if (CanWriteGlobalState && (_isOverlayMode || isArPassthrough || !string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase)))
                Shader.SetGlobalVector("_MiyukiCharKeyDir", Vector4.zero);
            UpdateContactShadowsPublic();
            if (environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                MiyukiBridgeSharedHelpers.IsEnvironmentDirectorBackdrop(CurrentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
            SyncGaussianSplatLightingState();
        }

        public bool LoadGaussianSplatRoom(string path)
        {
            return LoadGaussianSplatRoom(path, out _);
        }

        public bool LoadGaussianSplatRoom(string path, out string error)
        {
            if (backdropController == null)
            {
                backdropController = _avatarContext?.BackdropController;
            }
            if (backdropController == null)
            {
                error = "BackdropController is not bound.";
                return false;
            }
            bool ok = backdropController.LoadGaussianSplatFile(path, out error);
            if (ok)
            {
                SetBackdropPreset("Gaussian Splat Room");
            }
            return ok;
        }

        public void SetSplatRoomExposure(float exposure)
        {
            if (backdropController == null)
            {
                backdropController = _avatarContext?.BackdropController;
            }
            backdropController?.SetSplatExposure(exposure);
        }

        public void SetSplatRoomScale(float scale)
        {
            if (backdropController == null)
            {
                backdropController = _avatarContext?.BackdropController;
            }
            backdropController?.SetSplatScale(scale);
        }

        private void SyncGaussianSplatLightingState()
        {
            bool isSplatRoom = !_isOverlayMode && !isArPassthrough &&
                string.Equals(CurrentBackdropPreset, "Gaussian Splat Room", StringComparison.OrdinalIgnoreCase);

            if (isSplatRoom)
            {
                _hasSplatLightingOverride = true;
                GaussianSplatAsset asset = backdropController?.ActiveGaussianSplatAsset;
                if (asset != null)
                {
                    EnsureIblProbeController()?.ApplySplatRoomCubemap(asset.AmbientTint, asset.KeyTint);
                    if (!_hasPhotoLightingOverride)
                    {
                        if (environmentDirector != null)
                        {
                            environmentDirector.ApplyImmediate();
                        }
                        else
                        {
                            if (keyLight != null)
                            {
                                keyLight.enabled = true;
                                keyLight.type = LightType.Directional;
                                keyLight.color = Color.Lerp(Color.white, asset.KeyTint, 0.55f);
                                keyLight.intensity = 0.85f;
                            }
                            if (CanWriteGlobalState)
                            {
                                RenderSettings.ambientMode = AmbientMode.Trilight;
                                RenderSettings.ambientSkyColor = asset.AmbientTint * 0.65f;
                                RenderSettings.ambientEquatorColor = asset.AmbientTint * 0.48f;
                                RenderSettings.ambientGroundColor = asset.AmbientTint * 0.30f;
                            }
                        }
                    }
                }
            }
            else if (_hasSplatLightingOverride)
            {
                _hasSplatLightingOverride = false;
                EnsureIblProbeController()?.ClearSplatRoomCubemap();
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
            MiyukiActivityState parsed = MiyukiActivityController.ParseActivity(activity);
            if (parsed == MiyukiActivityState.AsmrHeadRest)
            {
                _cursorToyController?.NotifyBlockedByActivity(ikController);
                _tactilePlayController?.NotifyBlockedByActivity();
                _interactivePropController?.NotifyBlockedByActivity(ikController);
                _handPoseController?.NotifyBlockedByActivity();
                _rhythmCheerController?.NotifyBlockedByActivity();
                _roomNavigationController?.NotifyBlockedByActivity(AvatarRoot.transform, cameraDirector, snapToHome: true);
            }
            if (activityController != null)
            {
                activityController.SetActivity(activity, syncCamera);
            }
            else
            {
                SetGesture(MiyukiActivityController.ActivityToClipName(parsed), 0f);
            }
            SyncHoloChalkBoardState(0f, parsed == MiyukiActivityState.AsmrHeadRest || IsAsmrHeadRestActive, IsBlockedByDanceOrRhythm());
        }

        public void SetAvatarRenderStyle(string mode)
        {
            AvatarRoot?.GetComponent<LookDevMaterialBaselineSnapshot>()?.RestoreAll();
            MiyukiBridgeSharedHelpers.ApplyAvatarRenderStyleCore(
                AvatarRoot,
                mode,
                currentEnvironmentPreset,
                CurrentBackdropPreset,
                _isOverlayMode,
                isArPassthrough,
                environmentDirector,
                EnsureIblProbeController(),
                ResolveUrpSetup(),
                currentWorkPeriod,
                CanWriteGlobalState,
                out currentRenderStyle,
                out _activeRenderStyleMode,
                out _activeRenderProfile,
                out _lastStyleDetectionReport);
            ExpressionController.SetRenderProfile(_activeRenderProfile);
            wardrobeController?.RefreshRenderStyleAndFabric(_activeRenderProfile);
            if (_activeLookDevProfile != null && !LookDevShaderLabPresetCatalog.IsCalibratedDefault(_activeLookDevProfile))
            {
                MiyukiLookDevShaderLabApplier.ApplyProfile(AvatarRoot, _activeLookDevProfile, _avatarContext);
            }
        }

        private LookDevShaderLabProfile _activeLookDevProfile = LookDevShaderLabPresetCatalog.CreateCalibratedDefault();
        private GameObject _lastLookDevAppliedRoot;
        private MiyukiSh3ProbeGridController _sh3ProbeGridController;

        public MiyukiSh3ProbeGridController Sh3ProbeGridController => EnsureSh3ProbeGridController();

        private MiyukiSh3ProbeGridController EnsureSh3ProbeGridController()
        {
            if (_sh3ProbeGridController == null)
            {
                _sh3ProbeGridController = GetComponent<MiyukiSh3ProbeGridController>();
                if (_sh3ProbeGridController == null)
                {
                    _sh3ProbeGridController = gameObject.AddComponent<MiyukiSh3ProbeGridController>();
                }
                if (_avatarContext != null)
                {
                    _sh3ProbeGridController.BindContext(_avatarContext);
                }
                else
                {
                    _sh3ProbeGridController.ConfigureDependencies(environmentDirector, backdropController, studioVolume);
                }
            }
            return _sh3ProbeGridController;
        }

        public void SetLumenMirrorTier(string tierName, bool highAccuracyRtBoost = false)
        {
            EnsureSh3ProbeGridController()?.SetConfiguredTierString(tierName, highAccuracyRtBoost);
        }

        public void SetLumenMirrorBudgetHints(string vramProfileName, string longevityTierName)
        {
            EnsureSh3ProbeGridController()?.SetHardwareBudgetHints(vramProfileName, longevityTierName);
        }

        public void SetLumenMirrorExternalTint(Color tint, float weight)
        {
            EnsureSh3ProbeGridController()?.SetExternalBounceTint(tint, weight);
        }

        public void ApplyMoodWeatherAtmosphere(in MoodWeatherAtmosphereSpec spec, bool immediate = false)
        {
            environmentDirector?.ApplyMoodWeatherAtmosphere(in spec, immediate);
            EnsureSh3ProbeGridController()?.SetExternalBounceTintSlot(Sh3ExternalTintSlot.MoodWeather, spec.BounceTint, 0.72f);
        }

        public void ClearMoodWeatherAtmosphere(bool immediate = false, bool restoreWeather = true)
        {
            environmentDirector?.ClearMoodWeatherAtmosphere(immediate, restoreWeather);
            EnsureSh3ProbeGridController()?.SetExternalBounceTintSlot(Sh3ExternalTintSlot.MoodWeather, Color.white, 0f);
        }

        public void ApplyRealityLockState(in RealityLockEffectiveState state)
        {
            if (!state.IsActive)
            {
                ClearRealityLockState();
                return;
            }
            Color clamped = LumenMirrorLightMath.ClampExternalBounceTint(state.ClampedTint);
            environmentDirector?.SetRealityLockChameleonTint(clamped, state.LightWeight01, active: true);
            EnsureSh3ProbeGridController()?.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, clamped, state.LightWeight01);
        }

        public void ClearRealityLockState()
        {
            if (environmentDirector != null)
            {
                environmentDirector.SetRealityLockChameleonTint(Color.white, 0f, active: false);
            }
            if (_sh3ProbeGridController != null)
            {
                _sh3ProbeGridController.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, Color.white, 0f);
            }
        }

        public void SetGentleWarmthTint(float r, float g, float b, bool active)
        {
            environmentDirector?.SetGentleWarmthTint(r, g, b, active);
        }

        public float ActiveSleepBreathRateHz => PoseCompositor.SleepBreathRateHzOverride;

        public void SetSleepBreathRateHz(float hz)
        {
            PoseCompositor.SetSleepBreathRateHz(hz);
        }

        private void EnsureLookDevAppliedToActiveAvatarRoot()
        {
            GameObject curRoot = AvatarRoot;
            if (curRoot == null || _lastLookDevAppliedRoot == curRoot) return;
            _lastLookDevAppliedRoot = curRoot;
            if (_activeLookDevProfile != null && !LookDevShaderLabPresetCatalog.IsCalibratedDefault(_activeLookDevProfile))
            {
                MiyukiLookDevShaderLabApplier.ApplyProfile(curRoot, _activeLookDevProfile, _avatarContext);
            }
        }

        public LookDevShaderLabProfile ActiveLookDevProfile =>
            _activeLookDevProfile != null ? _activeLookDevProfile.Clone() : LookDevShaderLabPresetCatalog.CreateCalibratedDefault();

        public int ApplyLookDevShaderLabProfile(LookDevShaderLabProfile profile)
        {
            _activeLookDevProfile = LookDevShaderLabPresetCatalog.Sanitize(profile);
            return MiyukiLookDevShaderLabApplier.ApplyProfile(AvatarRoot, _activeLookDevProfile, _avatarContext);
        }

        public int ResetLookDevShaderLabToCalibrated()
        {
            _activeLookDevProfile = LookDevShaderLabPresetCatalog.CreateCalibratedDefault();
            return MiyukiLookDevShaderLabApplier.ResetToCalibrated(AvatarRoot, _avatarContext);
        }

        public FaceSdfSourceKind ResolveActiveFaceSdfSource(out string sourceLabel)
        {
            return RuntimeFaceSdfBaker.ResolveActiveFaceSdfSource(AvatarRoot, out sourceLabel);
        }

        public bool RebakeActiveAvatarFaceSdf(
            string cacheKeyHint,
            string storageRootOverride,
            out string statusMessage,
            bool forceRebake = true)
        {
            bool ok = RuntimeFaceSdfBaker.TryBakeFaceSdfForAvatar(
                AvatarRoot,
                cacheKeyHint,
                storageRootOverride,
                out _,
                out statusMessage,
                RuntimeFaceSdfBaker.DefaultResolution,
                forceRebake);
            if (ok)
            {
                AvatarRoot?.GetComponent<LookDevMaterialBaselineSnapshot>()?.RestoreAll();
                MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(AvatarRoot);
                SetAvatarRenderStyle(currentRenderStyle);
            }
            return ok;
        }

        public void SetFabricPreset(string presetId, bool playShimmerFx = true)
        {
            wardrobeController?.SetFabricPreset(presetId, playShimmerFx);
        }

        public void SetFabricProfile(FabricStudioProfile profile, bool playShimmerFx = false)
        {
            wardrobeController?.SetFabricProfile(profile, playShimmerFx);
        }

        public void ResetFabricProfile(bool playShimmerFx = false)
        {
            wardrobeController?.ResetFabricProfile(playShimmerFx);
        }

        public bool SetModularAccessory(string slotName, string accessoryId, bool playShimmerFx = false)
        {
            return wardrobeController != null && wardrobeController.SetModularAccessory(slotName, accessoryId, playShimmerFx);
        }

        public System.Threading.Tasks.Task<ModularAccessoryLoadResult> ImportModularGlbAccessoryAsync(
            WardrobeLayerSlot slot,
            string glbPath,
            System.Threading.CancellationToken ct = default)
        {
            if (wardrobeController == null)
            {
                return System.Threading.Tasks.Task.FromResult(ModularAccessoryLoadResult.Fail(slot, "Wardrobe controller unavailable."));
            }
            return wardrobeController.ImportModularGlbAccessoryAsync(slot, glbPath, ct);
        }

        public void ClearModularAccessory(string slotName)
        {
            wardrobeController?.ClearModularAccessory(slotName);
        }

        public void SetDeskChairCollidersEnabled(bool enabled)
        {
            PoseCompositor.DeskChairCollidersEnabled = enabled;
            wardrobeController?.SetDeskChairCollidersEnabled(enabled);
        }

        public WardrobeStudioDiagnostics GetWardrobeStudioDiagnostics()
        {
            return wardrobeController != null
                ? wardrobeController.GetWardrobeStudioDiagnostics()
                : new WardrobeStudioDiagnostics("HonorAcademy", "Smooth", true, 0, 0, 0, 0, PoseCompositor.DeskChairCollidersEnabled, PoseCompositor.StageColliderGroupCount);
        }

        public void ApplyAvatarCalibration(AvatarCalibrationProfile profile)
        {
            MiyukiBridgeSharedHelpers.ApplyAvatarCalibrationCore(
                profile,
                PoseCompositor,
                cameraDirector,
                activityController,
                out _activeCalibrationProfile);
        }

        public AvatarCalibrationProfile AutoCalibrateActiveAvatar()
        {
            return MiyukiBridgeSharedHelpers.AutoCalibrateAvatarCore(
                AvatarRoot,
                characterAnimator,
                PoseCompositor,
                cameraDirector,
                activityController,
                out _activeCalibrationProfile);
        }

        public AvatarCalibrationProfile DetectActiveAvatarCalibrationMetrics()
        {
            return AvatarCalibrationProfile.AutoCalibrateFromAvatar(AvatarRoot, characterAnimator, PoseCompositor);
        }

        public void SetRoomRealismBlend(float blend01)
        {
            float clamped = (!float.IsNaN(blend01) && !float.IsInfinity(blend01)) ? Mathf.Clamp01(blend01) : 0f;
            _roomRealismBlend = clamped;
            if (!CanWriteGlobalState) return;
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
                _iblProbeController = _avatarContext?.IblProbeController
                    ?? GetComponent<MiyukiIblProbeController>()
                    ?? GetComponentInParent<MiyukiIblProbeController>()
                    ?? gameObject.AddComponent<MiyukiIblProbeController>();
            }
            _iblProbeController.BindContext(_avatarContext);
            if (_avatarContext != null) _avatarContext.IblProbeController = _iblProbeController;
            environmentDirector?.ConfigureIblProbeController(_iblProbeController);
            return _iblProbeController;
        }

        private MiyukiUrpSetup ResolveUrpSetup()
        {
            if (_urpSetup == null)
            {
                _urpSetup = (_avatarContext?.UrpSetup as MiyukiUrpSetup)
                    ?? (studioVolume != null ? studioVolume.GetComponent<MiyukiUrpSetup>() : null)
                    ?? (environmentDirector != null ? environmentDirector.GetComponent<MiyukiUrpSetup>() : null)
                    ?? GetComponentInParent<MiyukiUrpSetup>();
                if (_urpSetup == null && !_hasExternalAvatarContext && _avatarContext == null)
                {
                    ResolveReferences();
                    _urpSetup = (_avatarContext?.UrpSetup as MiyukiUrpSetup)
                        ?? GetComponentInParent<MiyukiUrpSetup>();
                }
            }
            return _urpSetup;
        }

        private WorkPeriod ResolveActiveWorkPeriodForIbl()
        {
            return MiyukiBridgeSharedHelpers.ResolveActiveWorkPeriodForIbl(environmentDirector, currentWorkPeriod);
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

        public bool SetDeskWallArtFromImageBytes(
            byte[] encodedBytes,
            string sourceKey,
            int maxDimPx = DeskSlotHelper.MaxLivingWallArtDimPx)
        {
            return backdropController != null && backdropController.SetDeskWallArtFromImageBytes(encodedBytes, sourceKey, maxDimPx);
        }

        public void SetDeskWallArtMemoryPlaceholder(string title, string mood, string sourceKey = null)
        {
            backdropController?.SetDeskWallArtMemoryPlaceholder(title, mood, sourceKey);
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
            if (_hasPhotoLightingOverride)
            {
                ApplyPhotoLightingImmediate();
                return;
            }
            bool managedByEnvDirector = environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                MiyukiBridgeSharedHelpers.IsEnvironmentDirectorBackdrop(CurrentBackdropPreset);
            bool managedBySplatRoom = _hasSplatLightingOverride && !_isOverlayMode && !isArPassthrough &&
                string.Equals(CurrentBackdropPreset, "Gaussian Splat Room", StringComparison.OrdinalIgnoreCase);
            LightRig.StepLightingTransition(dt, !managedByEnvDirector && !managedBySplatRoom, keyLight, fillLight, rimLight);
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

            if (CanMutateCamera)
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
                        if (CanWriteGlobalState)
                        {
                            Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive, 0f);
                        }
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

            if (overlay)
            {
                if (IsAsmrHeadRestActive)
                {
                    if (activityController != null && activityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest)
                    {
                        activityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
                    }
                    if (PoseCompositor.IsAsmrHeadRestPoseActive)
                    {
                        SetGesture("Idle", 0f);
                    }
                }
                _interactivePropController?.ReleaseToRest(ikController, immediate: true);
                _handPoseController?.Clear(immediate: true);
                _clickableRoomObjectController?.NotifyBlockedByActivity(ikController);
                _tactilePlayController?.NotifyBlockedByActivity(PoseCompositor, AvatarRoot.transform);
                _rhythmCheerController?.NotifyBlockedByActivity();
                ExpressionController.ClearTactileOverlayIfActive(vrmInstance, characterMesh, characterMeshes);
                ExpressionController.ClearRhythmCheerWinkIfActive(vrmInstance, characterMesh, characterMeshes);
            }
            _roomNavigationController?.NotifyOverlayModeChanged(overlay, AvatarRoot.transform, cameraDirector);
            _clickableRoomObjectController?.SetOverlayHidden(overlay);
            SyncHoloChalkBoardState(0f, IsAsmrHeadRestActive, IsBlockedByDanceOrRhythm());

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
            if (CanWriteGlobalState && (_isOverlayMode || isArPassthrough || !string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase)))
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
                MiyukiBridgeSharedHelpers.IsEnvironmentDirectorBackdrop(CurrentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
            SyncGaussianSplatLightingState();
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
            MiyukiBridgeSharedHelpers.EnsureOverlaySsaaResources(
                mainCamera,
                _hasSavedMainCamCullingMask,
                _savedMainCamCullingMask,
                ref _overlaySsaaHdrRt,
                ref _overlaySsaaCamera);
        }

        private void HandleBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            ExpressionController.ReapplyHybridArkitSpeechPostVrmIfActive(characterMesh, characterMeshes);
            MiyukiBridgeSharedHelpers.RenderOverlaySsaa(
                mainCamera,
                cam,
                _isOverlayMode,
                _hasSavedMainCamCullingMask,
                _savedMainCamCullingMask,
                ref _isRenderingOverlaySsaa,
                ref _overlaySsaaHdrRt,
                ref _overlaySsaaCamera,
                CanWriteGlobalState);
        }

        private void ReleaseOverlaySsaaResources()
        {
            MiyukiBridgeSharedHelpers.ReleaseOverlaySsaaResources(
                ref _overlaySsaaCamera,
                ref _overlaySsaaHdrRt,
                CanWriteGlobalState);
        }

        public void SetArPassthrough(bool enabled)
        {
            isArPassthrough = enabled;
            SetPassthroughInternal(enabled);
            SyncHoloChalkBoardState(0f, IsAsmrHeadRestActive, IsBlockedByDanceOrRhythm());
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
            if (CanMutateCamera)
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
            if (CanWriteGlobalState && (_isOverlayMode || isArPassthrough || !string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase)))
                Shader.SetGlobalVector("_MiyukiCharKeyDir", Vector4.zero);
            UpdateContactShadowsPublic();
            if (environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                MiyukiBridgeSharedHelpers.IsEnvironmentDirectorBackdrop(CurrentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
            SyncGaussianSplatLightingState();
        }

        // ---------------------------------------------------------------------
        // Release 3.0-C: Pose Freeze, Photo Lighting, Webcam Pose & Clean Capture
        // ---------------------------------------------------------------------
        public void SetPoseFrozen(bool frozen)
        {
            if (frozen)
            {
                if (!_isPoseFrozen)
                {
                    if (PoseCompositor.RestPoseCount == 0) CaptureRestPoses();
                    PoseCompositor.CaptureCurrentDancePoseSnapshot(_frozenBoneLocalRotations, out _frozenHipsLocalPosition, characterAnimator, vrmInstance);
                }
                _isPoseFrozen = true;
                BridgePoseFreezeHelper.SetSpringBoneWritebackFrozen(vrmInstance, IsVrmRuntimeReady(), frozen: true);
                _cachedGroupDanceDirector ??= GetComponent<GroupDanceDirector>()
                    ?? GetComponentInParent<GroupDanceDirector>()
                    ?? FindAnyObjectByType<GroupDanceDirector>();
                _cachedGroupDanceDirector?.SetPoseFrozen(true);
            }
            else
            {
                _isPoseFrozen = false;
                _frozenBoneLocalRotations.Clear();
                BridgePoseFreezeHelper.SetSpringBoneWritebackFrozen(vrmInstance, IsVrmRuntimeReady(), frozen: false);
                _cachedGroupDanceDirector?.SetPoseFrozen(false);
            }
        }

        private void RestoreFrozenBoneSnapshot()
        {
            Transform hips = _hipsBone != null ? _hipsBone : PoseCompositor.HipsBone;
            BridgePoseFreezeHelper.RestoreFrozenBoneSnapshot(_frozenBoneLocalRotations, hips, _frozenHipsLocalPosition);
        }

        private void ApplyFrozenEyeGazeOverlay(Transform rootTf)
        {
            BridgePoseFreezeHelper.ApplyFrozenEyeGazeOverlay(rootTf, ikController, PoseCompositor, vrmInstance, IsVrmRuntimeReady());
        }

        public void SetPhotoLightingOverride(
            float keyIntensity,
            float keyYawDeg,
            float keyPitchDeg,
            float rimIntensity,
            Color rimColor,
            float ambientIntensity)
        {
            if (!_hasSavedPhotoLightingState)
            {
                if (keyLight != null)
                {
                    _savedKeyLightEnabled = keyLight.enabled;
                    _savedKeyLightType = keyLight.type;
                    _savedKeyLightColor = keyLight.color;
                    _savedKeyLightIntensity = keyLight.intensity;
                    _savedKeyLightRotation = keyLight.transform.rotation;
                }
                _savedAmbientMode = RenderSettings.ambientMode;
                _savedAmbientSky = RenderSettings.ambientSkyColor;
                _savedAmbientEquator = RenderSettings.ambientEquatorColor;
                _savedAmbientGround = RenderSettings.ambientGroundColor;
                _savedGlobalRimColor = Shader.GetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimColor);
                _savedGlobalRimIntensity = Shader.GetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimIntensity);
                _savedGlobalFillColor = Shader.GetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiFillColor);
                _hasSavedPhotoLightingState = true;
            }

            _photoKeyIntensity = (!float.IsNaN(keyIntensity) && !float.IsInfinity(keyIntensity)) ? Mathf.Clamp(keyIntensity, 0f, 8f) : 0.85f;
            _photoKeyYawDeg = (!float.IsNaN(keyYawDeg) && !float.IsInfinity(keyYawDeg)) ? Mathf.Clamp(keyYawDeg, -180f, 180f) : 0f;
            _photoKeyPitchDeg = (!float.IsNaN(keyPitchDeg) && !float.IsInfinity(keyPitchDeg)) ? Mathf.Clamp(keyPitchDeg, -89f, 89f) : 35f;
            _photoRimIntensity = (!float.IsNaN(rimIntensity) && !float.IsInfinity(rimIntensity)) ? Mathf.Clamp(rimIntensity, 0f, 4f) : 0.58f;
            _photoRimColor = rimColor;
            _photoAmbientIntensity = (!float.IsNaN(ambientIntensity) && !float.IsInfinity(ambientIntensity)) ? Mathf.Clamp(ambientIntensity, 0f, 3f) : 0.56f;

            _hasPhotoLightingOverride = true;
            if (environmentDirector != null)
            {
                environmentDirector.ExternalLightingOverrideActive = true;
            }
            ApplyPhotoLightingImmediate();
        }

        public void ClearPhotoLightingOverride()
        {
            if (!_hasPhotoLightingOverride && !_hasSavedPhotoLightingState) return;
            _hasPhotoLightingOverride = false;
            if (environmentDirector != null)
            {
                environmentDirector.ExternalLightingOverrideActive = false;
            }

            if (_hasSavedPhotoLightingState)
            {
                if (keyLight != null)
                {
                    keyLight.enabled = _savedKeyLightEnabled;
                    keyLight.type = _savedKeyLightType;
                    keyLight.color = _savedKeyLightColor;
                    keyLight.intensity = _savedKeyLightIntensity;
                    keyLight.transform.rotation = _savedKeyLightRotation;
                }
                if (CanWriteGlobalState)
                {
                    RenderSettings.ambientMode = _savedAmbientMode;
                    RenderSettings.ambientSkyColor = _savedAmbientSky;
                    RenderSettings.ambientEquatorColor = _savedAmbientEquator;
                    RenderSettings.ambientGroundColor = _savedAmbientGround;
                    Shader.SetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimColor, _savedGlobalRimColor);
                    Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimIntensity, _savedGlobalRimIntensity);
                    Shader.SetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiFillColor, _savedGlobalFillColor);
                }
                _hasSavedPhotoLightingState = false;
            }

            if (environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                MiyukiBridgeSharedHelpers.IsEnvironmentDirectorBackdrop(CurrentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
            else
            {
                ApplyEnvironmentPreset(currentEnvironmentPreset, immediate: true);
            }
            SyncGaussianSplatLightingState();
        }

        private void ApplyPhotoLightingImmediate()
        {
            if (keyLight != null)
            {
                keyLight.enabled = true;
                keyLight.type = LightType.Directional;
                keyLight.intensity = _photoKeyIntensity;
                keyLight.transform.rotation = Quaternion.Euler(_photoKeyPitchDeg, _photoKeyYawDeg, 0f);
            }

            if (CanWriteGlobalState)
            {
                Shader.SetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimColor, _photoRimColor);
                Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimIntensity, _photoRimIntensity);
                Shader.SetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiFillColor, Color.white * (_photoAmbientIntensity * 0.35f));

                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = Color.white * _photoAmbientIntensity;
                RenderSettings.ambientEquatorColor = new Color(0.65f, 0.70f, 0.80f) * _photoAmbientIntensity;
                RenderSettings.ambientGroundColor = new Color(0.24f, 0.28f, 0.36f) * _photoAmbientIntensity;
            }
        }

        public void SetLivePoseOverrideProvider(ILivePoseOverrideProvider provider)
        {
            _livePoseOverrideProvider = provider;
            if (provider == null && _wasLivePoseOverrideActive && !_isPoseFrozen)
            {
                _wasLivePoseOverrideActive = false;
                ResetAllHumanoidBonesToVrmaTPose();
                ClearDanceFacialOverrides();
                if (isSeatedMode)
                {
                    ExpressionController.OnSeatedModeChanged(true, vrmInstance, characterMesh, characterMeshes);
                }
            }
        }

        private void ApplyLivePoseOverrideFrame(Transform rootTf, LivePoseFrame frame, float dt = 0.016f, bool isAsmrHeadRest = false)
        {
            ResetAllHumanoidBonesToVrmaTPose();
            Vector3 safeHipsOffset = (!float.IsNaN(frame.HipsOffset.x) && !float.IsInfinity(frame.HipsOffset.x) &&
                                      !float.IsNaN(frame.HipsOffset.y) && !float.IsInfinity(frame.HipsOffset.y) &&
                                      !float.IsNaN(frame.HipsOffset.z) && !float.IsInfinity(frame.HipsOffset.z))
                ? frame.HipsOffset
                : Vector3.zero;
            ApplyVrmaHipsOffset(safeHipsOffset);
            if (frame.BoneLocalRotations != null)
            {
                foreach (var kvp in frame.BoneLocalRotations)
                {
                    Quaternion q = kvp.Value;
                    if (float.IsNaN(q.x) || float.IsInfinity(q.x) ||
                        float.IsNaN(q.y) || float.IsInfinity(q.y) ||
                        float.IsNaN(q.z) || float.IsInfinity(q.z) ||
                        float.IsNaN(q.w) || float.IsInfinity(q.w))
                    {
                        continue;
                    }
                    float lenSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
                    if (lenSq <= 1e-8f) continue;
                    ApplyVrmaBoneNormalizedRotation(kvp.Key, q);
                }
            }
            EnsureDanceFeetAboveFloor(0.002f);
            frame.CopyExpressionsTo(_livePoseExprScratch);
            ExpressionController.ArbitrateLivePoseWithSpeech(
                dt,
                _livePoseExprScratch,
                currentEmotion,
                isSpeaking,
                isAsmrHeadRest,
                _livePoseBlendedExprScratch,
                vrmInstance,
                characterMesh,
                characterMeshes,
                frame.Arkit52Weights);
        }

        public byte[] CaptureCleanRenderTextureRgb24(int width, int height)
        {
            return CaptureCleanRenderTextureInternal(width, height, CleanCaptureBackgroundMode.Studio, encodePng: false);
        }

        public byte[] CaptureCleanPngBytes(int width, int height)
        {
            return CaptureCleanRenderTextureInternal(width, height, CleanCaptureBackgroundMode.Studio, encodePng: true);
        }

        public byte[] CaptureCleanFrameBytes(int width, int height, CleanCaptureBackgroundMode bgMode, bool encodePng)
        {
            return CaptureCleanRenderTextureInternal(width, height, bgMode, encodePng);
        }

        public byte[] CaptureCleanHdrExrBytes(int width, int height, PhotoAspectPreset aspectPreset = PhotoAspectPreset.Ratio16x9)
        {
            var ctx = BuildCleanCaptureContext();
            return BridgeCleanCaptureHelper.CaptureCleanHdrExrBytes(in ctx, width, height, aspectPreset, studioVolume);
        }

        public byte[] CaptureCleanHdr10Rgb48Bytes(int width, int height, float diffuseWhiteNits = 203.0f)
        {
            var ctx = BuildCleanCaptureContext();
            return BridgeCleanCaptureHelper.CaptureCleanHdr10Rgb48Bytes(in ctx, width, height, diffuseWhiteNits, studioVolume);
        }

        public HdrBurstCaptureResult CaptureExposureBracketHdrBurst(PhotoBurstOptions options)
        {
            var ctx = BuildCleanCaptureContext();
            return BridgeCleanCaptureHelper.CaptureExposureBracketHdrBurst(in ctx, studioVolume, options);
        }

        public bool TryGetCurrentCameraPose(out Vector3 position, out Vector3 target, out float fov, out float rollDeg)
        {
            Camera cam = mainCamera != null ? mainCamera : Camera.main;
            if (cam == null)
            {
                position = new Vector3(0f, 1.25f, 2.4f);
                target = new Vector3(0f, 1.0f, 0f);
                fov = 30f;
                rollDeg = 0f;
                return false;
            }
            position = cam.transform.position;
            fov = cam.fieldOfView;
            MiyukiCameraDirector director = GetComponent<MiyukiCameraDirector>()
                ?? GetComponentInParent<MiyukiCameraDirector>();
            if (director != null)
            {
                target = director.GoalTarget;
                rollDeg = director.CurrentRollDeg;
            }
            else
            {
                target = position + cam.transform.forward * 2.2f;
                float z = cam.transform.eulerAngles.z;
                rollDeg = z > 180f ? z - 360f : z;
            }
            return true;
        }

        private BridgeCleanCaptureHelper.CleanCaptureContext BuildCleanCaptureContext()
        {
            return new BridgeCleanCaptureHelper.CleanCaptureContext
            {
                BaseWorldCam = mainCamera != null ? mainCamera : Camera.main,
                BackdropController = backdropController,
                StudioBackdrop = studioBackdrop,
                ShadowCatcherPlane = shadowCatcherPlane,
                ContactShadow = contactShadow,
                EnvironmentDirector = environmentDirector,
                IsOverlayMode = _isOverlayMode,
                HasSavedMainCamCullingMask = _hasSavedMainCamCullingMask,
                SavedMainCamCullingMask = _savedMainCamCullingMask,
                CanWriteGlobalState = CanWriteGlobalState,
                GetIsRenderingOverlaySsaa = () => _isRenderingOverlaySsaa,
                SetIsRenderingOverlaySsaa = value => _isRenderingOverlaySsaa = value
            };
        }

        /// <summary>
        /// Renders a clean world frame (no UI overlay, with optional Studio / Chroma / Transparent alpha backdrop)
        /// directly into a caller-managed persistent RenderTexture without allocating or calling ReadPixels.
        /// </summary>
        public bool RenderCleanFrameToTarget(
            RenderTexture targetRt,
            CleanCaptureBackgroundMode bgMode,
            BridgeCleanCaptureHelper.CleanCaptureCameraOverride? cameraOverride = null)
        {
            var ctx = BuildCleanCaptureContext();
            return BridgeCleanCaptureHelper.RenderCleanFrameToTarget(in ctx, targetRt, bgMode, cameraOverride);
        }

        public BridgeCleanCaptureHelper.CleanCaptureCameraOverride? BuildCloseupFaceCameraOverride()
        {
            Transform head = PoseCompositor?.HeadBone;
            if (head == null) return null;
            Vector3 lookTarget = head.position + new Vector3(0f, 0.065f, 0f);
            Vector3 faceForward = head.forward;
            faceForward.y = 0f;
            if (faceForward.sqrMagnitude < 1e-4f)
            {
                faceForward = AvatarRoot != null ? AvatarRoot.transform.forward : Vector3.forward;
                faceForward.y = 0f;
            }
            if (faceForward.sqrMagnitude < 1e-4f) faceForward = Vector3.forward;
            faceForward.Normalize();
            Vector3 camPos = lookTarget + faceForward * 0.72f + new Vector3(0f, 0.015f, 0f);
            Quaternion camRot = Quaternion.LookRotation((lookTarget - camPos).normalized, Vector3.up);
            return new BridgeCleanCaptureHelper.CleanCaptureCameraOverride(camPos, camRot, 26f);
        }

        private byte[] CaptureCleanRenderTextureInternal(
            int width,
            int height,
            CleanCaptureBackgroundMode bgMode,
            bool encodePng)
        {
            var ctx = BuildCleanCaptureContext();
            return BridgeCleanCaptureHelper.CaptureCleanRenderTextureBytes(in ctx, width, height, bgMode, encodePng);
        }

        // ---------------------------------------------------------------------
        // JSON Dispatcher & String Overloads (Bridge Contract v2 Parity)
        // ---------------------------------------------------------------------
        public void SetBodyProportionsJson(string json)
        {
            if (MiyukiBridgeSharedHelpers.ParseBodyProportionsJson(json, out float bust, out float waist, out float hip, out float thigh))
            {
                SetBodyProportions(bust, waist, hip, thigh);
            }
        }

        public void SetLookAtTargetJson(string json)
        {
            if (MiyukiBridgeSharedHelpers.ParseLookAtJson(json, out float normX, out float normY, out bool active))
            {
                SetLookAtTarget(normX, normY, active);
            }
        }

        /// <summary>
        /// Unified JSON Command Dispatcher supporting envelopes:
        /// {"method": "setExpression", "args": {"emotion": "happy"}}
        /// </summary>
        public void DispatchCommand(string jsonEnvelope)
        {
            MiyukiBridgeSharedHelpers.DispatchBridgeCommand(jsonEnvelope, this);
        }

        private bool IsVrmRuntimeReady() => MiyukiFacialExpressionController.IsVrmRuntimeReady(vrmInstance);

        public static void ApplyAnimeMToonPolish(GameObject targetRoot) => MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(targetRoot);

        // ---------------------------------------------------------------------
        // Interactive Companion Phase 1A: Tactile Play & Cursor Toys
        // ---------------------------------------------------------------------
        public TouchZoneKind ClassifyTouchZone(Vector3 worldPoint, string hitColliderName = null)
        {
            return TactilePlayController.ClassifyTouchZone(
                AvatarRoot.transform,
                worldPoint,
                hitColliderName,
                PoseCompositor,
                characterAnimator,
                vrmInstance);
        }

        public bool TryResolveBoneProximityTouch(Ray ray, out TouchZoneKind zone, out Vector3 worldPoint)
        {
            return TactilePlayController.TryResolveBoneProximityTouch(
                ray,
                AvatarRoot.transform,
                PoseCompositor,
                characterAnimator,
                vrmInstance,
                out zone,
                out worldPoint);
        }

        public TouchZoneKind TriggerTouchZone(
            TouchZoneKind zone,
            Vector3 worldPoint,
            Vector2 dragDelta = default,
            bool isDragging = false)
        {
            bool isAsmr = PoseCompositor.IsAsmrHeadRestPoseActive ||
                          (activityController != null && activityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest);
            bool isDanceBlocked = IsBlockedByDanceOrRhythm();
            return TactilePlayController.TriggerTouchZone(
                zone,
                worldPoint,
                AvatarRoot.transform,
                PoseCompositor,
                characterAnimator,
                vrmInstance,
                dragDelta,
                isDragging,
                isAsmr,
                isDanceBlocked);
        }

        public void SetHandReachTarget(
            Vector3 worldTarget,
            bool active,
            bool holdHand = false,
            TouchZoneKind preferredHand = TouchZoneKind.None)
        {
            bool isAsmr = PoseCompositor.IsAsmrHeadRestPoseActive ||
                          (activityController != null && activityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest);
            bool isDanceBlocked = IsBlockedByDanceOrRhythm();
            if (active && (isAsmr || isDanceBlocked))
            {
                TactilePlayController.NotifyBlockedByActivity(PoseCompositor, AvatarRoot.transform);
                return;
            }
            TactilePlayController.SetHandReachTarget(
                worldTarget,
                active,
                holdHand,
                preferredHand,
                AvatarRoot.transform,
                PoseCompositor,
                characterAnimator,
                vrmInstance);
        }

        public void SetActiveCursorToy(CursorToyKind toyKind)
        {
            bool isAsmr = PoseCompositor.IsAsmrHeadRestPoseActive ||
                          (activityController != null && activityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest);
            bool isBlocked = isAsmr || IsBlockedByDanceOrRhythm();
            if (toyKind != CursorToyKind.None && !isBlocked)
            {
                _interactivePropController?.ReleaseToRest(ikController, immediate: true);
                _handPoseController?.Clear(immediate: true);
                _tactilePlayController?.NotifyBlockedByActivity(PoseCompositor, AvatarRoot.transform);
            }
            CursorToyController.SetActiveToy(toyKind, AvatarRoot.transform, isSeatedMode, isBlocked, ikController);
        }

        public void UpdateCursorToyPointer(Vector2 viewportNorm01)
        {
            if (_cursorToyController == null || !_cursorToyController.IsActive) return;
            Camera cam = mainCamera != null ? mainCamera : Camera.main;
            _cursorToyController.UpdatePointerFromNormalizedScreen(viewportNorm01, cam, AvatarRoot.transform, isSeatedMode);
        }

        public void UpdateCursorToyWorldPosition(Vector3 worldPos)
        {
            if (_cursorToyController == null || !_cursorToyController.IsActive) return;
            _cursorToyController.UpdatePointerWorldPosition(worldPos, AvatarRoot.transform, isSeatedMode);
        }

        public void ClearCursorToy()
        {
            _cursorToyController?.ClearToy(ikController);
        }

        // ---------------------------------------------------------------------
        // Interactive Companion Phase 1B: Handable 3D Props, Clickable Room Objects & Anchor Navigation
        // ---------------------------------------------------------------------
        public bool BeginPropHandOff(InteractivePropKind propKind, float autoReleaseSeconds = 0f)
        {
            bool isBlocked = IsAsmrHeadRestActive || IsBlockedByDanceOrRhythm();
            if (propKind != InteractivePropKind.None && !isBlocked)
            {
                _cursorToyController?.ClearToy(ikController);
                _handPoseController?.Clear(immediate: true);
                _tactilePlayController?.NotifyBlockedByActivity(PoseCompositor, AvatarRoot.transform);
            }
            return InteractivePropController.BeginPropHandOff(
                propKind,
                AvatarRoot.transform,
                isSeatedMode,
                isBlocked,
                ikController,
                backdropController,
                autoReleaseSeconds);
        }

        public bool PickUpInteractiveProp(InteractivePropKind propKind, Vector3 startWorldPos)
        {
            bool isBlocked = IsAsmrHeadRestActive || IsBlockedByDanceOrRhythm();
            if (propKind != InteractivePropKind.None && !isBlocked)
            {
                _cursorToyController?.ClearToy(ikController);
                _handPoseController?.Clear(immediate: true);
                _tactilePlayController?.NotifyBlockedByActivity(PoseCompositor, AvatarRoot.transform);
            }
            return InteractivePropController.PickUpProp(
                propKind,
                startWorldPos,
                AvatarRoot.transform,
                isSeatedMode,
                isBlocked,
                ikController,
                backdropController);
        }

        public void UpdateDraggedPropPosition(Vector3 worldPos)
        {
            _interactivePropController?.UpdateDraggedPropPosition(worldPos, AvatarRoot.transform, isSeatedMode);
        }

        public bool AttachInteractivePropToHandSocket()
        {
            return InteractivePropController.AttachToHandSocket(
                AvatarRoot.transform,
                PoseCompositor,
                characterAnimator,
                vrmInstance,
                isSeatedMode);
        }

        public void ReleaseInteractiveProp(bool immediate = false)
        {
            _interactivePropController?.ReleaseToRest(ikController, immediate);
        }

        public float MeasureInteractivePropGripDriftMeters()
        {
            return _interactivePropController != null ? _interactivePropController.MeasureGripDriftMeters() : 0f;
        }

        public void RefreshClickableRoomObjects()
        {
            ClickableRoomObjectController.EnsureInteractablesForActiveStage(backdropController);
            ClickableRoomObjectController.SetOverlayHidden(_isOverlayMode);
            bool modeHidden = IsBlockedByDanceOrRhythm() || isArPassthrough || IsAsmrHeadRestActive;
            ClickableRoomObjectController.SetModeHidden(modeHidden);
            backdropController?.SetDeskMemoryRaycastHidden(_isOverlayMode || modeHidden);
        }

        public bool TryRaycastDeskMemorySlot(Ray ray, out DeskMemorySlotKind slotKind, out Vector3 hitPoint)
        {
            slotKind = DeskMemorySlotKind.None;
            hitPoint = Vector3.zero;
            if (backdropController == null || _isOverlayMode || isArPassthrough || IsAsmrHeadRestActive || IsBlockedByDanceOrRhythm())
            {
                return false;
            }
            backdropController.SetDeskMemoryRaycastHidden(false);
            return backdropController.TryRaycastDeskMemorySlot(ray, 50f, out slotKind, out hitPoint);
        }

        public bool InteractWithDeskMemorySlot(DeskMemorySlotKind slotKind, Vector3? hitWorldPos = null)
        {
            if (slotKind == DeskMemorySlotKind.None || _isOverlayMode || isArPassthrough || IsAsmrHeadRestActive || IsBlockedByDanceOrRhythm())
            {
                return false;
            }
            Vector3 focusWorld = hitWorldPos ?? Vector3.zero;
            if (focusWorld.sqrMagnitude <= 1e-4f && backdropController != null)
            {
                backdropController.TryGetDeskMemorySlotWorldPosition(slotKind, out focusWorld);
            }
            if (ikController != null && focusWorld.sqrMagnitude > 1e-4f)
            {
                Vector3 glancePos = new Vector3(focusWorld.x, Mathf.Max(focusWorld.y, 0.98f), focusWorld.z);
                ikController.SetLookAtPosition(glancePos, true);
            }
            MiyukiFoleyKind foley = slotKind == DeskMemorySlotKind.DeskKeepsake
                ? MiyukiFoleyKind.TeacupClink
                : MiyukiFoleyKind.WardrobeShimmer;
            OnInteractiveFoleyRequested?.Invoke(foley, 0.36f);
            OnDeskMemorySlotInteracted?.Invoke(slotKind, focusWorld);
            return true;
        }

        public bool TryRaycastClickableRoomObject(Ray ray, out ClickableRoomObjectKind kind, out Vector3 hitPoint)
        {
            ClickableRoomObjectController.EnsureInteractablesForActiveStage(backdropController);
            ClickableRoomObjectController.SetOverlayHidden(_isOverlayMode);
            return ClickableRoomObjectController.TryRaycastRoomObject(ray, 50f, out kind, out hitPoint);
        }

        public bool InteractWithRoomObject(ClickableRoomObjectKind kind, Vector3? hitWorldPos = null)
        {
            bool isBlocked = IsAsmrHeadRestActive || IsBlockedByDanceOrRhythm();
            return ClickableRoomObjectController.InteractWithRoomObject(
                kind,
                hitWorldPos,
                AvatarRoot.transform,
                ikController,
                backdropController,
                RoomNavigationController,
                _isOverlayMode,
                isBlocked,
                cameraDirector,
                SetSeatedMode,
                environmentDirector);
        }

        public bool TryWalkToRoomAnchor(RoomAnchorKind anchor, bool immediate = false)
        {
            bool isLivePoseBlocked = _livePoseOverrideProvider != null && _livePoseOverrideProvider.IsLivePoseOverrideActive;
            bool isBlocked = IsAsmrHeadRestActive || IsBlockedByDanceOrRhythm() || isLivePoseBlocked;
            if (!isBlocked && !_isOverlayMode)
            {
                _cursorToyController?.ClearToy(ikController);
                _interactivePropController?.ReleaseToRest(ikController, immediate: true);
                _handPoseController?.Clear(immediate: true);
                _tactilePlayController?.NotifyBlockedByActivity(PoseCompositor, AvatarRoot.transform);
            }
            StudioBackdropPreset preset = backdropController != null
                ? backdropController.ActivePreset
                : MiyukiBackdropController.ParsePreset(currentBackdropPreset);
            return RoomNavigationController.TryWalkToAnchor(
                anchor,
                preset,
                AvatarRoot.transform,
                _isOverlayMode,
                isBlocked,
                immediate,
                cameraDirector,
                SetSeatedMode);
        }

        public void CancelRoomNavigation(bool snapToHome = false)
        {
            _roomNavigationController?.CancelNavigation(AvatarRoot.transform, snapToHome, cameraDirector);
        }

        public MotionMatchingDiagnostics CurrentMotionMatchingDiagnostics =>
            _roomNavigationController != null ? _roomNavigationController.MotionDiagnostics : default;

        public void SetLocomotionSurfaceContactProvider(ISurfaceContactProvider provider)
        {
            RoomNavigationController.SetSurfaceContactProvider(
                provider ?? new PhysicsSurfaceContactProvider(AvatarRoot != null ? AvatarRoot.transform : transform));
        }

        public int RegisterLocomotionVrmaClip(
            VrmaMotionClip clip,
            LocomotionActionTag tag = LocomotionActionTag.CustomVrma,
            float nominalSpeedMps = 0.85f,
            float nominalYawRateDegPerSec = 0f,
            bool loop = true)
        {
            return RoomNavigationController.RegisterLocomotionVrmaClip(clip, tag, nominalSpeedMps, nominalYawRateDegPerSec, loop);
        }

        public void StepInteractivePlayForPreview(float dt)
        {
            Transform rootTf = AvatarRoot.transform;
            bool isAsmr = IsAsmrHeadRestActive;
            bool isGroupDancing = IsGroupDanceActiveInternal();
            bool isDanceBlocked = (danceController != null && danceController.IsDanceActive) || isGroupDancing;
            bool isRhythmActive = IsRhythmCheerActive && !isGroupDancing && !isAsmr;
            _clickableRoomObjectController?.SetModeHidden(isDanceBlocked || isArPassthrough || isAsmr || isRhythmActive);
            if (isDanceBlocked)
            {
                _cursorToyController?.NotifyBlockedByActivity(ikController);
                _tactilePlayController?.NotifyBlockedByActivity(PoseCompositor, rootTf);
                _interactivePropController?.NotifyBlockedByActivity(ikController);
                _clickableRoomObjectController?.NotifyBlockedByActivity(ikController);
                _handPoseController?.NotifyBlockedByActivity();
                if (isGroupDancing)
                {
                    _rhythmCheerController?.NotifyBlockedByActivity();
                    ExpressionController.ClearRhythmCheerWinkIfActive(vrmInstance, characterMesh, characterMeshes);
                }
                _roomNavigationController?.NotifyBlockedByActivity(rootTf, cameraDirector, snapToHome: !isGroupDancing);
                ExpressionController.ClearTactileOverlayIfActive(vrmInstance, characterMesh, characterMeshes);
                return;
            }
            if (isAsmr)
            {
                _clickableRoomObjectController?.NotifyBlockedByActivity(ikController);
                _rhythmCheerController?.NotifyBlockedByActivity();
            }
            bool lowerBlocked = isAsmr || isRhythmActive;
            _roomNavigationController?.StepNavigationAndPose(dt, rootTf, PoseCompositor, characterAnimator, vrmInstance, cameraDirector, _isOverlayMode, lowerBlocked, SetSeatedMode);
            _cursorToyController?.StepToyAndLookAt(dt, rootTf, ikController, isSeatedMode, lowerBlocked, mainCamera != null ? mainCamera : Camera.main);
            _interactivePropController?.StepPropLookAt(dt, rootTf, ikController, isSeatedMode, lowerBlocked);
            bool suppressRoomLookAt = lowerBlocked || (_cursorToyController != null && _cursorToyController.IsActive) || (_interactivePropController != null && _interactivePropController.IsActive);
            _clickableRoomObjectController?.StepGlanceLookAt(dt, ikController, suppressRoomLookAt);
            StepHoloChalkGlanceLookAt(dt, suppressRoomLookAt || _isOverlayMode || isArPassthrough || _isHoloChalkStorySuppressed);
            _tactilePlayController?.StepPoseAndArmIk(dt, rootTf, ikController, PoseCompositor, characterAnimator, vrmInstance, isSeatedMode, isAsmr, isSpeaking, isRhythmActive);
            _interactivePropController?.StepPropPoseAndArmIk(dt, rootTf, ikController, PoseCompositor, characterAnimator, vrmInstance, isSeatedMode, isAsmr, isRhythmActive);
            _handPoseController?.StepPresentationPose(dt, rootTf, PoseCompositor, characterAnimator, vrmInstance, isSeatedMode, lowerBlocked);
            SyncHoloChalkBoardState(dt, isAsmr, isRhythmActive || IsBlockedByDanceOrRhythm());
            bool suppressToyArm = lowerBlocked ||
                                  (_tactilePlayController != null && _tactilePlayController.IsHandReachActive) ||
                                  (_interactivePropController != null && _interactivePropController.IsActive) ||
                                  (_handPoseController != null && _handPoseController.IsActive);
            _cursorToyController?.StepToyArmIkAndCatch(dt, rootTf, ikController, PoseCompositor, characterAnimator, vrmInstance, isSeatedMode, suppressToyArm);
            _clickableRoomObjectController?.StepVisualFeedback(dt, ikController, suppressRoomLookAt);
            TactileFacialOverlay interactiveFacial = ComputeCombinedTactileFacialOverlay();
            ExpressionController.StepMicroAndDrapeExpressions(isSeatedMode, PoseCompositor.HeadpatDynamicsWeight, in interactiveFacial, vrmInstance, characterMesh, characterMeshes);
        }

        private MiyukiCursorToyController EnsureCursorToyController()
        {
            if (_cursorToyController == null)
            {
                _cursorToyController = new MiyukiCursorToyController();
                _cursorToyController.OnToyCaught += HandleCursorToyCaught;
            }
            return _cursorToyController;
        }

        private MiyukiInteractivePropController EnsureInteractivePropController()
        {
            if (_interactivePropController == null)
            {
                _interactivePropController = new MiyukiInteractivePropController();
                _interactivePropController.OnPropHandedOff += HandleInteractivePropHandedOff;
                _interactivePropController.OnFoleyRequested += HandleInteractiveFoleyRequested;
            }
            return _interactivePropController;
        }

        private MiyukiClickableRoomObjectController EnsureClickableRoomObjectController()
        {
            if (_clickableRoomObjectController == null)
            {
                _clickableRoomObjectController = new MiyukiClickableRoomObjectController();
                _clickableRoomObjectController.OnRoomObjectInteracted += HandleRoomObjectInteracted;
                _clickableRoomObjectController.OnRadioToggleOrSkipRequested += HandleRadioRoomObjectToggled;
                _clickableRoomObjectController.OnFoleyRequested += HandleInteractiveFoleyRequested;
            }
            return _clickableRoomObjectController;
        }

        private MiyukiRoomNavigationController EnsureRoomNavigationController()
        {
            if (_roomNavigationController == null)
            {
                _roomNavigationController = new MiyukiRoomNavigationController();
                _roomNavigationController.SetSurfaceContactProvider(
                    new PhysicsSurfaceContactProvider(AvatarRoot != null ? AvatarRoot.transform : transform));
                _roomNavigationController.OnAnchorArrived += HandleRoomAnchorArrived;
            }
            return _roomNavigationController;
        }

        private void HandleCursorToyCaught(CursorToyKind toy, Vector3 catchPos, int catchCount)
        {
            OnCursorToyCaught?.Invoke(toy, catchPos, catchCount);
        }

        private void HandleInteractivePropHandedOff(InteractivePropKind propKind)
        {
            OnInteractivePropHandedOff?.Invoke(propKind);
        }

        private void HandleRoomObjectInteracted(ClickableRoomObjectKind kind, string detail)
        {
            OnRoomObjectInteracted?.Invoke(kind, detail);
        }

        private void HandleRoomAnchorArrived(RoomAnchorKind anchor)
        {
            OnRoomAnchorArrived?.Invoke(anchor);
        }

        private void HandleRadioRoomObjectToggled()
        {
            OnRadioRoomObjectToggled?.Invoke();
        }

        private void HandleInteractiveFoleyRequested(MiyukiFoleyKind kind, float intensity)
        {
            OnInteractiveFoleyRequested?.Invoke(kind, intensity);
        }

        public bool IsGroupDanceActive => IsGroupDanceActiveInternal();

        public void YieldLowerPriorityInteractiveStates(
            bool cancelRoomNav = false,
            bool releaseProp = true,
            bool clearToy = true,
            bool clearTactile = true,
            bool clearHandSign = true,
            bool stopRhythmCheer = false)
        {
            Transform rootTf = AvatarRoot != null ? AvatarRoot.transform : transform;
            if (clearToy) _cursorToyController?.ClearToy(ikController);
            if (clearTactile)
            {
                _tactilePlayController?.NotifyBlockedByActivity(PoseCompositor, rootTf);
                ExpressionController.ClearTactileOverlayIfActive(vrmInstance, characterMesh, characterMeshes);
            }
            if (releaseProp) _interactivePropController?.ReleaseToRest(ikController, immediate: true);
            if (clearHandSign) _handPoseController?.Clear(immediate: true);
            if (cancelRoomNav || releaseProp || clearHandSign || stopRhythmCheer)
            {
                _clickableRoomObjectController?.NotifyBlockedByActivity(ikController);
            }
            if (cancelRoomNav)
            {
                bool wasOffDesk = _roomNavigationController != null && _roomNavigationController.IsAwayFromDesk;
                _roomNavigationController?.CancelNavigation(rootTf, snapToHome: true, cameraDirector);
                if (wasOffDesk && !_isOverlayMode && !isArPassthrough &&
                    (danceController == null || !danceController.IsDanceActive) && !IsGroupDanceActiveInternal())
                {
                    SyncSeatedStateToActivePreset();
                }
            }
            if (stopRhythmCheer)
            {
                _rhythmCheerController?.NotifyBlockedByActivity();
                ExpressionController.ClearRhythmCheerWinkIfActive(vrmInstance, characterMesh, characterMeshes);
            }
        }

        private bool IsGroupDanceActiveInternal()
        {
            GroupDanceDirector gd = _cachedGroupDanceDirector ?? _avatarContext?.GroupDanceDirector;
            return gd != null && gd.IsGroupDanceActive;
        }

        private bool IsBlockedByDanceOrRhythm() =>
            (danceController != null && danceController.IsDanceActive) || IsGroupDanceActiveInternal() || IsRhythmCheerActive;

        private TactileFacialOverlay ComputeCombinedTactileFacialOverlay()
        {
            TactileFacialOverlay tactile = _tactilePlayController != null ? _tactilePlayController.CurrentFacialOverlay : default;
            TactileFacialOverlay toy = _cursorToyController != null ? _cursorToyController.CurrentFacialOverlay : default;
            TactileFacialOverlay prop = _interactivePropController != null ? _interactivePropController.CurrentFacialOverlay : default;
            TactileFacialOverlay roomNav = _roomNavigationController != null ? _roomNavigationController.CurrentFacialOverlay : default;
            TactileFacialOverlay handPose = _handPoseController != null ? _handPoseController.CurrentFacialOverlay : default;
            TactileFacialOverlay rhythm = _rhythmCheerController != null ? _rhythmCheerController.CurrentFacialOverlay : default;
            TactileFacialOverlay combined = TactileFacialOverlay.Combine(in tactile, in toy);
            combined = TactileFacialOverlay.Combine(in combined, in prop);
            combined = TactileFacialOverlay.Combine(in combined, in roomNav);
            combined = TactileFacialOverlay.Combine(in combined, in handPose);
            return TactileFacialOverlay.Combine(in combined, in rhythm);
        }

        // ---------------------------------------------------------------------
        // Interactive Companion Phase 2A: Living Mood, Circadian Routine & Bond Visuals
        // ---------------------------------------------------------------------
        public float CurrentPostureEnergyMultiplier => PoseCompositor.PostureEnergyMultiplier;
        public float CurrentSleepyLeanBias01 => PoseCompositor.SleepyLeanBias01;
        public float CurrentBlinkCadenceMultiplier => ExpressionController.BlinkCadenceMultiplier;
        public float CurrentMoodSleepyHalfLidBias => ExpressionController.MoodSleepyHalfLidBias;
        public float CurrentMoodSoftCatSmileBias => ExpressionController.MoodSoftCatSmileBias;
        public float CurrentMoodCheekBlushBias => ExpressionController.MoodCheekBlushBias;
        public bool IsStarlightLanternVariantEnabled => _interactivePropController != null && _interactivePropController.StarlightLanternVariantEnabled;
        public bool IsBondVelvetRibbonAccentEnabled => wardrobeController != null && wardrobeController.BondVelvetRibbonAccentEnabled;
        public bool IsBondCrownAuraEnabled => wardrobeController != null && wardrobeController.BondCrownAuraEnabled;

        public void SetCompanionMoodAndRoutineBias(
            CompanionMoodKind mood,
            float energy01,
            CircadianRoutineSlot routineSlot)
        {
            CompanionVisualBias bias = CircadianRoutineSchedule.ComputeVisualBias(mood, energy01, routineSlot);
            SetCompanionMoodAndRoutineBias(
                bias.PostureEnergyMultiplier,
                bias.SleepyLeanBias01,
                bias.SleepyHalfLidBias,
                bias.SoftCatSmileBias,
                bias.CheekBlushBias,
                bias.BlinkCadenceMultiplier);
        }

        public void SetCompanionMoodAndRoutineBias(
            float postureEnergyMultiplier,
            float sleepyLean01,
            float sleepyHalfLidBias,
            float softCatSmileBias,
            float cheekBlushBias,
            float blinkCadenceMultiplier)
        {
            PoseCompositor.SetMoodAndRoutinePostureBias(postureEnergyMultiplier, sleepyLean01);
            ExpressionController.SetMoodMicroExpressionBias(
                sleepyHalfLidBias,
                softCatSmileBias,
                cheekBlushBias,
                blinkCadenceMultiplier);
        }

        public void SetBondRewardVisuals(
            bool starlightLanternVariant,
            bool velvetRibbonAccent,
            bool crownAura)
        {
            if (starlightLanternVariant || _interactivePropController != null)
            {
                InteractivePropController.SetStarlightLanternVariantEnabled(starlightLanternVariant);
            }
            if (wardrobeController != null)
            {
                wardrobeController.SetBondVelvetRibbonAccentEnabled(velvetRibbonAccent);
                wardrobeController.SetBondCrownAuraEnabled(crownAura);
            }
        }

        public bool TriggerHeartBowGesture(float durationSec = 2.8f)
        {
            bool isBlocked = IsAsmrHeadRestActive || IsBlockedByDanceOrRhythm();
            if (isBlocked) return false;
            SetExpression("happy");
            SetGesture("HeartBow", durationSec);
            return true;
        }

        // ---------------------------------------------------------------------
        // Interactive Companion Phase 2B: Rhythm Cheer & 30-Finger RPS Hand Poses
        // ---------------------------------------------------------------------
        private MiyukiRhythmCheerController EnsureRhythmCheerController()
        {
            if (_rhythmCheerController == null)
            {
                _rhythmCheerController = new MiyukiRhythmCheerController();
            }
            _rhythmCheerController.BindControllers(danceController, backdropController);
            return _rhythmCheerController;
        }

        public void BindExternalRhythmClockProvider(Func<(bool Active, float BeatFloat, float Bpm)> provider)
        {
            EnsureRhythmCheerController().BindExternalClockProvider(provider);
        }

        public bool StartRhythmCheerSession(
            float durationSeconds = MiyukiRhythmCheerController.DefaultSessionDurationSeconds,
            float fallbackBpm = 120f)
        {
            if (IsAsmrHeadRestActive || IsGroupDanceActiveInternal() || _isOverlayMode) return false;
            YieldLowerPriorityInteractiveStates(
                cancelRoomNav: _roomNavigationController != null && _roomNavigationController.IsAwayFromDesk,
                releaseProp: true,
                clearToy: true,
                clearTactile: true,
                clearHandSign: true,
                stopRhythmCheer: false);
            MiyukiRhythmCheerController ctrl = EnsureRhythmCheerController();
            ctrl.StartSession(durationSeconds, fallbackBpm);
            return ctrl.IsActive;
        }

        public RhythmCheerSessionSummary StopRhythmCheerSession(bool emitSummary = true)
        {
            return _rhythmCheerController != null
                ? _rhythmCheerController.StopSession(emitSummary)
                : default;
        }

        public RhythmCheerTapResult EvaluateRhythmCheerTap(float? beatFloatOverride = null, float? bpmOverride = null)
        {
            return EnsureRhythmCheerController().EvaluateBeatTap(beatFloatOverride, bpmOverride, AvatarRoot.transform);
        }

        public bool SetPresentedHandSign(
            MiyukiHandSignKind sign,
            bool useLeftHand = false,
            float bouncePhase01 = 0f,
            float holdSeconds = 0f,
            TactileFacialOverlay? facialOverlay = null,
            bool immediate = false)
        {
            bool isBlocked = IsAsmrHeadRestActive || IsBlockedByDanceOrRhythm();
            if (isBlocked)
            {
                _handPoseController?.NotifyBlockedByActivity();
                return false;
            }
            if (sign != MiyukiHandSignKind.Neutral)
            {
                YieldLowerPriorityInteractiveStates(
                    cancelRoomNav: _roomNavigationController != null && _roomNavigationController.IsAwayFromDesk,
                    releaseProp: true,
                    clearToy: true,
                    clearTactile: true,
                    clearHandSign: false,
                    stopRhythmCheer: false);
            }
            HandPoseController.SetPresentedHandSign(sign, useLeftHand, bouncePhase01, holdSeconds, facialOverlay, immediate);
            return true;
        }

        public void ClearPresentedHandSign(bool immediate = false)
        {
            _handPoseController?.Clear(immediate);
        }

        // ---------------------------------------------------------------------
        // Roadmap #5 (C1): Socratic Holo-Chalk Board & Pointing Arm IK
        // ---------------------------------------------------------------------
        private bool IsHoloChalkBlockedByActivity(bool isAsmr, bool isDanceOrRhythm) =>
            isAsmr || isDanceOrRhythm || _isHoloChalkStorySuppressed;

        private void SyncHoloChalkBoardState(float dt, bool isAsmr, bool isDanceOrRhythm)
        {
            if (_holoChalkBoardController == null) return;
            bool blocked = IsHoloChalkBlockedByActivity(isAsmr, isDanceOrRhythm);
            bool openFloor = backdropController != null && backdropController.IsDanceMode;
            GameObject cozyDesk = backdropController != null ? backdropController.CozyStudyDeskRoot : null;
            _holoChalkBoardController.SyncVisibility(blocked, _isOverlayMode || isArPassthrough, openFloor, cozyDesk, dt);
        }

        private void StepHoloChalkGlanceLookAt(float dt, bool suppressed)
        {
            if (_holoChalkGlanceRemainingSec <= 0f) return;
            if (suppressed || !IsHoloChalkBoardVisible)
            {
                _holoChalkGlanceRemainingSec = 0f;
                if (ikController != null) ikController.SetLookAtPosition(_holoChalkGlanceTargetWorld, false);
                return;
            }
            _holoChalkGlanceRemainingSec -= Mathf.Clamp(dt, 0f, 0.1f);
            bool active = _holoChalkGlanceRemainingSec > 0f;
            if (!active) _holoChalkGlanceRemainingSec = 0f;
            if (ikController != null) ikController.SetLookAtPosition(_holoChalkGlanceTargetWorld, active);
        }

        public bool SetHoloChalkBoardState(HoloChalkBoardRenderData data)
        {
            bool isAsmr = IsAsmrHeadRestActive;
            bool isDanceOrRhythm = IsBlockedByDanceOrRhythm();
            bool blocked = IsHoloChalkBlockedByActivity(isAsmr, isDanceOrRhythm);
            bool openFloor = backdropController != null && backdropController.IsDanceMode;
            GameObject cozyDesk = backdropController != null ? backdropController.CozyStudyDeskRoot : null;
            Transform parentAnchor = backdropController != null ? backdropController.transform : null;

            HoloChalkBoardController.SetBoardState(
                data,
                parentAnchor,
                cozyDesk,
                isBlockedByActivity: blocked,
                isOverlayMode: _isOverlayMode || isArPassthrough,
                isOpenFloorDanceActive: openFloor);

            return HoloChalkBoardController.IsEffectivelyVisible;
        }

        public void ClearHoloChalkBoard()
        {
            _holoChalkGlanceRemainingSec = 0f;
            if (ikController != null) ikController.SetLookAtPosition(_holoChalkGlanceTargetWorld, false);
            if (_handPoseController != null && _handPoseController.ActiveSign == MiyukiHandSignKind.Point)
            {
                _handPoseController.Clear(immediate: false);
            }
            bool openFloor = backdropController != null && backdropController.IsDanceMode;
            _holoChalkBoardController?.Clear(openFloor);
        }

        public bool PointAtHoloChalk(
            HoloChalkHighlightSide side,
            int bulletIndex = -1,
            float holdSeconds = 3.2f,
            bool immediate = false)
        {
            bool isBlocked = IsAsmrHeadRestActive || IsBlockedByDanceOrRhythm() || _isOverlayMode || isArPassthrough || _isHoloChalkStorySuppressed;
            if (isBlocked || _holoChalkBoardController == null || !_holoChalkBoardController.IsEffectivelyVisible)
            {
                return false;
            }

            YieldLowerPriorityInteractiveStates(
                cancelRoomNav: _roomNavigationController != null && _roomNavigationController.IsAwayFromDesk,
                releaseProp: true,
                clearToy: true,
                clearTactile: true,
                clearHandSign: false,
                stopRhythmCheer: false);

            Vector3 targetWorld = _holoChalkBoardController.GetHighlightWorldPoint(side, bulletIndex);
            HandPoseController.SetPointAtWorldTarget(
                targetWorld,
                useLeftHand: null,
                holdSeconds: holdSeconds,
                facialOverlay: null,
                immediate: immediate);

            _holoChalkGlanceTargetWorld = targetWorld;
            _holoChalkGlanceRemainingSec = Mathf.Clamp(holdSeconds * 0.65f, 0.8f, 2.4f);
            if (immediate && ikController != null)
            {
                ikController.SetLookAtPosition(targetWorld, true);
            }
            return true;
        }

        public void SetHoloChalkDrawerShift(bool shifted)
        {
            _holoChalkBoardController?.SetDrawerShifted(shifted);
        }

        public void SetHoloChalkStorySuppressed(bool suppressed)
        {
            _isHoloChalkStorySuppressed = suppressed;
            SyncHoloChalkBoardState(0f, IsAsmrHeadRestActive, IsBlockedByDanceOrRhythm());
            if (suppressed && _handPoseController != null && _handPoseController.ActiveSign == MiyukiHandSignKind.Point)
            {
                _handPoseController.Clear(immediate: true);
            }
        }

        public HoloChalkBoardDiagnostics GetHoloChalkBoardDiagnostics()
        {
            return _holoChalkBoardController != null
                ? _holoChalkBoardController.GetDiagnostics()
                : default;
        }

        // ---------------------------------------------------------------------
        // Serialization DTOs
        // ---------------------------------------------------------------------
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
    }
}

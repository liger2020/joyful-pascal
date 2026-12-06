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

        private static readonly Dictionary<string, (ExpressionPreset preset, string[] shapeNames)> EmotionBlendShapeMap =
            new Dictionary<string, (ExpressionPreset, string[])>(StringComparer.OrdinalIgnoreCase)
            {
                { "neutral", (ExpressionPreset.neutral, Array.Empty<string>()) },
                { "happy", (ExpressionPreset.happy, new[] { "Face.M_F00_000_00_Fcl_ALL_Joy", "happy" }) },
                { "angry", (ExpressionPreset.angry, new[] { "Face.M_F00_000_00_Fcl_ALL_Angry", "angry" }) },
                { "sad", (ExpressionPreset.sad, new[] { "Face.M_F00_000_00_Fcl_ALL_Sorrow", "sad" }) },
                { "relaxed", (ExpressionPreset.relaxed, new[] { "Face.M_F00_000_00_Fcl_ALL_Fun", "relaxed" }) },
                { "surprised", (ExpressionPreset.surprised, new[] { "Face.M_F00_000_00_Fcl_ALL_Surprised", "surprised" }) }
            };

        private static readonly Dictionary<string, (ExpressionPreset preset, string[] shapeNames)> VisemeBlendShapeMap =
            new Dictionary<string, (ExpressionPreset, string[])>(StringComparer.OrdinalIgnoreCase)
            {
                { "aa", (ExpressionPreset.aa, new[] { "Face.M_F00_000_00_Fcl_MTH_A", "aa" }) },
                { "ih", (ExpressionPreset.ih, new[] { "Face.M_F00_000_00_Fcl_MTH_I", "ih" }) },
                { "ou", (ExpressionPreset.ou, new[] { "Face.M_F00_000_00_Fcl_MTH_U", "ou" }) },
                { "ee", (ExpressionPreset.ee, new[] { "Face.M_F00_000_00_Fcl_MTH_E", "ee" }) },
                { "oh", (ExpressionPreset.oh, new[] { "Face.M_F00_000_00_Fcl_MTH_O", "oh" }) }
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
        [SerializeField] private string currentLiveliness = "natural";
        [SerializeField] private bool isSpeaking = false;
        [SerializeField] private bool isListening = false;
        [SerializeField] private bool isThinking = false;
        [SerializeField] private bool isArPassthrough = false;
        [SerializeField] private bool isSeatedMode = false;

        private const float GestureCrossFadeSeconds = 0.28f;
        private const string TouchSpringColliderObjectName = "MiyukiTouchSpringCollider";

        private float _gestureTimer;
        private GestureClipData _activeGestureClip;
        private GestureClipData _previousGestureClip;
        private float _gesturePlaybackTime;
        private float _previousPlaybackTime;
        private float _gestureBlendWeight = 1f;
        private float _elapsedDynamicsTime;

        private readonly QuaternionSpringDamper _boneSpringDamper = new QuaternionSpringDamper();
        private readonly OrganicLayerEvaluator _organicEvaluator = new OrganicLayerEvaluator();
        private readonly VisemeCoarticulationDamper _visemeDamper = new VisemeCoarticulationDamper(ValidVisemes);
        private readonly Dictionary<string, float> _visemeWeightsOut = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _currentEmotionWeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private bool _useCoarticulatedVisemes;
        private float _expressionBlendSeconds = 0.16f;

        private float _listeningIntensity;
        private bool _isHeadpatStroking;
        private Vector2 _headpatStrokeDelta;
        private Vector2 _windowDragVelocityPxPerSec;

        private float _eyeYawDeg;
        private float _eyePitchDeg;
        private float _headYawDeg;
        private float _headPitchDeg;
        private float _chestYawDeg;
        private float _chestPitchDeg;
        private Transform _hipsBone;
        private Transform _chestBone;
        private Transform _leftUpperLegBone;
        private Transform _rightUpperLegBone;
        private Transform _leftLowerLegBone;
        private Transform _rightLowerLegBone;
        private Transform _leftFootBone;
        private Transform _rightFootBone;
        private Transform _leftToesBone;
        private Transform _rightToesBone;
        private Transform _leftShoulderBone;
        private Transform _rightShoulderBone;
        private Transform _leftUpperArmBone;
        private Transform _rightUpperArmBone;
        private Transform _leftLowerArmBone;
        private Transform _rightLowerArmBone;
        private Transform _leftHandBone;
        private Transform _rightHandBone;
        private Transform _upperChestBone;
        private Transform _neckBone;
        private Transform _headBone;
        private Transform _jawBone;
        private Transform _leftEyeBone;
        private Transform _rightEyeBone;
        private Transform _ahogeBone;

        private float _coupledJawOpenWeight;
        private float _coupledCheekSmileWeight;

        private Transform _deskSpringColliderTransform;
        private Transform _deskTopPlaneColliderTransform;
        private Transform _chairBackSpringColliderTransform;
        private float _sitChairDrapeWeight;
        private float _leanDeskDrapeWeight;
        private float _asmrLookUpWeight;
        private float _asmrConvergenceDeg;
        private readonly Dictionary<string, float> _microExpressionWeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        private float _headpatDynamicsWeight;
        private bool _hasCapturedClipArmTargets;
        private Vector3 _clipLeftWristTargetWorld;
        private Vector3 _clipRightWristTargetWorld;
        private Vector3 _clipLeftElbowPoleWorld;
        private Vector3 _clipRightElbowPoleWorld;
        private Quaternion _clipLeftHandRotWorld = Quaternion.identity;
        private Quaternion _clipRightHandRotWorld = Quaternion.identity;
        private readonly List<(Transform bone, Quaternion localRotation)> _springBoneInitPoses = new List<(Transform, Quaternion)>();
        private readonly Dictionary<Transform, Quaternion> _springBoneInitRotByTransform = new Dictionary<Transform, Quaternion>();

        private Camera _overlaySsaaCamera;
        private RenderTexture _overlaySsaaHdrRt;
        private int _savedMainCamCullingMask = -1;
        private bool _hasSavedMainCamCullingMask;
        private bool _isRenderingOverlaySsaa;
        private static readonly int ShaderIdOverlaySsaaActive = Shader.PropertyToID("_MiyukiOverlaySsaaActive");
        private static readonly int ShaderIdOverlaySsaaTex = Shader.PropertyToID("_MiyukiOverlaySsaaTex");
        private static readonly int ShaderIdOverlaySsaaTexelSize = Shader.PropertyToID("_MiyukiOverlaySsaaTex_TexelSize");

        private Transform _touchSpringColliderTransform;
        private VRM10SpringBoneCollider _touchSpringCollider;
        private VRM10SpringBoneColliderGroup _touchSpringColliderGroup;
        private bool _touchColliderPendingReconstruct;
        private bool _touchColliderActive;
        private Vector3 _touchColliderGoalWorldPos = new Vector3(0f, 10f, 0f);
        private Vector3 _touchColliderCurrentWorldPos = new Vector3(0f, 10f, 0f);

        private bool _hasCameraInitialized;
        private Vector3 _camGoalPos = new Vector3(0f, 1.24f, 1.58f);
        private Vector3 _camGoalTarget = new Vector3(0f, 1.16f, 0f);
        private Vector3 _camCurrentTarget = new Vector3(0f, 1.16f, 0f);
        private Vector3 _camPosVelocity;
        private Vector3 _camTargetVelocity;

        private bool _hasLightsInitialized;
        private Color _goalHemiSky = Color.white;
        private Color _goalHemiGround = new Color(0.200f, 0.255f, 0.333f);
        private float _goalHemiIntensity = 0.70f;
        private Color _curHemiSky = Color.white;
        private Color _curHemiGround = new Color(0.200f, 0.255f, 0.333f);
        private float _curHemiIntensity = 0.70f;
        private Color _goalKeyCol = Color.white;
        private float _goalKeyInt = 0.95f;
        private Vector3 _goalKeyPos = new Vector3(1.2f, 2.2f, 2.6f);
        private Color _goalFillCol = Color.white;
        private float _goalFillInt = 0.35f;
        private Vector3 _goalFillPos = new Vector3(-1.6f, 1.5f, 2.0f);
        private Color _goalRimCol = Color.white;
        private float _goalRimInt = 0.45f;
        private Vector3 _goalRimPos = new Vector3(0f, 2.2f, -2.4f);

        private float _currentBlinkWeight;
        private float _currentBust;
        private float _currentWaist;
        private float _currentHip;
        private float _currentThigh;
        private bool _isOverlayMode;
        private bool _studioPoseActivated;
        private Quaternion _headRestLocalToRootRot = Quaternion.identity;
        private bool _headRestCaptured;
        private Vector2 _eyeSpringPos;
        private Vector2 _eyeSpringVel;
        private Vector3 _lastHeadFwdForJiggle;
        private bool _hasLastHeadFwdForJiggle;

        private static readonly int ShaderIdHeadForwardWS = Shader.PropertyToID("_HeadForwardWS");
        private static readonly int ShaderIdHeadRightWS = Shader.PropertyToID("_HeadRightWS");
        private static readonly int ShaderIdHeadUpWS = Shader.PropertyToID("_HeadUpWS");
        private static readonly int ShaderIdEyeMicroJiggle = Shader.PropertyToID("_EyeMicroJiggle");
        private static readonly int ShaderIdEyeSparklePulse = Shader.PropertyToID("_EyeSparklePulse");
        private static readonly int ShaderIdEyeDilation = Shader.PropertyToID("_EyeDilation");
        private static readonly int ShaderIdMiyukiRimColor = Shader.PropertyToID("_MiyukiRimColor");
        private static readonly int ShaderIdMiyukiRimIntensity = Shader.PropertyToID("_MiyukiRimIntensity");
        private static readonly int ShaderIdMiyukiFillColor = Shader.PropertyToID("_MiyukiFillColor");
        private static readonly int ShaderIdWardrobeShimmerPulse = Shader.PropertyToID("_MiyukiWardrobeShimmerPulse");
        private float _wardrobeShimmerRemaining;
        private float _wardrobeShimmerDuration = 0.35f;

        private List<GestureClipData> _templateGestureClips;

        private struct BoneRestPose
        {
            public Transform bone;
            public Vector3 localPosition;
            public Quaternion localRotation;
            public Quaternion initWorldRotation;
        }

        private readonly List<BoneRestPose> _restPoses = new List<BoneRestPose>();
        private readonly Dictionary<Transform, BoneRestPose> _restPoseByTransform = new Dictionary<Transform, BoneRestPose>();
        private Dictionary<Transform, BoneRestPose> _vrmaTPoseByTransform;
        private readonly Dictionary<HumanBodyBones, Transform> _humanBoneCache = new Dictionary<HumanBodyBones, Transform>(64);
        private float _restFootMinLocalY = 0.1363f;
        private float _restToeMinLocalY = 0.035f;

        private struct CachedMorphBinding
        {
            public SkinnedMeshRenderer smr;
            public int index;
            public float weight;
        }

        private readonly Dictionary<SkinnedMeshRenderer, Dictionary<string, int>> _meshBlendShapeIndexCache =
            new Dictionary<SkinnedMeshRenderer, Dictionary<string, int>>(12);
        private readonly HashSet<ExpressionKey> _vrmRuntimeExpressionKeys = new HashSet<ExpressionKey>();
        private Vrm10Instance _cachedVrmKeysOwner;
        private readonly Dictionary<string, ExpressionKey> _customExpressionKeyCache =
            new Dictionary<string, ExpressionKey>(16, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CachedMorphBinding[]> _customMorphBindingCache =
            new Dictionary<string, CachedMorphBinding[]>(16, StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _activeExtraDanceCustomExprs = new List<string>(8);
        private bool _hasSavedLookAtTargetType;
        private VRM10ObjectLookAt.LookAtTargetTypes _savedLookAtTargetType;

        private bool _hasPrevLeftFootPos;
        private bool _hasPrevRightFootPos;
        private Vector3 _prevLeftFootWorldPos;
        private Vector3 _prevRightFootWorldPos;
        private bool _leftFootPlanted;
        private bool _rightFootPlanted;
        private Vector3 _leftFootPlantedWorldPos;
        private Vector3 _rightFootPlantedWorldPos;

        private static readonly ExpressionKey PresetBlinkKey = ExpressionKey.CreateFromPreset(ExpressionPreset.blink);
        private static readonly ExpressionKey PresetBlinkLeftKey = ExpressionKey.CreateFromPreset(ExpressionPreset.blinkLeft);
        private static readonly ExpressionKey PresetBlinkRightKey = ExpressionKey.CreateFromPreset(ExpressionPreset.blinkRight);
        private static readonly ExpressionKey PresetLookUpKey = ExpressionKey.CreateFromPreset(ExpressionPreset.lookUp);
        private static readonly ExpressionKey PresetLookDownKey = ExpressionKey.CreateFromPreset(ExpressionPreset.lookDown);
        private static readonly ExpressionKey PresetLookLeftKey = ExpressionKey.CreateFromPreset(ExpressionPreset.lookLeft);
        private static readonly ExpressionKey PresetLookRightKey = ExpressionKey.CreateFromPreset(ExpressionPreset.lookRight);
        private static readonly string[] BlinkFallbackShapeNames = { "Face.M_F00_000_00_Fcl_EYE_Close", "blink" };
        private static readonly string[] BlinkLeftFallbackShapeNames = { "Face.M_F00_000_00_Fcl_EYE_Close_L" };
        private static readonly string[] BlinkRightFallbackShapeNames = { "Face.M_F00_000_00_Fcl_EYE_Close_R" };
        private static readonly string[] LookUpFallbackShapeNames = { "lookUp" };
        private static readonly string[] LookDownFallbackShapeNames = { "lookDown" };
        private static readonly string[] LookLeftFallbackShapeNames = { "lookLeft" };
        private static readonly string[] LookRightFallbackShapeNames = { "lookRight" };
        private static readonly Dictionary<ExpressionPreset, ExpressionKey> PresetExpressionKeyCache =
            new Dictionary<ExpressionPreset, ExpressionKey>
            {
                { ExpressionPreset.happy, ExpressionKey.CreateFromPreset(ExpressionPreset.happy) },
                { ExpressionPreset.angry, ExpressionKey.CreateFromPreset(ExpressionPreset.angry) },
                { ExpressionPreset.sad, ExpressionKey.CreateFromPreset(ExpressionPreset.sad) },
                { ExpressionPreset.relaxed, ExpressionKey.CreateFromPreset(ExpressionPreset.relaxed) },
                { ExpressionPreset.surprised, ExpressionKey.CreateFromPreset(ExpressionPreset.surprised) },
                { ExpressionPreset.neutral, ExpressionKey.CreateFromPreset(ExpressionPreset.neutral) },
                { ExpressionPreset.aa, ExpressionKey.CreateFromPreset(ExpressionPreset.aa) },
                { ExpressionPreset.ih, ExpressionKey.CreateFromPreset(ExpressionPreset.ih) },
                { ExpressionPreset.ou, ExpressionKey.CreateFromPreset(ExpressionPreset.ou) },
                { ExpressionPreset.ee, ExpressionKey.CreateFromPreset(ExpressionPreset.ee) },
                { ExpressionPreset.oh, ExpressionKey.CreateFromPreset(ExpressionPreset.oh) },
                { ExpressionPreset.blink, PresetBlinkKey },
                { ExpressionPreset.blinkLeft, PresetBlinkLeftKey },
                { ExpressionPreset.blinkRight, PresetBlinkRightKey },
                { ExpressionPreset.lookUp, PresetLookUpKey },
                { ExpressionPreset.lookDown, PresetLookDownKey },
                { ExpressionPreset.lookLeft, PresetLookLeftKey },
                { ExpressionPreset.lookRight, PresetLookRightKey },
            };
        private static readonly HashSet<string> KnownDanceFacialKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "happy", "angry", "sad", "relaxed", "surprised", "neutral",
            "blink", "blinkLeft", "blinkRight",
            "aa", "ih", "ou", "ee", "oh",
            "lookUp", "lookDown", "lookLeft", "lookRight",
            "cheekBlush", "softCatSmile", "sleepyHalfLid", "curiousPout", "yawnOpen",
            "Sit_Chair_Drape", "Lean_Desk_Drape"
        };

        private readonly Dictionary<string, GestureClipData> _gestureLookup =
            new Dictionary<string, GestureClipData>(StringComparer.OrdinalIgnoreCase);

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
        public bool IsDesktopOverlayMode => _isOverlayMode;
        public float RestHipsHeightMeters =>
            (_hipsBone != null && _restPoseByTransform.TryGetValue(_hipsBone, out BoneRestPose hp))
                ? Mathf.Max(0.45f, hp.localPosition.y)
                : 0.944f;
        public bool IsSpeaking => isSpeaking;
        public bool IsListening => isListening;
        public float ListeningIntensity => _listeningIntensity;
        public bool IsThinking => isThinking;
        public bool IsOverlayMode => _isOverlayMode;
        public bool IsSeatedMode => isSeatedMode;
        public bool IsRuntimeArmIkActive => isSeatedMode && ikController != null;
        public float CurrentHeadpatDynamicsWeight => _headpatDynamicsWeight;
        public float CurrentHeadpatSquintWeight => _headpatDynamicsWeight * 0.48f;
        public float CurrentHeadpatBlushWeight => _headpatDynamicsWeight * 0.65f;
        public float CurrentCoupledJawOpenWeight => _coupledJawOpenWeight;
        public float CurrentCoupledCheekSmileWeight => _coupledCheekSmileWeight;
        public RenderTexture OverlaySsaaRenderTexture => _overlaySsaaHdrRt;
        public Camera OverlaySsaaCamera => _overlaySsaaCamera;
        public MiyukiIkController IkController => ikController;
        public Vrm10Instance ActiveVrmInstance => vrmInstance;
        public Transform HeadBone => _headBone;
        public Transform UpperChestBone => _upperChestBone;
        public Camera MainCamera => mainCamera;
        public GameObject AvatarRoot => avatarRoot != null ? avatarRoot : gameObject;
        public GameObject AvatarRootGameObject => AvatarRoot;
        public IReadOnlyList<GestureClipData> GestureClipTemplates =>
            (_templateGestureClips != null ? _templateGestureClips : gestureClips);

        private void Awake()
        {
            InitializeEmotionWeights();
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
            Shader.SetGlobalFloat(ShaderIdOverlaySsaaActive, 0f);
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= HandleBeginCameraRendering;
            ReleaseOverlaySsaaResources();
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
            _elapsedDynamicsTime += dt;

            EnsureTouchSpringColliderReconstructedIfReady();
            RestoreRestPoses();
            bool dancing = danceController != null && danceController.IsDanceActive;
            if (dancing)
            {
                danceController.StepDancePose(dt);
            }
            else
            {
                EvaluateGesturePose(dt);
                ApplySeatedLowerBodyPoseIfActive();
                EvaluateRuntimeSeatedArmIk(dt);
                ApplyLookAtOverlay(dt);
                ApplyAsmrEyeGazeOverlay();
                StepHeadpatDynamics(dt);
                danceController?.ApplySeatedMusicGrooveOverlay(dt);
                StepExpressionBlending(dt);
                StepSaccadeMicroBlinkOverlay();
                StepVisemeCoarticulation(dt);
                ApplyCoupledJawAndHeadSyllableMotion();
                StepMicroAndDrapeExpressions();
            }
            UpdateContactShadowsPublic();
            StepTouchSpringColliderPosition(dt);
            StepSeatedStageColliders();
            StepCameraTransition(dt);
            StepLightingTransition(dt);
            UpdateCharacterShaderGlobals(dt);

            // Decay transient drag velocity so release settles smoothly
            _windowDragVelocityPxPerSec = Vector2.Lerp(_windowDragVelocityPxPerSec, Vector2.zero, 1f - Mathf.Exp(-10f * dt));
        }

        private void InitializeEmotionWeights()
        {
            foreach (string em in ValidEmotions)
            {
                _currentEmotionWeights[em] = string.Equals(em, currentEmotion, StringComparison.OrdinalIgnoreCase) ? 1f : 0f;
            }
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
            _vrmaTPoseByTransform?.Clear();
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
            ApplyAnimeMToonPolish(targetRoot);
            EnsureVrmExpressionCache();
            wardrobeController?.ApplyWardrobeVisibilityImmediate();
            EnsureTouchSpringCollider();
            ikController?.RebindCharacter(targetRoot.transform, characterAnimator, _headBone);
        }

        /// <summary>
        /// Rebinds the bridge onto a newly loaded or fallback avatar hierarchy (for runtime VRM hot-swap).
        /// </summary>
        public void RebindAvatarRoot(GameObject newAvatarRoot, Vrm10Instance newVrm, List<GestureClipData> rebuiltClips)
        {
            CacheTemplateClipsIfNeeded();
            _cachedVrmKeysOwner = null;
            _meshBlendShapeIndexCache.Clear();

            avatarRoot = newAvatarRoot != null ? newAvatarRoot : gameObject;
            vrmInstance = newVrm != null ? newVrm : avatarRoot.GetComponentInChildren<Vrm10Instance>(true);
            characterAnimator = avatarRoot.GetComponentInChildren<Animator>(true);
            characterMeshes = avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            characterMesh = SelectPrimaryFaceMesh(characterMeshes);

            gestureClips = rebuiltClips ?? new List<GestureClipData>();

            RebindHumanoidBoneReferences();
            ApplyAnimeMToonPolish(avatarRoot);
            EnsureVrmExpressionCache();
            wardrobeController?.RebindAvatarRoot(avatarRoot);
            EnsureTouchSpringCollider();
            CaptureRestPoses();
            BuildGestureLookup();

            _boneSpringDamper.Reset();
            _organicEvaluator.Reset();

            ikController?.RebindCharacter(avatarRoot.transform, characterAnimator, _headBone);

            _activeGestureClip = null;
            _previousGestureClip = null;
            _gesturePlaybackTime = 0f;
            _previousPlaybackTime = 0f;
            _gestureBlendWeight = 1f;

            ActivateGestureClip(currentGesture, crossFade: false);
            SetExpression(currentEmotion);
            SetBodyProportions(_currentBust, _currentWaist, _currentHip, _currentThigh);
            SetBlinkWeight(_currentBlinkWeight);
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
            _restPoses.Clear();
            _restPoseByTransform.Clear();
            _vrmaTPoseByTransform?.Clear();
            _springBoneInitPoses.Clear();
            _springBoneInitRotByTransform.Clear();
            if (_hipsBone == null || _headBone == null)
            {
                RebindHumanoidBoneReferences();
            }

            var gestureTrackTransforms = new HashSet<Transform>();
            if (gestureClips != null)
            {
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
                            gestureTrackTransforms.Add(tr.boneTransform);
                        }
                        else if (!string.IsNullOrEmpty(tr.humanoidBone))
                        {
                            Transform resolved = ResolveBoneByHumanoidName(tr.humanoidBone);
                            if (resolved != null) gestureTrackTransforms.Add(resolved);
                        }
                    }
                }
            }

            Transform rootTf = AvatarRoot.transform;
            Quaternion invRootRot = Quaternion.Inverse(rootTf.rotation);
            Transform[] allTransforms = rootTf.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform tf = allTransforms[i];
                if (tf == null || tf == rootTf) continue;
                if (tf.name.StartsWith("J_Sec_", StringComparison.OrdinalIgnoreCase))
                {
                    _springBoneInitPoses.Add((tf, tf.localRotation));
                    _springBoneInitRotByTransform[tf] = tf.localRotation;
                    continue;
                }
                if (string.Equals(tf.name, TouchSpringColliderObjectName, StringComparison.OrdinalIgnoreCase)) continue;
                if (tf.GetComponent<SkinnedMeshRenderer>() != null) continue;

                // Restrict rest-pose capture/restore to the _hipsBone skeletal subtree plus any explicit
                // gesture clip targets (and facial eye/jaw/head extras if outside hips).
                bool inCaptureScope =
                    (_hipsBone != null && IsTransformInSubtree(tf, _hipsBone, rootTf)) ||
                    gestureTrackTransforms.Contains(tf) ||
                    tf == _headBone || tf == _neckBone || tf == _jawBone ||
                    tf == _leftEyeBone || tf == _rightEyeBone || tf == _ahogeBone;
                if (!inCaptureScope) continue;

                var pose = new BoneRestPose
                {
                    bone = tf,
                    localPosition = tf.localPosition,
                    localRotation = tf.localRotation,
                    initWorldRotation = invRootRot * tf.rotation
                };
                _restPoses.Add(pose);
                _restPoseByTransform[tf] = pose;
            }

            if (_headBone != null)
            {
                _headRestLocalToRootRot = invRootRot * _headBone.rotation;
                _headRestCaptured = true;
            }
            else
            {
                _headRestCaptured = false;
            }

            _humanBoneCache.Clear();
            float footMinY = float.MaxValue;
            float toeMinY = float.MaxValue;
            foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (hb == HumanBodyBones.LastBone) continue;
                Transform bt = null;
                if (characterAnimator != null && characterAnimator.isHuman)
                {
                    bt = characterAnimator.GetBoneTransform(hb);
                }
                if (bt == null && vrmInstance != null)
                {
                    vrmInstance.TryGetBoneTransform(hb, out bt);
                }
                if (bt != null)
                {
                    _humanBoneCache[hb] = bt;
                    if (hb == HumanBodyBones.LeftFoot || hb == HumanBodyBones.RightFoot)
                    {
                        float relY = bt.position.y - rootTf.position.y;
                        if (relY < footMinY) footMinY = relY;
                    }
                    else if (hb == HumanBodyBones.LeftToes || hb == HumanBodyBones.RightToes)
                    {
                        float relY = bt.position.y - rootTf.position.y;
                        if (relY < toeMinY) toeMinY = relY;
                    }
                }
            }
            if (footMinY < 1.0f && footMinY > 0.04f)
            {
                _restFootMinLocalY = footMinY;
            }
            if (toeMinY < 1.0f && toeMinY > 0.004f)
            {
                _restToeMinLocalY = toeMinY;
            }
        }

        private static bool IsTransformInSubtree(Transform candidate, Transform subtreeRoot, Transform stopAt)
        {
            Transform cur = candidate;
            while (cur != null)
            {
                if (cur == subtreeRoot) return true;
                if (cur == stopAt) break;
                cur = cur.parent;
            }
            return false;
        }

        private void RestoreRestPoses()
        {
            for (int i = 0; i < _restPoses.Count; i++)
            {
                BoneRestPose p = _restPoses[i];
                if (p.bone != null)
                {
                    p.bone.localPosition = p.localPosition;
                    p.bone.localRotation = p.localRotation;
                }
            }
        }

        private void RebindHumanoidBoneReferences()
        {
            Transform rootTf = AvatarRoot.transform;

            Transform FindBone(string vrmBoneName, string jbipFallback)
            {
                if (Enum.TryParse<HumanBodyBones>(vrmBoneName, true, out HumanBodyBones unityBone))
                {
                    if (characterAnimator != null && characterAnimator.isHuman)
                    {
                        Transform animBone = characterAnimator.GetBoneTransform(unityBone);
                        if (animBone != null) return animBone;
                    }

                    if (vrmInstance != null && vrmInstance.TryGetBoneTransform(unityBone, out Transform vrmBone))
                    {
                        return vrmBone;
                    }
                }

                return FindDescendantRecursive(rootTf, jbipFallback) ?? FindDescendantRecursive(rootTf, vrmBoneName);
            }

            _hipsBone = FindBone("Hips", "J_Bip_C_Hips");
            _chestBone = FindBone("Chest", "J_Bip_C_Chest");
            _leftUpperLegBone = FindBone("LeftUpperLeg", "J_Bip_L_UpperLeg");
            _rightUpperLegBone = FindBone("RightUpperLeg", "J_Bip_R_UpperLeg");
            _leftLowerLegBone = FindBone("LeftLowerLeg", "J_Bip_L_LowerLeg");
            _rightLowerLegBone = FindBone("RightLowerLeg", "J_Bip_R_LowerLeg");
            _leftFootBone = FindBone("LeftFoot", "J_Bip_L_Foot");
            _rightFootBone = FindBone("RightFoot", "J_Bip_R_Foot");
            _leftToesBone = FindBone("LeftToes", "J_Bip_L_Toes");
            _rightToesBone = FindBone("RightToes", "J_Bip_R_Toes");
            _leftShoulderBone = FindBone("LeftShoulder", "J_Bip_L_Shoulder");
            _rightShoulderBone = FindBone("RightShoulder", "J_Bip_R_Shoulder");
            _leftUpperArmBone = FindBone("LeftUpperArm", "J_Bip_L_UpperArm");
            _rightUpperArmBone = FindBone("RightUpperArm", "J_Bip_R_UpperArm");
            _leftLowerArmBone = FindBone("LeftLowerArm", "J_Bip_L_LowerArm");
            _rightLowerArmBone = FindBone("RightLowerArm", "J_Bip_R_LowerArm");
            _leftHandBone = FindBone("LeftHand", "J_Bip_L_Hand");
            _rightHandBone = FindBone("RightHand", "J_Bip_R_Hand");
            _upperChestBone = FindBone("UpperChest", "J_Bip_C_UpperChest");
            _neckBone = FindBone("Neck", "J_Bip_C_Neck");
            _headBone = FindBone("Head", "J_Bip_C_Head");
            _jawBone = FindBone("Jaw", "J_Bip_C_Jaw");
            _leftEyeBone = FindBone("LeftEye", "J_Adj_L_FaceEye");
            _rightEyeBone = FindBone("RightEye", "J_Adj_R_FaceEye");
            _ahogeBone = FindDescendantRecursive(rootTf, "J_Sec_Ahoge1");
            ikController?.ConfigureArmIk(_leftUpperArmBone, _leftLowerArmBone, _leftHandBone, _rightUpperArmBone, _rightLowerArmBone, _rightHandBone);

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
                        track.boneTransform = ResolveBoneByHumanoidName(track.humanoidBone);
                    }
                }
            }
        }

        private Transform ResolveBoneByHumanoidName(string humanoidBone)
        {
            if (string.IsNullOrEmpty(humanoidBone)) return null;

            Transform rootTf = AvatarRoot.transform;
            if (!TryMapVrmBoneToUnity(humanoidBone, out HumanBodyBones unityBone))
            {
                return FindDescendantRecursive(rootTf, humanoidBone);
            }

            if (characterAnimator != null && characterAnimator.isHuman)
            {
                Transform t = characterAnimator.GetBoneTransform(unityBone);
                if (t != null) return t;
            }

            if (vrmInstance != null && vrmInstance.TryGetBoneTransform(unityBone, out Transform vrmBone))
            {
                return vrmBone;
            }

            return FindDescendantRecursive(rootTf, humanoidBone);
        }

        public static bool TryMapVrmBoneToUnity(string vrmBoneName, out HumanBodyBones unityBone)
        {
            if (string.Equals(vrmBoneName, "leftThumbMetacarpal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.LeftThumbProximal;
                return true;
            }
            if (string.Equals(vrmBoneName, "leftThumbProximal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.LeftThumbIntermediate;
                return true;
            }
            if (string.Equals(vrmBoneName, "rightThumbMetacarpal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.RightThumbProximal;
                return true;
            }
            if (string.Equals(vrmBoneName, "rightThumbProximal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.RightThumbIntermediate;
                return true;
            }
            return Enum.TryParse(vrmBoneName, true, out unityBone);
        }

        private static Transform FindDescendantRecursive(Transform parent, string targetName)
        {
            if (parent == null || string.IsNullOrEmpty(targetName)) return null;
            if (string.Equals(parent.name, targetName, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindDescendantRecursive(parent.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private void BuildGestureLookup()
        {
            _gestureLookup.Clear();
            if (gestureClips == null) return;
            for (int i = 0; i < gestureClips.Count; i++)
            {
                GestureClipData clip = gestureClips[i];
                if (clip != null && !string.IsNullOrWhiteSpace(clip.name) && !_gestureLookup.ContainsKey(clip.name))
                {
                    _gestureLookup[clip.name] = clip;
                }
            }
        }

        // ---------------------------------------------------------------------
        // 1. SetExpression(emotion), TransitionExpression & Blink
        // ---------------------------------------------------------------------
        public void SetExpression(string emotion)
        {
            string clean = NormalizeEmotionName(emotion);
            currentEmotion = clean;
            ApplyAllEmotionWeightsImmediate(clean);
        }

        /// <summary>
        /// Smoothly interpolates toward <paramref name="emotion"/> over subsequent LateUpdate frames.
        /// </summary>
        public void TransitionExpression(string emotion, float blendSeconds = 0.16f)
        {
            currentEmotion = NormalizeEmotionName(emotion);
            _expressionBlendSeconds = Mathf.Clamp(blendSeconds, 0.04f, 0.8f);
        }

        private string NormalizeEmotionName(string emotion)
        {
            string clean = string.IsNullOrWhiteSpace(emotion) ? "neutral" : emotion.Trim().ToLowerInvariant();
            return ValidEmotions.Contains(clean) ? clean : "neutral";
        }

        private void ApplyAllEmotionWeightsImmediate(string clean)
        {
            foreach (var kvp in EmotionBlendShapeMap)
            {
                float weight01 = string.Equals(kvp.Key, clean, StringComparison.OrdinalIgnoreCase) ? 1f : 0f;
                _currentEmotionWeights[kvp.Key] = weight01;
                ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, weight01);
            }

            if (IsBlinkSuppressedEmotion(clean))
            {
                ApplyBlinkWeights(0f);
            }
        }

        private void StepExpressionBlending(float dt)
        {
            if (dt <= 1e-6f) return;

            float alpha = 1f - Mathf.Exp(-dt / Mathf.Max(0.04f, _expressionBlendSeconds));
            bool addSpeechWarmth = isSpeaking && string.Equals(currentEmotion, "neutral", StringComparison.OrdinalIgnoreCase);
            bool changed = false;

            foreach (var kvp in EmotionBlendShapeMap)
            {
                float goal = string.Equals(kvp.Key, currentEmotion, StringComparison.OrdinalIgnoreCase) ? 1f : 0f;
                if (addSpeechWarmth && string.Equals(kvp.Key, "relaxed", StringComparison.OrdinalIgnoreCase))
                {
                    goal = 0.14f;
                }

                float cur = _currentEmotionWeights.TryGetValue(kvp.Key, out float existing) ? existing : 0f;
                if (Mathf.Abs(cur - goal) > 0.001f)
                {
                    cur = Mathf.Lerp(cur, goal, alpha);
                    if (Mathf.Abs(cur - goal) < 0.002f) cur = goal;
                    _currentEmotionWeights[kvp.Key] = cur;
                    changed = true;
                }

                if (changed || addSpeechWarmth)
                {
                    ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, cur);
                }
            }

            if (IsBlinkSuppressedEmotion(currentEmotion) && _currentBlinkWeight > 0f)
            {
                _currentBlinkWeight = 0f;
                ApplyBlinkWeights(0f);
            }
        }

        /// <summary>
        /// Drives eye blink expression weight [0, 1]; skipped while happy or relaxed expressions are active.
        /// </summary>
        public void SetBlinkWeight(float weight01)
        {
            float clamped = (!float.IsNaN(weight01) && !float.IsInfinity(weight01)) ? Mathf.Clamp01(weight01) : 0f;
            _currentBlinkWeight = clamped;

            if (IsBlinkSuppressedEmotion(currentEmotion))
            {
                return;
            }

            ApplyBlinkWeights(clamped);
        }

        private void ApplyBlinkWeights(float weight01)
        {
            ApplyPresetExpressionWeight(ExpressionPreset.blink, BlinkFallbackShapeNames, weight01);
        }

        private static bool IsBlinkSuppressedEmotion(string emotion)
        {
            return string.Equals(emotion, "happy", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(emotion, "relaxed", StringComparison.OrdinalIgnoreCase);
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
                characterAnimator.CrossFadeInFixedTime(clean, GestureCrossFadeSeconds);
            }

            ActivateGestureClip(clean, crossFade: true);
        }

        private void ActivateGestureClip(string gestureName, bool crossFade)
        {
            if (_gestureLookup.Count == 0 && gestureClips != null && gestureClips.Count > 0)
            {
                BuildGestureLookup();
            }

            string targetName = gestureName;
            if (isSeatedMode && string.Equals(targetName, "Idle", StringComparison.OrdinalIgnoreCase) &&
                _gestureLookup.ContainsKey("Seated_Idle_Breathe"))
            {
                targetName = "Seated_Idle_Breathe";
            }

            if (!_gestureLookup.TryGetValue(targetName, out GestureClipData nextClip))
            {
                if (isSeatedMode && _gestureLookup.TryGetValue("Seated_Idle_Breathe", out GestureClipData seatedIdle))
                {
                    nextClip = seatedIdle;
                }
                else
                {
                    _gestureLookup.TryGetValue("Idle", out nextClip);
                }
            }

            if (nextClip == null) return;
            if (_activeGestureClip == nextClip && _gestureBlendWeight >= 0.99f) return;

            if (crossFade && _activeGestureClip != null)
            {
                _previousGestureClip = _activeGestureClip;
                _previousPlaybackTime = _gesturePlaybackTime;
                _gestureBlendWeight = 0f;
            }
            else
            {
                _previousGestureClip = null;
                _gestureBlendWeight = 1f;
            }

            _activeGestureClip = nextClip;
            _gesturePlaybackTime = 0f;
        }

        private void EvaluateGesturePose(float dt)
        {
            if (_activeGestureClip == null || _activeGestureClip.tracks == null || _activeGestureClip.tracks.Count == 0)
            {
                return;
            }

            InteractionLivelinessProfile liveliness = InteractionLivelinessProfile.ForPreset(currentLiveliness);
            _organicEvaluator.StepInputs(
                dt,
                isSpeaking,
                isListening,
                _listeningIntensity,
                isThinking,
                _isHeadpatStroking,
                _headpatStrokeDelta,
                _windowDragVelocityPxPerSec);

            _gesturePlaybackTime = AdvanceClipTime(_activeGestureClip, _gesturePlaybackTime, dt);
            if (_previousGestureClip != null && _gestureBlendWeight < 1f)
            {
                _previousPlaybackTime = AdvanceClipTime(_previousGestureClip, _previousPlaybackTime, dt);
                _gestureBlendWeight = Mathf.MoveTowards(_gestureBlendWeight, 1f, dt / GestureCrossFadeSeconds);
            }
            else
            {
                _gestureBlendWeight = 1f;
            }

            bool isNeutralGesture = string.Equals(_activeGestureClip.name, "Idle", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(_activeGestureClip.name, "Seated_Idle_Breathe", StringComparison.OrdinalIgnoreCase);
            bool isAsmrHeadRest = string.Equals(_activeGestureClip.name, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase);
            bool isSeatedDeskClip =
                isAsmrHeadRest ||
                string.Equals(_activeGestureClip.name, "Seated_Idle_Breathe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_activeGestureClip.name, "Seated_Typing_CAD", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_activeGestureClip.name, "Seated_Chat_Listen", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_activeGestureClip.name, "Seated_Sip_Tea", StringComparison.OrdinalIgnoreCase);
            float idleScale = isAsmrHeadRest ? liveliness.IdleAmplitude * 0.25f : liveliness.IdleAmplitude;
            float speechScale = isAsmrHeadRest ? liveliness.SpeechBeatScale * 0.15f : liveliness.SpeechBeatScale;
            bool blending = _previousGestureClip != null && _gestureBlendWeight < 1f;
            float easedBlend = blending ? EvaluateQuinticEase01(_gestureBlendWeight) : 1f;
            float baseSpringTime = 0.065f / Mathf.Max(0.5f, liveliness.SpringOmegaScale);

            // Pass 1: Evaluate pure blended clip pose first so world-space wrist pin targets exclude OrganicLayerEvaluator spine breathing deltas
            for (int i = 0; i < _activeGestureClip.tracks.Count; i++)
            {
                BonePoseTrack activeTrack = _activeGestureClip.tracks[i];
                if (activeTrack == null || activeTrack.boneTransform == null) continue;

                Quaternion targetRot = SampleTrackRotation(activeTrack, _gesturePlaybackTime);
                if (blending)
                {
                    BonePoseTrack prevTrack = FindTrack(_previousGestureClip, activeTrack.humanoidBone, i);
                    if (prevTrack != null)
                    {
                        Quaternion prevRot = SampleTrackRotation(prevTrack, _previousPlaybackTime);
                        targetRot = Quaternion.Slerp(prevRot, targetRot, easedBlend);
                    }
                }

                if (activeTrack.localPositions != null && activeTrack.localPositions.Length > 0)
                {
                    Vector3 targetPos = SampleTrackPosition(activeTrack, _gesturePlaybackTime);
                    if (blending)
                    {
                        BonePoseTrack prevTrack = FindTrack(_previousGestureClip, activeTrack.humanoidBone, i);
                        if (prevTrack != null && prevTrack.localPositions != null && prevTrack.localPositions.Length > 0)
                        {
                            Vector3 prevPos = SampleTrackPosition(prevTrack, _previousPlaybackTime);
                            targetPos = Vector3.Lerp(prevPos, targetPos, easedBlend);
                        }
                    }
                    activeTrack.boneTransform.localPosition = targetPos;
                }

                activeTrack.boneTransform.localRotation = targetRot;
            }

            if (isSeatedMode && isSeatedDeskClip && _leftHandBone != null && _rightHandBone != null)
            {
                _hasCapturedClipArmTargets = true;
                _clipLeftWristTargetWorld = _leftHandBone.position;
                _clipRightWristTargetWorld = _rightHandBone.position;
                _clipLeftHandRotWorld = _leftHandBone.rotation;
                _clipRightHandRotWorld = _rightHandBone.rotation;
                _clipLeftElbowPoleWorld = _leftLowerArmBone != null ? _leftLowerArmBone.position : AvatarRoot.transform.TransformPoint(new Vector3(-0.30f, 0.74f, 0.04f));
                _clipRightElbowPoleWorld = _rightLowerArmBone != null ? _rightLowerArmBone.position : AvatarRoot.transform.TransformPoint(new Vector3(0.30f, 0.74f, 0.04f));
            }
            else
            {
                _hasCapturedClipArmTargets = false;
            }

            // Pass 2: Layer OrganicLayerEvaluator deltas & QuaternionSpringDamper
            for (int i = 0; i < _activeGestureClip.tracks.Count; i++)
            {
                BonePoseTrack activeTrack = _activeGestureClip.tracks[i];
                if (activeTrack == null || activeTrack.boneTransform == null) continue;

                Quaternion targetRot = activeTrack.boneTransform.localRotation;

                // Layer 0 & Layer 1 additive organic motion (keep resting arms/hands grounded in seated desk clips)
                bool lockRestingLimb = (isAsmrHeadRest || isSeatedDeskClip) &&
                    !string.IsNullOrEmpty(activeTrack.humanoidBone) &&
                    (activeTrack.humanoidBone.IndexOf("Shoulder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     activeTrack.humanoidBone.IndexOf("Arm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     activeTrack.humanoidBone.IndexOf("Hand", StringComparison.OrdinalIgnoreCase) >= 0);
                Vector3 additiveRad = lockRestingLimb
                    ? Vector3.zero
                    : _organicEvaluator.EvaluateAdditiveEulerRad(
                        activeTrack.humanoidBone,
                        _elapsedDynamicsTime,
                        idleScale,
                        speechScale,
                        isNeutralGesture);

                if (additiveRad.sqrMagnitude > 1e-8f &&
                    _restPoseByTransform.TryGetValue(activeTrack.boneTransform, out BoneRestPose restPose))
                {
                    Quaternion qCharAdd = Quaternion.Normalize(Quaternion.Euler(
                        additiveRad.x * Mathf.Rad2Deg,
                        -additiveRad.y * Mathf.Rad2Deg,
                        -additiveRad.z * Mathf.Rad2Deg));
                    Quaternion invInitWorld = Quaternion.Inverse(restPose.initWorldRotation);
                    Quaternion qAddLocal = invInitWorld * qCharAdd * restPose.initWorldRotation;
                    targetRot = Quaternion.Normalize(targetRot * qAddLocal);
                }

                bool isFinger = IsFingerBoneName(activeTrack.humanoidBone);
                float smoothTime = isFinger ? baseSpringTime * 0.65f : baseSpringTime;
                activeTrack.boneTransform.localRotation = _boneSpringDamper.Step(
                    activeTrack.humanoidBone,
                    targetRot,
                    smoothTime,
                    dt);
            }
        }

        public void NotifySeatedActivityWristTransition()
        {
            if (ikController == null) return;
            Vector3 curL = _leftHandBone != null ? _leftHandBone.position : AvatarRoot.transform.TransformPoint(new Vector3(-0.128f, 0.753f, 0.244f));
            Vector3 curR = _rightHandBone != null ? _rightHandBone.position : AvatarRoot.transform.TransformPoint(new Vector3(0.136f, 0.751f, 0.258f));
            ikController.TriggerWristClearanceTransition(curL, curR, true, true, 0.34f, 0.05f);
        }

        private void EvaluateRuntimeSeatedArmIk(float dt)
        {
            if (ikController == null || !isSeatedMode || !_hasCapturedClipArmTargets) return;

            string clipName = _activeGestureClip != null ? _activeGestureClip.name : currentGesture;
            bool isSipTea = string.Equals(clipName, "Seated_Sip_Tea", StringComparison.OrdinalIgnoreCase);
            bool isStretch = string.Equals(clipName, "Seated_Overhead_Stretch_Yawn", StringComparison.OrdinalIgnoreCase);
            bool isStandWave = string.Equals(clipName, "StandUp_Wave_And_Sit", StringComparison.OrdinalIgnoreCase);
            if (isStretch || isStandWave) return;

            float leftPin = 1.0f;
            float rightPin = 1.0f;
            if (isSipTea && _activeGestureClip != null && _activeGestureClip.duration > 1e-4f)
            {
                float p = Mathf.Clamp01(_gesturePlaybackTime / _activeGestureClip.duration);
                if (p < 0.15f)
                {
                    rightPin = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((p - 0.06f) / 0.09f));
                }
                else if (p > 0.85f)
                {
                    rightPin = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((p - 0.85f) / 0.10f));
                }
                else
                {
                    rightPin = 0f;
                }
            }
            float minWristY = 0.728f;

            ikController.StepArmIk(
                dt,
                _clipLeftWristTargetWorld,
                _clipRightWristTargetWorld,
                _clipLeftElbowPoleWorld,
                _clipRightElbowPoleWorld,
                _clipLeftHandRotWorld,
                _clipRightHandRotWorld,
                leftPin,
                rightPin,
                minWristY);
        }

        private void StepHeadpatDynamics(float dt)
        {
            bool patting = _isHeadpatStroking || string.Equals(currentGesture, "Headpat_React", StringComparison.OrdinalIgnoreCase);
            float goal = patting ? 1f : 0f;
            float rate = patting ? 9f : 3.2f;
            _headpatDynamicsWeight = Mathf.Lerp(_headpatDynamicsWeight, goal, 1f - Mathf.Exp(-rate * Mathf.Max(0f, dt)));
            if (_headpatDynamicsWeight < 0.002f) _headpatDynamicsWeight = 0f;

            if (_headpatDynamicsWeight > 0.002f && _ahogeBone != null &&
                _springBoneInitRotByTransform.TryGetValue(_ahogeBone, out Quaternion ahogeBase))
            {
                float perk = Mathf.Sin(_elapsedDynamicsTime * 7.2f) * 8.5f * _headpatDynamicsWeight;
                float tilt = (_isHeadpatStroking ? Mathf.Clamp(_headpatStrokeDelta.x * 16f, -14f, 14f) : 6f) * _headpatDynamicsWeight;
                _ahogeBone.localRotation = ahogeBase * Quaternion.Euler(perk, 0f, tilt);
            }
        }

        private void StepSaccadeMicroBlinkOverlay()
        {
            if (ikController == null || IsBlinkSuppressedEmotion(currentEmotion)) return;
            float saccadeBlink = ikController.CurrentSaccadeMicroBlinkWeight;
            if (saccadeBlink > _currentBlinkWeight && saccadeBlink > 0.002f)
            {
                ApplyBlinkWeights(Mathf.Clamp01(saccadeBlink));
            }
            else if (_currentBlinkWeight > 0.002f)
            {
                ApplyBlinkWeights(_currentBlinkWeight);
            }
        }

        private static bool IsFingerBoneName(string boneName)
        {
            if (string.IsNullOrEmpty(boneName)) return false;
            return boneName.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Little", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static float AdvanceClipTime(GestureClipData clip, float currentTime, float dt)
        {
            if (clip == null || clip.duration <= 0.0001f) return 0f;
            float nextTime = currentTime + dt;
            if (clip.loop)
            {
                return nextTime % clip.duration;
            }
            return Mathf.Min(nextTime, clip.duration);
        }

        private static BonePoseTrack FindTrack(GestureClipData clip, string humanoidBone, int hintIndex)
        {
            if (clip?.tracks == null) return null;
            if (hintIndex >= 0 && hintIndex < clip.tracks.Count &&
                string.Equals(clip.tracks[hintIndex].humanoidBone, humanoidBone, StringComparison.OrdinalIgnoreCase))
            {
                return clip.tracks[hintIndex];
            }

            for (int i = 0; i < clip.tracks.Count; i++)
            {
                if (string.Equals(clip.tracks[i].humanoidBone, humanoidBone, StringComparison.OrdinalIgnoreCase))
                {
                    return clip.tracks[i];
                }
            }

            return null;
        }

        private static Quaternion SampleTrackRotation(BonePoseTrack track, float time)
        {
            if (track.rotations == null || track.rotations.Length == 0) return Quaternion.identity;
            if (track.rotations.Length == 1 || track.times == null || track.times.Length < 2)
            {
                return track.rotations[0];
            }

            int last = track.times.Length - 1;
            if (time <= track.times[0]) return track.rotations[0];
            if (time >= track.times[last]) return track.rotations[last];

            int lo = 0;
            int hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (track.times[mid] <= time) lo = mid;
                else hi = mid;
            }

            float span = track.times[hi] - track.times[lo];
            float t = span > 1e-5f ? (time - track.times[lo]) / span : 0f;
            return Quaternion.Slerp(track.rotations[lo], track.rotations[hi], t);
        }

        private static Vector3 SampleTrackPosition(BonePoseTrack track, float time)
        {
            if (track.localPositions == null || track.localPositions.Length == 0) return Vector3.zero;
            if (track.localPositions.Length == 1 || track.times == null || track.times.Length < 2)
            {
                return track.localPositions[0];
            }

            int last = Math.Min(track.times.Length, track.localPositions.Length) - 1;
            if (time <= track.times[0]) return track.localPositions[0];
            if (time >= track.times[last]) return track.localPositions[last];

            int lo = 0;
            int hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (track.times[mid] <= time) lo = mid;
                else hi = mid;
            }

            float span = track.times[hi] - track.times[lo];
            float t = span > 1e-5f ? (time - track.times[lo]) / span : 0f;
            return Vector3.Lerp(track.localPositions[lo], track.localPositions[hi], t);
        }

        public bool TryGetGestureDuration(string clipName, out float duration)
        {
            if (_gestureLookup.Count == 0 && gestureClips != null && gestureClips.Count > 0)
            {
                BuildGestureLookup();
            }
            if (!string.IsNullOrWhiteSpace(clipName) && _gestureLookup.TryGetValue(clipName.Trim(), out GestureClipData clip) && clip != null)
            {
                duration = clip.duration;
                return true;
            }
            duration = 0f;
            return false;
        }

        public void EvaluateClipPoseImmediate(string clipName, float timeSec)
        {
            ResolveReferences();
            if (_restPoses.Count == 0) CaptureRestPoses();
            if (_gestureLookup.Count == 0 && gestureClips != null && gestureClips.Count > 0) BuildGestureLookup();
            RestoreRestPoses();

            if (string.IsNullOrWhiteSpace(clipName) || !_gestureLookup.TryGetValue(clipName.Trim(), out GestureClipData clip) || clip == null)
            {
                return;
            }

            float t = clip.loop && clip.duration > 1e-4f
                ? Mathf.Repeat(timeSec, clip.duration)
                : Mathf.Clamp(timeSec, 0f, Mathf.Max(0f, clip.duration));

            for (int i = 0; i < clip.tracks.Count; i++)
            {
                BonePoseTrack tr = clip.tracks[i];
                if (tr?.boneTransform == null) continue;
                tr.boneTransform.localRotation = SampleTrackRotation(tr, t);
                if (tr.localPositions != null && tr.localPositions.Length > 0)
                {
                    tr.boneTransform.localPosition = SampleTrackPosition(tr, t);
                }
            }

            if (isSeatedMode && !clip.includesLowerBodyPose)
            {
                ApplySeatedLowerBodyPoseIfActive();
            }
        }

        // ---------------------------------------------------------------------
        // Dance & Seated Groove Helpers (Phases 13-14)
        // ---------------------------------------------------------------------
        public Vector3 GetHipsWorldPosition()
        {
            if (_hipsBone != null) return _hipsBone.position;
            return AvatarRoot.transform.position + Vector3.up * 0.94f;
        }

        public void RestoreRestPosesPublic()
        {
            if (_restPoses.Count == 0) CaptureRestPoses();
            RestoreRestPoses();
        }

        public void SettleSpringBonesForPreviewPublic()
        {
#if UNITY_EDITOR
            SettleSpringBonesForEditModePreview();
#endif
        }

        public Transform GetHumanoidBoneTransform(HumanBodyBones boneId)
        {
            if (boneId == HumanBodyBones.LastBone) return null;
            if (_humanBoneCache.TryGetValue(boneId, out Transform cached) && cached != null)
            {
                return cached;
            }
            Transform found = null;
            if (characterAnimator != null && characterAnimator.isHuman)
            {
                found = characterAnimator.GetBoneTransform(boneId);
            }
            if (found == null && vrmInstance != null)
            {
                vrmInstance.TryGetBoneTransform(boneId, out found);
            }
            if (found != null)
            {
                _humanBoneCache[boneId] = found;
            }
            return found;
        }

        public void ApplyCharacterSpaceAdditiveDelta(HumanBodyBones boneId, float pitchDeg, float yawDeg, float rollDeg)
        {
            Transform bone = GetHumanoidBoneTransform(boneId);
            if (bone == null) return;
            ApplyCharacterSpaceDeltaOnCurrentPose(bone, pitchDeg, yawDeg, rollDeg);
        }

        private Vector3 ConvertCharacterOffsetToHipsParentSpace(Vector3 hipsOffsetCharSpace)
        {
            Transform rootTf = AvatarRoot != null ? AvatarRoot.transform : transform;
            if (_hipsBone == null || _hipsBone.parent == null || _hipsBone.parent == rootTf)
            {
                return hipsOffsetCharSpace;
            }
            Vector3 worldOffset = rootTf.TransformVector(hipsOffsetCharSpace);
            return _hipsBone.parent.InverseTransformVector(worldOffset);
        }

        public void ApplyDanceHipsOffset(Vector3 hipsOffsetCharSpace)
        {
            if (_hipsBone == null)
            {
                _hipsBone = GetHumanoidBoneTransform(HumanBodyBones.Hips);
            }
            if (_hipsBone == null) return;
            if (_restPoseByTransform.TryGetValue(_hipsBone, out BoneRestPose hipsRest))
            {
                Vector3 pos = hipsRest.localPosition + ConvertCharacterOffsetToHipsParentSpace(hipsOffsetCharSpace);
                pos.y = Mathf.Max(0.45f, pos.y);
                _hipsBone.localPosition = pos;
            }
        }

        public void ApplyDanceBoneNormalizedRotation(HumanBodyBones boneId, Quaternion normalizedCharRotation)
        {
            Transform bone = GetHumanoidBoneTransform(boneId);
            if (bone == null) return;
            if (_restPoseByTransform.TryGetValue(bone, out BoneRestPose rest))
            {
                Quaternion invWorld = Quaternion.Inverse(rest.initWorldRotation);
                Quaternion localDelta = invWorld * Quaternion.Normalize(normalizedCharRotation) * rest.initWorldRotation;
                bone.localRotation = Quaternion.Normalize(rest.localRotation * localDelta);
            }
            else
            {
                bone.localRotation = Quaternion.Normalize(normalizedCharRotation);
            }
        }

        private void EnsureVrmaTPoseCache()
        {
            if (_vrmaTPoseByTransform != null && _vrmaTPoseByTransform.Count > 0) return;
            _vrmaTPoseByTransform = new Dictionary<Transform, BoneRestPose>(64);
            if (AvatarRoot == null) return;

            var skelLocalRotByName = new Dictionary<string, Quaternion>(StringComparer.Ordinal);
            var skelLocalPosByName = new Dictionary<string, Vector3>(StringComparer.Ordinal);
            if (characterAnimator != null && characterAnimator.avatar != null)
            {
                SkeletonBone[] skel = characterAnimator.avatar.humanDescription.skeleton;
                if (skel != null)
                {
                    for (int i = 0; i < skel.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(skel[i].name) && !skelLocalRotByName.ContainsKey(skel[i].name))
                        {
                            skelLocalRotByName[skel[i].name] = Quaternion.Normalize(skel[i].rotation);
                            skelLocalPosByName[skel[i].name] = skel[i].position;
                        }
                    }
                }
            }

            if (skelLocalRotByName.Count == 0)
            {
                foreach (var kvp in _restPoseByTransform)
                {
                    _vrmaTPoseByTransform[kvp.Key] = kvp.Value;
                }
                return;
            }

            void Walk(Transform node, Quaternion parentWorldRot)
            {
                for (int i = 0; i < node.childCount; i++)
                {
                    Transform child = node.GetChild(i);
                    if (child == null) continue;
                    Quaternion localRot = skelLocalRotByName.TryGetValue(child.name, out Quaternion sr)
                        ? sr
                        : (_restPoseByTransform.TryGetValue(child, out BoneRestPose rp) ? rp.localRotation : child.localRotation);
                    Vector3 localPos = skelLocalPosByName.TryGetValue(child.name, out Vector3 sp)
                        ? sp
                        : (_restPoseByTransform.TryGetValue(child, out BoneRestPose rp2) ? rp2.localPosition : child.localPosition);
                    Quaternion worldRot = Quaternion.Normalize(parentWorldRot * localRot);
                    _vrmaTPoseByTransform[child] = new BoneRestPose
                    {
                        bone = child,
                        localPosition = localPos,
                        localRotation = localRot,
                        initWorldRotation = worldRot
                    };
                    Walk(child, worldRot);
                }
            }

            Walk(AvatarRoot.transform, Quaternion.identity);
        }

        private static readonly HumanBodyBones[] VrmaCoreHumanoidBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
            HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
        };

        public void ResetHumanoidNonFingerBonesToVrmaTPose()
        {
            EnsureVrmaTPoseCache();
            if (_vrmaTPoseByTransform == null || _vrmaTPoseByTransform.Count == 0) return;

            for (int i = 0; i < VrmaCoreHumanoidBones.Length; i++)
            {
                Transform tf = GetHumanoidBoneTransform(VrmaCoreHumanoidBones[i]);
                if (tf != null && _vrmaTPoseByTransform.TryGetValue(tf, out BoneRestPose tPose))
                {
                    tf.localRotation = tPose.localRotation;
                }
            }
        }

        public void ApplyVrmaHipsOffset(Vector3 hipsOffsetCharSpace)
        {
            if (_hipsBone == null)
            {
                _hipsBone = GetHumanoidBoneTransform(HumanBodyBones.Hips);
            }
            if (_hipsBone == null) return;
            EnsureVrmaTPoseCache();
            if (_vrmaTPoseByTransform != null && _vrmaTPoseByTransform.TryGetValue(_hipsBone, out BoneRestPose tPose))
            {
                Vector3 pos = tPose.localPosition + ConvertCharacterOffsetToHipsParentSpace(hipsOffsetCharSpace);
                pos.y = Mathf.Max(0.45f, pos.y);
                _hipsBone.localPosition = pos;
                return;
            }
            ApplyDanceHipsOffset(hipsOffsetCharSpace);
        }

        public void ApplyVrmaBoneNormalizedRotation(HumanBodyBones boneId, Quaternion normalizedCharRotation)
        {
            Transform bone = GetHumanoidBoneTransform(boneId);
            if (bone == null) return;
            EnsureVrmaTPoseCache();
            if (_vrmaTPoseByTransform != null && _vrmaTPoseByTransform.TryGetValue(bone, out BoneRestPose tPose))
            {
                Quaternion invWorld = Quaternion.Inverse(tPose.initWorldRotation);
                Quaternion localDelta = invWorld * Quaternion.Normalize(normalizedCharRotation) * tPose.initWorldRotation;
                bone.localRotation = Quaternion.Normalize(tPose.localRotation * localDelta);
            }
            else
            {
                ApplyDanceBoneNormalizedRotation(boneId, normalizedCharRotation);
            }
        }

        public static float EvaluateQuinticEase01(float u)
        {
            float c = Mathf.Clamp01(u);
            return c * c * c * (c * (c * 6f - 15f) + 10f);
        }

        public float GestureBlendProgress => _gestureBlendWeight;
        public float GestureBlendWeightEased => EvaluateQuinticEase01(_gestureBlendWeight);

        public bool CaptureCurrentDancePoseSnapshot(
            Dictionary<Transform, Quaternion> outBoneLocalRots,
            out Vector3 outHipsLocalPos)
        {
            outHipsLocalPos = Vector3.zero;
            if (outBoneLocalRots == null) return false;
            outBoneLocalRots.Clear();

            if (_restPoses.Count == 0) CaptureRestPoses();
            if (_hipsBone == null) _hipsBone = GetHumanoidBoneTransform(HumanBodyBones.Hips);

            for (int i = 0; i < _restPoses.Count; i++)
            {
                Transform tf = _restPoses[i].bone;
                if (tf != null)
                {
                    outBoneLocalRots[tf] = tf.localRotation;
                }
            }
            if (_hipsBone != null)
            {
                outHipsLocalPos = _hipsBone.localPosition;
            }
            return outBoneLocalRots.Count > 0;
        }

        public void BlendCurrentDancePoseFromSnapshot(
            Dictionary<Transform, Quaternion> fromBoneLocalRots,
            Vector3 fromHipsLocalPos,
            float linearProgress01,
            bool clampOverlayXZ = false,
            float maxOverlayXZ = 0.06f)
        {
            if (fromBoneLocalRots == null || fromBoneLocalRots.Count == 0) return;
            float w = Mathf.Lerp(Mathf.Clamp01(linearProgress01), EvaluateQuinticEase01(linearProgress01), 0.35f);
            foreach (var kvp in fromBoneLocalRots)
            {
                if (kvp.Key != null)
                {
                    kvp.Key.localRotation = Quaternion.Slerp(kvp.Value, kvp.Key.localRotation, w);
                }
            }
            if (_hipsBone != null)
            {
                Vector3 targetPos = _hipsBone.localPosition;
                Vector3 blendedPos = Vector3.Lerp(fromHipsLocalPos, targetPos, w);
                // When rising from seated desk posture into standing dance, lift hips Y slightly ahead so knees never fold into floor clamp
                if (fromHipsLocalPos.y < targetPos.y - 0.12f)
                {
                    float wLiftY = EvaluateQuinticEase01(Mathf.Clamp01(linearProgress01 * 1.25f));
                    blendedPos.y = Mathf.Lerp(fromHipsLocalPos.y, targetPos.y, wLiftY);
                }
                if (clampOverlayXZ && _restPoseByTransform.TryGetValue(_hipsBone, out BoneRestPose hipsRest))
                {
                    blendedPos.x = hipsRest.localPosition.x + Mathf.Clamp(blendedPos.x - hipsRest.localPosition.x, -maxOverlayXZ, maxOverlayXZ);
                    blendedPos.z = hipsRest.localPosition.z + Mathf.Clamp(blendedPos.z - hipsRest.localPosition.z, -maxOverlayXZ, maxOverlayXZ);
                }
                _hipsBone.localPosition = blendedPos;
            }
        }

        public void EvaluateBuiltInDanceClipAtTime(
            string clipName,
            float timeSec,
            bool clampOverlayXZ,
            float maxOverlayXZ)
        {
            if (_restPoses.Count == 0) CaptureRestPoses();
            if (_gestureLookup.Count == 0 && gestureClips != null && gestureClips.Count > 0) BuildGestureLookup();

            string target = string.IsNullOrWhiteSpace(clipName) ? "Dance_Crystal_Idol_Step" : clipName.Trim();
            if (!_gestureLookup.TryGetValue(target, out GestureClipData clip) || clip == null)
            {
                _gestureLookup.TryGetValue("Idle", out clip);
            }
            if (clip == null || clip.tracks == null) return;

            float t = clip.loop && clip.duration > 1e-4f
                ? Mathf.Repeat(timeSec, clip.duration)
                : Mathf.Clamp(timeSec, 0f, Mathf.Max(0f, clip.duration));

            for (int i = 0; i < clip.tracks.Count; i++)
            {
                BonePoseTrack tr = clip.tracks[i];
                if (tr?.boneTransform == null) continue;
                tr.boneTransform.localRotation = SampleTrackRotation(tr, t);
                if (tr.localPositions != null && tr.localPositions.Length > 0)
                {
                    Vector3 pos = SampleTrackPosition(tr, t);
                    if (clampOverlayXZ &&
                        string.Equals(tr.humanoidBone, "Hips", StringComparison.OrdinalIgnoreCase) &&
                        _restPoseByTransform.TryGetValue(tr.boneTransform, out BoneRestPose hipsRest))
                    {
                        pos.x = hipsRest.localPosition.x + Mathf.Clamp(pos.x - hipsRest.localPosition.x, -maxOverlayXZ, maxOverlayXZ);
                        pos.z = hipsRest.localPosition.z + Mathf.Clamp(pos.z - hipsRest.localPosition.z, -maxOverlayXZ, maxOverlayXZ);
                    }
                    tr.boneTransform.localPosition = pos;
                }
            }
        }

        public void ResetOverlayFootPlantState()
        {
            _hasPrevLeftFootPos = false;
            _hasPrevRightFootPos = false;
            _leftFootPlanted = false;
            _rightFootPlanted = false;
        }

        public void ApplyOverlayFootPlanting(float dt)
        {
            if (dt <= 1e-5f || _hipsBone == null || AvatarRoot == null) return;
            Transform rootTf = AvatarRoot.transform;
            float rootY = rootTf.position.y;
            Vector3 rootFwd = rootTf.forward;

            StepSingleOverlayFootPlant(
                _leftUpperLegBone, _leftLowerLegBone, _leftFootBone,
                rootY, rootFwd, dt,
                ref _hasPrevLeftFootPos, ref _prevLeftFootWorldPos,
                ref _leftFootPlanted, ref _leftFootPlantedWorldPos);
            StepSingleOverlayFootPlant(
                _rightUpperLegBone, _rightLowerLegBone, _rightFootBone,
                rootY, rootFwd, dt,
                ref _hasPrevRightFootPos, ref _prevRightFootWorldPos,
                ref _rightFootPlanted, ref _rightFootPlantedWorldPos);
        }

        private void StepSingleOverlayFootPlant(
            Transform upperLeg,
            Transform lowerLeg,
            Transform foot,
            float rootY,
            Vector3 rootForward,
            float dt,
            ref bool hasPrevPos,
            ref Vector3 prevPos,
            ref bool isPlanted,
            ref Vector3 plantedWorldPos)
        {
            if (upperLeg == null || lowerLeg == null || foot == null) return;
            Vector3 curAnkle = foot.position;
            float invDt = 1f / Mathf.Max(dt, 1e-4f);
            float speed = hasPrevPos ? Vector3.Distance(curAnkle, prevPos) * invDt : float.MaxValue;
            prevPos = curAnkle;
            hasPrevPos = true;

            float heightAboveRest = (curAnkle.y - rootY) - _restFootMinLocalY;
            bool contactNow = isPlanted
                ? (heightAboveRest < 0.02f && Vector3.Distance(curAnkle, plantedWorldPos) < 0.18f)
                : (speed < 0.15f && heightAboveRest < 0.02f);
            if (contactNow)
            {
                if (!isPlanted)
                {
                    plantedWorldPos = curAnkle;
                    plantedWorldPos.y = Mathf.Max(plantedWorldPos.y, rootY + _restFootMinLocalY - 0.002f);
                    isPlanted = true;
                }
                Vector3 kneePoleWorld = lowerLeg.position + rootForward * 0.35f;
                MiyukiIkController.SolveTwoBoneLegIkWorld(
                    upperLeg,
                    lowerLeg,
                    foot,
                    plantedWorldPos,
                    kneePoleWorld,
                    foot.rotation,
                    1.0f);
            }
            else
            {
                isPlanted = false;
            }
        }

        public void EnsureDanceFeetAboveFloor(float clearanceMeters = 0.002f)
        {
            if (_hipsBone == null || (_leftFootBone == null && _rightFootBone == null)) return;
            float rootY = AvatarRoot.transform.position.y;
            float lift = 0f;

            float floorMinAnkleY = rootY + (_restFootMinLocalY - clearanceMeters);
            float lowestAnkleY = float.MaxValue;
            if (_leftFootBone != null) lowestAnkleY = Mathf.Min(lowestAnkleY, _leftFootBone.position.y);
            if (_rightFootBone != null) lowestAnkleY = Mathf.Min(lowestAnkleY, _rightFootBone.position.y);
            if (lowestAnkleY < floorMinAnkleY)
            {
                lift = Mathf.Max(lift, floorMinAnkleY - lowestAnkleY);
            }

            if (_leftToesBone != null || _rightToesBone != null)
            {
                float floorMinToeY = rootY + (_restToeMinLocalY - clearanceMeters);
                float lowestToeY = float.MaxValue;
                if (_leftToesBone != null) lowestToeY = Mathf.Min(lowestToeY, _leftToesBone.position.y);
                if (_rightToesBone != null) lowestToeY = Mathf.Min(lowestToeY, _rightToesBone.position.y);
                if (lowestToeY < floorMinToeY)
                {
                    lift = Mathf.Max(lift, floorMinToeY - lowestToeY);
                }
            }

            if (lift > 1e-5f)
            {
                _hipsBone.position += new Vector3(0f, lift, 0f);
            }
            UpdateContactShadowsPublic();
        }

        private static float GetClampedWeight(Dictionary<string, float> weights, string key)
        {
            return (weights != null && weights.TryGetValue(key, out float v)) ? Mathf.Clamp01(v) : 0f;
        }

        public bool SampleActiveSpeechVisemesForDance(float dt, Dictionary<string, float> outWeights)
        {
            if (outWeights == null) return false;
            outWeights.Clear();
            if (!isSpeaking && !_useCoarticulatedVisemes)
            {
                return false;
            }

            _visemeDamper.Step(dt, outWeights);
            bool anyActive = isSpeaking;
            float aa = outWeights.TryGetValue("aa", out float vAa) ? vAa : 0f;
            float ih = outWeights.TryGetValue("ih", out float vIh) ? vIh : 0f;
            float ou = outWeights.TryGetValue("ou", out float vOu) ? vOu : 0f;
            float ee = outWeights.TryGetValue("ee", out float vEe) ? vEe : 0f;
            float oh = outWeights.TryGetValue("oh", out float vOh) ? vOh : 0f;
            if (aa > 0.002f || ih > 0.002f || ou > 0.002f || ee > 0.002f || oh > 0.002f)
            {
                anyActive = true;
            }
            else if (!isSpeaking)
            {
                _useCoarticulatedVisemes = false;
                _coupledJawOpenWeight = 0f;
                _coupledCheekSmileWeight = 0f;
                return false;
            }

            UpdateCoupledJawAndCheekWeights(aa, ih, ou, ee, oh);
            ApplyCoupledJawAndHeadSyllableMotion();
            return anyActive;
        }

        public void ApplyDanceVrmaLookAt(LookAtInput? lookAt)
        {
            if (lookAt.HasValue)
            {
                if (IsVrmRuntimeReady() && vrmInstance.Runtime.LookAt != null)
                {
                    if (!_hasSavedLookAtTargetType)
                    {
                        _savedLookAtTargetType = vrmInstance.LookAtTargetType;
                        _hasSavedLookAtTargetType = true;
                    }
                    vrmInstance.LookAtTargetType = VRM10ObjectLookAt.LookAtTargetTypes.YawPitchValue;
                    if (lookAt.Value.YawPitch is LookAtEyeDirection dir)
                    {
                        vrmInstance.Runtime.LookAt.SetYawPitchManually(dir.Yaw, dir.Pitch);
                    }
                    else if (lookAt.Value.WorldPosition is Vector3 worldPos)
                    {
                        var (yaw, pitch) = vrmInstance.Runtime.LookAt.CalculateYawPitchFromLookAtPosition(worldPos);
                        vrmInstance.Runtime.LookAt.SetYawPitchManually(yaw, pitch);
                    }
                }
                else if (lookAt.Value.YawPitch is LookAtEyeDirection editDir)
                {
                    if (_leftEyeBone != null) ApplyWorldAlignedDeltaRotation(_leftEyeBone, -editDir.Pitch, editDir.Yaw);
                    if (_rightEyeBone != null) ApplyWorldAlignedDeltaRotation(_rightEyeBone, -editDir.Pitch, editDir.Yaw);
                }
                return;
            }

            if (_hasSavedLookAtTargetType && vrmInstance != null)
            {
                vrmInstance.LookAtTargetType = _savedLookAtTargetType;
                _hasSavedLookAtTargetType = false;
            }
        }

        public void ApplyDanceFacialWeights(Dictionary<string, float> weights)
        {
            foreach (var kvp in EmotionBlendShapeMap)
            {
                float w = GetClampedWeight(weights, kvp.Key);
                _currentEmotionWeights[kvp.Key] = w;
                ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, w);
            }

            float blink = GetClampedWeight(weights, "blink");
            float winkExtraL = Mathf.Max(0f, GetClampedWeight(weights, "blinkLeft") - blink);
            float winkExtraR = Mathf.Max(0f, GetClampedWeight(weights, "blinkRight") - blink);
            _currentBlinkWeight = blink;
            ApplyPresetExpressionWeight(ExpressionPreset.blink, BlinkFallbackShapeNames, blink);
            ApplyPresetExpressionWeight(ExpressionPreset.blinkLeft, BlinkLeftFallbackShapeNames, winkExtraL);
            ApplyPresetExpressionWeight(ExpressionPreset.blinkRight, BlinkRightFallbackShapeNames, winkExtraR);

            foreach (var kvp in VisemeBlendShapeMap)
            {
                float w = GetClampedWeight(weights, kvp.Key);
                ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, w);
            }

            ApplyPresetExpressionWeight(ExpressionPreset.lookUp, LookUpFallbackShapeNames, GetClampedWeight(weights, "lookUp"));
            ApplyPresetExpressionWeight(ExpressionPreset.lookDown, LookDownFallbackShapeNames, GetClampedWeight(weights, "lookDown"));
            ApplyPresetExpressionWeight(ExpressionPreset.lookLeft, LookLeftFallbackShapeNames, GetClampedWeight(weights, "lookLeft"));
            ApplyPresetExpressionWeight(ExpressionPreset.lookRight, LookRightFallbackShapeNames, GetClampedWeight(weights, "lookRight"));

            ApplyCustomExpressionWeight("cheekBlush", GetClampedWeight(weights, "cheekBlush"));
            ApplyCustomExpressionWeight("softCatSmile", GetClampedWeight(weights, "softCatSmile"));
            ApplyCustomExpressionWeight("sleepyHalfLid", GetClampedWeight(weights, "sleepyHalfLid"));
            ApplyCustomExpressionWeight("curiousPout", GetClampedWeight(weights, "curiousPout"));
            ApplyCustomExpressionWeight("yawnOpen", GetClampedWeight(weights, "yawnOpen"));
            ApplyCustomExpressionWeight("Sit_Chair_Drape", 0f);
            ApplyCustomExpressionWeight("Lean_Desk_Drape", 0f);

            for (int i = 0; i < _activeExtraDanceCustomExprs.Count; i++)
            {
                string prevKey = _activeExtraDanceCustomExprs[i];
                if (weights == null || !weights.ContainsKey(prevKey))
                {
                    ApplyCustomExpressionWeight(prevKey, 0f);
                }
            }
            _activeExtraDanceCustomExprs.Clear();

            if (weights != null)
            {
                foreach (var kvp in weights)
                {
                    if (string.IsNullOrEmpty(kvp.Key) || KnownDanceFacialKeys.Contains(kvp.Key)) continue;
                    ApplyCustomExpressionWeight(kvp.Key, Mathf.Clamp01(kvp.Value));
                    _activeExtraDanceCustomExprs.Add(kvp.Key);
                }
            }
        }

        public void ClearDanceFacialOverrides()
        {
            ApplyPresetExpressionWeight(ExpressionPreset.blinkLeft, BlinkLeftFallbackShapeNames, 0f);
            ApplyPresetExpressionWeight(ExpressionPreset.blinkRight, BlinkRightFallbackShapeNames, 0f);
            ApplyPresetExpressionWeight(ExpressionPreset.blink, BlinkFallbackShapeNames, 0f);
            ApplyPresetExpressionWeight(ExpressionPreset.lookUp, LookUpFallbackShapeNames, 0f);
            ApplyPresetExpressionWeight(ExpressionPreset.lookDown, LookDownFallbackShapeNames, 0f);
            ApplyPresetExpressionWeight(ExpressionPreset.lookLeft, LookLeftFallbackShapeNames, 0f);
            ApplyPresetExpressionWeight(ExpressionPreset.lookRight, LookRightFallbackShapeNames, 0f);
            for (int i = 0; i < _activeExtraDanceCustomExprs.Count; i++)
            {
                ApplyCustomExpressionWeight(_activeExtraDanceCustomExprs[i], 0f);
            }
            _activeExtraDanceCustomExprs.Clear();
            ApplyDanceVrmaLookAt(null);
            SetViseme(null, 0f);
            ApplyAllEmotionWeightsImmediate(currentEmotion);
        }

        private void ApplyLookAtOverlay(float dt)
        {
            if (ikController == null) return;

            InteractionLivelinessProfile liveliness = InteractionLivelinessProfile.ForPreset(currentLiveliness);
            ikController.saccadeScale = liveliness.SaccadeScale;
            ikController.isThinking = isThinking;
            ikController.StepSaccades(dt);

            Transform rootTf = AvatarRoot.transform;
            float goalYaw = 0f;
            float goalPitch = 0f;

            if (ikController.ikActive)
            {
                Vector3 desiredPos = ikController.targetTransform != null
                    ? ikController.targetTransform.position
                    : ikController.targetPosition;
                Vector3 headOrigin = _headBone != null
                    ? _headBone.position
                    : rootTf.position + Vector3.up * 1.45f;

                Vector3 worldDir = desiredPos - headOrigin;
                if (worldDir.sqrMagnitude > 1e-4f)
                {
                    Vector3 localDir = Quaternion.Inverse(rootTf.rotation) * worldDir.normalized;
                    if (localDir.z > 0.01f)
                    {
                        goalYaw = Mathf.Clamp(Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg, ikController.minYawDeg, ikController.maxYawDeg);
                        goalPitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(localDir.y, -1f, 1f)) * Mathf.Rad2Deg, ikController.minPitchDeg, ikController.maxPitchDeg);
                    }
                }
            }

            float safeDt = Mathf.Max(dt, 0.001f);
            float eyeAlpha = 1f - Mathf.Exp(-safeDt / Mathf.Max(0.02f, ikController.eyeSmoothTime));
            float headAlpha = 1f - Mathf.Exp(-safeDt / Mathf.Max(0.04f, ikController.headSmoothTime));
            float chestAlpha = 1f - Mathf.Exp(-safeDt / Mathf.Max(0.08f, ikController.chestSmoothTime));

            _eyeYawDeg = Mathf.Lerp(_eyeYawDeg, goalYaw, eyeAlpha);
            _eyePitchDeg = Mathf.Lerp(_eyePitchDeg, goalPitch, eyeAlpha);
            _headYawDeg = Mathf.Lerp(_headYawDeg, goalYaw, headAlpha);
            _headPitchDeg = Mathf.Lerp(_headPitchDeg, goalPitch, headAlpha);
            _chestYawDeg = Mathf.Lerp(_chestYawDeg, goalYaw, chestAlpha);
            _chestPitchDeg = Mathf.Lerp(_chestPitchDeg, goalPitch, chestAlpha);

            Vector2 saccade = ikController.CurrentSaccadeOffsetDeg;
            float totalEyeYaw = Mathf.Clamp(_eyeYawDeg * ikController.eyesWeight + saccade.x, -16f, 16f);
            float totalEyePitch = Mathf.Clamp(_eyePitchDeg * ikController.eyesWeight + saccade.y, -12f, 12f);

            if (Mathf.Abs(_chestYawDeg) > 0.04f || Mathf.Abs(_chestPitchDeg) > 0.04f)
            {
                if (_upperChestBone != null && ikController.bodyWeight > 0.001f)
                {
                    float w = ikController.bodyWeight;
                    ApplyWorldAlignedDeltaRotation(_upperChestBone, -_chestPitchDeg * w, _chestYawDeg * w);
                }
            }

            if (Mathf.Abs(_headYawDeg) > 0.04f || Mathf.Abs(_headPitchDeg) > 0.04f)
            {
                if (_neckBone != null && ikController.headWeight > 0.001f)
                {
                    float w = ikController.headWeight * 0.4f;
                    ApplyWorldAlignedDeltaRotation(_neckBone, -_headPitchDeg * w, _headYawDeg * w);
                }
                if (_headBone != null && ikController.headWeight > 0.001f)
                {
                    float w = ikController.headWeight * 0.6f;
                    ApplyWorldAlignedDeltaRotation(_headBone, -_headPitchDeg * w, _headYawDeg * w);
                }
            }

            if (Mathf.Abs(totalEyeYaw) > 0.03f || Mathf.Abs(totalEyePitch) > 0.03f)
            {
                if (_leftEyeBone != null)
                {
                    ApplyWorldAlignedDeltaRotation(_leftEyeBone, -totalEyePitch, totalEyeYaw);
                }
                if (_rightEyeBone != null)
                {
                    ApplyWorldAlignedDeltaRotation(_rightEyeBone, -totalEyePitch, totalEyeYaw);
                }
            }
        }

        private void ApplyWorldAlignedDeltaRotation(Transform bone, float pitchDeg, float yawDeg)
        {
            if (bone == null) return;
            Quaternion qChar = Quaternion.Euler(pitchDeg, yawDeg, 0f);
            if (_restPoseByTransform.TryGetValue(bone, out BoneRestPose rest))
            {
                Quaternion invWorld = Quaternion.Inverse(rest.initWorldRotation);
                bone.localRotation = Quaternion.Normalize(bone.localRotation * (invWorld * qChar * rest.initWorldRotation));
            }
            else
            {
                bone.localRotation = Quaternion.Normalize(bone.localRotation * qChar);
            }
        }

        // ---------------------------------------------------------------------
        // 3. SetViseme(vowel, weight) & Coarticulation
        // ---------------------------------------------------------------------
        public void SetViseme(string vowel, float weight = 0.85f)
        {
            _useCoarticulatedVisemes = false;
            string cleanVowel = NormalizeVisemeName(vowel);
            float safeWeight = (!float.IsNaN(weight) && !float.IsInfinity(weight))
                ? Mathf.Clamp01(weight)
                : 0.85f;

            _visemeDamper.SetImmediate(cleanVowel, cleanVowel != null ? safeWeight : 0f);
            ApplyVisemeMapImmediate(cleanVowel, safeWeight);
        }

        /// <summary>
        /// Sets the active speech viseme goal for asymmetric coarticulation blending (40ms attack / 85ms release).
        /// </summary>
        public void SetCoarticulatedVisemeTarget(string vowel, float weight = 0.85f)
        {
            string cleanVowel = NormalizeVisemeName(vowel);
            float safeWeight = (!float.IsNaN(weight) && !float.IsInfinity(weight))
                ? Mathf.Clamp01(weight)
                : 0.85f;
            _visemeDamper.SetTarget(cleanVowel, cleanVowel != null ? safeWeight : 0f);
            _useCoarticulatedVisemes = true;
        }

        private static string NormalizeVisemeName(string vowel)
        {
            if (string.IsNullOrWhiteSpace(vowel)) return null;
            string trimmed = vowel.Trim().ToLowerInvariant();
            return ValidVisemes.Contains(trimmed) ? trimmed : null;
        }

        private void ApplyVisemeMapImmediate(string cleanVowel, float safeWeight)
        {
            float aaW = 0f, ihW = 0f, ouW = 0f, eeW = 0f, ohW = 0f;
            foreach (var kvp in VisemeBlendShapeMap)
            {
                float w01 = (cleanVowel != null && string.Equals(kvp.Key, cleanVowel, StringComparison.OrdinalIgnoreCase))
                    ? safeWeight
                    : 0f;

                if (string.Equals(kvp.Key, "aa", StringComparison.OrdinalIgnoreCase)) aaW = w01;
                else if (string.Equals(kvp.Key, "ih", StringComparison.OrdinalIgnoreCase)) ihW = w01;
                else if (string.Equals(kvp.Key, "ou", StringComparison.OrdinalIgnoreCase)) ouW = w01;
                else if (string.Equals(kvp.Key, "ee", StringComparison.OrdinalIgnoreCase)) eeW = w01;
                else if (string.Equals(kvp.Key, "oh", StringComparison.OrdinalIgnoreCase)) ohW = w01;

                ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, w01);
            }

            UpdateCoupledJawAndCheekWeights(aaW, ihW, ouW, eeW, ohW);
        }

        private void StepVisemeCoarticulation(float dt)
        {
            if (!_useCoarticulatedVisemes || dt <= 1e-6f) return;

            _visemeDamper.Step(dt, _visemeWeightsOut);
            bool anyActive = false;
            float aaW = 0f, ihW = 0f, ouW = 0f, eeW = 0f, ohW = 0f;

            foreach (var kvp in VisemeBlendShapeMap)
            {
                float w01 = _visemeWeightsOut.TryGetValue(kvp.Key, out float val) ? val : 0f;
                if (w01 > 0.002f) anyActive = true;

                if (string.Equals(kvp.Key, "aa", StringComparison.OrdinalIgnoreCase)) aaW = w01;
                else if (string.Equals(kvp.Key, "ih", StringComparison.OrdinalIgnoreCase)) ihW = w01;
                else if (string.Equals(kvp.Key, "ou", StringComparison.OrdinalIgnoreCase)) ouW = w01;
                else if (string.Equals(kvp.Key, "ee", StringComparison.OrdinalIgnoreCase)) eeW = w01;
                else if (string.Equals(kvp.Key, "oh", StringComparison.OrdinalIgnoreCase)) ohW = w01;

                ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, w01);
            }

            UpdateCoupledJawAndCheekWeights(aaW, ihW, ouW, eeW, ohW);

            if (!isSpeaking && !anyActive)
            {
                _useCoarticulatedVisemes = false;
                _coupledJawOpenWeight = 0f;
                _coupledCheekSmileWeight = 0f;
            }
        }

        private void UpdateCoupledJawAndCheekWeights(float aa, float ih, float ou, float ee, float oh)
        {
            float jawEnergy = Mathf.Clamp01(aa * 1.00f + oh * 0.78f + ee * 0.45f + ih * 0.30f + ou * 0.32f);
            float smileEnergy = Mathf.Clamp01(ih * 0.78f + ee * 0.88f + aa * 0.24f + oh * 0.14f);

            bool negativeMood = string.Equals(currentEmotion, "angry", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(currentEmotion, "sad", StringComparison.OrdinalIgnoreCase);

            _coupledJawOpenWeight = isSpeaking ? jawEnergy * 0.14f : 0f;
            _coupledCheekSmileWeight = (isSpeaking && !negativeMood) ? smileEnergy * 0.24f : 0f;
        }

        private void ApplyCoupledJawAndHeadSyllableMotion()
        {
            if (_jawBone != null && _coupledJawOpenWeight > 0.001f)
            {
                ApplyWorldAlignedDeltaRotation(_jawBone, _coupledJawOpenWeight * 22f, 0f);
            }
            if (_headBone != null && _coupledJawOpenWeight > 0.002f)
            {
                ApplyWorldAlignedDeltaRotation(_headBone, _coupledJawOpenWeight * 5.2f, 0f);
            }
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

            if (!isSpeaking)
            {
                _visemeDamper.SetTarget(null, 0f);
                if (!_useCoarticulatedVisemes)
                {
                    SetViseme(null, 0f);
                }
            }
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
            _currentBust = ClampProportion(bust);
            _currentWaist = ClampProportion(waist);
            _currentHip = ClampProportion(hip);
            _currentThigh = ClampProportion(thigh);

            ApplyBlendShapeWeightToAllMeshes("Body_Bust_Size", _currentBust * 100f);
            ApplyBlendShapeWeightToAllMeshes("Body_Waist_Slim", _currentWaist * 100f);
            ApplyBlendShapeWeightToAllMeshes("Body_Hip_Width", _currentHip * 100f);
            ApplyBlendShapeWeightToAllMeshes("Body_Thigh_Full", _currentThigh * 100f);
        }

        private static float ClampProportion(float val)
        {
            if (float.IsNaN(val) || float.IsInfinity(val)) return 0f;
            return Mathf.Clamp(val, 0f, 1.5f);
        }

        private void ApplyBlendShapeWeightToAllMeshes(string shapeName, float weight)
        {
            if (characterMeshes != null)
            {
                for (int i = 0; i < characterMeshes.Length; i++)
                {
                    ApplyBlendShapeWeight(characterMeshes[i], shapeName, weight);
                }
            }
            if (characterMesh != null)
            {
                ApplyBlendShapeWeight(characterMesh, shapeName, weight);
            }
        }

        private void ApplyBlendShapeWeight(SkinnedMeshRenderer smr, string shapeName, float weight)
        {
            if (smr == null || smr.sharedMesh == null || string.IsNullOrEmpty(shapeName)) return;
            if (!_meshBlendShapeIndexCache.TryGetValue(smr, out Dictionary<string, int> indexMap))
            {
                indexMap = new Dictionary<string, int>(16, StringComparer.Ordinal);
                _meshBlendShapeIndexCache[smr] = indexMap;
            }
            if (!indexMap.TryGetValue(shapeName, out int idx))
            {
                idx = smr.sharedMesh.GetBlendShapeIndex(shapeName);
                indexMap[shapeName] = idx;
            }
            if (idx >= 0)
            {
                smr.SetBlendShapeWeight(idx, weight);
            }
        }

        private void EnsureVrmExpressionCache()
        {
            if (vrmInstance == null || vrmInstance.Vrm == null || vrmInstance.Vrm.Expression == null)
            {
                _vrmRuntimeExpressionKeys.Clear();
                _customMorphBindingCache.Clear();
                _cachedVrmKeysOwner = null;
                return;
            }
            if (_cachedVrmKeysOwner == vrmInstance && _vrmRuntimeExpressionKeys.Count > 0)
            {
                return;
            }

            _cachedVrmKeysOwner = vrmInstance;
            _vrmRuntimeExpressionKeys.Clear();
            _customMorphBindingCache.Clear();

            var exprObj = vrmInstance.Vrm.Expression;
            foreach (var pair in exprObj.Clips)
            {
                if (pair.Clip == null) continue;
                ExpressionKey key = pair.Preset == ExpressionPreset.custom
                    ? GetOrCreateCustomExpressionKey(pair.Clip.name)
                    : GetPresetExpressionKey(pair.Preset);
                _vrmRuntimeExpressionKeys.Add(key);
            }

            if (exprObj.CustomClips != null)
            {
                Transform rootTf = vrmInstance.transform;
                for (int c = 0; c < exprObj.CustomClips.Count; c++)
                {
                    VRM10Expression clip = exprObj.CustomClips[c];
                    if (clip == null || string.IsNullOrEmpty(clip.name)) continue;
                    ExpressionKey customKey = GetOrCreateCustomExpressionKey(clip.name);
                    _vrmRuntimeExpressionKeys.Add(customKey);

                    if (clip.MorphTargetBindings == null || clip.MorphTargetBindings.Length == 0) continue;
                    var resolved = new List<CachedMorphBinding>(clip.MorphTargetBindings.Length);
                    for (int b = 0; b < clip.MorphTargetBindings.Length; b++)
                    {
                        MorphTargetBinding binding = clip.MorphTargetBindings[b];
                        Transform targetTf = string.IsNullOrEmpty(binding.RelativePath)
                            ? rootTf
                            : rootTf.Find(binding.RelativePath);
                        SkinnedMeshRenderer smr = targetTf != null ? targetTf.GetComponent<SkinnedMeshRenderer>() : null;
                        if (smr != null && smr.sharedMesh != null &&
                            binding.Index >= 0 && binding.Index < smr.sharedMesh.blendShapeCount)
                        {
                            resolved.Add(new CachedMorphBinding
                            {
                                smr = smr,
                                index = binding.Index,
                                weight = binding.Weight
                            });
                        }
                    }
                    if (resolved.Count > 0)
                    {
                        _customMorphBindingCache[clip.name] = resolved.ToArray();
                    }
                }
            }
        }

        private static ExpressionKey GetPresetExpressionKey(ExpressionPreset preset)
        {
            if (PresetExpressionKeyCache.TryGetValue(preset, out ExpressionKey cached))
            {
                return cached;
            }
            ExpressionKey created = ExpressionKey.CreateFromPreset(preset);
            PresetExpressionKeyCache[preset] = created;
            return created;
        }

        private ExpressionKey GetOrCreateCustomExpressionKey(string exprName)
        {
            if (!_customExpressionKeyCache.TryGetValue(exprName, out ExpressionKey key))
            {
                key = ExpressionKey.CreateCustom(exprName);
                _customExpressionKeyCache[exprName] = key;
            }
            return key;
        }

        private void ApplyPresetExpressionWeight(ExpressionPreset preset, string[] fallbackShapeNames, float weight01)
        {
            EnsureVrmExpressionCache();
            ExpressionKey key = GetPresetExpressionKey(preset);
            if (IsVrmRuntimeReady() && _vrmRuntimeExpressionKeys.Contains(key))
            {
                vrmInstance.Runtime.Expression.SetWeight(key, weight01);
                return;
            }

            if (fallbackShapeNames != null)
            {
                float pct = weight01 * 100f;
                for (int i = 0; i < fallbackShapeNames.Length; i++)
                {
                    ApplyBlendShapeWeightToAllMeshes(fallbackShapeNames[i], pct);
                }
            }
        }

        /// <summary>
        /// Drives one of the 5 Character 2.0 micro-expressions (cheekBlush, softCatSmile, sleepyHalfLid, curiousPout, yawnOpen).
        /// </summary>
        public void SetMicroExpression(string expressionName, float weight01)
        {
            if (string.IsNullOrWhiteSpace(expressionName)) return;
            string clean = expressionName.Trim();
            if (!ValidMicroExpressions.Contains(clean)) return;
            float w = (!float.IsNaN(weight01) && !float.IsInfinity(weight01)) ? Mathf.Clamp01(weight01) : 0f;
            _microExpressionWeights[clean] = w;
            ApplyCustomExpressionWeight(clean, w);
        }

        public void ClearMicroExpressions()
        {
            foreach (string name in ValidMicroExpressions)
            {
                _microExpressionWeights[name] = 0f;
                ApplyCustomExpressionWeight(name, 0f);
            }
            SetAsmrEyeGaze(0f, 0f);
        }

        /// <summary>
        /// Drives subtle upward eye gaze and close-range convergence during ASMR desk-rest.
        /// </summary>
        public void SetAsmrEyeGaze(float upWeight01, float convergenceDeg = 1.6f)
        {
            _asmrLookUpWeight = (!float.IsNaN(upWeight01) && !float.IsInfinity(upWeight01))
                ? Mathf.Clamp01(upWeight01)
                : 0f;
            _asmrConvergenceDeg = (!float.IsNaN(convergenceDeg) && !float.IsInfinity(convergenceDeg))
                ? Mathf.Clamp(convergenceDeg, 0f, 4f)
                : 0f;

            ApplyAsmrLookUpExpression(_asmrLookUpWeight);
            if (!Application.isPlaying)
            {
                if ((_leftEyeBone == null || _rightEyeBone == null) && characterAnimator != null && characterAnimator.isHuman)
                {
                    _leftEyeBone ??= characterAnimator.GetBoneTransform(HumanBodyBones.LeftEye);
                    _rightEyeBone ??= characterAnimator.GetBoneTransform(HumanBodyBones.RightEye);
                }
                if (_leftEyeBone != null && _restPoseByTransform.TryGetValue(_leftEyeBone, out BoneRestPose lRest))
                {
                    _leftEyeBone.localRotation = lRest.localRotation;
                }
                if (_rightEyeBone != null && _restPoseByTransform.TryGetValue(_rightEyeBone, out BoneRestPose rRest))
                {
                    _rightEyeBone.localRotation = rRest.localRotation;
                }
                ApplyAsmrEyeGazeOverlay();
            }
        }

        private void ApplyAsmrLookUpExpression(float weight01)
        {
            ApplyPresetExpressionWeight(ExpressionPreset.lookUp, LookUpFallbackShapeNames, weight01);
        }

        private void ApplyAsmrEyeGazeOverlay()
        {
            if (_asmrLookUpWeight <= 0.001f && _asmrConvergenceDeg <= 0.001f) return;

            if ((_leftEyeBone == null || _rightEyeBone == null) && characterAnimator != null && characterAnimator.isHuman)
            {
                _leftEyeBone ??= characterAnimator.GetBoneTransform(HumanBodyBones.LeftEye);
                _rightEyeBone ??= characterAnimator.GetBoneTransform(HumanBodyBones.RightEye);
            }

            float pitchUp = -5.5f * _asmrLookUpWeight;
            if (_leftEyeBone != null)
            {
                ApplyWorldAlignedDeltaRotation(_leftEyeBone, pitchUp, _asmrConvergenceDeg);
            }
            if (_rightEyeBone != null)
            {
                ApplyWorldAlignedDeltaRotation(_rightEyeBone, pitchUp, -_asmrConvergenceDeg);
            }
        }

        /// <summary>
        /// Sets seated cloth corrective blendshape weights (Sit_Chair_Drape, Lean_Desk_Drape).
        /// </summary>
        public void SetSeatedDrapeWeights(float sitChairWeight01, float leanDeskWeight01 = 0f)
        {
            _sitChairDrapeWeight = (!float.IsNaN(sitChairWeight01) && !float.IsInfinity(sitChairWeight01))
                ? Mathf.Clamp01(sitChairWeight01)
                : 0f;
            _leanDeskDrapeWeight = (!float.IsNaN(leanDeskWeight01) && !float.IsInfinity(leanDeskWeight01))
                ? Mathf.Clamp01(leanDeskWeight01)
                : 0f;
            ApplyCustomExpressionWeight("Sit_Chair_Drape", _sitChairDrapeWeight);
            ApplyCustomExpressionWeight("Lean_Desk_Drape", _leanDeskDrapeWeight);
        }

        public void RefreshDrapeAndBodyMorphs()
        {
            ApplyCustomExpressionWeight("Sit_Chair_Drape", _sitChairDrapeWeight);
            ApplyCustomExpressionWeight("Lean_Desk_Drape", _leanDeskDrapeWeight);
            ApplyBlendShapeWeightToAllMeshes("Body_Bust_Size", _currentBust * 100f);
            ApplyBlendShapeWeightToAllMeshes("Body_Waist_Slim", _currentWaist * 100f);
            ApplyBlendShapeWeightToAllMeshes("Body_Hip_Width", _currentHip * 100f);
            ApplyBlendShapeWeightToAllMeshes("Body_Thigh_Full", _currentThigh * 100f);
        }

        public void TriggerWardrobeShimmerPulse(float durationSec = 0.35f)
        {
            _wardrobeShimmerDuration = Mathf.Max(0.10f, durationSec);
            _wardrobeShimmerRemaining = _wardrobeShimmerDuration;
            Shader.SetGlobalFloat(ShaderIdWardrobeShimmerPulse, 1f);
        }

        /// <summary>
        /// Enables or disables Miyuki's ergonomic seated posture (used in CozyStudyDesk preset).
        /// </summary>
        public void SetSeatedMode(bool seated)
        {
            if (isSeatedMode == seated) return;
            isSeatedMode = seated;
            _sitChairDrapeWeight = seated ? 1f : 0f;
            if (!seated) _leanDeskDrapeWeight = 0f;
            ApplyCustomExpressionWeight("Sit_Chair_Drape", _sitChairDrapeWeight);
            ApplyCustomExpressionWeight("Lean_Desk_Drape", _leanDeskDrapeWeight);
            if (seated && string.Equals(currentGesture, "Idle", StringComparison.OrdinalIgnoreCase))
            {
                _boneSpringDamper.Reset();
                ActivateGestureClip("Seated_Idle_Breathe", crossFade: false);
                EvaluateClipPoseImmediate("Seated_Idle_Breathe", 0f);
            }
            else if (!seated && currentGesture != null && currentGesture.StartsWith("Seated_", StringComparison.OrdinalIgnoreCase))
            {
                _boneSpringDamper.Reset();
                currentGesture = "Idle";
                ActivateGestureClip("Idle", crossFade: false);
                EvaluateClipPoseImmediate("Idle", 0f);
            }
            else if (!seated && _activeGestureClip != null && _activeGestureClip.includesLowerBodyPose)
            {
                _boneSpringDamper.Reset();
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

        private void ApplyCustomExpressionWeight(string exprName, float weight01)
        {
            if (string.IsNullOrEmpty(exprName)) return;
            EnsureVrmExpressionCache();
            ExpressionKey key = GetOrCreateCustomExpressionKey(exprName);
            if (IsVrmRuntimeReady() && _vrmRuntimeExpressionKeys.Contains(key))
            {
                vrmInstance.Runtime.Expression.SetWeight(key, weight01);
                return;
            }

            if (_customMorphBindingCache.TryGetValue(exprName, out CachedMorphBinding[] cachedBindings))
            {
                for (int i = 0; i < cachedBindings.Length; i++)
                {
                    CachedMorphBinding b = cachedBindings[i];
                    if (b.smr != null)
                    {
                        b.smr.SetBlendShapeWeight(b.index, Mathf.Clamp(weight01 * b.weight * 100f, 0f, 100f));
                    }
                }
                return;
            }

            ApplyBlendShapeWeightToAllMeshes(exprName, weight01 * 100f);
        }

#if UNITY_EDITOR
        public void ApplyEditorPreviewPosture()
        {
            if (Application.isPlaying) return;
            ResolveReferences();
            if (_restPoses.Count == 0)
            {
                CaptureRestPoses();
            }
            RebindHumanoidBoneReferences();
            RestoreRestPoses();
            bool appliedLowerBodyClip = false;
            if (gestureClips != null && gestureClips.Count > 0)
            {
                GestureClipData targetClip = null;
                if (isSeatedMode)
                {
                    targetClip = gestureClips.Find(c => string.Equals(c?.name, "Seated_Idle_Breathe", StringComparison.OrdinalIgnoreCase));
                }
                targetClip ??= gestureClips.Find(c => string.Equals(c?.name, "Idle", StringComparison.OrdinalIgnoreCase)) ?? gestureClips[0];
                if (targetClip?.tracks != null)
                {
                    appliedLowerBodyClip = targetClip.includesLowerBodyPose;
                    foreach (BonePoseTrack tr in targetClip.tracks)
                    {
                        if (tr?.boneTransform != null && tr.rotations != null && tr.rotations.Length > 0)
                        {
                            tr.boneTransform.localRotation = tr.rotations[0];
                        }
                        if (tr?.boneTransform != null && tr.localPositions != null && tr.localPositions.Length > 0)
                        {
                            tr.boneTransform.localPosition = tr.localPositions[0];
                        }
                    }
                }
            }
            if (isSeatedMode)
            {
                if (!appliedLowerBodyClip) ApplySeatedLowerBodyPoseIfActive();
                ApplyCustomExpressionWeight("Sit_Chair_Drape", Mathf.Clamp01(_sitChairDrapeWeight > 0.001f ? _sitChairDrapeWeight : 1f));
                ApplyCustomExpressionWeight("Lean_Desk_Drape", _leanDeskDrapeWeight);
            }
            else
            {
                ApplyCustomExpressionWeight("Sit_Chair_Drape", 0f);
                ApplyCustomExpressionWeight("Lean_Desk_Drape", 0f);
            }
            foreach (var kvp in _microExpressionWeights)
            {
                ApplyCustomExpressionWeight(kvp.Key, kvp.Value);
            }
            SettleSpringBonesForEditModePreview();
            UpdateContactShadowsPublic();
            UpdateCharacterShaderGlobals(0f);
        }
#endif

        private void StepMicroAndDrapeExpressions()
        {
            foreach (var kvp in _microExpressionWeights)
            {
                float w = kvp.Value;
                if (_headpatDynamicsWeight > 0.002f)
                {
                    if (string.Equals(kvp.Key, "sleepyHalfLid", StringComparison.OrdinalIgnoreCase))
                    {
                        w = Mathf.Max(w, _headpatDynamicsWeight * 0.48f);
                    }
                    else if (string.Equals(kvp.Key, "cheekBlush", StringComparison.OrdinalIgnoreCase))
                    {
                        w = Mathf.Max(w, _headpatDynamicsWeight * 0.65f);
                    }
                }
                if (_coupledCheekSmileWeight > 0.002f &&
                    string.Equals(kvp.Key, "softCatSmile", StringComparison.OrdinalIgnoreCase))
                {
                    w = Mathf.Clamp01(w + _coupledCheekSmileWeight);
                }
                if (_coupledJawOpenWeight > 0.002f &&
                    string.Equals(kvp.Key, "yawnOpen", StringComparison.OrdinalIgnoreCase))
                {
                    w = Mathf.Max(w, _coupledJawOpenWeight);
                }
                ApplyCustomExpressionWeight(kvp.Key, w);
            }
            if (_coupledCheekSmileWeight > 0.002f && !_microExpressionWeights.ContainsKey("softCatSmile"))
            {
                ApplyCustomExpressionWeight("softCatSmile", _coupledCheekSmileWeight);
            }
            if (_coupledJawOpenWeight > 0.002f && !_microExpressionWeights.ContainsKey("yawnOpen"))
            {
                ApplyCustomExpressionWeight("yawnOpen", _coupledJawOpenWeight);
            }
            if (_headpatDynamicsWeight > 0.002f)
            {
                if (!_microExpressionWeights.ContainsKey("sleepyHalfLid"))
                {
                    ApplyCustomExpressionWeight("sleepyHalfLid", _headpatDynamicsWeight * 0.48f);
                }
                if (!_microExpressionWeights.ContainsKey("cheekBlush"))
                {
                    ApplyCustomExpressionWeight("cheekBlush", _headpatDynamicsWeight * 0.65f);
                }
            }
            if (isSeatedMode || _sitChairDrapeWeight > 0.001f || _leanDeskDrapeWeight > 0.001f)
            {
                ApplyCustomExpressionWeight("Sit_Chair_Drape", _sitChairDrapeWeight);
                ApplyCustomExpressionWeight("Lean_Desk_Drape", _leanDeskDrapeWeight);
            }
            if (_asmrLookUpWeight > 0.001f)
            {
                ApplyAsmrLookUpExpression(_asmrLookUpWeight);
            }
        }

        private void ApplySeatedLowerBodyPoseIfActive()
        {
            if (!isSeatedMode || _hipsBone == null) return;
            if (_activeGestureClip != null && _activeGestureClip.includesLowerBodyPose) return;

            EnsureVrmaTPoseCache();
            bool TryGetBasePose(Transform tf, out BoneRestPose pose)
            {
                if (_vrmaTPoseByTransform != null && tf != null && _vrmaTPoseByTransform.TryGetValue(tf, out pose)) return true;
                if (tf != null && _restPoseByTransform.TryGetValue(tf, out pose)) return true;
                pose = default;
                return false;
            }
            void ApplySeatedBoneFromTPose(Transform bone, float pitchDeg, float yawDeg)
            {
                if (bone == null) return;
                Quaternion qChar = Quaternion.Euler(pitchDeg, yawDeg, 0f);
                if (TryGetBasePose(bone, out BoneRestPose basePose))
                {
                    Quaternion invWorld = Quaternion.Inverse(basePose.initWorldRotation);
                    bone.localRotation = Quaternion.Normalize(basePose.localRotation * (invWorld * qChar * basePose.initWorldRotation));
                }
                else
                {
                    bone.localRotation = Quaternion.Normalize(bone.localRotation * qChar);
                }
            }

            if (TryGetBasePose(_hipsBone, out BoneRestPose hipsBase))
            {
                // Seat cushion top is at y=0.45m, centered around z=-0.10m; boots rest cleanly on rug (y=0.006m)
                _hipsBone.localPosition = hipsBase.localPosition + new Vector3(0f, -0.370f, -0.10f);
                if (string.Equals(currentGesture, "Idle", StringComparison.OrdinalIgnoreCase))
                {
                    _hipsBone.localRotation = hipsBase.localRotation;
                }
            }

            ApplySeatedBoneFromTPose(_leftUpperLegBone, -87f, 3f);
            ApplySeatedBoneFromTPose(_rightUpperLegBone, -87f, -3f);
            ApplySeatedBoneFromTPose(_leftLowerLegBone, 87f, 0f);
            ApplySeatedBoneFromTPose(_rightLowerLegBone, 87f, 0f);
            if (_leftFootBone != null && TryGetBasePose(_leftFootBone, out BoneRestPose lfBase))
                _leftFootBone.localRotation = lfBase.localRotation;
            if (_rightFootBone != null && TryGetBasePose(_rightFootBone, out BoneRestPose rfBase))
                _rightFootBone.localRotation = rfBase.localRotation;

            // In default seated Idle, pitch upper arms slightly forward and bend forearms cleanly above the desk mat
            if (string.Equals(currentGesture, "Idle", StringComparison.OrdinalIgnoreCase))
            {
                ApplyCharacterSpaceDeltaOnCurrentPose(_leftUpperArmBone, -24f, 0f, -4f);
                ApplyCharacterSpaceDeltaOnCurrentPose(_rightUpperArmBone, -24f, 0f, 4f);
                ApplyCharacterSpaceDeltaOnCurrentPose(_leftLowerArmBone, -76f, 6f, 0f);
                ApplyCharacterSpaceDeltaOnCurrentPose(_rightLowerArmBone, -76f, -6f, 0f);
            }
        }

        private void ApplyCharacterSpaceDeltaOnCurrentPose(Transform bone, float pitchDeg, float yawDeg, float rollDeg)
        {
            if (bone == null) return;
            Transform rootTf = AvatarRoot.transform;
            Quaternion invRoot = Quaternion.Inverse(rootTf.rotation);
            Quaternion curCharRot = invRoot * bone.rotation;
            Quaternion parentCharRot = bone.parent != null
                ? invRoot * bone.parent.rotation
                : Quaternion.identity;
            Quaternion qChar = Quaternion.Euler(pitchDeg, yawDeg, rollDeg);
            bone.localRotation = Quaternion.Normalize(Quaternion.Inverse(parentCharRot) * qChar * curCharRot);
        }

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

        public void SetCameraView(string preset)
        {
            SetCameraPreset(preset);
        }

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
            ApplyEnvironmentPreset(clean, immediate: !Application.isPlaying || !_hasLightsInitialized);
        }

        private void ApplyEnvironmentPreset(string preset, bool immediate = false)
        {
            if (backdropController != null)
            {
                backdropController.SetMoodPreset(preset);
            }

            switch (preset)
            {
                case "Daylight Sun":
                    ConfigureLights(
                        hemiSky: new Color(0.996f, 0.953f, 0.780f), hemiGround: new Color(0.580f, 0.639f, 0.722f), hemiIntensity: 0.70f,
                        keyCol: new Color(1.0f, 0.984f, 0.922f), keyInt: 1.02f, keyPos: new Vector3(2.0f, 3.2f, 2.2f),
                        fillCol: new Color(0.878f, 0.949f, 0.996f), fillInt: 0.36f, fillPos: new Vector3(-1.5f, 1.2f, 1.8f),
                        rimCol: new Color(0.996f, 0.941f, 0.541f), rimInt: 0.52f, rimPos: new Vector3(0f, 2.2f, -2.4f),
                        immediate: immediate
                    );
                    if (!_isOverlayMode) SetPassthroughInternal(false);
                    break;

                case "Sunset Warmth":
                    ConfigureLights(
                        hemiSky: new Color(0.992f, 0.729f, 0.455f), hemiGround: new Color(0.278f, 0.333f, 0.412f), hemiIntensity: 0.66f,
                        keyCol: new Color(0.976f, 0.520f, 0.160f), keyInt: 1.06f, keyPos: new Vector3(2.2f, 1.6f, 1.6f),
                        fillCol: new Color(0.659f, 0.333f, 0.969f), fillInt: 0.38f, fillPos: new Vector3(-1.6f, 1.4f, 1.8f),
                        rimCol: new Color(0.984f, 0.749f, 0.141f), rimInt: 0.78f, rimPos: new Vector3(0f, 2.0f, -2.4f),
                        immediate: immediate
                    );
                    if (!_isOverlayMode) SetPassthroughInternal(false);
                    break;

                case "Midnight Neon":
                    ConfigureLights(
                        hemiSky: new Color(0.220f, 0.741f, 0.973f), hemiGround: new Color(0.118f, 0.106f, 0.294f), hemiIntensity: 0.58f,
                        keyCol: new Color(0.700f, 0.480f, 0.980f), keyInt: 0.92f, keyPos: new Vector3(1.4f, 2.0f, 2.0f),
                        fillCol: new Color(0.024f, 0.714f, 0.831f), fillInt: 0.48f, fillPos: new Vector3(-1.8f, 1.5f, 1.8f),
                        rimCol: new Color(0.957f, 0.247f, 0.369f), rimInt: 0.92f, rimPos: new Vector3(0f, 2.0f, -2.2f),
                        immediate: immediate
                    );
                    if (!_isOverlayMode) SetPassthroughInternal(false);
                    break;

                case "AR Desk Mode":
                    ConfigureLights(
                        hemiSky: Color.white, hemiGround: new Color(0.392f, 0.455f, 0.545f), hemiIntensity: 0.68f,
                        keyCol: Color.white, keyInt: 0.95f, keyPos: new Vector3(1.2f, 2.5f, 2.2f),
                        fillCol: new Color(0.945f, 0.961f, 0.976f), fillInt: 0.35f, fillPos: new Vector3(-1.5f, 1.5f, 1.8f),
                        rimCol: new Color(0.431f, 0.906f, 0.718f), rimInt: 0.55f, rimPos: new Vector3(0f, 2.2f, -2.4f),
                        immediate: immediate
                    );
                    SetPassthroughInternal(true);
                    break;

                case "Studio Dark":
                default:
                    ConfigureLights(
                        hemiSky: Color.white, hemiGround: new Color(0.220f, 0.270f, 0.360f), hemiIntensity: 0.56f,
                        keyCol: new Color(1.0f, 0.975f, 0.950f), keyInt: 0.85f, keyPos: new Vector3(1.2f, 2.2f, 2.6f),
                        fillCol: new Color(0.860f, 0.920f, 1.000f), fillInt: 0.30f, fillPos: new Vector3(-1.6f, 1.5f, 2.0f),
                        rimCol: new Color(0.431f, 0.906f, 0.718f), rimInt: 0.58f, rimPos: new Vector3(0f, 2.2f, -2.4f),
                        immediate: immediate
                    );
                    if (!_isOverlayMode) SetPassthroughInternal(false);
                    if (environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                        string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
                    {
                        environmentDirector.ApplyImmediate();
                    }
                    break;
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
            }
            if (environmentDirector != null && string.Equals(normalized, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase) && !_isOverlayMode && !isArPassthrough)
            {
                environmentDirector.ApplyImmediate();
            }
            SyncSeatedStateToActivePreset();
            if (_isOverlayMode || isArPassthrough || !string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
                Shader.SetGlobalVector("_MiyukiCharKeyDir", Vector4.zero);
        }

        public void SetWorkPeriod(string period, bool immediate = false)
        {
            WorkPeriod parsed = MiyukiEnvironmentDirector.ParseWorkPeriod(period);
            currentWorkPeriod = MiyukiEnvironmentDirector.ToWorkPeriodName(parsed);
            if (environmentDirector != null)
            {
                environmentDirector.SetWorkPeriod(parsed, immediate);
            }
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

        private void ConfigureLights(
            Color hemiSky, Color hemiGround, float hemiIntensity,
            Color keyCol, float keyInt, Vector3 keyPos,
            Color fillCol, float fillInt, Vector3 fillPos,
            Color rimCol, float rimInt, Vector3 rimPos,
            bool immediate = false)
        {
            if (_isOverlayMode)
            {
                // Deepen cel shadow trough & rim contrast over bright/dark desktop wallpapers
                // while keeping foreground luminance & saturation well within 10% of opaque Studio Dark.
                hemiGround = Color.Lerp(hemiGround, new Color(0.14f, 0.18f, 0.27f), 0.35f);
                hemiIntensity *= 0.78f;
                fillInt *= 0.74f;
                keyInt *= 1.06f;
                rimInt *= 1.08f;
            }

            float overlayScale = 1.0f;
            _goalHemiSky = hemiSky;
            _goalHemiGround = hemiGround;
            _goalHemiIntensity = hemiIntensity * overlayScale;
            _goalKeyCol = keyCol;
            _goalKeyInt = keyInt * overlayScale;
            _goalKeyPos = keyPos;
            _goalFillCol = fillCol;
            _goalFillInt = fillInt * overlayScale;
            _goalFillPos = fillPos;
            _goalRimCol = rimCol;
            _goalRimInt = rimInt * overlayScale;
            _goalRimPos = rimPos;

            if (immediate || !Application.isPlaying)
            {
                _hasLightsInitialized = true;
                _curHemiSky = hemiSky;
                _curHemiGround = hemiGround;
                _curHemiIntensity = _goalHemiIntensity;

                Color fillBounce = fillCol * (_goalFillInt * 0.42f);
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = hemiSky * _goalHemiIntensity + fillBounce * 0.4f;
                RenderSettings.ambientEquatorColor = Color.Lerp(hemiSky, hemiGround, 0.5f) * _goalHemiIntensity + fillBounce;
                RenderSettings.ambientGroundColor = hemiGround * _goalHemiIntensity + fillBounce * 0.6f;

                ConfigureLight(keyLight, keyCol, _goalKeyInt, keyPos, Vector3.up * 1.2f);
                DisableSecondaryDirectionalLight(fillLight);
                DisableSecondaryDirectionalLight(rimLight);

                Shader.SetGlobalColor(ShaderIdMiyukiRimColor, rimCol);
                Shader.SetGlobalFloat(ShaderIdMiyukiRimIntensity, Mathf.Clamp(_goalRimInt * 1.45f, 0.2f, 1.35f));
                Shader.SetGlobalColor(ShaderIdMiyukiFillColor, fillCol * _goalFillInt);
            }
        }

        private void StepLightingTransition(float dt)
        {
            if (environmentDirector != null && !_isOverlayMode && !isArPassthrough &&
                string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (!_hasLightsInitialized || dt <= 1e-6f) return;

            float alpha = 1f - Mathf.Exp(-dt / 0.18f);
            _curHemiSky = Color.Lerp(_curHemiSky, _goalHemiSky, alpha);
            _curHemiGround = Color.Lerp(_curHemiGround, _goalHemiGround, alpha);
            _curHemiIntensity = Mathf.Lerp(_curHemiIntensity, _goalHemiIntensity, alpha);

            Color fillBounce = _goalFillCol * (_goalFillInt * 0.42f);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = _curHemiSky * _curHemiIntensity + fillBounce * 0.4f;
            RenderSettings.ambientEquatorColor = Color.Lerp(_curHemiSky, _curHemiGround, 0.5f) * _curHemiIntensity + fillBounce;
            RenderSettings.ambientGroundColor = _curHemiGround * _curHemiIntensity + fillBounce * 0.6f;

            LerpLight(keyLight, _goalKeyCol, _goalKeyInt, _goalKeyPos, Vector3.up * 1.2f, alpha);
            DisableSecondaryDirectionalLight(fillLight);
            DisableSecondaryDirectionalLight(rimLight);

            Color curRimCol = Color.Lerp(Shader.GetGlobalColor(ShaderIdMiyukiRimColor), _goalRimCol, alpha);
            float curRimInt = Mathf.Lerp(Shader.GetGlobalFloat(ShaderIdMiyukiRimIntensity), Mathf.Clamp(_goalRimInt * 1.45f, 0.2f, 1.35f), alpha);
            Shader.SetGlobalColor(ShaderIdMiyukiRimColor, curRimCol);
            Shader.SetGlobalFloat(ShaderIdMiyukiRimIntensity, curRimInt);
            Shader.SetGlobalColor(ShaderIdMiyukiFillColor, _goalFillCol * _goalFillInt);
        }

        private static void DisableSecondaryDirectionalLight(Light light)
        {
            if (light == null) return;
            light.type = LightType.Point;
            light.intensity = 0f;
            light.enabled = false;
        }

        private void UpdateCharacterShaderGlobals(float dt)
        {
            Transform rootTf = AvatarRoot.transform;
            Vector3 headFwd = rootTf.forward;
            Vector3 headRight = rootTf.right;
            Vector3 headUp = rootTf.up;

            if (_headBone != null)
            {
                if (!_headRestCaptured)
                {
                    if (_restPoseByTransform.TryGetValue(_headBone, out BoneRestPose pose))
                    {
                        _headRestLocalToRootRot = pose.initWorldRotation;
                    }
                    else
                    {
                        _headRestLocalToRootRot = Quaternion.Inverse(rootTf.rotation) * _headBone.rotation;
                    }
                    _headRestCaptured = true;
                }

                Quaternion restWorld = rootTf.rotation * _headRestLocalToRootRot;
                Quaternion delta = _headBone.rotation * Quaternion.Inverse(restWorld);
                headFwd = (delta * rootTf.forward).normalized;
                headRight = (delta * rootTf.right).normalized;
                headUp = (delta * rootTf.up).normalized;
            }

            Shader.SetGlobalVector(ShaderIdHeadForwardWS, new Vector4(headFwd.x, headFwd.y, headFwd.z, 0f));
            Shader.SetGlobalVector(ShaderIdHeadRightWS, new Vector4(headRight.x, headRight.y, headRight.z, 0f));
            Shader.SetGlobalVector(ShaderIdHeadUpWS, new Vector4(headUp.x, headUp.y, headUp.z, 0f));

            if (!_hasLastHeadFwdForJiggle)
            {
                _lastHeadFwdForJiggle = headFwd;
                _hasLastHeadFwdForJiggle = true;
            }
            if (dt > 1e-5f)
            {
                Vector3 fwdDelta = headFwd - _lastHeadFwdForJiggle;
                Vector2 accel = new Vector2(-Vector3.Dot(fwdDelta, headRight), -Vector3.Dot(fwdDelta, headUp)) * 0.35f;
                const float omega = 24f;
                const float zeta = 0.55f;
                Vector2 springForce = -omega * omega * _eyeSpringPos - 2f * zeta * omega * _eyeSpringVel + accel / Mathf.Max(dt, 0.008f);
                _eyeSpringVel += springForce * dt;
                _eyeSpringPos += _eyeSpringVel * dt;
                if (_eyeSpringPos.magnitude > 0.009f)
                {
                    _eyeSpringPos = _eyeSpringPos.normalized * 0.009f;
                }
            }
            _lastHeadFwdForJiggle = headFwd;

            float happy = _currentEmotionWeights.TryGetValue("happy", out float hVal) ? hVal : 0f;
            float sparklePulse = 0.88f + 0.12f * Mathf.Sin(_elapsedDynamicsTime * 2.6f) + happy * 0.18f;
            float dilation = Mathf.Clamp(happy * 0.22f, -0.15f, 0.30f);

            Shader.SetGlobalVector(ShaderIdEyeMicroJiggle, new Vector4(_eyeSpringPos.x, _eyeSpringPos.y, 0f, 0f));
            Shader.SetGlobalFloat(ShaderIdEyeSparklePulse, sparklePulse);
            Shader.SetGlobalFloat(ShaderIdEyeDilation, dilation);

            if (_wardrobeShimmerRemaining > 0f)
            {
                _wardrobeShimmerRemaining = Mathf.Max(0f, _wardrobeShimmerRemaining - dt);
                float p = _wardrobeShimmerDuration > 1e-4f ? (_wardrobeShimmerRemaining / _wardrobeShimmerDuration) : 0f;
                Shader.SetGlobalFloat(ShaderIdWardrobeShimmerPulse, Mathf.Sin(p * Mathf.PI));
            }
            else
            {
                Shader.SetGlobalFloat(ShaderIdWardrobeShimmerPulse, 0f);
            }
        }

        private static void LerpLight(Light light, Color goalCol, float goalInt, Vector3 goalPos, Vector3 lookTarget, float alpha)
        {
            if (light == null) return;
            light.color = Color.Lerp(light.color, goalCol, alpha);
            light.intensity = Mathf.Lerp(light.intensity, goalInt, alpha);
            light.transform.position = Vector3.Lerp(light.transform.position, goalPos, alpha);
            light.transform.LookAt(lookTarget);
        }

        private static void ConfigureLight(Light light, Color color, float intensity, Vector3 pos, Vector3 target)
        {
            if (light == null) return;
            light.color = color;
            light.intensity = intensity;
            light.transform.position = pos;
            light.transform.LookAt(target);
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
            _touchColliderActive = active;
            if (active &&
                !float.IsNaN(worldPos.x) && !float.IsNaN(worldPos.y) && !float.IsNaN(worldPos.z) &&
                !float.IsInfinity(worldPos.x) && !float.IsInfinity(worldPos.y) && !float.IsInfinity(worldPos.z))
            {
                _touchColliderGoalWorldPos = worldPos;
            }
            else if (!active)
            {
                _touchColliderGoalWorldPos = AvatarRoot.transform.position + new Vector3(0f, 10f, 0f);
            }
        }

        private void EnsureTouchSpringCollider()
        {
            if (vrmInstance == null) return;

            Transform rootTf = vrmInstance.transform;
            Transform existingTf = FindDescendantRecursive(rootTf, TouchSpringColliderObjectName);
            GameObject colGo = existingTf != null ? existingTf.gameObject : null;
            if (colGo == null)
            {
                colGo = new GameObject(TouchSpringColliderObjectName);
                colGo.transform.SetParent(rootTf, false);
                colGo.transform.position = rootTf.position + new Vector3(0f, 10f, 0f);
            }

            _touchSpringColliderTransform = colGo.transform;
            _touchColliderCurrentWorldPos = colGo.transform.position;
            _touchColliderGoalWorldPos = colGo.transform.position;

            _touchSpringCollider = colGo.GetComponent<VRM10SpringBoneCollider>()
                ?? colGo.AddComponent<VRM10SpringBoneCollider>();
            _touchSpringCollider.ColliderType = VRM10SpringBoneColliderTypes.Sphere;
            _touchSpringCollider.Radius = 0.068f;
            _touchSpringCollider.Offset = Vector3.zero;

            _touchSpringColliderGroup = colGo.GetComponent<VRM10SpringBoneColliderGroup>()
                ?? colGo.AddComponent<VRM10SpringBoneColliderGroup>();
            _touchSpringColliderGroup.Name = "CG_MiyukiTouchSpring";
            if (_touchSpringColliderGroup.Colliders == null)
            {
                _touchSpringColliderGroup.Colliders = new List<VRM10SpringBoneCollider>();
            }
            if (!_touchSpringColliderGroup.Colliders.Contains(_touchSpringCollider))
            {
                _touchSpringColliderGroup.Colliders.Add(_touchSpringCollider);
            }

            if (vrmInstance.SpringBone != null)
            {
                if (!vrmInstance.SpringBone.ColliderGroups.Contains(_touchSpringColliderGroup))
                {
                    vrmInstance.SpringBone.ColliderGroups.Add(_touchSpringColliderGroup);
                }

                foreach (Vrm10InstanceSpringBone.Spring spring in vrmInstance.SpringBone.Springs)
                {
                    if (spring?.ColliderGroups != null && !spring.ColliderGroups.Contains(_touchSpringColliderGroup))
                    {
                        spring.ColliderGroups.Add(_touchSpringColliderGroup);
                    }
                }
            }

            EnsureSeatedStageSpringColliders(rootTf);
            _touchColliderPendingReconstruct = true;
        }

        private void EnsureSeatedStageSpringColliders(Transform rootTf)
        {
            if (vrmInstance == null || vrmInstance.SpringBone == null || rootTf == null) return;

            VRM10SpringBoneColliderGroup CreateStageCollider(
                string objName,
                string groupName,
                VRM10SpringBoneColliderTypes colType,
                float radius,
                Vector3 initialLocalPos,
                Vector3 normalOrTail,
                out Transform tfOut)
            {
                Transform existing = FindDescendantRecursive(rootTf, objName);
                GameObject go = existing != null ? existing.gameObject : new GameObject(objName);
                if (existing == null)
                {
                    go.transform.SetParent(rootTf, false);
                    go.transform.localPosition = initialLocalPos;
                }
                tfOut = go.transform;
                var col = go.GetComponent<VRM10SpringBoneCollider>() ?? go.AddComponent<VRM10SpringBoneCollider>();
                col.ColliderType = colType;
                col.Radius = radius;
                col.Offset = Vector3.zero;
                if (colType == VRM10SpringBoneColliderTypes.Plane)
                {
                    col.Normal = normalOrTail.normalized;
                }
                else
                {
                    col.Tail = normalOrTail;
                }
                var grp = go.GetComponent<VRM10SpringBoneColliderGroup>() ?? go.AddComponent<VRM10SpringBoneColliderGroup>();
                grp.Name = groupName;
                grp.Colliders ??= new List<VRM10SpringBoneCollider>();
                if (!grp.Colliders.Contains(col)) grp.Colliders.Add(col);
                if (!vrmInstance.SpringBone.ColliderGroups.Contains(grp)) vrmInstance.SpringBone.ColliderGroups.Add(grp);
                return grp;
            }

            VRM10SpringBoneColliderGroup CreateBoneColliderChain(
                Transform bone,
                string objName,
                string groupName,
                Vector3[] offsets,
                Vector3[] tails,
                float[] radii,
                VRM10SpringBoneColliderTypes[] types)
            {
                if (bone == null) return null;
                Transform existing = bone.Find(objName);
                GameObject go = existing != null ? existing.gameObject : new GameObject(objName);
                if (existing == null)
                {
                    go.transform.SetParent(bone, false);
                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.identity;
                }

                var grp = go.GetComponent<VRM10SpringBoneColliderGroup>() ?? go.AddComponent<VRM10SpringBoneColliderGroup>();
                grp.Name = groupName;
                grp.Colliders ??= new List<VRM10SpringBoneCollider>();

                VRM10SpringBoneCollider[] existingCols = go.GetComponents<VRM10SpringBoneCollider>();
                for (int i = 0; i < offsets.Length; i++)
                {
                    VRM10SpringBoneCollider col = i < existingCols.Length
                        ? existingCols[i]
                        : go.AddComponent<VRM10SpringBoneCollider>();
                    col.ColliderType = types[i];
                    col.Offset = offsets[i];
                    col.Tail = tails[i];
                    col.Radius = radii[i];
                    if (!grp.Colliders.Contains(col)) grp.Colliders.Add(col);
                }

                if (!vrmInstance.SpringBone.ColliderGroups.Contains(grp)) vrmInstance.SpringBone.ColliderGroups.Add(grp);
                return grp;
            }

            VRM10SpringBoneColliderGroup deskGrp = CreateStageCollider(
                "MiyukiDeskSurfaceCollider", "CG_StageDeskSurface",
                VRM10SpringBoneColliderTypes.Sphere, 0.16f, new Vector3(0f, 12f, 0f), Vector3.zero, out _deskSpringColliderTransform);
            VRM10SpringBoneColliderGroup deskPlaneGrp = CreateStageCollider(
                "MiyukiDeskTopPlaneCollider", "CG_StageDeskTopPlane",
                VRM10SpringBoneColliderTypes.Plane, 0.0f, new Vector3(0f, -10f, 0f), Vector3.up, out _deskTopPlaneColliderTransform);
            VRM10SpringBoneColliderGroup chairGrp = CreateStageCollider(
                "MiyukiChairBackCollider", "CG_StageChairBack",
                VRM10SpringBoneColliderTypes.Sphere, 0.16f, new Vector3(0f, 12f, 0f), Vector3.zero, out _chairBackSpringColliderTransform);

            // Multi-sphere capsule collider chains along Chest, UpperChest, Shoulders, UpperArm, LowerArm, Hand
            var bodyHairGroups = new List<VRM10SpringBoneColliderGroup>(10);
            void AddBodyChain(VRM10SpringBoneColliderGroup g) { if (g != null) bodyHairGroups.Add(g); }

            AddBodyChain(CreateBoneColliderChain(
                _chestBone, "MiyukiChestSpringColliders", "CG_BodyChestChain",
                new[] { new Vector3(0f, 0.08f, -0.018f), new Vector3(-0.048f, 0.08f, -0.012f) },
                new[] { new Vector3(0f, -0.08f, -0.022f), new Vector3(0.048f, 0.08f, -0.012f) },
                new[] { 0.092f, 0.078f },
                new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule }));

            AddBodyChain(CreateBoneColliderChain(
                _upperChestBone, "MiyukiUpperChestSpringColliders", "CG_BodyUpperChestChain",
                new[] { new Vector3(-0.055f, 0.025f, -0.015f), new Vector3(0f, 0.01f, -0.024f) },
                new[] { new Vector3(0.055f, 0.025f, -0.015f), Vector3.zero },
                new[] { 0.076f, 0.084f },
                new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));

            AddBodyChain(CreateBoneColliderChain(
                _leftShoulderBone, "MiyukiLeftShoulderSpringColliders", "CG_BodyLeftShoulder",
                new[] { new Vector3(0.015f, 0.005f, -0.005f) },
                new[] { Vector3.zero },
                new[] { 0.056f },
                new[] { VRM10SpringBoneColliderTypes.Sphere }));

            AddBodyChain(CreateBoneColliderChain(
                _rightShoulderBone, "MiyukiRightShoulderSpringColliders", "CG_BodyRightShoulder",
                new[] { new Vector3(-0.015f, 0.005f, -0.005f) },
                new[] { Vector3.zero },
                new[] { 0.056f },
                new[] { VRM10SpringBoneColliderTypes.Sphere }));

            if (_leftUpperArmBone != null && _leftLowerArmBone != null)
            {
                Vector3 tailL = _leftUpperArmBone.InverseTransformPoint(_leftLowerArmBone.position);
                AddBodyChain(CreateBoneColliderChain(
                    _leftUpperArmBone, "MiyukiLeftUpperArmSpringColliders", "CG_BodyLeftUpperArm",
                    new[] { Vector3.zero, tailL * 0.5f },
                    new[] { tailL, Vector3.zero },
                    new[] { 0.060f, 0.062f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (_rightUpperArmBone != null && _rightLowerArmBone != null)
            {
                Vector3 tailR = _rightUpperArmBone.InverseTransformPoint(_rightLowerArmBone.position);
                AddBodyChain(CreateBoneColliderChain(
                    _rightUpperArmBone, "MiyukiRightUpperArmSpringColliders", "CG_BodyRightUpperArm",
                    new[] { Vector3.zero, tailR * 0.5f },
                    new[] { tailR, Vector3.zero },
                    new[] { 0.060f, 0.062f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (_leftLowerArmBone != null && _leftHandBone != null)
            {
                Vector3 tailLoL = _leftLowerArmBone.InverseTransformPoint(_leftHandBone.position);
                AddBodyChain(CreateBoneColliderChain(
                    _leftLowerArmBone, "MiyukiLeftLowerArmSpringColliders", "CG_BodyLeftLowerArm",
                    new[] { Vector3.zero, tailLoL * 0.80f },
                    new[] { tailLoL, Vector3.zero },
                    new[] { 0.056f, 0.058f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (_rightLowerArmBone != null && _rightHandBone != null)
            {
                Vector3 tailLoR = _rightLowerArmBone.InverseTransformPoint(_rightHandBone.position);
                AddBodyChain(CreateBoneColliderChain(
                    _rightLowerArmBone, "MiyukiRightLowerArmSpringColliders", "CG_BodyRightLowerArm",
                    new[] { Vector3.zero, tailLoR * 0.80f },
                    new[] { tailLoR, Vector3.zero },
                    new[] { 0.056f, 0.058f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            AddBodyChain(CreateBoneColliderChain(
                _leftHandBone, "MiyukiLeftHandSpringColliders", "CG_BodyLeftHand",
                new[] { new Vector3(0f, 0.045f, 0f) },
                new[] { new Vector3(0f, 0.09f, 0f) },
                new[] { 0.044f },
                new[] { VRM10SpringBoneColliderTypes.Capsule }));

            AddBodyChain(CreateBoneColliderChain(
                _rightHandBone, "MiyukiRightHandSpringColliders", "CG_BodyRightHand",
                new[] { new Vector3(0f, 0.045f, 0f) },
                new[] { new Vector3(0f, 0.09f, 0f) },
                new[] { 0.044f },
                new[] { VRM10SpringBoneColliderTypes.Capsule }));

            foreach (Vrm10InstanceSpringBone.Spring spring in vrmInstance.SpringBone.Springs)
            {
                if (spring?.ColliderGroups == null) continue;
                string sName = spring.Name ?? string.Empty;
                bool hasCordJoint = false;
                if (spring.Joints != null)
                {
                    for (int j = 0; j < spring.Joints.Count; j++)
                    {
                        var jnt = spring.Joints[j];
                        if (jnt != null && jnt.name.IndexOf("J_Sec_Cord", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            hasCordJoint = true;
                            break;
                        }
                    }
                }

                bool isHairOrCord =
                    hasCordJoint ||
                    sName.IndexOf("HairSide", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairWisp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairBack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairBang", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("GoldCord", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("Cord", StringComparison.OrdinalIgnoreCase) >= 0;

                if (isHairOrCord)
                {
                    for (int g = 0; g < bodyHairGroups.Count; g++)
                    {
                        if (!spring.ColliderGroups.Contains(bodyHairGroups[g]))
                        {
                            spring.ColliderGroups.Add(bodyHairGroups[g]);
                        }
                    }
                    if (!spring.ColliderGroups.Contains(deskPlaneGrp)) spring.ColliderGroups.Add(deskPlaneGrp);
                }

                if (sName.IndexOf("Skirt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("Tie", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairBack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairSide", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    hasCordJoint)
                {
                    if (!spring.ColliderGroups.Contains(deskGrp)) spring.ColliderGroups.Add(deskGrp);
                    if (!spring.ColliderGroups.Contains(chairGrp)) spring.ColliderGroups.Add(chairGrp);
                }
            }
        }

        private void StepSeatedStageColliders()
        {
            Transform rootTf = AvatarRoot.transform;
            if (_deskSpringColliderTransform != null)
            {
                _deskSpringColliderTransform.position = isSeatedMode
                    ? rootTf.TransformPoint(new Vector3(0f, 0.65f, 0.34f))
                    : rootTf.position + new Vector3(0f, 12f, 0f);
            }
            if (_deskTopPlaneColliderTransform != null)
            {
                _deskTopPlaneColliderTransform.position = isSeatedMode
                    ? rootTf.TransformPoint(new Vector3(0f, 0.715f, 0.36f))
                    : rootTf.position + new Vector3(0f, -10f, 0f);
                _deskTopPlaneColliderTransform.rotation = Quaternion.identity;
            }
            if (_chairBackSpringColliderTransform != null)
            {
                _chairBackSpringColliderTransform.position = isSeatedMode
                    ? rootTf.TransformPoint(new Vector3(0f, 0.74f, -0.24f))
                    : rootTf.position + new Vector3(0f, 12f, 0f);
            }
        }

        /// <summary>
        /// Deterministically settles VRM10 SpringBone hair, wisps, back-hair, and gold cords
        /// against all sphere/capsule/plane colliders when capturing EditMode previews.
        /// </summary>
        public void SettleSpringBonesForEditModePreview(int steps = 48, float dt = 1f / 60f)
        {
            if (Application.isPlaying || vrmInstance == null || vrmInstance.SpringBone == null) return;

            for (int i = 0; i < _springBoneInitPoses.Count; i++)
            {
                var item = _springBoneInitPoses[i];
                if (item.bone != null) item.bone.localRotation = item.localRotation;
            }
            StepSeatedStageColliders();

            var springs = vrmInstance.SpringBone.Springs;
            if (springs == null || springs.Count == 0) return;

            int chainCount = springs.Count;
            var prevTips = new List<Vector3[]>(chainCount);
            var curTips = new List<Vector3[]>(chainCount);
            var boneLens = new List<float[]>(chainCount);
            var initLocalDirs = new List<Vector3[]>(chainCount);

            for (int s = 0; s < chainCount; s++)
            {
                var sp = springs[s];
                int n = sp?.Joints != null ? sp.Joints.Count : 0;
                if (n < 2)
                {
                    prevTips.Add(null);
                    curTips.Add(null);
                    boneLens.Add(null);
                    initLocalDirs.Add(null);
                    continue;
                }

                var pt = new Vector3[n - 1];
                var ct = new Vector3[n - 1];
                var bl = new float[n - 1];
                var ld = new Vector3[n - 1];
                for (int j = 0; j < n - 1; j++)
                {
                    Transform cur = sp.Joints[j]?.transform;
                    Transform nxt = sp.Joints[j + 1]?.transform;
                    if (cur != null && nxt != null)
                    {
                        pt[j] = nxt.position;
                        ct[j] = nxt.position;
                        bl[j] = Mathf.Max(0.01f, Vector3.Distance(cur.position, nxt.position));
                        ld[j] = cur.InverseTransformPoint(nxt.position).normalized;
                    }
                }
                prevTips.Add(pt);
                curTips.Add(ct);
                boneLens.Add(bl);
                initLocalDirs.Add(ld);
            }

            for (int step = 0; step < steps; step++)
            {
                for (int s = 0; s < chainCount; s++)
                {
                    var sp = springs[s];
                    if (sp?.Joints == null || prevTips[s] == null) continue;
                    int n = sp.Joints.Count;
                    for (int j = 0; j < n - 1; j++)
                    {
                        var joint = sp.Joints[j];
                        Transform cur = joint?.transform;
                        Transform nxt = sp.Joints[j + 1]?.transform;
                        if (cur == null || nxt == null) continue;

                        float len = boneLens[s][j];
                        Vector3 head = cur.position;
                        Vector3 oldTip = curTips[s][j];
                        Vector3 vel = Vector3.ClampMagnitude((oldTip - prevTips[s][j]) * (1f - Mathf.Clamp01(joint.m_dragForce)), 0.008f);

                        Quaternion parentWorld = cur.parent != null ? cur.parent.rotation : Quaternion.identity;
                        Quaternion initLocal = _springBoneInitRotByTransform.TryGetValue(cur, out Quaternion ir) ? ir : cur.localRotation;
                        Vector3 restDir = (parentWorld * initLocal) * initLocalDirs[s][j];
                        Vector3 stiffnessForce = restDir * (joint.m_stiffnessForce * dt);
                        Vector3 gravity = joint.m_gravityDir.normalized * (joint.m_gravityPower * dt);

                        Vector3 nextTip = oldTip + vel + (stiffnessForce + gravity);
                        nextTip = head + (nextTip - head).normalized * len;

                        if (sp.ColliderGroups != null)
                        {
                            float jRad = joint.m_jointRadius;
                            for (int g = 0; g < sp.ColliderGroups.Count; g++)
                            {
                                var grp = sp.ColliderGroups[g];
                                if (grp?.Colliders == null) continue;
                                for (int c = 0; c < grp.Colliders.Count; c++)
                                {
                                    var col = grp.Colliders[c];
                                    if (col == null) continue;
                                    nextTip = ResolveColliderConstraint(col, nextTip, jRad);
                                }
                            }
                        }

                        nextTip = head + (nextTip - head).normalized * len;
                        prevTips[s][j] = oldTip;
                        curTips[s][j] = nextTip;

                        Vector3 curAim = (nxt.position - head).normalized;
                        Vector3 wantAim = (nextTip - head).normalized;
                        if (curAim.sqrMagnitude > 1e-6f && wantAim.sqrMagnitude > 1e-6f)
                        {
                            cur.rotation = Quaternion.FromToRotation(curAim, wantAim) * cur.rotation;
                        }
                    }
                }
            }
        }

        private static Vector3 ResolveColliderConstraint(VRM10SpringBoneCollider col, Vector3 pos, float jointRadius)
        {
            Transform tf = col.transform;
            if (col.ColliderType == VRM10SpringBoneColliderTypes.Sphere)
            {
                Vector3 center = tf.TransformPoint(col.Offset);
                float minDist = col.Radius + jointRadius;
                Vector3 diff = pos - center;
                float d = diff.magnitude;
                if (d < minDist)
                {
                    Vector3 n = d > 1e-5f ? (diff / d) : Vector3.up;
                    pos = center + n * minDist;
                }
            }
            else if (col.ColliderType == VRM10SpringBoneColliderTypes.Capsule)
            {
                Vector3 a = tf.TransformPoint(col.Offset);
                Vector3 b = tf.TransformPoint(col.Tail);
                Vector3 ab = b - a;
                float abLenSq = ab.sqrMagnitude;
                float t = abLenSq > 1e-6f ? Mathf.Clamp01(Vector3.Dot(pos - a, ab) / abLenSq) : 0f;
                Vector3 closest = a + ab * t;
                float minDist = col.Radius + jointRadius;
                Vector3 diff = pos - closest;
                float d = diff.magnitude;
                if (d < minDist)
                {
                    Vector3 n = d > 1e-5f ? (diff / d) : Vector3.up;
                    pos = closest + n * minDist;
                }
            }
            else if (col.ColliderType == VRM10SpringBoneColliderTypes.Plane)
            {
                Vector3 origin = tf.TransformPoint(col.Offset);
                Vector3 normal = tf.TransformDirection(col.Normal).normalized;
                float signedDist = Vector3.Dot(pos - origin, normal);
                if (signedDist < jointRadius)
                {
                    pos += normal * (jointRadius - signedDist);
                }
            }
            return pos;
        }

        private void EnsureTouchSpringColliderReconstructedIfReady()
        {
            if (!_touchColliderPendingReconstruct || !IsVrmRuntimeReady()) return;
            _touchColliderPendingReconstruct = false;
            try
            {
                vrmInstance.Runtime?.SpringBone?.ReconstructSpringBone();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiUnityBridge] SpringBone touch collider reconstruct warning: {ex.Message}");
            }
        }

        private void StepTouchSpringColliderPosition(float dt)
        {
            if (_touchSpringColliderTransform == null) return;
            if (!_touchColliderActive && !_touchSpringColliderTransform.gameObject.activeInHierarchy) return;

            float speedAlpha = _touchColliderActive ? 1f - Mathf.Exp(-24f * Mathf.Clamp(dt, 0f, 0.1f)) : 1f;
            _touchColliderCurrentWorldPos = Vector3.Lerp(_touchColliderCurrentWorldPos, _touchColliderGoalWorldPos, speedAlpha);
            _touchSpringColliderTransform.position = _touchColliderCurrentWorldPos;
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
                        Shader.SetGlobalFloat(ShaderIdOverlaySsaaActive, 0f);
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

            if (Application.isPlaying && _hasLightsInitialized)
            {
                ApplyEnvironmentPreset(currentEnvironmentPreset, immediate: true);
                if (environmentDirector != null && !overlay && !isArPassthrough &&
                    string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
                {
                    environmentDirector.ApplyImmediate();
                }
            }
            UpdateContactShadowsPublic();
        }

        public void UpdateContactShadowsPublic()
        {
            if (contactShadow == null) return;
            Transform rootTf = AvatarRoot != null ? AvatarRoot.transform : transform;
            bool isOverlayOrAr = _isOverlayMode || isArPassthrough;
            bool isDancing = danceController != null && danceController.IsDanceActive;
            contactShadow.UpdateContactShadows(
                rootTf,
                _leftFootBone,
                _rightFootBone,
                _leftToesBone,
                _rightToesBone,
                isOverlayOrAr,
                isSeatedMode && !isDancing,
                _restFootMinLocalY);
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

                Shader.SetGlobalTexture(ShaderIdOverlaySsaaTex, _overlaySsaaHdrRt);
                Shader.SetGlobalVector(ShaderIdOverlaySsaaTexelSize, new Vector4(1f / 920f, 1f / 1280f, 920f, 1280f));
                Shader.SetGlobalFloat(ShaderIdOverlaySsaaActive, 1f);
            }
            finally
            {
                _isRenderingOverlaySsaa = false;
            }
        }

        private void ReleaseOverlaySsaaResources()
        {
            Shader.SetGlobalFloat(ShaderIdOverlaySsaaActive, 0f);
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

        private bool IsVrmRuntimeReady()
        {
            return Application.isPlaying && vrmInstance != null && vrmInstance.Vrm != null &&
                   vrmInstance.enabled && vrmInstance.Runtime != null && vrmInstance.Runtime.Expression != null;
        }

        /// <summary>
        /// Applies crisp anime MToon10 outlines, cel-step tuning, and subtle rim fresnel across
        /// all MToon10 materials on the given avatar root without breaking alpha-blended cards.
        /// </summary>
        public static void ApplyAnimeMToonPolish(GameObject targetRoot)
        {
            if (targetRoot == null) return;

            Texture2D faceSdfMap = Resources.Load<Texture2D>("Textures/MiyukiFaceSdfMap");
            Shader aaaFaceShader = Shader.Find("JoyfulPascal/AAAAnimeFace");
            Shader aaaHairShader = Shader.Find("JoyfulPascal/AAAAnimeHair");
            Shader bangsShader = Shader.Find("JoyfulPascal/MToon10Bangs");
            Shader browShader = Shader.Find("JoyfulPascal/MToon10BrowThroughBangs");
            Shader aaaEyeShader = Shader.Find("JoyfulPascal/AAAAnimeEye");
            Shader aaaEyeHighlightShader = Shader.Find("JoyfulPascal/AAAAnimeEyeHighlight");
            Shader aaaMouthShader = Shader.Find("JoyfulPascal/AAAAnimeMouth");
            Shader aaaSheerShader = Shader.Find("JoyfulPascal/AAAAnimeSheer");
            Shader aaaToonShader = Shader.Find("JoyfulPascal/AAAAnimeToon");
            Shader glassLensShader = Shader.Find("JoyfulPascal/MiyukiGlassLens");

            Renderer[] renderers = targetRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null) continue;
                rend.receiveShadows = false;

                if (rend is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    MiyukiOutlineNormalUtility.EnsureTangentSpaceSmoothNormals(smr.sharedMesh);
                }
                else if (rend is MeshRenderer)
                {
                    MeshFilter mf = rend.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                    {
                        MiyukiOutlineNormalUtility.EnsureTangentSpaceSmoothNormals(mf.sharedMesh);
                    }
                }

                Material[] mats = Application.isPlaying ? rend.materials : rend.sharedMaterials;
                if (mats == null) continue;

                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null || mat.shader == null) continue;
                    string sName = mat.shader.name ?? string.Empty;
                    bool isMToonOrAaa =
                        sName.IndexOf("MToon10", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        sName.StartsWith("JoyfulPascal/AAAAnime", StringComparison.OrdinalIgnoreCase) ||
                        sName.Equals("JoyfulPascal/MiyukiGlassLens", StringComparison.OrdinalIgnoreCase);
                    if (!isMToonOrAaa) continue;

                    bool matChanged = false;
                    string mName = (mat.name ?? string.Empty).ToLowerInvariant();
                    int alphaMode = mat.HasProperty("_AlphaMode") ? mat.GetInt("_AlphaMode") : 0;

                    if (mat.HasProperty("_ReceiveShadowRate") && !Mathf.Approximately(mat.GetFloat("_ReceiveShadowRate"), 0f))
                    {
                        mat.SetFloat("_ReceiveShadowRate", 0f);
                        matChanged = true;
                    }
                    if (mat.HasProperty("_GiEqualization") && !Mathf.Approximately(mat.GetFloat("_GiEqualization"), 0.38f))
                    {
                        mat.SetFloat("_GiEqualization", 0.38f);
                        matChanged = true;
                    }

                    bool isBangs = mName.Contains("hair_bangs");
                    bool isBrowLash = mName.Contains("brow_lash") || mName.Contains("eyelash") || (mName.Contains("brow") && mName.Contains("lash"));
                    bool isEyeHighlight = mName.Contains("eye_highlight") || mName.Contains("eyehighlight");
                    bool isMouth = mName.Contains("mouth");
                    bool isGlassesLens = mName.Contains("glasses_lens");
                    bool isCrystalRibbon = mName.Contains("crystal_ribbon");
                    bool isSheer = mName.Contains("sheer") || isCrystalRibbon;
                    bool isFaceEye = !isBrowLash && !isEyeHighlight && (mName.Contains("face_eye") || (mName.Contains("eye") && !mName.Contains("lash")));
                    bool isFace = !isFaceEye && !isBrowLash && !isEyeHighlight && !mName.Contains("blush") && mName.Contains("face");
                    bool isHairpin = mName.Contains("hairpin");
                    bool isHair = !isBangs && !isHairpin && mName.Contains("hair");
                    bool isBlush = mName.Contains("blush");
                    bool isNails = mName.Contains("nails");
                    bool isEmissiveCrystal = mName.Contains("crystal_brooch") || mName.Contains("headphones_emblem");
                    bool isGlassesFrame = mName.Contains("glasses_frame");
                    bool isHeadphonesBody = mName.Contains("headphones_body");
                    bool isCozyKnit = mName.Contains("outfit_cozy_knit");
                    bool isCrystalIdol = mName.Contains("outfit_crystal_idol");
                    bool isDressShirt = mName.Contains("outfit_dress_shirt");
                    bool isBoots = mName.Contains("boot") || mName.Contains("shoe");
                    bool isUniform = !isDressShirt && (mName.Contains("uniform") || mName.Contains("skirt"));
                    bool isMetal = mName.Contains("crest") || mName.Contains("tassel") || mName.Contains("metal") || isHairpin || isEmissiveCrystal || isGlassesFrame;
                    bool isSkin = !isFace && !isNails && (mName.Contains("skin") || mName.Contains("body"));

                    if (isBangs)
                    {
                        if (bangsShader != null && mat.shader != bangsShader)
                        {
                            mat.shader = bangsShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry + 1)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry + 1;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_BumpScale"))
                        {
                            float targetHairBump = mat.GetTexture("_BumpMap") != null ? 0.68f : 0f;
                            if (!Mathf.Approximately(mat.GetFloat("_BumpScale"), targetHairBump))
                            {
                                mat.SetFloat("_BumpScale", targetHairBump);
                                matChanged = true;
                            }
                        }
                        matChanged |= ConfigureMaterialOutlineAndRim(mat, 0.0024f, new Color(0.02f, 0.03f, 0.09f, 1f), new Color(0.24f, 0.44f, 0.76f, 1f), 4.4f, 0.026f);
                    }
                    else if (isBrowLash)
                    {
                        if (browShader != null && mat.shader != browShader)
                        {
                            mat.shader = browShader;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_AlphaMode") && mat.GetInt("_AlphaMode") != 2)
                        {
                            mat.SetInt("_AlphaMode", 2);
                            matChanged = true;
                        }
                        if (!mat.IsKeywordEnabled("_ALPHABLEND_ON"))
                        {
                            mat.EnableKeyword("_ALPHABLEND_ON");
                            matChanged = true;
                        }
                        if (mat.IsKeywordEnabled("_ALPHATEST_ON"))
                        {
                            mat.DisableKeyword("_ALPHATEST_ON");
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Transparent + 2)
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent + 2;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isEyeHighlight)
                    {
                        if (aaaEyeHighlightShader != null && mat.shader != aaaEyeHighlightShader)
                        {
                            mat.shader = aaaEyeHighlightShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Transparent + 3)
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent + 3;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isMouth)
                    {
                        if (aaaMouthShader != null && mat.shader != aaaMouthShader)
                        {
                            mat.shader = aaaMouthShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isGlassesLens)
                    {
                        if (glassLensShader != null && mat.shader != glassLensShader)
                        {
                            mat.shader = glassLensShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Transparent + 4)
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent + 4;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isSheer)
                    {
                        if (aaaSheerShader != null && mat.shader != aaaSheerShader)
                        {
                            mat.shader = aaaSheerShader;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_Cutoff") && !Mathf.Approximately(mat.GetFloat("_Cutoff"), 0.04f))
                        {
                            mat.SetFloat("_Cutoff", 0.04f);
                            matChanged = true;
                        }
                        if (mat.HasProperty("_Color"))
                        {
                            Color curCol = mat.GetColor("_Color");
                            Color targetCol = isCrystalRibbon
                                ? new Color(0.62f, 0.90f, 1.00f, 0.24f)
                                : new Color(curCol.r, curCol.g, curCol.b, 0.80f);
                            if (curCol != targetCol)
                            {
                                mat.SetColor("_Color", targetCol);
                                matChanged = true;
                            }
                        }
                        if (isCrystalRibbon && mat.HasProperty("_ShadeColor"))
                        {
                            Color targetShade = new Color(0.40f, 0.68f, 0.96f, 0.24f);
                            if (mat.GetColor("_ShadeColor") != targetShade)
                            {
                                mat.SetColor("_ShadeColor", targetShade);
                                matChanged = true;
                            }
                        }
                        if (mat.renderQueue != (int)RenderQueue.Transparent)
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isFaceEye)
                    {
                        if (aaaEyeShader != null && mat.shader != aaaEyeShader)
                        {
                            mat.shader = aaaEyeShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isFace)
                    {
                        if (aaaFaceShader != null && mat.shader != aaaFaceShader)
                        {
                            mat.shader = aaaFaceShader;
                            matChanged = true;
                        }
                        if (faceSdfMap != null && mat.HasProperty("_FaceSdfMap") && mat.GetTexture("_FaceSdfMap") != faceSdfMap)
                        {
                            mat.SetTexture("_FaceSdfMap", faceSdfMap);
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
                            matChanged = true;
                        }
                        matChanged |= ConfigureMaterialOutlineAndRim(mat, 0.0036f, new Color(0.25f, 0.12f, 0.11f, 1f), new Color(0.14f, 0.24f, 0.32f, 1f), 5.0f, 0.025f);
                    }
                    else if (isHair)
                    {
                        if (aaaHairShader != null && mat.shader != aaaHairShader)
                        {
                            mat.shader = aaaHairShader;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_Cull") && mat.GetInt("_Cull") != 0)
                        {
                            mat.SetInt("_Cull", 0);
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_BumpScale"))
                        {
                            float targetHairBump = mat.GetTexture("_BumpMap") != null ? 0.68f : 0f;
                            if (!Mathf.Approximately(mat.GetFloat("_BumpScale"), targetHairBump))
                            {
                                mat.SetFloat("_BumpScale", targetHairBump);
                                matChanged = true;
                            }
                        }
                        matChanged |= ConfigureMaterialOutlineAndRim(mat, 0.0024f, new Color(0.02f, 0.03f, 0.09f, 1f), new Color(0.24f, 0.44f, 0.76f, 1f), 4.4f, 0.026f);
                    }
                    else if (isBlush || alphaMode == 2)
                    {
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else
                    {
                        if (aaaToonShader != null && mat.shader != aaaToonShader)
                        {
                            mat.shader = aaaToonShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_Cull"))
                        {
                            int targetCull = (isMetal || isHeadphonesBody || isCozyKnit || isCrystalIdol || isDressShirt || isUniform || isBoots) ? 0 : 2;
                            if (mat.GetInt("_Cull") != targetCull)
                            {
                                mat.SetInt("_Cull", targetCull);
                                matChanged = true;
                            }
                        }
                        if (mat.HasProperty("_BumpScale"))
                        {
                            bool hasBump = mat.GetTexture("_BumpMap") != null;
                            float targetBump = !hasBump ? 0f
                                : (isSkin ? 0f
                                : (isCozyKnit ? 0.40f
                                : ((isMetal || isHeadphonesBody || isGlassesFrame) ? 0.58f
                                : (isBoots ? 0.42f
                                : (isUniform ? 0.26f
                                : (isDressShirt ? 0.24f
                                : (isCrystalIdol ? 0.38f : 0.35f)))))));
                            if (!Mathf.Approximately(mat.GetFloat("_BumpScale"), targetBump))
                            {
                                mat.SetFloat("_BumpScale", targetBump);
                                matChanged = true;
                            }
                        }
                        if (mat.HasProperty("_SpecMaskMap") && mat.HasProperty("_SpecMaskStrength"))
                        {
                            Texture specMaskTex = mat.GetTexture("_SpecMaskMap");
                            if (specMaskTex == null)
                            {
                                string cleanKey = mName.Replace(" (instance)", string.Empty).Replace(".", "_").Trim();
                                specMaskTex = Resources.Load<Texture2D>("Textures/SpecMasks/" + cleanKey + "_specmask");
                                if (specMaskTex != null)
                                {
                                    mat.SetTexture("_SpecMaskMap", specMaskTex);
                                    matChanged = true;
                                }
                            }
                            float targetSpecMaskStrength = specMaskTex != null ? 0.85f : 0f;
                            if (!Mathf.Approximately(mat.GetFloat("_SpecMaskStrength"), targetSpecMaskStrength))
                            {
                                mat.SetFloat("_SpecMaskStrength", targetSpecMaskStrength);
                                matChanged = true;
                            }
                        }
                        if (mat.HasProperty("_EmissionColor"))
                        {
                            Color targetEmissive = isEmissiveCrystal ? new Color(0.28f, 0.88f, 1.0f, 1f) : Color.black;
                            if (mat.GetColor("_EmissionColor") != targetEmissive)
                            {
                                mat.SetColor("_EmissionColor", targetEmissive);
                                matChanged = true;
                            }
                        }
                        if (mat.HasProperty("_ClearCoatStrength"))
                        {
                            bool hasSpecMask = mat.HasProperty("_SpecMaskMap") && mat.GetTexture("_SpecMaskMap") != null;
                            float coat = isNails ? 0.85f : (isHeadphonesBody ? 0.54f : (isCrystalIdol ? (hasSpecMask ? 0f : 0.24f) : 0f));
                            if (!Mathf.Approximately(mat.GetFloat("_ClearCoatStrength"), coat))
                            {
                                mat.SetFloat("_ClearCoatStrength", coat);
                                matChanged = true;
                            }
                        }
                        if (mat.HasProperty("_MetallicSpecStrength"))
                        {
                            bool hasSpecMask = mat.HasProperty("_SpecMaskMap") && mat.GetTexture("_SpecMaskMap") != null;
                            float metalSpec = isMetal ? 0.86f : (isHeadphonesBody ? 0.28f : (isCrystalIdol ? (hasSpecMask ? 0f : 0.28f) : 0f));
                            if (!Mathf.Approximately(mat.GetFloat("_MetallicSpecStrength"), metalSpec))
                            {
                                mat.SetFloat("_MetallicSpecStrength", metalSpec);
                                matChanged = true;
                            }
                        }

                        float width = isNails ? 0.00035f
                            : (isGlassesFrame ? 0.00045f
                            : ((isHairpin || mName.Contains("crest")) ? 0.00050f
                            : (isHeadphonesBody ? 0.00075f
                            : (isBoots ? 0.0010f
                            : (isMetal ? 0.0012f
                            : (isSkin ? 0.0019f : 0.0019f))))));
                        Color outCol = isNails
                            ? new Color(0.30f, 0.14f, 0.14f, 1f)
                            : (isEmissiveCrystal || isCrystalIdol || isHairpin
                                ? new Color(0.06f, 0.16f, 0.34f, 1f)
                                : (isBoots
                                    ? new Color(0.04f, 0.05f, 0.09f, 1f)
                                    : (isHeadphonesBody || isGlassesFrame
                                        ? new Color(0.14f, 0.20f, 0.30f, 1f)
                                        : (isCozyKnit
                                            ? new Color(0.22f, 0.20f, 0.18f, 1f)
                                            : (isMetal
                                                ? new Color(0.14f, 0.12f, 0.08f, 1f)
                                                : (isSkin ? new Color(0.25f, 0.12f, 0.11f, 1f) : new Color(0.06f, 0.17f, 0.18f, 1f)))))));
                        Color rimCol = isSkin
                            ? new Color(0.14f, 0.24f, 0.32f, 1f)
                            : ((isCrystalIdol || isEmissiveCrystal || isHairpin)
                                ? new Color(0.35f, 0.82f, 1.0f, 1f)
                                : (isBoots
                                    ? new Color(0.24f, 0.34f, 0.50f, 1f)
                                    : (isHeadphonesBody || isGlassesFrame
                                        ? new Color(0.32f, 0.56f, 0.78f, 1f)
                                        : (isCozyKnit
                                            ? new Color(0.28f, 0.34f, 0.30f, 1f)
                                            : (isMetal ? new Color(0.38f, 0.34f, 0.22f, 1f) : new Color(0.16f, 0.36f, 0.34f, 1f))))));
                        if (isNails)
                        {
                            matChanged |= DisableMaterialOutline(mat);
                        }
                        else
                        {
                            matChanged |= ConfigureMaterialOutlineAndRim(mat, width, outCol, rimCol, 4.6f, 0.025f);
                        }
                    }

#if UNITY_EDITOR
                    if (matChanged && !Application.isPlaying)
                    {
                        UnityEditor.EditorUtility.SetDirty(mat);
                    }
#endif
                }
            }
        }

        private static bool DisableMaterialOutline(Material mat)
        {
            bool changed = false;
            if (mat.HasProperty("_OutlineWidthMode") && mat.GetInt("_OutlineWidthMode") != 0)
            {
                mat.SetInt("_OutlineWidthMode", 0);
                changed = true;
            }
            if (mat.HasProperty("_OutlineWidth") && !Mathf.Approximately(mat.GetFloat("_OutlineWidth"), 0f))
            {
                mat.SetFloat("_OutlineWidth", 0f);
                changed = true;
            }
            if (mat.IsKeywordEnabled("_MTOON_OUTLINE_WORLD")) { mat.DisableKeyword("_MTOON_OUTLINE_WORLD"); changed = true; }
            if (mat.IsKeywordEnabled("_MTOON_OUTLINE_SCREEN")) { mat.DisableKeyword("_MTOON_OUTLINE_SCREEN"); changed = true; }
            return changed;
        }

        private static bool ConfigureMaterialOutlineAndRim(
            Material mat,
            float targetWidth,
            Color targetOutline,
            Color rimColor,
            float rimPower,
            float rimLift)
        {
            bool changed = false;
            if (mat.HasProperty("_OutlineWidthMode") && mat.GetInt("_OutlineWidthMode") != 1)
            {
                mat.SetInt("_OutlineWidthMode", 1);
                changed = true;
            }
            if (mat.shader != null && mat.shader.name.IndexOf("MToon10", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (!mat.IsKeywordEnabled("_MTOON_OUTLINE_WORLD")) { mat.EnableKeyword("_MTOON_OUTLINE_WORLD"); changed = true; }
                if (mat.IsKeywordEnabled("_MTOON_OUTLINE_SCREEN")) { mat.DisableKeyword("_MTOON_OUTLINE_SCREEN"); changed = true; }
            }
            else if (mat.shader != null && mat.shader.name.StartsWith("JoyfulPascal/AAAAnime", StringComparison.OrdinalIgnoreCase))
            {
                string[] stale = { "_MTOON_OUTLINE_WORLD", "_MTOON_OUTLINE_SCREEN", "_ALPHATEST_ON", "_ALPHABLEND_ON", "_NORMALMAP", "_MTOON_EMISSIVEMAP", "_MTOON_RIMMAP", "_MTOON_PARAMETERMAP" };
                for (int k = 0; k < stale.Length; k++)
                {
                    if (mat.IsKeywordEnabled(stale[k])) { mat.DisableKeyword(stale[k]); changed = true; }
                }
            }
            if (mat.HasProperty("_OutlineWidth") && !Mathf.Approximately(mat.GetFloat("_OutlineWidth"), targetWidth))
            {
                mat.SetFloat("_OutlineWidth", targetWidth);
                changed = true;
            }
            if (mat.HasProperty("_OutlineColor") && mat.GetColor("_OutlineColor") != targetOutline)
            {
                mat.SetColor("_OutlineColor", targetOutline);
                changed = true;
            }
            if (mat.HasProperty("_ShadingToonyFactor") && mat.GetFloat("_ShadingToonyFactor") < 0.88f)
            {
                mat.SetFloat("_ShadingToonyFactor", 0.89f);
                changed = true;
            }
            if (mat.HasProperty("_RimColor") && mat.GetColor("_RimColor").maxColorComponent < 0.01f)
            {
                mat.SetColor("_RimColor", rimColor);
                if (mat.HasProperty("_RimFresnelPower")) mat.SetFloat("_RimFresnelPower", rimPower);
                if (mat.HasProperty("_RimLift")) mat.SetFloat("_RimLift", rimLift);
                changed = true;
            }
            return changed;
        }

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
    }
}

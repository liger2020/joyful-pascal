using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Miyuki.Core;
using UniGLTF;
using UniVRM10;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Scripting;

namespace JoyfulPascal.Mobile
{
    /// <summary>
    /// Lean Android Vulkan URP runtime host for Shiba Miyuki.
    /// Loads the locked shiba_miyuki.vrm directly from merged APK StreamingAssets
    /// (/assets/models/shiba_miyuki.vrm) without duplicating the 19 MB binary, applies
    /// the shared JoyfulPascal.Miyuki.Core AAA Anime / Semi-Realistic PBR shader pipeline,
    /// and updates head SDF vectors, expressions, lip-sync visemes, camera presets, AR
    /// passthrough lighting, and VRMA dances driven by MiyukiMobileBridge.
    /// </summary>
    [Preserve]
    [DisallowMultipleComponent]
    public sealed class MiyukiMobileBootstrap : MonoBehaviour
    {
        private static readonly int HeadForwardWsId = Shader.PropertyToID("_HeadForwardWS");
        private static readonly int HeadRightWsId = Shader.PropertyToID("_HeadRightWS");
        private static readonly int HeadUpWsId = Shader.PropertyToID("_HeadUpWS");
        private static readonly int RoomRealismBlendId = Shader.PropertyToID("_MiyukiRoomRealismBlend");
        private static readonly int RampTimeBlendId = Shader.PropertyToID("_MiyukiRampTimeBlend");

        private const string BundledVrmRelativePath = "models/shiba_miyuki.vrm";

        [Header("Scene Rig References (auto-created if null)")]
        [SerializeField] private Camera mainCamera;
        [SerializeField] private Light keyLight;
        [SerializeField] private Light fillLight;
        [SerializeField] private Light rimLight;
        [SerializeField] private GameObject stageRoot;
        [SerializeField] private Shader holoChalkUnlitShader;

        private Vrm10Instance _activeVrm;
        private Transform _avatarRoot;
        private Transform _headBone;
        private Transform _hipsBone;
        private float _hipsRestHeight = 0.85f;
        private Vector3 _hipsRestLocalPos;
        private Quaternion _headRestLocalRot = Quaternion.identity;

        private readonly Dictionary<HumanBodyBones, Transform> _humanoidBones = new Dictionary<HumanBodyBones, Transform>(64);
        private readonly Dictionary<HumanBodyBones, Quaternion> _restLocalRotations = new Dictionary<HumanBodyBones, Quaternion>(64);
        private readonly Dictionary<HumanBodyBones, Quaternion> _restWorldRotations = new Dictionary<HumanBodyBones, Quaternion>(64);
        private readonly Dictionary<HumanBodyBones, Quaternion> _vrmaRotBuffer = new Dictionary<HumanBodyBones, Quaternion>(64);
        private readonly Dictionary<string, float> _vrmaExprBuffer = new Dictionary<string, float>(16);

        private VrmaMotionClip _activeVrma;
        private bool _vrmaLoop = true;
        private float _vrmaTime;
        private float _vrmaSpeed = 1.0f;
        private string _vrmaDisplayName = string.Empty;

        private CancellationTokenSource _loadCts;
        private CancellationTokenSource _vrmaLoadCts;
        private MiyukiMobileBridge _bridge;
        private Volume _globalVolume;
        private Material _backdropMat;
        private GameObject _backdropDome;

        // Visual & state parameters driven by Kotlin host
        private string _emotion = "neutral";
        private string _activeViseme;
        private float _visemeWeight;
        private readonly SpeechArticulationDamper _speechDamper = new SpeechArticulationDamper();
        private float _speechArticulationExpiry;
        private bool _hasSpeechArticulation;
        private readonly LiveFabricStudioController _fabricStudio = new LiveFabricStudioController();
        private readonly ModularWardrobeLayerManager _modularLayers = new ModularWardrobeLayerManager();
        private readonly MiyukiHoloChalkBoardController _holoChalkBoard = new MiyukiHoloChalkBoardController();
        private readonly CpuMotionMatcher _mobileMotionMatcher = new CpuMotionMatcher();
        private bool _mobileArWalkActive;
        private Vector3 _mobileArWalkTarget;
        private float _mobileArWalkSpeed;
        private float _mobileArWalkBlend;
        private float _mobileArSurfaceHeightY;
        private Vector3 _mobileArSurfaceNormal = Vector3.up;
        private float _mobileArSurfaceConfidence01;
        private bool _isLivePoseActive;
        private float _livePoseExpiry;
        private float _livePoseSpeechDominance01;
        private Vector3 _livePoseHipsOffset;
        private bool _livePoseHasArkit52;
        private readonly Dictionary<HumanBodyBones, Quaternion> _livePoseRotBuffer = new Dictionary<HumanBodyBones, Quaternion>(56);
        private readonly Dictionary<string, float> _livePoseArkit52 = new Dictionary<string, float>(52, StringComparer.Ordinal);
        private readonly Dictionary<string, float> _livePoseBlendedArkit52 = new Dictionary<string, float>(52, StringComparer.Ordinal);
        private readonly Dictionary<string, float> _livePoseSynthVrm = new Dictionary<string, float>(16, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _livePoseLegacyExprs = new Dictionary<string, float>(10, StringComparer.OrdinalIgnoreCase);
        private SpeechArticulationFrame _lastScaledSpeechFrame;
        private static readonly Dictionary<string, string> MobileArkitCanonicalLookup = BuildMobileArkitLookup();
        private GameObject _holoChalkMobileAnchor;
        private float _holoChalkLookTimer;
        private bool _holoChalkOwnsLookAt;
        private bool _deskChairCollidersEnabled = true;
        private GameObject _mobileStageCollidersRoot;
        private VRM10SpringBoneColliderGroup _mobileDeskColliderGroup;
        private VRM10SpringBoneColliderGroup _mobileChairColliderGroup;
        private bool _isSpeaking;
        private bool _isListening;
        private bool _isThinking;
        private bool _poseFrozen;
        private bool _outlineEnabled = true;
        private bool _sleepSanctuaryActive;
        private float _sleepBreathRateHz;
        private float _sleepBreathPhaseRad;
        private bool _sleepWarmthActive;
        private Color _sleepWarmthTint = Color.white;

        [Serializable]
        private sealed class MobileSleepSanctuaryPayload
        {
            public bool active;
            public float breathRateHz;
            public float tintR = 1f;
            public float tintG = 1f;
            public float tintB = 1f;
            public bool warmthActive;
            public string stage = "Inactive";
        }
        private bool _arPassthrough;
        private string _environmentPreset = "Studio Dark";
        private string _workPeriod = "Auto";
        private string _performanceTier = "nominal";
        private string _roomStage = "Cozy Study Desk";

        public string ActivePerformanceTier => _performanceTier;
        private string _renderStyle = AvatarStyleProfileHelper.ModeAuto;
        private ResolvedAvatarRenderProfile _resolvedRenderProfile = ResolvedAvatarRenderProfile.AnimeToon;
        private string _activity = "SeatedIdle";
        private GameObject _mobileTeacupProp;
        private Material _mobileTeacupMat;
        private float _sipTeaBlend01;
        private bool _sipTeaArmsDirty;
        private string _gesture = "Idle";
        private float _gestureRemaining;
        private Vector2 _lookAtNorm = Vector2.zero;
        private bool _lookAtActive;
        private float _livelinessScale = 1.0f;
        private float _arLightLux = 0.5f;
        private Color _arLightTint = Color.white;

        // Camera framing
        private Vector3 _camTarget = new Vector3(0f, 1.24f, 0f);
        private float _camDistance = 1.65f;
        private float _camYaw = 0f;
        private float _camPitch = 6f;
        private bool _cinemaCameraActive;
        private Vector3 _cinemaCamPos = new Vector3(0f, 1.25f, 2.4f);
        private Vector3 _cinemaCamTarget = new Vector3(0f, 1.0f, 0f);
        private float _cinemaCamFov = 30f;
        private float _cinemaCamRollDeg;
        private float _savedCamFov = 28f;
        private bool _deskWindowActive;
        private int _deskWindowMode;
        private float _deskWindowDx;
        private float _deskWindowDy;
        private float _deskWindowDz = DeskWindow3DSolver.DefaultNominalDistanceMeters;
        private bool _deskWindowProjectionApplied;
        private bool _deskWindowSuspendedForSnapshot;
        private bool _hasSavedCinemaExposure;
        private bool _savedCinemaExpActive;
        private bool _savedCinemaExpOverride;
        private float _savedCinemaExpValue;
        private Vector2 _lastPointerPos;
        private bool _isDragging;
        private float _dragDistancePx;

        // Blink & breathing timers
        private float _blinkTimer = 2.8f;
        private float _blinkPhase;
        private bool _isBlinking;

        private static readonly ExpressionPreset[] EmotionPresets =
        {
            ExpressionPreset.happy,
            ExpressionPreset.angry,
            ExpressionPreset.sad,
            ExpressionPreset.relaxed,
            ExpressionPreset.surprised,
            ExpressionPreset.neutral
        };

        private static readonly ExpressionPreset[] VisemePresets =
        {
            ExpressionPreset.aa,
            ExpressionPreset.ih,
            ExpressionPreset.ou,
            ExpressionPreset.ee,
            ExpressionPreset.oh
        };

        private void Awake()
        {
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            _bridge = GetComponent<MiyukiMobileBridge>();
            _globalVolume = FindAnyObjectByType<Volume>();
            EnsureRigAndCamera();
            ApplyEnvironmentPreset(_environmentPreset);
            SetCameraPreset("upper");
        }

        private void Start()
        {
            EnsureSh3ProbeGrid();
            _bridge?.NotifyBridgeReady();
            _ = LoadBundledMiyukiAsync();
        }

        private void OnDestroy()
        {
            ClearDeskWindow3D();
            ClearCinemaCamera();
            CancelModelLoad();
            CancelVrmaLoad();
            DisposeActiveVrma();
            DisposeActiveVrm(clearModularLayers: true);
            _holoChalkBoard.Dispose();
            if (_holoChalkMobileAnchor != null)
            {
                Destroy(_holoChalkMobileAnchor);
                _holoChalkMobileAnchor = null;
            }
            _modularLayers.Dispose();
            _fabricStudio.Dispose();
            if (_mobileStageCollidersRoot != null)
            {
                Destroy(_mobileStageCollidersRoot);
                _mobileStageCollidersRoot = null;
            }
            if (_backdropMat != null)
            {
                Destroy(_backdropMat);
                _backdropMat = null;
            }
            if (_mobileWeatherParticles != null)
            {
                Destroy(_mobileWeatherParticles.gameObject);
                _mobileWeatherParticles = null;
            }
            if (_mobileWeatherParticleMat != null)
            {
                Destroy(_mobileWeatherParticleMat);
                _mobileWeatherParticleMat = null;
            }
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urpAsset)
            {
                urpAsset.renderScale = 1.0f;
            }
        }

        private CancellationToken BeginNewModelLoadToken()
        {
            CancelModelLoad();
            _loadCts = new CancellationTokenSource();
            return _loadCts.Token;
        }

        private void CancelModelLoad()
        {
            if (_loadCts == null) return;
            try { _loadCts.Cancel(); } catch (ObjectDisposedException) { }
            _loadCts.Dispose();
            _loadCts = null;
        }

        private CancellationToken BeginNewVrmaLoadToken()
        {
            CancelVrmaLoad();
            _vrmaLoadCts = new CancellationTokenSource();
            return _vrmaLoadCts.Token;
        }

        private void CancelVrmaLoad()
        {
            if (_vrmaLoadCts == null) return;
            try { _vrmaLoadCts.Cancel(); } catch (ObjectDisposedException) { }
            _vrmaLoadCts.Dispose();
            _vrmaLoadCts = null;
        }

        private void Update()
        {
            HandleTouchOrbitAndTap();
            UpdateCameraTransform();

            if (_gestureRemaining > 0f)
            {
                _gestureRemaining = Mathf.Max(0f, _gestureRemaining - Time.deltaTime);
                if (_gestureRemaining <= 0f)
                {
                    _gesture = "Idle";
                }
            }

            if (_holoChalkLookTimer > 0f)
            {
                _holoChalkLookTimer = Mathf.Max(0f, _holoChalkLookTimer - Time.deltaTime);
                if (_holoChalkLookTimer <= 0f)
                {
                    ReleaseHoloChalkLookAt();
                }
            }

            UpdateMobileHoloChalkAnchorFraming();
            _holoChalkBoard.SyncVisibility(IsHoloChalkBlocked(), _arPassthrough, _activeVrma != null, null, Time.deltaTime);
            if (!_holoChalkBoard.IsEffectivelyVisible)
            {
                ReleaseHoloChalkLookAt();
            }

            if (_activeVrm == null) return;

            if (!_poseFrozen)
            {
                if (_activeVrma != null)
                {
                    HideMobileTeacupIfSuppressed();
                    StepVrmaPlayback(Time.deltaTime);
                }
                else if (_isLivePoseActive)
                {
                    HideMobileTeacupIfSuppressed();
                    StepLivePosePlayback(Time.deltaTime);
                }
                else if (_mobileArWalkActive && _arPassthrough && !string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase))
                {
                    HideMobileTeacupIfSuppressed();
                    StepMobileArMotionMatchedWalk(Time.deltaTime);
                }
                else
                {
                    UpdateProceduralIdleAndHeadLook(Time.deltaTime);
                }
            }

            UpdateFacialExpressions(Time.deltaTime);
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                CancelArWalk(resetPosition: false);
                ClearLivePose();
                ClearSleepSanctuaryState();
                ReleaseHoloChalkLookAt();
                _holoChalkBoard.SyncVisibility(true, _arPassthrough, _activeVrma != null, null, 0f);
            }
            else
            {
                _holoChalkBoard.SyncVisibility(IsHoloChalkBlocked(), _arPassthrough, _activeVrma != null, null, 0f);
            }
        }

        private void LateUpdate()
        {
            UpdateHeadSdfShaderGlobals();
        }

        private void EnsureRigAndCamera()
        {
            if (mainCamera == null)
            {
                mainCamera = Camera.main;
            }
            if (mainCamera == null)
            {
                var camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                mainCamera = camGo.AddComponent<Camera>();
                camGo.AddComponent<UniversalAdditionalCameraData>();
            }
            mainCamera.fieldOfView = 30f;
            mainCamera.nearClipPlane = 0.08f;
            mainCamera.farClipPlane = 45f;
            mainCamera.allowHDR = true;
            mainCamera.allowMSAA = true;

            var camData = mainCamera.GetUniversalAdditionalCameraData();
            if (camData != null)
            {
                camData.renderPostProcessing = true;
                camData.antialiasing = AntialiasingMode.None;
            }

            if (keyLight == null)
            {
                keyLight = CreateDirectionalLight("KeyLight", Quaternion.Euler(28f, -148f, 0f), new Color(1.0f, 0.96f, 0.92f), 1.35f, LightShadows.Soft);
            }
            if (fillLight == null)
            {
                fillLight = CreateDirectionalLight("FillLight", Quaternion.Euler(14f, 128f, 0f), new Color(0.84f, 0.90f, 1.0f), 0.45f, LightShadows.None);
            }
            if (rimLight == null)
            {
                rimLight = CreateDirectionalLight("RimLight", Quaternion.Euler(18f, 22f, 0f), new Color(0.95f, 0.88f, 1.0f), 0.62f, LightShadows.None);
            }

            if (stageRoot == null)
            {
                stageRoot = new GameObject("MobileStageRoot");
                BuildMinimalStudioBackdrop(stageRoot.transform);
            }
        }

        private static Light CreateDirectionalLight(string name, Quaternion rot, Color color, float intensity, LightShadows shadows)
        {
            var go = new GameObject(name);
            go.transform.rotation = rot;
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.shadows = shadows;
            light.shadowStrength = 0.45f;
            return light;
        }

        private void BuildMinimalStudioBackdrop(Transform parent)
        {
            Shader backdropShader = Shader.Find("JoyfulPascal/AnimeStudioBackdrop") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (backdropShader == null) return;

            _backdropDome = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _backdropDome.name = "StudioBackdropQuad";
            _backdropDome.transform.SetParent(parent, false);
            _backdropDome.transform.position = new Vector3(0f, 1.2f, -3.5f);
            _backdropDome.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            _backdropDome.transform.localScale = new Vector3(12f, 10f, 1f);
            var col = _backdropDome.GetComponent<Collider>();
            if (col != null) Destroy(col);

            _backdropMat = new Material(backdropShader);
            var mr = _backdropDome.GetComponent<MeshRenderer>();
            mr.sharedMaterial = _backdropMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        public async Task LoadBundledMiyukiAsync()
        {
            CancellationToken ct = BeginNewModelLoadToken();
            try
            {
                byte[] bytes = await ReadBundledAssetBytesAsync(BundledVrmRelativePath, ct);
                if (ct.IsCancellationRequested || this == null) return;
                if (bytes == null || bytes.Length == 0)
                {
                    _bridge?.NotifyModelError("Bundled shiba_miyuki.vrm not found in APK StreamingAssets.");
                    return;
                }
                await LoadVrmBytesInternalAsync(bytes, "shiba_miyuki.vrm", ct);
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer model load or destroy
            }
            catch (Exception ex)
            {
                if (this != null)
                {
                    _bridge?.NotifyModelError($"Failed to load bundled Miyuki VRM: {ex.Message}");
                }
            }
        }

        public async Task LoadModelFromPathAsync(string pathOrToken, string displayName)
        {
            if (string.IsNullOrWhiteSpace(pathOrToken)) return;

            if (pathOrToken.StartsWith("streamingAssets://", StringComparison.OrdinalIgnoreCase))
            {
                string rel = pathOrToken.Substring("streamingAssets://".Length).TrimStart('/');
                if (rel.Contains("..") || (!rel.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase) && !rel.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)))
                {
                    _bridge?.NotifyModelError("Rejected unsafe bundled model path.");
                    return;
                }
                CancellationToken ct = BeginNewModelLoadToken();
                try
                {
                    byte[] bundled = await ReadBundledAssetBytesAsync(rel, ct);
                    if (ct.IsCancellationRequested || this == null) return;
                    if (bundled == null || bundled.Length == 0)
                    {
                        _bridge?.NotifyModelError($"Bundled model missing: {rel}");
                        return;
                    }
                    string fileName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileName(rel) : displayName.Trim();
                    await LoadVrmBytesInternalAsync(bundled, fileName, ct);
                }
                catch (OperationCanceledException)
                {
                    // Superseded by newer model load
                }
                catch (Exception ex)
                {
                    if (this != null) _bridge?.NotifyModelError($"Failed to load bundled model: {ex.Message}");
                }
                return;
            }

            string validated = ValidateLocalFilePath(pathOrToken, ".vrm", ".glb");
            if (validated == null)
            {
                _bridge?.NotifyModelError("Rejected unsupported or unsafe local model path.");
                return;
            }

            CancellationToken localCt = BeginNewModelLoadToken();
            try
            {
                byte[] bytes = await Task.Run(() => File.ReadAllBytes(validated), localCt);
                if (localCt.IsCancellationRequested || this == null) return;
                string fileName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileName(validated) : displayName.Trim();
                await LoadVrmBytesInternalAsync(bytes, fileName, localCt);
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer model load
            }
            catch (Exception ex)
            {
                if (this != null) _bridge?.NotifyModelError($"Failed to read VRM: {ex.Message}");
            }
        }

        private async Task<byte[]> ReadBundledAssetBytesAsync(string relativeAssetPath, CancellationToken ct)
        {
            string cleanRel = relativeAssetPath.TrimStart('/').Replace('\\', '/');
#if UNITY_ANDROID && !UNITY_EDITOR
            string url = Path.Combine(Application.streamingAssetsPath, cleanRel).Replace('\\', '/');
            using (var req = UnityWebRequest.Get(url))
            {
                var op = req.SendWebRequest();
                try
                {
                    while (!op.isDone)
                    {
                        ct.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                }
                finally
                {
                    if (!op.isDone) req.Abort();
                }
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[MiyukiMobileBootstrap] StreamingAssets fetch failed for '{url}': {req.error}");
                    return null;
                }
                return req.downloadHandler?.data;
            }
#else
            string localStreaming = Path.Combine(Application.streamingAssetsPath, cleanRel);
            if (File.Exists(localStreaming))
            {
                return await Task.Run(() => File.ReadAllBytes(localStreaming), ct);
            }
            // In Unity Editor, load directly from android-companion-app assets without duplicating the 19 MB VRM!
            string repoAndroidAsset = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "android-companion-app", "app", "src", "main", "assets", cleanRel));
            if (File.Exists(repoAndroidAsset))
            {
                return await Task.Run(() => File.ReadAllBytes(repoAndroidAsset), ct);
            }
            return null;
#endif
        }

        private async Task LoadVrmBytesInternalAsync(byte[] vrmBytes, string fileName, CancellationToken ct)
        {
            try
            {
                CancelVrmaLoad();
                IMaterialDescriptorGenerator materialGenerator =
                    Vrm10MaterialDescriptorGeneratorUtility.GetValidVrm10MaterialDescriptorGenerator();

                Vrm10Instance instance = await Vrm10.LoadBytesAsync(
                    vrmBytes,
                    canLoadVrm0X: true,
                    controlRigGenerationOption: ControlRigGenerationOption.None,
                    showMeshes: true,
                    materialGenerator: materialGenerator,
                    ct: ct);

                if (ct.IsCancellationRequested || this == null)
                {
                    if (instance != null) Destroy(instance.gameObject);
                    return;
                }

                DisposeActiveVrma();
                DisposeActiveVrm(clearModularLayers: false);
                _activeVrm = instance;
                _avatarRoot = instance.transform;
                _avatarRoot.position = Vector3.zero;
                _avatarRoot.rotation = Quaternion.identity;

                _activeModelFileName = string.IsNullOrWhiteSpace(fileName) ? "shiba_miyuki.vrm" : fileName.Trim();
                CacheHumanoidBones();
                if (!string.Equals(_activeModelFileName, "shiba_miyuki.vrm", StringComparison.OrdinalIgnoreCase) &&
                    RuntimeFaceSdfBaker.ResolveActiveFaceSdfSource(_avatarRoot.gameObject, out _) == FaceSdfSourceKind.Default)
                {
                    RuntimeFaceSdfBaker.TryBakeFaceSdfForAvatar(
                        _avatarRoot.gameObject,
                        _activeModelFileName,
                        Application.persistentDataPath,
                        out _,
                        out _,
                        128,
                        forceRebake: false);
                }
                _modularLayers.BindAvatarRoot(_avatarRoot.gameObject, _resolvedRenderProfile);
                _modularLayers.SetAsmrRestActive(string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase));
                ApplyCurrentRenderStyle();
                AttachMobileStageCollidersToActiveVrm();
                UpdateHeadSdfShaderGlobals();

                int triCount = CountTriangles(_avatarRoot.gameObject);
                int boneCount = _humanoidBones.Count;
                int shapeKeyCount = CountShapeKeys(_avatarRoot.gameObject, instance);
                string format = $"VRM 1.0 (Unity Vulkan URP • {_renderStyle})";
                _bridge?.NotifyModelLoaded(fileName, format, triCount, boneCount, shapeKeyCount);
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer model load
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MiyukiMobileBootstrap] VRM load failed: {ex}");
                if (this != null) _bridge?.NotifyModelError($"VRM load failed: {ex.Message}");
            }
        }

        private void CacheHumanoidBones()
        {
            _humanoidBones.Clear();
            _restLocalRotations.Clear();
            _restWorldRotations.Clear();
            _headBone = null;
            _hipsBone = null;
            if (_activeVrm == null || _avatarRoot == null) return;

            Quaternion invRootRot = Quaternion.Inverse(_avatarRoot.rotation);
            foreach (HumanBodyBones bone in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (bone == HumanBodyBones.LastBone) continue;
                if (_activeVrm.TryGetBoneTransform(bone, out Transform tf) && tf != null)
                {
                    _humanoidBones[bone] = tf;
                    _restLocalRotations[bone] = tf.localRotation;
                    _restWorldRotations[bone] = invRootRot * tf.rotation;
                }
            }

            _humanoidBones.TryGetValue(HumanBodyBones.Head, out _headBone);
            if (_headBone != null) _headRestLocalRot = _headBone.localRotation;

            if (_humanoidBones.TryGetValue(HumanBodyBones.Hips, out _hipsBone) && _hipsBone != null)
            {
                _hipsRestHeight = Mathf.Max(0.4f, _hipsBone.position.y);
                _hipsRestLocalPos = _hipsBone.localPosition;
            }
        }

        private void ApplyCurrentRenderStyle()
        {
            if (_avatarRoot == null) return;
            _avatarRoot.gameObject.GetComponent<LookDevMaterialBaselineSnapshot>()?.RestoreAll();
            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(_avatarRoot.gameObject);
            AvatarRenderStyleMode req = AvatarStyleProfileHelper.ParseMode(_renderStyle);
            AvatarStyleDetectionReport report = AvatarStyleDetector.DetectRenderProfile(_avatarRoot.gameObject, req);
            _resolvedRenderProfile = report.ResolvedProfile;
            if (report.ResolvedProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr)
            {
                MiyukiPbrMaterialUtility.ApplySemiRealisticPbrProfile(_avatarRoot.gameObject);
                MiyukiOutlineRenderFeature.SuppressOutlines = true;
            }
            else
            {
                MiyukiPbrMaterialUtility.RestoreAnimeToonProfile(_avatarRoot.gameObject);
                MiyukiOutlineRenderFeature.SuppressOutlines = !_outlineEnabled;
            }
            _modularLayers.OnRenderStyleChanged(_resolvedRenderProfile);
            _fabricStudio.OnRenderStyleApplied(_avatarRoot.gameObject, _resolvedRenderProfile);
            _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
            if (_activeLookDevProfile != null && !LookDevShaderLabPresetCatalog.IsCalibratedDefault(_activeLookDevProfile))
            {
                MiyukiLookDevShaderLabApplier.ApplyProfile(_avatarRoot.gameObject, _activeLookDevProfile, context: null);
            }
        }

        private string _activeModelFileName = "shiba_miyuki.vrm";
        private LookDevShaderLabProfile _activeLookDevProfile = LookDevShaderLabPresetCatalog.CreateCalibratedDefault();
        private Vector4 _smoothedMicroDetailWeights;
        private MiyukiSh3ProbeGridController _sh3ProbeGrid;
        private ParticleSystem _mobileWeatherParticles;
        private Material _mobileWeatherParticleMat;
        private WeatherPreset _manualWeatherPreset = WeatherPreset.Clear;
        private WeatherPreset _activeWeatherPreset = WeatherPreset.Clear;
        private bool _moodWeatherActive;
        private Color _moodWeatherTint = Color.white;
        private float _mobileWeatherDensity01 = 1.0f;

        [Serializable]
        private sealed class MobileLumenConfigPayload
        {
            public string tier = "Auto";
            public bool enabled = true;
        }

        [Serializable]
        private sealed class MobileMoodWeatherPayload
        {
            public string preset = "SereneClear";
            public string weather = "Clear";
            public float density = 0.35f;
            public float tintR = 1f;
            public float tintG = 1f;
            public float tintB = 1f;
            public bool active = false;
        }

        public void SetWeatherPreset(string presetName)
        {
            _manualWeatherPreset = MiyukiEnvironmentDirector.ParseWeatherPreset(presetName);
            _moodWeatherActive = false;
            _moodWeatherTint = Color.white;
            _activeWeatherPreset = _manualWeatherPreset;
            _mobileWeatherDensity01 = 1.0f;
            EnsureSh3ProbeGrid()?.SetExternalBounceTint(Color.white, 0f);
            SyncMobileWeatherParticles();
        }

        public void SetMoodWeatherStateJson(string stateJson)
        {
            var payload = new MobileMoodWeatherPayload();
            if (!string.IsNullOrWhiteSpace(stateJson))
            {
                try { payload = JsonUtility.FromJson<MobileMoodWeatherPayload>(stateJson) ?? payload; }
                catch (Exception) { payload = new MobileMoodWeatherPayload(); }
            }

            if (!payload.active)
            {
                _moodWeatherActive = false;
                _moodWeatherTint = Color.white;
                _activeWeatherPreset = _manualWeatherPreset;
                _mobileWeatherDensity01 = 1.0f;
                ApplyMobileCombinedBounceTint();
                SyncMobileWeatherParticles();
                return;
            }

            _moodWeatherActive = true;
            _activeWeatherPreset = MiyukiEnvironmentDirector.ParseWeatherPreset(payload.weather);
            _mobileWeatherDensity01 = Mathf.Clamp01(payload.density);
            _moodWeatherTint = LumenMirrorLightMath.ClampExternalBounceTint(new Color(
                float.IsFinite(payload.tintR) ? payload.tintR : 1f,
                float.IsFinite(payload.tintG) ? payload.tintG : 1f,
                float.IsFinite(payload.tintB) ? payload.tintB : 1f,
                1f));
            ApplyMobileCombinedBounceTint();
            SyncMobileWeatherParticles();
        }

        public void SetSleepSanctuaryStateJson(string stateJson)
        {
            var payload = new MobileSleepSanctuaryPayload();
            if (!string.IsNullOrWhiteSpace(stateJson))
            {
                try { payload = JsonUtility.FromJson<MobileSleepSanctuaryPayload>(stateJson) ?? payload; }
                catch (Exception) { payload = new MobileSleepSanctuaryPayload(); }
            }
            if (!payload.active)
            {
                ClearSleepSanctuaryState();
                return;
            }
            _sleepSanctuaryActive = true;
            _sleepBreathRateHz = (!float.IsFinite(payload.breathRateHz) || payload.breathRateHz <= 0f)
                ? 0.0917f
                : Mathf.Clamp(payload.breathRateHz, 0.05f, 0.40f);
            _sleepWarmthActive = payload.warmthActive;
            if (_sleepWarmthActive)
            {
                float r = float.IsFinite(payload.tintR) ? Mathf.Clamp(payload.tintR, 0.82f, 1.18f) : 1f;
                float g = float.IsFinite(payload.tintG) ? Mathf.Clamp(payload.tintG, 0.82f, 1.18f) : 1f;
                float b = float.IsFinite(payload.tintB) ? Mathf.Clamp(payload.tintB, 0.82f, 1.18f) : 1f;
                _sleepWarmthTint = LumenMirrorLightMath.ClampExternalBounceTint(new Color(r, g, b, 1f));
            }
            else
            {
                _sleepWarmthTint = Color.white;
            }
            ApplyMobileCombinedBounceTint();
        }

        public void ClearSleepSanctuaryState()
        {
            _sleepSanctuaryActive = false;
            _sleepBreathRateHz = 0f;
            _sleepBreathPhaseRad = 0f;
            _sleepWarmthActive = false;
            _sleepWarmthTint = Color.white;
            ApplyMobileCombinedBounceTint();
        }

        private void ApplyMobileCombinedBounceTint()
        {
            if (_arPassthrough || (!_moodWeatherActive && !_sleepWarmthActive))
            {
                EnsureSh3ProbeGrid()?.SetExternalBounceTint(Color.white, 0f);
                return;
            }
            // If MoodWeather already carries the coordinated warmth tint, avoid double-multiplying;
            // apply standalone Sleep Sanctuary warmth cleanly when MoodWeather is inactive.
            Color effective = _moodWeatherActive ? _moodWeatherTint : _sleepWarmthTint;
            EnsureSh3ProbeGrid()?.SetExternalBounceTint(LumenMirrorLightMath.ClampExternalBounceTint(effective), 0.72f);
        }

        private void SyncMobileWeatherParticles()
        {
            bool showWeather = !_arPassthrough && _activeWeatherPreset != WeatherPreset.Clear && _mobileWeatherDensity01 > 0.02f;
            if (!showWeather)
            {
                if (_mobileWeatherParticles != null)
                {
                    _mobileWeatherParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    _mobileWeatherParticles.gameObject.SetActive(false);
                }
                return;
            }

            if (_mobileWeatherParticles == null)
            {
                var go = new GameObject("MiyukiMobileWeatherParticles");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 2.6f, -1.2f);
                _mobileWeatherParticles = go.AddComponent<ParticleSystem>();
                var main = _mobileWeatherParticles.main;
                main.loop = true;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 180;
                var shape = _mobileWeatherParticles.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(3.4f, 0.4f, 1.8f);
                var rend = go.GetComponent<ParticleSystemRenderer>();
                Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                if (s != null)
                {
                    _mobileWeatherParticleMat = new Material(s);
                    rend.sharedMaterial = _mobileWeatherParticleMat;
                }
            }

            _mobileWeatherParticles.gameObject.SetActive(true);
            // Avoid double thermal scaling: when _moodWeatherActive is true, payload.density already incorporates thermal scaling
            float thermalMul = _moodWeatherActive ? 1.0f : MoodWeatherSolver.GetThermalDensityMultiplier(_performanceTier);
            float rate = Mathf.Clamp(72f * _mobileWeatherDensity01 * thermalMul, 4f, 110f);
            var m = _mobileWeatherParticles.main;
            var em = _mobileWeatherParticles.emission;
            em.rateOverTime = rate;

            switch (_activeWeatherPreset)
            {
                case WeatherPreset.LightRain:
                    m.startLifetime = 1.4f;
                    m.startSpeed = 3.2f;
                    m.startSize = 0.022f;
                    m.startColor = new Color(0.74f, 0.86f, 1.0f, 0.65f);
                    m.gravityModifier = 0.65f;
                    break;
                case WeatherPreset.Snowflakes:
                    m.startLifetime = 4.2f;
                    m.startSpeed = 0.35f;
                    m.startSize = 0.032f;
                    m.startColor = new Color(0.95f, 0.98f, 1.0f, 0.78f);
                    m.gravityModifier = 0.06f;
                    break;
                case WeatherPreset.CherryBlossoms:
                    m.startLifetime = 4.0f;
                    m.startSpeed = 0.45f;
                    m.startSize = 0.040f;
                    m.startColor = new Color(1.0f, 0.78f, 0.88f, 0.82f);
                    m.gravityModifier = 0.05f;
                    break;
                case WeatherPreset.ShootingStars:
                    m.startLifetime = 1.8f;
                    m.startSpeed = 2.6f;
                    m.startSize = 0.026f;
                    m.startColor = new Color(0.86f, 0.92f, 1.0f, 0.85f);
                    m.gravityModifier = 0.02f;
                    break;
                default:
                    m.startLifetime = 2.2f;
                    m.startSpeed = 1.2f;
                    m.startSize = 0.034f;
                    m.startColor = new Color(1.0f, 0.88f, 0.62f, 0.85f);
                    m.gravityModifier = 0.08f;
                    break;
            }

            if (!_mobileWeatherParticles.isPlaying)
            {
                _mobileWeatherParticles.Play();
            }
        }

        private MiyukiSh3ProbeGridController EnsureSh3ProbeGrid()
        {
            if (_sh3ProbeGrid == null)
            {
                _sh3ProbeGrid = GetComponent<MiyukiSh3ProbeGridController>();
                if (_sh3ProbeGrid == null)
                {
                    _sh3ProbeGrid = gameObject.AddComponent<MiyukiSh3ProbeGridController>();
                }
                _sh3ProbeGrid.ConfigureDependencies(null, null, null, keyLight);
                _sh3ProbeGrid.SetThermalPerformanceTier(_performanceTier);
            }
            return _sh3ProbeGrid;
        }

        public void SetLumenMirrorConfigJson(string configJson)
        {
            var cfg = new MobileLumenConfigPayload();
            if (!string.IsNullOrWhiteSpace(configJson))
            {
                try { cfg = JsonUtility.FromJson<MobileLumenConfigPayload>(configJson) ?? cfg; }
                catch (Exception) { cfg = new MobileLumenConfigPayload(); }
            }
            string effectiveTier = cfg.enabled ? cfg.tier : "EcoOff";
            _activeLookDevProfile.lumenMirrorTier = LookDevShaderLabPresetCatalog.NormalizeLumenTier(effectiveTier);
            EnsureSh3ProbeGrid()?.SetConfiguredTierString(_activeLookDevProfile.lumenMirrorTier);
        }

        public void ApplyLookDevProfileJson(string profileJson)
        {
            LookDevShaderLabProfile parsed = null;
            if (!string.IsNullOrWhiteSpace(profileJson))
            {
                try { parsed = JsonUtility.FromJson<LookDevShaderLabProfile>(profileJson); }
                catch (Exception) { parsed = null; }
            }
            _activeLookDevProfile = LookDevShaderLabPresetCatalog.Sanitize(parsed);
            EnsureSh3ProbeGrid()?.SetConfiguredTierString(_activeLookDevProfile.lumenMirrorTier);
            if (_avatarRoot != null)
            {
                MiyukiLookDevShaderLabApplier.ApplyProfile(_avatarRoot.gameObject, _activeLookDevProfile, context: null);
            }
        }

        public void ResetLookDevProfile()
        {
            string preservedTier = _activeLookDevProfile?.lumenMirrorTier ?? "Auto";
            _activeLookDevProfile = LookDevShaderLabPresetCatalog.CreateCalibratedDefault();
            _activeLookDevProfile.lumenMirrorTier = LookDevShaderLabPresetCatalog.NormalizeLumenTier(preservedTier);
            EnsureSh3ProbeGrid()?.SetConfiguredTierString(_activeLookDevProfile.lumenMirrorTier);
            if (_avatarRoot != null)
            {
                MiyukiLookDevShaderLabApplier.ResetToCalibrated(_avatarRoot.gameObject, context: null);
            }
        }

        public void RebakeFaceSdf(bool forceRebake)
        {
            if (_avatarRoot == null) return;
            if (RuntimeFaceSdfBaker.TryBakeFaceSdfForAvatar(
                _avatarRoot.gameObject,
                _activeModelFileName,
                Application.persistentDataPath,
                out _,
                out _,
                128,
                forceRebake))
            {
                ApplyCurrentRenderStyle();
            }
        }

        private void UpdateHeadSdfShaderGlobals()
        {
            if (_headBone == null) return;
            Shader.SetGlobalVector(HeadForwardWsId, _headBone.forward);
            Shader.SetGlobalVector(HeadRightWsId, _headBone.right);
            Shader.SetGlobalVector(HeadUpWsId, _headBone.up);

            float happy = string.Equals(_emotion, "happy", StringComparison.OrdinalIgnoreCase) ? 0.9f : 0f;
            float angry = string.Equals(_emotion, "angry", StringComparison.OrdinalIgnoreCase) ? 0.9f : 0f;
            float sad = string.Equals(_emotion, "sad", StringComparison.OrdinalIgnoreCase) ? 0.9f : 0f;
            float surprised = string.Equals(_emotion, "surprised", StringComparison.OrdinalIgnoreCase) ? 0.9f : 0f;
            FaceMicroDetailWeights target = FaceMicroDetailEvaluator.EvaluateRaw(
                0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
                happy, angry, sad, surprised, 0f, 0f);
            _smoothedMicroDetailWeights = FaceMicroDetailEvaluator.DampToward(
                _smoothedMicroDetailWeights, target.ToVector4(), Time.deltaTime);
            Shader.SetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdFaceMicroDetailWeights, _smoothedMicroDetailWeights);
        }

        private void UpdateProceduralIdleAndHeadLook(float dt)
        {
            float t = Time.time;
            if (_humanoidBones.TryGetValue(HumanBodyBones.Chest, out Transform chest) &&
                _restLocalRotations.TryGetValue(HumanBodyBones.Chest, out Quaternion chestRest))
            {
                float breath;
                if (_sleepSanctuaryActive && _sleepBreathRateHz > 0f)
                {
                    _sleepBreathPhaseRad += (2f * Mathf.PI * _sleepBreathRateHz) * Mathf.Clamp(dt, 0f, 0.1f);
                    if (_sleepBreathPhaseRad >= Mathf.PI * 2f) _sleepBreathPhaseRad %= (Mathf.PI * 2f);
                    breath = Mathf.Sin(_sleepBreathPhaseRad) * 1.45f * _livelinessScale;
                }
                else
                {
                    breath = Mathf.Sin(t * 1.45f) * 1.35f * _livelinessScale;
                }
                chest.localRotation = Quaternion.Slerp(chest.localRotation, chestRest * Quaternion.Euler(breath, 0f, 0f), dt * 6f);
            }

            if (_headBone != null)
            {
                float yaw = _lookAtActive ? Mathf.Clamp(_lookAtNorm.x * 24f, -28f, 28f) : Mathf.Sin(t * 0.62f) * 3.5f * _livelinessScale;
                float pitch = _lookAtActive ? Mathf.Clamp(-_lookAtNorm.y * 16f, -20f, 20f) : Mathf.Sin(t * 0.91f) * 1.8f * _livelinessScale;
                float roll = 0f;
                if (_isThinking)
                {
                    pitch -= 6f;
                    roll = 7f;
                }
                else if (_isListening)
                {
                    pitch += Mathf.Sin(t * 3.2f) * 2.5f;
                    roll = -4f;
                }
                else if (_gesture.Equals("Nod", StringComparison.OrdinalIgnoreCase))
                {
                    pitch += Mathf.Sin(t * 9.0f) * 10f;
                }
                Quaternion target = _headRestLocalRot * Quaternion.Euler(pitch, yaw, roll);
                _headBone.localRotation = Quaternion.Slerp(_headBone.localRotation, target, dt * 8f);
            }

            UpdateMobileSippingTeaParity(dt, t);
        }

        private void HideMobileTeacupIfSuppressed()
        {
            _sipTeaBlend01 = 0f;
            if (_mobileTeacupProp != null && _mobileTeacupProp.activeSelf)
            {
                _mobileTeacupProp.SetActive(false);
            }
            RestoreSippingTeaArmsIfDirty();
        }

        private void RestoreSippingTeaArmsIfDirty()
        {
            if (!_sipTeaArmsDirty) return;
            _sipTeaArmsDirty = false;
            if (_humanoidBones.TryGetValue(HumanBodyBones.RightUpperArm, out Transform rU) &&
                _restLocalRotations.TryGetValue(HumanBodyBones.RightUpperArm, out Quaternion rURest)) rU.localRotation = rURest;
            if (_humanoidBones.TryGetValue(HumanBodyBones.RightLowerArm, out Transform rL) &&
                _restLocalRotations.TryGetValue(HumanBodyBones.RightLowerArm, out Quaternion rLRest)) rL.localRotation = rLRest;
            if (_humanoidBones.TryGetValue(HumanBodyBones.LeftUpperArm, out Transform lU) &&
                _restLocalRotations.TryGetValue(HumanBodyBones.LeftUpperArm, out Quaternion lURest)) lU.localRotation = lURest;
        }

        private void UpdateMobileSippingTeaParity(float dt, float t)
        {
            bool isSipActivity = string.Equals(_activity, "SippingTea", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(_activity, "SipTea", StringComparison.OrdinalIgnoreCase);
            bool wantSip = isSipActivity && _activeVrma == null && !_isLivePoseActive && !_mobileArWalkActive;
            _sipTeaBlend01 = Mathf.MoveTowards(_sipTeaBlend01, wantSip ? 1f : 0f, dt * 3.5f);

            if (_sipTeaBlend01 <= 0.001f)
            {
                if (_mobileTeacupProp != null && _mobileTeacupProp.activeSelf) _mobileTeacupProp.SetActive(false);
                RestoreSippingTeaArmsIfDirty();
                return;
            }

            EnsureMobileTeacupProp();
            if (_mobileTeacupProp != null && !_mobileTeacupProp.activeSelf) _mobileTeacupProp.SetActive(true);
            _sipTeaArmsDirty = true;

            // Gentle periodic teacup lift + warm calm shoulder/elbow pose matching Desktop/WebGL2 SippingTea
            float sipCycle = 0.5f + 0.5f * Mathf.Sin(t * 0.85f);
            if (_humanoidBones.TryGetValue(HumanBodyBones.RightUpperArm, out Transform rUpper) &&
                _restLocalRotations.TryGetValue(HumanBodyBones.RightUpperArm, out Quaternion rUpperRest))
            {
                Quaternion target = rUpperRest * Quaternion.Euler(-38f - 10f * sipCycle, -18f, 24f);
                rUpper.localRotation = Quaternion.Slerp(rUpperRest, target, _sipTeaBlend01);
            }
            if (_humanoidBones.TryGetValue(HumanBodyBones.RightLowerArm, out Transform rLower) &&
                _restLocalRotations.TryGetValue(HumanBodyBones.RightLowerArm, out Quaternion rLowerRest))
            {
                Quaternion target = rLowerRest * Quaternion.Euler(0f, -52f - 18f * sipCycle, 12f);
                rLower.localRotation = Quaternion.Slerp(rLowerRest, target, _sipTeaBlend01);
            }
            if (_humanoidBones.TryGetValue(HumanBodyBones.LeftUpperArm, out Transform lUpper) &&
                _restLocalRotations.TryGetValue(HumanBodyBones.LeftUpperArm, out Quaternion lUpperRest))
            {
                Quaternion target = lUpperRest * Quaternion.Euler(-16f, 12f, -14f);
                lUpper.localRotation = Quaternion.Slerp(lUpperRest, target, _sipTeaBlend01);
            }
        }

        private void EnsureMobileTeacupProp()
        {
            if (_mobileTeacupProp != null) return;
            if (!_humanoidBones.TryGetValue(HumanBodyBones.RightHand, out Transform rHand) || rHand == null) return;
            var root = new GameObject("MobileFlowTeacupProp");
            root.transform.SetParent(rHand, false);
            root.transform.localPosition = new Vector3(0.02f, -0.02f, 0.055f);
            root.transform.localRotation = Quaternion.Euler(12f, 0f, 0f);

            var cup = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cup.name = "CupBody";
            cup.transform.SetParent(root.transform, false);
            cup.transform.localScale = new Vector3(0.068f, 0.036f, 0.068f);
            var col = cup.GetComponent<Collider>();
            if (col != null) Destroy(col);
            var mr = cup.GetComponent<MeshRenderer>();
            if (mr != null && mr.sharedMaterial != null)
            {
                _mobileTeacupMat = new Material(mr.sharedMaterial);
                _mobileTeacupMat.color = new Color(0.95f, 0.96f, 0.99f, 1f);
                mr.sharedMaterial = _mobileTeacupMat;
            }
            _mobileTeacupProp = root;
        }

        private void UpdateFacialExpressions(float dt)
        {
            var expr = _activeVrm?.Runtime?.Expression;
            if (expr == null) return;

            // Smooth blink timer
            _blinkTimer -= dt;
            if (_blinkTimer <= 0f && !_isBlinking)
            {
                _isBlinking = true;
                _blinkPhase = 0f;
            }
            float blinkWeight = 0f;
            if (_isBlinking)
            {
                _blinkPhase += dt * 7.5f;
                blinkWeight = Mathf.Sin(Mathf.Clamp01(_blinkPhase) * Mathf.PI);
                if (_blinkPhase >= 1f)
                {
                    _isBlinking = false;
                    _blinkTimer = UnityEngine.Random.Range(2.4f, 5.2f);
                    blinkWeight = 0f;
                }
            }
            expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blink), blinkWeight);

            // Active emotion
            ExpressionPreset activePreset = MapEmotionPreset(_emotion);
            for (int i = 0; i < EmotionPresets.Length; i++)
            {
                ExpressionPreset p = EmotionPresets[i];
                float targetW = (p == activePreset && p != ExpressionPreset.neutral) ? 0.85f : 0f;
                expr.SetWeight(ExpressionKey.CreateFromPreset(p), targetW);
            }

            // Active lip-sync viseme (U8 damped multi-vowel + prosody articulation takes priority when active)
            if (_speechArticulationExpiry > 0f)
            {
                _speechArticulationExpiry = Mathf.Max(0f, _speechArticulationExpiry - dt);
                if (_speechArticulationExpiry <= 0f)
                {
                    _speechDamper.ClearTarget();
                }
            }

            if (_hasSpeechArticulation)
            {
                SpeechArticulationFrame rawArt = _speechDamper.Step(dt);
                bool isAsmrWhisper = string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase);
                SpeechArticulationFrame scaledArt = SpeechArticulationFrame.ScaleForProfile(in rawArt, _resolvedRenderProfile, isAsmrWhisper, _emotion);
                _lastScaledSpeechFrame = scaledArt;
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.aa), scaledArt.Aa);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.ih), scaledArt.Ih);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.ou), scaledArt.Ou);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.ee), scaledArt.Ee);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.oh), scaledArt.Oh);
                bool negativeMood = string.Equals(_emotion, "angry", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(_emotion, "sad", StringComparison.OrdinalIgnoreCase);
                float peakBrow = Mathf.Max(scaledArt.BrowInnerUp, scaledArt.BrowOuterUp);
                if (activePreset != ExpressionPreset.surprised && !negativeMood && !isAsmrWhisper && peakBrow > 0.02f &&
                    !string.Equals(_performanceTier, "severe", StringComparison.OrdinalIgnoreCase))
                {
                    float browBoost = Mathf.Min(0.16f, peakBrow * 0.38f);
                    expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.surprised), browBoost);
                }
                if (_speechArticulationExpiry <= 0f && rawArt.IsNearZero())
                {
                    _hasSpeechArticulation = false;
                    _lastScaledSpeechFrame = default;
                    _activeViseme = null;
                    _visemeWeight = 0f;
                }
            }
            else
            {
                _lastScaledSpeechFrame = default;
                ExpressionPreset? activeVisemePreset = MapVisemePreset(_activeViseme);
                for (int i = 0; i < VisemePresets.Length; i++)
                {
                    ExpressionPreset vp = VisemePresets[i];
                    float w = (activeVisemePreset.HasValue && activeVisemePreset.Value == vp) ? _visemeWeight : 0f;
                    if (!activeVisemePreset.HasValue && _isSpeaking && vp == ExpressionPreset.aa)
                    {
                        w = Mathf.Abs(Mathf.Sin(Time.time * 13.5f)) * 0.45f;
                    }
                    expr.SetWeight(ExpressionKey.CreateFromPreset(vp), w);
                }
            }

            // Overlay U5 live webcam/camera ARKit-52 facial weights with 120 ms U8 speech dominance arbitration
            if (_isLivePoseActive && _activeVrma == null)
            {
                ApplyLivePoseFacialArbitration(expr, dt);
            }

            // Overlay optional VRMA facial expression weights when a VRMA dance is playing
            if (_activeVrma != null && _vrmaExprBuffer.Count > 0)
            {
                foreach (var kvp in _vrmaExprBuffer)
                {
                    if (string.IsNullOrWhiteSpace(kvp.Key)) continue;
                    float weight = Mathf.Clamp01(kvp.Value);
                    if (weight <= 0.001f) continue;
                    if (Enum.TryParse(kvp.Key, ignoreCase: true, out ExpressionPreset vrmaPreset))
                    {
                        // Never allow VRMA dance visemes to overwrite live speech articulation
                        if ((_hasSpeechArticulation || _isSpeaking) && IsVisemePreset(vrmaPreset)) continue;
                        expr.SetWeight(ExpressionKey.CreateFromPreset(vrmaPreset), weight);
                    }
                    else
                    {
                        expr.SetWeight(ExpressionKey.CreateCustom(kvp.Key), weight);
                    }
                }
            }
        }

        private static bool IsVisemePreset(ExpressionPreset preset)
        {
            return preset == ExpressionPreset.aa || preset == ExpressionPreset.ih ||
                   preset == ExpressionPreset.ou || preset == ExpressionPreset.ee ||
                   preset == ExpressionPreset.oh;
        }

        private void StepVrmaPlayback(float dt)
        {
            if (_activeVrma == null) return;
            _vrmaTime += dt * _vrmaSpeed;
            if (_vrmaTime >= _activeVrma.DurationSeconds)
            {
                if (_vrmaLoop)
                {
                    _vrmaTime %= Mathf.Max(0.1f, _activeVrma.DurationSeconds);
                }
                else
                {
                    StopVrmaDance();
                    return;
                }
            }

            _activeVrma.EvaluateAtTime(
                _vrmaTime,
                _hipsRestHeight,
                out Vector3 hipsOffset,
                _vrmaRotBuffer,
                _vrmaExprBuffer);

            if (_hipsBone != null)
            {
                _hipsBone.localPosition = _hipsRestLocalPos + hipsOffset;
            }
            foreach (var kvp in _vrmaRotBuffer)
            {
                if (_humanoidBones.TryGetValue(kvp.Key, out Transform boneTf) && boneTf != null)
                {
                    if (_restLocalRotations.TryGetValue(kvp.Key, out Quaternion restLocal) &&
                        _restWorldRotations.TryGetValue(kvp.Key, out Quaternion initWorld))
                    {
                        Quaternion invWorld = Quaternion.Inverse(initWorld);
                        Quaternion localDelta = invWorld * Quaternion.Normalize(kvp.Value) * initWorld;
                        boneTf.localRotation = Quaternion.Normalize(restLocal * localDelta);
                    }
                    else
                    {
                        boneTf.localRotation = Quaternion.Normalize(kvp.Value);
                    }
                }
            }
        }

        private void HandleTouchOrbitAndTap()
        {
            if (Input.touchCount == 1)
            {
                Touch touch = Input.GetTouch(0);
                if (touch.phase == TouchPhase.Began)
                {
                    _isDragging = true;
                    _lastPointerPos = touch.position;
                    _dragDistancePx = 0f;
                }
                else if (touch.phase == TouchPhase.Moved && _isDragging)
                {
                    Vector2 delta = touch.position - _lastPointerPos;
                    _lastPointerPos = touch.position;
                    _dragDistancePx += delta.magnitude;
                    _camYaw = Mathf.Repeat(_camYaw + delta.x * 0.25f, 360f);
                    _camPitch = Mathf.Clamp(_camPitch - delta.y * 0.18f, -15f, 38f);
                }
                else if (touch.phase == TouchPhase.Canceled)
                {
                    _isDragging = false;
                }
                else if (touch.phase == TouchPhase.Ended && _isDragging)
                {
                    _isDragging = false;
                    if (_dragDistancePx < 18f)
                    {
                        EmitTapZone(touch.position);
                    }
                }
            }
            else if (Input.touchCount == 2)
            {
                _isDragging = false;
                Touch t0 = Input.GetTouch(0);
                Touch t1 = Input.GetTouch(1);
                float prevDist = ((t0.position - t0.deltaPosition) - (t1.position - t1.deltaPosition)).magnitude;
                float currDist = (t0.position - t1.position).magnitude;
                _camDistance = Mathf.Clamp(_camDistance - (currDist - prevDist) * 0.003f, 0.72f, 3.2f);
            }
        }

        private void EmitTapZone(Vector2 screenPos)
        {
            if (mainCamera == null) return;
            float normY = screenPos.y / Mathf.Max(1f, Screen.height);
            string zone;
            if (normY > 0.74f) zone = "headpat";
            else if (normY > 0.58f) zone = "face_poke";
            else if (normY > 0.42f) zone = "shoulder_tap";
            else zone = "outfit_tap";
            _bridge?.NotifyAvatarTouched(zone);
        }

        private void UpdateCameraTransform()
        {
            if (mainCamera == null) return;
            if (_cinemaCameraActive && !string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase))
            {
                if (_deskWindowProjectionApplied)
                {
                    mainCamera.ResetProjectionMatrix();
                    _deskWindowProjectionApplied = false;
                }
                mainCamera.transform.position = _cinemaCamPos;
                mainCamera.transform.LookAt(_cinemaCamTarget, Vector3.up);
                if (Mathf.Abs(_cinemaCamRollDeg) > 1e-3f)
                {
                    mainCamera.transform.Rotate(0f, 0f, _cinemaCamRollDeg, Space.Self);
                }
                mainCamera.fieldOfView = _cinemaCamFov;
                return;
            }
            Quaternion rot = Quaternion.Euler(_camPitch, _camYaw, 0f);
            Vector3 offset = rot * new Vector3(0f, 0f, _camDistance);
            Vector3 basePos = _camTarget + offset;
            mainCamera.transform.position = basePos;
            mainCamera.transform.LookAt(_camTarget);

            bool shouldYieldDeskWindow =
                !_deskWindowActive ||
                _deskWindowMode == 0 ||
                _deskWindowSuspendedForSnapshot ||
                _arPassthrough ||
                _activeVrma != null ||
                string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase);

            if (shouldYieldDeskWindow)
            {
                if (_deskWindowProjectionApplied)
                {
                    mainCamera.ResetProjectionMatrix();
                    _deskWindowProjectionApplied = false;
                }
                return;
            }

            float holoScale = _holoChalkBoard != null && _holoChalkBoard.IsEffectivelyVisible
                ? DeskWindow3DSolver.HoloChalkParallaxScale
                : 1f;
            float convDist = Mathf.Max(0.45f, _camDistance);
            float aspect = mainCamera.aspect > 0.01f
                ? mainCamera.aspect
                : (Screen.height > 0 ? (float)Screen.width / Screen.height : (9f / 16f));

            KooimaFrustumResult frustum = DeskWindow3DSolver.SolveOffAxisFrustum(
                _deskWindowDx * holoScale,
                _deskWindowDy * holoScale,
                _deskWindowDz,
                mainCamera.fieldOfView,
                aspect,
                mainCamera.nearClipPlane,
                mainCamera.farClipPlane,
                convDist);

            if (frustum.IsActive && DeskWindow3DSolver.IsProjectionMatrixFinite(frustum.ProjectionMatrix))
            {
                Transform tf = mainCamera.transform;
                tf.position = basePos
                    + tf.right * frustum.EyeOffsetLocal.x
                    + tf.up * frustum.EyeOffsetLocal.y
                    + tf.forward * frustum.EyeOffsetLocal.z;
                mainCamera.projectionMatrix = frustum.ProjectionMatrix;
                _deskWindowProjectionApplied = true;
            }
            else if (_deskWindowProjectionApplied)
            {
                mainCamera.ResetProjectionMatrix();
                _deskWindowProjectionApplied = false;
            }
        }

        // ---- Public Bridge Command Handlers ----

        public void SetExpression(string emotion) => _emotion = string.IsNullOrWhiteSpace(emotion) ? "neutral" : emotion.Trim().ToLowerInvariant();
        public void SetGesture(string gesture, float durationSec)
        {
            _gesture = string.IsNullOrWhiteSpace(gesture) ? "Idle" : gesture.Trim();
            _gestureRemaining = Mathf.Clamp(durationSec, 0f, 60f);
        }
        [Serializable]
        [Preserve]
        private struct MobileSpeechArticulationPayload
        {
            public float jo, mc, mf, mp, mrl, mru, mpr, mst, msm, mld, muu, msu, to;
            public float biu, bou, cs, br, ss, rms;
            public float aa, ih, ou, ee, oh;
        }

        [Serializable]
        [Preserve]
        private sealed class MobileFabricStudioPayload
        {
            public string presetId = "HonorAcademy";
            public string weaveMode = "Smooth";
            public string primaryTintHex = "#FFFFFF";
            public string accentTintHex = "#FFFFFF";
            public float roughness01 = 0.72f;
            public float sheen01 = 0.0f;
            public float metallicTrim01 = 0.0f;
        }

        [Serializable]
        [Preserve]
        private sealed class MobileHoloChalkPayload
        {
            public string topic = "Socratic Debate";
            public string proSpeaker = "Miyuki";
            public string conSpeaker = "Hana";
            public string[] proBullets = Array.Empty<string>();
            public string[] conBullets = Array.Empty<string>();
            public string activeCitation = string.Empty;
            public string synthesisLine = string.Empty;
            public string highlightSide = "none";
            public int highlightBulletIndex = 0;
            public string statusBadge = "SOCRATIC DEBATE";
            public string proAccentHex = "#5CD6F2";
            public string conAccentHex = "#34D399";
            public bool isDuoLayout = false;
        }

        private bool IsHoloChalkBlocked()
        {
            return string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase) ||
                   _arPassthrough ||
                   _activeVrma != null;
        }

        private static HoloChalkHighlightSide ParseMobileHighlightSide(string raw)
        {
            string norm = (raw ?? string.Empty).Trim().ToLowerInvariant();
            switch (norm)
            {
                case "pro": return HoloChalkHighlightSide.Pro;
                case "con": return HoloChalkHighlightSide.Con;
                case "synthesis": return HoloChalkHighlightSide.Synthesis;
                default: return HoloChalkHighlightSide.None;
            }
        }

        private static Color ParseMobileHexColor(string hex, Color fallback)
        {
            if (!string.IsNullOrWhiteSpace(hex) && ColorUtility.TryParseHtmlString(hex.Trim(), out Color parsed))
            {
                return parsed;
            }
            return fallback;
        }

        private Transform EnsureMobileHoloChalkAnchor()
        {
            if (_holoChalkMobileAnchor == null)
            {
                _holoChalkMobileAnchor = new GameObject("MobileHoloChalkAnchor");
            }
            UpdateMobileHoloChalkAnchorFraming();
            return _holoChalkMobileAnchor.transform;
        }

        private void UpdateMobileHoloChalkAnchorFraming()
        {
            if (_holoChalkMobileAnchor == null) return;
            // Lift board from Desktop seated desk height (0.99m) to standing mobile height (~1.28m)
            // and pull horizontally inward on portrait phone screens so it stays inside the viewport.
            float aspect = (mainCamera != null && mainCamera.aspect > 0.1f) ? mainCamera.aspect : 0.5f;
            bool portrait = aspect < 0.85f;
            float offsetX = portrait ? -0.22f : -0.04f;
            float offsetY = 0.29f;
            float offsetZ = portrait ? -0.05f : 0.0f;
            _holoChalkMobileAnchor.transform.position = new Vector3(offsetX, offsetY, offsetZ);
            _holoChalkMobileAnchor.transform.localScale = portrait ? new Vector3(0.76f, 0.76f, 0.76f) : Vector3.one;
        }

        private void ReleaseHoloChalkLookAt()
        {
            _holoChalkLookTimer = 0f;
            if (_holoChalkOwnsLookAt)
            {
                _holoChalkOwnsLookAt = false;
                _lookAtActive = false;
                _lookAtNorm = Vector2.zero;
            }
        }

        public void SetHoloChalkBoard(string stateJson)
        {
            if (string.IsNullOrWhiteSpace(stateJson) || stateJson.Length > 8192) return;
            try
            {
                var p = new MobileHoloChalkPayload();
                JsonUtility.FromJsonOverwrite(stateJson, p);
                var data = new HoloChalkBoardRenderData
                {
                    Topic = string.IsNullOrWhiteSpace(p.topic) ? "Socratic Debate" : p.topic.Trim(),
                    ProSpeakerName = string.IsNullOrWhiteSpace(p.proSpeaker) ? "Miyuki" : p.proSpeaker.Trim(),
                    ConSpeakerName = string.IsNullOrWhiteSpace(p.conSpeaker) ? "Hana" : p.conSpeaker.Trim(),
                    ProBullets = p.proBullets ?? Array.Empty<string>(),
                    ConBullets = p.conBullets ?? Array.Empty<string>(),
                    ActiveCitation = p.activeCitation ?? string.Empty,
                    SynthesisLine = p.synthesisLine ?? string.Empty,
                    HighlightSide = ParseMobileHighlightSide(p.highlightSide),
                    HighlightBulletIndex = Mathf.Clamp(p.highlightBulletIndex, 0, 2),
                    StatusBadge = string.IsNullOrWhiteSpace(p.statusBadge) ? "SOCRATIC DEBATE" : p.statusBadge.Trim(),
                    ProAccentColor = ParseMobileHexColor(p.proAccentHex, new Color(0.36f, 0.85f, 0.96f, 1f)),
                    ConAccentColor = ParseMobileHexColor(p.conAccentHex, new Color(0.20f, 0.83f, 0.60f, 1f)),
                    IsDuoLayout = p.isDuoLayout
                };
                if (holoChalkUnlitShader != null)
                {
                    _holoChalkBoard.SetCanvasShaderOverride(holoChalkUnlitShader);
                }
                _holoChalkBoard.SetBoardState(
                    data,
                    parentAnchor: p.isDuoLayout ? null : EnsureMobileHoloChalkAnchor(),
                    cozyStudyDeskRoot: null,
                    isBlockedByActivity: IsHoloChalkBlocked(),
                    isOverlayMode: _arPassthrough,
                    isOpenFloorDanceActive: _activeVrma != null);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Invalid Holo-Chalk JSON: {ex.Message}");
            }
        }

        public void ClearHoloChalkBoard()
        {
            ReleaseHoloChalkLookAt();
            _holoChalkBoard.Clear(_activeVrma != null);
        }

        public void PointAtHoloChalk(string side, int bulletIndex, float durationSec)
        {
            if (!_holoChalkBoard.IsEffectivelyVisible || IsHoloChalkBlocked() ||
                string.Equals(_performanceTier, "severe", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            HoloChalkHighlightSide parsed = ParseMobileHighlightSide(side);
            // In Unity left-handed coordinates, the solo board sits on +X (screen-left):
            // PRO is on the outer +X column (u=0.26 -> further +X), CON is closer to center (u=0.74).
            float glanceX = parsed == HoloChalkHighlightSide.Pro
                ? 0.42f
                : (parsed == HoloChalkHighlightSide.Con ? 0.22f : 0.32f);
            float glanceY = parsed == HoloChalkHighlightSide.Synthesis
                ? -0.08f
                : (0.06f - Mathf.Clamp(bulletIndex, 0, 2) * 0.04f);
            float dur = Mathf.Clamp(durationSec, 0.4f, 4.0f);
            _lookAtNorm = new Vector2(glanceX, glanceY);
            _lookAtActive = true;
            _holoChalkOwnsLookAt = true;
            _holoChalkLookTimer = dur;
            SetGesture("Nod", dur);
        }

        public void SetActivity(string activity)
        {
            _activity = string.IsNullOrWhiteSpace(activity) ? "SeatedIdle" : activity.Trim();
            bool isAsmr = string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase);
            if (isAsmr)
            {
                HideMobileTeacupIfSuppressed();
                ClearLivePose();
                CancelArWalk(resetPosition: true);
                ClearCinemaCamera();
            }
            _modularLayers.SetAsmrRestActive(isAsmr);
            UpdateMobileStageColliderPlacement();
            SyncMobileWeatherParticles();
            _holoChalkBoard.SyncVisibility(IsHoloChalkBlocked(), _arPassthrough, _activeVrma != null, null, 0f);
        }

        public void SetFabricStudioProfile(string profileJson)
        {
            if (string.IsNullOrWhiteSpace(profileJson) || profileJson.Length > 2048) return;
            try
            {
                var p = new MobileFabricStudioPayload();
                JsonUtility.FromJsonOverwrite(profileJson, p);
                var profile = new FabricStudioProfile
                {
                    presetId = string.IsNullOrWhiteSpace(p.presetId) ? "HonorAcademy" : p.presetId.Trim(),
                    weaveMode = string.IsNullOrWhiteSpace(p.weaveMode) ? "Smooth" : p.weaveMode.Trim(),
                    primaryTintHex = WardrobeStudioCatalog.NormalizeHexColor(p.primaryTintHex, "#FFFFFF"),
                    accentTintHex = WardrobeStudioCatalog.NormalizeHexColor(p.accentTintHex, "#FFFFFF"),
                    roughness01 = Mathf.Clamp01(p.roughness01),
                    sheen01 = Mathf.Clamp01(p.sheen01),
                    metallicTrim01 = Mathf.Clamp01(p.metallicTrim01)
                };
                _fabricStudio.ApplyProfile(_avatarRoot != null ? _avatarRoot.gameObject : null, profile, _resolvedRenderProfile);
                _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Invalid fabric profile JSON: {ex.Message}");
            }
        }

        public void SetModularAccessory(string slotStr, string idOrPath)
        {
            if (!TryParseLayerSlot(slotStr, out WardrobeLayerSlot slot)) return;
            string trimmed = (idOrPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
            {
                _modularLayers.ClearSlot(slot);
                return;
            }
            BuiltInAccessoryId builtInId = WardrobeStudioCatalog.NormalizeAccessoryForSlot(slot, trimmed);
            if (builtInId != BuiltInAccessoryId.None)
            {
                if (_modularLayers.EquipBuiltInAccessory(slot, builtInId))
                {
                    _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
                }
                return;
            }
            string validated = ValidateLocalFilePath(trimmed, ".glb");
            if (validated != null)
            {
                _ = EquipCustomGlbAccessoryAsync(slot, validated);
            }
        }

        private async Task EquipCustomGlbAccessoryAsync(WardrobeLayerSlot slot, string glbPath)
        {
            try
            {
                ModularAccessoryLoadResult res = await _modularLayers.EquipCustomGlbAsync(slot, glbPath);
                if (this != null && res.Success)
                {
                    _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Modular .glb load failed: {ex.Message}");
            }
        }

        public void ClearModularAccessory(string slotStr)
        {
            if (!TryParseLayerSlot(slotStr, out WardrobeLayerSlot slot)) return;
            _modularLayers.ClearSlot(slot);
        }

        public void SetDeskChairCollidersEnabled(bool enabled)
        {
            _deskChairCollidersEnabled = enabled;
            UpdateMobileStageColliderPlacement();
        }

        public void SetLivePoseFrame(string frameJson)
        {
            if (string.Equals(_performanceTier, "severe", StringComparison.OrdinalIgnoreCase) ||
                _arPassthrough ||
                _activeVrma != null ||
                string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(frameJson) ||
                frameJson.Length > 16384 ||
                frameJson.IndexOf('<') >= 0 ||
                frameJson.IndexOf('>') >= 0)
            {
                ClearLivePose();
                return;
            }
            if (_mobileArWalkActive) CancelArWalk(resetPosition: true);

            if (!TryParseMobileLivePoseJson(frameJson))
            {
                return;
            }
            _isLivePoseActive = true;
            _livePoseExpiry = 0.75f;
        }

        public void ClearLivePose()
        {
            bool wasActive = _isLivePoseActive;
            _isLivePoseActive = false;
            _livePoseExpiry = 0f;
            _livePoseSpeechDominance01 = 0f;
            _livePoseHipsOffset = Vector3.zero;
            _livePoseHasArkit52 = false;
            _livePoseRotBuffer.Clear();
            _livePoseArkit52.Clear();
            _livePoseBlendedArkit52.Clear();
            _livePoseSynthVrm.Clear();
            _livePoseLegacyExprs.Clear();
            if (wasActive)
            {
                RestoreRestPose();
                var expr = _activeVrm?.Runtime?.Expression;
                if (expr != null)
                {
                    expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkLeft), 0f);
                    expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkRight), 0f);
                    expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blink), 0f);
                }
            }
        }

        private void StepLivePosePlayback(float dt)
        {
            if (!_isLivePoseActive) return;
            if (string.Equals(_performanceTier, "severe", StringComparison.OrdinalIgnoreCase) ||
                _arPassthrough ||
                string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase))
            {
                ClearLivePose();
                return;
            }
            _livePoseExpiry -= dt;
            if (_livePoseExpiry <= 0f)
            {
                ClearLivePose();
                return;
            }

            // Always reset every humanoid bone (including all 30 fingers) before applying the active frame
            RestoreRestPose();

            if (_hipsBone != null)
            {
                _hipsBone.localPosition = _hipsRestLocalPos + _livePoseHipsOffset;
            }
            foreach (var kvp in _livePoseRotBuffer)
            {
                if (_humanoidBones.TryGetValue(kvp.Key, out Transform boneTf) && boneTf != null)
                {
                    if (_restLocalRotations.TryGetValue(kvp.Key, out Quaternion restLocal) &&
                        _restWorldRotations.TryGetValue(kvp.Key, out Quaternion initWorld))
                    {
                        Quaternion invWorld = Quaternion.Inverse(initWorld);
                        Quaternion localDelta = invWorld * Quaternion.Normalize(kvp.Value) * initWorld;
                        boneTf.localRotation = Quaternion.Normalize(restLocal * localDelta);
                    }
                    else
                    {
                        boneTf.localRotation = Quaternion.Normalize(kvp.Value);
                    }
                }
            }
        }

        private void ApplyLivePoseFacialArbitration(Vrm10RuntimeExpression expr, float dt)
        {
            bool speechOwns = _hasSpeechArticulation || _isSpeaking;
            float goalDom = speechOwns ? 1f : 0f;
            float step = dt > 0f ? Mathf.Clamp01(dt / 0.12f) : 0f;
            _livePoseSpeechDominance01 = _livePoseSpeechDominance01 < goalDom
                ? Mathf.Min(goalDom, _livePoseSpeechDominance01 + step)
                : Mathf.Max(goalDom, _livePoseSpeechDominance01 - step);

            if (_livePoseHasArkit52)
            {
                FacialBlendArbiter.ArbitrateArkit52WithDominance(
                    _livePoseArkit52, in _lastScaledSpeechFrame, _livePoseSpeechDominance01, _livePoseBlendedArkit52);
                Arkit52BlendShapeRemapper.SynthesizeVrmPresetsFromArkit52(_livePoseBlendedArkit52, _livePoseSynthVrm);

                float bl = _livePoseSynthVrm.TryGetValue("blinkLeft", out float bL) ? bL : 0f;
                float br = _livePoseSynthVrm.TryGetValue("blinkRight", out float bR) ? bR : 0f;
                float commonBlink = Mathf.Min(bl, br);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blink), commonBlink);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkLeft), Mathf.Max(0f, bl - commonBlink));
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkRight), Mathf.Max(0f, br - commonBlink));

                if (!speechOwns)
                {
                    ApplySynthPreset(expr, ExpressionPreset.aa, "aa");
                    ApplySynthPreset(expr, ExpressionPreset.ih, "ih");
                    ApplySynthPreset(expr, ExpressionPreset.ou, "ou");
                    ApplySynthPreset(expr, ExpressionPreset.ee, "ee");
                    ApplySynthPreset(expr, ExpressionPreset.oh, "oh");
                }
                else
                {
                    ApplyCrossfadedSpeechViseme(expr, ExpressionPreset.aa, "aa", _lastScaledSpeechFrame.Aa);
                    ApplyCrossfadedSpeechViseme(expr, ExpressionPreset.ih, "ih", _lastScaledSpeechFrame.Ih);
                    ApplyCrossfadedSpeechViseme(expr, ExpressionPreset.ou, "ou", _lastScaledSpeechFrame.Ou);
                    ApplyCrossfadedSpeechViseme(expr, ExpressionPreset.ee, "ee", _lastScaledSpeechFrame.Ee);
                    ApplyCrossfadedSpeechViseme(expr, ExpressionPreset.oh, "oh", _lastScaledSpeechFrame.Oh);
                }

                ApplySynthPreset(expr, ExpressionPreset.happy, "happy");
                ApplySynthPreset(expr, ExpressionPreset.surprised, "surprised");
                ApplySynthPreset(expr, ExpressionPreset.angry, "angry");
                ApplySynthPreset(expr, ExpressionPreset.sad, "sad");
                return;
            }

            float legBl = _livePoseLegacyExprs.TryGetValue("blinkLeft", out float lBl) ? lBl : 0f;
            float legBr = _livePoseLegacyExprs.TryGetValue("blinkRight", out float lBr) ? lBr : 0f;
            float legBlink = Mathf.Min(legBl, legBr);
            expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blink), legBlink);
            expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkLeft), Mathf.Max(0f, legBl - legBlink));
            expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkRight), Mathf.Max(0f, legBr - legBlink));
            if (!speechOwns)
            {
                if (_livePoseLegacyExprs.TryGetValue("aa", out float lAa)) expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.aa), lAa);
                if (_livePoseLegacyExprs.TryGetValue("oh", out float lOh)) expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.oh), lOh);
            }
        }

        private void ApplySynthPreset(Vrm10RuntimeExpression expr, ExpressionPreset preset, string key)
        {
            if (_livePoseSynthVrm.TryGetValue(key, out float val))
            {
                expr.SetWeight(ExpressionKey.CreateFromPreset(preset), Mathf.Clamp01(val));
            }
        }

        private void ApplyCrossfadedSpeechViseme(Vrm10RuntimeExpression expr, ExpressionPreset preset, string key, float speechVal)
        {
            float camVal = _livePoseSynthVrm.TryGetValue(key, out float cv) ? Mathf.Clamp01(cv) : 0f;
            expr.SetWeight(ExpressionKey.CreateFromPreset(preset), Mathf.Lerp(camVal, Mathf.Clamp01(speechVal), _livePoseSpeechDominance01));
        }

        private static Dictionary<string, string> BuildMobileArkitLookup()
        {
            var map = new Dictionary<string, string>(64, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames.Length; i++)
            {
                string canonical = Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames[i];
                map[canonical] = canonical;
            }
            return map;
        }

        private bool TryParseMobileLivePoseJson(string json)
        {
            try
            {
                int pos = 0;
                object rootObj = ParseMobileJsonValue(json, ref pos, 0);
                if (!(rootObj is Dictionary<string, object> root)) return false;

                Vector3 hips = Vector3.zero;
                if (root.TryGetValue("hipsOffset", out object hoObj) && hoObj is List<object> ho && ho.Count >= 3 &&
                    TryReadFiniteFloat(ho[0], out float hx) &&
                    TryReadFiniteFloat(ho[1], out float hy) &&
                    TryReadFiniteFloat(ho[2], out float hz))
                {
                    hips = new Vector3(
                        Mathf.Clamp(hx, -0.65f, 0.65f),
                        Mathf.Clamp(hy, -0.45f, 0.25f),
                        Mathf.Clamp(hz, -0.65f, 0.65f));
                }

                _livePoseRotBuffer.Clear();
                if (root.TryGetValue("bones", out object bonesObj) && bonesObj is Dictionary<string, object> bonesDict)
                {
                    bool usesVrm1ThumbNaming = false;
                    foreach (string k in bonesDict.Keys)
                    {
                        if (string.Equals(k, "leftThumbMetacarpal", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(k, "rightThumbMetacarpal", StringComparison.OrdinalIgnoreCase))
                        {
                            usesVrm1ThumbNaming = true;
                            break;
                        }
                    }

                    foreach (var kvp in bonesDict)
                    {
                        if (!(kvp.Value is List<object> qList) || qList.Count < 4) continue;
                        if (!TryResolveMobileHumanoidBone(kvp.Key, usesVrm1ThumbNaming, out HumanBodyBones bone)) continue;
                        if (!TryReadFiniteFloat(qList[0], out float qx) ||
                            !TryReadFiniteFloat(qList[1], out float qy) ||
                            !TryReadFiniteFloat(qList[2], out float qz) ||
                            !TryReadFiniteFloat(qList[3], out float qw)) continue;
                        float lenSq = qx * qx + qy * qy + qz * qz + qw * qw;
                        if (lenSq <= 1e-8f) continue;
                        float invLen = 1f / Mathf.Sqrt(lenSq);
                        _livePoseRotBuffer[bone] = new Quaternion(qx * invLen, qy * invLen, qz * invLen, qw * invLen);
                    }
                }

                _livePoseArkit52.Clear();
                _livePoseLegacyExprs.Clear();
                _livePoseHasArkit52 = false;

                if (root.TryGetValue("expressions", out object exprObj) && exprObj is Dictionary<string, object> exprDict)
                {
                    foreach (var kvp in exprDict)
                    {
                        if (!TryReadFiniteFloat(kvp.Value, out float ev)) continue;
                        float clamped = Mathf.Clamp01(ev);
                        _livePoseLegacyExprs[kvp.Key] = clamped;
                        if (MobileArkitCanonicalLookup.TryGetValue(kvp.Key, out string canonical))
                        {
                            _livePoseArkit52[canonical] = clamped;
                            _livePoseHasArkit52 = true;
                        }
                    }
                }
                if (root.TryGetValue("arkit52", out object arObj) && arObj is Dictionary<string, object> arDict)
                {
                    foreach (var kvp in arDict)
                    {
                        if (!TryReadFiniteFloat(kvp.Value, out float av)) continue;
                        if (MobileArkitCanonicalLookup.TryGetValue(kvp.Key, out string canonical))
                        {
                            _livePoseArkit52[canonical] = Mathf.Clamp01(av);
                            _livePoseHasArkit52 = true;
                        }
                    }
                }

                _livePoseHipsOffset = hips;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryResolveMobileHumanoidBone(string rawName, bool usesVrm1ThumbNaming, out HumanBodyBones bone)
        {
            bone = HumanBodyBones.LastBone;
            if (string.IsNullOrWhiteSpace(rawName)) return false;
            string k = rawName.Trim();
            if (usesVrm1ThumbNaming)
            {
                if (string.Equals(k, "leftThumbMetacarpal", StringComparison.OrdinalIgnoreCase)) { bone = HumanBodyBones.LeftThumbProximal; return true; }
                if (string.Equals(k, "leftThumbProximal", StringComparison.OrdinalIgnoreCase)) { bone = HumanBodyBones.LeftThumbIntermediate; return true; }
                if (string.Equals(k, "rightThumbMetacarpal", StringComparison.OrdinalIgnoreCase)) { bone = HumanBodyBones.RightThumbProximal; return true; }
                if (string.Equals(k, "rightThumbProximal", StringComparison.OrdinalIgnoreCase)) { bone = HumanBodyBones.RightThumbIntermediate; return true; }
            }
            if (Enum.TryParse(k, ignoreCase: true, out HumanBodyBones parsed) && parsed != HumanBodyBones.LastBone)
            {
                bone = parsed;
                return true;
            }
            return false;
        }

        private static bool TryReadFiniteFloat(object val, out float result)
        {
            if (val is double d && !double.IsNaN(d) && !double.IsInfinity(d))
            {
                result = (float)d;
                return true;
            }
            if (val is long l)
            {
                result = l;
                return true;
            }
            result = 0f;
            return false;
        }

        private static object ParseMobileJsonValue(string s, ref int i, int depth)
        {
            if (depth > 8) return null;
            SkipMobileJsonWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseMobileJsonObject(s, ref i, depth + 1);
            if (c == '[') return ParseMobileJsonArray(s, ref i, depth + 1);
            if (c == '"') return ParseMobileJsonString(s, ref i);
            if (c == 't' && i + 4 <= s.Length && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (c == 'f' && i + 5 <= s.Length && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (c == 'n' && i + 4 <= s.Length && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            return ParseMobileJsonNumber(s, ref i);
        }

        private static Dictionary<string, object> ParseMobileJsonObject(string s, ref int i, int depth)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            i++; // '{'
            SkipMobileJsonWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return dict; }
            while (i < s.Length)
            {
                SkipMobileJsonWs(s, ref i);
                if (i >= s.Length || s[i] != '"') return null;
                string key = ParseMobileJsonString(s, ref i);
                if (key == null) return null;
                SkipMobileJsonWs(s, ref i);
                if (i >= s.Length || s[i] != ':') return null;
                i++;
                object val = ParseMobileJsonValue(s, ref i, depth);
                dict[key] = val;
                SkipMobileJsonWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; return dict; }
                return null;
            }
            return null;
        }

        private static List<object> ParseMobileJsonArray(string s, ref int i, int depth)
        {
            var list = new List<object>(4);
            i++; // '['
            SkipMobileJsonWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (i < s.Length)
            {
                object val = ParseMobileJsonValue(s, ref i, depth);
                list.Add(val);
                SkipMobileJsonWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; return list; }
                return null;
            }
            return null;
        }

        private static string ParseMobileJsonString(string s, ref int i)
        {
            i++; // '"'
            int start = i;
            bool hasEscape = false;
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"')
                {
                    if (!hasEscape) return s.Substring(start, i - start - 1);
                    break;
                }
                if (c == '\\')
                {
                    hasEscape = true;
                    if (i < s.Length) i++;
                }
            }
            if (!hasEscape) return null;
            var sb = new System.Text.StringBuilder(i - start);
            for (int p = start; p < i - 1; p++)
            {
                char ch = s[p];
                if (ch == '\\' && p + 1 < i - 1)
                {
                    char esc = s[++p];
                    sb.Append(esc == 'n' ? '\n' : esc == 'r' ? '\r' : esc == 't' ? '\t' : esc);
                }
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        private static object ParseMobileJsonNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length)
            {
                char c = s[i];
                if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') i++;
                else break;
            }
            if (i == start) return null;
            string token = s.Substring(start, i - start);
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) &&
                !double.IsNaN(d) && !double.IsInfinity(d))
            {
                return d;
            }
            return null;
        }

        private static void SkipMobileJsonWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private void EnsureMobileStageCollidersCreated()
        {
            if (_mobileStageCollidersRoot != null) return;
            _mobileStageCollidersRoot = new GameObject("MiyukiMobileStageColliders");
            _mobileStageCollidersRoot.transform.position = new Vector3(0f, -20f, 0f);

            var deskGroupGo = new GameObject("CG_StageDeskSurface");
            deskGroupGo.transform.SetParent(_mobileStageCollidersRoot.transform, false);
            _mobileDeskColliderGroup = deskGroupGo.AddComponent<VRM10SpringBoneColliderGroup>();
            _mobileDeskColliderGroup.Name = "CG_StageDeskSurface";
            _mobileDeskColliderGroup.Colliders ??= new List<VRM10SpringBoneCollider>();
            _mobileDeskColliderGroup.Colliders.Add(CreateMobileCapsule(deskGroupGo.transform, "DeskEdge", new Vector3(-0.72f, 0.675f, 0.255f), new Vector3(0.72f, 0.675f, 0.255f), 0.040f));

            var chairGroupGo = new GameObject("CG_StageChairBack");
            chairGroupGo.transform.SetParent(_mobileStageCollidersRoot.transform, false);
            _mobileChairColliderGroup = chairGroupGo.AddComponent<VRM10SpringBoneColliderGroup>();
            _mobileChairColliderGroup.Name = "CG_StageChairBack";
            _mobileChairColliderGroup.Colliders ??= new List<VRM10SpringBoneCollider>();
            _mobileChairColliderGroup.Colliders.Add(CreateMobileCapsule(chairGroupGo.transform, "ChairBackLow", new Vector3(-0.18f, 0.68f, -0.255f), new Vector3(0.18f, 0.68f, -0.255f), 0.068f));
            _mobileChairColliderGroup.Colliders.Add(CreateMobileCapsule(chairGroupGo.transform, "ChairBackHigh", new Vector3(-0.18f, 0.90f, -0.280f), new Vector3(0.18f, 0.90f, -0.280f), 0.068f));
            _mobileChairColliderGroup.Colliders.Add(CreateMobileCapsule(chairGroupGo.transform, "ChairSeat", new Vector3(-0.20f, 0.415f, -0.05f), new Vector3(0.20f, 0.415f, -0.05f), 0.035f));
            _mobileChairColliderGroup.Colliders.Add(CreateMobileCapsule(chairGroupGo.transform, "ChairArmL", new Vector3(0.265f, 0.640f, -0.24f), new Vector3(0.265f, 0.640f, 0.02f), 0.042f));
            _mobileChairColliderGroup.Colliders.Add(CreateMobileCapsule(chairGroupGo.transform, "ChairArmR", new Vector3(-0.265f, 0.640f, -0.24f), new Vector3(-0.265f, 0.640f, 0.02f), 0.042f));
        }

        private static VRM10SpringBoneCollider CreateMobileCapsule(Transform parent, string name, Vector3 offset, Vector3 tail, float radius)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var col = go.AddComponent<VRM10SpringBoneCollider>();
            col.ColliderType = VRM10SpringBoneColliderTypes.Capsule;
            col.Offset = offset;
            col.Tail = tail;
            col.Radius = radius;
            return col;
        }

        private void AttachMobileStageCollidersToActiveVrm()
        {
            if (_activeVrm == null || _activeVrm.SpringBone == null) return;
            EnsureMobileStageCollidersCreated();
            if (!_activeVrm.SpringBone.ColliderGroups.Contains(_mobileDeskColliderGroup))
            {
                _activeVrm.SpringBone.ColliderGroups.Add(_mobileDeskColliderGroup);
            }
            if (!_activeVrm.SpringBone.ColliderGroups.Contains(_mobileChairColliderGroup))
            {
                _activeVrm.SpringBone.ColliderGroups.Add(_mobileChairColliderGroup);
            }
            bool modified = false;
            var springs = _activeVrm.SpringBone.Springs;
            for (int i = 0; i < springs.Count; i++)
            {
                var spring = springs[i];
                if (spring == null || spring.ColliderGroups == null) continue;
                string lower = (spring.Name ?? string.Empty).ToLowerInvariant();
                bool isBang = lower.Contains("bang") || lower.Contains("ahoge");
                bool isClothOrHair = lower.Contains("skirt") || lower.Contains("ribbon") || lower.Contains("tie") ||
                                     lower.Contains("cord") || lower.Contains("hair") || lower.Contains("cape") ||
                                     lower.Contains("scarf") || lower.Contains("cloth");
                if (!isClothOrHair) continue;
                if (!spring.ColliderGroups.Contains(_mobileDeskColliderGroup))
                {
                    spring.ColliderGroups.Add(_mobileDeskColliderGroup);
                    modified = true;
                }
                if (!isBang && !spring.ColliderGroups.Contains(_mobileChairColliderGroup))
                {
                    spring.ColliderGroups.Add(_mobileChairColliderGroup);
                    modified = true;
                }
            }
            if (modified)
            {
                try
                {
                    _activeVrm.Runtime?.SpringBone?.ReconstructSpringBone();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[MiyukiMobileBootstrap] SpringBone reconstruct failed: {ex.Message}");
                }
            }
            UpdateMobileStageColliderPlacement();
        }

        private void UpdateMobileStageColliderPlacement()
        {
            if (_mobileStageCollidersRoot == null) return;
            bool seatedActivity =
                string.Equals(_activity, "SeatedIdle", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_activity, "WorkingFocus", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_activity, "SippingTea", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_activity, "ChatListening", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase);
            bool engaged = _deskChairCollidersEnabled && !_arPassthrough && _activeVrma == null &&
                           string.Equals(_roomStage, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase) &&
                           seatedActivity;
            _mobileStageCollidersRoot.transform.position = engaged ? Vector3.zero : new Vector3(0f, -20f, 0f);
        }

        private static bool TryParseLayerSlot(string raw, out WardrobeLayerSlot slot)
        {
            string norm = (raw ?? string.Empty).Trim().Replace("_", string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
            switch (norm)
            {
                case "eyewear": slot = WardrobeLayerSlot.Eyewear; return true;
                case "headwear": slot = WardrobeLayerSlot.Headwear; return true;
                case "neckwear": slot = WardrobeLayerSlot.Neckwear; return true;
                case "shoulders": slot = WardrobeLayerSlot.Shoulders; return true;
                default: slot = WardrobeLayerSlot.Headwear; return false;
            }
        }

        public void SetSpeechArticulationFrame(string frameJson)
        {
            if (string.IsNullOrWhiteSpace(frameJson) || frameJson.Length > 1024)
            {
                _speechDamper.ClearTarget();
                _speechArticulationExpiry = 0f;
                return;
            }
            try
            {
                var p = JsonUtility.FromJson<MobileSpeechArticulationPayload>(frameJson);
                var frame = new SpeechArticulationFrame
                {
                    JawOpen = p.jo,
                    MouthClose = p.mc,
                    MouthFunnel = p.mf,
                    MouthPucker = p.mp,
                    MouthRollLower = p.mrl,
                    MouthRollUpper = p.mru,
                    MouthPress = p.mpr,
                    MouthStretch = p.mst,
                    MouthSmile = p.msm,
                    MouthLowerDown = p.mld,
                    MouthUpperUp = p.muu,
                    MouthShrugUpper = p.msu,
                    TongueOut = p.to,
                    BrowInnerUp = p.biu,
                    BrowOuterUp = p.bou,
                    CheekSquint = p.cs,
                    BreathInhale = p.br,
                    SyllableStress = p.ss,
                    AudioRms = p.rms,
                    Aa = p.aa,
                    Ih = p.ih,
                    Ou = p.ou,
                    Ee = p.ee,
                    Oh = p.oh
                };
                frame.ClampAll();
                if (frame.IsNearZero())
                {
                    _speechDamper.ClearTarget();
                    _speechArticulationExpiry = 0f;
                }
                else
                {
                    _speechDamper.SetTarget(in frame);
                    _speechArticulationExpiry = 0.35f;
                    _hasSpeechArticulation = true;
                    _activeViseme = null;
                    _visemeWeight = 0f;
                }
            }
            catch (Exception)
            {
                _speechDamper.ClearTarget();
                _speechArticulationExpiry = 0f;
            }
        }

        public void SetViseme(string vowel, float weight)
        {
            if (_hasSpeechArticulation && _speechArticulationExpiry > 0f) return;
            _activeViseme = string.IsNullOrWhiteSpace(vowel) ? null : vowel.Trim().ToLowerInvariant();
            _visemeWeight = Mathf.Clamp01(weight);
        }
        public void SetSpeaking(bool speaking)
        {
            _isSpeaking = speaking;
            if (!speaking)
            {
                _speechDamper.ClearTarget();
                _speechArticulationExpiry = 0f;
                _activeViseme = null;
                _visemeWeight = 0f;
            }
        }
        public void SetListening(bool listening, float intensity) => _isListening = listening;
        public void SetThinking(bool thinking) => _isThinking = thinking;
        public void SetPoseFrozen(bool frozen) => _poseFrozen = frozen;
        public void SetOutline(bool enabled)
        {
            _outlineEnabled = enabled;
            ApplyCurrentRenderStyle();
        }
        public void SetRoomStage(string stage)
        {
            _roomStage = string.IsNullOrWhiteSpace(stage) ? "Cozy Study Desk" : stage.Trim();
            UpdateMobileStageColliderPlacement();
        }
        public void SetRoomRealismBlend(float blend01) => Shader.SetGlobalFloat(RoomRealismBlendId, Mathf.Clamp01(blend01));

        public void SetWorkPeriod(string period)
        {
            _workPeriod = string.IsNullOrWhiteSpace(period) ? "Auto" : period.Trim();
            UpdateAnimeRampTimeBlend();
        }

        public void SetPerformanceTier(string tier)
        {
            string norm = (tier ?? "nominal").Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");
            int targetFps;
            float renderScale;
            bool postFxEnabled;
            float bloomIntensity;

            if (norm == "severe" || norm == "critical" || norm == "emergency" || norm == "shutdown")
            {
                _performanceTier = "severe";
                targetFps = 30;
                renderScale = 0.65f;
                postFxEnabled = false;
                bloomIntensity = 0.0f;
            }
            else if (norm == "moderate_30" || norm == "moderate30" || norm == "moderate_streaming")
            {
                _performanceTier = "moderate_30";
                targetFps = 30;
                renderScale = 0.85f;
                postFxEnabled = true;
                bloomIntensity = 0.18f;
            }
            else if (norm == "moderate")
            {
                _performanceTier = "moderate";
                targetFps = 45;
                renderScale = 0.85f;
                postFxEnabled = true;
                bloomIntensity = 0.18f;
            }
            else
            {
                _performanceTier = "nominal";
                targetFps = 60;
                renderScale = 1.0f;
                postFxEnabled = true;
                bloomIntensity = 0.28f;
            }

            Application.targetFrameRate = targetFps;
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urpAsset)
            {
                urpAsset.renderScale = Mathf.Clamp(renderScale, 0.5f, 1.0f);
            }
            if (mainCamera != null)
            {
                var camData = mainCamera.GetUniversalAdditionalCameraData();
                if (camData != null)
                {
                    camData.renderPostProcessing = postFxEnabled;
                }
            }
            if (_globalVolume == null)
            {
                _globalVolume = FindAnyObjectByType<Volume>();
            }
            if (_globalVolume != null && _globalVolume.profile != null && _globalVolume.profile.TryGet(out Bloom bloom))
            {
                bloom.active = postFxEnabled;
                bloom.intensity.overrideState = true;
                bloom.intensity.value = bloomIntensity;
            }
            if (string.Equals(_performanceTier, "severe", StringComparison.OrdinalIgnoreCase))
            {
                ClearLivePose();
                ReleaseHoloChalkLookAt();
                _holoChalkBoard.ConfigureResolution(512, 320);
            }
            else
            {
                _holoChalkBoard.ConfigureResolution(ChalkBoardTextureRenderer.DefaultWidth, ChalkBoardTextureRenderer.DefaultHeight);
            }
            EnsureSh3ProbeGrid()?.SetThermalPerformanceTier(_performanceTier);
            SyncMobileWeatherParticles();
        }

        private void UpdateAnimeRampTimeBlend()
        {
            string p = (_workPeriod ?? "Auto").Trim().ToLowerInvariant();
            Vector4 weights;
            if (p == "morning" || p == "noon" || p == "day")
            {
                weights = new Vector4(1f, 0f, 0f, 0f);
            }
            else if (p == "sunset")
            {
                weights = new Vector4(0f, 1f, 0f, 0f);
            }
            else if (p == "night")
            {
                weights = new Vector4(0f, 0f, 1f, 0f);
            }
            else
            {
                string env = (_environmentPreset ?? "Studio Dark").Trim().ToLowerInvariant();
                if (env == "daylight sun" || env == "ar desk mode")
                {
                    weights = new Vector4(1f, 0f, 0f, 0f);
                }
                else if (env == "sunset warmth")
                {
                    weights = new Vector4(0f, 1f, 0f, 0f);
                }
                else
                {
                    weights = new Vector4(0f, 0f, 1f, 0f);
                }
            }
            Shader.SetGlobalVector(RampTimeBlendId, weights);
        }

        public void SetLiveliness(string preset)
        {
            string p = (preset ?? "natural").Trim().ToLowerInvariant();
            _livelinessScale = p == "calm" ? 0.5f : (p == "expressive" ? 1.45f : 1.0f);
        }

        public void SetLookAtTarget(float normX, float normY, bool active)
        {
            _holoChalkOwnsLookAt = false;
            _holoChalkLookTimer = 0f;
            _lookAtNorm = new Vector2(Mathf.Clamp(normX, -1f, 1f), Mathf.Clamp(normY, -1f, 1f));
            _lookAtActive = active;
        }

        public void SetCameraPreset(string preset)
        {
            string p = (preset ?? "upper").Trim().ToLowerInvariant();
            _camYaw = 0f;
            if (p == "face")
            {
                _camTarget = new Vector3(0f, 1.38f, 0f);
                _camDistance = 0.88f;
                _camPitch = 2f;
            }
            else if (p == "full")
            {
                _camTarget = new Vector3(0f, 0.88f, 0f);
                _camDistance = 2.65f;
                _camPitch = 7f;
            }
            else
            {
                _camTarget = new Vector3(0f, 1.22f, 0f);
                _camDistance = 1.62f;
                _camPitch = 5f;
            }
        }

        public void SetRenderStyle(string style)
        {
            _renderStyle = AvatarStyleProfileHelper.NormalizeMode(style);
            ApplyCurrentRenderStyle();
        }

        public void SetArPassthrough(bool enabled)
        {
            _arPassthrough = enabled;
            if (enabled) ClearLivePose();
            else
            {
                CancelArWalk(resetPosition: true);
                ClearArDepthSurface();
            }
            if (mainCamera != null)
            {
                mainCamera.clearFlags = CameraClearFlags.SolidColor;
                mainCamera.backgroundColor = enabled ? new Color(0f, 0f, 0f, 0f) : ResolveBackgroundColor(_environmentPreset);
            }
            if (stageRoot != null)
            {
                stageRoot.SetActive(!enabled);
            }
            if (!enabled)
            {
                ApplyPresetLighting(_environmentPreset);
                EnsureSh3ProbeGrid()?.SetArLightEstimate(false, 0f, Color.white);
                if (_moodWeatherActive)
                {
                    EnsureSh3ProbeGrid()?.SetExternalBounceTint(_moodWeatherTint, 0.72f);
                }
            }
            UpdateMobileStageColliderPlacement();
            SyncMobileWeatherParticles();
            _holoChalkBoard.SyncVisibility(IsHoloChalkBlocked(), _arPassthrough, _activeVrma != null, null, 0f);
        }

        public void ApplyEnvironmentPreset(string preset)
        {
            _environmentPreset = string.IsNullOrWhiteSpace(preset) ? "Studio Dark" : preset.Trim();
            if (_environmentPreset.Equals("AR Desk Mode", StringComparison.OrdinalIgnoreCase))
            {
                SetArPassthrough(true);
                UpdateAnimeRampTimeBlend();
                return;
            }
            SetArPassthrough(false);
            Color bg = ResolveBackgroundColor(_environmentPreset);
            if (mainCamera != null)
            {
                mainCamera.clearFlags = CameraClearFlags.SolidColor;
                mainCamera.backgroundColor = bg;
            }
            ApplyPresetLighting(_environmentPreset);
            UpdateAnimeRampTimeBlend();
        }

        public void SetArLightEstimate(float luxNorm, float r, float g, float b)
        {
            _arLightLux = Mathf.Clamp01(luxNorm);
            _arLightTint = new Color(Mathf.Clamp(r, 0.75f, 1.25f), Mathf.Clamp(g, 0.75f, 1.25f), Mathf.Clamp(b, 0.75f, 1.25f));
            if (_arPassthrough && keyLight != null)
            {
                keyLight.intensity = Mathf.Lerp(0.75f, 1.85f, _arLightLux);
                keyLight.color = _arLightTint;
            }
            EnsureSh3ProbeGrid()?.SetArLightEstimate(_arPassthrough, _arLightLux, _arLightTint);
        }

        [Serializable]
        private sealed class MobileRealityLockPayload
        {
            public bool active;
            public float r = 1f;
            public float g = 1f;
            public float b = 1f;
            public float weight = 0f;
        }

        public void SetRealityLockStateJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                EnsureSh3ProbeGrid()?.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, Color.white, 0f);
                return;
            }
            try
            {
                var p = JsonUtility.FromJson<MobileRealityLockPayload>(json);
                if (p == null || !p.active)
                {
                    EnsureSh3ProbeGrid()?.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, Color.white, 0f);
                    return;
                }
                Color clamped = LumenMirrorLightMath.ClampExternalBounceTint(new Color(p.r, p.g, p.b, 1f));
                float w = float.IsFinite(p.weight) ? Mathf.Clamp01(p.weight) : 0.75f;
                EnsureSh3ProbeGrid()?.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, clamped, w);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Malformed Reality Lock JSON: {ex.Message}");
            }
        }

        [Serializable]
        [Preserve]
        private sealed class MobileDeskWindow3DPayload
        {
            public bool active;
            public int mode;
            public float dx;
            public float dy;
            public float dz = DeskWindow3DSolver.DefaultNominalDistanceMeters;
            public float ipdMm = 50f;
        }

        public void SetDeskWindow3DStateJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                ClearDeskWindow3D();
                return;
            }
            try
            {
                var p = JsonUtility.FromJson<MobileDeskWindow3DPayload>(json);
                if (p == null || !p.active || p.mode <= 0)
                {
                    ClearDeskWindow3D();
                    return;
                }
                _deskWindowActive = true;
                _deskWindowMode = Mathf.Clamp(p.mode, 1, 4);
                _deskWindowDx = DeskWindow3DSolver.SanitizeFinite(p.dx, -DeskWindow3DSolver.MaxHeadOffsetXMeters, DeskWindow3DSolver.MaxHeadOffsetXMeters, 0f);
                _deskWindowDy = DeskWindow3DSolver.SanitizeFinite(p.dy, -DeskWindow3DSolver.MaxHeadOffsetYMeters, DeskWindow3DSolver.MaxHeadOffsetYMeters, 0f);
                _deskWindowDz = DeskWindow3DSolver.SanitizeFinite(p.dz, DeskWindow3DSolver.MinEyeDistanceMeters, DeskWindow3DSolver.MaxEyeDistanceMeters, DeskWindow3DSolver.DefaultNominalDistanceMeters);
                UpdateCameraTransform();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Malformed DeskWindow3D JSON: {ex.Message}");
            }
        }

        public void ClearDeskWindow3D()
        {
            _deskWindowActive = false;
            _deskWindowMode = 0;
            _deskWindowDx = 0f;
            _deskWindowDy = 0f;
            _deskWindowDz = DeskWindow3DSolver.DefaultNominalDistanceMeters;
            if (mainCamera != null && _deskWindowProjectionApplied)
            {
                mainCamera.ResetProjectionMatrix();
            }
            _deskWindowProjectionApplied = false;
            UpdateCameraTransform();
        }

        public async Task LoadVrmaDanceAsync(string filePath, string displayName, bool loop)
        {
            string validated = ValidateLocalFilePath(filePath, ".vrma");
            if (validated == null)
            {
                _bridge?.NotifyVrmaDanceError("Rejected invalid or missing .vrma dance path.");
                return;
            }
            CancellationToken ct = BeginNewVrmaLoadToken();
            CancelArWalk(resetPosition: true);
            try
            {
                VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(validated, ct);
                if (ct.IsCancellationRequested || this == null)
                {
                    clip?.Dispose();
                    return;
                }
                ClearLivePose();
                DisposeActiveVrma();
                _activeVrma = clip;
                _vrmaLoop = loop;
                _vrmaTime = 0f;
                _vrmaDisplayName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileNameWithoutExtension(validated) : displayName;
                UpdateMobileStageColliderPlacement();
                _holoChalkBoard.SyncVisibility(IsHoloChalkBlocked(), _arPassthrough, _activeVrma != null, null, 0f);
                _bridge?.NotifyVrmaDanceStateChanged(true, _vrmaDisplayName);
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer VRMA load or stop
            }
            catch (Exception ex)
            {
                if (this != null) _bridge?.NotifyVrmaDanceError($"VRMA load failed: {ex.Message}");
            }
        }

        public void StopVrmaDance()
        {
            CancelVrmaLoad();
            DisposeActiveVrma();
            RestoreRestPose();
            UpdateMobileStageColliderPlacement();
            SyncMobileWeatherParticles();
            _holoChalkBoard.SyncVisibility(IsHoloChalkBlocked(), _arPassthrough, _activeVrma != null, null, 0f);
            _bridge?.NotifyVrmaDanceStateChanged(false, string.Empty);
        }

        public void SetVrmaDanceSpeed(float speed) => _vrmaSpeed = Mathf.Clamp(speed, 0.25f, 2.0f);

        public void CaptureSnapshot(int maxDim, float quality)
        {
            StartCoroutine(CaptureSnapshotCoroutine(Mathf.Clamp(maxDim, 128, 1920), Mathf.Clamp(quality, 0.3f, 0.98f)));
        }

        private IEnumerator CaptureSnapshotCoroutine(int maxDim, float quality)
        {
            bool wasDeskWindowApplied = _deskWindowProjectionApplied;
            if (wasDeskWindowApplied)
            {
                _deskWindowSuspendedForSnapshot = true;
                UpdateCameraTransform();
            }
            yield return new WaitForEndOfFrame();
            int srcW = Screen.width;
            int srcH = Screen.height;
            if (srcW <= 0 || srcH <= 0)
            {
                if (wasDeskWindowApplied)
                {
                    _deskWindowSuspendedForSnapshot = false;
                    UpdateCameraTransform();
                }
                _bridge?.NotifySnapshotCaptured(string.Empty, 0, 0, _roomStage, _emotion, _gesture, _poseFrozen);
                yield break;
            }

            Texture2D rawTex = new Texture2D(srcW, srcH, TextureFormat.RGB24, false);
            Texture2D exportTex = rawTex;
            RenderTexture downRt = null;
            RenderTexture prevActive = null;
            try
            {
                rawTex.ReadPixels(new Rect(0, 0, srcW, srcH), 0, 0, false);
                rawTex.Apply(false, false);

                int outW = srcW;
                int outH = srcH;
                int maxSrc = Mathf.Max(srcW, srcH);
                if (maxSrc > maxDim)
                {
                    float scale = maxDim / (float)maxSrc;
                    outW = Mathf.Max(16, Mathf.RoundToInt(srcW * scale));
                    outH = Mathf.Max(16, Mathf.RoundToInt(srcH * scale));
                    downRt = RenderTexture.GetTemporary(outW, outH, 0, RenderTextureFormat.ARGB32);
                    Graphics.Blit(rawTex, downRt);
                    prevActive = RenderTexture.active;
                    RenderTexture.active = downRt;
                    exportTex = new Texture2D(outW, outH, TextureFormat.RGB24, false);
                    exportTex.ReadPixels(new Rect(0, 0, outW, outH), 0, 0, false);
                    exportTex.Apply(false, false);
                    RenderTexture.active = prevActive;
                }

                byte[] jpg = exportTex.EncodeToJPG(Mathf.RoundToInt(quality * 100f));
                string dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(jpg);
                _bridge?.NotifySnapshotCaptured(dataUrl, outW, outH, _roomStage, _emotion, _gesture, _poseFrozen);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Snapshot capture failed: {ex.Message}");
                _bridge?.NotifySnapshotCaptured(string.Empty, 0, 0, _roomStage, _emotion, _gesture, _poseFrozen);
            }
            finally
            {
                if (downRt != null)
                {
                    if (RenderTexture.active == downRt) RenderTexture.active = prevActive;
                    RenderTexture.ReleaseTemporary(downRt);
                }
                if (exportTex != null && exportTex != rawTex) Destroy(exportTex);
                if (rawTex != null) Destroy(rawTex);
                if (wasDeskWindowApplied)
                {
                    _deskWindowSuspendedForSnapshot = false;
                    UpdateCameraTransform();
                }
            }
        }

        private void RestoreRestPose()
        {
            foreach (var kvp in _restLocalRotations)
            {
                if (_humanoidBones.TryGetValue(kvp.Key, out Transform tf) && tf != null)
                {
                    tf.localRotation = kvp.Value;
                }
            }
            if (_hipsBone != null)
            {
                _hipsBone.localPosition = _hipsRestLocalPos;
            }
        }

        private void DisposeActiveVrma()
        {
            if (_activeVrma != null)
            {
                _activeVrma.Dispose();
                _activeVrma = null;
            }
            _vrmaExprBuffer.Clear();
            _vrmaDisplayName = string.Empty;
            _vrmaTime = 0f;
        }

        private void DisposeActiveVrm(bool clearModularLayers = true)
        {
            HideMobileTeacupIfSuppressed();
            if (_mobileTeacupProp != null)
            {
                Destroy(_mobileTeacupProp);
                _mobileTeacupProp = null;
            }
            if (_mobileTeacupMat != null)
            {
                Destroy(_mobileTeacupMat);
                _mobileTeacupMat = null;
            }
            ClearLivePose();
            ClearSleepSanctuaryState();
            _speechDamper.Reset();
            _hasSpeechArticulation = false;
            _speechArticulationExpiry = 0f;
            _activeViseme = null;
            _visemeWeight = 0f;
            if (clearModularLayers)
            {
                _modularLayers.ClearAllLayers();
            }
            _fabricStudio.RebindAvatarRoot(null, _resolvedRenderProfile);
            if (_activeVrm != null)
            {
                Destroy(_activeVrm.gameObject);
                _activeVrm = null;
                _avatarRoot = null;
                _headBone = null;
                _hipsBone = null;
                _humanoidBones.Clear();
                _restLocalRotations.Clear();
                _restWorldRotations.Clear();
            }
        }

        private static Color ResolveBackgroundColor(string preset)
        {
            switch ((preset ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "daylight sun": return new Color(0.18f, 0.24f, 0.34f, 1f);
                case "sunset warmth": return new Color(0.19f, 0.12f, 0.16f, 1f);
                case "midnight neon": return new Color(0.05f, 0.06f, 0.14f, 1f);
                default: return new Color(0.04f, 0.06f, 0.11f, 1f);
            }
        }

        private void ApplyPresetLighting(string preset)
        {
            string norm = (preset ?? string.Empty).Trim().ToLowerInvariant();
            Color centerCol, midCol, outerCol;
            if (keyLight != null)
            {
                switch (norm)
                {
                    case "daylight sun":
                        keyLight.color = new Color(1.0f, 0.98f, 0.94f);
                        keyLight.intensity = 1.55f;
                        if (rimLight != null) rimLight.color = new Color(0.86f, 0.94f, 1.0f);
                        break;
                    case "sunset warmth":
                        keyLight.color = new Color(1.0f, 0.78f, 0.62f);
                        keyLight.intensity = 1.45f;
                        if (rimLight != null) rimLight.color = new Color(1.0f, 0.68f, 0.80f);
                        break;
                    case "midnight neon":
                        keyLight.color = new Color(0.76f, 0.86f, 1.0f);
                        keyLight.intensity = 1.25f;
                        if (rimLight != null) rimLight.color = new Color(0.95f, 0.55f, 1.0f);
                        break;
                    default:
                        keyLight.color = new Color(1.0f, 0.96f, 0.92f);
                        keyLight.intensity = 1.35f;
                        if (rimLight != null) rimLight.color = new Color(0.95f, 0.88f, 1.0f);
                        break;
                }
            }

            switch (norm)
            {
                case "daylight sun":
                    centerCol = new Color(0.28f, 0.38f, 0.54f, 1f);
                    midCol = new Color(0.18f, 0.25f, 0.38f, 1f);
                    outerCol = new Color(0.10f, 0.14f, 0.24f, 1f);
                    break;
                case "sunset warmth":
                    centerCol = new Color(0.32f, 0.19f, 0.24f, 1f);
                    midCol = new Color(0.20f, 0.12f, 0.18f, 1f);
                    outerCol = new Color(0.09f, 0.06f, 0.12f, 1f);
                    break;
                case "midnight neon":
                    centerCol = new Color(0.12f, 0.14f, 0.30f, 1f);
                    midCol = new Color(0.06f, 0.07f, 0.18f, 1f);
                    outerCol = new Color(0.02f, 0.03f, 0.09f, 1f);
                    break;
                default:
                    centerCol = new Color(0.10f, 0.14f, 0.24f, 1f);
                    midCol = new Color(0.05f, 0.08f, 0.15f, 1f);
                    outerCol = new Color(0.02f, 0.03f, 0.07f, 1f);
                    break;
            }
            if (_backdropMat != null)
            {
                if (_backdropMat.HasProperty("_CenterColor")) _backdropMat.SetColor("_CenterColor", centerCol);
                if (_backdropMat.HasProperty("_MidColor")) _backdropMat.SetColor("_MidColor", midCol);
                if (_backdropMat.HasProperty("_OuterColor")) _backdropMat.SetColor("_OuterColor", outerCol);
                if (_backdropMat.HasProperty("_BaseColor")) _backdropMat.SetColor("_BaseColor", midCol);
            }
        }

        [Serializable]
        private sealed class MobileArDepthSurfaceDto
        {
            public bool active;
            public float surfaceHeightY;
            public float normalX;
            public float normalY = 1f;
            public float normalZ;
            public float confidence01;
        }

        public void WalkToArPoint(float worldX, float worldZ)
        {
            if (!_arPassthrough || _poseFrozen || _activeVrma != null || _isLivePoseActive ||
                string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase))
            {
                CancelArWalk(resetPosition: !_arPassthrough);
                return;
            }
            float clampedX = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(worldX, 0f), -1.2f, 1.2f);
            float clampedZ = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(worldZ, 0f), -0.8f, 0.8f);
            _mobileArWalkTarget = new Vector3(clampedX, _mobileArSurfaceHeightY, clampedZ);
            _mobileArWalkActive = true;
        }

        public void CancelArWalk(bool resetPosition = false)
        {
            _mobileArWalkActive = false;
            _mobileArWalkSpeed = 0f;
            _mobileArWalkBlend = 0f;
            _mobileMotionMatcher.Reset();
            if (resetPosition && _avatarRoot != null)
            {
                _avatarRoot.position = Vector3.zero;
                _avatarRoot.rotation = Quaternion.identity;
            }
            RestoreLocomotionBonesToRest();
        }

        public void SetArDepthSurfaceJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                ClearArDepthSurface();
                return;
            }
            try
            {
                MobileArDepthSurfaceDto dto = JsonUtility.FromJson<MobileArDepthSurfaceDto>(json);
                if (dto == null || !dto.active || dto.confidence01 <= 0.05f)
                {
                    ClearArDepthSurface();
                    return;
                }
                _mobileArSurfaceHeightY = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(dto.surfaceHeightY, 0f), -0.35f, 0.35f);
                Vector3 n = MotionMatchingConstants.SanitizeVector(new Vector3(dto.normalX, dto.normalY, dto.normalZ), Vector3.up);
                if (n.sqrMagnitude < 1e-6f) n = Vector3.up;
                else n.Normalize();
                if (n.y < 0f) n = -n;
                _mobileArSurfaceNormal = n;
                _mobileArSurfaceConfidence01 = Mathf.Clamp01(MotionMatchingConstants.SanitizeFinite(dto.confidence01, 0f));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Malformed AR depth surface JSON: {ex.Message}");
            }
        }

        public void ClearArDepthSurface()
        {
            _mobileArSurfaceHeightY = 0f;
            _mobileArSurfaceNormal = Vector3.up;
            _mobileArSurfaceConfidence01 = 0f;
        }

        [Serializable]
        [Preserve]
        private sealed class MobileCinemaCameraPayload
        {
            public float beat;
            public float[] position;
            public float[] target;
            public float fov = 30f;
            public float rollDeg;
        }

        public void EvaluateCinemaCameraJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return;
            if (string.Equals(_activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var p = JsonUtility.FromJson<MobileCinemaCameraPayload>(json);
                if (p == null) return;
                if (!_cinemaCameraActive && mainCamera != null)
                {
                    _savedCamFov = mainCamera.fieldOfView;
                }
                if (p.position != null && p.position.Length >= 3)
                {
                    _cinemaCamPos = new Vector3(
                        (!float.IsNaN(p.position[0]) && !float.IsInfinity(p.position[0])) ? p.position[0] : 0f,
                        (!float.IsNaN(p.position[1]) && !float.IsInfinity(p.position[1])) ? p.position[1] : 1.25f,
                        (!float.IsNaN(p.position[2]) && !float.IsInfinity(p.position[2])) ? p.position[2] : 2.4f);
                }
                if (p.target != null && p.target.Length >= 3)
                {
                    _cinemaCamTarget = new Vector3(
                        (!float.IsNaN(p.target[0]) && !float.IsInfinity(p.target[0])) ? p.target[0] : 0f,
                        (!float.IsNaN(p.target[1]) && !float.IsInfinity(p.target[1])) ? p.target[1] : 1.0f,
                        (!float.IsNaN(p.target[2]) && !float.IsInfinity(p.target[2])) ? p.target[2] : 0f);
                }
                _cinemaCamFov = (!float.IsNaN(p.fov) && !float.IsInfinity(p.fov)) ? Mathf.Clamp(p.fov, 12f, 95f) : 30f;
                _cinemaCamRollDeg = (!float.IsNaN(p.rollDeg) && !float.IsInfinity(p.rollDeg)) ? Mathf.Clamp(p.rollDeg, -45f, 45f) : 0f;
                _cinemaCameraActive = true;
                UpdateCameraTransform();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Malformed cinema camera JSON: {ex.Message}");
            }
        }

        public void ClearCinemaCamera()
        {
            if (_cinemaCameraActive)
            {
                _cinemaCameraActive = false;
                if (mainCamera != null) mainCamera.fieldOfView = _savedCamFov;
                UpdateCameraTransform();
            }
            RestoreCinemaExposureBias();
        }

        public void SetCinemaExposureBias(float ev)
        {
            float safeEv = (!float.IsNaN(ev) && !float.IsInfinity(ev)) ? Mathf.Clamp(ev, -3.0f, 3.0f) : 0f;
            if (Mathf.Abs(safeEv) < 1e-4f)
            {
                RestoreCinemaExposureBias();
                return;
            }
            if (_globalVolume != null && _globalVolume.profile != null &&
                _globalVolume.profile.TryGet(out ColorAdjustments ca) && ca != null)
            {
                if (!_hasSavedCinemaExposure)
                {
                    _savedCinemaExpActive = ca.active;
                    _savedCinemaExpOverride = ca.postExposure.overrideState;
                    _savedCinemaExpValue = ca.postExposure.value;
                    _hasSavedCinemaExposure = true;
                }
                ca.active = true;
                ca.postExposure.Override((_savedCinemaExpOverride ? _savedCinemaExpValue : 0f) + safeEv);
            }
        }

        private void RestoreCinemaExposureBias()
        {
            if (!_hasSavedCinemaExposure) return;
            _hasSavedCinemaExposure = false;
            if (_globalVolume != null && _globalVolume.profile != null &&
                _globalVolume.profile.TryGet(out ColorAdjustments ca) && ca != null)
            {
                ca.postExposure.overrideState = _savedCinemaExpOverride;
                ca.postExposure.value = _savedCinemaExpValue;
                ca.active = _savedCinemaExpActive;
            }
        }

        private void StepMobileArMotionMatchedWalk(float dt)
        {
            if (_avatarRoot == null) return;
            float safeDt = Mathf.Clamp(dt, 0f, 0.08f);
            Vector3 cur = _avatarRoot.position;
            Vector3 delta = new Vector3(_mobileArWalkTarget.x - cur.x, 0f, _mobileArWalkTarget.z - cur.z);
            float dist = delta.magnitude;
            if (dist <= 0.03f)
            {
                _avatarRoot.position = new Vector3(_mobileArWalkTarget.x, _mobileArSurfaceHeightY, _mobileArWalkTarget.z);
                _mobileArWalkActive = false;
                _mobileArWalkSpeed = 0f;
                _mobileArWalkBlend = 0f;
                _mobileMotionMatcher.Reset();
                RestoreLocomotionBonesToRest();
                return;
            }

            Vector3 dir = delta / dist;
            float wantYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            float curYaw = _avatarRoot.eulerAngles.y;
            float nextYaw = Mathf.MoveTowardsAngle(curYaw, wantYaw, 360f * safeDt);
            float yawRateRad = safeDt > 1e-4f ? (Mathf.DeltaAngle(curYaw, nextYaw) * Mathf.Deg2Rad / safeDt) : 0f;
            _avatarRoot.rotation = Quaternion.Euler(0f, nextYaw, 0f);

            float align = Mathf.Max(0.28f, Mathf.Cos(Mathf.Min(Mathf.PI * 0.5f, Mathf.Abs(Mathf.DeltaAngle(nextYaw, wantYaw)) * Mathf.Deg2Rad)));
            float goalSpd = Mathf.Lerp(0.30f, 0.72f, Mathf.Clamp01(dist / 0.35f)) * align;
            _mobileArWalkSpeed = Mathf.Lerp(_mobileArWalkSpeed, goalSpd, 1f - Mathf.Exp(-10f * safeDt));
            float step = Mathf.Min(dist, _mobileArWalkSpeed * safeDt);
            _avatarRoot.position = new Vector3(cur.x + dir.x * step, _mobileArSurfaceHeightY, cur.z + dir.z * step);
            _mobileArWalkBlend = Mathf.Lerp(_mobileArWalkBlend, Mathf.Clamp01(dist / 0.14f), 1f - Mathf.Exp(-12f * safeDt));

            _mobileMotionMatcher.Step(safeDt, new Vector2(0f, _mobileArWalkSpeed), yawRateRad);
            Vector3 localSurfaceNormal = Quaternion.Inverse(_avatarRoot.rotation) * _mobileArSurfaceNormal;
            SurfaceContactIkSolver.ComputeSurfaceContactMetrics(
                rootY: 0f,
                leftSurfaceY: _mobileArSurfaceHeightY,
                rightSurfaceY: _mobileArSurfaceHeightY,
                surfaceNormal: localSurfaceNormal,
                weight: _mobileArSurfaceConfidence01 > 0.05f ? _mobileArWalkBlend : 0f,
                out float pelvisDrop,
                out float slopePitchDeg,
                out float slopeRollDeg);
            float slopeMag = Mathf.Sqrt(slopePitchDeg * slopePitchDeg + slopeRollDeg * slopeRollDeg);
            if (slopeMag > MotionMatchingConstants.MaxAnkleSlopeDeg)
            {
                float s = MotionMatchingConstants.MaxAnkleSlopeDeg / slopeMag;
                slopePitchDeg *= s;
                slopeRollDeg *= s;
            }

            if (_hipsBone != null)
            {
                Vector3 hp = _hipsRestLocalPos + _mobileMotionMatcher.CurrentHipsOffset * _mobileArWalkBlend;
                hp.y = Mathf.Max(0.35f, hp.y + pelvisDrop);
                _hipsBone.localPosition = hp;
            }

            Quaternion[] rots = _mobileMotionMatcher.CurrentBoneDeltaRotations;
            for (int i = 0; i < MotionMatchingConstants.BoneCount; i++)
            {
                HumanBodyBones bid = MotionMatchingConstants.LocomotionBones[i];
                if (!_humanoidBones.TryGetValue(bid, out Transform tf) || tf == null) continue;
                if (!_restLocalRotations.TryGetValue(bid, out Quaternion restLocal)) continue;
                Quaternion qDelta = Quaternion.Slerp(Quaternion.identity, rots[i], _mobileArWalkBlend);
                if ((bid == HumanBodyBones.LeftFoot || bid == HumanBodyBones.RightFoot) && _mobileArSurfaceConfidence01 > 0.05f)
                {
                    qDelta = Quaternion.Normalize(Quaternion.Euler(slopePitchDeg, 0f, slopeRollDeg) * qDelta);
                }
                if (_restWorldRotations.TryGetValue(bid, out Quaternion initWorld))
                {
                    Quaternion localDelta = Quaternion.Inverse(initWorld) * qDelta * initWorld;
                    tf.localRotation = Quaternion.Normalize(restLocal * localDelta);
                }
                else
                {
                    tf.localRotation = Quaternion.Normalize(restLocal * qDelta);
                }
            }
        }

        private void RestoreLocomotionBonesToRest()
        {
            for (int i = 0; i < MotionMatchingConstants.BoneCount; i++)
            {
                HumanBodyBones bid = MotionMatchingConstants.LocomotionBones[i];
                if (_humanoidBones.TryGetValue(bid, out Transform tf) && tf != null &&
                    _restLocalRotations.TryGetValue(bid, out Quaternion restLocal))
                {
                    tf.localRotation = restLocal;
                }
            }
            if (_hipsBone != null) _hipsBone.localPosition = _hipsRestLocalPos;
        }

        private static ExpressionPreset MapEmotionPreset(string emotion)
        {
            switch (emotion)
            {
                case "happy": return ExpressionPreset.happy;
                case "angry": return ExpressionPreset.angry;
                case "sad": return ExpressionPreset.sad;
                case "relaxed": return ExpressionPreset.relaxed;
                case "surprised": return ExpressionPreset.surprised;
                default: return ExpressionPreset.neutral;
            }
        }

        private static ExpressionPreset? MapVisemePreset(string vowel)
        {
            switch (vowel)
            {
                case "aa": return ExpressionPreset.aa;
                case "ih": return ExpressionPreset.ih;
                case "ou": return ExpressionPreset.ou;
                case "ee": return ExpressionPreset.ee;
                case "oh": return ExpressionPreset.oh;
                default: return null;
            }
        }

        private static string ValidateLocalFilePath(string rawPath, params string[] allowedExts)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || rawPath.Contains("..")) return null;
            try
            {
                string full = Path.GetFullPath(rawPath.Trim());
                bool extOk = false;
                for (int i = 0; i < allowedExts.Length; i++)
                {
                    if (full.EndsWith(allowedExts[i], StringComparison.OrdinalIgnoreCase))
                    {
                        extOk = true;
                        break;
                    }
                }
                if (!extOk || !File.Exists(full)) return null;
                return full;
            }
            catch
            {
                return null;
            }
        }

        private static int CountTriangles(GameObject root)
        {
            int total = 0;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh mesh = smr.sharedMesh;
                if (mesh == null) continue;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    total += (int)(mesh.GetIndexCount(s) / 3u);
                }
            }
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = mf.sharedMesh;
                if (mesh == null) continue;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    total += (int)(mesh.GetIndexCount(s) / 3u);
                }
            }
            return total;
        }

        private static int CountShapeKeys(GameObject root, Vrm10Instance instance)
        {
            int blendShapes = 0;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh != null) blendShapes += smr.sharedMesh.blendShapeCount;
            }
            return blendShapes > 0 ? blendShapes : CountExpressions(instance);
        }

        private static int CountExpressions(Vrm10Instance instance)
        {
            if (instance?.Vrm?.Expression?.Clips == null) return 0;
            int count = 0;
            foreach (var _ in instance.Vrm.Expression.Clips) count++;
            return count;
        }

        private static int CountMaterials(GameObject root)
        {
            var unique = new HashSet<Material>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.sharedMaterials == null) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m != null) unique.Add(m);
                }
            }
            return unique.Count;
        }
    }
}

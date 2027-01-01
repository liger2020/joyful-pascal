using System;
using System.Collections.Generic;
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
    /// Thin MonoBehaviour lifecycle owner, VRM loader, and MiyukiMobileBridge command router
    /// backed by 6 cohesive plain-C# subsystems under Assets/Scripts/Subsystems/.
    /// </summary>
    [Preserve]
    [DisallowMultipleComponent]
    public sealed class MiyukiMobileBootstrap : MonoBehaviour
    {
        private const string BundledVrmRelativePath = "models/shiba_miyuki.vrm";
        public const int MaxVrmFileBytes = 100 * 1024 * 1024;
        private static string _cachedAndroidFilesDir;

        [Header("Scene Rig References (auto-created if null)")]
        [SerializeField] private Camera mainCamera;
        [SerializeField] private Light keyLight;
        [SerializeField] private Light fillLight;
        [SerializeField] private Light rimLight;
        [SerializeField] private GameObject stageRoot;
        [SerializeField] private Shader holoChalkUnlitShader;

        private readonly Dictionary<HumanBodyBones, Quaternion> _restWorldRotations = new Dictionary<HumanBodyBones, Quaternion>(64);
        private readonly LiveFabricStudioController _fabricStudio = new LiveFabricStudioController();
        private readonly ModularWardrobeLayerManager _modularLayers = new ModularWardrobeLayerManager();
        private readonly MiyukiHoloChalkBoardController _holoChalkBoard = new MiyukiHoloChalkBoardController();

        private CancellationTokenSource _loadCts;
        private string _activeModelFileName = "shiba_miyuki.vrm";
        private string _renderStyle = AvatarStyleProfileHelper.ModeAuto;
        private bool _outlineEnabled = true;

        // ---- Internal State & Subsystem Accessors ----
        internal Camera MainCamera { get => mainCamera; set => mainCamera = value; }
        internal Light KeyLight { get => keyLight; set => keyLight = value; }
        internal Light FillLight { get => fillLight; set => fillLight = value; }
        internal Light RimLight { get => rimLight; set => rimLight = value; }
        internal GameObject StageRoot { get => stageRoot; set => stageRoot = value; }
        internal Volume GlobalVolume { get; private set; }
        internal MiyukiMobileBridge Bridge { get; private set; }

        internal Vrm10Instance ActiveVrm { get; private set; }
        internal Transform AvatarRoot { get; private set; }
        internal Transform HeadBone { get; private set; }
        internal Transform HipsBone { get; private set; }
        internal float HipsRestHeight { get; private set; } = 0.85f;
        internal Vector3 HipsRestLocalPos { get; private set; }
        internal Quaternion HeadRestLocalRot { get; private set; } = Quaternion.identity;
        internal Dictionary<HumanBodyBones, Transform> HumanoidBones { get; } = new Dictionary<HumanBodyBones, Transform>(64);
        internal Dictionary<HumanBodyBones, Quaternion> RestLocalRotations { get; } = new Dictionary<HumanBodyBones, Quaternion>(64);
        internal Dictionary<HumanBodyBones, Quaternion> RestWorldRotations => _restWorldRotations;

        internal ResolvedAvatarRenderProfile ResolvedRenderProfile { get; private set; } = ResolvedAvatarRenderProfile.AnimeToon;
        internal LookDevShaderLabProfile ActiveLookDevProfile { get; set; } = LookDevShaderLabPresetCatalog.CreateCalibratedDefault();
        internal string Activity { get; private set; } = "SeatedIdle";
        internal bool IsAsmrHeadRest => string.Equals(Activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase);
        internal string PerformanceTier { get; private set; } = "nominal";
        internal bool IsSevereThermalTier => string.Equals(PerformanceTier, "severe", StringComparison.OrdinalIgnoreCase);
        internal bool PoseFrozen { get; private set; }

        internal MobileFacialAndLipSyncSubsystem Facial { get; private set; }
        internal MobileLivePoseAndVrmaSubsystem LivePoseAndVrma { get; private set; }
        internal MobileStageEnvironmentAndWeatherSubsystem StageEnv { get; private set; }
        internal MobileCameraAndCinemaSubsystem CameraAndCinema { get; private set; }
        internal MobileWardrobeAndColliderSubsystem Wardrobe { get; private set; }
        internal MobileArWalkAndDepthSubsystem ArWalkAndDepth { get; private set; }

        internal Volume EnsureGlobalVolume()
        {
            if (GlobalVolume == null) GlobalVolume = FindAnyObjectByType<Volume>();
            return GlobalVolume;
        }

        // ---- Unity Lifecycle ----

        private void Awake()
        {
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            Bridge = GetComponent<MiyukiMobileBridge>();
            GlobalVolume = FindAnyObjectByType<Volume>();

            Facial = new MobileFacialAndLipSyncSubsystem(this);
            LivePoseAndVrma = new MobileLivePoseAndVrmaSubsystem(this);
            StageEnv = new MobileStageEnvironmentAndWeatherSubsystem(this);
            CameraAndCinema = new MobileCameraAndCinemaSubsystem(this);
            Wardrobe = new MobileWardrobeAndColliderSubsystem(this, _fabricStudio, _modularLayers, _holoChalkBoard);
            ArWalkAndDepth = new MobileArWalkAndDepthSubsystem(this);

            StageEnv.EnsureRigAndCamera();
            ApplyEnvironmentPreset(StageEnv.EnvironmentPreset);
            SetCameraPreset("upper");
        }

        private void Start()
        {
            StageEnv.EnsureSh3ProbeGrid();
            Bridge?.NotifyBridgeReady();
            _ = LoadBundledMiyukiAsync();
        }

        private void OnDestroy()
        {
            CameraAndCinema?.ClearDeskWindow3D();
            CameraAndCinema?.ClearCinemaCamera();
            CameraAndCinema?.Dispose();
            CancelModelLoad();
            LivePoseAndVrma?.CancelVrmaLoad();
            LivePoseAndVrma?.DisposeActiveVrma();
            DisposeActiveVrm(clearModularLayers: true);
            _holoChalkBoard.Dispose();
            Wardrobe?.Dispose();
            _modularLayers.Dispose();
            _fabricStudio.Dispose();
            StageEnv?.Dispose();
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urpAsset) urpAsset.renderScale = 1.0f;
        }

        private void Update()
        {
            ArWalkAndDepth.HandleTouchOrbitAndTap();
            CameraAndCinema.UpdateCameraTransform();
            Facial.TickGestureTimer(Time.deltaTime);
            Wardrobe.TickHoloChalk(Time.deltaTime);

            if (ActiveVrm == null) return;

            if (!PoseFrozen)
            {
                if (LivePoseAndVrma.IsVrmaActive)
                {
                    ArWalkAndDepth.HideMobileTeacupIfSuppressed();
                    LivePoseAndVrma.StepVrmaPlayback(Time.deltaTime);
                }
                else if (LivePoseAndVrma.IsLivePoseActive)
                {
                    ArWalkAndDepth.HideMobileTeacupIfSuppressed();
                    LivePoseAndVrma.StepLivePosePlayback(Time.deltaTime);
                }
                else if (ArWalkAndDepth.ShouldStepArWalk)
                {
                    ArWalkAndDepth.HideMobileTeacupIfSuppressed();
                    ArWalkAndDepth.StepMobileArMotionMatchedWalk(Time.deltaTime);
                }
                else
                {
                    Facial.UpdateProceduralIdleAndHeadLook(Time.deltaTime);
                    ArWalkAndDepth.UpdateMobileSippingTeaParity(Time.deltaTime, Time.time);
                }
            }

            Facial.UpdateFacialExpressions(Time.deltaTime);
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                CancelArWalk(resetPosition: false);
                ClearLivePose();
                ClearSleepSanctuaryState();
            }
            Wardrobe.OnApplicationPause(paused);
        }

        private void LateUpdate() => Facial.UpdateHeadSdfShaderGlobals();

        // ---- VRM Loader & Skeleton Lifecycle ----

        private CancellationTokenSource BeginNewModelLoadCts()
        {
            CancelModelLoad();
            var cts = new CancellationTokenSource();
            _loadCts = cts;
            return cts;
        }

        private void CancelModelLoad()
        {
            // BP-16: Only cancel & detach here; the owning async method disposes its CTS in finally
            // so Vrm10.LoadBytesAsync never observes a disposed CTS while still reading its token.
            CancellationTokenSource active = _loadCts;
            _loadCts = null;
            if (active == null) return;
            try { active.Cancel(); }
            catch (ObjectDisposedException) { /* Already completed and disposed by owner */ }
        }

        public Task LoadBundledMiyukiAsync() => LoadBundledRelativeAsync(
            BundledVrmRelativePath,
            "shiba_miyuki.vrm",
            "Bundled shiba_miyuki.vrm not found in APK StreamingAssets.",
            "Failed to load bundled Miyuki VRM");

        public async Task LoadModelFromPathAsync(string pathOrToken, string displayName)
        {
            if (string.IsNullOrWhiteSpace(pathOrToken)) return;

            if (pathOrToken.StartsWith("streamingAssets://", StringComparison.OrdinalIgnoreCase))
            {
                string rel = pathOrToken.Substring("streamingAssets://".Length).TrimStart('/');
                if (rel.Contains("..") || (!rel.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase) && !rel.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)))
                {
                    Bridge?.NotifyModelError("Rejected unsafe bundled model path.");
                    return;
                }
                string fileName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileName(rel) : displayName.Trim();
                await LoadBundledRelativeAsync(rel, fileName, $"Bundled model missing: {rel}", "Failed to load bundled model");
                return;
            }

            string validated = ValidateLocalFilePath(pathOrToken, ".vrm", ".glb");
            if (validated == null)
            {
                Bridge?.NotifyModelError("Rejected unsupported or unsafe local model path.");
                return;
            }

            CancellationTokenSource localCts = BeginNewModelLoadCts();
            CancellationToken localCt = localCts.Token;
            try
            {
                // SEC-05: Check file existence, reparse-point safety, and <= 100 MiB size cap BEFORE File.ReadAllBytes.
                var info = new FileInfo(validated);
                if (!info.Exists || PathSecurityHelper.HasReparsePointInPath(validated))
                {
                    Bridge?.NotifyModelError("Rejected missing or symlinked local model file.");
                    return;
                }
                if (info.Length < ModularGlbValidator.GlbHeaderBytes + ModularGlbValidator.ChunkHeaderBytes ||
                    info.Length > MaxVrmFileBytes)
                {
                    Bridge?.NotifyModelError($"Rejected VRM/GLB file outside allowed size bounds (<= {MaxVrmFileBytes / (1024 * 1024)} MiB).");
                    return;
                }

                byte[] bytes = await Task.Run(() => File.ReadAllBytes(validated), localCt);
                if (localCt.IsCancellationRequested || this == null) return;
                string fileName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileName(validated) : displayName.Trim();
                await LoadVrmBytesInternalAsync(bytes, fileName, localCt);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (this != null) Bridge?.NotifyModelError($"Failed to read VRM: {ex.Message}");
            }
            finally
            {
                if (ReferenceEquals(_loadCts, localCts)) _loadCts = null;
                localCts.Dispose();
            }
        }

        private async Task LoadBundledRelativeAsync(string rel, string fileName, string missingError, string failurePrefix)
        {
            CancellationTokenSource localCts = BeginNewModelLoadCts();
            CancellationToken ct = localCts.Token;
            try
            {
                byte[] bytes = await ReadBundledAssetBytesAsync(rel, ct);
                if (ct.IsCancellationRequested || this == null) return;
                if (bytes == null || bytes.Length == 0)
                {
                    Bridge?.NotifyModelError(missingError);
                    return;
                }
                await LoadVrmBytesInternalAsync(bytes, fileName, ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (this != null) Bridge?.NotifyModelError($"{failurePrefix}: {ex.Message}");
            }
            finally
            {
                if (ReferenceEquals(_loadCts, localCts)) _loadCts = null;
                localCts.Dispose();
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
                try { while (!op.isDone) { ct.ThrowIfCancellationRequested(); await Task.Yield(); } }
                finally { if (!op.isDone) req.Abort(); }
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[MiyukiMobileBootstrap] StreamingAssets fetch failed for '{url}': {req.error}");
                    return null;
                }
                return req.downloadHandler?.data;
            }
#else
            string localStreaming = Path.Combine(Application.streamingAssetsPath, cleanRel);
            if (File.Exists(localStreaming)) return await Task.Run(() => File.ReadAllBytes(localStreaming), ct);
            // In Unity Editor, load directly from android-companion-app assets without duplicating the 19 MB VRM!
            string repoAndroidAsset = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "android-companion-app", "app", "src", "main", "assets", cleanRel));
            return File.Exists(repoAndroidAsset) ? await Task.Run(() => File.ReadAllBytes(repoAndroidAsset), ct) : null;
#endif
        }

        private async Task LoadVrmBytesInternalAsync(byte[] vrmBytes, string fileName, CancellationToken ct)
        {
            try
            {
                // SEC-05: Enforce GLB v2 structural, JSON nesting depth (<= 64), and external-URI validation
                // before invoking UniVRM/UniJSON recursive parsing.
                ModularGlbValidationResult glbCheck = ModularGlbValidator.ValidateBytes(vrmBytes, MaxVrmFileBytes, "VRM");
                if (!glbCheck.IsValid)
                {
                    if (this != null) Bridge?.NotifyModelError($"Rejected invalid VRM/GLB: {glbCheck.ErrorMessage}");
                    return;
                }

                LivePoseAndVrma.CancelVrmaLoad();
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

                LivePoseAndVrma.DisposeActiveVrma();
                DisposeActiveVrm(clearModularLayers: false);
                ActiveVrm = instance;
                AvatarRoot = instance.transform;
                AvatarRoot.position = Vector3.zero;
                AvatarRoot.rotation = Quaternion.identity;

                _activeModelFileName = string.IsNullOrWhiteSpace(fileName) ? "shiba_miyuki.vrm" : fileName.Trim();
                CacheHumanoidBones();
                if (!string.Equals(_activeModelFileName, "shiba_miyuki.vrm", StringComparison.OrdinalIgnoreCase) &&
                    RuntimeFaceSdfBaker.ResolveActiveFaceSdfSource(AvatarRoot.gameObject, out _) == FaceSdfSourceKind.Default)
                {
                    RuntimeFaceSdfBaker.TryBakeFaceSdfForAvatar(
                        AvatarRoot.gameObject, _activeModelFileName, Application.persistentDataPath,
                        out _, out _, 128, forceRebake: false);
                }
                _modularLayers.BindAvatarRoot(AvatarRoot.gameObject, ResolvedRenderProfile);
                _modularLayers.SetAsmrRestActive(IsAsmrHeadRest);
                ApplyCurrentRenderStyle();
                Wardrobe.AttachMobileStageCollidersToActiveVrm();
                Facial.UpdateHeadSdfShaderGlobals();

                int triCount = CountTriangles(AvatarRoot.gameObject);
                int boneCount = HumanoidBones.Count;
                int shapeKeyCount = CountShapeKeys(AvatarRoot.gameObject, instance);
                string format = $"VRM 1.0 (Unity Vulkan URP • {_renderStyle})";
                Bridge?.NotifyModelLoaded(fileName, format, triCount, boneCount, shapeKeyCount);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Debug.LogError($"[MiyukiMobileBootstrap] VRM load failed: {ex}");
                if (this != null) Bridge?.NotifyModelError($"VRM load failed: {ex.Message}");
            }
        }

        private void CacheHumanoidBones()
        {
            HumanoidBones.Clear();
            RestLocalRotations.Clear();
            _restWorldRotations.Clear();
            HeadBone = null;
            HipsBone = null;
            if (ActiveVrm == null || AvatarRoot == null) return;

            Quaternion invRootRot = Quaternion.Inverse(AvatarRoot.rotation);
            foreach (HumanBodyBones bone in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (bone == HumanBodyBones.LastBone) continue;
                if (ActiveVrm.TryGetBoneTransform(bone, out Transform tf) && tf != null)
                {
                    HumanoidBones[bone] = tf;
                    RestLocalRotations[bone] = tf.localRotation;
                    _restWorldRotations[bone] = invRootRot * tf.rotation;
                }
            }

            if (HumanoidBones.TryGetValue(HumanBodyBones.Head, out Transform head) && head != null)
            {
                HeadBone = head;
                HeadRestLocalRot = head.localRotation;
            }
            if (HumanoidBones.TryGetValue(HumanBodyBones.Hips, out Transform hips) && hips != null)
            {
                HipsBone = hips;
                HipsRestHeight = Mathf.Max(0.4f, hips.position.y);
                HipsRestLocalPos = hips.localPosition;
            }
        }

        private void ApplyCurrentRenderStyle()
        {
            if (AvatarRoot == null) return;
            AvatarRoot.gameObject.GetComponent<LookDevMaterialBaselineSnapshot>()?.RestoreAll();
            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(AvatarRoot.gameObject);
            AvatarRenderStyleMode req = AvatarStyleProfileHelper.ParseMode(_renderStyle);
            AvatarStyleDetectionReport report = AvatarStyleDetector.DetectRenderProfile(AvatarRoot.gameObject, req);
            ResolvedRenderProfile = report.ResolvedProfile;
            if (report.ResolvedProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr)
            {
                MiyukiPbrMaterialUtility.ApplySemiRealisticPbrProfile(AvatarRoot.gameObject);
                MiyukiOutlineRenderFeature.SuppressOutlines = true;
            }
            else
            {
                MiyukiPbrMaterialUtility.RestoreAnimeToonProfile(AvatarRoot.gameObject);
                MiyukiOutlineRenderFeature.SuppressOutlines = !_outlineEnabled;
            }
            _modularLayers.OnRenderStyleChanged(ResolvedRenderProfile);
            _fabricStudio.OnRenderStyleApplied(AvatarRoot.gameObject, ResolvedRenderProfile);
            _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
            if (ActiveLookDevProfile != null && !LookDevShaderLabPresetCatalog.IsCalibratedDefault(ActiveLookDevProfile))
            {
                MiyukiLookDevShaderLabApplier.ApplyProfile(AvatarRoot.gameObject, ActiveLookDevProfile, context: null);
            }
        }

        private void DisposeActiveVrm(bool clearModularLayers = true)
        {
            ArWalkAndDepth?.DisposeTeacupOnVrmDispose();
            LivePoseAndVrma?.ClearLivePose();
            StageEnv?.ClearSleepSanctuaryState();
            Facial?.ResetOnVrmDispose();
            if (clearModularLayers) _modularLayers.ClearAllLayers();
            _fabricStudio.RebindAvatarRoot(null, ResolvedRenderProfile);
            if (ActiveVrm != null)
            {
                Destroy(ActiveVrm.gameObject);
                ActiveVrm = null;
                AvatarRoot = null;
                HeadBone = null;
                HipsBone = null;
                HumanoidBones.Clear();
                RestLocalRotations.Clear();
                _restWorldRotations.Clear();
            }
        }

        internal void RestoreRestPose()
        {
            foreach (var kvp in RestLocalRotations)
            {
                if (HumanoidBones.TryGetValue(kvp.Key, out Transform tf) && tf != null) tf.localRotation = kvp.Value;
            }
            if (HipsBone != null) HipsBone.localPosition = HipsRestLocalPos;
        }

        internal void EmitTapZone(Vector2 screenPos)
        {
            if (mainCamera == null) return;
            float normY = screenPos.y / Mathf.Max(1f, Screen.height);
            string zone = normY > 0.74f ? "headpat"
                : normY > 0.58f ? "face_poke"
                : normY > 0.42f ? "shoulder_tap"
                : "outfit_tap";
            Bridge?.NotifyAvatarTouched(zone);
        }

        internal static string ValidateLocalFilePath(string rawPath, params string[] allowedExts)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) return null;
            string trimmed = rawPath.Trim();
            if (trimmed.Contains("..") || PathSecurityHelper.IsUncOrDevicePath(trimmed)) return null;
            try
            {
                string full = Path.GetFullPath(trimmed);
                if (PathSecurityHelper.IsUncOrDevicePath(full) || PathSecurityHelper.HasReparsePointInPath(full))
                {
                    return null;
                }
                if (!IsWithinAllowedMobileAssetRoots(full))
                {
                    return null;
                }
                for (int i = 0; i < allowedExts.Length; i++)
                {
                    if (full.EndsWith(allowedExts[i], StringComparison.OrdinalIgnoreCase))
                    {
                        return File.Exists(full) ? full : null;
                    }
                }
                return null;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException || ex is NotSupportedException || ex is IOException)
            {
                return null;
            }
        }

        private static bool IsWithinAllowedMobileAssetRoots(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            bool IsInside(string root)
            {
                if (string.IsNullOrWhiteSpace(root)) return false;
                try
                {
                    string canonRoot = Path.GetFullPath(root.Trim())
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar;
                    return fullPath.StartsWith(canonRoot, StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException || ex is NotSupportedException)
                {
                    return false;
                }
            }

            if (IsInside(Application.persistentDataPath) ||
                IsInside(Application.temporaryCachePath) ||
                IsInside(Application.streamingAssetsPath))
            {
                return true;
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            string androidFilesDir = ResolveAndroidInternalFilesDir();
            if (IsInside(androidFilesDir))
            {
                return true;
            }
#else
            if (IsInside(Path.GetTempPath()) ||
                IsInside(Path.Combine(Application.dataPath, "..", "..")))
            {
                return true;
            }
#endif
            return false;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static string ResolveAndroidInternalFilesDir()
        {
            if (!string.IsNullOrEmpty(_cachedAndroidFilesDir)) return _cachedAndroidFilesDir;
            try
            {
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                using var filesDir = activity?.Call<AndroidJavaObject>("getFilesDir");
                string path = filesDir?.Call<string>("getCanonicalPath");
                if (!string.IsNullOrEmpty(path)) _cachedAndroidFilesDir = path;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Could not query Android filesDir: {ex.Message}");
            }
            return _cachedAndroidFilesDir;
        }
#endif

        private static int CountTriangles(GameObject root)
        {
            int total = 0;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) total += CountMeshTris(smr.sharedMesh);
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true)) total += CountMeshTris(mf.sharedMesh);
            return total;
        }

        private static int CountMeshTris(Mesh mesh)
        {
            if (mesh == null) return 0;
            int count = 0;
            for (int s = 0; s < mesh.subMeshCount; s++) count += (int)(mesh.GetIndexCount(s) / 3u);
            return count;
        }

        private static int CountShapeKeys(GameObject root, Vrm10Instance instance)
        {
            int blendShapes = 0;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh != null) blendShapes += smr.sharedMesh.blendShapeCount;
            }
            if (blendShapes > 0) return blendShapes;
            if (instance?.Vrm?.Expression?.Clips == null) return 0;
            int count = 0;
            foreach (var _ in instance.Vrm.Expression.Clips) count++;
            return count;
        }

        // ---- Public Bridge Command Handlers ----

        public void SetExpression(string emotion) => Facial.SetExpression(emotion);
        public void SetGesture(string gesture, float durationSec) => Facial.SetGesture(gesture, durationSec);
        public void SetSpeechArticulationFrame(string frameJson) => Facial.SetSpeechArticulationFrame(frameJson);
        public void SetViseme(string vowel, float weight) => Facial.SetViseme(vowel, weight);
        public void SetSpeaking(bool speaking) => Facial.SetSpeaking(speaking);
        public void SetListening(bool listening, float intensity) => Facial.SetListening(listening, intensity);
        public void SetThinking(bool thinking) => Facial.SetThinking(thinking);
        public void SetLiveliness(string preset) => Facial.SetLiveliness(preset);
        public void SetLookAtTarget(float normX, float normY, bool active)
        {
            Wardrobe.OnExternalLookAtTargetSet();
            Facial.SetLookAtTarget(normX, normY, active);
        }

        public void SetPoseFrozen(bool frozen) => PoseFrozen = frozen;
        public void SetOutline(bool enabled) { _outlineEnabled = enabled; ApplyCurrentRenderStyle(); }
        public void SetRenderStyle(string style) { _renderStyle = AvatarStyleProfileHelper.NormalizeMode(style); ApplyCurrentRenderStyle(); }

        public void RebakeFaceSdf(bool forceRebake)
        {
            if (AvatarRoot != null && RuntimeFaceSdfBaker.TryBakeFaceSdfForAvatar(
                AvatarRoot.gameObject, _activeModelFileName, Application.persistentDataPath, out _, out _, 128, forceRebake))
            {
                ApplyCurrentRenderStyle();
            }
        }

        public void SetActivity(string activity)
        {
            Activity = string.IsNullOrWhiteSpace(activity) ? "SeatedIdle" : activity.Trim();
            bool isAsmr = IsAsmrHeadRest;
            if (isAsmr)
            {
                ArWalkAndDepth.HideMobileTeacupIfSuppressed();
                ClearLivePose();
                CancelArWalk(resetPosition: true);
                ClearCinemaCamera();
            }
            _modularLayers.SetAsmrRestActive(isAsmr);
            Wardrobe.UpdateMobileStageColliderPlacement();
            StageEnv.SyncMobileWeatherParticles();
            Wardrobe.SyncHoloChalkVisibilityImmediate();
        }

        public void SetPerformanceTier(string tier)
        {
            PerformanceTier = CameraAndCinema.ApplyThermalTierRenderSettings(tier);
            bool isSevere = IsSevereThermalTier;
            if (isSevere) ClearLivePose();
            Wardrobe.OnPerformanceTierChanged(isSevere);
            StageEnv.OnPerformanceTierChanged(PerformanceTier);
        }

        public void SetRoomStage(string stage) => StageEnv.SetRoomStage(stage);
        public void SetRoomRealismBlend(float blend01) => StageEnv.SetRoomRealismBlend(blend01);
        public void SetWorkPeriod(string period) => StageEnv.SetWorkPeriod(period);
        public void ApplyEnvironmentPreset(string preset) => StageEnv.ApplyEnvironmentPreset(preset);
        public void SetArLightEstimate(float luxNorm, float r, float g, float b) => StageEnv.SetArLightEstimate(luxNorm, r, g, b);
        public void SetWeatherPreset(string presetName) => StageEnv.SetWeatherPreset(presetName);
        public void SetMoodWeatherStateJson(string stateJson) => StageEnv.SetMoodWeatherStateJson(stateJson);
        public void SetSleepSanctuaryStateJson(string stateJson) => StageEnv.SetSleepSanctuaryStateJson(stateJson);
        public void ClearSleepSanctuaryState() => StageEnv.ClearSleepSanctuaryState();
        public void SetLumenMirrorConfigJson(string configJson) => StageEnv.SetLumenMirrorConfigJson(configJson);
        public void ApplyLookDevProfileJson(string profileJson) => StageEnv.ApplyLookDevProfileJson(profileJson);
        public void ResetLookDevProfile() => StageEnv.ResetLookDevProfile();
        public void SetRealityLockStateJson(string json) => StageEnv.SetRealityLockStateJson(json);

        public void SetCameraPreset(string preset) => CameraAndCinema.SetCameraPreset(preset);
        public void SetDeskWindow3DStateJson(string json) => CameraAndCinema.SetDeskWindow3DStateJson(json);
        public void ClearDeskWindow3D() => CameraAndCinema.ClearDeskWindow3D();
        public void EvaluateCinemaCameraJson(string json) => CameraAndCinema.EvaluateCinemaCameraJson(json);
        public void ClearCinemaCamera() => CameraAndCinema.ClearCinemaCamera();
        public void SetCinemaExposureBias(float ev) => CameraAndCinema.SetCinemaExposureBias(ev);
        public void CaptureSnapshot(int maxDim, float quality) => CameraAndCinema.CaptureSnapshot(maxDim, quality);

        public void SetFabricStudioProfile(string profileJson)
        {
            if (Wardrobe.TryParseFabricProfile(profileJson, out FabricStudioProfile profile))
            {
                _fabricStudio.ApplyProfile(AvatarRoot != null ? AvatarRoot.gameObject : null, profile, ResolvedRenderProfile);
                _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
            }
        }

        public void SetModularAccessory(string slotStr, string idOrPath)
        {
            if (!Wardrobe.TryResolveAccessorySlot(slotStr, idOrPath, out WardrobeLayerSlot slot, out string trimmed)) return;
            BuiltInAccessoryId builtInId = WardrobeStudioCatalog.NormalizeAccessoryForSlot(slot, trimmed);
            Wardrobe.EquipAccessory(slot, builtInId, trimmed);
        }

        public void ClearModularAccessory(string slotStr) => Wardrobe.ClearModularAccessory(slotStr);
        public void SetDeskChairCollidersEnabled(bool enabled) => Wardrobe.SetDeskChairCollidersEnabled(enabled);

        public void SetHoloChalkBoard(string stateJson)
        {
            if (!Wardrobe.TryPrepareHoloChalkState(stateJson, holoChalkUnlitShader, out HoloChalkBoardRenderData data, out Transform anchor)) return;
            _holoChalkBoard.SetBoardState(data, parentAnchor: anchor, cozyStudyDeskRoot: null,
                isBlockedByActivity: Wardrobe.IsHoloChalkBlocked, isOverlayMode: ArWalkAndDepth.ArPassthrough, isOpenFloorDanceActive: LivePoseAndVrma.IsVrmaActive);
        }

        public void ClearHoloChalkBoard() { Wardrobe.ReleaseHoloChalkLookAt(); _holoChalkBoard.Clear(LivePoseAndVrma.IsVrmaActive); }
        public void PointAtHoloChalk(string side, int bulletIndex, float durationSec) => Wardrobe.PointAtHoloChalk(side, bulletIndex, durationSec);

        public Task LoadVrmaDanceAsync(string filePath, string displayName, bool loop) => LivePoseAndVrma.LoadVrmaDanceAsync(filePath, displayName, loop);
        public void StopVrmaDance() => LivePoseAndVrma.StopVrmaDance();
        public void SetVrmaDanceSpeed(float speed) => LivePoseAndVrma.SetVrmaDanceSpeed(speed);
        public void SetLivePoseFrame(string frameJson) => LivePoseAndVrma.SetLivePoseFrame(frameJson);
        public void ClearLivePose() => LivePoseAndVrma.ClearLivePose();

        public void SetArPassthrough(bool enabled) => ArWalkAndDepth.SetArPassthrough(enabled);
        public void WalkToArPoint(float worldX, float worldZ) => ArWalkAndDepth.WalkToArPoint(worldX, worldZ);
        public void CancelArWalk(bool resetPosition = false) => ArWalkAndDepth.CancelArWalk(resetPosition);
        public void SetArDepthSurfaceJson(string json) => ArWalkAndDepth.SetArDepthSurfaceJson(json);
        public void ClearArDepthSurface() => ArWalkAndDepth.ClearArDepthSurface();
    }
}

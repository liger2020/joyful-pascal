using System;
using System.Collections;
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

        private const string BundledVrmRelativePath = "models/shiba_miyuki.vrm";

        [Header("Scene Rig References (auto-created if null)")]
        [SerializeField] private Camera mainCamera;
        [SerializeField] private Light keyLight;
        [SerializeField] private Light fillLight;
        [SerializeField] private Light rimLight;
        [SerializeField] private GameObject stageRoot;

        private Vrm10Instance _activeVrm;
        private Transform _avatarRoot;
        private Transform _headBone;
        private Transform _hipsBone;
        private float _hipsRestHeight = 0.85f;
        private Vector3 _hipsRestLocalPos;
        private Quaternion _headRestLocalRot = Quaternion.identity;

        private readonly Dictionary<HumanBodyBones, Transform> _humanoidBones = new Dictionary<HumanBodyBones, Transform>(64);
        private readonly Dictionary<HumanBodyBones, Quaternion> _restLocalRotations = new Dictionary<HumanBodyBones, Quaternion>(64);
        private readonly Dictionary<HumanBodyBones, Quaternion> _vrmaRotBuffer = new Dictionary<HumanBodyBones, Quaternion>(64);
        private readonly Dictionary<string, float> _vrmaExprBuffer = new Dictionary<string, float>(16);

        private VrmaMotionClip _activeVrma;
        private bool _vrmaLoop = true;
        private float _vrmaTime;
        private float _vrmaSpeed = 1.0f;
        private string _vrmaDisplayName = string.Empty;

        private CancellationTokenSource _loadCts;
        private MiyukiMobileBridge _bridge;
        private Material _backdropMat;
        private GameObject _backdropDome;

        // Visual & state parameters driven by Kotlin host
        private string _emotion = "neutral";
        private string _activeViseme;
        private float _visemeWeight;
        private bool _isSpeaking;
        private bool _isListening;
        private bool _isThinking;
        private bool _poseFrozen;
        private bool _arPassthrough;
        private string _environmentPreset = "Studio Dark";
        private string _roomStage = "Cozy Study Desk";
        private string _renderStyle = AvatarStyleProfileHelper.ModeAuto;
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
            EnsureRigAndCamera();
            ApplyEnvironmentPreset(_environmentPreset);
            SetCameraPreset("upper");
        }

        private void Start()
        {
            _bridge?.NotifyBridgeReady();
            _ = LoadBundledMiyukiAsync();
        }

        private void OnDestroy()
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = null;
            DisposeActiveVrma();
            DisposeActiveVrm();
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

            if (_activeVrm == null) return;

            if (!_poseFrozen)
            {
                if (_activeVrma != null)
                {
                    StepVrmaPlayback(Time.deltaTime);
                }
                else
                {
                    UpdateProceduralIdleAndHeadLook(Time.deltaTime);
                }
            }

            UpdateFacialExpressions(Time.deltaTime);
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
            byte[] bytes = await ReadBundledAssetBytesAsync(BundledVrmRelativePath);
            if (bytes == null || bytes.Length == 0)
            {
                _bridge?.NotifyModelError("Bundled shiba_miyuki.vrm not found in APK StreamingAssets.");
                return;
            }
            await LoadVrmBytesInternalAsync(bytes, "Shiba Miyuki");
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
                byte[] bundled = await ReadBundledAssetBytesAsync(rel);
                if (bundled == null || bundled.Length == 0)
                {
                    _bridge?.NotifyModelError($"Bundled model missing: {rel}");
                    return;
                }
                await LoadVrmBytesInternalAsync(bundled, string.IsNullOrWhiteSpace(displayName) ? Path.GetFileNameWithoutExtension(rel) : displayName);
                return;
            }

            string validated = ValidateLocalFilePath(pathOrToken, ".vrm", ".glb");
            if (validated == null)
            {
                _bridge?.NotifyModelError("Rejected unsupported or unsafe local model path.");
                return;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(validated);
                await LoadVrmBytesInternalAsync(bytes, string.IsNullOrWhiteSpace(displayName) ? Path.GetFileNameWithoutExtension(validated) : displayName);
            }
            catch (Exception ex)
            {
                _bridge?.NotifyModelError($"Failed to read VRM: {ex.Message}");
            }
        }

        private async Task<byte[]> ReadBundledAssetBytesAsync(string relativeAssetPath)
        {
            string cleanRel = relativeAssetPath.TrimStart('/').Replace('\\', '/');
#if UNITY_ANDROID && !UNITY_EDITOR
            string url = Path.Combine(Application.streamingAssetsPath, cleanRel).Replace('\\', '/');
            using (var req = UnityWebRequest.Get(url))
            {
                var op = req.SendWebRequest();
                while (!op.isDone)
                {
                    await Task.Yield();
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
                return File.ReadAllBytes(localStreaming);
            }
            // In Unity Editor, load directly from android-companion-app assets without duplicating the 19 MB VRM!
            string repoAndroidAsset = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "android-companion-app", "app", "src", "main", "assets", cleanRel));
            if (File.Exists(repoAndroidAsset))
            {
                return await Task.Run(() => File.ReadAllBytes(repoAndroidAsset));
            }
            return null;
#endif
        }

        private async Task LoadVrmBytesInternalAsync(byte[] vrmBytes, string displayName)
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();
            CancellationToken ct = _loadCts.Token;

            try
            {
                IMaterialDescriptorGenerator materialGenerator =
                    Vrm10MaterialDescriptorGeneratorUtility.GetValidVrm10MaterialDescriptorGenerator();

                Vrm10Instance instance = await Vrm10.LoadBytesAsync(
                    vrmBytes,
                    canLoadVrm0X: true,
                    controlRigGenerationOption: ControlRigGenerationOption.None,
                    showMeshes: true,
                    materialGenerator: materialGenerator,
                    ct: ct);

                if (ct.IsCancellationRequested)
                {
                    if (instance != null) Destroy(instance.gameObject);
                    return;
                }

                DisposeActiveVrm();
                _activeVrm = instance;
                _avatarRoot = instance.transform;
                _avatarRoot.position = Vector3.zero;
                _avatarRoot.rotation = Quaternion.identity;

                CacheHumanoidBones();
                ApplyCurrentRenderStyle();
                UpdateHeadSdfShaderGlobals();

                int triCount = CountTriangles(_avatarRoot.gameObject);
                int exprCount = CountExpressions(instance);
                int matCount = CountMaterials(_avatarRoot.gameObject);
                _bridge?.NotifyModelLoaded(displayName, triCount, matCount, exprCount, _renderStyle);
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer model load
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MiyukiMobileBootstrap] VRM load failed: {ex}");
                _bridge?.NotifyModelError($"VRM load failed: {ex.Message}");
            }
        }

        private void CacheHumanoidBones()
        {
            _humanoidBones.Clear();
            _restLocalRotations.Clear();
            _headBone = null;
            _hipsBone = null;
            if (_activeVrm == null) return;

            foreach (HumanBodyBones bone in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (bone == HumanBodyBones.LastBone) continue;
                if (_activeVrm.TryGetBoneTransform(bone, out Transform tf) && tf != null)
                {
                    _humanoidBones[bone] = tf;
                    _restLocalRotations[bone] = tf.localRotation;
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
            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(_avatarRoot.gameObject);
            AvatarRenderStyleMode req = AvatarStyleProfileHelper.ParseMode(_renderStyle);
            AvatarStyleDetectionReport report = AvatarStyleDetector.DetectRenderProfile(_avatarRoot.gameObject, req);
            if (report.ResolvedProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr)
            {
                MiyukiPbrMaterialUtility.ApplySemiRealisticPbrProfile(_avatarRoot.gameObject);
                MiyukiOutlineRenderFeature.SuppressOutlines = true;
            }
            else
            {
                MiyukiPbrMaterialUtility.RestoreAnimeToonProfile(_avatarRoot.gameObject);
                MiyukiOutlineRenderFeature.SuppressOutlines = false;
            }
        }

        private void UpdateHeadSdfShaderGlobals()
        {
            if (_headBone == null) return;
            Shader.SetGlobalVector(HeadForwardWsId, _headBone.forward);
            Shader.SetGlobalVector(HeadRightWsId, _headBone.right);
            Shader.SetGlobalVector(HeadUpWsId, _headBone.up);
        }

        private void UpdateProceduralIdleAndHeadLook(float dt)
        {
            float t = Time.time;
            if (_humanoidBones.TryGetValue(HumanBodyBones.Chest, out Transform chest) &&
                _restLocalRotations.TryGetValue(HumanBodyBones.Chest, out Quaternion chestRest))
            {
                float breath = Mathf.Sin(t * 1.45f) * 1.35f * _livelinessScale;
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

            // Active lip-sync viseme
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
                    boneTf.localRotation = kvp.Value;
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
            string zone = normY > 0.65f ? "head" : (normY > 0.40f ? "chest" : "body");
            _bridge?.NotifyAvatarTouched(zone);
        }

        private void UpdateCameraTransform()
        {
            if (mainCamera == null) return;
            Quaternion rot = Quaternion.Euler(_camPitch, _camYaw, 0f);
            Vector3 offset = rot * new Vector3(0f, 0f, _camDistance);
            mainCamera.transform.position = _camTarget + offset;
            mainCamera.transform.LookAt(_camTarget);
        }

        // ---- Public Bridge Command Handlers ----

        public void SetExpression(string emotion) => _emotion = string.IsNullOrWhiteSpace(emotion) ? "neutral" : emotion.Trim().ToLowerInvariant();
        public void SetGesture(string gesture, float durationSec)
        {
            _gesture = string.IsNullOrWhiteSpace(gesture) ? "Idle" : gesture.Trim();
            _gestureRemaining = Mathf.Clamp(durationSec, 0f, 60f);
        }
        public void SetViseme(string vowel, float weight)
        {
            _activeViseme = string.IsNullOrWhiteSpace(vowel) ? null : vowel.Trim().ToLowerInvariant();
            _visemeWeight = Mathf.Clamp01(weight);
        }
        public void SetSpeaking(bool speaking) => _isSpeaking = speaking;
        public void SetListening(bool listening, float intensity) => _isListening = listening;
        public void SetThinking(bool thinking) => _isThinking = thinking;
        public void SetPoseFrozen(bool frozen) => _poseFrozen = frozen;
        public void SetOutline(bool enabled) => MiyukiOutlineRenderFeature.SuppressOutlines = !enabled;
        public void SetRoomStage(string stage) => _roomStage = string.IsNullOrWhiteSpace(stage) ? "Cozy Study Desk" : stage.Trim();
        public void SetRoomRealismBlend(float blend01) => Shader.SetGlobalFloat(RoomRealismBlendId, Mathf.Clamp01(blend01));

        public void SetLiveliness(string preset)
        {
            string p = (preset ?? "natural").Trim().ToLowerInvariant();
            _livelinessScale = p == "calm" ? 0.5f : (p == "expressive" ? 1.45f : 1.0f);
        }

        public void SetLookAtTarget(float normX, float normY, bool active)
        {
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
            if (mainCamera != null)
            {
                mainCamera.clearFlags = CameraClearFlags.SolidColor;
                mainCamera.backgroundColor = enabled ? new Color(0f, 0f, 0f, 0f) : ResolveBackgroundColor(_environmentPreset);
            }
            if (stageRoot != null)
            {
                stageRoot.SetActive(!enabled);
            }
        }

        public void ApplyEnvironmentPreset(string preset)
        {
            _environmentPreset = string.IsNullOrWhiteSpace(preset) ? "Studio Dark" : preset.Trim();
            if (_environmentPreset.Equals("AR Desk Mode", StringComparison.OrdinalIgnoreCase))
            {
                SetArPassthrough(true);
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
        }

        public async Task LoadVrmaDanceAsync(string filePath, string displayName, bool loop)
        {
            string validated = ValidateLocalFilePath(filePath, ".vrma");
            if (validated == null)
            {
                _bridge?.NotifyVrmaDanceError("Rejected invalid or missing .vrma dance path.");
                return;
            }
            try
            {
                VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(validated);
                DisposeActiveVrma();
                _activeVrma = clip;
                _vrmaLoop = loop;
                _vrmaTime = 0f;
                _vrmaDisplayName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileNameWithoutExtension(validated) : displayName;
                _bridge?.NotifyVrmaDanceStateChanged(true, _vrmaDisplayName);
            }
            catch (Exception ex)
            {
                _bridge?.NotifyVrmaDanceError($"VRMA load failed: {ex.Message}");
            }
        }

        public void StopVrmaDance()
        {
            DisposeActiveVrma();
            RestoreRestPose();
            _bridge?.NotifyVrmaDanceStateChanged(false, string.Empty);
        }

        public void SetVrmaDanceSpeed(float speed) => _vrmaSpeed = Mathf.Clamp(speed, 0.25f, 2.0f);

        public void CaptureSnapshot(int maxDim, float quality)
        {
            StartCoroutine(CaptureSnapshotCoroutine(Mathf.Clamp(maxDim, 128, 1920), Mathf.Clamp(quality, 0.3f, 0.98f)));
        }

        private IEnumerator CaptureSnapshotCoroutine(int maxDim, float quality)
        {
            yield return new WaitForEndOfFrame();
            int srcW = Screen.width;
            int srcH = Screen.height;
            if (srcW <= 0 || srcH <= 0) yield break;

            var tex = new Texture2D(srcW, srcH, TextureFormat.RGB24, false);
            try
            {
                tex.ReadPixels(new Rect(0, 0, srcW, srcH), 0, 0, false);
                tex.Apply(false, false);
                byte[] jpg = tex.EncodeToJPG(Mathf.RoundToInt(quality * 100f));
                string dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(jpg);
                _bridge?.NotifySnapshotCaptured(dataUrl, srcW, srcH, _roomStage, _emotion, _gesture, _poseFrozen);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Snapshot capture failed: {ex.Message}");
            }
            finally
            {
                Destroy(tex);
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
            _vrmaDisplayName = string.Empty;
            _vrmaTime = 0f;
        }

        private void DisposeActiveVrm()
        {
            if (_activeVrm != null)
            {
                Destroy(_activeVrm.gameObject);
                _activeVrm = null;
                _avatarRoot = null;
                _headBone = null;
                _hipsBone = null;
                _humanoidBones.Clear();
                _restLocalRotations.Clear();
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
            if (keyLight == null) return;
            switch ((preset ?? string.Empty).Trim().ToLowerInvariant())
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
                if (smr.sharedMesh != null) total += smr.sharedMesh.triangles.Length / 3;
            }
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh != null) total += mf.sharedMesh.triangles.Length / 3;
            }
            return total;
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

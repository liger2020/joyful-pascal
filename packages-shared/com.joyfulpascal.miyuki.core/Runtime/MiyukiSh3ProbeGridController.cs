using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    public enum Sh3ExternalTintSlot
    {
        Default = 0,
        MoodWeather = 1,
        RealityLock = 2,
        ArEstimate = 3
    }

    /// <summary>
    /// Round 3 (#35 / F6): Dynamic runtime L2 SH3 Irradiance Probe Grid controller ("Lumen Mirror Light").
    /// Samples MiyukiEnvironmentDirector stage bounce SH, cached scene directional/accent lights,
    /// active U3 Gaussian Splat (.spz/.glb) SH3 rooms, and optional clamped external ambient tint (<= +/-18%).
    /// Uploads a compact GPU StructuredBuffer (256/108/48 probes = 36.9/15.6/6.9 KB; 0 B on EcoOff)
    /// strictly guarded by MiyukiAvatarContext.CanWriteGlobals and Studio Baseline mode isolation.
    /// Zero Find* calls inside Update/LateUpdate.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class MiyukiSh3ProbeGridController : MonoBehaviour
    {
        public static readonly int ShaderIdSh3ProbeBuffer = Shader.PropertyToID("_MiyukiSh3ProbeBuffer");
        public static readonly int ShaderIdSh3GridMin = Shader.PropertyToID("_MiyukiSh3GridMin");
        public static readonly int ShaderIdSh3GridInvSize = Shader.PropertyToID("_MiyukiSh3GridInvSize");
        public static readonly int ShaderIdSh3GridDims = Shader.PropertyToID("_MiyukiSh3GridDims");
        public static readonly int ShaderIdLumenMirrorConfig = Shader.PropertyToID("_MiyukiLumenMirrorConfig");

        public const float DefaultPbrBounceWeight = 0.28f;
        public const float DefaultAnimeCelBounceWeight = 0.24f;
        public const float DefaultSsgiWeight = 0.34f;
        public const int MaxSplatSampleStridePoints = 24;

        private static readonly Vector3 DefaultGridHalfExtent = new Vector3(2.4f, 1.4f, 2.0f);
        private static readonly Vector3 DefaultGridCenterOffset = new Vector3(0f, 1.35f, 0f);

        private MiyukiAvatarContext _context;
        private MiyukiEnvironmentDirector _environmentDirector;
        private MiyukiBackdropController _backdropController;
        private Volume _studioVolume;
        private Light _cachedMainLight;

        private LumenMirrorQualityTier _configuredTier = LumenMirrorQualityTier.Auto;
        private string _vramProfileName = "Desktop12Gb";
        private string _longevityTierName = "Performance";
        private string _thermalTierName = "nominal";
        private bool _highAccuracyRtBoost;
        private LumenMirrorTierSpec _activeSpec;

        private GraphicsBuffer _probeBuffer;
        private Sh3ProbeGpuData[] _probeCpuData;
        private int _allocatedProbeCount;
        private int _rollingProbeCursor;
        private bool _dirtyFullRebuild = true;
        private bool _subscribedToEnvironment;
        private GaussianSplatAsset _lastSampledSplatAsset;

        private Color _externalBounceTint = Color.white;
        private float _externalBounceWeight;
        private readonly Color[] _slotBounceTints = { Color.white, Color.white, Color.white, Color.white };
        private readonly float[] _slotBounceWeights = new float[4];

        // Reusable zero-alloc scratch arrays for Update()
        private readonly float[] _basisScratch = new float[9];
        private readonly Vector3[] _splatClusterPositions = new Vector3[MaxSplatSampleStridePoints];
        private readonly Color[] _splatClusterColors = new Color[MaxSplatSampleStridePoints];
        private int _splatClusterCount;

        public LumenMirrorQualityTier ConfiguredTier => _configuredTier;
        public LumenMirrorTierSpec ActiveSpec => _activeSpec;
        public bool HasHardwareRtCapability => SystemInfo.supportsRayTracing;
        public bool IsActive => _activeSpec.ProbeCount > 0 && _probeBuffer != null && !IsStudioBaselineModeActive();
        public int ActiveProbeCount => IsActive ? _activeSpec.ProbeCount : 0;
        public Color ClampedExternalTint => _externalBounceTint;
        public float ExternalTintWeight => _externalBounceWeight;

        private void Awake()
        {
            CacheMainDirectionalLightOnce();
            if (!Application.isPlaying) return;
            ResolveSpecAndBuffers(forceRebuild: true);
        }

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            SubscribeEnvironmentEvents();
            _dirtyFullRebuild = true;
            ResolveSpecAndBuffers(forceRebuild: true);
        }

        private void OnDisable()
        {
            UnsubscribeEnvironmentEvents();
            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                ClearGlobalUniforms();
                MiyukiLumenMirrorRenderFeature.DisableRuntime();
            }
        }

        private void OnDestroy()
        {
            UnsubscribeEnvironmentEvents();
            ReleaseProbeBuffer();
            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                ClearGlobalUniforms();
                MiyukiLumenMirrorRenderFeature.DisableRuntime();
            }
        }

        public void BindContext(MiyukiAvatarContext context)
        {
            UnsubscribeEnvironmentEvents();
            _context = context;
            if (context != null)
            {
                _environmentDirector = context.EnvironmentDirector;
                _backdropController = context.BackdropController;
                _studioVolume = context.StudioVolume;
            }
            CacheMainDirectionalLightOnce();
            SubscribeEnvironmentEvents();
            _dirtyFullRebuild = true;
            ResolveSpecAndBuffers(forceRebuild: true);
            StepProbeGrid(forceFullBurst: true);
        }

        public void ConfigureDependencies(
            MiyukiEnvironmentDirector environmentDirector,
            MiyukiBackdropController backdropController,
            Volume studioVolume = null,
            Light mainLight = null)
        {
            UnsubscribeEnvironmentEvents();
            _environmentDirector = environmentDirector;
            _backdropController = backdropController;
            if (studioVolume != null) _studioVolume = studioVolume;
            if (mainLight != null) _cachedMainLight = mainLight;
            else CacheMainDirectionalLightOnce();
            SubscribeEnvironmentEvents();
            _dirtyFullRebuild = true;
            StepProbeGrid(forceFullBurst: true);
        }

        public void SetConfiguredTier(LumenMirrorQualityTier tier, bool highAccuracyRtBoost = false)
        {
            bool targetBoost = highAccuracyRtBoost && SystemInfo.supportsRayTracing;
            if (_configuredTier == tier &&
                _highAccuracyRtBoost == targetBoost &&
                (_probeBuffer != null || _activeSpec.ProbeCount == 0))
            {
                return;
            }
            _configuredTier = tier;
            _highAccuracyRtBoost = targetBoost;
            ResolveSpecAndBuffers(forceRebuild: false);
            StepProbeGrid(forceFullBurst: true);
        }

        public void SetConfiguredTierString(string tierName, bool highAccuracyRtBoost = false)
        {
            SetConfiguredTier(LumenMirrorLightMath.ParseTier(tierName), highAccuracyRtBoost);
        }

        public void SetHardwareBudgetHints(string vramProfileName, string longevityTierName)
        {
            _vramProfileName = string.IsNullOrWhiteSpace(vramProfileName) ? "Desktop12Gb" : vramProfileName.Trim();
            _longevityTierName = string.IsNullOrWhiteSpace(longevityTierName) ? "Performance" : longevityTierName.Trim();
            ResolveSpecAndBuffers(forceRebuild: false);
            StepProbeGrid(forceFullBurst: true);
        }

        public void SetThermalPerformanceTier(string thermalTierName)
        {
            _thermalTierName = string.IsNullOrWhiteSpace(thermalTierName) ? "nominal" : thermalTierName.Trim().ToLowerInvariant();
            ResolveSpecAndBuffers(forceRebuild: false);
            StepProbeGrid(forceFullBurst: true);
        }

        /// <summary>
        /// Applies an external ambient color tint to the default slot, strictly clamped to +/-18%
        /// around neutral white so MToon Anime cel gamut stays clean.
        /// </summary>
        public void SetExternalBounceTint(Color tint, float weight)
        {
            SetExternalBounceTintSlot(Sh3ExternalTintSlot.Default, tint, weight);
        }

        /// <summary>
        /// Feature #16 (C5): Layered external bounce-tint slots so Mood Weather (C14), Reality Lock (C5),
        /// and AR Light Estimates compose multiplicatively and final-clamp strictly to [0.82, 1.18]
        /// without clobbering each other.
        /// </summary>
        public void SetExternalBounceTintSlot(Sh3ExternalTintSlot slot, Color tint, float weight)
        {
            int idx = (int)slot;
            if (idx < 0 || idx >= _slotBounceTints.Length) idx = 0;
            _slotBounceTints[idx] = LumenMirrorLightMath.ClampExternalBounceTint(tint);
            _slotBounceWeights[idx] = (float.IsNaN(weight) || float.IsInfinity(weight)) ? 0f : Mathf.Clamp01(weight);
            RecomputeComposedExternalBounceTint();
            _dirtyFullRebuild = true;
        }

        public void SetArLightEstimate(bool arActive, float luxNormalized, Color arTint)
        {
            if (!arActive)
            {
                SetExternalBounceTintSlot(Sh3ExternalTintSlot.ArEstimate, Color.white, 0f);
                return;
            }
            float w = Mathf.Clamp01(0.25f + 0.55f * Mathf.Clamp01(luxNormalized));
            SetExternalBounceTintSlot(Sh3ExternalTintSlot.ArEstimate, arTint, w);
        }

        private void RecomputeComposedExternalBounceTint()
        {
            float r = 1f;
            float g = 1f;
            float b = 1f;
            int activeSlots = 0;
            int singleIdx = -1;

            for (int i = 0; i < _slotBounceTints.Length; i++)
            {
                float w = _slotBounceWeights[i];
                if (w <= 0.0001f) continue;
                activeSlots++;
                singleIdx = i;
                Color weighted = Color.Lerp(Color.white, _slotBounceTints[i], w);
                r *= weighted.r;
                g *= weighted.g;
                b *= weighted.b;
            }

            if (activeSlots == 0)
            {
                _externalBounceTint = Color.white;
                _externalBounceWeight = 0f;
            }
            else if (activeSlots == 1 && singleIdx >= 0)
            {
                _externalBounceTint = _slotBounceTints[singleIdx];
                _externalBounceWeight = _slotBounceWeights[singleIdx];
            }
            else
            {
                _externalBounceTint = LumenMirrorLightMath.ClampExternalBounceTint(new Color(r, g, b, 1f));
                _externalBounceWeight = 1f;
            }
        }

        public void MarkAllProbesDirty()
        {
            _dirtyFullRebuild = true;
        }

        /// <summary>
        /// Deterministic CPU probe readback helper for EditMode/PlayMode tests.
        /// </summary>
        public Color SampleProbeGridCpu(Vector3 worldPos, Vector3 normal)
        {
            if (_probeCpuData == null || _activeSpec.ProbeCount <= 0)
            {
                return Color.black;
            }
            ComputeGridBounds(out Vector3 gridMin, out Vector3 gridSize);
            int gx = _activeSpec.GridX;
            int gy = _activeSpec.GridY;
            int gz = _activeSpec.GridZ;

            float fx = Mathf.Clamp01((worldPos.x - gridMin.x) / Mathf.Max(1e-4f, gridSize.x)) * (gx - 1);
            float fy = Mathf.Clamp01((worldPos.y - gridMin.y) / Mathf.Max(1e-4f, gridSize.y)) * (gy - 1);
            float fz = Mathf.Clamp01((worldPos.z - gridMin.z) / Mathf.Max(1e-4f, gridSize.z)) * (gz - 1);

            int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, gx - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(fy), 0, gy - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt(fz), 0, gz - 1);
            int x1 = Mathf.Min(x0 + 1, gx - 1);
            int y1 = Mathf.Min(y0 + 1, gy - 1);
            int z1 = Mathf.Min(z0 + 1, gz - 1);

            float tx = fx - x0;
            float ty = fy - y0;
            float tz = fz - z0;

            Color c000 = LumenMirrorLightMath.EvaluateProbeIrradiance(in _probeCpuData[(z0 * gy + y0) * gx + x0], normal, _basisScratch);
            Color c100 = LumenMirrorLightMath.EvaluateProbeIrradiance(in _probeCpuData[(z0 * gy + y0) * gx + x1], normal, _basisScratch);
            Color c010 = LumenMirrorLightMath.EvaluateProbeIrradiance(in _probeCpuData[(z0 * gy + y1) * gx + x0], normal, _basisScratch);
            Color c110 = LumenMirrorLightMath.EvaluateProbeIrradiance(in _probeCpuData[(z0 * gy + y1) * gx + x1], normal, _basisScratch);
            Color c001 = LumenMirrorLightMath.EvaluateProbeIrradiance(in _probeCpuData[(z1 * gy + y0) * gx + x0], normal, _basisScratch);
            Color c101 = LumenMirrorLightMath.EvaluateProbeIrradiance(in _probeCpuData[(z1 * gy + y0) * gx + x1], normal, _basisScratch);
            Color c011 = LumenMirrorLightMath.EvaluateProbeIrradiance(in _probeCpuData[(z1 * gy + y1) * gx + x0], normal, _basisScratch);
            Color c111 = LumenMirrorLightMath.EvaluateProbeIrradiance(in _probeCpuData[(z1 * gy + y1) * gx + x1], normal, _basisScratch);

            Color c00 = Color.LerpUnclamped(c000, c100, tx);
            Color c10 = Color.LerpUnclamped(c010, c110, tx);
            Color c01 = Color.LerpUnclamped(c001, c101, tx);
            Color c11 = Color.LerpUnclamped(c011, c111, tx);
            Color c0 = Color.LerpUnclamped(c00, c10, ty);
            Color c1 = Color.LerpUnclamped(c01, c11, ty);
            return Color.LerpUnclamped(c0, c1, tz);
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            StepProbeGrid(forceFullBurst: false);
        }

        public void StepProbeGrid(bool forceFullBurst)
        {
            bool allowGlobals = MiyukiAvatarContext.CanWriteGlobals(_context);
            bool baselineLocked = IsStudioBaselineModeActive();

            if (baselineLocked || _activeSpec.ProbeCount <= 0)
            {
                if (allowGlobals)
                {
                    ClearGlobalUniforms();
                    MiyukiLumenMirrorRenderFeature.DisableRuntime();
                }
                return;
            }

            if (_probeBuffer == null || _probeCpuData == null || _allocatedProbeCount != _activeSpec.ProbeCount)
            {
                ResolveSpecAndBuffers(forceRebuild: true);
                if (_probeBuffer == null || _probeCpuData == null) return;
            }

            // Detect active U3 Gaussian Splat asset swaps (strictly gated on splat room being visible!)
            bool splatRoomActive = _backdropController != null &&
                _backdropController.GaussianSplatRoomRoot != null &&
                _backdropController.GaussianSplatRoomRoot.activeInHierarchy;
            GaussianSplatAsset activeSplat = splatRoomActive ? _backdropController.ActiveGaussianSplatAsset : null;
            if (!ReferenceEquals(activeSplat, _lastSampledSplatAsset))
            {
                _lastSampledSplatAsset = activeSplat;
                ExtractSplatRadianceClusters(activeSplat);
                _dirtyFullRebuild = true;
            }

            ComputeGridBounds(out Vector3 gridMin, out Vector3 gridSize);
            int totalProbes = _activeSpec.ProbeCount;
            bool runFull = forceFullBurst || _dirtyFullRebuild;
            int budget = runFull ? totalProbes : Mathf.Max(1, _activeSpec.ProbeUpdatesPerFrame);

            MiyukiEnvironmentDirector.StageDirectionalBounceSh stageBounce = ResolveStageBounceSh();
            Color extTint = Color.Lerp(Color.white, _externalBounceTint, _externalBounceWeight);
            Vector3 mainLightDir = _cachedMainLight != null && _cachedMainLight.isActiveAndEnabled
                ? -_cachedMainLight.transform.forward.normalized
                : new Vector3(0.45f, 0.72f, 0.52f).normalized;
            Color mainLightCol = _cachedMainLight != null && _cachedMainLight.isActiveAndEnabled
                ? (_cachedMainLight.color.linear * Mathf.Clamp(_cachedMainLight.intensity * 0.14f, 0f, 0.35f))
                : new Color(0.16f, 0.15f, 0.14f, 1f);

            int gx = _activeSpec.GridX;
            int gy = _activeSpec.GridY;
            int gz = _activeSpec.GridZ;

            int startIdx = runFull ? 0 : _rollingProbeCursor;
            for (int n = 0; n < budget; n++)
            {
                int idx = (startIdx + n) % totalProbes;
                int iz = idx / (gx * gy);
                int rem = idx - iz * (gx * gy);
                int iy = rem / gx;
                int ix = rem - iy * gx;

                float ux = gx > 1 ? (float)ix / (gx - 1) : 0.5f;
                float uy = gy > 1 ? (float)iy / (gy - 1) : 0.5f;
                float uz = gz > 1 ? (float)iz / (gz - 1) : 0.5f;
                Vector3 probePos = new Vector3(
                    gridMin.x + ux * gridSize.x,
                    gridMin.y + uy * gridSize.y,
                    gridMin.z + uz * gridSize.z);

                _probeCpuData[idx] = ComputeSingleProbeSh3(
                    probePos,
                    uy,
                    in stageBounce,
                    mainLightDir,
                    mainLightCol,
                    extTint);
            }

            _rollingProbeCursor = (startIdx + budget) % totalProbes;
            _dirtyFullRebuild = false;

            _probeBuffer.SetData(_probeCpuData);

            if (allowGlobals)
            {
                Shader.SetGlobalBuffer(ShaderIdSh3ProbeBuffer, _probeBuffer);
                Shader.SetGlobalVector(ShaderIdSh3GridMin, new Vector4(gridMin.x, gridMin.y, gridMin.z, 0f));
                Shader.SetGlobalVector(ShaderIdSh3GridInvSize, new Vector4(
                    1f / Mathf.Max(1e-4f, gridSize.x),
                    1f / Mathf.Max(1e-4f, gridSize.y),
                    1f / Mathf.Max(1e-4f, gridSize.z),
                    0f));
                Shader.SetGlobalVector(ShaderIdSh3GridDims, new Vector4(gx, gy, gz, totalProbes));
                Shader.SetGlobalVector(ShaderIdLumenMirrorConfig, new Vector4(
                    1f,
                    DefaultPbrBounceWeight,
                    DefaultAnimeCelBounceWeight,
                    LumenMirrorLightMath.DefaultCelBandSoftness));

                MiyukiLumenMirrorRenderFeature.ConfigureRuntime(
                    enabled: _activeSpec.SsgiEnabled,
                    rayCount: _activeSpec.SsgiRayCount,
                    ssgiWeight: _activeSpec.SsgiEnabled ? DefaultSsgiWeight : 0f);
            }
        }

        private Sh3ProbeGpuData ComputeSingleProbeSh3(
            Vector3 probePos,
            float normalizedHeight,
            in MiyukiEnvironmentDirector.StageDirectionalBounceSh stageBounce,
            Vector3 mainLightDir,
            Color mainLightCol,
            Color extTint)
        {
            var probe = default(Sh3ProbeGpuData);

            // 1. Tri-band Stage Directional Bounce SH (sky / window horizon / warm floor) modulated by probe height
            float skyHeightBoost = Mathf.Lerp(0.78f, 1.18f, normalizedHeight);
            float floorHeightBoost = Mathf.Lerp(1.22f, 0.72f, normalizedHeight);
            Color skyCol = MultiplyColor(stageBounce.skyTopBounce.linear, extTint) * (0.45f * skyHeightBoost);
            Color horizonCol = MultiplyColor(stageBounce.windowHorizonBounce.linear, extTint) * 0.55f;
            Color floorCol = MultiplyColor(stageBounce.warmFloorBounce.linear, extTint) * (0.48f * floorHeightBoost);

            LumenMirrorLightMath.AddDirectionalLightToProbe(ref probe, Vector3.up, skyCol, _basisScratch);
            LumenMirrorLightMath.AddDirectionalLightToProbe(ref probe, Vector3.down, floorCol, _basisScratch);

            Vector3 domDir = stageBounce.dominantBounceDir.sqrMagnitude > 1e-4f
                ? stageBounce.dominantBounceDir.normalized
                : new Vector3(0.55f, 0.25f, 0.80f).normalized;
            LumenMirrorLightMath.AddDirectionalLightToProbe(ref probe, domDir, horizonCol, _basisScratch);
            LumenMirrorLightMath.AddDirectionalLightToProbe(
                ref probe,
                new Vector3(-domDir.x, 0.15f, -domDir.z).normalized,
                horizonCol * 0.35f,
                _basisScratch);

            // 2. Subtle main-light indirect room bounce contribution
            LumenMirrorLightMath.AddDirectionalLightToProbe(
                ref probe,
                mainLightDir,
                MultiplyColor(mainLightCol, extTint),
                _basisScratch);

            // 3. U3 Gaussian Splat (.spz / KHR_gaussian_splatting .glb) spatial SH3 room lighting injection
            if (_splatClusterCount > 0)
            {
                float clusterScale = 0.85f / _splatClusterCount;
                for (int i = 0; i < _splatClusterCount; i++)
                {
                    Vector3 delta = _splatClusterPositions[i] - probePos;
                    float distSq = delta.sqrMagnitude;
                    if (distSq < 1e-4f) continue;
                    float atten = 1f / (1f + 0.18f * distSq);
                    Vector3 dirToSplat = delta / Mathf.Sqrt(distSq);
                    Color splatRad = MultiplyColor(_splatClusterColors[i], extTint) * (clusterScale * atten);
                    LumenMirrorLightMath.AddDirectionalLightToProbe(ref probe, dirToSplat, splatRad, _basisScratch);
                }
            }

            return probe;
        }

        private void ExtractSplatRadianceClusters(GaussianSplatAsset asset)
        {
            _splatClusterCount = 0;
            if (asset == null || asset.Splats == null || asset.Count <= 0) return;

            int total = asset.Count;
            int step = Mathf.Max(1, total / MaxSplatSampleStridePoints);
            Vector3 stageCenter = (_context != null && _context.AvatarRoot != null)
                ? _context.AvatarRoot.transform.position + DefaultGridCenterOffset
                : transform.position + DefaultGridCenterOffset;
            bool hasSh3 = asset.HasShL3 && asset.ShL3 != null && asset.ShL3.Length >= total;
            Transform splatTransform = (_backdropController != null && _backdropController.GaussianSplatRoomRoot != null)
                ? _backdropController.GaussianSplatRoomRoot.transform
                : null;
            float splatScale = _backdropController != null ? Mathf.Max(0.01f, _backdropController.SplatScale) : 1f;

            for (int i = 0; i < total && _splatClusterCount < MaxSplatSampleStridePoints; i += step)
            {
                SplatGpuData s = asset.Splats[i];
                if (s.Opacity < 0.08f) continue;

                Vector3 scaledLocalPos = s.Position * splatScale;
                Vector3 posWS = splatTransform != null ? splatTransform.TransformPoint(scaledLocalPos) : scaledLocalPos;
                Vector3 viewDirWS = posWS - stageCenter;
                Vector3 viewDirLocal = splatTransform != null
                    ? splatTransform.InverseTransformDirection(viewDirWS)
                    : viewDirWS;
                if (viewDirLocal.sqrMagnitude > 1e-6f) viewDirLocal.Normalize();
                else viewDirLocal = Vector3.forward;

                Vector3 dcRgb = new Vector3(
                    Mathf.Clamp01(s.Color.x),
                    Mathf.Clamp01(s.Color.y),
                    Mathf.Clamp01(s.Color.z));

                Vector3 srgb = hasSh3
                    ? SplatShL3Packed.EvaluateShRgb(dcRgb, in asset.ShL3[i], viewDirLocal, asset.ShDegree)
                    : dcRgb;

                _splatClusterPositions[_splatClusterCount] = posWS;
                _splatClusterColors[_splatClusterCount] = new Color(srgb.x, srgb.y, srgb.z, 1f).linear;
                _splatClusterCount++;
            }
        }

        private MiyukiEnvironmentDirector.StageDirectionalBounceSh ResolveStageBounceSh()
        {
            if (_environmentDirector != null)
            {
                MiyukiEnvironmentDirector.StageDirectionalBounceSh sh = _environmentDirector.LastAppliedStageBounceSh;
                if (sh.IsFinite()) return sh;
            }
            return new MiyukiEnvironmentDirector.StageDirectionalBounceSh
            {
                skyTopBounce = new Color(0.32f, 0.42f, 0.62f, 1f),
                windowHorizonBounce = new Color(0.58f, 0.56f, 0.64f, 1f),
                warmFloorBounce = new Color(0.42f, 0.34f, 0.28f, 1f),
                characterRimTint = new Color(0.75f, 0.85f, 1.0f, 1f),
                dominantBounceDir = new Vector3(0.45f, 0.25f, 0.85f).normalized
            };
        }

        private void ComputeGridBounds(out Vector3 min, out Vector3 size)
        {
            Vector3 center = (_context != null && _context.AvatarRoot != null)
                ? _context.AvatarRoot.transform.position + DefaultGridCenterOffset
                : transform.position + DefaultGridCenterOffset;
            min = center - DefaultGridHalfExtent;
            size = DefaultGridHalfExtent * 2f;
        }

        private bool IsStudioBaselineModeActive()
        {
            if (_studioVolume == null) return false;
            VolumeProfile profile = _studioVolume.sharedProfile != null ? _studioVolume.sharedProfile : _studioVolume.profile;
            if (profile == null) return false;
            return profile.TryGet(out ColorAdjustments ca) && ca != null && !ca.active;
        }

        private void ResolveSpecAndBuffers(bool forceRebuild)
        {
            LumenMirrorTierSpec next = LumenMirrorLightMath.ResolveTierSpec(
                _configuredTier,
                _vramProfileName,
                _longevityTierName,
                _thermalTierName,
                SystemInfo.supportsComputeShaders,
                _highAccuracyRtBoost);

            bool sizeChanged = next.ProbeCount != _allocatedProbeCount;
            _activeSpec = next;

            if (next.ProbeCount <= 0)
            {
                ReleaseProbeBuffer();
                if (MiyukiAvatarContext.CanWriteGlobals(_context))
                {
                    ClearGlobalUniforms();
                    MiyukiLumenMirrorRenderFeature.DisableRuntime();
                }
                return;
            }

            if (sizeChanged || forceRebuild || _probeBuffer == null || _probeCpuData == null)
            {
                ReleaseProbeBuffer();
                _allocatedProbeCount = next.ProbeCount;
                _probeCpuData = new Sh3ProbeGpuData[_allocatedProbeCount];
                _probeBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured,
                    _allocatedProbeCount,
                    Marshal.SizeOf<Sh3ProbeGpuData>());
                _rollingProbeCursor = 0;
                _dirtyFullRebuild = true;
            }
        }

        private void ReleaseProbeBuffer()
        {
            if (_probeBuffer != null)
            {
                if (MiyukiAvatarContext.CanWriteGlobals(_context))
                {
                    Shader.SetGlobalBuffer(ShaderIdSh3ProbeBuffer, (GraphicsBuffer)null);
                }
                _probeBuffer.Dispose();
                _probeBuffer = null;
            }
            _allocatedProbeCount = 0;
            _probeCpuData = null;
        }

        private void SubscribeEnvironmentEvents()
        {
            if (_subscribedToEnvironment || _environmentDirector == null) return;
            _environmentDirector.OnLookStateApplied += HandleLookStateApplied;
            _environmentDirector.OnWeatherPresetChanged += HandleWeatherPresetChanged;
            _subscribedToEnvironment = true;
        }

        private void UnsubscribeEnvironmentEvents()
        {
            if (!_subscribedToEnvironment || _environmentDirector == null) return;
            _environmentDirector.OnLookStateApplied -= HandleLookStateApplied;
            _environmentDirector.OnWeatherPresetChanged -= HandleWeatherPresetChanged;
            _subscribedToEnvironment = false;
        }

        private void HandleLookStateApplied(WorkPeriod _)
        {
            _dirtyFullRebuild = true;
        }

        private void HandleWeatherPresetChanged(WeatherPreset _)
        {
            _dirtyFullRebuild = true;
        }

        private void CacheMainDirectionalLightOnce()
        {
            if (_cachedMainLight != null) return;
            Light sun = RenderSettings.sun;
            if (sun != null && sun.type == LightType.Directional)
            {
                _cachedMainLight = sun;
            }
        }

        public static void ClearGlobalUniforms()
        {
            Shader.SetGlobalVector(ShaderIdLumenMirrorConfig, Vector4.zero);
            Shader.SetGlobalVector(ShaderIdSh3GridDims, Vector4.zero);
            Shader.SetGlobalBuffer(ShaderIdSh3ProbeBuffer, (GraphicsBuffer)null);
        }

        private static Color MultiplyColor(Color a, Color b) =>
            new Color(a.r * b.r, a.g * b.g, a.b * b.b, 1f);
    }
}

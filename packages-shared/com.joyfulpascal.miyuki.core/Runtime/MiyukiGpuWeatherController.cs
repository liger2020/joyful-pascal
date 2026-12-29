using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Pure HLSL Compute GPU Weather VFX renderer (12K default / 24K High tier curl-noise particles)
    /// submitted in a single Graphics.RenderMeshIndirect draw call with URP 17.6 soft scene depth fade
    /// and alpha-safe premultiplied blending. Honors IsWeatherCaptureHidden, skips UI/Overlay cameras,
    /// and exposes deterministic SimulateToTime() for batch visual QA. Zero Find* calls in Update/LateUpdate.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class MiyukiGpuWeatherController : MonoBehaviour
    {
        public const string ComputeResourcePath = "Shaders/MiyukiGpuWeather";
        public const string ShaderName = "Miyuki/GpuWeatherParticle";
        public const int BalancedParticleCapacity = 12288;
        public const int HighParticleCapacity = 24576;
        public const int ClearDustMoteCount = 384;
        private const int ThreadGroupSize = 256;

        [StructLayout(LayoutKind.Sequential)]
        public struct GpuWeatherParticleData
        {
            public Vector3 Position;
            public float Age;
            public Vector3 Velocity;
            public float Lifetime;
            public Vector4 Color;
            public float Size;
            public float Rotation;
            public float SpinSpeed;
            public uint Flags;

            public const int StrideBytes = 64;
        }

        private static readonly int IdParticles = Shader.PropertyToID("_Particles");
        private static readonly int IdIndirectDrawArgs = Shader.PropertyToID("_IndirectDrawArgs");
        private static readonly int IdParticleCount = Shader.PropertyToID("_ParticleCount");
        private static readonly int IdActiveCount = Shader.PropertyToID("_ActiveCount");
        private static readonly int IdWeatherPreset = Shader.PropertyToID("_WeatherPreset");
        private static readonly int IdSeed = Shader.PropertyToID("_Seed");
        private static readonly int IdDeltaTime = Shader.PropertyToID("_DeltaTime");
        private static readonly int IdElapsedTime = Shader.PropertyToID("_ElapsedTime");
        private static readonly int IdFloorY = Shader.PropertyToID("_FloorY");
        private static readonly int IdWindowBackWallZ = Shader.PropertyToID("_WindowBackWallZ");
        private static readonly int IdRestrictBehindWindow = Shader.PropertyToID("_RestrictBehindWindow");
        private static readonly int IdVolumeCenter = Shader.PropertyToID("_VolumeCenter");
        private static readonly int IdVolumeExtents = Shader.PropertyToID("_VolumeExtents");
        private static readonly int IdAmbientTint = Shader.PropertyToID("_AmbientTint");

        private static readonly int MatIdWeatherAtlas = Shader.PropertyToID("_WeatherAtlas");
        private static readonly int MatIdGlobalOpacity = Shader.PropertyToID("_GlobalOpacity");
        private static readonly int MatIdInvSoftFadeMeters = Shader.PropertyToID("_InvSoftFadeMeters");
        private static readonly int MatIdLocalToWorld = Shader.PropertyToID("_WeatherLocalToWorld");

        private static ComputeShader s_cachedCompute;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticComputeCache()
        {
            s_cachedCompute = null;
        }

        private ComputeShader _compute;
        private int _kernelInit = -1;
        private int _kernelStep = -1;

        private GraphicsBuffer _particleBuffer;
        private GraphicsBuffer _indirectDrawArgsBuffer;
        private Material _material;
        private Mesh _quadMesh;
        private Texture2D _atlasTexture;
        private Transform _spaceTransform;

        private int _capacity;
        private int _activeCount;
        private WeatherPreset _preset = WeatherPreset.Clear;
        private bool _backdropVisible;
        private bool _captureHidden;
        private bool _restrictBehindWindow = true;
        private Vector3 _volumeCenter = new Vector3(0f, 1.85f, -2.55f);
        private Vector3 _volumeExtents = new Vector3(1.35f, 0.72f, 0.28f);
        private float _floorY = 0.85f;
        private float _windowBackWallZ = -2.26f;
        private Color _ambientTint = new Color(1f, 0.94f, 0.82f, 1f);
        private float _elapsedTime;
        private float _densityScale = 1.0f;
        private bool _initializedBuffer;
        private bool _subscribed;

        public int ParticleCapacity => _capacity;
        public int ActiveParticleCount => _activeCount;
        public float DensityScale => _densityScale;
        public WeatherPreset ActivePreset => _preset;
        public float ElapsedTime => _elapsedTime;
        public bool IsBackdropVisible => _backdropVisible;
        public bool IsCaptureHidden => _captureHidden;
        public bool IsReady =>
            SystemInfo.supportsComputeShaders &&
            SystemInfo.graphicsShaderLevel >= 45 &&
            SystemInfo.maxComputeWorkGroupSize >= ThreadGroupSize &&
            _compute != null &&
            _kernelStep >= 0 &&
            _particleBuffer != null && _particleBuffer.IsValid() &&
            _indirectDrawArgsBuffer != null && _indirectDrawArgsBuffer.IsValid() &&
            _material != null &&
            _quadMesh != null;

        private void OnEnable()
        {
            SubscribeCameraCallback();
        }

        private void OnDisable()
        {
            UnsubscribeCameraCallback();
        }

        private void OnDestroy()
        {
            UnsubscribeCameraCallback();
            ReleaseAllResources();
        }

        public bool Initialize(Texture2D sdfAtlas, Transform spaceTransform, int capacity = BalancedParticleCapacity)
        {
            _atlasTexture = sdfAtlas;
            _spaceTransform = spaceTransform != null ? spaceTransform : transform;

            int safeCapacity = Mathf.Clamp(capacity, ThreadGroupSize, HighParticleCapacity);
            // Round to multiple of 256 for clean dispatch
            safeCapacity = ((safeCapacity + ThreadGroupSize - 1) / ThreadGroupSize) * ThreadGroupSize;

            EnsureCompute();
            EnsureQuadMesh();
            EnsureMaterial();

            if (!SystemInfo.supportsComputeShaders ||
                SystemInfo.graphicsShaderLevel < 45 ||
                SystemInfo.maxComputeWorkGroupSize < ThreadGroupSize ||
                _compute == null || _kernelStep < 0 || _material == null)
            {
                return false;
            }

            if (_particleBuffer == null || !_particleBuffer.IsValid() || _capacity != safeCapacity)
            {
                ReleaseBuffers();
                _capacity = safeCapacity;
                _particleBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured,
                    _capacity,
                    GpuWeatherParticleData.StrideBytes);
                _indirectDrawArgsBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
                    5,
                    sizeof(uint));
                _indirectDrawArgsBuffer.SetData(new uint[] { 6u, 0u, 0u, 0u, 0u });
                _initializedBuffer = false;
            }

            if (_atlasTexture != null)
            {
                _material.SetTexture(MatIdWeatherAtlas, _atlasTexture);
            }
            _material.SetBuffer(IdParticles, _particleBuffer);

            if (!_initializedBuffer)
            {
                ReinitializeParticlesDeterministic();
            }

            return IsReady;
        }

        public void SetTier(bool highTier)
        {
            int targetCap = highTier ? HighParticleCapacity : BalancedParticleCapacity;
            if (_capacity != targetCap && _atlasTexture != null)
            {
                Initialize(_atlasTexture, _spaceTransform, targetCap);
            }
        }

        public void ApplyState(
            WeatherPreset preset,
            bool backdropVisible,
            bool captureHidden,
            bool restrictBehindWindow,
            Vector3 volumeCenter,
            Vector3 volumeExtents,
            float floorY,
            float windowBackWallZ,
            Color ambientTint,
            Transform spaceTransform = null)
        {
            if (spaceTransform != null)
            {
                _spaceTransform = spaceTransform;
            }

            Vector3 clampedExtents = new Vector3(
                Mathf.Max(0.25f, volumeExtents.x),
                Mathf.Max(0.25f, volumeExtents.y),
                Mathf.Max(0.08f, volumeExtents.z));

            bool geometryChanged =
                _preset != preset ||
                _restrictBehindWindow != restrictBehindWindow ||
                (_volumeCenter - volumeCenter).sqrMagnitude > 1e-4f ||
                (_volumeExtents - clampedExtents).sqrMagnitude > 1e-4f ||
                Mathf.Abs(_floorY - floorY) > 1e-3f;

            _preset = preset;
            _backdropVisible = backdropVisible;
            _captureHidden = captureHidden;
            _restrictBehindWindow = restrictBehindWindow;
            _volumeCenter = volumeCenter;
            _volumeExtents = clampedExtents;
            _floorY = floorY;
            _windowBackWallZ = windowBackWallZ;
            _ambientTint = ambientTint;
            _activeCount = ComputeScaledActiveCount(preset, _capacity, _densityScale);

            if (IsReady && (!_initializedBuffer || geometryChanged))
            {
                ReinitializeParticlesDeterministic();
            }
        }

        /// <summary>
        /// Round 1 (#42 / C14): Smoothly scales active GPU weather particle density &amp; opacity
        /// without forcing a full particle buffer re-init.
        /// </summary>
        public void SetDensityScale(float density01)
        {
            float safe = (float.IsNaN(density01) || float.IsInfinity(density01))
                ? 1.0f
                : Mathf.Clamp(density01, 0.0f, 1.0f);
            if (Mathf.Abs(safe - _densityScale) < 0.0005f) return;
            _densityScale = safe;
            _activeCount = ComputeScaledActiveCount(_preset, _capacity, _densityScale);
            if (_indirectDrawArgsBuffer != null && _indirectDrawArgsBuffer.IsValid())
            {
                _indirectDrawArgsBuffer.SetData(new uint[] { 6u, (uint)Mathf.Min(_activeCount, _capacity), 0u, 0u, 0u });
            }
        }

        public void SetCaptureHidden(bool hidden)
        {
            _captureHidden = hidden;
        }

        public void Step(float deltaTime)
        {
            if (!IsReady || !_backdropVisible || _captureHidden || _activeCount <= 0)
            {
                return;
            }

            float dt = Mathf.Clamp(deltaTime, 0f, 0.05f);
            if (dt <= 1e-6f) return;

            _elapsedTime += dt;
            DispatchStepKernel(dt);
        }

        /// <summary>
        /// Deterministically resets the GPU particle buffer from a fixed preset seed and simulates
        /// forward to the requested timestamp in fixed substeps for reproducible batch visual QA.
        /// </summary>
        public void SimulateToTime(float seconds)
        {
            if (!IsReady) return;

            float clampedSec = (!float.IsNaN(seconds) && !float.IsInfinity(seconds))
                ? Mathf.Clamp(seconds, 0f, 20f)
                : 0f;

            ReinitializeParticlesDeterministic();
            if (_activeCount <= 0 || clampedSec <= 1e-5f) return;

            const float substep = 0.04f;
            float remaining = clampedSec;
            while (remaining > 1e-5f)
            {
                float step = Mathf.Min(substep, remaining);
                _elapsedTime += step;
                DispatchStepKernel(step);
                remaining -= step;
            }
        }

        /// <summary>
        /// Diagnostic/test-only GPU readback of particle samples for verifying determinism and bounds.
        /// </summary>
        public bool TryReadbackParticles(GpuWeatherParticleData[] destination, int count)
        {
            if (!IsReady || destination == null || count <= 0 || count > destination.Length || count > _capacity)
            {
                return false;
            }
            _particleBuffer.GetData(destination, 0, 0, count);
            return true;
        }

        private static int ComputeScaledActiveCount(WeatherPreset preset, int capacity, float densityScale)
        {
            int baseCount = ComputeTargetActiveCount(preset, capacity);
            if (baseCount <= 0) return 0;
            float clamped = Mathf.Clamp01(densityScale);
            if (clamped <= 0.001f) return 0;
            return Mathf.Clamp(Mathf.RoundToInt(baseCount * clamped), 1, capacity);
        }

        private static int ComputeTargetActiveCount(WeatherPreset preset, int capacity)
        {
            if (capacity <= 0) return 0;
            switch (preset)
            {
                case WeatherPreset.Clear:
                    return Mathf.Min(ClearDustMoteCount, capacity);
                case WeatherPreset.ShootingStars:
                    return Mathf.Min(Mathf.Max(2048, capacity / 2), capacity);
                case WeatherPreset.Fireworks:
                    return Mathf.Min(Mathf.Max(4096, (capacity * 2) / 3), capacity);
                default:
                    // LightRain, Snowflakes, CherryBlossoms use full 12K / 24K capacity
                    return capacity;
            }
        }

        private uint ComputeDeterministicSeed()
        {
            return 0x57454154u ^ ((uint)_preset * 7919u) ^ (_restrictBehindWindow ? 0x1357u : 0x2468u);
        }

        private void ReinitializeParticlesDeterministic()
        {
            if (!IsReady) return;
            _elapsedTime = 0f;
            BindCommonComputeUniforms(0f);
            _compute.SetBuffer(_kernelInit, IdParticles, _particleBuffer);
            _compute.SetBuffer(_kernelInit, IdIndirectDrawArgs, _indirectDrawArgsBuffer);
            int groups = (_capacity + ThreadGroupSize - 1) / ThreadGroupSize;
            _compute.Dispatch(_kernelInit, groups, 1, 1);
            _initializedBuffer = true;
        }

        private void DispatchStepKernel(float dt)
        {
            BindCommonComputeUniforms(dt);
            _compute.SetBuffer(_kernelStep, IdParticles, _particleBuffer);
            _compute.SetBuffer(_kernelStep, IdIndirectDrawArgs, _indirectDrawArgsBuffer);
            int groups = Math.Max(1, (_activeCount + ThreadGroupSize - 1) / ThreadGroupSize);
            _compute.Dispatch(_kernelStep, groups, 1, 1);
        }

        private void BindCommonComputeUniforms(float dt)
        {
            _compute.SetInt(IdParticleCount, _capacity);
            _compute.SetInt(IdActiveCount, _activeCount);
            _compute.SetInt(IdWeatherPreset, (int)_preset);
            _compute.SetInt(IdSeed, unchecked((int)ComputeDeterministicSeed()));
            _compute.SetFloat(IdDeltaTime, dt);
            _compute.SetFloat(IdElapsedTime, _elapsedTime);
            _compute.SetFloat(IdFloorY, _floorY);
            _compute.SetFloat(IdWindowBackWallZ, _windowBackWallZ);
            _compute.SetInt(IdRestrictBehindWindow, _restrictBehindWindow ? 1 : 0);
            _compute.SetVector(IdVolumeCenter, new Vector4(_volumeCenter.x, _volumeCenter.y, _volumeCenter.z, 1f));
            _compute.SetVector(IdVolumeExtents, new Vector4(_volumeExtents.x, _volumeExtents.y, _volumeExtents.z, 0f));
            _compute.SetVector(IdAmbientTint, new Vector4(_ambientTint.r, _ambientTint.g, _ambientTint.b, _ambientTint.a));
        }

        private void HandleBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (cam == null || !isActiveAndEnabled || !gameObject.activeInHierarchy)
            {
                return;
            }
            if (!IsReady || !_backdropVisible || _captureHidden || _activeCount <= 0)
            {
                return;
            }
            if (cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection)
            {
                return;
            }
            if ((cam.cullingMask & (1 << gameObject.layer)) == 0)
            {
                return;
            }
            if (string.Equals(cam.name, "MiyukiUiOverlayCamera", StringComparison.Ordinal) ||
                string.Equals(cam.name, "MiyukiOverlaySsaaCamera", StringComparison.Ordinal))
            {
                return;
            }

            Transform space = _spaceTransform != null ? _spaceTransform : transform;
            Matrix4x4 l2w = space.localToWorldMatrix;
            _material.SetMatrix(MatIdLocalToWorld, l2w);
            _material.SetBuffer(IdParticles, _particleBuffer);
            if (_atlasTexture != null)
            {
                _material.SetTexture(MatIdWeatherAtlas, _atlasTexture);
            }
            float baseOpacity = _preset == WeatherPreset.Clear ? 0.65f : 1.0f;
            float opacity = baseOpacity * Mathf.Lerp(0.45f, 1.0f, Mathf.Clamp01(_densityScale));
            _material.SetFloat(MatIdGlobalOpacity, opacity);
            _material.SetFloat(MatIdInvSoftFadeMeters, _restrictBehindWindow ? 8.0f : 3.5f);

            Vector3 worldCenter = l2w.MultiplyPoint3x4(_volumeCenter);
            Vector3 worldSize = _volumeExtents * 2.5f + new Vector3(2f, 2f, 2f);

            var rp = new RenderParams(_material)
            {
                camera = cam,
                layer = gameObject.layer,
                worldBounds = new Bounds(worldCenter, worldSize),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
            };

            Graphics.RenderMeshIndirect(rp, _quadMesh, _indirectDrawArgsBuffer, 1);
        }

        private void EnsureCompute()
        {
            if (_compute != null && _kernelStep >= 0) return;
            if (!SystemInfo.supportsComputeShaders) return;
            if (s_cachedCompute == null)
            {
                s_cachedCompute = Resources.Load<ComputeShader>(ComputeResourcePath);
            }
            if (s_cachedCompute == null) return;
            _compute = s_cachedCompute;
            _kernelInit = _compute.FindKernel("CS_InitWeather");
            _kernelStep = _compute.FindKernel("CS_StepWeather");
        }

        private void EnsureQuadMesh()
        {
            if (_quadMesh != null) return;
            _quadMesh = new Mesh
            {
                name = "MiyukiGpuWeatherQuad",
                hideFlags = HideFlags.HideAndDontSave
            };
            _quadMesh.vertices = new[]
            {
                new Vector3(-1f, -1f, 0f),
                new Vector3( 1f, -1f, 0f),
                new Vector3( 1f,  1f, 0f),
                new Vector3(-1f,  1f, 0f)
            };
            _quadMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _quadMesh.bounds = new Bounds(Vector3.zero, new Vector3(24f, 24f, 24f));
        }

        private void EnsureMaterial()
        {
            if (_material != null) return;
            Shader shader = Shader.Find(ShaderName);
            if (shader == null || !shader.isSupported) return;
            _material = new Material(shader)
            {
                name = "MiyukiGpuWeatherRuntimeMat",
                hideFlags = HideFlags.HideAndDontSave
            };
        }

        private void SubscribeCameraCallback()
        {
            if (_subscribed) return;
            RenderPipelineManager.beginCameraRendering += HandleBeginCameraRendering;
            _subscribed = true;
        }

        private void UnsubscribeCameraCallback()
        {
            if (!_subscribed) return;
            RenderPipelineManager.beginCameraRendering -= HandleBeginCameraRendering;
            _subscribed = false;
        }

        private void ReleaseBuffers()
        {
            if (_particleBuffer != null)
            {
                _particleBuffer.Release();
                _particleBuffer.Dispose();
                _particleBuffer = null;
            }
            if (_indirectDrawArgsBuffer != null)
            {
                _indirectDrawArgsBuffer.Release();
                _indirectDrawArgsBuffer.Dispose();
                _indirectDrawArgsBuffer = null;
            }
            _capacity = 0;
            _activeCount = 0;
            _initializedBuffer = false;
        }

        private void ReleaseAllResources()
        {
            ReleaseBuffers();
            if (_material != null)
            {
                if (Application.isPlaying) Destroy(_material);
                else DestroyImmediate(_material);
                _material = null;
            }
            if (_quadMesh != null)
            {
                if (Application.isPlaying) Destroy(_quadMesh);
                else DestroyImmediate(_quadMesh);
                _quadMesh = null;
            }
        }
    }
}

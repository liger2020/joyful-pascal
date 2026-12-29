using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// URP 17.6 Forward+ GPU renderer for 3D Gaussian Splatting stages.
    /// Runs 100% GPU frustum culling + 4-pass 8-bit Device Radix Sort via MiyukiGaussianSplatSort.compute
    /// every frame (zero CPU sort stalls or 5cm/5deg hysteresis pop) and submits instanced Gaussian
    /// billboards via Graphics.RenderMeshIndirect. Retains managed CPU fallback (SortIfCameraMoved /
    /// TryCopySortIndices) for software contexts and EditMode unit tests.
    /// Zero Find* calls in Update/LateUpdate.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class GaussianSplatRenderer : MonoBehaviour
    {
        public const string ShaderName = "Miyuki/GaussianSplat";
        public const string SortComputeResourcePath = "Shaders/MiyukiGaussianSplatSort";

        private static readonly int ShaderIdSplatBuffer = Shader.PropertyToID("_SplatBuffer");
        private static readonly int ShaderIdShL1Buffer = Shader.PropertyToID("_ShL1Buffer");
        private static readonly int ShaderIdShL3Buffer = Shader.PropertyToID("_ShL3Buffer");
        private static readonly int ShaderIdSortIndices = Shader.PropertyToID("_SortIndices");
        private static readonly int ShaderIdExposure = Shader.PropertyToID("_Exposure");
        private static readonly int ShaderIdSplatScale = Shader.PropertyToID("_SplatScale");
        private static readonly int ShaderIdMoodTint = Shader.PropertyToID("_MoodTint");
        private static readonly int ShaderIdLocalToWorld = Shader.PropertyToID("_SplatLocalToWorld");
        private static readonly int ShaderIdWorldToLocal = Shader.PropertyToID("_SplatWorldToLocal");
        private static readonly int ShaderIdHasShL1 = Shader.PropertyToID("_HasShL1");
        private static readonly int ShaderIdHasShL3 = Shader.PropertyToID("_HasShL3");
        private static readonly int ShaderIdShDegree = Shader.PropertyToID("_ShDegree");
        private static readonly int ShaderIdDepthOcclusionEnabled = Shader.PropertyToID("_DepthOcclusionEnabled");
        private static readonly int ShaderIdDepthOcclusionSoftness = Shader.PropertyToID("_DepthOcclusionSoftness");
        private static readonly int ShaderIdZTestMode = Shader.PropertyToID("_ZTestMode");

        private static readonly int CsIdKeysIn = Shader.PropertyToID("_KeysIn");
        private static readonly int CsIdValuesIn = Shader.PropertyToID("_ValuesIn");
        private static readonly int CsIdKeysOut = Shader.PropertyToID("_KeysOut");
        private static readonly int CsIdValuesOut = Shader.PropertyToID("_ValuesOut");
        private static readonly int CsIdVisibleCountBuffer = Shader.PropertyToID("_VisibleCountBuffer");
        private static readonly int CsIdIndirectDrawArgs = Shader.PropertyToID("_IndirectDrawArgs");
        private static readonly int CsIdIndirectDispatchArgs = Shader.PropertyToID("_IndirectDispatchArgs");
        private static readonly int CsIdSortMetaBuffer = Shader.PropertyToID("_SortMetaBuffer");
        private static readonly int CsIdBlockHistograms = Shader.PropertyToID("_BlockHistograms");
        private static readonly int CsIdBucketOffsets = Shader.PropertyToID("_BucketOffsets");
        private static readonly int CsIdSplatCount = Shader.PropertyToID("_SplatCount");
        private static readonly int CsIdBitShift = Shader.PropertyToID("_BitShift");
        private static readonly int CsIdEnableFrustumCull = Shader.PropertyToID("_EnableFrustumCull");
        private static readonly int CsIdMaxStageAxisScale = Shader.PropertyToID("_MaxStageAxisScale");
        private static readonly int CsIdCameraPosWS = Shader.PropertyToID("_CameraPosWS");
        private static readonly int CsIdCameraFwdWS = Shader.PropertyToID("_CameraFwdWS");
        private static readonly int CsIdFrustumPlanes = Shader.PropertyToID("_FrustumPlanes");

        private const float CameraMoveThresholdSqr = 0.0025f; // 5 cm (CPU fallback)
        private const float CameraForwardDotThreshold = 0.996f; // ~5 degrees (CPU fallback)
        private const int RadixBlockSize = 256;

        private static ComputeShader s_cachedSortCompute;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticSortComputeCache()
        {
            s_cachedSortCompute = null;
        }

        private GaussianSplatAsset _asset;
        private int _splatCount;
        private int _maxSortBlocks;
        private float _exposure = 1.0f;
        private float _splatScale = 1.0f;
        private float _densityScale = 1.0f;
        private bool _pausedForHibernation;
        private Color _moodTint = Color.white;
        private bool _hasShL1;
        private bool _hasShL3;
        private int _shDegree;
        private bool _depthOcclusionEnabled = true;
        private float _depthOcclusionSoftness = 0.06f;

        private GraphicsBuffer _splatBuffer;
        private GraphicsBuffer _shL1Buffer;
        private GraphicsBuffer _shL3Buffer;
        private GraphicsBuffer _sortIndexBuffer; // ValuesA (final sorted indices after Pass 3)
        private GraphicsBuffer _valuesBBuffer;
        private GraphicsBuffer _keysABuffer;
        private GraphicsBuffer _keysBBuffer;
        private GraphicsBuffer _visibleCountBuffer;
        private GraphicsBuffer _indirectDrawArgsBuffer;
        private GraphicsBuffer _indirectDispatchArgsBuffer;
        private GraphicsBuffer _sortMetaBuffer;
        private GraphicsBuffer _blockHistogramsBuffer;
        private GraphicsBuffer _bucketOffsetsBuffer;

        private ComputeShader _sortCompute;
        private int _kernelResetCounters = -1;
        private int _kernelFrustumCull = -1;
        private int _kernelPrepareSort = -1;
        private int _kernelHistogram = -1;
        private int _kernelPrefixSum = -1;
        private int _kernelScatter = -1;

        private Material _material;
        private Mesh _quadMesh;

        private uint[] _sortIndices;
        private float[] _sortDepthKeys;
        private readonly Plane[] _frustumPlanesScratch = new Plane[6];
        private readonly Vector4[] _frustumPlaneVecScratch = new Vector4[6];
        private readonly uint[] _readbackSingleUint = new uint[1];
        private bool _hasSortedCameraState;
        private Vector3 _lastSortCamPos;
        private Vector3 _lastSortCamFwd;
        private Matrix4x4 _lastSortMatrix;
        private int _sortExecutionCount;
        private int _gpuSortDispatchCount;
        private bool _subscribedToBeginCamera;

        public int SplatCount => _splatCount;
        public float DensityScale => _densityScale;
        public bool PausedForHibernation => _pausedForHibernation;
        public int EffectiveSplatCount =>
            _splatCount <= 0 || _pausedForHibernation
                ? 0
                : Mathf.Clamp(Mathf.RoundToInt(_splatCount * _densityScale), 1, _splatCount);
        public float Exposure => _exposure;
        public float SplatScale => _splatScale;
        public Color MoodTint => _moodTint;
        public GaussianSplatAsset ActiveAsset => _asset;
        public Material RuntimeMaterial => _material;
        public int SortExecutionCount => _sortExecutionCount;
        public int GpuSortDispatchCount => _gpuSortDispatchCount;
        public bool HasShL1 => _hasShL1;
        public bool HasShL3 => _hasShL3;
        public int ShDegree => _shDegree;
        public bool DepthOcclusionEnabled => _depthOcclusionEnabled;
        public float DepthOcclusionSoftness => _depthOcclusionSoftness;
        public bool HasGpuBuffers =>
            _splatBuffer != null && _splatBuffer.IsValid() &&
            _sortIndexBuffer != null && _sortIndexBuffer.IsValid();
        public bool IsGpuSortReady =>
            SystemInfo.supportsComputeShaders &&
            _sortCompute != null &&
            _kernelScatter >= 0 &&
            HasGpuBuffers &&
            _keysABuffer != null && _keysABuffer.IsValid() &&
            _indirectDrawArgsBuffer != null && _indirectDrawArgsBuffer.IsValid();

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

        public bool LoadSplats(GaussianSplatAsset asset)
        {
            if (asset == null || asset.Splats == null || asset.Splats.Length == 0)
            {
                return false;
            }

            ReleaseGpuBuffers();

            _asset = asset;
            _splatCount = asset.Splats.Length;
            _hasShL1 = asset.HasShL1;
            _hasShL3 = asset.HasShL3;
            _shDegree = _hasShL3 ? Mathf.Clamp(asset.ShDegree, 1, 3) : (_hasShL1 ? 1 : 0);
            _maxSortBlocks = Math.Max(1, (_splatCount + RadixBlockSize - 1) / RadixBlockSize);

            if (_sortIndices == null || _sortIndices.Length != _splatCount)
            {
                _sortIndices = new uint[_splatCount];
            }
            if (_sortDepthKeys == null || _sortDepthKeys.Length != _splatCount)
            {
                _sortDepthKeys = new float[_splatCount];
            }
            for (int i = 0; i < _splatCount; i++)
            {
                _sortIndices[i] = (uint)i;
                _sortDepthKeys[i] = 0f;
            }

            EnsureQuadMesh();
            EnsureMaterial();
            EnsureSortCompute();

            bool gpuComputeSupported =
                SystemInfo.supportsComputeShaders &&
                SystemInfo.graphicsShaderLevel >= 45 &&
                SystemInfo.maxComputeWorkGroupSize >= 256;

            if (gpuComputeSupported)
            {
                _splatBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _splatCount, SplatGpuData.StrideBytes);
                _splatBuffer.SetData(asset.Splats);

                // M1: When _hasShL3 is active, shader reads _ShL3Buffer directly (no redundant 30 MB _shL1Buffer)
                if (_hasShL1 && !_hasShL3)
                {
                    _shL1Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _splatCount, SplatShL1Packed.StrideBytes);
                    _shL1Buffer.SetData(asset.ShL1);
                }
                else
                {
                    _shL1Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, SplatShL1Packed.StrideBytes);
                    _shL1Buffer.SetData(new[] { default(SplatShL1Packed) });
                }

                if (_hasShL3)
                {
                    _shL3Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _splatCount, SplatShL3Packed.StrideBytes);
                    _shL3Buffer.SetData(asset.ShL3);
                }
                else
                {
                    _shL3Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, SplatShL3Packed.StrideBytes);
                    _shL3Buffer.SetData(new[] { default(SplatShL3Packed) });
                }

                _sortIndexBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _splatCount, sizeof(uint));
                _sortIndexBuffer.SetData(_sortIndices);

                _valuesBBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _splatCount, sizeof(uint));
                _keysABuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _splatCount, sizeof(uint));
                _keysBBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _splatCount, sizeof(uint));
                _visibleCountBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
                _visibleCountBuffer.SetData(new uint[] { (uint)_splatCount });

                _indirectDrawArgsBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
                    5,
                    sizeof(uint));
                _indirectDrawArgsBuffer.SetData(new uint[] { 6u, (uint)_splatCount, 0u, 0u, 0u });

                _indirectDispatchArgsBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
                    3,
                    sizeof(uint));
                _indirectDispatchArgsBuffer.SetData(new uint[] { (uint)_maxSortBlocks, 1u, 1u });

                _sortMetaBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 2, sizeof(uint));
                _sortMetaBuffer.SetData(new uint[] { (uint)_splatCount, (uint)_maxSortBlocks });

                _blockHistogramsBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured,
                    RadixBlockSize * _maxSortBlocks,
                    sizeof(uint));
                _bucketOffsetsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, RadixBlockSize, sizeof(uint));
            }

            ApplyMaterialState();
            _hasSortedCameraState = false;
            return true;
        }

        public void SetExposure(float exposure)
        {
            float safe = (!float.IsNaN(exposure) && !float.IsInfinity(exposure))
                ? Mathf.Clamp(exposure, 0.1f, 4.0f)
                : 1.0f;
            _exposure = safe;
            if (_material != null)
            {
                _material.SetFloat(ShaderIdExposure, _exposure);
            }
        }

        public void SetScale(float scale)
        {
            float safe = (!float.IsNaN(scale) && !float.IsInfinity(scale))
                ? Mathf.Clamp(scale, 0.1f, 3.0f)
                : 1.0f;
            _splatScale = safe;
            if (_material != null)
            {
                _material.SetFloat(ShaderIdSplatScale, ComputeEffectiveSplatScale());
            }
        }

        public void SetDensityScale(float densityScale)
        {
            float safe = (!float.IsNaN(densityScale) && !float.IsInfinity(densityScale))
                ? Mathf.Clamp(densityScale, 0.25f, 1.0f)
                : 1.0f;
            if (Mathf.Abs(safe - _densityScale) > 1e-4f)
            {
                _hasSortedCameraState = false;
            }
            _densityScale = safe;
            if (_material != null)
            {
                _material.SetFloat(ShaderIdSplatScale, ComputeEffectiveSplatScale());
            }
        }

        public void SetPausedForHibernation(bool paused)
        {
            _pausedForHibernation = paused;
        }

        public void SetDepthOcclusion(bool enabled, float softness = 0.06f)
        {
            _depthOcclusionEnabled = enabled;
            _depthOcclusionSoftness = (!float.IsNaN(softness) && !float.IsInfinity(softness))
                ? Mathf.Clamp(softness, 0.005f, 0.5f)
                : 0.06f;
            if (_material != null)
            {
                _material.SetFloat(ShaderIdDepthOcclusionEnabled, _depthOcclusionEnabled ? 1f : 0f);
                _material.SetFloat(ShaderIdDepthOcclusionSoftness, _depthOcclusionSoftness);
                _material.SetFloat(ShaderIdZTestMode, _depthOcclusionEnabled ? (float)CompareFunction.LessEqual : (float)CompareFunction.Always);
            }
        }

        private float ComputeEffectiveSplatScale()
        {
            float densityCompensation = _densityScale < 0.999f
                ? Mathf.Min(1.65f, Mathf.Sqrt(1f / Mathf.Max(0.25f, _densityScale)))
                : 1.0f;
            return Mathf.Clamp(_splatScale * densityCompensation, 0.1f, 3.5f);
        }

        public void SetMoodTint(Color tint)
        {
            Color safe = new Color(
                (!float.IsNaN(tint.r) && !float.IsInfinity(tint.r)) ? Mathf.Clamp(tint.r, 0f, 3f) : 1f,
                (!float.IsNaN(tint.g) && !float.IsInfinity(tint.g)) ? Mathf.Clamp(tint.g, 0f, 3f) : 1f,
                (!float.IsNaN(tint.b) && !float.IsInfinity(tint.b)) ? Mathf.Clamp(tint.b, 0f, 3f) : 1f,
                (!float.IsNaN(tint.a) && !float.IsInfinity(tint.a)) ? Mathf.Clamp01(tint.a) : 1f);
            _moodTint = safe;
            if (_material != null)
            {
                _material.SetColor(ShaderIdMoodTint, _moodTint);
            }
        }

        /// <summary>
        /// Dispatches the 100% GPU frustum-culling + 4-pass 8-bit Device Radix Sort pipeline.
        /// Runs continuously every frame with zero CPU readback stalls.
        /// </summary>
        public bool DispatchGpuSort(Camera cam, bool enableFrustumCull = true)
        {
            int activeCount = EffectiveSplatCount;
            if (cam == null || !IsGpuSortReady || activeCount <= 0)
            {
                return false;
            }
            int activeBlocks = Math.Max(1, (activeCount + RadixBlockSize - 1) / RadixBlockSize);
            float effectiveScale = ComputeEffectiveSplatScale();

            Transform camTf = cam.transform;
            Vector3 camPos = camTf.position;
            Vector3 camFwd = camTf.forward;
            Matrix4x4 localToWorld = transform.localToWorldMatrix;
            Vector3 lossy = transform.lossyScale;
            float maxAxisScale = Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(lossy.x), Mathf.Max(Mathf.Abs(lossy.y), Mathf.Abs(lossy.z))));

            GeometryUtility.CalculateFrustumPlanes(cam, _frustumPlanesScratch);
            for (int p = 0; p < 6; p++)
            {
                Vector3 n = _frustumPlanesScratch[p].normal;
                _frustumPlaneVecScratch[p] = new Vector4(n.x, n.y, n.z, _frustumPlanesScratch[p].distance);
            }

            _sortCompute.SetInt(CsIdSplatCount, activeCount);
            _sortCompute.SetInt(CsIdEnableFrustumCull, enableFrustumCull ? 1 : 0);
            _sortCompute.SetFloat(ShaderIdSplatScale, effectiveScale);
            _sortCompute.SetFloat(CsIdMaxStageAxisScale, maxAxisScale);
            _sortCompute.SetVector(CsIdCameraPosWS, new Vector4(camPos.x, camPos.y, camPos.z, 1f));
            _sortCompute.SetVector(CsIdCameraFwdWS, new Vector4(camFwd.x, camFwd.y, camFwd.z, 0f));
            _sortCompute.SetMatrix(ShaderIdLocalToWorld, localToWorld);
            _sortCompute.SetVectorArray(CsIdFrustumPlanes, _frustumPlaneVecScratch);

            // 1. Reset visible counter on GPU
            _sortCompute.SetBuffer(_kernelResetCounters, CsIdVisibleCountBuffer, _visibleCountBuffer);
            _sortCompute.Dispatch(_kernelResetCounters, 1, 1, 1);

            // 2. Frustum cull + emit descending depth sort keys into KeysA / ValuesA
            _sortCompute.SetBuffer(_kernelFrustumCull, ShaderIdSplatBuffer, _splatBuffer);
            _sortCompute.SetBuffer(_kernelFrustumCull, CsIdVisibleCountBuffer, _visibleCountBuffer);
            _sortCompute.SetBuffer(_kernelFrustumCull, CsIdKeysOut, _keysABuffer);
            _sortCompute.SetBuffer(_kernelFrustumCull, CsIdValuesOut, _sortIndexBuffer);
            _sortCompute.Dispatch(_kernelFrustumCull, activeBlocks, 1, 1);

            // 3. Prepare indirect draw args + indirect sort dispatch args
            _sortCompute.SetBuffer(_kernelPrepareSort, CsIdVisibleCountBuffer, _visibleCountBuffer);
            _sortCompute.SetBuffer(_kernelPrepareSort, CsIdIndirectDrawArgs, _indirectDrawArgsBuffer);
            _sortCompute.SetBuffer(_kernelPrepareSort, CsIdIndirectDispatchArgs, _indirectDispatchArgsBuffer);
            _sortCompute.SetBuffer(_kernelPrepareSort, CsIdSortMetaBuffer, _sortMetaBuffer);
            _sortCompute.Dispatch(_kernelPrepareSort, 1, 1, 1);

            // 4. 4-pass 8-bit Device Radix Sort (ping-pong A->B->A->B->A; final sorted indices land in _sortIndexBuffer)
            for (int pass = 0; pass < 4; pass++)
            {
                bool even = (pass & 1) == 0;
                GraphicsBuffer keysIn = even ? _keysABuffer : _keysBBuffer;
                GraphicsBuffer valsIn = even ? _sortIndexBuffer : _valuesBBuffer;
                GraphicsBuffer keysOut = even ? _keysBBuffer : _keysABuffer;
                GraphicsBuffer valsOut = even ? _valuesBBuffer : _sortIndexBuffer;

                _sortCompute.SetInt(CsIdBitShift, pass * 8);

                _sortCompute.SetBuffer(_kernelHistogram, CsIdKeysIn, keysIn);
                _sortCompute.SetBuffer(_kernelHistogram, CsIdSortMetaBuffer, _sortMetaBuffer);
                _sortCompute.SetBuffer(_kernelHistogram, CsIdBlockHistograms, _blockHistogramsBuffer);
                _sortCompute.DispatchIndirect(_kernelHistogram, _indirectDispatchArgsBuffer, 0);

                _sortCompute.SetBuffer(_kernelPrefixSum, CsIdSortMetaBuffer, _sortMetaBuffer);
                _sortCompute.SetBuffer(_kernelPrefixSum, CsIdBlockHistograms, _blockHistogramsBuffer);
                _sortCompute.SetBuffer(_kernelPrefixSum, CsIdBucketOffsets, _bucketOffsetsBuffer);
                _sortCompute.Dispatch(_kernelPrefixSum, 1, 1, 1);

                _sortCompute.SetBuffer(_kernelScatter, CsIdKeysIn, keysIn);
                _sortCompute.SetBuffer(_kernelScatter, CsIdValuesIn, valsIn);
                _sortCompute.SetBuffer(_kernelScatter, CsIdKeysOut, keysOut);
                _sortCompute.SetBuffer(_kernelScatter, CsIdValuesOut, valsOut);
                _sortCompute.SetBuffer(_kernelScatter, CsIdSortMetaBuffer, _sortMetaBuffer);
                _sortCompute.SetBuffer(_kernelScatter, CsIdBlockHistograms, _blockHistogramsBuffer);
                _sortCompute.SetBuffer(_kernelScatter, CsIdBucketOffsets, _bucketOffsetsBuffer);
                _sortCompute.DispatchIndirect(_kernelScatter, _indirectDispatchArgsBuffer, 0);
            }

            _gpuSortDispatchCount++;
            return true;
        }

        /// <summary>
        /// Diagnostic/test-only GPU readback of the sorted indices and visible splat count.
        /// Never called during normal rendering frames.
        /// </summary>
        public bool TryReadbackGpuSortIndices(uint[] destination, out int visibleCount)
        {
            visibleCount = 0;
            if (!IsGpuSortReady || destination == null || destination.Length < _splatCount)
            {
                return false;
            }
            _visibleCountBuffer.GetData(_readbackSingleUint, 0, 0, 1);
            visibleCount = Mathf.Clamp((int)_readbackSingleUint[0], 0, _splatCount);
            if (visibleCount > 0)
            {
                _sortIndexBuffer.GetData(destination, 0, 0, visibleCount);
            }
            return true;
        }

        /// <summary>
        /// Managed CPU back-to-front sort fallback with movement hysteresis (5 cm / 5 deg).
        /// Retained for software contexts and deterministic EditMode test compatibility.
        /// </summary>
        public bool SortIfCameraMoved(Camera cam, bool force = false)
        {
            if (cam == null || _asset == null || _splatCount <= 0 || _sortIndices == null || _sortDepthKeys == null)
            {
                return false;
            }

            Transform camTf = cam.transform;
            Vector3 camPos = camTf.position;
            Vector3 camFwd = camTf.forward;
            Matrix4x4 localToWorld = transform.localToWorldMatrix;

            if (!force && _hasSortedCameraState &&
                (camPos - _lastSortCamPos).sqrMagnitude < CameraMoveThresholdSqr &&
                Vector3.Dot(camFwd, _lastSortCamFwd) >= CameraForwardDotThreshold &&
                localToWorld == _lastSortMatrix)
            {
                return false;
            }

            Matrix4x4 worldToLocal = transform.worldToLocalMatrix;
            Vector3 localCamPos = worldToLocal.MultiplyPoint3x4(camPos);
            Vector3 localCamFwd = worldToLocal.MultiplyVector(camFwd);

            SplatGpuData[] splats = _asset.Splats;
            int n = EffectiveSplatCount;
            if (n <= 0)
            {
                return false;
            }
            for (int i = 0; i < n; i++)
            {
                _sortIndices[i] = (uint)i;
                Vector3 p = splats[i].Position;
                float dx = p.x - localCamPos.x;
                float dy = p.y - localCamPos.y;
                float dz = p.z - localCamPos.z;
                // Negative projection along forward sorts farthest-first (strict back-to-front)
                _sortDepthKeys[i] = -(dx * localCamFwd.x + dy * localCamFwd.y + dz * localCamFwd.z);
            }

            Array.Sort(_sortDepthKeys, _sortIndices, 0, n);
            if (_sortIndexBuffer != null && _sortIndexBuffer.IsValid())
            {
                _sortIndexBuffer.SetData(_sortIndices);
            }

            _lastSortCamPos = camPos;
            _lastSortCamFwd = camFwd;
            _lastSortMatrix = localToWorld;
            _hasSortedCameraState = true;
            _sortExecutionCount++;
            return true;
        }

        public bool TryCopySortIndices(uint[] destination)
        {
            if (destination == null || _sortIndices == null || destination.Length < _splatCount)
            {
                return false;
            }
            Array.Copy(_sortIndices, 0, destination, 0, _splatCount);
            return true;
        }

        private void HandleBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (_pausedForHibernation)
            {
                return;
            }
            if (cam == null || !isActiveAndEnabled || !gameObject.activeInHierarchy)
            {
                return;
            }
            int activeCount = EffectiveSplatCount;
            if (activeCount <= 0 || _material == null || _quadMesh == null || !HasGpuBuffers)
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

            bool usedGpuSort = IsGpuSortReady && DispatchGpuSort(cam, enableFrustumCull: true);
            if (!usedGpuSort)
            {
                SortIfCameraMoved(cam);
            }

            _material.SetMatrix(ShaderIdLocalToWorld, transform.localToWorldMatrix);
            _material.SetMatrix(ShaderIdWorldToLocal, transform.worldToLocalMatrix);
            _material.SetBuffer(ShaderIdSplatBuffer, _splatBuffer);
            _material.SetBuffer(ShaderIdShL1Buffer, _shL1Buffer);
            _material.SetBuffer(ShaderIdShL3Buffer, _shL3Buffer);
            _material.SetBuffer(ShaderIdSortIndices, _sortIndexBuffer);
            _material.SetFloat(ShaderIdHasShL1, (_hasShL1 && !_hasShL3) ? 1f : 0f);
            _material.SetFloat(ShaderIdHasShL3, _hasShL3 ? 1f : 0f);
            _material.SetFloat(ShaderIdShDegree, _shDegree);
            _material.SetFloat(ShaderIdDepthOcclusionEnabled, _depthOcclusionEnabled ? 1f : 0f);
            _material.SetFloat(ShaderIdDepthOcclusionSoftness, _depthOcclusionSoftness);
            _material.SetFloat(ShaderIdZTestMode, _depthOcclusionEnabled ? (float)CompareFunction.LessEqual : (float)CompareFunction.Always);

            var rp = new RenderParams(_material)
            {
                camera = cam,
                layer = gameObject.layer,
                worldBounds = ComputeWorldBounds(),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
            };

            if (usedGpuSort)
            {
                Graphics.RenderMeshIndirect(rp, _quadMesh, _indirectDrawArgsBuffer, 1);
            }
            else
            {
                Graphics.RenderMeshPrimitives(rp, _quadMesh, 0, activeCount);
            }
        }

        private Bounds ComputeWorldBounds()
        {
            Bounds localB = _asset != null && _asset.Bounds.size.sqrMagnitude > 1e-4f
                ? _asset.Bounds
                : new Bounds(new Vector3(0f, 1.5f, -1.5f), new Vector3(10f, 6f, 10f));
            Vector3 worldCenter = transform.TransformPoint(localB.center);
            Vector3 lossy = transform.lossyScale;
            Vector3 worldSize = new Vector3(
                Mathf.Max(2f, localB.size.x * Mathf.Abs(lossy.x) + 2f),
                Mathf.Max(2f, localB.size.y * Mathf.Abs(lossy.y) + 2f),
                Mathf.Max(2f, localB.size.z * Mathf.Abs(lossy.z) + 2f));
            return new Bounds(worldCenter, worldSize);
        }

        private void EnsureSortCompute()
        {
            if (_sortCompute != null && _kernelScatter >= 0) return;
            if (!SystemInfo.supportsComputeShaders) return;
            if (s_cachedSortCompute == null)
            {
                s_cachedSortCompute = Resources.Load<ComputeShader>(SortComputeResourcePath);
            }
            if (s_cachedSortCompute == null) return;
            _sortCompute = s_cachedSortCompute;
            _kernelResetCounters = _sortCompute.FindKernel("CS_ResetCounters");
            _kernelFrustumCull = _sortCompute.FindKernel("CS_FrustumCullAndKeys");
            _kernelPrepareSort = _sortCompute.FindKernel("CS_PrepareSortAndDraw");
            _kernelHistogram = _sortCompute.FindKernel("CS_RadixHistogram");
            _kernelPrefixSum = _sortCompute.FindKernel("CS_RadixPrefixSum");
            _kernelScatter = _sortCompute.FindKernel("CS_RadixScatter");
        }

        private void EnsureQuadMesh()
        {
            if (_quadMesh != null) return;
            _quadMesh = new Mesh
            {
                name = "MiyukiGaussianSplatQuad",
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
            _quadMesh.bounds = new Bounds(Vector3.zero, new Vector3(20f, 20f, 20f));
        }

        private void EnsureMaterial()
        {
            if (_material != null) return;
            Shader shader = Shader.Find(ShaderName);
            if (shader == null || !shader.isSupported)
            {
                Debug.LogWarning($"[GaussianSplatRenderer] Shader '{ShaderName}' not found or unsupported on this GPU.");
                return;
            }
            _material = new Material(shader)
            {
                name = "MiyukiGaussianSplatRuntimeMat",
                hideFlags = HideFlags.HideAndDontSave
            };
        }

        private void ApplyMaterialState()
        {
            if (_material == null) return;
            if (_splatBuffer != null && _splatBuffer.IsValid())
            {
                _material.SetBuffer(ShaderIdSplatBuffer, _splatBuffer);
            }
            if (_shL1Buffer != null && _shL1Buffer.IsValid())
            {
                _material.SetBuffer(ShaderIdShL1Buffer, _shL1Buffer);
            }
            if (_shL3Buffer != null && _shL3Buffer.IsValid())
            {
                _material.SetBuffer(ShaderIdShL3Buffer, _shL3Buffer);
            }
            if (_sortIndexBuffer != null && _sortIndexBuffer.IsValid())
            {
                _material.SetBuffer(ShaderIdSortIndices, _sortIndexBuffer);
            }
            _material.SetFloat(ShaderIdHasShL1, (_hasShL1 && !_hasShL3) ? 1f : 0f);
            _material.SetFloat(ShaderIdHasShL3, _hasShL3 ? 1f : 0f);
            _material.SetFloat(ShaderIdShDegree, _shDegree);
            _material.SetFloat(ShaderIdDepthOcclusionEnabled, _depthOcclusionEnabled ? 1f : 0f);
            _material.SetFloat(ShaderIdDepthOcclusionSoftness, _depthOcclusionSoftness);
            _material.SetFloat(ShaderIdZTestMode, _depthOcclusionEnabled ? (float)CompareFunction.LessEqual : (float)CompareFunction.Always);
            _material.SetFloat(ShaderIdExposure, _exposure);
            _material.SetFloat(ShaderIdSplatScale, ComputeEffectiveSplatScale());
            _material.SetColor(ShaderIdMoodTint, _moodTint);
            _material.SetMatrix(ShaderIdLocalToWorld, transform.localToWorldMatrix);
            _material.SetMatrix(ShaderIdWorldToLocal, transform.worldToLocalMatrix);
        }

        private void SubscribeCameraCallback()
        {
            if (_subscribedToBeginCamera) return;
            RenderPipelineManager.beginCameraRendering += HandleBeginCameraRendering;
            _subscribedToBeginCamera = true;
        }

        private void UnsubscribeCameraCallback()
        {
            if (!_subscribedToBeginCamera) return;
            RenderPipelineManager.beginCameraRendering -= HandleBeginCameraRendering;
            _subscribedToBeginCamera = false;
        }

        private static void ReleaseBuffer(ref GraphicsBuffer buf)
        {
            if (buf != null)
            {
                buf.Release();
                buf.Dispose();
                buf = null;
            }
        }

        private void ReleaseGpuBuffers()
        {
            ReleaseBuffer(ref _splatBuffer);
            ReleaseBuffer(ref _shL1Buffer);
            ReleaseBuffer(ref _shL3Buffer);
            ReleaseBuffer(ref _sortIndexBuffer);
            ReleaseBuffer(ref _valuesBBuffer);
            ReleaseBuffer(ref _keysABuffer);
            ReleaseBuffer(ref _keysBBuffer);
            ReleaseBuffer(ref _visibleCountBuffer);
            ReleaseBuffer(ref _indirectDrawArgsBuffer);
            ReleaseBuffer(ref _indirectDispatchArgsBuffer);
            ReleaseBuffer(ref _sortMetaBuffer);
            ReleaseBuffer(ref _blockHistogramsBuffer);
            ReleaseBuffer(ref _bucketOffsetsBuffer);
            _splatCount = 0;
            _maxSortBlocks = 0;
            _hasShL1 = false;
            _hasShL3 = false;
            _shDegree = 0;
            _hasSortedCameraState = false;
        }

        private void ReleaseAllResources()
        {
            ReleaseGpuBuffers();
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

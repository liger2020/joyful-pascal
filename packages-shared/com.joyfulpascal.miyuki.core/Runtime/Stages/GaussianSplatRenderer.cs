using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// URP 17.6 Forward+ GPU renderer for 3D Gaussian Splatting stages.
    /// Owns Structured GraphicsBuffers (_SplatBuffer, _SortIndices), performs zero-GC managed
    /// back-to-front depth sorting only when camera pose moves past a threshold, and submits
    /// instanced Gaussian ellipsoid billboards via Graphics.RenderMeshPrimitives.
    /// Zero Find* calls in Update/LateUpdate.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class GaussianSplatRenderer : MonoBehaviour
    {
        public const string ShaderName = "Miyuki/GaussianSplat";

        private static readonly int ShaderIdSplatBuffer = Shader.PropertyToID("_SplatBuffer");
        private static readonly int ShaderIdSortIndices = Shader.PropertyToID("_SortIndices");
        private static readonly int ShaderIdExposure = Shader.PropertyToID("_Exposure");
        private static readonly int ShaderIdSplatScale = Shader.PropertyToID("_SplatScale");
        private static readonly int ShaderIdMoodTint = Shader.PropertyToID("_MoodTint");
        private static readonly int ShaderIdLocalToWorld = Shader.PropertyToID("_SplatLocalToWorld");

        private const float CameraMoveThresholdSqr = 0.0025f; // 5 cm
        private const float CameraForwardDotThreshold = 0.996f; // ~5 degrees

        private GaussianSplatAsset _asset;
        private int _splatCount;
        private float _exposure = 1.0f;
        private float _splatScale = 1.0f;
        private Color _moodTint = Color.white;

        private GraphicsBuffer _splatBuffer;
        private GraphicsBuffer _sortIndexBuffer;
        private Material _material;
        private Mesh _quadMesh;

        private uint[] _sortIndices;
        private float[] _sortDepthKeys;
        private bool _hasSortedCameraState;
        private Vector3 _lastSortCamPos;
        private Vector3 _lastSortCamFwd;
        private Matrix4x4 _lastSortMatrix;
        private int _sortExecutionCount;
        private bool _subscribedToBeginCamera;

        public int SplatCount => _splatCount;
        public float Exposure => _exposure;
        public float SplatScale => _splatScale;
        public Color MoodTint => _moodTint;
        public GaussianSplatAsset ActiveAsset => _asset;
        public Material RuntimeMaterial => _material;
        public int SortExecutionCount => _sortExecutionCount;
        public bool HasGpuBuffers =>
            _splatBuffer != null && _splatBuffer.IsValid() &&
            _sortIndexBuffer != null && _sortIndexBuffer.IsValid();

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

            _splatBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _splatCount, SplatGpuData.StrideBytes);
            _splatBuffer.SetData(asset.Splats);

            _sortIndexBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _splatCount, sizeof(uint));
            _sortIndexBuffer.SetData(_sortIndices);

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
                _material.SetFloat(ShaderIdSplatScale, _splatScale);
            }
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
        /// Performs a zero-GC managed back-to-front sort when the camera position/orientation or
        /// stage transform moved beyond threshold. Returns true if a sort was executed.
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
            int n = _splatCount;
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
            if (cam == null || !isActiveAndEnabled || !gameObject.activeInHierarchy)
            {
                return;
            }
            if (_splatCount <= 0 || _material == null || _quadMesh == null || !HasGpuBuffers)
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

            SortIfCameraMoved(cam);
            _material.SetMatrix(ShaderIdLocalToWorld, transform.localToWorldMatrix);
            _material.SetBuffer(ShaderIdSplatBuffer, _splatBuffer);
            _material.SetBuffer(ShaderIdSortIndices, _sortIndexBuffer);

            var rp = new RenderParams(_material)
            {
                camera = cam,
                layer = gameObject.layer,
                worldBounds = ComputeWorldBounds(),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
            };

            Graphics.RenderMeshPrimitives(rp, _quadMesh, 0, _splatCount);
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
            if (shader == null)
            {
                Debug.LogWarning($"[GaussianSplatRenderer] Shader '{ShaderName}' not found. Ensure it is listed in GraphicsSettings m_AlwaysIncludedShaders.");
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
            if (_sortIndexBuffer != null && _sortIndexBuffer.IsValid())
            {
                _material.SetBuffer(ShaderIdSortIndices, _sortIndexBuffer);
            }
            _material.SetFloat(ShaderIdExposure, _exposure);
            _material.SetFloat(ShaderIdSplatScale, _splatScale);
            _material.SetColor(ShaderIdMoodTint, _moodTint);
            _material.SetMatrix(ShaderIdLocalToWorld, transform.localToWorldMatrix);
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

        private void ReleaseGpuBuffers()
        {
            if (_splatBuffer != null)
            {
                _splatBuffer.Release();
                _splatBuffer.Dispose();
                _splatBuffer = null;
            }
            if (_sortIndexBuffer != null)
            {
                _sortIndexBuffer.Release();
                _sortIndexBuffer.Dispose();
                _sortIndexBuffer = null;
            }
            _splatCount = 0;
            _hasSortedCameraState = false;
        }

        private void ReleaseAllResources()
        {
            ReleaseGpuBuffers();
            if (_material != null)
            {
                StageBuilderUtilities.DestroyObjectSafe(_material);
                _material = null;
            }
            if (_quadMesh != null)
            {
                StageBuilderUtilities.DestroyObjectSafe(_quadMesh);
                _quadMesh = null;
            }
            _asset = null;
            _sortIndices = null;
            _sortDepthKeys = null;
        }
    }
}

using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Renders soft dual radial foot contact shadow quads at floor height for standing and dancing poses,
    /// fading smoothly as each ankle lifts off the floor and disabling automatically in transparent overlay mode.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiyukiContactShadow : MonoBehaviour
    {
        private static readonly int ShaderIdColor = Shader.PropertyToID("_Color");

        [SerializeField] private Color shadowColor = new Color(0.04f, 0.05f, 0.11f, 0.48f);
        [SerializeField] private Vector2 baseQuadSize = new Vector2(0.22f, 0.30f);
        [SerializeField] private float maxLiftFadeMeters = 0.34f;
        [SerializeField] private float floorOffsetMeters = 0.0025f;

        private GameObject _containerGo;
        private Transform _leftQuad;
        private Transform _rightQuad;
        private MeshRenderer _leftRenderer;
        private MeshRenderer _rightRenderer;
        private Material _sharedMaterial;
        private Mesh _sharedQuadMesh;
        private MaterialPropertyBlock _leftBlock;
        private MaterialPropertyBlock _rightBlock;
        private bool _isVisible;
        private bool _captureHidden;

        public bool AreShadowsVisible => !_captureHidden && _isVisible &&
            ((_leftQuad != null && _leftQuad.gameObject.activeSelf) ||
             (_rightQuad != null && _rightQuad.gameObject.activeSelf));

        public bool IsCaptureHidden => _captureHidden;

        public void SetCaptureHidden(bool hidden)
        {
            _captureHidden = hidden;
            if (_leftRenderer != null) _leftRenderer.enabled = !hidden;
            if (_rightRenderer != null) _rightRenderer.enabled = !hidden;
        }

        public MeshRenderer LeftShadowRenderer => _leftRenderer;
        public MeshRenderer RightShadowRenderer => _rightRenderer;

        private void OnDestroy()
        {
            CleanupResources();
        }

        public void UpdateContactShadows(
            Transform rootTf,
            Transform leftFoot,
            Transform rightFoot,
            Transform leftToe,
            Transform rightToe,
            bool isOverlayOrAr,
            bool isSeated,
            float restFootMinLocalY)
        {
            if (isOverlayOrAr || isSeated || rootTf == null || (leftFoot == null && rightFoot == null))
            {
                SetShadowsActive(false);
                return;
            }

            EnsureShadowQuadsCreated(rootTf);
            if (_leftQuad == null && _rightQuad == null)
            {
                _isVisible = false;
                return;
            }

            float floorY = rootTf.position.y;
            float baseAnkleHeight = Mathf.Max(0.04f, restFootMinLocalY);

            bool anyVisible = false;
            anyVisible |= UpdateFootShadow(
                _leftQuad, _leftRenderer, _leftBlock,
                leftFoot, leftToe, rootTf, floorY, baseAnkleHeight);
            anyVisible |= UpdateFootShadow(
                _rightQuad, _rightRenderer, _rightBlock,
                rightFoot, rightToe, rootTf, floorY, baseAnkleHeight);

            _isVisible = anyVisible;
        }

        private bool UpdateFootShadow(
            Transform quadTf,
            MeshRenderer mr,
            MaterialPropertyBlock mpb,
            Transform footBone,
            Transform toeBone,
            Transform rootTf,
            float floorY,
            float baseAnkleHeight)
        {
            if (quadTf == null || mr == null || footBone == null)
            {
                if (quadTf != null && quadTf.gameObject.activeSelf)
                {
                    quadTf.gameObject.SetActive(false);
                }
                return false;
            }

            float heightAboveRest = Mathf.Max(0f, (footBone.position.y - floorY) - baseAnkleHeight);
            float opacity01 = Mathf.InverseLerp(maxLiftFadeMeters, 0f, heightAboveRest);
            if (opacity01 <= 0.01f)
            {
                if (quadTf.gameObject.activeSelf)
                {
                    quadTf.gameObject.SetActive(false);
                }
                return false;
            }

            if (!quadTf.gameObject.activeSelf)
            {
                quadTf.gameObject.SetActive(true);
            }

            Vector3 xzCenter = footBone.position;
            if (toeBone != null)
            {
                xzCenter = Vector3.Lerp(footBone.position, toeBone.position, 0.35f);
            }
            quadTf.position = new Vector3(xzCenter.x, floorY + floorOffsetMeters, xzCenter.z);

            Vector3 forwardDir = toeBone != null
                ? (toeBone.position - footBone.position)
                : rootTf.forward;
            forwardDir.y = 0f;
            if (forwardDir.sqrMagnitude < 1e-5f)
            {
                forwardDir = rootTf.forward;
                forwardDir.y = 0f;
            }
            if (forwardDir.sqrMagnitude < 1e-5f)
            {
                forwardDir = Vector3.forward;
            }
            float yaw = Mathf.Atan2(forwardDir.x, forwardDir.z) * Mathf.Rad2Deg;
            quadTf.rotation = Quaternion.Euler(90f, yaw, 0f);

            float spread = 1f + heightAboveRest * 1.15f;
            quadTf.localScale = new Vector3(baseQuadSize.x * spread, baseQuadSize.y * spread, 1f);

            Color c = shadowColor;
            c.a = shadowColor.a * opacity01 * opacity01;
            mpb.SetColor(ShaderIdColor, c);
            mr.SetPropertyBlock(mpb);
            mr.enabled = !_captureHidden;
            return true;
        }

        private void SetShadowsActive(bool active)
        {
            _isVisible = active;
            if (_leftQuad != null && _leftQuad.gameObject.activeSelf != active)
            {
                _leftQuad.gameObject.SetActive(active);
            }
            if (_rightQuad != null && _rightQuad.gameObject.activeSelf != active)
            {
                _rightQuad.gameObject.SetActive(active);
            }
        }

        private void EnsureShadowQuadsCreated(Transform rootTf)
        {
            if (_containerGo != null && _leftQuad != null && _rightQuad != null && _sharedMaterial != null)
            {
                return;
            }

            Transform existingContainer = rootTf.Find("MiyukiContactShadowContainer");
            if (existingContainer != null)
            {
                _containerGo = existingContainer.gameObject;
            }
            else
            {
                _containerGo = new GameObject("MiyukiContactShadowContainer");
                _containerGo.transform.SetParent(rootTf, false);
            }
            _containerGo.hideFlags = HideFlags.DontSave;

            if (_sharedMaterial == null)
            {
                Shader shader = Shader.Find("JoyfulPascal/ContactShadow");
                if (shader == null)
                {
                    shader = Shader.Find("Universal Render Pipeline/Unlit");
                }
                if (shader != null)
                {
                    _sharedMaterial = new Material(shader)
                    {
                        name = "MiyukiContactShadowMat",
                        hideFlags = HideFlags.DontSave
                    };
                }
            }

            if (_sharedQuadMesh == null)
            {
                _sharedQuadMesh = BuildUnitQuadMesh();
            }

            _leftBlock ??= new MaterialPropertyBlock();
            _rightBlock ??= new MaterialPropertyBlock();

            EnsureSingleQuad("LeftFootContactShadow", ref _leftQuad, ref _leftRenderer);
            EnsureSingleQuad("RightFootContactShadow", ref _rightQuad, ref _rightRenderer);
        }

        private void EnsureSingleQuad(string quadName, ref Transform quadTf, ref MeshRenderer mr)
        {
            if (quadTf != null && mr != null) return;
            Transform existing = _containerGo.transform.Find(quadName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(quadName);
            if (existing == null)
            {
                go.transform.SetParent(_containerGo.transform, false);
            }
            go.hideFlags = HideFlags.DontSave;
            go.layer = _containerGo.layer;

            var mf = go.GetComponent<MeshFilter>();
            if (mf == null) mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = _sharedQuadMesh;

            mr = go.GetComponent<MeshRenderer>();
            if (mr == null) mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _sharedMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            quadTf = go.transform;
        }

        private static Mesh BuildUnitQuadMesh()
        {
            var mesh = new Mesh
            {
                name = "MiyukiContactShadowQuad",
                hideFlags = HideFlags.DontSave
            };
            mesh.SetVertices(new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f)
            });
            mesh.SetUVs(0, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            });
            mesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void CleanupResources()
        {
            if (_sharedMaterial != null)
            {
                if (Application.isPlaying) Destroy(_sharedMaterial);
                else DestroyImmediate(_sharedMaterial);
                _sharedMaterial = null;
            }
            if (_sharedQuadMesh != null)
            {
                if (Application.isPlaying) Destroy(_sharedQuadMesh);
                else DestroyImmediate(_sharedQuadMesh);
                _sharedQuadMesh = null;
            }
        }
    }
}

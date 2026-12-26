using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Diagnostic snapshot of the 3D Holo-Chalk Board for EditMode/PlayMode assertions and QA.
    /// </summary>
    public readonly struct HoloChalkBoardDiagnostics
    {
        public readonly bool IsRequestedVisible;
        public readonly bool IsEffectivelyVisible;
        public readonly bool IsDuoLayout;
        public readonly bool IsDrawerShifted;
        public readonly bool IsHoloMonitorSubHidden;
        public readonly Vector3 WorldPosition;
        public readonly Vector2 BoardSizeMeters;
        public readonly float MaxEmissiveIntensity;
        public readonly int TextureWidth;
        public readonly int TextureHeight;
        public readonly HoloChalkHighlightSide HighlightSide;

        public HoloChalkBoardDiagnostics(
            bool isRequestedVisible,
            bool isEffectivelyVisible,
            bool isDuoLayout,
            bool isDrawerShifted,
            bool isHoloMonitorSubHidden,
            Vector3 worldPosition,
            Vector2 boardSizeMeters,
            float maxEmissiveIntensity,
            int textureWidth,
            int textureHeight,
            HoloChalkHighlightSide highlightSide)
        {
            IsRequestedVisible = isRequestedVisible;
            IsEffectivelyVisible = isEffectivelyVisible;
            IsDuoLayout = isDuoLayout;
            IsDrawerShifted = isDrawerShifted;
            IsHoloMonitorSubHidden = isHoloMonitorSubHidden;
            WorldPosition = worldPosition;
            BoardSizeMeters = boardSizeMeters;
            MaxEmissiveIntensity = maxEmissiveIntensity;
            TextureWidth = textureWidth;
            TextureHeight = textureHeight;
            HighlightSide = highlightSide;
        }
    }

    /// <summary>
    /// Shared 3D Socratic Holo-Chalk Board controller (Desktop + Studio parity).
    /// Spawns a bloom-safe glowing translucent slate easel at calibrated Seated Desk
    /// (+0.42, 0.98, 0.19) or Co-Present Shared-Room Duo (0.0, 1.38, -0.35) coordinates,
    /// cleanly hides/restores <c>HoloMonitor_Sub</c>, automatically hides during ASMR/Overlay/Dance/Story,
    /// and disposes its runtime Texture2D/materials deterministically.
    /// </summary>
    public sealed class MiyukiHoloChalkBoardController : IDisposable
    {
        public static readonly Vector3 SeatedDefaultPosition = new Vector3(0.39f, 0.99f, 0.11f);
        public static readonly Vector3 SeatedDrawerShiftedPosition = new Vector3(0.37f, 0.99f, 0.10f);
        public static readonly Vector3 SeatedDefaultEuler = new Vector3(0f, -14f, 0f);
        public static readonly Vector2 SeatedBoardSize = new Vector2(0.46f, 0.30f);

        public static readonly Vector3 DuoDefaultPosition = new Vector3(0.00f, 1.54f, -0.18f);
        public static readonly Vector3 DuoDefaultEuler = Vector3.zero;
        public static readonly Vector2 DuoBoardSize = new Vector2(0.66f, 0.42f);

        // Strictly below URP Studio bloom threshold (1.06) and Desktop bloom threshold (1.25).
        public const float MaxBloomSafeEmissiveIntensity = 0.88f;

        private readonly List<UnityEngine.Object> _ownedAssets = new List<UnityEngine.Object>();
        private ChalkBoardTextureRenderer _renderer;
        private GameObject _boardRoot;
        private Transform _canvasTf;
        private Transform _backplateTf;
        private Transform _topRimTf;
        private Transform _bottomRimTf;
        private Transform _leftRimTf;
        private Transform _rightRimTf;
        private Transform _standStemTf;
        private Transform _standBaseTf;
        private Material _canvasMat;
        private Material _frameMat;
        private Material _rimGlowMat;

        private HoloChalkBoardRenderData _currentData;
        private bool _isRequestedVisible;
        private bool _isEffectivelyVisible;
        private bool _isDuoLayout;
        private bool _isDrawerShifted;
        private bool _disposed;
        private float _pulseTime;

        // Exact prior visibility restoration for CozyStudyDesk HoloMonitor_Sub.
        private GameObject _hiddenHoloMonitorSub;
        private bool _savedHoloMonitorSubActive;
        private GameObject _lastSearchedDeskRoot;
        private bool _showDeskStand;
        private int _targetTexWidth = ChalkBoardTextureRenderer.DefaultWidth;
        private int _targetTexHeight = ChalkBoardTextureRenderer.DefaultHeight;
        private Shader _canvasShaderOverride;

        public bool IsRequestedVisible => _isRequestedVisible;
        public bool IsEffectivelyVisible => _isEffectivelyVisible;
        public bool IsDuoLayout => _isDuoLayout;
        public bool IsDrawerShifted => _isDrawerShifted;
        public bool IsHoloMonitorSubHidden => _hiddenHoloMonitorSub != null;
        public GameObject BoardRoot => _boardRoot;
        public Texture2D ActiveTexture => _renderer != null ? _renderer.Texture : null;
        public HoloChalkBoardRenderData CurrentData => _currentData;

        public void SetBoardState(
            HoloChalkBoardRenderData data,
            Transform parentAnchor = null,
            GameObject cozyStudyDeskRoot = null,
            bool isBlockedByActivity = false,
            bool isOverlayMode = false,
            bool isOpenFloorDanceActive = false)
        {
            if (_disposed) return;

            _currentData = data != null ? data.Clone() : new HoloChalkBoardRenderData();
            _isDuoLayout = _currentData.IsDuoLayout;
            _isRequestedVisible = true;

            EnsureBuilt(parentAnchor);
            ApplyLayoutGeometry();

            if (_renderer != null)
            {
                Texture2D tex = _renderer.Render(_currentData);
                ApplyCanvasTexture(tex);
            }

            Color accent = _currentData.HighlightSide == HoloChalkHighlightSide.Con
                ? _currentData.ConAccentColor
                : _currentData.ProAccentColor;
            ApplyRimAccentColor(accent);

            SyncVisibility(isBlockedByActivity, isOverlayMode, isOpenFloorDanceActive, cozyStudyDeskRoot);
        }

        public void SetCanvasShaderOverride(Shader shader)
        {
            _canvasShaderOverride = shader;
        }

        public void ConfigureResolution(int width, int height)
        {
            if (_disposed) return;
            int clampedW = Mathf.Clamp(width, 256, 2048);
            int clampedH = Mathf.Clamp(height, 160, 1280);
            if (_targetTexWidth == clampedW && _targetTexHeight == clampedH) return;
            _targetTexWidth = clampedW;
            _targetTexHeight = clampedH;
            if (_renderer != null)
            {
                _renderer.Dispose();
                _renderer = new ChalkBoardTextureRenderer(_targetTexWidth, _targetTexHeight);
                if (_isRequestedVisible && _currentData != null)
                {
                    Texture2D tex = _renderer.Render(_currentData);
                    ApplyCanvasTexture(tex);
                }
            }
        }

        public void SetDrawerShifted(bool shifted)
        {
            if (_disposed || _isDrawerShifted == shifted) return;
            _isDrawerShifted = shifted;
            if (_boardRoot != null && !_isDuoLayout)
            {
                ApplyLayoutGeometry();
            }
        }

        public void Clear(bool isOpenFloorDanceActive = false)
        {
            _isRequestedVisible = false;
            _isEffectivelyVisible = false;
            if (_boardRoot != null)
            {
                _boardRoot.SetActive(false);
            }
            RestoreHoloMonitorSubIfNeeded(isOpenFloorDanceActive);
        }

        public void SyncVisibility(
            bool isBlockedByActivity,
            bool isOverlayMode,
            bool isOpenFloorDanceActive,
            GameObject cozyStudyDeskRoot,
            float dt = 0f)
        {
            if (_disposed) return;

            bool shouldShow = _isRequestedVisible && !isBlockedByActivity && !isOverlayMode;
            _isEffectivelyVisible = shouldShow;

            if (_boardRoot != null && _boardRoot.activeSelf != shouldShow)
            {
                _boardRoot.SetActive(shouldShow);
            }

            bool shouldHideMonitorSub = shouldShow && !_isDuoLayout && !isOpenFloorDanceActive;
            bool deskStandVisible = shouldShow && !_isDuoLayout && !isOpenFloorDanceActive &&
                                    cozyStudyDeskRoot != null && cozyStudyDeskRoot.activeInHierarchy;
            if (_showDeskStand != deskStandVisible)
            {
                _showDeskStand = deskStandVisible;
                ApplyStandVisibility();
            }

            if (shouldHideMonitorSub)
            {
                HideHoloMonitorSubIfNeeded(cozyStudyDeskRoot);
            }
            else
            {
                RestoreHoloMonitorSubIfNeeded(isOpenFloorDanceActive);
            }

            if (shouldShow && dt > 0f && float.IsFinite(dt) && _boardRoot != null)
            {
                _pulseTime += Mathf.Clamp(dt, 0f, 0.1f);
                // Gentle 3mm holographic float breathing (never crosses desk clearance y >= 0.822m).
                float hoverOffset = Mathf.Sin(_pulseTime * 1.9f) * 0.0025f;
                Vector3 basePos = ResolveTargetLocalPosition();
                _boardRoot.transform.localPosition = new Vector3(basePos.x, basePos.y + hoverOffset, basePos.z);
            }
        }

        /// <summary>
        /// Returns the 3D world position of the highlighted chalk bullet so Miyuki's gaze and
        /// pointing index finger target the exact active claim on the board.
        /// </summary>
        public Vector3 GetHighlightWorldPoint(HoloChalkHighlightSide side, int bulletIndex = -1)
        {
            Vector2 uv = _renderer != null
                ? _renderer.ComputeHighlightNormalizedUV(side, bulletIndex)
                : new Vector2(0.50f, 0.55f);

            Vector2 size = _isDuoLayout ? DuoBoardSize : SeatedBoardSize;
            // Canvas quad is rotated 180° around Y: +X in BoardRoot local space is screen-left (u=0),
            // -X in BoardRoot local space is screen-right (u=1), +Y is top (v=1).
            float localX = (0.5f - uv.x) * size.x;
            float localY = (uv.y - 0.5f) * size.y;
            float localZ = 0.012f;

            if (_boardRoot != null)
            {
                return _boardRoot.transform.TransformPoint(new Vector3(localX, localY, localZ));
            }

            Vector3 fallbackBase = ResolveTargetLocalPosition();
            Quaternion fallbackRot = Quaternion.Euler(_isDuoLayout ? DuoDefaultEuler : SeatedDefaultEuler);
            return fallbackBase + fallbackRot * new Vector3(localX, localY, localZ);
        }

        public HoloChalkBoardDiagnostics GetDiagnostics()
        {
            Vector2 size = _isDuoLayout ? DuoBoardSize : SeatedBoardSize;
            Vector3 pos = _boardRoot != null ? _boardRoot.transform.position : ResolveTargetLocalPosition();
            return new HoloChalkBoardDiagnostics(
                isRequestedVisible: _isRequestedVisible,
                isEffectivelyVisible: _isEffectivelyVisible,
                isDuoLayout: _isDuoLayout,
                isDrawerShifted: _isDrawerShifted,
                isHoloMonitorSubHidden: _hiddenHoloMonitorSub != null,
                worldPosition: pos,
                boardSizeMeters: size,
                maxEmissiveIntensity: MaxBloomSafeEmissiveIntensity,
                textureWidth: _renderer != null ? _renderer.Width : ChalkBoardTextureRenderer.DefaultWidth,
                textureHeight: _renderer != null ? _renderer.Height : ChalkBoardTextureRenderer.DefaultHeight,
                highlightSide: _currentData != null ? _currentData.HighlightSide : HoloChalkHighlightSide.None);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _isRequestedVisible = false;
            _isEffectivelyVisible = false;

            RestoreHoloMonitorSubIfNeeded(isOpenFloorDanceActive: false);

            if (_renderer != null)
            {
                _renderer.Dispose();
                _renderer = null;
            }

            StageBuilderUtilities.ReleaseAssets(_ownedAssets);
            if (_boardRoot != null)
            {
                StageBuilderUtilities.DestroyObjectSafe(_boardRoot);
                _boardRoot = null;
            }

            _canvasTf = null;
            _backplateTf = null;
            _topRimTf = null;
            _bottomRimTf = null;
            _leftRimTf = null;
            _rightRimTf = null;
            _standStemTf = null;
            _standBaseTf = null;
            _canvasMat = null;
            _frameMat = null;
            _rimGlowMat = null;
            _lastSearchedDeskRoot = null;
            _showDeskStand = false;
        }

        private Vector3 ResolveTargetLocalPosition()
        {
            if (_isDuoLayout) return DuoDefaultPosition;
            return _isDrawerShifted ? SeatedDrawerShiftedPosition : SeatedDefaultPosition;
        }

        private void EnsureBuilt(Transform parentAnchor)
        {
            if (_renderer == null)
            {
                _renderer = new ChalkBoardTextureRenderer(_targetTexWidth, _targetTexHeight);
            }

            if (_boardRoot != null)
            {
                if (parentAnchor != null && _boardRoot.transform.parent != parentAnchor)
                {
                    _boardRoot.transform.SetParent(parentAnchor, worldPositionStays: false);
                }
                return;
            }

            // Release orphaned materials/primitives if a previous parentAnchor destroyed _boardRoot externally.
            if (_ownedAssets.Count > 0)
            {
                StageBuilderUtilities.ReleaseAssets(_ownedAssets);
                _canvasMat = null;
                _frameMat = null;
                _rimGlowMat = null;
            }

            _boardRoot = new GameObject("HoloChalkBoardRoot")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            if (parentAnchor != null)
            {
                _boardRoot.transform.SetParent(parentAnchor, worldPositionStays: false);
            }

            Shader unlitShader = _canvasShaderOverride ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture") ?? Shader.Find("Standard");
            if (unlitShader != null)
            {
                _canvasMat = new Material(unlitShader)
                {
                    name = "HoloChalkBoardCanvasMat",
                    hideFlags = HideFlags.HideAndDontSave
                };
                // Keep albedo strictly <= 0.94 so bloom never washes out chalk strokes.
                var safeWhite = new Color(0.94f, 0.94f, 0.94f, 1f);
                if (_canvasMat.HasProperty("_BaseColor")) _canvasMat.SetColor("_BaseColor", safeWhite);
                if (_canvasMat.HasProperty("_Color")) _canvasMat.SetColor("_Color", safeWhite);
                StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, _canvasMat);
            }

            _frameMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets,
                "HoloChalkBoardFrameMat",
                new Color(0.11f, 0.16f, 0.24f, 1f),
                new Color(0.06f, 0.09f, 0.14f, 1f),
                new Color(0.03f, 0.08f, 0.12f, 1f),
                spec: 0.45f,
                unlit: false);

            _rimGlowMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets,
                "HoloChalkBoardRimGlowMat",
                new Color(0.32f, 0.80f, 0.92f, 1f),
                new Color(0.24f, 0.64f, 0.78f, 1f),
                new Color(0.32f, 0.80f, 0.92f, 1f) * MaxBloomSafeEmissiveIntensity,
                spec: 0.0f,
                unlit: true);

            // Front chalk canvas quad rotated 180 deg on Y so front normal faces +Z (toward camera)
            // with u=0 on screen-left (+X) and u=1 on screen-right (-X), zero horizontal mirror!
            GameObject canvasGo = CreateBoardPrimitive(PrimitiveType.Quad, "HoloChalkBoardCanvas", _boardRoot.transform, _canvasMat);
            canvasGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            _canvasTf = canvasGo.transform;

            _backplateTf = CreateBoardPrimitive(PrimitiveType.Cube, "HoloChalkBoardBackplate", _boardRoot.transform, _frameMat).transform;
            _topRimTf = CreateBoardPrimitive(PrimitiveType.Cube, "HoloChalkBoardRimTop", _boardRoot.transform, _rimGlowMat).transform;
            _bottomRimTf = CreateBoardPrimitive(PrimitiveType.Cube, "HoloChalkBoardRimBottom", _boardRoot.transform, _rimGlowMat).transform;
            _leftRimTf = CreateBoardPrimitive(PrimitiveType.Cube, "HoloChalkBoardRimLeft", _boardRoot.transform, _rimGlowMat).transform;
            _rightRimTf = CreateBoardPrimitive(PrimitiveType.Cube, "HoloChalkBoardRimRight", _boardRoot.transform, _rimGlowMat).transform;

            // Slim floating holographic projector stem for Seated Desk grounding (hidden in Duo floating mode).
            _standStemTf = CreateBoardPrimitive(PrimitiveType.Cylinder, "HoloChalkStandStem", _boardRoot.transform, _frameMat).transform;
            _standBaseTf = CreateBoardPrimitive(PrimitiveType.Cylinder, "HoloChalkStandBase", _boardRoot.transform, _rimGlowMat).transform;

            ApplyLayoutGeometry();
        }

        private void ApplyLayoutGeometry()
        {
            if (_boardRoot == null) return;

            Vector2 size = _isDuoLayout ? DuoBoardSize : SeatedBoardSize;
            float w = size.x;
            float h = size.y;
            float rimThick = _isDuoLayout ? 0.014f : 0.0085f;
            float rimDepth = _isDuoLayout ? 0.016f : 0.011f;

            _boardRoot.transform.localPosition = ResolveTargetLocalPosition();
            _boardRoot.transform.localRotation = Quaternion.Euler(_isDuoLayout ? DuoDefaultEuler : SeatedDefaultEuler);
            _boardRoot.transform.localScale = Vector3.one;

            if (_canvasTf != null)
            {
                _canvasTf.localPosition = new Vector3(0f, 0f, 0.006f);
                _canvasTf.localScale = new Vector3(w, h, 1f);
            }
            if (_backplateTf != null)
            {
                _backplateTf.localPosition = new Vector3(0f, 0f, -0.002f);
                _backplateTf.localScale = new Vector3(w + rimThick * 1.6f, h + rimThick * 1.6f, 0.010f);
            }
            if (_topRimTf != null)
            {
                _topRimTf.localPosition = new Vector3(0f, h * 0.5f + rimThick * 0.5f, 0.001f);
                _topRimTf.localScale = new Vector3(w + rimThick * 2f, rimThick, rimDepth);
            }
            if (_bottomRimTf != null)
            {
                _bottomRimTf.localPosition = new Vector3(0f, -h * 0.5f - rimThick * 0.5f, 0.001f);
                _bottomRimTf.localScale = new Vector3(w + rimThick * 2f, rimThick, rimDepth);
            }
            if (_leftRimTf != null)
            {
                _leftRimTf.localPosition = new Vector3(w * 0.5f + rimThick * 0.5f, 0f, 0.001f);
                _leftRimTf.localScale = new Vector3(rimThick, h, rimDepth);
            }
            if (_rightRimTf != null)
            {
                _rightRimTf.localPosition = new Vector3(-w * 0.5f - rimThick * 0.5f, 0f, 0.001f);
                _rightRimTf.localScale = new Vector3(rimThick, h, rimDepth);
            }

            ApplyStandVisibility();
        }

        private void ApplyStandVisibility()
        {
            Vector2 size = _isDuoLayout ? DuoBoardSize : SeatedBoardSize;
            float h = size.y;
            bool showDeskStand = _showDeskStand && !_isDuoLayout;
            if (_standStemTf != null)
            {
                _standStemTf.gameObject.SetActive(showDeskStand);
                if (showDeskStand)
                {
                    // Connects gently from bottom edge (y = 0.840m) down to desk surface (y = 0.715m).
                    _standStemTf.localPosition = new Vector3(0f, -h * 0.5f - 0.062f, -0.004f);
                    _standStemTf.localScale = new Vector3(0.014f, 0.062f, 0.014f);
                }
            }
            if (_standBaseTf != null)
            {
                _standBaseTf.gameObject.SetActive(showDeskStand);
                if (showDeskStand)
                {
                    _standBaseTf.localPosition = new Vector3(0f, -h * 0.5f - 0.124f, -0.004f);
                    _standBaseTf.localScale = new Vector3(0.084f, 0.004f, 0.084f);
                }
            }
        }

        private void ApplyCanvasTexture(Texture2D tex)
        {
            if (_canvasMat == null || tex == null) return;
            if (_canvasMat.HasProperty("_BaseMap")) _canvasMat.SetTexture("_BaseMap", tex);
            if (_canvasMat.HasProperty("_MainTex")) _canvasMat.SetTexture("_MainTex", tex);
        }

        private void ApplyRimAccentColor(Color accent)
        {
            if (_rimGlowMat == null) return;
            Color clamped = new Color(
                Mathf.Clamp(accent.r, 0.15f, 0.92f),
                Mathf.Clamp(accent.g, 0.15f, 0.92f),
                Mathf.Clamp(accent.b, 0.15f, 0.92f),
                1f);
            if (_rimGlowMat.HasProperty("_BaseColor")) _rimGlowMat.SetColor("_BaseColor", clamped * MaxBloomSafeEmissiveIntensity);
            if (_rimGlowMat.HasProperty("_Color")) _rimGlowMat.SetColor("_Color", clamped * MaxBloomSafeEmissiveIntensity);
            if (_rimGlowMat.HasProperty("_EmissionColor")) _rimGlowMat.SetColor("_EmissionColor", clamped * MaxBloomSafeEmissiveIntensity);
        }

        private void HideHoloMonitorSubIfNeeded(GameObject cozyStudyDeskRoot)
        {
            if (_hiddenHoloMonitorSub != null)
            {
                if (_hiddenHoloMonitorSub.activeSelf)
                {
                    _hiddenHoloMonitorSub.SetActive(false);
                }
                return;
            }

            if (cozyStudyDeskRoot == null || !cozyStudyDeskRoot.activeInHierarchy) return;
            if (_lastSearchedDeskRoot == cozyStudyDeskRoot) return;
            _lastSearchedDeskRoot = cozyStudyDeskRoot;

            Transform monitorTf = StageBuilderUtilities.FindDescendantRecursive(cozyStudyDeskRoot.transform, "HoloMonitor_Sub");
            if (monitorTf == null) return;

            _hiddenHoloMonitorSub = monitorTf.gameObject;
            _savedHoloMonitorSubActive = _hiddenHoloMonitorSub.activeSelf;
            if (_hiddenHoloMonitorSub.activeSelf)
            {
                _hiddenHoloMonitorSub.SetActive(false);
            }
        }

        private void RestoreHoloMonitorSubIfNeeded(bool isOpenFloorDanceActive)
        {
            if (_hiddenHoloMonitorSub == null) return;
            // Defer restoration while CozyStudyDesk open-floor dance owns desk prop visibility so
            // HoloMonitor_Sub is guaranteed to restore as soon as open-floor mode exits!
            if (isOpenFloorDanceActive) return;

            _hiddenHoloMonitorSub.SetActive(_savedHoloMonitorSubActive);
            _hiddenHoloMonitorSub = null;
            _savedHoloMonitorSubActive = false;
            _lastSearchedDeskRoot = null;
        }

        private GameObject CreateBoardPrimitive(PrimitiveType type, string name, Transform parent, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetParent(parent, false);
            StageBuilderUtilities.StripCollider(go);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                StageBuilderUtilities.ExcludeFromGpuResidentDrawer(mr);
                if (mat != null)
                {
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
            }
            StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, go);
            return go;
        }
    }
}

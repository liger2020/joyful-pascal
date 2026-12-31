using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Applies Kooima generalized off-axis perspective projection (and optional comfort-clamped
    /// stereo Left/Right eye rig) onto the active world camera at the end of camera stepping,
    /// cleanly undoing its camera-position shift before the next frame's SmoothDamp step and
    /// hard-yielding (with immediate ResetProjectionMatrix) during ASMR, Overlay, Dance,
    /// External Camera overrides, Studio Baseline, or Clean Captures.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiyukiDeskWindowProjectionController : MonoBehaviour
    {
        public const string LeftEyeCameraName = "MiyukiStereoLeftEyeCamera";
        public const string RightEyeCameraName = "MiyukiStereoRightEyeCamera";

        private static readonly Dictionary<Camera, MiyukiDeskWindowProjectionController> ActiveByCamera =
            new Dictionary<Camera, MiyukiDeskWindowProjectionController>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticRegistry()
        {
            ActiveByCamera.Clear();
        }

        private Camera _targetCamera;
        private DeskWindow3DEffectiveState _desiredState;
        private bool _hasDesiredState;

        private bool _hasAppliedToCamera;
        private Vector3 _appliedWorldOffset;
        private Vector3 _lastAppliedWorldPos;
        private bool _isSuspendedForCleanCapture;

        private KooimaFrustumResult _lastCenterResult;
        private StereoKooimaPairResult _lastStereoPair;
        private bool _hasLastStereoPair;

        private Camera _stereoLeftCam;
        private Camera _stereoRightCam;
        private RenderTexture _stereoPreviewRt;

        public bool IsProjectionApplied => _hasAppliedToCamera;
        public bool IsCurrentlyYielded { get; private set; }
        public string LastYieldReason { get; private set; } = "Disabled";
        public DeskWindow3DMode ActiveEffectiveMode => _hasDesiredState ? _desiredState.EffectiveMode : DeskWindow3DMode.Off;
        public KooimaFrustumResult LastCenterFrustum => _lastCenterResult;
        public bool HasLastStereoPair => _hasLastStereoPair;
        public StereoKooimaPairResult LastStereoPair => _lastStereoPair;
        public Camera StereoLeftEyeCamera => _stereoLeftCam;
        public Camera StereoRightEyeCamera => _stereoRightCam;
        public RenderTexture StereoPreviewRenderTexture => _stereoPreviewRt;

        public void ConfigureCamera(Camera cam)
        {
            if (ReferenceEquals(_targetCamera, cam)) return;
            RestoreBaseCameraPoseAndResetProjection();
            UnregisterCamera(_targetCamera);
            _targetCamera = cam;
            RegisterCamera(_targetCamera);
        }

        public void SetDesiredState(in DeskWindow3DEffectiveState state)
        {
            _desiredState = state;
            _hasDesiredState = state.IsActive && state.EffectiveMode != DeskWindow3DMode.Off;
            if (!_hasDesiredState)
            {
                ClearAndReset("Disabled");
            }
        }

        public void ClearAndReset(string reason = "Disabled")
        {
            _hasDesiredState = false;
            _desiredState = default;
            IsCurrentlyYielded = true;
            LastYieldReason = string.IsNullOrEmpty(reason) ? "Disabled" : reason;
            _hasLastStereoPair = false;
            _lastCenterResult = default;
            RestoreBaseCameraPoseAndResetProjection();
            ReleaseStereoRig();
        }

        /// <summary>
        /// Must be invoked BEFORE camera SmoothDamp / MiyukiCameraDirector.Step so parallax eye offsets
        /// never feed back into SmoothDamp velocity or drift the base camera position.
        /// </summary>
        public bool RestoreBaseCameraPoseBeforeStep()
        {
            if (!_hasAppliedToCamera || _targetCamera == null) return false;

            Transform tf = _targetCamera.transform;
            bool restoredPos = false;
            if ((tf.position - _lastAppliedWorldPos).sqrMagnitude <= 1e-4f)
            {
                tf.position -= _appliedWorldOffset;
                restoredPos = true;
            }
            _appliedWorldOffset = Vector3.zero;
            _lastAppliedWorldPos = tf.position;
            _hasAppliedToCamera = false;
            _targetCamera.ResetProjectionMatrix();
            return restoredPos;
        }

        /// <summary>
        /// Evaluates the mandatory F1 yield matrix and applies Kooima off-axis projection (plus
        /// optional comfort stereo Left/Right rig) immediately after camera stepping completes.
        /// </summary>
        public bool ApplyPostCameraStep(
            Camera cam,
            Vector3 convergenceWorldTarget,
            bool isStudioBaselineLocked,
            bool isAsmrHeadRest,
            bool isOverlayFraming,
            bool hasExternalCameraOverride,
            bool isDanceOrGroupDance,
            bool isHoloChalkVisible)
        {
            if (cam != null)
            {
                ConfigureCamera(cam);
            }
            if (_targetCamera == null)
            {
                IsCurrentlyYielded = true;
                LastYieldReason = "NoCamera";
                return false;
            }

            if (_isSuspendedForCleanCapture)
            {
                return false;
            }

            string yieldReason = EvaluateYieldReason(
                _hasDesiredState,
                _desiredState.EffectiveMode,
                isStudioBaselineLocked,
                isAsmrHeadRest,
                isOverlayFraming,
                hasExternalCameraOverride,
                isDanceOrGroupDance);

            if (!string.IsNullOrEmpty(yieldReason))
            {
                IsCurrentlyYielded = true;
                LastYieldReason = yieldReason;
                _hasLastStereoPair = false;
                RestoreBaseCameraPoseAndResetProjection();
                SetStereoRigActive(false);
                return false;
            }

            // Ensure base pose is clean before applying this frame's offset (idempotent if RestoreBaseCameraPoseBeforeStep already ran)
            RestoreBaseCameraPoseBeforeStep();

            Transform camTf = _targetCamera.transform;
            Vector3 basePos = camTf.position;
            Quaternion baseRot = camTf.rotation;

            float convDist = Vector3.Distance(basePos, convergenceWorldTarget);
            if (float.IsNaN(convDist) || float.IsInfinity(convDist) || convDist < 0.40f)
            {
                convDist = 1.65f;
            }

            float lateralScale = isHoloChalkVisible
                ? Mathf.Min(DeskWindow3DSolver.SanitizeFinite(_desiredState.LateralScale01, 0f, 1f, 1f), DeskWindow3DSolver.HoloChalkParallaxScale)
                : DeskWindow3DSolver.SanitizeFinite(_desiredState.LateralScale01, 0f, 1f, 1f);

            ViewerHeadPose head = _desiredState.FilteredHeadPose;
            float dx = head.X * lateralScale;
            float dy = head.Y * lateralScale;
            float dz = head.Z;

            float aspect = _targetCamera.aspect;
            if (float.IsNaN(aspect) || float.IsInfinity(aspect) || aspect <= 0.01f)
            {
                aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : (16f / 9f);
            }

            KooimaFrustumResult center = DeskWindow3DSolver.SolveOffAxisFrustum(
                dx,
                dy,
                dz,
                _targetCamera.fieldOfView,
                aspect,
                _targetCamera.nearClipPlane,
                _targetCamera.farClipPlane,
                convDist);

            if (!center.IsActive || !DeskWindow3DSolver.IsProjectionMatrixFinite(center.ProjectionMatrix))
            {
                IsCurrentlyYielded = true;
                LastYieldReason = "NonFiniteProjection";
                RestoreBaseCameraPoseAndResetProjection();
                SetStereoRigActive(false);
                return false;
            }

            Vector3 worldOffset =
                camTf.right * center.EyeOffsetLocal.x +
                camTf.up * center.EyeOffsetLocal.y +
                camTf.forward * center.EyeOffsetLocal.z;

            camTf.position = basePos + worldOffset;
            _targetCamera.projectionMatrix = center.ProjectionMatrix;

            _appliedWorldOffset = worldOffset;
            _lastAppliedWorldPos = camTf.position;
            _hasAppliedToCamera = true;
            _lastCenterResult = center;
            IsCurrentlyYielded = false;
            LastYieldReason = string.Empty;

            bool wantsStereo =
                _desiredState.EffectiveMode == DeskWindow3DMode.SideBySideStereo ||
                _desiredState.EffectiveMode == DeskWindow3DMode.AnaglyphPreview;

            if (wantsStereo)
            {
                float eyeAspect = _desiredState.EffectiveMode == DeskWindow3DMode.SideBySideStereo
                    ? aspect * 0.5f
                    : aspect;

                _lastStereoPair = DeskWindow3DSolver.SolveStereoPair(
                    dx,
                    dy,
                    dz,
                    _desiredState.ComfortIpdMeters,
                    _targetCamera.fieldOfView,
                    eyeAspect,
                    _targetCamera.nearClipPlane,
                    _targetCamera.farClipPlane,
                    convDist);
                _hasLastStereoPair = true;
                UpdateStereoRigCameras(basePos, baseRot, _desiredState.EffectiveMode, _lastStereoPair);
            }
            else
            {
                _hasLastStereoPair = false;
                SetStereoRigActive(false);
            }

            return true;
        }

        public static string EvaluateYieldReason(
            bool hasDesiredState,
            DeskWindow3DMode effectiveMode,
            bool isStudioBaselineLocked,
            bool isAsmrHeadRest,
            bool isOverlayFraming,
            bool hasExternalCameraOverride,
            bool isDanceOrGroupDance)
        {
            if (!hasDesiredState || effectiveMode == DeskWindow3DMode.Off) return "Disabled";
            if (isStudioBaselineLocked) return "StudioBaseline";
            if (isAsmrHeadRest) return "AsmrHeadRest";
            if (isOverlayFraming) return "OverlayMode";
            if (hasExternalCameraOverride) return "ExternalCamera";
            if (isDanceOrGroupDance) return "DanceMode";
            return string.Empty;
        }

        public struct CleanCaptureSuspensionToken
        {
            internal MiyukiDeskWindowProjectionController Controller;
            internal bool WasApplied;
            internal bool WasPositionRestored;
            internal Vector3 SavedWorldOffset;
            internal Matrix4x4 SavedProjection;
        }

        public static CleanCaptureSuspensionToken SuspendForCleanCapture(Camera cam)
        {
            var token = new CleanCaptureSuspensionToken();
            if (cam == null) return token;
            if (!ActiveByCamera.TryGetValue(cam, out MiyukiDeskWindowProjectionController ctrl) || ctrl == null)
            {
                return token;
            }

            token.Controller = ctrl;
            ctrl._isSuspendedForCleanCapture = true;
            if (ctrl._hasAppliedToCamera)
            {
                token.WasApplied = true;
                token.SavedWorldOffset = ctrl._appliedWorldOffset;
                token.SavedProjection = cam.projectionMatrix;
                token.WasPositionRestored = ctrl.RestoreBaseCameraPoseBeforeStep();
            }
            return token;
        }

        public static void ResumeAfterCleanCapture(in CleanCaptureSuspensionToken token)
        {
            MiyukiDeskWindowProjectionController ctrl = token.Controller;
            if (ctrl == null) return;
            ctrl._isSuspendedForCleanCapture = false;
            if (token.WasApplied && ctrl._targetCamera != null && ctrl._hasDesiredState && !ctrl.IsCurrentlyYielded)
            {
                Transform tf = ctrl._targetCamera.transform;
                if (token.WasPositionRestored)
                {
                    tf.position += token.SavedWorldOffset;
                    ctrl._appliedWorldOffset = token.SavedWorldOffset;
                }
                else
                {
                    ctrl._appliedWorldOffset = Vector3.zero;
                }
                ctrl._targetCamera.projectionMatrix = token.SavedProjection;
                ctrl._lastAppliedWorldPos = tf.position;
                ctrl._hasAppliedToCamera = true;
            }
        }

        private void UpdateStereoRigCameras(
            Vector3 basePos,
            Quaternion baseRot,
            DeskWindow3DMode mode,
            in StereoKooimaPairResult pair)
        {
            EnsureStereoRig();
            if (_stereoLeftCam == null || _stereoRightCam == null || _targetCamera == null) return;

            int worldMask = _targetCamera.cullingMask & ~(1 << 5);
            Vector3 right = baseRot * Vector3.right;
            Vector3 up = baseRot * Vector3.up;
            Vector3 fwd = baseRot * Vector3.forward;

            ConfigureEyeCamera(
                _stereoLeftCam,
                basePos + right * pair.LeftEye.EyeOffsetLocal.x + up * pair.LeftEye.EyeOffsetLocal.y + fwd * pair.LeftEye.EyeOffsetLocal.z,
                baseRot,
                pair.LeftEye.ProjectionMatrix,
                mode == DeskWindow3DMode.SideBySideStereo ? new Rect(0f, 0f, 0.5f, 1f) : new Rect(0f, 0f, 1f, 1f),
                worldMask);

            ConfigureEyeCamera(
                _stereoRightCam,
                basePos + right * pair.RightEye.EyeOffsetLocal.x + up * pair.RightEye.EyeOffsetLocal.y + fwd * pair.RightEye.EyeOffsetLocal.z,
                baseRot,
                pair.RightEye.ProjectionMatrix,
                mode == DeskWindow3DMode.SideBySideStereo ? new Rect(0.5f, 0f, 0.5f, 1f) : new Rect(0f, 0f, 1f, 1f),
                worldMask);
        }

        private void ConfigureEyeCamera(
            Camera eyeCam,
            Vector3 pos,
            Quaternion rot,
            Matrix4x4 proj,
            Rect viewportRect,
            int worldMask)
        {
            eyeCam.transform.SetPositionAndRotation(pos, rot);
            eyeCam.fieldOfView = _targetCamera.fieldOfView;
            eyeCam.nearClipPlane = _targetCamera.nearClipPlane;
            eyeCam.farClipPlane = _targetCamera.farClipPlane;
            eyeCam.cullingMask = worldMask;
            eyeCam.clearFlags = _targetCamera.clearFlags;
            eyeCam.backgroundColor = _targetCamera.backgroundColor;
            eyeCam.rect = viewportRect;
            eyeCam.projectionMatrix = proj;
            eyeCam.targetTexture = _stereoPreviewRt;
            // Keep disabled in main render loop so URP UI Overlay camera stack is never occluded;
            // stereo preview/SBS frames are rendered explicitly on demand via RenderStereoPreviewFrame().
            eyeCam.enabled = false;
        }

        /// <summary>
        /// Renders the Side-by-Side stereo preview RenderTexture explicitly using the two off-axis
        /// Kooima eye cameras (skipped by MiyukiLumenMirrorRenderFeature and MiyukiKawaseBlurRenderFeature).
        /// </summary>
        public bool RenderStereoPreviewFrame(int width = 1280, int height = 720)
        {
            if (!_hasLastStereoPair || _stereoLeftCam == null || _stereoRightCam == null || IsCurrentlyYielded)
            {
                return false;
            }
            int safeW = Mathf.Clamp(width, 128, 3840);
            int safeH = Mathf.Clamp(height, 128, 2160);
            if (_stereoPreviewRt == null || _stereoPreviewRt.width != safeW || _stereoPreviewRt.height != safeH)
            {
                ReleaseStereoRenderTexture();
                _stereoPreviewRt = new RenderTexture(safeW, safeH, 24, RenderTextureFormat.ARGB32)
                {
                    name = "MiyukiStereoPreviewRT",
                    antiAliasing = 2
                };
                if (!_stereoPreviewRt.Create())
                {
                    ReleaseStereoRenderTexture();
                    return false;
                }
            }

            if (_desiredState.EffectiveMode == DeskWindow3DMode.AnaglyphPreview)
            {
                // Render Left/Right eyes to temporary targets and composite true Red-Left / Cyan-Right anaglyph
                RenderTexture leftRt = RenderTexture.GetTemporary(safeW, safeH, 24, RenderTextureFormat.ARGB32);
                RenderTexture rightRt = RenderTexture.GetTemporary(safeW, safeH, 24, RenderTextureFormat.ARGB32);
                Texture2D leftTex = null;
                Texture2D rightTex = null;
                Texture2D outTex = null;
                RenderTexture prevActive = RenderTexture.active;
                try
                {
                    _stereoLeftCam.rect = new Rect(0f, 0f, 1f, 1f);
                    _stereoRightCam.rect = new Rect(0f, 0f, 1f, 1f);
                    _stereoLeftCam.targetTexture = leftRt;
                    _stereoRightCam.targetTexture = rightRt;
                    _stereoLeftCam.Render();
                    _stereoRightCam.Render();

                    leftTex = new Texture2D(safeW, safeH, TextureFormat.RGBA32, false);
                    RenderTexture.active = leftRt;
                    leftTex.ReadPixels(new Rect(0, 0, safeW, safeH), 0, 0);

                    rightTex = new Texture2D(safeW, safeH, TextureFormat.RGBA32, false);
                    RenderTexture.active = rightRt;
                    rightTex.ReadPixels(new Rect(0, 0, safeW, safeH), 0, 0);

                    Color32[] lPx = leftTex.GetPixels32();
                    Color32[] rPx = rightTex.GetPixels32();
                    for (int i = 0; i < lPx.Length; i++)
                    {
                        lPx[i] = new Color32(lPx[i].r, rPx[i].g, rPx[i].b, 255);
                    }
                    outTex = new Texture2D(safeW, safeH, TextureFormat.RGBA32, false);
                    outTex.SetPixels32(lPx);
                    outTex.Apply(false, false);
                    Graphics.Blit(outTex, _stereoPreviewRt);
                    return true;
                }
                finally
                {
                    _stereoLeftCam.targetTexture = null;
                    _stereoRightCam.targetTexture = null;
                    RenderTexture.active = prevActive;
                    RenderTexture.ReleaseTemporary(leftRt);
                    RenderTexture.ReleaseTemporary(rightRt);
                    if (leftTex != null) { if (Application.isPlaying) Destroy(leftTex); else DestroyImmediate(leftTex); }
                    if (rightTex != null) { if (Application.isPlaying) Destroy(rightTex); else DestroyImmediate(rightTex); }
                    if (outTex != null) { if (Application.isPlaying) Destroy(outTex); else DestroyImmediate(outTex); }
                }
            }

            _stereoLeftCam.rect = new Rect(0f, 0f, 0.5f, 1f);
            _stereoRightCam.rect = new Rect(0.5f, 0f, 0.5f, 1f);
            _stereoLeftCam.targetTexture = _stereoPreviewRt;
            _stereoRightCam.targetTexture = _stereoPreviewRt;
            _stereoLeftCam.Render();
            _stereoRightCam.Render();
            return true;
        }

        private void EnsureStereoRig()
        {
            if (_stereoLeftCam == null) _stereoLeftCam = CreateAuxEyeCamera(LeftEyeCameraName);
            if (_stereoRightCam == null) _stereoRightCam = CreateAuxEyeCamera(RightEyeCameraName);
        }

        private Camera CreateAuxEyeCamera(string camName)
        {
            var go = new GameObject(camName);
            go.transform.SetParent(transform, false);
            Camera cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.depth = _targetCamera != null ? _targetCamera.depth - 5f : -5f;
            var urp = go.GetComponent<UniversalAdditionalCameraData>() ?? go.AddComponent<UniversalAdditionalCameraData>();
            urp.renderType = CameraRenderType.Base;
            urp.renderPostProcessing = false;
            return cam;
        }

        private void SetStereoRigActive(bool active)
        {
            if (!active)
            {
                if (_stereoLeftCam != null) _stereoLeftCam.enabled = false;
                if (_stereoRightCam != null) _stereoRightCam.enabled = false;
                ReleaseStereoRenderTexture();
            }
        }

        private void ReleaseStereoRenderTexture()
        {
            if (_stereoPreviewRt != null)
            {
                if (_stereoLeftCam != null && _stereoLeftCam.targetTexture == _stereoPreviewRt) _stereoLeftCam.targetTexture = null;
                if (_stereoRightCam != null && _stereoRightCam.targetTexture == _stereoPreviewRt) _stereoRightCam.targetTexture = null;
                _stereoPreviewRt.Release();
                if (Application.isPlaying) Destroy(_stereoPreviewRt);
                else DestroyImmediate(_stereoPreviewRt);
                _stereoPreviewRt = null;
            }
        }

        private void ReleaseStereoRig()
        {
            ReleaseStereoRenderTexture();
            if (_stereoLeftCam != null)
            {
                GameObject go = _stereoLeftCam.gameObject;
                _stereoLeftCam = null;
                if (Application.isPlaying) Destroy(go);
                else DestroyImmediate(go);
            }
            if (_stereoRightCam != null)
            {
                GameObject go = _stereoRightCam.gameObject;
                _stereoRightCam = null;
                if (Application.isPlaying) Destroy(go);
                else DestroyImmediate(go);
            }
        }

        private void RestoreBaseCameraPoseAndResetProjection()
        {
            if (_targetCamera == null) return;
            if (_hasAppliedToCamera)
            {
                Transform tf = _targetCamera.transform;
                if ((tf.position - _lastAppliedWorldPos).sqrMagnitude <= 1e-4f)
                {
                    tf.position -= _appliedWorldOffset;
                }
                _appliedWorldOffset = Vector3.zero;
                _lastAppliedWorldPos = tf.position;
                _hasAppliedToCamera = false;
            }
            _targetCamera.ResetProjectionMatrix();
        }

        private void RegisterCamera(Camera cam)
        {
            if (cam != null) ActiveByCamera[cam] = this;
        }

        private void UnregisterCamera(Camera cam)
        {
            if (cam != null && ActiveByCamera.TryGetValue(cam, out MiyukiDeskWindowProjectionController existing) &&
                ReferenceEquals(existing, this))
            {
                ActiveByCamera.Remove(cam);
            }
        }

        private void OnDisable()
        {
            RestoreBaseCameraPoseAndResetProjection();
            SetStereoRigActive(false);
        }

        private void OnDestroy()
        {
            RestoreBaseCameraPoseAndResetProjection();
            UnregisterCamera(_targetCamera);
            ReleaseStereoRig();
        }
    }
}

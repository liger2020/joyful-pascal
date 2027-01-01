using System;
using System.Collections;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Scripting;

namespace JoyfulPascal.Mobile
{
    /// <summary>
    /// Owns camera presets, orbit/zoom framing, Desk Window 3D off-axis parallax projection,
    /// Cinema MV timeline camera &amp; exposure bias, and JPEG snapshot capture for MiyukiMobileBootstrap.
    /// </summary>
    internal sealed class MobileCameraAndCinemaSubsystem
    {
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

        private readonly MiyukiMobileBootstrap _host;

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
        private bool _isCapturingSnapshot;
        private VolumeProfile _ownedClonedVolumeProfile;

        private bool _hasSavedCinemaExposure;
        private bool _savedCinemaExpActive;
        private bool _savedCinemaExpOverride;
        private float _savedCinemaExpValue;

        public MobileCameraAndCinemaSubsystem(MiyukiMobileBootstrap host)
        {
            _host = host;
        }

        internal void Dispose()
        {
            if (_ownedClonedVolumeProfile != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_ownedClonedVolumeProfile);
                else UnityEngine.Object.DestroyImmediate(_ownedClonedVolumeProfile);
                _ownedClonedVolumeProfile = null;
            }
        }

        private VolumeProfile ResolveVolumeProfile(Volume globalVolume)
        {
            if (globalVolume == null) return null;
            if (globalVolume.sharedProfile != null) return globalVolume.sharedProfile;
            // Fallback to instantiated profile only if sharedProfile is null, and track for OnDestroy cleanup.
            VolumeProfile cloned = globalVolume.profile;
            if (cloned != null && _ownedClonedVolumeProfile == null)
            {
                _ownedClonedVolumeProfile = cloned;
            }
            return cloned;
        }

        internal string ApplyThermalTierRenderSettings(string tier)
        {
            string norm = (tier ?? "nominal").Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");
            string resolvedTier;
            int targetFps;
            float renderScale;
            bool postFxEnabled;
            float bloomIntensity;

            if (norm == "severe" || norm == "critical" || norm == "emergency" || norm == "shutdown")
            {
                resolvedTier = "severe";
                targetFps = 30;
                renderScale = 0.65f;
                postFxEnabled = false;
                bloomIntensity = 0.0f;
            }
            else if (norm == "moderate_30" || norm == "moderate30" || norm == "moderate_streaming")
            {
                resolvedTier = "moderate_30";
                targetFps = 30;
                renderScale = 0.85f;
                postFxEnabled = true;
                bloomIntensity = 0.18f;
            }
            else if (norm == "moderate")
            {
                resolvedTier = "moderate";
                targetFps = 45;
                renderScale = 0.85f;
                postFxEnabled = true;
                bloomIntensity = 0.18f;
            }
            else
            {
                resolvedTier = "nominal";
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
            Camera mainCamera = _host.MainCamera;
            if (mainCamera != null)
            {
                var camData = mainCamera.GetUniversalAdditionalCameraData();
                if (camData != null)
                {
                    camData.renderPostProcessing = postFxEnabled;
                }
            }
            Volume globalVolume = _host.EnsureGlobalVolume();
            VolumeProfile volProfile = ResolveVolumeProfile(globalVolume);
            if (volProfile != null && volProfile.TryGet(out Bloom bloom))
            {
                bloom.active = postFxEnabled;
                bloom.intensity.overrideState = true;
                bloom.intensity.value = bloomIntensity;
            }
            return resolvedTier;
        }

        internal void SetCameraPreset(string preset)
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

        internal void ApplyOrbitDelta(Vector2 delta)
        {
            _camYaw = Mathf.Repeat(_camYaw + delta.x * 0.25f, 360f);
            _camPitch = Mathf.Clamp(_camPitch - delta.y * 0.18f, -15f, 38f);
        }

        internal void ApplyPinchZoomDelta(float pinchDelta)
        {
            _camDistance = Mathf.Clamp(_camDistance - pinchDelta * 0.003f, 0.72f, 3.2f);
        }

        internal void UpdateCameraTransform()
        {
            Camera mainCamera = _host.MainCamera;
            if (mainCamera == null) return;
            if (_cinemaCameraActive && !_host.IsAsmrHeadRest)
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
                _host.ArWalkAndDepth.ArPassthrough ||
                _host.LivePoseAndVrma.IsVrmaActive ||
                _host.IsAsmrHeadRest;

            if (shouldYieldDeskWindow)
            {
                if (_deskWindowProjectionApplied)
                {
                    mainCamera.ResetProjectionMatrix();
                    _deskWindowProjectionApplied = false;
                }
                return;
            }

            float holoScale = _host.Wardrobe.IsHoloChalkEffectivelyVisible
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

        internal void SetDeskWindow3DStateJson(string json)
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

        internal void ClearDeskWindow3D()
        {
            _deskWindowActive = false;
            _deskWindowMode = 0;
            _deskWindowDx = 0f;
            _deskWindowDy = 0f;
            _deskWindowDz = DeskWindow3DSolver.DefaultNominalDistanceMeters;
            if (_host.MainCamera != null && _deskWindowProjectionApplied)
            {
                _host.MainCamera.ResetProjectionMatrix();
            }
            _deskWindowProjectionApplied = false;
            UpdateCameraTransform();
        }

        internal void EvaluateCinemaCameraJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return;
            if (_host.IsAsmrHeadRest) return;
            try
            {
                var p = JsonUtility.FromJson<MobileCinemaCameraPayload>(json);
                if (p == null) return;
                if (!_cinemaCameraActive && _host.MainCamera != null)
                {
                    _savedCamFov = _host.MainCamera.fieldOfView;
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

        internal void ClearCinemaCamera()
        {
            if (_cinemaCameraActive)
            {
                _cinemaCameraActive = false;
                if (_host.MainCamera != null) _host.MainCamera.fieldOfView = _savedCamFov;
                UpdateCameraTransform();
            }
            RestoreCinemaExposureBias();
        }

        internal void SetCinemaExposureBias(float ev)
        {
            float safeEv = (!float.IsNaN(ev) && !float.IsInfinity(ev)) ? Mathf.Clamp(ev, -3.0f, 3.0f) : 0f;
            if (Mathf.Abs(safeEv) < 1e-4f)
            {
                RestoreCinemaExposureBias();
                return;
            }
            Volume globalVolume = _host.GlobalVolume;
            VolumeProfile volProfile = ResolveVolumeProfile(globalVolume);
            if (volProfile != null &&
                volProfile.TryGet(out ColorAdjustments ca) && ca != null)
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
            Volume globalVolume = _host.GlobalVolume;
            VolumeProfile volProfile = ResolveVolumeProfile(globalVolume);
            if (volProfile != null &&
                volProfile.TryGet(out ColorAdjustments ca) && ca != null)
            {
                ca.postExposure.overrideState = _savedCinemaExpOverride;
                ca.postExposure.value = _savedCinemaExpValue;
                ca.active = _savedCinemaExpActive;
            }
        }

        internal void CaptureSnapshot(int maxDim, float quality)
        {
            // BP-16: Prevent re-entrant snapshot coroutines from racing RenderTexture.active / DeskWindow state.
            if (_isCapturingSnapshot || _host == null) return;
            _isCapturingSnapshot = true;
            _host.StartCoroutine(CaptureSnapshotCoroutine(Mathf.Clamp(maxDim, 128, 1920), Mathf.Clamp(quality, 0.3f, 0.98f)));
        }

        private IEnumerator CaptureSnapshotCoroutine(int maxDim, float quality)
        {
            bool wasDeskWindowApplied = _deskWindowProjectionApplied;
            Texture2D rawTex = null;
            Texture2D exportTex = null;
            RenderTexture downRt = null;
            RenderTexture prevActive = null;
            bool capturedPrevActive = false;
            try
            {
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
                    _host.Bridge?.NotifySnapshotCaptured(
                        string.Empty, 0, 0,
                        _host.StageEnv.RoomStage, _host.Facial.Emotion, _host.Facial.Gesture, _host.PoseFrozen);
                    yield break;
                }

                try
                {
                    rawTex = new Texture2D(srcW, srcH, TextureFormat.RGB24, false);
                    exportTex = rawTex;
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
                        capturedPrevActive = true;
                        RenderTexture.active = downRt;
                        exportTex = new Texture2D(outW, outH, TextureFormat.RGB24, false);
                        exportTex.ReadPixels(new Rect(0, 0, outW, outH), 0, 0, false);
                        exportTex.Apply(false, false);
                        RenderTexture.active = prevActive;
                    }

                    byte[] jpg = exportTex.EncodeToJPG(Mathf.RoundToInt(quality * 100f));
                    string dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(jpg);
                    _host.Bridge?.NotifySnapshotCaptured(
                        dataUrl, outW, outH,
                        _host.StageEnv.RoomStage, _host.Facial.Emotion, _host.Facial.Gesture, _host.PoseFrozen);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[MiyukiMobileBootstrap] Snapshot capture failed: {ex.Message}");
                    _host.Bridge?.NotifySnapshotCaptured(
                        string.Empty, 0, 0,
                        _host.StageEnv.RoomStage, _host.Facial.Emotion, _host.Facial.Gesture, _host.PoseFrozen);
                }
            }
            finally
            {
                if (capturedPrevActive && RenderTexture.active == downRt)
                {
                    RenderTexture.active = prevActive;
                }
                if (downRt != null) RenderTexture.ReleaseTemporary(downRt);
                if (exportTex != null && exportTex != rawTex) UnityEngine.Object.Destroy(exportTex);
                if (rawTex != null) UnityEngine.Object.Destroy(rawTex);
                if (wasDeskWindowApplied)
                {
                    _deskWindowSuspendedForSnapshot = false;
                    UpdateCameraTransform();
                }
                _isCapturingSnapshot = false;
            }
        }
    }
}

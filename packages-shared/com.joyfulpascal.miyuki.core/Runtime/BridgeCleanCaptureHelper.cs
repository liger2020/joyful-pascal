using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Shared URP clean-frame capture helper extracted from Desktop and Studio MiyukiUnityBridge
    /// to eliminate duplicated camera/backdrop/UI-overlay hide-render-restore plumbing.
    /// </summary>
    public static class BridgeCleanCaptureHelper
    {
        public struct CleanCaptureContext
        {
            public Camera BaseWorldCam;
            public MiyukiBackdropController BackdropController;
            public GameObject StudioBackdrop;
            public GameObject ShadowCatcherPlane;
            public MiyukiContactShadow ContactShadow;
            public MiyukiEnvironmentDirector EnvironmentDirector;
            public bool IsOverlayMode;
            public bool HasSavedMainCamCullingMask;
            public int SavedMainCamCullingMask;
            public bool CanWriteGlobalState;
            public Func<bool> GetIsRenderingOverlaySsaa;
            public Action<bool> SetIsRenderingOverlaySsaa;
        }

        public readonly struct CleanCaptureCameraOverride
        {
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly float FieldOfView;

            public CleanCaptureCameraOverride(Vector3 position, Quaternion rotation, float fieldOfView)
            {
                Position = position;
                Rotation = rotation;
                FieldOfView = Mathf.Clamp(fieldOfView, 12f, 75f);
            }
        }

        public static bool RenderCleanFrameToTarget(
            in CleanCaptureContext ctx,
            RenderTexture targetRt,
            CleanCaptureBackgroundMode bgMode,
            CleanCaptureCameraOverride? cameraOverride = null)
        {
            Camera baseWorldCam = ctx.BaseWorldCam != null ? ctx.BaseWorldCam : Camera.main;
            if (baseWorldCam == null || targetRt == null) return false;
            if (!targetRt.IsCreated() && !targetRt.Create()) return false;

            Transform camTf = baseWorldCam.transform;
            Vector3 prevCamPos = camTf.position;
            Quaternion prevCamRot = camTf.rotation;
            float prevCamFov = baseWorldCam.fieldOfView;

            UniversalAdditionalCameraData urpCam = baseWorldCam.GetComponent<UniversalAdditionalCameraData>();
            Camera uiOverlayCam = null;
            if (urpCam != null && urpCam.cameraStack != null)
            {
                for (int i = 0; i < urpCam.cameraStack.Count; i++)
                {
                    Camera c = urpCam.cameraStack[i];
                    if (c != null && string.Equals(c.name, "MiyukiUiOverlayCamera", StringComparison.Ordinal))
                    {
                        uiOverlayCam = c;
                        break;
                    }
                }
            }
            if (uiOverlayCam == null)
            {
                Transform found = baseWorldCam.transform.Find("MiyukiUiOverlayCamera");
                if (found != null) uiOverlayCam = found.GetComponent<Camera>();
            }

            int prevCullingMask = baseWorldCam.cullingMask;
            RenderTexture prevTargetTex = baseWorldCam.targetTexture;
            RenderTexture prevActiveRt = RenderTexture.active;
            CameraClearFlags prevClearFlags = baseWorldCam.clearFlags;
            Color prevBackgroundColor = baseWorldCam.backgroundColor;
            bool prevRenderPost = urpCam != null && urpCam.renderPostProcessing;
            bool prevAllowHdr = baseWorldCam.allowHDR;
            bool prevOverlayCamEnabled = uiOverlayCam != null && uiOverlayCam.enabled;
            bool hadUiCamInStack = urpCam != null && urpCam.cameraStack != null && uiOverlayCam != null && urpCam.cameraStack.Contains(uiOverlayCam);
            int uiCamStackIdx = hadUiCamInStack ? urpCam.cameraStack.IndexOf(uiOverlayCam) : -1;
            bool prevRenderingOverlaySsaa = ctx.GetIsRenderingOverlaySsaa != null && ctx.GetIsRenderingOverlaySsaa();
            float prevOverlaySsaaActive = Shader.GetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive);
            bool prevBackdropArHidden = ctx.BackdropController != null && ctx.BackdropController.IsArHidden;
            GameObject backdropGo = ctx.BackdropController != null ? ctx.BackdropController.gameObject : null;
            bool separateStudioBackdrop = ctx.StudioBackdrop != null && (backdropGo == null || !ReferenceEquals(ctx.StudioBackdrop, backdropGo));
            bool prevStudioBackdropActive = separateStudioBackdrop && ctx.StudioBackdrop.activeSelf;
            List<Renderer> hiddenStrayBackdropRenderers = null;
            bool prevShadowCatcherActive = ctx.ShadowCatcherPlane != null && ctx.ShadowCatcherPlane.activeSelf;
            bool prevContactShadowCaptureHidden = ctx.ContactShadow != null && ctx.ContactShadow.IsCaptureHidden;
            bool prevWeatherCaptureHidden = ctx.EnvironmentDirector != null && ctx.EnvironmentDirector.IsWeatherCaptureHidden;

            try
            {
                if (uiOverlayCam != null)
                {
                    uiOverlayCam.enabled = false;
                }
                if (hadUiCamInStack)
                {
                    urpCam.cameraStack.Remove(uiOverlayCam);
                }

                int worldMask = (ctx.IsOverlayMode && ctx.HasSavedMainCamCullingMask) ? ctx.SavedMainCamCullingMask : prevCullingMask;
                baseWorldCam.cullingMask = worldMask & ~(1 << 5);

                bool isCustomBackground = bgMode != CleanCaptureBackgroundMode.Studio;
                if (isCustomBackground)
                {
                    if (ctx.BackdropController != null)
                    {
                        ctx.BackdropController.SetArHidden(true);
                    }
                    if (separateStudioBackdrop)
                    {
                        ctx.StudioBackdrop.SetActive(false);
                    }
                    if (ctx.ShadowCatcherPlane != null)
                    {
                        ctx.ShadowCatcherPlane.SetActive(false);
                    }
                    if (ctx.ContactShadow != null)
                    {
                        ctx.ContactShadow.SetCaptureHidden(true);
                    }
                    if (ctx.EnvironmentDirector != null)
                    {
                        ctx.EnvironmentDirector.SetWeatherCaptureHidden(true);
                    }

                    // Suppress any remaining active Renderers under the backdrop root (e.g., sibling
                    // clickable room interactables, floating posters, or props) without calling SetActive(false)
                    // so component OnDisable lifecycles on ContactShadow / Weather stay undisturbed.
                    if (backdropGo != null)
                    {
                        Renderer[] remaining = backdropGo.GetComponentsInChildren<Renderer>(includeInactive: false);
                        for (int i = 0; i < remaining.Length; i++)
                        {
                            Renderer r = remaining[i];
                            if (r == null || !r.enabled) continue;
                            hiddenStrayBackdropRenderers ??= new List<Renderer>(8);
                            hiddenStrayBackdropRenderers.Add(r);
                            r.enabled = false;
                        }
                    }

                    baseWorldCam.clearFlags = CameraClearFlags.SolidColor;
                    baseWorldCam.backgroundColor = bgMode switch
                    {
                        CleanCaptureBackgroundMode.ChromaGreen => new Color(0f, 1f, 0f, 1f),
                        CleanCaptureBackgroundMode.ChromaBlue => new Color(0f, 0f, 1f, 1f),
                        CleanCaptureBackgroundMode.TransparentAlpha => new Color(0f, 0f, 0f, 0f),
                        _ => prevBackgroundColor
                    };
                    baseWorldCam.allowHDR = false;
                    if (urpCam != null)
                    {
                        urpCam.renderPostProcessing = false;
                    }
                }
                else
                {
                    baseWorldCam.allowHDR = true;
                    if (urpCam != null)
                    {
                        urpCam.renderPostProcessing = true;
                    }
                }

                ctx.SetIsRenderingOverlaySsaa?.Invoke(true);
                if (ctx.CanWriteGlobalState)
                {
                    Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive, 0f);
                }

                if (cameraOverride.HasValue)
                {
                    CleanCaptureCameraOverride ov = cameraOverride.Value;
                    camTf.position = ov.Position;
                    camTf.rotation = ov.Rotation;
                    baseWorldCam.fieldOfView = ov.FieldOfView;
                }

                baseWorldCam.targetTexture = targetRt;
                RenderTexture.active = targetRt;
                baseWorldCam.Render();
                return true;
            }
            finally
            {
                if (cameraOverride.HasValue)
                {
                    camTf.position = prevCamPos;
                    camTf.rotation = prevCamRot;
                    baseWorldCam.fieldOfView = prevCamFov;
                }
                baseWorldCam.targetTexture = prevTargetTex;
                RenderTexture.active = prevActiveRt;
                baseWorldCam.cullingMask = prevCullingMask;
                baseWorldCam.clearFlags = prevClearFlags;
                baseWorldCam.backgroundColor = prevBackgroundColor;
                baseWorldCam.allowHDR = prevAllowHdr;
                if (urpCam != null)
                {
                    urpCam.renderPostProcessing = prevRenderPost;
                }
                if (hiddenStrayBackdropRenderers != null)
                {
                    for (int i = 0; i < hiddenStrayBackdropRenderers.Count; i++)
                    {
                        if (hiddenStrayBackdropRenderers[i] != null)
                        {
                            hiddenStrayBackdropRenderers[i].enabled = true;
                        }
                    }
                }
                if (ctx.BackdropController != null)
                {
                    ctx.BackdropController.SetArHidden(prevBackdropArHidden);
                }
                if (separateStudioBackdrop)
                {
                    ctx.StudioBackdrop.SetActive(prevStudioBackdropActive);
                }
                if (ctx.ShadowCatcherPlane != null)
                {
                    ctx.ShadowCatcherPlane.SetActive(prevShadowCatcherActive);
                }
                if (ctx.ContactShadow != null)
                {
                    ctx.ContactShadow.SetCaptureHidden(prevContactShadowCaptureHidden);
                }
                if (ctx.EnvironmentDirector != null)
                {
                    ctx.EnvironmentDirector.SetWeatherCaptureHidden(prevWeatherCaptureHidden);
                }
                if (hadUiCamInStack && uiOverlayCam != null && !urpCam.cameraStack.Contains(uiOverlayCam))
                {
                    int insertIdx = Mathf.Clamp(uiCamStackIdx, 0, urpCam.cameraStack.Count);
                    urpCam.cameraStack.Insert(insertIdx, uiOverlayCam);
                }
                if (uiOverlayCam != null)
                {
                    uiOverlayCam.enabled = prevOverlayCamEnabled;
                }
                ctx.SetIsRenderingOverlaySsaa?.Invoke(prevRenderingOverlaySsaa);
                if (ctx.CanWriteGlobalState)
                {
                    Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive, prevOverlaySsaaActive);
                }
            }
        }

        public static byte[] CaptureCleanRenderTextureBytes(
            in CleanCaptureContext ctx,
            int width,
            int height,
            CleanCaptureBackgroundMode bgMode,
            bool encodePng)
        {
            Camera baseWorldCam = ctx.BaseWorldCam != null ? ctx.BaseWorldCam : Camera.main;
            if (baseWorldCam == null) return Array.Empty<byte>();

            int w = Mathf.Clamp(width, 16, 4096);
            int h = Mathf.Clamp(height, 16, 4096);

            RenderTexture prevActiveRt = RenderTexture.active;
            RenderTexture tempRt = null;
            Texture2D tempTex = null;
            try
            {
                tempRt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                tempRt.Create();

                if (!RenderCleanFrameToTarget(in ctx, tempRt, bgMode))
                {
                    return Array.Empty<byte>();
                }

                RenderTexture.active = tempRt;
                bool wantRgba = bgMode == CleanCaptureBackgroundMode.TransparentAlpha;
                tempTex = new Texture2D(w, h, wantRgba ? TextureFormat.RGBA32 : TextureFormat.RGB24, false);
                tempTex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tempTex.Apply();

                if (encodePng)
                {
                    return tempTex.EncodeToPNG();
                }

                byte[] rawPixels = tempTex.GetRawTextureData();
                int stride = w * (wantRgba ? 4 : 3);
                byte[] rowBuf = new byte[stride];
                for (int y = 0; y < h / 2; y++)
                {
                    int topOff = y * stride;
                    int botOff = (h - 1 - y) * stride;
                    Buffer.BlockCopy(rawPixels, topOff, rowBuf, 0, stride);
                    Buffer.BlockCopy(rawPixels, botOff, rawPixels, topOff, stride);
                    Buffer.BlockCopy(rowBuf, 0, rawPixels, botOff, stride);
                }
                return rawPixels;
            }
            finally
            {
                RenderTexture.active = prevActiveRt;
                if (tempTex != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(tempTex);
                    else UnityEngine.Object.DestroyImmediate(tempTex);
                }
                if (tempRt != null)
                {
                    tempRt.Release();
                    if (Application.isPlaying) UnityEngine.Object.Destroy(tempRt);
                    else UnityEngine.Object.DestroyImmediate(tempRt);
                }
            }
        }
    }
}

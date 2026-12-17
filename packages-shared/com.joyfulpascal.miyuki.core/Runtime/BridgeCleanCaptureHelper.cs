using System;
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

        public static bool RenderCleanFrameToTarget(
            in CleanCaptureContext ctx,
            RenderTexture targetRt,
            CleanCaptureBackgroundMode bgMode)
        {
            Camera baseWorldCam = ctx.BaseWorldCam != null ? ctx.BaseWorldCam : Camera.main;
            if (baseWorldCam == null || targetRt == null) return false;
            if (!targetRt.IsCreated() && !targetRt.Create()) return false;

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
            bool separateStudioBackdrop = ctx.StudioBackdrop != null && (ctx.BackdropController == null || !ReferenceEquals(ctx.StudioBackdrop, ctx.BackdropController.gameObject));
            bool prevStudioBackdropActive = separateStudioBackdrop && ctx.StudioBackdrop.activeSelf;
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

                baseWorldCam.targetTexture = targetRt;
                RenderTexture.active = targetRt;
                baseWorldCam.Render();
                return true;
            }
            finally
            {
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

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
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

        private static bool AreMatricesApproxEqual(in Matrix4x4 a, in Matrix4x4 b)
        {
            for (int r = 0; r < 4; r++)
            {
                for (int c = 0; c < 4; c++)
                {
                    if (Mathf.Abs(a[r, c] - b[r, c]) > 1e-4f) return false;
                }
            }
            return true;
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

            MiyukiDeskWindowProjectionController.CleanCaptureSuspensionToken deskWindowToken =
                MiyukiDeskWindowProjectionController.SuspendForCleanCapture(baseWorldCam);
            try
            {
            Transform camTf = baseWorldCam.transform;
            Vector3 prevCamPos = camTf.position;
            Quaternion prevCamRot = camTf.rotation;
            float prevCamFov = baseWorldCam.fieldOfView;
            Matrix4x4 prevProjection = baseWorldCam.projectionMatrix;
            Matrix4x4 expectedSymmetricProj = Matrix4x4.Perspective(
                prevCamFov,
                baseWorldCam.aspect > 1e-4f ? baseWorldCam.aspect : (16f / 9f),
                Mathf.Max(0.001f, baseWorldCam.nearClipPlane),
                Mathf.Max(0.1f, baseWorldCam.farClipPlane));
            bool hadExternalCustomProj = !AreMatricesApproxEqual(prevProjection, expectedSymmetricProj);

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

                if (hadExternalCustomProj || cameraOverride.HasValue)
                {
                    baseWorldCam.ResetProjectionMatrix();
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
                if (hadExternalCustomProj)
                {
                    baseWorldCam.projectionMatrix = prevProjection;
                }
                else
                {
                    baseWorldCam.ResetProjectionMatrix();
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
            finally
            {
                MiyukiDeskWindowProjectionController.ResumeAfterCleanCapture(in deskWindowToken);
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

        // ---------------------------------------------------------------------
        // U16: 16-bit Half-Float Linear HDR, EXR, Rec.2020 ST.2084 PQ rgb48le
        //      & Multi-Exposure Mertens HDR Burst Capture (Zero unsafe code)
        // ---------------------------------------------------------------------
        private const float PqM1 = 2610.0f / 16384.0f;
        private const float PqM2 = (2523.0f / 4096.0f) * 128.0f;
        private const float PqC1 = 3424.0f / 4096.0f;
        private const float PqC2 = (2413.0f / 4096.0f) * 32.0f;
        private const float PqC3 = (2392.0f / 4096.0f) * 32.0f;

        /// <summary>
        /// Converts a linear Rec.709 RGB pixel to 16-bit SMPTE ST.2084 PQ Rec.2020 channel values
        /// anchored at diffuseWhiteNits (default 203 nits per ITU-R BT.2408).
        /// Matches tests/golden/u16_cinema_mv_photo2_vectors.json.
        /// </summary>
        public static void LinearRec709ToPq16(
            Color linearRec709,
            float diffuseWhiteNits,
            out ushort r16,
            out ushort g16,
            out ushort b16)
        {
            float r7 = linearRec709.r > 0f && !float.IsNaN(linearRec709.r) && !float.IsInfinity(linearRec709.r) ? linearRec709.r : 0f;
            float g7 = linearRec709.g > 0f && !float.IsNaN(linearRec709.g) && !float.IsInfinity(linearRec709.g) ? linearRec709.g : 0f;
            float b7 = linearRec709.b > 0f && !float.IsNaN(linearRec709.b) && !float.IsInfinity(linearRec709.b) ? linearRec709.b : 0f;

            // Exact ITU-R BT.2087 Rec.709 -> Rec.2020 primary matrix (row sums == 1.000000)
            float r20 = Mathf.Max(0f, 0.6274040f * r7 + 0.3292820f * g7 + 0.0433140f * b7);
            float g20 = Mathf.Max(0f, 0.0690970f * r7 + 0.9195418f * g7 + 0.0113612f * b7);
            float b20 = Mathf.Max(0f, 0.0163916f * r7 + 0.0880134f * g7 + 0.8955950f * b7);

            float safeWhite = (!float.IsNaN(diffuseWhiteNits) && !float.IsInfinity(diffuseWhiteNits))
                ? Mathf.Clamp(diffuseWhiteNits, 80f, 1000f)
                : 203.0f;
            float scale = safeWhite / 10000.0f;

            r16 = LinearNormToPqU16(r20 * scale);
            g16 = LinearNormToPqU16(g20 * scale);
            b16 = LinearNormToPqU16(b20 * scale);
        }

        public static ushort LinearNormToPqU16(float linearNorm10k)
        {
            if (float.IsNaN(linearNorm10k) || linearNorm10k <= 0f) return 0;
            if (float.IsInfinity(linearNorm10k) || linearNorm10k >= 1f) return 65535;
            double y = linearNorm10k;
            double ym1 = Math.Pow(y, PqM1);
            double num = PqC1 + PqC2 * ym1;
            double den = 1.0 + PqC3 * ym1;
            double pq = Math.Pow(num / den, PqM2);
            int val = (int)Math.Round(pq * 65535.0);
            if (val < 0) return 0;
            if (val > 65535) return 65535;
            return (ushort)val;
        }

        /// <summary>
        /// Encodes Unity bottom-up linear Rec.709 Color[] pixels into top-down 16-bit little-endian
        /// rgb48le ST.2084 PQ BT.2020 bytes for direct PyAV 10-bit HDR10 AV1/HEVC streaming.
        /// </summary>
        public static byte[] EncodeLinearHdrToPqRgb48Le(
            Color[] bottomUpLinearPixels,
            int width,
            int height,
            float diffuseWhiteNits = 203.0f)
        {
            if (bottomUpLinearPixels == null || width <= 0 || height <= 0 || bottomUpLinearPixels.Length < width * height)
            {
                return Array.Empty<byte>();
            }

            byte[] output = new byte[width * height * 6];
            Parallel.For(0, height, y =>
            {
                int srcRow = (height - 1 - y) * width;
                int dstRow = y * width * 6;
                for (int x = 0; x < width; x++)
                {
                    LinearRec709ToPq16(bottomUpLinearPixels[srcRow + x], diffuseWhiteNits, out ushort r16, out ushort g16, out ushort b16);
                    int o = dstRow + x * 6;
                    output[o] = (byte)(r16 & 0xFF);
                    output[o + 1] = (byte)((r16 >> 8) & 0xFF);
                    output[o + 2] = (byte)(g16 & 0xFF);
                    output[o + 3] = (byte)((g16 >> 8) & 0xFF);
                    output[o + 4] = (byte)(b16 & 0xFF);
                    output[o + 5] = (byte)((b16 >> 8) & 0xFF);
                }
            });
            return output;
        }

        /// <summary>
        /// Pure managed Mertens well-exposedness + saturation + local Laplacian contrast HDR bracket fusion.
        /// Matches tests/golden/u16_cinema_mv_photo2_vectors.json across C#, Python, and Kotlin.
        /// </summary>
        public static Color[] FuseExposureBracketsMertens(
            IReadOnlyList<Color[]> bracketsSrgb,
            int width,
            int height)
        {
            if (bracketsSrgb == null || bracketsSrgb.Count == 0 || width <= 0 || height <= 0)
            {
                return Array.Empty<Color>();
            }

            int pixelCount = width * height;
            int kCount = bracketsSrgb.Count;
            if (kCount == 1)
            {
                var single = new Color[pixelCount];
                Array.Copy(bracketsSrgb[0], single, Math.Min(pixelCount, bracketsSrgb[0].Length));
                return single;
            }

            float[][] lumas = new float[kCount][];
            for (int k = 0; k < kCount; k++)
            {
                Color[] frame = bracketsSrgb[k];
                float[] lum = new float[pixelCount];
                if (frame != null && frame.Length >= pixelCount)
                {
                    for (int i = 0; i < pixelCount; i++)
                    {
                        Color c = frame[i];
                        lum[i] = 0.2126f * Mathf.Clamp01(c.r) + 0.7152f * Mathf.Clamp01(c.g) + 0.0722f * Mathf.Clamp01(c.b);
                    }
                }
                lumas[k] = lum;
            }

            Color[] fused = new Color[pixelCount];

            Parallel.For(0, height, y =>
            {
                double[] weights = new double[kCount];
                int yUp = y > 0 ? y - 1 : 0;
                int yDown = y + 1 < height ? y + 1 : height - 1;
                int rowOff = y * width;
                int rowUp = yUp * width;
                int rowDown = yDown * width;

                for (int x = 0; x < width; x++)
                {
                    int idx = rowOff + x;
                    int xLeft = x > 0 ? x - 1 : 0;
                    int xRight = x + 1 < width ? x + 1 : width - 1;
                    double wSum = 0.0;

                    for (int k = 0; k < kCount; k++)
                    {
                        Color[] frame = bracketsSrgb[k];
                        if (frame == null || frame.Length < pixelCount)
                        {
                            weights[k] = 0.0;
                            continue;
                        }

                        Color c = frame[idx];
                        double r = c.r < 0f ? 0.0 : (c.r > 1f ? 1.0 : c.r);
                        double g = c.g < 0f ? 0.0 : (c.g > 1f ? 1.0 : c.g);
                        double b = c.b < 0f ? 0.0 : (c.b > 1f ? 1.0 : c.b);

                        double dr = (r - 0.5) / 0.2;
                        double dg = (g - 0.5) / 0.2;
                        double db = (b - 0.5) / 0.2;
                        double wellExp = Math.Exp(-0.5 * (dr * dr + dg * dg + db * db));

                        double mu = (r + g + b) / 3.0;
                        double sat = Math.Sqrt(((r - mu) * (r - mu) + (g - mu) * (g - mu) + (b - mu) * (b - mu)) / 3.0);

                        float[] lum = lumas[k];
                        double contrast = Math.Abs(
                            4.0 * lum[idx]
                            - lum[rowOff + xLeft]
                            - lum[rowOff + xRight]
                            - lum[rowUp + x]
                            - lum[rowDown + x]);

                        double wk = Math.Pow(contrast + 1e-4, 0.35)
                            * Math.Pow(sat + 1e-4, 0.25)
                            * (wellExp + 1e-4)
                            + 1e-6;
                        weights[k] = wk;
                        wSum += wk;
                    }

                    double fr = 0.0, fg = 0.0, fb = 0.0;
                    if (wSum > 1e-12)
                    {
                        double inv = 1.0 / wSum;
                        for (int k = 0; k < kCount; k++)
                        {
                            double nw = weights[k] * inv;
                            Color c = bracketsSrgb[k][idx];
                            double r = c.r < 0f ? 0.0 : (c.r > 1f ? 1.0 : c.r);
                            double g = c.g < 0f ? 0.0 : (c.g > 1f ? 1.0 : c.g);
                            double b = c.b < 0f ? 0.0 : (c.b > 1f ? 1.0 : c.b);
                            fr += nw * r;
                            fg += nw * g;
                            fb += nw * b;
                        }
                    }

                    fused[idx] = new Color(
                        fr < 0.0 ? 0f : (fr > 1.0 ? 1f : (float)fr),
                        fg < 0.0 ? 0f : (fg > 1.0 ? 1f : (float)fg),
                        fb < 0.0 ? 0f : (fb > 1.0 ? 1f : (float)fb),
                        1f);
                }
            });

            return fused;
        }

        public static Color[] CropPixelGrid(Color[] src, int srcWidth, int srcHeight, RectInt cropRect)
        {
            if (src == null || srcWidth <= 0 || srcHeight <= 0 || src.Length < srcWidth * srcHeight)
            {
                return Array.Empty<Color>();
            }
            if (cropRect.x == 0 && cropRect.y == 0 && cropRect.width == srcWidth && cropRect.height == srcHeight)
            {
                return src;
            }

            int cw = Mathf.Clamp(cropRect.width, 1, srcWidth);
            int ch = Mathf.Clamp(cropRect.height, 1, srcHeight);
            int cx = Mathf.Clamp(cropRect.x, 0, srcWidth - cw);
            int cy = Mathf.Clamp(cropRect.y, 0, srcHeight - ch);

            Color[] dst = new Color[cw * ch];
            for (int y = 0; y < ch; y++)
            {
                Array.Copy(src, (cy + y) * srcWidth + cx, dst, y * cw, cw);
            }
            return dst;
        }

        private static VolumeProfile ResolveVolumeProfileSafe(Volume studioVolume)
        {
            if (studioVolume == null) return null;
            return Application.isPlaying ? studioVolume.profile : studioVolume.sharedProfile;
        }

        public static bool CaptureCleanHdrHalfFloatPixels(
            in CleanCaptureContext ctx,
            int width,
            int height,
            out Color[] bottomUpLinearPixels,
            Volume studioVolume = null)
        {
            bottomUpLinearPixels = Array.Empty<Color>();
            Camera baseWorldCam = ctx.BaseWorldCam != null ? ctx.BaseWorldCam : Camera.main;
            if (baseWorldCam == null) return false;

            int w = Mathf.Clamp(width, 16, 4096);
            int h = Mathf.Clamp(height, 16, 4096);

            // Bypass URP display tonemapping during linear ARGBHalf capture so scene-referred >1.0 HDR headroom
            // survives intact into 16-bit OpenEXR and ST.2084 PQ (>203 nits), restoring losslessly in finally.
            VolumeProfile prof = ResolveVolumeProfileSafe(studioVolume);
            Tonemapping tonemapping = null;
            bool hasTonemapping = prof != null && prof.TryGet(out tonemapping) && tonemapping != null;
            bool prevTonemappingActive = hasTonemapping && tonemapping.active;

            RenderTexture prevActiveRt = RenderTexture.active;
            RenderTexture tempRt = null;
            Texture2D tempTex = null;
            try
            {
                if (hasTonemapping)
                {
                    tonemapping.active = false;
                }

                var desc = new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGBHalf, 24)
                {
                    sRGB = false,
                    msaaSamples = 4
                };
                tempRt = new RenderTexture(desc);
                if (!tempRt.Create()) return false;

                if (!RenderCleanFrameToTarget(in ctx, tempRt, CleanCaptureBackgroundMode.Studio))
                {
                    return false;
                }

                RenderTexture.active = tempRt;
                tempTex = new Texture2D(w, h, TextureFormat.RGBAHalf, false, linear: true);
                tempTex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tempTex.Apply(false, false);
                bottomUpLinearPixels = tempTex.GetPixels();
                return bottomUpLinearPixels != null && bottomUpLinearPixels.Length == w * h;
            }
            finally
            {
                if (hasTonemapping)
                {
                    tonemapping.active = prevTonemappingActive;
                }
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

        public static byte[] CaptureCleanHdrExrBytes(
            in CleanCaptureContext ctx,
            int width,
            int height,
            PhotoAspectPreset aspectPreset = PhotoAspectPreset.Ratio16x9,
            Volume studioVolume = null)
        {
            int w = Mathf.Clamp(width, 16, 4096);
            int h = Mathf.Clamp(height, 16, 4096);
            if (!CaptureCleanHdrHalfFloatPixels(in ctx, w, h, out Color[] linearPixels, studioVolume))
            {
                return Array.Empty<byte>();
            }

            RectInt crop = MiyukiCinemaTimelineEvaluator.ComputeAspectCropRect(w, h, aspectPreset);
            Color[] cropped = CropPixelGrid(linearPixels, w, h, crop);
            return EncodeLinearPixelsToExrBytes(cropped, crop.width, crop.height);
        }

        public static byte[] EncodeLinearPixelsToExrBytes(Color[] bottomUpLinearPixels, int width, int height)
        {
            if (bottomUpLinearPixels == null || width <= 0 || height <= 0 || bottomUpLinearPixels.Length < width * height)
            {
                return Array.Empty<byte>();
            }

            Texture2D tex = null;
            try
            {
                tex = new Texture2D(width, height, TextureFormat.RGBAHalf, false, linear: true);
                tex.SetPixels(bottomUpLinearPixels);
                tex.Apply(false, false);
                return tex.EncodeToEXR(Texture2D.EXRFlags.CompressZIP);
            }
            finally
            {
                if (tex != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(tex);
                    else UnityEngine.Object.DestroyImmediate(tex);
                }
            }
        }

        public static byte[] CaptureCleanHdr10Rgb48Bytes(
            in CleanCaptureContext ctx,
            int width,
            int height,
            float diffuseWhiteNits = 203.0f,
            Volume studioVolume = null)
        {
            int w = Mathf.Clamp(width, 16, 4096);
            int h = Mathf.Clamp(height, 16, 4096);
            if (!CaptureCleanHdrHalfFloatPixels(in ctx, w, h, out Color[] linearPixels, studioVolume))
            {
                return Array.Empty<byte>();
            }
            return EncodeLinearHdrToPqRgb48Le(linearPixels, w, h, diffuseWhiteNits);
        }

        public static HdrBurstCaptureResult CaptureExposureBracketHdrBurst(
            in CleanCaptureContext ctx,
            Volume studioVolume,
            PhotoBurstOptions options)
        {
            PhotoBurstOptions opts = options ?? new PhotoBurstOptions();
            int w = Mathf.Clamp(opts.width <= 0 ? 1920 : opts.width, 16, 4096);
            int h = Mathf.Clamp(opts.height <= 0 ? 1080 : opts.height, 16, 4096);
            float[] evOffsets = opts.BuildEvOffsets();

            VolumeProfile prof = ResolveVolumeProfileSafe(studioVolume);
            ColorAdjustments colorAdj = null;
            bool hasColorAdj = prof != null && prof.TryGet(out colorAdj) && colorAdj != null;
            bool prevCaActive = hasColorAdj && colorAdj.active;
            bool prevExpOverride = hasColorAdj && colorAdj.postExposure.overrideState;
            float prevExpValue = hasColorAdj ? colorAdj.postExposure.value : 0f;

            var brackets = new List<Color[]>(evOffsets.Length);
            Color[] linearBaseForExr = null;

            RenderTexture prevActiveRt = RenderTexture.active;
            RenderTexture srgbRt = null;
            Texture2D readTex = null;

            try
            {
                if (opts.exportExr16Bit)
                {
                    CaptureCleanHdrHalfFloatPixels(in ctx, w, h, out linearBaseForExr, studioVolume);
                }

                if (hasColorAdj)
                {
                    srgbRt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                    if (!srgbRt.Create()) return default;
                    readTex = new Texture2D(w, h, TextureFormat.RGB24, false);

                    colorAdj.active = true;
                    for (int i = 0; i < evOffsets.Length; i++)
                    {
                        float targetEv = (prevExpOverride ? prevExpValue : 0f) + evOffsets[i];
                        colorAdj.postExposure.Override(targetEv);
                        if (!RenderCleanFrameToTarget(in ctx, srgbRt, CleanCaptureBackgroundMode.Studio))
                        {
                            continue;
                        }
                        RenderTexture.active = srgbRt;
                        readTex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                        readTex.Apply(false, false);
                        brackets.Add(readTex.GetPixels());
                    }
                }
                else
                {
                    // Software EV-bracket fallback from a single true linear ARGBHalf frame when no URP ColorAdjustments exists.
                    Color[] linearSrc = linearBaseForExr;
                    if (linearSrc == null || linearSrc.Length != w * h)
                    {
                        CaptureCleanHdrHalfFloatPixels(in ctx, w, h, out linearSrc, studioVolume);
                        linearBaseForExr = linearSrc;
                    }
                    if (linearSrc != null && linearSrc.Length == w * h)
                    {
                        for (int i = 0; i < evOffsets.Length; i++)
                        {
                            float gain = Mathf.Pow(2f, evOffsets[i]);
                            var evFrame = new Color[linearSrc.Length];
                            for (int p = 0; p < linearSrc.Length; p++)
                            {
                                Color lin = linearSrc[p];
                                float r = Mathf.LinearToGammaSpace(ReinhardScalar(Mathf.Max(0f, lin.r) * gain));
                                float g = Mathf.LinearToGammaSpace(ReinhardScalar(Mathf.Max(0f, lin.g) * gain));
                                float b = Mathf.LinearToGammaSpace(ReinhardScalar(Mathf.Max(0f, lin.b) * gain));
                                evFrame[p] = new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b), 1f);
                            }
                            brackets.Add(evFrame);
                        }
                    }
                }
            }
            finally
            {
                if (hasColorAdj)
                {
                    colorAdj.postExposure.overrideState = prevExpOverride;
                    colorAdj.postExposure.value = prevExpValue;
                    colorAdj.active = prevCaActive;
                }
                RenderTexture.active = prevActiveRt;
                if (readTex != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(readTex);
                    else UnityEngine.Object.DestroyImmediate(readTex);
                }
                if (srgbRt != null)
                {
                    srgbRt.Release();
                    if (Application.isPlaying) UnityEngine.Object.Destroy(srgbRt);
                    else UnityEngine.Object.DestroyImmediate(srgbRt);
                }
            }

            if (brackets.Count == 0) return default;

            Color[] fused = FuseExposureBracketsMertens(brackets, w, h);
            RectInt crop = MiyukiCinemaTimelineEvaluator.ComputeAspectCropRect(w, h, opts.aspectPreset);
            Color[] croppedSrgb = CropPixelGrid(fused, w, h, crop);

            byte[] pngBytes = Array.Empty<byte>();
            Texture2D outTex = null;
            try
            {
                outTex = new Texture2D(crop.width, crop.height, TextureFormat.RGB24, false);
                outTex.SetPixels(croppedSrgb);
                outTex.Apply(false, false);
                pngBytes = outTex.EncodeToPNG();
            }
            finally
            {
                if (outTex != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(outTex);
                    else UnityEngine.Object.DestroyImmediate(outTex);
                }
            }

            byte[] exrBytes = Array.Empty<byte>();
            if (opts.exportExr16Bit && linearBaseForExr != null && linearBaseForExr.Length == w * h)
            {
                Color[] croppedLinear = CropPixelGrid(linearBaseForExr, w, h, crop);
                exrBytes = EncodeLinearPixelsToExrBytes(croppedLinear, crop.width, crop.height);
            }

            return new HdrBurstCaptureResult(pngBytes, exrBytes, crop.width, crop.height, brackets.Count);
        }

        private static float ReinhardScalar(float v) => v / (1f + v);
    }
}

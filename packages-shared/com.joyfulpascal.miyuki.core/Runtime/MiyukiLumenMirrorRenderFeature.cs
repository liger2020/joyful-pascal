using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Round 3 (#35 / F6): URP 17 RenderGraph half-resolution compute SSGI-Lite feature ("Lumen Mirror Light").
    /// Runs at BeforeRenderingTransparents (immediately after URP's resolved single-sample CopyColorPass)
    /// with zero extra geometry draws, reading URP opaque color, depth, and normals into a ping-pong half-res
    /// RGBAHalf history RTHandle (< 4 MB at 1080p).
    /// Skips enqueuing on Reflection/Preview/Overlay cameras, Transparent Overlay SSAA mode,
    /// Studio Baseline mode, Compact6Gb/EcoOff tiers, or GPUs without compute support.
    /// </summary>
    public sealed class MiyukiLumenMirrorRenderFeature : ScriptableRendererFeature
    {
        public const string ComputeShaderResourcePath = "Shaders/MiyukiSsgiLite";
        private const string KernelRaymarchName = "CS_SsgiRaymarch";
        private const string KernelBilateralName = "CS_SsgiBilateralTemporal";

        public static readonly int ShaderIdSsgiBounceTex = Shader.PropertyToID("_MiyukiSsgiBounceTex");
        public static readonly int ShaderIdSsgiWeight = Shader.PropertyToID("_MiyukiSsgiWeight");

        private static readonly int OverlayActiveId = Shader.PropertyToID("_MiyukiOverlaySsaaActive");
        private static readonly int SourceColorTexId = Shader.PropertyToID("_SourceColorTex");
        private static readonly int SourceDepthTexId = Shader.PropertyToID("_SourceDepthTex");
        private static readonly int SourceNormalsTexId = Shader.PropertyToID("_SourceNormalsTex");
        private static readonly int SsgiRawOutId = Shader.PropertyToID("_SsgiRawOut");
        private static readonly int SsgiRawInId = Shader.PropertyToID("_SsgiRawIn");
        private static readonly int SsgiHistoryInId = Shader.PropertyToID("_SsgiHistoryIn");
        private static readonly int SsgiFilteredOutId = Shader.PropertyToID("_SsgiFilteredOut");
        private static readonly int HalfTexelSizeId = Shader.PropertyToID("_HalfTexelSize");
        private static readonly int ZBufferParamsCopyId = Shader.PropertyToID("_ZBufferParamsCopy");
        private static readonly int SsgiParamsId = Shader.PropertyToID("_SsgiParams");

        private static ComputeShader _cachedComputeShader;
        private static bool _computeShaderLookupDone;

        public static bool RuntimeSsgiEnabled { get; private set; }
        public static int RuntimeRayCount { get; private set; } = 8;
        public static float RuntimeSsgiWeight { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _cachedComputeShader = null;
            _computeShaderLookupDone = false;
            RuntimeSsgiEnabled = false;
            RuntimeRayCount = 8;
            RuntimeSsgiWeight = 0f;
            Shader.SetGlobalFloat(ShaderIdSsgiWeight, 0f);
        }

        public static void ConfigureRuntime(bool enabled, int rayCount, float ssgiWeight)
        {
            RuntimeSsgiEnabled = enabled;
            RuntimeRayCount = Mathf.Clamp(rayCount, 0, 12);
            RuntimeSsgiWeight = enabled ? Mathf.Clamp01(ssgiWeight) : 0f;
            if (!enabled)
            {
                Shader.SetGlobalFloat(ShaderIdSsgiWeight, 0f);
                Shader.SetGlobalTexture(ShaderIdSsgiBounceTex, Texture2D.blackTexture);
            }
        }

        public static void DisableRuntime()
        {
            ConfigureRuntime(false, 0, 0f);
        }

        public static ComputeShader ResolveComputeShader()
        {
            if (!_computeShaderLookupDone)
            {
                _computeShaderLookupDone = true;
                if (SystemInfo.supportsComputeShaders)
                {
                    _cachedComputeShader = Resources.Load<ComputeShader>(ComputeShaderResourcePath);
                }
            }
            return _cachedComputeShader;
        }

        private LumenSsgiLitePass _pass;

        public override void Create()
        {
            _pass = new LumenSsgiLitePass
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents
            };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (_pass == null) return;
            if (!RuntimeSsgiEnabled || RuntimeSsgiWeight <= 0.001f || !SystemInfo.supportsComputeShaders)
            {
                Shader.SetGlobalFloat(ShaderIdSsgiWeight, 0f);
                return;
            }
            if (Shader.GetGlobalFloat(OverlayActiveId) >= 0.5f)
            {
                Shader.SetGlobalFloat(ShaderIdSsgiWeight, 0f);
                return;
            }

            ref readonly CameraData camData = ref renderingData.cameraData;
            Camera cam = camData.camera;
            if (cam == null ||
                camData.cameraType == CameraType.Reflection ||
                camData.cameraType == CameraType.Preview ||
                camData.isPreviewCamera ||
                camData.renderType == CameraRenderType.Overlay ||
                cam.name == "MiyukiUiOverlayCamera" ||
                cam.name == "MiyukiOverlaySsaaCamera" ||
                cam.name == "MiyukiStereoLeftEyeCamera" ||
                cam.name == "MiyukiStereoRightEyeCamera")
            {
                return;
            }

            if (ResolveComputeShader() == null)
            {
                Shader.SetGlobalFloat(ShaderIdSsgiWeight, 0f);
                return;
            }

            // If target resolution changed since the last SSGI frame, unbind the old persistent RTHandle
            // BEFORE DrawOpaqueObjects records so opaque shaders never sample a reallocated handle.
            int halfW = Mathf.Max(16, camData.cameraTargetDescriptor.width / 2);
            int halfH = Mathf.Max(16, camData.cameraTargetDescriptor.height / 2);
            if (_pass.NeedsResizeReset(halfW, halfH))
            {
                Shader.SetGlobalFloat(ShaderIdSsgiWeight, 0f);
                Shader.SetGlobalTexture(ShaderIdSsgiBounceTex, Texture2D.blackTexture);
            }

            renderer.EnqueuePass(_pass);
        }

        protected override void Dispose(bool disposing)
        {
            _pass?.Dispose();
            _pass = null;
        }

        private sealed class RaymarchPassData
        {
            public ComputeShader Compute;
            public int Kernel;
            public TextureHandle SourceColor;
            public TextureHandle SourceDepth;
            public TextureHandle SourceNormals;
            public TextureHandle RawOut;
            public int HalfWidth;
            public int HalfHeight;
            public Vector4 HalfTexelSize;
            public Vector4 ZBufferParams;
            public Vector4 SsgiParams;
        }

        private sealed class BilateralPassData
        {
            public ComputeShader Compute;
            public int Kernel;
            public TextureHandle RawIn;
            public TextureHandle HistoryIn;
            public TextureHandle FilteredOut;
            public int HalfWidth;
            public int HalfHeight;
            public Vector4 HalfTexelSize;
            public Vector4 SsgiParams;
            public float PublishWeight;
        }

        private sealed class LumenSsgiLitePass : ScriptableRenderPass
        {
            private static readonly ProfilingSampler RaymarchSampler = new ProfilingSampler("MiyukiLumenSsgiRaymarch");
            private static readonly ProfilingSampler BilateralSampler = new ProfilingSampler("MiyukiLumenSsgiBilateral");

            private RTHandle _historyA;
            private RTHandle _historyB;
            private int _lastHalfW;
            private int _lastHalfH;
            private int _frameCounter;
            private bool _historyInitialized;

            public LumenSsgiLitePass()
            {
                ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal | ScriptableRenderPassInput.Color);
            }

            public bool NeedsResizeReset(int halfW, int halfH) =>
                _lastHalfW != 0 && (_lastHalfW != halfW || _lastHalfH != halfH);

            public void Dispose()
            {
                _historyA?.Release();
                _historyA = null;
                _historyB?.Release();
                _historyB = null;
                _lastHalfW = 0;
                _lastHalfH = 0;
                _historyInitialized = false;
                Shader.SetGlobalFloat(ShaderIdSsgiWeight, 0f);
                Shader.SetGlobalTexture(ShaderIdSsgiBounceTex, Texture2D.blackTexture);
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                if (!RuntimeSsgiEnabled || RuntimeSsgiWeight <= 0.001f || !SystemInfo.supportsComputeShaders)
                {
                    return;
                }

                // Transparent Overlay SSAA mode must preserve crisp alpha=0 background without SSGI bleed
                if (Shader.GetGlobalFloat(OverlayActiveId) >= 0.5f)
                {
                    return;
                }

                UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
                Camera cam = cameraData.camera;
                if (cam == null ||
                    cameraData.cameraType == CameraType.Reflection ||
                    cameraData.cameraType == CameraType.Preview ||
                    cameraData.isPreviewCamera ||
                    cameraData.renderType == CameraRenderType.Overlay ||
                    cam.name == "MiyukiUiOverlayCamera" ||
                    cam.name == "MiyukiOverlaySsaaCamera" ||
                    cam.name == "MiyukiStereoLeftEyeCamera" ||
                    cam.name == "MiyukiStereoRightEyeCamera")
                {
                    return;
                }

                UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
                // Strictly require URP's resolved single-sample cameraOpaqueTexture (never bind MSAA activeColorTexture to Texture2D)
                if (resourceData.isActiveTargetBackBuffer ||
                    !resourceData.cameraOpaqueTexture.IsValid() ||
                    !resourceData.cameraDepthTexture.IsValid() ||
                    !resourceData.cameraNormalsTexture.IsValid())
                {
                    return;
                }

                ComputeShader compute = ResolveComputeShader();
                if (compute == null)
                {
                    return;
                }

                int fullW = cameraData.cameraTargetDescriptor.width;
                int fullH = cameraData.cameraTargetDescriptor.height;
                int halfW = Mathf.Max(16, fullW / 2);
                int halfH = Mathf.Max(16, fullH / 2);

                GraphicsFormat fmt = SystemInfo.IsFormatSupported(GraphicsFormat.R16G16B16A16_SFloat, GraphicsFormatUsage.LoadStore | GraphicsFormatUsage.Sample)
                    ? GraphicsFormat.R16G16B16A16_SFloat
                    : GraphicsFormat.R8G8B8A8_UNorm;

                if (!SystemInfo.IsFormatSupported(fmt, GraphicsFormatUsage.LoadStore | GraphicsFormatUsage.Sample))
                {
                    return;
                }

                var desc = new RenderTextureDescriptor(halfW, halfH, fmt, 0)
                {
                    msaaSamples = 1,
                    useMipMap = false,
                    autoGenerateMips = false,
                    enableRandomWrite = true
                };

                bool resized = (halfW != _lastHalfW || halfH != _lastHalfH);
                RenderingUtils.ReAllocateHandleIfNeeded(ref _historyA, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "_MiyukiSsgiHistoryA");
                RenderingUtils.ReAllocateHandleIfNeeded(ref _historyB, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "_MiyukiSsgiHistoryB");
                if (resized)
                {
                    _lastHalfW = halfW;
                    _lastHalfH = halfH;
                    _historyInitialized = false;
                }

                bool pingPong = (_frameCounter & 1) == 0;
                RTHandle readHistory = pingPong ? _historyA : _historyB;
                RTHandle writeHistory = pingPong ? _historyB : _historyA;
                TextureHandle historyIn = renderGraph.ImportTexture(readHistory);
                TextureHandle filteredOut = renderGraph.ImportTexture(writeHistory);
                TextureHandle rawOut = UniversalRenderer.CreateRenderGraphTexture(renderGraph, desc, "_MiyukiSsgiRawTmp", false, FilterMode.Bilinear);

                float near = Mathf.Max(0.001f, cam.nearClipPlane);
                float far = Mathf.Max(near + 0.01f, cam.farClipPlane);
                float zc0 = 1f - far / near;
                float zc1 = far / near;
                Vector4 zParams = SystemInfo.usesReversedZBuffer
                    ? new Vector4(-zc0, zc0 + zc1, -zc0 / far, (zc0 + zc1) / far)
                    : new Vector4(zc0, zc1, zc0 / far, zc1 / far);

                Vector4 halfTexel = new Vector4(1f / halfW, 1f / halfH, halfW, halfH);
                float temporalAlpha = _historyInitialized ? 0.20f : 1.0f;
                Vector4 ssgiParams = new Vector4(RuntimeRayCount, 0.075f, temporalAlpha, (_frameCounter % 64) * 1f);

                int rayKernel = compute.FindKernel(KernelRaymarchName);
                int bilatKernel = compute.FindKernel(KernelBilateralName);
                TextureHandle srcColor = resourceData.cameraOpaqueTexture;

                using (IComputeRenderGraphBuilder builder = renderGraph.AddComputePass<RaymarchPassData>("MiyukiSsgiRaymarch", out var data, RaymarchSampler))
                {
                    data.Compute = compute;
                    data.Kernel = rayKernel;
                    data.SourceColor = srcColor;
                    data.SourceDepth = resourceData.cameraDepthTexture;
                    data.SourceNormals = resourceData.cameraNormalsTexture;
                    data.RawOut = rawOut;
                    data.HalfWidth = halfW;
                    data.HalfHeight = halfH;
                    data.HalfTexelSize = halfTexel;
                    data.ZBufferParams = zParams;
                    data.SsgiParams = ssgiParams;

                    builder.UseTexture(data.SourceColor, AccessFlags.Read);
                    builder.UseTexture(data.SourceDepth, AccessFlags.Read);
                    builder.UseTexture(data.SourceNormals, AccessFlags.Read);
                    builder.UseTexture(data.RawOut, AccessFlags.Write);
                    builder.AllowPassCulling(false);

                    builder.SetRenderFunc((RaymarchPassData d, ComputeGraphContext ctx) =>
                    {
                        ctx.cmd.SetComputeVectorParam(d.Compute, HalfTexelSizeId, d.HalfTexelSize);
                        ctx.cmd.SetComputeVectorParam(d.Compute, ZBufferParamsCopyId, d.ZBufferParams);
                        ctx.cmd.SetComputeVectorParam(d.Compute, SsgiParamsId, d.SsgiParams);
                        ctx.cmd.SetComputeTextureParam(d.Compute, d.Kernel, SourceColorTexId, d.SourceColor);
                        ctx.cmd.SetComputeTextureParam(d.Compute, d.Kernel, SourceDepthTexId, d.SourceDepth);
                        ctx.cmd.SetComputeTextureParam(d.Compute, d.Kernel, SourceNormalsTexId, d.SourceNormals);
                        ctx.cmd.SetComputeTextureParam(d.Compute, d.Kernel, SsgiRawOutId, d.RawOut);
                        ctx.cmd.DispatchCompute(d.Compute, d.Kernel, (d.HalfWidth + 7) / 8, (d.HalfHeight + 7) / 8, 1);
                    });
                }

                using (IComputeRenderGraphBuilder builder = renderGraph.AddComputePass<BilateralPassData>("MiyukiSsgiBilateralTemporal", out var data, BilateralSampler))
                {
                    data.Compute = compute;
                    data.Kernel = bilatKernel;
                    data.RawIn = rawOut;
                    data.HistoryIn = historyIn;
                    data.FilteredOut = filteredOut;
                    data.HalfWidth = halfW;
                    data.HalfHeight = halfH;
                    data.HalfTexelSize = halfTexel;
                    data.SsgiParams = ssgiParams;
                    data.PublishWeight = RuntimeSsgiWeight;

                    builder.UseTexture(data.RawIn, AccessFlags.Read);
                    builder.UseTexture(data.HistoryIn, AccessFlags.Read);
                    builder.UseTexture(data.FilteredOut, AccessFlags.Write);
                    builder.SetGlobalTextureAfterPass(data.FilteredOut, ShaderIdSsgiBounceTex);
                    builder.AllowGlobalStateModification(true);
                    builder.AllowPassCulling(false);

                    builder.SetRenderFunc((BilateralPassData d, ComputeGraphContext ctx) =>
                    {
                        ctx.cmd.SetComputeVectorParam(d.Compute, HalfTexelSizeId, d.HalfTexelSize);
                        ctx.cmd.SetComputeVectorParam(d.Compute, SsgiParamsId, d.SsgiParams);
                        ctx.cmd.SetComputeTextureParam(d.Compute, d.Kernel, SsgiRawInId, d.RawIn);
                        ctx.cmd.SetComputeTextureParam(d.Compute, d.Kernel, SsgiHistoryInId, d.HistoryIn);
                        ctx.cmd.SetComputeTextureParam(d.Compute, d.Kernel, SsgiFilteredOutId, d.FilteredOut);
                        ctx.cmd.DispatchCompute(d.Compute, d.Kernel, (d.HalfWidth + 7) / 8, (d.HalfHeight + 7) / 8, 1);
                        ctx.cmd.SetGlobalFloat(ShaderIdSsgiWeight, d.PublishWeight);
                    });
                }

                _historyInitialized = true;
                _frameCounter++;
            }
        }
    }
}

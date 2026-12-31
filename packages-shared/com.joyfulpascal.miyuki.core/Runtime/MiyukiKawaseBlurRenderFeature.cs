using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// URP 17 RenderGraph feature performing a 2-pass Dual-Kawase downsample/upsample pyramid
    /// (1/4 -> 1/8 -> 1/4) after transparents into global _MiyukiBlurredSceneTex so
    /// JoyfulPascal/FrostedGlassUI renders silky glass blur with zero 9-tap double-vision ghosting.
    /// </summary>
    public sealed class MiyukiKawaseBlurRenderFeature : ScriptableRendererFeature
    {
        private sealed class KawaseBlurPass : ScriptableRenderPass
        {
            private static readonly int OverlayActiveId = Shader.PropertyToID("_MiyukiOverlaySsaaActive");
            private static readonly int BlurredSceneTexId = Shader.PropertyToID("_MiyukiBlurredSceneTex");
            private static readonly int BlurredSceneAvailableId = Shader.PropertyToID("_MiyukiBlurredSceneTexAvailable");
            private static readonly int KawaseOffsetId = Shader.PropertyToID("_KawaseOffset");

            private Material _material;
            private RTHandle _blurredOutputHandle;

            private sealed class PublishPassData
            {
                internal TextureHandle blurredTex;
            }

            public KawaseBlurPass()
            {
                profilingSampler = new ProfilingSampler("MiyukiDualKawaseBlur");
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
                requiresIntermediateTexture = true;
            }

            public void EnsureMaterial()
            {
                if (_material != null) return;
                Shader shader = Shader.Find("JoyfulPascal/MiyukiKawaseBlur");
                if (shader != null)
                {
                    _material = CoreUtils.CreateEngineMaterial(shader);
                    _material.SetFloat(KawaseOffsetId, 1.35f);
                }
            }

            public void Dispose()
            {
                Shader.SetGlobalFloat(BlurredSceneAvailableId, 0f);
                Shader.SetGlobalTexture(BlurredSceneTexId, Texture2D.blackTexture);

                if (_blurredOutputHandle != null)
                {
                    _blurredOutputHandle.Release();
                    _blurredOutputHandle = null;
                }
                if (_material != null)
                {
                    CoreUtils.Destroy(_material);
                    _material = null;
                }
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                if (Shader.GetGlobalFloat(OverlayActiveId) >= 0.5f)
                {
                    Shader.SetGlobalFloat(BlurredSceneAvailableId, 0f);
                    return;
                }

                UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
                Camera cam = cameraData.camera;
                if (cam == null) return;
                if (cam.cameraType == CameraType.Reflection || cam.cameraType == CameraType.Preview) return;
                if (string.Equals(cam.name, "MiyukiUiOverlayCamera", StringComparison.Ordinal)) return;
                if (string.Equals(cam.name, "MiyukiOverlaySsaaCamera", StringComparison.Ordinal)) return;
                if (string.Equals(cam.name, "MiyukiStereoLeftEyeCamera", StringComparison.Ordinal)) return;
                if (string.Equals(cam.name, "MiyukiStereoRightEyeCamera", StringComparison.Ordinal)) return;

                EnsureMaterial();
                if (_material == null) return;

                UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
                if (resourceData.isActiveTargetBackBuffer) return;
                TextureHandle src = resourceData.activeColorTexture;
                if (!src.IsValid()) return;

                RenderTextureDescriptor baseDesc = cameraData.cameraTargetDescriptor;
                int fullW = Math.Max(64, baseDesc.width);
                int fullH = Math.Max(64, baseDesc.height);

                int qW = Math.Max(16, fullW / 4);
                int qH = Math.Max(16, fullH / 4);
                int eW = Math.Max(8, fullW / 8);
                int eH = Math.Max(8, fullH / 8);

                const GraphicsFormatUsage renderSample = GraphicsFormatUsage.Render | GraphicsFormatUsage.Sample;
                GraphicsFormat blurFmt = baseDesc.graphicsFormat;
                if (blurFmt == GraphicsFormat.None || !SystemInfo.IsFormatSupported(blurFmt, renderSample))
                {
                    blurFmt = QualitySettings.activeColorSpace == ColorSpace.Linear
                        ? GraphicsFormat.R8G8B8A8_SRGB
                        : GraphicsFormat.R8G8B8A8_UNorm;
                }

                var quarterDesc = new RenderTextureDescriptor(qW, qH)
                {
                    graphicsFormat = blurFmt,
                    depthBufferBits = 0,
                    msaaSamples = 1,
                    useMipMap = false,
                    autoGenerateMips = false
                };

                var eighthDesc = quarterDesc;
                eighthDesc.width = eW;
                eighthDesc.height = eH;

                RenderingUtils.ReAllocateHandleIfNeeded(
                    ref _blurredOutputHandle,
                    quarterDesc,
                    FilterMode.Bilinear,
                    TextureWrapMode.Clamp,
                    name: "_MiyukiBlurredSceneTex");

                TextureHandle quarterDown = UniversalRenderer.CreateRenderGraphTexture(
                    renderGraph, quarterDesc, "_MiyukiKawaseQuarter", clear: false, filterMode: FilterMode.Bilinear);
                TextureHandle eighthDown = UniversalRenderer.CreateRenderGraphTexture(
                    renderGraph, eighthDesc, "_MiyukiKawaseEighth", clear: false, filterMode: FilterMode.Bilinear);
                TextureHandle quarterUp = renderGraph.ImportTexture(_blurredOutputHandle);

                // Pass 1: Full -> 1/4 Downsample
                var down1 = new RenderGraphUtils.BlitMaterialParameters(src, quarterDown, _material, shaderPass: 0);
                renderGraph.AddBlitPass(down1, "MiyukiKawase_Down_1_4");

                // Pass 2: 1/4 -> 1/8 Downsample
                var down2 = new RenderGraphUtils.BlitMaterialParameters(quarterDown, eighthDown, _material, shaderPass: 0);
                renderGraph.AddBlitPass(down2, "MiyukiKawase_Down_1_8");

                // Pass 3: 1/8 -> 1/4 Dual-Kawase Upsample into persistent _MiyukiBlurredSceneTex
                var up1 = new RenderGraphUtils.BlitMaterialParameters(eighthDown, quarterUp, _material, shaderPass: 1);
                renderGraph.AddBlitPass(up1, "MiyukiKawase_Up_1_4");

                // Pass 4: Publish globals at GPU execution time strictly after Pass 3 completes
                using (var pubBuilder = renderGraph.AddUnsafePass<PublishPassData>("MiyukiKawase_PublishGlobals", out var pubData, profilingSampler))
                {
                    pubData.blurredTex = quarterUp;
                    pubBuilder.UseTexture(quarterUp, AccessFlags.Read);
                    pubBuilder.AllowGlobalStateModification(true);
                    pubBuilder.AllowPassCulling(false);
                    pubBuilder.SetRenderFunc(static (PublishPassData data, UnsafeGraphContext ctx) =>
                    {
                        ctx.cmd.SetGlobalTexture(BlurredSceneTexId, data.blurredTex);
                        ctx.cmd.SetGlobalFloat(BlurredSceneAvailableId, 1f);
                    });
                }
            }
        }

        private KawaseBlurPass _pass;

        public override void Create()
        {
            _pass = new KawaseBlurPass();
        }

        protected override void Dispose(bool disposing)
        {
            _pass?.Dispose();
            _pass = null;
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (_pass != null)
            {
                renderer.EnqueuePass(_pass);
            }
        }
    }
}

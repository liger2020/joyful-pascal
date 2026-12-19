using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// URP 17 RenderGraph feature that renders Miyuki's hair &amp; bangs ("MiyukiHairMask" pass)
    /// into an R16_UNorm linear-depth map (_MiyukiHairDepthTex) so AAAAnimeFace casts dynamic
    /// cool-peach bang shadows onto her forehead &amp; temples tracking live SpringBone wisps.
    /// </summary>
    public sealed class MiyukiHairShadowRenderFeature : ScriptableRendererFeature
    {
        private sealed class HairDepthPass : ScriptableRenderPass
        {
            private static readonly int HairDepthTexId = Shader.PropertyToID("_MiyukiHairDepthTex");
            private static readonly ShaderTagId HairMaskTagId = new ShaderTagId("MiyukiHairMask");

            private class PassData
            {
                internal RendererListHandle rendererList;
            }

            public HairDepthPass()
            {
                profilingSampler = new ProfilingSampler("MiyukiHairShadowDepth");
                renderPassEvent = RenderPassEvent.BeforeRenderingOpaques;
            }

            private static GraphicsFormat ResolveColorFormat()
            {
                const GraphicsFormatUsage usage = GraphicsFormatUsage.Render | GraphicsFormatUsage.Sample;
                if (SystemInfo.IsFormatSupported(GraphicsFormat.R16_UNorm, usage)) return GraphicsFormat.R16_UNorm;
                if (SystemInfo.IsFormatSupported(GraphicsFormat.R16_SFloat, usage)) return GraphicsFormat.R16_SFloat;
                if (SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, usage)) return GraphicsFormat.R32_SFloat;
                return GraphicsFormat.R8G8B8A8_UNorm;
            }

            private static GraphicsFormat ResolveDepthFormat(GraphicsFormat cameraFallback)
            {
                if (SystemInfo.IsFormatSupported(GraphicsFormat.D16_UNorm, GraphicsFormatUsage.Render)) return GraphicsFormat.D16_UNorm;
                if (SystemInfo.IsFormatSupported(GraphicsFormat.D24_UNorm_S8_UInt, GraphicsFormatUsage.Render)) return GraphicsFormat.D24_UNorm_S8_UInt;
                if (SystemInfo.IsFormatSupported(GraphicsFormat.D32_SFloat, GraphicsFormatUsage.Render)) return GraphicsFormat.D32_SFloat;
                return cameraFallback != GraphicsFormat.None ? cameraFallback : GraphicsFormat.D24_UNorm_S8_UInt;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
                if (cameraData.camera != null && cameraData.camera.cameraType == CameraType.Reflection)
                {
                    return;
                }

                UniversalRenderingData renderingData = frameData.Get<UniversalRenderingData>();
                UniversalLightData lightData = frameData.Get<UniversalLightData>();

                RenderTextureDescriptor colorDesc = cameraData.cameraTargetDescriptor;
                colorDesc.depthBufferBits = 0;
                colorDesc.msaaSamples = 1;
                colorDesc.graphicsFormat = ResolveColorFormat();
                colorDesc.width = Mathf.Max(1, colorDesc.width);
                colorDesc.height = Mathf.Max(1, colorDesc.height);

                RenderTextureDescriptor depthDesc = cameraData.cameraTargetDescriptor;
                depthDesc.msaaSamples = 1;
                depthDesc.graphicsFormat = GraphicsFormat.None;
                depthDesc.depthStencilFormat = ResolveDepthFormat(cameraData.cameraTargetDescriptor.depthStencilFormat);
                depthDesc.width = colorDesc.width;
                depthDesc.height = colorDesc.height;

                TextureHandle hairColor = UniversalRenderer.CreateRenderGraphTexture(renderGraph, colorDesc, "_MiyukiHairDepthTex", true);
                TextureHandle hairDepth = UniversalRenderer.CreateRenderGraphTexture(renderGraph, depthDesc, "_MiyukiHairDepthZ", true);

                using (var builder = renderGraph.AddRasterRenderPass<PassData>("MiyukiHairDepthPass", out var passData, profilingSampler))
                {
                    builder.SetRenderAttachment(hairColor, 0, AccessFlags.Write);
                    builder.SetRenderAttachmentDepth(hairDepth, AccessFlags.ReadWrite);

                    var drawingSettings = RenderingUtils.CreateDrawingSettings(
                        HairMaskTagId,
                        renderingData,
                        cameraData,
                        lightData,
                        cameraData.defaultOpaqueSortFlags);
                    var filteringSettings = new FilteringSettings(RenderQueueRange.opaque);
                    var rListParams = new RendererListParams(renderingData.cullResults, drawingSettings, filteringSettings);
                    passData.rendererList = renderGraph.CreateRendererList(rListParams);

                    builder.UseRendererList(passData.rendererList);
                    builder.SetGlobalTextureAfterPass(hairColor, HairDepthTexId);
                    builder.AllowPassCulling(false);

                    builder.SetRenderFunc(static (PassData data, RasterGraphContext ctx) =>
                    {
                        ctx.cmd.ClearRenderTarget(true, true, Color.white);
                        ctx.cmd.DrawRendererList(data.rendererList);
                    });
                }
            }
        }

        private HairDepthPass _pass;

        public override void Create()
        {
            _pass = new HairDepthPass();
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

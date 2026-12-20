using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// URP 17 RenderGraph feature that composites Miyuki's 920x1280 (2x SSAA) R16G16B16A16_SFloat MSAA 4x
    /// overlay render target onto the 460x640 transparent Overlay camera with matched URP ColorAdjustments
    /// + alpha-safe Neutral tonemapping and sRGB-accurate premultiplied downsample filtering before the uGUI Canvas renders.
    /// </summary>
    public sealed class MiyukiOverlaySsaaRenderFeature : ScriptableRendererFeature
    {
        private sealed class OverlayCompositePass : ScriptableRenderPass
        {
            private static readonly int OverlayActiveId = Shader.PropertyToID("_MiyukiOverlaySsaaActive");
            private static readonly int OverlayTexId = Shader.PropertyToID("_MiyukiOverlaySsaaTex");
            private static readonly int UseGlobalTexId = Shader.PropertyToID("_UseGlobalOverlaySsaaTex");
            private static readonly int PremulId = Shader.PropertyToID("_PremultiplyOutput");
            private static readonly int OverlayColorParamsId = Shader.PropertyToID("_OverlayColorParams");
            private static readonly int OverlaySplitShadowsId = Shader.PropertyToID("_OverlaySplitShadows");
            private static readonly int OverlaySplitHighlightsId = Shader.PropertyToID("_OverlaySplitHighlights");

            private Material _material;

            private class PassData
            {
                internal Material material;
            }

            public OverlayCompositePass()
            {
                profilingSampler = new ProfilingSampler("MiyukiOverlaySsaaComposite");
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
            }

            public void EnsureMaterial()
            {
                if (_material != null) return;
                Shader shader = Shader.Find("JoyfulPascal/OverlaySsaaDownsample");
                if (shader != null)
                {
                    _material = CoreUtils.CreateEngineMaterial(shader);
                }
            }

            public void Dispose()
            {
                if (_material != null)
                {
                    CoreUtils.Destroy(_material);
                    _material = null;
                }
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                if (Shader.GetGlobalFloat(OverlayActiveId) < 0.5f) return;
                Texture tex = Shader.GetGlobalTexture(OverlayTexId);
                if (tex == null) return;

                UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
                if (cameraData.camera == null || cameraData.camera.cameraType == CameraType.Reflection) return;
                if (string.Equals(cameraData.camera.name, "MiyukiOverlaySsaaCamera", System.StringComparison.Ordinal)) return;
                if (string.Equals(cameraData.camera.name, "MiyukiUiOverlayCamera", System.StringComparison.Ordinal)) return;

                EnsureMaterial();
                if (_material == null) return;

                UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
                if (!resourceData.activeColorTexture.IsValid()) return;

                float postExp = 0f;
                float contrastScale = 1f;
                float saturationScale = 1f;
                float tonemapMode = 0f; // 0 = Neutral (default), 1 = ACES, -1 = None
                VolumeStack stack = VolumeManager.instance.stack;
                ColorAdjustments colorAdj = stack != null ? stack.GetComponent<ColorAdjustments>() : null;
                if (colorAdj != null && colorAdj.active)
                {
                    if (colorAdj.postExposure.overrideState) postExp = colorAdj.postExposure.value;
                    if (colorAdj.contrast.overrideState) contrastScale = 1f + colorAdj.contrast.value * 0.01f;
                    if (colorAdj.saturation.overrideState) saturationScale = 1f + colorAdj.saturation.value * 0.01f;
                }

                Tonemapping tonemapping = stack != null ? stack.GetComponent<Tonemapping>() : null;
                if (tonemapping != null && tonemapping.active && tonemapping.mode.overrideState)
                {
                    tonemapMode = tonemapping.mode.value switch
                    {
                        TonemappingMode.ACES => 1f,
                        TonemappingMode.None => -1f,
                        _ => 0f
                    };
                }

                Vector4 splitShadows = new Vector4(0.5f, 0.5f, 0.5f, 0f);
                Vector4 splitHighlights = new Vector4(0.5f, 0.5f, 0.5f, 0f);
                SplitToning splitToning = stack != null ? stack.GetComponent<SplitToning>() : null;
                if (splitToning != null && splitToning.active)
                {
                    Color sh = splitToning.shadows.overrideState ? splitToning.shadows.value : Color.grey;
                    Color hi = splitToning.highlights.overrideState ? splitToning.highlights.value : Color.grey;
                    float bal = splitToning.balance.overrideState ? splitToning.balance.value : 0f;
                    (splitShadows, splitHighlights) = ColorUtils.PrepareSplitToning(sh, hi, bal);
                }

                _material.SetFloat(UseGlobalTexId, 1f);
                _material.SetFloat(PremulId, 1f);
                _material.SetVector(OverlayColorParamsId, new Vector4(postExp, contrastScale, saturationScale, tonemapMode));
                _material.SetVector(OverlaySplitShadowsId, splitShadows);
                _material.SetVector(OverlaySplitHighlightsId, splitHighlights);

                using (var builder = renderGraph.AddRasterRenderPass<PassData>("MiyukiOverlaySsaaBlit", out var passData, profilingSampler))
                {
                    passData.material = _material;
                    builder.SetRenderAttachment(resourceData.activeColorTexture, 0, AccessFlags.Write);
                    builder.AllowPassCulling(false);

                    builder.SetRenderFunc(static (PassData data, RasterGraphContext ctx) =>
                    {
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, data.material, 0, MeshTopology.Triangles, 3);
                    });
                }
            }
        }

        private OverlayCompositePass _pass;

        public override void Create()
        {
            _pass = new OverlayCompositePass();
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

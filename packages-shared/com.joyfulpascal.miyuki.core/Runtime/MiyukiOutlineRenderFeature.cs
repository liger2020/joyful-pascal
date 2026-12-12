using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// URP 17 RenderFeature that executes MToonOutline passes for Miyuki's character shaders
    /// (supporting tangent-space smooth normals in COLOR_0 and anatomical width weights in COLOR_0.a).
    /// </summary>
    public sealed class MiyukiOutlineRenderFeature : ScriptableRendererFeature
    {
        public static bool SuppressOutlines { get; set; }

        private RenderObjectsPass _opaquePass;
        private RenderObjectsPass _transparentPass;

        public override void Create()
        {
            var shaderTags = new[] { "MToonOutline" };
            var camSettings = new RenderObjects.CustomCameraSettings();
            _opaquePass = new RenderObjectsPass(
                "MiyukiOutlineOpaque",
                RenderPassEvent.AfterRenderingOpaques,
                shaderTags,
                RenderQueueType.Opaque,
                -1,
                camSettings);
            _transparentPass = new RenderObjectsPass(
                "MiyukiOutlineTransparent",
                RenderPassEvent.BeforeRenderingTransparents,
                shaderTags,
                RenderQueueType.Transparent,
                -1,
                camSettings);
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (SuppressOutlines) return;
            if (_opaquePass != null) renderer.EnqueuePass(_opaquePass);
            if (_transparentPass != null) renderer.EnqueuePass(_transparentPass);
        }
    }
}

#if UNITY_EDITOR
using JoyfulPascal.Miyuki.Core.Editor;
using UnityEditor;

namespace JoyfulPascal.Companion.Editor
{
    public static class Phase34RenderCapture
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        [MenuItem("Miyuki Studio/Capture 6-Frame Motion Filmstrips")]
        public static void CaptureMotionFilmstrips()
        {
            MiyukiRenderCaptureCore.CaptureMotionFilmstrips(
                ScenePath,
                "SampleScene.unity",
                "Studio motion filmstrip");
        }

        [MenuItem("Miyuki Studio/Capture 30fps Motion Preview Sequences")]
        public static void CaptureMotionPreviewSequences()
        {
            MiyukiRenderCaptureCore.CaptureMotionPreviewSequences(
                ScenePath,
                "SampleScene.unity",
                "Studio 8 motion preview sequences");
        }
    }
}
#endif

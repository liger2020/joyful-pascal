using System.Collections;
using JoyfulPascal.Companion;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public class Phase34StudioPlayModeTests
    {
        private const string SceneName = "SampleScene";

        [UnityTest]
        public IEnumerator StudioEnvironmentAndActivity_CrossFadeAndDispatchCleanly()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var env = Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var camDir = Object.FindAnyObjectByType<MiyukiCameraDirector>();
            var activity = Object.FindAnyObjectByType<MiyukiActivityController>();

            Assert.That(bridge, Is.Not.Null);
            Assert.That(env, Is.Not.Null);
            Assert.That(camDir, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            env.SetWorkPeriod(WorkPeriod.Morning, immediate: true);
            Color morningTop = env.CurrentEvaluatedState.skyTopColor;
            env.SetWorkPeriod(WorkPeriod.Night, immediate: false);
            for (int i = 0; i < 15; i++)
            {
                env.StepTransition(0.1f);
            }
            Assert.That(Vector4.Distance((Vector4)env.CurrentEvaluatedState.skyTopColor, (Vector4)morningTop), Is.GreaterThan(0.20f));

            bridge.DispatchCommand("{\"method\":\"setActivity\",\"args\":{\"activity\":\"WorkingFocus\",\"syncCamera\":true}}");
            yield return null;
            Assert.That(activity.CurrentActivity, Is.EqualTo(MiyukiActivityState.WorkingFocus));
            Assert.That(camDir.CurrentView, Is.EqualTo(CameraViewAngle.ThreeQuarterWork));

            // StandUp_Wave_And_Sit must release Sit_Chair_Drape while standing
            activity.SetActivity(MiyukiActivityState.GreetingWave, syncCamera: true);
            for (int i = 0; i < 25; i++)
            {
                activity.StepActivityEffects(0.1f);
            }
            yield return null;
            Assert.That(camDir.CurrentView, Is.EqualTo(CameraViewAngle.Standing));
            SkinnedMeshRenderer uniformSmr = null;
            foreach (var smr in bridge.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name.IndexOf("Uniform", System.StringComparison.OrdinalIgnoreCase) >= 0) { uniformSmr = smr; break; }
            }
            Assert.That(uniformSmr, Is.Not.Null);
            int drapeIdx = uniformSmr.sharedMesh.GetBlendShapeIndex("Sit_Chair_Drape");
            Assert.That(drapeIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(uniformSmr.GetBlendShapeWeight(drapeIdx), Is.LessThan(15f));

            // AsmrHeadRest must emit periodic micro-blinks
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            SkinnedMeshRenderer faceSmr = null;
            foreach (var smr in bridge.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name.IndexOf("Face", System.StringComparison.OrdinalIgnoreCase) >= 0) { faceSmr = smr; break; }
            }
            Assert.That(faceSmr, Is.Not.Null);
            int blinkIdx = faceSmr.sharedMesh.GetBlendShapeIndex("Face.M_F00_000_00_Fcl_EYE_Close");
            float peakBlink = 0f;
            for (int i = 0; i < 40; i++)
            {
                activity.StepActivityEffects(0.1f);
                yield return null;
                peakBlink = Mathf.Max(peakBlink, faceSmr.GetBlendShapeWeight(blinkIdx));
            }
            Assert.That(peakBlink, Is.GreaterThan(20f));

            // Studio parity: verify SetDesktopOverlayMode(true) spins up 920x1280 2x SSAA HDR MSAA 4x overlay target
            bridge.SetDesktopOverlayMode(true);
            yield return null;
            Camera.main.Render();
            Assert.That(bridge.IsOverlayMode, Is.True);
            Assert.That(bridge.OverlaySsaaCamera, Is.Not.Null);
            Assert.That(bridge.OverlaySsaaRenderTexture, Is.Not.Null);
            Assert.That(bridge.OverlaySsaaRenderTexture.width, Is.EqualTo(920));
            Assert.That(bridge.OverlaySsaaRenderTexture.height, Is.EqualTo(1280));
            Assert.That(bridge.OverlaySsaaRenderTexture.antiAliasing, Is.EqualTo(4));
            Assert.That(bridge.OverlaySsaaRenderTexture.graphicsFormat, Is.EqualTo(UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat));
            bridge.SetDesktopOverlayMode(false);
            yield return null;
        }
    }
}

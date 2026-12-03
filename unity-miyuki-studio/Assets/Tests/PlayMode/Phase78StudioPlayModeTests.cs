using System.Collections;
using JoyfulPascal.Companion;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public class Phase78StudioPlayModeTests
    {
        private const string SceneName = "SampleScene";

        [UnityTest]
        public IEnumerator StudioProject_ExecutesDualKawaseBlur_ModalCameraShift_AndSnowflakeKeepsake_InPlayMode()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            Camera mainCam = Camera.main;
            var camDir = Object.FindAnyObjectByType<MiyukiCameraDirector>();
            var backdrop = Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(mainCam, Is.Not.Null);
            Assert.That(camDir, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);

            // Render at 1280x720 to execute MiyukiKawaseBlurRenderFeature on Studio's URP pipeline
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            RenderTexture prev = mainCam.targetTexture;
            try
            {
                mainCam.targetTexture = rt;
                mainCam.Render();
            }
            finally
            {
                mainCam.targetTexture = prev;
                rt.Release();
                Object.Destroy(rt);
            }

            Assert.That(Shader.GetGlobalFloat("_MiyukiBlurredSceneTexAvailable"), Is.EqualTo(1f).Within(0.01f));
            Texture blurred = Shader.GetGlobalTexture("_MiyukiBlurredSceneTex");
            Assert.That(blurred, Is.Not.Null);
            Assert.That(blurred.width, Is.EqualTo(320));
            Assert.That(blurred.height, Is.EqualTo(180));

            // Modal horizontal camera shift (+0.16m screen-space X)
            float baseCamX = mainCam.transform.position.x;
            camDir.SetScreenHorizontalOffset(MiyukiCameraDirector.DefaultModalHorizontalOffsetMeters, immediate: true);
            Assert.That(mainCam.transform.position.x, Is.LessThan(baseCamX - 0.10f));
            camDir.SetScreenHorizontalOffset(0f, immediate: true);
            Assert.That(mainCam.transform.position.x, Is.EqualTo(baseCamX).Within(0.01f));

            // Snowflake keepsake activation in PlayMode
            backdrop.SetSnowflakeKeepsakeUnlocked(true);
            yield return null;
            Assert.That(backdrop.IsSnowflakeKeepsakeUnlocked, Is.True);
            Assert.That(backdrop.SnowflakeKeepsakeRoot, Is.Not.Null);
            Assert.That(backdrop.SnowflakeKeepsakeRoot.activeInHierarchy, Is.True);
            backdrop.SetSnowflakeKeepsakeUnlocked(false);
        }
    }
}

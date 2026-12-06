using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class DesktopBridgeContractV2Tests
    {
        private const string ScenePath = "Assets/Scenes/DesktopCompanion.unity";

        [SetUp]
        public void OpenScene()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        [Test]
        public void BridgeContractV2_AllMethods_HandleValidInvalidNanAndInjectionInputsSafely()
        {
            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);

            Assert.DoesNotThrow(() =>
            {
                bridge.SetExpression("happy");
                Assert.That(bridge.CurrentEmotion, Is.EqualTo("happy"));
                bridge.SetExpression("\"; alert(1); //");
                Assert.That(bridge.CurrentEmotion, Is.EqualTo("neutral"));

                bridge.SetGesture("Wave", 2.0f);
                Assert.That(bridge.CurrentGesture, Is.EqualTo("Wave"));
                bridge.SetGesture("<script>evil()</script>", float.NaN);
                Assert.That(bridge.CurrentGesture, Is.EqualTo("Idle"));

                bridge.SetViseme("aa", 0.9f);
                bridge.SetViseme("<svg>", float.PositiveInfinity);
                bridge.SetViseme(null, float.NaN);

                bridge.SetSpeaking(true);
                Assert.That(bridge.IsSpeaking, Is.True);
                bridge.SetSpeaking("false");
                Assert.That(bridge.IsSpeaking, Is.False);

                bridge.SetBodyProportions(1.1f, 0.7f, 1.2f, 0.9f);
                bridge.SetBodyProportions(float.NaN, float.PositiveInfinity, float.NegativeInfinity, 99f);
                bridge.SetBodyProportionsJson("{\"bust\":0.5,\"waist\":0.2,\"hip\":0.4,\"thigh\":0.3}");
                bridge.SetBodyProportionsJson("{not-json");

                bridge.SetCameraPreset("FrontSeated");
                bridge.SetCameraView("upper");
                bridge.SetCameraPreset("\"); evil(); //");
                Assert.That(bridge.CurrentCameraPreset, Is.EqualTo("upper"));

                bridge.SetEnvironmentPreset("Sunset Warmth");
                Assert.That(bridge.CurrentEnvironmentPreset, Is.EqualTo("Sunset Warmth"));
                bridge.SetEnvironmentPreset("'; drop table;");
                Assert.That(bridge.CurrentEnvironmentPreset, Is.EqualTo("Studio Dark"));

                bridge.SetLookAtTarget(0.5f, -0.3f, true);
                bridge.SetLookAtTarget(float.NaN, float.PositiveInfinity, false);
                bridge.SetLookAtTargetJson("{\"normX\":0.2,\"normY\":-0.1,\"active\":true}");
                bridge.SetLookAtTargetJson("bad-json");

                bridge.SetArPassthrough(true);
                bridge.SetArPassthrough("false");

                bridge.SetLiveliness("expressive");
                Assert.That(bridge.CurrentLiveliness, Is.EqualTo("expressive"));
                bridge.SetLiveliness("bogus");
                Assert.That(bridge.CurrentLiveliness, Is.EqualTo("natural"));

                bridge.SetListening(true, 0.8f);
                Assert.That(bridge.IsListening, Is.True);
                Assert.That(bridge.ListeningIntensity, Is.EqualTo(0.8f).Within(1e-4f));
                bridge.SetListening(true, float.NaN);
                Assert.That(bridge.IsListening, Is.True);
                Assert.That(bridge.ListeningIntensity, Is.EqualTo(0.5f).Within(1e-4f));
                bridge.SetListening(false, 0.8f);
                Assert.That(bridge.IsListening, Is.False);
                Assert.That(bridge.ListeningIntensity, Is.EqualTo(0f).Within(1e-4f));

                bridge.SetThinking(true);
                Assert.That(bridge.IsThinking, Is.True);
                bridge.SetThinking(false);
                Assert.That(bridge.IsThinking, Is.False);

                bridge.SetWorkPeriod("Sunset", immediate: true);
                Assert.That(bridge.CurrentWorkPeriod, Is.EqualTo("Sunset"));
                bridge.SetWorkPeriod("bogus'); //", immediate: true);
                Assert.That(bridge.CurrentWorkPeriod, Is.EqualTo("Auto"));

                bridge.SetWeatherPreset("LightRain", immediate: true);
                Assert.That(bridge.CurrentWeatherPreset, Is.EqualTo("Light Rain"));
                bridge.SetWeatherPreset("<img src=x>", immediate: true);
                Assert.That(bridge.CurrentWeatherPreset, Is.EqualTo("Clear"));

                bridge.SetActivity("WorkingFocus");
                Assert.That(bridge.ActivityController.CurrentActivity, Is.EqualTo(MiyukiActivityState.WorkingFocus));
                bridge.SetActivity("malicious'); //");
                Assert.That(bridge.ActivityController.CurrentActivity, Is.EqualTo(MiyukiActivityState.SeatedIdle));

                bridge.DispatchCommand("{\"method\":\"setWorkPeriod\",\"args\":{\"period\":\"Morning\"}}");
                Assert.That(bridge.CurrentWorkPeriod, Is.EqualTo("Morning"));
                bridge.DispatchCommand("{\"method\":\"setWeatherPreset\",\"args\":{\"preset\":\"CherryBlossoms\"}}");
                Assert.That(bridge.CurrentWeatherPreset, Is.EqualTo("Cherry Blossoms"));
                bridge.DispatchCommand("{\"method\":\"setActivity\",\"args\":{\"activity\":\"SippingTea\"}}");
                Assert.That(bridge.ActivityController.CurrentActivity, Is.EqualTo(MiyukiActivityState.SippingTea));
                bridge.DispatchCommand("{\"method\":\"unknownMethod\",\"args\":{}}");
                bridge.DispatchCommand("not-valid-json");
            });
        }
    }
}

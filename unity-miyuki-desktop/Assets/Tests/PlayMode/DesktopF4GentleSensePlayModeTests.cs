using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    [TestFixture]
    public sealed class DesktopF4GentleSensePlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiF4Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiSh3ProbeGridController.ClearGlobalUniforms();
            MiyukiLumenMirrorRenderFeature.DisableRuntime();
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator F4_GentleSense_OptInInspector_MoodWeatherFeed_PurgeRam_AndRenders()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(app.Modules.Count, Is.EqualTo(15));
            Assert.That(app.GentleSenseService, Is.Not.Null);
            Assert.That(app.GentleSenseService.MasterOptIn, Is.False, "F4 must default to opt-in OFF.");
            Assert.That(app.GentleSenseService.TryGetRelaxationIndex01(), Is.EqualTo(-1f));

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_f4"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.SetCameraPreset("upper");
            bridge.SetExpression("relaxed");

            // 1. Open Settings -> Voice & Desktop tab, opt in, ingest synthetic RAM-only monotone vocal PCM & erratic cadence
            app.CompanionUi.OpenSettingsDrawer(tabIndex: 2);
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 3; i++) yield return null;

            GentleSenseUiView ui = app.CompanionUi.View?.VisualLabView?.GentleSenseView;
            Assert.That(ui, Is.Not.Null);
            Assert.That(ui.CardRoot, Is.Not.Null);

            ui.MasterOptInToggle.isOn = true;
            yield return null;
            Assert.That(app.GentleSenseService.MasterOptIn, Is.True);

            var monotone = new float[4096];
            for (int i = 0; i < monotone.Length; i++) monotone[i] = 0.04f * Mathf.Sin(2f * Mathf.PI * 180f * i / 16000f);
            double nowEpoch = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
            // Ingest 3 separate monotone utterances (avoiding single-word false positives) + erratic cadence bursts
            app.GentleSenseService.IngestVocalUtterancePcm(monotone, 16000, epochSecOverride: nowEpoch - 16.0);
            app.GentleSenseService.IngestVocalUtterancePcm(monotone, 16000, epochSecOverride: nowEpoch - 13.0);
            app.GentleSenseService.IngestVocalUtterancePcm(monotone, 16000, epochSecOverride: nowEpoch - 10.0);
            double[] erratic = { -10.0, -9.86, -7.0, -6.86, -3.5, -3.35, -0.4, -0.25 };
            for (int i = 0; i < erratic.Length; i++) app.GentleSenseService.RecordInteractionTimestamp(nowEpoch + erratic[i]);

            GentleSenseEvaluation eval = app.GentleSenseService.EvaluateNow(
                allowNudgeEmit: false,
                localHourOverride: 1,
                continuousSessionMinutesOverride: 95f,
                nowEpochSecOverride: nowEpoch);
            Assert.That(eval.Tier, Is.EqualTo(GentleSenseTier.RestRecommended));
            Assert.That(eval.ShouldSuggestGentleBreak, Is.True, "Break nudge must be active before cooldown/ASMR.");
            Assert.That(eval.SuggestedGentleNudge, Is.Not.Empty, "Suggested gentle nudge text must be populated.");
            Assert.That(app.GentleSenseService.IsAvailable, Is.True);
            Assert.That(app.GentleSenseService.TryGetRelaxationIndex01(), Is.InRange(0f, 0.35f));
            Assert.That(bridge.EnvironmentDirector.IsGentleWarmthActive, Is.True, "Cel-safe desk warmth tint must be applied.");
            Color warmthTint = bridge.EnvironmentDirector.GentleWarmthTint;
            Assert.That(warmthTint.r, Is.InRange(1.01f, 1.18f));
            Assert.That(warmthTint.b, Is.InRange(0.82f, 0.99f));

            // Expand glass-box "Why did you notice?" inspector and align its bottom cleanly inside the viewport
            ui.WhyToggleButton.onClick.Invoke();
            ScrollRect settingsScroll = app.CompanionUi.View.SettingsDrawerRoot.GetComponentInChildren<ScrollRect>(includeInactive: true);
            if (settingsScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(settingsScroll.content);
                Canvas.ForceUpdateCanvases();
                RectTransform content = settingsScroll.content;
                RectTransform vp = settingsScroll.viewport != null ? settingsScroll.viewport : (RectTransform)settingsScroll.transform;
                RectTransform cardRt = ui.CardRoot.GetComponent<RectTransform>();
                float overflow = content != null && vp != null ? (content.rect.height - vp.rect.height) : 0f;
                if (overflow > 1f && cardRt != null)
                {
                    Bounds cardBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(content, cardRt);
                    float cardBottomFromTop = content.rect.yMax - cardBounds.min.y;
                    float desiredFromTop = Mathf.Clamp(cardBottomFromTop - vp.rect.height + 10f, 0f, overflow);
                    settingsScroll.verticalNormalizedPosition = 1f - (desiredFromTop / overflow);
                }
            }
            for (int i = 0; i < 4; i++) yield return null;
            Assert.That(ui.WhyInspectorRoot.activeSelf, Is.True);
            Assert.That(ui.WhySummaryText.text, Does.Contain("vocal flatness"));
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "f4_gentle_sense_inspector.png"));

            // 2. Exercise real C14 MoodWeatherService signal consumption from F4 + warm gentle nudge bubble
            app.CompanionUi.CloseAllDrawers();
            app.CompanionUi.ResetPointerIdle();
            app.MoodWeatherService.SetAutoEnabled(true, persist: false);
            app.MoodWeatherService.StepEvaluation(20f, nowEpoch + 320.0);
            app.MoodWeatherService.PreviewManualPreset(MoodAtmospherePreset.IndigoRainFocus, lockStage: false, persist: false);
            bridge.EnvironmentDirector.SimulateWeatherForPreview(1.4f);
            app.CompanionUi.ShowSpeechBubble(eval.SuggestedGentleNudge, "relaxed", "Nod", autoHide: false);
            for (int i = 0; i < 4; i++) yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "f4_warmth_mood_weather_response.png"));

            // 3. Option 1 Visible-Hands ASMR suppresses gentle break nudges (past cooldown), clears warmth, and gates audio tap
            app.CompanionUi.HideSpeechBubble();
            double postCooldownEpoch = nowEpoch + 3600.0;
            app.GentleSenseService.IngestVocalUtterancePcm(monotone, 16000, epochSecOverride: postCooldownEpoch - 16.0);
            app.GentleSenseService.IngestVocalUtterancePcm(monotone, 16000, epochSecOverride: postCooldownEpoch - 13.0);
            app.GentleSenseService.IngestVocalUtterancePcm(monotone, 16000, epochSecOverride: postCooldownEpoch - 10.0);
            for (int i = 0; i < erratic.Length; i++) app.GentleSenseService.RecordInteractionTimestamp(postCooldownEpoch + erratic[i]);
            GentleSenseEvaluation preAsmrEval = app.GentleSenseService.EvaluateNow(
                allowNudgeEmit: false,
                localHourOverride: 1,
                continuousSessionMinutesOverride: 95f,
                nowEpochSecOverride: postCooldownEpoch);
            Assert.That(preAsmrEval.ShouldSuggestGentleBreak, Is.True, "Nudge must be eligible right before entering ASMR.");

            bridge.SetActivity("DeskHeadRestAsmr", syncCamera: false);
            yield return null;
            GentleSenseEvaluation asmrEval = app.GentleSenseService.EvaluateNow(
                allowNudgeEmit: false,
                localHourOverride: 1,
                continuousSessionMinutesOverride: 95f,
                nowEpochSecOverride: postCooldownEpoch);
            Assert.That(asmrEval.ShouldSuggestGentleBreak, Is.False, "ASMR must suppress break nudge even past cooldown.");
            Assert.That(bridge.EnvironmentDirector.IsGentleWarmthActive, Is.False);
            Assert.That(app.GentleSenseService.IngestVocalUtterancePcm(monotone, 16000), Is.EqualTo(0));

            // 4. Purge RAM button immediately clears transient feature ring buffers
            ui.PurgeRamButton.onClick.Invoke();
            yield return null;
            Assert.That(app.GentleSenseService.RamVocalSampleCount, Is.EqualTo(0));
            Assert.That(app.GentleSenseService.RamCadenceTimestampCount, Is.EqualTo(0));
            Assert.That(app.GentleSenseService.TryGetRelaxationIndex01(), Is.EqualTo(-1f));
        }

        private static IEnumerator CaptureAndSaveWithUi(Camera cam, int width, int height, string outPath)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();
            uiRt.Create();

            Camera uiCam = null;
            var baseData = cam.GetUniversalAdditionalCameraData();
            if (baseData != null && baseData.cameraStack != null)
            {
                for (int i = 0; i < baseData.cameraStack.Count; i++)
                {
                    if (baseData.cameraStack[i] != null && baseData.cameraStack[i].name == "MiyukiUiOverlayCamera")
                    {
                        uiCam = baseData.cameraStack[i];
                        break;
                    }
                }
            }

            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                if (uiCam != null && baseData != null) baseData.cameraStack.Remove(uiCam);
                cam.targetTexture = rt;
                if (MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled) cam.Render();
                cam.Render();
                RenderTexture.active = rt;
                var texScene = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                texScene.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texScene.Apply(false, false);

                if (uiCam != null)
                {
                    var uiData = uiCam.GetUniversalAdditionalCameraData();
                    RenderTexture prevUiTarget = uiCam.targetTexture;
                    CameraClearFlags prevUiClear = uiCam.clearFlags;
                    Color prevUiBg = uiCam.backgroundColor;
                    float prevUiFov = uiCam.fieldOfView;
                    CameraRenderType prevUiType = uiData != null ? uiData.renderType : CameraRenderType.Overlay;
                    bool prevUiPost = uiData != null && uiData.renderPostProcessing;
                    try
                    {
                        Shader.SetGlobalTexture("_CameraOpaqueTexture", rt);
                        if (uiData != null)
                        {
                            uiData.renderType = CameraRenderType.Base;
                            uiData.renderPostProcessing = false;
                        }
                        uiCam.fieldOfView = cam.fieldOfView;
                        uiCam.clearFlags = CameraClearFlags.SolidColor;
                        uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                        uiCam.targetTexture = uiRt;
                        Canvas.ForceUpdateCanvases();
                        uiCam.Render();
                        RenderTexture.active = uiRt;

                        var texUi = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                        texUi.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                        texUi.Apply(false, false);

                        Color[] sPx = texScene.GetPixels();
                        Color[] uPx = texUi.GetPixels();
                        for (int i = 0; i < sPx.Length; i++)
                        {
                            float uA = uPx[i].a;
                            if (uA <= 0.0005f) continue;
                            Color sLin = sPx[i].linear;
                            Color uLin = uPx[i].linear;
                            sPx[i] = new Color(uLin.r + sLin.r * (1f - uA), uLin.g + sLin.g * (1f - uA), uLin.b + sLin.b * (1f - uA), 1f).gamma;
                        }
                        texScene.SetPixels(sPx);
                        texScene.Apply(false, false);
                        UnityEngine.Object.Destroy(texUi);
                    }
                    finally
                    {
                        uiCam.targetTexture = prevUiTarget;
                        uiCam.clearFlags = prevUiClear;
                        uiCam.backgroundColor = prevUiBg;
                        uiCam.fieldOfView = prevUiFov;
                        if (uiData != null)
                        {
                            uiData.renderType = prevUiType;
                            uiData.renderPostProcessing = prevUiPost;
                        }
                        if (baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
                        {
                            baseData.cameraStack.Add(uiCam);
                        }
                    }
                }

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True);
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                rt.Release();
                uiRt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(uiRt);
            }
        }
    }
}

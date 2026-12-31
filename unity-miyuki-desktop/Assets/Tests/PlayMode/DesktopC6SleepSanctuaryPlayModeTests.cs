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
    public sealed class DesktopC6SleepSanctuaryPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC6Play_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator C6_SleepSanctuary_Option1Asmr_BreathEntrainment_ExponentialFade_AndRenders()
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
            Assert.That(app.SleepSanctuaryService, Is.Not.Null);
            Assert.That(app.SleepSanctuaryService.IsActive, Is.False);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_c6"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.SetExpression("relaxed");

            // 1. Open Playlist modal, expand C6 Sleep Sanctuary card, and start Coherent 5.5 BPM sanctuary
            app.CompanionUi.OpenPlaylistModal();
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 3; i++) yield return null;

            SleepSanctuaryUiView ui = app.CompanionUi.View?.VisualLabView?.SleepSanctuaryView;
            Assert.That(ui, Is.Not.Null);
            Assert.That(ui.CardRoot, Is.Not.Null);
            Assert.That(ui.BodyRoot, Is.Not.Null);
            ui.ToggleBodyButton.onClick.Invoke();
            Assert.That(ui.BodyRoot.activeSelf, Is.True);

            ui.StartStopButton.onClick.Invoke();
            for (int i = 0; i < 8; i++)
            {
                app.SleepSanctuaryService.Tick(0.25f);
                app.SoundscapeMixer.Tick(0.25f);
            }
            for (int i = 0; i < 6; i++) yield return null;

            // Verify Option 1 Visible-Hands ASMR invariants + breath entrainment + binaural + warmth + soundscape
            Assert.That(app.SleepSanctuaryService.IsActive, Is.True);
            Assert.That(bridge.IsAsmrHeadRestActive, Is.True, "C6 Sleep Sanctuary must activate Option 1 AsmrHeadRest.");
            Assert.That(bridge.ActivityController.CurrentActivity, Is.EqualTo(MiyukiActivityState.AsmrHeadRest));
            Assert.That(app.VoiceManager.IsSpatialAsmrMode, Is.True);
            Assert.That(app.VoiceManager.BinauralFilter, Is.Not.Null);
            Assert.That(app.VoiceManager.BinauralFilter.BreathRateHz, Is.InRange(0.052f, 0.16f));
            Assert.That(bridge.ActiveSleepBreathRateHz, Is.InRange(0.052f, 0.16f));
            Assert.That(bridge.EnvironmentDirector.IsGentleWarmthActive, Is.True);
            Color nightWarmth = bridge.EnvironmentDirector.GentleWarmthTint;
            Assert.That(nightWarmth.r, Is.InRange(0.82f, 1.18f));
            Assert.That(nightWarmth.g, Is.InRange(0.82f, 1.18f));
            Assert.That(nightWarmth.b, Is.InRange(0.82f, 1.18f));
            Assert.That(app.SoundscapeMixer.IsSleepSanctuaryAudioActive, Is.True);
            Assert.That(app.SoundscapeMixer.CurrentSleepPinkBed01, Is.GreaterThan(0.15f));

            // Render #1: Expanded C6 Sleep Sanctuary controls inside Playlist modal
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(app.CompanionUi.View.PlaylistModalRect);
            for (int i = 0; i < 4; i++) yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c6_sleep_sanctuary_controls.png"));

            // Render #2: Close drawer so Cinema HUD yields & Option 1 Visible-Hands ASMR Sleep Sanctuary shines unobstructed
            app.CompanionUi.CloseAllDrawers();
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 12; i++) yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c6_asmr_sleep_sanctuary_active.png"));

            // 3. Trigger Fade Now -> advance smoothly into SilentSleep (true 0.0 audio, zero jarring chime)
            app.SleepSanctuaryService.TriggerFadeNow();
            for (int i = 0; i < 90; i++)
            {
                app.SleepSanctuaryService.Tick(5f);
                app.SoundscapeMixer.Tick(0.25f);
            }
            yield return null;
            Assert.That(app.SleepSanctuaryService.LastEvaluation.Stage, Is.EqualTo(SleepSanctuaryStage.SilentSleep));
            Assert.That(app.SleepSanctuaryService.LastEvaluation.AudioFadeGain01, Is.EqualTo(0f));
            Assert.That(app.SoundscapeMixer.CurrentSleepFadeGain01, Is.LessThanOrEqualTo(0.01f));

            // 4. Stop Sanctuary cleanly restores default breathing, warmth, and soundscape
            app.SleepSanctuaryService.StopSanctuary(restorePreviousActivity: true);
            for (int i = 0; i < 16; i++) app.SoundscapeMixer.Tick(0.25f);
            yield return null;
            Assert.That(app.SleepSanctuaryService.IsActive, Is.False);
            Assert.That(bridge.ActiveSleepBreathRateHz, Is.EqualTo(0f));
            Assert.That(bridge.EnvironmentDirector.IsGentleWarmthActive, Is.False);
            Assert.That(app.SoundscapeMixer.IsSleepSanctuaryAudioActive, Is.False);
            Assert.That(app.VoiceManager.BinauralFilter.BreathRateHz, Is.EqualTo(MiyukiBinauralAsmrFilter.DefaultBreathRateHz).Within(1e-4f));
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
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                uiRt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(uiRt);
            }
        }
    }
}

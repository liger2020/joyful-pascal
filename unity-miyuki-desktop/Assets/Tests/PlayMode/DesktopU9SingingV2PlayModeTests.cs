using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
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
    public sealed class DesktopU9SingingV2PlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU9Play_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator U9_SingingV2_SequentialTrioHarmony_DuetCoach_VibratoCoupling_AndRenders()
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
            Assert.That(app.SingingService, Is.Not.Null);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_u9"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Afternoon", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.SetExpression("happy");

            // 1. Open Playlist modal, expand U9 SVS 2.0 & Squad Harmony sub-panel, select Trio 3 + 3rd + Idol + Duet Coach
            app.CompanionUi.OpenPlaylistModal();
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 3; i++) yield return null;

            SingingV2UiView ui = app.CompanionUi.View?.VisualLabView?.SingingV2View;
            Assert.That(ui, Is.Not.Null);
            Assert.That(ui.BodyRoot, Is.Not.Null);
            ui.ToggleBodyButton.onClick.Invoke();
            Assert.That(ui.BodyRoot.activeSelf, Is.True);

            ui.VoiceCountButtons[3].onClick.Invoke();
            ui.IntervalButtons[SingingHarmonyInterval.Third].onClick.Invoke();
            ui.TimbreButtons[SingingTimbrePreset.IdolBright].onClick.Invoke();
            ui.DuetCoachToggle.isOn = true;

            // Start Crystal Idol Chorus (async off-main-thread 3-voice stereo Squad Harmony)
            app.CompanionUi.View.Release30DView.SingingToggleButton.onClick.Invoke();

            float waitSec = 0f;
            while (!app.SingingService.IsSinging && waitSec < 5f)
            {
                app.SingingService.Tick(0.05f);
                waitSec += 0.05f;
                yield return null;
            }
            Assert.That(app.SingingService.IsSinging, Is.True, "3-voice Squad Harmony must activate cleanly on main thread.");
            Assert.That(app.SingingService.ActiveVocalClip, Is.Not.Null);
            Assert.That(app.SingingService.ActiveVocalClip.channels, Is.EqualTo(2));
            Assert.That(app.SingingService.SequentialVoicesRendered, Is.EqualTo(3));
            Assert.That(app.SoundscapeMixer.IsDucking, Is.False);

            // Feed synthetic C5 tone into RAM-only Duet Coach so live pitch/harmony badge populates
            var c5Tone = new float[640];
            for (int i = 0; i < c5Tone.Length; i++) c5Tone[i] = 0.28f * MathF.Sin(2f * MathF.PI * 523.2511f * i / 16000f);
            app.SingingService.IngestLiveDuetMicPcm(c5Tone, c5Tone.Length, 16000);
            Assert.That(app.SingingService.LastDuetFeedback.HasVoicedSignal, Is.True);

            for (int i = 0; i < 6; i++) yield return null;
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(app.CompanionUi.View.PlaylistModalRect);
            for (int i = 0; i < 4; i++) yield return null;

            // Render #1: Expanded U9 SVS 2.0 & Squad Harmony controls + Live Duet Coach readout in Playlist modal
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "u9_svs2_harmony_controls.png"));

            // 2. Close drawers & frame Miyuki closeup on high-note vibrato articulation (MIDI 81 -> brow & jaw lift)
            app.CompanionUi.CloseAllDrawers();
            app.CompanionUi.ResetPointerIdle();
            bridge.SetCameraPreset("FacePortrait");

            // Advance singing audio/clock to high-note MIDI 81 ("Sing" vowel @ 5.315s..5.73s) deterministically
            if (app.SingingService.VocalAudioSource != null && app.SingingService.ActiveVocalClip != null)
            {
                app.SingingService.VocalAudioSource.time = 5.34f;
            }
            app.SingingService.State.ElapsedSeconds = 5.34f;
            for (int i = 0; i < 4; i++)
            {
                if (app.SingingService.VocalAudioSource != null && app.SingingService.ActiveVocalClip != null)
                {
                    app.SingingService.VocalAudioSource.time = 5.34f + i * 0.02f;
                }
                app.SingingService.Tick(0.016f);
                yield return null;
            }

            SpeechArticulationFrame art = app.SingingService.LastCoupledArticulationFrame;
            Assert.That(art.JawOpen, Is.GreaterThan(0.08f));
            Assert.That(art.BrowInnerUp, Is.GreaterThan(0.15f), "High-note MIDI 81 singing must lift brows naturally.");

            // Render #2: Closeup showcasing SVS 2.0 ARKit-52 singing articulation & vibrato expression
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "u9_singing_vibrato_closeup.png"));

            // 3. Clean teardown
            app.SingingService.StopSinging();
            yield return null;
            Assert.That(app.SingingService.IsSinging, Is.False);
            Assert.That(app.SingingService.ActiveVocalClip, Is.Null);
            Assert.That(app.SingingService.LastDuetFeedback.HasVoicedSignal, Is.False);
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

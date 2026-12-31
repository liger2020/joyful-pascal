using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Creative;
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
    public sealed class DesktopC9BilingualTheaterPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC9Play_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator C9_BilingualTheater_HoloChalkSlowReplayAndLyricShadowing_RenderCleanly()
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
            Assert.That(app.BilingualTheaterService, Is.Not.Null);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_c9"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetWorkPeriod("Afternoon", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");

            // 1. Open WatchAlongAndRagModal directly on Tab 4 ("Theater") -> Shibuya Cafe EN-JA Roleplay + 3D Holo-Chalk!
            app.CompanionUi.OpenWatchAlongAndRagModal(tabIndex: 3);
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 3; i++) yield return null;

            WatchAlongRagModalView modal = app.CompanionUi.View?.WatchAlongRagView;
            Assert.That(modal, Is.Not.Null);
            Assert.That(modal.TabTheaterBody, Is.Not.Null);
            Assert.That(modal.TabTheaterBody.activeSelf, Is.True);
            Assert.That(modal.TheaterView, Is.Not.Null);

            // Switch to turn 2 (Matcha Latte), trigger Slow Replay (0.65x U8 exaggerated lip-sync), and evaluate a shadowing attempt
            app.BilingualTheaterService.OpenScenario("shibuya_cafe", lineIndex: 1);
            app.BilingualTheaterService.SetReplaySpeed(0.65f);
            app.BilingualTheaterService.PlayCurrentLine(slowReplay: true);

            // Apply exaggerated U8 open vowel articulation frame for clear visual verification of slow-replay articulation
            SpeechArticulationFrame baseOpen = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, 0.72f);
            float slowBoost = SpeechArticulationFrame.ComputeSlowReplayBoostForSpeed(0.65f, isAsmrActive: false);
            SpeechArticulationFrame boostedOpen = SpeechArticulationFrame.ApplySlowReplayBoost(in baseOpen, slowBoost, isAsmrActive: false);
            Assert.That(boostedOpen.JawOpen, Is.GreaterThan(baseOpen.JawOpen));
            bridge.SetSpeaking(true);
            bridge.SetSpeechArticulationTarget(in boostedOpen);

            BilingualShadowingScore score = app.BilingualTheaterService.SubmitShadowUtterance(
                monoPcm: null,
                sampleRate: 16000,
                transcript: "Atatakai matcha rate o onegaishimasu",
                observedDurationSec: 4.3f,
                playbackBleedRms01: 0.03f);
            Assert.That(score.OverallScore0100, Is.GreaterThanOrEqualTo(75));
            Assert.That(bridge.IsHoloChalkBoardVisible, Is.True, "3D Holo-Chalk Board must be visible with ASCII pitch ribbon.");

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(modal.Rect);
            for (int i = 0; i < 6; i++) yield return null;

            // Render #1: EN-JA Roleplay Theater + NotoSansJP Kanji/Furigana + 3D Holo-Chalk Pitch Ribbon + U8 Slow-Replay Lip-Sync
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c9_bilingual_theater_holochalk.png"));

            // 2. Switch to U9 Lyric Shadowing mode, export phrase to FSRS, and verify clean drawer layout
            modal.TheaterView.ModeLyricButton.onClick.Invoke();
            modal.TheaterView.ExportFsrsButton.onClick.Invoke();
            for (int i = 0; i < 5; i++) yield return null;

            Assert.That(app.BilingualTheaterService.ActiveScenario.Mode, Is.EqualTo(BilingualTheaterMode.LyricShadow));
            Assert.That(app.RagStudyService.GetExternalFsrsCardKeys("c9_").Count, Is.GreaterThanOrEqualTo(1));

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(modal.Rect);
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c9_lyric_shadowing_drawer.png"));

            // 3. Clean teardown clears Holo-Chalk Board
            bridge.SetSpeaking(false);
            bridge.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
            app.BilingualTheaterService.CloseTheater("PlayMode cleanup");
            yield return null;
            Assert.That(app.BilingualTheaterService.IsActive, Is.False);
            Assert.That(bridge.IsHoloChalkBoardVisible, Is.False);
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

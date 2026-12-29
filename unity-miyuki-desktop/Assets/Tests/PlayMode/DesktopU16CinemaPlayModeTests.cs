using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    [TestFixture]
    public sealed class DesktopU16CinemaPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU16Play_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator U16_TimelineEditor_MidSongCueCut_HdrPhotoBurst_LiveHdr10Encode_AndAsmrGuard()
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

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_u16"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.SetWorkPeriod("Noon", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetExpression("happy");
            yield return null;

            // 1. Open Creative Studio -> MV Timeline 2.0 editor UI & capture 1280x720 render
            CreativeStudioModalView cv = app.CompanionUi?.View?.CreativeStudioView;
            Assert.That(cv, Is.Not.Null);
            Assert.That(cv.CinemaView, Is.Not.Null);
            cv.PillButton.onClick.Invoke();
            yield return null;
            cv.TabMvButton.onClick.Invoke();
            yield return null;
            cv.CinemaView.MvModeTimelineButton.onClick.Invoke();
            yield return null;
            cv.CinemaView.ConvertPresetToTimelineButton.onClick.Invoke();
            yield return null;
            cv.CinemaView.ExportResToggleButton.onClick.Invoke();
            cv.CinemaView.ExportHdr10ToggleButton.onClick.Invoke();
            yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "u16_mv_timeline_editor_studio.png"));

            // 2. Build editable timeline with hard cut + mid-song Weather/Expression/Lighting cues, scrub past cut & render
            string origBackdrop = bridge.CurrentBackdropPreset;
            string origWeather = bridge.CurrentWeatherPreset;
            string origEmotion = bridge.CurrentEmotion;

            var customTl = MiyukiCinemaTimelineEvaluator.CreateDefaultTimeline(124f, 24f);
            customTl.cues.Add(new CinemaCueEvent { cueId = "u16_wx", beat = 8f, durationBeats = 0f, kind = CinemaCueKind.Weather, payload = "CherryBlossoms", floatValue = 0.9f });
            customTl.cues.Add(new CinemaCueEvent { cueId = "u16_lt", beat = 8f, durationBeats = 0f, kind = CinemaCueKind.Lighting, payload = "GoldenBalcony", floatValue = 1.0f });
            customTl.cues.Add(new CinemaCueEvent { cueId = "u16_em", beat = 16f, durationBeats = 4f, kind = CinemaCueKind.Expression, payload = "happy", floatValue = 1.0f });
            app.MusicVideoDirectorService.SetActiveTimeline(customTl, persist: true);
            app.MusicVideoDirectorService.StartDirector(startSoloDanceIfInactive: false);
            app.MusicVideoDirectorService.ScrubTimelineToBeat(16.0f);
            yield return null;
            yield return null;

            Assert.That(bridge.CurrentWeatherPreset, Is.EqualTo("Cherry Blossoms"));
            Assert.That(bridge.HasPhotoLightingOverride, Is.True);
            cv.CloseButton.onClick.Invoke();
            yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "u16_mid_song_cue_cut_studio.png"));

            // Backward scrub before beat 8 reverts Weather & Lighting cues cleanly
            app.MusicVideoDirectorService.ScrubTimelineToBeat(2.0f);
            yield return null;
            Assert.That(bridge.CurrentWeatherPreset, Is.EqualTo(origWeather), "Backward scrub before cue must restore weather.");
            Assert.That(bridge.HasPhotoLightingOverride, Is.False, "Backward scrub before cue must restore lighting.");

            // Stopping director restores stage state losslessly
            app.MusicVideoDirectorService.StopDirector();
            yield return null;
            Assert.That(bridge.HasPhotoLightingOverride, Is.False, "Lighting cue must restore cleanly on StopDirector.");
            Assert.That(bridge.CurrentWeatherPreset, Is.EqualTo(origWeather), "Weather cue must restore cleanly on StopDirector.");
            Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo(origBackdrop));
            Assert.That(bridge.CurrentEmotion, Is.EqualTo(origEmotion));

            // 3. Open Photo Studio -> HDR Burst sub-panel, capture real 3-EV Mertens HDR burst + 16-bit ZIP EXR via PhotoModeDiaryService
            Volume studioVol = UnityEngine.Object.FindAnyObjectByType<Volume>();
            ColorAdjustments ca = null;
            bool hasCa = studioVol != null && studioVol.profile != null && studioVol.profile.TryGet(out ca) && ca != null;
            bool prevCaActive = hasCa && ca.active;
            bool prevExpOverride = hasCa && ca.postExposure.overrideState;
            float prevExpVal = hasCa ? ca.postExposure.value : 0f;
            Tonemapping tm = null;
            bool hasTm = studioVol != null && studioVol.profile != null && studioVol.profile.TryGet(out tm) && tm != null;
            bool prevTmActive = hasTm && tm.active;

            string exrOut = Path.Combine(_tempDir, "u16_hdr_master.exr");
            var burstOpts = new PhotoBurstOptions
            {
                width = 640,
                height = 360,
                bracketCount = 3,
                evStep = 1.5f,
                exportExr16Bit = true,
                aspectPreset = PhotoAspectPreset.Ratio16x9,
                title = "U16 Live HDR Burst"
            };
            int entriesBefore = app.PhotoModeDiaryService.ListEntries().Count;
            var saveBurstTask = app.PhotoModeDiaryService.CaptureHdrBurstAndSaveAsync(burstOpts, exrOut);
            while (!saveBurstTask.IsCompleted) yield return null;
            Assert.That(saveBurstTask.Result, Is.Not.Null, "CaptureHdrBurstAndSaveAsync must persist DPAPI Photo Diary entry.");
            Assert.That(app.PhotoModeDiaryService.ListEntries().Count, Is.EqualTo(entriesBefore + 1));
            Assert.That(File.Exists(exrOut), Is.True, "16-bit ZIP EXR master must be written to disk.");
            byte[] exrBytes = File.ReadAllBytes(exrOut);
            Assert.That(exrBytes.Length, Is.GreaterThan(1000));
            // Verify OpenEXR magic header (0x76, 0x2F, 0x31, 0x01)
            Assert.That(exrBytes[0], Is.EqualTo(0x76));
            Assert.That(exrBytes[1], Is.EqualTo(0x2F));
            Assert.That(exrBytes[2], Is.EqualTo(0x31));
            Assert.That(exrBytes[3], Is.EqualTo(0x01));

            if (hasCa)
            {
                Assert.That(ca.active, Is.EqualTo(prevCaActive), "URP ColorAdjustments.active must be restored losslessly.");
                Assert.That(ca.postExposure.overrideState, Is.EqualTo(prevExpOverride));
                Assert.That(ca.postExposure.value, Is.EqualTo(prevExpVal).Within(1e-4f));
            }
            if (hasTm)
            {
                Assert.That(tm.active, Is.EqualTo(prevTmActive), "URP Tonemapping.active must be restored losslessly.");
            }

            // Show Photo tab -> HDR Burst sub-panel & capture 1280x720 UI QA render
            cv.PillButton.onClick.Invoke();
            yield return null;
            cv.TabPhotoButton.onClick.Invoke();
            yield return null;
            cv.CinemaView.PhotoSubHdrButton.onClick.Invoke();
            yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "u16_hdr_photo_burst_studio.png"));
            cv.CloseButton.onClick.Invoke();
            yield return null;

            // 4. Live PyAV 10-bit HDR10 AV1/HEVC encode probe from real ARGBHalf -> rgb48le GPU frames
            string liveHdrMp4 = Path.Combine(_tempDir, "u16_live_hdr10.mp4");
            var liveOpts = new MvExportOptions
            {
                width = 320,
                height = 180,
                fps = 60f,
                codec = MvCodecChoice.Auto,
                hdr10Pq = true,
                durationOverrideSec = 0.2f,
                useCustomTimeline = true
            };
            Task<MvExportProgress> exportTask = app.MusicVideoDirectorService.ExportMusicVideoWithOptionsAsync(liveHdrMp4, liveOpts);
            while (!exportTask.IsCompleted)
            {
                yield return null;
            }
            MvExportProgress expRes = exportTask.Result;
            Assert.That(expRes.Succeeded, Is.True, $"Live PyAV HDR10 export failed: {expRes.ErrorMessage}");
            Assert.That(File.Exists(liveHdrMp4), Is.True);
            Assert.That(new FileInfo(liveHdrMp4).Length, Is.GreaterThan(1000));

            // 5. Option 1 Visible-Hands ASMR hard lock suppresses BOTH mid-song timeline cues AND external camera override
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetActivity("DeskHeadRestAsmr", syncCamera: false);
            yield return null;
            app.MusicVideoDirectorService.ScrubTimelineToBeat(8.0f);
            yield return null;
            Assert.That(bridge.CurrentWeatherPreset, Is.EqualTo("Clear"), "Mid-song weather cues must not fire during Option 1 ASMR.");
            Assert.That(bridge.CameraDirector.HasExternalCameraOverride, Is.False, "Timeline scrub must not hijack Option 1 ASMR camera.");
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
                        if (uiData != null) { uiData.renderType = CameraRenderType.Base; uiData.renderPostProcessing = false; }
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
                        if (uiData != null) { uiData.renderType = prevUiType; uiData.renderPostProcessing = prevUiPost; }
                        if (baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam)) baseData.cameraStack.Add(uiCam);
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

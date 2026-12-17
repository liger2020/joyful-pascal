using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase18Release30DPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public WindowRect Rect { get; private set; } = new WindowRect(100, 100, 1280, 720);
            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }
            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => Rect;
            public void SetWindowRect(int x, int y, int width, int height) => Rect = new WindowRect(x, y, width, height);
            public Vector2Int GetCursorScreenPos() => Vector2Int.zero;
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) { cx = cy = cw = ch = 0; return false; }
            public bool IsFullscreenAppActive() => false;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1") };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
            public void ShowTrayIcon(string tooltip) { }
            public void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false) { }
            public void HideTrayIcon() { }
            public bool RegisterSummonHotkey() => true;
            public void UnregisterSummonHotkey() { }
            public bool RegisterPushToTalkHotkey() => true;
            public void UnregisterPushToTalkHotkey() { }
            public string OpenFileDialog(string title, string filter, string defaultExt) => null;
            public string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName) => null;
            public void ProcessNativeMessages() { }
            public void Dispose() { }
        }

        private sealed class FakeVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "FakeVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) => IsSpeaking = true;
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase18Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
            VoiceProsodyMapper.ClearCustomVoicePresets();
        }

        [TearDown]
        public void TearDown()
        {
            VoiceProsodyMapper.ClearCustomVoicePresets();
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator Release30D_GaussianSplatVcamModPacksSingingFullDuplex_VerifyGpuAndRenderShowcases()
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
            Assert.That(app.FullDuplexVoiceService, Is.Not.Null);
            Assert.That(app.SingingService, Is.Not.Null);
            Assert.That(app.VirtualCameraService, Is.Not.Null);
            Assert.That(app.CreatorModPackService, Is.Not.Null);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);
            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round30d"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            yield return null;

            DesktopUiView view = app.CompanionUi.View;
            Assert.That(view.Release30DView, Is.Not.Null);

            try
            {
                // -----------------------------------------------------------------
                // Showcase 1: 3D Gaussian Splatting Room + Clean Chroma/Alpha Capture
                // -----------------------------------------------------------------
                bridge.SetBackdropPreset("Gaussian Splat Room");
                bridge.SetCameraPreset("Standing");
                bridge.SetExpression("happy");
                bridge.SetSplatRoomExposure(1.15f);
                bridge.SetSplatRoomScale(1.05f);
                app.CompanionUi.OpenEnvironmentModal();
                app.CompanionUi.ResetPointerIdle();
                for (int i = 0; i < 6; i++) yield return null;

                Assert.That(bridge.BackdropController.GaussianSplatRoomRoot, Is.Not.Null);
                Assert.That(bridge.BackdropController.GaussianSplatRoomRoot.activeSelf, Is.True);
                Assert.That(bridge.BackdropController.ActiveGaussianSplatRenderer.HasGpuBuffers, Is.True);
                Assert.That(bridge.BackdropController.ActiveGaussianSplatRenderer.SplatCount, Is.GreaterThanOrEqualTo(1600));

                // Verify ChromaGreen & TransparentAlpha clean capture flatness on live GPU
                byte[] chromaRgb = bridge.CaptureCleanFrameBytes(128, 72, CleanCaptureBackgroundMode.ChromaGreen, encodePng: false);
                Assert.That(chromaRgb.Length, Is.EqualTo(128 * 72 * 3));
                Assert.That(chromaRgb[0], Is.LessThan(8));
                Assert.That(chromaRgb[1], Is.GreaterThan(245));
                Assert.That(chromaRgb[2], Is.LessThan(8));

                byte[] alphaRgba = bridge.CaptureCleanFrameBytes(128, 72, CleanCaptureBackgroundMode.TransparentAlpha, encodePng: false);
                Assert.That(alphaRgba.Length, Is.EqualTo(128 * 72 * 4));
                Assert.That(alphaRgba[3], Is.EqualTo(0), "TransparentAlpha background corner must remain alpha=0.");
                Assert.That(bridge.BackdropController.GaussianSplatRoomRoot.activeSelf, Is.True, "Splat room must restore after clean capture.");

                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "gaussian_splat_room_studio.png"));

                // -----------------------------------------------------------------
                // Showcase 2: OBS Virtual Camera Output + Creator Mod Packs (Tab 3)
                // -----------------------------------------------------------------
                string samplePackZip = Path.Combine(_tempDir, "crystal_voice_bundle.miyukipack");
                CreateShowcaseModPackZip(samplePackZip);
                Assert.That(app.CreatorModPackService.ImportPack(samplePackZip, out ModPackSummaryDto importedPack, out string packErr, autoApplySplatRoom: false), Is.True, packErr);
                Assert.That(importedPack.packId, Is.EqualTo("crystal_studio_pack"));
                Assert.That(importedPack.kind, Is.EqualTo("Bundle"), "Explicit Bundle kind in pack.json must be preserved.");
                Assert.That(VoiceProsodyMapper.GetAllEnglishPresets().Count, Is.EqualTo(6));
                Assert.That(VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, "evil_voice"), Is.EqualTo("miyuki_graceful"));
                Assert.That(VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, "miyuki_crystal_custom"), Is.EqualTo("miyuki_crystal_custom"));

                var vcamCfg = new VirtualCameraConfig
                {
                    Width = 320,
                    Height = 180,
                    TargetFps = 15,
                    BackgroundMode = CleanCaptureBackgroundMode.Studio,
                    EnableDeviceBridge = false
                };
                Assert.That(app.VirtualCameraService.Start(vcamCfg, probeDeviceBridge: true), Is.True);
                app.VirtualCameraService.CaptureAndPublishSingleFrame();

                // Verify live loopback HTTP endpoints respond cleanly
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) })
                {
                    HttpResponseMessage healthResp = http.GetAsync(app.VirtualCameraService.Status.HealthUrl).GetAwaiter().GetResult();
                    Assert.That(healthResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    HttpResponseMessage forbiddenResp = http.GetAsync($"http://127.0.0.1:{app.VirtualCameraService.Status.Port}/stream.mjpg").GetAwaiter().GetResult();
                    Assert.That(forbiddenResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                    HttpResponseMessage mjpgResp = http.GetAsync($"{app.VirtualCameraService.Status.MjpegStreamUrl}&once=1").GetAwaiter().GetResult();
                    Assert.That(mjpgResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                }

                app.CompanionUi.OpenCreativeStudioModal(3);
                app.CompanionUi.ResetPointerIdle();
                for (int i = 0; i < 6; i++) yield return null;
                Assert.That(view.Release30DView.TabBroadcastBody.activeSelf, Is.True);
                TMPro.TextMeshProUGUI tab3Text = view.Release30DView.TabBroadcastButton.GetComponentInChildren<TMPro.TextMeshProUGUI>();
                Assert.That(tab3Text != null ? tab3Text.text : string.Empty, Is.EqualTo("Broadcast & Packs"));
                Assert.That(view.Release30DView.VcamUrlInput.text, Does.Contain("/obs.html?token="));
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "virtual_cam_and_modpacks_studio.png"));

                app.VirtualCameraService.Stop();
                yield return null;

                // -----------------------------------------------------------------
                // Showcase 3: Singing / Karaoke Mode (Live Visemes + No Ducking)
                // -----------------------------------------------------------------
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetCameraPreset("Front Seated");
                bridge.SetExpression("happy");
                app.CompanionUi.OpenPlaylistModal();
                app.CompanionUi.ResetPointerIdle();
                Assert.That(app.SingingService.StartSinging(MiyukiSingingService.CrystalIdolChorusId, syncBackingTrack: true), Is.True);
                for (int i = 0; i < 8; i++) yield return null;

                Assert.That(app.SingingService.IsSinging, Is.True);
                Assert.That(bridge.IsSpeaking, Is.True);
                Assert.That(app.SoundscapeMixer.ActiveTrack, Is.Not.Null);
                Assert.That(app.SoundscapeMixer.ActiveTrack.Id, Is.EqualTo(MiyukiSoundscapeMixer.DanceIdolTrackId),
                    "Crystal Idol Chorus must sync and activate Crystal Idol Groove.");
                Assert.That(app.SoundscapeMixer.IsPlaying, Is.True, "Backing music must play during synced singing.");
                Assert.That(app.SoundscapeMixer.IsDucking, Is.False, "Singing must not duck backing music.");
                Assert.That(view.Release30DView.SingingToggleLabel.text, Is.EqualTo("Stop"));
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "singing_karaoke_mode_studio.png"));

                app.SingingService.StopSinging();
                bridge.SetExpression("relaxed");
                yield return null;

                // -----------------------------------------------------------------
                // Showcase 4: Full-Duplex Voice Settings + Option 1 ASMR Guard Check
                // -----------------------------------------------------------------
                app.FullDuplexVoiceService.ConfigureVad(0.025f, 3.5f, 650);
                app.FullDuplexVoiceService.SetBackChannelEnabled(true);
                app.CompanionUi.OpenSettingsDrawer(2);
                app.CompanionUi.ResetPointerIdle();
                yield return null;
                Canvas.ForceUpdateCanvases();
                UnityEngine.UI.ScrollRect settingsScroll = view.SettingsDrawerRoot != null
                    ? view.SettingsDrawerRoot.GetComponentInChildren<UnityEngine.UI.ScrollRect>(true)
                    : null;
                if (settingsScroll != null)
                {
                    settingsScroll.verticalNormalizedPosition = 0.72f;
                }
                for (int i = 0; i < 6; i++) yield return null;

                Assert.That(view.Release30DView.FullDuplexToggle, Is.Not.Null);
                Assert.That(view.Release30DView.FullDuplexBargeInValueText.text, Is.EqualTo("3.5x"));
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "full_duplex_voice_settings_studio.png"));

                // Verify Option 1 ASMR Head-Rest guard live in PlayMode
                app.CompanionUi.CloseAllDrawers();
                bridge.SetActivity("DeskHeadRestAsmr", syncCamera: true);
                yield return null;
                yield return null;
                Assert.That(app.FullDuplexVoiceService.IsSuppressedByAsmr, Is.True);
                Assert.That(app.SingingService.StartSinging(MiyukiSingingService.MoonlitLullabyId, syncBackingTrack: false), Is.False);
                Transform holoKb = FindDescendant(bridge.BackdropController != null ? bridge.BackdropController.transform : null, "HoloKeyboard");
                if (holoKb != null)
                {
                    Assert.That(holoKb.gameObject.activeSelf, Is.False, "HoloKeyboard must remain hidden during Option 1 ASMR.");
                }

                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                app.VirtualCameraService?.Stop();
                app.SingingService?.StopSinging();
                app.FullDuplexVoiceService?.Stop();
                app.CompanionUi.CloseAllDrawers();
                bridge.SetActivity("Idle", syncCamera: false);
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetWeatherPreset("Clear", immediate: true);
            }
        }

        private static Transform FindDescendant(Transform root, string targetName)
        {
            if (root == null) return null;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].name, targetName, StringComparison.Ordinal))
                {
                    return all[i];
                }
            }
            return null;
        }

        private static void CreateShowcaseModPackZip(string zipPath)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
            using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Create);

            string manifest =
                "{\"packId\":\"crystal_studio_pack\",\"name\":\"Crystal Voice & Loft\",\"author\":\"Miyuki Studio\",\"version\":\"1.0.0\"," +
                "\"kind\":\"Bundle\",\"voicePresetId\":\"miyuki_crystal_custom\",\"voicePresetDisplayName\":\"Crystal Soprano\",\"voiceLanguage\":\"en\"}";
            ZipArchiveEntry e = archive.CreateEntry("pack.json", System.IO.Compression.CompressionLevel.Fastest);
            using (Stream s = e.Open())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(manifest);
                s.Write(bytes, 0, bytes.Length);
            }
        }

        private static IEnumerator CaptureAndSave(Camera cam, int width, int height, string outPath)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();

            Transform uiTf = cam.transform.Find("MiyukiUiOverlayCamera");
            Camera uiCam = uiTf != null ? uiTf.GetComponent<Camera>() : null;
            UniversalAdditionalCameraData baseData = cam.GetUniversalAdditionalCameraData();
            bool renderUiOverlay = uiCam != null && uiCam.enabled && uiCam.gameObject.activeInHierarchy;

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            if (!renderUiOverlay)
            {
                try
                {
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply(false, false);
                    File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(tex));
                    UnityEngine.Object.Destroy(tex);
                }
                finally
                {
                    RenderTexture.active = prevActive;
                    cam.targetTexture = prevTarget;
                    rt.Release();
                    UnityEngine.Object.Destroy(rt);
                }
                yield break;
            }

            UniversalAdditionalCameraData uiData = uiCam.GetUniversalAdditionalCameraData();
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            uiRt.Create();

            bool wasStacked = baseData != null && baseData.cameraStack != null && baseData.cameraStack.Contains(uiCam);
            RenderTexture prevUiTarget = uiCam.targetTexture;
            CameraClearFlags prevUiClear = uiCam.clearFlags;
            Color prevUiBg = uiCam.backgroundColor;
            float prevUiFov = uiCam.fieldOfView;
            CameraRenderType prevUiType = uiData != null ? uiData.renderType : CameraRenderType.Overlay;
            bool prevUiPost = uiData != null && uiData.renderPostProcessing;
            CameraOverrideOption prevUiColorOpt = uiData != null ? uiData.requiresColorOption : CameraOverrideOption.UsePipelineSettings;
            CameraOverrideOption prevUiDepthOpt = uiData != null ? uiData.requiresDepthOption : CameraOverrideOption.UsePipelineSettings;

            try
            {
                if (wasStacked) baseData.cameraStack.Remove(uiCam);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;

                var texScene = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                texScene.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texScene.Apply(false, false);

                Shader.SetGlobalTexture("_CameraOpaqueTexture", rt);
                if (uiData != null)
                {
                    uiData.renderType = CameraRenderType.Base;
                    uiData.renderPostProcessing = false;
                    uiData.requiresColorOption = CameraOverrideOption.Off;
                    uiData.requiresDepthOption = CameraOverrideOption.Off;
                }
                uiCam.fieldOfView = cam.fieldOfView;
                uiCam.clearFlags = CameraClearFlags.SolidColor;
                uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                uiCam.targetTexture = uiRt;
                Canvas.ForceUpdateCanvases();
                uiCam.Render();
                RenderTexture.active = uiRt;

                var texUi = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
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

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texUi);
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                uiCam.targetTexture = prevUiTarget;
                uiCam.clearFlags = prevUiClear;
                uiCam.backgroundColor = prevUiBg;
                uiCam.fieldOfView = prevUiFov;
                if (uiData != null)
                {
                    uiData.renderType = prevUiType;
                    uiData.renderPostProcessing = prevUiPost;
                    uiData.requiresColorOption = prevUiColorOpt;
                    uiData.requiresDepthOption = prevUiDepthOpt;
                }
                if (wasStacked && baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
                    baseData.cameraStack.Add(uiCam);
                uiRt.Release();
                UnityEngine.Object.Destroy(uiRt);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }

        [UnityTest]
        public IEnumerator VirtualCameraOutputService_ReusesPersistentRtAndPublishesAsyncReadbackFrames()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(SystemInfo.supportsAsyncGPUReadback, Is.True, "Live GPU PlayMode must support AsyncGPUReadback");

            using var vcam = new VirtualCameraOutputService(bridge);
            bool started = vcam.Start(new VirtualCameraConfig
            {
                Width = 320,
                Height = 180,
                TargetFps = 30,
                JpegQuality = 75,
                BackgroundMode = CleanCaptureBackgroundMode.Studio,
                EnableDeviceBridge = false,
                Port = 0
            }, probeDeviceBridge: false);
            Assert.That(started, Is.True);

            // Pump frames across GPU ticks; verify 2-slot ring is allocated ONCE and publishes >= 3 async readbacks
            int guardFrames = 0;
            while (vcam.AsyncReadbackFramesPublished < 3 && guardFrames < 180)
            {
                vcam.Tick(0.04f);
                yield return null;
                vcam.PollCompletedReadbacks();
                guardFrames++;
            }

            Assert.That(vcam.AsyncReadbackFramesPublished, Is.GreaterThanOrEqualTo(3),
                $"Expected >= 3 AsyncGPUReadback frames published within {guardFrames} frames");
            Assert.That(vcam.PersistentRenderTextureAllocations, Is.EqualTo(2),
                "Streaming must allocate strictly the 2-slot persistent RenderTexture ring (zero per-frame RT allocations)");
            Assert.That(vcam.ActiveRingSlotCount, Is.EqualTo(2));
            Assert.That(vcam.Status.FramesPublished, Is.GreaterThanOrEqualTo(4));

            // Verify Stop() cleanly releases persistent ring RenderTextures
            vcam.Stop();
            Assert.That(vcam.ActiveRingSlotCount, Is.EqualTo(0));
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    /// <summary>
    /// GPU PlayMode verification for Round 4 (#19 / C8):
    /// Living Memory Scrapbook timeline/editable preview/redaction UI +
    /// Playable Voiced 3D Season Finale Anniversary Episode staged on Miyuki's room.
    /// Captures 1280x720 visual QA PNGs under renders/round_c8/.
    /// </summary>
    public sealed class DesktopScrapbookPlayModeTests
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

        private string _tempStorageDir;

        [SetUp]
        public void SetUp()
        {
            _tempStorageDir = Path.Combine(Path.GetTempPath(), "MiyukiC8PlayMode_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempStorageDir);

            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempStorageDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            if (app != null)
            {
                app.StoryController?.DismissStory();
                app.ShutdownApp();
            }

            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.AutoInitializeOnAwake = true;

            if (!string.IsNullOrEmpty(_tempStorageDir) && Directory.Exists(_tempStorageDir))
            {
                try { Directory.Delete(_tempStorageDir, recursive: true); } catch (IOException) { }
            }
        }

        [UnityTest]
        public IEnumerator LivingScrapbook_TimelineModal_Redaction_And_3DSeasonFinaleEpisode_Captures1280x720()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            while (!loadOp.isDone) yield return null;

            DesktopCompanionApp app = null;
            for (int i = 0; i < 60 && app == null; i++)
            {
                app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
                yield return null;
            }
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.Modules.Count, Is.EqualTo(15));
            Assert.That(app.LivingScrapbookService, Is.Not.Null);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            app.Context.Bridge.SetSeatedMode(true);
            app.Context.Bridge.SetCameraPreset("Front Seated");
            for (int i = 0; i < 6; i++) yield return null;

            // Seed real milestones + a private memory we immediately redact
            app.Storage.SaveMemoryBlocks(new[]
            {
                new MemoryBlockDto { id = "mem_ms_1", category = "Milestones", content = "Completed 14 focused evenings on the VR shader study", isPinned = true, confidence = 0.96f, createdAtMs = 1000, updatedAtMs = 1000 },
                new MemoryBlockDto { id = "mem_priv_2", category = "Preferences", content = "Private tax code XYZ991", isPinned = false, confidence = 0.90f, createdAtMs = 1200, updatedAtMs = 1200 }
            });
            Assert.That(app.LivingScrapbookService.RedactMemory("mem_priv_2"), Is.True);

            // Curate editable preview draft, edit & approve it!
            ScrapbookChapterDto draft = app.LivingScrapbookService.AutoCuratePreviewDraft(
                LivingScrapbookService.EpisodeSeasonFinaleId, autoApprove: false);
            Assert.That(draft, Is.Not.Null);
            Assert.That(draft.approvedForEpisodes, Is.False);
            Assert.That(draft.summary, Does.Not.Contain("XYZ991"));

            ScrapbookChapterDto approved = app.LivingScrapbookService.SaveChapterPreview(
                draft.chapterId,
                "Autumn Shader Breakthrough",
                "Completed 14 calm evenings together beside the study lamp and starry balcony.",
                stagePreset: "Cozy Study Desk",
                approvedForEpisodes: true);
            Assert.That(approved.approvedForEpisodes, Is.True);

            // 1. Open Creative Studio -> Tab 2 -> Scrapbook & Anniversaries mode and capture 1280x720
            CreativeStudioModalView cv = app.CompanionUi.View?.CreativeStudioView;
            Assert.That(cv?.ScrapbookView, Is.Not.Null);
            cv.PillButton?.onClick.Invoke();
            cv.TabPhotoButton?.onClick.Invoke();
            cv.ScrapbookView.ModeScrapbookButton?.onClick.Invoke();
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();

            Assert.That(cv.ScrapbookView.ScrapbookSubBodyRoot.activeInHierarchy, Is.True);
            Assert.That(cv.ScrapbookView.PhotoDiarySubBodyRoot.activeInHierarchy, Is.False);
            Assert.That(cv.ScrapbookView.StatsSummaryText.text, Does.Contain("Redacted: 1"));
            yield return null;
            Assert.That(cv.PhotoToolbarRoot.activeSelf, Is.False, "M3: PhotoToolbarRoot must stay hidden in Scrapbook mode across Tick().");

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string renderDir = Path.Combine(repoRoot, "renders", "round_c8");
            Directory.CreateDirectory(renderDir);

            Camera mainCam = Camera.main;
            Camera uiCam = app.CompanionUi.View?.UiOverlayCamera;
            Assert.That(mainCam, Is.Not.Null);

            // Capture timeline modal with Miyuki in natural Front Seated pose BEFORE testing ASMR guard
            for (int i = 0; i < 12; i++) yield return null;
            yield return CaptureCameraPng(
                mainCam, uiCam,
                Path.Combine(renderDir, "scrapbook_c8_timeline_modal_studio.png"),
                1280, 720);

            // H1: Option 1 Visible-Hands ASMR must NOT be interrupted by PlayAnniversaryEpisode
            app.Context.Bridge.SetActivity("AsmrHeadRest", syncCamera: false);
            yield return null;
            Assert.That(app.Context.Bridge.IsAsmrHeadRestActive, Is.True);
            Assert.That(app.LivingScrapbookService.PlayAnniversaryEpisode(LivingScrapbookService.EpisodeSeasonFinaleId), Is.False, "H1: Must refuse Anniversary Episode during AsmrHeadRest!");
            app.Context.Bridge.SetActivity("SeatedIdle", syncCamera: true);
            app.Context.Bridge.SetCameraPreset("Front Seated");
            yield return null;

            // 2. Launch Season Finale Anniversary Episode -> modal closes & Story Cinema Lower-Third Bar renders!
            string backdropBeforeStory = app.Context.Bridge.CurrentBackdropPreset;
            cv.ScrapbookView.PreviewPlayFinaleButton?.onClick.Invoke();
            for (int i = 0; i < 8; i++) yield return null;

            Assert.That(app.StoryController.IsStoryActive, Is.True);
            Assert.That(app.StoryController.ActiveEpisodeId, Is.EqualTo(LivingScrapbookService.EpisodeSeasonFinaleId));
            Assert.That(app.StoryController.CurrentBeat.EnglishLine, Does.Not.Contain("XYZ991"));

            // Advance to Beat 1 (Night Balcony standing stage) & wait naturally for real camera spline + typewriter reveal!
            Assert.That(app.StoryController.SelectChoice(0), Is.True);
            Assert.That(app.StoryController.CurrentBeat.EnglishLine, Does.Contain("Autumn Shader Breakthrough"));
            float waited = 0f;
            while (waited < 4.8f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Canvas.ForceUpdateCanvases();

            yield return CaptureCameraPng(
                mainCam, uiCam,
                Path.Combine(renderDir, "scrapbook_c8_anniversary_episode_studio.png"),
                1280, 720);

            // 3. Branch cleanly into next 3-Day Story Arc & verify M2 backdrop restoration on DismissStory!
            Assert.That(app.StoryController.SelectChoice(0), Is.True);
            Assert.That(app.StoryController.ActiveEpisodeId, Is.EqualTo("arc_research_day1"));
            app.StoryController.DismissStory();
            Assert.That(app.Context.Bridge.CurrentBackdropPreset, Is.EqualTo(backdropBeforeStory), "M2: DismissStory must restore prior backdrop preset.");
        }

        private static IEnumerator CaptureCameraPng(Camera cam, Camera uiCam, string outPath, int width, int height)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            UniversalAdditionalCameraData baseData = cam.GetUniversalAdditionalCameraData();

            if (uiCam == null)
            {
                try
                {
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(outPath, tex.EncodeToPNG());
                    UnityEngine.Object.Destroy(tex);
                }
                finally
                {
                    RenderTexture.active = prevActive;
                    cam.targetTexture = prevTarget;
                    rt.Release();
                    UnityEngine.Object.Destroy(rt);
                }
                Assert.That(File.Exists(outPath), Is.True);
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
                Assert.That(File.Exists(outPath), Is.True);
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
    }
}

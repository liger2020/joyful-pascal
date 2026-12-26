using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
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
    /// <summary>
    /// GPU PlayMode verification for Round 3 (#4 / U15):
    /// Zero-Copy Alpha Virtual Camera 2.0 (Spout2/DX11 straight-alpha &amp; Dual-Cam) +
    /// Isolated Broadcast Audio Stem Matrix UI &amp; post-ASMR tap ordering.
    /// Captures 1280x720 visual QA PNGs under renders/round_u15/.
    /// </summary>
    public class DesktopVirtualCam2PlayModeTests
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
            _tempStorageDir = Path.Combine(Path.GetTempPath(), "MiyukiU15PlayMode_" + Guid.NewGuid().ToString("N"));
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
                app.VirtualCameraService?.Stop();
                app.ShutdownApp();
            }

            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.CryptoProviderOverrideForTests = null;
            DesktopCompanionApp.StartupAdapterOverrideForTests = null;
            DesktopCompanionApp.LlmProviderOverrideForTests = null;
            DesktopCompanionApp.SidecarManagerOverrideForTests = null;
            DesktopCompanionApp.LmStudioManagerOverrideForTests = null;
            DesktopCompanionApp.SttProviderOverrideForTests = null;
            DesktopCompanionApp.ScreenCaptureOverrideForTests = null;
            DesktopCompanionApp.AutoInitializeOnAwake = true;

            if (!string.IsNullOrEmpty(_tempStorageDir) && Directory.Exists(_tempStorageDir))
            {
                try { Directory.Delete(_tempStorageDir, recursive: true); } catch (IOException) { }
            }
        }

        [UnityTest]
        public IEnumerator VirtualCam2_StraightAlphaCleanCapture_Spout2ZeroCopy_And_BroadcastStemMatrixRender()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            while (!loadOp.isDone) yield return null;

            DesktopCompanionApp app = null;
            for (int i = 0; i < 60 && app == null; i++)
            {
                app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
                yield return null;
            }
            Assert.That(app, Is.Not.Null, "DesktopCompanionApp must exist in DesktopCompanion scene.");
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.Modules.Count, Is.EqualTo(15));
            Assert.That(app.Context?.Bridge, Is.Not.Null);
            Assert.That(app.VirtualCameraService, Is.Not.Null);
            Assert.That(app.AudioStemRoutingService, Is.Not.Null);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            app.Context.Bridge.SetSeatedMode(false);
            app.Context.Bridge.SetCameraView("upper");
            for (int i = 0; i < 6; i++) yield return null;

            // 1. Verify ASMR binaural filter is strictly ordered BEFORE MiyukiAudioStemTap on MiyukiVoiceEmitter
            AudioSource voiceSrc = app.VoiceManager?.VoiceAudioSource;
            Assert.That(voiceSrc, Is.Not.Null, "MiyukiVoiceEmitter AudioSource must be initialized.");
            Component[] voiceComps = voiceSrc.gameObject.GetComponents<Component>();
            int asmrIdx = -1;
            int tapIdx = -1;
            for (int i = 0; i < voiceComps.Length; i++)
            {
                if (voiceComps[i] is MiyukiBinauralAsmrFilter) asmrIdx = i;
                if (voiceComps[i] is MiyukiAudioStemTap) tapIdx = i;
            }
            Assert.That(asmrIdx, Is.GreaterThan(0), "MiyukiBinauralAsmrFilter must be present on MiyukiVoiceEmitter.");
            Assert.That(tapIdx, Is.GreaterThan(asmrIdx), "MiyukiAudioStemTap MUST execute AFTER MiyukiBinauralAsmrFilter.");

            // 2. Straight-Alpha clean capture test (1280x720 RGBA32) -> verify empty bg alpha==0 & avatar alpha>=230
            const int capW = 1280;
            const int capH = 720;
            byte[] straightAlphaRgba = app.Context.Bridge.CaptureCleanFrameBytes(
                capW, capH, CleanCaptureBackgroundMode.TransparentAlpha, encodePng: false);
            Assert.That(straightAlphaRgba, Is.Not.Null);
            Assert.That(straightAlphaRgba.Length, Is.EqualTo(capW * capH * 4));

            int cornerOffset = (4 * capW + 4) * 4;
            Assert.That(straightAlphaRgba[cornerOffset + 3], Is.EqualTo(0),
                "Straight-alpha Virtual Camera background must have alpha == 0 (no backdrop/fog bleed)!");

            // Verify outer right margin (x >= 1000) has zero stray room props/posters/antennas in TransparentAlpha
            int strayRightMarginPixels = 0;
            for (int y = 0; y < capH; y++)
            {
                for (int x = 1000; x < capW; x++)
                {
                    if (straightAlphaRgba[(y * capW + x) * 4 + 3] > 2) strayRightMarginPixels++;
                }
            }
            Assert.That(strayRightMarginPixels, Is.EqualTo(0),
                "Straight-alpha Virtual Camera must hide all room props/posters/interactables with zero stray pixels!");

            int opaqueAvatarPixels = 0;
            int transparentPixels = 0;
            for (int y = 0; y < capH; y++)
            {
                for (int x = 0; x < capW; x++)
                {
                    byte a = straightAlphaRgba[(y * capW + x) * 4 + 3];
                    if (a == 0) transparentPixels++;
                    else if (a >= 230) opaqueAvatarPixels++;
                }
            }
            Assert.That(transparentPixels, Is.GreaterThan(capW * capH / 4),
                "TransparentAlpha mode must have large transparent canvas area.");
            Assert.That(opaqueAvatarPixels, Is.GreaterThan(25000),
                "Miyuki avatar silhouette must render with crisp opaque alpha (>= 0.90) for zero green-screen haloing.");

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string renderDir = Path.Combine(repoRoot, "renders", "round_u15");
            Directory.CreateDirectory(renderDir);

            // Composite straight-alpha RGBA32 onto a clean studio checkerboard for 1280x720 Visual QA inspection
            SaveStraightAlphaCheckerboardPng(
                straightAlphaRgba,
                capW,
                capH,
                Path.Combine(renderDir, "vcam_u15_straight_alpha_checker_studio.png"));

            // 3. Start Virtual Camera 2.0 in 4K60 Straight-Alpha + Dual-Cam Face mode and verify zero-copy Spout2 publish
            VirtualCameraOutputService vcam = app.VirtualCameraService;
            vcam.SetResolutionPreset("4K60");
            vcam.SetBackgroundMode(CleanCaptureBackgroundMode.TransparentAlpha);
            vcam.SetPreferZeroCopySpout(true);
            vcam.SetDualCameraCloseup(true);
            Assert.That(vcam.Start(probeDeviceBridge: false), Is.True);
            for (int i = 0; i < 4; i++)
            {
                vcam.Tick(0.020f);
                yield return null;
            }
            Assert.That(vcam.Status.FramesPublished, Is.GreaterThanOrEqualTo(1));
            if (vcam.Status.ZeroCopySpoutAvailable)
            {
                Assert.That(vcam.Status.ZeroCopySpoutActive, Is.True);
                Assert.That(vcam.Status.DualCameraActive, Is.True);
                Assert.That(vcam.ZeroCopySpoutFramesPublished, Is.GreaterThanOrEqualTo(2));
                Assert.That(vcam.AsyncReadbackFramesPublished, Is.EqualTo(0),
                    "Zero-copy Spout2 fast path must not invoke CPU AsyncGPUReadback when no loopback clients connect!");
            }

            // 4. Open Creative Studio -> Tab 3 (Broadcast & Packs) and feed live audio stem peak meters
            CreativeStudioModalView cv = app.CompanionUi.View?.CreativeStudioView;
            Release30DUiView r30 = app.CompanionUi.View?.Release30DView;
            Assert.That(cv, Is.Not.Null);
            Assert.That(r30, Is.Not.Null);
            cv.PillButton?.onClick.Invoke();
            r30.TabBroadcastButton?.onClick.Invoke();

            float[] voiceBuf = { 0.82f, -0.78f, 0.80f, -0.75f };
            float[] singBuf = { 0.54f, -0.50f, 0.52f, -0.49f };
            float[] musicBuf = { 0.68f, -0.64f, 0.66f, -0.62f };
            float[] ambBuf = { 0.34f, -0.30f, 0.32f, -0.28f };
            for (int i = 0; i < 4; i++)
            {
                app.AudioStemRoutingService.SubmitStemSamplesFromAudioThread(AudioStemKind.Voice, voiceBuf, 4, 2, 0.82f);
                app.AudioStemRoutingService.SubmitStemSamplesFromAudioThread(AudioStemKind.Singing, singBuf, 4, 2, 0.54f);
                app.AudioStemRoutingService.SubmitStemSamplesFromAudioThread(AudioStemKind.Music, musicBuf, 4, 2, 0.68f);
                app.AudioStemRoutingService.SubmitStemSamplesFromAudioThread(AudioStemKind.Ambience, ambBuf, 4, 2, 0.34f);
                yield return null;
            }
            app.AudioStemRoutingService.SetStemGain(AudioStemKind.Voice, 1.0f); // triggers immediate UI AudioStemStateChangedEvent sync
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();

            Camera mainCam = Camera.main;
            Camera uiCam = app.CompanionUi.View?.UiOverlayCamera;
            Assert.That(mainCam, Is.Not.Null);
            yield return CaptureCameraPng(
                mainCam,
                uiCam,
                Path.Combine(renderDir, "broadcast_u15_spout_stems_modal_studio.png"),
                1280,
                720);

            vcam.Stop();
            Assert.That(vcam.IsRunning, Is.False);
        }

        private static void SaveStraightAlphaCheckerboardPng(byte[] topDownRgba, int w, int h, string outPath)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGB24, mipChain: false);
            var rgb = new byte[w * h * 3];
            const int cell = 24;
            for (int y = 0; y < h; y++)
            {
                int unityRow = h - 1 - y;
                for (int x = 0; x < w; x++)
                {
                    int srcOff = (y * w + x) * 4;
                    float a = topDownRgba[srcOff + 3] / 255f;
                    bool lightCell = (((x / cell) + (y / cell)) & 1) == 0;
                    byte bgR = lightCell ? (byte)54 : (byte)36;
                    byte bgG = lightCell ? (byte)62 : (byte)42;
                    byte bgB = lightCell ? (byte)78 : (byte)54;

                    int dstOff = (unityRow * w + x) * 3;
                    rgb[dstOff] = (byte)Mathf.Clamp(Mathf.RoundToInt(topDownRgba[srcOff] * a + bgR * (1f - a)), 0, 255);
                    rgb[dstOff + 1] = (byte)Mathf.Clamp(Mathf.RoundToInt(topDownRgba[srcOff + 1] * a + bgG * (1f - a)), 0, 255);
                    rgb[dstOff + 2] = (byte)Mathf.Clamp(Mathf.RoundToInt(topDownRgba[srcOff + 2] * a + bgB * (1f - a)), 0, 255);
                }
            }
            tex.LoadRawTextureData(rgb);
            tex.Apply(false, false);
            try
            {
                File.WriteAllBytes(outPath, tex.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.Destroy(tex);
            }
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
                Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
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
                texScene.Apply(updateMipmaps: false, makeNoLongerReadable: false);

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
                texUi.Apply(updateMipmaps: false, makeNoLongerReadable: false);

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
                texScene.Apply(updateMipmaps: false, makeNoLongerReadable: false);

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
    }
}

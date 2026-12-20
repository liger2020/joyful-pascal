using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase56PlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public WindowRect Rect { get; private set; } = new WindowRect(100, 100, 460, 640);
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
            public System.Collections.Generic.IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1") };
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

        private sealed class FakePlayVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "FakePlayVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) => IsSpeaking = true;
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase56Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakePlayVoiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator StudioHud_SoundscapeDucking_StoryChoiceToLlm_AndSpatialAsmrAudio_WorkInPlayMode()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.SoundscapeMixer, Is.Not.Null);
            Assert.That(app.StoryController, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);

            // Switch to 1280x720 Studio Mode
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            Assert.That(app.WindowController.CurrentMode, Is.EqualTo(DesktopWindowMode.Studio));
            Assert.That(app.CompanionUi.View.StudioHudRoot.activeSelf, Is.True);
            Assert.That(app.CompanionUi.View.Scaler.referenceResolution, Is.EqualTo(new Vector2(1280f, 720f)));

            // Start Soundscape playback + Rain ambient layer
            app.SoundscapeMixer.Play();
            app.SoundscapeMixer.SetAmbientLayerVolume(AmbientLayerKind.Rain, 0.50f);
            yield return null;
            Assert.That(app.SoundscapeMixer.IsPlaying, Is.True);

            // Enter ASMR Close-Up camera -> spatialBlend == 1.0 + Headphones Recommended toast
            bridge.SetCameraPreset("Desk Head-Rest ASMR Close-Up");
            yield return null;
            yield return null;
            Assert.That(app.VoiceManager.IsSpatialAsmrMode, Is.True);
            Assert.That(app.VoiceManager.VoiceAudioSource, Is.Not.Null);
            Assert.That(app.VoiceManager.VoiceAudioSource.spatialBlend, Is.EqualTo(1.0f).Within(0.001f));
            Assert.That(app.CompanionUi.IsAsmrHeadphonesToastVisible, Is.True);

            // Trigger Story -> Select Choice -> verify Soundscape ducks while Miyuki speaks
            app.StoryController.StartEpisode("late_night_asmr_rest");
            yield return null;
            Assert.That(app.StoryController.IsStoryActive, Is.True);
            Assert.That(app.CompanionUi.View.StoryBarRoot.activeSelf, Is.True);

            for (int i = 0; i < 6; i++) yield return null;
            Assert.That(app.SoundscapeMixer.IsDucking, Is.True);
            Assert.That(app.SoundscapeMixer.CurrentDuckGain, Is.LessThan(0.85f));

            // Select choice 1 ("Chat softly with Miyuki") -> opens Chat Drawer & invokes LLM/fallback
            int beforeChat = app.CompanionUi.GetChatMessageCount();
            Assert.That(app.StoryController.SelectChoice(1), Is.True);
            yield return new WaitForSeconds(0.45f);
            Assert.That(app.CompanionUi.GetChatMessageCount(), Is.GreaterThan(beforeChat));
            app.VoiceManager.Stop();

            // Return to 460x640 Overlay Mode cleanly
            app.WindowController.SetMode(DesktopWindowMode.Overlay);
            yield return null;
            Assert.That(app.CompanionUi.View.StudioHudRoot.activeSelf, Is.False);
            Assert.That(app.CompanionUi.View.HoverDockRoot.activeSelf, Is.True);
            Assert.That(app.CompanionUi.View.Scaler.referenceResolution, Is.EqualTo(new Vector2(460f, 640f)));
        }

        [UnityTest]
        public IEnumerator CapturePhase56ShowcaseRenders_ProducesCrisp1280x720AndOverlayPngs()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string rendersDir = Path.Combine(repoRoot, "renders");
            Directory.CreateDirectory(rendersDir);

            // Switch to 1280x720 Frosted-Glass Cozy Studio Mode (strictly AnimeToon)
            bridge.SetAvatarRenderStyle("Auto");
            Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetCameraPreset("Front Seated");
            app.ReminderController.AddTodo("Review URP frosted glass shader");
            app.ReminderController.AddTodo("Finish study notes with Miyuki");
            app.PomodoroController.StartFocus();
            bridge.SetExpression("neutral");
            bridge.SetMicroExpression("softCatSmile", 0.52f);
            bridge.SetMicroExpression("cheekBlush", 0.34f);
            yield return new WaitForSeconds(0.35f);

            // 1. Default 16:9 Frosted-Glass Studio HUD
            string defaultHudPath = Path.Combine(rendersDir, "phase5_studio_hud_default.png");
            yield return CaptureAndSave(mainCam, 1280, 720, defaultHudPath);
            AssertHudHasVisiblePixels(defaultHudPath);

            // 2. Schedule & To-Do Modal
            app.CompanionUi.OpenScheduleModal();
            yield return new WaitForSeconds(0.60f);
            yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(rendersDir, "phase5_schedule_todo_modal.png"));

            // 3. Environment Customizer Modal (Sunset + Cherry Blossoms)
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetWeatherPreset("Cherry Blossoms", immediate: true);
            bridge.EnvironmentDirector?.SimulateWeatherForPreview(2.2f);
            app.CompanionUi.OpenEnvironmentModal();
            yield return new WaitForSeconds(0.60f);
            yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(rendersDir, "phase5_environment_sunset_sakura.png"));

            // 4. Music Playlist Modal
            app.SoundscapeMixer.Play();
            app.CompanionUi.OpenPlaylistModal();
            yield return new WaitForSeconds(0.60f);
            yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(rendersDir, "phase5_music_playlist_modal.png"));

            // 5. Hybrid Story VN Choice Bar (Frameless Cinema Lower-Third) + ASMR Close-Up + Headphones Recommended Toast
            app.CompanionUi.CloseAllDrawers();
            app.StoryController.StartEpisode("late_night_asmr_rest");
            app.CompanionUi.ShowAsmrHeadphonesToast(true, autoHide: false);
            bridge.EnvironmentDirector?.SetWorkPeriod(WorkPeriod.Night, immediate: true);
            bridge.EnvironmentDirector?.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
            bridge.SetCameraPreset("Desk Head-Rest ASMR Close-Up");
            bridge.ActivityController?.PreviewActivityAtTime(MiyukiActivityState.AsmrHeadRest, 1.5f);
            yield return new WaitForSeconds(0.75f);
            app.CompanionUi.CompleteStoryTypewriterImmediate();
            var uiCam = app.CompanionUi?.View?.UiOverlayCamera;
            Assert.That(uiCam, Is.Not.Null, "Studio UI must render via dedicated URP Overlay camera");
            Assert.That(uiCam.orthographic, Is.True, "Studio UI Overlay camera must be Orthographic for pixel-aligned SDF typography");
            Assert.That(uiCam.GetUniversalAdditionalCameraData().renderPostProcessing, Is.False, "UI Overlay camera must bypass DepthOfField post-processing");
            Assert.That(app.CompanionUi.CurrentHudCornerAlpha, Is.LessThan(0.10f), "Cinema mode must fade corner HUD cards down to 0%-8%");
            string asmrPath = Path.Combine(rendersDir, "phase6_story_asmr_closeup.png");
            yield return CaptureAndSave(mainCam, 1280, 720, asmrPath);

            // 5b. Round L2 Day / Sunset / Night Multi-Row Ramp LUT 3-Panel Comparison Render (1920x720)
            app.StoryController.DismissStory();
            app.CompanionUi.ShowAsmrHeadphonesToast(false);
            bool prevUiCamEnabled = uiCam != null && uiCam.enabled;
            if (uiCam != null) uiCam.enabled = false;
            bridge.ActivityController?.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetCameraPreset("Front Seated");
            bridge.SetExpression("neutral");
            bridge.SetMicroExpression("softCatSmile", 0.45f);
            bridge.SetMicroExpression("cheekBlush", 0.30f);
            yield return new WaitForSeconds(0.55f);

            const int panelW = 640;
            const int panelH = 720;
            var triptych = new Texture2D(panelW * 3, panelH, TextureFormat.RGBA32, mipChain: false, linear: false);
            string[] periods = { "Noon", "Sunset", "Night" };
            try
            {
                for (int pi = 0; pi < periods.Length; pi++)
                {
                    bridge.SetWorkPeriod(periods[pi], immediate: true);
                    yield return new WaitForSeconds(0.18f);
                    string panelTmp = Path.Combine(Path.GetTempPath(), $"round_l2_panel_{pi}.png");
                    yield return CaptureAndSave(mainCam, panelW, panelH, panelTmp);
                    var panelTex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: false);
                    try
                    {
                        panelTex.LoadImage(File.ReadAllBytes(panelTmp));
                        triptych.SetPixels(pi * panelW, 0, panelW, panelH, panelTex.GetPixels());
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(panelTex);
                        if (File.Exists(panelTmp)) File.Delete(panelTmp);
                    }
                }
                triptych.Apply(false, false);
                File.WriteAllBytes(Path.Combine(rendersDir, "round_l2_ramp_day_sunset_night.png"), triptych.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(triptych);
                if (uiCam != null) uiCam.enabled = prevUiCamEnabled;
            }

            // 6. 460x640 Transparent Overlay Mode
            app.WindowController.SetMode(DesktopWindowMode.Overlay);
            app.CompanionUi.SetHoverDockPinned(true);
            bridge.SetCameraPreset("upper");
            bridge.SetExpression("happy");
            bridge.SetGesture("Wave", 3.0f);
            app.CompanionUi.ShowSpeechBubble("Overlay mode is crisp and compact at 460x640!", "happy", "Wave", autoHide: false);
            float waveSimTime = 0f;
            int waveGuard = 0;
            while (waveSimTime < 0.95f && waveGuard < 120)
            {
                yield return null;
                waveSimTime += Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
                waveGuard++;
            }
            yield return CaptureAndSave(mainCam, 460, 640, Path.Combine(rendersDir, "phase5_overlay_460x640.png"));

            // Verify 920x1280 2x SSAA R16G16B16A16_SFloat MSAA 4x Overlay render target is active
            Assert.That(mainCam.allowHDR, Is.False);
            Assert.That(mainCam.allowMSAA, Is.False);
            var ssaaCamGo = GameObject.Find("MiyukiOverlaySsaaCamera");
            Assert.That(ssaaCamGo, Is.Not.Null, "Overlay SSAA camera must exist in Overlay mode.");
            var ssaaCam = ssaaCamGo.GetComponent<Camera>();
            Assert.That(ssaaCam, Is.Not.Null);
            Assert.That(ssaaCam.allowHDR, Is.True);
            Assert.That(ssaaCam.allowMSAA, Is.True);
            var ssaaRt = Shader.GetGlobalTexture("_MiyukiOverlaySsaaTex") as RenderTexture;
            Assert.That(ssaaRt, Is.Not.Null, "_MiyukiOverlaySsaaTex global RT must be bound after Overlay render.");
            Assert.That(ssaaRt.width, Is.EqualTo(920));
            Assert.That(ssaaRt.height, Is.EqualTo(1280));
            Assert.That(ssaaRt.antiAliasing, Is.EqualTo(4));
            Assert.That(ssaaRt.graphicsFormat, Is.EqualTo(UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat));

            app.VoiceManager.Stop();
            app.SoundscapeMixer.Pause();
        }

        [UnityTest]
        public IEnumerator LiveSeatedActivityTransitions_DriveBezierWristArc_AndHeadpatDynamics()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            var ik = UnityEngine.Object.FindAnyObjectByType<MiyukiIkController>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);
            Assert.That(ik, Is.Not.Null);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            yield return null;

            var anim = bridge.AvatarRoot.GetComponentInChildren<Animator>(true);
            Transform handL = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform handR = anim.GetBoneTransform(HumanBodyBones.RightHand);
            Assert.That(handL, Is.Not.Null);
            Assert.That(handR, Is.Not.Null);

            MiyukiActivityState[] sequence =
            {
                MiyukiActivityState.SeatedIdle,
                MiyukiActivityState.AsmrHeadRest,
                MiyukiActivityState.SippingTea,
                MiyukiActivityState.WorkingFocus
            };

            foreach (MiyukiActivityState state in sequence)
            {
                activity.SetActivity(state, syncCamera: false);
                bool sawArcActive = false;
                float peakClearance = 0f;
                float minWristY = float.MaxValue;
                float elapsed = 0f;
                int guard = 0;

                while (elapsed < 0.42f && guard < 80)
                {
                    yield return null;
                    elapsed += Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
                    guard++;
                    if (ik.IsTransitionArcActive) sawArcActive = true;
                    peakClearance = Mathf.Max(peakClearance, ik.CurrentTransitionArcClearanceMeters);
                    minWristY = Mathf.Min(minWristY, Mathf.Min(handL.position.y, handR.position.y));
                }

                Assert.That(sawArcActive, Is.True, $"Transition to {state} must trigger wrist clearance arc.");
                Assert.That(peakClearance, Is.GreaterThan(0.025f), $"Transition to {state} must lift along +5cm Bezier arc.");
                Assert.That(minWristY, Is.GreaterThanOrEqualTo(0.722f), $"Wrists penetrated desk during {state} transition ({minWristY:F3}m).");
            }

            // Verify live Headpat stroke dynamics (half-lid squint + cheek blush)
            bridge.SetHeadpatStrokeState(true, new Vector2(0.5f, 0f));
            for (int f = 0; f < 16; f++) yield return null;
            Assert.That(bridge.CurrentHeadpatDynamicsWeight, Is.GreaterThan(0.5f));
            Assert.That(bridge.CurrentHeadpatSquintWeight, Is.GreaterThan(0.24f));
            Assert.That(bridge.CurrentHeadpatBlushWeight, Is.GreaterThan(0.32f));
            bridge.SetHeadpatStrokeState(false, Vector2.zero);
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

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 4
            };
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
                    tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                    File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(tex));
                    UnityEngine.Object.Destroy(tex);
                    Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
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
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 4
            };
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
                if (wasStacked)
                {
                    baseData.cameraStack.Remove(uiCam);
                }

                // Pass 1: Render 3D world with DepthOfField & post-processing into rt
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;

                var texScene = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                texScene.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texScene.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                // Pass 2: Feed 3D scene to FrostedGlassUI and render UI Overlay camera without post-processing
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
                    Color outLin = new Color(
                        uLin.r + sLin.r * (1f - uA),
                        uLin.g + sLin.g * (1f - uA),
                        uLin.b + sLin.b * (1f - uA),
                        1f);
                    sPx[i] = outLin.gamma;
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
                {
                    baseData.cameraStack.Add(uiCam);
                }
                uiRt.Release();
                UnityEngine.Object.Destroy(uiRt);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }

        private static void AssertHudHasVisiblePixels(string pngPath)
        {
            byte[] data = File.ReadAllBytes(pngPath);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
            try
            {
                Assert.That(ImageConversion.LoadImage(tex, data), Is.True);
                // Top-left Pomodoro card covers roughly x=[14..326], y=[height-104..height-14]
                int minX = 24, maxX = Mathf.Min(tex.width - 1, 140);
                int minY = Mathf.Max(0, tex.height - 96), maxY = Mathf.Max(0, tex.height - 24);
                float maxLuma = 0f;
                float minLuma = 1f;
                for (int y = minY; y <= maxY; y += 2)
                {
                    for (int x = minX; x <= maxX; x += 2)
                    {
                        Color c = tex.GetPixel(x, y);
                        float luma = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                        if (luma > maxLuma) maxLuma = luma;
                        if (luma < minLuma) minLuma = luma;
                    }
                }
                Assert.That(maxLuma - minLuma, Is.GreaterThan(0.25f), $"Top-left Pomodoro HUD contrast too low ({minLuma:F2}..{maxLuma:F2}) — UI overlay may be missing");
            }
            finally
            {
                UnityEngine.Object.Destroy(tex);
            }
        }

        [UnityTest]
        public IEnumerator Round23B_RealLoopbackHttp_WhisperStt_OllamaNdjson_AndSetupWizardVisualCapture()
        {
            // 1. Real in-process HttpListener testing UnityWebRequest paths (no test overrides)
            var probeSocket = new TcpListener(IPAddress.Loopback, 0);
            probeSocket.Start();
            int port = ((IPEndPoint)probeSocket.LocalEndpoint).Port;
            probeSocket.Stop();

            string basePrefix = $"http://127.0.0.1:{port}/";
            bool forceWhisper404OnV1 = false;
            bool redirectAll = false;
            bool hangWarmup = false;
            int redirectHits = 0;
            bool sawValidWavUpload = false;

            var listener = new HttpListener();
            listener.Prefixes.Add(basePrefix);
            listener.Start();

            using var cts = new CancellationTokenSource();
            var serverThread = new Thread(() =>
            {
                while (!cts.IsCancellationRequested)
                {
                    HttpListenerContext httpCtx;
                    try
                    {
                        httpCtx = listener.GetContext();
                    }
                    catch
                    {
                        break;
                    }

                    string path = httpCtx.Request.Url.AbsolutePath;
                    try
                    {
                        if (string.Equals(path, "/redirected", StringComparison.OrdinalIgnoreCase))
                        {
                            Interlocked.Increment(ref redirectHits);
                            httpCtx.Response.StatusCode = 200;
                        }
                        else if (redirectAll)
                        {
                            httpCtx.Response.StatusCode = 302;
                            httpCtx.Response.RedirectLocation = $"{basePrefix}redirected";
                        }
                        else if (string.Equals(path, "/health", StringComparison.OrdinalIgnoreCase))
                        {
                            byte[] b = Encoding.UTF8.GetBytes("{\"status\":\"ok\"}");
                            httpCtx.Response.StatusCode = 200;
                            httpCtx.Response.ContentType = "application/json";
                            httpCtx.Response.OutputStream.Write(b, 0, b.Length);
                        }
                        else if (string.Equals(path, "/v1/audio/transcriptions", StringComparison.OrdinalIgnoreCase))
                        {
                            if (forceWhisper404OnV1)
                            {
                                httpCtx.Response.StatusCode = 404;
                            }
                            else
                            {
                                using var ms = new MemoryStream();
                                httpCtx.Request.InputStream.CopyTo(ms);
                                string bodyStr = Encoding.ASCII.GetString(ms.ToArray());
                                if (bodyStr.Contains("RIFF") && bodyStr.Contains("WAVE"))
                                {
                                    sawValidWavUpload = true;
                                }
                                byte[] b = Encoding.UTF8.GetBytes("{\"text\":\"Real HTTP Whisper ok\"}");
                                httpCtx.Response.StatusCode = 200;
                                httpCtx.Response.ContentType = "application/json";
                                httpCtx.Response.OutputStream.Write(b, 0, b.Length);
                            }
                        }
                        else if (string.Equals(path, "/inference", StringComparison.OrdinalIgnoreCase))
                        {
                            byte[] b = Encoding.UTF8.GetBytes("{\"text\":\"Real HTTP whisper.cpp ok\"}");
                            httpCtx.Response.StatusCode = 200;
                            httpCtx.Response.ContentType = "application/json";
                            httpCtx.Response.OutputStream.Write(b, 0, b.Length);
                        }
                        else if (string.Equals(path, "/api/tags", StringComparison.OrdinalIgnoreCase))
                        {
                            byte[] b = Encoding.UTF8.GetBytes("{\"models\":[{\"name\":\"gemma3:4b\"}]}");
                            httpCtx.Response.StatusCode = 200;
                            httpCtx.Response.ContentType = "application/json";
                            httpCtx.Response.OutputStream.Write(b, 0, b.Length);
                        }
                        else if (string.Equals(path, "/v1/chat/completions", StringComparison.OrdinalIgnoreCase))
                        {
                            httpCtx.Response.StatusCode = 404;
                        }
                        else if (string.Equals(path, "/api/chat", StringComparison.OrdinalIgnoreCase))
                        {
                            using var sr = new StreamReader(httpCtx.Request.InputStream, Encoding.UTF8);
                            string reqJson = sr.ReadToEnd();
                            if (reqJson.Contains("\"stream\":false") && hangWarmup)
                            {
                                Thread.Sleep(1800);
                            }

                            if (reqJson.Contains("\"stream\":false"))
                            {
                                byte[] b = Encoding.UTF8.GetBytes("{\"done\":true}");
                                httpCtx.Response.StatusCode = 200;
                                httpCtx.Response.ContentType = "application/json";
                                httpCtx.Response.OutputStream.Write(b, 0, b.Length);
                            }
                            else
                            {
                                string ndjson =
                                    "{\"message\":{\"role\":\"assistant\",\"content\":\"[emotion:happy][gesture:Wave] \"},\"done\":false}\n" +
                                    "{\"message\":{\"role\":\"assistant\",\"content\":\"Real Ollama NDJSON ok!\"},\"done\":false}\n" +
                                    "{\"message\":{\"role\":\"assistant\",\"content\":\"\"},\"done\":true}\n";
                                byte[] b = Encoding.UTF8.GetBytes(ndjson);
                                httpCtx.Response.StatusCode = 200;
                                httpCtx.Response.ContentType = "application/x-ndjson";
                                httpCtx.Response.OutputStream.Write(b, 0, b.Length);
                            }
                        }
                        else if (string.Equals(path, "/redirect", StringComparison.OrdinalIgnoreCase))
                        {
                            httpCtx.Response.StatusCode = 302;
                            httpCtx.Response.RedirectLocation = $"{basePrefix}redirected";
                        }
                        else
                        {
                            httpCtx.Response.StatusCode = 404;
                        }

                        httpCtx.Response.OutputStream.Close();
                    }
                    catch
                    {
                        // Ignore client abort on 500ms warmup timeout
                    }
                }
            })
            { IsBackground = true };
            serverThread.Start();

            try
            {
                var bus = new CompanionEventBus();
                var stt = new LocalWhisperSttClient(bus);
                var pcm = new float[640];
                for (int i = 0; i < pcm.Length; i++) pcm[i] = Mathf.Sin(i * 0.2f) * 0.35f;

                Task<bool> probeTask = stt.ProbeHealthAsync(basePrefix);
                while (!probeTask.IsCompleted) yield return null;
                Assert.That(probeTask.Result, Is.True);
                Assert.That(stt.Status, Is.EqualTo(WhisperSttStatus.Ready));

                Task<string> txTask = stt.TranscribePcmAsync(basePrefix, pcm, 1, 16000, "en");
                while (!txTask.IsCompleted) yield return null;
                Assert.That(txTask.Result, Is.EqualTo("Real HTTP Whisper ok"));
                Assert.That(sawValidWavUpload, Is.True, "Multipart upload must carry valid RIFF/WAVE payload.");

                forceWhisper404OnV1 = true;
                Task<string> cppTask = stt.TranscribePcmAsync(basePrefix, pcm, 1, 16000, "en");
                while (!cppTask.IsCompleted) yield return null;
                Assert.That(cppTask.Result, Is.EqualTo("Real HTTP whisper.cpp ok"));

                redirectAll = true;
                Task<bool> redirTask = stt.ProbeHealthAsync(basePrefix);
                while (!redirTask.IsCompleted) yield return null;
                Assert.That(redirTask.Result, Is.False);
                Assert.That(redirectHits, Is.EqualTo(0), "redirectLimit = 0 must refuse 302 redirect.");
                redirectAll = false;

                var llm = new LocalLlmClient(new SystemClock(), new LocalPersonaFallback(new SystemClock()), bus);
                Task<IReadOnlyList<string>> modelsTask = llm.DiscoverModelsAsync(basePrefix, LlmBackendKind.Ollama);
                while (!modelsTask.IsCompleted) yield return null;
                Assert.That(modelsTask.Result, Is.EqualTo(new[] { "gemma3:4b" }));

                Task<LlmChatResponse> chatTask = llm.StreamChatAsync(new LlmChatRequest
                {
                    BaseUrl = basePrefix,
                    BackendKind = LlmBackendKind.Ollama,
                    Model = "gemma3:4b",
                    UserMessage = "Hello Ollama",
                    LlmEnabled = true
                }, null);
                while (!chatTask.IsCompleted) yield return null;
                Assert.That(chatTask.Result.UsedFallback, Is.False);
                Assert.That(chatTask.Result.CleanText, Is.EqualTo("Real Ollama NDJSON ok!"));

                Task<bool> warmOkTask = llm.WarmupAsync(basePrefix, LlmBackendKind.Ollama, "gemma3:4b");
                while (!warmOkTask.IsCompleted) yield return null;
                Assert.That(warmOkTask.Result, Is.True);

                hangWarmup = true;
                Task<bool> warmTimeoutTask = llm.WarmupAsync(basePrefix, LlmBackendKind.Ollama, "gemma3:4b");
                while (!warmTimeoutTask.IsCompleted) yield return null;
                Assert.That(warmTimeoutTask.Result, Is.False);
            }
            finally
            {
                cts.Cancel();
                try { listener.Stop(); } catch { }
                try { listener.Close(); } catch { }
                serverThread.Join(1000);
            }

            // 2. Capture open SetupWizard in Studio (1280x720) & Overlay (460x640) to $env:TEMP for visual inspection
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetCameraPreset("Front Seated");
            app.CompanionUi.OpenSetupWizard();
            yield return new WaitForSeconds(0.45f);

            string tempDir = Path.GetTempPath();
            yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(tempDir, "setup_wizard_studio_qa.png"));

            app.WindowController.SetMode(DesktopWindowMode.Overlay);
            app.CompanionUi.OpenSetupWizard();
            yield return new WaitForSeconds(0.45f);
            yield return CaptureAndSave(mainCam, 460, 640, Path.Combine(tempDir, "setup_wizard_overlay_qa.png"));
        }

        [UnityTest]
        public IEnumerator Round24A_CaptureStudioMemoryHeatmapAndModularDeskRenders()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string round24aDir = Path.Combine(repoRoot, "renders", "round24a");
            Directory.CreateDirectory(round24aDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetCameraPreset("Front Seated");
            bridge.SetExpression("happy");

            // 1. Memory Mind Map drawer populated with all 4 categories
            app.Storage.SaveMemoryBlocks(Array.Empty<MemoryBlockDto>());
            app.MemoryDistillationService.AddBlock(MemoryCategory.Identity, "Name is Sora; graphics engineer working in Tokyo", isPinned: true);
            app.MemoryDistillationService.AddBlock(MemoryCategory.Preferences, "Prefers concise technical reviews and dark Frosted Glass UI", isPinned: false);
            app.MemoryDistillationService.AddBlock(MemoryCategory.Projects, "Building Joyful Pascal Round 2.4-A memory & MCP studio suite", isPinned: true);
            app.MemoryDistillationService.AddBlock(MemoryCategory.Milestones, "Shipped URP 17 Dual-Kawase Frosted Glass & Voice Sidecars", isPinned: false);
            app.CompanionUi.OpenMemoryMindMapModal();
            yield return new WaitForSeconds(0.45f);
            yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(round24aDir, "memory_mindmap_studio.png"));

            // 2. Weekly Focus Heatmap inside Schedule Modal + MCP bridge button
            DesktopSettingsDto ds = app.Storage.LoadDesktopSettings();
            ds.dailyFocusHistory.Clear();
            DateTime today = DateTime.Now.Date;
            int[] sampleMins = { 20, 45, 75, 110, 30, 65, 95 };
            int[] sampleSess = { 1, 2, 3, 4, 1, 2, 4 };
            for (int i = 0; i < 7; i++)
            {
                string iso = today.AddDays(-(6 - i)).ToString("yyyy-MM-dd");
                FocusAnalyticsUtility.RecordFocusSession(ds.dailyFocusHistory, iso, sampleMins[i], sampleSess[i]);
            }
            ds.lastFocusDateIso = today.ToString("yyyy-MM-dd");
            ds.todayFocusMinutes = 95;
            ds.totalFocusMinutes = 440;
            ds.totalFocusSessions = 17;
            app.Storage.SaveDesktopSettings(ds);
            app.CompanionUi.RefreshAllFromStorage();
            app.CompanionUi.OpenScheduleModal();
            yield return new WaitForSeconds(0.45f);
            yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(round24aDir, "focus_heatmap_mcp_studio.png"));

            // 3. Modular Desk Slots showcase (StarlightOrrery, SakuraBlush teacup, StarlightChartArt)
            app.CompanionUi.CloseAllDrawers();
            bridge.SetDeskKeepsake("StarlightOrrery", 17);
            bridge.SetDeskTeacupStyle("SakuraBlush");
            bridge.SetDeskWallArt("StarlightChartArt");
            bridge.SetActivity("Typing", syncCamera: false);
            bridge.SetCameraPreset("Front Seated");
            yield return new WaitForSeconds(0.45f);
            yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(round24aDir, "modular_desk_slots_studio.png"));
        }

        [UnityTest]
        public IEnumerator Round24B_CaptureLanQrSyncStudioRender()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);
            Assert.That(app.LanQrSyncService, Is.Not.Null);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string round24bDir = Path.Combine(repoRoot, "renders", "round24b");
            Directory.CreateDirectory(round24bDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetCameraPreset("Front Seated");
            bridge.SetExpression("happy");

            LanSyncSession session = app.LanQrSyncService.StartPairingSession(
                ttlSeconds: 300,
                bindAddressOverride: IPAddress.Loopback,
                advertisedHostOverride: "127.0.0.1");
            Assert.That(session, Is.Not.Null);
            Assert.That(app.LanQrSyncService.IsListening, Is.True);
            Assert.That(app.LanQrSyncService.QrTexture, Is.Not.Null);

            app.CompanionUi.OpenLanSyncModal();
            yield return new WaitForSeconds(0.45f);

            Assert.That(app.CompanionUi.View.LanSyncModalRoot.activeSelf, Is.True);
            Assert.That(app.CompanionUi.View.LanSyncQrRawImage.texture, Is.Not.Null);

            string outPath = Path.Combine(round24bDir, "lan_qr_sync_studio.png");
            yield return CaptureAndSave(mainCam, 1280, 720, outPath);
            AssertHudHasVisiblePixels(outPath);

            app.LanQrSyncService.StopPairingSession();
            Assert.That(app.LanQrSyncService.IsListening, Is.False);
        }

        [UnityTest]
        public IEnumerator Round24C_CaptureCustomDanceStudioRender()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);
            Assert.That(app.TextToDanceService, Is.Not.Null);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string round24cDir = Path.Combine(repoRoot, "renders", "round24c");
            Directory.CreateDirectory(round24cDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("CherryBlossoms", immediate: true);

            app.CompanionUi.OpenDanceStudioModal();
            if (app.CompanionUi.View.DanceStudioPromptInput != null)
            {
                app.CompanionUi.View.DanceStudioPromptInput.text = "sparkling crystal idol spin";
            }

            ChoreographySequenceDto seq = app.TextToDanceService.BuildDeterministicChoreographyFromPrompt(
                "sparkling crystal idol spin",
                128f,
                16);
            bridge.DanceController.PlayCustomChoreography(seq, autoPlayMusic: false);
            app.CompanionUi.UpdateDanceUiControls();

            yield return new WaitForSeconds(0.95f);

            Assert.That(app.CompanionUi.View.DanceStudioModalRoot.activeSelf, Is.True);
            Assert.That(app.CompanionUi.View.StudioDanceBarRoot.activeSelf, Is.True);
            Assert.That(app.CompanionUi.View.DanceStudioBpmLabel.text, Is.EqualTo("128 BPM"));
            StringAssert.Contains("Spin", app.CompanionUi.View.DanceStudioBeatLabels[1].text);
            Assert.That(bridge.DanceController.IsDanceActive, Is.True);
            Assert.That(bridge.DanceController.ActiveKind, Is.EqualTo(DanceRoutineKind.CustomChoreography));
            Assert.That(bridge.DanceController.ActiveChoreographyBeatIndex, Is.GreaterThanOrEqualTo(1));

            string outPath = Path.Combine(round24cDir, "custom_dance_studio.png");
            yield return CaptureAndSave(mainCam, 1280, 720, outPath);
            AssertHudHasVisiblePixels(outPath);

            bridge.DanceController.ExitDanceMode();
            app.CompanionUi.CloseAllDrawers();
        }

        [UnityTest]
        public IEnumerator Round24D_CaptureDualStylePbrShowcaseRenders()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var urpSetup = UnityEngine.Object.FindAnyObjectByType<MiyukiUrpSetup>();
            var volume = UnityEngine.Object.FindAnyObjectByType<UnityEngine.Rendering.Volume>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(urpSetup, Is.Not.Null);
            Assert.That(volume, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string round24dDir = Path.Combine(repoRoot, "renders", "round24d");
            Directory.CreateDirectory(round24dDir);

            // Ensure default Auto detects AnimeToon before switching
            bridge.SetAvatarRenderStyle("Auto");
            Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));

            // 1. SemiRealisticPBR Showcase (Noon + Daylight Sun)
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            app.CompanionUi.CloseAllDrawers();
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetEnvironmentPreset("Daylight Sun");
            bridge.SetWorkPeriod("Noon", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetCameraPreset("Front Seated");
            bridge.SetExpression("neutral");
            bridge.SetMicroExpression("softCatSmile", 0.42f);
            bridge.SetMicroExpression("cheekBlush", 0.30f);
            bridge.SetAvatarRenderStyle("SemiRealisticPBR");
            yield return new WaitForSeconds(0.55f);

            Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));
            Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.True);
            Assert.That(bridge.IblProbeController, Is.Not.Null);
            Assert.That(bridge.IblProbeController.IsIblActive, Is.True);
            Assert.That(volume.sharedProfile.TryGet<Tonemapping>(out var tm), Is.True);
            Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.ACES));

            string studioPbrPath = Path.Combine(round24dDir, "pbr_style_showcase_studio.png");
            yield return CaptureAndSave(mainCam, 1280, 720, studioPbrPath);
            AssertHudHasVisiblePixels(studioPbrPath);

            // 2. SemiRealisticPBR Sunset (Sunset + Sunset Warmth IBL)
            bridge.SetEnvironmentPreset("Sunset Warmth");
            bridge.SetWorkPeriod("Sunset", immediate: true);
            yield return new WaitForSeconds(0.55f);
            Assert.That(bridge.IblProbeController.LastWorkPeriod, Is.EqualTo(WorkPeriod.Sunset));

            string sunsetPbrPath = Path.Combine(round24dDir, "pbr_style_sunset_studio.png");
            yield return CaptureAndSave(mainCam, 1280, 720, sunsetPbrPath);
            AssertHudHasVisiblePixels(sunsetPbrPath);

            // CRITICAL: Restore pure AnimeToon + Studio Dark + Night cleanly before returning
            bridge.SetAvatarRenderStyle("Auto");
            bridge.SetEnvironmentPreset("Studio Dark");
            bridge.SetWorkPeriod("Night", immediate: true);
            yield return null;

            Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));
            Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
            Assert.That(bridge.IblProbeController.IsIblActive, Is.False);
            Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.Neutral));
        }

        [UnityTest]
        public IEnumerator Round24E_CaptureRoomsAndCalibrationShowcaseRenders()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var volume = UnityEngine.Object.FindAnyObjectByType<UnityEngine.Rendering.Volume>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(volume, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string round24eDir = Path.Combine(repoRoot, "renders", "round24e");
            Directory.CreateDirectory(round24eDir);

            // 1. Modern Loft + SemiRealisticPBR + Room Realism Blend 0.75 + Morning
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            app.CompanionUi.CloseAllDrawers();
            bridge.SetBackdropPreset("Modern Loft");
            bridge.SetEnvironmentPreset("Daylight Sun");
            bridge.SetWorkPeriod("Morning", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetAvatarRenderStyle("SemiRealisticPBR");
            bridge.SetRoomRealismBlend(0.75f);
            bridge.SetExpression("happy");
            bridge.SetGesture("Idle", 0f);
            yield return new WaitForSeconds(0.55f);

            Assert.That(bridge.BackdropController.ActivePreset, Is.EqualTo(StudioBackdropPreset.ModernLoft));
            Assert.That(bridge.BackdropController.ModernLoftRoot.activeSelf, Is.True);
            Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0.75f).Within(0.001f));

            string loftPath = Path.Combine(round24eDir, "modern_loft_pbr_studio.png");
            yield return CaptureAndSave(mainCam, 1280, 720, loftPath);
            AssertHudHasVisiblePixels(loftPath);

            // 2. Cafe Window + Sunset
            bridge.SetBackdropPreset("Cafe Window");
            bridge.SetEnvironmentPreset("Sunset Warmth");
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetExpression("relaxed");
            yield return new WaitForSeconds(0.55f);

            Assert.That(bridge.BackdropController.ActivePreset, Is.EqualTo(StudioBackdropPreset.CafeWindow));
            Assert.That(bridge.BackdropController.CafeWindowRoot.activeSelf, Is.True);

            string cafePath = Path.Combine(round24eDir, "cafe_window_sunset_studio.png");
            yield return CaptureAndSave(mainCam, 1280, 720, cafePath);
            AssertHudHasVisiblePixels(cafePath);

            // 3. Import Calibration Wizard Open on Cozy Study Desk
            bridge.SetRoomRealismBlend(0f);
            bridge.SetAvatarRenderStyle("Auto");
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetEnvironmentPreset("Studio Dark");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetCameraPreset("Front Seated");
            bridge.SetExpression("neutral");
            app.CompanionUi.OpenImportCalibrationModal();
            yield return new WaitForSeconds(0.50f);

            Assert.That(app.CompanionUi.View.ImportCalibrationModalRoot.activeSelf, Is.True);

            string wizardPath = Path.Combine(round24eDir, "import_calibration_wizard_studio.png");
            yield return CaptureAndSave(mainCam, 1280, 720, wizardPath);
            AssertHudHasVisiblePixels(wizardPath);

            // CRITICAL: Restore pure Cozy Study Desk, Auto (AnimeToon), Studio Dark, Night, zero realism & zero calibration offsets
            app.CompanionUi.CloseAllDrawers();
            bridge.ApplyAvatarCalibration(new AvatarCalibrationProfile());
            bridge.SetRoomRealismBlend(0f);
            bridge.SetAvatarRenderStyle("Auto");
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetEnvironmentPreset("Studio Dark");
            bridge.SetWorkPeriod("Night", immediate: true);
            yield return null;

            Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));
            Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0f).Within(0.001f));
            Assert.That(volume.sharedProfile.TryGet<Tonemapping>(out var tm), Is.True);
            Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.Neutral));
        }
    }
}

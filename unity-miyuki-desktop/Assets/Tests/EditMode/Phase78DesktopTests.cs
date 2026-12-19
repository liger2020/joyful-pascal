using System;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class Phase78DesktopTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1764396000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 11, 30, 21, 40, 0);
            public float RealtimeSinceStartup { get; set; } = 1.0f;
        }

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public bool HasPointer { get; set; }
            public int PointerX { get; set; }
            public int PointerY { get; set; }
            public int ClientW { get; set; } = 1280;
            public int ClientH { get; set; } = 720;

            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }
            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => new WindowRect(0, 0, ClientW, ClientH);
            public void SetWindowRect(int x, int y, int width, int height) { }
            public Vector2Int GetCursorScreenPos() => new Vector2Int(PointerX, PointerY);
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch)
            {
                cx = PointerX;
                cy = PointerY;
                cw = ClientW;
                ch = ClientH;
                return HasPointer;
            }
            public bool IsFullscreenAppActive() => false;
            public System.Collections.Generic.IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1") };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1");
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

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase78_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Test]
        public void BundledOflFonts_AndTabularNumeralPreprocessor_AreValid()
        {
            string fontsDir = Path.Combine(Application.dataPath, "Fonts");
            Assert.That(File.Exists(Path.Combine(fontsDir, "PlusJakartaSans-SemiBold.ttf")), Is.True);
            Assert.That(File.Exists(Path.Combine(fontsDir, "PlusJakartaSans-Bold.ttf")), Is.True);
            Assert.That(File.Exists(Path.Combine(fontsDir, "NotoSansJP-Regular.otf")), Is.True);

            string preprocessed = TabularNumeralPreprocessor.Shared.PreprocessText("21:40");
            Assert.That(preprocessed, Is.EqualTo("<mspace=0.58em>21</mspace>:<mspace=0.58em>40</mspace>"));

            using (DesktopUiThemeResources theme = DesktopUiTheme.CreateThemeResources())
            {
                Assert.That(theme.PrimarySdfFont, Is.Not.Null);
                Assert.That(theme.PrimarySdfFont.atlasPopulationMode, Is.EqualTo(AtlasPopulationMode.Dynamic));
                Assert.That(theme.SdfShadowPresetMaterial, Is.Not.Null);
                Assert.That(theme.SdfCinemaSubtitleMaterial, Is.Not.Null);
            }
        }

        [Test]
        public void DualKawaseBlurFeature_IsRegisteredOnPcAndMobileRenderers_AndShaderCompiles()
        {
            Shader kawaseShader = Shader.Find("JoyfulPascal/MiyukiKawaseBlur");
            Assert.That(kawaseShader, Is.Not.Null, "MiyukiKawaseBlur.shader must compile.");
            Assert.That(kawaseShader.isSupported, Is.True);

            Shader frostedShader = Shader.Find("JoyfulPascal/FrostedGlassUI");
            Assert.That(frostedShader, Is.Not.Null);
            string frostedSrc = File.ReadAllText(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "packages-shared", "com.joyfulpascal.miyuki.core", "Shaders", "MiyukiFrostedGlassUI.shader")));
            Assert.That(frostedSrc, Does.Contain("_MiyukiBlurredSceneTex"));

            foreach (string path in new[] { "Assets/Settings/PC_Renderer.asset", "Assets/Settings/Mobile_Renderer.asset" })
            {
                var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                Assert.That(rendererData, Is.Not.Null, $"Missing renderer data at {path}");
                bool found = false;
                if (rendererData.rendererFeatures != null)
                {
                    foreach (var f in rendererData.rendererFeatures)
                    {
                        if (f is MiyukiKawaseBlurRenderFeature)
                        {
                            found = f.isActive;
                            break;
                        }
                    }
                }
                Assert.That(found, Is.True, $"{path} must have an active MiyukiKawaseBlurRenderFeature.");
            }
        }

        [Test]
        public void StudioUi_UsesOrthographicCamera_IconTooltipGear_NoResetCrushing_AndRightPlaylist()
        {
            var camGo = new GameObject("TestCam78");
            var cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, clock: clock, eventBus: bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            var pomo = new PomodoroFocusController();
            var rem = new ReminderAndTodoController(repo);
            var mixer = new MiyukiSoundscapeMixer(_tempDir);
            var story = new MiyukiStoryController();
            ctx.RegisterService(pomo);
            ctx.RegisterService(rem);
            ctx.RegisterService(mixer);
            ctx.RegisterService(story);
            pomo.Initialize(ctx);
            rem.Initialize(ctx);
            mixer.Initialize(ctx);
            story.Initialize(ctx);

            var ui = new DesktopCompanionUi();
            try
            {
                ui.Initialize(ctx);
                DesktopUiView view = ui.View;
                view.ApplyWindowLayout(DesktopWindowMode.Studio);

                Assert.That(view.UiOverlayCamera, Is.Not.Null);
                Assert.That(view.UiOverlayCamera.orthographic, Is.True, "MiyukiUiOverlayCamera must be Orthographic.");
                Assert.That(view.StudioClockTimeText.text, Is.EqualTo("21:40"));
                Assert.That(view.StudioClockTimeText.textPreprocessor, Is.SameAs(TabularNumeralPreprocessor.Shared));
                Assert.That(view.StudioPomoTimeText.textPreprocessor, Is.SameAs(TabularNumeralPreprocessor.Shared));

                // Gear label clutter replaced with icon + tooltip
                TextMeshProUGUI gearLabel = view.PillDockSettingsButton.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
                Assert.That(gearLabel == null || !gearLabel.enabled, Is.True, "Settings gear button must be icon-only without 'Gear' label clutter.");
                var tooltipTrigger = view.PillDockSettingsButton.GetComponent<UiTooltipTrigger>();
                Assert.That(tooltipTrigger, Is.Not.Null);
                Assert.That(tooltipTrigger.TooltipText, Is.EqualTo("Settings"));

                // Reset button has adequate width & non-crushed min font size
                var resetLe = view.StudioPomoResetButton.GetComponent<LayoutElement>();
                Assert.That(resetLe.preferredWidth, Is.GreaterThanOrEqualTo(64f));
                var resetLabel = view.StudioPomoResetButton.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
                Assert.That(resetLabel, Is.Not.Null);
                Assert.That(resetLabel.fontSizeMin, Is.GreaterThanOrEqualTo(9.5f));

                // Playlist modal docked on right for camera re-framing consistency
                Assert.That(view.PlaylistModalRect.anchorMin.x, Is.EqualTo(1f).Within(0.01f));
                Assert.That(view.PlaylistModalRect.pivot.x, Is.EqualTo(1f).Within(0.01f));

                // Frameless Story bar has no opaque background Image and sits at bottom y = 36
                Assert.That(view.StoryBarRoot.GetComponent<Image>(), Is.Null, "StoryBarRoot must be frameless without a background box.");
                Assert.That(view.StoryBarRect.anchoredPosition.y, Is.EqualTo(36f).Within(1f));

                // FloatingStoryIndicator anchored in upper-left away from center/modal-shifted character face
                Assert.That(view.FloatingStoryIndicatorRect.anchorMin.x, Is.EqualTo(0f).Within(0.01f));
                Assert.That(view.FloatingStoryIndicatorRect.anchorMax.y, Is.EqualTo(1f).Within(0.01f));

                // MiniMusicTitleText has auto-sizing enabled and fits full default title
                Assert.That(view.MiniMusicTitleText.enableAutoSizing, Is.True);
                Assert.That(view.MiniMusicTitleText.text, Is.EqualTo("Moonlit Study Rhodes"));
            }
            finally
            {
                ui.Shutdown();
                story.Shutdown();
                mixer.Shutdown();
                rem.Shutdown();
                pomo.Shutdown();
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void CinemaMode_EdgeHover_PinFlag_ZenPeek12s_Typewriter_CameraOffset_AndKeepsake_Work()
        {
            var camGo = new GameObject("TestCam78b");
            var cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var bridgeGo = new GameObject("TestBridge78");
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var camDir = bridgeGo.AddComponent<MiyukiCameraDirector>();
            camDir.ConfigureReferences(cam, null, null);

            var deskGo = new GameObject("TestBackdrop78");
            var cozyRoot = new GameObject("CozyStudyDeskRoot");
            cozyRoot.transform.SetParent(deskGo.transform, false);
            var backdropCtrl = deskGo.AddComponent<MiyukiBackdropController>();
            backdropCtrl.ConfigureCozyDeskReferences(cozyRoot, null, null, null, null);

            var bridgeSo = new SerializedObject(bridge);
            bridgeSo.FindProperty("cameraDirector").objectReferenceValue = camDir;
            bridgeSo.FindProperty("backdropController").objectReferenceValue = backdropCtrl;
            bridgeSo.ApplyModifiedPropertiesWithoutUndo();

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var winAdapter = new FakeWindowAdapter();
            var repo = new DesktopStateRepository(_tempDir, clock: clock, eventBus: bus);
            var ctx = new CompanionContext(clock, bus, bridge, winAdapter);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService<IWindowNativeAdapter>(winAdapter);

            var winCtrl = new DesktopWindowController();
            var pomo = new PomodoroFocusController();
            var rem = new ReminderAndTodoController(repo);
            var mixer = new MiyukiSoundscapeMixer(_tempDir);
            var story = new MiyukiStoryController();
            ctx.RegisterService(winCtrl);
            ctx.RegisterService(pomo);
            ctx.RegisterService(rem);
            ctx.RegisterService(mixer);
            ctx.RegisterService(story);

            winCtrl.Initialize(ctx);
            pomo.Initialize(ctx);
            rem.Initialize(ctx);
            mixer.Initialize(ctx);
            story.Initialize(ctx);

            var ui = new DesktopCompanionUi();
            try
            {
                ui.Initialize(ctx);
                winCtrl.SetMode(DesktopWindowMode.Studio);
                ui.Tick(0.05f);

                // Modal camera offset (+0.16m screen-space X)
                ui.OpenScheduleModal();
                Assert.That(camDir.ScreenHorizontalOffset, Is.EqualTo(0.16f).Within(0.001f));
                Assert.That(camDir.GoalPosition.x, Is.EqualTo(-0.16f).Within(0.01f), "Camera shifts screen-right (-X world) so Miyuki centers in left open viewport.");

                ui.OpenPlaylistModal();
                Assert.That(camDir.ScreenHorizontalOffset, Is.EqualTo(0.16f).Within(0.001f));

                ui.CloseAllDrawers();
                Assert.That(camDir.ScreenHorizontalOffset, Is.EqualTo(0f).Within(0.001f));

                // 12s Zen Peek auto-dim (alpha -> 0.35) & instant 1.0 wake on cursor move
                ui.AdvancePointerIdleForTest(12.2f);
                for (int i = 0; i < 20; i++) ui.Tick(0.05f);
                Assert.That(ui.CurrentHudCornerAlpha, Is.EqualTo(0.35f).Within(0.02f));

                winAdapter.HasPointer = true;
                winAdapter.PointerX = 640;
                winAdapter.PointerY = 360;
                ui.Tick(0.016f);
                winAdapter.PointerX = 660; // pointer moves > 1.5px
                ui.Tick(0.016f);
                Assert.That(ui.CurrentHudCornerAlpha, Is.EqualTo(1.0f).Within(0.01f));

                // Story Cinema Mode: fades corner HUD to 0%-8%, typewriter progresses, edge-hover peeks to 100%, pin flag pins to 100%
                winAdapter.PointerX = 640;
                winAdapter.PointerY = 360;
                story.StartEpisode("late_night_asmr_rest");
                Assert.That(ui.IsCinemaModeActive, Is.True);
                Assert.That(ui.TypewriterEnglishVisibleCharacters, Is.EqualTo(0));

                for (int i = 0; i < 12; i++) ui.Tick(0.05f);
                Assert.That(ui.CurrentHudCornerAlpha, Is.LessThanOrEqualTo(0.08f));
                Assert.That(ui.TypewriterEnglishVisibleCharacters, Is.GreaterThan(0));
                Assert.That(ui.TypewriterEnglishVisibleCharacters, Is.LessThan(ui.View.StoryEnglishText.text.Length));

                // Screen-edge hover peeks back to 100%
                winAdapter.PointerX = 24;
                winAdapter.PointerY = 24;
                for (int i = 0; i < 15; i++) ui.Tick(0.05f);
                Assert.That(ui.CurrentHudCornerAlpha, Is.EqualTo(1.0f).Within(0.02f));

                // Away from edge -> fades back; deterministic pin flag forces 100%
                winAdapter.PointerX = 640;
                winAdapter.PointerY = 360;
                for (int i = 0; i < 15; i++) ui.Tick(0.05f);
                Assert.That(ui.CurrentHudCornerAlpha, Is.LessThanOrEqualTo(0.08f));

                ui.SetCinemaHudPinned(true);
                ui.Tick(0.02f);
                Assert.That(ui.CurrentHudCornerAlpha, Is.EqualTo(1.0f).Within(0.01f));
                ui.SetCinemaHudPinned(false);

                // Pomodoro ring tip glow + unlockable Crystal Snowflake Paperweight keepsake
                Assert.That(backdropCtrl.IsSnowflakeKeepsakeUnlocked, Is.False);
                bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.ShortBreak, 150f, 1, false));
                Assert.That(backdropCtrl.IsSnowflakeKeepsakeUnlocked, Is.True);
                Assert.That(backdropCtrl.SnowflakeKeepsakeRoot, Is.Not.Null);
                Assert.That(backdropCtrl.SnowflakeKeepsakeRoot.activeSelf, Is.True);
                Assert.That(repo.LoadDesktopSettings().keepsakeSnowflakeUnlocked, Is.True);

                Vector2 tipBefore = ui.View.StudioPomoTipGlowRect.anchoredPosition;
                pomo.StartFocus();
                Assert.That(ui.View.StudioPomoTipGlowRect.anchoredPosition.magnitude, Is.EqualTo(32f).Within(0.5f));
                Assert.That(tipBefore, Is.Not.EqualTo(Vector2.zero));

                // Verify keepsake unlock persists across full UI shutdown & reload from repository
                ui.Shutdown();
                backdropCtrl.SetSnowflakeKeepsakeUnlocked(false);
                Assert.That(backdropCtrl.IsSnowflakeKeepsakeUnlocked, Is.False);

                var reloadedUi = new DesktopCompanionUi();
                try
                {
                    reloadedUi.Initialize(ctx);
                    Assert.That(backdropCtrl.IsSnowflakeKeepsakeUnlocked, Is.True);
                    Assert.That(backdropCtrl.SnowflakeKeepsakeRoot.activeSelf, Is.True);
                }
                finally
                {
                    reloadedUi.Shutdown();
                }
            }
            finally
            {
                ui.Shutdown();
                story.Shutdown();
                mixer.Shutdown();
                rem.Shutdown();
                pomo.Shutdown();
                winCtrl.Shutdown();
                UnityEngine.Object.DestroyImmediate(deskGo);
                UnityEngine.Object.DestroyImmediate(bridgeGo);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }
    }
}

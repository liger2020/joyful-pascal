using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase78PlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public WindowRect Rect { get; private set; } = new WindowRect(0, 0, 1280, 720);
            public bool HasPointer { get; set; }
            public int PointerX { get; set; } = 640;
            public int PointerY { get; set; } = 360;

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
            public Vector2Int GetCursorScreenPos() => new Vector2Int(PointerX, PointerY);
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch)
            {
                cx = PointerX;
                cy = PointerY;
                cw = 1280;
                ch = 720;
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

        private FakeWindowAdapter _winAdapter;
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase78Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _winAdapter = new FakeWindowAdapter();
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = _winAdapter;
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator DualKawaseBlur_ModalCameraShift_CinemaMode_AndKeepsake_WorkInPlayMode()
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

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;

            // Render once to trigger URP Dual-Kawase blur pyramid on Base camera
            var tempRt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            tempRt.Create();
            RenderTexture prev = mainCam.targetTexture;
            try
            {
                mainCam.targetTexture = tempRt;
                mainCam.Render();
            }
            finally
            {
                mainCam.targetTexture = prev;
                tempRt.Release();
                UnityEngine.Object.Destroy(tempRt);
            }

            Assert.That(Shader.GetGlobalFloat("_MiyukiBlurredSceneTexAvailable"), Is.EqualTo(1f).Within(0.01f));
            Texture blurredTex = Shader.GetGlobalTexture("_MiyukiBlurredSceneTex");
            Assert.That(blurredTex, Is.Not.Null);
            Assert.That(blurredTex.width, Is.EqualTo(320));
            Assert.That(blurredTex.height, Is.EqualTo(180));

            // Orthographic UI Overlay camera & full non-truncated track title in MiniMusicBar
            Assert.That(app.CompanionUi.View.UiOverlayCamera.orthographic, Is.True);
            Canvas.ForceUpdateCanvases();
            app.CompanionUi.View.MiniMusicTitleText.ForceMeshUpdate();
            Assert.That(app.CompanionUi.View.MiniMusicTitleText.text, Is.EqualTo("Moonlit Study Rhodes"));
            Assert.That(app.CompanionUi.View.MiniMusicTitleText.isTextTruncated, Is.False, "MiniMusicTitleText must not clip 'Moonlit Study Rhodes'.");

            // Schedule modal shifts camera +0.16m screen-space X and animates UiSpringPanel in 0.16s
            float baseCamX = mainCam.transform.position.x;
            app.CompanionUi.OpenScheduleModal();
            var spring = app.CompanionUi.View.ScheduleModalRoot.GetComponent<UiSpringPanel>();
            Assert.That(spring, Is.Not.Null);
            // Closing mid-animation & re-opening must cleanly replay from alpha < 1
            app.CompanionUi.CloseAllDrawers();
            app.CompanionUi.OpenScheduleModal();
            Assert.That(spring.IsAnimating, Is.True);
            yield return new WaitForSeconds(0.32f);
            Assert.That(spring.IsAnimating, Is.False);
            Assert.That(spring.CurrentAlpha, Is.EqualTo(1f).Within(0.02f));
            Assert.That(mainCam.transform.position.x, Is.LessThan(baseCamX - 0.10f));

            app.CompanionUi.CloseAllDrawers();
            yield return new WaitForSeconds(0.85f);
            Assert.That(mainCam.transform.position.x, Is.EqualTo(baseCamX).Within(0.02f));

            // Cinema Mode fade + bottom ghost suppression + typewriter + edge-hover peek
            _winAdapter.HasPointer = true;
            _winAdapter.PointerX = 640;
            _winAdapter.PointerY = 360;
            app.StoryController.StartEpisode("late_night_asmr_rest");
            yield return new WaitForSeconds(0.55f);
            Assert.That(app.CompanionUi.CurrentHudCornerAlpha, Is.LessThan(0.10f));
            Assert.That(app.CompanionUi.View.StudioPillDockGroup.alpha, Is.EqualTo(0f).Within(0.001f));
            Assert.That(app.CompanionUi.View.StudioMiniMusicGroup.alpha, Is.EqualTo(0f).Within(0.001f));
            Assert.That(app.CompanionUi.TypewriterEnglishVisibleCharacters, Is.GreaterThan(0));

            _winAdapter.PointerX = 20;
            _winAdapter.PointerY = 20;
            yield return new WaitForSeconds(0.35f);
            Assert.That(app.CompanionUi.CurrentHudCornerAlpha, Is.GreaterThan(0.90f));
            app.StoryController.DismissStory();

            // Unlockable Snowflake Keepsake on Pomodoro cycle completion
            app.Context.EventBus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.ShortBreak, 300f, 1, false));
            yield return null;
            Assert.That(bridge.BackdropController.IsSnowflakeKeepsakeUnlocked, Is.True);
            Assert.That(bridge.BackdropController.SnowflakeKeepsakeRoot.activeInHierarchy, Is.True);
        }
    }
}

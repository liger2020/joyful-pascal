using System;
using System.IO;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class UiAndCompositionTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiM4EditUi_" + Guid.NewGuid().ToString("N"));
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
        public void UiScripts_ContainZeroWin32PInvoke_AndUseTextMeshPro()
        {
            string uiDir = Path.Combine(Application.dataPath, "Scripts", "UI");
            Assert.That(Directory.Exists(uiDir), Is.True);

            string[] files = Directory.GetFiles(uiDir, "*.cs", SearchOption.AllDirectories);
            Assert.That(files.Length, Is.GreaterThanOrEqualTo(3));

            bool foundTmpReference = false;
            foreach (string file in files)
            {
                string src = File.ReadAllText(file);
                Assert.That(src, Does.Not.Contain("DllImport"), $"{Path.GetFileName(file)} must not contain Win32 P/Invoke (Invariant #4).");
                if (src.Contains("TMPro") || src.Contains("TextMeshProUGUI"))
                {
                    foundTmpReference = true;
                }
            }

            Assert.That(foundTmpReference, Is.True, "UI scripts must use SDF TextMeshProUGUI (Phase 7).");
        }

        [Test]
        public void DesktopUiTheme_LoadUiFontAndSprites_CreateValidResourcesAndDisposeCleanly()
        {
            Font font = DesktopUiTheme.LoadUiFont();
            Assert.That(font, Is.Not.Null);

            using (DesktopUiThemeResources theme = DesktopUiTheme.CreateThemeResources())
            {
                Assert.That(theme.UiFont, Is.Not.Null);
                Assert.That(theme.PrimarySdfFont, Is.Not.Null);
                Assert.That(theme.SdfShadowPresetMaterial, Is.Not.Null);
                Assert.That(theme.SdfCinemaSubtitleMaterial, Is.Not.Null);
                Assert.That(theme.RoundedPanelSprite, Is.Not.Null);
                Assert.That(theme.RoundedBorderSprite, Is.Not.Null);
                Assert.That(theme.PillSprite, Is.Not.Null);
                Assert.That(theme.CircleSprite, Is.Not.Null);
            }
        }

        [Test]
        public void DesktopUiBuilder_ConfiguredForScreenSpaceCamera_WithNoFullscreenRaycastBlocker()
        {
            var camGo = new GameObject("TestUiCamera");
            var cam = camGo.AddComponent<Camera>();
            DesktopUiThemeResources theme = DesktopUiTheme.CreateThemeResources();
            DesktopUiView view = null;

            try
            {
                view = DesktopUiBuilder.Build(cam, theme);
                Assert.That(view.Canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceCamera));
                Assert.That(view.Canvas.worldCamera, Is.EqualTo(cam));
                Assert.That(view.Canvas.planeDistance, Is.EqualTo(0.45f).Within(0.001f));
                Assert.That(view.Canvas.sortingOrder, Is.EqualTo(50));
                Assert.That(view.Scaler.uiScaleMode, Is.EqualTo(CanvasScaler.ScaleMode.ScaleWithScreenSize));
                Assert.That(view.Scaler.referenceResolution, Is.EqualTo(new Vector2(460f, 640f)));
                Assert.That(view.Scaler.matchWidthOrHeight, Is.EqualTo(1.0f).Within(0.001f));

                // Click-through guarantee: no active Graphic on CanvasRoot itself or stretched fullscreen
                Graphic[] activeGraphics = view.CanvasRoot.GetComponentsInChildren<Graphic>(includeInactive: false);
                foreach (Graphic g in activeGraphics)
                {
                    if (!g.raycastTarget) continue;
                    RectTransform rt = g.rectTransform;
                    bool isFullscreen = rt.anchorMin == Vector2.zero && rt.anchorMax == Vector2.one &&
                                        rt.offsetMin == Vector2.zero && rt.offsetMax == Vector2.zero;
                    Assert.That(isFullscreen, Is.False, $"Active raycastable graphic '{g.name}' must not be fullscreen.");
                }

                // Dock width fits cleanly inside 460px Overlay viewport
                Assert.That(view.HoverDockRect.sizeDelta.x, Is.LessThanOrEqualTo(440f));

                // Verify Studio layout keeps drawers <= 420px wide
                view.ApplyWindowLayout(DesktopWindowMode.Studio);
                Assert.That(view.ChatDrawerRect.sizeDelta.x, Is.LessThanOrEqualTo(420f));
                Assert.That(view.SettingsDrawerRect.sizeDelta.x, Is.LessThanOrEqualTo(420f));
                Assert.That(view.SettingsDrawerRect.sizeDelta.y, Is.LessThanOrEqualTo(460f));
            }
            finally
            {
                if (view?.CanvasRoot != null) UnityEngine.Object.DestroyImmediate(view.CanvasRoot);
                theme.Dispose();
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void DesktopCompanionUi_MutuallyExclusiveDrawers_AndCleanShutdown()
        {
            var camGo = new GameObject("TestUiCamera2");
            var cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, eventBus: bus);
            var context = new CompanionContext(new SystemClock(), bus);
            context.RegisterService<ICompanionStorage>(repo);

            var ui = new DesktopCompanionUi();
            try
            {
                ui.Initialize(context);

                ui.OpenChatDrawer();
                Assert.That(ui.View.ChatDrawerRoot.activeSelf, Is.True);
                Assert.That(ui.View.TasksPopoverRoot.activeSelf, Is.False);
                Assert.That(ui.View.SettingsDrawerRoot.activeSelf, Is.False);
                Assert.That(ui.View.ClipboardMenuRoot.activeSelf, Is.False);

                ui.OpenTasksPopover();
                Assert.That(ui.View.ChatDrawerRoot.activeSelf, Is.False);
                Assert.That(ui.View.TasksPopoverRoot.activeSelf, Is.True);

                ui.OpenSettingsDrawer(1);
                Assert.That(ui.View.TasksPopoverRoot.activeSelf, Is.False);
                Assert.That(ui.View.SettingsDrawerRoot.activeSelf, Is.True);
                Assert.That(ui.View.TabAiBody.activeSelf, Is.True);
                Assert.That(ui.View.TabAvatarBody.activeSelf, Is.False);

                ui.OpenClipboardMenu();
                Assert.That(ui.View.SettingsDrawerRoot.activeSelf, Is.False);
                Assert.That(ui.View.ClipboardMenuRoot.activeSelf, Is.True);

                ui.ShowSpeechBubble("Hello!", "happy", "Wave", autoHide: true);
                Assert.That(ui.IsSpeechBubbleVisible, Is.True);
                ui.HideSpeechBubble();
                Assert.That(ui.IsSpeechBubbleVisible, Is.False);

                ui.Shutdown();
                Assert.That(ui.View, Is.Null);
            }
            finally
            {
                ui.Shutdown();
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }
    }
}

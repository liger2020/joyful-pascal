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

        [Test]
        public void StudioHud_ExpandedPomodoro_TopBadges_DancePhotoBars_AndClampedTooltips_HaveZeroOverlap()
        {
            var camGo = new GameObject("StudioHudOverlapTestCam");
            var cam = camGo.AddComponent<Camera>();
            var ui = new DesktopCompanionUi();
            var ctx = new CompanionContext();
            var view = new DesktopUiView();
            try
            {
                ui.Initialize(ctx);
                view = ui.View;
                view.ApplyWindowLayout(DesktopWindowMode.Studio);
                Canvas.ForceUpdateCanvases();

                // 1. Expanding Pomodoro inline settings pushes quick pills downward with zero vertical overlap
                view.StudioPomoSettingsPanel.SetActive(true);
                view.RefreshStudioTopLeftLayout();
                Canvas.ForceUpdateCanvases();

                Rect pomoRect = GetWorldRect(view.StudioPomodoroRect);
                RectTransform[] pills =
                {
                    view.FloatingStoryIndicatorRect,
                    view.StudioSquadPillRect,
                    view.StudioWatchRagPillRect,
                    view.CreativeStudioView.PillRect
                };
                for (int i = 0; i < pills.Length; i++)
                {
                    Assert.That(pills[i], Is.Not.Null);
                    Rect pillRect = GetWorldRect(pills[i]);
                    Assert.That(pillRect.yMax, Is.LessThanOrEqualTo(pomoRect.yMin + 0.5f),
                        $"Quick pill '{pills[i].name}' must sit cleanly below expanded Pomodoro card.");
                }

                // 2. Simultaneous top-center badges stack cleanly with zero overlap
                view.AsmrHeadphonesToastRoot.SetActive(true);
                view.WatchAlongLiveBadgeRoot.SetActive(true);
                view.CreativeStudioView.WebcamLiveBadgeRoot.SetActive(true);
                view.RefreshStudioTopLeftLayout();
                Canvas.ForceUpdateCanvases();

                Rect asmrR = GetWorldRect(view.AsmrHeadphonesToastRect);
                Rect watchR = GetWorldRect(view.WatchAlongLiveBadgeRoot.transform as RectTransform);
                Rect webR = GetWorldRect(view.CreativeStudioView.WebcamLiveBadgeRoot.transform as RectTransform);
                Assert.That(watchR.yMax, Is.LessThanOrEqualTo(asmrR.yMin + 0.5f), "WatchAlongLiveBadge must sit below AsmrHeadphonesToast.");
                Assert.That(webR.yMax, Is.LessThanOrEqualTo(watchR.yMin + 0.5f), "WebcamLiveBadge must sit below WatchAlongLiveBadge.");

                // 3. Dance bar + Photo toolbar + Practice count-in banner stack cleanly above one another
                view.StudioDanceBarRoot.SetActive(true);
                view.CreativeStudioView.PhotoToolbarRoot.SetActive(true);
                view.CreativeStudioView.CountInBannerRoot.SetActive(true);
                view.SyncStudioBottomOverlaysLayout();
                Canvas.ForceUpdateCanvases();

                Rect danceR = GetWorldRect(view.StudioDanceBarRect);
                Rect photoR = GetWorldRect(view.CreativeStudioView.PhotoToolbarRoot.transform as RectTransform);
                Rect countR = GetWorldRect(view.CreativeStudioView.CountInBannerRoot.transform as RectTransform);
                Assert.That(photoR.yMin, Is.GreaterThanOrEqualTo(danceR.yMax - 0.5f), "PhotoModeToolbar must sit above StudioDanceMiniBar.");
                Assert.That(countR.yMin, Is.GreaterThanOrEqualTo(photoR.yMax - 0.5f), "CountInBanner must sit above PhotoModeToolbar.");

                // 4. MiniMusicBar and StudioPillDock have >= 26px breathing gap at 1280x720
                float musicRight = 18f + view.StudioMiniMusicRect.sizeDelta.x;
                float dockLeft = 640f - view.StudioPillDockRect.sizeDelta.x * 0.5f;
                Assert.That(dockLeft - musicRight, Is.GreaterThanOrEqualTo(26f),
                    $"Expected >= 26px breathing gap between MiniMusicBar ({musicRight}) and StudioPillDock ({dockLeft}).");

                // 5. Tooltip clamps strictly inside canvas bounds even from extreme edge anchors
                RectTransform canvasRt = view.Canvas.transform as RectTransform;
                var edgeGo = new GameObject("EdgeAnchor", typeof(RectTransform));
                edgeGo.transform.SetParent(canvasRt, false);
                var edgeRt = (RectTransform)edgeGo.transform;
                edgeRt.anchorMin = new Vector2(0f, 1f);
                edgeRt.anchorMax = new Vector2(0f, 1f);
                edgeRt.pivot = new Vector2(0f, 1f);
                edgeRt.anchoredPosition = new Vector2(2f, -2f);
                edgeRt.sizeDelta = new Vector2(24f, 24f);
                view.ShowTooltip("Very Long Edge Tooltip Label", edgeRt);

                Rect cRect = canvasRt.rect;
                Vector2 tipPos = view.TooltipRect.anchoredPosition;
                Vector2 tipSize = view.TooltipRect.sizeDelta;
                Assert.That(tipPos.x - tipSize.x * 0.5f, Is.GreaterThanOrEqualTo(cRect.xMin + 7.5f));
                Assert.That(tipPos.x + tipSize.x * 0.5f, Is.LessThanOrEqualTo(cRect.xMax - 7.5f));
                Assert.That(tipPos.y + tipSize.y * 0.5f, Is.LessThanOrEqualTo(cRect.yMax - 7.5f));
                Assert.That(tipPos.y - tipSize.y * 0.5f, Is.GreaterThanOrEqualTo(cRect.yMin + 7.5f));
            }
            finally
            {
                ui.Shutdown();
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static Rect GetWorldRect(RectTransform rt)
        {
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
        }
    }
}

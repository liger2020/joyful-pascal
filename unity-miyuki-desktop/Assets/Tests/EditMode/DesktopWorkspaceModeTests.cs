using System;
using System.IO;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopWorkspaceModeTests
    {
        private string _tempDir;
        private GameObject _camGo;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiWorkspaceMode_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _camGo = new GameObject("WorkspaceModeTestCam");
            _camGo.AddComponent<Camera>();
            _camGo.tag = "MainCamera";
        }

        [TearDown]
        public void TearDown()
        {
            if (_camGo != null) UnityEngine.Object.DestroyImmediate(_camGo);
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }

        [Test]
        public void StudioWorkspaceModeSwitcher_DefaultsToAssistant_FiltersHudCleanly_AndHasZeroOverlap()
        {
            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                DesktopUiView view = ui.View;
                view.ApplyWindowLayout(DesktopWindowMode.Studio);
                Canvas.ForceUpdateCanvases();

                StudioWorkspaceModeView mv = view.WorkspaceModeView;
                Assert.That(mv, Is.Not.Null);
                Assert.That(mv.BarRoot.activeInHierarchy, Is.True);
                Assert.That(ui.ActiveWorkspaceMode, Is.EqualTo(DesktopWorkspaceMode.Assistant));

                // Verify top-right Mode Switcher sits cleanly between Top-Center badges (x<=820) and Clock Pill (x>=1108)
                float modeRight = 1280f + mv.BarRect.anchoredPosition.x;
                float modeLeft = modeRight - mv.BarRect.sizeDelta.x;
                float clockLeft = 1280f + view.StudioClockRect.anchoredPosition.x - view.StudioClockRect.sizeDelta.x;
                Assert.That(modeLeft, Is.GreaterThanOrEqualTo(828f), "Mode switcher must clear Top-Center badge stack.");
                Assert.That(modeRight, Is.LessThanOrEqualTo(clockLeft - 8f), "Mode switcher must clear Clock Pill.");

                // Assistant Mode: calm everyday workspace (Schedule + Chat + Watch/Study visible; Env/Wardrobe/Dance/Squad/Creative hidden)
                Assert.That(view.PillDockScheduleButton.gameObject.activeSelf, Is.True);
                Assert.That(view.PillDockEnvButton.gameObject.activeSelf, Is.False);
                Assert.That(view.PillDockWardrobeButton.gameObject.activeSelf, Is.False);
                Assert.That(view.PillDockDanceButton.gameObject.activeSelf, Is.False);
                Assert.That(view.StudioWatchRagPillRect.gameObject.activeSelf, Is.True);
                Assert.That(view.StudioSquadPillRoot.activeSelf, Is.False);
                Assert.That(view.CreativeStudioView.PillRect.gameObject.activeSelf, Is.False);
                Assert.That(view.StudioPillDockRect.sizeDelta.x, Is.LessThanOrEqualTo(420f));

                // Clicking Chat button in Assistant Mode opens Chat drawer directly
                view.PillDockStoryChatButton.onClick.Invoke();
                Assert.That(view.ChatDrawerRoot.activeSelf, Is.True);

                // Switch to Companion Mode via UI button
                mv.CompanionButton.onClick.Invoke();
                Assert.That(ui.ActiveWorkspaceMode, Is.EqualTo(DesktopWorkspaceMode.Companion));
                Assert.That(view.PillDockEnvButton.gameObject.activeSelf, Is.True);
                Assert.That(view.PillDockWardrobeButton.gameObject.activeSelf, Is.True);
                Assert.That(view.PillDockScheduleButton.gameObject.activeSelf, Is.False);
                Assert.That(view.PillDockDanceButton.gameObject.activeSelf, Is.False);

                // Switch to Creative Mode via UI button
                mv.CreativeButton.onClick.Invoke();
                Assert.That(ui.ActiveWorkspaceMode, Is.EqualTo(DesktopWorkspaceMode.Creative));
                Assert.That(view.PillDockDanceButton.gameObject.activeSelf, Is.True);
                Assert.That(view.StudioSquadPillRoot.activeSelf, Is.True);
                Assert.That(view.CreativeStudioView.PillRect.gameObject.activeSelf, Is.True);

                // Auto-sync when opening modals programmatically across modes
                ui.OpenScheduleModal();
                Assert.That(ui.ActiveWorkspaceMode, Is.EqualTo(DesktopWorkspaceMode.Assistant));
                ui.OpenWardrobeModal();
                Assert.That(ui.ActiveWorkspaceMode, Is.EqualTo(DesktopWorkspaceMode.Companion));
                ui.OpenRosterAndGroupModal();
                Assert.That(ui.ActiveWorkspaceMode, Is.EqualTo(DesktopWorkspaceMode.Creative));
                Assert.That(view.StudioSquadPillButton.gameObject.activeInHierarchy, Is.True);
            }
            finally
            {
                ui.Shutdown();
            }
        }
    }
}

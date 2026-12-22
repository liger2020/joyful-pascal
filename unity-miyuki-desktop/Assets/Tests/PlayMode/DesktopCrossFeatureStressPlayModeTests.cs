using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Activities;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    /// <summary>
    /// Phase 3B / Phase 6 end-to-end cross-feature priority arbitration stress regression test.
    /// Rapidly transitions live across all 5 interactive companion systems, Dance, GroupDance,
    /// Story ASMR Head-Rest, Transparent Overlay, and back to Studio Desk Idle while asserting
    /// zero stuck IK weights, zero leaked prop visuals, zero leaked hand signs, Option 1 ASMR
    /// invariance, Overlay walk lock, and clean seated restoration.
    /// </summary>
    public sealed class DesktopCrossFeatureStressPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public WindowRect Rect { get; private set; } = new WindowRect(80, 80, 1280, 720);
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
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1") };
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

        private sealed class FakeVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "FakeStressVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) => IsSpeaking = false;
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiCrossStress_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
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
        public IEnumerator Phase3B_CrossFeatureRapidSwitchStress_ZeroStuckIkPropsHandSignsAndCleanDeskRestore()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(bridge, Is.Not.Null);

            Transform headBone = bridge.HeadBone;
            Transform rightHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightHand);
            Transform leftHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftHand);
            Assert.That(headBone, Is.Not.Null);
            Assert.That(rightHand, Is.Not.Null);
            Assert.That(leftHand, Is.Not.Null);

            try
            {
                // Start cleanly in Studio Companion Mode at Cozy Study Desk
                app.WindowController.SetMode(DesktopWindowMode.Studio);
                app.CompanionUi.SetWorkspaceMode(DesktopWorkspaceMode.Companion);
                app.StoryController.DismissStory();
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetActivity("SeatedIdle", syncCamera: false);
                yield return new WaitForSeconds(0.15f);

                Assert.That(bridge.IsSeatedMode, Is.True);
                Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Desk));

                // 1. Cheek poke (TactileZone)
                bridge.TriggerTouchZone(TouchZoneKind.CheekLeft, headBone.position + new Vector3(-0.055f, 0.036f, 0.11f));
                yield return new WaitForSeconds(0.12f);
                Assert.That(bridge.TactilePlayController.ActiveCheekBlushWeight, Is.GreaterThan(0.25f));

                // 2. Hand high-five (2-bone arm IK reach)
                Vector3 hiFivePos = headBone.position + new Vector3(0.22f, -0.06f, 0.34f);
                bridge.SetHandReachTarget(hiFivePos, active: true, holdHand: true, preferredHand: TouchZoneKind.HandRight);
                yield return new WaitForSeconds(0.20f);
                Assert.That(bridge.TactilePlayController.IsHandReachActive, Is.True);
                Assert.That(bridge.TactilePlayController.CurrentHandReachWeight, Is.GreaterThan(0.40f));

                // 3. Firefly toy (ToyPlay > TactileZone: clears tactile hand reach cleanly!)
                bridge.SetActiveCursorToy(CursorToyKind.GlowingFirefly);
                bridge.UpdateCursorToyWorldPosition(headBone.position + new Vector3(0.20f, -0.05f, 0.36f));
                yield return new WaitForSeconds(0.15f);
                Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.GlowingFirefly));
                Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.True);
                Assert.That(bridge.TactilePlayController.IsHandReachActive, Is.False, "ToyPlay must clear prior tactile hand reach.");
                Assert.That(bridge.TactilePlayController.CurrentHandReachWeight, Is.EqualTo(0f));

                // 4. Plushie prop (PropUse > ToyPlay: clears firefly toy cleanly!)
                Assert.That(bridge.BeginPropHandOff(InteractivePropKind.Plushie), Is.True);
                yield return new WaitForSeconds(0.30f);
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.Plushie));
                Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None), "PropUse must clear active cursor toy.");
                Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.False);

                // 5. Umbrella prop (swap prop cleanly without leaking plushie!)
                Assert.That(bridge.BeginPropHandOff(InteractivePropKind.Umbrella), Is.True);
                yield return new WaitForSeconds(0.30f);
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.Umbrella));
                Assert.That(bridge.InteractivePropController.IsPropVisualVisible, Is.True);

                // 6. Room walk to Window (RoomWalk > PropUse: releases umbrella & stands up!)
                Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window), Is.True);
                yield return new WaitForSeconds(0.22f);
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None), "RoomWalk must release active prop.");
                Assert.That(bridge.InteractivePropController.IsPropVisualVisible, Is.False);
                Assert.That(bridge.InteractivePropController.CurrentIkWeight, Is.EqualTo(0f));
                Assert.That(bridge.IsWalkingBetweenAnchors, Is.True);

                // 7. RPS Scissors (DeskActivity > RoomWalk: cancels room walk, returns to Desk, presents Scissors!)
                app.CompanionUi.OpenCozyPlayDrawer(1); // TabRps
                Assert.That(app.RpsActivityService.StartMatch(30f), Is.True);
                RpsRoundResult rpsRes = app.RpsActivityService.PlayChoice(
                    MiyukiHandSignKind.Paper,
                    forcedMiyukiChoice: MiyukiHandSignKind.Scissors,
                    skipCountdown: true);
                yield return new WaitForSeconds(0.20f);
                Assert.That(rpsRes.MiyukiMove, Is.EqualTo(MiyukiHandSignKind.Scissors));
                Assert.That(bridge.IsWalkingBetweenAnchors, Is.False, "RPS must cancel active room walk.");
                Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Desk));
                Assert.That(bridge.IsPresentingHandSign, Is.True);
                Assert.That(bridge.ActivePresentedHandSign, Is.EqualTo(MiyukiHandSignKind.Scissors));

                // 8. Doodle sketch (direct service-level DeskActivity mutual exclusion cancels RPS + clears hand sign!)
                app.DoodleActivityService.SetVlmUrlOverrideForTests(string.Empty);
                app.DoodleActivityService.StartSession("Cat", 60f);
                Assert.That(app.RpsActivityService.IsActive, Is.False, "Direct Doodle StartSession must cancel prior RPS match.");
                Assert.That(bridge.IsPresentingHandSign, Is.False, "Doodle must clear prior RPS hand sign.");
                Assert.That(bridge.HandPoseController.CurrentBlendWeight, Is.EqualTo(0f));
                app.CompanionUi.OpenCozyPlayDrawer(2); // TabDoodle
                app.DoodleActivityService.DrawSampleCozyDoodle("Cat");
                Task<DoodleGuessResult> doodleTask = app.DoodleActivityService.RequestGuessNowAsync();
                float dDeadline = Time.realtimeSinceStartup + 5f;
                while (!doodleTask.IsCompleted && Time.realtimeSinceStartup < dDeadline) yield return null;
                Assert.That(doodleTask.Result.GuessedLabel, Is.EqualTo("Cat"));

                // 9. RAG Trivia (direct service-level mutual exclusion cancels Doodle cleanly!)
                Assert.That(app.StudyTriviaService.StartBlitz(60f), Is.True);
                Assert.That(app.DoodleActivityService.IsActive, Is.False, "Direct RAG Trivia StartBlitz must stop prior Doodle session.");
                app.CompanionUi.OpenCozyPlayDrawer(3); // TabTrivia
                Assert.That(app.StudyTriviaService.CurrentCard, Is.Not.Null);
                app.StudyTriviaService.SubmitAnswer(app.StudyTriviaService.CurrentCard.answer);
                yield return new WaitForSeconds(0.12f);
                Assert.That(app.StudyTriviaService.IsActive, Is.True);

                // 10. Dance + Rhythm Cheer (Dance/RhythmCheer > Story > DeskActivity!)
                bridge.DanceController.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CrystalHoloStage, autoPlayMusic: false);
                app.CompanionUi.StartRhythmCheer(60f);
                for (int b = 1; b <= 6; b++)
                {
                    bridge.EvaluateRhythmCheerTap(beatFloatOverride: b + 0.01f, bpmOverride: bridge.DanceController.EffectiveBpm);
                }
                yield return new WaitForSeconds(0.18f);
                Assert.That(bridge.DanceController.IsDanceActive, Is.True);
                Assert.That(bridge.IsRhythmCheerActive, Is.True);
                Assert.That(app.StudyTriviaService.IsActive, Is.False, "Dance must cancel background RAG Trivia.");
                Assert.That(app.StoryController.StartEpisode("morning_desk_greeting"), Is.False, "Dance/RhythmCheer must block StoryEpisode.");
                Assert.That(bridge.BeginPropHandOff(InteractivePropKind.TeaCup), Is.False, "Dance/RhythmCheer must block prop hand-off.");
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));
                Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));
                Assert.That(bridge.IsPresentingHandSign, Is.False);

                // 11. GroupDance (GroupDance > Dance/RhythmCheer: exits solo Dance, stops Rhythm Cheer, blocks Story & DeskActivities!)
                var groupSlots = new List<GroupDancerSlot>
                {
                    new GroupDancerSlot { AvatarId = "miyuki_primary", DisplayName = "Shiba Miyuki", RenderStyleMode = AvatarRenderStyleMode.AnimeToon, OutfitId = MiyukiOutfitId.HonorUniform, HeightScale = 1.0f },
                    new GroupDancerSlot { AvatarId = "aria_co", DisplayName = "Aria", RenderStyleMode = AvatarRenderStyleMode.SemiRealisticPbr, OutfitId = MiyukiOutfitId.CrystalIdol, HeightScale = 0.98f }
                };
                var groupOpts = new GroupDanceLaunchOptions
                {
                    SquadCount = 2,
                    Formation = GroupFormationPreset.Triangle,
                    SyncPattern = GroupSyncPattern.Unison,
                    StageMode = DanceStageMode.CrystalHoloStage,
                    CameraMode = GroupCameraMode.WideFormation,
                    RoutineId = MiyukiDanceController.CrystalIdolStepId
                };
                Task<bool> gdTask = app.CharacterRosterService.Director.StartGroupDanceAsync(groupOpts, groupSlots);
                float gdDeadline = Time.realtimeSinceStartup + 10f;
                while (!gdTask.IsCompleted && Time.realtimeSinceStartup < gdDeadline) yield return null;
                Assert.That(gdTask.Result, Is.True, "GroupDance should launch cleanly.");
                yield return new WaitForSeconds(0.18f);

                Assert.That(bridge.IsGroupDanceActive, Is.True);
                Assert.That(bridge.DanceController.IsDanceActive, Is.False, "GroupDance must exit solo DanceController cleanly.");
                Assert.That(bridge.IsRhythmCheerActive, Is.False, "GroupDance must stop Rhythm Cheer cleanly.");
                Assert.That(app.StoryController.StartEpisode("morning_desk_greeting"), Is.False, "GroupDance must block StoryEpisode.");
                Assert.That(app.RpsActivityService.StartMatch(), Is.False, "GroupDance must block RPS.");
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));
                Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));
                Assert.That(bridge.IsPresentingHandSign, Is.False);

                // Stop GroupDance cleanly, re-arm RoomWalk + Prop + RPS, then enter Story AsmrHeadRest directly!
                app.CharacterRosterService.Director.StopGroupDance();
                yield return new WaitForSeconds(0.15f);
                Assert.That(bridge.IsGroupDanceActive, Is.False);

                // 12. Story AsmrHeadRest preempting active interactive play (Option 1 Visible-Hands ASMR invariance!)
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetActivity("SeatedIdle", syncCamera: false);
                bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window);
                app.CompanionUi.OpenCozyPlayDrawer(1);
                app.RpsActivityService.StartMatch(30f);
                yield return new WaitForSeconds(0.10f);
                Assert.That(app.StoryController.StartEpisode("late_night_asmr_rest"), Is.True);
                yield return new WaitForSeconds(0.22f);

                Assert.That(app.StoryController.IsStoryActive, Is.True);
                Assert.That(bridge.IsAsmrHeadRestActive, Is.True);
                Assert.That(app.RpsActivityService.IsActive, Is.False, "Story AsmrHeadRest must cancel active RPS.");
                Assert.That(app.CompanionUi.View.CozyActivitiesView.DrawerRoot.activeSelf, Is.False, "Play drawer must close during Story ASMR.");
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));
                Assert.That(bridge.InteractivePropController.CurrentIkWeight, Is.EqualTo(0f));
                Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));
                Assert.That(bridge.CursorToyController.CurrentReachWeight, Is.EqualTo(0f));
                Assert.That(bridge.TactilePlayController.IsHandReachActive, Is.False);
                Assert.That(bridge.TactilePlayController.CurrentHandReachWeight, Is.EqualTo(0f));
                Assert.That(bridge.IsPresentingHandSign, Is.False);
                Assert.That(bridge.HandPoseController.CurrentBlendWeight, Is.EqualTo(0f));
                Assert.That(bridge.IsRhythmCheerActive, Is.False);
                Assert.That(bridge.IsWalkingBetweenAnchors, Is.False);
                Assert.That(bridge.BeginPropHandOff(InteractivePropKind.TeaCup), Is.False, "AsmrHeadRest must reject prop hand-off.");
                Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window), Is.False, "AsmrHeadRest must reject room walking.");
                Assert.That(app.RpsActivityService.StartMatch(), Is.False, "Story ASMR must block RPS.");
                GameObject holoKb = FindDescendantGo(bridge.BackdropController != null ? bridge.BackdropController.transform : null, "HoloKeyboard");
                Assert.That(holoKb == null || !holoKb.activeInHierarchy, Is.True, "HoloKeyboard must stay hidden during Option 1 ASMR.");

                // 13. Transparent Overlay entered DIRECTLY from active Story ASMR (auto-dismisses Story & exits AsmrHeadRest!)
                app.WindowController.SetMode(DesktopWindowMode.Overlay);
                yield return new WaitForSeconds(0.18f);

                Assert.That(bridge.IsDesktopOverlayMode, Is.True);
                Assert.That(app.StoryController.IsStoryActive, Is.False, "Overlay mode must auto-dismiss active StoryEpisode.");
                Assert.That(bridge.IsAsmrHeadRestActive, Is.False, "Overlay mode must exit AsmrHeadRest so Miyuki doesn't lean on an invisible desk.");
                Assert.That(bridge.RoomNavigationController.IsDisabledForOverlay, Is.True);
                Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window), Is.False, "Overlay mode must disable room walking.");
                Assert.That(bridge.ClickableRoomObjectController.IsOverlayHidden, Is.True);
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));
                Assert.That(bridge.IsPresentingHandSign, Is.False);
                Assert.That(app.RpsActivityService.StartMatch(), Is.False, "Overlay mode must reject Desk RPS.");
                Assert.That(app.StudyTriviaService.StartBlitz(), Is.False, "Overlay mode must reject Desk Trivia.");
                Assert.That(app.StoryController.StartEpisode("morning_desk_greeting"), Is.False, "Overlay mode must block StoryEpisode.");

                // Also verify entering Overlay directly while Play Drawer is open + Prop active resets SpeechBubble & camera offset cleanly!
                app.WindowController.SetMode(DesktopWindowMode.Studio);
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetActivity("SeatedIdle", syncCamera: false);
                yield return new WaitForSeconds(0.10f);
                app.CompanionUi.OpenCozyPlayDrawer(1);
                yield return new WaitForSeconds(0.10f);
                app.WindowController.SetMode(DesktopWindowMode.Overlay);
                yield return new WaitForSeconds(0.14f);
                Assert.That(app.CompanionUi.View.CozyActivitiesView.DrawerRoot.activeSelf, Is.False, "Play drawer must close on Overlay transition.");
                Assert.That(app.CompanionUi.View.SpeechBubbleRect.anchoredPosition.x, Is.GreaterThan(-100f), "SpeechBubbleRect must not remain stranded at modal offset after Overlay transition.");

                // 14. Back to Studio Desk Idle (verify ZERO stuck IK, ZERO leaked props, ZERO hand signs, clean seated Desk!)
                app.WindowController.SetMode(DesktopWindowMode.Studio);
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetActivity("SeatedIdle", syncCamera: false);
                bridge.SetCameraPreset("Front Seated");
                yield return new WaitForSeconds(0.25f);

                Assert.That(bridge.IsDesktopOverlayMode, Is.False);
                Assert.That(bridge.IsSeatedMode, Is.True, "Miyuki must restore seated mode cleanly at Cozy Study Desk.");
                Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Desk));
                Assert.That(bridge.IsWalkingBetweenAnchors, Is.False);
                Assert.That(Vector3.Distance(bridge.AvatarRoot.transform.position, Vector3.zero), Is.LessThan(0.02f), "Avatar root must return cleanly to Desk origin.");

                // Assert zero stuck IK weights across all interactive controllers
                Assert.That(bridge.TactilePlayController.IsHandReachActive, Is.False);
                Assert.That(bridge.TactilePlayController.CurrentHandReachWeight, Is.EqualTo(0f));
                Assert.That(bridge.CursorToyController.ActiveToy, Is.EqualTo(CursorToyKind.None));
                Assert.That(bridge.CursorToyController.CurrentReachWeight, Is.EqualTo(0f));
                Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.False);
                Assert.That(bridge.InteractivePropController.ActiveProp, Is.EqualTo(InteractivePropKind.None));
                Assert.That(bridge.InteractivePropController.CurrentIkWeight, Is.EqualTo(0f));
                Assert.That(bridge.InteractivePropController.IsPropVisualVisible, Is.False);
                Assert.That(bridge.HandPoseController.IsActive, Is.False);
                Assert.That(bridge.HandPoseController.CurrentBlendWeight, Is.EqualTo(0f));
                Assert.That(bridge.IsRhythmCheerActive, Is.False);
                Assert.That(bridge.DanceController.IsDanceActive, Is.False);
                Assert.That(bridge.IsGroupDanceActive, Is.False);

                // Verify zero leaked attached prop GameObjects parented under LeftHand or RightHand!
                Assert.That(HasActiveInteractivePropChild(rightHand), Is.False, "RightHand must have zero leaked attached prop objects.");
                Assert.That(HasActiveInteractivePropChild(leftHand), Is.False, "LeftHand must have zero leaked attached prop objects.");
            }
            finally
            {
                app.CharacterRosterService?.Director?.StopGroupDance();
                bridge.StopRhythmCheerSession(emitSummary: false);
                bridge.DanceController?.ExitDanceMode();
                app.StoryController?.DismissStory();
                app.RpsActivityService?.CancelMatch();
                app.DoodleActivityService?.StopSession();
                app.StudyTriviaService?.StopBlitz();
                bridge.YieldLowerPriorityInteractiveStates(cancelRoomNav: true, releaseProp: true, clearToy: true, clearTactile: true, clearHandSign: true, stopRhythmCheer: true);
            }
        }

        private static bool HasActiveInteractivePropChild(Transform handBone)
        {
            if (handBone == null) return false;
            Transform[] descendants = handBone.GetComponentsInChildren<Transform>(includeInactive: false);
            for (int i = 0; i < descendants.Length; i++)
            {
                Transform tf = descendants[i];
                if (tf == null || tf == handBone) continue;
                if (tf.name.IndexOf("InteractiveProp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tf.name.StartsWith("Prop_", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static GameObject FindDescendantGo(Transform root, string targetName)
        {
            if (root == null) return null;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].name, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i].gameObject;
                }
            }
            return null;
        }
    }
}

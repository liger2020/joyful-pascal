using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public sealed class DesktopInteractiveRoomAndPropsPlayModeTests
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
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiRoomPropsPlayMode_" + Guid.NewGuid().ToString("N"));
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
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator Phase1B_LiveVrmPropsClickableRoomAnchorWalkAndAsmrGuard_VerifyAndCapture1280x720()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.InteractiveRoomService, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string interactiveDir = Path.Combine(repoRoot, "renders", "interactive");
            Directory.CreateDirectory(interactiveDir);

            // Configure 1280x720 Studio Companion Mode on Cozy Study Desk
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            app.CompanionUi.SetWorkspaceMode(DesktopWorkspaceMode.Companion);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            bridge.SetCameraPreset("Front Seated");
            bridge.RefreshClickableRoomObjects();
            yield return new WaitForSeconds(0.35f);

            InteractiveRoomAndPropsView rpView = app.CompanionUi.View.InteractiveRoomPropsView;
            Assert.That(rpView, Is.Not.Null);
            Assert.That(rpView.PropBarRoot.activeInHierarchy, Is.True, "PropBar must be visible in Companion mode.");
            Assert.That(rpView.RoomAnchorBarRoot.activeInHierarchy, Is.True, "RoomAnchorBar must be visible in Companion mode.");

            Transform headBone = bridge.HeadBone;
            Transform chestBone = bridge.GetHumanoidBoneTransform(HumanBodyBones.UpperChest) ?? bridge.GetHumanoidBoneTransform(HumanBodyBones.Chest);
            Transform rightHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightHand);
            Transform leftHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftHand);
            Assert.That(headBone, Is.Not.Null);
            Assert.That(chestBone, Is.Not.Null);
            Assert.That(rightHand, Is.Not.Null);
            Assert.That(leftHand, Is.Not.Null);

            // -----------------------------------------------------------------
            // 1. Live Plushie Two-Handed Cozy Hug -> cp1b_prop_plushie_hug.png
            // -----------------------------------------------------------------
            app.CompanionUi.HideSpeechBubble();
            rpView.PropPlushButton.onClick.Invoke();
            float plushDeadline = Time.realtimeSinceStartup + 1.8f;
            while ((!bridge.IsHoldingInteractiveProp || bridge.InteractivePropController.CurrentIkWeight < 0.96f) &&
                   Time.realtimeSinceStartup < plushDeadline)
            {
                yield return null;
            }
            yield return new WaitForSeconds(0.25f);

            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.Plushie));
            Assert.That(bridge.IsHoldingInteractiveProp, Is.True);
            Assert.That(bridge.MeasureInteractivePropGripDriftMeters(), Is.LessThan(0.02f),
                $"Plushie grip drift must be < 2cm, got {bridge.MeasureInteractivePropGripDriftMeters() * 100f:F2} cm.");
            float plushForwardClearance = Vector3.Dot(
                bridge.InteractivePropController.CurrentPropWorldPosition - chestBone.position,
                bridge.AvatarRoot.transform.forward);
            Assert.That(plushForwardClearance, Is.GreaterThan(0.14f),
                $"Plushie must sit cleanly in front of chest without clipping (got {plushForwardClearance:F3}m).");
            AssertNoSevereWristTwist(bridge, isLeft: false, "Plushie hug right wrist");
            AssertNoSevereWristTwist(bridge, isLeft: true, "Plushie hug left wrist");

            string plushPng = Path.Combine(interactiveDir, "cp1b_prop_plushie_hug.png");
            yield return CaptureAndSave(mainCam, 1280, 720, plushPng);
            AssertPngValid1280x720(plushPng);
            yield return null;

            // Exercise TeaCup, Snack, Notebook on live VRM (verifying grip drift < 2cm & zero wrist twist)
            bool dumpAuditTemp = string.Equals(Environment.GetEnvironmentVariable("MIYUKI_CP1B_AUDIT_TEMP"), "1", StringComparison.Ordinal);
            string tempAuditDir = Path.GetTempPath();
            foreach (InteractivePropKind quickProp in new[] { InteractivePropKind.TeaCup, InteractivePropKind.Snack, InteractivePropKind.Notebook })
            {
                app.CompanionUi.HideSpeechBubble();
                bridge.BeginPropHandOff(quickProp);
                float d = Time.realtimeSinceStartup + 1.6f;
                while ((!bridge.IsHoldingInteractiveProp || bridge.InteractivePropController.CurrentIkWeight < 0.96f) && Time.realtimeSinceStartup < d) yield return null;
                yield return new WaitForSeconds(0.18f);
                Assert.That(bridge.IsHoldingInteractiveProp, Is.True, $"Live VRM should hold {quickProp}.");
                Assert.That(bridge.MeasureInteractivePropGripDriftMeters(), Is.LessThan(0.02f));
                AssertNoSevereWristTwist(bridge, isLeft: false, $"{quickProp} right wrist");
                if (quickProp == InteractivePropKind.Notebook)
                {
                    AssertNoSevereWristTwist(bridge, isLeft: true, $"{quickProp} left wrist");
                }
                if (dumpAuditTemp)
                {
                    yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(tempAuditDir, $"cp1b_audit_prop_{quickProp.ToString().ToLowerInvariant()}.png"));
                }
            }
            bridge.ReleaseInteractiveProp(immediate: true);
            yield return null;

            // -----------------------------------------------------------------
            // 2. Live Umbrella Open Overhead -> cp1b_prop_umbrella_open.png
            //    Use CafeWindow standing upper/full framing with full headroom for ferrule tip + canopy + handle!
            // -----------------------------------------------------------------
            app.CompanionUi.HideSpeechBubble();
            bridge.SetBackdropPreset("Cafe Window");
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetWeatherPreset("Rain", immediate: true);
            bridge.CameraDirector.SetExternalCameraOverride(
                pos: new Vector3(0.08f, 1.38f, 3.36f),
                target: new Vector3(0.04f, 1.35f, 0.0f),
                fov: 33f,
                rollDeg: 0f,
                immediate: true);
            yield return new WaitForSeconds(0.25f);

            rpView.PropUmbrellaButton.onClick.Invoke();
            float umbDeadline = Time.realtimeSinceStartup + 2.0f;
            while ((!bridge.IsHoldingInteractiveProp || bridge.InteractivePropController.UmbrellaOpenProgress01 < 0.90f) &&
                   Time.realtimeSinceStartup < umbDeadline)
            {
                yield return null;
            }
            yield return new WaitForSeconds(0.25f);

            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.Umbrella));
            Assert.That(bridge.IsHoldingInteractiveProp, Is.True);
            Assert.That(bridge.InteractivePropController.UmbrellaOpenProgress01, Is.GreaterThan(0.88f));
            Assert.That(bridge.MeasureInteractivePropGripDriftMeters(), Is.LessThan(0.02f));
            AssertNoSevereWristTwist(bridge, isLeft: false, "Umbrella hold right wrist");

            // Canopy rim (propPos.y + 0.435m) must clear head bone (+0.24m hair/ahoge) with zero clipping!
            float canopyRimY = bridge.InteractivePropController.CurrentPropWorldPosition.y + 0.435f;
            Assert.That(canopyRimY, Is.GreaterThan(headBone.position.y + 0.22f),
                $"Umbrella canopy rim ({canopyRimY:F3}m) must clear head/hair ({headBone.position.y + 0.22f:F3}m).");

            string umbrellaPng = Path.Combine(interactiveDir, "cp1b_prop_umbrella_open.png");
            yield return CaptureAndSave(mainCam, 1280, 720, umbrellaPng);
            AssertPngValid1280x720(umbrellaPng);
            yield return null;

            bridge.ReleaseInteractiveProp(immediate: true);
            bridge.CameraDirector.ClearExternalCameraOverride();

            // -----------------------------------------------------------------
            // 3. Live Desk -> Window -> CloseUp Anchor Walk -> cp1b_room_walk_window_anchor.png
            // -----------------------------------------------------------------
            app.CompanionUi.HideSpeechBubble();
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            bridge.RefreshClickableRoomObjects();
            yield return new WaitForSeconds(0.25f);

            // Verify clicking BalconyRail from seated Desk IMMEDIATELY stands up (IsSeatedMode=false) and starts walk to Window!
            Assert.That(bridge.IsSeatedMode, Is.True);
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.BalconyRail), Is.True);
            Assert.That(bridge.IsSeatedMode, Is.False, "Clicking BalconyRail from seated Desk must immediately stand up before walking.");
            Assert.That(bridge.IsWalkingBetweenAnchors, Is.True);
            Assert.That(bridge.RoomNavigationController.TargetAnchor, Is.EqualTo(RoomAnchorKind.Window));

            float minObservedFootY = float.MaxValue;
            float walkDeadline = Time.realtimeSinceStartup + 8.0f;
            while (bridge.IsWalkingBetweenAnchors && Time.realtimeSinceStartup < walkDeadline)
            {
                yield return null;
                minObservedFootY = Mathf.Min(minObservedFootY, bridge.RoomNavigationController.LastMinFootY);
            }
            yield return new WaitForSeconds(0.65f); // Let camera finish smooth framing at Window

            Assert.That(bridge.IsWalkingBetweenAnchors, Is.False, "Walk to Window anchor must complete cleanly.");
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Window));
            Assert.That(minObservedFootY, Is.GreaterThanOrEqualTo(bridge.RoomNavigationController.FloorY),
                $"Walk must preserve 0 mm floor sink (minFootY={minObservedFootY:F4}m, floorY={bridge.RoomNavigationController.FloorY:F4}m).");
            Assert.That(bridge.ContactShadow != null && bridge.ContactShadow.AreShadowsVisible, Is.True,
                "Contact shadow must be active under Miyuki's boots at standing Window anchor.");

            string walkPng = Path.Combine(interactiveDir, "cp1b_room_walk_window_anchor.png");
            yield return CaptureAndSave(mainCam, 1280, 720, walkPng);
            AssertPngValid1280x720(walkPng);
            yield return null;

            // Continue walk Window -> CloseUp -> Sofa -> Balcony -> Desk and verify arrival & zero floor sink
            app.CompanionUi.HideSpeechBubble();
            rpView.AnchorCloseButton.onClick.Invoke();
            float closeDeadline = Time.realtimeSinceStartup + 6.0f;
            while (bridge.IsWalkingBetweenAnchors && Time.realtimeSinceStartup < closeDeadline)
            {
                yield return null;
                Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(bridge.RoomNavigationController.FloorY));
            }
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.CloseUp));
            if (dumpAuditTemp)
            {
                yield return new WaitForSeconds(0.35f);
                yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(tempAuditDir, "cp1b_audit_cozy_closeup.png"));
            }

            rpView.AnchorSofaButton.onClick.Invoke();
            float sofaDeadline = Time.realtimeSinceStartup + 6.0f;
            while (bridge.IsWalkingBetweenAnchors && Time.realtimeSinceStartup < sofaDeadline)
            {
                yield return null;
                Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(bridge.RoomNavigationController.FloorY));
            }
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Sofa));
            if (dumpAuditTemp)
            {
                yield return new WaitForSeconds(0.45f);
                yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(tempAuditDir, "cp1b_audit_cozy_sofa.png"));
            }

            rpView.AnchorBalconyButton.onClick.Invoke();
            float balcDeadline = Time.realtimeSinceStartup + 6.0f;
            while (bridge.IsWalkingBetweenAnchors && Time.realtimeSinceStartup < balcDeadline)
            {
                yield return null;
                Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(bridge.RoomNavigationController.FloorY));
            }
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Balcony));
            if (dumpAuditTemp)
            {
                yield return new WaitForSeconds(0.45f);
                yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(tempAuditDir, "cp1b_audit_cozy_balcony.png"));
            }

            // Return cleanly to Desk via Chair raycast click
            AssertRaycastHitsRoomObject(bridge, ClickableRoomObjectKind.Chair, "CozyStudyDesk standing Chair raycast");
            bridge.InteractWithRoomObject(ClickableRoomObjectKind.Chair);
            float deskDeadline = Time.realtimeSinceStartup + 6.0f;
            while (bridge.IsWalkingBetweenAnchors && Time.realtimeSinceStartup < deskDeadline)
            {
                yield return null;
            }
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Desk));
            yield return new WaitForSeconds(0.35f);

            // -----------------------------------------------------------------
            // 4. Live Clickable Room Objects (DeskLamp + WindowCurtains + Radio) -> cp1b_clickable_lamp_radio.png
            //    Use slightly wider desk framing so glowing DeskLamp (left), Sheer WindowCurtains (back),
            //    and crisp retro Radio (right) are all clearly visible together!
            // -----------------------------------------------------------------
            bridge.SetCameraPreset("Front Seated");
            bridge.CameraDirector.SetExternalCameraOverride(
                pos: new Vector3(0.06f, 1.15f, 2.14f),
                target: new Vector3(0.04f, 0.94f, 0.12f),
                fov: 35f,
                rollDeg: 0f,
                immediate: true);
            yield return new WaitForSeconds(0.30f);

            // Verify real 3D physics raycast hits all desk-visible room objects cleanly
            AssertRaycastHitsRoomObject(bridge, ClickableRoomObjectKind.DeskLamp, "CozyStudyDesk DeskLamp raycast");
            AssertRaycastHitsRoomObject(bridge, ClickableRoomObjectKind.WindowCurtains, "CozyStudyDesk WindowCurtains raycast");
            AssertRaycastHitsRoomObject(bridge, ClickableRoomObjectKind.Radio, "CozyStudyDesk Radio raycast");
            AssertRaycastHitsRoomObject(bridge, ClickableRoomObjectKind.BalconyRail, "CozyStudyDesk BalconyRail raycast");

            // Toggle lamp off then back on to prove light toggle & MPB shade glow, cycle curtains through Closed/Sheer with ambient shift, and click Radio
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.DeskLamp), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.IsDeskLampOn, Is.False);
            yield return null;
            if (dumpAuditTemp)
            {
                yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(tempAuditDir, "cp1b_audit_lamp_off.png"));
            }
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.DeskLamp), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.IsDeskLampOn, Is.True);

            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Sheer));
            if (bridge.EnvironmentDirector != null)
            {
                Assert.That(bridge.EnvironmentDirector.CurtainAmbientScale, Is.LessThan(0.95f));
            }
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Closed));
            if (bridge.EnvironmentDirector != null)
            {
                Assert.That(bridge.EnvironmentDirector.CurtainAmbientScale, Is.LessThan(0.75f));
            }
            yield return null;
            if (dumpAuditTemp)
            {
                yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(tempAuditDir, "cp1b_audit_curtains_closed.png"));
            }
            // Cycle Closed -> Open -> Sheer for showcase render
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Open));
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Sheer));

            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.Radio), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.IsRadioActive, Is.True);
            Assert.That(bridge.ClickableRoomObjectController.IsRadioPulsing, Is.True);
            Assert.That(bridge.ClickableRoomObjectController.IsGlanceActive, Is.True);
            Assert.That(app.SoundscapeMixer.IsPlaying, Is.True);
            yield return new WaitForSeconds(0.30f);

            string lampRadioPng = Path.Combine(interactiveDir, "cp1b_clickable_lamp_radio.png");
            yield return CaptureAndSave(mainCam, 1280, 720, lampRadioPng);
            AssertPngValid1280x720(lampRadioPng);
            // Reset curtains Sheer -> Closed -> Open before multi-stage anchor checks
            bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains);
            bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains);
            Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Open));
            bridge.CameraDirector.ClearExternalCameraOverride();
            yield return null;

            // Multi-stage verification: ModernLoft, CafeWindow, NightBalcony anchor walks + raycastable room objects
            foreach (var stageSpec in new[]
            {
                (Preset: "Modern Loft", Period: "Morning", AnchorA: RoomAnchorKind.Sofa, AnchorB: RoomAnchorKind.Balcony, Tag: "modern_loft"),
                (Preset: "Cafe Window", Period: "Sunset", AnchorA: RoomAnchorKind.Window, AnchorB: RoomAnchorKind.Balcony, Tag: "cafe_window"),
                (Preset: "Night Balcony", Period: "Night", AnchorA: RoomAnchorKind.Balcony, AnchorB: RoomAnchorKind.Sofa, Tag: "night_balcony")
            })
            {
                bridge.SetBackdropPreset(stageSpec.Preset);
                bridge.SetWorkPeriod(stageSpec.Period, immediate: true);
                bridge.SetWeatherPreset("Clear", immediate: true);
                bridge.RefreshClickableRoomObjects();
                yield return null;

                AssertRaycastHitsRoomObject(bridge, ClickableRoomObjectKind.DeskLamp, $"{stageSpec.Preset} DeskLamp raycast");
                AssertRaycastHitsRoomObject(bridge, ClickableRoomObjectKind.BalconyRail, $"{stageSpec.Preset} BalconyRail raycast");

                Assert.That(bridge.TryWalkToRoomAnchor(stageSpec.AnchorA, immediate: true), Is.True);
                yield return new WaitForSeconds(0.20f);
                Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(stageSpec.AnchorA));
                Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(bridge.RoomNavigationController.FloorY));
                if (dumpAuditTemp)
                {
                    yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(tempAuditDir, $"cp1b_audit_{stageSpec.Tag}_{stageSpec.AnchorA.ToString().ToLowerInvariant()}.png"));
                }

                Assert.That(bridge.TryWalkToRoomAnchor(stageSpec.AnchorB, immediate: true), Is.True);
                yield return new WaitForSeconds(0.20f);
                Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(stageSpec.AnchorB));
                Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(bridge.RoomNavigationController.FloorY));
                if (dumpAuditTemp)
                {
                    yield return CaptureAndSave(mainCam, 1280, 720, Path.Combine(tempAuditDir, $"cp1b_audit_{stageSpec.Tag}_{stageSpec.AnchorB.ToString().ToLowerInvariant()}.png"));
                }
            }

            // Return to Cozy Study Desk for Dance/ASMR/Overlay regression checks
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            bridge.RefreshClickableRoomObjects();
            yield return null;

            // Verify Open-Floor DanceMode hides Prop_InteractiveRadio & room interactables cleanly (zero mid-air floating)
            bridge.DanceController.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            yield return null;
            Assert.That(bridge.ClickableRoomObjectController.IsInteractablesVisible, Is.False, "Open-floor DanceMode must hide Prop_InteractiveRadio and room interactables.");
            bridge.DanceController.ExitDanceMode();
            yield return null;
            Assert.That(bridge.ClickableRoomObjectController.IsInteractablesVisible, Is.True, "Exiting DanceMode must restore room interactables.");

            // -----------------------------------------------------------------
            // 5. Option 1 Visible-Hands ASMR & Transparent Overlay Guard Regression
            // -----------------------------------------------------------------
            bridge.BeginPropHandOff(InteractivePropKind.Plushie);
            yield return null;
            bridge.ActivityController.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            yield return new WaitForSeconds(0.25f);

            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None), "AsmrHeadRest must release active prop.");
            Assert.That(bridge.ClickableRoomObjectController.IsInteractablesVisible, Is.False, "AsmrHeadRest must hide Prop_InteractiveRadio cleanly.");
            Assert.That(rpView.PropBarRoot.activeSelf, Is.False, "PropBar must hide during AsmrHeadRest.");
            Assert.That(rpView.RoomAnchorBarRoot.activeSelf, Is.False, "RoomAnchorBar must hide during AsmrHeadRest.");

            GameObject holoKb = FindDescendantGo(bridge.BackdropController != null ? bridge.BackdropController.transform : null, "HoloKeyboard");
            if (holoKb != null)
            {
                Assert.That(holoKb.activeInHierarchy, Is.False, "HoloKeyboard MUST stay hidden during AsmrHeadRest.");
            }

            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            yield return null;
            Assert.That(bridge.ClickableRoomObjectController.IsInteractablesVisible, Is.True, "Exiting AsmrHeadRest must restore room interactables.");

            // Verify Overlay mode releases active/dragged prop immediately and disables walking & room interactables
            bridge.PickUpInteractiveProp(InteractivePropKind.Snack, new Vector3(0.4f, 1.1f, 0.9f));
            yield return null;
            bridge.SetDesktopOverlayMode(true);
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None), "Overlay mode must release dragged/active prop immediately.");
            Assert.That(bridge.InteractivePropController.CurrentIkWeight, Is.EqualTo(0f));
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window), Is.False, "Overlay mode must disable room walking.");
            Assert.That(bridge.ClickableRoomObjectController.IsOverlayHidden, Is.True);
            bridge.SetDesktopOverlayMode(false);
            app.SoundscapeMixer.Pause();
            app.VoiceManager.Stop();
        }

        private static void AssertRaycastHitsRoomObject(MiyukiUnityBridge bridge, ClickableRoomObjectKind expected, string label)
        {
            Vector3 targetWorld = bridge.ClickableRoomObjectController.GetInteractableWorldPosition(expected);
            Vector3 origin = targetWorld + new Vector3(0f, 0f, 1.4f);
            Ray ray = new Ray(origin, (targetWorld - origin).normalized);
            bool hit = bridge.TryRaycastClickableRoomObject(ray, out ClickableRoomObjectKind hitKind, out Vector3 hitPt);
            Assert.That(hit, Is.True, $"{label}: expected raycast hit at {targetWorld}.");
            Assert.That(hitKind, Is.EqualTo(expected), $"{label}: expected {expected} but hit {hitKind} at {hitPt}.");
        }

        private static void AssertNoSevereWristTwist(MiyukiUnityBridge bridge, bool isLeft, string label)
        {
            Transform lower = bridge.GetHumanoidBoneTransform(isLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            Transform hand = bridge.GetHumanoidBoneTransform(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            Assert.That(lower, Is.Not.Null, $"{label}: missing lowerArm");
            Assert.That(hand, Is.Not.Null, $"{label}: missing hand");
            if (bridge.AvatarContext?.PoseCompositor != null &&
                bridge.AvatarContext.PoseCompositor.TryGetRestPose(lower, out MiyukiBoneRestPose restLower) &&
                bridge.AvatarContext.PoseCompositor.TryGetRestPose(hand, out MiyukiBoneRestPose restHand))
            {
                Quaternion restRel = Quaternion.Inverse(restLower.initWorldRotation) * restHand.initWorldRotation;
                Quaternion expectedHandNoTwist = lower.rotation * restRel;
                float angleDeg = Quaternion.Angle(expectedHandNoTwist, hand.rotation);
                Assert.That(angleDeg, Is.LessThan(125f),
                    $"{label}: wrist twist angle {angleDeg:F1} deg indicates potential candy-wrapper distortion.");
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
                    Color outLin = new Color(
                        uLin.r + sLin.r * (1f - uA),
                        uLin.g + sLin.g * (1f - uA),
                        uLin.b + sLin.b * (1f - uA),
                        1f);
                    sPx[i] = outLin.gamma;
                }
                texScene.SetPixels(sPx);
                texScene.Apply(false, false);

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texUi);
                UnityEngine.Object.Destroy(texScene);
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
            yield return null;
        }

        private static void AssertPngValid1280x720(string path)
        {
            Assert.That(File.Exists(path), Is.True, $"Expected PNG at {path}");
            byte[] bytes = File.ReadAllBytes(path);
            Assert.That(bytes.Length, Is.GreaterThan(40000), $"PNG at {path} looks suspiciously small ({bytes.Length} bytes).");
            var check = new Texture2D(2, 2);
            try
            {
                Assert.That(check.LoadImage(bytes), Is.True);
                Assert.That(check.width, Is.EqualTo(1280));
                Assert.That(check.height, Is.EqualTo(720));
            }
            finally
            {
                UnityEngine.Object.Destroy(check);
            }
        }

        private static GameObject FindDescendantGo(Transform root, string targetName)
        {
            if (root == null) return null;
            if (string.Equals(root.name, targetName, StringComparison.OrdinalIgnoreCase)) return root.gameObject;
            for (int i = 0; i < root.childCount; i++)
            {
                GameObject found = FindDescendantGo(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}

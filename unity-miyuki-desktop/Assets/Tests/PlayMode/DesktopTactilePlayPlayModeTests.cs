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
    public sealed class DesktopTactilePlayPlayModeTests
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
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiTactilePlayMode_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator Phase1A_LiveVrmTactileTouchHandIkFireflyToyAndAsmrRegression_VerifyAndCapture1280x720()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.TactileReactionService, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string interactiveDir = Path.Combine(repoRoot, "renders", "interactive");
            string rendersDir = Path.Combine(repoRoot, "renders");
            Directory.CreateDirectory(interactiveDir);
            Directory.CreateDirectory(rendersDir);

            // Configure 1280x720 Studio Companion Mode on Cozy Study Desk
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            app.CompanionUi.SetWorkspaceMode(DesktopWorkspaceMode.Companion);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            bridge.SetCameraPreset("Front Seated");
            yield return new WaitForSeconds(0.35f);

            Transform headBone = bridge.HeadBone;
            Transform rightHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightHand);
            Transform leftHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftHand);
            Transform rightShoulder = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightUpperArm);
            Assert.That(headBone, Is.Not.Null);
            Assert.That(rightHand, Is.Not.Null);
            Assert.That(leftHand, Is.Not.Null);
            Assert.That(rightShoulder, Is.Not.Null);

            // -----------------------------------------------------------------
            // 1. Multi-Zone Classification + Cheek Poke Blush + Shy Lean-Away
            //    + Capture cp1a_cheek_poke_blush.png
            // -----------------------------------------------------------------
            Quaternion headFrame = bridge.AvatarContext?.PoseCompositor != null &&
                                   bridge.AvatarContext.PoseCompositor.TryGetRestPose(headBone, out MiyukiBoneRestPose headRest)
                ? Quaternion.Normalize(headBone.rotation * Quaternion.Inverse(headRest.initWorldRotation))
                : bridge.AvatarRoot.transform.rotation;

            Vector3 headCrownWorld = headBone.position + headFrame * new Vector3(0f, 0.082f, 0.03f);
            Vector3 cheekWorld = headBone.position + headFrame * new Vector3(-0.045f, 0.012f, 0.105f);
            Vector3 cheekRightWorld = headBone.position + headFrame * new Vector3(0.045f, 0.012f, 0.105f);
            Vector3 noseWorld = headBone.position + headFrame * new Vector3(0f, 0.026f, 0.110f);
            Vector3 hairWorld = headBone.position + headFrame * new Vector3(0.115f, 0.035f, 0f);

            Assert.That(bridge.ClassifyTouchZone(headCrownWorld, "HeadHitCollider"), Is.EqualTo(TouchZoneKind.Headpat));
            Assert.That(bridge.ClassifyTouchZone(cheekWorld, "HeadHitCollider"), Is.EqualTo(TouchZoneKind.CheekLeft));
            Assert.That(bridge.ClassifyTouchZone(cheekRightWorld, "HeadHitCollider"), Is.EqualTo(TouchZoneKind.CheekRight));
            Assert.That(bridge.ClassifyTouchZone(noseWorld, "HeadHitCollider"), Is.EqualTo(TouchZoneKind.NoseBoop));
            Assert.That(bridge.ClassifyTouchZone(hairWorld, "HeadHitCollider"), Is.EqualTo(TouchZoneKind.HairRibbon));

            // Keep Front Seated portrait framing (never "face" while seated, which maps to DeskHeadRestAsmr)
            bridge.SetCameraPreset("Front Seated");
            yield return new WaitForSeconds(0.20f);

            bridge.TriggerTouchZone(TouchZoneKind.CheekLeft, cheekWorld);
            app.TactileReactionService.TriggerZoneReaction(TouchZoneKind.CheekLeft);
            yield return new WaitForSeconds(0.28f);

            Assert.That(bridge.TactilePlayController.ActiveCheekBlushWeight, Is.GreaterThan(0.60f), "Cheek poke must drive prominent cheekBlush.");
            Assert.That(bridge.TactilePlayController.ActiveHeadAdditiveEulerDeg.y, Is.GreaterThan(5f), "CheekLeft poke must lean head away.");
            string cheekPng = Path.Combine(interactiveDir, "cp1a_cheek_poke_blush.png");
            yield return CaptureAndSave(mainCam, 1280, 720, cheekPng);
            AssertPngValid1280x720(cheekPng);

            // Flush the synchronous PNG-encode frame stall before timing NoseBoop stage 1
            yield return null;

            // Quick NoseBoop + HairRibbon runtime reaction checks
            bridge.TriggerTouchZone(TouchZoneKind.NoseBoop, noseWorld);
            float noseDeadline = Time.realtimeSinceStartup + 0.80f;
            float peakSurprised = 0f;
            while (peakSurprised <= 0.45f && Time.realtimeSinceStartup < noseDeadline)
            {
                yield return null;
                peakSurprised = Mathf.Max(peakSurprised, bridge.TactilePlayController.ActiveSurprisedBoost);
            }
            Assert.That(peakSurprised, Is.GreaterThan(0.45f), "NoseBoop must trigger surprised stage-1 reaction.");

            bridge.TriggerTouchZone(TouchZoneKind.HairRibbon, hairWorld, new Vector2(0.7f, 0.1f), isDragging: true);
            yield return null;
            yield return null;
            Assert.That(bridge.TactilePlayController.IsHairBrushingActive, Is.True);

            // -----------------------------------------------------------------
            // 2. Hand High-Five 2-Bone IK Reach + Live Palm Orientation Verification
            //    + Capture cp1a_hand_highfive_ik.png (+ QA HandLeft capture to TEMP)
            // -----------------------------------------------------------------
            app.CompanionUi.HideSpeechBubble();
            bridge.SetCameraPreset("Front Seated");
            yield return new WaitForSeconds(0.40f);

            Vector3 highFiveTarget = rightShoulder.position + bridge.AvatarRoot.transform.TransformVector(new Vector3(0.12f, 0.11f, 0.30f));
            bridge.SetHandReachTarget(highFiveTarget, active: true, holdHand: false, preferredHand: TouchZoneKind.HandRight);
            yield return new WaitForSeconds(0.42f);

            Assert.That(bridge.TactilePlayController.IsHandReachActive, Is.True);
            Assert.That(bridge.TactilePlayController.LastHandReachErrorMeters, Is.LessThan(0.025f),
                $"Live VRM 2-bone IK hand reach error must be < 2.5 cm, got {bridge.TactilePlayController.LastHandReachErrorMeters * 100f:F2} cm.");
            Assert.That(rightHand.position.y, Is.GreaterThan(0.92f), "Right hand must lift cleanly above desk for high-five.");
            AssertLivePalmFacingForwardAndUp(bridge, isLeft: false, "Right-hand high-five");

            string highFivePng = Path.Combine(interactiveDir, "cp1a_hand_highfive_ik.png");
            yield return CaptureAndSave(mainCam, 1280, 720, highFivePng);
            AssertPngValid1280x720(highFivePng);

            // Also verify Left-hand high-five palm orientation & 2-bone IK accuracy on live VRM
            Transform leftShoulder = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperArm);
            Assert.That(leftShoulder, Is.Not.Null);
            Vector3 leftHighFiveTarget = leftShoulder.position + bridge.AvatarRoot.transform.TransformVector(new Vector3(-0.12f, 0.11f, 0.30f));
            bridge.SetHandReachTarget(leftHighFiveTarget, active: true, holdHand: false, preferredHand: TouchZoneKind.HandLeft);
            yield return new WaitForSeconds(0.42f);
            Assert.That(bridge.TactilePlayController.LastHandReachErrorMeters, Is.LessThan(0.025f),
                $"Live VRM Left-hand 2-bone IK error must be < 2.5 cm, got {bridge.TactilePlayController.LastHandReachErrorMeters * 100f:F2} cm.");
            AssertLivePalmFacingForwardAndUp(bridge, isLeft: true, "Left-hand high-five");

            bridge.SetHandReachTarget(Vector3.zero, active: false);
            yield return new WaitForSeconds(0.45f);
            Assert.That(bridge.TactilePlayController.IsHoldingHand, Is.False);
            Assert.That(bridge.TactilePlayController.IsHandReachActive, Is.False);

            // -----------------------------------------------------------------
            // 3. Glowing Firefly Cursor Toy + Companion UI Pill + Capture cp1a_firefly_toy_track.png
            // -----------------------------------------------------------------
            StudioWorkspaceModeView mv = app.CompanionUi.View.WorkspaceModeView;
            Assert.That(mv.ToyBarRoot.activeInHierarchy, Is.True, "Companion Toy selector bar must be visible in Companion mode.");

            int catchCount = 0;
            bridge.OnCursorToyCaught += (_, _, count) => catchCount = count;

            mv.ToyFireflyButton.onClick.Invoke();
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.GlowingFirefly));
            Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.True);

            // Hover firefly at ~0.565m from shoulder (inside 0.64m reach trigger, >9.5cm beyond max arm length so she stretches fully without catching yet)
            Vector3 fireflyHover = rightShoulder.position + bridge.AvatarRoot.transform.TransformVector(new Vector3(0.23f, 0.16f, 0.49f));
            bridge.UpdateCursorToyWorldPosition(fireflyHover);
            float reachDeadline = Time.realtimeSinceStartup + 1.60f;
            while (bridge.CursorToyController.CurrentReachWeight < 0.96f && catchCount == 0 && Time.realtimeSinceStartup < reachDeadline)
            {
                bridge.UpdateCursorToyWorldPosition(fireflyHover);
                yield return null;
            }

            Assert.That(bridge.IkController.ikActive, Is.True, "Miyuki must actively track GlowingFirefly with Look-At.");
            Assert.That(bridge.CursorToyController.CurrentReachWeight, Is.GreaterThanOrEqualTo(0.92f),
                $"Miyuki should stretch fully toward the hovering firefly (got reachWeight={bridge.CursorToyController.CurrentReachWeight:F2}).");
            AssertLivePalmFacingForwardAndUp(bridge, isLeft: bridge.CursorToyController.IsUsingLeftArm, "Firefly toy reach");

            string fireflyPng = Path.Combine(interactiveDir, "cp1a_firefly_toy_track.png");
            yield return CaptureAndSave(mainCam, 1280, 720, fireflyPng);
            AssertPngValid1280x720(fireflyPng);

            // Bring firefly closer so playful catch + sparkle burst triggers cleanly
            Vector3 fireflyCatchPos = rightShoulder.position + bridge.AvatarRoot.transform.TransformVector(new Vector3(0.11f, 0.14f, 0.31f));
            float catchDeadline = Time.realtimeSinceStartup + 1.4f;
            while (catchCount == 0 && Time.realtimeSinceStartup < catchDeadline)
            {
                bridge.UpdateCursorToyWorldPosition(fireflyCatchPos);
                yield return null;
            }
            Assert.That(catchCount, Is.GreaterThanOrEqualTo(1), "Expected live VRM Miyuki to catch the GlowingFirefly toy.");

            // Verify PaperPlane and FloatingPen live activation & tracking
            mv.ToyPlaneButton.onClick.Invoke();
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.PaperPlane));
            Assert.That(bridge.CursorToyController.PaperPlaneMesh, Is.Not.Null);
            Vector3 planePos = rightShoulder.position + bridge.AvatarRoot.transform.TransformVector(new Vector3(0.22f, 0.15f, 0.48f));
            bridge.UpdateCursorToyWorldPosition(planePos);
            yield return new WaitForSeconds(0.15f);
            Assert.That(bridge.IkController.ikActive, Is.True);

            mv.ToyPenButton.onClick.Invoke();
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.FloatingPen));
            bridge.UpdateCursorToyWorldPosition(planePos);
            yield return new WaitForSeconds(0.15f);
            Assert.That(bridge.IkController.ikActive, Is.True);

            // Verify auto-clear on DanceMode
            bridge.DanceController.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            yield return null;
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None), "DanceMode must auto-clear active cursor toy.");
            Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.False);
            bridge.DanceController.ExitDanceMode();
            yield return new WaitForSeconds(0.20f);

            // -----------------------------------------------------------------
            // 4. Option 1 Visible-Hands ASMR Regression Check + phase6_story_asmr_closeup.png
            // -----------------------------------------------------------------
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetActiveCursorToy(CursorToyKind.GlowingFirefly);
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.GlowingFirefly));

            app.CompanionUi.HideSpeechBubble();
            app.CompanionUi.CloseAllDrawers();
            app.StoryController.StartEpisode("late_night_asmr_rest");
            app.CompanionUi.ShowAsmrHeadphonesToast(true, autoHide: false);
            bridge.EnvironmentDirector?.SetWorkPeriod(WorkPeriod.Night, immediate: true);
            bridge.EnvironmentDirector?.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
            bridge.SetCameraPreset("Desk Head-Rest ASMR Close-Up");
            bridge.ActivityController.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            yield return new WaitForSeconds(0.65f);

            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None), "AsmrHeadRest must auto-clear active cursor toy.");
            Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.False);
            Assert.That(mv.ToyBarRoot.activeSelf, Is.False, "Companion Toy selector bar must hide during AsmrHeadRest/Story.");

            GameObject holoKb = FindDescendantGo(bridge.BackdropController != null ? bridge.BackdropController.transform : null, "HoloKeyboard");
            if (holoKb != null)
            {
                Assert.That(holoKb.activeInHierarchy, Is.False, "HoloKeyboard MUST remain hidden during AsmrHeadRest.");
            }

            // Resting-limb sway locked during live speech & hand reach suppressed
            Vector3 handLBeforeSpeech = leftHand.position;
            Vector3 handRBeforeSpeech = rightHand.position;
            bridge.SetSpeaking(true);
            bridge.SetHandReachTarget(headBone.position + Vector3.forward * 0.25f, active: true);
            yield return new WaitForSeconds(0.25f);
            Assert.That(bridge.TactilePlayController.IsHandReachActive, Is.False, "Hand reach IK must stay suppressed during AsmrHeadRest.");
            Assert.That(Vector3.Distance(leftHand.position, handLBeforeSpeech), Is.LessThan(0.018f), "Left resting hand must remain locked during live ASMR speech.");
            Assert.That(Vector3.Distance(rightHand.position, handRBeforeSpeech), Is.LessThan(0.018f), "Right resting hand must remain locked during live ASMR speech.");
            bridge.SetSpeaking(false);

            app.CompanionUi.CompleteStoryTypewriterImmediate();
            Assert.That(app.CompanionUi.CurrentHudCornerAlpha, Is.LessThan(0.10f), "Cinema mode corner HUD must stay faded so subtitles remain unobstructed.");
            string asmrPng = Path.Combine(rendersDir, "phase6_story_asmr_closeup.png");
            yield return CaptureAndSave(mainCam, 1280, 720, asmrPng);
            AssertPngValid1280x720(asmrPng);

            app.VoiceManager.Stop();
            app.StoryController.DismissStory();
        }

        private static void AssertLivePalmFacingForwardAndUp(MiyukiUnityBridge bridge, bool isLeft, string label)
        {
            Transform hand = bridge.GetHumanoidBoneTransform(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            Transform mid = bridge.GetHumanoidBoneTransform(isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            Transform idx = bridge.GetHumanoidBoneTransform(isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
            Transform lit = bridge.GetHumanoidBoneTransform(isLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
            Assert.That(hand, Is.Not.Null, $"{label}: missing hand bone");
            Assert.That(mid, Is.Not.Null, $"{label}: missing middle proximal bone");
            Assert.That(idx, Is.Not.Null, $"{label}: missing index proximal bone");
            Assert.That(lit, Is.Not.Null, $"{label}: missing little proximal bone");

            Vector3 liveFingers = (mid.position - hand.position).normalized;
            Vector3 livePinkyRaw = lit.position - idx.position;
            Vector3 livePinky = (livePinkyRaw - Vector3.Dot(livePinkyRaw, liveFingers) * liveFingers).normalized;
            Vector3 livePalm = ((isLeft ? 1f : -1f) * Vector3.Cross(liveFingers, livePinky)).normalized;

            Transform rootTf = bridge.AvatarRoot.transform;
            float palmFwdDot = Vector3.Dot(livePalm, rootTf.forward);
            float fingersUpDot = Vector3.Dot(liveFingers, rootTf.up);
            Assert.That(palmFwdDot, Is.GreaterThan(0.70f),
                $"{label}: palm must face forward toward camera (Dot={palmFwdDot:F3}, livePalm={livePalm}).");
            Assert.That(fingersUpDot, Is.GreaterThan(0.75f),
                $"{label}: fingers must point upward (Dot={fingersUpDot:F3}, liveFingers={liveFingers}).");
        }

        private static GameObject FindDescendantGo(Transform root, string name)
        {
            if (root == null) return null;
            if (string.Equals(root.name, name, StringComparison.OrdinalIgnoreCase)) return root.gameObject;
            for (int i = 0; i < root.childCount; i++)
            {
                GameObject found = FindDescendantGo(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        private static void AssertPngValid1280x720(string pngPath)
        {
            Assert.That(File.Exists(pngPath), Is.True, $"Expected capture PNG at {pngPath}");
            byte[] bytes = File.ReadAllBytes(pngPath);
            Assert.That(bytes.Length, Is.GreaterThan(10000), $"PNG at {pngPath} appears unexpectedly small.");
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
            try
            {
                Assert.That(ImageConversion.LoadImage(tex, bytes), Is.True);
                Assert.That(tex.width, Is.GreaterThanOrEqualTo(1280));
                Assert.That(tex.height, Is.GreaterThanOrEqualTo(720));
            }
            finally
            {
                UnityEngine.Object.Destroy(tex);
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
    }
}

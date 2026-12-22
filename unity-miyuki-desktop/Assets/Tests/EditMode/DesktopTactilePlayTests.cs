using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopTactilePlayTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1763550000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 21, 15, 0, 0);
            public float RealtimeSinceStartup { get; set; } = 10f;

            public void AdvanceSeconds(float sec)
            {
                RealtimeSinceStartup += sec;
                UtcNowMs += (long)(sec * 1000.0);
            }
        }

        private sealed class MockLlmProvider : ILlmProvider
        {
            public LlmConnectionState LastConnectionState { get; set; } = LlmConnectionState.Connected;
            public string ActiveBackendLabel => "MockLMStudio";
            public int StreamCallCount { get; private set; }
            public int CancelledCallCount { get; private set; }
            public LlmChatRequest LastRequest { get; private set; }
            public Func<LlmChatRequest, CancellationToken, Task<LlmChatResponse>> Handler { get; set; }

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default) =>
                Task.FromResult<IReadOnlyList<string>>(new[] { "qwen-mock" });

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default) =>
                Task.FromResult<IReadOnlyList<string>>(new[] { "qwen-mock" });

            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default) =>
                Task.FromResult(true);

            public async Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
            {
                StreamCallCount++;
                LastRequest = request;
                if (Handler != null)
                {
                    try
                    {
                        return await Handler(request, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        CancelledCallCount++;
                        throw;
                    }
                }
                return new LlmChatResponse(
                    "Hehe, live LLM reaction!",
                    "Hehe, live LLM reaction!",
                    "happy",
                    "Idle",
                    usedFallback: false,
                    statusNote: "ok",
                    tokensPerSec: 45f,
                    modelUsed: "qwen-mock",
                    spokenJapaneseText: "ふふっ、ライブLLMの反応ですわ！");
            }
        }

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiTactileTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();

            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private GameObject BuildSyntheticRig(out MiyukiUnityBridge bridge, out MiyukiIkController ik, out Transform head, out Transform rightHand, out Transform leftHand)
        {
            var root = new GameObject("SyntheticMiyukiRig");
            _created.Add(root);

            var hips = CreateBone("J_Bip_C_Hips", root.transform, new Vector3(0f, 0.94f, 0f));
            var spine = CreateBone("J_Bip_C_Spine", hips, new Vector3(0f, 0.14f, 0f));
            var chest = CreateBone("J_Bip_C_Chest", spine, new Vector3(0f, 0.10f, 0f));
            var upperChest = CreateBone("J_Bip_C_UpperChest", chest, new Vector3(0f, 0.08f, 0f));
            var neck = CreateBone("J_Bip_C_Neck", upperChest, new Vector3(0f, 0.10f, 0f));
            head = CreateBone("J_Bip_C_Head", neck, new Vector3(0f, 0.07f, 0f));

            var lShoulder = CreateBone("J_Bip_L_Shoulder", upperChest, new Vector3(-0.08f, 0.08f, 0f));
            var lUpper = CreateBone("J_Bip_L_UpperArm", lShoulder, new Vector3(-0.08f, 0f, 0f));
            var lLower = CreateBone("J_Bip_L_LowerArm", lUpper, new Vector3(-0.26f, 0f, 0f));
            leftHand = CreateBone("J_Bip_L_Hand", lLower, new Vector3(-0.24f, 0f, 0f));

            var rShoulder = CreateBone("J_Bip_R_Shoulder", upperChest, new Vector3(0.08f, 0.08f, 0f));
            var rUpper = CreateBone("J_Bip_R_UpperArm", rShoulder, new Vector3(0.08f, 0f, 0f));
            var rLower = CreateBone("J_Bip_R_LowerArm", rUpper, new Vector3(0.26f, 0f, 0f));
            rightHand = CreateBone("J_Bip_R_Hand", rLower, new Vector3(0.24f, 0f, 0f));

            ik = root.AddComponent<MiyukiIkController>();
            bridge = root.AddComponent<MiyukiUnityBridge>();
            bridge.ResolveReferences();
            bridge.CaptureRestPoses();
            return root;
        }

        private static Transform CreateBone(string name, Transform parent, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            return go.transform;
        }

        [Test]
        public void TactilePlayController_ClassifiesAllZones_AndPreservesHeadpatAndBodyTapCenters()
        {
            BuildSyntheticRig(out MiyukiUnityBridge bridge, out _, out Transform head, out Transform rightHand, out Transform leftHand);
            Vector3 hp = head.position;

            // Existing HeadHitCollider center (dy = +0.08, dz = +0.16) MUST stay Headpat
            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(0f, 0.08f, 0.16f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.Headpat));

            // Nose center (below eyes/brow, front of face)
            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(0f, 0.042f, 0.12f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.NoseBoop));

            // Left & right cheeks
            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(-0.055f, 0.036f, 0.11f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.CheekLeft));
            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(0.055f, 0.036f, 0.11f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.CheekRight));

            // Hair / ribbon sides & back of head
            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(0.115f, 0.045f, 0.01f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.HairRibbon));
            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(0f, 0.06f, -0.09f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.HairRibbon));

            // Left & right hands via proximity
            Assert.That(bridge.ClassifyTouchZone(leftHand.position + new Vector3(0f, 0.02f, 0.03f), null), Is.EqualTo(TouchZoneKind.HandLeft));
            Assert.That(bridge.ClassifyTouchZone(rightHand.position + new Vector3(0f, 0.02f, 0.03f), null), Is.EqualTo(TouchZoneKind.HandRight));

            // Existing BodyHitCollider front center MUST stay BodyTap
            Assert.That(bridge.ClassifyTouchZone(new Vector3(0f, 1.24f, 0.20f), "BodyHitCollider"), Is.EqualTo(TouchZoneKind.BodyTap));

            // Ray proximity probe resolves hands cleanly even without physics colliders
            var handRay = new Ray(rightHand.position + new Vector3(0f, 0f, 1.2f), Vector3.back);
            Assert.That(bridge.TryResolveBoneProximityTouch(handRay, out TouchZoneKind proxZone, out _), Is.True);
            Assert.That(proxZone, Is.EqualTo(TouchZoneKind.HandRight));
        }

        [Test]
        public void TactilePlayController_DrivesCheekBlushLeanAway_NoseBoopTwoStage_AndHairBrush()
        {
            BuildSyntheticRig(out MiyukiUnityBridge bridge, out _, out Transform head, out _, out _);

            // 1. CheekLeft poke -> blush + curious pout + leans away (+yaw, -roll)
            bridge.TriggerTouchZone(TouchZoneKind.CheekLeft, head.position + new Vector3(-0.055f, 0.036f, 0.11f));
            for (int i = 0; i < 6; i++) bridge.StepInteractivePlayForPreview(0.05f); // t = 0.30s

            Assert.That(bridge.TactilePlayController.ActiveCheekBlushWeight, Is.GreaterThan(0.70f));
            Assert.That(bridge.TactilePlayController.ActiveCuriousPoutWeight, Is.GreaterThan(0.40f));
            Assert.That(bridge.TactilePlayController.ActiveHeadAdditiveEulerDeg.y, Is.GreaterThan(6f), "CheekLeft poke should lean head away (+yaw).");
            Assert.That(bridge.TactilePlayController.ActiveHeadAdditiveEulerDeg.z, Is.LessThan(-4f), "CheekLeft poke should roll head away (-roll).");

            // CheekRight poke -> leans opposite (-yaw, +roll)
            bridge.TriggerTouchZone(TouchZoneKind.CheekRight, head.position + new Vector3(0.055f, 0.036f, 0.11f));
            for (int i = 0; i < 6; i++) bridge.StepInteractivePlayForPreview(0.05f); // t = 0.30s
            Assert.That(bridge.TactilePlayController.ActiveHeadAdditiveEulerDeg.y, Is.LessThan(-6f));
            Assert.That(bridge.TactilePlayController.ActiveHeadAdditiveEulerDeg.z, Is.GreaterThan(4f));

            // 2. NoseBoop -> Stage 1 surprised recoil, Stage 2 amused laugh
            bridge.TriggerTouchZone(TouchZoneKind.NoseBoop, head.position + new Vector3(0f, 0.042f, 0.12f));
            for (int i = 0; i < 4; i++) bridge.StepInteractivePlayForPreview(0.05f); // t = 0.20s
            Assert.That(bridge.TactilePlayController.ActiveSurprisedBoost, Is.GreaterThan(0.65f));
            Assert.That(bridge.TactilePlayController.ActiveHeadAdditiveEulerDeg.x, Is.LessThan(-5f), "Nose boop should recoil head upward.");

            for (int i = 0; i < 14; i++) bridge.StepInteractivePlayForPreview(0.05f); // t = 0.90s
            Assert.That(bridge.TactilePlayController.ActiveHappyBoost, Is.GreaterThan(0.55f));
            Assert.That(bridge.TactilePlayController.ActiveSoftCatSmileWeight, Is.GreaterThan(0.45f));

            // 3. HairRibbon brushing -> activates brush follow tilt and soft smile
            bridge.TriggerTouchZone(TouchZoneKind.HairRibbon, head.position + new Vector3(0.11f, 0.04f, 0f), new Vector2(0.8f, 0.1f), isDragging: true);
            for (int i = 0; i < 5; i++) bridge.StepInteractivePlayForPreview(0.05f);
            Assert.That(bridge.TactilePlayController.IsHairBrushingActive, Is.True);
            Assert.That(bridge.TactilePlayController.ActiveSoftCatSmileWeight, Is.GreaterThan(0.30f));
        }

        [Test]
        public void TactilePlayController_TwoBoneArmIkHandHighFive_ReachesWithin25mm_HoldsAndReleasesCleanly()
        {
            BuildSyntheticRig(out MiyukiUnityBridge bridge, out _, out _, out Transform rightHand, out _);

            // Reachable high-five target in front of Miyuki's right shoulder (shoulder ~ (0.16, 1.34, 0), arm len = 0.50m)
            Vector3 targetWorld = new Vector3(0.24f, 1.40f, 0.36f);
            bridge.SetHandReachTarget(targetWorld, active: true, holdHand: false, preferredHand: TouchZoneKind.HandRight);

            for (int i = 0; i < 45; i++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.StepInteractivePlayForPreview(0.03f);
            }

            Assert.That(bridge.TactilePlayController.IsHandReachActive, Is.True);
            Assert.That(bridge.TactilePlayController.IsUsingLeftHandReach, Is.False);
            Assert.That(bridge.TactilePlayController.CurrentHandReachWeight, Is.GreaterThan(0.95f));
            Assert.That(bridge.TactilePlayController.LastHandReachErrorMeters, Is.LessThan(0.025f),
                $"2-bone IK hand reach error must be < 2.5 cm, got {bridge.TactilePlayController.LastHandReachErrorMeters * 100f:F2} cm.");
            Assert.That(Vector3.Distance(rightHand.position, targetWorld), Is.LessThan(0.025f));
            Assert.That(bridge.TactilePlayController.IsHoldingHand, Is.True, "Lingering pointer near solved palm should gently lock hold-hand.");

            // Releasing via tap (holdHand: false, autoReleaseSec > 0) must immediately clear IsHoldingHand
            bridge.TriggerTouchZone(TouchZoneKind.HandRight, targetWorld);
            Assert.That(bridge.TactilePlayController.IsHoldingHand, Is.False, "Tap release must clear prior hold-hand state.");

            // Left hand high-five reach must also converge within < 2.5 cm
            Vector3 leftTargetWorld = new Vector3(-0.24f, 1.40f, 0.36f);
            bridge.SetHandReachTarget(leftTargetWorld, active: true, holdHand: false, preferredHand: TouchZoneKind.HandLeft);
            for (int i = 0; i < 45; i++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.StepInteractivePlayForPreview(0.03f);
            }
            Assert.That(bridge.TactilePlayController.IsUsingLeftHandReach, Is.True);
            Assert.That(bridge.TactilePlayController.LastHandReachErrorMeters, Is.LessThan(0.025f),
                $"Left-hand 2-bone IK error must be < 2.5 cm, got {bridge.TactilePlayController.LastHandReachErrorMeters * 100f:F2} cm.");

            // Release cleanly
            bridge.SetHandReachTarget(Vector3.zero, active: false);
            for (int i = 0; i < 40; i++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.StepInteractivePlayForPreview(0.03f);
            }
            Assert.That(bridge.TactilePlayController.IsHoldingHand, Is.False);
            Assert.That(bridge.TactilePlayController.CurrentHandReachWeight, Is.LessThan(0.05f));
        }

        [Test]
        public void TactilePlayController_HandPalmBasis_MapsPalmForwardAndThumbInward_ForBothHandsInAPoseAndTPose()
        {
            var cases = new (string Label, bool IsLeft, Vector3 SrcFingers, Vector3 SrcPinky)[]
            {
                ("Left A-pose",  true,  Vector3.down,  Vector3.back),
                ("Right A-pose", false, Vector3.down,  Vector3.back),
                ("Left T-pose",  true,  Vector3.left,  Vector3.back),
                ("Right T-pose", false, Vector3.right, Vector3.back)
            };

            foreach (var c in cases)
            {
                Vector3 srcPalm = ((c.IsLeft ? 1f : -1f) * Vector3.Cross(c.SrcFingers, c.SrcPinky)).normalized;
                Vector3 srcThumb = -c.SrcPinky;
                Quaternion q = MiyukiTactilePlayController.BuildHandCharSpaceRotation(
                    c.IsLeft, Vector3.up, Vector3.forward, c.SrcFingers, srcPalm);

                Vector3 outFingers = q * c.SrcFingers;
                Vector3 outPalm = q * srcPalm;
                Vector3 outThumb = q * srcThumb;
                Vector3 expectedThumb = c.IsLeft ? Vector3.right : Vector3.left; // inward toward face

                Assert.That(Vector3.Dot(outFingers, Vector3.up), Is.GreaterThan(0.99f), $"{c.Label}: fingers must point +Y.");
                Assert.That(Vector3.Dot(outPalm, Vector3.forward), Is.GreaterThan(0.99f), $"{c.Label}: palm must face +Z (not twisted 180 deg backwards).");
                Assert.That(Vector3.Dot(outThumb, expectedThumb), Is.GreaterThan(0.99f), $"{c.Label}: thumb must point inward toward face.");
            }
        }

        [Test]
        public void CursorToyController_PaperPlaneMesh_HasUnitLengthNormalsOnAllFaces_AndCursorControllerUnder650Lines()
        {
            Mesh planeMesh = MiyukiCursorToyController.BuildOrigamiPaperPlaneMesh();
            _created.Add(planeMesh);
            Assert.That(planeMesh.vertexCount, Is.GreaterThanOrEqualTo(30), "Double-sided origami mesh must use unshared per-face vertices.");
            Vector3[] normals = planeMesh.normals;
            Assert.That(normals.Length, Is.EqualTo(planeMesh.vertexCount));
            for (int i = 0; i < normals.Length; i++)
            {
                Assert.That(normals[i].magnitude, Is.InRange(0.98f, 1.02f),
                    $"PaperPlane vertex {i} has degenerate normal {normals[i]} (len={normals[i].magnitude:F4}).");
            }

            string cursorCtrlPath = Path.Combine(Application.dataPath, "Scripts", "Services", "Behavior", "DesktopCursorAndTouchController.cs");
            Assert.That(File.Exists(cursorCtrlPath), Is.True);
            int lineCount = File.ReadAllLines(cursorCtrlPath).Length;
            Assert.That(lineCount, Is.LessThan(650), $"DesktopCursorAndTouchController.cs has {lineCount} lines (must be < 650).");
        }

        [Test]
        public void CursorToyController_All3ToysTrackLookAt_CatchWithIkAndSparkles_AndAutoResetOnAsmrAndDance()
        {
            GameObject root = BuildSyntheticRig(out MiyukiUnityBridge bridge, out MiyukiIkController ik, out _, out _, out _);
            var activity = root.AddComponent<MiyukiActivityController>();
            var dance = root.AddComponent<MiyukiDanceController>();
            bridge.ResolveReferences();

            int caughtEvents = 0;
            CursorToyKind lastCaughtToy = CursorToyKind.None;
            bridge.OnCursorToyCaught += (toy, _, _) =>
            {
                caughtEvents++;
                lastCaughtToy = toy;
            };

            // Verify all 3 toys activate and update Look-At
            foreach (CursorToyKind kind in new[] { CursorToyKind.GlowingFirefly, CursorToyKind.PaperPlane, CursorToyKind.FloatingPen })
            {
                bridge.SetActiveCursorToy(kind);
                Assert.That(bridge.ActiveCursorToy, Is.EqualTo(kind));
                Assert.That(bridge.IsCursorToyActive, Is.True);
                Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.True);

                Vector3 dragPos = new Vector3(0.24f, 1.36f, 0.34f);
                bridge.UpdateCursorToyWorldPosition(dragPos);
                bridge.RestoreRestPosesPublic();
                bridge.StepInteractivePlayForPreview(0.05f);

                Assert.That(ik.ikActive, Is.True, $"{kind} must drive MiyukiIkController.SetLookAtPosition.");
                Assert.That(Vector3.Distance(ik.targetPosition, bridge.CursorToyController.CurrentToyWorldPosition), Is.LessThan(0.05f));
            }

            // Hold GlowingFirefly inside reachable radius until Miyuki catches it with 2-bone arm IK
            bridge.SetActiveCursorToy(CursorToyKind.GlowingFirefly);
            bridge.UpdateCursorToyWorldPosition(new Vector3(0.22f, 1.36f, 0.34f));
            for (int i = 0; i < 60 && caughtEvents == 0; i++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.StepInteractivePlayForPreview(0.04f);
            }
            Assert.That(caughtEvents, Is.GreaterThanOrEqualTo(1), "Expected Miyuki to reach and catch the firefly toy.");
            Assert.That(lastCaughtToy, Is.EqualTo(CursorToyKind.GlowingFirefly));
            Assert.That(bridge.CursorToyController.IsSparkleBurstActive, Is.True);

            // Auto-reset cleanly on AsmrHeadRest (preserving Option 1 Visible-Hands ASMR)
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));
            Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.False);
            Assert.That(bridge.CursorToyController.IsPausedForActivity, Is.True);
            Assert.That(bridge.TactilePlayController.IsHandReachActive, Is.False);

            // Return to SeatedIdle, reactivate PaperPlane, then verify auto-reset on DanceMode
            activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetActiveCursorToy(CursorToyKind.PaperPlane);
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.PaperPlane));

            dance.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));
            Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.False);
            Assert.That(bridge.CursorToyController.IsPausedForActivity, Is.True);
            dance.ExitDanceMode();
        }

        [Test]
        public async Task TactileReactionService_EnforcesCooldownSingleFlightTimeoutLoopbackAndRichBilingualFallbacks()
        {
            // 1. Verify >= 6 unique bilingual offline lines per zone + toy catch
            foreach (TouchZoneKind zone in new[]
            {
                TouchZoneKind.Headpat, TouchZoneKind.CheekLeft, TouchZoneKind.NoseBoop,
                TouchZoneKind.HandRight, TouchZoneKind.HairRibbon, TouchZoneKind.BodyTap
            })
            {
                var pool = TactileReactionService.GetOfflineFallbackPool(zone);
                Assert.That(pool.Count, Is.GreaterThanOrEqualTo(6), $"Zone {zone} must have >= 6 offline lines.");
                var uniqueEn = new HashSet<string>();
                for (int i = 0; i < pool.Count; i++)
                {
                    Assert.That(string.IsNullOrWhiteSpace(pool[i].En), Is.False);
                    Assert.That(string.IsNullOrWhiteSpace(pool[i].Ja), Is.False);
                    Assert.That(uniqueEn.Add(pool[i].En), Is.True, $"Duplicate EN line in {zone}.");
                }
            }
            Assert.That(TactileReactionService.GetToyCatchFallbackPool().Count, Is.GreaterThanOrEqualTo(6));

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var storage = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var settings = storage.LoadDesktopSettings();
            settings.lmStudioUrl = "http://127.0.0.1:1234";
            storage.SaveDesktopSettings(settings);

            var llm = new MockLlmProvider();
            var speeches = new List<CompanionSpeechRequestedEvent>();
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speeches.Add(e));

            using var svc = new TactileReactionService(llm, storage, bus, clock);

            // 2. First poke hits live LLM; rapid second poke within 4.5s is debounced to instant offline fallback
            TactileReactionResult r1 = await svc.ReactToTouchZoneAsync(TouchZoneKind.CheekLeft);
            Assert.That(r1.UsedLiveLlm, Is.True);
            Assert.That(r1.WasDebounced, Is.False);
            Assert.That(llm.StreamCallCount, Is.EqualTo(1));
            Assert.That(llm.LastRequest.UserMessage, Does.Contain("CheekLeft"));

            clock.AdvanceSeconds(1.2f);
            TactileReactionResult r2 = await svc.ReactToTouchZoneAsync(TouchZoneKind.CheekLeft);
            Assert.That(r2.UsedLiveLlm, Is.False);
            Assert.That(r2.WasDebounced, Is.True);
            Assert.That(r2.StreakCount, Is.EqualTo(2));
            Assert.That(llm.StreamCallCount, Is.EqualTo(1), "Cooldown < 4.5s must NOT spam LLM.");

            // 3. After >= 4.5s cooldown, single-flight cancels slow prior request when a new eligible request starts
            clock.AdvanceSeconds(5.0f);
            var hangTcs = new TaskCompletionSource<LlmChatResponse>();
            llm.Handler = (req, ct) =>
            {
                ct.Register(() => hangTcs.TrySetCanceled(ct));
                return hangTcs.Task;
            };

            Task<TactileReactionResult> slowFlight = svc.ReactToTouchZoneAsync(TouchZoneKind.NoseBoop);
            clock.AdvanceSeconds(5.0f);
            llm.Handler = null; // fast response for new flight
            TactileReactionResult fresh = await svc.ReactToTouchZoneAsync(TouchZoneKind.HandRight);
            TactileReactionResult cancelledOld = await slowFlight;

            Assert.That(fresh.UsedLiveLlm, Is.True);
            Assert.That(svc.CancelledFlightCount, Is.GreaterThanOrEqualTo(1), "New eligible flight must cancel prior in-flight CTS.");
            Assert.That(string.IsNullOrEmpty(cancelledOld.EnglishText), Is.True, "Cancelled stale flight must not emit speech.");

            // 4. Offline LM Studio state -> instant bilingual offline fallback without invoking HTTP
            clock.AdvanceSeconds(5.0f);
            int callsBeforeOffline = llm.StreamCallCount;
            llm.LastConnectionState = LlmConnectionState.FallbackOffline;
            TactileReactionResult offlineRes = await svc.ReactToToyCatchAsync(CursorToyKind.GlowingFirefly, 1);
            Assert.That(offlineRes.UsedLiveLlm, Is.False);
            Assert.That(string.IsNullOrWhiteSpace(offlineRes.EnglishText), Is.False);
            Assert.That(string.IsNullOrWhiteSpace(offlineRes.JapaneseText), Is.False);
            Assert.That(llm.StreamCallCount, Is.EqualTo(callsBeforeOffline));

            // 5. Timeout (> timeoutMs) falls back cleanly to rich bilingual offline line
            llm.LastConnectionState = LlmConnectionState.Connected;
            using (var timeoutSvc = new TactileReactionService(llm, storage, bus, clock, llmTimeoutMs: 60))
            {
                llm.Handler = async (req, ct) =>
                {
                    await Task.Delay(2500, ct);
                    return new LlmChatResponse("too late", "too late", "happy", "Idle", false, "ok", 1f, "mock");
                };
                TactileReactionResult timeoutRes = await timeoutSvc.ReactToTouchZoneAsync(TouchZoneKind.NoseBoop);
                Assert.That(timeoutRes.UsedLiveLlm, Is.False);
                Assert.That(string.IsNullOrWhiteSpace(timeoutRes.EnglishText), Is.False);
                Assert.That(string.IsNullOrWhiteSpace(timeoutRes.JapaneseText), Is.False);
            }

            // 6. Non-loopback URL guard -> rejects remote host even if storage returns unsanitized URL
            llm.Handler = null;
            int callsBeforeRemote = llm.StreamCallCount;
            using (var remoteGuardSvc = new TactileReactionService(
                llm,
                storage,
                bus,
                clock,
                desktopSettingsReader: () => new DesktopSettingsDto { lmStudioUrl = "https://evil.example.com:1234" }))
            {
                TactileReactionResult nonLoopbackRes = await remoteGuardSvc.ReactToTouchZoneAsync(TouchZoneKind.HairRibbon);
                Assert.That(nonLoopbackRes.UsedLiveLlm, Is.False);
                Assert.That(llm.StreamCallCount, Is.EqualTo(callsBeforeRemote));
            }

            // 7. Unknown connection state (e.g. startup before LM Studio connects) fast-paths offline with 0 HTTP calls
            clock.AdvanceSeconds(5.0f);
            int callsBeforeUnknown = llm.StreamCallCount;
            llm.LastConnectionState = LlmConnectionState.Unknown;
            TactileReactionResult unknownRes = await svc.ReactToTouchZoneAsync(TouchZoneKind.CheekRight);
            Assert.That(unknownRes.UsedLiveLlm, Is.False);
            Assert.That(string.IsNullOrWhiteSpace(unknownRes.EnglishText), Is.False);
            Assert.That(llm.StreamCallCount, Is.EqualTo(callsBeforeUnknown), "Unknown LLM state must fast-path offline without stalling.");

            // 8. External CancellationToken cancels cleanly without emitting fallback speech
            clock.AdvanceSeconds(5.0f);
            llm.LastConnectionState = LlmConnectionState.Connected;
            int speechesBeforeExtCancel = speeches.Count;
            var extHang = new TaskCompletionSource<LlmChatResponse>();
            llm.Handler = (req, ct) =>
            {
                ct.Register(() => extHang.TrySetCanceled(ct));
                return extHang.Task;
            };
            using (var extCts = new CancellationTokenSource())
            {
                Task<TactileReactionResult> extTask = svc.ReactToTouchZoneAsync(TouchZoneKind.NoseBoop, externalCt: extCts.Token);
                extCts.Cancel();
                TactileReactionResult extRes = await extTask;
                Assert.That(string.IsNullOrEmpty(extRes.EnglishText), Is.True, "External cancellation must NOT emit fallback result.");
                Assert.That(speeches.Count, Is.EqualTo(speechesBeforeExtCancel), "External cancellation must NOT publish speech.");
            }
        }

        [Test]
        public void CompanionModeToySelectorUi_ShowsOnlyInCompanionMode_ZeroOverlap_AndSwitchesBridgeToys()
        {
            var camGo = new GameObject("ToyUiTestCam");
            _created.Add(camGo);
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            BuildSyntheticRig(out MiyukiUnityBridge bridge, out _, out _, out _, out _);
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus, bridge);
            ctx.RegisterService<ICompanionStorage>(repo);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                DesktopUiView view = ui.View;
                view.ApplyWindowLayout(DesktopWindowMode.Studio);
                Canvas.ForceUpdateCanvases();

                StudioWorkspaceModeView mv = view.WorkspaceModeView;
                Assert.That(mv.ToyBarRoot, Is.Not.Null);
                Assert.That(mv.ToyBarRoot.activeSelf, Is.False, "Toy selector must stay hidden in Assistant mode.");

                // Switch to Companion mode -> Toy selector appears bottom-right with clean clearance from Pill Dock
                mv.CompanionButton.onClick.Invoke();
                Assert.That(mv.ToyBarRoot.activeSelf, Is.True);

                float dockHalfW = view.StudioPillDockRect.sizeDelta.x * 0.5f;
                float dockRight = 640f + dockHalfW;
                float toyRight = 1280f + mv.ToyBarRect.anchoredPosition.x;
                float toyLeft = toyRight - mv.ToyBarRect.sizeDelta.x;
                Assert.That(toyLeft, Is.GreaterThanOrEqualTo(dockRight + 40f),
                    $"Companion Toy bar (left={toyLeft}) must clear bottom Pill Dock (right={dockRight}).");

                // Click Firefly -> Plane -> Pen -> Off
                mv.ToyFireflyButton.onClick.Invoke();
                Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.GlowingFirefly));

                mv.ToyPlaneButton.onClick.Invoke();
                Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.PaperPlane));

                mv.ToyPenButton.onClick.Invoke();
                Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.FloatingPen));

                mv.ToyOffButton.onClick.Invoke();
                Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));
            }
            finally
            {
                ui.Shutdown();
            }
        }

        private sealed class FakeOverlayWindowAdapter : IWindowNativeAdapter
        {
            public int ClientX;
            public int ClientY;
            public int ClientW = 1280;
            public int ClientH = 720;
            public bool LastClickThrough;

            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }
            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) => LastClickThrough = clickThrough;
            public void SetClickThrough(bool clickThrough) => LastClickThrough = clickThrough;
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => new WindowRect(0, 0, ClientW, ClientH);
            public void SetWindowRect(int x, int y, int width, int height) { }
            public Vector2Int GetCursorScreenPos() => new Vector2Int(ClientX, ClientY);
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch)
            {
                cx = ClientX; cy = ClientY; cw = ClientW; ch = ClientH;
                return true;
            }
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

        [Test]
        public void OverlayMode_BoneProximityHandsDisableClickThrough_AndDanceClearsTactileFacialOverlay()
        {
            GameObject root = BuildSyntheticRig(out MiyukiUnityBridge bridge, out _, out Transform head, out Transform rightHand, out _);
            var dance = root.AddComponent<MiyukiDanceController>();
            bridge.ResolveReferences();

            // 1. Entering Dance after CheekLeft poke must clear active tactile facial overlay cleanly
            bridge.TriggerTouchZone(TouchZoneKind.CheekLeft, head.position + new Vector3(-0.055f, 0.036f, 0.11f));
            for (int i = 0; i < 6; i++) bridge.StepInteractivePlayForPreview(0.05f);
            Assert.That(bridge.TactilePlayController.ActiveCheekBlushWeight, Is.GreaterThan(0.70f));

            dance.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            bridge.StepInteractivePlayForPreview(0.05f);
            Assert.That(bridge.TactilePlayController.ActiveCheekBlushWeight, Is.LessThan(0.01f));
            Assert.That(bridge.TactilePlayController.ActiveTouchZone, Is.EqualTo(TouchZoneKind.None));
            dance.ExitDanceMode();

            // 2. In Overlay mode, hovering outstretched RightHand (zero physics colliders!) must disable click-through via bone proximity
            var camGo = new GameObject("OverlayProxCam");
            _created.Add(camGo);
            var cam = camGo.AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.transform.position = new Vector3(0f, 1.32f, 2.0f);
            cam.transform.LookAt(new Vector3(0f, 1.32f, 0f));

            var native = new FakeOverlayWindowAdapter { ClientW = Mathf.Max(1, cam.pixelWidth), ClientH = Mathf.Max(1, cam.pixelHeight) };
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var ctx = new CompanionContext(clock, bus, bridge, native);
            var winCtrl = new DesktopWindowController();
            winCtrl.Initialize(ctx);
            try
            {
                winCtrl.SetMode(DesktopWindowMode.Overlay);

                // Hover empty corner -> click-through ON
                native.ClientX = 5;
                native.ClientY = 5;
                winCtrl.Tick(0.05f);
                Assert.That(winCtrl.CurrentClickThrough, Is.True, "Empty overlay corner must stay click-through.");

                // Hover RightHand projected screen point -> bone-proximity probe disables click-through!
                Vector3 handScreen = cam.WorldToScreenPoint(rightHand.position);
                native.ClientX = Mathf.RoundToInt(handScreen.x);
                native.ClientY = Mathf.RoundToInt(native.ClientH - 1f - handScreen.y);
                winCtrl.Tick(0.05f);
                Assert.That(winCtrl.CurrentClickThrough, Is.False, "Hovering outstretched hand in Overlay mode must disable click-through.");
            }
            finally
            {
                winCtrl.Shutdown();
            }
        }
    }
}

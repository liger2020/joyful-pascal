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
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopInteractiveRoomAndPropsTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1763600000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 21, 19, 30, 0);
            public float RealtimeSinceStartup { get; set; } = 12f;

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
            public int CallCount { get; private set; }
            public LlmChatRequest LastRequest { get; private set; }

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default) =>
                Task.FromResult<IReadOnlyList<string>>(new[] { "qwen-mock" });

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default) =>
                Task.FromResult<IReadOnlyList<string>>(new[] { "qwen-mock" });

            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default) =>
                Task.FromResult(true);

            public Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
            {
                CallCount++;
                LastRequest = request;
                return Task.FromResult(new LlmChatResponse(
                    "Live room reaction from Miyuki!",
                    "Live room reaction from Miyuki!",
                    "happy",
                    "Idle",
                    usedFallback: false,
                    statusNote: "ok",
                    tokensPerSec: 42f,
                    modelUsed: "qwen-mock",
                    spokenJapaneseText: "ふふっ、お部屋の反応ですわ！"));
            }
        }

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiRoomPropsTests_" + Guid.NewGuid().ToString("N"));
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

        private GameObject BuildSyntheticHumanoidRig(
            out MiyukiUnityBridge bridge,
            out MiyukiIkController ik,
            out MiyukiActivityController activity,
            out MiyukiDanceController dance,
            out MiyukiBackdropController backdrop,
            out MiyukiCameraDirector camDir)
        {
            var root = new GameObject("SyntheticMiyukiRoomRig");
            _created.Add(root);

            var hips = CreateBone("J_Bip_C_Hips", root.transform, new Vector3(0f, 0.94f, 0f));
            var spine = CreateBone("J_Bip_C_Spine", hips, new Vector3(0f, 0.14f, 0f));
            var chest = CreateBone("J_Bip_C_Chest", spine, new Vector3(0f, 0.10f, 0f));
            var upperChest = CreateBone("J_Bip_C_UpperChest", chest, new Vector3(0f, 0.08f, 0f));
            var neck = CreateBone("J_Bip_C_Neck", upperChest, new Vector3(0f, 0.10f, 0f));
            CreateBone("J_Bip_C_Head", neck, new Vector3(0f, 0.07f, 0f));

            var lShoulder = CreateBone("J_Bip_L_Shoulder", upperChest, new Vector3(-0.08f, 0.08f, 0f));
            var lUpper = CreateBone("J_Bip_L_UpperArm", lShoulder, new Vector3(-0.08f, 0f, 0f));
            var lLower = CreateBone("J_Bip_L_LowerArm", lUpper, new Vector3(-0.26f, 0f, 0f));
            var lHand = CreateBone("J_Bip_L_Hand", lLower, new Vector3(-0.24f, 0f, 0f));
            CreateBone("J_Bip_L_Index1", lHand, new Vector3(-0.06f, 0f, 0.02f));
            CreateBone("J_Bip_L_Middle1", lHand, new Vector3(-0.07f, 0f, 0f));
            CreateBone("J_Bip_L_Little1", lHand, new Vector3(-0.055f, 0f, -0.02f));

            var rShoulder = CreateBone("J_Bip_R_Shoulder", upperChest, new Vector3(0.08f, 0.08f, 0f));
            var rUpper = CreateBone("J_Bip_R_UpperArm", rShoulder, new Vector3(0.08f, 0f, 0f));
            var rLower = CreateBone("J_Bip_R_LowerArm", rUpper, new Vector3(0.26f, 0f, 0f));
            var rHand = CreateBone("J_Bip_R_Hand", rLower, new Vector3(0.24f, 0f, 0f));
            CreateBone("J_Bip_R_Index1", rHand, new Vector3(0.06f, 0f, 0.02f));
            CreateBone("J_Bip_R_Middle1", rHand, new Vector3(0.07f, 0f, 0f));
            CreateBone("J_Bip_R_Little1", rHand, new Vector3(0.055f, 0f, -0.02f));

            var lUpLeg = CreateBone("J_Bip_L_UpperLeg", hips, new Vector3(-0.09f, -0.04f, 0f));
            var lLowLeg = CreateBone("J_Bip_L_LowerLeg", lUpLeg, new Vector3(0f, -0.41f, 0f));
            var lFoot = CreateBone("J_Bip_L_Foot", lLowLeg, new Vector3(0f, -0.41f, 0f));
            CreateBone("J_Bip_L_ToeBase", lFoot, new Vector3(0f, -0.06f, 0.10f));

            var rUpLeg = CreateBone("J_Bip_R_UpperLeg", hips, new Vector3(0.09f, -0.04f, 0f));
            var rLowLeg = CreateBone("J_Bip_R_LowerLeg", rUpLeg, new Vector3(0f, -0.41f, 0f));
            var rFoot = CreateBone("J_Bip_R_Foot", rLowLeg, new Vector3(0f, -0.41f, 0f));
            CreateBone("J_Bip_R_ToeBase", rFoot, new Vector3(0f, -0.06f, 0.10f));

            // Mock CozyStudyDesk backdrop with DeskLampLight & WindowLightShafts_Desk
            var backdropGo = new GameObject("TestBackdropRoot");
            _created.Add(backdropGo);
            backdrop = backdropGo.AddComponent<MiyukiBackdropController>();
            var cozyRoot = new GameObject("CozyStudyDeskRoot");
            cozyRoot.transform.SetParent(backdropGo.transform, false);
            var lampGo = new GameObject("Prop_DeskLamp");
            lampGo.transform.SetParent(cozyRoot.transform, false);
            lampGo.transform.localPosition = new Vector3(0.76f, 0.71f, 0.56f);
            var lampMr = lampGo.AddComponent<MeshRenderer>();
            Shader lampSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (lampSh != null)
            {
                var lampMat = new Material(lampSh) { name = "Mat_Lamp_WarmShade" };
                if (lampMat.HasProperty("_EmissionColor")) lampMat.SetColor("_EmissionColor", new Color(0.18f, 0.11f, 0.05f, 1f));
                lampMr.sharedMaterial = lampMat;
                _created.Add(lampMat);
            }
            var lampLightGo = new GameObject("DeskLampLight");
            lampLightGo.transform.SetParent(lampGo.transform, false);
            Light lampLight = lampLightGo.AddComponent<Light>();
            lampLight.intensity = 2.4f;
            var shaftsGo = new GameObject("WindowLightShafts_Desk");
            shaftsGo.transform.SetParent(cozyRoot.transform, false);
            var chairGo = new GameObject("Desk_Chair");
            chairGo.transform.SetParent(cozyRoot.transform, false);
            backdrop.ConfigureCozyDeskReferences(cozyRoot, lampLight, null, null, null);

            var camGo = new GameObject("TestCam");
            _created.Add(camGo);
            Camera cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";
            camDir = camGo.AddComponent<MiyukiCameraDirector>();
            camDir.ConfigureReferences(cam, null);

            ik = root.AddComponent<MiyukiIkController>();
            activity = root.AddComponent<MiyukiActivityController>();
            dance = root.AddComponent<MiyukiDanceController>();
            bridge = root.AddComponent<MiyukiUnityBridge>();
            bridge.BindContext(new MiyukiAvatarContext
            {
                AvatarId = root.name,
                IsPrimaryAvatar = true,
                AvatarRoot = root,
                IkController = ik,
                ActivityController = activity,
                DanceController = dance,
                BackdropController = backdrop,
                CameraDirector = camDir,
                MainCamera = cam
            });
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
        public void InteractiveProps_All5Props_ReachAttachUseRelease_Under2cmGripDrift_AndZeroDegenerateNormals()
        {
            BuildSyntheticHumanoidRig(out MiyukiUnityBridge bridge, out _, out MiyukiActivityController activity, out MiyukiDanceController dance, out _, out _);

            InteractivePropKind[] allProps =
            {
                InteractivePropKind.TeaCup,
                InteractivePropKind.Snack,
                InteractivePropKind.Plushie,
                InteractivePropKind.Notebook,
                InteractivePropKind.Umbrella
            };

            int handOffEvents = 0;
            bridge.OnInteractivePropHandedOff += _ => handOffEvents++;

            foreach (InteractivePropKind kind in allProps)
            {
                // Verify procedural mesh normals are strictly unit length (zero degenerate normals)
                Mesh procMesh = bridge.InteractivePropController.GetProceduralPropMesh(kind);
                Assert.That(procMesh, Is.Not.Null, $"Expected procedural mesh for {kind}.");
                Assert.That(procMesh.vertexCount, Is.GreaterThanOrEqualTo(12), $"Mesh for {kind} must have valid geometry.");
                Assert.That(procMesh.normals.Length, Is.EqualTo(procMesh.vertexCount));
                for (int n = 0; n < procMesh.normals.Length; n++)
                {
                    Assert.That(procMesh.normals[n].magnitude, Is.InRange(0.98f, 1.02f),
                        $"Degenerate normal at vertex {n} of {kind} mesh.");
                }

                // Full hand-off lifecycle: Begin -> Approach -> ReachOut -> AttachedUse -> ReleaseToRest
                bool started = bridge.BeginPropHandOff(kind);
                Assert.That(started, Is.True, $"BeginPropHandOff({kind}) should succeed.");
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(kind));
                Assert.That(bridge.InteractivePropController.CurrentPhase, Is.EqualTo(InteractivePropPhase.Approaching));

                for (int step = 0; step < 30; step++)
                {
                    bridge.RestoreRestPosesPublic();
                    bridge.StepInteractivePlayForPreview(0.03f);
                }

                Assert.That(bridge.IsHoldingInteractiveProp, Is.True, $"{kind} must transition to AttachedUse.");
                Assert.That(bridge.InteractivePropController.IsPropVisualVisible, Is.True);
                float drift = bridge.MeasureInteractivePropGripDriftMeters();
                Assert.That(drift, Is.LessThan(0.02f), $"{kind} grip drift must be < 2cm (got {drift * 100f:F2} cm).");

                if (kind == InteractivePropKind.Umbrella)
                {
                    Assert.That(bridge.InteractivePropController.UmbrellaOpenProgress01, Is.GreaterThan(0.80f),
                        "Umbrella canopy must open smoothly overhead.");
                }

                bridge.ReleaseInteractiveProp(immediate: false);
                for (int step = 0; step < 18; step++)
                {
                    bridge.RestoreRestPosesPublic();
                    bridge.StepInteractivePlayForPreview(0.03f);
                }
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));
                Assert.That(bridge.InteractivePropController.CurrentPhase, Is.EqualTo(InteractivePropPhase.Idle));
                Assert.That(bridge.InteractivePropController.IsPropVisualVisible, Is.False);
            }

            Assert.That(handOffEvents, Is.EqualTo(5), "Each of the 5 props must emit OnInteractivePropHandedOff.");

            // Dragged PickUpProp -> UpdateDraggedPropPosition -> ReachOut -> Overlay immediately releases (zero stuck arm IK!)
            Assert.That(bridge.PickUpInteractiveProp(InteractivePropKind.TeaCup, new Vector3(0.45f, 1.2f, 1.0f)), Is.True);
            bridge.SetDesktopOverlayMode(true);
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None), "Overlay must release dragged Approaching prop.");
            Assert.That(bridge.InteractivePropController.CurrentIkWeight, Is.EqualTo(0f));
            bridge.SetDesktopOverlayMode(false);

            // Dragged PickUpProp -> UpdateDraggedPropPosition -> ReachOut -> Attach
            Assert.That(bridge.PickUpInteractiveProp(InteractivePropKind.Snack, new Vector3(0.4f, 1.2f, 1.0f)), Is.True);
            Assert.That(bridge.InteractivePropController.CurrentPhase, Is.EqualTo(InteractivePropPhase.Approaching));
            bridge.UpdateDraggedPropPosition(new Vector3(0.12f, 1.24f, 0.34f));
            Assert.That(bridge.InteractivePropController.CurrentPhase, Is.EqualTo(InteractivePropPhase.ReachOut));
            Assert.That(bridge.AttachInteractivePropToHandSocket(), Is.True);
            Assert.That(bridge.IsHoldingInteractiveProp, Is.True);
            Assert.That(bridge.MeasureInteractivePropGripDriftMeters(), Is.LessThan(0.02f));

            // Entering Overlay while holding AttachedUse prop releases it cleanly (no hidden-UI stuck prop)
            bridge.SetDesktopOverlayMode(true);
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));
            Assert.That(bridge.InteractivePropController.CurrentIkWeight, Is.EqualTo(0f));
            bridge.SetDesktopOverlayMode(false);

            // Cursor toy <-> Interactive prop mutual exclusion
            bridge.SetActiveCursorToy(CursorToyKind.GlowingFirefly);
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.GlowingFirefly));
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));

            bridge.BeginPropHandOff(InteractivePropKind.Plushie);
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.Plushie));
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));

            // AsmrHeadRest & DanceMode priority guards auto-release props
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));
            Assert.That(bridge.BeginPropHandOff(InteractivePropKind.TeaCup), Is.False, "AsmrHeadRest must reject prop hand-off.");

            activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            Assert.That(bridge.BeginPropHandOff(InteractivePropKind.Notebook), Is.True);
            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None), "DanceMode must auto-release held prop.");
            dance.ExitDanceMode();
        }

        [Test]
        public void ClickableRoomObjects_All5Objects_TriggerLightingCurtainsRadioAnchorsFoleyAndOverlayGuard()
        {
            BuildSyntheticHumanoidRig(out MiyukiUnityBridge bridge, out _, out _, out _, out MiyukiBackdropController backdrop, out _);

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var llm = new MockLlmProvider { LastConnectionState = LlmConnectionState.FallbackOffline };
            using var reactions = new TactileReactionService(llm, repo, bus, clock);
            using var mixer = new MiyukiSoundscapeMixer(playlistFolderOverride: _tempDir);
            var ctx = new CompanionContext(clock, bus, bridge);
            mixer.Initialize(ctx);
            using var roomService = new InteractiveRoomAndPropService(bridge, mixer, reactions, bus);

            var speeches = new List<CompanionSpeechRequestedEvent>();
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speeches.Add(e));

            try
            {
                bridge.RefreshClickableRoomObjects();
                Assert.That(bridge.ClickableRoomObjectController.RegisteredInteractableCount, Is.EqualTo(5));
                Assert.That(bridge.ClickableRoomObjectController.HasInteractable(ClickableRoomObjectKind.DeskLamp), Is.True);
                Assert.That(bridge.ClickableRoomObjectController.HasInteractable(ClickableRoomObjectKind.WindowCurtains), Is.True);
                Assert.That(bridge.ClickableRoomObjectController.HasInteractable(ClickableRoomObjectKind.Radio), Is.True);
                Assert.That(bridge.ClickableRoomObjectController.HasInteractable(ClickableRoomObjectKind.Chair), Is.True);
                Assert.That(bridge.ClickableRoomObjectController.HasInteractable(ClickableRoomObjectKind.BalconyRail), Is.True);

                // 1. DeskLamp toggles light OFF and back ON preserving exact baseline intensity & NEVER mutating sharedMaterial asset
                float baselineIntensity = backdrop.DeskLampLight.intensity;
                MeshRenderer lampMr = backdrop.CozyStudyDeskRoot.GetComponentInChildren<MeshRenderer>(true);
                Color origSharedEmission = (lampMr != null && lampMr.sharedMaterial != null && lampMr.sharedMaterial.HasProperty("_EmissionColor"))
                    ? lampMr.sharedMaterial.GetColor("_EmissionColor")
                    : Color.black;
                Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.DeskLamp), Is.True);
                Assert.That(bridge.ClickableRoomObjectController.IsDeskLampOn, Is.False);
                Assert.That(backdrop.DeskLampLight.enabled, Is.False);
                Assert.That(backdrop.DeskLampLight.intensity, Is.EqualTo(0f));
                if (lampMr != null && lampMr.sharedMaterial != null && lampMr.sharedMaterial.HasProperty("_EmissionColor"))
                {
                    Assert.That(lampMr.sharedMaterial.GetColor("_EmissionColor"), Is.EqualTo(origSharedEmission),
                        "DeskLamp toggle MUST use MaterialPropertyBlock and NEVER mutate sharedMaterial asset!");
                }

                Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.DeskLamp), Is.True);
                Assert.That(bridge.ClickableRoomObjectController.IsDeskLampOn, Is.True);
                Assert.That(backdrop.DeskLampLight.enabled, Is.True);
                Assert.That(backdrop.DeskLampLight.intensity, Is.EqualTo(baselineIntensity).Within(1e-3f));

                // 2. WindowCurtains cycles Open -> Sheer -> Closed -> Open with reversible ambient light shift
                Color origAmbientSky = RenderSettings.ambientSkyColor;
                Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Open));
                Assert.That(bridge.ClickableRoomObjectController.CurrentAmbientScale, Is.EqualTo(1.0f).Within(1e-3f));
                bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains);
                Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Sheer));
                Assert.That(bridge.ClickableRoomObjectController.CurrentAmbientScale, Is.LessThan(0.95f));
                bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains);
                Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Closed));
                Assert.That(bridge.ClickableRoomObjectController.CurrentAmbientScale, Is.LessThan(0.75f));
                bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains);
                Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Open));
                Assert.That(bridge.ClickableRoomObjectController.CurrentAmbientScale, Is.EqualTo(1.0f).Within(1e-3f));
                Assert.That(RenderSettings.ambientSkyColor.r, Is.EqualTo(origAmbientSky.r).Within(1e-3f));

                // 3. Radio starts playback / skips tracks + pulses visual glow + drives transient glance
                Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.Radio), Is.True);
                Assert.That(bridge.ClickableRoomObjectController.IsRadioActive, Is.True);
                Assert.That(bridge.ClickableRoomObjectController.IsRadioPulsing, Is.True);
                Assert.That(bridge.ClickableRoomObjectController.IsGlanceActive, Is.True);
                Assert.That(roomService.RadioToggleCount, Is.EqualTo(1));
                Assert.That(mixer.IsPlaying, Is.True);
                string firstTrackId = mixer.ActiveTrack?.Id;
                bridge.InteractWithRoomObject(ClickableRoomObjectKind.Radio);
                Assert.That(roomService.RadioToggleCount, Is.EqualTo(2));
                if (mixer.Tracks.Count > 1)
                {
                    Assert.That(mixer.ActiveTrack?.Id, Is.Not.EqualTo(firstTrackId), "Second radio click should skip track.");
                }

                // 4. BalconyRail from seated Desk IMMEDIATELY stands up (IsSeatedMode=false) + claims camera override; Chair invites back to Desk
                bridge.SetSeatedMode(true);
                Assert.That(bridge.IsSeatedMode, Is.True);
                Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.BalconyRail), Is.True);
                Assert.That(bridge.RoomNavigationController.TargetAnchor, Is.EqualTo(RoomAnchorKind.Window));
                Assert.That(bridge.IsSeatedMode, Is.False, "Clicking BalconyRail from seated Desk must immediately stand up before walking.");
                Assert.That(bridge.CameraDirector.HasExternalCameraOverride, Is.True, "Clicking BalconyRail must immediately sync camera framing.");

                Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.Chair), Is.True);
                Assert.That(bridge.RoomNavigationController.TargetAnchor, Is.EqualTo(RoomAnchorKind.Desk));

                // Foley helper string API succeeds cleanly across all kinds
                Assert.That(mixer.PlayFoley("lamp", 0.8f), Is.True);
                Assert.That(mixer.PlayFoley("curtain", 0.8f), Is.True);
                Assert.That(mixer.PlayFoley("radio", 0.8f), Is.True);
                Assert.That(mixer.PlayFoley("teacup", 0.8f), Is.True);
                Assert.That(roomService.FoleyPlayCount, Is.GreaterThanOrEqualTo(6));
                Assert.That(speeches.Count, Is.GreaterThanOrEqualTo(6));

                // Transparent Overlay hides room interactables & rejects clicks
                bridge.SetDesktopOverlayMode(true);
                Assert.That(bridge.ClickableRoomObjectController.IsOverlayHidden, Is.True);
                Assert.That(bridge.ClickableRoomObjectController.IsInteractablesVisible, Is.False);
                Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.DeskLamp), Is.False);
                bridge.SetDesktopOverlayMode(false);
                Assert.That(bridge.ClickableRoomObjectController.IsInteractablesVisible, Is.True);

                // Open-Floor DanceMode & AsmrHeadRest both hide Prop_InteractiveRadio & room interactables cleanly
                bridge.DanceController.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
                bridge.StepInteractivePlayForPreview(0.03f);
                Assert.That(bridge.ClickableRoomObjectController.IsModeHidden, Is.True);
                Assert.That(bridge.ClickableRoomObjectController.IsInteractablesVisible, Is.False);
                bridge.DanceController.ExitDanceMode();
                bridge.StepInteractivePlayForPreview(0.03f);
                Assert.That(bridge.ClickableRoomObjectController.IsModeHidden, Is.False);
                Assert.That(bridge.ClickableRoomObjectController.IsInteractablesVisible, Is.True);

                bridge.ActivityController.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
                bridge.StepInteractivePlayForPreview(0.03f);
                Assert.That(bridge.ClickableRoomObjectController.IsInteractablesVisible, Is.False, "AsmrHeadRest must hide Prop_InteractiveRadio cleanly.");
                bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
                bridge.StepInteractivePlayForPreview(0.03f);
                Assert.That(bridge.ClickableRoomObjectController.IsInteractablesVisible, Is.True, "Exiting AsmrHeadRest must restore room interactables.");
            }
            finally
            {
                mixer.Shutdown();
            }
        }

        [Test]
        public void RoomNavigation_All5AnchorsAcross6Presets_FloorClearanceZeroSink_OverlayGuard_AndPriorityYields()
        {
            BuildSyntheticHumanoidRig(out MiyukiUnityBridge bridge, out _, out MiyukiActivityController activity, out MiyukiDanceController dance, out _, out MiyukiCameraDirector camDir);

            // Verify all 6 presets x 5 anchors return valid finite poses
            StudioBackdropPreset[] presets =
            {
                StudioBackdropPreset.CozyStudyDesk,
                StudioBackdropPreset.ModernLoft,
                StudioBackdropPreset.CafeWindow,
                StudioBackdropPreset.NightBalcony,
                StudioBackdropPreset.AnimeRoom,
                StudioBackdropPreset.StudioStage
            };
            RoomAnchorKind[] anchors =
            {
                RoomAnchorKind.Desk,
                RoomAnchorKind.Sofa,
                RoomAnchorKind.Window,
                RoomAnchorKind.Balcony,
                RoomAnchorKind.CloseUp
            };
            foreach (StudioBackdropPreset p in presets)
            {
                foreach (RoomAnchorKind a in anchors)
                {
                    RoomAnchorPose pose = MiyukiRoomNavigationController.GetAnchorPose(p, a);
                    Assert.That(pose.Kind, Is.EqualTo(a));
                    Assert.That(pose.CameraFov, Is.InRange(18f, 60f));
                    Assert.That(float.IsNaN(pose.Position.x), Is.False);
                }
            }

            // Walk Desk -> Window -> CloseUp -> Sofa -> Desk verifying floor clearance >= 0.002m & desk clearance
            bridge.SetBackdropPreset("Cozy Study Desk");
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window), Is.True);
            Assert.That(bridge.IsWalkingBetweenAnchors, Is.True);

            float lowestObservedFootY = float.MaxValue;
            for (int i = 0; i < 160 && bridge.IsWalkingBetweenAnchors; i++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.StepInteractivePlayForPreview(0.03f);
                lowestObservedFootY = Mathf.Min(lowestObservedFootY, bridge.RoomNavigationController.LastMinFootY);
                Assert.That(bridge.AvatarRoot.transform.position.z, Is.LessThan(0.18f),
                    "Walking path in CozyStudyDesk must never clip through Desk_Body (z >= 0.22).");
            }
            Assert.That(bridge.IsWalkingBetweenAnchors, Is.False);
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Window));
            Assert.That(lowestObservedFootY, Is.GreaterThanOrEqualTo(0.002f),
                $"Floor-guarded foot planting must maintain minFootY >= 0.002m (got {lowestObservedFootY:F4}m).");
            Assert.That(camDir.HasExternalCameraOverride, Is.True, "Window anchor should sync camera framing.");

            // Walk to CloseUp and back to Desk
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.CloseUp), Is.True);
            for (int i = 0; i < 120 && bridge.IsWalkingBetweenAnchors; i++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.StepInteractivePlayForPreview(0.03f);
                Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(0.002f));
            }
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.CloseUp));

            // Transparent Overlay Guard disables room walking and snaps home
            bridge.SetDesktopOverlayMode(true);
            Assert.That(bridge.RoomNavigationController.IsDisabledForOverlay, Is.True);
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Desk));
            Assert.That(Vector3.Distance(bridge.AvatarRoot.transform.position, Vector3.zero), Is.LessThan(0.01f));
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window), Is.False, "Overlay mode MUST disable room walking.");
            Assert.That(camDir.HasExternalCameraOverride, Is.False);
            bridge.SetDesktopOverlayMode(false);

            // AsmrHeadRest & DanceMode priority guards cancel walks and return cleanly to home
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Sofa), Is.True);
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            Assert.That(bridge.IsWalkingBetweenAnchors, Is.False);
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Desk));
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window), Is.False, "AsmrHeadRest must block room walking.");

            activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Balcony), Is.True);
            dance.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            Assert.That(bridge.IsWalkingBetweenAnchors, Is.False);
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Desk));
            dance.ExitDanceMode();
        }

        [Test]
        public void TactileReactionService_Phase1BPropsRoomObjectsAndAnchors_HaveBilingualPoolsAndDebounce()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var llm = new MockLlmProvider { LastConnectionState = LlmConnectionState.Connected };
            using var service = new TactileReactionService(llm, repo, bus, clock);

            foreach (InteractivePropKind prop in new[] { InteractivePropKind.TeaCup, InteractivePropKind.Snack, InteractivePropKind.Plushie, InteractivePropKind.Notebook, InteractivePropKind.Umbrella })
            {
                var pool = TactileReactionService.GetPropFallbackPool(prop);
                Assert.That(pool.Count, Is.GreaterThanOrEqualTo(6), $"Prop {prop} needs >= 6 bilingual fallback lines.");
            }
            foreach (ClickableRoomObjectKind obj in new[] { ClickableRoomObjectKind.DeskLamp, ClickableRoomObjectKind.WindowCurtains, ClickableRoomObjectKind.Radio, ClickableRoomObjectKind.Chair, ClickableRoomObjectKind.BalconyRail })
            {
                var pool = TactileReactionService.GetRoomObjectFallbackPool(obj);
                Assert.That(pool.Count, Is.GreaterThanOrEqualTo(6), $"Room object {obj} needs >= 6 bilingual fallback lines.");
            }

            TactileReactionResult live = service.ReactToPropHandOffAsync(InteractivePropKind.Plushie, publishSpeech: false).GetAwaiter().GetResult();
            Assert.That(live.UsedLiveLlm, Is.True);
            Assert.That(llm.CallCount, Is.EqualTo(1));

            // Within 4.5s debounce cooldown -> instant bilingual offline fallback without extra LLM call
            clock.AdvanceSeconds(1.2f);
            TactileReactionResult debounced = service.ReactToRoomObjectAsync(ClickableRoomObjectKind.DeskLamp, "Off", publishSpeech: false).GetAwaiter().GetResult();
            Assert.That(debounced.UsedLiveLlm, Is.False);
            Assert.That(debounced.WasDebounced, Is.True);
            Assert.That(string.IsNullOrWhiteSpace(debounced.EnglishText), Is.False);
            Assert.That(string.IsNullOrWhiteSpace(debounced.JapaneseText), Is.False);
            Assert.That(llm.CallCount, Is.EqualTo(1));
        }

        [Test]
        public void CompanionUi_PropAndRoomAnchorBars_NonOverlappingLayout_VisibilityGuards_AndLineCapContracts()
        {
            BuildSyntheticHumanoidRig(out MiyukiUnityBridge bridge, out _, out MiyukiActivityController activity, out _, out _, out _);

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus, bridge);
            ctx.RegisterService<ICompanionStorage>(repo);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                ui.View.ApplyWindowLayout(DesktopWindowMode.Studio);
                InteractiveRoomAndPropsView rp = ui.View.InteractiveRoomPropsView;
                Assert.That(rp, Is.Not.Null);

                // Hidden in default Assistant mode
                Assert.That(ui.ActiveWorkspaceMode, Is.EqualTo(DesktopWorkspaceMode.Assistant));
                Assert.That(rp.PropBarRoot.activeSelf, Is.False);
                Assert.That(rp.RoomAnchorBarRoot.activeSelf, Is.False);

                // Visible in Companion mode with zero overlap against PillDock, MiniMusic, and ToyBar
                ui.SetWorkspaceMode(DesktopWorkspaceMode.Companion);
                Assert.That(rp.PropBarRoot.activeSelf, Is.True);
                Assert.That(rp.RoomAnchorBarRoot.activeSelf, Is.True);

                float anchorRight = rp.RoomAnchorBarRect.anchoredPosition.x + rp.RoomAnchorBarRect.sizeDelta.x;
                float dockLeft = 640f - ui.View.StudioPillDockRect.sizeDelta.x * 0.5f;
                float dockRight = 640f + ui.View.StudioPillDockRect.sizeDelta.x * 0.5f;
                float propLeft = 1280f + rp.PropBarRect.anchoredPosition.x - rp.PropBarRect.sizeDelta.x;
                Assert.That(anchorRight, Is.LessThanOrEqualTo(dockLeft - 40f), "RoomAnchorBar must clear StudioPillDock horizontally.");
                Assert.That(propLeft, Is.GreaterThanOrEqualTo(dockRight + 40f), "PropBar must clear StudioPillDock horizontally.");

                float toyTop = ui.View.WorkspaceModeView.ToyBarRect.anchoredPosition.y + ui.View.WorkspaceModeView.ToyBarRect.sizeDelta.y;
                Assert.That(rp.PropBarRect.anchoredPosition.y, Is.GreaterThanOrEqualTo(toyTop + 4f), "PropBar must clear ToyBar vertically.");
                float miniMusicTop = ui.View.StudioMiniMusicRect.anchoredPosition.y + ui.View.StudioMiniMusicRect.sizeDelta.y;
                Assert.That(rp.RoomAnchorBarRect.anchoredPosition.y, Is.GreaterThanOrEqualTo(miniMusicTop + 4f), "RoomAnchorBar must clear MiniMusicBar vertically.");

                // Click Prop & Anchor buttons
                rp.PropPlushButton.onClick.Invoke();
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.Plushie));
                // Switching to Assistant mode hides BOTH bars cleanly even if a prop was active
                ui.SetWorkspaceMode(DesktopWorkspaceMode.Assistant);
                Assert.That(rp.PropBarRoot.activeSelf, Is.False);
                Assert.That(rp.RoomAnchorBarRoot.activeSelf, Is.False);
                ui.SetWorkspaceMode(DesktopWorkspaceMode.Companion);
                Assert.That(rp.PropBarRoot.activeSelf, Is.True);
                Assert.That(rp.RoomAnchorBarRoot.activeSelf, Is.True);
                rp.PropPlushButton.onClick.Invoke();
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));

                rp.AnchorWindowButton.onClick.Invoke();
                Assert.That(bridge.RoomNavigationController.TargetAnchor, Is.EqualTo(RoomAnchorKind.Window));

                // AsmrHeadRest hides both bars
                activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
                ui.Tick(0.05f);
                Assert.That(rp.PropBarRoot.activeSelf, Is.False);
                Assert.That(rp.RoomAnchorBarRoot.activeSelf, Is.False);

                // Overlay mode hides both bars
                activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
                bridge.SetDesktopOverlayMode(true);
                ui.Tick(0.05f);
                Assert.That(rp.PropBarRoot.activeSelf, Is.False);
                Assert.That(rp.RoomAnchorBarRoot.activeSelf, Is.False);
                bridge.SetDesktopOverlayMode(false);
            }
            finally
            {
                ui.Shutdown();
            }

            // Explicit guardrail checks: line caps and zero DllImport in UI
            string scriptsDir = Path.Combine(Application.dataPath, "Scripts");
            string cursorPath = Path.Combine(scriptsDir, "Services", "Behavior", "DesktopCursorAndTouchController.cs");
            int cursorLines = File.ReadAllLines(cursorPath).Length;
            Assert.That(cursorLines, Is.LessThan(650), $"DesktopCursorAndTouchController.cs must stay < 650 lines (got {cursorLines}).");

            string uiControllersDir = Path.Combine(scriptsDir, "UI", "Controllers");
            foreach (string file in Directory.GetFiles(uiControllersDir, "*.cs", SearchOption.AllDirectories))
            {
                int lines = File.ReadAllLines(file).Length;
                Assert.That(lines, Is.LessThan(650), $"{Path.GetFileName(file)} must stay < 650 lines (got {lines}).");
                Assert.That(File.ReadAllText(file), Does.Not.Contain("DllImport"));
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopCustomDanceStudioTests
    {
        private sealed class FakeLlmProvider : ILlmProvider
        {
            private readonly string _reply;
            private readonly bool _usedFallback;

            public FakeLlmProvider(string reply, bool usedFallback = false)
            {
                _reply = reply;
                _usedFallback = usedFallback;
            }

            public LlmConnectionState LastConnectionState => _usedFallback ? LlmConnectionState.FallbackOffline : LlmConnectionState.Connected;
            public string ActiveBackendLabel => "MockLLM";

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "mock-model" });

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "mock-model" });

            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default)
                => Task.FromResult(!_usedFallback);

            public Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
            {
                return Task.FromResult(new LlmChatResponse(
                    rawText: _reply,
                    cleanText: _reply,
                    emotion: "happy",
                    gesture: "Idle",
                    usedFallback: _usedFallback,
                    statusNote: "Mock",
                    tokensPerSec: 30f,
                    modelUsed: "mock-model"));
            }
        }

        private sealed class StubPoseHost : MonoBehaviour, IMiyukiAvatarPoseHost
        {
            public string LastClipName { get; private set; }
            public int ClipEvaluationCount { get; private set; }
            public GameObject AvatarRootGameObject => null;
            public bool IsSeatedMode => false;
            public bool IsDesktopOverlayMode => false;
            public float RestHipsHeightMeters => 0.85f;
            public void EvaluateClipPoseImmediate(string clipName, float timeSec) { }
            public void ResetOverlayFootPlantState() { }
            public void SetSeatedMode(bool seated) { }
            public void SetAsmrEyeGaze(float upWeight01, float convergenceDeg = 1.6f) { }
            public void SetSeatedDrapeWeights(float sitChairWeight01, float leanDeskWeight01 = 0f) { }
            public void ClearDanceFacialOverrides() { }
            public void SyncSeatedStateToActivePresetPublic() { }
            public Vector3 GetHipsWorldPosition() => new Vector3(0f, 0.85f, 0f);
            public void ApplyCharacterSpaceAdditiveDelta(HumanBodyBones boneId, float pitchDeg, float yawDeg, float rollDeg) { }
            public void RestoreRestPosesPublic() { }
            public void SettleSpringBonesForPreviewPublic() { }
            public bool CaptureCurrentDancePoseSnapshot(Dictionary<Transform, Quaternion> outBoneLocalRotations, out Vector3 outHipsLocalPosition) { outHipsLocalPosition = Vector3.zero; return false; }
            public void BlendCurrentDancePoseFromSnapshot(Dictionary<Transform, Quaternion> fromBoneLocalRotations, Vector3 fromHipsLocalPosition, float normalizedWeight, bool clampOverlayRoot, float maxOverlayRootMeters) { }
            public void ApplyOverlayFootPlanting(float dt) { }
            public void ApplyDanceFootGrounding(float dt, bool isOverlayClamped, bool hasExplicitFootIk = false) { }
            public void EnsureDanceFeetAboveFloor(float clearanceMeters = 0.002f) { }
            public void ApplyDanceHipsOffset(Vector3 hipsOffsetCharSpace) { }
            public void ApplyDanceBoneNormalizedRotation(HumanBodyBones boneId, Quaternion normalizedCharRotation) { }
            public void ApplyVmdFootIk(in VmdEvaluatedPose vmdPose) { }
            public void ResetHumanoidNonFingerBonesToVrmaTPose() { }
            public void ApplyVrmaHipsOffset(Vector3 hipsOffsetCharSpace) { }
            public void ApplyVrmaBoneNormalizedRotation(HumanBodyBones boneId, Quaternion normalizedCharRotation) { }
            public void EvaluateBuiltInDanceClipAtTime(string routineId, float timeSeconds, bool clampOverlayRoot, float maxOverlayRootMeters)
            {
                LastClipName = routineId;
                ClipEvaluationCount++;
            }
            public bool SampleActiveSpeechVisemesForDance(float dt, Dictionary<string, float> outWeights) => false;
            public void ApplyDanceFacialWeights(Dictionary<string, float> weights) { }
            public void ApplyDanceVrmaLookAt(LookAtInput? lookAt) { }
        }

        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs => 1765200000000L;
            public DateTime LocalNow => new DateTime(2026, 12, 11, 15, 0, 0);
            public float RealtimeSinceStartup => 1f;
        }

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }
            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => new WindowRect(0, 0, 1280, 720);
            public void SetWindowRect(int x, int y, int width, int height) { }
            public Vector2Int GetCursorScreenPos() => new Vector2Int(640, 360);
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) { cx = 640; cy = 360; cw = 1280; ch = 720; return true; }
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
            public bool IsSpeaking => false;
            public string ActiveVoiceName => "Stub";
            public void Speak(string text, float rate, float volume) { }
            public void Stop() { }
            public void Dispose() { }
        }

        private string _tempDir;
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiRound24C_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;

            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();

            try
            {
                if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
            }
            catch
            {
            }
        }

        [Test]
        public void ChoreographySequenceSerializer_ValidatesCapsAndSanitizesRoundTrip()
        {
            Assert.AreEqual(10, ChoreographyMoveCatalog.Moves.Count);

            Assert.IsFalse(ChoreographySequenceSerializer.TryFromJson("", out _, out _));
            Assert.IsFalse(ChoreographySequenceSerializer.TryFromJson("[]", out _, out _));

            string oversized = "{\"id\":\"big\",\"slots\":[],\"promptSummary\":\"" + new string('a', 270 * 1024) + "\"}";
            Assert.IsFalse(ChoreographySequenceSerializer.TryFromJson(oversized, out _, out string sizeErr));
            StringAssert.Contains("limit", sizeErr.ToLowerInvariant());

            var dirty = new ChoreographySequenceDto
            {
                id = "bad id!!",
                title = "  ",
                bpm = 999f,
                totalBeats = 16,
                stageMode = "UnknownStage",
                slots = new List<ChoreographyBeatSlot>
                {
                    new ChoreographyBeatSlot { beatIndex = 0, moveId = "StarSpin", expression = "ANGRY_UNKNOWN", cameraCue = "Weird", energyScale = 5f },
                    new ChoreographyBeatSlot { beatIndex = 1, moveId = "UnknownMove", expression = "happy", cameraCue = "Close", energyScale = 0.1f }
                }
            };

            ChoreographySequenceDto clean = ChoreographySequenceSerializer.Sanitize(dirty);
            Assert.AreEqual(180f, clean.bpm, 0.01f);
            Assert.AreEqual(16, clean.totalBeats);
            Assert.AreEqual(16, clean.slots.Count);
            Assert.AreEqual("CozyRoomOpenFloor", clean.stageMode);
            Assert.AreEqual("StarSpin", clean.slots[0].moveId);
            Assert.AreEqual(1.8f, clean.slots[0].energyScale, 0.01f);
            Assert.AreEqual("IdolWave", clean.slots[1].moveId);
            Assert.AreEqual("happy", clean.slots[1].expression);
            Assert.AreEqual("Close", clean.slots[1].cameraCue);
            Assert.AreEqual(0.4f, clean.slots[1].energyScale, 0.01f);

            string json = ChoreographySequenceSerializer.ToJson(clean, prettyPrint: false);
            Assert.IsTrue(ChoreographySequenceSerializer.TryFromJson(json, out ChoreographySequenceDto parsed, out string parseErr), parseErr);
            Assert.AreEqual(16, parsed.slots.Count);
            Assert.AreEqual("StarSpin", parsed.slots[0].moveId);
        }

        [Test]
        public async Task TextToDanceService_SupportsLlmJsonAndOfflineKeywordHeuristics()
        {
            string mockJson = "```json\n[{\"moveId\":\"IdolWave\",\"expression\":\"happy\"},{\"moveId\":\"StarSpin\",\"expression\":\"surprised\"}]\n```";
            var onlineSvc = new TextToDanceService(new FakeLlmProvider(mockJson, usedFallback: false));
            ChoreographySequenceDto llmSeq = await onlineSvc.GenerateFromPromptAsync("sparkling crystal idol", 132f, 16);
            Assert.IsTrue(onlineSvc.LastGenerationUsedLlm);
            Assert.AreEqual(16, llmSeq.slots.Count);
            Assert.AreEqual("IdolWave", llmSeq.slots[0].moveId);
            Assert.AreEqual("StarSpin", llmSeq.slots[1].moveId);
            Assert.AreEqual("CrystalHoloStage", llmSeq.stageMode);

            var offlineSvc = new TextToDanceService(new FakeLlmProvider(string.Empty, usedFallback: true));
            ChoreographySequenceDto chillSeq = await offlineSvc.GenerateFromPromptAsync("chill mellow lo-fi sway", 120f, 16);
            Assert.IsFalse(offlineSvc.LastGenerationUsedLlm);
            Assert.AreEqual(92f, chillSeq.bpm, 0.01f);
            Assert.AreEqual("CozyRoomOpenFloor", chillSeq.stageMode);

            ChoreographySequenceDto fastSeq = await offlineSvc.GenerateFromPromptAsync("energetic pop dance", 120f, 16);
            Assert.AreEqual(136f, fastSeq.bpm, 0.01f);
            Assert.AreEqual("HeartFinale", fastSeq.slots[15].moveId);

            string savedPath = offlineSvc.SaveChoreography(fastSeq, _tempDir);
            Assert.IsTrue(File.Exists(savedPath));
            StringAssert.EndsWith(".choreo.json", savedPath);
        }

        [Test]
        public void MiyukiDanceController_PlaysCustomChoreographyAndAdvancesBeats()
        {
            var dcGo = new GameObject("DanceCtrl_24C");
            _created.Add(dcGo);
            var host = dcGo.AddComponent<StubPoseHost>();
            var dc = dcGo.AddComponent<MiyukiDanceController>();
            dc.ConfigureReferences(host, null, null, null, null);

            var svc = new TextToDanceService();
            ChoreographySequenceDto seq = svc.BuildDeterministicChoreographyFromPrompt("crystal idol spin", 120f, 16);

            int beatEvents = 0;
            int lastBeat = -1;
            dc.OnChoreographyBeatChanged += beat =>
            {
                beatEvents++;
                lastBeat = beat;
            };

            dc.PlayCustomChoreography(seq, autoPlayMusic: false);
            Assert.IsTrue(dc.IsDanceActive);
            Assert.AreEqual(DanceRoutineKind.CustomChoreography, dc.ActiveKind);
            Assert.AreEqual(0, dc.ActiveChoreographyBeatIndex);

            // 120 BPM = 0.5s/beat; StepDancePose clamps dt <= 0.1s per step
            for (int i = 0; i < 6; i++)
            {
                dc.StepDancePose(0.1f);
            }
            Assert.AreEqual(1, dc.ActiveChoreographyBeatIndex);
            Assert.GreaterOrEqual(beatEvents, 1);
            Assert.AreEqual(1, lastBeat);
            Assert.GreaterOrEqual(host.ClipEvaluationCount, 6);

            string choreoPath = svc.SaveChoreography(seq, _tempDir);
            Assert.IsTrue(dc.LoadCustomChoreographyFile(choreoPath, enterDanceIfInactive: true));
            Assert.AreEqual(DanceRoutineKind.CustomChoreography, dc.ActiveKind);
        }

        [Test]
        public void MixamoFbxImportService_ValidatesHeadersAndBuildsSafeBlenderArgs()
        {
            string binFbx = Path.Combine(_tempDir, "valid_bin.fbx");
            byte[] binHeader = Encoding.ASCII.GetBytes("Kaydara FBX Binary  \0\x1a\x00");
            byte[] binFull = new byte[64];
            Buffer.BlockCopy(binHeader, 0, binFull, 0, binHeader.Length);
            File.WriteAllBytes(binFbx, binFull);
            Assert.IsTrue(MixamoFbxImportService.ValidateFbxFile(binFbx, out string binErr), binErr);

            string asciiFbx = Path.Combine(_tempDir, "valid_ascii.fbx");
            File.WriteAllText(asciiFbx, "; FBX 7.4.0 project file\nFBXHeaderExtension: {}\n");
            Assert.IsTrue(MixamoFbxImportService.ValidateFbxFile(asciiFbx, out string asciiErr), asciiErr);

            string badFbx = Path.Combine(_tempDir, "bad.fbx");
            File.WriteAllBytes(badFbx, Encoding.ASCII.GetBytes("NOT_FBX_AT_ALL_000000000000000000000"));
            Assert.IsFalse(MixamoFbxImportService.ValidateFbxFile(badFbx, out _));

            string scriptPath = MixamoFbxImportService.FindFbxToVrmaScriptPath();
            Assert.IsFalse(string.IsNullOrEmpty(scriptPath), "Expected tools/mocap/fbx_to_vrma.py to be discoverable.");

            IReadOnlyList<string> args = MixamoFbxImportService.BuildBlenderArguments(
                binFbx,
                Path.Combine(_tempDir, "out.vrma"),
                string.Empty,
                scriptPath);
            CollectionAssert.Contains(args, "--background");
            CollectionAssert.Contains(args, "--python");
            CollectionAssert.Contains(args, "--input");
            CollectionAssert.Contains(args, "--output");

            Assert.Throws<ArgumentException>(() => MixamoFbxImportService.BuildBlenderArguments(
                binFbx + "\" && calc",
                Path.Combine(_tempDir, "out.vrma"),
                string.Empty,
                scriptPath));
        }

        [Test]
        public void DesktopUiAndAppInvariants_RemainIntactWithDanceStudioModal()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();

            var appGo = new GameObject("TestApp_24C");
            _created.Add(appGo);
            var app = appGo.AddComponent<DesktopCompanionApp>();
            app.InitializeApp();

            try
            {
                Assert.AreEqual(15, app.Modules.Count, "All 15 ICompanionModules (including TextToDanceService) must be registered in app.Modules.");
                Assert.IsNotNull(app.GetModule<TextToDanceService>());
                Assert.IsNotNull(app.TextToDanceService);
                Assert.IsNotNull(app.MixamoFbxImportService);

                DesktopUiView view = app.CompanionUi.View;
                Assert.AreEqual(3, view.DanceRoutineButtons.Count);
                Assert.IsNotNull(view.DanceStudioOpenButton);
                Assert.AreEqual(new Vector2(648f, 38f), view.StudioDanceBarRect.sizeDelta);
                Assert.AreEqual(10, view.DanceStudioBrushButtons.Count);
                Assert.AreEqual(16, view.DanceStudioBeatButtons.Count);

                app.WindowController.SetMode(DesktopWindowMode.Studio);
                view.ApplyWindowLayout(DesktopWindowMode.Studio);
                Assert.LessOrEqual(view.DanceStudioModalRect.sizeDelta.x, 404f);
                Assert.LessOrEqual(view.DanceStudioModalRect.sizeDelta.y, 456f);

                app.WindowController.SetMode(DesktopWindowMode.Overlay);
                view.ApplyWindowLayout(DesktopWindowMode.Overlay);
                Assert.LessOrEqual(view.DanceStudioModalRect.sizeDelta.x, 412f);
                Assert.LessOrEqual(view.DanceStudioModalRect.sizeDelta.y, 444f);
            }
            finally
            {
                app.ShutdownApp();
            }

            string uiDir = Path.GetFullPath(Path.Combine(Application.dataPath, "Scripts", "UI"));
            foreach (string cs in Directory.GetFiles(uiDir, "*.cs"))
            {
                string src = File.ReadAllText(cs);
                StringAssert.DoesNotContain("DllImport", src, $"DllImport forbidden in UI/{Path.GetFileName(cs)}");
            }
        }

        [Test]
        public void DanceStudioModal_SyncsBpmAndBeatGrid_WhenExternalChoreographyPlays()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();

            var bridgeGo = new GameObject("Bridge_24C");
            _created.Add(bridgeGo);
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var dc = bridgeGo.AddComponent<MiyukiDanceController>();
            dc.ConfigureReferences(bridge, null, null, null, null);
            bridge.ResolveReferences();

            var appGo = new GameObject("TestApp_Sync24C");
            _created.Add(appGo);
            var app = appGo.AddComponent<DesktopCompanionApp>();
            app.InitializeApp();

            try
            {
                DesktopUiView view = app.CompanionUi.View;
                ChoreographySequenceDto seq = app.TextToDanceService.BuildDeterministicChoreographyFromPrompt(
                    "sparkling crystal idol spin",
                    128f,
                    16);

                app.CompanionUi.OpenDanceStudioModal();
                bridge.DanceController.PlayCustomChoreography(seq, autoPlayMusic: false);

                Assert.AreEqual("128 BPM", view.DanceStudioBpmLabel.text);
                StringAssert.Contains("Spin", view.DanceStudioBeatLabels[1].text);
                StringAssert.Contains("Bounce", view.DanceStudioBeatLabels[5].text);

                bridge.DanceController.ExitDanceMode();
                app.CompanionUi.CloseAllDrawers();
            }
            finally
            {
                app.ShutdownApp();
            }
        }

        [Test]
        public void CustomChoreography_MoveTransition_CrossFadesOnExactTransitionFrameWithoutPop()
        {
            var bridgeGo = new GameObject("Bridge_ChoreoSmooth");
            _created.Add(bridgeGo);
            var hips = new GameObject("J_Bip_C_Hips").transform;
            hips.SetParent(bridgeGo.transform, false);
            hips.localPosition = new Vector3(0f, 0.90f, 0f);
            var spine = new GameObject("J_Bip_C_Spine").transform;
            spine.SetParent(hips, false);
            spine.localRotation = Quaternion.identity;

            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var dc = bridgeGo.AddComponent<MiyukiDanceController>();
            dc.ConfigureReferences(bridge, null, null, null, null);
            bridge.ResolveReferences();

            var clips = new List<MiyukiUnityBridge.GestureClipData>
            {
                new MiyukiUnityBridge.GestureClipData
                {
                    name = "Dance_Cozy_Pop_Groove",
                    duration = 2f,
                    loop = true,
                    includesLowerBodyPose = true,
                    tracks = new List<MiyukiUnityBridge.BonePoseTrack>
                    {
                        new MiyukiUnityBridge.BonePoseTrack
                        {
                            humanoidBone = "spine",
                            boneTransform = spine,
                            times = new[] { 0f, 2f },
                            rotations = new[] { Quaternion.Euler(0f, 0f, 0f), Quaternion.Euler(0f, 0f, 0f) }
                        }
                    }
                },
                new MiyukiUnityBridge.GestureClipData
                {
                    name = "Dance_Crystal_Idol_Step",
                    duration = 2f,
                    loop = true,
                    includesLowerBodyPose = true,
                    tracks = new List<MiyukiUnityBridge.BonePoseTrack>
                    {
                        new MiyukiUnityBridge.BonePoseTrack
                        {
                            humanoidBone = "spine",
                            boneTransform = spine,
                            times = new[] { 0f, 2f },
                            rotations = new[] { Quaternion.Euler(0f, 80f, 0f), Quaternion.Euler(0f, 80f, 0f) }
                        }
                    }
                }
            };
            bridge.RebindAvatarRoot(bridgeGo, null, clips);

            var seq = new ChoreographySequenceDto
            {
                id = "smooth_transition_test",
                title = "Smooth Transition",
                bpm = 120f,
                slots = new List<ChoreographyBeatSlot>
                {
                    new ChoreographyBeatSlot { beatIndex = 0, moveId = "PopBounce", expression = "happy" },
                    new ChoreographyBeatSlot { beatIndex = 1, moveId = "StarSpin", expression = "happy" }
                }
            };

            dc.PlayCustomChoreography(seq, autoPlayMusic: false);
            dc.StepDancePose(0.016f); // beat 0 -> ~0 deg
            float angleBeat0 = Quaternion.Angle(Quaternion.identity, spine.localRotation);
            Assert.That(angleBeat0, Is.LessThan(5f));

            // Advance just past beat 1 boundary (0.50s at 120 BPM) in small frames so move changes on an exact frame
            float t = 0.016f;
            float maxFrameJumpDeg = 0f;
            Quaternion prevRot = spine.localRotation;
            while (t < 0.70f)
            {
                dc.StepDancePose(0.016f);
                t += 0.016f;
                float frameDelta = Quaternion.Angle(prevRot, spine.localRotation);
                if (frameDelta > maxFrameJumpDeg) maxFrameJumpDeg = frameDelta;
                prevRot = spine.localRotation;
            }

            Assert.That(maxFrameJumpDeg, Is.LessThan(25f),
                $"Custom choreography beat transition must crossfade on the exact transition frame without a 1-frame 80-deg pop (max delta={maxFrameJumpDeg:F1} deg).");
            Assert.That(Quaternion.Angle(Quaternion.identity, spine.localRotation), Is.GreaterThan(45f),
                "Spine must converge toward the target move pose across the crossfade window.");
            dc.ExitDanceMode();
        }
    }
}

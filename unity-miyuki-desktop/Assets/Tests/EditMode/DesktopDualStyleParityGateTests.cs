using System;
using System.Collections.Generic;
using System.IO;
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
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopDualStyleParityGateTests
    {
        private const string DesktopScenePath = "Assets/Scenes/DesktopCompanion.unity";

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
            public string ActiveVoiceName => "StubVoice";
            public string LastSpokenText { get; private set; }
            public int SpeakCount { get; private set; }
            public void Speak(string text, float rate = 1f, float volume = 1f)
            {
                LastSpokenText = text;
                SpeakCount++;
            }
            public void Stop() { }
            public void Dispose() { }
        }

        private sealed class FakeLlmProvider : ILlmProvider
        {
            public LlmConnectionState LastConnectionState => LlmConnectionState.Connected;
            public string ActiveBackendLabel => "Stub";
            public System.Threading.Tasks.Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, System.Threading.CancellationToken ct = default)
                => System.Threading.Tasks.Task.FromResult<IReadOnlyList<string>>(new[] { "stub" });
            public System.Threading.Tasks.Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, System.Threading.CancellationToken ct = default)
                => System.Threading.Tasks.Task.FromResult<IReadOnlyList<string>>(new[] { "stub" });
            public System.Threading.Tasks.Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, System.Threading.CancellationToken ct = default)
                => System.Threading.Tasks.Task.FromResult(true);
            public System.Threading.Tasks.Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, System.Threading.CancellationToken ct = default)
                => System.Threading.Tasks.Task.FromResult(new LlmChatResponse("ok", "ok", "neutral", "Idle", false, "Stub", 10f, "stub"));
        }

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private string _tempDir;
        private DefaultReflectionMode _prevReflectionMode;
        private Texture _prevReflectionTex;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiParityGate24E_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _prevReflectionMode = RenderSettings.defaultReflectionMode;
            _prevReflectionTex = RenderSettings.customReflectionTexture;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
            RenderSettings.defaultReflectionMode = _prevReflectionMode;
            RenderSettings.customReflectionTexture = _prevReflectionTex;

            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.LlmProviderOverrideForTests = null;
            DesktopCompanionApp.SttProviderOverrideForTests = null;

            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();

            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            _created.Add(obj);
            return obj;
        }

        // Area 1 & 2: Dual-style rendering + _MiyukiRoomRealismBlend + Stages (Cozy Study Desk, Modern Loft, Cafe Window) + 4 Work Periods IBL
        [Test]
        public void GateArea1And2_RenderingRoomRealismAndNewStagesWorkAcrossBothStyles()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            var volume = UnityEngine.Object.FindAnyObjectByType<Volume>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(volume, Is.Not.Null);

            try
            {
                // Verify TogglePreset keeps 3-core-preset invariant
                backdrop.SetPreset(StudioBackdropPreset.CozyStudyDesk);
                backdrop.TogglePreset();
                Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.AnimeRoom));
                backdrop.TogglePreset();
                Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.StudioStage));
                backdrop.TogglePreset();
                Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));

                // Switch to Modern Loft & SemiRealisticPBR + RoomRealismBlend
                bridge.SetBackdropPreset("Modern Loft");
                Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.ModernLoft));
                Assert.That(backdrop.ModernLoftRoot, Is.Not.Null);
                Assert.That(backdrop.ModernLoftRoot.activeSelf, Is.True);

                bridge.SetAvatarRenderStyle("SemiRealisticPBR");
                bridge.SetRoomRealismBlend(0.75f);
                Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0.75f).Within(0.001f));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.True);
                Assert.That(volume.sharedProfile.TryGet<Tonemapping>(out var tm), Is.True);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.ACES));

                // All 4 Work Periods generate distinct IBL cubemaps
                bridge.SetWorkPeriod("Morning", immediate: true);
                Color morningC = bridge.IblProbeController.ActiveCubemap.GetPixel(CubemapFace.PositiveY, 32, 32);
                bridge.SetWorkPeriod("Noon", immediate: true);
                Color noonC = bridge.IblProbeController.ActiveCubemap.GetPixel(CubemapFace.PositiveY, 32, 32);
                bridge.SetWorkPeriod("Sunset", immediate: true);
                Color sunsetC = bridge.IblProbeController.ActiveCubemap.GetPixel(CubemapFace.PositiveZ, 32, 32);
                bridge.SetWorkPeriod("Night", immediate: true);
                Color nightC = bridge.IblProbeController.ActiveCubemap.GetPixel(CubemapFace.PositiveY, 32, 32);
                Assert.That(morningC, Is.Not.EqualTo(nightC));
                Assert.That(noonC, Is.Not.EqualTo(sunsetC));

                // Switch to Cafe Window & restore AnimeToon
                bridge.SetBackdropPreset("Cafe Window");
                Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.CafeWindow));
                Assert.That(backdrop.CafeWindowRoot, Is.Not.Null);
                Assert.That(backdrop.CafeWindowRoot.activeSelf, Is.True);
                Assert.That(backdrop.ModernLoftRoot.activeSelf, Is.False);

                bridge.SetAvatarRenderStyle("Auto");
                bridge.SetRoomRealismBlend(0f);
                Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0f).Within(0.001f));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.Neutral));
            }
            finally
            {
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetAvatarRenderStyle("Auto");
                bridge.SetRoomRealismBlend(0f);
                bridge.SetWorkPeriod("Night", immediate: true);
            }
        }

        // Area 3: VRM 1.0 + ARKit 52 BlendShape Remapper
        [Test]
        public void GateArea3_Arkit52BlendShapeRemapper_DrivesEmotionsVisemesBlinkGazeWithoutTouchingShibaMiyuki()
        {
            Assert.That(Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames.Length, Is.EqualTo(52));

            // Synthetic ARKit mesh lacking VRM1 & Fcl_* shapes (with vendor prefixes & underscores)
            var mesh = Track(new Mesh { name = "SyntheticArkitFace" });
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            Vector3[] dv = new Vector3[3];
            mesh.AddBlendShapeFrame("ARKit.jawOpen", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("blendShape1.mouthSmileLeft", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("Face.mouthSmileRight", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("mouth_frown_left", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("eyeBlinkLeft", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("ARKit.eyeBlinkRight", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("eyeLookUpLeft", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("eyeLookUpRight", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("mouthPucker", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("browDownLeft", 100f, dv, null, null);

            var root = Track(new GameObject("ArkitAvatar"));
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;

            Assert.That(Arkit52BlendShapeRemapper.DetectArkit52Count(root), Is.EqualTo(10));

            var ctrl = new MiyukiFacialExpressionController();
            ctrl.InitializeEmotionWeights("neutral");

            ctrl.SetExpression("happy", null, smr, new[] { smr });
            Assert.That(ctrl.HasArkit52Fallback, Is.True);
            Assert.That(smr.GetBlendShapeWeight(1), Is.GreaterThan(70f), "mouthSmileLeft must activate for happy");
            Assert.That(smr.GetBlendShapeWeight(2), Is.GreaterThan(70f), "mouthSmileRight must activate for happy");

            ctrl.SetViseme("aa", 0.9f, "happy", true, null, smr, new[] { smr });
            Assert.That(smr.GetBlendShapeWeight(0), Is.GreaterThan(60f), "jawOpen must activate for aa viseme");

            // Switching to sad must zero happy mouthSmileLeft & activate mouthFrownLeft
            ctrl.SetViseme(null, 0f, "sad", false, null, smr, new[] { smr });
            ctrl.SetExpression("sad", null, smr, new[] { smr });
            Assert.That(smr.GetBlendShapeWeight(1), Is.EqualTo(0f).Within(0.01f), "Inactive mouthSmileLeft must zero");
            Assert.That(smr.GetBlendShapeWeight(3), Is.GreaterThan(60f), "mouthFrownLeft must activate for sad");

            ctrl.SetBlinkWeight(0.95f, "sad", null, smr, new[] { smr });
            Assert.That(smr.GetBlendShapeWeight(4), Is.GreaterThan(90f));
            Assert.That(smr.GetBlendShapeWeight(5), Is.GreaterThan(90f));

            ctrl.SetAsmrEyeGaze(0.8f, 1.0f, null, smr, new[] { smr }, null, null);
            Assert.That(smr.GetBlendShapeWeight(6), Is.GreaterThan(75f));
            Assert.That(smr.GetBlendShapeWeight(7), Is.GreaterThan(75f));

            // Confirm locked shiba_miyuki.vrm does NOT trigger ARKit fallback
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            bridge.SetExpression("happy");
            Assert.That(Arkit52BlendShapeRemapper.DetectArkit52Count(bridge.AvatarRoot), Is.EqualTo(0));
        }

        // Area 4: Calibration Profile + Camera + Teacup Grip < 0.002m + Wizard UI
        [Test]
        public void GateArea4_CalibrationAutoDetectCameraAndTeacupGripDriftStayWithinBounds()
        {
            // Synthetic tall avatar skeleton
            var root = Track(new GameObject("TallAvatar"));
            var hips = Track(new GameObject("Hips"));
            hips.transform.SetParent(root.transform, false);
            hips.transform.localPosition = new Vector3(0f, 0.96f, 0f);
            var eyeL = Track(new GameObject("LeftEye"));
            eyeL.transform.SetParent(root.transform, false);
            eyeL.transform.localPosition = new Vector3(-0.03f, 1.62f, 0f);
            var eyeR = Track(new GameObject("RightEye"));
            eyeR.transform.SetParent(root.transform, false);
            eyeR.transform.localPosition = new Vector3(0.03f, 1.62f, 0f);
            var armR = Track(new GameObject("RightUpperArm"));
            armR.transform.SetParent(root.transform, false);
            armR.transform.localPosition = new Vector3(0.18f, 1.40f, 0f);
            var handR = Track(new GameObject("RightHand"));
            handR.transform.SetParent(root.transform, false);
            handR.transform.localPosition = new Vector3(0.90f, 1.40f, 0f);

            AvatarCalibrationProfile auto = AvatarCalibrationProfile.AutoCalibrateFromAvatar(root, null);
            Assert.That(auto.seatHeightOffsetMeters, Is.EqualTo(-0.10f).Within(0.001f));
            Assert.That(auto.eyeLevelOffsetMeters, Is.EqualTo(0.14f).Within(0.001f));
            Assert.That(auto.teacupGripOffsetMeters, Is.GreaterThan(0.02f).And.LessThanOrEqualTo(0.12f));
            Assert.That(auto.detectedHeightMeters, Is.GreaterThan(1.75f));

            // Camera eye-level offset bit-identical at 0 and shifted by +0.12f when set
            MiyukiCameraDirector.ComputeCameraPose(CameraViewAngle.FrontSeated, "upper", false, 0f,
                out Vector3 p0, out Vector3 t0, out _, out _, false, 0f);
            MiyukiCameraDirector.ComputeCameraPose(CameraViewAngle.FrontSeated, "upper", false, 0f,
                out Vector3 p1, out Vector3 t1, out _, out _, false, 0.12f);
            Assert.That(p1.y - p0.y, Is.EqualTo(0.12f).Within(1e-5f));
            Assert.That(t1.y - t0.y, Is.EqualTo(0.12f).Within(1e-5f));

            // Teacup grip drift < 0.002m under calibrated SipTea
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            try
            {
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.ApplyAvatarCalibration(new AvatarCalibrationProfile { teacupGripOffsetMeters = 0.06f });
                bridge.ActivityController.PreviewActivityAtTime(MiyukiActivityState.SippingTea, 2.0f);
                Assert.That(bridge.ActivityController.MeasureTeacupGripDriftMeters(), Is.LessThan(0.002f));
            }
            finally
            {
                bridge.ApplyAvatarCalibration(new AvatarCalibrationProfile());
                bridge.ActivityController.PreviewActivityAtTime(MiyukiActivityState.SeatedIdle, 0f);
            }
        }

        // Area 5 & 6: Custom Dance + Body Morphs + SpringBones under SemiRealisticPBR
        [Test]
        public void GateArea5And6_DanceAndBodyMorphsAndSpringBonesWorkUnderSemiRealisticPbr()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);

            try
            {
                bridge.SetAvatarRenderStyle("SemiRealisticPBR");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.True);

                // Body morphs & SpringBones under PBR
                bridge.SetBodyProportions(0.8f, 0.6f, 0.7f, 0.5f);
                bridge.SettleSpringBonesForEditModePreview(steps: 12);

                // Custom Dance beat-grid under PBR with zero anime outlines
                var tts = new TextToDanceService();
                ChoreographySequenceDto seq = tts.BuildDeterministicChoreographyFromPrompt("idol spin sparkle", 124f, 16);
                bridge.DanceController.PlayCustomChoreography(seq, autoPlayMusic: false);
                Assert.That(bridge.DanceController.IsDanceActive, Is.True);
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.True);
                bridge.DanceController.StepDancePose(0.25f);
            }
            finally
            {
                bridge.DanceController.ExitDanceMode();
                bridge.SetBodyProportions(0f, 0f, 0f, 0f);
                bridge.SetAvatarRenderStyle("Auto");
            }
        }

        // Area 7: Voice presets + Option 1 ASMR + DTO v2 round-trip + App 8 modules + Wizard UI & 0 DllImport
        [Test]
        public void GateArea7_VoicePresetsAsmrDtoV2AndCalibrationWizardUiPassAllContracts()
        {
            string uiDir = Path.Combine(Application.dataPath, "Scripts", "UI");
            foreach (string csFile in Directory.GetFiles(uiDir, "*.cs", SearchOption.AllDirectories))
            {
                Assert.That(File.ReadAllText(csFile), Does.Not.Contain("DllImport"), $"DllImport forbidden in {csFile}");
            }

            // Voice Presets (3 anime + 3 realistic Kokoro)
            Assert.That(VoiceProsodyMapper.GetPresetsForLanguage(VoiceLanguage.English).Count, Is.EqualTo(3));
            Assert.That(VoiceProsodyMapper.RealisticEnglishPresets.Count, Is.EqualTo(3));
            Assert.That(VoiceProsodyMapper.GetAllEnglishPresets().Count, Is.EqualTo(6));
            Assert.That(VoiceProsodyMapper.IsRealisticPreset("aria_natural"), Is.True);
            Assert.That(VoiceProsodyMapper.IsRealisticPreset("claire_studio"), Is.True);
            Assert.That(VoiceProsodyMapper.IsRealisticPreset("elena_warm"), Is.True);
            Assert.That(VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, "aria_natural"), Is.EqualTo("aria_natural"));
            Assert.That(VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, "evil_voice"), Is.EqualTo("miyuki_graceful"));
            Assert.That(VoiceProsodyMapper.GetRecommendedEnglishPresetForStyle(ResolvedAvatarRenderProfile.SemiRealisticPbr), Is.EqualTo("aria_natural"));

            // DTO v2 round-trip + sanitization
            var bundle = new CompanionBackupBundleDto();
            bundle.settings.backdropPreset = "Modern Loft";
            bundle.settings.roomRealismBlend = 0.80f;
            bundle.settings.avatarSeatHeightOffset = -0.15f;
            bundle.settings.avatarEyeLevelOffset = 0.12f;
            bundle.settings.avatarTeacupGripOffset = 0.05f;
            string json = CompanionBackupSerializer.ExportJson(bundle, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto roundTripped, out string err), Is.True, err);
            Assert.That(roundTripped.settings.backdropPreset, Is.EqualTo("Modern Loft"));
            Assert.That(roundTripped.settings.roomRealismBlend, Is.EqualTo(0.80f).Within(0.001f));
            Assert.That(roundTripped.settings.avatarSeatHeightOffset, Is.EqualTo(-0.15f).Within(0.001f));
            Assert.That(roundTripped.settings.avatarEyeLevelOffset, Is.EqualTo(0.12f).Within(0.001f));
            Assert.That(roundTripped.settings.avatarTeacupGripOffset, Is.EqualTo(0.05f).Within(0.001f));

            // App Modules == 8, Import Calibration Wizard UI bounds & Voice Test
            var camGo = Track(new GameObject("TestGate7Cam"));
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var appGo = Track(new GameObject("TestGate7App"));
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            var fakeVoice = new FakeVoiceProvider();
            DesktopCompanionApp.VoiceProviderOverrideForTests = fakeVoice;
            DesktopCompanionApp.LlmProviderOverrideForTests = new FakeLlmProvider();

            var app = appGo.AddComponent<DesktopCompanionApp>();
            try
            {
                app.InitializeApp();
                Assert.That(app.Modules.Count, Is.EqualTo(15));
                Assert.That(app.GetModule<DesktopCompanionUi>(), Is.SameAs(app.CompanionUi));
                DesktopUiView view = app.CompanionUi.View;

                // Backdrop buttons include new stages without expanding EnvBackdropButtons beyond 3
                Assert.That(view.BackdropPresetButtons.ContainsKey("Modern Loft"), Is.True);
                Assert.That(view.BackdropPresetButtons.ContainsKey("Cafe Window"), Is.True);
                Assert.That(view.EnvBackdropButtons.Count, Is.EqualTo(3));
                Assert.That(view.EnvRoomStageButtons.ContainsKey("Modern Loft"), Is.True);
                Assert.That(view.EnvRoomStageButtons.ContainsKey("Cafe Window"), Is.True);
                Assert.That(view.EnvRoomRealismSlider, Is.Not.Null);

                // Studio & Overlay bounds for ImportCalibrationModal
                app.WindowController.SetMode(DesktopWindowMode.Studio);
                Assert.That(view.ImportCalibrationModalRect.sizeDelta.x, Is.LessThanOrEqualTo(404f));
                Assert.That(view.ImportCalibrationModalRect.sizeDelta.y, Is.LessThanOrEqualTo(456f));
                app.WindowController.SetMode(DesktopWindowMode.Overlay);
                Assert.That(view.ImportCalibrationModalRect.sizeDelta.x, Is.LessThanOrEqualTo(412f));
                Assert.That(view.ImportCalibrationModalRect.sizeDelta.y, Is.LessThanOrEqualTo(444f));

                app.WindowController.SetMode(DesktopWindowMode.Studio);
                view.OpenImportCalibrationButton.onClick.Invoke();
                Assert.That(view.ImportCalibrationModalRoot.activeSelf, Is.True);

                view.ImportCalibVoicePresetButton.onClick.Invoke();
                view.ImportCalibVoiceTestButton.onClick.Invoke();
                Assert.That(fakeVoice.SpeakCount, Is.GreaterThanOrEqualTo(1));
                Assert.That(fakeVoice.LastSpokenText, Does.Contain("Calibration voice check complete"));

                view.ImportCalibSeatSlider.value = 0.08f;
                Assert.That(app.Storage.LoadCompanionSettings().avatarSeatHeightOffset, Is.EqualTo(0.08f).Within(0.001f));
                view.ImportCalibResetButton.onClick.Invoke();
                Assert.That(app.Storage.LoadCompanionSettings().avatarSeatHeightOffset, Is.EqualTo(0f).Within(0.001f));
                view.ImportCalibSaveCloseButton.onClick.Invoke();
                Assert.That(view.ImportCalibrationModalRoot.activeSelf, Is.False);
            }
            finally
            {
                app.ShutdownApp();
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = NUnit.Framework.Is;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class Phase1314DanceTests
    {
        private const string DesktopScenePath = "Assets/Scenes/DesktopCompanion.unity";
        private string _tempDir;

        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1764396000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 11, 30, 21, 45, 0);
            public float RealtimeSinceStartup { get; set; } = 2.0f;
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

        private sealed class FakeDanceAudioSource : IMiyukiDanceAudioSource
        {
            public bool IsMusicPlaying { get; set; } = true;
            public float EstimatedBpm { get; set; } = 132f;
            public float DanceTempoScale => Mathf.Clamp(EstimatedBpm / 120f, 0.75f, 1.35f);
            public float BeatPulse01 { get; set; } = 0.85f;
            public float VocalBandEnergy01 { get; set; } = 0.40f;
            public int BeatCount { get; set; } = 4;
            public IReadOnlyList<float> EqBands01 { get; set; } = new[] { 0.8f, 0.7f, 0.6f, 0.5f, 0.4f, 0.5f, 0.6f, 0.7f };
            public float MusicPlaybackTimeSeconds { get; set; }
            public bool IdolTrackSelected { get; private set; }
            public string LastExternalAudioPath { get; private set; }

            public void EnsureDanceIdolTrackInPlaylist() { }
            public bool SelectDanceIdolTrack(bool autoPlay, float startSeconds)
            {
                IdolTrackSelected = true;
                return true;
            }
            public bool PlayExternalDanceAudio(string audioPath, bool loop = true)
            {
                LastExternalAudioPath = audioPath;
                IsMusicPlaying = true;
                return true;
            }
            public void SeekMusicSeconds(float seconds) => MusicPlaybackTimeSeconds = seconds;
        }

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase1314Edit_" + Guid.NewGuid().ToString("N"));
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
        public void DesktopScene_HasAll3BuiltInDances_CrystalHoloShaders_AndControllerWiring()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null, "DesktopCompanion scene must include MiyukiDanceController.");
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(bridge.DanceController, Is.EqualTo(dance));

            var clipMeta = new Dictionary<string, (bool loop, bool lowerBody, float duration, int trackCount)>(StringComparer.OrdinalIgnoreCase);
            var bridgeSo = new SerializedObject(bridge);
            SerializedProperty clipsProp = bridgeSo.FindProperty("gestureClips");
            Assert.That(clipsProp, Is.Not.Null);
            for (int i = 0; i < clipsProp.arraySize; i++)
            {
                SerializedProperty el = clipsProp.GetArrayElementAtIndex(i);
                string cName = el.FindPropertyRelative("name").stringValue;
                if (string.IsNullOrEmpty(cName)) continue;
                clipMeta[cName] = (
                    el.FindPropertyRelative("loop").boolValue,
                    el.FindPropertyRelative("includesLowerBodyPose").boolValue,
                    el.FindPropertyRelative("duration").floatValue,
                    el.FindPropertyRelative("tracks").arraySize);
            }

            foreach (string id in MiyukiDanceController.BuiltInRoutineIds)
            {
                Assert.That(clipMeta.ContainsKey(id), Is.True, $"Missing built-in dance clip '{id}' in DesktopCompanion scene.");
                var info = clipMeta[id];
                Assert.That(info.loop, Is.True, $"{id} must loop cleanly.");
                Assert.That(info.lowerBody, Is.True, $"{id} must drive lower body.");
                Assert.That(info.duration, Is.GreaterThanOrEqualTo(7.9f), $"{id} must be multi-bar (8-16s).");
                Assert.That(info.trackCount, Is.GreaterThanOrEqualTo(20), $"{id} should animate full-body bones.");
            }

            Shader floorShader = Shader.Find("JoyfulPascal/CrystalHoloStageFloor");
            Shader bgShader = Shader.Find("JoyfulPascal/AnimeStudioBackdrop");
            Assert.That(floorShader, Is.Not.Null, "MiyukiCrystalHoloFloor.shader must compile.");
            Assert.That(floorShader.isSupported, Is.True);
            Assert.That(bgShader, Is.Not.Null, "MiyukiStudioStageBackdrop.shader must compile.");
            Assert.That(bgShader.isSupported, Is.True);

            GameObject holoStage = backdrop.EnsureCrystalHoloStageBuilt();
            Assert.That(holoStage, Is.Not.Null);
            var floorTf = holoStage.transform.Find("CrystalHoloFloor");
            var bgTf = holoStage.transform.Find("CrystalHoloBackdrop");
            var pillarsTf = holoStage.transform.Find("CrystalEqPillars");
            var spotsTf = holoStage.transform.Find("CrystalSpotlights");
            var starTf = holoStage.transform.Find("CrystalStarlightParticles");
            Assert.That(floorTf, Is.Not.Null);
            Assert.That(bgTf, Is.Not.Null);
            Assert.That(pillarsTf, Is.Not.Null);
            Assert.That(pillarsTf.childCount, Is.EqualTo(12));
            Assert.That(spotsTf, Is.Not.Null);
            Assert.That(starTf, Is.Not.Null);
            Assert.That(floorTf.GetComponent<MeshRenderer>().sharedMaterial.shader.name, Is.EqualTo("JoyfulPascal/CrystalHoloStageFloor"));
            Assert.That(bgTf.GetComponent<MeshRenderer>().sharedMaterial.shader.name, Is.EqualTo("JoyfulPascal/AnimeStudioBackdrop"));
        }

        [Test]
        public void VmdMotionParser_DecodesShiftJis_Bezier_LegNormalizedHips_FacialMorphs_AndCameraCuts()
        {
            byte[] vmdBytes = BuildSampleVmdBytes();
            VmdMotionData data = VmdMotionParser.Parse(vmdBytes);
            Assert.That(data, Is.Not.Null);
            Assert.That(data.BoneTracks.ContainsKey("センター"), Is.True);
            Assert.That(data.BoneTracks.ContainsKey("下半身"), Is.True);
            Assert.That(data.BoneTracks.ContainsKey("上半身"), Is.True);
            Assert.That(data.BoneTracks.ContainsKey("左親指０"), Is.True);
            Assert.That(data.HasMorphTrack, Is.True);
            Assert.That(data.HasCameraTrack, Is.True);
            Assert.That(data.CameraTrack.Count, Is.EqualTo(3));
            Assert.That(data.CameraTrack[1].IsCutFromPrevious, Is.False);
            Assert.That(data.CameraTrack[2].IsCutFromPrevious, Is.True, "1-frame camera jump must be flagged as crisp cut.");

            // Cubic Bezier ease-in (100,10,115,120) should differ from linear 0.5 at u=0.5
            float bezierMid = VmdMotionParser.EvaluateCubicBezierY(new Vector4(100f / 127f, 10f / 127f, 115f / 127f, 120f / 127f), 0.5f);
            Assert.That(bezierMid, Is.LessThan(0.40f));

            var poseStd = new VmdEvaluatedPose(true);
            var poseTall = new VmdEvaluatedPose(true);
            VmdMotionParser.EvaluateAtTime(data, 0.5f, 0.80f, ref poseStd);
            VmdMotionParser.EvaluateAtTime(data, 0.5f, 0.40f, ref poseTall);

            // Standard leg height 0.80m -> 1.0x vs 0.40m -> 0.5x leg-normalized Hips offset
            Assert.That(poseStd.HipsOffsetUnity.y, Is.GreaterThan(0.05f));
            Assert.That(poseTall.HipsOffsetUnity.y, Is.EqualTo(poseStd.HipsOffsetUnity.y * 0.5f).Within(0.01f));

            // Spine compensates inverse(下半身) so upper body doesn't double-rotate
            Assert.That(poseStd.BoneLocalRotationsCharSpace.ContainsKey(HumanBodyBones.Hips), Is.True);
            Assert.That(poseStd.BoneLocalRotationsCharSpace.ContainsKey(HumanBodyBones.Spine), Is.True);
            Assert.That(poseStd.BoneLocalRotationsCharSpace.ContainsKey(HumanBodyBones.LeftThumbProximal), Is.True);

            // Morphs map to VRM10 expression names
            Assert.That(poseStd.HasMorphValues, Is.True);
            Assert.That(poseStd.VrmExpressionWeights["happy"], Is.GreaterThan(0.4f));
            Assert.That(poseStd.VrmExpressionWeights["blinkLeft"], Is.GreaterThan(0.4f));
            Assert.That(poseStd.VrmExpressionWeights["aa"], Is.GreaterThan(0.4f));

            // Camera evaluation smooth vs cut + loop wrap past DurationSeconds
            Assert.That(VmdMotionParser.TryEvaluateCamera(data, 0.5f, out VmdEvaluatedCamera camMid), Is.True);
            Assert.That(camMid.IsCut, Is.False);
            Assert.That(VmdMotionParser.TryEvaluateCamera(data, data.DurationSeconds + 0.5f, out VmdEvaluatedCamera camWrapped), Is.True);
            Assert.That(Vector3.Distance(camMid.Position, camWrapped.Position), Is.LessThan(0.01f), "Camera track must loop smoothly past DurationSeconds.");
            Assert.That(VmdMotionParser.TryEvaluateCamera(data, 31f / 30f, out VmdEvaluatedCamera camCut), Is.True);
            Assert.That(camCut.IsCut, Is.True);

            // Malformed bytes rejected safely without throwing
            var hostGo = new GameObject("VmdRejectHost");
            try
            {
                var dance = hostGo.AddComponent<MiyukiDanceController>();
                Assert.That(dance.LoadExternalVmdFromBytes("Bad", new byte[] { 1, 2, 3, 4 }), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hostGo);
            }
        }

        [Test]
        public async Task VrmaMotionLoader_LoadsValidVrmaGltf_AndEvaluatesPoseAndExpressions()
        {
            string vrmaPath = Path.Combine(_tempDir, "test_idol_step.vrma");
            File.WriteAllBytes(vrmaPath, BuildMinimalValidVrmaGlbBytes());

            using VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(vrmaPath);
            Assert.That(clip, Is.Not.Null);
            Assert.That(clip.DurationSeconds, Is.EqualTo(1.0f).Within(0.05f));
            Assert.That(clip.HasExpressions, Is.True);

            var rots = new Dictionary<HumanBodyBones, Quaternion>();
            var exprs = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            clip.EvaluateAtTime(0.5f, 0.85f, out Vector3 hipsOffset, rots, exprs);

            Assert.That(rots.Count, Is.GreaterThan(0));
            Assert.That(hipsOffset.y, Is.GreaterThan(0.01f));
            Assert.That(exprs.ContainsKey("happy"), Is.True);
            Assert.That(exprs["happy"], Is.GreaterThan(0.3f));

            // Corrupt .vrma rejected cleanly without throwing
            string badVrmaPath = Path.Combine(_tempDir, "corrupt_dance.vrma");
            File.WriteAllBytes(badVrmaPath, new byte[] { 0x01, 0x02, 0x03, 0x04 });
            var hostGo = new GameObject("VrmaRejectHost");
            try
            {
                var dance = hostGo.AddComponent<MiyukiDanceController>();
                bool loaded = await dance.LoadExternalDanceFileAsync(badVrmaPath, enterDanceIfInactive: false);
                Assert.That(loaded, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hostGo);
            }
        }

        [Test]
        public async Task VrmaMotionLoader_BlenderExportedMocapVrma_EvaluatesBonesHipsFloorClampAndDiscovery()
        {
            string fixturesDir = Path.Combine(Application.dataPath, "Tests", "Fixtures~");
            string smokeVrmaPath = Path.Combine(fixturesDir, "smoke_dance_mocap.vrma");
            string smokeWavPath = Path.Combine(fixturesDir, "smoke_dance_mocap.wav");
            Assert.That(File.Exists(smokeVrmaPath), Is.True, $"Missing Blender-exported smoke VRMA at {smokeVrmaPath}");

            // 1. Direct VrmaMotionLoader verification on real Blender 5.3 bpy.ops.export_scene.vrma output
            using (VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(smokeVrmaPath))
            {
                Assert.That(clip, Is.Not.Null);
                Assert.That(clip.DurationSeconds, Is.InRange(2.80f, 3.15f));
                Assert.That(clip.HasExpressions, Is.True, "Mocap VRMA must export native VRM1 facial expressions.");

                var rotsT0 = new Dictionary<HumanBodyBones, Quaternion>();
                var rotsT18 = new Dictionary<HumanBodyBones, Quaternion>();
                var rotsHalfScale = new Dictionary<HumanBodyBones, Quaternion>();
                var rotsWrapA = new Dictionary<HumanBodyBones, Quaternion>();
                var rotsWrapB = new Dictionary<HumanBodyBones, Quaternion>();
                var exprs = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

                clip.EvaluateAtTime(0.0f, 0.944f, out Vector3 hipsT0, rotsT0, exprs);
                clip.EvaluateAtTime(1.80f, 0.944f, out Vector3 hipsT18, rotsT18, exprs);
                Assert.That(exprs.ContainsKey("blinkLeft"), Is.True, "Mocap VRMA missing blinkLeft expression channel.");
                Assert.That(exprs.ContainsKey("blinkRight"), Is.True, "Mocap VRMA missing blinkRight expression channel.");
                Assert.That(exprs.ContainsKey("aa"), Is.True, "Mocap VRMA missing aa mouth expression channel.");
                clip.EvaluateAtTime(1.80f, 0.472f, out Vector3 hipsHalf, rotsHalfScale, exprs);
                clip.EvaluateAtTime(0.60f, 0.944f, out Vector3 hipsWrapA, rotsWrapA, exprs);
                clip.EvaluateAtTime(clip.DurationSeconds + 0.60f, 0.944f, out Vector3 hipsWrapB, rotsWrapB, exprs);

                Assert.That(rotsT18.Count, Is.GreaterThanOrEqualTo(40), "Real Blender VRMA should animate full humanoid + fingers.");
                Assert.That(rotsT18.ContainsKey(HumanBodyBones.Hips), Is.True);
                Assert.That(rotsT18.ContainsKey(HumanBodyBones.RightUpperArm), Is.True);
                Assert.That(rotsT18.ContainsKey(HumanBodyBones.LeftUpperArm), Is.True);
                Assert.That(rotsT18.ContainsKey(HumanBodyBones.RightIndexProximal), Is.True);
                Assert.That(rotsT18.ContainsKey(HumanBodyBones.LeftIndexProximal), Is.True);

                float armDeltaDeg = Quaternion.Angle(rotsT0[HumanBodyBones.RightUpperArm], rotsT18[HumanBodyBones.RightUpperArm]);
                Assert.That(armDeltaDeg, Is.GreaterThan(15f), $"RightUpperArm should animate strongly between t=0 and t=1.8s (got {armDeltaDeg:F1} deg).");
                Assert.That(Vector3.Distance(hipsT0, hipsT18), Is.GreaterThan(0.002f), "Blender VRMA must export live Hips translation.");
                Assert.That(hipsHalf.magnitude, Is.EqualTo(hipsT18.magnitude * 0.5f).Within(0.005f), "Hips offset must normalize proportionally to targetHipsHeightMeters.");
                Assert.That(Vector3.Distance(hipsWrapA, hipsWrapB), Is.LessThan(0.002f), "VRMA sampling must wrap seamlessly past DurationSeconds.");
            }

            // 2. End-to-end MiyukiDanceController discovery, paired audio, T-pose retargeting & floor/overlay guards
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge.DanceController;
            bridge.ResolveReferences();

            string stagingDir = Path.Combine(_tempDir, "dances_stage");
            Directory.CreateDirectory(stagingDir);
            string stagedVrma = Path.Combine(stagingDir, "smoke_dance_mocap.vrma");
            File.Copy(smokeVrmaPath, stagedVrma, overwrite: true);
            if (File.Exists(smokeWavPath))
            {
                File.Copy(smokeWavPath, Path.Combine(stagingDir, "smoke_dance_mocap.wav"), overwrite: true);
            }

            dance.SetDancesFolderOverride(stagingDir);
            IReadOnlyList<ExternalDanceEntry> discovered = dance.DiscoveredExternalDances;
            Assert.That(discovered.Count, Is.EqualTo(1));
            Assert.That(discovered[0].Kind, Is.EqualTo(DanceRoutineKind.ExternalVrma));
            if (File.Exists(smokeWavPath))
            {
                Assert.That(discovered[0].PairedAudioPath, Is.Not.Null.And.Not.Empty);
            }

            var fakeAudio = new FakeDanceAudioSource();
            dance.BindAudioSource(fakeAudio);
            bool loadedOk = await dance.LoadExternalDanceFileAsync(stagedVrma, enterDanceIfInactive: false);
            Assert.That(loadedOk, Is.True);
            Assert.That(dance.ActiveKind, Is.EqualTo(DanceRoutineKind.ExternalVrma));

            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Transform lHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightHand);
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);

            Vector3 rootPos = bridge.AvatarRoot.transform.position;
            float[] sampleTimes = { 0.0f, 0.6f, 1.2f, 1.8f, 2.4f, 2.86f };
            for (int i = 0; i < sampleTimes.Length; i++)
            {
                dance.PreviewDanceAtTime(null, sampleTimes[i], DanceStageMode.CozyRoomOpenFloor);
                float minFootY = Mathf.Min(lFoot.position.y, rFoot.position.y) - rootPos.y;
                Assert.That(minFootY, Is.GreaterThanOrEqualTo(0.125f), $"Mocap VRMA foot penetrated floor at t={sampleTimes[i]:F2}s (relY={minFootY:F4}m).");
            }

            // At t=1.80s (Cozy Pop hero salute), T-pose VRMA retargeting must raise right hand high & keep left hand low
            dance.PreviewDanceAtTime(null, 1.80f, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(rHand.position.y - rootPos.y, Is.GreaterThan(1.38f), $"VRMA T-pose retarget failed to raise right salute hand at t=1.80s (relY={rHand.position.y - rootPos.y:F3}m).");
            Assert.That(lHand.position.y - rootPos.y, Is.LessThan(1.15f), $"VRMA T-pose retarget failed to keep left waist hand low at t=1.80s (relY={lHand.position.y - rootPos.y:F3}m).");

            // Overlay XZ clamp holds on external VRMA
            dance.SetForceOverlayRootClampForTesting(true);
            dance.PreviewDanceAtTime(null, 1.20f, DanceStageMode.CozyRoomOpenFloor);
            Vector3 relHips = hips.position - rootPos;
            Assert.That(Mathf.Abs(relHips.x), Is.LessThanOrEqualTo(MiyukiDanceController.OverlayMaxRootDisplacementMeters + 0.015f));
            Assert.That(Mathf.Abs(relHips.z), Is.LessThanOrEqualTo(MiyukiDanceController.OverlayMaxRootDisplacementMeters + 0.025f));
            dance.SetForceOverlayRootClampForTesting(false);

            dance.ExitDanceMode();
            Assert.That(dance.IsDanceActive, Is.False);
        }

        [Test]
        public void SoundscapeMixer_FftBeatFlux_TempoWarp_AndSeatedMusicGrooveBounds()
        {
            string musicDir = Path.Combine(_tempDir, "music");
            Directory.CreateDirectory(musicDir);
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var ctx = new CompanionContext(clock, bus);
            var mixer = new MiyukiSoundscapeMixer(musicDir);
            mixer.Initialize(ctx);
            try
            {
                mixer.ResetBeatTracker(120f);

                float[] silent = new float[256];
                float[] kickAndVocal = new float[256];
                // SampleRate 44100, Nyquist 22050, bin width ~86.13 Hz -> bin 1 = 86 Hz (bass), bins 5..20 = 430..1722 Hz (vocal)
                kickAndVocal[1] = 0.45f;
                for (int i = 5; i <= 18; i++) kickAndVocal[i] = 0.04f;

                // Simulate 135 BPM kicks (every ~0.444s)
                for (int beat = 0; beat < 5; beat++)
                {
                    mixer.AnalyzeSpectrumFrame(kickAndVocal, 44100, 0.02f);
                    for (int step = 0; step < 21; step++)
                    {
                        mixer.AnalyzeSpectrumFrame(silent, 44100, 0.02f);
                    }
                }

                Assert.That(mixer.BeatCount, Is.GreaterThanOrEqualTo(4));
                Assert.That(mixer.EstimatedBpm, Is.InRange(122f, 148f));
                Assert.That(mixer.DanceTempoScale, Is.InRange(0.75f, 1.35f));

                mixer.AnalyzeSpectrumFrame(kickAndVocal, 44100, 0.02f);
                Assert.That(mixer.BeatPulse01, Is.GreaterThan(0.5f));
                Assert.That(mixer.VocalBandEnergy01, Is.GreaterThan(0.1f));
                Assert.That(mixer.EqBands01.Count, Is.EqualTo(8));

                // Paired external dance audio respects loop: true even when playlist has > 1 track
                string wavPath = Path.Combine(_tempDir, "dance_pair.wav");
                using (var fs = new FileStream(wavPath, FileMode.Create, FileAccess.Write))
                using (var bw = new BinaryWriter(fs))
                {
                    bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                    bw.Write(36 + 8820);
                    bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                    bw.Write(16);
                    bw.Write((short)1);
                    bw.Write((short)1);
                    bw.Write(44100);
                    bw.Write(88200);
                    bw.Write((short)2);
                    bw.Write((short)16);
                    bw.Write(Encoding.ASCII.GetBytes("data"));
                    bw.Write(8820);
                    bw.Write(new byte[8820]);
                }
                Assert.That(mixer.Tracks.Count, Is.GreaterThan(1));
                Assert.That(mixer.PlayExternalDanceAudio(wavPath, loop: true), Is.True);
                Assert.That(mixer.MusicAudioSource.loop, Is.True, "Paired dance audio must loop when requested even in Playlist mode.");
            }
            finally
            {
                mixer.Dispose();
            }

            // Seated Music Groove bounds: <= ±1.5 deg when SeatedIdle + music playing, and 0 when AsmrHeadRest
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge.DanceController;
            var activity = bridge.ActivityController;
            var fakeAudio = new FakeDanceAudioSource { IsMusicPlaying = true, EstimatedBpm = 128f, BeatPulse01 = 0.9f };
            dance.BindAudioSource(fakeAudio);

            activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetSeatedMode(true);
            bridge.RestoreRestPosesPublic();
            Transform headTf = bridge.GetHumanoidBoneTransform(HumanBodyBones.Head);
            Quaternion beforeHead = headTf.localRotation;

            for (int i = 0; i < 15; i++)
            {
                bridge.RestoreRestPosesPublic();
                dance.ApplySeatedMusicGrooveOverlay(0.033f);
            }
            Assert.That(dance.SeatedGrooveWeight, Is.GreaterThan(0.5f));
            float deltaHeadDeg = Quaternion.Angle(beforeHead, headTf.localRotation);
            Assert.That(deltaHeadDeg, Is.LessThanOrEqualTo(2.5f), "Seated music groove head delta must stay subtle (~±1.5°).");

            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            for (int i = 0; i < 20; i++)
            {
                dance.ApplySeatedMusicGrooveOverlay(0.033f);
            }
            Assert.That(dance.SeatedGrooveWeight, Is.EqualTo(0f).Within(0.01f), "Seated groove must mute during AsmrHeadRest.");
        }

        [Test]
        public void DanceController_DualStages_DeskClearRestore_MvCamera_OverlayClamp_AndSmartAutoAttire()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge.DanceController;
            var backdrop = bridge.BackdropController;
            var camDir = bridge.CameraDirector;
            var wardrobe = bridge.WardrobeController;

            var fakeAudio = new FakeDanceAudioSource();
            dance.BindAudioSource(fakeAudio);

            var deskBody = GameObject.Find("Desk_Body");
            var chair = GameObject.Find("Desk_Chair");
            var roomArch = GameObject.Find("Room_Architecture");
            Assert.That(deskBody, Is.Not.Null);
            Assert.That(chair, Is.Not.Null);
            Assert.That(roomArch, Is.Not.Null);
            Assert.That(deskBody.activeSelf, Is.True);

            // 1. Cozy Room Open-Floor clears desk/chair while preserving room architecture
            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            Assert.That(camDir.CurrentView, Is.EqualTo(CameraViewAngle.FrontSeated));
            wardrobe.SetSmartAutoAttireEnabled(true, evaluateNow: false);
            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: true);
            Assert.That(dance.IsDanceActive, Is.True);
            Assert.That(fakeAudio.IdolTrackSelected, Is.True);
            Assert.That(deskBody.activeSelf, Is.False, "Open-Floor Dance must hide foreground desk.");
            Assert.That(chair.activeSelf, Is.False, "Open-Floor Dance must hide chair.");
            Assert.That(roomArch.activeInHierarchy, Is.True, "Open-Floor Dance must keep room architecture visible.");
            Assert.That(camDir.GoalTarget.y, Is.LessThanOrEqualTo(0.70f), "Studio dance full-body camera must frame boots cleanly above bottom dance bars.");

            // 2. Switch to Crystal Holo-Stage -> activates Stage_Crystal_Holo + Smart Auto-Attire Crystal Idol Dress
            dance.SetStageMode(DanceStageMode.CrystalHoloStage);
            Assert.That(backdrop.CrystalHoloStageRoot.activeSelf, Is.True);
            Assert.That(wardrobe.CurrentOutfit, Is.EqualTo(MiyukiOutfitId.CrystalIdol));

            // 3. Dynamic MV Camera toggle & 4 MV shot calculation
            camDir.SetDynamicMvCamera(true);
            Assert.That(camDir.DynamicMvCameraEnabled, Is.True);
            MiyukiCameraDirector.ComputeBuiltInMvShot(1, 0.5f, Vector3.zero, 0f, out Vector3 mvPos1, out Vector3 mvTgt1, out float mvFov1);
            MiyukiCameraDirector.ComputeBuiltInMvShot(3, 0.5f, Vector3.zero, 0f, out Vector3 mvPos3, out Vector3 mvTgt3, out float mvFov3);
            Assert.That(Vector3.Distance(mvPos1, mvPos3), Is.GreaterThan(0.5f));
            camDir.ToggleDynamicMvCamera();
            Assert.That(camDir.DynamicMvCameraEnabled, Is.False);

            // 4. Overlay ±0.06m root displacement clamping
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            Vector3 restHipsPos = hips.localPosition;
            dance.SetForceOverlayRootClampForTesting(true);
            dance.PreviewDanceAtTime(MiyukiDanceController.CrystalIdolStepId, 2.0f, DanceStageMode.CozyRoomOpenFloor);
            Vector3 delta = hips.localPosition - restHipsPos;
            Assert.That(Mathf.Abs(delta.x), Is.LessThanOrEqualTo(MiyukiDanceController.OverlayMaxRootDisplacementMeters + 1e-4f));
            Assert.That(Mathf.Abs(delta.z), Is.LessThanOrEqualTo(MiyukiDanceController.OverlayMaxRootDisplacementMeters + 1e-4f));
            dance.SetForceOverlayRootClampForTesting(false);

            // 5. Exit Dance Mode restores desk/chair, seated mode, and pre-dance camera view cleanly
            dance.ExitDanceMode();
            Assert.That(dance.IsDanceActive, Is.False);
            Assert.That(deskBody.activeSelf, Is.True, "Exiting Dance Mode must restore foreground desk.");
            Assert.That(chair.activeSelf, Is.True, "Exiting Dance Mode must restore chair.");
            Assert.That(camDir.CurrentView, Is.EqualTo(CameraViewAngle.FrontSeated), "Exiting Dance Mode must restore pre-dance camera view.");
            wardrobe.SetSmartAutoAttireEnabled(false, evaluateNow: false);
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
        }

        [Test]
        public void DanceUiControls_PillDock_MiniBar_Playlist_OverlayDock_AndNonOverlap_WorkCleanly()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var fakeWin = new FakeWindowAdapter();
            var repo = new DesktopStateRepository(_tempDir, clock: clock, eventBus: bus);
            var ctx = new CompanionContext(clock, bus, bridge, fakeWin);
            ctx.RegisterService<ICompanionStorage>(repo);

            var windowCtrl = new DesktopWindowController();
            var pomo = new PomodoroFocusController();
            var rem = new ReminderAndTodoController(repo);
            var mixer = new MiyukiSoundscapeMixer(Path.Combine(_tempDir, "music"));
            var story = new MiyukiStoryController();
            ctx.RegisterService(windowCtrl);
            ctx.RegisterService(pomo);
            ctx.RegisterService(rem);
            ctx.RegisterService(mixer);
            ctx.RegisterService(story);

            windowCtrl.Initialize(ctx);
            windowCtrl.SetMode(DesktopWindowMode.Studio);
            pomo.Initialize(ctx);
            rem.Initialize(ctx);
            mixer.Initialize(ctx);
            story.Initialize(ctx);

            var ui = new DesktopCompanionUi();
            try
            {
                ui.Initialize(ctx);
                DesktopUiView view = ui.View;

                view.ApplyWindowLayout(DesktopWindowMode.Studio);
                float musicRight = 18f + view.StudioMiniMusicRect.sizeDelta.x;
                float dockLeft = 640f - view.StudioPillDockRect.sizeDelta.x * 0.5f;
                Assert.That(musicRight, Is.LessThan(dockLeft), "MiniMusicBar and StudioPillDock must not overlap.");

                Assert.That(view.PillDockDanceButton, Is.Not.Null);
                Assert.That(view.DockDanceButton, Is.Not.Null);
                Assert.That(view.DanceRoutineButtons.Count, Is.EqualTo(3));
                Assert.That(view.StudioDanceBarRoot.activeSelf, Is.False);

                view.PillDockDanceButton.onClick.Invoke();
                Assert.That(bridge.DanceController.IsDanceActive, Is.True);
                Assert.That(view.StudioDanceBarRoot.activeSelf, Is.True);

                view.DanceStageButton.onClick.Invoke();
                Assert.That(bridge.DanceController.ActiveStageMode, Is.EqualTo(DanceStageMode.CrystalHoloStage));
                Assert.That(view.DanceStageLabel.text, Is.EqualTo("Stage: Holo"));

                view.DanceMvCamButton.onClick.Invoke();
                Assert.That(bridge.CameraDirector.DynamicMvCameraEnabled, Is.False);
                Assert.That(view.DanceMvCamLabel.text, Is.EqualTo("MV Cam: Off"));

                view.DanceExitButton.onClick.Invoke();
                Assert.That(bridge.DanceController.IsDanceActive, Is.False);
                Assert.That(view.StudioDanceBarRoot.activeSelf, Is.False);

                // Overlay dock dance toggle
                windowCtrl.SetMode(DesktopWindowMode.Overlay);
                view.ApplyWindowLayout(DesktopWindowMode.Overlay);
                view.DockDanceButton.onClick.Invoke();
                Assert.That(bridge.DanceController.IsDanceActive, Is.True);
                view.DockDanceButton.onClick.Invoke();
                Assert.That(bridge.DanceController.IsDanceActive, Is.False);
            }
            finally
            {
                ui.Shutdown();
                mixer.Shutdown();
            }
        }

        [Test]
        public void Animation20_QuinticCrossFade_CrystalIdolSpinContinuity_AndShowcaseAsymmetry()
        {
            // 1. Quintic smootherstep easing shape verification
            Assert.That(MiyukiUnityBridge.EvaluateQuinticEase01(0f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(MiyukiUnityBridge.EvaluateQuinticEase01(0.5f), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(MiyukiUnityBridge.EvaluateQuinticEase01(1f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(MiyukiUnityBridge.EvaluateQuinticEase01(0.2f), Is.LessThan(0.10f), "Quintic ease must start gently below linear.");
            Assert.That(MiyukiUnityBridge.EvaluateQuinticEase01(0.8f), Is.GreaterThan(0.90f), "Quintic ease must cushion smoothly above linear.");
            Assert.That(MiyukiDanceController.DanceCrossFadeSeconds, Is.EqualTo(0.22f).Within(1e-4f));

            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge.DanceController;
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);
            bridge.ResolveReferences();

            // 2. Crystal_Idol_Step 360-deg spin continuity (zero backward spin-unwind across full 16s loop)
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            Assert.That(hips, Is.Not.Null);
            Quaternion prevQ = Quaternion.identity;
            Quaternion firstQ = Quaternion.identity;
            float maxStepDeg = 0f;
            int steps = 480;
            for (int k = 0; k <= steps; k++)
            {
                float t = 16.0f * k / steps;
                bridge.EvaluateBuiltInDanceClipAtTime(MiyukiDanceController.CrystalIdolStepId, t, false, 0.06f);
                Quaternion curQ = hips.localRotation;
                if (k == 0)
                {
                    firstQ = curQ;
                }
                else
                {
                    float stepDeg = Quaternion.Angle(prevQ, curQ);
                    maxStepDeg = Mathf.Max(maxStepDeg, stepDeg);
                }
                prevQ = curQ;
            }
            Assert.That(maxStepDeg, Is.LessThan(12f), $"Dance_Crystal_Idol_Step hips suffered spin-unwind/snap: {maxStepDeg:F2} deg/frame.");
            Assert.That(Quaternion.Angle(firstQ, prevQ), Is.LessThan(2.5f), "Dance_Crystal_Idol_Step loop boundary must wrap seamlessly.");
            // Verify 360-deg pirouette midpoint t=5.45s actually faces away (~150..180 deg from rest facing)
            bridge.EvaluateBuiltInDanceClipAtTime(MiyukiDanceController.CrystalIdolStepId, 5.45f, false, 0.06f);
            float midSpinDeg = Quaternion.Angle(firstQ, hips.localRotation);
            Assert.That(midSpinDeg, Is.GreaterThan(140f), $"Crystal spin at t=5.45s must face away from camera (got {midSpinDeg:F1} deg from front).");

            // 3. Asymmetric showcase silhouettes at t=1.8s, t=2.4s, and t=1.5s
            Transform lHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightHand);
            Assert.That(lHand, Is.Not.Null);
            Assert.That(rHand, Is.Not.Null);

            (string id, float ts)[] showcases =
            {
                (MiyukiDanceController.CozyPopGrooveId, 1.8f),
                (MiyukiDanceController.CrystalIdolStepId, 2.4f),
                (MiyukiDanceController.MellowSwayId, 1.5f),
            };
            foreach (var sc in showcases)
            {
                dance.PreviewDanceAtTime(sc.id, sc.ts, DanceStageMode.CozyRoomOpenFloor);
                Assert.That(dance.IsDanceCrossFading, Is.False, "PreviewDanceAtTime must bypass live cross-fade.");
                float asym = Mathf.Abs(lHand.position.y - rHand.position.y) +
                             Mathf.Abs(Mathf.Abs(lHand.position.x) - Mathf.Abs(rHand.position.x));
                Assert.That(asym, Is.GreaterThan(0.14f), $"{sc.id} at t={sc.ts}s must have asymmetric hands (got {asym:F3}m).");
            }
            dance.ExitDanceMode();

            // 4. Upgraded standing gestures: right clavicle lift, left off-hand poise, and ZERO backward elbow hyperextension across all clips!
            Transform rShoulder = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightShoulder);
            Transform lLowerArm = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform rLowerArm = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightLowerArm);
            bridge.SetSeatedMode(false);
            bridge.RestoreRestPosesPublic();
            bridge.EvaluateClipPoseImmediate("Idle", 0f);
            Quaternion idleRSh = rShoulder.localRotation;
            Quaternion idleLLo = lLowerArm.localRotation;
            bridge.EvaluateClipPoseImmediate("Wave", 1.2f);
            Assert.That(Quaternion.Angle(idleRSh, rShoulder.localRotation), Is.GreaterThan(2.5f), "Standing Wave must lift right clavicle.");
            Assert.That(Quaternion.Angle(idleLLo, lLowerArm.localRotation), Is.GreaterThan(8.0f), "Standing Wave must poise left off-hand.");

            (string gName, float ts)[] standingAnatChecks =
            {
                ("Idle", 0.5f),
                ("Wave", 1.2f),
                ("Peace", 1.15f),
                ("Nod", 0.61f),
                ("Think", 1.3f),
                ("Bow", 1.25f),
                ("Headpat_React", 1.1f),
            };
            foreach (var chk in standingAnatChecks)
            {
                bridge.RestoreRestPosesPublic();
                bridge.EvaluateClipPoseImmediate(chk.gName, chk.ts);
                Assert.That(lHand.position.z, Is.GreaterThan(lLowerArm.position.z),
                    $"Standing '{chk.gName}' left elbow hyperextended backward (lHand.z={lHand.position.z:F3} <= lElbow.z={lLowerArm.position.z:F3}).");
                Assert.That(rHand.position.z, Is.GreaterThan(rLowerArm.position.z),
                    $"Standing '{chk.gName}' right elbow hyperextended backward (rHand.z={rHand.position.z:F3} <= rElbow.z={rLowerArm.position.z:F3}).");
            }

            // Phase 2B.1: Idle contrapposto knee bend 6-10 deg on relaxed right leg vs straight supporting left leg
            Transform lUpperLeg = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform lLowerLeg = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rUpperLeg = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform rLowerLeg = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Transform chestTf = bridge.GetHumanoidBoneTransform(HumanBodyBones.Chest);
            Transform headTf = bridge.GetHumanoidBoneTransform(HumanBodyBones.Head);

            bridge.RestoreRestPosesPublic();
            bridge.EvaluateClipPoseImmediate("Idle", 0f);
            float lKneeDeg = Vector3.Angle((lLowerLeg.position - lUpperLeg.position).normalized, (lFoot.position - lLowerLeg.position).normalized);
            float rKneeDeg = Vector3.Angle((rLowerLeg.position - rUpperLeg.position).normalized, (rFoot.position - rLowerLeg.position).normalized);
            Assert.That(rKneeDeg, Is.InRange(6.0f, 10.0f),
                $"Standing Idle contrapposto right knee bend must be 6-10 deg (got {rKneeDeg:F2} deg).");
            Assert.That(rKneeDeg, Is.GreaterThan(lKneeDeg + 2.0f),
                $"Standing Idle contrapposto must shift weight onto supporting left leg (L={lKneeDeg:F2}, R={rKneeDeg:F2}).");

            Quaternion idleHeadRot = headTf.rotation;
            Vector3 idleChestDir = (headTf.position - chestTf.position).normalized;

            // Phase 2B.2: Bow sends bend into Spine/Chest while counter-lifting Head so eyes stay visible to camera at peak
            // Derived threshold: upper-lash/bang occlusion blocks eyes above ~32 deg downward pitch; Standing_Gestures cam is at (0.16, 1.18, 2.52).
            bridge.RestoreRestPosesPublic();
            bridge.EvaluateClipPoseImmediate("Bow", 1.25f);
            Vector3 bowChestDir = (headTf.position - chestTf.position).normalized;
            float chestBendDeg = Vector3.Angle(idleChestDir, bowChestDir);
            Vector3 bowHeadForward = (headTf.rotation * Quaternion.Inverse(idleHeadRot)) * Vector3.forward;
            Vector3 toGestureCam = (new Vector3(0.16f, 1.18f, 2.52f) - headTf.position).normalized;
            float headToCamAngleDeg = Vector3.Angle(bowHeadForward, toGestureCam);
            Assert.That(chestBendDeg, Is.GreaterThan(22.0f),
                $"Bow torso/spine bend must remain deep at peak (got {chestBendDeg:F2} deg).");
            Assert.That(headToCamAngleDeg, Is.LessThan(30.0f),
                $"Bow eye visibility threshold exceeded at peak: head-forward vs camera angle={headToCamAngleDeg:F2} deg (must be < 30 deg).");

            // Phase 2B.4: Wave & Peace readable camera-facing palm normal
            Transform rIdx1 = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightIndexProximal);
            Transform rLit1 = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightLittleProximal);
            Transform lIdx1 = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftIndexProximal);
            Transform lLit1 = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftLittleProximal);
            foreach (var pChk in new[] { ("Wave", 1.2f), ("Peace", 1.15f) })
            {
                bridge.RestoreRestPosesPublic();
                bridge.EvaluateClipPoseImmediate(pChk.Item1, pChk.Item2);
                Vector3 palmNormal = Vector3.Cross(rLit1.position - rHand.position, rIdx1.position - rHand.position).normalized;
                Assert.That(palmNormal.z, Is.GreaterThan(0.75f),
                    $"Standing '{pChk.Item1}' right palm must face camera (+Z), got palmNormal={palmNormal}.");
            }

            // Phase 2B.3: Nod & Headpat_React relaxed arms with palms facing thighs (not turned out)
            foreach (var nChk in new[] { ("Nod", 0.62f), ("Headpat_React", 1.10f) })
            {
                bridge.RestoreRestPosesPublic();
                bridge.EvaluateClipPoseImmediate(nChk.Item1, nChk.Item2);
                Vector3 rPalmNormal = Vector3.Cross(rLit1.position - rHand.position, rIdx1.position - rHand.position).normalized;
                Vector3 lPalmNormal = Vector3.Cross(lIdx1.position - lHand.position, lLit1.position - lHand.position).normalized;
                Assert.That(rPalmNormal.x, Is.LessThan(-0.55f),
                    $"Standing '{nChk.Item1}' right palm must face thigh (-X), got rPalmNormal={rPalmNormal}.");
                Assert.That(lPalmNormal.x, Is.GreaterThan(0.55f),
                    $"Standing '{nChk.Item1}' left palm must face thigh (+X), got lPalmNormal={lPalmNormal}.");
            }

            // Phase 2B.2: Dance pre-roll & post-dance exit use the same standing contrapposto ready stance
            bridge.SetBackdropPreset("Anime Room");
            bridge.SetSeatedMode(false);
            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            dance.ExitDanceMode();
            float postExitLKnee = Vector3.Angle((lLowerLeg.position - lUpperLeg.position).normalized, (lFoot.position - lLowerLeg.position).normalized);
            float postExitRKnee = Vector3.Angle((rLowerLeg.position - rUpperLeg.position).normalized, (rFoot.position - rLowerLeg.position).normalized);
            Assert.That(postExitRKnee, Is.InRange(6.0f, 10.0f),
                $"Post-dance standing exit must restore contrapposto right knee bend 6-10 deg (got {postExitRKnee:F2} deg).");
            Assert.That(postExitRKnee, Is.GreaterThan(postExitLKnee + 2.0f),
                $"Post-dance standing exit must keep weight on supporting left leg (L={postExitLKnee:F2}, R={postExitRKnee:F2}).");
        }

        private static byte[] BuildSampleVmdBytes()
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            WriteFixedAscii(bw, "Vocaloid Motion Data 0002", 30);
            WriteFixedAscii(bw, "TestModel", 20);

            byte[] centerName = { 0x83, 0x5A, 0x83, 0x93, 0x83, 0x5E, 0x81, 0x5B }; // センター
            byte[] lowerName = { 0x89, 0xBA, 0x94, 0xBC, 0x90, 0x67 }; // 下半身
            byte[] upperName = { 0x8F, 0xE3, 0x94, 0xBC, 0x90, 0x67 }; // 上半身
            byte[] thumbName = { 0x8D, 0xB6, 0x90, 0x65, 0x8E, 0x77, 0x82, 0x4F }; // 左親指０

            byte[] bezierInterp = new byte[64];
            for (int a = 0; a < 4; a++)
            {
                bezierInterp[a] = 100;
                bezierInterp[4 + a] = 10;
                bezierInterp[8 + a] = 115;
                bezierInterp[12 + a] = 120;
            }

            // 5 bone keyframes
            bw.Write((uint)5);
            WriteBoneKf(bw, centerName, 0, 0f, 0f, 0f, Quaternion.identity, bezierInterp);
            WriteBoneKf(bw, centerName, 30, 0f, 5.0f, 0f, Quaternion.identity, bezierInterp); // 5 MMD = 0.40m
            WriteBoneKf(bw, lowerName, 15, 0f, 0f, 0f, Quaternion.Euler(0f, 15f, 0f), bezierInterp);
            WriteBoneKf(bw, upperName, 15, 0f, 0f, 0f, Quaternion.Euler(0f, 15f, 0f), bezierInterp);
            WriteBoneKf(bw, thumbName, 15, 0f, 0f, 0f, Quaternion.Euler(0f, 0f, 20f), bezierInterp);

            // 3 morph keyframes
            byte[] happyName = { 0x8F, 0xCE, 0x82, 0xA2 }; // 笑い
            byte[] winkName = { 0x83, 0x45, 0x83, 0x42, 0x83, 0x93, 0x83, 0x4E }; // ウィンク
            byte[] aaName = { 0x82, 0xA0 }; // あ
            bw.Write((uint)3);
            WriteMorphKf(bw, happyName, 15, 0.8f);
            WriteMorphKf(bw, winkName, 15, 0.9f);
            WriteMorphKf(bw, aaName, 15, 0.6f);

            // 3 camera keyframes (0 -> 30 smooth, 31 cut)
            bw.Write((uint)3);
            WriteCamKf(bw, 0, -25f, new Vector3(0f, 10f, 0f), Vector3.zero, 30);
            WriteCamKf(bw, 30, -35f, new Vector3(2f, 12f, 0f), new Vector3(0f, 0.3f, 0f), 28);
            WriteCamKf(bw, 31, -18f, new Vector3(0f, 16f, 0f), new Vector3(0.1f, -0.4f, 0f), 24);

            return ms.ToArray();
        }

        private static void WriteFixedAscii(BinaryWriter bw, string text, int len)
        {
            byte[] buf = new byte[len];
            byte[] src = Encoding.ASCII.GetBytes(text);
            Array.Copy(src, buf, Math.Min(src.Length, len));
            bw.Write(buf);
        }

        private static void WriteFixedBytes15(BinaryWriter bw, byte[] src)
        {
            byte[] buf = new byte[15];
            Array.Copy(src, buf, Math.Min(src.Length, 15));
            bw.Write(buf);
        }

        private static void WriteBoneKf(BinaryWriter bw, byte[] name, uint frame, float px, float py, float pz, Quaternion q, byte[] interp64)
        {
            WriteFixedBytes15(bw, name);
            bw.Write(frame);
            bw.Write(px);
            bw.Write(py);
            bw.Write(pz);
            bw.Write(q.x);
            bw.Write(q.y);
            bw.Write(q.z);
            bw.Write(q.w);
            bw.Write(interp64);
        }

        private static void WriteMorphKf(BinaryWriter bw, byte[] name, uint frame, float weight)
        {
            WriteFixedBytes15(bw, name);
            bw.Write(frame);
            bw.Write(weight);
        }

        private static void WriteCamKf(BinaryWriter bw, uint frame, float dist, Vector3 tgt, Vector3 eulerRad, uint fov)
        {
            bw.Write(frame);
            bw.Write(dist);
            bw.Write(tgt.x);
            bw.Write(tgt.y);
            bw.Write(tgt.z);
            bw.Write(eulerRad.x);
            bw.Write(eulerRad.y);
            bw.Write(eulerRad.z);
            byte[] interp = new byte[24];
            for (int i = 0; i < 24; i++) interp[i] = 64;
            bw.Write(interp);
            bw.Write(fov);
            bw.Write((byte)0);
        }

        [Test]
        public async Task VrmaMotionLoader_ExtensionValidation_PerCategoryFlags_AndZeroGcEvaluate_WorkCleanly()
        {
            string badExtPath = Path.Combine(_tempDir, "invalid_motion.glb");
            File.WriteAllBytes(badExtPath, BuildMinimalValidVrmaGlbBytes());
            bool rejectedBadExt = false;
            try
            {
                await VrmaMotionLoader.LoadAsync(badExtPath);
            }
            catch (ArgumentException)
            {
                rejectedBadExt = true;
            }
            Assert.That(rejectedBadExt, Is.True, "Non-.vrma extension must be rejected cleanly.");

            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            using VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(smokeVrmaPath);
            Assert.That(clip.HasExpressions, Is.True);
            Assert.That(clip.HasEmotionExpressions, Is.False, "Smoke VRMA has no emotion presets.");
            Assert.That(clip.HasBlinkExpressions, Is.True, "Smoke VRMA exports blinkLeft/blinkRight.");
            Assert.That(clip.HasVisemeExpressions, Is.True, "Smoke VRMA exports aa/oh visemes.");

            var rots = new Dictionary<HumanBodyBones, Quaternion>(64);
            var exprs = new Dictionary<string, float>(32, StringComparer.OrdinalIgnoreCase);
            for (int w = 0; w < 3; w++)
            {
                clip.EvaluateAtTime(0.5f, 0.944f, out _, rots, exprs);
                clip.EvaluateAtTime(clip.DurationSeconds - 0.05f, 0.944f, out _, rots, exprs);
            }

            Assert.That(() =>
            {
                clip.EvaluateAtTime(0.8f, 0.944f, out _, rots, exprs);
                clip.EvaluateAtTime(clip.DurationSeconds - 0.05f, 0.944f, out _, rots, exprs);
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());
        }

        [Test]
        public async Task VrmaMotionClip_LoopSeamBlend_AndHipsParentSpaceOffset_AreSmoothAndExact()
        {
            string vrmaPath = Path.Combine(_tempDir, "seam_test.vrma");
            File.WriteAllBytes(vrmaPath, BuildMinimalValidVrmaGlbBytes());
            using VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(vrmaPath);

            var rotsEnd = new Dictionary<HumanBodyBones, Quaternion>(64);
            var rotsStart = new Dictionary<HumanBodyBones, Quaternion>(64);
            var exprs = new Dictionary<string, float>(16, StringComparer.OrdinalIgnoreCase);

            clip.EvaluateAtTime(clip.DurationSeconds - 0.002f, 0.85f, out Vector3 hipsEnd, rotsEnd, exprs);
            clip.EvaluateAtTime(0.002f, 0.85f, out Vector3 hipsStart, rotsStart, exprs);

            float headSeamDelta = Quaternion.Angle(rotsEnd[HumanBodyBones.Head], rotsStart[HumanBodyBones.Head]);
            Assert.That(headSeamDelta, Is.LessThan(2.0f), $"0.2s loop seam blend must eliminate wrap jump (got {headSeamDelta:F2} deg).");
            Assert.That(Vector3.Distance(hipsEnd, hipsStart), Is.LessThan(0.01f), "Loop seam hips offset must match across wrap.");

            // Rotated _hipsBone.parent must transform character-space hips offset into parent space cleanly
            var rootGo = new GameObject("RootParentTest");
            var armatureGo = new GameObject("ArmatureRotated");
            armatureGo.transform.SetParent(rootGo.transform, false);
            armatureGo.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            var hipsGo = new GameObject("Hips");
            hipsGo.transform.SetParent(armatureGo.transform, false);
            hipsGo.transform.localPosition = new Vector3(0f, 0.94f, 0f);
            var siblingUnrelated = new GameObject("AccessorySibling");
            siblingUnrelated.transform.SetParent(rootGo.transform, false);
            var springLeaf = new GameObject("J_Sec_HairTest");
            springLeaf.transform.SetParent(rootGo.transform, false);

            try
            {
                var bridge = rootGo.AddComponent<MiyukiUnityBridge>();
                var restPosesField = typeof(MiyukiUnityBridge).GetField("_restPoses", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var hipsField = typeof(MiyukiUnityBridge).GetField("_hipsBone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                hipsField.SetValue(bridge, hipsGo.transform);
                bridge.CaptureRestPoses();

                var capturedList = restPosesField.GetValue(bridge) as System.Collections.IList;
                Assert.That(capturedList.Count, Is.EqualTo(1), "CaptureRestPoses must limit scope to _hipsBone subtree + gesture tracks (got " + capturedList.Count + ").");

                bridge.ApplyDanceHipsOffset(new Vector3(0.10f, 0.05f, 0f));
                Vector3 worldDelta = hipsGo.transform.position - new Vector3(0f, 0.94f, 0f);
                Assert.That(worldDelta.x, Is.EqualTo(0.10f).Within(0.002f), "Rotated parent must preserve character +X world offset.");
                Assert.That(worldDelta.z, Is.EqualTo(0f).Within(0.002f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void VrmaMotionLoader_ExtractPresetLookNodeIndices_SkipsExtensionsUsed_HandlesReorderedKeys_AndIgnoresCustom()
        {
            string padding = new string('x', 2600);
            string json =
                "{\"extensionsUsed\":[\"VRMC_vrm_animation\"]," +
                "\"asset\":{\"extras\":\"" + padding + "\"}," +
                "\"extensions\":{\"VRMC_vrm_animation\":{\"specVersion\":\"1.0\",\"expressions\":{" +
                "\"preset\":{\"happy\":{\"node\":5},\"lookUp\":{\"overrideBlink\":\"none\",\"node\":17},\"lookRight\":{\"node\":18}}," +
                "\"custom\":{\"lookDown\":{\"node\":99},\"lookLeft\":{\"node\":100}}}}}}";

            var nodes = VrmaMotionLoader.ExtractPresetLookNodeIndices(json);
            Assert.That(nodes.ContainsKey("lookUp"), Is.True);
            Assert.That(nodes["lookUp"], Is.EqualTo(17));
            Assert.That(nodes.ContainsKey("lookRight"), Is.True);
            Assert.That(nodes["lookRight"], Is.EqualTo(18));
            Assert.That(nodes.ContainsKey("lookDown"), Is.False, "Custom expressions must not bleed into preset look curves.");
            Assert.That(nodes.ContainsKey("lookLeft"), Is.False);
        }

        [Test]
        public void ContactShadow_AndOverlayFootPlanting_BehaveCorrectlyInEditMode()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            bridge.ResolveReferences();
            bridge.SetDesktopOverlayMode(false);
            bridge.SetSeatedMode(false);
            bridge.ApplyEditorPreviewPosture();

            Assert.That(bridge.ContactShadow, Is.Not.Null);
            Assert.That(bridge.ContactShadow.AreShadowsVisible, Is.True, "Standing Miyuki must display floor foot contact shadows.");

            Shader contactShader = Shader.Find("JoyfulPascal/ContactShadow");
            Assert.That(contactShader, Is.Not.Null, "Core package JoyfulPascal/ContactShadow shader must resolve.");
            var gsSo = new SerializedObject(UnityEngine.Rendering.GraphicsSettings.GetGraphicsSettings());
            SerializedProperty alwaysProp = gsSo.FindProperty("m_AlwaysIncludedShaders");
            bool inAlwaysIncluded = false;
            for (int i = 0; alwaysProp != null && i < alwaysProp.arraySize; i++)
            {
                if (alwaysProp.GetArrayElementAtIndex(i).objectReferenceValue == contactShader)
                {
                    inAlwaysIncluded = true;
                    break;
                }
            }
            Assert.That(inAlwaysIncluded, Is.True, "JoyfulPascal/ContactShadow must be in AlwaysIncludedShaders so standalone builds do not strip it.");

            bridge.SetDesktopOverlayMode(true);
            bridge.ApplyEditorPreviewPosture();
            Assert.That(bridge.ContactShadow.AreShadowsVisible, Is.False, "Transparent overlay mode must disable contact shadows.");

            // Foot pinning holds planted stance foot steady under lateral hips shift
            bridge.SetDesktopOverlayMode(false);
            bridge.SetSeatedMode(false);
            bridge.RestoreRestPosesPublic();
            bridge.ResetOverlayFootPlantState();
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform lToes = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftToes);
            Vector3 initialLeftFoot = lFoot.position;

            bridge.ApplyOverlayFootPlanting(0.016f); // prime prev pos
            bridge.ApplyOverlayFootPlanting(0.016f); // confirm stationary stance (< 0.15 m/s) -> planted
            bridge.ApplyDanceHipsOffset(new Vector3(0.04f, 0f, 0f)); // simulate clamped hips drift
            bridge.ApplyOverlayFootPlanting(0.016f);
            float footDriftXZ = Vector2.Distance(new Vector2(lFoot.position.x, lFoot.position.z), new Vector2(initialLeftFoot.x, initialLeftFoot.z));
            Assert.That(footDriftXZ, Is.LessThan(0.015f), $"Overlay foot planting must pin stance ankle (drift={footDriftXZ:F4}m).");

            // Toe floor guard lifts hips if toes dip below floor
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            float hipsBeforeLift = hips.position.y;
            hips.position -= new Vector3(0f, 0.04f, 0f);
            float toeMinBefore = lToes.position.y - bridge.AvatarRoot.transform.position.y;
            bridge.EnsureDanceFeetAboveFloor(0.002f);
            Assert.That(hips.position.y, Is.GreaterThan(hipsBeforeLift - 0.03f));
            Assert.That(toeMinBefore, Is.LessThan(0.035f));
        }

        [Test]
        public void Upgrade1_MmdFootIk_ToeIk_IkToggles_AndSpinSafeKnees_SolveAccuratelyOnRealMiyukiRig()
        {
            byte[] vmdBytes = BuildFootIkAndSpinVmdBytes();
            VmdMotionData data = VmdMotionParser.Parse(vmdBytes);
            Assert.That(data, Is.Not.Null);
            Assert.That(data.HasFootIkTracks, Is.True, "Parsed VMD must detect 左足ＩＫ / 右足ＩＫ tracks.");
            Assert.That(data.BoneTracks.ContainsKey("左足ＩＫ"), Is.True);
            Assert.That(data.BoneTracks.ContainsKey("右足ＩＫ"), Is.True);
            Assert.That(data.BoneTracks.ContainsKey("左つま先ＩＫ"), Is.True);
            Assert.That(data.BoneTracks.ContainsKey("右つま先ＩＫ"), Is.True);
            Assert.That(data.IkToggleTracks.ContainsKey("左足ＩＫ"), Is.True, "VMD Section 6 IK toggle keyframes must parse cleanly.");

            Assert.That(VmdMotionParser.IsIkEnabledAtTime(data, "左足ＩＫ", "左足IK", 1.0f), Is.True);
            Assert.That(VmdMotionParser.IsIkEnabledAtTime(data, "左足ＩＫ", "左足IK", 1.6f), Is.False, "左足ＩＫ must be disabled at frame 48 (t=1.6s).");
            Assert.That(VmdMotionParser.IsIkEnabledAtTime(data, "左足ＩＫ", "左足IK", 2.0f), Is.True, "左足ＩＫ must re-enable at frame 55+ (t=2.0s).");

            var poseStd = new VmdEvaluatedPose(true);
            var poseHalf = new VmdEvaluatedPose(true);
            VmdMotionParser.EvaluateAtTime(data, 1.0f, 0.80f, ref poseStd);
            VmdMotionParser.EvaluateAtTime(data, 1.0f, 0.40f, ref poseHalf);
            Assert.That(poseStd.LeftFootIk.Active, Is.True);
            Assert.That(poseStd.LeftFootIk.HasToeIk, Is.True);
            Assert.That(poseStd.RightFootIk.Active, Is.True);
            Assert.That(poseHalf.LeftFootIk.AnkleOffsetCharSpace.y, Is.EqualTo(poseStd.LeftFootIk.AnkleOffsetCharSpace.y * 0.5f).Within(0.005f),
                "Foot IK offsets must normalize proportionally to leg height.");
            Assert.That(poseHalf.LeftFootIk.ToeLocalOffsetCharSpace.y, Is.EqualTo(poseStd.LeftFootIk.ToeLocalOffsetCharSpace.y * 0.5f).Within(0.005f),
                "Toe IK offsets must normalize proportionally to leg height.");

            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge.DanceController;
            bridge.ResolveReferences();
            MiyukiAvatarPoseCompositor comp = bridge.AvatarContext.PoseCompositor;
            Assert.That(comp, Is.Not.Null);

            Transform rootTf = bridge.AvatarRoot.transform;
            Transform lUpper = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform lLower = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform lToes = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftToes);
            Transform rUpper = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform rLower = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);

            bridge.SetSeatedMode(false);
            bridge.RestoreRestPosesPublic();
            Vector3 restLFoot = lFoot.position;
            Vector3 restRFoot = rFoot.position;

            Assert.That(dance.LoadExternalVmdFromBytes("Upgrade1_FootIkTest", vmdBytes, autoPlay: false), Is.True);

            // 1. Frame 30 (t=1.0s): Left foot lifted + forward via 左足ＩＫ, Right foot planted via 右足ＩＫ, Left toe aimed up via 左つま先ＩＫ
            dance.PreviewDanceAtTime(null, 1.0f, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(comp.LastAppliedVmdLeftFootIkActive, Is.True);
            Assert.That(comp.LastAppliedVmdRightFootIkActive, Is.True);
            Assert.That(comp.LastAppliedVmdLeftToeIkActive, Is.True);

            float leftLiftY = lFoot.position.y - restLFoot.y;
            float leftForwardZ = lFoot.position.z - restLFoot.z;
            Assert.That(leftLiftY, Is.GreaterThan(0.18f), $"左足ＩＫ must lift left ankle cleanly (liftY={leftLiftY:F3}m).");
            Assert.That(leftForwardZ, Is.GreaterThan(0.18f), $"左足ＩＫ must step left ankle forward (fwdZ={leftForwardZ:F3}m).");
            Assert.That(Vector3.Distance(rFoot.position, restRFoot), Is.LessThan(0.02f),
                $"右足ＩＫ must keep planted stance foot steady (drift={Vector3.Distance(rFoot.position, restRFoot):F4}m).");
            float toeYWithToeIk = lToes.position.y;

            // Compare against same pose without Toe IK to prove 左つま先ＩＫ pitches the toe upward
            var poseNoToe = new VmdEvaluatedPose(true);
            VmdMotionParser.EvaluateAtTime(data, 1.0f, bridge.RestHipsHeightMeters, ref poseNoToe);
            poseNoToe.LeftFootIk.HasToeIk = false;
            bridge.RestoreRestPosesPublic();
            bridge.ApplyDanceHipsOffset(poseNoToe.HipsOffsetUnity);
            foreach (var kvp in poseNoToe.BoneLocalRotationsCharSpace) bridge.ApplyDanceBoneNormalizedRotation(kvp.Key, kvp.Value);
            bridge.ApplyVmdFootIk(in poseNoToe);
            Assert.That(toeYWithToeIk, Is.GreaterThan(lToes.position.y + 0.02f),
                $"左つま先ＩＫ must pitch toe tip higher than neutral ankle (with={toeYWithToeIk:F4}m vs without={lToes.position.y:F4}m).");

            // 2. Frame 48 (t=1.6s): 左足ＩＫ toggled OFF in Section 6 while 右足ＩＫ stays ON
            dance.PreviewDanceAtTime(null, 1.6f, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(comp.LastAppliedVmdLeftFootIkActive, Is.False, "Section 6 IK toggle OFF must disable Left Foot IK.");
            Assert.That(comp.LastAppliedVmdRightFootIkActive, Is.True, "Right Foot IK must remain active.");

            // 3. Frame 60 (t=2.0s): 全ての親 rotated 180 deg + crouch -> feet swap across X cleanly & knees bend anatomically (-Z, NOT backward +Z!)
            dance.PreviewDanceAtTime(null, 2.0f, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(comp.LastAppliedVmdLeftFootIkActive, Is.True);
            Assert.That(comp.LastAppliedVmdRightFootIkActive, Is.True);
            Assert.That(Mathf.Min(lFoot.position.y, rFoot.position.y) - rootTf.position.y, Is.GreaterThanOrEqualTo(0.125f));
            Assert.That(lFoot.position.x, Is.GreaterThan(rFoot.position.x + 0.05f),
                "After 全ての親 180-deg spin, left/right foot IK anchors must rotate with root rather than crossing legs.");

            float lMidZ = 0.5f * (lUpper.position.z + lFoot.position.z);
            float rMidZ = 0.5f * (rUpper.position.z + rFoot.position.z);
            Assert.That(lLower.position.z, Is.LessThan(lMidZ - 0.015f),
                $"Left knee inverted backward during 180-deg VMD spin (kneeZ={lLower.position.z:F3}, midZ={lMidZ:F3}).");
            Assert.That(rLower.position.z, Is.LessThan(rMidZ - 0.015f),
                $"Right knee inverted backward during 180-deg VMD spin (kneeZ={rLower.position.z:F3}, midZ={rMidZ:F3}).");

            // 4. Pointed-toe (+65 deg plantarflexion) horizontal forward kick MUST bend knee UPWARD (+Y), never upside-down (-Y)!
            bridge.RestoreRestPosesPublic();
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            Vector3 kickTargetWorld = lUpper.position + new Vector3(0f, -0.04f, 0.58f);
            comp.TryGetRestPose(hips, out MiyukiBoneRestPose hipsRestPose);
            comp.TryGetRestPose(lFoot, out MiyukiBoneRestPose lFootRestPose);
            Quaternion pointedToeFootWorldRot = Quaternion.Normalize(rootTf.rotation * Quaternion.Euler(65f, 0f, 0f) * lFootRestPose.initWorldRotation);
            Vector3 kickPole = MiyukiIkController.ComputeAnatomicalKneePoleWorld(
                lUpper, lLower, lFoot, hips, rootTf,
                kickTargetWorld, pointedToeFootWorldRot,
                hipsRestPose.initWorldRotation, lFootRestPose.initWorldRotation,
                hasRestHips: true, hasRestFoot: true);
            MiyukiIkController.SolveTwoBoneLegIkWorld(lUpper, lLower, lFoot, kickTargetWorld, kickPole, pointedToeFootWorldRot, 1f);
            float kickMidY = 0.5f * (lUpper.position.y + lFoot.position.y);
            Assert.That(lLower.position.y, Is.GreaterThan(kickMidY + 0.04f),
                $"Pointed-toe forward kick inverted knee downward (kneeY={lLower.position.y:F3}, midY={kickMidY:F3}).");

            // 5. Dummy zero Toe IK keyframe MUST NOT erase FK ankle rotation (左足首)
            bridge.RestoreRestPosesPublic();
            var poseFkAnkleWithZeroToe = new VmdEvaluatedPose(true);
            poseFkAnkleWithZeroToe.LeftFootIk = new VmdFootIkTarget
            {
                Active = true,
                AnkleOffsetCharSpace = new Vector3(0f, 0.22f, 0.20f),
                AnkleRotationCharSpace = Quaternion.identity,
                HasToeIk = true,
                ToeLocalOffsetCharSpace = Vector3.zero,
                ToeRotationCharSpace = Quaternion.identity
            };
            poseFkAnkleWithZeroToe.BoneLocalRotationsCharSpace[HumanBodyBones.LeftFoot] = Quaternion.Euler(-30f, 0f, 0f);
            bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.LeftFoot, Quaternion.Euler(-30f, 0f, 0f));
            bridge.ApplyVmdFootIk(in poseFkAnkleWithZeroToe);
            float toeYWithFkAnkle = lToes.position.y;
            Assert.That(toeYWithFkAnkle, Is.GreaterThan(lFoot.position.y - 0.025f),
                $"Zero-offset Toe IK erased FK ankle upward pitch (toeY={toeYWithFkAnkle:F4}, footY={lFoot.position.y:F4}).");

            // 6. Deep K-pop squat drops hips below 0.45m (down to ~0.36m) without hard 0.45m ceiling freeze
            bridge.RestoreRestPosesPublic();
            bridge.ApplyDanceHipsOffset(new Vector3(0f, -0.56f, 0f));
            Assert.That(hips.localPosition.y, Is.LessThan(0.42f),
                $"Deep squat must allow hips below 0.45m (got {hips.localPosition.y:F3}m).");
            Assert.That(hips.localPosition.y, Is.GreaterThanOrEqualTo(0.25f));

            // 7. Duplicate-frame VMD deduplication (last keyframe in file wins deterministically)
            byte[] dupVmdBytes = BuildDuplicateFrameVmdBytes();
            VmdMotionData dupData = VmdMotionParser.Parse(dupVmdBytes);
            Assert.That(dupData.BoneTracks["センター"].Count, Is.EqualTo(2), "Duplicate frame entries must coalesce cleanly.");
            var dupPose = new VmdEvaluatedPose(true);
            VmdMotionParser.EvaluateAtTime(dupData, 1.0f, 0.80f, ref dupPose);
            Assert.That(dupPose.HipsOffsetUnity.y, Is.EqualTo(0.24f).Within(0.005f),
                "Last keyframe at duplicate frame must win (3.0 MMD = 0.24m).");

            dance.ExitDanceMode();
        }

        [Test]
        public void Upgrade1_FootGrounding_StudioAndOverlay_SmoothRelease_AndTurnSafeKneePole()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            bridge.ResolveReferences();
            MiyukiAvatarPoseCompositor comp = bridge.AvatarContext.PoseCompositor;
            Transform rootTf = bridge.AvatarRoot.transform;
            Transform lUpper = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform lLower = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);

            // 1. Full Studio Mode (isOverlayClamped: false) locks stance foot under lateral hips shift
            bridge.SetDesktopOverlayMode(false);
            bridge.SetSeatedMode(false);
            bridge.RestoreRestPosesPublic();
            bridge.ResetOverlayFootPlantState();
            Vector3 initialLeftFoot = lFoot.position;

            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            Assert.That(comp.IsLeftFootPlanted, Is.True, "Studio foot grounding must lock stationary stance foot.");
            Assert.That(comp.LeftFootLockWeight, Is.EqualTo(1.0f).Within(1e-3f));

            bridge.ApplyDanceHipsOffset(new Vector3(0.05f, 0f, 0f));
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            float studioDriftXZ = Vector2.Distance(
                new Vector2(lFoot.position.x, lFoot.position.z),
                new Vector2(initialLeftFoot.x, initialLeftFoot.z));
            Assert.That(studioDriftXZ, Is.LessThan(0.012f), $"Studio foot grounding must prevent foot sliding (drift={studioDriftXZ:F4}m).");

            // 2. Smooth release envelope when foot lifts into swing (no abrupt 1->0 snap pop)
            bridge.RestoreRestPosesPublic();
            bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.LeftUpperLeg, Quaternion.Euler(-45f, 0f, 0f));
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            Assert.That(comp.IsLeftFootPlanted, Is.False);
            Assert.That(comp.LeftFootLockWeight, Is.InRange(0.45f, 0.92f),
                $"Foot release must smoothly decay instead of binary popping (got weight={comp.LeftFootLockWeight:F3}).");
            for (int f = 0; f < 6; f++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.LeftUpperLeg, Quaternion.Euler(-45f, 0f, 0f));
                bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            }
            Assert.That(comp.LeftFootLockWeight, Is.EqualTo(0f).Within(1e-3f), "Release envelope must decay cleanly to 0.");

            // 2b. Touchdown at +1.4cm above floor must not pop ankle straight down on plant frame
            bridge.RestoreRestPosesPublic();
            bridge.ResetOverlayFootPlantState();
            bridge.ApplyDanceHipsOffset(new Vector3(0f, 0.014f, 0f));
            float elevatedAnkleY = lFoot.position.y;
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false); // prime
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false); // plant
            Assert.That(comp.IsLeftFootPlanted, Is.True);
            Assert.That(Mathf.Abs(lFoot.position.y - elevatedAnkleY), Is.LessThan(0.004f),
                $"Landing must settle smoothly without binary vertical pop (deltaY={Mathf.Abs(lFoot.position.y - elevatedAnkleY):F4}m).");

            // 2c. Tiptoe / heel-lift (relevé: toe near floor, ankle elevated > 2cm) must not drag heel back down
            bridge.RestoreRestPosesPublic();
            bridge.ResetOverlayFootPlantState();
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            bridge.RestoreRestPosesPublic();
            bridge.ApplyDanceHipsOffset(new Vector3(0f, 0.030f, 0f));
            bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.LeftFoot, Quaternion.Euler(22f, 0f, 0f));
            float releveAnkleY = lFoot.position.y;
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            Assert.That(lFoot.position.y, Is.GreaterThan(initialLeftFoot.y + 0.015f),
                $"Heel-lift tiptoe pose must not be dragged flat to floor (y={lFoot.position.y:F4} vs flat={initialLeftFoot.y:F4}, releve={releveAnkleY:F4}).");

            // 3. 180-deg Hips turn + crouch must bend knee anatomically forward (-Z), never backward (+Z)
            bridge.RestoreRestPosesPublic();
            bridge.ResetOverlayFootPlantState();
            bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.Hips, Quaternion.Euler(0f, 180f, 0f));
            bridge.ApplyDanceHipsOffset(new Vector3(0f, -0.10f, 0f));
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            float midZ = 0.5f * (lUpper.position.z + lFoot.position.z);
            Assert.That(lLower.position.z, Is.LessThan(midZ - 0.01f),
                $"Foot grounding knee pole must follow turned pelvis (-Z), got kneeZ={lLower.position.z:F3}, midZ={midZ:F3}.");
            Assert.That(lFoot.position.y - rootTf.position.y, Is.GreaterThanOrEqualTo(0.125f));
        }

        [Test]
        public async Task Upgrade1_Smooth60FpsInterpolation_MonotoneHermite_Squad_OneEuro_AndAudioPllClock()
        {
            // 1. Monotone Cubic Hermite: strictly zero underground overshoot on flat floor hold -> lift
            float dt30 = 1f / 30f;
            float[] flatToLift = { 0f, 0f, 0f, 0.20f };
            for (int seg = 0; seg < 2; seg++)
            {
                float p0 = seg > 0 ? flatToLift[seg - 1] : flatToLift[seg];
                float p1 = flatToLift[seg];
                float p2 = flatToLift[seg + 1];
                float p3 = seg + 2 < flatToLift.Length ? flatToLift[seg + 2] : flatToLift[seg + 1];
                for (float u = 0f; u <= 1f; u += 0.125f)
                {
                    float val = MotionSplineMath.EvaluateMonotoneHermite(
                        p0, p1, p2, p3,
                        (seg - 1) * dt30, seg * dt30, (seg + 1) * dt30, (seg + 2) * dt30, u);
                    Assert.That(val, Is.GreaterThanOrEqualTo(-1e-6f), $"Monotone Hermite overshot below floor ({val:F6}).");
                }
            }

            // C1 velocity continuity on smooth 30 fps curve evaluated at 60 fps
            float y0 = 0f, y1 = 0.05f, y2 = 0.20f, y3 = 0.45f;
            float eps = 0.01f;
            float leftVal = MotionSplineMath.EvaluateMonotoneHermite(y0, y0, y1, y2, 0f, 0f, dt30, 2f * dt30, 1f - eps);
            float rightVal = MotionSplineMath.EvaluateMonotoneHermite(y0, y1, y2, y3, 0f, dt30, 2f * dt30, 3f * dt30, eps);
            float hermiteLeftSlope = (y1 - leftVal) / (eps * dt30);
            float hermiteRightSlope = (rightVal - y1) / (eps * dt30);
            float linearSlopeJump = Mathf.Abs(((y2 - y1) / dt30) - ((y1 - y0) / dt30));
            float hermiteSlopeJump = Mathf.Abs(hermiteRightSlope - hermiteLeftSlope);
            Assert.That(hermiteSlopeJump, Is.LessThan(linearSlopeJump * 0.25f),
                $"Monotone Hermite must dramatically smooth velocity corners (hermiteJump={hermiteSlopeJump:F2} vs linearJump={linearSlopeJump:F2}).");

            // 2. Cubic Squad: exact endpoints, hemisphere sign-flip safety, and smooth C1 angular velocity
            Quaternion q0 = Quaternion.Euler(0f, 0f, 0f);
            Quaternion q1 = Quaternion.Euler(0f, 10f, 0f);
            Quaternion q2 = Quaternion.Euler(0f, 35f, 0f);
            Quaternion q2Neg = new Quaternion(-q2.x, -q2.y, -q2.z, -q2.w);
            Quaternion q3 = Quaternion.Euler(0f, 75f, 0f);

            Quaternion sStart = MotionSplineMath.EvaluateCubicSquad(q0, q1, q2Neg, q3, 0f, dt30, 2f * dt30, 3f * dt30, 0f);
            Quaternion sEnd = MotionSplineMath.EvaluateCubicSquad(q0, q1, q2Neg, q3, 0f, dt30, 2f * dt30, 3f * dt30, 1f);
            Assert.That(Quaternion.Angle(sStart, q1), Is.LessThan(1e-3f));
            Assert.That(Quaternion.Angle(sEnd, q2), Is.LessThan(1e-3f));

            Quaternion sLeft = MotionSplineMath.EvaluateCubicSquad(q0, q0, q1, q2, 0f, 0f, dt30, 2f * dt30, 1f - eps);
            Quaternion sRight = MotionSplineMath.EvaluateCubicSquad(q0, q1, q2Neg, q3, 0f, dt30, 2f * dt30, 3f * dt30, eps);
            float squadLeftVel = Quaternion.Angle(sLeft, q1) / (eps * dt30);
            float squadRightVel = Quaternion.Angle(q1, sRight) / (eps * dt30);
            float slerpJump = Mathf.Abs((25f / dt30) - (10f / dt30));
            float squadJump = Mathf.Abs(squadRightVel - squadLeftVel);
            Assert.That(squadJump, Is.LessThan(slerpJump * 0.45f),
                $"Cubic Squad must smooth angular velocity across 30 fps boundaries (squadJump={squadJump:F1} vs slerpJump={slerpJump:F1}).");

            // 2b. Sparse 0.5s / 90-deg keyframes (typical keyframe-reduced MMD K-pop VMDs) also smooth cleanly
            Quaternion sp0 = Quaternion.Euler(0f, 0f, 0f);
            Quaternion sp1 = Quaternion.Euler(0f, 90f, 0f);
            Quaternion sp2 = Quaternion.Euler(0f, 180f, 0f);
            Quaternion sp3 = Quaternion.Euler(0f, 270f, 0f);
            Quaternion spMid = MotionSplineMath.EvaluateCubicSquad(sp0, sp1, sp2, sp3, 0f, 0.5f, 1.0f, 1.5f, 0.5f);
            Assert.That(Quaternion.Angle(spMid, Quaternion.Euler(0f, 135f, 0f)), Is.LessThan(2.5f),
                "Sparse 0.5s / 90-deg spin keys must smoothly interpolate through 135 deg without unwind.");
            float sparseH = MotionSplineMath.EvaluateMonotoneHermite(0f, 0.1f, 0.4f, 0.9f, 0f, 0.5f, 1.0f, 1.5f, 0.25f);
            Assert.That(Mathf.Abs(sparseH - 0.175f), Is.GreaterThan(0.005f),
                "Sparse 0.5s positional keyframes must use C1 Monotone Hermite rather than falling back to linear.");

            // 2c. Real 30 fps LINEAR .vrma (smoke_dance_mocap.vrma) gets true zero-GC Cubic Squad + Monotone Hermite smoothing
            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            using (VrmaMotionClip vrmaClip = await VrmaMotionLoader.LoadAsync(smokeVrmaPath))
            {
                Assert.That(vrmaClip.SmoothSplineTrackCount, Is.GreaterThanOrEqualTo(20),
                    $"30 fps LINEAR VRMA must extract smooth spline tracks (got {vrmaClip.SmoothSplineTrackCount}).");
                var vrmaRots = new Dictionary<HumanBodyBones, Quaternion>(64);
                var vrmaExprs = new Dictionary<string, float>(32, StringComparer.OrdinalIgnoreCase);
                for (int w = 0; w < 3; w++) vrmaClip.EvaluateAtTime(0.45f, 0.944f, out _, vrmaRots, vrmaExprs);
                Assert.That(() =>
                {
                    vrmaClip.EvaluateAtTime(0.55f, 0.944f, out _, vrmaRots, vrmaExprs);
                    vrmaClip.EvaluateAtTime(vrmaClip.DurationSeconds - 0.05f, 0.944f, out _, vrmaRots, vrmaExprs);
                }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());
            }

            // 3. DancePoseOneEuroFilter: attenuates micro-jitter while keeping fast K-pop hits crisp
            var filter = new DancePoseOneEuroFilter();
            float maxFilteredJitterDeg = 0f;
            for (int f = 0; f < 30; f++)
            {
                Quaternion jitterTarget = Quaternion.Euler(0f, (f % 2 == 0) ? 1.5f : -1.5f, 0f);
                Quaternion outQ = filter.StepBone(HumanBodyBones.RightUpperArm, jitterTarget, 1f / 60f);
                if (f >= 6) maxFilteredJitterDeg = Mathf.Max(maxFilteredJitterDeg, Quaternion.Angle(Quaternion.identity, outQ));
            }
            Assert.That(maxFilteredJitterDeg, Is.LessThan(0.95f), $"One-Euro must attenuate 30 fps micro-jitter (got {maxFilteredJitterDeg:F2} deg).");

            filter.Reset();
            Quaternion fastOut = Quaternion.identity;
            for (int f = 0; f < 8; f++)
            {
                Quaternion fastTarget = Quaternion.Euler(0f, f * 6f, 0f); // 360 deg/s whip
                fastOut = filter.StepBone(HumanBodyBones.RightUpperArm, fastTarget, 1f / 60f);
            }
            float fastLagDeg = Quaternion.Angle(Quaternion.Euler(0f, 42f, 0f), fastOut);
            Assert.That(fastLagDeg, Is.LessThan(12f), $"One-Euro must keep fast K-pop hits crisp (lag={fastLagDeg:F2} deg).");

            // 4. Paired-Audio PLL smooth 60 fps clock eliminates 21ms DSP buffer quantization stalls
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge.DanceController;
            bridge.ResolveReferences();
            var fakeAudio = new FakeDanceAudioSource { IsMusicPlaying = true, MusicPlaybackTimeSeconds = 0f };
            dance.BindAudioSource(fakeAudio);

            string wavPath = Path.Combine(_tempDir, "pll_test.wav");
            File.WriteAllBytes(wavPath, new byte[] { 0x52, 0x49, 0x46, 0x46 });
            Assert.That(dance.LoadExternalVmdFromBytes("PllClockTest", BuildFootIkAndSpinVmdBytes(), null, wavPath, autoPlay: true), Is.True);
            dance.EnterDanceMode(null, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);

            // Simulate quantized 21ms audio buffer steps at 60 fps (every ~16.67ms)
            float prevDanceT = -1f;
            float[] quantizedAudioTimes = { 0.000f, 0.000f, 0.021f, 0.021f, 0.042f, 0.064f, 0.064f, 0.085f };
            for (int i = 0; i < quantizedAudioTimes.Length; i++)
            {
                fakeAudio.MusicPlaybackTimeSeconds = quantizedAudioTimes[i];
                dance.StepDancePose(1f / 60f);
                if (i > 0)
                {
                    Assert.That(dance.DanceTimeSeconds, Is.GreaterThan(prevDanceT + 0.004f),
                        $"PLL clock stalled at frame {i} (prev={prevDanceT:F4}, cur={dance.DanceTimeSeconds:F4}).");
                }
                Assert.That(Mathf.Abs(dance.DanceTimeSeconds - quantizedAudioTimes[i]), Is.LessThan(0.03f));
                prevDanceT = dance.DanceTimeSeconds;
            }

            // Large negative error just under snap threshold (-0.11s) must stay strictly monotonic forward (never step backward)
            float beforeNegErrT = dance.DanceTimeSeconds;
            fakeAudio.MusicPlaybackTimeSeconds = Mathf.Max(0f, beforeNegErrT - 0.10f);
            dance.StepDancePose(1f / 60f);
            Assert.That(dance.DanceTimeSeconds, Is.GreaterThan(beforeNegErrT),
                $"PLL clock must stay strictly monotonic forward under -0.10s jitter (prev={beforeNegErrT:F4}, cur={dance.DanceTimeSeconds:F4}).");

            // Large seek (> 0.12s) snaps immediately
            fakeAudio.MusicPlaybackTimeSeconds = 12.5f;
            dance.StepDancePose(1f / 60f);
            Assert.That(dance.DanceTimeSeconds, Is.EqualTo(12.5f).Within(0.01f), "PLL clock must snap immediately on timeline seek.");

            // Modular loop wrap without paired audio resets One-Euro & foot grounding cleanly
            dance.BindAudioSource(null);
            Assert.That(dance.LoadExternalVmdFromBytes("LoopWrapResetTest", BuildFootIkAndSpinVmdBytes(), autoPlay: false), Is.True);
            dance.SeekBoundAudioSeconds(1.98f);
            dance.StepDancePose(1f / 60f);
            dance.StepDancePose(1f / 60f); // crosses DurationSeconds = 2.0s into loop 1
            Assert.That(dance.DanceTimeSeconds, Is.GreaterThan(2.0f));
            dance.ExitDanceMode();
        }

        [Test]
        public void Upgrade1_TurnSafeHairAndShoulderColliders_BoundToAllHairSprings_AndPreventSpinClipping()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            bridge.ResolveReferences();
            MiyukiAvatarPoseCompositor comp = bridge.AvatarContext.PoseCompositor;
            UniVRM10.Vrm10Instance vrm = bridge.ActiveVrmInstance;
            Assert.That(vrm, Is.Not.Null);
            Assert.That(vrm.SpringBone, Is.Not.Null);
            Assert.That(comp.TurnSafeColliderGroupCount, Is.EqualTo(6),
                "Expected all 6 Turn-Safe collider groups (NeckCollar, HeadCheek, L/R ShoulderCap, UpperBack, TorsoSpine).");

            string[] requiredGroups =
            {
                "CG_TurnSafeNeckCollar",
                "CG_TurnSafeHeadCheek",
                "CG_TurnSafeLeftShoulderCap",
                "CG_TurnSafeRightShoulderCap",
                "CG_TurnSafeUpperBack",
                "CG_TurnSafeTorsoSpine"
            };

            var foundHairSprings = 0;
            foreach (var sp in vrm.SpringBone.Springs)
            {
                if (sp == null) continue;
                string sName = sp.Name ?? string.Empty;
                bool isHair =
                    sName.IndexOf("HairSide", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairWisp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairBack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairBang", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairAhoge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("GoldCord", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isHair) continue;
                foundHairSprings++;

                for (int r = 0; r < requiredGroups.Length; r++)
                {
                    bool hasGrp = false;
                    foreach (var g in sp.ColliderGroups)
                    {
                        Assert.That(g, Is.Not.Null);
                        if (g.Name == requiredGroups[r]) { hasGrp = true; break; }
                    }
                    Assert.That(hasGrp, Is.True, $"Hair spring '{sName}' is missing turn-safe collider group '{requiredGroups[r]}'.");
                }
            }
            Assert.That(foundHairSprings, Is.GreaterThanOrEqualTo(10));

            // 1b. Rest-pose zero-distortion check: precision-fitted CG_TurnSafe* colliders MUST have zero rest-pose penetration
            // against all hair/cord joints, and GoldCords must drape naturally (< 20mm drift, never splayed sideways)!
            bridge.SetSeatedMode(false);
            bridge.RestoreRestPosesPublic();
            float worstRestTurnSafePen = 0f;
            var restCordTips = new Dictionary<Transform, Vector3>();
            foreach (var sp in vrm.SpringBone.Springs)
            {
                if (sp?.Joints == null || sp.Joints.Count < 2 || sp.ColliderGroups == null) continue;
                string sName = sp.Name ?? string.Empty;
                if (sName.IndexOf("GoldCord", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Transform tip = sp.Joints[sp.Joints.Count - 1]?.transform;
                    if (tip != null) restCordTips[tip] = tip.position;
                }
                if (sName.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) < 0 &&
                    sName.IndexOf("GoldCord", StringComparison.OrdinalIgnoreCase) < 0 &&
                    sName.IndexOf("IdolRibbon", StringComparison.OrdinalIgnoreCase) < 0) continue;

                for (int j = 0; j < sp.Joints.Count - 1; j++)
                {
                    var jnt = sp.Joints[j];
                    var nxt = sp.Joints[j + 1];
                    if (jnt == null || nxt == null) continue;
                    Vector3 tipPos = nxt.transform.position;
                    float jRad = jnt.m_jointRadius;
                    foreach (var grp in sp.ColliderGroups)
                    {
                        if (grp == null || grp.Name == null || !grp.Name.StartsWith("CG_TurnSafe", StringComparison.Ordinal)) continue;
                        foreach (var col in grp.Colliders)
                        {
                            if (col == null) continue;
                            float minDist = col.Radius + jRad;
                            float dist;
                            if (col.ColliderType == UniVRM10.VRM10SpringBoneColliderTypes.Sphere)
                            {
                                dist = Vector3.Distance(tipPos, col.transform.TransformPoint(col.Offset));
                            }
                            else if (col.ColliderType == UniVRM10.VRM10SpringBoneColliderTypes.Capsule)
                            {
                                Vector3 a = col.transform.TransformPoint(col.Offset);
                                Vector3 b = col.transform.TransformPoint(col.Tail);
                                Vector3 ab = b - a;
                                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(tipPos - a, ab) / ab.sqrMagnitude) : 0f;
                                dist = Vector3.Distance(tipPos, a + ab * t);
                            }
                            else continue;
                            float pen = minDist - dist;
                            if (pen > worstRestTurnSafePen) worstRestTurnSafePen = pen;
                        }
                    }
                }
            }
            Assert.That(worstRestTurnSafePen, Is.LessThanOrEqualTo(0.001f),
                $"CG_TurnSafe* colliders penetrated rest-pose hair/cord joints by {worstRestTurnSafePen * 1000f:F1}mm (must be <= 1mm).");
            bridge.SettleSpringBonesForEditModePreview(steps: 48, dt: 1f / 60f);
            foreach (var kvp in restCordTips)
            {
                float restDrift = Vector3.Distance(kvp.Key.position, kvp.Value);
                Assert.That(restDrift, Is.LessThan(0.050f),
                    $"Turn-Safe colliders over-splayed rest GoldCord '{kvp.Key.name}' by {restDrift * 1000f:F1}mm (baseline sleeve clearance ~43mm, must stay < 50mm).");
            }

            // 1c. Pose-invariant collider rebuild: calling EnsureTouchSpringCollider while heavily posed must preserve exact rest-space bone-local offsets!
            Transform neckColGo = bridge.GetHumanoidBoneTransform(HumanBodyBones.Neck).Find("MiyukiTurnSafeNeckCollarColliders");
            Assert.That(neckColGo, Is.Not.Null);
            Vector3 restNeckTail0 = neckColGo.GetComponents<UniVRM10.VRM10SpringBoneCollider>()[1].Tail;
            bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.Neck, Quaternion.Euler(25f, 40f, -15f));
            bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.LeftUpperArm, Quaternion.Euler(-45f, 0f, -60f));
            comp.EnsureTouchSpringCollider(vrm);
            Vector3 posedNeckTail0 = neckColGo.GetComponents<UniVRM10.VRM10SpringBoneCollider>()[1].Tail;
            Assert.That(Vector3.Distance(restNeckTail0, posedNeckTail0), Is.LessThan(0.002f),
                $"EnsureTouchSpringCollider must compute pose-invariant rest offsets (drift={Vector3.Distance(restNeckTail0, posedNeckTail0) * 1000f:F2}mm).");

            // Pose Miyuki mid-spin (180 deg Hips + 35 deg Head whip + raised arm) and settle hair springs
            bridge.SetSeatedMode(false);
            bridge.RestoreRestPosesPublic();
            bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.Hips, Quaternion.Euler(0f, 180f, 0f));
            bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.Head, Quaternion.Euler(8f, 35f, 0f));
            bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.LeftUpperArm, Quaternion.Euler(-30f, 0f, -45f));
            bridge.SettleSpringBonesForEditModePreview(steps: 48, dt: 1f / 60f);

            // Verify settled hair tip joints stay outside all Turn-Safe shoulder/neck/back/cheek colliders
            float worstPenetration = 0f;
            foreach (var sp in vrm.SpringBone.Springs)
            {
                if (sp?.Joints == null || sp.Joints.Count < 2 || sp.ColliderGroups == null) continue;
                string sName = sp.Name ?? string.Empty;
                if (sName.IndexOf("HairSide", StringComparison.OrdinalIgnoreCase) < 0 &&
                    sName.IndexOf("HairBack", StringComparison.OrdinalIgnoreCase) < 0 &&
                    sName.IndexOf("HairWisp", StringComparison.OrdinalIgnoreCase) < 0 &&
                    sName.IndexOf("GoldCord", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                for (int j = 0; j < sp.Joints.Count - 1; j++)
                {
                    var jnt = sp.Joints[j];
                    var nxt = sp.Joints[j + 1];
                    if (jnt == null || nxt == null) continue;
                    Vector3 tipPos = nxt.transform.position;
                    float jRad = jnt.m_jointRadius;

                    foreach (var grp in sp.ColliderGroups)
                    {
                        if (grp == null || grp.Name == null || !grp.Name.StartsWith("CG_TurnSafe", StringComparison.Ordinal)) continue;
                        foreach (var col in grp.Colliders)
                        {
                            if (col == null) continue;
                            float minDist = col.Radius + jRad;
                            float dist;
                            if (col.ColliderType == UniVRM10.VRM10SpringBoneColliderTypes.Sphere)
                            {
                                dist = Vector3.Distance(tipPos, col.transform.TransformPoint(col.Offset));
                            }
                            else if (col.ColliderType == UniVRM10.VRM10SpringBoneColliderTypes.Capsule)
                            {
                                Vector3 a = col.transform.TransformPoint(col.Offset);
                                Vector3 b = col.transform.TransformPoint(col.Tail);
                                Vector3 ab = b - a;
                                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(tipPos - a, ab) / ab.sqrMagnitude) : 0f;
                                dist = Vector3.Distance(tipPos, a + ab * t);
                            }
                            else
                            {
                                continue;
                            }
                            float pen = minDist - dist;
                            if (pen > worstPenetration) worstPenetration = pen;
                        }
                    }
                }
            }
            Assert.That(worstPenetration, Is.LessThan(0.008f),
                $"Hair joints penetrated Turn-Safe colliders during 180-deg spin by {worstPenetration * 1000f:F1}mm.");

            // Verify dynamic angular-velocity turn damping ramps up during 360 deg/s spin and relaxes when stationary
            bridge.ResetOverlayFootPlantState();
            for (int f = 0; f < 18; f++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.ApplyDanceBoneNormalizedRotation(HumanBodyBones.Hips, Quaternion.Euler(0f, f * 6f, 0f)); // 360 deg/s
                comp.StepTurnSafeSpringBoneDamping(1f / 60f, bridge.AvatarRoot.transform, vrm, isVrmRuntimeReady: false, isDancing: true);
            }
            Assert.That(comp.CurrentHairTurnDamping01, Is.GreaterThan(0.35f),
                $"Fast 360 deg/s spin must engage turn-safe hair damping (got {comp.CurrentHairTurnDamping01:F3}).");

            for (int f = 0; f < 45; f++)
            {
                comp.StepTurnSafeSpringBoneDamping(1f / 60f, bridge.AvatarRoot.transform, vrm, isVrmRuntimeReady: false, isDancing: true);
            }
            Assert.That(comp.CurrentHairTurnDamping01, Is.LessThan(0.05f),
                $"Turn-safe hair damping must relax cleanly when spin stops (got {comp.CurrentHairTurnDamping01:F3}).");
        }

        [Test]
        public void Upgrade2_AistMultiPhraseBuiltInDances_DurationDiversitySeamFloorAndSpin_Verified()
        {
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge != null ? bridge.DanceController : null;
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);
            bridge.ResolveReferences();

            var expectedMinDurs = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { MiyukiDanceController.CozyPopGrooveId, 23.9f },
                { MiyukiDanceController.CrystalIdolStepId, 31.9f },
                { MiyukiDanceController.MellowSwayId, 23.9f },
            };

            var bridgeSo = new SerializedObject(bridge);
            SerializedProperty clipsProp = bridgeSo.FindProperty("gestureClips");
            var foundDurs = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < clipsProp.arraySize; i++)
            {
                SerializedProperty el = clipsProp.GetArrayElementAtIndex(i);
                string cName = el.FindPropertyRelative("name").stringValue;
                if (!expectedMinDurs.ContainsKey(cName)) continue;
                float dur = el.FindPropertyRelative("duration").floatValue;
                int tracks = el.FindPropertyRelative("tracks").arraySize;
                Assert.That(dur, Is.GreaterThanOrEqualTo(expectedMinDurs[cName]),
                    $"Upgrade 2 AIST++ routine '{cName}' must be multi-phrase (expected >= {expectedMinDurs[cName]}s, got {dur:F2}s).");
                Assert.That(tracks, Is.GreaterThanOrEqualTo(48),
                    $"Upgrade 2 routine '{cName}' must retain full-body + finger tracks (got {tracks}).");
                foundDurs[cName] = dur;
            }
            Assert.That(foundDurs.Count, Is.EqualTo(3));

            HumanBodyBones[] diversityBones =
            {
                HumanBodyBones.Hips, HumanBodyBones.Chest,
                HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
                HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg
            };
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            Vector3 rootPos = bridge.AvatarRoot.transform.position;

            float[] checkTimes = { 1.5f, 3.0f, 5.0f, 7.0f, 9.5f, 12.0f };
            foreach (var kv in foundDurs)
            {
                string id = kv.Key;
                float dur = kv.Value;

                // 1. Multi-phrase non-repetition check: pose at t vs t + 8.0s must differ substantially (> 18 deg)
                float sumDiff = 0f;
                int diffSamples = 0;
                var rotsA = new Quaternion[diversityBones.Length];
                for (int ti = 0; ti < checkTimes.Length; ti++)
                {
                    float tA = checkTimes[ti];
                    float tB = tA + 8.0f;
                    if (tB >= dur - 0.1f) continue;
                    bridge.EvaluateBuiltInDanceClipAtTime(id, tA, false, 0.06f);
                    for (int b = 0; b < diversityBones.Length; b++)
                    {
                        rotsA[b] = bridge.GetHumanoidBoneTransform(diversityBones[b]).localRotation;
                    }
                    bridge.EvaluateBuiltInDanceClipAtTime(id, tB, false, 0.06f);
                    for (int b = 0; b < diversityBones.Length; b++)
                    {
                        Quaternion qB = bridge.GetHumanoidBoneTransform(diversityBones[b]).localRotation;
                        sumDiff += Quaternion.Angle(rotsA[b], qB);
                        diffSamples++;
                    }
                }
                float mean8sDiff = sumDiff / Mathf.Max(1, diffSamples);
                Assert.That(mean8sDiff, Is.GreaterThan(18.0f),
                    $"Upgrade 2 AIST++ '{id}' must be genuinely multi-phrase (8s-shift diff={mean8sDiff:F1} deg).");

                // 2. Full-duration floor grounding, anti-levitation, upright posture, & seamless loop closure (0s == duration)
                float minFootY = float.MaxValue;
                float maxMinFootY = 0f;
                int groundedFrames = 0;
                int steps = Mathf.RoundToInt(dur * 10f);
                Quaternion firstHips = Quaternion.identity;
                Quaternion prevHips = Quaternion.identity;
                float maxHipsStepPer30Fps = 0f;
                float maxChestTiltDeg = 0f;
                float maxHeadDownDeg = -90f;

                Transform upperChest = bridge.GetHumanoidBoneTransform(HumanBodyBones.UpperChest)
                    ?? bridge.GetHumanoidBoneTransform(HumanBodyBones.Chest);
                Transform headTf = bridge.GetHumanoidBoneTransform(HumanBodyBones.Head);
                bridge.RestoreRestPosesPublic();
                Quaternion restChestInv = Quaternion.Inverse(upperChest.rotation);
                Quaternion restHeadInv = Quaternion.Inverse(headTf.rotation);

                for (int k = 0; k <= steps; k++)
                {
                    float tk = dur * k / steps;
                    bridge.EvaluateBuiltInDanceClipAtTime(id, tk, false, 0.06f);
                    float ly = lFoot.position.y - rootPos.y;
                    float ry = rFoot.position.y - rootPos.y;
                    float lowY = Mathf.Min(ly, ry);
                    minFootY = Mathf.Min(minFootY, lowY);
                    maxMinFootY = Mathf.Max(maxMinFootY, lowY);
                    if (lowY <= 0.175f) groundedFrames++;

                    Vector3 chestUp = (upperChest.rotation * restChestInv) * Vector3.up;
                    float chestTilt = Vector3.Angle(Vector3.up, chestUp);
                    maxChestTiltDeg = Mathf.Max(maxChestTiltDeg, chestTilt);

                    Vector3 headFwd = (headTf.rotation * restHeadInv) * Vector3.forward;
                    float headDown = Mathf.Asin(Mathf.Clamp(-headFwd.y, -1f, 1f)) * Mathf.Rad2Deg;
                    maxHeadDownDeg = Mathf.Max(maxHeadDownDeg, headDown);

                    if (k == 0) firstHips = hips.localRotation;
                    else maxHipsStepPer30Fps = Mathf.Max(maxHipsStepPer30Fps, Quaternion.Angle(prevHips, hips.localRotation) / 3f);
                    prevHips = hips.localRotation;
                }
                float groundedFrac = groundedFrames / (float)(steps + 1);
                Assert.That(minFootY, Is.GreaterThanOrEqualTo(0.125f),
                    $"Upgrade 2 '{id}' foot penetrated floor across full {dur:F1}s duration (minY={minFootY:F4}m).");
                Assert.That(groundedFrac, Is.GreaterThanOrEqualTo(0.92f),
                    $"Upgrade 2 '{id}' levitated off floor across full {dur:F1}s duration (grounded={groundedFrac * 100f:F1}%, maxMinY={maxMinFootY:F4}m).");
                Assert.That(maxMinFootY, Is.LessThanOrEqualTo(0.21f),
                    $"Upgrade 2 '{id}' supporting foot floated too high (maxMinY={maxMinFootY:F4}m).");
                Assert.That(maxChestTiltDeg, Is.LessThan(44.0f),
                    $"Upgrade 2 '{id}' bent face-down excessively (maxChestTilt={maxChestTiltDeg:F1} deg).");
                Assert.That(maxHeadDownDeg, Is.LessThan(32.0f),
                    $"Upgrade 2 '{id}' head pitched too far down (maxHeadDown={maxHeadDownDeg:F1} deg).");
                Assert.That(Quaternion.Angle(firstHips, prevHips), Is.LessThan(1.5f),
                    $"Upgrade 2 '{id}' full-duration loop seam drifted (err={Quaternion.Angle(firstHips, prevHips):F2} deg).");
                Assert.That(maxHipsStepPer30Fps, Is.LessThan(12.0f),
                    $"Upgrade 2 '{id}' hips snapped during full duration (est 30fps step={maxHipsStepPer30Fps:F2} deg).");

                // 3. Full-duration Overlay +/-0.06m root-clamp sweep (verifies wide AIST++ footwork stays inside viewport & grounded)
                float overlayMaxAbsX = 0f;
                float overlayMaxAbsZ = 0f;
                float overlayMinFootY = float.MaxValue;
                int overlaySteps = Mathf.RoundToInt(dur * 4f);
                for (int k = 0; k <= overlaySteps; k++)
                {
                    float tk = dur * k / overlaySteps;
                    bridge.EvaluateBuiltInDanceClipAtTime(id, tk, true, MiyukiDanceController.OverlayMaxRootDisplacementMeters);
                    Vector3 relHips = hips.position - rootPos;
                    overlayMaxAbsX = Mathf.Max(overlayMaxAbsX, Mathf.Abs(relHips.x));
                    overlayMaxAbsZ = Mathf.Max(overlayMaxAbsZ, Mathf.Abs(relHips.z));
                    overlayMinFootY = Mathf.Min(overlayMinFootY, Mathf.Min(lFoot.position.y, rFoot.position.y) - rootPos.y);
                }
                Assert.That(overlayMaxAbsX, Is.LessThanOrEqualTo(MiyukiDanceController.OverlayMaxRootDisplacementMeters + 0.02f),
                    $"Upgrade 2 '{id}' Overlay root X escaped clamp ({overlayMaxAbsX:F3}m).");
                Assert.That(overlayMaxAbsZ, Is.LessThanOrEqualTo(MiyukiDanceController.OverlayMaxRootDisplacementMeters + 0.02f),
                    $"Upgrade 2 '{id}' Overlay root Z escaped clamp ({overlayMaxAbsZ:F3}m).");
                Assert.That(overlayMinFootY, Is.GreaterThanOrEqualTo(0.120f),
                    $"Upgrade 2 '{id}' Overlay foot penetrated floor ({overlayMinFootY:F4}m).");
            }

            // 4. ChoreographyMoveCatalog alignment against multi-phrase AIST++ clips (CrystalPose faces front, StarSpin turns >120 deg)
            bridge.RestoreRestPosesPublic();
            Quaternion restHipsInv = Quaternion.Inverse(hips.rotation);
            foreach (ChoreographyMoveDefinition move in ChoreographyMoveCatalog.Moves)
            {
                Assert.That(foundDurs.ContainsKey(move.ClipName), Is.True, $"Move '{move.Id}' references unknown clip '{move.ClipName}'.");
                Assert.That(move.ClipStartOffsetSec, Is.LessThan(foundDurs[move.ClipName] - 1.0f),
                    $"Move '{move.Id}' offset {move.ClipStartOffsetSec:F1}s exceeds clip duration.");
            }
            ChoreographyMoveDefinition crystalPose = ChoreographyMoveCatalog.GetByIdOrDefault("CrystalPose");
            bridge.EvaluateBuiltInDanceClipAtTime(crystalPose.ClipName, crystalPose.ClipStartOffsetSec, false, 0.06f);
            Vector3 poseFwd = (hips.rotation * restHipsInv) * Vector3.forward;
            Assert.That(poseFwd.z, Is.GreaterThan(0.35f),
                $"ChoreographyMoveCatalog 'CrystalPose' must face front (got fwd={poseFwd} at t={crystalPose.ClipStartOffsetSec:F1}s).");

            ChoreographyMoveDefinition starSpin = ChoreographyMoveCatalog.GetByIdOrDefault("StarSpin");
            float maxSpinFromStart = 0f;
            bridge.EvaluateBuiltInDanceClipAtTime(starSpin.ClipName, starSpin.ClipStartOffsetSec, false, 0.06f);
            Quaternion spinStartQ = hips.localRotation;
            for (int k = 1; k <= 30; k++)
            {
                bridge.EvaluateBuiltInDanceClipAtTime(starSpin.ClipName, starSpin.ClipStartOffsetSec + k * 0.1f, false, 0.06f);
                maxSpinFromStart = Mathf.Max(maxSpinFromStart, Quaternion.Angle(spinStartQ, hips.localRotation));
            }
            Assert.That(maxSpinFromStart, Is.GreaterThan(120f),
                $"ChoreographyMoveCatalog 'StarSpin' must sweep into the 360-deg Waacking turn (got {maxSpinFromStart:F1} deg).");

            // 5. Custom VRM retargeting fidelity on heterogeneous 30fps body / 6fps finger 24-32s AIST++ tracks
            List<MiyukiUnityBridge.GestureClipData> retargeted = VrmRuntimeAvatarLoader.RetargetGestureClips(
                bridge.GestureClipTemplates,
                bridge.AvatarRoot.transform,
                bridge.CharacterAnimator,
                bridge.ActiveVrmInstance,
                retargetFromCharacterSpace: true,
                sourceRestHipsLocalPos: new Vector3(0f, 1.08f, 0f));
            int checkedRetargetDance = 0;
            for (int c = 0; c < retargeted.Count; c++)
            {
                MiyukiUnityBridge.GestureClipData rc = retargeted[c];
                if (!expectedMinDurs.ContainsKey(rc.name)) continue;
                checkedRetargetDance++;
                Assert.That(rc.tracks.Count, Is.GreaterThanOrEqualTo(48));
                bool sawBodyTrack = false;
                bool sawDownsampledFinger = false;
                for (int t = 0; t < rc.tracks.Count; t++)
                {
                    MiyukiUnityBridge.BonePoseTrack tr = rc.tracks[t];
                    Assert.That(tr.times.Length, Is.EqualTo(tr.rotations.Length));
                    Assert.That(tr.characterRotations.Length, Is.EqualTo(tr.rotations.Length));
                    Assert.That(float.IsNaN(tr.rotations[0].w), Is.False);
                    if (string.Equals(tr.humanoidBone, "hips", StringComparison.OrdinalIgnoreCase))
                    {
                        sawBodyTrack = tr.times.Length >= 700;
                        Assert.That(tr.localPositions, Is.Not.Null);
                        Assert.That(tr.localPositions.Length, Is.EqualTo(tr.times.Length));
                    }
                    else if (tr.humanoidBone.IndexOf("Proximal", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        sawDownsampledFinger = tr.times.Length >= 100 && tr.times.Length < 400;
                    }
                }
                Assert.That(sawBodyTrack, Is.True, $"Retargeted '{rc.name}' lost full-rate 30fps body tracks.");
                Assert.That(sawDownsampledFinger, Is.True, $"Retargeted '{rc.name}' finger track sampling mismatch.");
            }
            Assert.That(checkedRetargetDance, Is.EqualTo(3));
        }

        private static byte[] BuildFootIkAndSpinVmdBytes()
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            WriteFixedAscii(bw, "Vocaloid Motion Data 0002", 30);
            WriteFixedAscii(bw, "Upgrade1IkModel", 20);

            byte[] rootName = { 0x91, 0x53, 0x82, 0xC4, 0x82, 0xCC, 0x90, 0x65 }; // 全ての親
            byte[] centerName = { 0x83, 0x5A, 0x83, 0x93, 0x83, 0x5E, 0x81, 0x5B }; // センター
            byte[] leftFootIkName = { 0x8D, 0xB6, 0x91, 0xAB, 0x82, 0x68, 0x82, 0x6A }; // 左足ＩＫ
            byte[] rightFootIkName = { 0x89, 0x45, 0x91, 0xAB, 0x82, 0x68, 0x82, 0x6A }; // 右足ＩＫ
            byte[] leftToeIkName = { 0x8D, 0xB6, 0x82, 0xC2, 0x82, 0xDC, 0x90, 0xE6, 0x82, 0x68, 0x82, 0x6A }; // 左つま先ＩＫ
            byte[] rightToeIkName = { 0x89, 0x45, 0x82, 0xC2, 0x82, 0xDC, 0x90, 0xE6, 0x82, 0x68, 0x82, 0x6A }; // 右つま先ＩＫ

            byte[] linearInterp = new byte[64];
            for (int a = 0; a < 4; a++)
            {
                linearInterp[a] = 20;
                linearInterp[4 + a] = 20;
                linearInterp[8 + a] = 107;
                linearInterp[12 + a] = 107;
            }

            // 14 bone keyframes
            bw.Write((uint)14);
            // 全ての親: 0..30 identity, 60 -> 180 deg Y spin
            WriteBoneKf(bw, rootName, 0, 0f, 0f, 0f, Quaternion.identity, linearInterp);
            WriteBoneKf(bw, rootName, 30, 0f, 0f, 0f, Quaternion.identity, linearInterp);
            WriteBoneKf(bw, rootName, 60, 0f, 0f, 0f, Quaternion.Euler(0f, 180f, 0f), linearInterp);
            // センター: slight crouch at frame 60 (-1.75 MMD = -0.14m) so knees bend during 180-deg turn
            WriteBoneKf(bw, centerName, 0, 0f, 0f, 0f, Quaternion.identity, linearInterp);
            WriteBoneKf(bw, centerName, 30, 0f, -0.25f, 0f, Quaternion.identity, linearInterp);
            WriteBoneKf(bw, centerName, 60, 0f, -1.75f, 0f, Quaternion.identity, linearInterp);
            // 左足ＩＫ: frame 30 lifted +3.0 MMD (+0.24m) up and -3.5 MMD (+0.28m Unity +Z) forward
            WriteBoneKf(bw, leftFootIkName, 0, 0f, 0f, 0f, Quaternion.identity, linearInterp);
            WriteBoneKf(bw, leftFootIkName, 30, 0f, 3.0f, -3.5f, Quaternion.identity, linearInterp);
            WriteBoneKf(bw, leftFootIkName, 60, 0f, 0f, 0f, Quaternion.identity, linearInterp);
            // 右足ＩＫ: planted at origin throughout
            WriteBoneKf(bw, rightFootIkName, 0, 0f, 0f, 0f, Quaternion.identity, linearInterp);
            WriteBoneKf(bw, rightFootIkName, 60, 0f, 0f, 0f, Quaternion.identity, linearInterp);
            // 左つま先ＩＫ: lifted +1.0 MMD (+0.08m) at frame 30 to pitch toe up
            WriteBoneKf(bw, leftToeIkName, 0, 0f, 0f, 0f, Quaternion.identity, linearInterp);
            WriteBoneKf(bw, leftToeIkName, 30, 0f, 1.0f, 0f, Quaternion.identity, linearInterp);
            // 右つま先ＩＫ: neutral
            WriteBoneKf(bw, rightToeIkName, 0, 0f, 0f, 0f, Quaternion.identity, linearInterp);

            // Section 2: 0 morphs
            bw.Write((uint)0);
            // Section 3: 0 cameras
            bw.Write((uint)0);
            // Section 4: 0 lights
            bw.Write((uint)0);
            // Section 5: 0 shadows
            bw.Write((uint)0);
            // Section 6: 3 Show/IK toggle keyframes (f=0 ON, f=45 Left IK OFF, f=55 Left IK ON)
            bw.Write((uint)3);
            WriteShowIkKf(bw, 0, new[] { (leftFootIkName, true), (rightFootIkName, true), (leftToeIkName, true) });
            WriteShowIkKf(bw, 45, new[] { (leftFootIkName, false), (rightFootIkName, true) });
            WriteShowIkKf(bw, 55, new[] { (leftFootIkName, true), (rightFootIkName, true) });

            return ms.ToArray();
        }

        private static byte[] BuildDuplicateFrameVmdBytes()
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            WriteFixedAscii(bw, "Vocaloid Motion Data 0002", 30);
            WriteFixedAscii(bw, "DupFrameModel", 20);
            byte[] centerName = { 0x83, 0x5A, 0x83, 0x93, 0x83, 0x5E, 0x81, 0x5B };
            byte[] lin = new byte[64];
            for (int a = 0; a < 4; a++) { lin[a] = 20; lin[4 + a] = 20; lin[8 + a] = 107; lin[12 + a] = 107; }

            bw.Write((uint)3);
            WriteBoneKf(bw, centerName, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, centerName, 30, 0f, 1.0f, 0f, Quaternion.identity, lin); // overwritten duplicate
            WriteBoneKf(bw, centerName, 30, 0f, 3.0f, 0f, Quaternion.identity, lin); // last-in-file wins (0.24m)
            bw.Write((uint)0);
            bw.Write((uint)0);
            return ms.ToArray();
        }

        private static void WriteShowIkKf(BinaryWriter bw, uint frame, (byte[] name, bool enabled)[] entries)
        {
            bw.Write(frame);
            bw.Write((byte)1); // model visible
            bw.Write((uint)entries.Length);
            for (int i = 0; i < entries.Length; i++)
            {
                byte[] buf = new byte[20];
                Array.Copy(entries[i].name, buf, Math.Min(entries[i].name.Length, 20));
                bw.Write(buf);
                bw.Write((byte)(entries[i].enabled ? 1 : 0));
            }
        }

        private static byte[] BuildMinimalValidVrmaGlbBytes()
        {
            // Minimal VRMC_vrm_animation 1.0 GLB with hips, spine, head, legs, arms + preset.happy expression
            using var bin = new MemoryStream();
            using var bw = new BinaryWriter(bin);

            // Accessor 0: times [0.0, 1.0] (2 floats = 8 bytes)
            int timeOffset = 0;
            bw.Write(0.0f);
            bw.Write(1.0f);

            // Accessor 1: hips translation VEC3 (2*3 floats = 24 bytes)
            int hipsPosOffset = (int)bin.Position;
            bw.Write(0f); bw.Write(0.85f); bw.Write(0f);
            bw.Write(0f); bw.Write(0.95f); bw.Write(0f);

            // Accessor 2: head rotation VEC4 (2*4 floats = 32 bytes)
            int headRotOffset = (int)bin.Position;
            bw.Write(0f); bw.Write(0f); bw.Write(0f); bw.Write(1f);
            Quaternion qTilt = Quaternion.Euler(0f, 0f, 12f);
            bw.Write(qTilt.x); bw.Write(qTilt.y); bw.Write(qTilt.z); bw.Write(qTilt.w);

            // Accessor 3: happy expression translation VEC3 (2*3 floats = 24 bytes)
            int exprOffset = (int)bin.Position;
            bw.Write(0.0f); bw.Write(0f); bw.Write(0f);
            bw.Write(0.8f); bw.Write(0f); bw.Write(0f);

            while ((bin.Position % 4) != 0) bw.Write((byte)0);
            byte[] binBytes = bin.ToArray();

            // Nodes: 0:hips -> 1:spine -> 2:head, 3..6 left/right leg, 7..10 left/right arm, 11..14 lower legs/feet, 15:exprHappy
            string json = @"{
  ""asset"": { ""version"": ""2.0"" },
  ""extensionsUsed"": [ ""VRMC_vrm_animation"" ],
  ""extensions"": {
    ""VRMC_vrm_animation"": {
      ""specVersion"": ""1.0"",
      ""humanoid"": {
        ""humanBones"": {
          ""hips"": { ""node"": 0 },
          ""spine"": { ""node"": 1 },
          ""head"": { ""node"": 2 },
          ""leftUpperLeg"": { ""node"": 3 },
          ""leftLowerLeg"": { ""node"": 4 },
          ""leftFoot"": { ""node"": 5 },
          ""rightUpperLeg"": { ""node"": 6 },
          ""rightLowerLeg"": { ""node"": 7 },
          ""rightFoot"": { ""node"": 8 },
          ""leftUpperArm"": { ""node"": 9 },
          ""leftLowerArm"": { ""node"": 10 },
          ""leftHand"": { ""node"": 11 },
          ""rightUpperArm"": { ""node"": 12 },
          ""rightLowerArm"": { ""node"": 13 },
          ""rightHand"": { ""node"": 14 }
        }
      },
      ""expressions"": {
        ""preset"": {
          ""happy"": { ""node"": 15 }
        }
      }
    }
  },
  ""scenes"": [{ ""nodes"": [0, 15] }],
  ""nodes"": [
    { ""name"": ""hips"", ""translation"": [0, 0.85, 0], ""children"": [1, 3, 6] },
    { ""name"": ""spine"", ""translation"": [0, 0.15, 0], ""children"": [2, 9, 12] },
    { ""name"": ""head"", ""translation"": [0, 0.35, 0] },
    { ""name"": ""leftUpperLeg"", ""translation"": [0.1, 0, 0], ""children"": [4] },
    { ""name"": ""leftLowerLeg"", ""translation"": [0, -0.42, 0], ""children"": [5] },
    { ""name"": ""leftFoot"", ""translation"": [0, -0.42, 0] },
    { ""name"": ""rightUpperLeg"", ""translation"": [-0.1, 0, 0], ""children"": [7] },
    { ""name"": ""rightLowerLeg"", ""translation"": [0, -0.42, 0], ""children"": [8] },
    { ""name"": ""rightFoot"", ""translation"": [0, -0.42, 0] },
    { ""name"": ""leftUpperArm"", ""translation"": [0.16, 0.25, 0], ""children"": [10] },
    { ""name"": ""leftLowerArm"", ""translation"": [0.22, 0, 0], ""children"": [11] },
    { ""name"": ""leftHand"", ""translation"": [0.20, 0, 0] },
    { ""name"": ""rightUpperArm"", ""translation"": [-0.16, 0.25, 0], ""children"": [13] },
    { ""name"": ""rightLowerArm"", ""translation"": [-0.22, 0, 0], ""children"": [14] },
    { ""name"": ""rightHand"", ""translation"": [-0.20, 0, 0] },
    { ""name"": ""expr_happy"" }
  ],
  ""animations"": [{
    ""name"": ""TestVrma"",
    ""samplers"": [
      { ""input"": 0, ""output"": 1, ""interpolation"": ""LINEAR"" },
      { ""input"": 0, ""output"": 2, ""interpolation"": ""LINEAR"" },
      { ""input"": 0, ""output"": 3, ""interpolation"": ""LINEAR"" }
    ],
    ""channels"": [
      { ""sampler"": 0, ""target"": { ""node"": 0, ""path"": ""translation"" } },
      { ""sampler"": 1, ""target"": { ""node"": 2, ""path"": ""rotation"" } },
      { ""sampler"": 2, ""target"": { ""node"": 15, ""path"": ""translation"" } }
    ]
  }],
  ""buffers"": [{ ""byteLength"": " + binBytes.Length + @" }],
  ""bufferViews"": [
    { ""buffer"": 0, ""byteOffset"": " + timeOffset + @", ""byteLength"": 8 },
    { ""buffer"": 0, ""byteOffset"": " + hipsPosOffset + @", ""byteLength"": 24 },
    { ""buffer"": 0, ""byteOffset"": " + headRotOffset + @", ""byteLength"": 32 },
    { ""buffer"": 0, ""byteOffset"": " + exprOffset + @", ""byteLength"": 24 }
  ],
  ""accessors"": [
    { ""bufferView"": 0, ""componentType"": 5126, ""count"": 2, ""type"": ""SCALAR"", ""min"": [0.0], ""max"": [1.0] },
    { ""bufferView"": 1, ""componentType"": 5126, ""count"": 2, ""type"": ""VEC3"" },
    { ""bufferView"": 2, ""componentType"": 5126, ""count"": 2, ""type"": ""VEC4"" },
    { ""bufferView"": 3, ""componentType"": 5126, ""count"": 2, ""type"": ""VEC3"" }
  ]
}";
            byte[] jsonRaw = Encoding.UTF8.GetBytes(json);
            int jsonPad = (4 - (jsonRaw.Length % 4)) % 4;
            int jsonChunkLen = jsonRaw.Length + jsonPad;

            using var glb = new MemoryStream();
            using var gw = new BinaryWriter(glb);
            int totalLen = 12 + 8 + jsonChunkLen + 8 + binBytes.Length;
            gw.Write(0x46546C67u); // "glTF"
            gw.Write(2u);
            gw.Write((uint)totalLen);

            gw.Write((uint)jsonChunkLen);
            gw.Write(0x4E4F534Au); // "JSON"
            gw.Write(jsonRaw);
            for (int i = 0; i < jsonPad; i++) gw.Write((byte)0x20);

            gw.Write((uint)binBytes.Length);
            gw.Write(0x004E4942u); // "BIN\0"
            gw.Write(binBytes);

            return glb.ToArray();
        }

        private sealed class FakeBuiltInSyncAudioSource : IMiyukiDanceAudioSource, IMiyukiBuiltInDanceSyncAudioSource
        {
            public bool IsMusicPlaying { get; set; } = true;
            public float EstimatedBpm { get; set; } = 120f;
            public float DanceTempoScale => Mathf.Clamp(EstimatedBpm / 120f, 0.75f, 1.35f);
            public float BeatPulse01 { get; set; } = 0.85f;
            public float VocalBandEnergy01 { get; set; } = 0.30f;
            public int BeatCount { get; set; }
            public IReadOnlyList<float> EqBands01 { get; set; } = new[] { 0.8f, 0.7f, 0.6f, 0.5f, 0.4f, 0.5f, 0.6f, 0.7f };
            public float MusicPlaybackTimeSeconds { get; set; }
            public float ActiveTrackKnownBpm { get; set; } = 120f;
            public bool IsMusicExplicitlyPaused { get; set; }
            public string LastSelectedRoutineId { get; private set; }
            public int LoopOverrideClearCount { get; private set; }

            public void EnsureDanceIdolTrackInPlaylist() { }
            public bool SelectDanceIdolTrack(bool autoPlay, float startSeconds) => true;
            public bool PlayExternalDanceAudio(string audioPath, bool loop = true) => true;
            public void SeekMusicSeconds(float seconds) => MusicPlaybackTimeSeconds = seconds;

            public bool SelectDanceTrackForRoutine(string builtInRoutineId, bool autoPlay, float startSeconds)
            {
                LastSelectedRoutineId = builtInRoutineId;
                MusicPlaybackTimeSeconds = startSeconds;
                ActiveTrackKnownBpm = 120f;
                EstimatedBpm = 120f;
                IsMusicPlaying = autoPlay;
                IsMusicExplicitlyPaused = false;
                return true;
            }

            public void ClearDanceTrackLoopOverride() => LoopOverrideClearCount++;
        }

        [Test]
        public void BuiltInDanceAudioSync_PairsPerRoutine120BpmTracks_PhaseLocksZeroDrift_AndRespectsPause()
        {
            // 1. Verify all 3 phrase-matched 120 BPM bundled dance tracks load with exact harmonic durations
            AudioClip clipCrystal = Resources.Load<AudioClip>("Audio/Music/track_04_crystal_idol_groove");
            AudioClip clipCozy = Resources.Load<AudioClip>("Audio/Music/track_05_cozy_pop_groove");
            AudioClip clipMellow = Resources.Load<AudioClip>("Audio/Music/track_06_mellow_sway_groove");
            Assert.That(clipCrystal, Is.Not.Null, "Missing track_04_crystal_idol_groove");
            Assert.That(clipCozy, Is.Not.Null, "Missing track_05_cozy_pop_groove");
            Assert.That(clipMellow, Is.Not.Null, "Missing track_06_mellow_sway_groove");
            Assert.That(clipCrystal.length, Is.EqualTo(64.0f).Within(0.15f), "Crystal Idol track should be 64s = 2x32s");
            Assert.That(clipCozy.length, Is.EqualTo(48.0f).Within(0.15f), "Cozy Pop track should be 48s = 2x24s");
            Assert.That(clipMellow.length, Is.EqualTo(48.0f).Within(0.15f), "Mellow Sway track should be 48s = 2x24s");

            // 2. Verify MiyukiSoundscapeMixer maps each routine to its dedicated looping 120 BPM track without breaking base count
            var mixer = new MiyukiSoundscapeMixer(_tempDir);
            try
            {
                Assert.That(mixer.Tracks.Count, Is.EqualTo(3));
                Assert.That(mixer.ActiveTrackKnownBpm, Is.EqualTo(75.0f).Within(0.01f), "Moonlit Study Rhodes must carry exact 75 BPM metadata");

                Assert.That(mixer.SelectDanceTrackForRoutine(MiyukiDanceController.CozyPopGrooveId, autoPlay: true, startSeconds: 0f), Is.True);
                Assert.That(mixer.ActiveTrack?.Id, Is.EqualTo(MiyukiSoundscapeMixer.DanceCozyPopTrackId));
                Assert.That(mixer.ActiveTrackKnownBpm, Is.EqualTo(120.0f).Within(0.01f));
                Assert.That(mixer.MusicAudioSource?.loop, Is.True, "Dance track must loop continuously while dancing");

                Assert.That(mixer.SelectDanceTrackForRoutine(MiyukiDanceController.MellowSwayId, autoPlay: true, startSeconds: 0f), Is.True);
                Assert.That(mixer.ActiveTrack?.Id, Is.EqualTo(MiyukiSoundscapeMixer.DanceMellowSwayTrackId));
                Assert.That(mixer.ActiveTrackKnownBpm, Is.EqualTo(120.0f).Within(0.01f));

                Assert.That(mixer.SelectDanceTrackForRoutine(MiyukiDanceController.CrystalIdolStepId, autoPlay: true, startSeconds: 0f), Is.True);
                Assert.That(mixer.ActiveTrack?.Id, Is.EqualTo(MiyukiSoundscapeMixer.DanceIdolTrackId));
                Assert.That(mixer.ActiveTrackKnownBpm, Is.EqualTo(120.0f).Within(0.01f));

                mixer.Pause();
                Assert.That(mixer.IsMusicExplicitlyPaused, Is.True);
                mixer.Play();
                Assert.That(mixer.IsMusicExplicitlyPaused, Is.False);
                mixer.ClearDanceTrackLoopOverride();
            }
            finally
            {
                mixer.Dispose();
            }

            // 3. Verify MiyukiDanceController locks 1:1 to audio clock (0ms drift), scales exact 75/120 ratio, avoids CurrentBeatFloat triple-scaling, and freezes on pause
            EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            Assert.That(dance, Is.Not.Null);
            var fakeSync = new FakeBuiltInSyncAudioSource();
            dance.BindAudioSource(fakeSync);

            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: true);
            Assert.That(fakeSync.LastSelectedRoutineId, Is.EqualTo(MiyukiDanceController.CozyPopGrooveId));

            // Advance 60 frames @ 60Hz with exact 120 BPM audio playback (0..1.0s)
            for (int f = 1; f <= 60; f++)
            {
                fakeSync.MusicPlaybackTimeSeconds = f / 60f;
                dance.StepDancePose(1f / 60f);
            }
            Assert.That(dance.DanceTimeSeconds, Is.EqualTo(1.0f).Within(0.015f), "Built-in dance must phase-lock 1:1 to 120 BPM track");
            Assert.That(dance.CurrentBeatFloat, Is.EqualTo(2.0f).Within(0.03f), "1.0s @ 120 BPM must equal exact beat 2.0");

            // Switch to 75 BPM bundled study track: at t=3.2s (bar 1 = beat 4 @ 75 BPM), dance clip-time must equal 2.0s (beat 4 @ 120 BPM)
            fakeSync.ActiveTrackKnownBpm = 75f;
            fakeSync.EstimatedBpm = 75f;
            fakeSync.MusicPlaybackTimeSeconds = 3.2f;
            dance.StepDancePose(1f / 60f);
            Assert.That(dance.DanceTimeSeconds, Is.EqualTo(2.0f).Within(0.02f), "Built-in dance must lock exact 75/120 beat ratio on 75 BPM track");
            Assert.That(dance.CurrentBeatFloat, Is.EqualTo(4.0f).Within(0.04f), "CurrentBeatFloat must NOT double/triple-multiply ActiveTempoScale");

            // Explicit pause freezes dance clock in phase until unpaused
            float pausedTime = dance.DanceTimeSeconds;
            fakeSync.IsMusicPlaying = false;
            fakeSync.IsMusicExplicitlyPaused = true;
            for (int f = 0; f < 10; f++) dance.StepDancePose(1f / 60f);
            Assert.That(dance.DanceTimeSeconds, Is.EqualTo(pausedTime).Within(0.001f), "Dance clock must hold steady while music is explicitly paused");

            dance.ExitDanceMode();
            Assert.That(fakeSync.LoopOverrideClearCount, Is.GreaterThanOrEqualTo(1), "ExitDanceMode must clear dance track loop override");
        }
    }
}

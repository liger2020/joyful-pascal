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
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopRelease30CPart1Tests
    {
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private string _tempDir;

        private sealed class FakeLivePoseProvider : ILivePoseOverrideProvider
        {
            public bool IsLivePoseOverrideActive { get; set; }
            public LivePoseFrame NextFrame = new LivePoseFrame();

            public bool TrySampleLivePose(out LivePoseFrame frame)
            {
                frame = NextFrame;
                return IsLivePoseOverrideActive && frame != null;
            }
        }

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiR30CTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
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

        [Test]
        public void NightBalcony_BackdropEnvironmentAndFormationBounds_PreserveThreePresetToggle()
        {
            Assert.That(MiyukiBackdropController.ParsePreset("Night Balcony"), Is.EqualTo(StudioBackdropPreset.NightBalcony));
            Assert.That(MiyukiBackdropController.ParsePreset("night_balcony"), Is.EqualTo(StudioBackdropPreset.NightBalcony));
            Assert.That(MiyukiBackdropController.NormalizePresetName("night_balcony"), Is.EqualTo("Night Balcony"));
            Assert.That(MiyukiBridgeSharedHelpers.IsEnvironmentDirectorBackdrop("Night Balcony"), Is.True);
            Assert.That(MiyukiBridgeSharedHelpers.ValidBackdropPresets.Count, Is.EqualTo(3));

            var hostGo = Track(new GameObject("BackdropHost"));
            var ctrl = hostGo.AddComponent<MiyukiBackdropController>();
            ctrl.SetPreset("Night Balcony");
            Assert.That(ctrl.ActivePreset, Is.EqualTo(StudioBackdropPreset.NightBalcony));
            Assert.That(ctrl.ActivePresetId, Is.EqualTo("Night Balcony"));

            Transform balconyRoot = hostGo.transform.Find("NightBalconyRoot");
            Assert.That(balconyRoot, Is.Not.Null);
            Assert.That(balconyRoot.gameObject.activeSelf, Is.True);
            Assert.That(balconyRoot.GetComponentsInChildren<Light>(true).Length, Is.GreaterThanOrEqualTo(1));

            // 3-preset TogglePreset contract must stay strictly Cozy Study Desk -> Anime Room -> Studio Stage -> Cozy Study Desk
            ctrl.SetPreset("Cozy Study Desk");
            Assert.That(balconyRoot.gameObject.activeSelf, Is.False);
            ctrl.TogglePreset();
            Assert.That(ctrl.ActivePreset, Is.EqualTo(StudioBackdropPreset.AnimeRoom));
            ctrl.TogglePreset();
            Assert.That(ctrl.ActivePreset, Is.EqualTo(StudioBackdropPreset.StudioStage));
            ctrl.TogglePreset();
            Assert.That(ctrl.ActivePreset, Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));

            ctrl.SetDanceStage(true, DanceStageMode.NightBalcony);
            Assert.That(balconyRoot.gameObject.activeSelf, Is.True);
            ctrl.SetDanceStage(false, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(balconyRoot.gameObject.activeSelf, Is.False);

            GroupStageBounds bounds = GroupFormationLibrary.GetStageBounds(GroupStageBoundsPreset.NightBalcony);
            Assert.That(bounds.MinZ, Is.GreaterThanOrEqualTo(-1.8f));
            Assert.That(bounds.MaxZ, Is.GreaterThan(bounds.MinZ));
            Assert.That(bounds.MaxX, Is.GreaterThan(bounds.MinX));

            var envGo = Track(new GameObject("EnvDirHost"));
            var env = envGo.AddComponent<MiyukiEnvironmentDirector>();
            env.ConfigureReferences(null, ctrl, null, null, null, null, null, null, null);
            env.SetWeatherPreset("Light Rain", immediate: true);
            Assert.That(env.CurrentWeatherPreset, Is.EqualTo(WeatherPreset.LightRain));
            ParticleSystem rainPs = env.GetEmitter(WeatherPreset.LightRain);
            Assert.That(rainPs, Is.Not.Null);

            // Entering CrystalHoloStage while ActivePreset == NightBalcony must hide weather emitters
            ctrl.SetPreset("Night Balcony");
            env.ApplyImmediate();
            Assert.That(rainPs.gameObject.activeSelf, Is.True);

            ctrl.SetDanceStage(true, DanceStageMode.CrystalHoloStage);
            env.ApplyImmediate();
            Assert.That(rainPs.gameObject.activeSelf, Is.False);

            ctrl.SetDanceStage(true, DanceStageMode.NightBalcony);
            env.ApplyImmediate();
            Assert.That(rainPs.gameObject.activeSelf, Is.True);

            env.ExternalLightingOverrideActive = true;
            Assert.That(env.ExternalLightingOverrideActive, Is.True);
            env.ExternalLightingOverrideActive = false;
        }

        [Test]
        public void CameraDirector_ExternalCameraOverride_AppliesPoseFovAndRestoresDepthOfField()
        {
            var camGo = Track(new GameObject("CameraDirTestCam"));
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 35f;

            var volGo = Track(new GameObject("TestVolume"));
            var vol = volGo.AddComponent<Volume>();
            var profile = Track(ScriptableObject.CreateInstance<VolumeProfile>());
            var dof = profile.Add<DepthOfField>(overrides: true);
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(4.5f);
            dof.gaussianEnd.Override(12.0f);
            dof.gaussianMaxRadius.Override(0.85f);
            vol.sharedProfile = profile;

            var dirGo = Track(new GameObject("CamDirector"));
            var camDir = dirGo.AddComponent<MiyukiCameraDirector>();
            camDir.ConfigureReferences(cam, vol);

            Vector3 extPos = new Vector3(0.4f, 1.35f, 1.8f);
            Vector3 extTarget = new Vector3(0.0f, 1.18f, 0.0f);
            camDir.SetExternalCameraOverride(extPos, extTarget, 28f, rollDeg: 12f, immediate: true, dofStart: 1.2f, dofEnd: 3.6f, dofMaxRadius: 1.4f);

            Assert.That(camDir.HasExternalCameraOverride, Is.True);
            Assert.That(Vector3.Distance(camGo.transform.position, extPos), Is.LessThan(0.01f));
            Assert.That(cam.fieldOfView, Is.EqualTo(28f).Within(0.01f));
            Assert.That(dof.gaussianStart.value, Is.EqualTo(1.2f).Within(0.01f));
            Assert.That(dof.gaussianEnd.value, Is.EqualTo(3.6f).Within(0.01f));
            Assert.That(dof.gaussianMaxRadius.value, Is.EqualTo(1.4f).Within(0.01f));

            camDir.Step(0.016f);
            Assert.That(Vector3.Distance(camGo.transform.position, extPos), Is.LessThan(0.01f));

            camDir.ClearExternalCameraOverride();
            Assert.That(camDir.HasExternalCameraOverride, Is.False);
            Assert.That(dof.gaussianStart.value, Is.EqualTo(4.5f).Within(0.01f));
            Assert.That(dof.gaussianEnd.value, Is.EqualTo(12.0f).Within(0.01f));
            Assert.That(dof.gaussianMaxRadius.value, Is.EqualTo(0.85f).Within(0.01f));

            // Regression: roll-only override cleared while pos/target/fov match goal must still un-roll camera
            Vector3 curPos = camDir.GoalPosition;
            Vector3 curTgt = camDir.GoalTarget;
            float curFov = camDir.GoalFov;
            camDir.SetExternalCameraOverride(curPos, curTgt, curFov, rollDeg: 18f, immediate: true);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(camGo.transform.localEulerAngles.z, 0f)), Is.GreaterThan(10f));
            camDir.ClearExternalCameraOverride();
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(camGo.transform.localEulerAngles.z, 0f)), Is.LessThan(0.5f));
        }

        [Test]
        public void DanceController_EvaluateDanceFrameAtTime_UpdatesBeatClockDeterministically()
        {
            var danceGo = Track(new GameObject("DanceCtrlHost"));
            var dance = danceGo.AddComponent<MiyukiDanceController>();
            var dto = new ChoreographySequenceDto
            {
                id = "test_r30c_dance",
                title = "Test BPM",
                bpm = 120f,
                totalBeats = 8,
                slots = new List<ChoreographyBeatSlot>
                {
                    new ChoreographyBeatSlot { beatIndex = 0, moveId = "IdolWave", expression = "happy" }
                }
            };
            dance.PlayCustomChoreography(dto, autoPlayMusic: false);

            dance.EvaluateDanceFrameAtTime(1.5f);
            Assert.That(dance.EffectiveBpm, Is.EqualTo(120f).Within(0.1f));
            Assert.That(dance.TrackElapsedSeconds, Is.EqualTo(1.5f).Within(0.001f));
            Assert.That(dance.CurrentBeatFloat, Is.EqualTo(3.0f).Within(0.01f));
            Assert.That(dance.CurrentBeatIndex, Is.EqualTo(3));

            dance.EvaluateDanceFrameAtTime(0.5f);
            Assert.That(dance.TrackElapsedSeconds, Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(dance.CurrentBeatIndex, Is.EqualTo(1));
        }

        [Test]
        public void UnityBridge_PhotoModePoseFreezeLightingLivePoseAndCleanCapture_RestoreAllCameraMasks()
        {
            var mainCamGo = Track(new GameObject("MainWorldCam"));
            var mainCam = mainCamGo.AddComponent<Camera>();
            mainCam.cullingMask = -1;
            mainCam.backgroundColor = new Color(0.1f, 0.2f, 0.3f, 1f);
            mainCam.clearFlags = CameraClearFlags.SolidColor;
            mainCamGo.tag = "MainCamera";
            var urpMain = mainCamGo.AddComponent<UniversalAdditionalCameraData>();

            var uiCamGo = Track(new GameObject("MiyukiUiOverlayCamera"));
            var uiCam = uiCamGo.AddComponent<Camera>();
            var urpUi = uiCamGo.AddComponent<UniversalAdditionalCameraData>();
            urpUi.renderType = CameraRenderType.Overlay;
            uiCam.enabled = true;
            urpMain.cameraStack.Add(uiCam);

            var keyLightGo = Track(new GameObject("BridgeKeyLight"));
            var keyLight = keyLightGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.0f;

            var bridgeGo = Track(new GameObject("BridgeHost"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            typeof(MiyukiUnityBridge).GetField("mainCamera", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, mainCam);
            typeof(MiyukiUnityBridge).GetField("keyLight", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, keyLight);

            bridge.SetBackdropPreset("Night Balcony");
            Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Night Balcony"));

            bridge.SetPoseFrozen(true);
            Assert.That(bridge.IsPoseFrozen, Is.True);
            bridge.SetPoseFrozen(false);
            Assert.That(bridge.IsPoseFrozen, Is.False);

            bridge.SetPhotoLightingOverride(2.1f, 35f, 42f, 1.8f, new Color(1f, 0.7f, 0.4f), 0.9f);
            Assert.That(keyLight.intensity, Is.EqualTo(2.1f).Within(0.01f));
            bridge.ClearPhotoLightingOverride();

            var provider = new FakeLivePoseProvider
            {
                IsLivePoseOverrideActive = true,
                NextFrame = new LivePoseFrame
                {
                    HipsOffset = new Vector3(0f, 0.02f, 0f),
                    BlinkLeft = 0.25f,
                    Aa = 0.4f
                }
            };
            provider.NextFrame.BoneLocalRotations[HumanBodyBones.Head] = Quaternion.Euler(5f, -8f, 0f);
            bridge.SetLivePoseOverrideProvider(provider);
            Assert.That(provider.TrySampleLivePose(out LivePoseFrame sampled), Is.True);
            Assert.That(sampled.BoneLocalRotations[HumanBodyBones.Head].eulerAngles.y, Is.EqualTo(352f).Within(0.5f));
            bridge.SetLivePoseOverrideProvider(null);

            byte[] rgb = bridge.CaptureCleanRenderTextureRgb24(64, 36);
            Assert.That(rgb.Length, Is.EqualTo(64 * 36 * 3));
            Assert.That((mainCam.cullingMask & (1 << 5)) != 0, Is.True);
            Assert.That(uiCam.enabled, Is.True);

            byte[] png = bridge.CaptureCleanPngBytes(64, 36);
            Assert.That(png.Length, Is.GreaterThan(32));
            Assert.That(png[0], Is.EqualTo(0x89));
            Assert.That(png[1], Is.EqualTo(0x50));
            Assert.That((mainCam.cullingMask & (1 << 5)) != 0, Is.True);
            Assert.That(uiCam.enabled, Is.True);

            var groupGo = Track(new GameObject("GroupDanceHost"));
            var groupDir = groupGo.AddComponent<GroupDanceDirector>();
            groupDir.SetPoseFrozen(true);
            Assert.That(groupDir.IsPoseFrozen, Is.True);
            groupDir.SetPoseFrozen(false);
            Assert.That(groupDir.IsPoseFrozen, Is.False);
        }

        [Test]
        public void SoundscapeMixer_SetExternalPause_HoldsBeatClockAndPreventsTrackCompletion()
        {
            var ctx = new CompanionContext(clock: null, eventBus: new CompanionEventBus(), bridge: null);
            var mixer = new MiyukiSoundscapeMixer(Path.Combine(_tempDir, "music"));
            mixer.Initialize(ctx);

            try
            {
                AudioSource musicSource = mixer.MusicAudioSource;
                Assert.That(musicSource, Is.Not.Null);
                if (musicSource.clip == null)
                {
                    musicSource.clip = Track(AudioClip.Create("StubMusic", 44100, 1, 44100, false));
                }

                typeof(MiyukiSoundscapeMixer)
                    .GetField("_isPlaying", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.SetValue(mixer, true);
                musicSource.loop = false;

                mixer.SetExternalPause(true);
                Assert.That(mixer.IsExternallyPaused, Is.True);

                mixer.Tick(0.25f);
                Assert.That(mixer.IsPlaying, Is.True, "Tick must not mark externally paused track as naturally ended.");

                float[] spectrum = new float[64];
                spectrum[2] = 0.8f;
                float clockBefore = (float)typeof(MiyukiSoundscapeMixer)
                    .GetField("_beatClockSeconds", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(mixer);
                mixer.AnalyzeSpectrumFrame(spectrum, 44100, 0.1f);
                float clockAfter = (float)typeof(MiyukiSoundscapeMixer)
                    .GetField("_beatClockSeconds", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(mixer);
                Assert.That(clockAfter, Is.EqualTo(clockBefore).Within(1e-5f));

                mixer.SetExternalPause(false);
                Assert.That(mixer.IsExternallyPaused, Is.False);
            }
            finally
            {
                mixer.Dispose();
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class Phase56DesktopTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1764396000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 11, 29, 18, 30, 0);
            public float RealtimeSinceStartup { get; set; } = 1.0f;
        }

        private sealed class DummyVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "TestVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) => IsSpeaking = true;
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase56_" + Guid.NewGuid().ToString("N"));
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
        public void StudioDefaultResolution_Is1280x720_AndOverlayIs460x640()
        {
            Assert.That(DesktopWindowController.DefaultStudioWidth, Is.EqualTo(1280));
            Assert.That(DesktopWindowController.DefaultStudioHeight, Is.EqualTo(720));
            Assert.That(DesktopWindowController.BaseOverlayWidth, Is.EqualTo(460));
            Assert.That(DesktopWindowController.BaseOverlayHeight, Is.EqualTo(640));
        }

        [Test]
        public void FrostedGlassShader_AndUrpOpaqueTexture_AreConfigured()
        {
            Shader shader = Shader.Find("JoyfulPascal/FrostedGlassUI");
            Assert.That(shader, Is.Not.Null, "MiyukiFrostedGlassUI.shader must compile cleanly.");
            Assert.That(shader.isSupported, Is.True);

            var pcRp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            Assert.That(pcRp, Is.Not.Null);
            Assert.That(pcRp.supportsCameraOpaqueTexture, Is.True, "PC_RPAsset must enable _CameraOpaqueTexture for frosted glass.");
        }

        [Test]
        public void StudioHud_BuildsInside1280x720Bounds_PreservesOverlayBounds_AndHasNoFullscreenRaycastBlocker()
        {
            var camGo = new GameObject("TestCam56");
            var cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, clock: clock, eventBus: bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            var pomo = new PomodoroFocusController();
            var rem = new ReminderAndTodoController(repo);
            var mixer = new MiyukiSoundscapeMixer(_tempDir);
            var story = new MiyukiStoryController();
            ctx.RegisterService(pomo);
            ctx.RegisterService(rem);
            ctx.RegisterService(mixer);
            ctx.RegisterService(story);

            pomo.Initialize(ctx);
            rem.Initialize(ctx);
            mixer.Initialize(ctx);
            story.Initialize(ctx);

            var ui = new DesktopCompanionUi();
            try
            {
                ui.Initialize(ctx);
                DesktopUiView view = ui.View;
                Assert.That(view, Is.Not.Null);

                // Overlay mode check
                view.ApplyWindowLayout(DesktopWindowMode.Overlay);
                Assert.That(view.Scaler.referenceResolution, Is.EqualTo(new Vector2(460f, 640f)));
                Assert.That(view.HoverDockRoot.activeSelf, Is.True);
                Assert.That(view.StudioHudRoot.activeSelf, Is.False);
                Assert.That(view.SettingsDrawerRect.sizeDelta.x, Is.LessThanOrEqualTo(420f));
                Assert.That(view.SettingsDrawerRect.sizeDelta.y, Is.LessThanOrEqualTo(460f));

                // Studio 16:9 mode check
                view.ApplyWindowLayout(DesktopWindowMode.Studio);
                Assert.That(view.Scaler.referenceResolution, Is.EqualTo(new Vector2(1280f, 720f)));
                Assert.That(view.HoverDockRoot.activeSelf, Is.False);
                Assert.That(view.StudioHudRoot.activeSelf, Is.True);

                Assert.That(view.StudioPomodoroCard.activeInHierarchy, Is.True);
                Assert.That(view.StudioClockPill.activeInHierarchy, Is.True);
                Assert.That(view.StudioMiniMusicBar.activeInHierarchy, Is.True);
                Assert.That(view.StudioPillDock.activeInHierarchy, Is.True);
                Assert.That(view.StudioClockTimeText.text, Is.EqualTo("18:30"));

                // Non-overlapping Mini Music Bar vs Pill Dock at 1280x720
                float musicRight = 18f + view.StudioMiniMusicRect.sizeDelta.x;
                float dockLeft = 640f - view.StudioPillDockRect.sizeDelta.x * 0.5f;
                Assert.That(musicRight, Is.LessThan(dockLeft), "Mini music bar and center pill dock must not overlap at 1280x720.");

                // Modals open cleanly & mutually exclusively without fullscreen raycast blockers
                ui.OpenScheduleModal();
                Assert.That(view.ScheduleModalRoot.activeSelf, Is.True);
                Assert.That(view.EnvironmentModalRoot.activeSelf, Is.False);
                Assert.That(view.ScheduleDayButtons.Count, Is.EqualTo(42));
                string initialMonthTitle = view.ScheduleMonthTitleText.text;
                view.ScheduleNextMonthButton.onClick.Invoke();
                Assert.That(view.ScheduleMonthTitleText.text, Is.Not.EqualTo(initialMonthTitle));
                view.SchedulePrevMonthButton.onClick.Invoke();
                Assert.That(view.ScheduleMonthTitleText.text, Is.EqualTo(initialMonthTitle));

                // Inline Timer Settings steppers sync directly to PomodoroFocusController
                view.StudioPomoWorkPlusButton.onClick.Invoke();
                view.StudioPomoBreakPlusButton.onClick.Invoke();
                view.StudioPomoLoopPlusButton.onClick.Invoke();
                Assert.That(pomo.WorkMinutes, Is.EqualTo(26));
                Assert.That(pomo.ShortBreakMinutes, Is.EqualTo(6));
                Assert.That(pomo.CyclesBeforeLongBreak, Is.EqualTo(5));

                ui.OpenEnvironmentModal();
                Assert.That(view.ScheduleModalRoot.activeSelf, Is.False);
                Assert.That(view.EnvironmentModalRoot.activeSelf, Is.True);
                Assert.That(view.EnvWorkPeriodButtons.Count, Is.EqualTo(5));
                Assert.That(view.EnvWeatherButtons.Count, Is.EqualTo(6));
                Assert.That(view.EnvBackdropButtons.Count, Is.EqualTo(3));
                view.EnvWorkPeriodButtons["Sunset"].onClick.Invoke();
                Assert.That(view.EnvWorkPeriodButtons["Sunset"].GetComponent<Image>().color, Is.EqualTo(DesktopUiTheme.ButtonActiveBg));
                Assert.That(view.EnvWorkPeriodButtons["Auto"].GetComponent<Image>().color, Is.EqualTo(DesktopUiTheme.ButtonBg));

                ui.OpenPlaylistModal();
                Assert.That(view.EnvironmentModalRoot.activeSelf, Is.False);
                Assert.That(view.PlaylistModalRoot.activeSelf, Is.True);
                Assert.That(view.PlaylistTracksContent.childCount, Is.GreaterThanOrEqualTo(3));

                // Zen mode hides StudioContentRoot and reveals ZenRestoreButton
                ui.SetZenMode(true);
                Assert.That(ui.IsZenMode, Is.True);
                Assert.That(view.StudioContentRoot.activeSelf, Is.False);
                Assert.That(view.ZenRestoreButton.gameObject.activeSelf, Is.True);
                ui.SetZenMode(false);
                Assert.That(view.StudioContentRoot.activeSelf, Is.True);
                Assert.That(view.ZenRestoreButton.gameObject.activeSelf, Is.False);

                // Ensure zero fullscreen raycastable graphics
                foreach (Graphic g in view.CanvasRoot.GetComponentsInChildren<Graphic>(includeInactive: false))
                {
                    if (!g.raycastTarget) continue;
                    RectTransform rt = g.rectTransform;
                    bool isFullscreen = rt.anchorMin == Vector2.zero && rt.anchorMax == Vector2.one &&
                                        rt.offsetMin == Vector2.zero && rt.offsetMax == Vector2.zero;
                    Assert.That(isFullscreen, Is.False, $"Active raycastable graphic '{g.name}' must not be fullscreen.");
                }
            }
            finally
            {
                ui.Shutdown();
                story.Shutdown();
                mixer.Shutdown();
                rem.Shutdown();
                pomo.Shutdown();
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void SoundscapeMixer_CreatesTracksScansLocalWav_SupportsAmbientLayersAndDucksOnSpeech()
        {
            string wavPath = Path.Combine(_tempDir, "TestCozyTrack.wav");
            WriteTestStereoWav(wavPath, 22050, 2205);

            bool speaking = false;
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var ctx = new CompanionContext(clock, bus);

            using var mixer = new MiyukiSoundscapeMixer(_tempDir, () => speaking);
            mixer.Initialize(ctx);

            // 3 procedural + 1 local wav
            Assert.That(mixer.Tracks.Count, Is.EqualTo(4));
            AudioClip procClip = mixer.EnsureTrackClipLoaded("proc_lofi_rhodes");
            Assert.That(procClip, Is.Not.Null);
            Assert.That(procClip.channels, Is.EqualTo(2));

            AudioClip localClip = mixer.EnsureTrackClipLoaded("file:TestCozyTrack.wav");
            Assert.That(localClip, Is.Not.Null);
            Assert.That(localClip.samples, Is.EqualTo(2205));

            // Shuffle, loop, favorite
            Assert.That(mixer.ToggleFavorite("proc_lofi_rhodes"), Is.True);
            Assert.That(mixer.IsFavorite("proc_lofi_rhodes"), Is.True);
            mixer.SetShuffle(true);
            Assert.That(mixer.IsShuffleEnabled, Is.True);
            mixer.CycleLoopMode();
            Assert.That(mixer.LoopMode, Is.EqualTo(SoundscapeLoopMode.Single));

            // 4 ambient layers
            foreach (AmbientLayerKind layer in Enum.GetValues(typeof(AmbientLayerKind)))
            {
                mixer.SetAmbientLayerVolume(layer, 0.55f);
                Assert.That(mixer.GetAmbientLayerVolume(layer), Is.EqualTo(0.55f).Within(0.001f));
                AudioClip ambClip = mixer.EnsureAmbientClipLoaded(layer);
                Assert.That(ambClip, Is.Not.Null);
            }

            // TTS speech ducking
            mixer.SetMusicVolume(0.80f);
            speaking = true;
            for (int i = 0; i < 15; i++) mixer.Tick(0.05f);
            Assert.That(mixer.IsDucking, Is.True);
            Assert.That(mixer.CurrentDuckGain, Is.EqualTo(MiyukiSoundscapeMixer.DuckGainDuringSpeech).Within(0.02f));

            speaking = false;
            for (int i = 0; i < 30; i++) mixer.Tick(0.05f);
            Assert.That(mixer.IsDucking, Is.False);
            Assert.That(mixer.CurrentDuckGain, Is.EqualTo(1.0f).Within(0.02f));
        }

        [Test]
        public void StoryController_TriggersMilestonesAndTimeOfDay_AndHandsOffToChat()
        {
            var clock = new FakeClock { LocalNow = new DateTime(2026, 11, 29, 22, 15, 0) };
            var bus = new CompanionEventBus();
            var ctx = new CompanionContext(clock, bus);

            var voice = new DesktopVoiceManager(new DummyVoiceProvider());
            ctx.RegisterService(voice);
            voice.Initialize(ctx);

            var story = new MiyukiStoryController();
            ctx.RegisterService(story);
            story.Initialize(ctx);

            try
            {
                // Night time resolves late_night_asmr_rest
                Assert.That(story.PendingEpisodeId, Is.EqualTo("late_night_asmr_rest"));
                Assert.That(story.HasPendingIndicator, Is.True);

                // Focus milestone overrides pending story
                bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.ShortBreak, 300f, 1, false));
                Assert.That(story.PendingEpisodeId, Is.EqualTo("first_focus_milestone"));

                // Trigger floating indicator -> starts episode with bilingual EN/JP + choices
                Assert.That(story.TriggerFloatingIndicatorStory(), Is.True);
                Assert.That(story.IsStoryActive, Is.True);
                Assert.That(story.CurrentBeat.EnglishLine, Is.Not.Empty);
                Assert.That(story.CurrentBeat.JapaneseLine, Is.Not.Empty);
                Assert.That(story.CurrentBeat.Choices.Count, Is.InRange(2, 3));

                // Choice 1 leads to ASMR close-up beat -> turns on spatial ASMR mode
                Assert.That(story.SelectChoice(1), Is.True);
                Assert.That(story.CurrentBeat.IsAsmrWhisper, Is.True);
                Assert.That(voice.IsSpatialAsmrMode, Is.True);

                // Choice 1 on ASMR beat continues into live LLM chat
                StoryChatContinuationRequestedEvent? handoff = null;
                bus.Subscribe<StoryChatContinuationRequestedEvent>(e => handoff = e);
                Assert.That(story.SelectChoice(1), Is.True);
                Assert.That(handoff.HasValue, Is.True);
                Assert.That(handoff.Value.PromptText, Is.Not.Empty);
                Assert.That(story.IsStoryActive, Is.False);
            }
            finally
            {
                story.Shutdown();
                voice.Shutdown();
            }
        }

        [Test]
        public void SpatialAsmrVoiceMode_Sets3DSpatialBlend_BreathyProsody_AndEmitsToastEvent()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var ctx = new CompanionContext(clock, bus);

            var audioHost = new GameObject("TestVoiceSrc");
            var src = audioHost.AddComponent<AudioSource>();
            var voice = new DesktopVoiceManager(new DummyVoiceProvider(), audioSource: src);
            voice.Initialize(ctx);

            var events = new List<bool>();
            bus.Subscribe<AsmrSpatialModeChangedEvent>(e => events.Add(e.Enabled));

            try
            {
                voice.SetSpatialAsmrMode(true);
                Assert.That(voice.IsSpatialAsmrMode, Is.True);
                Assert.That(src.spatialBlend, Is.EqualTo(1.0f).Within(0.001f));
                Assert.That(events, Is.EqualTo(new[] { true }));

                float normalSpeed = VoiceProsodyMapper.ComputeKokoroSpeed(1.04f, "relaxed", true, asmrMode: false);
                float asmrSpeed = VoiceProsodyMapper.ComputeKokoroSpeed(1.04f, "relaxed", true, asmrMode: true);
                Assert.That(asmrSpeed, Is.LessThan(normalSpeed));

                var speakers = new[]
                {
                    new VoiceVoxSpeakerEntry("WhiteCUL", "u1", new[]
                    {
                        new VoiceVoxStyleEntry(23, "ノーマル"),
                        new VoiceVoxStyleEntry(25, "ささやき")
                    })
                };
                int styleId = VoiceProsodyMapper.ResolveVoiceVoxStyleId(speakers, "whitecul", "neutral", true, 0, asmrMode: true);
                Assert.That(styleId, Is.EqualTo(25));

                voice.SetSpatialAsmrMode(false);
                Assert.That(src.spatialBlend, Is.EqualTo(0.0f).Within(0.001f));
                Assert.That(events, Is.EqualTo(new[] { true, false }));
            }
            finally
            {
                voice.Shutdown();
                UnityEngine.Object.DestroyImmediate(audioHost);
            }
        }

        private static void WriteTestStereoWav(string path, int sampleRate, int frames)
        {
            int channels = 2;
            int dataBytes = frames * channels * 2;
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var bw = new BinaryWriter(fs, Encoding.ASCII);
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataBytes);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((short)1);
            bw.Write((short)channels);
            bw.Write(sampleRate);
            bw.Write(sampleRate * channels * 2);
            bw.Write((short)(channels * 2));
            bw.Write((short)16);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataBytes);
            for (int i = 0; i < frames * channels; i++)
            {
                bw.Write((short)(Mathf.Sin(i * 0.05f) * 3000f));
            }
        }
    }
}

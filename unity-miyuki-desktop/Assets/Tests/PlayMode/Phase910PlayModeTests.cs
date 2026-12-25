using System;
using System.Collections;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase910PlayModeTests
    {
        [UnityTest]
        public IEnumerator DesktopCompanion_AsmrBinauralFilterPreBreathVisemesAndFoley_WorkEndToEndInPlayMode()
        {
            SceneManager.LoadScene("DesktopCompanion", LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            Assert.That(AudioSettings.outputSampleRate, Is.EqualTo(44100),
                "Unity AudioMixer outputSampleRate should be configured to 44,100 Hz.");

            MiyukiUnityBridge bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            MiyukiActivityController activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null, "DesktopCompanion scene must contain MiyukiUnityBridge.");
            Assert.That(activity, Is.Not.Null, "DesktopCompanion scene must contain MiyukiActivityController.");

            var emitterGo = new GameObject("TestPlayModeVoiceEmitter");
            var voiceAudioSource = emitterGo.AddComponent<AudioSource>();
            var companion = new CompanionSettingsDto { ttsEnabled = true, speechRate = 1.0f };
            var desktop = new DesktopSettingsDto
            {
                neuralTtsEnabled = false,
                voiceLanguage = "en",
                autoManageVoiceEngines = false,
                ambientRainVolume = 0.4f
            };

            var voiceManager = new DesktopVoiceManager(
                voiceProvider: null,
                audioSource: voiceAudioSource,
                companionSettings: companion,
                desktopSettings: desktop);
            var mixer = new MiyukiSoundscapeMixer(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MiyukiPmAudio_" + Guid.NewGuid().ToString("N")));
            var context = new CompanionContext(clock: null, eventBus: new CompanionEventBus(), bridge: bridge);
            context.RegisterService(voiceManager);
            context.RegisterService(mixer);

            try
            {
                voiceManager.Initialize(context);
                mixer.Initialize(context);
                mixer.ApplySettings(desktop);

                // Activate Spatial ASMR mode on bridge/activity and immediately trigger curated ASMR whisper on same frame
                activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: true);
                bool spoken = voiceManager.SpeakCuratedLine("asmr_whisper_breath");
                Assert.That(spoken, Is.True);
                Assert.That(voiceManager.IsSpatialAsmrMode, Is.True, "Same-frame AsmrHeadRest should activate Spatial ASMR mode immediately.");
                Assert.That(voiceManager.BinauralFilter, Is.Not.Null, "MiyukiBinauralAsmrFilter must be attached to voice emitter.");
                Assert.That(voiceManager.BinauralFilter.FilterEnabled, Is.True);
                yield return null;

                mixer.Tick(0.02f);
                yield return null;

                Assert.That(mixer.IsAsmrMufflingActive, Is.True, "Spatial ASMR mode should muffle exterior rain/wind layers.");

                var muffleFilters = UnityEngine.Object.FindObjectsByType<MiyukiAmbientMuffleFilter>();
                Assert.That(muffleFilters.Length, Is.GreaterThanOrEqualTo(1));
                bool anyEnabled = false;
                for (int i = 0; i < muffleFilters.Length; i++)
                {
                    if (muffleFilters[i].MuffleEnabled) anyEnabled = true;
                }
                Assert.That(anyEnabled, Is.True, "Rain MiyukiAmbientMuffleFilter should be enabled during Spatial ASMR.");

                Assert.That(voiceManager.LastPlaybackUsedBundledClip, Is.True);
                Assert.That(voiceManager.LastPlaybackUsedSapiFallback, Is.False);
                Assert.That(voiceManager.ActiveAudioClip, Is.Not.Null);
                Assert.That(voiceManager.ActiveAudioClip.frequency, Is.EqualTo(44100));
                Assert.That(voiceManager.IsInPreUtteranceBreath, Is.True);

                // Step 60ms (still inside 180ms pre-utterance breath window -> 'ou' breath lip-parting)
                voiceManager.Tick(0.06f);
                yield return null;
                Assert.That(voiceManager.IsInPreUtteranceBreath, Is.True);
                Assert.That(voiceManager.PreUtteranceBreathRemaining, Is.InRange(0.08f, 0.16f));

                // Advance past 180ms pre-utterance breath window -> real phoneme audio & coupled jaw/cheek visemes
                voiceManager.Tick(0.16f);
                yield return null;
                yield return null;
                Assert.That(voiceManager.IsInPreUtteranceBreath, Is.False);

                // Drive strong 'aa' + 'ee' visemes on live bridge and verify coupled jaw + cheek smile micro-motion
                Transform jawBone = bridge.AvatarRoot != null
                    ? bridge.AvatarRoot.GetComponentInChildren<Animator>(true)?.GetBoneTransform(HumanBodyBones.Jaw)
                    : null;
                bridge.SetSpeaking(true);
                bridge.SetViseme(null, 0f);
                yield return null;
                Quaternion restJawRot = jawBone != null ? jawBone.localRotation : Quaternion.identity;

                bridge.SetViseme("aa", 0.95f);
                yield return null;
                yield return null;
                yield return null;
                Assert.That(bridge.CurrentCoupledJawOpenWeight, Is.GreaterThan(0.08f),
                    "Jaw bone coupling should track open vowel articulation.");
                if (jawBone != null)
                {
                    Assert.That(Quaternion.Angle(restJawRot, jawBone.localRotation), Is.GreaterThan(0.5f),
                        "Actual jaw bone Transform rotation must persist across LateUpdate frames.");
                }

                bridge.SetViseme("ee", 0.95f);
                yield return null;
                yield return null;
                yield return null;
                Assert.That(bridge.CurrentCoupledCheekSmileWeight, Is.GreaterThan(0.05f),
                    "Cheek smile coupling should accompany spread vowel articulation.");

                // Exercise all 5 foley categories and Dance idol track
                Assert.That(mixer.PlayFoley(FoleyCategory.SleeveRustle, 0.8f), Is.True);
                Assert.That(mixer.PlayFoley(FoleyCategory.TeacupClink, 0.8f), Is.True);
                Assert.That(mixer.PlayFoley(FoleyCategory.Keystroke, 0.6f), Is.True);
                Assert.That(mixer.PlayFoley(FoleyCategory.UiHoverTick, 0.4f), Is.True);
                Assert.That(mixer.PlayFoley(FoleyCategory.WardrobeShimmer, 0.7f), Is.True);

                mixer.EnsureDanceIdolTrackInPlaylist();
                AudioClip idolClip = mixer.EnsureTrackClipLoaded(MiyukiSoundscapeMixer.DanceIdolTrackId);
                Assert.That(idolClip, Is.Not.Null);
                Assert.That(idolClip.frequency, Is.EqualTo(44100));
                Assert.That(idolClip.length, Is.GreaterThanOrEqualTo(60f));
            }
            finally
            {
                voiceManager.Shutdown();
                mixer.Dispose();
                UnityEngine.Object.Destroy(emitterGo);
            }
        }

        [UnityTest]
        public IEnumerator DesktopCompanion_U8Arkit52LipSyncCoarticulation_RendersBilabialAndOpenVowelFrames()
        {
            SceneManager.LoadScene("DesktopCompanion", LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            MiyukiUnityBridge bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            MiyukiActivityController activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null, "DesktopCompanion scene must contain MiyukiUnityBridge.");

            string outDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "..", "renders", "round_u8"));
            System.IO.Directory.CreateDirectory(outDir);
            string bilabialPath = System.IO.Path.Combine(outDir, "lipsync_coarticulation_bilabial_studio.png");
            string openVowelPath = System.IO.Path.Combine(outDir, "lipsync_coarticulation_open_vowel_studio.png");

            try
            {
                bridge.SetDesktopOverlayMode(false);
                if (activity != null)
                {
                    activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
                }
                bridge.SetExpression("neutral");
                bridge.SetCameraPreset("Front Seated");
                bridge.CameraDirector?.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
                bridge.SetSpeaking(true);

                // 1. Bilabial M/P/B closure capture
                SpeechArticulationFrame bilabialTarget = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(
                    ArticulationPhonemeClass.Bilabial,
                    intensity01: 0.95f,
                    nextRoundness01: 0f,
                    nextOpenness01: 0f,
                    prosodyBoost01: 0.15f,
                    isQuestion: false);
                bridge.SetSpeechArticulationTarget(in bilabialTarget);
                float elapsed = 0f;
                int frames = 0;
                while (elapsed < 0.28f && frames < 120)
                {
                    elapsed += Time.deltaTime;
                    frames++;
                    yield return null;
                }

                SpeechArticulationFrame bilabialActive = bridge.CurrentSpeechArticulationFrame;
                Assert.That(bilabialActive.MouthClose, Is.GreaterThan(0.45f),
                    "Bilabial articulation should sustain strong MouthClose closure.");
                Assert.That(bilabialActive.Aa, Is.LessThan(0.15f),
                    "Bilabial articulation must keep open vowel Aa suppressed.");

                byte[] bilabialPng = bridge.CaptureCleanFrameBytes(1280, 720, CleanCaptureBackgroundMode.Studio, encodePng: true);
                Assert.That(bilabialPng, Is.Not.Null);
                Assert.That(bilabialPng.Length, Is.GreaterThan(10000), "Bilabial Studio PNG should be non-empty 1280x720 output.");
                System.IO.File.WriteAllBytes(bilabialPath, bilabialPng);

                // 2. Open Vowel AA + Question Brow-Lift Prosody capture
                SpeechArticulationFrame openTarget = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(
                    ArticulationPhonemeClass.VowelAa,
                    intensity01: 0.95f,
                    nextRoundness01: 0f,
                    nextOpenness01: 0.25f,
                    prosodyBoost01: 0.45f,
                    isQuestion: true);
                bridge.SetSpeechArticulationTarget(in openTarget);
                elapsed = 0f;
                frames = 0;
                while (elapsed < 0.28f && frames < 120)
                {
                    elapsed += Time.deltaTime;
                    frames++;
                    yield return null;
                }

                SpeechArticulationFrame openActive = bridge.CurrentSpeechArticulationFrame;
                Assert.That(openActive.JawOpen, Is.GreaterThan(0.50f),
                    "Open vowel AA articulation should drive clear JawOpen opening.");
                Assert.That(openActive.Aa, Is.GreaterThan(0.50f),
                    "Open vowel AA articulation should drive VRM10 Aa expression.");
                Assert.That(openActive.BrowInnerUp, Is.GreaterThan(0.20f),
                    "Question prosody should lift BrowInnerUp.");

                byte[] openPng = bridge.CaptureCleanFrameBytes(1280, 720, CleanCaptureBackgroundMode.Studio, encodePng: true);
                Assert.That(openPng, Is.Not.Null);
                Assert.That(openPng.Length, Is.GreaterThan(10000), "Open-vowel Studio PNG should be non-empty 1280x720 output.");
                System.IO.File.WriteAllBytes(openVowelPath, openPng);

                Assert.That(System.IO.File.Exists(bilabialPath), Is.True);
                Assert.That(System.IO.File.Exists(openVowelPath), Is.True);
                Assert.That(bilabialPng, Is.Not.EqualTo(openPng),
                    "Bilabial closure and open-vowel AA frames must render visibly distinct frames.");
            }
            finally
            {
                bridge.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                bridge.SetSpeaking(false);
            }
        }
    }
}

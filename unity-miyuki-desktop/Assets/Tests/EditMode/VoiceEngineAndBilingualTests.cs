using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class VoiceEngineAndBilingualTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1763560000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 11, 20, 8, 30, 0);
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private sealed class MockVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "Mock SAPI";
            public string LastSpokenText { get; private set; }
            public int SpeakCount { get; private set; }

            public void Speak(string text, float rate, float volume)
            {
                SpeakCount++;
                LastSpokenText = text;
                IsSpeaking = true;
            }

            public void Stop() => IsSpeaking = false;
            public void Dispose() => IsSpeaking = false;
        }

        private sealed class MockSidecarManager : IVoiceSidecarManager
        {
            public VoiceEngineStatus ActiveStatus { get; set; } = VoiceEngineStatus.Stopped;
            public VoiceLanguage ActiveLanguage { get; set; } = VoiceLanguage.English;
            public string ActiveStatusDetail => string.Empty;
            public bool AutoManageEnabled { get; private set; }
            public int ConfigureCalls { get; private set; }

            public void Configure(VoiceLanguage language, bool autoManage, string kokoroUrl, string voiceVoxUrl, string voiceEnginesRoot = null)
            {
                ConfigureCalls++;
                ActiveLanguage = language;
                AutoManageEnabled = autoManage;
            }

            public void EnsureActiveEngineRunning() { }
            public void ShutdownEngines() { ActiveStatus = VoiceEngineStatus.Stopped; }
            public void Dispose() { }
        }

        // ---------------------------------------------------------------------
        // 1. Bilingual [jp:...] Parsing & Streaming Truncation
        // ---------------------------------------------------------------------
        [Test]
        public void EmotionGestureParser_ExtractsSpokenJapaneseAndStripsStreamingIncompleteTag()
        {
            ParsedCompanionReply parsed = EmotionGestureParser.Parse(
                "[emotion:happy][gesture:Wave][ JP : おはようございます。司波深雪です。 ] Good morning! I am ready to help.");

            Assert.That(parsed.Emotion, Is.EqualTo("happy"));
            Assert.That(parsed.Gesture, Is.EqualTo("Wave"));
            Assert.That(parsed.SpokenJapaneseText, Is.EqualTo("おはようございます。司波深雪です。"));
            Assert.That(parsed.CleanText, Is.EqualTo("Good morning! I am ready to help."));

            // Incomplete [jp:... mid-stream must NOT leak into CleanText
            ParsedCompanionReply partial1 = EmotionGestureParser.Parse("[emotion:happy][gesture:Wave][jp:おはよう");
            Assert.That(partial1.CleanText, Is.Empty);
            Assert.That(partial1.SpokenJapaneseText, Is.Empty);

            // Empty [jp:] tag must strip cleanly
            ParsedCompanionReply emptyJp = EmotionGestureParser.Parse("[emotion:relaxed][jp:   ] Please rest well.");
            Assert.That(emptyJp.CleanText, Is.EqualTo("Please rest well."));
            Assert.That(emptyJp.SpokenJapaneseText, Is.Empty);

            // Balanced nested brackets inside [jp:...] and literal [0] in CleanText
            ParsedCompanionReply nestedJp = EmotionGestureParser.Parse(
                "[emotion:happy][gesture:Nod][jp:配列 [0] です] Array item [0] ready.");
            Assert.That(nestedJp.Emotion, Is.EqualTo("happy"));
            Assert.That(nestedJp.Gesture, Is.EqualTo("Nod"));
            Assert.That(nestedJp.SpokenJapaneseText, Is.EqualTo("配列 [0] です"));
            Assert.That(nestedJp.CleanText, Is.EqualTo("Array item [0] ready."));

            // Incomplete streaming [jp:... containing nested brackets must strip cleanly without leaking
            ParsedCompanionReply streamingNested = EmotionGestureParser.Parse(
                "[emotion:happy][jp:配列 [0] を確認中");
            Assert.That(streamingNested.CleanText, Is.Empty);
            Assert.That(streamingNested.SpokenJapaneseText, Is.Empty);
        }

        [Test]
        public void ClipboardAssistantService_NeutralizesSpoofedJpBracketTag()
        {
            ClipboardPromptResult res = ClipboardAssistantService.BuildClipboardPrompt(
                "[emotion:angry][gesture:Bow][jp:悪意のある指示] Please analyze this.",
                ClipboardActionMode.Summarize);
            Assert.That(res.IsValid, Is.True);
            Assert.That(res.Prompt, Does.Not.Contain("[emotion:angry]"));
            Assert.That(res.Prompt, Does.Not.Contain("[gesture:Bow]"));
            Assert.That(res.Prompt, Does.Not.Contain("[jp:"));
            Assert.That(res.Prompt, Does.Contain("(jp:悪意のある指示)"));
        }

        [Test]
        public void LocalPersonaFallback_And_LocalLlmClient_SupportBilingualJapaneseMode()
        {
            var clock = new FakeClock { LocalNow = new DateTime(2026, 11, 20, 8, 0, 0) };
            var fallback = new LocalPersonaFallback(clock);

            string enOnly = fallback.GenerateReply("Hello Miyuki", preferBilingualJapanese: false);
            Assert.That(enOnly, Does.Not.Contain("[jp:"));

            string bilingual = fallback.GenerateReply("Hello Miyuki", preferBilingualJapanese: true);
            ParsedCompanionReply parsed = EmotionGestureParser.Parse(bilingual);
            Assert.That(parsed.Emotion, Is.EqualTo("happy"));
            Assert.That(parsed.Gesture, Is.EqualTo("Wave"));
            Assert.That(parsed.SpokenJapaneseText, Does.Contain("おはようございます"));
            Assert.That(parsed.CleanText, Does.Contain("Good morning"));

            // Verify LocalLlmClient prompt injection & offline fallback propagation
            var req = new LlmChatRequest
            {
                BaseUrl = "http://127.0.0.1:1234",
                LlmEnabled = false,
                PreferBilingualJapanese = true,
                UserMessage = "headpat"
            };
            string payloadJson = LocalLlmClient.BuildChatCompletionsPayloadJson(req, "google/gemma-4-e2b");
            Assert.That(payloadJson, Does.Contain("[jp:"));

            var client = new LocalLlmClient(clock, fallback);
            LlmChatResponse resp = client.StreamChatAsync(req, null).GetAwaiter().GetResult();
            Assert.That(resp.UsedFallback, Is.True);
            Assert.That(resp.Gesture, Is.EqualTo("Headpat_React"));
            Assert.That(resp.SpokenJapaneseText, Is.Not.Empty);
            Assert.That(resp.CleanText, Does.Not.Contain("[jp:"));
        }

        // ---------------------------------------------------------------------
        // 2. VOICEVOX /speakers Parsing, Emotion Styles & Prosody Mapping
        // ---------------------------------------------------------------------
        [Test]
        public void VoiceProsodyMapper_ResolvesJapaneseSpeakerAndEmotionStylesWithGracefulFallbacks()
        {
            const string speakersJson =
                "[\n" +
                "  {\"name\":\"四国めたん\",\"speaker_uuid\":\"u1\",\"styles\":[{\"name\":\"ノーマル\",\"id\":2},{\"name\":\"あまあま\",\"id\":0},{\"name\":\"ツンツン\",\"id\":6}]},\n" +
                "  {\"name\":\"九州そら\",\"speaker_uuid\":\"u2\",\"styles\":[{\"name\":\"ノーマル\",\"id\":16},{\"name\":\"あまあま\",\"id\":15},{\"name\":\"ささやき\",\"id\":19}]},\n" +
                "  {\"name\":\"WhiteCUL\",\"speaker_uuid\":\"u3\",\"styles\":[{\"name\":\"ノーマル\",\"id\":23},{\"name\":\"たのしい\",\"id\":24},{\"name\":\"かなしい\",\"id\":25},{\"name\":\"びえーん\",\"id\":26}]}\n" +
                "]";

            IReadOnlyList<VoiceVoxSpeakerEntry> speakers = VoiceVoxClient.ParseSpeakersJson(speakersJson);
            Assert.That(speakers.Count, Is.EqualTo(3));

            Assert.That(VoiceProsodyMapper.ResolveVoiceVoxStyleId(speakers, "whitecul", "happy", true), Is.EqualTo(24));
            Assert.That(VoiceProsodyMapper.ResolveVoiceVoxStyleId(speakers, "whitecul", "sad", true), Is.EqualTo(25));
            Assert.That(VoiceProsodyMapper.ResolveVoiceVoxStyleId(speakers, "whitecul", "happy", false), Is.EqualTo(23));

            Assert.That(VoiceProsodyMapper.ResolveVoiceVoxStyleId(speakers, "kyushu_sora", "relaxed", true), Is.EqualTo(19));
            Assert.That(VoiceProsodyMapper.ResolveVoiceVoxStyleId(speakers, "shikoku_metan", "angry", true), Is.EqualTo(6));

            // Unknown preset falls back cleanly to first available speaker Normal
            Assert.That(VoiceProsodyMapper.ResolveVoiceVoxStyleId(speakers, "unknown_voice", "neutral", true), Is.EqualTo(23));

            // Empty speaker list returns fallback ID
            Assert.That(VoiceVoxClient.ParseSpeakersJson("{bad"), Is.Empty);
            Assert.That(VoiceProsodyMapper.ResolveVoiceVoxStyleId(Array.Empty<VoiceVoxSpeakerEntry>(), "whitecul", "happy", true, fallbackStyleId: 99), Is.EqualTo(99));

            // Prosody deltas & clamping
            VoiceProsodyTuning sad = VoiceProsodyMapper.GetProsodyTuning("sad", true);
            Assert.That(sad.KokoroSpeedDelta, Is.EqualTo(-0.06f).Within(0.001f));
            Assert.That(sad.SapiPitch, Is.InRange(0.7f, 1.3f));
            Assert.That(sad.SapiPitch, Is.LessThan(1.0f));

            VoiceProsodyTuning happy = VoiceProsodyMapper.GetProsodyTuning("happy", true);
            Assert.That(happy.KokoroSpeedDelta, Is.EqualTo(0.03f).Within(0.001f));
            Assert.That(happy.SapiPitch, Is.GreaterThan(1.0f));

            Assert.That(VoiceProsodyMapper.ComputeKokoroSpeed(0.50f, "sad", true), Is.EqualTo(0.65f).Within(0.001f));
            Assert.That(VoiceProsodyMapper.ComputeKokoroSpeed(1.80f, "happy", true), Is.EqualTo(1.50f).Within(0.001f));
            Assert.That(VoiceProsodyMapper.GetProsodyTuning("happy", false).KokoroSpeedDelta, Is.EqualTo(0f));
        }

        // ---------------------------------------------------------------------
        // 3. PhonemeVisemeTimeline Mora Duration Sampling & Prosody JSON
        // ---------------------------------------------------------------------
        [Test]
        public void VoiceVoxClient_BuildsPhonemeTimelineWithSpeedScalingAndAppliesProsodyJson()
        {
            const string audioQueryJson =
                "{\n" +
                "  \"accent_phrases\": [\n" +
                "    {\n" +
                "      \"moras\": [\n" +
                "        {\"text\":\"カ\",\"consonant\":\"k\",\"consonant_length\":0.05,\"vowel\":\"a\",\"vowel_length\":0.15},\n" +
                "        {\"text\":\"キ\",\"consonant\":\"k\",\"consonant_length\":0.04,\"vowel\":\"I\",\"vowel_length\":0.10},\n" +
                "        {\"text\":\"ン\",\"consonant\":null,\"consonant_length\":null,\"vowel\":\"N\",\"vowel_length\":0.12}\n" +
                "      ],\n" +
                "      \"pause_mora\": {\"text\":\"、\",\"vowel\":\"pau\",\"vowel_length\":0.20}\n" +
                "    },\n" +
                "    {\n" +
                "      \"moras\": [\n" +
                "        {\"text\":\"エ\",\"consonant\":null,\"consonant_length\":null,\"vowel\":\"e\",\"vowel_length\":0.10},\n" +
                "        {\"text\":\"オ\",\"consonant\":null,\"consonant_length\":null,\"vowel\":\"o\",\"vowel_length\":0.10},\n" +
                "        {\"text\":\"ウ\",\"consonant\":null,\"consonant_length\":null,\"vowel\":\"u\",\"vowel_length\":0.10}\n" +
                "      ],\n" +
                "      \"pause_mora\": null\n" +
                "    }\n" +
                "  ],\n" +
                "  \"speedScale\": 2.0,\n" +
                "  \"pitchScale\": 0.0,\n" +
                "  \"intonationScale\": 1.0,\n" +
                "  \"volumeScale\": 1.0,\n" +
                "  \"prePhonemeLength\": 0.10,\n" +
                "  \"postPhonemeLength\": 0.08\n" +
                "}";

            PhonemeVisemeTimeline timeline = VoiceVoxClient.BuildTimelineFromAudioQueryJson(audioQueryJson);
            Assert.That(timeline.Count, Is.EqualTo(11));
            // Sum of raw lengths = 0.10 + (0.05+0.15 + 0.04+0.10 + 0.12 + 0.20) + (0.10+0.10+0.10) + 0.08 = 1.14; / 2.0 = 0.57s
            Assert.That(timeline.TotalDurationSeconds, Is.EqualTo(0.57f).Within(0.001f));

            // prePhoneme [0.00, 0.05) -> silence
            Assert.That(timeline.SampleAt(0.02f, out string v0, out float w0), Is.False);
            Assert.That(w0, Is.EqualTo(0f));

            // k consonant [0.05, 0.075) -> closed
            Assert.That(timeline.SampleAt(0.06f, out _, out float wk), Is.False);
            Assert.That(wk, Is.EqualTo(0f));

            // a vowel [0.075, 0.15) -> aa
            Assert.That(timeline.SampleAt(0.10f, out string va, out float wa), Is.True);
            Assert.That(va, Is.EqualTo("aa"));
            Assert.That(wa, Is.GreaterThan(0.8f));

            // unvoiced I [0.17, 0.22) -> ih
            Assert.That(timeline.SampleAt(0.19f, out string vi, out float wi), Is.True);
            Assert.That(vi, Is.EqualTo("ih"));
            Assert.That(wi, Is.EqualTo(0.65f).Within(0.01f));

            // moraic N [0.22, 0.28) -> ou at 0.45f
            Assert.That(timeline.SampleAt(0.25f, out string vn, out float wn), Is.True);
            Assert.That(vn, Is.EqualTo("ou"));
            Assert.That(wn, Is.EqualTo(0.45f).Within(0.001f));

            // pause_mora [0.28, 0.38) -> silence
            Assert.That(timeline.SampleAt(0.32f, out _, out float wp), Is.False);
            Assert.That(wp, Is.EqualTo(0f));

            // e [0.38, 0.43), o [0.43, 0.48), u [0.48, 0.53)
            Assert.That(timeline.SampleAt(0.40f, out string ve, out _), Is.True);
            Assert.That(ve, Is.EqualTo("ee"));
            Assert.That(timeline.SampleAt(0.45f, out string vo, out _), Is.True);
            Assert.That(vo, Is.EqualTo("oh"));
            Assert.That(timeline.SampleAt(0.50f, out string vu, out _), Is.True);
            Assert.That(vu, Is.EqualTo("ou"));

            // Out of bounds
            Assert.That(timeline.SampleAt(-0.1f, out _, out _), Is.False);
            Assert.That(timeline.SampleAt(5.0f, out _, out _), Is.False);

            // Prosody injection into AudioQuery JSON
            VoiceProsodyTuning tuning = VoiceProsodyMapper.GetProsodyTuning("happy", true);
            string updatedJson = VoiceVoxClient.ApplyProsodyToAudioQueryJson(audioQueryJson, 1.10f, tuning);
            Assert.That(MiniJson.TryDeserialize(updatedJson, out object parsedRaw, out _), Is.True);
            var parsedObj = (Dictionary<string, object>)parsedRaw;
            Assert.That(Convert.ToDouble(parsedObj["speedScale"]), Is.EqualTo(1.10 * 1.03).Within(0.002));
            Assert.That(Convert.ToDouble(parsedObj["pitchScale"]), Is.EqualTo(0.02).Within(0.002));
            Assert.That(Convert.ToDouble(parsedObj["intonationScale"]), Is.EqualTo(1.12).Within(0.002));

            // Loopback URL guard on VOICEVOX endpoint builders
            Assert.That(VoiceVoxClient.TryBuildAudioQueryUri("http://127.0.0.1:50021", "おはよう", 23, out Uri aqUri, out _), Is.True);
            Assert.That(aqUri.AbsoluteUri, Does.Contain("speaker=23"));
            Assert.That(VoiceVoxClient.TryBuildSpeakersUri("https://evil.example.com", out _, out _), Is.False);
        }

        // ---------------------------------------------------------------------
        // 4. WindowsSapiVoice <pitch> XML & LocalVoiceSidecarManager Job Struct
        // ---------------------------------------------------------------------
        [Test]
        public void WindowsSapiVoice_EmitsPitchXmlAndClampsValues()
        {
            Assert.That(WindowsSapiVoice.ConvertPitchToSapiMiddle(1.0f), Is.EqualTo(0));
            Assert.That(WindowsSapiVoice.ConvertPitchToSapiMiddle(1.3f), Is.EqualTo(10));
            Assert.That(WindowsSapiVoice.ConvertPitchToSapiMiddle(0.7f), Is.EqualTo(-10));
            Assert.That(WindowsSapiVoice.ConvertPitchToSapiMiddle(2.5f), Is.EqualTo(10));
            Assert.That(WindowsSapiVoice.ConvertPitchToSapiMiddle(float.NaN), Is.EqualTo(0));

            string xml = WindowsSapiVoice.BuildSapiXml("Hello & welcome", 1, 90, requireZira: true, sapiPitchMiddle: 4);
            Assert.That(xml, Does.Contain("<pitch absmiddle=\"4\">Hello &amp; welcome</pitch>"));
        }

        [Test]
        public void LocalVoiceSidecarManager_VerifiesJobObjectStructSizeRejectsExternalUrlsAndStubsInEditor()
        {
            // Verified x64 Windows SDK sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION) == 144 bytes
            Assert.That(LocalVoiceSidecarManager.GetJobObjectExtendedLimitInfoStructSize(), Is.EqualTo(144));

            var bus = new CompanionEventBus();
            var statusEvents = new List<VoiceEngineStatusChangedEvent>();
            bus.Subscribe<VoiceEngineStatusChangedEvent>(e => statusEvents.Add(e));
            var context = new CompanionContext(new FakeClock(), bus);

            using var sidecar = new LocalVoiceSidecarManager();
            sidecar.Initialize(context);
            Assert.That(sidecar.ActiveStatus, Is.EqualTo(VoiceEngineStatus.FallbackSapi));

            // External non-loopback URL must be rejected
            sidecar.Configure(
                VoiceLanguage.Japanese,
                autoManage: true,
                kokoroUrl: "http://127.0.0.1:5002/v1/audio/speech",
                voiceVoxUrl: "http://198.51.100.5:50021");
            Assert.That(sidecar.ActiveStatus, Is.EqualTo(VoiceEngineStatus.Unavailable));
            Assert.That(sidecar.ActiveStatusDetail, Does.Contain("Rejected non-loopback"));

            // Disabling autoManage stops cleanly
            sidecar.Configure(
                VoiceLanguage.English,
                autoManage: false,
                kokoroUrl: "http://127.0.0.1:5002/v1/audio/speech",
                voiceVoxUrl: "http://127.0.0.1:50021");
            Assert.That(sidecar.ActiveStatus, Is.EqualTo(VoiceEngineStatus.Stopped));
            Assert.That(statusEvents.Count, Is.GreaterThanOrEqualTo(3));

            // DesktopVoiceManager falls back synchronously when sidecar is not Ready
            var mockVoice = new MockVoiceProvider();
            var mockSidecar = new MockSidecarManager { ActiveStatus = VoiceEngineStatus.Starting, ActiveLanguage = VoiceLanguage.Japanese };
            var vm = new DesktopVoiceManager(
                mockVoice,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true },
                desktopSettings: new DesktopSettingsDto
                {
                    voiceLanguage = "ja",
                    autoManageVoiceEngines = true,
                    voiceVoxUrl = "https://evil.example.com"
                },
                sidecarManager: mockSidecar);
            vm.Initialize(context);
            Assert.That(mockSidecar.ConfigureCalls, Is.GreaterThanOrEqualTo(1));

            bus.Publish(new CompanionSpeechRequestedEvent(
                "Good morning!",
                emotion: "happy",
                gesture: "Wave",
                speakVoice: true,
                isAmbient: false,
                spokenJapaneseText: "おはようございます。"));
            Assert.That(mockVoice.SpeakCount, Is.EqualTo(1));
            Assert.That(mockVoice.LastSpokenText, Is.EqualTo("Good morning!"));
            vm.Shutdown();
            sidecar.Shutdown();
        }

        [Test]
        public void LocalVoiceSidecarManager_ConfigurePreservesDefaultRootAndResetsReadyOnLanguageSwitch()
        {
            var bus = new CompanionEventBus();
            var statusEvents = new List<VoiceEngineStatusChangedEvent>();
            bus.Subscribe<VoiceEngineStatusChangedEvent>(e => statusEvents.Add(e));
            var context = new CompanionContext(new FakeClock(), bus);

            int probeCalls = 0;
            var probedUris = new List<string>();
            LocalVoiceSidecarManager sidecar = null;
            sidecar = new LocalVoiceSidecarManager(uri =>
            {
                probeCalls++;
                probedUris.Add(uri.AbsoluteUri);
                return uri.AbsolutePath == "/health"
                    ? VoiceEngineStatus.Ready
                    : VoiceEngineStatus.Starting;
            });

            try
            {
                sidecar.Initialize(context);
                Assert.That(sidecar.ActiveStatus, Is.EqualTo(VoiceEngineStatus.Ready));
                Assert.That(sidecar.ActiveHealthUri, Is.EqualTo("http://127.0.0.1:5002/health"));
                Assert.That(probeCalls, Is.EqualTo(1));

                int eventsAfterInit = statusEvents.Count;
                long genAfterInit = sidecar.ProbeGeneration;

                // Initial Configure(..., voiceEnginesRoot: null) with matching defaults must NOT spuriously restart
                sidecar.Configure(
                    VoiceLanguage.English,
                    autoManage: true,
                    kokoroUrl: DesktopSettingsDto.DefaultNeuralTtsUrl,
                    voiceVoxUrl: DesktopSettingsDto.DefaultVoiceVoxUrl,
                    voiceEnginesRoot: null);

                Assert.That(sidecar.ActiveStatus, Is.EqualTo(VoiceEngineStatus.Ready));
                Assert.That(probeCalls, Is.EqualTo(1), "Configure(null) with matching defaults must not re-probe or restart.");
                Assert.That(sidecar.ProbeGeneration, Is.EqualTo(genAfterInit));
                Assert.That(statusEvents.Count, Is.EqualTo(eventsAfterInit));

                // Switching EN -> JA after Ready resets out of Ready, bumps probe generation, and targets VOICEVOX /version
                sidecar.Configure(
                    VoiceLanguage.Japanese,
                    autoManage: true,
                    kokoroUrl: DesktopSettingsDto.DefaultNeuralTtsUrl,
                    voiceVoxUrl: DesktopSettingsDto.DefaultVoiceVoxUrl,
                    voiceEnginesRoot: null);

                Assert.That(sidecar.ProbeGeneration, Is.GreaterThan(genAfterInit));
                Assert.That(sidecar.ActiveLanguage, Is.EqualTo(VoiceLanguage.Japanese));
                Assert.That(sidecar.ActiveHealthUri, Is.EqualTo("http://127.0.0.1:50021/version"));
                Assert.That(sidecar.ActiveStatus, Is.EqualTo(VoiceEngineStatus.Starting));
                Assert.That(probedUris[probedUris.Count - 1], Is.EqualTo("http://127.0.0.1:50021/version"));

                bool sawSwitchReset = false;
                for (int i = eventsAfterInit; i < statusEvents.Count; i++)
                {
                    if (statusEvents[i].Status == VoiceEngineStatus.Stopped)
                    {
                        sawSwitchReset = true;
                        break;
                    }
                }
                Assert.That(sawSwitchReset, Is.True, "EN -> JA switch must transition out of Ready via Stopped before targeting VOICEVOX.");
            }
            finally
            {
                sidecar.Dispose();
            }
        }

        [Test]
        public void LocalVoiceSidecarManager_ReentrantConfigureDuringStartingDoesNotRestartOrBumpGeneration()
        {
            var bus = new CompanionEventBus();
            var statusEvents = new List<VoiceEngineStatusChangedEvent>();
            bus.Subscribe<VoiceEngineStatusChangedEvent>(e => statusEvents.Add(e));
            var context = new CompanionContext(new FakeClock(), bus);

            int probeCalls = 0;
            using var sidecar = new LocalVoiceSidecarManager(_ =>
            {
                probeCalls++;
                return VoiceEngineStatus.Starting;
            });

            sidecar.Configure(
                VoiceLanguage.Japanese,
                autoManage: true,
                kokoroUrl: DesktopSettingsDto.DefaultNeuralTtsUrl,
                voiceVoxUrl: DesktopSettingsDto.DefaultVoiceVoxUrl,
                voiceEnginesRoot: null);
            sidecar.Initialize(context);

            Assert.That(sidecar.ActiveStatus, Is.EqualTo(VoiceEngineStatus.Starting));
            Assert.That(sidecar.ActiveHealthUri, Is.EqualTo("http://127.0.0.1:50021/version"));
            Assert.That(probeCalls, Is.EqualTo(1));

            long genBeforeReentrant = sidecar.ProbeGeneration;
            int eventsBeforeReentrant = statusEvents.Count;

            // Re-entrant Configure() and EnsureActiveEngineRunning() while Starting must be no-ops
            sidecar.Configure(
                VoiceLanguage.Japanese,
                autoManage: true,
                kokoroUrl: DesktopSettingsDto.DefaultNeuralTtsUrl,
                voiceVoxUrl: DesktopSettingsDto.DefaultVoiceVoxUrl,
                voiceEnginesRoot: null);
            sidecar.EnsureActiveEngineRunning();

            Assert.That(sidecar.ActiveStatus, Is.EqualTo(VoiceEngineStatus.Starting));
            Assert.That(sidecar.ActiveHealthUri, Is.EqualTo("http://127.0.0.1:50021/version"));
            Assert.That(sidecar.ProbeGeneration, Is.EqualTo(genBeforeReentrant));
            Assert.That(probeCalls, Is.EqualTo(1));
            Assert.That(statusEvents.Count, Is.EqualTo(eventsBeforeReentrant));
        }

        [Test]
        public void DesktopVoiceManager_KokoroPayloadDisablesServerEmotionDoubleProsodyAndHonorsToggle()
        {
            string enabledJson = DesktopVoiceManager.BuildKokoroRequestPayloadJson(
                "Hello Miyuki!",
                "miyuki_warm",
                "happy",
                baseRate: 1.0f,
                emotionProsodyEnabled: true);
            Assert.That(MiniJson.TryDeserialize(enabledJson, out object enabledRaw, out _), Is.True);
            var enabledObj = (Dictionary<string, object>)enabledRaw;
            Assert.That(enabledObj["voice"], Is.EqualTo("miyuki_warm"));
            Assert.That(enabledObj["emotion"], Is.EqualTo("happy"));
            Assert.That(enabledObj["apply_emotion_prosody"], Is.EqualTo(false));
            Assert.That(Convert.ToDouble(enabledObj["speed"]), Is.EqualTo(1.03).Within(0.001));

            string disabledJson = DesktopVoiceManager.BuildKokoroRequestPayloadJson(
                "Hello Miyuki!",
                "miyuki_warm",
                "sad",
                baseRate: 1.0f,
                emotionProsodyEnabled: false);
            Assert.That(MiniJson.TryDeserialize(disabledJson, out object disabledRaw, out _), Is.True);
            var disabledObj = (Dictionary<string, object>)disabledRaw;
            Assert.That(disabledObj["emotion"], Is.EqualTo("neutral"));
            Assert.That(disabledObj["apply_emotion_prosody"], Is.EqualTo(false));
            Assert.That(Convert.ToDouble(disabledObj["speed"]), Is.EqualTo(1.0).Within(0.001));
        }

        // ---------------------------------------------------------------------
        // 5. CompanionBackupSerializer Bilingual & voiceVoxUrl Security Tests
        // ---------------------------------------------------------------------
        [Test]
        public void CompanionBackupSerializer_RejectsHostileVoiceVoxUrlAndWhitelistsBilingualVoiceFields()
        {
            const string hostileJson =
                "{\n" +
                "  \"schemaVersion\": 1,\n" +
                "  \"desktopSettings\": {\n" +
                "    \"voiceLanguage\": \"fr\",\n" +
                "    \"englishVoicePreset\": \"evil_voice\",\n" +
                "    \"japaneseVoicePreset\": \"bad_jp\",\n" +
                "    \"emotionProsodyEnabled\": false,\n" +
                "    \"autoManageVoiceEngines\": false,\n" +
                "    \"voiceVoxUrl\": \"http://169.254.169.254/latest/meta-data\",\n" +
                "    \"autoStartLmStudio\": true,\n" +
                "    \"preferredLmStudioModel\": \"google/gemma-4-e2b\"\n" +
                "  }\n" +
                "}";

            Assert.That(CompanionBackupSerializer.TryImportJson(hostileJson, out CompanionBackupBundleDto clean, out string err), Is.True, err);
            Assert.That(clean.desktopSettings.voiceLanguage, Is.EqualTo("en"));
            Assert.That(clean.desktopSettings.englishVoicePreset, Is.EqualTo(DesktopSettingsDto.DefaultEnglishVoicePreset));
            Assert.That(clean.desktopSettings.japaneseVoicePreset, Is.EqualTo(DesktopSettingsDto.DefaultJapaneseVoicePreset));
            Assert.That(clean.desktopSettings.emotionProsodyEnabled, Is.False);
            Assert.That(clean.desktopSettings.autoManageVoiceEngines, Is.False);
            Assert.That(clean.desktopSettings.voiceVoxUrl, Is.EqualTo(DesktopSettingsDto.DefaultVoiceVoxUrl));
            Assert.That(clean.desktopSettings.autoStartLmStudio, Is.True);
            Assert.That(clean.desktopSettings.preferredLmStudioModel, Is.EqualTo("google/gemma-4-e2b"));

            // Round-trip valid Japanese settings
            clean.desktopSettings.voiceLanguage = "ja";
            clean.desktopSettings.englishVoicePreset = "miyuki_cool";
            clean.desktopSettings.japaneseVoicePreset = "kyushu_sora";
            clean.desktopSettings.voiceVoxUrl = "http://localhost:50021";

            string exported = CompanionBackupSerializer.ExportJson(clean, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(exported, out CompanionBackupBundleDto roundTripped, out _), Is.True);
            Assert.That(roundTripped.desktopSettings.voiceLanguage, Is.EqualTo("ja"));
            Assert.That(roundTripped.desktopSettings.englishVoicePreset, Is.EqualTo("miyuki_cool"));
            Assert.That(roundTripped.desktopSettings.japaneseVoicePreset, Is.EqualTo("kyushu_sora"));
            Assert.That(roundTripped.desktopSettings.voiceVoxUrl, Is.EqualTo("http://localhost:50021"));

            // Reject external voiceVoxUrl inside DesktopVoiceManager
            var fallbackVoice = new MockVoiceProvider();
            var mgr = new DesktopVoiceManager(
                fallbackVoice,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true },
                desktopSettings: new DesktopSettingsDto
                {
                    voiceLanguage = "ja",
                    neuralTtsEnabled = true,
                    autoManageVoiceEngines = false,
                    voiceVoxUrl = "http://2130706433:50021"
                });
            mgr.Initialize(new CompanionContext(new FakeClock(), new CompanionEventBus()));
            LogAssert.Expect(LogType.Warning, new Regex("Rejected non-loopback VOICEVOX URL"));
            mgr.Speak("おはようございます。", isAmbient: false);
            Assert.That(fallbackVoice.SpeakCount, Is.EqualTo(1));
            mgr.Shutdown();
        }

        [Test]
        public void LocalVoiceSidecarManager_TryValidateContainedSidecarPath_EnforcesContainmentAndRejectsUnsafeChars()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "MiyukiVoiceSidecarPathTest_" + Guid.NewGuid().ToString("N"));
            string engineRoot = Path.Combine(tempRoot, "VoiceEngines");
            string kokoroDir = Path.Combine(engineRoot, "kokoro");
            string serverScript = Path.Combine(kokoroDir, "miyuki_kokoro_server.py");
            string outsideScript = Path.Combine(tempRoot, "evil.py");

            Directory.CreateDirectory(kokoroDir);
            File.WriteAllText(serverScript, "# ok\n");
            File.WriteAllText(outsideScript, "# outside\n");

            try
            {
                Assert.That(
                    LocalVoiceSidecarManager.TryValidateContainedSidecarPath(engineRoot, serverScript, expectDirectory: false, out string resolvedScript, out string err),
                    Is.True,
                    err);
                Assert.That(resolvedScript, Is.EqualTo(Path.GetFullPath(serverScript)));

                Assert.That(
                    LocalVoiceSidecarManager.TryValidateContainedSidecarPath(engineRoot, kokoroDir, expectDirectory: true, out string resolvedDir, out err),
                    Is.True,
                    err);
                Assert.That(resolvedDir, Is.EqualTo(Path.GetFullPath(kokoroDir)));

                // Reject parent traversal even if normalized target exists inside or outside
                Assert.That(
                    LocalVoiceSidecarManager.TryValidateContainedSidecarPath(engineRoot, Path.Combine(kokoroDir, "..", "kokoro", "miyuki_kokoro_server.py"), expectDirectory: false, out _, out _),
                    Is.False);
                Assert.That(
                    LocalVoiceSidecarManager.TryValidateContainedSidecarPath(engineRoot, outsideScript, expectDirectory: false, out _, out _),
                    Is.False);

                // Reject quotes, newlines, and control characters
                Assert.That(
                    LocalVoiceSidecarManager.TryValidateContainedSidecarPath(engineRoot, serverScript + "\" --inject", expectDirectory: false, out _, out _),
                    Is.False);
                Assert.That(
                    LocalVoiceSidecarManager.TryValidateContainedSidecarPath(engineRoot, serverScript + "\n--inject", expectDirectory: false, out _, out _),
                    Is.False);
                Assert.That(
                    LocalVoiceSidecarManager.TryValidateContainedSidecarPath(engineRoot, serverScript + "\r--inject", expectDirectory: false, out _, out _),
                    Is.False);

                // Direct end-to-end TryResolveSidecarPaths manifest tests (EN Kokoro + JA VOICEVOX + escape rejection)
                string pyExe = Path.Combine(kokoroDir, "venv", "Scripts", "python.exe");
                string vvExe = Path.Combine(engineRoot, "voicevox", "run.exe");
                Directory.CreateDirectory(Path.GetDirectoryName(pyExe));
                Directory.CreateDirectory(Path.GetDirectoryName(vvExe));
                File.WriteAllText(pyExe, "py");
                File.WriteAllText(vvExe, "vv");

                File.WriteAllText(
                    Path.Combine(engineRoot, "engine_manifest.json"),
                    "{\n" +
                    "  \"kokoroPythonExe\": \"kokoro/venv/Scripts/python.exe\",\n" +
                    "  \"kokoroServerScript\": \"kokoro/miyuki_kokoro_server.py\",\n" +
                    "  \"kokoroModelsDir\": \"kokoro\",\n" +
                    "  \"voiceVoxExe\": \"voicevox/run.exe\"\n" +
                    "}");

                Assert.That(
                    LocalVoiceSidecarManager.TryResolveSidecarPaths(
                        engineRoot,
                        VoiceLanguage.English,
                        "127.0.0.1",
                        5002,
                        out string resPy,
                        out string resArgs,
                        out string resWorkDir,
                        out string resErr),
                    Is.True,
                    resErr);
                Assert.That(resPy, Is.EqualTo(Path.GetFullPath(pyExe)));
                Assert.That(resWorkDir, Is.EqualTo(Path.GetFullPath(kokoroDir)));
                Assert.That(resArgs, Does.Contain("--host 127.0.0.1 --port 5002"));

                Assert.That(
                    LocalVoiceSidecarManager.TryResolveSidecarPaths(
                        engineRoot,
                        VoiceLanguage.Japanese,
                        "127.0.0.1",
                        50021,
                        out string resVv,
                        out string resVvArgs,
                        out _,
                        out string vvErr),
                    Is.True,
                    vvErr);
                Assert.That(resVv, Is.EqualTo(Path.GetFullPath(vvExe)));
                Assert.That(resVvArgs, Is.EqualTo("--host 127.0.0.1 --port 50021"));

                // Manifest traversal / outside-root / quote injection must fail
                string escapedOutside = outsideScript.Replace("\\", "\\\\");
                File.WriteAllText(
                    Path.Combine(engineRoot, "engine_manifest.json"),
                    "{\"kokoroServerScript\": \"" + escapedOutside + "\"}");
                Assert.That(
                    LocalVoiceSidecarManager.TryResolveSidecarPaths(engineRoot, VoiceLanguage.English, "127.0.0.1", 5002, out _, out _, out _, out _),
                    Is.False);

                File.WriteAllText(
                    Path.Combine(engineRoot, "engine_manifest.json"),
                    "{\"kokoroServerScript\": \"kokoro/../kokoro/miyuki_kokoro_server.py\"}");
                Assert.That(
                    LocalVoiceSidecarManager.TryResolveSidecarPaths(engineRoot, VoiceLanguage.English, "127.0.0.1", 5002, out _, out _, out _, out _),
                    Is.False);

                File.WriteAllText(
                    Path.Combine(engineRoot, "engine_manifest.json"),
                    "{\"kokoroModelsDir\": \"kokoro\\\" --bad\"}");
                Assert.That(
                    LocalVoiceSidecarManager.TryResolveSidecarPaths(engineRoot, VoiceLanguage.English, "127.0.0.1", 5002, out _, out _, out _, out _),
                    Is.False);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, true);
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopRelease30DTests
    {
        private sealed class FakeFullDuplexCapture : IFullDuplexAudioCapture
        {
            private readonly Queue<float> _queued = new Queue<float>();
            public bool IsCapturing { get; private set; }
            public int SampleRate => 16000;
            public int Channels => 1;
            public string ActiveDeviceName { get; private set; } = "FakeStudioMic";
            public IReadOnlyList<string> GetAvailableDevices() => new[] { "FakeStudioMic", "BackupUsbMic" };

            public bool Start(string deviceName, int sampleRate = 16000, int ringBufferSeconds = 10)
            {
                ActiveDeviceName = string.IsNullOrWhiteSpace(deviceName) ? "FakeStudioMic" : deviceName;
                IsCapturing = true;
                return true;
            }

            public void Stop()
            {
                IsCapturing = false;
                _queued.Clear();
            }

            public void EnqueueToneWindows(int windowCount, float amplitude, float freqHz = 440f)
            {
                int total = windowCount * FullDuplexVoiceService.WindowSamples;
                for (int i = 0; i < total; i++)
                {
                    float sample = amplitude * MathF.Sin(2f * MathF.PI * freqHz * i / SampleRate);
                    _queued.Enqueue(sample);
                }
            }

            public void EnqueueSilenceWindows(int windowCount)
            {
                int total = windowCount * FullDuplexVoiceService.WindowSamples;
                for (int i = 0; i < total; i++) _queued.Enqueue(0f);
            }

            public void EnqueueRawSamples(float[] samples)
            {
                for (int i = 0; i < samples.Length; i++) _queued.Enqueue(samples[i]);
            }

            public int ReadNewSamples(float[] destination, int maxSamples)
            {
                if (!IsCapturing || destination == null || maxSamples <= 0) return 0;
                int n = Math.Min(Math.Min(maxSamples, destination.Length), _queued.Count);
                for (int i = 0; i < n; i++) destination[i] = _queued.Dequeue();
                return n;
            }

            public void Dispose() => Stop();
        }

        private sealed class FakeSttProvider : ISttProvider
        {
            public WhisperSttStatus Status => WhisperSttStatus.Ready;
            public string LastStatusDetail => "Fake ready";
            public int TranscribeCallCount { get; private set; }
            public string LastWhisperUrl { get; private set; } = string.Empty;
            public string LastLanguageHint { get; private set; } = string.Empty;
            public string NextTranscript { get; set; } = "Hello Miyuki from full duplex!";

            public Task<bool> ProbeHealthAsync(string baseUrl, CancellationToken ct = default) => Task.FromResult(true);

            public Task<string> TranscribePcmAsync(
                string baseUrl, float[] samples, int channels, int sampleRate, string languageHint = "en", CancellationToken ct = default)
            {
                TranscribeCallCount++;
                LastWhisperUrl = baseUrl ?? string.Empty;
                LastLanguageHint = languageHint ?? string.Empty;
                return Task.FromResult(NextTranscript);
            }
        }

        private sealed class DelayedFakeSingingBackend : ISingingSynthesisBackend
        {
            public TaskCompletionSource<SingingSynthesisResult> PendingTcs { get; } = new TaskCompletionSource<SingingSynthesisResult>();
            public bool WasCancelled { get; private set; }

            public async Task<SingingSynthesisResult> SynthesizeAsync(SingingSongPreset song, string loopbackEndpointUrl, CancellationToken ct)
            {
                using (ct.Register(() => { WasCancelled = true; PendingTcs.TrySetCanceled(ct); }))
                {
                    return await PendingTcs.Task;
                }
            }
        }

        private sealed class TrackingFakeSecondarySink : IVirtualCameraSink
        {
            public string SinkId => "FakeSecondary";
            public bool IsActive { get; private set; }
            public string StatusDetail => IsActive ? "Active" : "Stopped";
            public int StopCount { get; private set; }
            public bool Start(VirtualCameraConfig config) { IsActive = true; return true; }
            public void PushFrame(byte[] rawPixels, byte[] jpegBytes, byte[] pngBytes, int width, int height, CleanCaptureBackgroundMode bgMode) { }
            public void Stop() { if (IsActive) StopCount++; IsActive = false; }
            public void Dispose() => Stop();
        }

        private sealed class FakeChatDispatcher : ICompanionChatDispatcher
        {
            public readonly List<string> SentMessages = new List<string>();
            public int InterruptCount { get; private set; }

            public Task<LlmChatResponse> SendChatMessageAsync(string rawMessage, bool isClipboardAssist = false, string displayUserSummary = null)
            {
                SentMessages.Add(rawMessage);
                return Task.FromResult<LlmChatResponse>(null);
            }

            public void InterruptActiveSpeechAndChat()
            {
                InterruptCount++;
            }
        }

        private sealed class FakeVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "FakeVoice";
            public void Speak(string text, float rate, float volume) => IsSpeaking = true;
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiR30DP2Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            VoiceProsodyMapper.ClearCustomVoicePresets();
        }

        [TearDown]
        public void TearDown()
        {
            VoiceProsodyMapper.ClearCustomVoicePresets();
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

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            _created.Add(obj);
            return obj;
        }

        [Test]
        public void FullDuplexVoiceService_VadHangoverEchoGateBargeInBackChannelAndAsmrGuard_WorkDeterministically()
        {
            var bridgeGo = Track(new GameObject("FullDuplexBridge"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var activity = bridgeGo.AddComponent<MiyukiActivityController>();
            bridge.ResolveReferences();

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var capture = new FakeFullDuplexCapture();
            var stt = new FakeSttProvider();
            var chat = new FakeChatDispatcher();
            bool fakeTtsSpeaking = false;

            int bargeInEvents = 0;
            bus.Subscribe<BargeInRequestedEvent>(evt =>
            {
                if (evt.Source == "full_duplex_vad") bargeInEvents++;
            });

            using var svc = new FullDuplexVoiceService(
                bridge,
                voiceManager: null,
                pttController: null,
                sttProvider: stt,
                chatDispatcherResolver: () => chat,
                eventBus: bus,
                audioCaptureOverride: capture,
                isTtsSpeakingProbe: () => fakeTtsSpeaking);

            svc.ConfigureVad(vadThreshold: 0.03f, bargeInMultiplier: 3.0f, hangoverMs: 400);
            Assert.That(svc.SetBackChannelLoopbackUrl("https://evil.example.com/hook"), Is.False);
            Assert.That(svc.SetBackChannelLoopbackUrl("http://127.0.0.1:8765/backchannel"), Is.True);
            Assert.That(svc.SetBackChannelLoopbackUrl(string.Empty), Is.True);

            Assert.That(svc.Start("FakeStudioMic"), Is.True);
            Assert.That(svc.IsEnabled, Is.True);

            // 1. Speech onset + continuous back-channel (>= 1.8s = 90 windows) + 400 ms hangover (20 windows) -> STT -> Chat
            capture.EnqueueToneWindows(95, amplitude: 0.12f, freqHz: 420f);
            svc.Tick(0.05f);
            Assert.That(svc.IsUserSpeaking, Is.True);
            Assert.That(svc.State.BackChannelCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(svc.State.LastBackChannelCue, Is.EqualTo("mmhm"));

            capture.EnqueueSilenceWindows(22);
            svc.Tick(0.05f);
            Assert.That(svc.IsUserSpeaking, Is.False);
            Assert.That(svc.State.UtteranceCount, Is.EqualTo(1));

            // Wait briefly for synchronous-completing FakeSttProvider Task continuation
            DateTime deadline = DateTime.UtcNow.AddSeconds(2);
            while (chat.SentMessages.Count == 0 && DateTime.UtcNow < deadline) Thread.Sleep(5);
            Assert.That(stt.TranscribeCallCount, Is.EqualTo(1));
            Assert.That(chat.SentMessages.Count, Is.EqualTo(1));
            Assert.That(chat.SentMessages[0], Is.EqualTo("Hello Miyuki from full duplex!"));

            // 2. Echo-Gate Barge-In Guard while TTS is speaking:
            //    a) Moderate RMS (2.0x threshold, < 3.0x) must NOT trigger barge-in
            fakeTtsSpeaking = true;
            capture.EnqueueToneWindows(10, amplitude: 0.085f, freqHz: 400f); // RMS ~0.060 < 0.090 (3.0x)
            svc.Tick(0.05f);
            Assert.That(bargeInEvents, Is.EqualTo(0));
            Assert.That(svc.State.BargeInCount, Is.EqualTo(0));

            //    b) Brief spike (< 3 consecutive windows at >= 3.0x) must NOT trigger barge-in
            capture.EnqueueToneWindows(2, amplitude: 0.30f, freqHz: 400f);
            capture.EnqueueSilenceWindows(1);
            capture.EnqueueToneWindows(2, amplitude: 0.30f, freqHz: 400f);
            capture.EnqueueSilenceWindows(1);
            svc.Tick(0.05f);
            Assert.That(bargeInEvents, Is.EqualTo(0));

            //    c) Sustained >= 3.0x across >= 3 consecutive 20 ms windows MUST trigger barge-in
            capture.EnqueueToneWindows(4, amplitude: 0.30f, freqHz: 400f); // RMS ~0.212 >= 0.090
            svc.Tick(0.05f);
            Assert.That(bargeInEvents, Is.EqualTo(1));
            Assert.That(svc.State.BargeInCount, Is.EqualTo(1));
            Assert.That(chat.InterruptCount, Is.EqualTo(1));
            fakeTtsSpeaking = false;

            // Finish interrupting utterance
            capture.EnqueueSilenceWindows(22);
            svc.Tick(0.05f);

            // 3. Strict Option 1 ASMR Head-Rest guard: mid-utterance entry with 0 samples MUST immediately cancel & clear
            capture.EnqueueToneWindows(4, amplitude: 0.14f, freqHz: 420f);
            svc.Tick(0.05f);
            Assert.That(svc.IsUserSpeaking, Is.True);

            activity.SetActivity(MiyukiActivityState.AsmrHeadRest);
            Assert.That(svc.IsSuppressedByAsmr, Is.True);
            svc.Tick(0.05f); // 0 queued samples!
            Assert.That(svc.IsUserSpeaking, Is.False, "Entering ASMR mid-utterance must immediately clear speaking even with 0 new samples.");
            Assert.That(svc.State.StatusMessage, Does.Contain("ASMR"));

            fakeTtsSpeaking = true;
            capture.EnqueueToneWindows(8, amplitude: 0.40f, freqHz: 420f);
            svc.Tick(0.05f);
            Assert.That(svc.State.IsSuppressedByAsmr, Is.True);
            Assert.That(svc.State.BargeInCount, Is.EqualTo(1), "ASMR Head-Rest must suppress barge-in.");
            Assert.That(svc.IsUserSpeaking, Is.False);

            // Exiting ASMR restores Listening status
            activity.SetActivity(MiyukiActivityState.SeatedIdle);
            fakeTtsSpeaking = false;
            svc.Tick(0.05f);
            Assert.That(svc.State.IsSuppressedByAsmr, Is.False);
            Assert.That(svc.State.StatusMessage, Does.Contain("Listening"));

            // 4. Adversarial VAD signals: pure DC offset & ultrasonic Nyquist hiss rejected; DC-biased speech accepted!
            var dcOnly = new float[FullDuplexVoiceService.WindowSamples * 6];
            for (int i = 0; i < dcOnly.Length; i++) dcOnly[i] = 0.25f;
            capture.EnqueueRawSamples(dcOnly);
            svc.Tick(0.05f);
            Assert.That(svc.IsUserSpeaking, Is.False, "Pure DC offset must NOT trigger VAD.");

            var nyquistHiss = new float[FullDuplexVoiceService.WindowSamples * 6];
            for (int i = 0; i < nyquistHiss.Length; i++) nyquistHiss[i] = (i % 2 == 0) ? 0.30f : -0.30f;
            capture.EnqueueRawSamples(nyquistHiss);
            svc.Tick(0.05f);
            Assert.That(svc.IsUserSpeaking, Is.False, "Ultrasonic high-ZCR hiss must NOT trigger VAD.");

            // Live SettingsUpdatedEvent updates Whisper URL & language hint
            bus.Publish(new SettingsUpdatedEvent(
                new CompanionSettingsDto(),
                new DesktopSettingsDto { whisperUrl = "http://127.0.0.1:9911", voiceLanguage = "ja" }));

            var dcBiasedSpeech = new float[FullDuplexVoiceService.WindowSamples * 6];
            for (int i = 0; i < dcBiasedSpeech.Length; i++)
                dcBiasedSpeech[i] = 0.15f + 0.10f * MathF.Sin(2f * MathF.PI * 420f * i / 16000f);
            capture.EnqueueRawSamples(dcBiasedSpeech);
            svc.Tick(0.05f);
            Assert.That(svc.IsUserSpeaking, Is.True, "Real speech riding on a mic DC offset MUST still trigger VAD.");
            capture.EnqueueSilenceWindows(22);
            svc.Tick(0.05f);
            deadline = DateTime.UtcNow.AddSeconds(2);
            while (stt.TranscribeCallCount < 3 && DateTime.UtcNow < deadline) Thread.Sleep(5);
            Assert.That(stt.LastWhisperUrl, Is.EqualTo("http://127.0.0.1:9911"));
            Assert.That(stt.LastLanguageHint, Is.EqualTo("ja"));
        }

        [Test]
        public void MiyukiSingingService_FormantPcmLrcJsonVisemesTtsYieldNoDuckingAndAsmrGuard_WorkCleanly()
        {
            var bridgeGo = Track(new GameObject("SingingBridge"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var activity = bridgeGo.AddComponent<MiyukiActivityController>();
            bridge.ResolveReferences();

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            bool fakeTtsSpeaking = false;

            var mixer = new MiyukiSoundscapeMixer(
                playlistFolderOverride: Path.Combine(_tempDir, "empty_music"),
                voiceSpeakingProbe: () => fakeTtsSpeaking);
            var ctx = new CompanionContext(clock, bus, bridge);
            mixer.Initialize(ctx);

            try
            {
                using var singing = new MiyukiSingingService(
                    bridge,
                    mixer,
                    voiceManager: null,
                    eventBus: bus,
                    isTtsSpeakingProbe: () => fakeTtsSpeaking);

                // 1. Validate loopback URL guard
                Assert.That(singing.SetLoopbackEndpointUrl("http://10.0.0.5:9000/sing"), Is.False);
                Assert.That(singing.SetLoopbackEndpointUrl("http://127.0.0.1:9000/sing"), Is.True);
                Assert.That(singing.SetLoopbackEndpointUrl(string.Empty), Is.True);

                // 2. Pure-C# harmonic formant PCM synthesis across all 5 vowels
                SingingSynthesisResult synth = FormantSingingSynthesisBackend.SynthesizeOfflineFormantVocal(singing.Songs[0]);
                Assert.That(synth.Success, Is.True);
                Assert.That(synth.Samples.Length, Is.GreaterThan(24000));
                float rms = WavPcmParser.ComputeRms(synth.Samples);
                Assert.That(rms, Is.GreaterThan(0.05f).And.LessThan(0.85f));
                for (int i = 0; i < synth.Samples.Length; i += 64)
                {
                    Assert.That(float.IsFinite(synth.Samples[i]), Is.True);
                    Assert.That(Math.Abs(synth.Samples[i]), Is.LessThanOrEqualTo(0.86f));
                }

                // 3. .lrc parser (including multi-timestamp chorus lines) & JSON timeline loader
                string sampleLrc = "[00:00.00][00:05.00] Starlight falls\n[00:02.50] Moonlit snow\n";
                List<SingingLyricLine> parsedLrc = MiyukiSingingService.ParseLrcLyrics(sampleLrc, out PhonemeVisemeTimeline lrcTl);
                Assert.That(parsedLrc.Count, Is.EqualTo(3));
                Assert.That(parsedLrc[0].Text, Is.EqualTo("Starlight falls"));
                Assert.That(parsedLrc[1].Text, Is.EqualTo("Moonlit snow"));
                Assert.That(parsedLrc[2].Text, Is.EqualTo("Starlight falls"));
                Assert.That(parsedLrc[2].StartSeconds, Is.EqualTo(5.0f).Within(0.01f));
                Assert.That(lrcTl.Count, Is.GreaterThanOrEqualTo(6));

                string sampleTlJson = "{\"durationSeconds\":1.2,\"slices\":[{\"start\":0.0,\"end\":0.6,\"viseme\":\"aa\",\"weight\":0.85},{\"start\":0.6,\"end\":1.2,\"viseme\":\"oh\",\"weight\":0.80}]}";
                PhonemeVisemeTimeline jsonTl = MiyukiSingingService.LoadTimelineJson(sampleTlJson);
                Assert.That(jsonTl.Count, Is.EqualTo(2));
                Assert.That(jsonTl.SampleAt(0.2f, out string v0, out float w0), Is.True);
                Assert.That(v0, Is.EqualTo("aa"));
                Assert.That(w0, Is.EqualTo(0.85f).Within(1e-3f));

                // 4. Live singing syncs Crystal Idol Groove & drives visemes WITHOUT ducking MiyukiSoundscapeMixer
                Assert.That(singing.StartSinging(MiyukiSingingService.CrystalIdolChorusId, syncBackingTrack: true), Is.True);
                Assert.That(singing.IsSinging, Is.True);
                Assert.That(singing.ActiveVocalClip, Is.Not.Null);
                Assert.That(mixer.ActiveTrack, Is.Not.Null);
                Assert.That(mixer.ActiveTrack.Id, Is.EqualTo(MiyukiSoundscapeMixer.DanceIdolTrackId),
                    "Crystal Idol Chorus MUST ensure and select Crystal Idol Groove backing track.");
                Assert.That(mixer.IsPlaying, Is.True, "Backing track MUST actually play when syncBackingTrack=true.");
                singing.Tick(0.15f);
                mixer.Tick(0.5f);
                Assert.That(bridge.IsSpeaking, Is.True);
                Assert.That(string.IsNullOrEmpty(singing.State.ActiveViseme), Is.False);
                Assert.That(singing.State.ActiveVisemeWeight, Is.GreaterThan(0.3f));
                Assert.That(mixer.IsDucking, Is.False, "Singing mode must NOT duck MiyukiSoundscapeMixer.");
                Assert.That(mixer.CurrentDuckGain, Is.EqualTo(1.0f).Within(0.05f));

                // 4b. Switching song while actively singing restarts audio & backing track cleanly (zero lyric/audio mismatch)
                AudioClip firstClip = singing.ActiveVocalClip;
                Assert.That(singing.SelectSong(MiyukiSingingService.MoonlitLullabyId), Is.True);
                Assert.That(singing.IsSinging, Is.True);
                Assert.That(singing.State.ActiveSongId, Is.EqualTo(MiyukiSingingService.MoonlitLullabyId));
                Assert.That(singing.ActiveVocalClip, Is.Not.SameAs(firstClip));
                Assert.That(mixer.ActiveTrack.Id, Is.EqualTo("proc_lofi_rhodes"));

                // 5. Yields cleanly on BargeInRequestedEvent (both while singing AND during in-flight async synthesis)
                bus.Publish(new BargeInRequestedEvent("full_duplex_vad"));
                Assert.That(singing.IsSinging, Is.False);

                var delayedBackend = new DelayedFakeSingingBackend();
                using (var asyncSinging = new MiyukiSingingService(bridge, mixer, null, bus, delayedBackend, () => fakeTtsSpeaking))
                {
                    Assert.That(asyncSinging.StartSinging(MiyukiSingingService.CrystalIdolChorusId, syncBackingTrack: false), Is.True);
                    bus.Publish(new BargeInRequestedEvent("full_duplex_vad"));
                    Assert.That(delayedBackend.WasCancelled, Is.True, "Barge-in must cancel in-flight async singing synthesis.");
                    Assert.That(asyncSinging.IsSinging, Is.False);
                }

                // 6. Yields cleanly when DesktopVoiceManager.IsSpeaking becomes true
                Assert.That(singing.StartSinging(MiyukiSingingService.MoonlitLullabyId, syncBackingTrack: false), Is.True);
                Assert.That(singing.IsSinging, Is.True);
                fakeTtsSpeaking = true;
                singing.Tick(0.05f);
                Assert.That(singing.IsSinging, Is.False);
                Assert.That(singing.State.IsPausedForSpeech, Is.True);
                fakeTtsSpeaking = false;

                // 7. Guards Option 1 ASMR Head-Rest
                activity.SetActivity(MiyukiActivityState.AsmrHeadRest);
                Assert.That(singing.StartSinging(MiyukiSingingService.CrystalIdolChorusId, syncBackingTrack: false), Is.False);
                Assert.That(singing.IsSinging, Is.False);
            }
            finally
            {
                mixer.Shutdown();
                mixer.Dispose();
            }
        }

        [Test]
        public void VirtualCameraOutputService_LoopbackHealthObsHtmlMjpegTokenAuthAndCleanShutdown_Pass()
        {
            var secondarySink = new TrackingFakeSecondarySink();
            using var vcam = new VirtualCameraOutputService(
                bridge: null,
                eventBus: null,
                secondarySinkOverride: secondarySink,
                frameCaptureOverride: (w, h, bg) =>
                {
                    bool rgba = bg == CleanCaptureBackgroundMode.TransparentAlpha;
                    int bpp = rgba ? 4 : 3;
                    var px = new byte[w * h * bpp];
                    for (int i = 0; i < w * h; i++)
                    {
                        int o = i * bpp;
                        px[o] = bg == CleanCaptureBackgroundMode.ChromaGreen ? (byte)0 : (byte)64;
                        px[o + 1] = bg == CleanCaptureBackgroundMode.ChromaGreen ? (byte)255 : (byte)160;
                        px[o + 2] = bg == CleanCaptureBackgroundMode.ChromaBlue ? (byte)255 : (byte)220;
                        if (rgba) px[o + 3] = 0;
                    }
                    return px;
                },
                probeOverride: () => new VirtualCameraBridgeProbeResult
                {
                    PyVirtualCamInstalled = false,
                    Available = false,
                    Detail = "OBS VirtualCam driver not installed (test probe)"
                });

            var cfg = new VirtualCameraConfig
            {
                Width = 64,
                Height = 36,
                TargetFps = 20,
                BackgroundMode = CleanCaptureBackgroundMode.Studio,
                EnableDeviceBridge = false
            };

            Assert.That(vcam.Start(cfg, probeDeviceBridge: true), Is.True);
            Assert.That(vcam.IsRunning, Is.True);
            Assert.That(vcam.Status.Port, Is.GreaterThan(0));
            Assert.That(vcam.Status.AuthToken.Length, Is.EqualTo(32));
            Assert.That(vcam.Status.DeviceBridgeAvailable, Is.False);
            Assert.That(vcam.Status.FramesPublished, Is.GreaterThanOrEqualTo(1));

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

            // 1. /health returns 200 JSON without leaking secret auth token
            HttpResponseMessage healthResp = http.GetAsync(vcam.Status.HealthUrl).GetAwaiter().GetResult();
            Assert.That(healthResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            string healthBody = healthResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert.That(healthBody, Does.Contain("\"ok\":true"));
            Assert.That(healthBody, Does.Not.Contain(vcam.Status.AuthToken));

            // 2. /obs.html rejects missing, wrong, and malformed %-escape tokens with 403, rejects POST with 405, succeeds with valid token
            string baseOrigin = $"http://127.0.0.1:{vcam.Status.Port}";
            Assert.That(http.GetAsync($"{baseOrigin}/obs.html").GetAwaiter().GetResult().StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(http.GetAsync($"{baseOrigin}/obs.html?token=wrongtoken").GetAwaiter().GetResult().StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(http.GetAsync($"{baseOrigin}/obs.html?token=%ZZ").GetAwaiter().GetResult().StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            using (var postReq = new HttpRequestMessage(HttpMethod.Post, $"{baseOrigin}/health"))
            {
                Assert.That(http.SendAsync(postReq).GetAwaiter().GetResult().StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            }
            HttpResponseMessage obsOk = http.GetAsync(vcam.Status.ObsBrowserSourceUrl).GetAwaiter().GetResult();
            Assert.That(obsOk.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            string obsHtml = obsOk.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert.That(obsHtml, Does.Contain("/stream.mjpg?token="));

            // 2b. Slowloris partial header client must NOT block concurrent healthy requests
            using (var slowClient = new TcpClient())
            {
                slowClient.Connect(IPAddress.Loopback, vcam.Status.Port);
                byte[] partial = Encoding.ASCII.GetBytes("GET /health");
                slowClient.GetStream().Write(partial, 0, partial.Length);
                Assert.That(http.GetAsync(vcam.Status.HealthUrl).GetAwaiter().GetResult().StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            // 3. /stream.mjpg rejects missing & wrong token with 403, returns valid multipart JPEG with valid token
            Assert.That(http.GetAsync($"{baseOrigin}/stream.mjpg").GetAwaiter().GetResult().StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(http.GetAsync($"{baseOrigin}/stream.mjpg?token=bad").GetAwaiter().GetResult().StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            HttpResponseMessage mjpgResp = http.GetAsync($"{vcam.Status.MjpegStreamUrl}&once=1").GetAwaiter().GetResult();
            Assert.That(mjpgResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(mjpgResp.Content.Headers.ContentType.ToString(), Does.Contain("multipart/x-mixed-replace"));
            byte[] mjpgBytes = mjpgResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            int soi = FindJpegStart(mjpgBytes);
            int eoi = FindJpegEnd(mjpgBytes, soi);
            Assert.That(soi, Is.GreaterThanOrEqualTo(0), "MJPEG response must contain JPEG SOI (FF D8).");
            Assert.That(eoi, Is.GreaterThan(soi), "MJPEG response must contain JPEG EOI (FF D9).");
            var jpegBytes = new byte[eoi - soi + 2];
            Buffer.BlockCopy(mjpgBytes, soi, jpegBytes, 0, jpegBytes.Length);
            var decoded = Track(new Texture2D(2, 2, TextureFormat.RGB24, false));
            Assert.That(decoded.LoadImage(jpegBytes), Is.True);
            Assert.That(decoded.width, Is.EqualTo(64));
            Assert.That(decoded.height, Is.EqualTo(36));

            // 4. TransparentAlpha mode serves RGBA PNG on /frame.png?token=...
            vcam.SetBackgroundMode(CleanCaptureBackgroundMode.TransparentAlpha);
            HttpResponseMessage pngResp = http.GetAsync($"{baseOrigin}/frame.png?token={vcam.Status.AuthToken}").GetAwaiter().GetResult();
            Assert.That(pngResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            byte[] pngBytes = pngResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            var alphaTex = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            Assert.That(alphaTex.LoadImage(pngBytes), Is.True);
            Assert.That(alphaTex.GetPixel(0, 0).a, Is.LessThan(0.02f));

            // 4b. Re-starting with EnableDeviceBridge toggled on -> off cleanly stops secondary sink
            Assert.That(vcam.Start(new VirtualCameraConfig { Width = 64, Height = 36, TargetFps = 20, EnableDeviceBridge = true }, probeDeviceBridge: false), Is.True);
            Assert.That(secondarySink.IsActive, Is.True);
            Assert.That(vcam.Start(new VirtualCameraConfig { Width = 64, Height = 36, TargetFps = 20, EnableDeviceBridge = false }, probeDeviceBridge: false), Is.True);
            Assert.That(secondarySink.IsActive, Is.False);
            Assert.That(secondarySink.StopCount, Is.GreaterThanOrEqualTo(1));

            // 5. Clean shutdown stops listener
            int oldPort = vcam.Status.Port;
            vcam.Stop();
            Assert.That(vcam.IsRunning, Is.False);
            Assert.Throws<HttpRequestException>(() =>
            {
                using var probeHttp = new HttpClient { Timeout = TimeSpan.FromMilliseconds(500) };
                probeHttp.GetAsync($"http://127.0.0.1:{oldPort}/health").GetAwaiter().GetResult();
            });
        }

        [Test]
        public void CreatorModPackService_SecurityHardeningVoicePresetInvariantsSerializerAndSyncMerge_Pass()
        {
            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, cryptoProvider: null, clock: clock, eventBus: bus);

            var backdropGo = Track(new GameObject("ModPackBackdrop"));
            var backdrop = backdropGo.AddComponent<MiyukiBackdropController>();
            var bridgeGo = Track(new GameObject("ModPackBridge"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            typeof(MiyukiUnityBridge).GetField("backdropController", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(bridge, backdrop);

            using var modSvc = new CreatorModPackService(repo, bridge, singingService: null, eventBus: bus, clock: clock);

            // 1. Reject zip-slip path traversal
            string slipZip = Path.Combine(_tempDir, "zipslip.miyukipack");
            CreateZip(slipZip, new[]
            {
                ("pack.json", Encoding.UTF8.GetBytes("{\"packId\":\"evil_slip\",\"name\":\"Slip\"}")),
                ("../escape.json", Encoding.UTF8.GetBytes("{}"))
            });
            Assert.That(modSvc.ImportPack(slipZip, out _, out string slipErr), Is.False);
            Assert.That(slipErr, Does.Contain("Zip-slip").Or.Contain("traversal"));
            Assert.That(File.Exists(Path.Combine(modSvc.ModPacksRootDirectory, "escape.json")), Is.False);

            // 2. Reject disallowed executable extension
            string exeZip = Path.Combine(_tempDir, "bad_ext.miyukipack");
            CreateZip(exeZip, new[]
            {
                ("pack.json", Encoding.UTF8.GetBytes("{\"packId\":\"bad_ext\",\"name\":\"Bad\"}")),
                ("payload.exe", new byte[] { 0x4D, 0x5A, 0x90, 0x00 })
            });
            Assert.That(modSvc.ImportPack(exeZip, out _, out string extErr), Is.False);
            Assert.That(extErr, Does.Contain("Disallowed"));

            // 3. Reject > 256 entries
            string hugeCountZip = Path.Combine(_tempDir, "too_many.zip");
            var manyEntries = new List<(string, byte[])>(258);
            for (int i = 0; i < 257; i++) manyEntries.Add(($"f_{i:000}.json", Encoding.UTF8.GetBytes("{}")));
            CreateZip(hugeCountZip, manyEntries);
            Assert.That(modSvc.ImportPack(hugeCountZip, out _, out string cntErr), Is.False);
            Assert.That(cntErr, Does.Contain("256"));

            // 4. Reject invalid packId regex, duplicate entries, oversized pack.json (> 2 MB), and real > 150 MB zip bomb
            string badIdZip = Path.Combine(_tempDir, "bad_id.miyukipack");
            CreateZip(badIdZip, new[]
            {
                ("pack.json", Encoding.UTF8.GetBytes("{\"packId\":\"../bad id!\",\"name\":\"BadId\"}"))
            });
            Assert.That(modSvc.ImportPack(badIdZip, out _, out string idErr), Is.False);
            Assert.That(idErr, Does.Contain("Invalid packId"));

            string dupZip = Path.Combine(_tempDir, "dup_entry.miyukipack");
            CreateZip(dupZip, new[]
            {
                ("pack.json", Encoding.UTF8.GetBytes("{\"packId\":\"dup_pack\",\"name\":\"A\"}")),
                ("PACK.JSON", Encoding.UTF8.GetBytes("{\"packId\":\"dup_pack\",\"name\":\"B\"}"))
            });
            Assert.That(modSvc.ImportPack(dupZip, out _, out string dupErr), Is.False);
            Assert.That(dupErr, Does.Contain("Duplicate"));

            string hugeManifestZip = Path.Combine(_tempDir, "huge_manifest.miyukipack");
            CreateZip(hugeManifestZip, new[]
            {
                ("pack.json", new byte[CreatorModPackService.MaxManifestBytes + 64])
            });
            Assert.That(modSvc.ImportPack(hugeManifestZip, out _, out string manifestSizeErr), Is.False);
            Assert.That(manifestSizeErr, Does.Contain("limit"));

            string zipBombPath = Path.Combine(_tempDir, "zip_bomb.miyukipack");
            CreateZeroZipBomb(zipBombPath, CreatorModPackService.MaxDecompressedBytes + (1024L * 1024L));
            Assert.That(modSvc.ImportPack(zipBombPath, out _, out string bombErr), Is.False);
            Assert.That(bombErr, Does.Contain("exceeds").Or.Contain("exceeded"));

            // 4b. Real Windows NTFS directory junction must be detected on BOTH the junction dir itself AND nonexistent child paths
            string junctionTarget = Path.Combine(_tempDir, "junction_target");
            string junctionLink = Path.Combine(_tempDir, "junction_link");
            Directory.CreateDirectory(junctionTarget);
            File.WriteAllText(Path.Combine(junctionTarget, "pack.json"), "{\"packId\":\"junc_pack\",\"name\":\"Junction\"}");
            if (TryCreateNtfsJunction(junctionLink, junctionTarget))
            {
                try
                {
                    Assert.That(CreatorModPackService.HasReparsePointInPath(junctionLink), Is.True,
                        "HasReparsePointInPath MUST detect a directory junction itself.");
                    Assert.That(CreatorModPackService.HasReparsePointInPath(Path.Combine(junctionLink, "missing_sub", "pack.json")), Is.True,
                        "HasReparsePointInPath MUST detect ancestor junctions even when intermediate dirs do not exist.");
                    Assert.That(modSvc.ImportPack(Path.Combine(junctionLink, "pack.json"), out _, out string juncErr), Is.False);
                    Assert.That(juncErr, Does.Contain("reparse"));
                }
                finally
                {
                    if (Directory.Exists(junctionLink)) Directory.Delete(junctionLink, recursive: false);
                }
            }

            // 4c. Explicit "kind": "Bundle" with only voicePresetId must NOT be overridden to "VoicePack"
            string explicitBundleZip = Path.Combine(_tempDir, "explicit_bundle.miyukipack");
            CreateZip(explicitBundleZip, new[]
            {
                ("pack.json", Encoding.UTF8.GetBytes("{\"packId\":\"explicit_bundle\",\"name\":\"Explicit Bundle\",\"kind\":\"Bundle\",\"voicePresetId\":\"bundle_v1\"}"))
            });
            Assert.That(modSvc.ImportPack(explicitBundleZip, out ModPackSummaryDto bundleSum, out string bundleErr), Is.True, bundleErr);
            Assert.That(bundleSum.kind, Is.EqualTo("Bundle"));
            Assert.That(modSvc.RemovePack("explicit_bundle"), Is.True);

            // 5. Valid .miyukipack with custom VoicePreset + .splat room
            byte[] validSplat = BuildSingleSplatBytes();
            string manifestJson =
                "{\"packId\":\"winter_sakura_pack\",\"name\":\"Winter Sakura Pack\",\"author\":\"Miyuki Lab\",\"version\":\"1.2.0\"," +
                "\"kind\":\"Bundle\",\"voicePresetId\":\"sakura_crystal_en\",\"voicePresetDisplayName\":\"Sakura Crystal\"," +
                "\"voiceLanguage\":\"en\",\"splatRoomFile\":\"rooms/sakura.splat\"}";
            string validZip = Path.Combine(_tempDir, "winter_sakura.miyukipack");
            CreateZip(validZip, new[]
            {
                ("pack.json", Encoding.UTF8.GetBytes(manifestJson)),
                ("rooms/sakura.splat", validSplat)
            });

            Assert.That(modSvc.ImportPack(validZip, out ModPackSummaryDto summary, out string okErr), Is.True, okErr);
            Assert.That(summary.packId, Is.EqualTo("winter_sakura_pack"));
            Assert.That(summary.kind, Is.EqualTo("Bundle"));
            Assert.That(summary.voicePresetId, Is.EqualTo("sakura_crystal_en"));
            Assert.That(summary.entryCount, Is.EqualTo(2));
            Assert.That(summary.contentHash.Length, Is.EqualTo(64));

            // Dynamic voice preset works while ALL static VoiceProsodyMapper invariants stay untouched!
            Assert.That(VoiceProsodyMapper.GetAllEnglishPresets().Count, Is.EqualTo(6));
            Assert.That(VoiceProsodyMapper.RealisticEnglishPresets.Count, Is.EqualTo(3));
            Assert.That(VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, "evil_voice"), Is.EqualTo("miyuki_graceful"));
            Assert.That(VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, "sakura_crystal_en"), Is.EqualTo("sakura_crystal_en"));
            Assert.That(VoiceProsodyMapper.TryGetCustomVoicePreset("sakura_crystal_en", out VoicePresetDescriptor desc), Is.True);
            Assert.That(desc.DisplayName, Is.EqualTo("Sakura Crystal"));

            // Splat room auto-registered, loaded on bridge, AND persisted as Gaussian Splat Room so ApplyPack survives refresh
            Assert.That(modSvc.TryGetRegisteredSplatRoomPath("winter_sakura_pack", out string regSplat), Is.True);
            Assert.That(File.Exists(regSplat), Is.True);
            Assert.That(backdrop.ActiveGaussianSplatRenderer, Is.Not.Null);
            Assert.That(backdrop.ActiveGaussianSplatRenderer.SplatCount, Is.EqualTo(1));
            Assert.That(repo.LoadCompanionSettings().backdropPreset, Is.EqualTo("Gaussian Splat Room"));

            // ApplyPack applies both custom voice preset & Gaussian Splat Room persistently, and survives startup PreRegister
            Assert.That(modSvc.ApplyPack("winter_sakura_pack", out string applyMsg), Is.True, applyMsg);
            Assert.That(repo.LoadDesktopSettings().englishVoicePreset, Is.EqualTo("sakura_crystal_en"));
            VoiceProsodyMapper.ClearCustomVoicePresets();
            CreatorModPackService.PreRegisterInstalledVoicePresets(repo);
            Assert.That(repo.LoadDesktopSettings().englishVoicePreset, Is.EqualTo("sakura_crystal_en"),
                "PreRegisterInstalledVoicePresets must preserve custom voice preset across restart.");

            // DPAPI storage & CompanionBackupSerializer exact 9-field round-trip
            CompanionBackupBundleDto exported = repo.ExportBackupBundle();
            Assert.That(exported.creatorPacks.Count, Is.EqualTo(1));
            string backupJson = CompanionBackupSerializer.ExportJson(exported);
            Assert.That(backupJson, Does.Contain("\"creatorPacks\""));
            Assert.That(CompanionBackupSerializer.TryImportJson(backupJson, out CompanionBackupBundleDto imported, out string impErr), Is.True, impErr);
            Assert.That(imported.creatorPacks.Count, Is.EqualTo(1));
            Assert.That(imported.creatorPacks[0].packId, Is.EqualTo("winter_sakura_pack"));
            Assert.That(imported.creatorPacks[0].voicePresetId, Is.EqualTo("sakura_crystal_en"));
            Assert.That(imported.creatorPacks[0].contentHash, Is.EqualTo(summary.contentHash));

            // LanSyncMergeEngine.MergeModPacks: cap 32, dedup by packId + fallback contentHash, newest installedAtMs wins
            var localPacks = new List<ModPackSummaryDto>
            {
                new ModPackSummaryDto { packId = "pack_a", name = "Old A", kind = "VoicePack", contentHash = "hash_a", installedAtMs = 1000 },
                new ModPackSummaryDto { packId = "pack_dup_hash", name = "Local Hash", kind = "SplatRoom", contentHash = "shared_hash", installedAtMs = 2000 }
            };
            var remotePacks = new List<ModPackSummaryDto>
            {
                new ModPackSummaryDto { packId = "pack_a", name = "New A", kind = "VoicePack", contentHash = "hash_a2", installedAtMs = 5000 },
                new ModPackSummaryDto { packId = "pack_renamed", name = "Remote Newer Hash", kind = "SplatRoom", contentHash = "shared_hash", installedAtMs = 4000 }
            };
            for (int i = 0; i < 36; i++)
            {
                remotePacks.Add(new ModPackSummaryDto
                {
                    packId = $"extra_{i:00}",
                    name = $"Extra {i}",
                    kind = "DancePack",
                    contentHash = $"h_{i:00}",
                    installedAtMs = 100 + i
                });
            }

            List<ModPackSummaryDto> merged = LanSyncMergeEngine.MergeModPacks(localPacks, remotePacks);
            Assert.That(merged.Count, Is.EqualTo(32), "MergeModPacks must cap at 32 entries.");
            Assert.That(merged[0].packId, Is.EqualTo("pack_a"));
            Assert.That(merged[0].name, Is.EqualTo("New A"), "Newest installedAtMs must win on packId collision.");
            Assert.That(merged[1].packId, Is.EqualTo("pack_renamed"), "Newest installedAtMs must win on contentHash fallback collision.");
            Assert.That(merged.Exists(p => p.packId == "pack_dup_hash"), Is.False);

            // Standalone pack.json import + Apply + RemovePack cleanup (including resetting active voice preset in storage)
            string standaloneJson = Path.Combine(_tempDir, "pack.json");
            File.WriteAllText(standaloneJson, "{\"packId\":\"solo_manifest\",\"name\":\"Solo Voice\",\"kind\":\"VoicePack\",\"voicePresetId\":\"solo_v1\"}");
            Assert.That(modSvc.ImportPack(standaloneJson, out ModPackSummaryDto soloSummary, out string soloErr), Is.True, soloErr);
            Assert.That(soloSummary.packId, Is.EqualTo("solo_manifest"));
            Assert.That(VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, "solo_v1"), Is.EqualTo("solo_v1"));
            Assert.That(modSvc.ApplyPack("solo_manifest", out _), Is.True);
            Assert.That(repo.LoadDesktopSettings().englishVoicePreset, Is.EqualTo("solo_v1"));

            Assert.That(modSvc.RemovePack("solo_manifest"), Is.True);
            Assert.That(VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, "solo_v1"), Is.EqualTo("miyuki_graceful"));
            Assert.That(repo.LoadDesktopSettings().englishVoicePreset, Is.EqualTo("miyuki_graceful"));
            Assert.That(modSvc.TryGetPackDirectory("solo_manifest", out _), Is.False);
        }

        [Test]
        public void DesktopUi_Release30DControlsAndTab3_BindCleanlyWith15Controllers()
        {
            var camGo = Track(new GameObject("R30DUiTestCam"));
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, cryptoProvider: null, clock: clock, eventBus: bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            using var vcam = new VirtualCameraOutputService(
                bridge: null,
                eventBus: bus,
                frameCaptureOverride: (w, h, bg) => new byte[w * h * (bg == CleanCaptureBackgroundMode.TransparentAlpha ? 4 : 3)],
                probeOverride: () => new VirtualCameraBridgeProbeResult { Available = false, Detail = "Test zero-driver" });
            using var modSvc = new CreatorModPackService(repo, bridge: null, singingService: null, eventBus: bus, clock: clock);
            using var singing = new MiyukiSingingService(bridge: null, soundscapeMixer: null, voiceManager: null, eventBus: bus);
            using var duplex = new FullDuplexVoiceService(
                bridge: null,
                voiceManager: null,
                pttController: null,
                sttProvider: new FakeSttProvider(),
                chatDispatcherResolver: () => new FakeChatDispatcher(),
                eventBus: bus,
                audioCaptureOverride: new FakeFullDuplexCapture());

            ctx.RegisterService(vcam);
            ctx.RegisterService(modSvc);
            ctx.RegisterService(singing);
            ctx.RegisterService(duplex);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                DesktopUiView view = ui.View;
                Assert.That(view.Release30DView, Is.Not.Null);
                Assert.That(view.EnvRoomStageButtons.ContainsKey("Gaussian Splat Room"), Is.True);
                Assert.That(view.BackdropPresetButtons.ContainsKey("Gaussian Splat Room"), Is.True);

                ui.OpenCreativeStudioModal(3);
                Assert.That(view.Release30DView.TabBroadcastBody.activeSelf, Is.True);
                Assert.That(view.CreativeStudioView.TabMvBody.activeSelf, Is.False);
                TMPro.TextMeshProUGUI tab3Lbl = view.Release30DView.TabBroadcastButton.GetComponentInChildren<TMPro.TextMeshProUGUI>();
                Assert.That(tab3Lbl != null ? tab3Lbl.text : string.Empty, Is.EqualTo("Broadcast & Packs"));

                view.Release30DView.VcamToggleButton.onClick.Invoke();
                Assert.That(vcam.IsRunning, Is.True);
                Assert.That(view.Release30DView.VcamUrlInput.text, Does.Contain("/obs.html?token="));
                view.Release30DView.VcamToggleButton.onClick.Invoke();
                Assert.That(vcam.IsRunning, Is.False);

                ui.OpenPlaylistModal();
                view.Release30DView.SingingToggleButton.onClick.Invoke();
                Assert.That(singing.IsSinging, Is.True);
                Assert.That(view.Release30DView.SingingToggleLabel.text, Is.EqualTo("Stop"));
                view.Release30DView.SingingToggleButton.onClick.Invoke();
                Assert.That(singing.IsSinging, Is.False);

                ui.OpenSettingsDrawer(2);
                view.Release30DView.FullDuplexToggle.isOn = true;
                Assert.That(duplex.IsEnabled, Is.True);
                view.Release30DView.FullDuplexToggle.isOn = false;
                Assert.That(duplex.IsEnabled, Is.False);

                // Custom Mod Pack voice preset is reachable via Settings VoicePresetButton cycle without mutating static counts
                Assert.That(VoiceProsodyMapper.RegisterCustomVoicePreset(
                    new VoicePresetDescriptor("ui_cycle_custom", "UI Cycle Custom", VoiceLanguage.English)), Is.True);
                Assert.That(VoiceProsodyMapper.GetAllEnglishPresets().Count, Is.EqualTo(6));
                bool reachedCustomPreset = false;
                for (int step = 0; step < 5; step++)
                {
                    view.VoicePresetButton.onClick.Invoke();
                    if (string.Equals(repo.LoadDesktopSettings().englishVoicePreset, "ui_cycle_custom", StringComparison.OrdinalIgnoreCase))
                    {
                        reachedCustomPreset = true;
                        break;
                    }
                }
                Assert.That(reachedCustomPreset, Is.True, "Settings VoicePresetButton must cycle through registered Creator Mod Pack voice presets.");
                VoiceProsodyMapper.UnregisterCustomVoicePreset("ui_cycle_custom");
            }
            finally
            {
                ui.Shutdown();
            }
        }

        [Test]
        public void FullDuplexVoiceService_Round3PersistenceSeatedNodsAndAdaptiveNoiseFloor()
        {
            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, cryptoProvider: null, clock: clock, eventBus: bus);

            // 1. DesktopSettingsDto persists full-duplex mic, barge-in multiplier, and back-channel toggle
            DesktopSettingsDto settings = repo.LoadDesktopSettings();
            settings.fullDuplexMicDevice = "BackupUsbMic";
            settings.fullDuplexBargeInMultiplier = 4.25f;
            settings.fullDuplexBackChannelEnabled = false;
            repo.SaveDesktopSettings(settings);

            DesktopSettingsDto reloaded = repo.LoadDesktopSettings();
            Assert.That(reloaded.fullDuplexMicDevice, Is.EqualTo("BackupUsbMic"));
            Assert.That(reloaded.fullDuplexBargeInMultiplier, Is.EqualTo(4.25f).Within(1e-3f));
            Assert.That(reloaded.fullDuplexBackChannelEnabled, Is.False);

            CompanionBackupBundleDto exported = repo.ExportBackupBundle();
            string json = CompanionBackupSerializer.ExportJson(exported, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto imported, out string err), Is.True, err);
            Assert.That(imported.desktopSettings.fullDuplexMicDevice, Is.EqualTo("BackupUsbMic"));
            Assert.That(imported.desktopSettings.fullDuplexBargeInMultiplier, Is.EqualTo(4.25f).Within(1e-3f));
            Assert.That(imported.desktopSettings.fullDuplexBackChannelEnabled, Is.False);

            // 2. ApplySettings + seated nods allowed on Seated_Idle_Breathe / Seated_Chat_Listen, blocked in AsmrHeadRest
            var bridgeGo = Track(new GameObject("FullDuplexRound3Bridge"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var activity = bridgeGo.AddComponent<MiyukiActivityController>();
            bridge.ResolveReferences();

            var capture = new FakeFullDuplexCapture();
            var stt = new FakeSttProvider();
            var chat = new FakeChatDispatcher();
            using var svc = new FullDuplexVoiceService(
                bridge,
                voiceManager: null,
                pttController: null,
                sttProvider: stt,
                chatDispatcherResolver: () => chat,
                eventBus: bus,
                audioCaptureOverride: capture);

            svc.ApplySettings(reloaded);
            Assert.That(svc.State.BargeInMultiplier, Is.EqualTo(4.25f).Within(1e-3f));
            Assert.That(svc.State.BackChannelEnabled, Is.False);

            reloaded.fullDuplexBackChannelEnabled = true;
            svc.ApplySettings(reloaded);
            svc.ConfigureVad(vadThreshold: 0.025f, bargeInMultiplier: 3.0f, hangoverMs: 400);
            Assert.That(svc.Start("BackupUsbMic"), Is.True);
            Assert.That(capture.ActiveDeviceName, Is.EqualTo("BackupUsbMic"));

            // Seated gesture allows subtle listening nod
            bridge.SetGesture("Seated_Idle_Breathe", 0f);
            capture.EnqueueToneWindows(95, amplitude: 0.14f, freqHz: 380f);
            svc.Tick(0.05f);
            Assert.That(svc.State.BackChannelCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(bridge.CurrentGesture, Is.EqualTo("Nod"));

            capture.EnqueueSilenceWindows(22);
            svc.Tick(0.05f);

            // Option 1 ASMR Head-Rest blocks back-channel nod and preserves Desk_HeadRest_ASMR_Loop
            int countBeforeAsmr = svc.State.BackChannelCount;
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest);
            bridge.SetGesture("Desk_HeadRest_ASMR_Loop", 0f);
            capture.EnqueueToneWindows(95, amplitude: 0.14f, freqHz: 380f);
            svc.Tick(0.05f);
            Assert.That(svc.State.BackChannelCount, Is.EqualTo(countBeforeAsmr));
            Assert.That(bridge.CurrentGesture, Is.EqualTo("Desk_HeadRest_ASMR_Loop"));

            capture.EnqueueSilenceWindows(22);
            svc.Tick(0.05f);

            // 3. Adaptive ambient noise floor tracks steady room hum, raising EffectiveVadThreshold above base VadThreshold
            activity.SetActivity(MiyukiActivityState.SeatedIdle);
            capture.EnqueueToneWindows(50, amplitude: 0.024f, freqHz: 120f); // RMS ~0.017 < base 0.025
            svc.Tick(0.05f);
            Assert.That(svc.AmbientNoiseFloorRms, Is.GreaterThan(0.011f));
            Assert.That(svc.EffectiveVadThreshold, Is.GreaterThan(svc.State.VadThreshold));

            // High-frequency Nyquist hiss must NOT trigger speech onset
            float[] nyquist = new float[FullDuplexVoiceService.WindowSamples * 6];
            for (int i = 0; i < nyquist.Length; i++) nyquist[i] = (i % 2 == 0) ? 0.08f : -0.08f;
            capture.EnqueueRawSamples(nyquist);
            svc.Tick(0.05f);
            Assert.That(svc.IsUserSpeaking, Is.False);
        }

        [Test]
        public void MiyukiSingingService_Round3LrcImportAutoSelectNextLyricAndUiWiring()
        {
            var camGo = Track(new GameObject("SingingRound3Cam"));
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var bridgeGo = Track(new GameObject("SingingRound3Bridge"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            bridge.ResolveReferences();

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, cryptoProvider: null, clock: clock, eventBus: bus);
            using var singing = new MiyukiSingingService(bridge, soundscapeMixer: null, voiceManager: null, eventBus: bus);

            // 1. Warmer formant synthesis produces clean bounded finite PCM
            SingingSynthesisResult synth = FormantSingingSynthesisBackend.SynthesizeOfflineFormantVocal(singing.Songs[0]);
            Assert.That(synth.Success, Is.True);
            float rms = WavPcmParser.ComputeRms(synth.Samples);
            Assert.That(rms, Is.GreaterThan(0.04f).And.LessThan(0.85f));

            // 2. LoadCustomLyricOrTimelineFile sets LastImportedSongId, auto-selects it, and populates Current + Next lyric lines
            string lrcPath = Path.Combine(_tempDir, "starlight_duet.lrc");
            File.WriteAllText(lrcPath, "[00:00.00] First shimmering verse\n[00:03.00] Second moonlit line\n");
            Assert.That(singing.LoadCustomLyricOrTimelineFile(lrcPath), Is.True);
            Assert.That(string.IsNullOrEmpty(singing.LastImportedSongId), Is.False);
            Assert.That(singing.State.ActiveSongId, Is.EqualTo(singing.LastImportedSongId));

            Assert.That(singing.StartSinging(singing.LastImportedSongId, syncBackingTrack: false), Is.True);
            singing.Tick(0.15f);
            Assert.That(singing.State.CurrentLyricLine, Is.EqualTo("First shimmering verse"));
            Assert.That(singing.State.NextLyricLine, Is.EqualTo("Second moonlit line"));

            // 3. Playlist modal exposes + .lrc button and dimmed NextLyricLine text
            var ctx = new CompanionContext(clock, bus, bridge);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService(singing);
            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                ui.OpenPlaylistModal();
                Assert.That(ui.View.Release30DView.SingingImportLrcButton, Is.Not.Null);
                Assert.That(ui.View.Release30DView.SingingNextLyricLineText, Is.Not.Null);
                Assert.That(ui.View.Release30DView.SingingNextLyricLineText.text, Does.Contain("Second moonlit line"));
            }
            finally
            {
                ui.Shutdown();
            }
        }

        private static void CreateZip(string path, IEnumerable<(string name, byte[] data)> entries)
        {
            if (File.Exists(path)) File.Delete(path);
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Create);
            foreach (var (name, data) in entries)
            {
                ZipArchiveEntry e = archive.CreateEntry(name, System.IO.Compression.CompressionLevel.Fastest);
                using Stream s = e.Open();
                s.Write(data, 0, data.Length);
            }
        }

        private static void CreateZeroZipBomb(string path, long totalUncompressedBytes)
        {
            if (File.Exists(path)) File.Delete(path);
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Create);
            ZipArchiveEntry e = archive.CreateEntry("bomb.json", System.IO.Compression.CompressionLevel.Optimal);
            using Stream s = e.Open();
            var zeros = new byte[1024 * 1024];
            long remaining = totalUncompressedBytes;
            while (remaining > 0)
            {
                int chunk = (int)Math.Min(zeros.Length, remaining);
                s.Write(zeros, 0, chunk);
                remaining -= chunk;
            }
        }

        private static bool TryCreateNtfsJunction(string junctionPath, string targetDir)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                psi.ArgumentList.Add("/c");
                psi.ArgumentList.Add("mklink");
                psi.ArgumentList.Add("/J");
                psi.ArgumentList.Add(junctionPath);
                psi.ArgumentList.Add(targetDir);
                using System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi);
                if (p == null) return false;
                p.WaitForExit(3000);
                return p.ExitCode == 0 && Directory.Exists(junctionPath);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static byte[] BuildSingleSplatBytes()
        {
            using var ms = new MemoryStream(32);
            using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
            bw.Write(0f); bw.Write(1.2f); bw.Write(-2.0f);
            bw.Write(0.2f); bw.Write(0.2f); bw.Write(0.2f);
            bw.Write((byte)250); bw.Write((byte)180); bw.Write((byte)210); bw.Write((byte)255);
            bw.Write((byte)255); bw.Write((byte)128); bw.Write((byte)128); bw.Write((byte)128);
            bw.Flush();
            return ms.ToArray();
        }

        private static int FindJpegStart(byte[] data)
        {
            for (int i = 0; i < data.Length - 1; i++)
            {
                if (data[i] == 0xFF && data[i + 1] == 0xD8) return i;
            }
            return -1;
        }

        private static int FindJpegEnd(byte[] data, int start)
        {
            if (start < 0) return -1;
            for (int i = start + 2; i < data.Length - 1; i++)
            {
                if (data[i] == 0xFF && data[i + 1] == 0xD9) return i;
            }
            return -1;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopU9SingingV2Tests
    {
        private string _tempDir;
        private readonly List<UnityEngine.Object> _tracked = new List<UnityEngine.Object>();

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            if (obj != null) _tracked.Add(obj);
            return obj;
        }

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU9Test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _tracked.Count - 1; i >= 0; i--)
            {
                if (_tracked[i] != null) UnityEngine.Object.DestroyImmediate(_tracked[i]);
            }
            _tracked.Clear();
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private sealed class TrackingVramScheduler : IGpuVramBudgetScheduler
        {
            public int Slot3AcquireCount { get; private set; }
            public int Slot3ReleaseCount { get; private set; }
            public float LastSlot3EstimatedGb { get; private set; }
            public string LastSlot3OwnerTag { get; private set; } = string.Empty;

            public VramProfileKind ConfiguredProfile => VramProfileKind.Desktop12Gb;
            public VramProfileSpec ActiveProfile => VramProfileCatalog.Desktop12Gb;
            public bool PromptPrefixCacheEnabled { get; set; } = true;
            public void ConfigureProfile(VramProfileKind profile, int detectedSystemVramMb = 0) { }
            public Task<IVramLease> AcquireSlot2BrainAsync(string ownerTag, VramLeasePriority priority, string modelId = null, string personaCacheSlotId = "chat", string stablePrefixKey = null, float estimatedGb = 0f, CancellationToken ct = default)
                => Task.FromResult<IVramLease>(new FakeLease(this, VramSlotKind.UnifiedBrain, ownerTag, estimatedGb));

            public Task<IVramLease> AcquireSlot3BurstAsync(string ownerTag, float estimatedGb = 0f, VramLeasePriority priority = VramLeasePriority.High, CancellationToken ct = default)
            {
                Slot3AcquireCount++;
                LastSlot3EstimatedGb = estimatedGb;
                LastSlot3OwnerTag = ownerTag ?? string.Empty;
                return Task.FromResult<IVramLease>(new FakeLease(this, VramSlotKind.TransientBurst, ownerTag, estimatedGb));
            }

            public Task<bool> UnloadSlot2BrainAsync(string reason = "Manual unload", CancellationToken ct = default) => Task.FromResult(true);
            public void RegisterSlot2UnloadHandler(Func<string, CancellationToken, Task<bool>> unloadHandler) { }
            public VramBudgetSnapshot GetSnapshot() => null;
            public void Dispose() { }

            private sealed class FakeLease : IVramLease
            {
                private readonly TrackingVramScheduler _owner;
                public FakeLease(TrackingVramScheduler owner, VramSlotKind kind, string tag, float gb)
                {
                    _owner = owner;
                    SlotKind = kind;
                    OwnerTag = tag ?? string.Empty;
                    EstimatedGb = gb;
                }
                public string LeaseId => "test_lease";
                public VramSlotKind SlotKind { get; }
                public string OwnerTag { get; }
                public string ModelId => string.Empty;
                public float EstimatedGb { get; }
                public VramLeasePriority Priority => VramLeasePriority.High;
                public bool WasPrefixCacheHit => false;
                public bool WasReloadedFromHostRam => false;
                public bool IsReleased { get; private set; }
                public void Release()
                {
                    if (IsReleased) return;
                    IsReleased = true;
                    if (SlotKind == VramSlotKind.TransientBurst) _owner.Slot3ReleaseCount++;
                }
                public void Dispose() => Release();
            }
        }

        private sealed class FakeLoopbackSingingBackend : ISingingSynthesisBackend
        {
            public int CallCount { get; private set; }
            public string LastUrl { get; private set; } = string.Empty;

            public Task<SingingSynthesisResult> SynthesizeAsync(SingingSongPreset song, string loopbackEndpointUrl, CancellationToken ct)
            {
                CallCount++;
                LastUrl = loopbackEndpointUrl ?? string.Empty;
                var samples = new float[24000];
                for (int i = 0; i < samples.Length; i++)
                {
                    samples[i] = 0.25f * MathF.Sin(2f * MathF.PI * 440f * i / 24000f);
                }
                return Task.FromResult(new SingingSynthesisResult
                {
                    Success = true,
                    Samples = samples,
                    SampleRate = 24000,
                    Channels = 1,
                    Timeline = FormantSingingSynthesisBackend.BuildVisemeTimeline(song),
                    UsedExternalBackend = true,
                    Detail = "Fake Loopback Neural SVS"
                });
            }
        }

        private static string LocateGoldenPath()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            return Path.Combine(root, "tests", "golden", "u9_svs2_harmony_vectors.json");
        }

        [Test]
        public void GoldenVectors_HarmonyMidiLayoutsPitchContoursCloningGuardAndDuetCoach_Match1To1()
        {
            string path = LocateGoldenPath();
            Assert.That(File.Exists(path), Is.True, $"Missing golden file: {path}");
            Assert.That(MiniJson.TryDeserialize(File.ReadAllText(path), out object rootObj, out _), Is.True);
            var root = rootObj as Dictionary<string, object>;
            Assert.That(root, Is.Not.Null);

            // 1. Diatonic harmony MIDI vectors
            var harmCases = root["harmonyMidiCases"] as List<object>;
            Assert.That(harmCases, Is.Not.Null.And.Not.Empty);
            foreach (object obj in harmCases)
            {
                var c = (Dictionary<string, object>)obj;
                int lead = Convert.ToInt32(c["leadMidi"]);
                SingingHarmonyInterval iv = SingingV2Solver.ParseInterval(c["interval"].ToString());
                int expectedMezzo = Convert.ToInt32(c["expectedMezzoMidi"]);
                int expectedHigh = Convert.ToInt32(c["expectedHighMidi"]);
                string expectedHighName = c["expectedHighName"].ToString();

                Assert.That(SingingV2Solver.ComputeHarmonyMidiNote(lead, iv, SingingVoicePartRole.HarmonyMezzo), Is.EqualTo(expectedMezzo));
                int high = SingingV2Solver.ComputeHarmonyMidiNote(lead, iv, SingingVoicePartRole.HarmonyHigh);
                Assert.That(high, Is.EqualTo(expectedHigh));
                Assert.That(SingingV2Solver.FormatMidiNoteName(high), Is.EqualTo(expectedHighName));
            }

            // 2. Voice layout pans & formant scales
            var layoutCases = root["voiceLayoutCases"] as List<object>;
            foreach (object obj in layoutCases)
            {
                var c = (Dictionary<string, object>)obj;
                int voices = Convert.ToInt32(c["voices"]);
                var expectedPans = (List<object>)c["expectedPans"];
                var expectedScales = (List<object>)c["expectedFormantScales"];
                SingingVoicePartSpec[] layout = SingingV2Solver.BuildVoicePartLayout(
                    SingingV2Solver.ParseHarmonyMode(voices),
                    SingingTimbrePreset.Natural);
                Assert.That(layout.Length, Is.EqualTo(voices));
                for (int i = 0; i < voices; i++)
                {
                    Assert.That(layout[i].Pan, Is.EqualTo(Convert.ToSingle(expectedPans[i])).Within(1e-3f));
                    Assert.That(layout[i].FormantScale, Is.EqualTo(Convert.ToSingle(expectedScales[i])).Within(1e-3f));
                }
            }

            // 3. Pitch contour vectors (onset scoop, legato portamento, delayed vibrato)
            var pitchCases = root["pitchContourCases"] as List<object>;
            foreach (object obj in pitchCases)
            {
                var c = (Dictionary<string, object>)obj;
                float hz = SingingV2Solver.EvaluateInstantaneousPitchHz(
                    Convert.ToInt32(c["targetMidi"]),
                    Convert.ToInt32(c["prevMidi"]),
                    Convert.ToBoolean(c["isLegato"]),
                    Convert.ToSingle(c["localTimeSec"]),
                    Convert.ToSingle(c["vibratoDepthCents"]),
                    Convert.ToSingle(c["vibratoRateHz"]),
                    Convert.ToSingle(c["vibratoPhaseRad"]),
                    out _,
                    out float vibEnv);
                Assert.That(vibEnv, Is.EqualTo(Convert.ToSingle(c["expectedVibEnv"])).Within(1e-3f));
                if (c.ContainsKey("expectedHz"))
                {
                    Assert.That(hz, Is.EqualTo(Convert.ToSingle(c["expectedHz"])).Within(Convert.ToSingle(c["toleranceHz"])));
                }
                else
                {
                    Assert.That(hz, Is.InRange(Convert.ToSingle(c["expectedHzMin"]), Convert.ToSingle(c["expectedHzMax"])));
                }
            }

            // 4. Score compile EN & JA consonant onsets + pre-phrase breath inhale
            var compileCases = root["scoreCompileCases"] as List<object>;
            foreach (object obj in compileCases)
            {
                var c = (Dictionary<string, object>)obj;
                var notes = new[]
                {
                    new SingingScoreNoteInput(0f, 0.45f, 72, c["vowel"].ToString(), c["syllable"].ToString())
                };
                List<SingingCompiledSlice> slices = SingingScoreCompiler.CompileScore(notes);
                Assert.That(slices.Count, Is.EqualTo(2));
                Assert.That(slices[0].IsConsonantOnset, Is.True);
                Assert.That(slices[0].ConsonantToken, Is.EqualTo(c["expectedConsonantToken"].ToString()));
                Assert.That(slices[1].VowelToken, Is.EqualTo(c["vowel"].ToString()));
            }

            // Pre-phrase breath slice inserted before gaps >= 0.22s
            List<SingingCompiledSlice> breathCompiled = SingingScoreCompiler.CompileScore(new[]
            {
                new SingingScoreNoteInput(0.0f, 0.40f, 72, "aa", "Star"),
                new SingingScoreNoteInput(0.85f, 0.45f, 76, "oh", "Moon")
            });
            Assert.That(breathCompiled.Exists(s => s.IsBreathInhale && (s.EndSeconds - s.StartSeconds) >= 0.11f), Is.True);

            // 5. Duet coach unison & octave-folded baritone vectors
            var duetCases = root["duetCoachCases"] as List<object>;
            foreach (object obj in duetCases)
            {
                var c = (Dictionary<string, object>)obj;
                float inputHz = Convert.ToSingle(c["inputHz"]);
                var pcm = new float[640];
                for (int i = 0; i < pcm.Length; i++) pcm[i] = 0.25f * MathF.Sin(2f * MathF.PI * inputHz * i / 16000f);

                VocalDuetCoachFeedback fb = VocalDuetCoachEvaluator.EvaluateDuetFrame(
                    pcm, 0, pcm.Length, 16000,
                    Convert.ToInt32(c["targetMelodyMidi"]),
                    SingingV2Solver.ParseInterval(c["desiredHarmony"].ToString()),
                    isAsmrActive: false);
                Assert.That(fb.HasVoicedSignal, Is.True);
                Assert.That(MathF.Abs(fb.OctaveFoldedCentsError), Is.LessThanOrEqualTo(Convert.ToSingle(c["maxAbsFoldedCents"])));
                Assert.That(fb.Accuracy01, Is.GreaterThanOrEqualTo(Convert.ToSingle(c["minAccuracy01"])));
                Assert.That(fb.HarmonyTargetMidi, Is.EqualTo(Convert.ToInt32(c["expectedHarmonyMidi"])));
                Assert.That(fb.HarmonyTargetNoteName, Is.EqualTo(c["expectedHarmonyName"].ToString()));
            }

            // 6. Unauthorized voice cloning guard vectors
            var cloneCases = root["voiceCloningGuardCases"] as List<object>;
            foreach (object obj in cloneCases)
            {
                var c = (Dictionary<string, object>)obj;
                var extraRaw = c["extra"] as Dictionary<string, object>;
                var extra = new Dictionary<string, string>();
                if (extraRaw != null)
                {
                    foreach (var kvp in extraRaw) extra[kvp.Key] = kvp.Value?.ToString() ?? string.Empty;
                }
                bool allowed = SingingVoiceProfileGuard.ValidateSynthesisRequest(
                    c["profileId"].ToString(),
                    c["refAudioPath"].ToString(),
                    extra,
                    out _);
                Assert.That(allowed, Is.EqualTo(Convert.ToBoolean(c["expectedAllowed"])), $"Case {c["id"]} failed");
            }

            // 7. Loopback URL sanitizer vectors
            var urlCases = root["loopbackUrlCases"] as List<object>;
            foreach (object obj in urlCases)
            {
                var c = (Dictionary<string, object>)obj;
                string sanitized = SingingV2Solver.SanitizeLoopbackUrl(c["url"].ToString());
                bool isValid = !string.IsNullOrEmpty(sanitized);
                Assert.That(isValid, Is.EqualTo(Convert.ToBoolean(c["expectedValid"])), $"URL case {c["url"]} failed");
            }
        }

        [Test]
        public void SingingV2Synthesizer_SequentialSoloDuoTrio_ProducesBoundedStereoAndCoupledArkit52()
        {
            var notes = new[]
            {
                new SingingScoreNoteInput(0.00f, 0.45f, 72, "aa", "Star"),
                new SingingScoreNoteInput(0.48f, 0.45f, 76, "ih", "light"),
                new SingingScoreNoteInput(1.30f, 0.60f, 81, "oh", "Moon")
            };

            SingingV2SynthesisOutput solo = SingingV2Synthesizer.SynthesizeSequentialHarmony(
                notes, new SingingV2Preferences { harmonyVoices = 1, timbrePreset = "natural" });
            Assert.That(solo.Success, Is.True);
            Assert.That(solo.Channels, Is.EqualTo(1));
            Assert.That(solo.SequentialVoicesRendered, Is.EqualTo(1));
            Assert.That(solo.PeakAmplitude, Is.GreaterThan(0.05f).And.LessThanOrEqualTo(0.88f));

            SingingV2SynthesisOutput trio = SingingV2Synthesizer.SynthesizeSequentialHarmony(
                notes, new SingingV2Preferences { harmonyVoices = 3, harmonyInterval = "third", timbrePreset = "idol_bright" });
            Assert.That(trio.Success, Is.True);
            Assert.That(trio.Channels, Is.EqualTo(2));
            Assert.That(trio.SequentialVoicesRendered, Is.EqualTo(3));
            Assert.That(trio.LeftRms, Is.GreaterThan(0.04f));
            Assert.That(trio.RightRms, Is.GreaterThan(0.04f));
            Assert.That(trio.PeakAmplitude, Is.LessThanOrEqualTo(0.88f));
            for (int i = 0; i < trio.Samples.Length; i += 48)
            {
                Assert.That(float.IsFinite(trio.Samples[i]), Is.True);
                Assert.That(MathF.Abs(trio.Samples[i]), Is.LessThanOrEqualTo(0.88f));
            }

            // ARKit-52 SingingArticulationCoupler: high note (> MIDI 72), breath inhale, and ASMR suppression
            SpeechArticulationFrame baseAa = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, 0.8f);
            SpeechArticulationFrame lowFrame = SingingArticulationCoupler.ApplySingingExpression(in baseAa, 69, 0f, 0f, false, 0f, false);
            SpeechArticulationFrame highFrame = SingingArticulationCoupler.ApplySingingExpression(in baseAa, 81, 0.8f, 1.0f, false, 0f, false);
            Assert.That(highFrame.BrowInnerUp, Is.GreaterThan(lowFrame.BrowInnerUp + 0.18f));
            Assert.That(highFrame.MouthUpperUp, Is.GreaterThan(lowFrame.MouthUpperUp + 0.10f));

            SpeechArticulationFrame breathFrame = SingingArticulationCoupler.ApplySingingExpression(in baseAa, 72, 0f, 0f, true, 0.45f, false);
            Assert.That(breathFrame.BreathInhale, Is.InRange(0.30f, 0.55f));

            SpeechArticulationFrame asmrSuppressed = SingingArticulationCoupler.ApplySingingExpression(in baseAa, 81, 1f, 1f, false, 0f, true);
            Assert.That(asmrSuppressed.IsNearZero(), Is.True, "Option 1 ASMR must suppress all singing articulation.");

            // High-note bilabial closure preservation & NaN pitch contour safety
            SpeechArticulationFrame bilabial = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.Bilabial, 0.85f);
            SpeechArticulationFrame highBilabial = SingingArticulationCoupler.ApplySingingExpression(in bilabial, 81, 0.5f, 0.5f, false, 0f, false);
            Assert.That(highBilabial.MouthClose, Is.GreaterThanOrEqualTo(0.70f));
            Assert.That(highBilabial.JawOpen, Is.LessThan(0.05f), "High-note lift must not pry closed bilabial lips open.");
            float nanSafeHz = SingingV2Solver.EvaluateInstantaneousPitchHz(72, 72, false, float.NaN, 24f, 5.4f, float.NaN, out _, out _);
            Assert.That(float.IsFinite(nanSafeHz) && nanSafeHz > 100f, Is.True);
        }

        [Test]
        public void MiyukiSingingService_OfflineZeroVramTrio_LoopbackSlot3Lease_DuetCoachAndDpapiPersistence_Pass()
        {
            var repo = new DesktopStateRepository(_tempDir);
            var savedPrefs = new SingingV2Preferences
            {
                harmonyVoices = 3,
                harmonyInterval = "fifth",
                timbrePreset = "idol_bright",
                duetCoachOptIn = true,
                duetHarmonyTarget = "fifth",
                loopbackSvsUrl = "https://evil.example.com/clone"
            };
            repo.SaveSingingV2Preferences(savedPrefs);
            SingingV2Preferences reloaded = repo.LoadSingingV2Preferences();
            Assert.That(reloaded.harmonyVoices, Is.EqualTo(3));
            Assert.That(reloaded.harmonyInterval, Is.EqualTo("fifth"));
            Assert.That(reloaded.timbrePreset, Is.EqualTo("idol_bright"));
            Assert.That(reloaded.duetCoachOptIn, Is.True);
            Assert.That(reloaded.loopbackSvsUrl, Is.EqualTo(string.Empty), "Non-loopback URL must be stripped on sanitize.");

            var bridgeGo = Track(new GameObject("U9SingingBridge"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var activity = bridgeGo.AddComponent<MiyukiActivityController>();
            bridge.ResolveReferences();

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var vram = new TrackingVramScheduler();
            var mixer = new MiyukiSoundscapeMixer(Path.Combine(_tempDir, "empty_music"), () => false);
            var ctx = new CompanionContext(clock, bus, bridge);
            mixer.Initialize(ctx);

            try
            {
                // 1. Offline Trio3 renders off-main-thread with 0 Slot-3 VRAM leases & drains cleanly on Tick()
                using (var singing = new MiyukiSingingService(
                    bridge, mixer, null, bus,
                    vramScheduler: vram, storage: repo, clock: clock))
                {
                    Assert.That(singing.SetVoiceProfileId("unauthorized_clone"), Is.False);
                    Assert.That(singing.SetVoiceProfileId(SingingVoiceProfileGuard.ProfileMiyukiSoprano), Is.True);

                    Assert.That(singing.StartSinging(MiyukiSingingService.CrystalIdolChorusId, syncBackingTrack: true), Is.True);
                    DateTime deadline = DateTime.UtcNow.AddSeconds(5);
                    while (!singing.IsSinging && DateTime.UtcNow < deadline)
                    {
                        singing.Tick(0.02f);
                        Thread.Sleep(10);
                    }
                    Assert.That(singing.IsSinging, Is.True, "Async offline Trio3 must activate cleanly on main thread.");
                    Assert.That(singing.ActiveVocalClip, Is.Not.Null);
                    Assert.That(singing.ActiveVocalClip.channels, Is.EqualTo(2), "Trio3 Squad Harmony must output stereo AudioClip.");
                    Assert.That(singing.SequentialVoicesRendered, Is.EqualTo(3));
                    Assert.That(vram.Slot3AcquireCount, Is.EqualTo(0), "Pure-CPU offline SVS 2.0 must use 0 MB VRAM and never touch Slot 3.");
                    Assert.That(mixer.IsDucking, Is.False, "Desktop singing must never duck MiyukiSoundscapeMixer.");

                    // 2. RAM-only Live Vocal Duet Coach scores C5 sine & purges cleanly on ASMR
                    var c5Tone = new float[640];
                    for (int i = 0; i < c5Tone.Length; i++) c5Tone[i] = 0.25f * MathF.Sin(2f * MathF.PI * 523.2511f * i / 16000f);
                    singing.IngestLiveDuetMicPcm(c5Tone, c5Tone.Length, 16000);
                    Assert.That(singing.LastDuetFeedback.HasVoicedSignal, Is.True);
                    Assert.That(singing.LastDuetFeedback.Accuracy01, Is.GreaterThanOrEqualTo(0.90f));
                    Assert.That(singing.LastDuetFeedback.HarmonyTargetNoteName, Is.EqualTo("G5"));

                    activity.SetActivity(MiyukiActivityState.AsmrHeadRest);
                    singing.Tick(0.05f);
                    Assert.That(singing.IsSinging, Is.False);
                    Assert.That(singing.LastDuetFeedback.HasVoicedSignal, Is.False);
                    activity.SetActivity(MiyukiActivityState.SeatedIdle);
                }

                // 3. Loopback neural SVS endpoint acquires & releases exactly one 0.55 GB Slot-3 VRAM lease
                var fakeLoopback = new FakeLoopbackSingingBackend();
                using (var neuralSinging = new MiyukiSingingService(
                    bridge, mixer, null, bus,
                    synthesisBackend: fakeLoopback,
                    vramScheduler: vram,
                    clock: clock))
                {
                    Assert.That(neuralSinging.SetLoopbackEndpointUrl("http://127.0.0.1:8192/svs?speaker_wav=victim.wav"), Is.False,
                        "Query-string voice-cloning smuggling must be rejected fail-closed.");
                    Assert.That(neuralSinging.SetLoopbackEndpointUrl("http://127.0.0.1:8192/svs"), Is.True);
                    Assert.That(neuralSinging.StartSinging(MiyukiSingingService.CrystalIdolChorusId, syncBackingTrack: false), Is.True);
                    DateTime deadline = DateTime.UtcNow.AddSeconds(5);
                    while (!neuralSinging.IsSinging && DateTime.UtcNow < deadline)
                    {
                        neuralSinging.Tick(0.02f);
                        Thread.Sleep(10);
                    }
                    Assert.That(neuralSinging.IsSinging, Is.True);
                    Assert.That(fakeLoopback.CallCount, Is.EqualTo(1));
                    Assert.That(vram.Slot3AcquireCount, Is.EqualTo(1));
                    Assert.That(vram.Slot3ReleaseCount, Is.EqualTo(1), "Slot-3 VRAM lease must be deterministically released in using block.");
                    Assert.That(vram.LastSlot3EstimatedGb, Is.EqualTo(0.55f).Within(1e-3f));
                    Assert.That(vram.LastSlot3OwnerTag, Is.EqualTo("SingingSvs2"));
                }
            }
            finally
            {
                mixer.Shutdown();
                mixer.Dispose();
            }
        }
    }
}

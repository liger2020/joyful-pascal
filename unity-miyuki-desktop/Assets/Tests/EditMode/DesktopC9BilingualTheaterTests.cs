using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopC9BilingualTheaterTests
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
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC9Test_" + Guid.NewGuid().ToString("N"));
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

        private sealed class FakeClock : ISystemClock
        {
            public float RealtimeSinceStartup { get; set; } = 100f;
            public long UtcNowMs { get; set; } = 1_767_200_000_000L;
            public DateTime UtcNow => DateTimeOffset.FromUnixTimeMilliseconds(UtcNowMs).UtcDateTime;
            public DateTime LocalNow => UtcNow.ToLocalTime();
        }

        private sealed class FakeLlmProvider : ILlmProvider
        {
            public LlmConnectionState LastConnectionState => LlmConnectionState.Connected;
            public string ActiveBackendLabel => "FakeLM";
            public LlmChatRequest LastRequest { get; private set; }
            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default) => Task.FromResult(true);
            public Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
            {
                LastRequest = request;
                string raw = "<b>素晴らしい！</b> Great matcha latte order!";
                return Task.FromResult(new LlmChatResponse(raw, raw, "happy", "Nod", usedFallback: false, statusNote: "ok", tokensPerSec: 40f, modelUsed: "fake"));
            }
        }

        private static string LocateGoldenPath()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            return Path.Combine(root, "tests", "golden", "c9_bilingual_theater_vectors.json");
        }

        private static float[] SynthesizeContourPcm(float[] moraF0Hz, int sampleRate = 16000, float moraDurationSec = 0.25f)
        {
            int perMora = (int)(sampleRate * moraDurationSec);
            var pcm = new float[perMora * moraF0Hz.Length];
            double phase = 0.0;
            int idx = 0;
            for (int m = 0; m < moraF0Hz.Length; m++)
            {
                double f0 = moraF0Hz[m];
                double dPhase = 2.0 * Math.PI * f0 / sampleRate;
                for (int i = 0; i < perMora; i++)
                {
                    pcm[idx++] = (float)(0.55 * Math.Sin(phase) + 0.25 * Math.Sin(2.0 * phase) + 0.12 * Math.Sin(3.0 * phase));
                    phase += dPhase;
                }
            }
            return pcm;
        }

        [Test]
        public void GoldenVectors_SlowReplayBoostTimingPitchContourEchoAsciiAndFsrs_Match1To1()
        {
            string path = LocateGoldenPath();
            Assert.That(File.Exists(path), Is.True, $"Missing golden file: {path}");
            Assert.That(MiniJson.TryDeserialize(File.ReadAllText(path), out object rootObj, out _), Is.True);
            var root = (Dictionary<string, object>)rootObj;

            int roleplayCnt = 0;
            int lyricCnt = 0;
            for (int i = 0; i < BilingualTheaterCatalog.Scenarios.Length; i++)
            {
                if (BilingualTheaterCatalog.Scenarios[i].Mode == BilingualTheaterMode.Roleplay) roleplayCnt++;
                else lyricCnt++;
            }
            Assert.That(roleplayCnt, Is.EqualTo(3));
            Assert.That(lyricCnt, Is.EqualTo(2));

            foreach (object obj in (List<object>)root["slowReplayBoostCases"])
            {
                var c = (Dictionary<string, object>)obj;
                float speed = Convert.ToSingle(c["speed"]);
                bool isAsmr = Convert.ToBoolean(c["isAsmr"]);
                float boost = SpeechArticulationFrame.ComputeSlowReplayBoostForSpeed(speed, isAsmr);
                Assert.That(boost, Is.EqualTo(Convert.ToSingle(c["expectedBoost"])).Within(1e-3f), $"Boost {c["id"]}");

                var src = new SpeechArticulationFrame { JawOpen = Convert.ToSingle(c["baseJaw"]), BrowInnerUp = 0.4f };
                SpeechArticulationFrame dst = SpeechArticulationFrame.ApplySlowReplayBoost(in src, boost, isAsmr);
                Assert.That(dst.JawOpen, Is.EqualTo(Convert.ToSingle(c["expectedJaw"])).Within(1e-3f), $"Jaw {c["id"]}");
                Assert.That(dst.BrowInnerUp, Is.EqualTo(0.4f).Within(1e-5f), "Upper-face brow must stay untouched");
            }

            foreach (object obj in (List<object>)root["timingScoreCases"])
            {
                var c = (Dictionary<string, object>)obj;
                int score = BilingualTheaterSolver.ComputeTimingScore(
                    Convert.ToSingle(c["observedSec"]),
                    Convert.ToSingle(c["baseExpectedSec"]),
                    Convert.ToSingle(c["replaySpeed"]));
                Assert.That(score, Is.EqualTo(Convert.ToInt32(c["expectedScore"])), $"Timing {c["id"]}");
            }

            foreach (object obj in (List<object>)root["pitchContourCases"])
            {
                var c = (Dictionary<string, object>)obj;
                Assert.That(BilingualTheaterCatalog.TryFindPhrase(c["phraseId"].ToString(), out BilingualTheaterScenario scen, out int idx), Is.True);
                BilingualTheaterLine line = scen.Lines[idx];
                Assert.That(line.FormatTargetPitchRibbon(), Is.EqualTo(c["expectedTarget"].ToString()));

                var freqsRaw = (List<object>)c["moraF0Hz"];
                var freqs = new float[freqsRaw.Count];
                for (int i = 0; i < freqsRaw.Count; i++) freqs[i] = Convert.ToSingle(freqsRaw[i]);
                float[] pcm = SynthesizeContourPcm(freqs);

                BilingualShadowingScore score = BilingualTheaterSolver.EvaluateUtterance(
                    line, pcm, 16000, 1.0f, line.Romaji, line.ExpectedDurationSec, playbackBleedRms01: 0.02f);
                Assert.That(score.UsedPcmPitchTracking, Is.True, $"Case {c["id"]}");
                Assert.That(score.PitchContourScore0100, Is.GreaterThanOrEqualTo(Convert.ToInt32(c["expectedMinPitchScore"])), $"Pitch {c["id"]} det={score.DetectedContour}");
                Assert.That(score.EchoRiskDetected, Is.False);
                Assert.That(LanternGuardrailsSolver.AuditCompanionReply(score.CoachingFeedback, null).WasModified, Is.False);
            }

            BilingualTheaterLine refLine = BilingualTheaterCatalog.Scenarios[0].Lines[0];
            BilingualShadowingScore cleanScore = BilingualTheaterSolver.EvaluateUtterance(refLine, null, 16000, 1.0f, refLine.Romaji, refLine.ExpectedDurationSec, playbackBleedRms01: 0.04f);
            BilingualShadowingScore echoScore = BilingualTheaterSolver.EvaluateUtterance(refLine, null, 16000, 1.0f, refLine.Romaji, refLine.ExpectedDurationSec, playbackBleedRms01: 0.30f);
            Assert.That(cleanScore.EchoRiskDetected, Is.False);
            Assert.That(echoScore.EchoRiskDetected, Is.True);
            Assert.That(echoScore.EchoAdvisory, Is.EqualTo(BilingualTheaterSolver.HeadphoneEchoAdvisoryText));
            Assert.That(echoScore.OverallScore0100, Is.EqualTo(cleanScore.OverallScore0100), "Echo advisory must never penalize learner score.");

            foreach (object obj in (List<object>)root["asciiSanitizeCases"])
            {
                var c = (Dictionary<string, object>)obj;
                string got = BilingualTheaterSolver.SanitizeHoloChalkAscii(c["input"].ToString(), 64);
                Assert.That(got, Is.EqualTo(c["expected"].ToString()), $"ASCII {c["id"]}");
            }

            foreach (object obj in (List<object>)root["fsrsKeyCases"])
            {
                var c = (Dictionary<string, object>)obj;
                Assert.That(BilingualTheaterSolver.BuildFsrsCardKey(c["phraseId"].ToString()), Is.EqualTo(c["expectedKey"].ToString()));
            }
        }

        [Test]
        public async Task BilingualTheaterService_HalfDuplexSettleBleedEchoImprovFsrsAndPriorityYields_WorkDeterministically()
        {
            var bridgeGo = Track(new GameObject("C9Bridge"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var activity = bridgeGo.AddComponent<MiyukiActivityController>();
            bridge.ResolveReferences();

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir);
            var rag = new LocalRagStudyService(repo, eventBus: bus, clock: clock);
            var fakeLlm = new FakeLlmProvider();
            bool fakeBlocked = false;

            using var theater = new BilingualTheaterService(
                repo, rag, bridge,
                llmProvider: fakeLlm,
                eventBus: bus,
                clock: clock,
                isBlockedByHigherPriority: () => fakeBlocked);

            Assert.That(theater.OpenScenario("shibuya_cafe", 1), Is.True);
            Assert.That(theater.CurrentLine.PhraseId, Is.EqualTo("cafe_02"));

            // Play -> speaker bleed intercepted during PlayingPrompt (never leaks to chat!) + live RMS triggers echo advisory
            Assert.That(theater.PlayCurrentLine(slowReplay: true), Is.True);
            Assert.That(theater.Phase, Is.EqualTo(BilingualTheaterSessionPhase.PlayingPrompt));
            theater.IngestMicBleedRms(0.32f);
            Assert.That(theater.TryHandleInterceptedShadowUtterance(null, 16000, "bleed transcript"), Is.True, "Bleed during PlayingPrompt must be swallowed");
            Assert.That(theater.Phase, Is.EqualTo(BilingualTheaterSessionPhase.PlayingPrompt));

            theater.Tick(0.05f); // enters SettlingTail
            Assert.That(theater.Phase, Is.EqualTo(BilingualTheaterSessionPhase.SettlingTail));
            theater.Tick(0.10f); // < 180 ms
            Assert.That(theater.Phase, Is.EqualTo(BilingualTheaterSessionPhase.SettlingTail));
            theater.Tick(0.10f); // >= 180 ms -> ListeningShadow armed!
            Assert.That(theater.Phase, Is.EqualTo(BilingualTheaterSessionPhase.ListeningShadow));
            Assert.That(theater.GetActiveLanguageHintForMic(), Is.EqualTo("ja"));

            // Thread-safe intercept enqueues for main-thread Tick(), then scores with non-blocking echo advisory!
            clock.UtcNowMs += 2800;
            Assert.That(theater.TryHandleInterceptedShadowUtterance(null, 16000, "Atatakai matcha rate o onegaishimasu"), Is.True);
            theater.Tick(0.016f);
            Assert.That(theater.Phase, Is.EqualTo(BilingualTheaterSessionPhase.Scored));
            Assert.That(theater.LastScore.HasValue, Is.True);
            Assert.That(theater.LastScore.Value.EchoRiskDetected, Is.True);
            Assert.That(theater.LastScore.Value.OverallScore0100, Is.GreaterThanOrEqualTo(70));

            // Async Slot-2 LLM improv strips TMP tags and uses "theater" cache slot
            string improv = await theater.RequestImprovFollowUpAsync("Atatakai matcha rate");
            theater.Tick(0.016f);
            Assert.That(improv, Does.Not.Contain("<b>"));
            Assert.That(improv, Does.Contain("Great matcha latte order"));
            Assert.That(fakeLlm.LastRequest.PersonaCacheSlotId, Is.EqualTo("theater"));

            // FSRS export writes docId = "" with cardKey = "c9_cafe_02"
            FsrsCardStateDto card = theater.ExportCurrentPhraseToFsrs(FsrsRating.Hard);
            Assert.That(card, Is.Not.Null);
            Assert.That(card.cardKey, Is.EqualTo("c9_cafe_02"));
            Assert.That(card.docId, Is.EqualTo(string.Empty));

            // DrillNextDueFsrsPhrase jumps right back to cafe_02!
            Assert.That(theater.OpenScenario("moonlit_balcony", 0), Is.True);
            Assert.That(theater.DrillNextDueFsrsPhrase(), Is.True);
            Assert.That(theater.CurrentLine.PhraseId, Is.EqualTo("cafe_02"));

            // DPAPI storage persists phrase score & preferences cleanly without raw audio
            BilingualTheaterStateDto reloaded = repo.LoadBilingualTheaterState();
            Assert.That(reloaded.phraseScores.Count, Is.GreaterThanOrEqualTo(1));

            // Option 1 ASMR yields immediately
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest);
            theater.Tick(0.05f);
            Assert.That(theater.IsActive, Is.False);
            Assert.That(theater.Phase, Is.EqualTo(BilingualTheaterSessionPhase.Yielded));
            activity.SetActivity(MiyukiActivityState.SeatedIdle);

            // Fullscreen DND yields immediately
            Assert.That(theater.OpenScenario("lyric_crystal_idol", 0), Is.True);
            Assert.That(theater.IsActive, Is.True);
            bus.Publish(new FullscreenDndChangedEvent(true));
            Assert.That(theater.IsActive, Is.False);
            Assert.That(theater.Phase, Is.EqualTo(BilingualTheaterSessionPhase.Yielded));

            // Blocked stage rejects OpenScenario cleanly
            fakeBlocked = true;
            Assert.That(theater.OpenScenario("shibuya_cafe", 0), Is.False);
        }
    }
}

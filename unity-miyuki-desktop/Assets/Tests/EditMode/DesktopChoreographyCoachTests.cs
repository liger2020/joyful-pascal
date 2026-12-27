using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class DesktopChoreographyCoachTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1_760_000_000_000L;
            public float RealtimeSinceStartup { get; set; } = 10f;
            public DateTime UtcNow => DateTimeOffset.FromUnixTimeMilliseconds(UtcNowMs).UtcDateTime;
            public DateTime LocalNow => UtcNow.ToLocalTime();
        }

        private sealed class StubWebcamPoseProvider : IWebcamPoseProvider
        {
            private readonly Queue<LivePoseFrame> _queue = new Queue<LivePoseFrame>();
            public bool IsRunning { get; private set; }
            public bool MirrorFlip { get; set; } = true;
            public string LastError => string.Empty;
            public int StartCount { get; private set; }
            public int StopCount { get; private set; }
            public event Action<LivePoseFrame> OnPoseFrameReceived;

            public bool Start(string source = "0", int fps = 30, string recordNpzPath = null)
            {
                IsRunning = true;
                StartCount++;
                return true;
            }

            public void Stop()
            {
                if (IsRunning)
                {
                    IsRunning = false;
                    StopCount++;
                }
            }

            public void PushFrame(LivePoseFrame frame)
            {
                _queue.Enqueue(frame);
                OnPoseFrameReceived?.Invoke(frame);
            }

            public bool TryDequeueLatestFrame(out LivePoseFrame frame)
            {
                frame = null;
                while (_queue.Count > 0)
                {
                    frame = _queue.Dequeue();
                }
                return frame != null;
            }

            public void Dispose() => Stop();
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC7Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); } catch (IOException) { }
            }
        }

        private static string LocateGoldenPath()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            return Path.Combine(repoRoot, "tests", "golden", "c7_choreography_coach_vectors.json");
        }

        private static Quaternion ParseQuat(List<object> arr)
        {
            return new Quaternion(
                Convert.ToSingle(arr[0]),
                Convert.ToSingle(arr[1]),
                Convert.ToSingle(arr[2]),
                Convert.ToSingle(arr[3]));
        }

        private static Dictionary<HumanBodyBones, Quaternion> ParsePoseDict(Dictionary<string, object> raw)
        {
            var dict = new Dictionary<HumanBodyBones, Quaternion>(raw.Count);
            foreach (var kvp in raw)
            {
                HumanBodyBones bone = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), kvp.Key);
                dict[bone] = ParseQuat((List<object>)kvp.Value);
            }
            return dict;
        }

        [Test]
        public void GoldenVectors_PoseAngleCosineLatencyAndBondXp_MatchExactly()
        {
            string path = LocateGoldenPath();
            Assert.That(File.Exists(path), Is.True, $"Missing golden vector file: {path}");
            Assert.That(MiniJson.TryDeserialize(File.ReadAllText(path), out object rootObj, out string err), Is.True, err);
            var root = (Dictionary<string, object>)rootObj;

            var angleVecs = (List<object>)root["angleCosineVectors"];
            Assert.That(angleVecs.Count, Is.EqualTo(8));
            for (int i = 0; i < angleVecs.Count; i++)
            {
                var row = (Dictionary<string, object>)angleVecs[i];
                float sim = ChoreographyCoachEvaluator.ComputeBoneAngleCosine(
                    ParseQuat((List<object>)row["userQuat"]),
                    ParseQuat((List<object>)row["refQuat"]));
                Assert.That(sim, Is.EqualTo(Convert.ToSingle(row["expectedSimilarity"])).Within(0.002f), (string)row["id"]);
            }

            var poseVecs = (List<object>)root["poseEvaluationVectors"];
            Assert.That(poseVecs.Count, Is.EqualTo(4));
            for (int i = 0; i < poseVecs.Count; i++)
            {
                var row = (Dictionary<string, object>)poseVecs[i];
                ChoreographyPoseScoreResult res = ChoreographyCoachEvaluator.EvaluateUpperBodyPose(
                    ParsePoseDict((Dictionary<string, object>)row["userPose"]),
                    ParsePoseDict((Dictionary<string, object>)row["refPose"]));
                Assert.That(res.Similarity01, Is.InRange(Convert.ToSingle(row["expectedSimilarityMin"]), Convert.ToSingle(row["expectedSimilarityMax"])), (string)row["id"]);
                Assert.That(res.Judgment.ToString(), Is.EqualTo((string)row["expectedJudgment"]), (string)row["id"]);
                Assert.That(res.WeakestLimb.ToString(), Is.EqualTo((string)row["expectedWeakestLimb"]), (string)row["id"]);
            }

            var latencyVecs = (List<object>)root["latencyOffsetVectors"];
            for (int i = 0; i < latencyVecs.Count; i++)
            {
                var row = (Dictionary<string, object>)latencyVecs[i];
                float eff = ChoreographyCoachEvaluator.ApplyLatencyOffsetToBeat(
                    Convert.ToSingle(row["beatFloat"]),
                    Convert.ToSingle(row["bpm"]),
                    Convert.ToInt32(row["latencyOffsetMs"]));
                Assert.That(eff, Is.EqualTo(Convert.ToSingle(row["expectedEffectiveBeat"])).Within(0.001f), (string)row["id"]);
            }

            var xpVecs = (List<object>)root["bondXpVectors"];
            for (int i = 0; i < xpVecs.Count; i++)
            {
                var row = (Dictionary<string, object>)xpVecs[i];
                int xp = ChoreographyCoachEvaluator.ComputeBondXpPayout(
                    Convert.ToInt32(row["totalScore"]),
                    Convert.ToInt32(row["maxCombo"]),
                    Convert.ToSingle(row["accuracy01"]),
                    Convert.ToInt32(row["totalBeats"]));
                Assert.That(xp, Is.EqualTo(Convert.ToInt32(row["expectedXp"])), (string)row["id"]);
            }
        }

        [Test]
        public void Evaluator_HandlesNaNInfinityAndZeroQuaternions_WithoutCrashing()
        {
            var badUser = new Dictionary<HumanBodyBones, Quaternion>
            {
                [HumanBodyBones.LeftUpperArm] = new Quaternion(float.NaN, 0f, 0f, 1f),
                [HumanBodyBones.RightUpperArm] = new Quaternion(float.PositiveInfinity, 0f, 0f, 0f),
                [HumanBodyBones.Spine] = new Quaternion(0f, 0f, 0f, 0f)
            };
            var refPose = new Dictionary<HumanBodyBones, Quaternion>
            {
                [HumanBodyBones.LeftUpperArm] = Quaternion.identity,
                [HumanBodyBones.RightUpperArm] = Quaternion.identity,
                [HumanBodyBones.Spine] = Quaternion.identity
            };

            ChoreographyPoseScoreResult res = ChoreographyCoachEvaluator.EvaluateUpperBodyPose(badUser, refPose);
            Assert.That(float.IsFinite(res.Similarity01), Is.True);
            Assert.That(res.MatchedBoneCount, Is.EqualTo(3));
            Assert.That(res.Judgment, Is.EqualTo(ChoreographyCoachJudgment.Perfect));
        }

        [Test]
        public void ChoreographyCoachService_PeekPoseScoresComboReleasesSlot3LeaseAndAwardsBondXp()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, clock: clock, eventBus: bus);
            var bond = new CompanionBondAndRoutineService(repo, bus, clock);
            var vram = new GpuVramBudgetScheduler(bus, clock, VramProfileKind.Desktop12Gb, 12288);
            var provider = new StubWebcamPoseProvider();
            var webcam = new WebcamPoseMirrorService(bridge: null, poseProvider: provider, eventBus: bus, clock: clock, vramScheduler: vram);
            var coach = new ChoreographyCoachService(bridge: null, webcam, repo, bond, soundscapeMixer: null, eventBus: bus, clock: clock);

            int xpBefore = bond.CurrentTrustXp;
            Assert.That(coach.StartShowdown(MiyukiDanceController.CrystalIdolStepId, durationSeconds: 30f, startWebcamIfIdle: true), Is.True);
            Assert.That(coach.IsActive, Is.True);
            Assert.That(webcam.IsMirrorEnabled, Is.True);
            Assert.That(vram.GetSnapshot().Slot3.IsOccupied, Is.True, "Slot-3 burst lease should be held while webcam coach runs.");

            // Score 6 consecutive perfect beats via exact built-in reference poses (no mirror flip so exact match)
            coach.MirrorModeEnabled = false;
            var refScratch = new Dictionary<HumanBodyBones, Quaternion>(12);
            for (int beat = 1; beat <= 6; beat++)
            {
                ChoreographyCoachEvaluator.SampleBuiltInBeatReferencePose(MiyukiDanceController.CrystalIdolStepId, beat, refScratch);
                var frame = new LivePoseFrame { TimestampMs = clock.UtcNowMs + beat * 500L };
                foreach (var kvp in refScratch) frame.BoneLocalRotations[kvp.Key] = kvp.Value;
                provider.PushFrame(frame);
                Assert.That(webcam.TryPeekLatestSmoothedPose(out LivePoseFrame peeked, applyMirror: false), Is.True);
                Assert.That(peeked, Is.Not.Null);

                ChoreographyCoachBeatResult br = coach.EvaluateBeatPose(beat, beat, refScratch, refScratch);
                Assert.That(br.PoseScore.Judgment, Is.EqualTo(ChoreographyCoachJudgment.Perfect));
                Assert.That(br.CurrentCombo, Is.EqualTo(beat));
            }

            coach.SetLatencyOffsetMs(-75);
            Assert.That(coach.LatencyOffsetMs, Is.EqualTo(-75));

            ChoreographyCoachSessionSummary summary = coach.StopShowdown(emitSummary: true);
            Assert.That(coach.IsActive, Is.False);
            Assert.That(webcam.IsMirrorEnabled, Is.False, "Webcam must stop when Showdown stops.");
            Assert.That(vram.GetSnapshot().Slot3.IsOccupied, Is.False, "Slot-3 VRAM lease must be released cleanly on Showdown stop.");
            Assert.That(summary.PerfectCount, Is.EqualTo(6));
            Assert.That(summary.MaxCombo, Is.EqualTo(6));
            Assert.That(summary.IsNewPersonalBest, Is.True);
            Assert.That(summary.BondXpAwarded, Is.GreaterThanOrEqualTo(15));
            Assert.That(bond.CurrentTrustXp, Is.GreaterThan(xpBefore));

            // Verify encrypted persistence + backup JSON round-trip
            ChoreographyCoachStateDto reloaded = repo.LoadChoreographyCoachState();
            Assert.That(reloaded.latencyOffsetMs, Is.EqualTo(-75));
            Assert.That(reloaded.totalSessionsCompleted, Is.EqualTo(1));
            Assert.That(reloaded.records.Count, Is.EqualTo(1));
            Assert.That(reloaded.records[0].bestScore, Is.EqualTo(summary.TotalScore));

            string json = CompanionBackupSerializer.ExportJson(repo.ExportBackupBundle());
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto parsed, out string importErr), Is.True, importErr);
            Assert.That(parsed.choreographyCoachState, Is.Not.Null);
            Assert.That(parsed.choreographyCoachState.latencyOffsetMs, Is.EqualTo(-75));
            Assert.That(parsed.choreographyCoachState.records[0].bestScore, Is.EqualTo(summary.TotalScore));

            coach.Dispose();
            webcam.Dispose();
            vram.Dispose();
            bond.Dispose();
        }

        [Test]
        public void LanSyncMergeEngine_MergeChoreographyCoachStates_IsCommutativeAndIdempotent()
        {
            var a = new ChoreographyCoachStateDto
            {
                latencyOffsetMs = -50,
                totalSessionsCompleted = 3,
                totalPerfectBeats = 40,
                updatedAtUtcMs = 2000L,
                records = new List<ChoreographyCoachRecordDto>
                {
                    new ChoreographyCoachRecordDto
                    {
                        routineId = MiyukiDanceController.CrystalIdolStepId,
                        routineDisplayName = "Crystal Idol Step",
                        bestScore = 1800,
                        bestAccuracy01 = 0.86f,
                        bestMaxCombo = 11,
                        sessionsCompleted = 2,
                        lastPlayedAtUtcMs = 1900L,
                        updatedAtUtcMs = 1900L
                    }
                }
            };
            var b = new ChoreographyCoachStateDto
            {
                latencyOffsetMs = 75,
                totalSessionsCompleted = 5,
                totalPerfectBeats = 65,
                updatedAtUtcMs = 3000L,
                records = new List<ChoreographyCoachRecordDto>
                {
                    new ChoreographyCoachRecordDto
                    {
                        routineId = MiyukiDanceController.CrystalIdolStepId,
                        routineDisplayName = "Crystal Idol Step",
                        bestScore = 2400,
                        bestAccuracy01 = 0.94f,
                        bestMaxCombo = 18,
                        sessionsCompleted = 4,
                        lastPlayedAtUtcMs = 2900L,
                        updatedAtUtcMs = 2900L
                    },
                    new ChoreographyCoachRecordDto
                    {
                        routineId = MiyukiDanceController.CozyPopGrooveId,
                        routineDisplayName = "Cozy Pop Groove",
                        bestScore = 1200,
                        bestAccuracy01 = 0.78f,
                        bestMaxCombo = 7,
                        sessionsCompleted = 1,
                        lastPlayedAtUtcMs = 2500L,
                        updatedAtUtcMs = 2500L
                    }
                }
            };

            ChoreographyCoachStateDto ab = LanSyncMergeEngine.MergeChoreographyCoachStates(a, b);
            ChoreographyCoachStateDto ba = LanSyncMergeEngine.MergeChoreographyCoachStates(b, a);
            ChoreographyCoachStateDto abab = LanSyncMergeEngine.MergeChoreographyCoachStates(ab, ab);

            Assert.That(ab.latencyOffsetMs, Is.EqualTo(75));
            Assert.That(ba.latencyOffsetMs, Is.EqualTo(75));
            Assert.That(ab.totalSessionsCompleted, Is.EqualTo(5));
            Assert.That(ba.totalSessionsCompleted, Is.EqualTo(5));
            Assert.That(ab.records.Count, Is.EqualTo(2));
            Assert.That(ba.records.Count, Is.EqualTo(2));
            Assert.That(ab.records[0].bestScore, Is.EqualTo(2400));
            Assert.That(ba.records[0].bestScore, Is.EqualTo(2400));
            Assert.That(abab.records[0].bestScore, Is.EqualTo(ab.records[0].bestScore));
            Assert.That(abab.latencyOffsetMs, Is.EqualTo(ab.latencyOffsetMs));
        }

        [Test]
        public void LanSyncMergeEngine_MixedCaseRoutineIdAndControlChars_IsDeterministicAndCommutative()
        {
            var a = new ChoreographyCoachStateDto
            {
                latencyOffsetMs = 0,
                totalSessionsCompleted = 1,
                totalPerfectBeats = 10,
                updatedAtUtcMs = 2000L,
                records = new List<ChoreographyCoachRecordDto>
                {
                    new ChoreographyCoachRecordDto
                    {
                        routineId = "dance_crystal_idol_step\t\n",
                        routineDisplayName = "Crystal\r\nIdol",
                        bestScore = 1900,
                        bestAccuracy01 = 0.90f,
                        bestMaxCombo = 12,
                        sessionsCompleted = 1,
                        lastPlayedAtUtcMs = 2000L,
                        updatedAtUtcMs = 2000L
                    }
                }
            };
            var b = new ChoreographyCoachStateDto
            {
                latencyOffsetMs = 0,
                totalSessionsCompleted = 1,
                totalPerfectBeats = 10,
                updatedAtUtcMs = 2000L,
                records = new List<ChoreographyCoachRecordDto>
                {
                    new ChoreographyCoachRecordDto
                    {
                        routineId = "Dance_Crystal_Idol_Step",
                        routineDisplayName = "Crystal Idol Step",
                        bestScore = 1900,
                        bestAccuracy01 = 0.90f,
                        bestMaxCombo = 12,
                        sessionsCompleted = 1,
                        lastPlayedAtUtcMs = 2000L,
                        updatedAtUtcMs = 2000L
                    }
                }
            };

            ChoreographyCoachStateDto ab = LanSyncMergeEngine.MergeChoreographyCoachStates(a, b);
            ChoreographyCoachStateDto ba = LanSyncMergeEngine.MergeChoreographyCoachStates(b, a);

            Assert.That(ab.records.Count, Is.EqualTo(1));
            Assert.That(ba.records.Count, Is.EqualTo(1));
            // Ordinal-min tie-break ('D' < 'd') guarantees byte-identical routineId regardless of merge order
            Assert.That(ab.records[0].routineId, Is.EqualTo("Dance_Crystal_Idol_Step"));
            Assert.That(ba.records[0].routineId, Is.EqualTo("Dance_Crystal_Idol_Step"));
            Assert.That(ab.records[0].routineDisplayName, Is.EqualTo(ba.records[0].routineDisplayName));
            Assert.That(ab.records[0].routineDisplayName, Does.Not.Contain("\r"));
            Assert.That(ab.records[0].routineDisplayName, Does.Not.Contain("\n"));
        }

        [Test]
        public void ChoreographyCoachService_StartShowdownAsync_AcquiresSlot3AndDoesNotKillNewUserWebcamSession()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, clock: clock, eventBus: bus);
            var vram = new GpuVramBudgetScheduler(bus, clock, VramProfileKind.Desktop12Gb, 12288);
            var provider = new StubWebcamPoseProvider();
            var webcam = new WebcamPoseMirrorService(bridge: null, poseProvider: provider, eventBus: bus, clock: clock, vramScheduler: vram);
            var coach = new ChoreographyCoachService(bridge: null, webcam, repo, eventBus: bus, clock: clock);

            bool started = Task.Run(() => coach.StartShowdownAsync(
                MiyukiDanceController.CrystalIdolStepId,
                durationSeconds: 30f,
                startWebcamIfIdle: true)).GetAwaiter().GetResult();

            Assert.That(started, Is.True);
            Assert.That(coach.IsActive, Is.True);
            Assert.That(webcam.IsMirrorEnabled, Is.True);
            Assert.That(vram.GetSnapshot().Slot3.IsOccupied, Is.True);
            int showdownSeq = webcam.ActiveMirrorSessionSeq;

            // User stops the coach's webcam and immediately starts a brand-new webcam recording session
            webcam.StopMirror();
            Assert.That(webcam.StartMirror("0", 30), Is.True);
            Assert.That(webcam.ActiveMirrorSessionSeq, Is.GreaterThan(showdownSeq));

            // Stopping Showdown must NOT kill the user's new webcam session!
            coach.StopShowdown(emitSummary: false);
            Assert.That(coach.IsActive, Is.False);
            Assert.That(webcam.IsMirrorEnabled, Is.True, "StopShowdown must not kill a webcam session with a newer session sequence.");
            Assert.That(vram.GetSnapshot().Slot3.IsOccupied, Is.True);

            webcam.StopMirror();
            Assert.That(vram.GetSnapshot().Slot3.IsOccupied, Is.False);
            coach.Dispose();
            webcam.Dispose();
            vram.Dispose();
        }

        [Test]
        public void WebcamPoseMirrorService_TryPeekLatestSmoothedPose_SanitizesNaNAndResetsOnMirrorToggle()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var provider = new StubWebcamPoseProvider();
            var webcam = new WebcamPoseMirrorService(bridge: null, poseProvider: provider, eventBus: bus, clock: clock);

            Assert.That(webcam.StartMirror("0", 30), Is.True);

            var rotLeft = Quaternion.Euler(0f, 0f, 55f);
            var badFrame = new LivePoseFrame { TimestampMs = 1000L };
            badFrame.BoneLocalRotations[HumanBodyBones.LeftUpperArm] = new Quaternion(float.NaN, 0f, 0f, 1f);
            badFrame.BoneLocalRotations[HumanBodyBones.RightUpperArm] = rotLeft;
            provider.PushFrame(badFrame);

            Assert.That(webcam.TryPeekLatestSmoothedPose(out LivePoseFrame peekMirrored, applyMirror: true), Is.True);
            Assert.That(peekMirrored, Is.Not.Null);
            foreach (var kvp in peekMirrored.BoneLocalRotations)
            {
                Quaternion q = kvp.Value;
                Assert.That(float.IsFinite(q.x) && float.IsFinite(q.y) && float.IsFinite(q.z) && float.IsFinite(q.w), Is.True, $"Non-finite quat on {kvp.Key}");
            }

            // Toggle applyMirror from true -> false on the next frame: smoother must reset cleanly rather than slerping mirrored into unmirrored
            var cleanFrame = new LivePoseFrame { TimestampMs = 1050L };
            cleanFrame.BoneLocalRotations[HumanBodyBones.LeftUpperArm] = Quaternion.Euler(0f, 0f, 45f);
            cleanFrame.BoneLocalRotations[HumanBodyBones.RightUpperArm] = Quaternion.identity;
            provider.PushFrame(cleanFrame);

            Assert.That(webcam.TryPeekLatestSmoothedPose(out LivePoseFrame peekUnmirrored, applyMirror: false), Is.True);
            float dot = Mathf.Abs(Quaternion.Dot(peekUnmirrored.BoneLocalRotations[HumanBodyBones.LeftUpperArm], Quaternion.Euler(0f, 0f, 45f)));
            Assert.That(dot, Is.GreaterThan(0.999f), "Mirror toggle should snap cleanly to new unmirrored pose instead of blending with old mirrored cache.");

            webcam.StopMirror();
            webcam.Dispose();
        }

        [Test]
        public void RhythmCheerController_TriggerExternalCoachFeedback_IsNoOpWhileStandaloneCheerIsActive()
        {
            var cheer = new MiyukiRhythmCheerController();
            try
            {
                cheer.StartSession(durationSeconds: 30f, fallbackBpm: 120f);
                int burstsBefore = cheer.TotalVfxBurstsTriggered;
                int winksBefore = cheer.TotalWinksTriggered;

                cheer.TriggerExternalCoachFeedback(RhythmHitJudgment.Perfect, currentCombo: 10);
                Assert.That(cheer.TotalVfxBurstsTriggered, Is.EqualTo(burstsBefore));
                Assert.That(cheer.TotalWinksTriggered, Is.EqualTo(winksBefore));

                cheer.StopSession(emitSummary: false);
                Assert.That(cheer.HasActiveFeedback, Is.False);

                cheer.TriggerExternalCoachFeedback(RhythmHitJudgment.Perfect, currentCombo: 10);
                Assert.That(cheer.HasActiveFeedback, Is.True);
                Assert.That(cheer.TotalVfxBurstsTriggered, Is.GreaterThan(burstsBefore));
                Assert.That(cheer.TotalWinksTriggered, Is.GreaterThan(winksBefore));

                // Stepping external feedback advances animation and decays cleanly
                for (int i = 0; i < 40; i++) cheer.Step(0.05f, null, null, null, null, isDanceActive: true, isAsmrHeadRest: false);
                Assert.That(cheer.HasActiveFeedback, Is.False);
            }
            finally
            {
                cheer.Dispose();
            }
        }
    }
}

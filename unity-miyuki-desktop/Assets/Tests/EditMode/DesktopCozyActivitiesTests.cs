using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Activities;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopCozyActivitiesTests
    {
        private sealed class FixedClock : ISystemClock
        {
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 22, 14, 0, 0, DateTimeKind.Local);
            public DateTime UtcNow => LocalNow.ToUniversalTime();
            public long UtcNowMs => new DateTimeOffset(UtcNow).ToUnixTimeMilliseconds();
            public float RealtimeSinceStartup { get; set; } = 12f;
        }

        private sealed class RecordingVisionLlmProvider : ILlmProvider
        {
            public LlmConnectionState LastConnectionState => LlmConnectionState.Connected;
            public string ActiveBackendLabel => "RecordingVisionLlm";
            public int CallCount { get; private set; }
            public LlmChatRequest LastRequest { get; private set; }
            public string ReplyText { get; set; } = "That adorable drawing is definitely a Cat!";

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "vision-test" });

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "vision-test" });

            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default)
                => Task.FromResult(true);

            public Task<LlmChatResponse> StreamChatAsync(
                LlmChatRequest request,
                Action<string> onToken,
                CancellationToken cancellationToken)
            {
                CallCount++;
                LastRequest = request;
                onToken?.Invoke(ReplyText);
                return Task.FromResult(new LlmChatResponse(
                    ReplyText,
                    ReplyText,
                    "happy",
                    "Cheer",
                    usedFallback: false,
                    statusNote: "RecordingVisionLlm",
                    tokensPerSec: 25f,
                    modelUsed: "vision-test"));
            }
        }

        private string _tempDir;
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiCozyActivities_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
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

        // ---------------------------------------------------------------------
        // 1. Live Rhythm / Glowstick Cheer-Along
        // ---------------------------------------------------------------------

        [Test]
        public void RhythmCheer_TimingWindowsComboMilestonesExternalClockAndBondXp_WorkAccurately()
        {
            // Exact timing windows: Perfect <= 65ms, Great <= 130ms, Good <= 200ms, Miss > 200ms
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(0f), Is.EqualTo(RhythmHitJudgment.Perfect));
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(65f), Is.EqualTo(RhythmHitJudgment.Perfect));
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(65.1f), Is.EqualTo(RhythmHitJudgment.Great));
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(130f), Is.EqualTo(RhythmHitJudgment.Great));
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(130.1f), Is.EqualTo(RhythmHitJudgment.Good));
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(200f), Is.EqualTo(RhythmHitJudgment.Good));
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(200.1f), Is.EqualTo(RhythmHitJudgment.Miss));
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(float.NaN), Is.EqualTo(RhythmHitJudgment.Miss));

            var clock = new FixedClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            using var bond = new CompanionBondAndRoutineService(repo, bus, clock, localClockProvider: () => clock.LocalNow);
            using var cheer = new MiyukiRhythmCheerController();

            // Bind simulated singing external clock at 120 BPM (500ms / beat)
            float simBeat = 1.0f;
            cheer.BindExternalClockProvider(() => (true, simBeat, 120f));

            var reachedTiers = new List<(int Combo, int Tier)>();
            cheer.OnComboMilestoneReached += (combo, tier) => reachedTiers.Add((combo, tier));
            RhythmCheerSessionSummary? completedSummary = null;
            cheer.OnSessionCompleted += s =>
            {
                completedSummary = s;
                if (s.BondXpAwarded > 0) bond.RecordInteraction("rhythm_cheer", xpOverride: s.BondXpAwarded);
            };

            // Duration clamps into [30..90]s
            cheer.StartSession(durationSeconds: 10f);
            Assert.That(cheer.SessionDurationSeconds, Is.EqualTo(30f).Within(0.01f));
            cheer.StartSession(durationSeconds: 150f);
            Assert.That(cheer.SessionDurationSeconds, Is.EqualTo(90f).Within(0.01f));
            cheer.StartSession(durationSeconds: 60f);

            // Tap 20 beats with exact Perfect timing -> verify 5 / 10 / 20 combo milestones + winks + flourishes + VFX bursts
            for (int b = 1; b <= 20; b++)
            {
                simBeat = b + 0.04f; // 20ms error at 120 BPM => Perfect
                RhythmCheerTapResult r = cheer.EvaluateBeatTap();
                Assert.That(r.Judgment, Is.EqualTo(RhythmHitJudgment.Perfect));
                Assert.That(r.ErrorMs, Is.EqualTo(20f).Within(0.5f));
                Assert.That(r.CurrentCombo, Is.EqualTo(b));
            }

            Assert.That(reachedTiers, Is.EqualTo(new[] { (5, 1), (10, 2), (20, 3) }));
            Assert.That(cheer.ActiveComboTier, Is.EqualTo(3));
            Assert.That(cheer.TotalWinksTriggered, Is.GreaterThanOrEqualTo(3));
            Assert.That(cheer.TotalFlourishesTriggered, Is.GreaterThanOrEqualTo(2));
            Assert.That(cheer.TotalVfxBurstsTriggered, Is.GreaterThanOrEqualTo(3));
            Assert.That(cheer.CurrentWinkWeight, Is.GreaterThanOrEqualTo(0f));

            // Great (~100ms = 0.20 beat at 120 BPM), Good (~160ms = 0.32 beat), Miss (~240ms = 0.48 beat)
            RhythmCheerTapResult greatTap = cheer.EvaluateBeatTap(beatFloatOverride: 21.20f, bpmOverride: 120f);
            Assert.That(greatTap.Judgment, Is.EqualTo(RhythmHitJudgment.Great));
            Assert.That(greatTap.CurrentCombo, Is.EqualTo(21));

            RhythmCheerTapResult goodTap = cheer.EvaluateBeatTap(beatFloatOverride: 22.32f, bpmOverride: 120f);
            Assert.That(goodTap.Judgment, Is.EqualTo(RhythmHitJudgment.Good));
            Assert.That(goodTap.CurrentCombo, Is.EqualTo(22));

            RhythmCheerTapResult missTap = cheer.EvaluateBeatTap(beatFloatOverride: 23.48f, bpmOverride: 120f);
            Assert.That(missTap.Judgment, Is.EqualTo(RhythmHitJudgment.Miss));
            Assert.That(missTap.CurrentCombo, Is.EqualTo(0));
            Assert.That(missTap.MaxCombo, Is.EqualTo(22));

            // Duplicate-beat guard: early tap on beat 25 (24.60) + on-beat tap on beat 25 (25.00) must NOT double-score!
            simBeat = 24.60f;
            RhythmCheerTapResult beat25Early = cheer.EvaluateBeatTap();
            Assert.That(beat25Early.IgnoredDuplicateBeat, Is.False);
            Assert.That(beat25Early.Judgment, Is.EqualTo(RhythmHitJudgment.Good));
            int scoreAfterFirst = beat25Early.TotalScore;
            int comboAfterFirst = beat25Early.CurrentCombo;

            simBeat = 25.00f; // 0.40 beats later, STILL nearestBeat == 25 -> must be ignored!
            RhythmCheerTapResult beat25Dup = cheer.EvaluateBeatTap();
            Assert.That(beat25Dup.IgnoredDuplicateBeat, Is.True, "Tapping early+on-beat for the same integer beat must not double-score.");
            Assert.That(beat25Dup.ScoreDelta, Is.EqualTo(0));
            Assert.That(beat25Dup.TotalScore, Is.EqualTo(scoreAfterFirst));
            Assert.That(beat25Dup.CurrentCombo, Is.EqualTo(comboAfterFirst));

            // Additive cheer facial overlay applies wink cleanly without zeroing active singing visemes
            var exprCtrl = new MiyukiFacialExpressionController();
            exprCtrl.SetCoarticulatedVisemeTarget("aa", 0.85f);
            exprCtrl.StepVisemeCoarticulation(0.2f, "happy", isSpeaking: true, vrmInstance: null, characterMesh: null, characterMeshes: null);
            cheer.ApplyDanceFacialOverlay(exprCtrl, vrmInstance: null, primaryMesh: null, allMeshes: null);
            Assert.That(cheer.CurrentWinkWeight, Is.GreaterThanOrEqualTo(0f));

            int xpBefore = bond.CurrentTrustXp;
            RhythmCheerSessionSummary summary = cheer.StopSession(emitSummary: true);
            Assert.That(completedSummary.HasValue, Is.True);
            Assert.That(summary.MaxCombo, Is.EqualTo(22));
            Assert.That(summary.BondXpAwarded, Is.GreaterThanOrEqualTo(25));
            Assert.That(bond.CurrentTrustXp, Is.EqualTo(xpBefore + summary.BondXpAwarded));
        }

        // ---------------------------------------------------------------------
        // 2. Rock-Paper-Scissors + 30-Finger VRM Hand Pose Library
        // ---------------------------------------------------------------------

        [Test]
        public void HandPoseLibrary_30FingerPosesAndForwardPalmBasis_AreAnatomicallyAccurate()
        {
            Assert.That(MiyukiHandPoseLibrary.LeftHandFingerBones.Length, Is.EqualTo(15));
            Assert.That(MiyukiHandPoseLibrary.RightHandFingerBones.Length, Is.EqualTo(15));

            HandSignPoseProfile rock = MiyukiHandPoseLibrary.GetPoseProfile(MiyukiHandSignKind.Rock);
            HandSignPoseProfile paper = MiyukiHandPoseLibrary.GetPoseProfile(MiyukiHandSignKind.Paper);
            HandSignPoseProfile scissors = MiyukiHandPoseLibrary.GetPoseProfile(MiyukiHandSignKind.Scissors);

            // Rock: all 4 fingers deeply curled + thumb wrapped across
            Assert.That(rock.Index.ProximalCurlDeg, Is.GreaterThanOrEqualTo(80f));
            Assert.That(rock.Middle.ProximalCurlDeg, Is.GreaterThanOrEqualTo(80f));
            Assert.That(rock.Ring.ProximalCurlDeg, Is.GreaterThanOrEqualTo(80f));
            Assert.That(rock.Little.ProximalCurlDeg, Is.GreaterThanOrEqualTo(80f));
            Assert.That(rock.Thumb.ProximalCurlDeg, Is.GreaterThanOrEqualTo(48f));

            // Paper: open relaxed spread palm
            Assert.That(paper.Index.ProximalCurlDeg, Is.LessThanOrEqualTo(6f));
            Assert.That(paper.Middle.ProximalCurlDeg, Is.LessThanOrEqualTo(6f));
            Assert.That(paper.Ring.ProximalCurlDeg, Is.LessThanOrEqualTo(6f));
            Assert.That(paper.Little.ProximalCurlDeg, Is.LessThanOrEqualTo(6f));
            Assert.That(paper.Little.SplayDeg - paper.Index.SplayDeg, Is.GreaterThanOrEqualTo(20f));

            // Scissors: crisp V-sign (index+middle extended & opposite splay; ring+little curled; thumb folded)
            Assert.That(scissors.Index.ProximalCurlDeg, Is.LessThanOrEqualTo(5f));
            Assert.That(scissors.Middle.ProximalCurlDeg, Is.LessThanOrEqualTo(5f));
            Assert.That(scissors.Index.SplayDeg, Is.LessThan(-10f), "Index must splay toward thumb side to form open V.");
            Assert.That(scissors.Middle.SplayDeg, Is.GreaterThan(8f), "Middle must splay toward pinky side to form open V.");
            Assert.That(scissors.Ring.ProximalCurlDeg, Is.GreaterThanOrEqualTo(82f));
            Assert.That(scissors.Little.ProximalCurlDeg, Is.GreaterThanOrEqualTo(82f));
            Assert.That(scissors.Thumb.ProximalCurlDeg, Is.GreaterThanOrEqualTo(32f));

            // Build synthetic 30-finger VRM rig and verify ApplyBilateralHandSignPose poses all 30 finger bones cleanly
            var rig = BuildSynthetic30FingerRig(out MiyukiAvatarPoseCompositor compositor, out Transform leftHand, out Transform rightHand);
            int posedCount = MiyukiHandPoseLibrary.ApplyBilateralHandSignPose(
                MiyukiHandSignKind.Rock,
                MiyukiHandSignKind.Scissors,
                compositor,
                animator: null,
                vrmInstance: null,
                weight01: 1f);
            Assert.That(posedCount, Is.EqualTo(30), "All 30 bilateral VRM humanoid finger bones must be posed.");

            // On Right hand Scissors: index & middle proximal stay nearly straight (~15 deg splay only), while ring & little curl ~88-90 deg
            Transform rIdx = rightHand.Find("J_Bip_R_Index1");
            Transform rMid = rightHand.Find("J_Bip_R_Middle1");
            Transform rRing = rightHand.Find("J_Bip_R_Ring1");
            Transform rLit = rightHand.Find("J_Bip_R_Little1");
            Transform rThumb = rightHand.Find("J_Bip_R_Thumb1");

            Assert.That(Quaternion.Angle(Quaternion.identity, rIdx.localRotation), Is.InRange(10f, 22f));
            Assert.That(Quaternion.Angle(Quaternion.identity, rMid.localRotation), Is.InRange(8f, 20f));
            Assert.That(Quaternion.Angle(Quaternion.identity, rRing.localRotation), Is.GreaterThan(80f));
            Assert.That(Quaternion.Angle(Quaternion.identity, rLit.localRotation), Is.GreaterThan(80f));
            Assert.That(Quaternion.Angle(Quaternion.identity, rThumb.localRotation), Is.GreaterThan(34f));

            // Verify presented hand world rotation faces palm forward (+Z) and fingers upward (+Y) for both hands & all signs
            foreach (MiyukiHandSignKind sign in new[] { MiyukiHandSignKind.Rock, MiyukiHandSignKind.Paper, MiyukiHandSignKind.Scissors })
            {
                Quaternion qR = MiyukiHandPoseLibrary.ComputePresentedHandWorldRotation(rig.transform, rightHand, compositor, null, null, isLeft: false, sign);
                Quaternion qL = MiyukiHandPoseLibrary.ComputePresentedHandWorldRotation(rig.transform, leftHand, compositor, null, null, isLeft: true, sign);

                // In synthetic A-pose, Right palm rest = (-1,0,0), Left palm rest = (+1,0,0), Fingers rest = (0,-1,0)
                Assert.That(Vector3.Dot(qR * Vector3.left, Vector3.forward), Is.GreaterThan(0.90f), $"Right {sign} palm must face camera.");
                Assert.That(Vector3.Dot(qR * Vector3.down, Vector3.up), Is.GreaterThan(0.90f), $"Right {sign} fingers must point up.");
                Assert.That(Vector3.Dot(qL * Vector3.right, Vector3.forward), Is.GreaterThan(0.90f), $"Left {sign} palm must face camera.");
                Assert.That(Vector3.Dot(qL * Vector3.down, Vector3.up), Is.GreaterThan(0.90f), $"Left {sign} fingers must point up.");
            }
        }

        [Test]
        public void RpsMiniActivityService_BestOf3StateMachineCountdownAndBondXp_WorkDeterministically()
        {
            var clock = new FixedClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            using var bond = new CompanionBondAndRoutineService(repo, bus, clock, localClockProvider: () => clock.LocalNow);
            using var rps = new RpsMiniActivityService(bridge: null, bondService: bond, eventBus: bus);

            Assert.That(RpsMiniActivityService.EvaluateOutcome(MiyukiHandSignKind.Rock, MiyukiHandSignKind.Scissors), Is.EqualTo(RpsRoundOutcome.UserWin));
            Assert.That(RpsMiniActivityService.EvaluateOutcome(MiyukiHandSignKind.Paper, MiyukiHandSignKind.Scissors), Is.EqualTo(RpsRoundOutcome.MiyukiWin));
            Assert.That(RpsMiniActivityService.EvaluateOutcome(MiyukiHandSignKind.Scissors, MiyukiHandSignKind.Scissors), Is.EqualTo(RpsRoundOutcome.Tie));

            Assert.That(rps.StartMatch(30f), Is.True);
            Assert.That(rps.Phase, Is.EqualTo(RpsActivityPhase.WaitingForMove));

            // Round 1 with real Jan-Ken-Pon countdown via Tick
            RpsRoundResult? resolved = null;
            rps.OnRoundResolved += r => resolved = r;
            rps.PlayChoice(MiyukiHandSignKind.Paper, forcedMiyukiChoice: MiyukiHandSignKind.Scissors, skipCountdown: false);
            Assert.That(rps.Phase, Is.EqualTo(RpsActivityPhase.Countdown));
            for (int i = 0; i < 6; i++) rps.Tick(0.20f);
            Assert.That(resolved.HasValue, Is.True);
            Assert.That(resolved.Value.Outcome, Is.EqualTo(RpsRoundOutcome.MiyukiWin));
            Assert.That(resolved.Value.MiyukiMove, Is.EqualTo(MiyukiHandSignKind.Scissors));
            Assert.That(rps.MiyukiWins, Is.EqualTo(1));
            Assert.That(rps.Phase, Is.EqualTo(RpsActivityPhase.RoundReveal));

            // Round 2: Tie
            RpsRoundResult tie = rps.PlayChoice(MiyukiHandSignKind.Rock, forcedMiyukiChoice: MiyukiHandSignKind.Rock, skipCountdown: true);
            Assert.That(tie.Outcome, Is.EqualTo(RpsRoundOutcome.Tie));
            Assert.That(rps.Ties, Is.EqualTo(1));
            Assert.That(tie.IsMatchComplete, Is.False);

            // Round 3: User wins 1-1
            RpsRoundResult userWin = rps.PlayChoice(MiyukiHandSignKind.Rock, forcedMiyukiChoice: MiyukiHandSignKind.Scissors, skipCountdown: true);
            Assert.That(userWin.Outcome, Is.EqualTo(RpsRoundOutcome.UserWin));
            Assert.That(rps.UserWins, Is.EqualTo(1));
            Assert.That(userWin.IsMatchComplete, Is.False);

            // Round 4: Miyuki wins 2-1 -> MatchComplete + single Bond XP payout
            int xpBefore = bond.CurrentTrustXp;
            RpsRoundResult finalRound = rps.PlayChoice(MiyukiHandSignKind.Paper, forcedMiyukiChoice: MiyukiHandSignKind.Scissors, skipCountdown: true);
            Assert.That(finalRound.IsMatchComplete, Is.True);
            Assert.That(finalRound.BondXpAwarded, Is.GreaterThanOrEqualTo(20));
            Assert.That(rps.Phase, Is.EqualTo(RpsActivityPhase.MatchComplete));
            Assert.That(bond.CurrentTrustXp, Is.EqualTo(xpBefore + finalRound.BondXpAwarded));
            Assert.That(string.IsNullOrWhiteSpace(finalRound.ReactionLineJp), Is.False);
        }

        // ---------------------------------------------------------------------
        // 3. Pictionary / Doodle Guess (Strictly RAM-Only + Offline Classifier + Loopback Guard)
        // ---------------------------------------------------------------------

        [Test]
        public async Task DoodleGuess_InMemory320x240_ZeroDiskWrites_OfflineClassifierAndLoopbackGuard()
        {
            var clock = new FixedClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            using var bond = new CompanionBondAndRoutineService(repo, bus, clock, localClockProvider: () => clock.LocalNow);
            var mockVlm = new RecordingVisionLlmProvider();

            string[] filesBefore = Directory.GetFiles(_tempDir, "*", SearchOption.AllDirectories);

            using var doodle = new DoodleGuessActivityService(
                storage: null,
                llmProvider: mockVlm,
                bridge: null,
                bondService: bond,
                eventBus: bus);

            doodle.StartSession("Cat", 45f);
            Assert.That(doodle.CanvasTexture, Is.Not.Null);
            Assert.That(doodle.CanvasTexture.width, Is.EqualTo(320));
            Assert.That(doodle.CanvasTexture.height, Is.EqualTo(240));
            Assert.That(doodle.CanvasTexture.hideFlags, Is.EqualTo(HideFlags.HideAndDontSave));

            // Draw sample Cat strictly in RAM, verify Undo & PNG Base64 encode
            doodle.DrawSampleCozyDoodle("Cat");
            int strokeCountBeforeUndo = doodle.Strokes.Count;
            Assert.That(strokeCountBeforeUndo, Is.GreaterThanOrEqualTo(6));
            Assert.That(doodle.UndoLastStroke(), Is.True);
            Assert.That(doodle.Strokes.Count, Is.EqualTo(strokeCountBeforeUndo - 1));
            doodle.DrawSampleCozyDoodle("Cat");

            string b64 = doodle.EncodeCanvasPngBase64InMemory(out int pngLen);
            Assert.That(pngLen, Is.GreaterThan(200));
            Assert.That(string.IsNullOrEmpty(b64), Is.False);

            // 1. Non-loopback URL MUST be rejected without invoking ILlmProvider and fall back to offline heuristic
            doodle.SetVlmUrlOverrideForTests("https://evil.remote.example/v1/chat/completions");
            int xpBefore = bond.CurrentTrustXp;
            DoodleGuessResult rejectedRes = await doodle.RequestGuessNowAsync();
            Assert.That(rejectedRes.RejectedNonLoopbackUrl, Is.True);
            Assert.That(rejectedRes.UsedLiveVlm, Is.False);
            Assert.That(mockVlm.CallCount, Is.EqualTo(0), "Non-loopback VLM URL MUST NEVER invoke ILlmProvider!");
            Assert.That(doodle.RejectedNonLoopbackUrlCount, Is.EqualTo(1));
            Assert.That(rejectedRes.GuessedLabel, Is.EqualTo("Cat"));
            Assert.That(rejectedRes.MatchedPrompt, Is.True);
            Assert.That(rejectedRes.BondXpAwarded, Is.GreaterThan(0));
            Assert.That(bond.CurrentTrustXp, Is.EqualTo(xpBefore + rejectedRes.BondXpAwarded));

            // Private LAN IP is also non-loopback and MUST be rejected
            doodle.StartSession("Star", 45f);
            doodle.DrawSampleCozyDoodle("Star");
            doodle.SetVlmUrlOverrideForTests("http://192.168.1.50:1234/v1");
            DoodleGuessResult lanRejected = await doodle.RequestGuessNowAsync();
            Assert.That(lanRejected.RejectedNonLoopbackUrl, Is.True);
            Assert.That(mockVlm.CallCount, Is.EqualTo(0));
            Assert.That(lanRejected.GuessedLabel, Is.EqualTo("Star"));

            // 2. Valid loopback URL streams RAM-encoded PNG Base64 to local Vision LLM
            doodle.StartSession("Cat", 45f);
            doodle.DrawSampleCozyDoodle("Cat");
            doodle.SetVlmUrlOverrideForTests("http://127.0.0.1:1234/v1");
            DoodleGuessResult liveRes = await doodle.RequestGuessNowAsync();
            Assert.That(liveRes.UsedLiveVlm, Is.True);
            Assert.That(liveRes.RejectedNonLoopbackUrl, Is.False);
            Assert.That(mockVlm.CallCount, Is.EqualTo(1));
            Assert.That(mockVlm.LastRequest.ImageMimeType, Is.EqualTo("image/png"));
            Assert.That(mockVlm.LastRequest.ImageBase64Jpeg.Length, Is.GreaterThan(200));
            Assert.That(liveRes.GuessedLabel, Is.EqualTo("Cat"));
            Assert.That(liveRes.MatchedPrompt, Is.True);

            // 3. VLM non-matching & partial-word replies MUST NOT falsely match target prompt or award Bond XP!
            mockVlm.ReplyText = "Hmm, that looks like a bright yellow banana!";
            doodle.StartSession("Cat", 45f);
            doodle.DrawSampleCozyDoodle("Cat");
            doodle.SetVlmUrlOverrideForTests("http://127.0.0.1:1234/v1");
            int xpBeforeUnrelated = bond.CurrentTrustXp;
            DoodleGuessResult unrelatedVlm = await doodle.RequestGuessNowAsync();
            Assert.That(unrelatedVlm.UsedLiveVlm, Is.True);
            Assert.That(unrelatedVlm.MatchedPrompt, Is.False, "Unrelated VLM guess must NOT falsely match target prompt.");
            Assert.That(unrelatedVlm.GuessedLabel, Is.EqualTo(string.Empty));
            Assert.That(unrelatedVlm.BondXpAwarded, Is.EqualTo(0));
            Assert.That(bond.CurrentTrustXp, Is.EqualTo(xpBeforeUnrelated));

            mockVlm.ReplyText = "You are starting a nice sketchy line!";
            doodle.StartSession("Star", 45f);
            doodle.DrawSampleCozyDoodle("Star");
            DoodleGuessResult partialWordVlm = await doodle.RequestGuessNowAsync();
            Assert.That(partialWordVlm.MatchedPrompt, Is.False, "'starting' must NOT falsely match whole word 'Star'.");
            Assert.That(partialWordVlm.BondXpAwarded, Is.EqualTo(0));

            // 4. ConfirmCorrectGuess guards blank canvas (no XP exploit) & awards once when strokes exist
            doodle.StartSession("Heart", 45f);
            Assert.That(doodle.ConfirmCorrectGuess(), Is.EqualTo(0), "Blank canvas must never award ConfirmCorrectGuess XP.");
            doodle.DrawSampleCozyDoodle("Heart");
            Assert.That(doodle.ConfirmCorrectGuess(), Is.EqualTo(18));
            Assert.That(doodle.ConfirmCorrectGuess(), Is.EqualTo(0), "Already-solved prompt must not double-award XP.");

            // 5. Deterministic offline classifier covers ALL 8 cozy prompts + off-center translation invariance + single-dot/NaN safety
            doodle.SetVlmUrlOverrideForTests(string.Empty);
            foreach (string prompt in DoodleGuessActivityService.CozyPrompts)
            {
                doodle.StartSession(prompt, 45f);
                doodle.DrawSampleCozyDoodle(prompt);
                var guess = DoodleGuessActivityService.ClassifyStrokesOffline(doodle.Strokes);
                Assert.That(guess.Label, Is.EqualTo(prompt), $"Offline classifier must recognize canonical '{prompt}' doodle.");

                // Shift every stroke off-center (-0.16, -0.12) and verify translation invariance
                var shifted = new List<DoodleStroke>(doodle.Strokes.Count);
                for (int s = 0; s < doodle.Strokes.Count; s++)
                {
                    var st = new DoodleStroke(doodle.Strokes[s].Color, doodle.Strokes[s].BrushRadiusPx);
                    for (int p = 0; p < doodle.Strokes[s].NormalizedPoints.Count; p++)
                    {
                        Vector2 pt = doodle.Strokes[s].NormalizedPoints[p];
                        st.NormalizedPoints.Add(new Vector2(Mathf.Clamp01(pt.x - 0.16f), Mathf.Clamp01(pt.y - 0.12f)));
                    }
                    shifted.Add(st);
                }
                var shiftedGuess = DoodleGuessActivityService.ClassifyStrokesOffline(shifted);
                Assert.That(shiftedGuess.Label, Is.EqualTo(prompt), $"Offline classifier must remain translation-invariant for off-center '{prompt}'.");
            }

            // Single-dot & NaN resilience
            var edgeStroke = new DoodleStroke(new Color32(0, 0, 0, 255), 4);
            edgeStroke.NormalizedPoints.Add(new Vector2(float.NaN, 0.5f));
            edgeStroke.NormalizedPoints.Add(new Vector2(0.4f, 0.4f));
            Assert.DoesNotThrow(() => DoodleGuessActivityService.ClassifyStrokesOffline(new[] { edgeStroke }));

            // 6. Explicit zero-disk-write verification (excluding bond state encrypted file if saved in repo, verify ZERO PNG/doodle files!)
            string[] filesAfter = Directory.GetFiles(_tempDir, "*", SearchOption.AllDirectories);
            for (int i = 0; i < filesAfter.Length; i++)
            {
                string ext = Path.GetExtension(filesAfter[i]).ToLowerInvariant();
                Assert.That(ext, Is.Not.EqualTo(".png").And.Not.EqualTo(".jpg").And.Not.EqualTo(".bmp"),
                    $"Doodle Guess must NEVER write image files to disk! Found: {filesAfter[i]}");
            }
            string doodleSourcePath = Path.Combine(Application.dataPath, "Scripts", "Services", "Activities", "DoodleGuessActivityService.cs");
            string doodleSrc = File.ReadAllText(doodleSourcePath);
            Assert.That(doodleSrc, Does.Not.Contain("System.IO"));
            Assert.That(doodleSrc, Does.Not.Contain("File.Write"));
            Assert.That(doodleSrc, Does.Not.Contain("FileStream"));
            Assert.That(filesBefore, Is.Not.Null);
        }

        // ---------------------------------------------------------------------
        // 4. RAG Study Trivia / Flashcard Blitz (Indexed Docs + 0-Doc Offline Fallback)
        // ---------------------------------------------------------------------

        [Test]
        public void StudyTriviaBlitz_WithIndexedRagDocs_AndWithZeroDocsFallbackDeck_WorksAndAwardsBondXp()
        {
            var clock = new FixedClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            using var bond = new CompanionBondAndRoutineService(repo, bus, clock, localClockProvider: () => clock.LocalNow);
            var rag = new LocalRagStudyService(repo, llmProvider: null, eventBus: bus, clock: clock);
            using var trivia = new StudyTriviaActivityService(rag, bridge: null, bondService: bond, eventBus: bus);

            Assert.That(StudyTriviaActivityService.BuiltInDeckCount, Is.GreaterThanOrEqualTo(10));

            // 1. Zero-doc automatic fallback to curated Cozy Study Deck
            Assert.That(trivia.StartBlitz(60f), Is.True);
            Assert.That(trivia.UsedOfflineFallbackDeck, Is.True);
            Assert.That(trivia.TotalQuestions, Is.EqualTo(5));
            Assert.That(trivia.CurrentCard, Is.Not.Null);

            int xpBeforeFallback = bond.CurrentTrustXp;
            // Answer Q1, Q2, Q3 correctly (3x streak), Q4 wrong (hint shown), Q5 correctly -> complete + Bond XP
            for (int q = 0; q < 5; q++)
            {
                RagQuizCardDto card = trivia.CurrentCard;
                Assert.That(card, Is.Not.Null);
                string pick = q == 3 ? "DEFINITELY_WRONG_OPTION" : card.answer;
                TriviaAnswerResult res = trivia.SubmitAnswer(pick);
                if (q == 3)
                {
                    Assert.That(res.IsCorrect, Is.False);
                    Assert.That(res.CurrentStreak, Is.EqualTo(0));
                    Assert.That(res.MiyukiFeedback, Does.Contain("Hint:"));
                }
                else
                {
                    Assert.That(res.IsCorrect, Is.True);
                }

                if (q == 4)
                {
                    Assert.That(res.IsBlitzComplete, Is.True);
                    Assert.That(res.CorrectCount, Is.EqualTo(4));
                    Assert.That(res.MaxStreak, Is.EqualTo(3));
                    Assert.That(res.BondXpAwarded, Is.GreaterThanOrEqualTo(25));
                }
            }
            Assert.That(trivia.IsComplete, Is.True);
            Assert.That(bond.CurrentTrustXp, Is.EqualTo(xpBeforeFallback + trivia.LastBondXpAwarded));

            // 2. Indexed RAG document powers Trivia Blitz directly via LocalRagStudyService
            RagDocumentRecordDto doc = rag.IngestText(
                "quantum_notes.md",
                "# Quantum Optics\nPhoton entanglement correlates polarization states across arbitrary spatial distances.\n## Superposition\nCoherent qubits evolve unitarily under Hamiltonian transformations.",
                "md",
                out string err);
            Assert.That(doc, Is.Not.Null, err);

            int xpBeforeRag = bond.CurrentTrustXp;
            Assert.That(trivia.StartBlitz(75f, doc.docId), Is.True);
            Assert.That(trivia.UsedOfflineFallbackDeck, Is.False, "Indexed RAG document must drive Trivia Blitz directly.");
            Assert.That(trivia.CurrentCard.fileName, Is.EqualTo("quantum_notes.md"));

            var seenRagQuestions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int q = 0; q < 5; q++)
            {
                RagQuizCardDto card = trivia.CurrentCard;
                Assert.That(seenRagQuestions.Add(card.question.Trim()), Is.True, "5-question Trivia Blitz must never repeat duplicate RAG questions.");
                TriviaAnswerResult res = trivia.SubmitAnswer(card.answer);
                Assert.That(res.IsCorrect, Is.True);
            }
            Assert.That(trivia.IsComplete, Is.True);
            Assert.That(trivia.CorrectCount, Is.EqualTo(5));
            Assert.That(bond.CurrentTrustXp, Is.EqualTo(xpBeforeRag + trivia.LastBondXpAwarded));

            // 3. Timeout with 0 answers omits "+0 Bond XP" and awards 0 XP
            Assert.That(trivia.StartBlitz(45f), Is.True);
            for (int t = 0; t < 200 && !trivia.IsComplete; t++) trivia.Tick(0.25f);
            Assert.That(trivia.IsComplete, Is.True);
            Assert.That(trivia.LastBondXpAwarded, Is.EqualTo(0));
            Assert.That(trivia.LastFeedbackText, Does.Not.Contain("+0 Bond XP"));
        }

        // ---------------------------------------------------------------------
        // 5. Desktop UI Line Caps, Zero P/Invoke Boundary, Non-Overlap & ASMR/Zen Hide
        // ---------------------------------------------------------------------

        [Test]
        public void CozyActivitiesUi_LineCapsZeroDllImportLayoutNonOverlapAndZenHide_Pass()
        {
            string uiDir = Path.Combine(Application.dataPath, "Scripts", "UI");
            string builderPath = Path.Combine(uiDir, "Builders", "CozyActivitiesBuilder.cs");
            string controllerPath = Path.Combine(uiDir, "Controllers", "CozyActivitiesController.cs");
            string studioHudPath = Path.Combine(uiDir, "Controllers", "StudioHudAndStoryController.cs");
            string companionUiPath = Path.Combine(uiDir, "DesktopCompanionUi.cs");

            Assert.That(File.ReadAllLines(builderPath).Length, Is.LessThan(650));
            Assert.That(File.ReadAllLines(controllerPath).Length, Is.LessThan(650));
            Assert.That(File.ReadAllLines(studioHudPath).Length, Is.LessThan(650));
            Assert.That(File.ReadAllLines(companionUiPath).Length, Is.LessThan(650));

            Assert.That(File.ReadAllText(builderPath), Does.Not.Contain("DllImport"));
            Assert.That(File.ReadAllText(controllerPath), Does.Not.Contain("DllImport"));

            var camGo = new GameObject("CozyUiTestCam");
            _created.Add(camGo);
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var clock = new FixedClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var bond = new CompanionBondAndRoutineService(repo, bus, clock, localClockProvider: () => clock.LocalNow);
            var rag = new LocalRagStudyService(repo, llmProvider: null, eventBus: bus, clock: clock);
            var rps = new RpsMiniActivityService(null, bond, bus);
            var doodle = new DoodleGuessActivityService(repo, null, null, bond, bus);
            var trivia = new StudyTriviaActivityService(rag, null, bond, bus);

            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService(bond);
            ctx.RegisterService(rag);
            ctx.RegisterService(rps);
            ctx.RegisterService(doodle);
            ctx.RegisterService(trivia);
            ctx.RegisterService(new MiyukiStoryController());

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                DesktopUiView view = ui.View;
                view.ApplyWindowLayout(DesktopWindowMode.Studio);
                ui.SetWorkspaceMode(DesktopWorkspaceMode.Companion);
                Canvas.ForceUpdateCanvases();

                Assert.That(view.CozyActivitiesView, Is.Not.Null);
                Assert.That(view.CozyActivitiesView.PlayPillRoot.activeInHierarchy, Is.True);

                // Play pill sits cleanly in the QuickPills row right of Watch • Study (244+106=350 -> 356)
                // and cleanly left of Bond HUD (482) in Companion mode; and cleanly left of Squad (142) in Creative mode!
                float watchRight = view.StudioWatchRagPillRect.anchoredPosition.x + view.StudioWatchRagPillRect.sizeDelta.x;
                float pillLeft = view.CozyActivitiesView.PlayPillRect.anchoredPosition.x;
                float pillRight = pillLeft + view.CozyActivitiesView.PlayPillRect.sizeDelta.x;
                float bondLeft = 640f - view.BondHudView.Rect.sizeDelta.x * 0.5f;
                Assert.That(pillLeft, Is.GreaterThanOrEqualTo(watchRight + 4f), "Companion Play pill must clear Watch • Study pill.");
                Assert.That(pillRight, Is.LessThanOrEqualTo(bondLeft - 8f), "Play pill must clear Bond HUD badge.");

                ui.SetWorkspaceMode(DesktopWorkspaceMode.Creative);
                Canvas.ForceUpdateCanvases();
                float creativePillRight = view.CozyActivitiesView.PlayPillRect.anchoredPosition.x + view.CozyActivitiesView.PlayPillRect.sizeDelta.x;
                float squadLeft = view.StudioSquadPillRect.anchoredPosition.x;
                Assert.That(creativePillRight, Is.LessThanOrEqualTo(squadLeft - 8f), "Creative Play pill must clear Squad pill.");
                ui.SetWorkspaceMode(DesktopWorkspaceMode.Companion);

                // If Creative pill becomes active in Companion mode, Play pill dynamically moves to clear slot (x=142) without overlap!
                view.CreativeStudioView.PillRect.gameObject.SetActive(true);
                ui.Tick(0.016f);
                Assert.That(view.CozyActivitiesView.PlayPillRect.anchoredPosition.x, Is.EqualTo(142f).Within(1f),
                    "Play pill must shift to open slot when Creative pill occupies x=356.");
                view.CreativeStudioView.PillRect.gameObject.SetActive(false);

                // Tab switching cancels inactive desk activities (zero ghost background timers!) + brush size quick-pick cycles
                ui.OpenCozyPlayDrawer(1); // TabRps
                Assert.That(rps.IsActive, Is.True);
                view.CozyActivitiesView.TabDoodleButton.onClick.Invoke();
                Assert.That(rps.IsActive, Is.False, "Switching from RPS to Doodle must cancel background RPS timer.");
                Assert.That(doodle.IsActive, Is.True);
                Assert.That(view.CozyActivitiesView.DoodleBrushSizeLabel.text, Is.EqualTo("Pen: M"));
                view.CozyActivitiesView.DoodleBrushSizeButton.onClick.Invoke();
                Assert.That(view.CozyActivitiesView.DoodleBrushSizeLabel.text, Is.EqualTo("Pen: L"));
                view.CozyActivitiesView.DoodleBrushSizeButton.onClick.Invoke();
                Assert.That(view.CozyActivitiesView.DoodleBrushSizeLabel.text, Is.EqualTo("Pen: S"));

                // Opening Trivia stops Doodle; Zen mode hides both pill & drawer and cancels Trivia
                ui.OpenCozyPlayDrawer(3); // TabTrivia
                Assert.That(doodle.IsActive, Is.False);
                Assert.That(trivia.IsActive, Is.True);
                Assert.That(view.CozyActivitiesView.DrawerRoot.activeInHierarchy, Is.True);
                Assert.That(view.CozyActivitiesView.TabTriviaBody.activeSelf, Is.True);

                ui.SetZenMode(true);
                ui.Tick(0.016f);
                Assert.That(view.CozyActivitiesView.PlayPillRoot.activeInHierarchy, Is.False);
                Assert.That(view.CozyActivitiesView.DrawerRoot.activeInHierarchy, Is.False);
                Assert.That(trivia.IsActive, Is.False, "Closing/hiding Play drawer in Zen mode must cancel background Trivia timer.");

                ui.SetZenMode(false);
                ui.Tick(0.016f);
                Assert.That(view.CozyActivitiesView.PlayPillRoot.activeInHierarchy, Is.True);
            }
            finally
            {
                ui.Shutdown();
                rps.Dispose();
                doodle.Dispose();
                trivia.Dispose();
                bond.Dispose();
            }
        }

        private GameObject BuildSynthetic30FingerRig(
            out MiyukiAvatarPoseCompositor compositor,
            out Transform leftHand,
            out Transform rightHand)
        {
            var root = new GameObject("Synthetic30FingerRig");
            _created.Add(root);

            Transform hips = CreateBone("J_Bip_C_Hips", root.transform, new Vector3(0f, 0.94f, 0f));
            Transform spine = CreateBone("J_Bip_C_Spine", hips, new Vector3(0f, 0.14f, 0f));
            Transform chest = CreateBone("J_Bip_C_Chest", spine, new Vector3(0f, 0.10f, 0f));
            Transform upperChest = CreateBone("J_Bip_C_UpperChest", chest, new Vector3(0f, 0.08f, 0f));
            Transform neck = CreateBone("J_Bip_C_Neck", upperChest, new Vector3(0f, 0.10f, 0f));
            CreateBone("J_Bip_C_Head", neck, new Vector3(0f, 0.07f, 0f));

            Transform lShoulder = CreateBone("J_Bip_L_Shoulder", upperChest, new Vector3(-0.08f, 0.08f, 0f));
            Transform lUpper = CreateBone("J_Bip_L_UpperArm", lShoulder, new Vector3(-0.08f, 0f, 0f));
            Transform lLower = CreateBone("J_Bip_L_LowerArm", lUpper, new Vector3(0f, -0.26f, 0f));
            leftHand = CreateBone("J_Bip_L_Hand", lLower, new Vector3(0f, -0.24f, 0f));
            BuildSyntheticHandFingers(leftHand, isLeft: true);

            Transform rShoulder = CreateBone("J_Bip_R_Shoulder", upperChest, new Vector3(0.08f, 0.08f, 0f));
            Transform rUpper = CreateBone("J_Bip_R_UpperArm", rShoulder, new Vector3(0.08f, 0f, 0f));
            Transform rLower = CreateBone("J_Bip_R_LowerArm", rUpper, new Vector3(0f, -0.26f, 0f));
            rightHand = CreateBone("J_Bip_R_Hand", rLower, new Vector3(0f, -0.24f, 0f));
            BuildSyntheticHandFingers(rightHand, isLeft: false);

            compositor = new MiyukiAvatarPoseCompositor();
            compositor.RebindHumanoidBoneReferences(root.transform, null, null, null);
            compositor.CaptureRestPoses(root.transform, characterAnimator: null, vrmInstance: null);
            return root;
        }

        private static void BuildSyntheticHandFingers(Transform hand, bool isLeft)
        {
            string side = isLeft ? "L" : "R";
            string[] digits = { "Thumb", "Index", "Middle", "Ring", "Little" };
            float[] zOffsets = { 0.036f, 0.024f, 0.008f, -0.008f, -0.024f };
            for (int d = 0; d < digits.Length; d++)
            {
                Transform b1 = CreateBone($"J_Bip_{side}_{digits[d]}1", hand, new Vector3(0f, -0.06f, zOffsets[d]));
                Transform b2 = CreateBone($"J_Bip_{side}_{digits[d]}2", b1, new Vector3(0f, -0.03f, 0f));
                CreateBone($"J_Bip_{side}_{digits[d]}3", b2, new Vector3(0f, -0.025f, 0f));
            }
        }

        private static Transform CreateBone(string name, Transform parent, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            return go.transform;
        }
    }
}

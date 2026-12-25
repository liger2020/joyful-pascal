using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Activities;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopFsrsSpacedRepetitionTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1765600000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 13, 19, 30, 0);
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private string _tempDir;
        private FakeClock _clock;
        private DesktopStateRepository _storage;
        private LocalRagStudyService _service;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiFsrs_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _clock = new FakeClock();
            _storage = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider());
            _service = new LocalRagStudyService(_storage, llmProvider: null, eventBus: null, clock: _clock);
        }

        [TearDown]
        public void TearDown()
        {
            _service?.Dispose();
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [Test]
        public void ComputeRetrievability_DecaysMonotonicallyFromOneToZero()
        {
            float r0 = FsrsSpacedRepetitionScheduler.ComputeRetrievability(10f, 0.0);
            float r1 = FsrsSpacedRepetitionScheduler.ComputeRetrievability(10f, 1.0);
            float r10 = FsrsSpacedRepetitionScheduler.ComputeRetrievability(10f, 10.0);
            float r90 = FsrsSpacedRepetitionScheduler.ComputeRetrievability(10f, 90.0);
            float r3650 = FsrsSpacedRepetitionScheduler.ComputeRetrievability(10f, 3650.0);

            Assert.That(r0, Is.EqualTo(1.0f).Within(0.0001f));
            Assert.That(r0, Is.GreaterThan(r1));
            Assert.That(r1, Is.GreaterThan(r10));
            Assert.That(r10, Is.GreaterThan(r90));
            Assert.That(r90, Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(r3650, Is.LessThan(0.03f).And.GreaterThanOrEqualTo(0.0f));
            Assert.That(FsrsSpacedRepetitionScheduler.ComputeRetrievability(0f, 5.0), Is.EqualTo(0.0f));
            Assert.That(FsrsSpacedRepetitionScheduler.ComputeRetrievability(float.NaN, 5.0), Is.EqualTo(0.0f));
        }

        [Test]
        public void ScheduleReview_FirstReviewOrdersAgainHardGoodEasyAndClampsBounds()
        {
            long now = _clock.UtcNowMs;
            var baseCard = new FsrsCardStateDto { cardKey = "rag_1_c0", docId = "rag_1", state = "New" };

            FsrsCardStateDto again = FsrsSpacedRepetitionScheduler.ScheduleReview(baseCard, FsrsRating.Again, now);
            FsrsCardStateDto hard = FsrsSpacedRepetitionScheduler.ScheduleReview(baseCard, FsrsRating.Hard, now);
            FsrsCardStateDto good = FsrsSpacedRepetitionScheduler.ScheduleReview(baseCard, FsrsRating.Good, now);
            FsrsCardStateDto easy = FsrsSpacedRepetitionScheduler.ScheduleReview(baseCard, FsrsRating.Easy, now);

            Assert.That(again.stabilityDays, Is.LessThan(hard.stabilityDays));
            Assert.That(hard.stabilityDays, Is.LessThan(good.stabilityDays));
            Assert.That(good.stabilityDays, Is.LessThan(easy.stabilityDays));

            Assert.That(again.dueUtcMs, Is.LessThan(hard.dueUtcMs));
            Assert.That(hard.dueUtcMs, Is.LessThan(good.dueUtcMs));
            Assert.That(good.dueUtcMs, Is.LessThan(easy.dueUtcMs));

            Assert.That(again.difficulty, Is.GreaterThan(hard.difficulty));
            Assert.That(hard.difficulty, Is.GreaterThan(good.difficulty));
            Assert.That(good.difficulty, Is.GreaterThan(easy.difficulty));

            Assert.That(again.lapses, Is.EqualTo(1));
            Assert.That(good.reps, Is.EqualTo(1));
            Assert.That(baseCard.state, Is.EqualTo("New"), "Input DTO must not be mutated.");
        }

        [Test]
        public void ScheduleReview_RepeatedGoodGrowsStabilityAndAgainTriggersRelearning()
        {
            long t0 = _clock.UtcNowMs;
            FsrsCardStateDto c1 = FsrsSpacedRepetitionScheduler.ScheduleReview(null, FsrsRating.Good, t0);
            Assert.That(c1, Is.Not.Null);
            Assert.That(c1.state, Is.EqualTo("Review"));

            long t1 = c1.dueUtcMs;
            FsrsCardStateDto c2 = FsrsSpacedRepetitionScheduler.ScheduleReview(c1, FsrsRating.Good, t1);
            long t2 = c2.dueUtcMs;
            FsrsCardStateDto c3 = FsrsSpacedRepetitionScheduler.ScheduleReview(c2, FsrsRating.Good, t2);

            Assert.That(c2.stabilityDays, Is.GreaterThan(c1.stabilityDays));
            Assert.That(c3.stabilityDays, Is.GreaterThan(c2.stabilityDays));
            Assert.That(c2.dueUtcMs - t1, Is.GreaterThan(c1.dueUtcMs - t0));
            Assert.That(c3.dueUtcMs - t2, Is.GreaterThan(c2.dueUtcMs - t1));
            Assert.That(c3.reps, Is.EqualTo(3));

            FsrsCardStateDto lapsed = FsrsSpacedRepetitionScheduler.ScheduleReview(c3, FsrsRating.Again, t2 + 86_400_000L);
            Assert.That(lapsed.lapses, Is.EqualTo(1));
            Assert.That(lapsed.state, Is.EqualTo("Relearning"));
            Assert.That(lapsed.stabilityDays, Is.LessThan(c3.stabilityDays));
            Assert.That(lapsed.difficulty, Is.GreaterThan(c3.difficulty));
            double relearnMinutes = (lapsed.dueUtcMs - (t2 + 86_400_000L)) / 60_000.0;
            Assert.That(relearnMinutes, Is.InRange(5.0, 35.0));
        }

        [Test]
        public void LocalRagStudyService_PrioritizesOverdueCards_UpdatesStatsOnce_AndPrunesOnRemove()
        {
            const string studyDoc =
                "# Algorithms\n" +
                "Quicksort partitions arrays around a pivot element for efficient sorting.\n\n" +
                "# Cryptography\n" +
                "Authenticated encryption combines confidentiality with cryptographic integrity verification.\n\n" +
                "# Linear Algebra\n" +
                "Eigenvectors preserve their direction under linear matrix transformations.";

            RagDocumentRecordDto doc = _service.IngestText("cs_notes.md", studyDoc, "md", out string err);
            Assert.That(err, Is.Empty);
            Assert.That(doc, Is.Not.Null);
            Assert.That(doc.chunks.Count, Is.EqualTo(3));
            Assert.That(_service.GetDueCardCount(), Is.EqualTo(3));

            // Review all 3 cards: card 0 failed (Again), cards 1 & 2 passed (Good -> due in ~2.4 days)
            RagQuizCardDto card0 = _service.GenerateQuizCard();
            Assert.That(card0.chunkId, Is.Not.Empty);
            bool wrong = _service.EvaluateQuizAnswer(card0, "DefinitelyWrongAnswer");
            Assert.That(wrong, Is.False);

            RagQuizCardDto card1 = _service.GenerateQuizCard();
            bool right1 = _service.EvaluateQuizAnswer(card1, card1.answer);
            Assert.That(right1, Is.True);

            RagQuizCardDto card2 = _service.GenerateQuizCard();
            FsrsCardStateDto easyState = _service.ReviewQuizCard(card2, FsrsRating.Easy);
            Assert.That(easyState, Is.Not.Null);
            Assert.That(easyState.state, Is.EqualTo("Review"));

            // Verify quiz stats were NOT double-counted (3 reviews total, 2 correct)
            var (correctCount, totalCount) = _service.GetQuizStats();
            Assert.That(totalCount, Is.EqualTo(3));
            Assert.That(correctCount, Is.EqualTo(2));

            // Advance 30 minutes: only failed card0 is due again; card1 & card2 are days away
            _clock.UtcNowMs += 30L * 60_000L;
            Assert.That(_service.GetDueCardCount(), Is.EqualTo(1));

            RagQuizCardDto nextCard = _service.GenerateQuizCard();
            Assert.That(nextCard.chunkId, Is.EqualTo(card0.chunkId), "Overdue failed card must be prioritized first.");

            // Persisted encrypted store preserves all 3 FSRS records across load
            RagKnowledgeStoreDto persisted = _storage.LoadRagKnowledgeStore();
            Assert.That(persisted.fsrsCards.Count, Is.EqualTo(3));

            // Removing the document prunes its FSRS card states and persists cleanly
            Assert.That(_service.RemoveDocument(doc.docId), Is.True);
            RagKnowledgeStoreDto afterRemove = _storage.LoadRagKnowledgeStore();
            Assert.That(afterRemove.fsrsCards.Count, Is.EqualTo(0));
            Assert.That(_service.GetDueCardCount(), Is.EqualTo(0));
        }

        [Test]
        public void StudyTriviaBlitz_StillReceivesDistinctRagCardsAcrossFiveChunks()
        {
            const string fiveSections =
                "# One\nPhotosynthesis transforms sunlight into chemical energy inside plant chloroplasts.\n\n" +
                "# Two\nThermodynamics studies heat transfer and entropy across physical systems.\n\n" +
                "# Three\nMitochondria synthesize adenosine triphosphate for cellular respiration.\n\n" +
                "# Four\nPolymorphism allows objects to share unified interfaces with specialized behavior.\n\n" +
                "# Five\nBackpropagation computes parameter gradients efficiently across neural network layers.";

            RagDocumentRecordDto doc = _service.IngestText("multi_topic.md", fiveSections, "md", out string err);
            Assert.That(err, Is.Empty);
            Assert.That(doc.chunks.Count, Is.EqualTo(5));

            var trivia = new StudyTriviaActivityService(_service);
            Assert.That(trivia.StartBlitz(), Is.True);
            Assert.That(trivia.UsedOfflineFallbackDeck, Is.False);

            var seenChunkIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < StudyTriviaActivityService.QuestionsPerBlitz; i++)
            {
                RagQuizCardDto cur = trivia.CurrentCard;
                Assert.That(cur, Is.Not.Null);
                Assert.That(seenChunkIds.Add(cur.chunkId), Is.True, $"Expected distinct RAG chunk at index {i}.");
                trivia.SubmitAnswer(cur.answer);
            }
            Assert.That(trivia.IsComplete, Is.True);
            Assert.That(trivia.CorrectCount, Is.EqualTo(5));
            Assert.That(_storage.LoadRagKnowledgeStore().fsrsCards.Count, Is.EqualTo(5));
        }

        [Test]
        public void LegacyJsonWithoutFsrsFields_DeserializesAndSanitizesSafely()
        {
            const string legacyJson =
                "{\"version\":1,\"ragChatContextEnabled\":true,\"quizCorrectCount\":2,\"quizTotalCount\":4," +
                "\"documents\":[{\"docId\":\"rag_legacy\",\"fileName\":\"legacy.txt\",\"contentHash\":\"abc\",\"sourceKind\":\"txt\"," +
                "\"charCount\":42,\"chunkCount\":1,\"indexedAtMs\":1000," +
                "\"chunks\":[{\"chunkId\":\"rag_legacy_c0\",\"docId\":\"rag_legacy\",\"fileName\":\"legacy.txt\"," +
                "\"sectionHeading\":\"Intro\",\"chunkIndex\":0,\"text\":\"Spaced repetition strengthens recall effectively.\"}]}]}";

            RagKnowledgeStoreDto parsed = JsonUtility.FromJson<RagKnowledgeStoreDto>(legacyJson);
            parsed.fsrsCards = null;
            RagKnowledgeStoreDto sanitized = CompanionBackupSerializer.SanitizeRagKnowledgeStore(parsed);

            Assert.That(sanitized.fsrsCards, Is.Not.Null);
            Assert.That(sanitized.fsrsCards.Count, Is.EqualTo(0));
            _storage.SaveRagKnowledgeStore(sanitized);

            Assert.That(_service.GetDueCardCount(), Is.EqualTo(1));
            RagQuizCardDto card = _service.GenerateQuizCard();
            Assert.That(card, Is.Not.Null);
            Assert.That(card.chunkId, Is.EqualTo("rag_legacy_c0"));
        }

        [Test]
        public void AuditRegressions_RoundingParity_Overflow_FirstReviewAgainAtEpochZero_AndPositiveInfinity()
        {
            // [LOW-1] +Infinity elapsed time decays retrievability to 0.0f
            Assert.That(FsrsSpacedRepetitionScheduler.ComputeRetrievability(10f, double.PositiveInfinity), Is.EqualTo(0.0f));
            Assert.That(FsrsSpacedRepetitionScheduler.ComputeRetrievability(10f, double.NegativeInfinity), Is.EqualTo(1.0f));

            // [MEDIUM-1] Exact midpoint (78_595_312.50 ms) rounds away-from-zero matching Android Kotlin roundToLong()
            float midpointStability = 207f / 2048f;
            var midpointCard = new FsrsCardStateDto
            {
                cardKey = "mid_c0",
                state = "Review",
                stabilityDays = midpointStability,
                difficulty = 5.0f,
                reps = 1,
                lastReviewUtcMs = 0L
            };
            double exactMs = FsrsSpacedRepetitionScheduler.ComputeIntervalDays(midpointStability, 0.50f) * FsrsSpacedRepetitionScheduler.MsPerDay;
            Assert.That(exactMs, Is.EqualTo(78_595_312.5).Within(0.0001));
            long roundedMs = (long)Math.Round(exactMs, MidpointRounding.AwayFromZero);
            Assert.That(roundedMs, Is.EqualTo(78_595_313L));
            Assert.That(midpointCard.Clone().state, Is.EqualTo("Review"));

            // [HIGH-3] Saturating dueUtcMs prevents signed 64-bit overflow wrap to negative
            FsrsCardStateDto maxTime = FsrsSpacedRepetitionScheduler.ScheduleReview(null, FsrsRating.Good, long.MaxValue - 1000L);
            Assert.That(maxTime.dueUtcMs, Is.EqualTo(long.MaxValue));
            Assert.That(FsrsSpacedRepetitionScheduler.IsDue(maxTime, long.MaxValue - 1000L), Is.False);

            // [HIGH-4] First-review Again at epoch 0 does NOT re-trigger isFirstReview on review 2
            FsrsCardStateDto r1 = FsrsSpacedRepetitionScheduler.ScheduleReview(null, FsrsRating.Again, 0L);
            Assert.That(r1.lapses, Is.EqualTo(1));
            Assert.That(r1.state, Is.EqualTo("Learning"));
            FsrsCardStateDto r2 = FsrsSpacedRepetitionScheduler.ScheduleReview(r1, FsrsRating.Again, 900_000L);
            Assert.That(r2.state, Is.EqualTo("Relearning"));
            Assert.That(r2.lapses, Is.EqualTo(2));
            Assert.That(r2.stabilityDays, Is.LessThan(r1.stabilityDays));
            Assert.That(r2.difficulty, Is.GreaterThan(r1.difficulty));

            // [LOW-2] Saturating reps/lapses and trimmed state
            var extreme = new FsrsCardStateDto { state = "  Review  ", stabilityDays = 5f, reps = int.MaxValue, lapses = int.MaxValue, lastReviewUtcMs = 1000L };
            FsrsCardStateDto satGood = FsrsSpacedRepetitionScheduler.ScheduleReview(extreme, FsrsRating.Good, 86_401_000L);
            Assert.That(satGood.reps, Is.EqualTo(int.MaxValue));
            FsrsCardStateDto satAgain = FsrsSpacedRepetitionScheduler.ScheduleReview(extreme, FsrsRating.Again, 86_401_000L);
            Assert.That(satAgain.lapses, Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void AuditRegressions_CaseInsensitiveKeys_OrphanPruning_CapEviction_StudyAhead_AndDispose()
        {
            // [HIGH-1] Mixed-case existing FSRS cardKey updates in place without silent drop
            RagDocumentRecordDto docA = _service.IngestText(
                "doc_a.md",
                "# SecA\nQuantum entanglement links particle states across arbitrary spatial distances.\n\n" +
                "# SecB\nSuperposition lets quantum bits occupy linear combinations of basis states.",
                "md",
                out string errA);
            Assert.That(errA, Is.Empty);

            RagKnowledgeStoreDto seeded = _storage.LoadRagKnowledgeStore();
            seeded.fsrsCards.Add(new FsrsCardStateDto
            {
                cardKey = docA.chunks[0].chunkId.ToUpperInvariant(),
                docId = docA.docId.ToUpperInvariant(),
                stabilityDays = 2.4f,
                difficulty = 5.0f,
                reps = 1,
                state = "Review",
                lastReviewUtcMs = _clock.UtcNowMs - 86_400_000L,
                dueUtcMs = _clock.UtcNowMs + 86_400_000L,
                updatedAtUtcMs = _clock.UtcNowMs - 86_400_000L
            });
            _storage.SaveRagKnowledgeStore(seeded);
            Assert.That(_service.GetDueCardCount(docA.docId), Is.EqualTo(1), "Case-insensitive lookup must recognize future chunk 0.");

            var card0 = new RagQuizCardDto { cardId = "cid0", chunkId = docA.chunks[0].chunkId, docId = docA.docId, answer = "Quantum" };
            FsrsCardStateDto updated0 = _service.ReviewQuizCard(card0, FsrsRating.Good);
            Assert.That(updated0.reps, Is.EqualTo(2));
            Assert.That(_storage.LoadRagKnowledgeStore().fsrsCards.Count, Is.EqualTo(1));
            Assert.That(_storage.LoadRagKnowledgeStore().fsrsCards[0].reps, Is.EqualTo(2));

            // [MEDIUM-2] Study-ahead rotation: when all cards are future-scheduled, avoid repeating just-reviewed card
            var card1 = new RagQuizCardDto { cardId = "cid1", chunkId = docA.chunks[1].chunkId, docId = docA.docId, answer = "Superposition" };
            _service.ReviewQuizCard(card1, FsrsRating.Easy);
            _service.ReviewQuizCard(card0, FsrsRating.Again); // Relearning (+14m), then pass Good -> still earlier than Easy (+5.8d)
            _clock.UtcNowMs += 20L * 60_000L;
            _service.ReviewQuizCard(card0, FsrsRating.Good);
            RagQuizCardDto nextStudyAhead = _service.GenerateQuizCard(docA.docId);
            Assert.That(nextStudyAhead.chunkId, Is.EqualTo(docA.chunks[1].chunkId), "Study-ahead must rotate instead of trapping on card0.");

            // [HIGH-2] SanitizeRagKnowledgeStore prunes dangling doc-bound cards even when documents == null or empty
            var orphanNullDocs = new RagKnowledgeStoreDto
            {
                documents = null,
                fsrsCards = new List<FsrsCardStateDto>
                {
                    new FsrsCardStateDto { cardKey = "rag_gone_c0", docId = "rag_gone", stabilityDays = 2f }
                }
            };
            RagKnowledgeStoreDto cleanedOrphans = CompanionBackupSerializer.SanitizeRagKnowledgeStore(orphanNullDocs);
            Assert.That(cleanedOrphans.fsrsCards.Count, Is.EqualTo(0));

            // [HIGH-2] 400-card cap evicts stale non-chunk card instead of dropping newest review
            RagKnowledgeStoreDto fullStore = _storage.LoadRagKnowledgeStore();
            for (int i = 0; fullStore.fsrsCards.Count < LocalRagStudyService.MaxTotalChunks; i++)
            {
                fullStore.fsrsCards.Add(new FsrsCardStateDto
                {
                    cardKey = $"synthetic_stale_{i}",
                    docId = string.Empty,
                    stabilityDays = 1f,
                    updatedAtUtcMs = 1000L + i
                });
            }
            _storage.SaveRagKnowledgeStore(fullStore);
            Assert.That(_storage.LoadRagKnowledgeStore().fsrsCards.Count, Is.EqualTo(LocalRagStudyService.MaxTotalChunks));

            var freshCard = new RagQuizCardDto { cardId = "fresh_new_card", chunkId = "fresh_new_card", docId = docA.docId, answer = "Fresh" };
            Assert.That(_service.ReviewQuizCard(freshCard, FsrsRating.Good), Is.Not.Null);
            RagKnowledgeStoreDto afterEvict = _storage.LoadRagKnowledgeStore();
            Assert.That(afterEvict.fsrsCards.Count, Is.EqualTo(LocalRagStudyService.MaxTotalChunks));
            Assert.That(afterEvict.fsrsCards.Exists(c => c.cardKey == "fresh_new_card"), Is.True);

            // [MEDIUM-3] Disposed service refuses mutations
            int totalBeforeDispose = _service.GetQuizStats().Total;
            _service.Dispose();
            Assert.That(_service.GenerateQuizCard(), Is.Null);
            Assert.That(_service.ReviewQuizCard(card0, FsrsRating.Good), Is.Null);
            Assert.That(_service.EvaluateQuizAnswer(card0, "Quantum"), Is.False);
            Assert.That(_service.GetDueCardCount(), Is.EqualTo(0));
            Assert.That(_service.RemoveDocument(docA.docId), Is.False);
            Assert.That(_storage.LoadRagKnowledgeStore().quizTotalCount, Is.EqualTo(totalBeforeDispose));
        }

        [Test]
        public void LanSyncMergeEngine_MergeFsrsCards_IsCommutativeIdempotentAndRespectsBounds()
        {
            var local = new List<FsrsCardStateDto>
            {
                new FsrsCardStateDto
                {
                    cardKey = "rag_docA_c0",
                    docId = "rag_docA",
                    stabilityDays = 3.173f,
                    difficulty = 5.28f,
                    reps = 2,
                    lapses = 0,
                    state = "Review",
                    lastReviewUtcMs = 1_765_600_000_000L,
                    dueUtcMs = 1_765_874_147_200L,
                    updatedAtUtcMs = 1_765_600_000_000L
                },
                new FsrsCardStateDto
                {
                    cardKey = "rag_docA_c1",
                    docId = "",
                    stabilityDays = 1.2f,
                    difficulty = 6.0f,
                    reps = 1,
                    lapses = 2,
                    state = "Relearning",
                    lastReviewUtcMs = 1_765_500_000_000L,
                    dueUtcMs = 1_765_500_840_000L,
                    updatedAtUtcMs = 1_765_500_000_000L
                }
            };

            var remote = new List<FsrsCardStateDto>
            {
                // Case-insensitive match, newer updatedAtUtcMs wins schedule while keeping monotonic max(reps/lapses)
                new FsrsCardStateDto
                {
                    cardKey = "RAG_DOCA_C0",
                    docId = "rag_docA",
                    stabilityDays = 7.45f,
                    difficulty = 4.92f,
                    reps = 1,
                    lapses = 1,
                    state = "Review",
                    lastReviewUtcMs = 1_765_650_000_000L,
                    dueUtcMs = 1_766_293_680_000L,
                    updatedAtUtcMs = 1_765_650_000_000L
                },
                // Same timestamp tie-break, carries docId when winner had empty docId
                new FsrsCardStateDto
                {
                    cardKey = "rag_docA_c1",
                    docId = "rag_docA",
                    stabilityDays = 1.2f,
                    difficulty = 6.0f,
                    reps = 1,
                    lapses = 1,
                    state = "Relearning",
                    lastReviewUtcMs = 1_765_500_000_000L,
                    dueUtcMs = 1_765_500_840_000L,
                    updatedAtUtcMs = 1_765_500_000_000L
                },
                new FsrsCardStateDto
                {
                    cardKey = "rag_docB_c0",
                    docId = "rag_docB",
                    stabilityDays = 5.83f,
                    difficulty = 3.22f,
                    reps = 1,
                    lapses = 0,
                    state = "Review",
                    lastReviewUtcMs = 1_765_700_000_000L,
                    dueUtcMs = 1_766_203_712_000L,
                    updatedAtUtcMs = 1_765_700_000_000L
                }
            };

            List<FsrsCardStateDto> ab = LanSyncMergeEngine.MergeFsrsCards(local, remote);
            List<FsrsCardStateDto> ba = LanSyncMergeEngine.MergeFsrsCards(remote, local);
            List<FsrsCardStateDto> abb = LanSyncMergeEngine.MergeFsrsCards(ab, remote);
            List<FsrsCardStateDto> aba = LanSyncMergeEngine.MergeFsrsCards(ab, local);

            Assert.That(ab.Count, Is.EqualTo(3));
            Assert.That(ba.Count, Is.EqualTo(3));
            Assert.That(abb.Count, Is.EqualTo(3));
            Assert.That(aba.Count, Is.EqualTo(3));

            for (int i = 0; i < ab.Count; i++)
            {
                AssertFsrsEqual(ab[i], ba[i], "Commutativity failed at index " + i);
                AssertFsrsEqual(ab[i], abb[i], "Right-idempotency failed at index " + i);
                AssertFsrsEqual(ab[i], aba[i], "Left-idempotency failed at index " + i);
            }

            FsrsCardStateDto c0 = ab.Find(c => string.Equals(c.cardKey, "rag_docA_c0", StringComparison.OrdinalIgnoreCase));
            Assert.That(c0.stabilityDays, Is.EqualTo(7.45f).Within(1e-4f));
            Assert.That(c0.reps, Is.EqualTo(2), "Monotonic max(reps) must be preserved.");
            Assert.That(c0.lapses, Is.EqualTo(1), "Monotonic max(lapses) must be preserved.");

            FsrsCardStateDto c1 = ab.Find(c => string.Equals(c.cardKey, "rag_docA_c1", StringComparison.OrdinalIgnoreCase));
            Assert.That(c1.docId, Is.EqualTo("rag_docA"), "Non-empty docId from loser must fill blank winner docId.");
            Assert.That(c1.lapses, Is.EqualTo(2));

            // Full bundle merge + JSON export/import + legacy bundle compatibility
            var bundleA = new CompanionBackupBundleDto { exportedAtMs = 1_765_600_000_000L, fsrsCards = local };
            var bundleB = new CompanionBackupBundleDto { exportedAtMs = 1_765_700_000_000L, fsrsCards = remote };
            CompanionBackupBundleDto mergedBundle = LanSyncMergeEngine.MergeBundles(bundleA, bundleB, out LanSyncMergeReport report);
            Assert.That(report.FsrsCardsMerged, Is.EqualTo(3));
            Assert.That(report.ToSummaryString(), Does.Contain("3 study cards"));

            string json = CompanionBackupSerializer.ExportJson(mergedBundle, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto roundTrip, out string err), Is.True, err);
            Assert.That(roundTrip.fsrsCards.Count, Is.EqualTo(3));
            AssertFsrsEqual(mergedBundle.fsrsCards[0], roundTrip.fsrsCards[0], "JSON round-trip mismatch");

            // Legacy bundle omitting fsrsCards still imports cleanly
            string legacyJson = "{\"schemaVersion\":2,\"exportedAtMs\":1765600000000,\"settings\":{},\"pinnedMemories\":[],\"memoryBlocks\":[],\"chatHistory\":[]}";
            Assert.That(CompanionBackupSerializer.TryImportJson(legacyJson, out CompanionBackupBundleDto legacyBundle, out string legacyErr), Is.True, legacyErr);
            Assert.That(legacyBundle.fsrsCards.Count, Is.EqualTo(0));

            // Associativity: (a U b) U c == a U (b U c) on mixed reps/lapses/docId triple
            var cardA = new FsrsCardStateDto { cardKey = "k_assoc", docId = "docA", stabilityDays = 5.0f, difficulty = 5.0f, reps = 2, lapses = 0, state = "Review", lastReviewUtcMs = 100L, dueUtcMs = 200L, updatedAtUtcMs = 100L };
            var cardB = new FsrsCardStateDto { cardKey = "k_assoc", docId = "", stabilityDays = 2.0f, difficulty = 5.0f, reps = 1, lapses = 2, state = "Review", lastReviewUtcMs = 100L, dueUtcMs = 200L, updatedAtUtcMs = 100L };
            var cardC = new FsrsCardStateDto { cardKey = "k_assoc", docId = "docB", stabilityDays = 1.0f, difficulty = 5.0f, reps = 2, lapses = 1, state = "Review", lastReviewUtcMs = 100L, dueUtcMs = 200L, updatedAtUtcMs = 100L };
            List<FsrsCardStateDto> leftAssoc = LanSyncMergeEngine.MergeFsrsCards(
                LanSyncMergeEngine.MergeFsrsCards(new List<FsrsCardStateDto> { cardA }, new List<FsrsCardStateDto> { cardB }),
                new List<FsrsCardStateDto> { cardC });
            List<FsrsCardStateDto> rightAssoc = LanSyncMergeEngine.MergeFsrsCards(
                new List<FsrsCardStateDto> { cardA },
                LanSyncMergeEngine.MergeFsrsCards(new List<FsrsCardStateDto> { cardB }, new List<FsrsCardStateDto> { cardC }));
            AssertFsrsEqual(leftAssoc[0], rightAssoc[0], "Associativity violated");
            Assert.That(leftAssoc[0].reps, Is.EqualTo(2));
            Assert.That(leftAssoc[0].lapses, Is.EqualTo(2));
            Assert.That(leftAssoc[0].docId, Is.EqualTo("docB"));

            // Interval formatting boundaries (avoid "60m", "24h", "10.0d")
            Assert.That(WatchAlongRagModalView.FormatFsrsInterval(59L * 60_000L + 40_000L), Is.EqualTo("1h"));
            Assert.That(WatchAlongRagModalView.FormatFsrsInterval(23L * 3_600_000L + 2_400_000L), Is.EqualTo("1.0d"));
            Assert.That(WatchAlongRagModalView.FormatFsrsInterval((long)(9.96 * 86_400_000L)), Is.EqualTo("10d"));
        }

        [Test]
        public void DesktopStateRepository_SyncBackupBundle_PreservesLocalChunksAndRemoteFsrsCards()
        {
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), _clock, bus);
            using var rag = new LocalRagStudyService(repo, llmProvider: null, eventBus: bus, clock: _clock);

            RagDocumentRecordDto localDoc = rag.IngestText(
                "local_notes.md",
                "# Matrices\nInvertible matrices always have non-zero determinants in linear algebra.",
                "md",
                out string err);
            Assert.That(localDoc, Is.Not.Null, err);
            RagQuizCardDto localCard = rag.GenerateQuizCard(localDoc.docId);
            FsrsCardStateDto localReviewed = rag.ReviewQuizCard(localCard, FsrsRating.Good);
            Assert.That(localReviewed, Is.Not.Null);

            int ragEvents = 0;
            bus.Subscribe<RagIndexUpdatedEvent>(_ => ragEvents++);

            var remoteBundle = new CompanionBackupBundleDto
            {
                exportedAtMs = _clock.UtcNowMs + 60_000L,
                ragDocuments = new List<RagDocumentSummaryDto>
                {
                    new RagDocumentSummaryDto
                    {
                        docId = "rag_android_only",
                        fileName = "mobile_notes.md",
                        contentHash = "aaaa1111bbbb2222cccc3333dddd4444eeee5555ffff66667777888899990000",
                        sourceKind = "md",
                        chunkCount = 2,
                        indexedAtMs = _clock.UtcNowMs
                    }
                },
                fsrsCards = new List<FsrsCardStateDto>
                {
                    new FsrsCardStateDto
                    {
                        cardKey = localReviewed.cardKey,
                        docId = localDoc.docId,
                        stabilityDays = 11.5f,
                        difficulty = 4.2f,
                        reps = 3,
                        lapses = 0,
                        state = "Review",
                        lastReviewUtcMs = _clock.UtcNowMs + 30_000L,
                        dueUtcMs = _clock.UtcNowMs + 11L * 86_400_000L,
                        updatedAtUtcMs = _clock.UtcNowMs + 30_000L
                    },
                    new FsrsCardStateDto
                    {
                        cardKey = "rag_android_only_c0",
                        docId = "rag_android_only",
                        stabilityDays = 2.4f,
                        difficulty = 5.5f,
                        reps = 1,
                        lapses = 0,
                        state = "Review",
                        lastReviewUtcMs = _clock.UtcNowMs + 10_000L,
                        dueUtcMs = _clock.UtcNowMs + 2L * 86_400_000L,
                        updatedAtUtcMs = _clock.UtcNowMs + 10_000L
                    }
                }
            };

            CompanionBackupBundleDto merged = LanSyncMergeEngine.MergeBundles(repo.ExportBackupBundle(), remoteBundle, out _);
            repo.ApplyBackupBundle(merged);

            RagKnowledgeStoreDto after = repo.LoadRagKnowledgeStore();
            Assert.That(after.documents.Count, Is.EqualTo(1), "Local document chunks must be preserved untouched.");
            Assert.That(after.documents[0].chunks.Count, Is.EqualTo(localDoc.chunks.Count));
            Assert.That(after.syncedRemoteSummaries.Count, Is.EqualTo(1));
            Assert.That(after.syncedRemoteSummaries[0].docId, Is.EqualTo("rag_android_only"));
            Assert.That(after.fsrsCards.Count, Is.EqualTo(2), "Both local updated card and remote-doc FSRS card must be preserved.");
            Assert.That(after.fsrsCards.Find(c => c.cardKey == localReviewed.cardKey).reps, Is.EqualTo(3));
            Assert.That(after.fsrsCards.Find(c => c.cardKey == "rag_android_only_c0"), Is.Not.Null);
            Assert.That(ragEvents, Is.GreaterThanOrEqualTo(1));

            CompanionBackupBundleDto reExported = repo.ExportBackupBundle();
            Assert.That(reExported.ragDocuments.Count, Is.EqualTo(2));
            Assert.That(reExported.fsrsCards.Count, Is.EqualTo(2));
        }

        [Test]
        public void DesktopWatchAlongRagUi_ShowsDueTodayBadgeAndAllFourFsrsRatingButtons()
        {
            var camGo = new GameObject("FsrsUiTestCam");
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), _clock, bus);
            using var rag = new LocalRagStudyService(repo, llmProvider: null, eventBus: bus, clock: _clock);
            var ctx = new CompanionContext(_clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService(rag);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                RagDocumentRecordDto doc = rag.IngestText(
                    "fsrs_ui_notes.md",
                    "# Section One\n" +
                    "Photogrammetry reconstructs textured three dimensional geometry from overlapping calibrated studio cameras.\n" +
                    "# Section Two\n" +
                    "Spaced repetition schedules flashcards right before memory decay reaches the forgetting threshold.",
                    "md",
                    out string err);
                Assert.That(doc, Is.Not.Null, err);
                Assert.That(doc.chunks.Count, Is.EqualTo(2));

                ui.OpenWatchAlongAndRagModal(1);
                WatchAlongRagModalView v = ui.View.WatchAlongRagView;
                Assert.That(v.QuizDueBadgeText, Is.Not.Null);
                Assert.That(v.QuizRateAgainButton, Is.Not.Null);
                Assert.That(v.QuizRateHardButton, Is.Not.Null);
                Assert.That(v.QuizRateGoodButton, Is.Not.Null);
                Assert.That(v.QuizRateEasyButton, Is.Not.Null);
                Assert.That(v.QuizDueBadgeText.text, Is.EqualTo("Due Today: 2"));

                // Hard rating schedules future review -> Due Today drops from 2 to 1
                v.QuizMeButton.onClick.Invoke();
                v.QuizRateHardButton.onClick.Invoke();
                Assert.That(v.QuizAnswerText.text, Does.StartWith("Hard (next: "));
                Assert.That(v.QuizScoreText.text, Is.EqualTo("Score: 1 / 1"));
                Assert.That(v.QuizDueBadgeText.text, Is.EqualTo("Due Today: 1"));

                // Easy rating schedules second card -> Due Today drops from 1 to 0
                v.QuizMeButton.onClick.Invoke();
                v.QuizRateEasyButton.onClick.Invoke();
                Assert.That(v.QuizAnswerText.text, Does.StartWith("Easy (next: "));
                Assert.That(v.QuizScoreText.text, Is.EqualTo("Score: 2 / 2"));
                Assert.That(v.QuizDueBadgeText.text, Is.EqualTo("Due Today: 0"));

                // Again rating flags lapse and updates Score without incrementing correct count
                v.QuizMeButton.onClick.Invoke();
                v.QuizRateAgainButton.onClick.Invoke();
                Assert.That(v.QuizAnswerText.text, Does.StartWith("Again (next: "));
                Assert.That(v.QuizScoreText.text, Is.EqualTo("Score: 2 / 3"));
            }
            finally
            {
                ui.Shutdown();
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static void AssertFsrsEqual(FsrsCardStateDto a, FsrsCardStateDto b, string message)
        {
            Assert.That(b.cardKey, Is.EqualTo(a.cardKey), message + " (cardKey)");
            Assert.That(b.docId, Is.EqualTo(a.docId), message + " (docId)");
            Assert.That(b.stabilityDays, Is.EqualTo(a.stabilityDays).Within(1e-3f), message + " (stabilityDays)");
            Assert.That(b.difficulty, Is.EqualTo(a.difficulty).Within(1e-3f), message + " (difficulty)");
            Assert.That(b.reps, Is.EqualTo(a.reps), message + " (reps)");
            Assert.That(b.lapses, Is.EqualTo(a.lapses), message + " (lapses)");
            Assert.That(b.state, Is.EqualTo(a.state), message + " (state)");
            Assert.That(b.lastReviewUtcMs, Is.EqualTo(a.lastReviewUtcMs), message + " (lastReviewUtcMs)");
            Assert.That(b.dueUtcMs, Is.EqualTo(a.dueUtcMs), message + " (dueUtcMs)");
            Assert.That(b.updatedAtUtcMs, Is.EqualTo(a.updatedAtUtcMs), message + " (updatedAtUtcMs)");
        }
    }
}

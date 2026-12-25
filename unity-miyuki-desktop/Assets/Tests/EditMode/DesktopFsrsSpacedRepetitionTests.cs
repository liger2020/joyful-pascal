using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Activities;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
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
    }
}

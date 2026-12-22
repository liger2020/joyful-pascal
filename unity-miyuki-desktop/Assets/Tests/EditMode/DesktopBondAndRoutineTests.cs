using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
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
    public sealed class DesktopBondAndRoutineTests
    {
        private sealed class FixedClock : ISystemClock
        {
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 22, 8, 30, 0, DateTimeKind.Local);
            public DateTime UtcNow => LocalNow.ToUniversalTime();
            public long UtcNowMs => new DateTimeOffset(UtcNow).ToUnixTimeMilliseconds();
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private sealed class RecordingPitchVoiceProvider : IPitchVoiceProvider
        {
            public bool IsSpeaking { get; private set; }
            public string ActiveVoiceName => "RecordingTestVoice";
            public float LastRate { get; private set; }
            public float LastPitch { get; private set; }
            public string LastText { get; private set; }

            public void Speak(string text, float rate = 1f, float volume = 1f) => Speak(text, rate, volume, 1f);

            public void Speak(string text, float rate, float volume, float pitch)
            {
                LastText = text;
                LastRate = rate;
                LastPitch = pitch;
                IsSpeaking = true;
            }

            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiBondTests_" + Guid.NewGuid().ToString("N"));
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

        [Test]
        public void CircadianRoutineSchedule_ResolvesAllFourSlotsAtExactBoundariesAndHonorsOverrides()
        {
            // Exact boundary minutes
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 5, 59, 0)), Is.EqualTo(CircadianRoutineSlot.LateNightSleepy));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 6, 0, 0)), Is.EqualTo(CircadianRoutineSlot.Morning));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 10, 59, 0)), Is.EqualTo(CircadianRoutineSlot.Morning));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 11, 0, 0)), Is.EqualTo(CircadianRoutineSlot.DaytimeFocus));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 17, 59, 0)), Is.EqualTo(CircadianRoutineSlot.DaytimeFocus));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 18, 0, 0)), Is.EqualTo(CircadianRoutineSlot.EveningChill));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 22, 29, 0)), Is.EqualTo(CircadianRoutineSlot.EveningChill));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 22, 30, 0)), Is.EqualTo(CircadianRoutineSlot.LateNightSleepy));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 2, 15, 0)), Is.EqualTo(CircadianRoutineSlot.LateNightSleepy));

            // Routine override supersedes local clock
            DateTime morningClock = new DateTime(2026, 12, 22, 8, 30, 0);
            Assert.That(CircadianRoutineSchedule.ResolveSlot(morningClock, CircadianRoutineOverride.Morning), Is.EqualTo(CircadianRoutineSlot.Morning));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(morningClock, CircadianRoutineOverride.DaytimeFocus), Is.EqualTo(CircadianRoutineSlot.DaytimeFocus));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(morningClock, CircadianRoutineOverride.EveningChill), Is.EqualTo(CircadianRoutineSlot.EveningChill));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(morningClock, CircadianRoutineOverride.LateNightSleepy), Is.EqualTo(CircadianRoutineSlot.LateNightSleepy));
        }

        [Test]
        public void BondService_InteractionsDecayStreaksAndMilestoneUnlocks_WorkDeterministically()
        {
            var clock = new FixedClock { LocalNow = new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Local) };
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            DateTime currentLocal = new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Local);

            using var svc = new CompanionBondAndRoutineService(repo, bus, clock, localClockProvider: () => currentLocal);
            Assert.That(svc.CurrentRoutineSlot, Is.EqualTo(CircadianRoutineSlot.Morning));
            Assert.That(svc.CurrentBondLevel, Is.EqualTo(1));
            Assert.That(svc.CurrentEnergy01, Is.EqualTo(0.75f).Within(0.001f));
            Assert.That(svc.CurrentStateSnapshot.unlockedRewardIds.Count, Is.EqualTo(0));

            // Boosts from touch, prop (including exact enum name PropHandOff!), room, chat, focus
            svc.RecordInteraction("headpat");
            Assert.That(svc.CurrentTrustXp, Is.EqualTo(10));
            Assert.That(svc.CurrentMood, Is.EqualTo(CompanionMoodKind.Cozy));
            Assert.That(svc.CurrentDailyStreakDays, Is.EqualTo(1));

            // Regression: "PropHandOff" contains substring "hand" and must resolve to Prop (Joyful/+14 XP), NOT Shy!
            svc.RecordInteraction(AvatarInteractionKind.PropHandOff.ToString());
            Assert.That(svc.CurrentTrustXp, Is.EqualTo(24));
            Assert.That(svc.CurrentMood, Is.EqualTo(CompanionMoodKind.Joyful));

            svc.RecordInteraction("room_lamp");
            Assert.That(svc.CurrentTrustXp, Is.EqualTo(32));

            svc.RecordChatTurn();
            Assert.That(svc.CurrentTrustXp, Is.EqualTo(40));

            // Next day interaction increments daily streak (verified with both Local and Utc clock kinds)
            currentLocal = currentLocal.AddDays(1);
            svc.RecordFocusCompletion();
            Assert.That(svc.CurrentTrustXp, Is.EqualTo(65));
            Assert.That(svc.CurrentDailyStreakDays, Is.EqualTo(2));
            Assert.That(svc.CurrentMood, Is.EqualTo(CompanionMoodKind.Joyful));

            DateTime utcDay3 = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
            svc.SetClockProvider(() => utcDay3);
            svc.RecordInteraction("headpat");
            Assert.That(svc.CurrentDailyStreakDays, Is.EqualTo(3));
            svc.SetClockProvider(() => currentLocal);
            // Reset expected XP delta accounting (75 -> keep milestone checks aligned)
            Assert.That(svc.CurrentTrustXp, Is.EqualTo(75));

            // Passive decay at LateNightSleepy pulls energy toward low target & Sleepy baseline
            currentLocal = new DateTime(2026, 12, 23, 23, 30, 0, DateTimeKind.Local);
            float beforeDecay = svc.CurrentEnergy01;
            svc.AdvanceDecay(60f, persistImmediately: true);
            Assert.That(svc.CurrentRoutineSlot, Is.EqualTo(CircadianRoutineSlot.LateNightSleepy));
            Assert.That(svc.CurrentEnergy01, Is.LessThan(beforeDecay));
            Assert.That(svc.CurrentMood, Is.EqualTo(CompanionMoodKind.Sleepy));

            // Verify milestone rewards trigger cleanly at Lv.2, Lv.4, Lv.6, Lv.8
            svc.GrantTrustXp(30); // total 105 >= 100 (Lv.2)
            Assert.That(svc.CurrentBondLevel, Is.EqualTo(2));
            Assert.That(svc.HasUnlockedReward(CircadianRoutineSchedule.RewardBondStarlightLantern), Is.True);
            Assert.That(svc.HasUnlockedReward(CircadianRoutineSchedule.RewardBondHeartBowGesture), Is.False);

            svc.GrantTrustXp(260); // total 365 >= 360 (Lv.4)
            Assert.That(svc.CurrentBondLevel, Is.EqualTo(4));
            Assert.That(svc.HasUnlockedReward(CircadianRoutineSchedule.RewardBondHeartBowGesture), Is.True);

            svc.GrantTrustXp(340); // total 705 >= 700 (Lv.6)
            Assert.That(svc.CurrentBondLevel, Is.EqualTo(6));
            Assert.That(svc.HasUnlockedReward(CircadianRoutineSchedule.RewardBondVelvetRibbonAccent), Is.True);

            svc.GrantTrustXp(420); // total 1125 >= 1120 (Lv.8)
            Assert.That(svc.CurrentBondLevel, Is.EqualTo(8));
            Assert.That(svc.HasUnlockedReward(CircadianRoutineSchedule.RewardBondCrownAura), Is.True);

            // Encrypted persistence roundtrip across fresh repository instance
            svc.PersistNow();
            var reloadedRepo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            CompanionBondStateDto reloaded = reloadedRepo.LoadCompanionBondState();
            Assert.That(reloaded.trustXp, Is.EqualTo(1125));
            Assert.That(reloaded.bondLevel, Is.EqualTo(8));
            Assert.That(reloaded.dailyStreakDays, Is.EqualTo(3));
            Assert.That(reloaded.unlockedRewardIds, Does.Contain(CircadianRoutineSchedule.RewardBondCrownAura));
        }

        [Test]
        public void VoiceProsodyBounds_StrictlyClampedAcrossAllMoodsAndExtremeEnergies()
        {
            float[] testEnergies = { -2f, 0f, 0.25f, 0.5f, 0.75f, 1.0f, 5f, float.NaN, float.PositiveInfinity };
            foreach (CompanionMoodKind mood in Enum.GetValues(typeof(CompanionMoodKind)))
            {
                for (int i = 0; i < testEnergies.Length; i++)
                {
                    CompanionVoiceProsodyModifiers mod = VoiceProsodyMapper.ComputeCompanionMoodProsody(mood, testEnergies[i]);
                    Assert.That(mod.RateMultiplier, Is.InRange(0.90f, 1.08f), $"Rate out of bounds for {mood} / {testEnergies[i]}");
                    Assert.That(mod.PitchMultiplier, Is.InRange(0.95f, 1.06f), $"Pitch out of bounds for {mood} / {testEnergies[i]}");
                    Assert.That(string.IsNullOrWhiteSpace(mod.EmotionHint), Is.False);
                }
            }

            // Verify DesktopVoiceManager applies bounded rate & pitch modulation
            var voiceProvider = new RecordingPitchVoiceProvider();
            var settings = new CompanionSettingsDto { ttsEnabled = true, speechRate = 1.0f };
            var desk = new DesktopSettingsDto { neuralTtsEnabled = false, emotionProsodyEnabled = false };
            var vm = new DesktopVoiceManager(voiceProvider, companionSettings: settings, desktopSettings: desk);
            var ctx = new CompanionContext(new FixedClock(), new CompanionEventBus());
            vm.Initialize(ctx);
            try
            {
                vm.SetCompanionMoodProsody(CompanionMoodKind.Sleepy, 0.10f);
                Assert.That(vm.ActiveMoodRateMultiplier, Is.InRange(0.90f, 1.08f));
                Assert.That(vm.ActiveMoodPitchMultiplier, Is.InRange(0.95f, 1.06f));
                vm.Speak("Good night, sleep well.", isAmbient: false, emotion: "neutral");
                Assert.That(voiceProvider.LastRate, Is.InRange(0.90f, 1.08f));
                Assert.That(voiceProvider.LastPitch, Is.InRange(0.95f, 1.06f));

                vm.SetCompanionMoodProsody(CompanionMoodKind.Playful, 1.00f);
                Assert.That(vm.ActiveMoodRateMultiplier, Is.InRange(0.90f, 1.08f));
                Assert.That(vm.ActiveMoodPitchMultiplier, Is.InRange(0.95f, 1.06f));
                vm.Speak("Good morning! Let's play!", isAmbient: false, emotion: "neutral");
                Assert.That(voiceProvider.LastRate, Is.InRange(0.90f, 1.08f));
                Assert.That(voiceProvider.LastPitch, Is.InRange(0.95f, 1.06f));
                Assert.That(voiceProvider.LastRate, Is.GreaterThan(0.98f));

                // Regression: queued/prefetched neural TTS utterances must also apply mood prosody rate & emotion hint
                var neuralDesk = new DesktopSettingsDto
                {
                    neuralTtsEnabled = true,
                    emotionProsodyEnabled = true,
                    voiceLanguage = "en",
                    neuralTtsUrl = "http://127.0.0.1:8880/v1/audio/speech"
                };
                var neuralVm = new DesktopVoiceManager(voiceProvider, companionSettings: settings, desktopSettings: neuralDesk);
                neuralVm.Initialize(ctx);
                try
                {
                    neuralVm.SetCompanionMoodProsody(CompanionMoodKind.Sleepy, 0.10f);
                    neuralVm.EnqueueSpeechChunk("Sentence one while sleepy.", emotion: "neutral");
                    neuralVm.EnqueueSpeechChunk("Sentence two prefetched while sleepy.", emotion: "neutral");
                    Assert.That(neuralVm.LastKokoroPayloadJson, Does.Contain("\"emotion\":\"relaxed\""),
                        "Prefetched neutral sentence must inherit companion mood emotion hint.");
                    Assert.That(neuralVm.LastKokoroPayloadJson, Does.Not.Contain("\"speed\":1,"),
                        "Prefetched Kokoro sentence must apply sleepy mood rate modulation instead of raw base rate.");
                }
                finally
                {
                    neuralVm.Shutdown();
                }
            }
            finally
            {
                vm.Shutdown();
            }
        }

        [Test]
        public void LlmContextLine_FormatsSingleConciseLineAndInjectsIntoSystemPrompt()
        {
            string line = CircadianRoutineSchedule.FormatLlmContextLine(
                CompanionMoodKind.Cozy,
                0.72f,
                4,
                CircadianRoutineSlot.EveningChill);
            Assert.That(line, Is.EqualTo("[Companion State: Mood=Cozy, Energy=72%, Bond=Lv.4, Routine=EveningChill]"));
            Assert.That(line.Contains("\n"), Is.False);
            Assert.That(line.Contains("\r"), Is.False);

            var req = new LlmChatRequest
            {
                SystemPrompt = "You are Shiba Miyuki.",
                UserMessage = "How are you?",
                CompanionStateContextLine = line
            };
            string json = LocalLlmClient.BuildChatCompletionsPayloadJson(req, "gemma-4");
            Assert.That(json, Does.Contain("[Companion State: Mood=Cozy, Energy=72%, Bond=Lv.4, Routine=EveningChill]"));
        }

        [Test]
        public void Level1NonLockingGuarantee_AllDefaultContentUnlocked_AndBondEpisodesGateCleanly()
        {
            // 1. All 4 outfits & 2 accessories work unconditionally at Lv.1
            var wardrobeGo = new GameObject("Lv1WardrobeCheck");
            _created.Add(wardrobeGo);
            var wardrobe = wardrobeGo.AddComponent<MiyukiWardrobeController>();
            foreach (MiyukiOutfitId outfit in Enum.GetValues(typeof(MiyukiOutfitId)))
            {
                wardrobe.SetOutfit(outfit, playShimmerFx: false);
                Assert.That(wardrobe.CurrentOutfit, Is.EqualTo(outfit));
            }

            // 2. All 5 handable props stay available at Lv.1 & HeartBow survives EmotionGestureParser roundtrip
            Assert.That(Enum.GetValues(typeof(InteractivePropKind)).Length, Is.EqualTo(6)); // None + 5 props
            Assert.That(MiyukiBridgeSharedHelpers.ValidGestures.Contains("HeartBow"), Is.True);
            Assert.That(EmotionGestureParser.NormalizeGesture("HeartBow"), Is.EqualTo("HeartBow"));
            ParsedCompanionReply parsedHeartBow = EmotionGestureParser.Parse("[emotion:happy][gesture:HeartBow] Thank you!");
            Assert.That(parsedHeartBow.Gesture, Is.EqualTo("HeartBow"));

            // 3. Story episodes: ALL default episodes unlocked at Lv.1; 3 Bond episodes additive & gated
            var story = new MiyukiStoryController();
            CompanionBondStateDto lv1 = CompanionBondStateDto.CreateDefault();
            IReadOnlyList<StoryEpisode> defaultEps = story.GetDefaultEpisodes();
            IReadOnlyList<StoryEpisode> bondEps = story.GetBondEpisodes();

            Assert.That(defaultEps.Count, Is.GreaterThanOrEqualTo(7), "All existing default + arc episodes must remain present.");
            Assert.That(bondEps.Count, Is.EqualTo(3), "Exactly 3 additive Bond Milestone episodes must exist.");

            for (int i = 0; i < defaultEps.Count; i++)
            {
                Assert.That(story.IsEpisodeUnlocked(defaultEps[i].EpisodeId, lv1), Is.True,
                    $"Default episode '{defaultEps[i].EpisodeId}' MUST remain 100% unlocked at Level 1!");
            }

            // Bond episodes locked at Lv.1, unlock progressively at Lv.2, Lv.4, Lv.6
            Assert.That(story.IsEpisodeUnlocked(CircadianRoutineSchedule.BondEpisode1Id, lv1), Is.False);
            Assert.That(story.TryStartEpisodeWithBondCheck(CircadianRoutineSchedule.BondEpisode1Id, lv1), Is.False);

            var lv2 = new CompanionBondStateDto { trustXp = 100, bondLevel = 2, unlockedRewardIds = new List<string> { CircadianRoutineSchedule.RewardBondStarlightLantern } };
            Assert.That(story.IsEpisodeUnlocked(CircadianRoutineSchedule.BondEpisode1Id, lv2), Is.True);
            Assert.That(story.IsEpisodeUnlocked(CircadianRoutineSchedule.BondEpisode2Id, lv2), Is.False);
            Assert.That(story.TryStartEpisodeWithBondCheck(CircadianRoutineSchedule.BondEpisode1Id, lv2), Is.True);
            Assert.That(story.ActiveEpisode.Title, Is.EqualTo("Morning Tea & Quiet Promises"));

            var lv4 = new CompanionBondStateDto { trustXp = 360, bondLevel = 4, unlockedRewardIds = new List<string> { CircadianRoutineSchedule.RewardBondHeartBowGesture } };
            Assert.That(story.IsEpisodeUnlocked(CircadianRoutineSchedule.BondEpisode2Id, lv4), Is.True);
            Assert.That(story.IsEpisodeUnlocked(CircadianRoutineSchedule.BondEpisode3Id, lv4), Is.False);

            var lv6 = new CompanionBondStateDto { trustXp = 700, bondLevel = 6, unlockedRewardIds = new List<string> { CircadianRoutineSchedule.RewardBondVelvetRibbonAccent } };
            Assert.That(story.IsEpisodeUnlocked(CircadianRoutineSchedule.BondEpisode3Id, lv6), Is.True);
            Assert.That(story.TryStartEpisodeWithBondCheck(CircadianRoutineSchedule.BondEpisode3Id, lv6), Is.True);
            Assert.That(story.ActiveEpisode.Title, Is.EqualTo("Midnight Study & Warm Hands"));
        }

        [Test]
        public void BackupSerializer_V1AndV2BackwardCompatibility_AndIdempotentLanSyncMerge()
        {
            // Schema v1 omitting companionBondState
            const string v1Json = "{\"schemaVersion\":1,\"exportedAtMs\":1760000000000,\"pinnedMemories\":[\"Likes tea\"]}";
            Assert.That(CompanionBackupSerializer.TryImportJson(v1Json, out CompanionBackupBundleDto v1Bundle, out string v1Err), Is.True, v1Err);
            Assert.That(v1Bundle.companionBondState, Is.Not.Null);
            Assert.That(v1Bundle.companionBondState.bondLevel, Is.EqualTo(1));
            Assert.That(v1Bundle.companionBondState.mood, Is.EqualTo("Cozy"));
            Assert.That(v1Bundle.companionBondState.energy01, Is.EqualTo(0.75f).Within(0.001f));
            Assert.That(v1Bundle.companionBondState.unlockedRewardIds.Count, Is.EqualTo(0));
            Assert.That(v1Bundle.companionBondState.routineOverride, Is.EqualTo("Auto"));

            // Schema v2 omitting companionBondState
            const string v2NoBondJson = "{\"schemaVersion\":2,\"exportedAtMs\":1760000001000,\"settings\":{\"characterName\":\"Miyuki\"}}";
            Assert.That(CompanionBackupSerializer.TryImportJson(v2NoBondJson, out CompanionBackupBundleDto v2Bundle, out string v2Err), Is.True, v2Err);
            Assert.That(v2Bundle.companionBondState.bondLevel, Is.EqualTo(1));
            Assert.That(v2Bundle.companionBondState.mood, Is.EqualTo("Cozy"));
            Assert.That(v2Bundle.companionBondState.energy01, Is.EqualTo(0.75f).Within(0.001f));

            // Idempotent & commutative LAN sync merge
            var localBundle = new CompanionBackupBundleDto
            {
                exportedAtMs = 2000L,
                companionBondState = new CompanionBondStateDto
                {
                    mood = "Focused",
                    moodScore01 = 0.70f,
                    energy01 = 0.80f,
                    trustXp = 150,
                    bondLevel = 2,
                    dailyStreakDays = 3,
                    lastInteractionUtcMs = 1000L,
                    stateUpdatedUtcMs = 5000L,
                    unlockedRewardIds = new List<string> { CircadianRoutineSchedule.RewardBondStarlightLantern },
                    routineOverride = "Morning"
                }
            };
            var remoteBundle = new CompanionBackupBundleDto
            {
                exportedAtMs = 3000L,
                companionBondState = new CompanionBondStateDto
                {
                    mood = "Playful",
                    moodScore01 = 0.90f,
                    energy01 = 0.60f,
                    trustXp = 410,
                    bondLevel = 3, // stale level vs 410 XP -> mergedLevel must promote to 4!
                    dailyStreakDays = 5,
                    lastInteractionUtcMs = 2500L,
                    stateUpdatedUtcMs = 6000L,
                    unlockedRewardIds = new List<string> { CircadianRoutineSchedule.RewardBondHeartBowGesture },
                    routineOverride = "EveningChill"
                }
            };

            CompanionBackupBundleDto mergedAB = LanSyncMergeEngine.MergeBundles(localBundle, remoteBundle, out _);
            CompanionBackupBundleDto mergedABB = LanSyncMergeEngine.MergeBundles(mergedAB, remoteBundle, out _);
            CompanionBackupBundleDto mergedBA = LanSyncMergeEngine.MergeBundles(remoteBundle, localBundle, out _);

            CompanionBondStateDto b = mergedAB.companionBondState;
            Assert.That(b.trustXp, Is.EqualTo(410));
            Assert.That(b.bondLevel, Is.EqualTo(4), "Level must be max(local, remote, LevelFromXp(mergedXp)).");
            Assert.That(b.dailyStreakDays, Is.EqualTo(5));
            Assert.That(b.lastInteractionUtcMs, Is.EqualTo(2500L));
            Assert.That(b.mood, Is.EqualTo("Playful"));
            Assert.That(b.routineOverride, Is.EqualTo("EveningChill"));
            Assert.That(b.unlockedRewardIds, Is.EqualTo(new[]
            {
                CircadianRoutineSchedule.RewardBondHeartBowGesture,
                CircadianRoutineSchedule.RewardBondStarlightLantern
            }));

            // Strict idempotency merge(A, B) == merge(merge(A, B), B) AND commutativity merge(A, B) == merge(B, A)
            Assert.That(CompanionBackupSerializer.ExportJson(mergedAB, prettyPrint: false),
                Is.EqualTo(CompanionBackupSerializer.ExportJson(mergedABB, prettyPrint: false)));
            Assert.That(mergedAB.companionBondState.mood, Is.EqualTo(mergedBA.companionBondState.mood));
            Assert.That(mergedAB.companionBondState.trustXp, Is.EqualTo(mergedBA.companionBondState.trustXp));
            Assert.That(mergedAB.companionBondState.bondLevel, Is.EqualTo(mergedBA.companionBondState.bondLevel));
            Assert.That(mergedAB.companionBondState.unlockedRewardIds, Is.EqualTo(mergedBA.companionBondState.unlockedRewardIds));

            // Equal-timestamp LWW deterministic tie-breaker must also be commutative & idempotent
            var tieA = new CompanionBondStateDto { mood = "Cozy", moodScore01 = 0.6f, energy01 = 0.5f, stateUpdatedUtcMs = 9999L, routineOverride = "Auto" };
            var tieB = new CompanionBondStateDto { mood = "Joyful", moodScore01 = 0.8f, energy01 = 0.9f, stateUpdatedUtcMs = 9999L, routineOverride = "Morning" };
            CompanionBondStateDto tieAB = LanSyncMergeEngine.MergeBondStates(tieA, tieB);
            CompanionBondStateDto tieBA = LanSyncMergeEngine.MergeBondStates(tieB, tieA);
            CompanionBondStateDto tieABB = LanSyncMergeEngine.MergeBondStates(tieAB, tieB);
            Assert.That(tieAB.mood, Is.EqualTo(tieBA.mood));
            Assert.That(tieAB.mood, Is.EqualTo(tieABB.mood));
            Assert.That(tieAB.routineOverride, Is.EqualTo(tieBA.routineOverride));

            // Null-identity & milestone reward reconciliation during merge:
            // merging an active state (even with timestamp=0 & low energy) with null must preserve it verbatim,
            // and promoting bondLevel via XP must automatically reconcile all milestone rewards up to mergedLevel.
            var lowEnergyZeroTs = new CompanionBondStateDto
            {
                mood = "Cozy",
                moodScore01 = 0.40f,
                energy01 = 0.25f,
                trustXp = 700,
                bondLevel = 1,
                stateUpdatedUtcMs = 0L,
                unlockedRewardIds = new List<string>()
            };
            CompanionBondStateDto mergedWithNull = LanSyncMergeEngine.MergeBondStates(lowEnergyZeroTs, null);
            Assert.That(mergedWithNull.energy01, Is.EqualTo(0.25f).Within(0.001f));
            Assert.That(mergedWithNull.bondLevel, Is.EqualTo(6));
            Assert.That(mergedWithNull.unlockedRewardIds, Does.Contain(CircadianRoutineSchedule.RewardBondStarlightLantern));
            Assert.That(mergedWithNull.unlockedRewardIds, Does.Contain(CircadianRoutineSchedule.RewardBondHeartBowGesture));
            Assert.That(mergedWithNull.unlockedRewardIds, Does.Contain(CircadianRoutineSchedule.RewardBondVelvetRibbonAccent));
        }

        [Test]
        public void StudioBondHudBadge_FitsCleanlyInTopCenterWithZeroOverlap_AndUpdatesOnStateChange()
        {
            var camGo = new GameObject("BondHudCam");
            _created.Add(camGo);
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var clock = new FixedClock { LocalNow = new DateTime(2026, 12, 22, 8, 30, 0, DateTimeKind.Local) };
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var bondSvc = new CompanionBondAndRoutineService(repo, bus, clock, localClockProvider: () => clock.LocalNow);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService(bondSvc);
            ctx.RegisterService(new MiyukiStoryController());

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                DesktopUiView view = ui.View;
                view.ApplyWindowLayout(DesktopWindowMode.Studio);
                Canvas.ForceUpdateCanvases();

                Assert.That(view.BondHudView, Is.Not.Null);
                Assert.That(view.BondHudView.Root.activeInHierarchy, Is.True);
                Assert.That(view.BondHudView.SummaryText.text, Does.Contain("Morning"));
                Assert.That(view.BondHudView.SummaryText.text, Does.Contain("Lv.1"));

                // Geometry non-overlap check at 1280x720:
                // Top-Center stack spans centered width 316 => x=[482..798], strictly clearing Pomodoro (<=394) & Mode Switcher (>=834)
                float badgeLeft = 640f - view.BondHudView.Rect.sizeDelta.x * 0.5f;
                float badgeRight = 640f + view.BondHudView.Rect.sizeDelta.x * 0.5f;
                float pomoRight = view.StudioPomodoroRect.anchoredPosition.x + view.StudioPomodoroRect.sizeDelta.x;
                float modeLeft = 1280f + view.WorkspaceModeView.BarRect.anchoredPosition.x - view.WorkspaceModeView.BarRect.sizeDelta.x;
                Assert.That(badgeLeft, Is.GreaterThanOrEqualTo(pomoRight + 24f), "Bond badge must cleanly clear Pomodoro card.");
                Assert.That(badgeRight, Is.LessThanOrEqualTo(modeLeft - 16f), "Bond badge must cleanly clear Mode Switcher.");

                // Granting XP unlocks Lv.2..Lv.6 Bond Episodes and clicking cycles through all unlocked episodes
                bondSvc.GrantTrustXp(720);
                Assert.That(view.BondHudView.SummaryText.text, Does.Contain("Lv.6"));
                Assert.That(view.BondHudView.BondEpisodeButton.gameObject.activeSelf, Is.True);
                Assert.That(view.BondHudView.BondEpisodeLabel.text, Is.EqualTo("Ep Lv.6"));
                view.BondHudView.BondEpisodeButton.onClick.Invoke();
                Assert.That(view.BondHudView.BondEpisodeLabel.text, Is.EqualTo("Ep Lv.2"),
                    "Bond episode quick chip must cycle through Lv.6 -> Lv.2 -> Lv.4 so all unlocked episodes stay playable.");
                view.BondHudView.BondEpisodeButton.onClick.Invoke();
                Assert.That(view.BondHudView.BondEpisodeLabel.text, Is.EqualTo("Ep Lv.4"));

                // Zen mode hides Bond badge cleanly
                ui.SetZenMode(true);
                Assert.That(view.BondHudView.Root.activeInHierarchy, Is.False);
                ui.SetZenMode(false);
                Assert.That(view.BondHudView.Root.activeInHierarchy, Is.True);
            }
            finally
            {
                ui.Shutdown();
                bondSvc.Dispose();
            }
        }
    }
}

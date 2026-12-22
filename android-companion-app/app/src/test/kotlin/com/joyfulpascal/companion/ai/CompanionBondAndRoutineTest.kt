package com.joyfulpascal.companion.ai

import com.joyfulpascal.companion.data.CompanionBondState
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import java.time.LocalDate
import java.time.LocalDateTime
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class CompanionBondAndRoutineTest {

  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  @Test
  fun circadianRoutineSlots_resolveExactBoundariesAndOverrides() {
    assertEquals(
      CircadianRoutineSlot.LateNightSleepy,
      CompanionBondAndRoutineEngine.resolveSlot(LocalDateTime.of(2026, 12, 22, 5, 59))
    )
    assertEquals(
      CircadianRoutineSlot.Morning,
      CompanionBondAndRoutineEngine.resolveSlot(LocalDateTime.of(2026, 12, 22, 6, 0))
    )
    assertEquals(
      CircadianRoutineSlot.Morning,
      CompanionBondAndRoutineEngine.resolveSlot(LocalDateTime.of(2026, 12, 22, 10, 59))
    )
    assertEquals(
      CircadianRoutineSlot.DaytimeFocus,
      CompanionBondAndRoutineEngine.resolveSlot(LocalDateTime.of(2026, 12, 22, 11, 0))
    )
    assertEquals(
      CircadianRoutineSlot.DaytimeFocus,
      CompanionBondAndRoutineEngine.resolveSlot(LocalDateTime.of(2026, 12, 22, 17, 59))
    )
    assertEquals(
      CircadianRoutineSlot.EveningChill,
      CompanionBondAndRoutineEngine.resolveSlot(LocalDateTime.of(2026, 12, 22, 18, 0))
    )
    assertEquals(
      CircadianRoutineSlot.EveningChill,
      CompanionBondAndRoutineEngine.resolveSlot(LocalDateTime.of(2026, 12, 22, 22, 29))
    )
    assertEquals(
      CircadianRoutineSlot.LateNightSleepy,
      CompanionBondAndRoutineEngine.resolveSlot(LocalDateTime.of(2026, 12, 22, 22, 30))
    )

    val morningClock = { LocalDateTime.of(2026, 12, 22, 8, 30) }
    assertEquals(
      CircadianRoutineSlot.LateNightSleepy,
      CompanionBondAndRoutineEngine.resolveSlot(morningClock, CircadianRoutineOverride.LateNightSleepy)
    )
    assertEquals(
      CircadianRoutineSlot.EveningChill,
      CompanionBondAndRoutineEngine.resolveSlot(morningClock, CircadianRoutineOverride.EveningChill)
    )
  }

  @Test
  fun xpCurveInteractionsDecayAndMilestones_matchDesktopParity() {
    assertEquals(0, CompanionBondAndRoutineEngine.xpRequiredForLevel(1))
    assertEquals(100, CompanionBondAndRoutineEngine.xpRequiredForLevel(2))
    assertEquals(360, CompanionBondAndRoutineEngine.xpRequiredForLevel(4))
    assertEquals(700, CompanionBondAndRoutineEngine.xpRequiredForLevel(6))
    assertEquals(1120, CompanionBondAndRoutineEngine.xpRequiredForLevel(8))
    assertEquals(5320, CompanionBondAndRoutineEngine.xpRequiredForLevel(20))

    assertEquals(1, CompanionBondAndRoutineEngine.levelFromXp(0))
    assertEquals(2, CompanionBondAndRoutineEngine.levelFromXp(100))
    assertEquals(4, CompanionBondAndRoutineEngine.levelFromXp(360))
    assertEquals(6, CompanionBondAndRoutineEngine.levelFromXp(700))
    assertEquals(8, CompanionBondAndRoutineEngine.levelFromXp(1120))
    assertEquals(20, CompanionBondAndRoutineEngine.levelFromXp(999999))

    var state = CompanionBondState.createDefault()
    val day1 = LocalDate.of(2026, 12, 22)
    val day1Ms = 1797930000000L
    state = CompanionBondAndRoutineEngine.applyInteractionBoost(state, "headpat", day1Ms, day1)
    assertEquals(10, state.trustXp)
    assertEquals(1, state.dailyStreakDays)
    assertEquals("Cozy", state.mood)

    // Regression: "PropHandOff" contains substring "hand" and must resolve to Prop (Joyful/+14 XP), NOT Shy!
    val afterProp = CompanionBondAndRoutineEngine.applyInteractionBoost(state, "PropHandOff", day1Ms + 1000L, day1)
    assertEquals(24, afterProp.trustXp)
    assertEquals("Joyful", afterProp.mood)

    // Parity: room object click grants +8 XP Playful (matching Desktop C#)
    val afterRoom = CompanionBondAndRoutineEngine.applyInteractionBoost(afterProp, "RoomObjectClick", day1Ms + 2000L, day1)
    assertEquals(32, afterRoom.trustXp)
    assertEquals("Playful", afterRoom.mood)

    // HeartBow gesture must survive MiyukiBridgeScriptBuilder allowlist (not demoted to Idle!)
    val heartBowJs = MiyukiBridgeScriptBuilder.buildSetGesture("HeartBow", 3.0f)
    assertTrue("Expected HeartBow in JS command, got: $heartBowJs", heartBowJs.contains("\"HeartBow\""))

    val day2 = day1.plusDays(1)
    val day2Ms = day1Ms + 86_400_000L
    state = CompanionBondAndRoutineEngine.applyInteractionBoost(state, "pomodoro_focus", day2Ms, day2)
    assertEquals(35, state.trustXp)
    assertEquals(2, state.dailyStreakDays)

    val decayed = CompanionBondAndRoutineEngine.applyDecay(
      current = state,
      elapsedMinutes = 60f,
      localNow = LocalDateTime.of(2026, 12, 23, 23, 30),
      nowUtcMs = day2Ms + 3_600_000L
    )
    assertTrue("Late-night decay should reduce energy toward sleepy target", decayed.energy01 < state.energy01)
    assertEquals("Sleepy", decayed.mood)

    val lv8 = CompanionBondAndRoutineEngine.applyInteractionBoost(
      current = state,
      interactionKind = "chat",
      nowUtcMs = day2Ms + 5000L,
      localDate = day2,
      xpOverride = 1100
    )
    assertEquals(8, lv8.bondLevel)
    assertTrue(CompanionBondAndRoutineEngine.REWARD_BOND_STARLIGHT_LANTERN in lv8.unlockedRewardIds)
    assertTrue(CompanionBondAndRoutineEngine.REWARD_BOND_HEART_BOW_GESTURE in lv8.unlockedRewardIds)
    assertTrue(CompanionBondAndRoutineEngine.REWARD_BOND_VELVET_RIBBON_ACCENT in lv8.unlockedRewardIds)
    assertTrue(CompanionBondAndRoutineEngine.REWARD_BOND_CROWN_AURA in lv8.unlockedRewardIds)
  }

  @Test
  fun voiceProsodyClampingAndSingleLineLlmContext_stayStrictlyWithinBounds() {
    val energies = listOf(-1f, 0f, 0.25f, 0.5f, 0.75f, 1.0f, 3.0f, Float.NaN, Float.POSITIVE_INFINITY)
    for (mood in CompanionMoodKind.entries) {
      for (e in energies) {
        val mod = VoiceAndLipSyncManager.computeMoodProsodyModifiers(mood, e)
        assertTrue("Rate ${mod.rateMultiplier} out of [0.90, 1.08]", mod.rateMultiplier in 0.90f..1.08f)
        assertTrue("Pitch ${mod.pitchMultiplier} out of [0.95, 1.06]", mod.pitchMultiplier in 0.95f..1.06f)
        assertTrue(mod.emotionHint.isNotBlank())
      }
    }

    val line = CompanionBondAndRoutineEngine.formatLlmContextLine(
      mood = CompanionMoodKind.Cozy,
      energy01 = 0.72f,
      bondLevel = 4,
      routineSlot = CircadianRoutineSlot.EveningChill
    )
    assertEquals("[Companion State: Mood=Cozy, Energy=72%, Bond=Lv.4, Routine=EveningChill]", line)
    assertFalse(line.contains('\n'))
    assertFalse(line.contains('\r'))

    val engine = GeminiNanoEngine()
    val sysPrompt = engine.buildSystemInstructionText(
      settings = CompanionSettings(),
      pinnedMemories = emptyList(),
      ragContextChunks = emptyList(),
      companionStateContextLine = line
    )
    assertTrue(sysPrompt.contains("[Companion State: Mood=Cozy, Energy=72%, Bond=Lv.4, Routine=EveningChill]"))
  }

  @Test
  fun level1NonLockingGuarantee_andAdditiveBondStoryEpisodes() {
    val story = MiyukiStoryEngine()
    val lv1 = CompanionBondState.createDefault()

    val defaults = story.defaultEpisodes()
    val bonds = story.bondEpisodes()
    assertTrue("All existing default & arc episodes must remain", defaults.size >= 7)
    assertEquals("Exactly 3 additive Bond Milestone episodes must exist", 3, bonds.size)

    for (ep in defaults) {
      assertTrue(
        "Default episode ${ep.episodeId} MUST stay 100% unlocked at Level 1",
        story.isEpisodeUnlocked(ep.episodeId, lv1)
      )
    }

    assertFalse(story.isEpisodeUnlocked(CompanionBondAndRoutineEngine.BOND_EPISODE_1_ID, lv1))
    assertNull(story.startEpisodeWithBondCheck(CompanionBondAndRoutineEngine.BOND_EPISODE_1_ID, lv1))

    val lv2 = CompanionBondState(
      trustXp = 100,
      bondLevel = 2,
      unlockedRewardIds = listOf(CompanionBondAndRoutineEngine.REWARD_BOND_STARLIGHT_LANTERN)
    )
    assertTrue(story.isEpisodeUnlocked(CompanionBondAndRoutineEngine.BOND_EPISODE_1_ID, lv2))
    assertFalse(story.isEpisodeUnlocked(CompanionBondAndRoutineEngine.BOND_EPISODE_2_ID, lv2))
    assertNotNull(story.startEpisodeWithBondCheck(CompanionBondAndRoutineEngine.BOND_EPISODE_1_ID, lv2))
    assertEquals("Morning Tea & Quiet Promises", story.uiState.value.episodeTitle)

    val lv4 = CompanionBondState(
      trustXp = 360,
      bondLevel = 4,
      unlockedRewardIds = listOf(CompanionBondAndRoutineEngine.REWARD_BOND_HEART_BOW_GESTURE)
    )
    assertTrue(story.isEpisodeUnlocked(CompanionBondAndRoutineEngine.BOND_EPISODE_2_ID, lv4))
    assertFalse(story.isEpisodeUnlocked(CompanionBondAndRoutineEngine.BOND_EPISODE_3_ID, lv4))

    val lv6 = CompanionBondState(
      trustXp = 700,
      bondLevel = 6,
      unlockedRewardIds = listOf(CompanionBondAndRoutineEngine.REWARD_BOND_VELVET_RIBBON_ACCENT)
    )
    assertTrue(story.isEpisodeUnlocked(CompanionBondAndRoutineEngine.BOND_EPISODE_3_ID, lv6))
    assertNotNull(story.startEpisodeWithBondCheck(CompanionBondAndRoutineEngine.BOND_EPISODE_3_ID, lv6))
    assertEquals("Midnight Study & Warm Hands", story.uiState.value.episodeTitle)
  }

  @Test
  fun crossSchemaDesktopJsonParity_andV1V2OmissionBackwardCompatibility() {
    // Exact JSON payload exported by Desktop C# CompanionBackupSerializer.ExportJson
    val desktopPayloadJson = """
      {
        "schemaVersion": 2,
        "exportedAtMs": 1765200005000,
        "settings": {"characterName": "Miyuki"},
        "pinnedMemories": ["Loves matcha tea"],
        "companionBondState": {
          "mood": "Playful",
          "moodScore01": 0.84,
          "energy01": 0.79,
          "trustXp": 395,
          "bondLevel": 4,
          "dailyStreakDays": 6,
          "lastInteractionUtcMs": 1765200001000,
          "stateUpdatedUtcMs": 1765200004000,
          "unlockedRewardIds": ["reward_bond_heart_bow_gesture", "reward_bond_starlight_lantern"],
          "routineOverride": "EveningChill"
        }
      }
    """.trimIndent()

    val decoded = json.decodeFromString<CompanionSyncBundle>(desktopPayloadJson)
    val bond = decoded.companionBondState
    assertNotNull(bond)
    assertEquals("Playful", bond!!.mood)
    assertEquals(0.84f, bond.moodScore01, 0.0001f)
    assertEquals(0.79f, bond.energy01, 0.0001f)
    assertEquals(395, bond.trustXp)
    assertEquals(4, bond.bondLevel)
    assertEquals(6, bond.dailyStreakDays)
    assertEquals(1765200001000L, bond.lastInteractionUtcMs)
    assertEquals(1765200004000L, bond.stateUpdatedUtcMs)
    assertEquals(
      listOf("reward_bond_heart_bow_gesture", "reward_bond_starlight_lantern"),
      bond.unlockedRewardIds
    )
    assertEquals("EveningChill", bond.routineOverride)

    // Re-encoding emits exact Desktop camelCase keys
    val reEncoded = json.encodeToString(decoded)
    assertTrue(reEncoded.contains("\"companionBondState\""))
    assertTrue(reEncoded.contains("\"moodScore01\""))
    assertTrue(reEncoded.contains("\"stateUpdatedUtcMs\""))
    assertTrue(reEncoded.contains("\"unlockedRewardIds\""))
    assertTrue(reEncoded.contains("\"routineOverride\""))

    // Backward compatibility: v1 and v2 payloads omitting companionBondState
    val v1Json = """{"schemaVersion":1,"exportedAtMs":1760000000000,"pinnedMemories":["Legacy v1"]}"""
    val v1Bundle = json.decodeFromString<CompanionSyncBundle>(v1Json)
    assertNull(v1Bundle.companionBondState)
    val v1Sanitized = CompanionBondAndRoutineEngine.sanitize(v1Bundle.companionBondState)
    assertEquals(1, v1Sanitized.bondLevel)
    assertEquals("Cozy", v1Sanitized.mood)
    assertEquals(0.75f, v1Sanitized.energy01, 0.0001f)
    assertTrue(v1Sanitized.unlockedRewardIds.isEmpty())
    assertEquals("Auto", v1Sanitized.routineOverride)

    val v2NoBondJson = """{"schemaVersion":2,"exportedAtMs":1760000001000,"settings":{"characterName":"Miyuki"}}"""
    val v2Bundle = json.decodeFromString<CompanionSyncBundle>(v2NoBondJson)
    val mergedWithLegacy = LanSyncMergeEngine.mergeBundles(v2Bundle, v2Bundle).first.companionBondState
    assertNotNull(mergedWithLegacy)
    assertEquals(1, mergedWithLegacy!!.bondLevel)
    assertEquals("Cozy", mergedWithLegacy.mood)
    assertEquals(0.75f, mergedWithLegacy.energy01, 0.0001f)
  }

  @Test
  fun lanSyncBondMerge_isIdempotentCommutativeAndMatchesDesktopTieBreaker() {
    val local = CompanionBondState(
      mood = "Focused",
      moodScore01 = 0.70f,
      energy01 = 0.80f,
      trustXp = 150,
      bondLevel = 2,
      dailyStreakDays = 3,
      lastInteractionUtcMs = 1000L,
      stateUpdatedUtcMs = 5000L,
      unlockedRewardIds = listOf(CompanionBondAndRoutineEngine.REWARD_BOND_STARLIGHT_LANTERN),
      routineOverride = "Morning"
    )
    val remote = CompanionBondState(
      mood = "Playful",
      moodScore01 = 0.90f,
      energy01 = 0.60f,
      trustXp = 410,
      bondLevel = 3, // stale level vs 410 XP -> must promote to 4!
      dailyStreakDays = 5,
      lastInteractionUtcMs = 2500L,
      stateUpdatedUtcMs = 6000L,
      unlockedRewardIds = listOf(CompanionBondAndRoutineEngine.REWARD_BOND_HEART_BOW_GESTURE),
      routineOverride = "EveningChill"
    )

    val mergedAB = LanSyncMergeEngine.mergeBondStates(local, remote)
    val mergedABB = LanSyncMergeEngine.mergeBondStates(mergedAB, remote)
    val mergedBA = LanSyncMergeEngine.mergeBondStates(remote, local)

    assertEquals(410, mergedAB.trustXp)
    assertEquals(4, mergedAB.bondLevel)
    assertEquals(5, mergedAB.dailyStreakDays)
    assertEquals(2500L, mergedAB.lastInteractionUtcMs)
    assertEquals("Playful", mergedAB.mood)
    assertEquals("EveningChill", mergedAB.routineOverride)
    assertEquals(
      listOf(
        CompanionBondAndRoutineEngine.REWARD_BOND_HEART_BOW_GESTURE,
        CompanionBondAndRoutineEngine.REWARD_BOND_STARLIGHT_LANTERN
      ),
      mergedAB.unlockedRewardIds
    )

    // Strict idempotency & commutativity
    assertEquals(mergedAB, mergedABB)
    assertEquals(mergedAB, mergedBA)

    // Deterministic tie-breaker when stateUpdatedUtcMs are equal (must match C# String.CompareOrdinal!)
    val tieA = CompanionBondState(mood = "Cozy", moodScore01 = 0.6f, energy01 = 0.5f, stateUpdatedUtcMs = 9999L, routineOverride = "Auto")
    val tieB = CompanionBondState(mood = "Joyful", moodScore01 = 0.8f, energy01 = 0.9f, stateUpdatedUtcMs = 9999L, routineOverride = "Morning")
    val tieAB = LanSyncMergeEngine.mergeBondStates(tieA, tieB)
    val tieBA = LanSyncMergeEngine.mergeBondStates(tieB, tieA)
    val tieABB = LanSyncMergeEngine.mergeBondStates(tieAB, tieB)
    assertEquals("Joyful", tieAB.mood)
    assertEquals(tieAB, tieBA)
    assertEquals(tieAB, tieABB)

    // Null-identity & milestone reward reconciliation during merge (mirrors Desktop LanSyncMergeEngine.MergeBondStates 1:1)
    val zeroTsLowEnergy = CompanionBondState(
      mood = "Cozy",
      moodScore01 = 0.40f,
      energy01 = 0.25f,
      trustXp = 700,
      bondLevel = 1,
      stateUpdatedUtcMs = 0L,
      unlockedRewardIds = emptyList()
    )
    val mergedNull = LanSyncMergeEngine.mergeBondStates(zeroTsLowEnergy, null)
    assertEquals(0.25f, mergedNull.energy01, 0.0001f)
    assertEquals(6, mergedNull.bondLevel)
    assertTrue(CompanionBondAndRoutineEngine.REWARD_BOND_STARLIGHT_LANTERN in mergedNull.unlockedRewardIds)
    assertTrue(CompanionBondAndRoutineEngine.REWARD_BOND_HEART_BOW_GESTURE in mergedNull.unlockedRewardIds)
    assertTrue(CompanionBondAndRoutineEngine.REWARD_BOND_VELVET_RIBBON_ACCENT in mergedNull.unlockedRewardIds)
  }
}

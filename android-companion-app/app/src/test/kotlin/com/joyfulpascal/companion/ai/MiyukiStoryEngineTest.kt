package com.joyfulpascal.companion.ai

import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.DailyFocusBucket
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.MemoryCategory
import com.joyfulpascal.companion.data.StoryArcProgress
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test

class MiyukiStoryEngineTest {

  @Test
  fun curatedAsmrEpisode_setsAsmrHeadRestFaceCameraAndWhisperFlag() {
    val engine = MiyukiStoryEngine(localHourProvider = { 22 })
    assertEquals("late_night_asmr_rest", engine.resolveTimeOfDayEpisodeId())

    val presentation = engine.startTimeOfDayEpisode()
    assertNotNull(presentation)
    assertEquals("AsmrHeadRest", presentation?.activity)
    assertEquals("face", presentation?.cameraPreset)
    assertTrue(presentation?.isAsmrWhisper == true)
    assertTrue(presentation?.japaneseLine?.isNotBlank() == true)
    assertTrue(engine.uiState.value.isActive)

    // Selecting choice 0 advances to beat 1 still in ASMR
    val nextOutcome = engine.selectChoice(0)
    assertNotNull(nextOutcome?.presentation)
    assertEquals("AsmrHeadRest", nextOutcome?.presentation?.activity)
    assertTrue(engine.uiState.value.isActive)

    // Dismissing closes story bar
    engine.dismissStory()
    assertFalse(engine.uiState.value.isActive)
  }

  @Test
  fun threeDayResearchArc_persistsFlagsAndAdvancesAcrossCalendarDays() {
    var currentDay = "2026-12-09"
    var persistedArcs: List<StoryArcProgress> = emptyList()
    val engine = MiyukiStoryEngine(
      todayDateProvider = { currentDay },
      onArcProgressPersist = { persistedArcs = it }
    )

    // Day 1 start -> pick choice unlocking flag_outline_ready -> complete Day 1
    val day1Start = engine.startOrResumeStoryArc()
    assertEquals("arc_research_day1", engine.uiState.value.episodeId)
    assertNotNull(day1Start)

    val day1Choice = engine.selectChoice(0) // unlocks flag_outline_ready -> beat 1
    assertNotNull(day1Choice?.presentation)
    engine.selectChoice(0) // finishes Day 1

    val afterDay1 = engine.getArcProgress()
    assertTrue("flag_outline_ready" in afterDay1.unlockedFlags)
    assertTrue("arc_research_day1" in afterDay1.completedChapterIds)
    assertEquals("2026-12-09", afterDay1.lastChapterDateIso)
    assertTrue(persistedArcs.isNotEmpty())

    // Next calendar day automatically advances to Day 2 with carryover flag context
    currentDay = "2026-12-10"
    val day2Start = engine.startOrResumeStoryArc()
    assertEquals("arc_research_day2", engine.uiState.value.episodeId)
    assertTrue(day2Start?.englishLine?.contains("Day 1's outline") == true)

    // Enriched continuation prompt weaves MemoryBlocks, DailyFocus, WorkPeriod, Weather & ArcFlags
    val contOutcome = engine.selectChoice(
      choiceIndex = 1,
      settings = CompanionSettings(workPeriod = "Sunset", weatherPreset = "CherryBlossoms"),
      memoryBlocks = listOf(
        MemoryBlock(id = "m1", category = MemoryCategory.Identity, content = "User name is Sora", isPinned = true)
      ),
      dailyFocusHistory = listOf(
        DailyFocusBucket(dateIso = "2026-12-10", focusMinutes = 65, sessions = 2)
      )
    )
    val enriched = contOutcome?.continuation?.enrichedPrompt.orEmpty()
    assertTrue(enriched.contains("[Identity] User name is Sora"))
    assertTrue(enriched.contains("TodayFocus=65m"))
    assertTrue(enriched.contains("WorkPeriod=Sunset"))
    assertTrue(enriched.contains("Weather=CherryBlossoms"))
    assertTrue(enriched.contains("flag_prototype_tested"))
    assertFalse(engine.uiState.value.isActive)
  }
}

package com.joyfulpascal.companion.ui.components

import com.joyfulpascal.companion.ui.main.CompanionUiState
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class StudioWorkspaceModeTest {

  @Test
  fun threeModesPartitionAllNineStudioTabsCleanlyWithZeroGapsOrDuplicates() {
    assertEquals(3, StudioWorkspaceMode.entries.size)
    val allIndices = StudioWorkspaceMode.entries.flatMap { mode -> mode.tabs.map { it.tabIndex } }
    assertEquals("All 9 Studio tabs must be accounted for", 9, allIndices.size)
    assertEquals("Tab indices must cover 0..8 without duplicates", (0..8).toSet(), allIndices.toSet())
    StudioWorkspaceMode.entries.forEach { mode ->
      assertEquals("Each mode should have 3 focused sub-tabs", 3, mode.tabs.size)
      assertTrue(
        "Mode default tab must belong to its own tab group",
        mode.tabs.any { it.tabIndex == mode.defaultTabIndex }
      )
    }
  }

  @Test
  fun defaultStudioStateStartsInAssistantModeAndMapsWidgetDeepLinksCleanly() {
    val defaultState = CompanionUiState()
    assertEquals(StudioWorkspaceMode.DEFAULT_STUDIO_TAB_INDEX, defaultState.selectedStudioTab)
    assertEquals(StudioWorkspaceMode.ASSISTANT, StudioWorkspaceMode.fromTabIndex(defaultState.selectedStudioTab))
    assertEquals(0, StudioWorkspaceMode.ASSISTANT.localTabPosition(2))
    assertEquals(1, StudioWorkspaceMode.ASSISTANT.localTabPosition(6))
    assertEquals(2, StudioWorkspaceMode.ASSISTANT.localTabPosition(4))

    // Companion mode tabs (Avatar, Rig, Sound & Story)
    assertEquals(StudioWorkspaceMode.COMPANION, StudioWorkspaceMode.fromTabIndex(0))
    assertEquals(StudioWorkspaceMode.COMPANION, StudioWorkspaceMode.fromTabIndex(1))
    assertEquals(StudioWorkspaceMode.COMPANION, StudioWorkspaceMode.fromTabIndex(3))

    // Creative mode tabs (Squad, Photo Diary widget deep-link tab 7, Creator Packs)
    assertEquals(StudioWorkspaceMode.CREATIVE, StudioWorkspaceMode.fromTabIndex(5))
    assertEquals(StudioWorkspaceMode.CREATIVE, StudioWorkspaceMode.fromTabIndex(7))
    assertEquals(StudioWorkspaceMode.CREATIVE, StudioWorkspaceMode.fromTabIndex(8))
    assertEquals(1, StudioWorkspaceMode.CREATIVE.localTabPosition(7))

    // Out-of-bounds fallback lands safely in Assistant
    assertEquals(StudioWorkspaceMode.ASSISTANT, StudioWorkspaceMode.fromTabIndex(99))
  }
}

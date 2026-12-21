package com.joyfulpascal.companion.ui.components

/**
 * Option A 3-Mode Workspace taxonomy organizing all 9 Studio tabs into 3 calm, focused modes
 * without breaking existing tab indices (0..8), widget deep links, or ViewModel state contracts.
 */
data class StudioModeTab(
  val tabIndex: Int,
  val label: String
)

enum class StudioWorkspaceMode(
  val shortLabel: String,
  val headerTitle: String,
  val subtitle: String,
  val defaultTabIndex: Int,
  val tabs: List<StudioModeTab>
) {
  ASSISTANT(
    shortLabel = "Assistant",
    headerTitle = "Assistant & Focus",
    subtitle = "Gemini Nano, Encrypted Vault, Study Coach & PC Sync",
    defaultTabIndex = 2,
    tabs = listOf(
      StudioModeTab(tabIndex = 2, label = "Nano & Vault"),
      StudioModeTab(tabIndex = 6, label = "Study & Vision"),
      StudioModeTab(tabIndex = 4, label = "LAN Sync")
    )
  ),
  COMPANION(
    shortLabel = "Companion",
    headerTitle = "Cozy 3D Companion",
    subtitle = "Avatar Style, Room Stages, Rig, Story & Soundscapes",
    defaultTabIndex = 0,
    tabs = listOf(
      StudioModeTab(tabIndex = 0, label = "Avatar & Room"),
      StudioModeTab(tabIndex = 1, label = "Rig & Mood"),
      StudioModeTab(tabIndex = 3, label = "Sound & Story")
    )
  ),
  CREATIVE(
    shortLabel = "Creative",
    headerTitle = "Creative Stage",
    subtitle = "5-Dancer Squad, Photo Diary & Community Mod Packs",
    defaultTabIndex = 5,
    tabs = listOf(
      StudioModeTab(tabIndex = 5, label = "Squad & Group"),
      StudioModeTab(tabIndex = 7, label = "Photo Diary"),
      StudioModeTab(tabIndex = 8, label = "Creator Packs")
    )
  );

  fun localTabPosition(globalTabIndex: Int): Int {
    val pos = tabs.indexOfFirst { it.tabIndex == globalTabIndex }
    return if (pos >= 0) pos else 0
  }

  companion object {
    const val DEFAULT_STUDIO_TAB_INDEX = 2

    fun fromTabIndex(tabIndex: Int): StudioWorkspaceMode {
      return entries.firstOrNull { mode -> mode.tabs.any { it.tabIndex == tabIndex } } ?: ASSISTANT
    }
  }
}

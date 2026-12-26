package com.joyfulpascal.companion.ui.main

/**
 * Formats Pixel / Android thermal tier + Gemini Nano NPU state into a 3-slot mobile resource badge
 * aligned with Desktop's 3-Slot VRAM Budget Scheduler UX.
 */
object MobileThermalBudgetFormatter {
  fun formatBudgetLine(performanceTier: String, isGenerating: Boolean): String {
    val tier = performanceTier.trim().lowercase()
    val slot1 = when (tier) {
      "severe" -> "Slot 1 [WebGL 3D]: Throttled (24fps / 0.65x DPR)"
      "moderate_30" -> "Slot 1 [WebGL 3D]: Cooldown (30fps / 0.80x DPR)"
      "moderate" -> "Slot 1 [WebGL 3D]: Balanced (45fps / 0.88x DPR)"
      else -> "Slot 1 [WebGL 3D]: Nominal (60fps / 1.0x DPR)"
    }
    val slot2 = if (isGenerating) {
      "Slot 2 [Gemini Nano NPU]: ACTIVE (single-flight lease)"
    } else {
      "Slot 2 [Gemini Nano NPU]: Warm / Ready"
    }
    return "$slot1\n$slot2"
  }
}

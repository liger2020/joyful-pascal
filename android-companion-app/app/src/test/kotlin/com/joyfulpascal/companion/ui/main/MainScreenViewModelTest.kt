package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.data.EmotionGestureParser
import org.junit.Assert.assertEquals
import org.junit.Test

class MainScreenViewModelTest {

  @Test
  fun parseExplicitEmotionAndGestureTags() {
    val raw = "[emotion:happy][gesture:Wave] Welcome back! I'm running on your Pixel 10 Pro XL."
    val parsed = EmotionGestureParser.parse(raw)
    assertEquals("happy", parsed.emotion)
    assertEquals("Wave", parsed.gesture)
    assertEquals("Welcome back! I'm running on your Pixel 10 Pro XL.", parsed.cleanText)
  }

  @Test
  fun parseSentimentFallbackWhenTagsOmitted() {
    val raw = "Oh! You really surprised me with that question!"
    val parsed = EmotionGestureParser.parse(raw)
    assertEquals("surprised", parsed.emotion)
  }
}

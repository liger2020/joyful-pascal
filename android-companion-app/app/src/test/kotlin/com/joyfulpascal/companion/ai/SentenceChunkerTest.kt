package com.joyfulpascal.companion.ai

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class SentenceChunkerTest {

  @Test
  fun extractsCompleteSentencesWithTrailingWhitespace() {
    val extractor = StreamingSentenceExtractor()
    assertEquals(emptyList<String>(), extractor.consumeCompleted("Hello"))
    assertEquals(
      listOf("Hello there!"),
      extractor.consumeCompleted("Hello there! How are")
    )
    assertEquals(
      listOf("How are you today?"),
      extractor.consumeCompleted("Hello there! How are you today? ")
    )
    assertNull(extractor.flushRemainder("Hello there! How are you today? "))
  }

  @Test
  fun skipsCommonAbbreviationsDecimalsAndEllipsis() {
    val extractor = StreamingSentenceExtractor()
    val text = "Dr. Shiba and Prof. Tatsuya tested 3.14 vs. 2.71, e.g. magic, i.e. CADs... Amazing!"
    assertEquals(
      listOf(text),
      extractor.consumeCompleted(text)
    )
    assertNull(extractor.flushRemainder(text))

    extractor.reset()
    val titles = "Mr. A, Mrs. B, Ms. C, Sr. D, Jr. E, etc. went out. "
    assertEquals(listOf("Mr. A, Mrs. B, Ms. C, Sr. D, Jr. E, etc. went out."), extractor.consumeCompleted(titles))
  }

  @Test
  fun defersTrailingPeriodUntilNextTokenOrFlush() {
    val extractor = StreamingSentenceExtractor()
    assertEquals(emptyList<String>(), extractor.consumeCompleted("Version 3."))
    assertEquals(emptyList<String>(), extractor.consumeCompleted("Version 3.14 is "))
    assertEquals(
      listOf("Version 3.14 is ready!"),
      extractor.consumeCompleted("Version 3.14 is ready! Next")
    )
  }

  @Test
  fun supportsCjkPunctuationAndNewlines() {
    val extractor = StreamingSentenceExtractor()
    val text = "お兄様、おはようございます！\n今日も魔法の勉強を頑張りましょう。本当に素晴らしいですね？"
    val extracted = extractor.consumeCompleted(text)
    assertEquals(
      listOf(
        "お兄様、おはようございます！",
        "今日も魔法の勉強を頑張りましょう。",
        "本当に素晴らしいですね？"
      ),
      extracted
    )
    assertNull(extractor.flushRemainder(text))
  }

  @Test
  fun batchesShortClausesBelowMinLengthIntoNextSentence() {
    val extractor = StreamingSentenceExtractor()
    // "Oh!" is 3 chars (< 8), so it waits and batches into the next clause.
    assertEquals(emptyList<String>(), extractor.consumeCompleted("Oh! "))
    assertEquals(
      listOf("Oh! That is wonderful news."),
      extractor.consumeCompleted("Oh! That is wonderful news. ")
    )
  }

  @Test
  fun flushRemainderEmitsOnlyUnemittedTailWithoutDuplication() {
    val extractor = StreamingSentenceExtractor()
    val step1 = "Good morning, Tatsuya. I prepared "
    assertEquals(listOf("Good morning, Tatsuya."), extractor.consumeCompleted(step1))

    val finalClean = "Good morning, Tatsuya. I prepared some tea for you"
    assertEquals(emptyList<String>(), extractor.consumeCompleted(finalClean))
    assertEquals("I prepared some tea for you", extractor.flushRemainder(finalClean))
    assertNull(extractor.flushRemainder(finalClean))

    extractor.reset()
    assertEquals("Short", extractor.flushRemainder("Short"))
  }
}

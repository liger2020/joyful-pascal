package com.joyfulpascal.companion.ai

/**
 * Incrementally extracts complete clauses/sentences from streaming clean text so TTS
 * can begin speaking the first sentence before the full reply finishes generating.
 */
class StreamingSentenceExtractor(
  private val minIntermediateChars: Int = 8
) {
  private var emittedUpTo: Int = 0

  fun reset() {
    emittedUpTo = 0
  }

  /**
   * Consumes any newly completed sentences/clauses in [latestCleanText] that meet
   * [minIntermediateChars], advancing [emittedUpTo] past trailing whitespace.
   */
  fun consumeCompleted(latestCleanText: String): List<String> {
    if (latestCleanText.isEmpty()) return emptyList()
    if (emittedUpTo > latestCleanText.length) {
      emittedUpTo = 0
    }
    if (emittedUpTo >= latestCleanText.length) return emptyList()

    val results = mutableListOf<String>()
    var i = emittedUpTo
    while (i < latestCleanText.length) {
      val ch = latestCleanText[i]
      if (isClauseDelimiter(latestCleanText, i, ch)) {
        val candidate = latestCleanText.substring(emittedUpTo, i + 1).trim()
        if (candidate.length >= minIntermediateChars) {
          results.add(candidate)
          var nextIdx = i + 1
          while (nextIdx < latestCleanText.length && latestCleanText[nextIdx].isWhitespace()) {
            nextIdx++
          }
          emittedUpTo = nextIdx
          i = nextIdx
          continue
        }
      }
      i++
    }
    return results
  }

  /**
   * Emits any remaining un-emitted tail once streaming finishes, without duplicating
   * sentences already emitted by [consumeCompleted].
   */
  fun flushRemainder(latestCleanText: String): String? {
    if (emittedUpTo >= latestCleanText.length) return null
    val tail = latestCleanText.substring(emittedUpTo).trim()
    emittedUpTo = latestCleanText.length
    return tail.ifEmpty { null }
  }

  private fun isClauseDelimiter(text: String, index: Int, ch: Char): Boolean {
    return when (ch) {
      '!', '?', '。', '！', '？', '\n' -> true
      '.' -> !isNonTerminatingPeriod(text, index)
      else -> false
    }
  }

  private fun isNonTerminatingPeriod(text: String, dotIndex: Int): Boolean {
    // 0. Defer trailing period during streaming until followed by non-dot/non-digit or flushRemainder()
    if (dotIndex >= text.length - 1) return true

    // 1. Ellipsis ("..." or "..")
    val prevIsDot = dotIndex > 0 && text[dotIndex - 1] == '.'
    val nextIsDot = dotIndex + 1 < text.length && text[dotIndex + 1] == '.'
    if (prevIsDot || nextIsDot) return true

    // 2. Decimal number (e.g. "3.14")
    if (dotIndex > 0 && dotIndex + 1 < text.length &&
      text[dotIndex - 1].isDigit() && text[dotIndex + 1].isDigit()
    ) {
      return true
    }

    // 3. First dot inside "e.g." or "i.e."
    if (dotIndex > 0 && dotIndex + 2 < text.length) {
      val prevChar = text[dotIndex - 1].lowercaseChar()
      val nextChar = text[dotIndex + 1].lowercaseChar()
      val afterNextChar = text[dotIndex + 2]
      val isBoundaryBefore = dotIndex - 1 == 0 || !text[dotIndex - 2].isLetter()
      if (isBoundaryBefore && afterNextChar == '.' &&
        ((prevChar == 'e' && nextChar == 'g') || (prevChar == 'i' && nextChar == 'e'))
      ) {
        return true
      }
    }

    // 4. Common abbreviations ending at dotIndex
    for (abbr in ABBREVIATIONS) {
      val start = dotIndex + 1 - abbr.length
      if (start >= 0 && text.regionMatches(start, abbr, 0, abbr.length, ignoreCase = true)) {
        val boundaryBefore = start == 0 || !text[start - 1].isLetter()
        if (boundaryBefore) {
          return true
        }
      }
    }

    return false
  }

  private companion object {
    val ABBREVIATIONS = listOf(
      "mr.", "mrs.", "ms.", "dr.", "prof.", "sr.", "jr.", "vs.", "etc.", "e.g.", "i.e."
    )
  }
}

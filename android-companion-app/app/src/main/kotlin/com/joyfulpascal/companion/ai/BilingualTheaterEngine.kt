package com.joyfulpascal.companion.ai

import java.util.Locale
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.floor
import kotlin.math.ln
import kotlin.math.sqrt
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

/**
 * Feature #20 (C9) — Bilingual EN-JA Roleplay & Lyric-Shadowing Theater.
 * 1:1 Kotlin mirror of `packages-shared/com.joyfulpascal.miyuki.core/Runtime/BilingualTheaterContracts.cs`
 * verified against `tests/golden/c9_bilingual_theater_vectors.json`.
 */
enum class BilingualTheaterMode {
  Roleplay,
  LyricShadow
}

enum class PitchAccentPattern {
  Heiban,
  Atamadaka,
  Nakadaka,
  Odaka
}

enum class BilingualTurnLanguage {
  Japanese,
  English
}

enum class BilingualTheaterSessionPhase {
  Idle,
  PlayingPrompt,
  SettlingTail,
  ListeningShadow,
  Scored,
  Yielded
}

data class BilingualMoraCue(
  val mora: String,
  val romaji: String,
  val targetHigh: Boolean,
  val targetMidiNote: Int = 0,
  val startNorm01: Float = 0f,
  val endNorm01: Float = 1f
)

data class BilingualTheaterLine(
  val phraseId: String,
  val speakerRole: String,
  val language: BilingualTurnLanguage,
  val jaKanji: String,
  val jaFurigana: String,
  val romaji: String,
  val enText: String,
  val accentPattern: PitchAccentPattern,
  val expectedDurationSec: Float,
  val emotion: String,
  val gesture: String,
  val difficultyTag: String,
  val moraCues: List<BilingualMoraCue>
) {
  fun formatTargetPitchRibbon(): String {
    if (moraCues.isEmpty()) return "[L-H]"
    return moraCues.joinToString(separator = "-", prefix = "[", postfix = "]") { if (it.targetHigh) "H" else "L" }
  }
}

data class BilingualTheaterScenario(
  val scenarioId: String,
  val title: String,
  val mode: BilingualTheaterMode,
  val settingLabel: String,
  val difficultyTag: String,
  val singingSongId: String,
  val lines: List<BilingualTheaterLine>
)

data class BilingualShadowingScore(
  val phraseId: String,
  val pitchContourScore0100: Int,
  val timingScore0100: Int,
  val transcriptScore0100: Int,
  val overallScore0100: Int,
  val targetContour: String,
  val detectedContour: String,
  val echoRiskDetected: Boolean,
  val echoAdvisory: String,
  val coachingFeedback: String,
  val usedPcmPitchTracking: Boolean
)

@Serializable
data class BilingualPhraseBestDto(
  val phraseId: String = "",
  val bestOverallScore: Int = 0,
  val attempts: Int = 0,
  val exportedToFsrs: Boolean = false,
  val lastPracticedUtcMs: Long = 0L
)

@Serializable
data class BilingualTheaterStateDto(
  val preferredMode: String = "Roleplay",
  val lastScenarioId: String = "shibuya_cafe",
  val replaySpeed: Float = 1.0f,
  val showFurigana: Boolean = true,
  val showRomaji: Boolean = true,
  val showHoloChalk: Boolean = true,
  val autoAdvance: Boolean = false,
  val phraseScores: List<BilingualPhraseBestDto> = emptyList(),
  val completedScenarioIds: List<String> = emptyList()
) {
  fun sanitized(): BilingualTheaterStateDto {
    val cleanMode = if (preferredMode.equals("LyricShadow", ignoreCase = true)) "LyricShadow" else "Roleplay"
    val cleanScen = if (BilingualTheaterCatalog.findScenario(lastScenarioId) != null) {
      lastScenarioId.trim()
    } else if (cleanMode == "LyricShadow") "lyric_crystal_idol" else "shibuya_cafe"
    val cleanSpeed = if (replaySpeed.isFinite()) replaySpeed.coerceIn(0.65f, 1.0f) else 1.0f

    val dedup = LinkedHashMap<String, BilingualPhraseBestDto>()
    for (p in phraseScores) {
      val sid = BilingualTheaterSolver.sanitizePhraseId(p.phraseId)
      if (sid.isEmpty()) continue
      dedup[sid] = p.copy(
        phraseId = sid,
        bestOverallScore = p.bestOverallScore.coerceIn(0, 100),
        attempts = p.attempts.coerceAtLeast(0),
        lastPracticedUtcMs = p.lastPracticedUtcMs.coerceAtLeast(0L)
      )
      if (dedup.size >= 128) break
    }
    val cleanDone = completedScenarioIds
      .map { it.trim() }
      .filter { it.isNotEmpty() && BilingualTheaterCatalog.findScenario(it) != null }
      .distinctBy { it.lowercase(Locale.US) }
      .take(32)

    return copy(
      preferredMode = cleanMode,
      lastScenarioId = cleanScen,
      replaySpeed = cleanSpeed,
      phraseScores = dedup.values.toList(),
      completedScenarioIds = cleanDone
    )
  }
}

object BilingualTheaterCatalog {
  private fun buildMoraCues(
    moras: List<String>,
    romajis: List<String>,
    highs: List<Boolean>,
    midis: List<Int>? = null
  ): List<BilingualMoraCue> {
    val n = minOf(moras.size, romajis.size, highs.size)
    return List(n) { i ->
      BilingualMoraCue(
        mora = moras[i],
        romaji = romajis[i],
        targetHigh = highs[i],
        targetMidiNote = if (midis != null && i < midis.size) midis[i] else 0,
        startNorm01 = i.toFloat() / n,
        endNorm01 = (i + 1).toFloat() / n
      )
    }
  }

  val SCENARIOS: List<BilingualTheaterScenario> = listOf(
    BilingualTheaterScenario(
      scenarioId = "shibuya_cafe",
      title = "Cozy Shibuya Cafe Order",
      mode = BilingualTheaterMode.Roleplay,
      settingLabel = "Shibuya Window Cafe",
      difficultyTag = "N5",
      singingSongId = "",
      lines = listOf(
        BilingualTheaterLine(
          "cafe_01", "Miyuki (Barista)", BilingualTurnLanguage.Japanese,
          "いらっしゃいませ！ご注文は？", "いらっしゃいませ！ごちゅうもんは？",
          "Irasshaimase! Go-chuumon wa?", "Welcome in! What would you like to order?",
          PitchAccentPattern.Nakadaka, 2.2f, "happy", "Wave", "N5",
          buildMoraCues(listOf("い", "らっ", "しゃい", "ま", "せ"), listOf("i", "ra", "shai", "ma", "se"), listOf(false, true, true, true, false))
        ),
        BilingualTheaterLine(
          "cafe_02", "Learner (You)", BilingualTurnLanguage.Japanese,
          "温かい抹茶ラテをお願いします。", "あたたかい まっちゃラテを おねがいします。",
          "Atatakai matcha rate o onegaishimasu.", "A hot matcha latte, please.",
          PitchAccentPattern.Heiban, 2.8f, "happy", "Nod", "N5",
          buildMoraCues(listOf("あ", "た", "た", "か", "い", "ま", "っちゃ"), listOf("a", "ta", "ta", "ka", "i", "ma", "cha"), listOf(false, true, true, true, true, false, true))
        ),
        BilingualTheaterLine(
          "cafe_03", "Miyuki (Barista)", BilingualTurnLanguage.Japanese,
          "店内で召し上がりますか？", "てんないで めしあがりますか？",
          "Tennai de meshiagarimasu ka?", "Will you be enjoying that here in the cafe?",
          PitchAccentPattern.Nakadaka, 2.3f, "curious", "Think", "N5",
          buildMoraCues(listOf("てん", "な", "い", "で", "め", "し"), listOf("ten", "na", "i", "de", "me", "shi"), listOf(true, false, false, false, false, true))
        ),
        BilingualTheaterLine(
          "cafe_04", "Learner (You)", BilingualTurnLanguage.Japanese,
          "はい、ここでいただきます。", "はい、ここで いただきます。",
          "Hai, koko de itadakimasu.", "Yes, I will have it here, thank you.",
          PitchAccentPattern.Heiban, 2.2f, "happy", "Nod", "N5",
          buildMoraCues(listOf("こ", "こ", "で", "い", "た", "だ", "き"), listOf("ko", "ko", "de", "i", "ta", "da", "ki"), listOf(false, true, true, false, true, true, true))
        )
      )
    ),
    BilingualTheaterScenario(
      scenarioId = "moonlit_balcony",
      title = "Moonlit Balcony Catch-Up",
      mode = BilingualTheaterMode.Roleplay,
      settingLabel = "Tokyo Night Balcony",
      difficultyTag = "N4",
      singingSongId = "",
      lines = listOf(
        BilingualTheaterLine(
          "balcony_01", "Miyuki", BilingualTurnLanguage.Japanese,
          "今夜は月がとてもきれいですね。", "こんやは つきが とても きれいですね。",
          "Konya wa tsuki ga totemo kirei desu ne.", "The moon is so lovely tonight, isn't it?",
          PitchAccentPattern.Atamadaka, 2.6f, "happy", "Gentle", "N4",
          buildMoraCues(listOf("こん", "や", "は", "つ", "き", "が"), listOf("kon", "ya", "wa", "tsu", "ki", "ga"), listOf(true, false, false, false, true, false))
        ),
        BilingualTheaterLine(
          "balcony_02", "Learner (You)", BilingualTurnLanguage.Japanese,
          "今日も一日お疲れさまでした。", "きょうも いちにち おつかれさまでした。",
          "Kyou mo ichinichi otsukaresama deshita.", "Thank you for your hard work today too.",
          PitchAccentPattern.Heiban, 2.7f, "happy", "Nod", "N4",
          buildMoraCues(listOf("お", "つ", "か", "れ", "さ", "ま"), listOf("o", "tsu", "ka", "re", "sa", "ma"), listOf(false, true, true, true, true, true))
        ),
        BilingualTheaterLine(
          "balcony_03", "Miyuki", BilingualTurnLanguage.English,
          "少し休憩しましょうか？", "すこし きゅうけい しましょうか？",
          "Sukoshi kyuukei shimashou ka?", "Shall we take a quiet five-minute break together?",
          PitchAccentPattern.Nakadaka, 2.4f, "happy", "Wave", "N4",
          buildMoraCues(listOf("す", "こ", "し", "きゅう", "け", "い"), listOf("su", "ko", "shi", "kyuu", "ke", "i"), listOf(false, true, false, false, true, true))
        ),
        BilingualTheaterLine(
          "balcony_04", "Learner (You)", BilingualTurnLanguage.Japanese,
          "ありがとう、また明日も頑張ろうね。", "ありがとう、また あしたも がんばろうね。",
          "Arigatou, mata ashita mo ganbarou ne.", "Thanks, let's do our best tomorrow too.",
          PitchAccentPattern.Nakadaka, 2.6f, "happy", "Cheer", "N4",
          buildMoraCues(listOf("あ", "り", "が", "と", "う"), listOf("a", "ri", "ga", "to", "u"), listOf(false, true, false, false, false))
        )
      )
    ),
    BilingualTheaterScenario(
      scenarioId = "study_library",
      title = "Study Library Collaboration",
      mode = BilingualTheaterMode.Roleplay,
      settingLabel = "Cozy Study Desk",
      difficultyTag = "N3",
      singingSongId = "",
      lines = listOf(
        BilingualTheaterLine(
          "library_01", "Miyuki", BilingualTurnLanguage.Japanese,
          "この公式を一緒に確認しましょう。", "この こうしきを いっしょに かくにん しましょう。",
          "Kono koushiki o issho ni kakunin shimashou.", "Let's verify this formula step by step together.",
          PitchAccentPattern.Heiban, 2.9f, "curious", "Think", "N3",
          buildMoraCues(listOf("こ", "う", "し", "き", "か", "く", "にん"), listOf("ko", "u", "shi", "ki", "ka", "ku", "nin"), listOf(false, true, true, true, false, true, true))
        ),
        BilingualTheaterLine(
          "library_02", "Learner (You)", BilingualTurnLanguage.Japanese,
          "ここの手順が少し分かりにくいです。", "ここの てじゅんが すこし わかりにくいです。",
          "Koko no tejun ga sukoshi wakarinikui desu.", "This step right here is a little hard to follow.",
          PitchAccentPattern.Nakadaka, 2.8f, "curious", "Nod", "N3",
          buildMoraCues(listOf("て", "じゅん", "が", "わ", "か", "り"), listOf("te", "jun", "ga", "wa", "ka", "ri"), listOf(false, true, false, false, true, true))
        ),
        BilingualTheaterLine(
          "library_03", "Miyuki", BilingualTurnLanguage.English,
          "なるほど、図で描くと分かりやすいですね！", "なるほど、ずで かくと わかりやすいですね！",
          "Naruhodo, zu de kaku to wakariyasui desu ne!", "Aha! Sketching it as a diagram makes it crystal clear!",
          PitchAccentPattern.Heiban, 2.7f, "excited", "Cheer", "N3",
          buildMoraCues(listOf("な", "る", "ほ", "ど", "ず", "で"), listOf("na", "ru", "ho", "do", "zu", "de"), listOf(false, true, true, true, false, true))
        ),
        BilingualTheaterLine(
          "library_04", "Learner (You)", BilingualTurnLanguage.Japanese,
          "次は練習問題を解いてみよう。", "つぎは れんしゅう もんだいを といてみよう。",
          "Tsugi wa renshuu mondai o toite miyou.", "Next let's try solving a practice problem.",
          PitchAccentPattern.Odaka, 2.6f, "happy", "Nod", "N3",
          buildMoraCues(listOf("つ", "ぎ", "は", "れ", "ん", "しゅう"), listOf("tsu", "gi", "wa", "re", "n", "shuu"), listOf(false, true, false, false, true, true))
        )
      )
    ),
    BilingualTheaterScenario(
      scenarioId = "lyric_crystal_idol",
      title = "Crystal Idol Chorus (U9 Shadow)",
      mode = BilingualTheaterMode.LyricShadow,
      settingLabel = "Crystal Holo Stage",
      difficultyTag = "N4",
      singingSongId = "crystal_idol_chorus",
      lines = listOf(
        BilingualTheaterLine(
          "lyric_ci_01", "Miyuki (Lead)", BilingualTurnLanguage.Japanese,
          "煌めく星空 ステージへ！", "きらめく ほしぞら ステージへ！",
          "Kirameku hoshizora suteeji e!", "Shining starry sky, onto the stage!",
          PitchAccentPattern.Heiban, 3.0f, "excited", "Cheer", "N4",
          buildMoraCues(listOf("き", "ら", "め", "く", "ほ", "し"), listOf("ki", "ra", "me", "ku", "ho", "shi"), listOf(false, true, true, true, true, true), listOf(69, 71, 73, 74, 76, 73))
        ),
        BilingualTheaterLine(
          "lyric_ci_02", "Learner Shadow", BilingualTurnLanguage.Japanese,
          "響けハーモニー 君のもとへ", "ひびけ ハーモニー きみの もとへ",
          "Hibike haamonii kimi no moto e", "Resound, harmony, straight to you",
          PitchAccentPattern.Nakadaka, 3.1f, "happy", "Wave", "N4",
          buildMoraCues(listOf("ひ", "び", "け", "は", "も", "に"), listOf("hi", "bi", "ke", "ha", "mo", "ni"), listOf(false, true, false, true, true, false), listOf(67, 71, 69, 74, 76, 71))
        ),
        BilingualTheaterLine(
          "lyric_ci_03", "Duet Finale", BilingualTurnLanguage.Japanese,
          "夢のリズム ずっと歌おう！", "ゆめの リズム ずっと うたおう！",
          "Yume no rizumu zutto utaou!", "Let's keep singing the rhythm of our dreams!",
          PitchAccentPattern.Heiban, 3.0f, "excited", "Cheer", "N4",
          buildMoraCues(listOf("ゆ", "め", "の", "り", "ず", "む"), listOf("yu", "me", "no", "ri", "zu", "mu"), listOf(false, true, true, true, true, true), listOf(69, 73, 74, 76, 78, 76))
        )
      )
    ),
    BilingualTheaterScenario(
      scenarioId = "lyric_moonlit_lullaby",
      title = "Moonlit Lullaby (U9 Shadow)",
      mode = BilingualTheaterMode.LyricShadow,
      settingLabel = "Moonlit Study Balcony",
      difficultyTag = "N5",
      singingSongId = "moonlit_lullaby",
      lines = listOf(
        BilingualTheaterLine(
          "lyric_ml_01", "Miyuki (Lead)", BilingualTurnLanguage.Japanese,
          "静かな夜風 そっと揺れて", "しずかな よかぜ そっと ゆれて",
          "Shizuka na yokaze sotto yurete", "A quiet night breeze swaying gently",
          PitchAccentPattern.Atamadaka, 3.4f, "happy", "Gentle", "N5",
          buildMoraCues(listOf("し", "ず", "か", "な", "よ", "か"), listOf("shi", "zu", "ka", "na", "yo", "ka"), listOf(true, false, false, false, false, true), listOf(69, 66, 64, 62, 64, 67))
        ),
        BilingualTheaterLine(
          "lyric_ml_02", "Learner Shadow", BilingualTurnLanguage.Japanese,
          "青い月明かり 包み込むよ", "あおい つきあかり つつみこむよ",
          "Aoi tsukiakari tsutsumikomu yo", "Blue moonlight wraps softly around us",
          PitchAccentPattern.Nakadaka, 3.4f, "happy", "Nod", "N5",
          buildMoraCues(listOf("あ", "お", "い", "つ", "き", "あ"), listOf("a", "o", "i", "tsu", "ki", "a"), listOf(false, true, false, false, true, true), listOf(64, 67, 64, 62, 66, 67))
        ),
        BilingualTheaterLine(
          "lyric_ml_03", "Duet Finale", BilingualTurnLanguage.Japanese,
          "おやすみ また明日会おうね", "おやすみ また あした あおうね",
          "Oyasumi mata ashita aou ne", "Good night, let's meet again tomorrow",
          PitchAccentPattern.Heiban, 3.2f, "happy", "Gentle", "N5",
          buildMoraCues(listOf("お", "や", "す", "み", "ま", "た"), listOf("o", "ya", "su", "mi", "ma", "ta"), listOf(false, true, true, true, false, true), listOf(62, 66, 67, 69, 64, 66))
        )
      )
    )
  )

  fun findScenario(scenarioId: String?): BilingualTheaterScenario? {
    if (scenarioId.isNullOrBlank()) return null
    val clean = scenarioId.trim()
    return SCENARIOS.firstOrNull { it.scenarioId.equals(clean, ignoreCase = true) }
  }

  fun findPhrase(phraseId: String?): Pair<BilingualTheaterScenario, Int>? {
    if (phraseId.isNullOrBlank()) return null
    val clean = phraseId.trim()
    for (s in SCENARIOS) {
      val idx = s.lines.indexOfFirst { it.phraseId.equals(clean, ignoreCase = true) }
      if (idx >= 0) return s to idx
    }
    return null
  }

  fun getDefaultScenario(mode: BilingualTheaterMode): BilingualTheaterScenario =
    SCENARIOS.firstOrNull { it.mode == mode } ?: SCENARIOS.first()
}

object BilingualTheaterSolver {
  const val MIN_REPLAY_SPEED = 0.65f
  const val MAX_REPLAY_SPEED = 1.00f
  const val HALF_DUPLEX_ROOM_TAIL_MS = 180L
  const val PITCH_HYSTERESIS_SEMITONES = 1.2f
  const val ECHO_BLEED_RMS_THRESHOLD = 0.22f
  const val FSRS_KEY_PREFIX = "c9_"
  const val HEADPHONE_ECHO_ADVISORY_TEXT = "Use headphones for cleaner pitch-accent tracking"
  private const val LN2 = 0.6931471805599453f

  fun sanitizePhraseId(raw: String?): String {
    if (raw.isNullOrBlank()) return ""
    val sb = StringBuilder(minOf(48, raw.length))
    for (c in raw) {
      if (sb.length >= 48) break
      if (c in 'a'..'z' || c in 'A'..'Z' || c in '0'..'9' || c == '_' || c == '-') {
        sb.append(c.lowercaseChar())
      }
    }
    return sb.toString()
  }

  fun buildFsrsCardKey(phraseId: String?): String {
    val clean = sanitizePhraseId(phraseId)
    if (clean.isEmpty()) return ""
    return if (clean.startsWith(FSRS_KEY_PREFIX, ignoreCase = true)) clean else "$FSRS_KEY_PREFIX$clean"
  }

  fun extractPhraseIdFromFsrsKey(cardKey: String?): String {
    val clean = sanitizePhraseId(cardKey)
    return if (clean.startsWith(FSRS_KEY_PREFIX, ignoreCase = true)) clean.substring(FSRS_KEY_PREFIX.length) else clean
  }

  fun sanitizeHoloChalkAscii(raw: String?, maxLen: Int = 64): String {
    if (raw.isNullOrBlank()) return ""
    val sb = StringBuilder(minOf(maxLen, raw.length))
    var prevSpace = false
    var inTag = false
    for (c in raw) {
      if (sb.length >= maxLen) break
      if (c == '<') { inTag = true; continue }
      if (c == '>') { inTag = false; continue }
      if (inTag) continue
      if (c.code in 32..126) {
        if (c == ' ') {
          if (!prevSpace && sb.isNotEmpty()) sb.append(' ')
          prevSpace = true
        } else {
          sb.append(c)
          prevSpace = false
        }
      } else if (c == '\n' || c == '\r' || c == '\t') {
        if (!prevSpace && sb.isNotEmpty()) sb.append(' ')
        prevSpace = true
      }
    }
    return sb.toString().trim()
  }

  fun computeTimingScore(observedDurationSec: Float, expectedBaseDurationSec: Float, replaySpeed: Float): Int {
    val speed = if (replaySpeed.isFinite()) replaySpeed.coerceIn(MIN_REPLAY_SPEED, MAX_REPLAY_SPEED) else 1.0f
    val baseDur = if (expectedBaseDurationSec.isFinite()) expectedBaseDurationSec.coerceAtLeast(0.4f) else 2.0f
    val expectedDur = baseDur / speed
    val obs = if (observedDurationSec.isFinite() && observedDurationSec > 0.05f) observedDurationSec else expectedDur
    val ratio = obs / expectedDur
    val raw = exp(-abs(ratio - 1.0f) * 2.2f) * 100f
    return floor(raw + 0.5f).toInt().coerceIn(0, 100)
  }

  fun computeTranscriptOverlapScore(line: BilingualTheaterLine?, transcript: String?): Int {
    if (line == null || transcript.isNullOrBlank()) return 0
    val cleanIn = normalizeForOverlap(transcript)
    if (cleanIn.isEmpty()) return 0
    var best = 0
    for (ref in listOf(line.jaKanji, line.jaFurigana, line.romaji, line.enText)) {
      val cleanRef = normalizeForOverlap(ref)
      if (cleanRef.isEmpty()) continue
      val sc = computeBigramJaccard0100(cleanIn, cleanRef)
      if (sc > best) best = sc
    }
    return best
  }

  private fun normalizeForOverlap(raw: String): String {
    val sb = StringBuilder(raw.length)
    for (c in raw) if (c.isLetterOrDigit()) sb.append(c.lowercaseChar())
    return sb.toString()
  }

  private fun computeBigramJaccard0100(a: String, b: String): Int {
    if (a == b) return 100
    if (a.length < 2 || b.length < 2) return if (a.contains(b) || b.contains(a)) 85 else 0
    val setA = HashSet<String>(a.length)
    val setB = HashSet<String>(b.length)
    for (i in 0 until a.length - 1) setA.add(a.substring(i, i + 2))
    for (i in 0 until b.length - 1) setB.add(b.substring(i, i + 2))
    var inter = 0
    for (g in setA) if (g in setB) inter++
    val union = setA.size + setB.size - inter
    if (union <= 0) return 0
    return floor((inter * 100f / union) + 0.5f).toInt().coerceIn(0, 100)
  }

  fun evaluateUtterance(
    targetLine: BilingualTheaterLine?,
    monoPcmSamples: FloatArray?,
    sampleRate: Int,
    replaySpeed: Float,
    sttTranscript: String?,
    observedDurationSec: Float,
    playbackBleedRms01: Float = 0f
  ): BilingualShadowingScore {
    val line = targetLine ?: BilingualTheaterCatalog.SCENARIOS.first().lines.first()
    val speed = if (replaySpeed.isFinite()) replaySpeed.coerceIn(MIN_REPLAY_SPEED, MAX_REPLAY_SPEED) else 1.0f
    val bleed = if (playbackBleedRms01.isFinite()) playbackBleedRms01.coerceIn(0f, 1f) else 0f
    val targetContour = line.formatTargetPitchRibbon()

    val effectiveObsDur = if (observedDurationSec.isFinite() && observedDurationSec > 0.05f) {
      observedDurationSec
    } else if (monoPcmSamples != null && sampleRate >= 8000 && monoPcmSamples.isNotEmpty()) {
      monoPcmSamples.size.toFloat() / sampleRate
    } else {
      line.expectedDurationSec / speed
    }

    val timingScore = computeTimingScore(effectiveObsDur, line.expectedDurationSec, speed)
    val hasTranscript = !sttTranscript.isNullOrBlank()
    val transcriptScore = if (hasTranscript) computeTranscriptOverlapScore(line, sttTranscript) else 0

    val voicedF0 = ArrayList<Float>(64)
    val voicedNormPos = ArrayList<Float>(64)
    if (monoPcmSamples != null && sampleRate >= 8000 && monoPcmSamples.size >= 256) {
      val winLen = floor(sampleRate * 0.040f + 0.5f).toInt().coerceIn(256, 2048)
      val hopLen = maxOf(128, winLen / 2)
      val totalLen = monoPcmSamples.size
      var off = 0
      while (off + winLen <= totalLen) {
        val sample = GentleSenseSolver.analyzeVocalPcmFrame(
          monoPcmSamples, off, winLen, sampleRate, off.toDouble() / sampleRate
        )
        if (sample.isVoiced && sample.f0Hz in 80f..900f) {
          voicedF0.add(sample.f0Hz)
          voicedNormPos.add((off + winLen * 0.5f) / totalLen)
        }
        off += hopLen
      }
    }

    val usedPcmPitch = voicedF0.size >= 4 && line.moraCues.isNotEmpty()
    val pitchScore: Int
    val detectedContour: String
    var pitchStdSt = 2.0f

    if (usedPcmPitch) {
      val sorted = voicedF0.sorted()
      val loIdx = floor((sorted.size - 1) * 0.08f).toInt().coerceIn(0, sorted.lastIndex)
      val hiIdx = floor((sorted.size - 1) * 0.92f).toInt().coerceIn(0, sorted.lastIndex)
      val loF0 = sorted[loIdx].coerceAtLeast(40f)
      val hiF0 = sorted[hiIdx].coerceAtLeast(40f)
      val refF0 = sqrt(loF0 * hiF0)
      val frameSt = FloatArray(voicedF0.size) { i -> 12f * (ln(voicedF0[i] / refF0) / LN2) }
      var meanSt = 0.0
      for (v in frameSt) meanSt += v
      meanSt /= frameSt.size
      var varSt = 0.0
      for (v in frameSt) {
        val d = v - meanSt
        varSt += d * d
      }
      pitchStdSt = sqrt(varSt / frameSt.size).toFloat()

      val moraCount = line.moraCues.size
      val detectedHigh = BooleanArray(moraCount)
      val halfHyst = PITCH_HYSTERESIS_SEMITONES * 0.5f
      var prevHigh = line.moraCues[0].targetHigh

      for (m in 0 until moraCount) {
        val bStart = m.toFloat() / moraCount
        val bEnd = (m + 1).toFloat() / moraCount
        var sum = 0f
        var cnt = 0
        for (f in voicedNormPos.indices) {
          val p = voicedNormPos[f]
          if (p >= bStart && (p < bEnd || (m == moraCount - 1 && p <= 1.01f))) {
            sum += frameSt[f]
            cnt++
          }
        }
        if (cnt == 0) {
          detectedHigh[m] = prevHigh
        } else {
          val avgSt = sum / cnt
          detectedHigh[m] = when {
            m == 0 -> avgSt >= 0f
            prevHigh -> avgSt >= -halfHyst
            else -> avgSt >= halfHyst
          }
          prevHigh = detectedHigh[m]
        }
      }

      var matches = 0
      detectedContour = buildString(moraCount * 2 + 2) {
        append('[')
        for (m in 0 until moraCount) {
          if (m > 0) append('-')
          append(if (detectedHigh[m]) 'H' else 'L')
          if (detectedHigh[m] == line.moraCues[m].targetHigh) matches++
        }
        append(']')
      }
      pitchScore = floor((matches * 100f / moraCount) + 0.5f).toInt().coerceIn(0, 100)
    } else if (hasTranscript) {
      pitchScore = floor(transcriptScore * 0.85f + 0.5f).toInt().coerceIn(0, 100)
      detectedContour = "[TEXT-ONLY]"
    } else {
      pitchScore = floor(timingScore * 0.80f + 0.5f).toInt().coerceIn(0, 100)
      detectedContour = "[TIMING-ONLY]"
    }

    val weighted = when {
      usedPcmPitch && hasTranscript -> 0.45f * pitchScore + 0.30f * timingScore + 0.25f * transcriptScore
      usedPcmPitch -> 0.60f * pitchScore + 0.40f * timingScore
      hasTranscript -> 0.45f * timingScore + 0.55f * transcriptScore
      else -> timingScore.toFloat()
    }
    val overallScore = floor(weighted + 0.5f).toInt().coerceIn(0, 100)

    val echoRisk = bleed >= ECHO_BLEED_RMS_THRESHOLD ||
      (usedPcmPitch && voicedF0.size >= 8 && pitchStdSt < 0.15f && bleed >= 0.10f)
    val echoAdvisory = if (echoRisk) HEADPHONE_ECHO_ADVISORY_TEXT else ""

    val rawCoaching = when {
      overallScore >= 85 -> "Lovely flow! Pitch ($pitchScore%) and timing ($timingScore%) locked right in."
      overallScore >= 65 -> "Nice progress! Try a 0.75x slow replay to feel the ${line.accentPattern} contour $targetContour."
      else -> "Warm start! Tap Slow Replay (0.65x) and listen once more—every relaxed take builds muscle memory."
    }
    val vettedCoaching = LanternGuardrailsSolver.auditCompanionReply(rawCoaching, null).sanitizedReply

    return BilingualShadowingScore(
      phraseId = line.phraseId,
      pitchContourScore0100 = pitchScore,
      timingScore0100 = timingScore,
      transcriptScore0100 = transcriptScore,
      overallScore0100 = overallScore,
      targetContour = targetContour,
      detectedContour = detectedContour,
      echoRiskDetected = echoRisk,
      echoAdvisory = echoAdvisory,
      coachingFeedback = vettedCoaching,
      usedPcmPitchTracking = usedPcmPitch
    )
  }

  /**
   * Formats the active C9 turn into the exact existing 13-field Holo-Chalk Board JSON consumed by
   * `CompanionBridge.setHoloChalkBoard` (`holoChalkBoard.js` Canvas2D & Unity UaaL) — zero bridge changes!
   */
  fun buildHoloChalkBoardJson(
    scenario: BilingualTheaterScenario,
    lineIndex: Int,
    replaySpeed: Float,
    lastScore: BilingualShadowingScore?,
    showRomaji: Boolean = true
  ): String {
    val idx = if (scenario.lines.isNotEmpty()) ((lineIndex % scenario.lines.size) + scenario.lines.size) % scenario.lines.size else 0
    val line = scenario.lines[idx]
    val speed = if (replaySpeed.isFinite()) replaySpeed.coerceIn(MIN_REPLAY_SPEED, MAX_REPLAY_SPEED) else 1.0f
    val speedTag = if (speed < 0.95f) String.format(Locale.US, "%.2fx SLOW", speed) else "1.00x LIVE"

    val romajiLine = if (showRomaji) sanitizeHoloChalkAscii(line.romaji, 56) else sanitizeHoloChalkAscii("[${line.difficultyTag}] Listen & Shadow", 56)
    val ribbonLine = sanitizeHoloChalkAscii("Pitch (${line.accentPattern}): ${line.formatTargetPitchRibbon()}", 56)
    val enLine = sanitizeHoloChalkAscii("EN: ${line.enText}", 56)

    val score1 = if (lastScore != null) {
      sanitizeHoloChalkAscii("Score ${lastScore.overallScore0100}% | Pitch ${lastScore.pitchContourScore0100}% | Time ${lastScore.timingScore0100}%", 56)
    } else {
      sanitizeHoloChalkAscii("Tap Listen or Slow 0.65x, then Shadow Mic", 56)
    }
    val score2 = if (lastScore != null) {
      sanitizeHoloChalkAscii("Yours: ${lastScore.detectedContour} vs ${lastScore.targetContour}", 56)
    } else {
      sanitizeHoloChalkAscii("Turn ${idx + 1}/${scenario.lines.size} | Mode: ${scenario.mode}", 56)
    }
    val synthesis = when {
      lastScore != null && lastScore.echoRiskDetected -> sanitizeHoloChalkAscii("TIP: $HEADPHONE_ECHO_ADVISORY_TEXT", 62)
      lastScore != null -> sanitizeHoloChalkAscii(lastScore.coachingFeedback, 62)
      else -> sanitizeHoloChalkAscii("Setting: ${scenario.settingLabel} (${line.difficultyTag})", 62)
    }

    return buildJsonObject {
      put("topic", sanitizeHoloChalkAscii("C9 THEATER: ${scenario.title}", 48))
      put("proSpeaker", sanitizeHoloChalkAscii(line.speakerRole, 20))
      put("conSpeaker", "SHADOW COACH")
      put("proBullets", buildJsonArray { add(JsonPrimitive(romajiLine)); add(JsonPrimitive(ribbonLine)); add(JsonPrimitive(enLine)) })
      put("conBullets", buildJsonArray { add(JsonPrimitive(score1)); add(JsonPrimitive(score2)) })
      put("activeCitation", sanitizeHoloChalkAscii("[${line.phraseId} | ${line.difficultyTag} | $speedTag]", 42))
      put("synthesisLine", synthesis)
      put("highlightSide", if (lastScore != null) "con" else "pro")
      put("highlightBulletIndex", 0)
      put("statusBadge", sanitizeHoloChalkAscii("$speedTag ${idx + 1}/${scenario.lines.size}", 22))
      put("proAccentHex", "#5CD6F2")
      put("conAccentHex", "#F285C7")
      put("isDuoLayout", false)
    }.toString()
  }
}

package com.joyfulpascal.companion.ai

import com.joyfulpascal.companion.sensors.QuietPulseHapticCode
import java.util.Locale
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull

@Serializable
enum class QuietPulseGestureKind(val code: Int, val label: String) {
  NONE(0, "None"),
  AIR_PINCH(1, "Air-Pinch"),
  DOUBLE_PINCH(2, "Double-Pinch"),
  PEACE_SIGN(3, "Peace Sign"),
  OPEN_PALM_HOLD(4, "Open Palm Hold"),
  VOLUME_DOUBLE_TAP(5, "Volume Double-Tap"),
  BLE_PINCH(6, "BLE Pinch");

  companion object {
    fun fromCode(code: Int): QuietPulseGestureKind = entries.firstOrNull { it.code == code } ?: NONE
  }
}

@Serializable
enum class QuietPulsePatternKind(val code: Int, val label: String) {
  NONE(0, "None"),
  SOFT_HEARTBEAT(1, "Soft Heartbeat"),
  POMODORO_FOCUS_START(2, "Focus Start"),
  POMODORO_BREAK_WAVE(3, "Break Wave"),
  GENTLE_CHECK_IN(4, "Gentle Check-In"),
  QUIET_BOOKMARK_ACK(5, "Bookmark Ack"),
  ASMR_BREATH_PULSE(6, "ASMR Breath");

  fun toHapticCode(): QuietPulseHapticCode = QuietPulseHapticCode.fromCode(code)

  companion object {
    fun fromCode(code: Int): QuietPulsePatternKind = entries.firstOrNull { it.code == code } ?: NONE
  }
}

@Serializable
enum class QuietPulseActionKind(val code: Int, val label: String) {
  NONE(0, "None"),
  TOGGLE_POMODORO(1, "Toggle Pomodoro"),
  SILENT_CHECK_IN(2, "Silent Check-In"),
  SAVE_QUIET_BOOKMARK(3, "Save Quiet Bookmark"),
  TOGGLE_VOICE_MUTE(4, "Toggle Voice Mute"),
  SEND_WARM_PULSE(5, "Send Warm Pulse");

  companion object {
    fun fromCode(code: Int): QuietPulseActionKind = entries.firstOrNull { it.code == code } ?: NONE
  }
}

@Serializable
data class QuietPulsePreferences(
  val enabled: Boolean = false,
  val volumeShortcutEnabled: Boolean = false,
  val pomodoroHapticSyncEnabled: Boolean = true,
  val asmrBreathHapticEnabled: Boolean = true,
  val bleWearableEnabled: Boolean = false,
  val hapticIntensity01: Float = 0.75f,
  val volumeDoubleTapAction: QuietPulseActionKind = QuietPulseActionKind.SAVE_QUIET_BOOKMARK
) {
  fun sanitized(): QuietPulsePreferences = copy(
    hapticIntensity01 = QuietPulseEngine.sanitizeIntensity(hapticIntensity01)
  )
}

data class QuietPulseSignalPayload(
  val direction: String = QuietPulseEngine.DIRECTION_POLL,
  val pattern: QuietPulsePatternKind = QuietPulsePatternKind.NONE,
  val gesture: QuietPulseGestureKind = QuietPulseGestureKind.NONE,
  val action: QuietPulseActionKind = QuietPulseActionKind.NONE,
  val intensity01: Float = 0.75f,
  val breathHz: Float = 0f,
  val timestampMs: Long = 0L
)

/**
 * Optional BLE wearable micro-gesture provider interface (zero mandatory manifest BLE permissions).
 */
interface AndroidEmgGestureProvider {
  val isConnected: Boolean
  val deviceLabel: String
  fun arm(onGesture: (QuietPulseGestureKind, Float) -> Unit): Boolean
  fun disarm()
}

class ManagedStubEmgGestureProvider : AndroidEmgGestureProvider {
  private var armed = false
  private var callback: ((QuietPulseGestureKind, Float) -> Unit)? = null
  override val isConnected: Boolean get() = armed
  override val deviceLabel: String get() = if (armed) "Virtual BLE Link (Optional)" else "No BLE Wearable"

  override fun arm(onGesture: (QuietPulseGestureKind, Float) -> Unit): Boolean {
    callback = onGesture
    armed = true
    return true
  }

  override fun disarm() {
    armed = false
    callback = null
  }

  fun simulateBlePinch(confidence01: Float = 0.95f): Boolean {
    if (!armed) return false
    callback?.invoke(QuietPulseGestureKind.BLE_PINCH, confidence01.coerceIn(0f, 1f))
    return true
  }
}

/**
 * 1:1 Kotlin mirror of shared C# `QuietPulseProtocol` and `QuietPulseGestureStateMachine`
 * (`QuietPulseContracts.cs`) for Roadmap #22 (F2) Quiet Pulse.
 * Matches `tests/golden/f2_quiet_pulse_vectors.json` byte-for-byte.
 */
object QuietPulseEngine {
  const val MAX_SIGNAL_JSON_BYTES = 2 * 1024
  const val MAX_RESPONSE_JSON_BYTES = 4 * 1024
  const val MAX_PENDING_OUTBOUND_PULSES = 16
  const val MAX_RING_BUFFER_INDICATORS = 64
  const val ENTER_THRESHOLD = 0.72f
  const val EXIT_THRESHOLD = 0.45f
  const val DOUBLE_PINCH_WINDOW_MS = 450L
  const val OPEN_PALM_HOLD_DURATION_MS = 700L
  const val GESTURE_COOLDOWN_MS = 800L
  const val VOLUME_DOUBLE_TAP_WINDOW_MS = 420L

  const val DIRECTION_PHONE_TO_DESKTOP = "phone_to_desktop"
  const val DIRECTION_DESKTOP_TO_PHONE = "desktop_to_phone"
  const val DIRECTION_POLL = "poll"

  private val ALLOWED_SIGNAL_KEYS = setOf(
    "schemaVersion",
    "direction",
    "pattern",
    "gesture",
    "action",
    "intensity",
    "breathHz",
    "tsMs"
  )

  fun sanitizeIntensity(v: Float): Float = if (v.isFinite()) v.coerceIn(0.15f, 1.0f) else 0.75f
  fun sanitizeBreathHz(v: Float): Float = if (v.isFinite()) v.coerceIn(0f, 0.50f) else 0f

  fun sanitizeDirection(dir: String): String = when (dir) {
    DIRECTION_PHONE_TO_DESKTOP, DIRECTION_DESKTOP_TO_PHONE, DIRECTION_POLL -> dir
    else -> DIRECTION_POLL
  }

  fun serializeSignalWireJson(p: QuietPulseSignalPayload): String {
    val dir = sanitizeDirection(p.direction)
    val inten = sanitizeIntensity(p.intensity01)
    val bhz = sanitizeBreathHz(p.breathHz)
    val ts = if (p.timestampMs > 0L) p.timestampMs else 0L
    return String.format(
      Locale.US,
      "{\"schemaVersion\":1,\"direction\":\"%s\",\"pattern\":%d,\"gesture\":%d,\"action\":%d,\"intensity\":%.3f,\"breathHz\":%.3f,\"tsMs\":%d}",
      dir,
      p.pattern.code,
      p.gesture.code,
      p.action.code,
      inten,
      bhz,
      ts
    )
  }

  private val ALLOWED_RESPONSE_KEYS = setOf("accepted", "status", "pulses")
  private val strictOuterJson = Json { ignoreUnknownKeys = false }

  /**
   * Strict 8-key flat-JSON allowlist parser with \uXXXX escape decoding, duplicate-key rejection,
   * mandatory schemaVersion=1 &amp; direction, strict JSON integer grammar for integer fields,
   * and strict finite float grammar for intensity/breathHz.
   * Rejects nested objects/arrays, unknown keys, < or >, overflow, and > 2 KB payloads.
   */
  fun parseSignalWireJson(rawJson: String): QuietPulseSignalPayload? {
    if (rawJson.isBlank()) return null
    if (rawJson.toByteArray(Charsets.UTF_8).size > MAX_SIGNAL_JSON_BYTES) return null
    if (rawJson.contains('<') || rawJson.contains('>')) return null

    var idx = 0
    fun skipWs() {
      while (idx < rawJson.length && rawJson[idx].isWhitespace()) idx++
    }
    fun readJsonString(): String? {
      if (idx >= rawJson.length || rawJson[idx] != '"') return null
      idx++
      val sb = StringBuilder(32)
      while (idx < rawJson.length) {
        val c = rawJson[idx++]
        when {
          c == '"' -> return sb.toString()
          c == '\\' -> {
            if (idx >= rawJson.length) return null
            when (val esc = rawJson[idx++]) {
              '"' -> sb.append('"')
              '\\' -> sb.append('\\')
              '/' -> sb.append('/')
              'b' -> sb.append('\b')
              'f' -> sb.append('\u000C')
              'n' -> sb.append('\n')
              'r' -> sb.append('\r')
              't' -> sb.append('\t')
              'u' -> {
                if (idx + 4 > rawJson.length) return null
                val hex = rawJson.substring(idx, idx + 4)
                val code = hex.toIntOrNull(16) ?: return null
                sb.append(code.toChar())
                idx += 4
              }
              else -> return null
            }
          }
          c.code < 0x20 -> return null
          else -> sb.append(c)
        }
      }
      return null
    }
    fun readStrictLong(): Long? {
      val start = idx
      if (idx < rawJson.length && rawJson[idx] == '-') idx++
      val digitsStart = idx
      if (idx >= rawJson.length) return null
      if (rawJson[idx] == '0') {
        idx++
        if (idx < rawJson.length && rawJson[idx] in '0'..'9') return null
      } else if (rawJson[idx] in '1'..'9') {
        while (idx < rawJson.length && rawJson[idx] in '0'..'9') idx++
      } else {
        return null
      }
      if (idx == digitsStart) return null
      if (idx < rawJson.length && (rawJson[idx] == '.' || rawJson[idx] == 'e' || rawJson[idx] == 'E')) return null
      return rawJson.substring(start, idx).toLongOrNull()
    }
    fun readStrictFiniteFloat(): Float? {
      val start = idx
      if (idx < rawJson.length && rawJson[idx] == '-') idx++
      if (idx >= rawJson.length) return null
      if (rawJson[idx] == '0') {
        idx++
        if (idx < rawJson.length && rawJson[idx] in '0'..'9') return null
      } else if (rawJson[idx] in '1'..'9') {
        while (idx < rawJson.length && rawJson[idx] in '0'..'9') idx++
      } else {
        return null
      }
      if (idx < rawJson.length && rawJson[idx] == '.') {
        idx++
        val fracStart = idx
        while (idx < rawJson.length && rawJson[idx] in '0'..'9') idx++
        if (idx == fracStart) return null
      }
      if (idx < rawJson.length && (rawJson[idx] == 'e' || rawJson[idx] == 'E')) {
        idx++
        if (idx < rawJson.length && (rawJson[idx] == '+' || rawJson[idx] == '-')) idx++
        val expStart = idx
        while (idx < rawJson.length && rawJson[idx] in '0'..'9') idx++
        if (idx == expStart) return null
      }
      val d = rawJson.substring(start, idx).toDoubleOrNull() ?: return null
      if (!d.isFinite()) return null
      val f = d.toFloat()
      return if (f.isFinite()) f else null
    }

    skipWs()
    if (idx >= rawJson.length || rawJson[idx] != '{') return null
    idx++
    skipWs()
    if (idx < rawJson.length && rawJson[idx] == '}') return null

    var dir = DIRECTION_POLL
    var sawDir = false
    var sawSchemaVersion = false
    var pattern = QuietPulsePatternKind.NONE
    var gesture = QuietPulseGestureKind.NONE
    var action = QuietPulseActionKind.NONE
    var intensity = 0.75f
    var breathHz = 0f
    var tsMs = 0L
    val seenKeys = HashSet<String>(8)

    while (idx < rawJson.length) {
      skipWs()
      val key = readJsonString() ?: return null
      if (key !in ALLOWED_SIGNAL_KEYS) return null
      if (!seenKeys.add(key)) return null

      skipWs()
      if (idx >= rawJson.length || rawJson[idx] != ':') return null
      idx++
      skipWs()
      if (idx >= rawJson.length) return null
      val ch = rawJson[idx]
      if (ch == '{' || ch == '[') return null

      when (key) {
        "direction" -> {
          val dv = readJsonString() ?: return null
          if (dv != DIRECTION_PHONE_TO_DESKTOP && dv != DIRECTION_DESKTOP_TO_PHONE && dv != DIRECTION_POLL) {
            return null
          }
          dir = dv
          sawDir = true
        }
        "intensity" -> {
          val fv = readStrictFiniteFloat() ?: return null
          intensity = sanitizeIntensity(fv)
        }
        "breathHz" -> {
          val fv = readStrictFiniteFloat() ?: return null
          breathHz = sanitizeBreathHz(fv)
        }
        else -> {
          val iv = readStrictLong() ?: return null
          when (key) {
            "schemaVersion" -> {
              if (iv != 1L) return null
              sawSchemaVersion = true
            }
            "pattern" -> {
              if (iv !in QuietPulsePatternKind.NONE.code.toLong()..QuietPulsePatternKind.ASMR_BREATH_PULSE.code.toLong()) return null
              pattern = QuietPulsePatternKind.fromCode(iv.toInt())
            }
            "gesture" -> {
              if (iv !in QuietPulseGestureKind.NONE.code.toLong()..QuietPulseGestureKind.BLE_PINCH.code.toLong()) return null
              gesture = QuietPulseGestureKind.fromCode(iv.toInt())
            }
            "action" -> {
              if (iv !in QuietPulseActionKind.NONE.code.toLong()..QuietPulseActionKind.SEND_WARM_PULSE.code.toLong()) return null
              action = QuietPulseActionKind.fromCode(iv.toInt())
            }
            "tsMs" -> {
              if (iv < 0L) return null
              tsMs = iv
            }
            else -> return null
          }
        }
      }

      skipWs()
      if (idx >= rawJson.length) return null
      if (rawJson[idx] == ',') {
        idx++
        continue
      }
      if (rawJson[idx] == '}') {
        idx++
        break
      }
      return null
    }

    skipWs()
    if (idx != rawJson.length || !sawDir || !sawSchemaVersion) return null
    return QuietPulseSignalPayload(
      direction = dir,
      pattern = pattern,
      gesture = gesture,
      action = action,
      intensity01 = intensity,
      breathHz = breathHz,
      timestampMs = tsMs
    )
  }

  /**
   * Parses Desktop's `QUIET_PULSE_SIGNAL_RES` (`{"accepted":true,"status":"ok","pulses":[...]}`)
   * strictly via JSON AST validation: requires top-level object with only allowlisted keys,
   * `"accepted":true` boolean, array `"pulses"`, validates every nested pulse strictly via
   * [parseSignalWireJson], requires `direction == desktop_to_phone`, and caps at 16 pulses.
   */
  fun parseOutboundPulsesResponseJson(rawJson: String): List<QuietPulseSignalPayload> {
    if (rawJson.isBlank() || rawJson.toByteArray(Charsets.UTF_8).size > MAX_RESPONSE_JSON_BYTES) {
      return emptyList()
    }
    if (rawJson.contains('<') || rawJson.contains('>')) return emptyList()
    val root = runCatching { strictOuterJson.parseToJsonElement(rawJson) }.getOrNull() as? JsonObject
      ?: return emptyList()
    if (root.keys.any { it !in ALLOWED_RESPONSE_KEYS }) return emptyList()
    val acceptedPrim = root["accepted"] as? JsonPrimitive ?: return emptyList()
    if (acceptedPrim.isString || acceptedPrim.booleanOrNull != true) return emptyList()
    val pulsesArr = root["pulses"] as? JsonArray ?: return emptyList()

    val result = mutableListOf<QuietPulseSignalPayload>()
    for (el in pulsesArr) {
      if (result.size >= MAX_PENDING_OUTBOUND_PULSES) break
      val obj = el as? JsonObject ?: continue
      val parsed = parseSignalWireJson(obj.toString()) ?: continue
      if (parsed.direction != DIRECTION_DESKTOP_TO_PHONE) continue
      result.add(parsed)
    }
    return result
  }
}

/**
 * 1:1 Kotlin mirror of C# `QuietPulseGestureStateMachine`.
 */
class QuietPulseGestureStateMachine {
  private var pinchLatched = false
  private var peaceLatched = false
  private var palmLatched = false
  private var palmFiredForCurrentHold = false
  private var palmHoldStartMs = 0L

  private var pendingSinglePinch = false
  private var pinchReleasedSinceFirst = false
  private var firstPinchEdgeMs = 0L
  private var cooldownUntilMs = 0L

  fun reset() {
    pinchLatched = false
    peaceLatched = false
    palmLatched = false
    palmFiredForCurrentHold = false
    palmHoldStartMs = 0L
    pendingSinglePinch = false
    pinchReleasedSinceFirst = false
    firstPinchEdgeMs = 0L
    cooldownUntilMs = 0L
  }

  fun step(
    airPinchScore01: Float,
    peaceSignScore01: Float,
    openPalmScore01: Float,
    nowMs: Long
  ): QuietPulseGestureKind {
    val pinch = if (airPinchScore01.isFinite()) airPinchScore01.coerceIn(0f, 1f) else 0f
    val peace = if (peaceSignScore01.isFinite()) peaceSignScore01.coerceIn(0f, 1f) else 0f
    val palm = if (openPalmScore01.isFinite()) openPalmScore01.coerceIn(0f, 1f) else 0f

    var pinchRise = false
    if (!pinchLatched && pinch >= QuietPulseEngine.ENTER_THRESHOLD) {
      pinchLatched = true
      pinchRise = true
    } else if (pinchLatched && pinch <= QuietPulseEngine.EXIT_THRESHOLD) {
      pinchLatched = false
      if (pendingSinglePinch) pinchReleasedSinceFirst = true
    }

    var peaceRise = false
    if (!peaceLatched && peace >= QuietPulseEngine.ENTER_THRESHOLD) {
      peaceLatched = true
      peaceRise = true
    } else if (peaceLatched && peace <= QuietPulseEngine.EXIT_THRESHOLD) {
      peaceLatched = false
    }

    if (!palmLatched && palm >= QuietPulseEngine.ENTER_THRESHOLD) {
      palmLatched = true
      palmFiredForCurrentHold = false
      palmHoldStartMs = nowMs
    } else if (palmLatched && palm <= QuietPulseEngine.EXIT_THRESHOLD) {
      palmLatched = false
      palmFiredForCurrentHold = false
      palmHoldStartMs = 0L
    }

    if (nowMs < cooldownUntilMs) return QuietPulseGestureKind.NONE

    if (pinchRise) {
      if (pendingSinglePinch && pinchReleasedSinceFirst &&
        nowMs >= firstPinchEdgeMs && (nowMs - firstPinchEdgeMs) <= QuietPulseEngine.DOUBLE_PINCH_WINDOW_MS
      ) {
        pendingSinglePinch = false
        pinchReleasedSinceFirst = false
        cooldownUntilMs = nowMs + QuietPulseEngine.GESTURE_COOLDOWN_MS
        return QuietPulseGestureKind.DOUBLE_PINCH
      }
      pendingSinglePinch = true
      pinchReleasedSinceFirst = false
      firstPinchEdgeMs = nowMs
    } else if (pendingSinglePinch && nowMs >= firstPinchEdgeMs && (nowMs - firstPinchEdgeMs) > QuietPulseEngine.DOUBLE_PINCH_WINDOW_MS) {
      pendingSinglePinch = false
      pinchReleasedSinceFirst = false
      cooldownUntilMs = nowMs + QuietPulseEngine.GESTURE_COOLDOWN_MS
      return QuietPulseGestureKind.AIR_PINCH
    }

    if (peaceRise) {
      pendingSinglePinch = false
      pinchReleasedSinceFirst = false
      cooldownUntilMs = nowMs + QuietPulseEngine.GESTURE_COOLDOWN_MS
      return QuietPulseGestureKind.PEACE_SIGN
    }

    if (palmLatched && !palmFiredForCurrentHold &&
      nowMs >= palmHoldStartMs && (nowMs - palmHoldStartMs) >= QuietPulseEngine.OPEN_PALM_HOLD_DURATION_MS
    ) {
      palmFiredForCurrentHold = true
      pendingSinglePinch = false
      pinchReleasedSinceFirst = false
      cooldownUntilMs = nowMs + QuietPulseEngine.GESTURE_COOLDOWN_MS
      return QuietPulseGestureKind.OPEN_PALM_HOLD
    }

    return QuietPulseGestureKind.NONE
  }
}

/**
 * Foreground-only Volume-Rocker Double-Tap detector for Quiet Bookmark / Silent Check-In.
 * Requires two Volume-Down taps within 420 ms and enforces >= 800 ms cooldown.
 */
class VolumeDoubleTapDetector {
  private var lastTapMs: Long = Long.MIN_VALUE
  private var cooldownUntilMs: Long = Long.MIN_VALUE

  fun reset() {
    lastTapMs = Long.MIN_VALUE
    cooldownUntilMs = Long.MIN_VALUE
  }

  fun onVolumeTap(nowMs: Long): Boolean {
    if (nowMs < cooldownUntilMs) return false
    val prev = lastTapMs
    if (prev != Long.MIN_VALUE && nowMs >= prev && (nowMs - prev) <= QuietPulseEngine.VOLUME_DOUBLE_TAP_WINDOW_MS) {
      lastTapMs = Long.MIN_VALUE
      cooldownUntilMs = nowMs + QuietPulseEngine.GESTURE_COOLDOWN_MS
      return true
    }
    lastTapMs = nowMs
    return false
  }
}

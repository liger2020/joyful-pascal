package com.joyfulpascal.companion.ui.components

import android.annotation.SuppressLint
import android.net.Uri
import androidx.core.graphics.toColorInt
import android.os.Handler
import android.os.Looper
import android.view.ViewGroup
import android.webkit.JavascriptInterface
import android.webkit.RenderProcessGoneDetail
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.webkit.WebViewAssetLoader
import com.joyfulpascal.companion.data.BodyProportions
import com.joyfulpascal.companion.data.ModelStats
import com.joyfulpascal.companion.data.WardrobeStudioState
import java.io.ByteArrayInputStream
import java.io.File
import java.lang.ref.WeakReference
import java.net.URI
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.floatOrNull
import org.json.JSONObject

object MiyukiWebViewOriginGuard {
  const val ALLOWED_HOST = "appassets.androidplatform.net"
  const val VIEWER_PATH_PREFIX = "/assets/viewer/"

  fun isAllowedRequestUrl(url: String?): Boolean {
    if (url.isNullOrBlank()) return false
    return runCatching {
      val parsed = URI(url.trim())
      parsed.scheme.equals("https", ignoreCase = true) &&
        parsed.host.equals(ALLOWED_HOST, ignoreCase = true) &&
        parsed.userInfo == null &&
        parsed.port == -1
    }.getOrDefault(false)
  }

  fun isAllowedRequestUri(uri: Uri?): Boolean {
    return isAllowedRequestUrl(uri?.toString())
  }

  fun isAllowedNavigationUrl(url: String?): Boolean {
    if (!isAllowedRequestUrl(url)) return false
    return runCatching {
      val parsed = URI(url!!.trim())
      val path = parsed.rawPath.orEmpty()
      path.startsWith(VIEWER_PATH_PREFIX) && !path.contains("..")
    }.getOrDefault(false)
  }
}

object MiyukiBridgeScriptBuilder {
  val VALID_EMOTIONS = setOf("neutral", "happy", "angry", "sad", "relaxed", "surprised")
  val VALID_GESTURES = setOf("Idle", "Wave", "Peace", "Nod", "Think", "Bow", "HeartBow", "Headpat_React")
  val VALID_VISEMES = setOf("aa", "ih", "ou", "ee", "oh")
  val VALID_CAMERA_PRESETS = setOf("face", "upper", "full")
  val VALID_ENVIRONMENT_PRESETS = setOf("Studio Dark", "Daylight Sun", "Sunset Warmth", "Midnight Neon", "AR Desk Mode")
  val VALID_WORK_PERIODS = setOf("Auto", "Morning", "Noon", "Sunset", "Night")
  val VALID_WEATHER_PRESETS = setOf("Clear", "LightRain", "Snowflakes", "CherryBlossoms", "ShootingStars", "Fireworks")
  val VALID_ACTIVITIES = setOf("SeatedIdle", "WorkingFocus", "SippingTea", "BreakStretch", "GreetingWave", "ChatListening", "AsmrHeadRest")
  val VALID_LIVELINESS = setOf("calm", "natural", "expressive")
  val VALID_RENDER_STYLES = setOf("Auto", "AnimeToon", "SemiRealisticPBR")
  val VALID_ROOM_STAGES = setOf(
    "Cozy Study Desk",
    "Anime Room",
    "Studio Stage",
    "Modern Loft",
    "Cafe Window",
    "Night Balcony",
    "Gaussian Splat Room"
  )
  val VALID_GROUP_FORMATIONS = setOf("Duo", "Triangle", "VShape")
  val VALID_GROUP_SYNC_PATTERNS = setOf("Unison", "Mirror", "CanonWave")
  val VALID_PERFORMANCE_TIERS = setOf("nominal", "moderate", "moderate_30", "severe")
  val VALID_TOUCH_ZONES = setOf("headpat", "cheekLeft", "cheekRight", "noseBoop", "handLeft", "handRight", "hairRibbon", "bodyTap")
  val VALID_TOY_KINDS = setOf("none", "firefly", "paperPlane", "floatingPen")
  val VALID_PROP_KINDS = setOf("none", "teacup", "snack", "plushie", "notebook", "umbrella")
  val VALID_DESK_MEMORY_SLOTS = setOf("WallArtFrame", "DeskKeepsake")
  const val MAX_WALL_ART_DATA_URL_CHARS = 140_000
  const val MAX_SPEECH_ARTICULATION_JSON_CHARS = 1024
  private val SPEECH_KEY_TO_COMPACT = mapOf(
    "jo" to "jo", "jawOpen" to "jo",
    "mc" to "mc", "mouthClose" to "mc",
    "mf" to "mf", "mouthFunnel" to "mf",
    "mp" to "mp", "mouthPucker" to "mp",
    "mrl" to "mrl", "mouthRollLower" to "mrl",
    "mru" to "mru", "mouthRollUpper" to "mru",
    "mpr" to "mpr", "mouthPress" to "mpr",
    "mst" to "mst", "mouthStretch" to "mst",
    "msm" to "msm", "mouthSmile" to "msm",
    "mld" to "mld", "mouthLowerDown" to "mld",
    "muu" to "muu", "mouthUpperUp" to "muu",
    "msu" to "msu", "mouthShrugUpper" to "msu",
    "to" to "to", "tongueOut" to "to",
    "biu" to "biu", "browInnerUp" to "biu",
    "bou" to "bou", "browOuterUp" to "bou",
    "cs" to "cs", "cheekSquint" to "cs",
    "br" to "br", "breathInhale" to "br",
    "ss" to "ss", "syllableStress" to "ss",
    "rms" to "rms", "audioRms" to "rms",
    "aa" to "aa", "ih" to "ih", "ou" to "ou", "ee" to "ee", "oh" to "oh"
  )
  const val AR_WALK_MAX_X = 1.2f
  const val AR_WALK_MAX_Z = 0.8f
  const val BUNDLED_MODEL_URL_PREFIX = "https://appassets.androidplatform.net/assets/models/"
  const val CUSTOM_MODEL_URL_PREFIX = "https://appassets.androidplatform.net/custom-models/"
  const val CUSTOM_DANCE_URL_PREFIX = "https://appassets.androidplatform.net/custom-dances/"
  const val CUSTOM_SPLAT_URL_PREFIX = "https://appassets.androidplatform.net/custom-splats/"
  const val CUSTOM_ACCESSORY_URL_PREFIX = "https://appassets.androidplatform.net/custom-accessories/"
  val VALID_WARDROBE_SLOTS = setOf("Eyewear", "Headwear", "Neckwear", "Shoulders")
  val VALID_BUILT_IN_ACCESSORIES = setOf(
    "None", "ScholarGlasses", "StarlightVisor", "VelvetRibbonBow",
    "WinterBeret", "SilkScarf", "CrystalChoker", "FrostCapelet"
  )
  private val BUILT_IN_TO_SLOT = mapOf(
    "ScholarGlasses" to "Eyewear",
    "StarlightVisor" to "Eyewear",
    "VelvetRibbonBow" to "Headwear",
    "WinterBeret" to "Headwear",
    "SilkScarf" to "Neckwear",
    "CrystalChoker" to "Neckwear",
    "FrostCapelet" to "Shoulders"
  )
  const val MAX_FABRIC_PROFILE_JSON_CHARS = 2048
  const val MAX_HOLO_CHALK_JSON_CHARS = 8192
  val VALID_HOLO_CHALK_SIDES = setOf("none", "pro", "con", "synthesis")
  private val HEX_COLOR_REGEX = Regex("^#[0-9A-Fa-f]{6}$")
  const val MAX_BRIDGE_CALLBACK_CHARS = 65_536
  const val MAX_BRIDGE_SNAPSHOT_CHARS = 12 * 1024 * 1024
  private val payloadJson = Json { ignoreUnknownKeys = true }

  private val SAFE_MODEL_FILE_REGEX = Regex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\\.(vrm|glb)$", RegexOption.IGNORE_CASE)
  private val SAFE_MODEL_CACHE_QUERY_REGEX = Regex("^\\?t=\\d{1,20}$")
  private val SAFE_CUSTOM_DANCE_FILE_REGEX = Regex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\\.vrma$", RegexOption.IGNORE_CASE)
  private val SAFE_CUSTOM_SPLAT_FILE_REGEX = Regex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\\.(splat|ply|spz|glb|gltf)$", RegexOption.IGNORE_CASE)
  private val SAFE_CUSTOM_ACCESSORY_FILE_REGEX = Regex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\\.glb$", RegexOption.IGNORE_CASE)
  private val VALID_WALL_ART_DATA_URL_REGEX = Regex("^data:image/jpeg;base64,[A-Za-z0-9+/=]+$")

  fun isValidCustomModelUrl(url: String?): Boolean {
    return isValidModelUrlWithPrefix(url, CUSTOM_MODEL_URL_PREFIX, allowCacheQuery = true)
  }

  fun isValidModelUrl(url: String?): Boolean {
    return isValidModelUrlWithPrefix(url, BUNDLED_MODEL_URL_PREFIX, allowCacheQuery = false) ||
      isValidModelUrlWithPrefix(url, CUSTOM_MODEL_URL_PREFIX, allowCacheQuery = true)
  }

  private fun isValidModelUrlWithPrefix(
    url: String?,
    prefix: String,
    allowCacheQuery: Boolean
  ): Boolean {
    if (url.isNullOrBlank()) return false
    if (!url.startsWith(prefix)) return false
    if (url.contains("..") || url.contains('#') || url.contains('\\') || url.contains('%')) return false
    if (url.any { it.isWhitespace() || it.code < 32 }) return false
    val remainder = url.removePrefix(prefix)
    val qIdx = remainder.indexOf('?')
    val filePart = if (qIdx >= 0) {
      if (!allowCacheQuery) return false
      val query = remainder.substring(qIdx)
      if (!SAFE_MODEL_CACHE_QUERY_REGEX.matches(query)) return false
      remainder.substring(0, qIdx)
    } else {
      remainder
    }
    return filePart.isNotEmpty() && !filePart.contains('/') && SAFE_MODEL_FILE_REGEX.matches(filePart)
  }

  fun isValidCustomSplatUrl(url: String?): Boolean {
    if (url.isNullOrBlank()) return false
    if (!url.startsWith(CUSTOM_SPLAT_URL_PREFIX)) return false
    if (!url.endsWith(".splat", ignoreCase = true) &&
      !url.endsWith(".ply", ignoreCase = true) &&
      !url.endsWith(".spz", ignoreCase = true) &&
      !url.endsWith(".glb", ignoreCase = true) &&
      !url.endsWith(".gltf", ignoreCase = true)
    ) return false
    if (url.contains("..") || url.contains('?') || url.contains('#') || url.contains('\\') || url.contains('%')) return false
    if (url.any { it.isWhitespace() || it.code < 32 }) return false
    val filePart = url.removePrefix(CUSTOM_SPLAT_URL_PREFIX)
    return filePart.isNotEmpty() && !filePart.contains('/') && SAFE_CUSTOM_SPLAT_FILE_REGEX.matches(filePart)
  }

  fun buildLoadGaussianSplat(url: String): String {
    require(isValidCustomSplatUrl(url)) { "Invalid custom splat URL." }
    val qUrl = quote(url)
    return "window.CompanionBridge && window.CompanionBridge.loadGaussianSplat($qUrl);"
  }

  fun buildClearGaussianSplat(): String {
    return "window.CompanionBridge && window.CompanionBridge.clearGaussianSplat();"
  }

  fun buildSetArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float): String {
    val safeLux = sanitizeFloat(luxNormalized, 0f, 1f, 0.5f)
    val safeR = sanitizeFloat(r, 0.75f, 1.25f, 1.0f)
    val safeG = sanitizeFloat(g, 0.75f, 1.25f, 1.0f)
    val safeB = sanitizeFloat(b, 0.75f, 1.25f, 1.0f)
    return "window.CompanionBridge && window.CompanionBridge.setArLightEstimate($safeLux, $safeR, $safeG, $safeB);"
  }

  fun isValidCustomDanceUrl(url: String?): Boolean {
    if (url.isNullOrBlank()) return false
    if (!url.startsWith(CUSTOM_DANCE_URL_PREFIX)) return false
    if (!url.endsWith(".vrma", ignoreCase = true)) return false
    if (url.contains("..") || url.contains('?') || url.contains('#') || url.contains('\\') || url.contains('%')) return false
    if (url.any { it.isWhitespace() || it.code < 32 }) return false
    val filePart = url.removePrefix(CUSTOM_DANCE_URL_PREFIX)
    return filePart.isNotEmpty() && !filePart.contains('/') && SAFE_CUSTOM_DANCE_FILE_REGEX.matches(filePart)
  }

  fun buildLoadVrmaDance(url: String, name: String, loop: Boolean = true): String {
    require(isValidCustomDanceUrl(url)) { "Invalid custom dance URL." }
    val cleanName = name.replace("\r", " ").replace("\n", " ").trim().ifEmpty { "Custom Dance" }
    val qUrl = quote(url)
    val qName = quote(cleanName)
    return "window.CompanionBridge && window.CompanionBridge.loadVrmaDance($qUrl, $qName, $loop);"
  }

  fun buildStopVrmaDance(): String {
    return "window.CompanionBridge && window.CompanionBridge.stopVrmaDance();"
  }

  fun buildSetVrmaDanceSpeed(speed: Float): String {
    val safeSpeed = sanitizeFloat(speed, 0.25f, 2.0f, 1.0f)
    return "window.CompanionBridge && window.CompanionBridge.setVrmaDanceSpeed($safeSpeed);"
  }

  fun sanitizeFloat(value: Float, min: Float, max: Float, default: Float): Float {
    return if (value.isFinite()) value.coerceIn(min, max) else default
  }

  fun quote(string: String?): String {
    if (string == null || string.isEmpty()) return "\"\""
    val quoted = runCatching { JSONObject.quote(string) }.getOrNull()
    if (!quoted.isNullOrEmpty() && quoted != "null") {
      return quoted.replace("\u2028", "\\u2028").replace("\u2029", "\\u2029")
    }
    val sb = StringBuilder(string.length + 8)
    sb.append('"')
    for (c in string) {
      when (c) {
        '\\', '"' -> sb.append('\\').append(c)
        '\b' -> sb.append("\\b")
        '\t' -> sb.append("\\t")
        '\n' -> sb.append("\\n")
        '\u000c' -> sb.append("\\f")
        '\r' -> sb.append("\\r")
        '\u2028' -> sb.append("\\u2028")
        '\u2029' -> sb.append("\\u2029")
        else -> {
          if (c.code < ' '.code) {
            val hex = "000" + Integer.toHexString(c.code)
            sb.append("\\u").append(hex.substring(hex.length - 4))
          } else {
            sb.append(c)
          }
        }
      }
    }
    sb.append('"')
    return sb.toString()
  }

  fun buildSetExpression(emotion: String): String {
    val clean = emotion.trim().lowercase()
    val validated = if (clean in VALID_EMOTIONS) clean else "neutral"
    val quoted = quote(validated)
    return "window.CompanionBridge && window.CompanionBridge.setExpression($quoted);"
  }

  fun buildSetGesture(gesture: String, durationSec: Float): String {
    val trimmed = gesture.trim()
    val matched = VALID_GESTURES.firstOrNull { it.equals(trimmed, ignoreCase = true) } ?: "Idle"
    val safeDuration = sanitizeFloat(durationSec, 0f, 60f, 0f)
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setGesture($quoted, $safeDuration);"
  }

  fun buildSetViseme(vowel: String?, weight: Float): String {
    val safeWeight = sanitizeFloat(weight, 0f, 1f, 0.85f)
    if (vowel == null) {
      return "window.CompanionBridge && window.CompanionBridge.setViseme(null, 0);"
    }
    val cleanVowel = vowel.trim().lowercase()
    return if (cleanVowel in VALID_VISEMES) {
      val quoted = quote(cleanVowel)
      "window.CompanionBridge && window.CompanionBridge.setViseme($quoted, $safeWeight);"
    } else {
      "window.CompanionBridge && window.CompanionBridge.setViseme(null, 0);"
    }
  }

  fun buildSetSpeaking(speaking: Boolean): String {
    return "window.CompanionBridge && window.CompanionBridge.setSpeaking($speaking);"
  }

  fun buildSetBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float): String {
    val safeBust = sanitizeFloat(bust, 0f, 1.5f, 0f)
    val safeWaist = sanitizeFloat(waist, 0f, 1.5f, 0f)
    val safeHip = sanitizeFloat(hip, 0f, 1.5f, 0f)
    val safeThigh = sanitizeFloat(thigh, 0f, 1.5f, 0f)
    return "window.CompanionBridge && window.CompanionBridge.setBodyProportions($safeBust, $safeWaist, $safeHip, $safeThigh);"
  }

  fun buildSetCameraPreset(preset: String): String {
    val clean = preset.trim().lowercase()
    val validated = if (clean in VALID_CAMERA_PRESETS) clean else "upper"
    val quoted = quote(validated)
    return "window.CompanionBridge && window.CompanionBridge.setCameraPreset($quoted);"
  }

  fun buildSetEnvironmentPreset(preset: String): String {
    val trimmed = preset.trim()
    val matched = VALID_ENVIRONMENT_PRESETS.firstOrNull {
      it.equals(trimmed, ignoreCase = true) ||
        it.replace(" ", "-").equals(trimmed, ignoreCase = true) ||
        it.replace(" ", "_").equals(trimmed, ignoreCase = true)
    } ?: "Studio Dark"
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setEnvironmentPreset($quoted);"
  }

  fun buildSetLookAtTarget(normX: Float, normY: Float, active: Boolean): String {
    val safeX = sanitizeFloat(normX, -1f, 1f, 0f)
    val safeY = sanitizeFloat(normY, -1f, 1f, 0f)
    return "window.CompanionBridge && window.CompanionBridge.setLookAtTarget($safeX, $safeY, $active);"
  }

  fun buildSetArPassthrough(enabled: Boolean): String {
    return "window.CompanionBridge && window.CompanionBridge.setArPassthrough($enabled);"
  }

  fun buildSetLiveliness(preset: String): String {
    val clean = preset.trim().lowercase()
    val validated = if (clean in VALID_LIVELINESS) clean else "natural"
    val quoted = quote(validated)
    return "window.CompanionBridge && window.CompanionBridge.setLiveliness($quoted);"
  }

  fun buildSetListening(listening: Boolean, intensity: Float = 0.5f): String {
    val safeIntensity = sanitizeFloat(intensity, 0f, 1f, 0.5f)
    return "window.CompanionBridge && window.CompanionBridge.setListening($listening, $safeIntensity);"
  }

  fun buildSetThinking(thinking: Boolean): String {
    return "window.CompanionBridge && window.CompanionBridge.setThinking($thinking);"
  }

  private fun normalizeEnumToken(raw: String): String {
    return raw.trim().replace(" ", "").replace("-", "").replace("_", "").lowercase()
  }

  fun buildSetWorkPeriod(period: String): String {
    val norm = normalizeEnumToken(period)
    val matched = VALID_WORK_PERIODS.firstOrNull { normalizeEnumToken(it) == norm } ?: "Auto"
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setWorkPeriod($quoted);"
  }

  fun buildSetWeatherPreset(preset: String): String {
    val norm = normalizeEnumToken(preset)
    val matched = VALID_WEATHER_PRESETS.firstOrNull { normalizeEnumToken(it) == norm } ?: "Clear"
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setWeatherPreset($quoted);"
  }

  fun buildSetActivity(activity: String): String {
    val norm = normalizeEnumToken(activity)
    val matched = VALID_ACTIVITIES.firstOrNull { normalizeEnumToken(it) == norm } ?: "SeatedIdle"
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setActivity($quoted);"
  }

  fun normalizeRenderStyle(style: String?): String {
    return when (normalizeEnumToken(style ?: "")) {
      "animetoon", "anime", "animecel", "toon" -> "AnimeToon"
      "semirealisticpbr", "semirealpbr", "pbr", "semirealistic" -> "SemiRealisticPBR"
      else -> "Auto"
    }
  }

  fun buildSetRenderStyle(style: String): String {
    val matched = normalizeRenderStyle(style)
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setRenderStyle($quoted);"
  }

  fun normalizeRoomStage(stage: String?): String {
    val norm = normalizeEnumToken(stage ?: "")
    return when {
      norm.contains("splat") || norm.contains("gaussian") -> "Gaussian Splat Room"
      norm.contains("balcony") -> "Night Balcony"
      norm.contains("loft") -> "Modern Loft"
      norm.contains("cafe") || norm.contains("bistro") -> "Cafe Window"
      norm.contains("stage") || norm.contains("minimal") || norm.contains("webgl") -> "Studio Stage"
      norm.contains("anime") || norm.contains("25d") || norm == "room" -> "Anime Room"
      else -> "Cozy Study Desk"
    }
  }

  fun buildSetRoomStage(stage: String): String {
    val matched = normalizeRoomStage(stage)
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setRoomStage($quoted);"
  }

  fun buildSetRoomRealismBlend(blend01: Float): String {
    val safeBlend = sanitizeFloat(blend01, 0f, 1f, 0f)
    return "window.CompanionBridge && window.CompanionBridge.setRoomRealismBlend($safeBlend);"
  }

  fun normalizeGroupFormation(formation: String?): String {
    return when (normalizeEnumToken(formation ?: "")) {
      "triangle", "tri" -> "Triangle"
      "vshape", "v" -> "VShape"
      else -> "Duo"
    }
  }

  fun normalizeGroupSyncPattern(pattern: String?): String {
    return when (normalizeEnumToken(pattern ?: "")) {
      "mirror" -> "Mirror"
      "canonwave", "canon", "wave" -> "CanonWave"
      else -> "Unison"
    }
  }

  fun buildSetGroupDanceSquad(squadJson: String): String {
    val parsed = runCatching { payloadJson.parseToJsonElement(squadJson) }.getOrNull()
    val safeJson = if (parsed is JsonArray || parsed is JsonObject) parsed.toString() else "[]"
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.CompanionBridge && window.CompanionBridge.setGroupDanceSquad($quoted);"
  }

  fun buildSetGroupFormation(formation: String): String {
    val matched = normalizeGroupFormation(formation)
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setGroupFormation($quoted);"
  }

  fun buildSetGroupSyncPattern(pattern: String, canonBeatLag: Float = 0.5f): String {
    val matched = normalizeGroupSyncPattern(pattern)
    val safeLag = sanitizeFloat(canonBeatLag, 0f, 2.0f, 0.5f)
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setGroupSyncPattern($quoted, $safeLag);"
  }

  fun buildStopGroupDance(): String {
    return "window.CompanionBridge && window.CompanionBridge.stopGroupDance();"
  }

  fun buildSetDanceMirror(enabled: Boolean): String {
    return "window.CompanionBridge && window.CompanionBridge.setDanceMirror($enabled);"
  }

  fun buildSetSoloPracticeDance(active: Boolean): String {
    return "window.CompanionBridge && window.CompanionBridge.setSoloPracticeDance($active);"
  }

  fun buildSetPoseFrozen(frozen: Boolean): String {
    return "window.CompanionBridge && window.CompanionBridge.setPoseFrozen($frozen);"
  }

  fun buildCaptureSnapshot(maxDim: Int = 720, quality: Float = 0.86f): String {
    val safeMaxDim = maxDim.coerceIn(128, 1920)
    val safeQuality = sanitizeFloat(quality, 0.3f, 0.98f, 0.86f)
    return "window.CompanionBridge && window.CompanionBridge.captureSnapshot($safeMaxDim, $safeQuality);"
  }

  fun normalizePerformanceTier(tier: String?): String {
    return when (normalizeEnumToken(tier ?: "")) {
      "severe", "critical", "emergency", "shutdown" -> "severe"
      "moderate30", "moderatestreaming" -> "moderate_30"
      "moderate" -> "moderate"
      else -> "nominal"
    }
  }

  fun buildSetPerformanceTier(tier: String): String {
    val matched = normalizePerformanceTier(tier)
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setPerformanceTier($quoted);"
  }

  fun normalizeTouchZone(zone: String?): String {
    return when (normalizeEnumToken(zone ?: "")) {
      "headpat", "head", "headpatreact" -> "headpat"
      "cheekleft", "leftcheek", "facepoke" -> "cheekLeft"
      "cheekright", "rightcheek" -> "cheekRight"
      "noseboop", "nose" -> "noseBoop"
      "handleft", "lefthand" -> "handLeft"
      "handright", "righthand" -> "handRight"
      "hairribbon", "ribbon", "hair" -> "hairRibbon"
      else -> "bodyTap"
    }
  }

  fun extractTouchZoneFromPayload(payloadJson: String?): String {
    if (payloadJson.isNullOrBlank() || payloadJson.length > MAX_BRIDGE_CALLBACK_CHARS) return "bodyTap"
    val trimmed = payloadJson.trim()
    val rawZone = if (trimmed.startsWith("{")) {
      runCatching { payloadJsonSerializer.decodeFromString<TouchZoneEventPayload>(trimmed).zone }.getOrDefault("")
    } else {
      trimmed
    }
    return normalizeTouchZone(rawZone)
  }

  private val payloadJsonSerializer = payloadJson

  fun buildTriggerTouchZone(zone: String): String {
    val matched = normalizeTouchZone(zone)
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.triggerTouchZone($quoted);"
  }

  fun normalizeToyKind(toyKind: String?): String {
    return when (normalizeEnumToken(toyKind ?: "")) {
      "firefly" -> "firefly"
      "paperplane", "plane" -> "paperPlane"
      "floatingpen", "pen" -> "floatingPen"
      else -> "none"
    }
  }

  fun buildSetActiveToy(toyKind: String): String {
    val matched = normalizeToyKind(toyKind)
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.setActiveToy($quoted);"
  }

  fun buildUpdateToyPointer(ndcX: Float, ndcY: Float): String {
    val safeX = sanitizeFloat(ndcX, -1f, 1f, 0f)
    val safeY = sanitizeFloat(ndcY, -1f, 1f, 0f)
    return "window.CompanionBridge && window.CompanionBridge.updateToyPointer($safeX, $safeY);"
  }

  fun normalizePropKind(propKind: String?): String {
    return when (normalizeEnumToken(propKind ?: "")) {
      "teacup", "tea", "cup" -> "teacup"
      "snack", "pastry", "cookie" -> "snack"
      "plushie", "plush", "shiba" -> "plushie"
      "notebook", "book" -> "notebook"
      "umbrella", "parasol" -> "umbrella"
      else -> "none"
    }
  }

  fun buildHandProp(propKind: String): String {
    val matched = normalizePropKind(propKind)
    val quoted = quote(matched)
    return "window.CompanionBridge && window.CompanionBridge.handProp($quoted);"
  }

  fun buildWalkToArPoint(worldX: Float, worldZ: Float): String {
    val safeX = sanitizeFloat(worldX, -AR_WALK_MAX_X, AR_WALK_MAX_X, 0f)
    val safeZ = sanitizeFloat(worldZ, -AR_WALK_MAX_Z, AR_WALK_MAX_Z, 0f)
    return "window.CompanionBridge && window.CompanionBridge.walkToArPoint($safeX, $safeZ);"
  }

  fun buildCancelArWalk(): String {
    return "window.CompanionBridge && window.CompanionBridge.cancelArWalk();"
  }

  fun buildSetDeviceTilt(tiltX: Float, tiltY: Float): String {
    val safeX = sanitizeFloat(tiltX, -1f, 1f, 0f)
    val safeY = sanitizeFloat(tiltY, -1f, 1f, 0f)
    return "window.CompanionBridge && window.CompanionBridge.setDeviceTilt($safeX, $safeY);"
  }

  fun buildTriggerPhoneShake(intensity: Float = 0.7f): String {
    val safeIntensity = sanitizeFloat(intensity, 0.1f, 1.0f, 0.7f)
    return "window.CompanionBridge && window.CompanionBridge.triggerPhoneShake($safeIntensity);"
  }

  fun isValidWallArtDataUrl(dataUrl: String?): Boolean {
    if (dataUrl == null) return false
    val clean = dataUrl.trim()
    if (clean.isEmpty()) return true
    if (clean.length > MAX_WALL_ART_DATA_URL_CHARS) return false
    return VALID_WALL_ART_DATA_URL_REGEX.matches(clean)
  }

  fun normalizeKeepsakeSlot(raw: String?): String {
    val n = normalizeEnumToken(raw ?: "")
    return when {
      "lantern" in n -> "MilestoneLantern"
      "hourglass" in n -> "MemoryHourglass"
      "sakura" in n || "prism" in n -> "SakuraPrism"
      "starlight" in n || "orrery" in n -> "StarlightOrrery"
      "academy" in n || "crest" in n -> "AcademyCrest"
      else -> "CrystalSnowflake"
    }
  }

  fun normalizeTeacupStyle(raw: String?): String {
    val n = normalizeEnumToken(raw ?: "")
    return when {
      "aurora" in n -> "AuroraGlaze"
      "kintsugi" in n -> "KintsugiGold"
      "sakura" in n || "blush" in n -> "SakuraBlush"
      "midnight" in n || "gold" in n -> "MidnightGold"
      "matcha" in n || "ceramic" in n -> "MatchaCeramic"
      else -> "PorcelainSnowflake"
    }
  }

  fun normalizeDeskMemorySlotKind(raw: String?): String? {
    return when (normalizeEnumToken(raw ?: "")) {
      "wallartframe", "wallart", "frame" -> "WallArtFrame"
      "deskkeepsake", "keepsake" -> "DeskKeepsake"
      else -> null
    }
  }

  fun buildSetDeskWallArtDataUrl(dataUrl: String): String {
    val clean = dataUrl.trim()
    val safe = if (isValidWallArtDataUrl(clean)) clean else ""
    val quoted = quote(safe)
    return "window.CompanionBridge && window.CompanionBridge.setDeskWallArtDataUrl($quoted);"
  }

  fun buildSetDeskKeepsakeVisual(slotId: String): String {
    val quoted = quote(normalizeKeepsakeSlot(slotId))
    return "window.CompanionBridge && window.CompanionBridge.setDeskKeepsakeVisual($quoted);"
  }

  fun buildSetDeskTeacupStyle(styleId: String): String {
    val quoted = quote(normalizeTeacupStyle(styleId))
    return "window.CompanionBridge && window.CompanionBridge.setDeskTeacupStyle($quoted);"
  }

  fun sanitizeSpeechArticulationJson(frameJson: String?): String {
    if (frameJson.isNullOrBlank()) return "{}"
    val trimmed = frameJson.trim()
    if (trimmed.length > MAX_SPEECH_ARTICULATION_JSON_CHARS || trimmed.contains('<') || trimmed.contains('>')) {
      return "{}"
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject ?: return "{}"
    val canonicalValues = LinkedHashMap<String, Float>(parsed.size)
    for ((k, v) in parsed) {
      val compactKey = SPEECH_KEY_TO_COMPACT[k] ?: continue
      val prim = v as? JsonPrimitive ?: continue
      if (prim.isString) continue
      val num = prim.floatOrNull ?: continue
      if (!num.isFinite()) continue
      val clamped = num.coerceIn(0f, 1f)
      if (clamped <= 0.0005f) continue
      val prev = canonicalValues[compactKey] ?: 0f
      if (clamped > prev) canonicalValues[compactKey] = clamped
    }
    if (canonicalValues.isEmpty()) return "{}"
    val sb = StringBuilder(trimmed.length.coerceAtMost(320))
    sb.append('{')
    var first = true
    for ((k, clamped) in canonicalValues) {
      if (!first) sb.append(',')
      first = false
      sb.append('"').append(k).append("\":").append(String.format(java.util.Locale.US, "%.3f", clamped))
    }
    sb.append('}')
    return sb.toString()
  }

  fun buildSetSpeechArticulationFrame(frameJson: String): String {
    val safeJson = sanitizeSpeechArticulationJson(frameJson)
    val quoted = quote(safeJson)
    return "window.CompanionBridge && window.CompanionBridge.setSpeechArticulationFrame($quoted);"
  }

  fun isValidCustomAccessoryUrl(url: String?): Boolean {
    if (url.isNullOrBlank()) return false
    if (!url.startsWith(CUSTOM_ACCESSORY_URL_PREFIX)) return false
    if (url.contains("..") || url.contains('#') || url.contains('\\') || url.contains('%')) return false
    if (url.any { it.isWhitespace() || it.code < 32 }) return false
    val remainder = url.removePrefix(CUSTOM_ACCESSORY_URL_PREFIX)
    val qIdx = remainder.indexOf('?')
    val filePart = if (qIdx >= 0) {
      val query = remainder.substring(qIdx)
      if (!SAFE_MODEL_CACHE_QUERY_REGEX.matches(query)) return false
      remainder.substring(0, qIdx)
    } else {
      remainder
    }
    return filePart.isNotEmpty() && !filePart.contains('/') && SAFE_CUSTOM_ACCESSORY_FILE_REGEX.matches(filePart)
  }

  fun normalizeWardrobeSlot(raw: String?): String? {
    return when (normalizeEnumToken(raw ?: "")) {
      "eyewear", "glasses", "visor" -> "Eyewear"
      "headwear", "hat", "bow", "beret" -> "Headwear"
      "neckwear", "neck", "scarf", "choker" -> "Neckwear"
      "shoulders", "shoulder", "capelet", "cape" -> "Shoulders"
      else -> null
    }
  }

  fun normalizeBuiltInAccessory(raw: String?): String? {
    val norm = normalizeEnumToken(raw ?: "")
    if (norm.isEmpty() || norm == "none" || norm == "clear" || norm == "off") return "None"
    return VALID_BUILT_IN_ACCESSORIES.firstOrNull { normalizeEnumToken(it) == norm }
  }

  fun isBuiltInAllowedForSlot(slot: String, builtInId: String): Boolean {
    if (builtInId == "None") return true
    return BUILT_IN_TO_SLOT[builtInId] == slot
  }

  fun sanitizeFabricStudioProfileJson(profileJson: String?): String {
    val def = WardrobeStudioState.createDefault()
    if (profileJson.isNullOrBlank() || profileJson.length > MAX_FABRIC_PROFILE_JSON_CHARS ||
      profileJson.contains('<') || profileJson.contains('>')
    ) {
      return buildCanonicalFabricJson(def)
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(profileJson.trim()) }.getOrNull() as? JsonObject
      ?: return buildCanonicalFabricJson(def)
    fun strField(vararg keys: String): String {
      for (k in keys) {
        val prim = parsed[k] as? JsonPrimitive
        if (prim != null && prim.isString) return prim.content
      }
      return ""
    }
    fun fltField(key: String, fallback: Float): Float {
      val prim = parsed[key] as? JsonPrimitive ?: return fallback
      if (prim.isString) return fallback
      val num = prim.floatOrNull ?: return fallback
      return if (num.isFinite()) num.coerceIn(0f, 1f) else fallback
    }
    val sanitized = WardrobeStudioState.sanitize(
      WardrobeStudioState(
        fabricPresetId = strField("presetId", "fabricPresetId").ifBlank { def.fabricPresetId },
        weaveMode = strField("weaveMode").ifBlank { def.weaveMode },
        primaryTintHex = strField("primaryTintHex").ifBlank { def.primaryTintHex },
        accentTintHex = strField("accentTintHex").ifBlank { def.accentTintHex },
        roughness01 = fltField("roughness01", def.roughness01),
        sheen01 = fltField("sheen01", def.sheen01),
        metallicTrim01 = fltField("metallicTrim01", def.metallicTrim01)
      )
    )
    return buildCanonicalFabricJson(sanitized)
  }

  private fun buildCanonicalFabricJson(state: WardrobeStudioState): String {
    val r = String.format(java.util.Locale.US, "%.3f", state.roughness01)
    val s = String.format(java.util.Locale.US, "%.3f", state.sheen01)
    val m = String.format(java.util.Locale.US, "%.3f", state.metallicTrim01)
    return "{\"presetId\":${quote(state.fabricPresetId)},\"weaveMode\":${quote(state.weaveMode)},\"primaryTintHex\":${quote(state.primaryTintHex)},\"accentTintHex\":${quote(state.accentTintHex)},\"roughness01\":$r,\"sheen01\":$s,\"metallicTrim01\":$m}"
  }

  fun buildSetFabricStudioProfile(profileJson: String): String {
    val safeJson = sanitizeFabricStudioProfileJson(profileJson)
    val quoted = quote(safeJson)
    return "window.CompanionBridge && window.CompanionBridge.setFabricStudioProfile($quoted);"
  }

  fun buildSetModularAccessory(slot: String, idOrUrl: String): String {
    val cleanSlot = normalizeWardrobeSlot(slot)
      ?: throw IllegalArgumentException("Unsupported wardrobe slot: $slot")
    val trimmed = idOrUrl.trim()
    val builtIn = normalizeBuiltInAccessory(trimmed)
    val safeTarget = when {
      builtIn != null -> {
        require(isBuiltInAllowedForSlot(cleanSlot, builtIn)) {
          "Accessory $builtIn does not belong to slot $cleanSlot."
        }
        builtIn
      }
      isValidCustomAccessoryUrl(trimmed) -> trimmed
      else -> throw IllegalArgumentException("Invalid modular accessory ID or URL.")
    }
    val qSlot = quote(cleanSlot)
    val qTarget = quote(safeTarget)
    return "window.CompanionBridge && window.CompanionBridge.setModularAccessory($qSlot, $qTarget);"
  }

  fun buildClearModularAccessory(slot: String): String {
    val cleanSlot = normalizeWardrobeSlot(slot)
      ?: throw IllegalArgumentException("Unsupported wardrobe slot: $slot")
    val qSlot = quote(cleanSlot)
    return "window.CompanionBridge && window.CompanionBridge.clearModularAccessory($qSlot);"
  }

  fun buildSetDeskChairCollidersEnabled(enabled: Boolean): String {
    return "window.CompanionBridge && window.CompanionBridge.setDeskChairCollidersEnabled($enabled);"
  }

  fun normalizeHoloChalkSide(raw: String?): String {
    val clean = raw?.trim()?.lowercase().orEmpty()
    return if (clean in VALID_HOLO_CHALK_SIDES) clean else "none"
  }

  private fun isUnsafeChalkDisplayChar(ch: Char): Boolean {
    val code = ch.code
    return code < 0x20 ||
      (code in 0x7F..0x9F) ||
      code == 0x00AD ||
      code == 0x061C ||
      code == 0x180E ||
      (code in 0x200B..0x200F) ||
      (code in 0x2028..0x202E) ||
      (code in 0x2060..0x206F) ||
      code == 0xFEFF
  }

  private fun sanitizeChalkSingleLine(raw: String?, maxLen: Int): String {
    if (raw.isNullOrBlank()) return ""
    val sb = StringBuilder(minOf(raw.length, maxLen))
    for (ch in raw) {
      if (sb.length >= maxLen) break
      when {
        ch == '<' -> sb.append('(')
        ch == '>' -> sb.append(')')
        ch == '\r' || ch == '\n' || ch == '\t' -> sb.append(' ')
        !isUnsafeChalkDisplayChar(ch) -> sb.append(ch)
      }
    }
    return sb.toString().replace(Regex("\\s{2,}"), " ").trim()
  }

  private fun sanitizeChalkHexColor(raw: String?, fallback: String): String {
    val s = raw?.trim().orEmpty()
    return if (HEX_COLOR_REGEX.matches(s)) s.uppercase() else fallback
  }

  fun sanitizeHoloChalkBoardJson(stateJson: String?): String {
    val trimmed = stateJson?.trim().orEmpty()
    val parsed = if (trimmed.isNotEmpty() && trimmed.length <= MAX_HOLO_CHALK_JSON_CHARS) {
      runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject
    } else {
      null
    }
    fun str(key: String, maxLen: Int, fallback: String = ""): String {
      val prim = parsed?.get(key) as? JsonPrimitive
      if (prim == null || !prim.isString) return fallback
      return sanitizeChalkSingleLine(prim.content, maxLen).ifEmpty { fallback }
    }
    fun bullets(key: String): List<String> {
      val arr = parsed?.get(key) as? JsonArray ?: return emptyList()
      val out = ArrayList<String>(3)
      for (el in arr) {
        if (out.size >= 3) break
        val prim = el as? JsonPrimitive ?: continue
        if (!prim.isString) continue
        val clean = sanitizeChalkSingleLine(prim.content, 140)
        if (clean.isNotEmpty()) out.add(clean)
      }
      return out
    }
    val topic = str("topic", 96, "Socratic Debate")
    val proSpeaker = str("proSpeaker", 24, "Miyuki")
    val conSpeaker = str("conSpeaker", 24, "Hana")
    val proBullets = bullets("proBullets")
    val conBullets = bullets("conBullets")
    val activeCitation = str("activeCitation", 96, "")
    val synthesisLine = str("synthesisLine", 140, "")
    val highlightSide = normalizeHoloChalkSide(str("highlightSide", 16, "none"))
    val hiIdxPrim = parsed?.get("highlightBulletIndex") as? JsonPrimitive
    val hiIdx = if (hiIdxPrim != null && !hiIdxPrim.isString) {
      (hiIdxPrim.floatOrNull?.takeIf { it.isFinite() }?.toInt() ?: 0).coerceIn(0, 2)
    } else {
      0
    }
    val statusBadge = str("statusBadge", 24, "SOCRATIC DEBATE")
    val proAccentHex = sanitizeChalkHexColor(str("proAccentHex", 16, "#5CD6F2"), "#5CD6F2")
    val conAccentHex = sanitizeChalkHexColor(str("conAccentHex", 16, "#34D399"), "#34D399")
    val duoPrim = parsed?.get("isDuoLayout") as? JsonPrimitive
    val isDuoLayout = duoPrim != null && !duoPrim.isString && duoPrim.content.equals("true", ignoreCase = true)

    fun jsonArr(items: List<String>): String = items.joinToString(prefix = "[", postfix = "]") { quote(it) }
    return "{\"topic\":${quote(topic)},\"proSpeaker\":${quote(proSpeaker)},\"conSpeaker\":${quote(conSpeaker)}," +
      "\"proBullets\":${jsonArr(proBullets)},\"conBullets\":${jsonArr(conBullets)}," +
      "\"activeCitation\":${quote(activeCitation)},\"synthesisLine\":${quote(synthesisLine)}," +
      "\"highlightSide\":${quote(highlightSide)},\"highlightBulletIndex\":$hiIdx," +
      "\"statusBadge\":${quote(statusBadge)},\"proAccentHex\":${quote(proAccentHex)}," +
      "\"conAccentHex\":${quote(conAccentHex)},\"isDuoLayout\":$isDuoLayout}"
  }

  fun buildSetHoloChalkBoard(stateJson: String): String {
    val safeJson = sanitizeHoloChalkBoardJson(stateJson)
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.CompanionBridge && window.CompanionBridge.setHoloChalkBoard($quoted);"
  }

  fun buildClearHoloChalkBoard(): String {
    return "window.CompanionBridge && window.CompanionBridge.clearHoloChalkBoard();"
  }

  fun buildPointAtHoloChalk(side: String, bulletIndex: Int = 0, durationSec: Float = 2.8f): String {
    val cleanSide = normalizeHoloChalkSide(side)
    val safeIdx = bulletIndex.coerceIn(0, 2)
    val safeDur = sanitizeFloat(durationSec, 0.4f, 8.0f, 2.8f)
    val qSide = quote(cleanSide)
    return "window.CompanionBridge && window.CompanionBridge.pointAtHoloChalk($qSide, $safeIdx, $safeDur);"
  }

  const val MAX_LIVE_POSE_JSON_CHARS = 16_384

  fun sanitizeLivePoseFrameJson(frameJson: String?): String {
    if (frameJson.isNullOrBlank()) return "{}"
    val trimmed = frameJson.trim()
    if (trimmed.length > MAX_LIVE_POSE_JSON_CHARS || trimmed.contains('<') || trimmed.contains('>')) {
      return "{}"
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject ?: return "{}"
    return parsed.toString()
  }

  fun buildSetLivePoseFrame(frameJson: String): String {
    val safeJson = sanitizeLivePoseFrameJson(frameJson)
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.CompanionBridge && window.CompanionBridge.setLivePoseFrame($quoted);"
  }

  fun buildClearLivePose(): String {
    return "window.CompanionBridge && window.CompanionBridge.clearLivePose();"
  }

  const val MAX_LOOKDEV_JSON_CHARS = 4_096

  fun sanitizeLookDevProfileJson(profileJson: String?): String {
    if (profileJson.isNullOrBlank()) return "{}"
    val trimmed = profileJson.trim()
    if (trimmed.length > MAX_LOOKDEV_JSON_CHARS || trimmed.contains('<') || trimmed.contains('>')) {
      return "{}"
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject ?: return "{}"
    return parsed.toString()
  }

  fun buildApplyLookDevProfile(profileJson: String): String {
    val safeJson = sanitizeLookDevProfileJson(profileJson)
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.MiyukiVisualLabBridge && window.MiyukiVisualLabBridge.applyLookDevProfile($quoted);"
  }

  fun buildResetLookDevProfile(): String {
    return "window.MiyukiVisualLabBridge && window.MiyukiVisualLabBridge.resetLookDevProfile();"
  }

  fun buildRebakeFaceSdf(forceRebake: Boolean = true): String {
    return "window.MiyukiVisualLabBridge && window.MiyukiVisualLabBridge.rebakeFaceSdf(${if (forceRebake) "true" else "false"});"
  }

  fun sanitizeLumenMirrorConfigJson(configJson: String?): String {
    if (configJson.isNullOrBlank()) return """{"tier":"Auto","enabled":true}"""
    val trimmed = configJson.trim()
    if (trimmed.length > MAX_LOOKDEV_JSON_CHARS || trimmed.contains('<') || trimmed.contains('>')) {
      return """{"tier":"Auto","enabled":true}"""
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject
      ?: return """{"tier":"Auto","enabled":true}"""
    return parsed.toString()
  }

  fun buildSetLumenMirrorConfig(configJson: String): String {
    val safeJson = sanitizeLumenMirrorConfigJson(configJson)
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.MiyukiVisualLabBridge && window.MiyukiVisualLabBridge.setLumenMirrorConfig($quoted);"
  }

  fun sanitizeMoodWeatherStateJson(stateJson: String?): String {
    if (stateJson.isNullOrBlank()) return """{"preset":"SereneClear","weather":"Clear","density":0.0,"tintR":1.0,"tintG":1.0,"tintB":1.0,"active":false}"""
    val trimmed = stateJson.trim()
    if (trimmed.length > MAX_LOOKDEV_JSON_CHARS || trimmed.contains('<') || trimmed.contains('>')) {
      return """{"preset":"SereneClear","weather":"Clear","density":0.0,"tintR":1.0,"tintG":1.0,"tintB":1.0,"active":false}"""
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject
      ?: return """{"preset":"SereneClear","weather":"Clear","density":0.0,"tintR":1.0,"tintG":1.0,"tintB":1.0,"active":false}"""
    return parsed.toString()
  }

  fun buildSetMoodWeatherState(stateJson: String): String {
    val safeJson = sanitizeMoodWeatherStateJson(stateJson)
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.MiyukiMoodWeatherBridge && window.MiyukiMoodWeatherBridge.setMoodWeatherState($quoted);"
  }

  fun sanitizeSleepSanctuaryStateJson(stateJson: String?): String {
    if (stateJson.isNullOrBlank()) return """{"active":false,"breathRateHz":0.0,"tintR":1.0,"tintG":1.0,"tintB":1.0,"warmthActive":false,"stage":"Inactive"}"""
    val trimmed = stateJson.trim()
    if (trimmed.length > 2048 || trimmed.contains('<') || trimmed.contains('>')) {
      return """{"active":false,"breathRateHz":0.0,"tintR":1.0,"tintG":1.0,"tintB":1.0,"warmthActive":false,"stage":"Inactive"}"""
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject
      ?: return """{"active":false,"breathRateHz":0.0,"tintR":1.0,"tintG":1.0,"tintB":1.0,"warmthActive":false,"stage":"Inactive"}"""
    return parsed.toString()
  }

  fun buildSetSleepSanctuaryState(stateJson: String): String {
    val safeJson = sanitizeSleepSanctuaryStateJson(stateJson)
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.MiyukiSleepSanctuaryBridge && window.MiyukiSleepSanctuaryBridge.setSleepSanctuaryState($quoted);"
  }

  fun sanitizeRealityLockStateJson(stateJson: String): String {
    val trimmed = stateJson.trim()
    if (trimmed.isEmpty() || trimmed.length > 4096 || trimmed.contains('<') || trimmed.contains('>')) {
      return """{"active":false}"""
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject
      ?: return """{"active":false}"""
    return parsed.toString()
  }

  fun buildSetRealityLockState(stateJson: String): String {
    val safeJson = sanitizeRealityLockStateJson(stateJson)
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.MiyukiRealityLockBridge && window.MiyukiRealityLockBridge.setRealityLockState($quoted);"
  }

  fun sanitizeDeskWindow3DStateJson(stateJson: String): String {
    val trimmed = stateJson.trim()
    if (trimmed.isEmpty() || trimmed.length > 2048 || trimmed.contains('<') || trimmed.contains('>')) {
      return """{"active":false,"mode":0}"""
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject
      ?: return """{"active":false,"mode":0}"""
    return parsed.toString()
  }

  fun buildSetDeskWindow3DState(stateJson: String): String {
    val safeJson = sanitizeDeskWindow3DStateJson(stateJson)
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.MiyukiDeskWindow3DBridge && window.MiyukiDeskWindow3DBridge.setDeskWindow3DState($quoted);"
  }

  fun buildClearDeskWindow3D(): String {
    return "window.MiyukiDeskWindow3DBridge && window.MiyukiDeskWindow3DBridge.clearDeskWindow3D();"
  }

  fun sanitizeArDepthSurfaceJson(surfaceJson: String): String {
    val trimmed = surfaceJson.trim()
    if (trimmed.isEmpty() || trimmed.length > 16384 || trimmed.contains('<') || trimmed.contains('>')) {
      return """{"active":false}"""
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject
      ?: return """{"active":false}"""
    return parsed.toString()
  }

  fun buildSetArDepthSurface(surfaceJson: String): String {
    val safeJson = sanitizeArDepthSurfaceJson(surfaceJson)
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.MiyukiMotionDepthBridge && window.MiyukiMotionDepthBridge.setArDepthSurface($quoted);"
  }

  fun buildClearArDepthSurface(): String =
    "window.MiyukiMotionDepthBridge && window.MiyukiMotionDepthBridge.clearArDepthSurface();"

  fun sanitizeCinemaCameraJson(cameraJson: String): String {
    val trimmed = cameraJson.trim()
    if (trimmed.isEmpty() || trimmed.length > 16384 || trimmed.contains('<') || trimmed.contains('>')) {
      return """{"beat":0}"""
    }
    val parsed = runCatching { payloadJson.parseToJsonElement(trimmed) }.getOrNull() as? JsonObject
      ?: return """{"beat":0}"""
    return parsed.toString()
  }

  fun buildEvaluateCinemaCamera(cameraJson: String): String {
    val safeJson = sanitizeCinemaCameraJson(cameraJson)
    val quoted = quote(safeJson).replace("<", "\\u003c").replace(">", "\\u003e")
    return "window.MiyukiCinemaBridge && window.MiyukiCinemaBridge.evaluateCinemaCamera($quoted);"
  }

  fun buildClearCinemaCamera(): String =
    "window.MiyukiCinemaBridge && window.MiyukiCinemaBridge.clearCinemaCamera();"

  fun buildSetCinemaExposureBias(ev: Float): String {
    val safeEv = sanitizeFloat(ev, -3.0f, 3.0f, 0.0f)
    return "window.MiyukiCinemaBridge && window.MiyukiCinemaBridge.setCinemaExposureBias($safeEv);"
  }

  fun buildCaptureCinemaFrame(maxDim: Int = 1280, quality: Float = 0.92f): String {
    val safeMax = maxDim.coerceIn(160, 2560)
    val safeQ = sanitizeFloat(quality, 0.5f, 1.0f, 0.92f)
    return "window.MiyukiCinemaBridge && window.MiyukiCinemaBridge.captureCinemaFrame($safeMax, $safeQ);"
  }
}

@Serializable
data class SnapshotCapturedPayload(
  val dataUrl: String = "",
  val width: Int = 0,
  val height: Int = 0,
  val stage: String = "Cozy Study Desk",
  val emotion: String = "neutral",
  val gesture: String = "Idle",
  val poseFrozen: Boolean = false
)

@Serializable
private data class VrmaDanceStatePayload(
  val playing: Boolean = false,
  val name: String = ""
)

@Serializable
private data class TouchZoneEventPayload(
  val zone: String = ""
)

@Serializable
private data class ArWalkStatePayload(
  val state: String = "",
  val x: Float = 0f,
  val z: Float = 0f
)

class VrmViewportController {
  private val lock = Any()
  private val mainHandler = Handler(Looper.getMainLooper())
  private val bridgeJson = Json { ignoreUnknownKeys = true }

  @Volatile var onVrmaDanceStateChangedListener: ((playing: Boolean, name: String) -> Unit)? = null
  @Volatile var onVrmaDanceErrorListener: ((errorMsg: String) -> Unit)? = null
  @Volatile var onGroupDanceClearedListener: (() -> Unit)? = null
  @Volatile var onSnapshotCapturedListener: ((SnapshotCapturedPayload) -> Unit)? = null
  @Volatile var onViewportPausedListener: (() -> Unit)? = null
  @Volatile var onArWalkStateChangedListener: ((state: String, x: Float, z: Float) -> Unit)? = null
  @Volatile var onDeskMemorySlotTappedListener: ((slotKind: String) -> Unit)? = null

  fun notifyDeskMemorySlotTapped(slotKind: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizeDeskMemorySlotKind(slotKind) ?: return
    onDeskMemorySlotTappedListener?.invoke(clean)
  }

  fun notifyGroupDanceCleared() {
    onGroupDanceClearedListener?.invoke()
  }

  fun notifyViewportPaused() {
    onViewportPausedListener?.invoke()
  }

  fun notifyArWalkStateChanged(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    val payload = runCatching { bridgeJson.decodeFromString<ArWalkStatePayload>(payloadJson) }.getOrNull() ?: return
    val state = payload.state.trim().take(32)
    val x = MiyukiBridgeScriptBuilder.sanitizeFloat(payload.x, -MiyukiBridgeScriptBuilder.AR_WALK_MAX_X, MiyukiBridgeScriptBuilder.AR_WALK_MAX_X, 0f)
    val z = MiyukiBridgeScriptBuilder.sanitizeFloat(payload.z, -MiyukiBridgeScriptBuilder.AR_WALK_MAX_Z, MiyukiBridgeScriptBuilder.AR_WALK_MAX_Z, 0f)
    onArWalkStateChangedListener?.invoke(state, x, z)
  }

  fun notifySnapshotCaptured(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_SNAPSHOT_CHARS) {
      onSnapshotCapturedListener?.invoke(SnapshotCapturedPayload())
      return
    }
    val payload = if (payloadJson.isBlank()) {
      SnapshotCapturedPayload()
    } else {
      runCatching { bridgeJson.decodeFromString<SnapshotCapturedPayload>(payloadJson) }
        .getOrDefault(SnapshotCapturedPayload())
    }
    onSnapshotCapturedListener?.invoke(payload)
  }

  fun notifyVrmaDanceStateChanged(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    val payload = if (payloadJson.isBlank()) {
      null
    } else {
      runCatching { bridgeJson.decodeFromString<VrmaDanceStatePayload>(payloadJson) }.getOrNull()
    }
    val playing = payload?.playing ?: false
    val name = payload?.name.orEmpty().take(256)
    onVrmaDanceStateChangedListener?.invoke(playing, name)
  }

  fun notifyVrmaDanceError(errorMsg: String) {
    val clean = errorMsg.take(MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS)
      .trim()
      .ifEmpty { "Unknown .vrma playback error" }
    onVrmaDanceErrorListener?.invoke(clean)
  }

  private var webViewRef: WeakReference<WebView>? = null
  internal var webView: WebView?
    get() = synchronized(lock) { webViewRef?.get() }
    set(value) = synchronized(lock) {
      webViewRef = if (value != null) WeakReference(value) else null
    }

  private var isPageLoaded: Boolean = false
  internal val pendingScripts = mutableListOf<String>()

  fun attachWebView(view: WebView) {
    synchronized(lock) {
      if (webViewRef?.get() !== view) {
        webViewRef = WeakReference(view)
        isPageLoaded = false
      }
    }
  }

  fun detachWebView() {
    synchronized(lock) {
      webViewRef?.clear()
      webViewRef = null
      isPageLoaded = false
      pendingScripts.clear()
    }
  }

  internal fun onPageReady() {
    val (wv, toRun) = synchronized(lock) {
      val currentWv = webViewRef?.get() ?: return@synchronized (null to emptyList())
      if (isPageLoaded && pendingScripts.isEmpty()) {
        return@synchronized (null to emptyList())
      }
      isPageLoaded = true
      val list = pendingScripts.toList()
      pendingScripts.clear()
      currentWv to list
    }
    if (wv != null && toRun.isNotEmpty()) {
      mainHandler.post {
        if (webView === wv) {
          toRun.forEach { script ->
            wv.evaluateJavascript(script, null)
          }
        }
      }
    }
  }

  private fun evalJs(script: String) {
    val wv = synchronized(lock) {
      val currentWv = webViewRef?.get()
      if (currentWv != null && isPageLoaded) {
        currentWv
      } else {
        pendingScripts.add(script)
        null
      }
    }
    if (wv != null) {
      val isMain = runCatching { Looper.myLooper() == Looper.getMainLooper() }.getOrDefault(false)
      if (isMain) {
        if (webView === wv) {
          wv.evaluateJavascript(script, null)
        }
      } else {
        mainHandler.post {
          if (webView === wv) {
            wv.evaluateJavascript(script, null)
          }
        }
      }
    }
  }

  private var activeBackend: MiyukiViewportBackend? = null
  private var lastPerformanceTier: String? = null

  val activeBackendKind: MiyukiViewportKind
    get() = synchronized(lock) { activeBackend?.kind ?: MiyukiViewportKind.THREE_JS_WEBVIEW }

  val isUnityCompiledIn: Boolean
    get() = UnityViewportBackendFactory.IS_UNITY_COMPILED_IN

  fun setBackend(backend: MiyukiViewportBackend?) {
    val tierToReplay = synchronized(lock) {
      val changed = activeBackend !== backend
      activeBackend = backend
      if (changed) lastPerformanceTier else null
    }
    if (tierToReplay != null) {
      if (backend != null) {
        backend.setPerformanceTier(tierToReplay)
      } else {
        evalJs(MiyukiBridgeScriptBuilder.buildSetPerformanceTier(tierToReplay))
      }
    }
  }

  private fun currentBackend(): MiyukiViewportBackend? = synchronized(lock) { activeBackend }

  fun setExpression(emotion: String) {
    currentBackend()?.let { it.setExpression(emotion); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetExpression(emotion))
  }

  fun setGesture(gesture: String, durationSec: Float = 0f) {
    currentBackend()?.let { it.setGesture(gesture, durationSec); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetGesture(gesture, durationSec))
  }

  fun setViseme(vowel: String?, weight: Float = 0.85f) {
    currentBackend()?.let { it.setViseme(vowel, weight); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetViseme(vowel, weight))
  }

  fun setSpeaking(speaking: Boolean) {
    currentBackend()?.let { it.setSpeaking(speaking); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetSpeaking(speaking))
  }

  fun setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float) {
    currentBackend()?.let { it.setBodyProportions(bust, waist, hip, thigh); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetBodyProportions(bust, waist, hip, thigh))
  }

  fun applyBodyProportions(props: BodyProportions) {
    setBodyProportions(props.bustSize, props.waistSlim, props.hipWidth, props.thighFull)
  }

  fun setCameraPreset(preset: String) {
    currentBackend()?.let { it.setCameraPreset(preset); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetCameraPreset(preset))
  }

  fun setCameraView(preset: String) {
    setCameraPreset(preset)
  }

  fun setEnvironmentPreset(preset: String) {
    currentBackend()?.let { it.setEnvironmentPreset(preset); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetEnvironmentPreset(preset))
  }

  fun setLookAtTarget(normX: Float, normY: Float, active: Boolean) {
    currentBackend()?.let { it.setLookAtTarget(normX, normY, active); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetLookAtTarget(normX, normY, active))
  }

  fun setArPassthrough(enabled: Boolean) {
    currentBackend()?.let { it.setArPassthrough(enabled); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetArPassthrough(enabled))
  }

  fun setLiveliness(preset: String) {
    currentBackend()?.let { it.setLiveliness(preset); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetLiveliness(preset))
  }

  fun setListening(listening: Boolean, intensity: Float = 0.5f) {
    currentBackend()?.let { it.setListening(listening, intensity); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetListening(listening, intensity))
  }

  fun setThinking(thinking: Boolean) {
    currentBackend()?.let { it.setThinking(thinking); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetThinking(thinking))
  }

  fun setWorkPeriod(period: String) {
    currentBackend()?.let { it.setWorkPeriod(period); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetWorkPeriod(period))
  }

  fun setWeatherPreset(preset: String) {
    currentBackend()?.let { it.setWeatherPreset(preset); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetWeatherPreset(preset))
  }

  fun setActivity(activity: String) {
    currentBackend()?.let { it.setActivity(activity); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetActivity(activity))
  }

  fun setRenderStyle(style: String) {
    currentBackend()?.let { it.setRenderStyle(style); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetRenderStyle(style))
  }

  fun setRoomStage(stage: String) {
    currentBackend()?.let { it.setRoomStage(stage); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetRoomStage(stage))
  }

  fun setRoomRealismBlend(blend01: Float) {
    currentBackend()?.let { it.setRoomRealismBlend(blend01); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetRoomRealismBlend(blend01))
  }

  fun setBodyMorph(name: String, value: Float) {
    currentBackend()?.let { it.setBodyMorph(name, value); return }
    val json = MiyukiBridgeScriptBuilder.quote(name)
    val safeVal = MiyukiBridgeScriptBuilder.sanitizeFloat(value, 0f, 1.5f, 0f)
    evalJs("window.CompanionBridge && window.CompanionBridge.setBodyMorph($json, $safeVal);")
  }

  fun resetBodyMorphs() {
    currentBackend()?.let { it.resetBodyMorphs(); return }
    evalJs("window.CompanionBridge && window.CompanionBridge.resetBodyMorphs();")
  }

  fun setOutline(enabled: Boolean) {
    currentBackend()?.let { it.setOutline(enabled); return }
    evalJs("window.CompanionBridge && window.CompanionBridge.setOutline($enabled);")
  }

  fun setTheme(theme: String) {
    currentBackend()?.let { it.setTheme(theme); return }
    val json = MiyukiBridgeScriptBuilder.quote(theme)
    evalJs("window.CompanionBridge && window.CompanionBridge.setTheme($json);")
  }

  fun loadModelUrl(url: String, displayName: String) {
    if (!MiyukiBridgeScriptBuilder.isValidModelUrl(url)) return
    currentBackend()?.let { it.loadModelUrl(url, displayName); return }
    val jsonUrl = MiyukiBridgeScriptBuilder.quote(url)
    val jsonName = MiyukiBridgeScriptBuilder.quote(displayName)
    evalJs("window.CompanionBridge && window.CompanionBridge.loadModelUrl($jsonUrl, $jsonName);")
  }

  fun loadVrmaDance(url: String, displayName: String, loop: Boolean = true) {
    if (!MiyukiBridgeScriptBuilder.isValidCustomDanceUrl(url)) return
    currentBackend()?.let { it.loadVrmaDance(url, displayName, loop); return }
    evalJs(MiyukiBridgeScriptBuilder.buildLoadVrmaDance(url, displayName, loop))
  }

  fun stopVrmaDance() {
    currentBackend()?.let { it.stopVrmaDance(); return }
    evalJs(MiyukiBridgeScriptBuilder.buildStopVrmaDance())
  }

  fun setVrmaDanceSpeed(speed: Float) {
    currentBackend()?.let { it.setVrmaDanceSpeed(speed); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetVrmaDanceSpeed(speed))
  }

  fun setGroupDanceSquad(squadJson: String) {
    currentBackend()?.let { it.setGroupDanceSquad(squadJson); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetGroupDanceSquad(squadJson))
  }

  fun setGroupFormation(formation: String) {
    currentBackend()?.let { it.setGroupFormation(formation); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetGroupFormation(formation))
  }

  fun setGroupSyncPattern(pattern: String, canonBeatLag: Float = 0.5f) {
    currentBackend()?.let { it.setGroupSyncPattern(pattern, canonBeatLag); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetGroupSyncPattern(pattern, canonBeatLag))
  }

  fun stopGroupDance() {
    currentBackend()?.let { it.stopGroupDance(); return }
    evalJs(MiyukiBridgeScriptBuilder.buildStopGroupDance())
  }

  fun setDanceMirror(enabled: Boolean) {
    currentBackend()?.let { it.setDanceMirror(enabled); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetDanceMirror(enabled))
  }

  fun setSoloPracticeDance(active: Boolean) {
    currentBackend()?.let { it.setSoloPracticeDance(active); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetSoloPracticeDance(active))
  }

  fun setPoseFrozen(frozen: Boolean) {
    currentBackend()?.let { it.setPoseFrozen(frozen); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetPoseFrozen(frozen))
  }

  private fun evalTransientJsIfReady(script: String) {
    val wv = synchronized(lock) {
      val currentWv = webViewRef?.get()
      if (currentWv != null && isPageLoaded) currentWv else null
    } ?: return
    val isMain = runCatching { Looper.myLooper() == Looper.getMainLooper() }.getOrDefault(false)
    if (isMain) {
      if (webView === wv) {
        wv.evaluateJavascript(script, null)
      }
    } else {
      mainHandler.post {
        if (webView === wv) {
          wv.evaluateJavascript(script, null)
        }
      }
    }
  }

  fun captureSnapshot(maxDim: Int = 720, quality: Float = 0.86f) {
    currentBackend()?.let { it.captureSnapshot(maxDim, quality); return }
    evalJs(MiyukiBridgeScriptBuilder.buildCaptureSnapshot(maxDim, quality))
  }

  fun loadGaussianSplat(url: String) {
    if (!MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(url)) return
    currentBackend()?.let { it.loadGaussianSplat(url); return }
    evalJs(MiyukiBridgeScriptBuilder.buildLoadGaussianSplat(url))
  }

  fun clearGaussianSplat() {
    currentBackend()?.let { it.clearGaussianSplat(); return }
    evalJs(MiyukiBridgeScriptBuilder.buildClearGaussianSplat())
  }

  fun setArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float) {
    currentBackend()?.let { it.setArLightEstimate(luxNormalized, r, g, b); return }
    // Drop high-frequency sensor updates while page is not loaded so pendingScripts never floods
    evalTransientJsIfReady(MiyukiBridgeScriptBuilder.buildSetArLightEstimate(luxNormalized, r, g, b))
  }

  fun setPerformanceTier(tier: String) {
    val normalized = MiyukiBridgeScriptBuilder.normalizePerformanceTier(tier)
    synchronized(lock) {
      lastPerformanceTier = normalized
    }
    currentBackend()?.let { it.setPerformanceTier(normalized); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetPerformanceTier(normalized))
  }

  fun triggerTouchZone(zone: String) {
    currentBackend()?.let { it.triggerTouchZone(zone); return }
    evalJs(MiyukiBridgeScriptBuilder.buildTriggerTouchZone(zone))
  }

  fun setActiveToy(toyKind: String) {
    currentBackend()?.let { it.setActiveToy(toyKind); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetActiveToy(toyKind))
  }

  fun updateToyPointer(ndcX: Float, ndcY: Float) {
    currentBackend()?.let { it.updateToyPointer(ndcX, ndcY); return }
    evalTransientJsIfReady(MiyukiBridgeScriptBuilder.buildUpdateToyPointer(ndcX, ndcY))
  }

  fun handProp(propKind: String) {
    currentBackend()?.let { it.handProp(propKind); return }
    evalJs(MiyukiBridgeScriptBuilder.buildHandProp(propKind))
  }

  fun walkToArPoint(worldX: Float, worldZ: Float) {
    currentBackend()?.let { it.walkToArPoint(worldX, worldZ); return }
    evalJs(MiyukiBridgeScriptBuilder.buildWalkToArPoint(worldX, worldZ))
  }

  fun cancelArWalk() {
    currentBackend()?.let { it.cancelArWalk(); return }
    evalJs(MiyukiBridgeScriptBuilder.buildCancelArWalk())
  }

  fun setDeviceTilt(tiltX: Float, tiltY: Float) {
    currentBackend()?.let { it.setDeviceTilt(tiltX, tiltY); return }
    // Drop high-frequency tilt samples while page is not loaded so pendingScripts never floods
    evalTransientJsIfReady(MiyukiBridgeScriptBuilder.buildSetDeviceTilt(tiltX, tiltY))
  }

  fun triggerPhoneShake(intensity: Float = 0.7f) {
    currentBackend()?.let { it.triggerPhoneShake(intensity); return }
    evalJs(MiyukiBridgeScriptBuilder.buildTriggerPhoneShake(intensity))
  }

  fun setDeskWallArtDataUrl(dataUrl: String) {
    val clean = dataUrl.trim()
    if (!MiyukiBridgeScriptBuilder.isValidWallArtDataUrl(clean)) return
    currentBackend()?.let { it.setDeskWallArtDataUrl(clean); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetDeskWallArtDataUrl(clean))
  }

  fun setDeskKeepsakeVisual(slotId: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizeKeepsakeSlot(slotId)
    currentBackend()?.let { it.setDeskKeepsakeVisual(clean); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetDeskKeepsakeVisual(clean))
  }

  fun setDeskTeacupStyle(styleId: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizeTeacupStyle(styleId)
    currentBackend()?.let { it.setDeskTeacupStyle(clean); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetDeskTeacupStyle(clean))
  }

  fun setSpeechArticulationFrame(frameJson: String) {
    currentBackend()?.let { it.setSpeechArticulationFrame(frameJson); return }
    // Check readiness BEFORE sanitizing/building JS so unready 20-30Hz frames incur zero JSON parse work
    val ready = synchronized(lock) { webViewRef?.get() != null && isPageLoaded }
    if (!ready) return
    evalTransientJsIfReady(MiyukiBridgeScriptBuilder.buildSetSpeechArticulationFrame(frameJson))
  }

  fun setFabricStudioProfile(profileJson: String) {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeFabricStudioProfileJson(profileJson)
    currentBackend()?.let { it.setFabricStudioProfile(safeJson); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetFabricStudioProfile(safeJson))
  }

  fun setModularAccessory(slot: String, idOrUrl: String) {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeWardrobeSlot(slot) ?: return
    val trimmed = idOrUrl.trim()
    val builtIn = MiyukiBridgeScriptBuilder.normalizeBuiltInAccessory(trimmed)
    val safeTarget = when {
      builtIn != null -> {
        if (!MiyukiBridgeScriptBuilder.isBuiltInAllowedForSlot(cleanSlot, builtIn)) return
        builtIn
      }
      MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl(trimmed) -> trimmed
      else -> return
    }
    currentBackend()?.let { it.setModularAccessory(cleanSlot, safeTarget); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetModularAccessory(cleanSlot, safeTarget))
  }

  fun clearModularAccessory(slot: String) {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeWardrobeSlot(slot) ?: return
    currentBackend()?.let { it.clearModularAccessory(cleanSlot); return }
    evalJs(MiyukiBridgeScriptBuilder.buildClearModularAccessory(cleanSlot))
  }

  fun setDeskChairCollidersEnabled(enabled: Boolean) {
    currentBackend()?.let { it.setDeskChairCollidersEnabled(enabled); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetDeskChairCollidersEnabled(enabled))
  }

  fun setHoloChalkBoard(stateJson: String) {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeHoloChalkBoardJson(stateJson)
    currentBackend()?.let { it.setHoloChalkBoard(safeJson); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetHoloChalkBoard(safeJson))
  }

  fun clearHoloChalkBoard() {
    currentBackend()?.let { it.clearHoloChalkBoard(); return }
    evalJs(MiyukiBridgeScriptBuilder.buildClearHoloChalkBoard())
  }

  fun pointAtHoloChalk(side: String, bulletIndex: Int = 0, durationSec: Float = 2.8f) {
    val cleanSide = MiyukiBridgeScriptBuilder.normalizeHoloChalkSide(side)
    val safeIdx = bulletIndex.coerceIn(0, 2)
    val safeDur = MiyukiBridgeScriptBuilder.sanitizeFloat(durationSec, 0.4f, 8.0f, 2.8f)
    currentBackend()?.let { it.pointAtHoloChalk(cleanSide, safeIdx, safeDur); return }
    evalJs(MiyukiBridgeScriptBuilder.buildPointAtHoloChalk(cleanSide, safeIdx, safeDur))
  }

  fun setLivePoseFrame(frameJson: String) {
    currentBackend()?.let { it.setLivePoseFrame(frameJson); return }
    // Check readiness BEFORE sanitizing/building JS so unready 20-30Hz live frames incur zero JSON parse work
    val ready = synchronized(lock) { webViewRef?.get() != null && isPageLoaded }
    if (!ready) return
    evalTransientJsIfReady(MiyukiBridgeScriptBuilder.buildSetLivePoseFrame(frameJson))
  }

  fun clearLivePose() {
    currentBackend()?.let { it.clearLivePose(); return }
    evalJs(MiyukiBridgeScriptBuilder.buildClearLivePose())
  }

  fun applyLookDevProfileJson(profileJson: String) {
    currentBackend()?.let { it.applyLookDevProfileJson(profileJson); return }
    evalJs(MiyukiBridgeScriptBuilder.buildApplyLookDevProfile(profileJson))
  }

  fun resetLookDevProfile() {
    currentBackend()?.let { it.resetLookDevProfile(); return }
    evalJs(MiyukiBridgeScriptBuilder.buildResetLookDevProfile())
  }

  fun rebakeFaceSdf(forceRebake: Boolean = true) {
    currentBackend()?.let { it.rebakeFaceSdf(forceRebake); return }
    evalJs(MiyukiBridgeScriptBuilder.buildRebakeFaceSdf(forceRebake))
  }

  fun setLumenMirrorConfigJson(configJson: String) {
    currentBackend()?.let { it.setLumenMirrorConfigJson(configJson); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetLumenMirrorConfig(configJson))
  }

  fun setMoodWeatherStateJson(stateJson: String) {
    currentBackend()?.let { it.setMoodWeatherStateJson(stateJson); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetMoodWeatherState(stateJson))
  }

  fun setSleepSanctuaryStateJson(stateJson: String) {
    currentBackend()?.let { it.setSleepSanctuaryStateJson(stateJson); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetSleepSanctuaryState(stateJson))
  }

  fun setRealityLockStateJson(stateJson: String) {
    currentBackend()?.let { it.setRealityLockStateJson(stateJson); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetRealityLockState(stateJson))
  }

  fun setDeskWindow3DStateJson(stateJson: String) {
    currentBackend()?.let { it.setDeskWindow3DStateJson(stateJson); return }
    val ready = synchronized(lock) { webViewRef?.get() != null && isPageLoaded }
    if (!ready) return
    evalTransientJsIfReady(MiyukiBridgeScriptBuilder.buildSetDeskWindow3DState(stateJson))
  }

  fun clearDeskWindow3D() {
    currentBackend()?.let { it.clearDeskWindow3D(); return }
    evalJs(MiyukiBridgeScriptBuilder.buildClearDeskWindow3D())
  }

  fun setArDepthSurfaceJson(surfaceJson: String) {
    currentBackend()?.let { it.setArDepthSurfaceJson(surfaceJson); return }
    val ready = synchronized(lock) { webViewRef?.get() != null && isPageLoaded }
    if (!ready) return
    evalTransientJsIfReady(MiyukiBridgeScriptBuilder.buildSetArDepthSurface(surfaceJson))
  }

  fun clearArDepthSurface() {
    currentBackend()?.let { it.clearArDepthSurface(); return }
    evalJs(MiyukiBridgeScriptBuilder.buildClearArDepthSurface())
  }

  fun evaluateCinemaCameraJson(cameraJson: String) {
    currentBackend()?.let { it.evaluateCinemaCameraJson(cameraJson); return }
    val ready = synchronized(lock) { webViewRef?.get() != null && isPageLoaded }
    if (!ready) return
    evalTransientJsIfReady(MiyukiBridgeScriptBuilder.buildEvaluateCinemaCamera(cameraJson))
  }

  fun clearCinemaCamera() {
    currentBackend()?.let { it.clearCinemaCamera(); return }
    evalJs(MiyukiBridgeScriptBuilder.buildClearCinemaCamera())
  }

  fun setCinemaExposureBias(ev: Float) {
    currentBackend()?.let { it.setCinemaExposureBias(ev); return }
    evalJs(MiyukiBridgeScriptBuilder.buildSetCinemaExposureBias(ev))
  }

  fun captureCinemaFrame(maxDim: Int = 1280, quality: Float = 0.92f) {
    currentBackend()?.let { it.captureCinemaFrame(maxDim, quality); return }
    evalJs(MiyukiBridgeScriptBuilder.buildCaptureCinemaFrame(maxDim, quality))
  }
}

internal class MiyukiAndroidBridge(
  private val mainHandler: Handler,
  private val json: Json,
  private val controller: VrmViewportController,
  private val onModelLoaded: (ModelStats) -> Unit,
  private val onModelError: (String) -> Unit,
  private val onAvatarTouched: (String) -> Unit,
  private val onVrmaDanceStateChanged: (String) -> Unit = {},
  private val onVrmaDanceError: (String) -> Unit = {},
  private val onSnapshotCaptured: (String) -> Unit = {},
  private val onDeskMemorySlotTapped: (String) -> Unit = {}
) {
  @JavascriptInterface
  @JvmOverloads
  fun onBridgeReady(@Suppress("UNUSED_PARAMETER") payload: String = "") {
    if (payload.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post { controller.onPageReady() }
  }

  @JavascriptInterface
  fun onModelLoaded(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    runCatching {
      val stats = json.decodeFromString<ModelStats>(payloadJson)
      mainHandler.post { onModelLoaded(stats) }
    }
  }

  @JavascriptInterface
  fun onModelError(errorMsg: String) {
    val bounded = errorMsg.take(MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS)
    mainHandler.post { onModelError(bounded) }
  }

  @JavascriptInterface
  fun onAvatarTouched(zone: String) {
    if (zone.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post { onAvatarTouched(zone) }
  }

  @JavascriptInterface
  fun touchZone(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    val cleanZone = MiyukiBridgeScriptBuilder.extractTouchZoneFromPayload(payloadJson)
    mainHandler.post { onAvatarTouched(cleanZone) }
  }

  @JavascriptInterface
  @JvmOverloads
  fun onArWalkStateChanged(payloadJson: String = "") {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post { controller.notifyArWalkStateChanged(payloadJson) }
  }

  @JavascriptInterface
  @JvmOverloads
  fun onVrmaDanceStateChanged(payloadJson: String = "") {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post {
      controller.notifyVrmaDanceStateChanged(payloadJson)
      onVrmaDanceStateChanged(payloadJson)
    }
  }

  @JavascriptInterface
  @JvmOverloads
  fun onVrmaDanceError(errorMsg: String = "") {
    val bounded = errorMsg.take(MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS)
    mainHandler.post {
      controller.notifyVrmaDanceError(bounded)
      onVrmaDanceError(bounded)
    }
  }

  @JavascriptInterface
  @JvmOverloads
  fun onSnapshotCaptured(payloadJson: String = "") {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_SNAPSHOT_CHARS) {
      mainHandler.post {
        controller.notifySnapshotCaptured("")
      }
      return
    }
    mainHandler.post {
      controller.notifySnapshotCaptured(payloadJson)
      onSnapshotCaptured(payloadJson)
    }
  }

  @JavascriptInterface
  @JvmOverloads
  fun onDeskMemorySlotTapped(slotKind: String = "") {
    if (slotKind.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    val clean = MiyukiBridgeScriptBuilder.normalizeDeskMemorySlotKind(slotKind) ?: return
    mainHandler.post {
      controller.notifyDeskMemorySlotTapped(clean)
      onDeskMemorySlotTapped(clean)
    }
  }
}

@SuppressLint("SetJavaScriptEnabled")
@Composable
fun VrmWebViewViewport(
  controller: VrmViewportController,
  onModelLoaded: (ModelStats) -> Unit,
  onModelError: (String) -> Unit,
  onAvatarTouched: (String) -> Unit,
  modifier: Modifier = Modifier,
  isTransparent: Boolean = false,
  onVrmaDanceStateChanged: (String) -> Unit = {},
  onVrmaDanceError: (String) -> Unit = {},
  onSnapshotCaptured: (String) -> Unit = {},
  onDeskMemorySlotTapped: (String) -> Unit = {}
) {
  val json = remember { Json { ignoreUnknownKeys = true } }
  val mainHandler = remember { Handler(Looper.getMainLooper()) }
  var webViewRebuildKey by remember { mutableIntStateOf(0) }

  val currentOnModelLoaded by rememberUpdatedState(onModelLoaded)
  val currentOnModelError by rememberUpdatedState(onModelError)
  val currentOnAvatarTouched by rememberUpdatedState(onAvatarTouched)
  val currentOnVrmaDanceStateChanged by rememberUpdatedState(onVrmaDanceStateChanged)
  val currentOnVrmaDanceError by rememberUpdatedState(onVrmaDanceError)
  val currentOnSnapshotCaptured by rememberUpdatedState(onSnapshotCaptured)
  val currentOnDeskMemorySlotTapped by rememberUpdatedState(onDeskMemorySlotTapped)

  val lifecycleOwner = LocalLifecycleOwner.current
  DisposableEffect(lifecycleOwner, controller) {
    val observer = LifecycleEventObserver { _, event ->
      when (event) {
        Lifecycle.Event.ON_RESUME -> controller.webView?.onResume()
        Lifecycle.Event.ON_PAUSE -> {
          controller.stopGroupDance()
          controller.notifyGroupDanceCleared()
          controller.setSoloPracticeDance(false)
          controller.notifyViewportPaused()
          controller.webView?.onPause()
        }
        else -> Unit
      }
    }
    lifecycleOwner.lifecycle.addObserver(observer)
    onDispose {
      lifecycleOwner.lifecycle.removeObserver(observer)
    }
  }

  key(webViewRebuildKey) {
    AndroidView(
      modifier = modifier,
      factory = { context ->
        val customModelsDir = File(context.filesDir, "custom_models").apply { mkdirs() }
        val customDancesDir = File(context.filesDir, "custom_dances").apply { mkdirs() }
        val customSplatsDir = File(context.filesDir, "custom_splats").apply { mkdirs() }
        val customAccessoriesDir = File(context.filesDir, "custom_accessories").apply { mkdirs() }
        val assetLoader = WebViewAssetLoader.Builder()
          .addPathHandler("/assets/", WebViewAssetLoader.AssetsPathHandler(context))
          .addPathHandler(
            "/custom-models/",
            WebViewAssetLoader.InternalStoragePathHandler(context, customModelsDir)
          )
          .addPathHandler(
            "/custom-dances/",
            WebViewAssetLoader.InternalStoragePathHandler(context, customDancesDir)
          )
          .addPathHandler(
            "/custom-splats/",
            WebViewAssetLoader.InternalStoragePathHandler(context, customSplatsDir)
          )
          .addPathHandler(
            "/custom-accessories/",
            WebViewAssetLoader.InternalStoragePathHandler(context, customAccessoriesDir)
          )
          .build()

        WebView(context).apply {
          layoutParams = ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.MATCH_PARENT
          )
          setBackgroundColor(if (isTransparent) android.graphics.Color.TRANSPARENT else "#0D1322".toColorInt())

          settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = false
            allowFileAccess = false
            allowContentAccess = false
            mediaPlaybackRequiresUserGesture = false
            cacheMode = WebSettings.LOAD_NO_CACHE
          }

          addJavascriptInterface(
            MiyukiAndroidBridge(
              mainHandler = mainHandler,
              json = json,
              controller = controller,
              onModelLoaded = { currentOnModelLoaded(it) },
              onModelError = { currentOnModelError(it) },
              onAvatarTouched = { currentOnAvatarTouched(it) },
              onVrmaDanceStateChanged = { currentOnVrmaDanceStateChanged(it) },
              onVrmaDanceError = { currentOnVrmaDanceError(it) },
              onSnapshotCaptured = { currentOnSnapshotCaptured(it) },
              onDeskMemorySlotTapped = { currentOnDeskMemorySlotTapped(it) }
            ),
            "AndroidBridge"
          )

          webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(
              view: WebView,
              request: WebResourceRequest
            ): Boolean {
              return !MiyukiWebViewOriginGuard.isAllowedNavigationUrl(request.url?.toString())
            }

            override fun shouldInterceptRequest(
              view: WebView,
              request: WebResourceRequest
            ): WebResourceResponse {
              if (!MiyukiWebViewOriginGuard.isAllowedRequestUri(request.url)) {
                return WebResourceResponse(
                  "text/plain",
                  "utf-8",
                  403,
                  "Forbidden",
                  mapOf("Cache-Control" to "no-store"),
                  ByteArrayInputStream(ByteArray(0))
                )
              }
              val response = assetLoader.shouldInterceptRequest(request.url)
                ?: return WebResourceResponse(
                  "text/plain",
                  "utf-8",
                  404,
                  "Not Found",
                  mapOf("Cache-Control" to "no-store"),
                  ByteArrayInputStream(ByteArray(0))
                )
              val reqPath = request.url?.path?.lowercase().orEmpty()
              val fixedMime = when {
                reqPath.endsWith(".wasm") -> "application/wasm"
                reqPath.endsWith(".ktx2") -> "image/ktx2"
                reqPath.endsWith(".hdr") -> "application/octet-stream"
                reqPath.endsWith(".glb") || reqPath.endsWith(".vrm") -> "model/gltf-binary"
                else -> null
              }
              return if (fixedMime != null) {
                WebResourceResponse(
                  fixedMime,
                  null,
                  200,
                  "OK",
                  mapOf(
                    "X-Content-Type-Options" to "nosniff",
                    "Cache-Control" to "no-store"
                  ),
                  response.data
                )
              } else {
                response
              }
            }

            override fun onPageFinished(view: WebView?, url: String?) {
              super.onPageFinished(view, url)
              if (view != null &&
                view == controller.webView &&
                url?.startsWith("https://appassets.androidplatform.net/assets/viewer/index.html") == true
              ) {
                controller.onPageReady()
              }
            }

            override fun onRenderProcessGone(
              view: WebView,
              detail: RenderProcessGoneDetail
            ): Boolean {
              controller.detachWebView()
              controller.notifyGroupDanceCleared()
              runCatching { view.destroy() }
              webViewRebuildKey++
              currentOnModelError("3D renderer recovered after memory pressure")
              return true
            }
          }

          controller.attachWebView(this)
          loadUrl("https://appassets.androidplatform.net/assets/viewer/index.html")
        }
      },
      update = { webView ->
        controller.attachWebView(webView)
        webView.setBackgroundColor(if (isTransparent) android.graphics.Color.TRANSPARENT else "#0D1322".toColorInt())
      },
      onRelease = { webView ->
        runCatching {
          webView.removeJavascriptInterface("AndroidBridge")
          webView.loadUrl("about:blank")
          webView.stopLoading()
          webView.destroy()
        }
        controller.detachWebView()
      }
    )
  }
}

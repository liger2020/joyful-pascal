package com.joyfulpascal.companion

import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Milestone 3 (Track 1) Unit Test Suite:
 * Validates:
 * 1. Full 9-method bridge contract symmetry across Kotlin, Three.js JS, and Unity C#.
 * 2. Strict parameter clamping and float sanitization (NaN, Infinity, negative, overflow).
 * 3. Script injection (CWE-94 / CWE-79) immunity via JSONObject.quote() and enum whitelisting.
 * 4. Three.js viewport lighting & post-processing parity in index.html (Neutral toneMapping, MToon rim fresnel, CSS vignette, 5 environment presets).
 * 5. Unity URP setup and C# bridge contract in unity-miyuki-studio (MiyukiUnityBridge.cs & MiyukiUrpSetup.cs).
 */
class MiyukiBridgeContractAndSanitizationTest {

  private val indexHtmlFile = File("src/main/assets/viewer/index.html").let {
    if (it.exists()) it else File("app/src/main/assets/viewer/index.html")
  }
  private val unityCoreBridgeBaseFile =
    File("../../packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiUnityBridgeBase.cs").let {
      if (it.exists()) it else File("../packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiUnityBridgeBase.cs")
    }
  private val unityBridgeFile = File("../../unity-miyuki-studio/Assets/Scripts/MiyukiUnityBridge.cs").let {
    if (it.exists()) it else File("../unity-miyuki-studio/Assets/Scripts/MiyukiUnityBridge.cs")
  }
  private val unityDesktopBridgeFile = File("../../unity-miyuki-desktop/Assets/Scripts/Avatar/MiyukiUnityBridge.cs").let {
    if (it.exists()) it else File("../unity-miyuki-desktop/Assets/Scripts/Avatar/MiyukiUnityBridge.cs")
  }
  private val unityUrpFile = File("../../unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs").let {
    if (it.exists()) it else File("../unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs")
  }

  // =========================================================================
  // 1. KOTLIN BRIDGE SCRIPT BUILDER & CONTRACT TESTS (Nominal Cases)
  // =========================================================================

  @Test
  fun testSetExpression_nominalCases() {
    val emotions = listOf("neutral", "happy", "angry", "sad", "relaxed", "surprised")
    for (em in emotions) {
      val script = MiyukiBridgeScriptBuilder.buildSetExpression(em)
      assertTrue("Must contain setExpression(\"$em\")", script.contains("""setExpression("$em")"""))
    }
  }

  @Test
  fun testSetGesture_nominalCases() {
    val gestures = listOf("Idle", "Wave", "Peace", "Nod", "Think", "Bow", "Headpat_React")
    for (g in gestures) {
      val script = MiyukiBridgeScriptBuilder.buildSetGesture(g, 2.5f)
      assertTrue("Must contain setGesture(\"$g\", 2.5)", script.contains("""setGesture("$g", 2.5)"""))
    }
  }

  @Test
  fun testSetViseme_nominalCases() {
    val visemes = listOf("aa", "ih", "ou", "ee", "oh")
    for (v in visemes) {
      val script = MiyukiBridgeScriptBuilder.buildSetViseme(v, 0.85f)
      assertTrue("Must contain setViseme(\"$v\", 0.85)", script.contains("""setViseme("$v", 0.85)"""))
    }
    val nullScript = MiyukiBridgeScriptBuilder.buildSetViseme(null, 0.85f)
    assertEquals("window.CompanionBridge && window.CompanionBridge.setViseme(null, 0);", nullScript)
  }

  @Test
  fun testSetSpeaking_nominalCases() {
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setSpeaking(true);",
      MiyukiBridgeScriptBuilder.buildSetSpeaking(true)
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setSpeaking(false);",
      MiyukiBridgeScriptBuilder.buildSetSpeaking(false)
    )
  }

  @Test
  fun testSetBodyProportions_nominalCases() {
    val script = MiyukiBridgeScriptBuilder.buildSetBodyProportions(1.1f, 0.75f, 1.2f, 0.95f)
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setBodyProportions(1.1, 0.75, 1.2, 0.95);",
      script
    )
  }

  @Test
  fun testSetCameraPreset_nominalCases() {
    val presets = listOf("face", "upper", "full")
    for (p in presets) {
      val script = MiyukiBridgeScriptBuilder.buildSetCameraPreset(p)
      assertEquals("window.CompanionBridge && window.CompanionBridge.setCameraPreset(\"$p\");", script)
    }
  }

  @Test
  fun testSetEnvironmentPreset_nominalCases() {
    val presets = listOf("Studio Dark", "Daylight Sun", "Sunset Warmth", "Midnight Neon", "AR Desk Mode")
    for (p in presets) {
      val script = MiyukiBridgeScriptBuilder.buildSetEnvironmentPreset(p)
      assertEquals("window.CompanionBridge && window.CompanionBridge.setEnvironmentPreset(\"$p\");", script)
    }
  }

  @Test
  fun testSetLookAtTarget_nominalCases() {
    val script = MiyukiBridgeScriptBuilder.buildSetLookAtTarget(0.45f, -0.25f, true)
    assertEquals("window.CompanionBridge && window.CompanionBridge.setLookAtTarget(0.45, -0.25, true);", script)
  }

  @Test
  fun testSetArPassthrough_nominalCases() {
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setArPassthrough(true);",
      MiyukiBridgeScriptBuilder.buildSetArPassthrough(true)
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setArPassthrough(false);",
      MiyukiBridgeScriptBuilder.buildSetArPassthrough(false)
    )
  }

  @Test
  fun testSetLivelinessListeningThinking_nominalAndSanitizedCases() {
    for (preset in listOf("calm", "natural", "expressive")) {
      assertEquals(
        "window.CompanionBridge && window.CompanionBridge.setLiveliness(\"$preset\");",
        MiyukiBridgeScriptBuilder.buildSetLiveliness(preset)
      )
    }
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setLiveliness(\"expressive\");",
      MiyukiBridgeScriptBuilder.buildSetLiveliness(" EXPRESSIVE ")
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setLiveliness(\"natural\");",
      MiyukiBridgeScriptBuilder.buildSetLiveliness(""""); alert(1); //""")
    )

    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setListening(true, 0.75);",
      MiyukiBridgeScriptBuilder.buildSetListening(true, 0.75f)
    )
    val listeningNan = MiyukiBridgeScriptBuilder.buildSetListening(true, Float.NaN)
    assertFalse("Listening intensity must not contain NaN", listeningNan.contains("NaN"))
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setListening(true, 0.5);",
      listeningNan
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setListening(false, 0.0);",
      MiyukiBridgeScriptBuilder.buildSetListening(false, -2.0f)
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setListening(true, 0.5);",
      MiyukiBridgeScriptBuilder.buildSetListening(true, Float.POSITIVE_INFINITY)
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setListening(true, 1.0);",
      MiyukiBridgeScriptBuilder.buildSetListening(true, 2.0f)
    )

    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setThinking(true);",
      MiyukiBridgeScriptBuilder.buildSetThinking(true)
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setThinking(false);",
      MiyukiBridgeScriptBuilder.buildSetThinking(false)
    )
  }

  @Test
  fun testSetWorkPeriodWeatherPresetAndActivity_nominalAliasesAndSanitizedCases() {
    for (period in listOf("Auto", "Morning", "Noon", "Sunset", "Night")) {
      assertEquals(
        "window.CompanionBridge && window.CompanionBridge.setWorkPeriod(\"$period\");",
        MiyukiBridgeScriptBuilder.buildSetWorkPeriod(period)
      )
    }
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setWorkPeriod(\"Sunset\");",
      MiyukiBridgeScriptBuilder.buildSetWorkPeriod("  sunset ")
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setWorkPeriod(\"Auto\");",
      MiyukiBridgeScriptBuilder.buildSetWorkPeriod("""Night"); alert(1); //""")
    )

    val weatherAliases = mapOf(
      "Clear" to "Clear",
      "LightRain" to "LightRain",
      "Light Rain" to "LightRain",
      "light-rain" to "LightRain",
      "light_rain" to "LightRain",
      "Snowflakes" to "Snowflakes",
      "Cherry Blossoms" to "CherryBlossoms",
      "Shooting Stars" to "ShootingStars",
      "Fireworks" to "Fireworks"
    )
    for ((input, expected) in weatherAliases) {
      assertEquals(
        "window.CompanionBridge && window.CompanionBridge.setWeatherPreset(\"$expected\");",
        MiyukiBridgeScriptBuilder.buildSetWeatherPreset(input)
      )
    }
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setWeatherPreset(\"Clear\");",
      MiyukiBridgeScriptBuilder.buildSetWeatherPreset("""Fireworks'); evil(); //""")
    )

    val activityAliases = mapOf(
      "SeatedIdle" to "SeatedIdle",
      "seated_idle" to "SeatedIdle",
      "WorkingFocus" to "WorkingFocus",
      "working-focus" to "WorkingFocus",
      "SippingTea" to "SippingTea",
      "BreakStretch" to "BreakStretch",
      "GreetingWave" to "GreetingWave",
      "ChatListening" to "ChatListening",
      "AsmrHeadRest" to "AsmrHeadRest",
      "asmr head rest" to "AsmrHeadRest"
    )
    for ((input, expected) in activityAliases) {
      assertEquals(
        "window.CompanionBridge && window.CompanionBridge.setActivity(\"$expected\");",
        MiyukiBridgeScriptBuilder.buildSetActivity(input)
      )
    }
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setActivity(\"SeatedIdle\");",
      MiyukiBridgeScriptBuilder.buildSetActivity("""<script>alert(1)</script>""")
    )

    val perfAliases = mapOf(
      "nominal" to "nominal",
      "moderate" to "moderate",
      "moderate_30" to "moderate_30",
      "moderate-30" to "moderate_30",
      "moderate_streaming" to "moderate_30",
      "severe" to "severe",
      "CRITICAL" to "severe"
    )
    for ((input, expected) in perfAliases) {
      assertEquals(
        "window.CompanionBridge && window.CompanionBridge.setPerformanceTier(\"$expected\");",
        MiyukiBridgeScriptBuilder.buildSetPerformanceTier(input)
      )
    }
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setPerformanceTier(\"nominal\");",
      MiyukiBridgeScriptBuilder.buildSetPerformanceTier("""severe"); alert(1); //""")
    )
  }

  // =========================================================================
  // 2. INPUT SANITIZATION & ADVERSARIAL INJECTION TESTS (CWE-94 / CWE-79)
  // =========================================================================

  @Test
  fun testSetExpression_adversarialInjections_fallbackToNeutral() {
    val maliciousInputs = listOf(
      """"; alert('PWNED'); //""",
      """neutral"); document.location='http://evil.com'; //""",
      """<script>alert(1)</script>""",
      """`+alert(1)+`""",
      """invalid_expression""",
      ""
    )
    for (bad in maliciousInputs) {
      val script = MiyukiBridgeScriptBuilder.buildSetExpression(bad)
      assertEquals(
        "Invalid emotion must fall back to neutral and be quoted",
        "window.CompanionBridge && window.CompanionBridge.setExpression(\"neutral\");",
        script
      )
    }
  }

  @Test
  fun testSetGesture_adversarialInjections_fallbackToIdle() {
    val maliciousInputs = listOf(
      """'; window.AndroidBridge.onAvatarTouched('hacked'); //""",
      """Wave"); eval('evil'); //""",
      """<img src=x onerror=alert(1)>""",
      """unknown_gesture"""
    )
    for (bad in maliciousInputs) {
      val script = MiyukiBridgeScriptBuilder.buildSetGesture(bad, 5f)
      assertTrue("Malicious gesture must fall back to Idle", script.contains("""setGesture("Idle", 5.0)"""))
    }
  }

  @Test
  fun testSetGesture_caseInsensitiveMatching() {
    val variants = mapOf(
      "idle" to "Idle",
      "WAVE" to "Wave",
      "peace" to "Peace",
      "nod" to "Nod",
      "THINK" to "Think",
      "bow" to "Bow",
      "headpat_react" to "Headpat_React",
      "HEADPAT_REACT" to "Headpat_React"
    )
    for ((input, expected) in variants) {
      val script = MiyukiBridgeScriptBuilder.buildSetGesture(input, 1f)
      assertTrue("Variant $input must match $expected", script.contains("""setGesture("$expected", 1.0)"""))
    }
  }

  @Test
  fun testSetViseme_adversarialInjections_fallbackToNull() {
    val maliciousInputs = listOf(
      """aa"); alert(1); //""",
      """<svg onload=alert(1)>""",
      """xx"""
    )
    for (bad in maliciousInputs) {
      val script = MiyukiBridgeScriptBuilder.buildSetViseme(bad, 0.85f)
      assertEquals(
        "Invalid viseme must fall back to null viseme call",
        "window.CompanionBridge && window.CompanionBridge.setViseme(null, 0);",
        script
      )
    }
  }

  @Test
  fun testSetCameraPreset_adversarialInjections_fallbackToUpper() {
    val maliciousInputs = listOf(
      """face'); evil(); //""",
      """invalid_cam"""
    )
    for (bad in maliciousInputs) {
      val script = MiyukiBridgeScriptBuilder.buildSetCameraPreset(bad)
      assertEquals(
        "window.CompanionBridge && window.CompanionBridge.setCameraPreset(\"upper\");",
        script
      )
    }
  }

  @Test
  fun testSetEnvironmentPreset_adversarialInjections_fallbackToStudioDark() {
    val maliciousInputs = listOf(
      """Studio Dark"; alert(1); //""",
      """'; document.body.innerHTML=''; //""",
      """unknown_preset"""
    )
    for (bad in maliciousInputs) {
      val script = MiyukiBridgeScriptBuilder.buildSetEnvironmentPreset(bad)
      assertEquals(
        "window.CompanionBridge && window.CompanionBridge.setEnvironmentPreset(\"Studio Dark\");",
        script
      )
    }
  }

  @Test
  fun testSetEnvironmentPreset_hyphenAndCaseAliases() {
    val aliases = mapOf(
      "studio-dark" to "Studio Dark",
      "daylight-sun" to "Daylight Sun",
      "sunset-warmth" to "Sunset Warmth",
      "midnight-neon" to "Midnight Neon",
      "ar-desk-mode" to "AR Desk Mode",
      "studio_dark" to "Studio Dark",
      "MIDNIGHT NEON" to "Midnight Neon"
    )
    for ((alias, expected) in aliases) {
      val script = MiyukiBridgeScriptBuilder.buildSetEnvironmentPreset(alias)
      assertEquals("window.CompanionBridge && window.CompanionBridge.setEnvironmentPreset(\"$expected\");", script)
    }
  }

  // =========================================================================
  // 3. NUMERICAL BOUNDARY & FLOAT SANITIZATION TESTS (NaN, Infinity, Clamping)
  // =========================================================================

  @Test
  fun testFloatSanitization_againstNaNAndInfinity() {
    // Body proportions with NaN and Infinity
    val scriptNan = MiyukiBridgeScriptBuilder.buildSetBodyProportions(
      Float.NaN,
      Float.POSITIVE_INFINITY,
      Float.NEGATIVE_INFINITY,
      1.2f
    )
    assertFalse("Must NEVER interpolate 'NaN' into JavaScript", scriptNan.contains("NaN"))
    assertFalse("Must NEVER interpolate 'Infinity' into JavaScript", scriptNan.contains("Infinity"))
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setBodyProportions(0.0, 0.0, 0.0, 1.2);",
      scriptNan
    )

    // Gesture duration with NaN and overflow
    val scriptGestureNan = MiyukiBridgeScriptBuilder.buildSetGesture("Wave", Float.NaN)
    assertFalse("Duration must never be NaN", scriptGestureNan.contains("NaN"))
    assertTrue("Duration NaN must fall back to 0.0", scriptGestureNan.contains("""setGesture("Wave", 0.0)"""))

    val scriptGestureOverflow = MiyukiBridgeScriptBuilder.buildSetGesture("Wave", 120f)
    assertTrue("Duration must clamp to 60.0", scriptGestureOverflow.contains("""setGesture("Wave", 60.0)"""))

    val scriptGestureNegative = MiyukiBridgeScriptBuilder.buildSetGesture("Wave", -10f)
    assertTrue("Duration must clamp to 0.0", scriptGestureNegative.contains("""setGesture("Wave", 0.0)"""))

    // Look-At target with NaN, Infinity, and out-of-bounds
    val scriptLookAtNan = MiyukiBridgeScriptBuilder.buildSetLookAtTarget(Float.NaN, Float.POSITIVE_INFINITY, true)
    assertFalse("LookAt must never contain NaN", scriptLookAtNan.contains("NaN"))
    assertFalse("LookAt must never contain Infinity", scriptLookAtNan.contains("Infinity"))
    assertEquals("window.CompanionBridge && window.CompanionBridge.setLookAtTarget(0.0, 0.0, true);", scriptLookAtNan)

    val scriptLookAtClamp = MiyukiBridgeScriptBuilder.buildSetLookAtTarget(2.5f, -3.8f, true)
    assertEquals("window.CompanionBridge && window.CompanionBridge.setLookAtTarget(1.0, -1.0, true);", scriptLookAtClamp)

    // Viseme weight with NaN and out-of-bounds
    val scriptVisemeNan = MiyukiBridgeScriptBuilder.buildSetViseme("aa", Float.NaN)
    assertFalse("Viseme weight must not contain NaN", scriptVisemeNan.contains("NaN"))
    assertTrue("Viseme weight NaN must fall back to default 0.85", scriptVisemeNan.contains("""setViseme("aa", 0.85)"""))

    val scriptVisemeClamp = MiyukiBridgeScriptBuilder.buildSetViseme("aa", 2.0f)
    assertTrue("Viseme weight must clamp to 1.0", scriptVisemeClamp.contains("""setViseme("aa", 1.0)"""))
  }

  @Test
  fun testBodyProportions_boundaryClamping() {
    val scriptOvershoot = MiyukiBridgeScriptBuilder.buildSetBodyProportions(5.0f, -2.0f, 1.5f, 0.0f)
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setBodyProportions(1.5, 0.0, 1.5, 0.0);",
      scriptOvershoot
    )
  }

  // =========================================================================
  // 4. THREE.JS VIEWPORT & POST-PROCESSING PARITY VERIFICATION
  // =========================================================================

  @Test
  fun testIndexHtml_toneMappingAndPostProcessingParity() {
    assertTrue("index.html must exist", indexHtmlFile.exists())
    val content = ViewerTestBundle.readCombinedViewerText()

    // 1. Tone Mapping Neutral & Exposure 1.05
    assertTrue(
      "renderer.toneMapping must be set to THREE.NeutralToneMapping",
      content.contains("renderer.toneMapping = THREE.NeutralToneMapping")
    )
    assertTrue(
      "renderer.toneMappingExposure must be set to 1.05",
      content.contains("renderer.toneMappingExposure = 1.05")
    )

    // 2. MToon Parametric Rim Fresnel parameters
    assertTrue("Must configure parametricRimColor", content.contains("parametricRimColor"))
    assertTrue("Must set parametricRimFresnelPower to 4.2", content.contains("parametricRimFresnelPower = 4.2"))
    assertTrue("Must set parametricRimLift to 0.08", content.contains("parametricRimLift = 0.08"))
    assertTrue("Must set rimLightingMix to 0.65", content.contains("rimLightingMix = 0.65"))

    // 3. CSS Vignette Overlay
    assertTrue("Must define #vignette-overlay in styles", content.contains("#vignette-overlay"))
    assertTrue("Must add vignette-overlay div element in body", content.contains("""<div id="vignette-overlay"></div>"""))

    // 4. Ground Shadowcatcher Plane
    assertTrue("Must add shadowCatcherPlane", content.contains("shadowCatcherPlane"))
    assertTrue("Must enable shadowMap on renderer", content.contains("renderer.shadowMap.enabled = true"))

    // 5. Environment presets in applyEnvironmentPreset
    val requiredPresets = listOf("Studio Dark", "Daylight Sun", "Sunset Warmth", "Midnight Neon", "AR Desk Mode")
    for (preset in requiredPresets) {
      assertTrue("Must support environment preset: $preset", content.contains(preset))
    }

    // 6. All unified Bridge v2 methods on window.CompanionBridge
    val requiredBridgeMethods = listOf(
      "setExpression(",
      "setGesture(",
      "setViseme(",
      "setSpeaking(",
      "setBodyProportions(",
      "setCameraPreset(",
      "setEnvironmentPreset(",
      "setLookAtTarget(",
      "setArPassthrough(",
      "setLiveliness(",
      "setListening(",
      "setThinking(",
      "setWorkPeriod(",
      "setWeatherPreset(",
      "setActivity(",
      "setPerformanceTier("
    )
    for (method in requiredBridgeMethods) {
      assertTrue("window.CompanionBridge must implement $method", content.contains(method))
    }

    // 7. Mellow seated/prop clips, drape morphs, and Character 2.0 micro-expressions
    assertTrue("index.html must load miyuki_mellow_animations.glb", content.contains("miyuki_mellow_animations.glb"))
    val mellowClips = listOf(
      "Seated_Idle_Breathe",
      "Seated_Typing_CAD",
      "Seated_Sip_Tea",
      "Seated_Overhead_Stretch_Yawn",
      "StandUp_Wave_And_Sit",
      "Seated_Chat_Listen",
      "Desk_HeadRest_ASMR_Loop"
    )
    for (clip in mellowClips) {
      assertTrue("index.html must register Mellow clip $clip", content.contains(clip))
    }
    for (drape in listOf("Sit_Chair_Drape", "Lean_Desk_Drape")) {
      assertTrue("index.html must drive drape morph $drape", content.contains(drape))
    }
    for (micro in listOf("cheekBlush", "softCatSmile", "sleepyHalfLid", "curiousPout", "yawnOpen", "setMicroExpression(")) {
      assertTrue("index.html must wire micro-expression $micro", content.contains(micro))
    }
    assertTrue(
      "finished listener must ignore stale fading-out actions",
      content.contains("e.action !== currentAction")
    )
    assertTrue(
      "finished listener must restore SeatedIdle drape state after one-shot Mellow clips",
      content.contains("applyActivityState('SeatedIdle')")
    )
  }

  // =========================================================================
  // 5. UNITY STUDIO & DESKTOP URP SETUP & C# BRIDGE CONTRACT VERIFICATION
  // =========================================================================

  @Test
  fun testUnityBridge_sourceCodeContractAndWhitelists() {
    val bridgeFiles = listOf(
      "Studio" to unityBridgeFile,
      "Desktop" to unityDesktopBridgeFile
    )
    val requiredMethods = listOf(
      "void SetExpression(",
      "void SetGesture(",
      "void SetViseme(",
      "void SetSpeaking(",
      "void SetBodyProportions(",
      "void SetCameraPreset(",
      "void SetCameraView(",
      "void SetEnvironmentPreset(",
      "void SetLookAtTarget(",
      "void SetArPassthrough(",
      "void SetLiveliness(",
      "void SetListening(",
      "void SetThinking(",
      "void SetWorkPeriod(",
      "void SetWeatherPreset(",
      "void SetActivity("
    )

    assertTrue(
      "Shared Core MiyukiUnityBridgeBase.cs must exist",
      unityCoreBridgeBaseFile.exists()
    )
    val baseCode = unityCoreBridgeBaseFile.readText()

    for (method in requiredMethods) {
      assertTrue("MiyukiUnityBridgeBase.cs must define $method", baseCode.contains(method))
    }

    // UnitySendMessage string & JSON overloads
    assertTrue("MiyukiUnityBridgeBase.cs must define SetSpeaking(string)", baseCode.contains("void SetSpeaking(string"))
    assertTrue("MiyukiUnityBridgeBase.cs must define SetArPassthrough(string)", baseCode.contains("void SetArPassthrough(string"))
    assertTrue("MiyukiUnityBridgeBase.cs must define SetBodyProportionsJson(string)", baseCode.contains("void SetBodyProportionsJson(string"))
    assertTrue("MiyukiUnityBridgeBase.cs must define SetLookAtTargetJson(string)", baseCode.contains("void SetLookAtTargetJson(string"))
    assertTrue("MiyukiUnityBridgeBase.cs must define DispatchCommand(string jsonEnvelope)", baseCode.contains("void DispatchCommand(string"))

    // Whitelists
    assertTrue("MiyukiUnityBridgeBase.cs must include ValidEmotions", baseCode.contains("ValidEmotions"))
    assertTrue("MiyukiUnityBridgeBase.cs must include ValidGestures", baseCode.contains("ValidGestures"))
    assertTrue("MiyukiUnityBridgeBase.cs must include ValidVisemes", baseCode.contains("ValidVisemes"))
    assertTrue("MiyukiUnityBridgeBase.cs must include ValidCameraPresets", baseCode.contains("ValidCameraPresets"))
    assertTrue("MiyukiUnityBridgeBase.cs must include ValidEnvironmentPresets", baseCode.contains("ValidEnvironmentPresets"))
    assertTrue("MiyukiUnityBridgeBase.cs must include ValidLivelinessPresets", baseCode.contains("ValidLivelinessPresets"))

    for ((label, file) in bridgeFiles) {
      assertTrue("$label MiyukiUnityBridge.cs must exist", file.exists())
      val code = file.readText()
      assertTrue(
        "$label MiyukiUnityBridge.cs must inherit MiyukiUnityBridgeBase",
        code.contains("class MiyukiUnityBridge : MiyukiUnityBridgeBase")
      )
    }
  }

  @Test
  fun testUnityUrpSetup_sourceCodeSpecifications() {
    assertTrue("MiyukiUrpSetup.cs must exist", unityUrpFile.exists())
    val code = unityUrpFile.readText()

    // 1. Tonemapping Neutral
    assertTrue("Must use TonemappingMode.Neutral", code.contains("TonemappingMode.Neutral"))

    // 2. Bloom specifications (0.88, 0.65, 0.65)
    assertTrue("Must configure Bloom threshold 0.88", code.contains("0.88f"))
    assertTrue("Must configure Bloom intensity 0.65", code.contains("0.65f"))

    // 3. Vignette intensity 0.24
    assertTrue("Must configure Vignette intensity 0.24", code.contains("0.24f"))

    // 4. Depth of Field Gaussian mode (1.8m, 4.5m)
    assertTrue("Must configure DepthOfFieldMode.Gaussian", code.contains("DepthOfFieldMode.Gaussian"))
    assertTrue("Must configure dof start 1.8", code.contains("1.8f"))
    assertTrue("Must configure dof end 4.5", code.contains("4.5f"))

    // 5. 3-Point Light Rig specifications (Key 1.45, Fill 0.75, Rim 0.85)
    assertTrue("Key light intensity 1.45", code.contains("1.45f"))
    assertTrue("Fill light intensity 0.75", code.contains("0.75f"))
    assertTrue("Rim light intensity 0.85", code.contains("0.85f"))
  }
}

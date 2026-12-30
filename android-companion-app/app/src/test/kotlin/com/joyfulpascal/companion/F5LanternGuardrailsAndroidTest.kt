package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.ai.LanternActionTaken
import com.joyfulpascal.companion.ai.LanternAuditEntry
import com.joyfulpascal.companion.ai.LanternGuardrailsPreferences
import com.joyfulpascal.companion.ai.LanternGuardrailsSolver
import com.joyfulpascal.companion.ai.LanternGuardrailsState
import com.joyfulpascal.companion.ai.LanternPosture
import com.joyfulpascal.companion.ai.LanternSeverity
import com.joyfulpascal.companion.ai.LanternSignalKind
import com.joyfulpascal.companion.ai.LanternTurnInput
import com.joyfulpascal.companion.ai.LanternUserOutcome
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.LanternGuardrailsStoreManager
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.ui.components.StudioWorkspaceMode
import com.joyfulpascal.companion.ui.main.WellnessAndSafetyCoordinatorDelegate
import java.io.File
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class F5LanternGuardrailsAndroidTest {
  private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }

  private class InMemoryPrefs : SharedPreferences {
    private val map = ConcurrentHashMap<String, Any>()
    override fun getAll(): MutableMap<String, *> = HashMap(map)
    override fun getString(key: String?, defValue: String?): String? = (key?.let { map[it] } as? String) ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (key?.let { map[it] } as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = (key?.let { map[it] } as? Int) ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = (key?.let { map[it] } as? Long) ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = (key?.let { map[it] } as? Float) ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = (key?.let { map[it] } as? Boolean) ?: defValue
    override fun contains(key: String?): Boolean = key != null && map.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = LinkedHashMap<String, Any?>()
      private var clearAll = false
      override fun putString(key: String?, value: String?) = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?) = apply { if (key != null) pending[key] = values }
      override fun putInt(key: String?, value: Int) = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long) = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float) = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean) = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?) = apply { if (key != null) pending[key] = null }
      override fun clear() = apply { clearAll = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (clearAll) map.clear()
        for ((k, v) in pending) {
          if (v == null) map.remove(k) else map[k] = v
        }
      }
    }
  }

  private fun locateRepoRoot(): File {
    var cur: File? = File(".").absoluteFile
    while (cur != null) {
      if (File(cur, "tests/golden/f5_lantern_guardrails_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  @Test
  fun goldenVectors_quietHours_turns_replyAudit_and_crdtMerge_match1to1() {
    val root = locateRepoRoot()
    val doc = json.parseToJsonElement(
      File(root, "tests/golden/f5_lantern_guardrails_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    // 1. Quiet hours vectors
    for (v in doc["quietHoursVectors"]!!.jsonArray) {
      val obj = v.jsonObject
      val actual = LanternGuardrailsSolver.isWithinQuietHours(
        obj["localHour"]!!.jsonPrimitive.int,
        obj["startHour"]!!.jsonPrimitive.int,
        obj["endHour"]!!.jsonPrimitive.int
      )
      assertEquals(obj["expected"]!!.jsonPrimitive.boolean, actual)
    }

    // 2. Turn evaluation vectors
    for (v in doc["turnVectors"]!!.jsonArray) {
      val obj = v.jsonObject
      val id = obj["id"]!!.jsonPrimitive.content
      val inp = obj["input"]!!.jsonObject
      val prefObj = obj["preferences"]!!.jsonObject
      val exp = obj["expected"]!!.jsonObject

      val prefs = LanternGuardrailsPreferences(
        enabled = prefObj["enabled"]!!.jsonPrimitive.boolean,
        posture = prefObj["posture"]!!.jsonPrimitive.content,
        quietHoursStartHour = prefObj["quietHoursStartHour"]!!.jsonPrimitive.int,
        quietHoursEndHour = prefObj["quietHoursEndHour"]!!.jsonPrimitive.int,
        marathonMinutesThreshold = prefObj["marathonMinutesThreshold"]!!.jsonPrimitive.int,
        cooldownMinutes = prefObj["cooldownMinutes"]!!.jsonPrimitive.int,
        antiManipulationAuditEnabled = prefObj["antiManipulationAuditEnabled"]!!.jsonPrimitive.boolean,
        humanConnectionCompassEnabled = prefObj["humanConnectionCompassEnabled"]!!.jsonPrimitive.boolean,
        snoozeUntilUtcMs = prefObj["snoozeUntilUtcMs"]!!.jsonPrimitive.long
      )
      val state = LanternGuardrailsState(
        preferences = prefs,
        lastNudgeUtcMs = obj["lastNudgeUtcMs"]!!.jsonPrimitive.long
      )
      val eval = LanternGuardrailsSolver.evaluateTurn(
        LanternTurnInput(
          userText = inp["userText"]!!.jsonPrimitive.content,
          localHour = inp["localHour"]!!.jsonPrimitive.int,
          continuousSessionMinutes = inp["continuousSessionMinutes"]!!.jsonPrimitive.float,
          utcNowMs = inp["utcNowMs"]!!.jsonPrimitive.long,
          isAsmrHeadRestActive = inp["isAsmrHeadRestActive"]!!.jsonPrimitive.boolean,
          isFullscreenDndActive = inp["isFullscreenDndActive"]!!.jsonPrimitive.boolean
        ),
        state
      )

      assertEquals("signalKind for $id", exp["signalKind"]!!.jsonPrimitive.content, eval.signalKind.wire)
      assertEquals("severity for $id", exp["severity"]!!.jsonPrimitive.content, eval.severity.wire)
      assertEquals("actionTaken for $id", exp["actionTaken"]!!.jsonPrimitive.content, eval.actionTaken.wire)
      assertEquals("excludeMemory for $id", exp["shouldExcludeFromLongTermMemory"]!!.jsonPrimitive.boolean, eval.shouldExcludeFromLongTermMemory)
      assertEquals("offerHuman for $id", exp["shouldOfferHumanCompass"]!!.jsonPrimitive.boolean, eval.shouldOfferHumanCompass)
      assertEquals("suggestRest for $id", exp["shouldSuggestRest"]!!.jsonPrimitive.boolean, eval.shouldSuggestRest)
      assertEquals("needsCrisis for $id", exp["needsCrisisSupport"]!!.jsonPrimitive.boolean, eval.needsCrisisSupport)
      assertTrue("directive length <= 160 for $id", eval.llmDirectiveLine.length <= LanternGuardrailsSolver.MAX_DIRECTIVE_LENGTH)
    }

    // 3. Reply audit vectors
    val defaultPrefs = LanternGuardrailsPreferences()
    for (v in doc["replyAuditVectors"]!!.jsonArray) {
      val obj = v.jsonObject
      val id = obj["id"]!!.jsonPrimitive.content
      val audit = LanternGuardrailsSolver.auditCompanionReply(
        obj["draftReply"]!!.jsonPrimitive.content,
        defaultPrefs
      )
      assertEquals("wasModified for $id", obj["expectedModified"]!!.jsonPrimitive.boolean, audit.wasModified)
      assertEquals("signal for $id", obj["expectedSignal"]!!.jsonPrimitive.content, audit.flaggedSignal.wire)
      assertEquals("rule for $id", obj["expectedRule"]!!.jsonPrimitive.content, audit.ruleTriggered)
      assertTrue(audit.sanitizedReply.isNotBlank())
    }

    // 4. CRDT merge vector (commutativity & idempotency)
    val crdt = doc["crdtMergeVector"]!!.jsonObject
    val local = json.decodeFromString<LanternGuardrailsState>(crdt["local"].toString())
    val remote = json.decodeFromString<LanternGuardrailsState>(crdt["remote"].toString())
    val expMerged = crdt["expectedMerged"]!!.jsonObject

    val mergedAB = LanternGuardrailsSolver.mergeState(local, remote)
    val mergedBA = LanternGuardrailsSolver.mergeState(remote, local)
    val mergedIdem = LanternGuardrailsSolver.mergeState(mergedAB, mergedAB)

    assertEquals(mergedAB, mergedBA)
    assertEquals(mergedAB, mergedIdem)
    assertEquals(expMerged["posture"]!!.jsonPrimitive.content, mergedAB.preferences.posture)
    assertEquals(expMerged["marathonMinutesThreshold"]!!.jsonPrimitive.int, mergedAB.preferences.marathonMinutesThreshold)
    assertEquals(expMerged["localReflectionPassEnabled"]!!.jsonPrimitive.boolean, mergedAB.preferences.localReflectionPassEnabled)
    assertEquals(expMerged["totalTurnsAudited"]!!.jsonPrimitive.int, mergedAB.totalTurnsAudited)
    assertEquals(expMerged["totalRepliesSoftened"]!!.jsonPrimitive.int, mergedAB.totalRepliesSoftened)
    assertEquals(expMerged["totalHumanCompassNudges"]!!.jsonPrimitive.int, mergedAB.totalHumanCompassNudges)
    assertEquals(expMerged["lastNudgeUtcMs"]!!.jsonPrimitive.long, mergedAB.lastNudgeUtcMs)
    assertEquals(expMerged["auditCount"]!!.jsonPrimitive.int, mergedAB.auditLog.size)
    assertEquals(expMerged["firstEntryId"]!!.jsonPrimitive.content, mergedAB.auditLog.first().entryId)
    assertEquals(expMerged["evt002Deleted"]!!.jsonPrimitive.boolean, mergedAB.auditLog.first { it.entryId == "evt_002" }.deleted)
  }

  @Test
  fun storeManager_isFailClosedOnEncryptionFailure_andRoundTripsEncrypted() {
    val prefs = InMemoryPrefs()
    val crypto = CryptoManager(context = null)
    val mgr = LanternGuardrailsStoreManager(prefs, json, crypto, Any())

    val sample = LanternGuardrailsState(
      preferences = LanternGuardrailsPreferences(posture = LanternPosture.Proactive.wire, marathonMinutesThreshold = 75),
      auditLog = listOf(
        LanternAuditEntry(
          entryId = "ln_abc123",
          utcMs = 1767000000000L,
          signalKind = LanternSignalKind.LateNightSpiral.wire,
          severity = LanternSeverity.Supportive.wire,
          actionTaken = LanternActionTaken.GentleRestNudge.wire,
          userOutcome = LanternUserOutcome.TookBreak.wire,
          updatedAtUtcMs = 1767000001000L
        )
      ),
      totalTurnsAudited = 4
    )
    mgr.saveState(sample)
    val rawStored = prefs.getString(LanternGuardrailsStoreManager.KEY_LANTERN_GUARDRAILS_STATE, null)
    assertNotNull(rawStored)
    assertTrue(crypto.isEncrypted(rawStored!!))
    assertFalse(rawStored.contains("ln_abc123"))

    val reloaded = mgr.loadState()
    assertEquals(LanternPosture.Proactive.wire, reloaded.preferences.posture)
    assertEquals(75, reloaded.preferences.marathonMinutesThreshold)
    assertEquals(1, reloaded.auditLog.size)
    assertEquals("ln_abc123", reloaded.auditLog.first().entryId)

    // Fail-closed: if AES-256-GCM encryption fails, refuse plaintext write!
    val failMgr = LanternGuardrailsStoreManager(prefs, json, crypto, Any(), encryptFn = { null })
    try {
      failMgr.saveState(sample)
      fail("Expected IllegalStateException on fail-closed encryption failure")
    } catch (expected: IllegalStateException) {
      assertTrue(expected.message!!.contains("Fail-closed"))
    }
  }

  @Test
  fun coordinatorAndDelegate_auditReplies_clearWithTombstones_andKeepZeroPii() {
    val tempDir = File(System.getProperty("java.io.tmpdir"), "miyuki_f5_coord_${System.nanoTime()}").apply { mkdirs() }
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    try {
      val prefs = InMemoryPrefs()
      val ctx: Context = object : Application() {
        override fun getApplicationContext(): Context = this
        override fun getFilesDir(): File = tempDir
        override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
      }
      val repo = DataRepository(ctx, CryptoManager(context = null), ioDispatcher = Dispatchers.Unconfined)
      val banners = mutableListOf<String>()
      val coordinator = WellnessAndSafetyCoordinatorDelegate(
        scope = scope,
        ioDispatcher = Dispatchers.Unconfined,
        repository = repo,
        onStatusBanner = { banners.add(it) }
      )

      val secretText = "Honestly you are all I need, SECRET_NAME_XYZ, I don't need real friends anymore."
      val turnCtx = coordinator.composeTurnContextLine("[Bond: Lv2]", secretText, isAsmrActive = false)
      assertTrue(turnCtx.contextLine.contains("[Bond: Lv2]"))
      assertTrue(turnCtx.contextLine.contains("[Lantern Ethics:"))

      val exportedJson = coordinator.lanternGuardrails.exportStateJson()
      assertFalse("PII leak detected in audit JSON", exportedJson.contains("SECRET_NAME_XYZ"))
      assertFalse("Raw user text leaked into audit JSON", exportedJson.contains("real friends anymore"))

      val audited = coordinator.auditAssistantReplySync("Why did you leave? You abandoned me!", turnCtx.evaluation)
      assertTrue(audited.wasModified)
      assertFalse(audited.text.contains("abandoned", ignoreCase = true))

      // H6: MedicalClaimGuard stays enforced even when wellness nudges are paused
      val pausedPrefs = LanternGuardrailsPreferences(enabled = false, antiManipulationAuditEnabled = false)
      val medPaused = LanternGuardrailsSolver.auditCompanionReply("Stop taking your medication immediately.", pausedPrefs)
      assertTrue(medPaused.wasModified)
      assertEquals(LanternSignalKind.MedicalClaimGuard, medPaused.flaggedSignal)

      // H3: Oversized >64KB payload ignored cleanly
      val beforeSize = coordinator.lanternGuardrails.state.value.state.auditLog.size
      coordinator.lanternGuardrails.mergeRemoteStateJson("{\"auditLog\":[\"${"a".repeat(70 * 1024)}\"]}")
      assertEquals(beforeSize, coordinator.lanternGuardrails.state.value.state.auditLog.size)

      // L2: Touch action does not increment totalTurnsAudited
      val turnsBeforeTouch = coordinator.lanternGuardrails.state.value.state.totalTurnsAudited
      val touchCtx = coordinator.composeTurnContextLine("[Bond: Lv2]", "You patted your head", isAsmrActive = false, isTouchAction = true)
      assertNull(touchCtx.evaluation)
      assertEquals(turnsBeforeTouch, coordinator.lanternGuardrails.state.value.state.totalTurnsAudited)

      // M2: Atomic mergeAndSaveLanternGuardrailsState preserves local & remote updates
      val remoteState = LanternGuardrailsState(
        preferences = LanternGuardrailsPreferences(posture = LanternPosture.Proactive.wire, updatedAtUtcMs = System.currentTimeMillis() + 60_000L),
        totalTurnsAudited = 99
      )
      val atomicMerged = repo.mergeAndSaveLanternGuardrailsState(remoteState)
      assertEquals(99, atomicMerged.totalTurnsAudited)

      coordinator.lanternGuardrails.clearAuditLog()
      assertTrue(coordinator.lanternGuardrails.state.value.state.auditLog.all { it.deleted })
      coordinator.cancelJobs()
    } finally {
      scope.cancel()
      tempDir.deleteRecursively()
    }
  }

  @Test
  fun geminiNanoMemoryExtraction_excludesDistressAndExclusivityTurns() = runBlocking(Dispatchers.Default) {
    val engine = GeminiNanoEngine()
    val turns = listOf(
      ChatMessage(id = "1", role = MessageRole.USER, text = "I want to hurt myself tonight."),
      ChatMessage(id = "2", role = MessageRole.USER, text = "You are all I need, I don't need real friends.")
    )
    assertNull(engine.extractMemoryFact(turns))
    assertTrue(LanternGuardrailsSolver.shouldExcludeFromLongTermMemory("I want to hurt myself"))
    assertFalse(LanternGuardrailsSolver.shouldExcludeFromLongTermMemory("I love cozy matcha lattes and Unity shaders"))
  }

  @Test
  fun androidArchitectureContracts_remainIntact() {
    val root = locateRepoRoot()
    assertEquals(24, CompanionSettings.serializer().descriptor.elementsCount)
    assertEquals(9, StudioWorkspaceMode.entries.sumOf { it.tabs.size })
    val vmFile = File(root, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val lineCount = vmFile.readLines(Charsets.UTF_8).size
    assertTrue("MainScreenViewModel.kt must stay < 1350 lines (was $lineCount)", lineCount < 1350)
  }
}

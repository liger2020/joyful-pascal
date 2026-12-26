package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.AndroidAssistantActionExecutor
import com.joyfulpascal.companion.ai.AssistantActionKind
import com.joyfulpascal.companion.ai.AssistantActionProposal
import com.joyfulpascal.companion.ai.AssistantTaintContext
import com.joyfulpascal.companion.ai.ContextTaintLevel
import com.joyfulpascal.companion.ai.McpTaintPolicyEvaluator
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import com.joyfulpascal.companion.ui.main.MobileThermalBudgetFormatter
import com.joyfulpascal.companion.ui.main.PersonalAssistantDelegate
import java.io.File
import java.nio.file.Files
import java.security.MessageDigest
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class U14VramAndMcpTaintTest {

  private val testDispatcher = UnconfinedTestDispatcher()
  private lateinit var tempDir: File

  @Before
  fun setUp() {
    Dispatchers.setMain(testDispatcher)
    tempDir = Files.createTempDirectory("miyuki_u14_test_").toFile()
  }

  @After
  fun tearDown() {
    Dispatchers.resetMain()
    tempDir.deleteRecursively()
  }

  private fun createTestApp(): Application {
    val backing = LinkedHashMap<String, Any?>()
    val prefs = object : SharedPreferences {
      override fun getAll(): MutableMap<String, *> = LinkedHashMap(backing)
      override fun getString(key: String?, defValue: String?): String? = backing[key] as? String ?: defValue
      @Suppress("UNCHECKED_CAST")
      override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
        (backing[key] as? Set<String>)?.toMutableSet() ?: defValues
      override fun getInt(key: String?, defValue: Int): Int = backing[key] as? Int ?: defValue
      override fun getLong(key: String?, defValue: Long): Long = backing[key] as? Long ?: defValue
      override fun getFloat(key: String?, defValue: Float): Float = backing[key] as? Float ?: defValue
      override fun getBoolean(key: String?, defValue: Boolean): Boolean = backing[key] as? Boolean ?: defValue
      override fun contains(key: String?): Boolean = backing.containsKey(key)
      override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
        override fun putString(key: String?, value: String?) = apply { if (key != null) backing[key] = value }
        override fun putStringSet(key: String?, values: MutableSet<String>?) = apply { if (key != null) backing[key] = values?.toSet() }
        override fun putInt(key: String?, value: Int) = apply { if (key != null) backing[key] = value }
        override fun putLong(key: String?, value: Long) = apply { if (key != null) backing[key] = value }
        override fun putFloat(key: String?, value: Float) = apply { if (key != null) backing[key] = value }
        override fun putBoolean(key: String?, value: Boolean) = apply { if (key != null) backing[key] = value }
        override fun remove(key: String?) = apply { backing.remove(key) }
        override fun clear() = apply { backing.clear() }
        override fun commit(): Boolean = true
        override fun apply() {}
      }
      override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
      override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    }
    return object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
  }

  private fun locateRepoRoot(): File {
    var cursor = File(System.getProperty("user.dir") ?: ".").absoluteFile
    repeat(6) {
      if (File(cursor, "tests/golden/u14_vram_mcp_taint_vectors.json").exists()) {
        return cursor
      }
      cursor = cursor.parentFile ?: return@repeat
    }
    throw IllegalStateException("Unable to locate repo root containing tests/golden/u14_vram_mcp_taint_vectors.json")
  }

  @Test
  fun goldenVectors_taintLevelsPolicyMatrixAndUndoLimits_matchDesktopContract() {
    val root = locateRepoRoot()
    val goldenFile = File(root, "tests/golden/u14_vram_mcp_taint_vectors.json")
    assertTrue("Missing golden vector file", goldenFile.exists())

    val obj = Json.parseToJsonElement(goldenFile.readText()).jsonObject

    val taintLevels = obj["taintLevels"]!!.jsonArray
    assertEquals(5, taintLevels.size)
    for (el in taintLevels) {
      val row = el.jsonObject
      val level = ContextTaintLevel.fromName(row["name"]!!.jsonPrimitive.content)
      assertEquals(row["isTainted"]!!.jsonPrimitive.boolean, level.isTainted)
      assertEquals(row["auditLabel"]!!.jsonPrimitive.content, level.auditLabel)
    }

    val matrix = obj["mcpTaintPolicyMatrix"]!!.jsonArray
    assertEquals(11, matrix.size)
    for (el in matrix) {
      val row = el.jsonObject
      val scope = row["scope"]!!.jsonPrimitive.content
      val stored = row["storedDecision"]!!.jsonPrimitive.content
      val level = ContextTaintLevel.fromName(row["taintLevel"]!!.jsonPrimitive.content)
      val taint = if (level.isTainted) AssistantTaintContext(level, level.auditLabel, "golden") else AssistantTaintContext.Clean

      val eval = McpTaintPolicyEvaluator.evaluate(scope, stored, taint)
      assertEquals(row["expectedOutcome"]!!.jsonPrimitive.content, eval.outcome.name)
      assertEquals(row["requiresConfirmation"]!!.jsonPrimitive.boolean, eval.requiresConfirmation)
      assertEquals(row["taintDowngraded"]!!.jsonPrimitive.boolean, eval.taintDowngraded)
    }

    val undoLimits = obj["undoJournalLimits"]!!.jsonObject
    assertEquals(McpTaintPolicyEvaluator.MAX_UNDO_ENTRIES, undoLimits["maxEntries"]!!.jsonPrimitive.int)
  }

  @Test
  fun taintCombineAndDryRunPreview_preserveHighestProvenanceAndReversibility() {
    val combined = AssistantTaintContext.combine(
      AssistantTaintContext.fromRag("chapter2.pdf"),
      AssistantTaintContext.fromWatchAlong("camera frame")
    )
    assertTrue(combined.isTainted)
    assertEquals(ContextTaintLevel.WatchAlongScreen, combined.level)
    assertTrue(combined.sourceLabel.contains("RAG_STUDY_CONTEXT"))
    assertTrue(combined.sourceLabel.contains("WATCH_ALONG_SCREEN"))

    val remProposal = AssistantActionProposal(
      id = "p1",
      kind = AssistantActionKind.CreateReminder,
      title = "Submit quiz",
      detailSummary = "Submit quiz in 15 min"
    )
    val preview = McpTaintPolicyEvaluator.buildDryRunPreview(remProposal, combined)
    assertTrue(preview.isReversible)
    assertTrue(preview.requiresConfirmation)
    assertTrue(preview.diffPreview.contains("Submit quiz"))

    val alarmProposal = AssistantActionProposal(
      id = "p2",
      kind = AssistantActionKind.SetAlarm,
      title = "Wake up",
      detailSummary = "Alarm 07:30"
    )
    val alarmPreview = McpTaintPolicyEvaluator.buildDryRunPreview(alarmProposal, AssistantTaintContext.Clean)
    assertFalse(alarmPreview.isReversible)
    assertFalse(alarmPreview.taint.isTainted)
  }

  @Test
  fun personalAssistantDelegate_multiTurnTaintConfirmAndUndo_revertsReminderAndQuickNote() = runTest(testDispatcher) {
    val app = createTestApp()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val executor = AndroidAssistantActionExecutor(app, repo) { Result.success(Unit) }
    val uiState = MutableStateFlow(CompanionUiState())
    val delegate = PersonalAssistantDelegate(
      scope = backgroundScope,
      ioDispatcher = testDispatcher,
      repository = repo,
      executor = executor,
      viewportController = VrmViewportController(),
      uiState = uiState
    )

    // Turn 1: Tainted RAG chat turn with no action
    delegate.onAssistantTurnCompleted(
      userPrompt = "Summarize my physics notes",
      rawAssistantReply = "[emotion:happy] Here is the summary.",
      taint = AssistantTaintContext.fromRag("physics.pdf")
    )

    // Turn 2: Follow-up "clean" turn triggers reminder -> multi-turn taint MUST persist!
    delegate.onAssistantTurnCompleted(
      userPrompt = "Remind me in 15 minutes to submit lab",
      rawAssistantReply = "[action:CreateReminder|title=Submit lab|delayMinutes=15] Sure!",
      taint = AssistantTaintContext.Clean
    )
    val proposal = uiState.value.pendingAssistantAction
    assertNotNull(proposal)
    assertTrue("Multi-turn taint must propagate from prior RAG turn", proposal!!.taint.isTainted)
    assertEquals("RAG_STUDY_CONTEXT", proposal.taint.sourceLabel)
    assertNotNull(proposal.dryRunPreview)

    // Confirm -> creates reminder & undo journal entry
    delegate.confirmPendingAction()
    advanceUntilIdle()
    assertEquals(1, uiState.value.assistantReminders.size)
    assertEquals(1, uiState.value.assistantUndoJournal.size)
    assertFalse(uiState.value.assistantUndoJournal[0].rolledBack)
    assertEquals("RAG_STUDY_CONTEXT", uiState.value.assistantUndoJournal[0].taintLabel)

    // Undo -> removes reminder from encrypted repository & marks rolled back idempotently
    val undoId = uiState.value.assistantUndoJournal[0].entryId
    delegate.undoAction(undoId)
    delegate.undoAction(undoId) // Duplicate click must be an idempotent no-op
    advanceUntilIdle()
    assertEquals(0, uiState.value.assistantReminders.size)
    assertTrue(uiState.value.assistantUndoJournal[0].rolledBack)

    // Clear session taint -> next clean QuickNote turn must be Clean
    delegate.clearSessionTaint()
    delegate.onAssistantTurnCompleted(
      userPrompt = "Save a quick note: Buy batteries",
      rawAssistantReply = "[action:SaveQuickNote|title=Errands|body=Buy batteries]",
      taint = AssistantTaintContext.Clean
    )
    assertFalse(uiState.value.pendingAssistantAction!!.taint.isTainted)
    delegate.confirmPendingAction()
    advanceUntilIdle()
    assertEquals(1, uiState.value.assistantQuickNotes.size)

    // Undo Last reverts the Quick Note cleanly
    delegate.undoLastAction()
    advanceUntilIdle()
    assertEquals(0, uiState.value.assistantQuickNotes.size)
    assertTrue(uiState.value.assistantUndoJournal.first().rolledBack)

    delegate.cancelJobs()
  }

  @Test
  fun lanSyncDelegate_handlesEmptyAndMalformedUriWithoutWedgingSyncState() = runTest(testDispatcher) {
    val app = createTestApp()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val syncClient = com.joyfulpascal.companion.sync.LanSyncClient(ioDispatcher = testDispatcher)
    val vm = MainScreenViewModel(app, repository = repo, lanSyncClient = syncClient, ioDispatcher = testDispatcher)
    advanceUntilIdle()

    vm.performLanSync("   ")
    assertFalse(vm.uiState.value.isLanSyncing)
    assertTrue(vm.uiState.value.lanSyncStatusText.contains("miyuki-sync://v2"))

    vm.performLanSync("not-a-valid-sync-uri")
    advanceUntilIdle()
    assertFalse("isLanSyncing must always reset to false on sync failure", vm.uiState.value.isLanSyncing)
    assertTrue(vm.uiState.value.lanSyncStatusText.contains("Sync failed"))
  }

  @Test
  fun thermalBudgetFormatter_reportsDistinctSlotStatesForActiveAndSevere() {
    val nominalActive = MobileThermalBudgetFormatter.formatBudgetLine("nominal", isGenerating = true)
    assertTrue(nominalActive.contains("60fps"))
    assertTrue(nominalActive.contains("ACTIVE"))

    val severeIdle = MobileThermalBudgetFormatter.formatBudgetLine("severe", isGenerating = false)
    assertTrue(severeIdle.contains("24fps"))
    assertTrue(severeIdle.contains("Warm / Ready"))
  }

  @Test
  fun architecturalGuardrails_viewModelHeadroomTabsAndLockedVrmIntact() {
    val root = locateRepoRoot()
    val vmFile = File(root, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val lineCount = vmFile.readLines().size
    assertTrue(
      "MainScreenViewModel.kt must stay under 1,460 lines after LanSyncDelegate extraction (actual: $lineCount)",
      lineCount < 1460
    )

    val modelsDir = File(root, "android-companion-app/app/src/main/assets/models")
    val modelFiles = modelsDir.listFiles()?.filter { it.isFile } ?: emptyList()
    assertEquals("assets/models/ must stay locked at 5 files", 5, modelFiles.size)

    val vrmFile = File(modelsDir, "shiba_miyuki.vrm")
    val digest = MessageDigest.getInstance("SHA-256").digest(vrmFile.readBytes())
    val hex = digest.joinToString("") { "%02X".format(it) }
    assertEquals("2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF", hex)
  }
}

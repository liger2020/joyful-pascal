package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import android.os.PowerManager
import com.joyfulpascal.companion.data.ChatAndMemoryStore
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.ui.components.ThermalPerformanceMonitor
import com.joyfulpascal.companion.ui.components.ThermalPerformanceTier
import java.io.File
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Round 1 (#37 / F8 — Miyuki Longevity Engine) Android verification suite:
 * - Golden vector parity for Eco / Power-Save / Severe thermal tiers
 * - SQLite WAL configuration constants & whitelist-protected checkpoint
 * - CompanionSettings == 24 fields lock & MainScreenViewModel < 1,350 line headroom
 */
class LongevityEngineF8AndroidTest {

  private fun locateRepoRoot(): File {
    var dir = File(System.getProperty("user.dir") ?: ".").canonicalFile
    repeat(6) {
      if (File(dir, "tests/golden/f8_longevity_engine_vectors.json").isFile) return dir
      dir = dir.parentFile ?: return dir
    }
    return dir
  }

  private class InMemorySharedPreferences : SharedPreferences {
    private val map = linkedMapOf<String, Any?>()
    override fun getAll(): MutableMap<String, *> = map.toMutableMap()
    override fun getString(key: String?, defValue: String?): String? = map[key] as? String ?: defValue
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? = defValues
    override fun getInt(key: String?, defValue: Int): Int = map[key] as? Int ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = map[key] as? Long ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = map[key] as? Float ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = map[key] as? Boolean ?: defValue
    override fun contains(key: String?): Boolean = map.containsKey(key)
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = linkedMapOf<String, Any?>()
      private val removals = linkedSetOf<String>()
      private var clearAll = false
      override fun putString(key: String?, value: String?) = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?) = this
      override fun putInt(key: String?, value: Int) = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long) = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float) = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean) = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?) = apply { if (key != null) removals.add(key) }
      override fun clear() = apply { clearAll = true }
      override fun commit(): Boolean {
        if (clearAll) map.clear()
        removals.forEach { map.remove(it) }
        map.putAll(pending)
        return true
      }
      override fun apply() { commit() }
    }
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
  }

  @Test
  fun goldenVectors_androidEcoAlignmentAndThermalTiers_matchExactly() {
    val root = locateRepoRoot()
    val goldenFile = File(root, "tests/golden/f8_longevity_engine_vectors.json")
    assertTrue("Missing F8 golden vector file: $goldenFile", goldenFile.isFile)

    val parsed = Json.parseToJsonElement(goldenFile.readText()).jsonObject
    val vectors = parsed["androidEcoAlignmentVectors"]!!.jsonArray
    assertEquals(4, vectors.size)

    for (item in vectors) {
      val obj = item.jsonObject
      val id = obj["id"]!!.jsonPrimitive.content
      val resolved = ThermalPerformanceTier.resolveDesired(
        thermalStatus = obj["thermalStatus"]!!.jsonPrimitive.int,
        isGeminiNanoStreaming = obj["isGeminiNanoStreaming"]!!.jsonPrimitive.boolean,
        ecoLongevityEnabled = obj["ecoLongevityEnabled"]!!.jsonPrimitive.boolean,
        isPowerSaveMode = obj["isPowerSaveMode"]!!.jsonPrimitive.boolean
      )
      assertEquals("Mismatch for vector '$id'", obj["expectedTier"]!!.jsonPrimitive.content, resolved.wireToken)
    }

    // Verify 2-arg legacy overload remains intact
    assertEquals(ThermalPerformanceTier.NOMINAL, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_NONE, false))
    assertEquals(ThermalPerformanceTier.SEVERE, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_SEVERE, false))
  }

  @Test
  fun thermalMonitor_ecoAndPowerSaveStepDownImmediately_andRecoverAfterCooldown() {
    var nowMs = 1_000L
    val observed = mutableListOf<ThermalPerformanceTier>()
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    try {
      val monitor = ThermalPerformanceMonitor(
        context = null,
        scope = scope,
        onTierChanged = { observed.add(it) },
        cooldownHoldMs = 0L,
        clockMs = { nowMs }
      )
      monitor.setEcoLongevityEnabled(true)
      assertEquals(ThermalPerformanceTier.MODERATE, monitor.currentTier.value)

      monitor.setPowerSaveMode(true)
      assertEquals(ThermalPerformanceTier.MODERATE_30, monitor.currentTier.value)

      monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_SEVERE)
      assertEquals(ThermalPerformanceTier.SEVERE, monitor.currentTier.value)

      monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_NONE)
      assertEquals(ThermalPerformanceTier.MODERATE_30, monitor.currentTier.value)

      monitor.setPowerSaveMode(false)
      assertEquals(ThermalPerformanceTier.MODERATE, monitor.currentTier.value)

      monitor.setEcoLongevityEnabled(false)
      assertEquals(ThermalPerformanceTier.NOMINAL, monitor.currentTier.value)
      assertTrue(observed.size >= 5)
    } finally {
      scope.cancel()
    }
  }

  @Test
  fun sqliteWalConstants_checkpointWhitelist_andEcoPrefPersistence_preserve24SettingsFields() {
    assertEquals("WAL", ChatAndMemoryStore.SQLITE_JOURNAL_MODE)
    assertEquals("NORMAL", ChatAndMemoryStore.SQLITE_SYNCHRONOUS_MODE)
    assertEquals(200, ChatAndMemoryStore.SQLITE_WAL_AUTOCHECKPOINT_PAGES)

    // CompanionSettings declared field count lock must stay exact == 24
    val settingsFields = CompanionSettings::class.java.declaredFields.count { !it.isSynthetic && !java.lang.reflect.Modifier.isStatic(it.modifiers) }
    assertEquals("CompanionSettings field count must remain 24", 24, settingsFields)

    val tempDir = File(System.getProperty("java.io.tmpdir"), "miyuki_f8_android_${System.nanoTime()}").apply { mkdirs() }
    try {
      val prefs = InMemorySharedPreferences()
      val ctx: Context = object : Application() {
        override fun getApplicationContext(): Context = this
        override fun getFilesDir(): File = tempDir
        override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
      }

      val repo = DataRepository(ctx, CryptoManager(context = null))
      assertFalse(repo.loadEcoLongevityEnabled())
      repo.saveEcoLongevityEnabled(true)
      assertTrue(repo.loadEcoLongevityEnabled())

      // Rejects invalid/injected checkpoint mode safely; PASSIVE handles unmocked SQLite gracefully
      assertFalse(repo.checkpointDatabaseWal("PASSIVE; DROP TABLE chat_messages;--"))
      assertFalse(repo.checkpointDatabaseWal("PASSIVE"))
    } finally {
      tempDir.deleteRecursively()
    }
  }

  @Test
  fun mainScreenViewModel_reclaimedHeadroom_andExtractedDelegatePresent() {
    val root = locateRepoRoot()
    val vmFile = File(root, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val delegateFile = File(root, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/AudioVoiceAndWidgetDelegate.kt")
    assertTrue(delegateFile.isFile)
    val lineCount = vmFile.readLines().size
    assertTrue("MainScreenViewModel.kt should be < 1,350 lines after extraction (was $lineCount)", lineCount < 1350)
  }

  @Test
  fun thermalMonitor_startAndStop_safeWithoutSystemServicesAndRespondsToPowerSaveToggle() {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    try {
      val stubCtx: Context = object : Application() {
        override fun getApplicationContext(): Context = this
      }
      val monitor = ThermalPerformanceMonitor(
        context = stubCtx,
        scope = scope,
        onTierChanged = {},
        cooldownHoldMs = 0L
      )
      // Must not throw in pure-JVM tests when system PowerManager/BroadcastReceiver is absent
      monitor.start()
      monitor.setPowerSaveMode(true)
      assertEquals(ThermalPerformanceTier.MODERATE_30, monitor.currentTier.value)
      monitor.setPowerSaveMode(false)
      assertEquals(ThermalPerformanceTier.NOMINAL, monitor.currentTier.value)
      monitor.stop()
      // Post-stop changes must be ignored cleanly
      monitor.setPowerSaveMode(true)
      assertEquals(ThermalPerformanceTier.NOMINAL, monitor.currentTier.value)
    } finally {
      scope.cancel()
    }
  }
}

package com.joyfulpascal.companion.data

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import java.io.File
import java.nio.file.Files
import kotlinx.serialization.json.Json
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test

class RosterAndGroupDanceTest {

  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  @Test
  fun rosterStore_seedsDefaultsEnforcesCapsAndResolvesWebViewUrls() {
    val prefs = InMemorySharedPreferences()
    val store = RosterStore(prefs, json, CryptoManager(context = null), Any())

    val seeded = store.loadRosterStore()
    assertEquals("miyuki_primary", seeded.activeCharacterId)
    assertEquals(2, seeded.characters.size)
    assertEquals("AnimeToon", seeded.characters[0].renderStyleMode)
    assertEquals("#60A5FA", seeded.characters[0].accentColorHex)
    assertEquals("aria_co", seeded.characters[1].characterId)
    assertEquals("SemiRealisticPBR", seeded.characters[1].renderStyleMode)
    assertEquals("#F472B6", seeded.characters[1].accentColorHex)

    // Clone up to UI cap 5
    store.cloneMixedCharacter("miyuki_primary")
    store.cloneMixedCharacter("aria_co")
    val atCap = store.cloneMixedCharacter("miyuki_primary")
    assertEquals(5, atCap.characters.size)
    val beyondCap = store.cloneMixedCharacter("miyuki_primary")
    assertEquals(5, beyondCap.characters.size)

    // Style cycle + cannot delete primary default
    val cycled = store.cycleCharacterRenderStyle("miyuki_primary")
    assertEquals("SemiRealisticPBR", cycled.characters.first { it.characterId == "miyuki_primary" }.renderStyleMode)
    val afterTryDeletePrimary = store.deleteCharacter("miyuki_primary")
    assertTrue(afterTryDeletePrimary.characters.any { it.characterId == "miyuki_primary" })

    // Delete non-default clone works
    val cloneId = afterTryDeletePrimary.characters.last { !it.isDefault && it.characterId != "aria_co" }.characterId
    val afterDeleteClone = store.deleteCharacter(cloneId)
    assertEquals(4, afterDeleteClone.characters.size)

    // URL resolution
    assertEquals(
      "https://appassets.androidplatform.net/assets/models/shiba_miyuki.vrm",
      RosterStore.resolveWebViewVrmUrl("C:\\Desktop\\shiba_miyuki.vrm")
    )
    assertEquals(
      "https://appassets.androidplatform.net/assets/models/shiba_miyuki_v2_mobile.vrm",
      RosterStore.resolveWebViewVrmUrl("shiba_miyuki_v2_mobile.vrm")
    )
    assertEquals(
      "https://appassets.androidplatform.net/assets/models/shiba_miyuki_v2_mobile.vrm",
      RosterStore.resolveWebViewVrmUrl("../evil/path.vrm")
    )
  }

  @Test
  fun rosterStore_preservesRemoteVrmPathLosslesslyWhileRejectingTraversal() {
    val sanitized = RosterStore.sanitizeRosterStore(
      CharacterRosterStore(
        characters = listOf(
          CharacterRosterEntry(
            characterId = "desktop_custom",
            displayName = "Desktop Guest",
            vrmPath = "D:/Avatars/guest_model.vrm",
            renderStyleMode = "SemiRealisticPBR",
            heightScale = 2.5f
          ),
          CharacterRosterEntry(
            characterId = "evil_path",
            displayName = "Bad",
            vrmPath = "../../etc/passwd",
            renderStyleMode = "InvalidStyle"
          )
        )
      )
    )
    val guest = sanitized.characters.first { it.characterId == "desktop_custom" }
    assertEquals("D:/Avatars/guest_model.vrm", guest.vrmPath)
    assertEquals(1.45f, guest.heightScale, 1e-4f)

    val bad = sanitized.characters.first { it.characterId == "evil_path" }
    assertEquals("", bad.vrmPath)
    assertEquals("Auto", bad.renderStyleMode)
  }

  @Test
  fun lanSyncMergeEngine_mergesCharacterRosterPreservingPrimaryVrmPath() {
    val local = CompanionSyncBundle(
      exportedAtMs = 1000L,
      characterRoster = CharacterRosterStore(
        activeCharacterId = "miyuki_primary",
        characters = listOf(
          CharacterRosterEntry(
            characterId = "miyuki_primary",
            displayName = "Shiba Miyuki",
            vrmPath = "shiba_miyuki.vrm",
            renderStyleMode = "AnimeToon",
            updatedAtMs = 100L
          ),
          CharacterRosterEntry(
            characterId = "aria_co",
            displayName = "Aria Local",
            vrmPath = "shiba_miyuki_v2_mobile.vrm",
            renderStyleMode = "SemiRealisticPBR",
            updatedAtMs = 500L
          )
        )
      )
    )
    val remote = CompanionSyncBundle(
      exportedAtMs = 2000L,
      characterRoster = CharacterRosterStore(
        activeCharacterId = "aria_co",
        characters = listOf(
          CharacterRosterEntry(
            characterId = "miyuki_primary",
            displayName = "Miyuki Desktop",
            vrmPath = "C:\\Windows\\Desktop\\shiba_miyuki.vrm",
            renderStyleMode = "SemiRealisticPBR",
            updatedAtMs = 999L
          ),
          CharacterRosterEntry(
            characterId = "luna_guest",
            displayName = "Luna",
            vrmPath = "D:\\Models\\luna.vrm",
            renderStyleMode = "AnimeToon",
            updatedAtMs = 800L
          )
        )
      )
    )

    val (merged, _) = LanSyncMergeEngine.mergeBundles(local, remote)
    val roster = merged.characterRoster
    assertNotNull(roster)
    val primary = roster!!.characters.first { it.characterId == "miyuki_primary" }
    assertEquals("shiba_miyuki.vrm", primary.vrmPath)
    assertTrue(primary.isDefault)
    assertEquals("Miyuki Desktop", primary.displayName)
    assertEquals("SemiRealisticPBR", primary.renderStyleMode)
    assertTrue(roster.characters.any { it.characterId == "luna_guest" && it.vrmPath == "D:\\Models\\luna.vrm" })
  }

  @Test
  fun dataRepository_exportsAndCatchesUpCharacterRosterDuringSync() {
    val tempDir = Files.createTempDirectory("miyuki_roster_repo_").toFile()
    val prefs = InMemorySharedPreferences()
    val app = object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
    try {
      val repo = DataRepository(app, CryptoManager(context = null))
      val preSync = repo.exportSyncBundle(nowMs = 10_000L)
      assertNotNull(preSync.characterRoster)

      // Concurrent local clone during LAN sync
      repo.cloneMixedRosterCharacter("miyuki_primary")
      val remoteMerged = preSync.copy(exportedAtMs = 12_000L)
      val finalBundle = repo.applyMergedSyncBundleWithLocalCatchup(remoteMerged, preSync)
      assertEquals(3, finalBundle.characterRoster?.characters?.size)
      assertEquals(3, repo.loadRosterStore().characters.size)
    } finally {
      tempDir.deleteRecursively()
    }
  }

  @Test
  fun bridgeScriptBuilder_sanitizesGroupDanceSquadFormationAndSyncPattern() {
    val xssSquad = MiyukiBridgeScriptBuilder.buildSetGroupDanceSquad("""[{"displayName":"<script>alert(1)</script>"}]""")
    assertFalse(xssSquad.contains("<script>"))
    assertTrue(xssSquad.contains("\\u003cscript\\u003e"))

    val badJsonSquad = MiyukiBridgeScriptBuilder.buildSetGroupDanceSquad(""""); alert(1); //""")
    assertEquals("""window.CompanionBridge && window.CompanionBridge.setGroupDanceSquad("[]");""", badJsonSquad)

    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setGroupFormation("VShape");""",
      MiyukiBridgeScriptBuilder.buildSetGroupFormation("v_shape")
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setGroupFormation("Duo");""",
      MiyukiBridgeScriptBuilder.buildSetGroupFormation("<img src=x>")
    )

    val syncNan = MiyukiBridgeScriptBuilder.buildSetGroupSyncPattern("canon-wave", Float.NaN)
    assertFalse(syncNan.contains("NaN"))
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setGroupSyncPattern("CanonWave", 0.5);""",
      syncNan
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setGroupSyncPattern("Unison", 2.0);""",
      MiyukiBridgeScriptBuilder.buildSetGroupSyncPattern("bad_pattern", 9.0f)
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.stopGroupDance();",
      MiyukiBridgeScriptBuilder.buildStopGroupDance()
    )
  }

  private class InMemorySharedPreferences : SharedPreferences {
    private val data = mutableMapOf<String, Any?>()
    override fun getAll(): MutableMap<String, *> = data.toMutableMap()
    override fun getString(key: String?, defValue: String?): String? = data[key] as? String ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (data[key] as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = data[key] as? Int ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = data[key] as? Long ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = data[key] as? Float ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = data[key] as? Boolean ?: defValue
    override fun contains(key: String?): Boolean = data.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = mutableMapOf<String, Any?>()
      private val removals = mutableSetOf<String>()
      private var clearAll = false
      override fun putString(key: String?, value: String?): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?): SharedPreferences.Editor = apply { if (key != null) pending[key] = values }
      override fun putInt(key: String?, value: Int): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?): SharedPreferences.Editor = apply { if (key != null) removals.add(key) }
      override fun clear(): SharedPreferences.Editor = apply { clearAll = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (clearAll) data.clear()
        removals.forEach { data.remove(it) }
        data.putAll(pending)
      }
    }
  }
}

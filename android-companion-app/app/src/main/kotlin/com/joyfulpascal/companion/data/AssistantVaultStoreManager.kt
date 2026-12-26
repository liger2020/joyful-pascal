package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import android.util.Log
import androidx.core.content.edit
import com.joyfulpascal.companion.ai.AssistantVaultStore
import com.joyfulpascal.companion.ai.CompanionReminder
import com.joyfulpascal.companion.ai.PersonalAssistantActionParser
import com.joyfulpascal.companion.ai.QuickNoteItem
import java.util.UUID
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Long-term fail-closed AES-256-GCM encrypted store for Personal Assistant reminders & quick notes.
 * Supports multi-year local capacity (2,000 reminders / 5,000 quick notes), LWW tombstones for
 * bidirectional LAN sync, optional SQLite v3 mirroring on-device, and SharedPreferences fallback
 * (excluded from Android cloud backup via miyuki_companion_prefs.xml).
 */
internal class AssistantVaultStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any
) {

  companion object {
    private const val TAG = "AssistantVaultStore"
    const val KEY_ASSISTANT_VAULT_ENCRYPTED = "assistant_vault_store_encrypted"
    const val MAX_REMINDERS = 2_000
    const val MAX_QUICK_NOTES = 5_000
    const val SYNC_WINDOW_LIMIT = 200

    fun sanitizeStore(input: AssistantVaultStore): AssistantVaultStore {
      val seenRemIds = HashSet<String>()
      val cleanReminders = ArrayList<CompanionReminder>(minOf(input.reminders.size, MAX_REMINDERS))
      for (r in input.reminders) {
        if (cleanReminders.size >= MAX_REMINDERS) break
        val title = PersonalAssistantActionParser.sanitizeSingleLine(r.title, PersonalAssistantActionParser.MAX_TITLE_LEN)
        if (title.isEmpty() && !r.deleted) continue
        val id = PersonalAssistantActionParser.sanitizeSingleLine(r.id, 64).ifEmpty { UUID.randomUUID().toString() }
        if (!seenRemIds.add(id)) continue
        cleanReminders.add(
          CompanionReminder(
            id = id,
            title = title.ifEmpty { "(Deleted)" },
            dueAtMs = r.dueAtMs.coerceAtLeast(0L),
            repeatIntervalMinutes = r.repeatIntervalMinutes.coerceIn(0, PersonalAssistantActionParser.MAX_REPEAT_INTERVAL_MINUTES),
            enabled = if (r.deleted) false else r.enabled,
            updatedAtMs = r.updatedAtMs.coerceAtLeast(0L),
            deleted = r.deleted
          )
        )
      }

      val seenNoteIds = HashSet<String>()
      val cleanNotes = ArrayList<QuickNoteItem>(minOf(input.quickNotes.size, MAX_QUICK_NOTES))
      for (n in input.quickNotes) {
        if (cleanNotes.size >= MAX_QUICK_NOTES) break
        val rawTitle = PersonalAssistantActionParser.sanitizeSingleLine(n.title, PersonalAssistantActionParser.MAX_TITLE_LEN)
        val body = PersonalAssistantActionParser.sanitizeMultiLine(n.body, PersonalAssistantActionParser.MAX_BODY_LEN)
        if (rawTitle.isEmpty() && body.isEmpty() && !n.deleted) continue
        val title = rawTitle.ifEmpty { if (n.deleted) "(Deleted)" else "Quick Note" }
        val id = PersonalAssistantActionParser.sanitizeSingleLine(n.id, 64).ifEmpty { UUID.randomUUID().toString() }
        if (!seenNoteIds.add(id)) continue
        val created = n.createdAtMs.coerceAtLeast(0L)
        val updated = maxOf(n.updatedAtMs.coerceAtLeast(0L), created)
        cleanNotes.add(
          QuickNoteItem(
            id = id,
            title = title,
            body = body,
            createdAtMs = created,
            updatedAtMs = updated,
            deleted = n.deleted,
            pinned = if (n.deleted) false else n.pinned
          )
        )
      }

      return AssistantVaultStore(reminders = cleanReminders, quickNotes = cleanNotes)
    }
  }

  @Volatile internal var sqliteLoadHookLocked: (() -> AssistantVaultStore?)? = null
  @Volatile internal var sqlitePersistHookLocked: ((AssistantVaultStore) -> Unit)? = null

  fun loadStore(includeDeleted: Boolean = false): AssistantVaultStore = synchronized(repoLock) {
    loadStoreLocked(includeDeleted)
  }

  internal fun loadStoreLocked(includeDeleted: Boolean = false): AssistantVaultStore {
    val full = loadRawFullStoreLocked()
    return if (includeDeleted) {
      full
    } else {
      AssistantVaultStore(
        reminders = full.reminders.filterNot { it.deleted },
        quickNotes = full.quickNotes
          .filterNot { it.deleted }
          .sortedWith(compareByDescending<QuickNoteItem> { it.pinned }.thenByDescending { it.updatedAtMs })
      )
    }
  }

  private fun loadRawFullStoreLocked(): AssistantVaultStore {
    val fromDb = sqliteLoadHookLocked?.invoke()
    if (fromDb != null && (fromDb.reminders.isNotEmpty() || fromDb.quickNotes.isNotEmpty())) {
      return sanitizeStore(fromDb)
    }
    val encrypted = prefs.getString(KEY_ASSISTANT_VAULT_ENCRYPTED, null) ?: return AssistantVaultStore()
    val decrypted = cryptoManager.decrypt(encrypted)
    if (decrypted.isBlank()) return AssistantVaultStore()
    return runCatching {
      sanitizeStore(json.decodeFromString<AssistantVaultStore>(decrypted))
    }.getOrElse {
      Log.w(TAG, "Failed to decode encrypted assistant vault; returning empty store")
      AssistantVaultStore()
    }
  }

  fun saveStore(store: AssistantVaultStore): AssistantVaultStore = synchronized(repoLock) {
    saveStoreLocked(store)
  }

  internal fun saveStoreLocked(store: AssistantVaultStore): AssistantVaultStore {
    val sanitized = sanitizeStore(store)
    val encoded = json.encodeToString(sanitized)
    val encrypted = cryptoManager.encryptOrNull(encoded)
    if (encrypted == null) {
      Log.e(TAG, "Refusing to persist assistant vault: AES-256-GCM encryption unavailable")
      return AssistantVaultStore(
        reminders = sanitized.reminders.filterNot { it.deleted },
        quickNotes = sanitized.quickNotes.filterNot { it.deleted }
      )
    }
    prefs.edit { putString(KEY_ASSISTANT_VAULT_ENCRYPTED, encrypted) }
    sqlitePersistHookLocked?.invoke(sanitized)
    return AssistantVaultStore(
      reminders = sanitized.reminders.filterNot { it.deleted },
      quickNotes = sanitized.quickNotes.filterNot { it.deleted }
    )
  }

  fun addReminder(reminder: CompanionReminder, nowMs: Long = System.currentTimeMillis()): AssistantVaultStore = synchronized(repoLock) {
    val current = loadRawFullStoreLocked()
    val stamped = reminder.copy(
      updatedAtMs = maxOf(reminder.updatedAtMs, nowMs),
      deleted = false
    )
    val updated = (listOf(stamped) + current.reminders.filterNot { it.id == stamped.id }).take(MAX_REMINDERS)
    saveStoreLocked(current.copy(reminders = updated))
  }

  fun toggleReminder(reminderId: String, nowMs: Long = System.currentTimeMillis()): AssistantVaultStore = synchronized(repoLock) {
    val current = loadRawFullStoreLocked()
    val updated = current.reminders.map { r ->
      if (r.id == reminderId && !r.deleted) r.copy(enabled = !r.enabled, updatedAtMs = maxOf(r.updatedAtMs + 1L, nowMs)) else r
    }
    saveStoreLocked(current.copy(reminders = updated))
  }

  fun deleteReminder(reminderId: String, nowMs: Long = System.currentTimeMillis()): AssistantVaultStore = synchronized(repoLock) {
    val current = loadRawFullStoreLocked()
    val updated = current.reminders.map { r ->
      if (r.id == reminderId) r.copy(deleted = true, enabled = false, updatedAtMs = maxOf(r.updatedAtMs + 1L, nowMs)) else r
    }
    saveStoreLocked(current.copy(reminders = updated))
  }

  fun addQuickNote(note: QuickNoteItem, nowMs: Long = System.currentTimeMillis()): AssistantVaultStore = synchronized(repoLock) {
    val current = loadRawFullStoreLocked()
    val created = if (note.createdAtMs > 0L) note.createdAtMs else nowMs
    val stamped = note.copy(
      createdAtMs = created,
      updatedAtMs = maxOf(note.updatedAtMs, maxOf(created, nowMs)),
      deleted = false
    )
    val updated = (listOf(stamped) + current.quickNotes.filterNot { it.id == stamped.id }).take(MAX_QUICK_NOTES)
    saveStoreLocked(current.copy(quickNotes = updated))
  }

  fun toggleQuickNotePin(noteId: String, nowMs: Long = System.currentTimeMillis()): AssistantVaultStore = synchronized(repoLock) {
    val current = loadRawFullStoreLocked()
    val updated = current.quickNotes.map { n ->
      if (n.id == noteId && !n.deleted) n.copy(pinned = !n.pinned, updatedAtMs = maxOf(n.updatedAtMs + 1L, nowMs)) else n
    }
    saveStoreLocked(current.copy(quickNotes = updated))
  }

  fun deleteQuickNote(noteId: String, nowMs: Long = System.currentTimeMillis()): AssistantVaultStore = synchronized(repoLock) {
    val current = loadRawFullStoreLocked()
    val updated = current.quickNotes.map { n ->
      if (n.id == noteId) n.copy(deleted = true, pinned = false, updatedAtMs = maxOf(n.updatedAtMs + 1L, nowMs)) else n
    }
    saveStoreLocked(current.copy(quickNotes = updated))
  }

  internal fun exportForSyncLocked(limit: Int = SYNC_WINDOW_LIMIT): AssistantVaultStore {
    val full = loadRawFullStoreLocked()
    return AssistantVaultStore(
      reminders = full.reminders
        .sortedWith(compareByDescending<CompanionReminder> { it.updatedAtMs }.thenByDescending { it.dueAtMs }.thenBy { it.id })
        .take(limit),
      quickNotes = full.quickNotes
        .sortedWith(compareByDescending<QuickNoteItem> { it.updatedAtMs }.thenByDescending { it.pinned }.thenBy { it.id })
        .take(limit)
    )
  }

  internal fun prepareMergeFromSyncLocked(
    syncedReminders: List<CompanionReminder>,
    syncedNotes: List<QuickNoteItem>
  ): Pair<AssistantVaultStore, String> {
    val current = loadRawFullStoreLocked()
    val mergedReminders = com.joyfulpascal.companion.sync.LanSyncMergeEngine.mergeReminders(
      current.reminders,
      syncedReminders,
      maxItems = MAX_REMINDERS
    )
    val mergedNotes = com.joyfulpascal.companion.sync.LanSyncMergeEngine.mergeQuickNotes(
      current.quickNotes,
      syncedNotes,
      maxItems = MAX_QUICK_NOTES
    )
    val sanitized = sanitizeStore(AssistantVaultStore(reminders = mergedReminders, quickNotes = mergedNotes))
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(sanitized))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for AssistantVaultStore")
    return sanitized to encrypted
  }

  internal fun mergeFromSyncLocked(
    syncedReminders: List<CompanionReminder>,
    syncedNotes: List<QuickNoteItem>
  ): AssistantVaultStore {
    val current = loadRawFullStoreLocked()
    val mergedReminders = com.joyfulpascal.companion.sync.LanSyncMergeEngine.mergeReminders(
      current.reminders,
      syncedReminders,
      maxItems = MAX_REMINDERS
    )
    val mergedNotes = com.joyfulpascal.companion.sync.LanSyncMergeEngine.mergeQuickNotes(
      current.quickNotes,
      syncedNotes,
      maxItems = MAX_QUICK_NOTES
    )
    return saveStoreLocked(AssistantVaultStore(reminders = mergedReminders, quickNotes = mergedNotes))
  }
}

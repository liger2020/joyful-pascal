using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Pre-write file snapshot captured before an approved ReadWrite MCP/Assistant mutation.
    /// </summary>
    public sealed class FilePreWriteSnapshot
    {
        public string CanonicalPath { get; }
        public bool Existed { get; }
        public long ByteLength { get; }
        public string Sha256Hex { get; }
        public string ContentSnapshotBase64 { get; }

        public FilePreWriteSnapshot(
            string canonicalPath,
            bool existed,
            long byteLength,
            string sha256Hex,
            string contentSnapshotBase64 = null)
        {
            CanonicalPath = canonicalPath ?? string.Empty;
            Existed = existed;
            ByteLength = Math.Max(0L, byteLength);
            Sha256Hex = sha256Hex ?? string.Empty;
            ContentSnapshotBase64 = contentSnapshotBase64 ?? string.Empty;
        }
    }

    /// <summary>
    /// Persisted DPAPI-backed reversible action journal for Local MCP 2.0 &amp; Personal Assistant ReadWrite actions.
    /// Verifies path canonicalization, zero reparse points, and exact SHA-256 post-write precondition match
    /// before rolling back files so external user edits are never clobbered.
    /// Registered via CompanionContext.RegisterService (keeps DesktopCompanionApp.Modules.Count == 15).
    /// </summary>
    public sealed class McpActionUndoJournal
    {
        public const int MaxEntries = 32;
        public const int MaxFileUndoBytes = 262_144; // 256 KB

        private readonly object _gate = new object();
        private readonly ICompanionStorage _storage;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private ReminderAndTodoController _reminderController;
        private Func<string, bool> _cancelTimerCallback;
        private Func<int> _pendingCountProvider;

        public McpActionUndoJournal(
            ICompanionStorage storage,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            ReminderAndTodoController reminderController = null)
        {
            _storage = storage;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _reminderController = reminderController;
        }

        public void BindRuntimeHandlers(
            ReminderAndTodoController reminderController,
            Func<string, bool> cancelTimerCallback = null,
            Func<int> pendingCountProvider = null)
        {
            lock (_gate)
            {
                if (reminderController != null) _reminderController = reminderController;
                if (cancelTimerCallback != null) _cancelTimerCallback = cancelTimerCallback;
                if (pendingCountProvider != null) _pendingCountProvider = pendingCountProvider;
            }
        }

        public static string ComputeSha256Hex(byte[] bytes)
        {
            if (bytes == null) return string.Empty;
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(bytes);
            var sb = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++)
            {
                sb.Append(hash[i].ToString("x2"));
            }
            return sb.ToString();
        }

        public static FilePreWriteSnapshot CaptureFilePreWrite(string targetPath, bool includeFullContentSnapshot = false)
        {
            if (!TryValidateSafeFilePath(targetPath, out string canonical, out _))
            {
                return null;
            }

            if (!File.Exists(canonical))
            {
                return new FilePreWriteSnapshot(canonical, existed: false, byteLength: 0L, sha256Hex: string.Empty);
            }

            var info = new FileInfo(canonical);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > MaxFileUndoBytes)
            {
                return null;
            }

            byte[] existingBytes = File.ReadAllBytes(canonical);
            string hash = ComputeSha256Hex(existingBytes);
            string snapB64 = includeFullContentSnapshot ? Convert.ToBase64String(existingBytes) : string.Empty;
            return new FilePreWriteSnapshot(canonical, existed: true, byteLength: existingBytes.LongLength, sha256Hex: hash, contentSnapshotBase64: snapB64);
        }

        public McpUndoJournalEntryDto RecordFileWrite(
            string toolName,
            string actionKind,
            FilePreWriteSnapshot preWrite,
            string summary,
            string appendedPayloadPreview,
            McpTaintContext taint = null,
            string recordId = null)
        {
            if (preWrite == null || string.IsNullOrWhiteSpace(preWrite.CanonicalPath)) return null;

            string postHash = string.Empty;
            if (File.Exists(preWrite.CanonicalPath))
            {
                var info = new FileInfo(preWrite.CanonicalPath);
                if ((info.Attributes & FileAttributes.ReparsePoint) == 0 && info.Length <= MaxFileUndoBytes)
                {
                    postHash = ComputeSha256Hex(File.ReadAllBytes(preWrite.CanonicalPath));
                }
            }

            var entry = new McpUndoJournalEntryDto
            {
                entryId = "undo_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                timestampMs = _clock.UtcNowMs,
                toolName = toolName ?? string.Empty,
                actionKind = actionKind ?? McpUndoActionKinds.AppendMarkdownNote,
                targetPath = preWrite.CanonicalPath,
                recordId = recordId ?? string.Empty,
                summary = summary ?? string.Empty,
                taintLabel = taint != null ? taint.ToAuditLabel() : string.Empty,
                preWriteByteLength = preWrite.ByteLength,
                preWriteFileExisted = preWrite.Existed,
                preWriteSha256 = preWrite.Sha256Hex,
                postWriteSha256 = postHash,
                preWriteSnapshotBase64 = preWrite.ContentSnapshotBase64,
                appendedPayloadPreview = appendedPayloadPreview ?? string.Empty,
                rolledBack = false,
                rolledBackAtMs = 0L
            };

            PersistEntry(entry);
            return entry.Clone();
        }

        public McpUndoJournalEntryDto RecordRecordCreation(
            string toolName,
            string actionKind,
            string recordId,
            string summary,
            McpTaintContext taint = null)
        {
            if (string.IsNullOrWhiteSpace(recordId)) return null;

            var entry = new McpUndoJournalEntryDto
            {
                entryId = "undo_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                timestampMs = _clock.UtcNowMs,
                toolName = toolName ?? string.Empty,
                actionKind = actionKind ?? McpUndoActionKinds.CreateReminder,
                targetPath = string.Empty,
                recordId = recordId.Trim(),
                summary = summary ?? string.Empty,
                taintLabel = taint != null ? taint.ToAuditLabel() : string.Empty,
                rolledBack = false,
                rolledBackAtMs = 0L
            };

            PersistEntry(entry);
            return entry.Clone();
        }

        public IReadOnlyList<McpUndoJournalEntryDto> GetRecentEntries(int maxCount = 12)
        {
            if (_storage == null) return Array.Empty<McpUndoJournalEntryDto>();
            lock (_gate)
            {
                McpBridgeStoreDto store = _storage.LoadMcpStore();
                if (store?.undoJournal == null || store.undoJournal.Count == 0)
                {
                    return Array.Empty<McpUndoJournalEntryDto>();
                }

                int take = Math.Min(Math.Max(1, maxCount), store.undoJournal.Count);
                var result = new List<McpUndoJournalEntryDto>(take);
                for (int i = store.undoJournal.Count - 1; i >= store.undoJournal.Count - take; i--)
                {
                    result.Add(store.undoJournal[i].Clone());
                }
                return result;
            }
        }

        public McpUndoResult UndoLastActive()
        {
            if (_storage == null)
            {
                return new McpUndoResult(false, string.Empty, "Storage unavailable for undo.");
            }

            string targetId = string.Empty;
            lock (_gate)
            {
                McpBridgeStoreDto store = _storage.LoadMcpStore();
                if (store?.undoJournal != null)
                {
                    for (int i = store.undoJournal.Count - 1; i >= 0; i--)
                    {
                        if (store.undoJournal[i] != null && !store.undoJournal[i].rolledBack)
                        {
                            targetId = store.undoJournal[i].entryId;
                            break;
                        }
                    }
                }
            }

            if (string.IsNullOrEmpty(targetId))
            {
                return new McpUndoResult(false, string.Empty, "No undoable actions remain in the journal.");
            }

            return RollbackEntry(targetId);
        }

        public McpUndoResult RollbackEntry(string entryId)
        {
            if (string.IsNullOrWhiteSpace(entryId) || _storage == null)
            {
                return new McpUndoResult(false, entryId, "Invalid undo entry identifier.");
            }

            string cleanId = entryId.Trim();
            McpUndoResult result;
            int auditCount = 0;

            lock (_gate)
            {
                McpBridgeStoreDto store = _storage.LoadMcpStore();
                McpUndoJournalEntryDto entry = null;
                if (store?.undoJournal != null)
                {
                    for (int i = 0; i < store.undoJournal.Count; i++)
                    {
                        if (store.undoJournal[i] != null &&
                            string.Equals(store.undoJournal[i].entryId, cleanId, StringComparison.Ordinal))
                        {
                            entry = store.undoJournal[i];
                            break;
                        }
                    }
                }

                if (entry == null)
                {
                    return new McpUndoResult(false, cleanId, "Undo entry not found.");
                }

                if (entry.rolledBack)
                {
                    return new McpUndoResult(false, cleanId, "Action was already undone.");
                }

                result = ExecuteRollbackLocked(entry);
                if (result.Success)
                {
                    long rolledAt = _clock.UtcNowMs;
                    string entryToolName = entry.toolName;
                    string entryTaint = entry.taintLabel ?? string.Empty;
                    string resSummary = result.Summary;
                    UpdateMcpStoreAtomic(s =>
                    {
                        if (s.undoJournal != null)
                        {
                            for (int i = 0; i < s.undoJournal.Count; i++)
                            {
                                if (s.undoJournal[i] != null &&
                                    string.Equals(s.undoJournal[i].entryId, cleanId, StringComparison.Ordinal))
                                {
                                    s.undoJournal[i].rolledBack = true;
                                    s.undoJournal[i].rolledBackAtMs = rolledAt;
                                    s.undoJournal[i].preWriteSnapshotBase64 = string.Empty;
                                    break;
                                }
                            }
                        }
                        s.auditLog.Add(new McpAuditEntryDto
                        {
                            timestampMs = rolledAt,
                            toolName = entryToolName,
                            scope = "ReadWrite",
                            decision = "Undone",
                            summary = resSummary,
                            taintLabel = entryTaint
                        });
                        auditCount = s.auditLog.Count;
                    });
                }
            }

            if (result.Success)
            {
                int pending = _pendingCountProvider != null ? _pendingCountProvider() : 0;
                _eventBus?.Publish(new McpBridgeStateChangedEvent(pending, auditCount));
            }
            return result;
        }

        private McpUndoResult ExecuteRollbackLocked(McpUndoJournalEntryDto entry)
        {
            switch (entry.actionKind)
            {
                case McpUndoActionKinds.AppendMarkdownNote:
                    return RollbackMarkdownAppend(entry);

                case McpUndoActionKinds.AppendCalendarIcs:
                    return RollbackSnapshotFile(entry, requiredExtension: ".ics");

                case McpUndoActionKinds.CreateReminder:
                {
                    if (_reminderController == null)
                    {
                        return new McpUndoResult(false, entry.entryId, "Reminder controller unavailable for undo.");
                    }
                    bool deleted = _reminderController.DeleteReminder(entry.recordId);
                    return deleted
                        ? new McpUndoResult(true, entry.entryId, $"Undid reminder: {entry.summary}")
                        : new McpUndoResult(false, entry.entryId, "Reminder was already deleted or not found.");
                }

                case McpUndoActionKinds.SaveQuickNote:
                {
                    bool deletedVault = !string.IsNullOrEmpty(entry.recordId) && _storage.DeleteQuickNote(entry.recordId);
                    bool fileReverted = false;
                    string fileSummary = string.Empty;
                    if (!string.IsNullOrEmpty(entry.targetPath))
                    {
                        McpUndoResult fileRes = RollbackMarkdownAppend(entry);
                        fileReverted = fileRes.Success;
                        fileSummary = fileRes.Summary;
                        if (!fileReverted && !deletedVault)
                        {
                            return fileRes;
                        }
                    }

                    if (deletedVault && fileReverted)
                    {
                        return new McpUndoResult(true, entry.entryId, "Undid quick note and reverted markdown append.");
                    }
                    if (deletedVault)
                    {
                        return new McpUndoResult(true, entry.entryId, "Undid quick note from encrypted vault.");
                    }
                    if (fileReverted)
                    {
                        return new McpUndoResult(true, entry.entryId, $"Reverted quick note markdown file ({fileSummary}).");
                    }
                    return new McpUndoResult(false, entry.entryId, "Quick note was already deleted or not found.");
                }

                case McpUndoActionKinds.StartTimer:
                {
                    bool cancelled = _cancelTimerCallback != null && _cancelTimerCallback(entry.recordId);
                    return cancelled
                        ? new McpUndoResult(true, entry.entryId, $"Cancelled timer: {entry.summary}")
                        : new McpUndoResult(false, entry.entryId, "Timer already completed or was dismissed.");
                }

                default:
                    return new McpUndoResult(false, entry.entryId, $"Unsupported undo action kind '{entry.actionKind}'.");
            }
        }

        private McpUndoResult RollbackMarkdownAppend(McpUndoJournalEntryDto entry)
        {
            if (!TryValidateSafeFilePath(entry.targetPath, out string canonical, out string pathErr))
            {
                return new McpUndoResult(false, entry.entryId, $"Blocked undo path: {pathErr}");
            }

            if (!IsPathWithinApprovedNotesRoots(canonical))
            {
                return new McpUndoResult(false, entry.entryId, "Undo refused: target note is outside approved MCP notes directories.");
            }

            string ext = Path.GetExtension(canonical).ToLowerInvariant();
            if (ext != ".md" && ext != ".txt")
            {
                return new McpUndoResult(false, entry.entryId, "Undo blocked: target is not a .md or .txt note.");
            }

            try
            {
                if (!File.Exists(canonical))
                {
                    return new McpUndoResult(false, entry.entryId, "Target note file no longer exists.");
                }

                var info = new FileInfo(canonical);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || ManagedPdfTextExtractor.HasReparsePointInPath(canonical))
                {
                    return new McpUndoResult(false, entry.entryId, "Undo blocked: symbolic links and junctions are not permitted.");
                }

                if (info.Length > MaxFileUndoBytes)
                {
                    return new McpUndoResult(false, entry.entryId, $"Undo blocked: file exceeds {MaxFileUndoBytes} bytes safety limit.");
                }

                byte[] currentBytes = File.ReadAllBytes(canonical);
                string currentHash = ComputeSha256Hex(currentBytes);
                if (string.IsNullOrEmpty(entry.postWriteSha256) ||
                    !string.Equals(currentHash, entry.postWriteSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return new McpUndoResult(false, entry.entryId, "Undo refused: file was modified externally after write.");
                }

                if (!entry.preWriteFileExisted)
                {
                    if (ManagedPdfTextExtractor.HasReparsePointInPath(canonical))
                    {
                        return new McpUndoResult(false, entry.entryId, "Undo blocked: target became a reparse point.");
                    }
                    File.Delete(canonical);
                    return new McpUndoResult(true, entry.entryId, $"Deleted newly created note {Path.GetFileName(canonical)}.");
                }

                if (entry.preWriteByteLength < 0 || entry.preWriteByteLength > currentBytes.LongLength)
                {
                    return new McpUndoResult(false, entry.entryId, "Undo refused: recorded pre-write offset is inconsistent.");
                }

                byte[] restored = new byte[entry.preWriteByteLength];
                if (entry.preWriteByteLength > 0)
                {
                    Buffer.BlockCopy(currentBytes, 0, restored, 0, (int)entry.preWriteByteLength);
                }

                string restoredHash = ComputeSha256Hex(restored);
                if (string.IsNullOrEmpty(entry.preWriteSha256) ||
                    !string.Equals(restoredHash, entry.preWriteSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return new McpUndoResult(false, entry.entryId, "Undo refused: pre-write SHA-256 verification failed.");
                }

                if (ManagedPdfTextExtractor.HasReparsePointInPath(canonical))
                {
                    return new McpUndoResult(false, entry.entryId, "Undo blocked: target became a reparse point.");
                }
                WriteBytesAtomic(canonical, restored);
                return new McpUndoResult(true, entry.entryId, $"Reverted append to {Path.GetFileName(canonical)}.");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new McpUndoResult(false, entry.entryId, $"Undo I/O error: {ex.Message}");
            }
        }

        private McpUndoResult RollbackSnapshotFile(McpUndoJournalEntryDto entry, string requiredExtension)
        {
            if (!TryValidateSafeFilePath(entry.targetPath, out string canonical, out string pathErr))
            {
                return new McpUndoResult(false, entry.entryId, $"Blocked undo path: {pathErr}");
            }

            if (!IsPathApprovedCalendarTarget(canonical))
            {
                return new McpUndoResult(false, entry.entryId, "Undo refused: target calendar is outside approved MCP calendar path.");
            }

            if (!string.Equals(Path.GetExtension(canonical), requiredExtension, StringComparison.OrdinalIgnoreCase))
            {
                return new McpUndoResult(false, entry.entryId, $"Undo blocked: expected {requiredExtension} file.");
            }

            try
            {
                if (!File.Exists(canonical))
                {
                    return new McpUndoResult(false, entry.entryId, "Target file no longer exists.");
                }

                var info = new FileInfo(canonical);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    ManagedPdfTextExtractor.HasReparsePointInPath(canonical) ||
                    info.Length > MaxFileUndoBytes)
                {
                    return new McpUndoResult(false, entry.entryId, "Undo blocked by symlink or size limit.");
                }

                byte[] currentBytes = File.ReadAllBytes(canonical);
                string currentHash = ComputeSha256Hex(currentBytes);
                if (string.IsNullOrEmpty(entry.postWriteSha256) ||
                    !string.Equals(currentHash, entry.postWriteSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return new McpUndoResult(false, entry.entryId, "Undo refused: calendar file was modified externally after write.");
                }

                if (!entry.preWriteFileExisted)
                {
                    if (ManagedPdfTextExtractor.HasReparsePointInPath(canonical))
                    {
                        return new McpUndoResult(false, entry.entryId, "Undo blocked: target became a reparse point.");
                    }
                    File.Delete(canonical);
                    return new McpUndoResult(true, entry.entryId, $"Removed newly created {Path.GetFileName(canonical)}.");
                }

                if (string.IsNullOrWhiteSpace(entry.preWriteSnapshotBase64))
                {
                    return new McpUndoResult(false, entry.entryId, "Undo unavailable: file exceeded snapshot size cap.");
                }

                byte[] restored;
                try
                {
                    restored = Convert.FromBase64String(entry.preWriteSnapshotBase64);
                }
                catch (FormatException)
                {
                    return new McpUndoResult(false, entry.entryId, "Undo failed: corrupt snapshot payload.");
                }

                string restoredHash = ComputeSha256Hex(restored);
                if (!string.Equals(restoredHash, entry.preWriteSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return new McpUndoResult(false, entry.entryId, "Undo refused: pre-write SHA-256 verification failed.");
                }

                if (ManagedPdfTextExtractor.HasReparsePointInPath(canonical))
                {
                    return new McpUndoResult(false, entry.entryId, "Undo blocked: target became a reparse point.");
                }
                WriteBytesAtomic(canonical, restored);
                return new McpUndoResult(true, entry.entryId, $"Restored {Path.GetFileName(canonical)} before event append.");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new McpUndoResult(false, entry.entryId, $"Undo I/O error: {ex.Message}");
            }
        }

        private bool IsPathWithinApprovedNotesRoots(string canonicalFilePath)
        {
            if (_storage == null || string.IsNullOrWhiteSpace(canonicalFilePath)) return false;
            DesktopSettingsDto ds = _storage.LoadDesktopSettings();
            if (ds != null && !string.IsNullOrWhiteSpace(ds.mcpStudyNotesDir) &&
                IsDescendantOfApprovedDir(canonicalFilePath, ds.mcpStudyNotesDir))
            {
                return true;
            }
            string storageDir = _storage.StorageDirectory;
            if (!string.IsNullOrWhiteSpace(storageDir) &&
                IsDescendantOfApprovedDir(canonicalFilePath, Path.Combine(storageDir, "QuickNotes")))
            {
                return true;
            }
            return false;
        }

        private bool IsPathApprovedCalendarTarget(string canonicalFilePath)
        {
            if (_storage == null || string.IsNullOrWhiteSpace(canonicalFilePath)) return false;
            DesktopSettingsDto ds = _storage.LoadDesktopSettings();
            if (ds != null && !string.IsNullOrWhiteSpace(ds.mcpCalendarIcsPath) &&
                TryValidateSafeFilePath(ds.mcpCalendarIcsPath, out string approvedIcs, out _) &&
                string.Equals(canonicalFilePath, approvedIcs, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string storageDir = _storage.StorageDirectory;
            if (!string.IsNullOrWhiteSpace(storageDir) &&
                TryValidateSafeFilePath(Path.Combine(storageDir, "assistant_calendar.ics"), out string fallbackIcs, out _) &&
                string.Equals(canonicalFilePath, fallbackIcs, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private static bool IsDescendantOfApprovedDir(string canonicalFile, string rawRootDir)
        {
            if (string.IsNullOrWhiteSpace(rawRootDir)) return false;
            string trimmed = rawRootDir.Trim();
            if (trimmed.Contains("..", StringComparison.Ordinal) || PathSecurityHelper.IsUncOrDevicePath(trimmed))
            {
                return false;
            }
            try
            {
                string canonicalRoot = Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (ManagedPdfTextExtractor.HasReparsePointInPath(canonicalRoot)) return false;
                string rootPrefix = canonicalRoot + Path.DirectorySeparatorChar;
                return canonicalFile.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void UpdateMcpStoreAtomic(Action<McpBridgeStoreDto> mutator)
        {
            if (_storage == null || mutator == null) return;
            if (_storage is IMcpStoreAtomicUpdater atomic)
            {
                atomic.UpdateMcpStore(mutator);
                return;
            }
            McpBridgeStoreDto store = _storage.LoadMcpStore();
            mutator(store);
            _storage.SaveMcpStore(store);
        }

        private void PersistEntry(McpUndoJournalEntryDto entry)
        {
            if (_storage == null || entry == null) return;
            int auditCount = 0;
            lock (_gate)
            {
                UpdateMcpStoreAtomic(store =>
                {
                    store.undoJournal.Add(entry.Clone());
                    if (store.undoJournal.Count > MaxEntries)
                    {
                        store.undoJournal.RemoveRange(0, store.undoJournal.Count - MaxEntries);
                    }
                    auditCount = store.auditLog.Count;
                });
            }
            int pending = _pendingCountProvider != null ? _pendingCountProvider() : 0;
            _eventBus?.Publish(new McpBridgeStateChangedEvent(pending, auditCount));
        }

        private static bool TryValidateSafeFilePath(string rawPath, out string canonical, out string error)
        {
            canonical = string.Empty;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                error = "Empty path.";
                return false;
            }

            string trimmed = rawPath.Trim();
            if (trimmed.Contains("..", StringComparison.Ordinal))
            {
                error = "Path traversal is blocked.";
                return false;
            }
            if (PathSecurityHelper.IsUncOrDevicePath(trimmed))
            {
                error = "UNC and Windows device paths are blocked.";
                return false;
            }

            try
            {
                canonical = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }

            string parent = Path.GetDirectoryName(canonical);
            if (string.IsNullOrWhiteSpace(parent) ||
                ManagedPdfTextExtractor.HasReparsePointInPath(parent) ||
                (File.Exists(canonical) && ManagedPdfTextExtractor.HasReparsePointInPath(canonical)))
            {
                error = "Symbolic links and junctions are blocked.";
                return false;
            }

            return true;
        }

        private static void WriteBytesAtomic(string canonicalPath, byte[] data)
        {
            string tempPath = canonicalPath + ".undo.tmp." + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    fs.Write(data, 0, data.Length);
                    fs.Flush(flushToDisk: true);
                }

                const int MaxAttempts = 5;
                for (int attempt = 1; attempt <= MaxAttempts; attempt++)
                {
                    try
                    {
                        if (File.Exists(canonicalPath))
                        {
                            File.Replace(tempPath, canonicalPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                        }
                        else
                        {
                            File.Move(tempPath, canonicalPath);
                        }
                        return;
                    }
                    catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < MaxAttempts)
                    {
                        System.Threading.Thread.Sleep(20 * attempt);
                    }
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    SafeExecution.TryBestEffort(() => File.Delete(tempPath));
                }
            }
        }
    }
}

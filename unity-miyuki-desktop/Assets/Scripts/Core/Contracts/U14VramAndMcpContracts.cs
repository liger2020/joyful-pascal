using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Deterministic GPU VRAM budget profile controlling Slot 1/2/3 allocation and burst parking.
    /// </summary>
    public enum VramProfileKind
    {
        Auto = 0,
        Desktop12Gb = 1,
        Laptop8Gb = 2,
        Longevity6Gb = 3
    }

    public enum VramSlotKind
    {
        RenderReserve = 1,
        UnifiedBrain = 2,
        TransientBurst = 3
    }

    public enum VramLeasePriority
    {
        Background = 0,
        Low = 10,
        Normal = 20,
        High = 30,
        Interactive = 40
    }

    /// <summary>
    /// Immutable specification of a VRAM budget profile matching tests/golden/u14_vram_mcp_taint_vectors.json.
    /// </summary>
    public sealed class VramProfileSpec
    {
        public VramProfileKind ProfileKind { get; }
        public string ConfigKey { get; }
        public string DisplayLabel { get; }
        public float TotalVramGb { get; }
        public float Slot1RenderReserveGb { get; }
        public float Slot2BrainBudgetGb { get; }
        public float Slot3BurstBudgetGb { get; }
        public bool ParkSlot2OnBurst { get; }
        public int DefaultContextLength { get; }
        public int PinnedRamKvCacheBudgetMb { get; }

        public VramProfileSpec(
            VramProfileKind profileKind,
            string configKey,
            string displayLabel,
            float totalVramGb,
            float slot1RenderReserveGb,
            float slot2BrainBudgetGb,
            float slot3BurstBudgetGb,
            bool parkSlot2OnBurst,
            int defaultContextLength,
            int pinnedRamKvCacheBudgetMb)
        {
            ProfileKind = profileKind;
            ConfigKey = configKey;
            DisplayLabel = displayLabel;
            TotalVramGb = totalVramGb;
            Slot1RenderReserveGb = slot1RenderReserveGb;
            Slot2BrainBudgetGb = slot2BrainBudgetGb;
            Slot3BurstBudgetGb = slot3BurstBudgetGb;
            ParkSlot2OnBurst = parkSlot2OnBurst;
            DefaultContextLength = defaultContextLength;
            PinnedRamKvCacheBudgetMb = pinnedRamKvCacheBudgetMb;
        }
    }

    public static class VramProfileCatalog
    {
        public static readonly VramProfileSpec Desktop12Gb = new VramProfileSpec(
            VramProfileKind.Desktop12Gb,
            "12GB_Desktop",
            "12 GB Desktop (Concurrent Burst)",
            totalVramGb: 12.0f,
            slot1RenderReserveGb: 2.4f,
            slot2BrainBudgetGb: 4.5f,
            slot3BurstBudgetGb: 2.8f,
            parkSlot2OnBurst: false,
            defaultContextLength: 8192,
            pinnedRamKvCacheBudgetMb: 2048);

        public static readonly VramProfileSpec Laptop8Gb = new VramProfileSpec(
            VramProfileKind.Laptop8Gb,
            "8GB_Laptop",
            "8 GB Laptop (Park Brain on Burst)",
            totalVramGb: 8.0f,
            slot1RenderReserveGb: 1.8f,
            slot2BrainBudgetGb: 2.8f,
            slot3BurstBudgetGb: 2.6f,
            parkSlot2OnBurst: true,
            defaultContextLength: 4096,
            pinnedRamKvCacheBudgetMb: 1536);

        public static readonly VramProfileSpec Longevity6Gb = new VramProfileSpec(
            VramProfileKind.Longevity6Gb,
            "6GB_Longevity",
            "6 GB Longevity (Strict Park)",
            totalVramGb: 6.0f,
            slot1RenderReserveGb: 1.3f,
            slot2BrainBudgetGb: 1.8f,
            slot3BurstBudgetGb: 1.2f,
            parkSlot2OnBurst: true,
            defaultContextLength: 2048,
            pinnedRamKvCacheBudgetMb: 1024);

        public static VramProfileKind ParseConfigString(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return VramProfileKind.Auto;
            string n = raw.Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("_", "");
            return n switch
            {
                "12gbdesktop" or "desktop12gb" or "12gb" => VramProfileKind.Desktop12Gb,
                "8gblaptop" or "laptop8gb" or "8gb" => VramProfileKind.Laptop8Gb,
                "6gblongevity" or "longevity6gb" or "6gb" => VramProfileKind.Longevity6Gb,
                _ => VramProfileKind.Auto
            };
        }

        public static string ToConfigString(VramProfileKind kind) => kind switch
        {
            VramProfileKind.Desktop12Gb => "12GB_Desktop",
            VramProfileKind.Laptop8Gb => "8GB_Laptop",
            VramProfileKind.Longevity6Gb => "6GB_Longevity",
            _ => "Auto"
        };

        public static VramProfileSpec ResolveSpec(VramProfileKind configured, int detectedSystemVramMb = 0)
        {
            if (configured == VramProfileKind.Desktop12Gb) return Desktop12Gb;
            if (configured == VramProfileKind.Laptop8Gb) return Laptop8Gb;
            if (configured == VramProfileKind.Longevity6Gb) return Longevity6Gb;

            if (detectedSystemVramMb <= 0 || detectedSystemVramMb >= 10240) return Desktop12Gb;
            if (detectedSystemVramMb >= 7168) return Laptop8Gb;
            return Longevity6Gb;
        }

        public static int ResolvePersonaLlamaCppSlotId(string personaCacheSlotId)
        {
            if (string.IsNullOrWhiteSpace(personaCacheSlotId)) return 0;
            return personaCacheSlotId.Trim().ToLowerInvariant() switch
            {
                "debate" => 1,
                "study" => 2,
                "watch_along" => 3,
                "memory" => 4,
                "tactile" => 5,
                _ => 0
            };
        }

        public static string ComputeStablePrefixHash(string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return string.Empty;
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(prefix));
            var sb = new StringBuilder(16);
            for (int i = 0; i < 8 && i < hash.Length; i++)
            {
                sb.Append(hash[i].ToString("x2"));
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Optional model load tuning options passed safely via ArgumentList to lms.exe or llama.cpp.
    /// </summary>
    public sealed class VramLoadOptions
    {
        public int ContextLength { get; set; }
        public float GpuOffloadRatio { get; set; } = -1f;
        public KvCacheQuantMode KvQuantMode { get; set; } = KvCacheQuantMode.Auto;
        public bool FlashAttention { get; set; }
        public int KeepAliveSeconds { get; set; }
    }

    /// <summary>
    /// Secondary interface implemented by <c>LmStudioProcessManager</c> for VRAM unload &amp; tuned loads
    /// without breaking existing <see cref="ILmStudioProcessManager"/> test mocks.
    /// </summary>
    public interface ILmStudioVramControl
    {
        Task<LmStudioConnectResult> StartServerAndLoadModelAsync(
            string preferredModelId,
            VramLoadOptions loadOptions,
            CancellationToken ct = default);

        Task<LmStudioConnectResult> UnloadModelAsync(
            string modelId = null,
            CancellationToken ct = default);
    }

    public sealed class VramSlotOccupancy
    {
        public VramSlotKind SlotKind { get; }
        public bool IsOccupied { get; }
        public string OwnerTag { get; }
        public string ModelId { get; }
        public float EstimatedGb { get; }
        public string PersonaCacheSlotId { get; }
        public bool IsParkedInHostRam { get; }
        public string PrefixHashHex { get; }
        public long AcquiredAtMs { get; }

        public VramSlotOccupancy(
            VramSlotKind slotKind,
            bool isOccupied,
            string ownerTag,
            string modelId,
            float estimatedGb,
            string personaCacheSlotId = null,
            bool isParkedInHostRam = false,
            string prefixHashHex = null,
            long acquiredAtMs = 0L)
        {
            SlotKind = slotKind;
            IsOccupied = isOccupied;
            OwnerTag = ownerTag ?? string.Empty;
            ModelId = modelId ?? string.Empty;
            EstimatedGb = Math.Max(0f, estimatedGb);
            PersonaCacheSlotId = personaCacheSlotId ?? string.Empty;
            IsParkedInHostRam = isParkedInHostRam;
            PrefixHashHex = prefixHashHex ?? string.Empty;
            AcquiredAtMs = acquiredAtMs;
        }
    }

    public sealed class VramBudgetSnapshot
    {
        public VramProfileKind ConfiguredProfile { get; }
        public VramProfileSpec ActiveProfile { get; }
        public VramSlotOccupancy Slot1 { get; }
        public VramSlotOccupancy Slot2 { get; }
        public VramSlotOccupancy Slot3 { get; }
        public int QueuedBrainWaiters { get; }
        public int QueuedBurstWaiters { get; }
        public bool PromptPrefixCacheEnabled { get; }
        public int WarmPrefixSlotCount { get; }
        public int PrefixCacheHitCount { get; }
        public int PrefixCacheMissCount { get; }
        public int ParkReloadCount { get; }
        public float TotalAllocatedGb { get; }
        public string LastStatusNote { get; }

        public VramBudgetSnapshot(
            VramProfileKind configuredProfile,
            VramProfileSpec activeProfile,
            VramSlotOccupancy slot1,
            VramSlotOccupancy slot2,
            VramSlotOccupancy slot3,
            int queuedBrainWaiters,
            int queuedBurstWaiters,
            bool promptPrefixCacheEnabled,
            int warmPrefixSlotCount,
            int prefixCacheHitCount,
            int prefixCacheMissCount,
            int parkReloadCount,
            string lastStatusNote)
        {
            ConfiguredProfile = configuredProfile;
            ActiveProfile = activeProfile;
            Slot1 = slot1;
            Slot2 = slot2;
            Slot3 = slot3;
            QueuedBrainWaiters = Math.Max(0, queuedBrainWaiters);
            QueuedBurstWaiters = Math.Max(0, queuedBurstWaiters);
            PromptPrefixCacheEnabled = promptPrefixCacheEnabled;
            WarmPrefixSlotCount = Math.Max(0, warmPrefixSlotCount);
            PrefixCacheHitCount = Math.Max(0, prefixCacheHitCount);
            PrefixCacheMissCount = Math.Max(0, prefixCacheMissCount);
            ParkReloadCount = Math.Max(0, parkReloadCount);
            TotalAllocatedGb = (slot1?.EstimatedGb ?? 0f) + (slot2?.EstimatedGb ?? 0f) + (slot3?.EstimatedGb ?? 0f);
            LastStatusNote = lastStatusNote ?? string.Empty;
        }
    }

    public interface IVramLease : IDisposable
    {
        string LeaseId { get; }
        VramSlotKind SlotKind { get; }
        string OwnerTag { get; }
        string ModelId { get; }
        float EstimatedGb { get; }
        VramLeasePriority Priority { get; }
        bool WasPrefixCacheHit { get; }
        bool WasReloadedFromHostRam { get; }
        bool IsReleased { get; }
        void Release();
    }

    public interface IGpuVramBudgetScheduler : IDisposable
    {
        VramProfileKind ConfiguredProfile { get; }
        VramProfileSpec ActiveProfile { get; }
        bool PromptPrefixCacheEnabled { get; set; }

        void ConfigureProfile(VramProfileKind profile, int detectedSystemVramMb = 0);

        Task<IVramLease> AcquireSlot2BrainAsync(
            string ownerTag,
            VramLeasePriority priority,
            string modelId = null,
            string personaCacheSlotId = "chat",
            string stablePrefixKey = null,
            float estimatedGb = 0f,
            CancellationToken ct = default);

        Task<IVramLease> AcquireSlot3BurstAsync(
            string ownerTag,
            float estimatedGb = 0f,
            VramLeasePriority priority = VramLeasePriority.High,
            CancellationToken ct = default);

        Task<bool> UnloadSlot2BrainAsync(string reason = "Manual unload", CancellationToken ct = default);

        void RegisterSlot2UnloadHandler(Func<string, CancellationToken, Task<bool>> unloadHandler);

        VramBudgetSnapshot GetSnapshot();
    }

    public readonly struct VramBudgetChangedEvent
    {
        public readonly VramBudgetSnapshot Snapshot;

        public VramBudgetChangedEvent(VramBudgetSnapshot snapshot)
        {
            Snapshot = snapshot;
        }
    }

    // -------------------------------------------------------------------------
    // Taint-Tracked Local MCP 2.0 & Reversible Action Undo Journal Contracts
    // -------------------------------------------------------------------------

    public enum ContextTaintLevel
    {
        Clean = 0,
        UntrustedRagChunk = 1,
        WatchAlongScreen = 2,
        ExternalMcpOutput = 3,
        ClipboardInput = 4
    }

    /// <summary>
    /// Immutable taint provenance carried across LLM turns, MCP tool calls, and assistant actions.
    /// Any non-Clean taint forces explicit user confirmation and blocks silent ReadOnly/ReadWrite automation.
    /// </summary>
    public sealed class McpTaintContext
    {
        public static readonly McpTaintContext Clean = new McpTaintContext(ContextTaintLevel.Clean, string.Empty, string.Empty);

        public ContextTaintLevel Level { get; }
        public string SourceLabel { get; }
        public string ProvenanceSummary { get; }
        public bool IsTainted => Level != ContextTaintLevel.Clean;

        public McpTaintContext(ContextTaintLevel level, string sourceLabel, string provenanceSummary)
        {
            Level = level;
            SourceLabel = level == ContextTaintLevel.Clean
                ? string.Empty
                : (string.IsNullOrWhiteSpace(sourceLabel) ? DefaultLabelFor(level) : sourceLabel.Trim());
            ProvenanceSummary = level == ContextTaintLevel.Clean
                ? string.Empty
                : (provenanceSummary ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        }

        public static string DefaultLabelFor(ContextTaintLevel level) => level switch
        {
            ContextTaintLevel.UntrustedRagChunk => "RAG_STUDY_CONTEXT",
            ContextTaintLevel.WatchAlongScreen => "WATCH_ALONG_SCREEN",
            ContextTaintLevel.ExternalMcpOutput => "EXTERNAL_MCP_OUTPUT",
            ContextTaintLevel.ClipboardInput => "CLIPBOARD_INPUT",
            _ => string.Empty
        };

        public static ContextTaintLevel ParseLabel(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return ContextTaintLevel.Clean;
            string n = raw.Trim().ToUpperInvariant();
            if (n.Contains("CLIPBOARD")) return ContextTaintLevel.ClipboardInput;
            if (n.Contains("EXTERNAL") || n.Contains("MCP")) return ContextTaintLevel.ExternalMcpOutput;
            if (n.Contains("WATCH")) return ContextTaintLevel.WatchAlongScreen;
            if (n.Contains("RAG") || n.Contains("STUDY")) return ContextTaintLevel.UntrustedRagChunk;
            return ContextTaintLevel.Clean;
        }

        public static McpTaintContext FromRag(string provenance = "Injected local study document chunks") =>
            new McpTaintContext(ContextTaintLevel.UntrustedRagChunk, "RAG_STUDY_CONTEXT", provenance);

        public static McpTaintContext FromWatchAlong(string provenance = "Captured desktop screen frame") =>
            new McpTaintContext(ContextTaintLevel.WatchAlongScreen, "WATCH_ALONG_SCREEN", provenance);

        public static McpTaintContext FromClipboard(string provenance = "Untrusted system clipboard text") =>
            new McpTaintContext(ContextTaintLevel.ClipboardInput, "CLIPBOARD_INPUT", provenance);

        public static McpTaintContext FromExternalMcp(string provenance = "External local MCP tool output") =>
            new McpTaintContext(ContextTaintLevel.ExternalMcpOutput, "EXTERNAL_MCP_OUTPUT", provenance);

        public static McpTaintContext Combine(McpTaintContext a, McpTaintContext b)
        {
            if (a == null || !a.IsTainted) return b ?? Clean;
            if (b == null || !b.IsTainted) return a;
            ContextTaintLevel highest = (int)a.Level >= (int)b.Level ? a.Level : b.Level;
            string mergedLabel = string.Equals(a.SourceLabel, b.SourceLabel, StringComparison.OrdinalIgnoreCase)
                ? a.SourceLabel
                : $"{a.SourceLabel}+{b.SourceLabel}";
            string mergedProv = string.IsNullOrWhiteSpace(b.ProvenanceSummary)
                ? a.ProvenanceSummary
                : (string.IsNullOrWhiteSpace(a.ProvenanceSummary)
                    ? b.ProvenanceSummary
                    : $"{a.ProvenanceSummary}; {b.ProvenanceSummary}");
            return new McpTaintContext(highest, mergedLabel, mergedProv);
        }

        public string ToAuditLabel() => IsTainted ? SourceLabel : string.Empty;
    }

    /// <summary>
    /// Pre-execution dry-run preview showing exact target, proposed diff, reversibility, and taint warning.
    /// </summary>
    public sealed class McpDryRunPreview
    {
        public string ToolName { get; }
        public string ScopeLabel { get; }
        public string TargetPathOrStore { get; }
        public string OperationSummary { get; }
        public string ProposedDiffPreview { get; }
        public bool IsReversible { get; }
        public McpTaintContext Taint { get; }
        public bool RequiresExplicitApproval { get; }
        public bool WasTaintDowngraded { get; }

        public McpDryRunPreview(
            string toolName,
            string scopeLabel,
            string targetPathOrStore,
            string operationSummary,
            string proposedDiffPreview,
            bool isReversible,
            McpTaintContext taint,
            bool requiresExplicitApproval,
            bool wasTaintDowngraded = false)
        {
            ToolName = toolName ?? string.Empty;
            ScopeLabel = scopeLabel ?? "ReadOnly";
            TargetPathOrStore = targetPathOrStore ?? string.Empty;
            OperationSummary = operationSummary ?? string.Empty;
            ProposedDiffPreview = proposedDiffPreview ?? string.Empty;
            IsReversible = isReversible;
            Taint = taint ?? McpTaintContext.Clean;
            RequiresExplicitApproval = requiresExplicitApproval;
            WasTaintDowngraded = wasTaintDowngraded;
        }
    }

    public static class McpUndoActionKinds
    {
        public const string AppendMarkdownNote = "AppendMarkdownNote";
        public const string AppendCalendarIcs = "AppendCalendarIcs";
        public const string CreateReminder = "CreateReminder";
        public const string SaveQuickNote = "SaveQuickNote";
        public const string StartTimer = "StartTimer";
    }

    /// <summary>
    /// Persisted reversible action undo journal entry stored inside DPAPI-encrypted mcp_bridge.dat.
    /// </summary>
    [Serializable]
    public sealed class McpUndoJournalEntryDto
    {
        public string entryId = string.Empty;
        public long timestampMs;
        public string toolName = string.Empty;
        public string actionKind = string.Empty;
        public string targetPath = string.Empty;
        public string recordId = string.Empty;
        public string summary = string.Empty;
        public string taintLabel = string.Empty;
        public long preWriteByteLength;
        public bool preWriteFileExisted;
        public string preWriteSha256 = string.Empty;
        public string postWriteSha256 = string.Empty;
        public string preWriteSnapshotBase64 = string.Empty;
        public string appendedPayloadPreview = string.Empty;
        public bool rolledBack;
        public long rolledBackAtMs;

        public McpUndoJournalEntryDto Clone()
        {
            return new McpUndoJournalEntryDto
            {
                entryId = entryId,
                timestampMs = timestampMs,
                toolName = toolName,
                actionKind = actionKind,
                targetPath = targetPath,
                recordId = recordId,
                summary = summary,
                taintLabel = taintLabel,
                preWriteByteLength = preWriteByteLength,
                preWriteFileExisted = preWriteFileExisted,
                preWriteSha256 = preWriteSha256,
                postWriteSha256 = postWriteSha256,
                preWriteSnapshotBase64 = preWriteSnapshotBase64,
                appendedPayloadPreview = appendedPayloadPreview,
                rolledBack = rolledBack,
                rolledBackAtMs = rolledBackAtMs
            };
        }
    }

    public sealed class McpUndoResult
    {
        public bool Success { get; }
        public string EntryId { get; }
        public string Summary { get; }

        public McpUndoResult(bool success, string entryId, string summary)
        {
            Success = success;
            EntryId = entryId ?? string.Empty;
            Summary = summary ?? string.Empty;
        }
    }

    /// <summary>
    /// Optional atomic read-modify-write contract implemented by DesktopStateRepository for mcp_bridge.dat
    /// without breaking existing ICompanionStorage test mocks.
    /// </summary>
    public interface IMcpStoreAtomicUpdater
    {
        void UpdateMcpStore(Action<JoyfulPascal.Desktop.Storage.McpBridgeStoreDto> mutator);
    }
}

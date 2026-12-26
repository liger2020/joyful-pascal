using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;
using UnityEngine.Networking;

namespace JoyfulPascal.Desktop.AI
{
    public enum McpPermissionDecision
    {
        AskBeforeRun = 0,
        AllowReadOnly = 1,
        Deny = 2
    }

    public enum McpConsentResolution
    {
        ApproveOnce = 0,
        AllowReadOnly = 1,
        Deny = 2
    }

    public enum DailyBriefingKind
    {
        Morning = 0,
        Evening = 1
    }

    public sealed class McpJsonRpcRequest
    {
        public string JsonRpc { get; set; } = "2.0";
        public string Id { get; set; } = string.Empty;
        public string Method { get; set; } = "tools/call";
        public string ToolName { get; set; } = string.Empty;
        public Dictionary<string, string> Arguments { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public McpTaintContext Taint { get; set; }
    }

    public sealed class McpJsonRpcResponse
    {
        public string JsonRpc { get; } = "2.0";
        public string Id { get; }
        public object Result { get; }
        public int ErrorCode { get; }
        public string ErrorMessage { get; }
        public bool IsError => ErrorCode != 0;

        public McpJsonRpcResponse(string id, object result, int errorCode = 0, string errorMessage = null)
        {
            Id = id ?? string.Empty;
            Result = result;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage ?? string.Empty;
        }
    }

    public enum McpPolicyOutcome
    {
        AutoExecute = 0,
        AskBeforeRun = 1,
        AskBeforeRunWithDryRun = 2,
        AskBeforeRunWithTaintWarningAndDryRun = 3,
        Deny = 4
    }

    public sealed class McpToolExecutionResult
    {
        public bool Success { get; }
        public bool RequiresConsent { get; }
        public string PendingRequestId { get; }
        public string Decision { get; }
        public string Summary { get; }
        public object Data { get; }
        public string UndoEntryId { get; }

        public McpToolExecutionResult(
            bool success,
            bool requiresConsent,
            string pendingRequestId,
            string decision,
            string summary,
            object data = null,
            string undoEntryId = null)
        {
            Success = success;
            RequiresConsent = requiresConsent;
            PendingRequestId = pendingRequestId ?? string.Empty;
            Decision = decision ?? "AskBeforeRun";
            Summary = summary ?? string.Empty;
            Data = data;
            UndoEntryId = undoEntryId ?? string.Empty;
        }
    }

    public sealed class PendingMcpConsentRequest
    {
        public string RequestId { get; }
        public string ToolName { get; }
        public McpAccessScope Scope { get; }
        public string ArgumentsSummary { get; }
        public long RequestedAtMs { get; }
        public McpTaintContext Taint { get; }
        public McpDryRunPreview DryRunPreview { get; }
        public bool WasTaintDowngraded { get; }

        public PendingMcpConsentRequest(
            string requestId,
            string toolName,
            McpAccessScope scope,
            string argumentsSummary,
            long requestedAtMs,
            McpTaintContext taint = null,
            McpDryRunPreview dryRunPreview = null,
            bool wasTaintDowngraded = false)
        {
            RequestId = requestId ?? string.Empty;
            ToolName = toolName ?? string.Empty;
            Scope = scope;
            ArgumentsSummary = argumentsSummary ?? string.Empty;
            RequestedAtMs = requestedAtMs;
            Taint = taint ?? McpTaintContext.Clean;
            DryRunPreview = dryRunPreview;
            WasTaintDowngraded = wasTaintDowngraded;
        }
    }

    public readonly struct McpConsentRequestedEvent
    {
        public readonly PendingMcpConsentRequest Request;

        public McpConsentRequestedEvent(PendingMcpConsentRequest request)
        {
            Request = request;
        }
    }

    public readonly struct McpBridgeStateChangedEvent
    {
        public readonly int PendingCount;
        public readonly int AuditCount;

        public McpBridgeStateChangedEvent(int pendingCount, int auditCount)
        {
            PendingCount = pendingCount;
            AuditCount = auditCount;
        }
    }

    /// <summary>
    /// Permission-gated local MCP desktop action bridge (JSON-RPC 2.0) + opt-in daily briefings.
    /// Defaults every tool to AskBeforeRun; blocks silent background execution until user resolves consent;
    /// enforces loopback-only URLs and zero redirects for optional local MCP HTTP endpoints.
    /// </summary>
    public sealed class LocalMcpBridgeService : ICompanionModule
    {
        private sealed class PendingConsentEntry
        {
            public PendingMcpConsentRequest Request;
            public McpToolDescriptor Descriptor;
            public Dictionary<string, string> Arguments;
            public McpTaintContext Taint;
            public TaskCompletionSource<McpToolExecutionResult> Tcs;
            public CancellationTokenRegistration CancelRegistration;
            public bool Completed;
        }

        private readonly List<McpToolDescriptor> _tools = new List<McpToolDescriptor>
        {
            new McpToolDescriptor(
                LocalIcsCalendarAdapter.ToolName,
                "Upcoming Calendar (.ics)",
                "Lists upcoming VEVENT items from a local .ics calendar file.",
                McpAccessScope.ReadOnly),
            new McpToolDescriptor(
                LocalGitAndBuildLogAdapter.ToolName,
                "Workspace Git & Build Logs",
                "Summarizes read-only git status/diff-stat and recent .log warnings/errors.",
                McpAccessScope.ReadOnly),
            new McpToolDescriptor(
                LocalStudyNotesAdapter.ListSearchToolName,
                "Search Study Notes (.md)",
                "Lists or searches markdown study notes inside the approved folder.",
                McpAccessScope.ReadOnly),
            new McpToolDescriptor(
                LocalStudyNotesAdapter.AppendNoteToolName,
                "Append Study Note (.md)",
                "Appends a timestamped study note to an approved markdown file.",
                McpAccessScope.ReadWrite)
        };

        private readonly Dictionary<string, McpToolDescriptor> _toolByName = new Dictionary<string, McpToolDescriptor>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PendingConsentEntry> _pendingConsents = new Dictionary<string, PendingConsentEntry>(StringComparer.Ordinal);
        private readonly List<PendingMcpConsentRequest> _pendingOrder = new List<PendingMcpConsentRequest>();
        private readonly object _consentLock = new object();
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _mainThreadQueue = new System.Collections.Concurrent.ConcurrentQueue<Action>();

        private ICompanionStorage _storage;
        private CompanionEventBus _eventBus;
        private ISystemClock _clock;
        private McpActionUndoJournal _undoJournal;
        private LocalGitAndBuildLogAdapter.ProcessRunner _gitRunnerOverride;
        private bool _initialized;
        private bool _isShutdown;
        private bool _isDndSuppressed;
        private float _briefingCheckAccumulator;

        public string ModuleId => nameof(LocalMcpBridgeService);
        public IReadOnlyList<McpToolDescriptor> Tools => _tools;
        public McpActionUndoJournal UndoJournal => _undoJournal;
        public IReadOnlyList<PendingMcpConsentRequest> PendingConsents
        {
            get
            {
                lock (_consentLock)
                {
                    return _pendingOrder.ToArray();
                }
            }
        }
        public LocalGitAndBuildLogAdapter.ProcessRunner GitRunnerOverride
        {
            get => _gitRunnerOverride;
            set => _gitRunnerOverride = value;
        }

        public LocalMcpBridgeService()
        {
            for (int i = 0; i < _tools.Count; i++)
            {
                _toolByName[_tools[i].ToolName] = _tools[i];
            }
        }

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (_initialized) return;

            _clock = context.Clock ?? new SystemClock();
            _eventBus = context.EventBus;
            context.TryGetService(out _storage);
            if (!context.TryGetService(out _undoJournal) && _storage != null)
            {
                context.TryGetService(out ReminderAndTodoController remCtrl);
                _undoJournal = new McpActionUndoJournal(_storage, _eventBus, _clock, remCtrl);
            }
            _undoJournal?.BindRuntimeHandlers(null, null, GetPendingConsentCountSafe);
            _isShutdown = false;
            _briefingCheckAccumulator = 0f;

            _eventBus?.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
            _initialized = true;
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _isShutdown) return;

            while (_mainThreadQueue.TryDequeue(out Action pendingAction))
            {
                if (_isShutdown) break;
                pendingAction?.Invoke();
            }

            if (_isDndSuppressed || _storage == null) return;

            _briefingCheckAccumulator += Math.Max(0f, deltaTime);
            if (_briefingCheckAccumulator < 15f) return;
            _briefingCheckAccumulator = 0f;

            CheckAndTriggerScheduledBriefing();
        }

        public void Shutdown()
        {
            if (_isShutdown) return;
            _isShutdown = true;
            _initialized = false;

            _eventBus?.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);

            List<PendingConsentEntry> pendingSnapshot;
            lock (_consentLock)
            {
                pendingSnapshot = new List<PendingConsentEntry>(_pendingConsents.Values);
                for (int i = 0; i < pendingSnapshot.Count; i++)
                {
                    pendingSnapshot[i].Completed = true;
                }
                _pendingConsents.Clear();
                _pendingOrder.Clear();
            }
            for (int i = 0; i < pendingSnapshot.Count; i++)
            {
                pendingSnapshot[i].CancelRegistration.Dispose();
                pendingSnapshot[i].Tcs.TrySetCanceled();
            }
        }

        public McpPermissionDecision GetToolPermission(string toolName)
        {
            if (string.IsNullOrWhiteSpace(toolName) || _storage == null)
            {
                return McpPermissionDecision.AskBeforeRun;
            }

            McpBridgeStoreDto store = _storage.LoadMcpStore();
            if (store?.permissions == null) return McpPermissionDecision.AskBeforeRun;
            for (int i = 0; i < store.permissions.Count; i++)
            {
                McpToolPermissionDto p = store.permissions[i];
                if (p != null && string.Equals(p.toolName, toolName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return ParseDecision(p.decision);
                }
            }
            return McpPermissionDecision.AskBeforeRun;
        }

        public void SetToolPermission(
            string toolName,
            McpPermissionDecision decision,
            McpAccessScope allowedScope = McpAccessScope.ReadOnly)
        {
            if (string.IsNullOrWhiteSpace(toolName) || _storage == null) return;
            string cleanName = toolName.Trim();
            if (_toolByName.TryGetValue(cleanName, out McpToolDescriptor desc))
            {
                if (desc.Scope == McpAccessScope.ReadOnly)
                {
                    allowedScope = McpAccessScope.ReadOnly;
                }
                else if (desc.Scope == McpAccessScope.ReadWrite && decision == McpPermissionDecision.AllowReadOnly)
                {
                    // Write tools (such as notes.append_note) must NEVER persist auto-allow; enforce AskBeforeRun.
                    decision = McpPermissionDecision.AskBeforeRun;
                    allowedScope = McpAccessScope.ReadOnly;
                }
            }

            long nowMs = _clock != null ? _clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string decStr = decision switch
            {
                McpPermissionDecision.AllowReadOnly => "AllowReadOnly",
                McpPermissionDecision.Deny => "Deny",
                _ => "AskBeforeRun"
            };
            string scopeStr = allowedScope == McpAccessScope.ReadWrite ? "ReadWrite" : "ReadOnly";

            UpdateMcpStoreSafe(store =>
            {
                McpToolPermissionDto target = null;
                for (int i = 0; i < store.permissions.Count; i++)
                {
                    if (string.Equals(store.permissions[i].toolName, cleanName, StringComparison.OrdinalIgnoreCase))
                    {
                        target = store.permissions[i];
                        break;
                    }
                }

                if (target != null)
                {
                    target.decision = decStr;
                    target.allowedScope = scopeStr;
                    target.updatedAtMs = nowMs;
                }
                else
                {
                    store.permissions.Add(new McpToolPermissionDto
                    {
                        toolName = cleanName,
                        decision = decStr,
                        allowedScope = scopeStr,
                        updatedAtMs = nowMs
                    });
                }
            });
            PublishStateChanged();
        }

        public void ResetToolPermission(string toolName)
        {
            SetToolPermission(toolName, McpPermissionDecision.AskBeforeRun, McpAccessScope.ReadOnly);
        }

        public void ResetAllToolPermissions()
        {
            if (_storage == null) return;
            long nowMs = _clock != null ? _clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            UpdateMcpStoreSafe(store =>
            {
                store.permissions.Clear();
                foreach (McpToolDescriptor desc in _toolByName.Values)
                {
                    store.permissions.Add(new McpToolPermissionDto
                    {
                        toolName = desc.ToolName,
                        decision = "AskBeforeRun",
                        allowedScope = "ReadOnly",
                        updatedAtMs = nowMs
                    });
                }
            });
            PublishStateChanged();
        }

        private void UpdateMcpStoreSafe(Action<McpBridgeStoreDto> mutator)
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

        public McpPermissionDecision CycleToolPermission(string toolName)
        {
            if (string.IsNullOrWhiteSpace(toolName)) return McpPermissionDecision.AskBeforeRun;
            string clean = toolName.Trim();
            bool isReadWrite = _toolByName.TryGetValue(clean, out McpToolDescriptor desc) && desc.Scope == McpAccessScope.ReadWrite;
            McpPermissionDecision cur = GetToolPermission(clean);
            McpPermissionDecision next = isReadWrite
                ? (cur == McpPermissionDecision.AskBeforeRun ? McpPermissionDecision.Deny : McpPermissionDecision.AskBeforeRun)
                : cur switch
                {
                    McpPermissionDecision.AskBeforeRun => McpPermissionDecision.AllowReadOnly,
                    McpPermissionDecision.AllowReadOnly => McpPermissionDecision.Deny,
                    _ => McpPermissionDecision.AskBeforeRun
                };
            SetToolPermission(clean, next, McpAccessScope.ReadOnly);
            return next;
        }

        public IReadOnlyList<McpAuditEntryDto> GetRecentAuditEntries(int maxCount = 20)
        {
            if (_storage == null) return Array.Empty<McpAuditEntryDto>();
            McpBridgeStoreDto store = _storage.LoadMcpStore();
            if (store?.auditLog == null || store.auditLog.Count == 0) return Array.Empty<McpAuditEntryDto>();

            int count = Math.Min(maxCount, store.auditLog.Count);
            var list = new List<McpAuditEntryDto>(count);
            for (int i = store.auditLog.Count - 1; i >= store.auditLog.Count - count; i--)
            {
                list.Add(store.auditLog[i]);
            }
            return list;
        }

        public Task<McpJsonRpcResponse> HandleJsonRpcAsync(McpJsonRpcRequest request, CancellationToken ct = default)
        {
            return HandleJsonRpcInternalAsync(request, taintOverride: null, ct);
        }

        public Task<McpJsonRpcResponse> HandleJsonRpcAsync(
            McpJsonRpcRequest request,
            McpTaintContext taintOverride,
            CancellationToken ct = default)
        {
            return HandleJsonRpcInternalAsync(request, taintOverride, ct);
        }

        private async Task<McpJsonRpcResponse> HandleJsonRpcInternalAsync(
            McpJsonRpcRequest request,
            McpTaintContext taintOverride,
            CancellationToken ct)
        {
            if (request == null)
            {
                return new McpJsonRpcResponse(string.Empty, null, -32600, "Invalid JSON-RPC request.");
            }

            if (string.Equals(request.Method, "tools/list", StringComparison.OrdinalIgnoreCase))
            {
                return new McpJsonRpcResponse(request.Id, _tools);
            }

            if (!string.Equals(request.Method, "tools/call", StringComparison.OrdinalIgnoreCase))
            {
                return new McpJsonRpcResponse(request.Id, null, -32601, $"Unknown method: {request.Method}");
            }

            // Fail-closed: unspecified JSON-RPC callers default to ExternalMcpOutput taint so external RPC cannot bypass AskBeforeRun.
            McpTaintContext effectiveTaint = taintOverride ?? request.Taint ?? McpTaintContext.FromExternalMcp($"JSON-RPC {request.ToolName}");
            McpToolExecutionResult exec = await InvokeToolAsync(request.ToolName, request.Arguments, effectiveTaint, ct).ConfigureAwait(false);
            if (!exec.Success)
            {
                return new McpJsonRpcResponse(request.Id, exec, -32001, exec.Summary);
            }

            return new McpJsonRpcResponse(request.Id, exec);
        }

        /// <summary>
        /// Evaluates the U14 Taint Firewall policy matrix deterministically for any scope, stored permission, and taint context.
        /// </summary>
        public static McpPolicyOutcome EvaluatePolicy(
            McpAccessScope scope,
            McpPermissionDecision storedDecision,
            McpTaintContext taint,
            out bool wasTaintDowngraded)
        {
            wasTaintDowngraded = false;
            bool isTainted = taint != null && taint.IsTainted;

            if (storedDecision == McpPermissionDecision.Deny)
            {
                return McpPolicyOutcome.Deny;
            }

            if (scope == McpAccessScope.ReadWrite)
            {
                if (isTainted)
                {
                    wasTaintDowngraded = true;
                    return McpPolicyOutcome.AskBeforeRunWithTaintWarningAndDryRun;
                }
                return McpPolicyOutcome.AskBeforeRunWithDryRun;
            }

            if (storedDecision == McpPermissionDecision.AllowReadOnly)
            {
                if (isTainted)
                {
                    wasTaintDowngraded = true;
                    return McpPolicyOutcome.AskBeforeRun;
                }
                return McpPolicyOutcome.AutoExecute;
            }

            return McpPolicyOutcome.AskBeforeRun;
        }

        public McpDryRunPreview BuildDryRunPreview(
            string toolName,
            IReadOnlyDictionary<string, string> arguments = null,
            McpTaintContext taint = null)
        {
            McpTaintContext safeTaint = taint ?? McpTaintContext.Clean;
            if (string.IsNullOrWhiteSpace(toolName) || !_toolByName.TryGetValue(toolName.Trim(), out McpToolDescriptor desc))
            {
                return new McpDryRunPreview(toolName ?? string.Empty, "Unknown", string.Empty, "Unknown tool.", string.Empty, false, safeTaint, requiresExplicitApproval: true);
            }

            var args = NormalizeArguments(arguments);
            DesktopSettingsDto desktop = _storage?.LoadDesktopSettings() ?? new DesktopSettingsDto();
            DateTime now = _clock != null ? _clock.LocalNow : DateTime.Now;
            McpPermissionDecision stored = GetToolPermission(desc.ToolName);
            McpPolicyOutcome outcome = EvaluatePolicy(desc.Scope, stored, safeTaint, out bool downgraded);
            bool requiresApproval = outcome != McpPolicyOutcome.AutoExecute;

            if (string.Equals(desc.ToolName, LocalStudyNotesAdapter.AppendNoteToolName, StringComparison.OrdinalIgnoreCase))
            {
                string requestedDir = args.TryGetValue("directory", out string d) ? d : null;
                string file = args.TryGetValue("file", out string f) ? f : string.Empty;
                string text = args.TryGetValue("text", out string t) ? t.Trim() : string.Empty;
                string resolvedTarget = TryResolveApprovedMcpTarget(desktop.mcpStudyNotesDir, requestedDir, isFileTarget: false, out string approvedDir, out string rootErr)
                    ? (LocalStudyNotesAdapter.TryResolveSafeNotePath(approvedDir, file, out string fullPath, out string pathErr)
                        ? fullPath
                        : $"[Blocked: {pathErr}]")
                    : $"[Blocked: {rootErr}]";
                string stamp = now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                string previewText = text.Length > 120 ? text.Substring(0, 117) + "..." : text;
                string diff = $"+ - [{stamp}] {previewText}";
                return new McpDryRunPreview(
                    desc.ToolName,
                    "ReadWrite",
                    resolvedTarget,
                    $"Append 1 markdown line to {(string.IsNullOrWhiteSpace(file) ? "note" : file)}",
                    diff,
                    isReversible: true,
                    taint: safeTaint,
                    requiresExplicitApproval: true,
                    wasTaintDowngraded: downgraded);
            }

            string roTarget;
            if (string.Equals(desc.ToolName, LocalIcsCalendarAdapter.ToolName, StringComparison.OrdinalIgnoreCase))
            {
                string reqPath = args.TryGetValue("path", out string p) ? p : null;
                roTarget = TryResolveApprovedMcpTarget(desktop.mcpCalendarIcsPath, reqPath, isFileTarget: true, out string approvedCal, out string calErr)
                    ? approvedCal
                    : $"[Blocked: {calErr}]";
            }
            else if (string.Equals(desc.ToolName, LocalGitAndBuildLogAdapter.ToolName, StringComparison.OrdinalIgnoreCase))
            {
                string reqDir = args.TryGetValue("directory", out string gd) ? gd : null;
                roTarget = TryResolveApprovedMcpTarget(desktop.mcpGitRepoPath, reqDir, isFileTarget: false, out string approvedGit, out string gitErr)
                    ? approvedGit
                    : $"[Blocked: {gitErr}]";
            }
            else
            {
                string reqDir = args.TryGetValue("directory", out string nd) ? nd : null;
                roTarget = TryResolveApprovedMcpTarget(desktop.mcpStudyNotesDir, reqDir, isFileTarget: false, out string approvedNotes, out string notesErr)
                    ? approvedNotes
                    : $"[Blocked: {notesErr}]";
            }

            return new McpDryRunPreview(
                desc.ToolName,
                "ReadOnly",
                roTarget ?? string.Empty,
                desc.Description,
                downgraded ? $"Taint firewall downgraded AllowReadOnly -> Ask ({safeTaint.SourceLabel})" : "Read-only inspection (no files modified).",
                isReversible: false,
                taint: safeTaint,
                requiresExplicitApproval: requiresApproval,
                wasTaintDowngraded: downgraded);
        }

        public IReadOnlyList<McpUndoJournalEntryDto> GetRecentUndoEntries(int maxCount = 12)
        {
            return _undoJournal != null
                ? _undoJournal.GetRecentEntries(maxCount)
                : Array.Empty<McpUndoJournalEntryDto>();
        }

        public McpUndoResult UndoLastWrite()
        {
            return _undoJournal != null
                ? _undoJournal.UndoLastActive()
                : new McpUndoResult(false, string.Empty, "Undo journal unavailable.");
        }

        public McpUndoResult UndoEntry(string entryId)
        {
            return _undoJournal != null
                ? _undoJournal.RollbackEntry(entryId)
                : new McpUndoResult(false, entryId, "Undo journal unavailable.");
        }

        public Task<McpToolExecutionResult> InvokeToolAsync(
            string toolName,
            IReadOnlyDictionary<string, string> arguments = null,
            CancellationToken ct = default)
        {
            return InvokeToolAsync(toolName, arguments, McpTaintContext.Clean, ct);
        }

        public Task<McpToolExecutionResult> InvokeToolAsync(
            string toolName,
            IReadOnlyDictionary<string, string> arguments,
            McpTaintContext taint,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            McpTaintContext safeTaint = taint ?? McpTaintContext.Clean;

            if (string.IsNullOrWhiteSpace(toolName) || !_toolByName.TryGetValue(toolName.Trim(), out McpToolDescriptor desc))
            {
                return Task.FromResult(new McpToolExecutionResult(
                    success: false,
                    requiresConsent: false,
                    pendingRequestId: string.Empty,
                    decision: "UnknownTool",
                    summary: $"Unknown MCP tool '{toolName}'."));
            }

            Dictionary<string, string> argsCopy = NormalizeArguments(arguments);
            McpPermissionDecision decision = GetToolPermission(desc.ToolName);
            McpPolicyOutcome outcome = EvaluatePolicy(desc.Scope, decision, safeTaint, out bool wasTaintDowngraded);

            if (outcome == McpPolicyOutcome.Deny)
            {
                RecordAudit(desc, "Deny", "Tool invocation blocked by user Deny policy.", safeTaint);
                return Task.FromResult(new McpToolExecutionResult(
                    success: false,
                    requiresConsent: false,
                    pendingRequestId: string.Empty,
                    decision: "Deny",
                    summary: $"Permission denied for '{desc.ToolName}'."));
            }

            if (outcome == McpPolicyOutcome.AutoExecute)
            {
                McpToolExecutionResult direct = ExecuteToolInternal(desc, argsCopy, "Executed", safeTaint);
                return Task.FromResult(direct);
            }

            string reqId = Guid.NewGuid().ToString("N");
            long nowMs = _clock != null ? _clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string argsSummary = BuildArgumentsSummary(argsCopy);
            McpDryRunPreview preview = BuildDryRunPreview(desc.ToolName, argsCopy, safeTaint);

            var pendingReq = new PendingMcpConsentRequest(
                reqId,
                desc.ToolName,
                desc.Scope,
                argsSummary,
                nowMs,
                safeTaint,
                preview,
                wasTaintDowngraded);
            var tcs = new TaskCompletionSource<McpToolExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entry = new PendingConsentEntry
            {
                Request = pendingReq,
                Descriptor = desc,
                Arguments = argsCopy,
                Taint = safeTaint,
                Tcs = tcs
            };

            lock (_consentLock)
            {
                if (_isShutdown)
                {
                    tcs.TrySetCanceled();
                    return tcs.Task;
                }
                _pendingConsents[reqId] = entry;
                _pendingOrder.Add(pendingReq);
            }

            if (ct.CanBeCanceled)
            {
                CancellationTokenRegistration reg = ct.Register(() =>
                {
                    bool removed;
                    lock (_consentLock)
                    {
                        removed = _pendingConsents.Remove(reqId);
                        if (removed)
                        {
                            entry.Completed = true;
                            _pendingOrder.RemoveAll(r => string.Equals(r.RequestId, reqId, StringComparison.Ordinal));
                        }
                    }
                    if (removed)
                    {
                        tcs.TrySetCanceled(ct);
                        _mainThreadQueue.Enqueue(PublishStateChanged);
                    }
                });

                bool shouldDisposeReg;
                lock (_consentLock)
                {
                    shouldDisposeReg = entry.Completed;
                    if (!shouldDisposeReg)
                    {
                        entry.CancelRegistration = reg;
                    }
                }
                if (shouldDisposeReg)
                {
                    reg.Dispose();
                }
            }

            string auditMsg = wasTaintDowngraded
                ? $"[TAINT:{safeTaint.SourceLabel}] Awaiting explicit user consent ({argsSummary})"
                : $"Awaiting user consent ({argsSummary})";
            RecordAudit(desc, "AskBeforeRun", auditMsg, safeTaint);
            _eventBus?.Publish(new McpConsentRequestedEvent(pendingReq));
            PublishStateChanged();
            return tcs.Task;
        }

        public bool ResolvePendingConsent(string requestId, McpConsentResolution resolution)
        {
            if (string.IsNullOrWhiteSpace(requestId))
            {
                return false;
            }

            string cleanRequestId = requestId.Trim();
            PendingConsentEntry entry;
            lock (_consentLock)
            {
                if (!_pendingConsents.TryGetValue(cleanRequestId, out entry))
                {
                    return false;
                }

                entry.Completed = true;
                _pendingConsents.Remove(cleanRequestId);
                _pendingOrder.RemoveAll(r => string.Equals(r.RequestId, cleanRequestId, StringComparison.Ordinal));
            }
            entry.CancelRegistration.Dispose();

            McpTaintContext taint = entry.Taint ?? McpTaintContext.Clean;
            McpToolExecutionResult result;
            if (resolution == McpConsentResolution.Deny)
            {
                SetToolPermission(entry.Descriptor.ToolName, McpPermissionDecision.Deny, entry.Descriptor.Scope);
                RecordAudit(entry.Descriptor, "Deny", "User denied pending MCP request.", taint);
                result = new McpToolExecutionResult(
                    success: false,
                    requiresConsent: false,
                    pendingRequestId: requestId,
                    decision: "Deny",
                    summary: $"User denied '{entry.Descriptor.ToolName}'.");
            }
            else if (resolution == McpConsentResolution.AllowReadOnly && entry.Descriptor.Scope == McpAccessScope.ReadWrite)
            {
                // Write operations NEVER auto-allow via AllowReadOnly; require explicit ApproveOnce
                RecordAudit(entry.Descriptor, "Deny", "AllowReadOnly cannot grant ReadWrite execution.", taint);
                result = new McpToolExecutionResult(
                    success: false,
                    requiresConsent: false,
                    pendingRequestId: requestId,
                    decision: "Deny",
                    summary: "Write tool requires explicit ApproveOnce.");
            }
            else
            {
                // Never persist AllowReadOnly from a tainted invocation; downgrade silently to ApproveOnce.
                bool allowPersistReadOnly = resolution == McpConsentResolution.AllowReadOnly &&
                                            entry.Descriptor.Scope == McpAccessScope.ReadOnly &&
                                            !taint.IsTainted;
                if (allowPersistReadOnly)
                {
                    SetToolPermission(entry.Descriptor.ToolName, McpPermissionDecision.AllowReadOnly, McpAccessScope.ReadOnly);
                }
                string decLabel = allowPersistReadOnly ? "AllowReadOnly" : "ApproveOnce";
                result = ExecuteToolInternal(entry.Descriptor, entry.Arguments, decLabel, taint);
            }

            PublishStateChanged();
            entry.Tcs.TrySetResult(result);
            return true;
        }

        public async Task<string> BuildDailyBriefingAsync(
            DailyBriefingKind kind,
            bool forceManual = false,
            CancellationToken ct = default)
        {
            try
            {
                ct.ThrowIfCancellationRequested();

                DesktopSettingsDto desktop = _storage?.LoadDesktopSettings() ?? new DesktopSettingsDto();
                TasksAndRemindersStateDto tasks = _storage?.LoadTasksAndReminders() ?? new TasksAndRemindersStateDto();
                DateTime now = _clock != null ? _clock.LocalNow : DateTime.Now;
                string todayIso = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                int todayMinutes = string.Equals(desktop.lastFocusDateIso, todayIso, StringComparison.Ordinal)
                    ? desktop.todayFocusMinutes
                    : 0;
                int openTodos = 0;
                if (tasks.todos != null)
                {
                    for (int i = 0; i < tasks.todos.Count; i++)
                    {
                        if (tasks.todos[i] != null && !tasks.todos[i].completed) openTodos++;
                    }
                }
                int activeReminders = 0;
                if (tasks.reminders != null)
                {
                    for (int i = 0; i < tasks.reminders.Count; i++)
                    {
                        if (tasks.reminders[i] != null && tasks.reminders[i].enabled) activeReminders++;
                    }
                }

                var parts = new List<string>(4);
                if (kind == DailyBriefingKind.Morning)
                {
                    parts.Add($"Good morning! You have {openTodos} open task(s) and {activeReminders} active reminder(s) today.");
                }
                else
                {
                    parts.Add($"Good evening! You logged {todayMinutes} focus minute(s) today across {desktop.totalFocusSessions} total session(s), with {openTodos} task(s) remaining.");
                }

                // ONLY query MCP adapters if ALREADY permitted (never trigger unapproved consent prompts in background)
                if (!string.IsNullOrWhiteSpace(desktop.mcpCalendarIcsPath) &&
                    GetToolPermission(LocalIcsCalendarAdapter.ToolName) == McpPermissionDecision.AllowReadOnly)
                {
                    McpToolExecutionResult calRes = await InvokeToolAsync(
                        LocalIcsCalendarAdapter.ToolName,
                        new Dictionary<string, string> { { "path", desktop.mcpCalendarIcsPath } },
                        ct);
                    if (calRes.Success && !string.IsNullOrWhiteSpace(calRes.Summary))
                    {
                        parts.Add(calRes.Summary);
                    }
                }

                if (!string.IsNullOrWhiteSpace(desktop.mcpGitRepoPath) &&
                    GetToolPermission(LocalGitAndBuildLogAdapter.ToolName) == McpPermissionDecision.AllowReadOnly)
                {
                    McpToolExecutionResult gitRes = await InvokeToolAsync(
                        LocalGitAndBuildLogAdapter.ToolName,
                        new Dictionary<string, string> { { "directory", desktop.mcpGitRepoPath } },
                        ct);
                    if (gitRes.Success && !string.IsNullOrWhiteSpace(gitRes.Summary))
                    {
                        parts.Add(gitRes.Summary);
                    }
                }

                if (!string.IsNullOrWhiteSpace(desktop.mcpStudyNotesDir) &&
                    GetToolPermission(LocalStudyNotesAdapter.ListSearchToolName) == McpPermissionDecision.AllowReadOnly)
                {
                    McpToolExecutionResult notesRes = await InvokeToolAsync(
                        LocalStudyNotesAdapter.ListSearchToolName,
                        new Dictionary<string, string> { { "directory", desktop.mcpStudyNotesDir } },
                        ct);
                    if (notesRes.Success && !string.IsNullOrWhiteSpace(notesRes.Summary))
                    {
                        parts.Add(notesRes.Summary);
                    }
                }

                string message = string.Join(" ", parts);
                string jp = kind == DailyBriefingKind.Morning
                    ? "おはようございます。本日の予定とタスクをまとめましたわ。"
                    : "お疲れ様です。本日の集中の振り返りをお届けいたしますわ。";

                _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                    message,
                    emotion: kind == DailyBriefingKind.Morning ? "happy" : "relaxed",
                    gesture: kind == DailyBriefingKind.Morning ? "Wave" : "Nod",
                    speakVoice: true,
                    isAmbient: !forceManual,
                    spokenJapaneseText: jp,
                    curatedLineId: kind == DailyBriefingKind.Morning ? "daily_briefing_morning" : "daily_briefing_evening"));

                return message;
            }
            catch (OperationCanceledException)
            {
                return string.Empty;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LocalMcpBridgeService] Daily briefing failed: {ex.Message}");
                return string.Empty;
            }
        }

        public bool CheckAndTriggerScheduledBriefing()
        {
            if (_storage == null || _isDndSuppressed) return false;
            DesktopSettingsDto desktop = _storage.LoadDesktopSettings();
            if (desktop == null || !desktop.dailyBriefingEnabled) return false;

            DateTime now = _clock != null ? _clock.LocalNow : DateTime.Now;
            string todayIso = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            int morningH = Math.Clamp(desktop.dailyBriefingMorningHour, 0, 23);
            int eveningH = Math.Clamp(desktop.dailyBriefingEveningHour, 0, 23);

            if (now.Hour >= morningH && now.Hour < Math.Min(12, eveningH) &&
                !string.Equals(desktop.lastMorningBriefingDateIso, todayIso, StringComparison.Ordinal))
            {
                desktop.lastMorningBriefingDateIso = todayIso;
                _storage.SaveDesktopSettings(desktop);
                BuildDailyBriefingAsync(DailyBriefingKind.Morning, forceManual: false)
                    .SafeFireAndForget("LocalMcpBridgeService.MorningBriefing");
                return true;
            }

            if (now.Hour >= eveningH &&
                !string.Equals(desktop.lastEveningBriefingDateIso, todayIso, StringComparison.Ordinal))
            {
                desktop.lastEveningBriefingDateIso = todayIso;
                _storage.SaveDesktopSettings(desktop);
                BuildDailyBriefingAsync(DailyBriefingKind.Evening, forceManual: false)
                    .SafeFireAndForget("LocalMcpBridgeService.EveningBriefing");
                return true;
            }

            return false;
        }

        /// <summary>
        /// Optional loopback-only HTTP MCP JSON-RPC client (refuses non-loopback hosts and redirects).
        /// </summary>
        public async Task<(bool Ok, long StatusCode, string Body, string Error)> CallLoopbackMcpEndpointAsync(
            string url,
            string jsonRpcBody,
            CancellationToken ct = default)
        {
            if (!LoopbackUrlValidator.TryValidate(url, out Uri validatedUri, out string err))
            {
                return (false, 0, string.Empty, $"Blocked non-loopback MCP endpoint: {err}");
            }

            byte[] payloadBytes = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(jsonRpcBody) ? "{}" : jsonRpcBody);
            using var uploadHandler = new UploadHandlerRaw(payloadBytes);
            using var downloadHandler = new DownloadHandlerBuffer();
            using var webRequest = new UnityWebRequest(validatedUri.AbsoluteUri, UnityWebRequest.kHttpVerbPOST);
            uploadHandler.contentType = "application/json";
            webRequest.uploadHandler = uploadHandler;
            webRequest.downloadHandler = downloadHandler;
            webRequest.disposeUploadHandlerOnDispose = false;
            webRequest.disposeDownloadHandlerOnDispose = false;
            webRequest.redirectLimit = 0;
            webRequest.timeout = 5;

            UnityWebRequestAsyncOperation op = webRequest.SendWebRequest();
            try
            {
                while (!op.isDone)
                {
                    ct.ThrowIfCancellationRequested();
                    await Task.Yield();
                }
            }
            finally
            {
                if (!op.isDone)
                {
                    webRequest.Abort();
                }
            }

            bool ok = webRequest.result == UnityWebRequest.Result.Success &&
                      webRequest.responseCode >= 200 &&
                      webRequest.responseCode < 300;
            string reqErr = !string.IsNullOrEmpty(webRequest.error) ? webRequest.error : $"HTTP {webRequest.responseCode}";
            return (ok, webRequest.responseCode, downloadHandler.text ?? string.Empty, reqErr);
        }

        private static string NormalizeCanonicalPathPreserveDriveRoot(string fullPath)
        {
            string trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmed.Length == 2 && trimmed[1] == ':')
            {
                return trimmed + Path.DirectorySeparatorChar;
            }
            return trimmed;
        }

        /// <summary>
        /// Constrains caller-supplied MCP path/directory overrides strictly inside the user-configured
        /// approved root (blocking unconfigured root bypasses, UNC/device paths, NTFS ADS streams,
        /// drive-root relative escapes, reparse points, and directory escapes).
        /// </summary>
        public static bool TryResolveApprovedMcpTarget(
            string configuredRoot,
            string requestedOverride,
            bool isFileTarget,
            out string resolvedTarget,
            out string error)
        {
            resolvedTarget = string.Empty;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(configuredRoot))
            {
                error = "Approved MCP root path is not configured in Desktop Settings.";
                return false;
            }

            string cleanRoot = configuredRoot.Trim();
            if (cleanRoot.Contains("..", StringComparison.Ordinal) ||
                LocalIcsCalendarAdapter.HasUnsafeColonOrAds(cleanRoot) ||
                JoyfulPascal.Miyuki.Core.PathSecurityHelper.IsUncOrDevicePath(cleanRoot))
            {
                error = "Configured MCP root path is unsafe.";
                return false;
            }

            string canonicalRoot;
            try
            {
                canonicalRoot = NormalizeCanonicalPathPreserveDriveRoot(Path.GetFullPath(cleanRoot));
            }
            catch (Exception ex)
            {
                error = $"Invalid configured MCP root: {ex.Message}";
                return false;
            }

            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(canonicalRoot))
            {
                error = "Configured MCP root contains a symbolic link or junction.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(requestedOverride))
            {
                resolvedTarget = canonicalRoot;
                return true;
            }

            string cleanReq = requestedOverride.Trim();
            if (cleanReq.Contains("..", StringComparison.Ordinal) ||
                LocalIcsCalendarAdapter.HasUnsafeColonOrAds(cleanReq) ||
                JoyfulPascal.Miyuki.Core.PathSecurityHelper.IsUncOrDevicePath(cleanReq))
            {
                error = "Caller-supplied MCP path override is unsafe (UNC/device, NTFS ADS, or traversal blocked).";
                return false;
            }

            string canonicalReq;
            try
            {
                canonicalReq = Path.IsPathRooted(cleanReq)
                    ? Path.GetFullPath(cleanReq)
                    : Path.GetFullPath(Path.Combine(canonicalRoot, cleanReq));
                canonicalReq = NormalizeCanonicalPathPreserveDriveRoot(canonicalReq);
            }
            catch (Exception ex)
            {
                error = $"Invalid MCP path override: {ex.Message}";
                return false;
            }

            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(canonicalReq))
            {
                error = "Caller-supplied MCP path override contains a symbolic link or junction.";
                return false;
            }

            bool isExactMatch = string.Equals(canonicalReq, canonicalRoot, StringComparison.OrdinalIgnoreCase);
            string rootPrefix = canonicalRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? canonicalRoot
                : canonicalRoot + Path.DirectorySeparatorChar;
            bool isStrictDescendant = canonicalReq.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase);

            if (isFileTarget)
            {
                bool rootIsDir = Directory.Exists(canonicalRoot);
                if (!isExactMatch && !(rootIsDir && isStrictDescendant))
                {
                    error = "Caller-supplied MCP path override escapes the user-configured calendar file/root.";
                    return false;
                }
            }
            else
            {
                if (!isExactMatch && !isStrictDescendant)
                {
                    error = "Caller-supplied MCP directory override escapes the user-configured approved root.";
                    return false;
                }
            }

            resolvedTarget = canonicalReq;
            return true;
        }

        private McpToolExecutionResult ExecuteToolInternal(
            McpToolDescriptor desc,
            Dictionary<string, string> args,
            string decisionLabel,
            McpTaintContext taint = null)
        {
            McpTaintContext safeTaint = taint ?? McpTaintContext.Clean;
            DesktopSettingsDto desktop = _storage?.LoadDesktopSettings() ?? new DesktopSettingsDto();
            DateTime now = _clock != null ? _clock.LocalNow : DateTime.Now;

            if (string.Equals(desc.ToolName, LocalIcsCalendarAdapter.ToolName, StringComparison.OrdinalIgnoreCase))
            {
                string reqPath = args.TryGetValue("path", out string p) ? p : null;
                if (!TryResolveApprovedMcpTarget(desktop.mcpCalendarIcsPath, reqPath, isFileTarget: true, out string path, out string scopeErr))
                {
                    RecordAudit(desc, decisionLabel, $"Blocked: {scopeErr}", safeTaint);
                    return new McpToolExecutionResult(false, false, string.Empty, decisionLabel, scopeErr);
                }
                int daysAhead = args.TryGetValue("daysAhead", out string dStr) && int.TryParse(dStr, out int dVal)
                    ? dVal
                    : 7;

                if (LocalIcsCalendarAdapter.TryListUpcoming(path, now, daysAhead, out List<IcsCalendarEvent> events, out string sum, out string err))
                {
                    RecordAudit(desc, decisionLabel, sum, safeTaint);
                    return new McpToolExecutionResult(true, false, string.Empty, decisionLabel, sum, events);
                }

                RecordAudit(desc, decisionLabel, $"Failed: {err}", safeTaint);
                return new McpToolExecutionResult(false, false, string.Empty, decisionLabel, err);
            }

            if (string.Equals(desc.ToolName, LocalGitAndBuildLogAdapter.ToolName, StringComparison.OrdinalIgnoreCase))
            {
                string reqDir = args.TryGetValue("directory", out string d) ? d : null;
                if (!TryResolveApprovedMcpTarget(desktop.mcpGitRepoPath, reqDir, isFileTarget: false, out string dir, out string scopeErr))
                {
                    RecordAudit(desc, decisionLabel, $"Blocked: {scopeErr}", safeTaint);
                    return new McpToolExecutionResult(false, false, string.Empty, decisionLabel, scopeErr);
                }

                if (LocalGitAndBuildLogAdapter.TrySummarizeWorkspace(dir, out string sum, out string err, _gitRunnerOverride))
                {
                    RecordAudit(desc, decisionLabel, sum, safeTaint);
                    return new McpToolExecutionResult(true, false, string.Empty, decisionLabel, sum, sum);
                }

                RecordAudit(desc, decisionLabel, $"Failed: {err}", safeTaint);
                return new McpToolExecutionResult(false, false, string.Empty, decisionLabel, err);
            }

            if (string.Equals(desc.ToolName, LocalStudyNotesAdapter.ListSearchToolName, StringComparison.OrdinalIgnoreCase))
            {
                string reqDir = args.TryGetValue("directory", out string d) ? d : null;
                if (!TryResolveApprovedMcpTarget(desktop.mcpStudyNotesDir, reqDir, isFileTarget: false, out string dir, out string scopeErr))
                {
                    RecordAudit(desc, decisionLabel, $"Blocked: {scopeErr}", safeTaint);
                    return new McpToolExecutionResult(false, false, string.Empty, decisionLabel, scopeErr);
                }
                string query = args.TryGetValue("query", out string q) ? q : string.Empty;

                if (LocalStudyNotesAdapter.TryListAndSearch(dir, query, out List<string> snippets, out string sum, out string err))
                {
                    RecordAudit(desc, decisionLabel, sum, safeTaint);
                    return new McpToolExecutionResult(true, false, string.Empty, decisionLabel, sum, snippets);
                }

                RecordAudit(desc, decisionLabel, $"Failed: {err}", safeTaint);
                return new McpToolExecutionResult(false, false, string.Empty, decisionLabel, err);
            }

            if (string.Equals(desc.ToolName, LocalStudyNotesAdapter.AppendNoteToolName, StringComparison.OrdinalIgnoreCase))
            {
                string reqDir = args.TryGetValue("directory", out string d) ? d : null;
                if (!TryResolveApprovedMcpTarget(desktop.mcpStudyNotesDir, reqDir, isFileTarget: false, out string dir, out string scopeErr))
                {
                    RecordAudit(desc, decisionLabel, $"Blocked: {scopeErr}", safeTaint);
                    return new McpToolExecutionResult(false, false, string.Empty, decisionLabel, scopeErr);
                }
                string file = args.TryGetValue("file", out string f) ? f : string.Empty;
                string text = args.TryGetValue("text", out string t) ? t : string.Empty;

                FilePreWriteSnapshot preWrite = LocalStudyNotesAdapter.TryResolveSafeNotePath(dir, file, out string resolvedNotePath, out _)
                    ? McpActionUndoJournal.CaptureFilePreWrite(resolvedNotePath, includeFullContentSnapshot: false)
                    : null;

                if (LocalStudyNotesAdapter.TryAppendNote(dir, file, text, now, out string sum, out string err))
                {
                    string undoId = string.Empty;
                    if (_undoJournal != null && preWrite != null)
                    {
                        McpUndoJournalEntryDto undoEntry = _undoJournal.RecordFileWrite(
                            desc.ToolName,
                            McpUndoActionKinds.AppendMarkdownNote,
                            preWrite,
                            sum,
                            text.Trim(),
                            safeTaint);
                        undoId = undoEntry?.entryId ?? string.Empty;
                    }
                    RecordAudit(desc, decisionLabel, sum, safeTaint);
                    return new McpToolExecutionResult(true, false, string.Empty, decisionLabel, sum, sum, undoId);
                }

                RecordAudit(desc, decisionLabel, $"Failed: {err}", safeTaint);
                return new McpToolExecutionResult(false, false, string.Empty, decisionLabel, err);
            }

            return new McpToolExecutionResult(false, false, string.Empty, decisionLabel, "Unsupported tool.");
        }

        private void RecordAudit(McpToolDescriptor desc, string decisionLabel, string summary, McpTaintContext taint = null)
        {
            if (_storage == null) return;
            long nowMs = _clock != null ? _clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _storage.AppendMcpAuditEntry(new McpAuditEntryDto
            {
                timestampMs = nowMs,
                toolName = desc.ToolName,
                scope = desc.Scope == McpAccessScope.ReadWrite ? "ReadWrite" : "ReadOnly",
                decision = decisionLabel ?? "AskBeforeRun",
                summary = summary ?? string.Empty,
                taintLabel = taint != null ? taint.ToAuditLabel() : string.Empty,
                taintProvenance = taint != null && taint.IsTainted ? taint.ProvenanceSummary : string.Empty
            });
            PublishStateChanged();
        }

        private int GetPendingConsentCountSafe()
        {
            lock (_consentLock)
            {
                return _pendingOrder.Count;
            }
        }

        private static Dictionary<string, string> NormalizeArguments(IReadOnlyDictionary<string, string> arguments)
        {
            var argsCopy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (arguments != null)
            {
                foreach (var kvp in arguments)
                {
                    if (!string.IsNullOrWhiteSpace(kvp.Key))
                    {
                        argsCopy[kvp.Key.Trim()] = kvp.Value ?? string.Empty;
                    }
                }
            }
            return argsCopy;
        }

        private void PublishStateChanged()
        {
            int pendingCount;
            lock (_consentLock)
            {
                pendingCount = _pendingOrder.Count;
            }
            int auditCount = _storage != null ? _storage.LoadMcpStore().auditLog.Count : 0;
            _eventBus?.Publish(new McpBridgeStateChangedEvent(pendingCount, auditCount));
        }

        private static string BuildArgumentsSummary(Dictionary<string, string> args)
        {
            if (args == null || args.Count == 0) return "default configured paths";
            var parts = new List<string>(args.Count);
            foreach (var kvp in args)
            {
                string val = kvp.Value ?? string.Empty;
                if (val.Length > 48) val = val.Substring(0, 45) + "...";
                parts.Add($"{kvp.Key}={val}");
            }
            return string.Join(", ", parts);
        }

        private static McpPermissionDecision ParseDecision(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return McpPermissionDecision.AskBeforeRun;
            if (string.Equals(raw, "AllowReadOnly", StringComparison.OrdinalIgnoreCase)) return McpPermissionDecision.AllowReadOnly;
            if (string.Equals(raw, "Deny", StringComparison.OrdinalIgnoreCase)) return McpPermissionDecision.Deny;
            return McpPermissionDecision.AskBeforeRun;
        }

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt)
        {
            _isDndSuppressed = evt.IsSuppressed;
        }
    }
}

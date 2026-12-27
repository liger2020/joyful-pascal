using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Storage;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Diagnostics;
using System.Text;
#endif

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Manages local LM Studio CLI discovery, server startup, and model loading strictly on loopback.
    /// Executes lms.exe directly via ProcessStartInfo.ArgumentList (UseShellExecute = false) in
    /// Windows standalone builds and stubs safely in the Unity Editor / test runner.
    /// </summary>
    public sealed class LmStudioProcessManager : ILmStudioProcessManager, ILmStudioVramControl
    {
        public const int MaxModelIdLength = 160;
        public const string PreferredPrimaryModel = "google/gemma-4-e2b";
        public const string PreferredSecondaryModel = "nvidia/nemotron-3-nano-4b";

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private const int ListModelsTimeoutMs = 12_000;
        private const int ServerStartTimeoutMs = 15_000;
        private const int ServerStatusTimeoutMs = 5_000;
        private const int PsTimeoutMs = 8_000;
        private const int ModelLoadTimeoutMs = 90_000;
        private const int ModelUnloadTimeoutMs = 15_000;
#endif

        private readonly ILlmProvider _llmProvider;
        private readonly string _cliPath;
        private string _baseUrl;
        private int _busyFlag;

        public bool IsBusy => Interlocked.CompareExchange(ref _busyFlag, 0, 0) != 0;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        public bool IsCliAvailable => !string.IsNullOrEmpty(_cliPath) && File.Exists(_cliPath);
        public string ActiveCliPath => _cliPath;
#else
        public bool IsCliAvailable => false;
        public string ActiveCliPath => string.Empty;
#endif

        public LmStudioProcessManager(
            ILlmProvider llmProvider = null,
            string baseUrl = DesktopSettingsDto.DefaultLmStudioUrl,
            string cliPathOverride = null)
        {
            _llmProvider = llmProvider;
            _baseUrl = string.IsNullOrWhiteSpace(baseUrl)
                ? DesktopSettingsDto.DefaultLmStudioUrl
                : baseUrl.Trim();
            _cliPath = ResolveCliPath(cliPathOverride);
        }

        /// <summary>
        /// Updates the target LM Studio loopback URL validated before any connection attempt.
        /// </summary>
        public void ConfigureBaseUrl(string baseUrl)
        {
            _baseUrl = string.IsNullOrWhiteSpace(baseUrl)
                ? DesktopSettingsDto.DefaultLmStudioUrl
                : baseUrl.Trim();
        }

        /// <summary>
        /// Validates that <paramref name="modelId"/> matches [a-zA-Z0-9._:/@-]{1,160}
        /// with no leading dash, path traversal (..), whitespace, quotes, or shell metacharacters.
        /// </summary>
        public static bool IsSafeModelIdentifier(string modelId)
        {
            if (string.IsNullOrEmpty(modelId) || modelId.Length > MaxModelIdLength)
            {
                return false;
            }

            if (modelId[0] == '-' || modelId.Contains("..", StringComparison.Ordinal))
            {
                return false;
            }

            for (int i = 0; i < modelId.Length; i++)
            {
                if (!IsAllowedModelChar(modelId[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Parses `lms ls --json` output (ignoring optional leading diagnostic text such as
        /// "Starting local model service..."), retains only `"type": "llm"` entries,
        /// validates identifiers, and orders `google/gemma-4-e2b` then `nvidia/nemotron-3-nano-4b` first.
        /// </summary>
        public static IReadOnlyList<string> ParseLmsLsJson(string json)
        {
            if (!TryExtractJsonArray(json, out List<object> entries))
            {
                return Array.Empty<string>();
            }

            var models = new List<string>(entries.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] is not Dictionary<string, object> entry) continue;
                if (!entry.TryGetValue("type", out object typeObj) ||
                    typeObj is not string typeStr ||
                    !string.Equals(typeStr.Trim(), "llm", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string candidate = ReadFirstString(entry, "modelKey", "path", "indexedModelIdentifier", "id");
                if (!IsSafeModelIdentifier(candidate))
                {
                    continue;
                }

                if (seen.Add(candidate))
                {
                    models.Add(candidate);
                }
            }

            models.Sort(ComparePreferredModelOrder);
            return models;
        }

        /// <summary>
        /// Parses `lms ps --json` output into safe model identifiers.
        /// </summary>
        public static IReadOnlyList<string> ParseLmsPsJson(string json)
        {
            if (!TryExtractJsonArray(json, out List<object> entries))
            {
                return Array.Empty<string>();
            }

            var loaded = new List<string>(entries.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] is not Dictionary<string, object> entry) continue;
                string candidate = ReadFirstString(entry, "identifier", "modelKey", "id", "path");
                if (IsSafeModelIdentifier(candidate) && seen.Add(candidate))
                {
                    loaded.Add(candidate);
                }
            }

            return loaded;
        }

        public async Task<IReadOnlyList<string>> ListDownloadedModelsAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!IsCliAvailable)
            {
                return Array.Empty<string>();
            }

            if (Interlocked.CompareExchange(ref _busyFlag, 1, 0) != 0)
            {
                return Array.Empty<string>();
            }

            try
            {
                return await ListDownloadedModelsCoreAsync(ct);
            }
            finally
            {
                Interlocked.Exchange(ref _busyFlag, 0);
            }
#else
            await Task.CompletedTask;
            return Array.Empty<string>();
#endif
        }

        /// <summary>
        /// Builds safe lms.exe ArgumentList tokens for loading a validated model identifier with optional VRAM tuning.
        /// </summary>
        public static string[] BuildLoadCliArguments(string targetModel, VramLoadOptions loadOptions = null)
        {
            string trimmed = (targetModel ?? string.Empty).Trim();
            if (!IsSafeModelIdentifier(trimmed))
            {
                throw new ArgumentException("Unsafe LM Studio model identifier.", nameof(targetModel));
            }

            var args = new List<string>(8) { "load", trimmed, "-y" };
            if (loadOptions != null)
            {
                if (loadOptions.ContextLength > 0)
                {
                    int safeCtx = loadOptions.KvQuantMode != KvCacheQuantMode.Auto
                        ? LongevityProfileCatalog.ScaleContextLength(loadOptions.ContextLength, loadOptions.KvQuantMode)
                        : Math.Clamp(loadOptions.ContextLength, 512, 65536);
                    args.Add("--context-length");
                    args.Add(safeCtx.ToString(CultureInfo.InvariantCulture));
                }

                if (loadOptions.GpuOffloadRatio >= 0f && !float.IsNaN(loadOptions.GpuOffloadRatio) && !float.IsInfinity(loadOptions.GpuOffloadRatio))
                {
                    float ratio = Math.Clamp(loadOptions.GpuOffloadRatio, 0f, 1f);
                    args.Add("--gpu");
                    args.Add(ratio >= 0.999f ? "max" : ratio.ToString("0.##", CultureInfo.InvariantCulture));
                }

                if (loadOptions.KeepAliveSeconds > 0)
                {
                    int safeTtl = Math.Clamp(loadOptions.KeepAliveSeconds, 30, 86400);
                    args.Add("--ttl");
                    args.Add(safeTtl.ToString(CultureInfo.InvariantCulture));
                }
            }
            return args.ToArray();
        }

        /// <summary>
        /// Builds safe, enum-validated llama.cpp server arguments for F8 1.58-bit / 4-bit KV-cache survival profiles.
        /// Zero user string interpolation.
        /// </summary>
        public static string[] BuildLlamaCppSurvivalArgs(VramLoadOptions loadOptions)
        {
            if (loadOptions == null) return Array.Empty<string>();
            KvQuantProfileSpec spec = LongevityProfileCatalog.GetKvQuantSpec(loadOptions.KvQuantMode);
            var args = new List<string>(8);
            if (loadOptions.ContextLength > 0)
            {
                int safeCtx = LongevityProfileCatalog.ScaleContextLength(loadOptions.ContextLength, loadOptions.KvQuantMode);
                args.Add("-c");
                args.Add(safeCtx.ToString(CultureInfo.InvariantCulture));
            }
            if (loadOptions.KvQuantMode != KvCacheQuantMode.Auto)
            {
                args.Add("--cache-type-k");
                args.Add(spec.KvQuantToken);
                args.Add("--cache-type-v");
                args.Add(spec.KvQuantToken);
            }
            if (loadOptions.FlashAttention || spec.FlashAttention)
            {
                args.Add("-fa");
            }
            return args.ToArray();
        }

        /// <summary>
        /// Builds safe lms.exe ArgumentList tokens for unloading a specific validated model or all loaded models.
        /// </summary>
        public static string[] BuildUnloadCliArguments(string modelId = null)
        {
            string trimmed = (modelId ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                return new[] { "unload", "--all" };
            }

            if (!IsSafeModelIdentifier(trimmed))
            {
                throw new ArgumentException("Unsafe LM Studio model identifier.", nameof(modelId));
            }

            return new[] { "unload", trimmed };
        }

        public Task<LmStudioConnectResult> StartServerAndLoadModelAsync(
            string preferredModelId,
            CancellationToken ct = default)
        {
            return StartServerAndLoadModelAsync(preferredModelId, loadOptions: null, ct);
        }

        public async Task<LmStudioConnectResult> StartServerAndLoadModelAsync(
            string preferredModelId,
            VramLoadOptions loadOptions,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();

            if (!LoopbackUrlValidator.TryValidate(_baseUrl, out Uri baseUri, out string urlErr))
            {
                return new LmStudioConnectResult(
                    success: false,
                    loadedModelId: string.Empty,
                    message: $"Blocked non-loopback LM Studio URL: {urlErr}",
                    discoveredModels: Array.Empty<string>());
            }

            string preferred = (preferredModelId ?? string.Empty).Trim();
            if (preferred.Length > 0 && !IsSafeModelIdentifier(preferred))
            {
                return new LmStudioConnectResult(
                    success: false,
                    loadedModelId: string.Empty,
                    message: "Rejected unsafe LM Studio model identifier.",
                    discoveredModels: Array.Empty<string>());
            }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (Interlocked.CompareExchange(ref _busyFlag, 1, 0) != 0)
            {
                return new LmStudioConnectResult(
                    success: false,
                    loadedModelId: string.Empty,
                    message: "LM Studio operation is already in progress.",
                    discoveredModels: Array.Empty<string>());
            }

            try
            {
                IReadOnlyList<string> alreadyLoaded = _llmProvider != null
                    ? await _llmProvider.DiscoverModelsAsync(_baseUrl, ct)
                    : Array.Empty<string>();

                if (alreadyLoaded != null && alreadyLoaded.Count > 0)
                {
                    if (preferred.Length == 0)
                    {
                        return new LmStudioConnectResult(
                            success: true,
                            loadedModelId: alreadyLoaded[0],
                            message: $"LM Studio already connected ({alreadyLoaded[0]}).",
                            discoveredModels: alreadyLoaded);
                    }

                    string existingMatch = FindMatchingModel(alreadyLoaded, preferred);
                    if (!string.IsNullOrEmpty(existingMatch))
                    {
                        return new LmStudioConnectResult(
                            success: true,
                            loadedModelId: existingMatch,
                            message: $"LM Studio model already loaded ({existingMatch}).",
                            discoveredModels: alreadyLoaded);
                    }
                }

                if (!IsCliAvailable)
                {
                    return new LmStudioConnectResult(
                        success: false,
                        loadedModelId: string.Empty,
                        message: "LM Studio CLI (lms.exe) was not found in %USERPROFILE%\\.lmstudio\\bin.",
                        discoveredModels: alreadyLoaded ?? Array.Empty<string>());
                }

                CliExecutionResult startRes = await RunCliAsync(
                    new[]
                    {
                        "server",
                        "start",
                        "--bind",
                        "127.0.0.1",
                        "--port",
                        baseUri.Port.ToString(CultureInfo.InvariantCulture)
                    },
                    ServerStartTimeoutMs,
                    ct);

                if (!startRes.Succeeded)
                {
                    CliExecutionResult statusRes = await RunCliAsync(new[] { "server", "status" }, ServerStatusTimeoutMs, ct);
                    string combinedStatus = $"{statusRes.StdOut}\n{statusRes.StdErr}";
                    bool running = combinedStatus.IndexOf("not running", StringComparison.OrdinalIgnoreCase) < 0 &&
                                   combinedStatus.IndexOf("running", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (!running)
                    {
                        return new LmStudioConnectResult(
                            success: false,
                            loadedModelId: string.Empty,
                            message: $"Failed to start LM Studio server: {FormatCliFailure(startRes)}",
                            discoveredModels: Array.Empty<string>());
                    }
                }

                string targetModel = preferred;
                if (targetModel.Length == 0)
                {
                    IReadOnlyList<string> downloaded = await ListDownloadedModelsCoreAsync(ct);
                    if (downloaded.Count == 0)
                    {
                        return new LmStudioConnectResult(
                            success: false,
                            loadedModelId: string.Empty,
                            message: "No downloaded LLM models found in LM Studio.",
                            discoveredModels: Array.Empty<string>());
                    }

                    targetModel = downloaded[0];
                }

                CliExecutionResult psBeforeRes = await RunCliAsync(new[] { "ps", "--json" }, PsTimeoutMs, ct);
                IReadOnlyList<string> psBefore = psBeforeRes.Succeeded ? ParseLmsPsJson(psBeforeRes.StdOut) : Array.Empty<string>();
                string preloadedMatch = FindMatchingModel(psBefore, targetModel);

                if (string.IsNullOrEmpty(preloadedMatch))
                {
                    string[] loadArgs = BuildLoadCliArguments(targetModel, loadOptions);
                    CliExecutionResult loadRes = await RunCliAsync(
                        loadArgs,
                        ModelLoadTimeoutMs,
                        ct);

                    if (!loadRes.Succeeded)
                    {
                        return new LmStudioConnectResult(
                            success: false,
                            loadedModelId: string.Empty,
                            message: $"Failed to load '{targetModel}': {FormatCliFailure(loadRes)}",
                            discoveredModels: psBefore);
                    }
                }

                CliExecutionResult psAfterRes = await RunCliAsync(new[] { "ps", "--json" }, PsTimeoutMs, ct);
                IReadOnlyList<string> psAfter = psAfterRes.Succeeded ? ParseLmsPsJson(psAfterRes.StdOut) : Array.Empty<string>();

                IReadOnlyList<string> discoveredAfter = Array.Empty<string>();
                if (_llmProvider != null)
                {
                    discoveredAfter = await _llmProvider.DiscoverModelsAsync(_baseUrl, ct);
                    if (discoveredAfter.Count == 0)
                    {
                        await Task.Delay(300, ct);
                        discoveredAfter = await _llmProvider.DiscoverModelsAsync(_baseUrl, ct);
                    }
                }

                IReadOnlyList<string> finalModels = discoveredAfter != null && discoveredAfter.Count > 0
                    ? discoveredAfter
                    : (psAfter.Count > 0 ? psAfter : new[] { targetModel });

                string activeModel = FindMatchingModel(finalModels, targetModel);
                if (string.IsNullOrEmpty(activeModel))
                {
                    activeModel = finalModels.Count > 0 ? finalModels[0] : targetModel;
                }

                return new LmStudioConnectResult(
                    success: true,
                    loadedModelId: activeModel,
                    message: $"LM Studio ready ({activeModel}).",
                    discoveredModels: finalModels);
            }
            finally
            {
                Interlocked.Exchange(ref _busyFlag, 0);
            }
#else
            _ = baseUri;
            _ = loadOptions;
            await Task.CompletedTask;
            return new LmStudioConnectResult(
                success: false,
                loadedModelId: string.Empty,
                message: "LM Studio CLI auto-start is disabled in Unity Editor.",
                discoveredModels: Array.Empty<string>());
#endif
        }

        public async Task<LmStudioConnectResult> UnloadModelAsync(
            string modelId = null,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();

            string trimmed = (modelId ?? string.Empty).Trim();
            if (trimmed.Length > 0 && !IsSafeModelIdentifier(trimmed))
            {
                return new LmStudioConnectResult(
                    success: false,
                    loadedModelId: string.Empty,
                    message: "Rejected unsafe LM Studio model identifier for unload.",
                    discoveredModels: Array.Empty<string>());
            }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!IsCliAvailable)
            {
                return new LmStudioConnectResult(
                    success: false,
                    loadedModelId: string.Empty,
                    message: "LM Studio CLI (lms.exe) unavailable for model unload.",
                    discoveredModels: Array.Empty<string>());
            }

            if (Interlocked.CompareExchange(ref _busyFlag, 1, 0) != 0)
            {
                return new LmStudioConnectResult(
                    success: false,
                    loadedModelId: string.Empty,
                    message: "LM Studio operation is already in progress.",
                    discoveredModels: Array.Empty<string>());
            }

            try
            {
                string[] unloadArgs = BuildUnloadCliArguments(trimmed);
                CliExecutionResult res = await RunCliAsync(unloadArgs, ModelUnloadTimeoutMs, ct);
                if (!res.Succeeded)
                {
                    return new LmStudioConnectResult(
                        success: false,
                        loadedModelId: string.Empty,
                        message: $"LM Studio unload failed: {FormatCliFailure(res)}",
                        discoveredModels: Array.Empty<string>());
                }

                string targetLabel = trimmed.Length > 0 ? trimmed : "all models";
                return new LmStudioConnectResult(
                    success: true,
                    loadedModelId: string.Empty,
                    message: $"Unloaded LM Studio {targetLabel} to free Slot 2 VRAM.",
                    discoveredModels: Array.Empty<string>());
            }
            finally
            {
                Interlocked.Exchange(ref _busyFlag, 0);
            }
#else
            await Task.CompletedTask;
            return new LmStudioConnectResult(
                success: true,
                loadedModelId: string.Empty,
                message: "LM Studio CLI unload simulated in Unity Editor.",
                discoveredModels: Array.Empty<string>());
#endif
        }

        private static string ResolveCliPath(string cliPathOverride)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!string.IsNullOrWhiteSpace(cliPathOverride))
            {
                return cliPathOverride.Trim();
            }

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrWhiteSpace(userProfile)
                ? string.Empty
                : Path.Combine(userProfile, ".lmstudio", "bin", "lms.exe");
#else
            _ = cliPathOverride;
            return string.Empty;
#endif
        }

        private static bool IsAllowedModelChar(char ch)
        {
            return (ch >= 'a' && ch <= 'z') ||
                   (ch >= 'A' && ch <= 'Z') ||
                   (ch >= '0' && ch <= '9') ||
                   ch == '.' ||
                   ch == '_' ||
                   ch == ':' ||
                   ch == '/' ||
                   ch == '@' ||
                   ch == '-';
        }

        private static int ComparePreferredModelOrder(string a, string b)
        {
            int rankA = GetPreferenceRank(a);
            int rankB = GetPreferenceRank(b);
            if (rankA != rankB)
            {
                return rankA.CompareTo(rankB);
            }

            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static int GetPreferenceRank(string modelId)
        {
            if (string.Equals(modelId, PreferredPrimaryModel, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }
            if (string.Equals(modelId, PreferredSecondaryModel, StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }
            return 2;
        }

        private static bool TryExtractJsonArray(string rawOutput, out List<object> array)
        {
            array = null;
            if (string.IsNullOrWhiteSpace(rawOutput))
            {
                return false;
            }

            if (MiniJson.TryDeserialize(rawOutput, out object parsed, out _) && parsed is List<object> directList)
            {
                array = directList;
                return true;
            }

            // lms.exe can emit a diagnostic preamble ("Starting local model service...") before '['.
            int scanFrom = 0;
            while (scanFrom < rawOutput.Length)
            {
                int bracketIdx = rawOutput.IndexOf('[', scanFrom);
                if (bracketIdx < 0)
                {
                    break;
                }

                string candidate = rawOutput.Substring(bracketIdx);
                if (MiniJson.TryDeserialize(candidate, out object sliceParsed, out _) &&
                    sliceParsed is List<object> sliceList)
                {
                    array = sliceList;
                    return true;
                }

                scanFrom = bracketIdx + 1;
            }

            return false;
        }

        private static string ReadFirstString(Dictionary<string, object> dict, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                if (dict.TryGetValue(keys[i], out object val) && val is string str)
                {
                    string trimmed = str.Trim();
                    if (trimmed.Length > 0)
                    {
                        return trimmed;
                    }
                }
            }

            return string.Empty;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private readonly struct CliExecutionResult
        {
            public readonly int ExitCode;
            public readonly string StdOut;
            public readonly string StdErr;
            public readonly bool TimedOut;

            public bool Succeeded => !TimedOut && ExitCode == 0;

            public CliExecutionResult(int exitCode, string stdOut, string stdErr, bool timedOut)
            {
                ExitCode = exitCode;
                StdOut = stdOut ?? string.Empty;
                StdErr = stdErr ?? string.Empty;
                TimedOut = timedOut;
            }
        }

        private async Task<IReadOnlyList<string>> ListDownloadedModelsCoreAsync(CancellationToken ct)
        {
            CliExecutionResult res = await RunCliAsync(new[] { "ls", "--json" }, ListModelsTimeoutMs, ct);
            return res.Succeeded ? ParseLmsLsJson(res.StdOut) : Array.Empty<string>();
        }

        private async Task<CliExecutionResult> RunCliAsync(string[] args, int timeoutMs, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            return await Task.Run(() =>
            {
                var psi = new ProcessStartInfo
                {
                    FileName = _cliPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                if (args != null)
                {
                    for (int i = 0; i < args.Length; i++)
                    {
                        psi.ArgumentList.Add(args[i]);
                    }
                }

                using var timeoutCts = new CancellationTokenSource(timeoutMs);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    return new CliExecutionResult(-1, string.Empty, "Failed to start lms.exe.", false);
                }

                using var killRegistration = linkedCts.Token.Register(() => TryKillProcess(proc));

                Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                Task<string> errTask = proc.StandardError.ReadToEndAsync();

                while (!proc.WaitForExit(100))
                {
                    if (linkedCts.IsCancellationRequested)
                    {
                        TryKillProcess(proc);
                        break;
                    }
                }

                ct.ThrowIfCancellationRequested();

                bool timedOut = timeoutCts.IsCancellationRequested;
                string stdOut = WaitReadSafe(outTask);
                string stdErr = WaitReadSafe(errTask);
                int exitCode = timedOut ? -1 : proc.ExitCode;

                return new CliExecutionResult(exitCode, stdOut, stdErr, timedOut);
            }, ct);
        }

        private static string WaitReadSafe(Task<string> readTask)
        {
            try
            {
                return readTask.Wait(1000) ? readTask.Result : string.Empty;
            }
            catch (Exception ex) when (ex is AggregateException || ex is OperationCanceledException || ex is ObjectDisposedException)
            {
                return string.Empty;
            }
        }

        private static void TryKillProcess(Process proc)
        {
            try
            {
                if (proc != null && !proc.HasExited)
                {
                    proc.Kill();
                }
            }
            catch (Exception)
            {
                // Best-effort child CLI helper termination
            }
        }

        private static string FindMatchingModel(IReadOnlyList<string> available, string target)
        {
            if (available == null || available.Count == 0 || string.IsNullOrWhiteSpace(target))
            {
                return string.Empty;
            }

            for (int i = 0; i < available.Count; i++)
            {
                string item = available[i];
                if (string.Equals(item, target, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }

            for (int i = 0; i < available.Count; i++)
            {
                string item = available[i];
                if (item.StartsWith(target + "@", StringComparison.OrdinalIgnoreCase) ||
                    target.StartsWith(item + "@", StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }

            return string.Empty;
        }

        private static string FormatCliFailure(CliExecutionResult res)
        {
            if (res.TimedOut)
            {
                return "CLI command timed out.";
            }

            string err = !string.IsNullOrWhiteSpace(res.StdErr) ? res.StdErr.Trim() : res.StdOut.Trim();
            if (err.Length > 180)
            {
                err = err.Substring(0, 177) + "...";
            }

            return string.IsNullOrEmpty(err) ? $"exit code {res.ExitCode}" : err;
        }
#endif
    }
}

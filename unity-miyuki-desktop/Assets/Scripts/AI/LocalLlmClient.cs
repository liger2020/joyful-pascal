using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;
using UnityEngine.Networking;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Incremental SSE stream decoder translating UTF-8 byte/text chunks into parsed
    /// Shiba Miyuki emotion/gesture/clean-text snapshots.
    /// </summary>
    public sealed class SseStreamAccumulator
    {
        private readonly Decoder _utf8Decoder = Encoding.UTF8.GetDecoder();
        private readonly char[] _charScratch = new char[4096];
        private readonly StringBuilder _lineBuffer = new StringBuilder(512);
        private readonly StringBuilder _rawText = new StringBuilder(512);

        public string RawText => _rawText.ToString();
        public string LatestCleanText { get; private set; } = string.Empty;
        public int ChunkEventCount { get; private set; }
        public bool IsDone { get; private set; }

        public ParsedCompanionReply GetFinalParsed()
        {
            return EmotionGestureParser.Parse(_rawText.ToString());
        }

        public void FeedBytes(byte[] bytes, int count, Action<string> onPartialCleanText)
        {
            FeedBytes(bytes, count, onPartialCleanText, onPartialParsed: null);
        }

        public void FeedBytes(
            byte[] bytes,
            int count,
            Action<string> onPartialCleanText,
            Action<ParsedCompanionReply> onPartialParsed)
        {
            if (bytes == null || count <= 0) return;

            int offset = 0;
            while (offset < count)
            {
                int slice = Math.Min(count - offset, 2048);
                int maxChars = Encoding.UTF8.GetMaxCharCount(slice);
                char[] target = maxChars <= _charScratch.Length ? _charScratch : new char[maxChars];
                int charsDecoded = _utf8Decoder.GetChars(bytes, offset, slice, target, 0, flush: false);
                if (charsDecoded > 0)
                {
                    _lineBuffer.Append(target, 0, charsDecoded);
                    DrainCompleteLines(onPartialCleanText, onPartialParsed);
                }

                offset += slice;
            }
        }

        public void FeedTextChunk(string chunk, Action<string> onPartialCleanText)
        {
            FeedTextChunk(chunk, onPartialCleanText, onPartialParsed: null);
        }

        public void FeedTextChunk(
            string chunk,
            Action<string> onPartialCleanText,
            Action<ParsedCompanionReply> onPartialParsed)
        {
            if (string.IsNullOrEmpty(chunk)) return;

            _lineBuffer.Append(chunk);
            DrainCompleteLines(onPartialCleanText, onPartialParsed);
        }

        public void Complete(Action<string> onPartialCleanText)
        {
            Complete(onPartialCleanText, onPartialParsed: null);
        }

        public void Complete(
            Action<string> onPartialCleanText,
            Action<ParsedCompanionReply> onPartialParsed)
        {
            if (_lineBuffer.Length == 0) return;

            string trailing = _lineBuffer.ToString().TrimEnd('\r');
            _lineBuffer.Clear();
            ProcessLine(trailing, onPartialCleanText, onPartialParsed);
        }

        private void DrainCompleteLines(
            Action<string> onPartialCleanText,
            Action<ParsedCompanionReply> onPartialParsed)
        {
            int scanFrom = 0;
            for (int i = 0; i < _lineBuffer.Length; i++)
            {
                if (_lineBuffer[i] != '\n') continue;

                int length = i - scanFrom;
                string line = length > 0 ? _lineBuffer.ToString(scanFrom, length).TrimEnd('\r') : string.Empty;
                ProcessLine(line, onPartialCleanText, onPartialParsed);
                scanFrom = i + 1;
            }

            if (scanFrom > 0)
            {
                _lineBuffer.Remove(0, scanFrom);
            }
        }

        private void ProcessLine(
            string line,
            Action<string> onPartialCleanText,
            Action<ParsedCompanionReply> onPartialParsed)
        {
            if (IsDone || string.IsNullOrWhiteSpace(line)) return;

            if (!LocalLlmClient.TryParseSseLine(line, out string deltaContent, out bool isDone))
            {
                return;
            }

            if (isDone)
            {
                IsDone = true;
                return;
            }

            if (string.IsNullOrEmpty(deltaContent)) return;

            ChunkEventCount++;
            _rawText.Append(deltaContent);
            ParsedCompanionReply parsed = EmotionGestureParser.Parse(_rawText.ToString());
            onPartialParsed?.Invoke(parsed);
            if (parsed.CleanText.Length > 0 &&
                !string.Equals(parsed.CleanText, LatestCleanText, StringComparison.Ordinal))
            {
                LatestCleanText = parsed.CleanText;
                onPartialCleanText?.Invoke(LatestCleanText);
            }
        }
    }

    /// <summary>
    /// Local loopback OpenAI-compatible LM Studio client with strict URL allowlist enforcement,
    /// redirect refusal, streaming SSE delta parsing, and seamless offline persona fallback.
    /// </summary>
    public sealed class LocalLlmClient : ILlmProvider
    {
        public const int DiscoverTimeoutSeconds = 3;
        public const int ChatTimeoutSeconds = 30;
        public const int MaxAllowedHistoryTurns = 40;

        private readonly ISystemClock _clock;
        private readonly LocalPersonaFallback _fallback;
        private readonly CompanionEventBus _eventBus;

        public LlmConnectionState LastConnectionState { get; private set; } = LlmConnectionState.Unknown;
        public string ActiveBackendLabel { get; private set; } = "Offline Persona";
        public string LastStatusNote { get; private set; } = string.Empty;

        public LocalLlmClient(
            ISystemClock clock = null,
            LocalPersonaFallback fallback = null,
            CompanionEventBus eventBus = null)
        {
            _clock = clock ?? new SystemClock();
            _fallback = fallback ?? new LocalPersonaFallback(_clock);
            _eventBus = eventBus;
        }

        /// <summary>
        /// Discovers loaded models from a validated loopback /v1/models endpoint.
        /// Never issues outbound requests to non-loopback addresses.
        /// </summary>
        public async Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();

            if (!TryBuildV1Endpoint(baseUrl, "/v1/models", out Uri endpointUri, out string urlError))
            {
                UpdateStatus(LlmConnectionState.Error, "Offline Persona", $"Blocked non-loopback LLM URL: {urlError}");
                return Array.Empty<string>();
            }

            UpdateStatus(LlmConnectionState.Discovering, ActiveBackendLabel, "Checking local LM Studio models...");

            using (UnityWebRequest request = UnityWebRequest.Get(endpointUri.AbsoluteUri))
            {
                request.redirectLimit = 0;
                request.timeout = DiscoverTimeoutSeconds;

                await SendAndWaitAsync(request, ct);
                ct.ThrowIfCancellationRequested();

                if (request.result != UnityWebRequest.Result.Success ||
                    request.responseCode < 200 ||
                    request.responseCode >= 300)
                {
                    string reason = !string.IsNullOrEmpty(request.error)
                        ? request.error
                        : $"HTTP {request.responseCode}";
                    UpdateStatus(LlmConnectionState.FallbackOffline, "Offline Persona", $"LM Studio unreachable ({reason}).");
                    return Array.Empty<string>();
                }

                IReadOnlyList<string> models = ParseModelsResponseJson(request.downloadHandler?.text);
                if (models.Count == 0)
                {
                    UpdateStatus(LlmConnectionState.FallbackOffline, "Offline Persona", "LM Studio returned 0 loaded models.");
                }
                else
                {
                    UpdateStatus(LlmConnectionState.Connected, $"LM Studio ({models[0]})", $"Discovered {models.Count} local model(s).");
                }

                return models;
            }
        }

        /// <summary>
        /// Streams a chat completion from loopback LM Studio or falls back seamlessly to the local Miyuki persona.
        /// </summary>
        public async Task<LlmChatResponse> StreamChatAsync(
            LlmChatRequest request,
            Action<string> onPartialCleanText,
            CancellationToken ct = default)
        {
            return await StreamChatAsync(request, onPartialCleanText, onPartialParsed: null, ct);
        }

        public async Task<LlmChatResponse> StreamChatAsync(
            LlmChatRequest request,
            Action<string> onPartialCleanText,
            Action<ParsedCompanionReply> onPartialParsed,
            CancellationToken ct = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            ct.ThrowIfCancellationRequested();

            if (!request.LlmEnabled || string.IsNullOrWhiteSpace(request.BaseUrl))
            {
                return RunOfflineFallback(
                    request,
                    onPartialCleanText,
                    onPartialParsed,
                    LlmConnectionState.Disabled,
                    "Local LLM disabled; using offline Shiba Miyuki persona.");
            }

            if (!TryBuildV1Endpoint(request.BaseUrl, "/v1/chat/completions", out Uri chatUri, out string urlError))
            {
                return RunOfflineFallback(
                    request,
                    onPartialCleanText,
                    onPartialParsed,
                    LlmConnectionState.FallbackOffline,
                    $"Blocked non-loopback LLM URL ({urlError}); using offline Shiba Miyuki persona.");
            }

            string resolvedModel = (request.Model ?? string.Empty).Trim();
            if (resolvedModel.Length == 0)
            {
                IReadOnlyList<string> discovered = await DiscoverModelsAsync(request.BaseUrl, ct);
                if (discovered.Count == 0)
                {
                    return RunOfflineFallback(
                        request,
                        onPartialCleanText,
                        onPartialParsed,
                        LlmConnectionState.FallbackOffline,
                        "LM Studio unreachable or 0 models loaded; using offline Shiba Miyuki persona.");
                }

                resolvedModel = discovered[0];
            }

            string payloadJson = BuildChatCompletionsPayloadJson(request, resolvedModel);
            byte[] payloadBytes = Encoding.UTF8.GetBytes(payloadJson);
            var accumulator = new SseStreamAccumulator();
            float startSeconds = _clock.RealtimeSinceStartup;

            using (var uploadHandler = new UploadHandlerRaw(payloadBytes))
            using (var sseHandler = new SseDownloadHandler(accumulator, onPartialCleanText, onPartialParsed))
            using (var webRequest = new UnityWebRequest(chatUri.AbsoluteUri, UnityWebRequest.kHttpVerbPOST))
            {
                uploadHandler.contentType = "application/json";
                webRequest.uploadHandler = uploadHandler;
                webRequest.downloadHandler = sseHandler;
                webRequest.disposeUploadHandlerOnDispose = false;
                webRequest.disposeDownloadHandlerOnDispose = false;
                webRequest.redirectLimit = 0;
                webRequest.timeout = ChatTimeoutSeconds;

                await SendAndWaitAsync(webRequest, ct);
                ct.ThrowIfCancellationRequested();

                accumulator.Complete(onPartialCleanText, onPartialParsed);

                bool requestSucceeded = webRequest.result == UnityWebRequest.Result.Success &&
                                        webRequest.responseCode >= 200 &&
                                        webRequest.responseCode < 300;

                if (!requestSucceeded || string.IsNullOrWhiteSpace(accumulator.RawText))
                {
                    string reason = !requestSucceeded
                        ? (!string.IsNullOrEmpty(webRequest.error) ? webRequest.error : $"HTTP {webRequest.responseCode}")
                        : "Empty response stream";

                    if (string.IsNullOrEmpty(accumulator.LatestCleanText))
                    {
                        return RunOfflineFallback(
                            request,
                            onPartialCleanText,
                            onPartialParsed,
                            LlmConnectionState.FallbackOffline,
                            $"LM Studio error ({reason}); using offline Shiba Miyuki persona.");
                    }
                }
            }

            ParsedCompanionReply finalParsed = accumulator.GetFinalParsed();
            onPartialParsed?.Invoke(finalParsed);
            if (finalParsed.CleanText.Length > 0 &&
                !string.Equals(finalParsed.CleanText, accumulator.LatestCleanText, StringComparison.Ordinal))
            {
                onPartialCleanText?.Invoke(finalParsed.CleanText);
            }

            float elapsed = Math.Max(0.05f, _clock.RealtimeSinceStartup - startSeconds);
            float estimatedTokens = accumulator.ChunkEventCount > 0
                ? accumulator.ChunkEventCount
                : Math.Max(1f, finalParsed.CleanText.Length / 4f);
            float tokensPerSec = estimatedTokens / elapsed;

            string backendLabel = $"LM Studio ({resolvedModel})";
            UpdateStatus(LlmConnectionState.Connected, backendLabel, "Connected to local LM Studio.");

            return new LlmChatResponse(
                accumulator.RawText,
                finalParsed.CleanText,
                finalParsed.Emotion,
                finalParsed.Gesture,
                usedFallback: false,
                statusNote: "Local LM Studio",
                tokensPerSec: tokensPerSec,
                modelUsed: resolvedModel,
                spokenJapaneseText: finalParsed.SpokenJapaneseText);
        }

        /// <summary>
        /// Parses OpenAI /v1/models JSON ("data": [{"id": "..."}]) without regex pitfalls.
        /// </summary>
        public static IReadOnlyList<string> ParseModelsResponseJson(string json)
        {
            if (!MiniJson.TryDeserialize(json, out object root, out _))
            {
                return Array.Empty<string>();
            }

            if (root is not Dictionary<string, object> rootObj ||
                !rootObj.TryGetValue("data", out object dataRaw) ||
                dataRaw is not List<object> dataList)
            {
                return Array.Empty<string>();
            }

            var models = new List<string>(dataList.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < dataList.Count; i++)
            {
                if (dataList[i] is Dictionary<string, object> entry &&
                    entry.TryGetValue("id", out object idObj) &&
                    idObj is string idStr)
                {
                    string trimmed = idStr.Trim();
                    if (trimmed.Length > 0 && seen.Add(trimmed))
                    {
                        models.Add(trimmed);
                    }
                }
            }

            return models;
        }

        /// <summary>
        /// Parses a single SSE line ("data: {...}" or "data: [DONE]") and extracts choices[0].delta.content.
        /// </summary>
        public static bool TryParseSseLine(string line, out string deltaContent, out bool isDone)
        {
            deltaContent = null;
            isDone = false;

            if (string.IsNullOrWhiteSpace(line)) return false;

            string trimmed = line.TrimStart();
            if (trimmed.StartsWith(":", StringComparison.Ordinal) ||
                !trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string payload = trimmed.Substring(5).Trim();
            if (payload.Length == 0) return false;

            if (string.Equals(payload, "[DONE]", StringComparison.Ordinal))
            {
                isDone = true;
                return true;
            }

            if (!MiniJson.TryDeserialize(payload, out object root, out _))
            {
                return false;
            }

            if (root is not Dictionary<string, object> rootObj ||
                !rootObj.TryGetValue("choices", out object choicesRaw) ||
                choicesRaw is not List<object> choices ||
                choices.Count == 0 ||
                choices[0] is not Dictionary<string, object> firstChoice)
            {
                return false;
            }

            if (firstChoice.TryGetValue("delta", out object deltaRaw) &&
                deltaRaw is Dictionary<string, object> deltaObj &&
                deltaObj.TryGetValue("content", out object deltaContentObj) &&
                deltaContentObj is string deltaText)
            {
                deltaContent = deltaText;
                return deltaText.Length > 0;
            }

            if (firstChoice.TryGetValue("message", out object msgRaw) &&
                msgRaw is Dictionary<string, object> msgObj &&
                msgObj.TryGetValue("content", out object msgContentObj) &&
                msgContentObj is string msgText)
            {
                deltaContent = msgText;
                return msgText.Length > 0;
            }

            return false;
        }

        /// <summary>
        /// Serializes an OpenAI /v1/chat/completions streaming request payload containing
        /// system prompt + pinned memories + trimmed conversation history + current user message.
        /// </summary>
        public static string BuildChatCompletionsPayloadJson(LlmChatRequest request, string resolvedModel)
        {
            string systemContent = ComposeSystemPrompt(
                request.SystemPrompt,
                request.PinnedMemories,
                request.PreferBilingualJapanese);
            var messages = new List<object>
            {
                new Dictionary<string, object>
                {
                    { "role", "system" },
                    { "content", systemContent }
                }
            };

            if (request.History != null && request.History.Count > 0)
            {
                int maxTurns = Math.Clamp(request.MaxHistoryTurns, 0, MaxAllowedHistoryTurns);
                int startIndex = Math.Max(0, request.History.Count - maxTurns);
                for (int i = startIndex; i < request.History.Count; i++)
                {
                    LlmChatTurn turn = request.History[i];
                    if (turn == null || string.IsNullOrWhiteSpace(turn.Content)) continue;

                    string role = NormalizeChatRole(turn.Role);
                    messages.Add(new Dictionary<string, object>
                    {
                        { "role", role },
                        { "content", turn.Content }
                    });
                }
            }

            if (!string.IsNullOrWhiteSpace(request.UserMessage))
            {
                messages.Add(new Dictionary<string, object>
                {
                    { "role", "user" },
                    { "content", request.UserMessage.Trim() }
                });
            }

            float temp = float.IsNaN(request.Temperature) || float.IsInfinity(request.Temperature)
                ? 0.65f
                : Math.Clamp(request.Temperature, 0f, 2f);
            int maxTokens = Math.Clamp(request.MaxTokens, 32, 2048);

            var payload = new Dictionary<string, object>
            {
                { "model", string.IsNullOrWhiteSpace(resolvedModel) ? "local-model" : resolvedModel.Trim() },
                { "messages", messages },
                { "temperature", Math.Round(temp, 3, MidpointRounding.AwayFromZero) },
                { "max_tokens", maxTokens },
                { "stream", true }
            };

            return MiniJson.Serialize(payload, prettyPrint: false);
        }

        private LlmChatResponse RunOfflineFallback(
            LlmChatRequest request,
            Action<string> onPartialCleanText,
            Action<ParsedCompanionReply> onPartialParsed,
            LlmConnectionState state,
            string statusNote)
        {
            UpdateStatus(state, "Offline Persona", statusNote);

            string raw = _fallback.GenerateReply(
                request.UserMessage,
                request.PinnedMemories,
                request.PreferBilingualJapanese);
            ParsedCompanionReply parsed = EmotionGestureParser.Parse(raw);
            onPartialParsed?.Invoke(parsed);
            EmitFallbackTokens(parsed.CleanText, onPartialCleanText);

            return new LlmChatResponse(
                raw,
                parsed.CleanText,
                parsed.Emotion,
                parsed.Gesture,
                usedFallback: true,
                statusNote: statusNote,
                tokensPerSec: 0f,
                modelUsed: "offline-miyuki-persona",
                spokenJapaneseText: parsed.SpokenJapaneseText);
        }

        private static void EmitFallbackTokens(string cleanText, Action<string> onPartialCleanText)
        {
            if (onPartialCleanText == null || string.IsNullOrEmpty(cleanText)) return;

            int step = Math.Max(12, cleanText.Length / 4);
            for (int end = step; end < cleanText.Length; end += step)
            {
                int spaceIdx = cleanText.IndexOf(' ', end);
                if (spaceIdx > 0 && spaceIdx < cleanText.Length - 1)
                {
                    onPartialCleanText(cleanText.Substring(0, spaceIdx));
                    end = spaceIdx;
                }
            }

            onPartialCleanText(cleanText);
        }

        private void UpdateStatus(LlmConnectionState state, string backendLabel, string statusNote)
        {
            LastConnectionState = state;
            ActiveBackendLabel = backendLabel ?? "Offline Persona";
            LastStatusNote = statusNote ?? string.Empty;
            _eventBus?.Publish(new LlmStatusChangedEvent(LastConnectionState, ActiveBackendLabel, LastStatusNote));
        }

        private static bool TryBuildV1Endpoint(string baseUrl, string v1Path, out Uri endpointUri, out string error)
        {
            endpointUri = null;
            if (!LoopbackUrlValidator.TryValidate(baseUrl, out Uri validatedBase, out error))
            {
                return false;
            }

            string normalizedPath = v1Path;
            string existingPath = validatedBase.AbsolutePath.TrimEnd('/');
            if (existingPath.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) &&
                v1Path.StartsWith("/v1/", StringComparison.OrdinalIgnoreCase))
            {
                normalizedPath = v1Path.Substring(3);
            }

            return LoopbackUrlValidator.TryBuildEndpointUri(baseUrl, normalizedPath, out endpointUri, out error);
        }

        private static string ComposeSystemPrompt(
            string systemPrompt,
            IReadOnlyList<string> pinnedMemories,
            bool preferBilingualJapanese = false)
        {
            string basePrompt = string.IsNullOrWhiteSpace(systemPrompt)
                ? CompanionSettingsDto.DefaultSystemPrompt
                : systemPrompt.Trim();

            bool hasMemories = pinnedMemories != null && pinnedMemories.Count > 0;
            if (!hasMemories && !preferBilingualJapanese)
            {
                return basePrompt;
            }

            var sb = new StringBuilder(basePrompt.Length + 320);
            sb.Append(basePrompt);

            if (preferBilingualJapanese)
            {
                sb.Append("\n\nBilingual Voice Mode: Include a natural, polite Japanese spoken version in [jp:...] right after the emotion and gesture tags, followed by the concise English subtitle, e.g. [emotion:happy][gesture:Wave][jp:おはようございます。] Good morning!");
            }

            if (hasMemories)
            {
                bool wroteHeader = false;
                for (int i = 0; i < pinnedMemories.Count && i < 50; i++)
                {
                    string mem = pinnedMemories[i];
                    if (string.IsNullOrWhiteSpace(mem)) continue;

                    if (!wroteHeader)
                    {
                        sb.Append("\n\nPinned User Memories:");
                        wroteHeader = true;
                    }

                    sb.Append("\n- ").Append(mem.Trim());
                }
            }

            return sb.ToString();
        }

        private static string NormalizeChatRole(string role)
        {
            if (string.IsNullOrWhiteSpace(role)) return "user";
            switch (role.Trim().ToLowerInvariant())
            {
                case "assistant": return "assistant";
                case "system": return "system";
                default: return "user";
            }
        }

        private static async Task SendAndWaitAsync(UnityWebRequest request, CancellationToken ct)
        {
            UnityWebRequestAsyncOperation op = request.SendWebRequest();
            if (op.isDone) return;

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Action<AsyncOperation> onCompleted = _ => tcs.TrySetResult(true);
            op.completed += onCompleted;
            if (op.isDone)
            {
                op.completed -= onCompleted;
                return;
            }

            using (ct.Register(() => tcs.TrySetCanceled(ct)))
            {
                try
                {
                    await tcs.Task;
                }
                finally
                {
                    op.completed -= onCompleted;
                    if (!op.isDone)
                    {
                        request.Abort();
                    }
                }
            }
        }

        private sealed class SseDownloadHandler : DownloadHandlerScript
        {
            private readonly SseStreamAccumulator _accumulator;
            private readonly Action<string> _onPartialCleanText;
            private readonly Action<ParsedCompanionReply> _onPartialParsed;

            public SseDownloadHandler(
                SseStreamAccumulator accumulator,
                Action<string> onPartialCleanText,
                Action<ParsedCompanionReply> onPartialParsed = null)
                : base(new byte[4096])
            {
                _accumulator = accumulator;
                _onPartialCleanText = onPartialCleanText;
                _onPartialParsed = onPartialParsed;
            }

            protected override bool ReceiveData(byte[] data, int dataLength)
            {
                if (data != null && dataLength > 0)
                {
                    _accumulator.FeedBytes(data, dataLength, _onPartialCleanText, _onPartialParsed);
                }

                return true;
            }

            protected override void CompleteContent()
            {
                _accumulator.Complete(_onPartialCleanText, _onPartialParsed);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Storage;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Supported local loopback LLM inference server backends.
    /// </summary>
    public enum LlmBackendKind
    {
        LmStudio = 0,
        Ollama = 1,
        LlamaCpp = 2
    }

    public static class LlmBackendHelper
    {
        public static LlmBackendKind ParseBackendKind(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return LlmBackendKind.LmStudio;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(".", "").Replace(" ", "");
            return n switch
            {
                "ollama" => LlmBackendKind.Ollama,
                "llamacpp" => LlmBackendKind.LlamaCpp,
                _ => LlmBackendKind.LmStudio
            };
        }

        public static string ToConfigString(LlmBackendKind kind) => kind switch
        {
            LlmBackendKind.Ollama => "Ollama",
            LlmBackendKind.LlamaCpp => "LlamaCpp",
            _ => "LmStudio"
        };

        public static string ToDisplayName(LlmBackendKind kind) => kind switch
        {
            LlmBackendKind.Ollama => "Ollama",
            LlmBackendKind.LlamaCpp => "llama.cpp",
            _ => "LM Studio"
        };
    }

    /// <summary>
    /// Connection state for the local loopback LLM provider.
    /// </summary>
    public enum LlmConnectionState
    {
        Unknown = 0,
        Disabled = 1,
        Discovering = 2,
        Connected = 3,
        FallbackOffline = 4,
        Error = 5
    }

    /// <summary>
    /// Single prior conversation turn sent to the local LLM chat completions endpoint.
    /// </summary>
    public sealed class LlmChatTurn
    {
        public string Role { get; }
        public string Content { get; }

        public LlmChatTurn(string role, string content)
        {
            Role = string.IsNullOrWhiteSpace(role) ? "user" : role.Trim().ToLowerInvariant();
            Content = content ?? string.Empty;
        }
    }

    /// <summary>
    /// Request parameters for streaming a Shiba Miyuki chat response.
    /// </summary>
    public sealed class LlmChatRequest
    {
        public string BaseUrl { get; set; } = "http://127.0.0.1:1234";
        public LlmBackendKind BackendKind { get; set; } = LlmBackendKind.LmStudio;
        public string Model { get; set; } = string.Empty;
        public string SystemPrompt { get; set; } = string.Empty;
        public string UserMessage { get; set; } = string.Empty;
        public IReadOnlyList<string> PinnedMemories { get; set; }
        public IReadOnlyList<MemoryBlockDto> MemoryBlocks { get; set; }
        public IReadOnlyList<LlmChatTurn> History { get; set; }
        public float Temperature { get; set; } = 0.65f;
        public int MaxTokens { get; set; } = 256;
        public int MaxHistoryTurns { get; set; } = 12;
        public bool LlmEnabled { get; set; } = true;
        public bool PreferBilingualJapanese { get; set; }
        public bool IncludeAssistantActions { get; set; }
        public string ImageBase64Jpeg { get; set; }
        public string ImageMimeType { get; set; } = "image/jpeg";
        public IReadOnlyList<string> RagContextChunks { get; set; }
        public string CompanionStateContextLine { get; set; }
        public int TimeoutSeconds { get; set; }

        // U14 3-Slot VRAM Budget Scheduler & Taint Provenance metadata
        public string PersonaCacheSlotId { get; set; } = "chat";
        public VramLeasePriority RequestPriority { get; set; } = VramLeasePriority.Normal;
        public McpTaintContext ContextTaint { get; set; } = McpTaintContext.Clean;
        public bool EnablePromptPrefixCache { get; set; } = true;
        public int TargetContextLength { get; set; }
        public string LeaseOwnerTag { get; set; } = "LocalLlm";
    }

    /// <summary>
    /// Completed response from an LLM provider or offline Shiba Miyuki persona fallback.
    /// </summary>
    public sealed class LlmChatResponse
    {
        public string RawText { get; }
        public string CleanText { get; }
        public string Emotion { get; }
        public string Gesture { get; }
        public string SpokenJapaneseText { get; }
        public bool UsedFallback { get; }
        public string StatusNote { get; }
        public float TokensPerSec { get; }
        public string ModelUsed { get; }

        public LlmChatResponse(
            string rawText,
            string cleanText,
            string emotion,
            string gesture,
            bool usedFallback,
            string statusNote,
            float tokensPerSec,
            string modelUsed)
            : this(rawText, cleanText, emotion, gesture, usedFallback, statusNote, tokensPerSec, modelUsed, string.Empty)
        {
        }

        public LlmChatResponse(
            string rawText,
            string cleanText,
            string emotion,
            string gesture,
            bool usedFallback,
            string statusNote,
            float tokensPerSec,
            string modelUsed,
            string spokenJapaneseText)
        {
            RawText = rawText ?? string.Empty;
            CleanText = cleanText ?? string.Empty;
            Emotion = emotion ?? EmotionGestureParser.DefaultEmotion;
            Gesture = gesture ?? EmotionGestureParser.DefaultGesture;
            UsedFallback = usedFallback;
            StatusNote = statusNote ?? string.Empty;
            TokensPerSec = tokensPerSec;
            ModelUsed = modelUsed ?? string.Empty;
            SpokenJapaneseText = spokenJapaneseText ?? string.Empty;
        }
    }

    /// <summary>
    /// Extensible abstraction for local loopback LLM chat backends (e.g., LM Studio, llama.cpp, Ollama).
    /// </summary>
    public interface ILlmProvider
    {
        LlmConnectionState LastConnectionState { get; }
        string ActiveBackendLabel { get; }

        Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default);

        Task<IReadOnlyList<string>> DiscoverModelsAsync(
            string baseUrl,
            LlmBackendKind backend,
            CancellationToken ct = default);

        Task<bool> WarmupAsync(
            string baseUrl,
            LlmBackendKind backend = LlmBackendKind.LmStudio,
            string model = null,
            CancellationToken ct = default);

        Task<LlmChatResponse> StreamChatAsync(
            LlmChatRequest request,
            Action<string> onPartialCleanText,
            CancellationToken ct = default);
    }
}

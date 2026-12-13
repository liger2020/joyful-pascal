using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Outcome of attempting to start LM Studio's local loopback server and load a model.
    /// </summary>
    public sealed class LmStudioConnectResult
    {
        public bool Success { get; }
        public string LoadedModelId { get; }
        public string Message { get; }
        public IReadOnlyList<string> DiscoveredModels { get; }

        public LmStudioConnectResult(
            bool success,
            string loadedModelId,
            string message,
            IReadOnlyList<string> discoveredModels = null)
        {
            Success = success;
            LoadedModelId = loadedModelId ?? string.Empty;
            Message = message ?? string.Empty;
            DiscoveredModels = discoveredModels ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// Contract for discovering downloaded LM Studio LLM models and starting/loading
    /// the local LM Studio server safely without shell injection.
    /// </summary>
    public interface ILmStudioProcessManager
    {
        bool IsCliAvailable { get; }
        bool IsBusy { get; }
        string ActiveCliPath { get; }

        Task<IReadOnlyList<string>> ListDownloadedModelsAsync(CancellationToken ct = default);
        Task<LmStudioConnectResult> StartServerAndLoadModelAsync(string preferredModelId, CancellationToken ct = default);
    }
}

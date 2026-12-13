using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator handling the AI &amp; Memory tab of the Settings drawer: LM Studio lifecycle,
    /// model discovery/selection, pinned memories, and portable JSON backup import/export.
    /// </summary>
    internal sealed class SettingsAiTabSection
    {
        private readonly DesktopUiControllerContext _ctx;
        private readonly Action _syncAllSettingsControls;
        private bool _isConnectingLmStudio;

        public SettingsAiTabSection(DesktopUiControllerContext context, Action syncAllSettingsControls)
        {
            _ctx = context;
            _syncAllSettingsControls = syncAllSettingsControls;
        }

        /// <summary>
        /// Binds AI &amp; Memory tab inputs, buttons, toggles, and modal launchers.
        /// </summary>
        public void Bind(DesktopUiView view)
        {
            if (view == null) return;

            view.ConnectLmStudioButton?.onClick.AddListener(() => OnConnectLmStudioClickedAsync().SafeFireAndForget(nameof(OnConnectLmStudioClickedAsync)));
            view.AutoStartLmStudioToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.DesktopSettings.autoStartLmStudio = val;
                _ctx.SaveDesktopSettings();
                _ctx.SetSettingsFeedback(val ? "Auto-Start LM Studio enabled." : "Auto-Start LM Studio disabled.", isError: false);
            });
            view.PreferredModelInput?.onEndEdit.AddListener(_ => SaveAiTabSettings());
            view.CyclePreferredModelButton?.onClick.AddListener(CyclePreferredLmStudioModel);
            view.LmStudioUrlInput?.onValueChanged.AddListener(url => DesktopUiControllerContext.ValidateUrlFieldStatus(view.LmStudioUrlStatusText, url));
            view.LmStudioUrlInput?.onEndEdit.AddListener(_ => SaveAiTabSettings());
            view.RefreshModelsButton?.onClick.AddListener(() => OnRefreshModelsClickedAsync().SafeFireAndForget(nameof(OnRefreshModelsClickedAsync)));
            view.ApplySystemPromptButton?.onClick.AddListener(SaveAiTabSettings);
            view.TemperatureSlider?.onValueChanged.AddListener(val =>
            {
                view.TemperatureValueText.text = val.ToString("0.00");
                if (!_ctx.SuppressUiEvents) SaveAiTabSettings();
            });
            view.AddMemoryButton?.onClick.AddListener(OnAddPinnedMemoryClicked);
            view.MemoryInputField?.onSubmit.AddListener(_ => OnAddPinnedMemoryClicked());
            view.ExportBackupButton?.onClick.AddListener(OnExportBackupClicked);
            view.ImportBackupButton?.onClick.AddListener(OnImportBackupClicked);
            view.ClearChatButton?.onClick.AddListener(OnClearChatClicked);
            view.OpenSetupWizardAiButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.SetupWizard));
            view.OpenMemoryMapAiButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.MemoryMindMap));
            view.OpenMcpBridgeAiButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.McpBridge));
            view.OpenLanSyncAiButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.LanSync));
        }

        public void CyclePreferredLmStudioModel()
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;

            var candidates = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddCandidate(string id)
            {
                if (!string.IsNullOrWhiteSpace(id) &&
                    LmStudioProcessManager.IsSafeModelIdentifier(id.Trim()) &&
                    seen.Add(id.Trim()))
                {
                    candidates.Add(id.Trim());
                }
            }

            AddCandidate(LmStudioProcessManager.PreferredPrimaryModel);
            AddCandidate(LmStudioProcessManager.PreferredSecondaryModel);
            for (int i = 0; i < _ctx.DownloadedCliModels.Count; i++) AddCandidate(_ctx.DownloadedCliModels[i]);
            for (int i = 0; i < _ctx.DiscoveredModels.Count; i++) AddCandidate(_ctx.DiscoveredModels[i]);
            if (candidates.Count == 0) return;

            string current = !string.IsNullOrWhiteSpace(_ctx.View.PreferredModelInput?.text)
                ? _ctx.View.PreferredModelInput.text.Trim()
                : _ctx.DesktopSettings.preferredLmStudioModel;

            int nextIdx = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(candidates[i], current, StringComparison.OrdinalIgnoreCase))
                {
                    nextIdx = (i + 1) % candidates.Count;
                    break;
                }
            }

            string chosen = candidates[nextIdx];
            _ctx.DesktopSettings.preferredLmStudioModel = chosen;
            _ctx.SaveDesktopSettings();
            _syncAllSettingsControls?.Invoke();
            _ctx.SetSettingsFeedback($"Preferred model: {chosen}.", isError: false);
        }

        public async Task<LmStudioConnectResult> ConnectAndLoadLmStudioAsync(string preferredModelOverride = null)
        {
            if (_ctx == null || !_ctx.IsInitialized || _ctx.IsShutdown || _ctx.View == null || _ctx.LmStudioManager == null)
            {
                return new LmStudioConnectResult(false, string.Empty, "LM Studio manager is unavailable.");
            }

            if (_isConnectingLmStudio || _ctx.LmStudioManager.IsBusy)
            {
                return new LmStudioConnectResult(false, string.Empty, "LM Studio connection already in progress.");
            }

            string url = _ctx.View.LmStudioUrlInput != null && !string.IsNullOrWhiteSpace(_ctx.View.LmStudioUrlInput.text)
                ? _ctx.View.LmStudioUrlInput.text.Trim()
                : _ctx.DesktopSettings.lmStudioUrl;
            if (!LoopbackUrlValidator.TryValidate(url, out _, out string urlErr))
            {
                _ctx.SetSettingsFeedback($"Blocked URL: {urlErr}", isError: true);
                return new LmStudioConnectResult(false, string.Empty, $"Blocked URL: {urlErr}");
            }

            string candidateModel = !string.IsNullOrWhiteSpace(preferredModelOverride)
                ? preferredModelOverride.Trim()
                : (!string.IsNullOrWhiteSpace(_ctx.View.PreferredModelInput?.text)
                    ? _ctx.View.PreferredModelInput.text.Trim()
                    : (_ctx.DesktopSettings.preferredLmStudioModel ?? string.Empty).Trim());

            if (candidateModel.Length > 0 && !LmStudioProcessManager.IsSafeModelIdentifier(candidateModel))
            {
                const string invalidMsg = "Invalid model identifier (use letters, digits, ., _, :, /, @, -).";
                _ctx.SetSettingsFeedback(invalidMsg, isError: true);
                return new LmStudioConnectResult(false, string.Empty, invalidMsg);
            }

            _ctx.DesktopSettings.lmStudioUrl = url;
            if (candidateModel.Length > 0) _ctx.DesktopSettings.preferredLmStudioModel = candidateModel;
            (_ctx.LmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(url);
            _ctx.SaveDesktopSettings();

            _isConnectingLmStudio = true;
            SetLmStudioConnectBusyUi(true);
            _ctx.SetSettingsFeedback("Starting LM Studio...", isError: false);

            try
            {
                LmStudioConnectResult result = await _ctx.LmStudioManager.StartServerAndLoadModelAsync(candidateModel, _ctx.ShutdownToken);
                if (_ctx.IsShutdown || _ctx.View == null) return result;

                if (result.DiscoveredModels != null && result.DiscoveredModels.Count > 0)
                {
                    _ctx.DiscoveredModels.Clear();
                    _ctx.DiscoveredModels.AddRange(result.DiscoveredModels);
                    RebuildModelsList();
                }

                if (result.Success)
                {
                    if (!string.IsNullOrWhiteSpace(result.LoadedModelId))
                    {
                        _ctx.DesktopSettings.selectedModel = result.LoadedModelId;
                        _ctx.SaveDesktopSettings();
                    }

                    _syncAllSettingsControls?.Invoke();

                    if (_ctx.LlmProvider == null || _ctx.LlmProvider.LastConnectionState != LlmConnectionState.Connected)
                    {
                        string activeLabel = string.IsNullOrWhiteSpace(result.LoadedModelId)
                            ? "LM Studio"
                            : $"LM Studio ({result.LoadedModelId})";
                        _ctx.UpdateLlmStatusBadge(LlmConnectionState.Connected, activeLabel);
                    }

                    _ctx.SetSettingsFeedback(result.Message, isError: false);
                }
                else
                {
                    _ctx.SetSettingsFeedback(result.Message, isError: true);
                }

                return result;
            }
            catch (OperationCanceledException)
            {
                return new LmStudioConnectResult(false, string.Empty, "LM Studio connection cancelled.");
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && _ctx.View != null)
                {
                    _ctx.SetSettingsFeedback($"LM Studio connect failed: {ex.Message}", isError: true);
                }
                return new LmStudioConnectResult(false, string.Empty, ex.Message);
            }
            finally
            {
                _isConnectingLmStudio = false;
                if (!_ctx.IsShutdown && _ctx.View != null) SetLmStudioConnectBusyUi(false);
            }
        }

        public void RebuildMemoriesList()
        {
            DesktopUiView view = _ctx?.View;
            if (view?.MemoriesListContent == null || _ctx.Storage == null || _ctx.Theme == null) return;

            DesktopUiControllerContext.ClearChildren(view.MemoriesListContent);
            IReadOnlyList<string> memories = _ctx.Storage.LoadPinnedMemories();
            for (int i = 0; i < memories.Count; i++)
            {
                string mem = memories[i];
                int idx = i;
                RectTransform row = DesktopUiTheme.CreateRow($"Mem_{i}", view.MemoriesListContent, 4f, 24f);
                TextMeshProUGUI txt = DesktopUiTheme.CreateText("Txt", row, _ctx.Theme, "• " + mem, 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
                txt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                Button del = DesktopUiTheme.CreateButton("Del", row, _ctx.Theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 10, 22f, 22f, true, out _);
                del.onClick.AddListener(() =>
                {
                    var list = new List<string>(_ctx.Storage.LoadPinnedMemories());
                    if (idx >= 0 && idx < list.Count)
                    {
                        list.RemoveAt(idx);
                        _ctx.Storage.SavePinnedMemories(list);
                        RebuildMemoriesList();
                    }
                });
            }
        }

        public void RebuildModelsList()
        {
            DesktopUiView view = _ctx?.View;
            if (view?.ModelsListContent == null || _ctx.Theme == null) return;

            DesktopUiControllerContext.ClearChildren(view.ModelsListContent);
            Button autoBtn = DesktopUiTheme.CreateButton("AutoModelBtn", view.ModelsListContent, _ctx.Theme, "Auto (First Loaded)", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11, null, 24f, false, out _);
            autoBtn.onClick.AddListener(() => SelectLmModel(string.Empty));

            for (int i = 0; i < _ctx.DiscoveredModels.Count; i++)
            {
                string modelId = _ctx.DiscoveredModels[i];
                bool selected = string.Equals(modelId, _ctx.DesktopSettings.selectedModel, StringComparison.Ordinal);
                Button btn = DesktopUiTheme.CreateButton(
                    $"Model_{i}",
                    view.ModelsListContent,
                    _ctx.Theme,
                    modelId,
                    selected ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    selected ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.TextPrimary,
                    11,
                    null,
                    24f,
                    false,
                    out _);
                btn.onClick.AddListener(() => SelectLmModel(modelId));
            }
        }

        private async Task OnConnectLmStudioClickedAsync()
        {
            if (_ctx.IsShutdown || _ctx.View == null) return;
            try
            {
                await ConnectAndLoadLmStudioAsync();
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown) Debug.LogWarning($"[DesktopCompanionUi] Connect LM Studio error: {ex.Message}");
            }
        }

        private async Task OnRefreshModelsClickedAsync()
        {
            if (_ctx.IsShutdown || _ctx.LlmProvider == null || _ctx.View == null) return;
            string url = _ctx.View.LmStudioUrlInput.text;
            if (!LoopbackUrlValidator.TryValidate(url, out _, out string err))
            {
                _ctx.SetSettingsFeedback($"Blocked URL: {err}", isError: true);
                return;
            }

            SaveAiTabSettings();
            _ctx.SetSettingsFeedback("Discovering local LM Studio models...", isError: false);
            try
            {
                IReadOnlyList<string> models = await _ctx.LlmProvider.DiscoverModelsAsync(url, _ctx.ShutdownToken);
                if (_ctx.IsShutdown || _ctx.View == null) return;

                _ctx.DiscoveredModels.Clear();
                if (models != null) _ctx.DiscoveredModels.AddRange(models);

                if (_ctx.LmStudioManager != null && _ctx.LmStudioManager.IsCliAvailable)
                {
                    IReadOnlyList<string> downloaded = await _ctx.LmStudioManager.ListDownloadedModelsAsync(_ctx.ShutdownToken);
                    if (_ctx.IsShutdown || _ctx.View == null) return;
                    _ctx.DownloadedCliModels.Clear();
                    if (downloaded != null) _ctx.DownloadedCliModels.AddRange(downloaded);
                }

                RebuildModelsList();
                int totalFound = _ctx.DiscoveredModels.Count > 0 ? _ctx.DiscoveredModels.Count : _ctx.DownloadedCliModels.Count;
                _ctx.SetSettingsFeedback(
                    totalFound > 0 ? $"Found {totalFound} local model(s)." : "LM Studio unreachable or 0 models loaded.",
                    isError: totalFound == 0);
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && _ctx.View != null) _ctx.SetSettingsFeedback($"Model discovery failed: {ex.Message}", isError: true);
            }
        }

        private void SaveAiTabSettings()
        {
            DesktopUiView view = _ctx?.View;
            if (_ctx.SuppressUiEvents || view == null) return;

            string candidateUrl = view.LmStudioUrlInput.text;
            if (LoopbackUrlValidator.TryValidate(candidateUrl, out _, out _))
            {
                _ctx.DesktopSettings.lmStudioUrl = candidateUrl.Trim();
                (_ctx.LmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(_ctx.DesktopSettings.lmStudioUrl);
            }

            string candidatePreferred = view.PreferredModelInput != null ? view.PreferredModelInput.text.Trim() : string.Empty;
            if (candidatePreferred.Length > 0)
            {
                if (LmStudioProcessManager.IsSafeModelIdentifier(candidatePreferred)) _ctx.DesktopSettings.preferredLmStudioModel = candidatePreferred;
                else _ctx.SetSettingsFeedback("Rejected unsafe preferred model identifier.", isError: true);
            }

            if (!string.IsNullOrWhiteSpace(view.SystemPromptInput.text))
            {
                _ctx.CompanionSettings.systemPrompt = view.SystemPromptInput.text.Trim();
            }
            _ctx.CompanionSettings.temperature = view.TemperatureSlider.value;

            _ctx.SaveCompanionSettings();
            _ctx.SaveDesktopSettings();
            _ctx.SetSettingsFeedback("Saved AI & Memory settings.", isError: false);
        }

        private void OnAddPinnedMemoryClicked()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null || _ctx.Storage == null) return;
            string text = view.MemoryInputField.text;
            if (string.IsNullOrWhiteSpace(text)) return;

            var list = new List<string>(_ctx.Storage.LoadPinnedMemories()) { text.Trim() };
            _ctx.Storage.SavePinnedMemories(list);
            view.MemoryInputField.text = string.Empty;
            RebuildMemoriesList();
            _ctx.SetSettingsFeedback("Pinned memory added.", isError: false);
        }

        private void OnExportBackupClicked()
        {
            if (_ctx.WindowAdapter == null || _ctx.Storage == null) return;
            string path = _ctx.WindowAdapter.SaveFileDialog("Export Miyuki Companion Backup", "JSON Files (*.json)|*.json|All Files (*.*)|*.*", "json", "miyuki_desktop_backup.json");
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                string json = CompanionBackupSerializer.ExportJson(_ctx.Storage.ExportBackupBundle(), prettyPrint: true);
                File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                _ctx.SetSettingsFeedback("Exported encrypted settings to JSON backup.", isError: false);
            }
            catch (Exception ex)
            {
                _ctx.SetSettingsFeedback($"Export failed: {ex.Message}", isError: true);
            }
        }

        private void OnImportBackupClicked()
        {
            if (_ctx.WindowAdapter == null || _ctx.Storage == null) return;
            string path = _ctx.WindowAdapter.OpenFileDialog("Import Miyuki Companion Backup", "JSON Files (*.json)|*.json|All Files (*.*)|*.*", "json");
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

            try
            {
                var info = new FileInfo(path);
                if (info.Length > CompanionBackupSerializer.MaxBackupUtf8Bytes)
                {
                    _ctx.SetSettingsFeedback("Backup exceeds 5 MB safety limit.", isError: true);
                    return;
                }

                string json = File.ReadAllText(path, Encoding.UTF8);
                if (!CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto bundle, out string error))
                {
                    _ctx.SetSettingsFeedback($"Import rejected: {error}", isError: true);
                    return;
                }

                _ctx.Storage.ApplyBackupBundle(bundle);
                _ctx.RefreshAllFromStorage();
                _ctx.ApplyAllSettingsToServices();
                _ctx.SetSettingsFeedback("Imported JSON backup successfully.", isError: false);
            }
            catch (Exception ex)
            {
                _ctx.SetSettingsFeedback($"Import failed: {ex.Message}", isError: true);
            }
        }

        private void OnClearChatClicked()
        {
            _ctx.Storage?.SaveChatHistory(Array.Empty<ChatMessageDto>());
            _ctx.RebuildChatHistory();
            _ctx.SetSettingsFeedback("Cleared local chat history.", isError: false);
        }

        private void SelectLmModel(string modelId)
        {
            _ctx.DesktopSettings.selectedModel = modelId ?? string.Empty;
            _ctx.SaveDesktopSettings();
            _syncAllSettingsControls?.Invoke();
            RebuildModelsList();
        }

        private void SetLmStudioConnectBusyUi(bool busy)
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            if (view.ConnectLmStudioButton != null) view.ConnectLmStudioButton.interactable = !busy;
            if (view.ConnectLmStudioLabel != null) view.ConnectLmStudioLabel.text = busy ? "Starting LM Studio..." : "Connect / Load LM Studio";
            if (view.ChatConnectLlmButton != null) view.ChatConnectLlmButton.interactable = !busy;
            if (view.ChatConnectLlmLabel != null) view.ChatConnectLlmLabel.text = busy ? "Starting..." : "Connect LLM";
        }
    }
}

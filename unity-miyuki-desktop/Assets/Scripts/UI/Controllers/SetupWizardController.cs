using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Setup &amp; Health Wizard modal for loopback LLM backend selection,
    /// model warmup, Whisper STT probing, and push-to-talk/quiet-reaction toggles.
    /// </summary>
    internal sealed class SetupWizardController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;

        public ActiveDrawer DrawerKind => ActiveDrawer.SetupWizard;
        public GameObject RootObject => _ctx?.View?.SetupWizardRoot;

        /// <summary>
        /// Binds Setup &amp; Health Wizard controls.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            view.SetupWizardCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));

            foreach (var kvp in view.WizardBackendButtons)
            {
                LlmBackendKind backend = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnWizardBackendSelected(backend));
            }

            view.WizardModelModeButton?.onClick.AddListener(OnWizardModelModeToggled);
            view.WizardLlmUrlInput?.onValueChanged.AddListener(url => DesktopUiControllerContext.ValidateUrlFieldStatus(view.WizardLlmUrlStatusText, url));
            view.WizardLlmUrlInput?.onEndEdit.AddListener(_ => SaveWizardLlmUrl());
            view.WizardDiscoverWarmupButton?.onClick.AddListener(() => OnWizardDiscoverAndWarmupClickedAsync().SafeFireAndForget(nameof(OnWizardDiscoverAndWarmupClickedAsync)));
            view.WizardTestVoiceButton?.onClick.AddListener(() =>
            {
                float rate = view.SpeechRateSlider != null ? view.SpeechRateSlider.value : 1.04f;
                float vol = view.SpeechVolumeSlider != null ? view.SpeechVolumeSlider.value : 0.90f;
                _ctx.VoiceManager?.TestVoice(rate, vol);
            });
            view.WizardWhisperUrlInput?.onValueChanged.AddListener(url => DesktopUiControllerContext.ValidateUrlFieldStatus(view.WizardWhisperUrlStatusText, url));
            view.WizardWhisperUrlInput?.onEndEdit.AddListener(_ => SaveWizardWhisperUrl());
            view.WizardCheckWhisperButton?.onClick.AddListener(() => OnWizardCheckWhisperClickedAsync().SafeFireAndForget(nameof(OnWizardCheckWhisperClickedAsync)));
            view.WizardPushToTalkToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.DesktopSettings.pushToTalkEnabled = val;
                _ctx.SaveDesktopSettings();
                _ctx.PushToTalkController?.ApplySettings(_ctx.DesktopSettings);
                SyncWizardControls();
            });
            view.WizardQuietReactionsToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.DesktopSettings.quietCompanionReactionsEnabled = val;
                _ctx.SaveDesktopSettings();
                _ctx.ApplyAllSettingsToServices();
                SyncWizardControls();
            });
        }

        public void OnActivated()
        {
            SyncWizardControls();
            _ctx?.View?.SetupWizardRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState() => SyncWizardControls();
        public void Tick(float dt) { }
        public void Dispose() { }

        public void SyncWizardControls()
        {
            DesktopUiView view = _ctx?.View;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (view == null || ds == null) return;

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                LlmBackendKind activeBackend = ds.ResolveLlmBackendKind();
                foreach (var kvp in view.WizardBackendButtons)
                {
                    bool selected = kvp.Key == activeBackend;
                    Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                    if (img != null) img.color = selected ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
                }

                if (view.WizardModelModeLabel != null)
                {
                    view.WizardModelModeLabel.text = ds.useDeepModelMode ? "Model Mode: Deep Study" : "Model Mode: Fast Chat";
                }

                string activeUrl = ds.ResolveActiveLlmUrl();
                if (view.WizardLlmUrlInput != null)
                {
                    view.WizardLlmUrlInput.text = activeUrl;
                    DesktopUiControllerContext.ValidateUrlFieldStatus(view.WizardLlmUrlStatusText, activeUrl);
                }

                if (view.WizardWhisperUrlInput != null)
                {
                    string wUrl = string.IsNullOrWhiteSpace(ds.whisperUrl)
                        ? DesktopSettingsDto.DefaultWhisperUrl
                        : ds.whisperUrl;
                    view.WizardWhisperUrlInput.text = wUrl;
                    DesktopUiControllerContext.ValidateUrlFieldStatus(view.WizardWhisperUrlStatusText, wUrl);
                }

                if (view.WizardPushToTalkToggle != null) view.WizardPushToTalkToggle.isOn = ds.pushToTalkEnabled;
                if (view.WizardQuietReactionsToggle != null) view.WizardQuietReactionsToggle.isOn = ds.quietCompanionReactionsEnabled;

                _ctx.UpdateLlmStatusBadge(
                    _ctx.LlmProvider != null ? _ctx.LlmProvider.LastConnectionState : LlmConnectionState.Unknown,
                    _ctx.LlmProvider != null ? _ctx.LlmProvider.ActiveBackendLabel : "Offline Persona");
                _ctx.UpdateVoiceEngineStatusReadout();
                _ctx.UpdateWhisperStatusReadout();
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }

        private void OnWizardBackendSelected(LlmBackendKind backend)
        {
            if (_ctx.SuppressUiEvents || _ctx.DesktopSettings == null) return;
            _ctx.DesktopSettings.llmBackend = LlmBackendHelper.ToConfigString(backend);
            _ctx.SaveDesktopSettings();
            SyncWizardControls();

            if (_ctx.LlmProvider != null)
            {
                string url = _ctx.DesktopSettings.ResolveActiveLlmUrl();
                string model = _ctx.DesktopSettings.ResolveActiveChatModel();
                _ctx.LlmProvider.WarmupAsync(url, backend, model, _ctx.ShutdownToken).SafeFireAndForget("WizardWarmup");
            }
        }

        private void OnWizardModelModeToggled()
        {
            if (_ctx.SuppressUiEvents || _ctx.DesktopSettings == null) return;
            _ctx.DesktopSettings.useDeepModelMode = !_ctx.DesktopSettings.useDeepModelMode;
            _ctx.SaveDesktopSettings();
            SyncWizardControls();
        }

        private void SaveWizardLlmUrl()
        {
            DesktopUiView view = _ctx?.View;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (_ctx.SuppressUiEvents || view?.WizardLlmUrlInput == null || ds == null) return;

            string url = view.WizardLlmUrlInput.text;
            if (!LoopbackUrlValidator.TryValidate(url, out _, out _)) return;

            string trimmed = url.Trim();
            switch (ds.ResolveLlmBackendKind())
            {
                case LlmBackendKind.Ollama:
                    ds.ollamaUrl = trimmed;
                    break;
                case LlmBackendKind.LlamaCpp:
                    ds.llamaCppUrl = trimmed;
                    break;
                default:
                    ds.lmStudioUrl = trimmed;
                    (_ctx.LmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(trimmed);
                    break;
            }
            _ctx.SaveDesktopSettings();
        }

        private void SaveWizardWhisperUrl()
        {
            DesktopUiView view = _ctx?.View;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (_ctx.SuppressUiEvents || view?.WizardWhisperUrlInput == null || ds == null) return;

            string url = view.WizardWhisperUrlInput.text;
            if (!LoopbackUrlValidator.TryValidate(url, out _, out _)) return;

            ds.whisperUrl = url.Trim();
            _ctx.SaveDesktopSettings();
            _ctx.PushToTalkController?.ApplySettings(ds);
        }

        private async Task OnWizardDiscoverAndWarmupClickedAsync()
        {
            DesktopUiView view = _ctx?.View;
            if (_ctx == null || _ctx.IsShutdown || view == null || _ctx.LlmProvider == null) return;

            string url = view.WizardLlmUrlInput != null && !string.IsNullOrWhiteSpace(view.WizardLlmUrlInput.text)
                ? view.WizardLlmUrlInput.text.Trim()
                : _ctx.DesktopSettings.ResolveActiveLlmUrl();

            if (!LoopbackUrlValidator.TryValidate(url, out _, out string err))
            {
                DesktopUiControllerContext.ValidateUrlFieldStatus(view.WizardLlmUrlStatusText, url);
                if (view.WizardLlmStatusText != null)
                {
                    view.WizardLlmStatusText.text = $"LLM Blocked: {err}";
                    view.WizardLlmStatusText.color = DesktopUiTheme.AccentDanger;
                }
                return;
            }

            SaveWizardLlmUrl();
            LlmBackendKind backend = _ctx.DesktopSettings.ResolveLlmBackendKind();

            try
            {
                IReadOnlyList<string> models = await _ctx.LlmProvider.DiscoverModelsAsync(url, backend, _ctx.ShutdownToken);
                if (_ctx.IsShutdown || _ctx.View == null) return;

                _ctx.DiscoveredModels.Clear();
                if (models != null) _ctx.DiscoveredModels.AddRange(models);
                _ctx.RebuildModelsList();

                string targetModel = _ctx.DesktopSettings.ResolveActiveChatModel();
                if (string.IsNullOrWhiteSpace(targetModel) && _ctx.DiscoveredModels.Count > 0)
                {
                    targetModel = _ctx.DiscoveredModels[0];
                }

                await _ctx.LlmProvider.WarmupAsync(url, backend, targetModel, _ctx.ShutdownToken);
                if (!_ctx.IsShutdown && _ctx.View != null)
                {
                    SyncWizardControls();
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && view.WizardLlmStatusText != null)
                {
                    view.WizardLlmStatusText.text = $"LLM Error: {ex.Message}";
                    view.WizardLlmStatusText.color = DesktopUiTheme.AccentDanger;
                }
            }
        }

        private async Task OnWizardCheckWhisperClickedAsync()
        {
            DesktopUiView view = _ctx?.View;
            if (_ctx == null || _ctx.IsShutdown || view == null || _ctx.SttProvider == null) return;

            string url = view.WizardWhisperUrlInput != null && !string.IsNullOrWhiteSpace(view.WizardWhisperUrlInput.text)
                ? view.WizardWhisperUrlInput.text.Trim()
                : _ctx.DesktopSettings.whisperUrl;

            if (!LoopbackUrlValidator.TryValidate(url, out _, out string err))
            {
                DesktopUiControllerContext.ValidateUrlFieldStatus(view.WizardWhisperUrlStatusText, url);
                if (view.WizardWhisperStatusText != null)
                {
                    view.WizardWhisperStatusText.text = $"Whisper Blocked: {err}";
                    view.WizardWhisperStatusText.color = DesktopUiTheme.AccentDanger;
                }
                return;
            }

            SaveWizardWhisperUrl();
            try
            {
                await _ctx.SttProvider.ProbeHealthAsync(url, _ctx.ShutdownToken);
                if (!_ctx.IsShutdown && _ctx.View != null)
                {
                    _ctx.UpdateWhisperStatusReadout();
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && view.WizardWhisperStatusText != null)
                {
                    view.WizardWhisperStatusText.text = $"Whisper Error: {ex.Message}";
                    view.WizardWhisperStatusText.color = DesktopUiTheme.AccentDanger;
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the 3-tab Settings Drawer (Avatar, AI &amp; Memory, Voice &amp; Desktop)
    /// and coordinates voice language/preset cycling, body proportions, and desktop window options.
    /// </summary>
    internal sealed class SettingsDrawerController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private SettingsAiTabSection _aiSection;
        private SettingsLongevitySection _longevitySection;
        private SettingsLanternGuardrailsSection _lanternSection;
        private SettingsGentleSenseSection _gentleSenseSection;
        private SettingsVoiceDuplexSection _voiceDuplexSection;
        private SettingsVisualLabSection _visualLabSection;
        private SettingsDeskWindow3DSection _deskWindow3DSection;
        private int _activeSettingsTab;
        private volatile VramBudgetSnapshot _pendingVramSnapshot;

        public ActiveDrawer DrawerKind => ActiveDrawer.Settings;
        public GameObject RootObject => _ctx?.View?.SettingsDrawerRoot;

        /// <summary>
        /// Binds all Settings drawer tabs and controls.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            _aiSection = new SettingsAiTabSection(_ctx, SyncSettingsControlsFromDto);
            _longevitySection = new SettingsLongevitySection(_ctx, SyncSettingsControlsFromDto);
            _lanternSection = new SettingsLanternGuardrailsSection(_ctx, SyncSettingsControlsFromDto);
            _gentleSenseSection = new SettingsGentleSenseSection(_ctx, SyncSettingsControlsFromDto);
            _voiceDuplexSection = new SettingsVoiceDuplexSection(_ctx);
            _visualLabSection = new SettingsVisualLabSection(_ctx, OnCycleAvatarRenderStyleClicked);
            _deskWindow3DSection = new SettingsDeskWindow3DSection(_ctx);
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            view.SettingsCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            view.TabAvatarButton?.onClick.AddListener(() => SelectSettingsTab(0));
            view.TabAiButton?.onClick.AddListener(() => SelectSettingsTab(1));
            view.TabDesktopButton?.onClick.AddListener(() => SelectSettingsTab(2));

            BindAvatarTab(view);
            _visualLabSection.Bind(view);
            _deskWindow3DSection.Bind(view);
            _aiSection.Bind(view);
            _longevitySection.Bind(view);
            _lanternSection.Bind(view);
            BindDesktopTab(view);
            _voiceDuplexSection.Bind(view);
            _gentleSenseSection.Bind(view);
        }

        public void OnActivated()
        {
            SyncSettingsControlsFromDto();
            RebuildMemoriesList();
            _ctx?.View?.SettingsDrawerRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState()
        {
            SyncSettingsControlsFromDto();
            RebuildMemoriesList();
        }

        public void Tick(float dt)
        {
            VramBudgetSnapshot pending = _pendingVramSnapshot;
            if (pending != null)
            {
                _pendingVramSnapshot = null;
                _aiSection?.SyncVramBudgetUi(pending);
            }
            _longevitySection?.Tick();
            _lanternSection?.Tick();
            _gentleSenseSection?.Tick();
            _visualLabSection?.Tick(dt);
            _deskWindow3DSection?.Tick();
        }
        public void Dispose()
        {
            _aiSection?.Dispose();
            _aiSection = null;
            _longevitySection?.Dispose();
            _longevitySection = null;
            _lanternSection?.Dispose();
            _lanternSection = null;
            _gentleSenseSection?.Dispose();
            _gentleSenseSection = null;
            _voiceDuplexSection?.Dispose();
            _voiceDuplexSection = null;
            _visualLabSection?.Dispose();
            _visualLabSection = null;
            _deskWindow3DSection?.Dispose();
            _deskWindow3DSection = null;
        }

        public void SelectSettingsTab(int tabIndex)
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            _activeSettingsTab = Math.Clamp(tabIndex, 0, 2);

            view.TabAvatarBody.SetActive(_activeSettingsTab == 0);
            view.TabAiBody.SetActive(_activeSettingsTab == 1);
            view.TabDesktopBody.SetActive(_activeSettingsTab == 2);

            view.TabAvatarBg.color = _activeSettingsTab == 0 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            view.TabAiBg.color = _activeSettingsTab == 1 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            view.TabDesktopBg.color = _activeSettingsTab == 2 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
        }

        public void OnToggleTtsQuickClicked()
        {
            if (_ctx?.CompanionSettings == null) return;
            _ctx.CompanionSettings.ttsEnabled = !_ctx.CompanionSettings.ttsEnabled;
            _ctx.SaveCompanionSettings();
            if (!_ctx.CompanionSettings.ttsEnabled) _ctx.VoiceManager?.Stop();
            SyncSettingsControlsFromDto();
            _ctx.UpdateTtsButtonLabel();
        }

        public void ToggleVoiceLanguage()
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            VoiceLanguage next = _ctx.IsJapaneseLanguageActive() ? VoiceLanguage.English : VoiceLanguage.Japanese;
            _ctx.DesktopSettings.voiceLanguage = VoiceProsodyMapper.ToLanguageCode(next);
            _ctx.SaveDesktopSettings();
            _ctx.ApplyAllSettingsToServices();
            SyncSettingsControlsFromDto();

            _ctx.SetSettingsFeedback(
                next == VoiceLanguage.Japanese
                    ? "Language: Japanese + EN Subtitles (VOICEVOX)."
                    : "Language: English (Kokoro).",
                isError: false);
        }

        public void CycleVoicePreset()
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(_ctx.DesktopSettings.voiceLanguage);
            IReadOnlyList<VoicePresetOption> builtIns = VoiceProsodyMapper.GetPresetsForLanguage(lang);
            IReadOnlyList<VoicePresetDescriptor> customPresets = VoiceProsodyMapper.GetCustomVoicePresets(lang);
            var options = new List<(string Id, string DisplayName)>(builtIns.Count + customPresets.Count);
            for (int i = 0; i < builtIns.Count; i++) options.Add((builtIns[i].Id, builtIns[i].DisplayName));
            for (int i = 0; i < customPresets.Count; i++) options.Add((customPresets[i].PresetId, customPresets[i].DisplayName));
            if (options.Count == 0) return;

            string currentId = lang == VoiceLanguage.Japanese
                ? _ctx.DesktopSettings.japaneseVoicePreset
                : _ctx.DesktopSettings.englishVoicePreset;

            int nextIdx = 0;
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Id, currentId, StringComparison.OrdinalIgnoreCase))
                {
                    nextIdx = (i + 1) % options.Count;
                    break;
                }
            }

            (string Id, string DisplayName) chosen = options[nextIdx];
            if (lang == VoiceLanguage.Japanese) _ctx.DesktopSettings.japaneseVoicePreset = chosen.Id;
            else _ctx.DesktopSettings.englishVoicePreset = chosen.Id;

            _ctx.SaveDesktopSettings();
            _ctx.ApplyAllSettingsToServices();
            SyncSettingsControlsFromDto();
            _ctx.SetSettingsFeedback($"Voice preset: {chosen.DisplayName}.", isError: false);
        }

        public void CyclePreferredLmStudioModel() => _aiSection?.CyclePreferredLmStudioModel();

        public Task<LmStudioConnectResult> ConnectAndLoadLmStudioAsync(string preferredModelOverride = null) =>
            _aiSection != null
                ? _aiSection.ConnectAndLoadLmStudioAsync(preferredModelOverride)
                : Task.FromResult(new LmStudioConnectResult(false, string.Empty, "LM Studio manager is unavailable."));

        public void RebuildMemoriesList() => _aiSection?.RebuildMemoriesList();
        public void RebuildModelsList() => _aiSection?.RebuildModelsList();
        public void HandleVramBudgetChanged(VramBudgetChangedEvent evt) => _pendingVramSnapshot = evt.Snapshot;

        public void SyncSettingsControlsFromDto()
        {
            DesktopUiView view = _ctx?.View;
            CompanionSettingsDto cs = _ctx?.CompanionSettings;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (view == null || cs == null || ds == null) return;

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                bool isCustom = _ctx.AvatarLoader != null && _ctx.AvatarLoader.IsCustomAvatarActive;
                view.ActiveAvatarLabel.text = isCustom
                    ? $"Active: {Path.GetFileNameWithoutExtension(_ctx.AvatarLoader.ActiveModelPath)} (Custom VRM)"
                    : "Active: Shiba Miyuki (Default)";

                BodyProportionsDto body = cs.bodyProportions ?? new BodyProportionsDto();
                view.BustSlider.value = body.bustSize;
                view.BustValueText.text = body.bustSize.ToString("0.00");
                view.WaistSlider.value = body.waistSlim;
                view.WaistValueText.text = body.waistSlim.ToString("0.00");
                view.HipSlider.value = body.hipWidth;
                view.HipValueText.text = body.hipWidth.ToString("0.00");
                view.ThighSlider.value = body.thighFull;
                view.ThighValueText.text = body.thighFull.ToString("0.00");

                if (view.AutoStartLmStudioToggle != null) view.AutoStartLmStudioToggle.isOn = ds.autoStartLmStudio;
                if (view.PreferredModelInput != null)
                {
                    view.PreferredModelInput.text = string.IsNullOrWhiteSpace(ds.preferredLmStudioModel)
                        ? DesktopSettingsDto.DefaultPreferredLmStudioModel
                        : ds.preferredLmStudioModel;
                }

                view.LmStudioUrlInput.text = ds.lmStudioUrl ?? DesktopSettingsDto.DefaultLmStudioUrl;
                DesktopUiControllerContext.ValidateUrlFieldStatus(view.LmStudioUrlStatusText, view.LmStudioUrlInput.text);
                view.SelectedModelLabel.text = string.IsNullOrWhiteSpace(ds.selectedModel)
                    ? "Model: Auto (First Loaded)"
                    : $"Model: {ds.selectedModel}";
                view.SystemPromptInput.text = cs.systemPrompt ?? CompanionSettingsDto.DefaultSystemPrompt;
                view.TemperatureSlider.value = cs.temperature;
                view.TemperatureValueText.text = cs.temperature.ToString("0.00");

                view.TtsEnabledToggle.isOn = cs.ttsEnabled;
                if (view.EmotionProsodyToggle != null) view.EmotionProsodyToggle.isOn = ds.emotionProsodyEnabled;
                if (view.AutoManageVoiceEnginesToggle != null) view.AutoManageVoiceEnginesToggle.isOn = ds.autoManageVoiceEngines;

                view.SpeechRateSlider.value = cs.speechRate;
                view.SpeechRateValueText.text = cs.speechRate.ToString("0.00");
                float vol = _ctx.VoiceManager != null ? _ctx.VoiceManager.Volume : 0.90f;
                view.SpeechVolumeSlider.value = vol;
                view.SpeechVolumeValueText.text = vol.ToString("0.00");

                view.NeuralTtsEnabledToggle.isOn = ds.neuralTtsEnabled;
                view.NeuralTtsUrlInput.text = ds.neuralTtsUrl ?? DesktopSettingsDto.DefaultNeuralTtsUrl;
                DesktopUiControllerContext.ValidateUrlFieldStatus(view.NeuralTtsUrlStatusText, view.NeuralTtsUrlInput.text);

                if (view.VoiceVoxUrlInput != null)
                {
                    view.VoiceVoxUrlInput.text = ds.voiceVoxUrl ?? DesktopSettingsDto.DefaultVoiceVoxUrl;
                    DesktopUiControllerContext.ValidateUrlFieldStatus(view.VoiceVoxUrlStatusText, view.VoiceVoxUrlInput.text);
                }

                view.IdleAutonomyToggle.isOn = ds.idleAutonomyEnabled;
                view.PomoWorkValueText.text = ds.pomodoroWorkMinutes.ToString();
                view.PomoShortValueText.text = ds.pomodoroShortBreakMinutes.ToString();
                view.PomoLongValueText.text = ds.pomodoroLongBreakMinutes.ToString();
                view.FullscreenDndToggle.isOn = ds.fullscreenDndEnabled;
                view.ClickThroughLockToggle.isOn = ds.clickThroughLocked;
                view.StartupToggle.isOn = ds.launchOnStartup;

                _ctx.UpdateLanguageControls();
                _ctx.UpdateVoiceEngineStatusReadout();
                _ctx.UpdateWhisperStatusReadout();
                _ctx.SyncSetupWizardControls();
                _ctx.SyncStudioControlsFromDto();
                _ctx.SyncImportCalibrationControls();
                _voiceDuplexSection?.SyncControls();
                _aiSection?.SyncVramBudgetUi();
                _longevitySection?.SyncControls();
                _lanternSection?.SyncControls();
                _gentleSenseSection?.SyncControls();
                _visualLabSection?.SyncControls();
                _deskWindow3DSection?.SyncControls();
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }

        public void OnCycleAvatarRenderStyleClicked()
        {
            if (_ctx?.CompanionSettings == null) return;
            AvatarRenderStyleMode current = AvatarStyleProfileHelper.ParseMode(_ctx.CompanionSettings.avatarRenderStyle);
            AvatarRenderStyleMode next = current switch
            {
                AvatarRenderStyleMode.Auto => AvatarRenderStyleMode.AnimeToon,
                AvatarRenderStyleMode.AnimeToon => AvatarRenderStyleMode.SemiRealisticPbr,
                _ => AvatarRenderStyleMode.Auto
            };
            string nextStr = AvatarStyleProfileHelper.ToConfigString(next);
            _ctx.CompanionSettings.avatarRenderStyle = nextStr;
            _ctx.Bridge?.SetAvatarRenderStyle(nextStr);
            _ctx.SaveCompanionSettings();
            UpdateRenderStyleButtonLabel();
            _ctx.SetSettingsFeedback($"Render Style: {AvatarStyleProfileHelper.ToDisplayLabel(next)}", isError: false);
        }

        public void UpdateRenderStyleButtonLabel()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            AvatarRenderStyleMode mode = AvatarStyleProfileHelper.ParseMode(_ctx.CompanionSettings?.avatarRenderStyle);
            string label = AvatarStyleProfileHelper.ToDisplayLabel(mode);
            if (view.RenderStyleCycleLabel != null) view.RenderStyleCycleLabel.text = label;
            if (view.ImportCalibRenderStyleLabel != null) view.ImportCalibRenderStyleLabel.text = label;
        }

        public void HandleAvatarChanged(AvatarChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            _ctx.View.ActiveAvatarLabel.text = evt.IsCustomAvatar
                ? $"Active: {evt.DisplayName} (Custom VRM)"
                : "Active: Shiba Miyuki (Default)";
            _ctx.LookDevShaderLabService?.ReapplyToBridge();
            _visualLabSection?.SyncControls();
        }

        private void BindAvatarTab(DesktopUiView view)
        {
            view.LoadCustomVrmButton?.onClick.AddListener(() => OnLoadCustomVrmClickedAsync().SafeFireAndForget(nameof(OnLoadCustomVrmClickedAsync)));
            view.ResetDefaultVrmButton?.onClick.AddListener(OnResetDefaultVrmClicked);
            view.RenderStyleCycleButton?.onClick.AddListener(OnCycleAvatarRenderStyleClicked);
            view.OpenImportCalibrationButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.ImportCalibration));
            view.SettingsSquadButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.RosterAndGroup));
            view.SettingsWatchRagButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.WatchAlongAndRag));
            view.BustSlider?.onValueChanged.AddListener(_ => OnBodyProportionSliderChanged());
            view.WaistSlider?.onValueChanged.AddListener(_ => OnBodyProportionSliderChanged());
            view.HipSlider?.onValueChanged.AddListener(_ => OnBodyProportionSliderChanged());
            view.ThighSlider?.onValueChanged.AddListener(_ => OnBodyProportionSliderChanged());

            DesktopUiControllerContext.BindButtonDictionary(view.CameraPresetButtons, preset => _ctx.Bridge?.SetCameraPreset(preset));
            DesktopUiControllerContext.BindButtonDictionary(view.BackdropPresetButtons, preset =>
            {
                if (_ctx.CompanionSettings != null) _ctx.CompanionSettings.backdropPreset = MiyukiBackdropController.NormalizePresetName(preset);
                _ctx.Bridge?.SetBackdropPreset(preset);
                _ctx.SaveCompanionSettings();
                _ctx.UpdateBackdropPresetButtons();
            });
            DesktopUiControllerContext.BindButtonDictionary(view.WorkPeriodButtons, period =>
            {
                string normalized = MiyukiEnvironmentDirector.ToWorkPeriodName(MiyukiEnvironmentDirector.ParseWorkPeriod(period));
                if (_ctx.CompanionSettings != null) _ctx.CompanionSettings.workPeriod = normalized;
                _ctx.Bridge?.SetWorkPeriod(normalized, immediate: false);
                _ctx.SaveCompanionSettings();
                if (_ctx.CompanionContext != null && _ctx.CompanionContext.TryGetService(out Behavior.MoodWeatherEngineService mw))
                {
                    mw.NotifyManualEnvironmentOverride("Work Period");
                }
                _ctx.UpdateWorkPeriodAndWeatherButtons();
            });
            DesktopUiControllerContext.BindButtonDictionary(view.WeatherPresetButtons, weather =>
            {
                string normalized = MiyukiEnvironmentDirector.ToWeatherPresetName(MiyukiEnvironmentDirector.ParseWeatherPreset(weather));
                if (_ctx.CompanionSettings != null) _ctx.CompanionSettings.weatherPreset = normalized;
                _ctx.Bridge?.SetWeatherPreset(normalized, immediate: false);
                _ctx.SaveCompanionSettings();
                if (_ctx.CompanionContext != null && _ctx.CompanionContext.TryGetService(out Behavior.MoodWeatherEngineService mw))
                {
                    mw.NotifyManualEnvironmentOverride("Weather");
                }
                _ctx.UpdateWorkPeriodAndWeatherButtons();
            });
            DesktopUiControllerContext.BindButtonDictionary(view.ActivityButtons, activity => _ctx.Bridge?.SetActivity(activity, syncCamera: true));
            DesktopUiControllerContext.BindButtonDictionary(view.LightingPresetButtons, preset =>
            {
                _ctx.CompanionSettings.environmentPreset = preset;
                _ctx.Bridge?.SetEnvironmentPreset(preset);
                _ctx.SaveCompanionSettings();
            });
            DesktopUiControllerContext.BindButtonDictionary(view.LivelinessPresetButtons, preset =>
            {
                if (_ctx.CompanionSettings != null) _ctx.CompanionSettings.interactionLiveliness = InteractionLivelinessProfile.Normalize(preset);
                _ctx.Bridge?.SetLiveliness(preset);
                _ctx.SaveCompanionSettings();
                _ctx.UpdateLivelinessButtons();
            });
            DesktopUiControllerContext.BindButtonDictionary(view.ExpressionButtons, emotion => _ctx.Bridge?.SetExpression(emotion));
            DesktopUiControllerContext.BindButtonDictionary(view.SettingsGestureButtons, gesture => _ctx.Bridge?.SetGesture(gesture, 2.5f));
        }

        private void BindDesktopTab(DesktopUiView view)
        {
            view.VoiceLanguageButton?.onClick.AddListener(ToggleVoiceLanguage);
            view.VoicePresetButton?.onClick.AddListener(CycleVoicePreset);
            view.TtsEnabledToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.CompanionSettings.ttsEnabled = val;
                _ctx.SaveCompanionSettings();
                _ctx.UpdateTtsButtonLabel();
            });
            view.EmotionProsodyToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.DesktopSettings.emotionProsodyEnabled = val;
                _ctx.SaveDesktopSettings();
                _ctx.ApplyAllSettingsToServices();
            });
            view.AutoManageVoiceEnginesToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.DesktopSettings.autoManageVoiceEngines = val;
                _ctx.SaveDesktopSettings();
                _ctx.ApplyAllSettingsToServices();
            });
            view.SpeechRateSlider?.onValueChanged.AddListener(val =>
            {
                view.SpeechRateValueText.text = val.ToString("0.00");
                if (_ctx.SuppressUiEvents) return;
                _ctx.CompanionSettings.speechRate = val;
                _ctx.SaveCompanionSettings();
            });
            view.SpeechVolumeSlider?.onValueChanged.AddListener(val =>
            {
                view.SpeechVolumeValueText.text = val.ToString("0.00");
                if (!_ctx.SuppressUiEvents) _ctx.VoiceManager?.SetVolume(val);
            });
            view.TestVoiceButton?.onClick.AddListener(() => _ctx.VoiceManager?.TestVoice(view.SpeechRateSlider.value, view.SpeechVolumeSlider.value));
            view.NeuralTtsEnabledToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.DesktopSettings.neuralTtsEnabled = val;
                _ctx.SaveDesktopSettings();
                _ctx.ApplyAllSettingsToServices();
            });
            view.NeuralTtsUrlInput?.onValueChanged.AddListener(url => DesktopUiControllerContext.ValidateUrlFieldStatus(view.NeuralTtsUrlStatusText, url));
            view.NeuralTtsUrlInput?.onEndEdit.AddListener(_ => SaveLoopbackUrl(view.NeuralTtsUrlInput, url => _ctx.DesktopSettings.neuralTtsUrl = url));
            view.VoiceVoxUrlInput?.onValueChanged.AddListener(url => DesktopUiControllerContext.ValidateUrlFieldStatus(view.VoiceVoxUrlStatusText, url));
            view.VoiceVoxUrlInput?.onEndEdit.AddListener(_ => SaveLoopbackUrl(view.VoiceVoxUrlInput, url => _ctx.DesktopSettings.voiceVoxUrl = url));
            view.IdleAutonomyToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.DesktopSettings.idleAutonomyEnabled = val;
                _ctx.SaveDesktopSettings();
            });

            view.PomoWorkMinusButton?.onClick.AddListener(() => _ctx.AdjustPomodoroMinutes(-1, 0, 0));
            view.PomoWorkPlusButton?.onClick.AddListener(() => _ctx.AdjustPomodoroMinutes(1, 0, 0));
            view.PomoShortMinusButton?.onClick.AddListener(() => _ctx.AdjustPomodoroMinutes(0, -1, 0));
            view.PomoShortPlusButton?.onClick.AddListener(() => _ctx.AdjustPomodoroMinutes(0, 1, 0));
            view.PomoLongMinusButton?.onClick.AddListener(() => _ctx.AdjustPomodoroMinutes(0, 0, -1));
            view.PomoLongPlusButton?.onClick.AddListener(() => _ctx.AdjustPomodoroMinutes(0, 0, 1));

            view.FullscreenDndToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.DesktopSettings.fullscreenDndEnabled = val;
                _ctx.WindowController?.SetFullscreenDndEnabled(val);
                _ctx.SaveDesktopSettings();
            });

            foreach (var kvp in view.SnapAnchorButtons)
            {
                DesktopCornerAnchor anchor = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    _ctx.DesktopSettings.cornerAnchor = anchor.ToString();
                    _ctx.WindowController?.SnapToAnchor(anchor);
                    _ctx.SaveCurrentWindowRectToDesktopSettings();
                });
            }

            view.CycleMonitorButton?.onClick.AddListener(() =>
            {
                _ctx.WindowController?.CycleMonitor();
                _ctx.SaveCurrentWindowRectToDesktopSettings();
            });
            view.ClickThroughLockToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.DesktopSettings.clickThroughLocked = val;
                _ctx.WindowController?.SetClickThroughLocked(val);
                _ctx.SaveDesktopSettings();
            });
            view.StartupToggle?.onValueChanged.AddListener(OnStartupToggleChanged);
            view.OpenSetupWizardDesktopButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.SetupWizard));
        }

        private async Task OnLoadCustomVrmClickedAsync()
        {
            if (_ctx.IsShutdown || _ctx.View == null || _ctx.WindowAdapter == null || _ctx.AvatarLoader == null) return;
            string path = _ctx.WindowAdapter.OpenFileDialog("Select Custom VRM Avatar", "VRM Avatars (*.vrm)|*.vrm|All Files (*.*)|*.*", "vrm");
            if (string.IsNullOrWhiteSpace(path)) return;

            _ctx.SetSettingsFeedback("Loading custom VRM avatar...", isError: false);
            try
            {
                AvatarLoadResult result = await _ctx.AvatarLoader.LoadCustomVrmAsync(path, _ctx.ShutdownToken);
                if (_ctx.IsShutdown || _ctx.View == null) return;
                if (result.Success)
                {
                    _ctx.CompanionSettings.activeModelSource = result.ActivePath;
                    _ctx.SaveCompanionSettings();
                    _ctx.SetSettingsFeedback("Custom VRM loaded successfully.", isError: false);
                    _ctx.ShowSpeechBubble("My new appearance is ready! How do I look?", "happy", "Wave", true);
                }
                else
                {
                    _ctx.SetSettingsFeedback($"VRM rejected: {result.ErrorMessage}", isError: true);
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && _ctx.View != null) _ctx.SetSettingsFeedback($"VRM load failed: {ex.Message}", isError: true);
            }
        }

        private void OnResetDefaultVrmClicked()
        {
            _ctx.AvatarLoader?.ResetToDefaultAvatar();
            _ctx.CompanionSettings.activeModelSource = "shiba_miyuki.vrm";
            _ctx.SaveCompanionSettings();
            _ctx.SetSettingsFeedback("Restored default Shiba Miyuki avatar.", isError: false);
        }

        private void OnBodyProportionSliderChanged()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            float bust = view.BustSlider.value;
            float waist = view.WaistSlider.value;
            float hip = view.HipSlider.value;
            float thigh = view.ThighSlider.value;

            view.BustValueText.text = bust.ToString("0.00");
            view.WaistValueText.text = waist.ToString("0.00");
            view.HipValueText.text = hip.ToString("0.00");
            view.ThighValueText.text = thigh.ToString("0.00");
            _ctx.Bridge?.SetBodyProportions(bust, waist, hip, thigh);

            if (_ctx.SuppressUiEvents) return;
            _ctx.CompanionSettings.bodyProportions ??= new BodyProportionsDto();
            _ctx.CompanionSettings.bodyProportions.bustSize = bust;
            _ctx.CompanionSettings.bodyProportions.waistSlim = waist;
            _ctx.CompanionSettings.bodyProportions.hipWidth = hip;
            _ctx.CompanionSettings.bodyProportions.thighFull = thigh;
            _ctx.SaveCompanionSettings();
        }

        private void SaveLoopbackUrl(TMP_InputField input, Action<string> assignUrl)
        {
            if (_ctx.SuppressUiEvents || input == null) return;
            string url = input.text;
            if (LoopbackUrlValidator.TryValidate(url, out _, out _))
            {
                assignUrl(url.Trim());
                _ctx.SaveDesktopSettings();
                _ctx.ApplyAllSettingsToServices();
            }
        }

        private void OnStartupToggleChanged(bool enabled)
        {
            if (_ctx.SuppressUiEvents || _ctx.StartupManager == null) return;
            bool ok = _ctx.StartupManager.SetStartupEnabled(enabled, DesktopUiControllerContext.ResolveExecutablePath());
            if (!ok)
            {
                bool prevSuppress = _ctx.SuppressUiEvents;
                _ctx.SuppressUiEvents = true;
                try { _ctx.View.StartupToggle.SetIsOnWithoutNotify(_ctx.StartupManager.IsStartupEnabled()); }
                finally { _ctx.SuppressUiEvents = prevSuppress; }
                _ctx.SetSettingsFeedback("Could not update Windows startup setting.", isError: true);
                return;
            }

            _ctx.DesktopSettings.launchOnStartup = enabled;
            _ctx.SaveDesktopSettings();
            _ctx.SetSettingsFeedback(enabled ? "Launch on Windows Startup enabled." : "Launch on Windows Startup disabled.", isError: false);
        }
    }
}

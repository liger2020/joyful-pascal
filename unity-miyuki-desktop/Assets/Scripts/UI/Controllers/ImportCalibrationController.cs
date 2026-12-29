using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Import Calibration Wizard modal for seat/eye/grip offsets,
    /// render style cycling, auto-detection, reset, and voice preset testing.
    /// </summary>
    internal sealed class ImportCalibrationController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private string _activeAvatarCalibrationKey = "shiba_miyuki.vrm";

        public ActiveDrawer DrawerKind => ActiveDrawer.ImportCalibration;
        public GameObject RootObject => _ctx?.View?.ImportCalibrationModalRoot;

        /// <summary>
        /// Binds Import Calibration Wizard sliders and action buttons.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            view.ImportCalibCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            view.ImportCalibSeatSlider?.onValueChanged.AddListener(_ => OnImportCalibrationSliderChanged());
            view.ImportCalibEyeSlider?.onValueChanged.AddListener(_ => OnImportCalibrationSliderChanged());
            view.ImportCalibGripSlider?.onValueChanged.AddListener(_ => OnImportCalibrationSliderChanged());
            view.ImportCalibRenderStyleButton?.onClick.AddListener(() =>
            {
                _ctx.OnCycleAvatarRenderStyle?.Invoke();
                SyncImportCalibrationControls();
            });
            view.ImportCalibVoicePresetButton?.onClick.AddListener(OnCalibrationCycleVoicePresetClicked);
            view.ImportCalibVoiceTestButton?.onClick.AddListener(OnCalibrationVoiceTestClicked);
            view.ImportCalibAutoDetectButton?.onClick.AddListener(OnCalibrationAutoDetectClicked);
            view.VisualLabView?.ImportCalibRebakeSdfButton?.onClick.AddListener(OnCalibrationRebakeSdfClicked);
            view.ImportCalibResetButton?.onClick.AddListener(OnCalibrationResetClicked);
            view.ImportCalibSaveCloseButton?.onClick.AddListener(OnCalibrationSaveAndCloseClicked);
        }

        public void OnActivated()
        {
            SyncImportCalibrationControls();
            _ctx?.View?.ImportCalibrationModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState() => SyncImportCalibrationControls();
        public void Tick(float dt) { }
        public void Dispose() { }

        public void SyncImportCalibrationControls(AvatarCalibrationProfile detectedOverride = null)
        {
            DesktopUiView view = _ctx?.View;
            if (view == null || _ctx.CompanionSettings == null) return;

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                float seat = _ctx.CompanionSettings.avatarSeatHeightOffset;
                float eye = _ctx.CompanionSettings.avatarEyeLevelOffset;
                float grip = _ctx.CompanionSettings.avatarTeacupGripOffset;

                if (view.ImportCalibSeatSlider != null) view.ImportCalibSeatSlider.value = seat;
                if (view.ImportCalibSeatValueText != null) view.ImportCalibSeatValueText.text = seat.ToString("0.00");
                if (view.ImportCalibEyeSlider != null) view.ImportCalibEyeSlider.value = eye;
                if (view.ImportCalibEyeValueText != null) view.ImportCalibEyeValueText.text = eye.ToString("0.00");
                if (view.ImportCalibGripSlider != null) view.ImportCalibGripSlider.value = grip;
                if (view.ImportCalibGripValueText != null) view.ImportCalibGripValueText.text = grip.ToString("0.00");

                if (view.ImportCalibSummaryText != null)
                {
                    AvatarCalibrationProfile live = detectedOverride ?? (_ctx.Bridge != null
                        ? _ctx.Bridge.DetectActiveAvatarCalibrationMetrics()
                        : new AvatarCalibrationProfile());
                    string styleLabel = string.IsNullOrWhiteSpace(live.recommendedRenderStyle)
                        ? "AnimeToon"
                        : live.recommendedRenderStyle;
                    string heightStr = live.detectedHeightMeters > 0.05f
                        ? $"{live.detectedHeightMeters:0.00}m"
                        : "1.65m";
                    string craftBadge = live.FormatV7CraftBadge();
                    string craftSuffix = string.IsNullOrEmpty(craftBadge) ? string.Empty : $" • {craftBadge}";
                    string sdfBadge = _ctx.LookDevShaderLabService != null
                        ? _ctx.LookDevShaderLabService.GetActiveFaceSdfBadge()
                        : (_ctx.Bridge != null && _ctx.Bridge.ResolveActiveFaceSdfSource(out string sdfLabel) >= 0 ? $"SDF: {sdfLabel}" : "SDF: Default");
                    view.ImportCalibSummaryText.text =
                        $"Detected: {styleLabel} • Height {heightStr} • ARKit52: {live.detectedArkit52Count}/52 • {sdfBadge}{craftSuffix}";
                }

                _ctx.OnUpdateRenderStyleButtonLabel?.Invoke();
                if (view.ImportCalibVoicePresetLabel != null && _ctx.DesktopSettings != null)
                {
                    VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(_ctx.DesktopSettings.voiceLanguage);
                    view.ImportCalibVoicePresetLabel.text = $"Voice: {_ctx.GetActiveVoicePresetDisplayName(lang)}";
                }
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }

        private void OnCalibrationRebakeSdfClicked()
        {
            if (_ctx == null) return;
            string hint = _ctx.AvatarLoader != null && _ctx.AvatarLoader.IsCustomAvatarActive
                ? _ctx.AvatarLoader.ActiveModelPath
                : _activeAvatarCalibrationKey;
            bool ok;
            string msg;
            if (_ctx.LookDevShaderLabService != null)
            {
                ok = _ctx.LookDevShaderLabService.RebakeActiveFaceSdf(hint, out msg, forceRebake: true);
            }
            else if (_ctx.Bridge != null)
            {
                ok = _ctx.Bridge.RebakeActiveAvatarFaceSdf(hint, null, out msg, forceRebake: true);
            }
            else
            {
                ok = false;
                msg = "Avatar bridge unavailable.";
            }
            SyncImportCalibrationControls();
            _ctx.OnSyncSettingsControlsFromDto?.Invoke();
            _ctx.SetSettingsFeedback(msg, isError: !ok);
        }

        private void OnImportCalibrationSliderChanged()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            float seat = view.ImportCalibSeatSlider != null ? view.ImportCalibSeatSlider.value : 0f;
            float eye = view.ImportCalibEyeSlider != null ? view.ImportCalibEyeSlider.value : 0f;
            float grip = view.ImportCalibGripSlider != null ? view.ImportCalibGripSlider.value : 0f;

            if (view.ImportCalibSeatValueText != null) view.ImportCalibSeatValueText.text = seat.ToString("0.00");
            if (view.ImportCalibEyeValueText != null) view.ImportCalibEyeValueText.text = eye.ToString("0.00");
            if (view.ImportCalibGripValueText != null) view.ImportCalibGripValueText.text = grip.ToString("0.00");

            var profile = new AvatarCalibrationProfile
            {
                seatHeightOffsetMeters = seat,
                eyeLevelOffsetMeters = eye,
                teacupGripOffsetMeters = grip,
                chairForwardOffsetMeters = _ctx.CompanionSettings?.avatarChairForwardOffset ?? 0f,
                recommendedRenderStyle = _ctx.CompanionSettings?.avatarRenderStyle ?? "Auto"
            }.Clamp();

            _ctx.Bridge?.ApplyAvatarCalibration(profile);
            if (_ctx.SuppressUiEvents || _ctx.CompanionSettings == null) return;
            _ctx.CompanionSettings.ApplyCalibrationProfile(profile);
            _ctx.CompanionSettings.UpsertAvatarCalibration(ResolveCurrentAvatarCalibrationKey(), profile);
            _ctx.SaveCompanionSettings();
        }

        public void HandleAvatarChanged(AvatarChangedEvent evt)
        {
            if (_ctx == null || _ctx.CompanionSettings == null) return;

            string key = ResolveAvatarCalibrationKey(evt);
            _activeAvatarCalibrationKey = key;

            AvatarCalibrationProfile resolved;
            if (_ctx.CompanionSettings.TryGetSavedAvatarCalibration(key, out AvatarCalibrationProfile saved))
            {
                resolved = saved;
                _ctx.Bridge?.ApplyAvatarCalibration(resolved);
            }
            else if (evt.IsCustomAvatar && _ctx.Bridge != null)
            {
                resolved = _ctx.Bridge.AutoCalibrateActiveAvatar();
                _ctx.CompanionSettings.UpsertAvatarCalibration(key, resolved);
            }
            else
            {
                resolved = new AvatarCalibrationProfile
                {
                    recommendedRenderStyle = _ctx.CompanionSettings.avatarRenderStyle
                }.Clamp();
                _ctx.Bridge?.ApplyAvatarCalibration(resolved);
            }

            _ctx.CompanionSettings.ApplyCalibrationProfile(resolved);
            _ctx.SaveCompanionSettings();
            SyncImportCalibrationControls(evt.IsCustomAvatar ? resolved : null);
        }

        private string ResolveCurrentAvatarCalibrationKey()
        {
            if (!string.IsNullOrWhiteSpace(_activeAvatarCalibrationKey))
            {
                return _activeAvatarCalibrationKey;
            }
            return CompanionSettingsDto.NormalizeAvatarCalibrationKey(_ctx?.CompanionSettings?.activeModelSource);
        }

        private string ResolveAvatarCalibrationKey(AvatarChangedEvent evt)
        {
            if (!evt.IsCustomAvatar)
            {
                return "shiba_miyuki.vrm";
            }
            if (!string.IsNullOrWhiteSpace(evt.DisplayName) &&
                !string.Equals(evt.DisplayName.Trim(), "user_loaded_model", StringComparison.OrdinalIgnoreCase))
            {
                return CompanionSettingsDto.NormalizeAvatarCalibrationKey(evt.DisplayName);
            }
            if (!string.IsNullOrWhiteSpace(evt.ModelPath))
            {
                return CompanionSettingsDto.NormalizeAvatarCalibrationKey(evt.ModelPath);
            }
            return CompanionSettingsDto.NormalizeAvatarCalibrationKey(_ctx?.CompanionSettings?.activeModelSource);
        }

        private void OnCalibrationAutoDetectClicked()
        {
            AvatarCalibrationProfile detected = _ctx.Bridge != null
                ? _ctx.Bridge.AutoCalibrateActiveAvatar()
                : AvatarCalibrationProfile.AutoCalibrateFromAvatar(null, null);

            if (_ctx.CompanionSettings != null)
            {
                _ctx.CompanionSettings.ApplyCalibrationProfile(detected);
                _ctx.CompanionSettings.UpsertAvatarCalibration(ResolveCurrentAvatarCalibrationKey(), detected);
                _ctx.SaveCompanionSettings();
            }
            SyncImportCalibrationControls(detected);
            _ctx.SetSettingsFeedback("Auto-detected avatar height, seat, eye, and grip calibration.", isError: false);
        }

        private void OnCalibrationResetClicked()
        {
            var zeroProfile = new AvatarCalibrationProfile
            {
                recommendedRenderStyle = _ctx.CompanionSettings?.avatarRenderStyle ?? "Auto"
            }.Clamp();

            _ctx.Bridge?.ApplyAvatarCalibration(zeroProfile);
            if (_ctx.CompanionSettings != null)
            {
                _ctx.CompanionSettings.ApplyCalibrationProfile(zeroProfile);
                _ctx.CompanionSettings.UpsertAvatarCalibration(ResolveCurrentAvatarCalibrationKey(), zeroProfile);
                _ctx.SaveCompanionSettings();
            }
            SyncImportCalibrationControls();
            _ctx.SetSettingsFeedback("Reset avatar calibration offsets to default.", isError: false);
        }

        private void OnCalibrationCycleVoicePresetClicked()
        {
            if (_ctx.DesktopSettings == null) return;
            VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(_ctx.DesktopSettings.voiceLanguage);
            IReadOnlyList<VoicePresetOption> options = lang == VoiceLanguage.Japanese
                ? VoiceProsodyMapper.GetPresetsForLanguage(lang)
                : VoiceProsodyMapper.GetAllEnglishPresets();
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

            VoicePresetOption chosen = options[nextIdx];
            if (lang == VoiceLanguage.Japanese) _ctx.DesktopSettings.japaneseVoicePreset = chosen.Id;
            else _ctx.DesktopSettings.englishVoicePreset = chosen.Id;

            _ctx.SaveDesktopSettings();
            _ctx.ApplyAllSettingsToServices();
            _ctx.SyncSettingsControlsFromDto();
            SyncImportCalibrationControls();
            _ctx.SetSettingsFeedback($"Voice preset: {chosen.DisplayName}.", isError: false);
        }

        private void OnCalibrationVoiceTestClicked()
        {
            float rate = _ctx.CompanionSettings != null ? _ctx.CompanionSettings.speechRate : 1.04f;
            float vol = _ctx.VoiceManager != null ? _ctx.VoiceManager.Volume : 0.90f;
            _ctx.VoiceManager?.TestVoice(rate, vol, "Calibration voice check complete. Ready when you are!");
        }

        private void OnCalibrationSaveAndCloseClicked()
        {
            _ctx.SaveCompanionSettings();
            _ctx.SaveDesktopSettings();
            _ctx.SetActiveDrawer(ActiveDrawer.None);
            _ctx.SetSettingsFeedback("Avatar calibration saved.", isError: false);
        }
    }
}

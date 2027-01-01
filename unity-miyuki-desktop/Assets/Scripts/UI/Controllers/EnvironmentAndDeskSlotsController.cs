using System;
using System.Globalization;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Studio Environment Customizer modal (time-of-day, weather VFX, backdrop/stage,
    /// room realism blend, ambient soundscape layers, and modular study desk slots).
    /// </summary>
    internal sealed class EnvironmentAndDeskSlotsController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private EnvironmentMoodWeatherSection _moodWeatherSection;
        private EnvironmentFlowGuardianSection _flowGuardianSection;
        private EnvironmentRealityLockSection _realityLockSection;

        public ActiveDrawer DrawerKind => ActiveDrawer.Environment;
        public GameObject RootObject => _ctx?.View?.EnvironmentModalRoot;

        /// <summary>
        /// Binds Environment modal controls and modular desk personalization slots.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            view.EnvCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));

            DesktopUiControllerContext.BindButtonDictionary(view.EnvWorkPeriodButtons, ApplyStudioWorkPeriod);
            DesktopUiControllerContext.BindButtonDictionary(view.EnvWeatherButtons, ApplyStudioWeather);
            DesktopUiControllerContext.BindButtonDictionary(view.EnvBackdropButtons, ApplyStudioBackdrop);
            DesktopUiControllerContext.BindButtonDictionary(view.EnvRoomStageButtons, ApplyStudioBackdrop);
            DesktopUiControllerContext.BindButtonDictionary(view.EnvActivityButtons, activity =>
            {
                _ctx.Bridge?.SetActivity(activity, syncCamera: true);
                UpdateStudioEnvButtons();
            });

            view.EnvRainSlider?.onValueChanged.AddListener(v => OnAmbientSliderChanged(AmbientLayerKind.Rain, v, view.EnvRainValueText));
            view.EnvSnowSlider?.onValueChanged.AddListener(v => OnAmbientSliderChanged(AmbientLayerKind.SnowWind, v, view.EnvSnowValueText));
            view.EnvChimesSlider?.onValueChanged.AddListener(v => OnAmbientSliderChanged(AmbientLayerKind.WindChimes, v, view.EnvChimesValueText));
            view.EnvNightSlider?.onValueChanged.AddListener(v => OnAmbientSliderChanged(AmbientLayerKind.NightAmbience, v, view.EnvNightValueText));

            view.EnvRoomRealismSlider?.onValueChanged.AddListener(v =>
            {
                if (view.EnvRoomRealismValueText != null) view.EnvRoomRealismValueText.text = v.ToString("0.00");
                if (_ctx.SuppressUiEvents) return;
                float clamped = Mathf.Clamp01(v);
                if (_ctx.CompanionSettings != null)
                {
                    _ctx.CompanionSettings.roomRealismBlend = clamped;
                    _ctx.SaveCompanionSettings();
                }
                _ctx.Bridge?.SetRoomRealismBlend(clamped);
            });

            view.EnvKeepsakeButton?.onClick.AddListener(OnCycleDeskKeepsakeClicked);
            view.EnvTeacupButton?.onClick.AddListener(OnCycleDeskTeacupClicked);
            view.EnvWallArtButton?.onClick.AddListener(OnCycleDeskWallArtClicked);
            view.EnvWallArtApplyButton?.onClick.AddListener(OnApplyCustomWallArtClicked);
            view.EnvWallArtCustomInput?.onSubmit.AddListener(_ => OnApplyCustomWallArtClicked());

            Release30DUiView r30d = view.Release30DView;
            if (r30d != null)
            {
                r30d.SplatLoadFileButton?.onClick.AddListener(OnLoadSplatRoomClicked);
                r30d.SplatExposureSlider?.onValueChanged.AddListener(v =>
                {
                    if (r30d.SplatExposureValueText != null) r30d.SplatExposureValueText.text = v.ToString("0.00", CultureInfo.InvariantCulture);
                    if (_ctx.SuppressUiEvents) return;
                    _ctx.Bridge?.SetSplatRoomExposure(v);
                });
                r30d.SplatScaleSlider?.onValueChanged.AddListener(v =>
                {
                    if (r30d.SplatScaleValueText != null) r30d.SplatScaleValueText.text = v.ToString("0.00", CultureInfo.InvariantCulture);
                    if (_ctx.SuppressUiEvents) return;
                    _ctx.Bridge?.SetSplatRoomScale(v);
                });
            }

            _moodWeatherSection = new EnvironmentMoodWeatherSection(_ctx, UpdateStudioEnvButtons);
            _moodWeatherSection.Bind(view);

            _flowGuardianSection = new EnvironmentFlowGuardianSection(_ctx, UpdateStudioEnvButtons);
            _flowGuardianSection.Bind(view);

            _realityLockSection = new EnvironmentRealityLockSection(_ctx);
            _realityLockSection.Bind(view);
        }

        public void OnActivated()
        {
            UpdateStudioEnvButtons();
            UpdateDeskSlotControls();
            SyncFromState();
            _ctx?.View?.EnvironmentModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState()
        {
            DesktopUiView view = _ctx?.View;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (view == null || ds == null) return;

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                if (view.EnvRainSlider != null) view.EnvRainSlider.value = ds.ambientRainVolume;
                if (view.EnvRainValueText != null) view.EnvRainValueText.text = ds.ambientRainVolume.ToString("0.00");
                if (view.EnvSnowSlider != null) view.EnvSnowSlider.value = ds.ambientSnowVolume;
                if (view.EnvSnowValueText != null) view.EnvSnowValueText.text = ds.ambientSnowVolume.ToString("0.00");
                if (view.EnvChimesSlider != null) view.EnvChimesSlider.value = ds.ambientChimesVolume;
                if (view.EnvChimesValueText != null) view.EnvChimesValueText.text = ds.ambientChimesVolume.ToString("0.00");
                if (view.EnvNightSlider != null) view.EnvNightSlider.value = ds.ambientNightVolume;
                if (view.EnvNightValueText != null) view.EnvNightValueText.text = ds.ambientNightVolume.ToString("0.00");

                float realism = _ctx.CompanionSettings != null ? Mathf.Clamp01(_ctx.CompanionSettings.roomRealismBlend) : 0f;
                if (view.EnvRoomRealismSlider != null) view.EnvRoomRealismSlider.value = realism;
                if (view.EnvRoomRealismValueText != null) view.EnvRoomRealismValueText.text = realism.ToString("0.00");

                SyncSplatRoomControls();
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }

            UpdateStudioEnvButtons();
            UpdateDeskSlotControls();
            SyncBackdropCustomizations();
            _moodWeatherSection?.SyncControls();
            _flowGuardianSection?.SyncControls();
            _realityLockSection?.SyncControls();
        }

        public void Tick(float dt)
        {
            _flowGuardianSection?.Tick();
            _realityLockSection?.Tick();
        }
        public void Dispose()
        {
            _moodWeatherSection?.Dispose();
            _moodWeatherSection = null;
            _flowGuardianSection?.Dispose();
            _flowGuardianSection = null;
            _realityLockSection?.Dispose();
            _realityLockSection = null;
        }

        public void SyncBackdropCustomizations()
        {
            if (_ctx?.Bridge?.BackdropController == null) return;

            DesktopSettingsDto ds = _ctx.DesktopSettings;
            bool unlocked = ds != null && (ds.keepsakeSnowflakeUnlocked || ds.totalFocusSessions >= 1);
            string keepsakeSlot = ds != null ? ds.deskKeepsakeSlot : "CrystalSnowflake";
            int sessions = ds != null ? ds.totalFocusSessions : 0;
            if (unlocked && sessions < 1) sessions = 1;

            _ctx.Bridge.BackdropController.SetSnowflakeKeepsakeUnlocked(unlocked);
            _ctx.Bridge.BackdropController.SetDeskKeepsake(keepsakeSlot, sessions);
            _ctx.Bridge.BackdropController.SetDeskTeacupStyle(ds != null ? ds.deskTeacupStyle : "PorcelainSnowflake");
            DeskWallArtPreset wallPreset = DeskSlotHelper.ParseWallArtPreset(ds != null ? ds.deskWallArtPreset : "AcademyCrestArt");
            if (wallPreset == DeskWallArtPreset.PhotoDiaryMemory && _ctx.LivingPhotoWallService != null)
            {
                _ctx.LivingPhotoWallService.ApplyPersistedStateToDeskAsync().SafeFireAndForget(nameof(Creative.LivingPhotoWallService.ApplyPersistedStateToDeskAsync));
            }
            else
            {
                _ctx.Bridge.BackdropController.SetDeskWallArt(
                    ds != null ? ds.deskWallArtPreset : "AcademyCrestArt",
                    ds?.deskWallArtCustomPath);
            }
        }

        public void UpdateStudioEnvButtons()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            string rawPeriod = _ctx.Bridge?.EnvironmentDirector != null
                ? _ctx.Bridge.EnvironmentDirector.CurrentWorkPeriodName
                : _ctx.CompanionSettings?.workPeriod;
            string activePeriod = MiyukiEnvironmentDirector.ToWorkPeriodName(
                MiyukiEnvironmentDirector.ParseWorkPeriod(rawPeriod));
            DesktopUiControllerContext.HighlightButtonDictionary(view.EnvWorkPeriodButtons, activePeriod);

            string rawWeather = _ctx.Bridge?.EnvironmentDirector != null
                ? _ctx.Bridge.EnvironmentDirector.CurrentWeatherPresetName
                : _ctx.CompanionSettings?.weatherPreset;
            string activeWeather = MiyukiEnvironmentDirector.ToWeatherPresetName(
                MiyukiEnvironmentDirector.ParseWeatherPreset(rawWeather));
            DesktopUiControllerContext.HighlightButtonDictionary(view.EnvWeatherButtons, activeWeather);

            string rawBackdrop = _ctx.Bridge != null ? _ctx.Bridge.CurrentBackdropPreset : _ctx.CompanionSettings?.backdropPreset;
            string activeBackdrop = MiyukiBackdropController.NormalizePresetName(rawBackdrop);
            DesktopUiControllerContext.HighlightButtonDictionary(view.EnvBackdropButtons, activeBackdrop);
            DesktopUiControllerContext.HighlightButtonDictionary(view.EnvRoomStageButtons, activeBackdrop);

            MiyukiActivityState activeActivity = _ctx.Bridge?.ActivityController != null
                ? _ctx.Bridge.ActivityController.CurrentActivity
                : MiyukiActivityState.SeatedIdle;
            foreach (var kvp in view.EnvActivityButtons)
            {
                bool match = MiyukiActivityController.ParseActivity(kvp.Key) == activeActivity;
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = match ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }
        }

        private void OnAmbientSliderChanged(AmbientLayerKind layer, float val, TextMeshProUGUI label)
        {
            if (label != null) label.text = val.ToString("0.00");
            if (_ctx.SuppressUiEvents || _ctx.SoundscapeMixer == null) return;
            _ctx.SoundscapeMixer.SetAmbientLayerVolume(layer, val);
            if (_ctx.DesktopSettings != null)
            {
                _ctx.SoundscapeMixer.WriteToSettings(_ctx.DesktopSettings);
                _ctx.SaveDesktopSettings();
            }
        }

        private void ApplyStudioWorkPeriod(string period)
        {
            string normalized = MiyukiEnvironmentDirector.ToWorkPeriodName(MiyukiEnvironmentDirector.ParseWorkPeriod(period));
            if (_ctx.CompanionSettings != null) _ctx.CompanionSettings.workPeriod = normalized;
            _ctx.Bridge?.SetWorkPeriod(normalized, immediate: false);
            _ctx.SaveCompanionSettings();
            _moodWeatherSection?.NotifyManualOverride("Work Period");
            _ctx.UpdateWorkPeriodAndWeatherButtons();
            UpdateStudioEnvButtons();
        }

        private void ApplyStudioWeather(string weather)
        {
            string normalized = MiyukiEnvironmentDirector.ToWeatherPresetName(MiyukiEnvironmentDirector.ParseWeatherPreset(weather));
            if (_ctx.CompanionSettings != null) _ctx.CompanionSettings.weatherPreset = normalized;
            _ctx.Bridge?.SetWeatherPreset(normalized, immediate: false);
            _ctx.SaveCompanionSettings();
            _moodWeatherSection?.NotifyManualOverride("Weather");
            _ctx.UpdateWorkPeriodAndWeatherButtons();
            UpdateStudioEnvButtons();
        }

        private void ApplyStudioBackdrop(string backdrop)
        {
            string normalized = MiyukiBackdropController.NormalizePresetName(backdrop);
            if (_ctx.CompanionSettings != null) _ctx.CompanionSettings.backdropPreset = normalized;
            _ctx.Bridge?.SetBackdropPreset(normalized);
            _ctx.SaveCompanionSettings();
            _ctx.UpdateBackdropPresetButtons();
            UpdateStudioEnvButtons();
        }

        private void OnCycleDeskKeepsakeClicked()
        {
            if (_ctx.DesktopSettings == null) return;
            PhotoWallStateDto wall = _ctx.LivingPhotoWallService?.GetState();
            DeskKeepsakeKind next = wall != null
                ? DeskSlotHelper.CycleNextUnlockedKeepsake(_ctx.DesktopSettings.deskKeepsakeSlot, wall.unlockedKeepsakeIds)
                : DeskSlotHelper.CycleNextKeepsake(_ctx.DesktopSettings.deskKeepsakeSlot);
            string id = DeskSlotHelper.ToKeepsakeId(next);
            _ctx.DesktopSettings.deskKeepsakeSlot = id;
            if (_ctx.LivingPhotoWallService != null) _ctx.LivingPhotoWallService.SelectKeepsake(id);
            else _ctx.SaveDesktopSettings();
            SyncBackdropCustomizations();
            UpdateDeskSlotControls();
        }

        private void OnCycleDeskTeacupClicked()
        {
            if (_ctx.DesktopSettings == null) return;
            PhotoWallStateDto wall = _ctx.LivingPhotoWallService?.GetState();
            DeskTeacupStyle next = wall != null
                ? DeskSlotHelper.CycleNextUnlockedTeacupStyle(_ctx.DesktopSettings.deskTeacupStyle, wall.unlockedTeacupIds)
                : DeskSlotHelper.CycleNextTeacupStyle(_ctx.DesktopSettings.deskTeacupStyle);
            string id = DeskSlotHelper.ToTeacupStyleId(next);
            _ctx.DesktopSettings.deskTeacupStyle = id;
            if (_ctx.LivingPhotoWallService != null) _ctx.LivingPhotoWallService.SelectTeacupStyle(id);
            else _ctx.SaveDesktopSettings();
            SyncBackdropCustomizations();
            UpdateDeskSlotControls();
        }

        private void OnCycleDeskWallArtClicked()
        {
            if (_ctx.DesktopSettings == null) return;
            DeskWallArtPreset next = DeskSlotHelper.CycleNextWallArtPreset(_ctx.DesktopSettings.deskWallArtPreset);
            _ctx.DesktopSettings.deskWallArtPreset = DeskSlotHelper.ToWallArtPresetId(next);
            _ctx.DesktopSettings.deskWallArtCustomPath = string.Empty;
            _ctx.LivingPhotoWallService?.ClearFramedPhoto();
            _ctx.SaveDesktopSettings();
            SyncBackdropCustomizations();
            UpdateDeskSlotControls();
        }

        private void OnApplyCustomWallArtClicked()
        {
            DesktopUiView view = _ctx?.View;
            if (_ctx.DesktopSettings == null || view?.EnvWallArtCustomInput == null) return;
            string rawPath = view.EnvWallArtCustomInput.text;
            if (DeskSlotHelper.IsSafeWallArtPath(rawPath, out string canonical, out string err))
            {
                _ctx.DesktopSettings.deskWallArtPreset = "CustomImage";
                _ctx.DesktopSettings.deskWallArtCustomPath = canonical;
                _ctx.LivingPhotoWallService?.ClearFramedPhoto();
                _ctx.SaveDesktopSettings();
                SyncBackdropCustomizations();
                UpdateDeskSlotControls();
                _ctx.SetSettingsFeedback("Applied custom study wall-art texture.", isError: false);
            }
            else
            {
                _ctx.SetSettingsFeedback($"Wall art rejected: {err}", isError: true);
            }
        }

        private void UpdateDeskSlotControls()
        {
            DesktopUiView view = _ctx?.View;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (view == null || ds == null) return;

            if (view.EnvKeepsakeLabel != null)
            {
                DeskKeepsakeKind k = DeskSlotHelper.ParseKeepsake(ds.deskKeepsakeSlot);
                view.EnvKeepsakeLabel.text = $"Keepsake: {DeskSlotHelper.ToKeepsakeDisplayName(k)}";
            }
            if (view.EnvTeacupLabel != null)
            {
                DeskTeacupStyle t = DeskSlotHelper.ParseTeacupStyle(ds.deskTeacupStyle);
                view.EnvTeacupLabel.text = $"Teacup: {DeskSlotHelper.ToTeacupDisplayName(t)}";
            }
            if (view.EnvWallArtLabel != null)
            {
                DeskWallArtPreset w = DeskSlotHelper.ParseWallArtPreset(ds.deskWallArtPreset);
                view.EnvWallArtLabel.text = $"Wall Art: {DeskSlotHelper.ToWallArtDisplayName(w)}";
            }
            if (view.EnvWallArtCustomInput != null &&
                !string.Equals(view.EnvWallArtCustomInput.text, ds.deskWallArtCustomPath ?? string.Empty, StringComparison.Ordinal))
            {
                view.EnvWallArtCustomInput.SetTextWithoutNotify(ds.deskWallArtCustomPath ?? string.Empty);
            }
        }

        private void OnLoadSplatRoomClicked()
        {
            if (_ctx?.WindowAdapter == null || _ctx.Bridge == null) return;
            string path = _ctx.WindowAdapter.OpenFileDialog(
                "Load 3D Gaussian Splat Room",
                "Gaussian Splat Files (*.spz;*.glb;*.gltf;*.splat;*.ply)|*.spz;*.glb;*.gltf;*.splat;*.ply|All Files (*.*)|*.*",
                "spz");
            if (string.IsNullOrWhiteSpace(path)) return;

            Release30DUiView r30d = _ctx.View?.Release30DView;
            if (_ctx.Bridge.LoadGaussianSplatRoom(path, out string err))
            {
                if (_ctx.CompanionSettings != null)
                {
                    _ctx.CompanionSettings.backdropPreset = "Gaussian Splat Room";
                    _ctx.SaveCompanionSettings();
                }
                _ctx.UpdateBackdropPresetButtons();
                UpdateStudioEnvButtons();
                SyncSplatRoomControls();
                if (r30d?.SplatStatusText != null)
                {
                    int cnt = _ctx.Bridge.BackdropController?.ActiveGaussianSplatRenderer?.SplatCount ?? 0;
                    r30d.SplatStatusText.text = $"Loaded {System.IO.Path.GetFileName(path)} ({cnt} splats)";
                    r30d.SplatStatusText.color = DesktopUiTheme.AccentEmerald;
                }
            }
            else if (r30d?.SplatStatusText != null)
            {
                r30d.SplatStatusText.text = $"Splat load failed: {err}";
                r30d.SplatStatusText.color = DesktopUiTheme.AccentDanger;
            }
        }

        private void SyncSplatRoomControls()
        {
            Release30DUiView r30d = _ctx?.View?.Release30DView;
            if (r30d == null) return;
            MiyukiBackdropController bc = _ctx.Bridge?.BackdropController;
            float exposure = bc != null ? bc.SplatExposure : 1.0f;
            float scale = bc != null ? bc.SplatScale : 1.0f;

            if (r30d.SplatExposureSlider != null) r30d.SplatExposureSlider.SetValueWithoutNotify(exposure);
            if (r30d.SplatExposureValueText != null) r30d.SplatExposureValueText.text = exposure.ToString("0.00", CultureInfo.InvariantCulture);
            if (r30d.SplatScaleSlider != null) r30d.SplatScaleSlider.SetValueWithoutNotify(scale);
            if (r30d.SplatScaleValueText != null) r30d.SplatScaleValueText.text = scale.ToString("0.00", CultureInfo.InvariantCulture);

            if (r30d.SplatStatusText != null && bc?.ActiveGaussianSplatRenderer != null)
            {
                int cnt = bc.ActiveGaussianSplatRenderer.SplatCount;
                int shDeg = bc.ActiveGaussianSplatRenderer.ShDegree;
                bool fallback = bc.ActiveGaussianSplatAsset != null && bc.ActiveGaussianSplatAsset.IsProceduralFallback;
                r30d.SplatStatusText.text = fallback
                    ? $"Cozy Alcove Fallback ({cnt} splats) • Ready for .spz/.glb/.splat/.ply"
                    : $"Custom 3DGS Room ({cnt} splats • SH{shDeg})";
            }
        }
    }
}

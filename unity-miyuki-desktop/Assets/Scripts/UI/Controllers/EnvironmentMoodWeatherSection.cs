using System;
using System.Globalization;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator owned by EnvironmentAndDeskSlotsController binding the Round 1 (#42 / C14)
    /// Mood Weather Engine card (opt-in Auto toggle, permanent 1-click Lock Stage override,
    /// 6 atmosphere preview chips, intensity slider, and glass-box Stage Reason badge).
    /// </summary>
    internal sealed class EnvironmentMoodWeatherSection : IUiSectionController
    {
        private readonly DesktopUiControllerContext _ctx;
        private readonly Action _onSyncParentButtons;
        private MoodWeatherEngineService _service;
        private bool _subscribed;
        private bool _suppressLocalEvents;

        public EnvironmentMoodWeatherSection(DesktopUiControllerContext ctx, Action onSyncParentButtons)
        {
            _ctx = ctx;
            _onSyncParentButtons = onSyncParentButtons;
        }

        private MoodWeatherEngineService ResolveService()
        {
            if (_service == null &&
                _ctx?.CompanionContext != null &&
                _ctx.CompanionContext.TryGetService(out MoodWeatherEngineService svc))
            {
                _service = svc;
            }
            if (_service != null && !_subscribed)
            {
                _service.StateChanged += HandleServiceStateChanged;
                _subscribed = true;
            }
            return _service;
        }

        public void Bind(DesktopUiView view)
        {
            MoodWeatherUiView mw = view?.VisualLabView?.MoodWeatherView;
            if (mw == null) return;

            mw.AutoToggleButton?.onClick.AddListener(OnAutoToggleClicked);
            mw.LockStageButton?.onClick.AddListener(OnLockStageClicked);
            DesktopUiControllerContext.BindButtonDictionary(mw.AtmosphereButtons, OnAtmospherePresetClicked);
            mw.IntensitySlider?.onValueChanged.AddListener(OnIntensityChanged);

            ResolveService();
            SyncControls();
        }

        public void Dispose()
        {
            if (_service != null && _subscribed)
            {
                _service.StateChanged -= HandleServiceStateChanged;
                _subscribed = false;
            }
        }

        public void NotifyManualOverride(string source)
        {
            ResolveService()?.NotifyManualEnvironmentOverride(source);
            SyncControls();
        }

        public void SyncControls()
        {
            MoodWeatherUiView mw = _ctx?.View?.VisualLabView?.MoodWeatherView;
            if (mw == null) return;

            MoodWeatherEngineService svc = ResolveService();
            bool autoOn = svc != null && svc.AutoEnabled;
            bool locked = svc != null && svc.ManualStageLock;
            float intensity = svc != null ? svc.IntensityScale : 0.75f;
            string activeId = svc != null ? MoodWeatherSolver.ToConfigString(svc.ActivePreset) : "SereneClear";
            string reason = svc != null ? svc.ReasonSummary : "Manual stage control";

            bool prevSuppress = _suppressLocalEvents;
            _suppressLocalEvents = true;
            try
            {
                if (mw.AutoToggleLabel != null)
                {
                    mw.AutoToggleLabel.text = autoOn ? "Auto Mood: On" : "Auto Mood: Off";
                }
                Image autoImg = mw.AutoToggleButton != null ? mw.AutoToggleButton.GetComponent<Image>() : null;
                if (autoImg != null)
                {
                    autoImg.color = autoOn ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                }

                if (mw.LockStageLabel != null)
                {
                    mw.LockStageLabel.text = locked ? "Stage: LOCKED" : "Lock Stage";
                }
                Image lockImg = mw.LockStageButton != null ? mw.LockStageButton.GetComponent<Image>() : null;
                if (lockImg != null)
                {
                    lockImg.color = locked ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                }

                if (mw.IntensitySlider != null) mw.IntensitySlider.SetValueWithoutNotify(intensity);
                if (mw.IntensityValueText != null) mw.IntensityValueText.text = intensity.ToString("0.00", CultureInfo.InvariantCulture);

                foreach (var kv in mw.AtmosphereButtons)
                {
                    if (kv.Value == null) continue;
                    bool isActive = string.Equals(kv.Key, activeId, StringComparison.OrdinalIgnoreCase);
                    Image img = kv.Value.GetComponent<Image>();
                    if (img != null) img.color = isActive ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                }

                if (mw.ReasonText != null)
                {
                    string lockTag = locked ? " [Locked]" : (autoOn ? " [Auto]" : " [Manual]");
                    mw.ReasonText.text = $"Stage Reason{lockTag}: {reason}";
                }
            }
            finally
            {
                _suppressLocalEvents = prevSuppress;
            }
        }

        private void HandleServiceStateChanged()
        {
            SyncControls();
            _onSyncParentButtons?.Invoke();
        }

        private void OnAutoToggleClicked()
        {
            if (_suppressLocalEvents) return;
            MoodWeatherEngineService svc = ResolveService();
            if (svc == null) return;
            svc.SetAutoEnabled(!svc.AutoEnabled, persist: true);
            SyncControls();
            _onSyncParentButtons?.Invoke();
        }

        private void OnLockStageClicked()
        {
            if (_suppressLocalEvents) return;
            MoodWeatherEngineService svc = ResolveService();
            if (svc == null) return;
            svc.SetManualStageLock(!svc.ManualStageLock, persist: true);
            SyncControls();
        }

        private void OnAtmospherePresetClicked(string presetId)
        {
            if (_suppressLocalEvents) return;
            MoodWeatherEngineService svc = ResolveService();
            if (svc == null) return;
            MoodAtmospherePreset parsed = MoodWeatherSolver.ParsePreset(presetId);
            svc.PreviewManualPreset(parsed, lockStage: true, persist: true);
            SyncControls();
            _onSyncParentButtons?.Invoke();
        }

        private void OnIntensityChanged(float val)
        {
            if (_suppressLocalEvents || (_ctx != null && _ctx.SuppressUiEvents)) return;
            MoodWeatherEngineService svc = ResolveService();
            if (svc == null) return;
            svc.SetIntensityScale(val, persist: true);
            SyncControls();
        }
    }
}

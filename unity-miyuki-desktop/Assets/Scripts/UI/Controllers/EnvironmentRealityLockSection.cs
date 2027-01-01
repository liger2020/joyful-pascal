using System;
using System.Globalization;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section wiring the Feature #16 (C5) Digital Twin Reality Lock UI card inside
    /// EnvironmentAndDeskSlotsController. Resolves RealityLockService via CompanionContext so
    /// DesktopUiControllerContext and DesktopCompanionUi stay strictly below their line ceilings.
    /// </summary>
    internal sealed class EnvironmentRealityLockSection : IUiSectionController
    {
        private readonly DesktopUiControllerContext _ctx;
        private RealityLockUiView _ui;
        private RealityLockService _service;
        private bool _subscribed;
        private bool _disposed;
        private bool _suppress;
        private bool _expanded;

        public EnvironmentRealityLockSection(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
        }

        public void Bind(DesktopUiView view)
        {
            _ui = view?.VisualLabView?.RealityLockView;
            if (_ui == null) return;

            ResolveService();

            _ui.ToggleBodyButton?.onClick.AddListener(ToggleExpanded);
            _ui.MasterToggle?.onValueChanged.AddListener(v =>
            {
                if (_suppress) return;
                _service?.SetMasterEnabled(v);
                SyncControls();
            });
            _ui.LightSourceButton?.onClick.AddListener(() =>
            {
                _service?.CycleLightSource();
                SyncControls();
            });
            _ui.SampleMonitorButton?.onClick.AddListener(() =>
            {
                _service?.SampleMonitorNowForUi();
                SyncControls();
            });
            _ui.StrengthSlider?.onValueChanged.AddListener(v =>
            {
                if (_ui.StrengthValueText != null) _ui.StrengthValueText.text = $"{(int)(v * 100f)}%";
                if (_suppress) return;
                _service?.SetChameleonStrength(v);
            });
            _ui.ManualKelvinSlider?.onValueChanged.AddListener(v =>
            {
                if (_ui.ManualKelvinValueText != null) _ui.ManualKelvinValueText.text = $"{MathF.Round(v):0}K";
                if (_suppress) return;
                _service?.SetManualKelvin(v);
            });
            _ui.AcousticsPresetButton?.onClick.AddListener(() =>
            {
                _service?.CycleAcousticPreset();
                SyncControls();
            });
            _ui.AcousticsWetSlider?.onValueChanged.AddListener(v =>
            {
                if (_ui.AcousticsWetValueText != null) _ui.AcousticsWetValueText.text = $"{(int)(v * 100f)}%";
                if (_suppress) return;
                _service?.SetAcousticsWetScale(v);
            });
            _ui.LanScalarSyncToggle?.onValueChanged.AddListener(v =>
            {
                if (_suppress) return;
                _service?.SetLanScalarSyncEnabled(v);
                SyncControls();
            });
            _ui.HearthSyncToggle?.onValueChanged.AddListener(v =>
            {
                if (_suppress) return;
                _service?.SetAmbientHearthSyncEnabled(v);
                SyncControls();
            });

            SyncControls();
        }

        private void ResolveService()
        {
            if (_disposed || _service != null || _ctx?.CompanionContext == null) return;
            if (_ctx.CompanionContext.TryGetService<RealityLockService>(out RealityLockService svc))
            {
                _service = svc;
                if (!_subscribed)
                {
                    _service.OnStateChanged += HandleServiceStateChanged;
                    _subscribed = true;
                }
            }
        }

        public void SetExpanded(bool expanded)
        {
            _expanded = expanded;
            if (_ui?.BodyRoot != null) _ui.BodyRoot.SetActive(_expanded);
            if (_ui?.ToggleBodyLabel != null) _ui.ToggleBodyLabel.text = _expanded ? "Hide" : "Expand";
        }

        private void ToggleExpanded()
        {
            SetExpanded(!_expanded);
        }

        private void HandleServiceStateChanged(RealityLockEffectiveState _)
        {
            SyncControls();
        }

        public void Tick()
        {
            if (_ui == null || _service == null || !_expanded) return;
            RealityLockEffectiveState st = _service.CurrentState;
            if (_ui.SummaryText != null && !string.Equals(_ui.SummaryText.text, st.GlassBoxSummary, StringComparison.Ordinal))
            {
                _ui.SummaryText.text = st.GlassBoxSummary;
            }
        }

        public void SyncControls()
        {
            if (_disposed || _ui == null) return;
            ResolveService();
            if (_service == null) return;

            RealityLockPreferences prefs = _service.GetPreferencesSnapshot();
            RealityLockEffectiveState st = _service.CurrentState;

            _suppress = true;
            try
            {
                if (_ui.MasterToggle != null) _ui.MasterToggle.SetIsOnWithoutNotify(prefs.masterEnabled);
                if (_ui.LightSourceLabel != null) _ui.LightSourceLabel.text = $"Light: {prefs.chameleonLightSource}";
                if (_ui.StrengthSlider != null) _ui.StrengthSlider.SetValueWithoutNotify(prefs.chameleonStrength01);
                if (_ui.StrengthValueText != null) _ui.StrengthValueText.text = $"{(int)(prefs.chameleonStrength01 * 100f)}%";
                if (_ui.ManualKelvinSlider != null) _ui.ManualKelvinSlider.SetValueWithoutNotify(prefs.manualKelvin);
                if (_ui.ManualKelvinValueText != null) _ui.ManualKelvinValueText.text = $"{MathF.Round(prefs.manualKelvin):0}K";
                if (_ui.AcousticsPresetLabel != null) _ui.AcousticsPresetLabel.text = $"Acoustics: {prefs.acousticsPreset}";
                if (_ui.AcousticsWetSlider != null) _ui.AcousticsWetSlider.SetValueWithoutNotify(prefs.acousticsWetScale01);
                if (_ui.AcousticsWetValueText != null) _ui.AcousticsWetValueText.text = $"{(int)(prefs.acousticsWetScale01 * 100f)}%";
                if (_ui.LanScalarSyncToggle != null) _ui.LanScalarSyncToggle.SetIsOnWithoutNotify(prefs.lanScalarSyncEnabled);
                if (_ui.HearthSyncToggle != null) _ui.HearthSyncToggle.SetIsOnWithoutNotify(prefs.ambientHearthSyncEnabled);

                if (_ui.StatusText != null)
                {
                    _ui.StatusText.text = st.IsActive
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            "ACTIVE • {0:0}K • RT60 {1:0.00}s{2}",
                            st.EstimatedKelvin,
                            st.Acoustics.Rt60Sec,
                            st.IsAsmrSafeClamped ? " (ASMR)" : string.Empty)
                        : "Reality Lock OFF (Opt-In • +/-18% Cel-Safe)";
                    _ui.StatusText.color = st.IsActive ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.TextPrimary;
                }
                if (_ui.SummaryText != null) _ui.SummaryText.text = st.GlassBoxSummary;
                if (_ui.HearthStatusText != null) _ui.HearthStatusText.text = _service.LastHearthStatus;
                if (_ui.BodyRoot != null) _ui.BodyRoot.SetActive(_expanded);
                if (_ui.ToggleBodyLabel != null) _ui.ToggleBodyLabel.text = _expanded ? "Hide" : "Expand";
            }
            finally
            {
                _suppress = false;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_service != null && _subscribed)
            {
                _service.OnStateChanged -= HandleServiceStateChanged;
                _subscribed = false;
            }
            _service = null;
        }
    }
}

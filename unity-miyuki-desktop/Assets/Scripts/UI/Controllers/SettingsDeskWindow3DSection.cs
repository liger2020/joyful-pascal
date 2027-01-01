using System;
using System.Globalization;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section wiring Feature #21 (F1) Head-Tracked 3D Desk Window controls inside
    /// SettingsDrawerController. Resolves DeskWindow3DService via CompanionContext to keep
    /// DesktopUiControllerContext and DesktopCompanionUi below line ceilings.
    /// </summary>
    internal sealed class SettingsDeskWindow3DSection : IUiSectionController
    {
        private readonly DesktopUiControllerContext _ctx;
        private DeskWindow3DUiView _ui;
        private DeskWindow3DService _service;
        private bool _subscribed;
        private bool _disposed;
        private bool _suppress;
        private bool _expanded;

        public SettingsDeskWindow3DSection(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
        }

        public void Bind(DesktopUiView view)
        {
            _ui = view?.VisualLabView?.DeskWindow3DView;
            if (_ui == null) return;

            ResolveService();

            _ui.ToggleBodyButton?.onClick.AddListener(ToggleExpanded);
            _ui.MasterToggle?.onValueChanged.AddListener(v =>
            {
                if (_suppress) return;
                ResolveService();
                _service?.SetEnabled(v);
                SyncControls();
            });
            _ui.ModeCycleButton?.onClick.AddListener(() =>
            {
                ResolveService();
                _service?.CycleMode();
                SyncControls();
            });
            _ui.InputSourceButton?.onClick.AddListener(() =>
            {
                ResolveService();
                _service?.CycleInputSource();
                SyncControls();
            });
            _ui.DepthStrengthSlider?.onValueChanged.AddListener(v =>
            {
                if (_ui.DepthStrengthValueText != null) _ui.DepthStrengthValueText.text = $"{(int)(v * 100f)}%";
                if (_suppress) return;
                ResolveService();
                _service?.SetDepthStrength(v);
            });
            _ui.ComfortIpdSlider?.onValueChanged.AddListener(v =>
            {
                if (_ui.ComfortIpdValueText != null) _ui.ComfortIpdValueText.text = $"{MathF.Round(v):0}mm";
                if (_suppress) return;
                ResolveService();
                _service?.SetComfortIpdMm(v);
            });
            _ui.RecenterNeutralButton?.onClick.AddListener(() =>
            {
                ResolveService();
                _service?.RecenterNeutral();
                SyncControls();
            });

            SyncControls();
        }

        public void SetExpanded(bool expanded)
        {
            _expanded = expanded;
            if (_ui?.BodyRoot != null) _ui.BodyRoot.SetActive(_expanded);
            if (_ui?.ToggleBodyLabel != null) _ui.ToggleBodyLabel.text = _expanded ? "Hide" : "Expand";
        }

        private void ToggleExpanded() => SetExpanded(!_expanded);

        private void ResolveService()
        {
            if (_disposed || _service != null || _ctx?.CompanionContext == null) return;
            if (_ctx.CompanionContext.TryGetService<DeskWindow3DService>(out DeskWindow3DService svc))
            {
                _service = svc;
                if (!_subscribed)
                {
                    _service.OnStateChanged += HandleServiceStateChanged;
                    _subscribed = true;
                }
            }
        }

        private void HandleServiceStateChanged(DeskWindow3DEffectiveState _) => SyncControls();

        public void Tick()
        {
            if (_ui == null || _service == null || !_expanded) return;
            string line = _service.BuildGlassBoxStatusLine();
            if (_ui.CapabilityBadgeText != null && !string.Equals(_ui.CapabilityBadgeText.text, line, StringComparison.Ordinal))
            {
                _ui.CapabilityBadgeText.text = line;
            }
        }

        public void SyncControls()
        {
            if (_ui == null) return;
            ResolveService();
            if (_service == null) return;

            DeskWindow3DPreferences prefs = _service.GetPreferencesSnapshot();
            DeskWindow3DEffectiveState st = _service.CurrentState;

            _suppress = true;
            try
            {
                if (_ui.MasterToggle != null) _ui.MasterToggle.SetIsOnWithoutNotify(prefs.enabled);
                if (_ui.ModeCycleLabel != null) _ui.ModeCycleLabel.text = $"Mode: {FormatModeLabel(prefs.ModeEnum)}";
                if (_ui.InputSourceLabel != null)
                {
                    _ui.InputSourceLabel.text = prefs.InputSourceEnum == DeskWindowInputSource.WebcamHeadTrack
                        ? "Input: Webcam Head"
                        : "Input: Mouse";
                }
                if (_ui.DepthStrengthSlider != null) _ui.DepthStrengthSlider.SetValueWithoutNotify(prefs.depthStrength01);
                if (_ui.DepthStrengthValueText != null) _ui.DepthStrengthValueText.text = $"{(int)(prefs.depthStrength01 * 100f)}%";
                if (_ui.ComfortIpdSlider != null) _ui.ComfortIpdSlider.SetValueWithoutNotify(prefs.comfortIpdMm);
                if (_ui.ComfortIpdValueText != null) _ui.ComfortIpdValueText.text = $"{MathF.Round(prefs.comfortIpdMm):0}mm";

                if (_ui.StatusText != null)
                {
                    if (!prefs.enabled)
                    {
                        _ui.StatusText.text = "3D Desk Window OFF (Opt-In • RAM-only)";
                        _ui.StatusText.color = DesktopUiTheme.TextPrimary;
                    }
                    else if (st.IsYielded)
                    {
                        _ui.StatusText.text = $"YIELDED ({st.YieldReason}) • Clean Perspective";
                        _ui.StatusText.color = DesktopUiTheme.AccentAmber;
                    }
                    else
                    {
                        _ui.StatusText.text = string.Format(
                            CultureInfo.InvariantCulture,
                            "ACTIVE • {0} • Depth {1:0}%",
                            FormatModeLabel(st.EffectiveMode),
                            prefs.depthStrength01 * 100f);
                        _ui.StatusText.color = DesktopUiTheme.AccentEmerald;
                    }
                }
                if (_ui.CapabilityBadgeText != null) _ui.CapabilityBadgeText.text = _service.BuildGlassBoxStatusLine();
                if (_ui.BodyRoot != null) _ui.BodyRoot.SetActive(_expanded);
                if (_ui.ToggleBodyLabel != null) _ui.ToggleBodyLabel.text = _expanded ? "Hide" : "Expand";
            }
            finally
            {
                _suppress = false;
            }
        }

        private static string FormatModeLabel(DeskWindow3DMode mode) => mode switch
        {
            DeskWindow3DMode.OffAxis2DWindow => "2D Off-Axis",
            DeskWindow3DMode.SideBySideStereo => "SBS Stereo",
            DeskWindow3DMode.AnaglyphPreview => "Anaglyph",
            DeskWindow3DMode.AutoLightField => "Auto Light-Field",
            _ => "Off"
        };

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

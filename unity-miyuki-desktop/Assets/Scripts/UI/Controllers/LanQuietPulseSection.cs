using System;
using System.Globalization;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section wiring Feature #22 (F2) Quiet Pulse micro-gesture &amp; haptic pocket link
    /// controls inside LanSyncController. Resolves QuietPulseService via CompanionContext so
    /// LanSyncController stays strictly below its 650-line ceiling.
    /// </summary>
    internal sealed class LanQuietPulseSection : IUiSectionController
    {
        private readonly DesktopUiControllerContext _ctx;
        private QuietPulseUiView _ui;
        private QuietPulseService _service;
        private bool _subscribed;
        private bool _disposed;
        private bool _suppress;
        private bool _expanded;

        public LanQuietPulseSection(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
        }

        public void Bind(DesktopUiView view)
        {
            _ui = view?.VisualLabView?.QuietPulseView;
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
            _ui.WebcamMicroGestureToggle?.onValueChanged.AddListener(v =>
            {
                if (_suppress) return;
                ResolveService();
                _service?.SetDesktopWebcamMicroGesturesEnabled(v);
                SyncControls();
            });
            _ui.PomodoroHapticToggle?.onValueChanged.AddListener(v =>
            {
                if (_suppress) return;
                ResolveService();
                _service?.SetPomodoroHapticSyncEnabled(v);
                SyncControls();
            });
            _ui.AsmrBreathHapticToggle?.onValueChanged.AddListener(v =>
            {
                if (_suppress) return;
                ResolveService();
                _service?.SetAsmrBreathHapticEnabled(v);
                SyncControls();
            });
            _ui.AirPinchBindingButton?.onClick.AddListener(() =>
            {
                ResolveService();
                _service?.CycleBindingForGesture(QuietPulseGestureKind.AirPinch);
                SyncControls();
            });
            _ui.DoublePinchBindingButton?.onClick.AddListener(() =>
            {
                ResolveService();
                _service?.CycleBindingForGesture(QuietPulseGestureKind.DoublePinch);
                SyncControls();
            });
            _ui.PeaceSignBindingButton?.onClick.AddListener(() =>
            {
                ResolveService();
                _service?.CycleBindingForGesture(QuietPulseGestureKind.PeaceSign);
                SyncControls();
            });
            _ui.TestHeartbeatButton?.onClick.AddListener(() =>
            {
                ResolveService();
                _service?.EmitTestPulse(QuietPulsePatternKind.SoftHeartbeat);
                SyncControls();
            });
            _ui.TestBreakWaveButton?.onClick.AddListener(() =>
            {
                ResolveService();
                _service?.EmitTestPulse(QuietPulsePatternKind.PomodoroBreakWave);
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
            if (_ctx.CompanionContext.TryGetService<QuietPulseService>(out QuietPulseService svc))
            {
                _service = svc;
                if (!_subscribed)
                {
                    _service.OnStateChanged += HandleServiceStateChanged;
                    _subscribed = true;
                }
            }
        }

        private void HandleServiceStateChanged() => SyncControls();

        public void Tick()
        {
            if (_ui == null || _service == null || !_expanded) return;
            string feed = _service.BuildIndicatorSummaryLine();
            if (_ui.IndicatorFeedText != null && !string.Equals(_ui.IndicatorFeedText.text, feed, StringComparison.Ordinal))
            {
                _ui.IndicatorFeedText.text = feed;
            }
            QuietPulsePreferences prefs = _service.GetPreferencesSnapshot();
            if (_ui.StatusText != null && prefs.enabled)
            {
                string status = string.Format(
                    CultureInfo.InvariantCulture,
                    "ARMED • {0} • Outbound Queue {1}/{2}",
                    prefs.desktopWebcamMicroGesturesEnabled ? "30-Finger + LAN" : "LAN Pocket Link",
                    _service.PendingOutboundPulseCount,
                    QuietPulseProtocol.MaxPendingOutboundPulses);
                if (!string.Equals(_ui.StatusText.text, status, StringComparison.Ordinal))
                {
                    _ui.StatusText.text = status;
                }
            }
        }

        public void SyncControls()
        {
            if (_ui == null) return;
            ResolveService();
            if (_service == null) return;

            QuietPulsePreferences prefs = _service.GetPreferencesSnapshot();
            _suppress = true;
            try
            {
                if (_ui.MasterToggle != null) _ui.MasterToggle.SetIsOnWithoutNotify(prefs.enabled);
                if (_ui.WebcamMicroGestureToggle != null) _ui.WebcamMicroGestureToggle.SetIsOnWithoutNotify(prefs.desktopWebcamMicroGesturesEnabled);
                if (_ui.PomodoroHapticToggle != null) _ui.PomodoroHapticToggle.SetIsOnWithoutNotify(prefs.pomodoroHapticSyncEnabled);
                if (_ui.AsmrBreathHapticToggle != null) _ui.AsmrBreathHapticToggle.SetIsOnWithoutNotify(prefs.asmrBreathHapticEnabled);
                if (_ui.AirPinchBindingLabel != null) _ui.AirPinchBindingLabel.text = $"Pinch: {FormatAction(prefs.AirPinchActionEnum)}";
                if (_ui.DoublePinchBindingLabel != null) _ui.DoublePinchBindingLabel.text = $"2xPinch: {FormatAction(prefs.DoublePinchActionEnum)}";
                if (_ui.PeaceSignBindingLabel != null) _ui.PeaceSignBindingLabel.text = $"Peace Sign: {FormatAction(prefs.PeaceSignActionEnum)}";

                if (_ui.StatusText != null)
                {
                    if (!prefs.enabled)
                    {
                        _ui.StatusText.text = "Quiet Pocket Link OFF (Opt-In • RAM-only)";
                        _ui.StatusText.color = DesktopUiTheme.TextPrimary;
                    }
                    else
                    {
                        _ui.StatusText.text = string.Format(
                            CultureInfo.InvariantCulture,
                            "ARMED • {0} • Outbound Queue {1}/{2}",
                            prefs.desktopWebcamMicroGesturesEnabled ? "30-Finger + LAN" : "LAN Pocket Link",
                            _service.PendingOutboundPulseCount,
                            QuietPulseProtocol.MaxPendingOutboundPulses);
                        _ui.StatusText.color = DesktopUiTheme.AccentEmerald;
                    }
                }
                if (_ui.IndicatorFeedText != null) _ui.IndicatorFeedText.text = _service.BuildIndicatorSummaryLine();
                if (_ui.BodyRoot != null) _ui.BodyRoot.SetActive(_expanded);
                if (_ui.ToggleBodyLabel != null) _ui.ToggleBodyLabel.text = _expanded ? "Hide" : "Expand";
            }
            finally
            {
                _suppress = false;
            }
        }

        private static string FormatAction(QuietPulseActionKind action) => action switch
        {
            QuietPulseActionKind.TogglePomodoro => "TogglePomodoro",
            QuietPulseActionKind.SilentCheckIn => "SilentCheckIn",
            QuietPulseActionKind.SaveQuietBookmark => "SaveBookmark",
            QuietPulseActionKind.ToggleVoiceMute => "ToggleMute",
            QuietPulseActionKind.SendWarmPulse => "WarmPulse",
            _ => "None"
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

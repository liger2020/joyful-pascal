using System;
using System.Globalization;
using System.Threading;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section owned by <see cref="EnvironmentAndDeskSlotsController"/> binding
    /// Feature #14 (C2) Deep-Work Flow Guardian controls. Resolves <see cref="DeepWorkFlowGuardianService"/>
    /// via <c>CompanionContext.TryGetService</c> so <see cref="DesktopUiControllerContext"/> gains zero lines.
    /// </summary>
    internal sealed class EnvironmentFlowGuardianSection : IUiSectionController
    {
        private sealed class PendingUiUpdate
        {
            public readonly FlowGuardianPreferences Prefs;
            public readonly FlowGuardianEvaluation Eval;
            public readonly bool IsArmed;
            public readonly string Summary;

            public PendingUiUpdate(
                FlowGuardianPreferences prefs,
                FlowGuardianEvaluation eval,
                bool isArmed,
                string summary)
            {
                Prefs = prefs;
                Eval = eval;
                IsArmed = isArmed;
                Summary = summary;
            }
        }

        private readonly DesktopUiControllerContext _ctx;
        private readonly Action _onSyncParentButtons;
        private PendingUiUpdate _pending;
        private bool _subscribed;
        private bool _disposed;

        public EnvironmentFlowGuardianSection(DesktopUiControllerContext ctx, Action onSyncParentButtons)
        {
            _ctx = ctx;
            _onSyncParentButtons = onSyncParentButtons;
        }

        private DeepWorkFlowGuardianService ResolveService()
        {
            DeepWorkFlowGuardianService svc = null;
            _ctx?.CompanionContext?.TryGetService(out svc);
            return svc;
        }

        public void Bind(DesktopUiView view)
        {
            FlowGuardianUiView ui = view?.VisualLabView?.FlowGuardianView;
            if (ui == null) return;

            if (_ctx?.EventBus != null && !_subscribed)
            {
                _ctx.EventBus.Subscribe<FlowGuardianStateChangedEvent>(HandleStateChanged);
                _subscribed = true;
            }

            ui.ArmSessionToggle?.onValueChanged.AddListener(armed =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetArmed(armed);
                SyncControls();
                _onSyncParentButtons?.Invoke();
            });

            ui.ShieldFlowButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                ResolveService()?.SetManualShieldOverride(FlowManualOverride.ForceShield);
                SyncControls();
                _onSyncParentButtons?.Invoke();
            });

            ui.SipTeaButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                ResolveService()?.SetManualShieldOverride(FlowManualOverride.ForceCalmRecovery);
                SyncControls();
                _onSyncParentButtons?.Invoke();
            });

            ui.ReleaseShieldButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                DeepWorkFlowGuardianService svc = ResolveService();
                if (svc == null) return;
                svc.SetManualShieldOverride(FlowManualOverride.None);
                svc.SetArmed(false);
                SyncControls();
                _onSyncParentButtons?.Invoke();
            });

            ui.SoftenSoundscapeToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetAutoSoftenSoundscape(enabled);
                SyncControls();
            });

            ui.AutoSipTeaToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetAutoSipTeaOnRecovery(enabled);
                SyncControls();
            });

            ui.GitBuildConsentToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetUseGitBuildLogsConsent(enabled);
                SyncControls();
            });

            ui.CalendarConsentToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetUseCalendarConsent(enabled);
                SyncControls();
            });

            ui.AllowlistAddButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                string raw = ui.AllowlistInput != null ? ui.AllowlistInput.text : string.Empty;
                if (ResolveService()?.AddAllowlistedProcess(raw) == true && ui.AllowlistInput != null)
                {
                    ui.AllowlistInput.SetTextWithoutNotify(string.Empty);
                }
                SyncControls();
            });

            ui.AllowlistRemoveButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                string raw = ui.AllowlistInput != null ? ui.AllowlistInput.text : string.Empty;
                if (ResolveService()?.RemoveAllowlistedProcess(raw) == true && ui.AllowlistInput != null)
                {
                    ui.AllowlistInput.SetTextWithoutNotify(string.Empty);
                }
                SyncControls();
            });

            ui.AmbientHearthToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ApplyAmbientHearthFromUi(ui, enabled);
            });

            ui.AmbientHearthApplyButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                bool enabled = ui.AmbientHearthToggle != null && ui.AmbientHearthToggle.isOn;
                ApplyAmbientHearthFromUi(ui, enabled);
            });

            SyncControls();
        }

        private void ApplyAmbientHearthFromUi(FlowGuardianUiView ui, bool enabled)
        {
            DeepWorkFlowGuardianService svc = ResolveService();
            if (svc == null) return;
            string host = ui.AmbientHearthHostInput != null ? ui.AmbientHearthHostInput.text : string.Empty;
            FlowGuardianPreferences snap = svc.GetPreferencesSnapshot();
            bool ok = svc.ConfigureAmbientHearth(enabled, host, snap.ambientHearthPort, snap.ambientHearthPinnedCertSha256);
            SyncControls();
            if (!ok && ui.AmbientHearthStatusText != null)
            {
                ui.AmbientHearthStatusText.text = "Blocked: enter a literal private LAN IP (e.g. 192.168.1.50).";
                ui.AmbientHearthStatusText.color = DesktopUiTheme.AccentDanger;
            }
        }

        public void Tick()
        {
            PendingUiUpdate pending = Interlocked.Exchange(ref _pending, null);
            if (pending != null)
            {
                SyncControls(pending.Prefs, pending.Eval, pending.IsArmed, pending.Summary);
            }
        }

        public void SyncControls(
            FlowGuardianPreferences prefsOverride = null,
            FlowGuardianEvaluation evalOverride = null,
            bool? isArmedOverride = null,
            string summaryOverride = null)
        {
            if (_disposed) return;
            FlowGuardianUiView ui = _ctx?.View?.VisualLabView?.FlowGuardianView;
            if (ui == null) return;

            DeepWorkFlowGuardianService svc = ResolveService();
            FlowGuardianPreferences prefs = prefsOverride ?? svc?.GetPreferencesSnapshot() ?? new FlowGuardianPreferences();
            FlowGuardianEvaluation eval = evalOverride ?? svc?.GetLastEvaluation() ?? new FlowGuardianEvaluation();
            bool armed = isArmedOverride ?? (svc != null && svc.IsArmed);
            string summary = !string.IsNullOrWhiteSpace(summaryOverride)
                ? summaryOverride
                : (svc?.GetStatusSummary() ?? "Disarmed (Arm Per Session)");

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                if (ui.ArmSessionToggle != null) ui.ArmSessionToggle.SetIsOnWithoutNotify(armed);
                if (ui.SoftenSoundscapeToggle != null) ui.SoftenSoundscapeToggle.SetIsOnWithoutNotify(prefs.autoSoftenSoundscape);
                if (ui.AutoSipTeaToggle != null) ui.AutoSipTeaToggle.SetIsOnWithoutNotify(prefs.autoSipTeaOnRecovery);
                if (ui.GitBuildConsentToggle != null) ui.GitBuildConsentToggle.SetIsOnWithoutNotify(prefs.useGitBuildLogsConsent);
                if (ui.CalendarConsentToggle != null) ui.CalendarConsentToggle.SetIsOnWithoutNotify(prefs.useCalendarConsent);
                if (ui.AmbientHearthToggle != null) ui.AmbientHearthToggle.SetIsOnWithoutNotify(prefs.ambientHearthEnabled);
                if (ui.AmbientHearthHostInput != null &&
                    !ui.AmbientHearthHostInput.isFocused &&
                    !string.Equals(ui.AmbientHearthHostInput.text, prefs.ambientHearthHost ?? string.Empty, StringComparison.Ordinal))
                {
                    ui.AmbientHearthHostInput.SetTextWithoutNotify(prefs.ambientHearthHost ?? string.Empty);
                }

                if (ui.StatusText != null)
                {
                    ui.StatusText.text = summary;
                    ui.StatusText.color = !armed
                        ? DesktopUiTheme.TextMuted
                        : (eval.State == FlowGuardianState.CalmRecovery
                            ? DesktopUiTheme.AccentAmber
                            : DesktopUiTheme.AccentEmerald);
                }

                if (ui.ReasonText != null)
                {
                    ui.ReasonText.text = !string.IsNullOrWhiteSpace(eval.ReasonSummary)
                        ? eval.ReasonSummary
                        : "Flow Guardian disarmed.";
                }

                if (ui.FactorsText != null)
                {
                    ui.FactorsText.text = string.Format(
                        CultureInfo.InvariantCulture,
                        "Load: Churn {0:0}% • Build {1:0}% • Cal {2:0}% • F4 {3:0}% | Strip {4:0}% • {5}K",
                        eval.ChurnFactor01 * 100f,
                        eval.BuildFactor01 * 100f,
                        eval.CalendarFactor01 * 100f,
                        eval.FatigueFactor01 * 100f,
                        eval.DrumStrip01 * 100f,
                        eval.AmbientHearthKelvin);
                }

                if (ui.AllowlistSummaryText != null)
                {
                    string list = (prefs.allowedProcesses != null && prefs.allowedProcesses.Count > 0)
                        ? string.Join(", ", prefs.allowedProcesses)
                        : "(empty — fail-closed)";
                    ui.AllowlistSummaryText.text = $"Fail-Closed Allowlist ({prefs.allowedProcesses?.Count ?? 0}): {list}";
                }

                if (ui.AmbientHearthStatusText != null)
                {
                    string hearthMsg = svc != null ? svc.LastAmbientHearthStatus : "Ambient Hearth Off";
                    ui.AmbientHearthStatusText.text = $"{hearthMsg} • On-screen warmth active when shielded.";
                    ui.AmbientHearthStatusText.color = DesktopUiTheme.TextMuted;
                }
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }

        private void HandleStateChanged(FlowGuardianStateChangedEvent evt)
        {
            if (_disposed) return;
            Interlocked.Exchange(ref _pending, new PendingUiUpdate(evt.Preferences, evt.Evaluation, evt.IsArmed, evt.StatusSummary));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<FlowGuardianStateChangedEvent>(HandleStateChanged);
                _subscribed = false;
            }
        }
    }
}

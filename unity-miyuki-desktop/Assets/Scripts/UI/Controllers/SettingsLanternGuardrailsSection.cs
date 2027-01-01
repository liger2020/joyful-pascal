using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section owned by <see cref="SettingsDrawerController"/> managing the F5
    /// Lantern Guardrails Wellbeing &amp; Agency Dashboard inside the Settings AI &amp; Memory tab.
    /// Zero Win32 P/Invoke; keeps SettingsDrawerController and DesktopCompanionUi safely under 650 lines.
    /// </summary>
    internal sealed class SettingsLanternGuardrailsSection : IUiSectionController
    {
        private static readonly (int Start, int End)[] QuietWindowPresets =
        {
            (1, 5),
            (0, 6),
            (23, 5),
            (2, 6),
            (0, 0)
        };

        private sealed class PendingUiUpdate
        {
            public readonly LanternGuardrailsState State;
            public readonly LanternTurnEvaluation Evaluation;
            public readonly string Summary;

            public PendingUiUpdate(LanternGuardrailsState state, LanternTurnEvaluation evaluation, string summary)
            {
                State = state;
                Evaluation = evaluation;
                Summary = summary;
            }
        }

        private readonly DesktopUiControllerContext _ctx;
        private readonly Action _onStateChanged;
        private PendingUiUpdate _pending;
        private bool _subscribed;
        private bool _disposed;

        public SettingsLanternGuardrailsSection(DesktopUiControllerContext ctx, Action onStateChanged)
        {
            _ctx = ctx;
            _onStateChanged = onStateChanged;
        }

        public void Bind(DesktopUiView view)
        {
            LanternGuardrailsUiView ui = view?.U14InfraView?.LanternView;
            if (ui == null) return;

            if (_ctx?.EventBus != null && !_subscribed)
            {
                _ctx.EventBus.Subscribe<LanternGuardrailsStateChangedEvent>(HandleStateChanged);
                _subscribed = true;
            }

            ui.EnabledToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents || _ctx.LanternGuardrailsService == null) return;
                _ctx.LanternGuardrailsService.SetEnabled(enabled);
                SyncControls();
                _onStateChanged?.Invoke();
                _ctx.SetSettingsFeedback(
                    enabled ? "F5 Lantern Guardrails active (local & transparent)." : "F5 Lantern Guardrails paused (crisis care remains active).",
                    isError: false);
            });

            foreach (KeyValuePair<LanternPosture, Button> kvp in ui.PostureButtons)
            {
                LanternPosture chosen = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.SuppressUiEvents || _ctx.LanternGuardrailsService == null) return;
                    _ctx.LanternGuardrailsService.SetPosture(chosen);
                    SyncControls();
                    _ctx.SetSettingsFeedback($"Lantern posture set to {chosen}.", isError: false);
                });
            }

            ui.AntiManipulationToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents || _ctx.LanternGuardrailsService == null) return;
                _ctx.LanternGuardrailsService.SetAntiManipulationAudit(enabled);
                SyncControls();
            });

            ui.HumanCompassToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents || _ctx.LanternGuardrailsService == null) return;
                _ctx.LanternGuardrailsService.SetHumanConnectionCompass(enabled);
                SyncControls();
            });

            ui.LocalReflectionToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents || _ctx.LanternGuardrailsService == null) return;
                _ctx.LanternGuardrailsService.SetLocalReflectionPass(enabled);
                SyncControls();
                _ctx.SetSettingsFeedback(
                    enabled ? "Optional <=150-token Slot-2 reflection pass enabled (0 MB extra VRAM)." : "Deterministic local guardrails only.",
                    isError: false);
            });

            ui.SnoozeButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown || _ctx.LanternGuardrailsService == null) return;
                LanternGuardrailsState st = _ctx.LanternGuardrailsService.GetStateSnapshot();
                long nowMs = _ctx.CompanionContext?.Clock != null
                    ? _ctx.CompanionContext.Clock.UtcNowMs
                    : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                bool isSnoozed = st.preferences != null && st.preferences.snoozeUntilUtcMs > nowMs;
                _ctx.LanternGuardrailsService.SnoozeNudges(isSnoozed ? 0 : 60);
                SyncControls();
                _ctx.SetSettingsFeedback(
                    isSnoozed ? "Lantern nudges resumed." : "Lantern nudges snoozed for 60 minutes.",
                    isError: false);
            });

            ui.QuietWindowCycleButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown || _ctx.LanternGuardrailsService == null) return;
                LanternGuardrailsState st = _ctx.LanternGuardrailsService.GetStateSnapshot();
                int s = st.preferences != null ? st.preferences.quietHoursStartHour : 1;
                int e = st.preferences != null ? st.preferences.quietHoursEndHour : 5;
                int nextIdx = 0;
                for (int i = 0; i < QuietWindowPresets.Length; i++)
                {
                    if (QuietWindowPresets[i].Start == s && QuietWindowPresets[i].End == e)
                    {
                        nextIdx = (i + 1) % QuietWindowPresets.Length;
                        break;
                    }
                }
                (int ns, int ne) = QuietWindowPresets[nextIdx];
                _ctx.LanternGuardrailsService.SetQuietHours(ns, ne);
                SyncControls();
            });

            ui.MarathonMinusButton?.onClick.AddListener(() => AdjustMarathon(-15));
            ui.MarathonPlusButton?.onClick.AddListener(() => AdjustMarathon(15));

            ui.TookBreakButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown || _ctx.LanternGuardrailsService == null) return;
                _ctx.LanternGuardrailsService.RecordBreakTaken();
                SyncControls();
                _ctx.SetSettingsFeedback("Recorded healthy screen break & reset session timer.", isError: false);
            });

            ui.ReachedOutButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown || _ctx.LanternGuardrailsService == null) return;
                _ctx.LanternGuardrailsService.RecordReachedOutToHuman();
                SyncControls();
                _ctx.SetSettingsFeedback("Logged real-world connection check-in.", isError: false);
            });

            ui.ClearAuditButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown || _ctx.LanternGuardrailsService == null) return;
                _ctx.LanternGuardrailsService.ClearAuditLog();
                SyncControls();
                _ctx.SetSettingsFeedback("Cleared local PII-free guardrail audit log.", isError: false);
            });
        }

        public void Tick()
        {
            PendingUiUpdate pending = Interlocked.Exchange(ref _pending, null);
            if (pending != null)
            {
                SyncControls(pending.State, pending.Evaluation, pending.Summary);
            }
        }

        public void SyncControls(
            LanternGuardrailsState stateOverride = null,
            LanternTurnEvaluation evalOverride = null,
            string summaryOverride = null)
        {
            if (_disposed) return;
            LanternGuardrailsUiView ui = _ctx?.View?.U14InfraView?.LanternView;
            if (ui == null) return;

            LanternGuardrailsState st = stateOverride ?? _ctx.LanternGuardrailsService?.GetStateSnapshot() ?? new LanternGuardrailsState();
            LanternGuardrailsPreferences prefs = st.preferences ?? new LanternGuardrailsPreferences();
            LanternTurnEvaluation eval = evalOverride ?? _ctx.LanternGuardrailsService?.GetLastEvaluation();
            string statusSummary = !string.IsNullOrWhiteSpace(summaryOverride)
                ? summaryOverride
                : (_ctx.LanternGuardrailsService?.GetStatusSummary() ?? "Active (Balanced)");

            long nowMs = _ctx.CompanionContext?.Clock != null
                ? _ctx.CompanionContext.Clock.UtcNowMs
                : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            bool isSnoozed = prefs.snoozeUntilUtcMs > nowMs;
            LanternPosture activePosture = LanternGuardrailsSolver.ParsePosture(prefs.posture);

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                if (ui.EnabledToggle != null) ui.EnabledToggle.SetIsOnWithoutNotify(prefs.enabled);
                if (ui.AntiManipulationToggle != null) ui.AntiManipulationToggle.SetIsOnWithoutNotify(prefs.antiManipulationAuditEnabled);
                if (ui.HumanCompassToggle != null) ui.HumanCompassToggle.SetIsOnWithoutNotify(prefs.humanConnectionCompassEnabled);
                if (ui.LocalReflectionToggle != null) ui.LocalReflectionToggle.SetIsOnWithoutNotify(prefs.localReflectionPassEnabled);

                foreach (KeyValuePair<LanternPosture, Button> kvp in ui.PostureButtons)
                {
                    if (kvp.Value?.targetGraphic is Image img)
                    {
                        img.color = kvp.Key == activePosture ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                    }
                }

                if (ui.SnoozeButtonLabel != null)
                {
                    ui.SnoozeButtonLabel.text = isSnoozed ? "Resume" : "Snooze 1h";
                }

                if (ui.StatusText != null)
                {
                    ui.StatusText.text = statusSummary;
                    ui.StatusText.color = !prefs.enabled || isSnoozed ? DesktopUiTheme.AccentAmber : DesktopUiTheme.TextPrimary;
                }

                if (ui.CompassInsightText != null)
                {
                    string insight = eval != null && !string.IsNullOrWhiteSpace(eval.CompassPromptSuggestion)
                        ? eval.CompassPromptSuggestion
                        : (eval != null && !string.IsNullOrWhiteSpace(eval.ReasonSummary)
                            ? eval.ReasonSummary
                            : "Healthy balanced cadence — locally owned, zero cloud telemetry.");
                    ui.CompassInsightText.text = insight;
                }

                if (ui.QuietHoursText != null)
                {
                    ui.QuietHoursText.text = prefs.quietHoursStartHour == prefs.quietHoursEndHour
                        ? "Quiet Hours: Off"
                        : $"Quiet Hours: {prefs.quietHoursStartHour:00}:00–{prefs.quietHoursEndHour:00}:00";
                }

                if (ui.MarathonThresholdText != null)
                {
                    ui.MarathonThresholdText.text = $"Rest Check-in: {prefs.marathonMinutesThreshold} min";
                }

                if (ui.AuditLogSummaryText != null)
                {
                    ui.AuditLogSummaryText.text = FormatAuditSummary(st.auditLog);
                }
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }

        private void AdjustMarathon(int deltaMinutes)
        {
            if (_ctx.IsShutdown || _ctx.LanternGuardrailsService == null) return;
            LanternGuardrailsState st = _ctx.LanternGuardrailsService.GetStateSnapshot();
            int cur = st.preferences != null ? st.preferences.marathonMinutesThreshold : 90;
            _ctx.LanternGuardrailsService.SetMarathonMinutes(cur + deltaMinutes);
            SyncControls();
        }

        private static string FormatAuditSummary(List<LanternAuditEntry> entries)
        {
            if (entries == null || entries.Count == 0)
            {
                return "PII-Free Local Audit Log: No guardrail interventions recorded.";
            }

            var sb = new StringBuilder();
            int shown = 0;
            for (int i = 0; i < entries.Count && shown < 4; i++)
            {
                LanternAuditEntry e = entries[i];
                if (e == null || e.deleted) continue;
                if (shown > 0) sb.Append('\n');
                sb.Append("• ").Append(e.signalKind).Append(" -> ").Append(e.actionTaken)
                  .Append(" [").Append(e.userOutcome).Append(']');
                shown++;
            }

            return shown == 0
                ? "PII-Free Local Audit Log: Cleared (all entries tombstoned)."
                : "PII-Free Local Audit Log:\n" + sb;
        }

        private void HandleStateChanged(LanternGuardrailsStateChangedEvent evt)
        {
            if (_disposed) return;
            Interlocked.Exchange(ref _pending, new PendingUiUpdate(evt.State, evt.LastEvaluation, evt.StatusSummary));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<LanternGuardrailsStateChangedEvent>(HandleStateChanged);
                _subscribed = false;
            }
        }
    }
}

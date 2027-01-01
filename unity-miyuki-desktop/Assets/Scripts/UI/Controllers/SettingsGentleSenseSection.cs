using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section owned by <see cref="SettingsDrawerController"/> managing the F4
    /// Gentle Sense Fatigue Guardian card (per-signal kill switches, neurodivergent-friendly profile,
    /// RAM purge, and expandable glass-box "Why did you notice?" inspector).
    /// Resolves <see cref="GentleSenseFatigueService"/> from <c>CompanionContext</c> so
    /// <see cref="DesktopUiControllerContext"/> gains zero lines.
    /// </summary>
    internal sealed class SettingsGentleSenseSection : IUiSectionController
    {
        private sealed class PendingUiUpdate
        {
            public readonly GentleSensePreferences Prefs;
            public readonly GentleSenseEvaluation Eval;
            public readonly string Summary;

            public PendingUiUpdate(GentleSensePreferences prefs, GentleSenseEvaluation eval, string summary)
            {
                Prefs = prefs;
                Eval = eval;
                Summary = summary;
            }
        }

        private readonly DesktopUiControllerContext _ctx;
        private readonly Action _onSettingsChanged;
        private PendingUiUpdate _pending;
        private bool _inspectorExpanded;
        private bool _subscribed;
        private bool _disposed;

        public SettingsGentleSenseSection(DesktopUiControllerContext ctx, Action onSettingsChanged)
        {
            _ctx = ctx;
            _onSettingsChanged = onSettingsChanged;
        }

        private GentleSenseFatigueService ResolveService()
        {
            GentleSenseFatigueService svc = null;
            _ctx?.CompanionContext?.TryGetService(out svc);
            return svc;
        }

        public void Bind(DesktopUiView view)
        {
            GentleSenseUiView ui = view?.VisualLabView?.GentleSenseView;
            if (ui == null) return;

            if (_ctx?.EventBus != null && !_subscribed)
            {
                _ctx.EventBus.Subscribe<GentleSenseStateChangedEvent>(HandleStateChanged);
                _subscribed = true;
            }

            ui.MasterOptInToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                GentleSenseFatigueService svc = ResolveService();
                if (svc == null) return;
                svc.SetMasterOptIn(enabled);
                SyncControls();
                _onSettingsChanged?.Invoke();
                _ctx.SetSettingsFeedback(
                    enabled
                        ? "F4 Gentle Sense opted in (RAM-only local DSP; zero audio/keystrokes saved)."
                        : "F4 Gentle Sense disabled & transient RAM buffers purged.",
                    isError: false);
            });

            ui.VocalProsodyToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetVocalProsodyEnabled(enabled);
                SyncControls();
            });

            ui.CadenceTimestampsToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetCadenceTimestampsEnabled(enabled);
                SyncControls();
            });

            ui.FeedMoodWeatherToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetFeedMoodWeatherEnabled(enabled);
                SyncControls();
            });

            ui.GentleNudgesToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetGentleBreakNudgesEnabled(enabled);
                SyncControls();
            });

            foreach (KeyValuePair<GentleSenseSensitivityProfile, Button> kvp in ui.ProfileButtons)
            {
                GentleSenseSensitivityProfile chosen = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.SuppressUiEvents) return;
                    ResolveService()?.SetSensitivityProfile(chosen);
                    SyncControls();
                    _ctx.SetSettingsFeedback($"Gentle Sense sensitivity set to {chosen}.", isError: false);
                });
            }

            ui.PurgeRamButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                ResolveService()?.PurgeRamBuffers();
                SyncControls();
                _ctx.SetSettingsFeedback("Purged all Gentle Sense transient RAM buffers.", isError: false);
            });

            ui.CalibrateButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                GentleSenseFatigueService svc = ResolveService();
                if (svc == null) return;
                bool ok = svc.CalibrateBaselineFromCurrentRam();
                SyncControls();
                _ctx.SetSettingsFeedback(
                    ok
                        ? "Calibrated personal scalar baseline from current RAM window."
                        : "Need opt-in ON and fresh (non-fatigued) voice/cadence samples in RAM before calibrating.",
                    isError: !ok);
            });

            ui.WhyToggleButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _inspectorExpanded = !_inspectorExpanded;
                SyncControls();
            });
        }

        public void Tick()
        {
            PendingUiUpdate pending = Interlocked.Exchange(ref _pending, null);
            if (pending != null)
            {
                SyncControls(pending.Prefs, pending.Eval, pending.Summary);
            }
        }

        public void SyncControls(
            GentleSensePreferences prefsOverride = null,
            GentleSenseEvaluation evalOverride = null,
            string summaryOverride = null)
        {
            if (_disposed) return;
            GentleSenseUiView ui = _ctx?.View?.VisualLabView?.GentleSenseView;
            if (ui == null) return;

            GentleSenseFatigueService svc = ResolveService();
            GentleSensePreferences prefs = prefsOverride ?? svc?.GetPreferencesSnapshot() ?? new GentleSensePreferences();
            GentleSenseEvaluation eval = evalOverride ?? svc?.GetLastEvaluation();
            string statusSummary = !string.IsNullOrWhiteSpace(summaryOverride)
                ? summaryOverride
                : (svc?.GetStatusSummary() ?? "Off (Opt-In Required)");
            GentleSenseSensitivityProfile activeProfile = GentleSenseSolver.ParseProfile(prefs.sensitivityProfile);

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                if (ui.MasterOptInToggle != null) ui.MasterOptInToggle.SetIsOnWithoutNotify(prefs.masterOptIn);
                if (ui.VocalProsodyToggle != null) ui.VocalProsodyToggle.SetIsOnWithoutNotify(prefs.vocalProsodyEnabled);
                if (ui.CadenceTimestampsToggle != null) ui.CadenceTimestampsToggle.SetIsOnWithoutNotify(prefs.cadenceTimestampsEnabled);
                if (ui.FeedMoodWeatherToggle != null) ui.FeedMoodWeatherToggle.SetIsOnWithoutNotify(prefs.feedMoodWeatherEnabled);
                if (ui.GentleNudgesToggle != null) ui.GentleNudgesToggle.SetIsOnWithoutNotify(prefs.gentleBreakNudgesEnabled);

                foreach (KeyValuePair<GentleSenseSensitivityProfile, Button> kvp in ui.ProfileButtons)
                {
                    if (kvp.Value?.targetGraphic is Image img)
                    {
                        img.color = kvp.Key == activeProfile ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                    }
                }

                if (ui.StatusText != null)
                {
                    ui.StatusText.text = statusSummary;
                    ui.StatusText.color = prefs.masterOptIn
                        ? (eval != null && eval.Tier == GentleSenseTier.RestRecommended
                            ? DesktopUiTheme.AccentAmber
                            : DesktopUiTheme.AccentEmerald)
                        : DesktopUiTheme.TextMuted;
                }

                if (ui.WhyToggleLabel != null)
                {
                    ui.WhyToggleLabel.text = _inspectorExpanded ? "Why did you notice? [-]" : "Why did you notice? [+]";
                }
                if (ui.WhyInspectorRoot != null)
                {
                    ui.WhyInspectorRoot.SetActive(_inspectorExpanded);
                }

                if (ui.WhySummaryText != null)
                {
                    ui.WhySummaryText.text = eval != null && !string.IsNullOrWhiteSpace(eval.GlassBoxSummary)
                        ? eval.GlassBoxSummary
                        : "Gentle Sense is OFF (opt-in required).";
                }

                if (ui.WhyFactorsText != null)
                {
                    float vf = eval != null ? eval.VocalFlatness01 * 100f : 0f;
                    float cf = eval != null ? eval.CadenceIrregularity01 * 100f : 0f;
                    float sf = eval != null ? eval.SessionDuration01 * 100f : 0f;
                    float nf = eval != null ? eval.LateNight01 * 100f : 0f;
                    int vc = svc != null ? svc.RamVocalSampleCount : (eval != null ? eval.VocalSampleCount : 0);
                    int cc = svc != null ? svc.RamCadenceTimestampCount : (eval != null ? eval.CadenceSampleCount : 0);
                    ui.WhyFactorsText.text = string.Format(
                        CultureInfo.InvariantCulture,
                        "Factors: Vocal {0:0}% • Cadence {1:0}% • Session {2:0}% • Night {3:0}% (RAM: {4}v / {5}c)",
                        vf,
                        cf,
                        sf,
                        nf,
                        vc,
                        cc);
                }
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }

        private void HandleStateChanged(GentleSenseStateChangedEvent evt)
        {
            if (_disposed) return;
            Interlocked.Exchange(ref _pending, new PendingUiUpdate(evt.Preferences, evt.Evaluation, evt.StatusSummary));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<GentleSenseStateChangedEvent>(HandleStateChanged);
                _subscribed = false;
            }
        }
    }
}

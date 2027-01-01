using System;
using System.Globalization;
using System.Threading;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section owned by <see cref="PlaylistSoundscapeController"/> binding
    /// Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary controls. Resolves
    /// <see cref="SleepSanctuaryService"/> via <c>CompanionContext.TryGetService</c> so
    /// <see cref="DesktopUiControllerContext"/> gains zero lines.
    /// </summary>
    internal sealed class PlaylistSleepSanctuarySection : IUiSectionController
    {
        private sealed class PendingUiUpdate
        {
            public readonly SleepSanctuaryPreferences Prefs;
            public readonly SleepSanctuaryEvaluation Eval;
            public readonly bool IsActive;

            public PendingUiUpdate(
                SleepSanctuaryPreferences prefs,
                SleepSanctuaryEvaluation eval,
                bool isActive)
            {
                Prefs = prefs;
                Eval = eval;
                IsActive = isActive;
            }
        }

        private readonly DesktopUiControllerContext _ctx;
        private PendingUiUpdate _pending;
        private bool _subscribed;
        private bool _disposed;

        public PlaylistSleepSanctuarySection(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
        }

        private SleepSanctuaryService ResolveService()
        {
            SleepSanctuaryService svc = null;
            _ctx?.CompanionContext?.TryGetService(out svc);
            return svc;
        }

        public void Bind(DesktopUiView view)
        {
            SleepSanctuaryUiView ui = view?.VisualLabView?.SleepSanctuaryView;
            if (ui == null) return;

            if (_ctx?.EventBus != null && !_subscribed)
            {
                _ctx.EventBus.Subscribe<SleepSanctuaryStateChangedEvent>(HandleStateChanged);
                _subscribed = true;
            }

            ui.ToggleBodyButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown || ui.BodyRoot == null) return;
                bool nextOpen = !ui.BodyRoot.activeSelf;
                ui.BodyRoot.SetActive(nextOpen);
                if (ui.ToggleBodyLabel != null) ui.ToggleBodyLabel.text = nextOpen ? "[-]" : "[+]";
                if (nextOpen)
                {
                    // Mutually exclusive accordion inside PlaylistModal (396x616) prevents vertical overflow
                    SingingV2UiView svsUi = _ctx.View?.VisualLabView?.SingingV2View;
                    if (svsUi?.BodyRoot != null && svsUi.BodyRoot.activeSelf)
                    {
                        svsUi.BodyRoot.SetActive(false);
                        if (svsUi.ToggleBodyLabel != null) svsUi.ToggleBodyLabel.text = "[+]";
                    }
                }
                if (_ctx.View?.PlaylistModalRect != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(_ctx.View.PlaylistModalRect);
                }
            });

            foreach (var kvp in ui.PresetButtons)
            {
                SleepBreathPreset capturedPreset = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.IsShutdown) return;
                    _ctx.ResetPointerIdle();
                    ResolveService()?.SetPreset(capturedPreset);
                    SyncControls();
                });
            }

            foreach (var kvp in ui.TimerButtons)
            {
                int capturedMin = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.IsShutdown) return;
                    _ctx.ResetPointerIdle();
                    ResolveService()?.SetTimerMinutes(capturedMin);
                    SyncControls();
                });
            }

            ui.StartStopButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                SleepSanctuaryService svc = ResolveService();
                if (svc == null) return;
                if (svc.IsActive)
                {
                    svc.StopSanctuary(restorePreviousActivity: true);
                }
                else
                {
                    svc.StartSanctuary();
                }
                SyncControls();
            });

            ui.FadeNowButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                ResolveService()?.TriggerFadeNow();
                SyncControls();
            });

            ui.TapPaceButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                ResolveService()?.RecordManualBreathTap();
                SyncControls();
            });

            ui.MicPaceToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetAllowMicPacedBreathing(enabled);
                SyncControls();
            });

            ui.LanHrvToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetAllowLanHrvScalar(enabled);
                SyncControls();
            });

            ui.NightDimToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                ResolveService()?.SetSoftenNightLamp(enabled);
                SyncControls();
            });

            ui.PurgeRamButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                ResolveService()?.PurgeRamBuffers();
                SyncControls();
            });
        }

        public void SetExpandedForVisualQa(bool expanded)
        {
            SleepSanctuaryUiView ui = _ctx?.View?.VisualLabView?.SleepSanctuaryView;
            if (ui == null || ui.BodyRoot == null) return;
            ui.BodyRoot.SetActive(expanded);
            if (ui.ToggleBodyLabel != null) ui.ToggleBodyLabel.text = expanded ? "[-]" : "[+]";
        }

        public void Tick()
        {
            PendingUiUpdate update = Interlocked.Exchange(ref _pending, null);
            if (update != null)
            {
                ApplyToUi(update.Prefs, update.Eval, update.IsActive);
            }
            else if (_ctx != null && _ctx.ActiveDrawer == ActiveDrawer.Playlist)
            {
                SleepSanctuaryService svc = ResolveService();
                if (svc != null && svc.IsActive)
                {
                    ApplyToUi(svc.Preferences, svc.LastEvaluation, true);
                }
            }
        }

        public void SyncControls()
        {
            SleepSanctuaryService svc = ResolveService();
            if (svc == null) return;
            ApplyToUi(svc.Preferences, svc.LastEvaluation, svc.IsActive);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<SleepSanctuaryStateChangedEvent>(HandleStateChanged);
            }
            _subscribed = false;
            Interlocked.Exchange(ref _pending, null);
        }

        private void HandleStateChanged(SleepSanctuaryStateChangedEvent evt)
        {
            if (_disposed || _ctx == null || _ctx.IsShutdown) return;
            Interlocked.Exchange(ref _pending, new PendingUiUpdate(evt.Preferences, evt.Evaluation, evt.IsActive));
        }

        private void ApplyToUi(SleepSanctuaryPreferences prefs, SleepSanctuaryEvaluation eval, bool isActive)
        {
            SleepSanctuaryUiView ui = _ctx?.View?.VisualLabView?.SleepSanctuaryView;
            if (ui == null || prefs == null) return;

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                if (ui.StatusText != null)
                {
                    ui.StatusText.text = string.IsNullOrWhiteSpace(eval.StatusSummary)
                        ? $"Ready · {SleepSanctuarySolver.FormatPresetLabel(prefs.preset)} ({prefs.timerMinutes}m)"
                        : eval.StatusSummary;
                }

                if (ui.BreathCueText != null)
                {
                    int fadePct = Mathf.RoundToInt(Mathf.Clamp01(isActive ? eval.AudioFadeGain01 : 1f) * 100f);
                    string bpmText = eval.TargetBreathRateHz > 0f
                        ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} BPM", eval.TargetBreathRateHz * 60f)
                        : string.Format(CultureInfo.InvariantCulture, "{0:0.0} BPM", SleepSanctuarySolver.ResolvePresetBaseHz(prefs.preset) * 60f);
                    ui.BreathCueText.text = $"Cue: {eval.BreathCueLabel}  |  {bpmText}  |  Fade: {fadePct}%";
                }

                if (ui.BreathProgressFill != null)
                {
                    ui.BreathProgressFill.fillAmount = isActive ? Mathf.Clamp01(eval.BreathCyclePhase01) : 0f;
                }

                if (ui.StartStopLabel != null)
                {
                    ui.StartStopLabel.text = isActive ? "Stop Sanctuary" : "Start Sanctuary";
                }
                if (ui.StartStopButton != null)
                {
                    CreativeStudioController.SetButtonHighlight(ui.StartStopButton, isActive, DesktopUiTheme.AccentRose, DesktopUiTheme.AccentCyan);
                }
                if (ui.FadeNowButton != null)
                {
                    ui.FadeNowButton.interactable = isActive && eval.Stage != SleepSanctuaryStage.SilentSleep;
                }

                foreach (var kvp in ui.PresetButtons)
                {
                    CreativeStudioController.SetButtonHighlight(kvp.Value, kvp.Key == prefs.preset, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
                }

                foreach (var kvp in ui.TimerButtons)
                {
                    CreativeStudioController.SetButtonHighlight(kvp.Value, kvp.Key == prefs.timerMinutes, DesktopUiTheme.AccentAmber, DesktopUiTheme.TextPrimary);
                }

                if (ui.MicPaceToggle != null) ui.MicPaceToggle.isOn = prefs.allowMicPacedBreathing;
                if (ui.LanHrvToggle != null) ui.LanHrvToggle.isOn = prefs.allowLanHrvScalar;
                if (ui.NightDimToggle != null) ui.NightDimToggle.isOn = prefs.softenNightLamp;
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }
    }
}

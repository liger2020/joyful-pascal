using System;
using System.Globalization;
using System.Threading;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section owned by <see cref="PlaylistSoundscapeController"/> binding
    /// Feature #9 (U9) Neural SVS 2.0, Sequential Squad Harmony, and Live Vocal Duet Coach controls.
    /// Keeps <see cref="DesktopCompanionUi"/> and <see cref="DesktopUiControllerContext"/> at +0 lines.
    /// </summary>
    internal sealed class PlaylistSingingV2Section : IUiSectionController
    {
        private sealed class PendingUiState
        {
            public readonly SingingV2Preferences Prefs;
            public readonly VocalDuetCoachFeedback Feedback;
            public readonly string EngineBadge;
            public readonly bool IsSynthesizing;

            public PendingUiState(
                SingingV2Preferences prefs,
                VocalDuetCoachFeedback feedback,
                string engineBadge,
                bool isSynthesizing)
            {
                Prefs = prefs;
                Feedback = feedback;
                EngineBadge = engineBadge;
                IsSynthesizing = isSynthesizing;
            }
        }

        private readonly DesktopUiControllerContext _ctx;
        private PendingUiState _pending;
        private bool _subscribed;
        private bool _disposed;

        public PlaylistSingingV2Section(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
        }

        private MiyukiSingingService ResolveService()
        {
            return _ctx?.SingingService;
        }

        public void Bind(DesktopUiView view)
        {
            SingingV2UiView ui = view?.VisualLabView?.SingingV2View;
            if (ui == null) return;

            if (_ctx?.EventBus != null && !_subscribed)
            {
                _ctx.EventBus.Subscribe<SingingV2StateChangedEvent>(HandleV2StateChanged);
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
                    SleepSanctuaryUiView sleepUi = _ctx.View?.VisualLabView?.SleepSanctuaryView;
                    if (sleepUi?.BodyRoot != null && sleepUi.BodyRoot.activeSelf)
                    {
                        sleepUi.BodyRoot.SetActive(false);
                        if (sleepUi.ToggleBodyLabel != null) sleepUi.ToggleBodyLabel.text = "[+]";
                    }
                }
                if (_ctx.View?.PlaylistModalRect != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(_ctx.View.PlaylistModalRect);
                }
            });

            foreach (var kvp in ui.VoiceCountButtons)
            {
                int voices = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.IsShutdown) return;
                    _ctx.ResetPointerIdle();
                    ResolveService()?.SetHarmonyVoices(voices);
                    SyncControls();
                });
            }

            foreach (var kvp in ui.IntervalButtons)
            {
                SingingHarmonyInterval interval = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.IsShutdown) return;
                    _ctx.ResetPointerIdle();
                    ResolveService()?.SetHarmonyInterval(interval);
                    SyncControls();
                });
            }

            foreach (var kvp in ui.TimbreButtons)
            {
                SingingTimbrePreset timbre = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.IsShutdown) return;
                    _ctx.ResetPointerIdle();
                    ResolveService()?.SetTimbrePreset(timbre);
                    SyncControls();
                });
            }

            ui.DuetCoachToggle?.onValueChanged.AddListener(enabled =>
            {
                if (_ctx.SuppressUiEvents) return;
                _ctx.ResetPointerIdle();
                ResolveService()?.SetDuetCoachOptIn(enabled);
                SyncControls();
            });

            foreach (var kvp in ui.DuetTargetButtons)
            {
                SingingHarmonyInterval targetInt = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.IsShutdown) return;
                    _ctx.ResetPointerIdle();
                    ResolveService()?.SetDuetHarmonyTarget(targetInt);
                    SyncControls();
                });
            }

            ui.ApplyLoopbackButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                MiyukiSingingService svc = ResolveService();
                if (svc == null || ui.LoopbackUrlInput == null) return;
                string raw = ui.LoopbackUrlInput.text ?? string.Empty;
                bool ok = svc.SetLoopbackEndpointUrl(raw);
                if (ui.LoopbackHintText != null)
                {
                    ui.LoopbackHintText.text = ok
                        ? (string.IsNullOrWhiteSpace(raw)
                            ? "Offline SVS 2.0 active (0 MB VRAM · authorized character voices)"
                            : "Loopback Slot-3 (0.55 GB) endpoint saved · cloning blocked")
                        : "Rejected: only plain http://127.0.0.1 or http://localhost loopback URLs allowed.";
                    ui.LoopbackHintText.color = ok ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentDanger;
                }
                SyncControls();
            });
        }

        public void SetExpandedForVisualQa(bool expanded)
        {
            SingingV2UiView ui = _ctx?.View?.VisualLabView?.SingingV2View;
            if (ui == null || ui.BodyRoot == null) return;
            ui.BodyRoot.SetActive(expanded);
            if (ui.ToggleBodyLabel != null) ui.ToggleBodyLabel.text = expanded ? "[-]" : "[+]";
        }

        public void Tick()
        {
            PendingUiState pending = Interlocked.Exchange(ref _pending, null);
            if (pending != null)
            {
                ApplyToUi(pending.Prefs, pending.Feedback, pending.EngineBadge, pending.IsSynthesizing);
            }
        }

        public void SyncControls()
        {
            MiyukiSingingService svc = ResolveService();
            if (svc == null) return;
            ApplyToUi(svc.V2Preferences, svc.LastDuetFeedback, svc.EngineBadge, svc.IsSynthesizing);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<SingingV2StateChangedEvent>(HandleV2StateChanged);
            }
            _subscribed = false;
            Interlocked.Exchange(ref _pending, null);
        }

        private void HandleV2StateChanged(SingingV2StateChangedEvent evt)
        {
            if (_disposed || _ctx == null || _ctx.IsShutdown) return;
            Interlocked.Exchange(
                ref _pending,
                new PendingUiState(evt.Preferences, evt.DuetFeedback, evt.EngineBadge, evt.IsSynthesizing));
        }

        private void ApplyToUi(
            SingingV2Preferences prefs,
            VocalDuetCoachFeedback feedback,
            string engineBadge,
            bool isSynthesizing)
        {
            SingingV2UiView ui = _ctx?.View?.VisualLabView?.SingingV2View;
            if (ui == null || prefs == null) return;

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                if (ui.EngineBadgeText != null)
                {
                    ui.EngineBadgeText.text = isSynthesizing
                        ? "SVS 2.0 · Synthesizing Harmony..."
                        : $"SVS 2.0 · {engineBadge}";
                    ui.EngineBadgeText.color = isSynthesizing ? DesktopUiTheme.AccentAmber : DesktopUiTheme.AccentCyan;
                }

                foreach (var kvp in ui.VoiceCountButtons)
                {
                    CreativeStudioController.SetButtonHighlight(
                        kvp.Value,
                        kvp.Key == prefs.harmonyVoices,
                        DesktopUiTheme.AccentCyan,
                        DesktopUiTheme.TextPrimary);
                }

                SingingHarmonyInterval curInterval = SingingV2Solver.ParseInterval(prefs.harmonyInterval);
                foreach (var kvp in ui.IntervalButtons)
                {
                    CreativeStudioController.SetButtonHighlight(
                        kvp.Value,
                        kvp.Key == curInterval,
                        DesktopUiTheme.AccentAmber,
                        DesktopUiTheme.TextMuted);
                }

                SingingTimbrePreset curTimbre = SingingV2Solver.ParseTimbre(prefs.timbrePreset);
                foreach (var kvp in ui.TimbreButtons)
                {
                    CreativeStudioController.SetButtonHighlight(
                        kvp.Value,
                        kvp.Key == curTimbre,
                        DesktopUiTheme.AccentRose,
                        DesktopUiTheme.TextPrimary);
                }

                if (ui.DuetCoachToggle != null)
                {
                    ui.DuetCoachToggle.isOn = prefs.duetCoachOptIn;
                }

                SingingHarmonyInterval duetTarget = SingingV2Solver.ParseInterval(prefs.duetHarmonyTarget);
                foreach (var kvp in ui.DuetTargetButtons)
                {
                    CreativeStudioController.SetButtonHighlight(
                        kvp.Value,
                        kvp.Key == duetTarget,
                        DesktopUiTheme.AccentEmerald,
                        DesktopUiTheme.TextMuted);
                }

                if (ui.DuetFeedbackText != null)
                {
                    if (!prefs.duetCoachOptIn)
                    {
                        ui.DuetFeedbackText.text = "Duet Coach OFF (opt-in · RAM-only pitch & harmony target)";
                        ui.DuetFeedbackText.color = DesktopUiTheme.TextMuted;
                    }
                    else if (feedback != null && feedback.SuppressedByAsmr)
                    {
                        ui.DuetFeedbackText.text = "Duet Coach paused during ASMR Rest";
                        ui.DuetFeedbackText.color = DesktopUiTheme.AccentAmber;
                    }
                    else if (feedback != null && feedback.HasVoicedSignal)
                    {
                        int pct = Mathf.RoundToInt(Mathf.Clamp01(feedback.Accuracy01) * 100f);
                        string cents = string.Format(CultureInfo.InvariantCulture, "{0:+0;-0;0}c", MathF.Round(feedback.OctaveFoldedCentsError));
                        ui.DuetFeedbackText.text = $"Pitch {feedback.DetectedNoteName} ({cents}, {pct}%) · Harmony -> {feedback.HarmonyTargetNoteName}";
                        ui.DuetFeedbackText.color = DesktopUiTheme.AccentEmerald;
                    }
                    else
                    {
                        string tgt = feedback != null && !string.IsNullOrEmpty(feedback.HarmonyTargetNoteName)
                            ? feedback.HarmonyTargetNoteName
                            : "E5";
                        ui.DuetFeedbackText.text = $"Listening in RAM · Aim for harmony {tgt} (zero audio saved)";
                        ui.DuetFeedbackText.color = DesktopUiTheme.AccentCyan;
                    }
                }

                if (ui.LoopbackUrlInput != null && !ui.LoopbackUrlInput.isFocused)
                {
                    ui.LoopbackUrlInput.SetTextWithoutNotify(prefs.loopbackSvsUrl ?? string.Empty);
                }
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }
    }
}

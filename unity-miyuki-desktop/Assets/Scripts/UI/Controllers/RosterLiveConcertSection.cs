using System;
using System.Globalization;
using System.Threading;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section owned by <see cref="RosterAndGroupController"/> binding
    /// Feature #15 (C3) Autonomous Live Concert Broadcast &amp; Room-Sync Stage controls.
    /// Resolves <see cref="LiveConcertDirectorService"/> via <c>CompanionContext.TryGetService</c>
    /// so <see cref="DesktopCompanionUi"/> and <see cref="DesktopUiControllerContext"/> gain zero lines.
    /// </summary>
    internal sealed class RosterLiveConcertSection : IUiSectionController
    {
        private sealed class PendingUiUpdate
        {
            public readonly ConcertRemoteAckSnapshot Snapshot;
            public readonly string Status;
            public PendingUiUpdate(ConcertRemoteAckSnapshot snapshot, string status)
            {
                Snapshot = snapshot;
                Status = status ?? string.Empty;
            }
        }

        private readonly DesktopUiControllerContext _ctx;
        private PendingUiUpdate _pendingUpdate;
        private float _lastLiveRefreshUnscaled;
        private bool _showingConcertTab;
        private bool _subscribed;
        private bool _disposed;

        public RosterLiveConcertSection(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
        }

        private LiveConcertDirectorService ResolveService()
        {
            LiveConcertDirectorService svc = null;
            _ctx?.CompanionContext?.TryGetService(out svc);
            return svc;
        }

        public void Bind(RosterGroupModalView modal)
        {
            if (modal == null) return;
            LiveConcertUiView ui = modal.LiveConcertView;
            if (ui == null) return;

            modal.TabSquadRoomButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                SelectTab(showConcert: false);
            });
            modal.TabLiveConcertButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                SelectTab(showConcert: true);
            });

            ui.StartStopButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                LiveConcertDirectorService svc = ResolveService();
                if (svc == null) return;
                if (svc.IsConcertActive || svc.Phase == LiveConcertPhase.Paused)
                {
                    svc.StopConcert("Stopped by user");
                }
                else
                {
                    svc.StartConcert(svc.ActiveSetlistIndex, skipCountdown: true);
                }
                SyncControls();
            });

            ui.PauseResumeButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                LiveConcertDirectorService svc = ResolveService();
                if (svc == null) return;
                if (svc.Phase == LiveConcertPhase.Paused) svc.ResumeConcert();
                else svc.PauseConcert();
                SyncControls();
            });

            ui.NextTrackButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                ResolveService()?.NextTrack();
                SyncControls();
            });

            ui.EncoreButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                ResolveService()?.TriggerEncore();
                SyncControls();
            });

            foreach (var kvp in ui.FormationButtons)
            {
                string form = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.IsShutdown) return;
                    _ctx.ResetPointerIdle();
                    ResolveService()?.SetLiveFormation(form);
                    SyncControls();
                });
            }

            foreach (var kvp in ui.SyncButtons)
            {
                string sync = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    if (_ctx.IsShutdown) return;
                    _ctx.ResetPointerIdle();
                    ResolveService()?.SetLiveSyncPattern(sync);
                    SyncControls();
                });
            }

            ui.CameraCutButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                ResolveService()?.TriggerCameraCut();
                SyncControls();
            });

            ui.HypePulseButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                ResolveService()?.TriggerHypePulse();
                SyncControls();
            });

            ui.VocalsToggleButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                LiveConcertDirectorService svc = ResolveService();
                if (svc == null) return;
                svc.SetVocalsEnabled(!svc.VocalsEnabled);
                SyncControls();
            });

            ui.DmxToggleButton?.onClick.AddListener(() =>
            {
                if (_ctx.IsShutdown) return;
                _ctx.ResetPointerIdle();
                LiveConcertDirectorService svc = ResolveService();
                if (svc == null) return;
                svc.SetDmxEnabled(!svc.DmxEnabled);
                SyncControls();
            });

            if (_ctx?.EventBus != null && !_subscribed)
            {
                _ctx.EventBus.Subscribe<LiveConcertStateChangedEvent>(HandleConcertStateChanged);
                _subscribed = true;
            }

            SelectTab(showConcert: false);
        }

        public void SelectTab(bool showConcert)
        {
            RosterGroupModalView modal = _ctx?.View?.RosterGroupView;
            if (modal == null) return;
            _showingConcertTab = showConcert;
            if (modal.SquadRoomTabBody != null) modal.SquadRoomTabBody.SetActive(!showConcert);
            if (modal.LiveConcertView?.TabBodyRoot != null) modal.LiveConcertView.TabBodyRoot.SetActive(showConcert);

            CreativeStudioController.SetButtonHighlight(modal.TabSquadRoomButton, !showConcert, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextMuted);
            CreativeStudioController.SetButtonHighlight(modal.TabLiveConcertButton, showConcert, DesktopUiTheme.AccentRose, DesktopUiTheme.TextMuted);

            if (showConcert) SyncControls();
            if (modal.Rect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(modal.Rect);
        }

        public void Tick()
        {
            PendingUiUpdate update = Interlocked.Exchange(ref _pendingUpdate, null);
            if (update != null)
            {
                _lastLiveRefreshUnscaled = Time.unscaledTime;
                ApplyToUi(update.Snapshot, update.Status);
            }
            else if (_showingConcertTab && _ctx != null && _ctx.ActiveDrawer == ActiveDrawer.RosterAndGroup)
            {
                if (Time.unscaledTime - _lastLiveRefreshUnscaled < 0.10f) return;
                LiveConcertDirectorService svc = ResolveService();
                if (svc != null && svc.IsConcertActive)
                {
                    _lastLiveRefreshUnscaled = Time.unscaledTime;
                    ApplyToUi(svc.BuildAckSnapshot(), svc.StatusMessage);
                }
            }
        }

        public void SyncControls()
        {
            LiveConcertDirectorService svc = ResolveService();
            if (svc == null) return;
            _lastLiveRefreshUnscaled = Time.unscaledTime;
            ApplyToUi(svc.BuildAckSnapshot(), svc.StatusMessage);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<LiveConcertStateChangedEvent>(HandleConcertStateChanged);
            }
            _subscribed = false;
            Interlocked.Exchange(ref _pendingUpdate, null);
        }

        private void HandleConcertStateChanged(LiveConcertStateChangedEvent evt)
        {
            if (_disposed || _ctx == null || _ctx.IsShutdown || evt.Snapshot == null) return;
            Interlocked.Exchange(ref _pendingUpdate, new PendingUiUpdate(evt.Snapshot, evt.StatusMessage));
        }

        private void ApplyToUi(ConcertRemoteAckSnapshot snap, string statusMsg)
        {
            LiveConcertUiView ui = _ctx?.View?.RosterGroupView?.LiveConcertView;
            if (ui == null || snap == null) return;

            bool isEncore = string.Equals(snap.phase, "Encore", StringComparison.OrdinalIgnoreCase);
            bool active = string.Equals(snap.phase, "Performing", StringComparison.OrdinalIgnoreCase) ||
                          isEncore ||
                          string.Equals(snap.phase, "Countdown", StringComparison.OrdinalIgnoreCase);
            bool paused = string.Equals(snap.phase, "Paused", StringComparison.OrdinalIgnoreCase);

            if (ui.PhaseAndTrackText != null)
            {
                ui.PhaseAndTrackText.text = isEncore
                    ? string.Format(CultureInfo.InvariantCulture, "ENCORE · {0} ({1:0} BPM)", snap.trackTitle, snap.bpm)
                    : string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} · {1}/3 {2} ({3:0} BPM)",
                        active ? "LIVE" : snap.phase.ToUpperInvariant(),
                        snap.setlistIndex + 1,
                        snap.trackTitle,
                        snap.bpm);
                ui.PhaseAndTrackText.color = active ? DesktopUiTheme.AccentRose : DesktopUiTheme.AccentCyan;
            }

            if (ui.VramCapBadgeText != null)
            {
                ui.VramCapBadgeText.text = $"{snap.activeDancerCount}D / {snap.vramTierLabel}";
            }

            if (ui.HypeFillImage != null)
            {
                ui.HypeFillImage.fillAmount = Mathf.Clamp01(snap.hypeMeter01);
            }

            if (ui.StartStopLabel != null) ui.StartStopLabel.text = (active || paused) ? "Stop Show" : "Start Show";
            CreativeStudioController.SetButtonHighlight(ui.StartStopButton, active || paused, DesktopUiTheme.AccentDanger, DesktopUiTheme.AccentEmerald);

            if (ui.PauseResumeLabel != null) ui.PauseResumeLabel.text = paused ? "Resume" : "Pause";
            if (ui.PauseResumeButton != null) ui.PauseResumeButton.interactable = active || paused;

            foreach (var kvp in ui.FormationButtons)
            {
                CreativeStudioController.SetButtonHighlight(
                    kvp.Value,
                    string.Equals(kvp.Key, snap.activeFormation, StringComparison.OrdinalIgnoreCase),
                    DesktopUiTheme.AccentRose,
                    DesktopUiTheme.TextPrimary);
            }
            foreach (var kvp in ui.SyncButtons)
            {
                CreativeStudioController.SetButtonHighlight(
                    kvp.Value,
                    string.Equals(kvp.Key, snap.activeSyncPattern, StringComparison.OrdinalIgnoreCase),
                    DesktopUiTheme.AccentCyan,
                    DesktopUiTheme.TextPrimary);
            }

            if (ui.VocalsToggleLabel != null) ui.VocalsToggleLabel.text = snap.vocalsEnabled ? "U9 Vocals: On" : "U9 Vocals: Off";
            CreativeStudioController.SetButtonHighlight(ui.VocalsToggleButton, snap.vocalsEnabled, DesktopUiTheme.AccentEmerald, DesktopUiTheme.TextMuted);

            if (ui.DmxToggleLabel != null) ui.DmxToggleLabel.text = snap.dmxEnabled ? "DMX <=10Hz: On" : "DMX <=10Hz: Off";
            CreativeStudioController.SetButtonHighlight(ui.DmxToggleButton, snap.dmxEnabled, DesktopUiTheme.AccentAmber, DesktopUiTheme.TextMuted);

            LiveConcertDirectorService svc = ResolveService();
            if (ui.BroadcastHealthText != null)
            {
                string spout = snap.spoutActive ? "Spout2 LIVE" : "Spout2 Ready";
                string stems = snap.stemsActive ? "4-Stem Split" : "4-Stem Mix";
                string dmx = svc != null ? svc.LastDmxStatus : (snap.dmxEnabled ? "DMX <=10Hz" : "DMX Off");
                ui.BroadcastHealthText.text = $"Broadcast: {spout} | {stems} | {dmx}";
            }
            if (ui.RemoteStatusText != null)
            {
                string rem = svc != null ? svc.LastRemoteSummary : "Remote Standby";
                ui.RemoteStatusText.text = $"Android Remote (U18 v3 <=5/s): {rem}";
            }
            if (_ctx?.View?.RosterGroupView?.FeedbackText != null && _showingConcertTab && !string.IsNullOrEmpty(statusMsg))
            {
                _ctx.View.RosterGroupView.FeedbackText.text = statusMsg;
            }
        }
    }
}

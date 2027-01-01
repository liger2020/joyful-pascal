using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section owned by <see cref="CreativeStudioController"/> managing the
    /// Roadmap #18 (C7) Live Webcam Choreography Coach &amp; Rhythm Showdown panel and floating HUD.
    /// Zero Win32 P/Invoke; keeps CreativeStudioController.cs safely under 650 lines.
    /// </summary>
    internal sealed class CreativeChoreographyCoachSection : IUiSectionController
    {
        private readonly DesktopUiControllerContext _ctx;
        private readonly StringBuilder _sb = new StringBuilder(256);
        private bool _showingCoachMode;
        private string _selectedRoutineId = MiyukiDanceController.CrystalIdolStepId;
        private bool _subscribed;
        private bool _disposed;

        public bool IsShowingCoachMode => _showingCoachMode;

        public CreativeChoreographyCoachSection(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
        }

        public void Bind(CreativeStudioModalView v)
        {
            ChoreographyCoachUiView cv = v?.CoachView;
            if (cv == null || _ctx == null) return;

            cv.ModeWebcamPracticeButton?.onClick.AddListener(() => SetCoachModeVisible(false));
            cv.ModeShowdownCoachButton?.onClick.AddListener(() => SetCoachModeVisible(true));
            cv.StartStopShowdownButton?.onClick.AddListener(() => OnToggleShowdownClickedAsync().SafeFireAndForget(nameof(OnToggleShowdownClickedAsync)));
            cv.ShowdownHudStopButton?.onClick.AddListener(OnStopShowdownClicked);
            cv.MirrorToggleButton?.onClick.AddListener(OnToggleMirrorClicked);
            cv.LatencyMinusButton?.onClick.AddListener(() => AdjustLatencyOffset(-25));
            cv.LatencyPlusButton?.onClick.AddListener(() => AdjustLatencyOffset(25));

            DesktopUiControllerContext.BindButtonDictionary(cv.RoutineButtons, routineId =>
            {
                _ctx.ResetPointerIdle();
                _selectedRoutineId = routineId;
                SyncControls(v);
            });

            if (_ctx.EventBus != null && !_subscribed)
            {
                _ctx.EventBus.Subscribe<ChoreographyCoachStateUpdatedEvent>(HandleCoachStateUpdated);
                _subscribed = true;
            }

            SetCoachModeVisible(false);
        }

        public void SetCoachModeVisible(bool showCoach)
        {
            _showingCoachMode = showCoach;
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            ChoreographyCoachUiView cv = v?.CoachView;
            if (cv == null) return;

            if (cv.WebcamPracticeSubBodyRoot != null) cv.WebcamPracticeSubBodyRoot.SetActive(!showCoach);
            if (cv.ShowdownCoachSubBodyRoot != null) cv.ShowdownCoachSubBodyRoot.SetActive(showCoach);

            CreativeStudioController.SetButtonHighlight(cv.ModeWebcamPracticeButton, !showCoach, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            CreativeStudioController.SetButtonHighlight(cv.ModeShowdownCoachButton, showCoach, DesktopUiTheme.AccentAmber, DesktopUiTheme.TextPrimary);
            SyncControls(v);
        }

        public void Tick(CreativeStudioModalView v)
        {
            if (_disposed || v?.CoachView == null || _ctx == null) return;
            ChoreographyCoachService coach = _ctx.ChoreographyCoachService;
            ChoreographyCoachUiView cv = v.CoachView;
            if (coach == null) return;

            ChoreographyCoachLiveStatus live = coach.GetLiveStatus();
            if (cv.ShowdownHudRoot != null && cv.ShowdownHudRoot.activeSelf != live.IsActive)
            {
                cv.ShowdownHudRoot.SetActive(live.IsActive);
                _ctx.View?.RefreshStudioTopLeftLayout();
                _ctx.UpdateDanceUiControls();
            }

            if (live.IsActive)
            {
                UpdateLiveHudAndPanel(cv, live);
            }
        }

        public void SyncControls(CreativeStudioModalView v)
        {
            if (_disposed || v?.CoachView == null || _ctx == null) return;
            ChoreographyCoachUiView cv = v.CoachView;
            ChoreographyCoachService coach = _ctx.ChoreographyCoachService;
            ChoreographyCoachLiveStatus live = coach != null ? coach.GetLiveStatus() : default;
            ChoreographyCoachStateDto persisted = coach != null ? coach.PersistedState : ChoreographyCoachStateDto.CreateDefault();

            if (live.IsActive && !string.IsNullOrWhiteSpace(live.RoutineId))
            {
                _selectedRoutineId = live.RoutineId;
            }

            if (cv.StartStopShowdownLabel != null)
            {
                cv.StartStopShowdownLabel.text = live.IsActive ? "Stop Showdown Coach" : "Start Showdown Coach";
            }
            CreativeStudioController.SetButtonHighlight(
                cv.StartStopShowdownButton,
                live.IsActive,
                DesktopUiTheme.AccentDanger,
                DesktopUiTheme.AccentEmerald);

            bool mirrorOn = coach == null || coach.MirrorModeEnabled;
            if (cv.MirrorToggleLabel != null) cv.MirrorToggleLabel.text = mirrorOn ? "Mirror: On" : "Mirror: Off";
            CreativeStudioController.SetButtonHighlight(cv.MirrorToggleButton, mirrorOn, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);

            foreach (KeyValuePair<string, Button> kvp in cv.RoutineButtons)
            {
                bool active = string.Equals(kvp.Key, _selectedRoutineId, StringComparison.OrdinalIgnoreCase);
                CreativeStudioController.SetButtonHighlight(kvp.Value, active, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            }

            int latencyMs = persisted != null ? persisted.latencyOffsetMs : 0;
            if (cv.LatencyValueText != null)
            {
                cv.LatencyValueText.text = $"{(latencyMs > 0 ? "+" : "")}{latencyMs} ms";
            }

            UpdateLiveHudAndPanel(cv, live);
            RebuildPersonalBestsSummary(cv, persisted);
        }

        private void UpdateLiveHudAndPanel(ChoreographyCoachUiView cv, ChoreographyCoachLiveStatus live)
        {
            int accPct = Mathf.RoundToInt(live.SessionAccuracy01 * 100f);
            string judgeLabel = live.LastJudgment == ChoreographyCoachJudgment.None
                ? (live.IsActive ? "DANCE!" : "READY")
                : live.LastJudgment.ToString().ToUpperInvariant();
            Color judgeColor = live.LastJudgment switch
            {
                ChoreographyCoachJudgment.Perfect => DesktopUiTheme.AccentEmerald,
                ChoreographyCoachJudgment.Great => DesktopUiTheme.AccentCyan,
                ChoreographyCoachJudgment.Good => DesktopUiTheme.AccentAmber,
                ChoreographyCoachJudgment.Miss => DesktopUiTheme.AccentDanger,
                _ => DesktopUiTheme.AccentAmber
            };

            if (cv.LiveJudgmentText != null)
            {
                cv.LiveJudgmentText.text = $"{judgeLabel} • {accPct}% Accuracy • Combo x{live.CurrentCombo}";
                cv.LiveJudgmentText.color = judgeColor;
            }
            if (cv.LiveScoreSummaryText != null)
            {
                cv.LiveScoreSummaryText.text =
                    $"Score: {live.TotalScore:N0} • P:{live.PerfectCount} G:{live.GreatCount} Ok:{live.GoodCount} M:{live.MissCount} • {Mathf.CeilToInt(live.RemainingSeconds)}s";
            }
            if (cv.LiveHintText != null)
            {
                cv.LiveHintText.text = string.IsNullOrWhiteSpace(live.CoachingHint)
                    ? "Match Miyuki's upper-body pose on each beat!"
                    : live.CoachingHint;
            }

            if (cv.ShowdownHudRoot != null && live.IsActive)
            {
                if (cv.ShowdownHudTitleText != null)
                {
                    cv.ShowdownHudTitleText.text = $"SHOWDOWN COACH • {live.RoutineDisplayName} ({Mathf.CeilToInt(live.RemainingSeconds)}s)";
                }
                if (cv.ShowdownHudJudgmentText != null)
                {
                    cv.ShowdownHudJudgmentText.text = $"{judgeLabel}! {accPct}% • Score {live.TotalScore:N0} • Combo x{live.CurrentCombo}";
                    cv.ShowdownHudJudgmentText.color = judgeColor;
                }
                if (cv.ShowdownHudHintText != null)
                {
                    cv.ShowdownHudHintText.text = live.CoachingHint;
                }
            }
        }

        private void RebuildPersonalBestsSummary(ChoreographyCoachUiView cv, ChoreographyCoachStateDto persisted)
        {
            if (cv.PersonalBestsText == null) return;
            if (persisted?.records == null || persisted.records.Count == 0)
            {
                cv.PersonalBestsText.text = "No Showdown sessions completed yet. Start a routine to set a synced record!";
                return;
            }

            _sb.Clear();
            int showCount = Math.Min(4, persisted.records.Count);
            for (int i = 0; i < showCount; i++)
            {
                ChoreographyCoachRecordDto rec = persisted.records[i];
                if (rec == null) continue;
                if (_sb.Length > 0) _sb.Append('\n');
                int pct = Mathf.RoundToInt(rec.bestAccuracy01 * 100f);
                _sb.Append("• ")
                   .Append(rec.routineDisplayName)
                   .Append(": ")
                   .Append(rec.bestScore)
                   .Append(" pts (")
                   .Append(pct)
                   .Append("%, x")
                   .Append(rec.bestMaxCombo)
                   .Append(")");
            }
            cv.PersonalBestsText.text = _sb.ToString();
        }

        private async Task OnToggleShowdownClickedAsync()
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.ChoreographyCoachService == null) return;
            _ctx.ResetPointerIdle();
            if (_ctx.ChoreographyCoachService.IsActive)
            {
                _ctx.ChoreographyCoachService.StopShowdown(emitSummary: true);
            }
            else
            {
                await _ctx.ChoreographyCoachService.StartShowdownAsync(_selectedRoutineId, ct: _ctx.ShutdownToken);
            }
            if (_disposed || _ctx.IsShutdown) return;
            _ctx.UpdateDanceUiControls();
            _ctx.View?.RefreshStudioTopLeftLayout();
            SyncControls(_ctx.View?.CreativeStudioView);
        }

        private void OnStopShowdownClicked()
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.ChoreographyCoachService == null) return;
            _ctx.ResetPointerIdle();
            _ctx.ChoreographyCoachService.StopShowdown(emitSummary: true);
            _ctx.UpdateDanceUiControls();
            _ctx.View?.RefreshStudioTopLeftLayout();
            SyncControls(_ctx.View?.CreativeStudioView);
        }

        private void OnToggleMirrorClicked()
        {
            if (_ctx?.ChoreographyCoachService == null) return;
            _ctx.ResetPointerIdle();
            _ctx.ChoreographyCoachService.MirrorModeEnabled = !_ctx.ChoreographyCoachService.MirrorModeEnabled;
            SyncControls(_ctx.View?.CreativeStudioView);
        }

        private void AdjustLatencyOffset(int deltaMs)
        {
            if (_ctx?.ChoreographyCoachService == null) return;
            _ctx.ResetPointerIdle();
            _ctx.ChoreographyCoachService.SetLatencyOffsetMs(_ctx.ChoreographyCoachService.LatencyOffsetMs + deltaMs);
            SyncControls(_ctx.View?.CreativeStudioView);
        }

        private void HandleCoachStateUpdated(ChoreographyCoachStateUpdatedEvent _)
        {
            if (!_disposed && _ctx != null && !_ctx.IsShutdown)
            {
                SyncControls(_ctx.View?.CreativeStudioView);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<ChoreographyCoachStateUpdatedEvent>(HandleCoachStateUpdated);
                _subscribed = false;
            }
        }
    }
}

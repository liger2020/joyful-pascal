using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Owned sub-controller inside WatchAlongRagController managing Tab 2 ("Debate") for Roadmap #5 (C1).
    /// Keeps DesktopCompanionUi._controllers.Count == 15 and DesktopUiView.cs untouched.
    /// </summary>
    internal sealed class SocraticDebateController : IDisposable
    {
        private DesktopUiControllerContext _ctx;
        private SocraticDebateSubView _view;
        private Action _unsubStateEvent;
        private bool _lastModalVisible;
        private bool _disposed;

        public void Bind(DesktopUiControllerContext context, SocraticDebateSubView view)
        {
            _ctx = context;
            _view = view;
            if (_ctx == null || _view == null) return;

            DesktopUiControllerContext.BindButtonDictionary(_view.PartnerButtons, OnSelectPartner);
            _view.StartDebateButton?.onClick.AddListener(() => OnStartDebateClickedAsync().SafeFireAndForget(nameof(OnStartDebateClickedAsync)));
            _view.TopicInput?.onSubmit.AddListener(_ => OnStartDebateClickedAsync().SafeFireAndForget(nameof(OnStartDebateClickedAsync)));
            _view.NextRoundButton?.onClick.AddListener(() => OnNextRoundClickedAsync().SafeFireAndForget(nameof(OnNextRoundClickedAsync)));
            _view.CloseDebateButton?.onClick.AddListener(OnCloseDebateClicked);
            _view.BoardVisibleToggleButton?.onClick.AddListener(OnToggleBoardVisibleClicked);
            _view.DuoStageToggleButton?.onClick.AddListener(() => OnToggleDuoStageClickedAsync().SafeFireAndForget(nameof(OnToggleDuoStageClickedAsync)));

            _view.ChallengeButton?.onClick.AddListener(() => OnChallengeClickedAsync().SafeFireAndForget(nameof(OnChallengeClickedAsync)));
            _view.ChallengeInput?.onSubmit.AddListener(_ => OnChallengeClickedAsync().SafeFireAndForget(nameof(OnChallengeClickedAsync)));
            _view.AskProofButton?.onClick.AddListener(OnAskProofClicked);

            _view.VoteProButton?.onClick.AddListener(() => OnVoteClicked(SocraticVoteChoice.Pro));
            _view.VoteConButton?.onClick.AddListener(() => OnVoteClicked(SocraticVoteChoice.Con));
            _view.VoteDrawButton?.onClick.AddListener(() => OnVoteClicked(SocraticVoteChoice.Draw));
            _view.ExportFsrsButton?.onClick.AddListener(OnExportFsrsClicked);
            _view.SaveTakeawayButton?.onClick.AddListener(OnSaveTakeawayClicked);

            AttachTypingRelay(_view.TopicInput);
            AttachTypingRelay(_view.ChallengeInput);

            if (_ctx.SocraticDebateService != null)
            {
                _ctx.SocraticDebateService.OnSessionChanged += HandleSessionChanged;
            }
            if (_ctx.EventBus != null)
            {
                Action<SocraticDebateStateUpdatedEvent> onState = _ => SyncFromState();
                _ctx.EventBus.Subscribe(onState);
                _unsubStateEvent = () => _ctx.EventBus?.Unsubscribe(onState);
            }

            SyncFromState();
        }

        public void Tick(float dt)
        {
            if (_disposed || _ctx == null) return;
            bool anyRightModalVisible = _ctx.ActiveDrawer != ActiveDrawer.None ||
                (_ctx.View?.WatchAlongRagModalRoot != null && _ctx.View.WatchAlongRagModalRoot.activeInHierarchy);
            if (anyRightModalVisible != _lastModalVisible)
            {
                _lastModalVisible = anyRightModalVisible;
                _ctx.SocraticDebateService?.SetModalDrawerShift(anyRightModalVisible);
            }
        }

        public void SyncFromState()
        {
            if (_disposed || _view == null || _ctx == null) return;
            SocraticDebateService svc = _ctx.SocraticDebateService;
            if (svc == null) return;

            SocraticDebateStateDto persisted = svc.PersistedStateSnapshot;
            SocraticDebateSessionSnapshot session = svc.CurrentSessionSnapshot;

            foreach (var kvp in _view.PartnerButtons)
            {
                bool active = string.Equals(kvp.Key, persisted.activePartnerPresetId, StringComparison.OrdinalIgnoreCase);
                SetButtonHighlight(kvp.Value, active, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            }

            if (_view.DebateCountBadgeText != null)
            {
                _view.DebateCountBadgeText.text = $"Debates: {persisted.completedDebatesCount}";
            }

            if (_view.StartDebateLabel != null)
            {
                _view.StartDebateLabel.text = session.IsActive ? "Restart" : "Start";
            }

            if (_view.BoardVisibleToggleLabel != null)
            {
                _view.BoardVisibleToggleLabel.text = persisted.boardVisibleOnDesk ? "3D Chalkboard: On" : "3D Chalkboard: Off";
            }
            SetButtonHighlight(_view.BoardVisibleToggleButton, persisted.boardVisibleOnDesk, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextMuted);

            if (_view.DuoStageToggleLabel != null)
            {
                _view.DuoStageToggleLabel.text = session.IsDuoStageActive ? "Duo Stage: On" : "Duo Stage: Off";
            }
            SetButtonHighlight(_view.DuoStageToggleButton, session.IsDuoStageActive, DesktopUiTheme.AccentEmerald, DesktopUiTheme.TextMuted);

            if (_view.CitationBadgeText != null)
            {
                _view.CitationBadgeText.text = session.IsActive && !string.IsNullOrWhiteSpace(session.ActiveCitation)
                    ? $"Evidence: {session.ActiveCitation}"
                    : "Evidence: [Ready — RAG Vault or Built-In]";
            }

            if (_view.StatusText != null)
            {
                _view.StatusText.text = !string.IsNullOrWhiteSpace(session.StatusNote)
                    ? session.StatusNote
                    : "Choose a partner and click Start to launch a 2-sided Socratic chalkboard debate.";
                _view.StatusText.color = session.IsGenerating
                    ? DesktopUiTheme.AccentAmber
                    : (session.IsActive ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextMuted);
            }

            if (_view.TranscriptText != null)
            {
                _view.TranscriptText.text = FormatTranscriptText(session);
            }

            if (_view.StartDebateButton != null) _view.StartDebateButton.interactable = !session.IsGenerating;
            if (_view.TopicInput != null) _view.TopicInput.interactable = !session.IsGenerating;
            if (_view.ChallengeInput != null) _view.ChallengeInput.interactable = session.IsActive && !session.IsGenerating;
            if (_view.DuoStageToggleButton != null) _view.DuoStageToggleButton.interactable = !session.IsGenerating;
            if (_view.NextRoundButton != null)
            {
                _view.NextRoundButton.interactable = session.IsActive && !session.IsGenerating && session.RoundIndex < session.MaxRounds;
            }
            if (_view.CloseDebateButton != null) _view.CloseDebateButton.interactable = session.IsActive;
            if (_view.ChallengeButton != null) _view.ChallengeButton.interactable = session.IsActive && !session.IsGenerating;
            if (_view.AskProofButton != null) _view.AskProofButton.interactable = session.IsActive && !session.IsGenerating;
            if (_view.VoteProButton != null) _view.VoteProButton.interactable = session.IsActive && !session.IsGenerating;
            if (_view.VoteConButton != null) _view.VoteConButton.interactable = session.IsActive && !session.IsGenerating;
            if (_view.VoteDrawButton != null) _view.VoteDrawButton.interactable = session.IsActive && !session.IsGenerating;
            if (_view.ExportFsrsButton != null) _view.ExportFsrsButton.interactable = session.IsActive && !session.IsGenerating;
            if (_view.SaveTakeawayButton != null) _view.SaveTakeawayButton.interactable = session.IsActive && !session.IsGenerating;

            SetButtonHighlight(_view.VoteProButton, session.WinnerVote == SocraticVoteChoice.Pro, DesktopUiTheme.AccentCyan, DesktopUiTheme.AccentCyan);
            SetButtonHighlight(_view.VoteConButton, session.WinnerVote == SocraticVoteChoice.Con, DesktopUiTheme.AccentRose, DesktopUiTheme.AccentRose);
            SetButtonHighlight(_view.VoteDrawButton, session.WinnerVote == SocraticVoteChoice.Draw, DesktopUiTheme.AccentAmber, DesktopUiTheme.AccentAmber);

            if (_view.SavedTakeawaysText != null)
            {
                int activeTakeaways = 0;
                string latestTopic = string.Empty;
                if (persisted.savedTakeaways != null)
                {
                    for (int i = 0; i < persisted.savedTakeaways.Count; i++)
                    {
                        SocraticDebateTakeawayDto tk = persisted.savedTakeaways[i];
                        if (tk == null || tk.deleted) continue;
                        if (activeTakeaways == 0) latestTopic = tk.topic;
                        activeTakeaways++;
                    }
                }
                _view.SavedTakeawaysText.text = activeTakeaways > 0
                    ? $"Saved Takeaways ({activeTakeaways}): Latest — {latestTopic}"
                    : "Saved Takeaways: 0 (Vote & Save to sync across Desktop & Pixel 10 Pro XL)";
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_ctx?.SocraticDebateService != null)
            {
                _ctx.SocraticDebateService.OnSessionChanged -= HandleSessionChanged;
                _ctx.SocraticDebateService.SetModalDrawerShift(false);
            }
            _unsubStateEvent?.Invoke();
            _unsubStateEvent = null;
        }

        private void HandleSessionChanged(SocraticDebateSessionSnapshot _)
        {
            SyncFromState();
        }

        private void OnSelectPartner(string presetId)
        {
            _ctx?.ResetPointerIdle();
            _ctx?.SocraticDebateService?.SetPartnerPreset(presetId);
            SyncFromState();
        }

        private async Task OnStartDebateClickedAsync()
        {
            SocraticDebateService svc = _ctx?.SocraticDebateService;
            if (svc == null || _view == null) return;
            _ctx.ResetPointerIdle();
            string topic = _view.TopicInput != null ? _view.TopicInput.text : string.Empty;
            bool keepDuo = svc.IsDuoStageActive;
            await svc.StartDebateAsync(topic, docIdFilter: null, partnerPresetId: null, enableDuoStage: keepDuo, ct: _ctx.ShutdownToken);
        }

        private async Task OnNextRoundClickedAsync()
        {
            SocraticDebateService svc = _ctx?.SocraticDebateService;
            if (svc == null) return;
            _ctx.ResetPointerIdle();
            await svc.AdvanceRoundAsync(_ctx.ShutdownToken);
        }

        private void OnCloseDebateClicked()
        {
            _ctx?.ResetPointerIdle();
            _ctx?.SocraticDebateService?.CloseDebate();
        }

        private void OnToggleBoardVisibleClicked()
        {
            SocraticDebateService svc = _ctx?.SocraticDebateService;
            if (svc == null) return;
            _ctx.ResetPointerIdle();
            svc.SetBoardVisibleOnDesk(!svc.PersistedStateSnapshot.boardVisibleOnDesk);
        }

        private async Task OnToggleDuoStageClickedAsync()
        {
            SocraticDebateService svc = _ctx?.SocraticDebateService;
            if (svc == null) return;
            _ctx.ResetPointerIdle();
            await svc.SetDuoStageEnabledAsync(!svc.IsDuoStageActive, _ctx.ShutdownToken);
        }

        private async Task OnChallengeClickedAsync()
        {
            SocraticDebateService svc = _ctx?.SocraticDebateService;
            if (svc == null || _view == null) return;
            _ctx.ResetPointerIdle();
            string challenge = _view.ChallengeInput != null ? _view.ChallengeInput.text : string.Empty;
            if (_view.ChallengeInput != null) _view.ChallengeInput.text = string.Empty;
            await svc.ChallengeClaimAsync(challenge, _ctx.ShutdownToken);
        }

        private void OnAskProofClicked()
        {
            _ctx?.ResetPointerIdle();
            _ctx?.SocraticDebateService?.AskProof();
        }

        private void OnVoteClicked(SocraticVoteChoice vote)
        {
            _ctx?.ResetPointerIdle();
            _ctx?.SocraticDebateService?.VoteWinner(vote);
        }

        private void OnExportFsrsClicked()
        {
            _ctx?.ResetPointerIdle();
            _ctx?.SocraticDebateService?.ExportToFsrs(FsrsRating.Hard);
        }

        private void OnSaveTakeawayClicked()
        {
            _ctx?.ResetPointerIdle();
            _ctx?.SocraticDebateService?.SaveTakeaway();
        }

        private static string FormatTranscriptText(SocraticDebateSessionSnapshot session)
        {
            if (session == null || !session.IsActive || session.Transcript.Count == 0)
            {
                return "• Miyuki (PRO) builds the thesis with [File §Section] citations.\n• Your partner (CON) stress-tests assumptions and edge cases.\n• Challenge claims, Ask Proof, Vote Winner, and Export to FSRS!";
            }

            var sb = new StringBuilder(512);
            int start = Math.Max(0, session.Transcript.Count - 4);
            for (int i = start; i < session.Transcript.Count; i++)
            {
                SocraticDebateTurnRecord turn = session.Transcript[i];
                if (turn == null) continue;
                if (sb.Length > 0) sb.Append('\n');
                string tag = turn.Side switch
                {
                    SocraticDebateSpeakerSide.Pro => "[PRO]",
                    SocraticDebateSpeakerSide.Con => "[CON]",
                    SocraticDebateSpeakerSide.Synthesis => "[SYN]",
                    _ => "[YOU]"
                };
                string safeSpeaker = EscapeTmpRichText(turn.SpeakerName);
                string safeText = EscapeTmpRichText(turn.Text);
                sb.Append($"{tag} {safeSpeaker}: {safeText}");
            }
            return sb.ToString();
        }

        private static string EscapeTmpRichText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            return raw.Replace("<", "(").Replace(">", ")");
        }

        private void AttachTypingRelay(TMP_InputField input)
        {
            if (input == null) return;
            var relay = input.gameObject.AddComponent<TypingFocusRelay>();
            relay.OnTypingFocusChanged = typing =>
            {
                _ctx?.AutonomyController?.SetUserTyping(typing);
                _ctx?.Bridge?.SetListening(typing, typing ? 0.35f : 0f);
            };
        }

        private static void SetButtonHighlight(Button btn, bool active, Color activeText, Color inactiveText)
        {
            if (btn == null) return;
            if (btn.targetGraphic != null) btn.targetGraphic.color = active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            TextMeshProUGUI lbl = btn.GetComponentInChildren<TextMeshProUGUI>();
            if (lbl != null) lbl.color = active ? activeText : inactiveText;
        }
    }
}

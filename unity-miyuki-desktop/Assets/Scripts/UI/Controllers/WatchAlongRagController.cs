using System;
using System.Collections.Generic;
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
    /// Controls the Frosted-Glass Watch-Along VLM &amp; Study RAG Coach Modal,
    /// the Studio HUD "Watch • Study" pill, and the top-center "LIVE • Watching" badge.
    /// </summary>
    internal sealed partial class WatchAlongRagController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private readonly List<Action> _busUnsubs = new List<Action>(4);
        private int _activeTab;
        private RagQuizCardDto _currentQuizCard;
        private bool _quizAnswered;
        private long _watchScreenSeq;
        private long _ragQuerySeq;
        private SocraticDebateController _debateController;
        private StudyVaultGraphSection _vaultGraphSection;
        private BilingualTheaterController _theaterController;

        public ActiveDrawer DrawerKind => ActiveDrawer.WatchAlongAndRag;
        public GameObject RootObject => _ctx?.View?.WatchAlongRagModalRoot;

        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            WatchAlongRagModalView v = _ctx?.View?.WatchAlongRagView;
            if (v == null) return;

            v.CloseButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.SetActiveDrawer(ActiveDrawer.None); });
            _ctx.View.StudioWatchRagPillButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.ToggleDrawer(ActiveDrawer.WatchAlongAndRag); });
            _ctx.View.WatchAlongLiveStopButton?.onClick.AddListener(OnStopWatchingClicked);

            v.TabWatchButton?.onClick.AddListener(() => SelectTab(0)); v.TabRagButton?.onClick.AddListener(() => SelectTab(1));
            v.TabDebateButton?.onClick.AddListener(() => SelectTab(2)); v.TabTheaterButton?.onClick.AddListener(() => SelectTab(3));
            _debateController = new SocraticDebateController(); _debateController.Bind(context, v.DebateView);
            _vaultGraphSection = new StudyVaultGraphSection(); _vaultGraphSection.Bind(context, v.VaultGraphView, cid => GenerateQuizCard(null, cid));
            _theaterController = new BilingualTheaterController(); _theaterController.Bind(context, v.TheaterView);

            v.WatchToggleButton?.onClick.AddListener(OnToggleWatchingClicked);
            DesktopUiControllerContext.BindButtonDictionary(v.ModeButtons, OnSelectMode);
            v.IntervalMinusButton?.onClick.AddListener(() => AdjustInterval(-1));
            v.IntervalPlusButton?.onClick.AddListener(() => AdjustInterval(1));
            v.GroupBanterButton?.onClick.AddListener(OnToggleGroupBanterClicked);
            v.AskScreenButton?.onClick.AddListener(() => OnAskScreenClickedAsync().SafeFireAndForget(nameof(OnAskScreenClickedAsync)));
            v.ScreenQuestionInput?.onSubmit.AddListener(_ => OnAskScreenClickedAsync().SafeFireAndForget(nameof(OnAskScreenClickedAsync)));
            AttachTypingRelay(v.ScreenQuestionInput);

            v.AddDocButton?.onClick.AddListener(() => OnAddDocClickedAsync().SafeFireAndForget(nameof(OnAddDocClickedAsync)));
            v.RagChatToggleButton?.onClick.AddListener(OnToggleRagChatClicked);
            v.RagAskButton?.onClick.AddListener(() => OnAskRagClickedAsync().SafeFireAndForget(nameof(OnAskRagClickedAsync)));
            v.RagQuestionInput?.onSubmit.AddListener(_ => OnAskRagClickedAsync().SafeFireAndForget(nameof(OnAskRagClickedAsync)));
            AttachTypingRelay(v.RagQuestionInput);

            v.QuizMeButton?.onClick.AddListener(() => GenerateQuizCard(null));
            v.QuizRevealButton?.onClick.AddListener(OnQuizRevealClicked);
            v.QuizRateAgainButton?.onClick.AddListener(() => OnQuizFsrsRated(FsrsRating.Again));
            v.QuizRateHardButton?.onClick.AddListener(() => OnQuizFsrsRated(FsrsRating.Hard));
            v.QuizRateGoodButton?.onClick.AddListener(() => OnQuizFsrsRated(FsrsRating.Good));
            v.QuizRateEasyButton?.onClick.AddListener(() => OnQuizFsrsRated(FsrsRating.Easy));
            for (int i = 0; i < v.QuizOptionButtons.Count; i++)
            {
                int optionIndex = i;
                v.QuizOptionButtons[i]?.onClick.AddListener(() => OnQuizOptionClicked(optionIndex));
            }

            if (_ctx.EventBus != null)
            {
                Action<WatchAlongStateChangedEvent> onWatchState = e => HandleWatchAlongStateChanged(e);
                Action<WatchAlongObservationEvent> onWatchObs = e => HandleWatchAlongObservation(e);
                Action<RagIndexUpdatedEvent> onRagUpdated = e => HandleRagIndexUpdated(e);
                _ctx.EventBus.Subscribe(onWatchState);
                _ctx.EventBus.Subscribe(onWatchObs);
                _ctx.EventBus.Subscribe(onRagUpdated);
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onWatchState));
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onWatchObs));
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onRagUpdated));
            }
        }

        public void OnActivated()
        {
            SyncFromState();
            _ctx?.View?.WatchAlongRagModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState()
        {
            WatchAlongRagModalView v = _ctx?.View?.WatchAlongRagView;
            if (v == null || _ctx == null) return;

            SyncLiveBadgeAndWatchTab(v); SyncStudyRagTab(v);
            _vaultGraphSection?.SyncFromState(); _debateController?.SyncFromState(); _theaterController?.SyncFromState();
            _ctx.UpdateStudioPillDockHighlights();
        }

        public void Tick(float dt) { _debateController?.Tick(dt); _theaterController?.Tick(); }

        public void SelectTab(int tabIndex)
        {
            WatchAlongRagModalView v = _ctx?.View?.WatchAlongRagView;
            if (v == null) return;
            _activeTab = Math.Clamp(tabIndex, 0, 3);
            StudioWatchAlongRagBuilder.ApplyActiveTabVisuals(v, _activeTab);
            if (_activeTab == 0) SyncLiveBadgeAndWatchTab(v);
            else if (_activeTab == 1) { SyncStudyRagTab(v); _vaultGraphSection?.SyncFromState(); }
            else if (_activeTab == 2) _debateController?.SyncFromState();
            else _theaterController?.OnTabActivated();
            _ctx?.UpdateStudioPillDockHighlights();
        }

        public void Dispose()
        {
            _debateController?.Dispose(); _vaultGraphSection?.Dispose(); _theaterController?.Dispose();
            for (int i = 0; i < _busUnsubs.Count; i++) _busUnsubs[i]?.Invoke();
            _busUnsubs.Clear();
        }

        private void HandleWatchAlongStateChanged(WatchAlongStateChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            WatchAlongRagModalView v = _ctx.View.WatchAlongRagView;
            if (v != null) SyncLiveBadgeAndWatchTab(v);
            _ctx.UpdateStudioPillDockHighlights();
            if (v?.WatchReactionText != null && !string.IsNullOrWhiteSpace(evt.StatusNote) && _ctx.WatchAlongService?.LastReaction == null)
            {
                v.WatchReactionText.text = evt.StatusNote;
                v.WatchReactionText.color = evt.IsWatching ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextMuted;
            }
        }

        private void HandleWatchAlongObservation(WatchAlongObservationEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            ApplyReactionToView(_ctx.View.WatchAlongRagView, evt.Reaction);
        }

        private void HandleRagIndexUpdated(RagIndexUpdatedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            SyncStudyRagTab(_ctx.View.WatchAlongRagView); _vaultGraphSection?.SyncFromState();
        }

        private void SyncLiveBadgeAndWatchTab(WatchAlongRagModalView v)
        {
            WatchAlongVlmService watch = _ctx.WatchAlongService;
            bool isWatching = watch != null && watch.IsWatching;

            if (_ctx.View.WatchAlongLiveBadgeRoot != null)
            {
                _ctx.View.WatchAlongLiveBadgeRoot.SetActive(isWatching);
            }
            if (_ctx.View.WatchAlongLiveLabelText != null)
            {
                string modeTag = watch != null ? FormatModeBadge(watch.Mode) : "Watch";
                _ctx.View.WatchAlongLiveLabelText.text = $"LIVE • Watching ({modeTag})";
            }

            if (watch == null) return;

            if (v.WatchToggleLabel != null)
            {
                v.WatchToggleLabel.text = isWatching ? "Stop Watch-Along" : "Start Watch-Along";
            }
            SetButtonHighlight(v.WatchToggleButton, isWatching, DesktopUiTheme.AccentDanger, DesktopUiTheme.AccentEmerald);

            string activeMode = WatchAlongModeHelper.ToConfigString(watch.Mode);
            foreach (var kvp in v.ModeButtons)
            {
                bool selected = string.Equals(kvp.Key, activeMode, StringComparison.OrdinalIgnoreCase);
                SetButtonHighlight(kvp.Value, selected, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            }

            if (v.IntervalValueText != null) v.IntervalValueText.text = $"{watch.IntervalSeconds}s";
            if (v.GroupBanterLabel != null)
            {
                v.GroupBanterLabel.text = watch.GroupBanterEnabled ? "Group Watch Banter: On" : "Group Watch Banter: Off";
            }
            SetButtonHighlight(v.GroupBanterButton, watch.GroupBanterEnabled, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextMuted);

            if (watch.LastReaction != null)
            {
                ApplyReactionToView(v, watch.LastReaction);
            }
        }

        private void SyncStudyRagTab(WatchAlongRagModalView v)
        {
            LocalRagStudyService rag = _ctx.RagStudyService;
            if (v == null || rag == null) return;

            bool ragChatOn = rag.IsRagChatContextEnabled;
            if (v.RagChatToggleLabel != null)
            {
                v.RagChatToggleLabel.text = ragChatOn ? "RAG Chat: On" : "RAG Chat: Off";
            }
            SetButtonHighlight(v.RagChatToggleButton, ragChatOn, DesktopUiTheme.AccentEmerald, DesktopUiTheme.TextMuted);

            UpdateQuizScoreReadout(v, rag);

            RebuildDocsList(v, rag);
        }

        private void RebuildDocsList(WatchAlongRagModalView v, LocalRagStudyService rag)
        {
            if (v.DocsListContent == null || _ctx?.Theme == null) return;
            DesktopUiControllerContext.ClearChildren(v.DocsListContent);

            IReadOnlyList<RagDocumentSummaryDto> docs = rag.GetDocumentSummaries();
            if (docs.Count == 0)
            {
                DesktopUiTheme.CreateText(
                    "EmptyDocs", v.DocsListContent, _ctx.Theme,
                    "No study documents indexed yet. Click + Add Doc.",
                    10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
                return;
            }

            for (int i = 0; i < docs.Count; i++)
            {
                RagDocumentSummaryDto doc = docs[i];
                if (doc == null) continue;

                RectTransform row = DesktopUiTheme.CreateRow($"RagDoc_{i}", v.DocsListContent, 4f, 26f);
                HorizontalLayoutGroup rowHlg = row.GetComponent<HorizontalLayoutGroup>();
                if (rowHlg != null) rowHlg.padding = new RectOffset(6, 4, 2, 2);
                Image bg = row.gameObject.AddComponent<Image>();
                bg.sprite = _ctx.Theme.RoundedPanelSprite;
                bg.type = Image.Type.Sliced;
                bg.color = DesktopUiTheme.PanelCardBg;

                TextMeshProUGUI label = DesktopUiTheme.CreateText(
                    "DocLabel", row, _ctx.Theme, $"{doc.fileName} • {doc.chunkCount} {(doc.chunkCount == 1 ? "chunk" : "chunks")}",
                    9.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                label.overflowMode = TextOverflowModes.Truncate;
                label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                string docId = doc.docId;
                Button sumBtn = DesktopUiTheme.CreateButton("SumBtn", row, _ctx.Theme, "Sum", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9f, 36f, 21f, false, out _);
                sumBtn.onClick.AddListener(() => SummarizeDocAsync(docId).SafeFireAndForget(nameof(SummarizeDocAsync)));

                Button quizBtn = DesktopUiTheme.CreateButton("QuizBtn", row, _ctx.Theme, "Quiz", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9f, 36f, 21f, false, out _);
                quizBtn.onClick.AddListener(() => GenerateQuizCard(docId));

                Button delBtn = DesktopUiTheme.CreateButton("DelBtn", row, _ctx.Theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9f, 22f, 21f, false, out _);
                delBtn.onClick.AddListener(() => OnRemoveDocClicked(docId));
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(v.DocsListContent);
        }

        private void OnToggleWatchingClicked()
        {
            WatchAlongVlmService watch = _ctx?.WatchAlongService;
            if (watch == null) return;
            _ctx.ResetPointerIdle();

            if (watch.IsWatching)
            {
                watch.StopWatching();
            }
            else
            {
                watch.StartWatching(watch.Mode, watch.IntervalSeconds, watch.GroupBanterEnabled);
            }
            SyncFromState();
        }

        private void OnStopWatchingClicked()
        {
            _ctx?.ResetPointerIdle();
            _ctx?.WatchAlongService?.StopWatching();
            SyncFromState();
        }

        private void OnSelectMode(string modeKey)
        {
            _ctx?.ResetPointerIdle();
            _ctx?.WatchAlongService?.SetMode(modeKey);
            SyncFromState();
        }

        private void AdjustInterval(int delta)
        {
            WatchAlongVlmService watch = _ctx?.WatchAlongService;
            if (watch == null) return;
            _ctx.ResetPointerIdle();
            watch.SetIntervalSeconds(watch.IntervalSeconds + delta);
            SyncFromState();
        }

        private void OnToggleGroupBanterClicked()
        {
            WatchAlongVlmService watch = _ctx?.WatchAlongService;
            if (watch == null) return;
            _ctx.ResetPointerIdle();
            watch.SetGroupBanterEnabled(!watch.GroupBanterEnabled);
            SyncFromState();
        }

        private async Task OnAskScreenClickedAsync()
        {
            WatchAlongRagModalView v = _ctx?.View?.WatchAlongRagView;
            WatchAlongVlmService watch = _ctx?.WatchAlongService;
            if (v == null || watch == null || _ctx.IsShutdown) return;

            _ctx.ResetPointerIdle();
            long seq = ++_watchScreenSeq;
            string question = v.ScreenQuestionInput != null ? v.ScreenQuestionInput.text : string.Empty;
            if (v.WatchReactionText != null)
            {
                v.WatchReactionText.text = "Analyzing active foreground window in RAM...";
                v.WatchReactionText.color = DesktopUiTheme.AccentCyan;
            }

            WatchAlongReactionDto reaction = await watch.AskAboutCurrentScreenAsync(question, _ctx.ShutdownToken);
            if (_ctx.IsShutdown || _ctx.View == null || _watchScreenSeq != seq) return;

            if (reaction != null)
            {
                if (v.ScreenQuestionInput != null && !string.IsNullOrWhiteSpace(question))
                {
                    v.ScreenQuestionInput.text = string.Empty;
                }
                ApplyReactionToView(v, reaction);
            }
            else if (watch.LastReaction != null)
            {
                ApplyReactionToView(v, watch.LastReaction);
            }
            else if (v.WatchReactionText != null)
            {
                v.WatchReactionText.text = "No screen reaction returned (check local VLM connection or try again).";
                v.WatchReactionText.color = DesktopUiTheme.TextMuted;
            }
        }

        private static void ApplyReactionToView(WatchAlongRagModalView v, WatchAlongReactionDto reaction)
        {
            if (v?.WatchReactionText == null || reaction == null) return;
            if (reaction.blockedByPrivacy)
            {
                v.WatchReactionText.text = "[Privacy Protected] Sensitive window blocked before pixel capture.";
                v.WatchReactionText.color = DesktopUiTheme.AccentAmber;
                return;
            }

            string win = string.IsNullOrWhiteSpace(reaction.windowTitle) ? "Active Screen" : reaction.windowTitle;
            v.WatchReactionText.text = $"[{reaction.mode}] {win}\n{reaction.reactionText}";
            v.WatchReactionText.color = DesktopUiTheme.TextPrimary;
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

        private static string FormatModeBadge(WatchAlongMode mode) => mode == WatchAlongMode.Gaming ? "Gaming" : (mode == WatchAlongMode.CodingStudy ? "Study" : "Anime");

        private static void SetButtonHighlight(Button btn, bool active, Color activeText, Color inactiveText)
        {
            if (btn == null) return;
            if (btn.targetGraphic != null) btn.targetGraphic.color = active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            TextMeshProUGUI lbl = btn.GetComponentInChildren<TextMeshProUGUI>();
            if (lbl != null) lbl.color = active ? activeText : inactiveText;
        }
    }
}

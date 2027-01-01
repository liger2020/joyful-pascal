using System;
using JoyfulPascal.Desktop.AI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Renders inline Personal Assistant v1 Confirm / Dismiss cards and v2 archive pagination controls
    /// inside ChatHistoryContent without bloating ChatDrawerController or DesktopUiView.
    /// </summary>
    internal sealed class ChatAssistantActionSection : IUiSectionController
    {
        public const int DefaultVisibleMessages = 40;
        private const int ArchivePageIncrement = 40;
        private const int MaxVisibleMessages = 400;

        private DesktopUiControllerContext _ctx;
        private GameObject _cardRoot;
        private Button _confirmButton;
        private Button _dismissButton;
        private string _lastUndoEntryId = string.Empty;
        private string _lastUndoSummary = string.Empty;
        private int _visibleMessageLimit = DefaultVisibleMessages;
        private readonly System.Collections.Generic.Queue<McpTaintContext> _recentTurnTaints = new System.Collections.Generic.Queue<McpTaintContext>();
        private const int TaintHistoryWindowTurns = 12;

        public McpTaintContext RecordAndCombineTurnTaint(McpTaintContext currentTurnTaint)
        {
            McpTaintContext cleanCurrent = currentTurnTaint ?? McpTaintContext.Clean;
            McpTaintContext combined = cleanCurrent;
            foreach (McpTaintContext prior in _recentTurnTaints)
            {
                combined = McpTaintContext.Combine(combined, prior);
            }
            _recentTurnTaints.Enqueue(cleanCurrent);
            while (_recentTurnTaints.Count > TaintHistoryWindowTurns)
            {
                _recentTurnTaints.Dequeue();
            }
            return combined;
        }

        public void ClearSessionTaint() => _recentTurnTaints.Clear();

        public GameObject CardRoot => _cardRoot;
        public Button ConfirmButton => _confirmButton;
        public Button DismissButton => _dismissButton;
        public int VisibleMessageLimit => _visibleMessageLimit;

        public void RenderArchiveHeaderIfNeeded(Transform parent, int shownCount, int totalCount, Action onLoadOlder)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.Theme == null || parent == null) return;
            int remaining = totalCount - shownCount;
            if (remaining <= 0) return;

            Button loadBtn = DesktopUiTheme.CreateButton(
                "ChatArchiveLoadOlderButton",
                parent,
                _ctx.Theme,
                $"Load older messages ({remaining} more of {totalCount} stored)",
                DesktopUiTheme.PanelCardBg,
                DesktopUiTheme.AccentCyan,
                10.5f,
                preferredWidth: null,
                preferredHeight: 26f,
                pill: false,
                out _);
            loadBtn.onClick.AddListener(() =>
            {
                _visibleMessageLimit = Math.Min(MaxVisibleMessages, _visibleMessageLimit + ArchivePageIncrement);
                onLoadOlder?.Invoke();
            });
        }

        public void Bind(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
        }

        public void Dispose()
        {
            ClearCard();
            ClearSessionTaint();
            _ctx = null;
        }

        public void ClearCard()
        {
            if (_cardRoot != null)
            {
                _cardRoot.transform.SetParent(null, worldPositionStays: false);
                DesktopUiControllerContext.DestroyObjectSafe(_cardRoot);
                _cardRoot = null;
                _confirmButton = null;
                _dismissButton = null;
            }
        }

        public void RenderPendingCardIfAny(Transform parent)
        {
            ClearCard();
            if (_ctx == null || _ctx.IsShutdown || _ctx.Theme == null || parent == null) return;

            PersonalAssistantActionService service = _ctx.PersonalAssistantService;
            AssistantActionProposal proposal = service?.PendingProposal;
            if (proposal == null)
            {
                RenderRecentUndoBannerIfAny(parent);
                return;
            }

            Image card = DesktopUiTheme.CreatePanel(
                "AssistantActionConfirmCard",
                parent,
                _ctx.Theme.RoundedPanelSprite,
                DesktopUiTheme.ButtonActiveBg,
                raycastTarget: false);
            _cardRoot = card.gameObject;

            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            string badge = FormatBadge(proposal.Kind);
            bool isTainted = proposal.Taint != null && proposal.Taint.IsTainted;
            DesktopUiTheme.CreateText(
                "ActionBadge",
                card.transform,
                _ctx.Theme,
                isTainted
                    ? $"ASSISTANT ACTION  •  {badge}  •  TAINT: {proposal.Taint.SourceLabel}"
                    : $"ASSISTANT ACTION  •  {badge} (1-TAP CONFIRM)",
                9.5f,
                isTainted ? DesktopUiTheme.AccentAmber : DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);

            if (isTainted)
            {
                DesktopUiTheme.CreateText(
                    "ActionTaintWarning",
                    card.transform,
                    _ctx.Theme,
                    $"Untrusted context active ({proposal.Taint.ProvenanceSummary}). Verify before confirming.",
                    9.3f,
                    DesktopUiTheme.AccentAmber,
                    TextAlignmentOptions.TopLeft,
                    FontStyles.Bold,
                    wrap: true);
            }

            DesktopUiTheme.CreateText(
                "ActionSummary",
                card.transform,
                _ctx.Theme,
                proposal.DetailSummary,
                11.5f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                FontStyles.Normal,
                wrap: true);

            if (proposal.DryRunPreview != null && !string.IsNullOrWhiteSpace(proposal.DryRunPreview.ProposedDiffPreview))
            {
                DesktopUiTheme.CreateText(
                    "ActionDryRunDiff",
                    card.transform,
                    _ctx.Theme,
                    $"Dry-Run: {proposal.DryRunPreview.ProposedDiffPreview}",
                    9.5f,
                    DesktopUiTheme.TextMuted,
                    TextAlignmentOptions.TopLeft,
                    FontStyles.Normal,
                    wrap: true);
            }

            RectTransform btnRow = DesktopUiTheme.CreateRow("ActionButtons", card.transform, 6f);
            var rowLe = btnRow.gameObject.AddComponent<LayoutElement>();
            rowLe.preferredHeight = 28f;

            _confirmButton = DesktopUiTheme.CreateButton(
                "AssistantConfirmButton",
                btnRow,
                _ctx.Theme,
                FormatConfirmLabel(proposal.Kind),
                DesktopUiTheme.AccentCyan,
                DesktopUiTheme.PanelDeepBg,
                11f,
                preferredWidth: null,
                preferredHeight: 28f,
                pill: false,
                out _);
            (_confirmButton.GetComponent<LayoutElement>() ?? _confirmButton.gameObject.AddComponent<LayoutElement>()).flexibleWidth = 1.2f;
            _confirmButton.onClick.AddListener(HandleConfirmClicked);

            _dismissButton = DesktopUiTheme.CreateButton(
                "AssistantDismissButton",
                btnRow,
                _ctx.Theme,
                "Dismiss",
                DesktopUiTheme.PanelCardBg,
                DesktopUiTheme.TextMuted,
                11f,
                preferredWidth: null,
                preferredHeight: 28f,
                pill: false,
                out _);
            (_dismissButton.GetComponent<LayoutElement>() ?? _dismissButton.gameObject.AddComponent<LayoutElement>()).flexibleWidth = 0.8f;
            _dismissButton.onClick.AddListener(HandleDismissClicked);
        }

        private void HandleConfirmClicked()
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.PersonalAssistantService == null) return;
            AssistantActionExecutionResult result = _ctx.PersonalAssistantService.ConfirmPendingAction();
            _lastUndoEntryId = result.Success ? result.UndoEntryId : string.Empty;
            _lastUndoSummary = result.Success ? result.Summary : string.Empty;
            ClearCard();
            _ctx.RebuildTasksAndReminders();
            _ctx.RebuildChatHistory();
            _ctx.ShowSpeechBubble(
                result.Summary,
                result.Success ? "happy" : "relaxed",
                result.Success ? "Nod" : "Think",
                autoHide: true);
        }

        private void RenderRecentUndoBannerIfAny(Transform parent)
        {
            if (string.IsNullOrEmpty(_lastUndoEntryId) || _ctx?.PersonalAssistantService == null) return;
            if (_ctx.McpUndoJournal != null)
            {
                var recent = _ctx.McpUndoJournal.GetRecentEntries(16);
                bool stillActive = false;
                for (int i = 0; i < recent.Count; i++)
                {
                    if (string.Equals(recent[i].entryId, _lastUndoEntryId, StringComparison.Ordinal) && !recent[i].rolledBack)
                    {
                        stillActive = true;
                        break;
                    }
                }
                if (!stillActive)
                {
                    _lastUndoEntryId = string.Empty;
                    _lastUndoSummary = string.Empty;
                    return;
                }
            }
            Image card = DesktopUiTheme.CreatePanel(
                "AssistantUndoBanner",
                parent,
                _ctx.Theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg,
                raycastTarget: false);
            _cardRoot = card.gameObject;
            var uVlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            uVlg.padding = new RectOffset(8, 8, 5, 5);
            uVlg.childForceExpandWidth = true;
            uVlg.childForceExpandHeight = false;
            uVlg.childControlWidth = true;
            uVlg.childControlHeight = true;
            RectTransform row = DesktopUiTheme.CreateRow("UndoRow", card.transform, 6f, 24f);
            TextMeshProUGUI lbl = DesktopUiTheme.CreateText(
                "UndoSummary", row, _ctx.Theme, $"Saved: {_lastUndoSummary}", 9.8f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, wrap: true);
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            string capturedId = _lastUndoEntryId;
            Button undoBtn = DesktopUiTheme.CreateButton("AssistantUndoBtn", row, _ctx.Theme, "Undo", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.8f, 54f, 22f, true, out _);
            undoBtn.onClick.AddListener(() =>
            {
                McpUndoResult undoRes = _ctx.PersonalAssistantService.UndoAction(capturedId);
                _lastUndoEntryId = string.Empty;
                _lastUndoSummary = string.Empty;
                ClearCard();
                _ctx.RebuildTasksAndReminders();
                _ctx.ShowSpeechBubble(undoRes.Summary, undoRes.Success ? "relaxed" : "neutral", "Nod", autoHide: true);
            });
        }

        private void HandleDismissClicked()
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.PersonalAssistantService == null) return;
            _ctx.PersonalAssistantService.DismissPendingAction();
            ClearCard();
        }

        private static string FormatBadge(AssistantActionKind kind)
        {
            switch (kind)
            {
                case AssistantActionKind.SetAlarm: return "ALARM";
                case AssistantActionKind.SetTimer: return "TIMER";
                case AssistantActionKind.CreateReminder: return "REMINDER";
                case AssistantActionKind.AddCalendarEvent: return "CALENDAR";
                case AssistantActionKind.SaveQuickNote: return "QUICK NOTE";
                default: return "ACTION";
            }
        }

        private static string FormatConfirmLabel(AssistantActionKind kind)
        {
            switch (kind)
            {
                case AssistantActionKind.SetAlarm: return "Set Alarm";
                case AssistantActionKind.SetTimer: return "Start Timer";
                case AssistantActionKind.CreateReminder: return "Save Reminder";
                case AssistantActionKind.AddCalendarEvent: return "Add to Calendar";
                case AssistantActionKind.SaveQuickNote: return "Save Note";
                default: return "Confirm";
            }
        }
    }
}

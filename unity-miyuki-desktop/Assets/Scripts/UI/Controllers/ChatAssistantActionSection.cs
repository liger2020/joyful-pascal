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
    internal sealed class ChatAssistantActionSection
    {
        public const int DefaultVisibleMessages = 40;
        private const int ArchivePageIncrement = 40;
        private const int MaxVisibleMessages = 400;

        private DesktopUiControllerContext _ctx;
        private GameObject _cardRoot;
        private Button _confirmButton;
        private Button _dismissButton;
        private int _visibleMessageLimit = DefaultVisibleMessages;

        public GameObject CardRoot => _cardRoot;
        public Button ConfirmButton => _confirmButton;
        public Button DismissButton => _dismissButton;
        public int VisibleMessageLimit => _visibleMessageLimit;

        public void ResetPagination()
        {
            _visibleMessageLimit = DefaultVisibleMessages;
        }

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
            if (proposal == null) return;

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
            DesktopUiTheme.CreateText(
                "ActionBadge",
                card.transform,
                _ctx.Theme,
                $"ASSISTANT ACTION  •  {badge} (1-TAP CONFIRM)",
                9.5f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);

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
            ClearCard();
            _ctx.RebuildTasksAndReminders();
            _ctx.ShowSpeechBubble(
                result.Summary,
                result.Success ? "happy" : "relaxed",
                result.Success ? "Nod" : "Think",
                autoHide: true);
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

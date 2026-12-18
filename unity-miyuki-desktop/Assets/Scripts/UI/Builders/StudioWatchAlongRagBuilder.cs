using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    public sealed class WatchAlongRagModalView
    {
        public GameObject Root;
        public RectTransform Rect;
        public Button CloseButton;
        public Button TabWatchButton;
        public Image TabWatchBg;
        public Button TabRagButton;
        public Image TabRagBg;
        public GameObject TabWatchBody;
        public GameObject TabRagBody;

        // Tab 0 — Watch-Along VLM
        public TextMeshProUGUI PrivacyNoteText;
        public Button WatchToggleButton;
        public TextMeshProUGUI WatchToggleLabel;
        public readonly Dictionary<string, Button> ModeButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Button IntervalMinusButton;
        public TextMeshProUGUI IntervalValueText;
        public Button IntervalPlusButton;
        public Button GroupBanterButton;
        public TextMeshProUGUI GroupBanterLabel;
        public TMP_InputField ScreenQuestionInput;
        public Button AskScreenButton;
        public TextMeshProUGUI WatchReactionText;

        // Tab 1 — Study RAG Coach
        public Button AddDocButton;
        public Button RagChatToggleButton;
        public TextMeshProUGUI RagChatToggleLabel;
        public RectTransform DocsListContent;
        public TMP_InputField RagQuestionInput;
        public Button RagAskButton;
        public TextMeshProUGUI RagAnswerText;
        public Button QuizMeButton;
        public Button QuizRevealButton;
        public Button QuizGotItButton;
        public Button QuizReviewAgainButton;
        public readonly List<Button> QuizOptionButtons = new List<Button>(4);
        public readonly List<TextMeshProUGUI> QuizOptionLabels = new List<TextMeshProUGUI>(4);
        public GameObject QuizOptionsGridRoot;
        public TextMeshProUGUI QuizScoreText;
        public TextMeshProUGUI QuizQuestionText;
        public TextMeshProUGUI QuizAnswerText;
    }

    /// <summary>
    /// Builds the Frosted-Glass Watch-Along VLM &amp; Study RAG Coach Modal,
    /// the Studio HUD "Watch • Study" pill, and the top-center "LIVE • Watching" badge.
    /// </summary>
    internal static class StudioWatchAlongRagBuilder
    {
        internal static void BuildWatchRagPillAndLiveBadge(
            RectTransform contentRoot,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (contentRoot == null || theme == null || view == null) return;

            Transform pillParent = view.StudioTopLeftQuickPillsRect != null ? (Transform)view.StudioTopLeftQuickPillsRect : contentRoot;
            Image pill = DesktopUiTheme.CreateFrostedPanel(
                "StudioWatchRagPill",
                pillParent,
                theme,
                new Color(0.08f, 0.14f, 0.25f, 0.78f),
                DesktopUiTheme.AccentCyan,
                cornerRadius: 15f,
                blurRadius: 4f,
                raycastTarget: true,
                blockAvatarDrag: false);

            RectTransform pillRt = pill.rectTransform;
            pillRt.anchorMin = new Vector2(0f, 1f);
            pillRt.anchorMax = new Vector2(0f, 1f);
            pillRt.pivot = new Vector2(0f, 1f);
            pillRt.anchoredPosition = new Vector2(244f, view.StudioTopLeftQuickPillsRect != null ? 0f : -134f);
            pillRt.sizeDelta = new Vector2(106f, 30f);
            view.StudioWatchRagPillGroup = pill.gameObject.AddComponent<CanvasGroup>();

            var pillBtn = pill.gameObject.AddComponent<Button>();
            pillBtn.targetGraphic = pill;
            pillBtn.navigation = new Navigation { mode = Navigation.Mode.None };

            TextMeshProUGUI pillLbl = DesktopUiTheme.CreateText(
                "WatchRagPillLabel",
                pillRt,
                theme,
                "Watch • Study",
                10.5f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.Center,
                FontStyles.Bold);
            DesktopUiTheme.StretchFill(pillLbl.rectTransform, 6f, 2f);

            view.StudioWatchRagPillRect = pillRt;
            view.StudioWatchRagPillButton = pillBtn;

            // Top-center compact "LIVE • Watching" badge (hidden until IsWatching == true)
            Transform badgeParent = view.StudioTopCenterBadgeStackRect != null ? (Transform)view.StudioTopCenterBadgeStackRect : contentRoot;
            Image badge = DesktopUiTheme.CreateFrostedPanel(
                "WatchAlongLiveBadge",
                badgeParent,
                theme,
                new Color(0.24f, 0.09f, 0.14f, 0.88f),
                DesktopUiTheme.AccentRose,
                cornerRadius: 15f,
                blurRadius: 4f,
                raycastTarget: true,
                blockAvatarDrag: false);

            RectTransform badgeRt = badge.rectTransform;
            badgeRt.anchorMin = new Vector2(0.5f, 1f);
            badgeRt.anchorMax = new Vector2(0.5f, 1f);
            badgeRt.pivot = new Vector2(0.5f, 1f);
            badgeRt.anchoredPosition = new Vector2(0f, -18f);
            badgeRt.sizeDelta = new Vector2(224f, 30f);

            var badgeHlg = badge.gameObject.AddComponent<HorizontalLayoutGroup>();
            badgeHlg.padding = new RectOffset(10, 6, 4, 4);
            badgeHlg.spacing = 6f;
            badgeHlg.childAlignment = TextAnchor.MiddleCenter;
            badgeHlg.childForceExpandWidth = false;
            badgeHlg.childForceExpandHeight = true;
            badgeHlg.childControlWidth = true;
            badgeHlg.childControlHeight = true;

            view.WatchAlongLiveLabelText = DesktopUiTheme.CreateText(
                "LiveWatchLabel",
                badgeRt,
                theme,
                "LIVE • Watching",
                10.5f,
                DesktopUiTheme.AccentAmber,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: false);
            view.WatchAlongLiveLabelText.enableAutoSizing = true;
            view.WatchAlongLiveLabelText.fontSizeMin = 8.5f;
            view.WatchAlongLiveLabelText.fontSizeMax = 10.5f;
            view.WatchAlongLiveLabelText.overflowMode = TextOverflowModes.Truncate;
            view.WatchAlongLiveLabelText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.WatchAlongLiveStopButton = DesktopUiTheme.CreateButton(
                "LiveWatchStopBtn",
                badgeRt,
                theme,
                "Stop",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentDanger,
                10f,
                46f,
                22f,
                pill: true,
                out _);

            badge.gameObject.SetActive(false);
            view.WatchAlongLiveBadgeRoot = badge.gameObject;
        }

        internal static void BuildWatchAlongAndRagModal(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;

            var v = new WatchAlongRagModalView();
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "WatchAlongAndRagModal", 412f, 466f, 10f, 5f, out GameObject rootGo);
            v.Root = rootGo;
            v.Rect = rt;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "Title", header, theme, "Watch-Along & Study Coach", 13f, DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.CloseButton = DesktopUiTheme.CreateButton(
                "CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted,
                11f, 24f, 22f, pill: true, out _);

            RectTransform tabsRow = DesktopUiTheme.CreateRow("TabsRow", rt, 6f, 26f);
            v.TabWatchButton = DesktopUiTheme.CreateButton(
                "TabWatchBtn", tabsRow, theme, "Watch-Along VLM", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, 10.5f, null, 25f, pill: true, out _);
            v.TabWatchButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.TabWatchBg = v.TabWatchButton.GetComponent<Image>();

            v.TabRagButton = DesktopUiTheme.CreateButton(
                "TabRagBtn", tabsRow, theme, "Study RAG Coach", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary, 10.5f, null, 25f, pill: true, out _);
            v.TabRagButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.TabRagBg = v.TabRagButton.GetComponent<Image>();

            BuildWatchAlongTab(rt, theme, v);
            BuildStudyRagTab(rt, theme, v);

            v.TabWatchBody.SetActive(true);
            v.TabRagBody.SetActive(false);

            view.WatchAlongRagModalRoot = rootGo;
            view.WatchAlongRagModalRect = rt;
            view.WatchAlongRagView = v;
        }

        private static void BuildWatchAlongTab(Transform parent, DesktopUiThemeResources theme, WatchAlongRagModalView v)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabWatchBody", parent, 5f);
            col.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            Image privacyCard = DesktopUiTheme.CreatePanel(
                "PrivacyCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            privacyCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;
            v.PrivacyNoteText = DesktopUiTheme.CreateText(
                "PrivacyNote", privacyCard.transform, theme,
                "Zero-Disk RAM Only • Sensitive Windows Blocked", 9.5f,
                DesktopUiTheme.AccentEmerald, TextAlignmentOptions.Center, FontStyles.Bold);
            DesktopUiTheme.StretchFill(v.PrivacyNoteText.rectTransform, 6f, 2f);

            v.WatchToggleButton = DesktopUiTheme.CreateButton(
                "WatchToggleBtn", col, theme, "Start Watch-Along", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald, 11f, null, 28f, pill: true, out v.WatchToggleLabel);

            DesktopUiTheme.CreateText("ModeHdr", col, theme, "Companion Commentary Mode", 10.5f,
                DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Anime/Movie", "AnimeMovie"),
                ("Gaming", "Gaming"),
                ("Coding/Study", "CodingStudy")
            }, 3, DesktopUiTheme.TextPrimary, v.ModeButtons);

            UiBuilderPrimitives.CreateStepperRow(
                col, theme, "Interval (5s-30s)",
                out v.IntervalMinusButton, out v.IntervalValueText, out v.IntervalPlusButton);
            v.IntervalValueText.text = "8s";

            v.GroupBanterButton = DesktopUiTheme.CreateButton(
                "GroupBanterBtn", col, theme, "Group Watch Banter: Off", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextMuted, 10.5f, null, 25f, pill: false, out v.GroupBanterLabel);

            RectTransform qaRow = DesktopUiTheme.CreateRow("ScreenQaRow", col, 6f, 28f);
            v.ScreenQuestionInput = DesktopUiTheme.CreateInputField(
                "ScreenQuestionInput", qaRow, theme, "Ask about active screen...", 10.5f, false, 28f);
            v.AskScreenButton = DesktopUiTheme.CreateButton(
                "AskScreenBtn", qaRow, theme, "Ask Screen", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, 10.5f, 84f, 28f, pill: false, out _);

            Image reactionCard = DesktopUiTheme.CreatePanel(
                "WatchReactionCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            LayoutElement reactionLe = reactionCard.gameObject.AddComponent<LayoutElement>();
            reactionLe.flexibleHeight = 1f;
            reactionLe.minHeight = 96f;
            var rVlg = reactionCard.gameObject.AddComponent<VerticalLayoutGroup>();
            rVlg.padding = new RectOffset(8, 8, 6, 6);
            rVlg.spacing = 2f;
            rVlg.childForceExpandWidth = true;
            rVlg.childForceExpandHeight = true;
            rVlg.childControlWidth = true;
            rVlg.childControlHeight = true;

            v.WatchReactionText = DesktopUiTheme.CreateText(
                "WatchReactionText", reactionCard.transform, theme,
                "Disarmed on launch (explicit opt-in). Click Start Watch-Along or Ask Screen.",
                10.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            v.WatchReactionText.enableAutoSizing = true;
            v.WatchReactionText.fontSizeMin = 8.5f;
            v.WatchReactionText.fontSizeMax = 10.5f;
            v.WatchReactionText.overflowMode = TextOverflowModes.Truncate;

            v.TabWatchBody = col.gameObject;
        }

        private static void BuildStudyRagTab(Transform parent, DesktopUiThemeResources theme, WatchAlongRagModalView v)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabRagBody", parent, 4f);
            col.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            RectTransform topRow = DesktopUiTheme.CreateRow("RagTopRow", col, 6f, 25f);
            v.AddDocButton = DesktopUiTheme.CreateButton(
                "AddDocBtn", topRow, theme, "+ Add Doc", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, 10f, 92f, 24f, pill: true, out _);
            v.RagChatToggleButton = DesktopUiTheme.CreateButton(
                "RagChatToggleBtn", topRow, theme, "RAG Chat: On", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald, 10f, null, 24f, pill: false, out v.RagChatToggleLabel);
            v.RagChatToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            ScrollRect docsScroll = DesktopUiTheme.CreateScrollView(
                "RagDocsScroll", col, theme, DesktopUiTheme.InputBg, out v.DocsListContent);
            LayoutElement docsLe = docsScroll.gameObject.AddComponent<LayoutElement>();
            docsLe.preferredHeight = 90f;
            docsLe.minHeight = 82f;

            RectTransform qaRow = DesktopUiTheme.CreateRow("RagQaRow", col, 6f, 28f);
            v.RagQuestionInput = DesktopUiTheme.CreateInputField(
                "RagQuestionInput", qaRow, theme, "Ask your indexed study docs...", 10.5f, false, 28f);
            v.RagAskButton = DesktopUiTheme.CreateButton(
                "RagAskBtn", qaRow, theme, "Ask", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, 10.5f, 54f, 28f, pill: false, out _);

            Image ansCard = DesktopUiTheme.CreatePanel(
                "RagAnswerCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            LayoutElement ansLe = ansCard.gameObject.AddComponent<LayoutElement>();
            ansLe.preferredHeight = 96f;
            ansLe.minHeight = 82f;
            ansLe.flexibleHeight = 1f;
            var ansVlg = ansCard.gameObject.AddComponent<VerticalLayoutGroup>();
            ansVlg.padding = new RectOffset(8, 8, 5, 5);
            ansVlg.childForceExpandWidth = true;
            ansVlg.childForceExpandHeight = true;
            ansVlg.childControlWidth = true;
            ansVlg.childControlHeight = true;

            v.RagAnswerText = DesktopUiTheme.CreateText(
                "RagAnswerText", ansCard.transform, theme,
                "Add a PDF, Markdown, text, or code doc for grounded [File §Section] study answers.",
                10f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            v.RagAnswerText.enableAutoSizing = true;
            v.RagAnswerText.fontSizeMin = 8.5f;
            v.RagAnswerText.fontSizeMax = 10f;
            v.RagAnswerText.overflowMode = TextOverflowModes.Truncate;

            Image quizCard = DesktopUiTheme.CreatePanel(
                "RagQuizCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: true);
            quizCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 160f;
            var qVlg = quizCard.gameObject.AddComponent<VerticalLayoutGroup>();
            qVlg.padding = new RectOffset(8, 8, 5, 5);
            qVlg.spacing = 3f;
            qVlg.childForceExpandWidth = true;
            qVlg.childForceExpandHeight = false;
            qVlg.childControlWidth = true;
            qVlg.childControlHeight = true;

            RectTransform quizHdr = DesktopUiTheme.CreateRow("QuizHeader", quizCard.transform, 3f, 21f);
            v.QuizScoreText = DesktopUiTheme.CreateText(
                "QuizScore", quizHdr, theme, "Score: 0 / 0", 9.2f,
                DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            v.QuizScoreText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.QuizMeButton = DesktopUiTheme.CreateButton(
                "QuizMeBtn", quizHdr, theme, "Quiz Me", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, 9.0f, 52f, 20f, pill: true, out _);
            v.QuizRevealButton = DesktopUiTheme.CreateButton(
                "QuizRevealBtn", quizHdr, theme, "Reveal", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentRose, 9.0f, 44f, 20f, pill: true, out _);
            v.QuizReviewAgainButton = DesktopUiTheme.CreateButton(
                "QuizReviewAgainBtn", quizHdr, theme, "Review", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber, 9.0f, 46f, 20f, pill: true, out _);
            v.QuizGotItButton = DesktopUiTheme.CreateButton(
                "QuizGotItBtn", quizHdr, theme, "Got It!", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald, 9.0f, 46f, 20f, pill: true, out _);

            v.QuizQuestionText = DesktopUiTheme.CreateText(
                "QuizQuestionText", quizCard.transform, theme,
                "Click Quiz Me to generate a study flashcard from your indexed docs.",
                9.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            v.QuizQuestionText.enableAutoSizing = true;
            v.QuizQuestionText.fontSizeMin = 8.2f;
            v.QuizQuestionText.fontSizeMax = 9.5f;
            v.QuizQuestionText.overflowMode = TextOverflowModes.Truncate;
            v.QuizQuestionText.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;

            // Optional A/B/C/D multiple-choice grading grid (populated when a quiz card is active)
            var optCol = DesktopUiTheme.CreateColumn("QuizOptionsGrid", quizCard.transform, 2f);
            optCol.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
            string[] prefixes = { "A", "B", "C", "D" };
            for (int row = 0; row < 2; row++)
            {
                RectTransform optRow = DesktopUiTheme.CreateRow($"QuizOptRow_{row}", optCol, 4f, 20f);
                for (int c = 0; c < 2; c++)
                {
                    int idx = row * 2 + c;
                    Button optBtn = DesktopUiTheme.CreateButton(
                        $"QuizOptBtn_{prefixes[idx]}", optRow, theme, $"{prefixes[idx]}: ...",
                        DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.6f, null, 20f, pill: true, out TextMeshProUGUI optLbl);
                    optBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    v.QuizOptionButtons.Add(optBtn);
                    v.QuizOptionLabels.Add(optLbl);
                }
            }
            v.QuizOptionsGridRoot = optCol.gameObject;
            v.QuizOptionsGridRoot.SetActive(false);

            v.QuizAnswerText = DesktopUiTheme.CreateText(
                "QuizAnswerText", quizCard.transform, theme, string.Empty,
                9.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.TopLeft, FontStyles.Bold, wrap: true);
            v.QuizAnswerText.enableAutoSizing = true;
            v.QuizAnswerText.fontSizeMin = 8.2f;
            v.QuizAnswerText.fontSizeMax = 9.5f;
            v.QuizAnswerText.overflowMode = TextOverflowModes.Truncate;
            v.QuizAnswerText.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

            v.TabRagBody = col.gameObject;
        }
    }
}

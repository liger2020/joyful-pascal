using System;
using System.Collections.Generic;
using System.Globalization;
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
        public Button TabDebateButton;
        public Image TabDebateBg;
        public Button TabTheaterButton;
        public Image TabTheaterBg;
        public GameObject TabWatchBody;
        public GameObject TabRagBody;
        public GameObject TabDebateBody;
        public GameObject TabTheaterBody;
        public SocraticDebateSubView DebateView;
        public StudyVaultGraphUiView VaultGraphView;
        public BilingualTheaterUiView TheaterView;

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
        public Button QuizRateAgainButton;
        public Button QuizRateHardButton;
        public Button QuizRateGoodButton;
        public Button QuizRateEasyButton;
        public readonly List<Button> QuizOptionButtons = new List<Button>(4);
        public readonly List<TextMeshProUGUI> QuizOptionLabels = new List<TextMeshProUGUI>(4);
        public GameObject QuizOptionsGridRoot;
        public TextMeshProUGUI QuizScoreText;
        public TextMeshProUGUI QuizDueBadgeText;
        public Image QuizDueBadgeBorder;
        public TextMeshProUGUI QuizQuestionText;
        public TextMeshProUGUI QuizAnswerText;

        public static string FormatFsrsInterval(long deltaMs)
        {
            if (deltaMs <= 0L) return "now";
            int roundedMinutes = Math.Max(1, (int)Math.Round(deltaMs / 60_000.0, MidpointRounding.AwayFromZero));
            if (roundedMinutes < 60) return $"{roundedMinutes}m";
            int roundedHours = Math.Max(1, (int)Math.Round(deltaMs / 3_600_000.0, MidpointRounding.AwayFromZero));
            if (roundedHours < 24) return $"{roundedHours}h";
            double days = deltaMs / 86_400_000.0;
            return days < 9.95
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}d", days)
                : string.Format(CultureInfo.InvariantCulture, "{0:0}d", Math.Round(days, MidpointRounding.AwayFromZero));
        }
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
                parent, theme, "WatchAlongAndRagModal", 412f, 496f, 10f, 5f, out GameObject rootGo);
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

            RectTransform tabsRow = DesktopUiTheme.CreateRow("TabsRow", rt, 4f, 26f);
            v.TabWatchButton = DesktopUiTheme.CreateButton(
                "TabWatchBtn", tabsRow, theme, "Watch VLM", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, 9.4f, null, 25f, pill: true, out _);
            (v.TabWatchButton.GetComponent<LayoutElement>() ?? v.TabWatchButton.gameObject.AddComponent<LayoutElement>()).flexibleWidth = 1f;
            v.TabWatchBg = v.TabWatchButton.GetComponent<Image>();

            v.TabRagButton = DesktopUiTheme.CreateButton(
                "TabRagBtn", tabsRow, theme, "Study RAG", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary, 9.4f, null, 25f, pill: true, out _);
            (v.TabRagButton.GetComponent<LayoutElement>() ?? v.TabRagButton.gameObject.AddComponent<LayoutElement>()).flexibleWidth = 1f;
            v.TabRagBg = v.TabRagButton.GetComponent<Image>();

            v.TabDebateButton = DesktopUiTheme.CreateButton(
                "TabDebateBtn", tabsRow, theme, "Debate", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary, 9.4f, null, 25f, pill: true, out _);
            (v.TabDebateButton.GetComponent<LayoutElement>() ?? v.TabDebateButton.gameObject.AddComponent<LayoutElement>()).flexibleWidth = 0.85f;
            v.TabDebateBg = v.TabDebateButton.GetComponent<Image>();

            v.TabTheaterButton = DesktopUiTheme.CreateButton(
                "TabTheaterBtn", tabsRow, theme, "Theater", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary, 9.4f, null, 25f, pill: true, out _);
            (v.TabTheaterButton.GetComponent<LayoutElement>() ?? v.TabTheaterButton.gameObject.AddComponent<LayoutElement>()).flexibleWidth = 0.88f;
            v.TabTheaterBg = v.TabTheaterButton.GetComponent<Image>();

            BuildWatchAlongTab(rt, theme, v);
            BuildStudyRagTab(rt, theme, v);
            StudioSocraticDebateBuilder.BuildDebateTab(rt, theme, v);
            StudioBilingualTheaterBuilder.BuildTheaterTab(rt, theme, v);

            ApplyActiveTabVisuals(v, 0);

            view.WatchAlongRagModalRoot = rootGo;
            view.WatchAlongRagModalRect = rt;
            view.WatchAlongRagView = v;
        }

        internal static void ApplyActiveTabVisuals(WatchAlongRagModalView v, int activeTab)
        {
            if (v == null) return;
            if (v.TabWatchBody != null) v.TabWatchBody.SetActive(activeTab == 0);
            if (v.TabRagBody != null) v.TabRagBody.SetActive(activeTab == 1);
            if (v.TabDebateBody != null) v.TabDebateBody.SetActive(activeTab == 2);
            if (v.TabTheaterBody != null) v.TabTheaterBody.SetActive(activeTab == 3);
            if (v.TabWatchBg != null) v.TabWatchBg.color = activeTab == 0 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            if (v.TabRagBg != null) v.TabRagBg.color = activeTab == 1 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            if (v.TabDebateBg != null) v.TabDebateBg.color = activeTab == 2 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            if (v.TabTheaterBg != null) v.TabTheaterBg.color = activeTab == 3 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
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
            RectTransform tabCol = DesktopUiTheme.CreateColumn("TabRagBody", parent, 4f);
            tabCol.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            v.VaultGraphView = StudioStudyVaultGraphBuilder.BuildModeSwitcher(tabCol, theme, out RectTransform col);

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
            docsLe.preferredHeight = 68f;
            docsLe.minHeight = 56f;

            RectTransform qaRow = DesktopUiTheme.CreateRow("RagQaRow", col, 6f, 26f);
            v.RagQuestionInput = DesktopUiTheme.CreateInputField(
                "RagQuestionInput", qaRow, theme, "Ask your indexed study docs...", 10f, false, 26f);
            v.RagAskButton = DesktopUiTheme.CreateButton(
                "RagAskBtn", qaRow, theme, "Ask", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, 10f, 54f, 26f, pill: false, out _);

            Image ansCard = DesktopUiTheme.CreatePanel(
                "RagAnswerCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            LayoutElement ansLe = ansCard.gameObject.AddComponent<LayoutElement>();
            ansLe.preferredHeight = 64f;
            ansLe.minHeight = 50f;
            ansLe.flexibleHeight = 1f;
            var ansVlg = ansCard.gameObject.AddComponent<VerticalLayoutGroup>();
            ansVlg.padding = new RectOffset(8, 8, 4, 4);
            ansVlg.childForceExpandWidth = true;
            ansVlg.childForceExpandHeight = true;
            ansVlg.childControlWidth = true;
            ansVlg.childControlHeight = true;

            v.RagAnswerText = DesktopUiTheme.CreateText(
                "RagAnswerText", ansCard.transform, theme,
                "Add a PDF, Markdown, text, or code doc for grounded [File §Section] study answers.",
                10f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            v.RagAnswerText.enableAutoSizing = true;
            v.RagAnswerText.fontSizeMin = 8.2f;
            v.RagAnswerText.fontSizeMax = 10f;
            v.RagAnswerText.overflowMode = TextOverflowModes.Truncate;

            Image quizCard = DesktopUiTheme.CreatePanel(
                "RagQuizCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: true);
            quizCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 166f;
            var qVlg = quizCard.gameObject.AddComponent<VerticalLayoutGroup>();
            qVlg.padding = new RectOffset(8, 8, 4, 4);
            qVlg.spacing = 2f;
            qVlg.childForceExpandWidth = true;
            qVlg.childForceExpandHeight = false;
            qVlg.childControlWidth = true;
            qVlg.childControlHeight = true;

            RectTransform quizHdr = DesktopUiTheme.CreateRow("QuizHeader", quizCard.transform, 4f, 22f);
            v.QuizScoreText = DesktopUiTheme.CreateText(
                "QuizScore", quizHdr, theme, "Score: 0 / 0", 9.0f,
                DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            v.QuizScoreText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            Image duePill = DesktopUiTheme.CreatePanel(
                "QuizDueBadge", quizHdr, theme.RoundedPanelSprite, new Color(0.06f, 0.11f, 0.21f, 0.92f),
                theme.RoundedBorderSprite, DesktopUiTheme.AccentAmber, raycastTarget: false);
            LayoutElement duePillLe = duePill.gameObject.AddComponent<LayoutElement>();
            duePillLe.preferredWidth = 94f;
            duePillLe.preferredHeight = 20f;
            Transform dueBorderTf = duePill.transform.Find("Border");
            if (dueBorderTf != null) v.QuizDueBadgeBorder = dueBorderTf.GetComponent<Image>();
            v.QuizDueBadgeText = DesktopUiTheme.CreateText(
                "QuizDueBadgeText", duePill.transform, theme, "Due Today: 0", 8.6f,
                DesktopUiTheme.AccentEmerald, TextAlignmentOptions.Center, FontStyles.Bold, wrap: false, tabularNumerals: true);
            v.QuizDueBadgeText.enableAutoSizing = true;
            v.QuizDueBadgeText.fontSizeMin = 7.4f;
            v.QuizDueBadgeText.fontSizeMax = 8.6f;
            v.QuizDueBadgeText.overflowMode = TextOverflowModes.Truncate;
            DesktopUiTheme.StretchFill(v.QuizDueBadgeText.rectTransform, 4f, 1f);

            v.QuizMeButton = DesktopUiTheme.CreateButton(
                "QuizMeBtn", quizHdr, theme, "Quiz Me", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, 9.0f, 56f, 20f, pill: true, out _);
            v.QuizRevealButton = DesktopUiTheme.CreateButton(
                "QuizRevealBtn", quizHdr, theme, "Reveal", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentRose, 9.0f, 48f, 20f, pill: true, out _);

            v.QuizQuestionText = DesktopUiTheme.CreateText(
                "QuizQuestionText", quizCard.transform, theme,
                "Click Quiz Me to generate a study flashcard from your indexed docs.",
                9.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            v.QuizQuestionText.enableAutoSizing = true;
            v.QuizQuestionText.fontSizeMin = 8.2f;
            v.QuizQuestionText.fontSizeMax = 9.5f;
            v.QuizQuestionText.overflowMode = TextOverflowModes.Truncate;
            v.QuizQuestionText.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;

            // Optional A/B/C/D multiple-choice grading grid (populated when a quiz card is active)
            var optCol = DesktopUiTheme.CreateColumn("QuizOptionsGrid", quizCard.transform, 2f);
            optCol.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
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

            // FSRS-4.5 spaced-repetition rating bar (Again / Hard / Good / Easy)
            RectTransform fsrsRow = DesktopUiTheme.CreateRow("QuizFsrsRow", quizCard.transform, 4f, 23f);
            v.QuizRateAgainButton = DesktopUiTheme.CreateButton(
                "QuizRateAgainBtn", fsrsRow, theme, "Again", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentDanger, 9.0f, null, 22f, pill: true, out _);
            v.QuizRateAgainButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.QuizRateHardButton = DesktopUiTheme.CreateButton(
                "QuizRateHardBtn", fsrsRow, theme, "Hard", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber, 9.0f, null, 22f, pill: true, out _);
            v.QuizRateHardButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.QuizRateGoodButton = DesktopUiTheme.CreateButton(
                "QuizRateGoodBtn", fsrsRow, theme, "Good", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald, 9.0f, null, 22f, pill: true, out _);
            v.QuizRateGoodButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.QuizRateEasyButton = DesktopUiTheme.CreateButton(
                "QuizRateEasyBtn", fsrsRow, theme, "Easy", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan, 9.0f, null, 22f, pill: true, out _);
            v.QuizRateEasyButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.QuizReviewAgainButton = v.QuizRateAgainButton;
            v.QuizGotItButton = v.QuizRateGoodButton;

            v.QuizAnswerText = DesktopUiTheme.CreateText(
                "QuizAnswerText", quizCard.transform, theme, string.Empty,
                9.2f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.TopLeft, FontStyles.Bold, wrap: true);
            v.QuizAnswerText.enableAutoSizing = true;
            v.QuizAnswerText.fontSizeMin = 8.0f;
            v.QuizAnswerText.fontSizeMax = 9.2f;
            v.QuizAnswerText.overflowMode = TextOverflowModes.Truncate;
            v.QuizAnswerText.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

            StudioStudyVaultGraphBuilder.BuildVaultGraphSubBody(tabCol, theme, v.VaultGraphView);
            v.TabRagBody = tabCol.gameObject;
        }

        internal static void UpdateQuizScoreAndDueBadge(WatchAlongRagModalView v, int correct, int total, int dueCount)
        {
            if (v == null) return;
            if (v.QuizScoreText != null) v.QuizScoreText.text = $"Score: {correct} / {total}";
            Color dueTone = dueCount > 0 ? DesktopUiTheme.AccentAmber : DesktopUiTheme.AccentEmerald;
            if (v.QuizDueBadgeText != null)
            {
                v.QuizDueBadgeText.text = $"Due Today: {dueCount}";
                v.QuizDueBadgeText.color = dueTone;
            }
            if (v.QuizDueBadgeBorder != null) v.QuizDueBadgeBorder.color = dueTone;
        }

        internal static void ResetFsrsRatingButtons(WatchAlongRagModalView v, Action<Button, bool, Color, Color> setHighlight)
        {
            if (v == null || setHighlight == null) return;
            setHighlight(v.QuizRateAgainButton, false, DesktopUiTheme.AccentDanger, DesktopUiTheme.AccentDanger);
            setHighlight(v.QuizRateHardButton, false, DesktopUiTheme.AccentAmber, DesktopUiTheme.AccentAmber);
            setHighlight(v.QuizRateGoodButton, false, DesktopUiTheme.AccentEmerald, DesktopUiTheme.AccentEmerald);
            setHighlight(v.QuizRateEasyButton, false, DesktopUiTheme.AccentCyan, DesktopUiTheme.AccentCyan);
        }
    }
}

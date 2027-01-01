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
            view.StudioWatchRagPillButton = StudioHudLayoutHelper.CreateTopLeftQuickPill(
                "StudioWatchRagPill", "WatchRagPillLabel", pillParent, theme, "Watch • Study",
                new Color(0.08f, 0.14f, 0.25f, 0.78f), DesktopUiTheme.AccentCyan,
                244f, 106f, out _, out view.StudioWatchRagPillRect,
                out view.StudioWatchRagPillGroup, out _,
                anchoredY: view.StudioTopLeftQuickPillsRect != null ? 0f : -134f,
                fontSize: 10.5f, labelPadX: 6f);

            Transform badgeParent = view.StudioTopCenterBadgeStackRect != null ? (Transform)view.StudioTopCenterBadgeStackRect : contentRoot;
            Image badge = StudioHudLayoutHelper.CreateFrostedHorizontalBar(
                "WatchAlongLiveBadge", badgeParent, theme, new Vector2(0.5f, 1f),
                new Vector2(0f, -18f), new Vector2(224f, 30f),
                15f, 4f, new RectOffset(10, 6, 4, 4), 6f,
                frostTint: new Color(0.24f, 0.09f, 0.14f, 0.88f),
                borderColor: DesktopUiTheme.AccentRose,
                blockAvatarDrag: false, addCanvasGroup: false);

            view.WatchAlongLiveLabelText = DesktopUiTheme.CreateText(
                "LiveWatchLabel", badge.rectTransform, theme, "LIVE • Watching", 10.5f,
                DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            UiBuilderPrimitives.ConfigureAutoSize(view.WatchAlongLiveLabelText, 8.5f, 10.5f, truncate: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(view.WatchAlongLiveLabelText.gameObject).flexibleWidth = 1f;

            view.WatchAlongLiveStopButton = DesktopUiTheme.CreateButton(
                "LiveWatchStopBtn", badge.rectTransform, theme, "Stop", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentDanger, 10f, 46f, 22f, pill: true, out _);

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
            UiBuilderPrimitives.CreateModalHeader(rt, theme, "Watch-Along & Study Coach", out v.CloseButton);

            RectTransform tabsRow = DesktopUiTheme.CreateRow("TabsRow", rt, 4f, 26f);
            v.TabWatchButton = UiBuilderPrimitives.CreateFlexButton("TabWatchBtn", tabsRow, theme, "Watch VLM", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.4f, 25f, 1f);
            v.TabWatchBg = v.TabWatchButton.GetComponent<Image>();
            v.TabRagButton = UiBuilderPrimitives.CreateFlexButton("TabRagBtn", tabsRow, theme, "Study RAG", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.4f, 25f, 1f);
            v.TabRagBg = v.TabRagButton.GetComponent<Image>();
            v.TabDebateButton = UiBuilderPrimitives.CreateFlexButton("TabDebateBtn", tabsRow, theme, "Debate", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.4f, 25f, 0.85f);
            v.TabDebateBg = v.TabDebateButton.GetComponent<Image>();
            v.TabTheaterButton = UiBuilderPrimitives.CreateFlexButton("TabTheaterBtn", tabsRow, theme, "Theater", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.4f, 25f, 0.88f);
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
            UiBuilderPrimitives.GetOrAddLayoutElement(col.gameObject).flexibleHeight = 1f;

            Image privacyCard = DesktopUiTheme.CreatePanel(
                "PrivacyCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            privacyCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;
            v.PrivacyNoteText = DesktopUiTheme.CreateText(
                "PrivacyNote", privacyCard.transform, theme, "Zero-Disk RAM Only • Sensitive Windows Blocked",
                9.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.Center, FontStyles.Bold);
            DesktopUiTheme.StretchFill(v.PrivacyNoteText.rectTransform, 6f, 2f);

            v.WatchToggleButton = DesktopUiTheme.CreateButton(
                "WatchToggleBtn", col, theme, "Start Watch-Along", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald, 11f, null, 28f, pill: true, out v.WatchToggleLabel);

            UiBuilderPrimitives.CreateSectionHeader("ModeHdr", col, theme, "Companion Commentary Mode", DesktopUiTheme.AccentCyan);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Anime/Movie", "AnimeMovie"), ("Gaming", "Gaming"), ("Coding/Study", "CodingStudy")
            }, 3, DesktopUiTheme.TextPrimary, v.ModeButtons);

            UiBuilderPrimitives.CreateStepperRow(col, theme, "Interval (5s-30s)", out v.IntervalMinusButton, out v.IntervalValueText, out v.IntervalPlusButton);
            v.IntervalValueText.text = "8s";

            v.GroupBanterButton = DesktopUiTheme.CreateButton(
                "GroupBanterBtn", col, theme, "Group Watch Banter: Off", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextMuted, 10.5f, null, 25f, pill: false, out v.GroupBanterLabel);

            RectTransform qaRow = DesktopUiTheme.CreateRow("ScreenQaRow", col, 6f, 28f);
            v.ScreenQuestionInput = DesktopUiTheme.CreateInputField("ScreenQuestionInput", qaRow, theme, "Ask about active screen...", 10.5f, false, 28f);
            v.AskScreenButton = DesktopUiTheme.CreateButton("AskScreenBtn", qaRow, theme, "Ask Screen", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 84f, 28f, pill: false, out _);

            Image reactionCard = UiBuilderPrimitives.CreateFeatureCard(
                "WatchReactionCard", col, theme, DesktopUiTheme.BorderSubtle, spacing: 2f, padH: 8, padV: 6, childForceExpandHeight: true);
            LayoutElement reactionLe = UiBuilderPrimitives.GetOrAddLayoutElement(reactionCard.gameObject);
            reactionLe.flexibleHeight = 1f;
            reactionLe.minHeight = 96f;

            v.WatchReactionText = UiBuilderPrimitives.CreateWrappedText(
                "WatchReactionText", reactionCard.transform, theme,
                "Disarmed on launch (explicit opt-in). Click Start Watch-Along or Ask Screen.",
                10.5f, DesktopUiTheme.TextPrimary, alignment: TextAlignmentOptions.TopLeft);
            UiBuilderPrimitives.ConfigureAutoSize(v.WatchReactionText, 8.5f, 10.5f, truncate: true);

            v.TabWatchBody = col.gameObject;
        }

        private static void BuildStudyRagTab(Transform parent, DesktopUiThemeResources theme, WatchAlongRagModalView v)
        {
            RectTransform tabCol = DesktopUiTheme.CreateColumn("TabRagBody", parent, 4f);
            UiBuilderPrimitives.GetOrAddLayoutElement(tabCol.gameObject).flexibleHeight = 1f;
            v.VaultGraphView = StudioStudyVaultGraphBuilder.BuildModeSwitcher(tabCol, theme, out RectTransform col);

            RectTransform topRow = DesktopUiTheme.CreateRow("RagTopRow", col, 6f, 25f);
            v.AddDocButton = DesktopUiTheme.CreateButton("AddDocBtn", topRow, theme, "+ Add Doc", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 92f, 24f, pill: true, out _);
            v.RagChatToggleButton = UiBuilderPrimitives.CreateFlexButton("RagChatToggleBtn", topRow, theme, "RAG Chat: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, 24f, out v.RagChatToggleLabel, pill: false);

            ScrollRect docsScroll = DesktopUiTheme.CreateScrollView("RagDocsScroll", col, theme, DesktopUiTheme.InputBg, out v.DocsListContent);
            LayoutElement docsLe = UiBuilderPrimitives.GetOrAddLayoutElement(docsScroll.gameObject);
            docsLe.preferredHeight = 68f;
            docsLe.minHeight = 56f;

            RectTransform qaRow = DesktopUiTheme.CreateRow("RagQaRow", col, 6f, 26f);
            v.RagQuestionInput = DesktopUiTheme.CreateInputField("RagQuestionInput", qaRow, theme, "Ask your indexed study docs...", 10f, false, 26f);
            v.RagAskButton = DesktopUiTheme.CreateButton("RagAskBtn", qaRow, theme, "Ask", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 54f, 26f, pill: false, out _);

            Image ansCard = UiBuilderPrimitives.CreateFeatureCard(
                "RagAnswerCard", col, theme, DesktopUiTheme.BorderSubtle, spacing: 0f, padH: 8, padV: 4, childForceExpandHeight: true);
            LayoutElement ansLe = UiBuilderPrimitives.GetOrAddLayoutElement(ansCard.gameObject);
            ansLe.preferredHeight = 64f;
            ansLe.minHeight = 50f;
            ansLe.flexibleHeight = 1f;

            v.RagAnswerText = UiBuilderPrimitives.CreateWrappedText(
                "RagAnswerText", ansCard.transform, theme,
                "Add a PDF, Markdown, text, or code doc for grounded [File §Section] study answers.",
                10f, DesktopUiTheme.TextPrimary, alignment: TextAlignmentOptions.TopLeft);
            UiBuilderPrimitives.ConfigureAutoSize(v.RagAnswerText, 8.2f, 10f, truncate: true);

            BuildStudyQuizCard(col, theme, v);
            StudioStudyVaultGraphBuilder.BuildVaultGraphSubBody(tabCol, theme, v.VaultGraphView);
            v.TabRagBody = tabCol.gameObject;
        }

        private static void BuildStudyQuizCard(Transform col, DesktopUiThemeResources theme, WatchAlongRagModalView v)
        {
            Image quizCard = UiBuilderPrimitives.CreateFeatureCard(
                "RagQuizCard", col, theme, DesktopUiTheme.BorderCyan, spacing: 2f, padH: 8, padV: 4, raycastTarget: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(quizCard.gameObject).preferredHeight = 166f;

            RectTransform quizHdr = DesktopUiTheme.CreateRow("QuizHeader", quizCard.transform, 4f, 22f);
            v.QuizScoreText = DesktopUiTheme.CreateText(
                "QuizScore", quizHdr, theme, "Score: 0 / 0", 9.0f, DesktopUiTheme.AccentAmber,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(v.QuizScoreText.gameObject).flexibleWidth = 1f;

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
            UiBuilderPrimitives.ConfigureAutoSize(v.QuizDueBadgeText, 7.4f, 8.6f, truncate: true);
            DesktopUiTheme.StretchFill(v.QuizDueBadgeText.rectTransform, 4f, 1f);

            v.QuizMeButton = DesktopUiTheme.CreateButton("QuizMeBtn", quizHdr, theme, "Quiz Me", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.0f, 56f, 20f, pill: true, out _);
            v.QuizRevealButton = DesktopUiTheme.CreateButton("QuizRevealBtn", quizHdr, theme, "Reveal", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.0f, 48f, 20f, pill: true, out _);

            v.QuizQuestionText = UiBuilderPrimitives.CreateWrappedText(
                "QuizQuestionText", quizCard.transform, theme,
                "Click Quiz Me to generate a study flashcard from your indexed docs.",
                9.5f, DesktopUiTheme.TextPrimary, alignment: TextAlignmentOptions.TopLeft);
            UiBuilderPrimitives.ConfigureAutoSize(v.QuizQuestionText, 8.2f, 9.5f, truncate: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(v.QuizQuestionText.gameObject).preferredHeight = 32f;

            var optCol = DesktopUiTheme.CreateColumn("QuizOptionsGrid", quizCard.transform, 2f);
            optCol.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
            string[] prefixes = { "A", "B", "C", "D" };
            for (int row = 0; row < 2; row++)
            {
                RectTransform optRow = DesktopUiTheme.CreateRow($"QuizOptRow_{row}", optCol, 4f, 20f);
                for (int c = 0; c < 2; c++)
                {
                    int idx = row * 2 + c;
                    Button optBtn = UiBuilderPrimitives.CreateFlexButton(
                        $"QuizOptBtn_{prefixes[idx]}", optRow, theme, $"{prefixes[idx]}: ...",
                        DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.6f, 20f, out TextMeshProUGUI optLbl);
                    v.QuizOptionButtons.Add(optBtn);
                    v.QuizOptionLabels.Add(optLbl);
                }
            }
            v.QuizOptionsGridRoot = optCol.gameObject;
            v.QuizOptionsGridRoot.SetActive(false);

            RectTransform fsrsRow = DesktopUiTheme.CreateRow("QuizFsrsRow", quizCard.transform, 4f, 23f);
            v.QuizRateAgainButton = UiBuilderPrimitives.CreateFlexButton("QuizRateAgainBtn", fsrsRow, theme, "Again", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9.0f, 22f);
            v.QuizRateHardButton = UiBuilderPrimitives.CreateFlexButton("QuizRateHardBtn", fsrsRow, theme, "Hard", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.0f, 22f);
            v.QuizRateGoodButton = UiBuilderPrimitives.CreateFlexButton("QuizRateGoodBtn", fsrsRow, theme, "Good", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.0f, 22f);
            v.QuizRateEasyButton = UiBuilderPrimitives.CreateFlexButton("QuizRateEasyBtn", fsrsRow, theme, "Easy", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.0f, 22f);
            v.QuizReviewAgainButton = v.QuizRateAgainButton;
            v.QuizGotItButton = v.QuizRateGoodButton;

            v.QuizAnswerText = UiBuilderPrimitives.CreateWrappedText(
                "QuizAnswerText", quizCard.transform, theme, string.Empty,
                9.2f, DesktopUiTheme.AccentEmerald, FontStyles.Bold, TextAlignmentOptions.TopLeft);
            UiBuilderPrimitives.ConfigureAutoSize(v.QuizAnswerText, 8.0f, 9.2f, truncate: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(v.QuizAnswerText.gameObject).preferredHeight = 22f;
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

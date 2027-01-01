using System.Collections.Generic;
using JoyfulPascal.Desktop.Creative;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Nested UI view bindings for Roadmap #19 (C8) Living Memory Scrapbook &amp; Anniversary Episodes,
    /// mounted inside Creative Studio Tab 2 (Diary | Scrapbook &amp; Anniversaries) without expanding DesktopUiView.cs.
    /// </summary>
    public sealed class ScrapbookUiView
    {
        public Button ModeDiaryButton;
        public Button ModeScrapbookButton;
        public GameObject PhotoDiarySubBodyRoot;
        public GameObject ScrapbookSubBodyRoot;

        public TextMeshProUGUI StatsSummaryText;
        public Button AutoCurateDraftButton;
        public readonly Dictionary<string, Button> EpisodeButtons = new Dictionary<string, Button>();
        public readonly Dictionary<string, TextMeshProUGUI> EpisodeLabels = new Dictionary<string, TextMeshProUGUI>();

        public TextMeshProUGUI PreviewHeaderText;
        public TMP_InputField PreviewTitleInput;
        public TMP_InputField PreviewSummaryInput;
        public TextMeshProUGUI PreviewCitationsText;
        public Button PreviewSaveApproveButton;
        public Button PreviewFrameWallButton;
        public Button PreviewRedactButton;
        public Button PreviewDeleteButton;
        public Button PreviewPlayFinaleButton;

        public TextMeshProUGUI StatusText;
        public RectTransform TimelineListContent;
        public Button MemoryMapJumpButton;
    }

    /// <summary>
    /// Builds the modular Living Memory Scrapbook &amp; Anniversary Episodes sub-panel inside
    /// Creative Studio Tab 2 with a vertical ScrollRect so Studio (428x476) &amp; Overlay (412x444) never overflow.
    /// </summary>
    internal static class StudioScrapbookBuilder
    {
        internal static ScrapbookUiView BuildModeSwitcher(
            Transform tabPhotoRoot,
            DesktopUiThemeResources theme,
            out RectTransform diarySubBodyRoot)
        {
            var sv = new ScrapbookUiView();

            UiBuilderPrimitives.CreateTwoModeSwitcher(
                "TabPhotoModeSwitcher", tabPhotoRoot, theme,
                "ModeDiaryBtn", "4K Photo Diary",
                "ModeScrapbookBtn", "Scrapbook & Anniversaries",
                DesktopUiTheme.AccentAmber, 24f, 24f, 9.5f,
                out sv.ModeDiaryButton, out sv.ModeScrapbookButton,
                leftFlex: 1f, rightFlex: 1.15f);

            diarySubBodyRoot = DesktopUiTheme.CreateColumn("PhotoDiarySubBody", tabPhotoRoot, 4f);
            UiBuilderPrimitives.GetOrAddLayoutElement(diarySubBodyRoot.gameObject).flexibleHeight = 1f;
            sv.PhotoDiarySubBodyRoot = diarySubBodyRoot.gameObject;
            return sv;
        }

        internal static void BuildScrapbookSubBody(
            Transform tabPhotoRoot,
            DesktopUiThemeResources theme,
            ScrapbookUiView sv)
        {
            ScrollRect outerScroll = DesktopUiTheme.CreateScrollView(
                "ScrapbookSubScroll", tabPhotoRoot, theme, new Color(0f, 0f, 0f, 0f), out RectTransform content);
            UiBuilderPrimitives.GetOrAddLayoutElement(outerScroll.gameObject).flexibleHeight = 1f;
            Image scrollBg = outerScroll.GetComponent<Image>();
            if (scrollBg != null) scrollBg.color = new Color(0f, 0f, 0f, 0f);

            Image statsCard = UiBuilderPrimitives.CreateFeatureCard(
                "ScrapbookStatsCard", content, theme, DesktopUiTheme.AccentAmber,
                bgColor: new Color(0.10f, 0.14f, 0.24f, 0.94f));
            UiBuilderPrimitives.CreateHeaderActionRow(
                "ScrapbookStatsTop", statsCard.transform, theme,
                "ScrapbookHdr", "Living Memory Scrapbook", DesktopUiTheme.AccentAmber,
                "AutoCurateDraftBtn", "+ Curate Draft", DesktopUiTheme.AccentEmerald, 92f,
                out sv.AutoCurateDraftButton, out _,
                rowSpacing: 4f, rowHeight: 22f, titleFontSize: 10.5f, buttonFontSize: 9f,
                buttonBgColor: DesktopUiTheme.ButtonActiveBg);
            sv.StatsSummaryText = UiBuilderPrimitives.CreateWrappedText(
                "ScrapbookStatsSummary", statsCard.transform, theme,
                "Day 1 • 0h focused • 0 chapters • 0 redacted", 8.8f, DesktopUiTheme.TextPrimary);

            Image epCard = UiBuilderPrimitives.CreateFeatureCard(
                "AnniversaryEpisodesCard", content, theme, DesktopUiTheme.BorderSubtle);
            UiBuilderPrimitives.CreateSectionHeader(
                "AnnivHdr", epCard.transform, theme, "3D Anniversary Episodes (Voiced Season Finale)", DesktopUiTheme.AccentCyan, 9.5f);

            (string id, string label)[] episodes =
            {
                (LivingScrapbookService.EpisodeFirstWeekId, "First Week"),
                (LivingScrapbookService.Episode30DayStreakId, "30-Day Lantern"),
                (LivingScrapbookService.Episode100FocusHoursId, "100h Archive"),
                (LivingScrapbookService.EpisodeSeasonFinaleId, "Season Finale")
            };
            sv.EpisodeButtons.Clear();
            sv.EpisodeLabels.Clear();
            for (int r = 0; r < 2; r++)
            {
                RectTransform row = DesktopUiTheme.CreateRow($"AnnivRow_{r}", epCard.transform, 4f, 26f);
                for (int c = 0; c < 2; c++)
                {
                    int idx = r * 2 + c;
                    string epId = episodes[idx].id;
                    sv.EpisodeButtons[epId] = UiBuilderPrimitives.CreateFlexButton(
                        $"AnnivBtn_{epId}", row, theme, episodes[idx].label,
                        DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.8f, 25f, out TextMeshProUGUI lbl);
                    sv.EpisodeLabels[epId] = lbl;
                }
            }

            Image previewCard = UiBuilderPrimitives.CreateFeatureCard(
                "ScrapbookPreviewCard", content, theme, DesktopUiTheme.BorderSubtle);
            sv.PreviewHeaderText = UiBuilderPrimitives.CreateSectionHeader(
                "PreviewHdr", previewCard.transform, theme, "Editable Chapter Preview (Review Before Playing)", DesktopUiTheme.AccentRose, 9.5f);

            sv.PreviewTitleInput = DesktopUiTheme.CreateInputField("PreviewTitleInput", previewCard.transform, theme, "Chapter title...", 9.5f, false, 24f);
            if (sv.PreviewTitleInput != null) sv.PreviewTitleInput.characterLimit = 96;
            sv.PreviewSummaryInput = DesktopUiTheme.CreateInputField("PreviewSummaryInput", previewCard.transform, theme, "Edit chapter memory summary or remove private details...", 9.2f, false, 30f);
            if (sv.PreviewSummaryInput != null) sv.PreviewSummaryInput.characterLimit = 360;
            sv.PreviewCitationsText = UiBuilderPrimitives.CreateWrappedText(
                "PreviewCitations", previewCard.transform, theme, "Sources: Mind Map • Photo Diary • Focus Heatmap", 8.5f, DesktopUiTheme.TextMuted);

            RectTransform actRow1 = DesktopUiTheme.CreateRow("PreviewActions1", previewCard.transform, 4f, 24f);
            sv.PreviewSaveApproveButton = UiBuilderPrimitives.CreateFlexButton("PreviewSaveApproveBtn", actRow1, theme, "Save & Approve", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 8.8f, 23f, 1.1f);
            sv.PreviewFrameWallButton = UiBuilderPrimitives.CreateFlexButton("PreviewFrameWallBtn", actRow1, theme, "Frame on Wall", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.8f, 23f, 1f);
            sv.PreviewPlayFinaleButton = UiBuilderPrimitives.CreateFlexButton("PreviewPlayBtn", actRow1, theme, "Play Finale", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 8.8f, 23f, 0.9f);

            RectTransform actRow2 = DesktopUiTheme.CreateRow("PreviewActions2", previewCard.transform, 4f, 22f);
            sv.PreviewRedactButton = UiBuilderPrimitives.CreateFlexButton("PreviewRedactBtn", actRow2, theme, "1-Click Redact Memories", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 8.6f, 22f, 1.3f);
            sv.PreviewDeleteButton = UiBuilderPrimitives.CreateFlexButton("PreviewDeleteBtn", actRow2, theme, "Delete Chapter", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 8.6f, 22f, 0.9f);

            sv.StatusText = UiBuilderPrimitives.CreateWrappedText(
                "ScrapbookStatusText", content, theme,
                "Privacy-first: Redacted memories are permanently excluded from episodes & LAN sync.", 8.5f, DesktopUiTheme.TextMuted);

            UiBuilderPrimitives.CreateSectionHeader("TimelineHdr", content, theme, "Scrapbook Chapters", DesktopUiTheme.AccentCyan, 9.5f);
            sv.TimelineListContent = DesktopUiTheme.CreateColumn("ScrapbookTimelineList", content, 4f);

            outerScroll.gameObject.SetActive(false);
            sv.ScrapbookSubBodyRoot = outerScroll.gameObject;
        }
    }
}

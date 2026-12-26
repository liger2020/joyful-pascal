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

            RectTransform switchRow = DesktopUiTheme.CreateRow("TabPhotoModeSwitcher", tabPhotoRoot, 4f, 24f);
            sv.ModeDiaryButton = DesktopUiTheme.CreateButton(
                "ModeDiaryBtn", switchRow, theme, "4K Photo Diary",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.5f, null, 24f, pill: true, out _);
            sv.ModeDiaryButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            sv.ModeScrapbookButton = DesktopUiTheme.CreateButton(
                "ModeScrapbookBtn", switchRow, theme, "Scrapbook & Anniversaries",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.5f, null, 24f, pill: true, out _);
            sv.ModeScrapbookButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.15f;

            diarySubBodyRoot = DesktopUiTheme.CreateColumn("PhotoDiarySubBody", tabPhotoRoot, 4f);
            diarySubBodyRoot.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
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
            outerScroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            Image scrollBg = outerScroll.GetComponent<Image>();
            if (scrollBg != null) scrollBg.color = new Color(0f, 0f, 0f, 0f);

            // 1. Summary banner + Auto-Curate Draft action
            Image statsCard = DesktopUiTheme.CreatePanel(
                "ScrapbookStatsCard", content, theme.RoundedPanelSprite,
                new Color(0.10f, 0.14f, 0.24f, 0.94f), theme.RoundedBorderSprite, DesktopUiTheme.AccentAmber, raycastTarget: false);
            var statsVlg = statsCard.gameObject.AddComponent<VerticalLayoutGroup>();
            statsVlg.padding = new RectOffset(8, 8, 6, 6);
            statsVlg.spacing = 4f;
            statsVlg.childControlWidth = true;
            statsVlg.childControlHeight = true;
            statsVlg.childForceExpandWidth = true;
            statsVlg.childForceExpandHeight = false;

            RectTransform topBar = DesktopUiTheme.CreateRow("ScrapbookStatsTop", statsCard.transform, 4f, 22f);
            TextMeshProUGUI hdr = DesktopUiTheme.CreateText(
                "ScrapbookHdr", topBar, theme, "Living Memory Scrapbook", 10.5f,
                DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            hdr.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            sv.AutoCurateDraftButton = DesktopUiTheme.CreateButton(
                "AutoCurateDraftBtn", topBar, theme, "+ Curate Draft",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9f, 92f, 22f, pill: true, out _);

            sv.StatsSummaryText = DesktopUiTheme.CreateText(
                "ScrapbookStatsSummary", statsCard.transform, theme,
                "Day 1 • 0h focused • 0 chapters • 0 redacted", 8.8f,
                DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, wrap: true);

            // 2. Anniversary Episodes Launch Grid (2x2)
            Image epCard = DesktopUiTheme.CreatePanel(
                "AnniversaryEpisodesCard", content, theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            var epVlg = epCard.gameObject.AddComponent<VerticalLayoutGroup>();
            epVlg.padding = new RectOffset(8, 8, 6, 6);
            epVlg.spacing = 4f;
            epVlg.childControlWidth = true;
            epVlg.childControlHeight = true;
            epVlg.childForceExpandWidth = true;
            epVlg.childForceExpandHeight = false;

            DesktopUiTheme.CreateText(
                "AnnivHdr", epCard.transform, theme, "3D Anniversary Episodes (Voiced Season Finale)",
                9.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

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
                    Button btn = DesktopUiTheme.CreateButton(
                        $"AnnivBtn_{epId}", row, theme, episodes[idx].label,
                        DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.8f, null, 25f, pill: true, out TextMeshProUGUI lbl);
                    btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    sv.EpisodeButtons[epId] = btn;
                    sv.EpisodeLabels[epId] = lbl;
                }
            }

            // 3. Editable Chapter Preview & Redaction Card
            Image previewCard = DesktopUiTheme.CreatePanel(
                "ScrapbookPreviewCard", content, theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            var prevVlg = previewCard.gameObject.AddComponent<VerticalLayoutGroup>();
            prevVlg.padding = new RectOffset(8, 8, 6, 6);
            prevVlg.spacing = 4f;
            prevVlg.childControlWidth = true;
            prevVlg.childControlHeight = true;
            prevVlg.childForceExpandWidth = true;
            prevVlg.childForceExpandHeight = false;

            sv.PreviewHeaderText = DesktopUiTheme.CreateText(
                "PreviewHdr", previewCard.transform, theme, "Editable Chapter Preview (Review Before Playing)",
                9.5f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

            sv.PreviewTitleInput = DesktopUiTheme.CreateInputField(
                "PreviewTitleInput", previewCard.transform, theme, "Chapter title...", 9.5f, false, 24f);
            if (sv.PreviewTitleInput != null) sv.PreviewTitleInput.characterLimit = 96;
            sv.PreviewSummaryInput = DesktopUiTheme.CreateInputField(
                "PreviewSummaryInput", previewCard.transform, theme, "Edit chapter memory summary or remove private details...", 9.2f, false, 30f);
            if (sv.PreviewSummaryInput != null) sv.PreviewSummaryInput.characterLimit = 360;
            sv.PreviewCitationsText = DesktopUiTheme.CreateText(
                "PreviewCitations", previewCard.transform, theme, "Sources: Mind Map • Photo Diary • Focus Heatmap",
                8.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, wrap: true);

            RectTransform actRow1 = DesktopUiTheme.CreateRow("PreviewActions1", previewCard.transform, 4f, 24f);
            sv.PreviewSaveApproveButton = DesktopUiTheme.CreateButton(
                "PreviewSaveApproveBtn", actRow1, theme, "Save & Approve",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 8.8f, null, 23f, pill: true, out _);
            sv.PreviewSaveApproveButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.1f;

            sv.PreviewFrameWallButton = DesktopUiTheme.CreateButton(
                "PreviewFrameWallBtn", actRow1, theme, "Frame on Wall",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.8f, null, 23f, pill: true, out _);
            sv.PreviewFrameWallButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            sv.PreviewPlayFinaleButton = DesktopUiTheme.CreateButton(
                "PreviewPlayBtn", actRow1, theme, "Play Finale",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 8.8f, null, 23f, pill: true, out _);
            sv.PreviewPlayFinaleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.9f;

            RectTransform actRow2 = DesktopUiTheme.CreateRow("PreviewActions2", previewCard.transform, 4f, 22f);
            sv.PreviewRedactButton = DesktopUiTheme.CreateButton(
                "PreviewRedactBtn", actRow2, theme, "1-Click Redact Memories",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 8.6f, null, 22f, pill: true, out _);
            sv.PreviewRedactButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.3f;

            sv.PreviewDeleteButton = DesktopUiTheme.CreateButton(
                "PreviewDeleteBtn", actRow2, theme, "Delete Chapter",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 8.6f, null, 22f, pill: true, out _);
            sv.PreviewDeleteButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.9f;

            sv.StatusText = DesktopUiTheme.CreateText(
                "ScrapbookStatusText", content, theme,
                "Privacy-first: Redacted memories are permanently excluded from episodes & LAN sync.",
                8.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, wrap: true);

            // 4. Chronological Timeline Cards container
            DesktopUiTheme.CreateText(
                "TimelineHdr", content, theme, "Scrapbook Chapters",
                9.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

            RectTransform timelineCol = DesktopUiTheme.CreateColumn("ScrapbookTimelineList", content, 4f);
            sv.TimelineListContent = timelineCol;

            outerScroll.gameObject.SetActive(false);
            sv.ScrapbookSubBodyRoot = outerScroll.gameObject;
        }
    }
}

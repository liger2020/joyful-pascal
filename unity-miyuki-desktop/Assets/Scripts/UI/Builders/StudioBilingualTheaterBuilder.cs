using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    public sealed class BilingualTheaterUiView
    {
        public GameObject TabBodyRoot;
        public Button ModeRoleplayButton;
        public Button ModeLyricButton;
        public Button CycleScenarioButton;
        public TextMeshProUGUI CycleScenarioLabel;

        public TextMeshProUGUI TurnHeaderText;
        public TextMeshProUGUI KanjiText;
        public TextMeshProUGUI FuriganaText;
        public TextMeshProUGUI RomajiAndRibbonText;
        public TextMeshProUGUI EnglishGlossText;

        public readonly Dictionary<float, Button> SpeedButtons = new Dictionary<float, Button>();
        public Button ListenButton;
        public Button SlowReplayButton;
        public Button ShadowMicButton;
        public Button NextTurnButton;

        public Button ToggleFuriganaButton;
        public TextMeshProUGUI ToggleFuriganaLabel;
        public Button ToggleRomajiButton;
        public TextMeshProUGUI ToggleRomajiLabel;
        public Button ToggleHoloChalkButton;
        public TextMeshProUGUI ToggleHoloChalkLabel;

        public TextMeshProUGUI ScoreSummaryText;
        public TextMeshProUGUI CoachingAndEchoText;
        public Button ExportFsrsButton;
        public Button DrillDueButton;
    }

    /// <summary>
    /// Builds Tab 4 ("Theater") inside WatchAlongAndRagModal for Feature #20 (C9) Bilingual EN-JA
    /// Roleplay &amp; Lyric-Shadowing Theater, using NotoSansJP-SDF for crisp Kanji + Furigana display.
    /// Zero Win32 P/Invoke, fits cleanly inside 412x496 at 1280x720.
    /// </summary>
    internal static class StudioBilingualTheaterBuilder
    {
        private static LayoutElement GetOrAddLe(GameObject go) =>
            go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();

        internal static void BuildTheaterTab(
            Transform modalParent,
            DesktopUiThemeResources theme,
            WatchAlongRagModalView modalView)
        {
            if (modalParent == null || theme == null || modalView == null) return;

            var ui = new BilingualTheaterUiView();
            RectTransform col = DesktopUiTheme.CreateColumn("TabTheaterBody", modalParent, 4f);
            GetOrAddLe(col.gameObject).flexibleHeight = 1f;
            ui.TabBodyRoot = col.gameObject;
            modalView.TabTheaterBody = col.gameObject;
            modalView.TheaterView = ui;

            // Mode & Scenario switcher row
            RectTransform modeRow = DesktopUiTheme.CreateRow("TheaterModeRow", col, 4f, 22f);
            ui.ModeRoleplayButton = DesktopUiTheme.CreateButton(
                "TheaterModeRoleplayBtn", modeRow, theme, "EN-JA Roleplay",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.2f, null, 21f, pill: true, out _);
            GetOrAddLe(ui.ModeRoleplayButton.gameObject).flexibleWidth = 1f;

            ui.ModeLyricButton = DesktopUiTheme.CreateButton(
                "TheaterModeLyricBtn", modeRow, theme, "U9 Lyric Shadow",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.2f, null, 21f, pill: true, out _);
            GetOrAddLe(ui.ModeLyricButton.gameObject).flexibleWidth = 1f;

            ui.CycleScenarioButton = DesktopUiTheme.CreateButton(
                "TheaterScenarioCycleBtn", col, theme, "Scene: Cozy Shibuya Cafe Order (N5)  >",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.2f, null, 22f, pill: true, out ui.CycleScenarioLabel);
            GetOrAddLe(ui.CycleScenarioButton.gameObject).preferredHeight = 22f;

            // Bilingual Script Card (NotoSansJP-SDF Kanji + Furigana + Romaji + [H/L] Pitch Ribbon + EN Gloss)
            Image scriptCard = DesktopUiTheme.CreatePanel(
                "TheaterScriptCard", col,
                theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: false);
            var scriptVlg = scriptCard.gameObject.AddComponent<VerticalLayoutGroup>();
            scriptVlg.padding = new RectOffset(8, 8, 6, 6);
            scriptVlg.spacing = 3f;
            scriptVlg.childForceExpandWidth = true;
            scriptVlg.childForceExpandHeight = false;
            scriptVlg.childControlWidth = true;
            scriptVlg.childControlHeight = true;
            GetOrAddLe(scriptCard.gameObject).minHeight = 128f;

            ui.TurnHeaderText = DesktopUiTheme.CreateText(
                "TheaterTurnHdr", scriptCard.transform, theme,
                "TURN 1/4 · Miyuki (Barista) · N5 · Nakadaka",
                8.8f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            ui.TurnHeaderText.overflowMode = TextOverflowModes.Truncate;
            GetOrAddLe(ui.TurnHeaderText.gameObject).preferredHeight = 14f;

            ui.FuriganaText = DesktopUiTheme.CreateText(
                "TheaterFurigana", scriptCard.transform, theme,
                "いらっしゃいませ！ごちゅうもんは？",
                9.2f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
            if (theme.JapaneseSdfFont != null) ui.FuriganaText.font = theme.JapaneseSdfFont;
            ui.FuriganaText.overflowMode = TextOverflowModes.Truncate;
            GetOrAddLe(ui.FuriganaText.gameObject).preferredHeight = 16f;

            ui.KanjiText = DesktopUiTheme.CreateText(
                "TheaterKanji", scriptCard.transform, theme,
                "いらっしゃいませ！ご注文は？",
                13.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: true);
            if (theme.JapaneseSdfFont != null) ui.KanjiText.font = theme.JapaneseSdfFont;
            ui.KanjiText.overflowMode = TextOverflowModes.Truncate;
            GetOrAddLe(ui.KanjiText.gameObject).preferredHeight = 24f;

            ui.RomajiAndRibbonText = DesktopUiTheme.CreateText(
                "TheaterRomajiRibbon", scriptCard.transform, theme,
                "Irasshaimase!  [L-H-H-H-L]",
                9.2f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: true);
            ui.RomajiAndRibbonText.overflowMode = TextOverflowModes.Truncate;
            GetOrAddLe(ui.RomajiAndRibbonText.gameObject).preferredHeight = 26f;

            ui.EnglishGlossText = DesktopUiTheme.CreateText(
                "TheaterEnglishGloss", scriptCard.transform, theme,
                "EN: Welcome in! What would you like to order?",
                9.2f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Italic, wrap: true);
            ui.EnglishGlossText.overflowMode = TextOverflowModes.Truncate;
            GetOrAddLe(ui.EnglishGlossText.gameObject).preferredHeight = 26f;

            // Speed pills (0.65x slow-replay exaggerated U8 articulation -> 1.00x natural)
            RectTransform speedRow = DesktopUiTheme.CreateRow("TheaterSpeedRow", col, 4f, 22f);
            TextMeshProUGUI spdLbl = DesktopUiTheme.CreateText(
                "TheaterSpeedLbl", speedRow, theme, "Speed:", 9.0f, DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            GetOrAddLe(spdLbl.gameObject).preferredWidth = 42f;
            float[] speeds = { 0.65f, 0.75f, 0.85f, 1.00f };
            for (int i = 0; i < speeds.Length; i++)
            {
                float sp = speeds[i];
                string lbl = sp < 0.70f ? "0.65x" : (sp < 0.80f ? "0.75x" : (sp < 0.90f ? "0.85x" : "1.0x"));
                Button b = DesktopUiTheme.CreateButton(
                    $"TheaterSpeed_{lbl}", speedRow, theme, lbl,
                    sp >= 0.95f ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    sp >= 0.95f ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary,
                    8.8f, null, 21f, pill: true, out _);
                GetOrAddLe(b.gameObject).flexibleWidth = 1f;
                ui.SpeedButtons[sp] = b;
            }

            // Transport / Shadowing Action Row
            RectTransform actRow = DesktopUiTheme.CreateRow("TheaterActionRow", col, 4f, 25f);
            ui.ListenButton = DesktopUiTheme.CreateButton(
                "TheaterListenBtn", actRow, theme, "Listen",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.2f, null, 24f, pill: true, out _);
            GetOrAddLe(ui.ListenButton.gameObject).flexibleWidth = 1f;

            ui.SlowReplayButton = DesktopUiTheme.CreateButton(
                "TheaterSlowReplayBtn", actRow, theme, "Slow 0.65x",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.0f, null, 24f, pill: true, out _);
            GetOrAddLe(ui.SlowReplayButton.gameObject).flexibleWidth = 1.1f;

            ui.ShadowMicButton = DesktopUiTheme.CreateButton(
                "TheaterShadowMicBtn", actRow, theme, "Shadow Mic",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.0f, null, 24f, pill: true, out _);
            GetOrAddLe(ui.ShadowMicButton.gameObject).flexibleWidth = 1.15f;

            ui.NextTurnButton = DesktopUiTheme.CreateButton(
                "TheaterNextTurnBtn", actRow, theme, "Next >",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.0f, null, 24f, pill: true, out _);
            GetOrAddLe(ui.NextTurnButton.gameObject).flexibleWidth = 0.85f;

            // Display Toggles Row
            RectTransform togRow = DesktopUiTheme.CreateRow("TheaterToggleRow", col, 4f, 22f);
            ui.ToggleFuriganaButton = DesktopUiTheme.CreateButton(
                "TheaterTogFuriganaBtn", togRow, theme, "Furigana: On",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 8.6f, null, 21f, pill: true, out ui.ToggleFuriganaLabel);
            GetOrAddLe(ui.ToggleFuriganaButton.gameObject).flexibleWidth = 1f;

            ui.ToggleRomajiButton = DesktopUiTheme.CreateButton(
                "TheaterTogRomajiBtn", togRow, theme, "Romaji: On",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 8.6f, null, 21f, pill: true, out ui.ToggleRomajiLabel);
            GetOrAddLe(ui.ToggleRomajiButton.gameObject).flexibleWidth = 1f;

            ui.ToggleHoloChalkButton = DesktopUiTheme.CreateButton(
                "TheaterTogChalkBtn", togRow, theme, "3D Chalk: On",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 8.6f, null, 21f, pill: true, out ui.ToggleHoloChalkLabel);
            GetOrAddLe(ui.ToggleHoloChalkButton.gameObject).flexibleWidth = 1f;

            // Score, Coaching & Headphone Echo Advisory Card
            Image scoreCard = DesktopUiTheme.CreatePanel(
                "TheaterScoreCard", col,
                theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            var scoreVlg = scoreCard.gameObject.AddComponent<VerticalLayoutGroup>();
            scoreVlg.padding = new RectOffset(8, 8, 5, 5);
            scoreVlg.spacing = 2f;
            scoreVlg.childForceExpandWidth = true;
            scoreVlg.childForceExpandHeight = false;
            scoreVlg.childControlWidth = true;
            scoreVlg.childControlHeight = true;

            ui.ScoreSummaryText = DesktopUiTheme.CreateText(
                "TheaterScoreSummary", scoreCard.transform, theme,
                "Pitch Accent & Timing: Ready (RAM-Only F0 Tracking)",
                8.8f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            ui.ScoreSummaryText.overflowMode = TextOverflowModes.Truncate;
            GetOrAddLe(ui.ScoreSummaryText.gameObject).preferredHeight = 14f;

            ui.CoachingAndEchoText = DesktopUiTheme.CreateText(
                "TheaterCoachingEcho", scoreCard.transform, theme,
                "Tap Listen or Slow 0.65x, then Shadow Mic. Tricky phrases sync to Android FSRS.",
                8.4f, DesktopUiTheme.TextMuted, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            ui.CoachingAndEchoText.overflowMode = TextOverflowModes.Ellipsis;
            GetOrAddLe(ui.CoachingAndEchoText.gameObject).preferredHeight = 46f;

            // FSRS Export & Drill Row
            RectTransform fsrsRow = DesktopUiTheme.CreateRow("TheaterFsrsRow", col, 5f, 24f);
            ui.ExportFsrsButton = DesktopUiTheme.CreateButton(
                "TheaterExportFsrsBtn", fsrsRow, theme, "+ Export to FSRS (PC <-> Android)",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 8.8f, null, 23f, pill: true, out _);
            GetOrAddLe(ui.ExportFsrsButton.gameObject).flexibleWidth = 1.4f;

            ui.DrillDueButton = DesktopUiTheme.CreateButton(
                "TheaterDrillDueBtn", fsrsRow, theme, "Drill Due",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 8.8f, null, 23f, pill: true, out _);
            GetOrAddLe(ui.DrillDueButton.gameObject).flexibleWidth = 0.7f;

            col.gameObject.SetActive(false);
        }
    }
}

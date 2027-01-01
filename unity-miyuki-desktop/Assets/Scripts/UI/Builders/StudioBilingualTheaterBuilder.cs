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
    /// Zero native interop, fits cleanly inside 412x496 at 1280x720.
    /// </summary>
    internal static class StudioBilingualTheaterBuilder
    {
        private static readonly (float speed, string label)[] SpeedEntries =
        {
            (0.65f, "0.65x"), (0.75f, "0.75x"), (0.85f, "0.85x"), (1.00f, "1.0x")
        };

        internal static void BuildTheaterTab(
            Transform modalParent,
            DesktopUiThemeResources theme,
            WatchAlongRagModalView modalView)
        {
            if (modalParent == null || theme == null || modalView == null) return;

            var ui = new BilingualTheaterUiView();
            RectTransform col = DesktopUiTheme.CreateColumn("TabTheaterBody", modalParent, 4f);
            UiBuilderPrimitives.GetOrAddLayoutElement(col.gameObject).flexibleHeight = 1f;
            ui.TabBodyRoot = col.gameObject;
            modalView.TabTheaterBody = col.gameObject;
            modalView.TheaterView = ui;

            UiBuilderPrimitives.CreateTwoModeSwitcher(
                "TheaterModeRow", col, theme,
                "TheaterModeRoleplayBtn", "EN-JA Roleplay",
                "TheaterModeLyricBtn", "U9 Lyric Shadow",
                DesktopUiTheme.TextPrimary, 22f, 21f, 9.2f,
                out ui.ModeRoleplayButton, out ui.ModeLyricButton);

            ui.CycleScenarioButton = DesktopUiTheme.CreateButton(
                "TheaterScenarioCycleBtn", col, theme, "Scene: Cozy Shibuya Cafe Order (N5)  >",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.2f, null, 22f, pill: true, out ui.CycleScenarioLabel);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.CycleScenarioButton.gameObject).preferredHeight = 22f;

            Image scriptCard = UiBuilderPrimitives.CreateFeatureCard("TheaterScriptCard", col, theme, DesktopUiTheme.BorderCyan, spacing: 3f);
            UiBuilderPrimitives.GetOrAddLayoutElement(scriptCard.gameObject).minHeight = 128f;

            ui.TurnHeaderText = AddScriptLine("TheaterTurnHdr", scriptCard.transform, theme, "TURN 1/4 · Miyuki (Barista) · N5 · Nakadaka", 8.8f, DesktopUiTheme.AccentRose, FontStyles.Bold, false, 14f);
            ui.FuriganaText = AddScriptLine("TheaterFurigana", scriptCard.transform, theme, "いらっしゃいませ！ごちゅうもんは？", 9.2f, DesktopUiTheme.AccentCyan, FontStyles.Normal, true, 16f, useJpFont: true);
            ui.KanjiText = AddScriptLine("TheaterKanji", scriptCard.transform, theme, "いらっしゃいませ！ご注文は？", 13.5f, DesktopUiTheme.TextPrimary, FontStyles.Bold, true, 24f, useJpFont: true);
            ui.RomajiAndRibbonText = AddScriptLine("TheaterRomajiRibbon", scriptCard.transform, theme, "Irasshaimase!  [L-H-H-H-L]", 9.2f, DesktopUiTheme.AccentAmber, FontStyles.Bold, true, 26f);
            ui.EnglishGlossText = AddScriptLine("TheaterEnglishGloss", scriptCard.transform, theme, "EN: Welcome in! What would you like to order?", 9.2f, DesktopUiTheme.TextMuted, FontStyles.Italic, true, 26f);

            RectTransform speedRow = DesktopUiTheme.CreateRow("TheaterSpeedRow", col, 4f, 22f);
            TextMeshProUGUI spdLbl = UiBuilderPrimitives.CreateSectionHeader("TheaterSpeedLbl", speedRow, theme, "Speed:", DesktopUiTheme.TextMuted, 9.0f);
            UiBuilderPrimitives.GetOrAddLayoutElement(spdLbl.gameObject).preferredWidth = 42f;
            for (int i = 0; i < SpeedEntries.Length; i++)
            {
                (float sp, string lbl) = SpeedEntries[i];
                bool isDefault = sp >= 0.95f;
                ui.SpeedButtons[sp] = UiBuilderPrimitives.CreateFlexButton(
                    $"TheaterSpeed_{lbl}", speedRow, theme, lbl,
                    isDefault ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    isDefault ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary, 8.8f, 21f);
            }

            RectTransform actRow = DesktopUiTheme.CreateRow("TheaterActionRow", col, 4f, 25f);
            ui.ListenButton = UiBuilderPrimitives.CreateFlexButton("TheaterListenBtn", actRow, theme, "Listen", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.2f, 24f, 1f);
            ui.SlowReplayButton = UiBuilderPrimitives.CreateFlexButton("TheaterSlowReplayBtn", actRow, theme, "Slow 0.65x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.0f, 24f, 1.1f);
            ui.ShadowMicButton = UiBuilderPrimitives.CreateFlexButton("TheaterShadowMicBtn", actRow, theme, "Shadow Mic", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.0f, 24f, 1.15f);
            ui.NextTurnButton = UiBuilderPrimitives.CreateFlexButton("TheaterNextTurnBtn", actRow, theme, "Next >", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.0f, 24f, 0.85f);

            RectTransform togRow = DesktopUiTheme.CreateRow("TheaterToggleRow", col, 4f, 22f);
            ui.ToggleFuriganaButton = UiBuilderPrimitives.CreateFlexButton("TheaterTogFuriganaBtn", togRow, theme, "Furigana: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 8.6f, 21f, out ui.ToggleFuriganaLabel);
            ui.ToggleRomajiButton = UiBuilderPrimitives.CreateFlexButton("TheaterTogRomajiBtn", togRow, theme, "Romaji: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 8.6f, 21f, out ui.ToggleRomajiLabel);
            ui.ToggleHoloChalkButton = UiBuilderPrimitives.CreateFlexButton("TheaterTogChalkBtn", togRow, theme, "3D Chalk: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 8.6f, 21f, out ui.ToggleHoloChalkLabel);

            Image scoreCard = UiBuilderPrimitives.CreateFeatureCard("TheaterScoreCard", col, theme, DesktopUiTheme.BorderSubtle, spacing: 2f, padH: 8, padV: 5);
            ui.ScoreSummaryText = AddScriptLine("TheaterScoreSummary", scoreCard.transform, theme, "Pitch Accent & Timing: Ready (RAM-Only F0 Tracking)", 8.8f, DesktopUiTheme.AccentCyan, FontStyles.Bold, false, 14f);

            ui.CoachingAndEchoText = UiBuilderPrimitives.CreateWrappedText(
                "TheaterCoachingEcho", scoreCard.transform, theme,
                "Tap Listen or Slow 0.65x, then Shadow Mic. Tricky phrases sync to Android FSRS.",
                8.4f, DesktopUiTheme.TextMuted, alignment: TextAlignmentOptions.TopLeft);
            ui.CoachingAndEchoText.overflowMode = TextOverflowModes.Ellipsis;
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.CoachingAndEchoText.gameObject).preferredHeight = 46f;

            RectTransform fsrsRow = DesktopUiTheme.CreateRow("TheaterFsrsRow", col, 5f, 24f);
            ui.ExportFsrsButton = UiBuilderPrimitives.CreateFlexButton("TheaterExportFsrsBtn", fsrsRow, theme, "+ Export to FSRS (PC <-> Android)", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 8.8f, 23f, 1.4f);
            ui.DrillDueButton = UiBuilderPrimitives.CreateFlexButton("TheaterDrillDueBtn", fsrsRow, theme, "Drill Due", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 8.8f, 23f, 0.7f);

            col.gameObject.SetActive(false);
        }

        private static TextMeshProUGUI AddScriptLine(
            string name, Transform parent, DesktopUiThemeResources theme, string content,
            float fontSize, Color color, FontStyles style, bool wrap, float preferredHeight, bool useJpFont = false)
        {
            TextMeshProUGUI tmp = DesktopUiTheme.CreateText(name, parent, theme, content, fontSize, color, TextAlignmentOptions.MidlineLeft, style, wrap: wrap);
            if (useJpFont && theme.JapaneseSdfFont != null) tmp.font = theme.JapaneseSdfFont;
            tmp.overflowMode = TextOverflowModes.Truncate;
            UiBuilderPrimitives.GetOrAddLayoutElement(tmp.gameObject).preferredHeight = preferredHeight;
            return tmp;
        }
    }
}

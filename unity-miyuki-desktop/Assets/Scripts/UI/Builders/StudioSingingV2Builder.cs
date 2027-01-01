using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Feature #9 (U9) On-Device Neural SVS 2.0,
    /// Sequential Squad Harmony (Solo/Duo/Trio), and opt-in RAM-only Live Vocal Duet Coach.
    /// Attached on <see cref="VisualLabUiView"/> so <see cref="DesktopUiView"/> gains zero lines.
    /// </summary>
    public sealed class SingingV2UiView
    {
        public GameObject SectionRoot;
        public Button ToggleBodyButton;
        public TextMeshProUGUI ToggleBodyLabel;
        public GameObject BodyRoot;

        public TextMeshProUGUI EngineBadgeText;
        public readonly Dictionary<int, Button> VoiceCountButtons = new Dictionary<int, Button>();
        public readonly Dictionary<SingingHarmonyInterval, Button> IntervalButtons = new Dictionary<SingingHarmonyInterval, Button>();
        public readonly Dictionary<SingingTimbrePreset, Button> TimbreButtons = new Dictionary<SingingTimbrePreset, Button>();

        public Toggle DuetCoachToggle;
        public readonly Dictionary<SingingHarmonyInterval, Button> DuetTargetButtons = new Dictionary<SingingHarmonyInterval, Button>();
        public TextMeshProUGUI DuetFeedbackText;

        public TMP_InputField LoopbackUrlInput;
        public Button ApplyLoopbackButton;
        public TextMeshProUGUI LoopbackHintText;
    }

    /// <summary>
    /// Builds the compact collapsible U9 Neural SVS 2.0 &amp; Squad Harmony sub-panel inside
    /// the Singing / Karaoke card of the Playlist modal. Zero native interop; zero duplicate LayoutElements.
    /// </summary>
    internal static class StudioSingingV2Builder
    {
        private static readonly (string label, int voices)[] VoiceEntries =
        {
            ("Solo 1", 1), ("Duo 2", 2), ("Trio 3", 3)
        };

        private static readonly (string label, SingingHarmonyInterval interval)[] IntervalEntries =
        {
            ("3rd", SingingHarmonyInterval.Third),
            ("5th", SingingHarmonyInterval.Fifth),
            ("Oct", SingingHarmonyInterval.Octave)
        };

        private static readonly (string label, SingingTimbrePreset timbre)[] TimbreEntries =
        {
            ("Natural", SingingTimbrePreset.Natural),
            ("Idol", SingingTimbrePreset.IdolBright),
            ("Ballad", SingingTimbrePreset.WarmBallad)
        };

        internal static void BuildSingingV2SubPanel(Transform cardParent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (cardParent == null || theme == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new SingingV2UiView();
            view.VisualLabView.SingingV2View = ui;

            RectTransform section = DesktopUiTheme.CreateColumn("U9SingingV2Section", cardParent, 3f);
            UiBuilderPrimitives.GetOrAddLayoutElement(section.gameObject).flexibleHeight = 0f;
            ui.SectionRoot = section.gameObject;

            ui.EngineBadgeText = UiBuilderPrimitives.CreateHeaderActionRow(
                "Svs2HdrRow", section, theme,
                "Svs2EngineBadge", "SVS 2.0 · Offline (1v · 0 MB VRAM)", DesktopUiTheme.AccentCyan,
                "Svs2ToggleBtn", "[+]", DesktopUiTheme.TextPrimary, 34f,
                out ui.ToggleBodyButton, out ui.ToggleBodyLabel,
                rowSpacing: 4f, rowHeight: 19f, titleFontSize: 8.4f, buttonFontSize: 8.8f, buttonHeight: 18f);

            RectTransform body = DesktopUiTheme.CreateColumn("Svs2Body", section, 3f);
            ui.BodyRoot = body.gameObject;
            body.gameObject.SetActive(false);

            RectTransform harmRow = DesktopUiTheme.CreateRow("Svs2HarmonyRow", body, 3f, 20f);
            UiBuilderPrimitives.PopulateChipRow(
                harmRow, theme, VoiceEntries, "Svs2Voices_", DesktopUiTheme.TextPrimary, 8.4f, 20f, ui.VoiceCountButtons, flexWidth: 1f);
            UiBuilderPrimitives.PopulateChipRow(
                harmRow, theme, IntervalEntries, "Svs2Int_", DesktopUiTheme.AccentAmber, 8.4f, 20f, ui.IntervalButtons, flexWidth: 0.8f);

            RectTransform timbreRow = DesktopUiTheme.CreateRow("Svs2TimbreRow", body, 3f, 20f);
            TextMeshProUGUI timbreLbl = UiBuilderPrimitives.CreateSectionHeader(
                "Svs2TimbreLbl", timbreRow, theme, "Timbre:", DesktopUiTheme.TextMuted, 8.4f);
            UiBuilderPrimitives.GetOrAddLayoutElement(timbreLbl.gameObject).preferredWidth = 44f;
            UiBuilderPrimitives.PopulateChipRow(
                timbreRow, theme, TimbreEntries, "Svs2Timbre_", DesktopUiTheme.TextPrimary, 8.4f, 20f, ui.TimbreButtons);

            RectTransform duetRow = DesktopUiTheme.CreateRow("Svs2DuetRow", body, 4f, 24f);
            ui.DuetCoachToggle = DesktopUiTheme.CreateToggle(
                "Svs2DuetToggle", duetRow, theme, "Live Duet Coach (RAM-only)", 8.6f, false);
            LayoutElement duetToggleLe = UiBuilderPrimitives.GetOrAddLayoutElement(ui.DuetCoachToggle.gameObject);
            duetToggleLe.flexibleWidth = 1f;
            duetToggleLe.minHeight = 22f;
            duetToggleLe.preferredHeight = 22f;

            ui.DuetTargetButtons[SingingHarmonyInterval.Third] = DesktopUiTheme.CreateButton(
                "Svs2DuetTarget_Third", duetRow, theme, "+3rd", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 8.3f, 40f, 19f, true, out _);
            ui.DuetTargetButtons[SingingHarmonyInterval.Fifth] = DesktopUiTheme.CreateButton(
                "Svs2DuetTarget_Fifth", duetRow, theme, "+5th", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 8.3f, 40f, 19f, true, out _);

            ui.DuetFeedbackText = UiBuilderPrimitives.CreateWrappedText(
                "Svs2DuetFeedback", body, theme, "Duet Coach OFF (opt-in · zero audio saved to disk)", 8.2f, DesktopUiTheme.TextMuted);

            RectTransform urlRow = DesktopUiTheme.CreateRow("Svs2LoopbackRow", body, 4f, 22f);
            ui.LoopbackUrlInput = DesktopUiTheme.CreateInputField(
                "Svs2LoopbackInput", urlRow, theme, "Optional 127.0.0.1 SVS endpoint (blank = offline)", 8.4f, false, 22f);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.LoopbackUrlInput.gameObject).flexibleWidth = 1f;
            ui.ApplyLoopbackButton = DesktopUiTheme.CreateButton(
                "Svs2ApplyUrlBtn", urlRow, theme, "Set", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.4f, 40f, 21f, true, out _);

            ui.LoopbackHintText = UiBuilderPrimitives.CreateWrappedText(
                "Svs2LoopbackHint", body, theme,
                "Authorized character voices only (cloning blocked) · 0 MB VRAM offline",
                7.8f, DesktopUiTheme.TextMuted, FontStyles.Italic);
        }
    }
}

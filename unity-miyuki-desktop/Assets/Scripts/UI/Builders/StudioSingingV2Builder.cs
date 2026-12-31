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
    /// the Singing / Karaoke card of the Playlist modal. Zero Win32 P/Invoke; zero duplicate LayoutElements.
    /// </summary>
    internal static class StudioSingingV2Builder
    {
        private static readonly (int voices, string label)[] VoiceEntries =
        {
            (1, "Solo 1"),
            (2, "Duo 2"),
            (3, "Trio 3")
        };

        private static readonly (SingingHarmonyInterval interval, string label)[] IntervalEntries =
        {
            (SingingHarmonyInterval.Third, "3rd"),
            (SingingHarmonyInterval.Fifth, "5th"),
            (SingingHarmonyInterval.Octave, "Oct")
        };

        private static readonly (SingingTimbrePreset timbre, string label)[] TimbreEntries =
        {
            (SingingTimbrePreset.Natural, "Natural"),
            (SingingTimbrePreset.IdolBright, "Idol"),
            (SingingTimbrePreset.WarmBallad, "Ballad")
        };

        private static LayoutElement GetOrAddLayoutElement(GameObject go)
        {
            LayoutElement le = go.GetComponent<LayoutElement>();
            if (le == null)
            {
                le = go.AddComponent<LayoutElement>();
            }
            return le;
        }

        internal static void BuildSingingV2SubPanel(Transform cardParent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (cardParent == null || theme == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new SingingV2UiView();
            view.VisualLabView.SingingV2View = ui;

            var sectionGo = new GameObject("U9SingingV2Section", typeof(RectTransform));
            sectionGo.transform.SetParent(cardParent, false);
            var secVlg = sectionGo.AddComponent<VerticalLayoutGroup>();
            secVlg.spacing = 3f;
            secVlg.childForceExpandWidth = true;
            secVlg.childForceExpandHeight = false;
            secVlg.childControlWidth = true;
            secVlg.childControlHeight = true;
            GetOrAddLayoutElement(sectionGo).flexibleHeight = 0f;
            ui.SectionRoot = sectionGo;

            // Compact header bar with engine badge + expand toggle
            RectTransform hdrRow = DesktopUiTheme.CreateRow("Svs2HdrRow", sectionGo.transform, 4f, 19f);
            ui.EngineBadgeText = DesktopUiTheme.CreateText(
                "Svs2EngineBadge",
                hdrRow,
                theme,
                "SVS 2.0 · Offline (1v · 0 MB VRAM)",
                8.4f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            GetOrAddLayoutElement(ui.EngineBadgeText.gameObject).flexibleWidth = 1f;

            ui.ToggleBodyButton = DesktopUiTheme.CreateButton(
                "Svs2ToggleBtn",
                hdrRow,
                theme,
                "[+]",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary,
                8.8f,
                34f,
                18f,
                true,
                out ui.ToggleBodyLabel);

            // Collapsible body (collapsed by default so PlaylistModal remains super compact)
            var bodyGo = new GameObject("Svs2Body", typeof(RectTransform));
            bodyGo.transform.SetParent(sectionGo.transform, false);
            var bodyVlg = bodyGo.AddComponent<VerticalLayoutGroup>();
            bodyVlg.spacing = 3f;
            bodyVlg.childForceExpandWidth = true;
            bodyVlg.childForceExpandHeight = false;
            bodyVlg.childControlWidth = true;
            bodyVlg.childControlHeight = true;
            ui.BodyRoot = bodyGo;
            bodyGo.SetActive(false);

            // Row 1: Sequential Squad Harmony voices (Solo 1 / Duo 2 / Trio 3) + Interval (3rd / 5th / Oct)
            RectTransform harmRow = DesktopUiTheme.CreateRow("Svs2HarmonyRow", bodyGo.transform, 3f, 20f);
            for (int i = 0; i < VoiceEntries.Length; i++)
            {
                var entry = VoiceEntries[i];
                Button btn = DesktopUiTheme.CreateButton(
                    $"Svs2Voices_{entry.voices}",
                    harmRow,
                    theme,
                    entry.label,
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextPrimary,
                    8.4f,
                    null,
                    20f,
                    true,
                    out _);
                GetOrAddLayoutElement(btn.gameObject).flexibleWidth = 1f;
                ui.VoiceCountButtons[entry.voices] = btn;
            }
            for (int i = 0; i < IntervalEntries.Length; i++)
            {
                var entry = IntervalEntries[i];
                Button btn = DesktopUiTheme.CreateButton(
                    $"Svs2Int_{entry.interval}",
                    harmRow,
                    theme,
                    entry.label,
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.AccentAmber,
                    8.4f,
                    null,
                    20f,
                    true,
                    out _);
                GetOrAddLayoutElement(btn.gameObject).flexibleWidth = 0.8f;
                ui.IntervalButtons[entry.interval] = btn;
            }

            // Row 2: Vocal timbre (Natural / Idol / Ballad)
            RectTransform timbreRow = DesktopUiTheme.CreateRow("Svs2TimbreRow", bodyGo.transform, 3f, 20f);
            TextMeshProUGUI timbreLbl = DesktopUiTheme.CreateText(
                "Svs2TimbreLbl",
                timbreRow,
                theme,
                "Timbre:",
                8.4f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            GetOrAddLayoutElement(timbreLbl.gameObject).preferredWidth = 44f;
            for (int i = 0; i < TimbreEntries.Length; i++)
            {
                var entry = TimbreEntries[i];
                Button btn = DesktopUiTheme.CreateButton(
                    $"Svs2Timbre_{entry.timbre}",
                    timbreRow,
                    theme,
                    entry.label,
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextPrimary,
                    8.4f,
                    null,
                    20f,
                    true,
                    out _);
                GetOrAddLayoutElement(btn.gameObject).flexibleWidth = 1f;
                ui.TimbreButtons[entry.timbre] = btn;
            }

            // Row 3: Opt-in RAM-only Live Vocal Duet Coach + 3rd / 5th target
            RectTransform duetRow = DesktopUiTheme.CreateRow("Svs2DuetRow", bodyGo.transform, 4f, 24f);
            ui.DuetCoachToggle = DesktopUiTheme.CreateToggle(
                "Svs2DuetToggle",
                duetRow,
                theme,
                "Live Duet Coach (RAM-only)",
                8.6f,
                false);
            LayoutElement duetToggleLe = GetOrAddLayoutElement(ui.DuetCoachToggle.gameObject);
            duetToggleLe.flexibleWidth = 1f;
            duetToggleLe.minHeight = 22f;
            duetToggleLe.preferredHeight = 22f;

            Button thirdTargetBtn = DesktopUiTheme.CreateButton(
                "Svs2DuetTarget_Third",
                duetRow,
                theme,
                "+3rd",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald,
                8.3f,
                40f,
                19f,
                true,
                out _);
            ui.DuetTargetButtons[SingingHarmonyInterval.Third] = thirdTargetBtn;

            Button fifthTargetBtn = DesktopUiTheme.CreateButton(
                "Svs2DuetTarget_Fifth",
                duetRow,
                theme,
                "+5th",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald,
                8.3f,
                40f,
                19f,
                true,
                out _);
            ui.DuetTargetButtons[SingingHarmonyInterval.Fifth] = fifthTargetBtn;

            ui.DuetFeedbackText = DesktopUiTheme.CreateText(
                "Svs2DuetFeedback",
                bodyGo.transform,
                theme,
                "Duet Coach OFF (opt-in · zero audio saved to disk)",
                8.2f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Normal,
                wrap: true);

            // Row 4: Optional loopback neural SVS endpoint (Slot-3 0.55 GB only when set)
            RectTransform urlRow = DesktopUiTheme.CreateRow("Svs2LoopbackRow", bodyGo.transform, 4f, 22f);
            ui.LoopbackUrlInput = DesktopUiTheme.CreateInputField(
                "Svs2LoopbackInput",
                urlRow,
                theme,
                "Optional 127.0.0.1 SVS endpoint (blank = offline)",
                8.4f,
                false,
                22f);
            GetOrAddLayoutElement(ui.LoopbackUrlInput.gameObject).flexibleWidth = 1f;
            ui.ApplyLoopbackButton = DesktopUiTheme.CreateButton(
                "Svs2ApplyUrlBtn",
                urlRow,
                theme,
                "Set",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                8.4f,
                40f,
                21f,
                true,
                out _);

            ui.LoopbackHintText = DesktopUiTheme.CreateText(
                "Svs2LoopbackHint",
                bodyGo.transform,
                theme,
                "Authorized character voices only (cloning blocked) · 0 MB VRAM offline",
                7.8f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Italic,
                wrap: true);
        }
    }
}

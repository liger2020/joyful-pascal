using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary
    /// card mounted inside the Playlist modal. Attached on <see cref="VisualLabUiView"/> so
    /// <see cref="DesktopUiView"/> gains zero lines.
    /// </summary>
    public sealed class SleepSanctuaryUiView
    {
        public GameObject CardRoot;
        public Button ToggleBodyButton;
        public TextMeshProUGUI ToggleBodyLabel;
        public GameObject BodyRoot;

        public TextMeshProUGUI StatusText;
        public TextMeshProUGUI BreathCueText;
        public Image BreathProgressFill;

        public readonly Dictionary<SleepBreathPreset, Button> PresetButtons = new Dictionary<SleepBreathPreset, Button>();
        public readonly Dictionary<int, Button> TimerButtons = new Dictionary<int, Button>();

        public Button StartStopButton;
        public TextMeshProUGUI StartStopLabel;
        public Button FadeNowButton;
        public Button TapPaceButton;

        public Toggle MicPaceToggle;
        public Toggle LanHrvToggle;
        public Toggle NightDimToggle;
        public Button PurgeRamButton;
        public TextMeshProUGUI WellnessNoticeText;
    }

    /// <summary>
    /// Builds the compact collapsible C6 ASMR Sleep Sanctuary card inside the Playlist modal.
    /// Zero Win32 P/Invoke; strictly uGUI + TMP SDF with ASCII-safe labels and zero duplicate LayoutElements.
    /// </summary>
    internal static class StudioSleepSanctuaryBuilder
    {
        private static readonly (SleepBreathPreset preset, string label)[] PresetEntries =
        {
            (SleepBreathPreset.Coherent55, "5.5 BPM"),
            (SleepBreathPreset.Relaxed478, "4-7-8"),
            (SleepBreathPreset.Box4444, "Box 4s"),
            (SleepBreathPreset.GentleDefault, "Gentle"),
            (SleepBreathPreset.AdaptiveBioSync, "Bio-Sync")
        };

        private static readonly int[] TimerPresetsMinutes = { 15, 25, 45, 60 };

        private static LayoutElement GetOrAddLayoutElement(GameObject go)
        {
            LayoutElement le = go.GetComponent<LayoutElement>();
            if (le == null)
            {
                le = go.AddComponent<LayoutElement>();
            }
            return le;
        }

        internal static void BuildSleepSanctuaryCard(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new SleepSanctuaryUiView();
            view.VisualLabView.SleepSanctuaryView = ui;

            Image card = DesktopUiTheme.CreatePanel(
                "C6SleepSanctuaryCard",
                parent,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.AccentCyan,
                raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(7, 7, 4, 4);
            vlg.spacing = 3f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            GetOrAddLayoutElement(card.gameObject).flexibleHeight = 0f;
            ui.CardRoot = card.gameObject;

            RectTransform headerRow = DesktopUiTheme.CreateRow("SleepHeaderRow", card.transform, 6f, 20f);
            TextMeshProUGUI headerLabel = DesktopUiTheme.CreateText(
                "SleepHeaderText",
                headerRow,
                theme,
                "C6 ASMR Sleep Sanctuary",
                10.0f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            GetOrAddLayoutElement(headerLabel.gameObject).flexibleWidth = 1f;
            ui.ToggleBodyButton = DesktopUiTheme.CreateButton(
                "SleepToggleBodyBtn",
                headerRow,
                theme,
                "[+]",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary,
                9.2f,
                34f,
                19f,
                true,
                out ui.ToggleBodyLabel);

            ui.StatusText = DesktopUiTheme.CreateText(
                "SleepStatusText",
                card.transform,
                theme,
                "Ready · Coherent 5.5 BPM (25m)",
                8.8f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Normal,
                wrap: true);

            // Collapsible body (compact so expanded state fits PlaylistModal with zero clipping at 1280x720)
            var bodyGo = new GameObject("SleepSanctuaryBody", typeof(RectTransform));
            bodyGo.transform.SetParent(card.transform, false);
            var bodyVlg = bodyGo.AddComponent<VerticalLayoutGroup>();
            bodyVlg.spacing = 3f;
            bodyVlg.childForceExpandWidth = true;
            bodyVlg.childForceExpandHeight = false;
            bodyVlg.childControlWidth = true;
            bodyVlg.childControlHeight = true;
            ui.BodyRoot = bodyGo;
            bodyGo.SetActive(false);

            ui.BreathCueText = DesktopUiTheme.CreateText(
                "SleepBreathCueText",
                bodyGo.transform,
                theme,
                "Cue: Ready  |  Audio Fade: 100%",
                8.8f,
                DesktopUiTheme.AccentAmber,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: true);

            // Breath phase progress bar
            Image barBg = DesktopUiTheme.CreatePanel(
                "SleepBreathBarBg",
                bodyGo.transform,
                theme.RoundedPanelSprite,
                DesktopUiTheme.InputBg,
                null,
                default,
                raycastTarget: false);
            LayoutElement barBgLe = GetOrAddLayoutElement(barBg.gameObject);
            barBgLe.preferredHeight = 5f;
            barBgLe.minHeight = 5f;

            var fillGo = new GameObject("SleepBreathBarFill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(barBg.transform, false);
            RectTransform fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            Image fillImg = fillGo.GetComponent<Image>();
            fillImg.sprite = theme.RoundedPanelSprite;
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImg.fillAmount = 0f;
            fillImg.color = DesktopUiTheme.AccentCyan;
            fillImg.raycastTarget = false;
            ui.BreathProgressFill = fillImg;

            // Preset chips row
            RectTransform presetRow = DesktopUiTheme.CreateRow("SleepPresetRow", bodyGo.transform, 3f, 20f);
            for (int i = 0; i < PresetEntries.Length; i++)
            {
                var entry = PresetEntries[i];
                Button btn = DesktopUiTheme.CreateButton(
                    $"SleepPreset_{entry.preset}",
                    presetRow,
                    theme,
                    entry.label,
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextPrimary,
                    8.5f,
                    null,
                    20f,
                    true,
                    out _);
                GetOrAddLayoutElement(btn.gameObject).flexibleWidth = 1f;
                ui.PresetButtons[entry.preset] = btn;
            }

            // Timer chips row
            RectTransform timerRow = DesktopUiTheme.CreateRow("SleepTimerRow", bodyGo.transform, 3f, 20f);
            TextMeshProUGUI timerLbl = DesktopUiTheme.CreateText(
                "SleepTimerLabel",
                timerRow,
                theme,
                "Timer:",
                8.5f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            GetOrAddLayoutElement(timerLbl.gameObject).preferredWidth = 38f;
            for (int i = 0; i < TimerPresetsMinutes.Length; i++)
            {
                int mins = TimerPresetsMinutes[i];
                Button btn = DesktopUiTheme.CreateButton(
                    $"SleepTimer_{mins}m",
                    timerRow,
                    theme,
                    $"{mins}m",
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextPrimary,
                    8.5f,
                    null,
                    20f,
                    true,
                    out _);
                GetOrAddLayoutElement(btn.gameObject).flexibleWidth = 1f;
                ui.TimerButtons[mins] = btn;
            }

            // Primary action buttons
            RectTransform actionRow = DesktopUiTheme.CreateRow("SleepActionRow", bodyGo.transform, 4f, 22f);
            ui.StartStopButton = DesktopUiTheme.CreateButton(
                "SleepStartStopBtn",
                actionRow,
                theme,
                "Start Sanctuary",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan,
                9.0f,
                null,
                22f,
                true,
                out ui.StartStopLabel);
            GetOrAddLayoutElement(ui.StartStopButton.gameObject).flexibleWidth = 1.4f;

            ui.FadeNowButton = DesktopUiTheme.CreateButton(
                "SleepFadeNowBtn",
                actionRow,
                theme,
                "Fade Now",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber,
                8.8f,
                null,
                22f,
                true,
                out _);
            GetOrAddLayoutElement(ui.FadeNowButton.gameObject).flexibleWidth = 1f;

            ui.TapPaceButton = DesktopUiTheme.CreateButton(
                "SleepTapPaceBtn",
                actionRow,
                theme,
                "Tap Pace",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald,
                8.8f,
                null,
                22f,
                true,
                out _);
            GetOrAddLayoutElement(ui.TapPaceButton.gameObject).flexibleWidth = 1f;

            // Opt-in toggles side-by-side (RAM-only biometrics)
            RectTransform bioRow = DesktopUiTheme.CreateRow("SleepBioRow", bodyGo.transform, 6f, 20f);
            ui.MicPaceToggle = DesktopUiTheme.CreateToggle(
                "SleepMicPaceToggle",
                bioRow,
                theme,
                "Mic Breath (RAM)",
                8.5f,
                false);
            GetOrAddLayoutElement(ui.MicPaceToggle.gameObject).flexibleWidth = 1f;

            ui.LanHrvToggle = DesktopUiTheme.CreateToggle(
                "SleepLanHrvToggle",
                bioRow,
                theme,
                "LAN HRV (RAM)",
                8.5f,
                false);
            GetOrAddLayoutElement(ui.LanHrvToggle.gameObject).flexibleWidth = 1f;

            RectTransform nightRow = DesktopUiTheme.CreateRow("SleepNightRow", bodyGo.transform, 6f, 20f);
            ui.NightDimToggle = DesktopUiTheme.CreateToggle(
                "SleepNightDimToggle",
                nightRow,
                theme,
                "Warm Night Dim",
                8.5f,
                true);
            GetOrAddLayoutElement(ui.NightDimToggle.gameObject).flexibleWidth = 1f;
            ui.PurgeRamButton = DesktopUiTheme.CreateButton(
                "SleepPurgeRamBtn",
                nightRow,
                theme,
                "Purge RAM",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextMuted,
                8.4f,
                72f,
                19f,
                true,
                out _);

            ui.WellnessNoticeText = DesktopUiTheme.CreateText(
                "SleepWellnessNotice",
                bodyGo.transform,
                theme,
                SleepSanctuarySolver.NonMedicalWellnessNotice,
                7.8f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Italic,
                wrap: true);
        }
    }
}

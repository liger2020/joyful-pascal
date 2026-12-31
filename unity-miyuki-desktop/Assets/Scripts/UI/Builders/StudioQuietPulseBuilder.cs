using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Feature #22 (F2) Silent Micro-Gesture &amp; Haptic Pocket Link
    /// ("Quiet Pulse") card inside the LAN Mesh modal. Hosted on <see cref="VisualLabUiView"/>.
    /// </summary>
    public sealed class QuietPulseUiView
    {
        public GameObject CardRoot;
        public Button ToggleBodyButton;
        public TextMeshProUGUI ToggleBodyLabel;
        public GameObject BodyRoot;

        public TextMeshProUGUI StatusText;
        public TextMeshProUGUI IndicatorFeedText;
        public Toggle MasterToggle;
        public Toggle WebcamMicroGestureToggle;
        public Toggle PomodoroHapticToggle;
        public Toggle AsmrBreathHapticToggle;
        public Button AirPinchBindingButton;
        public TextMeshProUGUI AirPinchBindingLabel;
        public Button DoublePinchBindingButton;
        public TextMeshProUGUI DoublePinchBindingLabel;
        public Button PeaceSignBindingButton;
        public TextMeshProUGUI PeaceSignBindingLabel;
        public Button TestHeartbeatButton;
        public Button TestBreakWaveButton;
    }

    /// <summary>
    /// Builds the collapsible glassmorphic F2 Quiet Pulse card inside the LAN Mesh sub-tab.
    /// Strictly uGUI + TMP SDF with TextOverflowModes.Truncate and zero native platform calls.
    /// </summary>
    internal static class StudioQuietPulseBuilder
    {
        internal static void BuildQuietPulseCard(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new QuietPulseUiView();
            view.VisualLabView.QuietPulseView = ui;

            Image card = DesktopUiTheme.CreatePanel(
                "F2QuietPulseCard",
                parent,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.AccentRose,
                raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            ui.CardRoot = card.gameObject;

            RectTransform hdrRow = DesktopUiTheme.CreateRow("QuietPulseHdrRow", card.transform, 4f, 22f);
            TextMeshProUGUI hdr = DesktopUiTheme.CreateText(
                "QuietPulseHeader",
                hdrRow,
                theme,
                "F2 Quiet Pulse • Gestures & Haptics",
                10.0f,
                DesktopUiTheme.AccentRose,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            hdr.overflowMode = TextOverflowModes.Truncate;
            hdr.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            ui.ToggleBodyButton = DesktopUiTheme.CreateButton(
                "QuietPulseExpandBtn",
                hdrRow,
                theme,
                "Expand",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentRose,
                9f,
                56f,
                20f,
                true,
                out ui.ToggleBodyLabel);
            SetTruncate(ui.ToggleBodyLabel);

            ui.StatusText = DesktopUiTheme.CreateText(
                "QuietPulseStatus",
                card.transform,
                theme,
                "Quiet Pocket Link OFF (Opt-In • RAM-only)",
                9.2f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: true);
            SetTruncate(ui.StatusText);

            var bodyGo = new GameObject("QuietPulseBody", typeof(RectTransform), typeof(VerticalLayoutGroup));
            bodyGo.transform.SetParent(card.transform, false);
            var bodyVlg = bodyGo.GetComponent<VerticalLayoutGroup>();
            bodyVlg.spacing = 4f;
            bodyVlg.childForceExpandWidth = true;
            bodyVlg.childForceExpandHeight = false;
            bodyVlg.childControlWidth = true;
            bodyVlg.childControlHeight = true;
            ui.BodyRoot = bodyGo;
            bodyGo.SetActive(false);

            ui.MasterToggle = DesktopUiTheme.CreateToggle(
                "QuietPulseMasterToggle",
                bodyGo.transform,
                theme,
                "Enable Quiet Pocket Link (Encrypted LAN Haptics)",
                9.4f,
                false);
            SetToggleLabelTruncate(ui.MasterToggle);

            ui.WebcamMicroGestureToggle = DesktopUiTheme.CreateToggle(
                "QuietPulseWebcamToggle",
                bodyGo.transform,
                theme,
                "Desktop 30-Finger Air-Pinch / Peace Gestures",
                9.2f,
                false);
            SetToggleLabelTruncate(ui.WebcamMicroGestureToggle);

            RectTransform syncToggles = DesktopUiTheme.CreateRow("QuietPulseSyncToggles", bodyGo.transform, 4f, 26f);
            ui.PomodoroHapticToggle = DesktopUiTheme.CreateToggle(
                "QuietPulsePomoToggle",
                syncToggles,
                theme,
                "Pomodoro Haptics",
                9.0f,
                true);
            SetToggleLabelTruncate(ui.PomodoroHapticToggle);
            GetOrAddLayoutElement(ui.PomodoroHapticToggle.gameObject).flexibleWidth = 1f;

            ui.AsmrBreathHapticToggle = DesktopUiTheme.CreateToggle(
                "QuietPulseAsmrToggle",
                syncToggles,
                theme,
                "ASMR Breath Pulse",
                9.0f,
                true);
            SetToggleLabelTruncate(ui.AsmrBreathHapticToggle);
            GetOrAddLayoutElement(ui.AsmrBreathHapticToggle.gameObject).flexibleWidth = 1f;

            RectTransform bindRow1 = DesktopUiTheme.CreateRow("QuietPulseBindRow1", bodyGo.transform, 4f, 22f);
            ui.AirPinchBindingButton = DesktopUiTheme.CreateButton(
                "QuietPulseAirPinchBtn",
                bindRow1,
                theme,
                "Pinch: TogglePomodoro",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                8.8f,
                null,
                22f,
                true,
                out ui.AirPinchBindingLabel);
            SetTruncate(ui.AirPinchBindingLabel);
            GetOrAddLayoutElement(ui.AirPinchBindingButton.gameObject).flexibleWidth = 1f;

            ui.DoublePinchBindingButton = DesktopUiTheme.CreateButton(
                "QuietPulseDoublePinchBtn",
                bindRow1,
                theme,
                "2xPinch: SaveBookmark",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                8.8f,
                null,
                22f,
                true,
                out ui.DoublePinchBindingLabel);
            SetTruncate(ui.DoublePinchBindingLabel);
            GetOrAddLayoutElement(ui.DoublePinchBindingButton.gameObject).flexibleWidth = 1f;

            ui.PeaceSignBindingButton = DesktopUiTheme.CreateButton(
                "QuietPulsePeaceBtn",
                bodyGo.transform,
                theme,
                "Peace Sign: SilentCheckIn",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald,
                8.8f,
                null,
                22f,
                true,
                out ui.PeaceSignBindingLabel);
            SetTruncate(ui.PeaceSignBindingLabel);

            RectTransform testRow = DesktopUiTheme.CreateRow("QuietPulseTestRow", bodyGo.transform, 4f, 22f);
            ui.TestHeartbeatButton = DesktopUiTheme.CreateButton(
                "QuietPulseTestHeartBtn",
                testRow,
                theme,
                "Test Heartbeat Pulse",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentRose,
                9.0f,
                null,
                22f,
                true,
                out TextMeshProUGUI heartLabel);
            SetTruncate(heartLabel);
            GetOrAddLayoutElement(ui.TestHeartbeatButton.gameObject).flexibleWidth = 1f;

            ui.TestBreakWaveButton = DesktopUiTheme.CreateButton(
                "QuietPulseTestBreakBtn",
                testRow,
                theme,
                "Test Break Wave",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan,
                9.0f,
                null,
                22f,
                true,
                out TextMeshProUGUI breakLabel);
            SetTruncate(breakLabel);
            GetOrAddLayoutElement(ui.TestBreakWaveButton.gameObject).flexibleWidth = 1f;

            ui.IndicatorFeedText = DesktopUiTheme.CreateText(
                "QuietPulseFeedText",
                bodyGo.transform,
                theme,
                "RAM-only ring (0/64) • Zero telemetry persisted • ASMR-safe",
                8.6f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);
            SetTruncate(ui.IndicatorFeedText);
        }

        private static LayoutElement GetOrAddLayoutElement(GameObject go)
        {
            LayoutElement le = go.GetComponent<LayoutElement>();
            return le != null ? le : go.AddComponent<LayoutElement>();
        }

        private static void SetTruncate(TextMeshProUGUI tmp)
        {
            if (tmp != null) tmp.overflowMode = TextOverflowModes.Truncate;
        }

        private static void SetToggleLabelTruncate(Toggle toggle)
        {
            if (toggle == null) return;
            TextMeshProUGUI lbl = toggle.GetComponentInChildren<TextMeshProUGUI>(includeInactive: true);
            if (lbl != null) lbl.overflowMode = TextOverflowModes.Truncate;
        }
    }
}

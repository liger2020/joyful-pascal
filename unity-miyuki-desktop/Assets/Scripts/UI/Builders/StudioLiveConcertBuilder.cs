using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Feature #15 (C3) Autonomous Live Concert Broadcast &amp; Room-Sync Stage
    /// mounted as Tab 2 inside <see cref="RosterGroupModalView"/> (+0 lines on <see cref="DesktopUiView"/>).
    /// </summary>
    public sealed class LiveConcertUiView
    {
        public GameObject TabBodyRoot;
        public TextMeshProUGUI PhaseAndTrackText;
        public TextMeshProUGUI VramCapBadgeText;
        public Image HypeFillImage;

        public Button StartStopButton;
        public TextMeshProUGUI StartStopLabel;
        public Button PauseResumeButton;
        public TextMeshProUGUI PauseResumeLabel;
        public Button NextTrackButton;
        public Button EncoreButton;

        public readonly Dictionary<string, Button> FormationButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> SyncButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        public Button CameraCutButton;
        public Button HypePulseButton;
        public Button VocalsToggleButton;
        public TextMeshProUGUI VocalsToggleLabel;
        public Button DmxToggleButton;
        public TextMeshProUGUI DmxToggleLabel;

        public TextMeshProUGUI BroadcastHealthText;
        public TextMeshProUGUI RemoteStatusText;
    }

    /// <summary>
    /// Builds the compact Live Concert Broadcast tab inside RosterAndGroupModal (404x504).
    /// Zero Win32 P/Invoke; strictly uGUI + TMP SDF; zero duplicate LayoutElements.
    /// </summary>
    internal static class StudioLiveConcertBuilder
    {
        private static LayoutElement GetOrAddLayoutElement(GameObject go)
        {
            LayoutElement le = go.GetComponent<LayoutElement>();
            if (le == null) le = go.AddComponent<LayoutElement>();
            return le;
        }

        internal static void BuildLiveConcertTab(Transform parent, DesktopUiThemeResources theme, RosterGroupModalView modalView)
        {
            if (parent == null || theme == null || modalView == null) return;
            var ui = new LiveConcertUiView();
            modalView.LiveConcertView = ui;

            var rootGo = new GameObject("LiveConcertTabBody", typeof(RectTransform));
            rootGo.transform.SetParent(parent, false);
            var vlg = rootGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 5f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            GetOrAddLayoutElement(rootGo).flexibleHeight = 1f;
            ui.TabBodyRoot = rootGo;
            rootGo.SetActive(false);

            // Status & VRAM Cap Card
            Image hdrCard = DesktopUiTheme.CreatePanel(
                "ConcertStatusCard", rootGo.transform,
                theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            var hdrVlg = hdrCard.gameObject.AddComponent<VerticalLayoutGroup>();
            hdrVlg.padding = new RectOffset(8, 8, 6, 6);
            hdrVlg.spacing = 4f;
            hdrVlg.childForceExpandWidth = true;
            hdrVlg.childForceExpandHeight = false;
            hdrVlg.childControlWidth = true;
            hdrVlg.childControlHeight = true;

            RectTransform topRow = DesktopUiTheme.CreateRow("ConcertTopRow", hdrCard.transform, 4f, 18f);
            ui.PhaseAndTrackText = DesktopUiTheme.CreateText(
                "ConcertPhaseTrack", topRow, theme,
                "IDLE · 1/3 Crystal Idol Opener (120 BPM)",
                9.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            ui.PhaseAndTrackText.overflowMode = TextOverflowModes.Truncate;
            GetOrAddLayoutElement(ui.PhaseAndTrackText.gameObject).flexibleWidth = 1f;

            ui.VramCapBadgeText = DesktopUiTheme.CreateText(
                "ConcertVramBadge", topRow, theme,
                "12GB: 5D",
                8.8f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineRight, FontStyles.Bold, wrap: false);
            ui.VramCapBadgeText.overflowMode = TextOverflowModes.Truncate;
            GetOrAddLayoutElement(ui.VramCapBadgeText.gameObject).preferredWidth = 92f;

            // Hype Energy Meter
            Image hypeBg = DesktopUiTheme.CreatePanel(
                "ConcertHypeBg", hdrCard.transform,
                theme.RoundedPanelSprite, DesktopUiTheme.InputBg, null, default, raycastTarget: false);
            LayoutElement hypeLe = GetOrAddLayoutElement(hypeBg.gameObject);
            hypeLe.preferredHeight = 6f;
            hypeLe.minHeight = 6f;

            var fillGo = new GameObject("ConcertHypeFill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(hypeBg.transform, false);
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
            fillImg.fillAmount = 0.25f;
            fillImg.color = DesktopUiTheme.AccentRose;
            fillImg.raycastTarget = false;
            ui.HypeFillImage = fillImg;

            // Transport Controls
            RectTransform transportRow = DesktopUiTheme.CreateRow("ConcertTransportRow", rootGo.transform, 4f, 26f);
            ui.StartStopButton = DesktopUiTheme.CreateButton(
                "ConcertStartStopBtn", transportRow, theme, "Start Show",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, null, 25f, pill: true, out ui.StartStopLabel);
            GetOrAddLayoutElement(ui.StartStopButton.gameObject).flexibleWidth = 1.3f;

            ui.PauseResumeButton = DesktopUiTheme.CreateButton(
                "ConcertPauseBtn", transportRow, theme, "Pause",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.2f, null, 25f, pill: true, out ui.PauseResumeLabel);
            GetOrAddLayoutElement(ui.PauseResumeButton.gameObject).flexibleWidth = 0.9f;

            ui.NextTrackButton = DesktopUiTheme.CreateButton(
                "ConcertNextBtn", transportRow, theme, "Next",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, null, 25f, pill: true, out _);
            GetOrAddLayoutElement(ui.NextTrackButton.gameObject).flexibleWidth = 0.8f;

            ui.EncoreButton = DesktopUiTheme.CreateButton(
                "ConcertEncoreBtn", transportRow, theme, "Encore!",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.2f, null, 25f, pill: true, out _);
            GetOrAddLayoutElement(ui.EncoreButton.gameObject).flexibleWidth = 0.95f;

            // Live Mid-Show Formation Transitions
            DesktopUiTheme.CreateText(
                "ConcertFormHdr", rootGo.transform, theme,
                "Live Formation (VRAM-Capped · >=0.78m Separation)",
                9.5f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(rootGo.transform, theme, new[]
            {
                ("Duo", "Duo"),
                ("Triangle", "Triangle"),
                ("V-Shape", "VShape"),
                ("Diamond", "Diamond"),
                ("Line-5", "Line5")
            }, 5, DesktopUiTheme.TextPrimary, ui.FormationButtons);

            // Live Sync Pattern
            DesktopUiTheme.CreateText(
                "ConcertSyncHdr", rootGo.transform, theme,
                "Live Sync Pattern (Zero Music Restart)",
                9.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(rootGo.transform, theme, new[]
            {
                ("Unison", "Unison"),
                ("Mirror", "Mirror"),
                ("Canon Wave", "CanonWave")
            }, 3, DesktopUiTheme.AccentCyan, ui.SyncButtons);

            // Stage FX & U9 Vocals / DMX Controls
            RectTransform fxRow = DesktopUiTheme.CreateRow("ConcertFxRow", rootGo.transform, 4f, 24f);
            ui.CameraCutButton = DesktopUiTheme.CreateButton(
                "ConcertCutBtn", fxRow, theme, "Camera Cut",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.0f, null, 23f, pill: true, out _);
            GetOrAddLayoutElement(ui.CameraCutButton.gameObject).flexibleWidth = 1f;

            ui.HypePulseButton = DesktopUiTheme.CreateButton(
                "ConcertHypeBtn", fxRow, theme, "Hype Burst",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.0f, null, 23f, pill: true, out _);
            GetOrAddLayoutElement(ui.HypePulseButton.gameObject).flexibleWidth = 1f;

            RectTransform toggleRow = DesktopUiTheme.CreateRow("ConcertToggleRow", rootGo.transform, 4f, 24f);
            ui.VocalsToggleButton = DesktopUiTheme.CreateButton(
                "ConcertVocalsBtn", toggleRow, theme, "U9 Vocals: On",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.0f, null, 23f, pill: true, out ui.VocalsToggleLabel);
            GetOrAddLayoutElement(ui.VocalsToggleButton.gameObject).flexibleWidth = 1f;

            ui.DmxToggleButton = DesktopUiTheme.CreateButton(
                "ConcertDmxBtn", toggleRow, theme, "DMX <=10Hz: Off",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.0f, null, 23f, pill: true, out ui.DmxToggleLabel);
            GetOrAddLayoutElement(ui.DmxToggleButton.gameObject).flexibleWidth = 1f;

            // Broadcast Health & Android Remote Strip
            Image healthCard = DesktopUiTheme.CreatePanel(
                "ConcertHealthCard", rootGo.transform,
                theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            var hVlg = healthCard.gameObject.AddComponent<VerticalLayoutGroup>();
            hVlg.padding = new RectOffset(8, 8, 5, 5);
            hVlg.spacing = 3f;
            hVlg.childForceExpandWidth = true;
            hVlg.childForceExpandHeight = false;
            hVlg.childControlWidth = true;
            hVlg.childControlHeight = true;

            ui.BroadcastHealthText = DesktopUiTheme.CreateText(
                "ConcertBroadcastHealth", healthCard.transform, theme,
                "Broadcast: Spout2 Standby | 4-Stem Ready | DMX Off (<=10Hz)",
                8.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
            ui.RemoteStatusText = DesktopUiTheme.CreateText(
                "ConcertRemoteStatus", healthCard.transform, theme,
                "Android Backstage Remote: Encrypted U18 v3 Standby (<=5 cmd/s)",
                8.3f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Italic, wrap: true);
        }
    }
}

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
    /// Zero native interop; strictly uGUI + TMP SDF; zero duplicate LayoutElements.
    /// </summary>
    internal static class StudioLiveConcertBuilder
    {
        internal static void BuildLiveConcertTab(Transform parent, DesktopUiThemeResources theme, RosterGroupModalView modalView)
        {
            if (parent == null || theme == null || modalView == null) return;
            var ui = new LiveConcertUiView();
            modalView.LiveConcertView = ui;

            RectTransform rootCol = DesktopUiTheme.CreateColumn("LiveConcertTabBody", parent, 5f);
            UiBuilderPrimitives.GetOrAddLayoutElement(rootCol.gameObject).flexibleHeight = 1f;
            ui.TabBodyRoot = rootCol.gameObject;
            rootCol.gameObject.SetActive(false);

            Image hdrCard = UiBuilderPrimitives.CreateFeatureCard("ConcertStatusCard", rootCol, theme, DesktopUiTheme.BorderCyan);
            RectTransform topRow = DesktopUiTheme.CreateRow("ConcertTopRow", hdrCard.transform, 4f, 18f);
            ui.PhaseAndTrackText = DesktopUiTheme.CreateText(
                "ConcertPhaseTrack", topRow, theme, "IDLE · 1/3 Crystal Idol Opener (120 BPM)",
                9.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            UiBuilderPrimitives.SetTruncate(ui.PhaseAndTrackText);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.PhaseAndTrackText.gameObject).flexibleWidth = 1f;

            ui.VramCapBadgeText = DesktopUiTheme.CreateText(
                "ConcertVramBadge", topRow, theme, "12GB: 5D",
                8.8f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineRight, FontStyles.Bold, wrap: false);
            UiBuilderPrimitives.SetTruncate(ui.VramCapBadgeText);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.VramCapBadgeText.gameObject).preferredWidth = 92f;

            ui.HypeFillImage = UiBuilderPrimitives.CreateHorizontalProgressBar(
                "ConcertHypeBg", "ConcertHypeFill", hdrCard.transform, theme, 6f, DesktopUiTheme.AccentRose, 0.25f);

            RectTransform transportRow = DesktopUiTheme.CreateRow("ConcertTransportRow", rootCol, 4f, 26f);
            ui.StartStopButton = UiBuilderPrimitives.CreateFlexButton(
                "ConcertStartStopBtn", transportRow, theme, "Start Show", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, 25f, out ui.StartStopLabel, 1.3f);
            ui.PauseResumeButton = UiBuilderPrimitives.CreateFlexButton(
                "ConcertPauseBtn", transportRow, theme, "Pause", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.2f, 25f, out ui.PauseResumeLabel, 0.9f);
            ui.NextTrackButton = UiBuilderPrimitives.CreateFlexButton(
                "ConcertNextBtn", transportRow, theme, "Next", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, 25f, 0.8f);
            ui.EncoreButton = UiBuilderPrimitives.CreateFlexButton(
                "ConcertEncoreBtn", transportRow, theme, "Encore!", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.2f, 25f, 0.95f);

            UiBuilderPrimitives.CreateSectionHeader(
                "ConcertFormHdr", rootCol, theme, "Live Formation (VRAM-Capped · >=0.78m Separation)", DesktopUiTheme.AccentRose, 9.5f);
            UiBuilderPrimitives.AddButtonRows(rootCol, theme, new[]
            {
                ("Duo", "Duo"), ("Triangle", "Triangle"), ("V-Shape", "VShape"), ("Diamond", "Diamond"), ("Line-5", "Line5")
            }, 5, DesktopUiTheme.TextPrimary, ui.FormationButtons);

            UiBuilderPrimitives.CreateSectionHeader(
                "ConcertSyncHdr", rootCol, theme, "Live Sync Pattern (Zero Music Restart)", DesktopUiTheme.AccentCyan, 9.5f);
            UiBuilderPrimitives.AddButtonRows(rootCol, theme, new[]
            {
                ("Unison", "Unison"), ("Mirror", "Mirror"), ("Canon Wave", "CanonWave")
            }, 3, DesktopUiTheme.AccentCyan, ui.SyncButtons);

            RectTransform fxRow = DesktopUiTheme.CreateRow("ConcertFxRow", rootCol, 4f, 24f);
            ui.CameraCutButton = UiBuilderPrimitives.CreateFlexButton("ConcertCutBtn", fxRow, theme, "Camera Cut", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.0f, 23f);
            ui.HypePulseButton = UiBuilderPrimitives.CreateFlexButton("ConcertHypeBtn", fxRow, theme, "Hype Burst", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.0f, 23f);

            RectTransform toggleRow = DesktopUiTheme.CreateRow("ConcertToggleRow", rootCol, 4f, 24f);
            ui.VocalsToggleButton = UiBuilderPrimitives.CreateFlexButton("ConcertVocalsBtn", toggleRow, theme, "U9 Vocals: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.0f, 23f, out ui.VocalsToggleLabel);
            ui.DmxToggleButton = UiBuilderPrimitives.CreateFlexButton("ConcertDmxBtn", toggleRow, theme, "DMX <=10Hz: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.0f, 23f, out ui.DmxToggleLabel);

            Image healthCard = UiBuilderPrimitives.CreateFeatureCard(
                "ConcertHealthCard", rootCol, theme, DesktopUiTheme.BorderCyan, spacing: 3f, padH: 8, padV: 5);
            ui.BroadcastHealthText = UiBuilderPrimitives.CreateWrappedText(
                "ConcertBroadcastHealth", healthCard.transform, theme,
                "Broadcast: Spout2 Standby | 4-Stem Ready | DMX Off (<=10Hz)", 8.5f, DesktopUiTheme.TextPrimary);
            ui.RemoteStatusText = UiBuilderPrimitives.CreateWrappedText(
                "ConcertRemoteStatus", healthCard.transform, theme,
                "Android Backstage Remote: Encrypted U18 v3 Standby (<=5 cmd/s)", 8.3f, DesktopUiTheme.AccentAmber, FontStyles.Italic);
        }
    }
}

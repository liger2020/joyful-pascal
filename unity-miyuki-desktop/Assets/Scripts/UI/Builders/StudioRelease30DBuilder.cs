using System;
using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Nested view holder for all Release 3.0-D Frosted-Glass UI controls
    /// (3DGS Splat Room, OBS Virtual Camera &amp; Creator Mod Packs Tab 3,
    /// Full-Duplex Voice Settings, and Singing / Karaoke Mode card).
    /// </summary>
    public sealed class Release30DUiView
    {
        // 3DGS Splat Room Controls (Environment Modal)
        public Button SplatLoadFileButton;
        public Slider SplatExposureSlider;
        public TextMeshProUGUI SplatExposureValueText;
        public Slider SplatScaleSlider;
        public TextMeshProUGUI SplatScaleValueText;
        public TextMeshProUGUI SplatStatusText;

        // Creative Studio Tab 3 — OBS Virtual Camera & Creator Mod Packs
        public Button TabBroadcastButton;
        public Image TabBroadcastBg;
        public GameObject TabBroadcastBody;
        public Button VcamToggleButton;
        public TextMeshProUGUI VcamToggleLabel;
        public readonly Dictionary<CleanCaptureBackgroundMode, Button> VcamBgButtons =
            new Dictionary<CleanCaptureBackgroundMode, Button>();
        public TMP_InputField VcamUrlInput;
        public Button VcamCopyUrlButton;
        public TextMeshProUGUI VcamDriverBadgeText;
        public TextMeshProUGUI VcamStatusText;
        public Button ModPackImportButton;
        public TextMeshProUGUI ModPackStatusText;
        public RectTransform ModPackListContent;

        // Settings Drawer (Voice & Desktop Tab) — Full-Duplex Voice VAD & Barge-In
        public Toggle FullDuplexToggle;
        public Button FullDuplexMicCycleButton;
        public TextMeshProUGUI FullDuplexMicLabel;
        public Slider FullDuplexBargeInSlider;
        public TextMeshProUGUI FullDuplexBargeInValueText;
        public Toggle FullDuplexBackChannelToggle;
        public TextMeshProUGUI FullDuplexStatusText;

        // Playlist Modal — Singing / Karaoke Mode Card
        public readonly Dictionary<string, Button> SingingSongButtons =
            new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Button SingingImportLrcButton;
        public Button SingingToggleButton;
        public TextMeshProUGUI SingingToggleLabel;
        public TextMeshProUGUI SingingLyricLineText;
        public TextMeshProUGUI SingingNextLyricLineText;
        public TextMeshProUGUI SingingStatusText;
    }

    /// <summary>
    /// Companion builder constructing Frosted-Glass Release 3.0-D UI panels
    /// while keeping DesktopUiView and every existing builder well under line limits.
    /// </summary>
    internal static class StudioRelease30DBuilder
    {
        internal static Release30DUiView EnsureView(DesktopUiView view)
        {
            return view.Release30DView ??= new Release30DUiView();
        }

        internal static void BuildGaussianSplatRoomSection(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;
            Release30DUiView v = EnsureView(view);

            Image card = DesktopUiTheme.CreatePanel(
                "GaussianSplatControlsCard", parent,
                theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform hdrRow = DesktopUiTheme.CreateRow("SplatHeaderRow", card.transform, 6f, 24f);
            TextMeshProUGUI hdr = DesktopUiTheme.CreateText(
                "SplatHdr", hdrRow, theme, "3D Gaussian Splat Room", 10.5f,
                DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            hdr.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.SplatLoadFileButton = DesktopUiTheme.CreateButton(
                "LoadSplatBtn", hdrRow, theme, "Load .splat/.ply",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald,
                9.5f, 114f, 23f, pill: true, out _);

            v.SplatExposureSlider = DesktopUiTheme.CreateLabeledSlider(
                "SplatExposureSlider", card.transform, theme, "Splat Exposure",
                0.2f, 2.5f, 1.0f, out v.SplatExposureValueText, DesktopUiTheme.AccentAmber);
            v.SplatScaleSlider = DesktopUiTheme.CreateLabeledSlider(
                "SplatScaleSlider", card.transform, theme, "Splat Scale",
                0.3f, 2.2f, 1.0f, out v.SplatScaleValueText, DesktopUiTheme.AccentCyan);
            v.SplatStatusText = DesktopUiTheme.CreateText(
                "SplatStatusText", card.transform, theme,
                "Cozy Alcove (1600 splats) • Load any .splat or 3DGS .ply",
                9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
        }

        internal static void BuildBroadcastAndPacksTab(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;
            Release30DUiView v = EnsureView(view);

            RectTransform col = DesktopUiTheme.CreateColumn("TabBroadcastBody", parent, 5f);
            col.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            // Section 1: OBS Virtual Camera Output
            Image vcamCard = DesktopUiTheme.CreatePanel(
                "VirtualCamCard", col,
                theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            vcamCard.gameObject.AddComponent<LayoutElement>().flexibleHeight = 0f;
            var vcamVlg = vcamCard.gameObject.AddComponent<VerticalLayoutGroup>();
            vcamVlg.padding = new RectOffset(8, 8, 6, 6);
            vcamVlg.spacing = 4f;
            vcamVlg.childForceExpandWidth = true;
            vcamVlg.childForceExpandHeight = false;
            vcamVlg.childControlWidth = true;
            vcamVlg.childControlHeight = true;

            RectTransform vcamHdr = DesktopUiTheme.CreateRow("VcamHdrRow", vcamCard.transform, 6f, 24f);
            TextMeshProUGUI vcamTitle = DesktopUiTheme.CreateText(
                "VcamTitle", vcamHdr, theme, "OBS Virtual Camera Output", 10.5f,
                DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            vcamTitle.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.VcamToggleButton = DesktopUiTheme.CreateButton(
                "VcamToggleBtn", vcamHdr, theme, "Start Output",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald,
                9.5f, 96f, 23f, pill: true, out v.VcamToggleLabel);

            var bgSpecs = new[]
            {
                ("Studio", CleanCaptureBackgroundMode.Studio),
                ("Chroma Green", CleanCaptureBackgroundMode.ChromaGreen),
                ("Chroma Blue", CleanCaptureBackgroundMode.ChromaBlue),
                ("Alpha", CleanCaptureBackgroundMode.TransparentAlpha)
            };
            UiBuilderPrimitives.AddEnumButtonRows(vcamCard.transform, theme, bgSpecs, 4, DesktopUiTheme.TextPrimary, v.VcamBgButtons);

            RectTransform urlRow = DesktopUiTheme.CreateRow("VcamUrlRow", vcamCard.transform, 4f, 25f);
            v.VcamUrlInput = DesktopUiTheme.CreateInputField(
                "VcamUrlInput", urlRow, theme, "OBS Browser Source URL (start to generate)...", 9.5f, false, 25f);
            v.VcamUrlInput.readOnly = true;
            v.VcamCopyUrlButton = DesktopUiTheme.CreateButton(
                "VcamCopyBtn", urlRow, theme, "Copy URL",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 68f, 24f, pill: true, out _);

            v.VcamDriverBadgeText = DesktopUiTheme.CreateText(
                "VcamDriverBadge", vcamCard.transform, theme,
                "Driver Bridge: OBS Browser Source Ready (Zero-Driver)",
                9.2f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: true);
            v.VcamStatusText = DesktopUiTheme.CreateText(
                "VcamStatusText", vcamCard.transform, theme,
                "Stopped • Loopback 127.0.0.1 MJPEG / Alpha PNG stream",
                9.2f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
            DesktopUiTheme.CreateText(
                "VcamVoiceVoxCreditNote", vcamCard.transform, theme,
                "VOICEVOX Credit Notice: Credit the Japanese voice character when streaming or publishing audio.",
                8.4f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Italic, wrap: true);

            // Section 2: Creator Mod Packs
            RectTransform packHdr = DesktopUiTheme.CreateRow("ModPackHdrRow", col, 6f, 24f);
            TextMeshProUGUI packTitle = DesktopUiTheme.CreateText(
                "ModPackTitle", packHdr, theme, "Creator Mod Packs (.miyukipack / .zip)", 10.5f,
                DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            packTitle.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.ModPackImportButton = DesktopUiTheme.CreateButton(
                "ImportModPackBtn", packHdr, theme, "+ Import Mod Pack",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald,
                9.5f, 120f, 23f, pill: true, out _);

            v.ModPackStatusText = DesktopUiTheme.CreateText(
                "ModPackStatus", col, theme,
                "Import voice packs, 3DGS rooms, dances, or .vrm bundles.",
                9.2f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);

            ScrollRect packScroll = DesktopUiTheme.CreateScrollView(
                "ModPacksScroll", col, theme, DesktopUiTheme.InputBg, out v.ModPackListContent);
            LayoutElement pl = packScroll.gameObject.AddComponent<LayoutElement>();
            pl.flexibleHeight = 1f;
            pl.minHeight = 96f;

            v.TabBroadcastBody = col.gameObject;
        }

        internal static void BuildFullDuplexVoiceSection(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;
            Release30DUiView v = EnsureView(view);

            Image card = DesktopUiTheme.CreatePanel(
                "FullDuplexVoiceCard", parent,
                theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            DesktopUiTheme.CreateText(
                "FullDuplexHdr", card.transform, theme, "Full-Duplex Voice (Hands-Free VAD & Barge-In)", 10.5f,
                DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

            v.FullDuplexToggle = DesktopUiTheme.CreateToggle(
                "FullDuplexToggle", card.transform, theme, "Hands-Free Full-Duplex VAD Listening", 11.5f, false);
            v.FullDuplexMicCycleButton = DesktopUiTheme.CreateButton(
                "FullDuplexMicBtn", card.transform, theme, "Mic: System Default",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, null, 24f, false, out v.FullDuplexMicLabel);
            v.FullDuplexBargeInSlider = DesktopUiTheme.CreateLabeledSlider(
                "BargeInSensitivitySlider", card.transform, theme, "Barge-In Echo-Gate (x Threshold)",
                3.0f, 5.5f, 3.0f, out v.FullDuplexBargeInValueText, DesktopUiTheme.AccentRose);
            v.FullDuplexBackChannelToggle = DesktopUiTheme.CreateToggle(
                "FullDuplexBackChannelToggle", card.transform, theme, "Natural Back-Channel Nods & Smile (mmhm)", 11f, true);
            v.FullDuplexStatusText = DesktopUiTheme.CreateText(
                "FullDuplexStatus", card.transform, theme,
                "Full-Duplex Off • Echo-gate >= 3.0x (ASMR Safe)",
                9.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: true);
        }

        internal static void BuildSingingKaraokeCard(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;
            Release30DUiView v = EnsureView(view);

            Image card = DesktopUiTheme.CreatePanel(
                "SingingKaraokeCard", parent,
                theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            card.gameObject.AddComponent<LayoutElement>().flexibleHeight = 0f;
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform hdrRow = DesktopUiTheme.CreateRow("SingingHdrRow", card.transform, 5f, 24f);
            TextMeshProUGUI hdr = DesktopUiTheme.CreateText(
                "SingingHdr", hdrRow, theme, "Singing / Karaoke Mode", 10.5f,
                DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            hdr.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.SingingImportLrcButton = DesktopUiTheme.CreateButton(
                "SingingImportLrcBtn", hdrRow, theme, "+ .lrc",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan,
                9.5f, 54f, 23f, pill: true, out _);
            v.SingingToggleButton = DesktopUiTheme.CreateButton(
                "SingingToggleBtn", hdrRow, theme, "Sing",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald,
                10f, 68f, 23f, pill: true, out v.SingingToggleLabel);

            UiBuilderPrimitives.AddButtonRows(card.transform, theme, new[]
            {
                ("Crystal Idol Chorus", "crystal_idol_chorus"),
                ("Moonlit Lullaby", "moonlit_lullaby")
            }, 2, DesktopUiTheme.AccentCyan, v.SingingSongButtons);

            v.SingingLyricLineText = DesktopUiTheme.CreateText(
                "SingingLyricText", card.transform, theme,
                "♪ Starlight shines across the frosted glass ♪",
                10f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Italic, wrap: true);
            v.SingingNextLyricLineText = DesktopUiTheme.CreateText(
                "SingingNextLyricText", card.transform, theme,
                "Next: ♪ Softly floating in the silver light ♪",
                8.8f, DesktopUiTheme.TextMuted, TextAlignmentOptions.Center, FontStyles.Italic, wrap: true);
            v.SingingStatusText = DesktopUiTheme.CreateText(
                "SingingStatusText", card.transform, theme,
                "Karaoke Ready • Formant vocal synth (no music ducking)",
                9.2f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
        }
    }
}

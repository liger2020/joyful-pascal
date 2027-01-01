using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Voice;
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
        public GameObject TabBroadcastBody;
        public Button VcamToggleButton;
        public TextMeshProUGUI VcamToggleLabel;
        public readonly Dictionary<CleanCaptureBackgroundMode, Button> VcamBgButtons =
            new Dictionary<CleanCaptureBackgroundMode, Button>();
        public readonly Dictionary<string, Button> VcamPresetButtons =
            new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Button VcamSpoutToggleButton;
        public TextMeshProUGUI VcamSpoutToggleLabel;
        public Button VcamDualCamToggleButton;
        public TextMeshProUGUI VcamDualCamToggleLabel;
        public TextMeshProUGUI VcamSpoutBadgeText;
        public TMP_InputField VcamUrlInput;
        public Button VcamCopyUrlButton;
        public TextMeshProUGUI VcamDriverBadgeText;
        public TextMeshProUGUI VcamStatusText;

        // U15 Isolated Broadcast Audio Stem Matrix
        public readonly Dictionary<AudioStemKind, Button> StemMuteButtons = new Dictionary<AudioStemKind, Button>();
        public readonly Dictionary<AudioStemKind, Button> StemSoloButtons = new Dictionary<AudioStemKind, Button>();
        public readonly Dictionary<AudioStemKind, Button> StemDeviceButtons = new Dictionary<AudioStemKind, Button>();
        public readonly Dictionary<AudioStemKind, TextMeshProUGUI> StemDeviceLabels = new Dictionary<AudioStemKind, TextMeshProUGUI>();
        public readonly Dictionary<AudioStemKind, Image> StemMeterFills = new Dictionary<AudioStemKind, Image>();
        public TextMeshProUGUI StemStatusText;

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
        private static readonly AudioStemKind[] AllStems =
            { AudioStemKind.Voice, AudioStemKind.Singing, AudioStemKind.Music, AudioStemKind.Ambience };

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

            Image card = UiBuilderPrimitives.CreateFeatureCard("GaussianSplatControlsCard", parent, theme, DesktopUiTheme.BorderCyan);
            UiBuilderPrimitives.CreateHeaderActionRow(
                "SplatHeaderRow", card.transform, theme,
                "SplatHdr", "3D Gaussian Splat Room", DesktopUiTheme.AccentCyan,
                "LoadSplatBtn", "Load .spz/.glb", DesktopUiTheme.AccentEmerald, 114f,
                out v.SplatLoadFileButton, out _,
                rowSpacing: 6f, rowHeight: 24f, titleFontSize: 10.5f, buttonFontSize: 9.5f,
                buttonHeight: 23f, buttonBgColor: DesktopUiTheme.ButtonActiveBg);

            v.SplatExposureSlider = DesktopUiTheme.CreateLabeledSlider("SplatExposureSlider", card.transform, theme, "Splat Exposure", 0.2f, 2.5f, 1.0f, out v.SplatExposureValueText, DesktopUiTheme.AccentAmber);
            v.SplatScaleSlider = DesktopUiTheme.CreateLabeledSlider("SplatScaleSlider", card.transform, theme, "Splat Scale", 0.3f, 2.2f, 1.0f, out v.SplatScaleValueText, DesktopUiTheme.AccentCyan);
            v.SplatStatusText = UiBuilderPrimitives.CreateWrappedText(
                "SplatStatusText", card.transform, theme, "Cozy Alcove (1600 splats) • Load .spz, KHR .glb, .splat, or .ply", 9.5f, DesktopUiTheme.TextMuted);
        }

        internal static void BuildBroadcastAndPacksTab(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;
            Release30DUiView v = EnsureView(view);

            RectTransform tabRoot = DesktopUiTheme.CreateColumn("TabBroadcastBody", parent, 0f);
            UiBuilderPrimitives.GetOrAddLayoutElement(tabRoot.gameObject).flexibleHeight = 1f;

            ScrollRect tabScroll = DesktopUiTheme.CreateScrollView("TabBroadcastScroll", tabRoot, theme, new Color(0f, 0f, 0f, 0f), out RectTransform col);
            LayoutElement tabScrollLe = UiBuilderPrimitives.GetOrAddLayoutElement(tabScroll.gameObject);
            tabScrollLe.flexibleHeight = 1f;
            tabScrollLe.minHeight = 200f;
            VerticalLayoutGroup scrollVlg = col.GetComponent<VerticalLayoutGroup>();
            if (scrollVlg != null)
            {
                scrollVlg.padding = new RectOffset(0, 4, 0, 4);
                scrollVlg.spacing = 5f;
            }

            BuildVirtualCamCard(col, theme, v);
            BuildAudioStemsCard(col, theme, v);

            UiBuilderPrimitives.CreateHeaderActionRow(
                "ModPackHdrRow", col, theme,
                "ModPackTitle", "Creator Mod Packs (.miyukipack / .zip)", DesktopUiTheme.AccentRose,
                "ImportModPackBtn", "+ Import Mod Pack", DesktopUiTheme.AccentEmerald, 120f,
                out v.ModPackImportButton, out _,
                rowSpacing: 6f, rowHeight: 24f, titleFontSize: 10.5f, buttonFontSize: 9.5f,
                buttonHeight: 23f, buttonBgColor: DesktopUiTheme.ButtonActiveBg);
            v.ModPackStatusText = UiBuilderPrimitives.CreateWrappedText(
                "ModPackStatus", col, theme, "Import voice packs, 3DGS rooms, dances, or .vrm bundles.", 9.2f, DesktopUiTheme.TextMuted);

            ScrollRect packScroll = DesktopUiTheme.CreateScrollView("ModPacksScroll", col, theme, DesktopUiTheme.InputBg, out v.ModPackListContent);
            LayoutElement pl = UiBuilderPrimitives.GetOrAddLayoutElement(packScroll.gameObject);
            pl.flexibleHeight = 0f;
            pl.minHeight = 76f;
            pl.preferredHeight = 84f;

            v.TabBroadcastBody = tabRoot.gameObject;
        }

        private static void BuildVirtualCamCard(Transform col, DesktopUiThemeResources theme, Release30DUiView v)
        {
            Image vcamCard = UiBuilderPrimitives.CreateFeatureCard("VirtualCamCard", col, theme, DesktopUiTheme.BorderCyan);
            UiBuilderPrimitives.GetOrAddLayoutElement(vcamCard.gameObject).flexibleHeight = 0f;
            Transform root = vcamCard.transform;

            UiBuilderPrimitives.CreateHeaderActionRow(
                "VcamHdrRow", root, theme,
                "VcamTitle", "OBS Virtual Camera Output", DesktopUiTheme.AccentCyan,
                "VcamToggleBtn", "Start Output", DesktopUiTheme.AccentEmerald, 96f,
                out v.VcamToggleButton, out v.VcamToggleLabel,
                rowSpacing: 6f, rowHeight: 24f, titleFontSize: 10.5f, buttonFontSize: 9.5f,
                buttonHeight: 23f, buttonBgColor: DesktopUiTheme.ButtonActiveBg);

            UiBuilderPrimitives.AddEnumButtonRows(root, theme, new[]
            {
                ("Studio", CleanCaptureBackgroundMode.Studio),
                ("Chroma Green", CleanCaptureBackgroundMode.ChromaGreen),
                ("Chroma Blue", CleanCaptureBackgroundMode.ChromaBlue),
                ("Alpha", CleanCaptureBackgroundMode.TransparentAlpha)
            }, 4, DesktopUiTheme.TextPrimary, v.VcamBgButtons);

            RectTransform spoutRow = DesktopUiTheme.CreateRow("VcamSpoutRow", root, 4f, 23f);
            v.VcamSpoutToggleButton = UiBuilderPrimitives.CreateFlexButton("VcamSpoutToggleBtn", spoutRow, theme, "Spout2 DX11: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.2f, 22f, out v.VcamSpoutToggleLabel);
            v.VcamDualCamToggleButton = UiBuilderPrimitives.CreateFlexButton("VcamDualCamToggleBtn", spoutRow, theme, "Dual-Cam Face: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.2f, 22f, out v.VcamDualCamToggleLabel);

            UiBuilderPrimitives.AddButtonRows(root, theme, new[]
            {
                ("1080p60", "1080p60"), ("1440p60", "1440p60"), ("4K60 Alpha", "4K60")
            }, 3, DesktopUiTheme.AccentCyan, v.VcamPresetButtons);

            v.VcamSpoutBadgeText = UiBuilderPrimitives.CreateWrappedText(
                "VcamSpoutBadge", root, theme, "Zero-Copy Spout2: Standby (DX11 Straight-Alpha • Zero Readback)", 9.0f, DesktopUiTheme.AccentCyan, FontStyles.Bold);

            RectTransform urlRow = DesktopUiTheme.CreateRow("VcamUrlRow", root, 4f, 25f);
            v.VcamUrlInput = DesktopUiTheme.CreateInputField("VcamUrlInput", urlRow, theme, "OBS Browser Source URL (start to generate)...", 9.5f, false, 25f);
            v.VcamUrlInput.readOnly = true;
            v.VcamCopyUrlButton = DesktopUiTheme.CreateButton("VcamCopyBtn", urlRow, theme, "Copy URL", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 68f, 24f, pill: true, out _);

            v.VcamDriverBadgeText = UiBuilderPrimitives.CreateWrappedText(
                "VcamDriverBadge", root, theme, "Driver Bridge: OBS Browser Source Ready (Zero-Driver)", 9.0f, DesktopUiTheme.AccentAmber, FontStyles.Bold);
            v.VcamStatusText = UiBuilderPrimitives.CreateWrappedText(
                "VcamStatusText", root, theme, "Stopped • Spout2 DX11 4K60 or Loopback 127.0.0.1 fallback", 9.0f, DesktopUiTheme.TextMuted);
            UiBuilderPrimitives.CreateWrappedText(
                "VcamVoiceVoxCreditNote", root, theme, "VOICEVOX Credit Notice: Credit the Japanese voice character when streaming or publishing audio.",
                8.2f, DesktopUiTheme.TextMuted, FontStyles.Italic);
        }

        private static void BuildAudioStemsCard(Transform col, DesktopUiThemeResources theme, Release30DUiView v)
        {
            Image stemCard = UiBuilderPrimitives.CreateFeatureCard("AudioStemsCard", col, theme, DesktopUiTheme.BorderCyan, spacing: 3f, padH: 8, padV: 5);
            UiBuilderPrimitives.GetOrAddLayoutElement(stemCard.gameObject).flexibleHeight = 0f;
            Transform root = stemCard.transform;

            UiBuilderPrimitives.CreateSectionHeader("AudioStemsTitle", root, theme, "Isolated Broadcast Audio Stems (OBS / Virtual Cable)", DesktopUiTheme.AccentEmerald, 10.0f);

            for (int i = 0; i < AllStems.Length; i++)
            {
                AudioStemKind kind = AllStems[i];
                RectTransform sRow = DesktopUiTheme.CreateRow($"StemRow_{kind}", root, 4f, 21f);
                TextMeshProUGUI lbl = UiBuilderPrimitives.CreateSectionHeader($"StemName_{kind}", sRow, theme, kind.ToString(), DesktopUiTheme.TextPrimary, 9.0f);
                UiBuilderPrimitives.GetOrAddLayoutElement(lbl.gameObject).preferredWidth = 58f;

                Image meterBg = DesktopUiTheme.CreatePanel($"StemMeterBg_{kind}", sRow, theme.RoundedPanelSprite, DesktopUiTheme.InputBg, null, default, raycastTarget: false);
                LayoutElement mLe = UiBuilderPrimitives.GetOrAddLayoutElement(meterBg.gameObject);
                mLe.preferredWidth = 42f;
                mLe.preferredHeight = 10f;
                var fillGo = new GameObject($"StemMeterFill_{kind}", typeof(RectTransform), typeof(Image));
                fillGo.transform.SetParent(meterBg.transform, false);
                RectTransform fillRt = fillGo.GetComponent<RectTransform>();
                fillRt.anchorMin = Vector2.zero;
                fillRt.anchorMax = new Vector2(0.05f, 1f);
                fillRt.offsetMin = Vector2.zero;
                fillRt.offsetMax = Vector2.zero;
                Image fillImg = fillGo.GetComponent<Image>();
                fillImg.color = DesktopUiTheme.AccentEmerald;
                fillImg.raycastTarget = false;
                v.StemMeterFills[kind] = fillImg;

                v.StemMuteButtons[kind] = DesktopUiTheme.CreateButton($"StemMute_{kind}", sRow, theme, "M", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.8f, 24f, 20f, pill: true, out _);
                v.StemSoloButtons[kind] = DesktopUiTheme.CreateButton($"StemSolo_{kind}", sRow, theme, "S", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.8f, 24f, 20f, pill: true, out _);
                v.StemDeviceButtons[kind] = UiBuilderPrimitives.CreateFlexButton(
                    $"StemDev_{kind}", sRow, theme, "Default Mix", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.6f, 20f, out TextMeshProUGUI devLbl, truncateLabel: true);
                v.StemDeviceLabels[kind] = devLbl;
            }

            v.StemStatusText = UiBuilderPrimitives.CreateWrappedText(
                "StemStatusText", root, theme,
                "Post-ASMR taps active • Kokoro/VOICEVOX/bundled audio routes per-stem (SAPI 5 fallback uses Windows default).",
                8.3f, DesktopUiTheme.TextMuted, FontStyles.Italic);
        }

        internal static void BuildFullDuplexVoiceSection(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;
            Release30DUiView v = EnsureView(view);

            Image card = UiBuilderPrimitives.CreateFeatureCard("FullDuplexVoiceCard", parent, theme, DesktopUiTheme.BorderCyan);
            Transform root = card.transform;
            UiBuilderPrimitives.CreateSectionHeader("FullDuplexHdr", root, theme, "Full-Duplex Voice (Hands-Free VAD & Barge-In)", DesktopUiTheme.AccentCyan);
            v.FullDuplexToggle = DesktopUiTheme.CreateToggle("FullDuplexToggle", root, theme, "Hands-Free Full-Duplex VAD Listening", 11.5f, false);
            v.FullDuplexMicCycleButton = DesktopUiTheme.CreateButton("FullDuplexMicBtn", root, theme, "Mic: System Default", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, null, 24f, false, out v.FullDuplexMicLabel);
            v.FullDuplexBargeInSlider = DesktopUiTheme.CreateLabeledSlider("BargeInSensitivitySlider", root, theme, "Barge-In Echo-Gate (x Threshold)", 3.0f, 5.5f, 3.0f, out v.FullDuplexBargeInValueText, DesktopUiTheme.AccentRose);
            v.FullDuplexBackChannelToggle = DesktopUiTheme.CreateToggle("FullDuplexBackChannelToggle", root, theme, "Natural Back-Channel Nods & Smile (mmhm)", 11f, true);
            v.FullDuplexStatusText = UiBuilderPrimitives.CreateWrappedText("FullDuplexStatus", root, theme, "Full-Duplex Off • Echo-gate >= 3.0x (ASMR Safe)", 9.5f, DesktopUiTheme.AccentAmber, FontStyles.Bold);
        }

        internal static void BuildSingingKaraokeCard(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;
            Release30DUiView v = EnsureView(view);

            Image card = UiBuilderPrimitives.CreateFeatureCard("SingingKaraokeCard", parent, theme, DesktopUiTheme.BorderCyan);
            UiBuilderPrimitives.GetOrAddLayoutElement(card.gameObject).flexibleHeight = 0f;
            Transform root = card.transform;

            RectTransform hdrRow = DesktopUiTheme.CreateRow("SingingHdrRow", root, 5f, 24f);
            TextMeshProUGUI hdr = UiBuilderPrimitives.CreateSectionHeader("SingingHdr", hdrRow, theme, "Singing / Karaoke Mode", DesktopUiTheme.AccentRose);
            UiBuilderPrimitives.GetOrAddLayoutElement(hdr.gameObject).flexibleWidth = 1f;
            v.SingingImportLrcButton = DesktopUiTheme.CreateButton("SingingImportLrcBtn", hdrRow, theme, "+ .lrc", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 54f, 23f, pill: true, out _);
            v.SingingToggleButton = DesktopUiTheme.CreateButton("SingingToggleBtn", hdrRow, theme, "Sing", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, 68f, 23f, pill: true, out v.SingingToggleLabel);

            UiBuilderPrimitives.AddButtonRows(root, theme, new[]
            {
                ("Crystal Idol Chorus", "crystal_idol_chorus"),
                ("Moonlit Lullaby", "moonlit_lullaby")
            }, 2, DesktopUiTheme.AccentCyan, v.SingingSongButtons);

            v.SingingLyricLineText = UiBuilderPrimitives.CreateWrappedText("SingingLyricText", root, theme, "♪ Starlight shines across the frosted glass ♪", 10f, DesktopUiTheme.TextPrimary, FontStyles.Italic, TextAlignmentOptions.Center);
            v.SingingNextLyricLineText = UiBuilderPrimitives.CreateWrappedText("SingingNextLyricText", root, theme, "Next: ♪ Softly floating in the silver light ♪", 8.8f, DesktopUiTheme.TextMuted, FontStyles.Italic, TextAlignmentOptions.Center);
            v.SingingStatusText = UiBuilderPrimitives.CreateWrappedText("SingingStatusText", root, theme, "Karaoke Ready • Formant vocal synth (no music ducking)", 9.2f, DesktopUiTheme.TextMuted);

            StudioSingingV2Builder.BuildSingingV2SubPanel(root, theme, view);
        }
    }
}

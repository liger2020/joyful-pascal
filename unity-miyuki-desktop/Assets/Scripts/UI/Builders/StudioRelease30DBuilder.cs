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
        public Image TabBroadcastBg;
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
                "LoadSplatBtn", hdrRow, theme, "Load .spz/.glb",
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
                "Cozy Alcove (1600 splats) • Load .spz, KHR .glb, .splat, or .ply",
                9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
        }

        internal static void BuildBroadcastAndPacksTab(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;
            Release30DUiView v = EnsureView(view);

            RectTransform tabRoot = DesktopUiTheme.CreateColumn("TabBroadcastBody", parent, 0f);
            tabRoot.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            // Wrap Broadcast & Mod Packs inside a vertical ScrollRect so all 3 sections
            // (OBS Virtual Camera 2.0, Isolated Audio Stems, Creator Mod Packs) fit cleanly inside 428x476
            ScrollRect tabScroll = DesktopUiTheme.CreateScrollView(
                "TabBroadcastScroll", tabRoot, theme, new Color(0f, 0f, 0f, 0f), out RectTransform col);
            LayoutElement tabScrollLe = tabScroll.gameObject.AddComponent<LayoutElement>();
            tabScrollLe.flexibleHeight = 1f;
            tabScrollLe.minHeight = 200f;
            VerticalLayoutGroup scrollVlg = col.GetComponent<VerticalLayoutGroup>();
            if (scrollVlg != null)
            {
                scrollVlg.padding = new RectOffset(0, 4, 0, 4);
                scrollVlg.spacing = 5f;
            }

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

            RectTransform spoutRow = DesktopUiTheme.CreateRow("VcamSpoutRow", vcamCard.transform, 4f, 23f);
            v.VcamSpoutToggleButton = DesktopUiTheme.CreateButton(
                "VcamSpoutToggleBtn", spoutRow, theme, "Spout2 DX11: On",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.2f, null, 22f, pill: true, out v.VcamSpoutToggleLabel);
            v.VcamSpoutToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.VcamDualCamToggleButton = DesktopUiTheme.CreateButton(
                "VcamDualCamToggleBtn", spoutRow, theme, "Dual-Cam Face: Off",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.2f, null, 22f, pill: true, out v.VcamDualCamToggleLabel);
            v.VcamDualCamToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            var presetSpecs = new[]
            {
                ("1080p60", "1080p60"),
                ("1440p60", "1440p60"),
                ("4K60 Alpha", "4K60")
            };
            UiBuilderPrimitives.AddButtonRows(vcamCard.transform, theme, presetSpecs, 3, DesktopUiTheme.AccentCyan, v.VcamPresetButtons);

            v.VcamSpoutBadgeText = DesktopUiTheme.CreateText(
                "VcamSpoutBadge", vcamCard.transform, theme,
                "Zero-Copy Spout2: Standby (DX11 Straight-Alpha • Zero Readback)",
                9.0f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: true);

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
                9.0f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: true);
            v.VcamStatusText = DesktopUiTheme.CreateText(
                "VcamStatusText", vcamCard.transform, theme,
                "Stopped • Spout2 DX11 4K60 or Loopback 127.0.0.1 fallback",
                9.0f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
            DesktopUiTheme.CreateText(
                "VcamVoiceVoxCreditNote", vcamCard.transform, theme,
                "VOICEVOX Credit Notice: Credit the Japanese voice character when streaming or publishing audio.",
                8.2f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Italic, wrap: true);

            // Section 1B: Isolated Broadcast Audio Stems (Voice / Singing / Music / Ambience)
            Image stemCard = DesktopUiTheme.CreatePanel(
                "AudioStemsCard", col,
                theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            stemCard.gameObject.AddComponent<LayoutElement>().flexibleHeight = 0f;
            var stemVlg = stemCard.gameObject.AddComponent<VerticalLayoutGroup>();
            stemVlg.padding = new RectOffset(8, 8, 5, 5);
            stemVlg.spacing = 3f;
            stemVlg.childForceExpandWidth = true;
            stemVlg.childForceExpandHeight = false;
            stemVlg.childControlWidth = true;
            stemVlg.childControlHeight = true;

            DesktopUiTheme.CreateText(
                "AudioStemsTitle", stemCard.transform, theme,
                "Isolated Broadcast Audio Stems (OBS / Virtual Cable)",
                10.0f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

            AudioStemKind[] allStems = { AudioStemKind.Voice, AudioStemKind.Singing, AudioStemKind.Music, AudioStemKind.Ambience };
            for (int i = 0; i < allStems.Length; i++)
            {
                AudioStemKind kind = allStems[i];
                RectTransform sRow = DesktopUiTheme.CreateRow($"StemRow_{kind}", stemCard.transform, 4f, 21f);
                TextMeshProUGUI lbl = DesktopUiTheme.CreateText(
                    $"StemName_{kind}", sRow, theme, kind.ToString(),
                    9.0f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
                LayoutElement lblLe = lbl.gameObject.AddComponent<LayoutElement>();
                lblLe.preferredWidth = 58f;

                // Mini live peak meter bar
                Image meterBg = DesktopUiTheme.CreatePanel(
                    $"StemMeterBg_{kind}", sRow, theme.RoundedPanelSprite, DesktopUiTheme.InputBg, null, default, raycastTarget: false);
                LayoutElement mLe = meterBg.gameObject.AddComponent<LayoutElement>();
                mLe.preferredWidth = 42f;
                mLe.preferredHeight = 10f;
                GameObject fillGo = new GameObject($"StemMeterFill_{kind}", typeof(RectTransform), typeof(Image));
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

                v.StemMuteButtons[kind] = DesktopUiTheme.CreateButton(
                    $"StemMute_{kind}", sRow, theme, "M",
                    DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.8f, 24f, 20f, pill: true, out _);
                v.StemSoloButtons[kind] = DesktopUiTheme.CreateButton(
                    $"StemSolo_{kind}", sRow, theme, "S",
                    DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.8f, 24f, 20f, pill: true, out _);
                v.StemDeviceButtons[kind] = DesktopUiTheme.CreateButton(
                    $"StemDev_{kind}", sRow, theme, "Default Mix",
                    DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.6f, null, 20f, pill: true, out TextMeshProUGUI devLbl);
                v.StemDeviceButtons[kind].gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                if (devLbl != null) devLbl.overflowMode = TextOverflowModes.Truncate;
                v.StemDeviceLabels[kind] = devLbl;
            }

            v.StemStatusText = DesktopUiTheme.CreateText(
                "StemStatusText", stemCard.transform, theme,
                "Post-ASMR taps active • Kokoro/VOICEVOX/bundled audio routes per-stem (SAPI 5 fallback uses Windows default).",
                8.3f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Italic, wrap: true);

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
            pl.flexibleHeight = 0f;
            pl.minHeight = 76f;
            pl.preferredHeight = 84f;

            v.TabBroadcastBody = tabRoot.gameObject;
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

            StudioSingingV2Builder.BuildSingingV2SubPanel(card.transform, theme, view);
        }
    }
}

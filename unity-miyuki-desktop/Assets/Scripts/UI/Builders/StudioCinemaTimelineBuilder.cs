using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Builds U16 Non-Linear MV Timeline 2.0 editor controls, 4K60 HDR10 AV1/HEVC export selectors,
    /// and Photo Studio 2.0 HDR Burst / Aspect Crop / Dance Scrub controls inside Creative Studio.
    /// </summary>
    internal static class StudioCinemaTimelineBuilder
    {
        internal static CinemaTimelineUiView EnsureView(CreativeStudioModalView v)
        {
            return v.CinemaView ??= new CinemaTimelineUiView();
        }

        private static LayoutElement GetOrAddLayoutElement(GameObject go)
        {
            return go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
        }

        internal static void BuildMvModeSwitcherAndTimelinePanel(
            Transform mvTabCol,
            DesktopUiThemeResources theme,
            CreativeStudioModalView v,
            out RectTransform presetsCol)
        {
            CinemaTimelineUiView cv = EnsureView(v);

            RectTransform modeRow = DesktopUiTheme.CreateRow("MvModeSwitchRow", mvTabCol, 4f, 24f);
            cv.MvModePresetsButton = DesktopUiTheme.CreateButton(
                "MvModePresetsBtn", modeRow, theme, "Presets",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.5f, null, 23f, pill: true, out _);
            GetOrAddLayoutElement(cv.MvModePresetsButton.gameObject).flexibleWidth = 1f;
            cv.MvModeTimelineButton = DesktopUiTheme.CreateButton(
                "MvModeTimelineBtn", modeRow, theme, "Timeline 2.0",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.5f, null, 23f, pill: true, out _);
            GetOrAddLayoutElement(cv.MvModeTimelineButton.gameObject).flexibleWidth = 1f;

            presetsCol = DesktopUiTheme.CreateColumn("MvPresetsPanel", mvTabCol, 5f);
            cv.MvPresetsPanelRoot = presetsCol.gameObject;

            RectTransform tlCol = DesktopUiTheme.CreateColumn("MvTimelinePanel", mvTabCol, 4f);
            RectTransform topActions = DesktopUiTheme.CreateRow("TlTopRow", tlCol, 4f, 24f);
            cv.ConvertPresetToTimelineButton = DesktopUiTheme.CreateButton(
                "TlConvertBtn", topActions, theme, "Convert Preset -> Timeline",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9f, null, 23f, pill: true, out _);
            GetOrAddLayoutElement(cv.ConvertPresetToTimelineButton.gameObject).flexibleWidth = 1.4f;
            cv.BeatSnapToggleButton = DesktopUiTheme.CreateButton(
                "TlSnapBtn", topActions, theme, "Snap: 1/4 Beat",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9f, null, 23f, pill: true, out cv.BeatSnapToggleLabel);
            GetOrAddLayoutElement(cv.BeatSnapToggleButton.gameObject).flexibleWidth = 0.85f;

            cv.BeatScrubSlider = DesktopUiTheme.CreateLabeledSlider(
                "TlBeatScrub", tlCol, theme, "Playhead Beat", 0f, 32f, 0f,
                out cv.BeatScrubValueText, DesktopUiTheme.AccentCyan);
            cv.BeatScrubValueText.text = "0.00b";

            RectTransform kfRow = DesktopUiTheme.CreateRow("TlKfRow", tlCol, 4f, 23f);
            cv.AddSplineKeyframeButton = DesktopUiTheme.CreateButton(
                "TlAddSplineBtn", kfRow, theme, "+ Spline KF",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9f, null, 22f, pill: true, out _);
            GetOrAddLayoutElement(cv.AddSplineKeyframeButton.gameObject).flexibleWidth = 1f;
            cv.AddHardCutKeyframeButton = DesktopUiTheme.CreateButton(
                "TlAddCutBtn", kfRow, theme, "+ Hard Cut",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9f, null, 22f, pill: true, out _);
            GetOrAddLayoutElement(cv.AddHardCutKeyframeButton.gameObject).flexibleWidth = 1f;
            cv.DeleteKeyframeButton = DesktopUiTheme.CreateButton(
                "TlDelKfBtn", kfRow, theme, "Del KF",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9f, 56f, 22f, false, out _);

            DesktopUiTheme.CreateText("TlCuesHdr", tlCol, theme, "Add Mid-Song Cue at Playhead", 9.2f,
                DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(tlCol, theme, new[]
            {
                ("Outfit", "Wardrobe"),
                ("Stage", "Stage"),
                ("Weather", "Weather"),
                ("Mood", "Expression"),
                ("Sparkle", "SparkleBurst")
            }, 5, DesktopUiTheme.TextPrimary, cv.CueQuickButtons);

            cv.TimelineSummaryText = DesktopUiTheme.CreateText(
                "TlSummary", tlCol, theme, "4 Camera KFs • 0 Cues • Centripetal Catmull-Rom", 8.8f,
                DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, wrap: true);

            tlCol.gameObject.SetActive(false);
            cv.MvTimelinePanelRoot = tlCol.gameObject;
        }

        internal static void BuildMvExportOptionsRow(
            Transform mvTabCol,
            DesktopUiThemeResources theme,
            CreativeStudioModalView v)
        {
            CinemaTimelineUiView cv = EnsureView(v);
            RectTransform expOpts = DesktopUiTheme.CreateRow("MvExportOptsRow", mvTabCol, 4f, 23f);
            cv.ExportResToggleButton = DesktopUiTheme.CreateButton(
                "MvResBtn", expOpts, theme, "1080p60",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9f, null, 22f, false, out cv.ExportResToggleLabel);
            GetOrAddLayoutElement(cv.ExportResToggleButton.gameObject).flexibleWidth = 1f;

            cv.ExportCodecToggleButton = DesktopUiTheme.CreateButton(
                "MvCodecBtn", expOpts, theme, "Codec: Auto",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9f, null, 22f, false, out cv.ExportCodecToggleLabel);
            GetOrAddLayoutElement(cv.ExportCodecToggleButton.gameObject).flexibleWidth = 1.15f;

            cv.ExportHdr10ToggleButton = DesktopUiTheme.CreateButton(
                "MvHdr10Btn", expOpts, theme, "HDR10: Off",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9f, null, 22f, false, out cv.ExportHdr10ToggleLabel);
            GetOrAddLayoutElement(cv.ExportHdr10ToggleButton.gameObject).flexibleWidth = 1f;
        }

        internal static void BuildPhotoHdrBurstPanel(
            Transform photoCol,
            Transform photoTopRow,
            DesktopUiThemeResources theme,
            CreativeStudioModalView v)
        {
            CinemaTimelineUiView cv = EnsureView(v);

            cv.PhotoSubHdrButton = DesktopUiTheme.CreateButton(
                "PhotoSubHdrBtn", photoTopRow, theme, "HDR",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.2f, 44f, 25f, pill: true, out _);

            RectTransform hdrCol = DesktopUiTheme.CreateColumn("PhotoHdrBurstPanel", photoCol, 4f);
            UiBuilderPrimitives.AddButtonRows(hdrCol, theme, new[]
            {
                ("16:9", "Ratio16x9"),
                ("9:16", "Ratio9x16"),
                ("1:1", "Ratio1x1"),
                ("2.39:1", "Ratio239x1")
            }, 4, DesktopUiTheme.AccentCyan, cv.PhotoAspectButtons);

            RectTransform burstRow = DesktopUiTheme.CreateRow("PhotoBurstOptsRow", hdrCol, 4f, 24f);
            cv.PhotoBracketToggleButton = DesktopUiTheme.CreateButton(
                "PhotoBracketBtn", burstRow, theme, "3 EV (±1.5)",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 9f, null, 23f, pill: true, out cv.PhotoBracketToggleLabel);
            GetOrAddLayoutElement(cv.PhotoBracketToggleButton.gameObject).flexibleWidth = 1f;

            cv.PhotoExrToggleButton = DesktopUiTheme.CreateButton(
                "PhotoExrBtn", burstRow, theme, "16-bit EXR: Off",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9f, null, 23f, pill: true, out cv.PhotoExrToggleLabel);
            GetOrAddLayoutElement(cv.PhotoExrToggleButton.gameObject).flexibleWidth = 1f;

            cv.PhotoDanceScrubSlider = DesktopUiTheme.CreateLabeledSlider(
                "PhotoDanceScrub", hdrCol, theme, "Pose Scrub (s)", 0f, 16f, 0f,
                out cv.PhotoDanceScrubValueText, DesktopUiTheme.AccentRose);
            cv.PhotoDanceScrubValueText.text = "0.00s";

            cv.PhotoCaptureHdrBurstButton = DesktopUiTheme.CreateButton(
                "SnapHdrBurstBtn", hdrCol, theme, "Capture HDR Burst (Mertens Fusion)",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, null, 25f, pill: true, out _);

            hdrCol.gameObject.SetActive(false);
            cv.PhotoHdrPanelRoot = hdrCol.gameObject;
        }
    }
}

using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// UI view bindings for U16 Non-Linear MV Timeline 2.0 &amp; Photo Studio 2.0 HDR Burst,
    /// mounted inside <see cref="CreativeStudioModalView"/> with zero additions to DesktopUiView.cs.
    /// </summary>
    public sealed class CinemaTimelineUiView
    {
        // MV Tab Mode Switcher (Presets | Timeline 2.0)
        public Button MvModePresetsButton;
        public Button MvModeTimelineButton;
        public GameObject MvPresetsPanelRoot;
        public GameObject MvTimelinePanelRoot;

        // MV Timeline 2.0 Editor Controls
        public Button ConvertPresetToTimelineButton;
        public Button BeatSnapToggleButton;
        public TextMeshProUGUI BeatSnapToggleLabel;
        public Slider BeatScrubSlider;
        public TextMeshProUGUI BeatScrubValueText;
        public Button AddSplineKeyframeButton;
        public Button AddHardCutKeyframeButton;
        public Button DeleteKeyframeButton;
        public readonly Dictionary<string, Button> CueQuickButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public TextMeshProUGUI TimelineSummaryText;

        // MV 4K60 HDR10 AV1/HEVC Export Bar
        public Button ExportResToggleButton;
        public TextMeshProUGUI ExportResToggleLabel;
        public Button ExportCodecToggleButton;
        public TextMeshProUGUI ExportCodecToggleLabel;
        public Button ExportHdr10ToggleButton;
        public TextMeshProUGUI ExportHdr10ToggleLabel;

        // Photo Tab 3rd Sub-Panel (HDR Burst & Aspect Ratio / Dance Scrub)
        public Button PhotoSubHdrButton;
        public GameObject PhotoHdrPanelRoot;
        public readonly Dictionary<string, Button> PhotoAspectButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Button PhotoBracketToggleButton;
        public TextMeshProUGUI PhotoBracketToggleLabel;
        public Button PhotoExrToggleButton;
        public TextMeshProUGUI PhotoExrToggleLabel;
        public Slider PhotoDanceScrubSlider;
        public TextMeshProUGUI PhotoDanceScrubValueText;
        public Button PhotoCaptureHdrBurstButton;
    }
}

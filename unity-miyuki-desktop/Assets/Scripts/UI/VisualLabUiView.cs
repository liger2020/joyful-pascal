using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// View references for the Live Dual-Style Shader Lab (U4) collapsible card inside Settings -> Avatar
    /// and the Re-Bake Face SDF action inside the Import Calibration modal.
    /// </summary>
    public sealed class VisualLabUiView
    {
        public GameObject SectionRoot;
        public Button ToggleBodyButton;
        public TextMeshProUGUI ToggleBodyLabel;
        public GameObject BodyRoot;

        public TextMeshProUGUI SdfBadgeText;
        public TextMeshProUGUI StatusText;
        public Button StyleToggleButton;
        public TextMeshProUGUI StyleToggleLabel;
        public Button RebakeSdfButton;
        public Button ResetButton;

        public readonly Dictionary<string, Button> PresetButtons = new Dictionary<string, Button>();
        public readonly Dictionary<string, Button> LumenTierButtons = new Dictionary<string, Button>();
        public TextMeshProUGUI LumenStatusText;

        public Slider SdfSoftnessSlider;
        public TextMeshProUGUI SdfSoftnessValueText;

        public Slider CoralSssSlider;
        public TextMeshProUGUI CoralSssValueText;

        public Slider PbrSkinSssSlider;
        public TextMeshProUGUI PbrSkinSssValueText;

        public Slider RimScaleSlider;
        public TextMeshProUGUI RimScaleValueText;

        public Slider OutlineScaleSlider;
        public TextMeshProUGUI OutlineScaleValueText;

        public Slider HairAnisoSlider;
        public TextMeshProUGUI HairAnisoValueText;

        public Slider MicroCreaseSlider;
        public TextMeshProUGUI MicroCreaseValueText;

        public Slider TearMeniscusSlider;
        public TextMeshProUGUI TearMeniscusValueText;

        public Slider BlushBoostSlider;
        public TextMeshProUGUI BlushBoostValueText;

        // Import Calibration modal 1-click Face SDF re-bake button
        public Button ImportCalibRebakeSdfButton;

        // Round 1 (#42 / C14) Mood Weather Engine card inside Environment modal
        public readonly MoodWeatherUiView MoodWeatherView = new MoodWeatherUiView();

        // Round 2 (#23 / F4) Gentle Sense Fatigue Guardian card inside Settings -> Voice & Desktop tab
        public GentleSenseUiView GentleSenseView;

        // Round 3 (#14 / C2) Deep-Work Flow Guardian card inside Environment & Soundscape modal
        public FlowGuardianUiView FlowGuardianView;

        // Round 4 (#17 / C6) Bio-Synchronized ASMR Sleep Sanctuary card inside Playlist modal
        public SleepSanctuaryUiView SleepSanctuaryView;

        // Feature #9 (U9) Neural SVS 2.0 & Sequential Squad Harmony sub-panel inside Singing card
        public SingingV2UiView SingingV2View;

        // Feature #16 (C5) Digital Twin Reality Lock (+ Chameleon Light & Room Acoustics) inside Environment modal
        public RealityLockUiView RealityLockView;

        // Feature #21 (F1) Head-Tracked 3D Desk Window & Optional Light-Field Parallax inside Settings -> Avatar
        public DeskWindow3DUiView DeskWindow3DView;

        // Feature #22 (F2) Silent Micro-Gesture & Haptic Pocket Link ("Quiet Pulse") inside LAN Mesh modal
        public QuietPulseUiView QuietPulseView;
    }
}

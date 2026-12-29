using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// View references for the Round 1 (#42 / C14) Mood Weather Engine card inside
    /// the Environment &amp; Soundscape modal (attached via VisualLabUiView so DesktopUiView stays &lt; 700 lines).
    /// </summary>
    public sealed class MoodWeatherUiView
    {
        public GameObject CardRoot;
        public Button AutoToggleButton;
        public TextMeshProUGUI AutoToggleLabel;
        public Button LockStageButton;
        public TextMeshProUGUI LockStageLabel;
        public Slider IntensitySlider;
        public TextMeshProUGUI IntensityValueText;
        public TextMeshProUGUI ReasonText;
        public readonly Dictionary<string, Button> AtmosphereButtons = new Dictionary<string, Button>();
    }
}

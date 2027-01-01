using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    public sealed partial class DesktopUiView
    {
        // Studio Dance Mini-Transport & Selector (Phase 14)
        public GameObject StudioDanceBarRoot;
        public RectTransform StudioDanceBarRect;
        public readonly Dictionary<string, Button> DanceRoutineButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Button DanceImportButton;
        public Button DanceStudioOpenButton;
        public Button DanceStageButton;
        public TextMeshProUGUI DanceStageLabel;
        public Button DanceMvCamButton;
        public TextMeshProUGUI DanceMvCamLabel;
        public Button DanceExitButton;

        // Round 2.4-C Custom Dance Studio Drawer (ActiveDrawer.DanceStudio = 13)
        public GameObject DanceStudioModalRoot;
        public RectTransform DanceStudioModalRect;
        public Button DanceStudioCloseButton;
        public Button DanceStudioBpmDownButton;
        public Button DanceStudioBpmUpButton;
        public TextMeshProUGUI DanceStudioBpmLabel;
        public TMP_InputField DanceStudioPromptInput;
        public Button DanceStudioGenerateButton;
        public TextMeshProUGUI DanceStudioStatusText;
        public readonly Dictionary<string, Button> DanceStudioBrushButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly List<Button> DanceStudioBeatButtons = new List<Button>(16);
        public readonly List<TextMeshProUGUI> DanceStudioBeatLabels = new List<TextMeshProUGUI>(16);
        public Button DanceStudioPlayButton;
        public Button DanceStudioSaveButton;
        public Button DanceStudioMixamoImportButton;
        public Button DanceStudioExitDanceButton;

        // Release 3.0-A Squad & Shared-Room Modal + Pills (ActiveDrawer.RosterAndGroup = 15)
        public GameObject RosterGroupModalRoot;
        public RectTransform RosterGroupModalRect;
        public RosterGroupModalView RosterGroupView;
        public GameObject StudioSquadPillRoot;
        public RectTransform StudioSquadPillRect;
        public CanvasGroup StudioSquadPillGroup;
        public Button StudioSquadPillButton;
        public TextMeshProUGUI StudioSquadPillLabel;
        public Button SettingsSquadButton;
        public Button SettingsWatchRagButton;

        // Release 3.0-B Watch-Along VLM & Study RAG Coach Modal + Pill/Live Badge (ActiveDrawer.WatchAlongAndRag = 16)
        public GameObject WatchAlongRagModalRoot;
        public RectTransform WatchAlongRagModalRect;
        public WatchAlongRagModalView WatchAlongRagView;
        public RectTransform StudioWatchRagPillRect;
        public CanvasGroup StudioWatchRagPillGroup;
        public Button StudioWatchRagPillButton;
        public GameObject WatchAlongLiveBadgeRoot;
        public Button WatchAlongLiveStopButton;
        public TextMeshProUGUI WatchAlongLiveLabelText;

        public CreativeStudioModalView CreativeStudioView;
        public Release30DUiView Release30DView;
    }
}

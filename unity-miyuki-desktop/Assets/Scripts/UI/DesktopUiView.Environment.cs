using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    public sealed partial class DesktopUiView
    {
        // Schedule & To-Do Modal
        public GameObject ScheduleModalRoot;
        public Button ScheduleMcpButton;
        public Button ScheduleCloseButton;
        public TextMeshProUGUI ScheduleFocusStatsText;
        public TextMeshProUGUI ScheduleHeatmapStatsText;
        public readonly List<Image> ScheduleHeatmapDayBgs = new List<Image>(7);
        public readonly List<TextMeshProUGUI> ScheduleHeatmapDayLabels = new List<TextMeshProUGUI>(7);
        public Button SchedulePrevMonthButton;
        public TextMeshProUGUI ScheduleMonthTitleText;
        public Button ScheduleNextMonthButton;
        public readonly List<Button> ScheduleDayButtons = new List<Button>(42);
        public readonly List<TextMeshProUGUI> ScheduleDayLabels = new List<TextMeshProUGUI>(42);
        public readonly List<Image> ScheduleDayBgs = new List<Image>(42);
        public TMP_InputField ScheduleTodoInput;
        public Button ScheduleTodoAddButton;
        public RectTransform ScheduleTodosContent;
        public Button ScheduleReminder15Button;

        // Environment Customizer Modal
        public GameObject EnvironmentModalRoot;
        public Button EnvCloseButton;
        public readonly Dictionary<string, Button> EnvWorkPeriodButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> EnvWeatherButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> EnvBackdropButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> EnvRoomStageButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Slider EnvRoomRealismSlider;
        public TextMeshProUGUI EnvRoomRealismValueText;
        public readonly Dictionary<string, Button> EnvActivityButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Slider EnvRainSlider;
        public TextMeshProUGUI EnvRainValueText;
        public Slider EnvSnowSlider;
        public TextMeshProUGUI EnvSnowValueText;
        public Slider EnvChimesSlider;
        public TextMeshProUGUI EnvChimesValueText;
        public Slider EnvNightSlider;
        public TextMeshProUGUI EnvNightValueText;
        public Button EnvKeepsakeButton;
        public TextMeshProUGUI EnvKeepsakeLabel;
        public Button EnvTeacupButton;
        public TextMeshProUGUI EnvTeacupLabel;
        public Button EnvWallArtButton;
        public TextMeshProUGUI EnvWallArtLabel;
        public TMP_InputField EnvWallArtCustomInput;
        public Button EnvWallArtApplyButton;

        // Expandable Music Playlist Modal
        public GameObject PlaylistModalRoot;
        public RectTransform PlaylistModalRect;
        public Button PlaylistCloseButton;
        public Button PlaylistShuffleButton;
        public TextMeshProUGUI PlaylistShuffleLabel;
        public Button PlaylistLoopButton;
        public TextMeshProUGUI PlaylistLoopLabel;
        public Button PlaylistRescanButton;
        public Slider PlaylistVolumeSlider;
        public TextMeshProUGUI PlaylistVolumeValueText;
        public Button PlaylistDanceButton;
        public TextMeshProUGUI PlaylistDanceLabel;
        public Button PlaylistDanceStageButton;
        public TextMeshProUGUI PlaylistDanceStageLabel;
        public Button PlaylistDanceImportButton;
        public RectTransform PlaylistTracksContent;

        // Hybrid Wardrobe & External .vrm Closet Modal (Phase 12)
        public GameObject WardrobeModalRoot;
        public RectTransform WardrobeModalRect;
        public Button WardrobeCloseButton;
        public readonly Dictionary<string, Button> WardrobeOutfitButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Button WardrobeGlassesButton;
        public TextMeshProUGUI WardrobeGlassesLabel;
        public Button WardrobeHeadphonesButton;
        public TextMeshProUGUI WardrobeHeadphonesLabel;
        public Button WardrobeAutoAttireButton;
        public TextMeshProUGUI WardrobeAutoAttireLabel;
        public Button WardrobeImportVrmButton;
        public Button WardrobeReturnBuiltInButton;
        public TextMeshProUGUI WardrobeStatusText;
        public RectTransform WardrobeSlotsContent;
        public WardrobeStudioSubView WardrobeStudioView;

        // Round 2.4-A Memory Mind Map Drawer (ActiveDrawer.MemoryMindMap = 10)
        public GameObject MemoryMindMapModalRoot;
        public RectTransform MemoryMindMapModalRect;
        public Button MemoryMapCloseButton;
        public readonly Dictionary<string, Button> MemoryMapFilterButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public RectTransform MemoryMapListContent;
        public Button MemoryMapAddCategoryButton;
        public TextMeshProUGUI MemoryMapAddCategoryLabel;
        public TMP_InputField MemoryMapInputField;
        public Button MemoryMapAddButton;
        public Button MemoryMapDistillButton;
        public TextMeshProUGUI MemoryMapStatsText;

        // Round 2.4-A Local MCP Tools & Consent Drawer (ActiveDrawer.McpBridge = 11)
        public GameObject McpBridgeModalRoot;
        public RectTransform McpBridgeModalRect;
        public Button McpCloseButton;
        public GameObject McpConsentCardRoot;
        public TextMeshProUGUI McpConsentSummaryText;
        public Button McpApproveOnceButton;
        public Button McpAllowReadOnlyButton;
        public Button McpDenyButton;
        public TMP_InputField McpIcsPathInput;
        public Button McpIcsBrowseButton;
        public Button McpIcsTestButton;
        public TMP_InputField McpGitPathInput;
        public Button McpGitTestButton;
        public TMP_InputField McpNotesDirInput;
        public Button McpNotesTestButton;
        public Toggle McpDailyBriefingToggle;
        public Button McpMorningBriefingButton;
        public Button McpEveningBriefingButton;
        public TextMeshProUGUI McpStatusText;
        public Button McpResetAllPermissionsButton;
        public RectTransform McpPermissionsListContent;
        public RectTransform McpAuditListContent;

        // Round 2.4-B Encrypted LAN QR Sync Drawer (ActiveDrawer.LanSync = 12)
        public GameObject LanSyncModalRoot;
        public RectTransform LanSyncModalRect;
        public Button LanSyncCloseButton;
        public TextMeshProUGUI LanSyncStatusText;
        public TextMeshProUGUI LanSyncExpiryText;
        public RawImage LanSyncQrRawImage;
        public TMP_InputField LanSyncUriInput;
        public Button LanSyncCopyUriButton;
        public Button LanSyncStartRefreshButton;
        public TextMeshProUGUI LanSyncStartRefreshLabel;
        public Button LanSyncStopButton;
        public TextMeshProUGUI LanSyncSummaryText;

        public InteractiveRoomAndPropsView InteractiveRoomPropsView;
    }
}

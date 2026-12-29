using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Desktop;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Holds strongly-typed references to every SDF TextMeshProUGUI &amp; uGUI widget built by <see cref="DesktopUiBuilder"/>
    /// and switches panel geometry cleanly between Overlay (460x640) and Studio (1280x720) modes.
    /// </summary>
    public sealed class DesktopUiView
    {
        public GameObject CanvasRoot;
        public Canvas Canvas;
        public CanvasScaler Scaler;
        public Camera BaseWorldCamera;
        public Camera UiOverlayCamera;

        // Tooltip
        public GameObject TooltipRoot;
        public RectTransform TooltipRect;
        public TextMeshProUGUI TooltipText;

        // Speech Bubble
        public GameObject SpeechBubbleRoot;
        public RectTransform SpeechBubbleRect;
        public CanvasGroup SpeechBubbleGroup;
        public TextMeshProUGUI SpeechBadgeText;
        public TextMeshProUGUI SpeechBodyText;
        public Button SpeechCloseButton;

        // Hover Action Dock
        public GameObject HoverDockRoot;
        public RectTransform HoverDockRect;
        public CanvasGroup HoverDockGroup;
        public Button DockChatButton;
        public Button DockClipButton;
        public Button DockTasksButton;
        public Button DockPomoButton;
        public TextMeshProUGUI DockPomoLabel;
        public Button DockStudioButton;
        public TextMeshProUGUI DockStudioLabel;
        public Button DockLangButton;
        public TextMeshProUGUI DockLangLabel;
        public Button DockTtsButton;
        public TextMeshProUGUI DockTtsLabel;
        public Button DockDanceButton;
        public Button DockWardrobeButton;
        public Button DockGearButton;
        public Button DockTrayButton;

        // On-Click Clipboard Sub-Menu (#4)
        public GameObject ClipboardMenuRoot;
        public RectTransform ClipboardMenuRect;
        public Button ClipSummarizeButton;
        public Button ClipExplainButton;
        public Button ClipProofreadButton;
        public Button ClipTranslateButton;
        public TMP_InputField ClipCustomInput;
        public Button ClipCustomAskButton;
        public Button ClipCloseButton;

        // Quick Chat Drawer
        public GameObject ChatDrawerRoot;
        public RectTransform ChatDrawerRect;
        public TextMeshProUGUI ChatStatusBadgeText;
        public Image ChatStatusBadgeBg;
        public Button ChatConnectLlmButton;
        public TextMeshProUGUI ChatConnectLlmLabel;
        public Button ChatMemoryMapButton;
        public Button ChatCloseButton;
        public ScrollRect ChatScrollRect;
        public RectTransform ChatHistoryContent;
        public TMP_InputField ChatInputField;
        public Button ChatSendButton;
        public readonly Dictionary<string, Button> ChatGestureChips = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        // Tasks & Reminders Popover (#3)
        public GameObject TasksPopoverRoot;
        public RectTransform TasksPopoverRect;
        public Button TasksCloseButton;
        public TextMeshProUGUI PomodoroStatusText;
        public Button PomodoroStartPauseButton;
        public TextMeshProUGUI PomodoroStartPauseLabel;
        public Button PomodoroSkipButton;
        public Button PomodoroResetButton;
        public GameObject ActiveReminderBanner;
        public TextMeshProUGUI ActiveReminderTitleText;
        public Button ActiveReminderSnoozeButton;
        public Button ActiveReminderDismissButton;
        public TMP_InputField TodoInputField;
        public Button TodoAddButton;
        public RectTransform TodosListContent;
        public TMP_InputField ReminderInputField;
        public Button Reminder15Button;
        public Button Reminder30Button;
        public Toggle HydrationToggle;
        public RectTransform RemindersListContent;

        // 3-Tab Settings Drawer
        public GameObject SettingsDrawerRoot;
        public RectTransform SettingsDrawerRect;
        public Button SettingsCloseButton;
        public Button TabAvatarButton;
        public Image TabAvatarBg;
        public Button TabAiButton;
        public Image TabAiBg;
        public Button TabDesktopButton;
        public Image TabDesktopBg;
        public GameObject TabAvatarBody;
        public GameObject TabAiBody;
        public GameObject TabDesktopBody;

        // Settings - Avatar Tab
        public TextMeshProUGUI ActiveAvatarLabel;
        public Button LoadCustomVrmButton;
        public Button ResetDefaultVrmButton;
        public Button RenderStyleCycleButton;
        public TextMeshProUGUI RenderStyleCycleLabel;
        public Button OpenImportCalibrationButton;
        public Slider BustSlider;
        public TextMeshProUGUI BustValueText;
        public Slider WaistSlider;
        public TextMeshProUGUI WaistValueText;
        public Slider HipSlider;
        public TextMeshProUGUI HipValueText;
        public Slider ThighSlider;
        public TextMeshProUGUI ThighValueText;
        public readonly Dictionary<string, Button> CameraPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> BackdropPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> WorkPeriodButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> WeatherPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> ActivityButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> LightingPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> LivelinessPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> ExpressionButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> SettingsGestureButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        // Settings - AI & Memory Tab
        public TextMeshProUGUI AiTabLlmStatusText;
        public Button ConnectLmStudioButton;
        public TextMeshProUGUI ConnectLmStudioLabel;
        public Toggle AutoStartLmStudioToggle;
        public TMP_InputField PreferredModelInput;
        public Button CyclePreferredModelButton;
        public TMP_InputField LmStudioUrlInput;
        public TextMeshProUGUI LmStudioUrlStatusText;
        public Button RefreshModelsButton;
        public TextMeshProUGUI SelectedModelLabel;
        public RectTransform ModelsListContent;
        public TMP_InputField SystemPromptInput;
        public Button ApplySystemPromptButton;
        public Slider TemperatureSlider;
        public TextMeshProUGUI TemperatureValueText;
        public TMP_InputField MemoryInputField;
        public Button AddMemoryButton;
        public RectTransform MemoriesListContent;
        public Button ExportBackupButton;
        public Button ImportBackupButton;
        public Button ClearChatButton;
        public Button OpenSetupWizardAiButton;
        public Button OpenMemoryMapAiButton;
        public Button OpenMcpBridgeAiButton;
        public Button OpenLanSyncAiButton;

        // Settings - Voice & Desktop Tab
        public Button VoiceLanguageButton;
        public TextMeshProUGUI VoiceLanguageLabel;
        public Button VoicePresetButton;
        public TextMeshProUGUI VoicePresetLabel;
        public TextMeshProUGUI VoiceEngineStatusText;
        public Toggle TtsEnabledToggle;
        public Toggle EmotionProsodyToggle;
        public Toggle AutoManageVoiceEnginesToggle;
        public Slider SpeechRateSlider;
        public TextMeshProUGUI SpeechRateValueText;
        public Slider SpeechVolumeSlider;
        public TextMeshProUGUI SpeechVolumeValueText;
        public Button TestVoiceButton;
        public Toggle NeuralTtsEnabledToggle;
        public TMP_InputField NeuralTtsUrlInput;
        public TextMeshProUGUI NeuralTtsUrlStatusText;
        public TMP_InputField VoiceVoxUrlInput;
        public TextMeshProUGUI VoiceVoxUrlStatusText;
        public Toggle IdleAutonomyToggle;
        public Button PomoWorkMinusButton;
        public TextMeshProUGUI PomoWorkValueText;
        public Button PomoWorkPlusButton;
        public Button PomoShortMinusButton;
        public TextMeshProUGUI PomoShortValueText;
        public Button PomoShortPlusButton;
        public Button PomoLongMinusButton;
        public TextMeshProUGUI PomoLongValueText;
        public Button PomoLongPlusButton;
        public Toggle FullscreenDndToggle;
        public readonly Dictionary<DesktopCornerAnchor, Button> SnapAnchorButtons = new Dictionary<DesktopCornerAnchor, Button>();
        public Button CycleMonitorButton;
        public Toggle ClickThroughLockToggle;
        public TextMeshProUGUI HotkeyDisplayText;
        public Toggle StartupToggle;
        public Button OpenSetupWizardDesktopButton;
        public TextMeshProUGUI SettingsFeedbackText;

        // Phase 5-8 Studio 16:9 Frosted-Glass Cozy HUD
        public GameObject StudioHudRoot;
        public GameObject StudioContentRoot;
        public RectTransform StudioTopLeftStackRect;
        public RectTransform StudioTopLeftPomodoroSlotRect;
        public RectTransform StudioTopLeftQuickPillsRect;
        public RectTransform StudioTopCenterBadgeStackRect;
        public CompanionBondHudView BondHudView;
        public CozyActivitiesView CozyActivitiesView;
        public Button ZenRestoreButton;

        // Top-Left Frosted Pomodoro Ring
        public GameObject StudioPomodoroCard;
        public RectTransform StudioPomodoroRect;
        public CanvasGroup StudioPomodoroGroup;
        public Image StudioPomoProgressArc;
        public RectTransform StudioPomoTipGlowRect;
        public Image StudioPomoTipGlowImage;
        public TextMeshProUGUI StudioPomoTimeText;
        public TextMeshProUGUI StudioPomoPhaseText;
        public TextMeshProUGUI StudioPomoCycleBadgeText;
        public Button StudioPomoPlayPauseButton;
        public TextMeshProUGUI StudioPomoPlayPauseLabel;
        public Image StudioPomoPlayPauseIcon;
        public Button StudioPomoResetButton;
        public Button StudioPomoHomeButton;
        public Button StudioPomoSettingsToggleButton;
        public GameObject StudioPomoSettingsPanel;
        public Button StudioPomoWorkMinusButton;
        public TextMeshProUGUI StudioPomoWorkValueText;
        public Button StudioPomoWorkPlusButton;
        public Button StudioPomoBreakMinusButton;
        public TextMeshProUGUI StudioPomoBreakValueText;
        public Button StudioPomoBreakPlusButton;
        public Button StudioPomoLoopMinusButton;
        public TextMeshProUGUI StudioPomoLoopValueText;
        public Button StudioPomoLoopPlusButton;

        // Top-Right Date & Live Clock Pill + 3-Mode Workspace Switcher
        public StudioWorkspaceModeView WorkspaceModeView;
        public GameObject StudioClockPill;
        public RectTransform StudioClockRect;
        public CanvasGroup StudioClockGroup;
        public TextMeshProUGUI StudioClockTimeText;
        public TextMeshProUGUI StudioClockDateText;

        // Top-Center ASMR Headphones Toast & Floating Story Indicator
        public GameObject AsmrHeadphonesToastRoot;
        public RectTransform AsmrHeadphonesToastRect;
        public TextMeshProUGUI AsmrHeadphonesToastText;
        public GameObject FloatingStoryIndicatorRoot;
        public RectTransform FloatingStoryIndicatorRect;
        public CanvasGroup FloatingStoryIndicatorGroup;
        public Button FloatingStoryIndicatorButton;
        public TextMeshProUGUI FloatingStoryIndicatorText;

        // Bottom-Left Mini Music Bar
        public GameObject StudioMiniMusicBar;
        public RectTransform StudioMiniMusicRect;
        public CanvasGroup StudioMiniMusicGroup;
        public TextMeshProUGUI MiniMusicTitleText;
        public TextMeshProUGUI MiniMusicSubText;
        public Button MiniMusicPrevButton;
        public Button MiniMusicPlayPauseButton;
        public TextMeshProUGUI MiniMusicPlayPauseLabel;
        public Image MiniMusicPlayPauseIcon;
        public Button MiniMusicNextButton;
        public Button MiniMusicFavButton;
        public TextMeshProUGUI MiniMusicFavLabel;
        public Image MiniMusicFavIcon;
        public Button MiniMusicPlaylistButton;

        // Bottom-Center Pill Dock
        public GameObject StudioPillDock;
        public RectTransform StudioPillDockRect;
        public CanvasGroup StudioPillDockGroup;
        public Button PillDockScheduleButton;
        public Button PillDockEnvButton;
        public Button PillDockWardrobeButton;
        public Button PillDockDanceButton;
        public Button PillDockCameraButton;
        public TextMeshProUGUI PillDockCameraLabel;
        public Button PillDockStoryChatButton;
        public Button PillDockOverlayButton;
        public Button PillDockHideHudButton;
        public Button PillDockSettingsButton;

        // Schedule & To-Do Modal
        public GameObject ScheduleModalRoot;
        public RectTransform ScheduleModalRect;
        public Button ScheduleMcpButton;
        public Button ScheduleCloseButton;
        public TextMeshProUGUI ScheduleFocusStatsText;
        public TextMeshProUGUI ScheduleHeatmapStatsText;
        public readonly List<Image> ScheduleHeatmapDayBgs = new List<Image>(7);
        public readonly List<TextMeshProUGUI> ScheduleHeatmapDayLabels = new List<TextMeshProUGUI>(7);
        public Button SchedulePrevMonthButton;
        public TextMeshProUGUI ScheduleMonthTitleText;
        public Button ScheduleNextMonthButton;
        public RectTransform ScheduleCalendarGridRoot;
        public readonly List<Button> ScheduleDayButtons = new List<Button>(42);
        public readonly List<TextMeshProUGUI> ScheduleDayLabels = new List<TextMeshProUGUI>(42);
        public readonly List<Image> ScheduleDayBgs = new List<Image>(42);
        public TMP_InputField ScheduleTodoInput;
        public Button ScheduleTodoAddButton;
        public RectTransform ScheduleTodosContent;
        public Button ScheduleReminder15Button;

        // Environment Customizer Modal
        public GameObject EnvironmentModalRoot;
        public RectTransform EnvironmentModalRect;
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
        public TextMeshProUGUI DanceStatusLabel;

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

        // Frameless Hybrid Story Cinema Lower-Third Bar
        public GameObject StoryBarRoot;
        public RectTransform StoryBarRect;
        public CanvasGroup StoryBarGroup;
        public TextMeshProUGUI StoryEpisodeTitleText;
        public Button StoryCloseButton;
        public TextMeshProUGUI StoryEnglishText;
        public TextMeshProUGUI StoryJapaneseText;
        public readonly List<Button> StoryChoiceButtons = new List<Button>(3);
        public readonly List<TextMeshProUGUI> StoryChoiceLabels = new List<TextMeshProUGUI>(3);

        // Round 2.3-B Frosted-Glass Setup & Health Wizard Modal
        public GameObject SetupWizardRoot;
        public RectTransform SetupWizardRect;
        public Button SetupWizardCloseButton;
        public readonly Dictionary<LlmBackendKind, Button> WizardBackendButtons = new Dictionary<LlmBackendKind, Button>();
        public Button WizardModelModeButton;
        public TextMeshProUGUI WizardModelModeLabel;
        public TextMeshProUGUI WizardLlmStatusText;
        public TMP_InputField WizardLlmUrlInput;
        public TextMeshProUGUI WizardLlmUrlStatusText;
        public Button WizardDiscoverWarmupButton;
        public TextMeshProUGUI WizardVoiceStatusText;
        public Button WizardTestVoiceButton;
        public TextMeshProUGUI WizardWhisperStatusText;
        public TMP_InputField WizardWhisperUrlInput;
        public TextMeshProUGUI WizardWhisperUrlStatusText;
        public Button WizardCheckWhisperButton;
        public Toggle WizardPushToTalkToggle;
        public Toggle WizardQuietReactionsToggle;
        public TextMeshProUGUI WizardTipsText;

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

        public VisualLabUiView VisualLabView;

        // Round 2.4-B Encrypted LAN QR Sync Drawer (ActiveDrawer.LanSync = 12)
        public GameObject LanSyncModalRoot;
        public RectTransform LanSyncModalRect;
        public Button LanSyncCloseButton;
        public TextMeshProUGUI LanSyncStatusText;
        public TextMeshProUGUI LanSyncExpiryText;
        public GameObject LanSyncQrCardRoot;
        public RawImage LanSyncQrRawImage;
        public TMP_InputField LanSyncUriInput;
        public Button LanSyncCopyUriButton;
        public Button LanSyncStartRefreshButton;
        public TextMeshProUGUI LanSyncStartRefreshLabel;
        public Button LanSyncStopButton;
        public TextMeshProUGUI LanSyncSummaryText;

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

        // Release 2.4-E Import Calibration Wizard Drawer (ActiveDrawer.ImportCalibration = 14)
        public GameObject ImportCalibrationModalRoot;
        public RectTransform ImportCalibrationModalRect;
        public Button ImportCalibCloseButton;
        public TextMeshProUGUI ImportCalibSummaryText;
        public Slider ImportCalibSeatSlider;
        public TextMeshProUGUI ImportCalibSeatValueText;
        public Slider ImportCalibEyeSlider;
        public TextMeshProUGUI ImportCalibEyeValueText;
        public Slider ImportCalibGripSlider;
        public TextMeshProUGUI ImportCalibGripValueText;
        public Button ImportCalibRenderStyleButton;
        public TextMeshProUGUI ImportCalibRenderStyleLabel;
        public Button ImportCalibVoicePresetButton;
        public TextMeshProUGUI ImportCalibVoicePresetLabel;
        public Button ImportCalibVoiceTestButton;
        public Button ImportCalibAutoDetectButton;
        public Button ImportCalibResetButton;
        public Button ImportCalibSaveCloseButton;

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
        public InteractiveRoomAndPropsView InteractiveRoomPropsView;
        public U14InfraUiView U14InfraView;

        public void RefreshStudioTopLeftLayout() => StudioHudLayoutHelper.RefreshStudioTopLeftLayout(this);
        public void SyncStudioBottomOverlaysLayout() => StudioHudLayoutHelper.SyncStudioBottomOverlaysLayout(this);
        public void ShowTooltip(string text, RectTransform anchor) => StudioHudLayoutHelper.ShowClampedTooltip(this, text, anchor);

        /// <summary>
        /// Hides the shared hover tooltip.
        /// </summary>
        public void HideTooltip()
        {
            if (TooltipRoot != null)
            {
                TooltipRoot.SetActive(false);
            }
        }

        /// <summary>
        /// Adapts floating bubble, Studio 16:9 HUD, and open drawers so Overlay stays compact inside 460x640
        /// and Studio places frosted-glass HUD &amp; drawers cleanly alongside Miyuki inside 1280x720.
        /// </summary>
        public void ApplyWindowLayout(DesktopWindowMode mode)
        {
            bool studio = mode == DesktopWindowMode.Studio;

            if (Canvas != null)
            {
                if (studio)
                {
                    UiOverlayCamera = DesktopUiBuilder.EnsureUiOverlayCamera(BaseWorldCamera, UiOverlayCamera);
                    if (UiOverlayCamera != null)
                    {
                        UiOverlayCamera.enabled = true;
                        UiOverlayCamera.orthographic = true;
                        UiOverlayCamera.orthographicSize = 3.6f;
                        Canvas.worldCamera = UiOverlayCamera;
                    }
                }
                else
                {
                    if (UiOverlayCamera != null)
                    {
                        UiOverlayCamera.enabled = false;
                        if (BaseWorldCamera != null)
                        {
                            var baseData = BaseWorldCamera.GetUniversalAdditionalCameraData();
                            if (baseData != null && baseData.cameraStack != null)
                            {
                                baseData.cameraStack.Remove(UiOverlayCamera);
                            }
                        }
                    }
                    if (BaseWorldCamera != null)
                    {
                        BaseWorldCamera.cullingMask |= 1 << 5;
                        Canvas.worldCamera = BaseWorldCamera;
                    }
                }
                Canvas.planeDistance = studio ? 1.0f : 0.45f;
            }
            if (Scaler != null)
            {
                Scaler.referenceResolution = studio ? new Vector2(1280f, 720f) : new Vector2(460f, 640f);
                Scaler.matchWidthOrHeight = 1.0f;
            }

            if (HoverDockRoot != null)
            {
                HoverDockRoot.SetActive(!studio);
            }
            if (StudioHudRoot != null)
            {
                StudioHudRoot.SetActive(studio);
            }
            HideTooltip();

            if (SpeechBubbleRect != null)
            {
                if (studio)
                {
                    SpeechBubbleRect.anchorMin = new Vector2(1f, 1f);
                    SpeechBubbleRect.anchorMax = new Vector2(1f, 1f);
                    SpeechBubbleRect.pivot = new Vector2(1f, 1f);
                    SpeechBubbleRect.anchoredPosition = new Vector2(-18f, -88f);
                    SpeechBubbleRect.sizeDelta = new Vector2(326f, SpeechBubbleRect.sizeDelta.y);
                }
                else
                {
                    SpeechBubbleRect.anchorMin = new Vector2(0.5f, 1f);
                    SpeechBubbleRect.anchorMax = new Vector2(0.5f, 1f);
                    SpeechBubbleRect.pivot = new Vector2(0.5f, 1f);
                    SpeechBubbleRect.anchoredPosition = new Vector2(0f, -6f);
                    SpeechBubbleRect.sizeDelta = new Vector2(428f, SpeechBubbleRect.sizeDelta.y);
                }
                var vlg = SpeechBubbleRoot != null ? SpeechBubbleRoot.GetComponent<VerticalLayoutGroup>() : null;
                if (vlg != null)
                {
                    vlg.padding = studio ? new RectOffset(12, 12, 8, 10) : new RectOffset(10, 10, 5, 6);
                    vlg.spacing = studio ? 4f : 2f;
                }
                if (SpeechBodyText != null)
                {
                    SpeechBodyText.fontSize = studio ? 13f : 12f;
                }
            }

            PositionDrawer(ChatDrawerRect, studio, overlaySize: new Vector2(412f, 326f), studioSize: new Vector2(376f, 404f));
            PositionDrawer(TasksPopoverRect, studio, overlaySize: new Vector2(412f, 376f), studioSize: new Vector2(376f, 440f));
            PositionDrawer(SettingsDrawerRect, studio, overlaySize: new Vector2(412f, 444f), studioSize: new Vector2(376f, 456f));
            PositionDrawer(WardrobeModalRect, studio, overlaySize: new Vector2(412f, 432f), studioSize: new Vector2(404f, 524f));
            PositionDrawer(SetupWizardRect, studio, overlaySize: new Vector2(412f, 444f), studioSize: new Vector2(404f, 456f));
            PositionDrawer(MemoryMindMapModalRect, studio, overlaySize: new Vector2(412f, 444f), studioSize: new Vector2(404f, 456f));
            PositionDrawer(McpBridgeModalRect, studio, overlaySize: new Vector2(412f, 444f), studioSize: new Vector2(404f, 456f));
            PositionDrawer(LanSyncModalRect, studio, overlaySize: new Vector2(412f, 444f), studioSize: new Vector2(404f, 456f));
            PositionDrawer(DanceStudioModalRect, studio, overlaySize: new Vector2(412f, 444f), studioSize: new Vector2(404f, 456f));
            PositionDrawer(ImportCalibrationModalRect, studio, overlaySize: new Vector2(412f, 444f), studioSize: new Vector2(404f, 456f));
            PositionDrawer(RosterGroupModalRect, studio, overlaySize: new Vector2(412f, 444f), studioSize: new Vector2(404f, 456f));
            PositionDrawer(WatchAlongRagModalRect, studio, overlaySize: new Vector2(412f, 444f), studioSize: new Vector2(412f, 496f));
            PositionDrawer(CreativeStudioView?.Rect, studio, overlaySize: new Vector2(412f, 444f), studioSize: new Vector2(412f, 476f));
        }

        private static void PositionDrawer(RectTransform rect, bool studio, Vector2 overlaySize, Vector2 studioSize)
        {
            if (rect == null) return;
            if (studio)
            {
                rect.anchorMin = new Vector2(1f, 0.5f);
                rect.anchorMax = new Vector2(1f, 0.5f);
                rect.pivot = new Vector2(1f, 0.5f);
                rect.anchoredPosition = new Vector2(-18f, 10f);
                rect.sizeDelta = studioSize;
            }
            else
            {
                rect.anchorMin = new Vector2(0.5f, 0f);
                rect.anchorMax = new Vector2(0.5f, 0f);
                rect.pivot = new Vector2(0.5f, 0f);
                rect.anchoredPosition = new Vector2(0f, 58f);
                rect.sizeDelta = overlaySize;
            }
        }
    }
}

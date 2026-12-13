using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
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

        // Top-Right Date & Live Clock Pill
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
        public Button McpIcsTestButton;
        public TMP_InputField McpGitPathInput;
        public Button McpGitTestButton;
        public TMP_InputField McpNotesDirInput;
        public Button McpNotesTestButton;
        public Toggle McpDailyBriefingToggle;
        public Button McpMorningBriefingButton;
        public Button McpEveningBriefingButton;
        public TextMeshProUGUI McpStatusText;
        public RectTransform McpAuditListContent;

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

        public void ShowTooltip(string text, RectTransform anchor)
        {
            if (TooltipRoot == null || TooltipRect == null || TooltipText == null || anchor == null || Canvas == null) return;
            TooltipText.text = text ?? string.Empty;
            float width = Mathf.Clamp(TooltipText.preferredWidth + 18f, 52f, 180f);
            TooltipRect.sizeDelta = new Vector2(width, 24f);

            RectTransform canvasRt = Canvas.transform as RectTransform;
            if (canvasRt != null)
            {
                Vector3 worldTop = anchor.TransformPoint(new Vector3(0f, anchor.rect.height * 0.5f + 18f, 0f));
                Vector2 localPos = canvasRt.InverseTransformPoint(worldTop);
                TooltipRect.anchoredPosition = localPos;
            }
            TooltipRoot.transform.SetAsLastSibling();
            TooltipRoot.SetActive(true);
        }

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

    /// <summary>
    /// Procedurally constructs the entire glassmorphic SDF TextMeshProUGUI Canvas hierarchy at runtime
    /// with zero fullscreen raycast blockers so empty pixels pass clicks straight to desktop.
    /// </summary>
    public static class DesktopUiBuilder
    {
        public static DesktopUiView Build(Camera worldCamera, DesktopUiThemeResources theme)
        {
            if (theme == null) throw new ArgumentNullException(nameof(theme));

            var view = new DesktopUiView();

            var canvasGo = new GameObject("MiyukiDesktopCanvas", typeof(RectTransform));
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = worldCamera;
            canvas.planeDistance = 0.45f;
            canvas.sortingOrder = 50;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(460f, 640f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1.0f;

            canvasGo.AddComponent<GraphicRaycaster>();

            view.CanvasRoot = canvasGo;
            view.Canvas = canvas;
            view.Scaler = scaler;
            view.BaseWorldCamera = worldCamera;

            Transform root = canvasGo.transform;
            BuildSpeechBubble(root, theme, view);
            BuildHoverDock(root, theme, view);
            StudioUiBuilder.BuildStudioHud(root, theme, view);
            BuildClipboardMenu(root, theme, view);
            BuildChatDrawer(root, theme, view);
            BuildTasksPopover(root, theme, view);
            BuildSettingsDrawer(root, theme, view);
            StudioUiBuilder.BuildWardrobeModal(root, theme, view);
            StudioUiBuilder.BuildSetupWizardModal(root, theme, view);
            StudioUiBuilder.BuildMemoryMindMapModal(root, theme, view);
            StudioUiBuilder.BuildMcpBridgeModal(root, theme, view);
            StudioUiBuilder.BuildLanSyncModal(root, theme, view);
            StudioUiBuilder.BuildDanceStudioModal(root, theme, view);
            StudioUiBuilder.BuildImportCalibrationModal(root, theme, view);
            BuildTooltip(root, theme, view);

            view.SpeechBubbleRoot.SetActive(false);
            view.ClipboardMenuRoot.SetActive(false);
            view.ChatDrawerRoot.SetActive(false);
            view.TasksPopoverRoot.SetActive(false);
            view.SettingsDrawerRoot.SetActive(false);
            view.WardrobeModalRoot.SetActive(false);
            if (view.SetupWizardRoot != null) view.SetupWizardRoot.SetActive(false);
            if (view.MemoryMindMapModalRoot != null) view.MemoryMindMapModalRoot.SetActive(false);
            if (view.McpBridgeModalRoot != null) view.McpBridgeModalRoot.SetActive(false);
            if (view.LanSyncModalRoot != null) view.LanSyncModalRoot.SetActive(false);
            if (view.DanceStudioModalRoot != null) view.DanceStudioModalRoot.SetActive(false);
            if (view.ImportCalibrationModalRoot != null) view.ImportCalibrationModalRoot.SetActive(false);
            view.TooltipRoot.SetActive(false);
            view.ApplyWindowLayout(DesktopWindowMode.Overlay);
            SetLayerRecursively(canvasGo, 5); // Unity built-in "UI" layer

            return view;
        }

        internal static Camera EnsureUiOverlayCamera(Camera baseCam, Camera existingOverlay = null)
        {
            if (baseCam == null) return null;

            baseCam.cullingMask &= ~(1 << 5);
            UniversalAdditionalCameraData baseData = baseCam.GetUniversalAdditionalCameraData();
            if (baseData != null && baseData.renderType != CameraRenderType.Base)
            {
                baseData.renderType = CameraRenderType.Base;
            }

            Camera uiCam = existingOverlay;
            if (uiCam == null)
            {
                Transform found = baseCam.transform.Find("MiyukiUiOverlayCamera");
                if (found != null) uiCam = found.GetComponent<Camera>();
            }
            if (uiCam == null)
            {
                var go = new GameObject("MiyukiUiOverlayCamera");
                go.transform.SetParent(baseCam.transform, false);
                uiCam = go.AddComponent<Camera>();
            }

            uiCam.cullingMask = 1 << 5;
            uiCam.clearFlags = CameraClearFlags.Depth;
            uiCam.orthographic = true;
            uiCam.orthographicSize = 3.6f;
            uiCam.nearClipPlane = 0.03f;
            uiCam.farClipPlane = 10f;
            uiCam.depth = baseCam.depth + 10f;
            uiCam.targetTexture = null;

            UniversalAdditionalCameraData uiData = uiCam.GetUniversalAdditionalCameraData();
            if (uiData != null)
            {
                uiData.renderType = CameraRenderType.Overlay;
                uiData.renderPostProcessing = false;
                uiData.requiresColorOption = CameraOverrideOption.Off;
                uiData.requiresDepthOption = CameraOverrideOption.Off;
            }

            if (baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
            {
                baseData.cameraStack.Add(uiCam);
            }

            return uiCam;
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            Transform tf = go.transform;
            for (int i = 0; i < tf.childCount; i++)
            {
                SetLayerRecursively(tf.GetChild(i).gameObject, layer);
            }
        }

        private static void BuildTooltip(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image pill = DesktopUiTheme.CreatePanel(
                "StudioHoverTooltip",
                root,
                theme.PillSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: false);

            RectTransform rt = pill.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(80f, 24f);

            view.TooltipText = DesktopUiTheme.CreateText(
                "TooltipText",
                rt,
                theme,
                string.Empty,
                10.5f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                FontStyles.Bold);
            DesktopUiTheme.StretchFill(view.TooltipText.rectTransform, 6f, 2f);

            view.TooltipRoot = pill.gameObject;
            view.TooltipRect = rt;
        }

        private static void BuildSpeechBubble(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image panel = DesktopUiTheme.CreatePanel(
                "SpeechBubble",
                root,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = panel.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -10f);
            rt.sizeDelta = new Vector2(410f, 76f);

            var cg = panel.gameObject.AddComponent<CanvasGroup>();
            DesktopUiTheme.AttachSpringPanel(panel.gameObject);
            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 8, 10);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            RectTransform headerRow = DesktopUiTheme.CreateRow("HeaderRow", rt, spacing: 6f, preferredHeight: 20f);
            Image badgePill = DesktopUiTheme.CreatePanel(
                "EmotionBadge",
                headerRow,
                theme.PillSprite,
                DesktopUiTheme.AccentCyanSoft,
                raycastTarget: false);
            var badgeLe = badgePill.gameObject.AddComponent<LayoutElement>();
            badgeLe.flexibleWidth = 1f;
            badgeLe.preferredHeight = 20f;

            view.SpeechBadgeText = DesktopUiTheme.CreateText(
                "BadgeText",
                badgePill.transform,
                theme,
                "MIYUKI • neutral / Idle",
                11f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            DesktopUiTheme.StretchFill(view.SpeechBadgeText.rectTransform, 8f, 0f);

            view.SpeechCloseButton = DesktopUiTheme.CreateButton(
                "CloseSpeechBtn",
                headerRow,
                theme,
                "x",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextMuted,
                fontSize: 11f,
                preferredWidth: 22f,
                preferredHeight: 20f,
                pill: true,
                out _);

            view.SpeechBodyText = DesktopUiTheme.CreateText(
                "BodyText",
                rt,
                theme,
                string.Empty,
                13f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                FontStyles.Normal,
                wrap: true);
            var bodyLe = view.SpeechBodyText.gameObject.AddComponent<LayoutElement>();
            bodyLe.minHeight = 20f;

            view.SpeechBubbleRoot = panel.gameObject;
            view.SpeechBubbleRect = rt;
            view.SpeechBubbleGroup = cg;
        }

        private static void BuildHoverDock(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image dock = DesktopUiTheme.CreatePanel(
                "HoverActionDock",
                root,
                theme.PillSprite,
                DesktopUiTheme.DockPillBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = dock.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 10f);
            rt.sizeDelta = new Vector2(440f, 42f);

            var cg = dock.gameObject.AddComponent<CanvasGroup>();
            var hlg = dock.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(5, 5, 5, 5);
            hlg.spacing = 2f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            view.DockChatButton = DesktopUiTheme.CreateButton("DockChatBtn", rt, theme, "Chat", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 34f, 30f, true, out _);
            view.DockClipButton = DesktopUiTheme.CreateButton("DockClipBtn", rt, theme, "Clip", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 30f, 30f, true, out _);
            view.DockTasksButton = DesktopUiTheme.CreateButton("DockTasksBtn", rt, theme, "Tasks", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 36f, 30f, true, out _);
            view.DockPomoButton = DesktopUiTheme.CreateButton("DockPomoBtn", rt, theme, "Pomo 25:00", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 10f, 68f, 30f, true, out view.DockPomoLabel);
            DesktopUiTheme.ApplyTabularNumerals(view.DockPomoLabel);
            view.DockStudioButton = DesktopUiTheme.CreateButton("DockStudioBtn", rt, theme, "Studio", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 44f, 30f, true, out view.DockStudioLabel);
            view.DockDanceButton = DesktopUiTheme.CreateButton("DockDanceBtn", rt, theme, "Dance", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 26f, 30f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.DockDanceButton, "Dance", DesktopUiTheme.AccentCyan, 13f, iconOnly: true);
            DesktopUiTheme.AttachTooltip(view.DockDanceButton, "Dance Mode", view);
            view.DockWardrobeButton = DesktopUiTheme.CreateButton("DockWardrobeBtn", rt, theme, "Wardrobe", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 26f, 30f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.DockWardrobeButton, "Wardrobe", DesktopUiTheme.AccentRose, 13f, iconOnly: true);
            DesktopUiTheme.AttachTooltip(view.DockWardrobeButton, "Wardrobe", view);
            view.DockLangButton = DesktopUiTheme.CreateButton("DockLangBtn", rt, theme, "EN", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 26f, 30f, true, out view.DockLangLabel);
            view.DockTtsButton = DesktopUiTheme.CreateButton("DockTtsBtn", rt, theme, "TTS", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 30f, 30f, true, out view.DockTtsLabel);
            view.DockGearButton = DesktopUiTheme.CreateButton("DockGearBtn", rt, theme, "Settings", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 26f, 30f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.DockGearButton, "Gear", DesktopUiTheme.TextPrimary, 12f, iconOnly: true);
            DesktopUiTheme.AttachTooltip(view.DockGearButton, "Settings", view);
            view.DockTrayButton = DesktopUiTheme.CreateButton("DockTrayBtn", rt, theme, "Tray", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 32f, 30f, true, out _);

            view.HoverDockRoot = dock.gameObject;
            view.HoverDockRect = rt;
            view.HoverDockGroup = cg;
        }

        private static void BuildClipboardMenu(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image panel = DesktopUiTheme.CreatePanel(
                "ClipboardSubMenu",
                root,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = panel.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(-104f, 58f);
            rt.sizeDelta = new Vector2(218f, 208f);
            DesktopUiTheme.AttachSpringPanel(panel.gameObject);

            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 10);
            vlg.spacing = 5f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 4f, 22f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Clipboard Assist", 12f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ClipCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 22f, 20f, true, out _);

            view.ClipSummarizeButton = DesktopUiTheme.CreateButton("SummarizeBtn", rt, theme, "Summarize", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 12f, null, 26f, false, out _);
            view.ClipExplainButton = DesktopUiTheme.CreateButton("ExplainBtn", rt, theme, "Explain Code", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 12f, null, 26f, false, out _);
            view.ClipProofreadButton = DesktopUiTheme.CreateButton("ProofreadBtn", rt, theme, "Proofread", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 12f, null, 26f, false, out _);
            view.ClipTranslateButton = DesktopUiTheme.CreateButton("TranslateBtn", rt, theme, "Translate", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 12f, null, 26f, false, out _);

            RectTransform askRow = DesktopUiTheme.CreateRow("CustomAskRow", rt, 4f, 28f);
            view.ClipCustomInput = DesktopUiTheme.CreateInputField("CustomInput", askRow, theme, "Custom question...", 11f, false, 28f);
            view.ClipCustomAskButton = DesktopUiTheme.CreateButton("AskBtn", askRow, theme, "Ask", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 42f, 28f, false, out _);

            view.ClipboardMenuRoot = panel.gameObject;
            view.ClipboardMenuRect = rt;
        }

        private static void BuildChatDrawer(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image panel = DesktopUiTheme.CreatePanel(
                "ChatDrawer",
                root,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = panel.rectTransform;
            DesktopUiTheme.AttachSpringPanel(panel.gameObject);
            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 4f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Miyuki Chat", 12f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.ChatStatusBadgeBg = DesktopUiTheme.CreatePanel("StatusBadge", header, theme.PillSprite, DesktopUiTheme.AccentCyanSoft, raycastTarget: false);
            var badgeLe = view.ChatStatusBadgeBg.gameObject.AddComponent<LayoutElement>();
            badgeLe.preferredWidth = 102f;
            badgeLe.preferredHeight = 20f;
            view.ChatStatusBadgeText = DesktopUiTheme.CreateText("StatusText", view.ChatStatusBadgeBg.transform, theme, "Offline Persona", 9f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.Center, FontStyles.Bold);
            DesktopUiTheme.StretchFill(view.ChatStatusBadgeText.rectTransform, 6f, 0f);

            view.ChatConnectLlmButton = DesktopUiTheme.CreateButton("ConnectLlmBtn", header, theme, "Connect LLM", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9f, 68f, 20f, true, out view.ChatConnectLlmLabel);
            view.ChatMemoryMapButton = DesktopUiTheme.CreateButton("MemoryMapBtn", header, theme, "Mind Map", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9f, 56f, 20f, true, out _);
            view.ChatCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 22f, 20f, true, out _);

            view.ChatScrollRect = DesktopUiTheme.CreateScrollView("ChatHistoryScroll", rt, theme, DesktopUiTheme.InputBg, out view.ChatHistoryContent);
            var scrollLe = view.ChatScrollRect.gameObject.AddComponent<LayoutElement>();
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 160f;

            RectTransform chipsRow = DesktopUiTheme.CreateRow("GestureChips", rt, 4f, 24f);
            string[] chips = { "Wave", "Peace", "Nod", "Think", "Bow" };
            for (int i = 0; i < chips.Length; i++)
            {
                string chip = chips[i];
                Button chipBtn = DesktopUiTheme.CreateButton(
                    $"Chip_{chip}",
                    chipsRow,
                    theme,
                    chip,
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.AccentRose,
                    fontSize: 10f,
                    preferredWidth: null,
                    preferredHeight: 22f,
                    pill: true,
                    out _);
                chipBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                view.ChatGestureChips[chip] = chipBtn;
            }

            RectTransform inputRow = DesktopUiTheme.CreateRow("InputRow", rt, 6f, 32f);
            view.ChatInputField = DesktopUiTheme.CreateInputField("ChatInput", inputRow, theme, "Ask Miyuki anything...", 12f, false, 32f);
            view.ChatSendButton = DesktopUiTheme.CreateButton("SendBtn", inputRow, theme, "Send", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 12f, 62f, 32f, false, out _);

            view.ChatDrawerRoot = panel.gameObject;
            view.ChatDrawerRect = rt;
        }

        private static void BuildTasksPopover(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image panel = DesktopUiTheme.CreatePanel(
                "TasksPopover",
                root,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = panel.rectTransform;
            DesktopUiTheme.AttachSpringPanel(panel.gameObject);
            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Tasks & Reminders", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.TasksCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            Image banner = DesktopUiTheme.CreatePanel("ReminderBanner", rt, theme.RoundedPanelSprite, DesktopUiTheme.AccentRoseSoft, theme.RoundedBorderSprite, DesktopUiTheme.AccentRose, raycastTarget: true);
            var bannerVlg = banner.gameObject.AddComponent<VerticalLayoutGroup>();
            bannerVlg.padding = new RectOffset(8, 8, 6, 6);
            bannerVlg.spacing = 4f;
            bannerVlg.childForceExpandWidth = true;
            bannerVlg.childForceExpandHeight = false;
            bannerVlg.childControlWidth = true;
            bannerVlg.childControlHeight = true;
            view.ActiveReminderTitleText = DesktopUiTheme.CreateText("Title", banner.transform, theme, "Reminder Due!", 12f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            RectTransform bannerBtns = DesktopUiTheme.CreateRow("BannerBtns", banner.transform, 6f, 24f);
            view.ActiveReminderSnoozeButton = DesktopUiTheme.CreateButton("SnoozeBtn", bannerBtns, theme, "Snooze 5m", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 11f, 88f, 24f, true, out _);
            view.ActiveReminderDismissButton = DesktopUiTheme.CreateButton("DismissBtn", bannerBtns, theme, "Dismiss", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 76f, 24f, true, out _);
            banner.gameObject.SetActive(false);
            view.ActiveReminderBanner = banner.gameObject;

            Image pomoStrip = DesktopUiTheme.CreatePanel("PomodoroStrip", rt, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, raycastTarget: false);
            var pomoHlg = pomoStrip.gameObject.AddComponent<HorizontalLayoutGroup>();
            pomoHlg.padding = new RectOffset(8, 8, 4, 4);
            pomoHlg.spacing = 4f;
            pomoHlg.childAlignment = TextAnchor.MiddleLeft;
            pomoHlg.childForceExpandWidth = false;
            pomoHlg.childForceExpandHeight = false;
            pomoHlg.childControlWidth = true;
            pomoHlg.childControlHeight = true;
            pomoStrip.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;

            view.PomodoroStatusText = DesktopUiTheme.CreateText("PomoStatus", pomoStrip.transform, theme, "Focus Idle • 25:00", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            view.PomodoroStatusText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.PomodoroStartPauseButton = DesktopUiTheme.CreateButton("StartPauseBtn", pomoStrip.transform, theme, "Start", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 52f, 24f, true, out view.PomodoroStartPauseLabel);
            view.PomodoroSkipButton = DesktopUiTheme.CreateButton("SkipBtn", pomoStrip.transform, theme, "Skip", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 42f, 24f, true, out _);
            view.PomodoroResetButton = DesktopUiTheme.CreateButton("ResetBtn", pomoStrip.transform, theme, "Reset", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 46f, 24f, true, out _);

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("TasksScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform scrollContent);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            DesktopUiTheme.CreateText("TodoSecLabel", scrollContent, theme, "Quick To-Do Checklist", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform todoAddRow = DesktopUiTheme.CreateRow("TodoAddRow", scrollContent, 6f, 30f);
            view.TodoInputField = DesktopUiTheme.CreateInputField("TodoInput", todoAddRow, theme, "Add a task...", 12f, false, 30f);
            view.TodoAddButton = DesktopUiTheme.CreateButton("TodoAddBtn", todoAddRow, theme, "Add", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 50f, 30f, false, out _);

            view.TodosListContent = DesktopUiTheme.CreateColumn("TodosList", scrollContent, 4f);

            DesktopUiTheme.CreateText("RemSecLabel", scrollContent, theme, "Timed & Wellness Reminders", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.ReminderInputField = DesktopUiTheme.CreateInputField("ReminderInput", scrollContent, theme, "Reminder title (e.g. Check oven)", 12f, false, 30f);

            RectTransform remBtnsRow = DesktopUiTheme.CreateRow("RemBtnsRow", scrollContent, 6f, 26f);
            view.Reminder15Button = DesktopUiTheme.CreateButton("Rem15Btn", remBtnsRow, theme, "Remind 15m", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, true, out _);
            view.Reminder15Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.Reminder30Button = DesktopUiTheme.CreateButton("Rem30Btn", remBtnsRow, theme, "Remind 30m", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, true, out _);
            view.Reminder30Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.HydrationToggle = DesktopUiTheme.CreateToggle("HydrationToggle", scrollContent, theme, "Recurring Hydration Reminder (45m)", 12f, false);
            view.RemindersListContent = DesktopUiTheme.CreateColumn("RemindersList", scrollContent, 4f);

            view.TasksPopoverRoot = panel.gameObject;
            view.TasksPopoverRect = rt;
        }

        private static void BuildSettingsDrawer(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image panel = DesktopUiTheme.CreatePanel(
                "SettingsDrawer",
                root,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = panel.rectTransform;
            DesktopUiTheme.AttachSpringPanel(panel.gameObject);
            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 8);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Settings", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.SettingsCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            RectTransform tabRow = DesktopUiTheme.CreateRow("TabsRow", rt, 6f, 28f);
            view.TabAvatarButton = DesktopUiTheme.CreateButton("TabAvatar", tabRow, theme, "Avatar", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, true, out _);
            view.TabAvatarButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.TabAvatarBg = view.TabAvatarButton.GetComponent<Image>();

            view.TabAiButton = DesktopUiTheme.CreateButton("TabAi", tabRow, theme, "AI & Memory", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, null, 26f, true, out _);
            view.TabAiButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.TabAiBg = view.TabAiButton.GetComponent<Image>();

            view.TabDesktopButton = DesktopUiTheme.CreateButton("TabDesktop", tabRow, theme, "Voice & Desktop", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, null, 26f, true, out _);
            view.TabDesktopButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.TabDesktopBg = view.TabDesktopButton.GetComponent<Image>();

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("SettingsScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform scrollContent);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            view.TabAvatarBody = BuildAvatarSettingsTab(scrollContent, theme, view);
            view.TabAiBody = BuildAiSettingsTab(scrollContent, theme, view);
            view.TabDesktopBody = BuildDesktopSettingsTab(scrollContent, theme, view);

            view.TabAvatarBody.SetActive(true);
            view.TabAiBody.SetActive(false);
            view.TabDesktopBody.SetActive(false);

            view.SettingsFeedbackText = DesktopUiTheme.CreateText("FeedbackText", rt, theme, string.Empty, 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            view.SettingsFeedbackText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            view.SettingsDrawerRoot = panel.gameObject;
            view.SettingsDrawerRect = rt;
        }

        private static GameObject BuildAvatarSettingsTab(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabAvatarBody", parent, 6f, new RectOffset(4, 4, 4, 6));

            view.ActiveAvatarLabel = DesktopUiTheme.CreateText("ActiveAvatar", col, theme, "Active: Shiba Miyuki (Default)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform vrmBtns = DesktopUiTheme.CreateRow("VrmBtns", col, 6f, 26f);
            view.LoadCustomVrmButton = DesktopUiTheme.CreateButton("LoadVrmBtn", vrmBtns, theme, "Load Custom .vrm", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out _);
            view.LoadCustomVrmButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ResetDefaultVrmButton = DesktopUiTheme.CreateButton("ResetVrmBtn", vrmBtns, theme, "Reset Default VRM", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, null, 26f, false, out _);
            view.ResetDefaultVrmButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            RectTransform renderStyleRow = DesktopUiTheme.CreateRow("RenderStyleRow", col, 6f, 26f);
            TextMeshProUGUI renderStyleHeader = DesktopUiTheme.CreateText("RenderStyleLabel", renderStyleRow, theme, "Render Style", 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            renderStyleHeader.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.RenderStyleCycleButton = DesktopUiTheme.CreateButton("RenderStyleCycleBtn", renderStyleRow, theme, "Auto", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 118f, 26f, false, out view.RenderStyleCycleLabel);
            view.OpenImportCalibrationButton = DesktopUiTheme.CreateButton("CalibrateAvatarBtn", renderStyleRow, theme, "Calibrate", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10.5f, 76f, 26f, false, out _);

            DesktopUiTheme.CreateText("PropsHeader", col, theme, "Body Proportions", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.BustSlider = DesktopUiTheme.CreateLabeledSlider("BustSlider", col, theme, "Bust", 0f, 1.5f, 0f, out view.BustValueText);
            view.WaistSlider = DesktopUiTheme.CreateLabeledSlider("WaistSlider", col, theme, "Waist", 0f, 1.5f, 0f, out view.WaistValueText);
            view.HipSlider = DesktopUiTheme.CreateLabeledSlider("HipSlider", col, theme, "Hip", 0f, 1.5f, 0f, out view.HipValueText);
            view.ThighSlider = DesktopUiTheme.CreateLabeledSlider("ThighSlider", col, theme, "Thigh", 0f, 1.5f, 0f, out view.ThighValueText);

            DesktopUiTheme.CreateText("LivelinessHeader", col, theme, "Interaction Liveliness", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonRows(col, theme, new[] { ("Calm", "calm"), ("Natural", "natural"), ("Expressive", "expressive") }, 3, DesktopUiTheme.TextPrimary, view.LivelinessPresetButtons);

            DesktopUiTheme.CreateText("CamHeader", col, theme, "Camera Preset", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonRows(col, theme, new[]
            {
                ("Face", "face"), ("Upper", "upper"), ("Full", "full"),
                ("Front Seated", "Front Seated"), ("3/4 Side Work", "3/4 Side Work"),
                ("ASMR Close-Up", "Desk Head-Rest ASMR Close-Up"), ("Standing", "Standing")
            }, 3, DesktopUiTheme.TextPrimary, view.CameraPresetButtons);

            DesktopUiTheme.CreateText("BackdropHeader", col, theme, "Background Style", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonRows(col, theme, new[]
            {
                ("Cozy Study Desk", "Cozy Study Desk"),
                ("2.5D Anime Room", "Anime Room"),
                ("Studio Stage", "Studio Stage"),
                ("Modern Loft", "Modern Loft"),
                ("Cafe Window", "Cafe Window")
            }, 3, DesktopUiTheme.TextPrimary, view.BackdropPresetButtons);

            DesktopUiTheme.CreateText("WorkPeriodHeader", col, theme, "Work Period (Time-of-Day)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonRows(col, theme, new[]
            {
                ("Auto", "Auto"), ("Morning", "Morning"), ("Noon", "Noon"),
                ("Sunset", "Sunset"), ("Night", "Night")
            }, 3, DesktopUiTheme.TextPrimary, view.WorkPeriodButtons);

            DesktopUiTheme.CreateText("WeatherHeader", col, theme, "Window Weather VFX", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonRows(col, theme, new[]
            {
                ("Clear", "Clear"), ("Light Rain", "Light Rain"), ("Snowflakes", "Snowflakes"),
                ("Sakura", "Cherry Blossoms"), ("Stars", "Shooting Stars"), ("Fireworks", "Fireworks")
            }, 3, DesktopUiTheme.TextPrimary, view.WeatherPresetButtons);

            DesktopUiTheme.CreateText("ActivityHeader", col, theme, "Seated Activity", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonRows(col, theme, new[]
            {
                ("Idle", "Idle"), ("Typing / CAD", "TypingCad"), ("Sip Tea", "SipTea"),
                ("Stretch & Yawn", "StretchYawn"), ("Wave & Sit", "WaveAndSit"),
                ("Chat Listen", "ChatListen"), ("Desk ASMR", "DeskHeadRestAsmr")
            }, 3, DesktopUiTheme.AccentCyan, view.ActivityButtons);

            DesktopUiTheme.CreateText("LightHeader", col, theme, "Lighting Preset", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonRows(col, theme, new[]
            {
                ("Studio Dark", "Studio Dark"),
                ("Daylight Sun", "Daylight Sun"),
                ("Sunset Warmth", "Sunset Warmth"),
                ("Midnight Neon", "Midnight Neon")
            }, 2, DesktopUiTheme.TextPrimary, view.LightingPresetButtons);

            DesktopUiTheme.CreateText("ExprHeader", col, theme, "Quick Expression", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonRows(col, theme, new[]
            {
                ("Neutral", "neutral"), ("Happy", "happy"), ("Relaxed", "relaxed"),
                ("Surprised", "surprised"), ("Sad", "sad"), ("Angry", "angry")
            }, 3, DesktopUiTheme.TextPrimary, view.ExpressionButtons);

            DesktopUiTheme.CreateText("GestHeader", col, theme, "Quick Gesture", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonRows(col, theme, new[]
            {
                ("Idle", "Idle"), ("Wave", "Wave"), ("Peace", "Peace"), ("Nod", "Nod"),
                ("Think", "Think"), ("Bow", "Bow"), ("Headpat", "Headpat_React")
            }, 4, DesktopUiTheme.AccentCyan, view.SettingsGestureButtons);

            return col.gameObject;
        }

        private static GameObject BuildAiSettingsTab(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabAiBody", parent, 6f, new RectOffset(4, 4, 4, 6));

            view.AiTabLlmStatusText = DesktopUiTheme.CreateText("AiTabStatus", col, theme, "Status: Offline Persona", 11f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            view.OpenSetupWizardAiButton = DesktopUiTheme.CreateButton("OpenSetupWizardAiBtn", col, theme, "Setup & Health Wizard", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, true, out _);
            RectTransform round24AiRow = DesktopUiTheme.CreateRow("Round24AiRow", col, 4f, 26f);
            view.OpenMemoryMapAiButton = DesktopUiTheme.CreateButton("OpenMemoryMapAiBtn", round24AiRow, theme, "Memory", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 10.5f, null, 26f, true, out _);
            view.OpenMemoryMapAiButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.OpenMcpBridgeAiButton = DesktopUiTheme.CreateButton("OpenMcpBridgeAiBtn", round24AiRow, theme, "MCP Tools", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10.5f, null, 26f, true, out _);
            view.OpenMcpBridgeAiButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.OpenLanSyncAiButton = DesktopUiTheme.CreateButton("OpenLanSyncAiBtn", round24AiRow, theme, "Sync QR", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10.5f, null, 26f, true, out _);
            view.OpenLanSyncAiButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ConnectLmStudioButton = DesktopUiTheme.CreateButton("ConnectLmStudioBtn", col, theme, "Connect / Load LM Studio", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out view.ConnectLmStudioLabel);
            view.AutoStartLmStudioToggle = DesktopUiTheme.CreateToggle("AutoStartLmStudioToggle", col, theme, "Auto-Start LM Studio on Launch", 11f, false);

            DesktopUiTheme.CreateText("PrefModelHeader", col, theme, "Preferred Model", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform prefRow = DesktopUiTheme.CreateRow("PreferredModelRow", col, 6f, 30f);
            view.PreferredModelInput = DesktopUiTheme.CreateInputField("PreferredModelInput", prefRow, theme, "google/gemma-4-e2b", 11f, false, 30f);
            view.CyclePreferredModelButton = DesktopUiTheme.CreateButton("CyclePrefModelBtn", prefRow, theme, "Cycle", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, 56f, 30f, false, out _);

            DesktopUiTheme.CreateText("UrlHeader", col, theme, "LM Studio Loopback URL", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.LmStudioUrlInput = DesktopUiTheme.CreateInputField("LmStudioUrlInput", col, theme, "http://127.0.0.1:1234", 12f, false, 30f);
            view.LmStudioUrlStatusText = DesktopUiTheme.CreateText("LmUrlStatus", col, theme, "Valid loopback URL", 10f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);

            RectTransform modelHeader = DesktopUiTheme.CreateRow("ModelRow", col, 6f, 26f);
            view.SelectedModelLabel = DesktopUiTheme.CreateText("SelectedModel", modelHeader, theme, "Model: Auto (First Loaded)", 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            view.SelectedModelLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.RefreshModelsButton = DesktopUiTheme.CreateButton("RefreshModelsBtn", modelHeader, theme, "Refresh Models", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 104f, 26f, false, out _);

            view.ModelsListContent = DesktopUiTheme.CreateColumn("ModelsList", col, 4f);

            DesktopUiTheme.CreateText("PromptHeader", col, theme, "System Prompt", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.SystemPromptInput = DesktopUiTheme.CreateInputField("SystemPromptInput", col, theme, "Persona instructions...", 11f, true, 68f);
            view.ApplySystemPromptButton = DesktopUiTheme.CreateButton("ApplyPromptBtn", col, theme, "Save Prompt & AI Settings", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out _);

            view.TemperatureSlider = DesktopUiTheme.CreateLabeledSlider("TempSlider", col, theme, "Temperature", 0f, 1.5f, 0.65f, out view.TemperatureValueText, DesktopUiTheme.AccentRose);

            DesktopUiTheme.CreateText("MemHeader", col, theme, "Pinned Memories", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform memAddRow = DesktopUiTheme.CreateRow("MemAddRow", col, 6f, 30f);
            view.MemoryInputField = DesktopUiTheme.CreateInputField("MemInput", memAddRow, theme, "Add pinned memory...", 11f, false, 30f);
            view.AddMemoryButton = DesktopUiTheme.CreateButton("AddMemBtn", memAddRow, theme, "Pin", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 11f, 46f, 30f, false, out _);
            view.MemoriesListContent = DesktopUiTheme.CreateColumn("MemoriesList", col, 4f);

            DesktopUiTheme.CreateText("BackupHeader", col, theme, "Portable JSON Backup & History", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform backupRow = DesktopUiTheme.CreateRow("BackupRow", col, 4f, 26f);
            view.ExportBackupButton = DesktopUiTheme.CreateButton("ExportBtn", backupRow, theme, "Export JSON", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out _);
            view.ExportBackupButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ImportBackupButton = DesktopUiTheme.CreateButton("ImportBtn", backupRow, theme, "Import JSON", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 11f, null, 26f, false, out _);
            view.ImportBackupButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ClearChatButton = DesktopUiTheme.CreateButton("ClearChatBtn", backupRow, theme, "Clear Chat", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 11f, null, 26f, false, out _);
            view.ClearChatButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            return col.gameObject;
        }

        private static GameObject BuildDesktopSettingsTab(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabDesktopBody", parent, 6f, new RectOffset(4, 4, 4, 6));

            DesktopUiTheme.CreateText("VoiceHeader", col, theme, "Voice, Language & Local Engines", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.VoiceLanguageButton = DesktopUiTheme.CreateButton("VoiceLangBtn", col, theme, "Language: English (Kokoro)", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, null, 26f, false, out view.VoiceLanguageLabel);
            view.VoicePresetButton = DesktopUiTheme.CreateButton("VoicePresetBtn", col, theme, "Voice Preset: Miyuki Graceful", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, null, 26f, false, out view.VoicePresetLabel);
            view.VoiceEngineStatusText = DesktopUiTheme.CreateText("VoiceEngineStatus", col, theme, "Voice Engine: Checking...", 10f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);

            view.TtsEnabledToggle = DesktopUiTheme.CreateToggle("TtsToggle", col, theme, "Voice Output Enabled", 12f, true);
            view.EmotionProsodyToggle = DesktopUiTheme.CreateToggle("EmotionProsodyToggle", col, theme, "Emotion-Adaptive Tone", 12f, true);
            view.AutoManageVoiceEnginesToggle = DesktopUiTheme.CreateToggle("AutoVoiceEnginesToggle", col, theme, "Auto-Start Local Voice Engine", 12f, true);

            view.SpeechRateSlider = DesktopUiTheme.CreateLabeledSlider("RateSlider", col, theme, "Speech Rate", 0.5f, 2.0f, 1.04f, out view.SpeechRateValueText);
            view.SpeechVolumeSlider = DesktopUiTheme.CreateLabeledSlider("VolSlider", col, theme, "Speech Volume", 0f, 1.0f, 0.90f, out view.SpeechVolumeValueText);
            view.TestVoiceButton = DesktopUiTheme.CreateButton("TestVoiceBtn", col, theme, "Test Voice", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out _);

            view.NeuralTtsEnabledToggle = DesktopUiTheme.CreateToggle("NeuralTtsToggle", col, theme, "Loopback Neural WAV TTS", 12f, false);
            DesktopUiTheme.CreateText("KokoroUrlHeader", col, theme, "Kokoro Loopback URL", 10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            view.NeuralTtsUrlInput = DesktopUiTheme.CreateInputField("NeuralUrlInput", col, theme, "http://127.0.0.1:5002/v1/audio/speech", 11f, false, 30f);
            view.NeuralTtsUrlStatusText = DesktopUiTheme.CreateText("NeuralUrlStatus", col, theme, "Valid loopback URL", 10f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);

            DesktopUiTheme.CreateText("VoiceVoxUrlHeader", col, theme, "VOICEVOX Loopback URL", 10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            view.VoiceVoxUrlInput = DesktopUiTheme.CreateInputField("VoiceVoxUrlInput", col, theme, "http://127.0.0.1:50021", 11f, false, 30f);
            view.VoiceVoxUrlStatusText = DesktopUiTheme.CreateText("VoiceVoxUrlStatus", col, theme, "Valid loopback URL", 10f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);

            DesktopUiTheme.CreateText("BehaviorHeader", col, theme, "Autonomy & Pomodoro Durations (min)", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.IdleAutonomyToggle = DesktopUiTheme.CreateToggle("AutonomyToggle", col, theme, "Idle Autonomy & Ambient Thoughts", 12f, true);

            CreateStepperRow(col, theme, "Work (m)", out view.PomoWorkMinusButton, out view.PomoWorkValueText, out view.PomoWorkPlusButton);
            CreateStepperRow(col, theme, "Short Break (m)", out view.PomoShortMinusButton, out view.PomoShortValueText, out view.PomoShortPlusButton);
            CreateStepperRow(col, theme, "Long Break (m)", out view.PomoLongMinusButton, out view.PomoLongValueText, out view.PomoLongPlusButton);

            DesktopUiTheme.CreateText("WindowHeader", col, theme, "Window, Monitors & Startup", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.FullscreenDndToggle = DesktopUiTheme.CreateToggle("FullscreenDndToggle", col, theme, "Fullscreen Auto-Hide (DND)", 12f, true);
            view.ClickThroughLockToggle = DesktopUiTheme.CreateToggle("ClickLockToggle", col, theme, "Click-Through Lock (Pass All Clicks)", 12f, false);

            var snapSpecs = new[]
            {
                ("Bottom-Right", DesktopCornerAnchor.BottomRight),
                ("Bottom-Left", DesktopCornerAnchor.BottomLeft),
                ("Top-Right", DesktopCornerAnchor.TopRight),
                ("Top-Left", DesktopCornerAnchor.TopLeft),
                ("Center", DesktopCornerAnchor.Center)
            };
            AddEnumButtonRows(col, theme, snapSpecs, 3, DesktopUiTheme.TextPrimary, view.SnapAnchorButtons);

            view.CycleMonitorButton = DesktopUiTheme.CreateButton("CycleMonitorBtn", col, theme, "Cycle Monitor", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out _);
            view.OpenSetupWizardDesktopButton = DesktopUiTheme.CreateButton("OpenSetupWizardDesktopBtn", col, theme, "Setup & Health Wizard", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, true, out _);
            view.HotkeyDisplayText = DesktopUiTheme.CreateText("HotkeyInfo", col, theme, "Hotkeys: Ctrl+Shift+M (Summon) • Ctrl+Shift+Space (PTT)", 10.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
            view.StartupToggle = DesktopUiTheme.CreateToggle("StartupToggle", col, theme, "Launch on Windows Startup", 12f, false);

            return col.gameObject;
        }

        private static void CreateStepperRow(
            Transform parent,
            DesktopUiThemeResources theme,
            string label,
            out Button minusBtn,
            out TextMeshProUGUI valueText,
            out Button plusBtn)
        {
            RectTransform row = DesktopUiTheme.CreateRow($"Stepper_{label}", parent, 6f, 24f);
            TextMeshProUGUI lbl = DesktopUiTheme.CreateText("Label", row, theme, label, 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            minusBtn = DesktopUiTheme.CreateButton("Minus", row, theme, "-", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 12f, 26f, 24f, true, out _);
            valueText = DesktopUiTheme.CreateText("Val", row, theme, "25", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
            var valLe = valueText.gameObject.AddComponent<LayoutElement>();
            valLe.preferredWidth = 34f;
            plusBtn = DesktopUiTheme.CreateButton("Plus", row, theme, "+", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 12f, 26f, 24f, true, out _);
        }

        private static void AddButtonRows(
            Transform parent,
            DesktopUiThemeResources theme,
            (string label, string key)[] items,
            int perRow,
            Color textColor,
            Dictionary<string, Button> targetDict)
        {
            RectTransform currentRow = null;
            for (int i = 0; i < items.Length; i++)
            {
                if (i % perRow == 0)
                {
                    currentRow = DesktopUiTheme.CreateRow($"Row_{i}", parent, 4f, 24f);
                }

                (string label, string key) = items[i];
                Button btn = DesktopUiTheme.CreateButton($"Btn_{key}", currentRow, theme, label, DesktopUiTheme.ButtonBg, textColor, 10f, null, 24f, false, out _);
                btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                targetDict[key] = btn;
            }
        }

        private static void AddEnumButtonRows<TEnum>(
            Transform parent,
            DesktopUiThemeResources theme,
            (string label, TEnum key)[] items,
            int perRow,
            Color textColor,
            Dictionary<TEnum, Button> targetDict)
        {
            RectTransform currentRow = null;
            for (int i = 0; i < items.Length; i++)
            {
                if (i % perRow == 0)
                {
                    currentRow = DesktopUiTheme.CreateRow($"Row_{i}", parent, 4f, 24f);
                }

                (string label, TEnum key) = items[i];
                Button btn = DesktopUiTheme.CreateButton($"Btn_{key}", currentRow, theme, label, DesktopUiTheme.ButtonBg, textColor, 10f, null, 24f, false, out _);
                btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                targetDict[key] = btn;
            }
        }
    }
}

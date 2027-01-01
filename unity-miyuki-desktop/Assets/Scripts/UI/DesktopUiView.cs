using System;
using System.Collections.Generic;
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
    /// Domain-specific drawer widget references are split across partial files
    /// (<c>DesktopUiView.Settings.cs</c>, <c>DesktopUiView.Environment.cs</c>, <c>DesktopUiView.Creative.cs</c>).
    /// </summary>
    public sealed partial class DesktopUiView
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

        // Frameless Hybrid Story Cinema Lower-Third Bar
        public GameObject StoryBarRoot;
        public RectTransform StoryBarRect;
        public TextMeshProUGUI StoryEpisodeTitleText;
        public Button StoryCloseButton;
        public TextMeshProUGUI StoryEnglishText;
        public TextMeshProUGUI StoryJapaneseText;
        public readonly List<Button> StoryChoiceButtons = new List<Button>(3);
        public readonly List<TextMeshProUGUI> StoryChoiceLabels = new List<TextMeshProUGUI>(3);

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

using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    public sealed class CreativeStudioModalView
    {
        public GameObject Root;
        public RectTransform Rect;
        public Button CloseButton;

        // Studio HUD Pill, Live Webcam Badge, 4-3-2-1-GO! Banner & Photo Floating Toolbar
        public RectTransform PillRect;
        public CanvasGroup PillGroup;
        public Button PillButton;
        public TextMeshProUGUI PillLabel;
        public GameObject WebcamLiveBadgeRoot;
        public TextMeshProUGUI WebcamLiveLabel;
        public Button WebcamLiveStopButton;
        public GameObject CountInBannerRoot;
        public TextMeshProUGUI CountInLabel;
        public GameObject PhotoToolbarRoot;
        public Button PhotoToolbarFreezeButton;
        public TextMeshProUGUI PhotoToolbarFreezeLabel;
        public Button PhotoToolbarCaptureButton;
        public Button PhotoToolbarCloseButton;

        // 3 Tabs
        public Button TabMvButton;
        public Button TabWebcamButton;
        public Button TabPhotoButton;
        public GameObject TabMvBody;
        public GameObject TabWebcamBody;
        public GameObject TabPhotoBody;

        // Tab 0 — AI MV Director
        public readonly Dictionary<string, Button> MvPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Button MvIntervalToggleButton;
        public TextMeshProUGUI MvIntervalToggleLabel;
        public Button MvDofToggleButton;
        public TextMeshProUGUI MvDofToggleLabel;
        public Button MvSparkleToggleButton;
        public TextMeshProUGUI MvSparkleToggleLabel;
        public Button MvDirectorToggleButton;
        public TextMeshProUGUI MvDirectorToggleLabel;
        public Button MvExportMp4Button;
        public Button MvCancelExportButton;
        public TextMeshProUGUI MvStatusText;

        // Tab 1 — Webcam & Practice
        public Button WebcamMirrorToggleButton;
        public TextMeshProUGUI WebcamMirrorToggleLabel;
        public Button WebcamFlipToggleButton;
        public TextMeshProUGUI WebcamFlipToggleLabel;
        public Button PracticeStartButton;
        public TextMeshProUGUI PracticeStartLabel;
        public Button PracticeTempoMinusButton;
        public TextMeshProUGUI PracticeTempoValueText;
        public Button PracticeTempoPlusButton;
        public Button PracticeSetAButton;
        public Button PracticeSetBButton;
        public Button PracticeClearAbButton;
        public TextMeshProUGUI PracticeAbStatusText;
        public Button RecordVrmaButton;
        public TextMeshProUGUI RecordVrmaLabel;
        public Button StageDuetManifestButton;
        public TextMeshProUGUI WebcamU5TelemetryText;
        public TextMeshProUGUI WebcamStatusText;
        public ChoreographyCoachUiView CoachView;

        // Tab 2 — 4K Photo & Diary
        public Button PhotoFreezeToggleButton;
        public TextMeshProUGUI PhotoFreezeToggleLabel;
        public Button PhotoSubLightButton;
        public Button PhotoSubBokehButton;
        public GameObject PhotoLightPanelRoot;
        public GameObject PhotoBokehPanelRoot;
        public readonly Dictionary<string, Button> PhotoExprButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> PhotoLightingButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Slider PhotoKeySlider;
        public TextMeshProUGUI PhotoKeyValueText;
        public Slider PhotoRimSlider;
        public TextMeshProUGUI PhotoRimValueText;
        public Slider PhotoAmbientSlider;
        public TextMeshProUGUI PhotoAmbientValueText;
        public Button PhotoBokehToggleButton;
        public TextMeshProUGUI PhotoBokehToggleLabel;
        public Button PhotoAutoFocusEyeButton;
        public TextMeshProUGUI PhotoAutoFocusEyeLabel;
        public Button PhotoResetBokehButton;
        public Slider PhotoApertureSlider;
        public TextMeshProUGUI PhotoApertureValueText;
        public GameObject PhotoMilestoneOfferRoot;
        public TextMeshProUGUI PhotoMilestoneOfferText;
        public Button PhotoMilestoneFrameLatestButton;
        public Button PhotoMilestoneDismissButton;
        public Slider PhotoFocusDistSlider;
        public TextMeshProUGUI PhotoFocusDistValueText;
        public Slider PhotoFocalLenSlider;
        public TextMeshProUGUI PhotoFocalLenValueText;
        public TMP_InputField PhotoCaptionInput;
        public Button PhotoCapture1080Button;
        public Button PhotoCapture4KButton;
        public Button PhotoClearLightButton;
        public TextMeshProUGUI PhotoStatusText;
        public RectTransform DiaryListContent;
        public ScrapbookUiView ScrapbookView;
        public CinemaTimelineUiView CinemaView;
    }

    /// <summary>
    /// Builds the Frosted-Glass Creative Studio Modal (AI MV Director, Webcam &amp; Practice,
    /// 4K Photo &amp; Diary), StudioCreativePill, LIVE Webcam badge, 4-3-2-1-GO! banner, and Photo toolbar.
    /// </summary>
    internal static class StudioCreativeModeBuilder
    {
        internal static void BuildCreativePillAndOverlays(
            RectTransform contentRoot,
            DesktopUiThemeResources theme,
            DesktopUiView view)
        {
            if (contentRoot == null || theme == null || view == null) return;
            CreativeStudioModalView cv = view.CreativeStudioView ??= new CreativeStudioModalView();

            Transform pillParent = view.StudioTopLeftQuickPillsRect != null ? (Transform)view.StudioTopLeftQuickPillsRect : contentRoot;
            cv.PillButton = StudioHudLayoutHelper.CreateTopLeftQuickPill(
                "StudioCreativePill", "CreativePillLabel", pillParent, theme, "Creative",
                new Color(0.08f, 0.14f, 0.25f, 0.78f), DesktopUiTheme.AccentRose,
                356f, 96f, out _, out cv.PillRect, out cv.PillGroup, out cv.PillLabel,
                anchoredY: view.StudioTopLeftQuickPillsRect != null ? 0f : -134f,
                fontSize: 10.5f, labelPadX: 6f);

            RectTransform badgeParent = view.StudioTopCenterBadgeStackRect != null ? view.StudioTopCenterBadgeStackRect : contentRoot;
            BuildWebcamLiveBadge(badgeParent, theme, cv);
            BuildPracticeCountInBanner(contentRoot, theme, cv);
            BuildPhotoFloatingToolbar(contentRoot, theme, cv);
            cv.CoachView ??= new ChoreographyCoachUiView();
            StudioChoreographyCoachBuilder.BuildShowdownHudOverlay(contentRoot, theme, cv.CoachView);
        }

        private static void BuildWebcamLiveBadge(RectTransform parent, DesktopUiThemeResources theme, CreativeStudioModalView cv)
        {
            Image badge = StudioHudLayoutHelper.CreateFrostedHorizontalBar(
                "WebcamLiveBadge", parent, theme, new Vector2(0.5f, 1f),
                new Vector2(0f, -18f), new Vector2(228f, 28f),
                15f, 4f, new RectOffset(10, 6, 3, 3), 6f,
                frostTint: new Color(0.10f, 0.22f, 0.26f, 0.88f),
                borderColor: DesktopUiTheme.AccentEmerald,
                blockAvatarDrag: false, addCanvasGroup: false);

            cv.WebcamLiveLabel = DesktopUiTheme.CreateText(
                "WebcamLiveLabel", badge.rectTransform, theme, "LIVE • Webcam Mirror", 10f,
                DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            UiBuilderPrimitives.GetOrAddLayoutElement(cv.WebcamLiveLabel.gameObject).flexibleWidth = 1f;
            cv.WebcamLiveStopButton = DesktopUiTheme.CreateButton(
                "WebcamLiveStopBtn", badge.rectTransform, theme, "Stop", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentDanger, 9.5f, 44f, 20f, pill: true, out _);

            badge.gameObject.SetActive(false);
            cv.WebcamLiveBadgeRoot = badge.gameObject;
        }

        private static void BuildPracticeCountInBanner(RectTransform parent, DesktopUiThemeResources theme, CreativeStudioModalView cv)
        {
            Image banner = StudioHudLayoutHelper.CreateAnchoredFrostedPanel(
                "PracticeCountInBanner", parent, theme, new Vector2(0.5f, 0f),
                new Vector2(0f, 108f), new Vector2(180f, 44f),
                cornerRadius: 18f, blurRadius: 5f,
                frostTint: new Color(0.08f, 0.12f, 0.24f, 0.90f),
                borderColor: DesktopUiTheme.AccentAmber,
                raycastTarget: false, blockAvatarDrag: false);

            cv.CountInLabel = DesktopUiTheme.CreateText(
                "CountInLabel", banner.rectTransform, theme, "4", 22f, DesktopUiTheme.AccentAmber,
                TextAlignmentOptions.Center, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            DesktopUiTheme.StretchFill(cv.CountInLabel.rectTransform, 8f, 2f);

            banner.gameObject.SetActive(false);
            cv.CountInBannerRoot = banner.gameObject;
        }

        private static void BuildPhotoFloatingToolbar(RectTransform parent, DesktopUiThemeResources theme, CreativeStudioModalView cv)
        {
            Image bar = StudioHudLayoutHelper.CreateFrostedHorizontalBar(
                "PhotoModeToolbar", parent, theme, new Vector2(0.5f, 0f),
                new Vector2(0f, 76f), new Vector2(286f, 34f),
                16f, 5f, new RectOffset(8, 8, 4, 4), 6f,
                borderColor: DesktopUiTheme.BorderCyan, addCanvasGroup: false);

            RectTransform rt = bar.rectTransform;
            cv.PhotoToolbarFreezeButton = DesktopUiTheme.CreateButton("TbFreezeBtn", rt, theme, "Freeze: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 92f, 24f, pill: true, out cv.PhotoToolbarFreezeLabel);
            cv.PhotoToolbarCaptureButton = DesktopUiTheme.CreateButton("TbCaptureBtn", rt, theme, "Snap 4K", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, 84f, 24f, pill: true, out _);
            cv.PhotoToolbarCloseButton = DesktopUiTheme.CreateButton("TbUnfreezeBtn", rt, theme, "Resume", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 74f, 24f, pill: true, out _);

            bar.gameObject.SetActive(false);
            cv.PhotoToolbarRoot = bar.gameObject;
        }

        internal static void BuildCreativeStudioModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;
            CreativeStudioModalView v = view.CreativeStudioView ??= new CreativeStudioModalView();

            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "CreativeStudioModal", 428f, 476f, 10f, 5f, out GameObject rootGo);
            v.Root = rootGo;
            v.Rect = rt;
            UiBuilderPrimitives.CreateModalHeader(rt, theme, "Creative Studio", out v.CloseButton);

            RectTransform tabsRow = DesktopUiTheme.CreateRow("TabsRow", rt, 4f, 26f);
            v.TabMvButton = CreateTabBtn("TabMvBtn", tabsRow, theme, "MV Director", true, 1.0f);
            v.TabWebcamButton = CreateTabBtn("TabWebcamBtn", tabsRow, theme, "Webcam", false, 0.82f);
            v.TabPhotoButton = CreateTabBtn("TabPhotoBtn", tabsRow, theme, "4K Photo", false, 0.85f);
            Release30DUiView r30d = StudioRelease30DBuilder.EnsureView(view);
            r30d.TabBroadcastButton = CreateTabBtn("TabBroadcastBtn", tabsRow, theme, "Broadcast & Packs", false, 1.38f);

            BuildMvTab(rt, theme, v);
            BuildWebcamTab(rt, theme, v);
            BuildPhotoTab(rt, theme, v);
            StudioRelease30DBuilder.BuildBroadcastAndPacksTab(rt, theme, view);

            v.TabMvBody.SetActive(true);
            v.TabWebcamBody.SetActive(false);
            v.TabPhotoBody.SetActive(false);
            if (r30d.TabBroadcastBody != null) r30d.TabBroadcastBody.SetActive(false);
        }

        private static Button CreateTabBtn(string name, Transform parent, DesktopUiThemeResources theme, string label, bool active, float flexWeight = 1f)
        {
            return UiBuilderPrimitives.CreateFlexButton(
                name, parent, theme, label,
                active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                active ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary,
                9.2f, 25f, flexWeight);
        }

        private static void BuildMvTab(Transform parent, DesktopUiThemeResources theme, CreativeStudioModalView v)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabMvBody", parent, 5f);
            UiBuilderPrimitives.GetOrAddLayoutElement(col.gameObject).flexibleHeight = 1f;

            StudioCinemaTimelineBuilder.BuildMvModeSwitcherAndTimelinePanel(col, theme, v, out RectTransform presetsCol);

            UiBuilderPrimitives.CreateSectionHeader("MvPresetHdr", presetsCol, theme, "Director Preset", DesktopUiTheme.AccentCyan, 10f);
            UiBuilderPrimitives.AddButtonRows(presetsCol, theme, new[]
            {
                ("Idol Showcase", "IdolShowcase"), ("Balcony Ballad", "BalconyBallad"),
                ("High Energy", "HighEnergyCut"), ("K-Pop Choreo", "KpopChoreo"), ("One-Take Glide", "StudioChoom")
            }, 3, DesktopUiTheme.TextPrimary, v.MvPresetButtons);

            RectTransform optsRow = DesktopUiTheme.CreateRow("MvOptsRow", presetsCol, 4f, 24f);
            v.MvIntervalToggleButton = UiBuilderPrimitives.CreateFlexButton("MvIntervalBtn", optsRow, theme, "Cuts: 4 Beats", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 23f, out v.MvIntervalToggleLabel, pill: false);
            v.MvDofToggleButton = UiBuilderPrimitives.CreateFlexButton("MvDofBtn", optsRow, theme, "Bokeh: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 9.5f, 23f, out v.MvDofToggleLabel, pill: false);
            v.MvSparkleToggleButton = UiBuilderPrimitives.CreateFlexButton("MvSparkleBtn", optsRow, theme, "Sparkles: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 9.5f, 23f, out v.MvSparkleToggleLabel, pill: false);

            v.MvDirectorToggleButton = DesktopUiTheme.CreateButton("MvDirectorToggleBtn", col, theme, "Start AI MV Director", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10.5f, null, 26f, pill: true, out v.MvDirectorToggleLabel);
            StudioCinemaTimelineBuilder.BuildMvExportOptionsRow(col, theme, v);

            RectTransform exportRow = DesktopUiTheme.CreateRow("MvExportRow", col, 6f, 26f);
            v.MvExportMp4Button = UiBuilderPrimitives.CreateFlexButton("MvExportMp4Btn", exportRow, theme, "Export MP4", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 25f);
            v.MvCancelExportButton = DesktopUiTheme.CreateButton("MvCancelExportBtn", exportRow, theme, "Cancel", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 10f, 68f, 25f, pill: true, out _);

            Image statusCard = DesktopUiTheme.CreatePanel("MvStatusCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            statusCard.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            v.MvStatusText = UiBuilderPrimitives.CreateWrappedText(
                "MvStatusText", statusCard.transform, theme,
                "Beat-synced camera cuts & Timeline 2.0 splines. 4K60 10-bit HDR10 AV1/HEVC/H.264 PyAV export.",
                9.5f, DesktopUiTheme.TextPrimary, alignment: TextAlignmentOptions.TopLeft);
            DesktopUiTheme.StretchFill(v.MvStatusText.rectTransform, 8f, 5f);

            v.TabMvBody = col.gameObject;
        }

        private static void BuildWebcamTab(Transform parent, DesktopUiThemeResources theme, CreativeStudioModalView v)
        {
            RectTransform tabCol = DesktopUiTheme.CreateColumn("TabWebcamBody", parent, 4f);
            UiBuilderPrimitives.GetOrAddLayoutElement(tabCol.gameObject).flexibleHeight = 1f;

            ChoreographyCoachUiView existingCoach = v.CoachView;
            ChoreographyCoachUiView coach = StudioChoreographyCoachBuilder.BuildModeSwitcher(tabCol, theme, out RectTransform col);
            if (existingCoach != null)
            {
                coach.ShowdownHudRoot = existingCoach.ShowdownHudRoot;
                coach.ShowdownHudTitleText = existingCoach.ShowdownHudTitleText;
                coach.ShowdownHudJudgmentText = existingCoach.ShowdownHudJudgmentText;
                coach.ShowdownHudHintText = existingCoach.ShowdownHudHintText;
                coach.ShowdownHudStopButton = existingCoach.ShowdownHudStopButton;
                coach.DanceBarOpenCoachButton = existingCoach.DanceBarOpenCoachButton;
            }
            v.CoachView = coach;

            Image noteCard = DesktopUiTheme.CreatePanel("WebcamPrivacyCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            noteCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;
            TextMeshProUGUI noteTxt = DesktopUiTheme.CreateText("NoteTxt", noteCard.transform, theme, "Opt-In Only • Zero Raw Camera Frames Saved", 9.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.Center, FontStyles.Bold);
            DesktopUiTheme.StretchFill(noteTxt.rectTransform, 6f, 2f);

            RectTransform mirRow = DesktopUiTheme.CreateRow("MirrorRow", col, 6f, 26f);
            v.WebcamMirrorToggleButton = UiBuilderPrimitives.CreateFlexButton("WebcamToggleBtn", mirRow, theme, "Start Webcam Mirror", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, 25f, out v.WebcamMirrorToggleLabel);
            v.WebcamFlipToggleButton = DesktopUiTheme.CreateButton("MirrorFlipBtn", mirRow, theme, "Flip: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 82f, 25f, pill: true, out v.WebcamFlipToggleLabel);

            UiBuilderPrimitives.CreateSectionHeader("PracticeHdr", col, theme, "Dance-With-Me Practice Mode", DesktopUiTheme.AccentRose);
            v.PracticeStartButton = DesktopUiTheme.CreateButton("PracticeStartBtn", col, theme, "Start 4-Beat Count-In Practice", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, null, 26f, pill: true, out v.PracticeStartLabel);
            UiBuilderPrimitives.CreateStepperRow(col, theme, "Tempo (0.5x-1.25x)", out v.PracticeTempoMinusButton, out v.PracticeTempoValueText, out v.PracticeTempoPlusButton);
            v.PracticeTempoValueText.text = "1.00x";

            RectTransform abRow = DesktopUiTheme.CreateRow("AbLoopRow", col, 4f, 24f);
            v.PracticeSetAButton = UiBuilderPrimitives.CreateFlexButton("SetABtn", abRow, theme, "Set A", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 23f, pill: false);
            v.PracticeSetBButton = UiBuilderPrimitives.CreateFlexButton("SetBBtn", abRow, theme, "Set B", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 23f, pill: false);
            v.PracticeClearAbButton = UiBuilderPrimitives.CreateFlexButton("ClearAbBtn", abRow, theme, "Clear A-B", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.5f, 23f, pill: false);
            v.PracticeAbStatusText = DesktopUiTheme.CreateText("AbStatus", col, theme, "A-B Loop: Off", 9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);

            RectTransform recRow = DesktopUiTheme.CreateRow("RecordAndDuetRow", col, 4f, 26f);
            v.RecordVrmaButton = UiBuilderPrimitives.CreateFlexButton("RecordVrmaBtn", recRow, theme, "Record -> .vrma Take", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.5f, 25f, out v.RecordVrmaLabel, 1.25f);
            v.StageDuetManifestButton = UiBuilderPrimitives.CreateFlexButton("StageDuetBtn", recRow, theme, "Stage Duet", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.5f, 25f, 0.85f);
            v.WebcamU5TelemetryText = DesktopUiTheme.CreateText("WebcamU5Telemetry", col, theme, "U5 Mocap 2.0 • 47 Bones (30 Fingers) • 52 ARKit • Slot-3 Idle", 8.8f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft);

            Image statusCard = DesktopUiTheme.CreatePanel("WebcamStatusCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            statusCard.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            v.WebcamStatusText = UiBuilderPrimitives.CreateWrappedText("WebcamStatusText", statusCard.transform, theme, "Ready. Toggle Webcam Mirror or start Dance-With-Me Practice.", 9.5f, DesktopUiTheme.TextPrimary, alignment: TextAlignmentOptions.TopLeft);
            DesktopUiTheme.StretchFill(v.WebcamStatusText.rectTransform, 8f, 6f);

            StudioChoreographyCoachBuilder.BuildCoachSubBody(tabCol, theme, v.CoachView);
            v.TabWebcamBody = tabCol.gameObject;
        }

        private static void BuildPhotoTab(Transform parent, DesktopUiThemeResources theme, CreativeStudioModalView v)
        {
            RectTransform tabCol = DesktopUiTheme.CreateColumn("TabPhotoBody", parent, 4f);
            UiBuilderPrimitives.GetOrAddLayoutElement(tabCol.gameObject).flexibleHeight = 1f;
            v.ScrapbookView = StudioScrapbookBuilder.BuildModeSwitcher(tabCol, theme, out RectTransform col);

            RectTransform topRow = DesktopUiTheme.CreateRow("PhotoTopRow", col, 4f, 25f);
            v.PhotoFreezeToggleButton = UiBuilderPrimitives.CreateFlexButton("PhotoFreezeBtn", topRow, theme, "Freeze Pose: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 25f, out v.PhotoFreezeToggleLabel);
            v.PhotoSubLightButton = DesktopUiTheme.CreateButton("PhotoSubLightBtn", topRow, theme, "Light", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 9.2f, 46f, 25f, pill: true, out _);
            v.PhotoSubBokehButton = DesktopUiTheme.CreateButton("PhotoSubBokehBtn", topRow, theme, "Bokeh", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, 50f, 25f, pill: true, out _);

            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Neutral", "neutral"), ("Happy", "happy"), ("Surprised", "surprised"), ("Relaxed", "relaxed")
            }, 4, DesktopUiTheme.TextPrimary, v.PhotoExprButtons);

            RectTransform lightCol = DesktopUiTheme.CreateColumn("PhotoLightPanel", col, 4f);
            UiBuilderPrimitives.AddButtonRows(lightCol, theme, new[]
            {
                ("Studio Soft", "StudioSoft"), ("Golden", "GoldenBalcony"), ("Neon Rim", "NeonRim"), ("Moonlit", "MoonlitCool")
            }, 4, DesktopUiTheme.AccentCyan, v.PhotoLightingButtons);
            v.PhotoKeySlider = DesktopUiTheme.CreateLabeledSlider("PhotoKeySlider", lightCol, theme, "Key Light", 0f, 3f, 1.05f, out v.PhotoKeyValueText, DesktopUiTheme.AccentAmber);
            v.PhotoRimSlider = DesktopUiTheme.CreateLabeledSlider("PhotoRimSlider", lightCol, theme, "Rim Light", 0f, 3f, 0.65f, out v.PhotoRimValueText, DesktopUiTheme.AccentCyan);
            v.PhotoAmbientSlider = DesktopUiTheme.CreateLabeledSlider("PhotoAmbSlider", lightCol, theme, "Ambient", 0f, 2f, 0.62f, out v.PhotoAmbientValueText, DesktopUiTheme.AccentRose);
            v.PhotoLightPanelRoot = lightCol.gameObject;

            RectTransform bokehCol = DesktopUiTheme.CreateColumn("PhotoBokehPanel", col, 4f);
            RectTransform bokehToggleRow = DesktopUiTheme.CreateRow("PhotoBokehToggleRow", bokehCol, 4f, 24f);
            v.PhotoBokehToggleButton = UiBuilderPrimitives.CreateFlexButton("PhotoBokehToggleBtn", bokehToggleRow, theme, "Bokeh: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 24f, out v.PhotoBokehToggleLabel);
            v.PhotoAutoFocusEyeButton = UiBuilderPrimitives.CreateFlexButton("PhotoEyeAfBtn", bokehToggleRow, theme, "Eye AF: Lock", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, 24f, out v.PhotoAutoFocusEyeLabel);
            v.PhotoResetBokehButton = DesktopUiTheme.CreateButton("PhotoResetBokehBtn", bokehToggleRow, theme, "Reset", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9f, 48f, 24f, false, out _);
            v.PhotoApertureSlider = DesktopUiTheme.CreateLabeledSlider("PhotoApertureSlider", bokehCol, theme, "Aperture (f/)", 1.8f, 8.0f, 2.4f, out v.PhotoApertureValueText, DesktopUiTheme.AccentCyan);
            v.PhotoFocusDistSlider = DesktopUiTheme.CreateLabeledSlider("PhotoFocusDistSlider", bokehCol, theme, "Focus Dist (m)", 0.5f, 8.0f, 1.85f, out v.PhotoFocusDistValueText, DesktopUiTheme.AccentEmerald);
            v.PhotoFocalLenSlider = DesktopUiTheme.CreateLabeledSlider("PhotoFocalLenSlider", bokehCol, theme, "Focal Len (mm)", 35f, 85f, 58f, out v.PhotoFocalLenValueText, DesktopUiTheme.AccentRose);
            bokehCol.gameObject.SetActive(false);
            v.PhotoBokehPanelRoot = bokehCol.gameObject;

            StudioCinemaTimelineBuilder.BuildPhotoHdrBurstPanel(col, topRow, theme, v);

            v.PhotoCaptionInput = DesktopUiTheme.CreateInputField("PhotoCaptionInput", col, theme, "Photo Diary caption...", 10f, false, 26f);
            RectTransform snapRow = DesktopUiTheme.CreateRow("PhotoSnapRow", col, 4f, 25f);
            v.PhotoCapture1080Button = UiBuilderPrimitives.CreateFlexButton("Snap1080Btn", snapRow, theme, "Snap 1080p", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, 24f);
            v.PhotoCapture4KButton = UiBuilderPrimitives.CreateFlexButton("Snap4KBtn", snapRow, theme, "Snap 4K", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.5f, 24f);
            v.PhotoClearLightButton = DesktopUiTheme.CreateButton("ClearLightBtn", snapRow, theme, "Reset Light", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.5f, 78f, 24f, false, out _);
            v.PhotoStatusText = DesktopUiTheme.CreateText("PhotoStatusText", col, theme, "Encrypted Photo Diary (DPAPI)", 9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);

            Image offerCard = DesktopUiTheme.CreatePanel(
                "PhotoMilestoneOfferCard", col, theme.RoundedPanelSprite, new Color(0.11f, 0.16f, 0.28f, 0.94f),
                theme.RoundedBorderSprite, DesktopUiTheme.AccentAmber, raycastTarget: true);
            offerCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;
            UiBuilderPrimitives.ConfigureHorizontalLayout(offerCard.gameObject, 4f, new RectOffset(6, 5, 3, 3), TextAnchor.MiddleLeft, false, false);
            v.PhotoMilestoneOfferText = UiBuilderPrimitives.CreateWrappedText(
                "PhotoMilestoneOfferText", offerCard.transform, theme,
                "Milestone reached! Frame a photo on Miyuki's desk?", 8.6f, DesktopUiTheme.AccentAmber, FontStyles.Bold, truncate: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(v.PhotoMilestoneOfferText.gameObject).flexibleWidth = 1f;
            v.PhotoMilestoneFrameLatestButton = DesktopUiTheme.CreateButton("MilestoneFrameBtn", offerCard.transform, theme, "Frame", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 8.8f, 48f, 22f, pill: true, out _);
            v.PhotoMilestoneDismissButton = DesktopUiTheme.CreateButton("MilestoneDismissBtn", offerCard.transform, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 8.8f, 22f, 22f, pill: true, out _);
            offerCard.gameObject.SetActive(false);
            v.PhotoMilestoneOfferRoot = offerCard.gameObject;

            ScrollRect diaryScroll = DesktopUiTheme.CreateScrollView("DiaryScroll", col, theme, DesktopUiTheme.InputBg, out v.DiaryListContent);
            LayoutElement dl = UiBuilderPrimitives.GetOrAddLayoutElement(diaryScroll.gameObject);
            dl.flexibleHeight = 1f;
            dl.minHeight = 82f;

            StudioScrapbookBuilder.BuildScrapbookSubBody(tabCol, theme, v.ScrapbookView);
            v.TabPhotoBody = tabCol.gameObject;
        }
    }
}

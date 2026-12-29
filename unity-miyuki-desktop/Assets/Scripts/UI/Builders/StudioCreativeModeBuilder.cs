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
        public Image TabMvBg;
        public Button TabWebcamButton;
        public Image TabWebcamBg;
        public Button TabPhotoButton;
        public Image TabPhotoBg;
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

            // Top-bar Creative pill cleanly right of Watch • Study pill (244 + 106 + 6 = 356)
            Transform pillParent = view.StudioTopLeftQuickPillsRect != null ? (Transform)view.StudioTopLeftQuickPillsRect : contentRoot;
            Image pill = DesktopUiTheme.CreateFrostedPanel(
                "StudioCreativePill", pillParent, theme,
                new Color(0.08f, 0.14f, 0.25f, 0.78f), DesktopUiTheme.AccentRose,
                cornerRadius: 15f, blurRadius: 4f, raycastTarget: true, blockAvatarDrag: false);
            RectTransform pillRt = pill.rectTransform;
            pillRt.anchorMin = new Vector2(0f, 1f);
            pillRt.anchorMax = new Vector2(0f, 1f);
            pillRt.pivot = new Vector2(0f, 1f);
            pillRt.anchoredPosition = new Vector2(356f, view.StudioTopLeftQuickPillsRect != null ? 0f : -134f);
            pillRt.sizeDelta = new Vector2(96f, 30f);
            cv.PillGroup = pill.gameObject.AddComponent<CanvasGroup>();
            var pillBtn = pill.gameObject.AddComponent<Button>();
            pillBtn.targetGraphic = pill;
            pillBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            cv.PillLabel = DesktopUiTheme.CreateText(
                "CreativePillLabel", pillRt, theme, "Creative", 10.5f,
                DesktopUiTheme.AccentRose, TextAlignmentOptions.Center, FontStyles.Bold);
            DesktopUiTheme.StretchFill(cv.PillLabel.rectTransform, 6f, 2f);
            cv.PillRect = pillRt;
            cv.PillButton = pillBtn;

            RectTransform badgeParent = view.StudioTopCenterBadgeStackRect != null ? view.StudioTopCenterBadgeStackRect : contentRoot;
            BuildWebcamLiveBadge(badgeParent, theme, cv);
            BuildPracticeCountInBanner(contentRoot, theme, cv);
            BuildPhotoFloatingToolbar(contentRoot, theme, cv);
            cv.CoachView ??= new ChoreographyCoachUiView();
            StudioChoreographyCoachBuilder.BuildShowdownHudOverlay(contentRoot, theme, cv.CoachView);
        }

        private static void BuildWebcamLiveBadge(RectTransform parent, DesktopUiThemeResources theme, CreativeStudioModalView cv)
        {
            Image badge = DesktopUiTheme.CreateFrostedPanel(
                "WebcamLiveBadge", parent, theme,
                new Color(0.10f, 0.22f, 0.26f, 0.88f), DesktopUiTheme.AccentEmerald,
                cornerRadius: 15f, blurRadius: 4f, raycastTarget: true, blockAvatarDrag: false);
            RectTransform rt = badge.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -18f);
            rt.sizeDelta = new Vector2(228f, 28f);

            var hlg = badge.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(10, 6, 3, 3);
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            cv.WebcamLiveLabel = DesktopUiTheme.CreateText(
                "WebcamLiveLabel", rt, theme, "LIVE • Webcam Mirror", 10f,
                DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            cv.WebcamLiveLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            cv.WebcamLiveStopButton = DesktopUiTheme.CreateButton(
                "WebcamLiveStopBtn", rt, theme, "Stop", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentDanger, 9.5f, 44f, 20f, pill: true, out _);

            badge.gameObject.SetActive(false);
            cv.WebcamLiveBadgeRoot = badge.gameObject;
        }

        private static void BuildPracticeCountInBanner(RectTransform parent, DesktopUiThemeResources theme, CreativeStudioModalView cv)
        {
            Image banner = DesktopUiTheme.CreateFrostedPanel(
                "PracticeCountInBanner", parent, theme,
                new Color(0.08f, 0.12f, 0.24f, 0.90f), DesktopUiTheme.AccentAmber,
                cornerRadius: 18f, blurRadius: 5f, raycastTarget: false, blockAvatarDrag: false);
            RectTransform rt = banner.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 108f);
            rt.sizeDelta = new Vector2(180f, 44f);

            cv.CountInLabel = DesktopUiTheme.CreateText(
                "CountInLabel", rt, theme, "4", 22f, DesktopUiTheme.AccentAmber,
                TextAlignmentOptions.Center, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            DesktopUiTheme.StretchFill(cv.CountInLabel.rectTransform, 8f, 2f);

            banner.gameObject.SetActive(false);
            cv.CountInBannerRoot = banner.gameObject;
        }

        private static void BuildPhotoFloatingToolbar(RectTransform parent, DesktopUiThemeResources theme, CreativeStudioModalView cv)
        {
            Image bar = DesktopUiTheme.CreateFrostedPanel(
                "PhotoModeToolbar", parent, theme,
                DesktopUiTheme.FrostedGlassBg, DesktopUiTheme.BorderCyan,
                cornerRadius: 16f, blurRadius: 5f, raycastTarget: true, blockAvatarDrag: true);
            RectTransform rt = bar.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 76f);
            rt.sizeDelta = new Vector2(286f, 34f);

            var hlg = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(8, 8, 4, 4);
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            cv.PhotoToolbarFreezeButton = DesktopUiTheme.CreateButton(
                "TbFreezeBtn", rt, theme, "Freeze: On", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, 10f, 92f, 24f, pill: true, out cv.PhotoToolbarFreezeLabel);
            cv.PhotoToolbarCaptureButton = DesktopUiTheme.CreateButton(
                "TbCaptureBtn", rt, theme, "Snap 4K", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald, 10f, 84f, 24f, pill: true, out _);
            cv.PhotoToolbarCloseButton = DesktopUiTheme.CreateButton(
                "TbUnfreezeBtn", rt, theme, "Resume", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary, 10f, 74f, 24f, pill: true, out _);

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

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "Title", header, theme, "Creative Studio", 13f, DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.CloseButton = DesktopUiTheme.CreateButton(
                "CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted,
                11f, 24f, 22f, pill: true, out _);

            RectTransform tabsRow = DesktopUiTheme.CreateRow("TabsRow", rt, 4f, 26f);
            v.TabMvButton = CreateTabBtn("TabMvBtn", tabsRow, theme, "MV Director", true, out v.TabMvBg, 1.0f);
            v.TabWebcamButton = CreateTabBtn("TabWebcamBtn", tabsRow, theme, "Webcam", false, out v.TabWebcamBg, 0.82f);
            v.TabPhotoButton = CreateTabBtn("TabPhotoBtn", tabsRow, theme, "4K Photo", false, out v.TabPhotoBg, 0.85f);
            Release30DUiView r30d = StudioRelease30DBuilder.EnsureView(view);
            r30d.TabBroadcastButton = CreateTabBtn("TabBroadcastBtn", tabsRow, theme, "Broadcast & Packs", false, out r30d.TabBroadcastBg, 1.38f);

            BuildMvTab(rt, theme, v);
            BuildWebcamTab(rt, theme, v);
            BuildPhotoTab(rt, theme, v);
            StudioRelease30DBuilder.BuildBroadcastAndPacksTab(rt, theme, view);

            v.TabMvBody.SetActive(true);
            v.TabWebcamBody.SetActive(false);
            v.TabPhotoBody.SetActive(false);
            if (r30d.TabBroadcastBody != null) r30d.TabBroadcastBody.SetActive(false);
        }

        private static Button CreateTabBtn(string name, Transform parent, DesktopUiThemeResources theme, string label, bool active, out Image bg, float flexWeight = 1f)
        {
            Button btn = DesktopUiTheme.CreateButton(
                name, parent, theme, label,
                active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                active ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary,
                9.2f, null, 25f, pill: true, out _);
            btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = flexWeight;
            bg = btn.GetComponent<Image>();
            return btn;
        }

        private static void BuildMvTab(Transform parent, DesktopUiThemeResources theme, CreativeStudioModalView v)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabMvBody", parent, 5f);
            col.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            StudioCinemaTimelineBuilder.BuildMvModeSwitcherAndTimelinePanel(col, theme, v, out RectTransform presetsCol);

            DesktopUiTheme.CreateText("MvPresetHdr", presetsCol, theme, "Director Preset", 10f,
                DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(presetsCol, theme, new[]
            {
                ("Idol Showcase", "IdolShowcase"),
                ("Balcony Ballad", "BalconyBallad"),
                ("High Energy", "HighEnergyCut"),
                ("K-Pop Choreo", "KpopChoreo"),
                ("One-Take Glide", "StudioChoom")
            }, 3, DesktopUiTheme.TextPrimary, v.MvPresetButtons);

            RectTransform optsRow = DesktopUiTheme.CreateRow("MvOptsRow", presetsCol, 4f, 24f);
            v.MvIntervalToggleButton = DesktopUiTheme.CreateButton("MvIntervalBtn", optsRow, theme, "Cuts: 4 Beats", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, null, 23f, false, out v.MvIntervalToggleLabel);
            v.MvIntervalToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.MvDofToggleButton = DesktopUiTheme.CreateButton("MvDofBtn", optsRow, theme, "Bokeh: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 9.5f, null, 23f, false, out v.MvDofToggleLabel);
            v.MvDofToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.MvSparkleToggleButton = DesktopUiTheme.CreateButton("MvSparkleBtn", optsRow, theme, "Sparkles: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 9.5f, null, 23f, false, out v.MvSparkleToggleLabel);
            v.MvSparkleToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            v.MvDirectorToggleButton = DesktopUiTheme.CreateButton(
                "MvDirectorToggleBtn", col, theme, "Start AI MV Director",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10.5f, null, 26f, pill: true, out v.MvDirectorToggleLabel);

            StudioCinemaTimelineBuilder.BuildMvExportOptionsRow(col, theme, v);

            RectTransform exportRow = DesktopUiTheme.CreateRow("MvExportRow", col, 6f, 26f);
            v.MvExportMp4Button = DesktopUiTheme.CreateButton("MvExportMp4Btn", exportRow, theme, "Export MP4", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, null, 25f, pill: true, out _);
            v.MvExportMp4Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.MvCancelExportButton = DesktopUiTheme.CreateButton("MvCancelExportBtn", exportRow, theme, "Cancel", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 10f, 68f, 25f, pill: true, out _);

            Image statusCard = DesktopUiTheme.CreatePanel("MvStatusCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            statusCard.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            v.MvStatusText = DesktopUiTheme.CreateText(
                "MvStatusText", statusCard.transform, theme,
                "Beat-synced camera cuts & Timeline 2.0 splines. 4K60 10-bit HDR10 AV1/HEVC/H.264 PyAV export.",
                9.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            DesktopUiTheme.StretchFill(v.MvStatusText.rectTransform, 8f, 5f);

            v.TabMvBody = col.gameObject;
        }

        private static void BuildWebcamTab(Transform parent, DesktopUiThemeResources theme, CreativeStudioModalView v)
        {
            RectTransform tabCol = DesktopUiTheme.CreateColumn("TabWebcamBody", parent, 4f);
            tabCol.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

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
            v.WebcamMirrorToggleButton = DesktopUiTheme.CreateButton("WebcamToggleBtn", mirRow, theme, "Start Webcam Mirror", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, null, 25f, pill: true, out v.WebcamMirrorToggleLabel);
            v.WebcamMirrorToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.WebcamFlipToggleButton = DesktopUiTheme.CreateButton("MirrorFlipBtn", mirRow, theme, "Flip: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 82f, 25f, pill: true, out v.WebcamFlipToggleLabel);

            DesktopUiTheme.CreateText("PracticeHdr", col, theme, "Dance-With-Me Practice Mode", 10.5f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            v.PracticeStartButton = DesktopUiTheme.CreateButton("PracticeStartBtn", col, theme, "Start 4-Beat Count-In Practice", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, null, 26f, pill: true, out v.PracticeStartLabel);
            UiBuilderPrimitives.CreateStepperRow(col, theme, "Tempo (0.5x-1.25x)", out v.PracticeTempoMinusButton, out v.PracticeTempoValueText, out v.PracticeTempoPlusButton);
            v.PracticeTempoValueText.text = "1.00x";

            RectTransform abRow = DesktopUiTheme.CreateRow("AbLoopRow", col, 4f, 24f);
            v.PracticeSetAButton = DesktopUiTheme.CreateButton("SetABtn", abRow, theme, "Set A", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, null, 23f, false, out _);
            v.PracticeSetAButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.PracticeSetBButton = DesktopUiTheme.CreateButton("SetBBtn", abRow, theme, "Set B", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, null, 23f, false, out _);
            v.PracticeSetBButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.PracticeClearAbButton = DesktopUiTheme.CreateButton("ClearAbBtn", abRow, theme, "Clear A-B", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.5f, null, 23f, false, out _);
            v.PracticeClearAbButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            v.PracticeAbStatusText = DesktopUiTheme.CreateText("AbStatus", col, theme, "A-B Loop: Off", 9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);

            RectTransform recRow = DesktopUiTheme.CreateRow("RecordAndDuetRow", col, 4f, 26f);
            v.RecordVrmaButton = DesktopUiTheme.CreateButton("RecordVrmaBtn", recRow, theme, "Record -> .vrma Take", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.5f, null, 25f, pill: true, out v.RecordVrmaLabel);
            v.RecordVrmaButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.25f;
            v.StageDuetManifestButton = DesktopUiTheme.CreateButton("StageDuetBtn", recRow, theme, "Stage Duet", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.5f, null, 25f, pill: true, out _);
            v.StageDuetManifestButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.85f;

            v.WebcamU5TelemetryText = DesktopUiTheme.CreateText("WebcamU5Telemetry", col, theme, "U5 Mocap 2.0 • 47 Bones (30 Fingers) • 52 ARKit • Slot-3 Idle", 8.8f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft);

            Image statusCard = DesktopUiTheme.CreatePanel("WebcamStatusCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            statusCard.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            v.WebcamStatusText = DesktopUiTheme.CreateText("WebcamStatusText", statusCard.transform, theme, "Ready. Toggle Webcam Mirror or start Dance-With-Me Practice.", 9.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            DesktopUiTheme.StretchFill(v.WebcamStatusText.rectTransform, 8f, 6f);

            StudioChoreographyCoachBuilder.BuildCoachSubBody(tabCol, theme, v.CoachView);
            v.TabWebcamBody = tabCol.gameObject;
        }

        private static void BuildPhotoTab(Transform parent, DesktopUiThemeResources theme, CreativeStudioModalView v)
        {
            RectTransform tabCol = DesktopUiTheme.CreateColumn("TabPhotoBody", parent, 4f);
            tabCol.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            v.ScrapbookView = StudioScrapbookBuilder.BuildModeSwitcher(tabCol, theme, out RectTransform col);

            RectTransform topRow = DesktopUiTheme.CreateRow("PhotoTopRow", col, 4f, 25f);
            v.PhotoFreezeToggleButton = DesktopUiTheme.CreateButton("PhotoFreezeBtn", topRow, theme, "Freeze Pose: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, null, 25f, pill: true, out v.PhotoFreezeToggleLabel);
            v.PhotoFreezeToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.PhotoSubLightButton = DesktopUiTheme.CreateButton("PhotoSubLightBtn", topRow, theme, "Light", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 9.2f, 46f, 25f, pill: true, out _);
            v.PhotoSubBokehButton = DesktopUiTheme.CreateButton("PhotoSubBokehBtn", topRow, theme, "Bokeh", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, 50f, 25f, pill: true, out _);

            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Neutral", "neutral"), ("Happy", "happy"), ("Surprised", "surprised"), ("Relaxed", "relaxed")
            }, 4, DesktopUiTheme.TextPrimary, v.PhotoExprButtons);

            // Switchable Light / Bokeh DoF panels share the exact same vertical slot (zero Overlay 412x444 overflow)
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
            v.PhotoBokehToggleButton = DesktopUiTheme.CreateButton("PhotoBokehToggleBtn", bokehToggleRow, theme, "Bokeh: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, null, 24f, pill: true, out v.PhotoBokehToggleLabel);
            v.PhotoBokehToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.PhotoAutoFocusEyeButton = DesktopUiTheme.CreateButton("PhotoEyeAfBtn", bokehToggleRow, theme, "Eye AF: Lock", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, null, 24f, pill: true, out v.PhotoAutoFocusEyeLabel);
            v.PhotoAutoFocusEyeButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.PhotoResetBokehButton = DesktopUiTheme.CreateButton("PhotoResetBokehBtn", bokehToggleRow, theme, "Reset", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9f, 48f, 24f, false, out _);
            v.PhotoApertureSlider = DesktopUiTheme.CreateLabeledSlider("PhotoApertureSlider", bokehCol, theme, "Aperture (f/)", 1.8f, 8.0f, 2.4f, out v.PhotoApertureValueText, DesktopUiTheme.AccentCyan);
            v.PhotoFocusDistSlider = DesktopUiTheme.CreateLabeledSlider("PhotoFocusDistSlider", bokehCol, theme, "Focus Dist (m)", 0.5f, 8.0f, 1.85f, out v.PhotoFocusDistValueText, DesktopUiTheme.AccentEmerald);
            v.PhotoFocalLenSlider = DesktopUiTheme.CreateLabeledSlider("PhotoFocalLenSlider", bokehCol, theme, "Focal Len (mm)", 35f, 85f, 58f, out v.PhotoFocalLenValueText, DesktopUiTheme.AccentRose);
            bokehCol.gameObject.SetActive(false);
            v.PhotoBokehPanelRoot = bokehCol.gameObject;

            StudioCinemaTimelineBuilder.BuildPhotoHdrBurstPanel(col, topRow, theme, v);

            v.PhotoCaptionInput = DesktopUiTheme.CreateInputField("PhotoCaptionInput", col, theme, "Photo Diary caption...", 10f, false, 26f);
            RectTransform snapRow = DesktopUiTheme.CreateRow("PhotoSnapRow", col, 4f, 25f);
            v.PhotoCapture1080Button = DesktopUiTheme.CreateButton("Snap1080Btn", snapRow, theme, "Snap 1080p", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, null, 24f, pill: true, out _);
            v.PhotoCapture1080Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.PhotoCapture4KButton = DesktopUiTheme.CreateButton("Snap4KBtn", snapRow, theme, "Snap 4K", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.5f, null, 24f, pill: true, out _);
            v.PhotoCapture4KButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.PhotoClearLightButton = DesktopUiTheme.CreateButton("ClearLightBtn", snapRow, theme, "Reset Light", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.5f, 78f, 24f, false, out _);

            v.PhotoStatusText = DesktopUiTheme.CreateText("PhotoStatusText", col, theme, "Encrypted Photo Diary (DPAPI)", 9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);

            Image offerCard = DesktopUiTheme.CreatePanel(
                "PhotoMilestoneOfferCard", col, theme.RoundedPanelSprite, new Color(0.11f, 0.16f, 0.28f, 0.94f),
                theme.RoundedBorderSprite, DesktopUiTheme.AccentAmber, raycastTarget: true);
            offerCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;
            var offerHlg = offerCard.gameObject.AddComponent<HorizontalLayoutGroup>();
            offerHlg.padding = new RectOffset(6, 5, 3, 3);
            offerHlg.spacing = 4f;
            offerHlg.childAlignment = TextAnchor.MiddleLeft;
            offerHlg.childForceExpandWidth = false;
            offerHlg.childForceExpandHeight = false;
            offerHlg.childControlWidth = true;
            offerHlg.childControlHeight = true;
            v.PhotoMilestoneOfferText = DesktopUiTheme.CreateText(
                "PhotoMilestoneOfferText", offerCard.transform, theme,
                "Milestone reached! Frame a photo on Miyuki's desk?",
                8.6f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: true);
            v.PhotoMilestoneOfferText.overflowMode = TextOverflowModes.Truncate;
            v.PhotoMilestoneOfferText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.PhotoMilestoneFrameLatestButton = DesktopUiTheme.CreateButton(
                "MilestoneFrameBtn", offerCard.transform, theme, "Frame", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald, 8.8f, 48f, 22f, pill: true, out _);
            v.PhotoMilestoneDismissButton = DesktopUiTheme.CreateButton(
                "MilestoneDismissBtn", offerCard.transform, theme, "x", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextMuted, 8.8f, 22f, 22f, pill: true, out _);
            offerCard.gameObject.SetActive(false);
            v.PhotoMilestoneOfferRoot = offerCard.gameObject;

            ScrollRect diaryScroll = DesktopUiTheme.CreateScrollView("DiaryScroll", col, theme, DesktopUiTheme.InputBg, out v.DiaryListContent);
            LayoutElement dl = diaryScroll.gameObject.AddComponent<LayoutElement>();
            dl.flexibleHeight = 1f;
            dl.minHeight = 82f;

            StudioScrapbookBuilder.BuildScrapbookSubBody(tabCol, theme, v.ScrapbookView);
            v.TabPhotoBody = tabCol.gameObject;
        }
    }
}

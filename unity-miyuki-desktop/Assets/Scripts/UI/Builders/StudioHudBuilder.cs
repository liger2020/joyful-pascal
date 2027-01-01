using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Builds the 16:9 (1280x720) Frosted-Glass Cozy Studio HUD:
    /// Pomodoro Ring, Date/Clock Pill, ASMR Toast, Floating Story Indicator,
    /// Mini Music Bar, Pill Dock, Dance Bar, Story Cinema Lower-Third Bar, and Zen Restore Pill.
    /// </summary>
    internal static class StudioHudBuilder
    {
        /// <summary>
        /// Builds the complete Studio HUD root and its corner cards, docks, bars, and Studio modals.
        /// </summary>
        internal static void BuildStudioHud(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (root == null || theme == null || view == null) return;

            RectTransform hudRoot = DesktopUiTheme.CreateRect("StudioHudRoot", root);
            DesktopUiTheme.StretchFill(hudRoot);
            view.StudioHudRoot = hudRoot.gameObject;

            RectTransform contentRoot = DesktopUiTheme.CreateRect("StudioContentRoot", hudRoot);
            DesktopUiTheme.StretchFill(contentRoot);
            view.StudioContentRoot = contentRoot.gameObject;

            StudioHudLayoutHelper.BuildHudLayoutStacks(contentRoot, view, out RectTransform pomoSlot, out RectTransform quickPillsRow, out RectTransform topCenterBadgeStack);

            BuildPomodoroRingCard(pomoSlot, theme, view);
            StudioWorkspaceModeBuilder.BuildModeSwitcherBar(contentRoot, theme, view);
            InteractiveRoomAndPropsBuilder.BuildCompanionBars(contentRoot, theme, view);
            BuildClockPill(contentRoot, theme, view);
            view.BondHudView = CompanionBondHudBuilder.Build(topCenterBadgeStack, theme, view);
            BuildAsmrToast(topCenterBadgeStack, theme, view);
            BuildFloatingStoryIndicator(quickPillsRow, theme, view);
            BuildSquadPill(quickPillsRow, theme, view);
            StudioWatchAlongRagBuilder.BuildWatchRagPillAndLiveBadge(contentRoot, theme, view);
            StudioCreativeModeBuilder.BuildCreativePillAndOverlays(contentRoot, theme, view);
            CozyActivitiesBuilder.Build(contentRoot, theme, view);
            BuildMiniMusicBar(contentRoot, theme, view);
            BuildPillDock(contentRoot, theme, view);
            BuildDanceBar(contentRoot, theme, view);
            StudioEnvironmentModalsBuilder.BuildScheduleModal(contentRoot, theme, view);
            StudioEnvironmentModalsBuilder.BuildEnvironmentModal(contentRoot, theme, view);
            StudioEnvironmentModalsBuilder.BuildPlaylistModal(contentRoot, theme, view);
            BuildStoryChoiceBar(contentRoot, theme, view);
            BuildZenRestorePill(hudRoot, theme, view);

            view.StudioPomoSettingsPanel.SetActive(false);
            view.AsmrHeadphonesToastRoot.SetActive(false);
            view.ScheduleModalRoot.SetActive(false);
            view.EnvironmentModalRoot.SetActive(false);
            view.PlaylistModalRoot.SetActive(false);
            view.StoryBarRoot.SetActive(false);
            view.StudioDanceBarRoot.SetActive(false);
            view.ZenRestoreButton.gameObject.SetActive(false);
            view.RefreshStudioTopLeftLayout();
            view.SyncStudioBottomOverlaysLayout();
            view.StudioHudRoot.SetActive(false);
        }

        private static void BuildPomodoroRingCard(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image card = StudioHudLayoutHelper.CreateAnchoredFrostedPanel(
                "StudioPomodoroCard", parent, theme, new Vector2(0f, 1f),
                new Vector2(18f, -18f), new Vector2(376f, 108f),
                cornerRadius: 18f, blurRadius: 6f, addCanvasGroup: true);

            RectTransform rt = card.rectTransform;
            view.StudioPomodoroGroup = card.GetComponent<CanvasGroup>();
            UiBuilderPrimitives.ConfigureVerticalLayout(card.gameObject, 8f, new RectOffset(12, 12, 10, 10));

            var fitter = card.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            RectTransform topRow = DesktopUiTheme.CreateRow("TopRow", rt, spacing: 10f, preferredHeight: 78f);
            StudioHudLayoutHelper.BuildPomodoroRingVisual(topRow, theme, view);

            RectTransform infoCol = DesktopUiTheme.CreateColumn("InfoCol", topRow, spacing: 6f);
            infoCol.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            RectTransform phaseRow = DesktopUiTheme.CreateRow("PhaseRow", infoCol, spacing: 6f, preferredHeight: 22f);
            view.StudioPomoPhaseText = DesktopUiTheme.CreateText(
                "PhaseText", phaseRow, theme, "Idle  •  Focus", 13f, DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            view.StudioPomoPhaseText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            Image cycleBadge = DesktopUiTheme.CreatePanel("CycleBadge", phaseRow, theme.PillSprite, DesktopUiTheme.AccentRoseSoft, raycastTarget: false);
            var cycleLe = cycleBadge.gameObject.AddComponent<LayoutElement>();
            cycleLe.preferredWidth = 42f;
            cycleLe.preferredHeight = 20f;
            view.StudioPomoCycleBadgeText = DesktopUiTheme.CreateText(
                "CycleText", cycleBadge.transform, theme, "1/4", 10f, DesktopUiTheme.AccentRose,
                TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
            DesktopUiTheme.StretchFill(view.StudioPomoCycleBadgeText.rectTransform, 4f, 0f);

            RectTransform btnRow = DesktopUiTheme.CreateRow("ControlsRow", infoCol, spacing: 4f, preferredHeight: 28f);
            view.StudioPomoPlayPauseButton = UiBuilderPrimitives.CreateIconButton(
                "PlayPauseBtn", btnRow, theme, "Play", "Play", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan,
                10.5f, 64f, 26f, true, out view.StudioPomoPlayPauseLabel, out view.StudioPomoPlayPauseIcon, 11f, false, 4f, 5f);
            view.StudioPomoResetButton = UiBuilderPrimitives.CreateIconButton(
                "ResetBtn", btnRow, theme, "Reset", "Reset", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary,
                10.5f, 64f, 26f, true, out _, out _, 11f, false, 4f, 5f);
            view.StudioPomoHomeButton = UiBuilderPrimitives.CreateIconButton(
                "HomeBtn", btnRow, theme, "Home", "Home", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary,
                10.5f, 62f, 26f, true, out _, out _, 11f, false, 4f, 5f);
            view.StudioPomoSettingsToggleButton = UiBuilderPrimitives.CreateIconButton(
                "SetBtn", btnRow, theme, "Timer", "Timer", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose,
                10.5f, 60f, 26f, true, out _, out _, 11f, false, 4f, 5f);

            Image settingsPanel = UiBuilderPrimitives.CreateFeatureCard(
                "InlineTimerSettings", rt, theme, DesktopUiTheme.BorderSubtle,
                spacing: 4f, padH: 8, padV: 6, bgColor: new Color(0.05f, 0.08f, 0.14f, 0.72f), raycastTarget: true);
            UiBuilderPrimitives.CreateInlineStepper(settingsPanel.transform, theme, "Work (min)", out view.StudioPomoWorkMinusButton, out view.StudioPomoWorkValueText, out view.StudioPomoWorkPlusButton);
            UiBuilderPrimitives.CreateInlineStepper(settingsPanel.transform, theme, "Break (min)", out view.StudioPomoBreakMinusButton, out view.StudioPomoBreakValueText, out view.StudioPomoBreakPlusButton);
            UiBuilderPrimitives.CreateInlineStepper(settingsPanel.transform, theme, "Loop (cycles)", out view.StudioPomoLoopMinusButton, out view.StudioPomoLoopValueText, out view.StudioPomoLoopPlusButton);

            view.StudioPomoSettingsPanel = settingsPanel.gameObject;
            view.StudioPomodoroCard = card.gameObject;
            view.StudioPomodoroRect = rt;
        }

        private static void BuildClockPill(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image pill = StudioHudLayoutHelper.CreateAnchoredFrostedPanel(
                "StudioClockPill", parent, theme, new Vector2(1f, 1f),
                new Vector2(-18f, -18f), new Vector2(154f, 60f),
                cornerRadius: 20f, blurRadius: 6f, addCanvasGroup: true);

            RectTransform rt = pill.rectTransform;
            view.StudioClockGroup = pill.GetComponent<CanvasGroup>();
            UiBuilderPrimitives.ConfigureVerticalLayout(pill.gameObject, 1f, new RectOffset(14, 14, 7, 7), childAlignment: TextAnchor.MiddleCenter);

            view.StudioClockTimeText = DesktopUiTheme.CreateText(
                "ClockTime", rt, theme, "12:00", 22f, DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true,
                materialPreset: theme.SdfShadowPresetMaterial);
            view.StudioClockTimeText.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;

            view.StudioClockDateText = DesktopUiTheme.CreateText(
                "ClockDate", rt, theme, "Sun, Nov 29", 11f, new Color(0.84f, 0.92f, 1.0f, 0.95f),
                TextAlignmentOptions.Center, FontStyles.Normal);
            view.StudioClockDateText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            view.StudioClockPill = pill.gameObject;
            view.StudioClockRect = rt;
        }

        private static void BuildAsmrToast(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image toast = StudioHudLayoutHelper.CreateAnchoredFrostedPanel(
                "AsmrHeadphonesToast", parent, theme, new Vector2(0.5f, 1f),
                new Vector2(0f, -12f), new Vector2(344f, 30f),
                cornerRadius: 18f, blurRadius: 6f, frostTint: DesktopUiTheme.FrostedToastBg,
                borderColor: DesktopUiTheme.AccentRose, raycastTarget: false, blockAvatarDrag: false, attachSpring: true);

            RectTransform rt = toast.rectTransform;
            view.AsmrHeadphonesToastText = DesktopUiTheme.CreateText(
                "ToastText", rt, theme, "Headphones Recommended  •  Spatial ASMR Audio", 11f,
                new Color(1.0f, 0.88f, 0.94f, 1.0f), TextAlignmentOptions.Center, FontStyles.Bold);
            DesktopUiTheme.StretchFill(view.AsmrHeadphonesToastText.rectTransform, 12f, 2f);

            view.AsmrHeadphonesToastRoot = toast.gameObject;
            view.AsmrHeadphonesToastRect = rt;
        }

        private static void BuildFloatingStoryIndicator(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            view.FloatingStoryIndicatorButton = StudioHudLayoutHelper.CreateTopLeftQuickPill(
                "FloatingStoryIndicator", "IndicatorLabel", parent, theme, "Story  •  Talk",
                new Color(0.08f, 0.14f, 0.25f, 0.72f), DesktopUiTheme.AccentCyan, 18f, 118f,
                out view.FloatingStoryIndicatorRoot, out view.FloatingStoryIndicatorRect,
                out view.FloatingStoryIndicatorGroup, out view.FloatingStoryIndicatorText);
        }

        private static void BuildSquadPill(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            view.StudioSquadPillButton = StudioHudLayoutHelper.CreateTopLeftQuickPill(
                "StudioSquadPill", "SquadPillLabel", parent, theme, "Squad",
                new Color(0.11f, 0.12f, 0.24f, 0.76f), DesktopUiTheme.AccentRose, 142f, 96f,
                out view.StudioSquadPillRoot, out view.StudioSquadPillRect,
                out view.StudioSquadPillGroup, out view.StudioSquadPillLabel);
        }

        private static void BuildMiniMusicBar(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image bar = StudioHudLayoutHelper.CreateFrostedHorizontalBar(
                "StudioMiniMusicBar", parent, theme, Vector2.zero,
                new Vector2(18f, 18f), new Vector2(286f, 58f),
                18f, 6f, new RectOffset(8, 6, 8, 8), 2f,
                TextAnchor.MiddleLeft, childForceExpandWidth: false, childForceExpandHeight: false);

            RectTransform rt = bar.rectTransform;
            view.StudioMiniMusicGroup = bar.GetComponent<CanvasGroup>();

            RectTransform infoCol = DesktopUiTheme.CreateColumn("TrackInfo", rt, spacing: 1f);
            infoCol.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.MiniMusicTitleText = DesktopUiTheme.CreateText("TrackTitle", infoCol, theme, "Moonlit Study Rhodes", 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.ConfigureAutoSize(view.MiniMusicTitleText, 9.5f, 11f, truncate: true);
            view.MiniMusicTitleText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            view.MiniMusicSubText = DesktopUiTheme.CreateText("TrackSub", infoCol, theme, "Miyuki Lo-Fi  •  Paused", 10f, new Color(0.84f, 0.90f, 0.98f, 0.95f), TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            UiBuilderPrimitives.ConfigureAutoSize(view.MiniMusicSubText, 8.5f, 10f, truncate: true);
            view.MiniMusicSubText.gameObject.AddComponent<LayoutElement>().preferredHeight = 14f;

            view.MiniMusicPrevButton = UiBuilderPrimitives.CreateIconButton(
                "PrevBtn", rt, theme, string.Empty, "Prev", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary,
                11f, 22f, 28f, true, out _, out _, 12f, iconOnly: true, tooltip: "Previous Track", tooltipView: view);
            view.MiniMusicPlayPauseButton = UiBuilderPrimitives.CreateIconButton(
                "PlayBtn", rt, theme, "Play", "Play", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan,
                10f, 44f, 28f, true, out view.MiniMusicPlayPauseLabel, out view.MiniMusicPlayPauseIcon, 11f, false, 3f, 4f);
            view.MiniMusicNextButton = UiBuilderPrimitives.CreateIconButton(
                "NextBtn", rt, theme, string.Empty, "Next", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary,
                11f, 22f, 28f, true, out _, out _, 12f, iconOnly: true, tooltip: "Next Track", tooltipView: view);
            view.MiniMusicFavButton = UiBuilderPrimitives.CreateIconButton(
                "FavBtn", rt, theme, string.Empty, "Heart", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted,
                13f, 22f, 28f, true, out view.MiniMusicFavLabel, out view.MiniMusicFavIcon, 12f, iconOnly: true, tooltip: "Favorite", tooltipView: view);

            view.MiniMusicPlaylistButton = DesktopUiTheme.CreateButton("ListBtn", rt, theme, "List", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 32f, 28f, true, out _);
            DesktopUiTheme.AttachTooltip(view.MiniMusicPlaylistButton, "Playlist & Karaoke", view);

            view.StudioMiniMusicBar = bar.gameObject;
            view.StudioMiniMusicRect = rt;
        }

        private static void BuildPillDock(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image dock = StudioHudLayoutHelper.CreateFrostedHorizontalBar(
                "StudioPillDock", parent, theme, new Vector2(0.5f, 0f),
                new Vector2(0f, 18f), new Vector2(596f, 52f),
                24f, 6f, new RectOffset(6, 6, 8, 8), 3f);

            RectTransform rt = dock.rectTransform;
            view.StudioPillDockGroup = dock.GetComponent<CanvasGroup>();

            view.PillDockScheduleButton = UiBuilderPrimitives.CreateIconButton("DockScheduleBtn", rt, theme, "Schedule", "Calendar", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 68f, 34f, true, out _, out _, 11f, false, 3f, 5f, "Schedule & Tasks", view);
            view.PillDockEnvButton = UiBuilderPrimitives.CreateIconButton("DockEnvBtn", rt, theme, "Env", "Env", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 46f, 34f, true, out _, out _, 11f, false, 3f, 5f, "Room & Weather", view);
            view.PillDockWardrobeButton = UiBuilderPrimitives.CreateIconButton("DockWardrobeBtn", rt, theme, "Wardrobe", "Wardrobe", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 72f, 34f, true, out _, out _, 11f, false, 3f, 5f, "Wardrobe & Style", view);
            view.PillDockDanceButton = UiBuilderPrimitives.CreateIconButton("DockDanceBtn", rt, theme, "Dance", "Dance", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 56f, 34f, true, out _, out _, 11f, false, 3f, 5f, "Toggle Dance Mode", view);
            view.PillDockCameraButton = UiBuilderPrimitives.CreateIconButton("DockCamBtn", rt, theme, "Cam: Front", "Camera", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 78f, 34f, true, out view.PillDockCameraLabel, out _, 11f, false, 3f, 5f, "Cycle Camera Angle", view);
            view.PillDockStoryChatButton = UiBuilderPrimitives.CreateIconButton("DockStoryBtn", rt, theme, "Story/Chat", "ChatBubble", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 78f, 34f, true, out _, out _, 11f, false, 3f, 5f, "Chat & Story Mode", view);
            view.PillDockOverlayButton = UiBuilderPrimitives.CreateIconButton("DockOverlayBtn", rt, theme, "Overlay", "Overlay", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 58f, 34f, true, out _, out _, 11f, false, 3f, 5f, "Switch to Overlay", view);
            view.PillDockHideHudButton = UiBuilderPrimitives.CreateIconButton("DockHideHudBtn", rt, theme, "Hide HUD", "HideHud", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 64f, 34f, true, out _, out _, 11f, false, 3f, 5f, "Zen Mode (Hide HUD)", view);
            view.PillDockSettingsButton = UiBuilderPrimitives.CreateIconButton("DockSettingsBtn", rt, theme, string.Empty, "Gear", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 30f, 34f, true, out _, out _, 14f, iconOnly: true, tooltip: "Settings", tooltipView: view);

            view.StudioPillDock = dock.gameObject;
            view.StudioPillDockRect = rt;
        }

        private static void BuildDanceBar(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image bar = StudioHudLayoutHelper.CreateFrostedHorizontalBar(
                "StudioDanceMiniBar", parent, theme, new Vector2(0.5f, 0f),
                new Vector2(0f, 76f), new Vector2(648f, 38f),
                19f, 6f, new RectOffset(6, 6, 5, 5), 3f, addCanvasGroup: false);

            RectTransform rt = bar.rectTransform;
            view.DanceRoutineButtons.Clear();
            view.DanceRoutineButtons["Dance_Cozy_Pop_Groove"] = DesktopUiTheme.CreateButton("DanceCozyBtn", rt, theme, "Cozy Pop", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.8f, 60f, 26f, true, out _);
            view.DanceRoutineButtons["Dance_Crystal_Idol_Step"] = DesktopUiTheme.CreateButton("DanceCrystalBtn", rt, theme, "Crystal Idol", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.8f, 72f, 26f, true, out _);
            view.DanceRoutineButtons["Dance_Mellow_Sway"] = DesktopUiTheme.CreateButton("DanceMellowBtn", rt, theme, "Mellow Sway", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.8f, 74f, 26f, true, out _);

            view.DanceStudioOpenButton = DesktopUiTheme.CreateButton("DanceStudioOpenBtn", rt, theme, "Studio", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 9.8f, 52f, 26f, true, out _);
            (view.CreativeStudioView ??= new CreativeStudioModalView()).CoachView ??= new ChoreographyCoachUiView();
            view.CreativeStudioView.CoachView.DanceBarOpenCoachButton = DesktopUiTheme.CreateButton("DanceCoachOpenBtn", rt, theme, "Coach", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.8f, 50f, 26f, true, out _);
            view.DanceImportButton = DesktopUiTheme.CreateButton("DanceImportBtn", rt, theme, "+ .vrma/.vmd", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.8f, 78f, 26f, true, out _);
            view.DanceStageButton = DesktopUiTheme.CreateButton("DanceStageBtn", rt, theme, "Stage: Open", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.8f, 82f, 26f, true, out view.DanceStageLabel);
            view.DanceMvCamButton = DesktopUiTheme.CreateButton("DanceMvCamBtn", rt, theme, "MV Cam: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 9.8f, 76f, 26f, true, out view.DanceMvCamLabel);
            view.DanceExitButton = DesktopUiTheme.CreateButton("DanceExitBtn", rt, theme, "Exit", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.8f, 40f, 26f, true, out _);

            view.StudioDanceBarRoot = bar.gameObject;
            view.StudioDanceBarRect = rt;
        }

        private static void BuildStoryChoiceBar(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = DesktopUiTheme.CreateRect("HybridStoryBar", parent);
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 36f);
            rt.sizeDelta = new Vector2(860f, 108f);

            rt.gameObject.AddComponent<CanvasGroup>();
            UiBuilderPrimitives.ConfigureVerticalLayout(rt.gameObject, 4f, new RectOffset(8, 8, 2, 0), childAlignment: TextAnchor.LowerCenter);

            var fitter = rt.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            view.StoryEpisodeTitleText = DesktopUiTheme.CreateText(
                "EpisodeTitle", rt, theme, "MIYUKI STORY", 10.5f, DesktopUiTheme.AccentRose,
                TextAlignmentOptions.Center, FontStyles.Bold, materialPreset: theme.SdfCinemaSubtitleMaterial);
            view.StoryEpisodeTitleText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            view.StoryEnglishText = DesktopUiTheme.CreateText(
                "EnglishLine", rt, theme, string.Empty, 14.5f, DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.Center, FontStyles.Bold, wrap: true, materialPreset: theme.SdfCinemaSubtitleMaterial);
            view.StoryEnglishText.gameObject.AddComponent<LayoutElement>().minHeight = 20f;

            view.StoryJapaneseText = DesktopUiTheme.CreateText(
                "JapaneseLine", rt, theme, string.Empty, 13f, new Color(0.96f, 0.98f, 1.0f, 1.0f),
                TextAlignmentOptions.Center, FontStyles.Normal, wrap: true, materialPreset: theme.SdfCinemaSubtitleMaterial);
            view.StoryJapaneseText.gameObject.AddComponent<LayoutElement>().minHeight = 19f;

            RectTransform choicesRow = DesktopUiTheme.CreateRow("ChoicesRow", rt, 8f, 28f);
            view.StoryChoiceButtons.Clear();
            view.StoryChoiceLabels.Clear();
            for (int i = 0; i < 3; i++)
            {
                Button choiceBtn = UiBuilderPrimitives.CreateFlexButton(
                    $"StoryChoice_{i}", choicesRow, theme, $"Choice {i + 1}",
                    DesktopUiTheme.CinemaPillBg, DesktopUiTheme.AccentCyan, 11f, 28f, out TextMeshProUGUI choiceLbl);
                UiBuilderPrimitives.ConfigureAutoSize(choiceLbl, 9.5f, 11.5f, truncate: false);
                DesktopUiTheme.StretchFill(choiceLbl.rectTransform, 10f, 2f);
                view.StoryChoiceButtons.Add(choiceBtn);
                view.StoryChoiceLabels.Add(choiceLbl);
            }

            view.StoryCloseButton = DesktopUiTheme.CreateButton("CloseBtn", choicesRow, theme, "x", DesktopUiTheme.CinemaPillBg, DesktopUiTheme.TextMuted, 11f, 28f, 28f, true, out _);

            view.StoryBarRoot = rt.gameObject;
            view.StoryBarRect = rt;
        }

        private static void BuildZenRestorePill(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            view.ZenRestoreButton = DesktopUiTheme.CreateButton(
                "ZenRestoreBtn", parent, theme, "Show HUD",
                new Color(0.08f, 0.12f, 0.22f, 0.72f), DesktopUiTheme.AccentCyan,
                11f, 96f, 34f, true, out _);

            RectTransform rt = view.ZenRestoreButton.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-18f, 18f);
            rt.sizeDelta = new Vector2(96f, 34f);
        }
    }
}

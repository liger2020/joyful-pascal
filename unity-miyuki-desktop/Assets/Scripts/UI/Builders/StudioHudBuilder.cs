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
            Image card = DesktopUiTheme.CreateFrostedPanel(
                "StudioPomodoroCard",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 6f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = card.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(18f, -18f);
            rt.sizeDelta = new Vector2(376f, 108f);
            view.StudioPomodoroGroup = card.gameObject.AddComponent<CanvasGroup>();

            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 8f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            var fitter = card.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            RectTransform topRow = DesktopUiTheme.CreateRow("TopRow", rt, spacing: 10f, preferredHeight: 78f);

            RectTransform ringHolder = DesktopUiTheme.CreateRect("PomodoroRing", topRow);
            var ringLe = ringHolder.gameObject.AddComponent<LayoutElement>();
            ringLe.preferredWidth = 74f;
            ringLe.preferredHeight = 74f;
            ringLe.minWidth = 74f;
            ringLe.minHeight = 74f;

            var trackImg = ringHolder.gameObject.AddComponent<Image>();
            trackImg.sprite = theme.RingTrackSprite ?? theme.CircleSprite;
            trackImg.type = Image.Type.Simple;
            trackImg.color = new Color(1f, 1f, 1f, 0.16f);
            trackImg.raycastTarget = false;

            RectTransform arcRt = DesktopUiTheme.CreateRect("ProgressArc", ringHolder);
            DesktopUiTheme.StretchFill(arcRt);
            var arcImg = arcRt.gameObject.AddComponent<Image>();
            arcImg.sprite = theme.RingSprite ?? theme.CircleSprite;
            arcImg.type = Image.Type.Filled;
            arcImg.fillMethod = Image.FillMethod.Radial360;
            arcImg.fillOrigin = (int)Image.Origin360.Top;
            arcImg.fillClockwise = true;
            arcImg.fillAmount = 1f;
            arcImg.color = DesktopUiTheme.AccentRose;
            arcImg.raycastTarget = false;
            view.StudioPomoProgressArc = arcImg;

            RectTransform tipRt = DesktopUiTheme.CreateRect("RingTipGlow", ringHolder);
            tipRt.anchorMin = new Vector2(0.5f, 0.5f);
            tipRt.anchorMax = new Vector2(0.5f, 0.5f);
            tipRt.pivot = new Vector2(0.5f, 0.5f);
            tipRt.sizeDelta = new Vector2(11f, 11f);
            tipRt.anchoredPosition = new Vector2(0f, 32f);
            var tipImg = tipRt.gameObject.AddComponent<Image>();
            tipImg.sprite = theme.CircleSprite;
            tipImg.color = new Color(1f, 0.88f, 0.96f, 0.92f);
            tipImg.raycastTarget = false;
            view.StudioPomoTipGlowRect = tipRt;
            view.StudioPomoTipGlowImage = tipImg;

            view.StudioPomoTimeText = DesktopUiTheme.CreateText(
                "TimeText",
                ringHolder,
                theme,
                "25:00",
                15.5f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                FontStyles.Bold,
                tabularNumerals: true,
                materialPreset: theme.SdfShadowPresetMaterial);
            DesktopUiTheme.StretchFill(view.StudioPomoTimeText.rectTransform, 4f, 4f);

            RectTransform infoCol = DesktopUiTheme.CreateColumn("InfoCol", topRow, spacing: 6f);
            infoCol.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            RectTransform phaseRow = DesktopUiTheme.CreateRow("PhaseRow", infoCol, spacing: 6f, preferredHeight: 22f);
            view.StudioPomoPhaseText = DesktopUiTheme.CreateText(
                "PhaseText",
                phaseRow,
                theme,
                "Idle  •  Focus",
                13f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                materialPreset: theme.SdfShadowPresetMaterial);
            view.StudioPomoPhaseText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            Image cycleBadge = DesktopUiTheme.CreatePanel("CycleBadge", phaseRow, theme.PillSprite, DesktopUiTheme.AccentRoseSoft, raycastTarget: false);
            var cycleLe = cycleBadge.gameObject.AddComponent<LayoutElement>();
            cycleLe.preferredWidth = 42f;
            cycleLe.preferredHeight = 20f;
            view.StudioPomoCycleBadgeText = DesktopUiTheme.CreateText(
                "CycleText",
                cycleBadge.transform,
                theme,
                "1/4",
                10f,
                DesktopUiTheme.AccentRose,
                TextAlignmentOptions.Center,
                FontStyles.Bold,
                tabularNumerals: true);
            DesktopUiTheme.StretchFill(view.StudioPomoCycleBadgeText.rectTransform, 4f, 0f);

            RectTransform btnRow = DesktopUiTheme.CreateRow("ControlsRow", infoCol, spacing: 4f, preferredHeight: 28f);
            view.StudioPomoPlayPauseButton = DesktopUiTheme.CreateButton("PlayPauseBtn", btnRow, theme, "Play", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 64f, 26f, true, out view.StudioPomoPlayPauseLabel);
            view.StudioPomoPlayPauseIcon = UiVectorIconFactory.AttachIconToButton(view.StudioPomoPlayPauseButton, "Play", DesktopUiTheme.AccentCyan, 11f, false, 4f, 5f);
            view.StudioPomoResetButton = DesktopUiTheme.CreateButton("ResetBtn", btnRow, theme, "Reset", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10.5f, 64f, 26f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.StudioPomoResetButton, "Reset", DesktopUiTheme.TextPrimary, 11f, false, 4f, 5f);
            view.StudioPomoHomeButton = DesktopUiTheme.CreateButton("HomeBtn", btnRow, theme, "Home", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10.5f, 62f, 26f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.StudioPomoHomeButton, "Home", DesktopUiTheme.TextPrimary, 11f, false, 4f, 5f);
            view.StudioPomoSettingsToggleButton = DesktopUiTheme.CreateButton("SetBtn", btnRow, theme, "Timer", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10.5f, 60f, 26f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.StudioPomoSettingsToggleButton, "Timer", DesktopUiTheme.AccentRose, 11f, false, 4f, 5f);

            Image settingsPanel = DesktopUiTheme.CreatePanel(
                "InlineTimerSettings",
                rt,
                theme.RoundedPanelSprite,
                new Color(0.05f, 0.08f, 0.14f, 0.72f),
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderSubtle,
                raycastTarget: true);
            var setVlg = settingsPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            setVlg.padding = new RectOffset(8, 8, 6, 6);
            setVlg.spacing = 4f;
            setVlg.childForceExpandWidth = true;
            setVlg.childForceExpandHeight = false;
            setVlg.childControlWidth = true;
            setVlg.childControlHeight = true;

            UiBuilderPrimitives.CreateInlineStepper(settingsPanel.transform, theme, "Work (min)", out view.StudioPomoWorkMinusButton, out view.StudioPomoWorkValueText, out view.StudioPomoWorkPlusButton);
            UiBuilderPrimitives.CreateInlineStepper(settingsPanel.transform, theme, "Break (min)", out view.StudioPomoBreakMinusButton, out view.StudioPomoBreakValueText, out view.StudioPomoBreakPlusButton);
            UiBuilderPrimitives.CreateInlineStepper(settingsPanel.transform, theme, "Loop (cycles)", out view.StudioPomoLoopMinusButton, out view.StudioPomoLoopValueText, out view.StudioPomoLoopPlusButton);

            view.StudioPomoSettingsPanel = settingsPanel.gameObject;
            view.StudioPomodoroCard = card.gameObject;
            view.StudioPomodoroRect = rt;
        }

        private static void BuildClockPill(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image pill = DesktopUiTheme.CreateFrostedPanel(
                "StudioClockPill",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 20f,
                blurRadius: 6f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = pill.rectTransform;
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-18f, -18f);
            rt.sizeDelta = new Vector2(154f, 60f);
            view.StudioClockGroup = pill.gameObject.AddComponent<CanvasGroup>();

            var vlg = pill.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(14, 14, 7, 7);
            vlg.spacing = 1f;
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            view.StudioClockTimeText = DesktopUiTheme.CreateText(
                "ClockTime",
                rt,
                theme,
                "12:00",
                22f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                FontStyles.Bold,
                tabularNumerals: true,
                materialPreset: theme.SdfShadowPresetMaterial);
            view.StudioClockTimeText.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;

            view.StudioClockDateText = DesktopUiTheme.CreateText(
                "ClockDate",
                rt,
                theme,
                "Sun, Nov 29",
                11f,
                new Color(0.84f, 0.92f, 1.0f, 0.95f),
                TextAlignmentOptions.Center,
                FontStyles.Normal);
            view.StudioClockDateText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            view.StudioClockPill = pill.gameObject;
            view.StudioClockRect = rt;
        }

        private static void BuildAsmrToast(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image toast = DesktopUiTheme.CreateFrostedPanel(
                "AsmrHeadphonesToast",
                parent,
                theme,
                DesktopUiTheme.FrostedToastBg,
                DesktopUiTheme.AccentRose,
                cornerRadius: 18f,
                blurRadius: 6f,
                raycastTarget: false);

            RectTransform rt = toast.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -12f);
            rt.sizeDelta = new Vector2(344f, 30f);
            DesktopUiTheme.AttachSpringPanel(toast.gameObject);

            view.AsmrHeadphonesToastText = DesktopUiTheme.CreateText(
                "ToastText",
                rt,
                theme,
                "Headphones Recommended  •  Spatial ASMR Audio",
                11f,
                new Color(1.0f, 0.88f, 0.94f, 1.0f),
                TextAlignmentOptions.Center,
                FontStyles.Bold);
            DesktopUiTheme.StretchFill(view.AsmrHeadphonesToastText.rectTransform, 12f, 2f);

            view.AsmrHeadphonesToastRoot = toast.gameObject;
            view.AsmrHeadphonesToastRect = rt;
        }

        private static void BuildFloatingStoryIndicator(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image pill = DesktopUiTheme.CreateFrostedPanel(
                "FloatingStoryIndicator",
                parent,
                theme,
                new Color(0.08f, 0.14f, 0.25f, 0.72f),
                DesktopUiTheme.AccentCyan,
                cornerRadius: 15f,
                blurRadius: 4f,
                raycastTarget: true,
                blockAvatarDrag: false);

            RectTransform rt = pill.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(18f, 0f);
            rt.sizeDelta = new Vector2(118f, 30f);
            view.FloatingStoryIndicatorGroup = pill.gameObject.AddComponent<CanvasGroup>();

            var btn = pill.gameObject.AddComponent<Button>();
            btn.targetGraphic = pill;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };

            view.FloatingStoryIndicatorText = DesktopUiTheme.CreateText(
                "IndicatorLabel",
                rt,
                theme,
                "Story  •  Talk",
                11f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.Center,
                FontStyles.Bold);
            DesktopUiTheme.StretchFill(view.FloatingStoryIndicatorText.rectTransform, 8f, 2f);

            view.FloatingStoryIndicatorRoot = pill.gameObject;
            view.FloatingStoryIndicatorRect = rt;
            view.FloatingStoryIndicatorButton = btn;
        }

        private static void BuildSquadPill(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image pill = DesktopUiTheme.CreateFrostedPanel(
                "StudioSquadPill",
                parent,
                theme,
                new Color(0.11f, 0.12f, 0.24f, 0.76f),
                DesktopUiTheme.AccentRose,
                cornerRadius: 15f,
                blurRadius: 4f,
                raycastTarget: true,
                blockAvatarDrag: false);

            RectTransform rt = pill.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(142f, 0f);
            rt.sizeDelta = new Vector2(96f, 30f);
            view.StudioSquadPillGroup = pill.gameObject.AddComponent<CanvasGroup>();

            var btn = pill.gameObject.AddComponent<Button>();
            btn.targetGraphic = pill;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };

            view.StudioSquadPillLabel = DesktopUiTheme.CreateText(
                "SquadPillLabel",
                rt,
                theme,
                "Squad",
                11f,
                DesktopUiTheme.AccentRose,
                TextAlignmentOptions.Center,
                FontStyles.Bold);
            DesktopUiTheme.StretchFill(view.StudioSquadPillLabel.rectTransform, 8f, 2f);

            view.StudioSquadPillRoot = pill.gameObject;
            view.StudioSquadPillRect = rt;
            view.StudioSquadPillButton = btn;
        }

        private static void BuildMiniMusicBar(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image bar = DesktopUiTheme.CreateFrostedPanel(
                "StudioMiniMusicBar",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 6f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = bar.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = new Vector2(18f, 18f);
            rt.sizeDelta = new Vector2(286f, 58f);
            view.StudioMiniMusicGroup = bar.gameObject.AddComponent<CanvasGroup>();

            var hlg = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(8, 6, 8, 8);
            hlg.spacing = 2f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            RectTransform infoCol = DesktopUiTheme.CreateColumn("TrackInfo", rt, spacing: 1f);
            infoCol.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.MiniMusicTitleText = DesktopUiTheme.CreateText("TrackTitle", infoCol, theme, "Moonlit Study Rhodes", 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.MiniMusicTitleText.enableAutoSizing = true;
            view.MiniMusicTitleText.fontSizeMin = 9.5f;
            view.MiniMusicTitleText.fontSizeMax = 11f;
            view.MiniMusicTitleText.overflowMode = TextOverflowModes.Truncate;
            view.MiniMusicTitleText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            view.MiniMusicSubText = DesktopUiTheme.CreateText("TrackSub", infoCol, theme, "Miyuki Lo-Fi  •  Paused", 10f, new Color(0.84f, 0.90f, 0.98f, 0.95f), TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            view.MiniMusicSubText.enableAutoSizing = true;
            view.MiniMusicSubText.fontSizeMin = 8.5f;
            view.MiniMusicSubText.fontSizeMax = 10f;
            view.MiniMusicSubText.overflowMode = TextOverflowModes.Truncate;
            view.MiniMusicSubText.gameObject.AddComponent<LayoutElement>().preferredHeight = 14f;

            view.MiniMusicPrevButton = DesktopUiTheme.CreateButton("PrevBtn", rt, theme, string.Empty, DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 22f, 28f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.MiniMusicPrevButton, "Prev", DesktopUiTheme.TextPrimary, 12f, iconOnly: true);
            DesktopUiTheme.AttachTooltip(view.MiniMusicPrevButton, "Previous Track", view);

            view.MiniMusicPlayPauseButton = DesktopUiTheme.CreateButton("PlayBtn", rt, theme, "Play", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 44f, 28f, true, out view.MiniMusicPlayPauseLabel);
            view.MiniMusicPlayPauseIcon = UiVectorIconFactory.AttachIconToButton(view.MiniMusicPlayPauseButton, "Play", DesktopUiTheme.AccentCyan, 11f, false, 3f, 4f);

            view.MiniMusicNextButton = DesktopUiTheme.CreateButton("NextBtn", rt, theme, string.Empty, DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 22f, 28f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.MiniMusicNextButton, "Next", DesktopUiTheme.TextPrimary, 12f, iconOnly: true);
            DesktopUiTheme.AttachTooltip(view.MiniMusicNextButton, "Next Track", view);

            view.MiniMusicFavButton = DesktopUiTheme.CreateButton("FavBtn", rt, theme, string.Empty, DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 13f, 22f, 28f, true, out view.MiniMusicFavLabel);
            view.MiniMusicFavIcon = UiVectorIconFactory.AttachIconToButton(view.MiniMusicFavButton, "Heart", DesktopUiTheme.TextMuted, 12f, iconOnly: true);
            DesktopUiTheme.AttachTooltip(view.MiniMusicFavButton, "Favorite", view);

            view.MiniMusicPlaylistButton = DesktopUiTheme.CreateButton("ListBtn", rt, theme, "List", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 32f, 28f, true, out _);
            DesktopUiTheme.AttachTooltip(view.MiniMusicPlaylistButton, "Playlist & Karaoke", view);

            view.StudioMiniMusicBar = bar.gameObject;
            view.StudioMiniMusicRect = rt;
        }

        private static void BuildPillDock(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image dock = DesktopUiTheme.CreateFrostedPanel(
                "StudioPillDock",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 24f,
                blurRadius: 6f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = dock.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 18f);
            rt.sizeDelta = new Vector2(596f, 52f);
            view.StudioPillDockGroup = dock.gameObject.AddComponent<CanvasGroup>();

            var hlg = dock.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(6, 6, 8, 8);
            hlg.spacing = 3f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            view.PillDockScheduleButton = DesktopUiTheme.CreateButton("DockScheduleBtn", rt, theme, "Schedule", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 68f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockScheduleButton, "Calendar", DesktopUiTheme.AccentCyan, 11f, false, 3f, 5f);
            DesktopUiTheme.AttachTooltip(view.PillDockScheduleButton, "Schedule & Tasks", view);
            view.PillDockEnvButton = DesktopUiTheme.CreateButton("DockEnvBtn", rt, theme, "Env", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 46f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockEnvButton, "Env", DesktopUiTheme.AccentEmerald, 11f, false, 3f, 5f);
            DesktopUiTheme.AttachTooltip(view.PillDockEnvButton, "Room & Weather", view);
            view.PillDockWardrobeButton = DesktopUiTheme.CreateButton("DockWardrobeBtn", rt, theme, "Wardrobe", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 72f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockWardrobeButton, "Wardrobe", DesktopUiTheme.AccentRose, 11f, false, 3f, 5f);
            DesktopUiTheme.AttachTooltip(view.PillDockWardrobeButton, "Wardrobe & Style", view);
            view.PillDockDanceButton = DesktopUiTheme.CreateButton("DockDanceBtn", rt, theme, "Dance", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 56f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockDanceButton, "Dance", DesktopUiTheme.AccentCyan, 11f, false, 3f, 5f);
            DesktopUiTheme.AttachTooltip(view.PillDockDanceButton, "Toggle Dance Mode", view);
            view.PillDockCameraButton = DesktopUiTheme.CreateButton("DockCamBtn", rt, theme, "Cam: Front", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 78f, 34f, true, out view.PillDockCameraLabel);
            UiVectorIconFactory.AttachIconToButton(view.PillDockCameraButton, "Camera", DesktopUiTheme.TextPrimary, 11f, false, 3f, 5f);
            DesktopUiTheme.AttachTooltip(view.PillDockCameraButton, "Cycle Camera Angle", view);
            view.PillDockStoryChatButton = DesktopUiTheme.CreateButton("DockStoryBtn", rt, theme, "Story/Chat", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 78f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockStoryChatButton, "ChatBubble", DesktopUiTheme.AccentRose, 11f, false, 3f, 5f);
            DesktopUiTheme.AttachTooltip(view.PillDockStoryChatButton, "Chat & Story Mode", view);
            view.PillDockOverlayButton = DesktopUiTheme.CreateButton("DockOverlayBtn", rt, theme, "Overlay", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 58f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockOverlayButton, "Overlay", DesktopUiTheme.TextPrimary, 11f, false, 3f, 5f);
            DesktopUiTheme.AttachTooltip(view.PillDockOverlayButton, "Switch to Overlay", view);
            view.PillDockHideHudButton = DesktopUiTheme.CreateButton("DockHideHudBtn", rt, theme, "Hide HUD", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 64f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockHideHudButton, "HideHud", DesktopUiTheme.TextMuted, 11f, false, 3f, 5f);
            DesktopUiTheme.AttachTooltip(view.PillDockHideHudButton, "Zen Mode (Hide HUD)", view);

            view.PillDockSettingsButton = DesktopUiTheme.CreateButton("DockSettingsBtn", rt, theme, string.Empty, DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 30f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockSettingsButton, "Gear", DesktopUiTheme.TextPrimary, 14f, iconOnly: true);
            DesktopUiTheme.AttachTooltip(view.PillDockSettingsButton, "Settings", view);

            view.StudioPillDock = dock.gameObject;
            view.StudioPillDockRect = rt;
        }

        private static void BuildDanceBar(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image bar = DesktopUiTheme.CreateFrostedPanel(
                "StudioDanceMiniBar",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 19f,
                blurRadius: 6f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = bar.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 76f);
            rt.sizeDelta = new Vector2(648f, 38f);

            var hlg = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(6, 6, 5, 5);
            hlg.spacing = 3f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            Button bCozy = DesktopUiTheme.CreateButton("DanceCozyBtn", rt, theme, "Cozy Pop", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.8f, 60f, 26f, true, out _);
            Button bCrystal = DesktopUiTheme.CreateButton("DanceCrystalBtn", rt, theme, "Crystal Idol", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.8f, 72f, 26f, true, out _);
            Button bMellow = DesktopUiTheme.CreateButton("DanceMellowBtn", rt, theme, "Mellow Sway", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.8f, 74f, 26f, true, out _);
            view.DanceRoutineButtons.Clear();
            view.DanceRoutineButtons["Dance_Cozy_Pop_Groove"] = bCozy;
            view.DanceRoutineButtons["Dance_Crystal_Idol_Step"] = bCrystal;
            view.DanceRoutineButtons["Dance_Mellow_Sway"] = bMellow;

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

            var cg = rt.gameObject.AddComponent<CanvasGroup>();
            var vlg = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 2, 0);
            vlg.spacing = 4f;
            vlg.childAlignment = TextAnchor.LowerCenter;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            var fitter = rt.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            view.StoryEpisodeTitleText = DesktopUiTheme.CreateText(
                "EpisodeTitle",
                rt,
                theme,
                "MIYUKI STORY",
                10.5f,
                DesktopUiTheme.AccentRose,
                TextAlignmentOptions.Center,
                FontStyles.Bold,
                materialPreset: theme.SdfCinemaSubtitleMaterial);
            view.StoryEpisodeTitleText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            view.StoryEnglishText = DesktopUiTheme.CreateText(
                "EnglishLine",
                rt,
                theme,
                string.Empty,
                14.5f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                FontStyles.Bold,
                wrap: true,
                materialPreset: theme.SdfCinemaSubtitleMaterial);
            view.StoryEnglishText.gameObject.AddComponent<LayoutElement>().minHeight = 20f;

            view.StoryJapaneseText = DesktopUiTheme.CreateText(
                "JapaneseLine",
                rt,
                theme,
                string.Empty,
                13f,
                new Color(0.96f, 0.98f, 1.0f, 1.0f),
                TextAlignmentOptions.Center,
                FontStyles.Normal,
                wrap: true,
                materialPreset: theme.SdfCinemaSubtitleMaterial);
            view.StoryJapaneseText.gameObject.AddComponent<LayoutElement>().minHeight = 19f;

            RectTransform choicesRow = DesktopUiTheme.CreateRow("ChoicesRow", rt, 8f, 28f);
            view.StoryChoiceButtons.Clear();
            view.StoryChoiceLabels.Clear();
            for (int i = 0; i < 3; i++)
            {
                Button choiceBtn = DesktopUiTheme.CreateButton(
                    $"StoryChoice_{i}",
                    choicesRow,
                    theme,
                    $"Choice {i + 1}",
                    DesktopUiTheme.CinemaPillBg,
                    DesktopUiTheme.AccentCyan,
                    11f,
                    null,
                    28f,
                    true,
                    out TextMeshProUGUI choiceLbl);
                choiceLbl.enableAutoSizing = true;
                choiceLbl.fontSizeMin = 9.5f;
                choiceLbl.fontSizeMax = 11.5f;
                DesktopUiTheme.StretchFill(choiceLbl.rectTransform, 10f, 2f);
                choiceBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                view.StoryChoiceButtons.Add(choiceBtn);
                view.StoryChoiceLabels.Add(choiceLbl);
            }

            view.StoryCloseButton = DesktopUiTheme.CreateButton("CloseBtn", choicesRow, theme, "x", DesktopUiTheme.CinemaPillBg, DesktopUiTheme.TextMuted, 11f, 28f, 28f, true, out _);

            view.StoryBarRoot = rt.gameObject;
            view.StoryBarRect = rt;
            view.StoryBarGroup = cg;
        }

        private static void BuildZenRestorePill(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            view.ZenRestoreButton = DesktopUiTheme.CreateButton(
                "ZenRestoreBtn",
                parent,
                theme,
                "Show HUD",
                new Color(0.08f, 0.12f, 0.22f, 0.72f),
                DesktopUiTheme.AccentCyan,
                11f,
                96f,
                34f,
                true,
                out _);

            RectTransform rt = view.ZenRestoreButton.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-18f, 18f);
            rt.sizeDelta = new Vector2(96f, 34f);
        }
    }
}

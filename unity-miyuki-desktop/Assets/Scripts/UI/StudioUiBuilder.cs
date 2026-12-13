using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Builds the 16:9 (1280x720) Frosted-Glass Cozy Studio HUD using SDF TextMeshProUGUI:
    /// - Top-Left Frosted Pomodoro Ring + Ring Tip Glow + Tabular Numerals + inline Timer Settings
    /// - Top-Right Date &amp; Live Clock Pill + Tabular Numerals
    /// - Top-Center ASMR Headphones Toast &amp; Floating Story Indicator
    /// - Bottom-Left Mini Music Bar
    /// - Bottom-Center Pill Dock (with icon+tooltip Settings ergonomics) &amp; Zen Restore Pill
    /// - Right-side Schedule, Environment, and Music Playlist Modals (with 0.16s spring choreography)
    /// - Frameless Lower-Third Hybrid Story Cinema Bar (SDF-stroked/shadowed typewriter subtitles + floating translucent choice pills at bottom y~36)
    /// </summary>
    internal static class StudioUiBuilder
    {
        public static void BuildStudioHud(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (root == null || theme == null || view == null) return;

            RectTransform hudRoot = DesktopUiTheme.CreateRect("StudioHudRoot", root);
            DesktopUiTheme.StretchFill(hudRoot);
            view.StudioHudRoot = hudRoot.gameObject;

            RectTransform contentRoot = DesktopUiTheme.CreateRect("StudioContentRoot", hudRoot);
            DesktopUiTheme.StretchFill(contentRoot);
            view.StudioContentRoot = contentRoot.gameObject;

            BuildPomodoroRingCard(contentRoot, theme, view);
            BuildClockPill(contentRoot, theme, view);
            BuildAsmrToast(contentRoot, theme, view);
            BuildFloatingStoryIndicator(contentRoot, theme, view);
            BuildMiniMusicBar(contentRoot, theme, view);
            BuildPillDock(contentRoot, theme, view);
            BuildDanceBar(contentRoot, theme, view);
            BuildScheduleModal(contentRoot, theme, view);
            BuildEnvironmentModal(contentRoot, theme, view);
            BuildPlaylistModal(contentRoot, theme, view);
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

            // Top row: Radial Ring + Phase/Controls
            RectTransform topRow = DesktopUiTheme.CreateRow("TopRow", rt, spacing: 10f, preferredHeight: 78f);

            // Radial Ring Container (74x74)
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

            // Subtle Pomodoro Ring Tip Glow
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

            // Right Info + Controls column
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
            view.StudioPomoPlayPauseButton = DesktopUiTheme.CreateButton("PlayPauseBtn", btnRow, theme, "Play", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 68f, 26f, true, out view.StudioPomoPlayPauseLabel);
            view.StudioPomoPlayPauseIcon = UiVectorIconFactory.AttachIconToButton(view.StudioPomoPlayPauseButton, "Play", DesktopUiTheme.AccentCyan, 11f, false, 4f, 6f);
            view.StudioPomoResetButton = DesktopUiTheme.CreateButton("ResetBtn", btnRow, theme, "Reset", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10.5f, 66f, 26f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.StudioPomoResetButton, "Reset", DesktopUiTheme.TextPrimary, 11f, false, 4f, 6f);
            view.StudioPomoHomeButton = DesktopUiTheme.CreateButton("HomeBtn", btnRow, theme, "Home", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10.5f, 64f, 26f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.StudioPomoHomeButton, "Home", DesktopUiTheme.TextPrimary, 11f, false, 4f, 6f);
            view.StudioPomoSettingsToggleButton = DesktopUiTheme.CreateButton("SetBtn", btnRow, theme, "Timer", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10.5f, 62f, 26f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.StudioPomoSettingsToggleButton, "Timer", DesktopUiTheme.AccentRose, 11f, false, 4f, 6f);

            // Inline Collapsible Timer Settings Panel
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

            CreateInlineStepper(settingsPanel.transform, theme, "Work (min)", out view.StudioPomoWorkMinusButton, out view.StudioPomoWorkValueText, out view.StudioPomoWorkPlusButton);
            CreateInlineStepper(settingsPanel.transform, theme, "Break (min)", out view.StudioPomoBreakMinusButton, out view.StudioPomoBreakValueText, out view.StudioPomoBreakPlusButton);
            CreateInlineStepper(settingsPanel.transform, theme, "Loop (cycles)", out view.StudioPomoLoopMinusButton, out view.StudioPomoLoopValueText, out view.StudioPomoLoopPlusButton);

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
            rt.anchoredPosition = new Vector2(18f, -134f);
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
            rt.sizeDelta = new Vector2(306f, 58f);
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

            view.MiniMusicTitleText = DesktopUiTheme.CreateText(
                "TrackTitle",
                infoCol,
                theme,
                "Moonlit Study Rhodes",
                11f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            view.MiniMusicTitleText.enableAutoSizing = true;
            view.MiniMusicTitleText.fontSizeMin = 9.5f;
            view.MiniMusicTitleText.fontSizeMax = 11f;
            view.MiniMusicTitleText.overflowMode = TextOverflowModes.Truncate;
            view.MiniMusicTitleText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            view.MiniMusicSubText = DesktopUiTheme.CreateText(
                "TrackSub",
                infoCol,
                theme,
                "Miyuki Lo-Fi  •  Paused",
                10f,
                new Color(0.84f, 0.90f, 0.98f, 0.95f),
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Normal);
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
            rt.sizeDelta = new Vector2(620f, 52f);
            view.StudioPillDockGroup = dock.gameObject.AddComponent<CanvasGroup>();

            var hlg = dock.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(6, 6, 8, 8);
            hlg.spacing = 3f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            view.PillDockScheduleButton = DesktopUiTheme.CreateButton("DockScheduleBtn", rt, theme, "Schedule", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 72f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockScheduleButton, "Calendar", DesktopUiTheme.AccentCyan, 11f, false, 3f, 5f);
            view.PillDockEnvButton = DesktopUiTheme.CreateButton("DockEnvBtn", rt, theme, "Env", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 48f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockEnvButton, "Env", DesktopUiTheme.AccentEmerald, 11f, false, 3f, 5f);
            view.PillDockWardrobeButton = DesktopUiTheme.CreateButton("DockWardrobeBtn", rt, theme, "Wardrobe", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 76f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockWardrobeButton, "Wardrobe", DesktopUiTheme.AccentRose, 11f, false, 3f, 5f);
            view.PillDockDanceButton = DesktopUiTheme.CreateButton("DockDanceBtn", rt, theme, "Dance", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 60f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockDanceButton, "Dance", DesktopUiTheme.AccentCyan, 11f, false, 3f, 5f);
            view.PillDockCameraButton = DesktopUiTheme.CreateButton("DockCamBtn", rt, theme, "Cam: Front", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 80f, 34f, true, out view.PillDockCameraLabel);
            UiVectorIconFactory.AttachIconToButton(view.PillDockCameraButton, "Camera", DesktopUiTheme.TextPrimary, 11f, false, 3f, 5f);
            view.PillDockStoryChatButton = DesktopUiTheme.CreateButton("DockStoryBtn", rt, theme, "Story/Chat", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 80f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockStoryChatButton, "ChatBubble", DesktopUiTheme.AccentRose, 11f, false, 3f, 5f);
            view.PillDockOverlayButton = DesktopUiTheme.CreateButton("DockOverlayBtn", rt, theme, "Overlay", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 60f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockOverlayButton, "Overlay", DesktopUiTheme.TextPrimary, 11f, false, 3f, 5f);
            view.PillDockHideHudButton = DesktopUiTheme.CreateButton("DockHideHudBtn", rt, theme, "Hide HUD", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 68f, 34f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.PillDockHideHudButton, "HideHud", DesktopUiTheme.TextMuted, 11f, false, 3f, 5f);

            // Clean icon + hover tooltip ergonomics (replaces "Gear" label clutter)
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
            hlg.padding = new RectOffset(8, 8, 5, 5);
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            Button bCozy = DesktopUiTheme.CreateButton("DanceCozyBtn", rt, theme, "Cozy Pop", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 62f, 26f, true, out _);
            Button bCrystal = DesktopUiTheme.CreateButton("DanceCrystalBtn", rt, theme, "Crystal Idol", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 72f, 26f, true, out _);
            Button bMellow = DesktopUiTheme.CreateButton("DanceMellowBtn", rt, theme, "Mellow Sway", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 74f, 26f, true, out _);
            view.DanceRoutineButtons.Clear();
            view.DanceRoutineButtons["Dance_Cozy_Pop_Groove"] = bCozy;
            view.DanceRoutineButtons["Dance_Crystal_Idol_Step"] = bCrystal;
            view.DanceRoutineButtons["Dance_Mellow_Sway"] = bMellow;

            view.DanceStudioOpenButton = DesktopUiTheme.CreateButton("DanceStudioOpenBtn", rt, theme, "Studio", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 10f, 54f, 26f, true, out _);
            view.DanceImportButton = DesktopUiTheme.CreateButton("DanceImportBtn", rt, theme, "+ .vrma/.vmd", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 78f, 26f, true, out _);
            view.DanceStageButton = DesktopUiTheme.CreateButton("DanceStageBtn", rt, theme, "Stage: Open", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 82f, 26f, true, out view.DanceStageLabel);
            view.DanceMvCamButton = DesktopUiTheme.CreateButton("DanceMvCamBtn", rt, theme, "MV Cam: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 10f, 76f, 26f, true, out view.DanceMvCamLabel);
            view.DanceExitButton = DesktopUiTheme.CreateButton("DanceExitBtn", rt, theme, "Exit", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 42f, 26f, true, out _);

            view.StudioDanceBarRoot = bar.gameObject;
            view.StudioDanceBarRect = rt;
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

        private static void BuildScheduleModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                "ScheduleTodoModal",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 7f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 8f);
            rt.sizeDelta = new Vector2(404f, 456f);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Schedule, Focus & To-Do", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ScheduleMcpButton = DesktopUiTheme.CreateButton("ScheduleMcpBtn", header, theme, "Tools", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 48f, 22f, true, out _);
            view.ScheduleCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            Image focusCard = DesktopUiTheme.CreatePanel("FocusStatsCard", rt, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: false);
            focusCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;
            view.ScheduleFocusStatsText = DesktopUiTheme.CreateText(
                "FocusStatsText",
                focusCard.transform,
                theme,
                "Today: 0m  •  Total: 0m  •  0 cycles",
                11f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.Center,
                FontStyles.Bold,
                tabularNumerals: true);
            DesktopUiTheme.StretchFill(view.ScheduleFocusStatsText.rectTransform, 8f, 2f);

            // Round 2.4-A Weekly Focus Heatmap Card (7 color-graded cells + streak)
            Image heatmapCard = DesktopUiTheme.CreatePanel("WeeklyHeatmapCard", rt, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            heatmapCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
            var hmVlg = heatmapCard.gameObject.AddComponent<VerticalLayoutGroup>();
            hmVlg.padding = new RectOffset(8, 8, 4, 4);
            hmVlg.spacing = 3f;
            hmVlg.childForceExpandWidth = true;
            hmVlg.childForceExpandHeight = false;
            hmVlg.childControlWidth = true;
            hmVlg.childControlHeight = true;

            view.ScheduleHeatmapStatsText = DesktopUiTheme.CreateText(
                "HeatmapStatsText",
                heatmapCard.transform,
                theme,
                "7-Day Focus: 0m (0 sessions)  •  Streak: 0d",
                10f,
                DesktopUiTheme.AccentEmerald,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                tabularNumerals: true);
            view.ScheduleHeatmapStatsText.gameObject.AddComponent<LayoutElement>().preferredHeight = 14f;

            RectTransform hmRow = DesktopUiTheme.CreateRow("HeatmapCellsRow", heatmapCard.transform, 4f, 20f);
            view.ScheduleHeatmapDayBgs.Clear();
            view.ScheduleHeatmapDayLabels.Clear();
            for (int d = 0; d < 7; d++)
            {
                Image cell = DesktopUiTheme.CreatePanel($"HmDay_{d}", hmRow, theme.RoundedPanelSprite, new Color(0.11f, 0.16f, 0.25f, 0.90f), raycastTarget: false);
                var cellLe = cell.gameObject.AddComponent<LayoutElement>();
                cellLe.flexibleWidth = 1f;
                cellLe.preferredHeight = 20f;
                TextMeshProUGUI lbl = DesktopUiTheme.CreateText("Lbl", cell.transform, theme, "--", 9f, DesktopUiTheme.TextMuted, TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
                DesktopUiTheme.StretchFill(lbl.rectTransform, 2f, 1f);
                view.ScheduleHeatmapDayBgs.Add(cell);
                view.ScheduleHeatmapDayLabels.Add(lbl);
            }

            RectTransform calHeader = DesktopUiTheme.CreateRow("CalendarHeader", rt, 6f, 22f);
            view.SchedulePrevMonthButton = DesktopUiTheme.CreateButton("PrevMonthBtn", calHeader, theme, "<", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 28f, 20f, true, out _);
            view.ScheduleMonthTitleText = DesktopUiTheme.CreateText("MonthTitle", calHeader, theme, "November 2026", 11.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
            view.ScheduleMonthTitleText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ScheduleNextMonthButton = DesktopUiTheme.CreateButton("NextMonthBtn", calHeader, theme, ">", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 28f, 20f, true, out _);

            RectTransform weekdayRow = DesktopUiTheme.CreateRow("WeekdayRow", rt, 3f, 15f);
            string[] weekdays = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
            for (int w = 0; w < 7; w++)
            {
                TextMeshProUGUI wd = DesktopUiTheme.CreateText($"Wd_{w}", weekdayRow, theme, weekdays[w], 9.5f, new Color(0.84f, 0.91f, 0.99f, 0.95f), TextAlignmentOptions.Center, FontStyles.Bold);
                wd.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            }

            RectTransform gridGo = DesktopUiTheme.CreateRect("CalendarGrid", rt);
            var gridLe = gridGo.gameObject.AddComponent<LayoutElement>();
            gridLe.preferredHeight = 118f;
            gridLe.minHeight = 118f;
            var grid = gridGo.gameObject.AddComponent<GridLayoutGroup>();
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 7;
            grid.cellSize = new Vector2(50f, 18f);
            grid.spacing = new Vector2(3f, 2f);
            grid.childAlignment = TextAnchor.UpperCenter;
            view.ScheduleCalendarGridRoot = gridGo;

            view.ScheduleDayButtons.Clear();
            view.ScheduleDayLabels.Clear();
            view.ScheduleDayBgs.Clear();
            for (int i = 0; i < 42; i++)
            {
                Button dayBtn = DesktopUiTheme.CreateButton($"Day_{i}", gridGo, theme, (i + 1).ToString(), DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.5f, 50f, 18f, false, out TextMeshProUGUI dayLbl);
                view.ScheduleDayButtons.Add(dayBtn);
                view.ScheduleDayLabels.Add(dayLbl);
                view.ScheduleDayBgs.Add(dayBtn.GetComponent<Image>());
            }

            RectTransform addRow = DesktopUiTheme.CreateRow("TodoAddRow", rt, 6f, 26f);
            view.ScheduleTodoInput = DesktopUiTheme.CreateInputField("ScheduleTodoInput", addRow, theme, "Add study task...", 11f, false, 26f);
            view.ScheduleTodoAddButton = DesktopUiTheme.CreateButton("ScheduleTodoAddBtn", addRow, theme, "Add", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 46f, 26f, false, out _);
            view.ScheduleReminder15Button = DesktopUiTheme.CreateButton("ScheduleRem15Btn", addRow, theme, "+15m", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 44f, 26f, true, out _);

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("ScheduleTodosScroll", rt, theme, DesktopUiTheme.InputBg, out view.ScheduleTodosContent);
            var scrollLe = scroll.gameObject.AddComponent<LayoutElement>();
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 64f;

            view.ScheduleModalRoot = modal.gameObject;
            view.ScheduleModalRect = rt;
        }

        private static void BuildEnvironmentModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                "EnvironmentModal",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 7f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 4f);
            rt.sizeDelta = new Vector2(404f, 536f);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Environment & Soundscape", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.EnvCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("EnvScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform content);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var contentVlg = content.GetComponent<VerticalLayoutGroup>();
            if (contentVlg != null) contentVlg.spacing = 4f;

            DesktopUiTheme.CreateText("PeriodHdr", content, theme, "Work Period (Time-of-Day)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonGrid(content, theme, new[]
            {
                ("Morning", "Morning"), ("Noon", "Noon"), ("Sunset", "Sunset"),
                ("Night", "Night"), ("Auto", "Auto")
            }, 3, DesktopUiTheme.TextPrimary, view.EnvWorkPeriodButtons);

            DesktopUiTheme.CreateText("WeatherHdr", content, theme, "Weather VFX", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonGrid(content, theme, new[]
            {
                ("Clear", "Clear"), ("Light Rain", "Light Rain"), ("Snowflakes", "Snowflakes"),
                ("Cherry Blossoms", "Cherry Blossoms"), ("Shooting Stars", "Shooting Stars"), ("Fireworks", "Fireworks")
            }, 3, DesktopUiTheme.TextPrimary, view.EnvWeatherButtons);

            DesktopUiTheme.CreateText("BackdropHdr", content, theme, "Backdrop Preset", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonGrid(content, theme, new[]
            {
                ("Cozy Study Desk", "Cozy Study Desk"),
                ("Anime Room", "Anime Room"),
                ("Studio Stage", "Studio Stage")
            }, 3, DesktopUiTheme.TextPrimary, view.EnvBackdropButtons);

            DesktopUiTheme.CreateText("RoomStagesHdr", content, theme, "3D Room Stages", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonGrid(content, theme, new[]
            {
                ("Modern Loft", "Modern Loft"),
                ("Cafe Window", "Cafe Window")
            }, 2, DesktopUiTheme.TextPrimary, view.EnvRoomStageButtons);

            view.EnvRoomRealismSlider = DesktopUiTheme.CreateLabeledSlider("EnvRoomRealismSlider", content, theme, "Room Realism Blend", 0f, 1f, 0f, out view.EnvRoomRealismValueText, DesktopUiTheme.AccentRose);

            DesktopUiTheme.CreateText("ActivityHdr", content, theme, "Miyuki Activity", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonGrid(content, theme, new[]
            {
                ("Seated Idle", "Idle"), ("Typing / CAD", "TypingCad"), ("Sip Tea", "SipTea"),
                ("Stretch & Yawn", "StretchYawn"), ("Wave & Sit", "WaveAndSit"), ("ASMR Rest", "DeskHeadRestAsmr")
            }, 3, DesktopUiTheme.AccentCyan, view.EnvActivityButtons);

            DesktopUiTheme.CreateText("DeskSlotsHdr", content, theme, "Study Desk Personalization Slots", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform deskRow1 = DesktopUiTheme.CreateRow("DeskSlotsRow1", content, 4f, 25f);
            view.EnvKeepsakeButton = DesktopUiTheme.CreateButton("EnvKeepsakeBtn", deskRow1, theme, "Keepsake: Crystal", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, null, 24f, true, out view.EnvKeepsakeLabel);
            view.EnvKeepsakeButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.EnvTeacupButton = DesktopUiTheme.CreateButton("EnvTeacupBtn", deskRow1, theme, "Teacup: Porcelain", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.5f, null, 24f, true, out view.EnvTeacupLabel);
            view.EnvTeacupButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.EnvWallArtButton = DesktopUiTheme.CreateButton("EnvWallArtBtn", content, theme, "Wall Art: Academy Crest", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, null, 24f, true, out view.EnvWallArtLabel);
            RectTransform wallArtRow = DesktopUiTheme.CreateRow("WallArtCustomRow", content, 4f, 26f);
            view.EnvWallArtCustomInput = DesktopUiTheme.CreateInputField("EnvWallArtCustomInput", wallArtRow, theme, "Custom wall-art PNG/JPG path...", 10f, false, 26f);
            view.EnvWallArtApplyButton = DesktopUiTheme.CreateButton("EnvWallArtApplyBtn", wallArtRow, theme, "Apply", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 52f, 26f, false, out _);

            DesktopUiTheme.CreateText("AmbientHdr", content, theme, "Ambient Soundscape Layers", 11f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.EnvRainSlider = DesktopUiTheme.CreateLabeledSlider("EnvRainSlider", content, theme, "Rain on Window", 0f, 1f, 0f, out view.EnvRainValueText, DesktopUiTheme.AccentCyan);
            view.EnvSnowSlider = DesktopUiTheme.CreateLabeledSlider("EnvSnowSlider", content, theme, "Snow Wind", 0f, 1f, 0f, out view.EnvSnowValueText, DesktopUiTheme.AccentCyan);
            view.EnvChimesSlider = DesktopUiTheme.CreateLabeledSlider("EnvChimesSlider", content, theme, "Wind Chimes", 0f, 1f, 0f, out view.EnvChimesValueText, DesktopUiTheme.AccentRose);
            view.EnvNightSlider = DesktopUiTheme.CreateLabeledSlider("EnvNightSlider", content, theme, "Night Ambience", 0f, 1f, 0f, out view.EnvNightValueText, DesktopUiTheme.AccentEmerald);

            view.EnvironmentModalRoot = modal.gameObject;
            view.EnvironmentModalRect = rt;
        }

        private static void BuildPlaylistModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                "PlaylistModal",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 7f,
                raycastTarget: true,
                blockAvatarDrag: true);

            // Right-side docking keeps Miyuki centered in the left open viewport with +0.16m camera offset
            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 8f);
            rt.sizeDelta = new Vector2(388f, 476f);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Lo-Fi & Local Playlist", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.PlaylistCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            RectTransform controls = DesktopUiTheme.CreateRow("ControlsRow", rt, 6f, 26f);
            view.PlaylistShuffleButton = DesktopUiTheme.CreateButton("ShuffleBtn", controls, theme, "Shuffle: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, null, 24f, true, out view.PlaylistShuffleLabel);
            view.PlaylistShuffleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.PlaylistLoopButton = DesktopUiTheme.CreateButton("LoopBtn", controls, theme, "Loop: Playlist", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, null, 24f, true, out view.PlaylistLoopLabel);
            view.PlaylistLoopButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.PlaylistRescanButton = DesktopUiTheme.CreateButton("RescanBtn", controls, theme, "Rescan", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 62f, 24f, true, out _);

            RectTransform danceRow = DesktopUiTheme.CreateRow("DanceRow", rt, 6f, 26f);
            view.PlaylistDanceButton = DesktopUiTheme.CreateButton("PlaylistDanceBtn", danceRow, theme, "Dance Mode", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, null, 24f, true, out view.PlaylistDanceLabel);
            view.PlaylistDanceButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.PlaylistDanceStageButton = DesktopUiTheme.CreateButton("PlaylistDanceStageBtn", danceRow, theme, "Stage: Open", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, null, 24f, true, out view.PlaylistDanceStageLabel);
            view.PlaylistDanceStageButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.PlaylistDanceImportButton = DesktopUiTheme.CreateButton("PlaylistDanceImportBtn", danceRow, theme, "+ .vrma/.vmd", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 92f, 24f, true, out _);

            view.PlaylistVolumeSlider = DesktopUiTheme.CreateLabeledSlider("MusicVolSlider", rt, theme, "Music Volume (auto-ducks on speech)", 0f, 1f, 0.48f, out view.PlaylistVolumeValueText, DesktopUiTheme.AccentRose);

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("PlaylistScroll", rt, theme, DesktopUiTheme.InputBg, out view.PlaylistTracksContent);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            view.PlaylistModalRoot = modal.gameObject;
            view.PlaylistModalRect = rt;
        }

        private static void BuildStoryChoiceBar(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            // Frameless Lower-Third Cinema Subtitle & Floating Translucent Choice Pills (bottom y ≈ 36)
            // Zero heavy frosted card box so 100% of Miyuki's face, sleeves, and Option 1 hands remain unobstructed.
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

        private static void CreateInlineStepper(
            Transform parent,
            DesktopUiThemeResources theme,
            string label,
            out Button minusBtn,
            out TextMeshProUGUI valueText,
            out Button plusBtn)
        {
            RectTransform row = DesktopUiTheme.CreateRow($"InlineStepper_{label}", parent, 4f, 22f);
            TextMeshProUGUI lbl = DesktopUiTheme.CreateText("Label", row, theme, label, 10f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            minusBtn = DesktopUiTheme.CreateButton("Minus", row, theme, "-", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 24f, 20f, true, out _);
            valueText = DesktopUiTheme.CreateText("Val", row, theme, "25", 10f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
            valueText.gameObject.AddComponent<LayoutElement>().preferredWidth = 28f;
            plusBtn = DesktopUiTheme.CreateButton("Plus", row, theme, "+", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 24f, 20f, true, out _);
        }

        private static void AddButtonGrid(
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
                    currentRow = DesktopUiTheme.CreateRow($"GridRow_{i}", parent, 4f, 26f);
                }

                (string label, string key) = items[i];
                Button btn = DesktopUiTheme.CreateButton($"Btn_{key}", currentRow, theme, label, DesktopUiTheme.ButtonBg, textColor, 10f, null, 25f, false, out _);
                if (UiVectorIconFactory.HasIcon(key))
                {
                    UiVectorIconFactory.AttachIconToButton(btn, key, textColor, 12f, false, 4f, 5f);
                }
                btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                targetDict[key] = btn;
            }
        }

        internal static void BuildWardrobeModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                "WardrobeModal",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 7f,
                raycastTarget: true,
                blockAvatarDrag: true);

            // Right-side docking keeps Miyuki framed on the left with +0.16m camera offset in Studio
            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 4f);
            rt.sizeDelta = new Vector2(404f, 536f);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Wardrobe & .vrm Closet", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.WardrobeCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            DesktopUiTheme.CreateText("BuiltInHdr", rt, theme, "Built-In Outfits (0 ms Swap)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            AddButtonGrid(rt, theme, new[]
            {
                ("Honor Uniform", "honor"),
                ("Study Dress Shirt", "dress_shirt"),
                ("Cozy Knit", "cozy_knit"),
                ("Crystal Idol", "crystal_idol")
            }, 2, DesktopUiTheme.TextPrimary, view.WardrobeOutfitButtons);

            DesktopUiTheme.CreateText("AccessoriesHdr", rt, theme, "Modular Accessories & Smart Attire", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform accRow = DesktopUiTheme.CreateRow("AccRow", rt, 6f, 28f);
            view.WardrobeGlassesButton = DesktopUiTheme.CreateButton("GlassesBtn", accRow, theme, "Study Glasses: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, null, 26f, false, out view.WardrobeGlassesLabel);
            view.WardrobeGlassesButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.WardrobeHeadphonesButton = DesktopUiTheme.CreateButton("HeadphonesBtn", accRow, theme, "Headphones: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, null, 26f, false, out view.WardrobeHeadphonesLabel);
            view.WardrobeHeadphonesButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            RectTransform autoRow = DesktopUiTheme.CreateRow("AutoAttireRow", rt, 6f, 26f);
            view.WardrobeAutoAttireButton = DesktopUiTheme.CreateButton("AutoAttireBtn", autoRow, theme, "Smart Auto-Attire: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, null, 25f, false, out view.WardrobeAutoAttireLabel);
            view.WardrobeAutoAttireButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            DesktopUiTheme.CreateText("ExternalHdr", rt, theme, "Saved External .vrm Outfit Slots", 11f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform slotActions = DesktopUiTheme.CreateRow("SlotActionsRow", rt, 6f, 26f);
            view.WardrobeImportVrmButton = DesktopUiTheme.CreateButton("ImportVrmBtn", slotActions, theme, "+ Import .vrm", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, null, 25f, true, out _);
            view.WardrobeImportVrmButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.WardrobeReturnBuiltInButton = DesktopUiTheme.CreateButton("ReturnBuiltInBtn", slotActions, theme, "Built-In Wardrobe", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, null, 25f, true, out _);
            view.WardrobeReturnBuiltInButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.WardrobeStatusText = DesktopUiTheme.CreateText("WardrobeStatus", rt, theme, "Active: Academy Honor Uniform (Built-in)", 10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            view.WardrobeStatusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            ScrollRect slotsScroll = DesktopUiTheme.CreateScrollView("WardrobeSlotsScroll", rt, theme, DesktopUiTheme.InputBg, out view.WardrobeSlotsContent);
            LayoutElement scrollLe = slotsScroll.gameObject.AddComponent<LayoutElement>();
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 90f;

            view.WardrobeModalRoot = modal.gameObject;
            view.WardrobeModalRect = rt;
        }

        internal static void BuildSetupWizardModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                "SetupWizardModal",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 7f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 10f);
            rt.sizeDelta = new Vector2(404f, 456f);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "Title",
                header,
                theme,
                "Setup & Health Wizard",
                13f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.SetupWizardCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("SetupWizardScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform content);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var contentVlg = content.GetComponent<VerticalLayoutGroup>();
            if (contentVlg != null) contentVlg.spacing = 3f;

            // Section 1: Local LLM Engine
            DesktopUiTheme.CreateText("LlmHdr", content, theme, "1. Local LLM Engine (Loopback Only)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform backendRow = DesktopUiTheme.CreateRow("BackendRow", content, 4f, 23f);
            view.WizardBackendButtons.Clear();
            var backends = new[]
            {
                ("LM Studio", LlmBackendKind.LmStudio),
                ("Ollama", LlmBackendKind.Ollama),
                ("llama.cpp", LlmBackendKind.LlamaCpp)
            };
            for (int i = 0; i < backends.Length; i++)
            {
                (string lbl, LlmBackendKind kind) = backends[i];
                Button b = DesktopUiTheme.CreateButton($"Btn_{kind}", backendRow, theme, lbl, DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, null, 22f, true, out _);
                b.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                view.WizardBackendButtons[kind] = b;
            }

            view.WizardModelModeButton = DesktopUiTheme.CreateButton("ModelModeBtn", content, theme, "Model Mode: Fast Chat", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10.5f, null, 22f, true, out view.WizardModelModeLabel);
            view.WizardLlmStatusText = DesktopUiTheme.CreateText("WizardLlmStatus", content, theme, "LLM: Offline Persona", 10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            view.WizardLlmUrlInput = DesktopUiTheme.CreateInputField("WizardLlmUrlInput", content, theme, "http://127.0.0.1:1234", 11f, false, 24f);
            view.WizardLlmUrlStatusText = DesktopUiTheme.CreateText("WizardLlmUrlStatus", content, theme, "Valid loopback URL", 9.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            view.WizardDiscoverWarmupButton = DesktopUiTheme.CreateButton("DiscoverWarmupBtn", content, theme, "Discover & Warmup (<500ms)", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, null, 23f, true, out _);

            // Section 2: Voice TTS Engine
            DesktopUiTheme.CreateText("VoiceHdr", content, theme, "2. Voice TTS Engine (Kokoro / VOICEVOX / SAPI)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform voiceRow = DesktopUiTheme.CreateRow("VoiceRow", content, 6f, 24f);
            view.WizardVoiceStatusText = DesktopUiTheme.CreateText("WizardVoiceStatus", voiceRow, theme, "Voice: EN • Kokoro", 10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            view.WizardVoiceStatusText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.WizardTestVoiceButton = DesktopUiTheme.CreateButton("WizardTestVoiceBtn", voiceRow, theme, "Test Voice", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 88f, 22f, true, out _);

            // Section 3: Whisper STT & Push-to-Talk
            DesktopUiTheme.CreateText("WhisperHdr", content, theme, "3. Whisper STT & Push-to-Talk", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.WizardWhisperStatusText = DesktopUiTheme.CreateText("WizardWhisperStatus", content, theme, "Whisper STT: Idle", 10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            view.WizardWhisperUrlInput = DesktopUiTheme.CreateInputField("WizardWhisperUrlInput", content, theme, "http://127.0.0.1:8178", 11f, false, 24f);
            view.WizardWhisperUrlStatusText = DesktopUiTheme.CreateText("WizardWhisperUrlStatus", content, theme, "Valid loopback URL", 9.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            view.WizardCheckWhisperButton = DesktopUiTheme.CreateButton("CheckWhisperBtn", content, theme, "Check Whisper", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10.5f, null, 22f, true, out _);
            view.WizardPushToTalkToggle = DesktopUiTheme.CreateToggle("WizardPttToggle", content, theme, "Push-to-Talk (Ctrl+Shift+Space) + Barge-In", 11f, false);

            // Section 4: Quiet Companion Reactions & Tips
            DesktopUiTheme.CreateText("QuietHdr", content, theme, "4. Quiet Companion Reactions", 11f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.WizardQuietReactionsToggle = DesktopUiTheme.CreateToggle("WizardQuietToggle", content, theme, "Quiet Focus Stretch & Late-Night Warmth", 11f, false);
            view.WizardTipsText = DesktopUiTheme.CreateText(
                "WizardTips",
                content,
                theme,
                "Offline Setup Tips: LM Studio (127.0.0.1:1234), Ollama (127.0.0.1:11434), llama.cpp (127.0.0.1:8080), Whisper (127.0.0.1:8178). Zero cloud telemetry.",
                9.5f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                FontStyles.Normal,
                wrap: true);

            view.SetupWizardRoot = modal.gameObject;
            view.SetupWizardRect = rt;
        }

        internal static void BuildMemoryMindMapModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                "MemoryMindMapModal",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 7f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 10f);
            rt.sizeDelta = new Vector2(404f, 456f);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Memory Mind Map", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.MemoryMapDistillButton = DesktopUiTheme.CreateButton("DistillNowBtn", header, theme, "Distill Now", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 82f, 22f, true, out _);
            view.MemoryMapCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            view.MemoryMapStatsText = DesktopUiTheme.CreateText("StatsText", rt, theme, "0 memory blocks  •  Idle distillation: On", 10f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.MemoryMapStatsText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            RectTransform filterRow = DesktopUiTheme.CreateRow("FilterRow", rt, 4f, 24f);
            view.MemoryMapFilterButtons.Clear();
            string[] filters = { "All", "Identity", "Preferences", "Projects", "Milestones" };
            for (int i = 0; i < filters.Length; i++)
            {
                string key = filters[i];
                Button fBtn = DesktopUiTheme.CreateButton($"Filter_{key}", filterRow, theme, key, i == 0 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg, i == 0 ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary, 9.5f, null, 22f, true, out _);
                fBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                view.MemoryMapFilterButtons[key] = fBtn;
            }

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("MemoryMapScroll", rt, theme, DesktopUiTheme.InputBg, out view.MemoryMapListContent);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            RectTransform addRow = DesktopUiTheme.CreateRow("AddMemoryRow", rt, 4f, 28f);
            view.MemoryMapAddCategoryButton = DesktopUiTheme.CreateButton("AddCatBtn", addRow, theme, "Preferences", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.5f, 80f, 28f, true, out view.MemoryMapAddCategoryLabel);
            view.MemoryMapInputField = DesktopUiTheme.CreateInputField("MemoryAddInput", addRow, theme, "Add fact...", 11f, false, 28f);
            view.MemoryMapAddButton = DesktopUiTheme.CreateButton("AddFactBtn", addRow, theme, "Add", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 46f, 28f, false, out _);

            view.MemoryMindMapModalRoot = modal.gameObject;
            view.MemoryMindMapModalRect = rt;
        }

        internal static void BuildMcpBridgeModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                "McpBridgeModal",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 7f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 10f);
            rt.sizeDelta = new Vector2(404f, 456f);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Local Tools (MCP) & Briefings", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.McpCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            // Pending Consent Card
            Image consentCard = DesktopUiTheme.CreatePanel("McpConsentCard", rt, theme.RoundedPanelSprite, DesktopUiTheme.AccentRoseSoft, theme.RoundedBorderSprite, DesktopUiTheme.AccentRose, raycastTarget: true);
            var cVlg = consentCard.gameObject.AddComponent<VerticalLayoutGroup>();
            cVlg.padding = new RectOffset(8, 8, 6, 6);
            cVlg.spacing = 4f;
            cVlg.childForceExpandWidth = true;
            cVlg.childForceExpandHeight = false;
            cVlg.childControlWidth = true;
            cVlg.childControlHeight = true;

            view.McpConsentSummaryText = DesktopUiTheme.CreateText("ConsentSummary", consentCard.transform, theme, "Tool consent requested", 10.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Bold, wrap: true);
            RectTransform cBtns = DesktopUiTheme.CreateRow("ConsentBtns", consentCard.transform, 4f, 24f);
            view.McpApproveOnceButton = DesktopUiTheme.CreateButton("ApproveOnceBtn", cBtns, theme, "Approve Once", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, null, 24f, true, out _);
            view.McpApproveOnceButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.McpAllowReadOnlyButton = DesktopUiTheme.CreateButton("AllowReadOnlyBtn", cBtns, theme, "Allow Read-Only", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, null, 24f, true, out _);
            view.McpAllowReadOnlyButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.McpDenyButton = DesktopUiTheme.CreateButton("DenyBtn", cBtns, theme, "Deny", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9.5f, 54f, 24f, true, out _);
            consentCard.gameObject.SetActive(false);
            view.McpConsentCardRoot = consentCard.gameObject;

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("McpScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform content);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var contentVlg = content.GetComponent<VerticalLayoutGroup>();
            if (contentVlg != null) contentVlg.spacing = 4f;

            DesktopUiTheme.CreateText("PathsHdr", content, theme, "Approved Local Paths (Permission-Gated)", 10.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

            RectTransform icsRow = DesktopUiTheme.CreateRow("IcsRow", content, 4f, 26f);
            view.McpIcsPathInput = DesktopUiTheme.CreateInputField("IcsPathInput", icsRow, theme, "Calendar .ics file path...", 10f, false, 26f);
            view.McpIcsTestButton = DesktopUiTheme.CreateButton("IcsTestBtn", icsRow, theme, "Check .ics", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 70f, 26f, true, out _);

            RectTransform gitRow = DesktopUiTheme.CreateRow("GitRow", content, 4f, 26f);
            view.McpGitPathInput = DesktopUiTheme.CreateInputField("GitPathInput", gitRow, theme, "Local git workspace dir...", 10f, false, 26f);
            view.McpGitTestButton = DesktopUiTheme.CreateButton("GitTestBtn", gitRow, theme, "Check Git", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 70f, 26f, true, out _);

            RectTransform notesRow = DesktopUiTheme.CreateRow("NotesRow", content, 4f, 26f);
            view.McpNotesDirInput = DesktopUiTheme.CreateInputField("NotesDirInput", notesRow, theme, "Markdown study notes folder...", 10f, false, 26f);
            view.McpNotesTestButton = DesktopUiTheme.CreateButton("NotesTestBtn", notesRow, theme, "Search", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 70f, 26f, true, out _);

            DesktopUiTheme.CreateText("BriefingHdr", content, theme, "Opt-In Daily Briefings", 10.5f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.McpDailyBriefingToggle = DesktopUiTheme.CreateToggle("DailyBriefingToggle", content, theme, "Auto Morning (08:00) & Evening (20:00) Briefings", 10.5f, false);
            RectTransform briefRow = DesktopUiTheme.CreateRow("BriefingRow", content, 6f, 24f);
            view.McpMorningBriefingButton = DesktopUiTheme.CreateButton("MorningBriefBtn", briefRow, theme, "Morning Briefing", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, null, 24f, true, out _);
            view.McpMorningBriefingButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.McpEveningBriefingButton = DesktopUiTheme.CreateButton("EveningBriefBtn", briefRow, theme, "Evening Wrap-Up", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, null, 24f, true, out _);
            view.McpEveningBriefingButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.McpStatusText = DesktopUiTheme.CreateText("McpStatusText", content, theme, "All local MCP tools default to AskBeforeRun.", 10f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
            DesktopUiTheme.CreateText("AuditHdr", content, theme, "Recent Tool Audit Log", 10.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.McpAuditListContent = DesktopUiTheme.CreateColumn("McpAuditList", content, 3f);

            view.McpBridgeModalRoot = modal.gameObject;
            view.McpBridgeModalRect = rt;
        }

        internal static void BuildLanSyncModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                "LanSyncModal",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 7f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 10f);
            rt.sizeDelta = new Vector2(404f, 456f);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "Title",
                header,
                theme,
                "Encrypted LAN QR Sync",
                13f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.LanSyncCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            RectTransform statusRow = DesktopUiTheme.CreateRow("StatusRow", rt, 6f, 20f);
            view.LanSyncStatusText = DesktopUiTheme.CreateText(
                "StatusText",
                statusRow,
                theme,
                "Idle — Click Start QR Session",
                10.5f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            view.LanSyncStatusText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.LanSyncExpiryText = DesktopUiTheme.CreateText(
                "ExpiryText",
                statusRow,
                theme,
                "TTL: --:--",
                10.5f,
                DesktopUiTheme.AccentAmber,
                TextAlignmentOptions.MidlineRight,
                FontStyles.Bold,
                tabularNumerals: true);
            view.LanSyncExpiryText.gameObject.AddComponent<LayoutElement>().preferredWidth = 84f;

            // Centered white quiet-zone card hosting the sharp Point-filtered QR RawImage
            var qrRowGo = new GameObject("QrCenterRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            qrRowGo.transform.SetParent(rt, false);
            var qrRowLe = qrRowGo.GetComponent<LayoutElement>();
            qrRowLe.preferredHeight = 200f;
            qrRowLe.minHeight = 200f;
            var qrRowHlg = qrRowGo.GetComponent<HorizontalLayoutGroup>();
            qrRowHlg.childAlignment = TextAnchor.MiddleCenter;
            qrRowHlg.childForceExpandWidth = false;
            qrRowHlg.childForceExpandHeight = false;
            qrRowHlg.childControlWidth = true;
            qrRowHlg.childControlHeight = true;

            Image qrCard = DesktopUiTheme.CreatePanel(
                "LanSyncQrCard",
                qrRowGo.transform,
                theme.RoundedPanelSprite,
                Color.white,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            var cardLe = qrCard.gameObject.AddComponent<LayoutElement>();
            cardLe.preferredWidth = 196f;
            cardLe.preferredHeight = 196f;
            view.LanSyncQrCardRoot = qrCard.gameObject;

            var qrRawGo = new GameObject("LanSyncQrRawImage", typeof(RectTransform), typeof(RawImage));
            qrRawGo.transform.SetParent(qrCard.transform, false);
            RectTransform qrRawRt = qrRawGo.GetComponent<RectTransform>();
            qrRawRt.anchorMin = new Vector2(0.5f, 0.5f);
            qrRawRt.anchorMax = new Vector2(0.5f, 0.5f);
            qrRawRt.pivot = new Vector2(0.5f, 0.5f);
            qrRawRt.sizeDelta = new Vector2(176f, 176f);
            view.LanSyncQrRawImage = qrRawGo.GetComponent<RawImage>();
            view.LanSyncQrRawImage.color = Color.white;
            view.LanSyncQrRawImage.raycastTarget = false;

            DesktopUiTheme.CreateText(
                "UriHeader",
                rt,
                theme,
                "Pairing URI (miyuki-sync://v2)",
                10f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);

            RectTransform uriRow = DesktopUiTheme.CreateRow("UriRow", rt, 6f, 28f);
            view.LanSyncUriInput = DesktopUiTheme.CreateInputField("LanSyncUriInput", uriRow, theme, "Start QR session to generate pairing URI...", 10f, false, 28f);
            view.LanSyncUriInput.readOnly = true;
            view.LanSyncCopyUriButton = DesktopUiTheme.CreateButton("CopyUriBtn", uriRow, theme, "Copy", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10.5f, 58f, 28f, true, out _);

            RectTransform actionRow = DesktopUiTheme.CreateRow("ActionRow", rt, 6f, 28f);
            view.LanSyncStartRefreshButton = DesktopUiTheme.CreateButton(
                "StartRefreshQrBtn",
                actionRow,
                theme,
                "Start QR Session",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald,
                11f,
                null,
                28f,
                true,
                out view.LanSyncStartRefreshLabel);
            view.LanSyncStartRefreshButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.LanSyncStopButton = DesktopUiTheme.CreateButton("StopQrBtn", actionRow, theme, "Stop", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 11f, 76f, 28f, true, out _);

            view.LanSyncSummaryText = DesktopUiTheme.CreateText(
                "SummaryText",
                rt,
                theme,
                "Synced: 0 memories, 0 chat msgs, 0 focus days\nAES-256-CBC + HMAC-SHA256 • Private LAN Only",
                10f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                FontStyles.Normal,
                wrap: true);
            view.LanSyncSummaryText.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            view.LanSyncModalRoot = modal.gameObject;
            view.LanSyncModalRect = rt;
        }

        internal static void BuildDanceStudioModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                "DanceStudioModal",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 7f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 10f);
            rt.sizeDelta = new Vector2(404f, 456f);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 5f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 4f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "Title",
                header,
                theme,
                "Custom Dance Studio",
                13f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.DanceStudioBpmDownButton = DesktopUiTheme.CreateButton("BpmDownBtn", header, theme, "-", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 22f, 22f, true, out _);
            view.DanceStudioBpmLabel = DesktopUiTheme.CreateText("BpmLabel", header, theme, "120 BPM", 10.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
            view.DanceStudioBpmLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 64f;
            view.DanceStudioBpmUpButton = DesktopUiTheme.CreateButton("BpmUpBtn", header, theme, "+", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 22f, 22f, true, out _);
            view.DanceStudioCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            RectTransform promptRow = DesktopUiTheme.CreateRow("PromptRow", rt, 6f, 28f);
            view.DanceStudioPromptInput = DesktopUiTheme.CreateInputField("DancePromptInput", promptRow, theme, "e.g. sparkling crystal idol spin", 10.5f, false, 28f);
            view.DanceStudioGenerateButton = DesktopUiTheme.CreateButton("GenerateBtn", promptRow, theme, "Generate", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 72f, 28f, true, out _);

            view.DanceStudioStatusText = DesktopUiTheme.CreateText(
                "StatusText",
                rt,
                theme,
                "Select a move brush & tap beats, or generate from text.",
                10f,
                DesktopUiTheme.AccentEmerald,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Normal,
                wrap: false);
            view.DanceStudioStatusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            DesktopUiTheme.CreateText("BrushHeader", rt, theme, "Move Brushes", 10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
                .gameObject.AddComponent<LayoutElement>().preferredHeight = 15f;

            view.DanceStudioBrushButtons.Clear();
            IReadOnlyList<ChoreographyMoveDefinition> moves = ChoreographyMoveCatalog.Moves;
            RectTransform brushRow1 = DesktopUiTheme.CreateRow("BrushRow1", rt, 4f, 24f);
            RectTransform brushRow2 = DesktopUiTheme.CreateRow("BrushRow2", rt, 4f, 24f);
            for (int i = 0; i < moves.Count; i++)
            {
                ChoreographyMoveDefinition def = moves[i];
                RectTransform targetRow = i < 5 ? brushRow1 : brushRow2;
                Color tint = ColorUtility.TryParseHtmlString(def.ColorHex, out Color parsedCol)
                    ? parsedCol
                    : DesktopUiTheme.AccentCyan;
                Button brushBtn = DesktopUiTheme.CreateButton(
                    $"Brush_{def.Id}",
                    targetRow,
                    theme,
                    def.ShortLabel,
                    i == 0 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    tint,
                    10f,
                    null,
                    24f,
                    true,
                    out _);
                brushBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                view.DanceStudioBrushButtons[def.Id] = brushBtn;
            }

            DesktopUiTheme.CreateText("GridHeader", rt, theme, "4x4 Beat Grid (16 Beats)", 10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
                .gameObject.AddComponent<LayoutElement>().preferredHeight = 15f;

            var gridGo = new GameObject("BeatGrid", typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
            gridGo.transform.SetParent(rt, false);
            var gridLe = gridGo.GetComponent<LayoutElement>();
            gridLe.preferredHeight = 204f;
            gridLe.minHeight = 204f;
            var glg = gridGo.GetComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(90f, 46f);
            glg.spacing = new Vector2(6f, 6f);
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 4;
            glg.childAlignment = TextAnchor.UpperCenter;

            view.DanceStudioBeatButtons.Clear();
            view.DanceStudioBeatLabels.Clear();
            for (int beat = 0; beat < 16; beat++)
            {
                ChoreographyMoveDefinition initialMove = moves[beat % moves.Count];
                Button cellBtn = DesktopUiTheme.CreateButton(
                    $"BeatCell_{beat}",
                    gridGo.transform,
                    theme,
                    $"{beat + 1}\n{initialMove.ShortLabel}",
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextPrimary,
                    10f,
                    null,
                    null,
                    false,
                    out TextMeshProUGUI cellLabel);
                cellLabel.alignment = TextAlignmentOptions.Center;
                cellLabel.textWrappingMode = TextWrappingModes.NoWrap;
                view.DanceStudioBeatButtons.Add(cellBtn);
                view.DanceStudioBeatLabels.Add(cellLabel);
            }

            RectTransform footerRow = DesktopUiTheme.CreateRow("FooterRow", rt, 5f, 28f);
            view.DanceStudioPlayButton = DesktopUiTheme.CreateButton("PlayGridBtn", footerRow, theme, "Play Grid", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10.5f, null, 28f, true, out _);
            view.DanceStudioPlayButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.DanceStudioSaveButton = DesktopUiTheme.CreateButton("SaveChoreoBtn", footerRow, theme, "Save .choreo", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 86f, 28f, true, out _);
            view.DanceStudioMixamoImportButton = DesktopUiTheme.CreateButton("MixamoImportBtn", footerRow, theme, "+ Mixamo .fbx", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 10f, 94f, 28f, true, out _);
            view.DanceStudioExitDanceButton = DesktopUiTheme.CreateButton("ExitDanceBtn", footerRow, theme, "Exit Dance", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 70f, 28f, true, out _);

            view.DanceStudioModalRoot = modal.gameObject;
            view.DanceStudioModalRect = rt;
        }

        internal static void BuildImportCalibrationModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                "ImportCalibrationModal",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f,
                blurRadius: 7f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 10f);
            rt.sizeDelta = new Vector2(404f, 456f);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "Title",
                header,
                theme,
                "Import Calibration Wizard",
                13f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ImportCalibCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            view.ImportCalibSummaryText = DesktopUiTheme.CreateText(
                "SummaryText",
                rt,
                theme,
                "Detected: AnimeToon • Height 1.65m • ARKit52: 0/52",
                10.5f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: true);
            view.ImportCalibSummaryText.gameObject.AddComponent<LayoutElement>().preferredHeight = 30f;

            view.ImportCalibSeatSlider = DesktopUiTheme.CreateLabeledSlider(
                "ImportCalibSeatSlider",
                rt,
                theme,
                "Seat Height (m)",
                AvatarCalibrationProfile.MinSeatHeightOffsetMeters,
                AvatarCalibrationProfile.MaxSeatHeightOffsetMeters,
                0f,
                out view.ImportCalibSeatValueText,
                DesktopUiTheme.AccentCyan);

            view.ImportCalibEyeSlider = DesktopUiTheme.CreateLabeledSlider(
                "ImportCalibEyeSlider",
                rt,
                theme,
                "Eye Level (m)",
                AvatarCalibrationProfile.MinEyeLevelOffsetMeters,
                AvatarCalibrationProfile.MaxEyeLevelOffsetMeters,
                0f,
                out view.ImportCalibEyeValueText,
                DesktopUiTheme.AccentRose);

            view.ImportCalibGripSlider = DesktopUiTheme.CreateLabeledSlider(
                "ImportCalibGripSlider",
                rt,
                theme,
                "Teacup Grip (m)",
                AvatarCalibrationProfile.MinTeacupGripOffsetMeters,
                AvatarCalibrationProfile.MaxTeacupGripOffsetMeters,
                0f,
                out view.ImportCalibGripValueText,
                DesktopUiTheme.AccentEmerald);

            RectTransform styleRow = DesktopUiTheme.CreateRow("StyleRow", rt, 6f, 28f);
            TextMeshProUGUI styleHdr = DesktopUiTheme.CreateText("StyleHdr", styleRow, theme, "Render Style", 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            styleHdr.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ImportCalibRenderStyleButton = DesktopUiTheme.CreateButton(
                "ImportCalibStyleBtn",
                styleRow,
                theme,
                "Auto",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan,
                10.5f,
                182f,
                26f,
                true,
                out view.ImportCalibRenderStyleLabel);

            RectTransform voiceRow = DesktopUiTheme.CreateRow("VoiceRow", rt, 6f, 28f);
            view.ImportCalibVoicePresetButton = DesktopUiTheme.CreateButton(
                "ImportCalibVoiceBtn",
                voiceRow,
                theme,
                "Voice: Miyuki Graceful",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary,
                10.5f,
                null,
                26f,
                true,
                out view.ImportCalibVoicePresetLabel);
            view.ImportCalibVoicePresetButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ImportCalibVoiceTestButton = DesktopUiTheme.CreateButton(
                "ImportCalibVoiceTestBtn",
                voiceRow,
                theme,
                "Voice Test",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald,
                10.5f,
                84f,
                26f,
                true,
                out _);

            var spacer = DesktopUiTheme.CreateRect("Spacer", rt);
            spacer.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            RectTransform actionRow = DesktopUiTheme.CreateRow("ActionRow", rt, 6f, 30f);
            view.ImportCalibAutoDetectButton = DesktopUiTheme.CreateButton(
                "ImportCalibAutoDetectBtn",
                actionRow,
                theme,
                "Auto-Detect",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                10.5f,
                null,
                28f,
                true,
                out _);
            view.ImportCalibAutoDetectButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ImportCalibResetButton = DesktopUiTheme.CreateButton(
                "ImportCalibResetBtn",
                actionRow,
                theme,
                "Reset",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber,
                10.5f,
                74f,
                28f,
                true,
                out _);
            view.ImportCalibSaveCloseButton = DesktopUiTheme.CreateButton(
                "ImportCalibSaveBtn",
                actionRow,
                theme,
                "Save & Close",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald,
                10.5f,
                108f,
                28f,
                true,
                out _);

            view.ImportCalibrationModalRoot = modal.gameObject;
            view.ImportCalibrationModalRect = rt;
        }
    }
}

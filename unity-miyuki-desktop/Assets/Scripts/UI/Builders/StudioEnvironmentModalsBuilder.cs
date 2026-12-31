using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Builds Studio right-docked modals for Schedule &amp; Weekly Focus Heatmap,
    /// Environment &amp; Desk Personalization, and Music Playlist &amp; Soundscape.
    /// </summary>
    internal static class StudioEnvironmentModalsBuilder
    {
        /// <summary>
        /// Builds the Schedule, Focus Heatmap, Calendar, and To-Do modal.
        /// </summary>
        internal static void BuildScheduleModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "ScheduleTodoModal", 404f, 456f, 8f, 6f, out GameObject rootGo);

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

            view.ScheduleModalRoot = rootGo;
            view.ScheduleModalRect = rt;
        }

        /// <summary>
        /// Builds the Environment, Desk Personalization Slots, and Ambient Soundscape modal.
        /// </summary>
        internal static void BuildEnvironmentModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "EnvironmentModal", 404f, 536f, 4f, 6f, out GameObject rootGo);

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Environment & Soundscape", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.EnvCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("EnvScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform content);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var contentVlg = content.GetComponent<VerticalLayoutGroup>();
            if (contentVlg != null) contentVlg.spacing = 4f;

            DesktopUiTheme.CreateText("PeriodHdr", content, theme, "Work Period (Time-of-Day)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonGrid(content, theme, new[]
            {
                ("Morning", "Morning"), ("Noon", "Noon"), ("Sunset", "Sunset"),
                ("Night", "Night"), ("Auto", "Auto")
            }, 3, DesktopUiTheme.TextPrimary, view.EnvWorkPeriodButtons);

            DesktopUiTheme.CreateText("WeatherHdr", content, theme, "Weather VFX", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonGrid(content, theme, new[]
            {
                ("Clear", "Clear"), ("Light Rain", "Light Rain"), ("Snowflakes", "Snowflakes"),
                ("Cherry Blossoms", "Cherry Blossoms"), ("Shooting Stars", "Shooting Stars"), ("Fireworks", "Fireworks")
            }, 3, DesktopUiTheme.TextPrimary, view.EnvWeatherButtons);

            view.VisualLabView = view.VisualLabView ?? new VisualLabUiView();
            StudioMoodWeatherBuilder.BuildMoodWeatherCard(content, theme, view.VisualLabView.MoodWeatherView);
            StudioFlowGuardianBuilder.BuildFlowGuardianCard(content, theme, view);
            StudioRealityLockBuilder.BuildRealityLockCard(content, theme, view);

            DesktopUiTheme.CreateText("BackdropHdr", content, theme, "Backdrop Preset", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonGrid(content, theme, new[]
            {
                ("Cozy Study Desk", "Cozy Study Desk"),
                ("Anime Room", "Anime Room"),
                ("Studio Stage", "Studio Stage")
            }, 3, DesktopUiTheme.TextPrimary, view.EnvBackdropButtons);

            DesktopUiTheme.CreateText("RoomStagesHdr", content, theme, "3D Room Stages", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonGrid(content, theme, new[]
            {
                ("Modern Loft", "Modern Loft"),
                ("Cafe Window", "Cafe Window"),
                ("Night Balcony", "Night Balcony"),
                ("Gaussian Splat Room", "Gaussian Splat Room")
            }, 2, DesktopUiTheme.TextPrimary, view.EnvRoomStageButtons);

            view.EnvRoomRealismSlider = DesktopUiTheme.CreateLabeledSlider("EnvRoomRealismSlider", content, theme, "Room Realism Blend", 0f, 1f, 0f, out view.EnvRoomRealismValueText, DesktopUiTheme.AccentRose);
            StudioRelease30DBuilder.BuildGaussianSplatRoomSection(content, theme, view);

            DesktopUiTheme.CreateText("ActivityHdr", content, theme, "Miyuki Activity", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonGrid(content, theme, new[]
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

            view.EnvironmentModalRoot = rootGo;
            view.EnvironmentModalRect = rt;
        }

        /// <summary>
        /// Builds the Lo-Fi &amp; Local Playlist modal.
        /// </summary>
        internal static void BuildPlaylistModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "PlaylistModal", 396f, 616f, 8f, 5f, out GameObject rootGo);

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
            LayoutElement volLe = view.PlaylistVolumeSlider.transform.parent?.GetComponent<LayoutElement>();
            if (volLe != null) volLe.flexibleHeight = 0f;
            StudioRelease30DBuilder.BuildSingingKaraokeCard(rt, theme, view);
            StudioSleepSanctuaryBuilder.BuildSleepSanctuaryCard(rt, theme, view);

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("PlaylistScroll", rt, theme, DesktopUiTheme.InputBg, out view.PlaylistTracksContent);
            LayoutElement scrollLe = scroll.gameObject.AddComponent<LayoutElement>();
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 84f;

            view.PlaylistModalRoot = rootGo;
            view.PlaylistModalRect = rt;
        }
    }
}

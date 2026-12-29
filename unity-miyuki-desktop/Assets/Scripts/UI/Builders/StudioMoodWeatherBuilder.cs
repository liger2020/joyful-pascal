using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Builds the Round 1 (#42 / C14) Emotional Context-Aware Living Stage ("Mood Weather Engine")
    /// card inside the Environment &amp; Soundscape modal.
    /// </summary>
    internal static class StudioMoodWeatherBuilder
    {
        internal static void BuildMoodWeatherCard(Transform parent, DesktopUiThemeResources theme, MoodWeatherUiView mwView)
        {
            if (parent == null || theme == null || mwView == null) return;

            Image card = DesktopUiTheme.CreatePanel(
                "MoodWeatherEngineCard",
                parent,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            mwView.CardRoot = card.gameObject;

            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            TextMeshProUGUI hdr = DesktopUiTheme.CreateText(
                "MoodWeatherHdr",
                card.transform,
                theme,
                "Mood Weather Engine (Opt-In • 5m Hysteresis)",
                10.5f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            hdr.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            RectTransform toggleRow = DesktopUiTheme.CreateRow("MoodWeatherToggleRow", card.transform, 4f, 24f);
            mwView.AutoToggleButton = DesktopUiTheme.CreateButton(
                "MoodWeatherAutoBtn",
                toggleRow,
                theme,
                "Auto Mood: Off",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary,
                9.5f,
                null,
                24f,
                true,
                out mwView.AutoToggleLabel);
            mwView.AutoToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            mwView.LockStageButton = DesktopUiTheme.CreateButton(
                "MoodWeatherLockBtn",
                toggleRow,
                theme,
                "Stage: Unlocked",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald,
                9.5f,
                null,
                24f,
                true,
                out mwView.LockStageLabel);
            mwView.LockStageButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            mwView.AtmosphereButtons.Clear();
            UiBuilderPrimitives.AddButtonGrid(card.transform, theme, new[]
            {
                ("Serene", "SereneClear"),
                ("Indigo Rain", "IndigoRainFocus"),
                ("Sakura", "GoldenSakuraFinish"),
                ("Starlit", "StarlitQuietNight"),
                ("Crisp Snow", "CrispSnowCalm"),
                ("Warm Hearth", "WarmHearthUnwind")
            }, 3, DesktopUiTheme.TextPrimary, mwView.AtmosphereButtons);

            mwView.IntensitySlider = DesktopUiTheme.CreateLabeledSlider(
                "MoodWeatherIntensitySlider",
                card.transform,
                theme,
                "Atmosphere Intensity",
                0f,
                1f,
                0.75f,
                out mwView.IntensityValueText,
                DesktopUiTheme.AccentCyan);

            mwView.ReasonText = DesktopUiTheme.CreateText(
                "MoodWeatherReasonText",
                card.transform,
                theme,
                "Stage Reason: Manual stage control (Auto Mood Weather off)",
                9.5f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Normal);
            mwView.ReasonText.textWrappingMode = TextWrappingModes.Normal;
            mwView.ReasonText.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;
        }
    }
}

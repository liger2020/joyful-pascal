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

            Image card = UiBuilderPrimitives.CreateFeatureCard(
                "MoodWeatherEngineCard", parent, theme, DesktopUiTheme.BorderCyan);
            mwView.CardRoot = card.gameObject;
            Transform root = card.transform;

            UiBuilderPrimitives.CreateSectionHeader(
                "MoodWeatherHdr", root, theme, "Mood Weather Engine (Opt-In • 5m Hysteresis)",
                DesktopUiTheme.AccentCyan, 10.5f, preferredHeight: 16f);

            RectTransform toggleRow = DesktopUiTheme.CreateRow("MoodWeatherToggleRow", root, 4f, 24f);
            mwView.AutoToggleButton = UiBuilderPrimitives.CreateFlexButton(
                "MoodWeatherAutoBtn", toggleRow, theme, "Auto Mood: Off",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.5f, 24f, out mwView.AutoToggleLabel);
            mwView.LockStageButton = UiBuilderPrimitives.CreateFlexButton(
                "MoodWeatherLockBtn", toggleRow, theme, "Stage: Unlocked",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.5f, 24f, out mwView.LockStageLabel);

            mwView.AtmosphereButtons.Clear();
            UiBuilderPrimitives.AddButtonGrid(root, theme, new[]
            {
                ("Serene", "SereneClear"),
                ("Indigo Rain", "IndigoRainFocus"),
                ("Sakura", "GoldenSakuraFinish"),
                ("Starlit", "StarlitQuietNight"),
                ("Crisp Snow", "CrispSnowCalm"),
                ("Warm Hearth", "WarmHearthUnwind")
            }, 3, DesktopUiTheme.TextPrimary, mwView.AtmosphereButtons);

            mwView.IntensitySlider = DesktopUiTheme.CreateLabeledSlider(
                "MoodWeatherIntensitySlider", root, theme, "Atmosphere Intensity",
                0f, 1f, 0.75f, out mwView.IntensityValueText, DesktopUiTheme.AccentCyan);

            mwView.ReasonText = UiBuilderPrimitives.CreateWrappedText(
                "MoodWeatherReasonText", root, theme,
                "Stage Reason: Manual stage control (Auto Mood Weather off)", 9.5f, DesktopUiTheme.TextMuted);
            UiBuilderPrimitives.GetOrAddLayoutElement(mwView.ReasonText.gameObject).preferredHeight = 24f;
        }
    }
}

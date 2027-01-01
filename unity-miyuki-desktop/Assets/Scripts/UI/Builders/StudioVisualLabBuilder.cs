using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Builds the collapsible Live Dual-Style Shader Lab (U4) section inside Settings -> Avatar.
    /// </summary>
    internal static class StudioVisualLabBuilder
    {
        public static void BuildVisualLabSection(RectTransform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            var lab = view.VisualLabView ?? new VisualLabUiView();
            view.VisualLabView = lab;

            CollapsibleFeatureCardRefs card = UiBuilderPrimitives.CreateCollapsibleFeatureCard(
                parent, theme,
                cardName: "VisualLabSectionCard",
                accentColor: DesktopUiTheme.AccentCyan,
                headerRowName: "VisualLabHeaderRow",
                headerName: "VisualLabTitle",
                headerTitle: "Live Dual-Style Shader Lab",
                toggleBtnName: "VisualLabToggleBtn",
                statusName: "VisualLabSdfBadge",
                initialStatus: "SDF: Default • Preset: Miyuki Calibrated",
                bodyName: "VisualLabBody",
                toggleLabel: "Open",
                borderColor: DesktopUiTheme.BorderCyan,
                toggleBgColor: DesktopUiTheme.ButtonActiveBg,
                statusColor: DesktopUiTheme.TextMuted,
                cardSpacing: 5f,
                padH: 8,
                padV: 7,
                headerRowSpacing: 6f,
                headerRowHeight: 24f,
                titleFontSize: 11f,
                toggleFontSize: 10f,
                toggleWidth: 56f,
                toggleHeight: 22f,
                togglePill: false,
                statusFontSize: 10f,
                statusStyle: FontStyles.Normal,
                statusWrap: false,
                bodySpacing: 5f,
                bodyTopPad: 2,
                truncateHeader: false);

            lab.SectionRoot = card.CardRoot;
            lab.ToggleBodyButton = card.ToggleButton;
            lab.ToggleBodyLabel = card.ToggleLabel;
            lab.SdfBadgeText = card.StatusText;
            lab.BodyRoot = card.BodyRoot;
            RectTransform body = card.BodyRect;

            RectTransform topActions = DesktopUiTheme.CreateRow("VisualLabTopActions", body, 5f, 24f);
            lab.StyleToggleButton = UiBuilderPrimitives.CreateFlexButton(
                "VisualLabStyleBtn", topActions, theme, "Style: Auto",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 24f, out lab.StyleToggleLabel, pill: false);
            lab.RebakeSdfButton = DesktopUiTheme.CreateButton(
                "VisualLabRebakeSdfBtn", topActions, theme, "Re-Bake SDF",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 84f, 24f, false, out _);
            lab.ResetButton = DesktopUiTheme.CreateButton(
                "VisualLabResetBtn", topActions, theme, "Reset",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 10f, 54f, 24f, false, out _);

            UiBuilderPrimitives.CreateSectionHeader("VisualLabPresetsHdr", body, theme, "Look-Dev Presets", DesktopUiTheme.AccentRose, 10f);
            UiBuilderPrimitives.AddButtonRows(body, theme, new[]
            {
                ("Calibrated", LookDevShaderLabPresetCatalog.PresetMiyukiCalibrated),
                ("Cel Crisp", LookDevShaderLabPresetCatalog.PresetCelCrisp),
                ("Porcelain", LookDevShaderLabPresetCatalog.PresetPorcelainEditorial),
                ("Warm Gold", LookDevShaderLabPresetCatalog.PresetWarmGolden),
                ("Midnight", LookDevShaderLabPresetCatalog.PresetMidnightNeon)
            }, 3, DesktopUiTheme.TextPrimary, lab.PresetButtons);

            lab.SdfSoftnessSlider = DesktopUiTheme.CreateLabeledSlider("LabSdfSoftnessSlider", body, theme, "SDF Softness", LookDevShaderLabPresetCatalog.MinSdfSoftness, LookDevShaderLabPresetCatalog.MaxSdfSoftness, 0.030f, out lab.SdfSoftnessValueText, DesktopUiTheme.AccentCyan);
            lab.CoralSssSlider = DesktopUiTheme.CreateLabeledSlider("LabCoralSssSlider", body, theme, "Anime Coral SSS", LookDevShaderLabPresetCatalog.MinCoralSssStrength, LookDevShaderLabPresetCatalog.MaxCoralSssStrength, 0.40f, out lab.CoralSssValueText, DesktopUiTheme.AccentRose);
            lab.PbrSkinSssSlider = DesktopUiTheme.CreateLabeledSlider("LabPbrSkinSssSlider", body, theme, "PBR Skin SSS", LookDevShaderLabPresetCatalog.MinPbrSkinSssStrength, LookDevShaderLabPresetCatalog.MaxPbrSkinSssStrength, 0.44f, out lab.PbrSkinSssValueText, DesktopUiTheme.AccentRose);
            lab.RimScaleSlider = DesktopUiTheme.CreateLabeledSlider("LabRimScaleSlider", body, theme, "Rim Scale", LookDevShaderLabPresetCatalog.MinRimIntensityScale, LookDevShaderLabPresetCatalog.MaxRimIntensityScale, 1.00f, out lab.RimScaleValueText, DesktopUiTheme.AccentCyan);
            lab.OutlineScaleSlider = DesktopUiTheme.CreateLabeledSlider("LabOutlineScaleSlider", body, theme, "Outline Width", LookDevShaderLabPresetCatalog.MinOutlineWidthScale, LookDevShaderLabPresetCatalog.MaxOutlineWidthScale, 1.00f, out lab.OutlineScaleValueText, DesktopUiTheme.AccentEmerald);
            lab.HairAnisoSlider = DesktopUiTheme.CreateLabeledSlider("LabHairAnisoSlider", body, theme, "Hair Aniso / Ring", LookDevShaderLabPresetCatalog.MinHairAnisoStrength, LookDevShaderLabPresetCatalog.MaxHairAnisoStrength, 1.00f, out lab.HairAnisoValueText, DesktopUiTheme.AccentCyan);
            lab.MicroCreaseSlider = DesktopUiTheme.CreateLabeledSlider("LabMicroCreaseSlider", body, theme, "Micro-Crease", LookDevShaderLabPresetCatalog.MinMicroCreaseStrength, LookDevShaderLabPresetCatalog.MaxMicroCreaseStrength, 0.45f, out lab.MicroCreaseValueText, DesktopUiTheme.AccentAmber);
            lab.TearMeniscusSlider = DesktopUiTheme.CreateLabeledSlider("LabTearMeniscusSlider", body, theme, "Tear Meniscus", LookDevShaderLabPresetCatalog.MinTearMeniscusBoost, LookDevShaderLabPresetCatalog.MaxTearMeniscusBoost, 0.35f, out lab.TearMeniscusValueText, DesktopUiTheme.AccentCyan);
            lab.BlushBoostSlider = DesktopUiTheme.CreateLabeledSlider("LabBlushBoostSlider", body, theme, "Blush Boost", LookDevShaderLabPresetCatalog.MinBlushBoost, LookDevShaderLabPresetCatalog.MaxBlushBoost, 0.25f, out lab.BlushBoostValueText, DesktopUiTheme.AccentRose);

            lab.StatusText = UiBuilderPrimitives.CreateWrappedText(
                "VisualLabStatusText", body, theme, "Non-destructive overlay • Studio Baseline preserved", 9.5f, DesktopUiTheme.TextMuted);

            UiBuilderPrimitives.CreateSectionHeader("VisualLabLumenHdr", body, theme, "Lumen Mirror Light (SH3 + SSGI-Lite)", DesktopUiTheme.AccentCyan, 10f);
            UiBuilderPrimitives.AddButtonRows(body, theme, new[]
            {
                ("Auto", "Auto"),
                ("Ultra", "Ultra12Gb"),
                ("Balanced", "Balanced8Gb"),
                ("Compact", "Compact6Gb"),
                ("Off", "EcoOff")
            }, 3, DesktopUiTheme.TextPrimary, lab.LumenTierButtons);

            lab.LumenStatusText = UiBuilderPrimitives.CreateWrappedText(
                "VisualLabLumenStatus", body, theme, "Lumen Mirror: Auto", 9.5f, DesktopUiTheme.TextMuted);
        }
    }
}

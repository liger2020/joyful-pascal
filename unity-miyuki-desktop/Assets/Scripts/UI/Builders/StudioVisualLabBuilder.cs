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

            Image cardImg = DesktopUiTheme.CreatePanel(
                "VisualLabSectionCard",
                parent,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            RectTransform card = cardImg.rectTransform;
            VerticalLayoutGroup cardVlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            cardVlg.spacing = 5f;
            cardVlg.padding = new RectOffset(8, 8, 7, 7);
            cardVlg.childControlWidth = true;
            cardVlg.childControlHeight = true;
            cardVlg.childForceExpandWidth = true;
            cardVlg.childForceExpandHeight = false;
            lab.SectionRoot = card.gameObject;

            RectTransform headerRow = DesktopUiTheme.CreateRow("VisualLabHeaderRow", card, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "VisualLabTitle",
                headerRow,
                theme,
                "Live Dual-Style Shader Lab",
                11f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            lab.ToggleBodyButton = DesktopUiTheme.CreateButton(
                "VisualLabToggleBtn",
                headerRow,
                theme,
                "Open",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan,
                10f,
                56f,
                22f,
                false,
                out lab.ToggleBodyLabel);

            lab.SdfBadgeText = DesktopUiTheme.CreateText(
                "VisualLabSdfBadge",
                card,
                theme,
                "SDF: Default • Preset: Miyuki Calibrated",
                10f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft);

            RectTransform body = DesktopUiTheme.CreateColumn("VisualLabBody", card, 5f, new RectOffset(0, 0, 2, 0));
            lab.BodyRoot = body.gameObject;

            RectTransform topActions = DesktopUiTheme.CreateRow("VisualLabTopActions", body, 5f, 24f);
            lab.StyleToggleButton = DesktopUiTheme.CreateButton(
                "VisualLabStyleBtn",
                topActions,
                theme,
                "Style: Auto",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                10f,
                null,
                24f,
                false,
                out lab.StyleToggleLabel);
            lab.StyleToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            lab.RebakeSdfButton = DesktopUiTheme.CreateButton(
                "VisualLabRebakeSdfBtn",
                topActions,
                theme,
                "Re-Bake SDF",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald,
                10f,
                84f,
                24f,
                false,
                out _);

            lab.ResetButton = DesktopUiTheme.CreateButton(
                "VisualLabResetBtn",
                topActions,
                theme,
                "Reset",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber,
                10f,
                54f,
                24f,
                false,
                out _);

            DesktopUiTheme.CreateText(
                "VisualLabPresetsHdr",
                body,
                theme,
                "Look-Dev Presets",
                10f,
                DesktopUiTheme.AccentRose,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);

            UiBuilderPrimitives.AddButtonRows(
                body,
                theme,
                new[]
                {
                    ("Calibrated", LookDevShaderLabPresetCatalog.PresetMiyukiCalibrated),
                    ("Cel Crisp", LookDevShaderLabPresetCatalog.PresetCelCrisp),
                    ("Porcelain", LookDevShaderLabPresetCatalog.PresetPorcelainEditorial),
                    ("Warm Gold", LookDevShaderLabPresetCatalog.PresetWarmGolden),
                    ("Midnight", LookDevShaderLabPresetCatalog.PresetMidnightNeon)
                },
                3,
                DesktopUiTheme.TextPrimary,
                lab.PresetButtons);

            lab.SdfSoftnessSlider = DesktopUiTheme.CreateLabeledSlider(
                "LabSdfSoftnessSlider",
                body,
                theme,
                "SDF Softness",
                LookDevShaderLabPresetCatalog.MinSdfSoftness,
                LookDevShaderLabPresetCatalog.MaxSdfSoftness,
                0.030f,
                out lab.SdfSoftnessValueText,
                DesktopUiTheme.AccentCyan);

            lab.CoralSssSlider = DesktopUiTheme.CreateLabeledSlider(
                "LabCoralSssSlider",
                body,
                theme,
                "Anime Coral SSS",
                LookDevShaderLabPresetCatalog.MinCoralSssStrength,
                LookDevShaderLabPresetCatalog.MaxCoralSssStrength,
                0.40f,
                out lab.CoralSssValueText,
                DesktopUiTheme.AccentRose);

            lab.PbrSkinSssSlider = DesktopUiTheme.CreateLabeledSlider(
                "LabPbrSkinSssSlider",
                body,
                theme,
                "PBR Skin SSS",
                LookDevShaderLabPresetCatalog.MinPbrSkinSssStrength,
                LookDevShaderLabPresetCatalog.MaxPbrSkinSssStrength,
                0.44f,
                out lab.PbrSkinSssValueText,
                DesktopUiTheme.AccentRose);

            lab.RimScaleSlider = DesktopUiTheme.CreateLabeledSlider(
                "LabRimScaleSlider",
                body,
                theme,
                "Rim Scale",
                LookDevShaderLabPresetCatalog.MinRimIntensityScale,
                LookDevShaderLabPresetCatalog.MaxRimIntensityScale,
                1.00f,
                out lab.RimScaleValueText,
                DesktopUiTheme.AccentCyan);

            lab.OutlineScaleSlider = DesktopUiTheme.CreateLabeledSlider(
                "LabOutlineScaleSlider",
                body,
                theme,
                "Outline Width",
                LookDevShaderLabPresetCatalog.MinOutlineWidthScale,
                LookDevShaderLabPresetCatalog.MaxOutlineWidthScale,
                1.00f,
                out lab.OutlineScaleValueText,
                DesktopUiTheme.AccentEmerald);

            lab.HairAnisoSlider = DesktopUiTheme.CreateLabeledSlider(
                "LabHairAnisoSlider",
                body,
                theme,
                "Hair Aniso / Ring",
                LookDevShaderLabPresetCatalog.MinHairAnisoStrength,
                LookDevShaderLabPresetCatalog.MaxHairAnisoStrength,
                1.00f,
                out lab.HairAnisoValueText,
                DesktopUiTheme.AccentCyan);

            lab.MicroCreaseSlider = DesktopUiTheme.CreateLabeledSlider(
                "LabMicroCreaseSlider",
                body,
                theme,
                "Micro-Crease",
                LookDevShaderLabPresetCatalog.MinMicroCreaseStrength,
                LookDevShaderLabPresetCatalog.MaxMicroCreaseStrength,
                0.45f,
                out lab.MicroCreaseValueText,
                DesktopUiTheme.AccentAmber);

            lab.TearMeniscusSlider = DesktopUiTheme.CreateLabeledSlider(
                "LabTearMeniscusSlider",
                body,
                theme,
                "Tear Meniscus",
                LookDevShaderLabPresetCatalog.MinTearMeniscusBoost,
                LookDevShaderLabPresetCatalog.MaxTearMeniscusBoost,
                0.35f,
                out lab.TearMeniscusValueText,
                DesktopUiTheme.AccentCyan);

            lab.BlushBoostSlider = DesktopUiTheme.CreateLabeledSlider(
                "LabBlushBoostSlider",
                body,
                theme,
                "Blush Boost",
                LookDevShaderLabPresetCatalog.MinBlushBoost,
                LookDevShaderLabPresetCatalog.MaxBlushBoost,
                0.25f,
                out lab.BlushBoostValueText,
                DesktopUiTheme.AccentRose);

            lab.StatusText = DesktopUiTheme.CreateText(
                "VisualLabStatusText",
                body,
                theme,
                "Non-destructive overlay • Studio Baseline preserved",
                9.5f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);

            DesktopUiTheme.CreateText(
                "VisualLabLumenHdr",
                body,
                theme,
                "Lumen Mirror Light (SH3 + SSGI-Lite)",
                10f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);

            UiBuilderPrimitives.AddButtonRows(
                body,
                theme,
                new[]
                {
                    ("Auto", "Auto"),
                    ("Ultra", "Ultra12Gb"),
                    ("Balanced", "Balanced8Gb"),
                    ("Compact", "Compact6Gb"),
                    ("Off", "EcoOff")
                },
                3,
                DesktopUiTheme.TextPrimary,
                lab.LumenTierButtons);

            lab.LumenStatusText = DesktopUiTheme.CreateText(
                "VisualLabLumenStatus",
                body,
                theme,
                "Lumen Mirror: Auto",
                9.5f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);

            body.gameObject.SetActive(false);
        }
    }
}

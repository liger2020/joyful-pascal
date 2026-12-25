using System;
using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Holds uGUI references for the Wardrobe 2.0 Live Fabric Studio, Layered Modular Accessories,
    /// and SpringBone Desk/Chair Colliders section embedded inside the Wardrobe modal.
    /// </summary>
    public sealed class WardrobeStudioSubView
    {
        public ScrollRect MainScrollRect;
        public readonly Dictionary<string, Button> FabricPresetButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> PrimaryTintButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> AccentTintButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Button WeaveCycleButton;
        public TextMeshProUGUI WeaveCycleLabel;
        public Button ResetFabricButton;
        public Slider RoughnessSlider;
        public TextMeshProUGUI RoughnessValueText;
        public Slider SheenSlider;
        public TextMeshProUGUI SheenValueText;
        public Slider MetallicTrimSlider;
        public TextMeshProUGUI MetallicTrimValueText;
        public readonly Dictionary<WardrobeLayerSlot, Button> LayerCycleButtons = new Dictionary<WardrobeLayerSlot, Button>();
        public readonly Dictionary<WardrobeLayerSlot, TextMeshProUGUI> LayerCycleLabels = new Dictionary<WardrobeLayerSlot, TextMeshProUGUI>();
        public readonly Dictionary<WardrobeLayerSlot, Button> LayerImportGlbButtons = new Dictionary<WardrobeLayerSlot, Button>();
        public readonly Dictionary<WardrobeLayerSlot, Button> LayerClearButtons = new Dictionary<WardrobeLayerSlot, Button>();
        public Button DeskChairCollidersButton;
        public TextMeshProUGUI DeskChairCollidersLabel;
        public TextMeshProUGUI StudioStatusText;
    }

    /// <summary>
    /// Builds the Wardrobe 2.0 Live Fabric Studio, Modular Accessory Layers, and SpringBone
    /// Desk/Chair Colliders controls inside the Wardrobe modal scroll body.
    /// </summary>
    internal static class StudioWardrobe20Builder
    {
        internal static readonly (string label, string hex, Color swatch)[] PrimaryTintSwatches =
        {
            ("Pure", "#FFFFFF", new Color(0.96f, 0.97f, 1.00f, 1f)),
            ("Midnight", "#343B66", new Color(0.24f, 0.28f, 0.50f, 1f)),
            ("Sakura", "#F7C8DA", new Color(0.95f, 0.76f, 0.84f, 1f)),
            ("Frost", "#CFEFFF", new Color(0.78f, 0.92f, 1.00f, 1f)),
            ("Knit", "#E6CCB2", new Color(0.88f, 0.78f, 0.66f, 1f)),
            ("Cyber", "#293954", new Color(0.18f, 0.26f, 0.40f, 1f))
        };

        internal static readonly (string label, string hex, Color swatch)[] AccentTintSwatches =
        {
            ("Default", "#FFFFFF", new Color(0.95f, 0.96f, 0.98f, 1f)),
            ("Amethyst", "#B898E8", new Color(0.72f, 0.58f, 0.92f, 1f)),
            ("Gold", "#F5DC8E", new Color(0.96f, 0.85f, 0.52f, 1f)),
            ("Cyan", "#48F0FF", new Color(0.32f, 0.92f, 1.00f, 1f))
        };

        internal static WardrobeStudioSubView BuildWardrobe20Section(
            Transform parent,
            DesktopUiThemeResources theme,
            ScrollRect mainScroll)
        {
            var sub = new WardrobeStudioSubView
            {
                MainScrollRect = mainScroll
            };

            // 1. Live Fabric Studio Presets
            DesktopUiTheme.CreateText(
                "FabricStudioHdr",
                parent,
                theme,
                "Live Fabric Studio (Cloth & Trim — Skin/Eyes/Hair Protected)",
                10.5f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);

            UiBuilderPrimitives.AddButtonRows(parent, theme, new[]
            {
                ("Honor", "HonorAcademy"),
                ("Midnight Velvet", "MidnightVelvet"),
                ("Sakura Silk", "SakuraSilk"),
                ("Snowflake Satin", "SnowflakeSatin"),
                ("Cozy Knit", "CozyKnitWarm"),
                ("Cyber Neon", "CyberNeon")
            }, 3, DesktopUiTheme.TextPrimary, sub.FabricPresetButtons);

            // 2. Primary & Accent Tint Swatches
            RectTransform primaryRow = DesktopUiTheme.CreateRow("PrimaryTintRow", parent, 3f, 22f);
            TextMeshProUGUI primLbl = DesktopUiTheme.CreateText("PrimaryLbl", primaryRow, theme, "Cloth", 9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            primLbl.gameObject.AddComponent<LayoutElement>().preferredWidth = 36f;
            for (int i = 0; i < PrimaryTintSwatches.Length; i++)
            {
                var sw = PrimaryTintSwatches[i];
                Color labelCol = (sw.swatch.r + sw.swatch.g + sw.swatch.b) > 1.75f
                    ? new Color(0.10f, 0.14f, 0.22f, 1f)
                    : DesktopUiTheme.TextPrimary;
                Button b = DesktopUiTheme.CreateButton($"Prim_{sw.label}", primaryRow, theme, sw.label, sw.swatch, labelCol, 8.5f, null, 20f, true, out _);
                b.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                sub.PrimaryTintButtons[sw.hex] = b;
            }

            RectTransform accentRow = DesktopUiTheme.CreateRow("AccentTintRow", parent, 3f, 22f);
            TextMeshProUGUI accLbl = DesktopUiTheme.CreateText("AccentLbl", accentRow, theme, "Trim", 9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            accLbl.gameObject.AddComponent<LayoutElement>().preferredWidth = 36f;
            for (int i = 0; i < AccentTintSwatches.Length; i++)
            {
                var sw = AccentTintSwatches[i];
                Color labelCol = (sw.swatch.r + sw.swatch.g + sw.swatch.b) > 1.75f
                    ? new Color(0.10f, 0.14f, 0.22f, 1f)
                    : DesktopUiTheme.TextPrimary;
                Button b = DesktopUiTheme.CreateButton($"Acc_{sw.label}", accentRow, theme, sw.label, sw.swatch, labelCol, 8.8f, null, 20f, true, out _);
                b.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                sub.AccentTintButtons[sw.hex] = b;
            }

            // 3. Weave & Reset Row
            RectTransform weaveRow = DesktopUiTheme.CreateRow("WeaveResetRow", parent, 4f, 24f);
            sub.WeaveCycleButton = DesktopUiTheme.CreateButton("WeaveCycleBtn", weaveRow, theme, "Weave: Smooth", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, null, 23f, true, out sub.WeaveCycleLabel);
            sub.WeaveCycleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            sub.ResetFabricButton = DesktopUiTheme.CreateButton("ResetFabricBtn", weaveRow, theme, "Reset Fabric", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.5f, 88f, 23f, true, out _);

            // 4. Tactile Sliders
            sub.RoughnessSlider = DesktopUiTheme.CreateLabeledSlider("FabricRoughness", parent, theme, "Roughness", 0f, 1f, 0.72f, out sub.RoughnessValueText, DesktopUiTheme.AccentCyan);
            sub.SheenSlider = DesktopUiTheme.CreateLabeledSlider("FabricSheen", parent, theme, "Velvet / Satin Sheen", 0f, 1f, 0f, out sub.SheenValueText, DesktopUiTheme.AccentRose);
            sub.MetallicTrimSlider = DesktopUiTheme.CreateLabeledSlider("FabricMetallic", parent, theme, "Metallic Trim", 0f, 1f, 0f, out sub.MetallicTrimValueText, DesktopUiTheme.AccentAmber);

            // 5. Layered Modular Accessories (Procedural + Custom .glb)
            DesktopUiTheme.CreateText(
                "ModularLayersHdr",
                parent,
                theme,
                "Layered Modular Accessories (Procedural + .glb)",
                10.5f,
                DesktopUiTheme.AccentRose,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);

            WardrobeLayerSlot[] slots =
            {
                WardrobeLayerSlot.Eyewear,
                WardrobeLayerSlot.Headwear,
                WardrobeLayerSlot.Neckwear,
                WardrobeLayerSlot.Shoulders
            };

            for (int i = 0; i < slots.Length; i++)
            {
                WardrobeLayerSlot slot = slots[i];
                RectTransform row = DesktopUiTheme.CreateRow($"LayerRow_{slot}", parent, 4f, 24f);
                Button cycleBtn = DesktopUiTheme.CreateButton(
                    $"LayerCycle_{slot}",
                    row,
                    theme,
                    $"{slot}: None",
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextPrimary,
                    9.5f,
                    null,
                    23f,
                    true,
                    out TextMeshProUGUI cycleLbl);
                cycleBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                Button importBtn = DesktopUiTheme.CreateButton(
                    $"LayerImportGlb_{slot}",
                    row,
                    theme,
                    "+ .glb",
                    DesktopUiTheme.ButtonActiveBg,
                    DesktopUiTheme.AccentCyan,
                    9.2f,
                    48f,
                    23f,
                    true,
                    out _);

                Button clearBtn = DesktopUiTheme.CreateButton(
                    $"LayerClear_{slot}",
                    row,
                    theme,
                    "x",
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextMuted,
                    9.5f,
                    24f,
                    23f,
                    true,
                    out _);

                sub.LayerCycleButtons[slot] = cycleBtn;
                sub.LayerCycleLabels[slot] = cycleLbl;
                sub.LayerImportGlbButtons[slot] = importBtn;
                sub.LayerClearButtons[slot] = clearBtn;
            }

            // 6. Analytical Desk & Chair SpringBone Colliders Toggle + Live Diagnostics
            RectTransform colRow = DesktopUiTheme.CreateRow("DeskChairColliderRow", parent, 4f, 25f);
            sub.DeskChairCollidersButton = DesktopUiTheme.CreateButton(
                "DeskChairCollidersBtn",
                colRow,
                theme,
                "Desk & Chair SpringBone Colliders: On",
                DesktopUiTheme.ButtonSelectedBg,
                DesktopUiTheme.AccentEmerald,
                9.5f,
                null,
                24f,
                true,
                out sub.DeskChairCollidersLabel);
            sub.DeskChairCollidersButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            sub.StudioStatusText = DesktopUiTheme.CreateText(
                "Wardrobe20Status",
                parent,
                theme,
                "Fabric: HonorAcademy (Smooth) • 0 layers • Colliders On",
                9.5f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Normal,
                wrap: true);

            return sub;
        }
    }
}

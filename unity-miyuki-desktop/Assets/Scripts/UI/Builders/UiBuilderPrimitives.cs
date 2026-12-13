using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Shared uGUI + SDF TextMeshProUGUI layout primitives reused across Desktop and Studio UI builders.
    /// </summary>
    internal static class UiBuilderPrimitives
    {
        /// <summary>
        /// Builds a standard Settings-style horizontal integer stepper row (`label`, `-`, `value`, `+`).
        /// </summary>
        internal static void CreateStepperRow(
            Transform parent,
            DesktopUiThemeResources theme,
            string label,
            out Button minusBtn,
            out TextMeshProUGUI valueText,
            out Button plusBtn)
        {
            CreateStepperRowCore(
                parent,
                theme,
                $"Stepper_{label}",
                label,
                rowSpacing: 6f,
                rowHeight: 24f,
                labelFontSize: 11f,
                buttonFontSize: 12f,
                buttonWidth: 26f,
                buttonHeight: 24f,
                valueFontSize: 11f,
                valueWidth: 34f,
                out minusBtn,
                out valueText,
                out plusBtn);
        }

        /// <summary>
        /// Builds a compact inline stepper row used inside the Studio Pomodoro timer card.
        /// </summary>
        internal static void CreateInlineStepper(
            Transform parent,
            DesktopUiThemeResources theme,
            string label,
            out Button minusBtn,
            out TextMeshProUGUI valueText,
            out Button plusBtn)
        {
            CreateStepperRowCore(
                parent,
                theme,
                $"InlineStepper_{label}",
                label,
                rowSpacing: 4f,
                rowHeight: 22f,
                labelFontSize: 10f,
                buttonFontSize: 11f,
                buttonWidth: 24f,
                buttonHeight: 20f,
                valueFontSize: 10f,
                valueWidth: 28f,
                out minusBtn,
                out valueText,
                out plusBtn);
        }

        private static void CreateStepperRowCore(
            Transform parent,
            DesktopUiThemeResources theme,
            string rowName,
            string label,
            float rowSpacing,
            float rowHeight,
            float labelFontSize,
            float buttonFontSize,
            float buttonWidth,
            float buttonHeight,
            float valueFontSize,
            float valueWidth,
            out Button minusBtn,
            out TextMeshProUGUI valueText,
            out Button plusBtn)
        {
            RectTransform row = DesktopUiTheme.CreateRow(rowName, parent, rowSpacing, rowHeight);
            TextMeshProUGUI lbl = DesktopUiTheme.CreateText("Label", row, theme, label, labelFontSize, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            minusBtn = DesktopUiTheme.CreateButton("Minus", row, theme, "-", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, buttonFontSize, buttonWidth, buttonHeight, true, out _);
            valueText = DesktopUiTheme.CreateText("Val", row, theme, "25", valueFontSize, DesktopUiTheme.AccentCyan, TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
            valueText.gameObject.AddComponent<LayoutElement>().preferredWidth = valueWidth;
            plusBtn = DesktopUiTheme.CreateButton("Plus", row, theme, "+", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, buttonFontSize, buttonWidth, buttonHeight, true, out _);
        }

        /// <summary>
        /// Populates a multi-row grid of equal-width string-keyed buttons.
        /// </summary>
        internal static void AddButtonRows(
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
                    currentRow = DesktopUiTheme.CreateRow($"Row_{i}", parent, 4f, 24f);
                }

                (string label, string key) = items[i];
                Button btn = DesktopUiTheme.CreateButton($"Btn_{key}", currentRow, theme, label, DesktopUiTheme.ButtonBg, textColor, 10f, null, 24f, false, out _);
                btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                targetDict[key] = btn;
            }
        }

        /// <summary>
        /// Populates a multi-row grid of equal-width string-keyed buttons with vector icons when available.
        /// </summary>
        internal static void AddButtonGrid(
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

        /// <summary>
        /// Populates a multi-row grid of equal-width enum-keyed buttons.
        /// </summary>
        internal static void AddEnumButtonRows<TEnum>(
            Transform parent,
            DesktopUiThemeResources theme,
            (string label, TEnum key)[] items,
            int perRow,
            Color textColor,
            Dictionary<TEnum, Button> targetDict)
        {
            RectTransform currentRow = null;
            for (int i = 0; i < items.Length; i++)
            {
                if (i % perRow == 0)
                {
                    currentRow = DesktopUiTheme.CreateRow($"Row_{i}", parent, 4f, 24f);
                }

                (string label, TEnum key) = items[i];
                Button btn = DesktopUiTheme.CreateButton($"Btn_{key}", currentRow, theme, label, DesktopUiTheme.ButtonBg, textColor, 10f, null, 24f, false, out _);
                btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                targetDict[key] = btn;
            }
        }

        /// <summary>
        /// Creates a standard Studio right-docked frosted glass modal panel with a vertical layout group.
        /// </summary>
        internal static RectTransform CreateStudioRightModal(
            Transform parent,
            DesktopUiThemeResources theme,
            string panelName,
            float width,
            float height,
            float anchoredY,
            float spacing,
            out GameObject rootObject)
        {
            Image modal = DesktopUiTheme.CreateFrostedPanel(
                panelName,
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
            rt.anchoredPosition = new Vector2(-18f, anchoredY);
            rt.sizeDelta = new Vector2(width, height);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);

            var vlg = modal.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = spacing;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            rootObject = modal.gameObject;
            return rt;
        }
    }
}

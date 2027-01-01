using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Shared uGUI + SDF TextMeshProUGUI layout primitives reused across Desktop and Studio UI builders.
    /// Card and header-row builders live in the companion partial file <c>UiBuilderPrimitives.Cards.cs</c>.
    /// </summary>
    internal static partial class UiBuilderPrimitives
    {
        internal static LayoutElement GetOrAddLayoutElement(GameObject go)
        {
            LayoutElement le = go.GetComponent<LayoutElement>();
            return le != null ? le : go.AddComponent<LayoutElement>();
        }

        internal static void SetTruncate(TextMeshProUGUI tmp)
        {
            if (tmp != null) tmp.overflowMode = TextOverflowModes.Truncate;
        }

        internal static void SetToggleLabelTruncate(Toggle toggle)
        {
            if (toggle == null) return;
            TextMeshProUGUI lbl = toggle.GetComponentInChildren<TextMeshProUGUI>(includeInactive: true);
            if (lbl != null) lbl.overflowMode = TextOverflowModes.Truncate;
        }

        internal static void ConfigureAutoSize(
            TextMeshProUGUI tmp,
            float minSize,
            float maxSize,
            bool truncate = true)
        {
            if (tmp == null) return;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = minSize;
            tmp.fontSizeMax = maxSize;
            if (truncate) tmp.overflowMode = TextOverflowModes.Truncate;
        }

        internal static VerticalLayoutGroup ConfigureVerticalLayout(
            GameObject go,
            float spacing,
            RectOffset padding = null,
            bool childForceExpandHeight = false,
            TextAnchor childAlignment = TextAnchor.UpperLeft)
        {
            var vlg = go.GetComponent<VerticalLayoutGroup>() ?? go.AddComponent<VerticalLayoutGroup>();
            if (padding != null) vlg.padding = padding;
            vlg.spacing = spacing;
            vlg.childAlignment = childAlignment;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = childForceExpandHeight;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            return vlg;
        }

        internal static HorizontalLayoutGroup ConfigureHorizontalLayout(
            GameObject go,
            float spacing,
            RectOffset padding = null,
            TextAnchor childAlignment = TextAnchor.MiddleCenter,
            bool childForceExpandWidth = false,
            bool childForceExpandHeight = true)
        {
            var hlg = go.GetComponent<HorizontalLayoutGroup>() ?? go.AddComponent<HorizontalLayoutGroup>();
            if (padding != null) hlg.padding = padding;
            hlg.spacing = spacing;
            hlg.childAlignment = childAlignment;
            hlg.childForceExpandWidth = childForceExpandWidth;
            hlg.childForceExpandHeight = childForceExpandHeight;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            return hlg;
        }

        /// <summary>
        /// Creates a flexible-width button inside a horizontal row, reusing any existing LayoutElement.
        /// </summary>
        internal static Button CreateFlexButton(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            string label,
            Color bgColor,
            Color textColor,
            float fontSize,
            float height,
            out TextMeshProUGUI labelText,
            float flexWidth = 1f,
            bool pill = true,
            bool truncateLabel = false)
        {
            Button btn = DesktopUiTheme.CreateButton(
                name, parent, theme, label, bgColor, textColor, fontSize, null, height, pill, out labelText);
            if (truncateLabel) SetTruncate(labelText);
            GetOrAddLayoutElement(btn.gameObject).flexibleWidth = flexWidth;
            return btn;
        }

        /// <summary>
        /// Creates a flexible-width button inside a horizontal row without returning the label reference.
        /// </summary>
        internal static Button CreateFlexButton(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            string label,
            Color bgColor,
            Color textColor,
            float fontSize,
            float height,
            float flexWidth = 1f,
            bool pill = true,
            bool truncateLabel = false)
        {
            return CreateFlexButton(
                name, parent, theme, label, bgColor, textColor, fontSize, height,
                out _, flexWidth, pill, truncateLabel);
        }

        /// <summary>
        /// Creates a button with an attached vector icon and optional hover tooltip.
        /// </summary>
        internal static Button CreateIconButton(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            string label,
            string iconKey,
            Color bgColor,
            Color fgColor,
            float fontSize,
            float? preferredWidth,
            float preferredHeight,
            bool pill,
            out TextMeshProUGUI labelText,
            out Image iconImage,
            float iconSize = 11f,
            bool iconOnly = false,
            float iconGap = 3f,
            float iconPadLeft = 5f,
            string tooltip = null,
            DesktopUiView tooltipView = null)
        {
            Button btn = DesktopUiTheme.CreateButton(
                name, parent, theme, label, bgColor, fgColor, fontSize,
                preferredWidth, preferredHeight, pill, out labelText);
            iconImage = UiVectorIconFactory.AttachIconToButton(
                btn, iconKey, fgColor, iconSize, iconOnly, iconGap, iconPadLeft);
            if (!string.IsNullOrEmpty(tooltip) && tooltipView != null)
            {
                DesktopUiTheme.AttachTooltip(btn, tooltip, tooltipView);
            }
            return btn;
        }

        /// <summary>
        /// Populates a single row with equal-flex chip buttons keyed by <typeparamref name="TKey"/>.
        /// </summary>
        internal static void PopulateChipRow<TKey>(
            Transform rowParent,
            DesktopUiThemeResources theme,
            (string label, TKey key)[] items,
            string buttonNamePrefix,
            Color textColor,
            float fontSize,
            float buttonHeight,
            Dictionary<TKey, Button> targetDict,
            float flexWidth = 1f,
            bool pill = true,
            string buttonNameSuffix = "")
        {
            for (int i = 0; i < items.Length; i++)
            {
                (string lbl, TKey key) = items[i];
                targetDict[key] = CreateFlexButton(
                    $"{buttonNamePrefix}{key}{buttonNameSuffix}",
                    rowParent, theme, lbl, DesktopUiTheme.ButtonBg, textColor,
                    fontSize, buttonHeight, flexWidth, pill);
            }
        }

        /// <summary>
        /// Creates a horizontal filled progress bar inside a rounded input-tinted track panel.
        /// </summary>
        internal static Image CreateHorizontalProgressBar(
            string bgName,
            string fillName,
            Transform parent,
            DesktopUiThemeResources theme,
            float height,
            Color fillColor,
            float initialFillAmount = 0f)
        {
            Image bg = DesktopUiTheme.CreatePanel(
                bgName, parent, theme.RoundedPanelSprite, DesktopUiTheme.InputBg, null, default, raycastTarget: false);
            LayoutElement bgLe = GetOrAddLayoutElement(bg.gameObject);
            bgLe.preferredHeight = height;
            bgLe.minHeight = height;

            var fillGo = new GameObject(fillName, typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(bg.transform, false);
            DesktopUiTheme.StretchFill(fillGo.GetComponent<RectTransform>());
            Image fillImg = fillGo.GetComponent<Image>();
            fillImg.sprite = theme.RoundedPanelSprite;
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImg.fillAmount = initialFillAmount;
            fillImg.color = fillColor;
            fillImg.raycastTarget = false;
            return fillImg;
        }

        /// <summary>
        /// Creates a 2-pill mode switcher row with active left button and inactive right button.
        /// </summary>
        internal static RectTransform CreateTwoModeSwitcher(
            string rowName,
            Transform parent,
            DesktopUiThemeResources theme,
            string leftBtnName,
            string leftLabel,
            string rightBtnName,
            string rightLabel,
            Color rightTextColor,
            float rowHeight,
            float btnHeight,
            float fontSize,
            out Button leftButton,
            out Button rightButton,
            float leftFlex = 1f,
            float rightFlex = 1f,
            float rowSpacing = 4f)
        {
            RectTransform row = DesktopUiTheme.CreateRow(rowName, parent, rowSpacing, rowHeight);
            leftButton = CreateFlexButton(
                leftBtnName, row, theme, leftLabel, DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, fontSize, btnHeight, leftFlex, pill: true);
            rightButton = CreateFlexButton(
                rightBtnName, row, theme, rightLabel, DesktopUiTheme.ButtonBg,
                rightTextColor, fontSize, btnHeight, rightFlex, pill: true);
            return row;
        }

        /// <summary>
        /// Creates a transparent clamped vertical scroll container with viewport RectMask2D and auto-sized VLG content.
        /// </summary>
        internal static RectTransform CreateBareScrollContent(
            GameObject scrollHostGo,
            string viewportName,
            string contentName,
            float contentSpacing,
            float viewportPadding = 0f,
            float viewportBgAlpha = 0.005f)
        {
            var scroll = scrollHostGo.GetComponent<ScrollRect>() ?? scrollHostGo.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 24f;

            var vpGo = new GameObject(viewportName, typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            vpGo.transform.SetParent(scrollHostGo.transform, false);
            RectTransform vpRt = vpGo.GetComponent<RectTransform>();
            DesktopUiTheme.StretchFill(vpRt, viewportPadding, viewportPadding);
            vpGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, viewportBgAlpha);
            scroll.viewport = vpRt;

            var contentGo = new GameObject(contentName, typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(vpGo.transform, false);
            RectTransform contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.sizeDelta = Vector2.zero;
            ConfigureVerticalLayout(contentGo, contentSpacing);
            contentGo.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = contentRt;
            return contentRt;
        }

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
                parent, theme, $"Stepper_{label}", label,
                rowSpacing: 6f, rowHeight: 24f, labelFontSize: 11f, buttonFontSize: 12f,
                buttonWidth: 26f, buttonHeight: 24f, valueFontSize: 11f, valueWidth: 34f,
                out minusBtn, out valueText, out plusBtn);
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
                parent, theme, $"InlineStepper_{label}", label,
                rowSpacing: 4f, rowHeight: 22f, labelFontSize: 10f, buttonFontSize: 11f,
                buttonWidth: 24f, buttonHeight: 20f, valueFontSize: 10f, valueWidth: 28f,
                out minusBtn, out valueText, out plusBtn);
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
                targetDict[key] = CreateFlexButton($"Btn_{key}", currentRow, theme, label, DesktopUiTheme.ButtonBg, textColor, 10f, 24f, 1f, pill: false);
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
                Button btn = CreateFlexButton($"Btn_{key}", currentRow, theme, label, DesktopUiTheme.ButtonBg, textColor, 10f, 25f, 1f, pill: false);
                if (UiVectorIconFactory.HasIcon(key))
                {
                    UiVectorIconFactory.AttachIconToButton(btn, key, textColor, 12f, false, 4f, 5f);
                }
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
                targetDict[key] = CreateFlexButton($"Btn_{key}", currentRow, theme, label, DesktopUiTheme.ButtonBg, textColor, 10f, 24f, 1f, pill: false);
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
                panelName, parent, theme, DesktopUiTheme.FrostedGlassBg, DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 18f, blurRadius: 7f, raycastTarget: true, blockAvatarDrag: true);

            RectTransform rt = modal.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, anchoredY);
            rt.sizeDelta = new Vector2(width, height);
            DesktopUiTheme.AttachSpringPanel(modal.gameObject);
            ConfigureVerticalLayout(modal.gameObject, spacing, new RectOffset(12, 12, 10, 10));

            rootObject = modal.gameObject;
            return rt;
        }
    }
}

using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Returned references from <see cref="UiBuilderPrimitives.CreateCollapsibleFeatureCard"/>.
    /// </summary>
    internal readonly struct CollapsibleFeatureCardRefs
    {
        public readonly GameObject CardRoot;
        public readonly RectTransform CardRect;
        public readonly Button ToggleButton;
        public readonly TextMeshProUGUI ToggleLabel;
        public readonly TextMeshProUGUI StatusText;
        public readonly GameObject BodyRoot;
        public readonly RectTransform BodyRect;

        public CollapsibleFeatureCardRefs(
            GameObject cardRoot,
            RectTransform cardRect,
            Button toggleButton,
            TextMeshProUGUI toggleLabel,
            TextMeshProUGUI statusText,
            GameObject bodyRoot,
            RectTransform bodyRect)
        {
            CardRoot = cardRoot;
            CardRect = cardRect;
            ToggleButton = toggleButton;
            ToggleLabel = toggleLabel;
            StatusText = statusText;
            BodyRoot = bodyRoot;
            BodyRect = bodyRect;
        }
    }

    /// <summary>
    /// Card, collapsible feature card, modal header, header-action row, and text-section
    /// helpers split out of <see cref="UiBuilderPrimitives"/> to maintain comfortable LOC headroom.
    /// </summary>
    internal static partial class UiBuilderPrimitives
    {
        /// <summary>
        /// Creates a rounded glassmorphic feature card panel configured with a VerticalLayoutGroup.
        /// </summary>
        internal static Image CreateFeatureCard(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            Color borderColor,
            float spacing = 4f,
            int padH = 8,
            int padV = 6,
            Color? bgColor = null,
            bool raycastTarget = false,
            bool childForceExpandHeight = false)
        {
            Image card = DesktopUiTheme.CreatePanel(
                name,
                parent,
                theme.RoundedPanelSprite,
                bgColor ?? DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite,
                borderColor,
                raycastTarget: raycastTarget);
            ConfigureVerticalLayout(
                card.gameObject,
                spacing,
                new RectOffset(padH, padH, padV, padV),
                childForceExpandHeight);
            return card;
        }

        /// <summary>
        /// Creates a standard collapsible feature card: rounded glass card + header row +
        /// expand/collapse toggle button + status text + collapsible body VerticalLayoutGroup.
        /// </summary>
        internal static CollapsibleFeatureCardRefs CreateCollapsibleFeatureCard(
            Transform parent,
            DesktopUiThemeResources theme,
            string cardName,
            Color accentColor,
            string headerRowName,
            string headerName,
            string headerTitle,
            string toggleBtnName,
            string statusName,
            string initialStatus,
            string bodyName,
            string toggleLabel = "Expand",
            Color? borderColor = null,
            Color? toggleBgColor = null,
            Color? toggleTextColor = null,
            Color? statusColor = null,
            float cardSpacing = 4f,
            int padH = 8,
            int padV = 6,
            float headerRowSpacing = 4f,
            float headerRowHeight = 22f,
            float titleFontSize = 10.0f,
            float toggleFontSize = 9.0f,
            float toggleWidth = 56f,
            float toggleHeight = 20f,
            bool togglePill = true,
            float statusFontSize = 9.2f,
            FontStyles statusStyle = FontStyles.Bold,
            bool statusWrap = true,
            float bodySpacing = 4f,
            int bodyTopPad = 0,
            bool truncateHeader = true,
            bool truncateToggle = false,
            bool truncateStatus = false,
            float? cardFlexibleHeight = null,
            bool startExpanded = false)
        {
            Image card = CreateFeatureCard(
                cardName, parent, theme, borderColor ?? accentColor, cardSpacing, padH, padV);
            if (cardFlexibleHeight.HasValue)
            {
                GetOrAddLayoutElement(card.gameObject).flexibleHeight = cardFlexibleHeight.Value;
            }

            RectTransform hdrRow = DesktopUiTheme.CreateRow(headerRowName, card.transform, headerRowSpacing, headerRowHeight);
            TextMeshProUGUI hdr = DesktopUiTheme.CreateText(
                headerName, hdrRow, theme, headerTitle, titleFontSize, accentColor,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            if (truncateHeader) hdr.overflowMode = TextOverflowModes.Truncate;
            GetOrAddLayoutElement(hdr.gameObject).flexibleWidth = 1f;

            Button toggleBtn = DesktopUiTheme.CreateButton(
                toggleBtnName, hdrRow, theme, toggleLabel,
                toggleBgColor ?? DesktopUiTheme.ButtonBg,
                toggleTextColor ?? accentColor,
                toggleFontSize, toggleWidth, toggleHeight, togglePill, out TextMeshProUGUI toggleLbl);
            if (truncateToggle) SetTruncate(toggleLbl);

            TextMeshProUGUI statusText = DesktopUiTheme.CreateText(
                statusName, card.transform, theme, initialStatus, statusFontSize,
                statusColor ?? DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, statusStyle, wrap: statusWrap);
            if (truncateStatus) SetTruncate(statusText);

            RectTransform bodyRt = DesktopUiTheme.CreateColumn(
                bodyName, card.transform, bodySpacing,
                bodyTopPad > 0 ? new RectOffset(0, 0, bodyTopPad, 0) : null);
            bodyRt.gameObject.SetActive(startExpanded);

            return new CollapsibleFeatureCardRefs(
                card.gameObject, card.rectTransform, toggleBtn, toggleLbl, statusText, bodyRt.gameObject, bodyRt);
        }

        /// <summary>
        /// Creates a standard Studio modal header row (`Title` + right-aligned `x` close button).
        /// </summary>
        internal static RectTransform CreateModalHeader(
            Transform parent,
            DesktopUiThemeResources theme,
            string titleText,
            out Button closeButton,
            float rowHeight = 24f,
            float titleFontSize = 13f,
            bool useShadowPreset = true)
        {
            RectTransform header = DesktopUiTheme.CreateRow("Header", parent, 6f, rowHeight);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "Title", header, theme, titleText, titleFontSize, DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold,
                materialPreset: useShadowPreset ? theme.SdfShadowPresetMaterial : null);
            GetOrAddLayoutElement(title.gameObject).flexibleWidth = 1f;
            closeButton = DesktopUiTheme.CreateButton(
                "CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted,
                11f, 24f, 22f, true, out _);
            return header;
        }

        /// <summary>
        /// Creates a horizontal header row with a flexible bold title on the left and an action button on the right.
        /// Returns the created title text component.
        /// </summary>
        internal static TextMeshProUGUI CreateHeaderActionRow(
            string rowName,
            Transform parent,
            DesktopUiThemeResources theme,
            string titleName,
            string titleText,
            Color titleColor,
            string buttonName,
            string buttonLabel,
            Color buttonTextColor,
            float buttonWidth,
            out Button actionButton,
            out TextMeshProUGUI actionLabel,
            float rowSpacing = 4f,
            float rowHeight = 20f,
            float titleFontSize = 10.5f,
            float buttonFontSize = 9.0f,
            float? buttonHeight = null,
            Color? buttonBgColor = null,
            bool buttonPill = true)
        {
            RectTransform row = DesktopUiTheme.CreateRow(rowName, parent, rowSpacing, rowHeight);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                titleName, row, theme, titleText, titleFontSize, titleColor,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            GetOrAddLayoutElement(title.gameObject).flexibleWidth = 1f;
            actionButton = DesktopUiTheme.CreateButton(
                buttonName, row, theme, buttonLabel,
                buttonBgColor ?? DesktopUiTheme.ButtonBg, buttonTextColor,
                buttonFontSize, buttonWidth, buttonHeight ?? rowHeight, buttonPill, out actionLabel);
            return title;
        }

        /// <summary>
        /// Creates a bold section header label with optional fixed preferred height.
        /// </summary>
        internal static TextMeshProUGUI CreateSectionHeader(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            string text,
            Color color,
            float fontSize = 10.5f,
            float? preferredHeight = null)
        {
            TextMeshProUGUI hdr = DesktopUiTheme.CreateText(
                name, parent, theme, text, fontSize, color,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            if (preferredHeight.HasValue)
            {
                GetOrAddLayoutElement(hdr.gameObject).preferredHeight = preferredHeight.Value;
            }
            return hdr;
        }

        /// <summary>
        /// Creates a wrapped body/status/notice text element with optional truncation and tabular numerals.
        /// </summary>
        internal static TextMeshProUGUI CreateWrappedText(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            string content,
            float fontSize,
            Color color,
            FontStyles fontStyle = FontStyles.Normal,
            TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft,
            bool truncate = false,
            bool tabularNumerals = false)
        {
            TextMeshProUGUI tmp = DesktopUiTheme.CreateText(
                name, parent, theme, content, fontSize, color, alignment, fontStyle,
                wrap: true, tabularNumerals: tabularNumerals);
            if (truncate) SetTruncate(tmp);
            return tmp;
        }
    }
}

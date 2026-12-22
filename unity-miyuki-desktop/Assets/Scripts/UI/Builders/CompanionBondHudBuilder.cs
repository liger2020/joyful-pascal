using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    public sealed class CompanionBondHudView
    {
        public GameObject Root;
        public RectTransform Rect;
        public CanvasGroup Group;
        public Button RoutineCycleButton;
        public Image MoodDotImage;
        public TextMeshProUGUI SummaryText;
        public Image EnergyBarFill;
        public Button BondEpisodeButton;
        public TextMeshProUGUI BondEpisodeLabel;
    }

    /// <summary>
    /// Builds the compact, non-intrusive top-center Mood / Energy / Bond HUD badge
    /// inside StudioTopCenterBadgeStack (strictly inside x=[480..800], zero HUD overlap).
    /// </summary>
    internal static class CompanionBondHudBuilder
    {
        public const float BadgeWidthPx = 316f;
        public const float BadgeHeightPx = 30f;

        internal static CompanionBondHudView Build(Transform topCenterBadgeStack, DesktopUiThemeResources theme, DesktopUiView view)
        {
            var bondView = new CompanionBondHudView();
            if (topCenterBadgeStack == null || theme == null) return bondView;

            Image panel = DesktopUiTheme.CreateFrostedPanel(
                "CompanionBondHudBadge",
                topCenterBadgeStack,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 15f,
                blurRadius: 5f,
                raycastTarget: true,
                blockAvatarDrag: false);

            RectTransform rt = panel.rectTransform;
            rt.sizeDelta = new Vector2(BadgeWidthPx, BadgeHeightPx);
            var le = panel.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = BadgeWidthPx;
            le.preferredHeight = BadgeHeightPx;
            le.minHeight = BadgeHeightPx;

            bondView.Root = panel.gameObject;
            bondView.Rect = rt;
            bondView.Group = panel.gameObject.AddComponent<CanvasGroup>();

            // Thin subtle energy bar along the bottom edge of the pill
            var trackGo = new GameObject("EnergyTrack", typeof(RectTransform), typeof(Image));
            trackGo.transform.SetParent(rt, false);
            trackGo.AddComponent<LayoutElement>().ignoreLayout = true;
            var trackRt = trackGo.GetComponent<RectTransform>();
            trackRt.anchorMin = new Vector2(0f, 0f);
            trackRt.anchorMax = new Vector2(1f, 0f);
            trackRt.pivot = new Vector2(0.5f, 0f);
            trackRt.offsetMin = new Vector2(14f, 1f);
            trackRt.offsetMax = new Vector2(-14f, 3.5f);
            var trackImg = trackGo.GetComponent<Image>();
            trackImg.color = new Color(1f, 1f, 1f, 0.12f);
            trackImg.raycastTarget = false;

            var fillGo = new GameObject("EnergyFill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(trackRt, false);
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = new Vector2(0f, 0f);
            fillRt.anchorMax = new Vector2(0.75f, 1f);
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            bondView.EnergyBarFill = fillGo.GetComponent<Image>();
            bondView.EnergyBarFill.color = DesktopUiTheme.AccentCyan;
            bondView.EnergyBarFill.raycastTarget = false;

            var hlg = panel.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(10, 6, 3, 5);
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            // Clicking the pill cycles circadian routine override cleanly
            Button cycleBtn = panel.gameObject.AddComponent<Button>();
            cycleBtn.targetGraphic = panel;
            cycleBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            cycleBtn.transition = Selectable.Transition.ColorTint;
            var btnColors = cycleBtn.colors;
            btnColors.normalColor = Color.white;
            btnColors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            btnColors.pressedColor = new Color(0.86f, 0.90f, 0.96f, 1f);
            btnColors.selectedColor = Color.white;
            btnColors.fadeDuration = 0.08f;
            cycleBtn.colors = btnColors;
            bondView.RoutineCycleButton = cycleBtn;
            DesktopUiTheme.AttachTooltip(cycleBtn, "Living Mood, Energy & Bond (click to preview routine)", view);

            // Small mood indicator dot
            Image dot = DesktopUiTheme.CreatePanel("MoodDot", rt, theme.PillSprite, DesktopUiTheme.AccentCyan, raycastTarget: false);
            var dotLe = dot.gameObject.AddComponent<LayoutElement>();
            dotLe.preferredWidth = 8f;
            dotLe.preferredHeight = 8f;
            dotLe.minWidth = 8f;
            dotLe.minHeight = 8f;
            bondView.MoodDotImage = dot;

            // Compact summary readout: "Morning • Joyful • 88% • Lv.1"
            bondView.SummaryText = DesktopUiTheme.CreateText(
                "BondSummaryText",
                rt,
                theme,
                "Morning • Cozy • 75% • Lv.1",
                10.5f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                tabularNumerals: true,
                materialPreset: theme.SdfShadowPresetMaterial);
            bondView.SummaryText.enableAutoSizing = true;
            bondView.SummaryText.fontSizeMin = 9.0f;
            bondView.SummaryText.fontSizeMax = 10.5f;
            var txtLe = bondView.SummaryText.gameObject.AddComponent<LayoutElement>();
            txtLe.flexibleWidth = 1f;
            txtLe.preferredHeight = 20f;

            // Optional inline Bond Story quick chip (shown only when a Bond Episode is unlocked at Lv.2+)
            bondView.BondEpisodeButton = DesktopUiTheme.CreateButton(
                "BondEpisodeBtn",
                rt,
                theme,
                "Bond Ep",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan,
                9.5f,
                56f,
                20f,
                true,
                out bondView.BondEpisodeLabel);
            DesktopUiTheme.AttachTooltip(bondView.BondEpisodeButton, "Play unlocked Bond Story episode", view);
            bondView.BondEpisodeButton.gameObject.SetActive(false);

            // Place first in topCenterBadgeStack so it stays crisp at the top edge
            rt.SetAsFirstSibling();
            return bondView;
        }
    }
}

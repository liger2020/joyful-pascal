using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed references for Companion-mode Interactive Prop Hand-Off and Room Anchor pills.
    /// </summary>
    public sealed class InteractiveRoomAndPropsView
    {
        // Bottom-right Prop Hand-Off Bar (above Toy Bar, x=[948..1262], y=[66..100])
        public GameObject PropBarRoot;
        public RectTransform PropBarRect;
        public CanvasGroup PropBarGroup;
        public Button PropTeaButton;
        public Button PropSnackButton;
        public Button PropPlushButton;
        public Button PropBookButton;
        public Button PropUmbrellaButton;
        public TextMeshProUGUI PropTeaLabel;
        public TextMeshProUGUI PropSnackLabel;
        public TextMeshProUGUI PropPlushLabel;
        public TextMeshProUGUI PropBookLabel;
        public TextMeshProUGUI PropUmbrellaLabel;

        // Bottom-left Room Anchor Navigation Bar (above Mini Music Bar with 6px gap, x=[18..342], y=[82..116])
        public GameObject RoomAnchorBarRoot;
        public RectTransform RoomAnchorBarRect;
        public CanvasGroup RoomAnchorBarGroup;
        public Button AnchorDeskButton;
        public Button AnchorSofaButton;
        public Button AnchorWindowButton;
        public Button AnchorBalconyButton;
        public Button AnchorCloseButton;
        public TextMeshProUGUI AnchorDeskLabel;
        public TextMeshProUGUI AnchorSofaLabel;
        public TextMeshProUGUI AnchorWindowLabel;
        public TextMeshProUGUI AnchorBalconyLabel;
        public TextMeshProUGUI AnchorCloseLabel;
    }

    /// <summary>
    /// Builds compact frosted-glass Companion-mode pills for handing 3D props to Miyuki
    /// and inviting her between room anchors, clear of all existing HUD cards and docks.
    /// Strictly free of Win32 P/Invoke.
    /// </summary>
    internal static class InteractiveRoomAndPropsBuilder
    {
        internal static void BuildCompanionBars(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;
            var rpView = new InteractiveRoomAndPropsView();

            BuildPropHandOffBar(parent, theme, view, rpView);
            BuildRoomAnchorBar(parent, theme, view, rpView);

            view.InteractiveRoomPropsView = rpView;
        }

        private static void BuildPropHandOffBar(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view,
            InteractiveRoomAndPropsView rpView)
        {
            Image bar = DesktopUiTheme.CreateFrostedPanel(
                "StudioCompanionPropBar",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 17f,
                blurRadius: 6f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = bar.rectTransform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-18f, 66f);
            rt.sizeDelta = new Vector2(314f, 34f);
            rpView.PropBarGroup = bar.gameObject.AddComponent<CanvasGroup>();

            HorizontalLayoutGroup hlg = ConfigureCompactRow(bar.gameObject);

            rpView.PropTeaButton = DesktopUiTheme.CreateButton("PropTeaBtn", rt, theme, "Tea", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 10f, 52f, 24f, true, out rpView.PropTeaLabel);
            DesktopUiTheme.AttachTooltip(rpView.PropTeaButton, "Hand Warm TeaCup", view);

            rpView.PropSnackButton = DesktopUiTheme.CreateButton("PropSnackBtn", rt, theme, "Snack", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 58f, 24f, true, out rpView.PropSnackLabel);
            DesktopUiTheme.AttachTooltip(rpView.PropSnackButton, "Offer Matcha Snack", view);

            rpView.PropPlushButton = DesktopUiTheme.CreateButton("PropPlushBtn", rt, theme, "Plush", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 58f, 24f, true, out rpView.PropPlushLabel);
            DesktopUiTheme.AttachTooltip(rpView.PropPlushButton, "Hand Shiba Plushie", view);

            rpView.PropBookButton = DesktopUiTheme.CreateButton("PropBookBtn", rt, theme, "Book", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 54f, 24f, true, out rpView.PropBookLabel);
            DesktopUiTheme.AttachTooltip(rpView.PropBookButton, "Hand Open Notebook", view);

            rpView.PropUmbrellaButton = DesktopUiTheme.CreateButton("PropUmbrellaBtn", rt, theme, "Umb", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 56f, 24f, true, out rpView.PropUmbrellaLabel);
            DesktopUiTheme.AttachTooltip(rpView.PropUmbrellaButton, "Hand Open Umbrella", view);

            rpView.PropBarRoot = bar.gameObject;
            rpView.PropBarRect = rt;
            rpView.PropBarRoot.SetActive(false);
        }

        private static void BuildRoomAnchorBar(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view,
            InteractiveRoomAndPropsView rpView)
        {
            Image bar = DesktopUiTheme.CreateFrostedPanel(
                "StudioCompanionRoomAnchorBar",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 17f,
                blurRadius: 6f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = bar.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = new Vector2(18f, 82f);
            rt.sizeDelta = new Vector2(324f, 34f);
            rpView.RoomAnchorBarGroup = bar.gameObject.AddComponent<CanvasGroup>();

            ConfigureCompactRow(bar.gameObject);

            rpView.AnchorDeskButton = DesktopUiTheme.CreateButton("AnchorDeskBtn", rt, theme, "Desk", DesktopUiTheme.ButtonSelectedBg, DesktopUiTheme.AccentCyan, 10f, 54f, 24f, true, out rpView.AnchorDeskLabel);
            DesktopUiTheme.AttachTooltip(rpView.AnchorDeskButton, "Walk to Study Desk", view);

            rpView.AnchorSofaButton = DesktopUiTheme.CreateButton("AnchorSofaBtn", rt, theme, "Sofa", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 10f, 52f, 24f, true, out rpView.AnchorSofaLabel);
            DesktopUiTheme.AttachTooltip(rpView.AnchorSofaButton, "Walk to Lounge Corner", view);

            rpView.AnchorWindowButton = DesktopUiTheme.CreateButton("AnchorWindowBtn", rt, theme, "Window", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 64f, 24f, true, out rpView.AnchorWindowLabel);
            DesktopUiTheme.AttachTooltip(rpView.AnchorWindowButton, "Walk to Window Vista", view);

            rpView.AnchorBalconyButton = DesktopUiTheme.CreateButton("AnchorBalconyBtn", rt, theme, "Balcony", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 66f, 24f, true, out rpView.AnchorBalconyLabel);
            DesktopUiTheme.AttachTooltip(rpView.AnchorBalconyButton, "Walk to Balcony Rail", view);

            rpView.AnchorCloseButton = DesktopUiTheme.CreateButton("AnchorCloseBtn", rt, theme, "Close", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 56f, 24f, true, out rpView.AnchorCloseLabel);
            DesktopUiTheme.AttachTooltip(rpView.AnchorCloseButton, "Step Up Close Portrait", view);

            rpView.RoomAnchorBarRoot = bar.gameObject;
            rpView.RoomAnchorBarRect = rt;
            rpView.RoomAnchorBarRoot.SetActive(false);
        }

        private static HorizontalLayoutGroup ConfigureCompactRow(GameObject barGo)
        {
            var hlg = barGo.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(6, 6, 5, 5);
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            return hlg;
        }
    }
}

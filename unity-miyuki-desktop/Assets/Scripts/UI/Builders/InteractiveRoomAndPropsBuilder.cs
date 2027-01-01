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
    /// Strictly free of native interop.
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
            Image bar = StudioHudLayoutHelper.CreateFrostedHorizontalBar(
                "StudioCompanionPropBar", parent, theme, new Vector2(1f, 0f),
                new Vector2(-18f, 66f), new Vector2(314f, 34f),
                17f, 6f, new RectOffset(6, 6, 5, 5), 4f);

            RectTransform rt = bar.rectTransform;
            rpView.PropBarGroup = bar.GetComponent<CanvasGroup>();
            rpView.PropTeaButton = CreateChip("PropTeaBtn", rt, theme, "Tea", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 52f, "Hand Warm TeaCup", view, out rpView.PropTeaLabel);
            rpView.PropSnackButton = CreateChip("PropSnackBtn", rt, theme, "Snack", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 58f, "Offer Matcha Snack", view, out rpView.PropSnackLabel);
            rpView.PropPlushButton = CreateChip("PropPlushBtn", rt, theme, "Plush", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 58f, "Hand Shiba Plushie", view, out rpView.PropPlushLabel);
            rpView.PropBookButton = CreateChip("PropBookBtn", rt, theme, "Book", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 54f, "Hand Open Notebook", view, out rpView.PropBookLabel);
            rpView.PropUmbrellaButton = CreateChip("PropUmbrellaBtn", rt, theme, "Umb", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 56f, "Hand Open Umbrella", view, out rpView.PropUmbrellaLabel);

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
            Image bar = StudioHudLayoutHelper.CreateFrostedHorizontalBar(
                "StudioCompanionRoomAnchorBar", parent, theme, Vector2.zero,
                new Vector2(18f, 82f), new Vector2(324f, 34f),
                17f, 6f, new RectOffset(6, 6, 5, 5), 4f);

            RectTransform rt = bar.rectTransform;
            rpView.RoomAnchorBarGroup = bar.GetComponent<CanvasGroup>();
            rpView.AnchorDeskButton = CreateChip("AnchorDeskBtn", rt, theme, "Desk", DesktopUiTheme.ButtonSelectedBg, DesktopUiTheme.AccentCyan, 54f, "Walk to Study Desk", view, out rpView.AnchorDeskLabel);
            rpView.AnchorSofaButton = CreateChip("AnchorSofaBtn", rt, theme, "Sofa", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 52f, "Walk to Lounge Corner", view, out rpView.AnchorSofaLabel);
            rpView.AnchorWindowButton = CreateChip("AnchorWindowBtn", rt, theme, "Window", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 64f, "Walk to Window Vista", view, out rpView.AnchorWindowLabel);
            rpView.AnchorBalconyButton = CreateChip("AnchorBalconyBtn", rt, theme, "Balcony", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 66f, "Walk to Balcony Rail", view, out rpView.AnchorBalconyLabel);
            rpView.AnchorCloseButton = CreateChip("AnchorCloseBtn", rt, theme, "Close", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 56f, "Step Up Close Portrait", view, out rpView.AnchorCloseLabel);

            rpView.RoomAnchorBarRoot = bar.gameObject;
            rpView.RoomAnchorBarRect = rt;
            rpView.RoomAnchorBarRoot.SetActive(false);
        }

        private static Button CreateChip(
            string name, Transform parent, DesktopUiThemeResources theme, string label,
            Color bg, Color fg, float width, string tooltip, DesktopUiView view, out TextMeshProUGUI labelText)
        {
            Button btn = DesktopUiTheme.CreateButton(name, parent, theme, label, bg, fg, 10f, width, 24f, true, out labelText);
            DesktopUiTheme.AttachTooltip(btn, tooltip, view);
            return btn;
        }
    }
}

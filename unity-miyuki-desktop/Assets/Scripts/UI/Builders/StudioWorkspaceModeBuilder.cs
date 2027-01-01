using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Option A 3-Mode Desktop Workspace taxonomy separating daily Assistant & Focus,
    /// Cozy Companion, and Creative Stage controls cleanly without removing any capability.
    /// </summary>
    public enum DesktopWorkspaceMode
    {
        Assistant = 0,
        Companion = 1,
        Creative = 2
    }

    public sealed class StudioWorkspaceModeView
    {
        public GameObject BarRoot;
        public RectTransform BarRect;
        public CanvasGroup BarGroup;
        public Button AssistantButton;
        public Button CompanionButton;
        public Button CreativeButton;
        public TextMeshProUGUI AssistantLabel;
        public TextMeshProUGUI CompanionLabel;
        public TextMeshProUGUI CreativeLabel;

        // Companion-mode Cursor Toy Selector Pill (bottom-right, x=[998..1262], y=[22..60])
        public GameObject ToyBarRoot;
        public RectTransform ToyBarRect;
        public CanvasGroup ToyBarGroup;
        public Button ToyFireflyButton;
        public Button ToyPlaneButton;
        public Button ToyPenButton;
        public Button ToyOffButton;
        public TextMeshProUGUI ToyFireflyLabel;
        public TextMeshProUGUI ToyPlaneLabel;
        public TextMeshProUGUI ToyPenLabel;
        public TextMeshProUGUI ToyOffLabel;
    }

    /// <summary>
    /// Builds the compact top-right 3-Mode Workspace Switcher pill beside the Studio Clock Pill.
    /// Positioned at x=[834..1096] (14px clear of top-center badges, 12px clear of Clock Pill).
    /// </summary>
    internal static class StudioWorkspaceModeBuilder
    {
        internal static void BuildModeSwitcherBar(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;

            var modeView = new StudioWorkspaceModeView();

            Image bar = StudioHudLayoutHelper.CreateFrostedHorizontalBar(
                "StudioWorkspaceModeBar", parent, theme, new Vector2(1f, 1f),
                new Vector2(-184f, -24f), new Vector2(262f, 38f),
                19f, 6f, new RectOffset(5, 5, 5, 5), 4f,
                childForceExpandWidth: true, childForceExpandHeight: true);

            RectTransform rt = bar.rectTransform;
            modeView.BarGroup = bar.GetComponent<CanvasGroup>();
            modeView.AssistantButton = CreateBarPillButton("ModeAssistantBtn", rt, theme, "Assistant", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 82f, "Assistant & Focus Mode", view, out modeView.AssistantLabel);
            modeView.CompanionButton = CreateBarPillButton("ModeCompanionBtn", rt, theme, "Companion", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10.5f, 86f, "Cozy Companion Mode", view, out modeView.CompanionLabel);
            modeView.CreativeButton = CreateBarPillButton("ModeCreativeBtn", rt, theme, "Creative", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10.5f, 76f, "Creative Stage Mode", view, out modeView.CreativeLabel);

            modeView.BarRoot = bar.gameObject;
            modeView.BarRect = rt;
            view.WorkspaceModeView = modeView;

            BuildCompanionToySelectorBar(parent, theme, view, modeView);
        }

        private static void BuildCompanionToySelectorBar(
            Transform parent,
            DesktopUiThemeResources theme,
            DesktopUiView view,
            StudioWorkspaceModeView modeView)
        {
            Image toyBar = StudioHudLayoutHelper.CreateFrostedHorizontalBar(
                "StudioCompanionToyBar", parent, theme, new Vector2(1f, 0f),
                new Vector2(-18f, 22f), new Vector2(264f, 38f),
                19f, 6f, new RectOffset(6, 6, 5, 5), 4f,
                childForceExpandWidth: false, childForceExpandHeight: true);

            RectTransform trt = toyBar.rectTransform;
            modeView.ToyBarGroup = toyBar.GetComponent<CanvasGroup>();
            modeView.ToyFireflyButton = CreateBarPillButton("ToyFireflyBtn", trt, theme, "Firefly", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 10f, 66f, "Glowing Firefly Toy", view, out modeView.ToyFireflyLabel);
            modeView.ToyPlaneButton = CreateBarPillButton("ToyPlaneBtn", trt, theme, "Plane", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 60f, "Paper Plane Toy", view, out modeView.ToyPlaneLabel);
            modeView.ToyPenButton = CreateBarPillButton("ToyPenBtn", trt, theme, "Pen", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 54f, "Floating Pen Toy", view, out modeView.ToyPenLabel);
            modeView.ToyOffButton = CreateBarPillButton("ToyOffBtn", trt, theme, "Off", DesktopUiTheme.ButtonSelectedBg, DesktopUiTheme.TextPrimary, 10f, 52f, "Put Toy Away", view, out modeView.ToyOffLabel);

            modeView.ToyBarRoot = toyBar.gameObject;
            modeView.ToyBarRect = trt;
            modeView.ToyBarRoot.SetActive(false);
        }

        private static Button CreateBarPillButton(
            string name, Transform parent, DesktopUiThemeResources theme, string label,
            Color bg, Color fg, float fontSize, float width, string tooltip, DesktopUiView view,
            out TextMeshProUGUI labelText)
        {
            Button btn = DesktopUiTheme.CreateButton(name, parent, theme, label, bg, fg, fontSize, width, 28f, pill: true, out labelText);
            DesktopUiTheme.AttachTooltip(btn, tooltip, view);
            return btn;
        }
    }
}

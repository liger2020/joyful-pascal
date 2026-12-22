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

            Image bar = DesktopUiTheme.CreateFrostedPanel(
                "StudioWorkspaceModeBar",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 19f,
                blurRadius: 6f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = bar.rectTransform;
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-184f, -24f);
            rt.sizeDelta = new Vector2(262f, 38f);
            modeView.BarGroup = bar.gameObject.AddComponent<CanvasGroup>();

            var hlg = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(5, 5, 5, 5);
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            modeView.AssistantButton = DesktopUiTheme.CreateButton(
                "ModeAssistantBtn",
                rt,
                theme,
                "Assistant",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan,
                10.5f,
                preferredWidth: 82f,
                preferredHeight: 28f,
                pill: true,
                out modeView.AssistantLabel);
            DesktopUiTheme.AttachTooltip(modeView.AssistantButton, "Assistant & Focus Mode", view);

            modeView.CompanionButton = DesktopUiTheme.CreateButton(
                "ModeCompanionBtn",
                rt,
                theme,
                "Companion",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextMuted,
                10.5f,
                preferredWidth: 86f,
                preferredHeight: 28f,
                pill: true,
                out modeView.CompanionLabel);
            DesktopUiTheme.AttachTooltip(modeView.CompanionButton, "Cozy Companion Mode", view);

            modeView.CreativeButton = DesktopUiTheme.CreateButton(
                "ModeCreativeBtn",
                rt,
                theme,
                "Creative",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextMuted,
                10.5f,
                preferredWidth: 76f,
                preferredHeight: 28f,
                pill: true,
                out modeView.CreativeLabel);
            DesktopUiTheme.AttachTooltip(modeView.CreativeButton, "Creative Stage Mode", view);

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
            Image toyBar = DesktopUiTheme.CreateFrostedPanel(
                "StudioCompanionToyBar",
                parent,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.FrostedGlassBorder,
                cornerRadius: 19f,
                blurRadius: 6f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform trt = toyBar.rectTransform;
            trt.anchorMin = new Vector2(1f, 0f);
            trt.anchorMax = new Vector2(1f, 0f);
            trt.pivot = new Vector2(1f, 0f);
            trt.anchoredPosition = new Vector2(-18f, 22f);
            trt.sizeDelta = new Vector2(264f, 38f);
            modeView.ToyBarGroup = toyBar.gameObject.AddComponent<CanvasGroup>();

            var hlg = toyBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(6, 6, 5, 5);
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            modeView.ToyFireflyButton = DesktopUiTheme.CreateButton(
                "ToyFireflyBtn", trt, theme, "Firefly",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber,
                10f, preferredWidth: 66f, preferredHeight: 28f, pill: true, out modeView.ToyFireflyLabel);
            DesktopUiTheme.AttachTooltip(modeView.ToyFireflyButton, "Glowing Firefly Toy", view);

            modeView.ToyPlaneButton = DesktopUiTheme.CreateButton(
                "ToyPlaneBtn", trt, theme, "Plane",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan,
                10f, preferredWidth: 60f, preferredHeight: 28f, pill: true, out modeView.ToyPlaneLabel);
            DesktopUiTheme.AttachTooltip(modeView.ToyPlaneButton, "Paper Plane Toy", view);

            modeView.ToyPenButton = DesktopUiTheme.CreateButton(
                "ToyPenBtn", trt, theme, "Pen",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose,
                10f, preferredWidth: 54f, preferredHeight: 28f, pill: true, out modeView.ToyPenLabel);
            DesktopUiTheme.AttachTooltip(modeView.ToyPenButton, "Floating Pen Toy", view);

            modeView.ToyOffButton = DesktopUiTheme.CreateButton(
                "ToyOffBtn", trt, theme, "Off",
                DesktopUiTheme.ButtonSelectedBg, DesktopUiTheme.TextPrimary,
                10f, preferredWidth: 52f, preferredHeight: 28f, pill: true, out modeView.ToyOffLabel);
            DesktopUiTheme.AttachTooltip(modeView.ToyOffButton, "Put Toy Away", view);

            modeView.ToyBarRoot = toyBar.gameObject;
            modeView.ToyBarRect = trt;
            modeView.ToyBarRoot.SetActive(false);
        }
    }
}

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
        }
    }
}

using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Roadmap #12 (U18): Continuous Encrypted LAN CRDT Mesh Peers
    /// sub-tab (inside LanSyncModal) and the dockable Windows Live Mini-Widget HUD card.
    /// Attached on U14InfraUiView so DesktopUiView stays untouched below 700 lines.
    /// </summary>
    public sealed class LanMeshSyncUiView
    {
        // LanSyncModal 2-pill sub-tab switcher
        public Button TabQrButton;
        public Image TabQrBg;
        public TextMeshProUGUI TabQrLabel;
        public Button TabMeshButton;
        public Image TabMeshBg;
        public TextMeshProUGUI TabMeshLabel;

        public GameObject QrSubBody;
        public GameObject MeshSubBody;

        // Mesh Peers & Binary Sync sub-tab
        public TextMeshProUGUI MeshStatusText;
        public TextMeshProUGUI MeshStatsText;
        public Toggle AutoMeshToggle;
        public Button SyncNowButton;
        public Button EnrollLocalPeerButton;
        public Button ToggleMiniWidgetButton;
        public TextMeshProUGUI ToggleMiniWidgetLabel;
        public RectTransform PeersListContent;
        public TextMeshProUGUI PeersEmptyText;

        // Dockable Windows Live Mini-Widget HUD Card (OFF by default)
        public GameObject MiniWidgetRoot;
        public TextMeshProUGUI MiniWidgetHeaderText;
        public TextMeshProUGUI MiniWidgetFocusText;
        public Button MiniWidgetPomodoroBtn;
        public TextMeshProUGUI MiniWidgetPomodoroLabel;
        public TextMeshProUGUI MiniWidgetDueText;
        public TextMeshProUGUI MiniWidgetPromptText;
        public Button MiniWidgetDrillBtn;
        public Button MiniWidgetVoiceBtn;
        public Button MiniWidgetSyncBtn;
        public Button MiniWidgetCloseBtn;
        public TextMeshProUGUI MiniWidgetMeshBadgeText;
    }

    /// <summary>
    /// Builds the U18 LAN Mesh Peers sub-tab inside LanSyncModal and the dockable Windows Live Mini-Widget
    /// card. Strictly SDF TextMeshProUGUI &amp; uGUI; zero native interop.
    /// </summary>
    internal static class StudioLanMeshWidgetBuilder
    {
        internal static LanMeshSyncUiView BuildSubTabSwitcherAndMeshBody(
            Transform modalContentRoot,
            Transform canvasRoot,
            DesktopUiThemeResources theme,
            DesktopUiView view,
            out Transform qrSubBodyParent)
        {
            view.U14InfraView ??= new U14InfraUiView();
            var mesh = new LanMeshSyncUiView();
            view.U14InfraView.LanMeshView = mesh;

            RectTransform tabRow = DesktopUiTheme.CreateRow("LanSyncModeTabs", modalContentRoot, 6f, 24f);
            mesh.TabQrButton = UiBuilderPrimitives.CreateFlexButton(
                "TabQrPairBtn", tabRow, theme, "QR Pair", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 24f, out mesh.TabQrLabel);
            mesh.TabQrBg = mesh.TabQrButton.GetComponent<Image>();

            mesh.TabMeshButton = UiBuilderPrimitives.CreateFlexButton(
                "TabMeshPeersBtn", tabRow, theme, "Mesh Peers & Widget", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 24f, out mesh.TabMeshLabel);
            mesh.TabMeshBg = mesh.TabMeshButton.GetComponent<Image>();

            RectTransform qrBody = DesktopUiTheme.CreateColumn("QrSubBody", modalContentRoot, 4f);
            LayoutElement qrLe = UiBuilderPrimitives.GetOrAddLayoutElement(qrBody.gameObject);
            qrLe.flexibleWidth = 1f;
            qrLe.flexibleHeight = 1f;
            mesh.QrSubBody = qrBody.gameObject;
            qrSubBodyParent = qrBody;

            GameObject meshBodyGo = new GameObject("MeshSubBody", typeof(RectTransform), typeof(LayoutElement), typeof(ScrollRect), typeof(Image));
            meshBodyGo.transform.SetParent(modalContentRoot, false);
            var meshLe = meshBodyGo.GetComponent<LayoutElement>();
            meshLe.flexibleWidth = 1f;
            meshLe.flexibleHeight = 1f;
            meshBodyGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.005f);
            mesh.MeshSubBody = meshBodyGo;

            RectTransform meshContentRt = UiBuilderPrimitives.CreateBareScrollContent(
                meshBodyGo, "MeshViewport", "MeshScrollContent", contentSpacing: 6f, viewportPadding: 0f, viewportBgAlpha: 0.005f);

            Image statsCard = UiBuilderPrimitives.CreateFeatureCard("MeshStatusCard", meshContentRt, theme, DesktopUiTheme.BorderCyan, spacing: 3f);
            UiBuilderPrimitives.GetOrAddLayoutElement(statsCard.gameObject).preferredHeight = 52f;
            mesh.MeshStatusText = UiBuilderPrimitives.CreateSectionHeader(
                "MeshStatusText", statsCard.transform, theme, "Auto-Mesh: Paused • Private LAN v3 (Zero Cloud)", DesktopUiTheme.AccentCyan, 10f);
            mesh.MeshStatsText = DesktopUiTheme.CreateText(
                "MeshStatsText", statsCard.transform, theme, "Peers: 0 active • CRDT syncs: 0 • Binary chunks: 0 (.spz/.vrma/photos)",
                9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);

            RectTransform toggleRow = DesktopUiTheme.CreateRow("MeshToggleRow", meshContentRt, 6f, 26f);
            mesh.AutoMeshToggle = DesktopUiTheme.CreateToggle("AutoMeshToggle", toggleRow, theme, "Auto-Mesh LAN", 10f, false);
            LayoutElement toggleLe = UiBuilderPrimitives.GetOrAddLayoutElement(mesh.AutoMeshToggle.gameObject);
            toggleLe.flexibleWidth = 1f;
            toggleLe.preferredHeight = 26f;
            mesh.ToggleMiniWidgetButton = DesktopUiTheme.CreateButton(
                "ToggleMiniWidgetBtn", toggleRow, theme, "Live Widget: Off",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.5f, 132f, 26f, true, out mesh.ToggleMiniWidgetLabel);

            RectTransform actionRow = DesktopUiTheme.CreateRow("MeshActionsRow", meshContentRt, 6f, 26f);
            mesh.SyncNowButton = UiBuilderPrimitives.CreateFlexButton(
                "MeshSyncNowBtn", actionRow, theme, "Sync CRDT Now", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, 26f);
            mesh.EnrollLocalPeerButton = DesktopUiTheme.CreateButton(
                "EnrollPeerBtn", actionRow, theme, "+ Pair Device", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 114f, 26f, true, out _);

            StudioQuietPulseBuilder.BuildQuietPulseCard(meshContentRt, theme, view);

            UiBuilderPrimitives.CreateSectionHeader(
                "PeersHeader", meshContentRt, theme, "Paired LAN Peers (AES-256 + HMAC-SHA256 Ephemeral Keys)", DesktopUiTheme.AccentRose, 9.5f);

            Image listBg = DesktopUiTheme.CreatePanel(
                "PeersScrollBg", meshContentRt, theme.RoundedPanelSprite,
                DesktopUiTheme.InputBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: true);
            LayoutElement listBgLe = UiBuilderPrimitives.GetOrAddLayoutElement(listBg.gameObject);
            listBgLe.flexibleWidth = 1f;
            listBgLe.minHeight = 96f;
            listBgLe.preferredHeight = 128f;

            mesh.PeersListContent = UiBuilderPrimitives.CreateBareScrollContent(
                listBg.gameObject, "Viewport", "PeersContent", contentSpacing: 5f, viewportPadding: 6f, viewportBgAlpha: 0.01f);
            mesh.PeersEmptyText = UiBuilderPrimitives.CreateWrappedText(
                "PeersEmptyText", mesh.PeersListContent, theme,
                "No paired LAN devices yet.\nScan QR on Pixel 10 Pro XL or click + Pair Device.",
                9.5f, DesktopUiTheme.TextMuted, FontStyles.Italic);

            meshBodyGo.SetActive(false);
            BuildWindowsMiniWidgetCard(canvasRoot, theme, mesh);
            return mesh;
        }

        private static void BuildWindowsMiniWidgetCard(Transform canvasRoot, DesktopUiThemeResources theme, LanMeshSyncUiView mesh)
        {
            Image card = UiBuilderPrimitives.CreateFeatureCard(
                "WindowsLiveMiniWidgetCard", canvasRoot, theme, DesktopUiTheme.BorderCyan,
                spacing: 5f, padH: 10, padV: 8, bgColor: DesktopUiTheme.FrostedGlassBg, raycastTarget: true);
            RectTransform rt = card.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = Vector2.zero;
            rt.anchoredPosition = new Vector2(18f, 92f);
            rt.sizeDelta = new Vector2(276f, 142f);

            RectTransform hdrRow = DesktopUiTheme.CreateRow("MiniHeaderRow", rt, 5f, 20f);
            mesh.MiniWidgetHeaderText = UiBuilderPrimitives.CreateSectionHeader("MiniHeaderText", hdrRow, theme, "Miyuki • Cozy", DesktopUiTheme.TextPrimary, 10.5f);
            UiBuilderPrimitives.GetOrAddLayoutElement(mesh.MiniWidgetHeaderText.gameObject).flexibleWidth = 1f;
            mesh.MiniWidgetMeshBadgeText = DesktopUiTheme.CreateText("MiniMeshBadge", hdrRow, theme, "LAN: Idle", 9f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            UiBuilderPrimitives.GetOrAddLayoutElement(mesh.MiniWidgetMeshBadgeText.gameObject).preferredWidth = 84f;
            mesh.MiniWidgetCloseBtn = DesktopUiTheme.CreateButton("MiniCloseBtn", hdrRow, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.5f, 20f, 20f, true, out _);

            RectTransform focusRow = DesktopUiTheme.CreateRow("MiniFocusRow", rt, 6f, 24f);
            mesh.MiniWidgetFocusText = DesktopUiTheme.CreateText("MiniFocusText", focusRow, theme, "Focus: 25:00 • 0m today", 10f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(mesh.MiniWidgetFocusText.gameObject).flexibleWidth = 1f;
            mesh.MiniWidgetPomodoroBtn = DesktopUiTheme.CreateButton("MiniPomoBtn", focusRow, theme, "Play", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.5f, 54f, 22f, true, out mesh.MiniWidgetPomodoroLabel);

            mesh.MiniWidgetDueText = UiBuilderPrimitives.CreateSectionHeader("MiniDueText", rt, theme, "FSRS Due Today: 0 cards", DesktopUiTheme.AccentAmber, 9.5f);
            mesh.MiniWidgetPromptText = UiBuilderPrimitives.CreateWrappedText("MiniPromptText", rt, theme, "Tap Drill to review your next due flashcard.", 9f, DesktopUiTheme.TextMuted, alignment: TextAlignmentOptions.TopLeft);
            UiBuilderPrimitives.GetOrAddLayoutElement(mesh.MiniWidgetPromptText.gameObject).preferredHeight = 24f;

            RectTransform actRow = DesktopUiTheme.CreateRow("MiniActionsRow", rt, 5f, 24f);
            mesh.MiniWidgetDrillBtn = UiBuilderPrimitives.CreateFlexButton("MiniDrillBtn", actRow, theme, "Drill Card", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.5f, 24f);
            mesh.MiniWidgetVoiceBtn = DesktopUiTheme.CreateButton("MiniVoiceBtn", actRow, theme, "Voice", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.5f, 64f, 24f, true, out _);
            mesh.MiniWidgetSyncBtn = DesktopUiTheme.CreateButton("MiniSyncBtn", actRow, theme, "Sync", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.5f, 60f, 24f, true, out _);

            mesh.MiniWidgetRoot = card.gameObject;
            mesh.MiniWidgetRoot.SetActive(false);
        }
    }
}

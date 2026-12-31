using System;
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
        public RectTransform MiniWidgetRect;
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
    /// card. Strictly SDF TextMeshProUGUI &amp; uGUI; zero Win32 P/Invoke.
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
            if (view.U14InfraView == null)
            {
                view.U14InfraView = new U14InfraUiView();
            }
            var mesh = new LanMeshSyncUiView();
            view.U14InfraView.LanMeshView = mesh;

            // Compact 2-pill switcher directly under LanSyncModal header (24px)
            RectTransform tabRow = DesktopUiTheme.CreateRow("LanSyncModeTabs", modalContentRoot, 6f, 24f);
            mesh.TabQrButton = DesktopUiTheme.CreateButton(
                "TabQrPairBtn", tabRow, theme, "QR Pair",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, null, 24f, true, out mesh.TabQrLabel);
            mesh.TabQrBg = mesh.TabQrButton.GetComponent<Image>();
            mesh.TabQrButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            mesh.TabMeshButton = DesktopUiTheme.CreateButton(
                "TabMeshPeersBtn", tabRow, theme, "Mesh Peers & Widget",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, null, 24f, true, out mesh.TabMeshLabel);
            mesh.TabMeshBg = mesh.TabMeshButton.GetComponent<Image>();
            mesh.TabMeshButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            // QR Sub-Body container (active by default — preserves existing QR UI & captures!)
            GameObject qrBodyGo = new GameObject("QrSubBody", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            qrBodyGo.transform.SetParent(modalContentRoot, false);
            var qrLe = qrBodyGo.GetComponent<LayoutElement>();
            qrLe.flexibleWidth = 1f;
            qrLe.flexibleHeight = 1f;
            var qrVlg = qrBodyGo.GetComponent<VerticalLayoutGroup>();
            qrVlg.spacing = 4f;
            qrVlg.childControlWidth = true;
            qrVlg.childControlHeight = true;
            qrVlg.childForceExpandWidth = true;
            qrVlg.childForceExpandHeight = false;
            mesh.QrSubBody = qrBodyGo;
            qrSubBodyParent = qrBodyGo.transform;

            // Mesh Sub-Body container (inactive by default; vertically scrollable so expanded F2 Quiet Pulse card never clips)
            GameObject meshBodyGo = new GameObject("MeshSubBody", typeof(RectTransform), typeof(LayoutElement), typeof(ScrollRect), typeof(Image));
            meshBodyGo.transform.SetParent(modalContentRoot, false);
            var meshLe = meshBodyGo.GetComponent<LayoutElement>();
            meshLe.flexibleWidth = 1f;
            meshLe.flexibleHeight = 1f;
            meshBodyGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.005f);
            var meshScroll = meshBodyGo.GetComponent<ScrollRect>();
            meshScroll.horizontal = false;
            meshScroll.vertical = true;
            meshScroll.movementType = ScrollRect.MovementType.Clamped;
            meshScroll.scrollSensitivity = 24f;
            mesh.MeshSubBody = meshBodyGo;

            var meshVpGo = new GameObject("MeshViewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            meshVpGo.transform.SetParent(meshBodyGo.transform, false);
            RectTransform meshVpRt = meshVpGo.GetComponent<RectTransform>();
            meshVpRt.anchorMin = Vector2.zero;
            meshVpRt.anchorMax = Vector2.one;
            meshVpRt.offsetMin = Vector2.zero;
            meshVpRt.offsetMax = Vector2.zero;
            meshVpGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.005f);
            meshScroll.viewport = meshVpRt;

            var meshContentGo = new GameObject("MeshScrollContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            meshContentGo.transform.SetParent(meshVpGo.transform, false);
            RectTransform meshContentRt = meshContentGo.GetComponent<RectTransform>();
            meshContentRt.anchorMin = new Vector2(0f, 1f);
            meshContentRt.anchorMax = new Vector2(1f, 1f);
            meshContentRt.pivot = new Vector2(0.5f, 1f);
            meshContentRt.sizeDelta = Vector2.zero;
            var meshVlg = meshContentGo.GetComponent<VerticalLayoutGroup>();
            meshVlg.spacing = 6f;
            meshVlg.childControlWidth = true;
            meshVlg.childControlHeight = true;
            meshVlg.childForceExpandWidth = true;
            meshVlg.childForceExpandHeight = false;
            meshContentGo.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            meshScroll.content = meshContentRt;

            // Frosted Mesh Status & CRDT Stats card
            Image statsCard = DesktopUiTheme.CreatePanel(
                "MeshStatusCard", meshContentGo.transform, theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: false);
            var statsVlg = statsCard.gameObject.AddComponent<VerticalLayoutGroup>();
            statsVlg.padding = new RectOffset(8, 8, 6, 6);
            statsVlg.spacing = 3f;
            statsVlg.childControlWidth = true;
            statsVlg.childControlHeight = true;
            statsVlg.childForceExpandWidth = true;
            statsVlg.childForceExpandHeight = false;
            var statsLe = statsCard.gameObject.AddComponent<LayoutElement>();
            statsLe.preferredHeight = 52f;

            mesh.MeshStatusText = DesktopUiTheme.CreateText(
                "MeshStatusText", statsCard.transform, theme,
                "Auto-Mesh: Paused • Private LAN v3 (Zero Cloud)",
                10f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            mesh.MeshStatsText = DesktopUiTheme.CreateText(
                "MeshStatsText", statsCard.transform, theme,
                "Peers: 0 active • CRDT syncs: 0 • Binary chunks: 0 (.spz/.vrma/photos)",
                9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);

            // Auto-Mesh Toggle + Live Mini-Widget Toggle row
            RectTransform toggleRow = DesktopUiTheme.CreateRow("MeshToggleRow", meshContentGo.transform, 6f, 26f);
            mesh.AutoMeshToggle = DesktopUiTheme.CreateToggle("AutoMeshToggle", toggleRow, theme, "Auto-Mesh LAN", 10f, false);
            var toggleLe = mesh.AutoMeshToggle.gameObject.AddComponent<LayoutElement>();
            toggleLe.flexibleWidth = 1f;
            toggleLe.preferredHeight = 26f;

            mesh.ToggleMiniWidgetButton = DesktopUiTheme.CreateButton(
                "ToggleMiniWidgetBtn", toggleRow, theme, "Live Widget: Off",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.5f, 132f, 26f, true, out mesh.ToggleMiniWidgetLabel);

            // Action row: Sync Now + Pair Quick Peer
            RectTransform actionRow = DesktopUiTheme.CreateRow("MeshActionsRow", meshContentGo.transform, 6f, 26f);
            mesh.SyncNowButton = DesktopUiTheme.CreateButton(
                "MeshSyncNowBtn", actionRow, theme, "Sync CRDT Now",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, null, 26f, true, out _);
            mesh.SyncNowButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            mesh.EnrollLocalPeerButton = DesktopUiTheme.CreateButton(
                "EnrollPeerBtn", actionRow, theme, "+ Pair Device",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 114f, 26f, true, out _);

            StudioQuietPulseBuilder.BuildQuietPulseCard(meshContentGo.transform, theme, view);

            DesktopUiTheme.CreateText(
                "PeersHeader", meshContentGo.transform, theme,
                "Paired LAN Peers (AES-256 + HMAC-SHA256 Ephemeral Keys)",
                9.5f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

            // Scrollable Paired Peers container
            Image listBg = DesktopUiTheme.CreatePanel(
                "PeersScrollBg", meshContentGo.transform, theme.RoundedPanelSprite,
                DesktopUiTheme.InputBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: true);
            var listBgLe = listBg.gameObject.AddComponent<LayoutElement>();
            listBgLe.flexibleWidth = 1f;
            listBgLe.minHeight = 96f;
            listBgLe.preferredHeight = 128f;

            var scroll = listBg.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 24f;

            var vpGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            vpGo.transform.SetParent(listBg.transform, false);
            RectTransform vpRt = vpGo.GetComponent<RectTransform>();
            vpRt.anchorMin = Vector2.zero;
            vpRt.anchorMax = Vector2.one;
            vpRt.offsetMin = new Vector2(6f, 6f);
            vpRt.offsetMax = new Vector2(-6f, -6f);
            vpGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f);
            scroll.viewport = vpRt;

            var contentGo = new GameObject("PeersContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(vpGo.transform, false);
            RectTransform contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.sizeDelta = Vector2.zero;
            var contentVlg = contentGo.GetComponent<VerticalLayoutGroup>();
            contentVlg.spacing = 5f;
            contentVlg.childControlWidth = true;
            contentVlg.childControlHeight = true;
            contentVlg.childForceExpandWidth = true;
            contentVlg.childForceExpandHeight = false;
            contentGo.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = contentRt;
            mesh.PeersListContent = contentRt;

            mesh.PeersEmptyText = DesktopUiTheme.CreateText(
                "PeersEmptyText", contentGo.transform, theme,
                "No paired LAN devices yet.\nScan QR on Pixel 10 Pro XL or click + Pair Device.",
                9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Italic, wrap: true);

            meshBodyGo.SetActive(false);

            // Build dockable Windows Live Mini-Widget HUD Card on Canvas root (OFF by default!)
            BuildWindowsMiniWidgetCard(canvasRoot, theme, mesh);

            return mesh;
        }

        private static void BuildWindowsMiniWidgetCard(Transform canvasRoot, DesktopUiThemeResources theme, LanMeshSyncUiView mesh)
        {
            Image card = DesktopUiTheme.CreatePanel(
                "WindowsLiveMiniWidgetCard",
                canvasRoot,
                theme.RoundedPanelSprite,
                DesktopUiTheme.FrostedGlassBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true);
            RectTransform rt = card.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = new Vector2(18f, 92f);
            rt.sizeDelta = new Vector2(276f, 142f);

            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 8);
            vlg.spacing = 5f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Row 1: Miyuki Live Widget header + Mesh badge + close
            RectTransform hdrRow = DesktopUiTheme.CreateRow("MiniHeaderRow", rt, 5f, 20f);
            mesh.MiniWidgetHeaderText = DesktopUiTheme.CreateText(
                "MiniHeaderText", hdrRow, theme, "Miyuki • Cozy",
                10.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            mesh.MiniWidgetHeaderText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            mesh.MiniWidgetMeshBadgeText = DesktopUiTheme.CreateText(
                "MiniMeshBadge", hdrRow, theme, "LAN: Idle",
                9f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            mesh.MiniWidgetMeshBadgeText.gameObject.AddComponent<LayoutElement>().preferredWidth = 84f;

            mesh.MiniWidgetCloseBtn = DesktopUiTheme.CreateButton(
                "MiniCloseBtn", hdrRow, theme, "x",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.5f, 20f, 20f, true, out _);

            // Row 2: Pomodoro timer + 1-tap Start/Pause
            RectTransform focusRow = DesktopUiTheme.CreateRow("MiniFocusRow", rt, 6f, 24f);
            mesh.MiniWidgetFocusText = DesktopUiTheme.CreateText(
                "MiniFocusText", focusRow, theme, "Focus: 25:00 • 0m today",
                10f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            mesh.MiniWidgetFocusText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            mesh.MiniWidgetPomodoroBtn = DesktopUiTheme.CreateButton(
                "MiniPomoBtn", focusRow, theme, "Play",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.5f, 54f, 22f, true, out mesh.MiniWidgetPomodoroLabel);

            // Row 3: Scrubbed FSRS due card preview (zero PII!)
            mesh.MiniWidgetDueText = DesktopUiTheme.CreateText(
                "MiniDueText", rt, theme, "FSRS Due Today: 0 cards",
                9.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            mesh.MiniWidgetPromptText = DesktopUiTheme.CreateText(
                "MiniPromptText", rt, theme, "Tap Drill to review your next due flashcard.",
                9f, DesktopUiTheme.TextMuted, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            var promptLe = mesh.MiniWidgetPromptText.gameObject.AddComponent<LayoutElement>();
            promptLe.preferredHeight = 24f;

            // Row 4: Quick actions (Drill | Voice | Sync)
            RectTransform actRow = DesktopUiTheme.CreateRow("MiniActionsRow", rt, 5f, 24f);
            mesh.MiniWidgetDrillBtn = DesktopUiTheme.CreateButton(
                "MiniDrillBtn", actRow, theme, "Drill Card",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.5f, null, 24f, true, out _);
            mesh.MiniWidgetDrillBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            mesh.MiniWidgetVoiceBtn = DesktopUiTheme.CreateButton(
                "MiniVoiceBtn", actRow, theme, "Voice",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.5f, 64f, 24f, true, out _);

            mesh.MiniWidgetSyncBtn = DesktopUiTheme.CreateButton(
                "MiniSyncBtn", actRow, theme, "Sync",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.5f, 60f, 24f, true, out _);

            mesh.MiniWidgetRoot = card.gameObject;
            mesh.MiniWidgetRect = rt;
            mesh.MiniWidgetRoot.SetActive(false);
        }
    }
}

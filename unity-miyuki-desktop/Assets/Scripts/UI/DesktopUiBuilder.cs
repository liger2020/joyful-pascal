using System;
using JoyfulPascal.Desktop.Desktop;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Procedurally constructs the entire glassmorphic SDF TextMeshProUGUI Canvas hierarchy at runtime
    /// with zero fullscreen raycast blockers so empty pixels pass clicks straight to desktop.
    /// </summary>
    public static class DesktopUiBuilder
    {
        /// <summary>
        /// Builds the complete Overlay + Studio UI hierarchy attached to <paramref name="worldCamera"/>.
        /// </summary>
        public static DesktopUiView Build(Camera worldCamera, DesktopUiThemeResources theme)
        {
            if (theme == null) throw new ArgumentNullException(nameof(theme));

            var view = new DesktopUiView();

            var canvasGo = new GameObject("MiyukiDesktopCanvas", typeof(RectTransform));
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = worldCamera;
            canvas.planeDistance = 0.45f;
            canvas.sortingOrder = 50;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(460f, 640f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1.0f;

            canvasGo.AddComponent<GraphicRaycaster>();

            view.CanvasRoot = canvasGo;
            view.Canvas = canvas;
            view.Scaler = scaler;
            view.BaseWorldCamera = worldCamera;

            Transform root = canvasGo.transform;
            BuildSpeechBubble(root, theme, view);
            BuildHoverDock(root, theme, view);
            StudioUiBuilder.BuildStudioHud(root, theme, view);
            BuildClipboardMenu(root, theme, view);
            BuildChatDrawer(root, theme, view);
            BuildTasksPopover(root, theme, view);
            SettingsDrawerBuilder.BuildSettingsDrawer(root, theme, view);
            StudioUiBuilder.BuildWardrobeModal(root, theme, view);
            StudioUiBuilder.BuildSetupWizardModal(root, theme, view);
            StudioUiBuilder.BuildMemoryMindMapModal(root, theme, view);
            StudioUiBuilder.BuildMcpBridgeModal(root, theme, view);
            StudioUiBuilder.BuildLanSyncModal(root, theme, view);
            StudioUiBuilder.BuildDanceStudioModal(root, theme, view);
            StudioUiBuilder.BuildImportCalibrationModal(root, theme, view);
            StudioUiBuilder.BuildRosterAndGroupModal(root, theme, view);
            StudioUiBuilder.BuildWatchAlongAndRagModal(root, theme, view);
            StudioUiBuilder.BuildCreativeStudioModal(root, theme, view);
            BuildTooltip(root, theme, view);

            view.SpeechBubbleRoot.SetActive(false);
            view.ClipboardMenuRoot.SetActive(false);
            view.ChatDrawerRoot.SetActive(false);
            view.TasksPopoverRoot.SetActive(false);
            view.SettingsDrawerRoot.SetActive(false);
            view.WardrobeModalRoot.SetActive(false);
            if (view.SetupWizardRoot != null) view.SetupWizardRoot.SetActive(false);
            if (view.MemoryMindMapModalRoot != null) view.MemoryMindMapModalRoot.SetActive(false);
            if (view.McpBridgeModalRoot != null) view.McpBridgeModalRoot.SetActive(false);
            if (view.LanSyncModalRoot != null) view.LanSyncModalRoot.SetActive(false);
            if (view.DanceStudioModalRoot != null) view.DanceStudioModalRoot.SetActive(false);
            if (view.ImportCalibrationModalRoot != null) view.ImportCalibrationModalRoot.SetActive(false);
            if (view.RosterGroupModalRoot != null) view.RosterGroupModalRoot.SetActive(false);
            if (view.WatchAlongRagModalRoot != null) view.WatchAlongRagModalRoot.SetActive(false);
            if (view.CreativeStudioView?.Root != null) view.CreativeStudioView.Root.SetActive(false);
            view.TooltipRoot.SetActive(false);
            view.ApplyWindowLayout(DesktopWindowMode.Overlay);
            SetLayerRecursively(canvasGo, 5); // Unity built-in "UI" layer

            return view;
        }

        internal static Camera EnsureUiOverlayCamera(Camera baseCam, Camera existingOverlay = null)
        {
            if (baseCam == null) return null;

            baseCam.cullingMask &= ~(1 << 5);
            UniversalAdditionalCameraData baseData = baseCam.GetUniversalAdditionalCameraData();
            if (baseData != null && baseData.renderType != CameraRenderType.Base)
            {
                baseData.renderType = CameraRenderType.Base;
            }

            Camera uiCam = existingOverlay;
            if (uiCam == null)
            {
                Transform found = baseCam.transform.Find("MiyukiUiOverlayCamera");
                if (found != null) uiCam = found.GetComponent<Camera>();
            }
            if (uiCam == null)
            {
                var go = new GameObject("MiyukiUiOverlayCamera");
                go.transform.SetParent(baseCam.transform, false);
                uiCam = go.AddComponent<Camera>();
            }

            uiCam.cullingMask = 1 << 5;
            uiCam.clearFlags = CameraClearFlags.Depth;
            uiCam.orthographic = true;
            uiCam.orthographicSize = 3.6f;
            uiCam.nearClipPlane = 0.03f;
            uiCam.farClipPlane = 10f;
            uiCam.depth = baseCam.depth + 10f;
            uiCam.targetTexture = null;

            UniversalAdditionalCameraData uiData = uiCam.GetUniversalAdditionalCameraData();
            if (uiData != null)
            {
                uiData.renderType = CameraRenderType.Overlay;
                uiData.renderPostProcessing = false;
                uiData.requiresColorOption = CameraOverrideOption.Off;
                uiData.requiresDepthOption = CameraOverrideOption.Off;
            }

            if (baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
            {
                baseData.cameraStack.Add(uiCam);
            }

            return uiCam;
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            Transform tf = go.transform;
            for (int i = 0; i < tf.childCount; i++)
            {
                SetLayerRecursively(tf.GetChild(i).gameObject, layer);
            }
        }

        private static void BuildTooltip(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image pill = DesktopUiTheme.CreatePanel(
                "StudioHoverTooltip",
                root,
                theme.PillSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: false);

            RectTransform rt = pill.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(80f, 24f);

            view.TooltipText = DesktopUiTheme.CreateText(
                "TooltipText",
                rt,
                theme,
                string.Empty,
                10.5f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                FontStyles.Bold);
            DesktopUiTheme.StretchFill(view.TooltipText.rectTransform, 6f, 2f);

            view.TooltipRoot = pill.gameObject;
            view.TooltipRect = rt;
        }

        private static void BuildSpeechBubble(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image panel = DesktopUiTheme.CreatePanel(
                "SpeechBubble",
                root,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = panel.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -10f);
            rt.sizeDelta = new Vector2(410f, 76f);

            var cg = panel.gameObject.AddComponent<CanvasGroup>();
            DesktopUiTheme.AttachSpringPanel(panel.gameObject);
            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 8, 10);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            RectTransform headerRow = DesktopUiTheme.CreateRow("HeaderRow", rt, spacing: 6f, preferredHeight: 20f);
            Image badgePill = DesktopUiTheme.CreatePanel(
                "EmotionBadge",
                headerRow,
                theme.PillSprite,
                DesktopUiTheme.AccentCyanSoft,
                raycastTarget: false);
            var badgeLe = badgePill.gameObject.AddComponent<LayoutElement>();
            badgeLe.flexibleWidth = 1f;
            badgeLe.preferredHeight = 20f;

            view.SpeechBadgeText = DesktopUiTheme.CreateText(
                "BadgeText",
                badgePill.transform,
                theme,
                "MIYUKI • neutral / Idle",
                11f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            DesktopUiTheme.StretchFill(view.SpeechBadgeText.rectTransform, 8f, 0f);

            view.SpeechCloseButton = DesktopUiTheme.CreateButton(
                "CloseSpeechBtn",
                headerRow,
                theme,
                "x",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextMuted,
                fontSize: 11f,
                preferredWidth: 22f,
                preferredHeight: 20f,
                pill: true,
                out _);

            view.SpeechBodyText = DesktopUiTheme.CreateText(
                "BodyText",
                rt,
                theme,
                string.Empty,
                13f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                FontStyles.Normal,
                wrap: true);
            var bodyLe = view.SpeechBodyText.gameObject.AddComponent<LayoutElement>();
            bodyLe.minHeight = 20f;

            view.SpeechBubbleRoot = panel.gameObject;
            view.SpeechBubbleRect = rt;
            view.SpeechBubbleGroup = cg;
        }

        private static void BuildHoverDock(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image dock = DesktopUiTheme.CreatePanel(
                "HoverActionDock",
                root,
                theme.PillSprite,
                DesktopUiTheme.DockPillBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = dock.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 10f);
            rt.sizeDelta = new Vector2(440f, 42f);

            var cg = dock.gameObject.AddComponent<CanvasGroup>();
            var hlg = dock.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(5, 5, 5, 5);
            hlg.spacing = 2f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            view.DockChatButton = DesktopUiTheme.CreateButton("DockChatBtn", rt, theme, "Chat", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 34f, 30f, true, out _);
            view.DockClipButton = DesktopUiTheme.CreateButton("DockClipBtn", rt, theme, "Clip", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 30f, 30f, true, out _);
            view.DockTasksButton = DesktopUiTheme.CreateButton("DockTasksBtn", rt, theme, "Tasks", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 36f, 30f, true, out _);
            view.DockPomoButton = DesktopUiTheme.CreateButton("DockPomoBtn", rt, theme, "Pomo 25:00", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 10f, 68f, 30f, true, out view.DockPomoLabel);
            DesktopUiTheme.ApplyTabularNumerals(view.DockPomoLabel);
            view.DockStudioButton = DesktopUiTheme.CreateButton("DockStudioBtn", rt, theme, "Studio", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 44f, 30f, true, out view.DockStudioLabel);
            view.DockDanceButton = DesktopUiTheme.CreateButton("DockDanceBtn", rt, theme, "Dance", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 26f, 30f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.DockDanceButton, "Dance", DesktopUiTheme.AccentCyan, 13f, iconOnly: true);
            DesktopUiTheme.AttachTooltip(view.DockDanceButton, "Dance Mode", view);
            view.DockWardrobeButton = DesktopUiTheme.CreateButton("DockWardrobeBtn", rt, theme, "Wardrobe", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 26f, 30f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.DockWardrobeButton, "Wardrobe", DesktopUiTheme.AccentRose, 13f, iconOnly: true);
            DesktopUiTheme.AttachTooltip(view.DockWardrobeButton, "Wardrobe", view);
            view.DockLangButton = DesktopUiTheme.CreateButton("DockLangBtn", rt, theme, "EN", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 26f, 30f, true, out view.DockLangLabel);
            view.DockTtsButton = DesktopUiTheme.CreateButton("DockTtsBtn", rt, theme, "TTS", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 30f, 30f, true, out view.DockTtsLabel);
            view.DockGearButton = DesktopUiTheme.CreateButton("DockGearBtn", rt, theme, "Settings", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 26f, 30f, true, out _);
            UiVectorIconFactory.AttachIconToButton(view.DockGearButton, "Gear", DesktopUiTheme.TextPrimary, 12f, iconOnly: true);
            DesktopUiTheme.AttachTooltip(view.DockGearButton, "Settings", view);
            view.DockTrayButton = DesktopUiTheme.CreateButton("DockTrayBtn", rt, theme, "Tray", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 32f, 30f, true, out _);

            view.HoverDockRoot = dock.gameObject;
            view.HoverDockRect = rt;
            view.HoverDockGroup = cg;
        }

        private static void BuildClipboardMenu(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image panel = DesktopUiTheme.CreatePanel(
                "ClipboardSubMenu",
                root,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = panel.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(-104f, 58f);
            rt.sizeDelta = new Vector2(218f, 208f);
            DesktopUiTheme.AttachSpringPanel(panel.gameObject);

            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 10);
            vlg.spacing = 5f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 4f, 22f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Clipboard Assist", 12f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ClipCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 22f, 20f, true, out _);

            view.ClipSummarizeButton = DesktopUiTheme.CreateButton("SummarizeBtn", rt, theme, "Summarize", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 12f, null, 26f, false, out _);
            view.ClipExplainButton = DesktopUiTheme.CreateButton("ExplainBtn", rt, theme, "Explain Code", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 12f, null, 26f, false, out _);
            view.ClipProofreadButton = DesktopUiTheme.CreateButton("ProofreadBtn", rt, theme, "Proofread", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 12f, null, 26f, false, out _);
            view.ClipTranslateButton = DesktopUiTheme.CreateButton("TranslateBtn", rt, theme, "Translate", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 12f, null, 26f, false, out _);

            RectTransform askRow = DesktopUiTheme.CreateRow("CustomAskRow", rt, 4f, 28f);
            view.ClipCustomInput = DesktopUiTheme.CreateInputField("CustomInput", askRow, theme, "Custom question...", 11f, false, 28f);
            view.ClipCustomAskButton = DesktopUiTheme.CreateButton("AskBtn", askRow, theme, "Ask", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 42f, 28f, false, out _);

            view.ClipboardMenuRoot = panel.gameObject;
            view.ClipboardMenuRect = rt;
        }

        private static void BuildChatDrawer(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image panel = DesktopUiTheme.CreatePanel(
                "ChatDrawer",
                root,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = panel.rectTransform;
            DesktopUiTheme.AttachSpringPanel(panel.gameObject);
            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 4f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Miyuki Chat", 12f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.ChatStatusBadgeBg = DesktopUiTheme.CreatePanel("StatusBadge", header, theme.PillSprite, DesktopUiTheme.AccentCyanSoft, raycastTarget: false);
            var badgeLe = view.ChatStatusBadgeBg.gameObject.AddComponent<LayoutElement>();
            badgeLe.preferredWidth = 102f;
            badgeLe.preferredHeight = 20f;
            view.ChatStatusBadgeText = DesktopUiTheme.CreateText("StatusText", view.ChatStatusBadgeBg.transform, theme, "Offline Persona", 9f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.Center, FontStyles.Bold);
            DesktopUiTheme.StretchFill(view.ChatStatusBadgeText.rectTransform, 6f, 0f);

            view.ChatConnectLlmButton = DesktopUiTheme.CreateButton("ConnectLlmBtn", header, theme, "Connect LLM", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9f, 68f, 20f, true, out view.ChatConnectLlmLabel);
            view.ChatMemoryMapButton = DesktopUiTheme.CreateButton("MemoryMapBtn", header, theme, "Mind Map", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9f, 56f, 20f, true, out _);
            view.ChatCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 22f, 20f, true, out _);

            view.ChatScrollRect = DesktopUiTheme.CreateScrollView("ChatHistoryScroll", rt, theme, DesktopUiTheme.InputBg, out view.ChatHistoryContent);
            var scrollLe = view.ChatScrollRect.gameObject.AddComponent<LayoutElement>();
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 160f;

            RectTransform chipsRow = DesktopUiTheme.CreateRow("GestureChips", rt, 4f, 24f);
            string[] chips = { "Wave", "Peace", "Nod", "Think", "Bow" };
            for (int i = 0; i < chips.Length; i++)
            {
                string chip = chips[i];
                Button chipBtn = DesktopUiTheme.CreateButton(
                    $"Chip_{chip}",
                    chipsRow,
                    theme,
                    chip,
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.AccentRose,
                    fontSize: 10f,
                    preferredWidth: null,
                    preferredHeight: 22f,
                    pill: true,
                    out _);
                chipBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                view.ChatGestureChips[chip] = chipBtn;
            }

            RectTransform inputRow = DesktopUiTheme.CreateRow("InputRow", rt, 6f, 32f);
            view.ChatInputField = DesktopUiTheme.CreateInputField("ChatInput", inputRow, theme, "Ask Miyuki anything...", 12f, false, 32f);
            view.ChatSendButton = DesktopUiTheme.CreateButton("SendBtn", inputRow, theme, "Send", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 12f, 62f, 32f, false, out _);

            view.ChatDrawerRoot = panel.gameObject;
            view.ChatDrawerRect = rt;
        }

        private static void BuildTasksPopover(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image panel = DesktopUiTheme.CreatePanel(
                "TasksPopover",
                root,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelDeepBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = panel.rectTransform;
            DesktopUiTheme.AttachSpringPanel(panel.gameObject);
            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 10);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Tasks & Reminders", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.TasksCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            Image banner = DesktopUiTheme.CreatePanel("ReminderBanner", rt, theme.RoundedPanelSprite, DesktopUiTheme.AccentRoseSoft, theme.RoundedBorderSprite, DesktopUiTheme.AccentRose, raycastTarget: true);
            var bannerVlg = banner.gameObject.AddComponent<VerticalLayoutGroup>();
            bannerVlg.padding = new RectOffset(8, 8, 6, 6);
            bannerVlg.spacing = 4f;
            bannerVlg.childForceExpandWidth = true;
            bannerVlg.childForceExpandHeight = false;
            bannerVlg.childControlWidth = true;
            bannerVlg.childControlHeight = true;
            view.ActiveReminderTitleText = DesktopUiTheme.CreateText("Title", banner.transform, theme, "Reminder Due!", 12f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            RectTransform bannerBtns = DesktopUiTheme.CreateRow("BannerBtns", banner.transform, 6f, 24f);
            view.ActiveReminderSnoozeButton = DesktopUiTheme.CreateButton("SnoozeBtn", bannerBtns, theme, "Snooze 5m", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 11f, 88f, 24f, true, out _);
            view.ActiveReminderDismissButton = DesktopUiTheme.CreateButton("DismissBtn", bannerBtns, theme, "Dismiss", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 76f, 24f, true, out _);
            banner.gameObject.SetActive(false);
            view.ActiveReminderBanner = banner.gameObject;

            Image pomoStrip = DesktopUiTheme.CreatePanel("PomodoroStrip", rt, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, raycastTarget: false);
            var pomoHlg = pomoStrip.gameObject.AddComponent<HorizontalLayoutGroup>();
            pomoHlg.padding = new RectOffset(8, 8, 4, 4);
            pomoHlg.spacing = 4f;
            pomoHlg.childAlignment = TextAnchor.MiddleLeft;
            pomoHlg.childForceExpandWidth = false;
            pomoHlg.childForceExpandHeight = false;
            pomoHlg.childControlWidth = true;
            pomoHlg.childControlHeight = true;
            pomoStrip.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;

            view.PomodoroStatusText = DesktopUiTheme.CreateText("PomoStatus", pomoStrip.transform, theme, "Focus Idle • 25:00", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            view.PomodoroStatusText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.PomodoroStartPauseButton = DesktopUiTheme.CreateButton("StartPauseBtn", pomoStrip.transform, theme, "Start", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 52f, 24f, true, out view.PomodoroStartPauseLabel);
            view.PomodoroSkipButton = DesktopUiTheme.CreateButton("SkipBtn", pomoStrip.transform, theme, "Skip", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 42f, 24f, true, out _);
            view.PomodoroResetButton = DesktopUiTheme.CreateButton("ResetBtn", pomoStrip.transform, theme, "Reset", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 46f, 24f, true, out _);

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("TasksScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform scrollContent);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            DesktopUiTheme.CreateText("TodoSecLabel", scrollContent, theme, "Quick To-Do Checklist", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform todoAddRow = DesktopUiTheme.CreateRow("TodoAddRow", scrollContent, 6f, 30f);
            view.TodoInputField = DesktopUiTheme.CreateInputField("TodoInput", todoAddRow, theme, "Add a task...", 12f, false, 30f);
            view.TodoAddButton = DesktopUiTheme.CreateButton("TodoAddBtn", todoAddRow, theme, "Add", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 50f, 30f, false, out _);

            view.TodosListContent = DesktopUiTheme.CreateColumn("TodosList", scrollContent, 4f);

            DesktopUiTheme.CreateText("RemSecLabel", scrollContent, theme, "Timed & Wellness Reminders", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.ReminderInputField = DesktopUiTheme.CreateInputField("ReminderInput", scrollContent, theme, "Reminder title (e.g. Check oven)", 12f, false, 30f);

            RectTransform remBtnsRow = DesktopUiTheme.CreateRow("RemBtnsRow", scrollContent, 6f, 26f);
            view.Reminder15Button = DesktopUiTheme.CreateButton("Rem15Btn", remBtnsRow, theme, "Remind 15m", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, true, out _);
            view.Reminder15Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.Reminder30Button = DesktopUiTheme.CreateButton("Rem30Btn", remBtnsRow, theme, "Remind 30m", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, true, out _);
            view.Reminder30Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.HydrationToggle = DesktopUiTheme.CreateToggle("HydrationToggle", scrollContent, theme, "Recurring Hydration Reminder (45m)", 12f, false);
            view.RemindersListContent = DesktopUiTheme.CreateColumn("RemindersList", scrollContent, 4f);

            view.TasksPopoverRoot = panel.gameObject;
            view.TasksPopoverRect = rt;
        }
    }
}

using JoyfulPascal.Desktop.AI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Builds Studio feature modals: Wardrobe &amp; .vrm Closet, Setup &amp; Health Wizard,
    /// Memory Mind Map, Local MCP Bridge, and Encrypted LAN QR Sync.
    /// </summary>
    internal static class StudioFeatureModalsBuilder
    {
        private static readonly (string label, LlmBackendKind kind)[] WizardBackends =
        {
            ("LM Studio", LlmBackendKind.LmStudio),
            ("Ollama", LlmBackendKind.Ollama),
            ("llama.cpp", LlmBackendKind.LlamaCpp)
        };

        /// <summary>
        /// Builds the Hybrid Wardrobe &amp; External .vrm Closet modal.
        /// </summary>
        internal static void BuildWardrobeModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "WardrobeModal", 404f, 536f, 4f, 6f, out GameObject rootGo);
            UiBuilderPrimitives.CreateModalHeader(rt, theme, "Wardrobe 2.0 & Fabric Studio", out view.WardrobeCloseButton);

            ScrollRect mainScroll = DesktopUiTheme.CreateScrollView("WardrobeMainScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform body);
            LayoutElement scrollLe = UiBuilderPrimitives.GetOrAddLayoutElement(mainScroll.gameObject);
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 200f;
            var bodyVlg = body.GetComponent<VerticalLayoutGroup>();
            if (bodyVlg != null) bodyVlg.spacing = 4f;

            UiBuilderPrimitives.CreateSectionHeader("BuiltInHdr", body, theme, "Built-In Outfits (0 ms Swap)", DesktopUiTheme.AccentCyan);
            UiBuilderPrimitives.AddButtonGrid(body, theme, new[]
            {
                ("Honor Uniform", "honor"), ("Study Dress Shirt", "dress_shirt"),
                ("Cozy Knit", "cozy_knit"), ("Crystal Idol", "crystal_idol")
            }, 2, DesktopUiTheme.TextPrimary, view.WardrobeOutfitButtons);

            RectTransform accRow = DesktopUiTheme.CreateRow("AccRow", body, 4f, 25f);
            view.WardrobeGlassesButton = UiBuilderPrimitives.CreateFlexButton("GlassesBtn", accRow, theme, "Study Glasses: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.5f, 24f, out view.WardrobeGlassesLabel, pill: false);
            view.WardrobeHeadphonesButton = UiBuilderPrimitives.CreateFlexButton("HeadphonesBtn", accRow, theme, "Headphones: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.5f, 24f, out view.WardrobeHeadphonesLabel, pill: false);

            RectTransform autoRow = DesktopUiTheme.CreateRow("AutoAttireRow", body, 4f, 24f);
            view.WardrobeAutoAttireButton = UiBuilderPrimitives.CreateFlexButton("AutoAttireBtn", autoRow, theme, "Smart Auto-Attire: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 23f, out view.WardrobeAutoAttireLabel, pill: false);

            view.WardrobeStudioView = StudioWardrobe20Builder.BuildWardrobe20Section(body, theme, mainScroll);

            UiBuilderPrimitives.CreateSectionHeader("ExternalHdr", body, theme, "Saved External .vrm Outfit Slots", DesktopUiTheme.AccentEmerald);
            RectTransform slotActions = DesktopUiTheme.CreateRow("SlotActionsRow", body, 6f, 25f);
            view.WardrobeImportVrmButton = UiBuilderPrimitives.CreateFlexButton("ImportVrmBtn", slotActions, theme, "+ Import .vrm", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 24f);
            view.WardrobeReturnBuiltInButton = UiBuilderPrimitives.CreateFlexButton("ReturnBuiltInBtn", slotActions, theme, "Built-In Wardrobe", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, 24f);

            view.WardrobeStatusText = DesktopUiTheme.CreateText("WardrobeStatus", body, theme, "Active: Academy Honor Uniform (Built-in)", 9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            UiBuilderPrimitives.GetOrAddLayoutElement(view.WardrobeStatusText.gameObject).preferredHeight = 16f;
            view.WardrobeSlotsContent = DesktopUiTheme.CreateColumn("WardrobeSlotsColumn", body, 4f);

            view.WardrobeModalRoot = rootGo;
            view.WardrobeModalRect = rt;
        }

        /// <summary>
        /// Builds the Setup &amp; Health Wizard modal.
        /// </summary>
        internal static void BuildSetupWizardModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "SetupWizardModal", 404f, 456f, 10f, 6f, out GameObject rootGo);
            UiBuilderPrimitives.CreateModalHeader(rt, theme, "Setup & Health Wizard", out view.SetupWizardCloseButton);

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("SetupWizardScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform content);
            UiBuilderPrimitives.GetOrAddLayoutElement(scroll.gameObject).flexibleHeight = 1f;
            var contentVlg = content.GetComponent<VerticalLayoutGroup>();
            if (contentVlg != null) contentVlg.spacing = 3f;

            UiBuilderPrimitives.CreateSectionHeader("LlmHdr", content, theme, "1. Local LLM Engine (Loopback Only)", DesktopUiTheme.AccentCyan, 11f);
            RectTransform backendRow = DesktopUiTheme.CreateRow("BackendRow", content, 4f, 23f);
            view.WizardBackendButtons.Clear();
            UiBuilderPrimitives.PopulateChipRow(backendRow, theme, WizardBackends, "Btn_", DesktopUiTheme.TextPrimary, 10f, 22f, view.WizardBackendButtons);

            view.WizardModelModeButton = DesktopUiTheme.CreateButton("ModelModeBtn", content, theme, "Model Mode: Fast Chat", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10.5f, null, 22f, true, out view.WizardModelModeLabel);
            view.WizardLlmStatusText = UiBuilderPrimitives.CreateWrappedText("WizardLlmStatus", content, theme, "LLM: Offline Persona", 10.5f, DesktopUiTheme.AccentAmber, FontStyles.Bold);
            view.WizardLlmUrlInput = DesktopUiTheme.CreateInputField("WizardLlmUrlInput", content, theme, "http://127.0.0.1:1234", 11f, false, 24f);
            view.WizardLlmUrlStatusText = UiBuilderPrimitives.CreateWrappedText("WizardLlmUrlStatus", content, theme, "Valid loopback URL", 9.5f, DesktopUiTheme.AccentEmerald);
            view.WizardDiscoverWarmupButton = DesktopUiTheme.CreateButton("DiscoverWarmupBtn", content, theme, "Discover & Warmup (<500ms)", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, null, 23f, true, out _);

            UiBuilderPrimitives.CreateSectionHeader("VoiceHdr", content, theme, "2. Voice TTS Engine (Kokoro / VOICEVOX / SAPI)", DesktopUiTheme.AccentCyan, 11f);
            RectTransform voiceRow = DesktopUiTheme.CreateRow("VoiceRow", content, 6f, 24f);
            view.WizardVoiceStatusText = UiBuilderPrimitives.CreateWrappedText("WizardVoiceStatus", voiceRow, theme, "Voice: EN • Kokoro", 10.5f, DesktopUiTheme.AccentAmber, FontStyles.Bold);
            UiBuilderPrimitives.GetOrAddLayoutElement(view.WizardVoiceStatusText.gameObject).flexibleWidth = 1f;
            view.WizardTestVoiceButton = DesktopUiTheme.CreateButton("WizardTestVoiceBtn", voiceRow, theme, "Test Voice", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 88f, 22f, true, out _);

            UiBuilderPrimitives.CreateSectionHeader("WhisperHdr", content, theme, "3. Whisper STT & Push-to-Talk", DesktopUiTheme.AccentRose, 11f);
            view.WizardWhisperStatusText = UiBuilderPrimitives.CreateWrappedText("WizardWhisperStatus", content, theme, "Whisper STT: Idle", 10.5f, DesktopUiTheme.AccentAmber, FontStyles.Bold);
            view.WizardWhisperUrlInput = DesktopUiTheme.CreateInputField("WizardWhisperUrlInput", content, theme, "http://127.0.0.1:8178", 11f, false, 24f);
            view.WizardWhisperUrlStatusText = UiBuilderPrimitives.CreateWrappedText("WizardWhisperUrlStatus", content, theme, "Valid loopback URL", 9.5f, DesktopUiTheme.AccentEmerald);
            view.WizardCheckWhisperButton = DesktopUiTheme.CreateButton("CheckWhisperBtn", content, theme, "Check Whisper", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10.5f, null, 22f, true, out _);
            view.WizardPushToTalkToggle = DesktopUiTheme.CreateToggle("WizardPttToggle", content, theme, "Push-to-Talk (Ctrl+Shift+Space) + Barge-In", 11f, false);

            UiBuilderPrimitives.CreateSectionHeader("QuietHdr", content, theme, "4. Quiet Companion Reactions", DesktopUiTheme.AccentEmerald, 11f);
            view.WizardQuietReactionsToggle = DesktopUiTheme.CreateToggle("WizardQuietToggle", content, theme, "Quiet Focus Stretch & Late-Night Warmth", 11f, false);
            UiBuilderPrimitives.CreateWrappedText(
                "WizardTips", content, theme,
                "Offline Setup Tips: LM Studio (127.0.0.1:1234), Ollama (127.0.0.1:11434), llama.cpp (127.0.0.1:8080), Whisper (127.0.0.1:8178). Zero cloud telemetry.",
                9.5f, DesktopUiTheme.TextMuted, alignment: TextAlignmentOptions.TopLeft);

            view.SetupWizardRoot = rootGo;
            view.SetupWizardRect = rt;
        }

        /// <summary>
        /// Builds the Memory Mind Map modal.
        /// </summary>
        internal static void BuildMemoryMindMapModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "MemoryMindMapModal", 404f, 456f, 10f, 6f, out GameObject rootGo);

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Memory Mind Map", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            UiBuilderPrimitives.GetOrAddLayoutElement(title.gameObject).flexibleWidth = 1f;
            DesktopUiTheme.CreateButton("ScrapbookJumpBtn", header, theme, "Scrapbook", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.5f, 70f, 22f, true, out _);
            view.MemoryMapDistillButton = DesktopUiTheme.CreateButton("DistillNowBtn", header, theme, "Distill Now", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 82f, 22f, true, out _);
            view.MemoryMapCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            view.MemoryMapStatsText = UiBuilderPrimitives.CreateSectionHeader("StatsText", rt, theme, "0 memory blocks  •  Idle distillation: On", DesktopUiTheme.AccentCyan, 10f, preferredHeight: 16f);

            RectTransform filterRow = DesktopUiTheme.CreateRow("FilterRow", rt, 4f, 24f);
            view.MemoryMapFilterButtons.Clear();
            string[] filters = { "All", "Identity", "Preferences", "Projects", "Milestones" };
            for (int i = 0; i < filters.Length; i++)
            {
                string key = filters[i];
                view.MemoryMapFilterButtons[key] = UiBuilderPrimitives.CreateFlexButton(
                    $"Filter_{key}", filterRow, theme, key,
                    i == 0 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    i == 0 ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary, 9.5f, 22f);
            }

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("MemoryMapScroll", rt, theme, DesktopUiTheme.InputBg, out view.MemoryMapListContent);
            UiBuilderPrimitives.GetOrAddLayoutElement(scroll.gameObject).flexibleHeight = 1f;

            RectTransform addRow = DesktopUiTheme.CreateRow("AddMemoryRow", rt, 4f, 28f);
            view.MemoryMapAddCategoryButton = DesktopUiTheme.CreateButton("AddCatBtn", addRow, theme, "Preferences", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.5f, 80f, 28f, true, out view.MemoryMapAddCategoryLabel);
            view.MemoryMapInputField = DesktopUiTheme.CreateInputField("MemoryAddInput", addRow, theme, "Add fact...", 11f, false, 28f);
            view.MemoryMapAddButton = DesktopUiTheme.CreateButton("AddFactBtn", addRow, theme, "Add", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 46f, 28f, false, out _);

            view.MemoryMindMapModalRoot = rootGo;
            view.MemoryMindMapModalRect = rt;
        }

        /// <summary>
        /// Builds the Local Tools (MCP) &amp; Briefings modal.
        /// </summary>
        internal static void BuildMcpBridgeModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "McpBridgeModal", 404f, 456f, 10f, 6f, out GameObject rootGo);
            UiBuilderPrimitives.CreateModalHeader(rt, theme, "Local Tools (MCP) & Briefings", out view.McpCloseButton);

            Image consentCard = UiBuilderPrimitives.CreateFeatureCard(
                "McpConsentCard", rt, theme, DesktopUiTheme.AccentRose, bgColor: DesktopUiTheme.AccentRoseSoft, raycastTarget: true);
            view.McpConsentSummaryText = UiBuilderPrimitives.CreateWrappedText(
                "ConsentSummary", consentCard.transform, theme, "Tool consent requested", 10.5f, DesktopUiTheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.TopLeft);
            StudioU14InfraBuilder.BuildMcpConsentTaintAndDryRun(consentCard.transform, theme, view);

            RectTransform cBtns = DesktopUiTheme.CreateRow("ConsentBtns", consentCard.transform, 4f, 24f);
            view.McpApproveOnceButton = UiBuilderPrimitives.CreateFlexButton("ApproveOnceBtn", cBtns, theme, "Approve Once", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, 24f);
            view.McpAllowReadOnlyButton = UiBuilderPrimitives.CreateFlexButton("AllowReadOnlyBtn", cBtns, theme, "Allow Read-Only", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 24f);
            view.McpDenyButton = DesktopUiTheme.CreateButton("DenyBtn", cBtns, theme, "Deny", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9.5f, 54f, 24f, true, out _);
            consentCard.gameObject.SetActive(false);
            view.McpConsentCardRoot = consentCard.gameObject;

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("McpScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform content);
            UiBuilderPrimitives.GetOrAddLayoutElement(scroll.gameObject).flexibleHeight = 1f;
            var contentVlg = content.GetComponent<VerticalLayoutGroup>();
            if (contentVlg != null) contentVlg.spacing = 4f;

            UiBuilderPrimitives.CreateSectionHeader("PathsHdr", content, theme, "Approved Local Paths (Permission-Gated)", DesktopUiTheme.AccentCyan);

            RectTransform icsRow = DesktopUiTheme.CreateRow("IcsRow", content, 4f, 26f);
            view.McpIcsPathInput = DesktopUiTheme.CreateInputField("IcsPathInput", icsRow, theme, "Calendar .ics file path...", 10f, false, 26f);
            view.McpIcsBrowseButton = DesktopUiTheme.CreateButton("IcsBrowseBtn", icsRow, theme, "Browse", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.2f, 52f, 26f, true, out _);
            view.McpIcsTestButton = DesktopUiTheme.CreateButton("IcsTestBtn", icsRow, theme, "Check .ics", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, 66f, 26f, true, out _);

            RectTransform gitRow = DesktopUiTheme.CreateRow("GitRow", content, 4f, 26f);
            view.McpGitPathInput = DesktopUiTheme.CreateInputField("GitPathInput", gitRow, theme, "Local git workspace dir...", 10f, false, 26f);
            view.McpGitTestButton = DesktopUiTheme.CreateButton("GitTestBtn", gitRow, theme, "Check Git", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 70f, 26f, true, out _);

            RectTransform notesRow = DesktopUiTheme.CreateRow("NotesRow", content, 4f, 26f);
            view.McpNotesDirInput = DesktopUiTheme.CreateInputField("NotesDirInput", notesRow, theme, "Markdown study notes folder...", 10f, false, 26f);
            view.McpNotesTestButton = DesktopUiTheme.CreateButton("NotesTestBtn", notesRow, theme, "Search", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, 70f, 26f, true, out _);

            UiBuilderPrimitives.CreateSectionHeader("BriefingHdr", content, theme, "Opt-In Daily Briefings", DesktopUiTheme.AccentRose);
            view.McpDailyBriefingToggle = DesktopUiTheme.CreateToggle("DailyBriefingToggle", content, theme, "Auto Morning (08:00) & Evening (20:00) Briefings", 10.5f, false);
            RectTransform briefRow = DesktopUiTheme.CreateRow("BriefingRow", content, 6f, 24f);
            view.McpMorningBriefingButton = UiBuilderPrimitives.CreateFlexButton("MorningBriefBtn", briefRow, theme, "Morning Briefing", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 24f);
            view.McpEveningBriefingButton = UiBuilderPrimitives.CreateFlexButton("EveningBriefBtn", briefRow, theme, "Evening Wrap-Up", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 24f);

            view.McpStatusText = UiBuilderPrimitives.CreateWrappedText("McpStatusText", content, theme, "All local MCP tools default to AskBeforeRun.", 10f, DesktopUiTheme.AccentEmerald);

            UiBuilderPrimitives.CreateHeaderActionRow(
                "McpPermHdrRow", content, theme,
                "PermHdr", "Tool Permissions", DesktopUiTheme.AccentAmber,
                "McpResetAllPermsBtn", "Reset All", DesktopUiTheme.AccentRose, 64f,
                out view.McpResetAllPermissionsButton, out _,
                rowSpacing: 4f, rowHeight: 22f, titleFontSize: 10.5f, buttonFontSize: 9.0f, buttonHeight: 20f);
            view.McpPermissionsListContent = DesktopUiTheme.CreateColumn("McpPermissionsList", content, 3f);

            StudioU14InfraBuilder.BuildMcpUndoJournalSection(content, theme, view);

            UiBuilderPrimitives.CreateSectionHeader("AuditHdr", content, theme, "Recent Tool Audit Log", DesktopUiTheme.AccentCyan);
            view.McpAuditListContent = DesktopUiTheme.CreateColumn("McpAuditList", content, 3f);

            view.McpBridgeModalRoot = rootGo;
            view.McpBridgeModalRect = rt;
        }

        /// <summary>
        /// Builds the Encrypted LAN QR Sync modal.
        /// </summary>
        internal static void BuildLanSyncModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "LanSyncModal", 404f, 456f, 10f, 6f, out GameObject rootGo);
            UiBuilderPrimitives.CreateModalHeader(rt, theme, "Encrypted LAN Sync & Mesh", out view.LanSyncCloseButton);

            StudioLanMeshWidgetBuilder.BuildSubTabSwitcherAndMeshBody(rt, parent, theme, view, out Transform qrParent);

            RectTransform statusRow = DesktopUiTheme.CreateRow("StatusRow", qrParent, 6f, 20f);
            view.LanSyncStatusText = UiBuilderPrimitives.CreateSectionHeader("StatusText", statusRow, theme, "Idle — Click Start QR Session", DesktopUiTheme.AccentCyan);
            UiBuilderPrimitives.GetOrAddLayoutElement(view.LanSyncStatusText.gameObject).flexibleWidth = 1f;
            view.LanSyncExpiryText = DesktopUiTheme.CreateText("ExpiryText", statusRow, theme, "TTL: --:--", 10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineRight, FontStyles.Bold, tabularNumerals: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(view.LanSyncExpiryText.gameObject).preferredWidth = 84f;

            var qrRowGo = new GameObject("QrCenterRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            qrRowGo.transform.SetParent(qrParent, false);
            var qrRowLe = qrRowGo.GetComponent<LayoutElement>();
            qrRowLe.preferredHeight = 178f;
            qrRowLe.minHeight = 178f;
            UiBuilderPrimitives.ConfigureHorizontalLayout(qrRowGo, 0f, childForceExpandWidth: false, childForceExpandHeight: false);

            Image qrCard = DesktopUiTheme.CreatePanel("LanSyncQrCard", qrRowGo.transform, theme.RoundedPanelSprite, Color.white, theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: false);
            var cardLe = qrCard.gameObject.AddComponent<LayoutElement>();
            cardLe.preferredWidth = 174f;
            cardLe.preferredHeight = 174f;

            var qrRawGo = new GameObject("LanSyncQrRawImage", typeof(RectTransform), typeof(RawImage));
            qrRawGo.transform.SetParent(qrCard.transform, false);
            RectTransform qrRawRt = qrRawGo.GetComponent<RectTransform>();
            qrRawRt.anchorMin = new Vector2(0.5f, 0.5f);
            qrRawRt.anchorMax = new Vector2(0.5f, 0.5f);
            qrRawRt.pivot = new Vector2(0.5f, 0.5f);
            qrRawRt.sizeDelta = new Vector2(158f, 158f);
            view.LanSyncQrRawImage = qrRawGo.GetComponent<RawImage>();
            view.LanSyncQrRawImage.color = Color.white;
            view.LanSyncQrRawImage.raycastTarget = false;

            UiBuilderPrimitives.CreateSectionHeader("UriHeader", qrParent, theme, "Pairing URI (miyuki-sync://v2)", DesktopUiTheme.TextMuted, 10f);

            RectTransform uriRow = DesktopUiTheme.CreateRow("UriRow", qrParent, 6f, 26f);
            view.LanSyncUriInput = DesktopUiTheme.CreateInputField("LanSyncUriInput", uriRow, theme, "Start QR session to generate pairing URI...", 10f, false, 26f);
            view.LanSyncUriInput.readOnly = true;
            view.LanSyncCopyUriButton = DesktopUiTheme.CreateButton("CopyUriBtn", uriRow, theme, "Copy", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10.5f, 58f, 26f, true, out _);

            RectTransform actionRow = DesktopUiTheme.CreateRow("ActionRow", qrParent, 6f, 26f);
            view.LanSyncStartRefreshButton = UiBuilderPrimitives.CreateFlexButton("StartRefreshQrBtn", actionRow, theme, "Start QR Session", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 11f, 26f, out view.LanSyncStartRefreshLabel);
            view.LanSyncStopButton = DesktopUiTheme.CreateButton("StopQrBtn", actionRow, theme, "Stop", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 11f, 76f, 26f, true, out _);

            view.LanSyncSummaryText = UiBuilderPrimitives.CreateWrappedText(
                "SummaryText", qrParent, theme,
                "Synced: 0 memories, 0 chat msgs, 0 focus days\nAES-256-CBC + HMAC-SHA256 • Private LAN Only",
                10f, DesktopUiTheme.TextMuted, alignment: TextAlignmentOptions.TopLeft);
            UiBuilderPrimitives.GetOrAddLayoutElement(view.LanSyncSummaryText.gameObject).flexibleHeight = 1f;

            view.LanSyncModalRoot = rootGo;
            view.LanSyncModalRect = rt;
        }
    }
}

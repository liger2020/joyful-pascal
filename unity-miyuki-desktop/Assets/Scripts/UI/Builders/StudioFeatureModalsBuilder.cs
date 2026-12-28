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
        /// <summary>
        /// Builds the Hybrid Wardrobe &amp; External .vrm Closet modal.
        /// </summary>
        internal static void BuildWardrobeModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "WardrobeModal", 404f, 536f, 4f, 6f, out GameObject rootGo);

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Wardrobe 2.0 & Fabric Studio", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.WardrobeCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            ScrollRect mainScroll = DesktopUiTheme.CreateScrollView("WardrobeMainScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform body);
            LayoutElement scrollLe = mainScroll.gameObject.AddComponent<LayoutElement>();
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 200f;
            var bodyVlg = body.GetComponent<VerticalLayoutGroup>();
            if (bodyVlg != null) bodyVlg.spacing = 4f;

            DesktopUiTheme.CreateText("BuiltInHdr", body, theme, "Built-In Outfits (0 ms Swap)", 10.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonGrid(body, theme, new[]
            {
                ("Honor Uniform", "honor"),
                ("Study Dress Shirt", "dress_shirt"),
                ("Cozy Knit", "cozy_knit"),
                ("Crystal Idol", "crystal_idol")
            }, 2, DesktopUiTheme.TextPrimary, view.WardrobeOutfitButtons);

            RectTransform accRow = DesktopUiTheme.CreateRow("AccRow", body, 4f, 25f);
            view.WardrobeGlassesButton = DesktopUiTheme.CreateButton("GlassesBtn", accRow, theme, "Study Glasses: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.5f, null, 24f, false, out view.WardrobeGlassesLabel);
            view.WardrobeGlassesButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.WardrobeHeadphonesButton = DesktopUiTheme.CreateButton("HeadphonesBtn", accRow, theme, "Headphones: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.5f, null, 24f, false, out view.WardrobeHeadphonesLabel);
            view.WardrobeHeadphonesButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            RectTransform autoRow = DesktopUiTheme.CreateRow("AutoAttireRow", body, 4f, 24f);
            view.WardrobeAutoAttireButton = DesktopUiTheme.CreateButton("AutoAttireBtn", autoRow, theme, "Smart Auto-Attire: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, null, 23f, false, out view.WardrobeAutoAttireLabel);
            view.WardrobeAutoAttireButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.WardrobeStudioView = StudioWardrobe20Builder.BuildWardrobe20Section(body, theme, mainScroll);

            DesktopUiTheme.CreateText("ExternalHdr", body, theme, "Saved External .vrm Outfit Slots", 10.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform slotActions = DesktopUiTheme.CreateRow("SlotActionsRow", body, 6f, 25f);
            view.WardrobeImportVrmButton = DesktopUiTheme.CreateButton("ImportVrmBtn", slotActions, theme, "+ Import .vrm", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, null, 24f, true, out _);
            view.WardrobeImportVrmButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.WardrobeReturnBuiltInButton = DesktopUiTheme.CreateButton("ReturnBuiltInBtn", slotActions, theme, "Built-In Wardrobe", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10f, null, 24f, true, out _);
            view.WardrobeReturnBuiltInButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.WardrobeStatusText = DesktopUiTheme.CreateText("WardrobeStatus", body, theme, "Active: Academy Honor Uniform (Built-in)", 9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            view.WardrobeStatusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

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

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Setup & Health Wizard", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.SetupWizardCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("SetupWizardScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform content);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var contentVlg = content.GetComponent<VerticalLayoutGroup>();
            if (contentVlg != null) contentVlg.spacing = 3f;

            DesktopUiTheme.CreateText("LlmHdr", content, theme, "1. Local LLM Engine (Loopback Only)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform backendRow = DesktopUiTheme.CreateRow("BackendRow", content, 4f, 23f);
            view.WizardBackendButtons.Clear();
            var backends = new[]
            {
                ("LM Studio", LlmBackendKind.LmStudio),
                ("Ollama", LlmBackendKind.Ollama),
                ("llama.cpp", LlmBackendKind.LlamaCpp)
            };
            for (int i = 0; i < backends.Length; i++)
            {
                (string lbl, LlmBackendKind kind) = backends[i];
                Button b = DesktopUiTheme.CreateButton($"Btn_{kind}", backendRow, theme, lbl, DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, null, 22f, true, out _);
                b.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                view.WizardBackendButtons[kind] = b;
            }

            view.WizardModelModeButton = DesktopUiTheme.CreateButton("ModelModeBtn", content, theme, "Model Mode: Fast Chat", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10.5f, null, 22f, true, out view.WizardModelModeLabel);
            view.WizardLlmStatusText = DesktopUiTheme.CreateText("WizardLlmStatus", content, theme, "LLM: Offline Persona", 10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            view.WizardLlmUrlInput = DesktopUiTheme.CreateInputField("WizardLlmUrlInput", content, theme, "http://127.0.0.1:1234", 11f, false, 24f);
            view.WizardLlmUrlStatusText = DesktopUiTheme.CreateText("WizardLlmUrlStatus", content, theme, "Valid loopback URL", 9.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            view.WizardDiscoverWarmupButton = DesktopUiTheme.CreateButton("DiscoverWarmupBtn", content, theme, "Discover & Warmup (<500ms)", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, null, 23f, true, out _);

            DesktopUiTheme.CreateText("VoiceHdr", content, theme, "2. Voice TTS Engine (Kokoro / VOICEVOX / SAPI)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform voiceRow = DesktopUiTheme.CreateRow("VoiceRow", content, 6f, 24f);
            view.WizardVoiceStatusText = DesktopUiTheme.CreateText("WizardVoiceStatus", voiceRow, theme, "Voice: EN • Kokoro", 10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            view.WizardVoiceStatusText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.WizardTestVoiceButton = DesktopUiTheme.CreateButton("WizardTestVoiceBtn", voiceRow, theme, "Test Voice", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 88f, 22f, true, out _);

            DesktopUiTheme.CreateText("WhisperHdr", content, theme, "3. Whisper STT & Push-to-Talk", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.WizardWhisperStatusText = DesktopUiTheme.CreateText("WizardWhisperStatus", content, theme, "Whisper STT: Idle", 10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            view.WizardWhisperUrlInput = DesktopUiTheme.CreateInputField("WizardWhisperUrlInput", content, theme, "http://127.0.0.1:8178", 11f, false, 24f);
            view.WizardWhisperUrlStatusText = DesktopUiTheme.CreateText("WizardWhisperUrlStatus", content, theme, "Valid loopback URL", 9.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            view.WizardCheckWhisperButton = DesktopUiTheme.CreateButton("CheckWhisperBtn", content, theme, "Check Whisper", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10.5f, null, 22f, true, out _);
            view.WizardPushToTalkToggle = DesktopUiTheme.CreateToggle("WizardPttToggle", content, theme, "Push-to-Talk (Ctrl+Shift+Space) + Barge-In", 11f, false);

            DesktopUiTheme.CreateText("QuietHdr", content, theme, "4. Quiet Companion Reactions", 11f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.WizardQuietReactionsToggle = DesktopUiTheme.CreateToggle("WizardQuietToggle", content, theme, "Quiet Focus Stretch & Late-Night Warmth", 11f, false);
            view.WizardTipsText = DesktopUiTheme.CreateText(
                "WizardTips",
                content,
                theme,
                "Offline Setup Tips: LM Studio (127.0.0.1:1234), Ollama (127.0.0.1:11434), llama.cpp (127.0.0.1:8080), Whisper (127.0.0.1:8178). Zero cloud telemetry.",
                9.5f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                FontStyles.Normal,
                wrap: true);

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
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            DesktopUiTheme.CreateButton("ScrapbookJumpBtn", header, theme, "Scrapbook", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.5f, 70f, 22f, true, out _);
            view.MemoryMapDistillButton = DesktopUiTheme.CreateButton("DistillNowBtn", header, theme, "Distill Now", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 82f, 22f, true, out _);
            view.MemoryMapCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            view.MemoryMapStatsText = DesktopUiTheme.CreateText("StatsText", rt, theme, "0 memory blocks  •  Idle distillation: On", 10f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.MemoryMapStatsText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            RectTransform filterRow = DesktopUiTheme.CreateRow("FilterRow", rt, 4f, 24f);
            view.MemoryMapFilterButtons.Clear();
            string[] filters = { "All", "Identity", "Preferences", "Projects", "Milestones" };
            for (int i = 0; i < filters.Length; i++)
            {
                string key = filters[i];
                Button fBtn = DesktopUiTheme.CreateButton($"Filter_{key}", filterRow, theme, key, i == 0 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg, i == 0 ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary, 9.5f, null, 22f, true, out _);
                fBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                view.MemoryMapFilterButtons[key] = fBtn;
            }

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("MemoryMapScroll", rt, theme, DesktopUiTheme.InputBg, out view.MemoryMapListContent);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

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

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Local Tools (MCP) & Briefings", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.McpCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            Image consentCard = DesktopUiTheme.CreatePanel("McpConsentCard", rt, theme.RoundedPanelSprite, DesktopUiTheme.AccentRoseSoft, theme.RoundedBorderSprite, DesktopUiTheme.AccentRose, raycastTarget: true);
            var cVlg = consentCard.gameObject.AddComponent<VerticalLayoutGroup>();
            cVlg.padding = new RectOffset(8, 8, 6, 6);
            cVlg.spacing = 4f;
            cVlg.childForceExpandWidth = true;
            cVlg.childForceExpandHeight = false;
            cVlg.childControlWidth = true;
            cVlg.childControlHeight = true;

            view.McpConsentSummaryText = DesktopUiTheme.CreateText("ConsentSummary", consentCard.transform, theme, "Tool consent requested", 10.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Bold, wrap: true);
            StudioU14InfraBuilder.BuildMcpConsentTaintAndDryRun(consentCard.transform, theme, view);
            RectTransform cBtns = DesktopUiTheme.CreateRow("ConsentBtns", consentCard.transform, 4f, 24f);
            view.McpApproveOnceButton = DesktopUiTheme.CreateButton("ApproveOnceBtn", cBtns, theme, "Approve Once", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, null, 24f, true, out _);
            view.McpApproveOnceButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.McpAllowReadOnlyButton = DesktopUiTheme.CreateButton("AllowReadOnlyBtn", cBtns, theme, "Allow Read-Only", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.5f, null, 24f, true, out _);
            view.McpAllowReadOnlyButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.McpDenyButton = DesktopUiTheme.CreateButton("DenyBtn", cBtns, theme, "Deny", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9.5f, 54f, 24f, true, out _);
            consentCard.gameObject.SetActive(false);
            view.McpConsentCardRoot = consentCard.gameObject;

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("McpScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform content);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var contentVlg = content.GetComponent<VerticalLayoutGroup>();
            if (contentVlg != null) contentVlg.spacing = 4f;

            DesktopUiTheme.CreateText("PathsHdr", content, theme, "Approved Local Paths (Permission-Gated)", 10.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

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

            DesktopUiTheme.CreateText("BriefingHdr", content, theme, "Opt-In Daily Briefings", 10.5f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.McpDailyBriefingToggle = DesktopUiTheme.CreateToggle("DailyBriefingToggle", content, theme, "Auto Morning (08:00) & Evening (20:00) Briefings", 10.5f, false);
            RectTransform briefRow = DesktopUiTheme.CreateRow("BriefingRow", content, 6f, 24f);
            view.McpMorningBriefingButton = DesktopUiTheme.CreateButton("MorningBriefBtn", briefRow, theme, "Morning Briefing", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, null, 24f, true, out _);
            view.McpMorningBriefingButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.McpEveningBriefingButton = DesktopUiTheme.CreateButton("EveningBriefBtn", briefRow, theme, "Evening Wrap-Up", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, null, 24f, true, out _);
            view.McpEveningBriefingButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.McpStatusText = DesktopUiTheme.CreateText("McpStatusText", content, theme, "All local MCP tools default to AskBeforeRun.", 10f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);

            RectTransform permHdr = DesktopUiTheme.CreateRow("McpPermHdrRow", content, 4f, 22f);
            TextMeshProUGUI permTitle = DesktopUiTheme.CreateText("PermHdr", permHdr, theme, "Tool Permissions", 10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            permTitle.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.McpResetAllPermissionsButton = DesktopUiTheme.CreateButton("McpResetAllPermsBtn", permHdr, theme, "Reset All", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.0f, 64f, 20f, true, out _);
            view.McpPermissionsListContent = DesktopUiTheme.CreateColumn("McpPermissionsList", content, 3f);

            StudioU14InfraBuilder.BuildMcpUndoJournalSection(content, theme, view);

            DesktopUiTheme.CreateText("AuditHdr", content, theme, "Recent Tool Audit Log", 10.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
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

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Encrypted LAN Sync & Mesh", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.LanSyncCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            // U18: 2-pill sub-tab switcher (QR Pair | Mesh Peers & Widget) + dockable Live Mini-Widget HUD
            StudioLanMeshWidgetBuilder.BuildSubTabSwitcherAndMeshBody(rt, parent, theme, view, out Transform qrParent);

            RectTransform statusRow = DesktopUiTheme.CreateRow("StatusRow", qrParent, 6f, 20f);
            view.LanSyncStatusText = DesktopUiTheme.CreateText("StatusText", statusRow, theme, "Idle — Click Start QR Session", 10.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.LanSyncStatusText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            view.LanSyncExpiryText = DesktopUiTheme.CreateText("ExpiryText", statusRow, theme, "TTL: --:--", 10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineRight, FontStyles.Bold, tabularNumerals: true);
            view.LanSyncExpiryText.gameObject.AddComponent<LayoutElement>().preferredWidth = 84f;

            var qrRowGo = new GameObject("QrCenterRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            qrRowGo.transform.SetParent(qrParent, false);
            var qrRowLe = qrRowGo.GetComponent<LayoutElement>();
            qrRowLe.preferredHeight = 178f;
            qrRowLe.minHeight = 178f;
            var qrRowHlg = qrRowGo.GetComponent<HorizontalLayoutGroup>();
            qrRowHlg.childAlignment = TextAnchor.MiddleCenter;
            qrRowHlg.childForceExpandWidth = false;
            qrRowHlg.childForceExpandHeight = false;
            qrRowHlg.childControlWidth = true;
            qrRowHlg.childControlHeight = true;

            Image qrCard = DesktopUiTheme.CreatePanel("LanSyncQrCard", qrRowGo.transform, theme.RoundedPanelSprite, Color.white, theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: false);
            var cardLe = qrCard.gameObject.AddComponent<LayoutElement>();
            cardLe.preferredWidth = 174f;
            cardLe.preferredHeight = 174f;
            view.LanSyncQrCardRoot = qrCard.gameObject;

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

            DesktopUiTheme.CreateText("UriHeader", qrParent, theme, "Pairing URI (miyuki-sync://v2)", 10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

            RectTransform uriRow = DesktopUiTheme.CreateRow("UriRow", qrParent, 6f, 26f);
            view.LanSyncUriInput = DesktopUiTheme.CreateInputField("LanSyncUriInput", uriRow, theme, "Start QR session to generate pairing URI...", 10f, false, 26f);
            view.LanSyncUriInput.readOnly = true;
            view.LanSyncCopyUriButton = DesktopUiTheme.CreateButton("CopyUriBtn", uriRow, theme, "Copy", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10.5f, 58f, 26f, true, out _);

            RectTransform actionRow = DesktopUiTheme.CreateRow("ActionRow", qrParent, 6f, 26f);
            view.LanSyncStartRefreshButton = DesktopUiTheme.CreateButton("StartRefreshQrBtn", actionRow, theme, "Start QR Session", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 11f, null, 26f, true, out view.LanSyncStartRefreshLabel);
            view.LanSyncStartRefreshButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.LanSyncStopButton = DesktopUiTheme.CreateButton("StopQrBtn", actionRow, theme, "Stop", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 11f, 76f, 26f, true, out _);

            view.LanSyncSummaryText = DesktopUiTheme.CreateText(
                "SummaryText",
                qrParent,
                theme,
                "Synced: 0 memories, 0 chat msgs, 0 focus days\nAES-256-CBC + HMAC-SHA256 • Private LAN Only",
                10f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                FontStyles.Normal,
                wrap: true);
            view.LanSyncSummaryText.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            view.LanSyncModalRoot = rootGo;
            view.LanSyncModalRect = rt;
        }
    }
}

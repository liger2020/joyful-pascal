using JoyfulPascal.Desktop.Desktop;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Builds the 3-tab Settings Drawer (Avatar, AI &amp; Memory, Voice &amp; Desktop tabs).
    /// </summary>
    internal static class SettingsDrawerBuilder
    {
        /// <summary>
        /// Constructs the full 3-tab Settings Drawer hierarchy and populates <paramref name="view"/> references.
        /// </summary>
        internal static void BuildSettingsDrawer(Transform root, DesktopUiThemeResources theme, DesktopUiView view)
        {
            Image panel = DesktopUiTheme.CreatePanel(
                "SettingsDrawer",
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
            vlg.padding = new RectOffset(10, 10, 8, 8);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Settings", 13f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.SettingsCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            RectTransform tabRow = DesktopUiTheme.CreateRow("TabsRow", rt, 6f, 28f);
            view.TabAvatarButton = DesktopUiTheme.CreateButton("TabAvatar", tabRow, theme, "Avatar", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, true, out _);
            view.TabAvatarButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.TabAvatarBg = view.TabAvatarButton.GetComponent<Image>();

            view.TabAiButton = DesktopUiTheme.CreateButton("TabAi", tabRow, theme, "AI & Memory", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, null, 26f, true, out _);
            view.TabAiButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.TabAiBg = view.TabAiButton.GetComponent<Image>();

            view.TabDesktopButton = DesktopUiTheme.CreateButton("TabDesktop", tabRow, theme, "Voice & Desktop", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, null, 26f, true, out _);
            view.TabDesktopButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.TabDesktopBg = view.TabDesktopButton.GetComponent<Image>();

            ScrollRect scroll = DesktopUiTheme.CreateScrollView("SettingsScroll", rt, theme, DesktopUiTheme.InputBg, out RectTransform scrollContent);
            scroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            view.TabAvatarBody = BuildAvatarSettingsTab(scrollContent, theme, view);
            view.TabAiBody = BuildAiSettingsTab(scrollContent, theme, view);
            view.TabDesktopBody = BuildDesktopSettingsTab(scrollContent, theme, view);

            view.TabAvatarBody.SetActive(true);
            view.TabAiBody.SetActive(false);
            view.TabDesktopBody.SetActive(false);

            view.SettingsFeedbackText = DesktopUiTheme.CreateText("FeedbackText", rt, theme, string.Empty, 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            view.SettingsFeedbackText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            view.SettingsDrawerRoot = panel.gameObject;
            view.SettingsDrawerRect = rt;
        }

        private static GameObject BuildAvatarSettingsTab(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabAvatarBody", parent, 6f, new RectOffset(4, 4, 4, 6));

            view.ActiveAvatarLabel = DesktopUiTheme.CreateText("ActiveAvatar", col, theme, "Active: Shiba Miyuki (Default)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform vrmBtns = DesktopUiTheme.CreateRow("VrmBtns", col, 6f, 26f);
            view.LoadCustomVrmButton = DesktopUiTheme.CreateButton("LoadVrmBtn", vrmBtns, theme, "Load Custom .vrm", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out _);
            view.LoadCustomVrmButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ResetDefaultVrmButton = DesktopUiTheme.CreateButton("ResetVrmBtn", vrmBtns, theme, "Reset Default VRM", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, null, 26f, false, out _);
            view.ResetDefaultVrmButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            RectTransform renderStyleRow = DesktopUiTheme.CreateRow("RenderStyleRow", col, 6f, 26f);
            TextMeshProUGUI renderStyleHeader = DesktopUiTheme.CreateText("RenderStyleLabel", renderStyleRow, theme, "Render Style", 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            renderStyleHeader.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.RenderStyleCycleButton = DesktopUiTheme.CreateButton("RenderStyleCycleBtn", renderStyleRow, theme, "Auto", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 102f, 26f, false, out view.RenderStyleCycleLabel);
            view.OpenImportCalibrationButton = DesktopUiTheme.CreateButton("CalibrateAvatarBtn", renderStyleRow, theme, "Calibrate", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10.5f, 68f, 26f, false, out _);
            view.SettingsSquadButton = DesktopUiTheme.CreateButton("SettingsSquadBtn", renderStyleRow, theme, "Squad", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10.5f, 56f, 26f, false, out _);
            view.SettingsWatchRagButton = DesktopUiTheme.CreateButton("SettingsWatchRagBtn", col, theme, "Watch / Study", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10.5f, null, 25f, false, out _);

            StudioVisualLabBuilder.BuildVisualLabSection(col, theme, view);
            StudioDeskWindow3DBuilder.BuildDeskWindow3DCard(col, theme, view);

            DesktopUiTheme.CreateText("PropsHeader", col, theme, "Body Proportions", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.BustSlider = DesktopUiTheme.CreateLabeledSlider("BustSlider", col, theme, "Bust", 0f, 1.5f, 0f, out view.BustValueText);
            view.WaistSlider = DesktopUiTheme.CreateLabeledSlider("WaistSlider", col, theme, "Waist", 0f, 1.5f, 0f, out view.WaistValueText);
            view.HipSlider = DesktopUiTheme.CreateLabeledSlider("HipSlider", col, theme, "Hip", 0f, 1.5f, 0f, out view.HipValueText);
            view.ThighSlider = DesktopUiTheme.CreateLabeledSlider("ThighSlider", col, theme, "Thigh", 0f, 1.5f, 0f, out view.ThighValueText);

            DesktopUiTheme.CreateText("LivelinessHeader", col, theme, "Interaction Liveliness", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[] { ("Calm", "calm"), ("Natural", "natural"), ("Expressive", "expressive") }, 3, DesktopUiTheme.TextPrimary, view.LivelinessPresetButtons);

            DesktopUiTheme.CreateText("CamHeader", col, theme, "Camera Preset", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Face", "face"), ("Upper", "upper"), ("Full", "full"),
                ("Front Seated", "Front Seated"), ("3/4 Side Work", "3/4 Side Work"),
                ("ASMR Close-Up", "Desk Head-Rest ASMR Close-Up"), ("Standing", "Standing")
            }, 3, DesktopUiTheme.TextPrimary, view.CameraPresetButtons);

            DesktopUiTheme.CreateText("BackdropHeader", col, theme, "Background Style", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Cozy Study Desk", "Cozy Study Desk"),
                ("2.5D Anime Room", "Anime Room"),
                ("Studio Stage", "Studio Stage"),
                ("Modern Loft", "Modern Loft"),
                ("Cafe Window", "Cafe Window"),
                ("Night Balcony", "Night Balcony"),
                ("Gaussian Splat Room", "Gaussian Splat Room")
            }, 3, DesktopUiTheme.TextPrimary, view.BackdropPresetButtons);

            DesktopUiTheme.CreateText("WorkPeriodHeader", col, theme, "Work Period (Time-of-Day)", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Auto", "Auto"), ("Morning", "Morning"), ("Noon", "Noon"),
                ("Sunset", "Sunset"), ("Night", "Night")
            }, 3, DesktopUiTheme.TextPrimary, view.WorkPeriodButtons);

            DesktopUiTheme.CreateText("WeatherHeader", col, theme, "Window Weather VFX", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Clear", "Clear"), ("Light Rain", "Light Rain"), ("Snowflakes", "Snowflakes"),
                ("Sakura", "Cherry Blossoms"), ("Stars", "Shooting Stars"), ("Fireworks", "Fireworks")
            }, 3, DesktopUiTheme.TextPrimary, view.WeatherPresetButtons);

            DesktopUiTheme.CreateText("ActivityHeader", col, theme, "Seated Activity", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Idle", "Idle"), ("Typing / CAD", "TypingCad"), ("Sip Tea", "SipTea"),
                ("Stretch & Yawn", "StretchYawn"), ("Wave & Sit", "WaveAndSit"),
                ("Chat Listen", "ChatListen"), ("Desk ASMR", "DeskHeadRestAsmr")
            }, 3, DesktopUiTheme.AccentCyan, view.ActivityButtons);

            DesktopUiTheme.CreateText("LightHeader", col, theme, "Lighting Preset", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Studio Dark", "Studio Dark"),
                ("Daylight Sun", "Daylight Sun"),
                ("Sunset Warmth", "Sunset Warmth"),
                ("Midnight Neon", "Midnight Neon")
            }, 2, DesktopUiTheme.TextPrimary, view.LightingPresetButtons);

            DesktopUiTheme.CreateText("ExprHeader", col, theme, "Quick Expression", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Neutral", "neutral"), ("Happy", "happy"), ("Relaxed", "relaxed"),
                ("Surprised", "surprised"), ("Sad", "sad"), ("Angry", "angry")
            }, 3, DesktopUiTheme.TextPrimary, view.ExpressionButtons);

            DesktopUiTheme.CreateText("GestHeader", col, theme, "Quick Gesture", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Idle", "Idle"), ("Wave", "Wave"), ("Peace", "Peace"), ("Nod", "Nod"),
                ("Think", "Think"), ("Bow", "Bow"), ("Headpat", "Headpat_React")
            }, 4, DesktopUiTheme.AccentCyan, view.SettingsGestureButtons);

            return col.gameObject;
        }

        private static GameObject BuildAiSettingsTab(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabAiBody", parent, 6f, new RectOffset(4, 4, 4, 6));

            view.AiTabLlmStatusText = DesktopUiTheme.CreateText("AiTabStatus", col, theme, "Status: Offline Persona", 11f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            view.OpenSetupWizardAiButton = DesktopUiTheme.CreateButton("OpenSetupWizardAiBtn", col, theme, "Setup & Health Wizard", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, true, out _);
            RectTransform round24AiRow = DesktopUiTheme.CreateRow("Round24AiRow", col, 4f, 26f);
            view.OpenMemoryMapAiButton = DesktopUiTheme.CreateButton("OpenMemoryMapAiBtn", round24AiRow, theme, "Memory", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 10.5f, null, 26f, true, out _);
            view.OpenMemoryMapAiButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.OpenMcpBridgeAiButton = DesktopUiTheme.CreateButton("OpenMcpBridgeAiBtn", round24AiRow, theme, "MCP Tools", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10.5f, null, 26f, true, out _);
            view.OpenMcpBridgeAiButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.OpenLanSyncAiButton = DesktopUiTheme.CreateButton("OpenLanSyncAiBtn", round24AiRow, theme, "Sync QR", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 10.5f, null, 26f, true, out _);
            view.OpenLanSyncAiButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            StudioU14InfraBuilder.BuildVramBudgetSection(col, theme, view);
            StudioU14InfraBuilder.BuildLongevityEngineSection(col, theme, view);
            StudioLanternGuardrailsBuilder.BuildLanternGuardrailsSection(col, theme, view);
            view.ConnectLmStudioButton = DesktopUiTheme.CreateButton("ConnectLmStudioBtn", col, theme, "Connect / Load LM Studio", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out view.ConnectLmStudioLabel);
            view.AutoStartLmStudioToggle = DesktopUiTheme.CreateToggle("AutoStartLmStudioToggle", col, theme, "Auto-Start LM Studio on Launch", 11f, false);

            DesktopUiTheme.CreateText("PrefModelHeader", col, theme, "Preferred Model", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform prefRow = DesktopUiTheme.CreateRow("PreferredModelRow", col, 6f, 30f);
            view.PreferredModelInput = DesktopUiTheme.CreateInputField("PreferredModelInput", prefRow, theme, "google/gemma-4-e2b", 11f, false, 30f);
            view.CyclePreferredModelButton = DesktopUiTheme.CreateButton("CyclePrefModelBtn", prefRow, theme, "Cycle", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, 56f, 30f, false, out _);

            DesktopUiTheme.CreateText("UrlHeader", col, theme, "LM Studio Loopback URL", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.LmStudioUrlInput = DesktopUiTheme.CreateInputField("LmStudioUrlInput", col, theme, "http://127.0.0.1:1234", 12f, false, 30f);
            view.LmStudioUrlStatusText = DesktopUiTheme.CreateText("LmUrlStatus", col, theme, "Valid loopback URL", 10f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);

            RectTransform modelHeader = DesktopUiTheme.CreateRow("ModelRow", col, 6f, 26f);
            view.SelectedModelLabel = DesktopUiTheme.CreateText("SelectedModel", modelHeader, theme, "Model: Auto (First Loaded)", 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            view.SelectedModelLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.RefreshModelsButton = DesktopUiTheme.CreateButton("RefreshModelsBtn", modelHeader, theme, "Refresh Models", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 104f, 26f, false, out _);

            view.ModelsListContent = DesktopUiTheme.CreateColumn("ModelsList", col, 4f);

            DesktopUiTheme.CreateText("PromptHeader", col, theme, "System Prompt", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.SystemPromptInput = DesktopUiTheme.CreateInputField("SystemPromptInput", col, theme, "Persona instructions...", 11f, true, 68f);
            view.ApplySystemPromptButton = DesktopUiTheme.CreateButton("ApplyPromptBtn", col, theme, "Save Prompt & AI Settings", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out _);

            view.TemperatureSlider = DesktopUiTheme.CreateLabeledSlider("TempSlider", col, theme, "Temperature", 0f, 1.5f, 0.65f, out view.TemperatureValueText, DesktopUiTheme.AccentRose);

            DesktopUiTheme.CreateText("MemHeader", col, theme, "Pinned Memories", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform memAddRow = DesktopUiTheme.CreateRow("MemAddRow", col, 6f, 30f);
            view.MemoryInputField = DesktopUiTheme.CreateInputField("MemInput", memAddRow, theme, "Add pinned memory...", 11f, false, 30f);
            view.AddMemoryButton = DesktopUiTheme.CreateButton("AddMemBtn", memAddRow, theme, "Pin", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 11f, 46f, 30f, false, out _);
            view.MemoriesListContent = DesktopUiTheme.CreateColumn("MemoriesList", col, 4f);

            DesktopUiTheme.CreateText("BackupHeader", col, theme, "Portable JSON Backup & History", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform backupRow = DesktopUiTheme.CreateRow("BackupRow", col, 4f, 26f);
            view.ExportBackupButton = DesktopUiTheme.CreateButton("ExportBtn", backupRow, theme, "Export JSON", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out _);
            view.ExportBackupButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ImportBackupButton = DesktopUiTheme.CreateButton("ImportBtn", backupRow, theme, "Import JSON", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 11f, null, 26f, false, out _);
            view.ImportBackupButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ClearChatButton = DesktopUiTheme.CreateButton("ClearChatBtn", backupRow, theme, "Clear Chat", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 11f, null, 26f, false, out _);
            view.ClearChatButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            return col.gameObject;
        }

        private static GameObject BuildDesktopSettingsTab(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabDesktopBody", parent, 6f, new RectOffset(4, 4, 4, 6));

            DesktopUiTheme.CreateText("VoiceHeader", col, theme, "Voice, Language & Local Engines", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.VoiceLanguageButton = DesktopUiTheme.CreateButton("VoiceLangBtn", col, theme, "Language: English (Kokoro)", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, null, 26f, false, out view.VoiceLanguageLabel);
            view.VoicePresetButton = DesktopUiTheme.CreateButton("VoicePresetBtn", col, theme, "Voice Preset: Miyuki Graceful", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, null, 26f, false, out view.VoicePresetLabel);
            view.VoiceEngineStatusText = DesktopUiTheme.CreateText("VoiceEngineStatus", col, theme, "Voice Engine: Checking...", 10f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);

            view.TtsEnabledToggle = DesktopUiTheme.CreateToggle("TtsToggle", col, theme, "Voice Output Enabled", 12f, true);
            view.EmotionProsodyToggle = DesktopUiTheme.CreateToggle("EmotionProsodyToggle", col, theme, "Emotion-Adaptive Tone", 12f, true);
            view.AutoManageVoiceEnginesToggle = DesktopUiTheme.CreateToggle("AutoVoiceEnginesToggle", col, theme, "Auto-Start Local Voice Engine", 12f, true);

            view.SpeechRateSlider = DesktopUiTheme.CreateLabeledSlider("RateSlider", col, theme, "Speech Rate", 0.5f, 2.0f, 1.04f, out view.SpeechRateValueText);
            view.SpeechVolumeSlider = DesktopUiTheme.CreateLabeledSlider("VolSlider", col, theme, "Speech Volume", 0f, 1.0f, 0.90f, out view.SpeechVolumeValueText);
            view.TestVoiceButton = DesktopUiTheme.CreateButton("TestVoiceBtn", col, theme, "Test Voice", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out _);

            StudioRelease30DBuilder.BuildFullDuplexVoiceSection(col, theme, view);
            StudioGentleSenseBuilder.BuildGentleSenseSection(col, theme, view);

            view.NeuralTtsEnabledToggle = DesktopUiTheme.CreateToggle("NeuralTtsToggle", col, theme, "Loopback Neural WAV TTS", 12f, false);
            DesktopUiTheme.CreateText("KokoroUrlHeader", col, theme, "Kokoro Loopback URL", 10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            view.NeuralTtsUrlInput = DesktopUiTheme.CreateInputField("NeuralUrlInput", col, theme, "http://127.0.0.1:5002/v1/audio/speech", 11f, false, 30f);
            view.NeuralTtsUrlStatusText = DesktopUiTheme.CreateText("NeuralUrlStatus", col, theme, "Valid loopback URL", 10f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);

            DesktopUiTheme.CreateText("VoiceVoxUrlHeader", col, theme, "VOICEVOX Loopback URL", 10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            view.VoiceVoxUrlInput = DesktopUiTheme.CreateInputField("VoiceVoxUrlInput", col, theme, "http://127.0.0.1:50021", 11f, false, 30f);
            view.VoiceVoxUrlStatusText = DesktopUiTheme.CreateText("VoiceVoxUrlStatus", col, theme, "Valid loopback URL", 10f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);

            DesktopUiTheme.CreateText("BehaviorHeader", col, theme, "Autonomy & Pomodoro Durations (min)", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.IdleAutonomyToggle = DesktopUiTheme.CreateToggle("AutonomyToggle", col, theme, "Idle Autonomy & Ambient Thoughts", 12f, true);

            UiBuilderPrimitives.CreateStepperRow(col, theme, "Work (m)", out view.PomoWorkMinusButton, out view.PomoWorkValueText, out view.PomoWorkPlusButton);
            UiBuilderPrimitives.CreateStepperRow(col, theme, "Short Break (m)", out view.PomoShortMinusButton, out view.PomoShortValueText, out view.PomoShortPlusButton);
            UiBuilderPrimitives.CreateStepperRow(col, theme, "Long Break (m)", out view.PomoLongMinusButton, out view.PomoLongValueText, out view.PomoLongPlusButton);

            DesktopUiTheme.CreateText("WindowHeader", col, theme, "Window, Monitors & Startup", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            view.FullscreenDndToggle = DesktopUiTheme.CreateToggle("FullscreenDndToggle", col, theme, "Fullscreen Auto-Hide (DND)", 12f, true);
            view.ClickThroughLockToggle = DesktopUiTheme.CreateToggle("ClickLockToggle", col, theme, "Click-Through Lock (Pass All Clicks)", 12f, false);

            var snapSpecs = new[]
            {
                ("Bottom-Right", DesktopCornerAnchor.BottomRight),
                ("Bottom-Left", DesktopCornerAnchor.BottomLeft),
                ("Top-Right", DesktopCornerAnchor.TopRight),
                ("Top-Left", DesktopCornerAnchor.TopLeft),
                ("Center", DesktopCornerAnchor.Center)
            };
            UiBuilderPrimitives.AddEnumButtonRows(col, theme, snapSpecs, 3, DesktopUiTheme.TextPrimary, view.SnapAnchorButtons);

            view.CycleMonitorButton = DesktopUiTheme.CreateButton("CycleMonitorBtn", col, theme, "Cycle Monitor", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, false, out _);
            view.OpenSetupWizardDesktopButton = DesktopUiTheme.CreateButton("OpenSetupWizardDesktopBtn", col, theme, "Setup & Health Wizard", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, null, 26f, true, out _);
            view.HotkeyDisplayText = DesktopUiTheme.CreateText("HotkeyInfo", col, theme, "Hotkeys: Ctrl+Shift+M (Summon) • Ctrl+Shift+Space (PTT)", 10.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
            view.StartupToggle = DesktopUiTheme.CreateToggle("StartupToggle", col, theme, "Launch on Windows Startup", 12f, false);

            return col.gameObject;
        }
    }
}

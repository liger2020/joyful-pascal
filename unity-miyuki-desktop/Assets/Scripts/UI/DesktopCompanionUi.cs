using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.Voice;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Helper notifying <see cref="IdleAutonomyController"/> while the user focuses or types in a UI input.
    /// </summary>
    internal sealed class TypingFocusRelay : MonoBehaviour, ISelectHandler, IDeselectHandler
    {
        public Action<bool> OnTypingFocusChanged;

        public void OnSelect(BaseEventData eventData) => OnTypingFocusChanged?.Invoke(true);
        public void OnDeselect(BaseEventData eventData) => OnTypingFocusChanged?.Invoke(false);
    }

    /// <summary>
    /// Main glassmorphic UI controller implementing <see cref="ICompanionModule"/> with zero Win32 P/Invoke
    /// and SDF TextMeshProUGUI. Binds drawers, bubble, dock, clipboard assist, tasks, and settings.
    /// </summary>
    public sealed partial class DesktopCompanionUi : ICompanionModule
    {
        private const string HydrationReminderId = "hydration_wellness_45m";
        private const int MaxRenderedChatMessages = 40;

        private enum ActiveDrawer
        {
            None = 0,
            Chat = 1,
            Tasks = 2,
            Settings = 3,
            Clipboard = 4,
            Schedule = 5,
            Environment = 6,
            Playlist = 7,
            Wardrobe = 8,
            SetupWizard = 9,
            MemoryMindMap = 10,
            McpBridge = 11,
            LanSync = 12,
            DanceStudio = 13,
            ImportCalibration = 14
        }

        private CompanionContext _context;
        private CompanionEventBus _eventBus;
        private MiyukiUnityBridge _bridge;
        private IWindowNativeAdapter _windowAdapter;
        private IAvatarRuntimeLoader _avatarLoader;
        private ICompanionStorage _storage;
        private ILlmProvider _llmProvider;
        private ILmStudioProcessManager _lmStudioManager;
        private DesktopWindowController _windowController;
        private DesktopVoiceManager _voiceManager;
        private IVoiceSidecarManager _voiceSidecarManager;
        private ISttProvider _sttProvider;
        private DesktopPushToTalkController _pushToTalkController;
        private IdleAutonomyController _autonomyController;
        private PomodoroFocusController _pomodoroController;
        private ReminderAndTodoController _reminderController;
        private WindowsStartupManager _startupManager;
        private MemoryDistillationService _memoryDistillationService;
        private LocalMcpBridgeService _mcpBridgeService;
        private LanQrSyncService _lanQrSyncService;
        private TextToDanceService _textToDanceService;
        private MixamoFbxImportService _mixamoFbxImportService;

        private DesktopUiThemeResources _theme;
        private DesktopUiView _view;

        private CompanionSettingsDto _companionSettings = new CompanionSettingsDto();
        private DesktopSettingsDto _desktopSettings = new DesktopSettingsDto();
        private readonly List<string> _discoveredModels = new List<string>();
        private readonly List<string> _downloadedCliModels = new List<string>();
        private string _activeTriggeredReminderId = string.Empty;

        private ActiveDrawer _activeDrawer = ActiveDrawer.None;
        private int _activeSettingsTab;
        private bool _hoverDockPinned;
        private bool _suppressUiEvents;
        private bool _isRebuildingTasks;
        private bool _isStreamingChat;
        private bool _isConnectingLmStudio;
        private bool _suppressNextSpeechEventBubble;
        private float _speechAutoHideRemaining = -1f;
        private int _lastDisplayedPomoSeconds = -1;
        private PomodoroPhase _lastDisplayedPomoPhase = PomodoroPhase.Idle;
        private bool _lastDisplayedPomoPaused;
        private VoiceEngineStatus _lastVoiceEngineStatus = VoiceEngineStatus.Stopped;
        private string _lastVoiceEngineDetail = string.Empty;
        private WhisperSttStatus _lastWhisperStatus = WhisperSttStatus.Stopped;
        private string _lastWhisperDetail = string.Empty;

        private GameObject _streamingRowGo;
        private TextMeshProUGUI _streamingRowText;

        private CancellationTokenSource _shutdownCts;
        private CancellationTokenSource _activeChatCts;
        private long _activeChatGeneration;
        private bool _initialized;
        private bool _isShutdown;

        public string ModuleId => nameof(DesktopCompanionUi);
        public DesktopUiView View => _view;
        public bool IsSpeechBubbleVisible => _view != null && _view.SpeechBubbleRoot != null && _view.SpeechBubbleRoot.activeSelf;
        public bool IsStreamingChat => _isStreamingChat;

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (_initialized) return;

            _context = context;
            _eventBus = context.EventBus;
            _bridge = context.Bridge;
            _windowAdapter = context.WindowAdapter;
            _avatarLoader = context.AvatarLoader;

            context.TryGetService(out _storage);
            context.TryGetService(out _llmProvider);
            context.TryGetService(out _lmStudioManager);
            context.TryGetService(out _windowController);
            context.TryGetService(out _voiceManager);
            context.TryGetService(out _voiceSidecarManager);
            context.TryGetService(out _sttProvider);
            context.TryGetService(out _pushToTalkController);
            context.TryGetService(out _autonomyController);
            context.TryGetService(out _pomodoroController);
            context.TryGetService(out _reminderController);
            context.TryGetService(out _startupManager);
            context.TryGetService(out _memoryDistillationService);
            context.TryGetService(out _mcpBridgeService);
            context.TryGetService(out _lanQrSyncService);
            context.TryGetService(out _textToDanceService);
            context.TryGetService(out _mixamoFbxImportService);

            if (_voiceSidecarManager != null)
            {
                _lastVoiceEngineStatus = _voiceSidecarManager.ActiveStatus;
                _lastVoiceEngineDetail = _voiceSidecarManager.ActiveStatusDetail;
            }
            if (_sttProvider != null)
            {
                _lastWhisperStatus = _sttProvider.Status;
                _lastWhisperDetail = _sttProvider.LastStatusDetail;
            }

            _isShutdown = false;
            _shutdownCts = new CancellationTokenSource();

            Camera worldCam = _bridge != null && _bridge.MainCamera != null ? _bridge.MainCamera : Camera.main;
            _theme = DesktopUiTheme.CreateThemeResources();
            _view = DesktopUiBuilder.Build(worldCam, _theme);

            BindUiCallbacks();
            BindStudioUiCallbacks();
            SubscribeBusEvents();
            RefreshAllFromStorage();
            InitializeStudioHud();

            if (_windowController != null)
            {
                _view.ApplyWindowLayout(_windowController.CurrentMode);
                UpdateModeButtons(_windowController.CurrentMode);
            }

            UpdatePomodoroLabels(force: true);
            UpdateTtsButtonLabel();
            UpdateLanguageControls();
            UpdateVoiceEngineStatusReadout();
            UpdateLlmStatusBadge(
                _llmProvider != null ? _llmProvider.LastConnectionState : LlmConnectionState.Unknown,
                _llmProvider != null ? _llmProvider.ActiveBackendLabel : "Offline Persona");

            _initialized = true;
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _isShutdown || _view == null) return;
            float dt = Mathf.Max(0f, deltaTime);

            if (_view.UiOverlayCamera != null && _view.UiOverlayCamera.enabled)
            {
                _view.UiOverlayCamera.orthographic = true;
            }

            UpdateHoverDockFade(dt);
            UpdateSpeechBubbleTimer(dt);
            UpdatePomodoroLabels(force: false);
            TickStudioHud(dt);
        }

        public void Shutdown()
        {
            if (_isShutdown) return;
            _isShutdown = true;
            _initialized = false;

            CancelActiveChat();
            if (_shutdownCts != null)
            {
                _shutdownCts.Cancel();
                _shutdownCts.Dispose();
                _shutdownCts = null;
            }

            UnsubscribeBusEvents();

            if (_view != null)
            {
                if (_view.BaseWorldCamera != null)
                {
                    _view.BaseWorldCamera.cullingMask |= 1 << 5;
                    var baseData = _view.BaseWorldCamera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    if (baseData != null && baseData.cameraStack != null && _view.UiOverlayCamera != null)
                    {
                        baseData.cameraStack.Remove(_view.UiOverlayCamera);
                    }
                }
                if (_view.UiOverlayCamera != null)
                {
                    DestroyObjectSafe(_view.UiOverlayCamera.gameObject);
                }
                if (_view.CanvasRoot != null)
                {
                    DestroyObjectSafe(_view.CanvasRoot);
                }
            }
            _view = null;

            DisposeWardrobeThumbnailTextures();
            _theme?.Dispose();
            _theme = null;
        }

        // ---------------------------------------------------------------------
        // Public UI & Automation Methods
        // ---------------------------------------------------------------------

        public void OpenChatDrawer() => SetActiveDrawer(ActiveDrawer.Chat);
        public void OpenTasksPopover() => SetActiveDrawer(ActiveDrawer.Tasks);
        public void OpenClipboardMenu() => SetActiveDrawer(ActiveDrawer.Clipboard);
        public void OpenScheduleModal() => SetActiveDrawer(ActiveDrawer.Schedule);
        public void OpenEnvironmentModal() => SetActiveDrawer(ActiveDrawer.Environment);
        public void OpenPlaylistModal() => SetActiveDrawer(ActiveDrawer.Playlist);
        public void OpenWardrobeModal() => SetActiveDrawer(ActiveDrawer.Wardrobe);
        public void OpenSetupWizard() => SetActiveDrawer(ActiveDrawer.SetupWizard);
        public void OpenMemoryMindMapModal() => SetActiveDrawer(ActiveDrawer.MemoryMindMap);
        public void OpenMcpBridgeModal() => SetActiveDrawer(ActiveDrawer.McpBridge);
        public void OpenLanSyncModal() => SetActiveDrawer(ActiveDrawer.LanSync);
        public void OpenDanceStudioModal() => SetActiveDrawer(ActiveDrawer.DanceStudio);
        public void OpenImportCalibrationModal() => SetActiveDrawer(ActiveDrawer.ImportCalibration);

        public void InterruptActiveSpeechAndChat()
        {
            CancelActiveChat();
            if (_view?.SpeechBubbleRoot != null &&
                _view.SpeechBubbleRoot.activeSelf &&
                _view.SpeechBodyText != null &&
                string.Equals(_view.SpeechBodyText.text, "...", StringComparison.Ordinal))
            {
                HideSpeechBubble();
            }
        }

        public void OpenSettingsDrawer(int tabIndex = 0)
        {
            SetActiveDrawer(ActiveDrawer.Settings);
            SelectSettingsTab(tabIndex);
        }

        public void CloseAllDrawers() => SetActiveDrawer(ActiveDrawer.None);

        public void SetHoverDockPinned(bool pinned)
        {
            _hoverDockPinned = pinned;
            if (pinned && _view?.HoverDockGroup != null)
            {
                _view.HoverDockGroup.alpha = 1f;
            }
        }

        public void ShowSpeechBubble(string text, string emotion = "neutral", string gesture = "Idle", bool autoHide = true)
        {
            if (_view == null || _view.SpeechBubbleRoot == null) return;
            string clean = string.IsNullOrWhiteSpace(text) ? string.Empty : text.Trim();
            if (clean.Length == 0)
            {
                HideSpeechBubble();
                return;
            }

            _view.SpeechBadgeText.text = $"MIYUKI  •  {emotion} / {gesture}";
            _view.SpeechBodyText.text = clean;
            _view.SpeechBubbleRoot.SetActive(true);
            _view.SpeechBubbleGroup.alpha = 1f;

            int hideSec = _desktopSettings != null ? _desktopSettings.autoHideSpeechSeconds : 12;
            _speechAutoHideRemaining = (autoHide && hideSec > 0) ? hideSec : -1f;
        }

        public void HideSpeechBubble()
        {
            if (_view == null || _view.SpeechBubbleRoot == null) return;
            _speechAutoHideRemaining = -1f;
            _view.SpeechBubbleRoot.SetActive(false);
        }

        public int GetChatMessageCount()
        {
            return _storage != null ? _storage.LoadChatHistory().Count : 0;
        }

        public void RefreshAllFromStorage()
        {
            if (_storage == null || _view == null) return;

            bool prevSuppress = _suppressUiEvents;
            _suppressUiEvents = true;
            try
            {
                _companionSettings = _storage.LoadCompanionSettings();
                _desktopSettings = _storage.LoadDesktopSettings();
                if (_startupManager != null)
                {
                    _desktopSettings.launchOnStartup = _startupManager.IsStartupEnabled();
                }

                SyncSettingsControlsFromDto();
                RebuildChatHistory();
                RebuildMemoriesList();
                RebuildTasksAndReminders();
            }
            finally
            {
                _suppressUiEvents = prevSuppress;
            }
        }

        public void ApplyAllSettingsToServices()
        {
            if (_companionSettings == null || _desktopSettings == null) return;

            _bridge?.SetBackdropPreset(_companionSettings.backdropPreset);
            _bridge?.SetEnvironmentPreset(_companionSettings.environmentPreset);
            _bridge?.SetWorkPeriod(_companionSettings.workPeriod, immediate: true);
            _bridge?.SetWeatherPreset(_companionSettings.weatherPreset, immediate: true);
            _bridge?.SetLiveliness(_companionSettings.interactionLiveliness);
            _bridge?.SetAvatarRenderStyle(_companionSettings.avatarRenderStyle);
            _bridge?.SetRoomRealismBlend(_companionSettings.roomRealismBlend);
            _bridge?.ApplyAvatarCalibration(_companionSettings.ToCalibrationProfile());
            if (_companionSettings.bodyProportions != null)
            {
                _bridge?.SetBodyProportions(
                    _companionSettings.bodyProportions.bustSize,
                    _companionSettings.bodyProportions.waistSlim,
                    _companionSettings.bodyProportions.hipWidth,
                    _companionSettings.bodyProportions.thighFull);
            }

            _voiceManager?.UpdateSettings(_companionSettings, _desktopSettings);
            _pushToTalkController?.ApplySettings(_desktopSettings);
            if (_bridge?.EnvironmentDirector != null)
            {
                _bridge.EnvironmentDirector.QuietLateNightWarmthEnabled = _desktopSettings.quietCompanionReactionsEnabled;
            }
            _voiceSidecarManager?.Configure(
                VoiceProsodyMapper.ParseLanguage(_desktopSettings.voiceLanguage),
                _desktopSettings.autoManageVoiceEngines,
                _desktopSettings.neuralTtsUrl,
                _desktopSettings.voiceVoxUrl);
            (_lmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(_desktopSettings.lmStudioUrl);

            _autonomyController?.ConfigureFromSettings(_desktopSettings);
            _pomodoroController?.Configure(
                _desktopSettings.pomodoroWorkMinutes,
                _desktopSettings.pomodoroShortBreakMinutes,
                _desktopSettings.pomodoroLongBreakMinutes,
                _desktopSettings.pomodoroCyclesBeforeLongBreak > 0
                    ? _desktopSettings.pomodoroCyclesBeforeLongBreak
                    : 4);
            ApplyStudioSettingsToServices();

            if (_windowController != null)
            {
                _windowController.SetFullscreenDndEnabled(_desktopSettings.fullscreenDndEnabled);
                _windowController.SetClickThroughLocked(_desktopSettings.clickThroughLocked);
                _windowController.SetScale(_desktopSettings.scale);
            }

            UpdateTtsButtonLabel();
            UpdateLanguageControls();
            UpdateVoiceEngineStatusReadout();
            UpdatePomodoroLabels(force: true);
        }

        /// <summary>
        /// Sends a user message (or clipboard prompt) through the offline-first LLM provider,
        /// streaming updates live to both Chat Drawer and Speech Bubble.
        /// </summary>
        public async Task<LlmChatResponse> SendChatMessageAsync(
            string rawMessage,
            bool isClipboardAssist = false,
            string displayUserSummary = null)
        {
            if (!_initialized || _isShutdown || string.IsNullOrWhiteSpace(rawMessage))
            {
                return null;
            }

            string trimmedPrompt = rawMessage.Trim();
            string shownUser = string.IsNullOrWhiteSpace(displayUserSummary) ? trimmedPrompt : displayUserSummary.Trim();

            CancelActiveChat();
            long chatGeneration = ++_activeChatGeneration;
            CancellationToken shutdownToken = _shutdownCts?.Token ?? CancellationToken.None;
            _activeChatCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
            CancellationToken ct = _activeChatCts.Token;

            long nowMs = _context?.Clock != null ? _context.Clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var userMsg = new ChatMessageDto
            {
                id = Guid.NewGuid().ToString("N"),
                role = "USER",
                text = shownUser,
                emotion = "neutral",
                gesture = "Idle",
                timestampMs = nowMs,
                tokensPerSec = 0f
            };
            _storage?.AppendChatMessage(userMsg);

            CreateStreamingAssistantRow();
            _isStreamingChat = true;
            _bridge?.SetThinking(true);
            _bridge?.SetGesture("Think", 2.0f);
            ShowSpeechBubble("...", "relaxed", "Think", autoHide: false);

            var sentenceExtractor = new StreamingSentenceExtractor();
            bool startedStreamTts = false;
            bool clearedThinking = false;
            string streamedEmotion = "neutral";
            string streamedGesture = "Idle";

            LlmChatResponse response = null;

            try
            {
                var request = BuildLlmRequest(trimmedPrompt);
                if (_llmProvider != null)
                {
                    Action<string> handlePartialText = partialText =>
                    {
                        if (_isShutdown || ct.IsCancellationRequested || _activeChatGeneration != chatGeneration) return;
                        UpdateStreamingAssistantRow(partialText);
                        ShowSpeechBubble(partialText, streamedEmotion, streamedGesture, autoHide: false);
                    };

                    Action<ParsedCompanionReply> handlePartialParsed = partialParsed =>
                    {
                        if (_isShutdown || ct.IsCancellationRequested || _activeChatGeneration != chatGeneration) return;

                        if (!clearedThinking &&
                            (!string.IsNullOrWhiteSpace(partialParsed.CleanText) ||
                             !string.Equals(partialParsed.Emotion, "neutral", StringComparison.OrdinalIgnoreCase) ||
                             !string.Equals(partialParsed.Gesture, "Idle", StringComparison.OrdinalIgnoreCase)))
                        {
                            clearedThinking = true;
                            _bridge?.SetThinking(false);
                        }

                        if (!string.Equals(partialParsed.Emotion, streamedEmotion, StringComparison.OrdinalIgnoreCase))
                        {
                            streamedEmotion = partialParsed.Emotion;
                            _bridge?.TransitionExpression(streamedEmotion, 0.16f);
                        }

                        if (!string.Equals(partialParsed.Gesture, streamedGesture, StringComparison.OrdinalIgnoreCase))
                        {
                            streamedGesture = partialParsed.Gesture;
                            _bridge?.SetGesture(streamedGesture, 3.0f);
                        }

                        if (_voiceManager != null && _voiceManager.IsTtsEnabled && !IsJapaneseLanguageActive())
                        {
                            IReadOnlyList<string> readySentences = sentenceExtractor.FeedCumulativeText(partialParsed.CleanText);
                            for (int i = 0; i < readySentences.Count; i++)
                            {
                                _voiceManager.EnqueueSpeechChunk(
                                    readySentences[i],
                                    streamedEmotion,
                                    isAmbient: false,
                                    spokenJapaneseText: null,
                                    flushExisting: !startedStreamTts);
                                startedStreamTts = true;
                            }
                        }
                    };

                    if (_llmProvider is LocalLlmClient localLlm)
                    {
                        response = await localLlm.StreamChatAsync(
                            request,
                            handlePartialText,
                            handlePartialParsed,
                            ct);
                    }
                    else
                    {
                        response = await _llmProvider.StreamChatAsync(
                            request,
                            partialText =>
                            {
                                handlePartialText(partialText);
                                handlePartialParsed(EmotionGestureParser.Parse(partialText));
                            },
                            ct);
                    }
                }
                else
                {
                    var fallback = new LocalPersonaFallback(_context?.Clock);
                    ParsedCompanionReply parsed = EmotionGestureParser.Parse(
                        fallback.GenerateReply(
                            trimmedPrompt,
                            _storage?.LoadPinnedMemories(),
                            preferBilingualJapanese: IsJapaneseLanguageActive()));
                    response = new LlmChatResponse(
                        parsed.CleanText,
                        parsed.CleanText,
                        parsed.Emotion,
                        parsed.Gesture,
                        true,
                        "Offline Persona",
                        0f,
                        "offline",
                        parsed.SpokenJapaneseText);
                }
            }
            catch (OperationCanceledException)
            {
                if (_activeChatGeneration == chatGeneration)
                {
                    _bridge?.SetThinking(false);
                    RemoveStreamingAssistantRow();
                    _isStreamingChat = false;
                }
                return null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DesktopCompanionUi] Chat request failed: {ex.Message}");
                if (_activeChatGeneration == chatGeneration)
                {
                    _bridge?.SetThinking(false);
                    RemoveStreamingAssistantRow();
                    _isStreamingChat = false;
                    ShowSpeechBubble("I encountered a momentary hiccup while responding.", "sad", "Think", autoHide: true);
                }
                return null;
            }

            if (_isShutdown || ct.IsCancellationRequested || _activeChatGeneration != chatGeneration || response == null)
            {
                if (_activeChatGeneration == chatGeneration)
                {
                    _bridge?.SetThinking(false);
                    RemoveStreamingAssistantRow();
                    _isStreamingChat = false;
                }
                return null;
            }

            _bridge?.SetThinking(false);
            RemoveStreamingAssistantRow();
            _isStreamingChat = false;

            _bridge?.TransitionExpression(response.Emotion, 0.16f);
            if (!string.Equals(response.Gesture, streamedGesture, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(streamedGesture, "Idle", StringComparison.OrdinalIgnoreCase))
            {
                _bridge?.SetGesture(response.Gesture, 3.0f);
            }

            if (startedStreamTts && _voiceManager != null && _voiceManager.IsTtsEnabled && !IsJapaneseLanguageActive())
            {
                string remainingTail = sentenceExtractor.FlushRemainder(response.CleanText);
                if (!string.IsNullOrWhiteSpace(remainingTail))
                {
                    _voiceManager.EnqueueSpeechChunk(
                        remainingTail,
                        response.Emotion,
                        isAmbient: false,
                        spokenJapaneseText: null,
                        flushExisting: false);
                }
            }

            long replyTimeMs = _context?.Clock != null ? _context.Clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var assistantMsg = new ChatMessageDto
            {
                id = Guid.NewGuid().ToString("N"),
                role = "ASSISTANT",
                text = response.CleanText,
                emotion = response.Emotion,
                gesture = response.Gesture,
                timestampMs = replyTimeMs,
                tokensPerSec = response.TokensPerSec
            };
            _storage?.AppendChatMessage(assistantMsg);

            ShowSpeechBubble(response.CleanText, response.Emotion, response.Gesture, autoHide: true);

            _suppressNextSpeechEventBubble = true;
            try
            {
                _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                    response.CleanText,
                    response.Emotion,
                    response.Gesture,
                    speakVoice: !startedStreamTts,
                    isAmbient: false,
                    spokenJapaneseText: response.SpokenJapaneseText));
            }
            finally
            {
                _suppressNextSpeechEventBubble = false;
            }

            return response;
        }

        /// <summary>
        /// Explicit on-click-only clipboard assist action (#4). Never invoked from Tick().
        /// </summary>
        public async Task<bool> TriggerClipboardActionAsync(ClipboardActionMode mode, string customQuestion = null)
        {
            if (!_initialized || _isShutdown) return false;

            if (_activeDrawer == ActiveDrawer.Clipboard)
            {
                SetActiveDrawer(ActiveDrawer.None);
            }

            if (!ClipboardAssistantService.TryReadSystemClipboardPrompt(mode, out string prompt, out string error, customQuestion))
            {
                ShowSpeechBubble(error, "relaxed", "Think", autoHide: true);
                return false;
            }

            string summary = mode == ClipboardActionMode.CustomAsk && !string.IsNullOrWhiteSpace(customQuestion)
                ? $"[Clipboard: Ask] {customQuestion.Trim()}"
                : $"[Clipboard: {mode}]";

            LlmChatResponse reply = await SendChatMessageAsync(prompt, isClipboardAssist: true, displayUserSummary: summary);
            return reply != null;
        }

        /// <summary>
        /// Toggles spoken voice language between English (Kokoro) and Japanese + EN Subtitles (VOICEVOX).
        /// </summary>
        public void ToggleVoiceLanguage()
        {
            if (_isShutdown || _view == null) return;
            VoiceLanguage next = IsJapaneseLanguageActive() ? VoiceLanguage.English : VoiceLanguage.Japanese;
            _desktopSettings.voiceLanguage = VoiceProsodyMapper.ToLanguageCode(next);
            SaveDesktopSettings();
            ApplyAllSettingsToServices();
            SyncSettingsControlsFromDto();

            SetSettingsFeedback(
                next == VoiceLanguage.Japanese
                    ? "Language: Japanese + EN Subtitles (VOICEVOX)."
                    : "Language: English (Kokoro).",
                isError: false);
        }

        /// <summary>
        /// Cycles the active voice preset for the currently selected language.
        /// </summary>
        public void CycleVoicePreset()
        {
            if (_isShutdown || _view == null) return;
            VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(_desktopSettings.voiceLanguage);
            IReadOnlyList<VoicePresetOption> options = VoiceProsodyMapper.GetPresetsForLanguage(lang);
            if (options.Count == 0) return;

            string currentId = lang == VoiceLanguage.Japanese
                ? _desktopSettings.japaneseVoicePreset
                : _desktopSettings.englishVoicePreset;

            int nextIdx = 0;
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Id, currentId, StringComparison.OrdinalIgnoreCase))
                {
                    nextIdx = (i + 1) % options.Count;
                    break;
                }
            }

            VoicePresetOption chosen = options[nextIdx];
            if (lang == VoiceLanguage.Japanese)
            {
                _desktopSettings.japaneseVoicePreset = chosen.Id;
            }
            else
            {
                _desktopSettings.englishVoicePreset = chosen.Id;
            }

            SaveDesktopSettings();
            ApplyAllSettingsToServices();
            SyncSettingsControlsFromDto();
            SetSettingsFeedback($"Voice preset: {chosen.DisplayName}.", isError: false);
        }

        /// <summary>
        /// Cycles the preferred LM Studio model across known defaults and discovered local models.
        /// </summary>
        public void CyclePreferredLmStudioModel()
        {
            if (_isShutdown || _view == null) return;

            var candidates = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddCandidate(string id)
            {
                if (!string.IsNullOrWhiteSpace(id) &&
                    LmStudioProcessManager.IsSafeModelIdentifier(id.Trim()) &&
                    seen.Add(id.Trim()))
                {
                    candidates.Add(id.Trim());
                }
            }

            AddCandidate(LmStudioProcessManager.PreferredPrimaryModel);
            AddCandidate(LmStudioProcessManager.PreferredSecondaryModel);
            for (int i = 0; i < _downloadedCliModels.Count; i++) AddCandidate(_downloadedCliModels[i]);
            for (int i = 0; i < _discoveredModels.Count; i++) AddCandidate(_discoveredModels[i]);

            if (candidates.Count == 0) return;

            string current = !string.IsNullOrWhiteSpace(_view.PreferredModelInput?.text)
                ? _view.PreferredModelInput.text.Trim()
                : _desktopSettings.preferredLmStudioModel;

            int nextIdx = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(candidates[i], current, StringComparison.OrdinalIgnoreCase))
                {
                    nextIdx = (i + 1) % candidates.Count;
                    break;
                }
            }

            string chosen = candidates[nextIdx];
            _desktopSettings.preferredLmStudioModel = chosen;
            SaveDesktopSettings();
            SyncSettingsControlsFromDto();
            SetSettingsFeedback($"Preferred model: {chosen}.", isError: false);
        }

        /// <summary>
        /// Starts LM Studio if needed and loads the preferred model on loopback, updating UI status.
        /// </summary>
        public async Task<LmStudioConnectResult> ConnectAndLoadLmStudioAsync(string preferredModelOverride = null)
        {
            if (!_initialized || _isShutdown || _view == null || _lmStudioManager == null)
            {
                return new LmStudioConnectResult(false, string.Empty, "LM Studio manager is unavailable.");
            }

            if (_isConnectingLmStudio || _lmStudioManager.IsBusy)
            {
                return new LmStudioConnectResult(false, string.Empty, "LM Studio connection already in progress.");
            }

            string url = _view.LmStudioUrlInput != null && !string.IsNullOrWhiteSpace(_view.LmStudioUrlInput.text)
                ? _view.LmStudioUrlInput.text.Trim()
                : _desktopSettings.lmStudioUrl;
            if (!LoopbackUrlValidator.TryValidate(url, out _, out string urlErr))
            {
                SetSettingsFeedback($"Blocked URL: {urlErr}", isError: true);
                return new LmStudioConnectResult(false, string.Empty, $"Blocked URL: {urlErr}");
            }

            string candidateModel = !string.IsNullOrWhiteSpace(preferredModelOverride)
                ? preferredModelOverride.Trim()
                : (!string.IsNullOrWhiteSpace(_view.PreferredModelInput?.text)
                    ? _view.PreferredModelInput.text.Trim()
                    : (_desktopSettings.preferredLmStudioModel ?? string.Empty).Trim());

            if (candidateModel.Length > 0 && !LmStudioProcessManager.IsSafeModelIdentifier(candidateModel))
            {
                const string invalidMsg = "Invalid model identifier (use letters, digits, ., _, :, /, @, -).";
                SetSettingsFeedback(invalidMsg, isError: true);
                return new LmStudioConnectResult(false, string.Empty, invalidMsg);
            }

            _desktopSettings.lmStudioUrl = url;
            if (candidateModel.Length > 0)
            {
                _desktopSettings.preferredLmStudioModel = candidateModel;
            }
            (_lmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(url);
            SaveDesktopSettings();

            _isConnectingLmStudio = true;
            SetLmStudioConnectBusyUi(true);
            SetSettingsFeedback("Starting LM Studio...", isError: false);

            try
            {
                CancellationToken shutdownToken = _shutdownCts?.Token ?? CancellationToken.None;
                LmStudioConnectResult result = await _lmStudioManager.StartServerAndLoadModelAsync(candidateModel, shutdownToken);
                if (_isShutdown || _view == null)
                {
                    return result;
                }

                if (result.DiscoveredModels != null && result.DiscoveredModels.Count > 0)
                {
                    _discoveredModels.Clear();
                    _discoveredModels.AddRange(result.DiscoveredModels);
                    RebuildModelsList();
                }

                if (result.Success)
                {
                    if (!string.IsNullOrWhiteSpace(result.LoadedModelId))
                    {
                        _desktopSettings.selectedModel = result.LoadedModelId;
                        SaveDesktopSettings();
                    }

                    SyncSettingsControlsFromDto();

                    if (_llmProvider == null || _llmProvider.LastConnectionState != LlmConnectionState.Connected)
                    {
                        string activeLabel = string.IsNullOrWhiteSpace(result.LoadedModelId)
                            ? "LM Studio"
                            : $"LM Studio ({result.LoadedModelId})";
                        UpdateLlmStatusBadge(LlmConnectionState.Connected, activeLabel);
                    }

                    SetSettingsFeedback(result.Message, isError: false);
                }
                else
                {
                    SetSettingsFeedback(result.Message, isError: true);
                }

                return result;
            }
            catch (OperationCanceledException)
            {
                return new LmStudioConnectResult(false, string.Empty, "LM Studio connection cancelled.");
            }
            catch (Exception ex)
            {
                if (!_isShutdown && _view != null)
                {
                    SetSettingsFeedback($"LM Studio connect failed: {ex.Message}", isError: true);
                }
                return new LmStudioConnectResult(false, string.Empty, ex.Message);
            }
            finally
            {
                _isConnectingLmStudio = false;
                if (!_isShutdown && _view != null)
                {
                    SetLmStudioConnectBusyUi(false);
                }
            }
        }

        // ---------------------------------------------------------------------
        // Event & Callback Wiring
        // ---------------------------------------------------------------------

        private void BindUiCallbacks()
        {
            _view.SpeechCloseButton.onClick.AddListener(HideSpeechBubble);

            // Hover Dock
            _view.DockChatButton.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Chat));
            _view.DockClipButton.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Clipboard));
            _view.DockTasksButton.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Tasks));
            _view.DockPomoButton.onClick.AddListener(() => _pomodoroController?.ToggleStartPause());
            _view.DockDanceButton?.onClick.AddListener(OnToggleDanceModeClicked);
            _view.DockWardrobeButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Wardrobe));
            _view.DockStudioButton.onClick.AddListener(OnToggleWindowModeClicked);
            _view.DockLangButton.onClick.AddListener(ToggleVoiceLanguage);
            _view.DockTtsButton.onClick.AddListener(OnToggleTtsQuickClicked);
            _view.DockGearButton.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Settings));
            _view.DockTrayButton.onClick.AddListener(() => _windowController?.SetUserVisible(false));

            // Clipboard Sub-Menu
            _view.ClipCloseButton.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            _view.ClipSummarizeButton.onClick.AddListener(() => RunClipboardClickAsync(ClipboardActionMode.Summarize).SafeFireAndForget(nameof(RunClipboardClickAsync)));
            _view.ClipExplainButton.onClick.AddListener(() => RunClipboardClickAsync(ClipboardActionMode.ExplainCode).SafeFireAndForget(nameof(RunClipboardClickAsync)));
            _view.ClipProofreadButton.onClick.AddListener(() => RunClipboardClickAsync(ClipboardActionMode.Proofread).SafeFireAndForget(nameof(RunClipboardClickAsync)));
            _view.ClipTranslateButton.onClick.AddListener(() => RunClipboardClickAsync(ClipboardActionMode.Translate).SafeFireAndForget(nameof(RunClipboardClickAsync)));
            _view.ClipCustomAskButton.onClick.AddListener(() => RunClipboardClickAsync(ClipboardActionMode.CustomAsk, _view.ClipCustomInput.text).SafeFireAndForget(nameof(RunClipboardClickAsync)));

            // Chat Drawer
            _view.ChatCloseButton.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            _view.ChatMemoryMapButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.MemoryMindMap));
            _view.ChatConnectLlmButton.onClick.AddListener(() => OnConnectLmStudioClickedAsync().SafeFireAndForget(nameof(OnConnectLmStudioClickedAsync)));
            _view.ChatSendButton.onClick.AddListener(() => OnSendChatClickedAsync().SafeFireAndForget(nameof(OnSendChatClickedAsync)));
            _view.ChatInputField.onSubmit.AddListener(_ => OnSendChatClickedAsync().SafeFireAndForget(nameof(OnSendChatClickedAsync)));
            var chatRelay = _view.ChatInputField.gameObject.AddComponent<TypingFocusRelay>();
            chatRelay.OnTypingFocusChanged = typing =>
            {
                _autonomyController?.SetUserTyping(typing);
                _bridge?.SetListening(typing, typing ? 0.45f : 0f);
            };
            _view.ChatInputField.onValueChanged.AddListener(_ =>
            {
                if (_view.ChatInputField.isFocused)
                {
                    _autonomyController?.SetUserTyping(true);
                    _bridge?.SetListening(true, 0.50f);
                }
            });

            foreach (var kvp in _view.ChatGestureChips)
            {
                string gesture = kvp.Key;
                kvp.Value.onClick.AddListener(() => _bridge?.SetGesture(gesture, 2.5f));
            }

            // Tasks & Reminders Popover
            _view.TasksCloseButton.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            _view.PomodoroStartPauseButton.onClick.AddListener(() => _pomodoroController?.ToggleStartPause());
            _view.PomodoroSkipButton.onClick.AddListener(() => _pomodoroController?.SkipPhase());
            _view.PomodoroResetButton.onClick.AddListener(() => _pomodoroController?.Reset());
            _view.ActiveReminderSnoozeButton.onClick.AddListener(OnSnoozeActiveReminder);
            _view.ActiveReminderDismissButton.onClick.AddListener(OnDismissActiveReminder);
            _view.TodoAddButton.onClick.AddListener(OnAddTodoClicked);
            _view.TodoInputField.onSubmit.AddListener(_ => OnAddTodoClicked());
            _view.Reminder15Button.onClick.AddListener(() => OnQuickReminderClicked(15));
            _view.Reminder30Button.onClick.AddListener(() => OnQuickReminderClicked(30));
            _view.HydrationToggle.onValueChanged.AddListener(OnHydrationToggleChanged);

            // Settings Tabs
            _view.SettingsCloseButton.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            _view.TabAvatarButton.onClick.AddListener(() => SelectSettingsTab(0));
            _view.TabAiButton.onClick.AddListener(() => SelectSettingsTab(1));
            _view.TabDesktopButton.onClick.AddListener(() => SelectSettingsTab(2));

            // Avatar Tab
            _view.LoadCustomVrmButton.onClick.AddListener(() => OnLoadCustomVrmClickedAsync().SafeFireAndForget(nameof(OnLoadCustomVrmClickedAsync)));
            _view.ResetDefaultVrmButton.onClick.AddListener(OnResetDefaultVrmClicked);
            _view.RenderStyleCycleButton?.onClick.AddListener(OnCycleAvatarRenderStyleClicked);
            _view.OpenImportCalibrationButton?.onClick.AddListener(OpenImportCalibrationModal);
            _view.BustSlider.onValueChanged.AddListener(_ => OnBodyProportionSliderChanged());
            _view.WaistSlider.onValueChanged.AddListener(_ => OnBodyProportionSliderChanged());
            _view.HipSlider.onValueChanged.AddListener(_ => OnBodyProportionSliderChanged());
            _view.ThighSlider.onValueChanged.AddListener(_ => OnBodyProportionSliderChanged());

            foreach (var kvp in _view.CameraPresetButtons)
            {
                string preset = kvp.Key;
                kvp.Value.onClick.AddListener(() => _bridge?.SetCameraPreset(preset));
            }
            foreach (var kvp in _view.BackdropPresetButtons)
            {
                string preset = kvp.Key;
                kvp.Value.onClick.AddListener(() =>
                {
                    if (_companionSettings != null)
                    {
                        _companionSettings.backdropPreset = MiyukiBackdropController.NormalizePresetName(preset);
                    }
                    _bridge?.SetBackdropPreset(preset);
                    SaveCompanionSettings();
                    UpdateBackdropPresetButtons();
                });
            }
            foreach (var kvp in _view.WorkPeriodButtons)
            {
                string period = kvp.Key;
                kvp.Value.onClick.AddListener(() =>
                {
                    string normalized = MiyukiEnvironmentDirector.ToWorkPeriodName(MiyukiEnvironmentDirector.ParseWorkPeriod(period));
                    if (_companionSettings != null)
                    {
                        _companionSettings.workPeriod = normalized;
                    }
                    _bridge?.SetWorkPeriod(normalized, immediate: false);
                    SaveCompanionSettings();
                    UpdateWorkPeriodAndWeatherButtons();
                });
            }
            foreach (var kvp in _view.WeatherPresetButtons)
            {
                string weather = kvp.Key;
                kvp.Value.onClick.AddListener(() =>
                {
                    string normalized = MiyukiEnvironmentDirector.ToWeatherPresetName(MiyukiEnvironmentDirector.ParseWeatherPreset(weather));
                    if (_companionSettings != null)
                    {
                        _companionSettings.weatherPreset = normalized;
                    }
                    _bridge?.SetWeatherPreset(normalized, immediate: false);
                    SaveCompanionSettings();
                    UpdateWorkPeriodAndWeatherButtons();
                });
            }
            foreach (var kvp in _view.ActivityButtons)
            {
                string activity = kvp.Key;
                kvp.Value.onClick.AddListener(() => _bridge?.SetActivity(activity, syncCamera: true));
            }
            foreach (var kvp in _view.LightingPresetButtons)
            {
                string preset = kvp.Key;
                kvp.Value.onClick.AddListener(() =>
                {
                    _companionSettings.environmentPreset = preset;
                    _bridge?.SetEnvironmentPreset(preset);
                    SaveCompanionSettings();
                });
            }
            foreach (var kvp in _view.LivelinessPresetButtons)
            {
                string preset = kvp.Key;
                kvp.Value.onClick.AddListener(() =>
                {
                    if (_companionSettings != null)
                    {
                        _companionSettings.interactionLiveliness = InteractionLivelinessProfile.Normalize(preset);
                    }
                    _bridge?.SetLiveliness(preset);
                    SaveCompanionSettings();
                    UpdateLivelinessButtons();
                });
            }
            foreach (var kvp in _view.ExpressionButtons)
            {
                string emotion = kvp.Key;
                kvp.Value.onClick.AddListener(() => _bridge?.SetExpression(emotion));
            }
            foreach (var kvp in _view.SettingsGestureButtons)
            {
                string gesture = kvp.Key;
                kvp.Value.onClick.AddListener(() => _bridge?.SetGesture(gesture, 2.5f));
            }

            // AI & Memory Tab
            _view.ConnectLmStudioButton.onClick.AddListener(() => OnConnectLmStudioClickedAsync().SafeFireAndForget(nameof(OnConnectLmStudioClickedAsync)));
            _view.AutoStartLmStudioToggle.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents) return;
                _desktopSettings.autoStartLmStudio = val;
                SaveDesktopSettings();
                SetSettingsFeedback(val ? "Auto-Start LM Studio enabled." : "Auto-Start LM Studio disabled.", isError: false);
            });
            _view.PreferredModelInput.onEndEdit.AddListener(_ => SaveAiTabSettings());
            _view.CyclePreferredModelButton.onClick.AddListener(CyclePreferredLmStudioModel);
            _view.LmStudioUrlInput.onValueChanged.AddListener(OnLmStudioUrlEdited);
            _view.LmStudioUrlInput.onEndEdit.AddListener(_ => SaveAiTabSettings());
            _view.RefreshModelsButton.onClick.AddListener(() => OnRefreshModelsClickedAsync().SafeFireAndForget(nameof(OnRefreshModelsClickedAsync)));
            _view.ApplySystemPromptButton.onClick.AddListener(SaveAiTabSettings);
            _view.TemperatureSlider.onValueChanged.AddListener(val =>
            {
                _view.TemperatureValueText.text = val.ToString("0.00");
                if (!_suppressUiEvents) SaveAiTabSettings();
            });
            _view.AddMemoryButton.onClick.AddListener(OnAddPinnedMemoryClicked);
            _view.MemoryInputField.onSubmit.AddListener(_ => OnAddPinnedMemoryClicked());
            _view.ExportBackupButton.onClick.AddListener(OnExportBackupClicked);
            _view.ImportBackupButton.onClick.AddListener(OnImportBackupClicked);
            _view.ClearChatButton.onClick.AddListener(OnClearChatClicked);

            // Voice & Desktop Tab
            _view.VoiceLanguageButton.onClick.AddListener(ToggleVoiceLanguage);
            _view.VoicePresetButton.onClick.AddListener(CycleVoicePreset);
            _view.TtsEnabledToggle.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents) return;
                _companionSettings.ttsEnabled = val;
                SaveCompanionSettings();
                UpdateTtsButtonLabel();
            });
            _view.EmotionProsodyToggle.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents) return;
                _desktopSettings.emotionProsodyEnabled = val;
                SaveDesktopSettings();
                ApplyAllSettingsToServices();
            });
            _view.AutoManageVoiceEnginesToggle.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents) return;
                _desktopSettings.autoManageVoiceEngines = val;
                SaveDesktopSettings();
                ApplyAllSettingsToServices();
            });
            _view.SpeechRateSlider.onValueChanged.AddListener(val =>
            {
                _view.SpeechRateValueText.text = val.ToString("0.00");
                if (_suppressUiEvents) return;
                _companionSettings.speechRate = val;
                SaveCompanionSettings();
            });
            _view.SpeechVolumeSlider.onValueChanged.AddListener(val =>
            {
                _view.SpeechVolumeValueText.text = val.ToString("0.00");
                if (!_suppressUiEvents) _voiceManager?.SetVolume(val);
            });
            _view.TestVoiceButton.onClick.AddListener(OnTestVoiceClicked);
            _view.NeuralTtsEnabledToggle.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents) return;
                _desktopSettings.neuralTtsEnabled = val;
                SaveDesktopSettings();
                ApplyAllSettingsToServices();
            });
            _view.NeuralTtsUrlInput.onValueChanged.AddListener(OnNeuralTtsUrlEdited);
            _view.NeuralTtsUrlInput.onEndEdit.AddListener(_ => SaveNeuralTtsUrl());
            _view.VoiceVoxUrlInput.onValueChanged.AddListener(OnVoiceVoxUrlEdited);
            _view.VoiceVoxUrlInput.onEndEdit.AddListener(_ => SaveVoiceVoxUrl());
            _view.IdleAutonomyToggle.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents) return;
                _desktopSettings.idleAutonomyEnabled = val;
                SaveDesktopSettings();
            });

            _view.PomoWorkMinusButton.onClick.AddListener(() => AdjustPomodoroMinutes(workDelta: -1));
            _view.PomoWorkPlusButton.onClick.AddListener(() => AdjustPomodoroMinutes(workDelta: 1));
            _view.PomoShortMinusButton.onClick.AddListener(() => AdjustPomodoroMinutes(shortDelta: -1));
            _view.PomoShortPlusButton.onClick.AddListener(() => AdjustPomodoroMinutes(shortDelta: 1));
            _view.PomoLongMinusButton.onClick.AddListener(() => AdjustPomodoroMinutes(longDelta: -1));
            _view.PomoLongPlusButton.onClick.AddListener(() => AdjustPomodoroMinutes(longDelta: 1));

            _view.FullscreenDndToggle.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents) return;
                _desktopSettings.fullscreenDndEnabled = val;
                _windowController?.SetFullscreenDndEnabled(val);
                SaveDesktopSettings();
            });

            foreach (var kvp in _view.SnapAnchorButtons)
            {
                DesktopCornerAnchor anchor = kvp.Key;
                kvp.Value.onClick.AddListener(() =>
                {
                    _desktopSettings.cornerAnchor = anchor.ToString();
                    _windowController?.SnapToAnchor(anchor);
                    SaveCurrentWindowRectToDesktopSettings();
                });
            }

            _view.CycleMonitorButton.onClick.AddListener(() =>
            {
                _windowController?.CycleMonitor();
                SaveCurrentWindowRectToDesktopSettings();
            });

            _view.ClickThroughLockToggle.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents) return;
                _desktopSettings.clickThroughLocked = val;
                _windowController?.SetClickThroughLocked(val);
                SaveDesktopSettings();
            });

            _view.StartupToggle.onValueChanged.AddListener(OnStartupToggleChanged);
            _view.OpenSetupWizardAiButton?.onClick.AddListener(OpenSetupWizard);
            _view.OpenSetupWizardDesktopButton?.onClick.AddListener(OpenSetupWizard);
            _view.OpenMemoryMapAiButton?.onClick.AddListener(OpenMemoryMindMapModal);
            _view.OpenMcpBridgeAiButton?.onClick.AddListener(OpenMcpBridgeModal);
            _view.OpenLanSyncAiButton?.onClick.AddListener(OpenLanSyncModal);

            BindSetupWizardCallbacks();
        }

        private void BindSetupWizardCallbacks()
        {
            if (_view == null) return;

            _view.SetupWizardCloseButton?.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));

            foreach (var kvp in _view.WizardBackendButtons)
            {
                LlmBackendKind backend = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnWizardBackendSelected(backend));
            }

            _view.WizardModelModeButton?.onClick.AddListener(OnWizardModelModeToggled);
            _view.WizardLlmUrlInput?.onValueChanged.AddListener(url => ValidateUrlFieldStatus(_view.WizardLlmUrlStatusText, url));
            _view.WizardLlmUrlInput?.onEndEdit.AddListener(_ => SaveWizardLlmUrl());
            _view.WizardDiscoverWarmupButton?.onClick.AddListener(() => OnWizardDiscoverAndWarmupClickedAsync().SafeFireAndForget(nameof(OnWizardDiscoverAndWarmupClickedAsync)));
            _view.WizardTestVoiceButton?.onClick.AddListener(() =>
            {
                float rate = _view.SpeechRateSlider != null ? _view.SpeechRateSlider.value : 1.04f;
                float vol = _view.SpeechVolumeSlider != null ? _view.SpeechVolumeSlider.value : 0.90f;
                _voiceManager?.TestVoice(rate, vol);
            });
            _view.WizardWhisperUrlInput?.onValueChanged.AddListener(url => ValidateUrlFieldStatus(_view.WizardWhisperUrlStatusText, url));
            _view.WizardWhisperUrlInput?.onEndEdit.AddListener(_ => SaveWizardWhisperUrl());
            _view.WizardCheckWhisperButton?.onClick.AddListener(() => OnWizardCheckWhisperClickedAsync().SafeFireAndForget(nameof(OnWizardCheckWhisperClickedAsync)));
            _view.WizardPushToTalkToggle?.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents) return;
                _desktopSettings.pushToTalkEnabled = val;
                SaveDesktopSettings();
                _pushToTalkController?.ApplySettings(_desktopSettings);
                SyncSetupWizardControls();
            });
            _view.WizardQuietReactionsToggle?.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents) return;
                _desktopSettings.quietCompanionReactionsEnabled = val;
                SaveDesktopSettings();
                ApplyAllSettingsToServices();
                SyncSetupWizardControls();
            });
        }

        private void SubscribeBusEvents()
        {
            if (_eventBus == null) return;
            _eventBus.Subscribe<ChatMessageAddedEvent>(HandleChatMessageAdded);
            _eventBus.Subscribe<LlmStatusChangedEvent>(HandleLlmStatusChanged);
            _eventBus.Subscribe<VoiceEngineStatusChangedEvent>(HandleVoiceEngineStatusChanged);
            _eventBus.Subscribe<WhisperSttStatusChangedEvent>(HandleWhisperSttStatusChanged);
            _eventBus.Subscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
            _eventBus.Subscribe<TasksAndRemindersUpdatedEvent>(HandleTasksUpdated);
            _eventBus.Subscribe<CompanionSpeechRequestedEvent>(HandleSpeechRequested);
            _eventBus.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
            _eventBus.Subscribe<ReminderTriggeredEvent>(HandleReminderTriggered);
            _eventBus.Subscribe<WindowModeChangedEvent>(HandleWindowModeChanged);
            _eventBus.Subscribe<AvatarChangedEvent>(HandleAvatarChanged);
            _eventBus.Subscribe<AvatarInteractionEvent>(HandleAvatarInteraction);
            SubscribeStudioBusEvents();
        }

        private void UnsubscribeBusEvents()
        {
            if (_eventBus == null) return;
            _eventBus.Unsubscribe<ChatMessageAddedEvent>(HandleChatMessageAdded);
            _eventBus.Unsubscribe<LlmStatusChangedEvent>(HandleLlmStatusChanged);
            _eventBus.Unsubscribe<VoiceEngineStatusChangedEvent>(HandleVoiceEngineStatusChanged);
            _eventBus.Unsubscribe<WhisperSttStatusChangedEvent>(HandleWhisperSttStatusChanged);
            _eventBus.Unsubscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
            _eventBus.Unsubscribe<TasksAndRemindersUpdatedEvent>(HandleTasksUpdated);
            _eventBus.Unsubscribe<CompanionSpeechRequestedEvent>(HandleSpeechRequested);
            _eventBus.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
            _eventBus.Unsubscribe<ReminderTriggeredEvent>(HandleReminderTriggered);
            _eventBus.Unsubscribe<WindowModeChangedEvent>(HandleWindowModeChanged);
            _eventBus.Unsubscribe<AvatarChangedEvent>(HandleAvatarChanged);
            _eventBus.Unsubscribe<AvatarInteractionEvent>(HandleAvatarInteraction);
            UnsubscribeStudioBusEvents();
        }

        // ---------------------------------------------------------------------
        // Event Bus Handlers
        // ---------------------------------------------------------------------

        private void HandleChatMessageAdded(ChatMessageAddedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            RebuildChatHistory();
        }

        private void HandleLlmStatusChanged(LlmStatusChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            UpdateLlmStatusBadge(evt.State, evt.BackendLabel);
        }

        private void HandleVoiceEngineStatusChanged(VoiceEngineStatusChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            _lastVoiceEngineStatus = evt.Status;
            _lastVoiceEngineDetail = evt.Detail;
            UpdateVoiceEngineStatusReadout();
        }

        private void HandleWhisperSttStatusChanged(WhisperSttStatusChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            _lastWhisperStatus = evt.Status;
            _lastWhisperDetail = evt.Detail;
            UpdateWhisperStatusReadout();
        }

        private void HandleSettingsUpdated(SettingsUpdatedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            if (evt.CompanionSettings != null) _companionSettings = evt.CompanionSettings.Clone();
            if (evt.DesktopSettings != null) _desktopSettings = evt.DesktopSettings.Clone();
            SyncSettingsControlsFromDto();
            UpdateTtsButtonLabel();
            UpdateLanguageControls();
            UpdateVoiceEngineStatusReadout();
        }

        private void HandleTasksUpdated(TasksAndRemindersUpdatedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            RebuildTasksAndReminders();
        }

        private void HandleSpeechRequested(CompanionSpeechRequestedEvent evt)
        {
            if (_isShutdown || _view == null || _suppressNextSpeechEventBubble) return;
            if (_storyController != null && _storyController.IsStoryActive)
            {
                return;
            }
            if (evt.IsAmbient && _windowController != null && _windowController.IsSuppressedByFullscreenDnd)
            {
                return;
            }
            ShowSpeechBubble(evt.Text, evt.Emotion, evt.Gesture, autoHide: true);
        }

        private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            HandleStudioPomodoroPhaseChanged(evt);
            UpdatePomodoroLabels(force: true);
        }

        private void HandleReminderTriggered(ReminderTriggeredEvent evt)
        {
            if (_isShutdown || _view == null) return;
            _activeTriggeredReminderId = evt.ReminderId;
            if (_view.ActiveReminderBanner != null)
            {
                _view.ActiveReminderTitleText.text = $"Reminder: {evt.Title}";
                _view.ActiveReminderBanner.SetActive(true);
            }
        }

        private void HandleWindowModeChanged(WindowModeChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            _view.ApplyWindowLayout(evt.Mode);
            UpdateModeButtons(evt.Mode);
            UpdateDanceUiControls();
            UpdateCameraModalFraming(_activeDrawer, evt.Mode == DesktopWindowMode.Studio);

            _suppressUiEvents = true;
            try
            {
                if (_view.ClickThroughLockToggle != null)
                {
                    _view.ClickThroughLockToggle.isOn = evt.ClickThroughLocked;
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }

            _desktopSettings.windowMode = evt.Mode.ToString();
            _desktopSettings.clickThroughLocked = evt.ClickThroughLocked;
            _storage?.SaveDesktopSettings(_desktopSettings);
        }

        private void HandleAvatarChanged(AvatarChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            _view.ActiveAvatarLabel.text = evt.IsCustomAvatar
                ? $"Active: {evt.DisplayName} (Custom VRM)"
                : "Active: Shiba Miyuki (Default)";
        }

        private void HandleAvatarInteraction(AvatarInteractionEvent evt)
        {
            if (evt.InteractionKind == AvatarInteractionKind.Dragged)
            {
                SaveCurrentWindowRectToDesktopSettings();
            }
        }

        // ---------------------------------------------------------------------
        // UI Action Handlers
        // ---------------------------------------------------------------------

        private void ToggleDrawer(ActiveDrawer target)
        {
            SetActiveDrawer(_activeDrawer == target ? ActiveDrawer.None : target);
        }

        private void SetActiveDrawer(ActiveDrawer drawer)
        {
            if (_view == null) return;
            _activeDrawer = drawer;

            _view.ChatDrawerRoot.SetActive(drawer == ActiveDrawer.Chat);
            _view.TasksPopoverRoot.SetActive(drawer == ActiveDrawer.Tasks);
            _view.SettingsDrawerRoot.SetActive(drawer == ActiveDrawer.Settings);
            _view.ClipboardMenuRoot.SetActive(drawer == ActiveDrawer.Clipboard);
            if (_view.ScheduleModalRoot != null) _view.ScheduleModalRoot.SetActive(drawer == ActiveDrawer.Schedule);
            if (_view.EnvironmentModalRoot != null) _view.EnvironmentModalRoot.SetActive(drawer == ActiveDrawer.Environment);
            if (_view.PlaylistModalRoot != null) _view.PlaylistModalRoot.SetActive(drawer == ActiveDrawer.Playlist);
            if (_view.WardrobeModalRoot != null) _view.WardrobeModalRoot.SetActive(drawer == ActiveDrawer.Wardrobe);
            if (_view.SetupWizardRoot != null) _view.SetupWizardRoot.SetActive(drawer == ActiveDrawer.SetupWizard);
            if (_view.MemoryMindMapModalRoot != null) _view.MemoryMindMapModalRoot.SetActive(drawer == ActiveDrawer.MemoryMindMap);
            if (_view.McpBridgeModalRoot != null) _view.McpBridgeModalRoot.SetActive(drawer == ActiveDrawer.McpBridge);
            if (_view.LanSyncModalRoot != null) _view.LanSyncModalRoot.SetActive(drawer == ActiveDrawer.LanSync);
            if (_view.DanceStudioModalRoot != null) _view.DanceStudioModalRoot.SetActive(drawer == ActiveDrawer.DanceStudio);
            if (_view.ImportCalibrationModalRoot != null) _view.ImportCalibrationModalRoot.SetActive(drawer == ActiveDrawer.ImportCalibration);

            bool isStudioMode = _windowController == null || _windowController.CurrentMode == DesktopWindowMode.Studio;
            UpdateCameraModalFraming(drawer, isStudioMode);
            UpdateStudioPillDockHighlights();
            _pointerIdleSeconds = 0f;

            if (drawer == ActiveDrawer.Chat)
            {
                RebuildChatHistory();
                _view.ChatDrawerRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.Tasks)
            {
                RebuildTasksAndReminders();
                _view.TasksPopoverRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.Settings)
            {
                SyncSettingsControlsFromDto();
                RebuildMemoriesList();
                _view.SettingsDrawerRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.Clipboard)
            {
                _view.ClipboardMenuRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.SetupWizard)
            {
                SyncSetupWizardControls();
                _view.SetupWizardRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else
            {
                OnStudioDrawerActivated(drawer);
            }
        }

        private void SelectSettingsTab(int tabIndex)
        {
            if (_view == null) return;
            _activeSettingsTab = Math.Clamp(tabIndex, 0, 2);

            _view.TabAvatarBody.SetActive(_activeSettingsTab == 0);
            _view.TabAiBody.SetActive(_activeSettingsTab == 1);
            _view.TabDesktopBody.SetActive(_activeSettingsTab == 2);

            _view.TabAvatarBg.color = _activeSettingsTab == 0 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            _view.TabAiBg.color = _activeSettingsTab == 1 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            _view.TabDesktopBg.color = _activeSettingsTab == 2 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
        }

        private void OnToggleWindowModeClicked()
        {
            _windowController?.ToggleMode();
        }

        private void OnToggleTtsQuickClicked()
        {
            _companionSettings.ttsEnabled = !_companionSettings.ttsEnabled;
            SaveCompanionSettings();
            if (!_companionSettings.ttsEnabled)
            {
                _voiceManager?.Stop();
            }
            SyncSettingsControlsFromDto();
            UpdateTtsButtonLabel();
        }

        private async Task RunClipboardClickAsync(ClipboardActionMode mode, string customQuestion = null)
        {
            if (_isShutdown || _view == null) return;
            try
            {
                await TriggerClipboardActionAsync(mode, customQuestion);
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown)
                {
                    Debug.LogWarning($"[DesktopCompanionUi] Clipboard assist error: {ex.Message}");
                }
            }
        }

        private async Task OnSendChatClickedAsync()
        {
            if (_isShutdown || _view == null || _view.ChatInputField == null) return;
            string text = _view.ChatInputField.text;
            if (string.IsNullOrWhiteSpace(text)) return;

            _view.ChatInputField.text = string.Empty;
            _autonomyController?.SetUserTyping(false);

            try
            {
                await SendChatMessageAsync(text);
            }
            catch (OperationCanceledException)
            {
                _isStreamingChat = false;
                _bridge?.SetThinking(false);
            }
            catch (Exception ex)
            {
                _isStreamingChat = false;
                _bridge?.SetThinking(false);
                if (!_isShutdown)
                {
                    Debug.LogWarning($"[DesktopCompanionUi] SendChat failed: {ex.Message}");
                }
            }
        }

        private void OnAddTodoClicked()
        {
            if (_view == null || _reminderController == null) return;
            string title = _view.TodoInputField.text;
            if (string.IsNullOrWhiteSpace(title)) return;

            _reminderController.AddTodo(title);
            _view.TodoInputField.text = string.Empty;
        }

        private void OnQuickReminderClicked(int delayMinutes)
        {
            if (_view == null || _reminderController == null) return;
            string title = string.IsNullOrWhiteSpace(_view.ReminderInputField.text)
                ? $"Check-in ({delayMinutes}m)"
                : _view.ReminderInputField.text.Trim();

            _reminderController.AddOneOffReminder(title, delayMinutes);
            _view.ReminderInputField.text = string.Empty;
            SetSettingsFeedback($"Scheduled reminder in {delayMinutes}m.", isError: false);
        }

        private void OnHydrationToggleChanged(bool enabled)
        {
            if (_suppressUiEvents || _isRebuildingTasks || _reminderController == null) return;

            bool currentEnabled = false;
            bool found = false;
            IReadOnlyList<CompanionReminderDto> reminders = _reminderController.Reminders;
            for (int i = 0; i < reminders.Count; i++)
            {
                if (string.Equals(reminders[i].id, HydrationReminderId, StringComparison.Ordinal))
                {
                    found = true;
                    currentEnabled = reminders[i].enabled;
                    break;
                }
            }

            if (found && currentEnabled == enabled) return;
            if (!found && !enabled) return;

            _reminderController.SetRecurringWellnessReminder(
                HydrationReminderId,
                "Drink water & stretch shoulders",
                45,
                enabled);
        }

        private void OnSnoozeActiveReminder()
        {
            if (string.IsNullOrEmpty(_activeTriggeredReminderId)) return;
            _reminderController?.SnoozeReminder(_activeTriggeredReminderId, 5);
            _activeTriggeredReminderId = string.Empty;
            if (_view?.ActiveReminderBanner != null) _view.ActiveReminderBanner.SetActive(false);
        }

        private void OnDismissActiveReminder()
        {
            if (string.IsNullOrEmpty(_activeTriggeredReminderId)) return;
            _reminderController?.DismissReminder(_activeTriggeredReminderId);
            _activeTriggeredReminderId = string.Empty;
            if (_view?.ActiveReminderBanner != null) _view.ActiveReminderBanner.SetActive(false);
        }

        private async Task OnLoadCustomVrmClickedAsync()
        {
            if (_isShutdown || _view == null || _windowAdapter == null || _avatarLoader == null) return;

            string path = _windowAdapter.OpenFileDialog(
                "Select Custom VRM Avatar",
                "VRM Avatars (*.vrm)|*.vrm|All Files (*.*)|*.*",
                "vrm");

            if (string.IsNullOrWhiteSpace(path)) return;

            SetSettingsFeedback("Loading custom VRM avatar...", isError: false);
            try
            {
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                AvatarLoadResult result = await _avatarLoader.LoadCustomVrmAsync(path, ct);
                if (_isShutdown || _view == null) return;
                if (result.Success)
                {
                    _companionSettings.activeModelSource = result.ActivePath;
                    SaveCompanionSettings();
                    SetSettingsFeedback("Custom VRM loaded successfully.", isError: false);
                    ShowSpeechBubble("My new appearance is ready! How do I look?", "happy", "Wave", autoHide: true);
                }
                else
                {
                    SetSettingsFeedback($"VRM rejected: {result.ErrorMessage}", isError: true);
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown && _view != null)
                {
                    SetSettingsFeedback($"VRM load failed: {ex.Message}", isError: true);
                }
            }
        }

        private void OnResetDefaultVrmClicked()
        {
            _avatarLoader?.ResetToDefaultAvatar();
            _companionSettings.activeModelSource = "shiba_miyuki.vrm";
            SaveCompanionSettings();
            SetSettingsFeedback("Restored default Shiba Miyuki avatar.", isError: false);
        }

        private void OnCycleAvatarRenderStyleClicked()
        {
            if (_companionSettings == null) return;
            AvatarRenderStyleMode current = AvatarStyleProfileHelper.ParseMode(_companionSettings.avatarRenderStyle);
            AvatarRenderStyleMode next = current switch
            {
                AvatarRenderStyleMode.Auto => AvatarRenderStyleMode.AnimeToon,
                AvatarRenderStyleMode.AnimeToon => AvatarRenderStyleMode.SemiRealisticPbr,
                _ => AvatarRenderStyleMode.Auto
            };
            string nextStr = AvatarStyleProfileHelper.ToConfigString(next);
            _companionSettings.avatarRenderStyle = nextStr;
            _bridge?.SetAvatarRenderStyle(nextStr);
            SaveCompanionSettings();
            UpdateRenderStyleButtonLabel();
            SetSettingsFeedback($"Render Style: {AvatarStyleProfileHelper.ToDisplayLabel(next)}", isError: false);
        }

        private void UpdateRenderStyleButtonLabel()
        {
            AvatarRenderStyleMode mode = AvatarStyleProfileHelper.ParseMode(_companionSettings?.avatarRenderStyle);
            string label = AvatarStyleProfileHelper.ToDisplayLabel(mode);
            if (_view?.RenderStyleCycleLabel != null)
            {
                _view.RenderStyleCycleLabel.text = label;
            }
            if (_view?.ImportCalibRenderStyleLabel != null)
            {
                _view.ImportCalibRenderStyleLabel.text = label;
            }
        }

        private void OnBodyProportionSliderChanged()
        {
            if (_view == null) return;
            float bust = _view.BustSlider.value;
            float waist = _view.WaistSlider.value;
            float hip = _view.HipSlider.value;
            float thigh = _view.ThighSlider.value;

            _view.BustValueText.text = bust.ToString("0.00");
            _view.WaistValueText.text = waist.ToString("0.00");
            _view.HipValueText.text = hip.ToString("0.00");
            _view.ThighValueText.text = thigh.ToString("0.00");

            _bridge?.SetBodyProportions(bust, waist, hip, thigh);

            if (_suppressUiEvents) return;
            _companionSettings.bodyProportions ??= new BodyProportionsDto();
            _companionSettings.bodyProportions.bustSize = bust;
            _companionSettings.bodyProportions.waistSlim = waist;
            _companionSettings.bodyProportions.hipWidth = hip;
            _companionSettings.bodyProportions.thighFull = thigh;
            SaveCompanionSettings();
        }

        private async Task OnConnectLmStudioClickedAsync()
        {
            if (_isShutdown || _view == null) return;
            try
            {
                await ConnectAndLoadLmStudioAsync();
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown)
                {
                    Debug.LogWarning($"[DesktopCompanionUi] Connect LM Studio error: {ex.Message}");
                }
            }
        }

        private void OnTestVoiceClicked()
        {
            if (_view == null) return;
            _voiceManager?.TestVoice(_view.SpeechRateSlider.value, _view.SpeechVolumeSlider.value);
        }

        private void OnLmStudioUrlEdited(string candidateUrl)
        {
            if (_view == null) return;
            if (LoopbackUrlValidator.TryValidate(candidateUrl, out _, out string err))
            {
                _view.LmStudioUrlStatusText.text = "Valid loopback URL";
                _view.LmStudioUrlStatusText.color = DesktopUiTheme.AccentEmerald;
            }
            else
            {
                _view.LmStudioUrlStatusText.text = err;
                _view.LmStudioUrlStatusText.color = DesktopUiTheme.AccentDanger;
            }
        }

        private async Task OnRefreshModelsClickedAsync()
        {
            if (_isShutdown || _llmProvider == null || _view == null) return;
            string url = _view.LmStudioUrlInput.text;
            if (!LoopbackUrlValidator.TryValidate(url, out _, out string err))
            {
                SetSettingsFeedback($"Blocked URL: {err}", isError: true);
                return;
            }

            SaveAiTabSettings();
            SetSettingsFeedback("Discovering local LM Studio models...", isError: false);
            try
            {
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                IReadOnlyList<string> models = await _llmProvider.DiscoverModelsAsync(url, ct);
                if (_isShutdown || _view == null) return;

                _discoveredModels.Clear();
                if (models != null)
                {
                    _discoveredModels.AddRange(models);
                }

                if (_lmStudioManager != null && _lmStudioManager.IsCliAvailable)
                {
                    IReadOnlyList<string> downloaded = await _lmStudioManager.ListDownloadedModelsAsync(ct);
                    if (_isShutdown || _view == null) return;

                    _downloadedCliModels.Clear();
                    if (downloaded != null)
                    {
                        _downloadedCliModels.AddRange(downloaded);
                    }
                }

                RebuildModelsList();
                int totalFound = _discoveredModels.Count > 0 ? _discoveredModels.Count : _downloadedCliModels.Count;
                SetSettingsFeedback(
                    totalFound > 0
                        ? $"Found {totalFound} local model(s)."
                        : "LM Studio unreachable or 0 models loaded.",
                    isError: totalFound == 0);
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown && _view != null)
                {
                    SetSettingsFeedback($"Model discovery failed: {ex.Message}", isError: true);
                }
            }
        }

        private void SaveAiTabSettings()
        {
            if (_suppressUiEvents || _view == null) return;

            string candidateUrl = _view.LmStudioUrlInput.text;
            if (LoopbackUrlValidator.TryValidate(candidateUrl, out _, out _))
            {
                _desktopSettings.lmStudioUrl = candidateUrl.Trim();
                (_lmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(_desktopSettings.lmStudioUrl);
            }

            string candidatePreferred = _view.PreferredModelInput != null ? _view.PreferredModelInput.text.Trim() : string.Empty;
            if (candidatePreferred.Length > 0)
            {
                if (LmStudioProcessManager.IsSafeModelIdentifier(candidatePreferred))
                {
                    _desktopSettings.preferredLmStudioModel = candidatePreferred;
                }
                else
                {
                    SetSettingsFeedback("Rejected unsafe preferred model identifier.", isError: true);
                }
            }

            if (!string.IsNullOrWhiteSpace(_view.SystemPromptInput.text))
            {
                _companionSettings.systemPrompt = _view.SystemPromptInput.text.Trim();
            }
            _companionSettings.temperature = _view.TemperatureSlider.value;

            SaveCompanionSettings();
            SaveDesktopSettings();
            SetSettingsFeedback("Saved AI & Memory settings.", isError: false);
        }

        private void OnAddPinnedMemoryClicked()
        {
            if (_view == null || _storage == null) return;
            string text = _view.MemoryInputField.text;
            if (string.IsNullOrWhiteSpace(text)) return;

            var list = new List<string>(_storage.LoadPinnedMemories()) { text.Trim() };
            _storage.SavePinnedMemories(list);
            _view.MemoryInputField.text = string.Empty;
            RebuildMemoriesList();
            SetSettingsFeedback("Pinned memory added.", isError: false);
        }

        private void OnExportBackupClicked()
        {
            if (_windowAdapter == null || _storage == null) return;
            string path = _windowAdapter.SaveFileDialog(
                "Export Miyuki Companion Backup",
                "JSON Files (*.json)|*.json|All Files (*.*)|*.*",
                "json",
                "miyuki_desktop_backup.json");

            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                string json = CompanionBackupSerializer.ExportJson(_storage.ExportBackupBundle(), prettyPrint: true);
                File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                SetSettingsFeedback("Exported encrypted settings to JSON backup.", isError: false);
            }
            catch (Exception ex)
            {
                SetSettingsFeedback($"Export failed: {ex.Message}", isError: true);
            }
        }

        private void OnImportBackupClicked()
        {
            if (_windowAdapter == null || _storage == null) return;
            string path = _windowAdapter.OpenFileDialog(
                "Import Miyuki Companion Backup",
                "JSON Files (*.json)|*.json|All Files (*.*)|*.*",
                "json");

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

            try
            {
                var info = new FileInfo(path);
                if (info.Length > CompanionBackupSerializer.MaxBackupUtf8Bytes)
                {
                    SetSettingsFeedback("Backup exceeds 5 MB safety limit.", isError: true);
                    return;
                }

                string json = File.ReadAllText(path, Encoding.UTF8);
                if (!CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto bundle, out string error))
                {
                    SetSettingsFeedback($"Import rejected: {error}", isError: true);
                    return;
                }

                _storage.ApplyBackupBundle(bundle);
                RefreshAllFromStorage();
                ApplyAllSettingsToServices();
                SetSettingsFeedback("Imported JSON backup successfully.", isError: false);
            }
            catch (Exception ex)
            {
                SetSettingsFeedback($"Import failed: {ex.Message}", isError: true);
            }
        }

        private void OnClearChatClicked()
        {
            _storage?.SaveChatHistory(Array.Empty<ChatMessageDto>());
            RebuildChatHistory();
            SetSettingsFeedback("Cleared local chat history.", isError: false);
        }

        private void OnNeuralTtsUrlEdited(string candidateUrl)
        {
            ValidateUrlFieldStatus(_view?.NeuralTtsUrlStatusText, candidateUrl);
        }

        private void SaveNeuralTtsUrl()
        {
            if (_suppressUiEvents || _view == null) return;
            string url = _view.NeuralTtsUrlInput.text;
            if (LoopbackUrlValidator.TryValidate(url, out _, out _))
            {
                _desktopSettings.neuralTtsUrl = url.Trim();
                SaveDesktopSettings();
                ApplyAllSettingsToServices();
            }
        }

        private void OnVoiceVoxUrlEdited(string candidateUrl)
        {
            ValidateUrlFieldStatus(_view?.VoiceVoxUrlStatusText, candidateUrl);
        }

        private void SaveVoiceVoxUrl()
        {
            if (_suppressUiEvents || _view == null) return;
            string url = _view.VoiceVoxUrlInput.text;
            if (LoopbackUrlValidator.TryValidate(url, out _, out _))
            {
                _desktopSettings.voiceVoxUrl = url.Trim();
                SaveDesktopSettings();
                ApplyAllSettingsToServices();
            }
        }

        private static void ValidateUrlFieldStatus(TextMeshProUGUI statusText, string candidateUrl)
        {
            if (statusText == null) return;
            if (LoopbackUrlValidator.TryValidate(candidateUrl, out _, out string err))
            {
                statusText.text = "Valid loopback URL";
                statusText.color = DesktopUiTheme.AccentEmerald;
            }
            else
            {
                statusText.text = err;
                statusText.color = DesktopUiTheme.AccentDanger;
            }
        }

        private void AdjustPomodoroMinutes(int workDelta = 0, int shortDelta = 0, int longDelta = 0)
        {
            _desktopSettings.pomodoroWorkMinutes = Math.Clamp(_desktopSettings.pomodoroWorkMinutes + workDelta, 1, 120);
            _desktopSettings.pomodoroShortBreakMinutes = Math.Clamp(_desktopSettings.pomodoroShortBreakMinutes + shortDelta, 1, 120);
            _desktopSettings.pomodoroLongBreakMinutes = Math.Clamp(_desktopSettings.pomodoroLongBreakMinutes + longDelta, 1, 120);
            SaveDesktopSettings();
            _pomodoroController?.Configure(
                _desktopSettings.pomodoroWorkMinutes,
                _desktopSettings.pomodoroShortBreakMinutes,
                _desktopSettings.pomodoroLongBreakMinutes,
                _desktopSettings.pomodoroCyclesBeforeLongBreak > 0
                    ? _desktopSettings.pomodoroCyclesBeforeLongBreak
                    : 4);
            SyncSettingsControlsFromDto();
            UpdatePomodoroLabels(force: true);
        }

        private void OnStartupToggleChanged(bool enabled)
        {
            if (_suppressUiEvents || _startupManager == null) return;

            string exePath = ResolveExecutablePath();
            bool ok = _startupManager.SetStartupEnabled(enabled, exePath);
            if (!ok)
            {
                _suppressUiEvents = true;
                try
                {
                    _view.StartupToggle.SetIsOnWithoutNotify(_startupManager.IsStartupEnabled());
                }
                finally
                {
                    _suppressUiEvents = false;
                }
                SetSettingsFeedback("Could not update Windows startup setting.", isError: true);
                return;
            }

            _desktopSettings.launchOnStartup = enabled;
            SaveDesktopSettings();
            SetSettingsFeedback(enabled ? "Launch on Windows Startup enabled." : "Launch on Windows Startup disabled.", isError: false);
        }

        // ---------------------------------------------------------------------
        // UI Rendering & Dynamic List Builders
        // ---------------------------------------------------------------------

        private void UpdateHoverDockFade(float dt)
        {
            if (_view.HoverDockGroup == null || _view.HoverDockRect == null) return;

            bool isHovered = false;
            if (_windowController == null || !_windowController.ClickThroughLocked)
            {
                if (TryGetUnityClientPointer(out Vector2 unityPos))
                {
                    Camera cam = _view.Canvas != null ? _view.Canvas.worldCamera : null;
                    isHovered = RectTransformUtility.RectangleContainsScreenPoint(_view.HoverDockRect, unityPos, cam);
                }
            }

            bool keepVisible = _hoverDockPinned ||
                               _activeDrawer != ActiveDrawer.None ||
                               (_windowController != null && _windowController.CurrentMode == DesktopWindowMode.Studio) ||
                               isHovered;

            float targetAlpha = keepVisible ? 1f : 0.14f;
            _view.HoverDockGroup.alpha = Mathf.MoveTowards(_view.HoverDockGroup.alpha, targetAlpha, dt * 6f);
        }

        private void UpdateSpeechBubbleTimer(float dt)
        {
            if (!_view.SpeechBubbleRoot.activeSelf || _speechAutoHideRemaining < 0f) return;

            if (_isStreamingChat) return;

            if (TryGetUnityClientPointer(out Vector2 unityPos))
            {
                Camera cam = _view.Canvas != null ? _view.Canvas.worldCamera : null;
                if (RectTransformUtility.RectangleContainsScreenPoint(_view.SpeechBubbleRect, unityPos, cam))
                {
                    return;
                }
            }

            if (_speechAutoHideRemaining > 0f)
            {
                _speechAutoHideRemaining -= dt;
                return;
            }

            _view.SpeechBubbleGroup.alpha = Mathf.MoveTowards(_view.SpeechBubbleGroup.alpha, 0f, dt * 3f);
            if (_view.SpeechBubbleGroup.alpha <= 0.01f)
            {
                _view.SpeechBubbleRoot.SetActive(false);
                _speechAutoHideRemaining = -1f;
            }
        }

        private void UpdatePomodoroLabels(bool force)
        {
            if (_view == null || _pomodoroController == null) return;

            PomodoroPhase phase = _pomodoroController.CurrentPhase;
            bool paused = _pomodoroController.IsPaused;
            int totalSeconds = phase == PomodoroPhase.Idle
                ? _pomodoroController.WorkMinutes * 60
                : Mathf.Max(0, Mathf.CeilToInt(_pomodoroController.RemainingSeconds));

            if (!force &&
                phase == _lastDisplayedPomoPhase &&
                paused == _lastDisplayedPomoPaused &&
                totalSeconds == _lastDisplayedPomoSeconds)
            {
                return;
            }

            _lastDisplayedPomoPhase = phase;
            _lastDisplayedPomoPaused = paused;
            _lastDisplayedPomoSeconds = totalSeconds;

            int mins = totalSeconds / 60;
            int secs = totalSeconds % 60;
            string clockStr = $"{mins:00}:{secs:00}";

            string prefix = phase switch
            {
                PomodoroPhase.FocusWork => paused ? "Pause" : "Work",
                PomodoroPhase.ShortBreak => "Break",
                PomodoroPhase.LongBreak => "Rest",
                _ => "Pomo"
            };

            if (_view.DockPomoLabel != null)
            {
                _view.DockPomoLabel.text = $"{prefix} {clockStr}";
            }
            if (_view.PomodoroStatusText != null)
            {
                string phaseTitle = phase switch
                {
                    PomodoroPhase.FocusWork => paused ? "Paused" : "Focus",
                    PomodoroPhase.ShortBreak => "Short Break",
                    PomodoroPhase.LongBreak => "Long Break",
                    _ => "Idle"
                };
                _view.PomodoroStatusText.text = $"Pomodoro {phaseTitle} • {clockStr}";
            }
            if (_view.PomodoroStartPauseLabel != null)
            {
                _view.PomodoroStartPauseLabel.text = phase == PomodoroPhase.Idle || paused ? "Start" : "Pause";
            }

            UpdateStudioPomodoroRing(phase, paused, totalSeconds, clockStr);
        }

        private void UpdateModeButtons(DesktopWindowMode mode)
        {
            if (_view?.DockStudioLabel != null)
            {
                _view.DockStudioLabel.text = mode == DesktopWindowMode.Studio ? "Overlay" : "Studio";
            }
        }

        private void UpdateTtsButtonLabel()
        {
            if (_view?.DockTtsLabel == null) return;
            bool enabled = _companionSettings != null && _companionSettings.ttsEnabled;
            _view.DockTtsLabel.text = enabled ? "TTS" : "Mute";
            _view.DockTtsLabel.color = enabled ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.TextMuted;
        }

        private void UpdateLlmStatusBadge(LlmConnectionState state, string label)
        {
            if (_view == null) return;

            string safeLabel = string.IsNullOrWhiteSpace(label) ? "Offline Persona" : label;
            Color badgeColor = state switch
            {
                LlmConnectionState.Connected => DesktopUiTheme.AccentEmerald,
                LlmConnectionState.Discovering => DesktopUiTheme.AccentCyan,
                LlmConnectionState.Error => DesktopUiTheme.AccentDanger,
                _ => DesktopUiTheme.AccentAmber
            };

            if (_view.ChatStatusBadgeText != null)
            {
                _view.ChatStatusBadgeText.text = safeLabel;
                _view.ChatStatusBadgeText.color = badgeColor;
            }

            if (_view.AiTabLlmStatusText != null)
            {
                _view.AiTabLlmStatusText.text = $"Status: {safeLabel}";
                _view.AiTabLlmStatusText.color = badgeColor;
            }

            if (_view.WizardLlmStatusText != null)
            {
                _view.WizardLlmStatusText.text = $"LLM: {safeLabel}";
                _view.WizardLlmStatusText.color = badgeColor;
            }

            if (_view.ChatConnectLlmButton != null)
            {
                _view.ChatConnectLlmButton.gameObject.SetActive(state != LlmConnectionState.Connected);
            }
        }

        private void SetLmStudioConnectBusyUi(bool busy)
        {
            if (_view == null) return;

            if (_view.ConnectLmStudioButton != null)
            {
                _view.ConnectLmStudioButton.interactable = !busy;
            }
            if (_view.ConnectLmStudioLabel != null)
            {
                _view.ConnectLmStudioLabel.text = busy ? "Starting LM Studio..." : "Connect / Load LM Studio";
            }
            if (_view.ChatConnectLlmButton != null)
            {
                _view.ChatConnectLlmButton.interactable = !busy;
            }
            if (_view.ChatConnectLlmLabel != null)
            {
                _view.ChatConnectLlmLabel.text = busy ? "Starting..." : "Connect LLM";
            }
        }

        private void UpdateLanguageControls()
        {
            if (_view == null || _desktopSettings == null) return;

            VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(_desktopSettings.voiceLanguage);
            bool isJa = lang == VoiceLanguage.Japanese;

            if (_view.DockLangLabel != null)
            {
                _view.DockLangLabel.text = isJa ? "JP" : "EN";
                _view.DockLangLabel.color = isJa ? DesktopUiTheme.AccentRose : DesktopUiTheme.AccentCyan;
            }

            if (_view.VoiceLanguageLabel != null)
            {
                _view.VoiceLanguageLabel.text = isJa
                    ? "Language: Japanese + EN Subs (VOICEVOX)"
                    : "Language: English (Kokoro)";
            }

            if (_view.VoicePresetLabel != null)
            {
                _view.VoicePresetLabel.text = $"Voice Preset: {GetActiveVoicePresetDisplayName(lang)}";
            }

            UpdateLivelinessButtons();
            UpdateBackdropPresetButtons();
            UpdateWorkPeriodAndWeatherButtons();
            UpdateRenderStyleButtonLabel();
        }

        private void UpdateWorkPeriodAndWeatherButtons()
        {
            if (_view?.WorkPeriodButtons != null)
            {
                string activePeriod = MiyukiEnvironmentDirector.ToWorkPeriodName(
                    MiyukiEnvironmentDirector.ParseWorkPeriod(_companionSettings?.workPeriod));
                foreach (var kvp in _view.WorkPeriodButtons)
                {
                    bool selected = string.Equals(kvp.Key, activePeriod, StringComparison.OrdinalIgnoreCase);
                    Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                    if (img != null) img.color = selected ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                }
            }

            if (_view?.WeatherPresetButtons != null)
            {
                string activeWeather = MiyukiEnvironmentDirector.ToWeatherPresetName(
                    MiyukiEnvironmentDirector.ParseWeatherPreset(_companionSettings?.weatherPreset));
                foreach (var kvp in _view.WeatherPresetButtons)
                {
                    bool selected = string.Equals(kvp.Key, activeWeather, StringComparison.OrdinalIgnoreCase);
                    Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                    if (img != null) img.color = selected ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                }
            }
        }

        private void UpdateBackdropPresetButtons()
        {
            if (_view?.BackdropPresetButtons == null) return;
            string active = MiyukiBackdropController.NormalizePresetName(_companionSettings?.backdropPreset);
            foreach (var kvp in _view.BackdropPresetButtons)
            {
                bool selected = string.Equals(kvp.Key, active, StringComparison.OrdinalIgnoreCase);
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null)
                {
                    img.color = selected ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                }
            }
        }

        private void UpdateLivelinessButtons()
        {
            if (_view?.LivelinessPresetButtons == null) return;
            string active = InteractionLivelinessProfile.Normalize(_companionSettings?.interactionLiveliness);
            foreach (var kvp in _view.LivelinessPresetButtons)
            {
                bool selected = string.Equals(kvp.Key, active, StringComparison.OrdinalIgnoreCase);
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null)
                {
                    img.color = selected ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                }
            }
        }

        private void UpdateVoiceEngineStatusReadout()
        {
            if (_view?.VoiceEngineStatusText == null) return;

            VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(_desktopSettings?.voiceLanguage);
            string engineName = lang == VoiceLanguage.Japanese ? "VOICEVOX" : "Kokoro";
            string presetName = GetActiveVoicePresetDisplayName(lang);
            string sapiShort = FormatShortSapiName(_voiceManager?.ActiveVoiceName);

            string text;
            Color color;

            switch (_lastVoiceEngineStatus)
            {
                case VoiceEngineStatus.Ready:
                    text = $"{engineName} Ready ({presetName})";
                    color = DesktopUiTheme.AccentEmerald;
                    break;
                case VoiceEngineStatus.Starting:
                    text = $"{engineName} Starting...";
                    color = DesktopUiTheme.AccentCyan;
                    break;
                case VoiceEngineStatus.FallbackSapi:
                    text = $"SAPI Fallback ({sapiShort})";
                    color = DesktopUiTheme.AccentAmber;
                    break;
                case VoiceEngineStatus.Unavailable:
                    text = string.IsNullOrWhiteSpace(_lastVoiceEngineDetail)
                        ? $"{engineName} Unavailable (SAPI Fallback)"
                        : _lastVoiceEngineDetail;
                    color = DesktopUiTheme.AccentDanger;
                    break;
                default:
                    text = _desktopSettings != null && !_desktopSettings.autoManageVoiceEngines
                        ? $"Voice Auto-Start Off (SAPI: {sapiShort})"
                        : $"{engineName} Stopped (SAPI: {sapiShort})";
                    color = DesktopUiTheme.AccentAmber;
                    break;
            }

            _view.VoiceEngineStatusText.text = text;
            _view.VoiceEngineStatusText.color = color;

            if (_view.WizardVoiceStatusText != null)
            {
                _view.WizardVoiceStatusText.text = $"Voice ({(lang == VoiceLanguage.Japanese ? "JP" : "EN")}): {text}";
                _view.WizardVoiceStatusText.color = color;
            }
        }

        private void UpdateWhisperStatusReadout()
        {
            if (_view?.WizardWhisperStatusText == null) return;

            string text;
            Color color;
            switch (_lastWhisperStatus)
            {
                case WhisperSttStatus.Ready:
                    text = "Whisper STT: Ready (Loopback)";
                    color = DesktopUiTheme.AccentEmerald;
                    break;
                case WhisperSttStatus.Probing:
                    text = "Whisper STT: Checking...";
                    color = DesktopUiTheme.AccentCyan;
                    break;
                case WhisperSttStatus.Unavailable:
                    text = string.IsNullOrWhiteSpace(_lastWhisperDetail)
                        ? "Whisper STT: Unavailable"
                        : $"Whisper STT: {_lastWhisperDetail}";
                    color = DesktopUiTheme.AccentDanger;
                    break;
                default:
                    text = "Whisper STT: Idle";
                    color = DesktopUiTheme.AccentAmber;
                    break;
            }

            _view.WizardWhisperStatusText.text = text;
            _view.WizardWhisperStatusText.color = color;
        }

        private string GetActiveVoicePresetDisplayName(VoiceLanguage lang)
        {
            string rawId = lang == VoiceLanguage.Japanese
                ? _desktopSettings?.japaneseVoicePreset
                : _desktopSettings?.englishVoicePreset;
            string normalizedId = VoiceProsodyMapper.NormalizePresetId(lang, rawId);
            IReadOnlyList<VoicePresetOption> options = lang == VoiceLanguage.Japanese
                ? VoiceProsodyMapper.GetPresetsForLanguage(lang)
                : VoiceProsodyMapper.GetAllEnglishPresets();

            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Id, normalizedId, StringComparison.OrdinalIgnoreCase))
                {
                    return options[i].DisplayName;
                }
            }

            return normalizedId;
        }

        private static string FormatShortSapiName(string voiceName)
        {
            if (string.IsNullOrWhiteSpace(voiceName))
            {
                return "Zira";
            }

            if (voiceName.IndexOf("Zira", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Zira";
            }

            return voiceName.Trim();
        }

        private bool IsJapaneseLanguageActive()
        {
            return _desktopSettings != null &&
                   VoiceProsodyMapper.ParseLanguage(_desktopSettings.voiceLanguage) == VoiceLanguage.Japanese;
        }

        private void SyncSettingsControlsFromDto()
        {
            if (_view == null || _companionSettings == null || _desktopSettings == null) return;

            _suppressUiEvents = true;
            try
            {
                bool isCustom = _avatarLoader != null && _avatarLoader.IsCustomAvatarActive;
                _view.ActiveAvatarLabel.text = isCustom
                    ? $"Active: {Path.GetFileNameWithoutExtension(_avatarLoader.ActiveModelPath)} (Custom VRM)"
                    : "Active: Shiba Miyuki (Default)";

                BodyProportionsDto body = _companionSettings.bodyProportions ?? new BodyProportionsDto();
                _view.BustSlider.value = body.bustSize;
                _view.BustValueText.text = body.bustSize.ToString("0.00");
                _view.WaistSlider.value = body.waistSlim;
                _view.WaistValueText.text = body.waistSlim.ToString("0.00");
                _view.HipSlider.value = body.hipWidth;
                _view.HipValueText.text = body.hipWidth.ToString("0.00");
                _view.ThighSlider.value = body.thighFull;
                _view.ThighValueText.text = body.thighFull.ToString("0.00");

                if (_view.AutoStartLmStudioToggle != null)
                {
                    _view.AutoStartLmStudioToggle.isOn = _desktopSettings.autoStartLmStudio;
                }
                if (_view.PreferredModelInput != null)
                {
                    _view.PreferredModelInput.text = string.IsNullOrWhiteSpace(_desktopSettings.preferredLmStudioModel)
                        ? DesktopSettingsDto.DefaultPreferredLmStudioModel
                        : _desktopSettings.preferredLmStudioModel;
                }

                _view.LmStudioUrlInput.text = _desktopSettings.lmStudioUrl ?? DesktopSettingsDto.DefaultLmStudioUrl;
                OnLmStudioUrlEdited(_view.LmStudioUrlInput.text);
                _view.SelectedModelLabel.text = string.IsNullOrWhiteSpace(_desktopSettings.selectedModel)
                    ? "Model: Auto (First Loaded)"
                    : $"Model: {_desktopSettings.selectedModel}";
                _view.SystemPromptInput.text = _companionSettings.systemPrompt ?? CompanionSettingsDto.DefaultSystemPrompt;
                _view.TemperatureSlider.value = _companionSettings.temperature;
                _view.TemperatureValueText.text = _companionSettings.temperature.ToString("0.00");

                _view.TtsEnabledToggle.isOn = _companionSettings.ttsEnabled;
                if (_view.EmotionProsodyToggle != null)
                {
                    _view.EmotionProsodyToggle.isOn = _desktopSettings.emotionProsodyEnabled;
                }
                if (_view.AutoManageVoiceEnginesToggle != null)
                {
                    _view.AutoManageVoiceEnginesToggle.isOn = _desktopSettings.autoManageVoiceEngines;
                }

                _view.SpeechRateSlider.value = _companionSettings.speechRate;
                _view.SpeechRateValueText.text = _companionSettings.speechRate.ToString("0.00");
                float vol = _voiceManager != null ? _voiceManager.Volume : 0.90f;
                _view.SpeechVolumeSlider.value = vol;
                _view.SpeechVolumeValueText.text = vol.ToString("0.00");

                _view.NeuralTtsEnabledToggle.isOn = _desktopSettings.neuralTtsEnabled;
                _view.NeuralTtsUrlInput.text = _desktopSettings.neuralTtsUrl ?? DesktopSettingsDto.DefaultNeuralTtsUrl;
                OnNeuralTtsUrlEdited(_view.NeuralTtsUrlInput.text);

                if (_view.VoiceVoxUrlInput != null)
                {
                    _view.VoiceVoxUrlInput.text = _desktopSettings.voiceVoxUrl ?? DesktopSettingsDto.DefaultVoiceVoxUrl;
                    OnVoiceVoxUrlEdited(_view.VoiceVoxUrlInput.text);
                }

                _view.IdleAutonomyToggle.isOn = _desktopSettings.idleAutonomyEnabled;
                _view.PomoWorkValueText.text = _desktopSettings.pomodoroWorkMinutes.ToString();
                _view.PomoShortValueText.text = _desktopSettings.pomodoroShortBreakMinutes.ToString();
                _view.PomoLongValueText.text = _desktopSettings.pomodoroLongBreakMinutes.ToString();
                _view.FullscreenDndToggle.isOn = _desktopSettings.fullscreenDndEnabled;
                _view.ClickThroughLockToggle.isOn = _desktopSettings.clickThroughLocked;
                _view.StartupToggle.isOn = _desktopSettings.launchOnStartup;

                UpdateLanguageControls();
                UpdateVoiceEngineStatusReadout();
                UpdateWhisperStatusReadout();
                SyncSetupWizardControls();
                SyncStudioControlsFromDto();
                SyncImportCalibrationControls();
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void RebuildChatHistory()
        {
            if (_view?.ChatHistoryContent == null || _storage == null || _theme == null) return;

            ClearChildren(_view.ChatHistoryContent);
            IReadOnlyList<ChatMessageDto> history = _storage.LoadChatHistory();
            int startIdx = Math.Max(0, history.Count - MaxRenderedChatMessages);

            for (int i = startIdx; i < history.Count; i++)
            {
                ChatMessageDto msg = history[i];
                if (msg == null) continue;

                bool isUser = string.Equals(msg.role, "USER", StringComparison.OrdinalIgnoreCase);
                string header = isUser
                    ? "YOU"
                    : (msg.tokensPerSec > 0.1f
                        ? $"MIYUKI  •  {msg.emotion} / {msg.gesture}  •  {msg.tokensPerSec:0.0} tok/s"
                        : $"MIYUKI  •  {msg.emotion} / {msg.gesture}");

                CreateChatBubbleCard(_view.ChatHistoryContent, header, msg.text, isUser);
            }

            if (_streamingRowGo != null)
            {
                _streamingRowGo.transform.SetParent(_view.ChatHistoryContent, worldPositionStays: false);
                _streamingRowGo.transform.SetAsLastSibling();
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_view.ChatHistoryContent);
            Canvas.ForceUpdateCanvases();
            if (_view.ChatScrollRect != null)
            {
                _view.ChatScrollRect.verticalNormalizedPosition = 0f;
            }
        }

        private void CreateChatBubbleCard(Transform parent, string header, string body, bool isUser)
        {
            Color cardBg = isUser ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.PanelCardBg;
            Color headerColor = isUser ? DesktopUiTheme.AccentCyan : DesktopUiTheme.AccentRose;

            Image card = DesktopUiTheme.CreatePanel("MsgCard", parent, _theme.RoundedPanelSprite, cardBg, raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 2f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            DesktopUiTheme.CreateText("Role", card.transform, _theme, header, 10f, headerColor, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            DesktopUiTheme.CreateText("Body", card.transform, _theme, body, 12f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
        }

        private void CreateStreamingAssistantRow()
        {
            RemoveStreamingAssistantRow();
            if (_view?.ChatHistoryContent == null || _theme == null) return;

            Image card = DesktopUiTheme.CreatePanel("StreamingMsgCard", _view.ChatHistoryContent, _theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 2f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            DesktopUiTheme.CreateText("Role", card.transform, _theme, "MIYUKI  •  streaming...", 10f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            _streamingRowText = DesktopUiTheme.CreateText("Body", card.transform, _theme, "...", 12f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            _streamingRowGo = card.gameObject;

            Canvas.ForceUpdateCanvases();
            if (_view.ChatScrollRect != null) _view.ChatScrollRect.verticalNormalizedPosition = 0f;
        }

        private void UpdateStreamingAssistantRow(string partialText)
        {
            if (_streamingRowText == null) return;
            _streamingRowText.text = partialText ?? string.Empty;
            if (_view?.ChatHistoryContent != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_view.ChatHistoryContent);
            Canvas.ForceUpdateCanvases();
            if (_view?.ChatScrollRect != null) _view.ChatScrollRect.verticalNormalizedPosition = 0f;
        }

        private void RemoveStreamingAssistantRow()
        {
            if (_streamingRowGo != null)
            {
                _streamingRowGo.transform.SetParent(null, worldPositionStays: false);
                DestroyObjectSafe(_streamingRowGo);
                _streamingRowGo = null;
                _streamingRowText = null;
            }
        }

        private void RebuildTasksAndReminders()
        {
            if (_view == null || _reminderController == null || _theme == null || _isRebuildingTasks) return;

            _isRebuildingTasks = true;
            try
            {
                ClearChildren(_view.TodosListContent);
                IReadOnlyList<TodoItemDto> todos = _reminderController.Todos;
                if (todos.Count == 0)
                {
                    DesktopUiTheme.CreateText("EmptyTodo", _view.TodosListContent, _theme, "No tasks yet.", 11f, DesktopUiTheme.TextMuted);
                }
                else
                {
                    for (int i = 0; i < todos.Count; i++)
                    {
                        TodoItemDto todo = todos[i];
                        RectTransform row = DesktopUiTheme.CreateRow($"Todo_{i}", _view.TodosListContent, 4f, 26f);
                        bool currentCompleted = todo.completed;
                        Toggle tgl = DesktopUiTheme.CreateToggle("Done", row, _theme, todo.title, 11f, currentCompleted);
                        var tglLabel = tgl.GetComponentInChildren<TextMeshProUGUI>();
                        if (tglLabel != null) tglLabel.color = currentCompleted ? DesktopUiTheme.TextMuted : DesktopUiTheme.TextPrimary;
                        string todoId = todo.id;
                        tgl.onValueChanged.AddListener(val =>
                        {
                            if (_suppressUiEvents || _isRebuildingTasks || val == currentCompleted) return;
                            _reminderController.ToggleTodo(todoId);
                        });
                        Button del = DesktopUiTheme.CreateButton("Del", row, _theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 10, 24f, 22f, true, out _);
                        del.onClick.AddListener(() => _reminderController.DeleteTodo(todoId));
                    }
                }

                ClearChildren(_view.RemindersListContent);
                bool hydrationActive = false;
                IReadOnlyList<CompanionReminderDto> reminders = _reminderController.Reminders;
                for (int i = 0; i < reminders.Count; i++)
                {
                    CompanionReminderDto rem = reminders[i];
                    if (string.Equals(rem.id, HydrationReminderId, StringComparison.Ordinal))
                    {
                        hydrationActive = rem.enabled;
                    }

                    RectTransform row = DesktopUiTheme.CreateRow($"Rem_{i}", _view.RemindersListContent, 4f, 26f);
                    string suffix = rem.repeatIntervalMinutes > 0 ? $" (every {rem.repeatIntervalMinutes}m)" : string.Empty;
                    bool currentEnabled = rem.enabled;
                    Toggle tgl = DesktopUiTheme.CreateToggle("Enable", row, _theme, rem.title + suffix, 11, currentEnabled);
                    string remId = rem.id;
                    tgl.onValueChanged.AddListener(val =>
                    {
                        if (_suppressUiEvents || _isRebuildingTasks || val == currentEnabled) return;
                        _reminderController.ToggleReminder(remId, val);
                    });
                    Button del = DesktopUiTheme.CreateButton("Del", row, _theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 10, 24f, 22f, true, out _);
                    del.onClick.AddListener(() => _reminderController.DeleteReminder(remId));
                }

                _suppressUiEvents = true;
                try
                {
                    _view.HydrationToggle.SetIsOnWithoutNotify(hydrationActive);
                }
                finally
                {
                    _suppressUiEvents = false;
                }

                RebuildScheduleTodoList();
            }
            finally
            {
                _isRebuildingTasks = false;
            }
        }

        private void RebuildMemoriesList()
        {
            if (_view?.MemoriesListContent == null || _storage == null || _theme == null) return;

            ClearChildren(_view.MemoriesListContent);
            IReadOnlyList<string> memories = _storage.LoadPinnedMemories();
            for (int i = 0; i < memories.Count; i++)
            {
                string mem = memories[i];
                int idx = i;
                RectTransform row = DesktopUiTheme.CreateRow($"Mem_{i}", _view.MemoriesListContent, 4f, 24f);
                TextMeshProUGUI txt = DesktopUiTheme.CreateText("Txt", row, _theme, "• " + mem, 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
                txt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                Button del = DesktopUiTheme.CreateButton("Del", row, _theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 10, 22f, 22f, true, out _);
                del.onClick.AddListener(() =>
                {
                    var list = new List<string>(_storage.LoadPinnedMemories());
                    if (idx >= 0 && idx < list.Count)
                    {
                        list.RemoveAt(idx);
                        _storage.SavePinnedMemories(list);
                        RebuildMemoriesList();
                    }
                });
            }
        }

        private void RebuildModelsList()
        {
            if (_view?.ModelsListContent == null || _theme == null) return;

            ClearChildren(_view.ModelsListContent);
            Button autoBtn = DesktopUiTheme.CreateButton("AutoModelBtn", _view.ModelsListContent, _theme, "Auto (First Loaded)", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 11, null, 24f, false, out _);
            autoBtn.onClick.AddListener(() => SelectLmModel(string.Empty));

            for (int i = 0; i < _discoveredModels.Count; i++)
            {
                string modelId = _discoveredModels[i];
                bool selected = string.Equals(modelId, _desktopSettings.selectedModel, StringComparison.Ordinal);
                Button btn = DesktopUiTheme.CreateButton(
                    $"Model_{i}",
                    _view.ModelsListContent,
                    _theme,
                    modelId,
                    selected ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    selected ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.TextPrimary,
                    11,
                    null,
                    24f,
                    false,
                    out _);
                btn.onClick.AddListener(() => SelectLmModel(modelId));
            }
        }

        private void SelectLmModel(string modelId)
        {
            _desktopSettings.selectedModel = modelId ?? string.Empty;
            SaveDesktopSettings();
            SyncSettingsControlsFromDto();
            RebuildModelsList();
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------

        private LlmChatRequest BuildLlmRequest(string userPrompt)
        {
            IReadOnlyList<ChatMessageDto> stored = _storage != null ? _storage.LoadChatHistory() : Array.Empty<ChatMessageDto>();
            var turns = new List<LlmChatTurn>(Math.Min(12, stored.Count));
            int start = Math.Max(0, stored.Count - 13);
            // Skip the just-appended user message (last item) because UserMessage carries it cleanly.
            int end = Math.Max(0, stored.Count - 1);
            for (int i = start; i < end; i++)
            {
                turns.Add(new LlmChatTurn(stored[i].role, stored[i].text));
            }

            return new LlmChatRequest
            {
                BaseUrl = _desktopSettings != null ? _desktopSettings.ResolveActiveLlmUrl() : DesktopSettingsDto.DefaultLmStudioUrl,
                BackendKind = _desktopSettings != null ? _desktopSettings.ResolveLlmBackendKind() : LlmBackendKind.LmStudio,
                Model = _desktopSettings != null ? _desktopSettings.ResolveActiveChatModel() : string.Empty,
                SystemPrompt = _companionSettings?.systemPrompt ?? CompanionSettingsDto.DefaultSystemPrompt,
                UserMessage = userPrompt,
                PinnedMemories = _storage?.LoadPinnedMemories(),
                MemoryBlocks = _storage?.LoadMemoryBlocks(),
                History = turns,
                Temperature = _companionSettings != null ? _companionSettings.temperature : 0.65f,
                MaxTokens = _companionSettings != null ? _companionSettings.maxOutputTokens : 256,
                LlmEnabled = true,
                PreferBilingualJapanese = IsJapaneseLanguageActive()
            };
        }

        private void OnWizardBackendSelected(LlmBackendKind backend)
        {
            if (_suppressUiEvents || _desktopSettings == null) return;
            _desktopSettings.llmBackend = LlmBackendHelper.ToConfigString(backend);
            SaveDesktopSettings();
            SyncSetupWizardControls();

            if (_llmProvider != null)
            {
                string url = _desktopSettings.ResolveActiveLlmUrl();
                string model = _desktopSettings.ResolveActiveChatModel();
                _ = _llmProvider.WarmupAsync(url, backend, model, _shutdownCts != null ? _shutdownCts.Token : CancellationToken.None);
            }
        }

        private void OnWizardModelModeToggled()
        {
            if (_suppressUiEvents || _desktopSettings == null) return;
            _desktopSettings.useDeepModelMode = !_desktopSettings.useDeepModelMode;
            SaveDesktopSettings();
            SyncSetupWizardControls();
        }

        private void SaveWizardLlmUrl()
        {
            if (_suppressUiEvents || _view?.WizardLlmUrlInput == null || _desktopSettings == null) return;
            string url = _view.WizardLlmUrlInput.text;
            if (!LoopbackUrlValidator.TryValidate(url, out _, out _)) return;

            string trimmed = url.Trim();
            switch (_desktopSettings.ResolveLlmBackendKind())
            {
                case LlmBackendKind.Ollama:
                    _desktopSettings.ollamaUrl = trimmed;
                    break;
                case LlmBackendKind.LlamaCpp:
                    _desktopSettings.llamaCppUrl = trimmed;
                    break;
                default:
                    _desktopSettings.lmStudioUrl = trimmed;
                    (_lmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(trimmed);
                    break;
            }
            SaveDesktopSettings();
        }

        private void SaveWizardWhisperUrl()
        {
            if (_suppressUiEvents || _view?.WizardWhisperUrlInput == null || _desktopSettings == null) return;
            string url = _view.WizardWhisperUrlInput.text;
            if (!LoopbackUrlValidator.TryValidate(url, out _, out _)) return;

            _desktopSettings.whisperUrl = url.Trim();
            SaveDesktopSettings();
            _pushToTalkController?.ApplySettings(_desktopSettings);
        }

        private async Task OnWizardDiscoverAndWarmupClickedAsync()
        {
            if (_isShutdown || _view == null || _llmProvider == null) return;

            string url = _view.WizardLlmUrlInput != null && !string.IsNullOrWhiteSpace(_view.WizardLlmUrlInput.text)
                ? _view.WizardLlmUrlInput.text.Trim()
                : _desktopSettings.ResolveActiveLlmUrl();

            if (!LoopbackUrlValidator.TryValidate(url, out _, out string err))
            {
                ValidateUrlFieldStatus(_view.WizardLlmUrlStatusText, url);
                if (_view.WizardLlmStatusText != null)
                {
                    _view.WizardLlmStatusText.text = $"LLM Blocked: {err}";
                    _view.WizardLlmStatusText.color = DesktopUiTheme.AccentDanger;
                }
                return;
            }

            SaveWizardLlmUrl();
            LlmBackendKind backend = _desktopSettings.ResolveLlmBackendKind();

            try
            {
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                IReadOnlyList<string> models = await _llmProvider.DiscoverModelsAsync(url, backend, ct);
                if (_isShutdown || _view == null) return;

                _discoveredModels.Clear();
                if (models != null)
                {
                    _discoveredModels.AddRange(models);
                }
                RebuildModelsList();

                string targetModel = _desktopSettings.ResolveActiveChatModel();
                if (string.IsNullOrWhiteSpace(targetModel) && _discoveredModels.Count > 0)
                {
                    targetModel = _discoveredModels[0];
                }

                await _llmProvider.WarmupAsync(url, backend, targetModel, ct);
                if (!_isShutdown && _view != null)
                {
                    SyncSetupWizardControls();
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown && _view?.WizardLlmStatusText != null)
                {
                    _view.WizardLlmStatusText.text = $"LLM Error: {ex.Message}";
                    _view.WizardLlmStatusText.color = DesktopUiTheme.AccentDanger;
                }
            }
        }

        private async Task OnWizardCheckWhisperClickedAsync()
        {
            if (_isShutdown || _view == null || _sttProvider == null) return;

            string url = _view.WizardWhisperUrlInput != null && !string.IsNullOrWhiteSpace(_view.WizardWhisperUrlInput.text)
                ? _view.WizardWhisperUrlInput.text.Trim()
                : _desktopSettings.whisperUrl;

            if (!LoopbackUrlValidator.TryValidate(url, out _, out string err))
            {
                ValidateUrlFieldStatus(_view.WizardWhisperUrlStatusText, url);
                if (_view.WizardWhisperStatusText != null)
                {
                    _view.WizardWhisperStatusText.text = $"Whisper Blocked: {err}";
                    _view.WizardWhisperStatusText.color = DesktopUiTheme.AccentDanger;
                }
                return;
            }

            SaveWizardWhisperUrl();
            try
            {
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                await _sttProvider.ProbeHealthAsync(url, ct);
                if (!_isShutdown && _view != null)
                {
                    UpdateWhisperStatusReadout();
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown && _view?.WizardWhisperStatusText != null)
                {
                    _view.WizardWhisperStatusText.text = $"Whisper Error: {ex.Message}";
                    _view.WizardWhisperStatusText.color = DesktopUiTheme.AccentDanger;
                }
            }
        }

        private void SyncSetupWizardControls()
        {
            if (_view == null || _desktopSettings == null) return;

            bool prevSuppress = _suppressUiEvents;
            _suppressUiEvents = true;
            try
            {
                LlmBackendKind activeBackend = _desktopSettings.ResolveLlmBackendKind();
                foreach (var kvp in _view.WizardBackendButtons)
                {
                    bool selected = kvp.Key == activeBackend;
                    Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                    if (img != null) img.color = selected ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
                }

                if (_view.WizardModelModeLabel != null)
                {
                    _view.WizardModelModeLabel.text = _desktopSettings.useDeepModelMode
                        ? "Model Mode: Deep Study"
                        : "Model Mode: Fast Chat";
                }

                string activeUrl = _desktopSettings.ResolveActiveLlmUrl();
                if (_view.WizardLlmUrlInput != null)
                {
                    _view.WizardLlmUrlInput.text = activeUrl;
                    ValidateUrlFieldStatus(_view.WizardLlmUrlStatusText, activeUrl);
                }

                if (_view.WizardWhisperUrlInput != null)
                {
                    string wUrl = string.IsNullOrWhiteSpace(_desktopSettings.whisperUrl)
                        ? DesktopSettingsDto.DefaultWhisperUrl
                        : _desktopSettings.whisperUrl;
                    _view.WizardWhisperUrlInput.text = wUrl;
                    ValidateUrlFieldStatus(_view.WizardWhisperUrlStatusText, wUrl);
                }

                if (_view.WizardPushToTalkToggle != null)
                {
                    _view.WizardPushToTalkToggle.isOn = _desktopSettings.pushToTalkEnabled;
                }
                if (_view.WizardQuietReactionsToggle != null)
                {
                    _view.WizardQuietReactionsToggle.isOn = _desktopSettings.quietCompanionReactionsEnabled;
                }

                UpdateLlmStatusBadge(
                    _llmProvider != null ? _llmProvider.LastConnectionState : LlmConnectionState.Unknown,
                    _llmProvider != null ? _llmProvider.ActiveBackendLabel : "Offline Persona");
                UpdateVoiceEngineStatusReadout();
                UpdateWhisperStatusReadout();
            }
            finally
            {
                _suppressUiEvents = prevSuppress;
            }
        }

        private bool TryGetUnityClientPointer(out Vector2 unityClientPos)
        {
            unityClientPos = default;
            if (_windowAdapter == null ||
                !_windowAdapter.TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) ||
                cw <= 0 || ch <= 0 || cx < 0 || cx >= cw || cy < 0 || cy >= ch)
            {
                return false;
            }

            unityClientPos = new Vector2(cx, ch - 1 - cy);
            return true;
        }

        private void SaveCompanionSettings()
        {
            _storage?.SaveCompanionSettings(_companionSettings);
        }

        private void SaveDesktopSettings()
        {
            _storage?.SaveDesktopSettings(_desktopSettings);
        }

        private void SaveCurrentWindowRectToDesktopSettings()
        {
            if (_windowAdapter == null || _windowController == null) return;
            WindowRect rect = _windowAdapter.GetWindowRect();
            if (rect.IsValid)
            {
                _desktopSettings.windowX = rect.X;
                _desktopSettings.windowY = rect.Y;
            }
            _desktopSettings.scale = _windowController.CurrentScale;
            _desktopSettings.windowMode = _windowController.CurrentMode.ToString();
            SaveDesktopSettings();
        }

        private void SetSettingsFeedback(string message, bool isError)
        {
            if (_view?.SettingsFeedbackText == null) return;
            _view.SettingsFeedbackText.text = message ?? string.Empty;
            _view.SettingsFeedbackText.color = isError ? DesktopUiTheme.AccentDanger : DesktopUiTheme.AccentEmerald;
        }

        private void CancelActiveChat()
        {
            _activeChatGeneration++;
            if (_activeChatCts != null)
            {
                _activeChatCts.Cancel();
                _activeChatCts.Dispose();
                _activeChatCts = null;
            }
            _voiceManager?.Stop();
            _bridge?.SetThinking(false);
            RemoveStreamingAssistantRow();
            _isStreamingChat = false;
        }

        private static string ResolveExecutablePath()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try
            {
                string moduleFile = Process.GetCurrentProcess()?.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(moduleFile)) return moduleFile;
            }
            catch (Exception)
            {
                // Fall back to command line args below.
            }

            string[] args = Environment.GetCommandLineArgs();
            return args != null && args.Length > 0 ? args[0] : string.Empty;
#else
            return "MiyukiCompanion.exe";
#endif
        }

        private static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject childGo = parent.GetChild(i).gameObject;
                childGo.SetActive(false);
                childGo.transform.SetParent(null, worldPositionStays: false);
                DestroyObjectSafe(childGo);
            }
        }

        private static void DestroyObjectSafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(obj);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }
    }
}

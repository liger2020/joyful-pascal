using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Speech Bubble, On-Click Clipboard Sub-Menu, and streaming LLM Chat Drawer.
    /// </summary>
    internal sealed class ChatDrawerController : IDrawerController
    {
        private const int MaxRenderedChatMessages = 40;

        private DesktopUiControllerContext _ctx;
        private bool _isStreamingChat;
        private bool _suppressNextSpeechEventBubble;
        private float _speechAutoHideRemaining = -1f;
        private GameObject _streamingRowGo;
        private TextMeshProUGUI _streamingRowText;
        private CancellationTokenSource _activeChatCts;
        private long _activeChatGeneration;
        private readonly ChatAssistantActionSection _assistantActions = new ChatAssistantActionSection();

        public ActiveDrawer DrawerKind => ActiveDrawer.Chat;
        public GameObject RootObject => _ctx?.View?.ChatDrawerRoot;
        public bool IsSpeechBubbleVisible => _ctx?.View?.SpeechBubbleRoot != null && _ctx.View.SpeechBubbleRoot.activeSelf;
        public bool IsStreamingChat => _isStreamingChat;

        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            _assistantActions.Bind(_ctx);
            DesktopUiView view = _ctx.View;
            if (view == null) return;

            view.SpeechCloseButton?.onClick.AddListener(HideSpeechBubble);

            // Clipboard Sub-Menu
            view.ClipCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            view.ClipSummarizeButton?.onClick.AddListener(() => RunSafeUiAsync(() => TriggerClipboardActionAsync(ClipboardActionMode.Summarize), "Clipboard assist").SafeFireAndForget(nameof(TriggerClipboardActionAsync)));
            view.ClipExplainButton?.onClick.AddListener(() => RunSafeUiAsync(() => TriggerClipboardActionAsync(ClipboardActionMode.ExplainCode), "Clipboard assist").SafeFireAndForget(nameof(TriggerClipboardActionAsync)));
            view.ClipProofreadButton?.onClick.AddListener(() => RunSafeUiAsync(() => TriggerClipboardActionAsync(ClipboardActionMode.Proofread), "Clipboard assist").SafeFireAndForget(nameof(TriggerClipboardActionAsync)));
            view.ClipTranslateButton?.onClick.AddListener(() => RunSafeUiAsync(() => TriggerClipboardActionAsync(ClipboardActionMode.Translate), "Clipboard assist").SafeFireAndForget(nameof(TriggerClipboardActionAsync)));
            view.ClipCustomAskButton?.onClick.AddListener(() => RunSafeUiAsync(() => TriggerClipboardActionAsync(ClipboardActionMode.CustomAsk, view.ClipCustomInput?.text), "Clipboard assist").SafeFireAndForget(nameof(TriggerClipboardActionAsync)));

            // Chat Drawer
            view.ChatCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            view.ChatMemoryMapButton?.onClick.AddListener(() => _ctx.ToggleDrawer(ActiveDrawer.MemoryMindMap));
            view.ChatConnectLlmButton?.onClick.AddListener(() => RunSafeUiAsync(() => _ctx.OnConnectAndLoadLmStudioAsync != null ? _ctx.OnConnectAndLoadLmStudioAsync(null) : Task.CompletedTask, "Connect LM Studio").SafeFireAndForget("ConnectLmStudio"));
            view.ChatSendButton?.onClick.AddListener(() => OnSendChatClickedAsync().SafeFireAndForget(nameof(OnSendChatClickedAsync)));
            view.ChatInputField?.onSubmit.AddListener(_ => OnSendChatClickedAsync().SafeFireAndForget(nameof(OnSendChatClickedAsync)));

            if (view.ChatInputField != null)
            {
                var chatRelay = view.ChatInputField.gameObject.AddComponent<TypingFocusRelay>();
                chatRelay.OnTypingFocusChanged = typing =>
                {
                    _ctx.AutonomyController?.SetUserTyping(typing);
                    _ctx.Bridge?.SetListening(typing, typing ? 0.45f : 0f);
                };
                view.ChatInputField.onValueChanged.AddListener(_ =>
                {
                    if (view.ChatInputField.isFocused)
                    {
                        _ctx.AutonomyController?.SetUserTyping(true);
                        _ctx.Bridge?.SetListening(true, 0.50f);
                    }
                });
            }

            DesktopUiControllerContext.BindButtonDictionary(
                view.ChatGestureChips,
                gesture => _ctx.Bridge?.SetGesture(gesture, 2.5f));
        }

        public void OnActivated()
        {
            RebuildChatHistory();
            _ctx?.View?.ChatDrawerRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void OnClipboardActivated() => _ctx?.View?.ClipboardMenuRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        public void SyncFromState() => RebuildChatHistory();
        public void Tick(float dt) => UpdateSpeechBubbleTimer(dt);
        public void Dispose() { CancelActiveChat(); _assistantActions.ClearCard(); _assistantActions.ClearSessionTaint(); }

        public int GetChatMessageCount() => _ctx?.Storage != null ? _ctx.Storage.LoadChatHistory().Count : 0;

        public void InterruptActiveSpeechAndChat()
        {
            CancelActiveChat();
            DesktopUiView view = _ctx?.View;
            if (view?.SpeechBubbleRoot != null &&
                view.SpeechBubbleRoot.activeSelf &&
                view.SpeechBodyText != null &&
                string.Equals(view.SpeechBodyText.text, "...", StringComparison.Ordinal))
            {
                HideSpeechBubble();
            }
        }

        public void ShowSpeechBubble(string text, string emotion = "neutral", string gesture = "Idle", bool autoHide = true)
        {
            DesktopUiView view = _ctx?.View;
            if (view == null || view.SpeechBubbleRoot == null) return;
            string clean = string.IsNullOrWhiteSpace(text) ? string.Empty : text.Trim();
            if (clean.Length == 0)
            {
                HideSpeechBubble();
                return;
            }

            view.SpeechBadgeText.text = $"MIYUKI  •  {emotion} / {gesture}";
            view.SpeechBodyText.text = clean;
            view.SpeechBubbleRoot.SetActive(true);
            view.SpeechBubbleGroup.alpha = 1f;

            int hideSec = _ctx.DesktopSettings != null ? _ctx.DesktopSettings.autoHideSpeechSeconds : 12;
            _speechAutoHideRemaining = (autoHide && hideSec > 0) ? hideSec : -1f;
        }

        public void HideSpeechBubble()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null || view.SpeechBubbleRoot == null) return;
            _speechAutoHideRemaining = -1f;
            view.SpeechBubbleRoot.SetActive(false);
        }

        public void HandleChatMessageAdded(ChatMessageAddedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            RebuildChatHistory();
        }

        public void HandleSpeechRequested(CompanionSpeechRequestedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null || _suppressNextSpeechEventBubble) return;
            if (_ctx.StoryController != null && _ctx.StoryController.IsStoryActive) return;
            if (evt.IsAmbient && _ctx.WindowController != null && _ctx.WindowController.IsSuppressedByFullscreenDnd) return;
            ShowSpeechBubble(evt.Text, evt.Emotion, evt.Gesture, autoHide: true);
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
            if (_ctx == null || !_ctx.IsInitialized || _ctx.IsShutdown || string.IsNullOrWhiteSpace(rawMessage))
            {
                return null;
            }

            string trimmedPrompt = rawMessage.Trim();
            string shownUser = string.IsNullOrWhiteSpace(displayUserSummary) ? trimmedPrompt : displayUserSummary.Trim();

            CancelActiveChat();
            long chatGeneration = ++_activeChatGeneration;
            _activeChatCts = CancellationTokenSource.CreateLinkedTokenSource(_ctx.ShutdownToken);
            CancellationToken ct = _activeChatCts.Token;

            if (_ctx.GroupChatService != null && _ctx.GroupChatService.IsGroupRoomActive)
            {
                _isStreamingChat = true;
                try
                {
                    LlmChatResponse groupResp = await _ctx.GroupChatService.SendGroupTurnAsync(trimmedPrompt, shownUser, ct);
                    if (_ctx.IsShutdown || ct.IsCancellationRequested || _activeChatGeneration != chatGeneration) return null;
                    _isStreamingChat = false;
                    if (groupResp != null && (_ctx.StoryController == null || !_ctx.StoryController.IsStoryActive))
                        ShowSpeechBubble(groupResp.CleanText, groupResp.Emotion, groupResp.Gesture, autoHide: true);
                    return groupResp;
                }
                catch (OperationCanceledException) { if (_activeChatGeneration == chatGeneration) _isStreamingChat = false; return null; }
                catch (Exception ex) { if (_activeChatGeneration == chatGeneration) _isStreamingChat = false; if (!_ctx.IsShutdown) Debug.LogWarning($"[DesktopCompanionUi] Group chat error: {ex.Message}"); return null; }
            }

            long nowMs = _ctx.CompanionContext?.Clock != null
                ? _ctx.CompanionContext.Clock.UtcNowMs
                : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            _ctx.Storage?.AppendChatMessage(new ChatMessageDto
            {
                id = Guid.NewGuid().ToString("N"),
                role = "USER",
                text = shownUser,
                emotion = "neutral",
                gesture = "Idle",
                timestampMs = nowMs,
                tokensPerSec = 0f
            });

            CreateStreamingAssistantRow();
            _isStreamingChat = true;
            _ctx.Bridge?.SetThinking(true);
            if (!IsAsmrHeadRestActive()) _ctx.Bridge?.SetGesture("Think", 2.0f);
            ShowSpeechBubble("...", "relaxed", "Think", autoHide: false);

            var sentenceExtractor = new StreamingSentenceExtractor();
            bool startedStreamTts = false, clearedThinking = false, lanternChanged = false;
            string streamedEmotion = "neutral", streamedGesture = "Idle";
            LlmChatResponse response = null;
            LanternTurnEvaluation turnEval = null;
            McpTaintContext turnTaint = McpTaintContext.Clean;

            try
            {
                var request = BuildLlmRequest(trimmedPrompt, isClipboardAssist, out turnEval);
                turnTaint = request.ContextTaint ?? McpTaintContext.Clean;
                if (_ctx.LlmProvider != null)
                {
                    Action<string> handlePartialText = partialText =>
                    {
                        if (_ctx.IsShutdown || ct.IsCancellationRequested || _activeChatGeneration != chatGeneration) return;
                        UpdateStreamingAssistantRow(partialText);
                        ShowSpeechBubble(partialText, streamedEmotion, streamedGesture, autoHide: false);
                    };

                    Action<ParsedCompanionReply> handlePartialParsed = partialParsed =>
                    {
                        if (_ctx.IsShutdown || ct.IsCancellationRequested || _activeChatGeneration != chatGeneration) return;

                        if (!clearedThinking &&
                            (!string.IsNullOrWhiteSpace(partialParsed.CleanText) ||
                             !string.Equals(partialParsed.Emotion, "neutral", StringComparison.OrdinalIgnoreCase) ||
                             !string.Equals(partialParsed.Gesture, "Idle", StringComparison.OrdinalIgnoreCase)))
                        {
                            clearedThinking = true;
                            _ctx.Bridge?.SetThinking(false);
                        }

                        if (!string.Equals(partialParsed.Emotion, streamedEmotion, StringComparison.OrdinalIgnoreCase))
                        {
                            streamedEmotion = partialParsed.Emotion;
                            _ctx.Bridge?.TransitionExpression(streamedEmotion, 0.16f);
                        }

                        if (!string.Equals(partialParsed.Gesture, streamedGesture, StringComparison.OrdinalIgnoreCase))
                        {
                            streamedGesture = partialParsed.Gesture;
                            if (!IsAsmrHeadRestActive()) _ctx.Bridge?.SetGesture(streamedGesture, 3.0f);
                        }

                        if (_ctx.VoiceManager != null && _ctx.VoiceManager.IsTtsEnabled && !_ctx.IsJapaneseLanguageActive())
                        {
                            IReadOnlyList<string> readySentences = sentenceExtractor.FeedCumulativeText(partialParsed.CleanText);
                            for (int i = 0; i < readySentences.Count; i++)
                            {
                                if (!_ctx.IsStreamingSentenceAllowedForTts(readySentences[i], turnEval)) continue;
                                _ctx.VoiceManager.EnqueueSpeechChunk(
                                    readySentences[i],
                                    streamedEmotion,
                                    isAmbient: false,
                                    spokenJapaneseText: null,
                                    flushExisting: !startedStreamTts);
                                startedStreamTts = true;
                            }
                        }
                    };

                    if (_ctx.LlmProvider is LocalLlmClient localLlm)
                    {
                        response = await localLlm.StreamChatAsync(request, handlePartialText, handlePartialParsed, ct);
                    }
                    else
                    {
                        response = await _ctx.LlmProvider.StreamChatAsync(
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
                    Creative.LivingScrapbookService.FilterUnredactedMemories(_ctx.Storage, out List<string> safeFallbackPinned, out _);
                    var fallback = new LocalPersonaFallback(_ctx.CompanionContext?.Clock);
                    ParsedCompanionReply parsed = EmotionGestureParser.Parse(
                        fallback.GenerateReply(trimmedPrompt, safeFallbackPinned, preferBilingualJapanese: _ctx.IsJapaneseLanguageActive()));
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

                (response, lanternChanged) = await _ctx.AuditAssistantResponseAsync(trimmedPrompt, response, turnEval, ct);
                if (lanternChanged) { sentenceExtractor.Reset(); startedStreamTts = false; }
            }
            catch (OperationCanceledException)
            {
                if (_activeChatGeneration == chatGeneration)
                {
                    _ctx.Bridge?.SetThinking(false);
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
                    _ctx.Bridge?.SetThinking(false);
                    RemoveStreamingAssistantRow();
                    _isStreamingChat = false;
                    ShowSpeechBubble("I encountered a momentary hiccup while responding.", "sad", "Think", autoHide: true);
                }
                return null;
            }

            if (_ctx.IsShutdown || ct.IsCancellationRequested || _activeChatGeneration != chatGeneration || response == null)
            {
                if (_activeChatGeneration == chatGeneration)
                {
                    _ctx.Bridge?.SetThinking(false);
                    RemoveStreamingAssistantRow();
                    _isStreamingChat = false;
                }
                return null;
            }

            _ctx.Bridge?.SetThinking(false);
            RemoveStreamingAssistantRow();
            _isStreamingChat = false;

            _ctx.Bridge?.TransitionExpression(response.Emotion, 0.16f);
            if (!IsAsmrHeadRestActive() &&
                (!string.Equals(response.Gesture, streamedGesture, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(streamedGesture, "Idle", StringComparison.OrdinalIgnoreCase)))
            {
                _ctx.Bridge?.SetGesture(response.Gesture, 3.0f);
            }

            if (startedStreamTts && _ctx.VoiceManager != null && _ctx.VoiceManager.IsTtsEnabled && !_ctx.IsJapaneseLanguageActive())
            {
                string remainingTail = sentenceExtractor.FlushRemainder(response.CleanText);
                if (!string.IsNullOrWhiteSpace(remainingTail))
                {
                    _ctx.VoiceManager.EnqueueSpeechChunk(
                        remainingTail,
                        response.Emotion,
                        isAmbient: false,
                        spokenJapaneseText: null,
                        flushExisting: false);
                }
            }

            long replyTimeMs = _ctx.CompanionContext?.Clock != null
                ? _ctx.CompanionContext.Clock.UtcNowMs
                : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (!isClipboardAssist && !lanternChanged) _ctx.PersonalAssistantService?.EvaluateTurn(trimmedPrompt, response.RawText, turnTaint);
            _ctx.Storage?.AppendChatMessage(new ChatMessageDto
            {
                id = Guid.NewGuid().ToString("N"),
                role = "ASSISTANT",
                text = response.CleanText,
                emotion = response.Emotion,
                gesture = response.Gesture,
                timestampMs = replyTimeMs,
                tokensPerSec = response.TokensPerSec
            });

            ShowSpeechBubble(response.CleanText, response.Emotion, response.Gesture, autoHide: true);

            _suppressNextSpeechEventBubble = true;
            try
            {
                _ctx.EventBus?.Publish(new CompanionSpeechRequestedEvent(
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

        public async Task<bool> TriggerClipboardActionAsync(ClipboardActionMode mode, string customQuestion = null)
        {
            if (_ctx == null || !_ctx.IsInitialized || _ctx.IsShutdown) return false;

            if (_ctx.ActiveDrawer == ActiveDrawer.Clipboard)
            {
                _ctx.SetActiveDrawer(ActiveDrawer.None);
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

        public void RebuildChatHistory() => RebuildChatHistory(scrollToBottom: true);

        public void RebuildChatHistory(bool scrollToBottom)
        {
            DesktopUiView view = _ctx?.View;
            if (view?.ChatHistoryContent == null || _ctx.Storage == null || _ctx.Theme == null) return;

            DesktopUiControllerContext.ClearChildren(view.ChatHistoryContent);
            int limit = Math.Max(MaxRenderedChatMessages, _assistantActions.VisibleMessageLimit);
            IReadOnlyList<ChatMessageDto> history = _ctx.Storage.LoadChatHistoryPage(limit);
            int totalStored = _ctx.Storage.GetTotalChatMessageCount();
            _assistantActions.RenderArchiveHeaderIfNeeded(
                view.ChatHistoryContent,
                history.Count,
                totalStored,
                () => RebuildChatHistory(scrollToBottom: false));

            for (int i = 0; i < history.Count; i++)
            {
                ChatMessageDto msg = history[i];
                if (msg == null) continue;

                bool isUser = string.Equals(msg.role, "USER", StringComparison.OrdinalIgnoreCase);
                string speaker = "MIYUKI";
                if (!isUser && !string.IsNullOrEmpty(msg.text) && msg.text.StartsWith("[", StringComparison.Ordinal) &&
                    msg.text.IndexOf("]: ", StringComparison.Ordinal) is int sep && sep > 1 && sep < 36)
                    speaker = msg.text.Substring(1, sep - 1).ToUpperInvariant();
                string header = isUser
                    ? "YOU"
                    : (msg.tokensPerSec > 0.1f
                        ? $"{speaker}  •  {msg.emotion} / {msg.gesture}  •  {msg.tokensPerSec:0.0} tok/s"
                        : $"{speaker}  •  {msg.emotion} / {msg.gesture}");

                CreateChatBubbleCard(view.ChatHistoryContent, header, msg.text, isUser);
            }

            if (_streamingRowGo != null)
            {
                _streamingRowGo.transform.SetParent(view.ChatHistoryContent, worldPositionStays: false);
                _streamingRowGo.transform.SetAsLastSibling();
            }
            else
            {
                _assistantActions.RenderPendingCardIfAny(view.ChatHistoryContent);
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(view.ChatHistoryContent);
            Canvas.ForceUpdateCanvases();
            if (scrollToBottom && view.ChatScrollRect != null)
            {
                view.ChatScrollRect.verticalNormalizedPosition = 0f;
            }
        }

        private async Task RunSafeUiAsync(Func<Task> action, string opLabel)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null || action == null) return;
            try { await action(); }
            catch (OperationCanceledException) { /* Ignored on shutdown */ }
            catch (Exception ex) { if (!_ctx.IsShutdown) Debug.LogWarning($"[DesktopCompanionUi] {opLabel} error: {ex.Message}"); }
        }

        private bool IsAsmrHeadRestActive() =>
            _ctx?.Bridge != null && (
                (_ctx.Bridge.ActivityController != null && _ctx.Bridge.ActivityController.CurrentActivity == JoyfulPascal.Miyuki.Core.MiyukiActivityState.AsmrHeadRest) ||
                string.Equals(_ctx.Bridge.CurrentGesture, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase));

        private async Task OnSendChatClickedAsync()
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View?.ChatInputField == null) return;
            string text = _ctx.View.ChatInputField.text;
            if (string.IsNullOrWhiteSpace(text)) return;

            _ctx.View.ChatInputField.text = string.Empty;
            _ctx.AutonomyController?.SetUserTyping(false);
            try { await SendChatMessageAsync(text); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (!_ctx.IsShutdown) Debug.LogWarning($"[DesktopCompanionUi] SendChat failed: {ex.Message}");
                throw;
            }
        }

        private LlmChatRequest BuildLlmRequest(string userPrompt, bool isClipboardAssist, out LanternTurnEvaluation turnEval)
        {
            IReadOnlyList<ChatMessageDto> stored = _ctx.Storage != null ? _ctx.Storage.LoadChatHistory() : Array.Empty<ChatMessageDto>();
            var turns = new List<LlmChatTurn>(Math.Min(12, stored.Count));
            for (int i = Math.Max(0, stored.Count - 13), end = Math.Max(0, stored.Count - 1); i < end; i++)
                turns.Add(new LlmChatTurn(stored[i].role, stored[i].text));

            DesktopSettingsDto ds = _ctx.DesktopSettings;
            CompanionSettingsDto cs = _ctx.CompanionSettings;
            IReadOnlyList<string> ragChunks = (_ctx.RagStudyService != null && _ctx.RagStudyService.IsRagChatContextEnabled)
                ? _ctx.RagStudyService.BuildAugmentedPromptContext(userPrompt, 3) : null;
            McpTaintContext taint = isClipboardAssist ? McpTaintContext.FromClipboard() : McpTaintContext.Clean;
            if (ragChunks != null && ragChunks.Count > 0)
                taint = McpTaintContext.Combine(taint, McpTaintContext.FromRag($"{ragChunks.Count} RAG study chunk(s)"));
            if (userPrompt.IndexOf("<untrusted_memory_context>", StringComparison.OrdinalIgnoreCase) >= 0)
                taint = McpTaintContext.Combine(taint, McpTaintContext.FromExternalMcp("Story continuation memory context"));
            if (stored.Count <= 1) _assistantActions.ClearSessionTaint();
            taint = _assistantActions.RecordAndCombineTurnTaint(taint);
            Creative.LivingScrapbookService.FilterUnredactedMemories(_ctx.Storage, out List<string> safePinned, out List<MemoryBlockDto> safeBlocks);

            return new LlmChatRequest
            {
                BaseUrl = ds != null ? ds.ResolveActiveLlmUrl() : DesktopSettingsDto.DefaultLmStudioUrl,
                BackendKind = ds != null ? ds.ResolveLlmBackendKind() : LlmBackendKind.LmStudio,
                Model = ds != null ? ds.ResolveActiveChatModel() : string.Empty,
                SystemPrompt = cs?.systemPrompt ?? CompanionSettingsDto.DefaultSystemPrompt,
                UserMessage = userPrompt, PinnedMemories = safePinned,
                MemoryBlocks = safeBlocks, RagContextChunks = ragChunks, History = turns,
                CompanionStateContextLine = _ctx.BuildCompanionTurnContextLine(userPrompt, out turnEval),
                Temperature = cs != null ? cs.temperature : 0.65f, MaxTokens = cs != null ? cs.maxOutputTokens : 256,
                LlmEnabled = true, PreferBilingualJapanese = _ctx.IsJapaneseLanguageActive(), IncludeAssistantActions = true,
                PersonaCacheSlotId = "chat", RequestPriority = VramLeasePriority.Interactive, ContextTaint = taint,
                EnablePromptPrefixCache = ds == null || ds.vramPromptPrefixCacheEnabled, LeaseOwnerTag = "InteractiveChat"
            };
        }

        private void UpdateSpeechBubbleTimer(float dt)
        {
            DesktopUiView view = _ctx?.View;
            if (view?.SpeechBubbleRoot == null || !view.SpeechBubbleRoot.activeSelf || _speechAutoHideRemaining < 0f) return;
            if (_isStreamingChat) return;

            if (_ctx.TryGetUnityClientPointer(out Vector2 unityPos))
            {
                Camera cam = view.Canvas != null ? view.Canvas.worldCamera : null;
                if (RectTransformUtility.RectangleContainsScreenPoint(view.SpeechBubbleRect, unityPos, cam))
                {
                    return;
                }
            }

            if (_speechAutoHideRemaining > 0f)
            {
                _speechAutoHideRemaining -= dt;
                return;
            }

            view.SpeechBubbleGroup.alpha = Mathf.MoveTowards(view.SpeechBubbleGroup.alpha, 0f, dt * 3f);
            if (view.SpeechBubbleGroup.alpha <= 0.01f)
            {
                view.SpeechBubbleRoot.SetActive(false);
                _speechAutoHideRemaining = -1f;
            }
        }

        private void CreateChatBubbleCard(Transform parent, string header, string body, bool isUser)
        {
            Color cardBg = isUser ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.PanelCardBg;
            Color headerColor = isUser ? DesktopUiTheme.AccentCyan : DesktopUiTheme.AccentRose;
            CreateMessageCard("MsgCard", parent, cardBg, header, headerColor, body, out _);
        }

        private void CreateStreamingAssistantRow()
        {
            RemoveStreamingAssistantRow();
            DesktopUiView view = _ctx?.View;
            if (view?.ChatHistoryContent == null || _ctx.Theme == null) return;

            Image card = CreateMessageCard("StreamingMsgCard", view.ChatHistoryContent, DesktopUiTheme.PanelCardBg, "MIYUKI  •  streaming...", DesktopUiTheme.AccentRose, "...", out _streamingRowText);
            _streamingRowGo = card.gameObject;

            Canvas.ForceUpdateCanvases();
            if (view.ChatScrollRect != null) view.ChatScrollRect.verticalNormalizedPosition = 0f;
        }

        private Image CreateMessageCard(string name, Transform parent, Color cardBg, string roleHeader, Color headerColor, string body, out TextMeshProUGUI bodyText)
        {
            Image card = DesktopUiTheme.CreatePanel(name, parent, _ctx.Theme.RoundedPanelSprite, cardBg, raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 2f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            DesktopUiTheme.CreateText("Role", card.transform, _ctx.Theme, roleHeader, 10f, headerColor, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            bodyText = DesktopUiTheme.CreateText("Body", card.transform, _ctx.Theme, body, 12f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            return card;
        }

        private void UpdateStreamingAssistantRow(string partialText)
        {
            if (_streamingRowText == null) return;
            _streamingRowText.text = partialText ?? string.Empty;
            if (_ctx?.View?.ChatHistoryContent != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_ctx.View.ChatHistoryContent);
            Canvas.ForceUpdateCanvases();
            if (_ctx?.View?.ChatScrollRect != null) _ctx.View.ChatScrollRect.verticalNormalizedPosition = 0f;
        }

        private void RemoveStreamingAssistantRow()
        {
            if (_streamingRowGo != null)
            {
                _streamingRowGo.transform.SetParent(null, worldPositionStays: false);
                DesktopUiControllerContext.DestroyObjectSafe(_streamingRowGo);
                _streamingRowGo = null;
                _streamingRowText = null;
            }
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
            _ctx?.VoiceManager?.Stop();
            _ctx?.Bridge?.SetThinking(false);
            RemoveStreamingAssistantRow();
            _isStreamingChat = false;
        }
    }
}

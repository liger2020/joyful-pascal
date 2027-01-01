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
    internal sealed partial class ChatDrawerController : IDrawerController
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
        public void Dispose() { CancelActiveChat(); _assistantActions.Dispose(); }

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
    }
}

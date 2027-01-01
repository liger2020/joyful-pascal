using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    internal sealed partial class ChatDrawerController
    {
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
                (_ctx.Bridge.ActivityController != null && _ctx.Bridge.ActivityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest) ||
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

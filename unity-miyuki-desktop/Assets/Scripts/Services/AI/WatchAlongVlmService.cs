using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Strict explicit opt-in Live Watch-Along VLM engine.
    /// Always initializes disarmed on boot (IsWatching == false), pauses on Fullscreen DND,
    /// blocks sensitive windows before pixel reads, deduplicates static screens via dHash + 8x8 luma diff,
    /// suppresses offline fallback spam during periodic ticks, supports 1-click Screenshot Q&amp;A,
    /// and optionally triggers Group Watch Banter via GroupChatDirectorService.
    /// </summary>
    public sealed class WatchAlongVlmService : IDisposable
    {
        public const int MinIntervalSeconds = 5;
        public const int MaxIntervalSeconds = 30;
        public const int DefaultIntervalSeconds = 8;
        public const float DefaultChangeThreshold01 = 0.08f;
        private const int MaxRecentReactions = 20;

        private readonly IScreenCaptureProvider _captureProvider;
        private readonly ICompanionStorage _storage;
        private readonly ILlmProvider _llmProvider;
        private readonly GroupChatDirectorService _groupChatDirector;
        private readonly DesktopWindowController _windowController;
        private readonly MiyukiUnityBridge _bridge;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly Func<bool> _fullscreenDndOverride;
        private readonly List<WatchAlongReactionDto> _recentReactions = new List<WatchAlongReactionDto>(MaxRecentReactions);

        private CancellationTokenSource _activeCts;
        private Task<WatchAlongReactionDto> _activeObservationTask;
        private int _observationSeq;
        private float _timerSec;
        private bool _hasPreviousFrame;
        private ulong _prevDHash64;
        private float[] _prevLumaGrid;
        private bool _isDndEventSuppressed;
        private bool _disposed;

        public bool IsWatching { get; private set; }
        public WatchAlongMode Mode { get; private set; } = WatchAlongMode.AnimeMovie;
        public int IntervalSeconds { get; private set; } = DefaultIntervalSeconds;
        public bool GroupBanterEnabled { get; private set; }
        public float ChangeThreshold01 { get; private set; } = DefaultChangeThreshold01;
        public bool PrivacyBlocklistEnabled { get; private set; } = true;
        public bool IsRequestInFlight { get; private set; }
        public int SkippedStaticFrameCount { get; private set; }
        public int SuppressedFallbackCount { get; private set; }
        public WatchAlongReactionDto LastReaction { get; private set; }
        public IReadOnlyList<WatchAlongReactionDto> RecentReactions => _recentReactions;
        public Task<WatchAlongReactionDto> LastObservationTask => _activeObservationTask;
        public bool IsFullscreenDndActive =>
            _isDndEventSuppressed ||
            (_windowController != null && _windowController.IsSuppressedByFullscreenDnd) ||
            (_fullscreenDndOverride != null && _fullscreenDndOverride());

        public WatchAlongVlmService(
            IScreenCaptureProvider captureProvider,
            ICompanionStorage storage,
            ILlmProvider llmProvider,
            GroupChatDirectorService groupChatDirector = null,
            DesktopWindowController windowController = null,
            MiyukiUnityBridge bridge = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            Func<bool> fullscreenDndOverride = null)
        {
            _captureProvider = captureProvider;
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _llmProvider = llmProvider;
            _groupChatDirector = groupChatDirector;
            _windowController = windowController;
            _bridge = bridge;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _fullscreenDndOverride = fullscreenDndOverride;

            WatchAlongSettingsDto saved = _storage.LoadWatchAlongSettings();
            if (saved != null)
            {
                Mode = WatchAlongModeHelper.Parse(saved.mode);
                IntervalSeconds = Math.Clamp(saved.intervalSeconds, MinIntervalSeconds, MaxIntervalSeconds);
                GroupBanterEnabled = saved.groupBanterEnabled;
                ChangeThreshold01 = Math.Clamp(saved.changeThreshold01, 0.01f, 0.90f);
                PrivacyBlocklistEnabled = saved.privacyBlocklistEnabled;
            }
            IsWatching = false;
            _eventBus?.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
        }

        public void StartWatching(WatchAlongMode mode = WatchAlongMode.AnimeMovie, int intervalSec = DefaultIntervalSeconds, bool groupBanter = false)
        {
            if (_disposed) return;
            Mode = mode;
            IntervalSeconds = Math.Clamp(intervalSec, MinIntervalSeconds, MaxIntervalSeconds);
            GroupBanterEnabled = groupBanter;
            IsWatching = true;
            _timerSec = 0f;
            _hasPreviousFrame = false;
            _prevDHash64 = 0UL;
            _prevLumaGrid = null;
            PersistPreferencesSafely();
            PublishStateChanged("Watch-Along active (opt-in).");
        }

        public void StartWatching(string mode, int intervalSec = DefaultIntervalSeconds, bool groupBanter = false)
            => StartWatching(WatchAlongModeHelper.Parse(mode), intervalSec, groupBanter);

        public void StopWatching()
        {
            if (!IsWatching && _activeCts == null) return;
            IsWatching = false;
            _timerSec = 0f;
            CancelInFlightRequest();
            PublishStateChanged("Watch-Along stopped.");
        }

        public void SetMode(WatchAlongMode mode)
        {
            if (Mode == mode) return;
            Mode = mode;
            PersistPreferencesSafely();
            PublishStateChanged($"Mode set to {WatchAlongModeHelper.ToConfigString(mode)}.");
        }

        public void SetMode(string mode) => SetMode(WatchAlongModeHelper.Parse(mode));

        public void SetIntervalSeconds(int intervalSec)
        {
            int clamped = Math.Clamp(intervalSec, MinIntervalSeconds, MaxIntervalSeconds);
            if (IntervalSeconds == clamped) return;
            IntervalSeconds = clamped;
            PersistPreferencesSafely();
            PublishStateChanged($"Interval set to {clamped}s.");
        }

        public void SetGroupBanterEnabled(bool enabled)
        {
            if (GroupBanterEnabled == enabled) return;
            GroupBanterEnabled = enabled;
            PersistPreferencesSafely();
            PublishStateChanged(enabled ? "Group watch banter enabled." : "Group watch banter disabled.");
        }

        public void SetChangeThreshold(float threshold01)
        {
            ChangeThreshold01 = float.IsNaN(threshold01) || float.IsInfinity(threshold01)
                ? DefaultChangeThreshold01 : Math.Clamp(threshold01, 0.01f, 0.90f);
            PersistPreferencesSafely();
        }

        public void SetPrivacyBlocklistEnabled(bool enabled) { PrivacyBlocklistEnabled = enabled; PersistPreferencesSafely(); }

        public void Tick(float dt)
        {
            if (_disposed || !IsWatching || IsRequestInFlight || IsFullscreenDndActive) return;

            _timerSec += Math.Max(0f, dt);
            if (_timerSec < IntervalSeconds) return;
            _timerSec = 0f;

            if (_captureProvider == null || _llmProvider == null) return;
            if (PrivacyBlocklistEnabled && WatchAlongPrivacyFilter.IsSensitiveWindowTitle(_captureProvider.GetForegroundWindowTitle()))
            {
                RecordPrivacyBlock(isQuestion: false);
                return;
            }

            ScreenCaptureFrame frame = _captureProvider.CaptureFrame(ScreenCaptureMode.ForegroundWindow);
            if (frame == null) return;
            if (frame.BlockedByPrivacy || (PrivacyBlocklistEnabled && WatchAlongPrivacyFilter.IsSensitiveWindowTitle(frame.WindowTitle)))
            {
                RecordPrivacyBlock(isQuestion: false);
                return;
            }
            if (!frame.Success || string.IsNullOrWhiteSpace(frame.ImageBase64Jpeg)) return;

            float change = ComputeFrameChangeScore01(_prevDHash64, _prevLumaGrid, frame.PerceptualHash64, frame.LumaGrid8x8);
            if (_hasPreviousFrame && change < ChangeThreshold01) { SkippedStaticFrameCount++; return; }

            _hasPreviousFrame = true;
            _prevDHash64 = frame.PerceptualHash64;
            _prevLumaGrid = frame.LumaGrid8x8;
            _activeObservationTask = ObserveFrameSafeAsync(frame, isQuestion: false, question: null, CancellationToken.None);
            _activeObservationTask.SafeFireAndForget("WatchAlongVlmService.TickObservation");
        }

        public Task<WatchAlongReactionDto> AskAboutCurrentScreenAsync(string question, CancellationToken ct = default)
        {
            if (_disposed) return Task.FromResult<WatchAlongReactionDto>(null);
            if (_captureProvider == null)
                return Task.FromResult(MakeLocalNote("Screen capture provider is unavailable.", string.Empty));

            if (PrivacyBlocklistEnabled && WatchAlongPrivacyFilter.IsSensitiveWindowTitle(_captureProvider.GetForegroundWindowTitle()))
                return Task.FromResult(RecordPrivacyBlock(isQuestion: true));

            ScreenCaptureFrame frame = _captureProvider.CaptureFrame(ScreenCaptureMode.ForegroundWindow);
            if (frame == null) return Task.FromResult(MakeLocalNote("Could not capture the active window right now.", string.Empty));
            if (frame.BlockedByPrivacy || (PrivacyBlocklistEnabled && WatchAlongPrivacyFilter.IsSensitiveWindowTitle(frame.WindowTitle)))
                return Task.FromResult(RecordPrivacyBlock(isQuestion: true));
            if (!frame.Success || string.IsNullOrWhiteSpace(frame.ImageBase64Jpeg))
                return Task.FromResult(MakeLocalNote(string.IsNullOrWhiteSpace(frame.Reason) ? "Screen capture was skipped." : frame.Reason, frame.WindowTitle));

            if (_llmProvider == null)
                return Task.FromResult(MakeLocalNote("Local vision LLM provider is unavailable.", frame.WindowTitle));

            string cleanQuestion = string.IsNullOrWhiteSpace(question) ? "What is happening on my screen right now?" : question.Trim();
            _activeObservationTask = ObserveFrameSafeAsync(frame, isQuestion: true, cleanQuestion, ct);
            return _activeObservationTask;
        }

        public static float ComputeFrameChangeScore01(ulong prevHash, float[] prevLuma, ulong curHash, float[] curLuma)
        {
            ulong xor = prevHash ^ curHash;
            int diffBits = 0;
            while (xor != 0UL) { xor &= xor - 1UL; diffBits++; }
            float hashDiff = diffBits / 64f;
            if (prevLuma == null || curLuma == null || prevLuma.Length != 64 || curLuma.Length != 64) return hashDiff;

            float sum = 0f;
            for (int i = 0; i < 64; i++) sum += Mathf.Abs(prevLuma[i] - curLuma[i]);
            return Mathf.Clamp01(0.55f * hashDiff + 0.45f * (sum / 64f));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            IsWatching = false;
            _eventBus?.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
            CancelInFlightRequest();
        }

        private async Task<WatchAlongReactionDto> ObserveFrameSafeAsync(ScreenCaptureFrame frame, bool isQuestion, string question, CancellationToken externalCt)
        {
            if (_disposed || _llmProvider == null) return null;
            int seq = ++_observationSeq;
            CancelInFlightRequest();
            var localCts = externalCt.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(externalCt) : new CancellationTokenSource();
            _activeCts = localCts;
            CancellationToken ct = localCts.Token;

            IsRequestInFlight = true;
            try
            {
                DesktopSettingsDto desktop = _storage.LoadDesktopSettings();
                CompanionSettingsDto companion = _storage.LoadCompanionSettings();
                string modeStr = WatchAlongModeHelper.ToConfigString(Mode);
                string safeTitle = SanitizeWindowTitle(frame.WindowTitle);

                var req = new LlmChatRequest
                {
                    BaseUrl = desktop.ResolveActiveLlmUrl(), BackendKind = desktop.ResolveLlmBackendKind(), Model = desktop.ResolveActiveChatModel(),
                    SystemPrompt = BuildWatchAlongSystemPrompt(Mode, isQuestion),
                    UserMessage = isQuestion ? $"Active window: \"{safeTitle}\". User asks: {question}" : $"Active window: \"{safeTitle}\". React briefly in 1 concise sentence to what is visible on screen.",
                    ImageBase64Jpeg = frame.ImageBase64Jpeg, ImageMimeType = "image/jpeg",
                    Temperature = Math.Clamp(companion.temperature, 0.2f, 0.9f), MaxTokens = 160, MaxHistoryTurns = 0, LlmEnabled = true, TimeoutSeconds = 30,
                    PersonaCacheSlotId = "watch_along",
                    RequestPriority = isQuestion ? VramLeasePriority.High : VramLeasePriority.Low,
                    ContextTaint = McpTaintContext.FromWatchAlong($"Window: {safeTitle}"),
                    LeaseOwnerTag = "WatchAlongVlm"
                };

                LlmChatResponse resp = await _llmProvider.StreamChatAsync(req, null, ct);
                ct.ThrowIfCancellationRequested();

                // Suppress offline fallback boilerplate during periodic Watch-Along ticks
                if (!isQuestion && (resp == null || resp.UsedFallback || string.IsNullOrWhiteSpace(resp.CleanText)))
                {
                    SuppressedFallbackCount++;
                    return null;
                }
                if (resp == null || string.IsNullOrWhiteSpace(resp.CleanText)) return null;

                string cleanText = resp.CleanText.Trim();
                string emotion = EmotionGestureParser.NormalizeEmotion(resp.Emotion);
                string gesture = EmotionGestureParser.NormalizeGesture(resp.Gesture);
                var reaction = new WatchAlongReactionDto
                {
                    timestampMs = _clock.UtcNowMs, windowTitle = safeTitle, mode = modeStr,
                    reactionText = cleanText, emotion = emotion, gesture = gesture, usedVlm = !resp.UsedFallback, blockedByPrivacy = false
                };

                StoreReaction(reaction);
                bool preserveAsmrPose = IsAsmrHeadRestActive();
                if (preserveAsmrPose)
                {
                    _eventBus?.Publish(new CompanionSpeechRequestedEvent(cleanText, "neutral", "Desk_HeadRest_ASMR_Loop", speakVoice: true, isAmbient: !isQuestion, spokenJapaneseText: resp.SpokenJapaneseText));
                }
                else
                {
                    _bridge?.TransitionExpression(emotion, 0.20f);
                    _bridge?.SetGesture(gesture, 3.0f);
                    _eventBus?.Publish(new CompanionSpeechRequestedEvent(cleanText, emotion, gesture, speakVoice: true, isAmbient: !isQuestion, spokenJapaneseText: resp.SpokenJapaneseText));
                }
                _eventBus?.Publish(new WatchAlongObservationEvent(reaction.Clone(), isQuestionResponse: isQuestion));

                if (GroupBanterEnabled && _groupChatDirector != null && _groupChatDirector.IsGroupRoomActive)
                    await TriggerGroupBanterSafeAsync(safeTitle, cleanText, isQuestion ? question : null, ct);

                return reaction;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception ex) { if (!_disposed) Debug.LogWarning($"[WatchAlongVlmService] Observation warning: {ex.Message}"); return null; }
            finally
            {
                if (_observationSeq == seq)
                {
                    IsRequestInFlight = false;
                }
                if (ReferenceEquals(_activeCts, localCts))
                {
                    _activeCts = null;
                }
                localCts.Dispose();
            }
        }

        private async Task TriggerGroupBanterSafeAsync(string windowTitle, string miyukiReaction, string userQuestion, CancellationToken ct)
        {
            try
            {
                string prompt = string.IsNullOrWhiteSpace(userQuestion)
                    ? $"We are watching \"{windowTitle}\" together. Miyuki reacted: \"{miyukiReaction}\". Share a quick reaction together!"
                    : $"Looking at \"{windowTitle}\", user asked: \"{userQuestion}\". Miyuki answered: \"{miyukiReaction}\".";
                await _groupChatDirector.SendGroupTurnAsync(prompt, $"[Watch-Along] {windowTitle}", ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { if (!_disposed) Debug.LogWarning($"[WatchAlongVlmService] Group banter warning: {ex.Message}"); }
        }

        private bool IsAsmrHeadRestActive()
        {
            if (_bridge == null) return false;
            if (_bridge.ActivityController != null &&
                _bridge.ActivityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest)
            {
                return true;
            }
            return string.Equals(_bridge.CurrentGesture, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase);
        }

        private WatchAlongReactionDto RecordPrivacyBlock(bool isQuestion)
        {
            var blocked = new WatchAlongReactionDto
            {
                timestampMs = _clock.UtcNowMs, windowTitle = "[Privacy Protected Window]",
                mode = WatchAlongModeHelper.ToConfigString(Mode),
                reactionText = isQuestion ? "I skipped capturing that window because it matched the privacy protection filter." : string.Empty,
                emotion = "neutral", gesture = "Idle", usedVlm = false, blockedByPrivacy = true
            };
            StoreReaction(blocked);
            _eventBus?.Publish(new WatchAlongObservationEvent(blocked.Clone(), isQuestionResponse: isQuestion));
            return blocked;
        }

        private WatchAlongReactionDto MakeLocalNote(string text, string windowTitle) => new WatchAlongReactionDto
        {
            timestampMs = _clock.UtcNowMs, windowTitle = windowTitle ?? string.Empty,
            mode = WatchAlongModeHelper.ToConfigString(Mode), reactionText = text, emotion = "neutral", gesture = "Think"
        };

        private void StoreReaction(WatchAlongReactionDto reaction)
        {
            LastReaction = reaction;
            _recentReactions.Add(reaction);
            if (_recentReactions.Count > MaxRecentReactions) _recentReactions.RemoveAt(0);
        }

        private void PersistPreferencesSafely()
        {
            _storage.SaveWatchAlongSettings(new WatchAlongSettingsDto
            {
                enabled = false, mode = WatchAlongModeHelper.ToConfigString(Mode), intervalSeconds = IntervalSeconds,
                groupBanterEnabled = GroupBanterEnabled, changeThreshold01 = ChangeThreshold01, privacyBlocklistEnabled = PrivacyBlocklistEnabled
            });
        }

        private void PublishStateChanged(string note)
            => _eventBus?.Publish(new WatchAlongStateChangedEvent(IsWatching, WatchAlongModeHelper.ToConfigString(Mode), IntervalSeconds, GroupBanterEnabled, note));

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt) => _isDndEventSuppressed = evt.IsSuppressed;

        private void CancelInFlightRequest()
        {
            CancellationTokenSource cts = _activeCts;
            _activeCts = null;
            if (cts == null) return;
            try { cts.Cancel(); } catch (ObjectDisposedException) { /* Safe during shutdown */ }
        }

        private static string BuildWatchAlongSystemPrompt(WatchAlongMode mode, bool isQuestion)
        {
            string roleGuidance = mode switch
            {
                WatchAlongMode.Gaming => "You are watching a game alongside the user as a supportive co-op partner.",
                WatchAlongMode.CodingStudy => "You are pair-programming / studying quietly beside the user as a helpful First High honor student.",
                _ => "You are watching an anime or movie beside the user in a cozy room."
            };
            string lengthRule = isQuestion ? "Answer the user's question about the screenshot clearly in 1 to 3 concise sentences." : "Give a warm, spoiler-free, 1-sentence reaction to what is on screen.";
            return $"You are Shiba Miyuki. {roleGuidance} {lengthRule} Start with [emotion:neutral|happy|surprised|relaxed|sad|angry] and [gesture:Idle|Wave|Peace|Nod|Think|Bow].";
        }

        private static string SanitizeWindowTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return "Desktop";
            string trimmed = title.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return trimmed.Length > 120 ? trimmed.Substring(0, 120) : trimmed;
        }
    }
}

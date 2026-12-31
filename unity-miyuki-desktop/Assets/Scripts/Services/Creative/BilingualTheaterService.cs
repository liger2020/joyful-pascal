using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Creative
{
    public readonly struct BilingualTheaterStateChangedEvent
    {
        public readonly BilingualTheaterSessionPhase Phase;
        public readonly string ScenarioId;
        public readonly int LineIndex;
        public readonly string StatusMessage;

        public BilingualTheaterStateChangedEvent(
            BilingualTheaterSessionPhase phase,
            string scenarioId,
            int lineIndex,
            string statusMessage = null)
        {
            Phase = phase;
            ScenarioId = scenarioId ?? string.Empty;
            LineIndex = lineIndex;
            StatusMessage = statusMessage ?? string.Empty;
        }
    }

    /// <summary>
    /// Feature #20 (C9) — Bilingual EN-JA Roleplay &amp; Lyric-Shadowing Theater Desktop Service.
    /// Registered as a non-module IDisposable via CompanionContext.RegisterService (preserving Modules.Count == 15).
    /// Orchestrates 3 EN-JA roleplay scenes + 2 U9 lyric-shadowing tracks (0 MB VRAM offline), slow-replay
    /// exaggerated U8 lip-sync (disabled in ASMR), half-duplex 180 ms room-tail settle guard before arming mic,
    /// RAM-only pitch-accent [H/L] + timing + live speaker-bleed echo-advisory scoring, 3D Holo-Chalk ASCII ribbon,
    /// FSRS ("c9_&lt;phraseId&gt;", docId="") export/drill synced PC-Android, and strict main-thread Unity marshalling.
    /// </summary>
    public sealed class BilingualTheaterService : IDisposable
    {
        private readonly struct PendingShadowSubmission
        {
            public readonly float[] MonoPcm;
            public readonly int SampleRate;
            public readonly string Transcript;
            public readonly float ObservedDurationSec;
            public readonly float BleedRms01;

            public PendingShadowSubmission(float[] monoPcm, int sampleRate, string transcript, float observedDurationSec, float bleedRms01)
            {
                MonoPcm = monoPcm;
                SampleRate = sampleRate;
                Transcript = transcript;
                ObservedDurationSec = observedDurationSec;
                BleedRms01 = bleedRms01;
            }
        }

        private readonly IBilingualTheaterStorage _storage;
        private readonly ICompanionStorage _companionStorage;
        private readonly LocalRagStudyService _ragService;
        private readonly ILlmProvider _llmProvider;
        private readonly MiyukiUnityBridge _bridge;
        private readonly DesktopVoiceManager _voiceManager;
        private readonly MiyukiSingingService _singingService;
        private readonly FullDuplexVoiceService _fullDuplexVoice;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly Func<bool> _isBlockedByHigherPriority;
        private readonly Action _onYieldOtherActivities;

        private readonly object _gate = new object();
        private readonly ConcurrentQueue<PendingShadowSubmission> _pendingShadowQueue = new ConcurrentQueue<PendingShadowSubmission>();
        private readonly ConcurrentQueue<string> _pendingImprovQueue = new ConcurrentQueue<string>();

        private BilingualTheaterStateDto _persisted;
        private BilingualTheaterSessionPhase _phase = BilingualTheaterSessionPhase.Idle;
        private BilingualTheaterScenario _activeScenario;
        private int _lineIndex;
        private float _tailSettleRemainingSec;
        private long _listenStartUtcMs;
        private float _peakPlaybackBleedRms01;
        private BilingualShadowingScore? _lastScore;
        private string _improvFollowUpLine = string.Empty;
        private string _statusMessage = "Bilingual Theater Ready";
        private bool _isOpen;
        private bool _holoChalkOwnedByTheater;
        private CancellationTokenSource _improvCts;
        private bool _disposed;

        private readonly List<Action> _busUnsubs = new List<Action>(4);

        public BilingualTheaterService(
            IBilingualTheaterStorage storage,
            LocalRagStudyService ragService,
            MiyukiUnityBridge bridge,
            DesktopVoiceManager voiceManager = null,
            MiyukiSingingService singingService = null,
            FullDuplexVoiceService fullDuplexVoice = null,
            ILlmProvider llmProvider = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            Func<bool> isBlockedByHigherPriority = null,
            Action onYieldOtherActivities = null)
        {
            _storage = storage;
            _companionStorage = storage as ICompanionStorage;
            _ragService = ragService;
            _bridge = bridge;
            _voiceManager = voiceManager;
            _singingService = singingService;
            _fullDuplexVoice = fullDuplexVoice;
            _llmProvider = llmProvider;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _isBlockedByHigherPriority = isBlockedByHigherPriority;
            _onYieldOtherActivities = onYieldOtherActivities;

            _persisted = _storage != null
                ? (_storage.LoadBilingualTheaterState() ?? new BilingualTheaterStateDto())
                : new BilingualTheaterStateDto();
            _persisted.Sanitize();
            _activeScenario = BilingualTheaterCatalog.FindScenario(_persisted.lastScenarioId)
                              ?? BilingualTheaterCatalog.Scenarios[0];

            if (_eventBus != null)
            {
                Action<FullscreenDndChangedEvent> onDnd = evt => { if (evt.IsSuppressed) YieldForHigherPriority("Yielded to Fullscreen DND"); };
                Action<LongevityStateChangedEvent> onLon = evt =>
                {
                    if (evt.Snapshot != null && (evt.Snapshot.IsColdHibernated || evt.Snapshot.ActiveTier == LongevityPowerTier.ColdHibernated))
                        YieldForHigherPriority("Yielded to Cold Hibernation");
                };
                _eventBus.Subscribe(onDnd);
                _eventBus.Subscribe(onLon);
                _busUnsubs.Add(() => _eventBus?.Unsubscribe(onDnd));
                _busUnsubs.Add(() => _eventBus?.Unsubscribe(onLon));
            }
        }

        public bool IsActive { get { lock (_gate) return _isOpen && _phase != BilingualTheaterSessionPhase.Yielded; } }
        public BilingualTheaterSessionPhase Phase { get { lock (_gate) return _phase; } }
        public BilingualTheaterScenario ActiveScenario { get { lock (_gate) return _activeScenario; } }
        public int LineIndex { get { lock (_gate) return _lineIndex; } }
        public BilingualTheaterLine CurrentLine
        {
            get
            {
                lock (_gate)
                {
                    BilingualTheaterScenario s = _activeScenario ?? BilingualTheaterCatalog.Scenarios[0];
                    int idx = s.Lines.Length > 0 ? Math.Clamp(_lineIndex, 0, s.Lines.Length - 1) : 0;
                    return s.Lines[idx];
                }
            }
        }
        public BilingualShadowingScore? LastScore { get { lock (_gate) return _lastScore; } }
        public string ImprovFollowUpLine { get { lock (_gate) return _improvFollowUpLine; } }
        public string StatusMessage { get { lock (_gate) return _statusMessage; } }
        public BilingualTheaterStateDto GetStateSnapshot() { lock (_gate) return _persisted.Clone(); }

        public bool IsShadowMicArmed
        {
            get { lock (_gate) return _isOpen && _phase == BilingualTheaterSessionPhase.ListeningShadow; }
        }

        public string GetActiveLanguageHintForMic()
        {
            lock (_gate)
            {
                if (!_isOpen || _phase != BilingualTheaterSessionPhase.ListeningShadow) return null;
                BilingualTheaterLine line = CurrentLineLocked();
                return line.Language == BilingualTurnLanguage.English ? "en" : "ja";
            }
        }

        /// <summary>
        /// Samples live mic RMS while Miyuki's prompt is playing or settling so speaker bleed triggers
        /// the non-blocking Headphone Echo Advisory cleanly in real time (RAM-only, zero audio saved).
        /// </summary>
        public void IngestMicBleedRms(float micRms01)
        {
            if (_disposed || !float.IsFinite(micRms01)) return;
            float clamped = Mathf.Clamp01(micRms01);
            lock (_gate)
            {
                if (_isOpen && (_phase == BilingualTheaterSessionPhase.PlayingPrompt || _phase == BilingualTheaterSessionPhase.SettlingTail))
                {
                    if (clamped > _peakPlaybackBleedRms01) _peakPlaybackBleedRms01 = clamped;
                }
            }
        }

        public bool OpenScenario(string scenarioId = null, int lineIndex = 0)
        {
            if (_disposed) return false;
            if (IsHigherPriorityBlockedNow(out string blockReason))
            {
                lock (_gate)
                {
                    _isOpen = false;
                    _phase = BilingualTheaterSessionPhase.Yielded;
                    _statusMessage = blockReason;
                }
                PublishStateChanged();
                return false;
            }

            _onYieldOtherActivities?.Invoke();
            BilingualTheaterScenario scen = BilingualTheaterCatalog.FindScenario(scenarioId)
                ?? BilingualTheaterCatalog.FindScenario(_persisted.lastScenarioId)
                ?? BilingualTheaterCatalog.Scenarios[0];

            lock (_gate)
            {
                _activeScenario = scen;
                _lineIndex = scen.Lines.Length > 0 ? Math.Clamp(lineIndex, 0, scen.Lines.Length - 1) : 0;
                _isOpen = true;
                _phase = BilingualTheaterSessionPhase.Idle;
                _tailSettleRemainingSec = 0f;
                _peakPlaybackBleedRms01 = 0f;
                _lastScore = null;
                _improvFollowUpLine = string.Empty;
                _persisted.lastScenarioId = scen.ScenarioId;
                _persisted.preferredMode = scen.Mode.ToString();
                _statusMessage = $"{scen.Title} (Turn {_lineIndex + 1}/{scen.Lines.Length})";
                PersistLocked();
            }

            PushHoloChalkIfAllowed();
            PublishStateChanged();
            return true;
        }

        public bool SetMode(BilingualTheaterMode mode)
        {
            BilingualTheaterScenario current;
            lock (_gate) current = _activeScenario;
            if (current != null && current.Mode == mode && _isOpen) return true;
            BilingualTheaterScenario target = BilingualTheaterCatalog.GetDefaultScenario(mode);
            return OpenScenario(target.ScenarioId, 0);
        }

        public bool CycleScenarioInActiveMode()
        {
            BilingualTheaterMode mode;
            string curId;
            lock (_gate)
            {
                mode = _activeScenario != null ? _activeScenario.Mode : BilingualTheaterMode.Roleplay;
                curId = _activeScenario?.ScenarioId ?? string.Empty;
            }
            var matching = new List<BilingualTheaterScenario>(4);
            for (int i = 0; i < BilingualTheaterCatalog.Scenarios.Length; i++)
            {
                if (BilingualTheaterCatalog.Scenarios[i].Mode == mode) matching.Add(BilingualTheaterCatalog.Scenarios[i]);
            }
            if (matching.Count == 0) return false;
            int idx = 0;
            for (int i = 0; i < matching.Count; i++)
            {
                if (string.Equals(matching[i].ScenarioId, curId, StringComparison.OrdinalIgnoreCase))
                {
                    idx = (i + 1) % matching.Count;
                    break;
                }
            }
            return OpenScenario(matching[idx].ScenarioId, 0);
        }

        public bool PlayCurrentLine(bool slowReplay = false)
        {
            if (_disposed) return false;
            if (IsHigherPriorityBlockedNow(out string blockReason))
            {
                YieldForHigherPriority(blockReason);
                return false;
            }

            BilingualTheaterScenario scen;
            BilingualTheaterLine line;
            float speed;
            lock (_gate)
            {
                if (!_isOpen)
                {
                    _isOpen = true;
                    _activeScenario ??= BilingualTheaterCatalog.Scenarios[0];
                }
                scen = _activeScenario;
                line = CurrentLineLocked();
                speed = slowReplay ? BilingualTheaterSolver.MinReplaySpeed : _persisted.replaySpeed;
                _phase = BilingualTheaterSessionPhase.PlayingPrompt;
                _tailSettleRemainingSec = BilingualTheaterSolver.HalfDuplexRoomTailSec;
                _peakPlaybackBleedRms01 = 0f;
                _statusMessage = slowReplay
                    ? $"Slow Replay (0.65x U8 boost): {line.Romaji}"
                    : $"Listening ({speed:0.00}x): {line.Romaji}";
            }

            bool isAsmr = _bridge != null && _bridge.IsAsmrHeadRestActive;
            float boost = SpeechArticulationFrame.ComputeSlowReplayBoostForSpeed(speed, isAsmr);

            // Cross-stop opposing vocal engine before launching TTS or U9 Singing
            if (scen.Mode == BilingualTheaterMode.LyricShadow && !string.IsNullOrEmpty(scen.SingingSongId) && _singingService != null)
            {
                _voiceManager?.Stop();
                _singingService.StartSinging(scen.SingingSongId, syncBackingTrack: false, tempoScale: speed);
            }
            else if (_voiceManager != null)
            {
                if (_singingService != null && (_singingService.IsSinging || _singingService.IsSynthesizing))
                {
                    _singingService.StopSinging("Theater TTS turn");
                }
                VoiceLanguage lang = line.Language == BilingualTurnLanguage.English ? VoiceLanguage.English : VoiceLanguage.Japanese;
                _voiceManager.EnqueueUtterance(
                    text: line.EnText,
                    emotion: line.Emotion,
                    isAmbient: false,
                    spokenJapaneseText: line.JaKanji,
                    flushExisting: true,
                    languageOverride: lang,
                    rateOverride: speed,
                    articulationBoost: boost);
            }

            _bridge?.SetExpression(line.Emotion);
            PushHoloChalkIfAllowed(overrideSpeed: speed);
            PublishStateChanged();
            return true;
        }

        public bool ArmShadowMic()
        {
            if (_disposed) return false;
            if (IsHigherPriorityBlockedNow(out string blockReason))
            {
                YieldForHigherPriority(blockReason);
                return false;
            }

            bool playbackActive = (_voiceManager != null && _voiceManager.IsSpeaking) ||
                                  (_singingService != null && (_singingService.IsSinging || _singingService.IsSynthesizing));
            if (playbackActive)
            {
                _voiceManager?.Stop();
                _singingService?.StopSinging("Half-duplex shadow handoff");
            }

            bool micReady = _fullDuplexVoice == null || _fullDuplexVoice.IsEnabled;
            lock (_gate)
            {
                if (!_isOpen) _isOpen = true;
                // Enforce 180 ms half-duplex room-tail settle guard before arming mic capture
                _phase = playbackActive ? BilingualTheaterSessionPhase.SettlingTail : BilingualTheaterSessionPhase.ListeningShadow;
                _tailSettleRemainingSec = playbackActive ? BilingualTheaterSolver.HalfDuplexRoomTailSec : 0f;
                _listenStartUtcMs = _clock.UtcNowMs;
                _statusMessage = playbackActive
                    ? "Settling room tail (180 ms)..."
                    : (micReady ? "Shadow Mic Armed — Speak the phrase now!" : "Shadow Mic Armed (Enable Full-Duplex Mic in Settings to capture live voice)");
            }

            PushHoloChalkIfAllowed();
            PublishStateChanged();
            return true;
        }

        /// <summary>
        /// Thread-safe STT intercept invoked from <see cref="FullDuplexVoiceService"/> (possibly off Unity's main thread).
        /// Suppresses speaker-bleed transcripts during PlayingPrompt/SettlingTail (never polluting chat history)
        /// and marshals armed shadowing utterances onto Unity's main thread for scoring inside <see cref="Tick"/>.
        /// </summary>
        public bool TryHandleInterceptedShadowUtterance(float[] monoPcm, int sampleRate, string transcript)
        {
            if (_disposed) return false;
            BilingualTheaterSessionPhase curPhase;
            bool open;
            long startMs;
            float bleedRms;
            lock (_gate)
            {
                open = _isOpen;
                curPhase = _phase;
                startMs = _listenStartUtcMs;
                bleedRms = _peakPlaybackBleedRms01;
            }
            if (!open) return false;

            // Drop speaker bleed / early speech during playback or 180 ms settle tail so it NEVER leaks into main chat!
            if (curPhase == BilingualTheaterSessionPhase.PlayingPrompt || curPhase == BilingualTheaterSessionPhase.SettlingTail)
            {
                return true;
            }
            if (curPhase != BilingualTheaterSessionPhase.ListeningShadow) return false;

            float elapsedSec = Math.Max(0.1f, (_clock.UtcNowMs - startMs) / 1000f);
            float[] pcmCopy = monoPcm != null ? (float[])monoPcm.Clone() : null;
            _pendingShadowQueue.Enqueue(new PendingShadowSubmission(pcmCopy, sampleRate, transcript, elapsedSec, bleedRms));
            return true;
        }

        public BilingualShadowingScore SubmitShadowUtterance(
            float[] monoPcm,
            int sampleRate,
            string transcript,
            float observedDurationSec = 0f,
            float playbackBleedRms01 = 0f)
        {
            BilingualTheaterLine line;
            float speed;
            float trackedBleed;
            lock (_gate)
            {
                line = CurrentLineLocked();
                speed = _persisted.replaySpeed;
                trackedBleed = Math.Max(playbackBleedRms01, _peakPlaybackBleedRms01);
                _peakPlaybackBleedRms01 = 0f;
            }

            BilingualShadowingScore score = BilingualTheaterSolver.EvaluateUtterance(
                line, monoPcm, sampleRate, speed, transcript, observedDurationSec, trackedBleed);

            lock (_gate)
            {
                _lastScore = score;
                _phase = BilingualTheaterSessionPhase.Scored;
                UpsertPhraseBestLocked(line.PhraseId, score.OverallScore0100, exportedToFsrs: null);
                _statusMessage = score.EchoRiskDetected
                    ? $"Score {score.OverallScore0100}% (Pitch {score.PitchContourScore0100}% · Time {score.TimingScore0100}%) · {score.EchoAdvisory}"
                    : $"Score {score.OverallScore0100}% (Pitch {score.PitchContourScore0100}% · Time {score.TimingScore0100}%)";
                PersistLocked();
            }

            PushHoloChalkIfAllowed();
            PublishStateChanged();
            return score;
        }

        public bool NextLine()
        {
            BilingualTheaterScenario scen;
            lock (_gate)
            {
                scen = _activeScenario ?? BilingualTheaterCatalog.Scenarios[0];
                if (scen.Lines.Length == 0) return false;
                if (_lineIndex + 1 >= scen.Lines.Length)
                {
                    if (!_persisted.completedScenarioIds.Contains(scen.ScenarioId))
                        _persisted.completedScenarioIds.Add(scen.ScenarioId);
                    _lineIndex = 0;
                    _statusMessage = $"Completed {scen.Title}! Looped to Turn 1.";
                }
                else
                {
                    _lineIndex++;
                    _statusMessage = $"Turn {_lineIndex + 1}/{scen.Lines.Length}: {scen.Lines[_lineIndex].Romaji}";
                }
                _phase = BilingualTheaterSessionPhase.Idle;
                _peakPlaybackBleedRms01 = 0f;
                _lastScore = null;
                _improvFollowUpLine = string.Empty;
                PersistLocked();
            }
            PushHoloChalkIfAllowed();
            PublishStateChanged();
            return true;
        }

        public bool PreviousLine()
        {
            lock (_gate)
            {
                BilingualTheaterScenario scen = _activeScenario ?? BilingualTheaterCatalog.Scenarios[0];
                if (scen.Lines.Length == 0) return false;
                _lineIndex = (_lineIndex - 1 + scen.Lines.Length) % scen.Lines.Length;
                _phase = BilingualTheaterSessionPhase.Idle;
                _peakPlaybackBleedRms01 = 0f;
                _lastScore = null;
                _improvFollowUpLine = string.Empty;
                _statusMessage = $"Turn {_lineIndex + 1}/{scen.Lines.Length}: {scen.Lines[_lineIndex].Romaji}";
            }
            PushHoloChalkIfAllowed();
            PublishStateChanged();
            return true;
        }

        public FsrsCardStateDto ExportCurrentPhraseToFsrs(FsrsRating initialRating = FsrsRating.Hard)
        {
            BilingualTheaterLine line = CurrentLine;
            string cardKey = BilingualTheaterSolver.BuildFsrsCardKey(line.PhraseId);
            if (string.IsNullOrEmpty(cardKey)) return null;

            FsrsCardStateDto card = _ragService?.UpsertExternalFsrsCard(cardKey, initialRating);
            lock (_gate)
            {
                UpsertPhraseBestLocked(line.PhraseId, _lastScore?.OverallScore0100 ?? 0, exportedToFsrs: true);
                _statusMessage = card != null
                    ? $"Saved '{line.PhraseId}' to FSRS ({cardKey}) — auto-syncs to Android!"
                    : $"Queued '{line.PhraseId}' for FSRS drill";
                PersistLocked();
            }
            PublishStateChanged();
            return card;
        }

        public bool DrillNextDueFsrsPhrase()
        {
            if (_ragService == null) return false;
            List<string> keys = _ragService.GetExternalFsrsCardKeys(BilingualTheaterSolver.FsrsKeyPrefix, dueOnly: true);
            if (keys.Count == 0)
            {
                keys = _ragService.GetExternalFsrsCardKeys(BilingualTheaterSolver.FsrsKeyPrefix, dueOnly: false);
            }
            for (int i = 0; i < keys.Count; i++)
            {
                string phraseId = BilingualTheaterSolver.ExtractPhraseIdFromFsrsKey(keys[i]);
                if (BilingualTheaterCatalog.TryFindPhrase(phraseId, out BilingualTheaterScenario scen, out int idx))
                {
                    if (OpenScenario(scen.ScenarioId, idx))
                    {
                        lock (_gate) _statusMessage = $"FSRS Drill: {scen.Lines[idx].Romaji} ({phraseId})";
                        PublishStateChanged();
                        return true;
                    }
                }
            }
            lock (_gate) _statusMessage = "No C9 FSRS phrases exported yet — tap '+ FSRS' on any tricky turn!";
            PublishStateChanged();
            return false;
        }

        public void SetReplaySpeed(float speed)
        {
            float clamped = float.IsFinite(speed) ? Math.Clamp(speed, BilingualTheaterSolver.MinReplaySpeed, BilingualTheaterSolver.MaxReplaySpeed) : 1.0f;
            lock (_gate)
            {
                _persisted.replaySpeed = clamped;
                _statusMessage = clamped < 0.95f
                    ? string.Format(CultureInfo.InvariantCulture, "Slow Replay: {0:0.00}x (Exaggerated U8 Lip-Sync)", clamped)
                    : "Replay Speed: 1.00x (Natural)";
                PersistLocked();
            }
            PushHoloChalkIfAllowed();
            PublishStateChanged();
        }

        public void SetDisplayOptions(bool? showFurigana = null, bool? showRomaji = null, bool? showHoloChalk = null)
        {
            bool chalkEnabled;
            lock (_gate)
            {
                if (showFurigana.HasValue) _persisted.showFurigana = showFurigana.Value;
                if (showRomaji.HasValue) _persisted.showRomaji = showRomaji.Value;
                if (showHoloChalk.HasValue) _persisted.showHoloChalk = showHoloChalk.Value;
                chalkEnabled = _persisted.showHoloChalk;
                PersistLocked();
            }
            if (_isOpen)
            {
                if (chalkEnabled) PushHoloChalkIfAllowed();
                else ClearOwnedHoloChalk();
            }
            PublishStateChanged();
        }

        /// <summary>
        /// Optional sequential Slot-2 LLM improv follow-up line (never wrapped in a Slot-3 lease,
        /// strictly sanitized against TMP tags and F5 LanternGuardrails). Marshals completion back to Unity's main thread.
        /// </summary>
        public async Task<string> RequestImprovFollowUpAsync(string userAttemptText = null, CancellationToken ct = default)
        {
            if (_disposed || IsHigherPriorityBlockedNow(out _)) return string.Empty;
            BilingualTheaterLine line = CurrentLine;
            string safeUser = BilingualTheaterSolver.StripTmpTags(userAttemptText ?? string.Empty, 120);

            CancellationTokenSource linked = null;
            try
            {
                CancellationTokenSource prev;
                lock (_gate)
                {
                    prev = _improvCts;
                    _improvCts = new CancellationTokenSource();
                    linked = CancellationTokenSource.CreateLinkedTokenSource(_improvCts.Token, ct);
                }
                prev?.Cancel();
                prev?.Dispose();

                string generated = null;
                if (_llmProvider != null)
                {
                    DesktopSettingsDto ds = _companionStorage?.LoadDesktopSettings();
                    var req = new LlmChatRequest
                    {
                        BaseUrl = ds != null ? ds.ResolveActiveLlmUrl() : "http://127.0.0.1:1234",
                        BackendKind = ds != null ? ds.ResolveLlmBackendKind() : LlmBackendKind.LmStudio,
                        Model = ds != null ? ds.ResolveActiveChatModel() : string.Empty,
                        SystemPrompt = "You are Shiba Miyuki in a cozy EN-JA language theater practice. Reply in 1 warm encouraging sentence (<= 140 chars) pairing natural Japanese + brief English gloss. Never use HTML/TMP tags.",
                        UserMessage = $"Active phrase: {line.Romaji} ({line.EnText}). Learner said: {(safeUser.Length > 0 ? safeUser : line.Romaji)}",
                        MaxTokens = 96,
                        Temperature = 0.6f,
                        PreferBilingualJapanese = true,
                        PersonaCacheSlotId = "theater",
                        LeaseOwnerTag = "BilingualTheater"
                    };
                    LlmChatResponse res = await _llmProvider.StreamChatAsync(req, null, linked.Token).ConfigureAwait(false);
                    if (res != null && !res.UsedFallback && !string.IsNullOrWhiteSpace(res.CleanText))
                    {
                        generated = res.CleanText;
                    }
                }

                string raw = !string.IsNullOrWhiteSpace(generated)
                    ? generated
                    : $"いいですね！Nice delivery on \"{line.Romaji}\" — ready for the next turn?";
                string clean = BilingualTheaterSolver.StripTmpTags(raw, 160);
                string vetted = LanternGuardrailsSolver.AuditCompanionReply(clean, null).SanitizedReply;
                lock (_gate)
                {
                    _improvFollowUpLine = vetted;
                    _statusMessage = vetted;
                }
                _pendingImprovQueue.Enqueue(vetted);
                return vetted;
            }
            catch (OperationCanceledException)
            {
                return string.Empty;
            }
            catch (Exception)
            {
                string fallback = LanternGuardrailsSolver.AuditCompanionReply(
                    $"Nice work practicing \"{line.Romaji}\"!", null).SanitizedReply;
                lock (_gate) _improvFollowUpLine = fallback;
                _pendingImprovQueue.Enqueue(fallback);
                return fallback;
            }
            finally
            {
                linked?.Dispose();
            }
        }

        public void Tick(float deltaTime)
        {
            if (_disposed) return;
            float dt = Mathf.Clamp(deltaTime, 0f, 0.25f);

            // Drain main-thread marshalled STT shadow submissions and async improv notifications
            int drained = 0;
            while (drained < 4 && _pendingShadowQueue.TryDequeue(out PendingShadowSubmission sub))
            {
                drained++;
                if (IsActive)
                {
                    SubmitShadowUtterance(sub.MonoPcm, sub.SampleRate, sub.Transcript, sub.ObservedDurationSec, sub.BleedRms01);
                }
            }
            while (_pendingImprovQueue.TryDequeue(out _))
            {
                PublishStateChanged();
            }

            if (IsActive && IsHigherPriorityBlockedNow(out string blockReason))
            {
                YieldForHigherPriority(blockReason);
                return;
            }

            bool transitionedToListening = false;
            bool finishedPlayingToTail = false;
            bool isPlaybackStillActive = (_voiceManager != null && _voiceManager.IsSpeaking) ||
                                         (_singingService != null && (_singingService.IsSinging || _singingService.IsSynthesizing));

            lock (_gate)
            {
                if (!_isOpen) return;
                if (_phase == BilingualTheaterSessionPhase.PlayingPrompt && !isPlaybackStillActive)
                {
                    _phase = BilingualTheaterSessionPhase.SettlingTail;
                    _tailSettleRemainingSec = BilingualTheaterSolver.HalfDuplexRoomTailSec;
                    finishedPlayingToTail = true;
                }
                else if (_phase == BilingualTheaterSessionPhase.SettlingTail)
                {
                    _tailSettleRemainingSec -= dt;
                    if (_tailSettleRemainingSec <= 0f)
                    {
                        _tailSettleRemainingSec = 0f;
                        _phase = BilingualTheaterSessionPhase.ListeningShadow;
                        _listenStartUtcMs = _clock.UtcNowMs;
                        _statusMessage = "Shadow Mic Armed — Speak now!";
                        transitionedToListening = true;
                    }
                }
            }

            if (finishedPlayingToTail || transitionedToListening)
            {
                PushHoloChalkIfAllowed();
                PublishStateChanged();
            }
        }

        public void CloseTheater(string reason = null)
        {
            CancellationTokenSource oldCts;
            bool wasOpen;
            lock (_gate)
            {
                wasOpen = _isOpen;
                _isOpen = false;
                _phase = BilingualTheaterSessionPhase.Idle;
                _tailSettleRemainingSec = 0f;
                _peakPlaybackBleedRms01 = 0f;
                oldCts = _improvCts;
                _improvCts = null;
                _statusMessage = string.IsNullOrWhiteSpace(reason) ? "Bilingual Theater Ready" : reason;
            }
            oldCts?.Cancel();
            oldCts?.Dispose();
            if (wasOpen)
            {
                _voiceManager?.Stop();
                _singingService?.StopSinging(reason ?? "Theater closed");
                ClearOwnedHoloChalk();
                PublishStateChanged();
            }
        }

        public void SetDrawerOpen(bool modalOpen)
        {
            if (_holoChalkOwnedByTheater && _bridge != null)
            {
                _bridge.SetHoloChalkDrawerShift(modalOpen);
            }
        }

        private void YieldForHigherPriority(string reason)
        {
            CancellationTokenSource oldCts;
            bool wasOpen;
            lock (_gate)
            {
                wasOpen = _isOpen;
                _isOpen = false;
                _phase = BilingualTheaterSessionPhase.Yielded;
                _tailSettleRemainingSec = 0f;
                _peakPlaybackBleedRms01 = 0f;
                oldCts = _improvCts;
                _improvCts = null;
                _statusMessage = reason ?? "Bilingual Theater yielded";
            }
            oldCts?.Cancel();
            oldCts?.Dispose();
            if (wasOpen)
            {
                _voiceManager?.Stop();
                _singingService?.StopSinging(reason ?? "Theater yielded");
                ClearOwnedHoloChalk();
                PublishStateChanged();
            }
        }

        private bool IsHigherPriorityBlockedNow(out string reason)
        {
            if (_bridge != null && _bridge.IsAsmrHeadRestActive)
            {
                reason = "Bilingual Theater yielded to Option 1 ASMR Head-Rest";
                return true;
            }
            if (_bridge != null && (_bridge.IsGroupDanceActive || (_bridge.DanceController != null && _bridge.DanceController.IsDanceActive)))
            {
                reason = "Bilingual Theater yielded to active Dance performance";
                return true;
            }
            if (_isBlockedByHigherPriority != null && _isBlockedByHigherPriority())
            {
                reason = "Bilingual Theater yielded to Story, Live Concert, Overlay, or DND";
                return true;
            }
            reason = string.Empty;
            return false;
        }

        private void PushHoloChalkIfAllowed(float? overrideSpeed = null)
        {
            if (_bridge == null || IsHigherPriorityBlockedNow(out _)) return;
            BilingualTheaterScenario scen;
            int idx;
            float speed;
            BilingualShadowingScore? score;
            bool showRomaji;
            bool showChalk;
            lock (_gate)
            {
                if (!_isOpen) return;
                scen = _activeScenario ?? BilingualTheaterCatalog.Scenarios[0];
                idx = _lineIndex;
                speed = overrideSpeed ?? _persisted.replaySpeed;
                score = _lastScore;
                showRomaji = _persisted.showRomaji;
                showChalk = _persisted.showHoloChalk;
            }

            if (!showChalk)
            {
                ClearOwnedHoloChalk();
                return;
            }

            HoloChalkBoardRenderData board = BilingualTheaterSolver.BuildHoloChalkRenderData(scen, idx, speed, score, showRomaji);
            if (_bridge.SetHoloChalkBoardState(board))
            {
                _holoChalkOwnedByTheater = true;
            }
        }

        private void ClearOwnedHoloChalk()
        {
            if (_holoChalkOwnedByTheater && _bridge != null)
            {
                _holoChalkOwnedByTheater = false;
                _bridge.SetHoloChalkDrawerShift(false);
                _bridge.ClearHoloChalkBoard();
            }
        }

        private BilingualTheaterLine CurrentLineLocked()
        {
            BilingualTheaterScenario s = _activeScenario ?? BilingualTheaterCatalog.Scenarios[0];
            int idx = s.Lines.Length > 0 ? Math.Clamp(_lineIndex, 0, s.Lines.Length - 1) : 0;
            return s.Lines[idx];
        }

        private void UpsertPhraseBestLocked(string phraseId, int score, bool? exportedToFsrs)
        {
            string safeId = BilingualTheaterSolver.SanitizePhraseId(phraseId);
            if (safeId.Length == 0) return;
            BilingualPhraseBestDto found = null;
            for (int i = 0; i < _persisted.phraseScores.Count; i++)
            {
                if (string.Equals(_persisted.phraseScores[i].phraseId, safeId, StringComparison.OrdinalIgnoreCase))
                {
                    found = _persisted.phraseScores[i];
                    break;
                }
            }
            if (found == null)
            {
                found = new BilingualPhraseBestDto { phraseId = safeId };
                _persisted.phraseScores.Add(found);
            }
            if (score > found.bestOverallScore) found.bestOverallScore = score;
            if (!exportedToFsrs.HasValue) found.attempts++;
            if (exportedToFsrs.HasValue) found.exportedToFsrs = exportedToFsrs.Value;
            found.lastPracticedUtcMs = _clock.UtcNowMs;
        }

        private void PersistLocked()
        {
            _persisted.Sanitize();
            _storage?.SaveBilingualTheaterState(_persisted.Clone());
        }

        private void PublishStateChanged()
        {
            BilingualTheaterSessionPhase phase;
            string sid;
            int idx;
            string msg;
            lock (_gate)
            {
                phase = _phase;
                sid = _activeScenario?.ScenarioId ?? string.Empty;
                idx = _lineIndex;
                msg = _statusMessage;
            }
            _eventBus?.Publish(new BilingualTheaterStateChangedEvent(phase, sid, idx, msg));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int i = 0; i < _busUnsubs.Count; i++) _busUnsubs[i]?.Invoke();
            _busUnsubs.Clear();
            CloseTheater("Disposed");
        }
    }
}

using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;

namespace JoyfulPascal.Desktop.Activities
{
    public readonly struct TriviaAnswerResult
    {
        public readonly int QuestionIndex;
        public readonly bool IsCorrect;
        public readonly string CorrectAnswer;
        public readonly string HintText;
        public readonly string MiyukiFeedback;
        public readonly int CorrectCount;
        public readonly int CurrentStreak;
        public readonly int MaxStreak;
        public readonly bool IsBlitzComplete;
        public readonly int BondXpAwarded;

        public TriviaAnswerResult(
            int questionIndex,
            bool isCorrect,
            string correctAnswer,
            string hintText,
            string miyukiFeedback,
            int correctCount,
            int currentStreak,
            int maxStreak,
            bool isBlitzComplete,
            int bondXpAwarded)
        {
            QuestionIndex = questionIndex;
            IsCorrect = isCorrect;
            CorrectAnswer = correctAnswer ?? string.Empty;
            HintText = hintText ?? string.Empty;
            MiyukiFeedback = miyukiFeedback ?? string.Empty;
            CorrectCount = correctCount;
            CurrentStreak = currentStreak;
            MaxStreak = maxStreak;
            IsBlitzComplete = isBlitzComplete;
            BondXpAwarded = bondXpAwarded;
        }
    }

    /// <summary>
    /// 45-90s 5-question RAG Study Trivia / Flashcard Blitz powered directly by
    /// <see cref="LocalRagStudyService"/> (<c>GenerateQuizCard</c>, <c>EvaluateQuizAnswer</c>),
    /// automatically falling back to a curated 12-question cozy/study deck whenever 0 RAG documents
    /// are indexed, with streak cheering, encouraging hints on misses, and Bond XP payout.
    /// </summary>
    public sealed class StudyTriviaActivityService : IDisposable
    {
        public const int QuestionsPerBlitz = 5;
        public const float MinDurationSeconds = 45f;
        public const float MaxDurationSeconds = 90f;
        public const float DefaultDurationSeconds = 60f;

        private readonly struct BuiltInTriviaItem
        {
            public readonly string Topic;
            public readonly string Question;
            public readonly string Answer;
            public readonly string Hint;
            public readonly string[] Options;

            public BuiltInTriviaItem(string topic, string question, string answer, string hint, string[] options)
            {
                Topic = topic;
                Question = question;
                Answer = answer;
                Hint = hint;
                Options = options;
            }
        }

        private static readonly BuiltInTriviaItem[] BuiltInCozyDeck =
        {
            new BuiltInTriviaItem(
                "Study Science",
                "Which active memory technique schedules reviews at increasing intervals to strengthen long-term recall?",
                "Spaced Repetition",
                "Think of flashcards that appear 1 day, 3 days, then 7 days later.",
                new[] { "Spaced Repetition", "Passive Highlighting", "Cramming", "Skim Reading" }),
            new BuiltInTriviaItem(
                "Focus Craft",
                "In the classic Pomodoro technique, how long is one standard deep-focus work interval?",
                "25 minutes",
                "Followed by a refreshing 5-minute tea break!",
                new[] { "10 minutes", "25 minutes", "60 minutes", "90 minutes" }),
            new BuiltInTriviaItem(
                "Computer Science",
                "What is the average time complexity of searching a balanced binary search tree with n nodes?",
                "O(log n)",
                "Each comparison cuts the remaining search space cleanly in half.",
                new[] { "O(1)", "O(log n)", "O(n)", "O(n^2)" }),
            new BuiltInTriviaItem(
                "Japanese Tea",
                "Which finely ground shade-grown Japanese green tea powder is whisked with a bamboo chasen?",
                "Matcha",
                "Miyuki's favorite vibrant green afternoon study treat!",
                new[] { "Matcha", "Hojicha", "Genmaicha", "Mugicha" }),
            new BuiltInTriviaItem(
                "Astronomy",
                "Which planet in our solar system has the largest ring system visible from Earth through a small telescope?",
                "Saturn",
                "Its icy rings shine bright gold in night sky observations.",
                new[] { "Mars", "Venus", "Saturn", "Mercury" }),
            new BuiltInTriviaItem(
                "Music Theory",
                "At 120 BPM (beats per minute), how many milliseconds separate two consecutive quarter-note beats?",
                "500 ms",
                "120 beats per 60 seconds equals exactly 2 beats every second.",
                new[] { "250 ms", "500 ms", "750 ms", "1000 ms" }),
            new BuiltInTriviaItem(
                "Linear Algebra",
                "A non-zero vector that only scales (without changing direction) under a linear transformation is called an:",
                "Eigenvector",
                "Paired with its scalar factor known as an eigenvalue.",
                new[] { "Eigenvector", "Tangent", "Determinant", "Gradient" }),
            new BuiltInTriviaItem(
                "Japanese Culture",
                "What Japanese seasonal word refers to enjoying blooming cherry blossoms under spring trees?",
                "Hanami",
                "Literally 'flower viewing'—often with warm tea and snacks.",
                new[] { "Hanami", "Origami", "Tsukimi", "Ikebana" }),
            new BuiltInTriviaItem(
                "Physics",
                "Which fundamental law of thermodynamics states that total entropy in an isolated system never decreases?",
                "Second Law",
                "It explains why a hot teacup cools naturally to room temperature.",
                new[] { "Zeroth Law", "First Law", "Second Law", "Third Law" }),
            new BuiltInTriviaItem(
                "Cryptography",
                "Which authenticated symmetric encryption mode pairs AES confidentiality with a built-in integrity tag?",
                "AES-GCM",
                "Used in our local LAN QR Sync to protect companion backups!",
                new[] { "AES-ECB", "AES-GCM", "ROT13", "MD5" }),
            new BuiltInTriviaItem(
                "3D Graphics",
                "In Physically Based Rendering (PBR), which value describes how shiny or micro-faceted a surface appears?",
                "Roughness",
                "Lower roughness produces sharper specular reflections.",
                new[] { "Roughness", "UV Padding", "Mip Bias", "Backface Cull" }),
            new BuiltInTriviaItem(
                "Biology",
                "Which cellular organelle generates most of a cell's chemical energy in the form of ATP?",
                "Mitochondria",
                "Famous across every biology flashcard deck as the powerhouse of the cell!",
                new[] { "Ribosome", "Mitochondria", "Golgi Apparatus", "Lysosome" })
        };

        public static int BuiltInDeckCount => BuiltInCozyDeck.Length;

        private readonly LocalRagStudyService _ragService;
        private readonly MiyukiUnityBridge _bridge;
        private readonly CompanionBondAndRoutineService _bondService;
        private readonly CompanionEventBus _eventBus;

        private readonly List<(RagQuizCardDto Card, bool FromRag)> _blitzCards = new List<(RagQuizCardDto, bool)>(QuestionsPerBlitz);
        private bool _isActive;
        private bool _isComplete;
        private bool _usedOfflineFallbackDeck;
        private int _currentQuestionIndex;
        private int _correctCount;
        private int _answeredCount;
        private int _currentStreak;
        private int _maxStreak;
        private int _deckCursor;
        private int _lastBondXpAwarded;
        private float _remainingSeconds;
        private string _lastFeedbackText = "Start a 5-question Study Trivia Blitz!";
        private bool? _lastAnswerCorrect;
        private bool _disposed;

        public event Action<TriviaAnswerResult> OnQuestionAnswered;
        public event Action<TriviaAnswerResult> OnBlitzCompleted;
        public event Action OnStateChanged;

        public bool IsActive => _isActive;
        public bool IsComplete => _isComplete;
        public bool UsedOfflineFallbackDeck => _usedOfflineFallbackDeck;
        public int CurrentQuestionIndex => _currentQuestionIndex;
        public int TotalQuestions => _blitzCards.Count > 0 ? _blitzCards.Count : QuestionsPerBlitz;
        public int CorrectCount => _correctCount;
        public int AnsweredCount => _answeredCount;
        public int CurrentStreak => _currentStreak;
        public int MaxStreak => _maxStreak;
        public int LastBondXpAwarded => _lastBondXpAwarded;
        public float RemainingSeconds => _remainingSeconds;
        public string LastFeedbackText => _lastFeedbackText;
        public bool? LastAnswerCorrect => _lastAnswerCorrect;
        public RagQuizCardDto CurrentCard =>
            _isActive && !_isComplete && _currentQuestionIndex >= 0 && _currentQuestionIndex < _blitzCards.Count
                ? _blitzCards[_currentQuestionIndex].Card
                : null;

        public StudyTriviaActivityService(
            LocalRagStudyService ragService = null,
            MiyukiUnityBridge bridge = null,
            CompanionBondAndRoutineService bondService = null,
            CompanionEventBus eventBus = null)
        {
            _ragService = ragService;
            _bridge = bridge;
            _bondService = bondService;
            _eventBus = eventBus;
        }

        private Func<bool> _higherPriorityBlockedCheck;
        private Action _onBeforeStartActivity;

        public void BindPriorityArbitration(Func<bool> higherPriorityBlockedCheck, Action onBeforeStartActivity)
        {
            _higherPriorityBlockedCheck = higherPriorityBlockedCheck;
            _onBeforeStartActivity = onBeforeStartActivity;
        }

        private bool IsBlockedByHigherPriority()
        {
            if (_higherPriorityBlockedCheck != null && _higherPriorityBlockedCheck()) return true;
            return _bridge != null &&
                   (_bridge.IsAsmrHeadRestActive ||
                    _bridge.IsDesktopOverlayMode ||
                    _bridge.IsRhythmCheerActive ||
                    (_bridge.DanceController != null && _bridge.DanceController.IsDanceActive) ||
                    _bridge.IsGroupDanceActive);
        }

        public bool StartBlitz(float durationSeconds = DefaultDurationSeconds, string docIdFilter = null)
        {
            if (_disposed) return false;
            if (IsBlockedByHigherPriority())
            {
                StopBlitz();
                return false;
            }
            _onBeforeStartActivity?.Invoke();
            _bridge?.YieldLowerPriorityInteractiveStates(
                cancelRoomNav: true,
                releaseProp: true,
                clearToy: true,
                clearTactile: true,
                clearHandSign: true,
                stopRhythmCheer: false);
            _blitzCards.Clear();
            _isActive = true;
            _isComplete = false;
            _currentQuestionIndex = 0;
            _correctCount = 0;
            _answeredCount = 0;
            _currentStreak = 0;
            _maxStreak = 0;
            _lastBondXpAwarded = 0;
            _lastAnswerCorrect = null;
            _remainingSeconds = Mathf.Clamp(float.IsFinite(durationSeconds) ? durationSeconds : DefaultDurationSeconds, MinDurationSeconds, MaxDurationSeconds);

            int ragGenerated = 0;
            if (_ragService != null)
            {
                _ragService.ResetQuizCursor();
                var seenQuestions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenChunks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int maxAttempts = QuestionsPerBlitz * 3;
                for (int i = 0; i < maxAttempts && _blitzCards.Count < QuestionsPerBlitz; i++)
                {
                    RagQuizCardDto card = _ragService.GenerateQuizCard(docIdFilter);
                    if (card == null) break;
                    string chunkKey = !string.IsNullOrWhiteSpace(card.chunkId) ? card.chunkId.Trim() : card.cardId;
                    if (!seenChunks.Add(chunkKey))
                    {
                        break;
                    }
                    string dedupKey = string.IsNullOrWhiteSpace(card.question) ? chunkKey : card.question.Trim();
                    if (!seenQuestions.Add(dedupKey))
                    {
                        continue;
                    }
                    _blitzCards.Add((card, true));
                    ragGenerated++;
                }
            }

            _usedOfflineFallbackDeck = ragGenerated == 0;
            int fallbackNeeded = QuestionsPerBlitz - _blitzCards.Count;
            for (int i = 0; i < fallbackNeeded; i++)
            {
                BuiltInTriviaItem item = BuiltInCozyDeck[(_deckCursor + i) % BuiltInCozyDeck.Length];
                _blitzCards.Add((ToRagQuizCardDto(item, i), false));
            }
            _deckCursor = (_deckCursor + Math.Max(1, fallbackNeeded)) % BuiltInCozyDeck.Length;

            _lastFeedbackText = _usedOfflineFallbackDeck
                ? "Cozy Study Deck ready! Let's ace these 5 questions together!"
                : "Your Study Vault is loaded! Let's run a 5-question Trivia Blitz!";

            if (_bridge != null && !_bridge.IsAsmrHeadRestActive)
            {
                _bridge.TransitionExpression("happy", 0.16f);
            }

            OnStateChanged?.Invoke();
            return true;
        }

        public TriviaAnswerResult SubmitAnswer(string selectedOption)
        {
            if (_disposed || !_isActive || _isComplete || _currentQuestionIndex >= _blitzCards.Count)
            {
                return default;
            }

            var entry = _blitzCards[_currentQuestionIndex];
            RagQuizCardDto card = entry.Card;
            bool correct;
            if (entry.FromRag && _ragService != null)
            {
                correct = _ragService.EvaluateQuizAnswer(card, selectedOption);
            }
            else
            {
                correct = !string.IsNullOrWhiteSpace(selectedOption) &&
                          string.Equals(selectedOption.Trim(), card.answer.Trim(), StringComparison.OrdinalIgnoreCase);
            }

            int answeredIdx = _currentQuestionIndex;
            _answeredCount++;
            _lastAnswerCorrect = correct;

            string feedback;
            string emotion;
            string gesture;

            if (correct)
            {
                _correctCount++;
                _currentStreak++;
                if (_currentStreak > _maxStreak) _maxStreak = _currentStreak;

                emotion = "happy";
                gesture = _currentStreak >= 2 ? "Cheer" : "Nod";
                feedback = _currentStreak >= 3
                    ? $"Amazing {_currentStreak}x streak! \"{card.answer}\" is spot on!"
                    : (_currentStreak == 2
                        ? $"Nice 2x streak! You nailed \"{card.answer}\"!"
                        : $"Correct! \"{card.answer}\"—great focus!");
            }
            else
            {
                _currentStreak = 0;
                emotion = "relaxed";
                gesture = "Think";
                feedback = $"Close! Answer: {card.answer}. Hint: {card.hint}";
            }

            _currentQuestionIndex++;
            bool complete = _currentQuestionIndex >= _blitzCards.Count;
            int xpAwarded = 0;
            if (complete)
            {
                _isComplete = true;
                xpAwarded = AwardBlitzBondXp();
                feedback = $"{feedback}  •  Blitz Complete: {_correctCount}/{TotalQuestions} (+{xpAwarded} Bond XP!)";
            }

            _lastFeedbackText = feedback;

            if (_bridge != null && !_bridge.IsAsmrHeadRestActive)
            {
                _bridge.TransitionExpression(emotion, 0.16f);
                _bridge.SetGesture(gesture, complete ? 3.0f : 2.2f);
            }

            _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                feedback,
                emotion,
                gesture,
                speakVoice: false,
                isAmbient: true));

            var result = new TriviaAnswerResult(
                answeredIdx,
                correct,
                card.answer,
                card.hint,
                feedback,
                _correctCount,
                _currentStreak,
                _maxStreak,
                complete,
                xpAwarded);

            OnQuestionAnswered?.Invoke(result);
            if (complete) OnBlitzCompleted?.Invoke(result);
            OnStateChanged?.Invoke();
            return result;
        }

        public void Tick(float dt)
        {
            if (_disposed || !_isActive || _isComplete) return;
            if (IsBlockedByHigherPriority())
            {
                StopBlitz();
                return;
            }
            float safeDt = Mathf.Clamp(dt, 0f, 0.25f);
            _remainingSeconds = Mathf.Max(0f, _remainingSeconds - safeDt);
            if (_remainingSeconds <= 0f)
            {
                _isComplete = true;
                int xpAwarded = _answeredCount > 0 ? AwardBlitzBondXp() : 0;
                string xpSuffix = xpAwarded > 0 ? $" (+{xpAwarded} Bond XP)" : string.Empty;
                _lastFeedbackText = $"Time's up! Score: {_correctCount}/{TotalQuestions}{xpSuffix}";
                var timeoutResult = new TriviaAnswerResult(
                    _currentQuestionIndex,
                    false,
                    string.Empty,
                    string.Empty,
                    _lastFeedbackText,
                    _correctCount,
                    _currentStreak,
                    _maxStreak,
                    isBlitzComplete: true,
                    xpAwarded);
                OnBlitzCompleted?.Invoke(timeoutResult);
                OnStateChanged?.Invoke();
            }
        }

        public void StopBlitz()
        {
            _isActive = false;
            _isComplete = false;
            OnStateChanged?.Invoke();
        }

        private int AwardBlitzBondXp()
        {
            int xp = Mathf.Clamp(12 + _correctCount * 4 + (_maxStreak >= 3 ? 5 : 0), 12, 37);
            _lastBondXpAwarded = xp;
            _bondService?.RecordInteraction("study_trivia_blitz", xpOverride: xp, persistImmediately: true);
            return xp;
        }

        private static RagQuizCardDto ToRagQuizCardDto(BuiltInTriviaItem item, int index)
        {
            var opts = new List<string>(item.Options.Length);
            for (int i = 0; i < item.Options.Length; i++) opts.Add(item.Options[i]);
            return new RagQuizCardDto
            {
                cardId = $"cozy_deck_{index}_{item.Topic}",
                docId = "built_in_cozy_deck",
                fileName = "Cozy Study Deck",
                sectionHeading = item.Topic,
                question = item.Question,
                answer = item.Answer,
                hint = item.Hint,
                options = opts
            };
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _isActive = false;
            _blitzCards.Clear();
        }
    }
}

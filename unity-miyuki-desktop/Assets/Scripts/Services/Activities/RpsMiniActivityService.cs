using System;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JoyfulPascal.Desktop.Activities
{
    public static class CozyActivityInputHelper
    {
        public static bool WasSpacebarPressedThisFrame()
        {
            Keyboard kb = Keyboard.current;
            return kb != null && kb.spaceKey.wasPressedThisFrame;
        }
    }
    public enum RpsActivityPhase
    {
        Idle = 0,
        WaitingForMove = 1,
        Countdown = 2,
        RoundReveal = 3,
        MatchComplete = 4
    }

    public enum RpsRoundOutcome
    {
        None = 0,
        UserWin = 1,
        MiyukiWin = 2,
        Tie = 3
    }

    public readonly struct RpsRoundResult
    {
        public readonly int RoundNumber;
        public readonly MiyukiHandSignKind UserMove;
        public readonly MiyukiHandSignKind MiyukiMove;
        public readonly RpsRoundOutcome Outcome;
        public readonly int UserWins;
        public readonly int MiyukiWins;
        public readonly int Ties;
        public readonly bool IsMatchComplete;
        public readonly int BondXpAwarded;
        public readonly string ReactionLineEn;
        public readonly string ReactionLineJp;

        public RpsRoundResult(
            int roundNumber,
            MiyukiHandSignKind userMove,
            MiyukiHandSignKind miyukiMove,
            RpsRoundOutcome outcome,
            int userWins,
            int miyukiWins,
            int ties,
            bool isMatchComplete,
            int bondXpAwarded,
            string reactionLineEn,
            string reactionLineJp)
        {
            RoundNumber = roundNumber;
            UserMove = userMove;
            MiyukiMove = miyukiMove;
            Outcome = outcome;
            UserWins = userWins;
            MiyukiWins = miyukiWins;
            Ties = ties;
            IsMatchComplete = isMatchComplete;
            BondXpAwarded = bondXpAwarded;
            ReactionLineEn = reactionLineEn ?? string.Empty;
            ReactionLineJp = reactionLineJp ?? string.Empty;
        }
    }

    /// <summary>
    /// 30-second Best-of-3 Rock-Paper-Scissors desk mini-activity driving Miyuki's animated
    /// "Jan-Ken-Pon!" countdown, anatomical 30-finger <see cref="MiyukiHandPoseLibrary"/> reveals,
    /// expressive win/loss/tie micro-reactions, bilingual speech bubbles, and Bond XP payouts.
    /// </summary>
    public sealed class RpsMiniActivityService : IDisposable
    {
        public const float DefaultMatchDurationSeconds = 30f;
        public const float CountdownDurationSeconds = 1.05f;
        public const int WinsRequired = 2;

        private readonly MiyukiUnityBridge _bridge;
        private readonly CompanionBondAndRoutineService _bondService;
        private readonly CompanionEventBus _eventBus;
        private readonly Func<int, MiyukiHandSignKind> _moveSelector;
        private readonly System.Random _rng = new System.Random(2026);

        private RpsActivityPhase _phase = RpsActivityPhase.Idle;
        private float _remainingSeconds;
        private float _countdownElapsed;
        private int _roundNumber;
        private int _userWins;
        private int _miyukiWins;
        private int _ties;
        private int _lastBondXpAwarded;
        private bool _bondXpPaidForMatch;
        private bool _disposed;

        private MiyukiHandSignKind _pendingUserMove = MiyukiHandSignKind.Neutral;
        private MiyukiHandSignKind? _pendingForcedMiyukiMove;
        private MiyukiHandSignKind _lastUserMove = MiyukiHandSignKind.Neutral;
        private MiyukiHandSignKind _lastMiyukiMove = MiyukiHandSignKind.Neutral;
        private RpsRoundOutcome _lastOutcome = RpsRoundOutcome.None;
        private string _statusLine = "Ready for a quick Best-of-3 match!";
        private string _lastReactionJp = string.Empty;

        public event Action<RpsRoundResult> OnRoundResolved;
        public event Action<RpsRoundResult> OnMatchCompleted;
        public event Action OnStateChanged;

        public RpsActivityPhase Phase => _phase;
        public bool IsActive => _phase != RpsActivityPhase.Idle;
        public float RemainingSeconds => _remainingSeconds;
        public int RoundNumber => _roundNumber;
        public int UserWins => _userWins;
        public int MiyukiWins => _miyukiWins;
        public int Ties => _ties;
        public MiyukiHandSignKind LastUserMove => _lastUserMove;
        public MiyukiHandSignKind LastMiyukiMove => _lastMiyukiMove;
        public RpsRoundOutcome LastOutcome => _lastOutcome;
        public int LastBondXpAwarded => _lastBondXpAwarded;
        public string StatusLine => _statusLine;
        public string LastReactionJp => _lastReactionJp;

        public RpsMiniActivityService(
            MiyukiUnityBridge bridge = null,
            CompanionBondAndRoutineService bondService = null,
            CompanionEventBus eventBus = null,
            Func<int, MiyukiHandSignKind> moveSelector = null)
        {
            _bridge = bridge;
            _bondService = bondService;
            _eventBus = eventBus;
            _moveSelector = moveSelector;
        }

        public static RpsRoundOutcome EvaluateOutcome(MiyukiHandSignKind userMove, MiyukiHandSignKind miyukiMove)
        {
            if (userMove == MiyukiHandSignKind.Neutral || miyukiMove == MiyukiHandSignKind.Neutral)
            {
                return RpsRoundOutcome.None;
            }
            if (userMove == miyukiMove) return RpsRoundOutcome.Tie;

            bool userWins =
                (userMove == MiyukiHandSignKind.Rock && miyukiMove == MiyukiHandSignKind.Scissors) ||
                (userMove == MiyukiHandSignKind.Paper && miyukiMove == MiyukiHandSignKind.Rock) ||
                (userMove == MiyukiHandSignKind.Scissors && miyukiMove == MiyukiHandSignKind.Paper);
            return userWins ? RpsRoundOutcome.UserWin : RpsRoundOutcome.MiyukiWin;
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

        public bool StartMatch(float durationSeconds = DefaultMatchDurationSeconds)
        {
            if (_disposed) return false;
            if (IsBlockedByHigherPriority())
            {
                _statusLine = (_bridge != null && _bridge.IsAsmrHeadRestActive)
                    ? "Paused during ASMR Head-Rest."
                    : "Paused during higher-priority mode.";
                OnStateChanged?.Invoke();
                return false;
            }
            _onBeforeStartActivity?.Invoke();

            _phase = RpsActivityPhase.WaitingForMove;
            _remainingSeconds = Mathf.Clamp(float.IsFinite(durationSeconds) ? durationSeconds : DefaultMatchDurationSeconds, 15f, 90f);
            _countdownElapsed = 0f;
            _roundNumber = 0;
            _userWins = 0;
            _miyukiWins = 0;
            _ties = 0;
            _lastBondXpAwarded = 0;
            _bondXpPaidForMatch = false;
            _pendingUserMove = MiyukiHandSignKind.Neutral;
            _pendingForcedMiyukiMove = null;
            _lastUserMove = MiyukiHandSignKind.Neutral;
            _lastMiyukiMove = MiyukiHandSignKind.Neutral;
            _lastOutcome = RpsRoundOutcome.None;
            _statusLine = "Jan-Ken-Pon! Pick Rock, Paper, or Scissors!";
            _lastReactionJp = "じゃんけん、勝負しましょう！";

            _bridge?.YieldLowerPriorityInteractiveStates(
                cancelRoomNav: true,
                releaseProp: true,
                clearToy: true,
                clearTactile: true,
                clearHandSign: true,
                stopRhythmCheer: false);
            _bridge?.SetExpression("happy");
            OnStateChanged?.Invoke();
            return true;
        }

        public RpsRoundResult PlayChoice(
            MiyukiHandSignKind userChoice,
            MiyukiHandSignKind? forcedMiyukiChoice = null,
            bool skipCountdown = false)
        {
            if (_disposed || userChoice == MiyukiHandSignKind.Neutral)
            {
                return default;
            }
            if (IsBlockedByHigherPriority())
            {
                CancelMatch();
                return default;
            }

            if (_phase == RpsActivityPhase.Idle || _phase == RpsActivityPhase.MatchComplete)
            {
                StartMatch();
            }

            _pendingUserMove = userChoice;
            _pendingForcedMiyukiMove = forcedMiyukiChoice;

            if (skipCountdown)
            {
                return ResolvePendingRound();
            }

            _phase = RpsActivityPhase.Countdown;
            _countdownElapsed = 0f;
            _statusLine = "Jan... Ken...";
            _lastReactionJp = "じゃん…けん…";
            _bridge?.SetExpression("happy");
            _bridge?.SetPresentedHandSign(MiyukiHandSignKind.Rock, useLeftHand: false, bouncePhase01: 0.1f, holdSeconds: 2.0f);
            OnStateChanged?.Invoke();
            return default;
        }

        public void Tick(float dt)
        {
            if (_disposed || _phase == RpsActivityPhase.Idle || _phase == RpsActivityPhase.MatchComplete)
            {
                return;
            }

            if (IsBlockedByHigherPriority())
            {
                CancelMatch();
                return;
            }

            float safeDt = Mathf.Clamp(dt, 0f, 0.25f);
            _remainingSeconds = Mathf.Max(0f, _remainingSeconds - safeDt);

            if (_phase == RpsActivityPhase.Countdown)
            {
                _countdownElapsed += safeDt;
                float u = Mathf.Clamp01(_countdownElapsed / CountdownDurationSeconds);
                if (u < 0.45f) _statusLine = "Jan...";
                else if (u < 0.85f) _statusLine = "Jan... Ken...";
                else _statusLine = "Jan... Ken... PON!";

                _bridge?.SetPresentedHandSign(
                    MiyukiHandSignKind.Rock,
                    useLeftHand: false,
                    bouncePhase01: u * 2.0f,
                    holdSeconds: 2.0f);

                if (_countdownElapsed >= CountdownDurationSeconds)
                {
                    ResolvePendingRound();
                    return;
                }
            }

            if (_remainingSeconds <= 0f)
            {
                FinishMatchByTimeout();
            }
        }

        public void CancelMatch()
        {
            _phase = RpsActivityPhase.Idle;
            _remainingSeconds = 0f;
            _countdownElapsed = 0f;
            _pendingUserMove = MiyukiHandSignKind.Neutral;
            _pendingForcedMiyukiMove = null;
            _bridge?.ClearPresentedHandSign(immediate: false);
            OnStateChanged?.Invoke();
        }

        private RpsRoundResult ResolvePendingRound()
        {
            _roundNumber++;
            MiyukiHandSignKind userMove = _pendingUserMove;
            MiyukiHandSignKind miyukiMove = _pendingForcedMiyukiMove ?? PickMiyukiMove(_roundNumber);
            RpsRoundOutcome outcome = EvaluateOutcome(userMove, miyukiMove);

            _lastUserMove = userMove;
            _lastMiyukiMove = miyukiMove;
            _lastOutcome = outcome;

            if (outcome == RpsRoundOutcome.UserWin) _userWins++;
            else if (outcome == RpsRoundOutcome.MiyukiWin) _miyukiWins++;
            else if (outcome == RpsRoundOutcome.Tie) _ties++;

            bool matchDone = _userWins >= WinsRequired || _miyukiWins >= WinsRequired;
            int xpAwarded = 0;

            BuildReactionCopy(outcome, userMove, miyukiMove, matchDone, out string enLine, out string jpLine, out string emotion, out TactileFacialOverlay facial);
            _statusLine = enLine;
            _lastReactionJp = jpLine;

            if (matchDone && !_bondXpPaidForMatch)
            {
                xpAwarded = AwardMatchBondXp();
            }

            _phase = matchDone ? RpsActivityPhase.MatchComplete : RpsActivityPhase.RoundReveal;

            if (_bridge != null && !_bridge.IsAsmrHeadRestActive)
            {
                _bridge.TransitionExpression(emotion, 0.14f);
                _bridge.SetPresentedHandSign(
                    miyukiMove,
                    useLeftHand: false,
                    bouncePhase01: 0f,
                    holdSeconds: matchDone ? 5.0f : 4.2f,
                    facialOverlay: facial,
                    immediate: false);
            }

            _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                enLine,
                emotion,
                "Idle",
                speakVoice: false,
                isAmbient: true,
                spokenJapaneseText: jpLine));

            var result = new RpsRoundResult(
                _roundNumber,
                userMove,
                miyukiMove,
                outcome,
                _userWins,
                _miyukiWins,
                _ties,
                matchDone,
                xpAwarded,
                enLine,
                jpLine);

            OnRoundResolved?.Invoke(result);
            if (matchDone) OnMatchCompleted?.Invoke(result);
            OnStateChanged?.Invoke();
            return result;
        }

        private void FinishMatchByTimeout()
        {
            if (_phase == RpsActivityPhase.Countdown)
            {
                _bridge?.ClearPresentedHandSign(immediate: false);
            }
            int xpAwarded = (_roundNumber > 0 && !_bondXpPaidForMatch) ? AwardMatchBondXp() : 0;
            string xpSuffix = xpAwarded > 0 ? $" (+{xpAwarded} Bond XP)" : string.Empty;
            _phase = RpsActivityPhase.MatchComplete;
            _statusLine = _userWins > _miyukiWins
                ? $"Time's up! You win {_userWins}-{_miyukiWins}!{xpSuffix}"
                : (_miyukiWins > _userWins
                    ? $"Time's up! Hehe, I take the round {_miyukiWins}-{_userWins}!{xpSuffix}"
                    : $"Time's up! Tied {_userWins}-{_miyukiWins}!{xpSuffix}");

            var summary = new RpsRoundResult(
                _roundNumber,
                _lastUserMove,
                _lastMiyukiMove,
                _lastOutcome,
                _userWins,
                _miyukiWins,
                _ties,
                isMatchComplete: true,
                xpAwarded,
                _statusLine,
                _lastReactionJp);

            OnMatchCompleted?.Invoke(summary);
            OnStateChanged?.Invoke();
        }

        private int AwardMatchBondXp()
        {
            _bondXpPaidForMatch = true;
            int xp = 16 + (_userWins >= WinsRequired ? 6 : (_miyukiWins >= WinsRequired ? 8 : 4));
            _lastBondXpAwarded = xp;
            _bondService?.RecordInteraction("rps_activity", xpOverride: xp, persistImmediately: true);
            return xp;
        }

        private MiyukiHandSignKind PickMiyukiMove(int roundIndex)
        {
            if (_moveSelector != null)
            {
                MiyukiHandSignKind picked = _moveSelector(roundIndex);
                if (picked != MiyukiHandSignKind.Neutral) return picked;
            }
            return (MiyukiHandSignKind)_rng.Next(1, 4);
        }

        private static void BuildReactionCopy(
            RpsRoundOutcome outcome,
            MiyukiHandSignKind userMove,
            MiyukiHandSignKind miyukiMove,
            bool matchDone,
            out string enLine,
            out string jpLine,
            out string emotion,
            out TactileFacialOverlay facial)
        {
            string mName = MiyukiHandPoseLibrary.ToDisplayName(miyukiMove);
            string uName = MiyukiHandPoseLibrary.ToDisplayName(userMove);

            switch (outcome)
            {
                case RpsRoundOutcome.MiyukiWin:
                    emotion = "happy";
                    facial = new TactileFacialOverlay(cheekBlush: 0.34f, curiousPout: 0f, softCatSmile: 0.84f, surprisedBoost: 0f, happyBoost: 0.72f);
                    enLine = matchDone
                        ? $"Hehe, checkmate! My {mName} beats your {uName}—I win the match!"
                        : $"Hehe, gotcha! My {mName} beats your {uName}!";
                    jpLine = matchDone
                        ? "ふふっ、わたしの勝ちです！とっても楽しかったですよ♪"
                        : "ふふっ、読み通りです！わたしの勝ちですね♪";
                    break;

                case RpsRoundOutcome.UserWin:
                    emotion = "relaxed";
                    facial = new TactileFacialOverlay(cheekBlush: 0.88f, curiousPout: 0.86f, softCatSmile: 0.10f, surprisedBoost: 0.15f, happyBoost: 0f);
                    enLine = matchDone
                        ? $"Muu... your {uName} beat my {mName}! You win—rematch next time!"
                        : $"Muu... you read my {mName}! I won't lose the next one!";
                    jpLine = matchDone
                        ? "むぅ…参りました！次は絶対負けませんからね！"
                        : "むぅ…やられました！次は負けませんよっ！";
                    break;

                default:
                    emotion = "surprised";
                    facial = new TactileFacialOverlay(cheekBlush: 0.42f, curiousPout: 0f, softCatSmile: 0.62f, surprisedBoost: 0.68f, happyBoost: 0.45f);
                    enLine = $"Aiko desho! We both picked {mName}—great minds think alike!";
                    jpLine = "あいこでしょ！気が合いますね、ふふっ♪";
                    break;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CancelMatch();
        }
    }
}

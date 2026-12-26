using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;

namespace JoyfulPascal.Desktop.Activities
{
    public sealed class DoodleStroke
    {
        public readonly List<Vector2> NormalizedPoints = new List<Vector2>(32);
        public Color32 Color;
        public int BrushRadiusPx;

        public DoodleStroke(Color32 color, int brushRadiusPx)
        {
            Color = color;
            BrushRadiusPx = Mathf.Clamp(brushRadiusPx, 1, 14);
        }
    }

    public readonly struct DoodleStrokeFeatures
    {
        public readonly int StrokeCount;
        public readonly int ClosedLoopCount;
        public readonly float AspectRatio;
        public readonly float BoundingCoverage;
        public readonly float HorizontalSymmetry01;
        public readonly float StrictHorizontalSymmetry01;
        public readonly float VerticalSymmetry01;
        public readonly float UpperHalfMass01;
        public readonly int SharpCornerCount;
        public readonly int DiagonalPeakCount;
        public readonly float TopDoubleLobeScore01;
        public readonly int RadialSpokeCount;
        public readonly float BottomStemScore01;
        public readonly float BottomWidthFraction01;
        public readonly float CenterOfMassShiftX;
        public readonly bool HasIsolatedVerticalStem;
        public readonly bool HasPointedTopApex;
        public readonly bool HasFlatOpenTop;

        public DoodleStrokeFeatures(
            int strokeCount,
            int closedLoopCount,
            float aspectRatio,
            float boundingCoverage,
            float horizontalSymmetry01,
            float strictHorizontalSymmetry01,
            float verticalSymmetry01,
            float upperHalfMass01,
            int sharpCornerCount,
            int diagonalPeakCount,
            float topDoubleLobeScore01,
            int radialSpokeCount,
            float bottomStemScore01,
            float bottomWidthFraction01,
            float centerOfMassShiftX,
            bool hasIsolatedVerticalStem,
            bool hasPointedTopApex,
            bool hasFlatOpenTop)
        {
            StrokeCount = strokeCount;
            ClosedLoopCount = closedLoopCount;
            AspectRatio = aspectRatio;
            BoundingCoverage = boundingCoverage;
            HorizontalSymmetry01 = horizontalSymmetry01;
            StrictHorizontalSymmetry01 = strictHorizontalSymmetry01;
            VerticalSymmetry01 = verticalSymmetry01;
            UpperHalfMass01 = upperHalfMass01;
            SharpCornerCount = sharpCornerCount;
            DiagonalPeakCount = diagonalPeakCount;
            TopDoubleLobeScore01 = topDoubleLobeScore01;
            RadialSpokeCount = radialSpokeCount;
            BottomStemScore01 = bottomStemScore01;
            BottomWidthFraction01 = bottomWidthFraction01;
            CenterOfMassShiftX = centerOfMassShiftX;
            HasIsolatedVerticalStem = hasIsolatedVerticalStem;
            HasPointedTopApex = hasPointedTopApex;
            HasFlatOpenTop = hasFlatOpenTop;
        }
    }

    public readonly struct DoodleGuessResult
    {
        public readonly string GuessedLabel;
        public readonly string SpokenLine;
        public readonly float Confidence01;
        public readonly bool UsedLiveVlm;
        public readonly bool RejectedNonLoopbackUrl;
        public readonly bool MatchedPrompt;
        public readonly int BondXpAwarded;

        public DoodleGuessResult(
            string guessedLabel,
            string spokenLine,
            float confidence01,
            bool usedLiveVlm,
            bool rejectedNonLoopbackUrl,
            bool matchedPrompt,
            int bondXpAwarded)
        {
            GuessedLabel = guessedLabel ?? string.Empty;
            SpokenLine = spokenLine ?? string.Empty;
            Confidence01 = Mathf.Clamp01(confidence01);
            UsedLiveVlm = usedLiveVlm;
            RejectedNonLoopbackUrl = rejectedNonLoopbackUrl;
            MatchedPrompt = matchedPrompt;
            BondXpAwarded = bondXpAwarded;
        }
    }

    /// <summary>
    /// 30-60s Pictionary / Doodle Guess mini-activity using a strictly IN-MEMORY 320x240 Texture2D
    /// and Color32[] buffer (ZERO disk writes ever). Streams RAM-encoded PNG frames (Base64) over
    /// the loopback-validated local Vision LLM pipeline every ~3.5s while drawing (debounced single-flight),
    /// rejecting any non-loopback endpoint, and falls back deterministically to a geometric stroke-feature
    /// classifier covering Cat, Star, Heart, House, Sun, Tree, Cup, and Umbrella.
    /// </summary>
    public sealed class DoodleGuessActivityService : IDisposable
    {
        public const int CanvasWidth = 320;
        public const int CanvasHeight = 240;
        public const float MinSessionDurationSeconds = 30f;
        public const float MaxSessionDurationSeconds = 60f;
        public const float DefaultSessionDurationSeconds = 60f;
        public const float AutoGuessIntervalSeconds = 3.5f;

        public static readonly string[] CozyPrompts =
        {
            "Cat", "Star", "Heart", "House", "Sun", "Tree", "Cup", "Umbrella"
        };

        private static readonly Color32 PaperBackgroundColor = new Color32(246, 249, 255, 255);

        private readonly ICompanionStorage _storage;
        private readonly ILlmProvider _llmProvider;
        private readonly MiyukiUnityBridge _bridge;
        private readonly CompanionBondAndRoutineService _bondService;
        private readonly CompanionEventBus _eventBus;

        private readonly List<DoodleStroke> _strokes = new List<DoodleStroke>(32);
        private Color32[] _pixelBuffer;
        private Texture2D _canvasTexture;
        private DoodleStroke _activeStroke;

        private CancellationTokenSource _activeGuessCts;
        private bool _isActive;
        private bool _isGuessInFlight;
        private bool _hasPendingChanges;
        private bool _currentPromptSolved;
        private float _remainingSeconds;
        private float _guessCooldownSec;
        private int _promptCursor;
        private string _targetPrompt = "Cat";
        private string _lastGuessLabel = string.Empty;
        private string _lastGuessLine = "Draw a cozy doodle and I'll guess it!";
        private string _lastGuessSource = "Offline Heuristic";
        private int _solvedCount;
        private int _totalBondXpEarned;
        private int _rejectedNonLoopbackCount;
        private string _vlmUrlOverrideForTests;
        private bool _disposed;

        public event Action<DoodleGuessResult> OnGuessEvaluated;
        public event Action OnCanvasUpdated;
        public event Action OnStateChanged;

        public Texture2D CanvasTexture => EnsureCanvasTexture();
        public IReadOnlyList<DoodleStroke> Strokes => _strokes;
        public bool IsActive => _isActive;
        public bool IsGuessInFlight => _isGuessInFlight;
        public bool CurrentPromptSolved => _currentPromptSolved;
        public float RemainingSeconds => _remainingSeconds;
        public string TargetPrompt => _targetPrompt;
        public string LastGuessLabel => _lastGuessLabel;
        public string LastGuessLine => _lastGuessLine;
        public string LastGuessSource => _lastGuessSource;
        public int SolvedCount => _solvedCount;
        public int TotalBondXpEarned => _totalBondXpEarned;
        public int RejectedNonLoopbackUrlCount => _rejectedNonLoopbackCount;

        public DoodleGuessActivityService(
            ICompanionStorage storage = null,
            ILlmProvider llmProvider = null,
            MiyukiUnityBridge bridge = null,
            CompanionBondAndRoutineService bondService = null,
            CompanionEventBus eventBus = null)
        {
            _storage = storage;
            _llmProvider = llmProvider;
            _bridge = bridge;
            _bondService = bondService;
            _eventBus = eventBus;
        }

        public void SetVlmUrlOverrideForTests(string urlOverride)
        {
            _vlmUrlOverrideForTests = urlOverride;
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

        public void StartSession(string promptOverride = null, float durationSeconds = DefaultSessionDurationSeconds)
        {
            if (_disposed) return;
            if (IsBlockedByHigherPriority())
            {
                StopSession();
                return;
            }
            _onBeforeStartActivity?.Invoke();
            _bridge?.YieldLowerPriorityInteractiveStates(
                cancelRoomNav: true,
                releaseProp: true,
                clearToy: true,
                clearTactile: true,
                clearHandSign: true,
                stopRhythmCheer: false);
            EnsureCanvasTexture();

            _isActive = true;
            _currentPromptSolved = false;
            _remainingSeconds = Mathf.Clamp(float.IsFinite(durationSeconds) ? durationSeconds : DefaultSessionDurationSeconds, MinSessionDurationSeconds, MaxSessionDurationSeconds);
            _guessCooldownSec = AutoGuessIntervalSeconds;
            _hasPendingChanges = false;
            _lastGuessLabel = string.Empty;
            _lastGuessSource = "RAM-Only Ready";

            if (!string.IsNullOrWhiteSpace(promptOverride))
            {
                _targetPrompt = promptOverride.Trim();
            }
            else
            {
                _targetPrompt = CozyPrompts[_promptCursor % CozyPrompts.Length];
                _promptCursor++;
            }

            _lastGuessLine = $"Draw \"{_targetPrompt}\" — I'm watching closely!";
            ClearCanvas(notify: false);
            OnCanvasUpdated?.Invoke();
            OnStateChanged?.Invoke();
        }

        public void StopSession()
        {
            _isActive = false;
            _hasPendingChanges = false;
            _activeStroke = null;
            CancelInFlightGuess();
            OnStateChanged?.Invoke();
        }

        public void NextPrompt()
        {
            StartSession(promptOverride: null, durationSeconds: DefaultSessionDurationSeconds);
        }

        public void BeginStroke(Vector2 normalizedPos, Color32 color, int brushRadiusPx = 4)
        {
            if (_disposed) return;
            EnsureCanvasTexture();
            if (!_isActive) StartSession();

            Vector2 clamped = ClampNorm(normalizedPos);
            _activeStroke = new DoodleStroke(color, brushRadiusPx);
            _activeStroke.NormalizedPoints.Add(clamped);
            _strokes.Add(_activeStroke);

            RasterizeDisc(clamped, color, _activeStroke.BrushRadiusPx);
            UploadCanvasPixels();
            _hasPendingChanges = true;
            OnCanvasUpdated?.Invoke();
        }

        public void ContinueStroke(Vector2 normalizedPos)
        {
            if (_disposed || _activeStroke == null) return;
            Vector2 clamped = ClampNorm(normalizedPos);
            List<Vector2> pts = _activeStroke.NormalizedPoints;
            Vector2 prev = pts.Count > 0 ? pts[pts.Count - 1] : clamped;
            if ((clamped - prev).sqrMagnitude < 1e-6f) return;

            pts.Add(clamped);
            RasterizeSegment(prev, clamped, _activeStroke.Color, _activeStroke.BrushRadiusPx);
            UploadCanvasPixels();
            _hasPendingChanges = true;
            OnCanvasUpdated?.Invoke();
        }

        public void EndStroke()
        {
            _activeStroke = null;
        }

        public bool UndoLastStroke()
        {
            if (_disposed || _strokes.Count == 0) return false;
            _activeStroke = null;
            _strokes.RemoveAt(_strokes.Count - 1);
            RedrawAllStrokesInMemory();
            _hasPendingChanges = _strokes.Count > 0;
            OnCanvasUpdated?.Invoke();
            return true;
        }

        public void ClearCanvas(bool notify = true)
        {
            if (_disposed) return;
            EnsureCanvasTexture();
            _activeStroke = null;
            _strokes.Clear();
            _hasPendingChanges = false;
            FillPaperBackground();
            UploadCanvasPixels();
            if (notify) OnCanvasUpdated?.Invoke();
        }

        /// <summary>
        /// Encodes the in-memory 320x240 Texture2D directly to PNG bytes and Base64 strictly in RAM
        /// (zero file I/O).
        /// </summary>
        public string EncodeCanvasPngBase64InMemory(out int pngByteLength)
        {
            Texture2D tex = EnsureCanvasTexture();
            byte[] pngBytes = ImageConversion.EncodeToPNG(tex);
            pngByteLength = pngBytes != null ? pngBytes.Length : 0;
            return pngBytes != null && pngBytes.Length > 0 ? Convert.ToBase64String(pngBytes) : string.Empty;
        }

        public void Tick(float dt)
        {
            if (_disposed || !_isActive) return;
            if (IsBlockedByHigherPriority())
            {
                StopSession();
                return;
            }

            float safeDt = Mathf.Clamp(dt, 0f, 0.25f);
            _remainingSeconds = Mathf.Max(0f, _remainingSeconds - safeDt);
            if (_remainingSeconds <= 0f)
            {
                _lastGuessLine = $"Time's up for \"{_targetPrompt}\"! Press Next for a fresh doodle prompt.";
                StopSession();
                return;
            }

            if (_hasPendingChanges && !_isGuessInFlight && !_currentPromptSolved)
            {
                _guessCooldownSec -= safeDt;
                if (_guessCooldownSec <= 0f)
                {
                    _guessCooldownSec = AutoGuessIntervalSeconds;
                    _hasPendingChanges = false;
                    RequestGuessNowAsync().SafeFireAndForget("DoodleGuessActivityService.AutoGuess");
                }
            }
        }

        /// <summary>
        /// Evaluates the current in-memory sketch using loopback-validated local Vision LLM when
        /// available, otherwise using the deterministic offline stroke-feature classifier.
        /// </summary>
        public async Task<DoodleGuessResult> RequestGuessNowAsync(CancellationToken externalCt = default)
        {
            if (_disposed) return default;
            if (_strokes.Count == 0)
            {
                var emptyRes = new DoodleGuessResult(string.Empty, "Sketch a few lines first and I'll guess!", 0f, false, false, false, 0);
                _lastGuessLine = emptyRes.SpokenLine;
                OnGuessEvaluated?.Invoke(emptyRes);
                return emptyRes;
            }

            if (_isGuessInFlight)
            {
                return new DoodleGuessResult(_lastGuessLabel, _lastGuessLine, 0.5f, false, false, _currentPromptSolved, 0);
            }

            _isGuessInFlight = true;
            _hasPendingChanges = false;
            _guessCooldownSec = AutoGuessIntervalSeconds;

            CancelInFlightGuess();
            var localCts = externalCt.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(externalCt)
                : new CancellationTokenSource();
            _activeGuessCts = localCts;

            try
            {
                string baseUrl = ResolveActiveVlmUrl();
                bool urlSpecified = !string.IsNullOrWhiteSpace(baseUrl);
                bool isLoopback = urlSpecified && LoopbackUrlValidator.IsValidLoopbackUrl(baseUrl);
                bool rejectedNonLoopback = urlSpecified && !isLoopback;

                if (rejectedNonLoopback)
                {
                    _rejectedNonLoopbackCount++;
                    _lastGuessSource = "Rejected Non-Loopback -> Offline";
                }
                else if (isLoopback && _llmProvider != null)
                {
                    string base64Png = EncodeCanvasPngBase64InMemory(out int pngLen);
                    if (pngLen > 0 && !string.IsNullOrEmpty(base64Png))
                    {
                        DesktopSettingsDto ds = _storage?.LoadDesktopSettings() ?? new DesktopSettingsDto();
                        var req = new LlmChatRequest
                        {
                            BaseUrl = baseUrl.Trim(),
                            BackendKind = ds.ResolveLlmBackendKind(),
                            Model = ds.ResolveActiveChatModel(),
                            SystemPrompt = "You are Shiba Miyuki playing quick Pictionary. Guess what the doodle depicts in ONE short playful sentence naming one clear object (e.g., Cat, Star, Heart, House, Sun, Tree, Cup, Umbrella). Start with [emotion:happy][gesture:Think].",
                            UserMessage = "What am I drawing on this sketch pad?",
                            ImageBase64Jpeg = base64Png,
                            ImageMimeType = "image/png",
                            Temperature = 0.25f,
                            MaxTokens = 64,
                            MaxHistoryTurns = 0,
                            LlmEnabled = true,
                            TimeoutSeconds = 12,
                            PersonaCacheSlotId = "doodle",
                            EnablePromptPrefixCache = false,
                            RequestPriority = VramLeasePriority.Normal,
                            LeaseOwnerTag = "DoodleGuess"
                        };

                        try
                        {
                            LlmChatResponse resp = await _llmProvider.StreamChatAsync(req, null, localCts.Token);
                            if (resp != null && !resp.UsedFallback && !string.IsNullOrWhiteSpace(resp.CleanText))
                            {
                                string vlmLine = resp.CleanText.Trim();
                                string detectedLabel = MatchKnownPromptInText(vlmLine);
                                _lastGuessSource = "RAM-Only • Local VLM";
                                return FinalizeGuess(detectedLabel, vlmLine, 0.90f, usedLiveVlm: true, rejectedNonLoopback: false);
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            return default;
                        }
                        catch (Exception)
                        {
                            // Fall back cleanly to offline geometric stroke-feature heuristic
                        }
                    }
                }

                // Deterministic Offline Geometric Stroke-Feature Heuristic Fallback
                (string label, float conf, string line) offline = ClassifyStrokesOffline(_strokes);
                if (!rejectedNonLoopback)
                {
                    _lastGuessSource = "RAM-Only • Offline Heuristic";
                }
                return FinalizeGuess(offline.label, offline.line, offline.conf, usedLiveVlm: false, rejectedNonLoopback);
            }
            finally
            {
                if (ReferenceEquals(_activeGuessCts, localCts))
                {
                    _activeGuessCts = null;
                }
                localCts.Dispose();
                _isGuessInFlight = false;
            }
        }

        /// <summary>
        /// Allows the player to confirm Miyuki guessed correctly (awarding Bond XP if strokes exist and not yet paid).
        /// </summary>
        public int ConfirmCorrectGuess()
        {
            if (_disposed || _currentPromptSolved || _strokes.Count == 0) return 0;
            int xp = AwardSolvedBondXp();
            _lastGuessLabel = _targetPrompt;
            _lastGuessLine = $"Yay, I got \"{_targetPrompt}\" right!  (+{xp} Bond XP!)";
            if (_bridge != null && !_bridge.IsAsmrHeadRestActive)
            {
                _bridge.TransitionExpression("happy", 0.16f);
                _bridge.SetGesture("Cheer", 2.4f);
            }
            _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                _lastGuessLine,
                "happy",
                "Cheer",
                speakVoice: false,
                isAmbient: true));
            OnStateChanged?.Invoke();
            return xp;
        }

        private DoodleGuessResult FinalizeGuess(
            string guessedLabel,
            string spokenLine,
            float confidence01,
            bool usedLiveVlm,
            bool rejectedNonLoopback)
        {
            string target = string.IsNullOrWhiteSpace(_targetPrompt) ? string.Empty : _targetPrompt.Trim();
            bool matched = target.Length > 0 &&
                           ((!string.IsNullOrWhiteSpace(guessedLabel) &&
                             string.Equals(guessedLabel.Trim(), target, StringComparison.OrdinalIgnoreCase)) ||
                            ContainsWholeWord(spokenLine, target));

            int xpAwarded = 0;
            if (matched && !_currentPromptSolved)
            {
                xpAwarded = AwardSolvedBondXp();
            }

            _lastGuessLabel = guessedLabel;
            _lastGuessLine = (matched && xpAwarded > 0) ? $"{spokenLine}  (+{xpAwarded} Bond XP!)" : spokenLine;

            if (_bridge != null && !_bridge.IsAsmrHeadRestActive)
            {
                _bridge.TransitionExpression(matched ? "happy" : "relaxed", 0.16f);
                _bridge.SetGesture(matched ? "Cheer" : "Think", matched ? 2.6f : 1.8f);
            }

            _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                _lastGuessLine,
                matched ? "happy" : "relaxed",
                matched ? "Cheer" : "Think",
                speakVoice: false,
                isAmbient: true));

            var result = new DoodleGuessResult(
                guessedLabel,
                _lastGuessLine,
                confidence01,
                usedLiveVlm,
                rejectedNonLoopback,
                matched,
                xpAwarded);
            OnGuessEvaluated?.Invoke(result);
            OnStateChanged?.Invoke();
            return result;
        }

        private int AwardSolvedBondXp()
        {
            _currentPromptSolved = true;
            _solvedCount++;
            const int xp = 18;
            _totalBondXpEarned += xp;
            _bondService?.RecordInteraction("doodle_guess", xpOverride: xp, persistImmediately: true);
            return xp;
        }

        // ---------------------------------------------------------------------
        // Deterministic Geometric Stroke-Feature Heuristic Classifier
        // ---------------------------------------------------------------------

        public static DoodleStrokeFeatures ExtractStrokeFeatures(IReadOnlyList<DoodleStroke> strokes)
        {
            if (strokes == null || strokes.Count == 0) return default;

            const float aspectScaleX = CanvasWidth / (float)CanvasHeight;
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            int totalPts = 0;
            int validStrokeCount = 0;
            int closedLoops = 0;
            int sharpCorners = 0;
            int diagonalPeaks = 0;
            Vector2 closedCenter = new Vector2(0.5f, 0.5f);
            float closedRadius = 0f;

            for (int s = 0; s < strokes.Count; s++)
            {
                List<Vector2> rawPts = strokes[s]?.NormalizedPoints;
                if (rawPts == null || rawPts.Count == 0) continue;

                float sMinX = float.MaxValue, sMaxX = float.MinValue, sMinY = float.MaxValue, sMaxY = float.MinValue;
                float pathLen = 0f;
                int sValidCount = 0;
                Vector2 firstValid = Vector2.zero;
                Vector2 prevValid = Vector2.zero;

                for (int i = 0; i < rawPts.Count; i++)
                {
                    Vector2 rp = rawPts[i];
                    if (!float.IsFinite(rp.x) || !float.IsFinite(rp.y)) continue;
                    Vector2 p = new Vector2(Mathf.Clamp01(rp.x), Mathf.Clamp01(rp.y));
                    if (sValidCount == 0) firstValid = p;
                    else
                    {
                        float dx = (p.x - prevValid.x) * aspectScaleX;
                        float dy = p.y - prevValid.y;
                        pathLen += Mathf.Sqrt(dx * dx + dy * dy);
                    }
                    prevValid = p;
                    sValidCount++;
                    totalPts++;
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                    if (p.x < sMinX) sMinX = p.x;
                    if (p.x > sMaxX) sMaxX = p.x;
                    if (p.y < sMinY) sMinY = p.y;
                    if (p.y > sMaxY) sMaxY = p.y;
                }

                if (sValidCount == 0) continue;
                validStrokeCount++;

                float sDiag = Mathf.Sqrt((sMaxX - sMinX) * aspectScaleX * (sMaxX - sMinX) * aspectScaleX + (sMaxY - sMinY) * (sMaxY - sMinY));
                if (sValidCount >= 4 && sDiag > 0.08f && pathLen >= sDiag * 1.85f)
                {
                    float gdx = (firstValid.x - prevValid.x) * aspectScaleX;
                    float gdy = firstValid.y - prevValid.y;
                    float endGap = Mathf.Sqrt(gdx * gdx + gdy * gdy);
                    if (endGap <= sDiag * 0.30f)
                    {
                        closedLoops++;
                        if (sDiag > closedRadius * 2f)
                        {
                            closedCenter = new Vector2(0.5f * (sMinX + sMaxX), 0.5f * (sMinY + sMaxY));
                            closedRadius = sDiag * 0.42f;
                        }
                    }
                }

                int step = Mathf.Max(1, rawPts.Count / 18);
                for (int i = step; i + step < rawPts.Count; i += step)
                {
                    Vector2 a = rawPts[i - step];
                    Vector2 b = rawPts[i];
                    Vector2 c = rawPts[i + step];
                    if (!float.IsFinite(a.x) || !float.IsFinite(b.x) || !float.IsFinite(c.x) ||
                        !float.IsFinite(a.y) || !float.IsFinite(b.y) || !float.IsFinite(c.y)) continue;
                    Vector2 v1 = new Vector2((Mathf.Clamp01(b.x) - Mathf.Clamp01(a.x)) * aspectScaleX, Mathf.Clamp01(b.y) - Mathf.Clamp01(a.y));
                    Vector2 v2 = new Vector2((Mathf.Clamp01(c.x) - Mathf.Clamp01(b.x)) * aspectScaleX, Mathf.Clamp01(c.y) - Mathf.Clamp01(b.y));
                    if (v1.sqrMagnitude < 0.0004f || v2.sqrMagnitude < 0.0004f) continue;
                    float turnDeg = Vector2.Angle(v1, v2);
                    if (turnDeg >= 52f)
                    {
                        sharpCorners++;
                        if (turnDeg >= 95f) diagonalPeaks++;
                    }
                }
            }

            if (totalPts == 0) return default;

            float width = Mathf.Max(0.02f, maxX - minX);
            float height = Mathf.Max(0.02f, maxY - minY);
            float physAspect = (width * aspectScaleX) / height;
            float coverage = Mathf.Clamp01(width * height);

            // Pass 2: Translation-invariant bounding-box-normalized 16x16 segment-rasterized grid
            const int gSize = 16;
            var grid = new bool[gSize, gSize];
            void MarkNorm(float px, float py)
            {
                int gx = Mathf.Clamp((int)(((px - minX) / width) * (gSize - 0.001f)), 0, gSize - 1);
                int gy = Mathf.Clamp((int)(((py - minY) / height) * (gSize - 0.001f)), 0, gSize - 1);
                grid[gx, gy] = true;
            }

            for (int s = 0; s < strokes.Count; s++)
            {
                List<Vector2> pts = strokes[s]?.NormalizedPoints;
                if (pts == null || pts.Count == 0) continue;
                bool hasPrev = false;
                Vector2 prev = Vector2.zero;
                for (int i = 0; i < pts.Count; i++)
                {
                    Vector2 rp = pts[i];
                    if (!float.IsFinite(rp.x) || !float.IsFinite(rp.y)) continue;
                    Vector2 p = new Vector2(Mathf.Clamp01(rp.x), Mathf.Clamp01(rp.y));
                    if (!hasPrev)
                    {
                        MarkNorm(p.x, p.y);
                        prev = p;
                        hasPrev = true;
                        continue;
                    }
                    float drx = (p.x - prev.x) / width;
                    float dry = (p.y - prev.y) / height;
                    int segSteps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(drx * drx + dry * dry) * gSize * 1.5f));
                    for (int k = 1; k <= segSteps; k++)
                    {
                        float t = k / (float)segSteps;
                        MarkNorm(Mathf.Lerp(prev.x, p.x, t), Mathf.Lerp(prev.y, p.y, t));
                    }
                    prev = p;
                }
            }

            int occupied = 0, symX = 0, strictSymX = 0, symY = 0, upperMass = 0;
            int leftTop = 0, midTop = 0, rightTop = 0, topCenterApex = 0;
            int lowerCenter = 0, lowerOuter = 0, bottomFlatCols = 0, topRowCols = 0;
            float xSum = 0f;

            for (int gx = 0; gx < gSize; gx++)
            {
                if (grid[gx, 0] || grid[gx, 1] || grid[gx, 2]) bottomFlatCols++;
                if (grid[gx, gSize - 1] || grid[gx, gSize - 2]) topRowCols++;
                for (int gy = 0; gy < gSize; gy++)
                {
                    if (!grid[gx, gy]) continue;
                    occupied++;
                    xSum += (gx + 0.5f) / gSize;
                    int mx = (gSize - 1) - gx;
                    int my = (gSize - 1) - gy;
                    if (grid[mx, gy]) strictSymX++;
                    if (grid[mx, gy] || (mx > 0 && grid[mx - 1, gy]) || (mx < gSize - 1 && grid[mx + 1, gy])) symX++;
                    if (grid[gx, my] || (my > 0 && grid[gx, my - 1]) || (my < gSize - 1 && grid[gx, my + 1])) symY++;
                    if (gy >= gSize / 2) upperMass++;
                    if (gy >= 12)
                    {
                        if (gx <= 5) leftTop++;
                        else if (gx >= 10) rightTop++;
                        else midTop++;
                    }
                    if (gy >= 14 && gx >= 6 && gx <= 9) topCenterApex++;
                    if (gy <= 5)
                    {
                        if (gx >= 5 && gx <= 10) lowerCenter++;
                        else lowerOuter++;
                    }
                }
            }

            float symX01 = occupied > 0 ? (float)symX / occupied : 0f;
            float strictSymX01 = occupied > 0 ? (float)strictSymX / occupied : 0f;
            float symY01 = occupied > 0 ? (float)symY / occupied : 0f;
            float upperMass01 = occupied > 0 ? (float)upperMass / occupied : 0.5f;
            float bottomStem = lowerCenter > 0 ? Mathf.Clamp01(lowerCenter / (lowerCenter + lowerOuter + 0.5f)) : 0f;
            float bottomWidthFrac = bottomFlatCols / (float)gSize;
            float comShiftX = occupied > 0 ? Mathf.Abs((xSum / occupied) - 0.5f) : 0f;

            // True top double-lobe valley check (distinguishes Cat ears / Heart cleft from flat domes & open U-mugs)
            float topDoubleLobe = 0f;
            if (leftTop >= 2 && rightTop >= 2)
            {
                float minSide = Mathf.Min(leftTop, rightTop);
                float maxSide = Mathf.Max(leftTop, rightTop);
                float balance = minSide / maxSide;
                int leftMaxY = 0, rightMaxY = 0, centerCleftMaxY = 0, top2Center = 0, upperMidBody = 0;
                for (int gy = 0; gy < gSize; gy++)
                {
                    for (int gx = 0; gx < 6; gx++) if (grid[gx, gy] && gy > leftMaxY) leftMaxY = gy;
                    for (int gx = 10; gx < gSize; gx++) if (grid[gx, gy] && gy > rightMaxY) rightMaxY = gy;
                    for (int gx = 7; gx <= 8; gx++)
                    {
                        if (grid[gx, gy])
                        {
                            if (gy > centerCleftMaxY) centerCleftMaxY = gy;
                            if (gy >= 14) top2Center++;
                        }
                    }
                    if (gy >= 8 && gy <= 13)
                    {
                        for (int gx = 6; gx <= 9; gx++) if (grid[gx, gy]) upperMidBody++;
                    }
                }
                float valleyDepth = Mathf.Max(0f, Mathf.Min(leftMaxY, rightMaxY) - centerCleftMaxY) / 3f;
                if ((valleyDepth > 0.15f || (top2Center == 0 && midTop < minSide + rightTop)) && upperMidBody >= 2)
                {
                    topDoubleLobe = Mathf.Clamp01(balance * (0.45f + 0.55f * Mathf.Min(1f, valleyDepth + (top2Center == 0 ? 0.55f : 0f))));
                }
            }

            // Isolated central vertical stem (Tree trunk / Umbrella shaft), excluding wide House walls
            bool hasIsolatedVertStem = false;
            if (bottomWidthFrac < 0.52f && bottomStem >= 0.55f)
            {
                for (int s = 0; s < strokes.Count; s++)
                {
                    List<Vector2> pts = strokes[s]?.NormalizedPoints;
                    if (pts == null || pts.Count < 2) continue;
                    float sxMin = 1f, sxMax = 0f, syMin = 1f, syMax = 0f, sxSum = 0f;
                    int cnt = 0;
                    for (int i = 0; i < pts.Count; i++)
                    {
                        Vector2 rp = pts[i];
                        if (!float.IsFinite(rp.x) || !float.IsFinite(rp.y)) continue;
                        float rx = (Mathf.Clamp01(rp.x) - minX) / width;
                        float ry = (Mathf.Clamp01(rp.y) - minY) / height;
                        if (rx < sxMin) sxMin = rx;
                        if (rx > sxMax) sxMax = rx;
                        if (ry < syMin) syMin = ry;
                        if (ry > syMax) syMax = ry;
                        sxSum += rx;
                        cnt++;
                    }
                    if (cnt < 2) continue;
                    float avgX = sxSum / cnt;
                    if ((syMax - syMin) >= 0.28f && (sxMax - sxMin) <= 0.34f && avgX >= 0.28f && avgX <= 0.72f && syMin <= 0.14f && syMax <= 0.78f)
                    {
                        hasIsolatedVertStem = true;
                        break;
                    }
                }
            }

            bool hasPointedTopApex = topCenterApex >= 1 && topRowCols <= 5 && (leftTop + rightTop > 0) && topDoubleLobe < 0.25f;
            bool hasFlatOpenTop = topRowCols >= 6 && topDoubleLobe < 0.20f;

            // Count short strokes radiating outward from central closed loop across >=3 quadrants (Sun rays)
            int radialSpokes = 0;
            int radialDirMask = 0;
            if (closedLoops >= 1 && closedRadius > 0.04f)
            {
                for (int s = 0; s < strokes.Count; s++)
                {
                    List<Vector2> pts = strokes[s]?.NormalizedPoints;
                    if (pts == null || pts.Count < 2) continue;
                    Vector2 p0 = ClampNorm(pts[0]);
                    Vector2 p1 = ClampNorm(pts[pts.Count - 1]);
                    float d0 = Mathf.Sqrt((p0.x - closedCenter.x) * aspectScaleX * (p0.x - closedCenter.x) * aspectScaleX + (p0.y - closedCenter.y) * (p0.y - closedCenter.y));
                    float d1 = Mathf.Sqrt((p1.x - closedCenter.x) * aspectScaleX * (p1.x - closedCenter.x) * aspectScaleX + (p1.y - closedCenter.y) * (p1.y - closedCenter.y));
                    float seg = Mathf.Sqrt((p0.x - p1.x) * aspectScaleX * (p0.x - p1.x) * aspectScaleX + (p0.y - p1.y) * (p0.y - p1.y));
                    if (seg > 0.03f && seg < closedRadius * 2.3f && Mathf.Abs(d1 - d0) > seg * 0.52f)
                    {
                        radialSpokes++;
                        float midX = (0.5f * (p0.x + p1.x) - closedCenter.x) * aspectScaleX;
                        float midY = 0.5f * (p0.y + p1.y) - closedCenter.y;
                        if (midX > closedRadius * 0.42f) radialDirMask |= 1;
                        if (midX < -closedRadius * 0.42f) radialDirMask |= 2;
                        if (midY > closedRadius * 0.42f) radialDirMask |= 4;
                        if (midY < -closedRadius * 0.42f) radialDirMask |= 8;
                    }
                }
                int coveredDirs = (radialDirMask & 1) + ((radialDirMask >> 1) & 1) + ((radialDirMask >> 2) & 1) + ((radialDirMask >> 3) & 1);
                if (coveredDirs < 3) radialSpokes = 0;
            }

            return new DoodleStrokeFeatures(
                validStrokeCount,
                closedLoops,
                physAspect,
                coverage,
                symX01,
                strictSymX01,
                symY01,
                upperMass01,
                sharpCorners,
                diagonalPeaks,
                topDoubleLobe,
                radialSpokes,
                bottomStem,
                bottomWidthFrac,
                comShiftX,
                hasIsolatedVertStem,
                hasPointedTopApex,
                hasFlatOpenTop);
        }

        public static (string Label, float Confidence01, string SpokenLine) ClassifyStrokesOffline(IReadOnlyList<DoodleStroke> strokes)
        {
            if (strokes == null || strokes.Count == 0)
            {
                return ("Cat", 0.1f, "Sketch something cute and I'll guess it!");
            }

            DoodleStrokeFeatures f = ExtractStrokeFeatures(strokes);

            float sunScore = (f.ClosedLoopCount >= 1 ? 0.35f : 0f)
                           + (f.RadialSpokeCount >= 4 ? 0.60f : f.RadialSpokeCount * 0.10f)
                           + (f.VerticalSymmetry01 * 0.15f);

            float starScore = (f.DiagonalPeakCount >= 3 ? 0.58f : 0f)
                            + (f.SharpCornerCount >= 4 ? 0.30f : 0f)
                            + (f.StrokeCount <= 2 ? 0.16f : 0f)
                            - (f.RadialSpokeCount >= 4 ? 0.45f : 0f);

            float catScore = (f.ClosedLoopCount >= 1 ? 0.28f : 0f)
                           + (f.TopDoubleLobeScore01 * 0.44f)
                           + (f.StrokeCount >= 3 && f.RadialSpokeCount < 4 ? 0.32f : 0f)
                           + (f.HorizontalSymmetry01 * 0.12f);

            float heartScore = (f.StrokeCount <= 2 ? 0.32f : 0f)
                             + (f.TopDoubleLobeScore01 * 0.54f)
                             + (f.HorizontalSymmetry01 * 0.18f)
                             + (f.BottomStemScore01 * 0.18f)
                             - (f.DiagonalPeakCount >= 3 ? 0.35f : 0f)
                             - (f.HasIsolatedVerticalStem ? 0.35f : 0f);

            float houseScore = (f.StrokeCount >= 2 && f.StrokeCount <= 5 ? 0.26f : 0f)
                             + (f.SharpCornerCount >= 2 ? 0.24f : 0f)
                             + (f.HasPointedTopApex ? 0.26f : 0f)
                             + (f.BottomWidthFraction01 >= 0.45f && f.BottomStemScore01 < 0.55f ? 0.24f : 0f)
                             + (f.HorizontalSymmetry01 * 0.16f)
                             - (f.TopDoubleLobeScore01 >= 0.30f ? 0.30f : 0f)
                             - (f.HasIsolatedVerticalStem ? 0.30f : 0f);

            float umbrellaScore = (f.StrokeCount >= 2 && f.StrokeCount <= 3 ? 0.24f : 0f)
                                + (f.HasIsolatedVerticalStem ? 0.38f : 0f)
                                + (f.BottomStemScore01 * 0.22f)
                                + (f.UpperHalfMass01 >= 0.52f ? 0.22f : 0f)
                                + (f.ClosedLoopCount == 0 ? 0.24f : -0.18f)
                                - (f.TopDoubleLobeScore01 >= 0.35f ? 0.25f : 0f);

            float treeScore = (f.StrokeCount >= 2 ? 0.22f : 0f)
                            + (f.HasIsolatedVerticalStem ? 0.36f : 0f)
                            + (f.BottomStemScore01 * 0.24f)
                            + (f.UpperHalfMass01 >= 0.50f ? 0.18f : 0f)
                            + (f.ClosedLoopCount >= 1 ? 0.32f : -0.10f)
                            - (f.RadialSpokeCount >= 4 ? 0.35f : 0f)
                            - (f.TopDoubleLobeScore01 >= 0.35f ? 0.30f : 0f);

            float cupScore = (f.StrictHorizontalSymmetry01 < 0.55f || f.CenterOfMassShiftX >= 0.045f ? 0.38f : 0f)
                           + (f.BottomWidthFraction01 >= 0.40f && f.BottomStemScore01 < 0.48f ? 0.26f : 0f)
                           + (!f.HasPointedTopApex || f.HasFlatOpenTop ? 0.24f : 0f)
                           + (f.StrokeCount >= 2 && f.StrokeCount <= 4 ? 0.20f : 0f)
                           - (f.TopDoubleLobeScore01 >= 0.35f ? 0.25f : 0f)
                           - (f.HasIsolatedVerticalStem ? 0.25f : 0f);

            (string Label, float Score, string Line)[] candidates =
            {
                ("Sun", sunScore, "Ooh, a bright shining Sun! Those rays look so warm!"),
                ("Star", starScore, "A sparkling Star! I love those crisp star points!"),
                ("Cat", catScore, "Is that a cute Cat? Those little pointy ears are adorable!"),
                ("Heart", heartScore, "A sweet Heart! That curved top and point gave it away!"),
                ("House", houseScore, "A cozy little House with a pitched roof!"),
                ("Umbrella", umbrellaScore, "An Umbrella! Perfect for a rainy study afternoon!"),
                ("Tree", treeScore, "A leafy Tree with a sturdy trunk!"),
                ("Cup", cupScore, "A warm tea Cup! Makes me want a sip of matcha!")
            };

            int bestIdx = 0;
            for (int i = 1; i < candidates.Length; i++)
            {
                if (candidates[i].Score > candidates[bestIdx].Score)
                {
                    bestIdx = i;
                }
            }

            float confidence = Mathf.Clamp(0.45f + candidates[bestIdx].Score * 0.40f, 0.45f, 0.96f);
            return (candidates[bestIdx].Label, confidence, candidates[bestIdx].Line);
        }

        /// <summary>
        /// Draws a clean recognizable cozy doodle for any of the 8 CozyPrompts strictly through
        /// the in-memory stroke API (zero disk writes).
        /// </summary>
        public void DrawSampleCozyDoodle(string promptName = "Cat")
        {
            ClearCanvas(notify: false);
            string key = string.IsNullOrWhiteSpace(promptName) ? "Cat" : promptName.Trim();
            var inkDark = new Color32(34, 48, 84, 255);
            var inkRose = new Color32(236, 92, 152, 255);
            var inkCyan = new Color32(40, 178, 240, 255);
            var inkGold = new Color32(240, 174, 44, 255);
            var inkEmerald = new Color32(46, 186, 134, 255);

            if (string.Equals(key, "Star", StringComparison.OrdinalIgnoreCase))
            {
                DrawPolyline(new[]
                {
                    new Vector2(0.50f, 0.86f), new Vector2(0.62f, 0.20f),
                    new Vector2(0.22f, 0.62f), new Vector2(0.78f, 0.62f),
                    new Vector2(0.38f, 0.20f), new Vector2(0.50f, 0.86f)
                }, inkGold, 5);
                return;
            }

            if (string.Equals(key, "Sun", StringComparison.OrdinalIgnoreCase))
            {
                DrawCircle(new Vector2(0.50f, 0.50f), 0.16f, 24, inkGold, 5);
                for (int r = 0; r < 8; r++)
                {
                    float a = r * Mathf.PI * 0.25f;
                    Vector2 p0 = new Vector2(0.50f + Mathf.Cos(a) * 0.22f, 0.50f + Mathf.Sin(a) * 0.22f);
                    Vector2 p1 = new Vector2(0.50f + Mathf.Cos(a) * 0.34f, 0.50f + Mathf.Sin(a) * 0.34f);
                    DrawPolyline(new[] { p0, p1 }, inkGold, 4);
                }
                return;
            }

            if (string.Equals(key, "Heart", StringComparison.OrdinalIgnoreCase))
            {
                var pts = new Vector2[41];
                for (int i = 0; i <= 40; i++)
                {
                    float t = (i / 40f) * Mathf.PI * 2f;
                    float hx = 16f * Mathf.Pow(Mathf.Sin(t), 3f) / 16f;
                    float hy = (13f * Mathf.Cos(t) - 5f * Mathf.Cos(2f * t) - 2f * Mathf.Cos(3f * t) - Mathf.Cos(4f * t)) / 16f;
                    pts[i] = new Vector2(0.50f + hx * 0.20f, 0.52f + hy * 0.24f);
                }
                DrawPolyline(pts, inkRose, 5);
                return;
            }

            if (string.Equals(key, "House", StringComparison.OrdinalIgnoreCase))
            {
                DrawPolyline(new[] { new Vector2(0.32f, 0.20f), new Vector2(0.68f, 0.20f), new Vector2(0.68f, 0.54f), new Vector2(0.32f, 0.54f), new Vector2(0.32f, 0.20f) }, inkDark, 5);
                DrawPolyline(new[] { new Vector2(0.28f, 0.54f), new Vector2(0.50f, 0.82f), new Vector2(0.72f, 0.54f) }, inkRose, 5);
                DrawPolyline(new[] { new Vector2(0.45f, 0.20f), new Vector2(0.45f, 0.38f), new Vector2(0.55f, 0.38f), new Vector2(0.55f, 0.20f) }, inkDark, 4);
                return;
            }

            if (string.Equals(key, "Tree", StringComparison.OrdinalIgnoreCase))
            {
                DrawCircle(new Vector2(0.50f, 0.66f), 0.20f, 24, inkEmerald, 5);
                DrawPolyline(new[] { new Vector2(0.50f, 0.46f), new Vector2(0.50f, 0.16f) }, inkDark, 6);
                return;
            }

            if (string.Equals(key, "Cup", StringComparison.OrdinalIgnoreCase))
            {
                DrawPolyline(new[] { new Vector2(0.32f, 0.72f), new Vector2(0.32f, 0.26f), new Vector2(0.62f, 0.26f), new Vector2(0.62f, 0.72f) }, inkCyan, 5);
                DrawPolyline(new[] { new Vector2(0.62f, 0.62f), new Vector2(0.76f, 0.58f), new Vector2(0.76f, 0.38f), new Vector2(0.62f, 0.34f) }, inkCyan, 4);
                return;
            }

            if (string.Equals(key, "Umbrella", StringComparison.OrdinalIgnoreCase))
            {
                var dome = new Vector2[21];
                for (int i = 0; i <= 20; i++)
                {
                    float u = i / 20f;
                    dome[i] = new Vector2(0.24f + 0.52f * u, 0.54f + 0.26f * Mathf.Sin(Mathf.PI * u));
                }
                DrawPolyline(dome, inkCyan, 5);
                DrawPolyline(new[] { new Vector2(0.50f, 0.54f), new Vector2(0.50f, 0.20f), new Vector2(0.45f, 0.16f), new Vector2(0.41f, 0.19f) }, inkDark, 5);
                return;
            }

            // Default: adorable Cat face (round head + twin pointy ears + whiskers + cute nose/smile)
            DrawCircle(new Vector2(0.50f, 0.44f), 0.24f, 28, inkDark, 5);
            DrawPolyline(new[] { new Vector2(0.31f, 0.58f), new Vector2(0.28f, 0.84f), new Vector2(0.45f, 0.66f) }, inkDark, 5);
            DrawPolyline(new[] { new Vector2(0.69f, 0.58f), new Vector2(0.72f, 0.84f), new Vector2(0.55f, 0.66f) }, inkDark, 5);
            DrawPolyline(new[] { new Vector2(0.41f, 0.48f), new Vector2(0.42f, 0.50f) }, inkDark, 6);
            DrawPolyline(new[] { new Vector2(0.58f, 0.48f), new Vector2(0.59f, 0.50f) }, inkDark, 6);
            DrawPolyline(new[] { new Vector2(0.46f, 0.38f), new Vector2(0.50f, 0.42f), new Vector2(0.54f, 0.38f) }, inkRose, 4);
            DrawPolyline(new[] { new Vector2(0.18f, 0.46f), new Vector2(0.32f, 0.44f) }, inkDark, 3);
            DrawPolyline(new[] { new Vector2(0.18f, 0.38f), new Vector2(0.32f, 0.40f) }, inkDark, 3);
            DrawPolyline(new[] { new Vector2(0.68f, 0.44f), new Vector2(0.82f, 0.46f) }, inkDark, 3);
            DrawPolyline(new[] { new Vector2(0.68f, 0.40f), new Vector2(0.82f, 0.38f) }, inkDark, 3);
        }

        private void DrawPolyline(Vector2[] pts, Color32 color, int radius)
        {
            if (pts == null || pts.Length == 0) return;
            BeginStroke(pts[0], color, radius);
            for (int i = 1; i < pts.Length; i++) ContinueStroke(pts[i]);
            EndStroke();
        }

        private void DrawCircle(Vector2 center, float radius, int segments, Color32 color, int brushRadius)
        {
            var pts = new Vector2[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                float a = (i / (float)segments) * Mathf.PI * 2f;
                pts[i] = new Vector2(center.x + Mathf.Cos(a) * radius * 0.78f, center.y + Mathf.Sin(a) * radius);
            }
            DrawPolyline(pts, color, brushRadius);
        }

        private string ResolveActiveVlmUrl()
        {
            if (!string.IsNullOrEmpty(_vlmUrlOverrideForTests)) return _vlmUrlOverrideForTests;
            DesktopSettingsDto ds = _storage?.LoadDesktopSettings();
            return ds != null ? ds.ResolveActiveLlmUrl() : string.Empty;
        }

        private static string MatchKnownPromptInText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            for (int i = 0; i < CozyPrompts.Length; i++)
            {
                if (ContainsWholeWord(text, CozyPrompts[i]))
                {
                    return CozyPrompts[i];
                }
            }
            return string.Empty;
        }

        private static bool ContainsWholeWord(string haystack, string word)
        {
            if (string.IsNullOrWhiteSpace(haystack) || string.IsNullOrWhiteSpace(word)) return false;
            int idx = 0;
            while (idx <= haystack.Length - word.Length)
            {
                int found = haystack.IndexOf(word, idx, StringComparison.OrdinalIgnoreCase);
                if (found < 0) return false;
                bool leftOk = found == 0 || !char.IsLetterOrDigit(haystack[found - 1]);
                int end = found + word.Length;
                bool rightOk = end >= haystack.Length || !char.IsLetterOrDigit(haystack[end]);
                if (leftOk && rightOk) return true;
                idx = found + 1;
            }
            return false;
        }

        private Texture2D EnsureCanvasTexture()
        {
            if (_canvasTexture != null && _pixelBuffer != null && _pixelBuffer.Length == CanvasWidth * CanvasHeight)
            {
                return _canvasTexture;
            }
            _pixelBuffer = new Color32[CanvasWidth * CanvasHeight];
            FillPaperBackground();
            _canvasTexture = new Texture2D(CanvasWidth, CanvasHeight, TextureFormat.RGBA32, mipChain: false)
            {
                name = "MiyukiInMemoryDoodleCanvas",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            UploadCanvasPixels();
            return _canvasTexture;
        }

        private void FillPaperBackground()
        {
            if (_pixelBuffer == null) return;
            for (int i = 0; i < _pixelBuffer.Length; i++)
            {
                _pixelBuffer[i] = PaperBackgroundColor;
            }
        }

        private void RedrawAllStrokesInMemory()
        {
            EnsureCanvasTexture();
            FillPaperBackground();
            for (int s = 0; s < _strokes.Count; s++)
            {
                DoodleStroke stroke = _strokes[s];
                if (stroke == null || stroke.NormalizedPoints.Count == 0) continue;
                RasterizeDisc(stroke.NormalizedPoints[0], stroke.Color, stroke.BrushRadiusPx);
                for (int i = 1; i < stroke.NormalizedPoints.Count; i++)
                {
                    RasterizeSegment(stroke.NormalizedPoints[i - 1], stroke.NormalizedPoints[i], stroke.Color, stroke.BrushRadiusPx);
                }
            }
            UploadCanvasPixels();
        }

        private void RasterizeSegment(Vector2 normA, Vector2 normB, Color32 color, int radiusPx)
        {
            float ax = normA.x * (CanvasWidth - 1);
            float ay = normA.y * (CanvasHeight - 1);
            float bx = normB.x * (CanvasWidth - 1);
            float by = normB.y * (CanvasHeight - 1);
            float dist = Mathf.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
            int steps = Mathf.Max(1, Mathf.CeilToInt(dist / Mathf.Max(1f, radiusPx * 0.45f)));
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                RasterizeDiscPixels(Mathf.RoundToInt(Mathf.Lerp(ax, bx, t)), Mathf.RoundToInt(Mathf.Lerp(ay, by, t)), color, radiusPx);
            }
        }

        private void RasterizeDisc(Vector2 normPos, Color32 color, int radiusPx)
        {
            int cx = Mathf.RoundToInt(Mathf.Clamp01(normPos.x) * (CanvasWidth - 1));
            int cy = Mathf.RoundToInt(Mathf.Clamp01(normPos.y) * (CanvasHeight - 1));
            RasterizeDiscPixels(cx, cy, color, radiusPx);
        }

        private void RasterizeDiscPixels(int cx, int cy, Color32 color, int radiusPx)
        {
            int r = Mathf.Clamp(radiusPx, 1, 14);
            int r2 = r * r;
            int minY = Mathf.Max(0, cy - r);
            int maxY = Mathf.Min(CanvasHeight - 1, cy + r);
            int minX = Mathf.Max(0, cx - r);
            int maxX = Mathf.Min(CanvasWidth - 1, cx + r);
            for (int y = minY; y <= maxY; y++)
            {
                int dy = y - cy;
                int row = y * CanvasWidth;
                for (int x = minX; x <= maxX; x++)
                {
                    int dx = x - cx;
                    if (dx * dx + dy * dy <= r2)
                    {
                        _pixelBuffer[row + x] = color;
                    }
                }
            }
        }

        private void UploadCanvasPixels()
        {
            if (_canvasTexture == null || _pixelBuffer == null) return;
            _canvasTexture.SetPixels32(_pixelBuffer);
            _canvasTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        private static Vector2 ClampNorm(Vector2 p) => new Vector2(
            float.IsFinite(p.x) ? Mathf.Clamp01(p.x) : 0.5f,
            float.IsFinite(p.y) ? Mathf.Clamp01(p.y) : 0.5f);

        private void CancelInFlightGuess()
        {
            if (_activeGuessCts == null) return;
            try { _activeGuessCts.Cancel(); }
            catch (ObjectDisposedException) { }
            _activeGuessCts.Dispose();
            _activeGuessCts = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _isActive = false;
            CancelInFlightGuess();
            if (_canvasTexture != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_canvasTexture);
                else UnityEngine.Object.DestroyImmediate(_canvasTexture);
                _canvasTexture = null;
            }
            _pixelBuffer = null;
        }
    }
}

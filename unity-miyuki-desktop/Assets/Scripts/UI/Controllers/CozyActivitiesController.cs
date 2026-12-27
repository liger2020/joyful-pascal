using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Activities;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Coordinates the Phase 2B Quick "Play-Together" Cozy Activities Desktop UI:
    /// Live Rhythm Cheer-Along HUD, Rock-Paper-Scissors Best-of-3, strictly in-memory
    /// 320x240 Doodle Guess canvas, and 5-question RAG Study Trivia Blitz.
    /// Owned by <see cref="StudioWorkspaceModeSection"/> to preserve the 15-controller contract
    /// and strict file line-cap budgets. Strictly free of Win32 P/Invoke.
    /// </summary>
    internal sealed class CozyActivitiesController : IDisposable
    {
        public const int TabRhythm = 0;
        public const int TabRps = 1;
        public const int TabDoodle = 2;
        public const int TabTrivia = 3;

        private static readonly int[] BrushRadiusPresets = { 3, 5, 8 };
        private static readonly string[] BrushSizeLabels = { "Pen: S", "Pen: M", "Pen: L" };

        private DesktopUiControllerContext _ctx;
        private DesktopWorkspaceMode _activeMode = DesktopWorkspaceMode.Assistant;
        private bool _isDrawerOpen;
        private int _activeTab = TabRps;
        private float _selectedRhythmDurationSec = MiyukiRhythmCheerController.DefaultSessionDurationSeconds;
        private int _selectedInkIndex;
        private Color32 _selectedInkColor = CozyActivitiesBuilder.DoodlePaletteColors[0];
        private int _selectedBrushPresetIndex = 1;
        private bool _isCameraFramedByPlayDrawer;
        private int _lastTimerWholeSec = -1, _lastTimerTab = -1, _lastRhythmBpm = -1, _lastRhythmCombo = -1, _lastRhythmTier = -1, _lastRhythmScore = -1, _lastRhythmAcc = -1, _lastRhythmRemSec = -1;
        private RhythmHitJudgment _lastRhythmJudgment = (RhythmHitJudgment)(-1);
        private bool _disposed;

        public bool IsDrawerOpen => _isDrawerOpen;
        public int ActiveTab => _activeTab;

        public void Bind(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            if (cv == null) return;

            cv.PlayPillButton?.onClick.AddListener(ToggleDrawer);
            cv.DrawerCloseButton?.onClick.AddListener(CloseDrawer);

            cv.TabRhythmButton?.onClick.AddListener(() => SelectTab(TabRhythm));
            cv.TabRpsButton?.onClick.AddListener(() => SelectTab(TabRps));
            cv.TabDoodleButton?.onClick.AddListener(() => SelectTab(TabDoodle));
            cv.TabTriviaButton?.onClick.AddListener(() => SelectTab(TabTrivia));

            // Tab 0: Rhythm Cheer
            cv.RhythmDur30Button?.onClick.AddListener(() => SelectRhythmDuration(30f));
            cv.RhythmDur60Button?.onClick.AddListener(() => SelectRhythmDuration(60f));
            cv.RhythmDur90Button?.onClick.AddListener(() => SelectRhythmDuration(90f));
            cv.RhythmLaunchButton?.onClick.AddListener(OnLaunchRhythmCheerClicked);
            cv.RhythmCheerTapButton?.onClick.AddListener(TriggerRhythmTap);
            cv.RhythmStopButton?.onClick.AddListener(OnStopRhythmCheerClicked);

            // Tab 1: Rock-Paper-Scissors
            cv.RpsRockButton?.onClick.AddListener(() => OnRpsChoiceClicked(MiyukiHandSignKind.Rock));
            cv.RpsPaperButton?.onClick.AddListener(() => OnRpsChoiceClicked(MiyukiHandSignKind.Paper));
            cv.RpsScissorsButton?.onClick.AddListener(() => OnRpsChoiceClicked(MiyukiHandSignKind.Scissors));
            cv.RpsNewMatchButton?.onClick.AddListener(OnRpsNewMatchClicked);

            // Tab 2: Doodle Guess
            if (cv.DoodlePointerRelay != null)
            {
                cv.DoodlePointerRelay.OnStrokeBegin = norm => _ctx.DoodleActivityService?.BeginStroke(norm, _selectedInkColor, BrushRadiusPresets[_selectedBrushPresetIndex]);
                cv.DoodlePointerRelay.OnStrokeDrag = norm => _ctx.DoodleActivityService?.ContinueStroke(norm);
                cv.DoodlePointerRelay.OnStrokeEnd = () => _ctx.DoodleActivityService?.EndStroke();
            }
            for (int i = 0; i < cv.DoodleColorButtons.Count; i++)
            {
                int idx = i;
                cv.DoodleColorButtons[i].onClick.AddListener(() => SelectInkColor(idx));
            }
            cv.DoodleBrushSizeButton?.onClick.AddListener(CycleBrushSize);
            cv.DoodleUndoButton?.onClick.AddListener(() => { _ctx.DoodleActivityService?.UndoLastStroke(); RefreshDoodleUi(); });
            cv.DoodleClearButton?.onClick.AddListener(() => { _ctx.DoodleActivityService?.ClearCanvas(); RefreshDoodleUi(); });
            cv.DoodleGuessNowButton?.onClick.AddListener(OnDoodleGuessNowClicked);
            cv.DoodleGotItButton?.onClick.AddListener(OnDoodleGotItClicked);
            cv.DoodleNextPromptButton?.onClick.AddListener(() => { _ctx.DoodleActivityService?.NextPrompt(); RefreshDoodleUi(); });

            // Tab 3: Study Trivia Blitz
            cv.TriviaStartButton?.onClick.AddListener(OnTriviaStartClicked);
            for (int i = 0; i < cv.TriviaChoiceButtons.Count; i++)
            {
                int idx = i;
                cv.TriviaChoiceButtons[i].onClick.AddListener(() => OnTriviaChoiceClicked(idx));
            }

            if (_ctx.RpsActivityService != null) _ctx.RpsActivityService.OnStateChanged += RefreshRpsUi;
            if (_ctx.DoodleActivityService != null)
            {
                _ctx.DoodleActivityService.OnCanvasUpdated += RefreshDoodleUi;
                _ctx.DoodleActivityService.OnStateChanged += RefreshDoodleUi;
            }
            if (_ctx.StudyTriviaService != null) _ctx.StudyTriviaService.OnStateChanged += RefreshTriviaUi;
            if (_ctx.Bridge != null) _ctx.Bridge.RhythmCheerController.OnSessionCompleted += HandleRhythmCompleted;

            SelectTab(TabRps);
            SelectRhythmDuration(60f);
            SelectInkColor(0);
            RefreshAllPanels();
        }

        public void ToggleDrawer()
        {
            if (_isDrawerOpen) CloseDrawer();
            else OpenDrawer(_activeTab);
        }

        public void OpenDrawer(int tabIndex)
        {
            if (_disposed || _ctx?.View?.CozyActivitiesView == null) return;
            if (IsBlockedByModeOrAsmr()) return;

            _ctx.ResetPointerIdle();
            if (_ctx.ActiveDrawer != ActiveDrawer.None)
            {
                _ctx.SetActiveDrawer(ActiveDrawer.None);
            }

            _isDrawerOpen = true;
            SelectTab(tabIndex);
            _ctx.View.CozyActivitiesView.DrawerRoot?.SetActive(true);
            _ctx.View.CozyActivitiesView.DrawerRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            ApplyModalFraming(open: true);
            RefreshAllPanels();
        }

        public void CloseDrawer()
        {
            if (!_isDrawerOpen) return;
            _isDrawerOpen = false;
            CancelInactiveDeskActivities(keepTab: -1);
            if (_ctx?.View?.CozyActivitiesView?.DrawerRoot != null)
            {
                _ctx.View.CozyActivitiesView.DrawerRoot.SetActive(false);
            }
            ApplyModalFraming(open: false);
        }

        public void SelectTab(int tabIndex)
        {
            _activeTab = Mathf.Clamp(tabIndex, TabRhythm, TabTrivia);
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            if (cv == null) return;

            SetTabHighlight(cv.TabRhythmBg, _activeTab == TabRhythm);
            SetTabHighlight(cv.TabRpsBg, _activeTab == TabRps);
            SetTabHighlight(cv.TabDoodleBg, _activeTab == TabDoodle);
            SetTabHighlight(cv.TabTriviaBg, _activeTab == TabTrivia);

            if (cv.TabRhythmBody != null) cv.TabRhythmBody.SetActive(_activeTab == TabRhythm);
            if (cv.TabRpsBody != null) cv.TabRpsBody.SetActive(_activeTab == TabRps);
            if (cv.TabDoodleBody != null) cv.TabDoodleBody.SetActive(_activeTab == TabDoodle);
            if (cv.TabTriviaBody != null) cv.TabTriviaBody.SetActive(_activeTab == TabTrivia);

            if (_isDrawerOpen)
            {
                CancelInactiveDeskActivities(keepTab: _activeTab);
                if (_activeTab == TabRps && _ctx.RpsActivityService != null && !_ctx.RpsActivityService.IsActive)
                {
                    _ctx.RpsActivityService.StartMatch();
                }
                else if (_activeTab == TabDoodle && _ctx.DoodleActivityService != null && !_ctx.DoodleActivityService.IsActive)
                {
                    _ctx.DoodleActivityService.StartSession();
                }
                else if (_activeTab == TabTrivia && _ctx.StudyTriviaService != null && !_ctx.StudyTriviaService.IsActive)
                {
                    _ctx.StudyTriviaService.StartBlitz();
                }
            }

            RefreshAllPanels();
        }

        private void CancelInactiveDeskActivities(int keepTab)
        {
            if (_ctx == null) return;
            if (keepTab != TabRps && _ctx.RpsActivityService != null && _ctx.RpsActivityService.IsActive)
            {
                _ctx.RpsActivityService.CancelMatch();
            }
            if (keepTab != TabDoodle && _ctx.DoodleActivityService != null && _ctx.DoodleActivityService.IsActive)
            {
                _ctx.DoodleActivityService.StopSession();
            }
            if (keepTab != TabTrivia && _ctx.StudyTriviaService != null && _ctx.StudyTriviaService.IsActive)
            {
                _ctx.StudyTriviaService.StopBlitz();
            }
        }

        public bool StartRhythmCheerOnStage(float durationSec = 60f, bool enterHoloDanceIfIdle = true)
        {
            if (_ctx?.Bridge == null || IsBlockedByModeOrAsmr()) return false;
            _ctx.ChoreographyCoachService?.StopShowdown(emitSummary: false);
            bool dancing = _ctx.Bridge.DanceController != null && _ctx.Bridge.DanceController.IsDanceActive;
            bool singing = _ctx.SingingService != null && _ctx.SingingService.IsSinging;
            if (!dancing && !singing && enterHoloDanceIfIdle && _ctx.Bridge.DanceController != null)
            {
                _ctx.Bridge.DanceController.EnterDanceMode(
                    MiyukiDanceController.CrystalIdolStepId,
                    DanceStageMode.CrystalHoloStage,
                    autoPlayMusic: true);
                _ctx.UpdateDanceUiControls();
            }

            float bpm = singing && !dancing && _ctx.SingingService != null
                ? _ctx.SingingService.ActiveSongBpm
                : (_ctx.Bridge.DanceController != null ? _ctx.Bridge.DanceController.EffectiveBpm : 120f);
            bool started = _ctx.Bridge.StartRhythmCheerSession(durationSec, bpm);
            if (started)
            {
                CloseDrawer();
                RefreshRhythmHudUi();
            }
            return started;
        }

        public void TriggerRhythmTap()
        {
            if (_ctx?.Bridge == null || !_ctx.Bridge.IsRhythmCheerActive) return;
            _ctx.ResetPointerIdle();
            _ctx.Bridge.EvaluateRhythmCheerTap();
            RefreshRhythmHudUi();
        }

        public void SyncStateTick(DesktopWorkspaceMode activeMode)
        {
            _activeMode = activeMode;
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            if (cv == null) return;

            bool blocked = IsBlockedByModeOrAsmr();
            if (blocked)
            {
                if (_isDrawerOpen) CloseDrawer();
                else CancelInactiveDeskActivities(keepTab: -1);
                if (cv.PlayPillRoot != null && cv.PlayPillRoot.activeSelf) cv.PlayPillRoot.SetActive(false);
                if (cv.RhythmHudRoot != null && cv.RhythmHudRoot.activeSelf) cv.RhythmHudRoot.SetActive(false);
                return;
            }

            // Close Cozy Play drawer automatically if another standard drawer opens or solo dance preempts desk tabs
            if (_isDrawerOpen && (_ctx.ActiveDrawer != ActiveDrawer.None || (_ctx.Bridge?.DanceController?.IsDanceActive == true && _activeTab != TabRhythm)))
            {
                CloseDrawer();
            }

            bool rhythmActive = _ctx.Bridge != null && _ctx.Bridge.IsRhythmCheerActive;
            bool showPill = activeMode == DesktopWorkspaceMode.Companion ||
                            activeMode == DesktopWorkspaceMode.Creative ||
                            _isDrawerOpen ||
                            rhythmActive;

            if (cv.PlayPillRoot != null)
            {
                if (cv.PlayPillRoot.activeSelf != showPill) cv.PlayPillRoot.SetActive(showPill);
                if (showPill && cv.PlayPillRect != null)
                {
                    float targetX = ResolveNonOverlappingPlayPillX(activeMode);
                    if (Mathf.Abs(cv.PlayPillRect.anchoredPosition.x - targetX) > 0.5f)
                    {
                        cv.PlayPillRect.anchoredPosition = new Vector2(targetX, 0f);
                    }
                }
            }

            if (cv.RhythmHudRoot != null)
            {
                if (cv.RhythmHudRoot.activeSelf != rhythmActive) cv.RhythmHudRoot.SetActive(rhythmActive);
                if (rhythmActive)
                {
                    if (ShouldAcceptSpacebarCheerTap() && CozyActivityInputHelper.WasSpacebarPressedThisFrame())
                    {
                        TriggerRhythmTap();
                    }
                    RefreshRhythmHudUi();
                }
            }

            if (_isDrawerOpen)
            {
                RefreshActiveTimerAndPanel();
            }
        }

        public void ApplyCornerHudAlpha(float cornerAlpha)
        {
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            if (cv == null) return;
            float a = Mathf.Clamp01(cornerAlpha);
            bool interactive = a > 0.25f;
            if (cv.PlayPillGroup != null)
            {
                cv.PlayPillGroup.alpha = a;
                cv.PlayPillGroup.interactable = interactive;
                cv.PlayPillGroup.blocksRaycasts = interactive;
            }
        }

        private bool IsBlockedByModeOrAsmr()
        {
            if (_ctx == null) return true;
            bool isOverlay = (_ctx.Bridge != null && _ctx.Bridge.IsDesktopOverlayMode) ||
                             (_ctx.WindowController != null && _ctx.WindowController.CurrentMode != DesktopWindowMode.Studio);
            bool isAsmr = _ctx.Bridge != null && (
                _ctx.Bridge.IsAsmrHeadRestActive ||
                (_ctx.Bridge.CameraDirector != null && _ctx.Bridge.CameraDirector.CurrentView == CameraViewAngle.DeskHeadRestAsmr));
            bool isGroupDance = (_ctx.Bridge != null && _ctx.Bridge.IsGroupDanceActive) || (_ctx.RosterService != null && _ctx.RosterService.IsGroupDanceActive);
            bool isZen = _ctx.View?.StudioContentRoot != null && !_ctx.View.StudioContentRoot.activeSelf;
            return isOverlay || isAsmr || isGroupDance || isZen || (_ctx.StoryController != null && _ctx.StoryController.IsStoryActive);
        }

        private bool ShouldAcceptSpacebarCheerTap()
        {
            EventSystem es = EventSystem.current;
            if (es != null && es.currentSelectedGameObject != null)
            {
                if (es.currentSelectedGameObject.GetComponent<TMP_InputField>() != null ||
                    es.currentSelectedGameObject.GetComponent<InputField>() != null)
                {
                    return false;
                }
            }
            return true;
        }

        private void ApplyModalFraming(bool open)
        {
            bool isStudio = _ctx?.WindowController == null || _ctx.WindowController.CurrentMode == DesktopWindowMode.Studio;
            if (open && isStudio)
            {
                _isCameraFramedByPlayDrawer = true;
                _ctx.Bridge?.CameraDirector?.SetScreenHorizontalOffset(MiyukiCameraDirector.DefaultModalHorizontalOffsetMeters);
                if (_ctx.View?.SpeechBubbleRect != null)
                {
                    _ctx.View.SpeechBubbleRect.anchoredPosition = new Vector2(-442f, -58f);
                }
            }
            else if (_isCameraFramedByPlayDrawer)
            {
                _isCameraFramedByPlayDrawer = false;
                if (_ctx.ActiveDrawer == ActiveDrawer.None)
                {
                    _ctx.Bridge?.CameraDirector?.SetScreenHorizontalOffset(0f);
                    if (_ctx.View?.SpeechBubbleRect != null) _ctx.View.SpeechBubbleRect.anchoredPosition = new Vector2(-18f, -88f);
                }
            }
        }

        private void SelectRhythmDuration(float seconds)
        {
            _selectedRhythmDurationSec = Mathf.Clamp(seconds, 30f, 90f);
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            if (cv == null) return;
            StyleChoicePill(cv.RhythmDur30Button, Mathf.Abs(_selectedRhythmDurationSec - 30f) < 1f);
            StyleChoicePill(cv.RhythmDur60Button, Mathf.Abs(_selectedRhythmDurationSec - 60f) < 1f);
            StyleChoicePill(cv.RhythmDur90Button, Mathf.Abs(_selectedRhythmDurationSec - 90f) < 1f);
        }

        private void OnLaunchRhythmCheerClicked() => StartRhythmCheerOnStage(_selectedRhythmDurationSec, enterHoloDanceIfIdle: true);
        private void OnStopRhythmCheerClicked() { _ctx?.Bridge?.StopRhythmCheerSession(emitSummary: true); RefreshRhythmHudUi(); }
        private void OnRpsChoiceClicked(MiyukiHandSignKind choice) { _ctx?.ResetPointerIdle(); _ctx?.RpsActivityService?.PlayChoice(choice, null, false); RefreshRpsUi(); }
        private void OnRpsNewMatchClicked() { _ctx?.ResetPointerIdle(); _ctx?.RpsActivityService?.StartMatch(); RefreshRpsUi(); }
        private void OnDoodleGuessNowClicked() { _ctx?.ResetPointerIdle(); _ctx?.DoodleActivityService?.RequestGuessNowAsync().SafeFireAndForget("CozyActivitiesController.DoodleGuessNow"); }
        private void OnDoodleGotItClicked() { _ctx?.ResetPointerIdle(); if (_ctx?.DoodleActivityService != null && _ctx.DoodleActivityService.ConfirmCorrectGuess() > 0) RefreshDoodleUi(); }
        private void OnTriviaStartClicked() { _ctx?.ResetPointerIdle(); _ctx?.StudyTriviaService?.StartBlitz(); RefreshTriviaUi(); }

        private float ResolveNonOverlappingPlayPillX(DesktopWorkspaceMode activeMode)
        {
            DesktopUiView view = _ctx?.View;
            bool storyOn = view?.FloatingStoryIndicatorRoot != null && view.FloatingStoryIndicatorRoot.activeSelf;
            bool squadOn = view?.StudioSquadPillRoot != null && view.StudioSquadPillRoot.activeSelf;
            bool watchOn = view?.StudioWatchRagPillRect != null && view.StudioWatchRagPillRect.gameObject.activeSelf;
            bool creativeOn = view?.CreativeStudioView?.PillRect != null && view.CreativeStudioView.PillRect.gameObject.activeSelf;

            if (activeMode == DesktopWorkspaceMode.Creative)
            {
                if (!storyOn) return 18f;
                if (!watchOn) return 244f;
                return 18f;
            }

            if (!creativeOn) return 356f;
            if (!squadOn) return 142f;
            if (!storyOn) return 18f;
            return 356f;
        }

        private void SelectInkColor(int index)
        {
            if (index < 0 || index >= CozyActivitiesBuilder.DoodlePaletteColors.Length) return;
            _selectedInkIndex = index;
            _selectedInkColor = CozyActivitiesBuilder.DoodlePaletteColors[index];
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            if (cv == null) return;
            for (int i = 0; i < cv.DoodleColorRings.Count; i++)
            {
                if (cv.DoodleColorRings[i] != null)
                {
                    cv.DoodleColorRings[i].color = i == _selectedInkIndex ? DesktopUiTheme.AccentCyan : new Color(0.85f, 0.94f, 1f, 0.42f);
                }
            }
        }

        private void CycleBrushSize()
        {
            _selectedBrushPresetIndex = (_selectedBrushPresetIndex + 1) % BrushRadiusPresets.Length;
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            if (cv?.DoodleBrushSizeLabel != null)
            {
                cv.DoodleBrushSizeLabel.text = BrushSizeLabels[_selectedBrushPresetIndex];
            }
        }

        private void HandleRhythmCompleted(RhythmCheerSessionSummary summary)
        {
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            if (cv?.RhythmSummaryText != null)
                cv.RhythmSummaryText.text = $"Session Complete!  Score {summary.TotalScore}  •  Max Combo {summary.MaxCombo}x  •  {Mathf.RoundToInt(summary.Accuracy01 * 100f)}%  •  +{summary.BondXpAwarded} Bond XP";
        }

        private void OnTriviaChoiceClicked(int choiceIdx)
        {
            _ctx?.ResetPointerIdle();
            StudyTriviaActivityService svc = _ctx?.StudyTriviaService;
            RagQuizCardDto card = svc?.CurrentCard;
            if (card?.options == null || choiceIdx < 0 || choiceIdx >= card.options.Count) return;
            svc.SubmitAnswer(card.options[choiceIdx]);
            RefreshTriviaUi();
        }

        private void RefreshAllPanels()
        {
            RefreshRpsUi();
            RefreshDoodleUi();
            RefreshTriviaUi();
            RefreshRhythmHudUi();
            RefreshActiveTimerAndPanel();
        }

        private void RefreshActiveTimerAndPanel()
        {
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            if (cv?.DrawerTimerText == null) return;

            float rem = _activeTab switch
            {
                TabRps => _ctx.RpsActivityService != null ? _ctx.RpsActivityService.RemainingSeconds : 30f,
                TabDoodle => _ctx.DoodleActivityService != null ? _ctx.DoodleActivityService.RemainingSeconds : 60f,
                TabTrivia => _ctx.StudyTriviaService != null ? _ctx.StudyTriviaService.RemainingSeconds : 60f,
                _ => _ctx.Bridge != null && _ctx.Bridge.IsRhythmCheerActive ? _ctx.Bridge.RhythmCheerController.RemainingSeconds : _selectedRhythmDurationSec
            };
            int wholeSec = Mathf.Max(0, Mathf.CeilToInt(rem));
            if (wholeSec == _lastTimerWholeSec && _activeTab == _lastTimerTab) return;
            _lastTimerWholeSec = wholeSec; _lastTimerTab = _activeTab;
            cv.DrawerTimerText.text = FormatCountdown(rem);
            if (_activeTab == TabRps) RefreshRpsUi();
            else if (_activeTab == TabTrivia) RefreshTriviaUi();
        }

        private void RefreshRpsUi()
        {
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            RpsMiniActivityService rps = _ctx?.RpsActivityService;
            if (cv == null || rps == null) return;

            if (cv.RpsScoreText != null) cv.RpsScoreText.text = $"YOU  {rps.UserWins}   —   {rps.MiyukiWins}  MIYUKI";
            if (cv.RpsRoundTimerText != null)
            {
                string roundStr = rps.RoundNumber > 0 ? $"Round {rps.RoundNumber} (Best of 3)" : "Best of 3";
                cv.RpsRoundTimerText.text = $"{roundStr}  •  {FormatCountdown(rps.RemainingSeconds)}";
            }
            if (cv.RpsMoveBadgeText != null)
            {
                string moveStr = rps.LastMiyukiMove != MiyukiHandSignKind.Neutral
                    ? $"Miyuki showed: {MiyukiHandPoseLibrary.ToDisplayName(rps.LastMiyukiMove)}"
                    : (rps.Phase == RpsActivityPhase.Countdown ? "Jan... Ken... Pon!" : "Miyuki is ready!");
                cv.RpsMoveBadgeText.text = moveStr;
            }
            if (cv.RpsStatusText != null) cv.RpsStatusText.text = rps.StatusLine;
            if (cv.RpsJpReactionText != null) cv.RpsJpReactionText.text = rps.LastReactionJp;
            if (cv.RpsBondXpText != null)
            {
                cv.RpsBondXpText.text = rps.LastBondXpAwarded > 0
                    ? $"+{rps.LastBondXpAwarded} Bond XP Earned!"
                    : "Best-of-3 awards Bond XP!";
            }
        }

        private void RefreshDoodleUi()
        {
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            DoodleGuessActivityService doodle = _ctx?.DoodleActivityService;
            if (cv == null || doodle == null) return;

            if (cv.DoodleCanvasImage != null && cv.DoodleCanvasImage.texture != doodle.CanvasTexture)
            {
                cv.DoodleCanvasImage.texture = doodle.CanvasTexture;
            }
            if (cv.DoodlePromptText != null)
            {
                cv.DoodlePromptText.text = doodle.CurrentPromptSolved
                    ? $"Solved: {doodle.TargetPrompt}!"
                    : $"Draw: {doodle.TargetPrompt}";
            }
            if (cv.DoodleModeBadgeText != null) cv.DoodleModeBadgeText.text = doodle.LastGuessSource;
            if (cv.DoodleGuessText != null) cv.DoodleGuessText.text = $"Miyuki: {doodle.LastGuessLine}";
        }

        private void RefreshTriviaUi()
        {
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            StudyTriviaActivityService trivia = _ctx?.StudyTriviaService;
            if (cv == null || trivia == null) return;

            int qDisp = Mathf.Clamp(trivia.CurrentQuestionIndex + 1, 1, trivia.TotalQuestions);
            if (cv.TriviaProgressText != null)
                cv.TriviaProgressText.text = trivia.IsComplete
                    ? $"Done {trivia.CorrectCount}/{trivia.TotalQuestions}  •  Max {trivia.MaxStreak}x"
                    : $"Q {qDisp}/{trivia.TotalQuestions}  •  Streak {trivia.CurrentStreak}x  •  {FormatCountdown(trivia.RemainingSeconds)}";
            if (cv.TriviaSourceBadgeText != null) cv.TriviaSourceBadgeText.text = trivia.UsedOfflineFallbackDeck ? "Cozy Deck" : "RAG Vault";

            RagQuizCardDto card = trivia.CurrentCard;
            if (cv.TriviaQuestionText != null)
                cv.TriviaQuestionText.text = card != null
                    ? card.question
                    : (trivia.IsComplete
                        ? $"Blitz Finished! You scored {trivia.CorrectCount} / {trivia.TotalQuestions} with a {trivia.MaxStreak}x best streak!"
                        : "Press Start 5-Q Blitz to begin a rapid study trivia session!");

            for (int i = 0; i < cv.TriviaChoiceButtons.Count; i++)
            {
                bool hasOpt = card != null && card.options != null && i < card.options.Count;
                cv.TriviaChoiceButtons[i].gameObject.SetActive(hasOpt);
                if (hasOpt && i < cv.TriviaChoiceLabels.Count) cv.TriviaChoiceLabels[i].text = $"{(char)('A' + i)}.  {card.options[i]}";
            }

            if (cv.TriviaFeedbackText != null)
            {
                cv.TriviaFeedbackText.text = trivia.LastFeedbackText;
                cv.TriviaFeedbackText.color = trivia.LastAnswerCorrect == true ? DesktopUiTheme.AccentEmerald : (trivia.LastAnswerCorrect == false ? DesktopUiTheme.AccentAmber : DesktopUiTheme.TextPrimary);
            }
            if (cv.TriviaStartLabel != null) cv.TriviaStartLabel.text = trivia.IsActive && !trivia.IsComplete ? "Restart Blitz" : "Start 5-Q Blitz";
            if (cv.TriviaBondXpText != null) cv.TriviaBondXpText.text = trivia.LastBondXpAwarded > 0 ? $"+{trivia.LastBondXpAwarded} Bond XP Earned!" : "5 questions • Bond XP";
        }

        private void RefreshRhythmHudUi()
        {
            CozyActivitiesView cv = _ctx?.View?.CozyActivitiesView;
            MiyukiRhythmCheerController rc = _ctx?.Bridge?.RhythmCheerController;
            if (cv == null || rc == null || !rc.IsActive) return;

            int bpm = Mathf.RoundToInt(rc.ActiveBpm);
            if (cv.RhythmHudBpmText != null && bpm != _lastRhythmBpm) { _lastRhythmBpm = bpm; cv.RhythmHudBpmText.text = $"CHEER • {bpm} BPM"; }
            if (cv.RhythmHudJudgmentText != null && rc.LastJudgment != _lastRhythmJudgment)
            {
                _lastRhythmJudgment = rc.LastJudgment;
                (string jText, Color jCol) = rc.LastJudgment switch
                {
                    RhythmHitJudgment.Perfect => ("PERFECT!", DesktopUiTheme.AccentAmber),
                    RhythmHitJudgment.Great => ("GREAT!", DesktopUiTheme.AccentCyan),
                    RhythmHitJudgment.Good => ("GOOD", DesktopUiTheme.AccentEmerald),
                    RhythmHitJudgment.Miss => ("MISS", DesktopUiTheme.AccentDanger),
                    _ => ("ON BEAT!", DesktopUiTheme.TextMuted)
                };
                cv.RhythmHudJudgmentText.text = jText;
                cv.RhythmHudJudgmentText.color = jCol;
            }
            if (cv.RhythmHudComboText != null && (rc.CurrentCombo != _lastRhythmCombo || rc.ActiveComboTier != _lastRhythmTier))
            {
                _lastRhythmCombo = rc.CurrentCombo; _lastRhythmTier = rc.ActiveComboTier;
                string tierTag = rc.ActiveComboTier >= 3 ? " • FEVER!" : (rc.ActiveComboTier >= 2 ? " • SHINE!" : (rc.ActiveComboTier >= 1 ? " • CHEER!" : string.Empty));
                cv.RhythmHudComboText.text = $"{rc.CurrentCombo}x COMBO{tierTag}";
                cv.RhythmHudComboText.color = rc.ActiveComboTier >= 3 ? DesktopUiTheme.AccentAmber : DesktopUiTheme.AccentRose;
            }
            int accPct = Mathf.RoundToInt(rc.Accuracy01 * 100f);
            int remSec = Mathf.Max(0, Mathf.CeilToInt(rc.RemainingSeconds));
            if (cv.RhythmHudStatsText != null && (rc.Score != _lastRhythmScore || accPct != _lastRhythmAcc || remSec != _lastRhythmRemSec))
            {
                _lastRhythmScore = rc.Score; _lastRhythmAcc = accPct; _lastRhythmRemSec = remSec;
                cv.RhythmHudStatsText.text = $"{rc.Score} pts • {accPct}% • {FormatCountdown(rc.RemainingSeconds)}";
            }

            float halfWidth = cv.RhythmBeatTrackRect != null ? Mathf.Max(80f, cv.RhythmBeatTrackRect.rect.width * 0.45f) : 140f;
            float beatFrac = Mathf.Repeat(rc.CurrentBeatFloat, 1f);
            float pulse = Mathf.Exp(-beatFrac * 5.0f);
            if (cv.RhythmHitZoneGlow != null)
            {
                float ringScale = 1.0f + pulse * 0.36f;
                cv.RhythmHitZoneGlow.rectTransform.localScale = new Vector3(ringScale, ringScale, 1f);
                cv.RhythmHitZoneGlow.color = rc.ActiveComboTier >= 2
                    ? Color.Lerp(DesktopUiTheme.AccentCyan, DesktopUiTheme.AccentAmber, 0.55f + pulse * 0.45f)
                    : Color.Lerp(DesktopUiTheme.AccentCyan, Color.white, pulse * 0.6f);
            }

            int pairCount = cv.RhythmBeatPips.Count / 2;
            for (int p = 0; p < pairCount; p++)
            {
                float progress = Mathf.Repeat(beatFrac + p / (float)pairCount, 1f);
                float dist = (1f - progress) * halfWidth;
                float alpha = Mathf.Sin(progress * Mathf.PI);
                int l = p * 2, r = l + 1;
                cv.RhythmBeatPips[l].anchoredPosition = new Vector2(-dist, 0f);
                cv.RhythmBeatPips[r].anchoredPosition = new Vector2(dist, 0f);
                if (l < cv.RhythmBeatPipImages.Count) { Color c = DesktopUiTheme.AccentRose; c.a = Mathf.Clamp01(0.25f + alpha * 0.75f); cv.RhythmBeatPipImages[l].color = c; }
                if (r < cv.RhythmBeatPipImages.Count) { Color c = DesktopUiTheme.AccentCyan; c.a = Mathf.Clamp01(0.25f + alpha * 0.75f); cv.RhythmBeatPipImages[r].color = c; }
            }
        }

        private static void SetTabHighlight(Image bg, bool selected) { if (bg != null) bg.color = selected ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg; }
        private static void StyleChoicePill(Button btn, bool selected) { Image img = btn != null ? btn.GetComponent<Image>() : null; if (img != null) img.color = selected ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg; }
        private static string FormatCountdown(float seconds) { int s = Mathf.Max(0, Mathf.CeilToInt(seconds)); return $"{s / 60}:{s % 60:00}"; }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_ctx?.RpsActivityService != null) _ctx.RpsActivityService.OnStateChanged -= RefreshRpsUi;
            if (_ctx?.DoodleActivityService != null)
            {
                _ctx.DoodleActivityService.OnCanvasUpdated -= RefreshDoodleUi;
                _ctx.DoodleActivityService.OnStateChanged -= RefreshDoodleUi;
            }
            if (_ctx?.StudyTriviaService != null) _ctx.StudyTriviaService.OnStateChanged -= RefreshTriviaUi;
            if (_ctx?.Bridge != null) _ctx.Bridge.RhythmCheerController.OnSessionCompleted -= HandleRhythmCompleted;
            CloseDrawer();
        }
    }
}

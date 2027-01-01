using System;
using JoyfulPascal.Desktop.Activities;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    internal sealed partial class CozyActivitiesController
    {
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
    }
}

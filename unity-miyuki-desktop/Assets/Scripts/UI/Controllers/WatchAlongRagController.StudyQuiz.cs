using System;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    internal sealed partial class WatchAlongRagController
    {
        private Task OnAddDocClickedAsync()
        {
            if (_ctx?.WindowAdapter == null || _ctx.RagStudyService == null || _ctx.IsShutdown) return Task.CompletedTask;
            _ctx.ResetPointerIdle();

            string path = _ctx.WindowAdapter.OpenFileDialog(
                "Add Study Document",
                "Study Docs (*.pdf;*.md;*.txt;*.cs;*.py;*.kt;*.json)|*.pdf;*.md;*.txt;*.cs;*.py;*.kt;*.json|All Files (*.*)|*.*",
                "pdf,md,txt,cs,py,kt,json");
            if (string.IsNullOrWhiteSpace(path)) return Task.CompletedTask;

            RagDocumentRecordDto doc = _ctx.RagStudyService.IngestFile(path, out string err);
            WatchAlongRagModalView v = _ctx.View?.WatchAlongRagView;
            if (v?.RagAnswerText != null)
            {
                v.RagAnswerText.text = doc != null
                    ? $"Indexed {doc.fileName} ({doc.chunkCount} chunks). Ready for Study Q&A and Quizzes!"
                    : $"Could not index document: {err}";
                v.RagAnswerText.color = doc != null ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentDanger;
            }
            SyncFromState();
            return Task.CompletedTask;
        }

        private void OnToggleRagChatClicked()
        {
            LocalRagStudyService rag = _ctx?.RagStudyService;
            if (rag == null) return;
            _ctx.ResetPointerIdle();
            rag.SetRagChatContextEnabled(!rag.IsRagChatContextEnabled);
            SyncFromState();
        }

        private void OnRemoveDocClicked(string docId)
        {
            _ctx?.ResetPointerIdle();
            if (_ctx?.RagStudyService == null) return;
            bool removed = _ctx.RagStudyService.RemoveDocument(docId);
            if (removed && _currentQuizCard != null && string.Equals(_currentQuizCard.docId, docId, StringComparison.OrdinalIgnoreCase))
            {
                _currentQuizCard = null;
                _quizAnswered = false;
                WatchAlongRagModalView v = _ctx.View?.WatchAlongRagView;
                if (v?.QuizQuestionText != null) v.QuizQuestionText.text = "Click Quiz Me to generate a study flashcard from your indexed docs.";
                if (v?.QuizAnswerText != null) v.QuizAnswerText.text = string.Empty;
                if (v?.QuizOptionsGridRoot != null) v.QuizOptionsGridRoot.SetActive(false);
                StudioWatchAlongRagBuilder.ResetFsrsRatingButtons(v, SetButtonHighlight);
            }
            SyncStudyRagTab(_ctx.View?.WatchAlongRagView); _vaultGraphSection?.SyncFromState();
        }

        private async Task OnAskRagClickedAsync()
        {
            WatchAlongRagModalView v = _ctx?.View?.WatchAlongRagView;
            LocalRagStudyService rag = _ctx?.RagStudyService;
            if (v == null || rag == null || _ctx.IsShutdown) return;

            _ctx.ResetPointerIdle();
            string question = v.RagQuestionInput != null ? v.RagQuestionInput.text : string.Empty;
            if (string.IsNullOrWhiteSpace(question)) return;

            long seq = ++_ragQuerySeq;
            if (v.RagAnswerText != null)
            {
                v.RagAnswerText.text = "Searching study notes...";
                v.RagAnswerText.color = DesktopUiTheme.AccentCyan;
            }

            LlmChatResponse resp = await rag.AskDocumentQuestionAsync(question, ct: _ctx.ShutdownToken);
            if (_ctx.IsShutdown || _ctx.View == null || _ragQuerySeq != seq) return;

            if (v.RagQuestionInput != null) v.RagQuestionInput.text = string.Empty;
            if (v.RagAnswerText != null)
            {
                v.RagAnswerText.text = resp != null && !string.IsNullOrWhiteSpace(resp.CleanText)
                    ? resp.CleanText
                    : "No matching passage found in your indexed documents.";
                v.RagAnswerText.color = DesktopUiTheme.TextPrimary;
            }
        }

        private async Task SummarizeDocAsync(string docId)
        {
            WatchAlongRagModalView v = _ctx?.View?.WatchAlongRagView;
            LocalRagStudyService rag = _ctx?.RagStudyService;
            if (v == null || rag == null || _ctx.IsShutdown) return;

            _ctx.ResetPointerIdle();
            long seq = ++_ragQuerySeq;
            if (v.RagAnswerText != null)
            {
                v.RagAnswerText.text = "Summarizing document...";
                v.RagAnswerText.color = DesktopUiTheme.AccentCyan;
            }

            LlmChatResponse resp = await rag.SummarizeDocumentAsync(docId, _ctx.ShutdownToken);
            if (_ctx.IsShutdown || _ctx.View == null || _ragQuerySeq != seq) return;

            if (v.RagAnswerText != null)
            {
                bool hasText = resp != null && !string.IsNullOrWhiteSpace(resp.CleanText);
                v.RagAnswerText.text = hasText ? resp.CleanText : "Could not generate a summary for that study document.";
                v.RagAnswerText.color = hasText ? DesktopUiTheme.TextPrimary : DesktopUiTheme.TextMuted;
            }
        }

        private void GenerateQuizCard(string docId, string conceptId = null)
        {
            WatchAlongRagModalView v = _ctx?.View?.WatchAlongRagView;
            LocalRagStudyService rag = _ctx?.RagStudyService;
            if (v == null || rag == null) return;

            _ctx.ResetPointerIdle();
            _currentQuizCard = !string.IsNullOrWhiteSpace(conceptId)
                ? rag.GenerateQuizCardForConcept(conceptId)
                : rag.GenerateQuizCard(docId);
            _quizAnswered = false;

            if (_currentQuizCard == null)
            {
                if (v.QuizQuestionText != null) v.QuizQuestionText.text = "Add a study document first to generate quiz cards.";
                if (v.QuizAnswerText != null) v.QuizAnswerText.text = string.Empty;
                if (v.QuizOptionsGridRoot != null) v.QuizOptionsGridRoot.SetActive(false);
                StudioWatchAlongRagBuilder.ResetFsrsRatingButtons(v, SetButtonHighlight);
                return;
            }

            if (v.QuizQuestionText != null) v.QuizQuestionText.text = _currentQuizCard.question;
            if (v.QuizAnswerText != null)
            {
                v.QuizAnswerText.text = _currentQuizCard.hint;
                v.QuizAnswerText.color = DesktopUiTheme.TextMuted;
            }
            SyncQuizOptionButtons(v, _currentQuizCard);
            StudioWatchAlongRagBuilder.ResetFsrsRatingButtons(v, SetButtonHighlight);
            UpdateQuizScoreReadout(v, rag);
        }

        private static void SyncQuizOptionButtons(WatchAlongRagModalView v, RagQuizCardDto card)
        {
            if (v?.QuizOptionsGridRoot == null) return;
            bool hasOptions = card?.options != null && card.options.Count > 0;
            v.QuizOptionsGridRoot.SetActive(hasOptions);
            if (!hasOptions) return;
            string[] letters = { "A", "B", "C", "D" };
            for (int i = 0; i < v.QuizOptionButtons.Count; i++)
            {
                bool active = i < card.options.Count;
                v.QuizOptionButtons[i].gameObject.SetActive(active);
                if (!active) continue;
                SetButtonHighlight(v.QuizOptionButtons[i], false, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
                if (i < v.QuizOptionLabels.Count && v.QuizOptionLabels[i] != null)
                {
                    string opt = card.options[i] ?? string.Empty;
                    if (opt.Length > 18) opt = opt.Substring(0, 15) + "...";
                    v.QuizOptionLabels[i].text = $"{letters[i]}: {opt}";
                }
            }
        }

        private void OnQuizOptionClicked(int optionIndex)
        {
            WatchAlongRagModalView v = _ctx?.View?.WatchAlongRagView;
            LocalRagStudyService rag = _ctx?.RagStudyService;
            if (v == null || rag == null || _quizAnswered || _currentQuizCard?.options == null) return;
            if (optionIndex < 0 || optionIndex >= _currentQuizCard.options.Count) return;

            _quizAnswered = true;
            string chosen = _currentQuizCard.options[optionIndex];
            bool correct = rag.EvaluateQuizAnswer(_currentQuizCard, chosen);
            if (optionIndex < v.QuizOptionButtons.Count)
            {
                SetButtonHighlight(v.QuizOptionButtons[optionIndex], true,
                    correct ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentDanger, DesktopUiTheme.TextPrimary);
            }
            if (v.QuizAnswerText != null)
            {
                v.QuizAnswerText.text = correct
                    ? $"Correct! Answer: {_currentQuizCard.answer}"
                    : $"Review again — Answer: {_currentQuizCard.answer}";
                v.QuizAnswerText.color = correct ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentAmber;
            }
            UpdateQuizScoreReadout(v, rag);
        }

        private void OnQuizFsrsRated(FsrsRating rating)
        {
            WatchAlongRagModalView v = _ctx?.View?.WatchAlongRagView;
            LocalRagStudyService rag = _ctx?.RagStudyService;
            if (v == null || rag == null || _quizAnswered) return;
            if (_currentQuizCard == null)
            {
                if (v.QuizAnswerText != null)
                {
                    v.QuizAnswerText.text = "Click Quiz Me first to generate a flashcard.";
                    v.QuizAnswerText.color = DesktopUiTheme.TextMuted;
                }
                return;
            }

            _quizAnswered = true;
            FsrsCardStateDto updated = rag.ReviewQuizCard(_currentQuizCard, rating);
            StudioWatchAlongRagBuilder.ResetFsrsRatingButtons(v, SetButtonHighlight);
            Color tone = rating switch
            {
                FsrsRating.Again => DesktopUiTheme.AccentDanger,
                FsrsRating.Hard => DesktopUiTheme.AccentAmber,
                FsrsRating.Easy => DesktopUiTheme.AccentCyan,
                _ => DesktopUiTheme.AccentEmerald
            };
            Button chosenBtn = rating switch
            {
                FsrsRating.Again => v.QuizRateAgainButton,
                FsrsRating.Hard => v.QuizRateHardButton,
                FsrsRating.Easy => v.QuizRateEasyButton,
                _ => v.QuizRateGoodButton
            };
            SetButtonHighlight(chosenBtn, true, tone, tone);

            if (v.QuizAnswerText != null)
            {
                string nextLabel = updated != null
                    ? WatchAlongRagModalView.FormatFsrsInterval(updated.dueUtcMs - updated.lastReviewUtcMs)
                    : string.Empty;
                string suffix = string.IsNullOrEmpty(nextLabel) ? string.Empty : $" (next: {nextLabel})";
                v.QuizAnswerText.text = $"{rating}{suffix} • Answer: {_currentQuizCard.answer}";
                v.QuizAnswerText.color = tone;
            }
            UpdateQuizScoreReadout(v, rag);
        }

        private static void UpdateQuizScoreReadout(WatchAlongRagModalView v, LocalRagStudyService rag)
        {
            if (v == null || rag == null) return;
            (int correct, int total) = rag.GetQuizStats();
            StudioWatchAlongRagBuilder.UpdateQuizScoreAndDueBadge(v, correct, total, rag.GetDueCardCount());
        }

        private void OnQuizRevealClicked()
        {
            WatchAlongRagModalView v = _ctx?.View?.WatchAlongRagView;
            if (v == null) return;
            if (_currentQuizCard == null)
            {
                GenerateQuizCard(null);
                return;
            }

            if (v.QuizAnswerText != null)
            {
                v.QuizAnswerText.text = $"Answer: {_currentQuizCard.answer}";
                v.QuizAnswerText.color = DesktopUiTheme.AccentCyan;
            }
        }
    }
}

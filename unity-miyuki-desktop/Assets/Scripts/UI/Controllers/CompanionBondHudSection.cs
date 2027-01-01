using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Manages the top-center Living Mood / Energy / Bond HUD badge:
    /// displays live circadian slot, mood, energy %, and bond level, lets the user preview
    /// routine slots or launch unlocked Bond Story episodes, and cleanly hides during
    /// Option 1 Visible-Hands ASMR, Zen mode, Cinema HUD hide, and Overlay mode.
    /// </summary>
    internal sealed class CompanionBondHudSection : IUiSectionController
    {
        private DesktopUiControllerContext _ctx;
        private string _lastRenderedSummary = string.Empty;
        private bool _hasRenderedOnce;
        private CircadianRoutineSlot _lastRenderedSlot;
        private CompanionMoodKind _lastRenderedMood;
        private int _lastRenderedEnergyPct = -1;
        private int _lastRenderedBondLevel = -1;
        private int _lastRenderedRewardCount = -1;
        private bool _lastBondButtonVisible;
        private int _bondEpisodeCycleCursor = -1;
        private int _lastUnlockedBondCount;
        private bool _isBound;

        public void Bind(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
            CompanionBondHudView bv = _ctx?.View?.BondHudView;
            if (bv == null) return;

            bv.RoutineCycleButton?.onClick.AddListener(HandleCycleRoutineClicked);
            bv.BondEpisodeButton?.onClick.AddListener(HandlePlayBondEpisodeClicked);

            if (_ctx.EventBus != null && !_isBound)
            {
                _ctx.EventBus.Subscribe<CompanionBondStateChangedEvent>(HandleBondStateChanged);
                _isBound = true;
            }

            RefreshFromState(force: true);
        }

        public void Dispose()
        {
            if (_isBound && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<CompanionBondStateChangedEvent>(HandleBondStateChanged);
                _isBound = false;
            }
        }

        public void RefreshFromState(bool force = false)
        {
            CompanionBondHudView bv = _ctx?.View?.BondHudView;
            if (bv == null) return;

            if (!force && _ctx.BondAndRoutine != null)
            {
                CircadianRoutineSlot curSlot = _ctx.BondAndRoutine.CurrentRoutineSlot;
                CompanionMoodKind curMood = _ctx.BondAndRoutine.CurrentMood;
                int curEnergyPct = Mathf.RoundToInt(Mathf.Clamp01(_ctx.BondAndRoutine.CurrentEnergy01) * 100f);
                int curBondLevel = _ctx.BondAndRoutine.CurrentBondLevel;
                int curRewardCount = _ctx.BondAndRoutine.UnlockedRewardCount;
                if (_hasRenderedOnce &&
                    curSlot == _lastRenderedSlot &&
                    curMood == _lastRenderedMood &&
                    curEnergyPct == _lastRenderedEnergyPct &&
                    curBondLevel == _lastRenderedBondLevel &&
                    curRewardCount == _lastRenderedRewardCount)
                {
                    return;
                }
            }

            CompanionBondStateDto state = _ctx.BondAndRoutine != null
                ? _ctx.BondAndRoutine.CurrentStateSnapshot
                : (_ctx.Storage != null ? _ctx.Storage.LoadCompanionBondState() : CompanionBondStateDto.CreateDefault());

            CircadianRoutineSlot slot = _ctx.BondAndRoutine != null
                ? _ctx.BondAndRoutine.CurrentRoutineSlot
                : CircadianRoutineSchedule.ResolveSlot(
                    DateTime.Now,
                    CircadianRoutineSchedule.ParseRoutineOverride(state.routineOverride));

            CompanionMoodKind mood = CircadianRoutineSchedule.ParseMood(state.mood);
            _hasRenderedOnce = true;
            _lastRenderedSlot = slot;
            _lastRenderedMood = mood;
            _lastRenderedEnergyPct = Mathf.RoundToInt(Mathf.Clamp01(state.energy01) * 100f);
            _lastRenderedBondLevel = state.bondLevel;
            _lastRenderedRewardCount = state.unlockedRewardIds != null ? state.unlockedRewardIds.Count : 0;
            string summary = CircadianRoutineSchedule.FormatBadgeSummary(slot, mood, state.energy01, state.bondLevel);

            if (force || !string.Equals(summary, _lastRenderedSummary, StringComparison.Ordinal))
            {
                _lastRenderedSummary = summary;
                if (bv.SummaryText != null)
                {
                    bv.SummaryText.text = summary;
                }
            }

            Color accent = ResolveMoodAccentColor(mood);
            if (bv.MoodDotImage != null)
            {
                bv.MoodDotImage.color = accent;
            }
            if (bv.EnergyBarFill != null)
            {
                bv.EnergyBarFill.color = accent;
                RectTransform fillRt = bv.EnergyBarFill.rectTransform;
                fillRt.anchorMax = new Vector2(Mathf.Clamp(state.energy01, 0.05f, 1f), 1f);
            }

            List<StoryEpisode> unlockedBonds = CollectUnlockedBondEpisodes(state);
            bool showBondBtn = unlockedBonds.Count > 0;
            if (unlockedBonds.Count != _lastUnlockedBondCount)
            {
                _lastUnlockedBondCount = unlockedBonds.Count;
                _bondEpisodeCycleCursor = unlockedBonds.Count - 1;
            }
            if (force || showBondBtn != _lastBondButtonVisible)
            {
                _lastBondButtonVisible = showBondBtn;
                if (bv.BondEpisodeButton != null)
                {
                    bv.BondEpisodeButton.gameObject.SetActive(showBondBtn);
                }
            }
            if (showBondBtn && bv.BondEpisodeLabel != null)
            {
                int idx = Math.Clamp(_bondEpisodeCycleCursor, 0, unlockedBonds.Count - 1);
                bv.BondEpisodeLabel.text = $"Ep Lv.{unlockedBonds[idx].RequiredBondLevel}";
            }
        }

        public void ApplyVisibilityAndAlpha(float cornerHudAlpha, bool isZenMode, bool isCinemaModeActive)
        {
            CompanionBondHudView bv = _ctx?.View?.BondHudView;
            if (bv?.Root == null) return;

            bool isOverlay = _ctx.WindowController != null && _ctx.WindowController.CurrentMode != DesktopWindowMode.Studio;
            bool isAsmr = _ctx.Bridge != null && (
                _ctx.Bridge.IsAsmrHeadRestActive ||
                (_ctx.Bridge.CameraDirector != null && _ctx.Bridge.CameraDirector.CurrentView == CameraViewAngle.DeskHeadRestAsmr));

            if (isOverlay || isZenMode || isAsmr)
            {
                if (bv.Root.activeSelf) bv.Root.SetActive(false);
                if (bv.Group != null)
                {
                    bv.Group.alpha = 0f;
                    bv.Group.interactable = false;
                    bv.Group.blocksRaycasts = false;
                }
                return;
            }

            if (!bv.Root.activeSelf) bv.Root.SetActive(true);

            bool isBondStoryActive = _ctx.StoryController != null &&
                                     _ctx.StoryController.IsStoryActive &&
                                     _ctx.StoryController.ActiveEpisode != null &&
                                     _ctx.StoryController.ActiveEpisode.IsBondEpisode;

            float effectiveAlpha = isBondStoryActive
                ? 1.0f
                : (isCinemaModeActive ? cornerHudAlpha : Mathf.Clamp01(cornerHudAlpha));
            bool interactive = effectiveAlpha > 0.25f;

            if (bv.Group != null)
            {
                bv.Group.alpha = effectiveAlpha;
                bv.Group.interactable = interactive;
                bv.Group.blocksRaycasts = interactive;
            }
        }

        private void HandleCycleRoutineClicked()
        {
            _ctx?.OnResetPointerIdle?.Invoke();
            if (_ctx?.BondAndRoutine == null) return;
            _ctx.BondAndRoutine.CycleRoutineOverride();
            RefreshFromState(force: true);
        }

        private void HandlePlayBondEpisodeClicked()
        {
            _ctx?.OnResetPointerIdle?.Invoke();
            if (_ctx?.StoryController == null) return;
            CompanionBondStateDto state = _ctx.BondAndRoutine != null
                ? _ctx.BondAndRoutine.CurrentStateSnapshot
                : (_ctx.Storage != null ? _ctx.Storage.LoadCompanionBondState() : CompanionBondStateDto.CreateDefault());
            List<StoryEpisode> unlocked = CollectUnlockedBondEpisodes(state);
            if (unlocked.Count == 0) return;

            int idx = (_bondEpisodeCycleCursor >= 0 && _bondEpisodeCycleCursor < unlocked.Count)
                ? _bondEpisodeCycleCursor
                : unlocked.Count - 1;
            StoryEpisode ep = unlocked[idx];
            _ctx.StoryController.TryStartEpisodeWithBondCheck(ep.EpisodeId, state);

            // Cycle to the next unlocked bond episode for subsequent clicks so Lv.2, Lv.4, and Lv.6 are all directly playable
            _bondEpisodeCycleCursor = (idx + 1) % unlocked.Count;
            if (_ctx?.View?.BondHudView?.BondEpisodeLabel != null)
            {
                _ctx.View.BondHudView.BondEpisodeLabel.text = $"Ep Lv.{unlocked[_bondEpisodeCycleCursor].RequiredBondLevel}";
            }
        }

        private void HandleBondStateChanged(CompanionBondStateChangedEvent evt)
        {
            RefreshFromState(force: true);
        }

        private List<StoryEpisode> CollectUnlockedBondEpisodes(CompanionBondStateDto state)
        {
            var unlocked = new List<StoryEpisode>(4);
            if (_ctx?.StoryController == null) return unlocked;
            IReadOnlyList<StoryEpisode> bondEps = _ctx.StoryController.GetBondEpisodes();
            for (int i = 0; i < bondEps.Count; i++)
            {
                StoryEpisode ep = bondEps[i];
                if (_ctx.StoryController.IsEpisodeUnlocked(ep.EpisodeId, state))
                {
                    unlocked.Add(ep);
                }
            }
            unlocked.Sort((a, b) => a.RequiredBondLevel.CompareTo(b.RequiredBondLevel));
            return unlocked;
        }

        private static Color ResolveMoodAccentColor(CompanionMoodKind mood)
        {
            return mood switch
            {
                CompanionMoodKind.Joyful => new Color(0.98f, 0.80f, 0.34f, 1f),
                CompanionMoodKind.Playful => new Color(0.96f, 0.56f, 0.78f, 1f),
                CompanionMoodKind.Focused => DesktopUiTheme.AccentCyan,
                CompanionMoodKind.Shy => new Color(0.98f, 0.62f, 0.68f, 1f),
                CompanionMoodKind.Sleepy => new Color(0.68f, 0.72f, 0.98f, 1f),
                _ => new Color(0.54f, 0.90f, 0.80f, 1f)
            };
        }
    }
}

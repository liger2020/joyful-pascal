using System;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Desktop;
using UnityEngine;

namespace JoyfulPascal.Desktop.UI
{
    internal sealed partial class StudioHudAndStoryController
    {
        private void UpdateStudioCinemaAndZenPeekFade(float dt)
        {
            DesktopUiView view = _ctx?.View;
            if (view?.StudioHudRoot == null || !view.StudioHudRoot.activeSelf) return;

            bool pointerMoved = false;
            bool nearEdgeOrCornerCard = false;

            if (_ctx.TryGetClientPointerNormalized(out Vector2 pointerPx, out Vector2 clientSize))
            {
                if (_hasLastPointerPos && (pointerPx - _lastPointerPos).sqrMagnitude > 2.25f) pointerMoved = true;
                _lastPointerPos = pointerPx;
                _hasLastPointerPos = true;

                const float edgeMarginPx = 92f;
                nearEdgeOrCornerCard =
                    pointerPx.x <= edgeMarginPx ||
                    pointerPx.x >= clientSize.x - edgeMarginPx ||
                    pointerPx.y <= edgeMarginPx ||
                    pointerPx.y >= clientSize.y - edgeMarginPx;

                if (!nearEdgeOrCornerCard)
                {
                    Camera cam = view.Canvas != null ? view.Canvas.worldCamera : null;
                    nearEdgeOrCornerCard =
                        (view.StudioPomodoroRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioPomodoroRect, pointerPx, cam)) ||
                        (view.StudioClockRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioClockRect, pointerPx, cam)) ||
                        (view.WorkspaceModeView?.BarRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.WorkspaceModeView.BarRect, pointerPx, cam)) ||
                        (view.WorkspaceModeView?.ToyBarRect != null && view.WorkspaceModeView.ToyBarRect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(view.WorkspaceModeView.ToyBarRect, pointerPx, cam)) ||
                        (view.InteractiveRoomPropsView?.PropBarRect != null && view.InteractiveRoomPropsView.PropBarRect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(view.InteractiveRoomPropsView.PropBarRect, pointerPx, cam)) ||
                        (view.InteractiveRoomPropsView?.RoomAnchorBarRect != null && view.InteractiveRoomPropsView.RoomAnchorBarRect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(view.InteractiveRoomPropsView.RoomAnchorBarRect, pointerPx, cam)) ||
                        (view.StudioSquadPillRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioSquadPillRect, pointerPx, cam)) ||
                        (view.StudioWatchRagPillRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioWatchRagPillRect, pointerPx, cam)) ||
                        (view.CreativeStudioView?.PillRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.CreativeStudioView.PillRect, pointerPx, cam)) ||
                        (view.StudioMiniMusicRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioMiniMusicRect, pointerPx, cam)) ||
                        (view.StudioPillDockRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioPillDockRect, pointerPx, cam));
                }
            }

            if (pointerMoved || _ctx.ActiveDrawer != ActiveDrawer.None || _isZenMode) _pointerIdleSeconds = 0f;
            else if (!IsCinemaModeActive) _pointerIdleSeconds += dt;

            if (IsCinemaModeActive && !_isCinemaHudPinned && _ctx.ActiveDrawer == ActiveDrawer.None)
            {
                float targetAlpha = nearEdgeOrCornerCard ? 1.0f : CinemaCornerAlpha;
                _currentHudCornerAlpha = Mathf.MoveTowards(_currentHudCornerAlpha, targetAlpha, dt * 6.5f);
            }
            else if (_ctx.ActiveDrawer == ActiveDrawer.None && !_isZenMode && _pointerIdleSeconds >= ZenPeekIdleDelaySeconds)
            {
                _currentHudCornerAlpha = Mathf.MoveTowards(_currentHudCornerAlpha, ZenPeekCornerAlpha, dt * 2.5f);
            }
            else
            {
                _currentHudCornerAlpha = pointerMoved ? 1.0f : Mathf.MoveTowards(_currentHudCornerAlpha, 1.0f, dt * 7.5f);
            }

            ApplyCornerHudAlpha(_currentHudCornerAlpha);
        }

        private void ApplyCornerHudAlpha(float alpha)
        {
            _currentHudCornerAlpha = Mathf.Clamp01(alpha);
            bool interactive = _currentHudCornerAlpha > 0.25f;
            DesktopUiView view = _ctx?.View;
            bool storyActive = view?.StoryBarRoot != null && view.StoryBarRoot.activeSelf;
            float bottomAlpha = (storyActive && _currentHudCornerAlpha <= 0.10f) ? 0f : _currentHudCornerAlpha;

            ApplyGroupAlpha(view?.StudioPomodoroGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.WorkspaceModeView?.BarGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.StudioClockGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.StudioMiniMusicGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(view?.StudioPillDockGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(view?.WorkspaceModeView?.ToyBarGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(view?.InteractiveRoomPropsView?.PropBarGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(view?.InteractiveRoomPropsView?.RoomAnchorBarGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(view?.FloatingStoryIndicatorGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.StudioSquadPillGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.StudioWatchRagPillGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.CreativeStudioView?.PillGroup, _currentHudCornerAlpha, interactive);
            _bondHud.ApplyVisibilityAndAlpha(_currentHudCornerAlpha, _isZenMode, IsCinemaModeActive);
            _workspaceModes.ApplyCozyActivitiesAlpha(_currentHudCornerAlpha);
        }

        private static void ApplyGroupAlpha(CanvasGroup cg, float alpha, bool interactive)
        {
            if (cg == null) return;
            cg.alpha = alpha;
            cg.interactable = interactive;
            cg.blocksRaycasts = interactive;
        }

        private void UpdateStoryTypewriter(float dt)
        {
            DesktopUiView view = _ctx?.View;
            if (view?.StoryBarRoot == null || !view.StoryBarRoot.activeSelf || _storyTypewriterCompleted) return;

            _storyTypewriterElapsed += dt;
            float progress;
            AudioClip activeClip = _ctx.VoiceManager != null ? _ctx.VoiceManager.ActiveAudioClip : null;
            AudioSource voiceSrc = _ctx.VoiceManager != null ? _ctx.VoiceManager.VoiceAudioSource : null;
            if (activeClip != null && activeClip.length > 0.1f && voiceSrc != null && voiceSrc.isPlaying)
            {
                progress = Mathf.Clamp01(voiceSrc.time / Mathf.Max(0.15f, activeClip.length * 0.92f));
            }
            else
            {
                progress = Mathf.Clamp01(_storyTypewriterElapsed / Mathf.Max(0.25f, _storyTypewriterDuration));
                if (_ctx.VoiceManager != null && _ctx.VoiceManager.IsSpeaking && progress >= 0.92f)
                {
                    progress = Mathf.Min(progress, 0.96f);
                }
            }

            if (view.StoryEnglishText != null)
            {
                int enLen = view.StoryEnglishText.text != null ? view.StoryEnglishText.text.Length : 0;
                view.StoryEnglishText.maxVisibleCharacters = progress >= 1f
                    ? int.MaxValue
                    : Mathf.Clamp(Mathf.CeilToInt(enLen * progress), 0, enLen);
            }
            if (view.StoryJapaneseText != null)
            {
                int jpLen = view.StoryJapaneseText.text != null ? view.StoryJapaneseText.text.Length : 0;
                view.StoryJapaneseText.maxVisibleCharacters = progress >= 1f
                    ? int.MaxValue
                    : Mathf.Clamp(Mathf.CeilToInt(jpLen * progress), 0, jpLen);
            }

            if (progress >= 1f && (_ctx.VoiceManager == null || !_ctx.VoiceManager.IsSpeaking || _storyTypewriterElapsed >= _storyTypewriterDuration + 0.5f))
            {
                CompleteStoryTypewriterImmediate();
            }
        }

        private void UpdateStoryUi()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            bool active = _ctx.StoryController != null && _ctx.StoryController.IsStoryActive;
            bool showIndicator = _ctx.StoryController != null && !active && _ctx.StoryController.HasPendingIndicator;

            if (view.FloatingStoryIndicatorRoot != null)
            {
                view.FloatingStoryIndicatorRoot.SetActive(showIndicator && _workspaceModes.IsStoryPillAllowed);
            }
            if (view.StoryBarRoot == null) return;

            view.StoryBarRoot.SetActive(active);
            if (active) _ctx.OnHideSpeechBubble?.Invoke();
            if (!active)
            {
                _lastTypewriterBeatKey = string.Empty;
                _storyTypewriterCompleted = true;
                return;
            }

            StoryBeat beat = _ctx.StoryController.CurrentBeat;
            string beatKey = $"{_ctx.StoryController.ActiveEpisode?.EpisodeId}:{_ctx.StoryController.CurrentBeatIndex}";
            bool isNewBeat = !string.Equals(beatKey, _lastTypewriterBeatKey, StringComparison.Ordinal);

            if (view.StoryEpisodeTitleText != null) view.StoryEpisodeTitleText.text = $"STORY  •  {_ctx.StoryController.ActiveEpisode?.Title ?? "Miyuki"}";
            if (view.StoryEnglishText != null) view.StoryEnglishText.text = _ctx.StoryController.GetDisplayEnglishLine(beat);
            if (view.StoryJapaneseText != null) view.StoryJapaneseText.text = beat.JapaneseLine;

            if (isNewBeat)
            {
                _lastTypewriterBeatKey = beatKey;
                _storyTypewriterElapsed = 0f;
                int maxChars = Math.Max(beat.EnglishLine != null ? beat.EnglishLine.Length : 0, beat.JapaneseLine != null ? beat.JapaneseLine.Length : 0);
                _storyTypewriterDuration = Mathf.Clamp(maxChars / 38f, 1.15f, 4.2f);
                _storyTypewriterCompleted = maxChars == 0;
                if (view.StoryEnglishText != null) view.StoryEnglishText.maxVisibleCharacters = _storyTypewriterCompleted ? int.MaxValue : 0;
                if (view.StoryJapaneseText != null) view.StoryJapaneseText.maxVisibleCharacters = _storyTypewriterCompleted ? int.MaxValue : 0;
            }

            for (int i = 0; i < view.StoryChoiceButtons.Count; i++)
            {
                if (i < beat.Choices.Count)
                {
                    view.StoryChoiceButtons[i].gameObject.SetActive(true);
                    view.StoryChoiceLabels[i].text = beat.Choices[i].Label;
                }
                else
                {
                    view.StoryChoiceButtons[i].gameObject.SetActive(false);
                }
            }
        }

        private void UpdatePomodoroTipGlowPulse(float dt)
        {
            DesktopUiView view = _ctx?.View;
            PomodoroFocusController pomo = _ctx?.PomodoroController;
            if (view?.StudioPomoTipGlowImage == null || pomo == null) return;

            bool running = pomo.CurrentPhase != PomodoroPhase.Idle && !pomo.IsPaused;
            if (!running)
            {
                view.StudioPomoTipGlowImage.color = new Color(0.82f, 0.94f, 1.0f, 0.68f);
                view.StudioPomoTipGlowRect.localScale = Vector3.one;
                return;
            }

            _pomoTipPulsePhase += dt * 3.2f;
            float pulse = 0.5f + 0.5f * Mathf.Sin(_pomoTipPulsePhase);
            Color baseCol = pomo.CurrentPhase == PomodoroPhase.FocusWork ? DesktopUiTheme.AccentRose : DesktopUiTheme.AccentEmerald;
            view.StudioPomoTipGlowImage.color = Color.Lerp(baseCol, Color.white, 0.45f + 0.35f * pulse);
            float scale = 0.92f + 0.24f * pulse;
            view.StudioPomoTipGlowRect.localScale = new Vector3(scale, scale, 1f);
        }

        private void UpdateHoverDockFade(float dt)
        {
            DesktopUiView view = _ctx?.View;
            if (view?.HoverDockGroup == null || view.HoverDockRect == null) return;

            bool isHovered = false;
            if (_ctx.WindowController == null || !_ctx.WindowController.ClickThroughLocked)
            {
                if (_ctx.TryGetUnityClientPointer(out Vector2 unityPos))
                {
                    Camera cam = view.Canvas != null ? view.Canvas.worldCamera : null;
                    isHovered = RectTransformUtility.RectangleContainsScreenPoint(view.HoverDockRect, unityPos, cam);
                }
            }

            bool keepVisible = _hoverDockPinned ||
                               _ctx.ActiveDrawer != ActiveDrawer.None ||
                               (_ctx.WindowController != null && _ctx.WindowController.CurrentMode == DesktopWindowMode.Studio) ||
                               isHovered;

            float targetAlpha = keepVisible ? 1f : 0.14f;
            view.HoverDockGroup.alpha = Mathf.MoveTowards(view.HoverDockGroup.alpha, targetAlpha, dt * 6f);
        }
    }
}

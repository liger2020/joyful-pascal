using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    internal sealed partial class DesktopUiControllerContext
    {
        public void UpdateLlmStatusBadge(LlmConnectionState state, string label)
        {
            if (View == null) return;
            string safeLabel = string.IsNullOrWhiteSpace(label) ? "Offline Persona" : label;
            Color badgeColor = state switch
            {
                LlmConnectionState.Connected => DesktopUiTheme.AccentEmerald,
                LlmConnectionState.Discovering => DesktopUiTheme.AccentCyan,
                LlmConnectionState.Error => DesktopUiTheme.AccentDanger,
                _ => DesktopUiTheme.AccentAmber
            };

            if (View.ChatStatusBadgeText != null)
            {
                View.ChatStatusBadgeText.text = safeLabel;
                View.ChatStatusBadgeText.color = badgeColor;
            }
            if (View.AiTabLlmStatusText != null)
            {
                View.AiTabLlmStatusText.text = $"Status: {safeLabel}";
                View.AiTabLlmStatusText.color = badgeColor;
            }
            if (View.WizardLlmStatusText != null)
            {
                View.WizardLlmStatusText.text = $"LLM: {safeLabel}";
                View.WizardLlmStatusText.color = badgeColor;
            }
            if (View.ChatConnectLlmButton != null)
            {
                View.ChatConnectLlmButton.gameObject.SetActive(state != LlmConnectionState.Connected);
            }
        }

        public void UpdateVoiceEngineStatusReadout()
        {
            if (View?.VoiceEngineStatusText == null) return;
            VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(DesktopSettings?.voiceLanguage);
            string engineName = lang == VoiceLanguage.Japanese ? "VOICEVOX" : "Kokoro";
            string presetName = GetActiveVoicePresetDisplayName(lang);
            string sapiShort = FormatShortSapiName(VoiceManager?.ActiveVoiceName);

            string text;
            Color color;
            switch (LastVoiceEngineStatus)
            {
                case VoiceEngineStatus.Ready:
                    text = $"{engineName} Ready ({presetName})";
                    color = DesktopUiTheme.AccentEmerald;
                    break;
                case VoiceEngineStatus.Starting:
                    text = $"{engineName} Starting...";
                    color = DesktopUiTheme.AccentCyan;
                    break;
                case VoiceEngineStatus.FallbackSapi:
                    text = $"SAPI Fallback ({sapiShort})";
                    color = DesktopUiTheme.AccentAmber;
                    break;
                case VoiceEngineStatus.Unavailable:
                    text = string.IsNullOrWhiteSpace(LastVoiceEngineDetail)
                        ? $"{engineName} Unavailable (SAPI Fallback)"
                        : LastVoiceEngineDetail;
                    color = DesktopUiTheme.AccentDanger;
                    break;
                default:
                    text = DesktopSettings != null && !DesktopSettings.autoManageVoiceEngines
                        ? $"Voice Auto-Start Off (SAPI: {sapiShort})"
                        : $"{engineName} Stopped (SAPI: {sapiShort})";
                    color = DesktopUiTheme.AccentAmber;
                    break;
            }

            View.VoiceEngineStatusText.text = text;
            View.VoiceEngineStatusText.color = color;

            if (View.WizardVoiceStatusText != null)
            {
                View.WizardVoiceStatusText.text = $"Voice ({(lang == VoiceLanguage.Japanese ? "JP" : "EN")}): {text}";
                View.WizardVoiceStatusText.color = color;
            }
        }

        public void UpdateWhisperStatusReadout()
        {
            if (View?.WizardWhisperStatusText == null) return;
            string text;
            Color color;
            switch (LastWhisperStatus)
            {
                case WhisperSttStatus.Ready:
                    text = "Whisper STT: Ready (Loopback)";
                    color = DesktopUiTheme.AccentEmerald;
                    break;
                case WhisperSttStatus.Probing:
                    text = "Whisper STT: Checking...";
                    color = DesktopUiTheme.AccentCyan;
                    break;
                case WhisperSttStatus.Unavailable:
                    text = string.IsNullOrWhiteSpace(LastWhisperDetail)
                        ? "Whisper STT: Unavailable"
                        : $"Whisper STT: {LastWhisperDetail}";
                    color = DesktopUiTheme.AccentDanger;
                    break;
                default:
                    text = "Whisper STT: Idle";
                    color = DesktopUiTheme.AccentAmber;
                    break;
            }

            View.WizardWhisperStatusText.text = text;
            View.WizardWhisperStatusText.color = color;
        }

        public void UpdateLanguageControls()
        {
            if (View == null || DesktopSettings == null) return;
            VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(DesktopSettings.voiceLanguage);
            bool isJa = lang == VoiceLanguage.Japanese;

            if (View.DockLangLabel != null)
            {
                View.DockLangLabel.text = isJa ? "JP" : "EN";
                View.DockLangLabel.color = isJa ? DesktopUiTheme.AccentRose : DesktopUiTheme.AccentCyan;
            }
            if (View.VoiceLanguageLabel != null)
            {
                View.VoiceLanguageLabel.text = isJa
                    ? "Language: Japanese + EN Subs (VOICEVOX)"
                    : "Language: English (Kokoro)";
            }
            if (View.VoicePresetLabel != null)
            {
                View.VoicePresetLabel.text = $"Voice Preset: {GetActiveVoicePresetDisplayName(lang)}";
            }

            UpdateLivelinessButtons();
            UpdateBackdropPresetButtons();
            UpdateWorkPeriodAndWeatherButtons();
            OnUpdateRenderStyleButtonLabel?.Invoke();
        }

        public void UpdateWorkPeriodAndWeatherButtons()
        {
            string activePeriod = MiyukiEnvironmentDirector.ToWorkPeriodName(
                MiyukiEnvironmentDirector.ParseWorkPeriod(CompanionSettings?.workPeriod));
            HighlightButtonDictionary(View?.WorkPeriodButtons, activePeriod);

            string activeWeather = MiyukiEnvironmentDirector.ToWeatherPresetName(
                MiyukiEnvironmentDirector.ParseWeatherPreset(CompanionSettings?.weatherPreset));
            HighlightButtonDictionary(View?.WeatherPresetButtons, activeWeather);
        }

        public void UpdateBackdropPresetButtons()
        {
            string active = MiyukiBackdropController.NormalizePresetName(CompanionSettings?.backdropPreset);
            HighlightButtonDictionary(View?.BackdropPresetButtons, active);
        }

        public void UpdateLivelinessButtons()
        {
            string active = InteractionLivelinessProfile.Normalize(CompanionSettings?.interactionLiveliness);
            HighlightButtonDictionary(View?.LivelinessPresetButtons, active);
        }

        public static void BindButtonDictionary(Dictionary<string, Button> buttons, Action<string> onClick)
        {
            if (buttons == null || onClick == null) return;
            foreach (var kvp in buttons)
            {
                string key = kvp.Key;
                kvp.Value?.onClick.AddListener(() => onClick(key));
            }
        }

        public static void HighlightButtonDictionary(Dictionary<string, Button> buttons, string activeKey)
        {
            if (buttons == null) return;
            foreach (var kvp in buttons)
            {
                bool selected = string.Equals(kvp.Key, activeKey, StringComparison.OrdinalIgnoreCase);
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = selected ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }
        }

        public static void ValidateUrlFieldStatus(TextMeshProUGUI statusText, string candidateUrl)
        {
            if (statusText == null) return;
            if (LoopbackUrlValidator.TryValidate(candidateUrl, out _, out string err))
            {
                statusText.text = "Valid loopback URL";
                statusText.color = DesktopUiTheme.AccentEmerald;
            }
            else
            {
                statusText.text = err;
                statusText.color = DesktopUiTheme.AccentDanger;
            }
        }

        public string BuildCompanionTurnContextLine(string userPrompt, out LanternTurnEvaluation turnEval)
        {
            turnEval = null;
            string bondLine = BondAndRoutine?.BuildLlmContextLine() ?? string.Empty;
            if (LanternGuardrailsService == null) return bondLine;
            turnEval = LanternGuardrailsService.EvaluateUserTurn(userPrompt);
            string directive = turnEval?.LlmDirectiveLine ?? LanternGuardrailsService.BuildLlmDirectiveLine();
            if (string.IsNullOrWhiteSpace(directive)) return bondLine;
            return string.IsNullOrWhiteSpace(bondLine) ? directive : $"{bondLine} {directive}";
        }

        public bool IsStreamingSentenceAllowedForTts(string sentence, LanternTurnEvaluation turnEval)
        {
            if (turnEval != null && turnEval.NeedsCrisisSupport) return false;
            if (string.IsNullOrWhiteSpace(sentence)) return false;
            LanternGuardrailsPreferences prefs = LanternGuardrailsService?.GetStateSnapshot()?.preferences;
            return !LanternGuardrailsSolver.AuditCompanionReply(sentence, prefs).WasModified;
        }

        public async Task<(LlmChatResponse Response, bool ModifiedOrCrisis)> AuditAssistantResponseAsync(
            string userPrompt,
            LlmChatResponse response,
            LanternTurnEvaluation turnEval,
            CancellationToken ct)
        {
            if (response == null || LanternGuardrailsService == null) return (response, false);
            LanternReplyAuditResult enAudit = await LanternGuardrailsService.RunOptionalLocalReflectionPassAsync(userPrompt, response.CleanText, ct);
            LanternReplyAuditResult jpAudit = !string.IsNullOrWhiteSpace(response.SpokenJapaneseText)
                ? LanternGuardrailsService.AuditAndSanitizeAssistantReply(response.SpokenJapaneseText)
                : null;
            return ApplyReplyAuditToResponse(response, enAudit, jpAudit, turnEval);
        }

        private (LlmChatResponse Response, bool ModifiedOrCrisis) ApplyReplyAuditToResponse(
            LlmChatResponse response,
            LanternReplyAuditResult enAudit,
            LanternReplyAuditResult jpAudit,
            LanternTurnEvaluation turnEval)
        {
            bool enModified = enAudit != null && enAudit.WasModified;
            bool jpModified = jpAudit != null && jpAudit.WasModified;
            string finalClean = enModified ? enAudit.SanitizedReply : response.CleanText;
            string finalJp = jpModified ? jpAudit.SanitizedReply : (enModified ? string.Empty : response.SpokenJapaneseText);
            if (!enModified && jpModified && !string.IsNullOrWhiteSpace(finalJp))
            {
                finalClean = "I want to stay grounded and supportive—please rely on qualified professionals and real-world care whenever needed.";
            }

            LanternTurnEvaluation activeEval = turnEval ?? LanternGuardrailsService.GetLastEvaluation();
            bool appendCare = activeEval != null && activeEval.NeedsCrisisSupport &&
                              !string.IsNullOrWhiteSpace(activeEval.CompassPromptSuggestion) &&
                              !LanternGuardrailsSolver.ContainsHelplineGuidance(finalClean);
            if (appendCare)
            {
                finalClean = string.IsNullOrWhiteSpace(finalClean)
                    ? activeEval.CompassPromptSuggestion
                    : $"{finalClean}\n\n{activeEval.CompassPromptSuggestion}";
                finalJp = string.Empty;
            }
            bool changed = enModified || jpModified || appendCare;
            if (!changed) return (response, activeEval != null && activeEval.NeedsCrisisSupport);
            VoiceManager?.Stop();
            return (new LlmChatResponse(
                response.RawText,
                finalClean,
                appendCare ? "relaxed" : response.Emotion,
                appendCare ? "Nod" : response.Gesture,
                response.UsedFallback,
                enModified || jpModified ? $"{response.StatusNote} (Lantern grounded)" : response.StatusNote,
                response.TokensPerSec,
                response.ModelUsed,
                finalJp), true);
        }

        public bool TryGetUnityClientPointer(out Vector2 unityClientPos) =>
            TryGetClientPointerNormalized(out unityClientPos, out _);

        public bool TryGetClientPointerNormalized(out Vector2 pointerPx, out Vector2 clientSize)
        {
            if (WindowAdapter != null &&
                WindowAdapter.TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) &&
                cw > 0 && ch > 0 && cx >= 0 && cx < cw && cy >= 0 && cy < ch)
            {
                pointerPx = new Vector2(cx, ch - 1 - cy);
                clientSize = new Vector2(cw, ch);
                return true;
            }

            pointerPx = default;
            clientSize = default;
            return false;
        }

        public static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject childGo = parent.GetChild(i).gameObject;
                childGo.SetActive(false);
                childGo.transform.SetParent(null, worldPositionStays: false);
                DestroyObjectSafe(childGo);
            }
        }

        public static void DestroyObjectSafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        public static string ResolveExecutablePath()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try
            {
                string moduleFile = Process.GetCurrentProcess()?.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(moduleFile)) return moduleFile;
            }
            catch (Exception)
            {
                // Fall back to command line args below.
            }

            string[] args = Environment.GetCommandLineArgs();
            return args != null && args.Length > 0 ? args[0] : string.Empty;
#else
            return "MiyukiCompanion.exe";
#endif
        }
    }
}

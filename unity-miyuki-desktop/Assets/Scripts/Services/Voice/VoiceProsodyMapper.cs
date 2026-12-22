using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Maps English/Japanese voice presets, VOICEVOX speaker styles, and emotion-driven
    /// prosody deltas consistently across Kokoro, VOICEVOX, and Windows SAPI 5 backends.
    /// </summary>
    public static class VoiceProsodyMapper
    {
        public const string DefaultEnglishPreset = "miyuki_graceful";
        public const string DefaultJapanesePreset = "whitecul";

        private static readonly Regex ValidCustomPresetIdRegex =
            new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);
        private static readonly object CustomPresetGate = new object();
        private static readonly Dictionary<string, VoicePresetDescriptor> CustomVoicePresets =
            new Dictionary<string, VoicePresetDescriptor>(StringComparer.OrdinalIgnoreCase);

        private static readonly VoicePresetOption[] EnglishPresetList =
        {
            new VoicePresetOption("miyuki_graceful", "Miyuki Graceful", VoiceLanguage.English, "Poised and clear blend"),
            new VoicePresetOption("miyuki_warm", "Miyuki Warm", VoiceLanguage.English, "Gentle and affectionate blend"),
            new VoicePresetOption("miyuki_cool", "Miyuki Cool", VoiceLanguage.English, "Composed and crisp blend")
        };

        private static readonly VoicePresetOption[] RealisticEnglishPresetList =
        {
            new VoicePresetOption("aria_natural", "Aria Natural (Realistic)", VoiceLanguage.English, "Natural warm Kokoro blend"),
            new VoicePresetOption("claire_studio", "Claire Studio (Realistic)", VoiceLanguage.English, "Poised studio Kokoro blend"),
            new VoicePresetOption("elena_warm", "Elena Warm (Realistic)", VoiceLanguage.English, "Warm documentary Kokoro blend")
        };

        private static readonly VoicePresetOption[] AllEnglishPresetList =
        {
            EnglishPresetList[0],
            EnglishPresetList[1],
            EnglishPresetList[2],
            RealisticEnglishPresetList[0],
            RealisticEnglishPresetList[1],
            RealisticEnglishPresetList[2]
        };

        private static readonly VoicePresetOption[] JapanesePresetList =
        {
            new VoicePresetOption("whitecul", "WhiteCUL", VoiceLanguage.Japanese, "Clear expressive Japanese voice"),
            new VoicePresetOption("kyushu_sora", "Kyushu Sora", VoiceLanguage.Japanese, "Graceful dignified Japanese voice"),
            new VoicePresetOption("shikoku_metan", "Shikoku Metan", VoiceLanguage.Japanese, "Crisp bright Japanese voice")
        };

        private static readonly Dictionary<string, string[]> JapanesePresetSpeakerAliases =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "whitecul", new[] { "WhiteCUL" } },
                { "kyushu_sora", new[] { "九州そら", "Kyushu Sora" } },
                { "shikoku_metan", new[] { "四国めたん", "Shikoku Metan" } }
            };

        private static readonly Dictionary<string, string[]> EmotionToStylePreferences =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "happy", new[] { "たのしい", "あまあま", "セクシー", "ノーマル" } },
                { "sad", new[] { "かなしい", "びえーん", "ささやき", "ノーマル" } },
                { "relaxed", new[] { "ささやき", "あまあま", "ヒソヒソ", "ノーマル" } },
                { "angry", new[] { "ツンツン", "ノーマル" } },
                { "surprised", new[] { "たのしい", "びえーん", "あまあま", "ノーマル" } },
                { "neutral", new[] { "ノーマル" } }
            };

        private static readonly Dictionary<string, VoiceProsodyTuning> EmotionProsodyTable =
            new Dictionary<string, VoiceProsodyTuning>(StringComparer.OrdinalIgnoreCase)
            {
                { "neutral", VoiceProsodyTuning.Neutral },
                { "happy", new VoiceProsodyTuning(speedScale: 1.03f, pitchScale: 0.02f, intonationScale: 1.12f, kokoroSpeedDelta: 0.03f, sapiPitch: 1.06f) },
                { "sad", new VoiceProsodyTuning(speedScale: 0.93f, pitchScale: -0.02f, intonationScale: 0.88f, kokoroSpeedDelta: -0.06f, sapiPitch: 0.92f) },
                { "relaxed", new VoiceProsodyTuning(speedScale: 0.96f, pitchScale: -0.01f, intonationScale: 0.94f, kokoroSpeedDelta: -0.03f, sapiPitch: 0.97f) },
                { "surprised", new VoiceProsodyTuning(speedScale: 1.05f, pitchScale: 0.03f, intonationScale: 1.18f, kokoroSpeedDelta: 0.04f, sapiPitch: 1.12f) },
                { "angry", new VoiceProsodyTuning(speedScale: 1.02f, pitchScale: 0.01f, intonationScale: 1.15f, kokoroSpeedDelta: 0.02f, sapiPitch: 0.95f) }
            };

        public static IReadOnlyList<VoicePresetOption> EnglishPresets => EnglishPresetList;
        public static IReadOnlyList<VoicePresetOption> RealisticEnglishPresets => RealisticEnglishPresetList;
        public static IReadOnlyList<VoicePresetOption> AllEnglishPresets => AllEnglishPresetList;
        public static IReadOnlyList<VoicePresetOption> JapanesePresets => JapanesePresetList;

        public static IReadOnlyList<VoicePresetOption> GetAnimeEnglishPresets() => EnglishPresetList;
        public static IReadOnlyList<VoicePresetOption> GetAllEnglishPresets() => AllEnglishPresetList;

        public static bool IsRealisticPreset(string presetId)
        {
            if (string.IsNullOrWhiteSpace(presetId)) return false;
            string trimmed = presetId.Trim();
            for (int i = 0; i < RealisticEnglishPresetList.Length; i++)
            {
                if (string.Equals(RealisticEnglishPresetList[i].Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static string GetRecommendedEnglishPresetForStyle(ResolvedAvatarRenderProfile profile)
        {
            return profile == ResolvedAvatarRenderProfile.SemiRealisticPbr
                ? "aria_natural"
                : DefaultEnglishPreset;
        }

        /// <summary>
        /// Returns available presets for the specified language (preserving anime English cycle order on Settings tab).
        /// </summary>
        public static IReadOnlyList<VoicePresetOption> GetPresetsForLanguage(VoiceLanguage language)
        {
            return language == VoiceLanguage.Japanese ? JapanesePresetList : EnglishPresetList;
        }

        /// <summary>
        /// Parses a persisted language code ("en" or "ja") into <see cref="VoiceLanguage"/>.
        /// </summary>
        public static VoiceLanguage ParseLanguage(string languageCode)
        {
            if (!string.IsNullOrWhiteSpace(languageCode))
            {
                string trimmed = languageCode.Trim();
                if (string.Equals(trimmed, "ja", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmed, "japanese", StringComparison.OrdinalIgnoreCase))
                {
                    return VoiceLanguage.Japanese;
                }
            }

            return VoiceLanguage.English;
        }

        /// <summary>
        /// Formats a <see cref="VoiceLanguage"/> as its persisted settings code ("en" or "ja").
        /// </summary>
        public static string ToLanguageCode(VoiceLanguage language)
        {
            return language == VoiceLanguage.Japanese ? "ja" : "en";
        }

        /// <summary>
        /// Registers a dynamic Creator Mod Pack voice preset without modifying the built-in static preset catalogs.
        /// </summary>
        public static bool RegisterCustomVoicePreset(VoicePresetDescriptor descriptor)
        {
            if (descriptor == null || string.IsNullOrWhiteSpace(descriptor.PresetId)) return false;
            string id = descriptor.PresetId.Trim();
            if (!ValidCustomPresetIdRegex.IsMatch(id)) return false;

            // Never allow custom packs to shadow built-in preset identifiers
            for (int i = 0; i < AllEnglishPresetList.Length; i++)
            {
                if (string.Equals(AllEnglishPresetList[i].Id, id, StringComparison.OrdinalIgnoreCase)) return false;
            }
            for (int i = 0; i < JapanesePresetList.Length; i++)
            {
                if (string.Equals(JapanesePresetList[i].Id, id, StringComparison.OrdinalIgnoreCase)) return false;
            }

            lock (CustomPresetGate)
            {
                CustomVoicePresets[id] = descriptor;
            }
            return true;
        }

        /// <summary>
        /// Unregisters a previously registered custom voice preset by identifier.
        /// </summary>
        public static bool UnregisterCustomVoicePreset(string presetId)
        {
            if (string.IsNullOrWhiteSpace(presetId)) return false;
            lock (CustomPresetGate)
            {
                return CustomVoicePresets.Remove(presetId.Trim());
            }
        }

        /// <summary>
        /// Clears all dynamically registered Creator Mod Pack voice presets.
        /// </summary>
        public static void ClearCustomVoicePresets()
        {
            lock (CustomPresetGate)
            {
                CustomVoicePresets.Clear();
            }
        }

        /// <summary>
        /// Looks up a dynamically registered Creator Mod Pack voice preset by identifier.
        /// </summary>
        public static bool TryGetCustomVoicePreset(string presetId, out VoicePresetDescriptor descriptor)
        {
            descriptor = null;
            if (string.IsNullOrWhiteSpace(presetId)) return false;
            lock (CustomPresetGate)
            {
                return CustomVoicePresets.TryGetValue(presetId.Trim(), out descriptor);
            }
        }

        /// <summary>
        /// Returns a thread-safe snapshot of currently registered Creator Mod Pack voice presets.
        /// </summary>
        public static IReadOnlyList<VoicePresetDescriptor> GetCustomVoicePresets(VoiceLanguage? languageFilter = null)
        {
            lock (CustomPresetGate)
            {
                var list = new List<VoicePresetDescriptor>(CustomVoicePresets.Count);
                foreach (var kvp in CustomVoicePresets)
                {
                    if (!languageFilter.HasValue || kvp.Value.Language == languageFilter.Value)
                    {
                        list.Add(kvp.Value);
                    }
                }
                return list;
            }
        }

        /// <summary>
        /// Whitelists a preset identifier for <paramref name="language"/>, returning the default if invalid.
        /// Consults the dynamic custom registry ONLY for explicitly registered pack IDs.
        /// </summary>
        public static string NormalizePresetId(VoiceLanguage language, string presetId)
        {
            IReadOnlyList<VoicePresetOption> options = language == VoiceLanguage.Japanese
                ? JapanesePresetList
                : AllEnglishPresetList;
            if (!string.IsNullOrWhiteSpace(presetId))
            {
                string trimmed = presetId.Trim();
                for (int i = 0; i < options.Count; i++)
                {
                    if (string.Equals(options[i].Id, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        return options[i].Id;
                    }
                }

                lock (CustomPresetGate)
                {
                    if (CustomVoicePresets.TryGetValue(trimmed, out VoicePresetDescriptor custom) &&
                        custom != null &&
                        custom.Language == language)
                    {
                        return custom.PresetId;
                    }
                }
            }

            return language == VoiceLanguage.Japanese ? DefaultJapanesePreset : DefaultEnglishPreset;
        }

        private static readonly string[] AsmrWhisperPreferences =
        {
            "ささやき", "ヒソヒソ", "あまあま", "ノーマル"
        };

        /// <summary>
        /// Resolves the best matching VOICEVOX speaker style ID for <paramref name="japanesePreset"/>
        /// and <paramref name="emotion"/>, gracefully falling back to Normal or the first available style.
        /// </summary>
        public static int ResolveVoiceVoxStyleId(
            IReadOnlyList<VoiceVoxSpeakerEntry> speakers,
            string japanesePreset,
            string emotion,
            bool emotionProsodyEnabled,
            int fallbackStyleId = 0,
            bool asmrMode = false)
        {
            if (speakers == null || speakers.Count == 0)
            {
                return fallbackStyleId;
            }

            VoiceVoxSpeakerEntry matchedSpeaker = FindSpeakerForPreset(speakers, japanesePreset)
                                                  ?? FindFirstSpeakerWithStyles(speakers);
            if (matchedSpeaker == null || matchedSpeaker.Styles == null || matchedSpeaker.Styles.Count == 0)
            {
                return fallbackStyleId;
            }

            IReadOnlyList<VoiceVoxStyleEntry> styles = matchedSpeaker.Styles;
            if (asmrMode)
            {
                return FindStyleByPreferences(styles, AsmrWhisperPreferences, styles[0].Id);
            }

            if (!emotionProsodyEnabled)
            {
                return FindStyleByPreferences(styles, EmotionToStylePreferences["neutral"], styles[0].Id);
            }

            string cleanEmotion = string.IsNullOrWhiteSpace(emotion) ? "neutral" : emotion.Trim().ToLowerInvariant();
            if (!EmotionToStylePreferences.TryGetValue(cleanEmotion, out string[] preferences))
            {
                preferences = EmotionToStylePreferences["neutral"];
            }

            return FindStyleByPreferences(styles, preferences, styles[0].Id);
        }

        /// <summary>
        /// Computes emotion-driven prosody deltas for VOICEVOX, Kokoro, and SAPI.
        /// </summary>
        public static VoiceProsodyTuning GetProsodyTuning(string emotion, bool emotionProsodyEnabled)
        {
            return GetProsodyTuning(emotion, emotionProsodyEnabled, asmrMode: false);
        }

        /// <summary>
        /// Computes emotion-driven prosody deltas, softening speed/pitch/intonation for ASMR whisper proximity.
        /// </summary>
        public static VoiceProsodyTuning GetProsodyTuning(string emotion, bool emotionProsodyEnabled, bool asmrMode)
        {
            VoiceProsodyTuning baseTuning = (!emotionProsodyEnabled || string.IsNullOrWhiteSpace(emotion))
                ? VoiceProsodyTuning.Neutral
                : (EmotionProsodyTable.TryGetValue(emotion.Trim(), out VoiceProsodyTuning tuning)
                    ? tuning
                    : VoiceProsodyTuning.Neutral);

            if (!asmrMode) return baseTuning;

            VoiceProsodyTuning whisper = VoiceProsodyTuning.AsmrWhisper;
            return new VoiceProsodyTuning(
                speedScale: Mathf.Clamp(baseTuning.SpeedScale * whisper.SpeedScale, 0.72f, 1.05f),
                pitchScale: Mathf.Clamp(baseTuning.PitchScale + whisper.PitchScale, -0.08f, 0.04f),
                intonationScale: Mathf.Clamp(baseTuning.IntonationScale * whisper.IntonationScale, 0.60f, 1.05f),
                kokoroSpeedDelta: Mathf.Clamp(baseTuning.KokoroSpeedDelta + whisper.KokoroSpeedDelta, -0.18f, 0.02f),
                sapiPitch: Mathf.Clamp(baseTuning.SapiPitch * whisper.SapiPitch, 0.80f, 1.05f));
        }

        /// <summary>
        /// Computes clamped Kokoro speed incorporating emotion prosody tuning.
        /// </summary>
        public static float ComputeKokoroSpeed(float baseRate, string emotion, bool emotionProsodyEnabled)
        {
            return ComputeKokoroSpeed(baseRate, emotion, emotionProsodyEnabled, asmrMode: false);
        }

        /// <summary>
        /// Computes clamped Kokoro speed incorporating emotion prosody tuning and optional ASMR breathy pacing.
        /// </summary>
        public static float ComputeKokoroSpeed(float baseRate, string emotion, bool emotionProsodyEnabled, bool asmrMode)
        {
            float safeRate = float.IsNaN(baseRate) || float.IsInfinity(baseRate) ? 1.0f : baseRate;
            VoiceProsodyTuning tuning = GetProsodyTuning(emotion, emotionProsodyEnabled, asmrMode);
            return Mathf.Clamp(safeRate + tuning.KokoroSpeedDelta, 0.65f, 1.50f);
        }

        /// <summary>
        /// Computes subtle companion mood + energy voice prosody multipliers strictly clamped to
        /// natural bounds: Rate [0.90, 1.08], Pitch [0.95, 1.06].
        /// </summary>
        public static CompanionVoiceProsodyModifiers ComputeCompanionMoodProsody(
            CompanionMoodKind mood,
            float energy01)
        {
            return CircadianRoutineSchedule.ComputeVoiceProsodyModifiers(mood, energy01);
        }

        private static VoiceVoxSpeakerEntry FindSpeakerForPreset(IReadOnlyList<VoiceVoxSpeakerEntry> speakers, string japanesePreset)
        {
            string normalized = NormalizePresetId(VoiceLanguage.Japanese, japanesePreset);
            if (!JapanesePresetSpeakerAliases.TryGetValue(normalized, out string[] aliases))
            {
                aliases = JapanesePresetSpeakerAliases[DefaultJapanesePreset];
            }

            for (int a = 0; a < aliases.Length; a++)
            {
                string alias = aliases[a];
                for (int i = 0; i < speakers.Count; i++)
                {
                    VoiceVoxSpeakerEntry entry = speakers[i];
                    if (entry == null || entry.Styles == null || entry.Styles.Count == 0) continue;
                    if (!string.IsNullOrEmpty(entry.Name) &&
                        (string.Equals(entry.Name, alias, StringComparison.OrdinalIgnoreCase) ||
                         entry.Name.IndexOf(alias, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        return entry;
                    }
                }
            }

            return null;
        }

        private static VoiceVoxSpeakerEntry FindFirstSpeakerWithStyles(IReadOnlyList<VoiceVoxSpeakerEntry> speakers)
        {
            for (int i = 0; i < speakers.Count; i++)
            {
                if (speakers[i] != null && speakers[i].Styles != null && speakers[i].Styles.Count > 0)
                {
                    return speakers[i];
                }
            }
            return null;
        }

        private static int FindStyleByPreferences(
            IReadOnlyList<VoiceVoxStyleEntry> styles,
            string[] preferences,
            int defaultStyleId)
        {
            if (preferences != null)
            {
                for (int p = 0; p < preferences.Length; p++)
                {
                    string pref = preferences[p];
                    for (int s = 0; s < styles.Count; s++)
                    {
                        VoiceVoxStyleEntry style = styles[s];
                        if (style == null || string.IsNullOrEmpty(style.Name)) continue;
                        if (string.Equals(style.Name, pref, StringComparison.OrdinalIgnoreCase) ||
                            style.Name.IndexOf(pref, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return style.Id;
                        }
                    }
                }
            }

            for (int s = 0; s < styles.Count; s++)
            {
                VoiceVoxStyleEntry style = styles[s];
                if (style != null && !string.IsNullOrEmpty(style.Name) &&
                    (string.Equals(style.Name, "ノーマル", StringComparison.Ordinal) ||
                     string.Equals(style.Name, "normal", StringComparison.OrdinalIgnoreCase)))
                {
                    return style.Id;
                }
            }

            return defaultStyleId;
        }
    }
}

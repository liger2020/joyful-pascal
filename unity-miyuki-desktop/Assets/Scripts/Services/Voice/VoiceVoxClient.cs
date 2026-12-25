using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using UnityEngine;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Pure C# VOICEVOX Engine protocol helpers: loopback URL construction, /speakers parsing,
    /// prosody parameter injection, and mora-level phoneme viseme timeline generation.
    /// </summary>
    public static class VoiceVoxClient
    {
        public const int DefaultRequestTimeoutSeconds = 15;
        private const float MinSliceSeconds = 0.0001f;
        private const float VoicedVowelWeight = 0.90f;
        private const float UnvoicedVowelWeight = 0.65f;
        private const float NasalMoraWeight = 0.45f;

        /// <summary>
        /// Builds a validated loopback URI for GET /version.
        /// </summary>
        public static bool TryBuildVersionUri(string baseUrl, out Uri uri, out string error)
        {
            return LoopbackUrlValidator.TryBuildEndpointUri(baseUrl, "/version", out uri, out error);
        }

        /// <summary>
        /// Builds a validated loopback URI for GET /speakers.
        /// </summary>
        public static bool TryBuildSpeakersUri(string baseUrl, out Uri uri, out string error)
        {
            return LoopbackUrlValidator.TryBuildEndpointUri(baseUrl, "/speakers", out uri, out error);
        }

        /// <summary>
        /// Builds a validated loopback URI for POST /audio_query?text=...&amp;speaker=...
        /// </summary>
        public static bool TryBuildAudioQueryUri(string baseUrl, string text, int speakerId, out Uri uri, out string error)
        {
            string encodedText = Uri.EscapeDataString(text ?? string.Empty);
            string rel = $"/audio_query?text={encodedText}&speaker={speakerId}";
            return LoopbackUrlValidator.TryBuildEndpointUri(baseUrl, rel, out uri, out error);
        }

        /// <summary>
        /// Builds a validated loopback URI for POST /synthesis?speaker=...
        /// </summary>
        public static bool TryBuildSynthesisUri(string baseUrl, int speakerId, out Uri uri, out string error)
        {
            string rel = $"/synthesis?speaker={speakerId}";
            return LoopbackUrlValidator.TryBuildEndpointUri(baseUrl, rel, out uri, out error);
        }

        /// <summary>
        /// Parses the JSON array returned by VOICEVOX GET /speakers.
        /// </summary>
        public static IReadOnlyList<VoiceVoxSpeakerEntry> ParseSpeakersJson(string speakersJson)
        {
            if (!MiniJson.TryDeserialize(speakersJson, out object root, out _) ||
                root is not List<object> speakerList)
            {
                return Array.Empty<VoiceVoxSpeakerEntry>();
            }

            var speakers = new List<VoiceVoxSpeakerEntry>(speakerList.Count);
            for (int i = 0; i < speakerList.Count; i++)
            {
                if (speakerList[i] is not Dictionary<string, object> speakerObj) continue;

                string name = ReadString(speakerObj, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;

                string uuid = ReadString(speakerObj, "speaker_uuid");
                var styles = new List<VoiceVoxStyleEntry>();
                if (speakerObj.TryGetValue("styles", out object stylesRaw) &&
                    stylesRaw is List<object> styleList)
                {
                    for (int s = 0; s < styleList.Count; s++)
                    {
                        if (styleList[s] is not Dictionary<string, object> styleObj) continue;
                        if (!TryReadInt(styleObj, "id", out int styleId)) continue;
                        string styleName = ReadString(styleObj, "name");
                        styles.Add(new VoiceVoxStyleEntry(styleId, styleName));
                    }
                }

                if (styles.Count > 0)
                {
                    speakers.Add(new VoiceVoxSpeakerEntry(name.Trim(), uuid, styles));
                }
            }

            return speakers;
        }

        /// <summary>
        /// Builds a frame-accurate <see cref="PhonemeVisemeTimeline"/> from VOICEVOX /audio_query JSON,
        /// accounting for prePhonemeLength, consonant_length, vowel_length, pause_mora, postPhonemeLength,
        /// and speedScale.
        /// </summary>
        public static PhonemeVisemeTimeline BuildTimelineFromAudioQueryJson(string audioQueryJson)
        {
            if (!MiniJson.TryDeserialize(audioQueryJson, out object rootRaw, out _) ||
                rootRaw is not Dictionary<string, object> rootObj)
            {
                return PhonemeVisemeTimeline.Empty;
            }

            if (!rootObj.TryGetValue("accent_phrases", out object phrasesRaw) ||
                phrasesRaw is not List<object> phrases ||
                phrases.Count == 0)
            {
                return PhonemeVisemeTimeline.Empty;
            }

            float speedScale = SanitizeFloat(ReadFloat(rootObj, "speedScale", 1.0f), 1.0f, 0.5f, 2.0f);
            float timeScale = 1.0f / speedScale;

            var slices = new List<PhonemeVisemeSlice>(64);
            float cursor = 0f;

            float prePhoneme = Math.Max(0f, ReadFloat(rootObj, "prePhonemeLength", 0f)) * timeScale;
            if (prePhoneme > MinSliceSeconds)
            {
                slices.Add(new PhonemeVisemeSlice(cursor, cursor + prePhoneme, string.Empty, 0f));
                cursor += prePhoneme;
            }

            for (int p = 0; p < phrases.Count; p++)
            {
                if (phrases[p] is not Dictionary<string, object> phraseObj) continue;

                if (phraseObj.TryGetValue("moras", out object morasRaw) &&
                    morasRaw is List<object> moras)
                {
                    for (int m = 0; m < moras.Count; m++)
                    {
                        if (moras[m] is not Dictionary<string, object> moraObj) continue;

                        float consonantSec = Math.Max(0f, ReadFloat(moraObj, "consonant_length", 0f)) * timeScale;
                        if (consonantSec > MinSliceSeconds)
                        {
                            string consonant = ReadString(moraObj, "consonant");
                            slices.Add(new PhonemeVisemeSlice(cursor, cursor + consonantSec, string.Empty, 0f, consonant));
                            cursor += consonantSec;
                        }

                        float vowelSec = Math.Max(0f, ReadFloat(moraObj, "vowel_length", 0f)) * timeScale;
                        if (vowelSec > MinSliceSeconds)
                        {
                            string vowel = ReadString(moraObj, "vowel");
                            MapVowelToViseme(vowel, out string viseme, out float weight);
                            slices.Add(new PhonemeVisemeSlice(cursor, cursor + vowelSec, viseme, weight));
                            cursor += vowelSec;
                        }
                    }
                }

                if (phraseObj.TryGetValue("pause_mora", out object pauseRaw) &&
                    pauseRaw is Dictionary<string, object> pauseObj)
                {
                    float pauseSec = Math.Max(0f, ReadFloat(pauseObj, "vowel_length", 0f)) * timeScale;
                    if (pauseSec > MinSliceSeconds)
                    {
                        slices.Add(new PhonemeVisemeSlice(cursor, cursor + pauseSec, string.Empty, 0f));
                        cursor += pauseSec;
                    }
                }
            }

            float postPhoneme = Math.Max(0f, ReadFloat(rootObj, "postPhonemeLength", 0f)) * timeScale;
            if (postPhoneme > MinSliceSeconds)
            {
                slices.Add(new PhonemeVisemeSlice(cursor, cursor + postPhoneme, string.Empty, 0f));
                cursor += postPhoneme;
            }

            return new PhonemeVisemeTimeline(slices, cursor);
        }

        /// <summary>
        /// Safely applies user speech rate and emotion prosody tuning to a VOICEVOX AudioQuery JSON payload.
        /// </summary>
        public static string ApplyProsodyToAudioQueryJson(
            string audioQueryJson,
            float userSpeed,
            VoiceProsodyTuning prosody)
        {
            if (string.IsNullOrWhiteSpace(audioQueryJson) ||
                !MiniJson.TryDeserialize(audioQueryJson, out object rootRaw, out _) ||
                rootRaw is not Dictionary<string, object> rootObj)
            {
                return audioQueryJson ?? string.Empty;
            }

            float safeUserSpeed = SanitizeFloat(userSpeed, 1.0f, 0.5f, 2.0f);
            float safeTuningSpeed = SanitizeFloat(prosody.SpeedScale, 1.0f, 0.5f, 2.0f);
            float effectiveSpeed = Mathf.Clamp(safeUserSpeed * safeTuningSpeed, 0.5f, 2.0f);

            float existingPitch = SanitizeFloat(ReadFloat(rootObj, "pitchScale", 0f), 0f, -0.15f, 0.15f);
            float pitchDelta = SanitizeFloat(prosody.PitchScale, 0f, -0.15f, 0.15f);
            float effectivePitch = Mathf.Clamp(existingPitch + pitchDelta, -0.15f, 0.15f);

            float existingIntonation = SanitizeFloat(ReadFloat(rootObj, "intonationScale", 1.0f), 1.0f, 0.5f, 1.5f);
            float intonationFactor = SanitizeFloat(prosody.IntonationScale, 1.0f, 0.5f, 1.5f);
            float effectiveIntonation = Mathf.Clamp(existingIntonation * intonationFactor, 0.5f, 1.5f);

            float existingVolume = SanitizeFloat(ReadFloat(rootObj, "volumeScale", 1.0f), 1.0f, 0.2f, 2.0f);

            rootObj["speedScale"] = Math.Round(effectiveSpeed, 4, MidpointRounding.AwayFromZero);
            rootObj["pitchScale"] = Math.Round(effectivePitch, 4, MidpointRounding.AwayFromZero);
            rootObj["intonationScale"] = Math.Round(effectiveIntonation, 4, MidpointRounding.AwayFromZero);
            rootObj["volumeScale"] = Math.Round(existingVolume, 4, MidpointRounding.AwayFromZero);

            return MiniJson.Serialize(rootObj, prettyPrint: false);
        }

        /// <summary>
        /// Maps a VOICEVOX mora vowel token (case-sensitive for unvoiced A/I/U/E/O and moraic N)
        /// to the corresponding VRM 1.0 mouth viseme and articulation weight.
        /// </summary>
        public static void MapVowelToViseme(string vowelToken, out string viseme, out float weight)
        {
            switch (vowelToken)
            {
                case "a":
                    viseme = "aa";
                    weight = VoicedVowelWeight;
                    break;
                case "i":
                    viseme = "ih";
                    weight = VoicedVowelWeight;
                    break;
                case "u":
                    viseme = "ou";
                    weight = VoicedVowelWeight;
                    break;
                case "e":
                    viseme = "ee";
                    weight = VoicedVowelWeight;
                    break;
                case "o":
                    viseme = "oh";
                    weight = VoicedVowelWeight;
                    break;
                case "N":
                    viseme = "ou";
                    weight = NasalMoraWeight;
                    break;
                case "A":
                    viseme = "aa";
                    weight = UnvoicedVowelWeight;
                    break;
                case "I":
                    viseme = "ih";
                    weight = UnvoicedVowelWeight;
                    break;
                case "U":
                    viseme = "ou";
                    weight = UnvoicedVowelWeight;
                    break;
                case "E":
                    viseme = "ee";
                    weight = UnvoicedVowelWeight;
                    break;
                case "O":
                    viseme = "oh";
                    weight = UnvoicedVowelWeight;
                    break;
                default:
                    viseme = string.Empty;
                    weight = 0f;
                    break;
            }
        }

        private static string ReadString(Dictionary<string, object> obj, string key)
        {
            return obj.TryGetValue(key, out object val) && val is string s ? s : string.Empty;
        }

        private static bool TryReadInt(Dictionary<string, object> obj, string key, out int result)
        {
            result = 0;
            if (!obj.TryGetValue(key, out object val) || val == null) return false;
            if (val is int i) { result = i; return true; }
            if (val is long l && l >= int.MinValue && l <= int.MaxValue) { result = (int)l; return true; }
            if (val is double d && !double.IsNaN(d) && !double.IsInfinity(d))
            {
                result = (int)Math.Clamp(d, int.MinValue, int.MaxValue);
                return true;
            }
            return false;
        }

        private static float ReadFloat(Dictionary<string, object> obj, string key, float fallback)
        {
            if (!obj.TryGetValue(key, out object val) || val == null) return fallback;
            switch (val)
            {
                case float f:
                    return float.IsNaN(f) || float.IsInfinity(f) ? fallback : f;
                case double d:
                    if (double.IsNaN(d) || double.IsInfinity(d)) return fallback;
                    float converted = (float)d;
                    return float.IsNaN(converted) || float.IsInfinity(converted) ? fallback : converted;
                case long l:
                    return l;
                case int i:
                    return i;
                default:
                    return fallback;
            }
        }

        private static float SanitizeFloat(float value, float fallback, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            return Mathf.Clamp(value, min, max);
        }
    }
}

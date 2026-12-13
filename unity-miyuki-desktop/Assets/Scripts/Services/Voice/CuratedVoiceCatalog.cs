using System;
using System.Collections.Generic;
using System.Text;
using JoyfulPascal.Desktop.AI;
using UnityEngine;

namespace JoyfulPascal.Desktop.Voice
{
    public sealed class CuratedVoiceEntry
    {
        public string LineId { get; }
        public string Category { get; }
        public string Emotion { get; }
        public bool IsAsmr { get; }
        public string EnText { get; }
        public string JaText { get; }
        public string EnAudioResource { get; }
        public string EnTimelineResource { get; }
        public string JaAudioResource { get; }
        public string JaTimelineResource { get; }
        public float EnDurationSeconds { get; }
        public float JaDurationSeconds { get; }
        public int SampleRate { get; }

        public CuratedVoiceEntry(
            string lineId,
            string category,
            string emotion,
            bool isAsmr,
            string enText,
            string jaText,
            string enAudioResource,
            string enTimelineResource,
            string jaAudioResource,
            string jaTimelineResource,
            float enDurationSeconds,
            float jaDurationSeconds,
            int sampleRate)
        {
            LineId = lineId ?? string.Empty;
            Category = category ?? string.Empty;
            Emotion = emotion ?? "neutral";
            IsAsmr = isAsmr;
            EnText = enText ?? string.Empty;
            JaText = jaText ?? string.Empty;
            EnAudioResource = enAudioResource ?? string.Empty;
            EnTimelineResource = enTimelineResource ?? string.Empty;
            JaAudioResource = jaAudioResource ?? string.Empty;
            JaTimelineResource = jaTimelineResource ?? string.Empty;
            EnDurationSeconds = enDurationSeconds;
            JaDurationSeconds = jaDurationSeconds;
            SampleRate = sampleRate > 0 ? sampleRate : 44100;
        }
    }

    /// <summary>
    /// Zero-latency bundled catalog of pre-baked 44.1 kHz EN (Kokoro) + JA (VOICEVOX)
    /// curated voice lines and exact phoneme viseme timelines loaded from Resources/Audio/Voice/.
    /// </summary>
    public static class CuratedVoiceCatalog
    {
        public const string ManifestResourcePath = "Audio/Voice/curated_manifest";

        private static readonly object SyncLock = new object();
        private static bool _manifestLoaded;
        private static readonly List<CuratedVoiceEntry> _entries = new List<CuratedVoiceEntry>(32);
        private static readonly Dictionary<string, CuratedVoiceEntry> _byLineId =
            new Dictionary<string, CuratedVoiceEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, CuratedVoiceEntry> _byEnNormalized =
            new Dictionary<string, CuratedVoiceEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, CuratedVoiceEntry> _byJaNormalized =
            new Dictionary<string, CuratedVoiceEntry>(StringComparer.Ordinal);
        private static readonly Dictionary<string, PhonemeVisemeTimeline> _timelineCache =
            new Dictionary<string, PhonemeVisemeTimeline>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, AudioClip> _clipCache =
            new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyList<CuratedVoiceEntry> Entries
        {
            get
            {
                EnsureManifestLoaded();
                return _entries;
            }
        }

        public static void EnsureManifestLoaded(bool forceReload = false)
        {
            lock (SyncLock)
            {
                if (_manifestLoaded && !forceReload) return;
                _entries.Clear();
                _byLineId.Clear();
                _byEnNormalized.Clear();
                _byJaNormalized.Clear();
                _timelineCache.Clear();
                _clipCache.Clear();
                _manifestLoaded = true;

                TextAsset manifestAsset = Resources.Load<TextAsset>(ManifestResourcePath);
                if (manifestAsset == null || string.IsNullOrWhiteSpace(manifestAsset.text))
                {
                    return;
                }

                if (!MiniJson.TryDeserialize(manifestAsset.text, out object rootRaw, out _) ||
                    rootRaw is not Dictionary<string, object> rootObj ||
                    !rootObj.TryGetValue("lines", out object linesRaw) ||
                    linesRaw is not List<object> linesList)
                {
                    return;
                }

                for (int i = 0; i < linesList.Count; i++)
                {
                    if (linesList[i] is not Dictionary<string, object> row) continue;
                    string lineId = ReadString(row, "lineId");
                    if (string.IsNullOrEmpty(lineId)) continue;

                    var entry = new CuratedVoiceEntry(
                        lineId: lineId,
                        category: ReadString(row, "category"),
                        emotion: ReadString(row, "emotion"),
                        isAsmr: ReadBool(row, "isAsmr"),
                        enText: ReadString(row, "enText"),
                        jaText: ReadString(row, "jaText"),
                        enAudioResource: ReadString(row, "enAudioResource"),
                        enTimelineResource: ReadString(row, "enTimelineResource"),
                        jaAudioResource: ReadString(row, "jaAudioResource"),
                        jaTimelineResource: ReadString(row, "jaTimelineResource"),
                        enDurationSeconds: ReadFloat(row, "enDurationSeconds"),
                        jaDurationSeconds: ReadFloat(row, "jaDurationSeconds"),
                        sampleRate: (int)ReadFloat(row, "sampleRate", 44100f));

                    _entries.Add(entry);
                    _byLineId[entry.LineId] = entry;

                    string normEn = NormalizeKey(entry.EnText);
                    if (!string.IsNullOrEmpty(normEn) && !_byEnNormalized.ContainsKey(normEn))
                    {
                        _byEnNormalized[normEn] = entry;
                    }

                    string normJa = NormalizeKey(entry.JaText);
                    if (!string.IsNullOrEmpty(normJa) && !_byJaNormalized.ContainsKey(normJa))
                    {
                        _byJaNormalized[normJa] = entry;
                    }
                }
            }
        }

        public static bool TryFindByLineId(string lineId, out CuratedVoiceEntry entry)
        {
            EnsureManifestLoaded();
            if (string.IsNullOrWhiteSpace(lineId))
            {
                entry = null;
                return false;
            }
            lock (SyncLock)
            {
                return _byLineId.TryGetValue(lineId.Trim(), out entry);
            }
        }

        public static bool TryMatchText(string englishText, string japaneseText, out CuratedVoiceEntry entry)
        {
            EnsureManifestLoaded();
            string normJa = NormalizeKey(japaneseText);
            string normEn = NormalizeKey(englishText);
            lock (SyncLock)
            {
                if (!string.IsNullOrEmpty(normJa) && _byJaNormalized.TryGetValue(normJa, out entry))
                {
                    return true;
                }
                if (!string.IsNullOrEmpty(normEn) && _byEnNormalized.TryGetValue(normEn, out entry))
                {
                    return true;
                }
            }
            entry = null;
            return false;
        }

        public static AudioClip LoadAudioClip(CuratedVoiceEntry entry, VoiceLanguage language)
        {
            if (entry == null) return null;
            string path = language == VoiceLanguage.Japanese ? entry.JaAudioResource : entry.EnAudioResource;
            if (string.IsNullOrEmpty(path)) return null;

            lock (SyncLock)
            {
                if (_clipCache.TryGetValue(path, out AudioClip cached) && cached != null)
                {
                    return cached;
                }
            }

            AudioClip loaded = Resources.Load<AudioClip>(path);
            if (loaded != null)
            {
                lock (SyncLock)
                {
                    _clipCache[path] = loaded;
                }
            }
            return loaded;
        }

        public static PhonemeVisemeTimeline LoadTimeline(CuratedVoiceEntry entry, VoiceLanguage language)
        {
            if (entry == null) return PhonemeVisemeTimeline.Empty;
            string path = language == VoiceLanguage.Japanese ? entry.JaTimelineResource : entry.EnTimelineResource;
            if (string.IsNullOrEmpty(path)) return PhonemeVisemeTimeline.Empty;

            lock (SyncLock)
            {
                if (_timelineCache.TryGetValue(path, out PhonemeVisemeTimeline cached) && cached != null)
                {
                    return cached;
                }
            }

            TextAsset ta = Resources.Load<TextAsset>(path);
            PhonemeVisemeTimeline parsed = ta != null ? ParseTimelineJson(ta.text) : PhonemeVisemeTimeline.Empty;
            lock (SyncLock)
            {
                _timelineCache[path] = parsed;
            }
            return parsed;
        }

        public static void PrewarmLanguage(VoiceLanguage language)
        {
            EnsureManifestLoaded();
            List<CuratedVoiceEntry> snapshot;
            lock (SyncLock)
            {
                snapshot = new List<CuratedVoiceEntry>(_entries);
            }
            for (int i = 0; i < snapshot.Count; i++)
            {
                LoadTimeline(snapshot[i], language);
                LoadAudioClip(snapshot[i], language);
            }
        }

        public static PhonemeVisemeTimeline ParseTimelineJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json) ||
                !MiniJson.TryDeserialize(json, out object rootRaw, out _) ||
                rootRaw is not Dictionary<string, object> rootObj)
            {
                return PhonemeVisemeTimeline.Empty;
            }

            float duration = ReadFloat(rootObj, "durationSeconds", 0f);
            if (!rootObj.TryGetValue("slices", out object slicesRaw) || slicesRaw is not List<object> sliceList)
            {
                return new PhonemeVisemeTimeline(Array.Empty<PhonemeVisemeSlice>(), duration);
            }

            var slices = new List<PhonemeVisemeSlice>(sliceList.Count);
            for (int i = 0; i < sliceList.Count; i++)
            {
                if (sliceList[i] is not Dictionary<string, object> sObj) continue;
                float start = ReadFloat(sObj, "start", 0f);
                float end = ReadFloat(sObj, "end", start);
                string viseme = ReadString(sObj, "viseme");
                float weight = ReadFloat(sObj, "weight", 0f);
                if (end > start)
                {
                    slices.Add(new PhonemeVisemeSlice(start, end, viseme, weight));
                }
            }
            return new PhonemeVisemeTimeline(slices, duration);
        }

        public static string NormalizeKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(raw.Length);
            bool lastSpace = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (char.IsWhiteSpace(ch))
                {
                    if (!lastSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                        lastSpace = true;
                    }
                    continue;
                }
                lastSpace = false;
                if (ch == '\u2018' || ch == '\u2019') ch = '\'';
                else if (ch == '\u201c' || ch == '\u201d') ch = '"';
                else if (ch == '\u2013') ch = '-';
                sb.Append(char.ToLowerInvariant(ch));
            }
            if (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
            return sb.ToString();
        }

        private static string ReadString(Dictionary<string, object> obj, string key)
        {
            return obj.TryGetValue(key, out object val) && val is string s ? s : string.Empty;
        }

        private static bool ReadBool(Dictionary<string, object> obj, string key)
        {
            return obj.TryGetValue(key, out object val) && val is bool b && b;
        }

        private static float ReadFloat(Dictionary<string, object> obj, string key, float fallback = 0f)
        {
            if (!obj.TryGetValue(key, out object val) || val == null) return fallback;
            switch (val)
            {
                case float f: return float.IsNaN(f) || float.IsInfinity(f) ? fallback : f;
                case double d: return double.IsNaN(d) || double.IsInfinity(d) ? fallback : (float)d;
                case long l: return l;
                case int i: return i;
                default: return fallback;
            }
        }
    }
}

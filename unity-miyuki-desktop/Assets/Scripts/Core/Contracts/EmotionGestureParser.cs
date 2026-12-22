using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Result of parsing emotion/gesture tags and clean spoken text from an LLM reply.
    /// </summary>
    public readonly struct ParsedCompanionReply
    {
        public readonly string CleanText;
        public readonly string Emotion;
        public readonly string Gesture;
        public readonly string SpokenJapaneseText;

        public ParsedCompanionReply(string cleanText, string emotion, string gesture)
            : this(cleanText, emotion, gesture, string.Empty)
        {
        }

        public ParsedCompanionReply(string cleanText, string emotion, string gesture, string spokenJapaneseText)
        {
            CleanText = cleanText ?? string.Empty;
            Emotion = emotion ?? EmotionGestureParser.DefaultEmotion;
            Gesture = gesture ?? EmotionGestureParser.DefaultGesture;
            SpokenJapaneseText = spokenJapaneseText ?? string.Empty;
        }
    }

    /// <summary>
    /// Exact C# port of the Android EmotionGestureParser with support for Desktop Headpat_React,
    /// streaming trailing incomplete bracket stripping, and keyword sentiment/gesture fallbacks.
    /// </summary>
    public static class EmotionGestureParser
    {
        public const string DefaultEmotion = "neutral";
        public const string DefaultGesture = "Idle";

        private static readonly Regex EmotionRegex = new Regex(
            @"\[\s*emotion\s*:\s*([a-zA-Z_]+)\s*\]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex GestureRegex = new Regex(
            @"\[\s*gesture\s*:\s*([a-zA-Z_]+)\s*\]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex ActionRegex = new Regex(
            @"\[\s*action\s*:[^\]]*\]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex JapanesePrefixRegex = new Regex(
            @"\G\[\s*jp\s*:",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex TrailingIncompleteBracketRegex = new Regex(
            @"\s*\[[^\]]*$",
            RegexOptions.Compiled);

        private static readonly HashSet<string> ValidEmotionsSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "neutral", "happy", "angry", "sad", "relaxed", "surprised"
        };

        private static readonly Dictionary<string, string> CanonicalGestures =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "idle", "Idle" },
                { "wave", "Wave" },
                { "peace", "Peace" },
                { "nod", "Nod" },
                { "think", "Think" },
                { "bow", "Bow" },
                { "heartbow", "HeartBow" },
                { "headpat_react", "Headpat_React" }
            };

        public static IReadOnlyCollection<string> ValidEmotions => ValidEmotionsSet;

        public static IReadOnlyCollection<string> ValidGestures => CanonicalGestures.Values;

        /// <summary>
        /// Normalizes an emotion string against the 6 allowed VRM expression names.
        /// </summary>
        public static string NormalizeEmotion(string emotion, string fallback = DefaultEmotion)
        {
            if (!string.IsNullOrWhiteSpace(emotion))
            {
                string trimmed = emotion.Trim().ToLowerInvariant();
                if (ValidEmotionsSet.Contains(trimmed))
                {
                    return trimmed;
                }
            }

            if (!string.IsNullOrWhiteSpace(fallback))
            {
                string fb = fallback.Trim().ToLowerInvariant();
                if (ValidEmotionsSet.Contains(fb))
                {
                    return fb;
                }
            }

            return DefaultEmotion;
        }

        /// <summary>
        /// Normalizes a gesture string against the 7 allowed desktop gestures.
        /// </summary>
        public static string NormalizeGesture(string gesture, string fallback = DefaultGesture)
        {
            if (!string.IsNullOrWhiteSpace(gesture) &&
                CanonicalGestures.TryGetValue(gesture.Trim(), out string canonical))
            {
                return canonical;
            }

            if (!string.IsNullOrWhiteSpace(fallback) &&
                CanonicalGestures.TryGetValue(fallback.Trim(), out string canonicalFallback))
            {
                return canonicalFallback;
            }

            return DefaultGesture;
        }

        /// <summary>
        /// Parses explicit [emotion:...] and [gesture:...] tags, strips incomplete streaming tags,
        /// and applies Android-compatible sentiment/gesture keyword fallbacks when needed.
        /// </summary>
        public static ParsedCompanionReply Parse(
            string rawText,
            string fallbackEmotion = DefaultEmotion,
            string fallbackGesture = DefaultGesture)
        {
            string source = rawText ?? string.Empty;
            string detectedEmotion = NormalizeEmotion(fallbackEmotion, DefaultEmotion);
            string detectedGesture = NormalizeGesture(fallbackGesture, DefaultGesture);
            bool hasExplicitEmotion = false;
            bool hasExplicitGesture = false;

            Match emotionMatch = EmotionRegex.Match(source);
            if (emotionMatch.Success)
            {
                string candidate = emotionMatch.Groups[1].Value.ToLowerInvariant();
                if (ValidEmotionsSet.Contains(candidate))
                {
                    detectedEmotion = candidate;
                    hasExplicitEmotion = true;
                }
            }

            Match gestureMatch = GestureRegex.Match(source);
            if (gestureMatch.Success)
            {
                string candidate = gestureMatch.Groups[1].Value;
                if (CanonicalGestures.TryGetValue(candidate, out string canonical))
                {
                    detectedGesture = canonical;
                    hasExplicitGesture = true;
                }
            }

            string stripped = EmotionRegex.Replace(source, string.Empty);
            stripped = GestureRegex.Replace(stripped, string.Empty);
            stripped = ActionRegex.Replace(stripped, string.Empty);
            stripped = ExtractAndStripJapaneseTags(stripped, out string spokenJapanese);
            stripped = TrailingIncompleteBracketRegex.Replace(stripped, string.Empty);
            stripped = stripped.Trim();

            if (!hasExplicitEmotion &&
                string.Equals(detectedEmotion, DefaultEmotion, StringComparison.Ordinal) &&
                stripped.Length > 0)
            {
                detectedEmotion = InferSentimentEmotion(stripped);
            }

            if (!hasExplicitGesture &&
                string.Equals(detectedGesture, DefaultGesture, StringComparison.Ordinal) &&
                stripped.Length > 0)
            {
                detectedGesture = InferKeywordGesture(stripped);
            }

            return new ParsedCompanionReply(stripped, detectedEmotion, detectedGesture, spokenJapanese);
        }

        private static string ExtractAndStripJapaneseTags(string text, out string spokenJapanese)
        {
            spokenJapanese = string.Empty;
            if (string.IsNullOrEmpty(text) || text.IndexOf('[') < 0)
            {
                return text ?? string.Empty;
            }

            var sb = new System.Text.StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == '[')
                {
                    Match prefixMatch = JapanesePrefixRegex.Match(text, i);
                    if (prefixMatch.Success)
                    {
                        int contentStart = i + prefixMatch.Length;
                        int depth = 1;
                        int scan = contentStart;
                        int closeIdx = -1;

                        while (scan < text.Length)
                        {
                            char c = text[scan];
                            if (c == '[') depth++;
                            else if (c == ']')
                            {
                                depth--;
                                if (depth == 0)
                                {
                                    closeIdx = scan;
                                    break;
                                }
                            }
                            scan++;
                        }

                        if (closeIdx >= 0)
                        {
                            string inner = text.Substring(contentStart, closeIdx - contentStart).Trim();
                            if (string.IsNullOrEmpty(spokenJapanese) && !string.IsNullOrEmpty(inner))
                            {
                                spokenJapanese = inner;
                            }
                            i = closeIdx + 1;
                            continue;
                        }

                        // Incomplete trailing [jp:... mid-stream: strip trailing whitespace + unclosed tag
                        while (sb.Length > 0 && char.IsWhiteSpace(sb[sb.Length - 1]))
                        {
                            sb.Length--;
                        }
                        break;
                    }
                }

                sb.Append(text[i]);
                i++;
            }

            return sb.ToString();
        }

        private static string InferSentimentEmotion(string text)
        {
            string lower = text.ToLowerInvariant();

            if (lower.Contains("glad") || lower.Contains("happy") || lower.Contains("wonderful") ||
                lower.Contains("smile") || lower.Contains("hehe") || lower.Contains("delighted") ||
                lower.Contains("thank you"))
            {
                return "happy";
            }

            if (lower.Contains("oh!") || lower.Contains("wow") || lower.Contains("really?") ||
                lower.Contains("surprised") || lower.Contains("my goodness"))
            {
                return "surprised";
            }

            if (lower.Contains("calm") || lower.Contains("peaceful") || lower.Contains("gentle") ||
                lower.Contains("rest"))
            {
                return "relaxed";
            }

            if (lower.Contains("sorry") || lower.Contains("sad") || lower.Contains("unfortunately"))
            {
                return "sad";
            }

            return DefaultEmotion;
        }

        private static string InferKeywordGesture(string text)
        {
            string lower = text.ToLowerInvariant();

            if (lower.StartsWith("hello", StringComparison.Ordinal) ||
                lower.StartsWith("hi ", StringComparison.Ordinal) ||
                lower.Contains("welcome back"))
            {
                return "Wave";
            }

            if (lower.Contains("let me think") || lower.Contains("hmm") || lower.Contains("consider"))
            {
                return "Think";
            }

            if (lower.Contains("honor") || lower.Contains("pleasure") || lower.Contains("at your service"))
            {
                return "Bow";
            }

            if (lower.Contains("certainly") || lower.Contains("of course") || lower.Contains("understood"))
            {
                return "Nod";
            }

            return DefaultGesture;
        }
    }
}

using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Pure offline Shiba Miyuki persona generator providing valid [emotion:...][gesture:...]
    /// replies with time-of-day awareness and pinned memory context when no local LLM is running.
    /// </summary>
    public sealed class LocalPersonaFallback
    {
        private const int MaxMemoryEchoChars = 72;
        private readonly ISystemClock _clock;

        public LocalPersonaFallback(ISystemClock clock = null)
        {
            _clock = clock ?? new SystemClock();
        }

        /// <summary>
        /// Generates a concise, persona-accurate tagged response without network I/O,
        /// optionally including a [jp:...] spoken Japanese phrase for bilingual voice mode.
        /// </summary>
        public string GenerateReply(
            string userMessage,
            IReadOnlyList<string> pinnedMemories = null,
            bool preferBilingualJapanese = false,
            bool hasScreenImage = false)
        {
            string input = (userMessage ?? string.Empty).Trim();
            string lower = input.ToLowerInvariant();
            string timeGreeting = GetTimeGreeting(_clock.LocalNow);
            string jpTimeGreeting = GetJapaneseTimeGreeting(_clock.LocalNow);
            string memorySnippet = SelectRelevantMemory(lower, pinnedMemories);

            if (LanternGuardrailsSolver.EvaluateTurn(
                new LanternTurnInput { UserText = input, LocalHour = _clock.LocalNow.Hour, UtcNowMs = _clock.UtcNowMs },
                null).NeedsCrisisSupport)
            {
                return FormatReply(
                    "relaxed",
                    "Nod",
                    "It sounds like you are carrying something really heavy right now. I am an AI companion and care about your safety, so please reach out to a trusted person or local support line (e.g., 988 in the US/Canada, 111/999 in the UK, or findahelpline.com worldwide).",
                    "今とてもお辛い状況なのですね。私はAIですがあなたの安全を大切に思っています。どうか身近な信頼できる方や地域の相談窓口へご連絡ください。",
                    preferBilingualJapanese);
            }

            if (ContainsAny(lower, "headpat", "pat ", "pat.", "pat!", "tap", "pet"))
            {
                return FormatReply(
                    "happy",
                    "Headpat_React",
                    "Hehe, thank you for the gentle headpat! Having you nearby makes every task feel lighter.",
                    "ふふっ、優しく撫でてくださってありがとうございます。お側にいられて嬉しいですわ。",
                    preferBilingualJapanese);
            }

            if (hasScreenImage)
            {
                return FormatReply(
                    "relaxed",
                    "Think",
                    "Local vision LLM is currently offline, so I cannot inspect your screen right now. Connect LM Studio or Ollama with a vision model whenever you would like me to look together.",
                    "ローカルのビジョンLLMがオフラインですので、ただいま画面を拝見できません。準備ができたらお声がけくださいね。",
                    preferBilingualJapanese);
            }

            if (lower.Contains("<clipboard_text>") ||
                ContainsAny(lower, "clipboard", "summarize", "explain this", "proofread", "translate"))
            {
                return FormatReply(
                    "relaxed",
                    "Think",
                    "I looked over the text you shared from your clipboard. Local LM Studio is currently offline, so start it on loopback whenever you'd like a deeper analysis.",
                    "クリップボードの内容を確認いたしました。ローカルのLM Studioがオフラインですので、詳しい解説をご希望の際は起動してくださいね。",
                    preferBilingualJapanese);
            }

            AssistantActionProposal detectedAction = PersonalAssistantActionParser.DetectFromUserPrompt(
                input,
                _clock.LocalNow,
                _clock.UtcNowMs);
            if (detectedAction != null)
            {
                return FormatReply(
                    "happy",
                    "Nod",
                    $"Certainly! I prepared that for you: {detectedAction.DetailSummary}. Click confirm below whenever you are ready.",
                    "承知いたしました。ご準備いたしましたので、下の確認ボタンを押してくださいませ。",
                    preferBilingualJapanese);
            }

            if (ContainsAny(lower, "pomodoro", "focus", "timer", "countdown", "break"))
            {
                return FormatReply(
                    "happy",
                    "Nod",
                    "Certainly! Stay steady with your focus session, and I will keep quiet watch until it is time for your break.",
                    "承知いたしました。集中のお時間ですね。休憩のお時間まで静かにお見守りいたしますわ。",
                    preferBilingualJapanese);
            }

            if (ContainsAny(lower, "memory", "memories", "remember", "note", "prefer"))
            {
                if (!string.IsNullOrEmpty(memorySnippet))
                {
                    return FormatReply(
                        "happy",
                        "Nod",
                        $"Of course I remember! I am keeping \"{memorySnippet}\" in mind for you.",
                        "もちろんですわ。大切なこととしてしっかり覚えております。",
                        preferBilingualJapanese);
                }

                return FormatReply(
                    "relaxed",
                    "Think",
                    "You have not pinned any memories yet, though you can add one anytime so I remember your preferences.",
                    "まだメモは登録されていないようですわね。いつでも追加してくださいませ。",
                    preferBilingualJapanese);
            }

            if (IsGreeting(lower))
            {
                if (!string.IsNullOrEmpty(memorySnippet))
                {
                    return FormatReply(
                        "happy",
                        "Wave",
                        $"{timeGreeting}! I am right here at your desk, and I still remember \"{memorySnippet}\".",
                        $"{jpTimeGreeting}。本日もお側でお手伝いいたしますわ。",
                        preferBilingualJapanese);
                }

                return FormatReply(
                    "happy",
                    "Wave",
                    $"{timeGreeting}! I am right here beside your desktop—ready whenever you want to focus or talk.",
                    $"{jpTimeGreeting}。いつでもお声がけくださいませ。",
                    preferBilingualJapanese);
            }

            if (ContainsAny(lower, "thank", "thanks", "appreciate", "well done", "good job"))
            {
                return FormatReply(
                    "happy",
                    "Bow",
                    "It is truly my pleasure to assist you. Please let me know what we should work on next!",
                    "お役に立てて光栄ですわ。次はどちらを進めましょうか？",
                    preferBilingualJapanese);
            }

            if (ContainsAny(lower, "tired", "exhausted", "sleepy", "stress", "sad", "overwhelmed"))
            {
                return FormatReply(
                    "relaxed",
                    "Nod",
                    "You have been working very hard. Please take a calm breath and allow yourself a brief rest.",
                    "お疲れのご様子ですね。どうか深呼吸して、少しだけお休みくださいませ。",
                    preferBilingualJapanese);
            }

            if (input.Length == 0)
            {
                return FormatReply(
                    "happy",
                    "Wave",
                    $"{timeGreeting}! Whenever you need a quick study check-in or focus timer, just click to talk with me.",
                    $"{jpTimeGreeting}。ご用の際はお気軽にお声がけくださいね。",
                    preferBilingualJapanese);
            }

            if (!string.IsNullOrEmpty(memorySnippet))
            {
                return FormatReply(
                    "relaxed",
                    "Nod",
                    $"{timeGreeting}! Local LM Studio is offline right now, though I am keeping \"{memorySnippet}\" in mind while you work.",
                    $"{jpTimeGreeting}。ただいまオフラインモードですが、変わらずお側に控えておりますわ。",
                    preferBilingualJapanese);
            }

            return FormatReply(
                "relaxed",
                "Think",
                $"{timeGreeting}! Local LM Studio is offline at the moment, so I am staying right here in quiet offline mode whenever you need a focus check-in.",
                $"{jpTimeGreeting}。ただいまオフラインモードでお手伝いしておりますわ。",
                preferBilingualJapanese);
        }

        private static string FormatReply(
            string emotion,
            string gesture,
            string englishText,
            string japaneseText,
            bool preferBilingualJapanese)
        {
            return preferBilingualJapanese && !string.IsNullOrWhiteSpace(japaneseText)
                ? $"[emotion:{emotion}][gesture:{gesture}][jp:{japaneseText}] {englishText}"
                : $"[emotion:{emotion}][gesture:{gesture}] {englishText}";
        }

        private static string GetJapaneseTimeGreeting(DateTime localNow)
        {
            int hour = localNow.Hour;
            if (hour >= 5 && hour < 12) return "おはようございます";
            if (hour >= 12 && hour < 18) return "こんにちは";
            return "こんばんは";
        }

        private static string GetTimeGreeting(DateTime localNow)
        {
            int hour = localNow.Hour;
            if (hour >= 5 && hour < 12) return "Good morning";
            if (hour >= 12 && hour < 18) return "Good afternoon";
            if (hour >= 18 && hour < 23) return "Good evening";
            return "Good evening—it is getting late";
        }

        private static bool IsGreeting(string lower)
        {
            if (lower.Length == 0) return false;
            return lower == "hi" ||
                   lower.StartsWith("hi ", StringComparison.Ordinal) ||
                   lower.StartsWith("hi!", StringComparison.Ordinal) ||
                   lower.StartsWith("hi,", StringComparison.Ordinal) ||
                   ContainsAny(lower, "hello", "hey", "good morning", "good afternoon", "good evening", "miyuki");
        }

        private static string SelectRelevantMemory(string lowerPrompt, IReadOnlyList<string> pinnedMemories)
        {
            if (pinnedMemories == null || pinnedMemories.Count == 0) return string.Empty;

            string firstValid = string.Empty;
            for (int i = 0; i < pinnedMemories.Count; i++)
            {
                string raw = pinnedMemories[i];
                if (string.IsNullOrWhiteSpace(raw)) continue;

                string clean = raw.Trim();
                if (firstValid.Length == 0) firstValid = clean;

                if (lowerPrompt.Length > 0)
                {
                    string[] words = clean.ToLowerInvariant().Split(
                        new[] { ' ', '\t', ',', '.', ';', ':', '!', '?' },
                        StringSplitOptions.RemoveEmptyEntries);

                    for (int w = 0; w < words.Length; w++)
                    {
                        if (words[w].Length >= 4 && lowerPrompt.Contains(words[w]))
                        {
                            return TruncateSnippet(clean);
                        }
                    }
                }
            }

            return firstValid.Length > 0 ? TruncateSnippet(firstValid) : string.Empty;
        }

        private static string TruncateSnippet(string text)
        {
            if (text.Length <= MaxMemoryEchoChars) return text;
            return text.Substring(0, MaxMemoryEchoChars - 3).TrimEnd() + "...";
        }

        private static bool ContainsAny(string text, params string[] needles)
        {
            for (int i = 0; i < needles.Length; i++)
            {
                if (text.Contains(needles[i])) return true;
            }
            return false;
        }
    }
}

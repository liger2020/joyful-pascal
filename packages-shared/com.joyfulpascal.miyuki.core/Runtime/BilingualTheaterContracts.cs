using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Feature #20 (C9) — Bilingual EN-JA Roleplay &amp; Lyric-Shadowing Theater.
    /// Pure deterministic C# contracts, curated offline scenarios (3 EN-JA roleplay scenes + 2 U9 lyric tracks, 0 MB VRAM),
    /// RAM-only autocorrelation pitch-accent [H/L] + timing + transcript + echo-advisory scorer,
    /// F5 LanternGuardrails coaching vetting, and 13-field ASCII Holo-Chalk Board pitch ribbon formatter.
    /// 1:1 mirrored in Android BilingualTheaterEngine.kt and verified against tests/golden/c9_bilingual_theater_vectors.json.
    /// </summary>
    public enum BilingualTheaterMode
    {
        Roleplay = 0,
        LyricShadow = 1
    }

    public enum PitchAccentPattern
    {
        Heiban = 0,
        Atamadaka = 1,
        Nakadaka = 2,
        Odaka = 3
    }

    public enum BilingualTurnLanguage
    {
        Japanese = 0,
        English = 1
    }

    public enum BilingualTheaterSessionPhase
    {
        Idle = 0,
        PlayingPrompt = 1,
        SettlingTail = 2,
        ListeningShadow = 3,
        Scored = 4,
        Yielded = 5
    }

    public sealed class BilingualMoraCue
    {
        public readonly string Mora;
        public readonly string Romaji;
        public readonly bool TargetHigh;
        public readonly int TargetMidiNote;
        public readonly float StartNorm01;
        public readonly float EndNorm01;

        public BilingualMoraCue(
            string mora,
            string romaji,
            bool targetHigh,
            int targetMidiNote = 0,
            float startNorm01 = 0f,
            float endNorm01 = 1f)
        {
            Mora = mora ?? string.Empty;
            Romaji = romaji ?? string.Empty;
            TargetHigh = targetHigh;
            TargetMidiNote = targetMidiNote;
            StartNorm01 = startNorm01;
            EndNorm01 = endNorm01;
        }
    }

    public sealed class BilingualTheaterLine
    {
        public readonly string PhraseId;
        public readonly string SpeakerRole;
        public readonly BilingualTurnLanguage Language;
        public readonly string JaKanji;
        public readonly string JaFurigana;
        public readonly string Romaji;
        public readonly string EnText;
        public readonly PitchAccentPattern AccentPattern;
        public readonly float ExpectedDurationSec;
        public readonly string Emotion;
        public readonly string Gesture;
        public readonly string DifficultyTag;
        public readonly BilingualMoraCue[] MoraCues;

        public BilingualTheaterLine(
            string phraseId,
            string speakerRole,
            BilingualTurnLanguage language,
            string jaKanji,
            string jaFurigana,
            string romaji,
            string enText,
            PitchAccentPattern accentPattern,
            float expectedDurationSec,
            string emotion,
            string gesture,
            string difficultyTag,
            BilingualMoraCue[] moraCues)
        {
            PhraseId = phraseId ?? string.Empty;
            SpeakerRole = speakerRole ?? "Miyuki";
            Language = language;
            JaKanji = jaKanji ?? string.Empty;
            JaFurigana = jaFurigana ?? string.Empty;
            Romaji = romaji ?? string.Empty;
            EnText = enText ?? string.Empty;
            AccentPattern = accentPattern;
            ExpectedDurationSec = Math.Max(0.4f, expectedDurationSec);
            Emotion = emotion ?? "happy";
            Gesture = gesture ?? "Nod";
            DifficultyTag = difficultyTag ?? "N5";
            MoraCues = moraCues ?? Array.Empty<BilingualMoraCue>();
        }

        public string FormatTargetPitchRibbon()
        {
            if (MoraCues == null || MoraCues.Length == 0) return "[L-H]";
            var sb = new StringBuilder(MoraCues.Length * 2 + 2);
            sb.Append('[');
            for (int i = 0; i < MoraCues.Length; i++)
            {
                if (i > 0) sb.Append('-');
                sb.Append(MoraCues[i].TargetHigh ? 'H' : 'L');
            }
            sb.Append(']');
            return sb.ToString();
        }
    }

    public sealed class BilingualTheaterScenario
    {
        public readonly string ScenarioId;
        public readonly string Title;
        public readonly BilingualTheaterMode Mode;
        public readonly string SettingLabel;
        public readonly string DifficultyTag;
        public readonly string SingingSongId;
        public readonly BilingualTheaterLine[] Lines;

        public BilingualTheaterScenario(
            string scenarioId,
            string title,
            BilingualTheaterMode mode,
            string settingLabel,
            string difficultyTag,
            string singingSongId,
            BilingualTheaterLine[] lines)
        {
            ScenarioId = scenarioId ?? string.Empty;
            Title = title ?? string.Empty;
            Mode = mode;
            SettingLabel = settingLabel ?? string.Empty;
            DifficultyTag = difficultyTag ?? "N5";
            SingingSongId = singingSongId ?? string.Empty;
            Lines = lines ?? Array.Empty<BilingualTheaterLine>();
        }
    }

    public readonly struct BilingualShadowingScore
    {
        public readonly string PhraseId;
        public readonly int PitchContourScore0100;
        public readonly int TimingScore0100;
        public readonly int TranscriptScore0100;
        public readonly int OverallScore0100;
        public readonly string TargetContour;
        public readonly string DetectedContour;
        public readonly bool EchoRiskDetected;
        public readonly string EchoAdvisory;
        public readonly string CoachingFeedback;
        public readonly bool UsedPcmPitchTracking;

        public BilingualShadowingScore(
            string phraseId,
            int pitchContourScore0100,
            int timingScore0100,
            int transcriptScore0100,
            int overallScore0100,
            string targetContour,
            string detectedContour,
            bool echoRiskDetected,
            string echoAdvisory,
            string coachingFeedback,
            bool usedPcmPitchTracking)
        {
            PhraseId = phraseId ?? string.Empty;
            PitchContourScore0100 = Math.Clamp(pitchContourScore0100, 0, 100);
            TimingScore0100 = Math.Clamp(timingScore0100, 0, 100);
            TranscriptScore0100 = Math.Clamp(transcriptScore0100, 0, 100);
            OverallScore0100 = Math.Clamp(overallScore0100, 0, 100);
            TargetContour = targetContour ?? "[L-H]";
            DetectedContour = detectedContour ?? "[L-H]";
            EchoRiskDetected = echoRiskDetected;
            EchoAdvisory = echoAdvisory ?? string.Empty;
            CoachingFeedback = coachingFeedback ?? string.Empty;
            UsedPcmPitchTracking = usedPcmPitchTracking;
        }
    }

    [Serializable]
    public sealed class BilingualPhraseBestDto
    {
        public string phraseId = string.Empty;
        public int bestOverallScore;
        public int attempts;
        public bool exportedToFsrs;
        public long lastPracticedUtcMs;

        public BilingualPhraseBestDto Clone()
        {
            return new BilingualPhraseBestDto
            {
                phraseId = phraseId ?? string.Empty,
                bestOverallScore = Math.Clamp(bestOverallScore, 0, 100),
                attempts = Math.Max(0, attempts),
                exportedToFsrs = exportedToFsrs,
                lastPracticedUtcMs = Math.Max(0L, lastPracticedUtcMs)
            };
        }
    }

    [Serializable]
    public sealed class BilingualTheaterStateDto
    {
        public const int MaxStoredPhraseScores = 128;
        public const int MaxCompletedScenarios = 32;

        public string preferredMode = "Roleplay";
        public string lastScenarioId = "shibuya_cafe";
        public float replaySpeed = 1.0f;
        public bool showFurigana = true;
        public bool showRomaji = true;
        public bool showHoloChalk = true;
        public bool autoAdvance;
        public List<BilingualPhraseBestDto> phraseScores = new List<BilingualPhraseBestDto>();
        public List<string> completedScenarioIds = new List<string>();

        public void Sanitize()
        {
            preferredMode = string.Equals(preferredMode, "LyricShadow", StringComparison.OrdinalIgnoreCase)
                ? "LyricShadow"
                : "Roleplay";
            if (string.IsNullOrWhiteSpace(lastScenarioId) || BilingualTheaterCatalog.FindScenario(lastScenarioId) == null)
            {
                lastScenarioId = preferredMode == "LyricShadow" ? "lyric_crystal_idol" : "shibuya_cafe";
            }
            replaySpeed = float.IsFinite(replaySpeed) ? Math.Clamp(replaySpeed, 0.65f, 1.0f) : 1.0f;

            if (phraseScores == null) phraseScores = new List<BilingualPhraseBestDto>();
            var dedup = new Dictionary<string, BilingualPhraseBestDto>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < phraseScores.Count; i++)
            {
                BilingualPhraseBestDto p = phraseScores[i];
                if (p == null || string.IsNullOrWhiteSpace(p.phraseId)) continue;
                string safeId = BilingualTheaterSolver.SanitizePhraseId(p.phraseId);
                if (safeId.Length == 0) continue;
                BilingualPhraseBestDto clean = p.Clone();
                clean.phraseId = safeId;
                dedup[safeId] = clean;
                if (dedup.Count >= MaxStoredPhraseScores) break;
            }
            phraseScores = new List<BilingualPhraseBestDto>(dedup.Values);

            if (completedScenarioIds == null) completedScenarioIds = new List<string>();
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cleanDone = new List<string>();
            for (int i = 0; i < completedScenarioIds.Count && cleanDone.Count < MaxCompletedScenarios; i++)
            {
                string sid = completedScenarioIds[i]?.Trim();
                if (!string.IsNullOrEmpty(sid) && BilingualTheaterCatalog.FindScenario(sid) != null && done.Add(sid))
                {
                    cleanDone.Add(sid);
                }
            }
            completedScenarioIds = cleanDone;
        }

        public BilingualTheaterStateDto Clone()
        {
            Sanitize();
            var copy = new BilingualTheaterStateDto
            {
                preferredMode = preferredMode,
                lastScenarioId = lastScenarioId,
                replaySpeed = replaySpeed,
                showFurigana = showFurigana,
                showRomaji = showRomaji,
                showHoloChalk = showHoloChalk,
                autoAdvance = autoAdvance,
                phraseScores = new List<BilingualPhraseBestDto>(phraseScores.Count),
                completedScenarioIds = new List<string>(completedScenarioIds)
            };
            for (int i = 0; i < phraseScores.Count; i++) copy.phraseScores.Add(phraseScores[i].Clone());
            return copy;
        }
    }

    public static class BilingualTheaterCatalog
    {
        private static BilingualMoraCue[] BuildMoraCues(string[] moras, string[] romajis, bool[] highs, int[] midis = null)
        {
            int n = Math.Min(moras.Length, Math.Min(romajis.Length, highs.Length));
            var arr = new BilingualMoraCue[n];
            for (int i = 0; i < n; i++)
            {
                int midi = (midis != null && i < midis.Length) ? midis[i] : 0;
                arr[i] = new BilingualMoraCue(moras[i], romajis[i], highs[i], midi, (float)i / n, (float)(i + 1) / n);
            }
            return arr;
        }

        public static readonly BilingualTheaterScenario[] Scenarios =
        {
            new BilingualTheaterScenario(
                scenarioId: "shibuya_cafe",
                title: "Cozy Shibuya Cafe Order",
                mode: BilingualTheaterMode.Roleplay,
                settingLabel: "Shibuya Window Cafe",
                difficultyTag: "N5",
                singingSongId: string.Empty,
                lines: new[]
                {
                    new BilingualTheaterLine(
                        "cafe_01", "Miyuki (Barista)", BilingualTurnLanguage.Japanese,
                        "いらっしゃいませ！ご注文は？", "いらっしゃいませ！ごちゅうもんは？",
                        "Irasshaimase! Go-chuumon wa?", "Welcome in! What would you like to order?",
                        PitchAccentPattern.Nakadaka, 2.2f, "happy", "Wave", "N5",
                        BuildMoraCues(new[] { "い", "らっ", "しゃい", "ま", "せ" }, new[] { "i", "ra", "shai", "ma", "se" }, new[] { false, true, true, true, false })),
                    new BilingualTheaterLine(
                        "cafe_02", "Learner (You)", BilingualTurnLanguage.Japanese,
                        "温かい抹茶ラテをお願いします。", "あたたかい まっちゃラテを おねがいします。",
                        "Atatakai matcha rate o onegaishimasu.", "A hot matcha latte, please.",
                        PitchAccentPattern.Heiban, 2.8f, "happy", "Nod", "N5",
                        BuildMoraCues(new[] { "あ", "た", "た", "か", "い", "ま", "っちゃ" }, new[] { "a", "ta", "ta", "ka", "i", "ma", "cha" }, new[] { false, true, true, true, true, false, true })),
                    new BilingualTheaterLine(
                        "cafe_03", "Miyuki (Barista)", BilingualTurnLanguage.Japanese,
                        "店内で召し上がりますか？", "てんないで めしあがりますか？",
                        "Tennai de meshiagarimasu ka?", "Will you be enjoying that here in the cafe?",
                        PitchAccentPattern.Nakadaka, 2.3f, "curious", "Think", "N5",
                        BuildMoraCues(new[] { "てん", "な", "い", "で", "め", "し" }, new[] { "ten", "na", "i", "de", "me", "shi" }, new[] { true, false, false, false, false, true })),
                    new BilingualTheaterLine(
                        "cafe_04", "Learner (You)", BilingualTurnLanguage.Japanese,
                        "はい、ここでいただきます。", "はい、ここで いただきます。",
                        "Hai, koko de itadakimasu.", "Yes, I will have it here, thank you.",
                        PitchAccentPattern.Heiban, 2.2f, "happy", "Nod", "N5",
                        BuildMoraCues(new[] { "こ", "こ", "で", "い", "た", "だ", "き" }, new[] { "ko", "ko", "de", "i", "ta", "da", "ki" }, new[] { false, true, true, false, true, true, true }))
                }),
            new BilingualTheaterScenario(
                scenarioId: "moonlit_balcony",
                title: "Moonlit Balcony Catch-Up",
                mode: BilingualTheaterMode.Roleplay,
                settingLabel: "Tokyo Night Balcony",
                difficultyTag: "N4",
                singingSongId: string.Empty,
                lines: new[]
                {
                    new BilingualTheaterLine(
                        "balcony_01", "Miyuki", BilingualTurnLanguage.Japanese,
                        "今夜は月がとてもきれいですね。", "こんやは つきが とても きれいですね。",
                        "Konya wa tsuki ga totemo kirei desu ne.", "The moon is so lovely tonight, isn't it?",
                        PitchAccentPattern.Atamadaka, 2.6f, "happy", "Gentle", "N4",
                        BuildMoraCues(new[] { "こん", "や", "は", "つ", "き", "が" }, new[] { "kon", "ya", "wa", "tsu", "ki", "ga" }, new[] { true, false, false, false, true, false })),
                    new BilingualTheaterLine(
                        "balcony_02", "Learner (You)", BilingualTurnLanguage.Japanese,
                        "今日も一日お疲れさまでした。", "きょうも いちにち おつかれさまでした。",
                        "Kyou mo ichinichi otsukaresama deshita.", "Thank you for your hard work today too.",
                        PitchAccentPattern.Heiban, 2.7f, "happy", "Nod", "N4",
                        BuildMoraCues(new[] { "お", "つ", "か", "れ", "さ", "ま" }, new[] { "o", "tsu", "ka", "re", "sa", "ma" }, new[] { false, true, true, true, true, true })),
                    new BilingualTheaterLine(
                        "balcony_03", "Miyuki", BilingualTurnLanguage.English,
                        "少し休憩しましょうか？", "すこし きゅうけい しましょうか？",
                        "Sukoshi kyuukei shimashou ka?", "Shall we take a quiet five-minute break together?",
                        PitchAccentPattern.Nakadaka, 2.4f, "happy", "Wave", "N4",
                        BuildMoraCues(new[] { "す", "こ", "し", "きゅう", "け", "い" }, new[] { "su", "ko", "shi", "kyuu", "ke", "i" }, new[] { false, true, false, false, true, true })),
                    new BilingualTheaterLine(
                        "balcony_04", "Learner (You)", BilingualTurnLanguage.Japanese,
                        "ありがとう、また明日も頑張ろうね。", "ありがとう、また あしたも がんばろうね。",
                        "Arigatou, mata ashita mo ganbarou ne.", "Thanks, let's do our best tomorrow too.",
                        PitchAccentPattern.Nakadaka, 2.6f, "happy", "Cheer", "N4",
                        BuildMoraCues(new[] { "あ", "り", "が", "と", "う" }, new[] { "a", "ri", "ga", "to", "u" }, new[] { false, true, false, false, false }))
                }),
            new BilingualTheaterScenario(
                scenarioId: "study_library",
                title: "Study Library Collaboration",
                mode: BilingualTheaterMode.Roleplay,
                settingLabel: "Cozy Study Desk",
                difficultyTag: "N3",
                singingSongId: string.Empty,
                lines: new[]
                {
                    new BilingualTheaterLine(
                        "library_01", "Miyuki", BilingualTurnLanguage.Japanese,
                        "この公式を一緒に確認しましょう。", "この こうしきを いっしょに かくにん しましょう。",
                        "Kono koushiki o issho ni kakunin shimashou.", "Let's verify this formula step by step together.",
                        PitchAccentPattern.Heiban, 2.9f, "curious", "Think", "N3",
                        BuildMoraCues(new[] { "こ", "う", "し", "き", "か", "く", "にん" }, new[] { "ko", "u", "shi", "ki", "ka", "ku", "nin" }, new[] { false, true, true, true, false, true, true })),
                    new BilingualTheaterLine(
                        "library_02", "Learner (You)", BilingualTurnLanguage.Japanese,
                        "ここの手順が少し分かりにくいです。", "ここの てじゅんが すこし わかりにくいです。",
                        "Koko no tejun ga sukoshi wakarinikui desu.", "This step right here is a little hard to follow.",
                        PitchAccentPattern.Nakadaka, 2.8f, "curious", "Nod", "N3",
                        BuildMoraCues(new[] { "て", "じゅん", "が", "わ", "か", "り" }, new[] { "te", "jun", "ga", "wa", "ka", "ri" }, new[] { false, true, false, false, true, true })),
                    new BilingualTheaterLine(
                        "library_03", "Miyuki", BilingualTurnLanguage.English,
                        "なるほど、図で描くと分かりやすいですね！", "なるほど、ずで かくと わかりやすいですね！",
                        "Naruhodo, zu de kaku to wakariyasui desu ne!", "Aha! Sketching it as a diagram makes it crystal clear!",
                        PitchAccentPattern.Heiban, 2.7f, "excited", "Cheer", "N3",
                        BuildMoraCues(new[] { "な", "る", "ほ", "ど", "ず", "で" }, new[] { "na", "ru", "ho", "do", "zu", "de" }, new[] { false, true, true, true, false, true })),
                    new BilingualTheaterLine(
                        "library_04", "Learner (You)", BilingualTurnLanguage.Japanese,
                        "次は練習問題を解いてみよう。", "つぎは れんしゅう もんだいを といてみよう。",
                        "Tsugi wa renshuu mondai o toite miyou.", "Next let's try solving a practice problem.",
                        PitchAccentPattern.Odaka, 2.6f, "happy", "Nod", "N3",
                        BuildMoraCues(new[] { "つ", "ぎ", "は", "れ", "ん", "しゅう" }, new[] { "tsu", "gi", "wa", "re", "n", "shuu" }, new[] { false, true, false, false, true, true }))
                }),
            new BilingualTheaterScenario(
                scenarioId: "lyric_crystal_idol",
                title: "Crystal Idol Chorus (U9 Shadow)",
                mode: BilingualTheaterMode.LyricShadow,
                settingLabel: "Crystal Holo Stage",
                difficultyTag: "N4",
                singingSongId: "crystal_idol_chorus",
                lines: new[]
                {
                    new BilingualTheaterLine(
                        "lyric_ci_01", "Miyuki (Lead)", BilingualTurnLanguage.Japanese,
                        "煌めく星空 ステージへ！", "きらめく ほしぞら ステージへ！",
                        "Kirameku hoshizora suteeji e!", "Shining starry sky, onto the stage!",
                        PitchAccentPattern.Heiban, 3.0f, "excited", "Cheer", "N4",
                        BuildMoraCues(new[] { "き", "ら", "め", "く", "ほ", "し" }, new[] { "ki", "ra", "me", "ku", "ho", "shi" }, new[] { false, true, true, true, true, true }, new[] { 69, 71, 73, 74, 76, 73 })),
                    new BilingualTheaterLine(
                        "lyric_ci_02", "Learner Shadow", BilingualTurnLanguage.Japanese,
                        "響けハーモニー 君のもとへ", "ひびけ ハーモニー きみの もとへ",
                        "Hibike haamonii kimi no moto e", "Resound, harmony, straight to you",
                        PitchAccentPattern.Nakadaka, 3.1f, "happy", "Wave", "N4",
                        BuildMoraCues(new[] { "ひ", "び", "け", "は", "も", "に" }, new[] { "hi", "bi", "ke", "ha", "mo", "ni" }, new[] { false, true, false, true, true, false }, new[] { 67, 71, 69, 74, 76, 71 })),
                    new BilingualTheaterLine(
                        "lyric_ci_03", "Duet Finale", BilingualTurnLanguage.Japanese,
                        "夢のリズム ずっと歌おう！", "ゆめの リズム ずっと うたおう！",
                        "Yume no rizumu zutto utaou!", "Let's keep singing the rhythm of our dreams!",
                        PitchAccentPattern.Heiban, 3.0f, "excited", "Cheer", "N4",
                        BuildMoraCues(new[] { "ゆ", "め", "の", "り", "ず", "む" }, new[] { "yu", "me", "no", "ri", "zu", "mu" }, new[] { false, true, true, true, true, true }, new[] { 69, 73, 74, 76, 78, 76 }))
                }),
            new BilingualTheaterScenario(
                scenarioId: "lyric_moonlit_lullaby",
                title: "Moonlit Lullaby (U9 Shadow)",
                mode: BilingualTheaterMode.LyricShadow,
                settingLabel: "Moonlit Study Balcony",
                difficultyTag: "N5",
                singingSongId: "moonlit_lullaby",
                lines: new[]
                {
                    new BilingualTheaterLine(
                        "lyric_ml_01", "Miyuki (Lead)", BilingualTurnLanguage.Japanese,
                        "静かな夜風 そっと揺れて", "しずかな よかぜ そっと ゆれて",
                        "Shizuka na yokaze sotto yurete", "A quiet night breeze swaying gently",
                        PitchAccentPattern.Atamadaka, 3.4f, "happy", "Gentle", "N5",
                        BuildMoraCues(new[] { "し", "ず", "か", "な", "よ", "か" }, new[] { "shi", "zu", "ka", "na", "yo", "ka" }, new[] { true, false, false, false, false, true }, new[] { 69, 66, 64, 62, 64, 67 })),
                    new BilingualTheaterLine(
                        "lyric_ml_02", "Learner Shadow", BilingualTurnLanguage.Japanese,
                        "青い月明かり 包み込むよ", "あおい つきあかり つつみこむよ",
                        "Aoi tsukiakari tsutsumikomu yo", "Blue moonlight wraps softly around us",
                        PitchAccentPattern.Nakadaka, 3.4f, "happy", "Nod", "N5",
                        BuildMoraCues(new[] { "あ", "お", "い", "つ", "き", "あ" }, new[] { "a", "o", "i", "tsu", "ki", "a" }, new[] { false, true, false, false, true, true }, new[] { 64, 67, 64, 62, 66, 67 })),
                    new BilingualTheaterLine(
                        "lyric_ml_03", "Duet Finale", BilingualTurnLanguage.Japanese,
                        "おやすみ また明日会おうね", "おやすみ また あした あおうね",
                        "Oyasumi mata ashita aou ne", "Good night, let's meet again tomorrow",
                        PitchAccentPattern.Heiban, 3.2f, "happy", "Gentle", "N5",
                        BuildMoraCues(new[] { "お", "や", "す", "み", "ま", "た" }, new[] { "o", "ya", "su", "mi", "ma", "ta" }, new[] { false, true, true, true, false, true }, new[] { 62, 66, 67, 69, 64, 66 }))
                })
        };

        public static BilingualTheaterScenario FindScenario(string scenarioId)
        {
            if (string.IsNullOrWhiteSpace(scenarioId)) return null;
            string clean = scenarioId.Trim();
            for (int i = 0; i < Scenarios.Length; i++)
            {
                if (string.Equals(Scenarios[i].ScenarioId, clean, StringComparison.OrdinalIgnoreCase))
                    return Scenarios[i];
            }
            return null;
        }

        public static bool TryFindPhrase(string phraseId, out BilingualTheaterScenario scenario, out int lineIndex)
        {
            scenario = null;
            lineIndex = -1;
            if (string.IsNullOrWhiteSpace(phraseId)) return false;
            string clean = phraseId.Trim();
            for (int s = 0; s < Scenarios.Length; s++)
            {
                BilingualTheaterLine[] lines = Scenarios[s].Lines;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (string.Equals(lines[i].PhraseId, clean, StringComparison.OrdinalIgnoreCase))
                    {
                        scenario = Scenarios[s];
                        lineIndex = i;
                        return true;
                    }
                }
            }
            return false;
        }

        public static BilingualTheaterScenario GetDefaultScenario(BilingualTheaterMode mode)
        {
            for (int i = 0; i < Scenarios.Length; i++)
            {
                if (Scenarios[i].Mode == mode) return Scenarios[i];
            }
            return Scenarios[0];
        }
    }

    /// <summary>
    /// Pure deterministic scorer, FSRS card key helper, and ASCII Holo-Chalk pitch-ribbon formatter
    /// for Feature #20 (C9). Zero Unity MonoBehaviour or disk I/O dependencies; .NET Standard 2.1 safe.
    /// </summary>
    public static class BilingualTheaterSolver
    {
        public const float MinReplaySpeed = 0.65f;
        public const float MaxReplaySpeed = 1.00f;
        public const float HalfDuplexRoomTailSec = 0.18f;
        public const float PitchHysteresisSemitones = 1.2f;
        public const float EchoBleedRmsThreshold = 0.22f;
        public const string FsrsKeyPrefix = "c9_";
        public const string HeadphoneEchoAdvisoryText = "Use headphones for cleaner pitch-accent tracking";
        private const float Ln2 = 0.6931471805599453f;

        public static string SanitizePhraseId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(Math.Min(48, raw.Length));
            for (int i = 0; i < raw.Length && sb.Length < 48; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                    sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        public static string BuildFsrsCardKey(string phraseId)
        {
            string clean = SanitizePhraseId(phraseId);
            if (clean.Length == 0) return string.Empty;
            return clean.StartsWith(FsrsKeyPrefix, StringComparison.OrdinalIgnoreCase)
                ? clean
                : FsrsKeyPrefix + clean;
        }

        public static string ExtractPhraseIdFromFsrsKey(string cardKey)
        {
            string clean = SanitizePhraseId(cardKey);
            if (clean.StartsWith(FsrsKeyPrefix, StringComparison.OrdinalIgnoreCase))
                return clean.Substring(FsrsKeyPrefix.Length);
            return clean;
        }

        /// <summary>
        /// Strips non-ASCII characters (Kanji/Kana/emoji) and control chars cleanly into 7-bit printable ASCII
        /// for Desktop's 5x7 ChalkBoardTextureRenderer and Android's holoChalkBoard.js Canvas2D.
        /// </summary>
        public static string SanitizeHoloChalkAscii(string raw, int maxLen = 64)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(Math.Min(maxLen, raw.Length));
            bool prevSpace = false;
            bool inTag = false;
            for (int i = 0; i < raw.Length && sb.Length < maxLen; i++)
            {
                char c = raw[i];
                if (c == '<') { inTag = true; continue; }
                if (c == '>') { inTag = false; continue; }
                if (inTag) continue;
                if (c >= 32 && c <= 126)
                {
                    if (c == ' ')
                    {
                        if (!prevSpace && sb.Length > 0) sb.Append(' ');
                        prevSpace = true;
                    }
                    else
                    {
                        sb.Append(c);
                        prevSpace = false;
                    }
                }
                else if (c == '\n' || c == '\r' || c == '\t')
                {
                    if (!prevSpace && sb.Length > 0) sb.Append(' ');
                    prevSpace = true;
                }
            }
            return sb.ToString().Trim();
        }

        public static string StripTmpTags(string raw, int maxLen = 180)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(Math.Min(maxLen, raw.Length));
            bool inTag = false;
            for (int i = 0; i < raw.Length && sb.Length < maxLen; i++)
            {
                char c = raw[i];
                if (c == '<') { inTag = true; continue; }
                if (c == '>') { inTag = false; continue; }
                if (!inTag && !char.IsControl(c)) sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        public static int ComputeTimingScore(float observedDurationSec, float expectedBaseDurationSec, float replaySpeed)
        {
            float speed = float.IsFinite(replaySpeed) ? Math.Clamp(replaySpeed, MinReplaySpeed, MaxReplaySpeed) : 1.0f;
            float baseDur = float.IsFinite(expectedBaseDurationSec) ? Math.Max(0.4f, expectedBaseDurationSec) : 2.0f;
            float expectedDur = baseDur / speed;
            float obs = float.IsFinite(observedDurationSec) && observedDurationSec > 0.05f ? observedDurationSec : expectedDur;
            float ratio = obs / expectedDur;
            float raw = MathF.Exp(-MathF.Abs(ratio - 1.0f) * 2.2f) * 100f;
            return Math.Clamp((int)MathF.Floor(raw + 0.5f), 0, 100);
        }

        public static int ComputeTranscriptOverlapScore(BilingualTheaterLine line, string transcript)
        {
            if (line == null || string.IsNullOrWhiteSpace(transcript)) return 0;
            string cleanIn = NormalizeForOverlap(transcript);
            if (cleanIn.Length == 0) return 0;

            int best = 0;
            string[] refs = { line.JaKanji, line.JaFurigana, line.Romaji, line.EnText };
            for (int r = 0; r < refs.Length; r++)
            {
                string cleanRef = NormalizeForOverlap(refs[r]);
                if (cleanRef.Length == 0) continue;
                int score = ComputeBigramJaccard0100(cleanIn, cleanRef);
                if (score > best) best = score;
            }
            return best;
        }

        private static string NormalizeForOverlap(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        private static int ComputeBigramJaccard0100(string a, string b)
        {
            if (a == b) return 100;
            if (a.Length < 2 || b.Length < 2)
            {
                return (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal)) ? 85 : 0;
            }
            var setA = new HashSet<string>(StringComparer.Ordinal);
            var setB = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < a.Length - 1; i++) setA.Add(a.Substring(i, 2));
            for (int i = 0; i < b.Length - 1; i++) setB.Add(b.Substring(i, 2));
            int inter = 0;
            foreach (string g in setA) if (setB.Contains(g)) inter++;
            int union = setA.Count + setB.Count - inter;
            if (union <= 0) return 0;
            return Math.Clamp((int)MathF.Floor((inter * 100f / union) + 0.5f), 0, 100);
        }

        /// <summary>
        /// Evaluates a learner's shadowing utterance strictly in RAM using GentleSenseSolver autocorrelation F0
        /// (40 ms window / 20 ms hop), +/-1.2 st pitch-accent hysteresis, tempo-scaled timing, transcript overlap,
        /// non-blocking headphone echo advisory, and F5 LanternGuardrails coaching copy vetting.
        /// </summary>
        public static BilingualShadowingScore EvaluateUtterance(
            BilingualTheaterLine targetLine,
            float[] monoPcmSamples,
            int sampleRate,
            float replaySpeed,
            string sttTranscript,
            float observedDurationSec,
            float playbackBleedRms01 = 0f)
        {
            BilingualTheaterLine line = targetLine ?? BilingualTheaterCatalog.Scenarios[0].Lines[0];
            float speed = float.IsFinite(replaySpeed) ? Math.Clamp(replaySpeed, MinReplaySpeed, MaxReplaySpeed) : 1.0f;
            float bleed = float.IsFinite(playbackBleedRms01) ? Math.Clamp(playbackBleedRms01, 0f, 1f) : 0f;
            string targetContour = line.FormatTargetPitchRibbon();

            float effectiveObsDur = (float.IsFinite(observedDurationSec) && observedDurationSec > 0.05f)
                ? observedDurationSec
                : ((monoPcmSamples != null && sampleRate >= 8000 && monoPcmSamples.Length > 0)
                    ? (float)monoPcmSamples.Length / sampleRate
                    : (line.ExpectedDurationSec / speed));

            int timingScore = ComputeTimingScore(effectiveObsDur, line.ExpectedDurationSec, speed);
            bool hasTranscript = !string.IsNullOrWhiteSpace(sttTranscript);
            int transcriptScore = hasTranscript ? ComputeTranscriptOverlapScore(line, sttTranscript) : 0;

            // Extract voiced F0 samples (40 ms window, 20 ms hop) via GentleSenseSolver strictly in RAM
            var voicedF0 = new List<float>(64);
            var voicedNormPos = new List<float>(64);
            if (monoPcmSamples != null && sampleRate >= 8000 && monoPcmSamples.Length >= 256)
            {
                int winLen = Math.Clamp((int)MathF.Floor(sampleRate * 0.040f + 0.5f), 256, 2048);
                int hopLen = Math.Max(128, winLen / 2);
                int totalLen = monoPcmSamples.Length;
                for (int off = 0; off + winLen <= totalLen; off += hopLen)
                {
                    GentleSenseVocalFeatureSample s = GentleSenseSolver.AnalyzeVocalPcmFrame(
                        monoPcmSamples, off, winLen, sampleRate, (double)off / sampleRate);
                    if (s.IsVoiced && s.F0Hz >= 80f && s.F0Hz <= 900f)
                    {
                        voicedF0.Add(s.F0Hz);
                        voicedNormPos.Add((off + winLen * 0.5f) / totalLen);
                    }
                }
            }

            bool usedPcmPitch = voicedF0.Count >= 4 && line.MoraCues.Length > 0;
            int pitchScore;
            string detectedContour = targetContour;
            float pitchStdSemitones = 2.0f;

            if (usedPcmPitch)
            {
                var sorted = new List<float>(voicedF0);
                sorted.Sort();
                int loIdx = Math.Clamp((int)MathF.Floor((sorted.Count - 1) * 0.08f), 0, sorted.Count - 1);
                int hiIdx = Math.Clamp((int)MathF.Floor((sorted.Count - 1) * 0.92f), 0, sorted.Count - 1);
                float loF0 = Math.Max(40f, sorted[loIdx]);
                float hiF0 = Math.Max(40f, sorted[hiIdx]);
                float refF0 = MathF.Sqrt(loF0 * hiF0);

                var frameSt = new float[voicedF0.Count];
                double meanSt = 0.0;
                for (int i = 0; i < voicedF0.Count; i++)
                {
                    float st = 12f * (MathF.Log(voicedF0[i] / refF0) / Ln2);
                    frameSt[i] = st;
                    meanSt += st;
                }
                meanSt /= voicedF0.Count;
                double varSt = 0.0;
                for (int i = 0; i < frameSt.Length; i++)
                {
                    double d = frameSt[i] - meanSt;
                    varSt += d * d;
                }
                pitchStdSemitones = (float)Math.Sqrt(varSt / frameSt.Length);

                int moraCount = line.MoraCues.Length;
                bool[] detectedHigh = new bool[moraCount];
                float halfHyst = PitchHysteresisSemitones * 0.5f; // +/-0.6 st around median -> 1.2 st total hysteresis band
                bool prevHigh = line.MoraCues[0].TargetHigh;

                for (int m = 0; m < moraCount; m++)
                {
                    float bStart = (float)m / moraCount;
                    float bEnd = (float)(m + 1) / moraCount;
                    float sum = 0f;
                    int cnt = 0;
                    for (int f = 0; f < voicedNormPos.Count; f++)
                    {
                        if (voicedNormPos[f] >= bStart && (voicedNormPos[f] < bEnd || (m == moraCount - 1 && voicedNormPos[f] <= 1.01f)))
                        {
                            sum += frameSt[f];
                            cnt++;
                        }
                    }
                    if (cnt == 0)
                    {
                        detectedHigh[m] = prevHigh;
                    }
                    else
                    {
                        float avgSt = sum / cnt;
                        if (m == 0)
                        {
                            detectedHigh[m] = avgSt >= 0f;
                        }
                        else if (prevHigh)
                        {
                            detectedHigh[m] = avgSt >= -halfHyst;
                        }
                        else
                        {
                            detectedHigh[m] = avgSt >= halfHyst;
                        }
                        prevHigh = detectedHigh[m];
                    }
                }

                int matches = 0;
                var detSb = new StringBuilder(moraCount * 2 + 2);
                detSb.Append('[');
                for (int m = 0; m < moraCount; m++)
                {
                    if (m > 0) detSb.Append('-');
                    detSb.Append(detectedHigh[m] ? 'H' : 'L');
                    if (detectedHigh[m] == line.MoraCues[m].TargetHigh) matches++;
                }
                detSb.Append(']');
                detectedContour = detSb.ToString();
                pitchScore = Math.Clamp((int)MathF.Floor((matches * 100f / moraCount) + 0.5f), 0, 100);
            }
            else if (hasTranscript)
            {
                pitchScore = Math.Clamp((int)MathF.Floor(transcriptScore * 0.85f + 0.5f), 0, 100);
                detectedContour = "[TEXT-ONLY]";
            }
            else
            {
                pitchScore = Math.Clamp((int)MathF.Floor(timingScore * 0.80f + 0.5f), 0, 100);
                detectedContour = "[TIMING-ONLY]";
            }

            float weightedOverall;
            if (usedPcmPitch && hasTranscript)
                weightedOverall = 0.45f * pitchScore + 0.30f * timingScore + 0.25f * transcriptScore;
            else if (usedPcmPitch)
                weightedOverall = 0.60f * pitchScore + 0.40f * timingScore;
            else if (hasTranscript)
                weightedOverall = 0.45f * timingScore + 0.55f * transcriptScore;
            else
                weightedOverall = timingScore;

            int overallScore = Math.Clamp((int)MathF.Floor(weightedOverall + 0.5f), 0, 100);

            // Non-blocking headphone echo advisory (never penalizes learner score!)
            bool echoRisk = bleed >= EchoBleedRmsThreshold ||
                            (usedPcmPitch && voicedF0.Count >= 8 && pitchStdSemitones < 0.15f && bleed >= 0.10f);
            string echoAdvisory = echoRisk ? HeadphoneEchoAdvisoryText : string.Empty;

            string rawCoaching = overallScore >= 85
                ? $"Lovely flow! Pitch ({pitchScore}%) and timing ({timingScore}%) locked right in."
                : (overallScore >= 65
                    ? $"Nice progress! Try a 0.75x slow replay to feel the {line.AccentPattern} contour {targetContour}."
                    : $"Warm start! Tap Slow Replay (0.65x) and listen once more—every relaxed take builds muscle memory.");
            string vettedCoaching = LanternGuardrailsSolver.AuditCompanionReply(rawCoaching, null).SanitizedReply;

            return new BilingualShadowingScore(
                phraseId: line.PhraseId,
                pitchContourScore0100: pitchScore,
                timingScore0100: timingScore,
                transcriptScore0100: transcriptScore,
                overallScore0100: overallScore,
                targetContour: targetContour,
                detectedContour: detectedContour,
                echoRiskDetected: echoRisk,
                echoAdvisory: echoAdvisory,
                coachingFeedback: vettedCoaching,
                usedPcmPitchTracking: usedPcmPitch);
        }

        /// <summary>
        /// Formats the current C9 Bilingual Theater turn into the exact existing 13-field
        /// <see cref="HoloChalkBoardRenderData"/> (zero CompanionBridge changes), strictly 7-bit printable ASCII
        /// for crisp 5x7 Desktop ChalkBoardTextureRenderer and Android holoChalkBoard.js Canvas2D output.
        /// </summary>
        public static HoloChalkBoardRenderData BuildHoloChalkRenderData(
            BilingualTheaterScenario scenario,
            int lineIndex,
            float replaySpeed,
            BilingualShadowingScore? lastScore,
            bool showRomaji = true)
        {
            BilingualTheaterScenario safeScen = scenario ?? BilingualTheaterCatalog.Scenarios[0];
            int idx = safeScen.Lines.Length > 0
                ? ((lineIndex % safeScen.Lines.Length) + safeScen.Lines.Length) % safeScen.Lines.Length
                : 0;
            BilingualTheaterLine line = safeScen.Lines[idx];
            float speed = Math.Clamp(float.IsFinite(replaySpeed) ? replaySpeed : 1.0f, MinReplaySpeed, MaxReplaySpeed);
            string speedTag = speed < 0.95f
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00}x SLOW", speed)
                : "1.00x LIVE";

            string romajiLine = showRomaji
                ? SanitizeHoloChalkAscii(line.Romaji, 56)
                : SanitizeHoloChalkAscii($"[{line.DifficultyTag}] Listen & Shadow", 56);
            string ribbonLine = SanitizeHoloChalkAscii($"Pitch ({line.AccentPattern}): {line.FormatTargetPitchRibbon()}", 56);
            string enLine = SanitizeHoloChalkAscii($"EN: {line.EnText}", 56);

            string scoreBullet1 = lastScore.HasValue
                ? SanitizeHoloChalkAscii($"Score {lastScore.Value.OverallScore0100}% | Pitch {lastScore.Value.PitchContourScore0100}% | Time {lastScore.Value.TimingScore0100}%", 56)
                : SanitizeHoloChalkAscii("Tap Listen or Slow 0.65x, then Shadow Mic", 56);
            string scoreBullet2 = lastScore.HasValue
                ? SanitizeHoloChalkAscii($"Yours: {lastScore.Value.DetectedContour} vs {lastScore.Value.TargetContour}", 56)
                : SanitizeHoloChalkAscii($"Turn {idx + 1}/{safeScen.Lines.Length} | Mode: {safeScen.Mode}", 56);
            string synthesis = lastScore.HasValue && lastScore.Value.EchoRiskDetected
                ? SanitizeHoloChalkAscii($"TIP: {HeadphoneEchoAdvisoryText}", 62)
                : SanitizeHoloChalkAscii(lastScore.HasValue ? lastScore.Value.CoachingFeedback : $"Setting: {safeScen.SettingLabel} ({line.DifficultyTag})", 62);

            return new HoloChalkBoardRenderData
            {
                Topic = SanitizeHoloChalkAscii($"C9 THEATER: {safeScen.Title}", 48),
                ProSpeakerName = SanitizeHoloChalkAscii(line.SpeakerRole, 20),
                ConSpeakerName = "SHADOW COACH",
                ProBullets = new[] { romajiLine, ribbonLine, enLine },
                ConBullets = new[] { scoreBullet1, scoreBullet2 },
                ActiveCitation = SanitizeHoloChalkAscii($"[{line.PhraseId} | {line.DifficultyTag} | {speedTag}]", 42),
                SynthesisLine = synthesis,
                HighlightSide = lastScore.HasValue ? HoloChalkHighlightSide.Con : HoloChalkHighlightSide.Pro,
                HighlightBulletIndex = 0,
                StatusBadge = SanitizeHoloChalkAscii($"{speedTag} {idx + 1}/{safeScen.Lines.Length}", 22),
                ProAccentColor = new Color(0.36f, 0.85f, 0.96f, 1f),
                ConAccentColor = new Color(0.95f, 0.52f, 0.78f, 1f),
                IsDuoLayout = false
            };
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Result of a tactile touch-zone or cursor-toy catch micro-reaction.
    /// </summary>
    public readonly struct TactileReactionResult
    {
        public readonly TouchZoneKind Zone;
        public readonly CursorToyKind Toy;
        public readonly string EnglishText;
        public readonly string JapaneseText;
        public readonly string Emotion;
        public readonly string Gesture;
        public readonly bool UsedLiveLlm;
        public readonly bool WasDebounced;
        public readonly int StreakCount;

        public TactileReactionResult(
            TouchZoneKind zone,
            CursorToyKind toy,
            string englishText,
            string japaneseText,
            string emotion,
            string gesture,
            bool usedLiveLlm,
            bool wasDebounced,
            int streakCount)
        {
            Zone = zone;
            Toy = toy;
            EnglishText = englishText ?? string.Empty;
            JapaneseText = japaneseText ?? string.Empty;
            Emotion = string.IsNullOrWhiteSpace(emotion) ? "happy" : emotion;
            Gesture = string.IsNullOrWhiteSpace(gesture) ? "Idle" : gesture;
            UsedLiveLlm = usedLiveLlm;
            WasDebounced = wasDebounced;
            StreakCount = streakCount;
        }
    }

    /// <summary>
    /// Debounced, single-flight local LLM micro-reaction service for multi-zone tactile play
    /// and cursor-toy catches, backed by rich bilingual (EN/JA) offline fallbacks (6+ varied
    /// lines per zone) whenever LM Studio / local LLM is offline, cooling down, or exceeds 1.8s.
    /// </summary>
    public sealed class TactileReactionService : IDisposable
    {
        public const float MinLlmCooldownSeconds = 4.5f;
        public const int LlmTimeoutMs = 1800;
        public const float StreakWindowSeconds = 10.0f;

        private static readonly (string En, string Ja)[] HeadpatLines =
        {
            ("Hehe, thank you for the gentle headpat. Let's do our best today!", "ふふっ、優しく撫でてくださってありがとうございます。今日も頑張りましょうね。"),
            ("Mmm... that feels very comforting. I'm right here whenever you need me.", "んっ……とても落ち着きますわ。いつでもお側にいますからね。"),
            ("Headpats always lift my spirits. Ready to tackle the next task together?", "撫でていただくと元気が出ますわ。次の作業もご一緒しましょうか？"),
            ("Your hand is so warm... please don't stop just yet.", "手がとても温かいですわ……もう少しだけ、そのままでいてくださいね。"),
            ("Ehehe, you're going to spoil me if you keep patting my head like that!", "えへへ、そんなに撫でてくださったら甘えてしまいますわ。"),
            ("My ahoge practically perked right up! Thank you for the kind encouragement.", "あほ毛までぴょこんと跳ねてしまいそうですわ。優しい励ましをありがとうございます。")
        };

        private static readonly (string En, string Ja)[] CheekPokeLines =
        {
            ("H-hey! Poking my cheek out of nowhere is unfair...!", "も、もう！急にほっぺをつつくなんて反則ですわ……！"),
            ("Mmph... my cheeks are not mochi, you know! ...Well, maybe just a little soft.", "むぅ……私のほっぺはお餅ではありませんわよ？……少しだけ柔らかいかもしれませんけれど。"),
            ("Wah! Don't stare while you poke my cheek, you're making me blush!", "わっ！見つめながらつつかないでください、照れてしまいますわ！"),
            ("Eek—again? You really enjoy teasing me today, don't you?", "ひゃっ、またですか？今日は随分と意地悪なさいますのね。"),
            ("Fufu... alright, one gentle poke is allowed, but only because it's you.", "ふふ……わかりましたわ。あなた様だけ、一回なら許して差し上げます。"),
            ("My face is getting warm... are you trying to distract me from studying?", "顔が熱くなってきましたわ……勉強の邪魔をなさるおつもりですか？")
        };

        private static readonly (string En, string Ja)[] NoseBoopLines =
        {
            ("Eep—?! Boop?! Haha, you caught me completely off guard!", "ひゃっ！？お鼻にちょんって……ふふっ、完全に不意を突かれましたわ！"),
            ("Whoa! A surprise nose boop?! Hehe, that actually tickled a little!", "わっ！いきなりの鼻ちょんですか！？えへへ、少しくすぐったかったですわ！"),
            ("B-boop?! Wait, am I a puppy now? ...Okay, that made me laugh!", "ちょ、ちょんっ！？私、子犬みたいですわね……ふふ、思わず笑ってしまいました。"),
            ("Kyaa—oh! You got my nose right on target! Nice reflexes, haha!", "きゃっ……あら、見事に命中ですね！素晴らしい反射神経ですわ、ふふっ！"),
            ("Hwah?! My nose twitched! You look far too proud of that boop!", "ふぇっ！？お鼻がむずむずしますわ！なんだかとっても嬉しそうですね！"),
            ("Oh my! First a surprise, then a giggle—you really know how to brighten the mood!", "まあ！驚いたと思ったら笑ってしまって……雰囲気を明るくするのがお上手ですわね！")
        };

        private static readonly (string En, string Ja)[] HandHighFiveLines =
        {
            ("High-five! Nice and crisp—we make a wonderful team!", "ハイタッチですわ！いい音……私たち、最高のチームですね！"),
            ("Yay, right here! Holding hands like this feels so reassuring.", "わぁ、こちらですわ！こうして手を重ねると、とても安心しますね。"),
            ("Gotcha! Your hand is nice and steady—let's keep that great momentum!", "キャッチですわ！温かくて頼もしい手ですね、この調子でいきましょう！"),
            ("High-five! Anytime you need a boost of energy, just hold out your hand.", "ハイタッチ！元気が欲しいときは、いつでも手を差し出してくださいね。"),
            ("Fufu, my fingers fit right against yours. Shall we celebrate a small win?", "ふふ、指先がぴったり重なりましたわ。小さな達成をお祝いしましょうか？"),
            ("Tap! That felt like a real cheer between study partners!", "パチン！なんだか本当の相棒同士で励まし合えたみたいですわ！")
        };

        private static readonly (string En, string Ja)[] HairRibbonLines =
        {
            ("Mmm... brushing my hair so gently feels wonderfully relaxing.", "んっ……髪を優しく梳かしていただくと、とっても落ち着きますわ。"),
            ("Careful with the ribbon, please—hehe, actually your touch is super soft!", "リボンを崩さないでくださいね……ふふ、とっても優しい手つきですわ。"),
            ("Ah, that light brush along the side locks feels like a warm breeze.", "あぁ、サイドの髪を撫でられると、そよ風みたいで心地いいですわ。"),
            ("Fufu, are you styling my hair for me? I promise to sit nice and still.", "ふふ、髪を整えてくださるのですか？大人しくしていますわね。"),
            ("Every time you brush near the gold cord, it shimmers! That tickles nicely.", "金の組紐のあたりを触られると揺れてくすぐったいですわ、ふふっ。"),
            ("You have such a gentle touch with my hair... thank you for taking care of me.", "本当に優しく髪を扱ってくださいますのね……大切にしていただき感謝ですわ。")
        };

        private static readonly (string En, string Ja)[] BodyTapLines =
        {
            ("Yes? I'm listening! Let me know if there's anything I can help you with.", "はい、伺っておりますわ。何かお手伝いできることはございますか？"),
            ("Hello there! Everything is running smoothly on your desktop.", "こんにちは。デスクトップはすべて順調に動いておりますわ。"),
            ("Oh! Did you need a quick study break or a reminder?", "あら、少し休憩にされますか？それともリマインダーのご用でしょうか？"),
            ("Right here! Just say the word if you want to chat, focus, or unwind.", "ここにおりますわ！お話でも集中タイムでも、いつでも仰ってくださいね。"),
            ("Tap-tap received! How is your day coming along so far?", "トントン、承りましたわ！今日のご様子はいかがですか？"),
            ("At your service! Would you like some cozy music or a little break?", "いつでもどうぞ！心地よい音楽を流しましょうか、それとも小休止にされますか？")
        };

        private static readonly (string En, string Ja)[] ToyCatchLines =
        {
            ("Aha! Got it! That little sparkle almost slipped past my fingertips!", "あはっ、捕まえましたわ！きらきら逃げていくところをギリギリでした！"),
            ("Yay, caught it cleanly! Move it faster next time—I'm ready!", "やった、綺麗にキャッチですわ！次はもっと速く動かしてみてくださいね！"),
            ("Hehe, gotcha! Chasing that around the desk is surprisingly fun!", "えへへ、捕まえた！机の上で追いかけるの、意外と楽しいですわね！"),
            ("Ooh, right in my palm! Shall we go for another round?", "わぁ、手のひらにぴったり収まりましたわ！もう一勝負いきますか？"),
            ("Look! I caught it! You're making it dart around so playfully!", "見てください、捕まえましたよ！とっても器用に動かされますのね！"),
            ("Mission accomplished! That glowing trail had me completely hooked!", "ミッション完了ですわ！光の軌跡にすっかり夢中になってしまいました！")
        };

        private readonly ILlmProvider _llmProvider;
        private readonly ICompanionStorage _storage;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly Func<DesktopSettingsDto> _desktopSettingsReader;
        private Func<string> _companionStateContextProvider;
        private readonly int _llmTimeoutMs;
        private readonly Dictionary<TouchZoneKind, int> _zoneLineIndices = new Dictionary<TouchZoneKind, int>();
        private readonly object _flightLock = new object();

        private CancellationTokenSource _activeLlmCts;
        private int _requestGeneration;
        private float _lastLlmRequestRealtime = -100f;
        private float _lastInteractionRealtime = -100f;
        private TouchZoneKind _lastStreakZone = TouchZoneKind.None;
        private int _streakCount;
        private int _toyLineIndex;
        private int _propLineIndex;
        private int _roomObjectLineIndex;
        private int _roomAnchorLineIndex;
        private int _llmCallCount;
        private int _cancelledFlightCount;
        private bool _disposed;

        public int LlmCallCount => _llmCallCount;
        public int CancelledFlightCount => _cancelledFlightCount;
        public int CurrentStreakCount => _streakCount;
        public float LastLlmRequestRealtime => _lastLlmRequestRealtime;

        public TactileReactionService(
            ILlmProvider llmProvider,
            ICompanionStorage storage,
            CompanionEventBus eventBus,
            ISystemClock clock = null,
            Func<DesktopSettingsDto> desktopSettingsReader = null,
            int llmTimeoutMs = LlmTimeoutMs,
            Func<string> companionStateContextProvider = null)
        {
            _llmProvider = llmProvider;
            _storage = storage;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _desktopSettingsReader = desktopSettingsReader;
            _companionStateContextProvider = companionStateContextProvider;
            _llmTimeoutMs = Mathf.Clamp(llmTimeoutMs, 25, 10000);
        }

        public void SetCompanionStateContextProvider(Func<string> provider)
        {
            _companionStateContextProvider = provider;
        }

        public static IReadOnlyList<(string En, string Ja)> GetOfflineFallbackPool(TouchZoneKind zone) => zone switch
        {
            TouchZoneKind.Headpat => HeadpatLines,
            TouchZoneKind.CheekLeft or TouchZoneKind.CheekRight => CheekPokeLines,
            TouchZoneKind.NoseBoop => NoseBoopLines,
            TouchZoneKind.HandLeft or TouchZoneKind.HandRight => HandHighFiveLines,
            TouchZoneKind.HairRibbon => HairRibbonLines,
            _ => BodyTapLines
        };

        public static IReadOnlyList<(string En, string Ja)> GetToyCatchFallbackPool() => ToyCatchLines;
        public static IReadOnlyList<(string En, string Ja)> GetPropFallbackPool(InteractivePropKind kind) => RoomAndPropReactionLines.GetPropFallbackPool(kind);
        public static IReadOnlyList<(string En, string Ja)> GetRoomObjectFallbackPool(ClickableRoomObjectKind kind) => RoomAndPropReactionLines.GetRoomObjectFallbackPool(kind);
        public static IReadOnlyList<(string En, string Ja)> GetRoomAnchorFallbackPool(RoomAnchorKind anchor) => RoomAndPropReactionLines.GetRoomAnchorFallbackPool(anchor);

        public static (string En, string Ja) PickFallbackLine(TouchZoneKind zone, ref int rollingIndex)
        {
            IReadOnlyList<(string En, string Ja)> pool = GetOfflineFallbackPool(zone);
            int idx = Math.Abs(rollingIndex) % pool.Count;
            rollingIndex++;
            return pool[idx];
        }

        public static (string Emotion, string Gesture) GetDefaultMoodForZone(TouchZoneKind zone) => zone switch
        {
            TouchZoneKind.Headpat => ("happy", "Headpat_React"),
            TouchZoneKind.CheekLeft or TouchZoneKind.CheekRight => ("relaxed", "Idle"),
            TouchZoneKind.NoseBoop => ("happy", "Idle"),
            TouchZoneKind.HandLeft or TouchZoneKind.HandRight => ("happy", "Idle"),
            TouchZoneKind.HairRibbon => ("relaxed", "Idle"),
            _ => ("happy", "Wave")
        };

        /// <summary>
        /// Triggers a zone reaction; publishes synchronously when offline/debounced so pointer
        /// tests observe instant speech events, or runs a single-flight debounced local LLM call.
        /// </summary>
        public void TriggerZoneReaction(
            TouchZoneKind zone,
            CursorToyKind activeToy = CursorToyKind.None)
        {
            if (_disposed || zone == TouchZoneKind.None) return;

            if (!CanAttemptLiveLlm(out _, out _, out _, out _))
            {
                TactileReactionResult offline = BuildOfflineZoneResult(zone, activeToy, wasDebounced: IsInLlmCooldown());
                PublishSpeechIfAllowed(offline);
                return;
            }

            ReactToTouchZoneAsync(zone, activeToy, publishSpeech: true)
                .SafeFireAndForget("TactileReactionService.TriggerZoneReaction");
        }

        /// <summary>
        /// Triggers a reaction when Miyuki catches an active cursor toy.
        /// </summary>
        public void TriggerToyCatchReaction(CursorToyKind toy, int catchCount)
        {
            if (_disposed || toy == CursorToyKind.None) return;

            if (!CanAttemptLiveLlm(out _, out _, out _, out _))
            {
                TactileReactionResult offline = BuildOfflineToyResult(toy, catchCount, wasDebounced: IsInLlmCooldown());
                PublishSpeechIfAllowed(offline);
                return;
            }

            ReactToToyCatchAsync(toy, catchCount, publishSpeech: true)
                .SafeFireAndForget("TactileReactionService.TriggerToyCatchReaction");
        }

        /// <summary>
        /// Triggers a themed reaction when Miyuki receives one of the 5 handable 3D props.
        /// </summary>
        public void TriggerPropReaction(InteractivePropKind prop)
        {
            if (_disposed || prop == InteractivePropKind.None) return;
            if (!CanAttemptLiveLlm(out _, out _, out _, out _))
            {
                (string en, string ja) = RoomAndPropReactionLines.PickLine(RoomAndPropReactionLines.GetPropFallbackPool(prop), ref _propLineIndex);
                (string emo, string gest) = RoomAndPropReactionLines.GetDefaultMoodForProp(prop);
                PublishSpeechIfAllowed(new TactileReactionResult(TouchZoneKind.None, CursorToyKind.None, en, ja, emo, gest, false, IsInLlmCooldown(), 1));
                return;
            }
            ReactToPropHandOffAsync(prop, publishSpeech: true)
                .SafeFireAndForget("TactileReactionService.TriggerPropReaction");
        }

        /// <summary>
        /// Triggers a themed reaction when the user clicks one of the 5 interactive 3D room objects.
        /// </summary>
        public void TriggerRoomObjectReaction(ClickableRoomObjectKind objKind, string stateDetail = null)
        {
            if (_disposed || objKind == ClickableRoomObjectKind.None) return;
            if (!CanAttemptLiveLlm(out _, out _, out _, out _))
            {
                (string en, string ja) = RoomAndPropReactionLines.PickLine(RoomAndPropReactionLines.GetRoomObjectFallbackPool(objKind), ref _roomObjectLineIndex);
                PublishSpeechIfAllowed(new TactileReactionResult(TouchZoneKind.None, CursorToyKind.None, en, ja, "happy", "Idle", false, IsInLlmCooldown(), 1));
                return;
            }
            ReactToRoomObjectAsync(objKind, stateDetail, publishSpeech: true)
                .SafeFireAndForget("TactileReactionService.TriggerRoomObjectReaction");
        }

        /// <summary>
        /// Triggers a warm comment when Miyuki finishes walking to a room anchor.
        /// </summary>
        public void TriggerRoomAnchorReaction(RoomAnchorKind anchor)
        {
            if (_disposed) return;
            if (!CanAttemptLiveLlm(out _, out _, out _, out _))
            {
                (string en, string ja) = RoomAndPropReactionLines.PickLine(RoomAndPropReactionLines.GetRoomAnchorFallbackPool(anchor), ref _roomAnchorLineIndex);
                PublishSpeechIfAllowed(new TactileReactionResult(TouchZoneKind.None, CursorToyKind.None, en, ja, "relaxed", "Idle", false, IsInLlmCooldown(), 1));
                return;
            }
            ReactToRoomAnchorAsync(anchor, publishSpeech: true)
                .SafeFireAndForget("TactileReactionService.TriggerRoomAnchorReaction");
        }

        public async Task<TactileReactionResult> ReactToPropHandOffAsync(
            InteractivePropKind prop,
            bool publishSpeech = true,
            CancellationToken externalCt = default)
        {
            if (_disposed || prop == InteractivePropKind.None) return default;
            (string en, string ja) = RoomAndPropReactionLines.PickLine(RoomAndPropReactionLines.GetPropFallbackPool(prop), ref _propLineIndex);
            (string emo, string gest) = RoomAndPropReactionLines.GetDefaultMoodForProp(prop);
            if (!CanAttemptLiveLlm(out DesktopSettingsDto desktop, out string activeUrl, out LlmBackendKind backend, out string model))
            {
                var offline = new TactileReactionResult(TouchZoneKind.None, CursorToyKind.None, en, ja, emo, gest, false, IsInLlmCooldown(), 1);
                if (publishSpeech) PublishSpeechIfAllowed(offline);
                return offline;
            }
            string prompt =
                $"[Interactive 3D Prop Context: handedProp={prop}] " +
                "Respond in character as Shiba Miyuki with ONE warm, playful short sentence (under 18 words) reacting to holding this prop.";
            TactileReactionResult final = await ExecuteSingleFlightLlmAsync(prompt, desktop, activeUrl, backend, model, TouchZoneKind.None, CursorToyKind.None, en, ja, emo, gest, 1, externalCt);
            if (publishSpeech && !string.IsNullOrEmpty(final.EnglishText)) PublishSpeechIfAllowed(final);
            return final;
        }

        public async Task<TactileReactionResult> ReactToRoomObjectAsync(
            ClickableRoomObjectKind objKind,
            string stateDetail = null,
            bool publishSpeech = true,
            CancellationToken externalCt = default)
        {
            if (_disposed || objKind == ClickableRoomObjectKind.None) return default;
            (string en, string ja) = RoomAndPropReactionLines.PickLine(RoomAndPropReactionLines.GetRoomObjectFallbackPool(objKind), ref _roomObjectLineIndex);
            if (!CanAttemptLiveLlm(out DesktopSettingsDto desktop, out string activeUrl, out LlmBackendKind backend, out string model))
            {
                var offline = new TactileReactionResult(TouchZoneKind.None, CursorToyKind.None, en, ja, "happy", "Idle", false, IsInLlmCooldown(), 1);
                if (publishSpeech) PublishSpeechIfAllowed(offline);
                return offline;
            }
            string detailPart = !string.IsNullOrWhiteSpace(stateDetail) ? $", state={stateDetail}" : string.Empty;
            string prompt =
                $"[Interactive Room Context: clickedObject={objKind}{detailPart}] " +
                "Respond in character as Shiba Miyuki with ONE cozy, natural short sentence (under 18 words) reacting to this room interaction.";
            TactileReactionResult final = await ExecuteSingleFlightLlmAsync(prompt, desktop, activeUrl, backend, model, TouchZoneKind.None, CursorToyKind.None, en, ja, "happy", "Idle", 1, externalCt);
            if (publishSpeech && !string.IsNullOrEmpty(final.EnglishText)) PublishSpeechIfAllowed(final);
            return final;
        }

        public async Task<TactileReactionResult> ReactToRoomAnchorAsync(
            RoomAnchorKind anchor,
            bool publishSpeech = true,
            CancellationToken externalCt = default)
        {
            if (_disposed) return default;
            (string en, string ja) = RoomAndPropReactionLines.PickLine(RoomAndPropReactionLines.GetRoomAnchorFallbackPool(anchor), ref _roomAnchorLineIndex);
            if (!CanAttemptLiveLlm(out DesktopSettingsDto desktop, out string activeUrl, out LlmBackendKind backend, out string model))
            {
                var offline = new TactileReactionResult(TouchZoneKind.None, CursorToyKind.None, en, ja, "relaxed", "Idle", false, IsInLlmCooldown(), 1);
                if (publishSpeech) PublishSpeechIfAllowed(offline);
                return offline;
            }
            string prompt =
                $"[Interactive Room Walk Context: arrivedAnchor={anchor}] " +
                "Respond in character as Shiba Miyuki with ONE warm, cozy short sentence (under 18 words) after walking to this spot in the room.";
            TactileReactionResult final = await ExecuteSingleFlightLlmAsync(prompt, desktop, activeUrl, backend, model, TouchZoneKind.None, CursorToyKind.None, en, ja, "relaxed", "Idle", 1, externalCt);
            if (publishSpeech && !string.IsNullOrEmpty(final.EnglishText)) PublishSpeechIfAllowed(final);
            return final;
        }

        /// <summary>
        /// Generates a tactile micro-reaction via debounced single-flight local LLM with instant
        /// bilingual offline fallback whenever LM Studio is unavailable, cooling down, or slow (&gt; 1.8s).
        /// </summary>
        public async Task<TactileReactionResult> ReactToTouchZoneAsync(
            TouchZoneKind zone,
            CursorToyKind activeToy = CursorToyKind.None,
            bool publishSpeech = true,
            CancellationToken externalCt = default)
        {
            if (_disposed || zone == TouchZoneKind.None)
            {
                return default;
            }

            int streak = UpdateStreak(zone);
            (string fallbackEn, string fallbackJa) = NextZoneLine(zone);
            (string defEmotion, string defGesture) = GetDefaultMoodForZone(zone);

            if (!CanAttemptLiveLlm(out DesktopSettingsDto desktop, out string activeUrl, out LlmBackendKind backend, out string model))
            {
                var res = new TactileReactionResult(
                    zone, activeToy, fallbackEn, fallbackJa, defEmotion, defGesture,
                    usedLiveLlm: false, wasDebounced: IsInLlmCooldown(), streakCount: streak);
                if (publishSpeech) PublishSpeechIfAllowed(res);
                return res;
            }

            string zoneLabel = zone.ToString();
            string toyContext = activeToy != CursorToyKind.None ? $", activeToy={activeToy}" : string.Empty;
            string prompt =
                $"[Tactile Play Context: zone={zoneLabel}{toyContext}, streak={streak}] " +
                "Respond in character as Shiba Miyuki with ONE short, warm, playful sentence (under 18 words).";

            TactileReactionResult final = await ExecuteSingleFlightLlmAsync(
                prompt,
                desktop,
                activeUrl,
                backend,
                model,
                zone,
                activeToy,
                fallbackEn,
                fallbackJa,
                defEmotion,
                defGesture,
                streak,
                externalCt);

            if (publishSpeech && !string.IsNullOrEmpty(final.EnglishText))
            {
                PublishSpeechIfAllowed(final);
            }
            return final;
        }

        /// <summary>
        /// Generates a micro-reaction for catching one of the 3 interactive cursor toys.
        /// </summary>
        public async Task<TactileReactionResult> ReactToToyCatchAsync(
            CursorToyKind toy,
            int catchCount,
            bool publishSpeech = true,
            CancellationToken externalCt = default)
        {
            if (_disposed || toy == CursorToyKind.None)
            {
                return default;
            }

            int streak = Math.Max(1, catchCount);
            (string fallbackEn, string fallbackJa) = NextToyCatchLine(toy);

            if (!CanAttemptLiveLlm(out DesktopSettingsDto desktop, out string activeUrl, out LlmBackendKind backend, out string model))
            {
                var res = new TactileReactionResult(
                    TouchZoneKind.None, toy, fallbackEn, fallbackJa, "happy", "Idle",
                    usedLiveLlm: false, wasDebounced: IsInLlmCooldown(), streakCount: streak);
                if (publishSpeech) PublishSpeechIfAllowed(res);
                return res;
            }

            string prompt =
                $"[Cursor Toy Play Context: caught={toy}, catchCount={streak}] " +
                "Respond in character as Shiba Miyuki with ONE playful, delighted short sentence (under 18 words).";

            TactileReactionResult final = await ExecuteSingleFlightLlmAsync(
                prompt,
                desktop,
                activeUrl,
                backend,
                model,
                TouchZoneKind.None,
                toy,
                fallbackEn,
                fallbackJa,
                "happy",
                "Idle",
                streak,
                externalCt);

            if (publishSpeech && !string.IsNullOrEmpty(final.EnglishText))
            {
                PublishSpeechIfAllowed(final);
            }
            return final;
        }

        /// <summary>
        /// Cancels any currently in-flight local LLM micro-reaction request without throwing.
        /// </summary>
        public void CancelInFlight()
        {
            CancellationTokenSource toCancel = null;
            lock (_flightLock)
            {
                if (_activeLlmCts != null)
                {
                    toCancel = _activeLlmCts;
                    _activeLlmCts = null;
                    _requestGeneration++;
                }
            }

            if (toCancel != null)
            {
                try
                {
                    if (!toCancel.IsCancellationRequested)
                    {
                        toCancel.Cancel();
                        Interlocked.Increment(ref _cancelledFlightCount);
                    }
                }
                catch (ObjectDisposedException)
                {
                    // Owner flight already completed and disposed CTS
                }
            }
        }

        private async Task<TactileReactionResult> ExecuteSingleFlightLlmAsync(
            string prompt,
            DesktopSettingsDto desktop,
            string activeUrl,
            LlmBackendKind backend,
            string model,
            TouchZoneKind zone,
            CursorToyKind toy,
            string fallbackEn,
            string fallbackJa,
            string defEmotion,
            string defGesture,
            int streak,
            CancellationToken externalCt)
        {
            int myGen;
            CancellationTokenSource flightCts;
            CancellationTokenSource prevCts = null;
            lock (_flightLock)
            {
                if (_disposed)
                {
                    return new TactileReactionResult(zone, toy, fallbackEn, fallbackJa, defEmotion, defGesture, false, false, streak);
                }

                prevCts = _activeLlmCts;
                myGen = ++_requestGeneration;
                flightCts = externalCt.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(externalCt)
                    : new CancellationTokenSource();
                flightCts.CancelAfter(_llmTimeoutMs);
                _activeLlmCts = flightCts;
                _lastLlmRequestRealtime = _clock.RealtimeSinceStartup;
            }

            if (prevCts != null)
            {
                try
                {
                    if (!prevCts.IsCancellationRequested)
                    {
                        prevCts.Cancel();
                        Interlocked.Increment(ref _cancelledFlightCount);
                    }
                }
                catch (ObjectDisposedException)
                {
                    // Previous owner already disposed CTS
                }
            }

            Interlocked.Increment(ref _llmCallCount);

            bool preferJa = desktop != null &&
                            VoiceProsodyMapper.ParseLanguage(desktop.voiceLanguage) == VoiceLanguage.Japanese;

            var request = new LlmChatRequest
            {
                BaseUrl = activeUrl,
                BackendKind = backend,
                Model = model,
                UserMessage = prompt,
                CompanionStateContextLine = _companionStateContextProvider?.Invoke(),
                Temperature = 0.72f,
                MaxTokens = 64,
                MaxHistoryTurns = 0,
                LlmEnabled = true,
                PreferBilingualJapanese = preferJa,
                TimeoutSeconds = 2,
                PersonaCacheSlotId = "tactile",
                RequestPriority = VramLeasePriority.Normal,
                LeaseOwnerTag = "TactileReaction"
            };

            Task<LlmChatResponse> llmTask = null;
            try
            {
                llmTask = _llmProvider.StreamChatAsync(request, null, flightCts.Token);
                Task timeoutTask = Task.Delay(_llmTimeoutMs, flightCts.Token);
                Task completed = await Task.WhenAny(llmTask, timeoutTask);

                if (_disposed || myGen != _requestGeneration || externalCt.IsCancellationRequested)
                {
                    ObserveAbandonedFault(llmTask);
                    return default;
                }

                if (completed == llmTask && llmTask.Status == TaskStatus.RanToCompletion)
                {
                    LlmChatResponse resp = llmTask.Result;
                    if (resp != null && !resp.UsedFallback && !string.IsNullOrWhiteSpace(resp.CleanText))
                    {
                        string en = resp.CleanText.Trim();
                        string ja = !string.IsNullOrWhiteSpace(resp.SpokenJapaneseText)
                            ? resp.SpokenJapaneseText.Trim()
                            : (preferJa ? fallbackJa : string.Empty);
                        string emotion = !string.IsNullOrWhiteSpace(resp.Emotion) ? resp.Emotion : defEmotion;
                        string gesture = zone == TouchZoneKind.Headpat ? "Headpat_React" : defGesture;
                        return new TactileReactionResult(zone, toy, en, ja, emotion, gesture, usedLiveLlm: true, wasDebounced: false, streakCount: streak);
                    }
                }
                else
                {
                    ObserveAbandonedFault(llmTask);
                    try { flightCts.Cancel(); }
                    catch (ObjectDisposedException) { }
                }
            }
            catch (OperationCanceledException)
            {
                ObserveAbandonedFault(llmTask);
                if (_disposed || myGen != _requestGeneration || externalCt.IsCancellationRequested)
                {
                    return default;
                }
                // Timeout -> fall through to instant bilingual offline fallback
            }
            catch (Exception ex)
            {
                ObserveAbandonedFault(llmTask);
                if (!_disposed)
                {
                    Debug.LogWarning($"[TactileReactionService] Local LLM micro-reaction fallback: {ex.Message}");
                }
            }
            finally
            {
                lock (_flightLock)
                {
                    if (ReferenceEquals(_activeLlmCts, flightCts))
                    {
                        _activeLlmCts = null;
                    }
                }
                flightCts.Dispose();
            }

            if (_disposed || myGen != _requestGeneration || externalCt.IsCancellationRequested)
            {
                return default;
            }

            return new TactileReactionResult(zone, toy, fallbackEn, fallbackJa, defEmotion, defGesture, usedLiveLlm: false, wasDebounced: false, streakCount: streak);
        }

        private static void ObserveAbandonedFault(Task task)
        {
            if (task == null) return;
            if (task.IsFaulted)
            {
                _ = task.Exception;
                return;
            }
            if (!task.IsCompleted)
            {
                _ = task.ContinueWith(
                    static t => { _ = t.Exception; },
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        private bool IsInLlmCooldown()
        {
            return (_clock.RealtimeSinceStartup - _lastLlmRequestRealtime) < MinLlmCooldownSeconds;
        }

        private bool CanAttemptLiveLlm(
            out DesktopSettingsDto desktop,
            out string activeUrl,
            out LlmBackendKind backend,
            out string model)
        {
            desktop = _desktopSettingsReader != null ? _desktopSettingsReader() : _storage?.LoadDesktopSettings();
            activeUrl = desktop != null ? desktop.ResolveActiveLlmUrl() : "http://127.0.0.1:1234";
            backend = desktop != null ? desktop.ResolveLlmBackendKind() : LlmBackendKind.LmStudio;
            model = desktop != null ? desktop.ResolveActiveChatModel() : string.Empty;

            if (_disposed || _llmProvider == null) return false;
            // Require confirmed Connected state (matching GroupChatDirectorService) so Unknown/Offline
            // startup pokes serve instant 0ms bilingual fallbacks instead of stalling on a dead port.
            if (_llmProvider.LastConnectionState != LlmConnectionState.Connected)
            {
                return false;
            }
            if (!LoopbackUrlValidator.IsValidLoopbackUrl(activeUrl)) return false;
            if (IsInLlmCooldown()) return false;
            return true;
        }

        private TactileReactionResult BuildOfflineZoneResult(TouchZoneKind zone, CursorToyKind activeToy, bool wasDebounced)
        {
            int streak = UpdateStreak(zone);
            (string en, string ja) = NextZoneLine(zone);
            (string emotion, string gesture) = GetDefaultMoodForZone(zone);
            return new TactileReactionResult(zone, activeToy, en, ja, emotion, gesture, usedLiveLlm: false, wasDebounced: wasDebounced, streakCount: streak);
        }

        private TactileReactionResult BuildOfflineToyResult(CursorToyKind toy, int catchCount, bool wasDebounced)
        {
            (string en, string ja) = NextToyCatchLine(toy);
            return new TactileReactionResult(TouchZoneKind.None, toy, en, ja, "happy", "Idle", usedLiveLlm: false, wasDebounced: wasDebounced, streakCount: Math.Max(1, catchCount));
        }

        private int UpdateStreak(TouchZoneKind zone)
        {
            float now = _clock.RealtimeSinceStartup;
            if (zone == _lastStreakZone && (now - _lastInteractionRealtime) <= StreakWindowSeconds)
            {
                _streakCount++;
            }
            else
            {
                _streakCount = 1;
                _lastStreakZone = zone;
            }
            _lastInteractionRealtime = now;
            return _streakCount;
        }

        private (string En, string Ja) NextZoneLine(TouchZoneKind zone)
        {
            TouchZoneKind bucket = zone == TouchZoneKind.CheekRight ? TouchZoneKind.CheekLeft
                : (zone == TouchZoneKind.HandRight ? TouchZoneKind.HandLeft : zone);
            _zoneLineIndices.TryGetValue(bucket, out int idx);
            (string en, string ja) = PickFallbackLine(zone, ref idx);
            _zoneLineIndices[bucket] = idx;
            return (en, ja);
        }

        private (string En, string Ja) NextToyCatchLine(CursorToyKind toy)
        {
            int idx = Math.Abs(_toyLineIndex) % ToyCatchLines.Length;
            _toyLineIndex++;
            return ToyCatchLines[idx];
        }

        private void PublishSpeechIfAllowed(in TactileReactionResult result)
        {
            if (_eventBus == null || string.IsNullOrWhiteSpace(result.EnglishText)) return;
            _eventBus.Publish(new CompanionSpeechRequestedEvent(
                result.EnglishText,
                emotion: result.Emotion,
                gesture: result.Gesture,
                speakVoice: true,
                isAmbient: false,
                spokenJapaneseText: result.JapaneseText));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CancelInFlight();
        }
    }
}

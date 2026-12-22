using System;
using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Rich bilingual (English + Japanese) offline fallback lines for Phase 1B handable 3D props,
    /// clickable room objects, and room anchor visits whenever LM Studio is unavailable or debounced.
    /// </summary>
    internal static class RoomAndPropReactionLines
    {
        private static readonly (string En, string Ja)[] TeaCupLines =
        {
            ("Mm, warm tea! The aroma feels so soothing—thank you!", "んっ、温かいお茶ですね！香りがとても落ち着きますわ、ありがとうございます！"),
            ("A fresh cup just for me? Let's take a cozy sip together.", "淹れたてのお茶ですか？少しだけほっと一息つきましょうね。"),
            ("Ah... the warmth goes straight to my fingertips. Delicious!", "あぁ……指先まで温まりますわ。とっても美味しいです！"),
            ("Fufu, you remembered my favorite tea break timing!", "ふふ、ちょうどお茶にしたかったタイミングを覚えていてくださったのですね！"),
            ("Nothing beats a quiet sip while we study side by side.", "並んで作業しながらいただくお茶は格別ですわね。"),
            ("Careful, it's gently steaming—mmm, perfectly steeped!", "ふーっ……ちょうど良い湯加減で完璧な淹れ方ですわ！")
        };

        private static readonly (string En, string Ja)[] SnackLines =
        {
            ("Ooh, a matcha biscuit?! Mmm—crunchy and sweet, thank you!", "わぁ、抹茶ビスケットですか！？んっ……サクサクで甘くて美味しいですわ！"),
            ("Nom-nom... sharing snacks with you makes study breaks the best!", "もぐもぐ……一緒におやつをいただく時間って最高ですわね！"),
            ("Hehe, you brought me a treat! Just one little nibble... okay, maybe two!", "えへへ、差し入れありがとうございます！一口だけ……いえ、二口いただいても？"),
            ("Delicious! Sweet treats really recharge my focus right away.", "美味しいですわ！甘いものをいただくと、すぐに集中力が戻ってきますね。"),
            ("Look how neatly wrapped this pastry is—thank you for thinking of me!", "綺麗に包まれたお菓子ですね……お気遣いありがとうございます！"),
            ("Mmm! That subtle matcha glaze is heavenly. Want a bite too?", "んっ！ほのかな抹茶の香りがたまりませんわ。ひと口いかがですか？")
        };

        private static readonly (string En, string Ja)[] PlushieLines =
        {
            ("Aww, the Shiba plushie! It's so soft and huggable—hehe!", "わぁ、柴犬のぬいぐるみ！ふわふわで抱き心地が最高ですわ、ふふっ！"),
            ("Squish! Holding this cozy little buddy makes me feel right at home.", "ぎゅっ！この子を抱きしめていると、とっても安心しますわね。"),
            ("Look at its cute ribbon! Can I hug it for just a little longer?", "お揃いのリボンが可愛いですわね！もう少しだけ抱っこしていてもいいですか？"),
            ("Mmm... warm and fluffy! Whenever you're tired, this plushie is pure magic.", "んっ……もふもふですわ！疲れたときの癒やし効果は抜群ですね。"),
            ("Ehehe, it matches our cozy study room perfectly. Squeeze!", "えへへ、このお部屋にぴったりですね。ぎゅーっ！"),
            ("Thank you for handing me my little Shiba friend! So comforting.", "可愛い相棒を渡してくださってありがとうございます！とても和みますわ。")
        };

        private static readonly (string En, string Ja)[] NotebookLines =
        {
            ("Let's see... oh, these study notes are organized so neatly!", "えーっと……まぁ、とても綺麗にまとまったノートですわね！"),
            ("Flipping through our notebook together—shall we review the next page?", "一緒にノートを開いて……次のページも復習しましょうか？"),
            ("Hmm, interesting! I love jotting down small discoveries here.", "ふむふむ、興味深いですわ！小さな発見を書き留めるのって素敵ですね。"),
            ("Holding the notebook open like this puts me right into study mode!", "こうしてノートを開くと、自然と勉強モードに入れますわ！"),
            ("Oh, look at the gold bookmark! Right where we left off.", "あ、金のしおりが挟んでありますね！前回の続きから始めましょう。"),
            ("Every page holds our progress together. Let's keep going!", "どのページにも私たちの歩みが詰まっていますわ。頑張りましょうね！")
        };

        private static readonly (string En, string Ja)[] UmbrellaLines =
        {
            ("Pop! Look how graceful this umbrella opens—ready for any shower!", "ぱっ！綺麗に開きましたわね！これで急な雨でも安心ですわ！"),
            ("Holding an umbrella indoors is a little playful, isn't it? Fufu!", "お部屋の中で傘をさすのも、なんだかちょっと楽しいですわね、ふふっ！"),
            ("Such a lovely pastel canopy! It feels like a quiet rainy stroll.", "素敵な水色の傘ですね！雨の日のお散歩気分になれますわ。"),
            ("Here, step closer under the umbrella—plenty of room for both of us!", "ほら、もっと近づいてくださいな。二人でも十分入れますわよ！"),
            ("The light looks dreamy through this canopy. Thank you for lending it!", "傘越しに見る光も幻想的ですね。貸してくださってありがとうございます！"),
            ("Spinning the umbrella handle gently... rainy days feel cozy too!", "柄をくるっと回して……雨の日も悪くないと思えてきますわね！")
        };

        private static readonly (string En, string Ja)[] DeskLampLines =
        {
            ("Click! Adjusting the desk lamp changes the whole mood of the room.", "カチッ！デスクランプを切り替えると、お部屋の雰囲気ががらりと変わりますわね。"),
            ("Ooh, soft warm lighting—much gentler on the eyes!", "わぁ、優しい灯りですね……目にも優しくて落ち着きますわ！"),
            ("Lamp toggled! Let me know whichever brightness feels comfiest for you.", "ランプを切り替えましたよ！一番落ち着く明るさにしてくださいね。"),
            ("That cozy amber glow on the desk always helps me unwind.", "机の上を照らす温かい光を見ると、ほっとしますわね。"),
            ("Nice click! Turning the lamp down makes the city lights pop outside.", "いい音ですね！灯りを落とすと、外の夜景がより綺麗に映えますわ。"),
            ("Just the right lighting for our study session!", "私たちの作業にぴったりの明かりですわね！")
        };

        private static readonly (string En, string Ja)[] CurtainLines =
        {
            ("Swish! Adjusting the curtains makes the window view feel brand new.", "しゃっ！カーテンを動かすと、窓辺の景色がまた違って見えますわね。"),
            ("Sheer light filtering through the curtains looks so dreamy.", "レース越しに差し込む光が、とても幻想的ですわ。"),
            ("Drawing the curtains makes the study room feel extra private and cozy!", "カーテンを閉めると、お部屋がより落ち着く隠れ家みたいになりますわね！"),
            ("Letting the skyline shine right in—what a lovely view!", "外の景色をたっぷり取り込んで……本当に素敵な眺めですわ！"),
            ("Soft cloth rustle... shall we enjoy the view or keep it snug?", "カーテンの柔らかな音……景色を楽しみましょうか、それとも落ち着く雰囲気に？"),
            ("Perfect curtain adjustment! The room ambience feels just right.", "ちょうど良いカーテン具合ですね！お部屋の空気がぴったり整いましたわ。")
        };

        private static readonly (string En, string Ja)[] RadioLines =
        {
            ("Click! Tuning the cozy desk radio—ooh, what a lovely melody!", "カチッ！ラジオのチューニングを合わせて……わぁ、素敵なメロディですわ！"),
            ("Skipping to a fresh lo-fi track! Let's enjoy the rhythm together.", "次の曲へスキップですね！心地よいリズムを楽しみましょう。"),
            ("Nothing brings a room alive like gentle music from our little radio.", "小さなラジオから流れる優しい音楽があると、お部屋が華やぎますわね。"),
            ("Ooh, I love this station! Great pick on the radio dial.", "あっ、このチャンネル大好きですわ！ナイス選曲ですね。"),
            ("That warm speaker glow matches our desk vibe so well!", "スピーカーの淡い光が、机の雰囲気にぴったり合っていますわね！"),
            ("Music on! Feel free to tap the radio anytime you want a new track.", "音楽スタートですわ！曲を変えたいときはいつでもラジオをタップしてくださいね。")
        };

        private static readonly (string En, string Ja)[] ChairLines =
        {
            ("Heading right back to my cozy desk chair! Ready to focus with you.", "机の椅子に戻りますわね！また一緒に集中しましょう。"),
            ("Back at the desk! Everything feels right in place here.", "デスクに戻ってきましたわ！やっぱりここが一番落ち着きますね。"),
            ("Settling into the chair—what shall we work on next?", "椅子に腰かけて……次はどの作業を進めましょうか？"),
            ("Fufu, calling me back to the desk? I'm right on my way!", "ふふ、机にお呼びですか？今すぐ戻りますわね！"),
            ("Desk seat claimed! Let me know if you want tea or a study sprint.", "定位置に着席完了ですわ！お茶でも作業でもいつでもどうぞ。"),
            ("Coming right back to my favorite spot behind the desk!", "お気に入りのデスク席へ戻りますわ！")
        };

        private static readonly (string En, string Ja)[] BalconyLines =
        {
            ("Let's stroll over to the view and catch a breath of fresh air!", "景色の見えるところまで歩いて、少し深呼吸しましょうか！"),
            ("The vista out here is gorgeous... thank you for taking a break with me.", "ここからの眺めは本当に綺麗ですわ……一緒に息抜きできて嬉しいです。"),
            ("Stepping over to gaze out at the lights—so peaceful!", "外の明かりを眺めに来ましたわ……とても穏やかな時間ですね。"),
            ("Walking over to the vista! A quick stretch by the view feels wonderful.", "窓辺の景色を見に行きますわね！少し歩いて気分転換しましょう。"),
            ("Look how calm the skyline is from right here.", "ここから見る街並みは本当に静かで美しいですわね。"),
            ("Fufu, standing by the vista together makes evening breaks feel magical.", "ふふ、こうして一緒に景色を眺めると、休憩時間が特別に感じますわ。")
        };

        private static readonly (string En, string Ja)[] AnchorSofaLines =
        {
            ("Stepping over to the lounge corner for a gentle breather!", "ラウンジコーナーで少しゆったり息抜きしましょうか！"),
            ("So cozy over here! Let's relax for a moment before our next task.", "こちら、とっても落ち着きますわ！次の予定の前に少しだけ休みましょうね。"),
            ("Lounging right here—tell me how your day has been going!", "こちらでのんびりしながら……今日のお話を聞かせてくださいね！"),
            ("A quick change of scenery in the room always refreshes my mind.", "お部屋の中で少し場所を変えるだけで、気分がすっきりしますわね。"),
            ("Fufu, this lounge spot has the coziest angle in the whole room.", "ふふ、このスペースはお部屋の中でも一番居心地が良い角度ですわ。"),
            ("Ready to chat and unwind right here whenever you'd like!", "いつでもおしゃべりしてくつろげる準備万端ですわよ！")
        };

        private static readonly (string En, string Ja)[] AnchorCloseUpLines =
        {
            ("Hehe, stepping right up closer! Can you see me clearly?", "えへへ、すぐ近くまで来ましたわ！よく見えますか？"),
            ("Up close and smiling! Did you want to chat face-to-face?", "こんなに近くで……面と向かってお話しましょうか？"),
            ("Right here in front of you! Tell me anything on your mind.", "すぐ目の前にいますわよ！何でも気軽に話してくださいね。"),
            ("Fufu, close-up portrait mode! I hope my ribbon looks neat.", "ふふ、クローズアップですね！リボン、曲がっていませんか？"),
            ("Stepped right over so we can talk comfortably up close.", "近くでお話できるように歩いてきましたわ。"),
            ("Hello from up close! Let's make today a wonderful one.", "すぐ近くからこんにちは！今日も素敵な一日にしましょうね。")
        };

        public static IReadOnlyList<(string En, string Ja)> GetPropFallbackPool(InteractivePropKind kind) => kind switch
        {
            InteractivePropKind.TeaCup => TeaCupLines,
            InteractivePropKind.Snack => SnackLines,
            InteractivePropKind.Plushie => PlushieLines,
            InteractivePropKind.Notebook => NotebookLines,
            InteractivePropKind.Umbrella => UmbrellaLines,
            _ => TeaCupLines
        };

        public static IReadOnlyList<(string En, string Ja)> GetRoomObjectFallbackPool(ClickableRoomObjectKind kind) => kind switch
        {
            ClickableRoomObjectKind.DeskLamp => DeskLampLines,
            ClickableRoomObjectKind.WindowCurtains => CurtainLines,
            ClickableRoomObjectKind.Radio => RadioLines,
            ClickableRoomObjectKind.Chair => ChairLines,
            ClickableRoomObjectKind.BalconyRail => BalconyLines,
            _ => DeskLampLines
        };

        public static IReadOnlyList<(string En, string Ja)> GetRoomAnchorFallbackPool(RoomAnchorKind anchor) => anchor switch
        {
            RoomAnchorKind.Desk => ChairLines,
            RoomAnchorKind.Sofa => AnchorSofaLines,
            RoomAnchorKind.Window => BalconyLines,
            RoomAnchorKind.Balcony => BalconyLines,
            RoomAnchorKind.CloseUp => AnchorCloseUpLines,
            _ => ChairLines
        };

        public static (string Emotion, string Gesture) GetDefaultMoodForProp(InteractivePropKind kind) => kind switch
        {
            InteractivePropKind.TeaCup => ("relaxed", "Idle"),
            InteractivePropKind.Snack => ("happy", "Idle"),
            InteractivePropKind.Plushie => ("happy", "Idle"),
            InteractivePropKind.Notebook => ("relaxed", "Idle"),
            InteractivePropKind.Umbrella => ("happy", "Idle"),
            _ => ("happy", "Idle")
        };

        public static (string En, string Ja) PickLine(IReadOnlyList<(string En, string Ja)> pool, ref int index)
        {
            if (pool == null || pool.Count == 0) return ("Hehe!", "ふふっ！");
            int i = Math.Abs(index) % pool.Count;
            index++;
            return pool[i];
        }
    }
}

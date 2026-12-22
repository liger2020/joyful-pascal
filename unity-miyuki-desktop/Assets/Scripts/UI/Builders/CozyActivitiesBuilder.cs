using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Pointer relay attached to the in-memory 320x240 Doodle sketch RawImage to map mouse drags
    /// directly into normalized [0..1] canvas coordinates without any Win32 P/Invoke.
    /// </summary>
    public sealed class DoodleCanvasPointerRelay : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        public RectTransform TargetRect;
        public Action<Vector2> OnStrokeBegin;
        public Action<Vector2> OnStrokeDrag;
        public Action OnStrokeEnd;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left) return;
            if (TryGetNormalized(eventData, out Vector2 norm))
            {
                OnStrokeBegin?.Invoke(norm);
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left) return;
            if (TryGetNormalized(eventData, out Vector2 norm))
            {
                OnStrokeDrag?.Invoke(norm);
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData != null && eventData.button != PointerEventData.InputButton.Left) return;
            OnStrokeEnd?.Invoke();
        }

        private bool TryGetNormalized(PointerEventData eventData, out Vector2 norm)
        {
            norm = Vector2.zero;
            RectTransform rt = TargetRect != null ? TargetRect : (transform as RectTransform);
            if (rt == null || eventData == null) return false;
            Camera evCam = eventData.pressEventCamera != null ? eventData.pressEventCamera : eventData.enterEventCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, eventData.position, evCam, out Vector2 local))
            {
                return false;
            }
            Rect rect = rt.rect;
            if (rect.width <= 1e-3f || rect.height <= 1e-3f) return false;
            norm = new Vector2(
                Mathf.Clamp01((local.x - rect.xMin) / rect.width),
                Mathf.Clamp01((local.y - rect.yMin) / rect.height));
            return true;
        }
    }

    public sealed class CozyActivitiesView
    {
        // Top-left Studio "Play" Pill (x=356 in Companion, x=18 in Creative — zero overlap)
        public GameObject PlayPillRoot;
        public RectTransform PlayPillRect;
        public CanvasGroup PlayPillGroup;
        public Button PlayPillButton;
        public TextMeshProUGUI PlayPillLabel;

        // Right-side Cozy Play-Together Drawer (x=[858..1262], y=[140..604], clear of Clock & PropBar)
        public GameObject DrawerRoot;
        public RectTransform DrawerRect;
        public CanvasGroup DrawerGroup;
        public TextMeshProUGUI DrawerTimerText;
        public Button DrawerCloseButton;

        // 4 Activity Tabs
        public Button TabRhythmButton;
        public Image TabRhythmBg;
        public Button TabRpsButton;
        public Image TabRpsBg;
        public Button TabDoodleButton;
        public Image TabDoodleBg;
        public Button TabTriviaButton;
        public Image TabTriviaBg;

        public GameObject TabRhythmBody;
        public GameObject TabRpsBody;
        public GameObject TabDoodleBody;
        public GameObject TabTriviaBody;

        // Tab 0: Rhythm Cheer Launcher
        public Button RhythmDur30Button;
        public Button RhythmDur60Button;
        public Button RhythmDur90Button;
        public Button RhythmLaunchButton;
        public TextMeshProUGUI RhythmLaunchLabel;
        public TextMeshProUGUI RhythmSummaryText;

        // Tab 1: Rock-Paper-Scissors
        public TextMeshProUGUI RpsScoreText;
        public TextMeshProUGUI RpsRoundTimerText;
        public TextMeshProUGUI RpsMoveBadgeText;
        public TextMeshProUGUI RpsStatusText;
        public TextMeshProUGUI RpsJpReactionText;
        public Button RpsRockButton;
        public Button RpsPaperButton;
        public Button RpsScissorsButton;
        public Button RpsNewMatchButton;
        public TextMeshProUGUI RpsBondXpText;

        // Tab 2: In-Memory Doodle Guess (320x240)
        public TextMeshProUGUI DoodlePromptText;
        public TextMeshProUGUI DoodleModeBadgeText;
        public RawImage DoodleCanvasImage;
        public RectTransform DoodleCanvasRect;
        public DoodleCanvasPointerRelay DoodlePointerRelay;
        public readonly List<Button> DoodleColorButtons = new List<Button>(5);
        public readonly List<Image> DoodleColorRings = new List<Image>(5);
        public Button DoodleBrushSizeButton;
        public TextMeshProUGUI DoodleBrushSizeLabel;
        public Button DoodleUndoButton;
        public Button DoodleClearButton;
        public Button DoodleGuessNowButton;
        public Button DoodleGotItButton;
        public Button DoodleNextPromptButton;
        public TextMeshProUGUI DoodleGuessText;

        // Tab 3: RAG Study Trivia Blitz
        public TextMeshProUGUI TriviaProgressText;
        public TextMeshProUGUI TriviaSourceBadgeText;
        public TextMeshProUGUI TriviaQuestionText;
        public readonly List<Button> TriviaChoiceButtons = new List<Button>(4);
        public readonly List<TextMeshProUGUI> TriviaChoiceLabels = new List<TextMeshProUGUI>(4);
        public TextMeshProUGUI TriviaFeedbackText;
        public Button TriviaStartButton;
        public TextMeshProUGUI TriviaStartLabel;
        public TextMeshProUGUI TriviaBondXpText;

        // Bottom-Center Live Rhythm Cheer Concert HUD (above StudioDanceMiniBar, y=[122..192])
        public GameObject RhythmHudRoot;
        public RectTransform RhythmHudRect;
        public CanvasGroup RhythmHudGroup;
        public TextMeshProUGUI RhythmHudBpmText;
        public TextMeshProUGUI RhythmHudJudgmentText;
        public TextMeshProUGUI RhythmHudComboText;
        public TextMeshProUGUI RhythmHudStatsText;
        public RectTransform RhythmBeatTrackRect;
        public Image RhythmHitZoneGlow;
        public readonly List<RectTransform> RhythmBeatPips = new List<RectTransform>(6);
        public readonly List<Image> RhythmBeatPipImages = new List<Image>(6);
        public Button RhythmCheerTapButton;
        public Button RhythmStopButton;
    }

    /// <summary>
    /// Procedurally constructs the Phase 2B Cozy Play-Together Studio UI:
    /// top-left "Play" toggle pill, right-side 4-activity frosted drawer (Rhythm Cheer, RPS,
    /// in-memory 320x240 Doodle Guess canvas, RAG Study Trivia Blitz), and bottom-center
    /// Rhythm Cheer beat-bar overlay. Strictly free of Win32 P/Invoke.
    /// </summary>
    internal static class CozyActivitiesBuilder
    {
        public static readonly Color32[] DoodlePaletteColors =
        {
            new Color32(34, 48, 84, 255),   // Ink Navy
            new Color32(236, 92, 152, 255), // Idol Rose
            new Color32(40, 178, 240, 255), // Holo Cyan
            new Color32(240, 174, 44, 255), // Sun Gold
            new Color32(46, 186, 134, 255)  // Matcha Emerald
        };

        internal static void Build(RectTransform contentRoot, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (contentRoot == null || theme == null || view == null) return;
            var cv = new CozyActivitiesView();

            BuildPlayPill(contentRoot, theme, view, cv);
            BuildDrawer(contentRoot, theme, view, cv);
            BuildRhythmCheerHud(contentRoot, theme, view, cv);

            cv.PlayPillRoot.SetActive(false);
            cv.DrawerRoot.SetActive(false);
            cv.RhythmHudRoot.SetActive(false);
            view.CozyActivitiesView = cv;
        }

        private static void BuildPlayPill(RectTransform contentRoot, DesktopUiThemeResources theme, DesktopUiView view, CozyActivitiesView cv)
        {
            Transform pillParent = view.StudioTopLeftQuickPillsRect != null ? (Transform)view.StudioTopLeftQuickPillsRect : contentRoot;
            Image pill = DesktopUiTheme.CreateFrostedPanel(
                "StudioCozyPlayPill",
                pillParent,
                theme,
                new Color(0.08f, 0.16f, 0.24f, 0.80f),
                DesktopUiTheme.AccentEmerald,
                cornerRadius: 15f,
                blurRadius: 4f,
                raycastTarget: true,
                blockAvatarDrag: false);

            RectTransform rt = pill.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(356f, 0f);
            rt.sizeDelta = new Vector2(86f, 30f);

            cv.PlayPillGroup = pill.GetComponent<CanvasGroup>() ?? pill.gameObject.AddComponent<CanvasGroup>();
            var btn = pill.gameObject.AddComponent<Button>();
            btn.targetGraphic = pill;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };

            cv.PlayPillLabel = DesktopUiTheme.CreateText(
                "PlayPillLabel",
                rt,
                theme,
                "Play",
                10.5f,
                DesktopUiTheme.AccentEmerald,
                TextAlignmentOptions.Center,
                FontStyles.Bold);
            DesktopUiTheme.StretchFill(cv.PlayPillLabel.rectTransform, 6f, 2f);
            DesktopUiTheme.AttachTooltip(btn, "Quick Play-Together Cozy Activities (Rhythm, RPS, Doodle, Trivia)", view);

            cv.PlayPillRoot = pill.gameObject;
            cv.PlayPillRect = rt;
            cv.PlayPillButton = btn;
        }

        private static void BuildDrawer(RectTransform contentRoot, DesktopUiThemeResources theme, DesktopUiView view, CozyActivitiesView cv)
        {
            Image panel = DesktopUiTheme.CreateFrostedPanel(
                "CozyActivitiesDrawer",
                contentRoot,
                theme,
                DesktopUiTheme.FrostedGlassBg,
                DesktopUiTheme.BorderCyan,
                cornerRadius: 20f,
                blurRadius: 8f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = panel.rectTransform;
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-18f, 12f);
            rt.sizeDelta = new Vector2(404f, 464f);
            DesktopUiTheme.AttachSpringPanel(panel.gameObject);

            cv.DrawerRoot = panel.gameObject;
            cv.DrawerRect = rt;
            cv.DrawerGroup = panel.GetComponent<CanvasGroup>() ?? panel.gameObject.AddComponent<CanvasGroup>();

            var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 10, 10);
            vlg.spacing = 7f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            // Header Row
            RectTransform header = DesktopUiTheme.CreateRow("HeaderRow", rt, spacing: 6f, preferredHeight: 26f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText("Title", header, theme, "Play Together  •  Cozy Sessions", 13f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            cv.DrawerTimerText = DesktopUiTheme.CreateText("TimerBadge", header, theme, "0:60", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
            cv.DrawerTimerText.gameObject.AddComponent<LayoutElement>().preferredWidth = 46f;

            cv.DrawerCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 26f, 24f, true, out _);

            // 4-Tab Bar
            RectTransform tabRow = DesktopUiTheme.CreateRow("ActivityTabRow", rt, spacing: 4f, preferredHeight: 28f);
            cv.TabRhythmButton = CreateActivityTab(tabRow, theme, "Rhythm", out cv.TabRhythmBg);
            cv.TabRpsButton = CreateActivityTab(tabRow, theme, "RPS", out cv.TabRpsBg);
            cv.TabDoodleButton = CreateActivityTab(tabRow, theme, "Doodle", out cv.TabDoodleBg);
            cv.TabTriviaButton = CreateActivityTab(tabRow, theme, "Trivia", out cv.TabTriviaBg);

            // Tab Bodies
            cv.TabRhythmBody = BuildRhythmTab(rt, theme, cv);
            cv.TabRpsBody = BuildRpsTab(rt, theme, cv);
            cv.TabDoodleBody = BuildDoodleTab(rt, theme, cv);
            cv.TabTriviaBody = BuildTriviaTab(rt, theme, cv);
        }

        private static Button CreateActivityTab(Transform parent, DesktopUiThemeResources theme, string label, out Image bg)
        {
            Button btn = DesktopUiTheme.CreateButton($"Tab{label}Btn", parent, theme, label, DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10.5f, null, 26f, true, out _);
            btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            bg = btn.GetComponent<Image>();
            return btn;
        }

        private static GameObject BuildRhythmTab(Transform parent, DesktopUiThemeResources theme, CozyActivitiesView cv)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabRhythmBody", parent, spacing: 8f);
            col.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            Image infoCard = DesktopUiTheme.CreatePanel("RhythmInfoCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle);
            var infoVlg = infoCard.gameObject.AddComponent<VerticalLayoutGroup>();
            infoVlg.padding = new RectOffset(10, 10, 8, 8);
            infoVlg.spacing = 6f;
            infoVlg.childControlWidth = true;
            infoVlg.childControlHeight = true;

            TextMeshProUGUI desc = DesktopUiTheme.CreateText(
                "RhythmDesc", infoCard.transform, theme,
                "Glowstick Cheer-Along layered onto Dance & Singing!\nTap Spacebar or Cheer on the beat:\n• Perfect <= 65ms   • Great <= 130ms   • Good <= 200ms\n• 5 / 10 / 20+ combo triggers idol winks, cheer flourishes & stage sparkles!",
                11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            desc.gameObject.AddComponent<LayoutElement>().preferredHeight = 96f;

            RectTransform durRow = DesktopUiTheme.CreateRow("DurationRow", col, spacing: 6f, preferredHeight: 30f);
            TextMeshProUGUI durLbl = DesktopUiTheme.CreateText("DurLabel", durRow, theme, "Session:", 11f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            durLbl.gameObject.AddComponent<LayoutElement>().preferredWidth = 62f;
            cv.RhythmDur30Button = DesktopUiTheme.CreateButton("Dur30Btn", durRow, theme, "30s", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10.5f, null, 28f, true, out _);
            cv.RhythmDur30Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            cv.RhythmDur60Button = DesktopUiTheme.CreateButton("Dur60Btn", durRow, theme, "60s", DesktopUiTheme.ButtonSelectedBg, DesktopUiTheme.AccentCyan, 10.5f, null, 28f, true, out _);
            cv.RhythmDur60Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            cv.RhythmDur90Button = DesktopUiTheme.CreateButton("Dur90Btn", durRow, theme, "90s", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10.5f, null, 28f, true, out _);
            cv.RhythmDur90Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            cv.RhythmLaunchButton = DesktopUiTheme.CreateButton("LaunchRhythmBtn", col, theme, "Start Rhythm Cheer on Holo Stage", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 12f, null, 38f, true, out cv.RhythmLaunchLabel);
            cv.RhythmLaunchButton.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;

            Image sumCard = DesktopUiTheme.CreatePanel("RhythmSumCard", col, theme.RoundedPanelSprite, DesktopUiTheme.InputBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle);
            sumCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 76f;
            cv.RhythmSummaryText = DesktopUiTheme.CreateText("RhythmSummary", sumCard.transform, theme, "Ready to cheer! Press Start to launch the Holo Stage beat bar.", 11f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.Center, FontStyles.Bold, wrap: true);
            DesktopUiTheme.StretchFill(cv.RhythmSummaryText.rectTransform, 10f, 8f);

            return col.gameObject;
        }

        private static GameObject BuildRpsTab(Transform parent, DesktopUiThemeResources theme, CozyActivitiesView cv)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabRpsBody", parent, spacing: 8f);
            col.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            Image scoreCard = DesktopUiTheme.CreatePanel("RpsScoreCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan);
            var sVlg = scoreCard.gameObject.AddComponent<VerticalLayoutGroup>();
            sVlg.padding = new RectOffset(10, 10, 8, 8);
            sVlg.spacing = 4f;
            sVlg.childControlWidth = true;
            sVlg.childControlHeight = true;

            cv.RpsScoreText = DesktopUiTheme.CreateText("RpsScore", scoreCard.transform, theme, "YOU  0   —   0  MIYUKI", 16f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
            cv.RpsScoreText.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

            cv.RpsRoundTimerText = DesktopUiTheme.CreateText("RpsRound", scoreCard.transform, theme, "Best of 3  •  30s Session", 10.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
            cv.RpsRoundTimerText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            Image reactCard = DesktopUiTheme.CreatePanel("RpsReactCard", col, theme.RoundedPanelSprite, DesktopUiTheme.InputBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle);
            var rVlg = reactCard.gameObject.AddComponent<VerticalLayoutGroup>();
            rVlg.padding = new RectOffset(10, 10, 8, 8);
            rVlg.spacing = 4f;
            rVlg.childControlWidth = true;
            rVlg.childControlHeight = true;

            cv.RpsMoveBadgeText = DesktopUiTheme.CreateText("RpsMoveBadge", reactCard.transform, theme, "Miyuki's Move: Ready!", 12f, DesktopUiTheme.AccentRose, TextAlignmentOptions.Center, FontStyles.Bold);
            cv.RpsMoveBadgeText.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

            cv.RpsStatusText = DesktopUiTheme.CreateText("RpsStatus", reactCard.transform, theme, "Jan-Ken-Pon! Pick Rock, Paper, or Scissors!", 11.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold, wrap: true);
            cv.RpsStatusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;

            cv.RpsJpReactionText = DesktopUiTheme.CreateText("RpsJp", reactCard.transform, theme, "じゃんけん、勝負しましょう！", 11f, DesktopUiTheme.TextMuted, TextAlignmentOptions.Center, FontStyles.Normal, wrap: true);
            cv.RpsJpReactionText.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

            RectTransform moveRow = DesktopUiTheme.CreateRow("RpsMoveRow", col, spacing: 6f, preferredHeight: 44f);
            cv.RpsRockButton = DesktopUiTheme.CreateButton("RpsRockBtn", moveRow, theme, "Rock", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 12.5f, null, 42f, true, out _);
            cv.RpsRockButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            cv.RpsPaperButton = DesktopUiTheme.CreateButton("RpsPaperBtn", moveRow, theme, "Paper", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 12.5f, null, 42f, true, out _);
            cv.RpsPaperButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            cv.RpsScissorsButton = DesktopUiTheme.CreateButton("RpsScissorsBtn", moveRow, theme, "Scissors", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 12.5f, null, 42f, true, out _);
            cv.RpsScissorsButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            RectTransform footRow = DesktopUiTheme.CreateRow("RpsFootRow", col, spacing: 6f, preferredHeight: 30f);
            cv.RpsNewMatchButton = DesktopUiTheme.CreateButton("RpsNewBtn", footRow, theme, "New Best-of-3", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 124f, 28f, true, out _);
            cv.RpsBondXpText = DesktopUiTheme.CreateText("RpsXp", footRow, theme, "Win or play for Bond XP!", 10.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            cv.RpsBondXpText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            return col.gameObject;
        }

        private static GameObject BuildDoodleTab(Transform parent, DesktopUiThemeResources theme, CozyActivitiesView cv)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabDoodleBody", parent, spacing: 6f);
            col.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            RectTransform topRow = DesktopUiTheme.CreateRow("DoodleTopRow", col, spacing: 6f, preferredHeight: 22f);
            cv.DoodlePromptText = DesktopUiTheme.CreateText("DoodlePrompt", topRow, theme, "Draw: Cat", 12.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            cv.DoodlePromptText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            cv.DoodleModeBadgeText = DesktopUiTheme.CreateText("DoodleMode", topRow, theme, "RAM-Only • Offline", 9.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            cv.DoodleModeBadgeText.gameObject.AddComponent<LayoutElement>().preferredWidth = 148f;

            // 320x240 In-Memory Sketch Canvas Frame
            Image canvasFrame = DesktopUiTheme.CreatePanel("DoodleCanvasFrame", col, theme.RoundedPanelSprite, new Color(0.10f, 0.16f, 0.28f, 0.92f), theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: false);
            var frameLe = canvasFrame.gameObject.AddComponent<LayoutElement>();
            frameLe.preferredHeight = 222f;
            frameLe.minHeight = 222f;

            var rawGo = new GameObject("DoodleSketchRawImage", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            rawGo.transform.SetParent(canvasFrame.transform, false);
            var rawRt = rawGo.GetComponent<RectTransform>();
            DesktopUiTheme.StretchFill(rawRt, 5f, 5f);
            var rawImg = rawGo.GetComponent<RawImage>();
            rawImg.color = Color.white;
            rawImg.raycastTarget = true;

            var relay = rawGo.AddComponent<DoodleCanvasPointerRelay>();
            relay.TargetRect = rawRt;
            cv.DoodleCanvasImage = rawImg;
            cv.DoodleCanvasRect = rawRt;
            cv.DoodlePointerRelay = relay;

            // Color swatches + Brush size quick-pick + Undo / Clear
            RectTransform toolRow = DesktopUiTheme.CreateRow("DoodleToolRow", col, spacing: 4f, preferredHeight: 26f);
            cv.DoodleColorButtons.Clear();
            cv.DoodleColorRings.Clear();
            for (int i = 0; i < DoodlePaletteColors.Length; i++)
            {
                Color swatchCol = DoodlePaletteColors[i];
                Button swBtn = DesktopUiTheme.CreateButton($"InkColor_{i}", toolRow, theme, string.Empty, swatchCol, Color.white, 9f, 24f, 24f, true, out _);
                Image ring = DesktopUiTheme.CreatePanel($"InkRing_{i}", swBtn.transform, theme.RoundedBorderSprite, i == 0 ? DesktopUiTheme.AccentCyan : new Color(0.85f, 0.94f, 1f, 0.45f), raycastTarget: false);
                DesktopUiTheme.StretchFill(ring.rectTransform, 0f, 0f);
                cv.DoodleColorButtons.Add(swBtn);
                cv.DoodleColorRings.Add(ring);
            }
            cv.DoodleBrushSizeButton = DesktopUiTheme.CreateButton("DoodleBrushBtn", toolRow, theme, "Pen: M", DesktopUiTheme.ButtonSelectedBg, DesktopUiTheme.AccentCyan, 9.5f, 56f, 24f, true, out cv.DoodleBrushSizeLabel);
            var spacer = new GameObject("ToolSpacer", typeof(RectTransform), typeof(LayoutElement));
            spacer.transform.SetParent(toolRow, false);
            spacer.GetComponent<LayoutElement>().flexibleWidth = 1f;
            cv.DoodleUndoButton = DesktopUiTheme.CreateButton("DoodleUndoBtn", toolRow, theme, "Undo", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 10f, 48f, 24f, true, out _);
            cv.DoodleClearButton = DesktopUiTheme.CreateButton("DoodleClearBtn", toolRow, theme, "Clear", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 48f, 24f, true, out _);

            // Action Buttons
            RectTransform actRow = DesktopUiTheme.CreateRow("DoodleActRow", col, spacing: 5f, preferredHeight: 28f);
            cv.DoodleGuessNowButton = DesktopUiTheme.CreateButton("DoodleGuessBtn", actRow, theme, "Guess Now", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, null, 26f, true, out _);
            cv.DoodleGuessNowButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            cv.DoodleGotItButton = DesktopUiTheme.CreateButton("DoodleGotItBtn", actRow, theme, "Got It!", DesktopUiTheme.ButtonSelectedBg, DesktopUiTheme.AccentEmerald, 10.5f, 78f, 26f, true, out _);
            cv.DoodleNextPromptButton = DesktopUiTheme.CreateButton("DoodleNextBtn", actRow, theme, "Next", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 10.5f, 64f, 26f, true, out _);

            // Miyuki Guess Bubble
            Image guessCard = DesktopUiTheme.CreatePanel("DoodleGuessCard", col, theme.RoundedPanelSprite, DesktopUiTheme.InputBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle);
            guessCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
            cv.DoodleGuessText = DesktopUiTheme.CreateText("DoodleGuessText", guessCard.transform, theme, "Miyuki: Sketch on the pad and I'll guess!", 10.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: true);
            DesktopUiTheme.StretchFill(cv.DoodleGuessText.rectTransform, 8f, 4f);

            return col.gameObject;
        }

        private static GameObject BuildTriviaTab(Transform parent, DesktopUiThemeResources theme, CozyActivitiesView cv)
        {
            RectTransform col = DesktopUiTheme.CreateColumn("TabTriviaBody", parent, spacing: 6f);
            col.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            RectTransform topRow = DesktopUiTheme.CreateRow("TriviaTopRow", col, spacing: 6f, preferredHeight: 22f);
            cv.TriviaProgressText = DesktopUiTheme.CreateText("TriviaProg", topRow, theme, "Q 1/5  •  Streak 0x  •  0:60", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            cv.TriviaProgressText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            cv.TriviaSourceBadgeText = DesktopUiTheme.CreateText("TriviaSource", topRow, theme, "Cozy Deck", 10f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            cv.TriviaSourceBadgeText.gameObject.AddComponent<LayoutElement>().preferredWidth = 86f;

            Image qCard = DesktopUiTheme.CreatePanel("TriviaQuestionCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan);
            qCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 82f;
            cv.TriviaQuestionText = DesktopUiTheme.CreateText("TriviaQuestion", qCard.transform, theme, "Ready for a 5-question Study Trivia Blitz?", 11.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: true);
            cv.TriviaQuestionText.enableAutoSizing = true;
            cv.TriviaQuestionText.fontSizeMin = 9.5f;
            cv.TriviaQuestionText.fontSizeMax = 11.5f;
            DesktopUiTheme.StretchFill(cv.TriviaQuestionText.rectTransform, 10f, 6f);

            cv.TriviaChoiceButtons.Clear();
            cv.TriviaChoiceLabels.Clear();
            for (int i = 0; i < 4; i++)
            {
                Button btn = DesktopUiTheme.CreateButton($"TriviaChoice_{i}", col, theme, $"{(char)('A' + i)}. Choice {i + 1}", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, null, 32f, true, out TextMeshProUGUI lbl);
                lbl.alignment = TextAlignmentOptions.MidlineLeft;
                lbl.enableAutoSizing = true;
                lbl.fontSizeMin = 9.5f;
                lbl.fontSizeMax = 11f;
                DesktopUiTheme.StretchFill(lbl.rectTransform, 12f, 2f);
                btn.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;
                cv.TriviaChoiceButtons.Add(btn);
                cv.TriviaChoiceLabels.Add(lbl);
            }

            Image fbCard = DesktopUiTheme.CreatePanel("TriviaFeedbackCard", col, theme.RoundedPanelSprite, DesktopUiTheme.InputBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle);
            fbCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
            cv.TriviaFeedbackText = DesktopUiTheme.CreateText("TriviaFeedback", fbCard.transform, theme, "Miyuki cheers streaks and gives gentle hints on misses!", 10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
            DesktopUiTheme.StretchFill(cv.TriviaFeedbackText.rectTransform, 8f, 4f);

            RectTransform footRow = DesktopUiTheme.CreateRow("TriviaFootRow", col, spacing: 6f, preferredHeight: 30f);
            cv.TriviaStartButton = DesktopUiTheme.CreateButton("TriviaStartBtn", footRow, theme, "Start 5-Q Blitz", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 11f, 134f, 28f, true, out cv.TriviaStartLabel);
            cv.TriviaBondXpText = DesktopUiTheme.CreateText("TriviaXp", footRow, theme, "Finish for Bond XP!", 10.5f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            cv.TriviaBondXpText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            return col.gameObject;
        }

        private static void BuildRhythmCheerHud(RectTransform contentRoot, DesktopUiThemeResources theme, DesktopUiView view, CozyActivitiesView cv)
        {
            Image hud = DesktopUiTheme.CreateFrostedPanel(
                "StudioRhythmCheerHud",
                contentRoot,
                theme,
                new Color(0.06f, 0.10f, 0.20f, 0.88f),
                DesktopUiTheme.AccentCyan,
                cornerRadius: 20f,
                blurRadius: 6f,
                raycastTarget: true,
                blockAvatarDrag: true);

            RectTransform rt = hud.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 122f);
            rt.sizeDelta = new Vector2(604f, 70f);
            cv.RhythmHudGroup = hud.GetComponent<CanvasGroup>() ?? hud.gameObject.AddComponent<CanvasGroup>();

            var vlg = hud.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            // Row 1: BPM | Judgment & Combo | Score / Acc / Timer
            RectTransform topRow = DesktopUiTheme.CreateRow("RhythmTopRow", rt, spacing: 8f, preferredHeight: 24f);
            cv.RhythmHudBpmText = DesktopUiTheme.CreateText("RhythmBpm", topRow, theme, "CHEER • 120 BPM", 10.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            cv.RhythmHudBpmText.gameObject.AddComponent<LayoutElement>().preferredWidth = 114f;

            cv.RhythmHudJudgmentText = DesktopUiTheme.CreateText("RhythmJudge", topRow, theme, "PERFECT!", 13.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.Center, FontStyles.Bold);
            cv.RhythmHudJudgmentText.gameObject.AddComponent<LayoutElement>().preferredWidth = 96f;

            cv.RhythmHudComboText = DesktopUiTheme.CreateText("RhythmCombo", topRow, theme, "0x COMBO", 12.5f, DesktopUiTheme.AccentRose, TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
            cv.RhythmHudComboText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            cv.RhythmHudStatsText = DesktopUiTheme.CreateText("RhythmStats", topRow, theme, "0 pts • 100% • 0:60", 10.5f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineRight, FontStyles.Bold, tabularNumerals: true);
            cv.RhythmHudStatsText.gameObject.AddComponent<LayoutElement>().preferredWidth = 166f;

            // Row 2: Scrolling Beat Timeline + Cheer Tap Button + Stop
            RectTransform botRow = DesktopUiTheme.CreateRow("RhythmBotRow", rt, spacing: 8f, preferredHeight: 28f);

            Image trackBg = DesktopUiTheme.CreatePanel("BeatTrackBg", botRow, theme.PillSprite, new Color(0.05f, 0.08f, 0.16f, 0.92f), theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: false);
            var trackLe = trackBg.gameObject.AddComponent<LayoutElement>();
            trackLe.flexibleWidth = 1f;
            trackLe.preferredHeight = 26f;
            cv.RhythmBeatTrackRect = trackBg.rectTransform;

            // Center Target Hit Ring
            Image hitRing = DesktopUiTheme.CreatePanel("HitZoneGlow", trackBg.transform, theme.CircleSprite, new Color(0.35f, 0.94f, 1f, 0.85f), raycastTarget: false);
            RectTransform hitRt = hitRing.rectTransform;
            hitRt.anchorMin = new Vector2(0.5f, 0.5f);
            hitRt.anchorMax = new Vector2(0.5f, 0.5f);
            hitRt.pivot = new Vector2(0.5f, 0.5f);
            hitRt.sizeDelta = new Vector2(20f, 20f);
            hitRt.anchoredPosition = Vector2.zero;
            cv.RhythmHitZoneGlow = hitRing;

            // 6 Beat Pips converging symmetrically toward center hit zone
            cv.RhythmBeatPips.Clear();
            cv.RhythmBeatPipImages.Clear();
            for (int i = 0; i < 6; i++)
            {
                Image pip = DesktopUiTheme.CreatePanel($"BeatPip_{i}", trackBg.transform, theme.CircleSprite, (i % 2 == 0) ? DesktopUiTheme.AccentRose : DesktopUiTheme.AccentCyan, raycastTarget: false);
                RectTransform pipRt = pip.rectTransform;
                pipRt.anchorMin = new Vector2(0.5f, 0.5f);
                pipRt.anchorMax = new Vector2(0.5f, 0.5f);
                pipRt.pivot = new Vector2(0.5f, 0.5f);
                pipRt.sizeDelta = new Vector2(12f, 12f);
                cv.RhythmBeatPips.Add(pipRt);
                cv.RhythmBeatPipImages.Add(pip);
            }

            cv.RhythmCheerTapButton = DesktopUiTheme.CreateButton("RhythmCheerBtn", botRow, theme, "Cheer! [Space]", DesktopUiTheme.ButtonSelectedBg, DesktopUiTheme.AccentAmber, 10.5f, 108f, 26f, true, out _);
            DesktopUiTheme.AttachTooltip(cv.RhythmCheerTapButton, "Tap on beat (or press Spacebar)", view);
            cv.RhythmStopButton = DesktopUiTheme.CreateButton("RhythmStopBtn", botRow, theme, "Stop", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 48f, 26f, true, out _);

            cv.RhythmHudRoot = hud.gameObject;
            cv.RhythmHudRect = rt;
        }
    }
}

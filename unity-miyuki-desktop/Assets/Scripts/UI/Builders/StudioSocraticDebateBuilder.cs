using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    public sealed class SocraticDebateSubView
    {
        public GameObject Root;
        public readonly Dictionary<string, Button> PartnerButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public TMP_InputField TopicInput;
        public Button StartDebateButton;
        public TextMeshProUGUI StartDebateLabel;
        public Button NextRoundButton;
        public Button CloseDebateButton;
        public Button BoardVisibleToggleButton;
        public TextMeshProUGUI BoardVisibleToggleLabel;
        public Button DuoStageToggleButton;
        public TextMeshProUGUI DuoStageToggleLabel;
        public TextMeshProUGUI DebateCountBadgeText;
        public TextMeshProUGUI CitationBadgeText;
        public TextMeshProUGUI StatusText;
        public TextMeshProUGUI TranscriptText;
        public TMP_InputField ChallengeInput;
        public Button ChallengeButton;
        public Button AskProofButton;
        public Button VoteProButton;
        public Button VoteConButton;
        public Button VoteDrawButton;
        public Button ExportFsrsButton;
        public Button SaveTakeawayButton;
        public TextMeshProUGUI SavedTakeawaysText;
    }

    /// <summary>
    /// Builds Tab 2 ("Debate") inside WatchAlongAndRagModal for Roadmap #5 (C1) Socratic Chalkboard Debate Team.
    /// Pure managed Unity UI builder well below the 700-line ceiling.
    /// </summary>
    internal static class StudioSocraticDebateBuilder
    {
        internal static void BuildDebateTab(
            Transform parent,
            DesktopUiThemeResources theme,
            WatchAlongRagModalView modalView)
        {
            if (parent == null || theme == null || modalView == null) return;

            var dv = new SocraticDebateSubView();
            RectTransform col = DesktopUiTheme.CreateColumn("TabDebateBody", parent, 4f);
            col.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            dv.Root = col.gameObject;

            // 1. Partner archetype selector pills
            RectTransform partnerHeader = DesktopUiTheme.CreateRow("DebatePartnerHdrRow", col, 6f, 18f);
            TextMeshProUGUI partnerLbl = DesktopUiTheme.CreateText(
                "DebatePartnerHdr", partnerHeader, theme, "Debate Partner Archetype",
                9.8f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            partnerLbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            dv.DebateCountBadgeText = DesktopUiTheme.CreateText(
                "DebateCountBadge", partnerHeader, theme, "Debates: 0",
                9.0f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineRight, FontStyles.Bold, tabularNumerals: true);
            dv.DebateCountBadgeText.gameObject.AddComponent<LayoutElement>().preferredWidth = 84f;

            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Hana • Anime", SocraticDebateStateDto.PartnerAnimeClassmate),
                ("Prof. Aria • PBR", SocraticDebateStateDto.PartnerSemiRealProfessor),
                ("Roster Co-Host", SocraticDebateStateDto.PartnerRosterPartner)
            }, 3, DesktopUiTheme.TextPrimary, dv.PartnerButtons);

            // 2. Topic input & launch row
            RectTransform topicRow = DesktopUiTheme.CreateRow("DebateTopicRow", col, 4f, 26f);
            dv.TopicInput = DesktopUiTheme.CreateInputField(
                "DebateTopicInput", topicRow, theme, "Topic (blank = Study Docs / Built-In)...", 9.8f, false, 26f);
            dv.StartDebateButton = DesktopUiTheme.CreateButton(
                "StartDebateBtn", topicRow, theme, "Start", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald, 9.6f, 54f, 26f, pill: true, out dv.StartDebateLabel);
            dv.NextRoundButton = DesktopUiTheme.CreateButton(
                "NextRoundBtn", topicRow, theme, "Round+", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan, 9.2f, 56f, 26f, pill: true, out _);
            dv.CloseDebateButton = DesktopUiTheme.CreateButton(
                "CloseDebateBtn", topicRow, theme, "End", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentDanger, 9.2f, 40f, 26f, pill: true, out _);

            // 3. Stage controls row (3D Board toggle + Co-Present Duo Stage toggle)
            RectTransform stageRow = DesktopUiTheme.CreateRow("DebateStageRow", col, 5f, 23f);
            dv.BoardVisibleToggleButton = DesktopUiTheme.CreateButton(
                "BoardVisibleToggleBtn", stageRow, theme, "3D Chalkboard: On", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan, 9.2f, null, 22f, pill: true, out dv.BoardVisibleToggleLabel);
            dv.BoardVisibleToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            dv.DuoStageToggleButton = DesktopUiTheme.CreateButton(
                "DuoStageToggleBtn", stageRow, theme, "Duo Stage: Off", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextMuted, 9.2f, null, 22f, pill: true, out dv.DuoStageToggleLabel);
            dv.DuoStageToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            // 4. Citation + status strip
            Image citeStrip = DesktopUiTheme.CreatePanel(
                "DebateCitationStrip", col, theme.RoundedPanelSprite, new Color(0.07f, 0.12f, 0.21f, 0.92f),
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: false);
            citeStrip.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;
            dv.CitationBadgeText = DesktopUiTheme.CreateText(
                "DebateCitationBadge", citeStrip.transform, theme, "Evidence: [Ready — RAG Vault or Built-In]",
                8.8f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            dv.CitationBadgeText.overflowMode = TextOverflowModes.Truncate;
            DesktopUiTheme.StretchFill(dv.CitationBadgeText.rectTransform, 8f, 2f);

            // 5. Live 2-sided PRO/CON transcript & status card
            Image boardCard = DesktopUiTheme.CreatePanel(
                "DebateTranscriptCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            LayoutElement boardLe = boardCard.gameObject.AddComponent<LayoutElement>();
            boardLe.flexibleHeight = 1f;
            boardLe.minHeight = 132f;
            var boardVlg = boardCard.gameObject.AddComponent<VerticalLayoutGroup>();
            boardVlg.padding = new RectOffset(8, 8, 5, 5);
            boardVlg.spacing = 3f;
            boardVlg.childForceExpandWidth = true;
            boardVlg.childForceExpandHeight = false;
            boardVlg.childControlWidth = true;
            boardVlg.childControlHeight = true;

            dv.StatusText = DesktopUiTheme.CreateText(
                "DebateStatusText", boardCard.transform, theme,
                "Choose a partner and click Start to launch a 2-sided Socratic chalkboard debate.",
                8.8f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.TopLeft, FontStyles.Bold, wrap: true);
            dv.StatusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

            dv.TranscriptText = DesktopUiTheme.CreateText(
                "DebateTranscriptText", boardCard.transform, theme,
                "• Miyuki (PRO) builds the thesis with [File §Section] citations.\n• Your partner (CON) stress-tests assumptions and edge cases.\n• Challenge claims, Ask Proof, Vote Winner, and Export to FSRS!",
                9.2f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true);
            dv.TranscriptText.enableAutoSizing = true;
            dv.TranscriptText.fontSizeMin = 8.0f;
            dv.TranscriptText.fontSizeMax = 9.2f;
            dv.TranscriptText.overflowMode = TextOverflowModes.Truncate;
            dv.TranscriptText.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            // 6. Challenge Claim & Ask Proof row
            RectTransform challengeRow = DesktopUiTheme.CreateRow("DebateChallengeRow", col, 4f, 26f);
            dv.ChallengeInput = DesktopUiTheme.CreateInputField(
                "DebateChallengeInput", challengeRow, theme, "Challenge a claim or add counter-example...", 9.6f, false, 26f);
            dv.ChallengeButton = DesktopUiTheme.CreateButton(
                "ChallengeClaimBtn", challengeRow, theme, "Challenge", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentAmber, 9.2f, 68f, 26f, pill: true, out _);
            dv.AskProofButton = DesktopUiTheme.CreateButton(
                "AskProofBtn", challengeRow, theme, "Ask Proof", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan, 9.2f, 66f, 26f, pill: true, out _);

            // 7. Vote Winner + FSRS Export + Save Takeaway row
            RectTransform voteRow = DesktopUiTheme.CreateRow("DebateVoteRow", col, 3f, 23f);
            dv.VoteProButton = DesktopUiTheme.CreateButton(
                "VoteProBtn", voteRow, theme, "Vote PRO", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan, 8.8f, null, 22f, pill: true, out _);
            dv.VoteProButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            dv.VoteConButton = DesktopUiTheme.CreateButton(
                "VoteConBtn", voteRow, theme, "Vote CON", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentRose, 8.8f, null, 22f, pill: true, out _);
            dv.VoteConButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            dv.VoteDrawButton = DesktopUiTheme.CreateButton(
                "VoteDrawBtn", voteRow, theme, "Synthesize", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber, 8.8f, null, 22f, pill: true, out _);
            dv.VoteDrawButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            dv.ExportFsrsButton = DesktopUiTheme.CreateButton(
                "ExportFsrsBtn", voteRow, theme, "+ FSRS", DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald, 8.8f, 56f, 22f, pill: true, out _);

            dv.SaveTakeawayButton = DesktopUiTheme.CreateButton(
                "SaveTakeawayBtn", voteRow, theme, "Save", DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary, 8.8f, 44f, 22f, pill: true, out _);

            // 8. Compact Saved Takeaways footer
            dv.SavedTakeawaysText = DesktopUiTheme.CreateText(
                "SavedTakeawaysText", col, theme, "Saved Takeaways: 0",
                8.6f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
            dv.SavedTakeawaysText.overflowMode = TextOverflowModes.Truncate;
            dv.SavedTakeawaysText.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

            modalView.TabDebateBody = col.gameObject;
            modalView.DebateView = dv;
        }
    }
}

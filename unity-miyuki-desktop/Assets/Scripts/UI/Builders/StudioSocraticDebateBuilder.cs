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
            UiBuilderPrimitives.GetOrAddLayoutElement(col.gameObject).flexibleHeight = 1f;
            dv.Root = col.gameObject;

            RectTransform partnerHeader = DesktopUiTheme.CreateRow("DebatePartnerHdrRow", col, 6f, 18f);
            TextMeshProUGUI partnerLbl = UiBuilderPrimitives.CreateSectionHeader(
                "DebatePartnerHdr", partnerHeader, theme, "Debate Partner Archetype", DesktopUiTheme.AccentCyan, 9.8f);
            UiBuilderPrimitives.GetOrAddLayoutElement(partnerLbl.gameObject).flexibleWidth = 1f;

            dv.DebateCountBadgeText = DesktopUiTheme.CreateText(
                "DebateCountBadge", partnerHeader, theme, "Debates: 0",
                9.0f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineRight, FontStyles.Bold, tabularNumerals: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(dv.DebateCountBadgeText.gameObject).preferredWidth = 84f;

            UiBuilderPrimitives.AddButtonRows(col, theme, new[]
            {
                ("Hana • Anime", SocraticDebateStateDto.PartnerAnimeClassmate),
                ("Prof. Aria • PBR", SocraticDebateStateDto.PartnerSemiRealProfessor),
                ("Roster Co-Host", SocraticDebateStateDto.PartnerRosterPartner)
            }, 3, DesktopUiTheme.TextPrimary, dv.PartnerButtons);

            RectTransform topicRow = DesktopUiTheme.CreateRow("DebateTopicRow", col, 4f, 26f);
            dv.TopicInput = DesktopUiTheme.CreateInputField("DebateTopicInput", topicRow, theme, "Topic (blank = Study Docs / Built-In)...", 9.8f, false, 26f);
            dv.StartDebateButton = DesktopUiTheme.CreateButton("StartDebateBtn", topicRow, theme, "Start", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.6f, 54f, 26f, pill: true, out dv.StartDebateLabel);
            dv.NextRoundButton = DesktopUiTheme.CreateButton("NextRoundBtn", topicRow, theme, "Round+", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, 56f, 26f, pill: true, out _);
            dv.CloseDebateButton = DesktopUiTheme.CreateButton("CloseDebateBtn", topicRow, theme, "End", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9.2f, 40f, 26f, pill: true, out _);

            RectTransform stageRow = DesktopUiTheme.CreateRow("DebateStageRow", col, 5f, 23f);
            dv.BoardVisibleToggleButton = UiBuilderPrimitives.CreateFlexButton("BoardVisibleToggleBtn", stageRow, theme, "3D Chalkboard: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.2f, 22f, out dv.BoardVisibleToggleLabel);
            dv.DuoStageToggleButton = UiBuilderPrimitives.CreateFlexButton("DuoStageToggleBtn", stageRow, theme, "Duo Stage: Off", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 9.2f, 22f, out dv.DuoStageToggleLabel);

            Image citeStrip = DesktopUiTheme.CreatePanel(
                "DebateCitationStrip", col, theme.RoundedPanelSprite, new Color(0.07f, 0.12f, 0.21f, 0.92f),
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: false);
            citeStrip.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;
            dv.CitationBadgeText = DesktopUiTheme.CreateText(
                "DebateCitationBadge", citeStrip.transform, theme, "Evidence: [Ready — RAG Vault or Built-In]",
                8.8f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            UiBuilderPrimitives.SetTruncate(dv.CitationBadgeText);
            DesktopUiTheme.StretchFill(dv.CitationBadgeText.rectTransform, 8f, 2f);

            Image boardCard = UiBuilderPrimitives.CreateFeatureCard(
                "DebateTranscriptCard", col, theme, DesktopUiTheme.BorderSubtle, spacing: 3f, padH: 8, padV: 5);
            LayoutElement boardLe = UiBuilderPrimitives.GetOrAddLayoutElement(boardCard.gameObject);
            boardLe.flexibleHeight = 1f;
            boardLe.minHeight = 132f;

            dv.StatusText = UiBuilderPrimitives.CreateWrappedText(
                "DebateStatusText", boardCard.transform, theme,
                "Choose a partner and click Start to launch a 2-sided Socratic chalkboard debate.",
                8.8f, DesktopUiTheme.AccentCyan, FontStyles.Bold, TextAlignmentOptions.TopLeft);
            UiBuilderPrimitives.GetOrAddLayoutElement(dv.StatusText.gameObject).preferredHeight = 22f;

            dv.TranscriptText = UiBuilderPrimitives.CreateWrappedText(
                "DebateTranscriptText", boardCard.transform, theme,
                "• Miyuki (PRO) builds the thesis with [File §Section] citations.\n• Your partner (CON) stress-tests assumptions and edge cases.\n• Challenge claims, Ask Proof, Vote Winner, and Export to FSRS!",
                9.2f, DesktopUiTheme.TextPrimary, alignment: TextAlignmentOptions.TopLeft);
            UiBuilderPrimitives.ConfigureAutoSize(dv.TranscriptText, 8.0f, 9.2f, truncate: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(dv.TranscriptText.gameObject).flexibleHeight = 1f;

            RectTransform challengeRow = DesktopUiTheme.CreateRow("DebateChallengeRow", col, 4f, 26f);
            dv.ChallengeInput = DesktopUiTheme.CreateInputField("DebateChallengeInput", challengeRow, theme, "Challenge a claim or add counter-example...", 9.6f, false, 26f);
            dv.ChallengeButton = DesktopUiTheme.CreateButton("ChallengeClaimBtn", challengeRow, theme, "Challenge", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 9.2f, 68f, 26f, pill: true, out _);
            dv.AskProofButton = DesktopUiTheme.CreateButton("AskProofBtn", challengeRow, theme, "Ask Proof", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, 66f, 26f, pill: true, out _);

            RectTransform voteRow = DesktopUiTheme.CreateRow("DebateVoteRow", col, 3f, 23f);
            dv.VoteProButton = UiBuilderPrimitives.CreateFlexButton("VoteProBtn", voteRow, theme, "Vote PRO", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.8f, 22f);
            dv.VoteConButton = UiBuilderPrimitives.CreateFlexButton("VoteConBtn", voteRow, theme, "Vote CON", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 8.8f, 22f);
            dv.VoteDrawButton = UiBuilderPrimitives.CreateFlexButton("VoteDrawBtn", voteRow, theme, "Synthesize", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 8.8f, 22f);
            dv.ExportFsrsButton = DesktopUiTheme.CreateButton("ExportFsrsBtn", voteRow, theme, "+ FSRS", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 8.8f, 56f, 22f, pill: true, out _);
            dv.SaveTakeawayButton = DesktopUiTheme.CreateButton("SaveTakeawayBtn", voteRow, theme, "Save", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.8f, 44f, 22f, pill: true, out _);

            dv.SavedTakeawaysText = UiBuilderPrimitives.CreateWrappedText(
                "SavedTakeawaysText", col, theme, "Saved Takeaways: 0", 8.6f, DesktopUiTheme.TextMuted, truncate: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(dv.SavedTakeawaysText.gameObject).preferredHeight = 24f;

            modalView.TabDebateBody = col.gameObject;
            modalView.DebateView = dv;
        }
    }
}

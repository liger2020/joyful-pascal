using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Builds the Custom Dance Studio 16-beat sequencer modal and the Import Calibration Wizard modal.
    /// </summary>
    internal static class StudioDanceAndCalibrationBuilder
    {
        /// <summary>
        /// Builds the Custom Dance Studio modal with move brushes, 4x4 beat grid, BPM controls, and Mixamo import.
        /// </summary>
        internal static void BuildDanceStudioModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "DanceStudioModal", 404f, 456f, 10f, 5f, out GameObject rootGo);

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 4f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "Title",
                header,
                theme,
                "Custom Dance Studio",
                13f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.DanceStudioBpmDownButton = DesktopUiTheme.CreateButton("BpmDownBtn", header, theme, "-", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 22f, 22f, true, out _);
            view.DanceStudioBpmLabel = DesktopUiTheme.CreateText("BpmLabel", header, theme, "120 BPM", 10.5f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.Center, FontStyles.Bold, tabularNumerals: true);
            view.DanceStudioBpmLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 64f;
            view.DanceStudioBpmUpButton = DesktopUiTheme.CreateButton("BpmUpBtn", header, theme, "+", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 11f, 22f, 22f, true, out _);
            view.DanceStudioCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            RectTransform promptRow = DesktopUiTheme.CreateRow("PromptRow", rt, 6f, 28f);
            view.DanceStudioPromptInput = DesktopUiTheme.CreateInputField("DancePromptInput", promptRow, theme, "e.g. sparkling crystal idol spin", 10.5f, false, 28f);
            view.DanceStudioGenerateButton = DesktopUiTheme.CreateButton("GenerateBtn", promptRow, theme, "Generate", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10.5f, 72f, 28f, true, out _);

            view.DanceStudioStatusText = DesktopUiTheme.CreateText(
                "StatusText",
                rt,
                theme,
                "Select a move brush & tap beats, or generate from text.",
                10f,
                DesktopUiTheme.AccentEmerald,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Normal,
                wrap: false);
            view.DanceStudioStatusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            DesktopUiTheme.CreateText("BrushHeader", rt, theme, "Move Brushes", 10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
                .gameObject.AddComponent<LayoutElement>().preferredHeight = 15f;

            view.DanceStudioBrushButtons.Clear();
            IReadOnlyList<ChoreographyMoveDefinition> moves = ChoreographyMoveCatalog.Moves;
            RectTransform brushRow1 = DesktopUiTheme.CreateRow("BrushRow1", rt, 4f, 24f);
            RectTransform brushRow2 = DesktopUiTheme.CreateRow("BrushRow2", rt, 4f, 24f);
            for (int i = 0; i < moves.Count; i++)
            {
                ChoreographyMoveDefinition def = moves[i];
                RectTransform targetRow = i < 5 ? brushRow1 : brushRow2;
                Color tint = ColorUtility.TryParseHtmlString(def.ColorHex, out Color parsedCol)
                    ? parsedCol
                    : DesktopUiTheme.AccentCyan;
                Button brushBtn = DesktopUiTheme.CreateButton(
                    $"Brush_{def.Id}",
                    targetRow,
                    theme,
                    def.ShortLabel,
                    i == 0 ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    tint,
                    10f,
                    null,
                    24f,
                    true,
                    out _);
                brushBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                view.DanceStudioBrushButtons[def.Id] = brushBtn;
            }

            DesktopUiTheme.CreateText("GridHeader", rt, theme, "4x4 Beat Grid (16 Beats)", 10f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
                .gameObject.AddComponent<LayoutElement>().preferredHeight = 15f;

            var gridGo = new GameObject("BeatGrid", typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
            gridGo.transform.SetParent(rt, false);
            var gridLe = gridGo.GetComponent<LayoutElement>();
            gridLe.preferredHeight = 204f;
            gridLe.minHeight = 204f;
            var glg = gridGo.GetComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(90f, 46f);
            glg.spacing = new Vector2(6f, 6f);
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 4;
            glg.childAlignment = TextAnchor.UpperCenter;

            view.DanceStudioBeatButtons.Clear();
            view.DanceStudioBeatLabels.Clear();
            for (int beat = 0; beat < 16; beat++)
            {
                ChoreographyMoveDefinition initialMove = moves[beat % moves.Count];
                Button cellBtn = DesktopUiTheme.CreateButton(
                    $"BeatCell_{beat}",
                    gridGo.transform,
                    theme,
                    $"{beat + 1}\n{initialMove.ShortLabel}",
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextPrimary,
                    10f,
                    null,
                    null,
                    false,
                    out TextMeshProUGUI cellLabel);
                cellLabel.alignment = TextAlignmentOptions.Center;
                cellLabel.textWrappingMode = TextWrappingModes.NoWrap;
                view.DanceStudioBeatButtons.Add(cellBtn);
                view.DanceStudioBeatLabels.Add(cellLabel);
            }

            RectTransform footerRow = DesktopUiTheme.CreateRow("FooterRow", rt, 5f, 28f);
            view.DanceStudioPlayButton = DesktopUiTheme.CreateButton("PlayGridBtn", footerRow, theme, "Play Grid", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10.5f, null, 28f, true, out _);
            view.DanceStudioPlayButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.DanceStudioSaveButton = DesktopUiTheme.CreateButton("SaveChoreoBtn", footerRow, theme, "Save .choreo", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 10f, 86f, 28f, true, out _);
            view.DanceStudioMixamoImportButton = DesktopUiTheme.CreateButton("MixamoImportBtn", footerRow, theme, "+ Mixamo .fbx", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 10f, 94f, 28f, true, out _);
            view.DanceStudioExitDanceButton = DesktopUiTheme.CreateButton("ExitDanceBtn", footerRow, theme, "Exit Dance", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 10f, 70f, 28f, true, out _);

            view.DanceStudioModalRoot = rootGo;
            view.DanceStudioModalRect = rt;
        }

        /// <summary>
        /// Builds the Import Calibration Wizard modal for custom VRM seat/eye/grip offsets and render style.
        /// </summary>
        internal static void BuildImportCalibrationModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "ImportCalibrationModal", 404f, 456f, 10f, 6f, out GameObject rootGo);

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 24f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "Title",
                header,
                theme,
                "Import Calibration Wizard",
                13f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ImportCalibCloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            view.ImportCalibSummaryText = DesktopUiTheme.CreateText(
                "SummaryText",
                rt,
                theme,
                "Detected: AnimeToon • Height 1.65m • ARKit52: 0/52",
                10.5f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: true);
            view.ImportCalibSummaryText.gameObject.AddComponent<LayoutElement>().preferredHeight = 30f;

            view.ImportCalibSeatSlider = DesktopUiTheme.CreateLabeledSlider(
                "ImportCalibSeatSlider",
                rt,
                theme,
                "Seat Height (m)",
                AvatarCalibrationProfile.MinSeatHeightOffsetMeters,
                AvatarCalibrationProfile.MaxSeatHeightOffsetMeters,
                0f,
                out view.ImportCalibSeatValueText,
                DesktopUiTheme.AccentCyan);

            view.ImportCalibEyeSlider = DesktopUiTheme.CreateLabeledSlider(
                "ImportCalibEyeSlider",
                rt,
                theme,
                "Eye Level (m)",
                AvatarCalibrationProfile.MinEyeLevelOffsetMeters,
                AvatarCalibrationProfile.MaxEyeLevelOffsetMeters,
                0f,
                out view.ImportCalibEyeValueText,
                DesktopUiTheme.AccentRose);

            view.ImportCalibGripSlider = DesktopUiTheme.CreateLabeledSlider(
                "ImportCalibGripSlider",
                rt,
                theme,
                "Teacup Grip (m)",
                AvatarCalibrationProfile.MinTeacupGripOffsetMeters,
                AvatarCalibrationProfile.MaxTeacupGripOffsetMeters,
                0f,
                out view.ImportCalibGripValueText,
                DesktopUiTheme.AccentEmerald);

            RectTransform styleRow = DesktopUiTheme.CreateRow("StyleRow", rt, 6f, 28f);
            TextMeshProUGUI styleHdr = DesktopUiTheme.CreateText("StyleHdr", styleRow, theme, "Render Style", 11f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            styleHdr.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ImportCalibRenderStyleButton = DesktopUiTheme.CreateButton(
                "ImportCalibStyleBtn",
                styleRow,
                theme,
                "Auto",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan,
                10.5f,
                182f,
                26f,
                true,
                out view.ImportCalibRenderStyleLabel);

            RectTransform voiceRow = DesktopUiTheme.CreateRow("VoiceRow", rt, 6f, 28f);
            view.ImportCalibVoicePresetButton = DesktopUiTheme.CreateButton(
                "ImportCalibVoiceBtn",
                voiceRow,
                theme,
                "Voice: Miyuki Graceful",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary,
                10.5f,
                null,
                26f,
                true,
                out view.ImportCalibVoicePresetLabel);
            view.ImportCalibVoicePresetButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.ImportCalibVoiceTestButton = DesktopUiTheme.CreateButton(
                "ImportCalibVoiceTestBtn",
                voiceRow,
                theme,
                "Voice Test",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald,
                10.5f,
                84f,
                26f,
                true,
                out _);

            var spacer = DesktopUiTheme.CreateRect("Spacer", rt);
            spacer.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            RectTransform actionRow = DesktopUiTheme.CreateRow("ActionRow", rt, 6f, 30f);
            view.ImportCalibAutoDetectButton = DesktopUiTheme.CreateButton(
                "ImportCalibAutoDetectBtn",
                actionRow,
                theme,
                "Auto-Detect",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                10.5f,
                null,
                28f,
                true,
                out _);
            view.ImportCalibAutoDetectButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.VisualLabView = view.VisualLabView ?? new VisualLabUiView();
            view.VisualLabView.ImportCalibRebakeSdfButton = DesktopUiTheme.CreateButton(
                "ImportCalibRebakeSdfBtn",
                actionRow,
                theme,
                "Re-Bake SDF",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald,
                10f,
                84f,
                28f,
                true,
                out _);
            view.ImportCalibResetButton = DesktopUiTheme.CreateButton(
                "ImportCalibResetBtn",
                actionRow,
                theme,
                "Reset",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber,
                10.5f,
                74f,
                28f,
                true,
                out _);
            view.ImportCalibSaveCloseButton = DesktopUiTheme.CreateButton(
                "ImportCalibSaveBtn",
                actionRow,
                theme,
                "Save & Close",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald,
                10.5f,
                108f,
                28f,
                true,
                out _);

            view.ImportCalibrationModalRoot = rootGo;
            view.ImportCalibrationModalRect = rt;
        }
    }
}

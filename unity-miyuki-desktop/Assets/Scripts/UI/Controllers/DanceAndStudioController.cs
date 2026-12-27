using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Studio Dance Mini-Transport bar, external .vrma/.vmd dance imports,
    /// and the Custom Dance Studio 16-beat sequencer + Mixamo FBX converter.
    /// </summary>
    internal sealed class DanceAndStudioController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private ChoreographySequenceDto _danceStudioSequence;
        private string _selectedBrushMoveId = "IdolWave";
        private bool _isGeneratingDance;
        private bool _isImportingMixamoFbx;

        public ActiveDrawer DrawerKind => ActiveDrawer.DanceStudio;
        public GameObject RootObject => _ctx?.View?.DanceStudioModalRoot;

        /// <summary>
        /// Binds Dance Bar, Dance Studio 16-beat sequencer, and DanceController events.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            DesktopUiControllerContext.BindButtonDictionary(view.DanceRoutineButtons, routineId =>
            {
                _ctx.ResetPointerIdle();
                MiyukiDanceController dance = _ctx.Bridge?.DanceController;
                if (dance != null)
                {
                    if (!dance.IsDanceActive)
                    {
                        dance.EnterDanceMode(routineId);
                    }
                    else
                    {
                        dance.SelectBuiltInRoutine(routineId, autoPlayMusic: true);
                    }
                }
                UpdateDanceUiControls();
            });

            view.DanceImportButton?.onClick.AddListener(() => OnImportExternalDanceClickedAsync().SafeFireAndForget(nameof(OnImportExternalDanceClickedAsync)));
            view.DanceStudioOpenButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _ctx.SetActiveDrawer(_ctx.ActiveDrawer == ActiveDrawer.DanceStudio ? ActiveDrawer.None : ActiveDrawer.DanceStudio);
            });
            view.CreativeStudioView?.CoachView?.DanceBarOpenCoachButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _ctx.OnOpenShowdownCoach?.Invoke();
            });
            view.DanceStageButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); OnToggleDanceStageClicked(); });
            view.DanceMvCamButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _ctx.Bridge?.CameraDirector?.ToggleDynamicMvCamera();
                UpdateDanceUiControls();
            });
            view.DanceExitButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _ctx.Bridge?.DanceController?.ExitDanceMode();
                UpdateDanceUiControls();
                _ctx.UpdateWardrobeControls();
            });

            EnsureDanceStudioSequence();
            view.DanceStudioCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            view.DanceStudioBpmDownButton?.onClick.AddListener(() => AdjustDanceStudioBpm(-5f));
            view.DanceStudioBpmUpButton?.onClick.AddListener(() => AdjustDanceStudioBpm(5f));
            view.DanceStudioGenerateButton?.onClick.AddListener(() => OnGenerateDanceFromPromptClickedAsync().SafeFireAndForget(nameof(OnGenerateDanceFromPromptClickedAsync)));
            view.DanceStudioPromptInput?.onSubmit.AddListener(_ => OnGenerateDanceFromPromptClickedAsync().SafeFireAndForget(nameof(OnGenerateDanceFromPromptClickedAsync)));
            view.DanceStudioPlayButton?.onClick.AddListener(OnPlayDanceStudioGridClicked);
            view.DanceStudioSaveButton?.onClick.AddListener(OnSaveDanceStudioChoreoClicked);
            view.DanceStudioMixamoImportButton?.onClick.AddListener(() => OnImportMixamoFbxClickedAsync().SafeFireAndForget(nameof(OnImportMixamoFbxClickedAsync)));
            view.DanceStudioExitDanceButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _ctx.Bridge?.DanceController?.ExitDanceMode();
                _ctx.SetActiveDrawer(ActiveDrawer.None);
                UpdateDanceUiControls();
                _ctx.UpdateWardrobeControls();
            });

            DesktopUiControllerContext.BindButtonDictionary(view.DanceStudioBrushButtons, moveId =>
            {
                _ctx.ResetPointerIdle();
                _selectedBrushMoveId = ChoreographyMoveCatalog.GetByIdOrDefault(moveId).Id;
                ChoreographyMoveDefinition def = ChoreographyMoveCatalog.GetByIdOrDefault(_selectedBrushMoveId);
                if (view.DanceStudioStatusText != null)
                {
                    view.DanceStudioStatusText.text = $"Brush: {def.DisplayName} — tap any beat cell to paint.";
                }
                SyncDanceStudioControls();
            });

            for (int i = 0; i < view.DanceStudioBeatButtons.Count; i++)
            {
                int beatIdx = i;
                view.DanceStudioBeatButtons[i].onClick.AddListener(() => OnDanceStudioBeatCellClicked(beatIdx));
            }

            if (_ctx.Bridge?.DanceController != null)
            {
                _ctx.Bridge.DanceController.OnChoreographyBeatChanged += HandleChoreographyBeatChanged;
                _ctx.Bridge.DanceController.OnRoutineChanged += HandleDanceRoutineChanged;
            }
        }

        public void OnActivated()
        {
            if (_ctx?.Bridge?.DanceController != null &&
                _ctx.Bridge.DanceController.ActiveKind == DanceRoutineKind.CustomChoreography &&
                _ctx.Bridge.DanceController.ActiveChoreography != null)
            {
                _danceStudioSequence = _ctx.Bridge.DanceController.ActiveChoreography.Clone();
            }
            SyncDanceStudioControls();
            _ctx?.View?.DanceStudioModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState()
        {
            UpdateDanceUiControls();
            SyncDanceStudioControls();
        }

        public void Tick(float dt) { }

        public void Dispose()
        {
            if (_ctx?.Bridge?.DanceController != null)
            {
                _ctx.Bridge.DanceController.OnChoreographyBeatChanged -= HandleChoreographyBeatChanged;
                _ctx.Bridge.DanceController.OnRoutineChanged -= HandleDanceRoutineChanged;
            }
        }

        public void OnToggleDanceModeClicked()
        {
            if (_ctx?.Bridge?.DanceController == null) return;
            if (_ctx.Bridge.DanceController.IsDanceActive)
            {
                _ctx.Bridge.DanceController.ExitDanceMode();
            }
            else
            {
                _ctx.Bridge.DanceController.RefreshExternalDances();
                _ctx.Bridge.DanceController.EnterDanceMode();
                if (_ctx.ActiveDrawer == ActiveDrawer.Wardrobe)
                {
                    _ctx.SetActiveDrawer(ActiveDrawer.None);
                }
            }
            UpdateDanceUiControls();
            _ctx.UpdateWardrobeControls();
        }

        public void OnToggleDanceStageClicked()
        {
            if (_ctx?.Bridge?.DanceController == null) return;
            _ctx.Bridge.DanceController.ToggleStageMode();
            if (_danceStudioSequence != null)
            {
                _danceStudioSequence.stageMode = _ctx.Bridge.DanceController.ActiveStageMode == DanceStageMode.CrystalHoloStage
                    ? "CrystalHoloStage"
                    : "CozyRoomOpenFloor";
            }
            UpdateDanceUiControls();
            _ctx.UpdateWardrobeControls();
        }

        public async Task OnImportExternalDanceClickedAsync()
        {
            _ctx.ResetPointerIdle();
            if (_ctx.IsShutdown || _ctx.WindowAdapter == null || _ctx.Bridge?.DanceController == null) return;
            string path = _ctx.WindowAdapter.OpenFileDialog(
                "Load Dance Motion (.vrma / .vmd)",
                "Dance Motions (*.vrma;*.vmd)|*.vrma;*.vmd|VRM Animation (*.vrma)|*.vrma|MMD Motion (*.vmd)|*.vmd|All Files (*.*)|*.*",
                "vrma");
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                bool ok = await _ctx.Bridge.DanceController.LoadExternalDanceFileAsync(path, enterDanceIfInactive: true, externalToken: _ctx.ShutdownToken);
                if (_ctx.IsShutdown || _ctx.View == null) return;
                string fileLabel = Path.GetFileName(path);
                if (ok)
                {
                    if (_ctx.View.DanceStudioStatusText != null) _ctx.View.DanceStudioStatusText.text = $"Loaded dance: {fileLabel}";
                    UpdateDanceUiControls();
                    _ctx.UpdateWardrobeControls();
                }
                else
                {
                    Debug.LogWarning($"[DesktopCompanionUi] Failed to import dance file '{path}'.");
                    if (_ctx.View.DanceStudioStatusText != null) _ctx.View.DanceStudioStatusText.text = $"Failed to load dance: {fileLabel}";
                    _ctx.ShowSpeechBubble($"I couldn't load '{fileLabel}' as a dance motion.", "sad", "Think", true);
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown)
                {
                    Debug.LogWarning($"[DesktopCompanionUi] External dance import failed for '{path}': {ex.Message}");
                    if (_ctx.View != null)
                    {
                        if (_ctx.View.DanceStudioStatusText != null) _ctx.View.DanceStudioStatusText.text = $"Dance import error: {ex.Message}";
                        _ctx.ShowSpeechBubble($"Dance import failed: {ex.Message}", "sad", "Think", true);
                    }
                }
            }
        }

        public void UpdateDanceUiControls()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            var dc = _ctx.Bridge?.DanceController;
            bool danceActive = dc != null && dc.IsDanceActive;
            bool isStudio = _ctx.WindowController == null || _ctx.WindowController.CurrentMode == DesktopWindowMode.Studio;

            if (view.StudioDanceBarRoot != null) view.StudioDanceBarRoot.SetActive(danceActive && isStudio);
            view.SyncStudioBottomOverlaysLayout();

            Image dockDanceImg = view.DockDanceButton != null ? view.DockDanceButton.GetComponent<Image>() : null;
            if (dockDanceImg != null) dockDanceImg.color = danceActive ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;

            DesktopUiControllerContext.HighlightButtonDictionary(view.DanceRoutineButtons, dc != null ? dc.ActiveRoutineId : string.Empty);

            DanceStageMode stage = dc != null ? dc.ActiveStageMode : DanceStageMode.CozyRoomOpenFloor;
            bool isHolo = stage == DanceStageMode.CrystalHoloStage;
            if (view.DanceStageLabel != null) view.DanceStageLabel.text = isHolo ? "Stage: Holo" : "Stage: Open";
            if (view.PlaylistDanceStageLabel != null) view.PlaylistDanceStageLabel.text = isHolo ? "Stage: Holo" : "Stage: Open";
            if (view.PlaylistDanceLabel != null) view.PlaylistDanceLabel.text = danceActive ? "Stop Dance" : "Dance Mode";

            bool mvOn = _ctx.Bridge?.CameraDirector == null || _ctx.Bridge.CameraDirector.DynamicMvCameraEnabled;
            if (view.DanceMvCamLabel != null) view.DanceMvCamLabel.text = mvOn ? "MV Cam: On" : "MV Cam: Off";
            Image mvImg = view.DanceMvCamButton != null ? view.DanceMvCamButton.GetComponent<Image>() : null;
            if (mvImg != null) mvImg.color = mvOn ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;

            _ctx.UpdateStudioPillDockHighlights();
        }

        private ChoreographySequenceDto EnsureDanceStudioSequence()
        {
            if (_danceStudioSequence == null)
            {
                if (_ctx?.Bridge?.DanceController?.ActiveChoreography != null)
                {
                    _danceStudioSequence = ChoreographySequenceSerializer.Sanitize(_ctx.Bridge.DanceController.ActiveChoreography);
                }
                else
                {
                    _danceStudioSequence = BuildDefaultDanceStudioSequence();
                }
            }

            _danceStudioSequence = ChoreographySequenceSerializer.Sanitize(_danceStudioSequence);
            return _danceStudioSequence;
        }

        private static ChoreographySequenceDto BuildDefaultDanceStudioSequence()
        {
            string[] pattern =
            {
                "IdolWave", "PopBounce", "StarSpin", "CrystalPose",
                "IdolWave", "StepTouch", "ArmGroove", "CrystalPose",
                "MellowSway", "GentleTurn", "PopBounce", "StarSpin",
                "IdolWave", "ArmGroove", "CrystalPose", "HeartFinale"
            };
            var slots = new List<ChoreographyBeatSlot>(16);
            for (int i = 0; i < 16; i++)
            {
                ChoreographyMoveDefinition def = ChoreographyMoveCatalog.GetByIdOrDefault(pattern[i]);
                slots.Add(new ChoreographyBeatSlot
                {
                    beatIndex = i,
                    moveId = def.Id,
                    expression = def.DefaultExpression,
                    cameraCue = (i == 15) ? "Close" : "Auto",
                    energyScale = def.DefaultEnergyScale
                });
            }

            return new ChoreographySequenceDto
            {
                schemaVersion = 1,
                id = "studio_default_16",
                title = "Studio 16-Beat Groove",
                bpm = 120f,
                totalBeats = 16,
                stageMode = "CozyRoomOpenFloor",
                promptSummary = "Studio beat-grid choreography",
                slots = slots
            };
        }

        private void AdjustDanceStudioBpm(float delta)
        {
            _ctx.ResetPointerIdle();
            ChoreographySequenceDto seq = EnsureDanceStudioSequence();
            seq.bpm = TextToDanceService.ClampBpm(seq.bpm + delta);
            if (_ctx.Bridge?.DanceController != null &&
                _ctx.Bridge.DanceController.IsDanceActive &&
                _ctx.Bridge.DanceController.ActiveKind == DanceRoutineKind.CustomChoreography)
            {
                _ctx.Bridge.DanceController.PlayCustomChoreography(seq, autoPlayMusic: true);
            }
            SyncDanceStudioControls();
        }

        private void OnDanceStudioBeatCellClicked(int beatIdx)
        {
            _ctx.ResetPointerIdle();
            ChoreographySequenceDto seq = EnsureDanceStudioSequence();
            if (beatIdx < 0 || beatIdx >= seq.slots.Count) return;

            ChoreographyMoveDefinition brush = ChoreographyMoveCatalog.GetByIdOrDefault(_selectedBrushMoveId);
            seq.slots[beatIdx].moveId = brush.Id;
            seq.slots[beatIdx].expression = brush.DefaultExpression;
            seq.slots[beatIdx].energyScale = brush.DefaultEnergyScale;

            if (_ctx.View?.DanceStudioStatusText != null)
            {
                _ctx.View.DanceStudioStatusText.text = $"Beat {beatIdx + 1} -> {brush.DisplayName}";
            }

            if (_ctx.Bridge?.DanceController != null &&
                _ctx.Bridge.DanceController.IsDanceActive &&
                _ctx.Bridge.DanceController.ActiveKind == DanceRoutineKind.CustomChoreography)
            {
                _ctx.Bridge.DanceController.PlayCustomChoreography(seq, autoPlayMusic: false);
            }
            SyncDanceStudioControls();
        }

        private async Task OnGenerateDanceFromPromptClickedAsync()
        {
            _ctx.ResetPointerIdle();
            if (_ctx.IsShutdown || _isGeneratingDance || _ctx.View == null) return;
            _isGeneratingDance = true;

            ChoreographySequenceDto current = EnsureDanceStudioSequence();
            string prompt = _ctx.View.DanceStudioPromptInput != null ? _ctx.View.DanceStudioPromptInput.text : string.Empty;
            if (_ctx.View.DanceStudioStatusText != null)
            {
                _ctx.View.DanceStudioStatusText.text = "Generating 16-beat choreography...";
            }

            try
            {
                ChoreographySequenceDto generated;
                string sourceNote;
                if (_ctx.TextToDanceService != null)
                {
                    generated = await _ctx.TextToDanceService.GenerateFromPromptAsync(prompt, current.bpm, 16, _ctx.ShutdownToken);
                    sourceNote = _ctx.TextToDanceService.LastGenerationUsedLlm ? "LLM" : "Preset AI";
                }
                else
                {
                    generated = new TextToDanceService().BuildDeterministicChoreographyFromPrompt(prompt, current.bpm, 16);
                    sourceNote = "Preset AI";
                }

                if (_ctx.IsShutdown || _ctx.View == null) return;
                _danceStudioSequence = generated;
                _ctx.Bridge?.DanceController?.PlayCustomChoreography(_danceStudioSequence, autoPlayMusic: true);
                if (_ctx.View.DanceStudioStatusText != null)
                {
                    _ctx.View.DanceStudioStatusText.text = $"Playing ({sourceNote}): {_danceStudioSequence.title} @ {Mathf.RoundToInt(_danceStudioSequence.bpm)} BPM";
                }
                UpdateDanceUiControls();
                SyncDanceStudioControls();
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && _ctx.View?.DanceStudioStatusText != null)
                {
                    _ctx.View.DanceStudioStatusText.text = $"Generate failed: {ex.Message}";
                }
            }
            finally
            {
                _isGeneratingDance = false;
            }
        }

        private void OnPlayDanceStudioGridClicked()
        {
            _ctx.ResetPointerIdle();
            ChoreographySequenceDto seq = EnsureDanceStudioSequence();
            _ctx.Bridge?.DanceController?.PlayCustomChoreography(seq, autoPlayMusic: true);
            if (_ctx.View?.DanceStudioStatusText != null)
            {
                _ctx.View.DanceStudioStatusText.text = $"Playing: {seq.title} ({Mathf.RoundToInt(seq.bpm)} BPM)";
            }
            UpdateDanceUiControls();
            SyncDanceStudioControls();
        }

        private void OnSaveDanceStudioChoreoClicked()
        {
            _ctx.ResetPointerIdle();
            ChoreographySequenceDto seq = EnsureDanceStudioSequence();
            string path = _ctx.TextToDanceService != null
                ? _ctx.TextToDanceService.SaveChoreography(seq)
                : new TextToDanceService().SaveChoreography(seq);
            _ctx.Bridge?.DanceController?.RefreshExternalDances();
            if (_ctx.View?.DanceStudioStatusText != null)
            {
                _ctx.View.DanceStudioStatusText.text = $"Saved {Path.GetFileName(path)}";
            }
        }

        private async Task OnImportMixamoFbxClickedAsync()
        {
            _ctx.ResetPointerIdle();
            if (_ctx.IsShutdown || _isImportingMixamoFbx || _ctx.WindowAdapter == null) return;

            string fbxPath = _ctx.WindowAdapter.OpenFileDialog(
                "Import Mixamo Motion (.fbx)",
                "Mixamo FBX (*.fbx)|*.fbx|All Files (*.*)|*.*",
                "fbx");
            if (string.IsNullOrWhiteSpace(fbxPath)) return;

            _isImportingMixamoFbx = true;
            if (_ctx.View?.DanceStudioStatusText != null)
            {
                _ctx.View.DanceStudioStatusText.text = $"Converting {Path.GetFileName(fbxPath)} via Blender 5.3...";
            }

            try
            {
                MixamoFbxImportService svc = _ctx.MixamoFbxImportService ?? new MixamoFbxImportService(_ctx.Bridge?.DanceController);
                MixamoFbxImportResult result = await svc.ImportMixamoFbxAsync(fbxPath, _ctx.ShutdownToken);
                if (_ctx.IsShutdown || _ctx.View == null) return;

                if (result.Success)
                {
                    if (_ctx.View.DanceStudioStatusText != null)
                    {
                        _ctx.View.DanceStudioStatusText.text = $"Loaded Mixamo: {Path.GetFileName(result.OutputVrmaPath)}";
                    }
                    UpdateDanceUiControls();
                    _ctx.UpdateWardrobeControls();
                }
                else if (_ctx.View.DanceStudioStatusText != null)
                {
                    _ctx.View.DanceStudioStatusText.text = result.ErrorMessage;
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && _ctx.View?.DanceStudioStatusText != null)
                {
                    _ctx.View.DanceStudioStatusText.text = $"Mixamo import error: {ex.Message}";
                }
            }
            finally
            {
                _isImportingMixamoFbx = false;
            }
        }

        private void HandleDanceRoutineChanged(string _)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            var dc = _ctx.Bridge?.DanceController;
            if (dc != null &&
                dc.ActiveKind == DanceRoutineKind.CustomChoreography &&
                dc.ActiveChoreography != null)
            {
                _danceStudioSequence = dc.ActiveChoreography.Clone();
            }
            UpdateDanceUiControls();
            if (_ctx.View.DanceStudioModalRoot != null && _ctx.View.DanceStudioModalRoot.activeSelf)
            {
                SyncDanceStudioControls();
            }
        }

        private void HandleChoreographyBeatChanged(int beatIndex)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            if (_ctx.View.DanceStudioModalRoot != null && _ctx.View.DanceStudioModalRoot.activeSelf)
            {
                SyncDanceStudioControls();
            }
        }

        private void SyncDanceStudioControls()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            ChoreographySequenceDto seq = EnsureDanceStudioSequence();

            if (view.DanceStudioBpmLabel != null) view.DanceStudioBpmLabel.text = $"{Mathf.RoundToInt(seq.bpm)} BPM";
            DesktopUiControllerContext.HighlightButtonDictionary(view.DanceStudioBrushButtons, _selectedBrushMoveId);

            var dc = _ctx.Bridge?.DanceController;
            bool playingCustom = dc != null && dc.IsDanceActive && dc.ActiveKind == DanceRoutineKind.CustomChoreography;
            int activeBeat = playingCustom ? dc.ActiveChoreographyBeatIndex : -1;

            int cellCount = Math.Min(view.DanceStudioBeatButtons.Count, view.DanceStudioBeatLabels.Count);
            for (int i = 0; i < cellCount; i++)
            {
                ChoreographyBeatSlot slot = i < seq.slots.Count ? seq.slots[i] : null;
                ChoreographyMoveDefinition def = ChoreographyMoveCatalog.GetByIdOrDefault(slot != null ? slot.moveId : "IdolWave");
                bool isPlayhead = playingCustom && i == activeBeat;

                TextMeshProUGUI label = view.DanceStudioBeatLabels[i];
                if (label != null)
                {
                    label.text = isPlayhead ? $"> {i + 1} <\n{def.ShortLabel}" : $"{i + 1}\n{def.ShortLabel}";
                    label.color = isPlayhead
                        ? DesktopUiTheme.AccentCyan
                        : (ColorUtility.TryParseHtmlString(def.ColorHex, out Color tint) ? tint : DesktopUiTheme.TextPrimary);
                }

                Image cellBg = view.DanceStudioBeatButtons[i] != null ? view.DanceStudioBeatButtons[i].GetComponent<Image>() : null;
                if (cellBg != null)
                {
                    if (isPlayhead) cellBg.color = DesktopUiTheme.ButtonActiveBg;
                    else if (ColorUtility.TryParseHtmlString(def.ColorHex, out Color catTint)) cellBg.color = Color.Lerp(DesktopUiTheme.ButtonBg, catTint, 0.14f);
                    else cellBg.color = DesktopUiTheme.ButtonBg;
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Frosted-Glass Creative Studio Modal (AI MV Director, Webcam &amp; Practice,
    /// 4K Photo &amp; Encrypted Diary), StudioCreativePill, LIVE Webcam badge, and 4-3-2-1-GO! banner.
    /// </summary>
    internal sealed class CreativeStudioController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private CreativeMvTimelineSection _mvSection;
        private CreativePhotoDiarySection _photoSection;
        private CreativeBroadcastModPackSection _broadcastSection;
        private CreativeChoreographyCoachSection _coachSection;
        private readonly List<Action> _busUnsubs = new List<Action>(4);
        private int _activeTab;
        private bool _isRecording;
        private bool _isTogglingWebcam;

        public ActiveDrawer DrawerKind => ActiveDrawer.CreativeStudio;
        public GameObject RootObject => _ctx?.View?.CreativeStudioView?.Root;

        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            _mvSection = new CreativeMvTimelineSection(_ctx);
            _photoSection = new CreativePhotoDiarySection(_ctx);
            _broadcastSection = new CreativeBroadcastModPackSection(_ctx);
            _coachSection = new CreativeChoreographyCoachSection(_ctx);
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            if (v == null) return;

            v.CloseButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.SetActiveDrawer(ActiveDrawer.None); });
            v.PillButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.ToggleDrawer(ActiveDrawer.CreativeStudio); });
            v.WebcamLiveStopButton?.onClick.AddListener(OnStopWebcamClicked);

            v.TabMvButton?.onClick.AddListener(() => SelectTab(0));
            v.TabWebcamButton?.onClick.AddListener(() => SelectTab(1));
            v.TabPhotoButton?.onClick.AddListener(() => SelectTab(2));
            _ctx.View?.Release30DView?.TabBroadcastButton?.onClick.AddListener(() => SelectTab(3));

            // Tab 0 — AI MV Director & U16 Non-Linear Timeline 2.0
            _mvSection.Bind(v);

            // Tab 1 — Webcam, Practice & C7 Showdown Coach
            _coachSection.Bind(v);
            v.WebcamMirrorToggleButton?.onClick.AddListener(() => OnToggleWebcamMirrorClickedAsync().SafeFireAndForget(nameof(OnToggleWebcamMirrorClickedAsync)));
            v.WebcamFlipToggleButton?.onClick.AddListener(OnToggleMirrorFlipClicked);
            v.PracticeStartButton?.onClick.AddListener(OnTogglePracticeClicked);
            v.PracticeTempoMinusButton?.onClick.AddListener(() => AdjustPracticeTempo(-0.10f));
            v.PracticeTempoPlusButton?.onClick.AddListener(() => AdjustPracticeTempo(0.10f));
            v.PracticeSetAButton?.onClick.AddListener(OnSetLoopAClicked);
            v.PracticeSetBButton?.onClick.AddListener(OnSetLoopBClicked);
            v.PracticeClearAbButton?.onClick.AddListener(OnClearAbLoopClicked);
            v.RecordVrmaButton?.onClick.AddListener(() => OnToggleRecordVrmaClickedAsync().SafeFireAndForget(nameof(OnToggleRecordVrmaClickedAsync)));
            v.StageDuetManifestButton?.onClick.AddListener(() => OnStageDuetManifestClickedAsync().SafeFireAndForget(nameof(OnStageDuetManifestClickedAsync)));

            // Tab 2 — Photo Mode & Diary
            _photoSection.Bind(v);

            // Tab 3 — OBS Virtual Camera & Creator Mod Packs
            _broadcastSection.Bind(_ctx.View?.Release30DView);

            if (_ctx.EventBus != null)
            {
                Action<PhotoDiaryUpdatedEvent> onDiary = _ =>
                {
                    if (_ctx != null && !_ctx.IsShutdown) _photoSection?.SyncPhotoControls(rebuildDiary: true);
                };
                Action<CreativeStudioStateChangedEvent> onState = _ =>
                {
                    if (_ctx != null && !_ctx.IsShutdown) SyncFromState();
                };
                Action<PhotoWallStateUpdatedEvent> onPhotoWall = _ =>
                {
                    if (_ctx != null && !_ctx.IsShutdown)
                    {
                        bool photoTabVisible = _ctx.ActiveDrawer == ActiveDrawer.CreativeStudio && _activeTab == 2;
                        _photoSection?.SyncPhotoControls(rebuildDiary: photoTabVisible);
                    }
                };
                _ctx.EventBus.Subscribe(onDiary);
                _ctx.EventBus.Subscribe(onState);
                _ctx.EventBus.Subscribe(onPhotoWall);
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onDiary));
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onState));
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onPhotoWall));
            }
        }

        public void OnActivated()
        {
            SyncFromState();
            _photoSection?.SyncPhotoControls(rebuildDiary: true);
            _ctx?.View?.CreativeStudioView?.Root?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState()
        {
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            if (v == null || _ctx == null) return;

            _mvSection?.SyncMvTab(v);
            SyncWebcamAndPracticeTab(v);
            _coachSection?.SyncControls(v);
            _photoSection?.SyncPhotoControls(rebuildDiary: false);
            _broadcastSection?.SyncAll(rebuildPacks: false);
            _ctx.UpdateStudioPillDockHighlights();
        }

        public void Tick(float dt)
        {
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            if (v == null || _ctx == null) return;

            if (v.PhotoToolbarRoot != null)
            {
                bool frozen = _ctx.PhotoModeDiaryService != null && _ctx.PhotoModeDiaryService.IsPoseFrozen;
                bool showBar = frozen || (_ctx.ActiveDrawer == ActiveDrawer.CreativeStudio && v.TabPhotoBody != null && v.TabPhotoBody.activeSelf && (_photoSection == null || !_photoSection.IsShowingScrapbookMode));
                if (v.PhotoToolbarRoot.activeSelf != showBar) v.PhotoToolbarRoot.SetActive(showBar);
            }
            _ctx.View?.SyncStudioBottomOverlaysLayout();

            if (_activeTab == 0 && _ctx.ActiveDrawer == ActiveDrawer.CreativeStudio &&
                _ctx.MusicVideoDirectorService != null &&
                _ctx.MusicVideoDirectorService.IsDirectorActive &&
                !_ctx.MusicVideoDirectorService.IsExporting)
            {
                _mvSection?.SyncMvLiveStatusIfChanged(v, _ctx.MusicVideoDirectorService);
            }

            if (_activeTab == 3 && _ctx.ActiveDrawer == ActiveDrawer.CreativeStudio)
            {
                if (_ctx.VirtualCameraService != null && _ctx.VirtualCameraService.IsRunning)
                {
                    _broadcastSection?.SyncVirtualCameraControls();
                }
                _broadcastSection?.SyncAudioStemControlsThrottled(dt);
            }

            _coachSection?.Tick(v);
            WebcamPoseMirrorService wm = _ctx.WebcamPoseMirrorService;
            if (wm == null) return;

            if (_activeTab == 1 && _ctx.ActiveDrawer == ActiveDrawer.CreativeStudio && wm.IsMirrorEnabled)
            {
                SyncWebcamU5Telemetry(v, wm);
            }

            DancePracticeState ps = wm.PracticeState;
            bool showCountIn = ps.IsActive && !string.IsNullOrEmpty(ps.CountInLabel);
            if (v.CountInBannerRoot != null && v.CountInBannerRoot.activeSelf != showCountIn)
            {
                v.CountInBannerRoot.SetActive(showCountIn);
            }
            if (showCountIn && v.CountInLabel != null && !string.Equals(v.CountInLabel.text, ps.CountInLabel, StringComparison.Ordinal))
            {
                v.CountInLabel.text = ps.CountInLabel;
                v.CountInLabel.color = string.Equals(ps.CountInLabel, "GO!", StringComparison.Ordinal)
                    ? DesktopUiTheme.AccentEmerald
                    : DesktopUiTheme.AccentAmber;
            }
        }

        public void SelectTab(int tabIndex)
        {
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            Release30DUiView r30d = _ctx?.View?.Release30DView;
            if (v == null) return;
            _activeTab = Math.Clamp(tabIndex, 0, 3);

            if (v.TabMvBody != null) v.TabMvBody.SetActive(_activeTab == 0);
            if (v.TabWebcamBody != null) v.TabWebcamBody.SetActive(_activeTab == 1);
            if (v.TabPhotoBody != null) v.TabPhotoBody.SetActive(_activeTab == 2);
            if (r30d?.TabBroadcastBody != null) r30d.TabBroadcastBody.SetActive(_activeTab == 3);
            SetButtonHighlight(v.TabMvButton, _activeTab == 0, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            SetButtonHighlight(v.TabWebcamButton, _activeTab == 1, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            SetButtonHighlight(v.TabPhotoButton, _activeTab == 2, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            SetButtonHighlight(r30d?.TabBroadcastButton, _activeTab == 3, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);

            SyncFromState();
            if (_activeTab == 2) _photoSection?.SyncPhotoControls(rebuildDiary: true);
            else if (_activeTab == 3) _broadcastSection?.OnTabActivated();
        }

        public void OpenShowdownCoachTab() { SelectTab(1); _coachSection?.SetCoachModeVisible(true); }

        public void Dispose()
        {
            for (int i = 0; i < _busUnsubs.Count; i++) _busUnsubs[i]?.Invoke();
            _busUnsubs.Clear();
            _coachSection?.Dispose(); _coachSection = null;
            _broadcastSection?.Dispose();
            _broadcastSection = null;
            _photoSection?.Dispose();
            _photoSection = null;
            _mvSection?.Dispose();
            _mvSection = null;
        }

        private void SyncWebcamAndPracticeTab(CreativeStudioModalView v)
        {
            _coachSection?.Tick(v);
            WebcamPoseMirrorService wm = _ctx.WebcamPoseMirrorService;
            if (wm == null) return;

            if (_activeTab == 1 && _ctx.ActiveDrawer == ActiveDrawer.CreativeStudio && wm.IsMirrorEnabled)
            {
                SyncWebcamU5Telemetry(v, wm);
            }

            bool streaming = wm.IsMirrorEnabled;
            if (v.WebcamLiveBadgeRoot != null) v.WebcamLiveBadgeRoot.SetActive(streaming);
            if (v.WebcamMirrorToggleLabel != null) v.WebcamMirrorToggleLabel.text = streaming ? "Stop Webcam Mirror" : "Start Webcam Mirror";
            SetButtonHighlight(v.WebcamMirrorToggleButton, streaming, DesktopUiTheme.AccentDanger, DesktopUiTheme.AccentEmerald);

            if (v.WebcamFlipToggleLabel != null) v.WebcamFlipToggleLabel.text = wm.MirrorFlip ? "Flip: On" : "Flip: Off";
            SetButtonHighlight(v.WebcamFlipToggleButton, wm.MirrorFlip, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextMuted);

            DancePracticeState ps = wm.PracticeState;
            if (v.PracticeStartLabel != null) v.PracticeStartLabel.text = ps.IsActive ? "Stop Practice Mode" : "Start 4-Beat Count-In Practice";
            SetButtonHighlight(v.PracticeStartButton, ps.IsActive, DesktopUiTheme.AccentDanger, DesktopUiTheme.AccentCyan);
            if (v.PracticeTempoValueText != null) v.PracticeTempoValueText.text = $"{ps.TempoScale.ToString("0.00", CultureInfo.InvariantCulture)}x";
            if (v.PracticeAbStatusText != null)
            {
                v.PracticeAbStatusText.text = ps.HasAbLoop
                    ? $"A-B Loop: {ps.LoopStartSec:0.0}s -> {ps.LoopEndSec:0.0}s"
                    : "A-B Loop: Off";
            }
            if (v.RecordVrmaLabel != null) v.RecordVrmaLabel.text = _isRecording ? "Stop & Solve .vrma" : "Record -> .vrma Take";
            SyncWebcamU5Telemetry(v, wm);
        }

        private static void SyncWebcamU5Telemetry(CreativeStudioModalView v, WebcamPoseMirrorService wm)
        {
            if (v?.WebcamU5TelemetryText == null || wm == null) return;
            WebcamMirrorState ms = wm.MirrorState;
            string slotTag = ms.VramBurstLeaseActive ? "Slot-3 Active" : "Slot-3 Idle";
            string stanceTag = (ms.LeftFootStance || ms.RightFootStance)
                ? $"Stance:{(ms.LeftFootStance ? "L" : "-")}{(ms.RightFootStance ? "R" : "-")}"
                : "Air";
            v.WebcamU5TelemetryText.text = ms.IsStreaming
                ? $"U5 Live • {ms.ActiveBoneCount}B ({ms.ActiveFingerBoneCount}F) • {ms.ActiveArkit52Count} ARKit • {stanceTag} • {slotTag}"
                : $"U5 Mocap 2.0 • 47 Bones (30 Fingers) • 52 ARKit • {slotTag}";
        }

        private async Task OnToggleWebcamMirrorClickedAsync()
        {
            if (_isTogglingWebcam) return;
            WebcamPoseMirrorService wm = _ctx?.WebcamPoseMirrorService;
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            if (wm == null || v == null || _ctx.IsShutdown) return;
            _ctx.ResetPointerIdle();

            if (wm.IsMirrorEnabled)
            {
                wm.StopMirror();
                if (v.WebcamStatusText != null)
                {
                    v.WebcamStatusText.text = string.IsNullOrEmpty(wm.MirrorState.LastError)
                        ? "Webcam mirror stopped."
                        : wm.MirrorState.LastError;
                }
                SyncFromState();
                return;
            }

            _isTogglingWebcam = true;
            try
            {
                if (v.WebcamStatusText != null)
                {
                    v.WebcamStatusText.text = "Acquiring Slot-3 VRAM burst & starting 30-Finger + ARKit-52 mirror...";
                }
                await wm.StartMirrorAsync("0", 30, ct: _ctx.ShutdownToken);
                if (_ctx.IsShutdown || _ctx.View == null) return;
                if (v.WebcamStatusText != null)
                {
                    v.WebcamStatusText.text = wm.IsMirrorEnabled
                        ? "Streaming live pose via loopback UDP (zero disk frames)."
                        : (string.IsNullOrEmpty(wm.MirrorState.LastError) ? "Webcam mirror stopped." : wm.MirrorState.LastError);
                }
                SyncFromState();
            }
            finally
            {
                _isTogglingWebcam = false;
            }
        }

        private void OnStopWebcamClicked()
        {
            _ctx?.ResetPointerIdle();
            _ctx?.WebcamPoseMirrorService?.StopMirror();
            SyncFromState();
        }

        private void OnToggleMirrorFlipClicked()
        {
            WebcamPoseMirrorService wm = _ctx?.WebcamPoseMirrorService;
            if (wm == null) return;
            _ctx.ResetPointerIdle();
            wm.MirrorFlip = !wm.MirrorFlip;
            SyncFromState();
        }

        private void OnTogglePracticeClicked()
        {
            WebcamPoseMirrorService wm = _ctx?.WebcamPoseMirrorService;
            if (wm == null) return;
            _ctx.ResetPointerIdle();
            if (wm.PracticeState.IsActive) wm.StopPractice();
            else
            {
                float? loopStart = wm.PracticeState.HasAbLoop ? wm.PracticeState.LoopStartSec : (float?)null;
                float? loopEnd = wm.PracticeState.HasAbLoop ? wm.PracticeState.LoopEndSec : (float?)null;
                wm.StartPractice(tempoScale: wm.PracticeState.TempoScale, loopStartSec: loopStart, loopEndSec: loopEnd);
            }
            SyncFromState();
        }

        private void AdjustPracticeTempo(float delta)
        {
            WebcamPoseMirrorService wm = _ctx?.WebcamPoseMirrorService;
            if (wm == null) return;
            _ctx.ResetPointerIdle();
            wm.SetPracticeTempo(wm.PracticeState.TempoScale + delta);
            SyncWebcamAndPracticeTab(_ctx.View?.CreativeStudioView);
        }

        private void OnSetLoopAClicked()
        {
            WebcamPoseMirrorService wm = _ctx?.WebcamPoseMirrorService;
            if (wm == null) return;
            _ctx.ResetPointerIdle();
            float cur = _ctx.Bridge?.DanceController != null ? _ctx.Bridge.DanceController.TrackElapsedSeconds : 0f;
            float end = wm.PracticeState.HasAbLoop ? Math.Max(cur + 1f, wm.PracticeState.LoopEndSec) : cur + 4f;
            wm.SetAbLoop(cur, end);
            SyncWebcamAndPracticeTab(_ctx.View?.CreativeStudioView);
        }

        private void OnSetLoopBClicked()
        {
            WebcamPoseMirrorService wm = _ctx?.WebcamPoseMirrorService;
            if (wm == null) return;
            _ctx.ResetPointerIdle();
            float cur = _ctx.Bridge?.DanceController != null ? _ctx.Bridge.DanceController.TrackElapsedSeconds : 4f;
            float start = wm.PracticeState.HasAbLoop ? Math.Min(wm.PracticeState.LoopStartSec, Math.Max(0f, cur - 0.5f)) : 0f;
            wm.SetAbLoop(start, Math.Max(start + 0.5f, cur));
            SyncWebcamAndPracticeTab(_ctx.View?.CreativeStudioView);
        }

        private void OnClearAbLoopClicked()
        {
            _ctx?.ResetPointerIdle();
            _ctx?.WebcamPoseMirrorService?.ClearAbLoop();
            SyncWebcamAndPracticeTab(_ctx.View?.CreativeStudioView);
        }

        private async Task OnToggleRecordVrmaClickedAsync()
        {
            WebcamPoseMirrorService wm = _ctx?.WebcamPoseMirrorService;
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            if (wm == null || v == null || _ctx.IsShutdown) return;
            _ctx.ResetPointerIdle();

            if (!_isRecording)
            {
                _isRecording = wm.StartRecording("0", 30);
                if (v.WebcamStatusText != null)
                {
                    v.WebcamStatusText.text = _isRecording
                        ? "Recording pose NPZ in memory-safe stream... click again to solve & retarget .vrma."
                        : $"Could not start recording: {wm.MirrorState.LastError}";
                }
                SyncWebcamAndPracticeTab(v);
                return;
            }

            _isRecording = false;
            if (v.WebcamStatusText != null) v.WebcamStatusText.text = "Solving RTMW3D & retargeting to .vrma...";
            SyncWebcamAndPracticeTab(v);

            string vrmaPath = await wm.StopRecordingAndConvertToVrmaAsync(ct: _ctx.ShutdownToken);
            if (_ctx.IsShutdown || _ctx.View == null) return;
            if (v.WebcamStatusText != null)
            {
                v.WebcamStatusText.text = !string.IsNullOrEmpty(vrmaPath)
                    ? $"Loaded recorded dance: {Path.GetFileName(vrmaPath)}"
                    : $"Record -> .vrma failed: {wm.MirrorState.LastError}";
            }
            SyncFromState();
        }

        private async Task OnStageDuetManifestClickedAsync()
        {
            WebcamPoseMirrorService wm = _ctx?.WebcamPoseMirrorService;
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            if (wm == null || v == null || _ctx.IsShutdown) return;
            _ctx.ResetPointerIdle();

            string path = _ctx.WindowAdapter?.OpenFileDialog(
                "Load Duet Manifest (.json)", "Duet Manifest (*.json)|*.json|All Files (*.*)|*.*", "json");
            if (string.IsNullOrWhiteSpace(path)) return;

            if (!WebcamPoseMirrorService.TryLoadDuetManifest(path, out DuetStageManifest manifest, out string err))
            {
                if (v.WebcamStatusText != null) v.WebcamStatusText.text = $"Duet manifest error: {err}";
                return;
            }

            wm.MirrorState.ActiveDuetTitle = manifest.Title;
            bool stagedDuo = false;
            if (_ctx.RosterService?.Director != null)
            {
                var duoSlots = new List<GroupDancerSlot>(2)
                {
                    new GroupDancerSlot { AvatarId = "miyuki_primary", DisplayName = "Shiba Miyuki", RenderStyleMode = AvatarRenderStyleMode.AnimeToon, HeightScale = 1.0f },
                    new GroupDancerSlot { AvatarId = "duet_partner", DisplayName = "Duet Partner", RenderStyleMode = AvatarRenderStyleMode.AnimeToon, HeightScale = 0.98f }
                };
                var duoOpts = new GroupDanceLaunchOptions
                {
                    SquadCount = 2,
                    Formation = GroupFormationPreset.Duo,
                    SyncPattern = GroupSyncPattern.Unison,
                    StageMode = DanceStageMode.CrystalHoloStage,
                    CameraMode = GroupCameraMode.WideFormation,
                    RoutineId = manifest.DancerAVrmaPath,
                    PartnerVrmaPath = manifest.DancerBVrmaPath,
                    BpmOverride = manifest.Bpm
                };
                stagedDuo = await _ctx.RosterService.Director.StartGroupDanceAsync(duoOpts, duoSlots, _ctx.ShutdownToken);
            }
            if (!stagedDuo && _ctx.Bridge?.DanceController != null)
            {
                await _ctx.Bridge.DanceController.LoadExternalDanceFileAsync(
                    manifest.DancerAVrmaPath, enterDanceIfInactive: true, externalToken: _ctx.ShutdownToken);
            }
            if (!string.IsNullOrEmpty(manifest.PairedAudioPath))
            {
                _ctx.SoundscapeMixer?.PlayExternalDanceAudio(manifest.PairedAudioPath, loop: true);
            }
            if (_ctx.IsShutdown || _ctx.View == null) return;
            if (v.WebcamStatusText != null)
            {
                string modeTag = stagedDuo ? "2-Dancer Duo" : "Solo fallback";
                v.WebcamStatusText.text = $"Duet '{manifest.Title}' staged ({modeTag}, >= {manifest.MinSeparationMeters:0.00}m sep, {manifest.Bpm:0} BPM).";
            }
            SyncFromState();
        }

        internal static void SetButtonHighlight(Button btn, bool active, Color activeText, Color inactiveText)
        {
            if (btn == null) return;
            if (btn.targetGraphic != null) btn.targetGraphic.color = active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            TextMeshProUGUI lbl = btn.GetComponentInChildren<TextMeshProUGUI>();
            if (lbl != null) lbl.color = active ? activeText : inactiveText;
        }
    }
}

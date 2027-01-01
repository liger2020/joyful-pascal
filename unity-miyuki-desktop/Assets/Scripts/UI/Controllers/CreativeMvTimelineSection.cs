using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Extracted Tab 0 MV Director &amp; U16 Non-Linear Cinema Timeline 2.0 UI section
    /// owned by <see cref="CreativeStudioController"/> (keeps CreativeStudioController well below 650 lines).
    /// </summary>
    internal sealed class CreativeMvTimelineSection : IUiSectionController
    {
        private readonly DesktopUiControllerContext _ctx;
        private bool _mvStatusShowingLive;
        private string _lastMvStatusPresetId;
        private MvShotStyle _lastMvStatusShot;
        private int _lastMvStatusInterval;
        private bool _exportIs4K;
        private MvCodecChoice _exportCodec = MvCodecChoice.Auto;
        private bool _exportHdr10;
        private int _cueCycleIndex;

        public CreativeMvTimelineSection(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
        }

        public void Bind(CreativeStudioModalView v)
        {
            if (v == null) return;

            DesktopUiControllerContext.BindButtonDictionary(v.MvPresetButtons, presetId =>
            {
                _ctx.ResetPointerIdle();
                _ctx.MusicVideoDirectorService?.SelectPreset(presetId);
                SyncMvTab(v);
            });
            v.MvIntervalToggleButton?.onClick.AddListener(() => OnToggleMvIntervalClicked(v));
            v.MvDofToggleButton?.onClick.AddListener(() => OnToggleMvDofClicked(v));
            v.MvSparkleToggleButton?.onClick.AddListener(() => OnToggleMvSparkleClicked(v));
            v.MvDirectorToggleButton?.onClick.AddListener(() => OnToggleMvDirectorClicked(v));
            v.MvExportMp4Button?.onClick.AddListener(() => OnExportMp4ClickedAsync().SafeFireAndForget(nameof(OnExportMp4ClickedAsync)));
            v.MvCancelExportButton?.onClick.AddListener(() => _ctx.MusicVideoDirectorService?.CancelExport());

            CinemaTimelineUiView cv = v.CinemaView;
            if (cv == null) return;

            cv.MvModePresetsButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _ctx.MusicVideoDirectorService?.SetTimelineMode(false);
                SyncMvTab(v);
            });
            cv.MvModeTimelineButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _ctx.MusicVideoDirectorService?.SetTimelineMode(true);
                SyncMvTab(v);
            });
            cv.ConvertPresetToTimelineButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _ctx.MusicVideoDirectorService?.ConvertActivePresetToTimeline();
                SyncMvTab(v);
            });
            cv.BeatSnapToggleButton?.onClick.AddListener(() => OnCycleBeatSnapClicked(v));
            cv.BeatScrubSlider?.onValueChanged.AddListener(val => OnBeatScrubChanged(v, val));
            cv.AddSplineKeyframeButton?.onClick.AddListener(() => OnAddKeyframeClicked(v, hardCut: false));
            cv.AddHardCutKeyframeButton?.onClick.AddListener(() => OnAddKeyframeClicked(v, hardCut: true));
            cv.DeleteKeyframeButton?.onClick.AddListener(() => OnDeleteKeyframeClicked(v));

            DesktopUiControllerContext.BindButtonDictionary(cv.CueQuickButtons, kindKey => OnAddQuickCueClicked(v, kindKey));

            cv.ExportResToggleButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _exportIs4K = !_exportIs4K;
                ApplyExportOptionsToService();
                SyncMvTab(v);
            });
            cv.ExportCodecToggleButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _exportCodec = (MvCodecChoice)(((int)_exportCodec + 1) % 4);
                ApplyExportOptionsToService();
                SyncMvTab(v);
            });
            cv.ExportHdr10ToggleButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                _exportHdr10 = !_exportHdr10;
                ApplyExportOptionsToService();
                SyncMvTab(v);
            });
        }

        public void SyncMvTab(CreativeStudioModalView v)
        {
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            if (v == null || mv == null) return;

            string activePresetId = mv.ActivePreset != null ? mv.ActivePreset.PresetId : "IdolShowcase";
            DesktopUiControllerContext.HighlightButtonDictionary(v.MvPresetButtons, activePresetId);

            bool continuousGlide = mv.ActivePreset != null && mv.ActivePreset.ContinuousGlide;
            if (v.MvIntervalToggleLabel != null)
            {
                v.MvIntervalToggleLabel.text = continuousGlide ? "Glide: Continuous" : $"Cuts: {mv.BeatCutInterval} Beats";
            }
            if (v.MvIntervalToggleButton != null) v.MvIntervalToggleButton.interactable = !continuousGlide;
            if (v.MvDofToggleLabel != null) v.MvDofToggleLabel.text = mv.DofBokehEnabled ? "Bokeh: On" : "Bokeh: Off";
            CreativeStudioController.SetButtonHighlight(v.MvDofToggleButton, mv.DofBokehEnabled, DesktopUiTheme.AccentRose, DesktopUiTheme.TextMuted);
            if (v.MvSparkleToggleLabel != null) v.MvSparkleToggleLabel.text = mv.SparkleBurstsEnabled ? "Sparkles: On" : "Sparkles: Off";
            CreativeStudioController.SetButtonHighlight(v.MvSparkleToggleButton, mv.SparkleBurstsEnabled, DesktopUiTheme.AccentAmber, DesktopUiTheme.TextMuted);

            bool active = mv.IsDirectorActive;
            if (v.MvDirectorToggleLabel != null) v.MvDirectorToggleLabel.text = active ? "Stop AI MV Director" : "Start AI MV Director";
            CreativeStudioController.SetButtonHighlight(v.MvDirectorToggleButton, active, DesktopUiTheme.AccentDanger, DesktopUiTheme.AccentEmerald);
            if (v.MvCancelExportButton != null) v.MvCancelExportButton.interactable = mv.IsExporting;

            SyncTimelinePanel(v, mv);

            if (v.MvStatusText != null && !mv.IsExporting)
            {
                if (active)
                {
                    SyncMvLiveStatusIfChanged(v, mv, force: true);
                }
                else if (_mvStatusShowingLive)
                {
                    _mvStatusShowingLive = false;
                    _lastMvStatusPresetId = null;
                    v.MvStatusText.text = "Beat-synced camera cuts & Timeline 2.0 splines. 4K60 10-bit HDR10 AV1/HEVC/H.264 PyAV export.";
                    v.MvStatusText.color = DesktopUiTheme.TextPrimary;
                }
            }
        }

        public void SyncMvLiveStatusIfChanged(CreativeStudioModalView v, MusicVideoDirectorService mv, bool force = false)
        {
            if (v?.MvStatusText == null || mv == null) return;
            string presetId = mv.UseCustomTimeline ? "Timeline2" : (mv.ActivePreset != null ? mv.ActivePreset.PresetId : "IdolShowcase");
            MvShotStyle shot = mv.CurrentShot;
            int interval = mv.UseCustomTimeline ? mv.CurrentBeatIndex : mv.BeatCutInterval;
            if (!force && _mvStatusShowingLive &&
                string.Equals(_lastMvStatusPresetId, presetId, StringComparison.Ordinal) &&
                _lastMvStatusShot == shot &&
                _lastMvStatusInterval == interval)
            {
                return;
            }

            _mvStatusShowingLive = true;
            _lastMvStatusPresetId = presetId;
            _lastMvStatusShot = shot;
            _lastMvStatusInterval = interval;

            if (mv.UseCustomTimeline)
            {
                CinemaTimelineDocument tl = mv.ActiveTimeline;
                int kfCount = tl?.keyframes?.Count ?? 0;
                int cueCount = tl?.cues?.Count ?? 0;
                v.MvStatusText.text = $"Live Timeline 2.0 • Beat {mv.ScrubBeat:0.0} ({kfCount} KFs, {cueCount} cues)";
                v.MvStatusText.color = DesktopUiTheme.AccentEmerald;
                return;
            }

            string presetName = mv.ActivePreset != null ? mv.ActivePreset.DisplayName : "Idol Showcase";
            string modeLabel = mv.ActivePreset != null && mv.ActivePreset.ContinuousGlide
                ? "continuous glide"
                : $"{interval}-beat hard cuts";
            v.MvStatusText.text = $"Live • {presetName} — {FormatShotLabel(shot)} ({modeLabel})";
            v.MvStatusText.color = DesktopUiTheme.AccentCyan;
        }

        private void SyncTimelinePanel(CreativeStudioModalView v, MusicVideoDirectorService mv)
        {
            CinemaTimelineUiView cv = v.CinemaView;
            if (cv == null) return;

            bool tlMode = mv.UseCustomTimeline;
            if (cv.MvPresetsPanelRoot != null) cv.MvPresetsPanelRoot.SetActive(!tlMode);
            if (cv.MvTimelinePanelRoot != null) cv.MvTimelinePanelRoot.SetActive(tlMode);
            CreativeStudioController.SetButtonHighlight(cv.MvModePresetsButton, !tlMode, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextMuted);
            CreativeStudioController.SetButtonHighlight(cv.MvModeTimelineButton, tlMode, DesktopUiTheme.AccentEmerald, DesktopUiTheme.TextMuted);

            CinemaTimelineDocument doc = mv.ActiveTimeline;
            if (doc != null)
            {
                bool prevSuppress = _ctx.SuppressUiEvents;
                _ctx.SuppressUiEvents = true;
                try
                {
                    if (cv.BeatScrubSlider != null)
                    {
                        cv.BeatScrubSlider.maxValue = Mathf.Max(8f, doc.durationBeats);
                        cv.BeatScrubSlider.value = Mathf.Clamp(mv.ScrubBeat, 0f, cv.BeatScrubSlider.maxValue);
                    }
                    if (cv.BeatScrubValueText != null)
                    {
                        cv.BeatScrubValueText.text = $"{mv.ScrubBeat.ToString("0.00", CultureInfo.InvariantCulture)}b";
                    }
                }
                finally
                {
                    _ctx.SuppressUiEvents = prevSuppress;
                }

                if (cv.BeatSnapToggleLabel != null)
                {
                    cv.BeatSnapToggleLabel.text = doc.beatSnapDivision <= 0
                        ? "Snap: Free"
                        : (doc.beatSnapDivision == 1 ? "Snap: 1 Beat" : $"Snap: 1/{doc.beatSnapDivision}");
                }
                if (cv.TimelineSummaryText != null)
                {
                    int kfs = doc.keyframes != null ? doc.keyframes.Count : 0;
                    int cues = doc.cues != null ? doc.cues.Count : 0;
                    cv.TimelineSummaryText.text = $"{doc.title} • {kfs} KFs • {cues} Cues • {doc.bpm:0} BPM";
                }
            }

            if (cv.ExportResToggleLabel != null) cv.ExportResToggleLabel.text = _exportIs4K ? "4K60" : "1080p60";
            CreativeStudioController.SetButtonHighlight(cv.ExportResToggleButton, _exportIs4K, DesktopUiTheme.AccentAmber, DesktopUiTheme.AccentCyan);

            if (cv.ExportCodecToggleLabel != null) cv.ExportCodecToggleLabel.text = $"Codec: {_exportCodec}";
            if (cv.ExportHdr10ToggleLabel != null) cv.ExportHdr10ToggleLabel.text = _exportHdr10 ? "HDR10: On" : "HDR10: Off";
            CreativeStudioController.SetButtonHighlight(cv.ExportHdr10ToggleButton, _exportHdr10, DesktopUiTheme.AccentEmerald, DesktopUiTheme.TextMuted);
        }

        private void ApplyExportOptionsToService()
        {
            int w = _exportIs4K ? 3840 : 1920;
            int h = _exportIs4K ? 2160 : 1080;
            _ctx?.MusicVideoDirectorService?.ConfigureExportOptions(w, h, 60f, _exportCodec, _exportHdr10);
        }

        private void OnCycleBeatSnapClicked(CreativeStudioModalView v)
        {
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            if (mv?.ActiveTimeline == null) return;
            _ctx.ResetPointerIdle();
            int next = mv.ActiveTimeline.beatSnapDivision switch
            {
                0 => 1,
                1 => 2,
                2 => 4,
                4 => 8,
                _ => 0
            };
            mv.ActiveTimeline.beatSnapDivision = next;
            mv.SetActiveTimeline(mv.ActiveTimeline, persist: true);
            SyncMvTab(v);
        }

        private void OnBeatScrubChanged(CreativeStudioModalView v, float val)
        {
            CinemaTimelineUiView cv = v?.CinemaView;
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            if (cv == null || mv == null) return;
            float snapped = MiyukiCinemaTimelineEvaluator.SnapBeat(val, mv.ActiveTimeline != null ? mv.ActiveTimeline.beatSnapDivision : 4);
            if (cv.BeatScrubValueText != null) cv.BeatScrubValueText.text = $"{snapped.ToString("0.00", CultureInfo.InvariantCulture)}b";
            if (_ctx.SuppressUiEvents) return;
            _ctx.ResetPointerIdle();
            mv.ScrubTimelineToBeat(snapped);
        }

        private void OnAddKeyframeClicked(CreativeStudioModalView v, bool hardCut)
        {
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            if (mv == null) return;
            _ctx.ResetPointerIdle();
            mv.AddCurrentCameraKeyframeAtBeat(mv.ScrubBeat, hardCut);
            SyncMvTab(v);
        }

        private void OnDeleteKeyframeClicked(CreativeStudioModalView v)
        {
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            if (mv == null) return;
            _ctx.ResetPointerIdle();
            mv.DeleteLastOrNearestKeyframe(mv.ScrubBeat);
            SyncMvTab(v);
        }

        private void OnAddQuickCueClicked(CreativeStudioModalView v, string kindKey)
        {
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            if (mv == null) return;
            _ctx.ResetPointerIdle();
            _cueCycleIndex++;

            switch (kindKey)
            {
                case "Wardrobe":
                    string[] outfits = { "crystal_idol", "cozy_knit", "dress_shirt", "honor" };
                    mv.AddCueAtBeat(mv.ScrubBeat, CinemaCueKind.Wardrobe, outfits[_cueCycleIndex % outfits.Length]);
                    break;
                case "Stage":
                    string[] stages = { "Studio Stage", "Night Balcony", "Modern Loft", "Cafe Window", "Cozy Study Desk" };
                    mv.AddCueAtBeat(mv.ScrubBeat, CinemaCueKind.Stage, stages[_cueCycleIndex % stages.Length]);
                    break;
                case "Weather":
                    string[] weathers = { "CherryBlossoms", "ShootingStars", "Snowflakes", "LightRain", "Clear" };
                    mv.AddCueAtBeat(mv.ScrubBeat, CinemaCueKind.Weather, weathers[_cueCycleIndex % weathers.Length], 0.85f);
                    break;
                case "Expression":
                    string[] exprs = { "happy", "surprised", "relaxed", "neutral" };
                    mv.AddCueAtBeat(mv.ScrubBeat, CinemaCueKind.Expression, exprs[_cueCycleIndex % exprs.Length], 1f, durationBeats: 4f);
                    break;
                case "SparkleBurst":
                    mv.AddCueAtBeat(mv.ScrubBeat, CinemaCueKind.SparkleBurst, "burst", 1f, durationBeats: 2f);
                    break;
            }
            SyncMvTab(v);
        }

        private void OnToggleMvIntervalClicked(CreativeStudioModalView v)
        {
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            if (mv == null) return;
            _ctx.ResetPointerIdle();
            mv.BeatCutInterval = mv.BeatCutInterval == 4 ? 8 : 4;
            SyncMvTab(v);
        }

        private void OnToggleMvDofClicked(CreativeStudioModalView v)
        {
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            if (mv == null) return;
            _ctx.ResetPointerIdle();
            mv.DofBokehEnabled = !mv.DofBokehEnabled;
            SyncMvTab(v);
        }

        private void OnToggleMvSparkleClicked(CreativeStudioModalView v)
        {
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            if (mv == null) return;
            _ctx.ResetPointerIdle();
            mv.SparkleBurstsEnabled = !mv.SparkleBurstsEnabled;
            SyncMvTab(v);
        }

        private void OnToggleMvDirectorClicked(CreativeStudioModalView v)
        {
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            if (mv == null) return;
            _ctx.ResetPointerIdle();
            if (mv.IsDirectorActive) mv.StopDirector();
            else mv.StartDirector(startSoloDanceIfInactive: true);
            SyncMvTab(v);
        }

        private async Task OnExportMp4ClickedAsync()
        {
            MusicVideoDirectorService mv = _ctx?.MusicVideoDirectorService;
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            if (mv == null || v == null || _ctx.IsShutdown) return;

            _ctx.ResetPointerIdle();
            string defaultName = _exportHdr10 ? "miyuki_mv_hdr10.mp4" : "miyuki_mv.mp4";
            string outPath = _ctx.WindowAdapter?.SaveFileDialog(
                "Export Music Video (.mp4)", "MP4 Video (*.mp4)|*.mp4", "mp4", defaultName);
            if (string.IsNullOrWhiteSpace(outPath)) return;

            ApplyExportOptionsToService();
            var opts = new MvExportOptions
            {
                width = _exportIs4K ? 3840 : 1920,
                height = _exportIs4K ? 2160 : 1080,
                fps = 60f,
                codec = _exportCodec,
                hdr10Pq = _exportHdr10,
                diffuseWhiteNits = 203.0f,
                durationOverrideSec = mv.UseCustomTimeline ? 0f : 8f,
                useCustomTimeline = mv.UseCustomTimeline
            };

            if (v.MvCancelExportButton != null) v.MvCancelExportButton.interactable = true;
            MvExportProgress result = await mv.ExportMusicVideoWithOptionsAsync(
                outPath,
                opts,
                p =>
                {
                    if (!_ctx.IsShutdown && v.MvStatusText != null)
                    {
                        v.MvStatusText.text = $"{p.StageLabel} ({Mathf.RoundToInt(p.Progress01 * 100f)}%)";
                    }
                },
                ct: _ctx.ShutdownToken);

            if (_ctx.IsShutdown || _ctx.View == null) return;
            if (v.MvStatusText != null)
            {
                v.MvStatusText.text = result.Succeeded
                    ? $"Exported {Path.GetFileName(result.OutputPath)} ({(_exportIs4K ? "4K60" : "1080p60")}{(_exportHdr10 ? " HDR10" : "")})!"
                    : $"MV Export: {result.ErrorMessage}";
                v.MvStatusText.color = result.Succeeded ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentDanger;
            }
            SyncMvTab(v);
        }

        public void Dispose()
        {
            _mvStatusShowingLive = false;
            _lastMvStatusPresetId = null;
        }

        private static string FormatShotLabel(MvShotStyle shot)
        {
            return shot switch
            {
                MvShotStyle.WideFormation => "Wide Formation",
                MvShotStyle.CraneOrbit => "Crane Orbit",
                MvShotStyle.SoloistCloseUp => "Soloist Close-Up",
                MvShotStyle.LowHeroPushIn => "Low Hero Push-In",
                MvShotStyle.DollyPan => "Dolly Pan",
                MvShotStyle.FootworkGlide => "Footwork Glide",
                MvShotStyle.FormationDiagonal => "Formation Diagonal",
                MvShotStyle.OneTakeSteadicam => "One-Take Steadicam",
                _ => shot.ToString()
            };
        }
    }
}

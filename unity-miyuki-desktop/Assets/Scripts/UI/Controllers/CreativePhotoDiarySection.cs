using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Helper managing the 4K Photo Mode &amp; Encrypted Photo Diary section inside <see cref="CreativeStudioController"/>,
    /// including deterministic Texture2D thumbnail lifecycle cleanup.
    /// </summary>
    internal sealed class CreativePhotoDiarySection : IUiSectionController
    {
        private readonly DesktopUiControllerContext _ctx;
        private readonly CreativeScrapbookSection _scrapbookSection;
        private readonly List<Texture2D> _ownedThumbTextures = new List<Texture2D>(32);
        private int _diaryLoadGeneration;
        private int _activeSubPanel; // 0 = Light, 1 = Bokeh, 2 = HDR Burst
        private bool _disposed;

        public bool IsShowingScrapbookMode => _scrapbookSection != null && _scrapbookSection.IsShowingScrapbookMode;

        public CreativePhotoDiarySection(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
            _scrapbookSection = new CreativeScrapbookSection(ctx);
        }

        public void Bind(CreativeStudioModalView v)
        {
            if (v == null) return;

            v.PhotoFreezeToggleButton?.onClick.AddListener(OnTogglePoseFreezeClicked);
            v.PhotoSubLightButton?.onClick.AddListener(() => SelectSubPanel(0));
            v.PhotoSubBokehButton?.onClick.AddListener(() => SelectSubPanel(1));
            v.CinemaView?.PhotoSubHdrButton?.onClick.AddListener(() => SelectSubPanel(2));
            v.PhotoToolbarFreezeButton?.onClick.AddListener(OnTogglePoseFreezeClicked);
            v.PhotoToolbarCloseButton?.onClick.AddListener(() =>
            {
                _ctx?.PhotoModeDiaryService?.SetPoseFrozen(false);
                SyncPhotoControls(rebuildDiary: false);
            });
            v.PhotoToolbarCaptureButton?.onClick.AddListener(() => CaptureAndSaveAsync(3840, 2160).SafeFireAndForget(nameof(CaptureAndSaveAsync)));

            DesktopUiControllerContext.BindButtonDictionary(v.PhotoExprButtons, expr =>
            {
                _ctx?.ResetPointerIdle();
                _ctx?.PhotoModeDiaryService?.PreviewExpression(expr);
                DesktopUiControllerContext.HighlightButtonDictionary(v.PhotoExprButtons, expr);
            });
            DesktopUiControllerContext.BindButtonDictionary(v.PhotoLightingButtons, presetId =>
            {
                _ctx?.ResetPointerIdle();
                _ctx?.PhotoModeDiaryService?.ApplyLightingPreset(presetId);
                SyncPhotoControls(rebuildDiary: false);
            });

            v.PhotoKeySlider?.onValueChanged.AddListener(_ => OnLightingSliderChanged());
            v.PhotoRimSlider?.onValueChanged.AddListener(_ => OnLightingSliderChanged());
            v.PhotoAmbientSlider?.onValueChanged.AddListener(_ => OnLightingSliderChanged());

            v.PhotoBokehToggleButton?.onClick.AddListener(() =>
            {
                _ctx?.ResetPointerIdle();
                PhotoModeDiaryService svc = _ctx?.PhotoModeDiaryService;
                if (svc == null) return;
                svc.SetBokehDofEnabled(!svc.IsBokehDofEnabled);
                SyncPhotoControls(rebuildDiary: false);
            });
            v.PhotoAutoFocusEyeButton?.onClick.AddListener(() =>
            {
                _ctx?.ResetPointerIdle();
                PhotoModeDiaryService svc = _ctx?.PhotoModeDiaryService;
                if (svc == null) return;
                svc.SetBokehAutoFocusEye(!svc.AutoFocusEyeLock);
                SyncPhotoControls(rebuildDiary: false);
            });
            v.PhotoResetBokehButton?.onClick.AddListener(() =>
            {
                _ctx?.ResetPointerIdle();
                _ctx?.PhotoModeDiaryService?.ResetBokehDof();
                SyncPhotoControls(rebuildDiary: false);
            });
            v.PhotoApertureSlider?.onValueChanged.AddListener(_ => OnBokehSliderChanged(fromFocusDist: false));
            v.PhotoFocusDistSlider?.onValueChanged.AddListener(_ => OnBokehSliderChanged(fromFocusDist: true));
            v.PhotoFocalLenSlider?.onValueChanged.AddListener(_ => OnBokehSliderChanged(fromFocusDist: false));

            v.PhotoCapture1080Button?.onClick.AddListener(() => CaptureAndSaveAsync(1920, 1080).SafeFireAndForget(nameof(CaptureAndSaveAsync)));
            v.PhotoCapture4KButton?.onClick.AddListener(() => CaptureAndSaveAsync(3840, 2160).SafeFireAndForget(nameof(CaptureAndSaveAsync)));
            v.PhotoClearLightButton?.onClick.AddListener(() =>
            {
                _ctx?.ResetPointerIdle();
                _ctx?.PhotoModeDiaryService?.ClearLightingOverride();
                SyncPhotoControls(rebuildDiary: false);
            });
            v.PhotoMilestoneFrameLatestButton?.onClick.AddListener(() =>
                OnFrameLatestForMilestoneAsync().SafeFireAndForget(nameof(OnFrameLatestForMilestoneAsync)));
            v.PhotoMilestoneDismissButton?.onClick.AddListener(() =>
            {
                _ctx?.ResetPointerIdle();
                _ctx?.LivingPhotoWallService?.DismissPendingOffer();
                SyncPhotoControls(rebuildDiary: false);
            });

            if (v.PhotoCaptionInput != null)
            {
                var relay = v.PhotoCaptionInput.gameObject.AddComponent<TypingFocusRelay>();
                relay.OnTypingFocusChanged = typing => _ctx?.AutonomyController?.SetUserTyping(typing);
            }

            BindHdrBurstControls(v.CinemaView);
            _scrapbookSection.Bind(v);
        }

        private void BindHdrBurstControls(CinemaTimelineUiView cv)
        {
            if (cv == null) return;
            DesktopUiControllerContext.BindButtonDictionary(cv.PhotoAspectButtons, key =>
            {
                _ctx?.ResetPointerIdle();
                if (Enum.TryParse(key, true, out PhotoAspectPreset preset))
                {
                    _ctx?.PhotoModeDiaryService?.SetAspectPreset(preset);
                }
                SyncPhotoControls(rebuildDiary: false);
            });
            cv.PhotoBracketToggleButton?.onClick.AddListener(() =>
            {
                _ctx?.ResetPointerIdle();
                PhotoModeDiaryService svc = _ctx?.PhotoModeDiaryService;
                if (svc == null) return;
                int nextCount = svc.HdrBracketCount >= 5 ? 3 : 5;
                float nextStep = nextCount == 5 ? 1.0f : 1.5f;
                svc.SetHdrBurstSettings(nextCount, nextStep, svc.ExportExrWithBurst);
                SyncPhotoControls(rebuildDiary: false);
            });
            cv.PhotoExrToggleButton?.onClick.AddListener(() =>
            {
                _ctx?.ResetPointerIdle();
                PhotoModeDiaryService svc = _ctx?.PhotoModeDiaryService;
                if (svc == null) return;
                svc.SetHdrBurstSettings(svc.HdrBracketCount, svc.HdrEvStep, !svc.ExportExrWithBurst);
                SyncPhotoControls(rebuildDiary: false);
            });
            cv.PhotoDanceScrubSlider?.onValueChanged.AddListener(sec =>
            {
                if (cv.PhotoDanceScrubValueText != null)
                {
                    cv.PhotoDanceScrubValueText.text = $"{sec.ToString("0.00", CultureInfo.InvariantCulture)}s";
                }
                if (_ctx == null || _ctx.SuppressUiEvents) return;
                _ctx.ResetPointerIdle();
                _ctx.PhotoModeDiaryService?.ScrubFrozenDanceTime(sec);
            });
            cv.PhotoCaptureHdrBurstButton?.onClick.AddListener(() =>
                CaptureHdrBurstAndSaveAsync().SafeFireAndForget(nameof(CaptureHdrBurstAndSaveAsync)));
        }

        public void SyncPhotoControls(bool rebuildDiary = false)
        {
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            PhotoModeDiaryService svc = _ctx?.PhotoModeDiaryService;
            if (v == null || svc == null) return;

            bool frozen = svc.IsPoseFrozen;
            if (v.PhotoFreezeToggleLabel != null) v.PhotoFreezeToggleLabel.text = frozen ? "Freeze Pose: On" : "Freeze Pose: Off";
            CreativeStudioController.SetButtonHighlight(v.PhotoFreezeToggleButton, frozen, DesktopUiTheme.AccentEmerald, DesktopUiTheme.AccentCyan);

            if (v.PhotoToolbarRoot != null)
            {
                bool showBar = frozen || (_ctx.ActiveDrawer == ActiveDrawer.CreativeStudio && v.TabPhotoBody != null && v.TabPhotoBody.activeSelf && !_scrapbookSection.IsShowingScrapbookMode);
                v.PhotoToolbarRoot.SetActive(showBar);
            }
            if (_scrapbookSection.IsShowingScrapbookMode)
            {
                _scrapbookSection.SyncControls(rebuildTimeline: rebuildDiary);
            }
            if (v.PhotoToolbarFreezeLabel != null) v.PhotoToolbarFreezeLabel.text = frozen ? "Frozen" : "Freeze";

            DesktopUiControllerContext.HighlightButtonDictionary(v.PhotoLightingButtons, svc.ActiveLightingPresetId);

            if (v.PhotoLightPanelRoot != null) v.PhotoLightPanelRoot.SetActive(_activeSubPanel == 0);
            if (v.PhotoBokehPanelRoot != null) v.PhotoBokehPanelRoot.SetActive(_activeSubPanel == 1);
            if (v.CinemaView?.PhotoHdrPanelRoot != null) v.CinemaView.PhotoHdrPanelRoot.SetActive(_activeSubPanel == 2);
            CreativeStudioController.SetButtonHighlight(v.PhotoSubLightButton, _activeSubPanel == 0, DesktopUiTheme.AccentAmber, DesktopUiTheme.TextMuted);
            CreativeStudioController.SetButtonHighlight(v.PhotoSubBokehButton, _activeSubPanel == 1, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextMuted);
            CreativeStudioController.SetButtonHighlight(v.CinemaView?.PhotoSubHdrButton, _activeSubPanel == 2, DesktopUiTheme.AccentEmerald, DesktopUiTheme.TextMuted);

            if (v.CinemaView != null)
            {
                DesktopUiControllerContext.HighlightButtonDictionary(v.CinemaView.PhotoAspectButtons, svc.ActiveAspectPreset.ToString());
                if (v.CinemaView.PhotoBracketToggleLabel != null)
                {
                    v.CinemaView.PhotoBracketToggleLabel.text = $"{svc.HdrBracketCount} EV (±{svc.HdrEvStep:0.0})";
                }
                if (v.CinemaView.PhotoExrToggleLabel != null)
                {
                    v.CinemaView.PhotoExrToggleLabel.text = svc.ExportExrWithBurst ? "16-bit EXR: On" : "16-bit EXR: Off";
                }
                CreativeStudioController.SetButtonHighlight(v.CinemaView.PhotoExrToggleButton, svc.ExportExrWithBurst, DesktopUiTheme.AccentEmerald, DesktopUiTheme.TextMuted);
            }

            bool bokehOn = svc.IsBokehDofEnabled;
            bool eyeAf = svc.AutoFocusEyeLock;
            if (v.PhotoBokehToggleLabel != null) v.PhotoBokehToggleLabel.text = bokehOn ? $"Bokeh: f/{svc.BokehAperture:0.0}" : "Bokeh: Off";
            CreativeStudioController.SetButtonHighlight(v.PhotoBokehToggleButton, bokehOn, DesktopUiTheme.AccentEmerald, DesktopUiTheme.AccentCyan);
            if (v.PhotoAutoFocusEyeLabel != null) v.PhotoAutoFocusEyeLabel.text = eyeAf ? "Eye AF: Lock" : "Eye AF: Manual";
            CreativeStudioController.SetButtonHighlight(v.PhotoAutoFocusEyeButton, eyeAf, DesktopUiTheme.AccentEmerald, DesktopUiTheme.TextMuted);

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                if (v.PhotoKeySlider != null) v.PhotoKeySlider.value = svc.KeyIntensity;
                if (v.PhotoKeyValueText != null) v.PhotoKeyValueText.text = svc.KeyIntensity.ToString("0.00", CultureInfo.InvariantCulture);
                if (v.PhotoRimSlider != null) v.PhotoRimSlider.value = svc.RimIntensity;
                if (v.PhotoRimValueText != null) v.PhotoRimValueText.text = svc.RimIntensity.ToString("0.00", CultureInfo.InvariantCulture);
                if (v.PhotoAmbientSlider != null) v.PhotoAmbientSlider.value = svc.AmbientIntensity;
                if (v.PhotoAmbientValueText != null) v.PhotoAmbientValueText.text = svc.AmbientIntensity.ToString("0.00", CultureInfo.InvariantCulture);

                if (v.PhotoApertureSlider != null) v.PhotoApertureSlider.value = svc.BokehAperture;
                if (v.PhotoApertureValueText != null) v.PhotoApertureValueText.text = $"f/{svc.BokehAperture.ToString("0.0", CultureInfo.InvariantCulture)}";
                if (v.PhotoFocusDistSlider != null) v.PhotoFocusDistSlider.value = svc.BokehFocusDistance;
                if (v.PhotoFocusDistValueText != null) v.PhotoFocusDistValueText.text = eyeAf ? "Eye AF" : $"{svc.BokehFocusDistance.ToString("0.00", CultureInfo.InvariantCulture)}m";
                if (v.PhotoFocalLenSlider != null) v.PhotoFocalLenSlider.value = svc.BokehFocalLengthMm;
                if (v.PhotoFocalLenValueText != null) v.PhotoFocalLenValueText.text = $"{Mathf.RoundToInt(svc.BokehFocalLengthMm)}mm";
                if (v.CinemaView?.PhotoDanceScrubSlider != null)
                {
                    v.CinemaView.PhotoDanceScrubSlider.value = Mathf.Clamp(svc.FrozenScrubTimeSec, v.CinemaView.PhotoDanceScrubSlider.minValue, v.CinemaView.PhotoDanceScrubSlider.maxValue);
                }
                if (v.CinemaView?.PhotoDanceScrubValueText != null)
                {
                    v.CinemaView.PhotoDanceScrubValueText.text = $"{svc.FrozenScrubTimeSec.ToString("0.00", CultureInfo.InvariantCulture)}s";
                }
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }

            if (v.PhotoMilestoneOfferRoot != null)
            {
                MemoryBlockDto pending = _ctx.LivingPhotoWallService?.GetPendingOfferMemory();
                bool hasOffer = pending != null;
                v.PhotoMilestoneOfferRoot.SetActive(hasOffer);
                if (hasOffer && v.PhotoMilestoneOfferText != null)
                {
                    string quote = pending.content.Length > 44 ? pending.content.Substring(0, 41) + "..." : pending.content;
                    v.PhotoMilestoneOfferText.text = $"Milestone: \"{quote}\"";
                }
            }

            if (rebuildDiary && !_scrapbookSection.IsShowingScrapbookMode) RebuildDiaryListAsync().SafeFireAndForget(nameof(RebuildDiaryListAsync));
        }

        private void OnTogglePoseFreezeClicked()
        {
            _ctx?.ResetPointerIdle();
            _ctx?.PhotoModeDiaryService?.TogglePoseFreeze();
            SyncPhotoControls(rebuildDiary: false);
            _ctx?.UpdateStudioPillDockHighlights();
        }

        private void OnLightingSliderChanged()
        {
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            PhotoModeDiaryService svc = _ctx?.PhotoModeDiaryService;
            if (v == null || svc == null) return;

            float key = v.PhotoKeySlider != null ? v.PhotoKeySlider.value : svc.KeyIntensity;
            float rim = v.PhotoRimSlider != null ? v.PhotoRimSlider.value : svc.RimIntensity;
            float amb = v.PhotoAmbientSlider != null ? v.PhotoAmbientSlider.value : svc.AmbientIntensity;
            if (v.PhotoKeyValueText != null) v.PhotoKeyValueText.text = key.ToString("0.00", CultureInfo.InvariantCulture);
            if (v.PhotoRimValueText != null) v.PhotoRimValueText.text = rim.ToString("0.00", CultureInfo.InvariantCulture);
            if (v.PhotoAmbientValueText != null) v.PhotoAmbientValueText.text = amb.ToString("0.00", CultureInfo.InvariantCulture);

            if (_ctx.SuppressUiEvents) return;
            svc.SetCustomLighting(key, svc.KeyYawDeg, svc.KeyPitchDeg, rim, svc.RimColor, amb);
            DesktopUiControllerContext.HighlightButtonDictionary(v.PhotoLightingButtons, svc.ActiveLightingPresetId);
        }

        private void SelectSubPanel(int subPanelIndex)
        {
            _ctx?.ResetPointerIdle();
            _activeSubPanel = Math.Clamp(subPanelIndex, 0, 2);
            SyncPhotoControls(rebuildDiary: false);
        }

        private async Task CaptureHdrBurstAndSaveAsync()
        {
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            PhotoModeDiaryService svc = _ctx?.PhotoModeDiaryService;
            if (v == null || svc == null || _ctx.IsShutdown || _disposed) return;

            _ctx.ResetPointerIdle();
            string caption = v.PhotoCaptionInput != null ? v.PhotoCaptionInput.text : string.Empty;
            string exrPath = null;
            if (svc.ExportExrWithBurst)
            {
                exrPath = _ctx.WindowAdapter?.SaveFileDialog(
                    "Export 16-bit Linear EXR", "OpenEXR (*.exr)|*.exr", "exr", "miyuki_hdr_photo.exr");
            }

            if (v.PhotoStatusText != null)
            {
                v.PhotoStatusText.text = $"Capturing {svc.HdrBracketCount}-EV HDR Burst ({svc.ActiveAspectPreset})...";
                v.PhotoStatusText.color = DesktopUiTheme.AccentCyan;
            }

            var opts = new PhotoBurstOptions
            {
                width = 1920,
                height = 1080,
                bracketCount = svc.HdrBracketCount,
                evStep = svc.HdrEvStep,
                exportExr16Bit = svc.ExportExrWithBurst && !string.IsNullOrWhiteSpace(exrPath),
                aspectPreset = svc.ActiveAspectPreset,
                caption = caption
            };

            PhotoDiaryEntrySummaryDto saved = await svc.CaptureHdrBurstAndSaveAsync(opts, exrPath, ct: _ctx.ShutdownToken);
            if (_ctx.IsShutdown || _disposed || _ctx.View == null) return;

            if (saved != null)
            {
                if (v.PhotoCaptionInput != null) v.PhotoCaptionInput.text = string.Empty;
                if (v.PhotoStatusText != null)
                {
                    string exrNote = !string.IsNullOrEmpty(svc.LastSavedExrPath) ? " + 16-bit .EXR" : string.Empty;
                    v.PhotoStatusText.text = $"Saved HDR Burst ({svc.HdrBracketCount} EV{exrNote})!";
                    v.PhotoStatusText.color = DesktopUiTheme.AccentEmerald;
                }
            }
            else if (v.PhotoStatusText != null)
            {
                v.PhotoStatusText.text = "HDR Burst capture failed.";
                v.PhotoStatusText.color = DesktopUiTheme.AccentDanger;
            }

            if (_ctx.EventBus == null) await RebuildDiaryListAsync();
        }

        private void OnBokehSliderChanged(bool fromFocusDist)
        {
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            PhotoModeDiaryService svc = _ctx?.PhotoModeDiaryService;
            if (v == null || svc == null) return;

            float aperture = v.PhotoApertureSlider != null ? v.PhotoApertureSlider.value : svc.BokehAperture;
            float focusDist = v.PhotoFocusDistSlider != null ? v.PhotoFocusDistSlider.value : svc.BokehFocusDistance;
            float focalLen = v.PhotoFocalLenSlider != null ? v.PhotoFocalLenSlider.value : svc.BokehFocalLengthMm;

            if (v.PhotoApertureValueText != null) v.PhotoApertureValueText.text = $"f/{aperture.ToString("0.0", CultureInfo.InvariantCulture)}";
            if (v.PhotoFocalLenValueText != null) v.PhotoFocalLenValueText.text = $"{Mathf.RoundToInt(focalLen)}mm";

            if (_ctx.SuppressUiEvents) return;
            if (fromFocusDist && svc.AutoFocusEyeLock)
            {
                svc.SetBokehAutoFocusEye(false);
            }
            if (!svc.IsBokehDofEnabled)
            {
                svc.SetBokehDofEnabled(true);
            }
            svc.SetBokehParameters(aperture, focusDist, focalLen);
            SyncPhotoControls(rebuildDiary: false);
        }

        private async Task CaptureAndSaveAsync(int width, int height)
        {
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            PhotoModeDiaryService svc = _ctx?.PhotoModeDiaryService;
            if (v == null || svc == null || _ctx.IsShutdown || _disposed) return;

            _ctx.ResetPointerIdle();
            string caption = v.PhotoCaptionInput != null ? v.PhotoCaptionInput.text : string.Empty;
            if (v.PhotoStatusText != null)
            {
                v.PhotoStatusText.text = $"Capturing clean {width}x{height} snapshot...";
                v.PhotoStatusText.color = DesktopUiTheme.AccentCyan;
            }

            PhotoDiaryEntrySummaryDto saved = await svc.CaptureAndSavePhotoAsync(
                title: null, caption: caption, width: width, height: height, ct: _ctx.ShutdownToken);
            if (_ctx.IsShutdown || _disposed || _ctx.View == null) return;

            if (saved != null)
            {
                if (v.PhotoCaptionInput != null) v.PhotoCaptionInput.text = string.Empty;
                if (v.PhotoStatusText != null)
                {
                    v.PhotoStatusText.text = $"Saved encrypted {width}x{height} photo ({saved.stagePreset}).";
                    v.PhotoStatusText.color = DesktopUiTheme.AccentEmerald;
                }
            }
            else if (v.PhotoStatusText != null)
            {
                v.PhotoStatusText.text = "Snapshot failed (check camera/storage).";
                v.PhotoStatusText.color = DesktopUiTheme.AccentDanger;
            }

            if (_ctx.EventBus == null) await RebuildDiaryListAsync();
        }

        public async Task RebuildDiaryListAsync()
        {
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            PhotoModeDiaryService svc = _ctx?.PhotoModeDiaryService;
            if (v?.DiaryListContent == null || svc == null || _ctx.Theme == null || _ctx.IsShutdown || _disposed) return;

            int gen = ++_diaryLoadGeneration;
            DestroyOwnedThumbTextures();
            DesktopUiControllerContext.ClearChildren(v.DiaryListContent);

            IReadOnlyList<PhotoDiaryEntrySummaryDto> entries = svc.ListEntries();
            if (entries.Count == 0)
            {
                DesktopUiTheme.CreateText(
                    "EmptyDiary", v.DiaryListContent, _ctx.Theme,
                    "No encrypted photos yet. Freeze a pose & click Snap 1080p / Snap 4K!",
                    9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, wrap: true);
                return;
            }

            PhotoWallStateDto wallState = _ctx.LivingPhotoWallService?.GetState();
            string framedId = wallState?.framedPhotoEntryId ?? string.Empty;

            var thumbTargets = new List<(string entryId, RawImage rawImg)>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                PhotoDiaryEntrySummaryDto e = entries[i];
                if (e == null) continue;
                bool isFramed = !string.IsNullOrEmpty(framedId) &&
                    string.Equals(e.entryId, framedId, StringComparison.OrdinalIgnoreCase);

                RectTransform row = DesktopUiTheme.CreateRow($"DiaryRow_{i}", v.DiaryListContent, 4f, 44f);
                HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
                if (hlg != null) hlg.padding = new RectOffset(4, 4, 3, 3);
                Image bg = row.gameObject.AddComponent<Image>();
                bg.sprite = _ctx.Theme.RoundedPanelSprite;
                bg.type = Image.Type.Sliced;
                bg.color = isFramed ? new Color(0.10f, 0.22f, 0.28f, 0.92f) : DesktopUiTheme.PanelCardBg;

                RectTransform thumbRt = DesktopUiTheme.CreateRect("Thumb", row);
                LayoutElement thumbLe = thumbRt.gameObject.AddComponent<LayoutElement>();
                thumbLe.preferredWidth = 56f;
                thumbLe.preferredHeight = 34f;
                RawImage rawImg = thumbRt.gameObject.AddComponent<RawImage>();
                rawImg.color = new Color(0.18f, 0.24f, 0.36f, 1f);
                thumbTargets.Add((e.entryId, rawImg));

                string framedPrefix = isFramed ? "[Framed] " : string.Empty;
                string meta = $"{framedPrefix}{e.title}\n{e.stagePreset} • {e.mood}";
                TextMeshProUGUI infoTxt = DesktopUiTheme.CreateText(
                    "Meta", row, _ctx.Theme, meta, 8.8f,
                    isFramed ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.TextPrimary,
                    TextAlignmentOptions.MidlineLeft, isFramed ? FontStyles.Bold : FontStyles.Normal, wrap: true);
                infoTxt.overflowMode = TextOverflowModes.Truncate;
                infoTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                string entryId = e.entryId;
                Button frameBtn = DesktopUiTheme.CreateButton(
                    "FrameBtn", row, _ctx.Theme, isFramed ? "Framed" : "Frame",
                    isFramed ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    isFramed ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentCyan,
                    8.5f, 44f, 22f, true, out _);
                frameBtn.onClick.AddListener(() => OnFrameEntryClickedAsync(entryId).SafeFireAndForget(nameof(OnFrameEntryClickedAsync)));

                Button recallBtn = DesktopUiTheme.CreateButton(
                    "RecallBtn", row, _ctx.Theme, "Recall",
                    DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber,
                    8.5f, 42f, 22f, true, out _);
                recallBtn.onClick.AddListener(() => OnRecallEntryClickedAsync(entryId).SafeFireAndForget(nameof(OnRecallEntryClickedAsync)));

                Button delBtn = DesktopUiTheme.CreateButton("DelBtn", row, _ctx.Theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9f, 20f, 22f, false, out _);
                delBtn.onClick.AddListener(() =>
                {
                    svc.DeleteEntry(entryId);
                    RebuildDiaryListAsync().SafeFireAndForget(nameof(RebuildDiaryListAsync));
                });
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(v.DiaryListContent);

            for (int i = 0; i < thumbTargets.Count; i++)
            {
                if (_disposed || _ctx.IsShutdown || gen != _diaryLoadGeneration) return;
                (string entryId, RawImage targetImg) = thumbTargets[i];
                byte[] thumbBytes = await svc.LoadThumbnailBytesAsync(entryId, _ctx.ShutdownToken);
                if (_disposed || _ctx.IsShutdown || gen != _diaryLoadGeneration || targetImg == null) return;
                if (thumbBytes == null || thumbBytes.Length == 0) continue;

                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
                if (tex.LoadImage(thumbBytes, markNonReadable: true))
                {
                    _ownedThumbTextures.Add(tex);
                    targetImg.texture = tex;
                    targetImg.color = Color.white;
                }
                else
                {
                    DestroyTexSafe(tex);
                }
            }
        }

        private async Task OnFrameEntryClickedAsync(string entryId)
        {
            LivingPhotoWallService wall = _ctx?.LivingPhotoWallService;
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            if (wall == null || _ctx.IsShutdown || _disposed) return;

            _ctx.ResetPointerIdle();
            bool ok = await wall.FramePhotoOnDeskAsync(entryId, ct: _ctx.ShutdownToken);
            if (_ctx.IsShutdown || _disposed || v == null) return;
            if (v.PhotoStatusText != null)
            {
                v.PhotoStatusText.text = ok ? "Framed photo memory on Miyuki's desk!" : "Could not frame photo on desk.";
                v.PhotoStatusText.color = ok ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentDanger;
            }
            if (_ctx.EventBus == null) SyncPhotoControls(rebuildDiary: true);
        }

        private async Task OnFrameLatestForMilestoneAsync()
        {
            PhotoModeDiaryService diary = _ctx?.PhotoModeDiaryService;
            LivingPhotoWallService wall = _ctx?.LivingPhotoWallService;
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            if (diary == null || wall == null || _ctx.IsShutdown || _disposed) return;

            IReadOnlyList<PhotoDiaryEntrySummaryDto> entries = diary.ListEntries();
            if (entries.Count == 0)
            {
                if (v?.PhotoStatusText != null)
                {
                    v.PhotoStatusText.text = "Snap a Photo Diary shot first to frame this milestone!";
                    v.PhotoStatusText.color = DesktopUiTheme.AccentAmber;
                }
                return;
            }

            MemoryBlockDto pending = wall.GetPendingOfferMemory();
            bool ok = await wall.FramePhotoOnDeskAsync(entries[0].entryId, pending?.id, _ctx.ShutdownToken);
            if (_ctx.IsShutdown || _disposed || v == null) return;
            if (v.PhotoStatusText != null && ok)
            {
                v.PhotoStatusText.text = $"Framed milestone memory '{entries[0].title}' on desk!";
                v.PhotoStatusText.color = DesktopUiTheme.AccentEmerald;
            }
            if (_ctx.EventBus == null) SyncPhotoControls(rebuildDiary: true);
        }

        private async Task OnRecallEntryClickedAsync(string entryId)
        {
            LivingPhotoWallService wall = _ctx?.LivingPhotoWallService;
            CreativeStudioModalView v = _ctx?.View?.CreativeStudioView;
            if (wall == null || _ctx.IsShutdown || _disposed) return;

            _ctx.ResetPointerIdle();
            string line = await wall.TriggerVoicedRecollectionAsync(DeskMemorySlotKind.WallArtFrame, entryId, _ctx.ShutdownToken);
            if (_ctx.IsShutdown || _disposed || v?.PhotoStatusText == null) return;
            if (!string.IsNullOrWhiteSpace(line))
            {
                v.PhotoStatusText.text = line.Length > 72 ? line.Substring(0, 69) + "..." : line;
                v.PhotoStatusText.color = DesktopUiTheme.AccentCyan;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _scrapbookSection.Dispose();
            _diaryLoadGeneration++;
            DestroyOwnedThumbTextures();
        }

        private void DestroyOwnedThumbTextures()
        {
            for (int i = _ownedThumbTextures.Count - 1; i >= 0; i--)
            {
                DestroyTexSafe(_ownedThumbTextures[i]);
            }
            _ownedThumbTextures.Clear();
        }

        private static void DestroyTexSafe(Texture2D tex)
        {
            if (tex == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(tex);
            else UnityEngine.Object.DestroyImmediate(tex);
        }
    }
}
